using System.Collections.Generic;
using System.Linq;
using BowserMod.Assets;
using BowserMod.Company;
using BowserMod.World;
using GameNetcodeStuff;
using HarmonyLib;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering.HighDefinition;
using Act = BowserMod.Vesper.PaleBody.Act;

namespace BowserMod.Vesper
{
    /// <summary>
    /// The pale one of Respite General. It was a patient once and it stayed. Whoever comes in here is, to it, somebody who is
    /// unwell and out of bed: it covers their face, takes them to its room and ties them up so that they rest. It kills nobody.
    /// It walks over walls and ceilings and hunts by ear, by the same rules as the eyeless dog: whoever is quiet does not exist.
    /// Slow in the morning, faster by the hour. After dark it leaves the building too, and out there it does mind being looked at.
    /// The host moves it and sends a point on a surface; every client works out the body from that (<see cref="PaleBody"/>).
    /// </summary>
    internal class VpPale : MonoBehaviour
    {
        private enum Mode : byte { Home, Roam, Listen, Seek, Rage, Carry, Tie, Leave, Tend, Out, Stunned, Dead }

        private const int Walls = 1 << 8;
        private const float SendEvery = 0.08f, TieSeconds = 7f, TieGap = 1.35f;

        public static VpPale Instance { get; private set; }

        // known to everybody
        private Vector3 point, normal = Vector3.up, forward = Vector3.forward;
        private Act act;
        private int target = -1;
        private int victim = -1;
        private bool outside;
        private bool known;
        private Vector3 attention; // where it last heard something, zero = it is after nobody

        // host
        private Mode mode = Mode.Home;
        private Vector3 nav, goal, wallSide = Vector3.right;
        private NavMeshPath path;
        private readonly List<Vector3> way = new List<Vector3>();
        private int step, spot = -1, hp = 3, hurt;
        private float speed, lift, liftTo, modeTime, pathLeft, sendLeft, visit = 80f, stun = 1.6f, seen, calm, sleep, screamUntil, screamedAt = -99f, thinkLeft, waited;
        private bool passing;

        // every client
        private VpWard ward;
        private VpPatients room;
        private GameObject shape;
        private PaleBody body;
        private AudioSource breath, waltz, hum;
        private Transform[] speakers;
        private CapsuleCollider cap;
        private Transform radar;
        private Transform capAt;
        private bool holdingLocal, covered;
        private Act shownAct;

        public string State => $"{(Net.IsHost ? mode.ToString() : "client")} {act} hp {hp} at {nav:0.0} lift {lift:0.00} speed {speed:0.0} target {target} victim {taken} doubt {doubt:0.00} calm {Mathf.Max(0f, calm):0} heard {Mathf.Min(heardAgo, 999f):0.0}s ago at {heardAt:0.0} (last noise {lastNoise}) late {Late:0.00} {(outside ? "outside" : "inside")} held {(room != null ? room.Held : 0)} noise {(room != null ? room.Noise : 0f):0.00} waltz {(waltz != null ? waltz.volume : 0f):0.00} breath {(breath != null ? breath.volume : 0f):0.00}";
        public Vector3 BodyAt => point;
        public string Way => $"{path.status} nav {nav:0.00} step {step}: " + string.Join(" ", way.Select(w => w.ToString("0.0")));
        public Vector3 Up => normal;
        public Vector3 Ahead => forward;

        /// <summary>Tests only: it notices nobody, neither by eye nor by ear.</summary>
        public static bool Blind;

        public static void RegisterMessages()
        {
            Net.On("VpPale", (sender, r) =>
            {
                r.ReadValueSafe(out Vector3 p);
                r.ReadValueSafe(out Vector3 n);
                r.ReadValueSafe(out Vector3 f);
                r.ReadValueSafe(out byte a);
                r.ReadValueSafe(out sbyte t);
                r.ReadValueSafe(out sbyte v);
                r.ReadValueSafe(out bool o);
                r.ReadValueSafe(out Vector3 e);
                Instance?.OnState(p, n, f, (Act)a, t, v, o, e);
            });
            Net.On("VpPaleHear", (sender, r) =>
            {
                r.ReadValueSafe(out Vector3 at);
                r.ReadValueSafe(out float loud);
                if (Net.IsHost)
                {
                    Instance?.HostHear(at, loud);
                }
            });
            Net.On("VpPaleSay", (sender, r) =>
            {
                r.ReadValueSafe(out byte what);
                r.ReadValueSafe(out Vector3 at);
                Instance?.OnSay(what, at);
            });
            Net.On("VpPaleNo", (sender, r) =>
            {
                r.ReadValueSafe(out sbyte who);
                if (Net.IsHost)
                {
                    Instance?.HostRefused(who);
                }
            });
            Net.On("VpPaleBroke", (sender, r) =>
            {
                r.ReadValueSafe(out sbyte who);
                if (Net.IsHost)
                {
                    Instance?.HostBroke(who);
                }
            });
            Net.On("VpPaleHit", (sender, r) =>
            {
                r.ReadValueSafe(out byte force);
                r.ReadValueSafe(out sbyte who);
                if (Net.IsHost)
                {
                    Instance?.HostHit(force, who);
                }
            });
        }

        /// <summary>The floor under it: doors open for it there.</summary>
        public Vector3 Ground => normal.y > 0.55f ? point : Physics.Raycast(point + normal * 0.6f, Vector3.down, out var hit, 14f, Walls, QueryTriggerInteraction.Ignore) ? hit.point : point;

        /// <summary>Tests: 1 = every day, 0 = never, -1 = as it falls.</summary>
        public static int Always = -1;

        /// <summary>Is it in the building today? Drawn from the day's seed, so that every client gets the same answer.</summary>
        public static bool Today => ModConfig.PaleOneEnabled.Value && (Always >= 0 ? Always == 1 : new System.Random(StartOfRound.Instance.randomMapSeed + 14146).Next(100) < ModConfig.PaleOneChance.Value);

        public static void Create(VpWard owner, VpPatients room, GameObject prefab)
        {
            var go = new GameObject("BowserMod.PaleOne");
            go.transform.SetParent(owner.transform, false);
            var p = go.AddComponent<VpPale>();
            Instance = p;
            p.ward = owner;
            p.room = room;
            p.Build(prefab);
        }

        private void Build(GameObject prefab)
        {
            shape = Instantiate(prefab, transform);
            shape.name = "Body";
            shape.transform.rotation = Quaternion.identity;
            shape.SetActive(true);
            foreach (var r in shape.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                r.updateWhenOffscreen = true;
                r.enabled = false;
            }
            body = new PaleBody(shape.transform, BodySound);
            breath = Source("pale_breath", 1.5f, 15f);
            hum = Source("pale_hum", 2f, 26f);
            waltz = Source("pale_waltz", 4f, 34f);
            waltz.loop = true;
            speakers = ward.transform.parent.GetComponentsInChildren<Transform>(true).Where(t => t.name == "Speaker" && t.gameObject.activeInHierarchy).ToArray();
            capAt = new GameObject("Hitbox") { layer = 19 }.transform;
            capAt.SetParent(transform, false);
            cap = capAt.gameObject.AddComponent<CapsuleCollider>();
            cap.isTrigger = true;
            cap.radius = 0.5f;
            cap.height = 2.9f;
            capAt.gameObject.AddComponent<PaleHitbox>();
            World.Zappable.Put(capAt.gameObject, "The Orderly", 0, 0.6f, () => act != Act.Dead, HostShock);
            Voices.Put(capAt.gameObject, "The Orderly", () => act != Act.Dead);
            ScanNode.Create(capAt, new Vector3(0f, 0.4f, 0f), "The Orderly", "It thinks you are unwell.", ScanNode.Danger, 1, 30).creatureScanID = Bestiary.Orderly.FileId;
            radar = new GameObject("Radar").transform;
            radar.SetParent(transform, false);
            RadarDot.Add(radar);
            point = nav = goal = room.Home;
            forward = room.Inside - room.Home;
            path = new NavMeshPath();
            var bracken = Resources.FindObjectsOfTypeAll<FlowermanAI>().FirstOrDefault();
            hp = bracken != null ? Mathf.Max(1, bracken.enemyHP) : 3;
            sleep = Random.Range(70f, 150f);
            Plugin.Log.LogInfo($"Respite: the pale one is in, {hp} hp (Bracken's), {speakers.Length} loudspeakers, leaves its room in {sleep:0} s.");
        }

        /// <summary>What little light there is behind the bed falls on its face, so that whoever sits there sees who is tying them.</summary>
        private void FaceLight(float dt)
        {
            bool on = holdingLocal && act == Act.Tie;
            if (faceLight == null)
            {
                if (!on)
                {
                    return;
                }
                var go = new GameObject("FaceLight");
                go.transform.SetParent(transform, false);
                faceLight = go.AddComponent<Light>();
                faceLight.type = LightType.Point;
                faceLight.color = new Color(1f, 0.80f, 0.58f);
                faceLight.range = 2.6f;
                var hd = go.AddComponent<HDAdditionalLightData>();
                hd.affectsVolumetric = false;
                hd.SetIntensity(0f, LightUnit.Lumen);
                faceLight.shadows = LightShadows.None;
            }
            faceLevel = Mathf.MoveTowards(faceLevel, on ? 1f : 0f, dt * 0.45f);
            faceLight.enabled = faceLevel > 0.001f;
            if (faceLight.enabled)
            {
                faceLight.GetComponent<HDAdditionalLightData>().SetIntensity(110f * faceLevel, LightUnit.Lumen);
                faceLight.transform.position = PlayerWarp.Local.gameplayCamera.transform.position + Vector3.up * 0.55f - Flat(forward) * 0.1f;
            }
        }

        private Light faceLight;
        private float faceLevel;

        private AudioSource Source(string clip, float min, float max)
        {
            var go = new GameObject("Pale." + clip);
            go.transform.SetParent(transform, false);
            var s = ModAudio.AddSource(go, min, max);
            s.clip = ward.Clip(clip);
            s.volume = 0f;
            return s;
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }
            LetGoLocal();
        }

        private static PlayerControllerB[] All => StartOfRound.Instance.allPlayerScripts;
        private static float Volume => Mathf.Clamp01(ModConfig.RespiteAmbienceVolume.Value * 1.4f);
        private static float Fierce => Mathf.Clamp(ModConfig.PaleOneAggression.Value, 0.3f, 2f);

        // ------------------------------------------------------------------ messages

        private void OnState(Vector3 p, Vector3 n, Vector3 f, Act a, int t, int v, bool o, Vector3 e)
        {
            if (!known || (p - point).sqrMagnitude > 100f)
            {
                known = true;
                body.Jump();
            }
            point = p;
            normal = n;
            forward = f;
            act = a;
            target = t;
            outside = o;
            attention = e;
            if (v != victim)
            {
                victim = v;
                var me = PlayerWarp.Local;
                if (me != null && (int)me.playerClientId == v && !holdingLocal)
                {
                    TakeLocal(me);
                }
                else if (holdingLocal && (me == null || (int)me.playerClientId != v))
                {
                    LetGoLocal();
                }
            }
        }

        private void Say(byte what, Vector3 at) => Net.ToAll("VpPaleSay", w =>
        {
            w.WriteValueSafe(what);
            w.WriteValueSafe(at);
        });

        private void OnSay(byte what, Vector3 at)
        {
            float pitch = Random.Range(0.97f, 1.03f);
            switch (what)
            {
                case 0:
                    Play("pale_scream", at, 7f, 75f, 1f, pitch);
                    Fear(at, 24f, 0.8f);
                    break;
                case 1:
                    Play("pale_scream2", at, 6f, 60f, 0.95f, pitch);
                    break;
                case 2:
                    Play("pale_far", at, 45f, 420f, 0.9f, 1f);
                    Fear(at, 90f, 0.6f);
                    break;
                case 3:
                    Play("pale_hush", at, 2.5f, 18f, 0.9f, pitch);
                    break;
                case 4:
                    Play("pale_rope", at, 2.5f, 20f, 0.8f, pitch);
                    break;
                case 5:
                    Play("pale_wail", at, 6f, 70f, 1f, 1f);
                    break;
                case 6:
                    hum.Play();
                    break;
                case 7:
                    // its neck: it has heard something
                    Play("pale_joints2", at, 3f, 26f, 1f, 0.8f);
                    break;
            }
        }

        private void Play(string clip, Vector3 at, float min, float max, float volume, float pitch) => ward.PlayAt(clip, at, min, max, volume, pitch);

        private static void Fear(Vector3 at, float range, float level)
        {
            var p = PlayerWarp.Local;
            if (p != null && !p.isPlayerDead && (p.transform.position - at).sqrMagnitude < range * range)
            {
                StartOfRound.Instance.fearLevel = Mathf.Max(StartOfRound.Instance.fearLevel, level);
                StartOfRound.Instance.fearLevelIncreasing = false;
            }
        }

        private void BodySound(string what, Vector3 at, float volume)
        {
            bool dirt = outside && normal.y > 0.5f;
            if (what == "joints")
            {
                Play(Random.value < 0.5f ? "pale_joints" : "pale_joints2", at, 1.5f, 16f, volume, Random.Range(0.92f, 1.08f));
            }
            else
            {
                Play("pale_palm" + Random.Range(1, 4), at, 1.5f, dirt ? 12f : 22f, volume * (what == "foot" ? 0.55f : 1f), Random.Range(0.9f, 1.1f) * (dirt ? 0.7f : 1f));
            }
        }

        // ------------------------------------------------------------------ the one it carries (on their own machine)

        private void TakeLocal(PlayerControllerB p)
        {
            if (Mario.MarioPlayer.IsLocalMario(p) || Leon.LeonPlayer.IsLocalLeon(p))
            {
                p.externalForceAutoFade += Vector3.up * 6f + Flat(forward) * 8f;
                sbyte me = (sbyte)p.playerClientId;
                Net.ToHost("VpPaleNo", w => w.WriteValueSafe(me));
                return;
            }
            holdingLocal = true;
            covered = false;
            heldAt = null;
            fight = 0f;
            broke = false;
            fightTip = 1.2f;
            p.DropAllHeldItemsAndSyncNonexact();
            p.inSpecialInteractAnimation = true;
            HUDManager.Instance.ShakeCamera(ScreenShakeType.Big);
            StartOfRound.Instance.fearLevel = 1f;
            ScreenFade.To(0.985f, 1.5f);
            covered = true;
        }

        private void LetGoLocal()
        {
            if (!holdingLocal)
            {
                return;
            }
            holdingLocal = false;
            if (covered)
            {
                covered = false;
                ScreenFade.To(0f, 2.2f);
            }
            var p = PlayerWarp.Local;
            if (p != null && !VpPatients.LocalTied)
            {
                p.inSpecialInteractAnimation = false;
                p.fallValue = p.fallValueUncapped = 0f;
                if (!p.isPlayerDead && Physics.Raycast(p.transform.position + Vector3.up * 1.5f, Vector3.down, out var hit, 6f, Walls, QueryTriggerInteraction.Ignore))
                {
                    p.TeleportPlayer(hit.point + Vector3.up * 0.05f);
                }
            }
        }

        private void HoldLocal(PlayerControllerB p)
        {
            if (heldAt.HasValue && (p.transform.position - heldAt.Value).sqrMagnitude > 36f)
            {
                // something stronger took them away: the ship's teleporter
                sbyte me = (sbyte)p.playerClientId;
                LetGoLocal();
                Net.ToHost("VpPaleNo", w => w.WriteValueSafe(me));
                return;
            }
            bool bed = act == Act.Tie;
            if (!bed)
            {
                Fight(p);
            }
            if (bed && covered)
            {
                // it takes its hand away: this is the first they see of it
                covered = false;
                ScreenFade.To(0f, 2.5f);
                p.Crouch(true);
                p.transform.rotation = Quaternion.LookRotation(-Flat(forward));
            }
            bool cc = p.thisController.enabled;
            p.thisController.enabled = false;
            p.transform.position = Ground + Flat(forward) * (bed ? TieGap : 0.85f) + Vector3.up * 0.06f;
            if (!bed)
            {
                p.transform.rotation = Quaternion.Slerp(p.transform.rotation, Quaternion.LookRotation(Flat(forward)), Time.deltaTime * 4f);
            }
            p.thisController.enabled = cc;
            p.fallValue = p.fallValueUncapped = 0f;
            // through its way in and out of the building
            bool inside = !outside;
            if (p.isInsideFactory != inside)
            {
                PlayerWarp.WarpLocal(p.transform.position, p.transform.eulerAngles.y, toArena: false, inside: inside);
                p.inSpecialInteractAnimation = true;
            }
            heldAt = p.transform.position;
        }

        private Vector3? heldAt;
        private float fight, fightTip, fightShown;
        private int escapes;
        private bool broke;

        /// <summary>Tapping E on the way: the fingers give a little, and in the end they give way.</summary>
        private void Fight(PlayerControllerB p)
        {
            float grip = ModConfig.PaleOneGrip.Value;
            if (grip <= 0f || broke)
            {
                return;
            }
            if ((fightTip -= Time.deltaTime) <= 0f)
            {
                World.Hints.Key("Break free : [Tap E]");
            }
            var key = IngamePlayerSettings.Instance.playerInput.actions.FindAction("Interact");
            if (key == null || p.isTypingChat || p.quickMenuManager.isMenuOpen)
            {
                return;
            }
            float taps = (VpPatients.NobodyComes((int)p.playerClientId) ? 24f : 75f) * grip * Mathf.Pow(1.5f, escapes);
            float before = fight;
            // held down it counts too, only slowly
            fight = Mathf.Max(0f, fight + ((key.WasPressedThisFrame() ? 1f : 0f) + (key.IsPressed() ? 2.5f : -1f) * Time.deltaTime) / taps);
            if (Mathf.FloorToInt(fight * 5f) > Mathf.FloorToInt(before * 5f))
            {
                HUDManager.Instance.ShakeCamera(ScreenShakeType.Small);
                Play(Random.value < 0.5f ? "pale_joints" : "pale_joints2", body.HeadAt, 1.5f, 16f, 0.8f, Random.Range(0.95f, 1.1f));
            }
            if (covered && Mathf.Abs(fight - fightShown) > 0.08f)
            {
                fightShown = fight;
                ScreenFade.To(0.985f - 0.3f * Mathf.Clamp01(fight), 0.5f);
            }
            if (fight >= 1f)
            {
                broke = true;
                escapes++;
                sbyte me = (sbyte)p.playerClientId;
                Net.ToHost("VpPaleBroke", w => w.WriteValueSafe(me));
            }
        }

        private static Vector3 Flat(Vector3 v)
        {
            v.y = 0f;
            return v.sqrMagnitude > 1e-4f ? v.normalized : Vector3.forward;
        }

        // ------------------------------------------------------------------ every frame

        private void LateUpdate()
        {
            var sor = StartOfRound.Instance;
            if (sor == null || room == null || body == null)
            {
                return;
            }
            float dt = Mathf.Min(Time.deltaTime, 0.06f);
            if (Net.IsHost && !sor.shipIsLeaving)
            {
                Host(dt);
            }
            if (!known)
            {
                return;
            }
            var me = PlayerWarp.Local;
            if (holdingLocal && me != null)
            {
                if (me.isPlayerDead || !me.isPlayerControlled)
                {
                    LetGoLocal();
                }
                else
                {
                    HoldLocal(me);
                }
            }
            Transform look = target >= 0 && target < All.Length && All[target].isPlayerControlled ? All[target].gameplayCamera.transform : null;
            body.eyes = null;
            if (victim >= 0 && victim < All.Length)
            {
                var cam = All[victim].gameplayCamera.transform;
                body.eyes = cam.position;
                body.eyesTurn = cam.rotation;
                body.wristsAt = All[victim].transform.position + Vector3.up * (act == Act.Tie ? 0.75f : 1.05f);
            }
            if (act != shownAct)
            {
                shownAct = act;
                if (act != Act.Tie && hum.isPlaying)
                {
                    hum.Stop();
                }
            }
            body.Step(dt, point, normal, forward, act, attention != Vector3.zero ? attention : look != null && act != Act.Carry ? look.position : (Vector3?)null);
            foreach (var r in shape.GetComponentsInChildren<Renderer>())
            {
                r.enabled = true;
            }
            capAt.SetPositionAndRotation(point + normal * 1.1f, Quaternion.LookRotation(forward, normal));
            cap.direction = normal.y > 0.55f && act != Act.Rage ? 1 : 2;
            // on the ship's monitor like any other, on the floor it is over. In its own room it does not show: that would give the room away
            radar.position = Ground;
            radar.gameObject.SetActive(act != Act.Dead && (outside || !Near(room.Tile, radar.position)));
            FaceLight(dt);
            Hear(dt);
        }

        private void Hear(float dt)
        {
            var me = HcEar();
            bool alive = act != Act.Dead;
            breath.transform.position = hum.transform.position = body.HeadAt;
            float b = alive && act != Act.Scream ? act == Act.Watch || act == Act.Calm ? 0.5f : 0.8f : 0f;
            breath.volume = Mathf.MoveTowards(breath.volume, b * Volume, dt * 0.8f);
            hum.volume = Mathf.MoveTowards(hum.volume, act == Act.Tie ? 0.75f * Volume : 0f, dt * 0.6f);
            if (!breath.isPlaying && breath.volume > 0.01f && breath.clip != null)
            {
                breath.pitch = act == Act.Rage ? 1.12f : Random.Range(0.96f, 1.03f);
                breath.PlayDelayed(Random.Range(0.4f, 2.6f));
            }
            // the old loudspeaker nearest to it: a sign that it is close, never where exactly
            Transform best = null;
            float d = 26f * 26f;
            if (alive && !outside && normal.y < 0.6f | act == Act.Watch | act == Act.Calm && !Near(room.Tile, point))
            {
                foreach (var s in speakers)
                {
                    float q = s != null ? (s.position - point).sqrMagnitude : 1e9f;
                    if (q < d)
                    {
                        d = q;
                        best = s;
                    }
                }
            }
            if (best != null && waltz.volume < 0.02f)
            {
                waltz.transform.position = best.position;
            }
            bool here = best != null && (waltz.transform.position - best.position).sqrMagnitude < 1f && ward.Power;
            waltz.volume = Mathf.MoveTowards(waltz.volume, here ? 0.42f * Volume : 0f, dt * 0.09f);
            if (waltz.volume > 0.005f && !waltz.isPlaying && waltz.clip != null)
            {
                waltz.time = Random.Range(0f, waltz.clip.length * 0.8f);
                waltz.Play();
            }
            else if (waltz.volume <= 0.005f && waltz.isPlaying)
            {
                waltz.Pause();
            }
            // it is close and it is listening: a slow dread
            if (alive && me != null && !me.isPlayerDead && attention != Vector3.zero && me.isInsideFactory != outside && (me.transform.position - point).sqrMagnitude < 90f && StartOfRound.Instance.fearLevel < 0.4f)
            {
                StartOfRound.Instance.fearLevel = Mathf.MoveTowards(StartOfRound.Instance.fearLevel, 0.4f, dt * 0.15f);
            }
        }

        private static PlayerControllerB HcEar() => PlayerWarp.Local;

        private static bool Near(DunGen.Tile t, Vector3 p)
        {
            var b = t.Bounds;
            b.Expand(1f);
            return b.Contains(p + Vector3.up * 0.5f);
        }

        // ------------------------------------------------------------------ host: moving

        private bool InRoom(Vector3 p) => Near(room.Tile, p);

        /// <summary>Walks nav towards the goal. Its room hangs on no path, so the last steps through the door are its own.</summary>
        private bool Move(float dt, float want)
        {
            speed = Mathf.MoveTowards(speed, want, dt * (want > speed ? 5f : 12f));
            pathLeft -= dt;
            bool from = !outside && InRoom(nav), to = !outside && InRoom(goal);
            var dest = from == to ? goal : from ? room.Inside : room.Outside;
            bool fresh = pathLeft <= 0f || way.Count == 0;
            if (passing)
            {
                // through the doorway
                if (!room.DoorOpen)
                {
                    room.HostDoor(true);
                    speed = 0f;
                    return false;
                }
                var there = to ? room.Inside : room.Outside;
                Go(there, dt, Mathf.Max(speed, 2.4f));
                if ((nav - there).sqrMagnitude < 0.05f)
                {
                    passing = false;
                    way.Clear();
                    room.HostDoor(false);
                }
                return false;
            }
            if (fresh)
            {
                pathLeft = 0.5f;
                Plan(dest);
            }
            if (step < way.Count)
            {
                Go(way[step], dt, speed);
                // corners of a path are far apart on stairs: it has to stay on the flight it is on
                if (OnMesh(nav, 1.1f, out var on) && (Level(on) - Level(nav)).sqrMagnitude < 0.09f)
                {
                    nav.y = on.y;
                }
                Unstick(dt);
                if (step < way.Count && (Level(way[step]) - Level(nav)).sqrMagnitude < 0.06f && Mathf.Abs(way[step].y - nav.y) < 1.6f)
                {
                    step++;
                }
            }
            bool arrived = (Level(dest) - Level(nav)).sqrMagnitude < 0.5f && Mathf.Abs(dest.y - nav.y) < 2f || step >= way.Count;
            if (arrived && from != to && (Level(dest) - Level(nav)).sqrMagnitude < 1.2f)
            {
                passing = true;
                return false;
            }
            return arrived && from == to;
        }

        private Vector3 lastAt;
        private float lastLeft = 5f;
        private int stuck;

        /// <summary>Has it got anywhere in the last five seconds? If not: somewhere else, and in the end out of a dark corner.</summary>
        private void Unstick(float dt)
        {
            lastLeft -= speed > 1f ? dt : 0f;
            if (lastLeft > 0f)
            {
                return;
            }
            lastLeft = 5f;
            stuck = (nav - lastAt).sqrMagnitude < 9f ? stuck + 1 : 0;
            lastAt = nav;
            if (stuck == 0)
            {
                return;
            }
            Plugin.Log.LogInfo($"Pale one: gets nowhere at {nav:0.0} towards {goal:0.0} ({mode}, path {path.status}, {step}/{way.Count}).");
            if (stuck > 1 && way.Count > step)
            {
                stuck = 0;
                nav = way[Mathf.Min(step + 1, way.Count - 1)];
            }
            way.Clear();
            pathLeft = 0f;
            step = 0;
            if (mode == Mode.Roam || mode == Mode.Out)
            {
                goal = Round();
            }
        }

        private static Vector2 Level(Vector3 v) => new Vector2(v.x, v.z);

        private void Go(Vector3 to, float dt, float v)
        {
            var d = to - nav;
            if (!World.DunDoors.Barred(nav, d, dt))
            {
                nav = Vector3.MoveTowards(nav, to, v * dt);
            }
            var f = Vector3.ProjectOnPlane(d, normal);
            if (d.sqrMagnitude > 0.01f && f.sqrMagnitude > 0.01f)
            {
                heading = f.normalized;
            }
        }

        private Vector3 heading = Vector3.forward;

        private bool Plan(Vector3 dest)
        {
            way.Clear();
            step = 0;
            if (!OnMesh(nav, 4f, out var a) || !OnMesh(dest, 4f, out var b) || !NavMesh.CalculatePath(a, b, NavMesh.AllAreas, path) || path.corners.Length < 1)
            {
                return false;
            }
            way.AddRange(path.corners);
            if (way.Count > 1)
            {
                step = 1;
            }
            return path.status == NavMeshPathStatus.PathComplete;
        }

        /// <summary>The nearest walkable point. A wide search prefers what is straight below, even a flight of stairs down, so it starts narrow.</summary>
        private static bool OnMesh(Vector3 p, float max, out Vector3 at)
        {
            for (float r = 0.35f; ; r *= 2f)
            {
                if (NavMesh.SamplePosition(p, out var hit, Mathf.Min(r, max), NavMesh.AllAreas))
                {
                    at = hit.position;
                    return true;
                }
                if (r >= max)
                {
                    at = p;
                    return false;
                }
            }
        }

        /// <summary>From the point on the floor and how far up it has climbed: the point it really clings to.</summary>
        private void Cling(float dt)
        {
            lift = Mathf.MoveTowards(lift, liftTo, dt * (mode == Mode.Carry ? 1.7f : 0.62f));
            var floor = Physics.Raycast(nav + Vector3.up * 0.9f, Vector3.down, out var g, 4f, Walls, QueryTriggerInteraction.Ignore) ? g.point : nav;
            Vector3 p = floor, n = Vector3.up;
            if (lift > 0.01f)
            {
                bool roof = Physics.Raycast(floor + Vector3.up * 1.0f, Vector3.up, out var c, 12f, Walls, QueryTriggerInteraction.Ignore);
                float high = roof ? c.distance + 1.0f : 5f;
                if (!roof)
                {
                    liftTo = 0f;
                }
                // up the nearest wall, then over
                float h = Mathf.Lerp(0.8f, high - 0.7f, Mathf.InverseLerp(0.15f, 0.85f, lift));
                bool wall = Wall(floor + Vector3.up * h, out var w);
                var top = floor + Vector3.up * high;
                var topN = roof ? c.normal : Vector3.down;
                if (mode == Mode.Carry)
                {
                    // lets go of the ceiling and turns over on the way down
                    float k = Mathf.SmoothStep(0f, 1f, lift);
                    p = Vector3.Lerp(floor, top, k);
                    n = Quaternion.AngleAxis(178f * k, Flat(heading)) * Vector3.up;
                }
                else if (wall)
                {
                    float a = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.02f, 0.18f, lift)), b = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.8f, 0.98f, lift));
                    p = Vector3.Lerp(Vector3.Lerp(floor, w.point, a), top, b);
                    n = Vector3.Slerp(Vector3.Slerp(Vector3.up, w.normal, a), topN, b);
                }
                else
                {
                    float k = Mathf.SmoothStep(0f, 1f, lift);
                    p = Vector3.Lerp(floor, top, k);
                    n = Vector3.Slerp(Vector3.Slerp(Vector3.up, wallSide, Mathf.Clamp01(k * 2f)), topN, Mathf.Clamp01(k * 2f - 1f));
                }
            }
            point = p;
            normal = n.normalized;
            var f = Vector3.ProjectOnPlane(heading, normal);
            if (lift > 0.1f && lift < 0.9f && f.sqrMagnitude < 0.3f || lift != liftTo && lift > 0.1f && lift < 0.85f)
            {
                f = Vector3.ProjectOnPlane(heading * 0.5f + Vector3.up * Mathf.Sign(liftTo - lift), normal);
            }
            forward = f.sqrMagnitude > 1e-4f ? f.normalized : Vector3.ProjectOnPlane(Vector3.right + Vector3.forward * 0.3f, normal).normalized;
        }

        private bool Wall(Vector3 from, out RaycastHit best)
        {
            best = default;
            float d = 6.5f;
            bool any = false;
            var s = Vector3.Cross(Vector3.up, Flat(heading));
            foreach (var dir in new[] { wallSide, s, -s, Flat(heading), -Flat(heading) })
            {
                if (Physics.Raycast(from, dir, out var h, d, Walls, QueryTriggerInteraction.Ignore) && Mathf.Abs(h.normal.y) < 0.3f)
                {
                    // stays with the wall it has unless another one is much closer
                    float q = h.distance + (dir == wallSide ? 0f : 1.6f);
                    if (q < d)
                    {
                        d = q;
                        best = h;
                        any = true;
                    }
                }
            }
            if (any)
            {
                wallSide = -best.normal;
            }
            return any;
        }

        private void Climb(bool up)
        {
            if (up && (outside || passing || InRoom(nav)))
            {
                up = false;
            }
            if (up)
            {
                // high halls: it stays on the wall, half way up
                float high = Physics.Raycast(nav + Vector3.up, Vector3.up, out var c, 14f, Walls, QueryTriggerInteraction.Ignore) ? c.distance + 1f : 99f;
                liftTo = high < 5.6f ? 1f : high < 14f ? 0.6f : 0f;
            }
            else
            {
                liftTo = 0f;
            }
        }

        // ------------------------------------------------------------------ host: seeing and being seen

        internal bool IsDown => act == Act.Dead;

        private bool Fair(PlayerControllerB p) => p != null && p.isPlayerControlled && !p.isPlayerDead && !room.IsHeld((int)p.playerClientId);

        private bool Reachable(PlayerControllerB p) => Fair(p) && (outside ? !p.isInsideFactory && !p.isInHangarShipRoom && !p.isInElevator : p.isInsideFactory);

        /// <summary>Does this player have it on screen, with nothing in between?</summary>
        private bool Sees(PlayerControllerB p, float range)
        {
            if (!Fair(p) || p.isInsideFactory == outside)
            {
                return false;
            }
            var cam = p.gameplayCamera.transform;
            var to = point + normal * 1.3f;
            var d = to - cam.position;
            if (d.sqrMagnitude > range * range || Vector3.Angle(cam.forward, d) > 48f)
            {
                return false;
            }
            return !Physics.Linecast(cam.position, to, Walls | 1 << 11, QueryTriggerInteraction.Ignore) || !Physics.Linecast(cam.position, body.HeadAt, Walls | 1 << 11, QueryTriggerInteraction.Ignore);
        }

        private int Watcher(float range)
        {
            int best = -1;
            float d = 1e9f;
            if (Blind)
            {
                return best;
            }
            foreach (var p in All)
            {
                if (Sees(p, range) && (p.transform.position - point).sqrMagnitude < d)
                {
                    d = (p.transform.position - point).sqrMagnitude;
                    best = (int)p.playerClientId;
                }
            }
            return best;
        }

        /// <summary>Whoever keeps furthest from the others, as long as it is not too far off.</summary>
        private int Choose(float within)
        {
            int best = -1;
            float score = -1f;
            foreach (var p in All)
            {
                if (!Reachable(p) || InRoom(p.transform.position))
                {
                    continue;
                }
                float near = All.Where(o => o != p && Fair(o)).Select(o => Vector3.Distance(o.transform.position, p.transform.position)).DefaultIfEmpty(40f).Min();
                float d = Vector3.Distance(p.transform.position, nav), s = Mathf.Min(near, 40f) / 40f + Mathf.Clamp01(1f - d / within) + Random.value * 0.4f;
                if (d < within && s > score)
                {
                    score = s;
                    best = (int)p.playerClientId;
                }
            }
            return best;
        }

        // ------------------------------------------------------------------ host: what it does

        private void Enter(Mode m)
        {
            if (m != mode)
            {
                Plugin.Log.LogInfo($"Pale one: {mode} -> {m} (target {target}, taken {taken}).");
            }
            mode = m;
            modeTime = 0f;
            // (counted from the start of a mode: left over from the last one it would stand there screaming)
            screamUntil = 0f;
            way.Clear();
            pathLeft = 0f;
            waited = 0f;
        }

        private void Host(float dt)
        {
            known = true;
            if (!StartOfRound.Instance.shipHasLanded)
            {
                return;
            }
            modeTime += dt;
            calm -= dt;
            if (modeTime < screamUntil)
            {
                act = Act.Scream;
                Cling(dt);
                Send(dt);
                return;
            }
            screamUntil = 0f;
            Think(dt);
            Cling(dt);
            Send(dt);
        }

        private void Scream(byte which = 0)
        {
            Say(which, body.HeadAt);
            screamUntil = modeTime + (which == 0 ? 1.9f : 1.2f);
            speed = 0f;
        }

        private void StartRage(Vector3 at)
        {
            target = -1;
            heardAt = at;
            heardAgo = 0f;
            Enter(Mode.Rage);
            Climb(false);
            // found again right after it was lost: no second scream
            if (Time.time - screamedAt > 20f)
            {
                screamedAt = Time.time;
                Scream();
            }
        }

        // ------------------------------------------------------------------ its ears

        private const float Below = -100f;
        private Vector3 heardAt;
        private float heardAgo = 999f, doubt, standing, tellAt;
        private string lastNoise = "none";
        private int looks;

        /// <summary>0 in the morning, 1 late in the evening: how much it has woken up.</summary>
        private static float Late => TimeOfDay.Instance != null ? Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.12f, 0.80f, TimeOfDay.Instance.normalizedTimeOfDay)) : 0f;

        private static float Pace(float morning, float night) => Mathf.Lerp(morning, night, Late) * Mathf.Lerp(1f, Fierce, 0.5f) * Mathf.Clamp(ModConfig.PaleOneSpeed.Value, 0.3f, 2f);

        /// <summary>A noise of the game's own kind reached it, on this machine. A client passes on only what its own player did.</summary>
        public void OnNoise(Vector3 at, float loud, int id)
        {
            // 7 = footsteps of others: their own machine reports those
            if (id == 7 || id == 546 || id == 675189)
            {
                return;
            }
            if (Net.IsHost)
            {
                HostHear(at, loud, id);
                return;
            }
            var me = PlayerWarp.Local;
            if (me == null || me.isPlayerDead || (me.transform.position - at).sqrMagnitude > 9f || Time.time < tellAt)
            {
                return;
            }
            tellAt = Time.time + 0.15f;
            Net.ToHost("VpPaleHear", w =>
            {
                w.WriteValueSafe(at);
                w.WriteValueSafe(loud);
            });
        }

        /// <summary>
        /// The eyeless dog's rules: a wall in between halves a noise, and what is left has to be 0.25 or more. So running (0.6) is heard
        /// through walls, walking (0.4) only without one, crouching never. Close and clear: it knows.
        /// </summary>
        private void HostHear(Vector3 at, float loud, int id = -1)
        {
            if (Blind || calm > 0f || room.Free < 0 || at.y < Below == outside || !outside && InRoom(at)
                || mode != Mode.Roam && mode != Mode.Listen && mode != Mode.Seek && mode != Mode.Rage)
            {
                return;
            }
            var ear = body.HeadAt;
            float d = Vector3.Distance(ear, at);
            bool wall = Physics.Linecast(ear, at + Vector3.up * 0.6f, Walls, QueryTriggerInteraction.Ignore);
            loud *= Mathf.Lerp(1f, Fierce, 0.5f) * (wall ? 0.5f : 1f);
            lastNoise = $"{loud:0.00} from {d:0.0} m{(wall ? " through a wall" : "")}, kind {id}";
            if (loud < 0.25f || wall && d > 16f)
            {
                return;
            }
            bool plain = !wall && d < 18f * loud;
            // the same noise, told by two machines
            bool twice = heardAgo < 0.12f && (at - heardAt).sqrMagnitude < 9f;
            var miss = Random.insideUnitCircle * d / (mode == Mode.Rage ? 28f : 14f);
            heardAt = at + new Vector3(miss.x, 0f, miss.y);
            heardAgo = 0f;
            doubt += twice ? 0f : loud;
            switch (mode)
            {
                case Mode.Roam:
                    if (plain || doubt >= 1f)
                    {
                        Say(7, ear);
                        Enter(Mode.Listen);
                    }
                    break;
                case Mode.Listen:
                    // it stops first: whoever freezes now is still nobody
                    if (plain && modeTime > 0.8f)
                    {
                        StartRage(at);
                    }
                    break;
                case Mode.Seek:
                    if (plain)
                    {
                        StartRage(at);
                    }
                    else
                    {
                        Search();
                    }
                    break;
                case Mode.Rage:
                    pathLeft = Mathf.Min(pathLeft, 0.12f);
                    break;
            }
        }

        /// <summary>Off to where the noise was, then a look around there.</summary>
        private void Search()
        {
            looks = Late > 0.6f ? 3 : 2;
            standing = 0f;
            goal = heardAt;
            pathLeft = 0f;
        }

        /// <summary>Whoever is within its reach is found, however quiet.</summary>
        private bool Touch(float reach)
        {
            if (Blind || calm > 0f)
            {
                return false;
            }
            foreach (var p in All)
            {
                if (Reachable(p) && !InRoom(p.transform.position) && TryTake(p, reach))
                {
                    return true;
                }
            }
            return false;
        }

        private void Think(float dt)
        {
            heardAgo += dt;
            doubt = Mathf.Max(0f, doubt - dt * 0.25f);
            switch (mode)
            {
                case Mode.Home:
                    act = Act.Calm;
                    speed = 0f;
                    heading = Flat(room.Inside - nav);
                    sleep -= dt;
                    // somebody opened its door
                    int guest = room.DoorOpen ? Watcher(16f) : -1;
                    if (guest >= 0 && modeTime > 1f)
                    {
                        StartRage(All[guest].transform.position);
                    }
                    else if (sleep <= 0f && All.Any(p => Fair(p) && p.isInsideFactory))
                    {
                        Leave();
                    }
                    break;

                case Mode.Leave:
                    act = Act.Calm;
                    goal = room.Outside + (room.Outside - room.Inside).normalized * 0.4f;
                    Climb(false);
                    if (!InRoom(nav) && !passing || Move(dt, Pace(1.8f, 3f)))
                    {
                        Enter(Mode.Roam);
                        goal = Round();
                    }
                    break;

                case Mode.Roam:
                    // its rounds, ward after ward. It has no idea where anybody is
                    act = Act.Calm;
                    target = -1;
                    Climb(modeTime > 1.5f);
                    if (waited > 0f || Move(dt, Pace(1.6f, 2.9f)) || modeTime > 80f)
                    {
                        act = Act.Watch;
                        speed = 0f;
                        waited += dt;
                        if (waited > Mathf.Lerp(4.5f, 2f, Late))
                        {
                            Enter(Mode.Roam);
                            modeTime = 1.6f;
                            goal = Round();
                        }
                    }
                    if (Touch(0.9f))
                    {
                        break;
                    }
                    thinkLeft -= dt;
                    if (thinkLeft <= 0f)
                    {
                        thinkLeft = 2f;
                        visit -= 2f;
                        if (room.Held > 0 && (room.Noise >= 1f || visit <= 0f))
                        {
                            visit = Random.Range(60f, 100f);
                            Enter(Mode.Tend);
                        }
                        else
                        {
                            GoOutside();
                        }
                    }
                    break;

                case Mode.Listen:
                    // stops dead and turns its head
                    act = Act.Watch;
                    speed = 0f;
                    heading = Vector3.Slerp(heading, Flat(heardAt - nav), dt * 2.5f);
                    if (modeTime > Mathf.Lerp(2.4f, 1.2f, Late))
                    {
                        Enter(Mode.Seek);
                        Search();
                    }
                    break;

                case Mode.Seek:
                    act = Act.Calm;
                    Climb(Vector3.Distance(nav, goal) > 4f || lift > 0.5f);
                    if (standing > 0f)
                    {
                        // a slow look around, right where the noise was
                        act = Act.Watch;
                        speed = 0f;
                        heading = Quaternion.Euler(0f, Mathf.Sin(modeTime * 0.9f) * 45f * dt, 0f) * heading;
                        standing -= dt;
                        if (standing <= 0f)
                        {
                            if (--looks <= 0)
                            {
                                doubt = 0f;
                                Enter(Mode.Roam);
                                goal = Round();
                                break;
                            }
                            var about = heardAt + Quaternion.Euler(0f, Random.Range(0f, 360f), 0f) * Vector3.forward * Random.Range(3f, 6.5f);
                            goal = OnMesh(about, 3f, out var spotAt) && Mathf.Abs(spotAt.y - heardAt.y) < 1.5f ? spotAt : heardAt;
                            pathLeft = 0f;
                        }
                    }
                    else if (Move(dt, Pace(1.9f, 3.6f)) || modeTime > 70f)
                    {
                        standing = Random.Range(2.2f, 3.4f);
                    }
                    Touch(1.4f);
                    break;

                case Mode.Rage:
                    // towards the last thing it heard, not towards anybody
                    act = Act.Rage;
                    goal = heardAt;
                    Climb(false);
                    bool there = Move(dt, Pace(RunMorning, RunNight));
                    if (!Touch(1.7f) && (there && heardAgo > 1.2f || modeTime > 45f || room.Free < 0))
                    {
                        Lost();
                    }
                    break;

                case Mode.Carry:
                    Carrying(dt);
                    break;

                case Mode.Tie:
                    act = Act.Tie;
                    speed = 0f;
                    heading = Flat(room.SpotAt(spot) - nav);
                    var held = taken >= 0 ? All[taken] : null;
                    if (held == null || held.isPlayerDead)
                    {
                        taken = -1;
                        Enter(Mode.Leave);
                    }
                    else if (modeTime > TieSeconds)
                    {
                        room.HostTie(spot, taken);
                        taken = -1;
                        target = -1;
                        calm = 20f / Fierce;
                        // nobody can come for them: it is in no hurry to look in again
                        visit = VpPatients.NobodyComes(-1) ? Random.Range(75f, 110f) : Random.Range(60f, 100f);
                        Enter(Mode.Leave);
                    }
                    break;

                case Mode.Tend:
                    // the ropes were heard: it comes to look
                    act = Act.Calm;
                    goal = room.Home;
                    Climb(false);
                    if (InRoom(nav) && !passing && modeTime > 0.5f)
                    {
                        Move(dt, 2.6f);
                        act = Act.Watch;
                        target = Enumerable.Range(0, room.Count).Select(room.Who).FirstOrDefault(w => w >= 0);
                        waited += dt;
                        if (waited > 1.2f && waited - dt <= 1.2f)
                        {
                            Say(3, body.HeadAt);
                            Loose();
                        }
                        if (mode == Mode.Tend && waited > 5f)
                        {
                            // whoever kept still keeps what they have worked loose
                            if (room.Tugging)
                            {
                                Say(4, room.Home + Vector3.up);
                                room.HostTighten();
                            }
                            room.Noise = 0f;
                            calm = 14f;
                            Enter(Mode.Leave);
                        }
                    }
                    else
                    {
                        Move(dt, Pace(3f, 5f));
                        Touch(1.2f);
                    }
                    break;

                case Mode.Out:
                    OutThere(dt);
                    break;

                case Mode.Stunned:
                    act = Act.Pain;
                    speed = 0f;
                    Climb(false);
                    if (modeTime > stun)
                    {
                        // it felt where that came from
                        if (hurt >= 0 && Reachable(All[hurt]) && room.Free >= 0)
                        {
                            StartRage(All[hurt].transform.position);
                        }
                        else
                        {
                            Enter(outside ? Mode.Out : Mode.Roam);
                            goal = Round();
                        }
                    }
                    break;

                case Mode.Dead:
                    act = Act.Dead;
                    speed = 0f;
                    target = -1;
                    liftTo = 0f;
                    lift = Mathf.MoveTowards(lift, 0f, dt * 2.5f);
                    break;
            }
        }

        private const float RunMorning = 3.4f, RunNight = 6.8f;

        /// <summary>Nothing to hear where the noise was.</summary>
        private void Lost()
        {
            if (outside)
            {
                calm = 25f;
                Enter(Mode.Out);
                return;
            }
            Enter(Mode.Seek);
            Search();
            standing = Random.Range(2.2f, 3.4f);
        }

        private void Leave()
        {
            Enter(InRoom(nav) ? Mode.Leave : Mode.Roam);
            if (mode == Mode.Roam)
            {
                goal = Round();
            }
        }

        /// <summary>Somebody has been looking at it for long enough to be sure of it.</summary>
        private bool Stared(float dt, float range, out int by)
        {
            by = Watcher(range);
            seen = by >= 0 ? seen + dt : Mathf.Max(0f, seen - dt * 1.5f);
            if (seen < 0.9f)
            {
                return false;
            }
            seen = 0f;
            return by >= 0;
        }

        /// <summary>A free player on their feet in its room: back to bed. Whoever crouches in a corner may get away with it.</summary>
        private void Loose()
        {
            foreach (var p in All)
            {
                if (Fair(p) && p.isInsideFactory && !p.isCrouching && InRoom(p.transform.position))
                {
                    StartRage(p.transform.position);
                    return;
                }
            }
        }

        private readonly Queue<Vector3> rounds = new Queue<Vector3>();

        /// <summary>
        /// The next point of its rounds, out of the monsters' points. Not where it has just been; rather where it has heard something lately;
        /// and while it leaves somebody alone, well away from here.
        /// </summary>
        private Vector3 Round()
        {
            var nodes = outside ? RoundManager.Instance.outsideAINodes : RoundManager.Instance.insideAINodes;
            if (nodes == null || nodes.Length == 0)
            {
                return nav;
            }
            Vector3 best = nav;
            float score = -1e9f;
            for (int i = 0; i < 14; i++)
            {
                var n = nodes[Random.Range(0, nodes.Length)];
                if (n == null)
                {
                    continue;
                }
                var p = n.transform.position;
                float d = Vector3.Distance(p, nav), s = Random.value * 6f - (d < 9f ? 10f : 0f);
                s -= rounds.Any(o => (o - p).sqrMagnitude < 100f) ? 9f : 0f;
                s += calm > 0f ? Mathf.Clamp01(d / 45f) * 10f : -Mathf.Max(0f, d - 45f) * 0.2f;
                s += calm <= 0f && heardAgo < 90f ? 7f * Mathf.Clamp01(1f - Vector3.Distance(p, heardAt) / 25f) : 0f;
                if (s > score)
                {
                    score = s;
                    best = p;
                }
            }
            rounds.Enqueue(best);
            if (rounds.Count > 7)
            {
                rounds.Dequeue();
            }
            return best;
        }

        // ------------------------------------------------------------------ host: taking somebody

        private bool TryTake(PlayerControllerB p, float reach)
        {
            var chest = p.transform.position + Vector3.up * 1.3f;
            // from the ceiling its arms reach down
            float r = reach + (lift > 0.5f ? 1.3f : 0f);
            if ((Level(chest) - Level(nav)).magnitude > reach || (chest - (point + normal * 1.1f)).magnitude > r + 0.6f || p.inSpecialInteractAnimation || room.Free < 0
                || Physics.Linecast(point + normal * 1.1f, chest, Walls, QueryTriggerInteraction.Ignore))
            {
                return false;
            }
            Take((int)p.playerClientId);
            return true;
        }

        private void Take(int who)
        {
            taken = target = who;
            spot = room.Free;
            hurt = -1;
            Enter(Mode.Carry);
            heading = Flat(All[who].transform.position - nav);
            Say(3, body.HeadAt);
            Plugin.Log.LogInfo($"Pale one: took {All[who].playerUsername} to bed {spot}{(outside ? " from outside" : "")}.");
        }

        private int taken = -1;

        /// <summary>Mario and Leon have their own way of moving and cannot be held.</summary>
        private void HostRefused(int who)
        {
            if ((mode == Mode.Carry || mode == Mode.Tie) && taken == who)
            {
                Drop();
                calm = 10f;
                Enter(outside ? Mode.Out : Mode.Roam);
                goal = Round();
                Scream(1);
            }
        }

        /// <summary>They fought their way out of its hands: it is taken aback, and leaves them a head start.</summary>
        private void HostBroke(int who)
        {
            if (mode != Mode.Carry || taken != who)
            {
                return;
            }
            Plugin.Log.LogInfo($"Pale one: {All[who].playerUsername} broke free on the way after {modeTime:0} s.");
            Drop();
            passing = false;
            Say(1, body.HeadAt);
            stun = 3.2f;
            hurt = -1;
            calm = VpPatients.NobodyComes(who) ? 20f : 12f;
            Enter(Mode.Stunned);
        }

        /// <summary>The ropes are off: some time to get away before it hunts again.</summary>
        public void HostFreed(int who)
        {
            calm = Mathf.Max(calm, VpPatients.NobodyComes(who) ? 30f : 10f);
            visit = Mathf.Max(visit, 25f);
        }

        private void Drop()
        {
            taken = -1;
        }

        private void Carrying(float dt)
        {
            act = Act.Carry;
            // from above: first its hands come down, then the rest of it
            liftTo = modeTime < 0.7f && lift > 0.8f ? lift : 0f;
            var p = taken >= 0 ? All[taken] : null;
            if (p == null || p.isPlayerDead || !p.isPlayerControlled || spot < 0)
            {
                Drop();
                calm = 10f;
                Leave();
                return;
            }
            if (outside)
            {
                // back in by the front door
                goal = Entrance(true);
                bool there = Move(dt, Pace(4.2f, 6f));
                if (there || modeTime > 60f)
                {
                    Through(false);
                }
                return;
            }
            var bed = room.SpotAt(spot);
            goal = bed + room.SpotTurn(spot) * Vector3.forward * TieGap;
            bool arrived = Move(dt, modeTime < 1.5f ? 0f : Pace(3.8f, 5.6f));
            if (arrived && InRoom(nav) || modeTime > 90f)
            {
                nav = goal;
                heading = Flat(bed - goal);
                Enter(Mode.Tie);
                Say(3, body.HeadAt);
                Say(4, bed + Vector3.up);
                Say(6, bed);
            }
        }

        // ------------------------------------------------------------------ host: outside, after dark

        private float outLeft;
        private bool called;

        private static Vector3 Entrance(bool out_) => RoundManager.FindMainEntrancePosition(getTeleportPosition: true, getOutsideEntrance: out_);

        private void Through(bool out_)
        {
            outside = out_;
            var p = Entrance(out_);
            nav = NavMesh.SamplePosition(p, out var hit, 6f, NavMesh.AllAreas) ? hit.position : p;
            point = nav;
            normal = Vector3.up;
            lift = liftTo = 0f;
            way.Clear();
            pathLeft = 0f;
            passing = false;
            body.Jump();
            Plugin.Log.LogInfo($"Pale one: goes {(out_ ? "outside" : "inside")} at {nav:0}.");
        }

        /// <summary>Nobody left in the building who is not in bed, and it is dark: they are out there, and they are not well.</summary>
        private bool GoOutside()
        {
            if (!ModConfig.PaleOneOutside.Value || outside || TimeOfDay.Instance == null || TimeOfDay.Instance.normalizedTimeOfDay < VpLook.Night - 0.05f
                || All.Any(p => Fair(p) && p.isInsideFactory) || !All.Any(p => Fair(p) && !p.isInsideFactory && !p.isInHangarShipRoom))
            {
                return false;
            }
            Through(true);
            called = false;
            outLeft = 0f;
            Enter(Mode.Out);
            return true;
        }

        private void OutThere(float dt)
        {
            outLeft -= dt;
            int who = Choose(3000f);
            if (who < 0)
            {
                // all in the ship, or gone back in
                act = Act.Watch;
                target = -1;
                speed = 0f;
                if (modeTime > 6f && All.Any(p => Fair(p) && p.isInsideFactory))
                {
                    Through(false);
                    Enter(Mode.Roam);
                    goal = Round();
                }
                return;
            }
            target = who;
            var prey = All[who];
            var ship = StartOfRound.Instance.shipBounds != null ? StartOfRound.Instance.shipBounds.bounds.center : Vector3.zero;
            float home = Vector3.Distance(prey.transform.position, ship);
            if (!called && home < 48f && Vector3.Distance(nav, prey.transform.position) < 70f)
            {
                // almost there, and then that voice again; never from the far end of the road, where nobody hears it
                called = true;
                Say(2, body.HeadAt);
                Plugin.Log.LogInfo($"Pale one: screams at {nav:0}, {Vector3.Distance(nav, prey.transform.position):0} m from {prey.playerUsername}, who is {home:0} m from the ship.");
            }
            if (outLeft <= 0f)
            {
                outLeft = 5f;
                // beside their way, a stone's throw off
                var side = Quaternion.Euler(0f, Random.value < 0.5f ? 75f : -75f, 0f) * Flat(ship - prey.transform.position);
                var at = prey.transform.position + side * Random.Range(22f, 34f) - Flat(ship - prey.transform.position) * 6f;
                goal = NavMesh.SamplePosition(at, out var hit, 14f, NavMesh.AllAreas) ? hit.position : prey.transform.position - Flat(ship - prey.transform.position) * 25f;
                pathLeft = 0f;
                if (Vector3.Distance(nav, prey.transform.position) > 75f)
                {
                    Overtake(prey, ship);
                }
            }
            if (Stared(dt, 42f, out int by) && calm <= 0f)
            {
                StartRage(All[by].transform.position);
                return;
            }
            if (seen > 0.05f)
            {
                act = Act.Watch;
                speed = 0f;
                heading = Flat(prey.transform.position - nav);
                return;
            }
            bool still = Move(dt, Vector3.Distance(nav, goal) > 30f ? 9f : Pace(3f, 4.6f));
            act = still ? Act.Watch : Act.Calm;
            if (still)
            {
                heading = Flat(prey.transform.position - nav);
            }
        }

        /// <summary>The Cruiser is faster than it is. While nobody can see it go or come, it turns up further along the road.</summary>
        private void Overtake(PlayerControllerB prey, Vector3 ship)
        {
            var on = Flat(ship - prey.transform.position);
            for (int i = 0; i < 6; i++)
            {
                var at = prey.transform.position + on * Random.Range(30f, 60f) + Quaternion.Euler(0f, i % 2 == 0 ? 90f : -90f, 0f) * on * Random.Range(24f, 38f);
                if (NavMesh.SamplePosition(at, out var hit, 12f, NavMesh.AllAreas) && Hidden(hit.position) && Hidden(nav))
                {
                    nav = goal = point = hit.position;
                    way.Clear();
                    body.Jump();
                    Plugin.Log.LogInfo($"Pale one: further along at {nav:0}, {Vector3.Distance(nav, prey.transform.position):0} m from {prey.playerUsername}.");
                    return;
                }
            }
        }

        private static bool Hidden(Vector3 at)
        {
            foreach (var p in All)
            {
                if (!p.isPlayerControlled || p.isPlayerDead || p.isInsideFactory)
                {
                    continue;
                }
                var cam = p.gameplayCamera.transform;
                var d = at + Vector3.up * 2f - cam.position;
                if (Vector3.Angle(cam.forward, d) < 62f && d.magnitude < 160f && !Physics.Linecast(cam.position, at + Vector3.up * 2f, Walls | 1 << 11, QueryTriggerInteraction.Ignore))
                {
                    return false;
                }
            }
            return true;
        }

        // ------------------------------------------------------------------ host: hurt

        public void HostHit(int force, int who)
        {
            if (mode == Mode.Dead)
            {
                return;
            }
            hp -= force;
            hurt = who;
            Plugin.Log.LogInfo($"Pale one: hit for {force}, {hp} hp left (by {who}, while {mode}).");
            if (hp <= 0)
            {
                Drop();
                Enter(Mode.Dead);
                Say(5, body.HeadAt);
                if (ModConfig.PaleOneDeathFrees.Value)
                {
                    for (int i = 0; i < room.Count; i++)
                    {
                        if (room.Who(i) >= 0)
                        {
                            room.HostTie(i, -1);
                        }
                    }
                }
                return;
            }
            Say(1, body.HeadAt);
            // whoever it was carrying is free again
            Drop();
            passing = false;
            stun = 1.6f;
            Enter(Mode.Stunned);
        }

        /// <summary>Host: the arc of a zap gun is on it (every frame). It hangs there for as long as that lasts, and then goes for whoever did it.</summary>
        private void HostShock(int who)
        {
            if (mode == Mode.Dead)
            {
                return;
            }
            if (mode != Mode.Stunned)
            {
                Say(1, body.HeadAt);
                Drop();
                passing = false;
                stun = 0f;
                Enter(Mode.Stunned);
            }
            hurt = who;
            stun = Mathf.Max(stun, modeTime + 1.4f);
        }

        /// <summary>Host: a stun grenade went off. It lets go and cannot see for a while.</summary>
        public void HostDazzle(Vector3 at)
        {
            if (mode == Mode.Dead || (at - point).sqrMagnitude > 100f || Physics.Linecast(at + Vector3.up * 0.5f, point + normal * 1.2f, Walls, QueryTriggerInteraction.Ignore))
            {
                return;
            }
            Say(1, body.HeadAt);
            Drop();
            passing = false;
            stun = 6f;
            hurt = -1;
            Enter(Mode.Stunned);
        }

        public void HostBlast(Vector3 at, float range)
        {
            if ((at - point).sqrMagnitude < range * range && !Physics.Linecast(at + Vector3.up * 0.3f, point + normal * 1.2f, Walls, QueryTriggerInteraction.Ignore))
            {
                HostHit(6, -1);
            }
        }

        private void Send(float dt)
        {
            sendLeft -= dt;
            if (sendLeft > 0f)
            {
                return;
            }
            sendLeft = SendEvery;
            Net.ToAll("VpPale", w =>
            {
                w.WriteValueSafe(point);
                w.WriteValueSafe(normal);
                w.WriteValueSafe(forward);
                w.WriteValueSafe((byte)act);
                w.WriteValueSafe((sbyte)target);
                w.WriteValueSafe((sbyte)taken);
                w.WriteValueSafe(outside);
                w.WriteValueSafe(mode == Mode.Listen || mode == Mode.Seek || mode == Mode.Rage ? heardAt + Vector3.up * 1.2f : Vector3.zero);
            }, NetworkDelivery.ReliableSequenced);
        }

        // ------------------------------------------------------------------ tests

        public void Test(string what, int who)
        {
            if (!Net.IsHost)
            {
                return;
            }
            switch (what)
            {
                case "wake": sleep = 0f; break;
                case "seek": Out(); calm = 0f; heardAt = All[who].transform.position; heardAgo = 0f; Enter(Mode.Seek); Search(); break;
                case "rage": Out(); calm = 0f; StartRage(All[who].transform.position); break;
                case "ready": Out(); calm = 0f; Enter(Mode.Roam); goal = nav; break;
                case "stay": Out(); calm = 0f; Enter(Mode.Roam); waited = -9999f; way.Clear(); goal = nav; break;
                case "take": Take(who); break;
                case "tend": room.Noise = 1f; Enter(Mode.Tend); break;
                case "outside": Through(true); called = false; Enter(Mode.Out); break;
                case "hit": HostHit(1, who); break;
                case "kill": HostHit(99, who); break;
                case "here":
                    // right where that player stands, deaf until "stay" or "ready"
                    nav = goal = point = All[who].transform.position;
                    outside = !All[who].isInsideFactory;
                    way.Clear();
                    passing = false;
                    calm = 60f;
                    Enter(Mode.Roam);
                    waited = -9999f;
                    break;
                case "near":
                    var p = All[who].transform;
                    nav = NavMesh.SamplePosition(p.position - p.forward * 9f, out var hit, 6f, NavMesh.AllAreas) ? hit.position : nav;
                    outside = !All[who].isInsideFactory;
                    calm = 60f;
                    Enter(Mode.Roam);
                    goal = nav;
                    break;
            }
        }

        /// <summary>Test: from one point to another, deaf and calm.</summary>
        internal void DebugGo(Vector3 from, Vector3 to)
        {
            Out();
            nav = point = OnMesh(from, 3f, out var a) ? a : from;
            goal = OnMesh(to, 3f, out var b) ? b : to;
            way.Clear();
            passing = outside = false;
            calm = 60f;
            Enter(Mode.Roam);
        }

        private void Out()
        {
            if (InRoom(nav))
            {
                nav = room.Outside;
                passing = false;
            }
        }
    }

    [HarmonyPatch]
    internal static class PaleHarm
    {
        [HarmonyPostfix]
        [HarmonyPatch(typeof(StunGrenadeItem), nameof(StunGrenadeItem.StunExplosion))]
        private static void Stun(Vector3 explosionPosition)
        {
            if (Net.IsHost)
            {
                VpPale.Instance?.HostDazzle(explosionPosition);
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(Landmine), nameof(Landmine.SpawnExplosion))]
        private static void Blast(Vector3 explosionPosition, float damageRange)
        {
            if (Net.IsHost)
            {
                VpPale.Instance?.HostBlast(explosionPosition, Mathf.Max(damageRange, 4f));
            }
        }
    }

    /// <summary>What shovels, knives and shotguns hit, and what the game's noises reach.</summary>
    internal class PaleHitbox : MonoBehaviour, IHittable, INoiseListener, Items.IMortal
    {
        public bool Down => VpPale.Instance != null && VpPale.Instance.IsDown;

        public void DetectNoise(Vector3 noisePosition, float noiseLoudness, int timesPlayedInOneSpot, int noiseID) => VpPale.Instance?.OnNoise(noisePosition, noiseLoudness, noiseID);

        public bool Hit(int force, Vector3 hitDirection, PlayerControllerB playerWhoHit = null, bool playHitSFX = false, int hitID = -1)
        {
            byte f = (byte)Mathf.Clamp(force, 1, 100);
            sbyte who = playerWhoHit != null ? (sbyte)playerWhoHit.playerClientId : (sbyte)-1;
            Net.ToHost("VpPaleHit", w =>
            {
                w.WriteValueSafe(f);
                w.WriteValueSafe(who);
            });
            return true;
        }
    }
}

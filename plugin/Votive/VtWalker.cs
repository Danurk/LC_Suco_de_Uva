using System.Collections.Generic;
using System.Linq;
using GameNetcodeStuff;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace BowserMod.Votive
{
    /// <summary>
    /// What sleeps on the wall over the main entrance of the ruins and gets up when the black disc has covered the sun. It walks a closed way
    /// over the city (VtGait), slowly, and the sphere over its head looks for people: its light throws real shadows, and whoever stands in one
    /// is not there. Whoever stays in the light is stared at, then a leg comes down. Too far away for that, it takes the steps that are missing,
    /// on or back, and its light burns meanwhile.
    /// The host thinks and tells everybody; every copy moves the same body.
    /// </summary>
    internal class VtWalker : MonoBehaviour
    {
        private enum Is : byte { Asleep, Rising, Walking, Staring, Searching }

        public const float Range = 240f, HalfWide = 3.8f, HalfNarrow = 2.4f;
        private const float RiseTime = 17f, NoticeAfter = 0.85f, StrikeAfter = 2.7f, ShipRing = 24f;
        private const float AimTime = 1.75f, HitTime = 2.45f, StuckTime = 2f, BackTime = 3f;

        private static VtWalker instance;

        /// <summary>It is on its feet (or getting up).</summary>
        public static bool Up => instance != null && instance.state != Is.Asleep;

        /// <summary>It has noticed somebody.</summary>
        public static bool Hunting => instance != null && (instance.state == Is.Staring || instance.state == Is.Searching);
        private static readonly Vector3 ShipAt = new Vector3(3f, 0f, -14f);

        private VtGait.Body body;
        private VtMoon moon;
        private Transform lamp, beam;
        private Light spot;
        private HDAdditionalLightData spotData;
        private Renderer[] all;
        private Renderer eye, beamDraw;
        private MaterialPropertyBlock eyeBlock, beamBlock;
        private AudioSource hum, burn;
        private readonly bool[] wasUp = new bool[4];
        private bool hidden;
        private Transform spotOn;
        private readonly CapsuleCollider[] stand = new CapsuleCollider[4];
        private readonly GameObject[] scan = new GameObject[4];

        // the same on every copy
        private Is state;
        private float u, v, uFix, stateAt, glow, half = HalfWide, stare;
        private Vector3 gaze, gazeTo;
        private int target = -1, strikeLeg = -1;
        private Vector3 strikeAt;
        private float strikeTime = -100f, stopAt = -1f;
        private bool struck = true;
        private float bow, bowTo, bowSpeed;

        // host only
        private float tellIn, pickIn, exposure, locked, lost, searchLeft, burnIn, restUntil, readyAt;
        private Vector3 seenAt;
        private Vector3[] places;
        private bool off, calm;

        public static void RegisterMessages()
        {
            Net.On("VtWalk", (sender, r) =>
            {
                r.ReadValueSafe(out byte s);
                r.ReadValueSafe(out float at);
                r.ReadValueSafe(out Vector3 look);
                r.ReadValueSafe(out Vector3 to);
                r.ReadValueSafe(out int who);
                r.ReadValueSafe(out float stop);
                r.ReadValueSafe(out float bow);
                instance?.Hear((Is)s, at, look, to, who, stop, bow);
            });
            Net.On("VtWalkHit", (sender, r) =>
            {
                r.ReadValueSafe(out byte leg);
                r.ReadValueSafe(out Vector3 at);
                r.ReadValueSafe(out int who);
                instance?.HearHit(leg, at, who);
            });
        }

        public static void Create(VtMoon moon, Transform root)
        {
            if (root != null)
            {
                moon.gameObject.AddComponent<VtWalker>().Setup(moon, root);
            }
        }

        private void Setup(VtMoon owner, Transform root)
        {
            instance = this;
            moon = owner;
            body = new VtGait.Body(root);
            lamp = root.Find("VT_WalkerLight");
            beam = lamp.Find("Beam");
            lamp.SetParent(root.parent, true);
            spot = lamp.GetComponent<Light>();
            spotData = lamp.GetComponent<HDAdditionalLightData>();
            all = root.GetComponentsInChildren<Renderer>(true);
            eye = all.First(r => r.name == "Eye");
            beamDraw = beam.GetComponent<Renderer>();
            eyeBlock = new MaterialPropertyBlock();
            beamBlock = new MaterialPropertyBlock();
            hum = Loop("vw_hum", body.sun, 60f, 340f);
            spotOn = new GameObject("Vt.Spot").transform;
            spotOn.SetParent(root.parent, false);
            burn = Loop("vw_burn", spotOn, 6f, 55f);
            for (int i = 0; i < 4; i++)
            {
                // a leg that stands can be walked against
                var c = new GameObject("VT_WalkerFoot" + i) { layer = 11, tag = "Rock" };
                c.transform.SetParent(root.parent, false);
                stand[i] = c.AddComponent<CapsuleCollider>();
                stand[i].radius = 0.8f;
                stand[i].height = 26f;
                stand[i].center = new Vector3(0f, 12f, 0f);
                stand[i].enabled = false;
                var node = World.ScanNode.Create(c.transform, new Vector3(0f, 3f, 0f), "The Ancient", "It only sees what its light touches.", World.ScanNode.Danger, 1, 75);
                node.creatureScanID = World.Bestiary.Ancient.FileId;
                // only where a foot stands: while it sleeps nothing gives it away
                scan[i] = node.gameObject;
                scan[i].SetActive(false);
            }
            u = uFix = VtGait.RestU;
            gaze = gazeTo = new Vector3(-222f, -10f, -14f);
            root.gameObject.SetActive(true);
            Draw(0f);
        }

        private AudioSource Loop(string clip, Transform on, float min, float max)
        {
            var s = moon.Voice(clip, on, min, max);
            s.loop = true;
            s.volume = 0f;
            return s;
        }

        private void OnDestroy()
        {
            Shader.SetGlobalVector("_VtEye", Vector4.zero);
            if (instance == this)
            {
                instance = null;
            }
        }

        // ------------------------------------------------------------------ messages

        private void Tell()
        {
            tellIn = 0.5f;
            Net.ToAll("VtWalk", w =>
            {
                w.WriteValueSafe((byte)state);
                w.WriteValueSafe(u);
                w.WriteValueSafe(gaze);
                w.WriteValueSafe(gazeTo);
                w.WriteValueSafe(target);
                w.WriteValueSafe(stopAt);
                w.WriteValueSafe(bowTo);
            });
        }

        private void Hear(Is s, float at, Vector3 look, Vector3 to, int who, float stop, float bow)
        {
            if (Net.IsHost)
            {
                return;
            }
            uFix = at;
            gazeTo = to;
            target = who;
            bowTo = bow;
            if (stop >= 0f)
            {
                stopAt = stop;
            }
            if ((look - gaze).sqrMagnitude > 36f)
            {
                gaze = look;
            }
            Enter(s);
        }

        private void Set(Is s)
        {
            Enter(s);
            Tell();
        }

        private void Enter(Is s)
        {
            if (state == s)
            {
                return;
            }
            var was = state;
            state = s;
            stateAt = Time.time;
            if (s == Is.Rising)
            {
                Play("vw_wake", body.root.position, 130f, 900f, 1f);
            }
            else if (s == Is.Staring && was != Is.Staring)
            {
                Play("vw_notice", body.sun.position, 130f, 700f, 1f);
            }
            Plugin.Log.LogInfo($"The Ancient: {s} at {u:0} m{(target >= 0 ? " player " + target : "")}.");
        }

        private void Strike(int leg, Vector3 at)
        {
            Net.ToAll("VtWalkHit", w =>
            {
                w.WriteValueSafe((byte)leg);
                w.WriteValueSafe(at);
                w.WriteValueSafe(-1);
            });
        }

        /// <summary>leg 0-3: it comes down at a point (sent once more when the point is fixed); 9: the light burns a player.</summary>
        private void HearHit(byte leg, Vector3 at, int who)
        {
            if (leg == 9)
            {
                var p = GameNetworkManager.Instance.localPlayerController;
                if (p != null && (int)p.playerClientId == who && !p.isPlayerDead)
                {
                    p.DamagePlayer(9, true, true, CauseOfDeath.Burning);
                }
                return;
            }
            strikeAt = at;
            if (strikeLeg == leg && Time.time - strikeTime < HitTime)
            {
                return;
            }
            strikeLeg = leg;
            strikeTime = Time.time;
            struck = false;
            Play("vw_raise", at + Vector3.up * 25f, 40f, 300f, 1f);
        }

        // ------------------------------------------------------------------ every frame

        private void LateUpdate()
        {
            var sor = StartOfRound.Instance;
            var view = Halcyon.HcMoon.Viewed();
            if (sor == null || view == null || TimeOfDay.Instance == null || GameNetworkManager.Instance?.localPlayerController == null
                || body == null || body.sun == null || body.lower[3] == null) // (the moon is being taken away around it)
            {
                return;
            }
            float dt = Time.deltaTime;
            if (Net.IsHost)
            {
                Think(sor, dt);
            }
            Move(dt);
            Feet();
            var cam = sor.activeCamera != null ? sor.activeCamera.transform.position : view.gameplayCamera.transform.position;
            bool inside = view.isInsideFactory || cam.y < -100f;
            if (inside != hidden)
            {
                hidden = inside;
                foreach (var s in outside)
                {
                    // a step still ringing does not come in through the door
                    if (s != null)
                    {
                        s.mute = inside;
                    }
                }
                foreach (var r in all)
                {
                    r.forceRenderingOff = inside;
                }
            }
            Draw(dt);
            Sound(inside, view.isInHangarShipRoom, dt);
        }

        private float Rest => state == Is.Asleep ? Mathf.SmoothStep(0f, 1f, (Time.time - stateAt) / RiseTime) : state == Is.Rising ? 1f - Mathf.SmoothStep(0f, 1f, (Time.time - stateAt) / RiseTime) : 0f;

        private void Move(float dt)
        {
            if (state == Is.Walking)
            {
                v = Mathf.MoveTowards(v, VtGait.Speed, dt * 1.2f);
                stopAt = -1f;
                bowTo = 0f;
            }
            else if (state == Is.Staring || state == Is.Searching)
            {
                // it finishes its step and stops where all four feet are down; from there it may go on to a stop nearer to whoever it stares at
                const float a = 2.2f;
                float q = VtGait.Step / 4f;
                if (stopAt < 0f)
                {
                    float d = Mathf.Repeat((1f + VtGait.Swing * 4f) / 8f * VtGait.Step - u, q), need = v * v / (2f * a);
                    stopAt = Mathf.Repeat(u + (d < need ? d + q : d), VtGait.Length);
                    if (Net.IsHost)
                    {
                        // where it stops is the host's word: a copy a hair behind would choose the stop before
                        Tell();
                    }
                }
                float left = Ahead(stopAt), side = Mathf.Sign(left);
                left = Mathf.Abs(left);
                v = left < 0.03f ? 0f : v * side < 0f ? Mathf.MoveTowards(v, 0f, dt * a) : side * Mathf.Min(Mathf.MoveTowards(Mathf.Abs(v), VtGait.Speed, dt * 1.2f), Mathf.Sqrt(2f * a * left));
            }
            else
            {
                v = 0f;
            }
            u += v * dt;
            if (!Net.IsHost)
            {
                uFix += v * dt;
                float d = Mathf.DeltaAngle(u / VtGait.Length * 360f, uFix / VtGait.Length * 360f) / 360f * VtGait.Length;
                u = Mathf.Abs(d) > 25f ? uFix : u + d * Mathf.Min(1f, dt * 0.8f);
            }
            u = Mathf.Repeat(u, VtGait.Length);
            bow = Mathf.SmoothDamp(bow, state == Is.Asleep || state == Is.Rising ? 0f : bowTo, ref bowSpeed, 1.4f, 26f, dt);
            var to = gazeTo;
            float speed = 9.5f;
            if (state == Is.Staring && target >= 0 && target < StartOfRound.Instance.allPlayerScripts.Length)
            {
                to = Chest(StartOfRound.Instance.allPlayerScripts[target]);
                speed = 17f;
            }
            else if (state == Is.Searching)
            {
                float t = Time.time - stateAt;
                to = gazeTo + new Vector3(Mathf.Sin(t * 1.1f) * 5.5f, 0f, Mathf.Sin(t * 1.7f + 1f) * 5.5f);
                speed = 7f;
            }
            gaze = Vector3.MoveTowards(gaze, to, dt * speed * Mathf.Clamp((gaze - to).magnitude * 0.35f, 0.25f, 1f));
            float way = StrikeWay(out bool over);
            if (over)
            {
                strikeLeg = -1;
            }
            body.Pose(u, Rest, gaze, Time.time, strikeLeg, strikeLeg >= 0 ? strikeAt + Vector3.up * StrikeLift() : default, way, bow);
        }

        /// <summary>Metres of its way from here to there, less than nothing: behind it.</summary>
        private float Ahead(float there) => Mathf.DeltaAngle(u / VtGait.Length * 360f, there / VtGait.Length * 360f) / 360f * VtGait.Length;

        private float StrikeWay(out bool over)
        {
            float t = Time.time - strikeTime;
            over = strikeLeg >= 0 && t > HitTime + StuckTime + BackTime;
            return strikeLeg < 0 || over ? 0f : t < AimTime ? Mathf.SmoothStep(0f, 1f, t / AimTime) : t < HitTime + StuckTime ? 1f : 1f - Mathf.SmoothStep(0f, 1f, (t - HitTime - StuckTime) / BackTime);
        }

        private float StrikeLift()
        {
            float t = Time.time - strikeTime;
            if (t < HitTime)
            {
                // up over the head, a moment of nothing, then down
                return t < HitTime - 0.35f ? Mathf.SmoothStep(6f, 34f, t / AimTime) : 34f * (1f - Mathf.Pow((t - HitTime + 0.35f) / 0.35f, 2f));
            }
            return t < HitTime + StuckTime ? 0f : Mathf.Sin(Mathf.Clamp01((t - HitTime - StuckTime) / BackTime) * Mathf.PI) * 18f;
        }

        // ------------------------------------------------------------------ feet

        private void Feet()
        {
            var me = GameNetworkManager.Instance.localPlayerController;
            for (int i = 0; i < 4; i++)
            {
                bool up = body.swing[i] > 0f;
                if (wasUp[i] && !up && Rest < 0.5f && strikeLeg != i)
                {
                    Play("vw_step" + (1 + (i + body.round[i]) % 3), body.foot[i], 48f, 520f, 1f);
                    Shake(me, body.foot[i], 26f, 75f);
                    Crush(me, body.foot[i], 1.7f, 4.5f, 45);
                }
                else if (!wasUp[i] && up && (i + body.round[i]) % 2 == 0)
                {
                    Play("vw_creak" + (1 + body.round[i] % 2), body.root.position, 90f, 420f, 0.8f);
                }
                wasUp[i] = up;
                bool solid = !up && Rest < 0.5f && strikeLeg != i;
                if (solid)
                {
                    stand[i].transform.SetPositionAndRotation(body.foot[i], Quaternion.FromToRotation(Vector3.up, body.lower[i].position - body.foot[i]));
                }
                bool told = solid && state != Is.Asleep;
                if (scan[i].activeSelf != told)
                {
                    scan[i].SetActive(told);
                }
                if (stand[i].enabled != solid)
                {
                    stand[i].enabled = solid;
                }
            }
            if (!struck && strikeLeg >= 0 && Time.time - strikeTime >= HitTime)
            {
                struck = true;
                Play("vw_strike", strikeAt, 50f, 600f, 1f);
                Shake(me, strikeAt, 45f, 130f);
                Crush(me, strikeAt, 3.1f, 7f, 40);
                RoundManager.Instance.PlayAudibleNoise(strikeAt, 60f, 1f);
            }
        }

        private static void Shake(PlayerControllerB me, Vector3 at, float big, float small)
        {
            float d = me.isPlayerDead ? 1e9f : (me.transform.position - at).magnitude;
            if (d < small && !me.isInsideFactory)
            {
                HUDManager.Instance.ShakeCamera(d < big ? ScreenShakeType.Big : ScreenShakeType.Small);
            }
        }

        private static void Crush(PlayerControllerB me, Vector3 at, float kill, float hurt, int damage)
        {
            if (me.isPlayerDead || !me.isPlayerControlled || me.isInsideFactory || me.isInHangarShipRoom)
            {
                return;
            }
            var d = me.transform.position - at;
            float flat = new Vector2(d.x, d.z).magnitude;
            if (Mathf.Abs(d.y) > 3f || flat > hurt || Covered(me))
            {
                return;
            }
            var push = new Vector3(d.x, 0f, d.z).normalized * 9f + Vector3.up * 5f;
            if (flat < kill)
            {
                me.KillPlayer(push, true, CauseOfDeath.Crushing);
            }
            else
            {
                me.DamagePlayer(damage, true, true, CauseOfDeath.Crushing);
                me.externalForceAutoFade += push;
            }
        }

        // ------------------------------------------------------------------ light and sound

        private void Draw(float dt)
        {
            float t = Time.time - stateAt;
            float want = state == Is.Asleep || calm ? 0f : state == Is.Rising ? Mathf.InverseLerp(RiseTime * 0.55f, RiseTime, t) : 1f;
            glow = Mathf.MoveTowards(glow, want, dt * 0.35f);
            stare = Mathf.MoveTowards(stare, state == Is.Staring ? 1f : 0f, dt * 0.8f);
            half = Mathf.Lerp(HalfWide, HalfNarrow, stare);
            var from = body.sunAt;
            var dir = (gaze - from).normalized;
            bool on = glow > 0.01f && !hidden;
            spot.enabled = on;
            beam.gameObject.SetActive(on);
            eyeBlock.SetColor("_EmissiveColor", Color.white * Mathf.Lerp(0f, 6f + 5f * stare, glow));
            eye.SetPropertyBlock(eyeBlock);
            Shader.SetGlobalVector("_VtEye", new Vector4(from.x, from.y, from.z, glow));
            spotOn.position = gaze;
            if (!on)
            {
                return;
            }
            lamp.SetPositionAndRotation(from + dir * 1.7f * VtGait.Size, Quaternion.LookRotation(dir));
            spotData.SetSpotAngle(half * 2f, 62f);
            spotData.intensity = glow * Mathf.Lerp(330000f, 620000f, stare);
            // the cone in the air ends where it meets the ground
            float len = Mathf.Min((gaze - from).magnitude + 8f, Range);
            float r = Mathf.Tan(half * Mathf.Deg2Rad) * len;
            beam.localScale = new Vector3(r, r, len);
            beamBlock.SetFloat("_Power", glow * Mathf.Lerp(1.6f, 2.8f, stare));
            beamDraw.SetPropertyBlock(beamBlock);
        }

        private void Sound(bool inside, bool ship, float dt)
        {
            float k = inside ? 0f : (ship ? 0.35f : 1f) * Mathf.Clamp01(ModConfig.VotiveAmbienceVolume.Value * 1.4f);
            Volume(hum, k * glow * 0.8f, dt);
            Volume(burn, k * stare * 0.9f, dt);
            hum.pitch = 1f + 0.12f * stare;
        }

        private readonly List<AudioSource> outside = new List<AudioSource>();
        private EntranceTeleport[] doors = new EntranceTeleport[0];
        private float doorsAt = -100f;

        /// <summary>The last thing heard from below, for the tests.</summary>
        public static string Below { get; private set; } = "nothing";

        /// <summary>
        /// The rooms lie some 220 m under the plain, and its steps carry 520 m: they used to be as loud down there as if it stood in the next room.
        /// Now nothing of it is heard inside, but for a dull thud from above near a way out, and only while it walks near that same way out.
        /// </summary>
        private void Play(string clip, Vector3 at, float min, float max, float volume)
        {
            if (!hidden)
            {
                outside.RemoveAll(s => s == null);
                outside.Add(moon.PlayAt(clip, at, min, max, volume));
                return;
            }
            var ear = StartOfRound.Instance.activeCamera != null ? StartOfRound.Instance.activeCamera.transform.position : Vector3.zero;
            if (!clip.StartsWith("vw_step") && clip != "vw_strike" && clip != "vw_wake" || ear == Vector3.zero)
            {
                return;
            }
            if (Time.time - doorsAt > 10f)
            {
                doorsAt = Time.time;
                doors = FindObjectsOfType<EntranceTeleport>();
            }
            EntranceTeleport way = null;
            float near = 42f;
            foreach (var e in doors)
            {
                if (e != null && !e.isEntranceToBuilding && (e.transform.position - ear).magnitude < near)
                {
                    near = (e.transform.position - ear).magnitude;
                    way = e;
                }
            }
            if (way == null)
            {
                return;
            }
            float far = 1e9f;
            foreach (var e in doors)
            {
                if (e != null && e.isEntranceToBuilding && e.entranceId == way.entranceId)
                {
                    var d = e.transform.position - at;
                    far = Mathf.Min(far, new Vector2(d.x, d.z).magnitude);
                }
            }
            float loud = 0.6f * Mathf.InverseLerp(42f, 14f, near) * Mathf.InverseLerp(210f, 50f, far);
            Below = $"{clip} at {loud:0.00}, {near:0} m from way out {way.entranceId}, it walks {far:0} m from there";
            if (loud > 0.02f)
            {
                moon.PlayAt(clip, way.transform.position + Vector3.up * 9f, 20f, 90f, loud, 260f);
            }
        }

        private static void Volume(AudioSource s, float to, float dt)
        {
            s.volume = Mathf.MoveTowards(s.volume, to, dt * 0.8f);
            if (s.volume > 0.001f && !s.isPlaying)
            {
                s.Play();
            }
            else if (s.volume <= 0.001f && s.isPlaying)
            {
                s.Pause();
            }
        }

        // ------------------------------------------------------------------ host: what it sees and does

        private static Vector3 Chest(PlayerControllerB p) => p.transform.position + Vector3.up * (p.isCrouching ? 0.9f : 1.5f);

        private bool Wanted(PlayerControllerB p) => p != null && p.isPlayerControlled && !p.isPlayerDead && !p.isInsideFactory && !p.isInHangarShipRoom && p.transform.position.y > -60f
            && new Vector2(p.transform.position.x - ShipAt.x, p.transform.position.z - ShipAt.z).magnitude > ShipRing;

        /// <summary>Nothing between the sphere and head or chest: somebody in a shadow is not there.</summary>
        private bool Clear(PlayerControllerB p)
        {
            var from = body.sunAt;
            var chest = Chest(p);
            return Free(from, chest) || Free(from, chest + Vector3.up * (p.isCrouching ? 0.5f : 0.8f));
        }

        private static bool Free(Vector3 a, Vector3 b) => !Physics.Linecast(a + (b - a).normalized * 3f * VtGait.Size, b, 1 << 8, QueryTriggerInteraction.Ignore);

        private bool InLight(PlayerControllerB p)
        {
            var d = Chest(p) - body.sunAt;
            return d.magnitude < Range && Vector3.Angle(gaze - body.sunAt, d) < half + 0.25f && Clear(p);
        }

        private void Think(StartOfRound sor, float dt)
        {
            tellIn -= dt;
            if (tellIn <= 0f)
            {
                Tell();
            }
            if (state == Is.Asleep)
            {
                bool black = VtMoon.DayTime >= VtLook.Black || TimeOfDay.Instance.currentLevelWeather == LevelWeatherType.Eclipsed;
                if (!sor.shipHasLanded || off)
                {
                    readyAt = Time.time + 25f;
                }
                else if (ModConfig.VotiveWalker.Value && black && Time.time > readyAt)
                {
                    Set(Is.Rising);
                }
                return;
            }
            if (state == Is.Rising)
            {
                if (Time.time - stateAt > RiseTime)
                {
                    pickIn = 0f;
                    Set(Is.Walking);
                }
                return;
            }
            if (calm)
            {
                // it walks home, sees nobody any more and lies down
                target = -1;
                exposure = 0f;
                gazeTo = body.root.position + body.root.forward * 45f;
                if (state != Is.Walking)
                {
                    if (strikeLeg < 0)
                    {
                        Set(Is.Walking);
                    }
                    return;
                }
                float left = Mathf.Repeat(VtGait.RestU - u, VtGait.Length);
                if (left < 0.4f || left > VtGait.Length - 0.4f)
                {
                    u = VtGait.RestU;
                    v = 0f;
                    off = true;
                    Set(Is.Asleep);
                }
                return;
            }
            var players = sor.allPlayerScripts;
            PlayerControllerB lit = null;
            foreach (var p in players)
            {
                if (Wanted(p) && InLight(p) && (lit == null || (Chest(p) - gaze).sqrMagnitude < (Chest(lit) - gaze).sqrMagnitude))
                {
                    lit = p;
                }
            }
            if (state == Is.Walking || state == Is.Searching)
            {
                exposure = lit != null ? exposure + dt * (state == Is.Searching ? 2.2f : 1f) * (VtFalcon.With(lit) ? 2f : 1f) : Mathf.Max(0f, exposure - dt * 0.7f);
                if (exposure >= NoticeAfter && Time.time > restUntil)
                {
                    exposure = 0f;
                    lost = 0f;
                    locked = state == Is.Searching ? locked * 0.5f : 0f;
                    target = (int)lit.playerClientId;
                    Set(Is.Staring);
                    return;
                }
                if (state == Is.Searching)
                {
                    searchLeft -= dt;
                    if (searchLeft <= 0f && strikeLeg < 0)
                    {
                        target = -1;
                        pickIn = 0f;
                        Set(Is.Walking);
                    }
                    return;
                }
                pickIn -= dt;
                if (pickIn <= 0f)
                {
                    Pick(players);
                }
                return;
            }
            // staring
            var who = target >= 0 && target < players.Length ? players[target] : null;
            bool seen = who != null && Wanted(who) && Clear(who) && (Chest(who) - body.sunAt).magnitude < Range;
            if (seen)
            {
                seenAt = who.transform.position;
                lost = 0f;
                if (InLight(who))
                {
                    locked += dt;
                }
            }
            else
            {
                lost += dt;
            }
            Aim(who, seen);
            bool coming = seen && locked > 1f && Come(who);
            if (lost > 1.3f)
            {
                gazeTo = seenAt + Vector3.up;
                searchLeft = 7f;
                Set(Is.Searching);
                return;
            }
            if (locked < StrikeAfter || !seen || strikeLeg >= 0 || Time.time - strikeTime < HitTime + StuckTime + BackTime + 1.5f)
            {
                return;
            }
            // it does not lift a leg at somebody under a roof: only its light gets in there
            int leg = Covered(who) ? -1 : Near(who.transform.position);
            if (leg >= 0)
            {
                if (Mathf.Abs(v) < 0.2f && body.swing.All(s => s <= 0f))
                {
                    aimFixed = false;
                    Strike(leg, Ground(who.transform.position));
                }
                return;
            }
            burnIn -= dt;
            if (burnIn <= 0f && InLight(who))
            {
                burnIn = coming ? 1.4f : 0.7f;
                int id = target;
                Net.ToAll("VtWalkHit", w =>
                {
                    w.WriteValueSafe((byte)9);
                    w.WriteValueSafe(who.transform.position);
                    w.WriteValueSafe(id);
                });
            }
        }

        private float beyondIn;

        /// <summary>Host: is there room for the body between the rocks when it bows down there?</summary>
        private static bool Room(float at, float low)
        {
            var p = VtGait.At(at) + Vector3.down * low;
            var f = Quaternion.Euler(0f, VtGait.Turn(at).eulerAngles.y, 0f) * Vector3.forward * 21f;
            return !Physics.CheckCapsule(p + f, p - f, 11f, 1 << 8, QueryTriggerInteraction.Ignore);
        }

        /// <summary>No leg reaches whoever it stares at from where it stands: it bows down to them, or takes the steps that are missing. True while it is on its way.</summary>
        private bool Come(PlayerControllerB who)
        {
            if (stopAt < 0f || strikeLeg >= 0 || Covered(who))
            {
                return false;
            }
            var at = who.transform.position;
            if (!(v == 0f && Near(at) >= 0) && Time.time > beyondIn && !VtGait.Reaches(stopAt, at, bowTo))
            {
                float low = VtGait.Bow(stopAt, at, Room), to = stopAt;
                if (low < 0f)
                {
                    // a few steps upright, or else to the nearest place on its whole way
                    to = VtGait.Nearer(stopAt, at);
                    low = 0f;
                    if (to < 0f)
                    {
                        to = VtGait.Nearest(stopAt, at, out low, Room);
                    }
                }
                if (to < 0f)
                {
                    beyondIn = Time.time + 2f;
                    Plugin.Log.LogInfo($"The Ancient: player {who.playerClientId} at {at} is beyond every leg, only its light burns there.");
                    return false;
                }
                Plugin.Log.LogInfo($"The Ancient: no leg reaches player {who.playerClientId} at {at} from {stopAt:0} m, it {(to != stopAt ? $"goes to {to:0} m" : "stays")}{(low > 0f ? $" and bows {low:0} m" : "")}.");
                if (low > bowTo + 5f)
                {
                    Play("vw_creak1", body.root.position, 130f, 600f, 1f);
                }
                stopAt = to;
                bowTo = low;
                Tell();
            }
            return Mathf.Abs(Ahead(stopAt)) > 0.03f || Mathf.Abs(bow - bowTo) > 1f;
        }

        private bool aimFixed = true;

        /// <summary>While the leg goes up its point follows whoever it is meant for; from then on it is fixed.</summary>
        private void Aim(PlayerControllerB who, bool seen)
        {
            if (strikeLeg < 0 || aimFixed)
            {
                return;
            }
            if (Time.time - strikeTime >= AimTime - 0.05f)
            {
                aimFixed = true;
                Strike(strikeLeg, seen && !Covered(who) ? Ground(who.transform.position) : strikeAt);
            }
            else if (seen && !Covered(who))
            {
                strikeAt = Ground(who.transform.position);
            }
        }

        /// <summary>A roof over the head: neither a step nor the strike comes through stone. Its own feet are on another layer and do not count.</summary>
        private static bool Covered(PlayerControllerB p)
        {
            var head = p.transform.position + Vector3.up * 1.2f;
            int over = 0;
            for (int i = 0; i < 5; i++)
            {
                var side = i == 0 ? Vector3.zero : Quaternion.Euler(0f, 90f * i, 0f) * Vector3.forward * 0.45f;
                if (Physics.Raycast(head + side, Vector3.up, 40f, 1 << 8, QueryTriggerInteraction.Ignore))
                {
                    over++;
                }
            }
            return over >= 3;
        }

        private static Vector3 Ground(Vector3 p) => Physics.Raycast(p + Vector3.up * 1.5f, Vector3.down, out var h, 12f, 1 << 8 | 1 << 11, QueryTriggerInteraction.Ignore) ? h.point : p;

        /// <summary>The leg that reaches a point, the nearest one; -1: none does.</summary>
        private int Near(Vector3 p)
        {
            int best = -1;
            float least = VtGait.ReachFlat;
            for (int i = 0; i < 4; i++)
            {
                var hip = body.root.TransformPoint(VtGait.Hip[i]);
                var d = p - hip;
                float flat = new Vector2(d.x, d.z).magnitude;
                if (flat < least && d.magnitude < VtGait.ReachLeg && d.y < -50f)
                {
                    least = flat;
                    best = i;
                }
            }
            return best;
        }

        /// <summary>The next place to look at: somewhere a person could be, in sight, not far from the last one; now and then nearer to somebody.</summary>
        private void Pick(PlayerControllerB[] players)
        {
            pickIn = Random.Range(2.6f, 4.6f);
            if (places == null)
            {
                places = GameObject.FindGameObjectsWithTag("OutsideAINode").Select(n => n.transform.position + Vector3.up).Where(p => p.y > -60f && new Vector2(p.x - ShipAt.x, p.z - ShipAt.z).magnitude > ShipRing + 4f).ToArray();
            }
            var from = body.sunAt;
            // the sun on the falcon's head answers its light: it looks for whoever carries that first
            var near = players.Where(Wanted).OrderBy(p => (p.transform.position - from).sqrMagnitude * (VtFalcon.With(p) ? 0.1f : 1f)).FirstOrDefault();
            bool drawn = near != null && (near.transform.position - from).magnitude < 190f && Random.value < (VtFalcon.With(near) ? 0.7f : 0.4f);
            float best = 1e9f;
            var at = Vector3.zero;
            for (int k = 0; k < 40 && places.Length > 0; k++)
            {
                var p = places[Random.Range(0, places.Length)];
                float d = new Vector2(p.x - from.x, p.z - from.z).magnitude;
                if (d > 125f || !Free(from, p))
                {
                    continue;
                }
                float cost = Mathf.Max(0f, (p - gaze).magnitude - 14f) * 0.5f + Mathf.Max(0f, d - 75f) * 0.4f + Random.Range(0f, 14f) + (drawn ? Mathf.Abs((p - near.transform.position).magnitude - 6f) * 1.5f : 0f);
                if (cost < best)
                {
                    best = cost;
                    at = p;
                }
            }
            if (best > 1e8f)
            {
                // nothing in sight: down in front of itself
                at = from + body.root.forward * 50f;
                at.y = 0f;
                pickIn = 2f;
            }
            gazeTo = at;
            Tell();
        }

        // ------------------------------------------------------------------ tests

        /// <summary>giant | giant wake | giant to METRES | giant look x y z [seconds] | giant off (it stays asleep) | giant sleep.</summary>
        /// <summary>The idol was pleased (every client): it goes back to its place and stays there for the rest of the day.</summary>
        public static void Calm()
        {
            var w = instance;
            if (w == null || w.calm)
            {
                return;
            }
            w.calm = true;
            if (w.state == Is.Asleep)
            {
                w.off = true;
            }
            Plugin.Log.LogInfo("The Ancient: calm for the rest of the day.");
        }

        /// <summary>Quick check (World/TestTour): the player in the open near it, or under the nearest roof, and its light on them.</summary>
        public static string TourPlace(bool roof)
        {
            var w = instance;
            var p = GameNetworkManager.Instance.localPlayerController;
            if (w == null || w.off)
            {
                return "(it is not here today)";
            }
            if (w.state == Is.Asleep)
            {
                w.Set(Is.Rising);
            }
            float Far(Vector3 at) => Vector3.ProjectOnPlane(at - w.body.root.position, Vector3.up).magnitude;
            var spots = roof
                ? FindObjectsOfType<Transform>().Where(t => t.name == "VT_Shade").Select(t => t.position)
                : GameObject.FindGameObjectsWithTag("OutsideAINode").Select(n => n.transform.position).Where(at => at.y > -60f && Far(at) > 14f && Free(w.body.sunAt, at + Vector3.up * 1.5f));
            foreach (var at in spots.OrderBy(Far).Take(24).ToList())
            {
                var ground = Physics.Raycast(at + Vector3.up * 0.8f, Vector3.down, out var hit, 8f, 1 << 8, QueryTriggerInteraction.Ignore) ? hit.point : at;
                var to = Vector3.ProjectOnPlane(w.body.root.position - ground, Vector3.up);
                p.isInElevator = p.isInHangarShipRoom = false;
                World.PlayerWarp.WarpLocal(ground + Vector3.up * 0.15f, to.sqrMagnitude > 1f ? Quaternion.LookRotation(to).eulerAngles.y : 0f, false, false);
                if (Covered(p) == roof)
                {
                    w.gaze = w.gazeTo = ground + Vector3.up;
                    w.pickIn = 10f;
                    w.Tell();
                    return "";
                }
            }
            return roof ? "(no roof near it now, press left arrow again in a moment)" : "(no open ground near it now, press left arrow again in a moment)";
        }

        public static string Debug(string[] a)
        {
            var w = instance;
            if (w == null)
            {
                return "giant: none here";
            }
            float F(int i) => float.Parse(a[i], System.Globalization.CultureInfo.InvariantCulture);
            if (a.Length > 1 && Net.IsHost)
            {
                switch (a[1])
                {
                    case "spots":
                    {
                        // places people walk near it, in its sight and out of it
                        var all = GameObject.FindGameObjectsWithTag("OutsideAINode").Select(n => n.transform.position).Where(p => p.y > -60f && (p - w.body.root.position).magnitude < 165f).OrderBy(p => (p - w.body.root.position).magnitude).ToArray();
                        string L(bool seen) => string.Join(" ", all.Where(p => Free(w.body.sunAt, p + Vector3.up * 1.5f) == seen).Take(7).Select(p => $"{p.x:0.0},{p.y:0.0},{p.z:0.0}(leg {w.Near(p)})".Replace(',', '/')));
                        return $"giant spots: open {L(true)} | hidden {L(false)}";
                    }
                    case "off": w.off = true; break;
                    case "wake": w.off = false; w.Set(Is.Rising); break;
                    case "sleep": w.off = true; w.u = VtGait.RestU; w.v = 0f; w.target = -1; w.Set(Is.Asleep); break;
                    case "to": w.u = F(2); w.strikeLeg = -1; w.strikeTime = -100f; w.stopAt = -1f; w.exposure = w.locked = 0f; w.target = -1; if (w.state != Is.Walking) { w.Set(Is.Walking); } w.Tell(); break;
                    case "look": w.gaze = w.gazeTo = new Vector3(F(2), F(3), F(4)); w.pickIn = a.Length > 5 ? F(5) : 8f; w.Tell(); break;
                }
            }
            var me = GameNetworkManager.Instance.localPlayerController;
            return $"giant: heard inside: {Below}; {w.state} at {w.u:0.0} of {VtGait.Length:0} v {w.v:0.0} body {w.body.root.position} sun {w.body.sunAt} gaze {w.gaze} bow {w.bow:0.0}/{w.bowTo:0} target {w.target} exposure {w.exposure:0.00} locked {w.locked:0.0} lost {w.lost:0.0} leg {w.strikeLeg} glow {w.glow:0.00} half {w.half:0.0} | me wanted {w.Wanted(me)} clear {w.Clear(me)} lit {w.InLight(me)}";
        }
    }
}

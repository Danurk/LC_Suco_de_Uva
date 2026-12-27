using System.Collections.Generic;
using System.Linq;
using BowserMod.Company;
using BowserMod.Halcyon;
using BowserMod.World;
using GameNetcodeStuff;
using HarmonyLib;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.UI;

namespace BowserMod.Gallifrey
{
    /// <summary>
    /// The Weeping Angels. What walks is the game's coil-head (it already has the one rule that matters: it only moves while nobody looks),
    /// what one sees is one of the stone women that stand about in every hall. One of them wakes up, her plinth stays empty, and from then on
    /// nobody ever sees her move: her picture is only put somewhere else, in another pose, while it is out of everybody's own sight.
    /// Whoever stares at her for long enough has to blink. Her first touch of the day only sends one somewhere else, without what one carried.
    /// </summary>
    [HarmonyPatch]
    internal class GaAngels : MonoBehaviour
    {
        private class Statue
        {
            public Transform at;
            public Collider solid;
            public string pose;
            public bool gone;
        }

        private static readonly AccessTools.FieldRef<SpringManAI, bool> Stopping = AccessTools.FieldRefAccess<SpringManAI, bool>("stoppingMovement");
        private static readonly AccessTools.FieldRef<SpringManAI, bool> Resting = AccessTools.FieldRefAccess<SpringManAI, bool>("setOnCooldown");
        private static readonly AccessTools.FieldRef<SpringManAI, float> HitTimer = AccessTools.FieldRefAccess<SpringManAI, float>("hitPlayerTimer");
        private static readonly AccessTools.FieldRef<SpringManAI, float> SinceHit = AccessTools.FieldRefAccess<SpringManAI, float>("timeSinceHittingPlayer");

        private static readonly Dictionary<SpringManAI, GaAngels> awake = new Dictionary<SpringManAI, GaAngels>();
        private static readonly List<Statue> statues = new List<Statue>();
        /// <summary>Which statue an angel comes from, told by the host (network id -> number of the statue).</summary>
        private static readonly Dictionary<ulong, int> from = new Dictionary<ulong, int>();
        /// <summary>Until when a player's eyes are closed.</summary>
        private static readonly Dictionary<PlayerControllerB, float> blind = new Dictionary<PlayerControllerB, float>();
        private static GaAngels looking;

        private SpringManAI ai;
        private Transform shown, body;
        private readonly Dictionary<string, GameObject> poses = new Dictionary<string, GameObject>();
        private string pose;
        private bool home, seen, linked;
        private int seenFrame = -1;
        private Vector3 last, homeAt;
        private float speed, travelled, unseenFor, stingAt = -100f, dimAt = -100f;
        private AudioSource drag;

        /// <summary>Is she in anybody's sight, as far as this client can tell?</summary>
        public bool Seen => SeenByAnyone();

        public static int Awake_ => awake.Keys.Count(a => a != null);

        // ------------------------------------------------------------------ messages

        public static void RegisterMessages()
        {
            Net.On("GaWake", (sender, r) =>
            {
                r.ReadValueSafe(out ulong id);
                r.ReadValueSafe(out int which);
                from[id] = which;
            });
            Net.On("GaMoved", (sender, r) =>
            {
                r.ReadValueSafe(out ulong id);
                r.ReadValueSafe(out Vector3 to);
                var a = awake.Values.FirstOrDefault(x => x != null && x.ai != null && x.ai.NetworkObject != null && x.ai.NetworkObject.NetworkObjectId == id);
                if (a == null || Net.IsHost)
                {
                    return;
                }
                // at once: the game would let her glide there, through every wall
                a.ai.serverPosition = to;
                a.ai.transform.position = to;
                a.last = to;
            });
            Net.On("GaBlink", (sender, r) =>
            {
                r.ReadValueSafe(out int who);
                if (Net.IsHost && sender != Net.LocalId)
                {
                    Net.ToAll("GaBlink", w => w.WriteValueSafe(who), except: sender);
                }
                var all = StartOfRound.Instance.allPlayerScripts;
                if (who >= 0 && who < all.Length)
                {
                    blind[all[who]] = Time.time + GaAngelWatch.Closed;
                }
            });
        }

        // ------------------------------------------------------------------ the statues of the day

        public static void Begin(GaArk ark, Transform[] all)
        {
            statues.Clear();
            from.Clear();
            blind.Clear();
            var solids = ark.Dungeon.GetComponentsInChildren<BoxCollider>(true).Where(c => c.name == "statue").ToList();
            foreach (var t in all.Where(t => t.name == "CR_Statue"))
            {
                var mesh = t.GetComponentInChildren<MeshFilter>(true);
                statues.Add(new Statue
                {
                    at = t,
                    solid = solids.FirstOrDefault(c => Mathf.Abs(c.transform.position.x - t.position.x) < 0.3f && Mathf.Abs(c.transform.position.z - t.position.z) < 0.3f && Mathf.Abs(c.transform.position.y - t.position.y) < 2.4f),
                    pose = mesh != null && mesh.sharedMesh != null ? mesh.sharedMesh.name.Replace("Angel_", "") : "weep",
                });
            }
            ark.gameObject.AddComponent<GaAngelWatch>();
        }

        /// <summary>Host: more of them wake up than the hour would allow.</summary>
        public static void HostStir(int more)
        {
            if (Net.IsHost && GaAngelWatch.Instance != null)
            {
                GaAngelWatch.Instance.Stir(more);
            }
        }

        private static IEnumerable<PlayerControllerB> Living() => StartOfRound.Instance.allPlayerScripts.Where(p => p != null && p.isPlayerControlled && !p.isPlayerDead && p.isInsideFactory);

        /// <summary>Test: a certain statue, or any.</summary>
        public static void DebugWake(int which)
        {
            var coil = Resources.FindObjectsOfTypeAll<EnemyType>().FirstOrDefault(e => e.name == "SpringMan");
            if (which < 0)
            {
                HostWake(coil);
            }
            else if (which < statues.Count && !statues[which].gone)
            {
                HostWake(coil, which);
            }
        }

        /// <summary>Host: one of the statues that nobody sees and nobody stands next to.</summary>
        public static bool HostWake(EnemyType coil, int only = -1)
        {
            var people = Living().ToList();
            var free = new List<(int i, float near)>();
            for (int i = 0; i < statues.Count; i++)
            {
                var s = statues[i];
                if (s.gone || s.at == null)
                {
                    continue;
                }
                float near = people.Count == 0 ? 60f : people.Min(p => (p.transform.position - s.at.position).magnitude);
                if (i == only || only < 0 && near > 15f && !people.Any(p => PlayerSees(p, s.at.position)))
                {
                    free.Add((i, near));
                }
            }
            if (free.Count == 0)
            {
                return false;
            }
            // one of those that are nearest, but not always the nearest
            var pick = free.OrderBy(f => f.near).Take(5).ElementAt(Random.Range(0, Mathf.Min(5, free.Count)));
            var statue = statues[pick.i];
            if (!NavMesh.SamplePosition(statue.at.position, out var ground, 3f, -1))
            {
                statue.gone = true;
                return false;
            }
            var made = RoundManager.Instance.SpawnEnemyGameObject(ground.position, statue.at.eulerAngles.y, -1, coil);
            if (!made.TryGet(out var net))
            {
                return false;
            }
            statue.gone = true;
            ulong id = net.NetworkObjectId;
            int which = pick.i;
            Net.ToAll("GaWake", w =>
            {
                w.WriteValueSafe(id);
                w.WriteValueSafe(which);
            });
            Plugin.Log.LogInfo($"Gallifrey: a statue is awake at {statue.at.position} ({statue.at.GetComponentInParent<DunGen.Tile>()?.name}), {pick.near:0} m from the nearest player; {Awake_ + 1} in all.");
            return true;
        }

        public static GaAngels Closest(Vector3 at, float reach) => awake.Values.Where(a => a != null && a.ai != null && a.ai.currentBehaviourStateIndex == 1 && (a.ai.transform.position - at).sqrMagnitude < reach * reach)
            .OrderBy(a => (a.ai.transform.position - at).sqrMagnitude).FirstOrDefault();

        // ------------------------------------------------------------------ the coil-head under the stone

        [HarmonyPostfix]
        [HarmonyPatch(typeof(EnemyAI), "Start")]
        private static void AfterStart(EnemyAI __instance)
        {
            if (!(__instance is SpringManAI coil) || GaArk.Poses == null || StartOfRound.Instance == null || !GaLevel.Is(StartOfRound.Instance.currentLevel))
            {
                return;
            }
            try
            {
                coil.gameObject.AddComponent<GaAngels>().Setup(coil);
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogError("Gallifrey: the angel stays a coil-head: " + e);
            }
        }

        private void Setup(SpringManAI coil)
        {
            ai = coil;
            awake[coil] = this;
            foreach (var r in coil.GetComponentsInChildren<Renderer>(true))
            {
                // the dot on the ship's map stays
                if (r.gameObject.layer != 14)
                {
                    r.forceRenderingOff = true;
                }
            }
            foreach (var a in coil.GetComponentsInChildren<AudioSource>(true))
            {
                a.mute = true;
            }
            foreach (var node in coil.GetComponentsInChildren<ScanNodeProperties>(true))
            {
                node.headerText = "Weeping Angel";
                node.subText = "Do not look away.";
                node.creatureScanID = Bestiary.Angel.FileId;
            }
            // what one can touch and scan hangs on a child of the creature
            var touch = coil.GetComponentInChildren<EnemyAICollisionDetect>(true);
            body = touch != null && touch.transform != coil.transform ? touch.transform : null;
            shown = new GameObject("BowserMod.Angel").transform;
            shown.SetPositionAndRotation(coil.transform.position, coil.transform.rotation);
            last = coil.transform.position;
            Take("weep");
            var go = new GameObject("Drag");
            go.transform.SetParent(transform, false);
            drag = Assets.ModAudio.AddSource(go, 3f, 28f);
            drag.clip = GaArk.Clip("ak_drag");
            drag.loop = true;
            drag.volume = 0f;
        }

        private void OnDestroy()
        {
            if (ai != null)
            {
                awake.Remove(ai);
            }
            foreach (var dead in awake.Keys.Where(k => k == null).ToList())
            {
                awake.Remove(dead);
            }
            if (shown != null)
            {
                Destroy(shown.gameObject);
            }
        }

        private void Take(string name)
        {
            if (pose == name)
            {
                return;
            }
            if (!poses.TryGetValue(name, out var g))
            {
                var model = GaArk.Poses.Find("Pose_" + name);
                if (model == null)
                {
                    return;
                }
                g = Instantiate(model.gameObject, shown);
                g.transform.localPosition = Vector3.zero;
                g.transform.localRotation = Quaternion.identity;
                poses[name] = g;
            }
            if (pose != null && poses.TryGetValue(pose, out var old))
            {
                old.SetActive(false);
            }
            g.SetActive(true);
            pose = name;
        }

        // ------------------------------------------------------------------ who sees whom

        private static readonly Plane[] planes = new Plane[6];
        private static int planesFrame = -1;
        private static Camera cam;

        /// <summary>Does the picture on this screen show anything at that spot? (half: half its height)</summary>
        public static bool InView(Vector3 mid, float half)
        {
            var sor = StartOfRound.Instance;
            if (GaAngelWatch.LidsShut)
            {
                return false;
            }
            if (planesFrame != Time.frameCount)
            {
                planesFrame = Time.frameCount;
                cam = sor.activeCamera;
                if (cam != null)
                {
                    GeometryUtility.CalculateFrustumPlanes(cam, planes);
                }
            }
            if (cam == null || (mid - cam.transform.position).sqrMagnitude > 90f * 90f || !GeometryUtility.TestPlanesAABB(planes, new Bounds(mid, new Vector3(half * 1.3f, half * 2f, half * 1.3f))))
            {
                return false;
            }
            return Clear(cam.transform.position, mid, half);
        }

        private static bool Clear(Vector3 eye, Vector3 mid, float half)
        {
            int mask = StartOfRound.Instance.collidersAndRoomMaskAndDefault;
            var side = Vector3.Cross(Vector3.up, mid - eye).normalized * (half * 0.5f);
            foreach (var at in new[] { mid, mid + Vector3.up * (half * 0.85f), mid - Vector3.up * (half * 0.65f), mid + side, mid - side, mid + side + Vector3.up * (half * 0.6f), mid - side + Vector3.up * (half * 0.6f) })
            {
                if (!Physics.Linecast(eye, at, mask, QueryTriggerInteraction.Ignore))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool PlayerSees(PlayerControllerB p, Vector3 feet)
        {
            if (blind.TryGetValue(p, out float until) && until > Time.time)
            {
                return false;
            }
            var mid = feet + Vector3.up * 1.4f;
            var eye = p.playerEye != null ? p.playerEye : p.gameplayCamera.transform;
            var to = mid - eye.position;
            return to.sqrMagnitude < 90f * 90f && Vector3.Angle(eye.forward, to) < (to.sqrMagnitude < 9f ? 72f : 62f) && Clear(eye.position, mid, 1.35f);
        }

        /// <summary>Whether this client's own screen shows her, at the place where she stands or where her picture stands.</summary>
        private bool OnScreen()
        {
            if (seenFrame != Time.frameCount)
            {
                seenFrame = Time.frameCount;
                seen = InView(shown.position + Vector3.up * 1.4f, 1.4f) || (ai.transform.position - shown.position).sqrMagnitude > 0.2f && InView(ai.transform.position + Vector3.up * 1.4f, 1.4f);
            }
            return seen;
        }

        private bool SeenBy(PlayerControllerB p)
        {
            var me = PlayerWarp.Local;
            if (p == me && !p.isPlayerDead)
            {
                return !(blind.TryGetValue(p, out float until) && until > Time.time) && OnScreen();
            }
            return PlayerSees(p, shown.position) || (ai.transform.position - shown.position).sqrMagnitude > 0.2f && PlayerSees(p, ai.transform.position);
        }

        private bool SeenByAnyone() => Living().Any(SeenBy);

        /// <summary>The coil-head asks whether a player sees its feet or its head: for her the whole figure counts, and closed eyes do.</summary>
        [HarmonyPrefix]
        [HarmonyPatch(typeof(PlayerControllerB), nameof(PlayerControllerB.HasLineOfSightToPosition))]
        private static bool Sight(PlayerControllerB __instance, ref bool __result)
        {
            if (looking == null)
            {
                return true;
            }
            __result = looking.SeenBy(__instance);
            return false;
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(SpringManAI), nameof(SpringManAI.Update))]
        private static void BeforeUpdate(SpringManAI __instance)
        {
            if (awake.TryGetValue(__instance, out var a) && a != null)
            {
                looking = a;
                if (GaArkMachines.Still > 0f)
                {
                    __instance.stunNormalizedTimer = 0.3f;
                }
            }
        }

        [HarmonyFinalizer]
        [HarmonyPatch(typeof(SpringManAI), nameof(SpringManAI.Update))]
        private static void AfterUpdate(SpringManAI __instance)
        {
            var a = looking;
            looking = null;
            if (a == null || a.ai != __instance || !__instance.IsOwner || __instance.agent == null || !__instance.agent.enabled)
            {
                return;
            }
            if (__instance.currentBehaviourStateIndex == 0)
            {
                // the coil-head walks about in plain sight as long as it hunts nobody. She does not.
                if (GaArkMachines.Still > 0f || a.SeenByAnyone())
                {
                    __instance.agent.speed = 0f;
                    __instance.agent.velocity = Vector3.zero;
                }
            }
            else if (!Stopping(__instance) && __instance.targetPlayer != null && blind.TryGetValue(__instance.targetPlayer, out float until) && until > Time.time)
            {
                // one blink, one step
                __instance.agent.speed = Mathf.Max(__instance.agent.speed, 9f);
            }
        }

        /// <summary>Host: she comes out somewhere else.</summary>
        public void HostMove(Vector3 to)
        {
            if (!Net.IsHost || ai == null)
            {
                return;
            }
            ai.SwitchToBehaviourState(0);
            ai.ChangeOwnershipOfEnemy(StartOfRound.Instance.allPlayerScripts[0].actualClientId);
            ai.agent.Warp(to);
            ai.transform.position = to;
            ai.serverPosition = to;
            last = to;
            ulong id = ai.NetworkObject.NetworkObjectId;
            Net.ToAll("GaMoved", w =>
            {
                w.WriteValueSafe(id);
                w.WriteValueSafe(to);
            });
            Plugin.Log.LogInfo($"Gallifrey: an angel came through the blue box to {to}.");
        }

        /// <summary>Is this player holding an angel that hunts with their eyes right now?</summary>
        public static bool Stared(PlayerControllerB me)
        {
            foreach (var a in awake.Values)
            {
                if (a == null || a.ai == null || a.ai.currentBehaviourStateIndex != 1 || Resting(a.ai) || GaArkMachines.Still > 0f)
                {
                    continue;
                }
                var to = a.shown.position + Vector3.up * 1.4f - me.gameplayCamera.transform.position;
                if (to.sqrMagnitude < 18f * 18f && Vector3.Angle(me.gameplayCamera.transform.forward, to) < 45f && a.OnScreen())
                {
                    return true;
                }
            }
            return false;
        }

        // ------------------------------------------------------------------ what one sees and hears of her

        private void LateUpdate()
        {
            if (ai == null || shown == null)
            {
                return;
            }
            if (!linked && ai.NetworkObject != null && from.TryGetValue(ai.NetworkObject.NetworkObjectId, out int which) && which >= 0 && which < statues.Count)
            {
                // from here on the plinth is empty
                linked = true;
                var s = statues[which];
                s.gone = true;
                shown.SetPositionAndRotation(s.at.position, s.at.rotation);
                Take(GaArk.Poses.Find("Pose_" + s.pose) != null ? s.pose : "weep");
                s.at.gameObject.SetActive(false);
                if (s.solid != null)
                {
                    s.solid.enabled = false;
                }
                home = true;
                homeAt = ai.transform.position;
                GaArk.PlayAt("ak_wake", s.at.position, 6f, 48f, 0.8f);
            }
            float dt = Mathf.Max(Time.deltaTime, 0.0001f);
            var now = ai.transform.position;
            float step = (now - last).magnitude;
            last = now;
            speed = Mathf.Lerp(speed, step > 4f ? 0f : step / dt, dt * 8f);
            bool resting = Resting(ai), hunting = ai.currentBehaviourStateIndex == 1 && !resting;
            var local = HcMoon.Viewed();
            float far = local != null ? (local.transform.position - now).magnitude : 999f;

            if (OnScreen())
            {
                unseenFor = 0f;
                if (hunting && local != null && far < 11f && Time.time - stingAt > 45f && Time.time - GaAngelWatch.StingAt > 20f)
                {
                    stingAt = GaAngelWatch.StingAt = Time.time;
                    GaArk.PlayAt("ak_sting", now, 0f, 30f, 0.8f);
                    if (local == PlayerWarp.Local)
                    {
                        local.JumpToFearLevel(0.85f);
                    }
                }
            }
            else
            {
                unseenFor += dt;
                if (home && (now - homeAt).sqrMagnitude > 0.8f)
                {
                    home = false;
                }
                if (!home)
                {
                    Place(now, hunting, resting);
                }
            }
            if (body != null)
            {
                // the figure stands still while it is looked at, but the creature behind it may be a step further
                // (or beside the plinth): its touch and its scan mark belong to the figure
                body.SetPositionAndRotation(shown.position, shown.rotation);
            }
            Sound(now, far);
        }

        private void Place(Vector3 now, bool hunting, bool resting)
        {
            var at = now;
            if (Physics.Raycast(now + Vector3.up * 0.7f, Vector3.down, out var floor, 2f, 1 << 8, QueryTriggerInteraction.Ignore))
            {
                at.y = floor.point.y;
            }
            PlayerControllerB near = null;
            float d = 999f;
            foreach (var p in Living())
            {
                float m = (p.transform.position - now).magnitude;
                if (m < d)
                {
                    d = m;
                    near = p;
                }
            }
            var turn = Quaternion.Euler(0f, ai.transform.eulerAngles.y, 0f);
            if (hunting && near != null)
            {
                var to = near.transform.position - now;
                to.y = 0f;
                if (to.sqrMagnitude > 0.05f)
                {
                    turn = Quaternion.LookRotation(to);
                }
            }
            shown.SetPositionAndRotation(at, turn);
            // covered eyes: she rests, or has not found anybody yet
            Take(resting || !hunting ? "weep" : d > 14f ? "peek" : d > 8f ? "point" : d > 4f ? "reach" : "fang");
        }

        private void Sound(Vector3 now, float far)
        {
            bool moving = speed > 1.2f && !seen;
            HcDeep.Fade(drag, moving ? GaArk.Loudness * 0.55f : 0f, 5f);
            if (moving)
            {
                travelled += speed * Time.deltaTime;
                if (far < 16f && Time.time - dimAt > 14f)
                {
                    // the lamps sink slowly where she passes
                    dimAt = Time.time;
                    GaArk.Instance?.Dim(now, 2.4f);
                }
            }
            else if (travelled > 0f)
            {
                if (travelled > 1.2f && far < 34f)
                {
                    GaArk.PlayAt("ak_halt" + Random.Range(1, 4), now, 4f, 34f, 0.75f, Random.Range(0.92f, 1.06f));
                }
                travelled = 0f;
            }
        }

        // ------------------------------------------------------------------ her touch

        [HarmonyPrefix]
        [HarmonyPatch(typeof(SpringManAI), nameof(SpringManAI.OnCollideWithPlayer))]
        private static bool Touch(SpringManAI __instance, Collider other)
        {
            if (!awake.TryGetValue(__instance, out var a) || a == null)
            {
                return true;
            }
            if (Stopping(__instance) || __instance.currentBehaviourStateIndex != 1 || HitTimer(__instance) >= 0f || Resting(__instance) || GaArkMachines.Still > 0f
                || Time.realtimeSinceStartup - __instance.timeAtLastCooldown < 0.45f)
            {
                return false;
            }
            var p = __instance.MeetsStandardPlayerCollisionConditions(other);
            if (p == null)
            {
                return false;
            }
            HitTimer(__instance) = 0.4f;
            SinceHit(__instance) = Time.realtimeSinceStartup;
            // she has fed: for a while she covers her eyes again
            __instance.SetCoilheadOnCooldownServerRpc(true);
            GaAngelWatch.Touched(p, __instance.transform.position);
            return false;
        }

        public static string Debug() => $"statues {statues.Count(s => !s.gone)}/{statues.Count}, awake {string.Join(" ", awake.Values.Where(a => a != null && a.ai != null).Select(a => $"[{a.ai.transform.position} {a.pose} state {a.ai.currentBehaviourStateIndex}{(Resting(a.ai) ? " rests" : "")}{(Stopping(a.ai) ? " stopped" : "")}{(a.seen ? " seen" : "")} {a.speed:0.0} m/s, picture {(a.shown.position - a.ai.transform.position).magnitude:0.0} m off, touch {(a.body != null ? (a.shown.position - a.body.position).magnitude : -1f):0.00} m off, mark {Vector3.ProjectOnPlane(a.shown.position - (a.ai.GetComponentInChildren<ScanNodeProperties>()?.transform.position ?? a.shown.position), Vector3.up).magnitude:0.00} m off]"))} | {GaAngelWatch.Instance?.Debug()}";

        /// <summary>Test, host: the first one comes to this spot.</summary>
        public static string DebugBring(Vector3 to)
        {
            var a = awake.Values.FirstOrDefault(x => x != null && x.ai != null);
            a?.HostMove(to);
            return a != null ? to.ToString() : "none awake";
        }

        /// <summary>Test: where the nearest one is.</summary>
        public static Vector3? DebugNearest(Vector3 at)
        {
            var a = awake.Values.Where(x => x != null && x.ai != null).OrderBy(x => (x.shown.position - at).sqrMagnitude).FirstOrDefault();
            return a != null ? a.shown.position : (Vector3?)null;
        }

        /// <summary>Test: where the statues stand.</summary>
        public static string List() => string.Join("; ", statues.Select((s, i) => $"{i} {s.pose} {(s.at != null ? s.at.position.ToString() : "-")}{(s.gone ? " gone" : "")}{(s.solid == null ? " no solid" : "")}"));
    }

    /// <summary>One per day, on every client: when the statues wake (host), the eyes of the local player, and what a touch does.</summary>
    internal class GaAngelWatch : MonoBehaviour
    {
        /// <summary>How long the eyes count as closed.</summary>
        public const float Closed = 0.36f;
        private const float Shut = 0.12f, Open = 0.32f, Done = 0.60f;

        public static GaAngelWatch Instance { get; private set; }

        public static float StingAt = -100f;

        /// <summary>The local player sees nothing at all for this moment.</summary>
        public static bool LidsShut => Instance != null && Instance.dark > 0.97f;

        private RawImage edge;
        private Image lids;
        private Canvas canvas;
        private float strain, blinkAt = -10f, dark, next, inside, lastWake = -100f;
        private int touched, bonus;
        private EnemyType coil;

        private void Awake()
        {
            Instance = this;
            StingAt = -100f;
            coil = Resources.FindObjectsOfTypeAll<EnemyType>().FirstOrDefault(e => e.name == "SpringMan");
            if (coil == null)
            {
                Plugin.Log.LogWarning("Gallifrey: the game has no coil-head, the statues stay stone.");
            }
            var go = new GameObject("Eyes");
            go.transform.SetParent(transform, false);
            canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 380;
            const int n = 128;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "GaLids" };
            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++)
                {
                    float u = (x + 0.5f) / n * 2f - 1f, v = (y + 0.5f) / n * 2f - 1f;
                    tex.SetPixel(x, y, new Color(0f, 0f, 0f, Mathf.SmoothStep(0f, 1f, (Mathf.Sqrt(u * u * 0.55f + v * v) - 0.45f) / 0.75f)));
                }
            }
            tex.Apply(false, true);
            edge = Fill<RawImage>("Edge", go.transform);
            edge.texture = tex;
            lids = Fill<Image>("Lids", go.transform);
            canvas.enabled = false;
        }

        private static T Fill<T>(string name, Transform parent) where T : Graphic
        {
            var g = new GameObject(name, typeof(RectTransform)).AddComponent<T>();
            g.transform.SetParent(parent, false);
            var rt = g.rectTransform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            g.raycastTarget = false;
            g.color = new Color(0f, 0f, 0f, 0f);
            return g;
        }

        private void OnDestroy()
        {
            if (edge != null)
            {
                Destroy(edge.texture);
            }
            if (Instance == this)
            {
                Instance = null;
            }
        }

        public void Stir(int more)
        {
            bonus += more;
            next = Mathf.Min(next, Time.time + 2f);
            lastWake = -100f;
        }

        private void Update()
        {
            if (Net.IsHost)
            {
                Director();
            }
            Eyes();
        }

        // ------------------------------------------------------------------ host: how many of them, and when

        private void Director()
        {
            var sor = StartOfRound.Instance;
            var people = sor.allPlayerScripts.Where(p => p != null && p.isPlayerControlled && !p.isPlayerDead).ToList();
            if (!sor.shipHasLanded || sor.shipIsLeaving || coil == null)
            {
                return;
            }
            if (people.Any(p => p.isInsideFactory))
            {
                inside += Time.deltaTime;
            }
            if (Time.time < next)
            {
                return;
            }
            next = Time.time + 5f;
            int most = Mathf.Clamp(ModConfig.GallifreyAngels.Value, 0, 8);
            if (most == 0 || inside < 50f)
            {
                return;
            }
            // alone one meets two of them at most, a full crew all of them
            most = Mathf.Min(most, people.Count + 1);
            float hour = TimeOfDay.Instance != null ? TimeOfDay.Instance.normalizedTimeOfDay : 0.2f;
            int want = Mathf.FloorToInt(Mathf.Lerp(1f, most + 0.99f, Mathf.Clamp01((hour - 0.20f) / 0.45f))) + bonus;
            if (GaAngels.Awake_ < want && Time.time - lastWake > (bonus > 0 ? 6f : 45f) && GaAngels.HostWake(coil))
            {
                lastWake = Time.time;
            }
        }

        // ------------------------------------------------------------------ the eyes of the local player

        private void Eyes()
        {
            float limit = ModConfig.GallifreyBlinkSeconds.Value;
            var me = PlayerWarp.Local;
            bool can = limit > 0f && me != null && !me.isPlayerDead && me.isPlayerControlled && me.isInsideFactory;
            float t = Time.time - blinkAt;
            if (can && GaAngels.Stared(me))
            {
                strain += Time.deltaTime / Mathf.Max(3f, limit);
            }
            else
            {
                strain -= Time.deltaTime / 3.5f;
            }
            strain = can ? Mathf.Clamp01(strain) : 0f;
            if (strain >= 1f && t > 3f)
            {
                strain = 0f;
                blinkAt = Time.time;
                t = 0f;
                GaArk.PlayAt("ak_blink", me.transform.position, 0f, 10f, 0.5f);
                int id = (int)me.playerClientId;
                // the others hear of it at the moment the eyes are really closed
                StartCoroutine(Say(id));
            }
            dark = t < Shut ? Mathf.SmoothStep(0f, 1f, t / Shut) : t < Open ? 1f : 1f - Mathf.SmoothStep(0f, 1f, (t - Open) / (Done - Open));
            float ring = Mathf.Max(0.85f * Mathf.SmoothStep(0f, 1f, (strain - 0.45f) / 0.55f), dark);
            canvas.enabled = ring > 0.004f || dark > 0.004f;
            edge.color = new Color(0f, 0f, 0f, ring);
            lids.color = new Color(0f, 0f, 0f, dark);
        }

        private System.Collections.IEnumerator Say(int id)
        {
            yield return new WaitForSeconds(Shut * 0.6f);
            Net.ToHost("GaBlink", w => w.WriteValueSafe(id));
        }

        // ------------------------------------------------------------------ a touch

        public static void Touched(PlayerControllerB p, Vector3 by)
        {
            int mercy = ModConfig.GallifreyAngelMercy.Value;
            bool sent = Instance != null && Instance.touched < mercy;
            var to = sent ? Elsewhere(p.transform.position) : null;
            if (to == null)
            {
                GaArk.PlayAt("ak_snap", p.transform.position, 4f, 40f, 1f);
                Plugin.Log.LogInfo("Gallifrey: an angel broke the player's neck.");
                p.KillPlayer((p.transform.position - by).normalized * 2f, true, CauseOfDeath.Strangulation);
                return;
            }
            Instance.touched++;
            Instance.StartCoroutine(Instance.Send(p, to.Value));
        }

        private System.Collections.IEnumerator Send(PlayerControllerB p, Vector3 to)
        {
            Plugin.Log.LogInfo($"Gallifrey: an angel's touch, the player goes from {p.transform.position} to {to}.");
            GaArk.PlayAt("ak_touch", p.transform.position, 0f, 40f, 1f);
            p.DropAllHeldItemsAndSyncNonexact();
            if (p.health > 35)
            {
                p.DamagePlayer(25, false, true, CauseOfDeath.Unknown);
            }
            ScreenFade.To(1f, 0.25f);
            p.JumpToFearLevel(1f);
            PlayerWarp.WarpLocal(to, Random.Range(0f, 360f), false, true);
            yield return new WaitForSeconds(1.1f);
            ScreenFade.To(0f, 2.4f);
        }

        /// <summary>A place far from here, on the ground, without an angel near it.</summary>
        private static Vector3? Elsewhere(Vector3 here)
        {
            var nodes = RoundManager.Instance.insideAINodes;
            if (nodes == null)
            {
                return null;
            }
            foreach (float least in new[] { 70f, 45f, 25f })
            {
                foreach (var n in nodes.Where(n => n != null && (n.transform.position - here).sqrMagnitude > least * least).OrderBy(n => Random.value).Take(20))
                {
                    if (GaAngels.Closest(n.transform.position, 28f) == null && NavMesh.SamplePosition(n.transform.position, out var hit, 3f, -1) && !Physics.CheckSphere(hit.position + Vector3.up * 1.3f, 0.4f, 1 << 8, QueryTriggerInteraction.Ignore))
                    {
                        return hit.position;
                    }
                }
            }
            return null;
        }

        public string Debug() => $"strain {strain:0.00} dark {dark:0.00} touched {touched} bonus {bonus} inside {inside:0} s";
    }
}

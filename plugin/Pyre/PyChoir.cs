using System.Collections.Generic;
using System.Linq;
using BowserMod.Assets;
using BowserMod.Items;
using GameNetcodeStuff;
using HarmonyLib;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace BowserMod.Pyre
{
    /// <summary>
    /// The Choir: a low mass of hair with four mouths that comes out of the ground of 132 Pyre after midday. It has no eyes: it smells the scrap people carry,
    /// and the more that is worth, the farther. Each mouth sings one voice; when all four stop at once, one of them is about to bite. A bite takes the dearest
    /// thing somebody has; whoever has nothing left is taken. Scrap on the ground feeds a mouth and silences it. With all four fed it sleeps, and what it ate
    /// can be pulled out of one of them, in one piece.
    /// The host thinks (PyChoirHost.cs) and tells everybody; every copy moves the same body, and each one decides alone whether its own player was bitten.
    /// </summary>
    internal sealed partial class PyChoir : MonoBehaviour
    {
        internal enum Is : byte { Away, Rising, Prowl, Follow, Hush, Strike, Recover, Eat, Sleep, Waking }

        private enum Ev : byte { Chatter, Snap, Hurt, Pull, Notice, Shudder }

        private const int N = PyChoirRig.Heads;
        internal const float RiseTime = 7f, HushTime = 1.35f, HushFood = 0.7f, Lunge = 0.32f, StrikeTime = 0.75f, WakeTime = 3.6f, BiteReach = 1.5f, Deep = 4.6f;

        public static PyChoir Instance { get; private set; }

        /// <summary>It hunts, or it is near enough that its own voices are the music.</summary>
        public static bool Sings(Vector3 ear) => Instance != null && Instance.state != Is.Away && Instance.state != Is.Sleep && (Instance.chest - ear).sqrMagnitude < (Instance.heat > 0.3f ? 75f * 75f : 48f * 48f);

        private PyMoon moon;
        private PyChoirRig.Body body;
        private Transform at;
        private Renderer[] all;
        private SkinnedMeshRenderer hide;
        private readonly Renderer[] throat = new Renderer[N];
        private readonly HDAdditionalLightData[] glow = new HDAdditionalLightData[N];
        private readonly Light[] lamp = new Light[N];
        private readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
        private readonly CapsuleCollider[] boxes = new CapsuleCollider[N];
        private readonly AudioSource[] calm = new AudioSource[N], hunt = new AudioSource[N];
        private AudioSource chew, snore, drag;
        private InteractTrigger reach;
        private GameObject lump;

        // the same on every copy
        private Is state;
        private float stateAt, yaw, front, heat, flat = 0f, sunk = Deep, wide = 1f, speed, edgeIn;
        private Vector3 chest, netAt, netGo, aim;
        private int prey = -1, mouth = -1, hoard;
        private byte full, shut;
        private bool snapped, hidden, laid;

        // the body of this copy
        private readonly List<Vector3> trail = new List<Vector3>();
        private readonly Vector3[] ground = new Vector3[PyChoirRig.Spine], rel = new Vector3[N], pose = new Vector3[N], from = new Vector3[N];
        private readonly Quaternion[] turn = new Quaternion[N], look = new Quaternion[N];
        private readonly float[] open = new float[N], lit = new float[N], limit = { 1f, 1f, 1f, 1f }, below = new float[N];
        private int turnOf;

        // the local player's arm in its mouth
        private float held, trembleAt, snapAt;
        private bool holding, trembled;
        private static bool debugTremble;

        private static int Walls => StartOfRound.Instance.collidersAndRoomMaskAndDefault;

        private static PlayerControllerB Me => GameNetworkManager.Instance != null ? GameNetworkManager.Instance.localPlayerController : null;

        // ------------------------------------------------------------------ messages

        public static void RegisterMessages()
        {
            Net.On("PyChoir", (sender, r) =>
            {
                r.ReadValueSafe(out byte s);
                r.ReadValueSafe(out Vector3 where);
                r.ReadValueSafe(out Vector3 go);
                r.ReadValueSafe(out float turned);
                r.ReadValueSafe(out sbyte who);
                r.ReadValueSafe(out sbyte head);
                r.ReadValueSafe(out Vector3 to);
                r.ReadValueSafe(out byte masks);
                r.ReadValueSafe(out int worth);
                Instance?.Hear((Is)s, where, go, turned, who, head, to, masks, worth);
            });
            Net.On("PyChoirEv", (sender, r) =>
            {
                r.ReadValueSafe(out byte kind);
                r.ReadValueSafe(out byte head);
                r.ReadValueSafe(out sbyte who);
                Instance?.HearEvent((Ev)kind, head, who);
            });
            Net.On("PyChoirHand", (sender, r) =>
            {
                r.ReadValueSafe(out ulong id);
                r.ReadValueSafe(out sbyte who);
                if (Instance != null && who == (sbyte)Me.playerClientId)
                {
                    Instance.StartCoroutine(Instance.IntoHands(id));
                }
            });
            // from whoever it concerns, to the host
            Net.On("PyChoirBit", (sender, r) =>
            {
                r.ReadValueSafe(out byte head);
                r.ReadValueSafe(out int worth);
                Instance?.HostBit(head, worth);
            });
            Net.On("PyChoirHit", (sender, r) =>
            {
                r.ReadValueSafe(out byte head);
                r.ReadValueSafe(out byte force);
                Instance?.HostHit(head, force);
            });
            Net.On("PyChoirArm", (sender, r) =>
            {
                r.ReadValueSafe(out byte kind);
                r.ReadValueSafe(out sbyte who);
                Instance?.HostArm(kind, who);
            });
        }

        public static void Create(PyMoon moon, Transform root, Transform soot)
        {
            if (root != null)
            {
                moon.gameObject.AddComponent<PyChoir>().Setup(moon, root, soot);
            }
        }

        private void Setup(PyMoon owner, Transform root, Transform sootAt)
        {
            Instance = this;
            moon = owner;
            body = new PyChoirRig.Body(root);
            all = root.GetComponentsInChildren<Renderer>(true);
            hide = root.GetComponentInChildren<SkinnedMeshRenderer>(true);
            hide.updateWhenOffscreen = false;
            hide.localBounds = new Bounds(new Vector3(0f, 0f, -2f), new Vector3(26f, 16f, 30f));
            at = new GameObject("Py.Choir").transform;
            at.SetParent(transform, false);
            for (int k = 0; k < N; k++)
            {
                turn[k] = look[k] = Quaternion.identity;
                throat[k] = body.head[k].Find("Throat" + k).GetComponent<Renderer>();
                glow[k] = body.head[k].Find("Glow" + k).GetComponent<HDAdditionalLightData>();
                lamp[k] = glow[k].GetComponent<Light>();
                lamp[k].shadows = LightShadows.None;
                float s = PyChoirRig.Size[k];
                var b = new GameObject("Py.ChoirHead" + k) { layer = 19 };
                b.transform.SetParent(body.head[k], false);
                b.transform.localPosition = new Vector3(0f, -0.02f, 0.95f) * s;
                boxes[k] = b.AddComponent<CapsuleCollider>();
                boxes[k].isTrigger = true;
                boxes[k].direction = 2;
                boxes[k].radius = 0.74f * s;
                boxes[k].height = 2.7f * s;
                b.AddComponent<ChoirHitbox>().Head = (byte)k;
                World.Zappable.Put(b, "The Choir", (byte)k, 0.9f, () => state != Is.Away && state != Is.Rising, HostShock);
                World.Voices.Put(b, "The Choir", () => state != Is.Away && state != Is.Rising, 6f, 70f, N); // four mouths take turns
            }
            for (int i = 0; i < N; i++)
            {
                var on = body.head[PyChoirRig.VoiceOf[i]];
                calm[i] = moon.Voice("pc_calm" + (i + 1), on, 7f, 105f);
                hunt[i] = moon.Voice("pc_hunt" + (i + 1), on, 9f, 130f);
            }
            chew = moon.Voice("pc_chew", at, 5f, 48f);
            snore = moon.Voice("pc_snore", at, 5f, 44f);
            drag = moon.Voice("pc_drag", at, 4f, 38f);
            foreach (var s in calm.Concat(hunt).Concat(new[] { chew, snore, drag }))
            {
                s.loop = true;
                s.volume = 0f;
            }
            World.ScanNode.Create(at, new Vector3(0f, 2.4f, 0f), "The Choir", "It smells what you carry.", World.ScanNode.Danger, 1, 70).creatureScanID = World.Bestiary.Choir.FileId;
            World.RadarDot.Add(at);
            reach = Company.DrillFx.Trigger(at, "Py.ChoirReach", Vector3.zero, new Vector3(1.5f, 1.3f, 1.5f), 2.6f, p => Arm(1));
            reach.hoverTip = "Reach in : [E] (hold)";
            Soot(sootAt);
            root.gameObject.SetActive(false);
            at.gameObject.SetActive(false);
            this.root = root.gameObject;
            HostSetup();
        }

        private GameObject root;

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }
        }

        private void Tell()
        {
            tellIn = state == Is.Away || state == Is.Sleep ? 1.5f : 0.15f;
            Net.ToAll("PyChoir", w =>
            {
                w.WriteValueSafe((byte)state);
                w.WriteValueSafe(chest);
                w.WriteValueSafe(netGo);
                w.WriteValueSafe(yaw);
                w.WriteValueSafe((sbyte)prey);
                w.WriteValueSafe((sbyte)mouth);
                w.WriteValueSafe(aim);
                w.WriteValueSafe((byte)(full | shut << 4));
                w.WriteValueSafe(hoard);
            });
        }

        private void Hear(Is s, Vector3 where, Vector3 go, float turned, int who, int head, Vector3 to, byte masks, int worth)
        {
            if (Net.IsHost)
            {
                return;
            }
            if (state == Is.Away || (where - chest).sqrMagnitude > 400f)
            {
                chest = where;
                laid = false;
            }
            netAt = where;
            netGo = go;
            yaw = turned;
            prey = who;
            mouth = head;
            aim = to;
            full = (byte)(masks & 15);
            shut = (byte)(masks >> 4);
            hoard = worth;
            Enter(s);
        }

        /// <summary>Host: something everybody hears at once.</summary>
        private void Say(Ev kind, int head, int who = -1)
        {
            Net.ToAll("PyChoirEv", w =>
            {
                w.WriteValueSafe((byte)kind);
                w.WriteValueSafe((byte)head);
                w.WriteValueSafe((sbyte)who);
            });
        }

        private void HearEvent(Ev kind, int head, int who)
        {
            head = Mathf.Clamp(head, 0, N - 1);
            bool mine = Me != null && who == (int)Me.playerClientId;
            var p = Mouth(head);
            switch (kind)
            {
                case Ev.Chatter:
                    shakeAt = Time.time;
                    shakeHead = head;
                    if (!mine)
                    {
                        moon.PlayAt("pc_chatter", p, 4f, 30f, 1f);
                    }
                    break;
                case Ev.Snap:
                    snapHead = head;
                    shutAt = Time.time;
                    if (!mine)
                    {
                        moon.PlayAt("pc_snap1", p, 6f, 60f, 1f);
                    }
                    break;
                case Ev.Hurt:
                    moon.PlayAt("pc_hurt", p, 7f, 70f, 0.9f, Random.Range(0.9f, 1.08f));
                    Puff(p, 6, 1.4f);
                    break;
                case Ev.Pull:
                    moon.PlayAt("pc_pull", p, 6f, 45f, 1f);
                    Puff(p, 8, 1.2f);
                    break;
                case Ev.Notice:
                    moon.PlayAt("pc_notice", chest + Vector3.up * 2.5f, 16f, 130f, 0.95f);
                    if (mine)
                    {
                        Me.JumpToFearLevel(0.6f);
                    }
                    break;
                case Ev.Shudder:
                    shakeAt = Time.time;
                    shakeHead = -1;
                    moon.PlayAt("pc_chatter", chest + Vector3.up, 5f, 40f, 0.8f, 0.8f);
                    break;
            }
        }

        private float shakeAt = -9f, shutAt = -9f;
        private int shakeHead = -1, snapHead = -1;

        private void Enter(Is s)
        {
            if (state == s)
            {
                return;
            }
            var was = state;
            state = s;
            stateAt = Time.time;
            snapped = false;
            bool up = s != Is.Away;
            if (root.activeSelf != up)
            {
                root.SetActive(up);
                at.gameObject.SetActive(up);
                laid = false;
            }
            switch (s)
            {
                case Is.Rising:
                    sunk = Deep;
                    moon.PlayAt("pc_rise", chest + Vector3.up, 28f, 190f, 1f);
                    break;
                case Is.Hush:
                    moon.PlayAt("pc_inhale", chest + Vector3.up * 2f, 9f, 55f, 1f, prey >= 0 ? 1f : 1.7f);
                    break;
                case Is.Strike:
                    for (int k = 0; k < N; k++)
                    {
                        from[k] = pose[k];
                    }
                    moon.PlayAt("pc_lunge", Mouth(Mathf.Max(0, mouth)), 8f, 60f, 1f);
                    break;
                case Is.Waking:
                    moon.PlayAt("pc_wake", chest + Vector3.up * 1.5f, 20f, 150f, 1f);
                    break;
                case Is.Sleep:
                    Bed();
                    moon.PlayAt("pc_creak", chest + Vector3.up, 6f, 50f, 1f);
                    break;
            }
            if (Net.IsHost || s != was)
            {
                Plugin.Log.LogInfo($"The Choir: {was} -> {s} at {chest.x:0},{chest.y:0},{chest.z:0}{(prey >= 0 ? " after player " + prey : "")}{(mouth >= 0 ? " mouth " + mouth : "")}, fed {System.Convert.ToString(full, 2).PadLeft(4, '0')}, hoard {hoard}.");
            }
        }

        // ------------------------------------------------------------------ every frame

        private void LateUpdate()
        {
            var sor = StartOfRound.Instance;
            var view = Halcyon.HcMoon.Viewed();
            if (sor == null || view == null || TimeOfDay.Instance == null || Me == null)
            {
                return;
            }
            float dt = Mathf.Min(Time.deltaTime, 0.1f);
            if (Net.IsHost)
            {
                Think(sor, dt);
            }
            if (state == Is.Away)
            {
                return;
            }
            var cam = sor.activeCamera != null ? sor.activeCamera.transform.position : view.gameplayCamera.transform.position;
            bool inside = view.isInsideFactory || cam.y < -100f;
            if (inside != hidden)
            {
                hidden = inside;
                foreach (var r in all)
                {
                    r.forceRenderingOff = inside;
                }
            }
            Move(dt);
            Lay(dt);
            Bite();
            Arms();
            Light(dt, inside);
            Sound(dt, inside, view.isInHangarShipRoom);
            Smoke(dt, inside, cam);
        }

        private void Move(float dt)
        {
            if (!Net.IsHost)
            {
                netAt += netGo * dt;
                chest = (netAt - chest).sqrMagnitude > 100f ? netAt : Vector3.Lerp(chest, netAt, 1f - Mathf.Exp(-dt * 9f));
            }
            speed = Mathf.Lerp(speed, Mathf.Min(9f, (chest - chestWas).magnitude / Mathf.Max(dt, 0.001f)), 1f - Mathf.Exp(-dt * 4f));
            chestWas = chest;
            at.position = chest;
            float t = Time.time - stateAt;
            sunk = state == Is.Rising ? Deep * (1f - Mathf.SmoothStep(0f, 1f, (t - 1.2f) / (RiseTime - 1.6f))) : Mathf.MoveTowards(sunk, 0f, dt * 3f);
            flat = Mathf.MoveTowards(flat, state == Is.Sleep ? 1f : 0f, dt / 2.4f);
            heat = Mathf.MoveTowards(heat, state == Is.Follow || state == Is.Hush || state == Is.Strike || state == Is.Recover || state == Is.Waking ? 1f : 0f, dt / 1.2f);
            // a narrow way: it makes itself thin
            if ((edgeIn -= dt) <= 0f)
            {
                edgeIn = 0.3f;
                narrow = UnityEngine.AI.NavMesh.FindClosestEdge(chest, out var e, UnityEngine.AI.NavMesh.AllAreas) ? Mathf.InverseLerp(0.8f, 3.4f, e.distance) : 0f;
            }
            wide = Mathf.MoveTowards(wide, Mathf.Lerp(0.52f, 1f, narrow), dt * 0.7f);
        }

        private float narrow = 1f;
        private Vector3 chestWas;

        private static float Down(Vector3 p, float fallback) => Physics.Raycast(new Vector3(p.x, p.y + 2.6f, p.z), Vector3.down, out var h, 9f, Walls, QueryTriggerInteraction.Ignore) ? h.point.y : fallback;

        /// <summary>The back lies where the chest has been, the heads go where they want to, all on this copy alone.</summary>
        private void Lay(float dt)
        {
            if (!laid)
            {
                laid = true;
                front = yaw;
                trail.Clear();
                var back = Quaternion.Euler(0f, yaw, 0f) * Vector3.back;
                for (int i = 0; i < 38; i++)
                {
                    var p = chest + back * (i * 0.3f);
                    p.y = Down(p, chest.y);
                    trail.Add(p);
                }
                for (int k = 0; k < N; k++)
                {
                    rel[k] = Quaternion.Euler(0f, yaw, 0f) * PyChoirRig.Seat[k];
                    turn[k] = look[k] = Quaternion.Euler(0f, yaw, 0f);
                }
            }
            var here = new Vector3(chest.x, Down(chest, chest.y), chest.z);
            if ((trail[0] - here).sqrMagnitude > 0.09f)
            {
                trail.Insert(0, here);
                if (trail.Count > 52)
                {
                    trail.RemoveAt(trail.Count - 1);
                }
            }
            // along the trail, one bone every Gap metres
            var drop = Vector3.down * sunk;
            ground[0] = here + drop;
            float left = PyChoirRig.Gap, gone = 0f;
            var a = here;
            int bone = 1;
            for (int i = 0; i < trail.Count && bone < ground.Length; i++)
            {
                var b = trail[i];
                float d = Vector3.Distance(a, b);
                while (d > 1e-4f && left <= gone + d && bone < ground.Length)
                {
                    ground[bone++] = Vector3.Lerp(a, b, (left - gone) / d) + drop * (1f + 0.12f * bone);
                    left += PyChoirRig.Gap;
                }
                gone += d;
                a = b;
            }
            for (; bone < ground.Length; bone++)
            {
                ground[bone] = ground[bone - 1] + (ground[bone - 1] - ground[Mathf.Max(0, bone - 2)]);
            }
            float t = Time.time, since = t - stateAt;
            var who = prey >= 0 && prey < StartOfRound.Instance.allPlayerScripts.Length ? StartOfRound.Instance.allPlayerScripts[prey] : null;
            var goal = who != null && state != Is.Strike ? Chest(who) : aim;
            bool wants = state == Is.Follow || state == Is.Hush || state == Is.Strike || state == Is.Recover;
            var ahead = Flat(ground[0] - ground[2]);
            float wantFront = Yaw(ahead, yaw);
            if (wants)
            {
                wantFront += Mathf.Clamp(Mathf.DeltaAngle(wantFront, Yaw(Flat(goal - chest), wantFront)), -105f, 105f);
            }
            front = Mathf.MoveTowardsAngle(front, wantFront, dt * (wants ? 130f : 70f));
            var f = Quaternion.Euler(0f, front, 0f);
            for (int k = 0; k < N; k++)
            {
                float s = PyChoirRig.Size[k];
                bool fed = (full >> k & 1) != 0, quiet = (shut >> k & 1) != 0, mine = k == mouth;
                var seat = PyChoirRig.Seat[k];
                seat.x *= wide;
                seat.z += (1f - wide) * (k == 1 || k == 3 ? 1.1f : 0.2f);
                seat += new Vector3(Mathf.Sin(t * 0.55f + k * 1.9f) * 0.22f * wide, Mathf.Sin(t * 0.8f + k * 2.3f) * 0.14f, Mathf.Sin(t * 0.65f + k * 1.1f) * 0.18f);
                float pitch = 4f + 5f * Mathf.Sin(t * 0.6f + k), side = (k - 1.5f) * 13f + 22f * Mathf.Sin(t * 0.33f + k * 1.7f), roll = 7f * Mathf.Sin(t * 0.45f + k * 2.6f), wide0 = 0f, rate = 4f;
                switch (state)
                {
                    case Is.Prowl:
                    case Is.Rising:
                    case Is.Follow:
                    case Is.Recover:
                    case Is.Waking:
                        wide0 = fed || quiet ? 1.5f : Voice(k);
                        break;
                }
                if (state == Is.Rising)
                {
                    pitch -= 38f * (1f - Mathf.Clamp01(since / RiseTime));
                }
                else if (state == Is.Hush)
                {
                    // everything stops, draws back, and opens
                    float q = Mathf.SmoothStep(0f, 1f, since / 0.5f);
                    seat += new Vector3(0f, 0.30f, -0.85f) * q * (mine ? 1.35f : 0.8f);
                    wide0 = mine ? Mathf.Lerp(3f, 62f, Mathf.SmoothStep(0f, 1f, (since - 0.25f) / 0.9f)) : 5f;
                    rate = 9f;
                }
                else if (state == Is.Eat && mine)
                {
                    seat += new Vector3(0f, 0.55f + 0.12f * Mathf.Sin(since * 4f), -0.2f);
                    pitch = since < 1.2f ? -34f : -10f + 7f * Mathf.Sin(since * 3.1f);
                    wide0 = since < 0.5f ? 3f : 5f + 13f * Mathf.Abs(Mathf.Sin(since * 2.1f * Mathf.PI / 1.24f));
                }
                if (fed && state != Is.Sleep || quiet)
                {
                    seat += new Vector3(0f, -0.30f, -0.15f);
                    pitch += 12f;
                }
                if (state == Is.Waking)
                {
                    wide0 = Mathf.Max(wide0, 58f * Mathf.Clamp01(Mathf.Sin((since - 0.35f * k) / 1.5f * Mathf.PI)));
                    pitch -= 14f;
                }
                var q0 = f * Quaternion.Euler(pitch, side, roll);
                var want = f * seat;
                if (wants && !(mine && state == Is.Strike))
                {
                    var to = goal - (chest + want);
                    q0 = Quaternion.Slerp(q0, Quaternion.LookRotation(to.sqrMagnitude > 0.01f ? to : f * Vector3.forward) * Quaternion.Euler(0f, 0f, roll * 1.5f), 0.82f);
                }
                if (state == Is.Sleep)
                {
                    var d = Quaternion.Euler(0f, lieYaw[k], 0f);
                    want = d * Vector3.forward * lieFar[k];
                    want.y = PyChoirRig.Chin * s;
                    q0 = d * Quaternion.Euler(-6f + 1.5f * Mathf.Sin(t * 0.9f + k), 0f, (k % 2 == 0 ? 1 : -1) * 9f);
                    wide0 = (mine && hoard > 0 ? 40f : 26f) + 3.5f * Mathf.Sin(t * 0.9f + k * 0.4f);
                    rate = 1.9f;
                }
                // teeth that tremble (an arm in there, or a noise), and what follows
                float shake = t - shakeAt;
                if (shake < 0.72f && (shakeHead < 0 || shakeHead == k))
                {
                    wide0 = Mathf.Max(3f, wide0 - 9f * shake) + 3.2f * Mathf.Sin(t * 41f);
                }
                if (snapHead == k && t - shutAt < 1.3f)
                {
                    wide0 = 0f;
                }
                if (quiet && state != Is.Sleep)
                {
                    wide0 = 0f;
                }
                rel[k] = Vector3.Lerp(rel[k], want, 1f - Mathf.Exp(-dt * rate));
                look[k] = Quaternion.Slerp(look[k], q0, 1f - Mathf.Exp(-dt * rate));
                float o = open[k];
                open[k] = snapHead == k && t - shutAt < 1.3f ? Mathf.MoveTowards(o, 0f, dt * 900f) : Mathf.Lerp(o, wide0, 1f - Mathf.Exp(-dt * (state == Is.Hush ? 7f : 9f)));
                var p = chest + rel[k];
                var r0 = look[k];
                if (mine && state == Is.Strike)
                {
                    p = Reach(k, since, out r0);
                    rel[k] = p - chest;
                    look[k] = r0;
                    open[k] = since < Lunge ? Mathf.Lerp(o, 70f, 1f - Mathf.Exp(-dt * 22f)) : Mathf.MoveTowards(o, 1f, dt * 1500f);
                }
                else
                {
                    // one head a frame: is there a wall in its way, how high is the ground under it
                    if (turnOf == k)
                    {
                        var root0 = chest + Vector3.up * 1.7f;
                        var arm = chest + rel[k] - root0;
                        float far = arm.magnitude + 1.3f * s;
                        limit[k] = Physics.SphereCast(root0, 0.45f * s, arm, out var hit, far, Walls, QueryTriggerInteraction.Ignore) ? Mathf.Clamp(hit.distance / far, 0.3f, 1f) : 1f;
                        below[k] = Down(chest + rel[k] + r0 * new Vector3(0f, 0f, 1.1f * s), chest.y);
                    }
                    p = chest + Vector3.up * 1.7f + (rel[k] - Vector3.up * 1.7f) * limit[k];
                }
                p.y -= sunk * 0.9f;
                PyChoirRig.Settle(ref p, ref r0, open[k], s, sunk > 0.05f ? -999f : below[k], state == Is.Sleep);
                pose[k] = p;
                turn[k] = r0;
            }
            turnOf = (turnOf + 1) % N;
            body.Pose(ground, flat, t, pose, turn, open, dt);
        }

        private readonly float[] lieYaw = new float[N], lieFar = new float[N];

        /// <summary>Where each head lies down: beside the body, where nothing stands and the ground does not fall away.</summary>
        private void Bed()
        {
            var taken = new List<float>();
            foreach (int k in new[] { Mathf.Max(0, mouth) }.Concat(Enumerable.Range(0, N)).Distinct())
            {
                float best = float.MaxValue, s = PyChoirRig.Size[k];
                lieYaw[k] = front + PyChoirRig.LieYaw[k];
                lieFar[k] = PyChoirRig.LieFar[k];
                for (int i = 0; i < 24; i++)
                {
                    float y = PyChoirRig.LieYaw[k] + (i + 1) / 2 * (i % 2 == 0 ? 12f : -12f);
                    if (Mathf.Abs(y) > 125f)
                    {
                        continue;
                    }
                    var d = Quaternion.Euler(0f, front + y, 0f) * Vector3.forward;
                    var from0 = chest + Vector3.up * (0.95f * s);
                    float far = PyChoirRig.LieFar[k] + 2.3f * s, bad = i * 0.12f;
                    bad += Physics.SphereCast(from0, 0.5f * s, d, out var hit, far, Walls, QueryTriggerInteraction.Ignore) ? 2f + 4f * (1f - hit.distance / far) : 0f;
                    foreach (float r in new[] { 1.4f, 2.6f, 4f })
                    {
                        bad += Mathf.Clamp(Mathf.Abs(Down(chest + d * r, chest.y - 5f) - chest.y) - 0.35f, 0f, 3f) * 1.5f;
                    }
                    bad += taken.Sum(o => Mathf.Clamp01(1f - Mathf.Abs(Mathf.DeltaAngle(o, y)) / 48f) * 3f);
                    if (bad < best)
                    {
                        best = bad;
                        lieYaw[k] = front + y;
                    }
                }
                taken.Add(lieYaw[k] - front);
            }
        }

        /// <summary>The head that bites: from where it was to the point it was told, and there it shuts.</summary>
        private Vector3 Reach(int k, float since, out Quaternion q)
        {
            float s = PyChoirRig.Size[k], t = Mathf.Clamp01(since / Lunge);
            var to = aim - from[k];
            q = Quaternion.LookRotation(to.sqrMagnitude > 0.04f ? to : Vector3.forward);
            var end = aim - q * (PyChoirRig.Mouth * s);
            return Vector3.Lerp(from[k], end, t * t * (2f - t));
        }

        private Vector3 Mouth(int k) => body.head[k].position + body.head[k].rotation * (PyChoirRig.Mouth * PyChoirRig.Size[k]);

        private static Vector3 Chest(PlayerControllerB p) => p.transform.position + Vector3.up * 1.25f;

        private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

        private static float Yaw(Vector3 d, float otherwise) => d.sqrMagnitude > 0.01f ? Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg : otherwise;

        /// <summary>How wide this head sings right now (degrees).</summary>
        private float Voice(int k)
        {
            int i = System.Array.IndexOf(PyChoirRig.VoiceOf, k);
            float c = PyChoirRig.Sings(PyChoirRig.Calm[i], Clock(calm[i], PyChoirRig.CalmLoop), 1.1f), h = PyChoirRig.Sings(PyChoirRig.Hunt[i], Clock(hunt[i], PyChoirRig.HuntLoop), 0.3f);
            return Mathf.Lerp(5f + 27f * c, 14f + 38f * h, heat);
        }

        private static float Clock(AudioSource s, float loop) => s != null && s.clip != null && s.isPlaying ? s.time : Time.time % loop; // gone already while the moon unloads

        // ------------------------------------------------------------------ the bite

        /// <summary>The mouth shuts. Whether it has got somebody is decided where that somebody plays.</summary>
        private void Bite()
        {
            if (state != Is.Strike || snapped || mouth < 0 || Time.time - stateAt < Lunge)
            {
                return;
            }
            snapped = true;
            moon.PlayAt(Random.value < 0.5f ? "pc_snap1" : "pc_snap2", aim, 9f, 85f, 1f, Random.Range(0.92f, 1.06f));
            Puff(aim, 5, 1.3f);
            var p = Me;
            float d = (Chest(p) - aim).magnitude;
            if (d < 9f)
            {
                HUDManager.Instance.ShakeCamera(d < 4f ? ScreenShakeType.Big : ScreenShakeType.Small);
            }
            if (d < BiteReach && Smells(p))
            {
                Bitten(p);
            }
            if (Net.IsHost)
            {
                HostSnap();
            }
        }

        private void Bitten(PlayerControllerB p)
        {
            byte head = (byte)mouth;
            int worth = -1, slot = Dearest(p);
            var push = Flat(p.transform.position - chest).normalized * 6f + Vector3.up * 3f;
            if (slot >= 0)
            {
                bool old = p.ItemSlots[slot] is PyChoirHoard;
                worth = Take(p, slot) | (old ? 1 << 30 : 0);
                p.DamagePlayer(10, true, true, CauseOfDeath.Mauling);
                p.JumpToFearLevel(1f);
            }
            else if (Mario.MarioPlayer.IsLocalMario(p) || Leon.LeonPlayer.IsLocalLeon(p))
            {
                p.DamagePlayer(50, true, true, CauseOfDeath.Mauling, 0, false, push);
                worth = -2;
            }
            else
            {
                p.KillPlayer(push, false, CauseOfDeath.Mauling);
            }
            Plugin.Log.LogInfo($"The Choir has bitten this player: {(worth >= 0 ? $"lost something worth {worth}" : worth == -2 ? "hurt" : "taken")}.");
            Net.ToHost("PyChoirBit", w =>
            {
                w.WriteValueSafe(head);
                w.WriteValueSafe(worth);
            });
        }

        internal static bool IsScrap(GrabbableObject g) => g != null && g.itemProperties != null && g.itemProperties.isScrap && g.scrapValue > 0 && !g.deactivated;

        internal static int Dearest(PlayerControllerB p)
        {
            int best = -1;
            for (int i = 0; i < p.ItemSlots.Length; i++)
            {
                if (IsScrap(p.ItemSlots[i]) && (best < 0 || p.ItemSlots[i].scrapValue > p.ItemSlots[best].scrapValue))
                {
                    best = i;
                }
            }
            return best;
        }

        internal static int Carried(PlayerControllerB p)
        {
            int sum = 0;
            foreach (var g in p.ItemSlots)
            {
                sum += IsScrap(g) ? g.scrapValue : 0;
            }
            return sum;
        }

        /// <summary>Out of the local player's hands or pockets, for good. The game only thinks of the weight of what is in the hand.</summary>
        internal static int Take(PlayerControllerB p, int slot)
        {
            var item = p.ItemSlots[slot];
            int worth = item.scrapValue;
            float weight = item.itemProperties.weight - 1f;
            bool inHand = p.isHoldingObject && p.currentItemSlot == slot;
            p.DestroyItemInSlotAndSync(slot);
            if (!inHand)
            {
                p.carryWeight = Mathf.Clamp(p.carryWeight - weight, 1f, 10f);
            }
            HUDManager.Instance.itemSlotIcons[slot].enabled = false;
            StartOfRound.Instance.SendChangedWeightEvent();
            return worth;
        }

        /// <summary>Somebody it can get at: outside, not in the ship, not in the Cruiser.</summary>
        internal static bool Smells(PlayerControllerB p) => p != null && p.isPlayerControlled && !p.isPlayerDead && !p.isInsideFactory && !p.isInHangarShipRoom && !p.isInElevator && !p.inVehicleAnimation
            && !p.inAnimationWithEnemy && p.transform.position.y > -60f && (p.physicsParent == null || p.physicsParent.GetComponentInParent<VehicleController>() == null);

        // ------------------------------------------------------------------ an arm in its mouth

        private void Arm(byte kind)
        {
            sbyte who = (sbyte)Me.playerClientId;
            Net.ToHost("PyChoirArm", w =>
            {
                w.WriteValueSafe(kind);
                w.WriteValueSafe(who);
            });
        }

        /// <summary>What this player pulled out goes straight into their hands.</summary>
        private System.Collections.IEnumerator IntoHands(ulong id)
        {
            float until = Time.time + 2f;
            while (Time.time < until)
            {
                yield return null;
                var g = Net.Manager != null && Net.Manager.SpawnManager.SpawnedObjects.TryGetValue(id, out var o) && o != null ? o.GetComponent<GrabbableObject>() : null;
                if (g != null && (g.isHeld || Items.TakeOffHold.GrabIntoInventory(Me, g)))
                {
                    Plugin.Log.LogInfo("The Choir: the hoard is in this player's hands.");
                    yield break;
                }
            }
            Plugin.Log.LogInfo("The Choir: no hand free for the hoard, it lies at their feet.");
        }

        private Vector3 reachAt;
        private bool reachSet;

        /// <summary>Asleep, its hoard lies in one open mouth. Whoever reaches in and feels the teeth tremble has a moment to let go.</summary>
        private void Arms()
        {
            bool there = state == Is.Sleep && hoard > 0 && mouth >= 0 && flat > 0.8f;
            if (lump == null && there && PyChoirHoard.Look != null)
            {
                lump = PyChoirHoard.Look.Spawn(Vector3.zero, Quaternion.identity, 1f, transform);
            }
            if (lump != null)
            {
                lump.SetActive(there && !hidden);
            }
            reach.interactable = there && Time.time - shutAt > 1.6f;
            if (!there)
            {
                holding = reachSet = false;
                reach.transform.localPosition = Vector3.down * 40f;
                return;
            }
            float s = PyChoirRig.Size[mouth];
            var head = body.head[mouth];
            // the head breathes and turns a little in its sleep, the place to reach into does not: it is laid down once, over the whole mouth
            var maw = head.position + head.rotation * (new Vector3(0f, 0.15f, 1.75f) * s);
            if (!reachSet || Time.time - stateAt < 4f || !holding && (maw - reachAt).sqrMagnitude > 0.8f * 0.8f)
            {
                reachSet = true;
                reachAt = maw;
                reach.transform.SetPositionAndRotation(maw, Quaternion.LookRotation(Flat(head.forward).normalized));
                reach.GetComponent<BoxCollider>().size = new Vector3(2.2f, 1.9f, 2.5f) * s;
            }
            if (lump != null)
            {
                lump.transform.SetPositionAndRotation(body.jaw[mouth].position + body.jaw[mouth].rotation * (new Vector3(0f, -0.26f, 1.02f) * s), body.jaw[mouth].rotation * Quaternion.Euler(0f, 35f, 0f));
            }
            var p = Me;
            bool now = p.hoveringOverTrigger == reach && p.isHoldingInteract && !p.isPlayerDead && reach.interactable;
            float t = Time.time;
            if (now && !holding)
            {
                held = t;
                trembled = false;
                snapAt = -1f;
                // more often than not nothing happens
                trembleAt = debugTremble || Random.value < 0.45f ? t + Random.Range(0.5f, 1.7f) : float.MaxValue;
            }
            holding = now;
            if (!now)
            {
                return;
            }
            if (!trembled && t > trembleAt)
            {
                trembled = true;
                snapAt = t + 0.7f;
                shakeAt = t;
                shakeHead = mouth;
                moon.PlayAt("pc_chatter", Mouth(mouth), 5f, 30f, 1f);
                Arm(2);
            }
            if (trembled && snapAt > 0f && t > snapAt)
            {
                snapAt = -1f;
                snapHead = mouth;
                shutAt = t;
                reach.interactable = false;
                reach.currentCooldownValue = 1.6f;
                HUDManager.Instance.holdFillAmount = 0f;
                HUDManager.Instance.ShakeCamera(ScreenShakeType.Big);
                moon.PlayAt("pc_snap2", Mouth(mouth), 6f, 60f, 1f);
                Arm(3);
                p.DamagePlayer(45, true, true, CauseOfDeath.Mauling);
            }
        }

        // ------------------------------------------------------------------ light, sound, soot

        private void Light(float dt, bool inside)
        {
            for (int k = 0; k < N; k++)
            {
                bool fed = (full >> k & 1) != 0;
                float want = Mathf.Clamp01(open[k] / 16f) * (state == Is.Sleep ? 0.35f : fed ? 0.1f : Mathf.Lerp(0.65f, 1.25f, heat));
                lit[k] = Mathf.MoveTowards(lit[k], want, dt * 1.6f);
                block.SetColor(Emissive, new Color(1f, 0.75f, 0.6f) * lit[k]);
                throat[k].SetPropertyBlock(block);
                lamp[k].enabled = !inside && lit[k] > 0.03f;
                glow[k].SetIntensity(Mathf.Max(0.01f, lit[k] * 26f), LightUnit.Lumen);
            }
        }

        private static readonly int Emissive = Shader.PropertyToID("_EmissiveColor");

        private void Sound(float dt, bool inside, bool ship)
        {
            float v = ModConfig.PyreChoirVolume.Value * (ship ? 0.6f : 1f);
            bool quiet = state == Is.Hush || state == Is.Strike || state == Is.Sleep || state == Is.Eat && Time.time - stateAt < 1.5f;
            for (int i = 0; i < N; i++)
            {
                int k = PyChoirRig.VoiceOf[i];
                bool on = !quiet && !inside && (full >> k & 1) == 0 && (shut >> k & 1) == 0 && !(state == Is.Eat && k == mouth) && !(state == Is.Rising && Time.time - stateAt < 3.5f);
                // it falls silent within a breath and starts again slowly
                float step = dt * (on ? 1.1f : quiet ? 14f : 3f);
                Loop(calm[i], on ? v * 0.62f * (1f - heat) : 0f, step);
                Loop(hunt[i], on ? v * 0.72f * heat : 0f, step);
            }
            if (state == Is.Eat && mouth >= 0)
            {
                chew.transform.position = body.head[mouth].position;
            }
            Loop(chew, state == Is.Eat && Time.time - stateAt > 0.6f && !inside ? v * 0.8f : 0f, dt * 3f);
            Loop(snore, state == Is.Sleep && !inside ? v * 0.7f : 0f, dt * 0.7f);
            Loop(drag, inside ? 0f : v * 0.75f * Mathf.Clamp01(speed / 4.5f), dt * 2f);
            if (state == Is.Eat && !gulped && Time.time - stateAt > 0.9f && mouth >= 0)
            {
                gulped = true;
                moon.PlayAt("pc_gulp", body.head[mouth].position, 7f, 50f, 1f);
            }
            gulped &= state == Is.Eat;
        }

        private bool gulped;

        /// <summary>All four voices run from the first moment on, heard or not, so that they stay together.</summary>
        private static void Loop(AudioSource s, float to, float step)
        {
            s.volume = Mathf.MoveTowards(s.volume, to, step);
            if (!s.isPlaying && s.clip != null)
            {
                s.Play();
            }
        }

        public string DebugState() => $"weight {Me.carryWeight:0.00} hp {Me.health} day {PyMoon.DayTime:0.00} {state} for {Time.time - stateAt:0.0} s at {chest.x:0.0},{chest.y:0.0},{chest.z:0.0} yaw {yaw:0} speed {speed:0.0} prey {prey} mouth {mouth} fed {System.Convert.ToString(full, 2).PadLeft(4, '0')} shut {System.Convert.ToString(shut, 2).PadLeft(4, '0')} hoard {hoard} heat {heat:0.0} wide {wide:0.00} open {string.Join("/", open.Select(o => o.ToString("0")))} voices {string.Join("/", calm.Concat(hunt).Select(s => s.volume.ToString("0.00")))} reach {reach.interactable} at {reach.transform.position} arm {holding}/{trembled}{(Net.IsHost ? HostDebug() : "")}";
    }

    /// <summary>What shovels, knives, shotguns and Mario hit, and what noises reach: one round each head.</summary>
    internal sealed class ChoirHitbox : MonoBehaviour, IHittable, INoiseListener, Mario.IMarioTarget
    {
        public byte Head;
        private Collider box;

        private void OnEnable() => Mario.MarioCombat.Others.Add(this);

        private void OnDisable() => Mario.MarioCombat.Others.Remove(this);

        public bool Standing => box != null || TryGetComponent(out box);

        public Bounds Body => box.bounds;

        public string Name => "The Choir";

        public void Struck(int force, Vector3 direction, PlayerControllerB who) => Hit(force, direction, who);

        public void DetectNoise(Vector3 noisePosition, float noiseLoudness, int timesPlayedInOneSpot, int noiseID)
        {
            if (Net.IsHost)
            {
                PyChoir.Instance?.HostNoise(noisePosition, noiseLoudness);
            }
        }

        public bool Hit(int force, Vector3 hitDirection, PlayerControllerB playerWhoHit = null, bool playHitSFX = false, int hitID = -1)
        {
            byte head = Head, f = (byte)Mathf.Clamp(force, 1, 100);
            Net.ToHost("PyChoirHit", w =>
            {
                w.WriteValueSafe(head);
                w.WriteValueSafe(f);
            });
            return true;
        }
    }

    [HarmonyPatch]
    internal static class ChoirHarm
    {
        [HarmonyPostfix]
        [HarmonyPatch(typeof(StunGrenadeItem), nameof(StunGrenadeItem.StunExplosion))]
        private static void Stun(Vector3 explosionPosition)
        {
            if (Net.IsHost)
            {
                PyChoir.Instance?.HostBlast(explosionPosition, 12f);
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(Landmine), nameof(Landmine.SpawnExplosion))]
        private static void Blast(Vector3 explosionPosition, float damageRange)
        {
            if (Net.IsHost)
            {
                PyChoir.Instance?.HostBlast(explosionPosition, Mathf.Max(damageRange, 4f) + 2.5f);
            }
        }
    }
}

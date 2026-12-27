using System.Collections.Generic;
using System.Linq;
using BowserMod.Assets;
using GameNetcodeStuff;
using HarmonyLib;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace BowserMod.Pyre
{
    /// <summary>
    /// Solitude, the red thing in the pit of 132 Pyre. It hunts whoever is far from the others; a group it only looks at. Its mouth opens down to the floor and
    /// waits in walled-up doorways, posed as a dark passage. Its arms grow: they take somebody many metres away and put them into that mouth. Whoever is
    /// swallowed sits alive in the dark and can be heard. The wheel in its back lets them out.
    /// The host thinks (PySolHost.cs) and tells everybody; every copy moves the same body, and each one decides alone whether its own player was caught
    /// (PySolBelly.cs has what happens to that player).
    /// </summary>
    internal sealed partial class PySol : MonoBehaviour
    {
        internal enum Is : byte { Away, Walk, Watch, Sneak, Arch, Rise, Stalk, Wind, Reach, Recover, Drag, Gulp, Full, Spit, Stun, Flee }

        private enum Ev : byte { Hurt, Swat, Digest, Out, Scream, Thump, Relic }

        internal const float ArchTime = 1.7f, RiseTime = 1.5f, WindTime = 0.95f, WindArch = 0.6f, ReachTime = 0.36f, GulpTime = 1.7f, SpitTime = 1.3f, StunTime = 3.6f, FarReach = 9f, CatchReach = 1.35f;

        public static PySol Instance { get; private set; }

        private PyHell hell;
        private PySolRig.Body body;
        private GameObject root, scan;
        private Transform at;
        private Renderer[] all;
        private Renderer wheelGlow, glints;
        private HDAdditionalLightData wheelLight;
        private AudioSource draft, breath, drag, wheelSound;
        private SolHitbox hitBody, hitArms;
        private InteractTrigger wheel;
        private readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
        private readonly List<Transform> embers = new List<Transform>();
        private readonly List<(Vector3 from, float age, float life)> emberWay = new List<(Vector3, float, float)>();

        // the same on every copy
        private Is state;
        private float stateAt, yaw, footYaw;
        private Vector3 pos, netAt, netGo, aim, foot;
        private int prey = -1, victim = -1, turning = -1;
        private float turned;
        private bool posed, relicLeft = true, solo;

        // the body of this copy
        private bool laid, hidden;
        private float speed, legs = 1f, duck, arch, jaw, curl, belly, gulp = -1f, wheelAngle, roofIn, roof = 9f, seen, sway, creakIn = 4f;
        private Vector3 posWas, hips, chest, head;
        private Quaternion chestTurn = Quaternion.identity, headTurn = Quaternion.identity;
        private readonly Vector3[] hand = new Vector3[2], handFrom = new Vector3[2], feet = new Vector3[2], stepFrom = new Vector3[2], stepTo = new Vector3[2];
        private readonly Quaternion[] palm = { Quaternion.identity, Quaternion.identity }, sole = { Quaternion.identity, Quaternion.identity };
        private readonly float[] stepAt = { -9f, -9f }, stepLong = { 0.4f, 0.4f };
        private readonly bool[] stepping = new bool[2];

        private static readonly int Emissive = Shader.PropertyToID("_EmissiveColor");
        private static readonly Color Coal = new Color(2.2f, 0.42f, 0.10f);

        private static int Walls => StartOfRound.Instance.collidersAndRoomMaskAndDefault;

        private static PlayerControllerB Me => GameNetworkManager.Instance != null ? GameNetworkManager.Instance.localPlayerController : null;

        private static PlayerControllerB[] All => StartOfRound.Instance.allPlayerScripts;

        private static int Id(PlayerControllerB p) => p != null ? (int)p.playerClientId : -2;

        /// <summary>0..1: how much the sounds of the place have left whoever is chosen.</summary>
        public static float Hush { get; private set; }

        // ------------------------------------------------------------------ messages

        public static void RegisterMessages()
        {
            Net.On("PySol", (sender, r) =>
            {
                r.ReadValueSafe(out byte s);
                r.ReadValueSafe(out Vector3 where);
                r.ReadValueSafe(out Vector3 go);
                r.ReadValueSafe(out float turnedTo);
                r.ReadValueSafe(out sbyte who);
                r.ReadValueSafe(out sbyte inside);
                r.ReadValueSafe(out Vector3 to);
                r.ReadValueSafe(out Vector3 stand);
                r.ReadValueSafe(out float standYaw);
                r.ReadValueSafe(out sbyte hands);
                r.ReadValueSafe(out byte done);
                r.ReadValueSafe(out byte flags);
                Instance?.Hear((Is)s, where, go, turnedTo, who, inside, to, stand, standYaw, hands, done / 255f, flags);
            });
            Net.On("PySolEv", (sender, r) =>
            {
                r.ReadValueSafe(out byte kind);
                r.ReadValueSafe(out sbyte who);
                r.ReadValueSafe(out Vector3 where);
                Instance?.HearEvent((Ev)kind, who, where);
            });
            // from whoever it concerns, to the host
            Net.On("PySolAsk", (sender, r) =>
            {
                r.ReadValueSafe(out byte what);
                r.ReadValueSafe(out sbyte who);
                r.ReadValueSafe(out byte more);
                if (Net.Owns(sender, who))
                {
                    Instance?.HostAsk((Ask)what, who, more);
                }
            });
        }

        /// <summary>What a player's own copy tells the host.</summary>
        private enum Ask : byte { Caught, Entered, Gone, Broke, Forced, Hit, WheelOn, WheelOff, WheelDone, Scream, Thump, Relic }

        private static void Tell(Ask what, int more = 0)
        {
            var me = Me;
            if (me == null)
            {
                return;
            }
            sbyte who = (sbyte)me.playerClientId;
            Net.ToHost("PySolAsk", w =>
            {
                w.WriteValueSafe((byte)what);
                w.WriteValueSafe(who);
                w.WriteValueSafe((byte)Mathf.Clamp(more, 0, 255));
            });
        }

        public static void Create(PyHell hell, Transform root)
        {
            if (root != null && Instance == null)
            {
                hell.gameObject.AddComponent<PySol>().Setup(hell, root);
            }
        }

        private void Setup(PyHell owner, Transform model)
        {
            Instance = this;
            Hush = 0f;
            hell = owner;
            root = model.gameObject;
            model.SetParent(transform, false);
            model.localScale = Vector3.one;
            body = new PySolRig.Body(model);
            model.Find("Maw").GetComponent<MeshFilter>().sharedMesh = body.maw.Make();
            var hide = model.GetComponentInChildren<SkinnedMeshRenderer>(true);
            hide.updateWhenOffscreen = false;
            hide.localBounds = new Bounds(new Vector3(0f, 1.5f, 0f), Vector3.one * 26f);
            bellyRoot = model.Find("Belly");
            all = root.GetComponentsInChildren<Renderer>(true).Where(r => !r.transform.IsChildOf(bellyRoot)).ToArray();
            wheelGlow = body.b[PySolRig.Wheel].Find("WheelGlow").GetComponent<Renderer>();
            glints = body.b[PySolRig.Head].Find("Glints").GetComponent<Renderer>();
            wheelLight = body.b[PySolRig.Wheel].Find("WheelLight").GetComponent<HDAdditionalLightData>();
            wheelLight.GetComponent<Light>().shadows = LightShadows.None;
            at = new GameObject("Py.Solitude").transform;
            at.SetParent(transform, false);
            hitBody = Box("Py.SolBody", false);
            hitArms = Box("Py.SolArms", true);
            draft = Loop("so_draft", 3f, 26f);
            breath = Loop("so_breath", 2f, 20f);
            drag = Loop("so_drag", 3f, 24f);
            wheelSound = Loop("so_wheel", 3f, 34f);
            var node = World.ScanNode.Create(at, new Vector3(0f, 2.2f, 0f), "Solitude", "It counts who is with you.", World.ScanNode.Danger, 1, 40);
            node.creatureScanID = World.Bestiary.Solitude.FileId;
            scan = node.gameObject;
            World.RadarDot.Add(at);
            wheel = Company.DrillFx.Trigger(body.b[PySolRig.Wheel], "Py.SolWheel", new Vector3(0f, 0f, 0.12f), new Vector3(1.1f, 1.1f, 0.7f), 3f, p => Tell(Ask.WheelDone));
            wheel.hoverTip = "Turn the wheel : [E] (hold)";
            Embers();
            BellySetup();
            root.SetActive(false);
            at.gameObject.SetActive(false);
            HostSetup();
        }

        private SolHitbox Box(string name, bool arms)
        {
            var g = new GameObject(name) { layer = 19 };
            g.transform.SetParent(at, false);
            var c = g.AddComponent<CapsuleCollider>();
            c.isTrigger = true;
            c.direction = arms ? 2 : 1;
            c.radius = arms ? 0.55f : 0.5f;
            c.height = arms ? 1f : 3f;
            var h = g.AddComponent<SolHitbox>();
            h.Arms = arms;
            if (!arms)
            {
                World.Zappable.Put(g, "Solitude", 0, 0.8f, CanShock, HostShock);
                World.Voices.Put(g, "Solitude", () => state != Is.Away && state != Is.Spit); // from the passage it poses as, too
            }
            return h;
        }

        /// <summary>Posing as a passage it must not give itself away to a gun that merely looks around: only to one pointed right at it.</summary>
        private bool CanShock()
        {
            if (state == Is.Away || state == Is.Spit)
            {
                return false;
            }
            if (state != Is.Arch)
            {
                return true;
            }
            var me = GameNetworkManager.Instance.localPlayerController;
            return me != null && Vector3.Angle(me.gameplayCamera.transform.forward, hitBody.transform.position - me.gameplayCamera.transform.position) < 12f;
        }

        private AudioSource Loop(string clip, float min, float max)
        {
            var g = new GameObject("Py." + clip);
            g.transform.SetParent(at, false);
            var s = ModAudio.AddSource(g, min, max);
            s.clip = hell.Clip(clip);
            s.loop = true;
            s.volume = 0f;
            return s;
        }

        private void Embers()
        {
            var look = wheelGlow.sharedMaterial;
            var mesh = new Mesh { name = "Ember" };
            mesh.vertices = new[] { new Vector3(-.5f, 0f, 0f), new Vector3(0f, .5f, 0f), new Vector3(.5f, 0f, 0f), new Vector3(0f, -.5f, 0f), new Vector3(0f, 0f, .5f), new Vector3(0f, 0f, -.5f) };
            mesh.triangles = new[] { 0, 1, 4, 1, 2, 4, 2, 3, 4, 3, 0, 4, 1, 0, 5, 2, 1, 5, 3, 2, 5, 0, 3, 5 };
            mesh.RecalculateNormals();
            for (int i = 0; i < 16; i++)
            {
                var g = new GameObject("Py.Ember");
                g.transform.SetParent(at, false);
                g.AddComponent<MeshFilter>().sharedMesh = mesh;
                var r = g.AddComponent<MeshRenderer>();
                r.sharedMaterial = look;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                g.SetActive(false);
                embers.Add(g.transform);
                emberWay.Add((Vector3.zero, 99f, 1f));
            }
        }

        private void OnDestroy()
        {
            Freed(null);
            for (int i = 0; StartOfRound.Instance != null && i < All.Length; i++)
            {
                Shown(i, true);
            }
            Hush = 0f;
            if (Instance == this)
            {
                Instance = null;
            }
        }

        private void Tell()
        {
            tellIn = state == Is.Away || state == Is.Watch || state == Is.Arch ? 0.8f : 0.12f;
            Net.ToAll("PySol", w =>
            {
                w.WriteValueSafe((byte)state);
                w.WriteValueSafe(pos);
                w.WriteValueSafe(netGo);
                w.WriteValueSafe(yaw);
                w.WriteValueSafe((sbyte)prey);
                w.WriteValueSafe((sbyte)victim);
                w.WriteValueSafe(aim);
                w.WriteValueSafe(foot);
                w.WriteValueSafe(footYaw);
                w.WriteValueSafe((sbyte)turning);
                w.WriteValueSafe((byte)(Mathf.Clamp01(turned) * 255f));
                w.WriteValueSafe((byte)((posed ? 1 : 0) | (relicLeft ? 2 : 0) | (solo ? 4 : 0)));
            });
        }

        private void Hear(Is s, Vector3 where, Vector3 go, float turnedTo, int who, int inside, Vector3 to, Vector3 stand, float standYaw, int hands, float done, byte flags)
        {
            if (Net.IsHost)
            {
                return;
            }
            if (state == Is.Away || (where - pos).sqrMagnitude > 100f)
            {
                pos = where;
                laid = false;
            }
            netAt = where;
            netGo = go;
            yaw = turnedTo;
            prey = who;
            aim = to;
            foot = stand;
            footYaw = standYaw;
            turning = hands;
            turned = done;
            posed = (flags & 1) != 0;
            relicLeft = (flags & 2) != 0;
            solo = (flags & 4) != 0;
            Holds(inside);
            Enter(s);
        }

        /// <summary>Host: something everybody sees or hears at once.</summary>
        private void Say(Ev kind, int who, Vector3 where)
        {
            Net.ToAll("PySolEv", w =>
            {
                w.WriteValueSafe((byte)kind);
                w.WriteValueSafe((sbyte)who);
                w.WriteValueSafe(where);
            });
        }

        private void HearEvent(Ev kind, int who, Vector3 where)
        {
            bool mine = who == Id(Me);
            switch (kind)
            {
                case Ev.Hurt:
                    painAt = Time.time;
                    Play("so_hurt", head, 4f, 45f, 1f, Random.Range(0.92f, 1.08f));
                    break;
                case Ev.Swat:
                    swatAt = Time.time;
                    aim = where;
                    handFrom[0] = hand[0];
                    handFrom[1] = hand[1];
                    Play("so_reach", chest, 3f, 26f, 0.8f, 1.25f);
                    Swatted(where);
                    break;
                case Ev.Digest:
                    digested = who;
                    if (mine)
                    {
                        Digested();
                    }
                    break;
                case Ev.Out:
                    Freed(where, mine);
                    break;
                case Ev.Scream:
                    Scream(who, (int)where.x, mine);
                    break;
                case Ev.Thump:
                    thumpAt = Time.time;
                    if (!mine)
                    {
                        Play(Random.value < 0.5f ? "so_thump1" : "so_thump2", chest, 2f, 22f, 1f, Random.Range(0.9f, 1.1f));
                    }
                    break;
                case Ev.Relic:
                    relicLeft = false;
                    break;
            }
        }

        private float painAt = -9f, swatAt = -9f, thumpAt = -9f;

        private void Play(string clip, Vector3 where, float min, float max, float volume, float pitch = 1f)
        {
            if (viewing)
            {
                hell.PlayAt(clip, where, min, max, volume, pitch);
            }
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
            judged = false;
            bool up = s != Is.Away;
            if (root.activeSelf != up)
            {
                root.SetActive(up);
                at.gameObject.SetActive(up);
                laid = false;
            }
            // the scanner does not tell a passage from what poses as one
            scan.SetActive(s != Is.Arch);
            handFrom[0] = hand[0];
            handFrom[1] = hand[1];
            var mouth = Mouth;
            switch (s)
            {
                case Is.Arch:
                    Play("so_creak2", foot + Vector3.up * 2f, 3f, 24f, 0.55f, 0.8f);
                    break;
                case Is.Rise:
                    if (posed && arch > 0.5f)
                    {
                        Play("so_shut", foot + Vector3.up * 2f, 5f, 50f, 1f);
                        Near(18f, 0.7f);
                    }
                    break;
                case Is.Stalk:
                    if (was != Is.Recover && was != Is.Rise && prey == Id(Me))
                    {
                        Play("so_creak1", head, 4f, 40f, 0.9f, 0.7f);
                    }
                    break;
                case Is.Wind:
                    Play("so_inhale", mouth, 4f, 34f, 1f, posed ? 1.35f : 1f);
                    if (prey == Id(Me))
                    {
                        Me.JumpToFearLevel(0.9f);
                    }
                    break;
                case Is.Reach:
                    Play("so_reach", (mouth + aim) * 0.5f, 5f, 45f, 1f, Random.Range(0.95f, 1.05f));
                    break;
                case Is.Drag:
                    Play("so_grab", aim, 4f, 36f, 1f);
                    break;
                case Is.Gulp:
                    Play("so_gulp", mouth, 5f, 46f, 1f);
                    break;
                case Is.Spit:
                    Play("so_spit", mouth, 5f, 46f, 1f);
                    break;
                case Is.Stun:
                    Play("so_hurt", head, 5f, 50f, 1f, 0.8f);
                    break;
            }
            LocalEnter(s);
            if (Net.IsHost || ModConfig.DebugKeys.Value)
            {
                Plugin.Log.LogInfo($"Solitude: {was} -> {s} at {pos.x:0.0},{pos.y:0.0},{pos.z:0.0}{(prey >= 0 ? " after player " + prey : "")}{(victim >= 0 ? " holds player " + victim : "")}{(posed ? " as a passage" : "")}.");
            }
        }

        private void Near(float range, float fear)
        {
            var p = Me;
            if (p != null && !p.isPlayerDead && (p.transform.position - pos).sqrMagnitude < range * range)
            {
                p.JumpToFearLevel(fear);
            }
        }

        private Vector3 Mouth => laid ? body.maw.Middle : pos + Vector3.up * 2.2f;

        private Quaternion Facing => Quaternion.Euler(0f, yaw, 0f);

        private Quaternion FootTurn => Quaternion.Euler(0f, footYaw, 0f);

        private static Vector3 Chest(PlayerControllerB p) => p.transform.position + Vector3.up * (p.isCrouching ? 0.8f : 1.3f);

        private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

        private static float Yaw(Vector3 d, float otherwise) => d.x * d.x + d.z * d.z > 0.0025f ? Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg : otherwise;

        private static float Down(Vector3 p, float fallback) => Physics.Raycast(new Vector3(p.x, p.y + 1.3f, p.z), Vector3.down, out var h, 4f, Walls, QueryTriggerInteraction.Ignore) ? h.point.y : fallback;

        // ------------------------------------------------------------------ every frame

        private bool viewing;

        private void LateUpdate()
        {
            var sor = StartOfRound.Instance;
            if (sor == null || Me == null || hell == null || TimeOfDay.Instance == null)
            {
                return;
            }
            float dt = Mathf.Min(Time.deltaTime, 0.1f);
            viewing = PyHell.ViewInside;
            if (Net.IsHost)
            {
                Think(sor, dt);
            }
            bool mine = prey == Id(Me) && (state == Is.Sneak || state == Is.Arch || state == Is.Stalk || state == Is.Wind || state == Is.Rise || state == Is.Reach || state == Is.Recover) || victim == Id(Me);
            Hush = Mathf.MoveTowards(Hush, mine ? 1f : 0f, dt / (mine ? 5f : 8f));
            if (state == Is.Away)
            {
                LocalFrame(dt);
                return;
            }
            Move(dt);
            bool far = !viewing || LocalInside || !hell.CameraNear(pos, 75f);
            if (far != hidden)
            {
                hidden = far;
                foreach (var r in all)
                {
                    r.forceRenderingOff = far;
                }
            }
            Lay(dt);
            Judge();
            LocalFrame(dt);
            Guests(dt);
            Light(dt);
            Sound(dt);
            Draw(dt);
            Boxes();
        }

        private void Move(float dt)
        {
            if (!Net.IsHost)
            {
                netAt += netGo * dt;
                pos = (netAt - pos).sqrMagnitude > 36f ? netAt : Vector3.Lerp(pos, netAt, 1f - Mathf.Exp(-dt * 9f));
            }
            speed = Mathf.Lerp(speed, laid ? Mathf.Min(9f, (pos - posWas).magnitude / Mathf.Max(dt, 0.001f)) : 0f, 1f - Mathf.Exp(-dt * 6f));
            posWas = pos;
            at.position = pos;
            float t = Time.time - stateAt;
            bool open = posed && (state == Is.Arch || state == Is.Wind || state == Is.Reach || state == Is.Drag || state == Is.Recover && t < 0.8f);
            arch = Mathf.MoveTowards(arch, open ? 1f : 0f, dt / (open ? ArchTime : state == Is.Gulp ? 1.1f : 0.75f));
            float want = state == Is.Wind ? Mathf.Lerp(0.02f, 0.55f, t / WindTime) : state == Is.Reach || state == Is.Drag ? 1.35f : state == Is.Spit ? 1.25f * Mathf.Clamp01(Mathf.Sin(t / SpitTime * Mathf.PI) * 1.8f) : state == Is.Gulp && t < 0.45f ? 1.35f : state == Is.Stun ? 0.35f + 0.1f * Mathf.Sin(Time.time * 5f) : Time.time - painAt < 0.7f ? 0.45f : Time.time - swatAt < 0.6f ? 0.3f : 0f;
            jaw = Mathf.Lerp(jaw, want, 1f - Mathf.Exp(-dt * (state == Is.Reach ? 11f : state == Is.Gulp ? 9f : 6f)));
            gulp = state == Is.Gulp ? Mathf.Clamp01((t - 0.35f) / (GulpTime - 0.4f)) : state == Is.Spit && t < 0.62f ? 1f - Mathf.Clamp01(t / 0.62f) : -1f;
            belly = Mathf.MoveTowards(belly, state == Is.Full || state == Is.Gulp && t > GulpTime * 0.72f || state == Is.Spit && t < 0.12f ? 1f : 0f, dt / 0.5f);
            if (turning >= 0)
            {
                wheelAngle += dt * 95f;
            }
        }

        /// <summary>How high it may stand here: in the great halls it grows, in the passages it bows.</summary>
        private void Roof(float dt)
        {
            if ((roofIn -= dt) <= 0f)
            {
                roofIn = 0.35f;
                roof = Physics.SphereCast(pos + Vector3.up * 1.4f, 0.28f, Vector3.up, out var h, 7f, Walls, QueryTriggerInteraction.Ignore) ? 1.4f + h.distance + 0.28f : 9f;
            }
            float top = Mathf.Min(roof - 0.28f, state == Is.Watch ? 5.0f : 4.6f);
            float l = Mathf.Clamp(1f + (top - 3.5f) / 1.41f, 1f, 1.95f), k = 1f - Mathf.Exp(-dt * 1.7f);
            legs = Mathf.Lerp(legs, state == Is.Drag || state == Is.Gulp || state == Is.Spit || state == Is.Stun ? 1f : l, k);
            duck = Mathf.Lerp(duck, Mathf.Clamp01((3.5f - top) / 1.0f), k * 1.6f);
        }

        private void Lay(float dt)
        {
            var q = Facing;
            float now = Time.time, t = now - stateAt;
            if (!laid)
            {
                laid = true;
                roofIn = 0f;
                speed = 0f;
                for (int k = 0; k < 2; k++)
                {
                    feet[k] = stepTo[k] = pos + q * new Vector3(PySolRig.Sign(k) * 0.2f, 0.09f, 0f);
                    sole[k] = q;
                    stepping[k] = false;
                    hand[k] = pos + q * new Vector3(PySolRig.Sign(k) * 0.73f, 0.7f, 0.05f);
                    palm[k] = PySolRig.Hang(k, q, Vector3.down);
                }
                hips = pos + Vector3.up * 1.5f;
                chest = pos + Vector3.up * 2.2f;
                head = pos + Vector3.up * 3.2f;
                chestTurn = headTurn = q;
                legs = 1f;
            }
            Roof(dt);
            Walk(dt, q);

            // where it looks
            Vector3? look = null;
            if (victim >= 0 && (state == Is.Drag || state == Is.Gulp))
            {
                look = Chest(All[victim]);
            }
            else if (state == Is.Reach || now - swatAt < 0.6f)
            {
                look = aim;
            }
            else if (prey >= 0 && prey < All.Length && All[prey].isPlayerControlled)
            {
                look = Chest(All[prey]) + Vector3.up * 0.7f;
            }

            sway += dt * (state == Is.Watch ? 0.5f : 1f);
            float bob = 0.045f * Mathf.Clamp01(speed / 2f) * Mathf.Sin((feetUp(0) - feetUp(1)) * 3f), wind = state == Is.Wind ? Mathf.SmoothStep(0f, 1f, t / (posed ? WindArch : WindTime)) : 0f;
            float lean = 6f + 9f * Mathf.Clamp01(speed / 3f) + 26f * duck, crouch = 0.34f * duck, headUp = 1.0f, headOn = 0.14f + 0.30f * Mathf.Clamp01(speed / 3f), nod = 6f, tilt = 4f * Mathf.Sin(sway * 0.7f), rate = 6f;
            curl = Mathf.Lerp(curl, state == Is.Drag || state == Is.Gulp ? 0.8f : state == Is.Stalk ? 0.10f : 0.22f, 1f - Mathf.Exp(-dt * 10f));
            switch (state)
            {
                case Is.Watch:
                    lean = 1f + 26f * duck;
                    headOn = 0.12f;
                    tilt = 13f * Mathf.Sin(sway * 0.42f);
                    rate = 2.5f;
                    break;
                case Is.Stalk:
                case Is.Sneak:
                    lean += 9f;
                    crouch += 0.10f;
                    headOn += 0.34f;
                    headUp -= 0.22f;
                    tilt = 9f * Mathf.Sin(sway * 0.8f);
                    break;
                case Is.Wind:
                    lean = -7f * wind + 10f * duck;
                    crouch += 0.12f * wind;
                    headOn = 0.10f;
                    nod = -9f * wind;
                    break;
                case Is.Reach:
                case Is.Drag:
                    lean = 13f;
                    crouch += 0.2f;
                    headOn = 0.52f;
                    headUp = 0.92f;
                    nod = -10f;
                    rate = 13f;
                    break;
                case Is.Gulp:
                    float up = Mathf.Sin(Mathf.Clamp01(t / GulpTime) * Mathf.PI);
                    lean = 8f - 16f * up;
                    headOn = 0.35f - 0.35f * up;
                    nod = -58f * up;
                    crouch += 0.12f;
                    break;
                case Is.Full:
                    lean = -3f + 5f * Mathf.Sin(sway * 1.1f) * Mathf.Clamp01(speed) + 22f * duck;
                    crouch += 0.18f;
                    headOn = 0.22f;
                    nod = 16f;
                    if (turning >= 0)
                    {
                        // somebody has their hands on the wheel: it cannot reach them there
                        lean = -13f + 4f * Mathf.Sin(now * 7f);
                        nod = -26f;
                        tilt = 16f * Mathf.Sin(now * 3.1f);
                        rate = 10f;
                    }
                    break;
                case Is.Spit:
                    float push = Mathf.Sin(Mathf.Clamp01(t / SpitTime) * Mathf.PI);
                    lean = 34f * push;
                    crouch += 0.34f * push;
                    headOn = 0.35f + 0.45f * push;
                    headUp = 1f - 0.35f * push;
                    nod = 20f * push;
                    rate = 11f;
                    break;
                case Is.Stun:
                    lean = 30f;
                    crouch += 0.4f;
                    headOn = 0.55f;
                    headUp = 0.72f;
                    nod = 34f + 5f * Mathf.Sin(now * 4f);
                    tilt = 14f * Mathf.Sin(now * 2.6f);
                    break;
                case Is.Flee:
                    lean += 12f;
                    headOn += 0.2f;
                    break;
            }
            float hurt = Mathf.Clamp01(1f - (now - painAt) / 0.6f), thump = Mathf.Clamp01(1f - (now - thumpAt) / 0.35f);
            lean += 14f * hurt;
            tilt += 18f * hurt * Mathf.Sin(now * 13f);
            float ease = 1f - Mathf.Exp(-dt * rate);
            // (heights and leanings are eased relative to where it stands, so that it never trails behind itself)
            var move = pos - bodyAt;
            bodyAt = pos;
            hips += move;
            chest += move;
            head += move;
            float hipsHigh = 0.13f + 1.405f * legs - crouch + bob;
            var wantHips = pos + Vector3.up * hipsHigh + q * new Vector3(0f, 0f, -0.05f * duck - 0.14f * Mathf.Clamp01(lean / 40f));
            var wantTurn = q * Quaternion.Euler(lean, 6f * Mathf.Clamp01(speed) * Mathf.Sin((feetUp(0) - feetUp(1)) * 3f), 0f);
            hips = Vector3.Lerp(hips, wantHips, ease);
            chestTurn = Quaternion.Slerp(chestTurn, wantTurn, ease);
            chest = Vector3.Lerp(chest, hips + chestTurn * new Vector3(0f, 0.70f, 0f), 1f - Mathf.Exp(-dt * rate * 2.5f));
            var nape = chest + chestTurn * (PySolRig.NapeAt - PySolRig.ChestAt);
            var wantHead = chest + Vector3.up * (headUp - 0.40f * duck) + q * new Vector3(0.05f * Mathf.Sin(sway * 0.6f), 0f, headOn + 0.42f * duck);
            head = Vector3.Lerp(head, wantHead, ease);
            var face = q * Quaternion.Euler(nod, 0f, 0f);
            if (look.HasValue)
            {
                var d = Quaternion.Inverse(q) * (look.Value - head);
                float side = Mathf.Clamp(Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg, -75f, 75f), down = Mathf.Clamp(-Mathf.Atan2(d.y, new Vector2(d.x, d.z).magnitude) * Mathf.Rad2Deg, -30f, 42f);
                if (state == Is.Reach || state == Is.Drag)
                {
                    down = Mathf.Clamp(down - 20f, -30f, 10f);
                }
                if (state != Is.Gulp && state != Is.Spit && state != Is.Stun)
                {
                    face = q * Quaternion.Euler(down, side, 0f);
                }
            }
            headTurn = Quaternion.Slerp(headTurn, face * Quaternion.Euler(0f, 0f, tilt), ease);
            Hands(dt, q, t, wind, look);

            var s = PySolRig.Rest();
            float a = Mathf.SmoothStep(0f, 1f, arch);
            s.hips = hips;
            s.chest = chest + chestTurn * Vector3.forward * (0.03f * thump);
            s.head = head;
            s.hipsTurn = Quaternion.Slerp(q, chestTurn, 0.25f);
            s.chestTurn = chestTurn;
            s.headTurn = headTurn;
            s.footL = feet[0];
            s.footR = feet[1];
            s.soleL = sole[0];
            s.soleR = sole[1];
            s.knee = q * Vector3.forward;
            s.legs = legs;
            s.maw.drop = Mathf.Max(0.012f, jaw);
            s.maw.wide = Mathf.Lerp(0.075f, 0.52f, Mathf.Clamp01(jaw / 1.35f));
            s.maw.turn = headTurn;
            s.maw.facing = FootTurn;
            s.maw.foot = foot;
            s.maw.time = now;
            if (a > 0f)
            {
                var f = FootTurn;
                Vector3 P(float x, float y, float z) => foot + f * new Vector3(x, y, z);
                s.hips = Vector3.Lerp(s.hips, P(0f, 1.05f, -0.98f), a);
                s.chest = Vector3.Lerp(s.chest, P(0f, 1.95f, -0.86f), a);
                s.head = Vector3.Lerp(s.head, P(0f, 3.52f + 0.02f * Mathf.Sin(now * 0.9f), 0.16f), a);
                s.hipsTurn = Quaternion.Slerp(s.hipsTurn, f, a);
                s.chestTurn = Quaternion.Slerp(s.chestTurn, f * Quaternion.Euler(4f, 0f, 0f), a);
                // the head stays still: only the eyes are there to give it away
                s.headTurn = Quaternion.Slerp(s.headTurn, f * Quaternion.Euler(9f, 0f, 0f), a);
                s.footL = Vector3.Lerp(s.footL, P(-0.45f, 0.09f, -0.95f), a);
                s.footR = Vector3.Lerp(s.footR, P(0.45f, 0.09f, -0.95f), a);
                s.soleL = Quaternion.Slerp(s.soleL, f, a);
                s.soleR = Quaternion.Slerp(s.soleR, f, a);
                s.knee = Vector3.Slerp(s.knee, f * Vector3.back, a);
                s.legs = Mathf.Lerp(s.legs, 1f, a);
                s.maw.drop = Mathf.Lerp(s.maw.drop, 3.20f, a);
                s.maw.wide = Mathf.Lerp(s.maw.wide, 1.22f, a);
                s.maw.arch = a;
                s.maw.half = 1.74f;
                s.maw.high = 3.86f;
                s.maw.deep = 0.62f;
            }
            else
            {
                s.maw.half = 1f;
                s.maw.high = 1f;
            }
            s.handL = hand[0];
            s.handR = hand[1];
            s.palmL = palm[0];
            s.palmR = palm[1];
            s.elbowL = chestTurn * new Vector3(-0.8f, reaching ? 0.3f : -0.1f, reaching ? 0f : -1f);
            s.elbowR = chestTurn * new Vector3(0.8f, reaching ? 0.3f : -0.1f, reaching ? 0f : -1f);
            s.curl = curl;
            s.gulp = gulp;
            s.belly = Mathf.Clamp01(belly + 0.10f * thump * belly);
            s.wheel = wheelAngle;
            body.root.position = pos;
            body.Pose(s);
        }

        private Vector3 bodyAt;
        private bool reaching;

        private float feetUp(int k) => stepping[k] ? Mathf.Sin(Mathf.Clamp01((Time.time - stepAt[k]) / stepLong[k]) * Mathf.PI) : 0f;

        /// <summary>One long step after the other: a foot stands where it was put until the body has left it behind.</summary>
        private void Walk(float dt, Quaternion q)
        {
            var go = Flat(netGo);
            for (int k = 0; k < 2; k++)
            {
                var want = pos + q * new Vector3(PySolRig.Sign(k) * 0.20f, 0f, 0f) + Vector3.ClampMagnitude(go * 0.26f, 0.85f * legs);
                if (!stepping[k] && !stepping[1 - k] && arch < 0.4f)
                {
                    float off = Flat(want - feet[k]).magnitude, other = Flat(want - feet[1 - k]).magnitude;
                    if (off > (speed > 0.3f ? 0.42f : 0.20f) && off >= other - 0.35f || Quaternion.Angle(sole[k], q) > 48f)
                    {
                        stepping[k] = true;
                        stepAt[k] = Time.time;
                        stepLong[k] = Mathf.Lerp(0.56f, 0.26f, Mathf.Clamp01(speed / 5f));
                        stepFrom[k] = feet[k];
                        creakIn -= 0.5f;
                    }
                }
                if (!stepping[k])
                {
                    continue;
                }
                float u = (Time.time - stepAt[k]) / stepLong[k];
                want += go * Mathf.Max(0f, (1f - u) * stepLong[k]);
                want.y = Down(want, pos.y) + 0.09f;
                var p = Vector3.Lerp(stepFrom[k], want, Mathf.SmoothStep(0f, 1f, u));
                p.y += Mathf.Sin(Mathf.Clamp01(u) * Mathf.PI) * (0.16f + 0.16f * legs * Mathf.Clamp01(speed / 3f));
                feet[k] = p;
                sole[k] = Quaternion.Slerp(sole[k], q * Quaternion.Euler(26f * Mathf.Sin(Mathf.Clamp01(u) * Mathf.PI), 0f, 0f), 1f - Mathf.Exp(-dt * 12f));
                if (u >= 1f)
                {
                    stepping[k] = false;
                    feet[k] = want;
                    sole[k] = q;
                    Play("so_step" + Random.Range(1, 4), want, 2.5f, state == Is.Sneak ? 15f : 30f, (state == Is.Sneak ? 0.35f : 0.75f) * Mathf.Lerp(0.7f, 1f, legs - 1f), Random.Range(0.88f, 1.08f));
                }
            }
        }

        private void Hands(float dt, Quaternion q, float t, float wind, Vector3? look)
        {
            reaching = state == Is.Reach || state == Is.Drag || state == Is.Gulp && t < 0.5f;
            bool swat = Time.time - swatAt < 0.55f;
            for (int k = 0; k < 2; k++)
            {
                float e = PySolRig.Sign(k);
                var side = q * Vector3.right * e;
                var from = chest + chestTurn * new Vector3(PySolRig.ShoulderOff.x * e, PySolRig.ShoulderOff.y, 0f);
                Vector3 want;
                Quaternion turn;
                float rate = 7f;
                var d = reaching || swat ? aim - from : q * Vector3.forward;
                if (reaching)
                {
                    var hold = state == Is.Reach ? aim : Held + Vector3.up * 1.25f;
                    var x = Vector3.Cross(Vector3.up, hold - from).normalized * e;
                    d = hold - from;
                    if (state == Is.Reach)
                    {
                        // from where they were to the point they were told, fast and then all at once
                        float u = Mathf.Clamp01(t / ReachTime);
                        want = Vector3.Lerp(handFrom[k], hold + x * 0.46f, u * u * (2f - u)) + side * (0.5f * Mathf.Sin(u * Mathf.PI));
                        rate = 99f;
                    }
                    else
                    {
                        want = hold + x * 0.32f - d.normalized * 0.05f + Vector3.up * (e * 0.10f);
                        rate = 26f;
                    }
                    turn = Quaternion.LookRotation(d.normalized - x * 0.28f, Vector3.up);
                }
                else if (swat)
                {
                    float u = (Time.time - swatAt) / 0.55f;
                    want = k == 1 ? Vector3.Lerp(handFrom[k], aim + side * 0.4f, Mathf.Sin(Mathf.Clamp01(u * 1.5f) * Mathf.PI * 0.5f)) - side * (0.9f * u) : from + q * new Vector3(-0.5f, -0.8f, 0.2f);
                    turn = Quaternion.LookRotation(d.normalized, Vector3.up);
                    rate = 24f;
                }
                else if (state == Is.Wind)
                {
                    // drawn back and open: this is the moment to step aside
                    want = from + q * new Vector3(e * (0.45f + 0.30f * wind), -0.35f + 0.65f * wind, 0.35f - 0.30f * wind);
                    turn = Quaternion.LookRotation(q * new Vector3(e * 0.35f, 0.55f, 0.75f), q * Vector3.back);
                    rate = 9f;
                }
                else if (state == Is.Full)
                {
                    bool back = turning >= 0;
                    // it holds what it has; with somebody at the wheel it claws at its own back
                    want = back ? from + q * new Vector3(e * 0.55f, 0.1f + 0.12f * Mathf.Sin(Time.time * 6f + k), -0.55f) : hips + q * new Vector3(e * 0.25f, 0.25f + 0.05f * k, 0.44f);
                    turn = back ? Quaternion.LookRotation(q * new Vector3(-e * 0.4f, 0.2f, -1f), Vector3.up) : Quaternion.LookRotation(q * new Vector3(-e, -0.15f, 0.1f).normalized, q * Vector3.forward);
                }
                else if (state == Is.Stun)
                {
                    want = head + q * new Vector3(e * 0.20f, 0.02f, 0.05f);
                    turn = Quaternion.LookRotation(q * new Vector3(-e * 0.2f, 1f, 0.1f), q * Vector3.back);
                }
                else if (state == Is.Spit)
                {
                    want = feet[k] + side * 0.55f + q * Vector3.forward * 0.55f + Vector3.up * 0.4f;
                    turn = Quaternion.LookRotation(Vector3.down + q * Vector3.forward * 0.4f, q * Vector3.forward);
                }
                else
                {
                    // hanging, with a swing against the feet; hunting, they come forward
                    float on = state == Is.Stalk ? 0.55f : 0f, swing = Vector3.Dot(feet[1 - k] - pos, q * Vector3.forward) * 0.55f;
                    want = from + q * new Vector3(e * (0.26f - 0.05f * on), Mathf.Lerp(-1.80f, -1.15f, on) + 0.05f * Mathf.Sin(sway * 1.3f + k), 0.06f + swing * (1f - 0.6f * on) + 0.62f * on);
                    want.y = Mathf.Max(want.y, pos.y + 0.5f);
                    turn = PySolRig.Hang(k, q, Vector3.down + q * new Vector3(e * 0.06f, 0f, 0.05f + 0.9f * on));
                }
                if (arch > 0f && !reaching)
                {
                    float a = Mathf.SmoothStep(0f, 1f, arch) * (1f - wind);
                    var f = FootTurn;
                    want = Vector3.Lerp(want, foot + f * new Vector3(e * 1.34f, 0.12f, 0.30f), a);
                    turn = Quaternion.Slerp(turn, Quaternion.LookRotation(f * new Vector3(e * 0.05f, -0.10f, 1f), Vector3.up), a);
                }
                float ease = 1f - Mathf.Exp(-dt * rate);
                if (!reaching && !swat)
                {
                    hand[k] += pos - posLast;
                }
                hand[k] = Vector3.Lerp(hand[k], want, ease);
                palm[k] = Quaternion.Slerp(palm[k], turn, 1f - Mathf.Exp(-dt * Mathf.Min(rate, 18f)));
            }
            posLast = pos;
        }

        private Vector3 posLast;

        // ------------------------------------------------------------------ the one in its hands, on every copy

        /// <summary>How long it takes to pull somebody in: longer from farther away.</summary>
        private float DragTime => Mathf.Clamp((aim - MouthGoal).magnitude / 2.7f, 1.7f, 3.4f);

        private Vector3 MouthGoal => posed ? foot + FootTurn * new Vector3(0f, 1.7f, 0.1f) : pos + Facing * new Vector3(0f, 2.15f, 0.55f);

        /// <summary>The feet of whoever it holds.</summary>
        private Vector3 Held
        {
            get
            {
                float t = Time.time - stateAt;
                if (state == Is.Drag)
                {
                    float u = Mathf.Clamp01(t / DragTime);
                    u = u * u * 0.45f + u * 0.55f;
                    var way = Vector3.Lerp(aim, MouthGoal - FromGoal * 0.55f, u) + Vector3.down * 1.25f;
                    // over the floor, not through it, and lifted at the end
                    way.y += 0.22f * Mathf.Sin(u * Mathf.PI);
                    return way;
                }
                if (state == Is.Gulp)
                {
                    float u = Mathf.SmoothStep(0f, 1f, t / 0.55f);
                    return Vector3.Lerp(MouthGoal - FromGoal * 0.55f + Vector3.down * 1.25f, pos + Vector3.up * 0.35f, u);
                }
                return pos + Vector3.up * 0.35f;
            }
        }

        private Vector3 FromGoal => (MouthGoal - aim).sqrMagnitude > 0.01f ? (MouthGoal - aim).normalized : Facing * Vector3.back;

        private void Holds(int who)
        {
            if (victim == who)
            {
                return;
            }
            int was = victim;
            victim = who;
            if (was >= 0)
            {
                Shown(was, true);
                if (was == Id(Me))
                {
                    Freed(null);
                }
            }
            if (who == Id(Me))
            {
                TakenLocal();
            }
        }

        private readonly HashSet<int> unseen = new HashSet<int>();
        private float guestIn;

        /// <summary>Everybody else's copy of whoever it holds: moved along with it, and out of sight once swallowed. Their voice comes from in there.</summary>
        private void Guests(float dt)
        {
            if (victim < 0 || victim >= All.Length)
            {
                return;
            }
            var p = All[victim];
            if (p == Me || !p.isPlayerControlled || p.isPlayerDead)
            {
                return;
            }
            var to = Held;
            p.transform.position = Vector3.Lerp(p.transform.position, to, 1f - Mathf.Exp(-dt * 22f));
            p.serverPlayerPosition = p.transform.localPosition;
            bool gone = state == Is.Full || state == Is.Gulp && Time.time - stateAt > 0.5f || state == Is.Spit && Time.time - stateAt < 0.5f;
            if (gone && (guestIn -= dt) <= 0f)
            {
                guestIn = 0.4f;
                Shown(victim, false);
            }
        }

        private void Shown(int who, bool yes)
        {
            var p = who >= 0 && who < All.Length ? All[who] : null;
            if (p == null || p == Me || yes && !unseen.Remove(who))
            {
                return;
            }
            if (yes)
            {
                // whoever has died in there does not stand there again
                if (!p.isPlayerDead && digested != who)
                {
                    p.DisablePlayerModel(p.gameObject, true, true);
                }
                p.voiceMuffledByEnemy = false;
                StartOfRound.Instance.UpdatePlayerVoiceEffects();
                foreach (var r in dark)
                {
                    if (r != null)
                    {
                        r.forceRenderingOff = false;
                    }
                }
                foreach (var (l, full) in dim)
                {
                    if (l != null)
                    {
                        l.lightDimmer = full;
                    }
                }
                dark.Clear();
                dim.Clear();
                digested = -1;
                return;
            }
            if (unseen.Add(who))
            {
                p.voiceMuffledByEnemy = true;
                StartOfRound.Instance.UpdatePlayerVoiceEffects();
            }
            // (again and again: the game puts some of it back)
            p.DisablePlayerModel(p.gameObject, false, true);
            // (the slot for tools is apart from the others, and its lamp shines from the pocket)
            foreach (var g in p.ItemSlots.Concat(new[] { p.ItemOnlySlot }))
            {
                if (g == null)
                {
                    continue;
                }
                foreach (var r in g.GetComponentsInChildren<Renderer>(true))
                {
                    if (!r.forceRenderingOff)
                    {
                        r.forceRenderingOff = true;
                        dark.Add(r);
                    }
                }
                foreach (var l in g.GetComponentsInChildren<HDAdditionalLightData>(true))
                {
                    Dim(l);
                }
            }
            if (p.helmetLight != null && p.helmetLight.TryGetComponent<HDAdditionalLightData>(out var lamp))
            {
                Dim(lamp);
            }
        }

        private void Dim(HDAdditionalLightData l)
        {
            if (l.lightDimmer > 0f)
            {
                dim.Add((l, l.lightDimmer));
                l.lightDimmer = 0f;
            }
        }

        private readonly List<Renderer> dark = new List<Renderer>();
        private readonly List<(HDAdditionalLightData l, float full)> dim = new List<(HDAdditionalLightData, float)>();
        private int digested = -1;

        // ------------------------------------------------------------------ light, sound, embers, hit boxes

        private void Light(float dt)
        {
            bool full = state == Is.Full || state == Is.Gulp;
            float want = full ? turning >= 0 ? 1f + turned : 0.75f + 0.18f * Mathf.Sin(Time.time * 1.4f) : 0f;
            seen = Mathf.MoveTowards(seen, want, dt * 1.2f);
            block.SetColor(Emissive, Coal * Mathf.Max(0.004f, seen));
            wheelGlow.SetPropertyBlock(block);
            bool on = seen > 0.03f && !hidden;
            if (wheelLight.gameObject.activeSelf != on)
            {
                wheelLight.gameObject.SetActive(on);
            }
            if (on)
            {
                wheelLight.SetIntensity(seen * 95f, LightUnit.Lumen);
            }
            bool hunts = state == Is.Stalk || state == Is.Wind || state == Is.Reach || state == Is.Drag || state == Is.Recover || state == Is.Rise;
            eyes = Mathf.MoveTowards(eyes, hunts ? 1f : state == Is.Arch ? 0.10f : 0f, dt * 0.9f);
            block.SetColor(Emissive, Coal * Mathf.Max(0.002f, eyes));
            glints.SetPropertyBlock(block);
            wheel.interactable = state == Is.Full && victim != Id(Me) && Time.time - stateAt > 0.4f && (turning < 0 || turning == Id(Me));
        }

        private float eyes;

        private void Sound(float dt)
        {
            float v = PyHell.Loudness;
            bool here = viewing && !LocalInside;
            draft.transform.position = Mouth;
            breath.transform.position = head;
            drag.transform.position = Held + Vector3.up * 0.4f;
            wheelSound.transform.position = body.b[PySolRig.Wheel].position;
            // the air that goes in stops a moment before the hands come
            Level(draft, here && state == Is.Arch && arch > 0.6f ? v * 0.62f : 0f, dt * (state == Is.Wind ? 6f : 0.8f));
            Level(breath, here && (state == Is.Stalk || state == Is.Watch || state == Is.Full || state == Is.Recover) ? v * (state == Is.Stalk ? 0.85f : 0.4f) : 0f, dt);
            Level(drag, here && state == Is.Drag ? v * 0.9f : 0f, dt * 5f);
            Level(wheelSound, viewing && turning >= 0 && state == Is.Full ? v * (LocalInside ? 0.7f : 0.9f) : 0f, dt * 5f);
            creakIn -= dt;
            if (creakIn <= 0f && here && state != Is.Arch)
            {
                creakIn = Random.Range(2.2f, 6f);
                Play("so_creak" + Random.Range(1, 4), chest, 2f, 18f, 0.4f, Random.Range(0.8f, 1.1f));
            }
        }

        private static void Level(AudioSource s, float to, float step)
        {
            s.volume = Mathf.MoveTowards(s.volume, to, step);
            if (s.volume > 0.001f != s.isPlaying && s.clip != null)
            {
                if (s.isPlaying)
                {
                    s.Stop();
                }
                else
                {
                    s.Play();
                }
            }
        }

        /// <summary>The passage draws the air in, and sparks with it. No passage does that.</summary>
        private void Draw(float dt)
        {
            bool on = state == Is.Arch && arch > 0.9f && !hidden;
            if (!on && !drawing)
            {
                return;
            }
            drawing = false;
            var to = Mouth + FootTurn * new Vector3(0f, -0.2f, -0.1f);
            for (int i = 0; i < embers.Count; i++)
            {
                var (from, age, life) = emberWay[i];
                age += dt;
                if (age > life)
                {
                    if (!on)
                    {
                        embers[i].gameObject.SetActive(false);
                        continue;
                    }
                    from = to + FootTurn * new Vector3(Random.Range(-2.6f, 2.6f), Random.Range(-1.3f, 1.2f), Random.Range(1.6f, 5.2f));
                    life = Random.Range(2.6f, 5f);
                    age = emberWay[i].age > 90f ? Random.Range(0f, life) : 0f;
                    embers[i].rotation = Random.rotation;
                    embers[i].gameObject.SetActive(true);
                }
                emberWay[i] = (from, age, life);
                float u = age / life;
                var p = Vector3.Lerp(from, to, u * u * u * 0.7f + u * 0.3f);
                p += Vector3.up * (0.12f * Mathf.Sin(u * 9f + i)) + FootTurn * Vector3.right * (0.14f * Mathf.Sin(u * 7f + i * 2f) * (1f - u));
                embers[i].position = p;
                embers[i].localScale = Vector3.one * (0.022f * Mathf.Clamp01(u * 5f) * Mathf.Clamp01((1f - u) * 6f) * (0.7f + 0.3f * (i % 3)));
                drawing = true;
            }
        }

        private bool drawing;

        private void Boxes()
        {
            var a = pos + Vector3.up * 0.2f;
            if (posed && arch > 0.5f)
            {
                a = foot + FootTurn * new Vector3(0f, 0.2f, 0.15f);
            }
            hitBody.Set(a, new Vector3(a.x, Mathf.Max(head.y, a.y + 2.4f) + 0.2f, a.z), posed && arch > 0.5f ? 1.2f : 0.55f);
            bool arms = state == Is.Reach || state == Is.Drag;
            hitArms.gameObject.SetActive(arms);
            if (arms)
            {
                hitArms.Set(chest, (hand[0] + hand[1]) * 0.5f, 0.6f);
            }
        }

        /// <summary>It sees somebody (or somebody sees it): nothing solid between two points.</summary>
        private static bool Clear(Vector3 a, Vector3 b) => !Physics.Linecast(a, b, Walls, QueryTriggerInteraction.Ignore);

        private void Swatted(Vector3 where)
        {
            var p = Me;
            if (p == null || p.isPlayerDead || LocalHeld || (Chest(p) - where).sqrMagnitude > 1.5f * 1.5f)
            {
                return;
            }
            p.DamagePlayer(20, true, true, CauseOfDeath.Bludgeoning);
            p.externalForceAutoFade += Flat(p.transform.position - pos).normalized * 9f + Vector3.up * 5f;
            HUDManager.Instance.ShakeCamera(ScreenShakeType.Big);
        }

        public string DebugState() => $"{state} for {Time.time - stateAt:0.0} s at {pos.x:0.0},{pos.y:0.0},{pos.z:0.0} yaw {yaw:0} speed {speed:0.0} prey {prey} victim {victim} arch {arch:0.00}{(posed ? $" at {foot.x:0.0},{foot.y:0.0},{foot.z:0.0}/{footYaw:0}" : "")} legs {legs:0.00} duck {duck:0.00} roof {roof:0.0} jaw {jaw:0.00} belly {belly:0.00} head {head.y - pos.y:0.0} wheel {turning}/{turned:0.00} relic {relicLeft} hush {Hush:0.00} view {viewing} hidden {hidden} | {LocalDebug()}{(Net.IsHost ? HostDebug() : "")}";
    }

    /// <summary>What shovels, knives, shotguns and Mario hit: the body, and the arms while they are out.</summary>
    internal sealed class SolHitbox : MonoBehaviour, IHittable, Mario.IMarioTarget
    {
        public bool Arms;
        private CapsuleCollider box;

        private CapsuleCollider Capsule => box != null ? box : box = GetComponent<CapsuleCollider>();

        private void OnEnable() => Mario.MarioCombat.Others.Add(this);

        private void OnDisable() => Mario.MarioCombat.Others.Remove(this);

        public bool Standing => Capsule != null;

        public Bounds Body => Capsule.bounds;

        public string Name => "Solitude";

        public void Set(Vector3 a, Vector3 b, float radius)
        {
            transform.position = (a + b) * 0.5f;
            Capsule.radius = radius;
            Capsule.height = (b - a).magnitude + radius;
            transform.rotation = Arms && (b - a).sqrMagnitude > 0.01f ? Quaternion.LookRotation(b - a) : Quaternion.identity;
        }

        public void Struck(int force, Vector3 direction, PlayerControllerB who) => Hit(force, direction, who);

        public bool Hit(int force, Vector3 hitDirection, PlayerControllerB playerWhoHit = null, bool playHitSFX = false, int hitID = -1)
        {
            PySol.Instance?.Struck(force);
            return true;
        }
    }

    [HarmonyPatch]
    internal static class SolHarm
    {
        [HarmonyPostfix]
        [HarmonyPatch(typeof(StunGrenadeItem), nameof(StunGrenadeItem.StunExplosion))]
        private static void Stun(Vector3 explosionPosition)
        {
            if (Net.IsHost)
            {
                PySol.Instance?.HostBlast(explosionPosition, 11f);
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(Landmine), nameof(Landmine.SpawnExplosion))]
        private static void Blast(Vector3 explosionPosition, float damageRange)
        {
            if (Net.IsHost)
            {
                PySol.Instance?.HostBlast(explosionPosition, Mathf.Max(damageRange, 4f) + 1.5f);
            }
        }

        /// <summary>Whoever is in there is out of everybody else's reach, and out of the world's.</summary>
        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        [HarmonyPatch(typeof(PlayerControllerB), nameof(PlayerControllerB.DamagePlayer))]
        private static bool Damage(PlayerControllerB __instance) => !PySol.Shields(__instance);

        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        [HarmonyPatch(typeof(PlayerControllerB), nameof(PlayerControllerB.KillPlayer))]
        private static bool Kill(PlayerControllerB __instance) => !PySol.Shields(__instance);

        /// <summary>In its hands and in there one's own hands do not reach the doors and things it carries one past.</summary>
        [HarmonyPrefix]
        [HarmonyPatch(typeof(PlayerControllerB), "SetHoverTipAndCurrentInteractTrigger")]
        private static bool Hover(PlayerControllerB __instance)
        {
            if (!PySol.LocalHeld || __instance != GameNetworkManager.Instance.localPlayerController)
            {
                return true;
            }
            var was = __instance.hoveringOverTrigger;
            if (was != null)
            {
                was.StopInteraction();
                was.isBeingHeldByPlayer = false;
            }
            __instance.hoveringOverTrigger = __instance.previousHoveringOverTrigger = null;
            __instance.cursorIcon.enabled = false;
            __instance.cursorTip.text = "";
            return false;
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(PlayerControllerB), "BeginGrabObject")]
        private static bool Grab(PlayerControllerB __instance) => !PySol.LocalHeld || __instance != GameNetworkManager.Instance.localPlayerController;

        /// <summary>The game lights up whatever is around one inside: in there it is dark.</summary>
        [HarmonyPostfix]
        [HarmonyPatch(typeof(PlayerControllerB), "SetNightVisionEnabled")]
        private static void Dark(PlayerControllerB __instance)
        {
            if (PySol.LocalInside && __instance == GameNetworkManager.Instance.localPlayerController)
            {
                __instance.nightVision.enabled = false;
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(EnemyAI), nameof(EnemyAI.PlayerIsTargetable))]
        private static void Targetable(PlayerControllerB playerScript, ref bool __result) => __result &= !PySol.Has(playerScript);
    }
}

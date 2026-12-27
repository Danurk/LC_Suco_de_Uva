using System.Collections.Generic;
using System.Linq;
using BowserMod.Assets;
using DunGen;
using GameNetcodeStuff;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace BowserMod.Pyre
{
    /// <summary>
    /// The Multitude: what has eaten the penitents of the last three halls. Once the Cinder Heart is taken it comes out of the rock.
    /// Drawn by the day it does one of two things: it goes after the heart as a wall of living flesh that fills every room it goes through from side to
    /// side and up to the ceiling (PyMassHost.cs), or it shuts the rooms of the flesh, one after the other from the bottom up (PyMassDoors.cs). Whoever
    /// it touches is dead; only the passages that leave a room at its sides are safe. It ends when the heart has left the building.
    /// The host thinks and measures the rooms; every copy makes the flesh alone (PyFleshRig) and judges alone whether its own player was touched.
    /// </summary>
    internal sealed partial class PyMass : MonoBehaviour
    {
        internal enum Is : byte { Asleep, Wake, Hunt, Sink, Rest, Swell, Rise, Shut, Cool, Cold }

        internal const float WakeTime = 3.6f, SinkTime = 1.8f, SwellTime = 3f, RiseTime = 1.1f, CoolTime = 7f;

        public static PyMass Instance { get; private set; }

        private PyHell hell;
        private Dungeon dungeon;
        /// <summary>One kind of part, drawn all at once.</summary>
        private sealed class Lot
        {
            public Mesh mesh;
            public Skin[] skins;
            public readonly Matrix4x4[] all = new Matrix4x4[1000];
            public int count;
        }

        /// <summary>A material that can go cold.</summary>
        private sealed class Skin
        {
            public Material mat;
            public Color fire, colour;
            public readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
        }

        /// <summary>What the rig has put on a body, kept until it is made again.</summary>
        private sealed class Bag : PyFlesh.ITake
        {
            private PyFlesh.Part[] kind = new PyFlesh.Part[64];
            private Matrix4x4[] at = new Matrix4x4[64];
            public int count;

            public void Take(PyFlesh.Part part, Matrix4x4 m)
            {
                if (count == kind.Length)
                {
                    System.Array.Resize(ref kind, count * 2);
                    System.Array.Resize(ref at, count * 2);
                }
                kind[count] = part;
                at[count++] = m;
            }

            public void Pour(PyMass to, Matrix4x4 root)
            {
                for (int i = 0; i < count; i++)
                {
                    to.Add(root * at[i], (int)kind[i]);
                }
            }
        }

        private const float FrontZ = 0.7f, BackZ = -3.4f;

        private readonly Lot[] lots = new Lot[(int)PyFlesh.Part.Count];
        private readonly List<Skin> skins = new List<Skin>();
        private Skin flesh, gum;
        private PyFlesh body;
        private readonly Bag bag = new Bag();
        private int laid;
        private Transform at;
        private AudioSource walk, grind;
        private readonly HDAdditionalLightData[] glow = new HDAdditionalLightData[3];
        private GameObject scan;
        private readonly List<GameObject> kin = new List<GameObject>();
        private readonly List<UnityEngine.AI.OffMeshLink> leaps = new List<UnityEngine.AI.OffMeshLink>();

        // the same on every copy
        private Is state;
        private float stateAt, yaw, step0;
        private Vector3 pos, netAt, netGo;
        private int step;

        // the body of this copy
        private float walked, grown, heave, heat = 1f, measureIn, shakeIn, open;
        /// <summary>The room at its front and at its back: as it is filled now, and as it is (left and right from the host).</summary>
        private readonly PyFlesh.Slice front = new PyFlesh.Slice(), back = new PyFlesh.Slice();
        private readonly float[] want = { 1.6f, 1.6f, 1.6f, 1.6f };
        private Vector3 posWas;

        private static readonly int Emissive = Shader.PropertyToID("_EmissiveColor"), Base = Shader.PropertyToID("_BaseColor");

        /// <summary>Half as wide as it is now, and how far its middle lies beside the line it goes along.</summary>
        private float Half => (front.l + front.r) * 0.5f;
        private float Aside => (front.r - front.l) * 0.5f;

        private static int Walls => StartOfRound.Instance.collidersAndRoomMaskAndDefault;

        private static PlayerControllerB Me => GameNetworkManager.Instance != null ? GameNetworkManager.Instance.localPlayerController : null;

        private static PlayerControllerB[] All => StartOfRound.Instance.allPlayerScripts;

        private Quaternion Facing => Quaternion.Euler(0f, yaw, 0f);

        /// <summary>The middle of the wall as one sees it: between the walls of the passage, not on the line the path takes.</summary>
        private Vector3 Middle => pos + Facing * new Vector3(Aside, 0f, 0f);

        /// <summary>Metres from here to the nearest of it.</summary>
        private float Off(Vector3 p)
        {
            var q = Quaternion.Inverse(Facing) * (p - pos);
            float x = Mathf.Max(0f, Mathf.Max(q.x - front.r, -front.l - q.x)), z = Mathf.Max(0f, Mathf.Max(q.z - 1.2f, BackZ - q.z));
            return Mathf.Sqrt(x * x + z * z + q.y * q.y * 0.25f);
        }

        private float Since => Time.time - stateAt;

        /// <summary>It is out: nothing else hunts down here.</summary>
        public static bool Awake => Instance != null && Instance.state != Is.Asleep && Instance.state != Is.Cold;

        // ------------------------------------------------------------------ messages

        public static void RegisterMessages()
        {
            Net.On("PyMass", (sender, r) =>
            {
                r.ReadValueSafe(out byte s);
                r.ReadValueSafe(out Vector3 where);
                r.ReadValueSafe(out Vector3 go);
                r.ReadValueSafe(out float turned);
                r.ReadValueSafe(out byte k);
                r.ReadValueSafe(out float since);
                r.ReadValueSafe(out Vector4 wide);
                Instance?.Hear((Is)s, where, go, turned, k, since, wide);
            });
            Net.On("PyMassSurge", (sender, r) =>
            {
                r.ReadValueSafe(out Vector3 at);
                r.ReadValueSafe(out bool melt);
                HearSurge(at, melt);
            });
            Net.On("PyMassGate", (sender, r) =>
            {
                r.ReadValueSafe(out byte which);
                r.ReadValueSafe(out bool drop);
                PyMassGate.Hear(which, drop);
            });
            Net.On("PyMassGateAsk", (sender, r) =>
            {
                r.ReadValueSafe(out byte which);
                if (Net.IsHost)
                {
                    PyMassGate.HostAsk(which);
                }
            });
        }

        private void Tell()
        {
            tellIn = state == Is.Hunt || state == Is.Rise ? 0.12f : 0.5f;
            Net.ToAll("PyMass", w =>
            {
                w.WriteValueSafe((byte)state);
                w.WriteValueSafe(pos);
                w.WriteValueSafe(netGo);
                w.WriteValueSafe(yaw);
                w.WriteValueSafe((byte)step);
                w.WriteValueSafe(state == Is.Shut ? Time.time - step0 : Since);
                w.WriteValueSafe(new Vector4(want[0], want[1], want[2], want[3]));
            });
        }

        private void Hear(Is s, Vector3 where, Vector3 go, float turned, int k, float since, Vector4 wide)
        {
            if (Net.IsHost)
            {
                return;
            }
            for (int i = 0; i < 4; i++)
            {
                want[i] = wide[i];
            }
            bool jump = s == Is.Swell && state != Is.Swell || s == Is.Wake && state != Is.Wake || (where - pos).sqrMagnitude > 200f;
            netAt = where;
            netGo = go;
            yaw = turned;
            if (jump)
            {
                pos = posWas = where;
                measureIn = 0f;
            }
            Enter(s);
            stateAt = Mathf.Abs(Since - since) > 0.6f && s != Is.Shut ? Time.time - since : stateAt;
            if (s == Is.Shut)
            {
                step0 = k != step || step0 <= 0f || Mathf.Abs(Time.time - step0 - since) > 0.45f ? Time.time - since : step0;
                step = k;
            }
        }

        // ------------------------------------------------------------------ setup

        public static void Create(PyHell hell, Transform kit, Dungeon d)
        {
            if (kit != null && Instance == null)
            {
                hell.gameObject.AddComponent<PyMass>().Setup(hell, kit, d);
            }
        }

        private void Setup(PyHell owner, Transform kit, Dungeon d)
        {
            Instance = this;
            hell = owner;
            dungeon = d;
            var made = kit.Find("Flesh");
            for (int i = 0; i < lots.Length; i++)
            {
                var one = made.Find(((PyFlesh.Part)i).ToString());
                lots[i] = new Lot { mesh = one.GetComponent<MeshFilter>().sharedMesh, skins = one.GetComponent<MeshRenderer>().sharedMaterials.Select(SkinOf).ToArray() };
            }
            flesh = lots[(int)PyFlesh.Part.Lid].skins[0];
            gum = SkinOf(made.Find("Gum").GetComponent<MeshRenderer>().sharedMaterial);
            body = new PyFlesh(168, 38, 12, 14, 9);
            at = new GameObject("Py.Multitude").transform;
            at.SetParent(transform, false);
            walk = Loop("mt_walk", 5f, 60f);
            grind = Loop("mt_grind", 4f, 42f);
            World.Voices.Put(walk.gameObject, "The Multitude", () => Awake, 5f, 60f);
            for (int i = 0; i < glow.Length; i++)
            {
                var l = Instantiate(kit.Find("CR_Cinder/CoreLight").gameObject, at);
                l.name = "Py.MassLight";
                glow[i] = l.GetComponent<HDAdditionalLightData>();
                glow[i].SetColor(new Color(1f, 0.55f, 0.36f));
                glow[i].SetIntensity(1100f, LightUnit.Lumen);
                glow[i].SetRange(14f);
            }
            scan = World.ScanNode.Create(at, new Vector3(0f, 2.4f, 1.4f), "The Multitude", "It goes where the heart goes.", World.ScanNode.Danger, 1, 50).gameObject;
            scan.GetComponent<ScanNodeProperties>().creatureScanID = World.Bestiary.Multitude.FileId;
            World.RadarDot.Add(at);
            at.gameObject.SetActive(false);
            foreach (var t in d.GetComponentsInChildren<Transform>(true))
            {
                if (t.name == "CR_Kin")
                {
                    kin.Add(t.gameObject);
                }
                else if (t.name == "CR_WayGate")
                {
                    PyMassGate.Create(hell, t);
                }
                else if (t.name == "CR_Leap" && t.TryGetComponent(out UnityEngine.AI.OffMeshLink leap))
                {
                    leaps.Add(leap);
                }
            }
            DoorsSetup();
            Plugin.Log.LogInfo($"Multitude: {kin.Count} walls of figures, {PyMassGate.Count} gate, {steps.Count} steps to shut ({doors.Count} doors).");
        }

        private Skin SkinOf(Material m)
        {
            var s = skins.FirstOrDefault(k => k.mat == m);
            if (s == null)
            {
                skins.Add(s = new Skin { mat = m, fire = m.GetColor(Emissive), colour = m.GetColor(Base) });
            }
            return s;
        }

        private AudioSource Loop(string clip, float min, float max)
        {
            var g = new GameObject("Py." + clip);
            g.transform.SetParent(at, false);
            g.transform.localPosition = new Vector3(0f, 1.5f, 0f);
            var s = ModAudio.AddSource(g, min, max);
            s.clip = hell.Clip(clip);
            s.loop = true;
            s.volume = 0f;
            return s;
        }

        private void OnDestroy()
        {
            PyMassGate.Clear();
            body?.Settle();
            Destroy(body?.Body);
            Destroy(body?.Ropes);
            foreach (var d in doors)
            {
                d.flesh?.Settle();
                Destroy(d.flesh?.Body);
            }
            if (Instance == this)
            {
                Instance = null;
            }
        }

        // ------------------------------------------------------------------ states

        private void Enter(Is s)
        {
            if (state == s)
            {
                return;
            }
            var was = state;
            state = s;
            stateAt = Time.time;
            bool body = s == Is.Wake || s == Is.Hunt || s == Is.Sink || s == Is.Swell || s == Is.Rise || s == Is.Cool && was != Is.Shut && was != Is.Rest;
            if (at.gameObject.activeSelf != body)
            {
                at.gameObject.SetActive(body);
            }
            scan.SetActive(s == Is.Hunt);
            switch (s)
            {
                case Is.Wake:
                    grown = 0f;
                    measureIn = 0f;
                    hell.PlayAt("mt_wake", pos + Vector3.up * 2f, 14f, 130f, 1f);
                    Shake(60f, ScreenShakeType.Long);
                    break;
                case Is.Shut:
                    hell.PlayAt("mt_wake", hell.HeartAt, 14f, 130f, 1f);
                    Shake(60f, ScreenShakeType.Long);
                    heardStep = -1;
                    heardRoar = Time.time;
                    // a door of wood or iron in the frame: nothing can bite there
                    var locks = FindObjectsOfType<DoorLock>();
                    foreach (var d in doors)
                    {
                        d.bites &= !locks.Any(k => (k.transform.position - d.at).sqrMagnitude < 3.2f * 3.2f);
                    }
                    break;
                case Is.Swell:
                    grown = 0f;
                    measureIn = 0f;
                    hell.PlayAt("mt_swell", pos + Vector3.up * 2f, 7f, 60f, 1f);
                    Shake(20f, ScreenShakeType.Small);
                    break;
                case Is.Rise:
                    hell.PlayAt("mt_burst", pos + Vector3.up * 2f, 8f, 75f, 1f);
                    Shake(24f, ScreenShakeType.Big);
                    break;
                case Is.Sink:
                    hell.PlayAt("mt_sink", Middle + Vector3.up * 1.5f, 6f, 50f, 0.9f);
                    break;
                case Is.Cool:
                    hell.PlayAt("mt_cool", was == Is.Shut || was == Is.Rest ? hell.HeartAt : Middle + Vector3.up * 1.5f, 8f, 90f, 1f);
                    break;
            }
            if (s != Is.Asleep)
            {
                Plugin.Log.LogInfo($"Multitude: {was} -> {s} at {pos}.");
            }
        }

        private void Shake(float range, ScreenShakeType how)
        {
            var p = Me;
            if (p != null && !p.isPlayerDead && PyHell.ViewInside && (p.transform.position - (state == Is.Shut ? hell.HeartAt : pos)).sqrMagnitude < range * range)
            {
                HUDManager.Instance.ShakeCamera(how);
            }
        }

        // ------------------------------------------------------------------ every frame

        private void LateUpdate()
        {
            var sor = StartOfRound.Instance;
            if (sor == null || Me == null || hell == null)
            {
                return;
            }
            float dt = Mathf.Min(Time.deltaTime, 0.1f);
            // (what was begun a frame ago)
            body.Settle();
            if (Net.IsHost)
            {
                Think(sor, dt);
            }
            PyMassGate.Tick(dt);
            if (state == Is.Shut && HeartAway)
            {
                // the doors stand still until it is back
                step0 += Time.deltaTime;
            }
            Music(sor, dt);
            if (state == Is.Asleep || state == Is.Cold)
            {
                return;
            }
            heat = Mathf.MoveTowards(heat, state == Is.Cool ? 0f : 1f, dt / (state == Is.Cool ? CoolTime * 0.7f : 1.5f));
            foreach (var l in lots)
            {
                l.count = 0;
            }
            if (at.gameObject.activeSelf)
            {
                Move(dt);
                Measure(dt);
                Judge();
                Near(dt);
                Gather(dt);
            }
            DoorsFrame(dt);
            Draw();
        }

        private void Move(float dt)
        {
            if (!Net.IsHost)
            {
                netAt += netGo * dt;
                pos = (netAt - pos).sqrMagnitude > 60f ? netAt : Vector3.Lerp(pos, netAt, 1f - Mathf.Exp(-dt * 8f));
            }
            var gone = pos - posWas;
            posWas = pos;
            walked += Mathf.Min(gone.magnitude, 1f);
            // (the light and the sounds go with what one sees)
            at.SetPositionAndRotation(Middle, Facing);
            float to = state == Is.Wake ? Mathf.SmoothStep(0f, 1f, (Since - 0.8f) / (WakeTime - 0.8f)) : state == Is.Swell ? 0.16f * Mathf.Clamp01(Since / SwellTime) : state == Is.Rise ? Mathf.Lerp(0.16f, 1f, Mathf.SmoothStep(0f, 1f, Since / RiseTime)) : state == Is.Sink ? 1f - Mathf.SmoothStep(0f, 1f, Since / SinkTime) : state == Is.Cool ? 1f - Mathf.SmoothStep(0f, 1f, (Since - 3f) / (CoolTime - 3f)) : 1f;
            grown = state == Is.Hunt || state == Is.Wake || state == Is.Swell || state == Is.Rise ? Mathf.Max(grown, to) : Mathf.Min(grown, to);
            heave = Mathf.MoveTowards(heave, state == Is.Cool ? 0f : state == Is.Hunt ? 1f : 0.7f, dt / 1.5f);
            float loud = PyHell.Loudness * heat * Mathf.Clamp01(grown * 1.2f);
            Halcyon.HcDeep.Fade(walk, state == Is.Hunt || state == Is.Rise ? loud : loud * 0.4f, 1.6f);
            Halcyon.HcDeep.Fade(grind, state == Is.Hunt ? loud * 0.7f * Mathf.Clamp01(gone.magnitude / Mathf.Max(dt, 0.001f) / 3f) : 0f, 1.6f);
            float half = Half, up = Mathf.Clamp(front.Hi(Aside) * 0.32f, 1.6f, 3.4f);
            for (int i = 0; i < glow.Length; i++)
            {
                // one in the middle, and one to each side where it is wide
                glow[i].transform.localPosition = new Vector3((i - 1) * half * 0.62f, up, 3.4f);
                glow[i].lightDimmer = heat * grown * (i == 1 ? 1f : Mathf.Clamp01((half - 3.5f) / 2.5f)) * (0.88f + 0.12f * Mathf.Sin(Time.time * 1.3f + i));
            }
        }

        /// <summary>What room there is. How far to both sides is the host's business (Span), floor and ceiling are the same for everybody.</summary>
        private void Measure(float dt)
        {
            bool first = grown < 0.02f;
            if ((measureIn -= dt) <= 0f)
            {
                measureIn = 0.15f;
                if (Net.IsHost)
                {
                    Span(pos + Facing * new Vector3(0f, 0f, 0.4f), Facing, out want[0], out want[1]);
                    Span(pos + Facing * new Vector3(0f, 0f, BackZ + 0.5f), Facing, out want[2], out want[3]);
                }
                Heights(front, 0.4f, first ? 1f : 0.55f);
                Heights(back, BackZ + 0.5f, first ? 1f : 0.55f);
            }
            // it gives way to a wall at once, and pours out where there is room
            front.l = Flow(front.l, want[0], dt, first);
            front.r = Flow(front.r, want[1], dt, first);
            back.l = Flow(back.l, want[2], dt, first);
            back.r = Flow(back.r, want[3], dt, first);
        }

        private static float Flow(float now, float to, float dt, bool atOnce) => atOnce ? to : Mathf.MoveTowards(now, to, dt * (to < now ? 26f : 9f));

        private void Heights(PyFlesh.Slice s, float z, float much)
        {
            var q = Facing;
            float lo = 0f, hi = 4f;
            // from the middle to both sides: where there is rock the last one counts
            for (int n = 0; n < PyFlesh.Slice.K; n++)
            {
                int mid = PyFlesh.Slice.K / 2, i = n <= mid ? mid + n : mid - (n - mid);
                if (n == mid + 1)
                {
                    lo = s.lo[mid];
                    hi = s.hi[mid];
                }
                var p = pos + q * new Vector3(Mathf.Lerp(-s.l, s.r, i / (PyFlesh.Slice.K - 1f)), 0f, z) + Vector3.up * 1.6f;
                if (Physics.Raycast(p, Vector3.up, out var h, 24f, Walls, QueryTriggerInteraction.Ignore))
                {
                    hi = Mathf.Max(1.6f + h.distance, 2.4f);
                }
                if (Physics.Raycast(p, Vector3.down, out h, 12f, Walls, QueryTriggerInteraction.Ignore))
                {
                    lo = 1.6f - h.distance;
                }
                s.hi[i] = Mathf.Lerp(s.hi[i], hi, much);
                s.lo[i] = Mathf.Lerp(s.lo[i], lo, much);
            }
        }

        private static float Free(Vector3 from, Vector3 to, float most) => Physics.Raycast(from, to, out var h, most, Walls, QueryTriggerInteraction.Ignore) ? h.distance : most;

        /// <summary>Is this point in it? In its own coordinates, so that it is what one sees.</summary>
        private bool Holds(Vector3 p, float more = 0f)
        {
            var q = Quaternion.Inverse(Facing) * (p - pos);
            float t = Mathf.InverseLerp(BackZ, 0f, q.z), l = Mathf.Lerp(back.l, front.l, t), r = Mathf.Lerp(back.r, front.r, t);
            if (q.x < -l - 0.3f || q.x > r + 0.3f || q.z > FrontZ + 1.6f + more || q.z < BackZ + 0.3f - more || q.y < front.Lo(q.x) - 1.5f || q.y > front.Hi(q.x))
            {
                return false;
            }
            // (nobody near: then it has not been made, and it is as good as flat)
            float face = Time.frameCount - laid < 8 ? body.Front(q.x, Mathf.Max(q.y, front.Lo(q.x) + 1f)) : FrontZ;
            if (q.z > face + 0.12f + more)
            {
                return false;
            }
            // while it closes it is only as far as it has come from the rim
            float x = Mathf.Abs((q.x - (r - l) * 0.5f) / Mathf.Max((l + r) * 0.5f, 0.5f)), low = front.Lo(q.x), tall = Mathf.Max(front.Hi(q.x) - low, 1f), y = Mathf.Abs((q.y - low) / tall * 2f - 1f);
            return Mathf.Max(x, y) > 1f - grown - 0.02f;
        }

        private bool Kills => state == Is.Hunt || state == Is.Rise && grown > 0.35f || state == Is.Wake && grown > 0.6f;

        private void Judge()
        {
            var p = Me;
            if (!Kills || !Alive(p))
            {
                return;
            }
            var chest = p.transform.position + Vector3.up * 0.9f;
            if (Holds(chest))
            {
                Take(p, "it went over");
                return;
            }
            var m = Matrix4x4.TRS(pos, Facing, Vector3.one);
            for (int i = 0; i < body.HeadCount && state == Is.Hunt; i++)
            {
                var d = m.MultiplyPoint3x4(body.Heads[i]) - chest;
                // (somebody upright is taller than wide)
                if (d.x * d.x + d.z * d.z < 0.55f * 0.55f && Mathf.Abs(d.y) < 1.15f)
                {
                    Take(p, "one of its small mouths caught");
                    return;
                }
            }
        }

        private static bool Alive(PlayerControllerB p) => p != null && p.isPlayerControlled && !p.isPlayerDead && p.isInsideFactory;

        private float takeWait;

        /// <summary>There is nothing left to find: it goes on, and one more walks in it.</summary>
        private void Take(PlayerControllerB p, string how)
        {
            if (Time.time < takeWait)
            {
                return;
            }
            takeWait = Time.time + 1f;
            Plugin.Log.LogInfo($"Multitude: took the player ({how}) at {p.transform.position}.");
            hell.PlayAt("mt_take", p.transform.position + Vector3.up, 3f, 32f, 1f);
            p.KillPlayer(Vector3.zero, false, CauseOfDeath.Crushing);
        }

        private int roars;
        private float roarAt = -99f;

        private void Near(float dt)
        {
            // it roars every eleven seconds, on every copy at the same moment (counted from when it began to hunt)
            int k = state == Is.Hunt ? Mathf.FloorToInt((Since + 8f) / 11f) : 0;
            if (k > roars)
            {
                roarAt = Time.time;
                hell.PlayAt("mt_roar", Middle + Vector3.up * 2f, 9f, 95f, 1f);
            }
            roars = k;
            var p = Me;
            if (!Alive(p) || state != Is.Hunt && state != Is.Rise)
            {
                return;
            }
            float d = Off(p.transform.position);
            if (d < 15f && (shakeIn -= dt) <= 0f)
            {
                // its weight, slow and small
                shakeIn = Mathf.Lerp(1.1f, 2.6f, d / 15f);
                HUDManager.Instance.ShakeCamera(ScreenShakeType.Small);
                StartOfRound.Instance.fearLevel = Mathf.Max(StartOfRound.Instance.fearLevel, 0.45f);
            }
        }

        // ------------------------------------------------------------------ the flesh

        private GrabbableObject prey;

        /// <summary>What all its eyes look at: the heart, or whoever has it.</summary>
        private Vector3 Prey()
        {
            if (prey == null)
            {
                prey = FindObjectsOfType<PyCinder>().OrderByDescending(c => c.isHeld).FirstOrDefault(c => hell.Inside(c.transform.position));
            }
            return prey == null ? pos + Facing * new Vector3(0f, 1.5f, 12f) : prey.isHeld && prey.playerHeldBy != null ? prey.playerHeldBy.gameplayCamera.transform.position : prey.transform.position;
        }

        private void Gather(float dt)
        {
            if (!PyHell.ViewInside || !hell.CameraNear(pos, 85f))
            {
                return;
            }
            var root = Matrix4x4.TRS(pos, Facing, Vector3.one);
            Show(body, root);
            bag.Pour(this, root);
            // far away nobody sees every single frame of it
            int every = hell.CameraNear(pos, 24f) ? 1 : hell.CameraNear(pos, 45f) ? 2 : 3;
            if (Time.frameCount - laid >= every || state == Is.Rise)
            {
                laid = Time.frameCount;
                var to = Prey();
                float near = (to - pos).magnitude;
                // it opens wider the nearer it is, and breathes
                float wide = state != Is.Hunt ? 0.35f : Time.time - roarAt < 3.4f ? 1f : Mathf.Lerp(1f, 0.5f, (near - 5f) / 16f) + 0.13f * Mathf.Sin(Time.time * 1.15f);
                open = Mathf.MoveTowards(open, Mathf.Clamp01(wide), dt * every * 0.7f);
                bag.count = 0;
                body.Begin(front, back, FrontZ, BackZ, Mathf.Max(grown, 0.02f), Time.time, walked, heave, open, root.inverse.MultiplyPoint3x4(to), false, bag);
            }
        }

        private void Show(PyFlesh one, Matrix4x4 root)
        {
            Graphics.DrawMesh(one.Body, root, flesh.mat, 0, null, 0, flesh.block, ShadowCastingMode.On, true, null, LightProbeUsage.Off);
            Graphics.DrawMesh(one.Body, root, gum.mat, 0, null, 1, gum.block, ShadowCastingMode.Off, true, null, LightProbeUsage.Off);
            if (one.Ropes != null && one.HeadCount > 0)
            {
                Graphics.DrawMesh(one.Ropes, root, flesh.mat, 0, null, 0, flesh.block, ShadowCastingMode.On, true, null, LightProbeUsage.Off);
            }
        }

        private void Add(Matrix4x4 m, int kind)
        {
            var l = lots[kind];
            if (l.count < l.all.Length)
            {
                l.all[l.count++] = m;
            }
        }

        private void Draw()
        {
            foreach (var s in skins)
            {
                // cold it is grey, like the clay it came from
                var c = s.colour;
                float grey = (c.r + c.g + c.b) / 3f * 0.32f;
                s.block.SetColor(Base, Color.Lerp(new Color(grey, grey * 0.95f, grey * 0.9f, c.a), c, heat));
                s.block.SetColor(Emissive, s.fire * (heat * (0.88f + 0.12f * Mathf.Sin(Time.time * 0.9f))));
            }
            foreach (var l in lots)
            {
                for (int k = 0; k < l.skins.Length && l.count > 0; k++)
                {
                    Graphics.DrawMeshInstanced(l.mesh, k, l.skins[k].mat, l.all, l.count, l.skins[k].block, ShadowCastingMode.On, true, 0, null, LightProbeUsage.Off);
                }
            }
        }
    }
}

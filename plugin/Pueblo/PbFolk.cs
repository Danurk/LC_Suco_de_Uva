using System.Collections.Generic;
using System.Linq;
using BowserMod.Assets;
using BowserMod.Halcyon;
using BowserMod.World;
using GameNetcodeStuff;
using HarmonyLib;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering.HighDefinition;

namespace BowserMod.Pueblo
{
    /// <summary>
    /// The people of 104 Pueblo. They carry water, dig, push a cart, stand around the fire, walk the roads in pairs or wait behind the doors: what it is
    /// today, who is there and how they take it when they see you is drawn anew every day (<see cref="FolkDay"/>). When it comes to it, all of them come
    /// after you: at a walk first, then they hurry, two at a time as a rule, with what they had in their hands or with the hands alone. When the church
    /// bell calls they drop everything and go.
    /// One object for the whole village, so that it stays light: the host thinks for each of them a few times a second (once a second when nobody is
    /// outside) and sends one small message for the group; every client only moves the bodies. Whether a blow lands is decided on the machine of
    /// whoever stands there, by what that player sees.
    /// </summary>
    internal sealed partial class PbFolk : MonoBehaviour
    {
        internal enum Act : byte { Gone, Stand, Go, Carry, Cart, Fill, Pour, Dig, Rest, Find, Threat, Swing, Swing2, Catch, Neck, Throw, Off, Hurt, Hurt2, Blow, Lie, Rise, Die, DieDown, Climb }

        /// <summary>Dead, as every copy sees it (the act travels, the mode is the host's).</summary>
        internal bool IsDown(byte id) => id < men.Count && (men[id].Act == Act.Die || men[id].Act == Act.DieDown);

        private enum Mode : byte { Chore, Listen, Stare, Fetch, Hunt, Search, Home, Bell, Church, Dead }

        private const int Walls = 1 << 8;
        private const float Size = 1.3f, Stroll = 1.15f, Haste = 1.7f, Dash = 5.4f, SeeFar = 130f, ShadowFar = 45f;

        private static readonly Dictionary<Act, string> Once = new Dictionary<Act, string>
        {
            [Act.Fill] = "bucket", [Act.Pour] = "pour", [Act.Rest] = "dig_rest", [Act.Find] = "find", [Act.Threat] = "threat", [Act.Catch] = "catch",
            [Act.Throw] = "neck_throw", [Act.Off] = "neck_off", [Act.Hurt] = "hit_a", [Act.Hurt2] = "hit_b", [Act.Blow] = "blow_a", [Act.Rise] = "wake_a",
            [Act.Die] = "die", [Act.DieDown] = "die_down", [Act.Climb] = "climb",
        };

        /// <summary>Seconds after which a move may be left; the rest of it is only standing straight again.</summary>
        private static readonly Dictionary<string, float> Cut = new Dictionary<string, float>
        {
            ["axe"] = 2f, ["hoe_a"] = 1.9f, ["hoe_b"] = 2.6f, ["find"] = 2.7f, ["hit_a"] = 1.15f, ["hit_b"] = 1.15f, ["neck_throw"] = 2.6f, ["catch"] = 1.9f,
        };

        /// <summary>From when to when a blow counts, how far it reaches, and what it costs.</summary>
        private static readonly Dictionary<string, (float from, float to, float reach, int hurt)> Blows = new Dictionary<string, (float, float, float, int)>
        {
            ["axe/sickle"] = (0.52f, 0.76f, 2.25f, 20), ["axe/hatchet"] = (0.52f, 0.76f, 2.15f, 25), ["axe/torch"] = (0.52f, 0.76f, 2.25f, 15), ["hoe_a"] = (0.84f, 1.10f, 3.1f, 30), ["hoe_b"] = (1.02f, 1.28f, 2.9f, 30),
        };

        /// <summary>Something they hold: in the hand, dropped, or not seen yet.</summary>
        private sealed class Gear
        {
            public string Kind;
            public Transform T;
            public Renderer Look;
            public GameObject Flame;
            public Light Light;
            public Vector3 Long;
            public Vector3? Falling;

            /// <summary>It lies somewhere or is in the hand (not still in a cupboard).</summary>
            public bool Out;
        }

        private sealed class Man
        {
            public int Id;
            public FolkDay.Person Who;
            public GameObject Go;
            public Transform Body, Palm, Neck, Head, Dot;
            public Animation An;
            public SkinnedMeshRenderer Skin;
            public AudioSource Mouth;
            public CapsuleCollider Box;

            /// <summary>What they have by day and in the evening; the same one twice, or null for bare hands.</summary>
            public readonly Gear[] Gears = new Gear[2];

            // known to everybody
            public Vector3 At;
            public float Yaw;
            public Act Act = Act.Gone;
            public byte Count;

            /// <summary>0 = nothing in the hand, 1 = the day's tool, 2 = the evening's.</summary>
            public byte Hand;

            /// <summary>Whom they look at; -1 = nobody, -2 = nobody and without a sound.</summary>
            public sbyte Victim = -1, Face = -1;

            // what is seen here
            /// <summary>Goes after whoever they look at, not only stares.</summary>
            public bool Hunts;
            public bool Known, Met, Struck, Seen = true, Shadow = true, Thud, Swish, Still;
            public Act Shown = Act.Gone;
            public byte ShownCount, ShownHand;
            public string Clip = "";
            public float ActTime, Speed, Lift, LiftTo, LiftWait, Talk, FromYaw, Since;
            public Vector3 From, Was;
            public int Round;

            // the host's
            public NavMeshAgent Agent;
            public Mode Mode;
            public int Leg, Hp, Target = -1, Part = -1, WakeFor = -1, Stage, Mate = -1;

            /// <summary>Which of the two tools lies somewhere (as in Hand), 0 = none.</summary>
            public byte Down;
            public float Think, ModeTime, HostTime, Notice, Wait, NextBlow, NextFlinch, NextThreat, Calm, WakeAt, HearWait, BellWait, Late, Knocked, TurnAt, NoGround;
            public bool Engaged, There, Changed;
            public Vector3 Start, Went, Goal, DownAt, Heard, Spot, HopFrom, HopTo;
            public float HopShare;

            /// <summary>No second hit by the same car until then.</summary>
            public float Rammed;

            /// <summary>On an ordinary walk they stand before a fence (they came in here after somebody): over it.</summary>
            public bool Fenced;
            public float StartYaw, DownYaw, SpotYaw, Glance, StareFor;

            public Gear Held => Hand == 0 ? null : Gears[Hand - 1];
            public string Job => Held != null ? Held.Kind : "";
            public bool Tooled => Job != "" && Job != "bucket" && Job != "cart";
        }

        public static PbFolk Instance { get; private set; }

        /// <summary>Tests: they notice nobody.</summary>
        public static bool Blind;

        /// <summary>Tests: the kind of the next day, -1 = as it falls; the part of the day, -1 = by the clock.</summary>
        public static int ForceKind = -1, ForcePart = -1;

        private readonly List<Man> men = new List<Man>();
        private readonly Vector3[] seenAt = new Vector3[64];
        private readonly float[] seenTime = new float[64];
        private readonly List<PlayerControllerB> about = new List<PlayerControllerB>();
        private readonly List<(Transform car, Vector3 was, float speed)> cars = new List<(Transform, Vector3, float)>();
        private readonly Transform[][][] places = new Transform[9][][];
        private readonly List<Gear> torches = new List<Gear>();
        private FolkDay day;
        private PbMoon moon;
        private Transform prefab, nave, fire;
        private float sendLeft, aboutLeft, carsLeft, bellTime, nextFind, gap = 0.1f, lastPacket, inUntil, nextOut, lastOut = -99f, lightLeft;
        private byte phase, tolls, outs, tollsShown, outsShown; // phase: 0 = nothing, 1 = the bell calls, 2 = they are in there
        private bool heardFirst, called;
        private int part = -1, sight;
        private Man holder;
        private float held, fight, choke;
        private bool confirmed;
        private Vector3 heldAt;

        public string State => day == null ? "folk: nobody" : $"folk {day}\nfolk part {part} phase {phase} tolls {tolls} out {outs} about {about.Count}\n" + string.Join("\n", men.Select(m =>
            $"folk {m.Id} {(Net.IsHost ? m.Mode.ToString() : "-")} {(m.Part >= 0 ? m.Who.Plan[m.Part].ToString() : "?")} {m.Act}{(m.Job != "" ? "+" + m.Job : "")} hp {m.Hp} at {m.At:0.0} v {m.Speed:0.0} tgt {m.Target}{(m.Hunts ? " HUNTS" : "")} face {m.Face} vic {m.Victim} notice {m.Notice:0.00} clip {m.Clip}{(m.Seen ? "" : " unseen")} {m.Who.Temper} {m.Who.Style}"));

        private static PlayerControllerB[] All => StartOfRound.Instance.allPlayerScripts;

        // ------------------------------------------------------------------ messages

        public static void RegisterMessages()
        {
            Net.On("PbFolk", (sender, r) => Instance?.Receive(r));
            Net.On("PbFolkHit", (sender, r) =>
            {
                r.ReadValueSafe(out byte id);
                r.ReadValueSafe(out byte force);
                r.ReadValueSafe(out sbyte who);
                if (Net.IsHost)
                {
                    Instance?.HostHit(id, force, who);
                }
            });
            Net.On("PbFolkGrab", (sender, r) =>
            {
                r.ReadValueSafe(out byte id);
                r.ReadValueSafe(out sbyte who);
                if (Net.IsHost && Net.Owns(sender, who))
                {
                    Instance?.HostGrab(id, who);
                }
            });
            Net.On("PbFolkFree", (sender, r) =>
            {
                r.ReadValueSafe(out byte id);
                r.ReadValueSafe(out sbyte who);
                r.ReadValueSafe(out bool fought);
                if (Net.IsHost && Net.Owns(sender, who))
                {
                    Instance?.HostFree(id, who, fought);
                }
            });
        }

        /// <summary>One of them comes after this player, or after somebody else right here. Every copy knows it.</summary>
        public bool Chasing(int who, Vector3 ear)
        {
            if (!enabled)
            {
                return false;
            }
            foreach (var m in men)
            {
                if (Net.IsHost)
                {
                    m.Hunts = m.Mode == Mode.Hunt;
                }
                if (m.Hunts && (m.Face == who || (m.At - ear).sqrMagnitude < 28f * 28f))
                {
                    return true;
                }
            }
            return false;
        }

        private void Send()
        {
            foreach (var m in men)
            {
                m.Hunts = m.Mode == Mode.Hunt;
            }
            Net.ToAll("PbFolk", w =>
            {
                w.WriteValueSafe(day.Seed);
                w.WriteValueSafe((byte)day.Kind);
                w.WriteValueSafe((byte)day.Most);
                w.WriteValueSafe(tolls);
                w.WriteValueSafe(outs);
                foreach (var m in men)
                {
                    w.WriteValueSafe((short)Mathf.RoundToInt(m.At.x * 50f));
                    w.WriteValueSafe((short)Mathf.RoundToInt(m.At.y * 50f));
                    w.WriteValueSafe((short)Mathf.RoundToInt(m.At.z * 50f));
                    w.WriteValueSafe((byte)Mathf.RoundToInt(Mathf.Repeat(m.Yaw, 360f) / 360f * 255f));
                    w.WriteValueSafe((byte)((byte)m.Act | (m.Hand << 5) | (m.Hunts ? 128 : 0)));
                    w.WriteValueSafe(m.Count);
                    w.WriteValueSafe(m.Victim);
                    w.WriteValueSafe(m.Face);
                }
            }, NetworkDelivery.UnreliableSequenced, Net.LocalId);
        }

        private void Receive(FastBufferReader r)
        {
            if (Net.IsHost)
            {
                return;
            }
            r.ReadValueSafe(out int seed);
            r.ReadValueSafe(out byte kind);
            r.ReadValueSafe(out byte most);
            r.ReadValueSafe(out tolls);
            r.ReadValueSafe(out outs);
            if (day == null)
            {
                // the host says which day it is; who is there and with what follows from that on every machine
                Build(new FolkDay(seed, (FolkKind)kind, most, places.Select(p => p.Length).ToArray()));
            }
            if (!heardFirst)
            {
                heardFirst = true;
                tollsShown = tolls;
                outsShown = outs;
            }
            float now = Time.time;
            gap = Mathf.Clamp(Mathf.Lerp(gap, now - lastPacket, 0.25f), 0.05f, 0.3f);
            lastPacket = now;
            foreach (var m in men)
            {
                r.ReadValueSafe(out short x);
                r.ReadValueSafe(out short y);
                r.ReadValueSafe(out short z);
                r.ReadValueSafe(out byte yaw);
                r.ReadValueSafe(out byte act);
                r.ReadValueSafe(out byte count);
                r.ReadValueSafe(out sbyte victim);
                r.ReadValueSafe(out sbyte face);
                var to = new Vector3(x, y, z) / 50f;
                bool jump = !m.Known || (to - m.At).sqrMagnitude > 64f;
                m.From = jump ? to : m.Go.transform.position;
                m.FromYaw = jump ? yaw / 255f * 360f : m.Go.transform.eulerAngles.y;
                m.Since = 0f;
                m.At = to;
                m.Yaw = yaw / 255f * 360f;
                m.Act = (Act)(act & 31);
                m.Hand = (byte)((act >> 5) & 3);
                m.Hunts = act >= 128;
                m.Count = count;
                m.Victim = victim;
                m.Face = face;
                if (jump)
                {
                    m.Go.transform.SetPositionAndRotation(to, Quaternion.Euler(0f, m.Yaw, 0f));
                    m.Was = to;
                }
                m.Known = true;
            }
        }

        // ------------------------------------------------------------------ setup

        private const string DaysKey = "BowserMod.PuebloDays";

        public static void Create(PbMoon moon)
        {
            int most = Mathf.Clamp(ModConfig.PuebloGanados.Value, 0, 8);
            var prefab = moon.At("PB_Folk");
            var jobs = moon.At("PB_Jobs");
            if (most == 0 || prefab == moon.transform || jobs == moon.transform)
            {
                return;
            }
            var go = new GameObject("BowserMod.Folk");
            go.transform.SetParent(moon.transform, false);
            var f = go.AddComponent<PbFolk>();
            Instance = f;
            f.moon = moon;
            f.prefab = prefab;
            f.nave = moon.At("PB_Nave");
            f.fire = moon.At("PB_Bonfire");
            for (int d = 0; d < f.places.Length; d++)
            {
                var of = new List<Transform[]>();
                string kind = ((Deed)d).ToString().ToLowerInvariant();
                for (int k = 0; jobs.Find(kind + k) is Transform j && j != null; k++)
                {
                    of.Add(j.Cast<Transform>().ToArray());
                }
                f.places[d] = of.Count > 0 ? of.ToArray() : new[] { new[] { d == (int)Deed.Church ? f.nave : f.fire } };
            }
            if (Net.IsHost)
            {
                var level = StartOfRound.Instance.currentLevel;
                int seed = StartOfRound.Instance.randomMapSeed;
                f.Build(new FolkDay(seed, f.DrawKind(seed, level.currentWeather), most, f.places.Select(p => p.Length).ToArray()));
            }
        }

        /// <summary>What sort of day it is: never one of the last two there, also not after the game was closed in between.</summary>
        private FolkKind DrawKind(int seed, LevelWeatherType weather)
        {
            int a = -1, b = -1;
            string file = GameNetworkManager.Instance.currentSaveFileName;
            try
            {
                if (ES3.KeyExists(DaysKey, file))
                {
                    var last = ES3.Load<string>(DaysKey, file).Split(';');
                    a = Mathf.Clamp(int.Parse(last[0]), -1, 5);
                    b = Mathf.Clamp(int.Parse(last[1]), -1, 5);
                }
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogWarning("Pueblo: could not read the last days: " + e.Message);
            }
            var kind = ForceKind >= 0 ? (FolkKind)ForceKind : FolkDay.Draw(seed, weather == LevelWeatherType.Rainy || weather == LevelWeatherType.Stormy, weather == LevelWeatherType.Foggy, weather == LevelWeatherType.Eclipsed, a, b);
            try
            {
                ES3.Save(DaysKey, (int)kind + ";" + a, file);
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogWarning("Pueblo: could not keep the day: " + e.Message);
            }
            return kind;
        }

        private void Build(FolkDay today)
        {
            day = today;
            for (int i = 0; i < day.People.Length; i++)
            {
                men.Add(Make(i, day.People[i]));
            }
            Plugin.Log.LogInfo($"Pueblo: day {day.Seed}: {day}.");
            for (int i = 0; i < day.People.Length; i++)
            {
                Plugin.Log.LogDebug($"Pueblo: {i} {day.Describe(i)}");
            }
            if (Net.IsHost)
            {
                part = PartNow;
                foreach (var m in men)
                {
                    HostStart(m);
                }
            }
        }

        private int PartNow
        {
            get
            {
                if (ForcePart >= 0)
                {
                    return ForcePart;
                }
                int k = 0;
                while (k < day.Turns.Length && PbMoon.DayTime >= day.Turns[k])
                {
                    k++;
                }
                return k;
            }
        }

        private Man Make(int id, FolkDay.Person who)
        {
            var m = new Man { Id = id, Who = who, Talk = Random.Range(4f, 20f), Think = id * 0.07f };
            m.Go = new GameObject("Ganado " + id) { layer = 19 };
            m.Go.transform.SetParent(transform, false);
            m.Body = Instantiate(prefab.Find("Body").gameObject, m.Go.transform).transform;
            m.Body.localPosition = Vector3.zero;
            m.Body.localRotation = Quaternion.identity;
            m.Body.localScale = Vector3.one * Size;
            m.An = m.Body.GetComponent<Animation>();
            m.Skin = m.Body.GetComponentInChildren<SkinnedMeshRenderer>(true);
            m.Skin.sharedMesh = prefab.Find("Mesh_" + who.Body).GetComponent<MeshFilter>().sharedMesh;
            foreach (var t in m.Body.GetComponentsInChildren<Transform>(true))
            {
                m.Palm = t.name == "p10" ? t : m.Palm;
                m.Neck = t.name == "p3" ? t : m.Neck;
                m.Head = t.name == "p4" ? t : m.Head;
            }
            m.Gears[0] = Tool(m, who.Tool);
            m.Gears[1] = who.Evening == who.Tool ? m.Gears[0] : Tool(m, who.Evening);
            m.Mouth = ModAudio.AddSource(m.Go, 3f, 46f);
            m.Box = m.Go.AddComponent<CapsuleCollider>();
            m.Box.isTrigger = true;
            m.Box.radius = 0.45f;
            m.Box.height = 2.4f;
            m.Box.center = Vector3.up * 1.2f;
            m.Box.enabled = false;
            m.Go.AddComponent<FolkHitbox>().Id = (byte)id;
            World.Zappable.Put(m.Go, "Ganado", (byte)id, 0.35f, () => true, who => HostShock(m, who), () => m.Skin != null && m.Skin.enabled ? m.Skin.bounds.center : m.Box.bounds.center);
            Voices.Put(m.Go, "Ganado", () => m.Act != Act.Gone && m.Act != Act.Die && m.Act != Act.DieDown, 3f, 42f, 3); // a whole village: each of them speaks less
            ScanNode.Create(m.Go.transform, Vector3.up * 1.7f, "Ganado", "Do not wave back.", ScanNode.Danger, 1, 30).creatureScanID = Bestiary.Ganado.FileId;
            m.Dot = new GameObject("Radar").transform;
            m.Dot.SetParent(m.Go.transform, false);
            RadarDot.Add(m.Dot);
            m.Dot.gameObject.SetActive(false);
            m.Skin.enabled = m.Seen = false;
            return m;
        }

        private Gear Tool(Man m, string kind)
        {
            if (kind == "")
            {
                return null;
            }
            var g = new Gear { Kind = kind, T = Instantiate(prefab.Find("Tool_" + kind).gameObject, m.Palm).transform };
            g.T.gameObject.SetActive(true);
            g.Look = g.T.GetComponent<Renderer>();
            g.Look.enabled = false;
            // each lies turned in the hand as the original holds it (em10WeaponSet; Folk.cs of the Re4Tool): along the handle, away from the blade; a bucket: up
            float turn = kind == "hoe" ? -0.7167f : kind == "torch" ? -0.7352f : kind == "bucket" ? -2.0944f : -1.0402f;
            g.Long = new Vector3(-Mathf.Sin(turn), 0f, Mathf.Cos(turn)) * (kind == "bucket" ? -1f : 1f);
            var flame = g.T.Find("Flame");
            if (flame != null)
            {
                g.Flame = flame.gameObject;
                g.Flame.SetActive(false);
                var at = new GameObject("Light");
                at.transform.SetParent(flame.Find("At"), false);
                g.Light = at.AddComponent<Light>();
                g.Light.type = LightType.Point;
                g.Light.color = new Color(1f, 0.56f, 0.22f);
                g.Light.range = 11f;
                g.Light.shadows = LightShadows.None;
                var hd = at.AddComponent<HDAdditionalLightData>();
                hd.affectsVolumetric = false;
                hd.SetIntensity(1500f, LightUnit.Lumen);
                g.Light.enabled = false;
                torches.Add(g);
            }
            return g;
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }
            Unhop();
            LetGo(false);
        }

        // ------------------------------------------------------------------ every frame

        private void LateUpdate()
        {
            var sor = StartOfRound.Instance;
            if (sor == null || TimeOfDay.Instance == null || moon == null || day == null)
            {
                return;
            }
            float dt = Mathf.Min(Time.deltaTime, 0.1f);
            if (Net.IsHost && !sor.shipIsLeaving)
            {
                Host(dt, sor);
            }
            var viewed = HcMoon.Viewed();
            var cam = sor.activeCamera != null ? sor.activeCamera.transform.position : viewed != null ? viewed.gameplayCamera.transform.position : Vector3.zero;
            bool inside = viewed == null || viewed.isInsideFactory || cam.y < -100f;
            if (tolls != tollsShown)
            {
                tollsShown = tolls;
                Ring("pb_call", inside);
            }
            if (outs != outsShown)
            {
                outsShown = outs;
                Ring("pb_out", inside);
            }
            foreach (var m in men)
            {
                if (m.Known)
                {
                    Show(m, dt, cam, inside);
                }
            }
            Lights(dt, cam, inside);
            Local(dt);
        }

        private void Ring(string clip, bool inside) => moon.PlayAt(clip, moon.At("PB_Main").position + Vector3.up * 24f - moon.At("PB_Main").forward * 6f, 90f, 720f, inside ? 0.3f : 1f);
    }

    /// <summary>What shovels, knives, shotguns and Mario hit, and what the game's noises reach.</summary>
    internal sealed class FolkHitbox : MonoBehaviour, IHittable, INoiseListener, Mario.IMarioTarget, Items.IMortal
    {
        public byte Id;

        public bool Down => PbFolk.Instance != null && PbFolk.Instance.IsDown(Id);

        private Collider body;

        private void OnEnable() => Mario.MarioCombat.Others.Add(this);

        private void OnDisable() => Mario.MarioCombat.Others.Remove(this);

        public bool Standing => (body != null || TryGetComponent(out body)) && body.enabled;

        public Bounds Body => body.bounds;

        public string Name => "Ganado";

        public void Struck(int force, Vector3 direction, PlayerControllerB who) => Hit(force, direction, who);

        public void DetectNoise(Vector3 noisePosition, float noiseLoudness, int timesPlayedInOneSpot, int noiseID)
        {
            if (Net.IsHost)
            {
                PbFolk.Instance?.HostHear(Id, noisePosition, noiseLoudness);
            }
        }

        public bool Hit(int force, Vector3 hitDirection, PlayerControllerB playerWhoHit = null, bool playHitSFX = false, int hitID = -1)
        {
            byte id = Id, f = (byte)Mathf.Clamp(force, 1, 100);
            sbyte who = playerWhoHit != null ? (sbyte)playerWhoHit.playerClientId : (sbyte)-1;
            Net.ToHost("PbFolkHit", w =>
            {
                w.WriteValueSafe(id);
                w.WriteValueSafe(f);
                w.WriteValueSafe(who);
            });
            return true;
        }
    }

    [HarmonyPatch]
    internal static class FolkHarm
    {
        [HarmonyPostfix]
        [HarmonyPatch(typeof(StunGrenadeItem), nameof(StunGrenadeItem.StunExplosion))]
        private static void Stun(Vector3 explosionPosition)
        {
            if (Net.IsHost)
            {
                PbFolk.Instance?.HostDazzle(explosionPosition);
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(Landmine), nameof(Landmine.SpawnExplosion))]
        private static void Blast(Vector3 explosionPosition, float damageRange)
        {
            if (Net.IsHost)
            {
                PbFolk.Instance?.HostBlast(explosionPosition, Mathf.Max(damageRange, 4f));
            }
        }
    }
}

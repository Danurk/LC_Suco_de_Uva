using System.Collections;
using System.Collections.Generic;
using System.Linq;
using BowserMod.Assets;
using DunGen;
using DunGen.Graph;
using GameNetcodeStuff;
using Unity.AI.Navigation;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace BowserMod.World
{
    /// <summary>
    /// The rooms of the Backrooms once they stand: which of them can be seen from where (only those are drawn and lit), what the air in
    /// them is like, and how far it is to the nearest way out.
    /// </summary>
    internal partial class BackroomsManager
    {
        private sealed class Room
        {
            public Tile tile;
            public string name;
            public Bounds box;
            public Renderer[] draw;
            public readonly List<Lamp> lamps = new List<Lamp>();
            public readonly List<Gate> gates = new List<Gate>();
            public bool shown, mood;
            public float ambient, clear, reverb, expose, saturate, wish = 1f, level = 1f;
            public Color air;
            public Kind kind;
        }

        /// <summary>One side of an opening between two rooms; "ahead" points out of the room.</summary>
        private sealed class Gate
        {
            public Room room;
            public Gate twin;
            public Vector3 at, ahead, side;
            /// <summary>Metres from here to the nearest way out.</summary>
            public float way = float.MaxValue;
        }

        private sealed class Lamp
        {
            public Light light;
            public HDAdditionalLightData hd;
            public float full, range, phase;
            public Vector3 at;
            public bool slow, on, fresh;
            public MeshRenderer glass;
            public Color[] glow;
        }

        private static readonly int Emissive = Shader.PropertyToID("_EmissiveColor");
        private static readonly Color MapExitColor = new Color(1f, 0.12f, 0.08f);

        private readonly List<Room> rooms = new List<Room>();
        private readonly Dictionary<Tile, Room> roomOf = new Dictionary<Tile, Room>();
        private readonly List<(Room room, Transform at)> exits = new List<(Room, Transform)>();
        private readonly List<Transform> arrivals = new List<Transform>(), pits = new List<Transform>();
        private readonly List<Vector3> loot = new List<Vector3>(), rich = new List<Vector3>(), nodeSpots = new List<Vector3>();
        private readonly HashSet<Room> seen = new HashSet<Room>(), near = new HashSet<Room>(), wasSeen = new HashSet<Room>();
        private Bounds bounds;
        private MaterialPropertyBlock block;

        /// <summary>Where monsters may come from.</summary>
        public IList<Vector3> SpawnPoints => nodeSpots;

        // ------------------------------------------------------------------ setting it up

        private IEnumerator Furnish(int seed)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            Unfurnish();
            block = block ?? new MaterialPropertyBlock();
            var nodes = new List<GameObject>();
            var found = new List<(Room room, Transform t)>();
            foreach (var tile in dungeon.AllTiles)
            {
                var r = new Room { tile = tile, name = tile.name.Replace("(Clone)", ""), box = tile.Bounds };
                rooms.Add(r);
                roomOf[tile] = r;
                if (rooms.Count == 1)
                {
                    bounds = r.box;
                }
                bounds.Encapsulate(r.box);
                var draw = new List<Renderer>();
                foreach (var t in tile.GetComponentsInChildren<Transform>(false))
                {
                    if (t.TryGetComponent(out MeshRenderer m) && t.gameObject.layer != LayerMapRadar && t.name != "SolidsNav")
                    {
                        draw.Add(m);
                    }
                    if (t.TryGetComponent(out Light light) && light.TryGetComponent(out HDAdditionalLightData hd))
                    {
                        var glass = t.parent.Find("Glow")?.GetComponent<MeshRenderer>();
                        r.lamps.Add(new Lamp
                        {
                            light = light, hd = hd, full = hd.lightDimmer, range = hd.range, at = t.position, slow = t.parent.name == "CR_LampSlow",
                            phase = Mathf.Repeat(t.position.x * 0.37f + t.position.z * 0.23f, 1f) * Mathf.PI * 2f, glass = glass,
                            glow = glass != null ? glass.sharedMaterials.Select(x => x != null && x.HasProperty(Emissive) ? x.GetColor(Emissive) : Color.black).ToArray() : null,
                        });
                        hd.affectsVolumetric = false;
                    }
                    string n = t.name;
                    if (n.StartsWith("AINode"))
                    {
                        nodes.Add(t.gameObject);
                        nodeSpots.Add(t.position);
                    }
                    else if (n == "BK_Loot")
                    {
                        loot.Add(t.position);
                    }
                    else if (n == "BK_LootRich")
                    {
                        rich.Add(t.position);
                    }
                    else if (n == "BK_Spawn")
                    {
                        arrivals.Add(t);
                    }
                    else if (n == "BK_Portal")
                    {
                        PortalArrivalWall = t.position;
                        PortalArrivalForward = t.forward;
                        HasPortalArrival = true;
                    }
                    else if (n == "BK_Mood")
                    {
                        Mood(r, t.GetComponent<Volume>().sharedProfile);
                    }
                    else if (n.StartsWith("CR_Kill_"))
                    {
                        pits.Add(t);
                    }
                    else if (n == "CR_FireExit")
                    {
                        exits.Add((r, t));
                    }
                    else if (n.StartsWith("BK_"))
                    {
                        found.Add((r, t));
                    }
                }
                Grade(r);
                r.draw = draw.ToArray();
                float size = Mathf.Max(r.box.size.x, r.box.size.z);
                r.reverb = size;
                if (watch.Elapsed.TotalMilliseconds > FrameBudget)
                {
                    yield return null;
                    watch.Restart();
                }
            }
            AiNodes = nodes.ToArray();
            foreach (var r in rooms)
            {
                foreach (var d in r.tile.UsedDoorways.Where(d => d.ConnectedDoorway != null && roomOf.ContainsKey(d.ConnectedDoorway.Tile)))
                {
                    var f = d.transform.forward;
                    r.gates.Add(new Gate { room = r, at = d.transform.position, ahead = f, side = Vector3.Cross(Vector3.up, f) });
                }
            }
            foreach (var r in rooms)
            {
                var used = r.tile.UsedDoorways.Where(d => d.ConnectedDoorway != null && roomOf.ContainsKey(d.ConnectedDoorway.Tile)).ToList();
                for (int i = 0; i < used.Count; i++)
                {
                    var at = used[i].ConnectedDoorway.transform.position;
                    r.gates[i].twin = roomOf[used[i].ConnectedDoorway.Tile].gates.OrderBy(g => (g.at - at).sqrMagnitude).First();
                }
            }
            foreach (var r in rooms)
            {
                // a passage sounds like the rooms it joins
                r.kind = r.name.StartsWith("Tunnel") ? Ends(r).Select(KindOf).DefaultIfEmpty(Kind.Yellow).Max() : KindOf(r);
                if (r.name.StartsWith("Tunnel") && r.kind != Kind.Tiles && r.kind != Kind.Concrete)
                {
                    r.expose = -0.7f;
                    r.saturate = -14f;
                }
            }
            MeasureWays();
            yield return null;
            foreach (var (room, at) in exits)
            {
                WayOutDoor(at);
            }
            SetupLook();
            SetupMachines(found, seed);
            yield return null;
        }

        /// <summary>The rooms at the ends of a passage, however many legs it has.</summary>
        private static List<Room> Ends(Room passage)
        {
            var open = new List<Room> { passage };
            for (int i = 0; i < open.Count; i++)
            {
                if (open[i].name.StartsWith("Tunnel"))
                {
                    open.AddRange(open[i].gates.Select(g => g.twin.room).Where(r => !open.Contains(r)).Distinct().ToList());
                }
            }
            return open.Where(r => !r.name.StartsWith("Tunnel")).ToList();
        }

        private void Unfurnish()
        {
            rooms.Clear();
            roomOf.Clear();
            exits.Clear();
            arrivals.Clear();
            pits.Clear();
            loot.Clear();
            rich.Clear();
            nodeSpots.Clear();
            seen.Clear();
            near.Clear();
            wasSeen.Clear();
            here = null;
            ShowTo(null);
        }

        private static void Mood(Room r, VolumeProfile p)
        {
            if (p.TryGet(out Fog f))
            {
                r.mood = true;
                r.ambient = p.TryGet(out IndirectLightingController i) ? i.indirectDiffuseLightingMultiplier.value : 1f;
                r.air = f.color.value;
                r.clear = f.meanFreePath.value;
            }
        }

        /// <summary>
        /// The game's own picture filter lifts whatever is bright and yellow until the paper is gone from the walls: how much each kind of
        /// room is taken back (stops, saturation).
        /// </summary>
        private static readonly (string room, float expose, float saturate)[] Grades =
        {
            ("Lobby", -0.75f, -16f), ("Maze", -0.75f, -16f), ("Pillars", -0.7f, -16f), ("SodaHall", -0.8f, -18f), ("Diner", -0.6f, -12f), ("Nursery", -0.6f, -10f),
            ("Hotel", -0.6f, -8f), ("Office", -0.35f, -6f), ("BallPit", -0.7f, -22f), ("Slides", -0.3f, -14f),
        };

        private void Grade(Room r)
        {
            var g = Grades.FirstOrDefault(x => r.name.StartsWith(x.room));
            r.expose = g.expose;
            r.saturate = g.saturate;
            if (!r.mood && !r.name.StartsWith("Tunnel"))
            {
                // rooms without an air of their own have that of the whole place
                Mood(r, lookProfile);
            }
        }

        private void WayOutDoor(Transform at)
        {
            var t = Company.DrillFx.Trigger(at, "InteractTrigger", new Vector3(0f, 1.6f, -0.45f), new Vector3(2.2f, 3.2f, 0.7f), 0f, p =>
            {
                if (!p.isPlayerDead)
                {
                    Leave();
                }
            });
            t.hoverTip = "Open door : [E]";
            t.interactable = true;
            t.holdInteraction = false;
            t.cooldownTime = 1.5f;
            ScanNode.Create(at, new Vector3(0f, 1.7f, -0.3f), "Door", "Way out?", ScanNode.Info, 1, 25);
            // red on the floor plan of the ship's screen
            var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
            q.name = "BowserMod.MapExit";
            DestroyImmediate(q.GetComponent<Collider>());
            q.transform.SetParent(at, false);
            q.transform.localPosition = new Vector3(0f, 0.9f, 0f);
            q.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            q.transform.localScale = new Vector3(3f, 3f, 1f);
            q.layer = LayerMapRadar;
            if (mapExit == null)
            {
                mapExit = MaterialFactory.CreateUnlitCutout("BackroomsMapExit", null);
                mapExit.SetColor("_UnlitColor", MapExitColor);
            }
            q.GetComponent<MeshRenderer>().sharedMaterial = mapExit;
        }

        private static Material mapExit;

        // ------------------------------------------------------------------ where is a point, and how far to go

        private Room RoomAt(Vector3 p)
        {
            Room best = null;
            float least = 9f;
            foreach (var r in rooms)
            {
                float d = r.box.SqrDistance(p);
                if (d < least)
                {
                    least = d;
                    best = r;
                    if (d <= 0f)
                    {
                        break;
                    }
                }
            }
            return best;
        }

        /// <summary>From every opening to the nearest way out, room by room.</summary>
        private void MeasureWays()
        {
            foreach (var (room, at) in exits)
            {
                foreach (var g in room.gates)
                {
                    g.way = Mathf.Min(g.way, (g.at - at.position).magnitude);
                }
            }
            for (bool again = true; again;)
            {
                again = false;
                foreach (var r in rooms)
                {
                    foreach (var g in r.gates)
                    {
                        float w = g.twin.way;
                        foreach (var o in r.gates)
                        {
                            if (o != g && o.way < float.MaxValue)
                            {
                                w = Mathf.Min(w, o.way + (o.at - g.at).magnitude);
                            }
                        }
                        if (w < g.way - 0.01f)
                        {
                            g.way = w;
                            again = true;
                        }
                    }
                }
            }
        }

        /// <summary>Metres to walk to the nearest way out.</summary>
        private float WayOut(Vector3 p) => Steps(p, null, null);

        /// <summary>The same way, as the points between here and the door and the rooms it leads through.</summary>
        private float Steps(Vector3 p, List<Vector3> points, List<Room> through)
        {
            var r = RoomAt(p);
            float total = -1f;
            for (int i = 0; r != null && i < 120; i++)
            {
                through?.Add(r);
                Gate next = null;
                Transform end = null;
                float best = float.MaxValue;
                foreach (var g in r.gates)
                {
                    float w = (g.at - p).magnitude + g.twin.way;
                    if (g.twin.way < float.MaxValue && w < best)
                    {
                        best = w;
                        next = g;
                    }
                }
                foreach (var (room, at) in exits)
                {
                    float w = (at.position - p).magnitude;
                    if (room == r && w <= best)
                    {
                        best = w;
                        end = at;
                    }
                }
                if (total < 0f)
                {
                    total = best == float.MaxValue ? 0f : best;
                }
                if (end != null)
                {
                    points?.Add(end.position);
                    return total;
                }
                if (next == null || (points == null && through == null))
                {
                    break;
                }
                points?.Add(next.at);
                p = next.at;
                r = next.twin.room;
            }
            return Mathf.Max(total, 0f);
        }

        // ------------------------------------------------------------------ what can be seen

        private const float OpenHalf = 1.95f, OpenLow = -0.3f, OpenHigh = 3.8f, SightEnd = 130f;
        private const int MostVisits = 400;
        private Room here;
        private Vector3 sightFrom, sightExtra;
        private bool sightHadExtra;
        private int visits;
        private float sightCheck;

        /// <summary>
        /// Everything that can be seen from this point, whichever way the eye turns: from room to room through the openings, each of them
        /// cutting off what lies beside it. Only walking changes that, so turning round never switches anything.
        /// </summary>
        private void See(Room r, Gate from, Vector3 eye, List<Plane> cone, int depth)
        {
            seen.Add(r);
            if (depth > 12 || ++visits > MostVisits)
            {
                return;
            }
            foreach (var g in r.gates)
            {
                if (g == from)
                {
                    continue;
                }
                var to = g.at - eye;
                float off = Vector3.Dot(to, g.ahead);
                if (off < -1.2f || to.sqrMagnitude > SightEnd * SightEnd)
                {
                    continue;
                }
                if (off < 0.6f)
                {
                    // standing in the opening: everything behind it
                    if (Mathf.Abs(Vector3.Dot(to, g.side)) < OpenHalf + 1f && Mathf.Abs(to.y) < 5f)
                    {
                        See(g.twin.room, g.twin, eye, cone, depth + 1);
                    }
                    continue;
                }
                var poly = Clip(new List<Vector3>
                {
                    g.at - g.side * OpenHalf + Vector3.up * OpenLow, g.at - g.side * OpenHalf + Vector3.up * OpenHigh,
                    g.at + g.side * OpenHalf + Vector3.up * OpenHigh, g.at + g.side * OpenHalf + Vector3.up * OpenLow,
                }, cone);
                if (poly.Count < 3)
                {
                    continue;
                }
                var middle = poly.Aggregate(Vector3.zero, (a, b) => a + b) / poly.Count;
                var next = new List<Plane>(poly.Count);
                for (int i = 0; i < poly.Count; i++)
                {
                    var n = Vector3.Cross(poly[i] - eye, poly[(i + 1) % poly.Count] - eye);
                    if (n.sqrMagnitude < 1e-6f)
                    {
                        continue;
                    }
                    var plane = new Plane(n.normalized, eye);
                    next.Add(plane.GetSide(middle) ? plane : plane.flipped);
                }
                See(g.twin.room, g.twin, eye, next, depth + 1);
            }
        }

        private static List<Vector3> Clip(List<Vector3> poly, List<Plane> cone)
        {
            if (cone == null)
            {
                return poly;
            }
            foreach (var plane in cone)
            {
                var kept = new List<Vector3>(poly.Count + 1);
                for (int i = 0; i < poly.Count; i++)
                {
                    Vector3 a = poly[i], b = poly[(i + 1) % poly.Count];
                    float da = plane.GetDistanceToPoint(a), db = plane.GetDistanceToPoint(b);
                    if (da >= 0f)
                    {
                        kept.Add(a);
                    }
                    if (da >= 0f != db >= 0f)
                    {
                        kept.Add(Vector3.Lerp(a, b, da / (da - db)));
                    }
                }
                poly = kept;
                if (poly.Count < 3)
                {
                    break;
                }
            }
            return poly;
        }

        /// <param name="eye">Who is looking, in here or through the yellow room's passage; null: nobody.</param>
        /// <param name="extra">A second pair of eyes: whoever the ship's screen is showing.</param>
        private void UpdateSight(Vector3? eye, Vector3? extra)
        {
            if (!eye.HasValue && !extra.HasValue)
            {
                if (seen.Count > 0 || near.Count > 0)
                {
                    Show(true);
                }
                return;
            }
            var a = eye ?? extra.Value;
            var b = extra ?? a;
            if (seen.Count > 0 && (a - sightFrom).sqrMagnitude < 0.09f && (b - sightExtra).sqrMagnitude < 1f && sightHadExtra == extra.HasValue && Time.time < sightCheck)
            {
                return;
            }
            sightFrom = a;
            sightExtra = b;
            sightHadExtra = extra.HasValue;
            sightCheck = Time.time + 1f;
            wasSeen.Clear();
            wasSeen.UnionWith(seen);
            seen.Clear();
            visits = 0;
            if (here == null || !here.box.Contains(a))
            {
                here = RoomAt(a) ?? here;
            }
            if (here != null)
            {
                See(here, null, a, null, 0);
            }
            if (extra.HasValue && eye.HasValue)
            {
                var r = RoomAt(b);
                if (r != null)
                {
                    See(r, null, b, null, 0);
                }
            }
            Show(false);
        }

        /// <summary>Rooms that are seen are drawn; their lamps burn, and those next door too where their light reaches in.</summary>
        private void Show(bool none)
        {
            if (none)
            {
                wasSeen.UnionWith(seen);
                seen.Clear();
            }
            if (!none && wasSeen.SetEquals(seen) && near.Count > 0)
            {
                return;
            }
            var before = new HashSet<Room>(near);
            near.Clear();
            near.UnionWith(seen);
            foreach (var r in seen)
            {
                foreach (var g in r.gates)
                {
                    near.Add(g.twin.room);
                }
            }
            foreach (var r in rooms)
            {
                bool on = seen.Contains(r);
                if (on != r.shown)
                {
                    r.shown = on;
                    foreach (var d in r.draw)
                    {
                        if (d != null)
                        {
                            d.enabled = on;
                        }
                    }
                }
                if (!near.Contains(r) && !before.Contains(r))
                {
                    continue;
                }
                foreach (var l in r.lamps)
                {
                    bool lit = on;
                    if (!on && near.Contains(r))
                    {
                        foreach (var g in r.gates)
                        {
                            if (seen.Contains(g.twin.room) && (g.at + Vector3.up * 1.7f - l.at).sqrMagnitude < l.range * l.range)
                            {
                                lit = true;
                                break;
                            }
                        }
                    }
                    if (l.on != lit && l.light != null)
                    {
                        l.on = l.fresh = lit;
                        l.light.enabled = lit;
                    }
                }
            }
        }

        // ------------------------------------------------------------------ the lamps

        private float shownLight = 1f;

        /// <summary>Slow on purpose: no lamp ever flickers.</summary>
        private void UpdateLamps()
        {
            float all = ModConfig.BackroomsLightIntensity.Value;
            bool breathe = ModConfig.BackroomsLightFlicker.Value;
            foreach (var r in near)
            {
                bool moved = Mathf.Abs(r.level - r.wish) > 0.001f || all != shownLight;
                r.level = Mathf.MoveTowards(r.level, r.wish, Time.deltaTime * 0.45f);
                foreach (var l in r.lamps)
                {
                    if (!l.on || !(moved || l.slow || l.fresh))
                    {
                        continue;
                    }
                    l.fresh = false;
                    float v = r.level * (l.slow && breathe ? 0.72f + 0.28f * Mathf.Sin(Time.time * 0.85f + l.phase) : 1f);
                    l.hd.lightDimmer = l.full * v * all;
                    if (l.glass == null || !l.glass.enabled)
                    {
                        continue;
                    }
                    for (int i = 0; i < l.glow.Length; i++)
                    {
                        l.glass.GetPropertyBlock(block, i);
                        block.SetColor(Emissive, l.glow[i] * Mathf.Max(v, 0.02f));
                        l.glass.SetPropertyBlock(block, i);
                    }
                }
            }
            shownLight = all;
        }

        // ------------------------------------------------------------------ the air

        private VolumeProfile lookProfile, moodProfile;
        private Volume look, mood;
        private IndirectLightingController moodLight;
        private Fog moodFog;
        private ColorAdjustments moodGrade;
        private float gradeExpose, gradeSaturate;
        private bool viewInside;
        private Vector3 view;

        public bool ViewInside => viewInside;

        private void SetupLook()
        {
            if (look == null)
            {
                Volume Make(string name, float priority)
                {
                    var v = new GameObject(name).AddComponent<Volume>();
                    v.transform.SetParent(transform, false);
                    v.isGlobal = true;
                    v.priority = priority;
                    v.weight = 0f;
                    return v;
                }
                look = Make("BowserMod.BackroomsLook", 55f);
                mood = Make("BowserMod.BackroomsMood", 57f);
                moodProfile = ScriptableObject.CreateInstance<VolumeProfile>();
                moodLight = moodProfile.Add<IndirectLightingController>();
                moodLight.indirectDiffuseLightingMultiplier.Override(1f);
                moodLight.reflectionLightingMultiplier.Override(1f);
                moodFog = moodProfile.Add<Fog>();
                moodFog.color.Override(Color.black);
                moodFog.meanFreePath.Override(90f);
                moodGrade = moodProfile.Add<ColorAdjustments>();
                moodGrade.postExposure.Override(0f);
                moodGrade.saturation.Override(0f);
                mood.sharedProfile = moodProfile;
                // the same two for the camera behind the yellow room's passage, on a layer that only it looks at
                portalLook = Make("BowserMod.BackroomsPortalLook", 55f);
                var second = Make("BowserMod.BackroomsPortalMood", 57f);
                second.sharedProfile = moodProfile;
                foreach (var v in new[] { portalLook, second })
                {
                    v.gameObject.layer = PortalVolumes;
                    v.weight = 1f;
                }
            }
            gradeExpose = lookProfile.TryGet(out ColorAdjustments c) ? c.postExposure.value : 0f;
            gradeSaturate = c != null ? c.saturation.value : 0f;
            look.sharedProfile = portalLook.sharedProfile = lookProfile;
            SetAir(rooms[0], 1f);
        }

        /// <summary>A layer nothing else in the game uses.</summary>
        public const int PortalVolumes = 31;

        private Volume portalLook;

        /// <summary>What the picture through the passage has to be multiplied by to look like the room does once one stands in it.</summary>
        public float PortalGain => ready && moodGrade != null ? Mathf.Pow(2f, moodGrade.postExposure.value) : 1f;

        /// <summary>Test: another grade for the room we are in.</summary>
        public void DebugGrade(float expose, float saturate)
        {
            here.expose = expose;
            here.saturate = saturate;
        }

        private void SetAir(Room r, float k)
        {
            if (r != null)
            {
                moodGrade.postExposure.value = Mathf.Lerp(moodGrade.postExposure.value, gradeExpose + r.expose, k);
                moodGrade.saturation.value = Mathf.Lerp(moodGrade.saturation.value, gradeSaturate + r.saturate, k);
            }
            if (r == null || !r.mood)
            {
                return;
            }
            float ambient = Mathf.Lerp(moodLight.indirectDiffuseLightingMultiplier.value, r.ambient * Mathf.Lerp(0.3f, 1f, r.level), k);
            moodLight.indirectDiffuseLightingMultiplier.value = ambient;
            moodLight.reflectionLightingMultiplier.value = Mathf.Lerp(ambient, 1f, 0.2f);
            moodFog.color.value = Color.Lerp(moodFog.color.value, r.air, k);
            moodFog.meanFreePath.value = Mathf.Lerp(moodFog.meanFreePath.value, r.clear, k);
        }

        /// <summary>Which camera is in here (null: none): the look of the place and the black behind everything belong to it.</summary>
        private void ShowTo(Camera cam)
        {
            if (look != null)
            {
                look.weight = mood.weight = cam != null ? 1f : 0f;
            }
            if (eye != null && (cam == null || eye.gameObject != cam.gameObject))
            {
                eye.clearColorMode = eyeMode;
                eye.backgroundColorHDR = eyeColor;
                eye = null;
            }
            if (cam != null && eye == null && cam.TryGetComponent(out eye))
            {
                eyeMode = eye.clearColorMode;
                eyeColor = eye.backgroundColorHDR;
                eye.clearColorMode = HDAdditionalCameraData.ClearColorMode.Color;
                eye.backgroundColorHDR = Color.black;
            }
        }

        private HDAdditionalCameraData eye;
        private HDAdditionalCameraData.ClearColorMode eyeMode;
        private Color eyeColor;
        private float placeCheck;
        private ReverbPreset reverbBefore;
        private readonly Dictionary<string, ReverbPreset> echoes = new Dictionary<string, ReverbPreset>();

        private void LateUpdate()
        {
            var sor = StartOfRound.Instance;
            var p = Halcyon.HcMoon.Viewed();
            if (sor == null || p == null || !ready)
            {
                return;
            }
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var cam = sor.activeCamera != null ? sor.activeCamera : p.gameplayCamera;
            view = cam.transform.position;
            bool was = viewInside;
            viewInside = IsIn(view);
            Vector3? extra = null;
            var map = sor.mapScreen;
            if (!viewInside && map != null && map.targetedPlayer != null && map.headMountedCam != null && map.headMountedCam.enabled && IsIn(map.targetedPlayer.transform.position))
            {
                extra = map.headMountedCam.transform.position;
            }
            UpdateSight(viewInside ? view : PortalViewer, extra);
            UpdateLamps();
            ShowTo(viewInside ? cam : null);
            if (viewInside || PortalViewer.HasValue)
            {
                Shader.SetGlobalVector("_DpTime", new Vector4(Time.time, 0f, 0f, 0f));
                Shader.SetGlobalVector("_HcPhase", new Vector4(0f, 0f, 1f, 2.5f));
            }
            var room = viewInside ? here : null;
            SetAir(room ?? (PortalViewer.HasValue ? here : null), was || !viewInside ? 1f - Mathf.Exp(-Time.deltaTime * 1.7f) : 1f);
            UpdateAudio(viewInside, room);
            var local = PlayerWarp.Local;
            if (local != null && local.isPlayerControlled && !local.isPlayerDead)
            {
                bool inside = IsIn(local.transform.position);
                if (inside)
                {
                    reverbBefore = reverbBefore != null ? reverbBefore : local.reverbPreset;
                    placeCheck -= Time.deltaTime;
                    if (placeCheck <= 0f && local == p)
                    {
                        placeCheck = 0.4f;
                        local.reverbPreset = Echo(room) ?? local.reverbPreset;
                    }
                    Fall(local);
                }
                else if (reverbBefore != null)
                {
                    local.reverbPreset = reverbBefore;
                    reverbBefore = null;
                }
            }
            lastSpent = watch.Elapsed.TotalMilliseconds;
        }

        private ReverbPreset Echo(Room r)
        {
            if (r == null)
            {
                return null;
            }
            if (echoes.Count == 0)
            {
                foreach (var e in Resources.FindObjectsOfTypeAll<ReverbPreset>())
                {
                    echoes[e.name] = e;
                }
            }
            var kind = r.kind;
            string name = kind == Kind.Tiles || kind == Kind.Concrete ? r.reverb > 14f ? "LargeRoom" : "ConcreteTunnel" : r.reverb > 24f ? "LargeRoom" : "SmallRoomReverb";
            return echoes.TryGetValue(name, out var found) ? found : null;
        }

        private void Fall(PlayerControllerB p)
        {
            foreach (var pit in pits)
            {
                var v = pit.InverseTransformPoint(p.transform.position);
                if (Mathf.Abs(v.x) < 0.5f && Mathf.Abs(v.y) < 0.5f && Mathf.Abs(v.z) < 0.5f)
                {
                    p.KillPlayer(Vector3.zero, true, CauseOfDeath.Gravity);
                    return;
                }
            }
        }

        // ------------------------------------------------------------------ the floor plan on the ship's screen

        private NavMeshPath path;
        private readonly List<Vector3> route = new List<Vector3>();
        private float nextRoute, lineScroll;

        /// <summary>
        /// The dotted line to the way out, like in the facility: round the corners where the monsters' paths are ready, from opening to
        /// opening before that.
        /// </summary>
        public void UpdateMonitorLine(ManualCameraRenderer map, bool on)
        {
            var line = map.lineFromRadarTargetToExit;
            if (!on || !ModConfig.BackroomsMonitorRoute.Value || !ready || exits.Count == 0)
            {
                line.enabled = false;
                return;
            }
            line.enabled = true;
            lineScroll -= Time.deltaTime;
            line.material.SetTextureOffset("_UnlitColorMap", new Vector2(lineScroll, 0f));
            var from = map.targetedPlayer.transform.position;
            if (Time.time >= nextRoute)
            {
                nextRoute = Time.time + 0.5f;
                route.Clear();
                Steps(from, route, null);
                path = path ?? new NavMeshPath();
                if (route.Count > 0 && NavMesh.SamplePosition(from, out var a, 3f, -1) && NavMesh.SamplePosition(route[route.Count - 1], out var b, 3f, -1)
                    && NavMesh.CalculatePath(a.position, b.position, -1, path) && path.status == NavMeshPathStatus.PathComplete)
                {
                    route.Clear();
                    route.AddRange(path.corners);
                    route.RemoveAt(0);
                }
                int n = Mathf.Min(route.Count, 24);
                line.positionCount = n + 1;
                for (int i = 0; i < n; i++)
                {
                    line.SetPosition(i + 1, route[i] + Vector3.up * 1.25f);
                }
            }
            line.SetPosition(0, from + Vector3.up * 1.25f);
        }

        /// <summary>What the monsters' paths are made of: the solid boxes of every room, and the places that are closed to them.</summary>
        public List<NavMeshBuildSource> NavSources(out Bounds box)
        {
            var list = new List<NavMeshBuildSource>();
            foreach (var f in root.GetComponentsInChildren<MeshFilter>(false))
            {
                if ((1 << f.gameObject.layer & 35072) != 0 && f.sharedMesh != null && f.sharedMesh.isReadable)
                {
                    list.Add(new NavMeshBuildSource { shape = NavMeshBuildSourceShape.Mesh, sourceObject = f.sharedMesh, transform = f.transform.localToWorldMatrix, area = 0 });
                }
            }
            foreach (var v in root.GetComponentsInChildren<NavMeshModifierVolume>(false))
            {
                list.Add(new NavMeshBuildSource { shape = NavMeshBuildSourceShape.ModifierBox, transform = Matrix4x4.TRS(v.transform.TransformPoint(v.center), v.transform.rotation, Vector3.one), size = v.size, area = v.area });
            }
            box = bounds;
            box.Expand(4f);
            return list;
        }

        public Transform DebugExit(int i) => exits[i % exits.Count].at;

        /// <summary>Test: what the air really is for the camera in here, after everything else in the game has had its say.</summary>
        public string DebugAir()
        {
            var sor = StartOfRound.Instance;
            var stack = HDCamera.GetOrCreate(sor.activeCamera).volumeStack;
            var f = stack.GetComponent<Fog>();
            var e = stack.GetComponent<Exposure>();
            var c = stack.GetComponent<ColorAdjustments>();
            var i = stack.GetComponent<IndirectLightingController>();
            return $"fog {f.enabled.value} {f.colorMode.value} {f.color.value} clear {f.meanFreePath.value:0} base {f.baseHeight.value:0}..{f.maximumHeight.value:0} volumetric {f.enableVolumetricFog.value} {f.albedo.value} aniso {f.anisotropy.value:0.0}, exposure {e.mode.value} {e.fixedExposure.value:0.0} comp {e.compensation.value:0.0}, post {c.postExposure.value:0.00} contrast {c.contrast.value:0} sat {c.saturation.value:0}, indirect {i.indirectDiffuseLightingMultiplier.value:0.00}, room {here?.name} mood {here?.ambient:0.00} {here?.clear:0} {here?.air}";
        }

        public string Debug() => ready
            ? $"room {here?.name ?? "-"}, {seen.Count} of {rooms.Count} rooms drawn, {near.Sum(r => r.lamps.Count(l => l.on))} lamps lit of {rooms.Sum(r => r.lamps.Count)}, {visits} looks, {lastSpent:0.00} ms"
            : making ? "being built" : "not built";
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DunGen;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BowserMod.World
{
    /// <summary>
    /// Passages that join doors which would stay barred, so a place has rings and not only a way there and back. The game's
    /// generator can only join two doors that happen to stand on the same spot; here a corridor with corners is laid between them.
    /// Everything follows from the rooms' places, so every client builds the same without a word over the network.
    /// Shared with the Unity project (tools/unity.sh copies it): the test over many days builds the same passages.
    /// </summary>
    public static class DunLinks
    {
        /// <summary>What a passage is made of. The pieces hang (switched off) under an object in the first room of the place.</summary>
        public class Kit
        {
            /// <summary>Outer half width; the corner piece is a square of twice this. Height of the free box above and below the floor.</summary>
            public float half = 2.1f, above = 4.3f, below = 0.5f;
            /// <summary>Length of the end piece and of an ordinary straight piece.</summary>
            public float end = 0.35f, piece = 3.6f;
            /// <summary>Height and length of the piece "Climb", which joins doors of two levels. 0: only doors on one level.</summary>
            public float climb, climbLength;
            /// <summary>Only passages that change the level.</summary>
            public bool onlyClimb;
            public Transform parts;
            /// <summary>The same pieces in another look, for every other passage.</summary>
            public Transform second;
            /// <summary>The look of the pieces, by the passage they are for (null: "parts").</summary>
            public Func<Route, Transform> pick;
            public string name = "Link";
            /// <summary>At most this many, this long (metres), and only where the walk around is at least this many rooms.</summary>
            public int most = 4, gain = 4;
            public float longest = 60f;
            /// <summary>The straight way may not get shorter than this many rooms.</summary>
            public int leastWay = 6;
            /// <summary>Doors a passage may start at.</summary>
            public Func<Doorway, bool> fits = d => true;
        }

        public class Route
        {
            public Doorway a, b;
            public List<Vector3> points;
            public float length;
            /// <summary>How much higher the second door lies. The points are all on the level of the first.</summary>
            public float rise;
            public int gain;
        }

        private const float Turn = 5f;

        public static List<Route> Build(Dungeon d, Kit kit)
        {
            var made = new List<Route>();
            foreach (var _ in Work(d, kit, made))
            {
            }
            return made;
        }

        /// <summary>The same work in small pieces, for whoever has to do it while the game goes on.</summary>
        private static IEnumerable<int> Work(Dungeon d, Kit kit, List<Route> made)
        {
            var blocked = d.AllTiles.Select(t => t.Bounds).ToList();
            var routes = new List<Route>();
            foreach (var some in Routes(d, kit, blocked))
            {
                routes.AddRange(some);
                yield return 0;
            }
            while (made.Count < kit.most)
            {
                var best = Best(d, kit, routes);
                if (best == null)
                {
                    break;
                }
                yield return 1;
                int old = blocked.Count;
                var usual = kit.parts;
                kit.parts = kit.pick != null ? kit.pick(best) : kit.second != null && made.Count % 2 == 1 ? kit.second : usual;
                Lay(d, kit, best, made.Count, blocked);
                kit.parts = usual;
                made.Add(best);
                yield return 2;
                // a new passage only takes room away: the other ways stay the shortest ones, unless it stands on them
                routes.RemoveAll(r => r.a == best.a || r.b == best.a || r.a == best.b || r.b == best.b);
                var cut = routes.Where(r => Crosses(r, kit, blocked, old)).ToList();
                routes.RemoveAll(cut.Contains);
                foreach (var g in cut.GroupBy(r => (r.a, r.rise)))
                {
                    routes.AddRange(Search(g.Key.a, g.Select(r => r.b).ToList(), kit, blocked, g.Key.rise));
                    yield return 3;
                }
            }
        }

        /// <summary>The hospital: one set of pieces for the wards, one for the cellar. The spare pieces go when it is done.</summary>
        public static int Hospital(Dungeon d, int mostUp = 8, int mostLow = 5, int gain = 3, float longest = 58f, int stairs = 3)
        {
            var first = d.MainPathTiles[0].transform;
            var steps = first.Find("WD_LinksUp");
            // service stairs from floor to floor come first: they need the longest free stretch
            int n = steps == null || steps.Find("Climb") == null ? 0 : Build(d, new Kit { parts = steps, name = "PassageStair", most = stairs, gain = gain + 1, longest = longest, leastWay = 5, climb = Storey, climbLength = 14.4f, onlyClimb = true }).Count;
            var second = first.Find("WD_LinksOld");
            foreach (var name in new[] { "WD_LinksUp", "WD_LinksLow" })
            {
                var parts = first.Find(name);
                if (parts == null)
                {
                    continue;
                }
                bool up = name == "WD_LinksUp";
                n += Build(d, new Kit { parts = parts, second = up ? second : null, name = up ? "Passage" : "PassageLow", most = up ? mostUp : mostLow, gain = gain, longest = longest, leastWay = 5, fits = w => w.transform.position.y > first.position.y - 3f == up }).Count;
                Object.DestroyImmediate(parts.gameObject);
            }
            if (second != null)
            {
                Object.DestroyImmediate(second.gameObject);
            }
            return n;
        }

        /// <summary>From one floor of the hospital to the next.</summary>
        private const float Storey = 7.8f;

        /// <summary>The caves of Halcyon: tunnels between the dry doors. Doors under water stay as the generator leaves them.</summary>
        public static int Caves(Dungeon d, int most = 20, int gain = 2, float longest = 105f, int stairs = 4)
        {
            var parts = d.MainPathTiles[0].transform.Find("DP_Links");
            if (parts == null)
            {
                return 0;
            }
            Kit Of(int count, bool climbing) => new Kit { parts = parts, name = "Tunnel", half = 2.9f, above = 5f, below = 2.1f, end = 1.7f, piece = 5f, most = count, gain = gain, longest = longest, leastWay = 6, onlyClimb = climbing, climb = 6f, climbLength = 15f, fits = w => w.Socket != null && w.Socket.name == "DeepDry" };
            // the ways between the levels first, they need the most room
            int n = Build(d, Of(stairs, true)).Count + Build(d, Of(most, false)).Count;
            Object.DestroyImmediate(parts.gameObject);
            return n;
        }

        /// <summary>The city under the wells: vaulted passages, and flights of steps between the levels.</summary>
        public static int Ruins(Dungeon d, int most = 14, int gain = 3, float longest = 80f, int stairs = 3)
        {
            var parts = d.MainPathTiles[0].transform.Find("CR_Links");
            if (parts == null)
            {
                return 0;
            }
            Kit Of(int count, bool climbing) => new Kit { parts = parts, name = "Tunnel", half = 2.5f, above = 4.9f, below = 0.7f, end = 1f, piece = 4f, most = count, gain = gain, longest = longest, leastWay = 6, onlyClimb = climbing, climb = 6f, climbLength = 15f };
            int n = Build(d, Of(stairs, true)).Count + Build(d, Of(most, false)).Count;
            Object.DestroyImmediate(parts.gameObject);
            return n;
        }

        /// <summary>
        /// The pit of the lava moon: brick between the doors of the keep, burnt rock on the level of the fire, flesh at the bottom. A few stairs
        /// lead back up, or one could never leave.
        /// </summary>
        public static int Pit(Dungeon d) => Levels(d, new[] { "CR_Links", "CR_LinksFire", "CR_LinksLife" }, -3f, -9f);

        /// <summary>The pipes: concrete between the doors of the pumping station, round iron on the level of the pipes, wet concrete at the bottom.</summary>
        public static int Sump(Dungeon d) => Levels(d, new[] { "CR_Links", "CR_LinksPipe", "CR_LinksDeep" }, -3f, -15f);

        /// <summary>
        /// The ship: round lights between the doors of its own rooms, a marble vault under the halls, grown tunnels between the Cloisters.
        /// Its rooms have doors a storey apart, so the depth does not tell where one is; the rooms do.
        /// </summary>
        public static int Ark(Dungeon d) => Levels(d, new[] { "CR_Links", "CR_LinksHall", "CR_LinksDeep" }, 0f, 0f, which: r => Mathf.Max(ArkLevel(r.a), ArkLevel(r.b)));

        private static readonly string[] ArkShip = { "Console", "Round", "Lounge", "Wardrobe", "Study", "Workshop", "Pool", "SpiralLib" };
        private static readonly string[] ArkHalls = { "Palace", "Throne", "BookVoid", "Council", "Marble", "StatueGallery", "Orrery", "ClockHall", "Scriptorium", "Vestry", "GrandStair" };

        /// <summary>The Backrooms: the yellow corridor, tiles between the pools, concrete where nobody painted the walls.</summary>
        public static int Back(Dungeon d)
        {
            var made = new List<Route>();
            foreach (var _ in BackWork(d, made))
            {
            }
            return made.Count;
        }

        /// <summary>The Backrooms are laid while people are playing: in small pieces.</summary>
        public static IEnumerable<int> BackWork(Dungeon d, List<Route> made) => LevelWork(d, made, new[] { "CR_Links", "CR_LinksTile", "CR_LinksConcrete" }, 0f, 0f, which: r => Mathf.Max(BackLook(r.a.Tile.name), BackLook(r.b.Tile.name)));

        private static readonly string[] BackPools = { "PoolHall", "PoolKnot", "GreenTunnel", "GreenStairs", "StairWater", "Slides" };

        private static int BackLook(string room) => BackPools.Any(room.StartsWith) ? 1 : room.StartsWith("Balconies") || room.StartsWith("RailTunnel") ? 2 : 0;

        /// <summary>0 ship, 1 halls, 2 Cloisters.</summary>
        public static int ArkLevel(string room) => ArkShip.Any(room.StartsWith) ? 0 : ArkHalls.Any(room.StartsWith) ? 1 : 2;

        private static int ArkLevel(Doorway w)
        {
            // the two rooms with the stairs belong to both
            bool foot = (w.Tile.name.StartsWith("SpiralLib") || w.Tile.name.StartsWith("GrandStair")) && w.Tile.transform.InverseTransformPoint(w.transform.position).y < -3f;
            return ArkLevel(w.Tile.name) + (foot ? 1 : 0);
        }

        /// <summary>Three looks from the top to the bottom. under, deep: where the second and the third begin, measured from the first room.</summary>
        private static int Levels(Dungeon d, string[] names, float under, float deep, int most = 14, int gain = 3, float longest = 80f, int stairs = 3, System.Func<Route, int> which = null)
        {
            var made = new List<Route>();
            foreach (var _ in LevelWork(d, made, names, under, deep, most, gain, longest, stairs, which))
            {
            }
            return made.Count;
        }

        private static IEnumerable<int> LevelWork(Dungeon d, List<Route> made, string[] names, float under, float deep, int most = 14, int gain = 3, float longest = 80f, int stairs = 3, System.Func<Route, int> which = null)
        {
            var first = d.MainPathTiles[0].transform;
            var looks = names.Select(n => first.Find(n)).ToArray();
            if (looks.Any(l => l == null))
            {
                yield break;
            }
            float top = first.position.y;
            Transform Look(Route r)
            {
                if (which != null)
                {
                    return looks[which(r)];
                }
                float y = Mathf.Max(r.a.transform.position.y, r.b.transform.position.y) - top;
                return looks[y > under ? 0 : y > deep ? 1 : 2];
            }
            Kit Of(int count, bool climbing) => new Kit { parts = looks[0], pick = Look, name = "Tunnel", half = 2.5f, above = 4.9f, below = 0.7f, end = 1f, piece = 4f, most = count, gain = gain, longest = longest, leastWay = 6, onlyClimb = climbing, climb = 6f, climbLength = 15f };
            foreach (bool climbing in new[] { true, false })
            {
                var part = new List<Route>();
                foreach (int step in Work(d, Of(climbing ? stairs : most, climbing), part))
                {
                    yield return step;
                }
                made.AddRange(part);
            }
            foreach (var l in looks)
            {
                Object.DestroyImmediate(l.gameObject);
            }
        }

        // ------------------------------------------------------------------ which doors, which way

        /// <summary>The shortest way between any two doors that are worth joining, one door after the other.</summary>
        private static IEnumerable<IEnumerable<Route>> Routes(Dungeon d, Kit kit, List<Bounds> blocked)
        {
            var doors = d.AllTiles.SelectMany(t => t.UnusedDoorways).Where(kit.fits).ToList();
            for (int i = 0; i < doors.Count; i++)
            {
                var others = new List<(Doorway w, float rise)>();
                for (int j = i + 1; j < doors.Count; j++)
                {
                    float up = doors[j].transform.position.y - doors[i].transform.position.y, rise = Mathf.Abs(up) < 0.05f ? 0f : Mathf.Sign(up) * kit.climb;
                    if (doors[j].Tile != doors[i].Tile && Mathf.Abs(up - rise) < 0.05f && Flat(doors[i], doors[j]) < kit.longest && DunLayout.Way(doors[i].Tile, doors[j].Tile).Count >= kit.gain)
                    {
                        others.Add((doors[j], rise));
                    }
                }
                foreach (var g in others.Where(o => !kit.onlyClimb || o.rise != 0f).GroupBy(o => o.rise))
                {
                    yield return Search(doors[i], g.Select(o => o.w).ToList(), kit, blocked, g.Key);
                }
            }
        }

        private static bool Crosses(Route r, Kit kit, List<Bounds> blocked, int from)
        {
            float y = r.points[0].y + Mathf.Min(r.rise, 0f), top = y + Mathf.Abs(r.rise) + kit.above;
            for (int n = from; n < blocked.Count; n++)
            {
                var b = blocked[n];
                if (b.max.y < y - kit.below + 0.05f || b.min.y > top - 0.05f)
                {
                    continue;
                }
                for (int i = 0; i + 1 < r.points.Count; i++)
                {
                    Vector3 p = Vector3.Min(r.points[i], r.points[i + 1]), q = Vector3.Max(r.points[i], r.points[i + 1]);
                    if (b.max.x > p.x - kit.half && b.min.x < q.x + kit.half && b.max.z > p.z - kit.half && b.min.z < q.z + kit.half)
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private static Route Best(Dungeon d, Kit kit, List<Route> routes)
        {
            var now = DunLayout.Of(d);
            Route best = null;
            float top = 0f;
            foreach (var r in routes)
            {
                r.gain = DunLayout.Way(r.a.Tile, r.b.Tile).Count;
            }
            // the most promising first, so that most of the others need no closer look
            float Hope(Route r) => 4f + r.gain - 0.12f * r.length;
            foreach (var r in routes.Where(r => r.gain >= kit.gain).OrderByDescending(Hope))
            {
                if (Hope(r) + 4f * now.forced + 3f <= top)
                {
                    break;
                }
                // as if it were there already: what does it do to the way through?
                r.a.Tile.UsedDoorways.Add(r.a);
                r.b.Tile.UsedDoorways.Add(r.b);
                Connect(r.a, r.b);
                var then = DunLayout.Of(d);
                Connect(r.a, null);
                Connect(r.b, null);
                r.a.Tile.UsedDoorways.Remove(r.a);
                r.b.Tile.UsedDoorways.Remove(r.b);
                if (then.way < Mathf.Min(kit.leastWay, now.way))
                {
                    continue;
                }
                float worth = Hope(r) + 4f * (now.forced - then.forced) + 1.5f * (now.dead - then.dead);
                if (worth > top + 0.001f)
                {
                    top = worth;
                    best = r;
                }
            }
            return best;
        }

        private static float Flat(Doorway a, Doorway b)
        {
            var v = a.transform.position - b.transform.position;
            return Mathf.Abs(v.x) + Mathf.Abs(v.z);
        }

        private static readonly Vector3[] Dirs = { Vector3.forward, Vector3.right, Vector3.back, Vector3.left };

        private static int DirOf(Vector3 f) => Mathf.Abs(f.z) > Mathf.Abs(f.x) ? (f.z > 0f ? 0 : 2) : (f.x > 0f ? 1 : 3);

        private struct State
        {
            public int x, z, dir, from, age;
            public float cost;
        }

        /// <summary>
        /// Shortest ways with square corners from one door to each of the others. The corners can only lie on lines that touch
        /// something: in front of a door, or just clear of a room.
        /// </summary>
        private static IEnumerable<Route> Search(Doorway a, List<Doorway> to, Kit kit, List<Bounds> blocked, float rise)
        {
            var found = new List<Route>();
            if (to.Count == 0)
            {
                return found;
            }
            float c = kit.half, stub = c + kit.end, y = a.transform.position.y;
            var level = blocked.Where(b => b.max.y > y + Mathf.Min(rise, 0f) - kit.below + 0.05f && b.min.y < y + Mathf.Max(rise, 0f) + kit.above - 0.05f && Near(b, a.transform.position, kit.longest)).ToList();
            var xs = new List<float>();
            var zs = new List<float>();
            void Door(Doorway w)
            {
                var p = w.transform.position + Dirs[DirOf(w.transform.forward)] * stub;
                xs.Add(p.x);
                zs.Add(p.z);
            }
            Door(a);
            to.ForEach(Door);
            foreach (var b in level)
            {
                xs.Add(b.min.x - c - 0.06f);
                xs.Add(b.max.x + c + 0.06f);
                zs.Add(b.min.z - c - 0.06f);
                zs.Add(b.max.z + c + 0.06f);
            }
            xs = Lines(xs);
            zs = Lines(zs);

            bool Free(Vector3 p, Vector3 q)
            {
                float x0 = Mathf.Min(p.x, q.x), x1 = Mathf.Max(p.x, q.x), z0 = Mathf.Min(p.z, q.z), z1 = Mathf.Max(p.z, q.z);
                foreach (var b in level)
                {
                    if (b.max.x > x0 + 0.03f && b.min.x < x1 - 0.03f && b.max.z > z0 + 0.03f && b.min.z < z1 - 0.03f)
                    {
                        return false;
                    }
                }
                return true;
            }
            // a leg from corner to corner, with the squares of both corners
            bool Leg(Vector3 p, Vector3 q) => Free(Vector3.Min(p, q) - new Vector3(c, 0f, c), Vector3.Max(p, q) + new Vector3(c, 0f, c));

            // a heap: the cheapest first, of equal ones the older
            var open = new List<State>();
            int born = 0;
            bool Less(State p, State q) => p.cost < q.cost || p.cost == q.cost && p.age < q.age;
            void Push(State s)
            {
                s.age = born++;
                open.Add(s);
                for (int i = open.Count - 1; i > 0 && Less(open[i], open[(i - 1) / 2]); i = (i - 1) / 2)
                {
                    (open[i], open[(i - 1) / 2]) = (open[(i - 1) / 2], open[i]);
                }
            }
            State Pop()
            {
                var s = open[0];
                open[0] = open[open.Count - 1];
                open.RemoveAt(open.Count - 1);
                for (int i = 0; ;)
                {
                    int l = 2 * i + 1, m = i;
                    if (l < open.Count && Less(open[l], open[m]))
                    {
                        m = l;
                    }
                    if (l + 1 < open.Count && Less(open[l + 1], open[m]))
                    {
                        m = l + 1;
                    }
                    if (m == i)
                    {
                        return s;
                    }
                    (open[i], open[m]) = (open[m], open[i]);
                    i = m;
                }
            }
            var done = new Dictionary<(int, int, int), int>();
            var all = new List<State>();
            int first = DirOf(a.transform.forward);
            var foot = a.transform.position;
            var side = Dirs[(first + 1) % 4] * c;
            void Go(Vector3 p, int dir, int from, float cost, float least)
            {
                // every corner on this line, as far as the way is free
                bool alongZ = dir % 2 == 0;
                var line = alongZ ? zs : xs;
                int other = Index(alongZ ? xs : zs, alongZ ? p.x : p.z);
                float at = alongZ ? p.z : p.x, sign = dir == 0 || dir == 1 ? 1f : -1f;
                for (int n = 0; n < line.Count; n++)
                {
                    int i = sign > 0f ? n : line.Count - 1 - n;
                    float l = (line[i] - at) * sign;
                    if (l < least - 0.001f)
                    {
                        continue;
                    }
                    if (cost + l > kit.longest)
                    {
                        break;
                    }
                    var q = p + Dirs[dir] * l;
                    bool ok = from < 0 ? Free(Vector3.Min(foot - side, Vector3.Min(foot + side, q - Dirs[(dir + 1) % 4] * c)), Vector3.Max(foot - side, Vector3.Max(foot + side, q + Dirs[(dir + 1) % 4] * c))) && Leg(q, q) : Leg(p, q);
                    if (!ok)
                    {
                        break;
                    }
                    int ix = alongZ ? other : i, iz = alongZ ? i : other;
                    if (ix < 0 || iz < 0)
                    {
                        break;
                    }
                    Push(new State { x = ix, z = iz, dir = dir, from = from, cost = cost + l + Turn });
                }
            }
            var goals = to.ToDictionary(w => w, w => float.MaxValue);
            var ends = new Dictionary<Doorway, int>();
            Go(foot, first, -1, 0f, stub);
            // no corner at all: the two doors look at each other
            foreach (var w in to)
            {
                var v = w.transform.position - foot;
                if (DirOf(w.transform.forward) == (first + 2) % 4 && Vector3.Dot(v, Dirs[first]) > 2f * kit.end + 0.5f && Mathf.Abs(Vector3.Dot(v, Dirs[(first + 1) % 4])) < 0.02f && Free(Vector3.Min(foot - side, Vector3.Min(foot + side, w.transform.position - side)), Vector3.Max(foot + side, Vector3.Max(foot - side, Vector3.Max(w.transform.position + side, w.transform.position - side)))))
                {
                    goals[w] = Vector3.Dot(v, Dirs[first]);
                    ends[w] = -1;
                }
            }
            while (open.Count > 0)
            {
                var s = Pop();
                if (done.ContainsKey((s.x, s.z, s.dir)))
                {
                    continue;
                }
                int me = all.Count;
                all.Add(s);
                done[(s.x, s.z, s.dir)] = me;
                var p = new Vector3(xs[s.x], y, zs[s.z]);
                for (int turn = 1; turn <= 3; turn += 2)
                {
                    int dir = (s.dir + turn) % 4;
                    foreach (var w in to)
                    {
                        var v = w.transform.position - p;
                        float l = Vector3.Dot(v, Dirs[dir]);
                        if (DirOf(w.transform.forward) != (dir + 2) % 4 || l < stub - 0.001f || Mathf.Abs(Vector3.Dot(v, Dirs[(dir + 1) % 4])) > 0.02f || s.cost + l >= goals[w] || s.cost + l > kit.longest)
                        {
                            continue;
                        }
                        var edge = Dirs[(dir + 1) % 4] * c;
                        if (Leg(p, p) && Free(Vector3.Min(p - edge, Vector3.Min(p + edge, w.transform.position - edge)), Vector3.Max(p + edge, Vector3.Max(p - edge, Vector3.Max(w.transform.position + edge, w.transform.position - edge)))))
                        {
                            goals[w] = s.cost + l;
                            ends[w] = me;
                        }
                    }
                    Go(p, dir, me, s.cost, 2f * c);
                }
            }
            foreach (var w in to)
            {
                if (!ends.TryGetValue(w, out int e))
                {
                    continue;
                }
                var way = new List<Vector3> { new Vector3(w.transform.position.x, y, w.transform.position.z) };
                for (; e >= 0; e = all[e].from)
                {
                    way.Add(new Vector3(xs[all[e].x], y, zs[all[e].z]));
                }
                way.Add(foot);
                way.Reverse();
                if (Tangled(way, c) || rise != 0f && Hill(way, kit) < 0)
                {
                    continue;
                }
                found.Add(new Route { a = a, b = w, points = way, length = goals[w], rise = rise });
            }
            return found;
        }

        /// <summary>The leg of a way that has the most room for the climb, or -1.</summary>
        private static int Hill(List<Vector3> way, Kit kit)
        {
            int best = -1;
            float most = kit.climbLength;
            for (int i = 0; i + 1 < way.Count; i++)
            {
                float l = (way[i + 1] - way[i]).magnitude - (i > 0 ? kit.half : kit.end) - (i + 2 < way.Count ? kit.half : kit.end);
                if (l >= most)
                {
                    most = l;
                    best = i;
                }
            }
            return best;
        }

        /// <summary>A way that runs over itself (a loop to get half a metre to the side).</summary>
        private static bool Tangled(List<Vector3> way, float c)
        {
            for (int i = 0; i + 1 < way.Count; i++)
            {
                for (int j = i + 2; j + 1 < way.Count; j++)
                {
                    Vector3 a = Vector3.Min(way[i], way[i + 1]), b = Vector3.Max(way[i], way[i + 1]), p = Vector3.Min(way[j], way[j + 1]), q = Vector3.Max(way[j], way[j + 1]);
                    if (a.x - c < q.x + c - 0.03f && b.x + c > p.x - c + 0.03f && a.z - c < q.z + c - 0.03f && b.z + c > p.z - c + 0.03f && !Beside(a, b, p, q, c))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        /// <summary>Two legs that run next to each other, wall to wall: their corner squares touch, nothing more.</summary>
        private static bool Beside(Vector3 a, Vector3 b, Vector3 p, Vector3 q, float c) => p.x - b.x >= 2f * c - 0.03f || a.x - q.x >= 2f * c - 0.03f || p.z - b.z >= 2f * c - 0.03f || a.z - q.z >= 2f * c - 0.03f;

        private static bool Near(Bounds b, Vector3 p, float far) => b.min.x < p.x + far && b.max.x > p.x - far && b.min.z < p.z + far && b.max.z > p.z - far;

        private static List<float> Lines(List<float> v)
        {
            v.Sort();
            var l = new List<float>();
            foreach (float x in v)
            {
                if (l.Count == 0 || x - l[l.Count - 1] > 0.004f)
                {
                    l.Add(x);
                }
            }
            return l;
        }

        private static int Index(List<float> l, float v)
        {
            for (int i = 0; i < l.Count; i++)
            {
                if (Mathf.Abs(l[i] - v) < 0.01f)
                {
                    return i;
                }
            }
            return -1;
        }

        // ------------------------------------------------------------------ laying it

        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static void Set(object o, string property, object value) => o.GetType().GetProperty(property, Any).SetValue(o, value, null);

        private static List<T> Inner<T>(Dungeon d, string field) => (List<T>)typeof(Dungeon).GetField(field, Any).GetValue(d);

        private static void Connect(Doorway a, Doorway b)
        {
            Set(a, "ConnectedDoorway", b);
            if (b != null)
            {
                Set(b, "ConnectedDoorway", a);
            }
        }

        /// <summary>No straight piece shorter than this.</summary>
        private const float Least = 1f;

        /// <summary>One room per straight leg, with the corner at its end: so the box of a room never covers another room.</summary>
        private static void Lay(Dungeon d, Kit kit, Route r, int number, List<Bounds> blocked)
        {
            var p = r.points;
            Doorway last = null;
            int branch = 1000 + number, hill = r.rise != 0f ? Hill(p, kit) : -1;
            for (int i = 0; i + 1 < p.Count; i++)
            {
                bool corner = i + 2 < p.Count;
                var dir = (p[i + 1] - p[i]).normalized;
                var from = p[i] + (i > 0 ? dir * kit.half : Vector3.zero) + Vector3.up * (hill >= 0 && i > hill ? r.rise : 0f);
                // height of this leg's far end above its beginning
                float rise = i == hill ? r.rise : 0f;
                float length = Vector3.Dot(p[i + 1] - p[i], dir) - (i > 0 ? kit.half : 0f) - (corner ? kit.half : 0f), whole = length + (corner ? 2f * kit.half : 0f);
                var go = new GameObject(kit.name + "(Clone)");
                go.transform.SetParent(d.transform, false);
                go.transform.SetPositionAndRotation(from, Quaternion.LookRotation(dir));
                float at = 0f, stop = length;
                // A straight piece squeezed into a hand's breadth is an ugly ring, and shots slip through its folds. So a small rest goes into
                // the pieces beside it.
                int ends = (i == 0 ? 1 : 0) + (corner ? 0 : 1);
                float rest = length - ends * kit.end - (i == hill ? kit.climbLength : 0f), ease = 1f, slope = 1f;
                if (rest > 0f && rest < Least)
                {
                    if (i == hill)
                    {
                        slope = (kit.climbLength + rest) / kit.climbLength;
                    }
                    else if (ends > 0 && rest < ends * kit.end)
                    {
                        ease = 1f + rest / (ends * kit.end);
                    }
                }
                if (i == 0)
                {
                    Put(kit, "End", go.transform, Vector3.zero, 0f, ease);
                    at = kit.end * ease;
                }
                if (!corner)
                {
                    Put(kit, "End", go.transform, new Vector3(0f, rise, length), 180f, ease);
                    stop -= kit.end * ease;
                }
                if (i == hill)
                {
                    float climb = kit.climbLength * slope, spare = stop - at - climb, a = at + (spare < 2f * Least ? 0f : spare / 2f), b = a + climb;
                    Straight(kit, go.transform, at, a, 0f, from);
                    // the piece climbs: downhill it is laid from the other end
                    Put(kit, "Climb", go.transform, rise > 0f ? new Vector3(0f, 0f, a) : new Vector3(0f, rise, b), rise > 0f ? 0f : 180f, slope);
                    Straight(kit, go.transform, b, stop, rise, from + Vector3.one);
                }
                else
                {
                    Straight(kit, go.transform, at, stop, 0f, from);
                }
                var way = Vector3.forward;
                var out_ = new Vector3(0f, rise, whole);
                if (corner)
                {
                    bool right = Vector3.Dot(Vector3.Cross(Vector3.up, dir), p[i + 2] - p[i + 1]) > 0f;
                    // the corner piece joins its south and east sides; turned by 90 degrees about its middle: south and west
                    var q = right ? 0f : 90f;
                    Put(kit, "Corner", go.transform, new Vector3(0f, rise, length + kit.half) - Quaternion.Euler(0f, q, 0f) * new Vector3(0f, 0f, kit.half), q, 1f);
                    way = right ? Vector3.right : Vector3.left;
                    out_ = new Vector3(right ? kit.half : -kit.half, rise, length + kit.half);
                }
                var tile = go.AddComponent<Tile>();
                tile.OverrideAutomaticTileBounds = true;
                var box = new Bounds();
                box.SetMinMax(new Vector3(-kit.half, Mathf.Min(rise, 0f) - kit.below, 0f), new Vector3(kit.half, Mathf.Max(rise, 0f) + kit.above, whole));
                tile.TileBoundsOverride = box;
                var place = new TilePlacementData();
                Set(tile, "Placement", place);
                Set(tile, "Dungeon", d);
                Set(place, "PlacementParameters", new TilePlacementParameters());
                Set(place, "BranchId", branch);
                Set(place, "BranchDepth", i);
                Set(place, "PathDepth", r.a.Tile.Placement.PathDepth);
                tile.RecalculateBounds();
                place.SetPositionAndRotation(go.transform.position, go.transform.rotation);
                var enter = Way(tile, Vector3.zero, Vector3.back);
                var leave = Way(tile, out_, way);
                Inner<Tile>(d, "allTiles").Add(tile);
                Inner<Tile>(d, "branchPathTiles").Add(tile);
                blocked.Add(tile.Bounds);
                Join(d, i == 0 ? r.a : last, enter);
                last = leave;
            }
            Join(d, last, r.b);
        }

        private static void Join(Dungeon d, Doorway a, Doorway b)
        {
            foreach (var w in new[] { a, b })
            {
                if (w.Tile.UnusedDoorways.Remove(w))
                {
                    foreach (var o in w.BlockerSceneObjects)
                    {
                        if (o != null)
                        {
                            o.SetActive(false);
                        }
                    }
                }
                w.Tile.UsedDoorways.Add(w);
            }
            Connect(a, b);
            Inner<DoorwayConnection>(d, "connections").Add(new DoorwayConnection(a, b));
        }

        private static Doorway Way(Tile t, Vector3 at, Vector3 dir)
        {
            var g = new GameObject("DoorwayLink");
            g.transform.SetParent(t.transform, false);
            g.transform.localPosition = at;
            g.transform.localRotation = Quaternion.LookRotation(dir);
            var w = g.AddComponent<Doorway>();
            Set(w, "Tile", t);
            Set(w, "Dungeon", t.Dungeon);
            t.AllDoorways.Add(w);
            return w;
        }

        /// <summary>Straight pieces between two marks, all stretched a little so they fit. The plain one where the stretch would show.</summary>
        private static void Straight(Kit kit, Transform to, float from, float till, float y, Vector3 seed)
        {
            float l = till - from;
            if (l < 0.02f)
            {
                return;
            }
            int n = Mathf.Max(1, Mathf.RoundToInt(l / kit.piece));
            float s = l / (n * kit.piece);
            var kinds = new List<Transform>();
            foreach (Transform c in kit.parts)
            {
                if (c.name.StartsWith("Straight"))
                {
                    kinds.Add(c);
                }
            }
            int h = Mathf.Abs(Mathf.RoundToInt(seed.x * 3f) * 31 + Mathf.RoundToInt(seed.z * 3f) * 17);
            for (int i = 0; i < n; i++)
            {
                // number 0 is the plain one
                int k = s < 0.8f || s > 1.25f || kinds.Count < 2 ? 0 : 1 + (h + i) % (kinds.Count - 1);
                Put(kit, kinds[k].name, to, new Vector3(0f, y, from + i * s * kit.piece), 0f, s);
            }
        }

        private static void Put(Kit kit, string part, Transform to, Vector3 at, float yaw, float stretch)
        {
            var g = Object.Instantiate(kit.parts.Find(part).gameObject, to);
            g.name = part;
            g.transform.localPosition = at;
            g.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            g.transform.localScale = new Vector3(1f, 1f, stretch);
            g.SetActive(true);
        }
    }
}

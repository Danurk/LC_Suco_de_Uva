using System;
using System.Collections.Generic;
using System.Linq;
using DunGen;
using DunGen.Graph;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BowserMod.World
{
    /// <summary>
    /// The plan of a place is drawn anew every day: which hall one comes in by, where the way changes the floor and in which
    /// direction, where the machines stand, what lies at the end. The generator's own plan (a DungeonFlow) is always the same line
    /// of rooms, and after a few days everybody knows it by heart.
    /// The flow that comes with the bundle is only the box of parts: every kind of stretch and every kind of fixed room is in it once.
    /// Everything follows from the seed of the day, so every client draws the same. Shared with the Unity project (tools/unity.sh).
    /// </summary>
    public static class DunRoutes
    {
        /// <summary>What a flow brings along, by name.</summary>
        private class Parts
        {
            public readonly Dictionary<string, DungeonArchetype> lines = new Dictionary<string, DungeonArchetype>();
            public readonly Dictionary<string, TileSet> rooms = new Dictionary<string, TileSet>();
        }

        private static readonly Dictionary<string, Parts> known = new Dictionary<string, Parts>();

        /// <summary>The parts, read before anything was changed. A flow that was loaded again brings new ones.</summary>
        private static Parts Of(DungeonFlow f)
        {
            if (known.TryGetValue(f.name, out var p) && p.lines.Values.All(a => a != null) && p.rooms.Values.All(s => s != null) && !Whole(f))
            {
                return p;
            }
            p = new Parts();
            foreach (var a in f.Lines.SelectMany(l => l.DungeonArchetypes).Where(a => a != null))
            {
                p.lines[a.name] = a;
            }
            foreach (var s in f.Nodes.SelectMany(n => n.TileSets).Where(s => s != null))
            {
                p.rooms[s.name] = s;
            }
            return known[f.name] = p;
        }

        /// <summary>As it came out of the bundle: no plan was made of it yet.</summary>
        private static bool Whole(DungeonFlow f) => f.Nodes.All(n => n.Label != Mark) && f.Lines.Count > 0;

        private const string Mark = "drawn";

        /// <summary>The flow was built anew (Unity project).</summary>
        public static void Forget() => known.Clear();

        /// <summary>Every room any plan can use (the plugin fills in the game's own objects once).</summary>
        public static IEnumerable<GameObject> Rooms(DungeonFlow f)
        {
            var p = Of(f);
            var sets = p.rooms.Values.Concat(p.lines.Values.SelectMany(a => a.TileSets.Concat(a.BranchCapTileSets).Concat(a.BranchStartTileSets))).Concat(f.TileInjectionRules.Select(r => r.TileSet));
            return sets.Where(s => s != null).SelectMany(s => s.TileWeights.Weights).Select(w => w.Value).Where(g => g != null).Distinct();
        }

        /// <summary>Last plan that was drawn, for the log.</summary>
        public static string Last { get; private set; } = "";

        /// <summary>Test: always this plan (number of the kind), -1 as drawn.</summary>
        public static int Only = -1;

        /// <summary>
        /// The hospital. Stretches start with '-', fixed rooms with '+'. One slot is one room on the way through; what hangs on the
        /// sides comes from the stretch.
        /// </summary>
        public static void Hospital(DungeonGenerator gen)
        {
            var f = gen.DungeonFlow;
            var dice = new System.Random(gen.Seed * 31 + 7);
            int Roll(int a, int b) => a + dice.Next(b - a + 1);
            var way = new List<string>();
            // ordinary rooms and rooms with many doors take turns; the station comes once, anywhere above ground
            int knots = dice.Next(2);
            bool station = false;
            void Up(int n, bool hub = false)
            {
                int at = hub && !station ? dice.Next(n) : -1;
                for (int i = 0; i < n; i++)
                {
                    if (i == at)
                    {
                        way.Add("-WardStation");
                        station = true;
                    }
                    else
                    {
                        way.Add(knots++ % 2 == 0 ? "-WardUpperKnots" : "-WardUpperRooms");
                    }
                }
            }
            void Low(int n)
            {
                for (int i = 0; i < n; i++)
                {
                    way.Add(knots++ % 2 == 0 ? "-WardLowerKnots" : "-WardLowerRooms");
                }
            }
            way.Add(dice.Next(2) == 0 ? "-WardReception" : "-WardCasualty");
            int draw = dice.Next(100), kind = Only >= 0 ? Only : draw < 28 ? 0 : draw < 54 ? 1 : draw < 78 ? 2 : 3;
            switch (kind)
            {
                case 0:
                    // down, and on under the house
                    Up(Roll(1, 4), true);
                    way.Add("+WardDown");
                    Low(Roll(1, 2));
                    way.Add("-WardPlantRooms");
                    Low(Roll(1, 3));
                    way.Add("+WardGoalLow");
                    break;
                case 1:
                    // under the house and up again in another wing
                    Up(Roll(1, 2));
                    way.Add("+WardDown");
                    Low(Roll(0, 1));
                    way.Add("-WardPlantRooms");
                    Low(1);
                    way.Add("+WardUp");
                    Up(Roll(2, 3), true);
                    way.Add("+WardGoalUp");
                    break;
                case 2:
                    // the machines stand on the ground floor today, the way leads upstairs
                    Up(Roll(1, 2));
                    way.Add("-WardPlantRooms");
                    Up(Roll(1, 2), true);
                    way.Add("+WardUp");
                    Up(Roll(2, 3), true);
                    way.Add("+WardGoalUp");
                    break;
                default:
                    // over the upper floor, down on the other side, and down once more
                    Up(Roll(1, 2));
                    way.Add("+WardUp");
                    Up(Roll(1, 2), true);
                    way.Add("+WardDown");
                    Up(1, true);
                    way.Add("+WardDown");
                    way.Add("-WardPlantRooms");
                    Low(Roll(0, 1));
                    way.Add("+WardGoalLow");
                    break;
            }
            Lay(gen, way);
            Last = $"plan {kind} of {way.Count} rooms: {string.Join(" ", way.Select(w => w.Substring(5)))}";
        }

        /// <summary>
        /// The caves of Halcyon. The hall of the fall is there every day (the ruins hang on it), the abyss on most days; where they
        /// come, how often the way changes the level and which cave it ends in is drawn.
        /// </summary>
        public static void Caves(DungeonGenerator gen)
        {
            var f = gen.DungeonFlow;
            if (!Of(f).lines.ContainsKey("DeepGrotto"))
            {
                // a bundle from before the labyrinth: it brings its own fixed plan
                Last = "the plan of the bundle";
                return;
            }
            var dice = new System.Random(gen.Seed * 37 + 11);
            int Roll(int a, int b) => a + dice.Next(b - a + 1);
            var way = new List<string>();
            int knots = dice.Next(2);
            void Some(int n)
            {
                for (int i = 0; i < n; i++)
                {
                    way.Add(knots++ % 2 == 0 ? "-DeepKnots" : "-DeepRooms");
                }
            }
            // the two great halls, in either order
            var great = new List<string> { "-DeepFall", "-DeepAbyssLine" };
            if (dice.Next(2) == 0)
            {
                great.Reverse();
            }
            void Great(int n)
            {
                way.Add(great[n]);
            }
            way.Add(dice.Next(2) == 0 ? "-DeepArrival" : "-DeepGrotto");
            int draw = dice.Next(100), kind = Only >= 0 ? Only : draw < 27 ? 0 : draw < 52 ? 1 : draw < 77 ? 2 : 3;
            switch (kind)
            {
                case 0:
                    // down to the second level, and on there
                    Some(Roll(1, 2));
                    Great(0);
                    Some(Roll(0, 1));
                    way.Add("+DeepDown");
                    Some(Roll(1, 2));
                    Great(1);
                    Some(Roll(1, 2));
                    break;
                case 1:
                    // up first, both halls lie above
                    Some(Roll(1, 2));
                    way.Add("+DeepUp");
                    Some(Roll(0, 1));
                    Great(0);
                    Some(Roll(1, 2));
                    Great(1);
                    Some(1);
                    break;
                case 2:
                    // under everything and up again somewhere else
                    Some(1);
                    way.Add("+DeepDown");
                    Some(Roll(0, 1));
                    Great(0);
                    Some(1);
                    way.Add("+DeepUp");
                    Some(1);
                    Great(1);
                    Some(Roll(0, 1));
                    break;
                default:
                    // no change of level on the way, only at its sides; no abyss today
                    Some(Roll(2, 3));
                    way.Add("-DeepFall");
                    Some(Roll(2, 3));
                    way.Add(dice.Next(2) == 0 ? "+DeepUp" : "+DeepDown");
                    Some(Roll(1, 2));
                    break;
            }
            way.Add("+DeepGoal");
            Lay(gen, way);
            Last = $"plan {kind} of {way.Count} rooms: {string.Join(" ", way.Select(w => w.Substring(5)))}";
        }

        /// <summary>
        /// The city under the wells. What somebody left running (the generator, its lamps) is there every day, and so are two of the
        /// four great places; where they come and how often the way goes up or down is drawn.
        /// </summary>
        public static void Ruins(DungeonGenerator gen)
        {
            var dice = new System.Random(gen.Seed * 41 + 13);
            int Roll(int a, int b) => a + dice.Next(b - a + 1);
            var way = new List<string>();
            int knots = dice.Next(2);
            void Some(int n)
            {
                for (int i = 0; i < n; i++)
                {
                    way.Add(knots++ % 2 == 0 ? "-CryptKnots" : "-CryptRooms");
                }
            }
            var great = new List<string> { "-CryptVoid", "-CryptCourt", "-CryptCisternLine", "-CryptCenoteLine" }.OrderBy(_ => dice.Next()).ToList();
            way.Add(dice.Next(2) == 0 ? "-CryptThroat" : "-CryptRotunda");
            int draw = dice.Next(100), kind = Only >= 0 ? Only : draw < 26 ? 0 : draw < 52 ? 1 : draw < 78 ? 2 : 3;
            switch (kind)
            {
                case 0:
                    // one great place on either side of the steps
                    Some(Roll(1, 2));
                    way.Add(great[0]);
                    Some(Roll(0, 1));
                    way.Add("+CryptStep");
                    Some(1);
                    way.Add("-CryptCampRooms");
                    way.Add(great[1]);
                    Some(Roll(1, 2));
                    break;
                case 1:
                    // the lamps burn close to the entrance, behind them it is dark
                    Some(1);
                    way.Add("-CryptCampRooms");
                    Some(1);
                    way.Add("+CryptStep");
                    way.Add(great[0]);
                    Some(Roll(1, 2));
                    way.Add("+CryptStep");
                    Some(1);
                    way.Add(great[1]);
                    break;
                case 2:
                    // all on one level until the end
                    Some(Roll(1, 2));
                    way.Add(great[0]);
                    Some(1);
                    way.Add("-CryptCampRooms");
                    Some(1);
                    way.Add(great[1]);
                    Some(Roll(0, 1));
                    way.Add("+CryptStep");
                    Some(1);
                    break;
                default:
                    // steps at once
                    way.Add("+CryptStep");
                    Some(Roll(1, 2));
                    way.Add(great[0]);
                    Some(1);
                    way.Add(great[1]);
                    Some(1);
                    way.Add("-CryptCampRooms");
                    Some(Roll(0, 1));
                    break;
            }
            way.Add("+CryptGoal");
            Lay(gen, way);
            Last = $"plan {kind} of {way.Count} rooms: {string.Join(" ", way.Select(w => w.Substring(6)))}";
        }

        /// <summary>
        /// The pit of the lava moon. The way only leads down: from the keep into the fire, from the fire into what lives below it. How long it
        /// stays on every level and which of the great places it passes is drawn; one of the keep's machines or pits is there every day.
        /// </summary>
        public static void Pit(DungeonGenerator gen)
        {
            var dice = new System.Random(gen.Seed * 43 + 17);
            int Roll(int a, int b) => a + dice.Next(b - a + 1);
            var way = new List<string>();
            int knots = dice.Next(2);
            void Some(string level, int n)
            {
                for (int i = 0; i < n; i++)
                {
                    way.Add($"-Hell{level}{(knots++ % 2 == 0 ? "Knots" : "Rooms")}");
                }
            }
            List<string> Mix(params string[] names) => names.OrderBy(_ => dice.Next()).ToList();
            var keep = Mix("-HellScaleLine", "-HellFurnaceLine", "-HellChainLine", "-HellBellowsLine");
            var fire = Mix("-HellBridgeLine", "-HellCraterLine", "-HellSluiceLine", "-HellShelvesLine");
            var life = Mix("-HellNaveLine", "-HellEyeLine");
            way.Add(dice.Next(2) == 0 ? "-HellThreshold" : "-HellToll");
            int draw = dice.Next(100), kind = Only >= 0 ? Only : draw < 30 ? 0 : draw < 55 ? 1 : draw < 80 ? 2 : 3;
            switch (kind)
            {
                case 0:
                    // some of everything
                    Some("Keep", Roll(1, 2));
                    way.Add(keep[0]);
                    way.Add("+HellDown");
                    Some("Fire", 1);
                    way.Add(fire[0]);
                    Some("Fire", Roll(0, 1));
                    way.Add(fire[1]);
                    way.Add("+HellSink");
                    way.Add(life[0]);
                    Some("Life", 1);
                    break;
                case 1:
                    // most of the day passes in the keep
                    Some("Keep", 1);
                    way.Add(keep[0]);
                    Some("Keep", 1);
                    way.Add(keep[1]);
                    way.Add("+HellDown");
                    way.Add(fire[0]);
                    Some("Fire", 1);
                    way.Add("+HellSink");
                    Some("Life", 1);
                    way.Add(life[0]);
                    break;
                case 2:
                    // through the fire
                    Some("Keep", 1);
                    way.Add(keep[0]);
                    way.Add("+HellDown");
                    way.Add(fire[0]);
                    Some("Fire", 1);
                    way.Add(fire[1]);
                    Some("Fire", Roll(0, 1));
                    way.Add("+HellSink");
                    way.Add(life[0]);
                    Some("Life", 1);
                    break;
                default:
                    // down at once, and long ways at the bottom
                    way.Add(keep[0]);
                    way.Add("+HellDown");
                    Some("Fire", 1);
                    way.Add(fire[0]);
                    way.Add("+HellSink");
                    Some("Life", 1);
                    way.Add(life[0]);
                    Some("Life", 1);
                    way.Add(life[1]);
                    break;
            }
            // the last way: whoever takes the heart has to come back through these three
            way.AddRange(Mix("+HellWayPillars", "+HellWayGap", "+HellWayGate"));
            way.Add("+HellGoal");
            Lay(gen, way);
            Last = $"plan {kind} of {way.Count} rooms: {string.Join(" ", way.Select(w => w.Substring(5)))}";
        }

        /// <summary>
        /// The pipes. Down in three steps: the pumping station, the pipes under it, the halls that drowned. The fuses are somewhere in the
        /// station every day; which of the great places the way passes, and how long it stays on every level, is drawn.
        /// </summary>
        public static void Sump(DungeonGenerator gen)
        {
            var dice = new System.Random(gen.Seed * 47 + 29);
            int Roll(int a, int b) => a + dice.Next(b - a + 1);
            var way = new List<string>();
            int knots = dice.Next(2);
            void Some(string level, int n)
            {
                for (int i = 0; i < n; i++)
                {
                    way.Add($"-Sump{level}{(knots++ % 2 == 0 ? "Knots" : "Rooms")}");
                }
            }
            List<string> Mix(params string[] names) => names.OrderBy(_ => dice.Next()).ToList();
            var works = Mix("-SumpPumpLine", "-SumpFilterLine");
            var pipes = Mix("-SumpForestLine", "-SumpGorgeLine", "-SumpFanLine", "-SumpMouthsLine");
            var deep = Mix("-SumpSunkLine", "-SumpGearsLine");
            way.Add("-SumpIntake");
            int draw = dice.Next(100), kind = Only >= 0 ? Only : draw < 30 ? 0 : draw < 55 ? 1 : draw < 80 ? 2 : 3;
            switch (kind)
            {
                case 0:
                    // some of everything
                    Some("Works", 1);
                    way.Add("-SumpSwitchLine");
                    way.Add(works[0]);
                    Some("Works", Roll(0, 1));
                    way.Add("+SumpDown");
                    way.Add(pipes[0]);
                    Some("Pipe", 1);
                    way.Add(pipes[1]);
                    Some("Pipe", 1);
                    way.Add("+SumpSink");
                    Some("Deep", Roll(0, 1));
                    way.Add(deep[0]);
                    break;
                case 1:
                    // most of the day passes in the station
                    way.Add(works[0]);
                    Some("Works", 1);
                    way.Add("-SumpSwitchLine");
                    way.Add(works[1]);
                    Some("Works", 1);
                    way.Add("+SumpDown");
                    Some("Pipe", 1);
                    way.Add(pipes[0]);
                    Some("Pipe", 1);
                    way.Add("+SumpSink");
                    way.Add(deep[0]);
                    break;
                case 2:
                    // a long way through the pipes
                    Some("Works", 1);
                    way.Add("-SumpSwitchLine");
                    way.Add(works[0]);
                    way.Add("+SumpDown");
                    way.Add(pipes[0]);
                    Some("Pipe", 1);
                    way.Add(pipes[1]);
                    Some("Pipe", Roll(0, 1));
                    way.Add(pipes[2]);
                    way.Add("+SumpSink");
                    way.Add(deep[0]);
                    break;
                default:
                    // down soon, and long under water
                    Some("Works", 1);
                    way.Add("-SumpSwitchLine");
                    way.Add(works[0]);
                    way.Add("+SumpDown");
                    way.Add(pipes[0]);
                    Some("Pipe", 1);
                    way.Add(pipes[1]);
                    way.Add("+SumpSink");
                    way.Add(deep[0]);
                    Some("Deep", 1);
                    way.Add(deep[1]);
                    break;
            }
            way.Add("+SumpGoal");
            Lay(gen, way);
            Last = $"plan {kind} of {way.Count} rooms: {string.Join(" ", way.Select(w => w.Substring(5)))}";
        }

        /// <summary>
        /// The ship. White and gold rooms on top, the halls of the Capitol under them, the Cloisters at the bottom, and the star at the end.
        /// The lounge and the field of old capsules are there every day: a blue box stands in both, and one leads to the other.
        /// </summary>
        public static void Ark(DungeonGenerator gen)
        {
            var dice = new System.Random(gen.Seed * 53 + 31);
            int Roll(int a, int b) => a + dice.Next(b - a + 1);
            var way = new List<string>();
            int knots = dice.Next(2);
            void Some(string level, int n)
            {
                for (int i = 0; i < n; i++)
                {
                    way.Add($"-Ark{level}{(knots++ % 2 == 0 ? "Knots" : "Rooms")}");
                }
            }
            List<string> Mix(params string[] names) => names.OrderBy(_ => dice.Next()).ToList();
            var ship = Mix("-ArkLoungeLine", "-ArkWorkshopLine");
            // one with a machine first, then whatever comes
            var machine = Mix("-ArkVoidLine", "-ArkOrreryLine", "-ArkClockLine");
            var hall = Mix("-ArkPalaceLine", "-ArkThroneLine", "-ArkCouncilLine", machine[1]);
            var deep = Mix("-ArkCourtLine", "-ArkEngineLine");
            way.Add("-ArkConsoleLine");
            int draw = dice.Next(100), kind = Only >= 0 ? Only : draw < 30 ? 0 : draw < 55 ? 1 : draw < 80 ? 2 : 3;
            switch (kind)
            {
                case 0:
                    // some of everything
                    way.Add(ship[0]);
                    Some("Ship", 1);
                    way.Add(ship[1]);
                    way.Add("+ArkDown");
                    way.Add(machine[0]);
                    Some("Hall", 1);
                    way.Add(hall[0]);
                    way.Add("+ArkSink");
                    way.Add("-ArkGraveLine");
                    Some("Deep", Roll(0, 1));
                    way.Add(deep[0]);
                    break;
                case 1:
                    // most of the day passes in the halls
                    way.Add(ship[0]);
                    way.Add(ship[1]);
                    way.Add("+ArkDown");
                    way.Add(hall[0]);
                    Some("Hall", 1);
                    way.Add(machine[0]);
                    Some("Hall", Roll(0, 1));
                    way.Add(hall[1]);
                    way.Add("+ArkSink");
                    way.Add("-ArkGraveLine");
                    way.Add(deep[0]);
                    break;
                case 2:
                    // a long way through the ship
                    Some("Ship", 1);
                    way.Add(ship[0]);
                    Some("Ship", 1);
                    way.Add(ship[1]);
                    Some("Ship", Roll(0, 1));
                    way.Add("+ArkDown");
                    Some("Hall", 1);
                    way.Add(machine[0]);
                    way.Add("+ArkSink");
                    way.Add(deep[0]);
                    way.Add("-ArkGraveLine");
                    break;
                default:
                    // down soon, and long among the statues
                    way.Add(ship[0]);
                    way.Add(ship[1]);
                    way.Add("+ArkDown");
                    way.Add(machine[0]);
                    Some("Hall", 1);
                    way.Add("+ArkSink");
                    way.Add(deep[0]);
                    Some("Deep", 1);
                    way.Add("-ArkGraveLine");
                    Some("Deep", Roll(0, 1));
                    way.Add(deep[1]);
                    break;
            }
            way.Add("+ArkGoal");
            Lay(gen, way);
            Last = $"plan {kind} of {way.Count} rooms: {string.Join(" ", way.Select(w => w.Substring(4)))}";
        }

        /// <summary>
        /// The Backrooms. Every day begins in the yellow rooms; behind them come three of the four other worlds in an order that is drawn,
        /// with yellow rooms in between. The room that answers questions is there every day, somewhere in the middle.
        /// </summary>
        public static void Back(DungeonGenerator gen)
        {
            var dice = new System.Random(gen.Seed * 59 + 37);
            List<string> Mix(params string[] names) => names.OrderBy(_ => dice.Next()).ToList();
            var way = new List<string> { "-BackStart", "-BackYellow" };
            var yellow = Mix("-BackSoda", "-BackDiner", "-BackNursery");
            way.Add(yellow[0]);
            var worlds = Mix("People", "Pools", "Play", "Raw").Take(3).ToList();
            if (Only >= 0)
            {
                // test: this world first
                string first = new[] { "People", "Pools", "Play", "Raw" }[Only % 4];
                worlds.Remove(first);
                worlds.Insert(0, first);
                worlds = worlds.Take(3).ToList();
            }
            for (int i = 0; i < worlds.Count; i++)
            {
                switch (worlds[i])
                {
                    case "People":
                        way.AddRange(Mix("-BackHotel", "-BackOffice", "-BackKiosk", "-BackFlats").Take(2));
                        break;
                    case "Pools":
                        way.Add(Mix("-BackHall", "-BackTunnel", "-BackKnot")[0]);
                        way.Add(Mix("-BackShaft", "-BackSlides", "-BackDown")[0]);
                        if (dice.Next(2) == 0)
                        {
                            way.Add("-BackPools");
                        }
                        break;
                    case "Play":
                        way.AddRange(Mix("-BackPit", "-BackDark", "-BackTubes", "-BackFun").Take(2));
                        break;
                    default:
                        way.AddRange(Mix("-BackGalleries", "-BackRails"));
                        break;
                }
                if (i == 0)
                {
                    way.Add("+BackOracle");
                }
                else if (i == 1)
                {
                    way.Add(dice.Next(2) == 0 ? "-BackYellow" : yellow[1]);
                }
            }
            way.Add("+BackGoal");
            Lay(gen, way);
            Last = $"plan {string.Join("-", worlds)} of {way.Count} rooms: {string.Join(" ", way.Select(w => w.Substring(5)))}";
        }

        /// <summary>The way out of the caves: never in a cave one can only dive to.</summary>
        public static List<Tile> CaveExit(Dungeon d, int seed) => Exits(d, seed, 1231, 1, t => t.name.StartsWith("DrownedHall") || t.name.StartsWith("Ruin"));

        /// <summary>One slot after the other, evenly along the way.</summary>
        private static void Lay(DungeonGenerator gen, List<string> way)
        {
            var f = gen.DungeonFlow;
            var p = Of(f);
            int last = way.Count - 1;
            f.Nodes = new List<GraphNode>();
            f.Lines = new List<GraphLine>();
            float edge = 0f;
            DungeonArchetype before = null;
            for (int i = 0; i <= last; i++)
            {
                string name = way[i].Substring(1);
                float at = i / (float)last, next = i == last ? 1f : (i + 0.5f) / last;
                if (way[i][0] == '+')
                {
                    f.Nodes.Add(new GraphNode(f) { NodeType = i == last ? NodeType.Goal : NodeType.Normal, Position = i == last ? 1f : at - 0.0001f, Label = Mark, TileSets = new List<TileSet> { p.rooms[name] } });
                }
                else
                {
                    before = p.lines[name];
                }
                // under a fixed room lies the stretch before it, unused
                f.Lines.Add(new GraphLine(f) { Position = edge, Length = next - edge, DungeonArchetypes = new List<DungeonArchetype> { before } });
                edge = next;
            }
            f.Length = new IntRange(way.Count, way.Count);
            // the plan has as many rooms as it has slots, whatever size the moon asks for
            gen.LengthMultiplier = 1f;
        }

        /// <summary>For the log: how far from the quiet room the ways out are today.</summary>
        public static string Far = "";

        /// <summary>
        /// Of all fire doors that hang on the walls only some are there today. Drawn here and not by the generator, so that they are
        /// never next to the front door or to each other. quiet: a room no way out may lie near (at least "apart" rooms to walk).
        /// </summary>
        public static List<Tile> Exits(Dungeon d, int seed, int group, int count = 2, Func<Tile, bool> barrier = null, Tile quiet = null, int apart = 8)
        {
            // what can be reached without going through one of these rooms
            var open = new HashSet<Tile> { d.MainPathTiles[0] };
            var todo = new Queue<Tile>(open);
            while (todo.Count > 0)
            {
                foreach (var t in DunLayout.Next(todo.Dequeue()))
                {
                    if ((barrier == null || !barrier(t)) && open.Add(t))
                    {
                        todo.Enqueue(t);
                    }
                }
            }
            var dice = new System.Random(seed * 17 + 3);
            var all = d.AllTiles.Where(open.Contains).SelectMany(t => t.GetComponentsInChildren<GlobalProp>(true).Where(g => g.PropGroupID == group).Select(g => (tile: t, prop: g))).OrderBy(_ => dice.Next()).ToList();
            if (quiet != null && all.Count > 0)
            {
                // a floor higher, if there is a door to hang there at all
                var above = all.Where(a => a.tile.transform.position.y > quiet.transform.position.y + 2f).ToList();
                all = above.Count >= count ? above : all;
                var steps = all.Select(a => (a, n: DunLayout.Way(quiet, a.tile).Count - 1)).ToList();
                int least = Mathf.Min(apart, steps.Max(s => s.n));
                all = steps.Where(s => s.n >= least).Select(s => s.a).ToList();
            }
            var from = new List<Tile> { d.MainPathTiles[0] };
            var chosen = new List<(Tile tile, GlobalProp prop)>();
            while (chosen.Count < count && all.Count > 0)
            {
                // rooms to walk to the nearest way out there already is
                var far = all.Select(a => (a, steps: from.Min(x => DunLayout.Way(x, a.tile).Count - 1))).ToList();
                int most = far.Max(x => x.steps);
                var good = far.Where(x => x.steps >= Mathf.Min(5, most)).Select(x => x.a).ToList();
                // and not twice the same kind of room
                var other = good.Where(x => chosen.All(c => c.tile.name != x.tile.name)).ToList();
                var pick = (other.Count > 0 ? other : good)[dice.Next(other.Count > 0 ? other.Count : good.Count)];
                chosen.Add(pick);
                from.Add(pick.tile);
                all.RemoveAll(a => a.tile == pick.tile);
            }
            foreach (var g in d.AllTiles.SelectMany(t => t.GetComponentsInChildren<GlobalProp>(true)).Where(g => g.PropGroupID == group && chosen.All(c => c.prop != g)).ToList())
            {
                Object.DestroyImmediate(g.gameObject);
            }
            chosen.ForEach(c => c.prop.gameObject.SetActive(true));
            Far = quiet == null || chosen.Count == 0 ? "" : string.Join(" and ", chosen.Select(c => $"{DunLayout.Way(quiet, c.tile).Count - 1} rooms and {c.tile.transform.position.y - quiet.transform.position.y:0} m above"));
            return chosen.Select(c => c.tile).ToList();
        }
    }
}

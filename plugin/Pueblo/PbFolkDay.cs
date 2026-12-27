using System;
using System.Collections.Generic;
using System.Linq;

namespace BowserMod.Pueblo
{
    /// <summary>What sort of day it is in the village. Never the same one as on the last two days there.</summary>
    internal enum FolkKind : byte { Work, Fire, Patrol, Doors, Mass, Night }

    /// <summary>What somebody does for a part of the day. The order is that of the places in the scene (unity Folk.List).</summary>
    internal enum Deed : byte { Water, Dig, Cart, Walk, Talk, Guard, House, Fire, Church }

    /// <summary>What somebody does when they notice you: shout for all of them, come without a word, run for the others, or only stare.</summary>
    internal enum Temper : byte { Caller, Silent, Fetcher, Starer }

    /// <summary>How somebody comes at you: straight, around one side, only when you look away, or at once and without waiting for a turn.</summary>
    internal enum Style : byte { Straight, Left, Right, Patient, Rash }

    /// <summary>
    /// One day in the village, drawn from the day's seed: who is there, with what in their hands, what each of them does in the four parts of the
    /// day, how they take it when they see you, and whether and when the bell calls. The same seed gives the same day on every machine, so only the
    /// seed and the kind go over the network. No game code in here: tools/pueblo/days runs it by itself to check that days do not look alike.
    /// </summary>
    internal sealed class FolkDay
    {
        public const int Parts = 4;

        internal struct Step
        {
            public Deed Deed;
            public int Place;

            /// <summary>Talk: which of the two. Fire: where around it, in degrees.</summary>
            public int Slot;

            /// <summary>Walk: behind whom, -1 = alone or in front.</summary>
            public int Lead;

            public bool Same(Step o) => Deed == o.Deed && Place == o.Place;

            public override string ToString() => Deed == Deed.Fire || Deed == Deed.Church ? Deed.ToString() : Deed.ToString() + Place + (Lead >= 0 ? "<" + Lead : "");
        }

        internal sealed class Person
        {
            public string Body, Voice, Tool;

            /// <summary>What is in the hand once it gets dark.</summary>
            public string Evening;

            /// <summary>Pitch of the voice; how far they see; how quickly they are sure of what they saw; how fast they are; how long they look for you.</summary>
            public float Pitch, Sight, Nerve, Pace, Grudge;
            public int Extra;
            public Temper Temper;
            public Style Style;
            public readonly Step[] Plan = new Step[Parts];
        }

        private static readonly Dictionary<FolkKind, string[]> Scripts = new Dictionary<FolkKind, string[]>
        {
            // W at work, T standing about in twos and at the gates, F around the fire, P on patrol, H behind the doors, C in church
            [FolkKind.Work] = new[] { "WWWH", "WWFF", "WTWP", "WWTH", "WWPF", "TWWP" },
            [FolkKind.Fire] = new[] { "FWFF", "WFWF", "WFFH", "FFWF", "TFFP", "FTFP" },
            [FolkKind.Patrol] = new[] { "PPPP", "PTPP", "PPFP", "PPTP", "TPPF" },
            [FolkKind.Doors] = new[] { "HHHP", "HHWH", "HHHH", "HHPH", "HHTF", "HWHP" },
            [FolkKind.Mass] = new[] { "CWWC", "CWPF", "CCWP", "CTWC", "CWTH", "CPWF" },
            [FolkKind.Night] = new[] { "CCCP", "HHHP", "HHCP", "CHHP" },
        };

        private static readonly Dictionary<FolkKind, int> Weights = new Dictionary<FolkKind, int>
        {
            [FolkKind.Work] = 24, [FolkKind.Fire] = 16, [FolkKind.Patrol] = 18, [FolkKind.Doors] = 16, [FolkKind.Mass] = 14, [FolkKind.Night] = 12,
        };

        private static readonly (string body, string voice)[] Bodies = { ("vest", "a"), ("shirt", "b"), ("coat", "c"), ("braces", "d"), ("woman", "f") };

        public readonly int Seed, Most;
        public readonly FolkKind Kind;
        public readonly string Script;

        /// <summary>When the parts of the day change, as the game counts the day (0 = 6 AM, 1 = midnight).</summary>
        public readonly float[] Turns = new float[Parts - 1];

        /// <summary>When the bell calls all of them, -1 = not today; how many seconds they stay in there.</summary>
        public readonly float Call = -1f, Stay;

        /// <summary>How many go for the same player at a time.</summary>
        public readonly int Crowd;

        /// <summary>Nobody shouts today; today they mostly stare.</summary>
        public readonly bool Hushed, Staring;

        public readonly Person[] People;

        private readonly Random r;
        private readonly int[] places;

        /// <param name="places">How many places the scene has for each deed.</param>
        public FolkDay(int seed, FolkKind kind, int most, int[] places)
        {
            Seed = seed;
            Kind = kind;
            Most = most;
            this.places = places;
            r = new Random(unchecked((seed * 397) ^ (104104 + (int)kind * 7919)));
            int n = kind == FolkKind.Night ? most : most - r.Next(0, kind == FolkKind.Doors ? 2 : 3);
            People = new Person[Math.Max(1, n)];
            Script = Scripts[kind][r.Next(Scripts[kind].Length)];
            Turns[0] = Between(0.20f, 0.30f);
            Turns[1] = Between(0.40f, 0.52f);
            Turns[2] = Between(0.62f, 0.72f);
            double call = kind == FolkKind.Work ? 0.9 : kind == FolkKind.Fire ? 0.85 : kind == FolkKind.Patrol ? 0.7 : kind == FolkKind.Doors ? 0.6 : 0;
            Call = r.NextDouble() < call ? Between(0.30f, 0.58f) : -1f;
            Stay = Between(80f, 170f);
            Crowd = r.Next(4) == 0 ? 3 : r.Next(4) == 0 ? 1 : 2;
            double mood = r.NextDouble();
            Hushed = mood < 0.16;
            Staring = !Hushed && mood < 0.30;
            Who();
            for (int part = 0; part < Parts; part++)
            {
                Assign(part);
            }
        }

        private float Between(float a, float b) => a + (float)r.NextDouble() * (b - a);

        private T[] Shuffled<T>(IEnumerable<T> of)
        {
            var a = of.ToArray();
            for (int i = a.Length - 1; i > 0; i--)
            {
                int j = r.Next(i + 1);
                (a[i], a[j]) = (a[j], a[i]);
            }
            return a;
        }

        /// <summary>The kind of the day: by weight and weather, never one of the last ones.</summary>
        public static FolkKind Draw(int seed, bool rain, bool fog, bool eclipse, params int[] last)
        {
            var r = new Random(unchecked(seed * 31 + 7));
            var w = Weights.ToDictionary(e => e.Key, e => (float)e.Value);
            if (rain)
            {
                w[FolkKind.Fire] = 0f;
                w[FolkKind.Doors] *= 2.5f;
            }
            if (fog)
            {
                w[FolkKind.Patrol] *= 1.6f;
                w[FolkKind.Night] *= 1.6f;
            }
            if (eclipse)
            {
                w[FolkKind.Patrol] *= 2.5f;
                w[FolkKind.Fire] *= 1.6f;
                w[FolkKind.Work] *= 0.4f;
            }
            foreach (int k in last)
            {
                if (k >= 0)
                {
                    w[(FolkKind)k] = 0f;
                }
            }
            double at = r.NextDouble() * w.Values.Sum();
            foreach (var e in w)
            {
                at -= e.Value;
                if (at < 0 && e.Value > 0f)
                {
                    return e.Key;
                }
            }
            return w.First(e => e.Value > 0f).Key;
        }

        private void Who()
        {
            var looks = Shuffled(Bodies).Concat(Shuffled(Bodies)).ToArray();
            var tools = new List<string>();
            switch (Kind)
            {
                case FolkKind.Work:
                case FolkKind.Mass:
                    tools.AddRange(new[] { "bucket", "hoe" });
                    if (r.NextDouble() < 0.65)
                    {
                        tools.Add("cart");
                    }
                    while (tools.Count < People.Length)
                    {
                        tools.Add(new[] { "bucket", "hoe", "hoe", "sickle", "hatchet", "sickle", "" }[r.Next(7)]);
                    }
                    break;
                case FolkKind.Fire:
                    tools.AddRange(new[] { "torch", "hoe" });
                    while (tools.Count < People.Length)
                    {
                        tools.Add(new[] { "torch", "hoe", "hatchet", "sickle", "bucket", "", "" }[r.Next(7)]);
                    }
                    break;
                case FolkKind.Patrol:
                    while (tools.Count < People.Length)
                    {
                        tools.Add(new[] { "hoe", "sickle", "hatchet" }[r.Next(3)]);
                    }
                    break;
                case FolkKind.Doors:
                    while (tools.Count < People.Length)
                    {
                        tools.Add(new[] { "sickle", "hatchet", "hoe", "", "" }[r.Next(5)]);
                    }
                    break;
                default:
                    tools.AddRange(new[] { "bucket", "hoe" });
                    while (tools.Count < People.Length)
                    {
                        tools.Add(new[] { "sickle", "hatchet", "hoe", "" }[r.Next(4)]);
                    }
                    break;
            }
            var hand = Shuffled(tools.Take(People.Length));
            bool torches = Script[Parts - 1] == 'P' && (Kind == FolkKind.Night || r.NextDouble() < 0.6);
            for (int i = 0; i < People.Length; i++)
            {
                var p = People[i] = new Person { Body = looks[i].body, Voice = looks[i].voice, Tool = hand[i] };
                p.Pitch = Between(0.93f, 1.07f);
                if (i >= Bodies.Length && p.Voice != "f")
                {
                    // a second one with the same face does not have the same voice
                    p.Voice = "abcd"[("abcd".IndexOf(p.Voice[0]) + 1 + r.Next(3)) % 4].ToString();
                }
                p.Evening = torches && r.NextDouble() < 0.65 ? "torch" : p.Tool == "cart" || p.Tool == "bucket" ? "" : p.Tool;
                double t = r.NextDouble();
                p.Temper = Hushed ? t < 0.65 ? Temper.Silent : Temper.Starer : Staring ? t < 0.6 ? Temper.Starer : Temper.Caller
                    : t < 0.45 ? Temper.Caller : t < 0.65 ? Temper.Silent : t < 0.80 ? Temper.Fetcher : Temper.Starer;
                t = r.NextDouble();
                p.Style = t < 0.38 ? Style.Straight : t < 0.58 ? Style.Left : t < 0.78 ? Style.Right : t < 0.90 ? Style.Patient : Style.Rash;
                p.Sight = Between(0.8f, 1.25f) * (Kind == FolkKind.Patrol ? 1.12f : Kind == FolkKind.Fire ? 0.9f : 1f);
                p.Nerve = Between(0.7f, 1.4f);
                p.Pace = Between(0.92f, 1.1f);
                p.Grudge = Between(8f, 26f);
                p.Extra = r.Next(2);
            }
        }

        // ------------------------------------------------------------------ who does what in one part of the day

        private readonly HashSet<(Deed, int)> taken = new HashSet<(Deed, int)>();

        private void Assign(int part)
        {
            taken.Clear();
            var left = Shuffled(Enumerable.Range(0, People.Length)).ToList();
            char scene = Script[part];
            if (Kind == FolkKind.Night && part < Parts - 1)
            {
                // by day only two of them are about, and that is all you see
                for (int i = 0; i < Math.Min(2, People.Length); i++)
                {
                    if (left.Remove(i))
                    {
                        Work(i, part, left);
                    }
                }
            }
            int around = 0, turn = r.Next(360);
            var ring = new List<int>();
            while (left.Count > 0)
            {
                int i = left[0];
                left.RemoveAt(0);
                double t = r.NextDouble();
                switch (scene)
                {
                    case 'W':
                        if (t < 0.84)
                        {
                            Work(i, part, left);
                        }
                        else
                        {
                            Idle(i, part, left);
                        }
                        break;
                    case 'T':
                        if (t < 0.75)
                        {
                            Idle(i, part, left);
                        }
                        else
                        {
                            Work(i, part, left);
                        }
                        break;
                    case 'F':
                        if (t < 0.85)
                        {
                            ring.Add(i);
                            around++;
                        }
                        else
                        {
                            Idle(i, part, left);
                        }
                        break;
                    case 'P': Patrol(i, part, left); break;
                    case 'H':
                        if (t < 0.88)
                        {
                            Set(i, part, Deed.House, Place(i, part, Deed.House));
                        }
                        else
                        {
                            Set(i, part, Deed.Walk, Place(i, part, Deed.Walk));
                        }
                        break;
                    default: Set(i, part, Deed.Church, 0); break;
                }
            }
            for (int k = 0; k < ring.Count; k++)
            {
                Set(ring[k], part, Deed.Fire, 0, (turn + k * 360 / around + r.Next(-9, 10) + 360) % 360);
            }
        }

        private void Set(int i, int part, Deed d, int place, int slot = 0, int lead = -1) => People[i].Plan[part] = new Step { Deed = d, Place = place, Slot = slot, Lead = lead };

        /// <summary>A place for it that nobody has yet, and not the one this person had in the part before.</summary>
        private int Place(int i, int part, Deed d)
        {
            int n = Math.Max(1, places[(int)d]);
            var free = Enumerable.Range(0, n).Where(k => !taken.Contains((d, k)) && (part == 0 || !People[i].Plan[part - 1].Same(new Step { Deed = d, Place = k }))).ToArray();
            int at = free.Length > 0 ? free[r.Next(free.Length)] : r.Next(n);
            taken.Add((d, at));
            return at;
        }

        private void Work(int i, int part, List<int> left)
        {
            var d = People[i].Tool == "bucket" ? Deed.Water : People[i].Tool == "hoe" ? Deed.Dig : People[i].Tool == "cart" ? Deed.Cart : Deed.Church;
            if (d == Deed.Church)
            {
                Idle(i, part, left);
                return;
            }
            Set(i, part, d, Place(i, part, d));
        }

        private void Idle(int i, int part, List<int> left)
        {
            double t = r.NextDouble();
            if (t < 0.4 && left.Count > 0)
            {
                int o = left[0], at = Place(i, part, Deed.Talk);
                left.RemoveAt(0);
                Set(i, part, Deed.Talk, at, 0);
                Set(o, part, Deed.Talk, at, 1);
            }
            else if (t < 0.7)
            {
                Set(i, part, Deed.Walk, Place(i, part, Deed.Walk));
            }
            else if (t < 0.92)
            {
                Set(i, part, Deed.Guard, Place(i, part, Deed.Guard));
            }
            else
            {
                Set(i, part, Deed.House, Place(i, part, Deed.House));
            }
        }

        private void Patrol(int i, int part, List<int> left)
        {
            if (r.NextDouble() < 0.22)
            {
                Set(i, part, Deed.Guard, Place(i, part, Deed.Guard));
                return;
            }
            int at = Place(i, part, Deed.Walk);
            Set(i, part, Deed.Walk, at);
            if (left.Count > 0 && r.NextDouble() < 0.75)
            {
                int o = left[0];
                left.RemoveAt(0);
                Set(o, part, Deed.Walk, at, 0, i);
            }
        }

        public static string Hour(float t)
        {
            int m = (int)Math.Round((6f + t * 18f) * 60f);
            return $"{m / 60 % 24:00}:{m % 60:00}";
        }

        public override string ToString() =>
            $"{Kind} {Script}{(Hushed ? " hushed" : Staring ? " staring" : "")}, {People.Length} people, {Crowd} at a time, parts change {string.Join(" ", Turns.Select(Hour))}, {(Call < 0f ? "no call" : "called at " + Hour(Call) + $" for {Stay:0} s")}";

        public string Describe(int i)
        {
            var p = People[i];
            return $"{p.Body}/{p.Voice} {(p.Tool == "" ? "bare hands" : p.Tool)}{(p.Evening != p.Tool ? " then " + (p.Evening == "" ? "nothing" : p.Evening) : "")} {p.Temper} {p.Style} sight {p.Sight:0.00} nerve {p.Nerve:0.00}: {string.Join(" ", p.Plan.Select(s => s.ToString()))}";
        }
    }
}

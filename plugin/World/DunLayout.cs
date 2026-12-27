using System.Collections.Generic;
using System.Linq;
using DunGen;

namespace BowserMod.World
{
    /// <summary>
    /// How much of a corridor a generated place is. Shared with the Unity project (tools/unity.sh copies it), so the test over
    /// hundreds of days and the running game measure the same thing.
    /// </summary>
    public static class DunLayout
    {
        public struct Stats
        {
            /// <summary>Rooms, rooms on the shortest way from the front door to the last room, rooms with one door only.</summary>
            public int rooms, way, dead;
            /// <summary>Rooms on that way where one has to choose, and rings that lead back to where one was.</summary>
            public int forks, rings;
            /// <summary>Doors on that way that nobody can get around.</summary>
            public int forced;
            /// <summary>Different kinds of room, and how often the most common one is there.</summary>
            public int kinds, copies;

            public override string ToString() => $"{rooms} rooms, straight way {way} ({way * 100 / rooms}%), forks on it {forks}, rings {rings}, doors nobody gets around {forced}/{way - 1}, dead ends {dead}, kinds of room {kinds}, most of one kind {copies}";
        }

        public static IEnumerable<Tile> Next(Tile t) => t.UsedDoorways.Where(d => d.ConnectedDoorway != null).Select(d => d.ConnectedDoorway.Tile);

        /// <summary>Rooms from one to the other, both included; empty when there is no way. Without the door between "cut" and "off".</summary>
        public static List<Tile> Way(Tile from, Tile to, Tile cut = null, Tile off = null)
        {
            var back = new Dictionary<Tile, Tile> { [from] = null };
            var line = new Queue<Tile>();
            line.Enqueue(from);
            while (line.Count > 0)
            {
                var t = line.Dequeue();
                if (t == to)
                {
                    var way = new List<Tile>();
                    for (var x = to; x != null; x = back[x])
                    {
                        way.Add(x);
                    }
                    way.Reverse();
                    return way;
                }
                foreach (var n in Next(t))
                {
                    if (!back.ContainsKey(n) && !(t == cut && n == off) && !(t == off && n == cut))
                    {
                        back[n] = t;
                        line.Enqueue(n);
                    }
                }
            }
            return new List<Tile>();
        }

        public static Stats Of(Dungeon d)
        {
            var start = d.MainPathTiles[0];
            var goal = d.MainPathTiles[d.MainPathTiles.Count - 1];
            var way = Way(start, goal);
            var s = new Stats { rooms = d.AllTiles.Count, way = way.Count, dead = d.AllTiles.Count(t => t != start && t != goal && t.UsedDoorways.Count == 1) };
            s.forks = way.Count(t => t.UsedDoorways.Count > (t == start || t == goal ? 1 : 2));
            s.rings = d.AllTiles.Sum(t => t.UsedDoorways.Count) / 2 - d.AllTiles.Count + 1;
            var kinds = d.AllTiles.GroupBy(t => t.name).ToList();
            s.kinds = kinds.Count;
            s.copies = kinds.Max(k => k.Count());
            for (int i = 1; i < way.Count; i++)
            {
                s.forced += Way(start, goal, way[i - 1], way[i]).Count == 0 ? 1 : 0;
            }
            return s;
        }
    }
}

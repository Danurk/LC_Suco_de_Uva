using System.Collections.Generic;
using System.Linq;
using DunGen;
using UnityEngine;

namespace BowserMod.Halcyon
{
    /// <summary>
    /// How near the stone of the tides is on foot, room by room, for the eyes of the idol: 0 as far as the main entrance or farther, 1 before the stone.
    /// In the labyrinth the straight line would lie. Outside it counts from whichever entrance is the better one. Every copy works it out by itself.
    /// </summary>
    internal static class TideWay
    {
        private const float Refresh = 1f, Moved = 1.5f, Before = 4f;

        private static readonly Dictionary<Doorway, float> far = new Dictionary<Doorway, float>();
        private static readonly List<(Vector3 outside, float rest)> ways = new List<(Vector3, float)>();
        private static Dungeon dungeon;
        private static Vector3 stoneAt;
        private static Tile stoneIn;
        private static float next, whole;
        private static bool known;

        /// <summary>0..1, or -1 when there is nothing to find: no stone today, or it is aboard already.</summary>
        internal static float Nearness(Vector3 at)
        {
            if (Time.time >= next)
            {
                next = Time.time + Refresh;
                Look();
            }
            return known ? 1f - Mathf.Clamp01((Steps(at) - Before) / Mathf.Max(20f, whole - Before)) : -1f;
        }

        private static void Look()
        {
            var stone = HcHeart.Afield;
            var now = RoundManager.Instance?.dungeonGenerator?.Generator?.CurrentDungeon;
            if (stone == null || now == null || HcMoon.Instance == null)
            {
                known = false;
                return;
            }
            var at = stone.transform.position;
            if (known && now == dungeon && (at - stoneAt).sqrMagnitude < Moved * Moved)
            {
                return;
            }
            dungeon = now;
            stoneAt = at;
            stoneIn = Room(at);
            known = stoneIn != null;
            if (known)
            {
                Measure();
            }
        }

        private static Tile Room(Vector3 at)
        {
            var p = at + Vector3.up * 0.5f;
            return dungeon.AllTiles.Where(t => t != null && t.Bounds.Contains(p)).OrderBy(t => (t.Bounds.center - p).sqrMagnitude).FirstOrDefault();
        }

        /// <summary>From the stone outwards, doorway by doorway.</summary>
        private static void Measure()
        {
            far.Clear();
            var open = new List<Doorway>();
            void Reach(Doorway d, float steps)
            {
                if (d == null || far.TryGetValue(d, out float had) && had <= steps)
                {
                    return;
                }
                far[d] = steps;
                open.Add(d);
            }
            foreach (var d in stoneIn.UsedDoorways)
            {
                Reach(d, (d.transform.position - stoneAt).magnitude);
            }
            while (open.Count > 0)
            {
                int least = 0;
                for (int i = 1; i < open.Count; i++)
                {
                    least = far[open[i]] < far[open[least]] ? i : least;
                }
                var here = open[least];
                open.RemoveAt(least);
                var beyond = here.ConnectedDoorway;
                if (beyond == null || beyond.Tile == null)
                {
                    continue;
                }
                float steps = far[here];
                Reach(beyond, steps);
                foreach (var d in beyond.Tile.UsedDoorways)
                {
                    if (d != null && d != beyond)
                    {
                        Reach(d, steps + (d.transform.position - beyond.transform.position).magnitude);
                    }
                }
            }
            ways.Clear();
            whole = 0f;
            var doors = Object.FindObjectsOfType<EntranceTeleport>();
            Vector3 Foot(EntranceTeleport e) => e.entrancePoint != null ? e.entrancePoint.position : e.transform.position;
            foreach (var e in doors.Where(e => e.isEntranceToBuilding))
            {
                var inner = doors.FirstOrDefault(o => !o.isEntranceToBuilding && o.entranceId == e.entranceId);
                if (inner == null)
                {
                    continue;
                }
                float rest = Inside(Foot(inner));
                ways.Add((Foot(e), rest));
                whole = e.entranceId == 0 ? rest : whole;
            }
        }

        private static float Inside(Vector3 at)
        {
            var room = Room(at);
            if (room == null)
            {
                return 999f;
            }
            float best = room == stoneIn ? (at - stoneAt).magnitude : 999f;
            foreach (var d in room.UsedDoorways)
            {
                if (d != null && far.TryGetValue(d, out float rest))
                {
                    best = Mathf.Min(best, rest + (d.transform.position - at).magnitude);
                }
            }
            return best;
        }

        private static float Steps(Vector3 at)
        {
            if (at.y < -80f)
            {
                return Inside(at);
            }
            float best = 999f;
            foreach (var (outside, rest) in ways)
            {
                best = Mathf.Min(best, (outside - at).magnitude + rest);
            }
            return best;
        }

        internal static string Tell(Vector3 at) => $"near {Nearness(at):0.00} steps {(known ? Steps(at) : -1f):0} of {whole:0}, stone in {(stoneIn != null ? stoneIn.name.Replace("(Clone)", "") : "-")}, " +
            $"room {(dungeon != null && known ? Room(at)?.name.Replace("(Clone)", "") ?? "none" : "-")}, ways {string.Join(" ", ways.Select(w => w.rest.ToString("0")))}, doors {far.Count}";
    }
}

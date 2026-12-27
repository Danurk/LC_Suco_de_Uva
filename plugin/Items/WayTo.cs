using System.Collections.Generic;
using System.Linq;
using BowserMod.World;
using UnityEngine;
using UnityEngine.AI;

namespace BowserMod.Items
{
    /// <summary>
    /// The way on foot from one person to another, for something that leads there. Straight over the walkable ground when it joins both; otherwise as far as the
    /// door that gets nearer (somebody inside looked for from outside, or the other way round), the lift of the mines, or as near as the
    /// ground goes. Null when they are not in the same world (the Backrooms, Bowser's realm).
    /// </summary>
    internal static class WayTo
    {
        /// <summary>What fits in one message.</summary>
        private const int MaxCorners = 64;
        private const float InsideBelow = -80f;
        /// <summary>This close there is no way to look for: straight at them (they may lie on something nobody walks on).</summary>
        private const float Beside = 7f;
        private static NavMeshPath path;

        public static float Length(Vector3[] way)
        {
            float far = 0f;
            for (int i = 1; i < way.Length; i++)
            {
                far += Vector3.Distance(way[i - 1], way[i]);
            }
            return far;
        }

        private static bool Ground(Vector3 at, out Vector3 on)
        {
            on = at;
            foreach (float reach in new[] { 1.5f, 4f, 8f })
            {
                if (NavMesh.SamplePosition(at, out var hit, reach, NavMesh.AllAreas))
                {
                    on = hit.position;
                    return true;
                }
            }
            return false;
        }

        private static Vector3[] Walk(Vector3 a, Vector3 b, bool whole)
        {
            path = path ?? new NavMeshPath();
            if (!NavMesh.CalculatePath(a, b, NavMesh.AllAreas, path) || path.status == NavMeshPathStatus.PathInvalid || (whole && path.status != NavMeshPathStatus.PathComplete))
            {
                return null;
            }
            var way = path.corners;
            if (way.Length < 2)
            {
                return new[] { a, b };
            }
            return way;
        }

        /// <summary>All the way, also for somebody who stands on something that is not joined to the walkable ground (a pedestal, a crate): then from the other end to where they are.</summary>
        private static Vector3[] Join(Vector3 a, Vector3 b)
        {
            var way = Walk(a, b, true);
            if (way == null && (way = Walk(b, a, false)) != null)
            {
                System.Array.Reverse(way);
                way = Vector3.Distance(way[0], a) < Beside ? way : null;
            }
            return way;
        }

        /// <summary>The corners of the way from one to the other, or null. A long one is cut: it is looked for again on the way.</summary>
        public static Vector3[] Find(Vector3 from, Vector3 to)
        {
            var way = Whole(from, to);
            return way != null && way.Length > MaxCorners ? way.Take(MaxCorners).ToArray() : way;
        }

        private static Vector3[] Whole(Vector3 from, Vector3 to)
        {
            if (BackroomsManager.IsIn(from) != BackroomsManager.IsIn(to) || (from - to).sqrMagnitude > 900f * 900f || !Ground(from, out var a) || !Ground(to, out var b))
            {
                return null;
            }
            var way = Join(a, b);
            if (way != null)
            {
                return way;
            }
            bool inside = from.y < InsideBelow;
            if (inside != to.y < InsideBelow)
            {
                return Door(a, b, inside);
            }
            var lift = RoundManager.Instance.currentMineshaftElevator;
            if (inside && lift != null)
            {
                foreach (var stop in new[] { lift.elevatorTopPoint, lift.elevatorBottomPoint })
                {
                    if (stop != null && Ground(stop.position, out var there) && (way = Join(a, there)) != null)
                    {
                        return way;
                    }
                }
            }
            if ((from - to).sqrMagnitude < Beside * Beside)
            {
                return new[] { a, to };
            }
            way = Walk(a, b, false);
            return way != null && Vector3.Distance(way[way.Length - 1], b) < Vector3.Distance(a, b) - 4f ? way : null;
        }

        /// <summary>The door with the shortest walk on both of its sides.</summary>
        private static Vector3[] Door(Vector3 a, Vector3 b, bool inside)
        {
            Vector3[] best = null;
            float least = float.MaxValue;
            var gates = Object.FindObjectsOfType<EntranceTeleport>();
            foreach (var gate in gates)
            {
                if (gate.isEntranceToBuilding == inside || gate.entrancePoint == null || !Ground(gate.entrancePoint.position, out var here))
                {
                    continue;
                }
                var way = Join(a, here);
                var beyond = gates.FirstOrDefault(g => g.entranceId == gate.entranceId && g.isEntranceToBuilding != gate.isEntranceToBuilding);
                if (way == null || beyond == null || beyond.entrancePoint == null)
                {
                    continue;
                }
                var rest = Ground(beyond.entrancePoint.position, out var there) ? Join(there, b) : null;
                float far = Length(way) + (rest != null ? Length(rest) : 1000f);
                if (far < least)
                {
                    least = far;
                    best = way;
                }
            }
            return best;
        }
    }
}

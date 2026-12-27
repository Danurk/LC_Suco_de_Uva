using System.Collections.Generic;
using System.Linq;
using DunGen;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;

namespace BowserMod.World
{
    /// <summary>
    /// The inverse teleporter picks a node of the monsters' paths, a walkable point up to ten metres from it, and pushes that towards the middle of the
    /// free space it sees. In rooms of several storeys the last push may end on top of a ceiling or in the rock, with no way out. The place is looked at
    /// before anybody goes there, and drawn again when it is broken (not when it is merely nasty). Only the thrown player's own game draws the place and tells the others.
    /// </summary>
    [HarmonyPatch(typeof(ShipTeleporter), "GetInverseTelePosition")]
    internal static class InverseLanding
    {
        private static readonly HashSet<string> Ours = new HashSet<string> { "HellFlow", "CryptFlow", "DeepFlow", "WardFlow", "ArkFlow", "SumpFlow" };

        /// <summary>For the test command only: leave the game's own draw as it is.</summary>
        public static bool Raw;

        public static string Flow => RoundManager.Instance?.dungeonGenerator?.Generator?.DungeonFlow?.name ?? "";

        private static void Postfix(ref Vector3 __result)
        {
            if (Raw || !Ours.Contains(Flow))
            {
                return;
            }
            try
            {
                string why = Bad(__result);
                if (why == null)
                {
                    return;
                }
                var nodes = RoundManager.Instance.insideAINodes.Where(n => n != null).ToArray();
                var from = __result;
                for (int i = 0; i < 60 && nodes.Length > 0; i++)
                {
                    var node = nodes[Random.Range(0, nodes.Length)].transform.position;
                    var aside = Random.insideUnitSphere * (i < 40 ? 5f : 0.5f);
                    aside.y = 0f;
                    if (NavMesh.SamplePosition(node + aside, out var hit, 1.5f, -1) && Bad(hit.position) == null)
                    {
                        __result = hit.position;
                        break;
                    }
                }
                Plugin.Log.LogInfo($"Inverse teleporter: {from} was no good ({why}), goes to {__result} instead.");
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogWarning("Inverse teleporter: " + e.Message);
            }
        }

        /// <summary>What was nasty but fair about the last place looked at: behind a locked door, in the water. For the tests.</summary>
        public static string Nasty { get; private set; }

        /// <summary>
        /// Why nobody should be dropped here, or null. Only what is broken counts: the machine is a gamble, and so it stays one. Behind a locked door,
        /// beside a trap or a monster, or under water with just enough breath to walk out of it is bad luck, not a fault.
        /// </summary>
        public static string Bad(Vector3 at)
        {
            Nasty = null;
            if (Room(at) == null)
            {
                return "outside of every room";
            }
            if (!Physics.Raycast(at + Vector3.up * 0.8f, Vector3.down, out var floor, 3f, StartOfRound.Instance.collidersAndRoomMaskAndDefault, QueryTriggerInteraction.Ignore))
            {
                return "no floor";
            }
            if (Physics.CheckCapsule(floor.point + Vector3.up * 0.75f, floor.point + Vector3.up * 1.7f, 0.28f, 1 << 8, QueryTriggerInteraction.Ignore))
            {
                return "inside " + floor.collider.name;
            }
            if (Physics.Raycast(floor.point + Vector3.up * 0.5f, Vector3.up, 1.95f, 1 << 8, QueryTriggerInteraction.Ignore))
            {
                return "too low to stand";
            }
            float surface = float.MinValue;
            foreach (var c in Physics.OverlapSphere(at + Vector3.up * 0.8f, 1f, ~0, QueryTriggerInteraction.Collide))
            {
                if (c.isTrigger && c.GetComponentInParent<KillLocalPlayer>() != null)
                {
                    return "deadly";
                }
                if (c.isTrigger && c.GetComponent<QuicksandTrigger>() is QuicksandTrigger q && q.isWater && c.bounds.max.y > at.y + 1.5f)
                {
                    surface = Mathf.Max(surface, c.bounds.max.y);
                }
            }
            var door = Object.FindObjectsOfType<EntranceTeleport>().FirstOrDefault(e => !e.isEntranceToBuilding && e.entranceId == 0);
            if (door == null || !NavMesh.SamplePosition(door.entrancePoint != null ? door.entrancePoint.position : door.transform.position, out var home, 6f, -1))
            {
                return null;
            }
            if (!NavMesh.SamplePosition(at, out var here, 1.5f, -1))
            {
                return "no way out";
            }
            var way = Way(here.position, home.position);
            if (way == null)
            {
                return "no way out";
            }
            if (surface > float.MinValue)
            {
                // ten seconds of breath, and wading is slow
                float gone = 0f;
                bool air = false;
                for (int i = 1; i < way.Length && !air && gone < 20f; i++)
                {
                    float leg = (way[i] - way[i - 1]).magnitude;
                    for (float f = 0f; f <= leg && gone + f < 20f && !air; f += 0.5f)
                    {
                        air = Vector3.Lerp(way[i - 1], way[i], f / Mathf.Max(0.01f, leg)).y + 2.2f > surface;
                    }
                    gone += leg;
                }
                if (!air)
                {
                    return "too deep under water";
                }
                Nasty = "in the water" + (Nasty != null ? ", " + Nasty : "");
            }
            return null;
        }

        /// <summary>The way from here to there; if locked doors are in it, the way to the first of them. Null when there is none at all.</summary>
        private static Vector3[] Way(Vector3 from, Vector3 to)
        {
            var path = new NavMeshPath();
            bool Joined(Vector3 a, Vector3 b) => NavMesh.CalculatePath(a, b, -1, path) && path.status == NavMeshPathStatus.PathComplete;
            if (Joined(from, to))
            {
                return path.corners;
            }
            var doors = new List<(Vector3 a, Vector3 b)>();
            foreach (var d in Object.FindObjectsOfType<DoorLock>())
            {
                if (!d.isLocked)
                {
                    continue;
                }
                // whichever way the leaf is turned: the first pair of floors on two sides of it
                var o = d.GetComponent<Collider>() is Collider body ? body.bounds.center : d.transform.position;
                foreach (var side in new[] { d.transform.forward, d.transform.right, d.transform.up })
                {
                    var flat = new Vector3(side.x, 0f, side.z);
                    if (flat.magnitude > 0.7f && NavMesh.SamplePosition(o + flat.normalized * 1.8f + Vector3.down, out var a, 1.6f, -1) && NavMesh.SamplePosition(o - flat.normalized * 1.8f + Vector3.down, out var b, 1.6f, -1)
                        && !Joined(a.position, b.position))
                    {
                        doors.Add((a.position, b.position));
                        break;
                    }
                }
            }
            Vector3[] first = null;
            var open = new Stack<Vector3>();
            open.Push(from);
            while (open.Count > 0)
            {
                var p = open.Pop();
                if (first != null && Joined(p, to))
                {
                    Nasty = "behind a locked door";
                    return first;
                }
                for (int i = doors.Count - 1; i >= 0; i--)
                {
                    var (a, b) = doors[i];
                    if (Joined(p, a) || Joined(p, b))
                    {
                        first = first ?? path.corners;
                        open.Push(Joined(p, a) ? b : a);
                        doors.RemoveAt(i);
                    }
                }
            }
            return null;
        }

        public static string Room(Vector3 at)
        {
            foreach (var t in Object.FindObjectsOfType<Tile>())
            {
                var b = t.Bounds;
                b.Expand(1f);
                if (b.Contains(at + Vector3.up))
                {
                    return t.name.Replace("(Clone)", "");
                }
            }
            return null;
        }
    }
}

using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;

namespace BowserMod.World
{
    /// <summary>
    /// The game drops keys, scrap and traps on a random bit of walkable ground near a node. The ground under a large solid (a row
    /// of pipes against a wall, a block of stone) counts as walkable too, so a key could end up inside it: seen between the pipes,
    /// but neither scanned nor picked up. In the mod's own interiors such a spot is moved to open ground near the same node.
    /// The game's random numbers are not touched.
    /// </summary>
    [HarmonyPatch]
    internal static class InsideSpots
    {
        private const int Room = 1 << 8;
        private static readonly HashSet<string> Flows = new HashSet<string> { Halcyon.HcDeep.FlowName, Vesper.VpWard.FlowName, Votive.VtCrypt.FlowName, Pyre.PyHell.FlowName, Sump.SuPipes.FlowName, Gallifrey.GaArk.FlowName };
        private static readonly NavMeshPath path = new NavMeshPath();
        private static readonly Collider[] touched = new Collider[4];

        /// <summary>Set by the test command only, to count what the game alone would do.</summary>
        internal static bool Off;

        internal static bool Ours()
        {
            var flow = RoundManager.Instance?.dungeonGenerator?.Generator?.DungeonFlow;
            return flow != null && Flows.Contains(flow.name);
        }

        /// <summary>Is this spot inside a solid thing of the room? Only solids taller than a person have ground inside.</summary>
        internal static bool Buried(Vector3 at) => Physics.OverlapSphereNonAlloc(at + Vector3.up * 0.7f, 0.08f, touched, Room, QueryTriggerInteraction.Ignore) > 0;

        internal static bool Good(Vector3 home, Vector3 at, int mask) =>
            !Buried(at) && NavMesh.CalculatePath(home, at, mask, path) && path.status == NavMeshPathStatus.PathComplete;

        [HarmonyPostfix]
        [HarmonyPatch(typeof(RoundManager), nameof(RoundManager.GetRandomNavMeshPositionInBoxPredictable), typeof(Vector3), typeof(float), typeof(NavMeshHit), typeof(System.Random), typeof(int), typeof(float))]
        private static void Open(Vector3 pos, float radius, int layerMask, ref Vector3 __result)
        {
            if (Off || pos.y > -80f || !Ours() || !NavMesh.SamplePosition(pos, out var home, 3f, layerMask) || Good(home.position, __result, layerMask))
            {
                return;
            }
            // towards the node, step by step: the first open ground is the closest one to what the game had picked
            var from = __result;
            for (int i = 1; i <= 8; i++)
            {
                if (NavMesh.SamplePosition(Vector3.Lerp(from, home.position, i / 8f), out var hit, 1.5f, layerMask) && Good(home.position, hit.position, layerMask))
                {
                    __result = hit.position;
                    return;
                }
            }
            __result = home.position;
        }
    }
}

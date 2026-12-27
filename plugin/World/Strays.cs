using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;

namespace BowserMod.World
{
    /// <summary>
    /// The game lets a monster appear up to 10 m from one of the places it wanders to, on whatever path floor lies there. On our moons that can be a
    /// closed yard, a ledge or the floor of a house nobody can enter: it would stand there all day. A spot from which the places around it
    /// cannot be reached is swapped for the nearest place from which they can. (Not the ship: the game gives up on paths as long as our longest roads.) Every copy of the game comes to the same answer, because it depends
    /// on nothing but the map.
    /// </summary>
    [HarmonyPatch(typeof(RoundManager), nameof(RoundManager.GetRandomNavMeshPositionInBoxPredictable), typeof(Vector3), typeof(float), typeof(NavMeshHit), typeof(System.Random), typeof(int), typeof(float))]
    internal static class Strays
    {
        internal static bool Off;
        private static readonly NavMeshPath path = new NavMeshPath();

        [HarmonyPostfix]
        private static void Reachable(RoundManager __instance, ref Vector3 __result, Vector3 pos, float radius, int layerMask)
        {
            // the island has its own rule (HcLand)
            if (Off || radius > 15f || pos.y < -100f || Halcyon.HcMoon.Instance != null || !OldBirds.Ours(__instance.currentLevel) || __instance.outsideAINodes == null)
            {
                return;
            }
            var near = __instance.outsideAINodes.Where(n => n != null).Select(n => n.transform.position).OrderBy(n => (n - pos).sqrMagnitude).Take(7).ToArray();
            if (Free(__result, near, layerMask))
            {
                return;
            }
            foreach (var n in near)
            {
                if (NavMesh.SamplePosition(n, out var at, 5f, layerMask) && Free(at.position, near, layerMask))
                {
                    __result = at.position;
                    return;
                }
            }
        }

        private static bool Free(Vector3 from, Vector3[] near, int mask) =>
            near.Count(g => NavMesh.SamplePosition(g, out var to, 5f, mask) && NavMesh.CalculatePath(from, to.position, mask, path) && path.status == NavMeshPathStatus.PathComplete) >= Mathf.Min(3, near.Length);
    }
}

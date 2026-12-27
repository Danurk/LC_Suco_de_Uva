using BowserMod.Halcyon;
using BowserMod.Vesper;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;

namespace BowserMod.World
{
    /// <summary>
    /// The game drops scrap up to three metres from its spot, on the nearest walkable point it finds. In the mod's own interiors that can be
    /// the top of a ceiling or the room next door, on the other side of a wall. Anything that cannot be walked to from its spot stays on the spot.
    /// </summary>
    [HarmonyPatch]
    internal static class ScrapSpots
    {
        private static bool placing;
        private static int moved;
        private static NavMeshPath path;

        [HarmonyPrefix]
        [HarmonyPatch(typeof(RoundManager), nameof(RoundManager.SpawnScrapInLevel))]
        private static void Before(RoundManager __instance)
        {
            var flow = __instance.dungeonGenerator != null && __instance.dungeonGenerator.Generator != null ? __instance.dungeonGenerator.Generator.DungeonFlow : null;
            placing = flow != null && (flow.name == VpWard.FlowName || flow.name == HcDeep.FlowName || flow.name == Votive.VtCrypt.FlowName || flow.name == Pyre.PyHell.FlowName || flow.name == Sump.SuPipes.FlowName || flow.name == Gallifrey.GaArk.FlowName);
            moved = 0;
        }

        [HarmonyFinalizer]
        [HarmonyPatch(typeof(RoundManager), nameof(RoundManager.SpawnScrapInLevel))]
        private static void After()
        {
            if (placing)
            {
                Plugin.Log.LogInfo($"Interior scrap: {moved} pieces would have landed out of reach and stay on their spot.");
            }
            placing = false;
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(RoundManager), nameof(RoundManager.GetRandomNavMeshPositionInBoxPredictable), typeof(Vector3), typeof(float), typeof(NavMeshHit), typeof(System.Random), typeof(int), typeof(float))]
        private static void Check(Vector3 pos, ref Vector3 __result)
        {
            if (!placing || Reaches(pos, __result))
            {
                return;
            }
            moved++;
            Plugin.Log.LogInfo($"Interior scrap: {__result:0.0} is not in reach of its spot {pos:0.0}.");
            __result = pos;
        }

        internal static bool Reaches(Vector3 spot, Vector3 at)
        {
            path ??= new NavMeshPath();
            if ((at - spot).sqrMagnitude < 0.01f)
            {
                return true;
            }
            if (!NavMesh.SamplePosition(spot, out var from, 0.9f, NavMesh.AllAreas) || !NavMesh.CalculatePath(from.position, at, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete)
            {
                return false;
            }
            float way = 0f;
            var c = path.corners;
            for (int i = 1; i < c.Length; i++)
            {
                way += Vector3.Distance(c[i - 1], c[i]);
            }
            return way < 14f;
        }
    }
}

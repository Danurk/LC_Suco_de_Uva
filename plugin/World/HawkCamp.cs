using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;

namespace BowserMod.World
{
    /// <summary>
    /// The first baboon hawk of a day picks the camp the whole pack comes back to: a random spot up to 15 m from one of the
    /// places monsters wander to. On our moons that spot can lie on a ledge nobody reaches, and on Pyre under the lava of the
    /// evening; then every hawk runs against the same edge and they pile up there. Here the camp is picked first, dry and
    /// reachable; the game then uses it and tells the other players.
    /// </summary>
    [HarmonyPatch(typeof(BaboonBirdAI), "Start")]
    internal static class HawkCamp
    {
        [HarmonyPrefix]
        private static void BeforeStart(BaboonBirdAI __instance)
        {
            var round = RoundManager.Instance;
            if (!Net.IsHost || round == null || BaboonBirdAI.baboonCampPosition != Vector3.zero || !Ours(round.currentLevel) || round.outsideAINodes == null)
            {
                return;
            }
            if (Object.FindObjectsOfType<EnemyAINestSpawnObject>().Any(n => n.enemyType == __instance.enemyType))
            {
                return;
            }
            float lowest = round.currentLevel == Pyre.PyLevel.Level ? PyLook.Top(Pyre.PyMoon.Today) + (Pyre.PyMoon.Today == PyLook.Day.Eclipse ? 0.15f : 1f) : float.MinValue;
            var ship = StartOfRound.Instance.shipLandingPosition.position;
            var door = RoundManager.FindMainEntrancePosition(true, true);
            if (!NavMesh.SamplePosition(door, out var from, 5f, NavMesh.AllAreas))
            {
                Plugin.Log.LogWarning($"Hawk camp: no path floor at the main entrance {door}, the game picks the camp.");
                return;
            }
            var random = new System.Random(StartOfRound.Instance.randomMapSeed + 7411);
            var spots = round.outsideAINodes.Where(n => n != null && Vector3.Distance(n.transform.position, ship) > 30f).Select(n => n.transform.position)
                .OrderBy(_ => random.Next()).ToList();
            var path = new NavMeshPath();
            foreach (var spot in spots)
            {
                if (!NavMesh.SamplePosition(spot, out var at, 5f, NavMesh.AllAreas) || at.position.y < lowest)
                {
                    continue;
                }
                NavMesh.CalculatePath(from.position, at.position, NavMesh.AllAreas, path);
                if (path.status != NavMeshPathStatus.PathComplete)
                {
                    continue;
                }
                BaboonBirdAI.baboonCampPosition = at.position;
                Plugin.Log.LogInfo($"Hawk camp: {at.position} (dry and reachable).");
                return;
            }
            Plugin.Log.LogWarning("Hawk camp: no good place found, the game picks the camp.");
        }

        private static bool Ours(SelectableLevel level)
        {
            return level != null && (level == Halcyon.HcLevel.Level || level == Vesper.VpLevel.Level || level == Votive.VtLevel.Level
                                     || level == Pyre.PyLevel.Level || level == Pueblo.PbLevel.Level || level == Gallifrey.GaLevel.Level);
        }
    }
}

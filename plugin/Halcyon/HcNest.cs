using System;
using System.Linq;
using HarmonyLib;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

namespace BowserMod.Halcyon
{
    /// <summary>
    /// O pica-pau faz o ninho no terço de pontos mais longe da nave, e em Halcyon isso é sempre o templo: ele ficava em cima da
    /// entrada principal. Aqui ele tem uma ilhota só dele (âncora HC_Nest), longe das duas entradas e do caminho até o portal.
    /// Quem quiser os ovos atravessa a água. Só roda no host, como no jogo; o ninho já nasce na rede no lugar certo.
    /// </summary>
    [HarmonyPatch(typeof(GiantKiwiAI), "SpawnBirdNest")]
    internal static class HcNest
    {
        private static bool Prefix(GiantKiwiAI __instance, ref AudioSource ___birdNestAmbience)
        {
            if (!Spot(out var at))
            {
                return true;
            }
            var random = new System.Random(StartOfRound.Instance.randomMapSeed + 288);
            var nest = UnityEngine.Object.Instantiate(__instance.birdNestPrefab, at, Quaternion.Euler(0f, random.Next(-180, 180), 0f), RoundManager.Instance.mapPropsContainer.transform);
            nest.GetComponentInChildren<NetworkObject>().Spawn(destroyWithScene: true);
            ___birdNestAmbience = nest.GetComponent<AudioSource>();
            __instance.birdNest = nest;
            __instance.agent.enabled = false;
            __instance.transform.SetPositionAndRotation(nest.transform.position, nest.transform.rotation);
            __instance.agent.enabled = true;
            Plugin.Log.LogInfo($"Halcyon: sapsucker nest on its islet at {nest.transform.position}.");
            return false;
        }

        private static bool Spot(out Vector3 at)
        {
            at = Vector3.zero;
            var moon = HcMoon.Instance;
            var anchor = moon != null ? moon.At("HC_Nest") : null;
            if (anchor == null || anchor == moon.transform)
            {
                return false;
            }
            if (!NavMesh.SamplePosition(anchor.position, out var hit, 5f, NavMesh.AllAreas))
            {
                Plugin.Log.LogWarning("Halcyon: no ground for the nest on the islet, leaving the choice to the game.");
                return false;
            }
            at = hit.position;
            return true;
        }

        /// <summary>Teste: monstros vivos, onde o ninho fica, distâncias e se dá para ir e voltar a pé.</summary>
        public static void Debug(Action<string> log)
        {
            foreach (var g in RoundManager.Instance.SpawnedEnemies.Where(e => e != null).GroupBy(e => e.enemyType.enemyName))
            {
                log($"alive: {g.Key} x{g.Count()} (max {g.First().enemyType.MaxCount})");
            }
            float Door(Vector3 p) => UnityEngine.Object.FindObjectsOfType<EntranceTeleport>().Where(e => e.isEntranceToBuilding).Select(e => Vector3.Distance(e.transform.position, p)).DefaultIfEmpty(-1f).Min();
            if (HcMoon.Instance != null)
            {
                log($"land nodes {HcLand.Nodes().Length} of {GameObject.FindGameObjectsWithTag("OutsideAINode").Length}, nearest to an entrance {HcLand.Nodes().Min(n => Door(n.transform.position)):0} m");
                foreach (var e in RoundManager.Instance.SpawnedEnemies.Where(HcLand.IsSmall))
                {
                    log($"small: {e.enemyType.enemyName} {e.transform.position} {(e.transform.position.y < HcLand.Tide ? "WET" : "dry")}, door {Door(e.transform.position):0} m");
                }
                foreach (var h in UnityEngine.Object.FindObjectsOfType<GrabbableObject>().Where(g => g.itemProperties != null && g.itemProperties.name == "RedLocustHive"))
                {
                    log($"hive: {h.transform.position} {(h.transform.position.y < HcLand.Tide ? "WET" : "dry")}, value {h.scrapValue}, door {Door(h.transform.position):0} m");
                }
            }
            log($"hawk camp {BaboonBirdAI.baboonCampPosition}, planned {(HcCamp.Spot(out var camp) ? camp.ToString() : "none")}, nearest entrance {(UnityEngine.Object.FindObjectsOfType<EntranceTeleport>().Where(e => e.isEntranceToBuilding).Select(e => Vector3.Distance(e.transform.position, camp)).DefaultIfEmpty(-1f).Min()):0} m, camp objects {UnityEngine.Object.FindObjectsOfType<EnemyAINestSpawnObject>().Count(n => n.enemyType != null && n.enemyType.name == "BaboonHawk")}");
            if (!Spot(out var at))
            {
                log("nest: no spot");
                return;
            }
            string Way(Vector3 to)
            {
                var path = new NavMeshPath();
                return NavMesh.SamplePosition(to, out var b, 12f, NavMesh.AllAreas) && NavMesh.CalculatePath(at, b.position, NavMesh.AllAreas, path) ? path.status.ToString() : "none";
            }
            var ship = StartOfRound.Instance.shipLandingPosition.position;
            log($"nest: spot {at}; ship {Vector3.Distance(at, ship):0} m, path {Way(ship)}; trees to peck {Physics.OverlapSphere(at, 20f, 1 << 25).Length}");
            foreach (var e in UnityEngine.Object.FindObjectsOfType<EntranceTeleport>().Where(e => e.isEntranceToBuilding))
            {
                log($"nest: entrance {e.entranceId} {Vector3.Distance(at, e.transform.position):0} m");
            }
            foreach (var k in UnityEngine.Object.FindObjectsOfType<GiantKiwiAI>())
            {
                log($"nest: sapsucker at {k.transform.position}, nest {(k.birdNest != null ? k.birdNest.transform.position.ToString() : "none")}, on navmesh {k.agent.isOnNavMesh}, eggs {UnityEngine.Object.FindObjectsOfType<KiwiBabyItem>().Length}");
            }
        }
    }
}

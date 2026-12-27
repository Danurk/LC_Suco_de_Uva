using System.Linq;
using HarmonyLib;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

namespace BowserMod.Halcyon
{
    /// <summary>
    /// Os baboon hawks juntam sucata num acampamento e atacam quem chega perto. O jogo o põe em qualquer ponto do mapa, até na
    /// porta do templo. Em Halcyon ele fica num destes lugares, conforme a seed: mata do sul, mata do norte ou a praia do
    /// caminho, todos longe das duas entradas. Só o host escolhe, como no jogo.
    /// </summary>
    [HarmonyPatch]
    internal static class HcCamp
    {
        private static readonly Vector2[] Places = { new Vector2(24f, -56f), new Vector2(-6f, -54f), new Vector2(16f, 28f), new Vector2(-116f, 27f) };

        public static bool Spot(out Vector3 at)
        {
            at = Vector3.zero;
            if (HcMoon.Instance == null)
            {
                return false;
            }
            var place = Places[new System.Random(StartOfRound.Instance.randomMapSeed + 11317).Next(0, Places.Length)];
            var node = GameObject.FindGameObjectsWithTag("OutsideAINode").OrderBy(n => (new Vector2(n.transform.position.x, n.transform.position.z) - place).sqrMagnitude).FirstOrDefault();
            if (node == null || !NavMesh.SamplePosition(node.transform.position, out var hit, 5f, NavMesh.AllAreas))
            {
                return false;
            }
            at = hit.position;
            return true;
        }

        /// <summary>O monte de sucata, que só aparece nos dias com 3 ou mais.</summary>
        [HarmonyPrefix]
        [HarmonyPatch(typeof(RoundManager), nameof(RoundManager.SpawnNestObjectForOutsideEnemy))]
        private static bool PlaceCamp(RoundManager __instance, EnemyType enemyType, System.Random randomSeed)
        {
            if (enemyType.name != "BaboonHawk" || !Spot(out var at))
            {
                return true;
            }
            var camp = Object.Instantiate(enemyType.nestSpawnPrefab, at, Quaternion.Euler(0f, randomSeed.Next(-180, 180), 0f));
            camp.GetComponentInChildren<NetworkObject>().Spawn(destroyWithScene: true);
            __instance.enemyNestSpawnObjects.Add(camp.GetComponent<EnemyAINestSpawnObject>());
            enemyType.nestsSpawned++;
            Plugin.Log.LogInfo($"Halcyon: baboon hawk camp at {at}.");
            return false;
        }

        /// <summary>Sem o monte, o primeiro deles escolheria um ponto qualquer.</summary>
        [HarmonyPrefix]
        [HarmonyPatch(typeof(BaboonBirdAI), nameof(BaboonBirdAI.Start))]
        private static void PickCamp()
        {
            if (Net.IsHost && BaboonBirdAI.baboonCampPosition == Vector3.zero && Spot(out var at))
            {
                BaboonBirdAI.baboonCampPosition = at;
            }
        }
    }
}

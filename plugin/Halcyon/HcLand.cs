using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;

namespace BowserMod.Halcyon
{
    /// <summary>
    /// Os pontos onde o jogo solta monstros incluem o fundo da lagoa (os grandes andam por ali) e a porta do templo. Aqui os
    /// bichos de terra nascem só em chão que a maré alta não cobre e longe das duas entradas, e os pequenos (manticoil,
    /// gafanhotos, abelhas com a colmeia, tulip snake, baboon hawk) também só passeiam e pousam nesses pontos.
    /// </summary>
    [HarmonyPatch]
    internal static class HcLand
    {
        public const float Tide = HcMoon.High;
        private const float NodeLift = 0.6f;
        private const float FromEntrance = 35f;

        private static readonly HashSet<string> Small = new HashSet<string> { "Doublewing", "DocileLocustBees", "RedLocustBees", "FlowerSnake", "BaboonHawk" };

        private static GameObject[] land;
        private static bool spawning;

        public static bool IsSmall(EnemyAI e) => e != null && e.enemyType != null && Small.Contains(e.enemyType.name);

        public static GameObject[] Nodes()
        {
            if (land == null || land.Length == 0 || land[0] == null)
            {
                var doors = new[] { HcMoon.Instance.At("HC_PortalFloor").position, HcMoon.Instance.At("HC_FireOut").position };
                land = GameObject.FindGameObjectsWithTag("OutsideAINode")
                    .Where(n => n.transform.position.y - NodeLift > Tide && doors.All(d => Vector3.Distance(d, n.transform.position) > FromEntrance))
                    .OrderBy(n => Vector3.Distance(n.transform.position, StartOfRound.Instance.shipLandingPosition.position)).ToArray();
            }
            return land;
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(RoundManager), "SpawnRandomDaytimeEnemy")]
        [HarmonyPatch(typeof(RoundManager), "SpawnRandomOutsideEnemy")]
        private static void BeforeSpawn() => spawning = HcMoon.Instance != null && Nodes().Length > 0;

        [HarmonyFinalizer]
        [HarmonyPatch(typeof(RoundManager), "SpawnRandomDaytimeEnemy")]
        [HarmonyPatch(typeof(RoundManager), "SpawnRandomOutsideEnemy")]
        private static void AfterSpawn(RoundManager __instance)
        {
            if (spawning)
            {
                // a lista completa volta: os grandes continuam andando pelo mapa todo
                spawning = false;
                __instance.outsideAIDryNodes = __instance.outsideAINodes;
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(RoundManager), nameof(RoundManager.GetOutsideAINodes))]
        private static void AfterNodes(RoundManager __instance)
        {
            if (spawning)
            {
                __instance.outsideAIDryNodes = Nodes();
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(EnemyAI), nameof(EnemyAI.Start))]
        private static void AfterStart(EnemyAI __instance)
        {
            if (HcMoon.Instance != null && IsSmall(__instance) && Nodes().Length > 0)
            {
                // só os pontos da ilha em que ele está: os outros ficam do outro lado da água
                var here = Nodes().Where(n => Joined(__instance.transform.position, n.transform.position, __instance.agentMask)).ToArray();
                __instance.allAINodes = here.Length > 0 ? here : Nodes();
            }
        }

        private static readonly NavMeshPath path = new NavMeshPath();

        /// <summary>Dá para ir a pé de um ponto ao outro, pelos tipos de chão da máscara?</summary>
        private static bool Joined(Vector3 a, Vector3 b, int mask) =>
            NavMesh.SamplePosition(a, out var from, 4f, mask) && NavMesh.SamplePosition(b, out var to, 4f, mask)
            && NavMesh.CalculatePath(from.position, to.position, mask, path) && path.status == NavMeshPathStatus.PathComplete;

        /// <summary>
        /// O jogo espalha cada bicho (e a colmeia) alguns metros em volta do ponto: quem saiu de terra firme não cai na água, nem
        /// em cima de um muro do templo de onde não há descida.
        /// </summary>
        [HarmonyPostfix]
        [HarmonyPatch(typeof(RoundManager), nameof(RoundManager.GetRandomNavMeshPositionInBoxPredictable), typeof(Vector3), typeof(float), typeof(NavMeshHit), typeof(System.Random), typeof(int), typeof(float))]
        private static void StayDry(Vector3 pos, int layerMask, ref Vector3 __result)
        {
            if (HcMoon.Instance == null || pos.y < Tide)
            {
                return;
            }
            bool stranded = __result.y < Tide || (Nodes().Length > 0 && !Joined(Nodes()[0].transform.position, __result, -1));
            if (stranded && NavMesh.SamplePosition(pos, out var hit, 3f, layerMask))
            {
                __result = hit.position;
            }
        }
    }
}

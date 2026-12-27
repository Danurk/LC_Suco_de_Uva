using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;

namespace BowserMod.Halcyon
{
    /// <summary>
    /// A lagoa separa tudo nesta lua e o jogo proíbe o chão de água ao jaguar e ao Old Bird (que até pousa nela e não sai mais).
    /// Aqui os dois atravessam: o Old Bird anda pelo fundo, o jaguar nada com o corpo na superfície. O "nado" do próprio jogo
    /// (10 s de água liberada depois de 15 s parado) largava os bichos presos no meio da lagoa, então fica desligado.
    /// </summary>
    [HarmonyPatch]
    internal static class HcSwim
    {
        private const float TreeRange = 45f, FromShip = 25f;

        private static readonly AccessTools.FieldRef<EnemyAI, float> SwimTimer = AccessTools.FieldRefAccess<EnemyAI, float>("enemySwimTimer");

        private static bool Crosses(EnemyAI e) => HcMoon.Instance != null && (e is PumaAI || e is RadMechAI);

        [HarmonyPostfix]
        [HarmonyPatch(typeof(EnemyAI), nameof(EnemyAI.GetAINodes))]
        private static void AllowWater(EnemyAI __instance)
        {
            if (Crosses(__instance))
            {
                __instance.agentMask |= 1 << NavMesh.GetAreaFromName("Water");
                __instance.agent.areaMask = __instance.agentMask;
            }
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(EnemyAI), nameof(EnemyAI.Update))]
        private static void NoTimedSwim(EnemyAI __instance)
        {
            if (HcMoon.Instance != null)
            {
                SwimTimer(__instance) = 0f;
            }
        }

        /// <summary>O jaguar vive nas árvores: se nasceu longe de todas (no templo, por exemplo), começa o dia na mata.</summary>
        [HarmonyPostfix]
        [HarmonyPatch(typeof(PumaAI), nameof(PumaAI.Start))]
        private static void AfterPumaStart(PumaAI __instance)
        {
            if (HcMoon.Instance == null)
            {
                return;
            }
            __instance.gameObject.AddComponent<Swimmer>().cat = __instance;
            if (!Net.IsHost)
            {
                return;
            }
            var trees = GameObject.FindGameObjectsWithTag("Tree").Select(t => t.transform.position).ToArray();
            var at = __instance.transform.position;
            if (trees.Length == 0 || trees.Any(t => Vector3.Distance(t, at) < TreeRange))
            {
                return;
            }
            var ship = StartOfRound.Instance.shipLandingPosition.position;
            var woods = HcLand.Nodes().Select(n => n.transform.position).Where(n => Vector3.Distance(n, ship) > FromShip && trees.Any(t => Vector3.Distance(t, n) < TreeRange * 0.6f)).ToArray();
            if (woods.Length > 0 && NavMesh.SamplePosition(woods[Random.Range(0, woods.Length)], out var hit, 4f, __instance.agentMask) && __instance.agent.Warp(hit.position))
            {
                __instance.serverPosition = hit.position;
                Plugin.Log.LogInfo($"Halcyon: Feiopar moved from {at} to the woods at {hit.position}.");
            }
        }

        /// <summary>Levanta o jaguar do fundo até a superfície, só em quem controla ele; os outros recebem a posição pronta.</summary>
        private class Swimmer : MonoBehaviour
        {
            private const float Draft = 0.85f, Rise = 2.5f, Pace = 5.5f;

            public PumaAI cat;
            private float rest, lift;

            private void Start() => rest = cat.agent.baseOffset;

            private void LateUpdate()
            {
                var agent = cat.agent;
                if (!cat.IsOwner || !agent.enabled || !agent.isOnNavMesh || cat.isEnemyDead)
                {
                    lift = 0f;
                }
                else
                {
                    float floor = transform.position.y - lift;
                    lift = Mathf.MoveTowards(lift, Mathf.Max(0f, HcMoon.SeaLevel - floor - Draft), Rise * Time.deltaTime);
                    if (HcMoon.SeaLevel - floor > Draft * 0.6f)
                    {
                        // em terra ele chega a 24 m/s; na água isso viraria uma lancha
                        agent.speed = Mathf.Min(agent.speed, Pace);
                    }
                }
                agent.baseOffset = rest + lift / transform.lossyScale.y;
            }
        }
    }
}

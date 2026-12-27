using System.Collections;
using UnityEngine;

namespace BowserMod.Items
{
    /// <summary>
    /// O jogo põe o scrap no ponto do NavMesh + verticalOffset e procura o chão com um raio para baixo dali.
    /// O NavMesh às vezes fica uns centímetros abaixo do piso de verdade: o raio começa debaixo dele, passa
    /// direto e o item cai para o andar de baixo (ou para fora do mapa) ou fica enterrado. Aqui o chão é
    /// procurado de um pouco mais alto, no lugar da queda do jogo (que vê o ponto de partida mudado e desiste).
    /// </summary>
    internal static class SpawnFloor
    {
        private const float Lift = 0.5f;

        /// <summary>Chamar no Start do item, depois do base.Start().</summary>
        public static void Settle(GrabbableObject item)
        {
            if (!item.itemProperties.itemSpawnsOnGround)
            {
                return;
            }
            var lift = Vector3.up * Lift;
            item.startFallingPosition += item.transform.parent != null ? item.transform.parent.InverseTransformVector(lift) : lift;
            item.StartCoroutine(FallNextFrame(item));
        }

        /// <summary>For what comes out of a monster in the middle of a day: it was made in the air and has to come down. Call in Start, after base.Start(); on the ship and in a loaded save it stays where it is.</summary>
        public static void Drop(GrabbableObject item)
        {
            var sor = StartOfRound.Instance;
            if (sor == null || sor.inShipPhase || !sor.shipHasLanded || item.isInShipRoom || item.isHeld || item.isHeldByEnemy)
            {
                return;
            }
            item.startFallingPosition = item.transform.localPosition;
            item.hasHitGround = item.reachedFloorTarget = false;
            item.StartCoroutine(FallNextFrame(item));
        }

        private static IEnumerator FallNextFrame(GrabbableObject item)
        {
            // como o fallToGroundOnFrameDelay do jogo: um quadro depois de aparecer
            yield return null;
            if (item == null || item.isHeld || item.isHeldByEnemy || item.parentObject != null)
            {
                yield break;
            }
            var from = item.transform.position;
            item.FallToGround();
            var floor = item.transform.parent != null ? item.transform.parent.TransformPoint(item.targetFloorPosition) : item.targetFloorPosition;
            Plugin.Log.LogInfo($"{item.itemProperties.itemName} spawned at {from} and lands at {floor} (inside: {item.isInFactory}).");
        }
    }
}

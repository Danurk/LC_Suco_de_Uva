using GameNetcodeStuff;
using UnityEngine;

namespace BowserMod.Items
{
    /// <summary>
    /// O que todo item vestido (boné, distintivo, couraça) precisa enquanto está no corpo de alguém. Para o jogo ele é
    /// um item solto no chão: parado onde foi vestido, era apagado na decolagem, e quem o vestia ficava preso como Mario
    /// ou Leon, sem ter o que tirar.
    /// </summary>
    internal static class WornItem
    {
        /// <summary>
        /// Todo quadro, em todas as cópias do jogo: o item vai junto com quem o veste. Assim cai no lugar certo se a
        /// pessoa sair, é salvo dentro da nave (nos pés: ao carregar, o jogo deixa o item parado onde foi salvo) e conta
        /// como trazido para a nave quando ela entra, como um item do inventário.
        /// </summary>
        public static void Follow(GrabbableObject item, PlayerControllerB wearer)
        {
            if (wearer == null || wearer.isPlayerDead || !wearer.isPlayerControlled)
            {
                return;
            }
            item.transform.position = wearer.transform.position + Vector3.up * item.itemProperties.verticalOffset;
            item.isInFactory = wearer.isInsideFactory;
            if (item.isInShipRoom != wearer.isInHangarShipRoom || item.isInElevator != wearer.isInElevator)
            {
                wearer.SetItemInElevator(wearer.isInHangarShipRoom, wearer.isInElevator, item);
            }
        }

        /// <summary>
        /// Host, na decolagem: quem está vivo a bordo leva o que veste, mesmo do lado de fora da cabine.
        /// True = este item está no corpo de alguém e fica.
        /// </summary>
        public static bool HostKeep(GrabbableObject item)
        {
            var wearer = (item as IWearable)?.Wearer;
            if (wearer == null || wearer.isPlayerDead || !wearer.isPlayerControlled)
            {
                return false;
            }
            wearer.SetItemInElevator(true, true, item);
            return true;
        }

        /// <summary>O item que o jogador local vestia deixou de existir (demitidos, por exemplo)? Aí a transformação acaba.</summary>
        public static bool Gone(GrabbableObject item)
        {
            return !ReferenceEquals(item, null) && item == null && StartOfRound.Instance != null && !GameNetworkManager.Instance.isDisconnecting;
        }
    }
}

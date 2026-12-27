using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace BowserMod.Items
{
    /// <summary>
    /// Itens do mod na nave entre rodadas e no save. O sumiço (save vazio, "coletado 0") vinha dos prefabs
    /// que o LethalLib cria em tempo de execução: hideFlags = HideAndDontSave, que as cópias herdam, e o
    /// FindObjectsOfType do save, da limpeza do fim do dia e da conta do coletado ignora objetos DontSave.
    /// Unhide tira isso das cópias. Ficam de proteção: item do mod dentro da nave volta a ser marcado como
    /// tal antes de decolar, e um aviso se a definição de um item não estiver na lista do jogo ao salvar.
    /// </summary>
    [HarmonyPatch]
    internal static class ShipSave
    {
        /// <summary>
        /// Prefab de rede de um item do mod. O LethalLib deixa o NetworkObject com AutoObjectParentSync ligado
        /// (padrão do Netcode); os itens do jogo vêm com ele desligado. Ligado, o Spawn() de um item que já
        /// nasce dentro da nave (o save carregado instancia com pai elevatorTransform) faz SetParent(null) sem
        /// avisar: o item fica parado no mundo e a nave desce sem ele no pouso. Também desfaria os SetParent
        /// para a nave / propsContainer, que não são NetworkObjects.
        /// DontDestroyWithOwner também é como nos itens do jogo: sem ele, quem sai da partida leva junto (some) todo
        /// item do mod que pegou por último, até os já largados na nave.
        /// </summary>
        public static GameObject CreateItemPrefab(string name)
        {
            var prefab = LethalLib.Modules.NetworkPrefabs.CreateNetworkPrefab(name);
            var net = prefab.GetComponent<Unity.Netcode.NetworkObject>();
            net.AutoObjectParentSync = false;
            net.DontDestroyWithOwner = true;
            return prefab;
        }

        /// <summary>Chamar quando o item nasce (Awake/Start). O prefab, em LethalLibGeneratedPrefabs, fica como está.</summary>
        public static void Unhide(GameObject go)
        {
            if (go.hideFlags != HideFlags.None && go.transform.root.name != "LethalLibGeneratedPrefabs")
            {
                go.hideFlags = HideFlags.None;
            }
        }

        private static IEnumerable<Item> ModItems()
        {
            return new[]
            {
                JacketItem.ItemDef, MarioCapItem.ItemDef, BowserRewards.KeyItem, BowserRewards.StarItem,
                IsaacFigure.ItemDef, PenguinItem.ItemDef, Halcyon.HcTank.ItemDef, Halcyon.HcSuit.ItemDef,
                Pyre.PyChoirHoard.ItemDef, Pyre.PenanceBell.ItemDef, Votive.VtFalcon.Def, Halcyon.HcHeart.Def,
            }.Where(i => i != null);
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(RoundManager), nameof(RoundManager.DespawnPropsAtEndOfRound))]
        private static void BeforeDespawn(bool despawnAllItems)
        {
            var sor = StartOfRound.Instance;
            if (!Net.IsHost || despawnAllItems || sor == null)
            {
                return;
            }
            var defs = new HashSet<Item>(ModItems());
            foreach (var g in Object.FindObjectsByType<GrabbableObject>(FindObjectsSortMode.None))
            {
                if (g == null || WornItem.HostKeep(g) || !defs.Contains(g.itemProperties) || g.isHeld || g.isInShipRoom)
                {
                    continue;
                }
                var pos = g.transform.position;
                bool inside = (sor.shipInnerRoomBounds != null && sor.shipInnerRoomBounds.bounds.Contains(pos)) ||
                              (sor.shipBounds != null && sor.shipBounds.bounds.Contains(pos));
                if (inside)
                {
                    Plugin.Log.LogWarning($"Ship leaving: {g.itemProperties.itemName} is inside the ship but not marked so; keeping it.");
                    g.isInShipRoom = true;
                    g.isInElevator = true;
                }
            }
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(GameNetworkManager), "SaveItemsInShip")]
        private static void BeforeSave()
        {
            var list = StartOfRound.Instance != null && StartOfRound.Instance.allItemsList != null ? StartOfRound.Instance.allItemsList.itemsList : null;
            if (list == null)
            {
                return;
            }
            foreach (var item in ModItems())
            {
                if (!list.Contains(item))
                {
                    Plugin.Log.LogWarning($"Saving the ship: {item.itemName} is not in the game's item list, so it can't be saved.");
                }
            }
        }
    }
}

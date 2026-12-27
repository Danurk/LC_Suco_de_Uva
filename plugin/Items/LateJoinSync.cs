using System.Collections.Generic;
using System.Linq;
using GameNetcodeStuff;
using HarmonyLib;
using Unity.Netcode;

namespace BowserMod.Items
{
    /// <summary>
    /// Quem entra na partida depois (em órbita) não viu os avisos de "vestiu o boné / a jaqueta": para ele o item
    /// aparecia largado e dava para pegar. Assim que o cliente registra as mensagens ele pede o estado; o host
    /// responde só para ele com quem está vestindo o quê (as mesmas mensagens CapWear / JacketWear).
    /// Os Marios e Leons dos outros já aparecem sozinhos (pose a cada tick).
    /// </summary>
    [HarmonyPatch]
    internal static class LateJoinSync
    {
        private static readonly AccessTools.FieldRef<PlayerControllerB, bool> ResendPosition = AccessTools.FieldRefAccess<PlayerControllerB, bool>("updatePositionForNewlyJoinedClient");

        public static void Register()
        {
            Net.On("SyncReq", (sender, r) =>
            {
                if (Net.IsHost && sender != Net.LocalId)
                {
                    ConfigSync.SendTo(sender);
                    SendTo(sender);
                }
            });
            Net.On("PosReq", (sender, r) => Net.ToAll("PosAsk", w => { }, except: sender));
            Net.On("PosAsk", (sender, r) =>
            {
                var me = GameNetworkManager.Instance.localPlayerController;
                if (me != null)
                {
                    ResendPosition(me) = true;
                }
            });
        }

        /// <summary>
        /// Cliente, já com o próprio corpo: pede a posição de todos. Quem está parado não a manda, e sem ela a cópia
        /// dele aqui não fica presa à nave (no pouso, espera lá embaixo). O jogo só pede isso em partidas pela Steam
        /// (SendNewPlayerValuesClientRpc); em LAN, não.
        /// </summary>
        [HarmonyPostfix]
        [HarmonyPatch(typeof(PlayerControllerB), nameof(PlayerControllerB.ConnectClientToPlayerObject))]
        private static void AfterConnect()
        {
            if (Net.Active && !Net.IsHost)
            {
                Net.ToHost("PosReq", w => { });
            }
        }

        /// <summary>Cliente: logo depois de registrar as mensagens (StartOfRound.Start).</summary>
        public static void Request()
        {
            if (Net.Active && !Net.IsHost)
            {
                Net.ToHost("SyncReq", w => { });
            }
        }

        /// <summary>
        /// Host: o jogo monta a lista do que cada um segura com um slot por item. O que está na maleta do Leon é "segurado"
        /// e não está em slot nenhum: a lista desalinhava e quem entrava recebia os itens trocados. A maleta vai por
        /// LeonCase.SendStateTo; aqui os itens dela ficam de fora.
        /// </summary>
        [HarmonyPrefix]
        [HarmonyPatch(typeof(StartOfRound), nameof(StartOfRound.SyncAlreadyHeldObjectsServerRpc))]
        private static void BeforeHeldList(out List<GrabbableObject> __state)
        {
            __state = Leon.LeonCase.AllItems().Where(i => i.isHeld).ToList();
            foreach (var item in __state)
            {
                item.isHeld = false;
            }
        }

        [HarmonyFinalizer]
        [HarmonyPatch(typeof(StartOfRound), nameof(StartOfRound.SyncAlreadyHeldObjectsServerRpc))]
        private static void AfterHeldList(List<GrabbableObject> __state)
        {
            foreach (var item in __state ?? new List<GrabbableObject>())
            {
                item.isHeld = true;
            }
        }

        /// <summary>
        /// Cliente que entrou: o jogo diz o que cada um segura mas não preenche playerHeldBy, e sem ele o item do Leon e
        /// do Mario flutua longe da mão e o tanque ou a couraça guardados não aparecem nas costas.
        /// </summary>
        [HarmonyPostfix]
        [HarmonyPatch(typeof(StartOfRound), nameof(StartOfRound.SyncAlreadyHeldObjectsClientRpc))]
        private static void AfterHeldItems(StartOfRound __instance)
        {
            foreach (var player in __instance.allPlayerScripts)
            {
                foreach (var item in player.ItemSlots.Append(player.ItemOnlySlot))
                {
                    if (item != null && item.isHeld && item.playerHeldBy == null)
                    {
                        item.playerHeldBy = player;
                    }
                }
            }
        }

        private static void SendTo(ulong client)
        {
            int caps = 0, jackets = 0;
            foreach (var obj in Net.Manager.SpawnManager.SpawnedObjectsList)
            {
                if (obj == null)
                {
                    continue;
                }
                ulong id = obj.NetworkObjectId;
                var cap = obj.GetComponent<MarioCapItem>();
                if (cap != null && cap.Wearer != null)
                {
                    byte index = (byte)cap.Wearer.playerClientId;
                    Net.ToClient("CapWear", client, w =>
                    {
                        w.WriteValueSafe(index);
                        w.WriteValueSafe(id);
                    });
                    caps++;
                }
                var jacket = obj.GetComponent<JacketItem>();
                if (jacket != null && jacket.Wearer != null)
                {
                    byte index = (byte)jacket.Wearer.playerClientId;
                    Net.ToClient("JacketWear", client, w =>
                    {
                        w.WriteValueSafe(index);
                        w.WriteValueSafe(id);
                    });
                    jackets++;
                }
            }
            int cased = Leon.LeonCase.SendStateTo(client);
            int golden = Midas.MidasGold.SendStateTo(client) + Midas.MidasCurse.SendStateTo(client) + Midas.MidasCurse.SendStatueNamesTo(client);
            int drill = Company.CompanyDrill.SendStateTo(client) + Company.CompanyFacility.SendStateTo(client);
            MjolnirItem.SendStateTo(client);
            int suits = Halcyon.HcSuit.SendStateTo(client);
            if (caps + jackets + suits + cased + golden + drill > 0)
            {
                Plugin.Log.LogInfo($"Sent {caps} worn cap(s), {jackets} worn badge(s), {suits} worn gravity suit(s), {cased} item(s) in Leon's case, {golden} golden item(s) and the Company drill state ({drill}) to the player who just joined.");
            }
        }
    }
}

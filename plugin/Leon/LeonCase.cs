using System.Collections.Generic;
using System.Reflection;
using GameNetcodeStuff;
using HarmonyLib;
using Unity.Netcode;
using UnityEngine;

namespace BowserMod.Leon
{
    /// <summary>
    /// A maleta do Leon na rede. Os itens dela são do jogador como os que estão no bolso no jogo (pegos pelo
    /// GrabObjectServerRpc, isHeld, isPocketed, escondidos, seguindo a mão), só que fora dos ItemSlots: cabe
    /// quanto couber na grade, sem o limite de 4. Cada cliente sabe quais itens estão na maleta de cada
    /// jogador (Stored), para tratar como o jogo trata os do bolso: morte e desconexão derrubam
    /// (DropAllHeldItems), entrar na nave/facility atualiza isInShipRoom/isInFactory.
    /// O dono manda as operações ao host, que repassa a todos (inclusive ao dono): guardar, passar para a
    /// mão, largar, ir para um slot do inventário (ao tirar a jaqueta).
    /// </summary>
    [HarmonyPatch]
    internal static class LeonCase
    {
        private enum Op : byte
        {
            Stash,
            Hold,
            Drop,
            ToSlot,
        }

        private const byte NoSlot = 255;

        private static readonly Dictionary<int, List<GrabbableObject>> stored = new Dictionary<int, List<GrabbableObject>>();

        private static readonly MethodInfo SwitchSlot = AccessTools.Method(typeof(PlayerControllerB), "SwitchToItemSlot");
        private static readonly MethodInfo DropHeld = AccessTools.Method(typeof(PlayerControllerB), "DropHeldItem");

        public static void RegisterMessages()
        {
            Net.On("LCaseUp", (sender, r) =>
            {
                if (!Net.IsHost)
                {
                    return;
                }
                r.ReadValueSafe(out byte index);
                var p = Player(index);
                if (p == null || p.actualClientId != sender)
                {
                    return;
                }
                r.ReadValueSafe(out byte op);
                r.ReadValueSafe(out ulong id);
                r.ReadValueSafe(out byte slot);
                Net.ToAll("LCase", w =>
                {
                    w.WriteValueSafe(index);
                    w.WriteValueSafe(op);
                    w.WriteValueSafe(id);
                    w.WriteValueSafe(slot);
                });
            });
            Net.On("LCase", (s, r) =>
            {
                r.ReadValueSafe(out byte index);
                r.ReadValueSafe(out byte op);
                r.ReadValueSafe(out ulong id);
                r.ReadValueSafe(out byte slot);
                var p = Player(index);
                var item = Find(id);
                if (p == null || item == null)
                {
                    Plugin.Log.LogWarning($"Leon's case: {(Op)op} for item {id} of player {index} ignored (not found).");
                    return;
                }
                switch ((Op)op)
                {
                    case Op.Stash:
                        Stash(p, item, slot);
                        break;
                    case Op.Hold:
                        Hold(p, item, slot);
                        break;
                    case Op.Drop:
                        Drop(p, item);
                        break;
                    case Op.ToSlot:
                        ToSlot(p, item, slot);
                        break;
                }
            });
        }

        // ------------------------------------------------------------------
        // Dono: pedidos
        // ------------------------------------------------------------------

        /// <summary>Guarda um item que o jogador já tem (na mão ou num slot); restoreSlot volta a segurar o desse slot.</summary>
        public static void SendStash(PlayerControllerB p, GrabbableObject item, int restoreSlot = NoSlot) => Send(p, Op.Stash, item, restoreSlot);

        /// <summary>Tira da maleta para a mão (o slot tem que estar vazio).</summary>
        public static void SendHold(PlayerControllerB p, GrabbableObject item, int slot) => Send(p, Op.Hold, item, slot);

        /// <summary>Larga no chão, aos pés do jogador.</summary>
        public static void SendDrop(PlayerControllerB p, GrabbableObject item) => Send(p, Op.Drop, item, NoSlot);

        /// <summary>
        /// Passa para um slot do inventário do jogo, guardado (ao tirar a jaqueta). Vale na hora no dono: a
        /// jaqueta volta para o inventário no quadro seguinte e não pode escolher o mesmo slot.
        /// </summary>
        public static void SendToSlot(PlayerControllerB p, GrabbableObject item, int slot)
        {
            ToSlot(p, item, slot);
            Send(p, Op.ToSlot, item, slot);
        }

        private static void Send(PlayerControllerB p, Op op, GrabbableObject item, int slot)
        {
            if (p == null || item == null || item.NetworkObject == null)
            {
                return;
            }
            byte index = (byte)p.playerClientId;
            ulong id = item.NetworkObjectId;
            byte s = (byte)Mathf.Clamp(slot, 0, 255);
            Net.ToHost("LCaseUp", w =>
            {
                w.WriteValueSafe(index);
                w.WriteValueSafe((byte)op);
                w.WriteValueSafe(id);
                w.WriteValueSafe(s);
            });
        }

        /// <summary>
        /// Host -> quem acabou de entrar: o que está na maleta de cada Leon (as mesmas mensagens LCase/Stash).
        /// Sem isso, para ele os itens guardados apareciam largados no chão e dava para pegar.
        /// </summary>
        public static int SendStateTo(ulong client)
        {
            int count = 0;
            foreach (var kv in stored)
            {
                byte index = (byte)kv.Key;
                foreach (var item in kv.Value)
                {
                    if (item == null || item.NetworkObject == null || !item.NetworkObject.IsSpawned)
                    {
                        continue;
                    }
                    ulong id = item.NetworkObjectId;
                    Net.ToClient("LCase", client, w =>
                    {
                        w.WriteValueSafe(index);
                        w.WriteValueSafe((byte)Op.Stash);
                        w.WriteValueSafe(id);
                        w.WriteValueSafe(NoSlot);
                    });
                    count++;
                }
            }
            return count;
        }

        /// <summary>Tudo o que está em maletas agora.</summary>
        public static IEnumerable<GrabbableObject> AllItems()
        {
            foreach (var list in stored.Values)
            {
                foreach (var item in list)
                {
                    if (item != null)
                    {
                        yield return item;
                    }
                }
            }
        }

        public static IReadOnlyList<GrabbableObject> Items(PlayerControllerB p)
        {
            return p != null && stored.TryGetValue((int)p.playerClientId, out var list) ? list : (IReadOnlyList<GrabbableObject>)new GrabbableObject[0];
        }

        public static bool Contains(PlayerControllerB p, GrabbableObject item)
        {
            return p != null && stored.TryGetValue((int)p.playerClientId, out var list) && list.Contains(item);
        }

        /// <summary>Primeiro slot do inventário do jogo livre (sem o utilitário), ou -1.</summary>
        public static int FreeSlot(PlayerControllerB p, bool preferCurrent = true)
        {
            if (preferCurrent && p.currentItemSlot >= 0 && p.currentItemSlot < p.ItemSlots.Length && p.ItemSlots[p.currentItemSlot] == null)
            {
                return p.currentItemSlot;
            }
            for (int i = 0; i < p.ItemSlots.Length; i++)
            {
                if (p.ItemSlots[i] == null)
                {
                    return i;
                }
            }
            return -1;
        }

        // ------------------------------------------------------------------
        // Todos os clientes: aplicar
        // ------------------------------------------------------------------

        private static void Stash(PlayerControllerB p, GrabbableObject item, int restoreSlot)
        {
            Detach(p, item);
            item.playerHeldBy = p;
            item.isHeld = true;
            if (item.parentObject == null)
            {
                // quem entrou depois: o item nunca foi pego na frente dele, então não seguia o jogador
                item.parentObject = p.IsOwner ? p.localItemHolder : p.serverItemHolder;
                item.hasHitGround = false;
                item.EnablePhysics(false);
            }
            if (!item.isPocketed)
            {
                item.PocketItem();
            }
            item.isPocketed = true;
            item.EnableItemMeshes(false);
            var list = List(p);
            if (!list.Contains(item))
            {
                list.Add(item);
            }
            if (restoreSlot != NoSlot && restoreSlot < p.ItemSlots.Length && p.ItemSlots[restoreSlot] != null && p.currentlyHeldObjectServer == null)
            {
                SwitchSlot.Invoke(p, new object[] { restoreSlot, null });
            }
        }

        private static void Hold(PlayerControllerB p, GrabbableObject item, int slot)
        {
            List(p).Remove(item);
            if (slot < 0 || slot >= p.ItemSlots.Length || p.ItemSlots[slot] != null)
            {
                slot = FreeSlot(p);
            }
            if (slot < 0)
            {
                // sem lugar na mão: continua na maleta
                List(p).Add(item);
                return;
            }
            item.playerHeldBy = p;
            SwitchSlot.Invoke(p, new object[] { slot, item });
        }

        private static void Drop(PlayerControllerB p, GrabbableObject item)
        {
            List(p).Remove(item);
            Detach(p, item);
            DropHeld.Invoke(p, new object[] { item, true, false, default(Vector3), default(Vector3), default(Vector3), default(Vector3), default(Vector3), false, false });
            if (!item.itemProperties.syncDiscardFunction)
            {
                item.playerHeldBy = null;
            }
            p.carryWeight = Mathf.Clamp(p.carryWeight - (item.itemProperties.weight - 1f), 1f, 10f);
            if (p.IsOwner)
            {
                StartOfRound.Instance.SendChangedWeightEvent();
            }
        }

        private static void ToSlot(PlayerControllerB p, GrabbableObject item, int slot)
        {
            List(p).Remove(item);
            if (slot < 0 || slot >= p.ItemSlots.Length || p.ItemSlots[slot] == item)
            {
                return;
            }
            p.ItemSlots[slot] = item;
            item.isPocketed = true;
            if (p.IsOwner && HUDManager.Instance != null)
            {
                HUDManager.Instance.itemSlotIcons[slot].sprite = item.itemProperties.itemIcon;
                HUDManager.Instance.itemSlotIcons[slot].enabled = true;
            }
        }

        /// <summary>Tira o item dos slots do jogo e da mão (fica no bolso).</summary>
        private static void Detach(PlayerControllerB p, GrabbableObject item)
        {
            for (int i = 0; i < p.ItemSlots.Length; i++)
            {
                if (p.ItemSlots[i] == item)
                {
                    p.ItemSlots[i] = null;
                    if (p.IsOwner && HUDManager.Instance != null)
                    {
                        HUDManager.Instance.itemSlotIcons[i].enabled = false;
                    }
                }
            }
            if (p.ItemOnlySlot == item)
            {
                p.ItemOnlySlot = null;
                if (p.IsOwner && HUDManager.Instance != null)
                {
                    HUDManager.Instance.itemOnlySlotIcon.enabled = false;
                }
            }
            if (p.currentlyHeldObjectServer == item)
            {
                // o slot atual ficou vazio: o jogo guarda o item e solta as mãos
                SwitchSlot.Invoke(p, new object[] { p.currentItemSlot, null });
            }
        }

        private static List<GrabbableObject> List(PlayerControllerB p)
        {
            int key = (int)p.playerClientId;
            if (!stored.TryGetValue(key, out var list))
            {
                stored[key] = list = new List<GrabbableObject>();
            }
            list.RemoveAll(i => i == null);
            return list;
        }

        private static PlayerControllerB Player(int index)
        {
            var all = StartOfRound.Instance != null ? StartOfRound.Instance.allPlayerScripts : null;
            return all != null && index >= 0 && index < all.Length ? all[index] : null;
        }

        private static GrabbableObject Find(ulong id)
        {
            var spawned = Net.Manager != null ? Net.Manager.SpawnManager : null;
            return spawned != null && spawned.SpawnedObjects.TryGetValue(id, out var obj) && obj != null ? obj.GetComponentInChildren<GrabbableObject>() : null;
        }

        // ------------------------------------------------------------------
        // Como o jogo trata os itens do bolso
        // ------------------------------------------------------------------

        /// <summary>Morte e desconexão (todos os clientes): a maleta cai junto com o resto.</summary>
        [HarmonyPostfix]
        [HarmonyPatch(typeof(PlayerControllerB), nameof(PlayerControllerB.DropAllHeldItems))]
        private static void AfterDropAll(PlayerControllerB __instance, bool itemsFall, bool disconnecting)
        {
            if (!stored.TryGetValue((int)__instance.playerClientId, out var list) || list.Count == 0)
            {
                return;
            }
            var items = list.ToArray();
            list.Clear();
            foreach (var item in items)
            {
                if (item == null)
                {
                    continue;
                }
                DropHeld.Invoke(__instance, new object[] { item, itemsFall, disconnecting, default(Vector3), default(Vector3), default(Vector3), default(Vector3), default(Vector3), false, false });
                if (!item.itemProperties.syncDiscardFunction)
                {
                    item.playerHeldBy = null;
                }
            }
            Plugin.Log.LogInfo($"Leon's case: {items.Length} item(s) of {__instance.playerUsername} dropped.");
        }

        /// <summary>Entrou/saiu da nave: os itens da maleta contam como coletados, como os do bolso.</summary>
        [HarmonyPostfix]
        [HarmonyPatch(typeof(PlayerControllerB), nameof(PlayerControllerB.SetAllItemsInElevator))]
        private static void AfterSetAllInElevator(PlayerControllerB __instance, bool inShipRoom, bool inElevator)
        {
            if (!stored.TryGetValue((int)__instance.playerClientId, out var list))
            {
                return;
            }
            foreach (var item in list)
            {
                if (item != null)
                {
                    __instance.SetItemInElevator(inShipRoom, inElevator, item);
                }
            }
        }

        /// <summary>Dentro ou fora da facility, como o jogador.</summary>
        [HarmonyPostfix]
        [HarmonyPatch(typeof(PlayerControllerB), "LateUpdate")]
        private static void AfterPlayerLateUpdate(PlayerControllerB __instance)
        {
            if (stored.Count == 0 || !stored.TryGetValue((int)__instance.playerClientId, out var list))
            {
                return;
            }
            foreach (var item in list)
            {
                if (item != null)
                {
                    item.isInFactory = __instance.isInsideFactory;
                }
            }
        }
    }
}

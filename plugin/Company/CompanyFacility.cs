using System.Globalization;
using BowserMod.Items;
using BowserMod.World;
using GameNetcodeStuff;
using HarmonyLib;
using UnityEngine;

namespace BowserMod.Company
{
    /// <summary>
    /// A instalação escondida atrás da parede que a broca abre. Cada portão precisa de um item para abrir; o primeiro
    /// é a chave do Bowser (a segunda utilidade dela), que fica presa na fechadura: o valor dela vai embora.
    ///
    /// O host decide (o item na mão de quem pediu, a distância até a fechadura) e manda o estado para todos; o estado
    /// vale para o save inteiro, até a equipe ser demitida (junto com a parede).
    /// </summary>
    [HarmonyPatch]
    internal static class CompanyFacility
    {
        private const string SaveKey = "BowserMod.CompanyFacility";
        private const float UseRange = 4.5f;

        /// <summary>Bit 0 = primeiro portão (chave do Bowser); bit 1 = persiana Q-2 (arrombada por uma explosão).</summary>
        public static byte Gates;

        public const int GateQ2 = 1;

        public static bool GateOpen(int gate) => (Gates & (1 << gate)) != 0;

        public static void Register()
        {
            Net.On("CFUse", (sender, r) =>
            {
                r.ReadValueSafe(out byte gate);
                r.ReadValueSafe(out ulong id);
                if (Net.IsHost)
                {
                    HostUse(sender, gate, id);
                }
            });
            Net.On("CFTake", (sender, r) =>
            {
                r.ReadValueSafe(out ulong id);
                CompanyDrill.TakeLocal(id);
            });
            Net.On("CFState", (sender, r) =>
            {
                r.ReadValueSafe(out byte gates);
                if (!Net.IsHost)
                {
                    Gates = gates;
                }
            });
        }

        public static void ResetState() => Gates = 0;

        /// <summary>O item que abre cada portão.</summary>
        public static bool Opens(int gate, GrabbableObject item) => gate == 0 && item is BowserKeyItem;

        /// <summary>Cliente: o jogador local usa o item da mão no portão.</summary>
        public static void Use(PlayerControllerB p, int gate)
        {
            var held = p != null ? p.currentlyHeldObjectServer : null;
            if (held == null || held.NetworkObject == null || !Opens(gate, held))
            {
                return;
            }
            byte g = (byte)gate;
            ulong id = held.NetworkObject.NetworkObjectId;
            Net.ToHost("CFUse", w =>
            {
                w.WriteValueSafe(g);
                w.WriteValueSafe(id);
            });
        }

        private static void HostUse(ulong sender, byte gate, ulong id)
        {
            var facility = HiddenFacility.Instance;
            if (gate > 0 || GateOpen(gate) || facility == null)
            {
                return;
            }
            if (Net.Manager == null || !Net.Manager.SpawnManager.SpawnedObjects.TryGetValue(id, out var obj) || obj == null)
            {
                return;
            }
            var item = obj.GetComponent<GrabbableObject>();
            var holder = item != null ? item.playerHeldBy : null;
            if (!Opens(gate, item) || holder == null || !Net.Owns(sender, (int)holder.playerClientId)
                || Vector3.Distance(holder.transform.position, facility.LockWorld(gate)) > UseRange)
            {
                return;
            }
            Gates |= (byte)(1 << gate);
            Broadcast();
            Net.ToClient("CFTake", sender, w => w.WriteValueSafe(id));
            Plugin.Log.LogInfo($"Company facility: {holder.playerUsername} opened gate {gate + 1} with {item.itemProperties.itemName} (worth {item.scrapValue}, now stuck in the lock).");
        }

        private static void Broadcast()
        {
            byte gates = Gates;
            Net.ToAll("CFState", w => w.WriteValueSafe(gates));
        }

        /// <summary>Host: quem entra depois recebe o estado (LateJoinSync).</summary>
        public static int SendStateTo(ulong client)
        {
            if (Gates == 0)
            {
                return 0;
            }
            byte gates = Gates;
            Net.ToClient("CFState", client, w => w.WriteValueSafe(gates));
            return 1;
        }

        /// <summary>
        /// Qualquer explosão do jogo passa por Landmine.SpawnExplosion (mina, ovo de Páscoa, míssil do Old Bird, a
        /// granada do RE4, raio). Ela roda em todos os clientes; o host decide se pegou na Q-2 e avisa todo mundo.
        /// </summary>
        [HarmonyPostfix]
        [HarmonyPatch(typeof(Landmine), nameof(Landmine.SpawnExplosion))]
        private static void AfterExplosion(Vector3 explosionPosition, float damageRange) => HostBlast(explosionPosition, damageRange);

        internal static void HostBlast(Vector3 explosionPosition, float damageRange)
        {
            try
            {
                var facility = HiddenFacility.Instance;
                if (!Net.IsHost || facility == null || GateOpen(GateQ2) || !facility.BlastHits(explosionPosition, damageRange))
                {
                    return;
                }
                Gates |= (byte)(1 << GateQ2);
                Broadcast();
                Plugin.Log.LogInfo($"Company facility: an explosion at {explosionPosition} (damage range {damageRange:0.0} m) blew shutter Q-2 open.");
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogError("Company facility: explosion check failed: " + e);
            }
        }

        /// <summary>Host (teste): arromba a Q-2 como se uma explosão tivesse pegado nela (abre o portão 1 também).</summary>
        public static void HostBlowQ2()
        {
            if (!Net.IsHost || HiddenFacility.Instance == null)
            {
                Plugin.Log.LogInfo("Company facility: Ctrl+Delete needs the drilled wall first (Shift+Delete).");
                return;
            }
            Gates |= (byte)(1 | (1 << GateQ2));
            Broadcast();
            Plugin.Log.LogInfo("Company facility: shutter Q-2 blown open (debug).");
        }

        /// <summary>Host (teste): fecha todos os portões.</summary>
        public static void HostReset()
        {
            ResetState();
            Broadcast();
        }

        // ---------------------------------------------------------------- save

        [HarmonyPostfix]
        [HarmonyPatch(typeof(StartOfRound), "Awake")]
        private static void OnLobbyAwake() => ResetState();

        [HarmonyPostfix]
        [HarmonyPatch(typeof(GameNetworkManager), "SaveItemsInShip")]
        private static void Save()
        {
            var gnm = GameNetworkManager.Instance;
            if (gnm == null || !gnm.isHostingGame)
            {
                return;
            }
            try
            {
                string file = gnm.currentSaveFileName;
                if (Gates == 0)
                {
                    if (ES3.KeyExists(SaveKey, file))
                    {
                        ES3.DeleteKey(SaveKey, file);
                    }
                    return;
                }
                ES3.Save(SaveKey, ((int)Gates).ToString(CultureInfo.InvariantCulture), file);
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogWarning("Company facility: could not save: " + e.Message);
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(StartOfRound), "LoadShipGrabbableItems")]
        private static void Load()
        {
            ResetState();
            try
            {
                string file = GameNetworkManager.Instance.currentSaveFileName;
                if (ES3.KeyExists(SaveKey, file))
                {
                    Gates = (byte)(int.Parse(ES3.Load<string>(SaveKey, file), CultureInfo.InvariantCulture) & 0xFF);
                    Plugin.Log.LogInfo($"Company facility: loaded (gates {Gates}).");
                }
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogWarning("Company facility: could not load: " + e.Message);
                ResetState();
            }
        }

        /// <summary>Equipe demitida: os portões fecham junto com a parede.</summary>
        [HarmonyPostfix]
        [HarmonyPatch(typeof(GameNetworkManager), "ResetSavedGameValues")]
        private static void OnFired()
        {
            var gnm = GameNetworkManager.Instance;
            if (gnm == null || !gnm.isHostingGame)
            {
                return;
            }
            try
            {
                if (ES3.KeyExists(SaveKey, gnm.currentSaveFileName))
                {
                    ES3.DeleteKey(SaveKey, gnm.currentSaveFileName);
                }
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogWarning("Company facility: could not clear the save: " + e.Message);
            }
            HostReset();
        }
    }
}

using System.Globalization;
using System.Linq;
using BowserMod.World;
using GameNetcodeStuff;
using HarmonyLib;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace BowserMod.Company
{
    internal enum DrillPhase : byte
    {
        /// <summary>Parada no começo do trilho, esperando os 2 aparatos e o interruptor.</summary>
        Idle,
        /// <summary>Interruptor puxado: o motor pega e a cabeça começa a girar.</summary>
        SpinUp,
        /// <summary>Andando pelo trilho até a parede.</summary>
        Moving,
        /// <summary>Encostada na parede, furando.</summary>
        Drilling,
        /// <summary>Furou: dá ré para liberar o buraco.</summary>
        Backing,
        /// <summary>Estacionada, aparatos sem carga, parede aberta.</summary>
        Done,
    }

    /// <summary>
    /// A broca gigante do porão da Company (71-Gordion), que no jogo base fica parada: com 2 aparatos (Apparatus) nos
    /// encaixes do painel e o interruptor puxado, ela anda pelo trilho, fura a parede da Company e dá ré.
    ///
    /// O host decide tudo (encaixar, ligar, cada fase, a distância andada) e manda o estado para todos; cada cliente
    /// monta a broca na própria cena (<see cref="DrillRig"/>) e anima a partir desse estado. O estado vale para o
    /// save inteiro: a parede continua aberta nos próximos dias, até a equipe ser demitida.
    /// </summary>
    [HarmonyPatch]
    internal static class CompanyDrill
    {
        public const string SceneName = "CompanyBuilding";
        private const string SaveKey = "BowserMod.CompanyDrill";
        private const float InsertRange = 8f;
        private const float SyncInterval = 0.25f;

        /// <summary>Bit 0 = encaixe 0, bit 1 = encaixe 1.</summary>
        public static byte Slots;
        public static DrillPhase Phase;
        /// <summary>Metros andados desde o começo do trilho.</summary>
        public static float Travel;
        /// <summary>Quanto da parede já foi furado (0-1).</summary>
        public static float DrillT;

        /// <summary>Host: segundos desde o começo da fase atual.</summary>
        private static float phaseTime;
        private static float syncTimer;

        public static bool Full => Slots == 3;
        public static int Count => (Slots & 1) + ((Slots >> 1) & 1);
        public static bool Running => Phase != DrillPhase.Idle && Phase != DrillPhase.Done;

        public static void Register()
        {
            SceneManager.sceneLoaded += OnSceneLoaded;
            Net.On("CDrillIns", (sender, r) =>
            {
                r.ReadValueSafe(out byte slot);
                r.ReadValueSafe(out ulong id);
                if (Net.IsHost)
                {
                    HostInsert(sender, slot, id);
                }
            });
            Net.On("CDrillTake", (sender, r) =>
            {
                r.ReadValueSafe(out ulong id);
                TakeLocal(id);
            });
            Net.On("CDrillGo", (sender, r) =>
            {
                if (Net.IsHost)
                {
                    HostStart(sender);
                }
            });
            Net.On("CDrill", (sender, r) =>
            {
                r.ReadValueSafe(out byte slots);
                r.ReadValueSafe(out byte phase);
                r.ReadValueSafe(out float travel);
                r.ReadValueSafe(out float drillT);
                if (!Net.IsHost)
                {
                    Slots = slots;
                    Phase = (DrillPhase)phase;
                    Travel = travel;
                    DrillT = drillT;
                }
            });
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (scene.name == SceneName && ModConfig.CompanyDrillEnabled.Value)
            {
                DrillRig.Setup(scene);
            }
        }

        public static void ResetState()
        {
            Slots = 0;
            Phase = DrillPhase.Idle;
            Travel = 0f;
            DrillT = 0f;
            phaseTime = 0f;
        }

        // ---------------------------------------------------------------- cliente

        /// <summary>Cliente: o jogador local põe o aparato da mão no encaixe.</summary>
        public static void Insert(PlayerControllerB p, int slot)
        {
            var held = p != null ? p.currentlyHeldObjectServer : null;
            if (!(held is LungProp) || held.NetworkObject == null)
            {
                return;
            }
            byte s = (byte)slot;
            ulong id = held.NetworkObject.NetworkObjectId;
            Net.ToHost("CDrillIns", w =>
            {
                w.WriteValueSafe(s);
                w.WriteValueSafe(id);
            });
        }

        public static void RequestStart() => Net.ToHost("CDrillGo", w => { });

        /// <summary>O host aceitou o aparato: quem o segura some com ele (mesmo caminho da chave do jogo).</summary>
        internal static void TakeLocal(ulong id)
        {
            var p = PlayerWarp.Local;
            var held = p != null ? p.currentlyHeldObjectServer : null;
            if (held != null && held.NetworkObject != null && held.NetworkObject.NetworkObjectId == id)
            {
                p.DespawnHeldObject();
                // o jogo não apaga as dicas do item que sumiu ("Drop Apparatus" ficava na tela)
                HUDManager.Instance.ClearControlTips();
            }
        }

        // ---------------------------------------------------------------- host

        private static void HostInsert(ulong sender, byte slot, ulong id)
        {
            var rig = DrillRig.Instance;
            if (slot > 1 || Phase != DrillPhase.Idle || (Slots & (1 << slot)) != 0 || rig == null)
            {
                return;
            }
            if (Net.Manager == null || !Net.Manager.SpawnManager.SpawnedObjects.TryGetValue(id, out var obj) || obj == null)
            {
                return;
            }
            var g = obj.GetComponent<GrabbableObject>();
            var holder = g != null ? g.playerHeldBy : null;
            if (!(g is LungProp) || holder == null || !Net.Owns(sender, (int)holder.playerClientId)
                || Vector3.Distance(holder.transform.position, rig.SocketWorld(slot)) > InsertRange)
            {
                return;
            }
            Slots |= (byte)(1 << slot);
            Broadcast(true);
            Net.ToClient("CDrillTake", sender, w => w.WriteValueSafe(id));
            Plugin.Log.LogInfo($"Company drill: {holder.playerUsername} put an apparatus in socket {slot} ({Count}/2).");
        }

        private static void HostStart(ulong sender)
        {
            if (Phase != DrillPhase.Idle || !Full || DrillRig.Instance == null)
            {
                return;
            }
            SetPhase(DrillPhase.SpinUp);
            Plugin.Log.LogInfo("Company drill: started.");
        }

        private static void SetPhase(DrillPhase p)
        {
            Phase = p;
            phaseTime = 0f;
            Broadcast(true);
        }

        /// <summary>Host, a cada frame em que a broca existe: avança a fase atual.</summary>
        public static void HostTick(DrillRig rig, float dt)
        {
            phaseTime += dt;
            switch (Phase)
            {
                case DrillPhase.SpinUp:
                    if (phaseTime >= ModConfig.CompanyDrillSpinUp.Value)
                    {
                        SetPhase(DrillPhase.Moving);
                    }
                    break;
                case DrillPhase.Moving:
                    Travel = Mathf.Min(rig.ContactTravel, Travel + ModConfig.CompanyDrillSpeed.Value * dt);
                    if (Travel >= rig.ContactTravel)
                    {
                        SetPhase(DrillPhase.Drilling);
                        Plugin.Log.LogInfo("Company drill: reached the wall.");
                    }
                    break;
                case DrillPhase.Drilling:
                    DrillT = Mathf.Min(1f, DrillT + dt / Mathf.Max(1f, ModConfig.CompanyDrillSeconds.Value));
                    Travel = rig.ContactTravel + rig.Depth * DrillT;
                    if (DrillT >= 1f)
                    {
                        SetPhase(DrillPhase.Backing);
                        Plugin.Log.LogInfo("Company drill: broke through the wall.");
                    }
                    break;
                case DrillPhase.Backing:
                    // ainda gira um pouco dentro do buraco antes da ré
                    if (phaseTime > DrillRig.BackingPause)
                    {
                        Travel = Mathf.Max(rig.ParkTravel, Travel - DrillRig.BackingSpeed * dt);
                        if (Travel <= rig.ParkTravel)
                        {
                            SetPhase(DrillPhase.Done);
                            Plugin.Log.LogInfo("Company drill: parked, out of power.");
                        }
                    }
                    break;
            }
            if (Running)
            {
                syncTimer -= dt;
                if (syncTimer <= 0f)
                {
                    syncTimer = SyncInterval;
                    Broadcast(false);
                }
            }
        }

        /// <summary>Cliente: entre duas mensagens do host, anda no mesmo ritmo (o host corrige a cada 0,25 s).</summary>
        public static void ClientPredict(DrillRig rig, float dt)
        {
            switch (Phase)
            {
                case DrillPhase.Moving:
                    Travel = Mathf.Min(rig.ContactTravel, Travel + ModConfig.CompanyDrillSpeed.Value * dt);
                    break;
                case DrillPhase.Drilling:
                    DrillT = Mathf.Min(1f, DrillT + dt / Mathf.Max(1f, ModConfig.CompanyDrillSeconds.Value));
                    Travel = rig.ContactTravel + rig.Depth * DrillT;
                    break;
            }
        }

        private static void Broadcast(bool reliable)
        {
            byte slots = Slots, phase = (byte)Phase;
            float travel = Travel, drillT = DrillT;
            Net.ToAll("CDrill", w =>
            {
                w.WriteValueSafe(slots);
                w.WriteValueSafe(phase);
                w.WriteValueSafe(travel);
                w.WriteValueSafe(drillT);
            }, reliable ? NetworkDelivery.Reliable : NetworkDelivery.UnreliableSequenced);
        }

        /// <summary>Host: quem entra depois recebe o estado (LateJoinSync).</summary>
        public static int SendStateTo(ulong client)
        {
            if (Slots == 0 && Phase == DrillPhase.Idle)
            {
                return 0;
            }
            byte slots = Slots, phase = (byte)Phase;
            float travel = Travel, drillT = DrillT;
            Net.ToClient("CDrill", client, w =>
            {
                w.WriteValueSafe(slots);
                w.WriteValueSafe(phase);
                w.WriteValueSafe(travel);
                w.WriteValueSafe(drillT);
            });
            return 1;
        }

        // ---------------------------------------------------------------- teste

        /// <summary>Host (teste): volta tudo ao começo; a cena fecha a parede e devolve a broca ao início.</summary>
        public static void HostReset()
        {
            ResetState();
            Broadcast(true);
            CompanyFacility.HostReset();
            Plugin.Log.LogInfo("Company drill: reset (debug).");
        }

        /// <summary>Host (teste): a broca já usada e estacionada, com a parede furada.</summary>
        public static void HostSkip(DrillRig rig)
        {
            if (Phase == DrillPhase.Done)
            {
                return;
            }
            Slots = 3;
            DrillT = 1f;
            Travel = rig.ParkTravel;
            SetPhase(DrillPhase.Done);
            Plugin.Log.LogInfo("Company drill: skipped to the drilled wall (debug).");
        }

        /// <summary>Host (teste): uma chave do Bowser na frente do jogador.</summary>
        public static void HostSpawnKey(PlayerControllerB p)
        {
            var item = Items.BowserRewards.KeyItem;
            if (item == null)
            {
                return;
            }
            HostSpawnItem(p, item, 100);
        }

        /// <summary>Host (teste): um aparato na frente do jogador.</summary>
        public static void HostSpawnApparatus(PlayerControllerB p)
        {
            var item = ApparatusItem();
            if (item == null || RoundManager.Instance == null)
            {
                Plugin.Log.LogWarning("Company drill: apparatus item not found.");
                return;
            }
            HostSpawnItem(p, item, Mathf.Max(1, (int)(Random.Range(item.minValue, item.maxValue) * RoundManager.Instance.scrapValueMultiplier)));
        }

        private static void HostSpawnItem(PlayerControllerB p, Item item, int value)
        {
            if (RoundManager.Instance == null)
            {
                return;
            }
            var flat = p.transform.forward;
            flat.y = 0f;
            var at = p.transform.position + flat.normalized * 1.5f;
            if (Physics.Raycast(at + Vector3.up * 1.5f, Vector3.down, out var hit, 6f, StartOfRound.Instance.collidersAndRoomMaskAndDefault,
                    QueryTriggerInteraction.Ignore))
            {
                at = hit.point;
            }
            var go = Object.Instantiate(item.spawnPrefab, at + Vector3.up * item.verticalOffset, Quaternion.identity, RoundManager.Instance.spawnedScrapContainer);
            var g = go.GetComponent<GrabbableObject>();
            if (g is LungProp lung)
            {
                lung.isLungDocked = false;
                lung.isLungDockedInElevator = false;
            }
            g.fallTime = 1f;
            g.hasHitGround = true;
            g.isInFactory = false;
            var net = go.GetComponent<NetworkObject>();
            net.Spawn();
            Items.ScrapValue.HostSet(net, value);
        }

        public static Item ApparatusItem()
        {
            var list = StartOfRound.Instance != null && StartOfRound.Instance.allItemsList != null ? StartOfRound.Instance.allItemsList.itemsList : null;
            return list?.FirstOrDefault(i => i != null && i.spawnPrefab != null && i.spawnPrefab.GetComponent<LungProp>() != null);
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
                if (Slots == 0 && Phase == DrillPhase.Idle)
                {
                    if (ES3.KeyExists(SaveKey, file))
                    {
                        ES3.DeleteKey(SaveKey, file);
                    }
                    return;
                }
                string v = string.Join(";", Slots.ToString(CultureInfo.InvariantCulture), ((int)Phase).ToString(CultureInfo.InvariantCulture),
                    Travel.ToString("R", CultureInfo.InvariantCulture), DrillT.ToString("R", CultureInfo.InvariantCulture));
                ES3.Save(SaveKey, v, file);
                Plugin.Log.LogInfo($"Company drill: saved ({v}).");
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogWarning("Company drill: could not save: " + e.Message);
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
                if (!ES3.KeyExists(SaveKey, file))
                {
                    return;
                }
                var parts = ES3.Load<string>(SaveKey, file).Split(';');
                Slots = (byte)(byte.Parse(parts[0], CultureInfo.InvariantCulture) & 3);
                Phase = (DrillPhase)Mathf.Clamp(int.Parse(parts[1], CultureInfo.InvariantCulture), 0, (int)DrillPhase.Done);
                Travel = float.Parse(parts[2], CultureInfo.InvariantCulture);
                DrillT = Mathf.Clamp01(float.Parse(parts[3], CultureInfo.InvariantCulture));
                Plugin.Log.LogInfo($"Company drill: loaded (apparatus {Count}/2, {Phase}).");
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogWarning("Company drill: could not load: " + e.Message);
                ResetState();
            }
        }

        /// <summary>Equipe demitida: a broca volta para o começo e a parede da Company se fecha.</summary>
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
                Plugin.Log.LogWarning("Company drill: could not clear the save: " + e.Message);
            }
            ResetState();
            Broadcast(true);
        }
    }
}

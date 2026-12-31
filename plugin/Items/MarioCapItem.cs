using System.Linq;
using BowserMod.Assets;
using BowserMod.Mario;
using BowserMod.World;
using GameNetcodeStuff;
using HarmonyLib;
using Unity.Netcode;
using UnityEngine;

namespace BowserMod.Items
{
    /// <summary>
    /// Boné do Mario, comprado na loja. Segurando o botão de usar, o jogador ergue o boné (a mesma
    /// animação de braços da máscara do jogo), ele sobe acima da cabeça e desce nela: o jogador vira
    /// Mario. Qualquer dano derruba o boné (cai perto, dá para pegar de novo); a tecla de tirar (TakeOffHold, padrão H) tira.
    /// Enquanto está na cabeça, o item continua existindo na rede, só escondido e sem poder ser pego.
    /// </summary>
    internal class MarioCapItem : GrabbableObject, ITrophy, IWearable
    {
        public static Item ItemDef { get; private set; }

        public GlbModel Model => ModAssets.MarioCap;
        public float Height => 0.26f; // o dobro do tamanho real: no chão a 0.13 m não dava para reconhecer
        public string Jingle => null;
        public bool SpinsOnFloor => false;

        /// <summary>Segundos segurando o botão até o boné chegar na cabeça.</summary>
        private const float PutOnSeconds = 1.3f;
        /// <summary>Parte do tempo subindo até acima da cabeça (o resto é descendo nela).</summary>
        private const float RiseShare = 0.55f;

        /// <summary>O boné guarda o medidor do Mario: tirar e pôr de novo não enche a vida.</summary>
        private int storedWedges = 8;
        private float storedAt;

        private TrophyModel visual;
        private bool warnedInvisible;
        private PlayerControllerB lastHolder;
        private bool holding;
        private float progress;

        /// <summary>Fatias que o Mario terá ao vestir (recupera sozinho enquanto ninguém usa).</summary>
        public int Wedges
        {
            get
            {
                if (storedWedges >= 8)
                {
                    return 8;
                }
                float every = Mathf.Max(1f, ModConfig.MarioCapRecoverSeconds.Value);
                return Mathf.Min(8, storedWedges + (int)((Time.time - storedAt) / every));
            }
        }

        /// <summary>Quem está com o boné na cabeça (null = boné solto, um item normal).</summary>
        public PlayerControllerB Wearer { get; private set; }

        // ------------------------------------------------------------------
        // Registro
        // ------------------------------------------------------------------

        public static void Register()
        {
            var prefab = ShipSave.CreateItemPrefab("BowserMod.MarioCap");
            prefab.layer = 6; // Props
            prefab.tag = "PhysicsProp";
            var box = prefab.AddComponent<BoxCollider>();
            box.size = new Vector3(0.52f, 0.28f, 0.56f);
            box.center = new Vector3(0f, 0.14f, 0f);

            var item = ScriptableObject.CreateInstance<Item>();
            item.name = "BowserMod.MarioCap";
            item.itemName = "Mario's cap";
            item.isScrap = false;
            item.creditsWorth = Mathf.Max(1, ModConfig.MarioCapPrice.Value);
            item.weight = 1.0f;
            item.twoHanded = false;
            item.itemSpawnsOnGround = true;
            item.holdButtonUse = true;
            item.syncUseFunction = false;
            item.requiresBattery = false;
            item.canBeInspected = false;
            item.toolTips = new[] { "Put on : [Hold LMB]" };
            item.restingRotation = Vector3.zero;
            item.verticalOffset = 0.02f;
            item.spawnPrefab = prefab;
            item.meshVariants = new Mesh[0];
            item.materialVariants = new Material[0];

            var cap = prefab.AddComponent<MarioCapItem>();
            cap.itemProperties = item;
            cap.grabbable = true;
            cap.grabbableToEnemies = true;
            prefab.AddComponent<TrophyModel>();

            ScanNode.Create(prefab.transform, new Vector3(0f, 0.1f, 0f), "Mario's cap", "Hold it to put it on", 0, 1, 13);

            var info = ScriptableObject.CreateInstance<TerminalNode>();
            info.name = "BowserMod.MarioCapInfo";
            info.clearPreviousText = true;
            info.displayText = "MARIO'S CAP\n\n" +
                               "Hold [LMB] to put it on and become Mario: jumps, wall kicks, dives, punches.\n\n" +
                               "Mario has the power meter from the original game: hits and high falls drain it, and when it runs out " +
                               "the cap is destroyed and you take the hit. Taken off by hand it keeps the meter and recovers slowly; " +
                               "Mario only heals inside the ship, and his voice carries far.\n\n";
            LethalLib.Modules.Items.RegisterShopItem(item, null, null, info, item.creditsWorth);
            ItemDef = item;

            Net.On("CapWearUp", (s, r) => Relay("CapWear", s, r));
            Net.On("CapOffUp", (s, r) => Relay("CapOff", s, r));
            Net.On("CapWear", (s, r) => OnWear(r));
            Net.On("CapOff", (s, r) => OnOff(r));
        }

        // ------------------------------------------------------------------
        // Item
        // ------------------------------------------------------------------

        public override void Start()
        {
            BowserRewards.FillFromVanilla(itemProperties, "Comedy");
            base.Start();
            visual = GetComponent<TrophyModel>();
        }

        /// <summary>Na mão fica como no chão (a animação de colocar move o modelo no LateUpdate).</summary>
        public bool HeldPose(Bounds model, out Vector3 position, out Quaternion rotation, out float scale)
        {
            position = Vector3.zero;
            rotation = Quaternion.identity;
            scale = 1f;
            return false;
        }

        public Mesh HeldMesh(Mesh mesh) => null;

        public override void ItemActivate(bool used, bool buttonDown = true)
        {
            base.ItemActivate(used, buttonDown);
            if (!IsOwner || playerHeldBy == null || Wearer != null)
            {
                return;
            }
            if (buttonDown && (MarioPlayer.Local != null || Leon.LeonPlayer.Local != null))
            {
                return; // já é Mario (tecla de teste) ou Leon
            }
            if (buttonDown && Wedges < 1)
            {
                World.Hints.Note("The cap needs a few seconds");
                return;
            }
            holding = buttonDown;
            playerHeldBy.activatingItem = buttonDown;
            playerHeldBy.playerBodyAnimator.SetBool("HoldMask", buttonDown);
        }

        public override void EquipItem()
        {
            base.EquipItem();
            lastHolder = playerHeldBy;
        }

        public override void PocketItem()
        {
            CancelHold();
            base.PocketItem();
        }

        public override void DiscardItem()
        {
            CancelHold();
            base.DiscardItem();
        }

        private void CancelHold()
        {
            holding = false;
            if (lastHolder != null && IsOwner)
            {
                lastHolder.activatingItem = false;
                lastHolder.playerBodyAnimator.SetBool("HoldMask", false);
            }
        }

        public override void Update()
        {
            if (Wearer != null)
            {
                KeepHidden();
                return;
            }
            base.Update();
            // solto no chão tem que aparecer (já ficou invisível depois de tirar com a tecla de tirar)
            if (!isHeld && !isPocketed && !isHeldByEnemy && mainObjectRenderer != null && !mainObjectRenderer.enabled)
            {
                if (!warnedInvisible)
                {
                    warnedInvisible = true;
                    Plugin.Log.LogWarning("Mario's cap was on the floor with its model hidden; showing it again.");
                }
                EnableItemMeshes(true);
            }
            // nos outros jogadores a animação dos braços vem pela rede; o boné acompanha o mesmo parâmetro
            bool raising = isHeld && playerHeldBy != null && (IsOwner ? holding : playerHeldBy.playerBodyAnimator.GetBool("HoldMask"));
            progress = raising ? progress + Time.deltaTime / PutOnSeconds : Mathf.Max(0f, progress - Time.deltaTime * 3f);
            if (IsOwner && raising && progress >= 1f)
            {
                PutOn();
            }
        }

        public override void LateUpdate()
        {
            base.LateUpdate();
            WornItem.Follow(this, Wearer);
            if (Wearer != null || progress <= 0f || playerHeldBy == null || visual == null || visual.ModelRoot == null)
            {
                return;
            }
            // o item está na mão (posição do jogo); o modelo sobe acima da cabeça e desce nela
            var head = IsOwner ? playerHeldBy.gameplayCamera.transform : playerHeldBy.playerGlobalHead;
            var forward = Vector3.ProjectOnPlane(head.forward, Vector3.up);
            if (forward.sqrMagnitude < 0.001f)
            {
                forward = playerHeldBy.transform.forward;
            }
            forward.Normalize();
            var top = head.position + Vector3.up * (IsOwner ? 0.12f : 0.3f);
            var above = top + Vector3.up * 0.35f + forward * 0.1f;
            var upright = Quaternion.LookRotation(forward, Vector3.up);
            var root = visual.ModelRoot;
            float p = Mathf.Clamp01(progress);
            if (p < RiseShare)
            {
                float t = Mathf.SmoothStep(0f, 1f, p / RiseShare);
                root.position = Vector3.Lerp(transform.position, above, t);
                root.rotation = Quaternion.Slerp(transform.rotation, upright * Quaternion.Euler(-25f, 0f, 0f), t);
            }
            else
            {
                float t = Mathf.SmoothStep(0f, 1f, (p - RiseShare) / (1f - RiseShare));
                root.position = Vector3.Lerp(above, top, t);
                root.rotation = Quaternion.Slerp(upright * Quaternion.Euler(-25f, 0f, 0f), upright, t);
            }
        }

        /// <summary>Dono: o boné chegou na cabeça. Vira Mario e o item fica "vestido" para todos.</summary>
        private void PutOn()
        {
            var player = playerHeldBy;
            CancelHold();
            progress = 0f;
            if (!MarioPlayer.Begin(player))
            {
                return; // aviso na tela já mostrado (sem ROM, sem chão)
            }
            MarioPlayer.Local.WornCap = this;
            MarioPlayer.Local.SetWedges(Wedges);
            player.DiscardHeldObject();
            ulong id = NetworkObjectId;
            byte index = (byte)player.playerClientId;
            Net.ToHost("CapWearUp", w =>
            {
                w.WriteValueSafe(index);
                w.WriteValueSafe(id);
            });
        }

        /// <summary>O jogo religa malhas e física ao largar o item; com o boné na cabeça ele continua sumido.</summary>
        private void KeepHidden()
        {
            if (Wearer == null || !Wearer.isPlayerControlled && !Wearer.isPlayerDead)
            {
                // dono saiu da partida sem tirar o boné: ele reaparece onde está
                TakeOff(transform.position + Vector3.up, isInShipRoom, isInFactory, storedWedges);
                return;
            }
            grabbable = false;
            grabbableToEnemies = false;
            if (mainObjectRenderer != null && mainObjectRenderer.enabled)
            {
                EnableItemMeshes(false);
                EnablePhysics(false);
            }
        }

        private void SetScanVisible(bool visible)
        {
            var node = GetComponentInChildren<ScanNodeProperties>(true);
            if (node != null)
            {
                node.gameObject.SetActive(visible);
            }
        }

        private void Wear(PlayerControllerB player)
        {
            Wearer = player;
            progress = 0f;
            SetScanVisible(false);
            KeepHidden();
            EnableItemMeshes(false);
            EnablePhysics(false);
            ModAudio.PlayAt("mario_here_we_go", player.transform.position + Vector3.up * 1.5f, 1f, 4f, 30f);
        }

        /// <summary>
        /// O boné sai da cabeça: reaparece em pos e cai no chão como um item largado, ou (fall false) fica
        /// parado na mão esperando o pegar do jogo (TakeOffHold).
        /// </summary>
        private void TakeOff(Vector3 pos, bool inShip, bool inFactory, int wedges, bool fall = true)
        {
            if (Wearer == null && !fall)
            {
                return; // o dono já tirou localmente (eco do host); já está a caminho do inventário
            }
            Wearer = null;
            storedWedges = Mathf.Clamp(wedges, 0, 8);
            storedAt = Time.time;
            grabbable = true;
            grabbableToEnemies = true;
            SetScanVisible(true);
            EnableItemMeshes(true);
            EnablePhysics(true);
            var sor = StartOfRound.Instance;
            transform.SetParent(inShip ? sor.elevatorTransform : sor.propsContainer, true);
            isInElevator = inShip;
            isInShipRoom = inShip;
            isInFactory = inFactory;
            transform.position = pos;
            startFallingPosition = transform.parent != null ? transform.parent.InverseTransformPoint(pos) : pos;
            if (!fall)
            {
                // parado na mão até o GrabObjectClientRpc chegar (sem piscar no lugar antigo nem cair)
                targetFloorPosition = startFallingPosition;
                fallTime = 1f;
                hasHitGround = true;
                return;
            }
            hasHitGround = false;
            FallToGround();
        }

        // ------------------------------------------------------------------
        // Rede
        // ------------------------------------------------------------------

        /// <summary>
        /// Chamado pelo MarioPlayer.End do dono. toInventory (tecla de tirar): o boné volta para o inventário
        /// se houver espaço; senão (ou ao sair de outro jeito) pula da cabeça e cai perto, como no SM64.
        /// </summary>
        public static void SendTakeOff(MarioCapItem cap, PlayerControllerB player, Vector3 marioPosition, int wedges, bool destroy, bool toInventory = false)
        {
            if (cap == null || player == null)
            {
                return;
            }
            bool grab = toInventory && !destroy && TakeOffHold.CanGrab(player, cap);
            Vector3 pos;
            if (grab)
            {
                pos = TakeOffHold.ParkPosition(player, marioPosition + Vector3.up * 1.6f);
            }
            else
            {
                // como no SM64, o boné voa um pouco para o lado
                var side = Random.insideUnitCircle.normalized * 0.6f;
                pos = marioPosition + Vector3.up * 1.6f + new Vector3(side.x, 0f, side.y);
            }
            bool inShip = player.isInHangarShipRoom;
            bool inFactory = player.isInsideFactory;
            bool fall = !grab;
            ulong id = cap.NetworkObjectId;
            byte index = (byte)player.playerClientId;
            Net.ToHost("CapOffUp", w =>
            {
                w.WriteValueSafe(index);
                w.WriteValueSafe(id);
                w.WriteValueSafe(pos);
                w.WriteValueSafe(inShip);
                w.WriteValueSafe(inFactory);
                w.WriteValueSafe((byte)wedges);
                w.WriteValueSafe(destroy);
                w.WriteValueSafe(fall);
            });
            if (grab)
            {
                cap.TakeOff(pos, inShip, inFactory, wedges, fall: false);
                TakeOffHold.ReturnNextFrame(player, cap);
            }
        }

        /// <summary>Host: confere que quem mandou é dono do jogador e repassa a todos (inclusive ele mesmo).</summary>
        private static void Relay(string name, ulong sender, FastBufferReader r)
        {
            if (!Net.IsHost)
            {
                return;
            }
            r.ReadValueSafe(out byte index);
            var players = StartOfRound.Instance != null ? StartOfRound.Instance.allPlayerScripts : null;
            if (players == null || index >= players.Length || players[index].actualClientId != sender)
            {
                return;
            }
            var payload = new byte[r.Length - r.Position];
            r.ReadBytesSafe(ref payload, payload.Length);
            Net.ToAll(name, w =>
            {
                w.WriteValueSafe(index);
                w.WriteBytesSafe(payload);
            });
        }

        private static MarioCapItem Find(ulong id)
        {
            return Net.Manager.SpawnManager.SpawnedObjects.TryGetValue(id, out var obj) && obj != null
                ? obj.GetComponent<MarioCapItem>()
                : null;
        }

        private static void OnWear(FastBufferReader r)
        {
            r.ReadValueSafe(out byte index);
            r.ReadValueSafe(out ulong id);
            var cap = Find(id);
            var player = StartOfRound.Instance.allPlayerScripts.ElementAtOrDefault(index);
            if (cap != null && player != null)
            {
                cap.Wear(player);
            }
        }

        private static void OnOff(FastBufferReader r)
        {
            r.ReadValueSafe(out byte index);
            r.ReadValueSafe(out ulong id);
            r.ReadValueSafe(out Vector3 pos);
            r.ReadValueSafe(out bool inShip);
            r.ReadValueSafe(out bool inFactory);
            r.ReadValueSafe(out byte wedges);
            r.ReadValueSafe(out bool destroy);
            r.ReadValueSafe(out bool fall);
            var cap = Find(id);
            if (cap == null)
            {
                return;
            }
            if (destroy)
            {
                // continua escondido (Wearer) até o host tirar o objeto da rede
                if (Net.IsHost && cap.NetworkObject != null && cap.NetworkObject.IsSpawned)
                {
                    cap.NetworkObject.Despawn(true);
                }
            }
            else
            {
                cap.TakeOff(pos, inShip, inFactory, wedges, fall);
            }
        }
    }

    /// <summary>
    /// O LethalLib cria a palavra "mario's-cap", que nunca casa: o terminal tira a pontuação do que
    /// o jogador digita e, sem acerto exato, fica com o primeiro prefixo de 3+ letras da lista
    /// ("mar" → March). Trocamos por "mario" e um apelido "marios" (de "mario's cap"), ambos exatos.
    /// </summary>
    [HarmonyPatch]
    internal static class MarioCapKeywords
    {
        private const string LethalLibWord = "mario's-cap";
        private const string Word = "mario";
        private const string Alias = "marios";

        [HarmonyPostfix]
        [HarmonyPatch(typeof(Terminal), "Start")]
        private static void AfterTerminalStart(Terminal __instance)
        {
            if (MarioCapItem.ItemDef == null)
            {
                return;
            }
            try
            {
                var keywords = __instance.terminalNodes.allKeywords;
                var main = keywords.FirstOrDefault(k => k.word == LethalLibWord) ?? keywords.FirstOrDefault(k => k.word == Word);
                if (main == null)
                {
                    Plugin.Log.LogWarning("Mario's cap keyword not found in the terminal.");
                    return;
                }
                main.word = Word;
                if (keywords.Any(k => k.word == Alias))
                {
                    return;
                }
                var alias = ScriptableObject.CreateInstance<TerminalKeyword>();
                alias.name = Alias;
                alias.word = Alias;
                alias.isVerb = false;
                alias.defaultVerb = main.defaultVerb;
                __instance.terminalNodes.allKeywords = keywords.Append(alias).ToArray();
                // mesmas respostas de "buy" e "info"
                foreach (var verb in keywords.Where(k => k.isVerb && k.compatibleNouns != null))
                {
                    var extra = verb.compatibleNouns.Where(n => n.noun == main).Select(n => new CompatibleNoun(alias, n.result)).ToArray();
                    if (extra.Length > 0)
                    {
                        verb.compatibleNouns = verb.compatibleNouns.Concat(extra).ToArray();
                    }
                }
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogError("Failed to fix the Mario's cap terminal keyword: " + e);
            }
        }
    }
}

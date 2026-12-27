using System.Linq;
using BowserMod.Assets;
using BowserMod.Leon;
using BowserMod.World;
using GameNetcodeStuff;
using HarmonyLib;
using Unity.Netcode;
using UnityEngine;

namespace BowserMod.Items
{
    /// <summary>
    /// A jaqueta do Leon (RE4 original), comprada na loja: segurando o botão de usar por um instante o
    /// jogador a veste e vira o Leon (LeonPlayer). a tecla de tirar (TakeOffHold) volta para o inventário (cai perto
    /// só sem espaço); se o Leon morre, ela cai onde ele estava. Vestida, continua existindo na rede, só escondida.
    /// Item de uma mão, como o boné do Mario (segura como a máscara do jogo, dobrada na mão; vai no bolso).
    /// </summary>
    internal class JacketItem : GrabbableObject, ITrophy, IWearable
    {
        public static Item ItemDef { get; private set; }

        private const float PutOnSeconds = 1.0f;
        // na mão: o distintivo um pouco maior que o de verdade, para dar para ver em primeira pessoa
        private const float HeldSize = 0.2f;
        private const float HeldLift = 0.08f;
        private const float HeldForward = 0.04f;

        public GlbModel Model => ModAssets.LeonJacket;
        // o distintivo deitado tem 1,2 cm de espessura no arquivo (13 x 17 cm): tamanho real
        public float Height => 0.012f;
        public string Jingle => null;
        public bool SpinsOnFloor => false;

        public PlayerControllerB Wearer { get; private set; }

        private bool holding;
        private float progress;

        public static void Register()
        {
            var prefab = ShipSave.CreateItemPrefab("BowserMod.LeonJacket");
            prefab.layer = 6;
            prefab.tag = "PhysicsProp";
            var box = prefab.AddComponent<BoxCollider>();
            box.size = new Vector3(0.16f, 0.06f, 0.2f);
            box.center = new Vector3(0f, 0.03f, 0f);

            var item = ScriptableObject.CreateInstance<Item>();
            item.name = "BowserMod.LeonJacket";
            item.itemName = "Leon's badge";
            item.isScrap = false;
            item.creditsWorth = Mathf.Max(1, ModConfig.LeonJacketPrice.Value);
            item.weight = 1.01f;
            item.twoHanded = false;
            item.itemSpawnsOnGround = true;
            item.holdButtonUse = true;
            item.syncUseFunction = false;
            item.requiresBattery = false;
            item.canBeInspected = false;
            item.toolTips = new[] { "Pin on : [Hold LMB]" };
            item.restingRotation = Vector3.zero;
            item.verticalOffset = 0.02f;
            item.spawnPrefab = prefab;
            item.meshVariants = new Mesh[0];
            item.materialVariants = new Material[0];

            var jacket = prefab.AddComponent<JacketItem>();
            jacket.itemProperties = item;
            jacket.grabbable = true;
            jacket.grabbableToEnemies = true;
            prefab.AddComponent<TrophyModel>();

            ScanNode.Create(prefab.transform, new Vector3(0f, 0.05f, 0f), "Leon's badge", "Raccoon City Police. Hold it to pin it on", 0, 1, 13);

            var info = ScriptableObject.CreateInstance<TerminalNode>();
            info.name = "BowserMod.LeonJacketInfo";
            info.clearPreviousText = true;
            info.displayText = "LEON'S BADGE\n\n" +
                               "Leon S. Kennedy's Raccoon City Police badge. Hold [LMB] to pin it on and play as Leon from the original Resident Evil 4.\n\n" +
                               "Tank controls: [W] walk, [S] step back, [A]/[D] turn, [Shift] run, [S]+[Shift] quick turn.\n" +
                               "[RMB] aim (Leon can't walk while aiming), [LMB] shoot, [R] reload. [" + ModConfig.LeonSwitchWeaponKey.Value + "] switches between the Punisher and the Shotgun (13 pellets, strong up close, weak far away).\n" +
                               "[E] takes an item into Leon's attaché case (10x6 blocks, no slot limit: place it yourself, [RMB] rotates); [" + ModConfig.LeonCaseKey.Value + "] opens the case ([E] hold an item, [G] drop it).\n" +
                               "Hold [Q] for the knife, [LMB] to slash. Shots can stun monsters: [E] next to one to kick it, " +
                               "or suplex it from behind.\n\n" +
                               "Leon is slower than an employee, gunshots carry far, and only empty hands can fight. Hold [" + TakeOffHold.KeyName + "] to take the badge off: it goes back to your inventory (dropped only if there's no room).\n\n";
            LethalLib.Modules.Items.RegisterShopItem(item, null, null, info, item.creditsWorth);
            ItemDef = item;

            Net.On("JacketWearUp", (s, r) => Relay("JacketWear", s, r));
            Net.On("JacketOffUp", (s, r) => Relay("JacketOff", s, r));
            Net.On("JacketWear", (s, r) => OnWear(r));
            Net.On("JacketOff", (s, r) => OnOff(r));
        }

        public override void Start()
        {
            BowserRewards.FillFromVanilla(itemProperties, "Comedy");
            base.Start();
        }

        public bool HeldPose(Bounds model, out Vector3 position, out Quaternion rotation, out float scale)
        {
            position = Vector3.zero;
            rotation = Quaternion.identity;
            float own = Mathf.Max(model.size.x, Mathf.Max(model.size.y, model.size.z));
            scale = own > 0.001f ? HeldSize / own : 1f;
            position = -model.center * scale;
            return own > 0.001f;
        }

        public Mesh HeldMesh(Mesh mesh) => null;

        /// <summary>
        /// O modelo é deitado (frente para +Y, topo para -Z): na pose da máscara ele aparecia de lado, só a borda.
        /// Na mão, a frente fica virada para quem segura e o topo para cima, acompanhando a vista.
        /// </summary>
        public override void LateUpdate()
        {
            base.LateUpdate();
            WornItem.Follow(this, Wearer);
            var visual = GetComponent<TrophyModel>();
            var root = visual != null ? visual.ModelRoot : null;
            if (root == null || !isHeld || isPocketed || Wearer != null || playerHeldBy == null || Mario.MarioHands.Has(playerHeldBy))
            {
                return;
            }
            var cam = playerHeldBy.gameplayCamera != null ? playerHeldBy.gameplayCamera.transform : playerHeldBy.transform;
            var center = visual.ModelCenter;
            // +Z do modelo vai para baixo (o topo, -Z, para cima) e +Y (a frente) para a câmera
            root.rotation = Quaternion.LookRotation(-cam.up, -cam.forward);
            // o centro caía nos dedos (atravessava a mão): sobe um pouco e vem para a frente da mão,
            // que fica segurando a parte de baixo por trás
            root.position += center - visual.ModelCenter + cam.up * HeldLift - cam.forward * HeldForward;
        }

        public override void ItemActivate(bool used, bool buttonDown = true)
        {
            base.ItemActivate(used, buttonDown);
            if (!IsOwner || playerHeldBy == null || Wearer != null)
            {
                return;
            }
            if (buttonDown && (LeonPlayer.Local != null || Mario.MarioPlayer.Local != null))
            {
                return;
            }
            holding = buttonDown;
            if (!buttonDown)
            {
                progress = 0f;
            }
        }

        public override void PocketItem()
        {
            holding = false;
            progress = 0f;
            base.PocketItem();
        }

        public override void DiscardItem()
        {
            holding = false;
            progress = 0f;
            base.DiscardItem();
        }

        public override void Update()
        {
            if (Wearer != null)
            {
                KeepHidden();
                return;
            }
            base.Update();
            if (IsOwner && holding && isHeld && playerHeldBy != null)
            {
                progress += Time.deltaTime / PutOnSeconds;
                if (progress >= 1f)
                {
                    PutOn();
                }
            }
        }

        /// <summary>Dono: vestiu. Vira o Leon e a jaqueta fica "vestida" para todos.</summary>
        private void PutOn()
        {
            var player = playerHeldBy;
            holding = false;
            progress = 0f;
            if (!LeonPlayer.Begin(player))
            {
                return;
            }
            LeonPlayer.Local.WornJacket = this;
            player.DiscardHeldObject();
            ulong id = NetworkObjectId;
            byte index = (byte)player.playerClientId;
            Net.ToHost("JacketWearUp", w =>
            {
                w.WriteValueSafe(index);
                w.WriteValueSafe(id);
            });
        }

        private void KeepHidden()
        {
            if (Wearer == null || !Wearer.isPlayerControlled && !Wearer.isPlayerDead)
            {
                TakeOff(transform.position + Vector3.up, isInShipRoom, isInFactory);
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
        }

        private void TakeOff(Vector3 pos, bool inShip, bool inFactory, bool fall = true)
        {
            if (Wearer == null && !fall)
            {
                return; // o dono já tirou localmente (eco do host); ela já está a caminho do inventário
            }
            Wearer = null;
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
                // parada na mão até o GrabObjectClientRpc chegar (sem piscar no lugar antigo nem cair)
                targetFloorPosition = startFallingPosition;
                fallTime = 1f;
                hasHitGround = true;
                return;
            }
            hasHitGround = false;
            FallToGround();
        }

        /// <summary>
        /// LeonPlayer.End do dono. toInventory (tecla de tirar): a jaqueta volta para o inventário se houver
        /// espaço (slot utilitário de preferência, como ao pegá-la); senão, ou se o Leon morreu, cai do lado.
        /// </summary>
        public static void SendTakeOff(JacketItem jacket, PlayerControllerB player, Vector3 at, bool toInventory = false)
        {
            if (jacket == null || player == null)
            {
                return;
            }
            bool grab = toInventory && TakeOffHold.CanGrab(player, jacket);
            Vector3 pos;
            if (grab)
            {
                pos = TakeOffHold.ParkPosition(player, at + Vector3.up * 1.2f);
            }
            else
            {
                var side = Random.insideUnitCircle.normalized * 0.5f;
                pos = at + Vector3.up * 1.2f + new Vector3(side.x, 0f, side.y);
            }
            bool inShip = player.isInHangarShipRoom;
            bool inFactory = player.isInsideFactory;
            bool fall = !grab;
            ulong id = jacket.NetworkObjectId;
            byte index = (byte)player.playerClientId;
            Net.ToHost("JacketOffUp", w =>
            {
                w.WriteValueSafe(index);
                w.WriteValueSafe(id);
                w.WriteValueSafe(pos);
                w.WriteValueSafe(inShip);
                w.WriteValueSafe(inFactory);
                w.WriteValueSafe(fall);
            });
            if (grab)
            {
                // já visível e pegável aqui; o pegar sai no quadro seguinte, depois do LeonPlayer.End terminar
                jacket.TakeOff(pos, inShip, inFactory, fall: false);
                TakeOffHold.ReturnNextFrame(player, jacket);
            }
        }

        internal static void Relay(string name, ulong sender, FastBufferReader r)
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

        private static JacketItem Find(ulong id)
        {
            return Net.Manager.SpawnManager.SpawnedObjects.TryGetValue(id, out var obj) && obj != null ? obj.GetComponent<JacketItem>() : null;
        }

        private static void OnWear(FastBufferReader r)
        {
            r.ReadValueSafe(out byte index);
            r.ReadValueSafe(out ulong id);
            var jacket = Find(id);
            var player = StartOfRound.Instance.allPlayerScripts.ElementAtOrDefault(index);
            if (jacket != null && player != null)
            {
                jacket.Wear(player);
            }
        }

        private static void OnOff(FastBufferReader r)
        {
            r.ReadValueSafe(out byte index);
            r.ReadValueSafe(out ulong id);
            r.ReadValueSafe(out Vector3 pos);
            r.ReadValueSafe(out bool inShip);
            r.ReadValueSafe(out bool inFactory);
            r.ReadValueSafe(out bool fall);
            Find(id)?.TakeOff(pos, inShip, inFactory, fall);
        }
    }

    /// <summary>
    /// O LethalLib cria "leon's-badge", que nunca casa no terminal (ver MarioCapKeywords): vira "badge",
    /// com o apelido "leon".
    /// </summary>
    [HarmonyPatch]
    internal static class JacketKeywords
    {
        private const string LethalLibWord = "leon's-badge";
        private const string Word = "badge";
        private const string Alias = "leon";

        [HarmonyPostfix]
        [HarmonyPatch(typeof(Terminal), "Start")]
        private static void AfterTerminalStart(Terminal __instance)
        {
            try
            {
                var keywords = __instance.terminalNodes.allKeywords;
                var main = keywords.FirstOrDefault(k => k.word == LethalLibWord) ?? keywords.FirstOrDefault(k => k.word == Word);
                if (main == null)
                {
                    Plugin.Log.LogWarning("Leon's badge keyword not found in the terminal.");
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
                Plugin.Log.LogError("Failed to fix the Leon's badge terminal keyword: " + e);
            }
        }
    }
}

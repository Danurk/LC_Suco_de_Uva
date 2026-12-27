using System.Collections.Generic;
using System.Linq;
using BowserMod.Assets;
using BowserMod.Items;
using BowserMod.World;
using GameNetcodeStuff;
using HarmonyLib;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace BowserMod.Halcyon
{
    /// <summary>
    /// O que os dois itens de mergulho têm em comum: o modelo feito em Unity (kit da primeira sala do interior) e o
    /// aparecer no corpo de quem os leva guardados, para os outros verem.
    /// </summary>
    internal abstract class HcGear : PhysicsProp
    {
        protected abstract string ModelName { get; }
        protected abstract string Borrow { get; }
        protected abstract Vector3 WornAt { get; }
        protected abstract Vector3 WornTurn { get; }

        protected GameObject Worn { get; private set; }
        private PlayerControllerB wornBy;

        protected static Item Define(string id, string name, Vector3 box, float weight, bool battery)
        {
            var prefab = ShipSave.CreateItemPrefab("BowserMod." + id);
            prefab.layer = 6;
            prefab.tag = "PhysicsProp";
            var c = prefab.AddComponent<BoxCollider>();
            c.size = box;
            c.center = new Vector3(0f, box.y / 2f, 0f);
            var item = ScriptableObject.CreateInstance<Item>();
            item.name = "BowserMod." + id;
            item.itemName = name;
            item.weight = weight;
            item.requiresBattery = battery;
            item.itemSpawnsOnGround = true;
            item.canBeInspected = false;
            item.toolTips = new string[0];
            item.restingRotation = Vector3.zero;
            item.verticalOffset = 0.01f;
            item.spawnPrefab = prefab;
            item.meshVariants = new Mesh[0];
            item.materialVariants = new Material[0];
            return item;
        }

        /// <summary>O primeiro deste tipo que o jogador leva, na mão ou guardado.</summary>
        public static T On<T>(PlayerControllerB p) where T : HcGear
        {
            if (p == null || p.ItemSlots == null)
            {
                return null;
            }
            foreach (var i in p.ItemSlots)
            {
                if (i is T t)
                {
                    return t;
                }
            }
            return p.ItemOnlySlot as T;
        }

        private void Awake()
        {
            ShipSave.Unhide(gameObject);
            if (GetComponent<AudioSource>() == null)
            {
                ModAudio.AddSource(gameObject, 2f, 25f);
            }
        }

        public override void Start()
        {
            BowserRewards.FillFromVanilla(itemProperties, Borrow);
            var src = GetComponent<AudioSource>();
            if (src != null && src.outputAudioMixerGroup == null)
            {
                src.outputAudioMixerGroup = ModAudio.MixerGroup;
            }
            // o jogo não tem como achar o modelo sozinho (ele não está na raiz do item)
            mainObjectRenderer = BuildModel(transform, gameObject.layer);
            base.Start();
        }

        private MeshRenderer BuildModel(Transform parent, int layer)
        {
            var (mesh, materials) = HcDeep.Model(ModelName);
            var g = new GameObject("Model") { layer = layer };
            g.transform.SetParent(parent, false);
            if (mesh == null)
            {
                // sem o LethalLevelLoader não há modelo: um cilindro simples
                var tmp = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                mesh = tmp.GetComponent<MeshFilter>().sharedMesh;
                Destroy(tmp);
                materials = new[] { MaterialFactory.CreateLit("HcGearPlain", null, new Color(0.5f, 0.2f, 0.05f), "OPAQUE", 0.5f, false) };
                g.transform.localPosition = new Vector3(0f, 0.3f, 0f);
                g.transform.localScale = new Vector3(0.22f, 0.3f, 0.22f);
            }
            g.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = g.AddComponent<MeshRenderer>();
            r.sharedMaterials = materials;
            r.shadowCastingMode = ShadowCastingMode.On;
            return r;
        }

        /// <summary>Em que corpo ele aparece agora (null = nenhum).</summary>
        protected virtual PlayerControllerB ShownOn => playerHeldBy != null && isPocketed && !playerHeldBy.isPlayerDead ? playerHeldBy : null;

        public override void LateUpdate()
        {
            base.LateUpdate();
            var by = Transformed(ShownOn) ? null : ShownOn;
            if (by != wornBy)
            {
                wornBy = by;
                if (Worn != null)
                {
                    Destroy(Worn);
                    Worn = null;
                }
                var bone = by != null ? by.upperSpine != null ? by.upperSpine : by.lowerSpine : null;
                if (bone != null)
                {
                    Worn = new GameObject("BowserMod.Worn" + ModelName);
                    Worn.transform.SetParent(bone, false);
                    BuildModel(Worn.transform, 0);
                    OnWorn();
                    if (by == PlayerWarp.Local)
                    {
                        // na primeira pessoa ele taparia a câmera
                        foreach (var r in Worn.GetComponentsInChildren<MeshRenderer>())
                        {
                            r.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
                        }
                    }
                }
            }
            if (Worn != null)
            {
                // o osso tem eixos próprios: a pose é dada no corpo do jogador e seguida pelo osso
                var body = wornBy.thisPlayerBody != null ? wornBy.thisPlayerBody : wornBy.transform;
                Worn.transform.rotation = body.rotation * Quaternion.Euler(WornTurn);
                Worn.transform.position = Worn.transform.parent.position + body.rotation * WornAt;
                var s = Worn.transform.parent.lossyScale;
                Worn.transform.localScale = new Vector3(1f / Mathf.Max(s.x, 0.01f), 1f / Mathf.Max(s.y, 0.01f), 1f / Mathf.Max(s.z, 0.01f)) * WornSize;
            }
        }

        /// <summary>Virou Leon ou Mario: o corpo do funcionário está escondido, e o que se pendura nele flutuaria no ar.</summary>
        private static bool Transformed(PlayerControllerB p) => p != null && (Leon.LeonNet.Drawn(p) || Mario.MarioNet.Drawn(p) || Leon.LeonPlayer.IsLocalLeon(p) || Mario.MarioPlayer.IsLocalMario(p));

        protected virtual float WornSize => 1f;

        protected virtual void OnWorn()
        {
        }

        public override void OnDestroy()
        {
            if (Worn != null)
            {
                Destroy(Worn);
            }
            base.OnDestroy();
        }

        public static bool HeadUnder(PlayerControllerB p) => p != null && p.isUnderwater && p.underwaterCollider != null && p.underwaterCollider.bounds.Contains(p.gameplayCamera.transform.position);
    }

    /// <summary>
    /// Tanque de oxigênio, na loja: enquanto tiver carga, a cabeça debaixo d'água não gasta o fôlego da pessoa, gasta o
    /// tanque. Basta levar consigo. Recarrega no carregador da nave, como as lanternas.
    /// </summary>
    [HarmonyPatch]
    internal class HcTank : HcGear
    {
        public static Item ItemDef { get; private set; }

        protected override string ModelName => "Tank";
        protected override string Borrow => "Pro-flashlight";
        protected override Vector3 WornAt => new Vector3(0f, -0.33f, -0.40f);
        protected override Vector3 WornTurn => new Vector3(0f, 180f, 0f);

        private static AudioSource breath;
        private static float before, tipLeft;
        private static bool warned;

        public static void Register()
        {
            var item = Define("OxygenTank", "Oxygen tank", new Vector3(0.28f, 0.65f, 0.28f), 1.10f, true);
            item.isScrap = false;
            item.creditsWorth = Mathf.Max(1, ModConfig.TankPrice.Value);
            item.batteryUsage = Mathf.Max(5f, ModConfig.TankSeconds.Value);
            // o jogo trata tudo que tem bateria como lanterna: um clique "ligava" o tanque e ele gastava em terra também
            item.automaticallySetUsingPower = false;
            // pendurado pela alça
            item.positionOffset = new Vector3(0.02f, 0.10f, -0.52f);
            item.rotationOffset = new Vector3(90f, 0f, 0f);
            var tank = item.spawnPrefab.AddComponent<HcTank>();
            tank.itemProperties = item;
            tank.grabbable = true;
            tank.grabbableToEnemies = true;
            tank.insertedBattery = new Battery(false, 1f);
            ScanNode.Create(item.spawnPrefab.transform, new Vector3(0f, 0.32f, 0f), "Oxygen tank", "Recharge it in the ship", 0, 1, 13);
            var info = ScriptableObject.CreateInstance<TerminalNode>();
            info.name = "BowserMod.OxygenTankInfo";
            info.clearPreviousText = true;
            info.displayText = "OXYGEN TANK\n\n" +
                               $"About {Mathf.RoundToInt(ModConfig.TankSeconds.Value)} seconds of air for whoever carries it. It works on its own, in the hand or stowed: " +
                               "while your head is under water you breathe from the tank instead of holding your breath. On dry land it uses nothing.\n\n" +
                               "Refill it at the charging coil in the ship.\n\n";
            LethalLib.Modules.Items.RegisterShopItem(item, null, null, info, item.creditsWorth);
            ItemDef = item;
        }

        public override void Update()
        {
            // só AfterBreath gasta o ar; a conta de bateria do jogo fica sempre desligada
            isBeingUsed = false;
            base.Update();
        }

        public float Air => insertedBattery != null && !insertedBattery.empty ? insertedBattery.charge : 0f;

        public override void EquipItem()
        {
            base.EquipItem();
            if (IsOwner && playerHeldBy == PlayerWarp.Local)
            {
                HUDManager.Instance.ChangeControlTipMultiple(new[] { "Works by itself under water" }, true, itemProperties);
            }
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(PlayerControllerB), "SetFaceUnderwaterFilters")]
        private static void BeforeBreath(PlayerControllerB __instance)
        {
            if (__instance != PlayerWarp.Local)
            {
                return;
            }
            before = StartOfRound.Instance.drowningTimer;
            HcDeep.Instance?.FixBreath(__instance);
            if (!__instance.isPlayerDead && before < 0.2f && HeadUnder(__instance) && (HcSuit.Of(__instance) != null || HcHeart.With(__instance) || Best(__instance) != null))
            {
                // com o tanque (ou a couraça) na mão no último segundo, a conta do jogo não chega a zero antes da nossa
                StartOfRound.Instance.drowningTimer = before = 0.2f;
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(PlayerControllerB), "SetFaceUnderwaterFilters")]
        private static void AfterBreath(PlayerControllerB __instance)
        {
            if (__instance != PlayerWarp.Local)
            {
                return;
            }
            bool under = !__instance.isPlayerDead && HeadUnder(__instance);
            if (HcSuit.Breathe(__instance, under))
            {
                // a couraça dá ar sem fim: o tanque fica guardado para quando ela não estiver
                StartOfRound.Instance.drowningTimer = Mathf.Min(1f, before + Time.deltaTime * 0.5f);
                Breathe(false);
                return;
            }
            if (under && HcHeart.With(__instance))
            {
                // the water lets whoever carries the stone of the tides breathe
                StartOfRound.Instance.drowningTimer = Mathf.Min(1f, before + Time.deltaTime * 0.5f);
                Breathe(false);
                return;
            }
            var tank = under ? Best(__instance) : null;
            Breathe(tank != null);
            if (tank == null)
            {
                if (!under)
                {
                    warned = false;
                    tipLeft = 0f;
                }
                return;
            }
            var b = tank.insertedBattery;
            b.charge = Mathf.Max(0f, b.charge - Time.deltaTime / Mathf.Max(5f, ModConfig.TankSeconds.Value));
            StartOfRound.Instance.drowningTimer = Mathf.Min(1f, before + Time.deltaTime * 0.5f);
            if (b.charge <= 0f)
            {
                b.empty = true;
                tank.SyncBatteryServerRpc(0);
                OneShot("tank_low", 0.8f);
                HUDManager.Instance.DisplayStatusEffect("Oxygen tank empty");
                return;
            }
            if (!warned && b.charge < 0.25f)
            {
                warned = true;
                OneShot("tank_low", 0.7f);
            }
            // o resto do ar, de tempos em tempos e sempre no fim
            tipLeft -= Time.deltaTime;
            if (tipLeft <= 0f)
            {
                tipLeft = b.charge < 0.25f ? 2f : 8f;
                HUDManager.Instance.DisplayStatusEffect($"Oxygen tank {Mathf.CeilToInt(b.charge * 100f)}%");
            }
        }

        /// <summary>De dois tanques, o mais vazio primeiro.</summary>
        private static HcTank Best(PlayerControllerB p) => p.ItemSlots.Concat(new[] { p.ItemOnlySlot }).OfType<HcTank>().Where(t => t.Air > 0f).OrderBy(t => t.Air).FirstOrDefault();

        private static void Breathe(bool on)
        {
            if (breath == null)
            {
                if (!on)
                {
                    return;
                }
                var go = new GameObject("BowserMod.TankBreath");
                breath = go.AddComponent<AudioSource>();
                breath.clip = HcDeep.KitClip("tank_breath");
                breath.loop = true;
                breath.playOnAwake = false;
                breath.spatialBlend = 0f;
                breath.volume = 0f;
                breath.outputAudioMixerGroup = ModAudio.MixerGroup;
            }
            HcDeep.Fade(breath, on ? 0.45f * ModAudio.SfxVolume : 0f, 1.5f);
        }

        private static void OneShot(string clip, float volume)
        {
            var c = HcDeep.KitClip(clip);
            if (c != null)
            {
                HUDManager.Instance.UIAudio.PlayOneShot(c, volume);
            }
        }
    }

    /// <summary>
    /// A couraça de quem construiu este lugar, rara, no santuário no fim das ruínas: quem a leva respira debaixo d'água
    /// sem limite, anda, corre e pula lá como em terra, e ela clareia a água em volta. Vale na mão, guardada ou vestida;
    /// vestida (um clique) sai do inventário, e a tecla de tirar (TakeOffHold) a devolve. Quem morre vestido a deixa cair.
    /// Pode ser vendida.
    /// </summary>
    [HarmonyPatch]
    internal class HcSuit : HcGear, IWearable
    {
        public static Item ItemDef { get; private set; }

        protected override string ModelName => "Suit";
        protected override string Borrow => "Large axle";
        protected override Vector3 WornAt => new Vector3(0f, -0.34f, 0.02f);
        protected override Vector3 WornTurn => Vector3.zero;
        protected override float WornSize => 1.45f;

        private Light glow;
        private float shine;
        private static bool felt, told;

        /// <summary>Quem a veste (null = ninguém: no chão, na mão ou guardada).</summary>
        public PlayerControllerB Wearer { get; private set; }

        private static readonly List<HcSuit> worn = new List<HcSuit>();

        protected override PlayerControllerB ShownOn => Wearer != null ? (Wearer.isPlayerDead ? null : Wearer) : base.ShownOn;

        /// <summary>A que vale para este jogador: a vestida ou, senão, uma que ele leve.</summary>
        public static HcSuit Of(PlayerControllerB p)
        {
            foreach (var s in worn)
            {
                if (s != null && s.Wearer == p)
                {
                    return s;
                }
            }
            return On<HcSuit>(p);
        }

        /// <summary>Jogador local, uma vez por quadro: está respirando pela couraça agora? Avisa na primeira vez de cada mergulho.</summary>
        public static bool Breathe(PlayerControllerB p, bool under)
        {
            if (!under)
            {
                told = false;
                return false;
            }
            if (Of(p) == null)
            {
                return false;
            }
            if (!told)
            {
                told = true;
                if (World.Hints.Testing)
                {
                    HUDManager.Instance.DisplayStatusEffect("Gravity suit: you can breathe");
                }
            }
            return true;
        }

        public static void Register()
        {
            Net.On("SuitWearUp", (s, r) => JacketItem.Relay("SuitWear", s, r));
            Net.On("SuitOffUp", (s, r) => JacketItem.Relay("SuitOff", s, r));
            Net.On("SuitWear", (s, r) => OnWear(r));
            Net.On("SuitOff", (s, r) => OnOff(r));
            var item = Define("GravitySuit", "Gravity suit", new Vector3(0.44f, 0.46f, 0.30f), 1.05f, false);
            item.isScrap = true;
            item.itemSpawnsOnGround = false;
            item.minValue = 1;
            item.maxValue = 2;
            item.highestSalePercentage = 80;
            item.syncUseFunction = false;
            item.toolTips = new[] { "Put on : [LMB]", "Breathe under water" };
            item.positionOffset = new Vector3(0.06f, 0.12f, -0.30f);
            item.rotationOffset = new Vector3(90f, 0f, 0f);
            var suit = item.spawnPrefab.AddComponent<HcSuit>();
            suit.itemProperties = item;
            suit.grabbable = true;
            suit.grabbableToEnemies = false;
            ScanNode.Create(item.spawnPrefab.transform, new Vector3(0f, 0.23f, 0f), "Gravity suit", "Value: ???", 2, 1, 13);
            LethalLib.Modules.Items.RegisterItem(item);
            ItemDef = item;
        }

        public static HcSuit HostSpawn(Vector3 at, float yaw, System.Random rnd)
        {
            var go = Instantiate(ItemDef.spawnPrefab, at + Vector3.up * 0.02f, Quaternion.Euler(0f, yaw, 0f), RoundManager.Instance.spawnedScrapContainer);
            var g = go.GetComponent<HcSuit>();
            g.fallTime = 1f;
            g.hasHitGround = true;
            var net = go.GetComponent<NetworkObject>();
            net.Spawn();
            ScrapValue.HostSet(net, rnd.Next(120, 191));
            return g;
        }

        // ------------------------------------------------------------------ vestir e tirar

        public override void ItemActivate(bool used, bool buttonDown = true)
        {
            base.ItemActivate(used, buttonDown);
            var p = playerHeldBy;
            if (!IsOwner || !buttonDown || p == null || p != PlayerWarp.Local || Wearer != null)
            {
                return;
            }
            if (worn.Any(s => s != null && s.Wearer == p))
            {
                World.Hints.Note("Already wearing one");
                return;
            }
            p.DiscardHeldObject();
            Wear(p);
            ulong id = NetworkObjectId;
            byte index = (byte)p.playerClientId;
            Net.ToHost("SuitWearUp", w =>
            {
                w.WriteValueSafe(index);
                w.WriteValueSafe(id);
            });
        }

        public override void Update()
        {
            if (Wearer == null)
            {
                if (worn.Contains(this))
                {
                    // o corpo de quem vestia deixou de existir
                    TakeOff(transform.position + Vector3.up, isInShipRoom, isInElevator, isInFactory);
                }
                base.Update();
                return;
            }
            if (!Wearer.isPlayerControlled && !Wearer.isPlayerDead)
            {
                // saiu da partida vestido: ela fica onde ele estava
                TakeOff(transform.position + Vector3.up, isInShipRoom, isInElevator, isInFactory);
                return;
            }
            KeepHidden();
            if (Wearer != PlayerWarp.Local)
            {
                return;
            }
            if (Wearer.isPlayerDead)
            {
                SendTakeOff(false);
            }
            // de Mario ou de Leon a tecla tira primeiro o boné ou o distintivo
            else if (Mario.MarioPlayer.Local == null && Leon.LeonPlayer.Local == null && TakeOffHold.Poll(Wearer, true))
            {
                SendTakeOff(true);
            }
        }

        private void KeepHidden()
        {
            grabbable = false;
            if (mainObjectRenderer != null && mainObjectRenderer.enabled)
            {
                EnableItemMeshes(false);
                EnablePhysics(false);
            }
        }

        private void SetScanVisible(bool visible)
        {
            // só o que o scanner acerta: o ponto continua ativo, senão o jogo não acha onde escrever o valor
            var node = GetComponentInChildren<ScanNodeProperties>(true);
            var hit = node != null ? node.GetComponent<Collider>() : null;
            if (hit != null)
            {
                hit.enabled = visible;
            }
        }

        private void Wear(PlayerControllerB player)
        {
            Wearer = player;
            if (!worn.Contains(this))
            {
                worn.Add(this);
            }
            SetScanVisible(false);
            KeepHidden();
            WornItem.Follow(this, Wearer);
        }

        private void TakeOff(Vector3 pos, bool inShip, bool inElevator, bool inFactory, bool fall = true)
        {
            if (Wearer == null && !fall)
            {
                return; // eco do host: aqui ela já saiu e está a caminho do inventário
            }
            Wearer = null;
            worn.Remove(this);
            grabbable = true;
            SetScanVisible(true);
            EnableItemMeshes(true);
            EnablePhysics(true);
            var sor = StartOfRound.Instance;
            transform.SetParent(inShip || inElevator ? sor.elevatorTransform : sor.propsContainer, true);
            isInElevator = inElevator;
            isInShipRoom = inShip;
            isInFactory = inFactory;
            transform.position = pos;
            startFallingPosition = transform.parent != null ? transform.parent.InverseTransformPoint(pos) : pos;
            if (!fall)
            {
                // parada na mão até o pegar do jogo chegar
                targetFloorPosition = startFallingPosition;
                fallTime = 1f;
                hasHitGround = true;
                return;
            }
            hasHitGround = false;
            FallToGround();
        }

        /// <summary>Quem veste tirou (volta para o inventário se houver lugar) ou morreu (cai onde estava).</summary>
        private void SendTakeOff(bool toInventory)
        {
            var p = Wearer;
            bool grab = toInventory && TakeOffHold.CanGrab(p, this);
            var pos = grab ? TakeOffHold.ParkPosition(p, transform.position) : transform.position + Vector3.up;
            bool inShip = isInShipRoom, inElevator = isInElevator, inFactory = isInFactory, fall = !grab;
            ulong id = NetworkObjectId;
            byte index = (byte)p.playerClientId;
            Net.ToHost("SuitOffUp", w =>
            {
                w.WriteValueSafe(index);
                w.WriteValueSafe(id);
                w.WriteValueSafe(pos);
                w.WriteValueSafe(inShip);
                w.WriteValueSafe(inElevator);
                w.WriteValueSafe(inFactory);
                w.WriteValueSafe(fall);
            });
            if (Wearer != null)
            {
                TakeOff(pos, inShip, inElevator, inFactory, fall);
            }
            if (grab)
            {
                TakeOffHold.ReturnNextFrame(p, this);
            }
        }

        private static HcSuit Find(ulong id) => Net.Manager.SpawnManager.SpawnedObjects.TryGetValue(id, out var obj) && obj != null ? obj.GetComponent<HcSuit>() : null;

        private static void OnWear(FastBufferReader r)
        {
            r.ReadValueSafe(out byte index);
            r.ReadValueSafe(out ulong id);
            var suit = Find(id);
            var player = StartOfRound.Instance.allPlayerScripts.ElementAtOrDefault(index);
            if (suit != null && player != null)
            {
                suit.Wear(player);
            }
        }

        private static void OnOff(FastBufferReader r)
        {
            r.ReadValueSafe(out byte index);
            r.ReadValueSafe(out ulong id);
            r.ReadValueSafe(out Vector3 pos);
            r.ReadValueSafe(out bool inShip);
            r.ReadValueSafe(out bool inElevator);
            r.ReadValueSafe(out bool inFactory);
            r.ReadValueSafe(out bool fall);
            var suit = Find(id);
            if (suit != null && suit.Wearer != null)
            {
                suit.TakeOff(pos, inShip, inElevator, inFactory, fall);
            }
        }

        /// <summary>Host: conta a quem acabou de entrar quem está vestido.</summary>
        public static int SendStateTo(ulong client)
        {
            int n = 0;
            foreach (var s in worn)
            {
                if (s == null || s.Wearer == null)
                {
                    continue;
                }
                byte index = (byte)s.Wearer.playerClientId;
                ulong id = s.NetworkObjectId;
                Net.ToClient("SuitWear", client, w =>
                {
                    w.WriteValueSafe(index);
                    w.WriteValueSafe(id);
                });
                n++;
            }
            return n;
        }

        public override void OnDestroy()
        {
            worn.Remove(this);
            base.OnDestroy();
        }

        // ------------------------------------------------------------------ brilho

        private static Light MakeGlow(Transform parent)
        {
            var go = new GameObject("SuitGlow");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(0f, 0.75f, 1.1f);
            var l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = new Color(0.62f, 0.48f, 1f);
            var h = go.AddComponent<HDAdditionalLightData>();
            h.SetIntensity(0f, LightUnit.Lumen);
            h.SetRange(13f);
            h.affectsVolumetric = false;
            l.shadows = LightShadows.None;
            l.enabled = false;
            return l;
        }

        private bool bodyless;

        protected override void OnWorn()
        {
            bodyless = false;
            glow = MakeGlow(Worn.transform);
        }

        public override void LateUpdate()
        {
            base.LateUpdate();
            WornItem.Follow(this, Wearer);
            var by = Wearer != null ? Wearer : playerHeldBy;
            bool under = by != null && !by.isPlayerDead && by.isUnderwater;
            shine = Mathf.MoveTowards(shine, under ? 1f : 0f, Time.deltaTime * 0.8f);
            if (Worn == null)
            {
                glow = null;
                return;
            }
            // no corpo do Mario e do Leon a couraça ficaria solta no ar: some o modelo, fica a luz
            bool other = Mario.MarioHands.Has(by);
            if (other != bodyless)
            {
                bodyless = other;
                foreach (var r in Worn.GetComponentsInChildren<MeshRenderer>())
                {
                    r.enabled = !other;
                }
            }
            if (glow != null)
            {
                glow.enabled = shine > 0.01f;
                if (glow.enabled)
                {
                    glow.GetComponent<HDAdditionalLightData>().SetIntensity(260f * shine, LightUnit.Lumen);
                }
            }
        }

        private static readonly AccessTools.FieldRef<PlayerControllerB, int> HinderedPrev = AccessTools.FieldRefAccess<PlayerControllerB, int>("movementHinderedPrev");

        private static bool Eased(PlayerControllerB p) => p == PlayerWarp.Local && p.isUnderwater && p.isMovementHindered > 0 && Of(p) != null;

        /// <summary>O jogo tira a corrida e parte da velocidade de quem estava na água no quadro anterior: com a couraça, não estava.</summary>
        [HarmonyPrefix]
        [HarmonyPatch(typeof(PlayerControllerB), "Update")]
        private static void Weightless(PlayerControllerB __instance)
        {
            if (!Eased(__instance))
            {
                if (__instance == PlayerWarp.Local && !__instance.isUnderwater)
                {
                    felt = false;
                }
                return;
            }
            HinderedPrev(__instance) = 0;
            if (!felt)
            {
                felt = true;
                var c = HcDeep.KitClip("suit_on");
                if (c != null)
                {
                    HUDManager.Instance.UIAudio.PlayOneShot(c, 0.6f);
                }
            }
        }

        /// <summary>O cansaço de andar na água também não vale para ela: a conta é feita no LateUpdate.</summary>
        [HarmonyPrefix]
        [HarmonyPatch(typeof(PlayerControllerB), "LateUpdate")]
        private static void NoStrain(PlayerControllerB __instance, ref int __state)
        {
            __state = Eased(__instance) ? __instance.isMovementHindered : 0;
            if (__state > 0)
            {
                __instance.isMovementHindered = 0;
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(PlayerControllerB), "LateUpdate")]
        private static void StrainBack(PlayerControllerB __instance, int __state)
        {
            if (__state > 0)
            {
                __instance.isMovementHindered = __state;
            }
        }
    }
}

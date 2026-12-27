using BowserMod.Assets;
using BowserMod.World;
using Unity.Netcode;
using UnityEngine;

namespace BowserMod.Items
{
    /// <summary>
    /// O Heart Container que o Bongo Bongo deixa (object_gi_hearts, gGiHeartBorderDL + gGiHeartContainerDL): scrap que
    /// gira no chão como no OoT. Quem pega pela primeira vez recupera a vida toda (o coração a mais do Link).
    /// </summary>
    internal class HeartContainerItem : PhysicsProp, ITrophy
    {
        public static Item ItemDef { get; private set; }

        public GlbModel Model => ModAssets.OotHeart;
        public float Height => 0.4f;
        public string Jingle => null;
        public bool SpinsOnFloor => true;

        private bool healed;

        public static void Register()
        {
            var prefab = ShipSave.CreateItemPrefab("BowserMod.HeartContainer");
            prefab.layer = 6; // Props
            prefab.tag = "PhysicsProp";
            var box = prefab.AddComponent<BoxCollider>();
            box.size = new Vector3(0.45f, 0.42f, 0.2f);
            box.center = new Vector3(0f, 0.21f, 0f);

            var item = ScriptableObject.CreateInstance<Item>();
            item.name = "BowserMod.HeartContainer";
            item.itemName = "Heart Container";
            item.isScrap = true;
            item.weight = 1.04f;
            item.twoHanded = false;
            item.itemSpawnsOnGround = false;
            item.minValue = 1;
            item.maxValue = 2;
            item.spawnPrefab = prefab;
            item.meshVariants = new Mesh[0];
            item.materialVariants = new Material[0];
            item.toolTips = new string[0];
            item.canBeInspected = false;
            item.restingRotation = Vector3.zero;
            item.verticalOffset = 0.3f;
            item.highestSalePercentage = 80;

            var h = prefab.AddComponent<HeartContainerItem>();
            h.itemProperties = item;
            h.grabbable = true;
            h.grabbableToEnemies = true;
            prefab.AddComponent<TrophyModel>();
            ScanNode.Create(prefab.transform, new Vector3(0f, 0.2f, 0f), "Heart Container", "Value: ???", 2, 1, 13);
            LethalLib.Modules.Items.RegisterItem(item);
            ItemDef = item;
        }

        public override void Start()
        {
            BowserRewards.FillFromVanilla(itemProperties, "Golden cup");
            base.Start();
        }

        public bool HeldPose(Bounds model, out Vector3 position, out Quaternion rotation, out float scale)
        {
            rotation = Quaternion.identity;
            scale = 1f;
            position = -model.center;
            return true;
        }

        public Mesh HeldMesh(Mesh mesh) => null;

        public override void EquipItem()
        {
            base.EquipItem();
            var p = playerHeldBy;
            if (!healed && p != null && p == PlayerWarp.Local && !p.isPlayerDead)
            {
                healed = true;
                p.health = 100;
                p.criticallyInjured = false;
                p.bleedingHeavily = false;
                p.playerBodyAnimator.SetBool("Limp", false);
                HUDManager.Instance.UpdateHealthUI(100, false);
                ModAudio.Play2D("oot_bongo_pray", 0.4f);
                World.Hints.Tip("Heart Container", "Your health is fully restored.");
            }
        }

        /// <summary>Host: no chão da sala do Bongo, onde ele derreteu.</summary>
        public static void HostSpawn(Vector3 world)
        {
            if (!Net.IsHost || RoundManager.Instance == null || ItemDef == null)
            {
                return;
            }
            var go = Object.Instantiate(ItemDef.spawnPrefab, world, Quaternion.identity, RoundManager.Instance.spawnedScrapContainer);
            var grabbable = go.GetComponent<GrabbableObject>();
            grabbable.fallTime = 1f;
            grabbable.hasHitGround = true;
            grabbable.isInFactory = true;
            var net = go.GetComponent<NetworkObject>();
            net.Spawn();
            int min = ModConfig.BongoHeartValueMin.Value;
            int max = Mathf.Max(min, ModConfig.BongoHeartValueMax.Value);
            int value = Random.Range(min, max + 1);
            ScrapValue.HostSet(net, value);
            Plugin.Log.LogInfo($"Heart Container spawned in the Bongo Bongo arena, worth {value}.");
        }
    }
}

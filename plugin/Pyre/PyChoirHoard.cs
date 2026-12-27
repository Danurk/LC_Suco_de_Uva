using BowserMod.Assets;
using BowserMod.Items;
using BowserMod.World;
using Unity.Netcode;
using UnityEngine;

namespace BowserMod.Pyre
{
    /// <summary>What The Choir has eaten, pressed into one piece: worth more than it was, heavy, takes both hands, and it smells like everything in it.</summary>
    internal sealed class PyChoirHoard : PhysicsProp, ITrophy
    {
        public static Item ItemDef { get; private set; }

        /// <summary>The lump itself, also seen in the mouth of the one that sleeps.</summary>
        public static GlbModel Look => ModAssets.SwallowedHoard;

        public GlbModel Model => Look;
        public float Height => 0.62f;
        public string Jingle => null;
        public bool SpinsOnFloor => false;

        public static void Register()
        {
            var prefab = ShipSave.CreateItemPrefab("BowserMod.SwallowedHoard");
            prefab.layer = 6;
            prefab.tag = "PhysicsProp";
            var box = prefab.AddComponent<BoxCollider>();
            box.size = new Vector3(0.95f, 0.66f, 0.8f);
            box.center = new Vector3(0f, 0.33f, 0f);
            var item = ScriptableObject.CreateInstance<Item>();
            item.name = "BowserMod.SwallowedHoard";
            item.itemName = "Swallowed Hoard";
            item.isScrap = true;
            item.weight = 1.38f;
            item.twoHanded = true;
            item.twoHandedAnimation = true;
            item.itemSpawnsOnGround = false;
            item.minValue = 1;
            item.maxValue = 2;
            item.spawnPrefab = prefab;
            item.meshVariants = new Mesh[0];
            item.materialVariants = new Material[0];
            item.toolTips = new string[0];
            item.canBeInspected = false;
            item.restingRotation = Vector3.zero;
            item.verticalOffset = 0.02f;
            item.highestSalePercentage = 80;
            var h = prefab.AddComponent<PyChoirHoard>();
            h.itemProperties = item;
            h.grabbable = true;
            h.grabbableToEnemies = true;
            prefab.AddComponent<TrophyModel>();
            ScanNode.Create(prefab.transform, new Vector3(0f, 0.35f, 0f), "Swallowed Hoard", "Value: ???", 2, 1, 13);
            LethalLib.Modules.Items.RegisterItem(item);
            ItemDef = item;
        }

        public override void Start()
        {
            BowserRewards.FillFromVanilla(itemProperties, "V-type engine");
            base.Start();
            SpawnFloor.Drop(this);
        }

        public bool HeldPose(Bounds model, out Vector3 position, out Quaternion rotation, out float scale)
        {
            rotation = Quaternion.identity;
            scale = 0.85f;
            position = -model.center * scale + Vector3.up * 0.12f;
            return true;
        }

        public Mesh HeldMesh(Mesh mesh) => null;

        /// <summary>Host: comes out of the mouth. The number of the new object, 0 = none.</summary>
        public static ulong HostSpawn(Vector3 world, int value)
        {
            if (!Net.IsHost || RoundManager.Instance == null || ItemDef == null)
            {
                return 0;
            }
            var go = Object.Instantiate(ItemDef.spawnPrefab, world, Quaternion.identity, RoundManager.Instance.spawnedScrapContainer);
            var g = go.GetComponent<GrabbableObject>();
            g.isInFactory = false;
            g.hasBeenHeld = true;
            var net = go.GetComponent<NetworkObject>();
            net.Spawn();
            ScrapValue.HostSet(net, value);
            Plugin.Log.LogInfo($"Swallowed Hoard pulled out of The Choir, worth {value}, at {world}.");
            return net.NetworkObjectId;
        }
    }
}

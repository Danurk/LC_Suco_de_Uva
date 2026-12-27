using System.Linq;
using BowserMod.Assets;
using BowserMod.Items;
using BowserMod.World;
using GameNetcodeStuff;
using Unity.Netcode;
using UnityEngine;

namespace BowserMod.Pyre
{
    /// <summary>What somebody left behind inside Solitude: a good price, and a bell that tolls by itself while whoever carries it is far from everybody.</summary>
    internal sealed class PenanceBell : PhysicsProp, ITrophy
    {
        private const float Far = 16f;

        public static Item ItemDef { get; private set; }

        /// <summary>The bell itself, also seen in the wall of the belly.</summary>
        public static GlbModel Look => ModAssets.PenanceBell;

        public GlbModel Model => Look;
        public float Height => 0.36f;
        public string Jingle => null;
        public bool SpinsOnFloor => false;

        private float tollAt;

        public static void Register()
        {
            var prefab = ShipSave.CreateItemPrefab("BowserMod.PenanceBell");
            prefab.layer = 6;
            prefab.tag = "PhysicsProp";
            var box = prefab.AddComponent<BoxCollider>();
            box.size = new Vector3(0.34f, 0.42f, 0.34f);
            box.center = new Vector3(0f, 0.20f, 0f);
            var item = ScriptableObject.CreateInstance<Item>();
            item.name = "BowserMod.PenanceBell";
            item.itemName = "Penance Bell";
            item.isScrap = true;
            item.weight = 1.09f;
            item.itemSpawnsOnGround = false;
            item.minValue = 1;
            item.maxValue = 2;
            item.isConductiveMetal = true;
            item.spawnPrefab = prefab;
            item.meshVariants = new Mesh[0];
            item.materialVariants = new Material[0];
            item.toolTips = new string[0];
            item.canBeInspected = false;
            item.restingRotation = Vector3.zero;
            item.verticalOffset = 0.02f;
            item.highestSalePercentage = 80;
            var b = prefab.AddComponent<PenanceBell>();
            b.itemProperties = item;
            b.grabbable = true;
            b.grabbableToEnemies = true;
            prefab.AddComponent<TrophyModel>();
            ScanNode.Create(prefab.transform, new Vector3(0f, 0.22f, 0f), "Penance Bell", "Value: ???", 2, 1, 13);
            LethalLib.Modules.Items.RegisterItem(item);
            ItemDef = item;
        }

        public static void RegisterMessages()
        {
            Net.On("PyBellAsk", (sender, r) =>
            {
                r.ReadValueSafe(out ulong id);
                if (Net.IsHost)
                {
                    Net.ToAll("PyBell", w => w.WriteValueSafe(id));
                }
            });
            Net.On("PyBell", (sender, r) =>
            {
                r.ReadValueSafe(out ulong id);
                if (Net.Manager.SpawnManager.SpawnedObjects.TryGetValue(id, out var net) && net != null && net.TryGetComponent<PenanceBell>(out var bell))
                {
                    bell.Toll();
                }
            });
        }

        public override void Start()
        {
            BowserRewards.FillFromVanilla(itemProperties, "Bell");
            base.Start();
            SpawnFloor.Drop(this);
            tollAt = Time.time + 6f;
        }

        public override void Update()
        {
            base.Update();
            var p = playerHeldBy;
            if (p == null || !isHeld && !isPocketed || p != PlayerWarp.Local || p.isPlayerDead || Time.time < tollAt || StartOfRound.Instance.inShipPhase || PySol.LocalHeld)
            {
                return;
            }
            var others = StartOfRound.Instance.allPlayerScripts.Where(o => o != p && o.isPlayerControlled && !o.isPlayerDead).ToArray();
            if (others.Any(o => (o.transform.position - p.transform.position).sqrMagnitude < Far * Far))
            {
                tollAt = Time.time + 4f;
                return;
            }
            // whoever plays alone would never have peace
            tollAt = Time.time + (others.Length > 0 ? Random.Range(8f, 13f) : Random.Range(28f, 45f));
            ulong id = NetworkObjectId;
            Net.ToHost("PyBellAsk", w => w.WriteValueSafe(id));
        }

        private void Toll()
        {
            var at = playerHeldBy != null ? playerHeldBy.transform.position + Vector3.up : transform.position;
            ModAudio.PlayAt("penance_bell", at, 0.8f, 4f, 42f);
            if (Net.IsHost)
            {
                RoundManager.Instance.PlayAudibleNoise(at, 24f, 0.75f, 0, false, 1310);
            }
        }

        public bool HeldPose(Bounds model, out Vector3 position, out Quaternion rotation, out float scale)
        {
            rotation = Quaternion.identity;
            scale = 0.8f;
            position = -model.center * scale + new Vector3(0f, -0.05f, 0f);
            return true;
        }

        public Mesh HeldMesh(Mesh mesh) => null;

        /// <summary>Host: came out with somebody.</summary>
        public static void HostSpawn(Vector3 world)
        {
            if (!Net.IsHost || RoundManager.Instance == null || ItemDef == null)
            {
                return;
            }
            var go = Object.Instantiate(ItemDef.spawnPrefab, world, Quaternion.identity, RoundManager.Instance.spawnedScrapContainer);
            go.GetComponent<GrabbableObject>().isInFactory = true;
            var net = go.GetComponent<NetworkObject>();
            net.Spawn();
            int value = Random.Range(120, 186);
            ScrapValue.HostSet(net, value);
            Plugin.Log.LogInfo($"Penance Bell came out of Solitude, worth {value}, at {world}.");
        }
    }
}

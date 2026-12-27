using System.Collections.Generic;
using System.Linq;
using BowserMod.Assets;
using BowserMod.World;
using Unity.Netcode;
using UnityEngine;

namespace BowserMod.Items
{
    /// <summary>
    /// Sucata que só existe nas Backrooms e vale mais que a da facility. Os modelos são montados de peças simples em
    /// cada instância. O preço é buscar no labirinto; alguns ainda cobram no caminho de volta: o tubo e a placa
    /// zumbem fora do bolso (os monstros escutam), e o carpete é pesado e de duas mãos.
    /// </summary>
    internal class BackroomsScrap : PhysicsProp
    {
        private enum Shape
        {
            Bottle,
            Tape,
            Tube,
            Carpet,
            Sign,
        }

        private sealed class Kind
        {
            public string Id, Name;
            public Shape Shape;
            public float Weight;
            public bool TwoHanded, Hums;
            public int Min, Max, Rarity;
            public Vector3 Box;
            public Item Def;
        }

        private static readonly Kind[] Kinds =
        {
            new Kind { Id = "AlmondWater", Name = "Almond Water", Shape = Shape.Bottle, Weight = 1.04f, Min = 60, Max = 110, Rarity = 35, Box = new Vector3(0.2f, 0.4f, 0.2f) },
            new Kind { Id = "LostTape", Name = "Lost VHS Tape", Shape = Shape.Tape, Weight = 1.03f, Min = 90, Max = 160, Rarity = 25, Box = new Vector3(0.3f, 0.1f, 0.2f) },
            new Kind { Id = "LampTube", Name = "Fluorescent Tube", Shape = Shape.Tube, Weight = 1.05f, Hums = true, Min = 130, Max = 200, Rarity = 20, Box = new Vector3(0.14f, 0.14f, 1f) },
            new Kind { Id = "CarpetRoll", Name = "Damp Carpet Roll", Shape = Shape.Carpet, Weight = 1.4f, TwoHanded = true, Min = 220, Max = 320, Rarity = 12, Box = new Vector3(0.4f, 0.4f, 1.1f) },
            new Kind { Id = "ExitSign", Name = "Old Exit Sign", Shape = Shape.Sign, Weight = 1.16f, Hums = true, Min = 280, Max = 420, Rarity = 8, Box = new Vector3(0.6f, 0.26f, 0.1f) },
        };

        private const float HumInterval = 5f;
        private const float HumRange = 14f;
        private static readonly Dictionary<string, Material> materials = new Dictionary<string, Material>();

        private Kind kind;
        private float humLeft;

        public static void Register()
        {
            foreach (var k in Kinds)
            {
                var prefab = ShipSave.CreateItemPrefab("BowserMod." + k.Id);
                prefab.layer = 6;
                prefab.tag = "PhysicsProp";
                var box = prefab.AddComponent<BoxCollider>();
                box.size = k.Box;
                box.center = new Vector3(0f, k.Box.y / 2f, 0f);

                var item = ScriptableObject.CreateInstance<Item>();
                item.name = "BowserMod." + k.Id;
                item.itemName = k.Name;
                item.isScrap = true;
                item.weight = k.Weight;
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
                item.verticalOffset = 0.01f;
                item.highestSalePercentage = 80;
                k.Def = item;

                var scrap = prefab.AddComponent<BackroomsScrap>();
                scrap.itemProperties = item;
                scrap.grabbable = true;
                scrap.grabbableToEnemies = true;

                ScanNode.Create(prefab.transform, new Vector3(0f, k.Box.y / 2f, 0f), k.Name, "Value: ???", 2, 1, 13);
                LethalLib.Modules.Items.RegisterItem(item);
            }
        }

        /// <summary>
        /// Host: sucata normal da lua de hoje (a mesma lista, raridade e multiplicador de valor que a facility usa),
        /// espalhada pelos pontos dados. Soma ao total do dia como a sucata do mod.
        /// </summary>
        public static void HostSpawnMoonScrap(IList<Vector3> spots, int count, string where = "Backrooms", bool inside = true)
        {
            var rm = RoundManager.Instance;
            var level = rm != null ? rm.currentLevel : null;
            if (!Net.IsHost || level == null || level.spawnableScrap == null || spots.Count == 0 || count <= 0)
            {
                return;
            }
            var pool = level.spawnableScrap.Where(s => s != null && s.spawnableItem != null && s.spawnableItem.spawnPrefab != null && s.rarity > 0).ToList();
            if (pool.Count == 0)
            {
                return;
            }
            int sum = pool.Sum(s => s.rarity), total = 0, spawned = 0;
            var left = spots.ToList();
            for (int i = 0; i < count && left.Count > 0; i++)
            {
                int pick = Random.Range(0, left.Count);
                var at = left[pick];
                left.RemoveAt(pick);
                if (Physics.Raycast(at + Vector3.up * 0.5f, Vector3.down, out var floor, 2f, StartOfRound.Instance.collidersAndRoomMaskAndDefault, QueryTriggerInteraction.Ignore))
                {
                    at = floor.point;
                }
                int roll = Random.Range(0, sum);
                var item = pool[0].spawnableItem;
                foreach (var s in pool)
                {
                    item = s.spawnableItem;
                    roll -= s.rarity;
                    if (roll < 0)
                    {
                        break;
                    }
                }
                // a little above the floor: the game looks for the floor from here downwards, and from the floor itself it falls through
                var go = Object.Instantiate(item.spawnPrefab, at + Vector3.up * (0.2f + Mathf.Max(0f, item.verticalOffset)), Quaternion.Euler(item.restingRotation), rm.spawnedScrapContainer);
                var grabbable = go.GetComponent<GrabbableObject>();
                if (grabbable == null)
                {
                    Object.Destroy(go);
                    continue;
                }
                grabbable.fallTime = 0f;
                grabbable.isInFactory = inside;
                var net = go.GetComponent<NetworkObject>();
                net.Spawn();
                int value = Mathf.Max(1, (int)(Random.Range(item.minValue, item.maxValue) * rm.scrapValueMultiplier));
                ScrapValue.HostSet(net, value);
                total += value;
                spawned++;
            }
            Plugin.Log.LogInfo($"{where}: {spawned} normal {level.PlanetName} scrap spawned, worth {total} in all.");
        }

        /// <summary>Host: one of these pieces of the game's own scrap, at this spot, worth what it is worth on this moon.</summary>
        public static void HostSpawnGameItem(string[] names, Vector3 at, string where)
        {
            var rm = RoundManager.Instance;
            if (!Net.IsHost || rm == null)
            {
                return;
            }
            var pool = StartOfRound.Instance.allItemsList.itemsList.Where(i => i != null && i.spawnPrefab != null && i.isScrap && names.Contains(i.itemName)).ToList();
            if (pool.Count == 0)
            {
                Plugin.Log.LogWarning($"{where}: the game has none of {string.Join(", ", names)}.");
                return;
            }
            var item = pool[Random.Range(0, pool.Count)];
            var go = Object.Instantiate(item.spawnPrefab, at + Vector3.up * (0.1f + Mathf.Max(0f, item.verticalOffset)), Quaternion.Euler(item.restingRotation), rm.spawnedScrapContainer);
            var grabbable = go.GetComponent<GrabbableObject>();
            grabbable.fallTime = 0f;
            grabbable.isInFactory = true;
            var net = go.GetComponent<NetworkObject>();
            net.Spawn();
            int value = Mathf.Max(1, (int)(Random.Range(item.minValue, item.maxValue) * rm.scrapValueMultiplier));
            ScrapValue.HostSet(net, value);
            Plugin.Log.LogInfo($"{where}: {item.itemName} worth {value}.");
        }

        /// <summary>Host: espalha a sucata pelos pontos dados (uma vez por dia, quando alguém cai lá).</summary>
        public static void HostSpawn(IList<Vector3> spots, int count)
        {
            if (!Net.IsHost || RoundManager.Instance == null || spots.Count == 0)
            {
                return;
            }
            int total = 0, sum = Kinds.Sum(k => k.Rarity);
            var left = spots.ToList();
            for (int i = 0; i < count && left.Count > 0; i++)
            {
                int pick = Random.Range(0, left.Count);
                var at = left[pick];
                left.RemoveAt(pick);
                // os pontos ficam um pouco acima do chão, para quem cai ali; o item parado fica onde nasceu
                if (Physics.Raycast(at + Vector3.up * 0.5f, Vector3.down, out var floor, 2f, StartOfRound.Instance.collidersAndRoomMaskAndDefault, QueryTriggerInteraction.Ignore))
                {
                    at = floor.point;
                }
                int roll = Random.Range(0, sum);
                var k = Kinds[0];
                foreach (var c in Kinds)
                {
                    k = c;
                    roll -= c.Rarity;
                    if (roll < 0)
                    {
                        break;
                    }
                }
                var go = Object.Instantiate(k.Def.spawnPrefab, at + Vector3.up * k.Def.verticalOffset, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f),
                    RoundManager.Instance.spawnedScrapContainer);
                var grabbable = go.GetComponent<GrabbableObject>();
                grabbable.fallTime = 1f;
                grabbable.hasHitGround = true;
                grabbable.isInFactory = true;
                var net = go.GetComponent<NetworkObject>();
                net.Spawn();
                int value = Mathf.Max(1, Mathf.RoundToInt(Random.Range(k.Min, k.Max + 1) * ModConfig.BackroomsScrapValue.Value));
                ScrapValue.HostSet(net, value);
                total += value;
            }
            Plugin.Log.LogInfo($"Backrooms: {count} scrap spawned, worth {total} in all.");
        }

        private void Awake()
        {
            ShipSave.Unhide(gameObject);
            // GrabbableObject.PlayDropSFX usa a AudioSource da raiz (como nas recompensas do Bowser)
            if (GetComponent<AudioSource>() == null)
            {
                ModAudio.AddSource(gameObject, 2f, 25f);
            }
        }

        public override void Start()
        {
            kind = Kinds.FirstOrDefault(k => k.Def == Midas.MidasGold.Sheet(this));
            BowserRewards.FillFromVanilla(itemProperties, kind != null && kind.TwoHanded ? "Large axle" : "Golden cup");
            if (kind != null && kind.TwoHanded)
            {
                PaperHold.Copy(itemProperties, kind.Name);
            }
            var src = GetComponent<AudioSource>();
            if (src != null && src.outputAudioMixerGroup == null)
            {
                src.outputAudioMixerGroup = ModAudio.MixerGroup;
            }
            base.Start();
            if (kind != null)
            {
                BuildModel();
            }
        }

        private static Material Mat(string name, Color color, bool glow = false)
        {
            if (!materials.TryGetValue(name, out var m) || m == null)
            {
                if (glow)
                {
                    m = MaterialFactory.CreateUnlitCutout("Backrooms" + name, null);
                    m.SetColor("_UnlitColor", color);
                }
                else
                {
                    m = MaterialFactory.CreateLit("Backrooms" + name, null, color, "OPAQUE", 0.5f, false);
                }
                materials[name] = m;
            }
            return m;
        }

        private void BuildModel()
        {
            switch (kind.Shape)
            {
                case Shape.Bottle:
                    Part(PrimitiveType.Cylinder, new Vector3(0f, 0.14f, 0f), new Vector3(0.14f, 0.14f, 0.14f), Mat("Bottle", new Color(0.88f, 0.78f, 0.55f)));
                    Part(PrimitiveType.Cylinder, new Vector3(0f, 0.31f, 0f), new Vector3(0.06f, 0.04f, 0.06f), Mat("Cap", new Color(0.8f, 0.8f, 0.82f)));
                    break;
                case Shape.Tape:
                    Part(PrimitiveType.Cube, new Vector3(0f, 0.04f, 0f), new Vector3(0.28f, 0.05f, 0.18f), Mat("Tape", new Color(0.05f, 0.05f, 0.06f)));
                    Part(PrimitiveType.Cube, new Vector3(0f, 0.068f, 0f), new Vector3(0.2f, 0.005f, 0.09f), Mat("Label", new Color(0.86f, 0.82f, 0.7f)));
                    break;
                case Shape.Tube:
                    Part(PrimitiveType.Capsule, new Vector3(0f, 0.07f, 0f), new Vector3(0.06f, 0.48f, 0.06f), Mat("Tube", new Color(1.4f, 1.35f, 1.15f), true), Quaternion.Euler(90f, 0f, 0f));
                    break;
                case Shape.Carpet:
                    Part(PrimitiveType.Cylinder, new Vector3(0f, 0.18f, 0f), new Vector3(0.34f, 0.52f, 0.34f), Mat("Carpet", new Color(0.56f, 0.46f, 0.25f)), Quaternion.Euler(90f, 0f, 0f));
                    break;
                case Shape.Sign:
                    Part(PrimitiveType.Cube, new Vector3(0f, 0.12f, 0f), new Vector3(0.56f, 0.22f, 0.07f), Mat("SignBox", new Color(0.1f, 0.1f, 0.1f)));
                    Part(PrimitiveType.Cube, new Vector3(0f, 0.12f, 0f), new Vector3(0.48f, 0.15f, 0.08f), Mat("SignFace", new Color(0.12f, 1.4f, 0.45f), true));
                    break;
            }
        }

        private void Part(PrimitiveType type, Vector3 position, Vector3 size, Material material, Quaternion? rotation = null)
        {
            var part = GameObject.CreatePrimitive(type);
            Destroy(part.GetComponent<Collider>());
            part.layer = gameObject.layer;
            part.transform.SetParent(transform, false);
            part.transform.localPosition = position;
            part.transform.localRotation = rotation ?? Quaternion.identity;
            part.transform.localScale = size;
            var r = part.GetComponent<MeshRenderer>();
            r.sharedMaterial = material;
            if (mainObjectRenderer == null)
            {
                mainObjectRenderer = r;
            }
        }

        public override void Update()
        {
            base.Update();
            if (kind == null || !kind.Hums || !Net.IsHost || isPocketed)
            {
                return;
            }
            humLeft -= Time.deltaTime;
            if (humLeft <= 0f)
            {
                humLeft = HumInterval;
                RoundManager.Instance.PlayAudibleNoise(transform.position, HumRange, 0.5f, 0, isInElevator && StartOfRound.Instance.hangarDoorsClosed);
            }
        }
    }
}

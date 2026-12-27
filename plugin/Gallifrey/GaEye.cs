using BowserMod.Assets;
using BowserMod.Items;
using BowserMod.World;
using UnityEngine;

namespace BowserMod.Gallifrey
{
    /// <summary>
    /// What feeds the city: the Eye of Harmony, a star held at the instant it falls into itself. Its heart hangs in a golden cage at the end
    /// of the pier. For the game it is an apparatus in every respect (it is pulled out, the lights go out for the day, it is carried with
    /// both hands and sold, the drill of the Company takes it); it only looks, sounds and pays differently, and it goes on burning.
    /// </summary>
    internal class GaEye : LungProp
    {
        private static Item def;

        private AudioSource hum;
        private Transform model;

        /// <summary>In the hands it is smaller, or the cage would fill half the view. The middle of the star sits where the apparatus would.</summary>
        internal static float HeldScale = 0.45f;
        internal static Vector3 HeldAt = new Vector3(0f, 0.28f, -0.08f), HeldTurn = Vector3.zero;
        private const float Middle = 0.52f;

        public static void Register()
        {
            var prefab = ShipSave.CreateItemPrefab("BowserMod.EyeOfHarmony");
            prefab.layer = 6;
            prefab.tag = "PhysicsProp";
            var box = prefab.AddComponent<BoxCollider>();
            box.size = new Vector3(0.8f, 1.0f, 0.8f);
            box.center = new Vector3(0f, 0.5f, 0f);

            var item = ScriptableObject.CreateInstance<Item>();
            item.name = "BowserMod.EyeOfHarmony";
            item.itemName = "Eye of Harmony";
            item.isScrap = true;
            item.weight = 1.30f;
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
            item.isConductiveMetal = true;
            item.highestSalePercentage = 80;
            def = item;

            var eye = prefab.AddComponent<GaEye>();
            eye.itemProperties = item;
            eye.grabbable = true;
            eye.grabbableToEnemies = false;
            eye.isInFactory = true;
            ScanNode.Create(prefab.transform, new Vector3(0f, 0.55f, 0f), item.itemName, "Value: ???", 2, 1, 16);
            LethalLib.Modules.Items.RegisterItem(item);
        }

        /// <summary>Before the game's lists are built: how the game holds, drops and pulls out its own apparatus. Null if there is nothing to show.</summary>
        public static GameObject Prepare(GameObject vanilla)
        {
            var lung = vanilla != null ? vanilla.GetComponent<LungProp>() : null;
            if (def == null || lung == null || GaArk.Poses == null || GaArk.Poses.Find("CR_Core") == null)
            {
                return null;
            }
            var like = lung.itemProperties;
            def.itemIcon = like.itemIcon;
            def.grabSFX = like.grabSFX;
            def.dropSFX = like.dropSFX;
            def.pocketSFX = like.pocketSFX;
            def.throwSFX = like.throwSFX;
            def.grabAnim = like.grabAnim;
            def.pocketAnim = like.pocketAnim;
            def.positionOffset = like.positionOffset;
            def.rotationOffset = like.rotationOffset;
            def.restingRotation = Vector3.zero;
            def.verticalOffset = 0.02f;
            var eye = def.spawnPrefab.GetComponent<GaEye>();
            eye.sparkParticle = lung.sparkParticle;
            eye.connectSFX = lung.connectSFX;
            eye.disconnectSFX = GaArk.Clip("ak_pull") ?? lung.disconnectSFX;
            eye.removeFromMachineSFX = GaArk.Clip("ak_lever") ?? lung.removeFromMachineSFX;
            eye.radMechEnemyType = lung.radMechEnemyType;
            eye.isLungDocked = true;
            eye.isLungPowered = true;
            return def.spawnPrefab;
        }

        private void Awake()
        {
            ShipSave.Unhide(gameObject);
            if (GetComponent<AudioSource>() == null)
            {
                ModAudio.AddSource(gameObject, 4f, 40f);
            }
        }

        public override void Start()
        {
            var src = GetComponent<AudioSource>();
            if (src != null && src.outputAudioMixerGroup == null)
            {
                src.outputAudioMixerGroup = ModAudio.MixerGroup;
            }
            base.Start();
            // one that comes out of the save has been pulled long ago
            // (for one who joins later the game says only afterwards that it lies in the ship; but only down in the star's hall it can be docked)
            if (isInShipRoom || transform.position.y > -80f)
            {
                isLungDocked = false;
                // saved out of somebody's hands it would hang in the air
                if (!isHeld && transform.parent != null)
                {
                    startFallingPosition = transform.localPosition;
                    targetFloorPosition = transform.parent.InverseTransformPoint(GetItemFloorPosition());
                    fallTime = 0f;
                    hasHitGround = false;
                    reachedFloorTarget = false;
                }
            }
            if (isLungDocked)
            {
                int value = Mathf.Max(0, ModConfig.GallifreyEyeValue.Value);
                SetScrapValue(value + (StartOfRound.Instance != null ? StartOfRound.Instance.randomMapSeed % 41 : 0));
            }
            var made = GaArk.Poses != null ? GaArk.Poses.Find("CR_Core") : null;
            if (made != null)
            {
                var g = Instantiate(made.gameObject, transform);
                model = g.transform;
                g.name = "Model";
                g.transform.localPosition = Vector3.zero;
                g.transform.localRotation = Quaternion.identity;
                foreach (var t in g.GetComponentsInChildren<Transform>(true))
                {
                    t.gameObject.layer = gameObject.layer;
                }
                g.SetActive(true);
                lungDeviceMesh = g.GetComponentInChildren<MeshRenderer>();
                mainObjectRenderer = lungDeviceMesh;
            }
            var go = new GameObject("Hum");
            go.transform.SetParent(transform, false);
            hum = ModAudio.AddSource(go, 1.5f, 14f);
            hum.clip = GaArk.Clip("ak_core");
            hum.loop = true;
            hum.volume = 0f;
        }

        public override void EquipItem()
        {
            bool first = isLungDocked;
            base.EquipItem();
            if (first)
            {
                Plugin.Log.LogInfo("Gallifrey: the heart of the star has been pulled out.");
                GaArk.HeartTaken();
            }
        }

        public override void Update()
        {
            base.Update();
            // the fire in it turns by this clock, on the ship too
            Shader.SetGlobalVector("_DpTime", new Vector4(Time.time, 0f, 0f, 0f));
            Halcyon.HcDeep.Fade(hum, GaArk.Loudness * 0.35f, 0.4f);
        }

        public override void LateUpdate()
        {
            base.LateUpdate();
            if (model == null)
            {
                return;
            }
            var turn = isHeld ? Quaternion.Euler(HeldTurn) : Quaternion.identity;
            float size = isHeld ? HeldScale : 1f;
            model.localScale = Vector3.one * size;
            model.localRotation = turn;
            model.localPosition = isHeld ? HeldAt - turn * new Vector3(0f, Middle * size, 0f) : Vector3.zero;
        }

        /// <summary>Test: all of them.</summary>
        public static string Debug() => "eyes " + string.Join("; ", System.Linq.Enumerable.Select(FindObjectsOfType<GaEye>(), e => $"${e.scrapValue} at {e.transform.position} docked {e.isLungDocked} held {e.isHeld} ship {e.isInShipRoom}"));

        /// <summary>Test: one for the hands or the floor.</summary>
        public static Item Def => def;
    }
}

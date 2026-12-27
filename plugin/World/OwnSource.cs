using System.Collections.Generic;
using System.IO;
using System.Linq;
using BowserMod.Assets;
using BowserMod.Items;
using GameNetcodeStuff;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace BowserMod.World
{
    /// <summary>
    /// A source of power of our own with a model from assets/sources.bundle (unity/Assets/Editor/Sources.cs): the falcon of 171 Votive and the stone of 113 Halcyon. For the game
    /// it is an apparatus in every respect. What is the same for both is here: how it becomes an item, how it is held, where its light stands. (The Eye of Harmony and the Cinder
    /// Heart are older and live in the bundles of their own interiors.)
    /// </summary>
    internal abstract class OwnSource : LungProp
    {
        private static AssetBundle bundle;
        private static bool tried;
        private static GameObject quiet;

        protected Transform model;
        protected HDAdditionalLightData glow;
        private HDAdditionalLightData near;

        /// <summary>In the hands it is smaller, or it would fill half the view.</summary>
        internal Vector3 HeldAt, HeldTurn, OtherAt, OtherTurn;
        internal float HeldScale = 0.6f;

        /// <summary>How large it is anywhere else, against the model.</summary>
        protected float Size = 1f;

        /// <summary>How high its middle lies over the ground, on its back.</summary>
        protected float Lying = 0.04f;
        protected float LampHeld = 2.4f;

        protected abstract string ModelName { get; }

        protected abstract int Worth { get; }

        /// <summary>On every copy: somebody has just pulled it out.</summary>
        protected abstract void Taken();

        /// <summary>A model of the bundle, or null without the file.</summary>
        public static GameObject Model(string name)
        {
            if (!tried)
            {
                tried = true;
                var file = Path.Combine(ModAssets.Folder, "sources.bundle");
                bundle = File.Exists(file) ? AssetBundle.LoadFromFile(file) : null;
                if (bundle == null)
                {
                    Plugin.Log.LogWarning("Sources: sources.bundle not found, Votive keeps the game's apparatus and Halcyon has none.");
                }
            }
            return bundle != null ? bundle.LoadAsset<GameObject>(name) : null;
        }

        /// <summary>Whether somebody has one of these with them.</summary>
        public static bool With<T>(PlayerControllerB p) where T : OwnSource => p != null && !p.isPlayerDead && p.ItemSlots != null && p.ItemSlots.Any(i => i is T);

        protected static Item Make<T>(string id, string name, float weight, Vector3 box) where T : OwnSource
        {
            var prefab = ShipSave.CreateItemPrefab("BowserMod." + id);
            prefab.layer = 6;
            prefab.tag = "PhysicsProp";
            prefab.AddComponent<BoxCollider>().size = box;
            var item = ScriptableObject.CreateInstance<Item>();
            item.name = "BowserMod." + id;
            item.itemName = name;
            item.isScrap = true;
            item.weight = weight;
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
            item.isConductiveMetal = false;
            item.highestSalePercentage = 80;
            var it = prefab.AddComponent<T>();
            it.itemProperties = item;
            it.grabbable = true;
            it.grabbableToEnemies = false;
            it.isInFactory = true;
            ScanNode.Create(prefab.transform, Vector3.zero, name, "Value: ???", 2, 1, 16);
            LethalLib.Modules.Items.RegisterItem(item);
            return item;
        }

        /// <summary>Before the game's lists are built: how the game holds, drops and pulls out its own apparatus. Null if there is nothing to show.</summary>
        protected static GameObject Like(Item def, GameObject vanilla, string look, bool sparks)
        {
            var lung = vanilla != null ? vanilla.GetComponent<LungProp>() : null;
            if (def == null || lung == null || Model(look) == null)
            {
                return null;
            }
            var like = lung.itemProperties;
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
            var it = def.spawnPrefab.GetComponent<OwnSource>();
            if (quiet == null)
            {
                quiet = new GameObject("BowserMod.NoSparks");
                quiet.SetActive(false);
                DontDestroyOnLoad(quiet);
            }
            it.sparkParticle = sparks ? lung.sparkParticle : quiet;
            it.connectSFX = lung.connectSFX;
            it.disconnectSFX = lung.disconnectSFX;
            it.removeFromMachineSFX = lung.removeFromMachineSFX;
            it.radMechEnemyType = lung.radMechEnemyType;
            it.isLungDocked = true;
            it.isLungPowered = true;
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
            if (isLungDocked && !isInShipRoom && transform.position.y < -80f)
            {
                Dock();
            }
            base.Start();
            // one that comes out of the save has been pulled long ago (see GaEye)
            if (isInShipRoom || transform.position.y > -80f)
            {
                isLungDocked = false;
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
                SetScrapValue(Mathf.Max(0, Worth) + (StartOfRound.Instance != null ? StartOfRound.Instance.randomMapSeed % 41 : 0));
            }
            var made = Model(ModelName);
            if (made == null)
            {
                return;
            }
            var g = Instantiate(made, transform);
            g.name = "Model";
            model = g.transform;
            model.localPosition = Vector3.zero;
            model.localRotation = Quaternion.identity;
            model.localScale = Vector3.one * Size;
            foreach (var t in g.GetComponentsInChildren<Transform>(true))
            {
                t.gameObject.layer = gameObject.layer;
            }
            lungDeviceMesh = g.GetComponentInChildren<MeshRenderer>();
            mainObjectRenderer = lungDeviceMesh;
            glow = g.GetComponentInChildren<HDAdditionalLightData>(true);
            if (glow != null)
            {
                // whoever carries it sees the side the big light does not reach: a small one of their own, which reaches no further than the thing itself
                near = Instantiate(glow.gameObject, transform).GetComponent<HDAdditionalLightData>();
                near.name = "Near";
                near.range = 1.0f;
                near.EnableShadows(false);
                near.affectsVolumetric = false;
                near.gameObject.SetActive(false);
            }
            Built();
        }

        /// <summary>It stands where the interior put it: turn it the way it is meant to stand.</summary>
        protected virtual void Dock()
        {
        }

        protected virtual void Built()
        {
        }

        public override void EquipItem()
        {
            bool first = isLungDocked;
            base.EquipItem();
            if (first)
            {
                Plugin.Log.LogInfo($"{itemProperties.itemName}: taken, worth {scrapValue}.");
                Pyre.PyCinder.QuietUntil = Time.time + 12f;
                Taken();
            }
        }

        /// <summary>Lit 0..1 (more in the hands), the place of the light in the space of the model when nobody holds it.</summary>
        protected void Lamp(float lit, Vector3 rest)
        {
            if (glow == null || model == null)
            {
                return;
            }
            bool mine = isHeld && playerHeldBy != null && playerHeldBy == PlayerWarp.Local;
            if (near.gameObject.activeSelf != mine)
            {
                near.gameObject.SetActive(mine);
            }
            if (mine)
            {
                var cam = playerHeldBy.gameplayCamera.transform;
                near.transform.position = cam.position + cam.rotation * new Vector3(0.12f, 0.16f, 0.02f);
                near.lightDimmer = 0.10f * lit;
            }
            if (isHeld && playerHeldBy != null)
            {
                // a step ahead of whoever carries it: it shows the way and does not blind them
                var eye = playerHeldBy.gameplayCamera.transform;
                var ahead = eye.forward;
                float free = Physics.Raycast(eye.position, ahead, out var hit, 1.9f, 1 << 8, QueryTriggerInteraction.Ignore) ? Mathf.Max(0.5f, hit.distance - 0.4f) : 1.5f;
                glow.transform.position = Vector3.Lerp(glow.transform.position, eye.position + ahead * free + Vector3.up * 0.2f, (glow.transform.position - eye.position).sqrMagnitude > 16f ? 1f : 1f - Mathf.Exp(-Time.deltaTime * 14f));
                // close to a wall it would only blind
                glow.lightDimmer = Mathf.MoveTowards(glow.lightDimmer, lit * LampHeld * Mathf.Clamp(Mathf.Pow(free / 1.5f, 1.7f), 0.12f, 1f), Time.deltaTime * 4f);
                return;
            }
            glow.transform.localPosition = rest;
            glow.lightDimmer = Mathf.MoveTowards(glow.lightDimmer, lit, Time.deltaTime * 3f);
        }

        /// <summary>Docked it stands, in the hands it is carried upright before the eyes (or the chest, seen from outside), on the ground it lies on its back.</summary>
        protected void Hold()
        {
            if (isHeld && playerHeldBy != null)
            {
                bool mine = playerHeldBy == PlayerWarp.Local;
                var frame = mine ? playerHeldBy.gameplayCamera.transform.rotation : playerHeldBy.transform.rotation;
                model.localScale = Vector3.one * HeldScale;
                model.SetPositionAndRotation(transform.position + frame * (mine ? HeldAt : OtherAt), frame * Quaternion.Euler(mine ? HeldTurn : OtherTurn));
                return;
            }
            model.localScale = Vector3.one * Size;
            if (isLungDocked)
            {
                model.localPosition = Vector3.zero;
                model.localRotation = Quaternion.identity;
                return;
            }
            model.localPosition = new Vector3(0f, Lying, 0f);
            model.localRotation = Quaternion.Euler(-90f, 0f, 0f);
        }

        /// <summary>Test: all of them.</summary>
        public static string DebugAll() => "sources " + string.Join("; ", FindObjectsOfType<OwnSource>().Select(e => $"{e.itemProperties.itemName} ${e.scrapValue} at {e.transform.position} docked {e.isLungDocked} held {e.isHeld} ship {e.isInShipRoom} model {(e.model != null ? "ok" : "MISSING")} lamp {(e.glow != null ? e.glow.lightDimmer.ToString("0.00") : "-")} {e.Tell()}"));

        protected virtual string Tell() => "";
    }
}

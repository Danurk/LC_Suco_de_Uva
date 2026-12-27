using System.Linq;
using BowserMod.Assets;
using BowserMod.Items;
using BowserMod.World;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace BowserMod.Pyre
{
    /// <summary>
    /// What lies on the stone in front of the great heart of 132 Pyre: a heart of slag in bands of iron. For the game it is an apparatus in every respect. It beats, and the nearer the
    /// Multitude is the quicker it beats: whoever carries it always knows. But everything else that hunts by ear hears it too.
    /// </summary>
    internal class PyCinder : LungProp
    {
        private static Item def;

        private AudioSource beat;
        private Transform model;
        private HDAdditionalLightData glow;
        private Renderer core;
        private MaterialPropertyBlock block;
        private Color fire;
        private float phase = 0.5f, swell, warm = 1f;

        /// <summary>In the hands it is smaller, or it would fill half the view. Its middle sits where the apparatus would.</summary>
        internal static float HeldScale = 0.56f;
        internal static Vector3 HeldAt = new Vector3(0.02f, 0.09f, 0.34f), HeldTurn = new Vector3(4f, 18f, 3f), OtherAt = Vector3.zero;
        private const float Middle = 0.34f;
        private static readonly int Emissive = Shader.PropertyToID("_EmissiveColor");

        public static void Register()
        {
            var prefab = ShipSave.CreateItemPrefab("BowserMod.CinderHeart");
            prefab.layer = 6;
            prefab.tag = "PhysicsProp";
            var box = prefab.AddComponent<BoxCollider>();
            box.size = new Vector3(0.75f, 0.85f, 0.7f);
            box.center = new Vector3(0f, 0.4f, 0f);

            var item = ScriptableObject.CreateInstance<Item>();
            item.name = "BowserMod.CinderHeart";
            item.itemName = "Cinder Heart";
            item.isScrap = true;
            item.weight = 1.26f;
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
            def = item;

            var heart = prefab.AddComponent<PyCinder>();
            heart.itemProperties = item;
            heart.grabbable = true;
            heart.grabbableToEnemies = false;
            heart.isInFactory = true;
            ScanNode.Create(prefab.transform, new Vector3(0f, 0.4f, 0f), item.itemName, "Value: ???", 2, 1, 16);
            LethalLib.Modules.Items.RegisterItem(item);
        }

        /// <summary>Before the game's lists are built: how the game holds, drops and pulls out its own apparatus. Null if there is nothing to show.</summary>
        public static GameObject Prepare(GameObject vanilla)
        {
            var lung = vanilla != null ? vanilla.GetComponent<LungProp>() : null;
            if (def == null || lung == null || PyHell.MassKit == null || PyHell.MassKit.Find("CR_Cinder") == null)
            {
                return null;
            }
            var like = lung.itemProperties;
            def.itemIcon = icon != null ? icon : icon = Icon();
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
            var heart = def.spawnPrefab.GetComponent<PyCinder>();
            heart.sparkParticle = lung.sparkParticle;
            heart.connectSFX = lung.connectSFX;
            heart.disconnectSFX = PyHell.KitClip("mt_pull") ?? lung.disconnectSFX;
            heart.removeFromMachineSFX = lung.removeFromMachineSFX;
            heart.radMechEnemyType = lung.radMechEnemyType;
            heart.isLungDocked = true;
            heart.isLungPowered = true;
            return def.spawnPrefab;
        }

        private static Sprite icon;

        /// <summary>White on nothing, like the game's own: a heart with a flue, in three bands, and the ring to carry it by.</summary>
        private static Sprite Icon()
        {
            const int N = 128;
            var t = new Texture2D(N, N, TextureFormat.RGBA32, false) { name = "CinderHeartIcon", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var c = new Color[N * N];
            for (int j = 0; j < N; j++)
            {
                for (int i = 0; i < N; i++)
                {
                    float x = (i + 0.5f) / N * 2f - 1f, y = (j + 0.5f) / N * 2f - 1f, a = 0f;
                    // two round shoulders that run down to a point
                    float body = Mathf.Min(new Vector2(x + 0.20f, y - 0.10f).magnitude - 0.36f, new Vector2(x - 0.24f, y - 0.04f).magnitude - 0.33f);
                    float low = y < 0.05f ? Mathf.Abs(x - 0.02f) - 0.56f * Mathf.Sqrt(Mathf.Clamp01((y + 0.82f) / 0.87f)) * Mathf.Clamp01((y + 0.86f) * 1.6f) : 9f;
                    float flue = Mathf.Max(Mathf.Abs(x + 0.30f + 0.2f * (y - 0.4f)) - 0.10f, Mathf.Abs(y - 0.48f) - 0.16f);
                    body = Mathf.Min(body, Mathf.Min(low, flue));
                    a = Mathf.Clamp01(0.5f - body * N * 0.5f);
                    float bands = Mathf.Min(Mathf.Abs(y - 0.12f - 0.16f * x), Mathf.Min(Mathf.Abs(y + 0.32f - 0.10f * x), Mathf.Abs(x - 0.03f - 0.10f * y)));
                    a *= Mathf.Clamp01((bands - 0.030f) * N * 0.5f);
                    float ring = Mathf.Abs(new Vector2(x - 0.08f, y - 0.62f).magnitude - 0.17f) - 0.035f;
                    c[j * N + i] = new Color(1f, 1f, 1f, Mathf.Max(a, Mathf.Clamp01(0.5f - ring * N * 0.5f)));
                }
            }
            t.SetPixels(c);
            t.Apply();
            return Sprite.Create(t, new Rect(0f, 0f, N, N), new Vector2(0.5f, 0.5f), 100f);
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
                // the place is made for the game's own apparatus, which hangs on its side at chest height: this one stands on the stone
                var ahead = transform.up;
                transform.SetPositionAndRotation(transform.position + Vector3.down * 0.79f, Quaternion.LookRotation(new Vector3(ahead.x, 0f, ahead.z)));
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
                SetScrapValue(Mathf.Max(0, ModConfig.PyreCinderValue.Value) + (StartOfRound.Instance != null ? StartOfRound.Instance.randomMapSeed % 41 : 0));
            }
            block = new MaterialPropertyBlock();
            var made = PyHell.MassKit != null ? PyHell.MassKit.Find("CR_Cinder") : null;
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
                core = g.transform.Find("Core").GetComponent<Renderer>();
                fire = core.sharedMaterial.GetColor(Emissive);
                lungDeviceMesh = core as MeshRenderer;
                mainObjectRenderer = lungDeviceMesh;
                glow = g.GetComponentInChildren<HDAdditionalLightData>(true);
            }
            var go = new GameObject("Beat");
            go.transform.SetParent(transform, false);
            beat = ModAudio.AddSource(go, 2f, 24f);
            beat.clip = PyHell.KitClip("mt_beat");
        }

        public override void EquipItem()
        {
            bool first = isLungDocked;
            base.EquipItem();
            if (first)
            {
                Plugin.Log.LogInfo($"Pyre: the Cinder Heart was taken, worth {scrapValue}.");
                QuietUntil = Time.time + 12f;
                PyHell.Instance?.HeartTaken(this);
            }
        }

        public override void Update()
        {
            base.Update();
            // out of the building it goes cold and is only heavy
            bool alive = PyMass.Awake && !isInShipRoom && transform.position.y < -80f || isLungDocked;
            warm = Mathf.MoveTowards(warm, alive ? 1f : 0.16f, Time.deltaTime / 6f);
            float d = isLungDocked ? 99f : PyMass.Distance(transform.position), every = Mathf.Lerp(0.62f, 2.1f, Mathf.InverseLerp(6f, 42f, d));
            phase += Time.deltaTime / every;
            if (phase >= 1f)
            {
                phase -= 1f;
                if (alive && beat != null && beat.clip != null)
                {
                    beat.pitch = Mathf.Lerp(1.12f, 0.95f, Mathf.InverseLerp(6f, 42f, d));
                    beat.PlayOneShot(beat.clip, PyHell.Loudness * (isLungDocked ? 0.5f : 0.9f));
                    if (!isLungDocked)
                    {
                        RoundManager.Instance.PlayAudibleNoise(transform.position, Mathf.Lerp(24f, 13f, Mathf.InverseLerp(6f, 42f, d)), 0.5f, 0, false, 14634);
                    }
                }
            }
            // a swell, never a flash
            swell = Mathf.Lerp(swell, alive ? Mathf.Exp(-phase * every * 3.2f) : 0f, 1f - Mathf.Exp(-Time.deltaTime * 9f));
            if (core != null)
            {
                block.SetColor(Emissive, fire * (warm * (0.62f + 0.42f * swell)));
                core.SetPropertyBlock(block);
            }
            if (glow != null)
            {
                glow.lightDimmer = warm * (0.7f + 0.3f * swell);
            }
        }

        public override void LateUpdate()
        {
            base.LateUpdate();
            if (model == null)
            {
                return;
            }
            float size = (isHeld ? HeldScale : 1f) * (1f + 0.025f * swell);
            model.localScale = Vector3.one * size;
            if (!isHeld || playerHeldBy == null)
            {
                model.localPosition = Vector3.zero;
                model.localRotation = Quaternion.identity;
                return;
            }
            // carried upright, in front of the eyes of whoever holds it or in front of the chest of anybody else
            bool mine = playerHeldBy == PlayerWarp.Local;
            var frame = mine ? playerHeldBy.gameplayCamera.transform.rotation : playerHeldBy.transform.rotation;
            var turn = frame * Quaternion.Euler(HeldTurn);
            model.SetPositionAndRotation(transform.position + frame * (mine ? HeldAt : OtherAt) - turn * new Vector3(0f, Middle * size, 0f), turn);
        }

        internal static float QuietUntil;

        /// <summary>Test: all of them.</summary>
        public static string Debug() => "cinders " + string.Join("; ", FindObjectsOfType<PyCinder>().Select(e => $"${e.scrapValue} at {e.transform.position} docked {e.isLungDocked} held {e.isHeld} ship {e.isInShipRoom} warm {e.warm:0.00} wall {PyMass.Distance(e.transform.position):0}"));

        public static Item Def => def;
    }

    /// <summary>The game warns of radiation when its own apparatus is pulled. There is none in this. (A class of its own: Harmony takes a method called Prepare for one of its own.)</summary>
    [HarmonyPatch(typeof(HUDManager), nameof(HUDManager.RadiationWarningHUD))]
    internal static class CinderQuiet
    {
        [HarmonyPrefix]
        private static bool Before() => Time.time > PyCinder.QuietUntil;
    }
}

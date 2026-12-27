using System.IO;
using BowserMod.Assets;
using BowserMod.World;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace BowserMod.Items
{
    /// <summary>
    /// A alma que o Abyss Watcher principal deixa ao morrer (Soul of the Blood of the Wolf, no DS3). Por enquanto é
    /// scrap caro; vai ter outro uso junto com a chave do Bowser. Do jeito dos itens do mod, cobra o preço: fora do
    /// bolso ela chama, e os monstros escutam. É uma chama branca e dourada em pé, com o vermelho do sangue do lobo no pé e
    /// nas bordas: folha de 64 quadros em laço feita por simulação própria (tools/soul/flame.py), sempre virada para a
    /// câmera, com uma segunda chama atrás, fagulhas que sobem devagar e uma luz quente que respira (sem piscar).
    /// </summary>
    internal class AbyssSoulItem : PhysicsProp
    {
        public static Item ItemDef;

        private const float NoiseInterval = 6f;
        private const float NoiseRange = 18f;
        private const int Side = 8, Frames = Side * Side, Embers = 9;
        private const float FramesPerSecond = 20f;
        private const float GroundHeight = 1f, HeldHeight = 0.5f;
        /// <summary>Onde fica o pé da chama dentro do quadro (fração da altura).</summary>
        private const float Foot = 0.115f;
        private const float GrowSeconds = 1.6f;
        private static readonly Color FlameColor = new Color(1.25f, 1.19f, 1.1f);
        private static readonly Color BackColor = new Color(0.36f, 0.12f, 0.07f);
        private static readonly Color ShadeColor = new Color(0.86f, 0.9f, 0.94f);
        private static readonly Color DustColor = new Color(0.42f, 0.29f, 0.14f);
        private static readonly Color EmberColor = new Color(1.7f, 1.12f, 0.5f);
        private static readonly int ColorId = Shader.PropertyToID("_UnlitColor");
        private static readonly int FrameId = Shader.PropertyToID("_UnlitColorMap_ST");
        private static Sprite icon;
        private static Material flameMaterial, shadeMaterial, dustMaterial, emberMaterial;

        private Transform visual, dust;
        // 0 e 1 = a chama (o quadro de agora some enquanto o próximo aparece), 2 = a chama de trás, 3 = a sombra que dá corpo a ela
        private readonly MeshRenderer[] flames = new MeshRenderer[4];
        private readonly MeshRenderer[] embers = new MeshRenderer[Embers];
        private MaterialPropertyBlock block;
        private Light glow;
        private HDAdditionalLightData glowData;
        private float height = GroundHeight, born;
        private float noiseLeft;

        public static void Register()
        {
            var prefab = ShipSave.CreateItemPrefab("BowserMod.AbyssSoul");
            prefab.layer = 6;
            prefab.tag = "PhysicsProp";
            var box = prefab.AddComponent<BoxCollider>();
            box.size = new Vector3(0.4f, 0.5f, 0.4f);
            box.center = new Vector3(0f, 0.25f, 0f);

            var item = ScriptableObject.CreateInstance<Item>();
            item.name = "BowserMod.AbyssSoul";
            item.itemName = "Soul of the Blood of the Wolf";
            item.isScrap = true;
            item.weight = 1.05f;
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
            item.verticalOffset = 0.05f;
            item.highestSalePercentage = 80;

            var soul = prefab.AddComponent<AbyssSoulItem>();
            soul.itemProperties = item;
            soul.grabbable = true;
            soul.grabbableToEnemies = true;

            ScanNode.Create(prefab.transform, new Vector3(0f, 0.3f, 0f), item.itemName, "Value: ???", 2, 1, 13);
            LethalLib.Modules.Items.RegisterItem(item);
            ItemDef = item;
        }

        /// <summary>Host: a alma aparece no chão onde o principal caiu.</summary>
        public static void HostSpawn(Vector3 position)
        {
            if (!Net.IsHost || ItemDef == null || RoundManager.Instance == null)
            {
                return;
            }
            var go = Object.Instantiate(ItemDef.spawnPrefab, position + Vector3.up * 0.7f, Quaternion.identity,
                RoundManager.Instance.spawnedScrapContainer);
            var grabbable = go.GetComponent<GrabbableObject>();
            grabbable.fallTime = 1f;
            grabbable.hasHitGround = true;
            grabbable.isInFactory = false;
            var net = go.GetComponent<NetworkObject>();
            net.Spawn();
            int min = ModConfig.SoulValueMin.Value;
            int value = Random.Range(min, Mathf.Max(min, ModConfig.SoulValueMax.Value) + 1);
            ScrapValue.HostSet(net, value);
            Plugin.Log.LogInfo($"Abyss Watcher soul dropped, worth {value}.");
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
            BowserRewards.FillFromVanilla(itemProperties, "Golden cup");
            if (icon == null)
            {
                var tex = Tex("soul_icon");
                icon = Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height), new Vector2(0.5f, 0.5f));
            }
            itemProperties.itemIcon = icon;
            var src = GetComponent<AudioSource>();
            if (src != null && src.outputAudioMixerGroup == null)
            {
                src.outputAudioMixerGroup = ModAudio.MixerGroup;
            }
            base.Start();
            // o ponto do Watcher é o do NavMesh, nem sempre o do chão: desce até o piso de verdade
            SpawnFloor.Drop(this);
            BuildVisual();
        }

        private static Texture2D Tex(string name) =>
            MaterialFactory.LoadPng(Path.Combine(ModAssets.Folder, "textures", name + ".png"));

        /// <summary>Lê as texturas antes da hora (os Watchers aparecendo), para o jogo não engasgar quando a alma cai.</summary>
        public static void Warm()
        {
            if (flameMaterial != null)
            {
                return;
            }
            flameMaterial = MaterialFactory.CreateUnlitTransparent("AbyssSoulFlame", Tex("soul_flame"), FlameColor, additive: true);
            shadeMaterial = MaterialFactory.CreateUnlitShade("AbyssSoulShade", Tex("soul_shade"), ShadeColor);
            dustMaterial = MaterialFactory.CreateUnlitTransparent("AbyssSoulDust", Tex("soul_dust"), DustColor, additive: true);
            emberMaterial = MaterialFactory.CreateUnlitTransparent("AbyssSoulEmber", EmberTex(), EmberColor, additive: true);
            // a sombra primeiro, a chama por cima, seja de que lado for
            shadeMaterial.renderQueue = flameMaterial.renderQueue - 2;
            dustMaterial.renderQueue = flameMaterial.renderQueue - 1;
        }

        private void BuildVisual()
        {
            Warm();
            block = new MaterialPropertyBlock();
            born = Time.time;
            visual = new GameObject("Soul").transform;
            visual.SetParent(transform, false);
            dust = Quad(visual, 1f, dustMaterial).transform;
            for (int i = flames.Length - 1; i >= 0; i--)
            {
                flames[i] = Quad(visual, 1f, i == 3 ? shadeMaterial : flameMaterial);
            }
            mainObjectRenderer = flames[0];
            for (int i = 0; i < Embers; i++)
            {
                embers[i] = Quad(visual, 0.02f, emberMaterial);
            }
            var lamp = new GameObject("Glow");
            lamp.transform.SetParent(visual, false);
            glowData = lamp.AddHDLight(HDLightTypeAndShape.Point);
            glowData.SetColor(new Color(1f, 0.74f, 0.42f));
            glowData.SetIntensity(GlowLumen, LightUnit.Lumen);
            glowData.SetRange(6f);
            glowData.affectsVolumetric = false;
            glow = lamp.GetComponent<Light>();
        }

        private const float GlowLumen = 130f;

        /// <summary>Fagulha: um risquinho macio, mais comprido que largo.</summary>
        private static Texture2D EmberTex()
        {
            const int size = 32;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true) { name = "AbyssSoulEmber", wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - 15.5f) / 7f, dy = (y - 15.5f) / 15f;
                    float a = Mathf.Clamp01(1.5f * (1f - Mathf.Sqrt(dx * dx + dy * dy)));
                    tex.SetPixel(x, y, new Color(a, a, a, a));
                }
            }
            tex.Apply();
            return tex;
        }

        private MeshRenderer Quad(Transform parent, float size, Material material)
        {
            var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Destroy(quad.GetComponent<Collider>());
            quad.layer = gameObject.layer;
            quad.transform.SetParent(parent, false);
            quad.transform.localScale = Vector3.one * size;
            var r = quad.GetComponent<MeshRenderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return r;
        }

        public override void Update()
        {
            base.Update();
            if (visual == null)
            {
                return;
            }
            bool held = isHeld || isHeldByEnemy;
            height = Mathf.MoveTowards(height, held ? HeldHeight : GroundHeight, Time.deltaTime * 1.2f);
            visual.localPosition = Vector3.up * (held ? 0.04f : 0.06f + 0.02f * Mathf.Sin(Time.time * 1.3f));
            // o jogo esconde as malhas de um item guardado, mas não a luz
            glow.enabled = !isPocketed;
            if (!Net.IsHost || isPocketed || !ModConfig.SoulAttractsMonsters.Value)
            {
                return;
            }
            noiseLeft -= Time.deltaTime;
            if (noiseLeft <= 0f)
            {
                noiseLeft = NoiseInterval;
                RoundManager.Instance.PlayAudibleNoise(transform.position, NoiseRange, 0.6f, 0, isInElevator && StartOfRound.Instance.hangarDoorsClosed);
            }
        }

        /// <summary>Tudo virado para a câmera de quem está olhando (o jogador ou quem ele assiste morto).</summary>
        public override void LateUpdate()
        {
            base.LateUpdate();
            if (visual == null || !visual.gameObject.activeInHierarchy)
            {
                return;
            }
            var cam = StartOfRound.Instance != null ? StartOfRound.Instance.activeCamera : null;
            if (cam == null)
            {
                return;
            }
            float t = Time.time;
            float grow = Mathf.SmoothStep(0f, 1f, (t - born) / GrowSeconds);
            float tall = height * Mathf.Lerp(0.15f, 1f, grow), wide = tall * 2f / 3f;
            var foot = visual.position;
            var ahead = foot - cam.transform.position;
            // em pé no mundo, mas cedendo para a câmera de quem olha de cima: senão a chama vira um risco no chão
            var up = Vector3.Slerp(Vector3.up, cam.transform.up, 0.45f);
            var upright = Quaternion.LookRotation(Vector3.ProjectOnPlane(ahead, up).normalized, up);
            up = upright * Vector3.up;
            var right = upright * Vector3.right;
            var back = upright * Vector3.forward;

            float at = t * FramesPerSecond;
            int now = Mathf.FloorToInt(at);
            float part = at - now;
            var middle = foot + up * (tall * (0.5f - Foot));
            Flame(flames[0], now, FlameColor * ((1f - part) * grow), middle, upright, wide, tall);
            Flame(flames[1], now + 1, FlameColor * (part * grow), middle, upright, wide, tall);
            // a de trás: mais larga, vermelha, espelhada e meia volta adiante
            Flame(flames[2], now * 3 / 4 + Frames / 2, BackColor * grow, foot + up * (tall * 1.08f * (0.5f - Foot)) + back * 0.03f, upright,
                -wide * 1.3f, tall * 1.08f);
            Flame(flames[3], part < 0.5f ? now : now + 1, ShadeColor * grow, middle, upright, wide, tall);

            dust.SetPositionAndRotation(foot + up * (tall * 0.38f) + back * 0.06f, upright * Quaternion.Euler(0f, 0f, t * 4f));
            dust.localScale = Vector3.one * (tall * (1.25f + 0.05f * Mathf.Sin(t * 0.9f)));
            for (int i = 0; i < Embers; i++)
            {
                // cada fagulha sobe em volta da chama, balançando, e apaga
                float phase = Mathf.Repeat(t / (3.2f + 0.37f * i) + i * 0.618f, 1f);
                float angle = i * 2.4f + t * (i % 2 == 0 ? 0.35f : -0.28f);
                float radius = tall * (0.2f + 0.05f * (i % 4) + 0.06f * phase);
                var e = embers[i].transform;
                e.position = foot + right * (Mathf.Cos(angle) * radius) + back * (Mathf.Sin(angle) * radius * 0.5f) + up * (tall * (0.02f + 0.78f * phase));
                e.rotation = upright * Quaternion.Euler(0f, 0f, 35f * Mathf.Sin(t * 0.8f + i * 1.7f));
                e.localScale = new Vector3(1f, 1.5f, 1f) * (tall * (0.03f + 0.009f * (i % 3)));
                block.Clear();
                block.SetColor(ColorId, EmberColor * (Mathf.Sin(phase * Mathf.PI) * grow));
                embers[i].SetPropertyBlock(block);
            }

            glow.transform.position = foot + up * (tall * 0.75f);
            glowData.SetIntensity(GlowLumen * grow * (0.94f + 0.06f * Mathf.Sin(t * 1.7f)), LightUnit.Lumen);
        }

        private void Flame(MeshRenderer r, int frame, Color color, Vector3 middle, Quaternion upright, float wide, float tall)
        {
            frame = (frame % Frames + Frames) % Frames;
            r.transform.SetPositionAndRotation(middle, upright);
            r.transform.localScale = new Vector3(wide, tall, 1f);
            block.Clear();
            block.SetColor(ColorId, color);
            block.SetVector(FrameId, new Vector4(1f / Side, 1f / Side, frame % Side / (float)Side, 1f - (frame / Side + 1f) / Side));
            r.SetPropertyBlock(block);
        }
    }
}

using System.IO;
using BowserMod.Assets;
using BowserMod.World;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace BowserMod.Items
{
    /// <summary>
    /// O Isaac do Binding of Isaac dançando a "Specialist" (a dança e a música do mod
    /// "The Specialist for Good Items"). É scrap que aparece na instalação e está sempre dançando
    /// e tocando a música (3D; os monstros escutam, como o boombox ligado). A dança é uma folha de quadros
    /// montada por tools/isaac/bake_isaac.py, desenhada num quadrado virado para a câmera.
    /// </summary>
    internal class IsaacFigure : PhysicsProp, Leon.ICaseItem
    {
        public static Item ItemDef;

        private const float MetersPerPixel = 0.015f;
        private const float HeldScale = 0.7f;
        private const string Track = "isaac_specialist";

        // folha de quadros (carregada uma vez)
        private static Texture2D sheet;
        private static int frameW, frameH, columns, originX, originY;
        private static float fps;
        private static int[] timeline; // quadro único para cada quadro de 60 fps da dança

        private Transform quad;
        private Vector3 restLocalPosition;
        private Vector3 restScale;
        // metade da largura do Isaac desenhado (o quadro tem margem transparente)
        private const float SpriteClearance = 0.3f;
        private Vector3 pushFrom = new Vector3(float.NaN, 0f, 0f);
        private Vector3 push;
        private Material material;
        private AudioSource music;
        private float noiseInterval;
        private int timesPlayed;

        public static void Register()
        {
            var prefab = ShipSave.CreateItemPrefab("BowserMod.IsaacFigure");
            prefab.layer = 6;
            prefab.tag = "PhysicsProp";
            var box = prefab.AddComponent<BoxCollider>();
            box.size = new Vector3(0.55f, 0.7f, 0.4f);
            box.center = new Vector3(0f, 0.35f, 0f);

            var item = ScriptableObject.CreateInstance<Item>();
            item.name = "BowserMod.IsaacFigure";
            item.itemName = "Isaac";
            item.isScrap = true;
            // mesma escala dos itens do jogo: o valor sorteado é multiplicado por ~0,4 ao aparecer
            item.minValue = Mathf.Max(1, ModConfig.IsaacValueMin.Value);
            item.maxValue = Mathf.Max(item.minValue + 1, ModConfig.IsaacValueMax.Value);
            item.weight = 1.03f;
            item.itemSpawnsOnGround = true;
            item.requiresBattery = false;
            item.automaticallySetUsingPower = false;
            item.syncUseFunction = false;
            item.toolTips = new string[0];
            item.canBeInspected = false;
            item.restingRotation = Vector3.zero;
            item.verticalOffset = 0.05f;
            item.spawnPrefab = prefab;
            item.meshVariants = new Mesh[0];
            item.materialVariants = new Material[0];

            var figure = prefab.AddComponent<IsaacFigure>();
            figure.itemProperties = item;
            figure.grabbable = true;
            figure.grabbableToEnemies = true;

            // o jogo troca o texto de baixo por "Value: $X"
            ScanNode.Create(prefab.transform, new Vector3(0f, 0.3f, 0f), "Isaac", "Found a good item", 2, 1, 13);

            // spawnPositionTypes vazio = pode aparecer em qualquer ponto de scrap
            LethalLib.Modules.Items.RegisterScrap(item, Mathf.Max(0, ModConfig.IsaacRarity.Value), LethalLib.Modules.Levels.LevelTypes.All);
            ItemDef = item;
        }

        /// <summary>Host (tecla de teste F7): cria um Isaac no chão, com valor sorteado como um scrap normal.</summary>
        public static void HostSpawnAt(Vector3 position, bool inside)
        {
            if (!Net.IsHost || ItemDef == null || RoundManager.Instance == null)
            {
                return;
            }
            var go = Object.Instantiate(ItemDef.spawnPrefab, position + Vector3.up * ItemDef.verticalOffset, Quaternion.identity,
                RoundManager.Instance.spawnedScrapContainer);
            var grabbable = go.GetComponent<GrabbableObject>();
            grabbable.fallTime = 1f;
            grabbable.hasHitGround = true;
            grabbable.isInFactory = inside;
            var net = go.GetComponent<Unity.Netcode.NetworkObject>();
            net.Spawn();
            int value = (int)(Random.Range(ItemDef.minValue, ItemDef.maxValue) * RoundManager.Instance.scrapValueMultiplier);
            ScrapValue.HostSet(net, Mathf.Max(1, value));
        }

        // na maleta do Leon: um boneco pequeno, 2 × 2 blocos, com o quadro parado recortado como ícone
        private const int CaseBlocks = 2;
        private static Rect? caseUv;

        public bool CaseLook(out int w, out int h, out Texture icon, out Rect uv)
        {
            w = h = CaseBlocks;
            icon = null;
            uv = default;
            if (!LoadSheet() || timeline == null || timeline.Length == 0)
            {
                return false;
            }
            icon = sheet;
            uv = caseUv ?? (caseUv = FrameCrop(timeline[0])).Value;
            return true;
        }

        /// <summary>
        /// O retângulo com pixels visíveis de um quadro, em UV da folha. A folha do jogo fica só na GPU: lê o
        /// PNG de novo (uma vez) para achar o recorte.
        /// </summary>
        private static Rect FrameCrop(int index)
        {
            int row = index / columns, col = index % columns;
            var full = new Rect((float)col * frameW / sheet.width, 1f - (float)(row + 1) * frameH / sheet.height,
                (float)frameW / sheet.width, (float)frameH / sheet.height);
            try
            {
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                tex.LoadImage(File.ReadAllBytes(Path.Combine(ModAssets.Folder, "textures", "isaac_dance.png")));
                int x0 = col * frameW, y0 = tex.height - (row + 1) * frameH;
                int minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1;
                var px = tex.GetPixels32();
                for (int y = y0; y < y0 + frameH; y++)
                {
                    for (int x = x0; x < x0 + frameW; x++)
                    {
                        if (px[y * tex.width + x].a > 25)
                        {
                            minX = Mathf.Min(minX, x);
                            maxX = Mathf.Max(maxX, x);
                            minY = Mathf.Min(minY, y);
                            maxY = Mathf.Max(maxY, y);
                        }
                    }
                }
                int tw = tex.width, th = tex.height;
                Destroy(tex);
                if (maxX < 0)
                {
                    return full;
                }
                // um pixel de folga em volta
                minX = Mathf.Max(x0, minX - 1);
                minY = Mathf.Max(y0, minY - 1);
                maxX = Mathf.Min(x0 + frameW - 1, maxX + 1);
                maxY = Mathf.Min(y0 + frameH - 1, maxY + 1);
                return new Rect((float)minX / tw, (float)minY / th, (float)(maxX - minX + 1) / tw, (float)(maxY - minY + 1) / th);
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogWarning("Isaac: case icon crop failed: " + e.Message);
                return full;
            }
        }

        private static bool LoadSheet()
        {
            if (sheet != null)
            {
                return true;
            }
            string dir = Path.Combine(ModAssets.Folder, "textures");
            string png = Path.Combine(dir, "isaac_dance.png");
            string json = Path.Combine(dir, "isaac_dance.json");
            if (!File.Exists(png) || !File.Exists(json) || !MaterialFactory.Ready())
            {
                return false;
            }
            var meta = JObject.Parse(File.ReadAllText(json));
            frameW = (int)meta["frameWidth"];
            frameH = (int)meta["frameHeight"];
            columns = (int)meta["columns"];
            originX = (int)meta["originX"];
            originY = (int)meta["originY"];
            fps = (float)meta["fps"];
            var list = new System.Collections.Generic.List<int>();
            foreach (JArray seg in (JArray)meta["animations"]["dance"]["timeline"])
            {
                for (int i = 0; i < (int)seg[1]; i++)
                {
                    list.Add((int)seg[0]);
                }
            }
            timeline = list.ToArray();
            sheet = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            sheet.LoadImage(File.ReadAllBytes(png), true);
            sheet.name = "isaac_dance";
            // pixel art: sem suavizar
            sheet.filterMode = FilterMode.Point;
            sheet.wrapMode = TextureWrapMode.Clamp;
            return true;
        }

        public override void Start()
        {
            BowserRewards.FillFromVanilla(itemProperties, "Toy robot");
            base.Start();
            ShipSave.Unhide(gameObject);
            SpawnFloor.Settle(this);
            music = ModAudio.AddSource(gameObject, 3f, 30f);
            music.loop = true;
            EnsureVisual();
            EnsureMusic();
        }

        // a música escorrega do relógio com o tempo: corrige se passar disso (checado a cada ResyncEvery)
        private const float MaxDrift = 0.04f;
        private const float ResyncEvery = 1f;
        private float nextResync;

        /// <summary>
        /// Relógio comum a todos os Isaacs e a todos os jogadores: o tempo do servidor do Netcode, igual em
        /// todo mundo. Música e dança saem dele, então todos os Isaacs tocam e dançam juntos.
        /// </summary>
        private static double SharedTime
        {
            get
            {
                var net = Unity.Netcode.NetworkManager.Singleton;
                return net != null && net.IsListening ? net.ServerTime.Time : Time.timeAsDouble;
            }
        }

        /// <summary>A música toca o tempo todo, no ponto do relógio comum (SharedTime).</summary>
        private void EnsureMusic()
        {
            if (music == null)
            {
                return;
            }
            if (!music.isPlaying)
            {
                music.clip = ModAudio.Clip(Track);
                if (music.clip == null)
                {
                    return;
                }
                if (music.outputAudioMixerGroup == null)
                {
                    music.outputAudioMixerGroup = ModAudio.MixerGroup;
                }
                music.Play();
                Resync(force: true);
                return;
            }
            if (Time.time >= nextResync)
            {
                Resync(force: false);
            }
        }

        private void Resync(bool force)
        {
            nextResync = Time.time + ResyncEvery;
            var clip = music.clip;
            if (clip == null || clip.length <= 0f)
            {
                return;
            }
            float want = (float)(SharedTime % clip.length);
            float drift = Mathf.Abs(music.time - want);
            // na volta do laço os dois podem estar em pontas opostas
            drift = Mathf.Min(drift, clip.length - drift);
            if (force || drift > MaxDrift)
            {
                music.timeSamples = Mathf.Clamp((int)(want * clip.frequency), 0, clip.samples - 1);
            }
        }

        /// <summary>Quadrado com a folha de quadros, com a origem do sprite (os pés) na base do item.</summary>
        private void EnsureVisual()
        {
            if (quad != null || !LoadSheet())
            {
                return;
            }
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Destroy(go.GetComponent<Collider>());
            go.name = "IsaacSprite";
            quad = go.transform;
            quad.SetParent(transform, false);
            float w = frameW * MetersPerPixel, h = frameH * MetersPerPixel;
            quad.localScale = new Vector3(w, h, 1f);
            // o quad vai de -0,5 a 0,5: base do quadro no chão do item, centrado na origem do sprite
            quad.localPosition = new Vector3((0.5f - (float)originX / frameW) * w, h / 2f, 0f);
            restLocalPosition = quad.localPosition;
            restScale = quad.localScale;
            material = MaterialFactory.CreateUnlitCutout("isaac_dance", sheet);
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            go.layer = gameObject.layer;
            mainObjectRenderer = r;
            ShowFrame(timeline.Length > 0 ? timeline[0] : 0);
        }

        private void ShowFrame(int index)
        {
            if (material == null)
            {
                return;
            }
            float w = (float)frameW / sheet.width, h = (float)frameH / sheet.height;
            int row = index / columns, col = index % columns;
            // o PNG tem a linha 0 em cima; no Unity o v cresce para cima
            if (Midas.MidasGold.IsGold(this))
            {
                material.SetColor("_UnlitColor", new Color(1.5f, 0.95f, 0.25f)); // a picture that gives its own light: the gold has to be in the light
            }
            material.SetVector("_UnlitColorMap_ST", new Vector4(w, h, col * w, 1f - (row + 1) * h));
        }

        /// <summary>
        /// No chão: em pé, com a base no chão do item, girando só no eixo vertical para a câmera.
        /// Na mão o item fica girado, então o sprite vai para a altura da mão, um pouco menor, e
        /// encara a câmera por inteiro (olhando para baixo ele não fica achatado).
        /// </summary>
        private void PlaceSprite(Camera cam)
        {
            bool held = isHeld && !isPocketed;
            if (held)
            {
                quad.localScale = Vector3.Scale(restScale, new Vector3(HeldScale, HeldScale, 1f)) / Mathf.Max(0.0001f, transform.lossyScale.x);
                quad.position = transform.position + Vector3.up * (restScale.y * HeldScale * 0.3f);
            }
            else
            {
                quad.localScale = restScale;
                quad.localPosition = new Vector3(0f, restLocalPosition.y, 0f);
            }
            if (cam == null)
            {
                return;
            }
            if (held)
            {
                quad.rotation = Quaternion.LookRotation(cam.transform.forward, cam.transform.up);
                return;
            }
            var toCam = cam.transform.position - quad.position;
            toCam.y = 0f;
            if (toCam.sqrMagnitude > 0.0001f)
            {
                quad.rotation = Quaternion.LookRotation(-toCam.normalized, Vector3.up);
            }
            // os pés do sprite ficam na origem do item: o desvio lateral gira junto com o sprite (fixo no
            // item ele apontava para a parede conforme o ângulo), e a parede perto empurra o sprite para fora
            quad.position += quad.right * (restLocalPosition.x * transform.lossyScale.x) + WallPush();
        }

        /// <summary>Quanto o sprite sai das paredes em volta (raios em 8 direções na altura do meio dele).</summary>
        private Vector3 WallPush()
        {
            var p = transform.position;
            if ((p - pushFrom).sqrMagnitude < 0.0001f)
            {
                return push;
            }
            pushFrom = p;
            push = Vector3.zero;
            var mid = p + Vector3.up * (restLocalPosition.y * transform.lossyScale.y);
            int mask = StartOfRound.Instance.collidersAndRoomMaskAndDefault;
            for (int i = 0; i < 8; i++)
            {
                var dir = Quaternion.Euler(0f, i * 45f, 0f) * Vector3.forward;
                if (Physics.Raycast(mid, dir, out var hit, SpriteClearance, mask, QueryTriggerInteraction.Ignore))
                {
                    push -= dir * (SpriteClearance - hit.distance);
                }
            }
            push = Vector3.ClampMagnitude(push, SpriteClearance);
            return push;
        }

        public override void Update()
        {
            base.Update();
            if (quad == null)
            {
                EnsureVisual();
                return;
            }
            PlaceSprite(StartOfRound.Instance != null ? StartOfRound.Instance.activeCamera : Camera.main);
            EnsureMusic();
            if (music != null)
            {
                music.volume = Mathf.Clamp(ModConfig.IsaacVolume.Value, 0f, 2f);
            }
            if (timeline == null || timeline.Length == 0)
            {
                return;
            }
            // o .anm2 diz 60 fps, mas o Isaac anima no ritmo da lógica do jogo (30 por segundo); o relógio é o
            // comum, então todos dançam no mesmo passo
            float speed = Mathf.Max(0.05f, ModConfig.IsaacDanceSpeed.Value);
            ShowFrame(timeline[(int)(SharedTime * fps * speed % timeline.Length)]);
            // como o boombox ligado: os monstros escutam
            noiseInterval -= Time.deltaTime;
            if (ModConfig.IsaacAttractsMonsters.Value && noiseInterval <= 0f && RoundManager.Instance != null)
            {
                noiseInterval = 1f;
                timesPlayed++;
                RoundManager.Instance.PlayAudibleNoise(transform.position, 16f, 0.9f, timesPlayed, false, 5);
            }
        }

        public override void OnDestroy()
        {
            if (material != null)
            {
                Destroy(material);
            }
            base.OnDestroy();
        }
    }
}

using System.Collections.Generic;
using System.Linq;
using BowserMod.Assets;
using BowserMod.World;
using Unity.Netcode;
using UnityEngine;

namespace BowserMod.Items
{
    /// <summary>
    /// Recompensas por derrotar o Bowser, como scrap que se vende na Company: a chave
    /// (Dark World e Fire Sea) e a Grand Star (Sky). Os prefabs de rede são criados no Awake do
    /// plugin (LethalLib dá um GlobalObjectIdHash fixo pelo nome) e o modelo .glb entra em cada
    /// instância quando os assets já estão carregados.
    /// </summary>
    internal static class BowserRewards
    {
        public static Item KeyItem;
        public static Item StarItem;

        public static void Register()
        {
            KeyItem = Create<BowserKeyItem>("BowserKey", "Bowser's Key", 1.02f, new Vector3(0.6f, 0.7f, 0.6f));
            StarItem = Create<GrandStarItem>("GrandStar", "Grand Star", 1.05f, new Vector3(0.7f, 0.8f, 0.45f));
        }

        private static Item Create<T>(string id, string name, float weight, Vector3 size) where T : GrabbableObject
        {
            var prefab = ShipSave.CreateItemPrefab("BowserMod." + id);
            prefab.layer = 6; // Props
            prefab.tag = "PhysicsProp";
            var box = prefab.AddComponent<BoxCollider>();
            box.size = size;
            box.center = new Vector3(0f, size.y / 2f, 0f);

            var item = ScriptableObject.CreateInstance<Item>();
            item.name = "BowserMod." + id;
            item.itemName = name;
            item.isScrap = true;
            item.weight = weight;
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

            var trophy = prefab.AddComponent<T>();
            trophy.itemProperties = item;
            trophy.grabbable = true;
            trophy.grabbableToEnemies = true;
            prefab.AddComponent<TrophyModel>();

            // o jogo preenche "Value: $X" quando sincroniza o valor
            ScanNode.Create(prefab.transform, new Vector3(0f, size.y / 2f, 0f), name, "Value: ???", 2, 1, 13);

            LethalLib.Modules.Items.RegisterItem(item);
            return item;
        }

        /// <summary>Host: o Bowser sumiu, a recompensa aparece no chão onde ele estava.</summary>
        public static void HostSpawn(BowserStage stage, Vector3 smPos)
        {
            if (!Net.IsHost || RoundManager.Instance == null)
            {
                return;
            }
            var item = stage == BowserStage.Sky ? StarItem : KeyItem;
            if (item == null)
            {
                return;
            }
            // o cano de volta aparece no centro: a recompensa fica um pouco para fora dele
            var flat = new Vector3(smPos.x, 0f, smPos.z);
            if (flat.magnitude < 350f)
            {
                flat = (flat.sqrMagnitude > 1f ? flat.normalized : Vector3.forward) * 350f;
            }
            var sm = new Vector3(flat.x, smPos.y + 200f, flat.z);
            Vector3 world;
            if (ArenaManager.Instance != null && ArenaManager.Instance.RaycastFloor(sm, out float floorY, out _))
            {
                world = Sm64Space.ToWorld(new Vector3(sm.x, floorY, sm.z)) + Vector3.up * item.verticalOffset;
            }
            else
            {
                world = Sm64Space.ToWorld(new Vector3(0f, Sm64Space.ArenaFloorY, 350f)) + Vector3.up * item.verticalOffset;
            }

            var go = Object.Instantiate(item.spawnPrefab, world, Quaternion.identity, RoundManager.Instance.spawnedScrapContainer);
            var grabbable = go.GetComponent<GrabbableObject>();
            grabbable.fallTime = 1f;
            grabbable.hasHitGround = true;
            grabbable.isInFactory = true;
            var net = go.GetComponent<NetworkObject>();
            net.Spawn();

            int value = RollValue(stage);
            ScrapValue.HostSet(net, value);
            Plugin.Log.LogInfo($"{item.itemName} spawned in the arena, worth {value}.");
        }

        private static int RollValue(BowserStage stage)
        {
            int min, max;
            switch (stage)
            {
                case BowserStage.FireSea:
                    min = ModConfig.KeyValueFireSeaMin.Value;
                    max = ModConfig.KeyValueFireSeaMax.Value;
                    break;
                case BowserStage.Sky:
                    min = ModConfig.StarValueMin.Value;
                    max = ModConfig.StarValueMax.Value;
                    break;
                default:
                    min = ModConfig.KeyValueDarkWorldMin.Value;
                    max = ModConfig.KeyValueDarkWorldMax.Value;
                    break;
            }
            if (max < min)
            {
                max = min;
            }
            return Random.Range(min, max + 1);
        }

        /// <summary>Ícone e sons emprestados de um scrap do jogo (a chave usa os da chave do jogo).</summary>
        public static void FillFromVanilla(Item item, string borrowFrom)
        {
            if (item.itemIcon != null || StartOfRound.Instance == null)
            {
                return;
            }
            var all = StartOfRound.Instance.allItemsList.itemsList;
            var source = all.FirstOrDefault(i => i != null && i.itemName == borrowFrom)
                ?? all.FirstOrDefault(i => i != null && i.isScrap && i.itemIcon != null);
            if (source == null)
            {
                return;
            }
            item.itemIcon = source.itemIcon;
            item.grabSFX = source.grabSFX;
            item.dropSFX = source.dropSFX;
            item.pocketSFX = source.pocketSFX;
            item.grabAnim = source.grabAnim;
            item.pocketAnim = source.pocketAnim;
        }
    }

    /// <summary>O que muda de uma recompensa para outra (implementado pela classe do item).</summary>
    internal interface ITrophy
    {
        GlbModel Model { get; }
        float Height { get; }
        /// <summary>Som tocado na primeira vez que o jogador local pega (null = nenhum).</summary>
        string Jingle { get; }
        /// <summary>Gira devagar no chão, como as recompensas no SM64.</summary>
        bool SpinsOnFloor { get; }

        /// <summary>Pose do modelo na mão, no espaço do item; false = a mesma do chão (sem girar).</summary>
        bool HeldPose(Bounds model, out Vector3 position, out Quaternion rotation, out float scale);

        /// <summary>Malha usada na mão no lugar de mesh (null = a mesma do chão).</summary>
        Mesh HeldMesh(Mesh mesh);
    }

    /// <summary>Item que se veste (boné, jaqueta): vestido ele fica escondido de propósito.</summary>
    internal interface IWearable
    {
        GameNetcodeStuff.PlayerControllerB Wearer { get; }
    }

    /// <summary>
    /// Parte visual das recompensas, separada da classe do item (a chave herda da pá do jogo, a
    /// estrela é um scrap comum): põe o modelo do SM64 (normalizado para um tamanho que caiba na
    /// mão), gira devagar no chão como no jogo original e toca o jingle na primeira vez que alguém pega.
    /// </summary>
    internal class TrophyModel : MonoBehaviour
    {
        private GrabbableObject item;
        private ITrophy trophy;
        private Transform modelRoot;
        private GameObject model;
        private Bounds modelBounds;
        private MeshFilter[] filters;
        private Mesh[] floorMeshes;
        private bool heldShape;
        private bool jinglePlayed;
        private ScanNodeProperties scanNode;
        private float wrongSince = -1f;
        private bool warnedHidden;

        /// <summary>Raiz do modelo (null até os assets carregarem); o boné do Mario a move ao colocar.</summary>
        public Transform ModelRoot => modelRoot;

        /// <summary>Centro do modelo no mundo (pela caixa das malhas).</summary>
        public Vector3 ModelCenter => modelRoot.TransformPoint(modelBounds.center);

        private void Awake()
        {
            item = GetComponent<GrabbableObject>();
            trophy = GetComponent<ITrophy>();
            ShipSave.Unhide(gameObject);
            // GrabbableObject.PlayDropSFX usa a AudioSource da raiz; sem ela, NRE em todo frame até cair
            if (GetComponent<AudioSource>() == null)
            {
                Assets.ModAudio.AddSource(gameObject, 2f, 25f);
            }
        }

        private void Start()
        {
            var src = GetComponent<AudioSource>();
            if (src != null && src.outputAudioMixerGroup == null)
            {
                src.outputAudioMixerGroup = Assets.ModAudio.MixerGroup;
            }
            EnsureModel();
        }

        private void Update()
        {
            if (item == null || trophy == null)
            {
                return;
            }
            if (modelRoot == null)
            {
                EnsureModel();
                return;
            }
            GuardVisible();
            bool held = item.isHeld || item.isHeldByEnemy || item.isPocketed;
            if (held != heldShape)
            {
                SetHeldShape(held);
            }
            // nas mãos do Mario o item fica do tamanho do chão (a pose na mão é a do funcionário)
            if (held && !Mario.MarioHands.Has(item.playerHeldBy))
            {
                if (trophy.HeldPose(modelBounds, out var pos, out var rot, out float scale))
                {
                    modelRoot.localPosition = pos;
                    modelRoot.localRotation = rot;
                    modelRoot.localScale = Vector3.one * scale;
                }
                else
                {
                    ResetPose();
                }
            }
            else
            {
                if (modelRoot.localScale != Vector3.one || modelRoot.localPosition != Vector3.zero)
                {
                    ResetPose();
                }
                // girando devagar no chão, como no SM64
                if (trophy.SpinsOnFloor)
                {
                    modelRoot.Rotate(0f, 120f * Time.deltaTime, 0f, Space.Self);
                }
            }
            if (!jinglePlayed && trophy.Jingle != null && item.isHeld && item.playerHeldBy != null && item.playerHeldBy == PlayerWarp.Local)
            {
                jinglePlayed = true;
                ModAudio.Play2D(trophy.Jingle, 0.8f);
            }
        }

        /// <summary>
        /// O jogo esconde as malhas do item no bolso e na escada (hidePlayerItem), e o mod enquanto vestido.
        /// A jaqueta e o boné já ficaram invisíveis fora disso (na mão, depois de escada) e sem o ponto do
        /// scan: passado meio segundo assim, o modelo e o scan voltam, com o estado do item no log.
        /// </summary>
        private void GuardVisible()
        {
            bool worn = (item as IWearable)?.Wearer != null;
            var holder = item.playerHeldBy;
            bool busy = item.isHeld && holder != null && (holder.isClimbingLadder || holder.inSpecialInteractAnimation || holder.inVehicleAnimation);
            bool hiddenOk = worn || item.isPocketed || busy;
            var r = item.mainObjectRenderer;
            bool meshWrong = !hiddenOk && r != null && !r.enabled;
            if (scanNode == null)
            {
                scanNode = GetComponentInChildren<ScanNodeProperties>(true);
            }
            bool scanWrong = !worn && !item.isHeld && !item.isPocketed && scanNode != null && !scanNode.gameObject.activeSelf;
            if (!meshWrong && !scanWrong)
            {
                wrongSince = -1f;
                return;
            }
            if (wrongSince < 0f)
            {
                wrongSince = Time.time;
                return;
            }
            if (Time.time - wrongSince < 0.5f)
            {
                return;
            }
            wrongSince = -1f;
            if (!warnedHidden)
            {
                warnedHidden = true;
                Plugin.Log.LogWarning($"{item.itemProperties.itemName}: model hidden {meshWrong}, scan off {scanWrong} for no reason " +
                                      $"(held {item.isHeld}, pocketed {item.isPocketed}, by enemy {item.isHeldByEnemy}, holder {(holder != null ? holder.playerUsername : "none")}, " +
                                      $"parent {(transform.parent != null ? transform.parent.name : "none")}); showing it again.");
            }
            if (meshWrong)
            {
                item.EnableItemMeshes(true);
            }
            if (scanWrong)
            {
                scanNode.gameObject.SetActive(true);
            }
        }

        /// <summary>Troca as malhas do chão pelas da mão (ou volta) e mede a caixa de novo.</summary>
        private void SetHeldShape(bool held)
        {
            heldShape = held;
            if (filters == null)
            {
                return;
            }
            for (int i = 0; i < filters.Length; i++)
            {
                if (filters[i] != null)
                {
                    filters[i].sharedMesh = (held ? trophy.HeldMesh(floorMeshes[i]) : null) ?? floorMeshes[i];
                }
            }
            modelBounds = LocalBounds(modelRoot, model);
        }

        private void ResetPose()
        {
            modelRoot.localPosition = Vector3.zero;
            modelRoot.localRotation = Quaternion.identity;
            modelRoot.localScale = Vector3.one;
        }

        /// <summary>O modelo .glb, com a base em y = 0 e a altura pedida.</summary>
        private void EnsureModel()
        {
            if (modelRoot != null || trophy == null || !ModAssets.Loaded || trophy.Model == null)
            {
                return;
            }
            modelRoot = new GameObject("Model").transform;
            modelRoot.SetParent(transform, false);
            model = trophy.Model.Spawn(transform.position, transform.rotation, 1f, modelRoot);
            // casos alternativos de um switch do geolayout (o boné tem a mesma malha em opaco e transparente;
            // o pinguim tem os olhos): só o caso 0 aparece, os outros ficam desligados para quem quiser trocar
            foreach (var t in model.GetComponentsInChildren<Transform>(true))
            {
                if (t.name.Contains("_case") && !t.name.EndsWith("_case0"))
                {
                    t.gameObject.SetActive(false);
                }
            }
            var renderers = model.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0)
            {
                return;
            }
            var b = renderers[0].bounds;
            foreach (var r in renderers)
            {
                b.Encapsulate(r.bounds);
            }
            float k = b.size.y > 0.001f ? trophy.Height / b.size.y : 1f;
            model.transform.localScale = Vector3.one * k;
            var pivot = new Vector3(b.center.x, b.min.y, b.center.z);
            model.transform.position -= (pivot - transform.position) * k;
            item.mainObjectRenderer = renderers[0] as MeshRenderer;
            foreach (var r in renderers)
            {
                r.gameObject.layer = gameObject.layer;
            }
            filters = model.GetComponentsInChildren<MeshFilter>(true);
            floorMeshes = filters.Select(f => f.sharedMesh).ToArray();
            heldShape = false;
            modelBounds = LocalBounds(modelRoot, model);
        }

        /// <summary>Caixa (pelas malhas, não pelos renderers) de tudo abaixo de obj, no espaço de root.</summary>
        public static Bounds LocalBounds(Transform root, GameObject obj)
        {
            bool first = true;
            var result = new Bounds();
            foreach (var mf in obj.GetComponentsInChildren<MeshFilter>(true))
            {
                // o ScanNode dos itens do jogo tem um cubo com renderer (layer 22)
                if (mf.sharedMesh == null || mf.GetComponent<Renderer>() == null || mf.gameObject.layer == 22)
                {
                    continue;
                }
                var mb = mf.sharedMesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var corner = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var p = root.InverseTransformPoint(mf.transform.TransformPoint(corner));
                    if (first)
                    {
                        result = new Bounds(p, Vector3.zero);
                        first = false;
                    }
                    else
                    {
                        result.Encapsulate(p);
                    }
                }
            }
            return result;
        }
    }

    /// <summary>
    /// A chave do Bowser (Dark World e Fire Sea): vale dinheiro na Company e é uma arma como a pá
    /// do jogo (herda dela: segure o botão para preparar, solte para bater). A segunda utilidade que
    /// o jogador vai propor entra aqui.
    /// </summary>
    internal class BowserKeyItem : Shovel, ITrophy
    {
        public GlbModel Model => ModAssets.Key;
        public float Height => 0.7f;
        public string Jingle => "jingle_key";
        public bool SpinsOnFloor => true;

        public override void Start()
        {
            BowserRewards.FillFromVanilla(itemProperties, "Key");
            ShovelStyle.CopyParts(this, ShovelStyle.Copy(itemProperties));
            base.Start();
        }

        // keyblade: na mão o anel fica do tamanho da lâmina da pá e só a haste estica até o cabo
        private const float BowHeight = 0.5f;
        // corte da haste, em fração do comprimento a partir da ponta do anel (cai no vão entre o
        // colar do anel, 52%, e o começo dos dentes, 68%: ali só a haste atravessa)
        private const float ShaftCut = 0.6f;
        private static readonly Dictionary<Mesh, Mesh> keyblades = new Dictionary<Mesh, Mesh>();
        // lado do anel no X do modelo (+1 ou -1), lido da malha
        private static float bowSide = 1f;

        /// <summary>A chave com a haste esticada até o comprimento da pá (os dentes ficam no cabo).</summary>
        public Mesh HeldMesh(Mesh mesh)
        {
            if (!ShovelStyle.HasShape || mesh == null || !mesh.isReadable)
            {
                return null;
            }
            if (keyblades.TryGetValue(mesh, out var cached) && cached != null)
            {
                return cached;
            }
            var v = mesh.vertices;
            var b = mesh.bounds;
            if (v.Length == 0 || b.size.x < 0.001f || b.size.y < 0.001f)
            {
                return null;
            }
            // o anel com os chifres é a parte mais alta da chave
            float top = 0f;
            foreach (var p in v)
            {
                top = Mathf.Max(top, Mathf.Abs(p.y - b.center.y));
            }
            float sum = 0f;
            int n = 0;
            foreach (var p in v)
            {
                if (Mathf.Abs(p.y - b.center.y) > top * 0.8f)
                {
                    sum += p.x;
                    n++;
                }
            }
            bowSide = n > 0 && sum / n < b.center.x ? -1f : 1f;

            float length = b.size.x;
            float extra = Mathf.Max(0f, ShovelStyle.Length * b.size.y / BowHeight - length);
            float bowEnd = bowSide > 0f ? b.max.x : b.min.x;
            for (int i = 0; i < v.Length; i++)
            {
                if (Mathf.Abs(bowEnd - v[i].x) > length * ShaftCut)
                {
                    v[i].x -= bowSide * extra;
                }
            }
            var blade = Object.Instantiate(mesh);
            blade.name = mesh.name + "_keyblade";
            blade.vertices = v;
            blade.RecalculateBounds();
            keyblades[mesh] = blade;
            Plugin.Log.LogInfo($"Bowser's key held as a keyblade: bow at {(bowSide > 0f ? "+X" : "-X")}, " +
                               $"shaft +{extra:F2} units ({length:F2} -> {blade.bounds.size.x:F2}).");
            return blade;
        }

        /// <summary>O anel da chave vai onde fica a lâmina da pá, e a ponta dos dentes no cabo.</summary>
        public bool HeldPose(Bounds key, out Vector3 position, out Quaternion rotation, out float scale)
        {
            position = Vector3.zero;
            rotation = Quaternion.identity;
            scale = 1f;
            if (!ShovelStyle.HasShape || key.size.x < 0.001f)
            {
                return false;
            }
            rotation = Quaternion.FromToRotation(Vector3.right * bowSide, ShovelStyle.Blade);
            scale = ShovelStyle.Length / key.size.x;
            position = ShovelStyle.Center - rotation * (key.center * scale);
            return true;
        }
    }

    /// <summary>
    /// A Grand Star do Bowser in the Sky: grande, de duas mãos e segurada como o rolo de papel higiênico do
    /// jogo (bem na frente da câmera, atrapalhando a visão), então carregar o prêmio maior tem um custo.
    /// </summary>
    internal class GrandStarItem : PhysicsProp, ITrophy
    {
        public GlbModel Model => ModAssets.Star;
        public float Height => 0.75f;
        public string Jingle => "jingle_star";
        public bool SpinsOnFloor => true;

        public override void Start()
        {
            BowserRewards.FillFromVanilla(itemProperties, "Golden cup");
            PaperHold.Copy(itemProperties, "Grand Star");
            base.Start();
        }

        // na mão: vezes o tamanho do rolo de papel, no mesmo lugar (tapa boa parte da tela, pedido do usuário)
        private const float StarHeldSize = 1.8f;

        /// <summary>Na mão: maior que o rolo de papel e no mesmo lugar (cobrindo boa parte da tela).</summary>
        public bool HeldPose(Bounds model, out Vector3 position, out Quaternion rotation, out float scale)
        {
            return PaperHold.Pose(model, StarHeldSize, out position, out rotation, out scale);
        }

        public Mesh HeldMesh(Mesh mesh) => null;

        /// <summary>
        /// Depois de o item ir para a mão: a pose do papel a deixava deitada; fica em pé, de frente para
        /// quem segura (a câmera dele, para o dono), girando em volta do próprio centro.
        /// </summary>
        public override void LateUpdate()
        {
            base.LateUpdate();
            var visual = GetComponent<TrophyModel>();
            var root = visual != null ? visual.ModelRoot : null;
            if (root == null || !isHeld || isPocketed || playerHeldBy == null || Mario.MarioHands.Has(playerHeldBy))
            {
                return;
            }
            // de pé e de frente para quem segura, inclinando junto com a vista (as mãos sobem e descem com a
            // câmera; deitada no plano a estrela "soltava" das mãos ao olhar para cima ou para baixo)
            var cam = playerHeldBy.gameplayCamera != null ? playerHeldBy.gameplayCamera.transform : playerHeldBy.transform;
            var center = visual.ModelCenter;
            root.rotation = Quaternion.LookRotation(-cam.forward, cam.up);
            root.position += center - visual.ModelCenter;
        }
    }

    /// <summary>
    /// Segurar com as duas mãos como o rolo de papel higiênico do jogo (animações, deslocamentos e
    /// tamanho na mão), para itens grandes do mod (Grand Star, pinguim). Lido uma vez do item do jogo.
    /// </summary>
    internal static class PaperHold
    {
        private static bool read;
        private static Item paper;
        private static bool hasShape;
        private static Vector3 center;
        private static float size;

        public static void Copy(Item item, string who)
        {
            if (!read && StartOfRound.Instance != null)
            {
                read = true;
                var all = StartOfRound.Instance.allItemsList.itemsList;
                paper = all.FirstOrDefault(i => i != null && i.itemName == "Toilet paper")
                    ?? all.FirstOrDefault(i => i != null && i.isScrap && i.twoHanded && i.twoHandedAnimation);
                if (paper != null && paper.spawnPrefab != null)
                {
                    var b = TrophyModel.LocalBounds(paper.spawnPrefab.transform, paper.spawnPrefab);
                    // a caixa sai no espaço da raiz, que tem escala própria (sem ela o papel media 2,36 m e a
                    // estrela ficava em volta da câmera); como na chave
                    var rootScale = paper.spawnPrefab.transform.localScale;
                    b = new Bounds(Vector3.Scale(b.center, rootScale), Vector3.Scale(b.size, rootScale));
                    center = b.center;
                    size = Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));
                    // um rolo de papel não passa de 1 m: medida maior é erro de escala (o item engoliria a câmera)
                    if (size > 1f)
                    {
                        Plugin.Log.LogWarning($"Toilet paper measured {size:F2} m; using 0.40 m for two-handed mod items.");
                        center *= 0.4f / size;
                        size = 0.4f;
                    }
                    hasShape = size > 0.05f;
                }
                Plugin.Log.LogInfo($"Two-handed mod items are held like the {paper?.itemName ?? "default"} (size {size:F2} m, root scale {paper?.spawnPrefab?.transform.localScale}).");
            }
            item.twoHanded = true;
            if (paper == null)
            {
                item.twoHandedAnimation = true;
                item.grabAnim = "HoldLung";
                Plugin.Log.LogWarning(who + ": vanilla two-handed item not found, using defaults.");
                return;
            }
            item.twoHandedAnimation = paper.twoHandedAnimation;
            item.grabAnim = paper.grabAnim;
            item.grabAnimationTime = paper.grabAnimationTime;
            item.throwAnim = paper.throwAnim;
            item.positionOffset = paper.positionOffset;
            item.rotationOffset = paper.rotationOffset;
            item.disableHandsOnWall = paper.disableHandsOnWall;
        }

        /// <summary>Pose do modelo na mão: do tamanho do rolo de papel vezes factor, no mesmo lugar.</summary>
        public static bool Pose(Bounds model, float factor, out Vector3 position, out Quaternion rotation, out float scale)
        {
            position = Vector3.zero;
            rotation = Quaternion.identity;
            scale = 1f;
            float own = Mathf.Max(model.size.x, Mathf.Max(model.size.y, model.size.z));
            if (!hasShape || own < 0.001f)
            {
                return false;
            }
            scale = size * factor / own;
            position = center - model.center * scale;
            return true;
        }
    }
}

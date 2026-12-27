using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace BowserMod.Leon
{
    /// <summary>
    /// Item que diz o próprio tamanho e ícone na maleta (itens feitos de sprite: a malha é um quadro com
    /// margem transparente e não diz o tamanho do que aparece).
    /// </summary>
    internal interface ICaseItem
    {
        bool CaseLook(out int w, out int h, out Texture icon, out Rect uv);
    }

    /// <summary>
    /// Tamanho em blocos e ícone de um item para a maleta, tirados do próprio modelo (funciona com qualquer
    /// item, de outros mods também). Blocos: as duas maiores medidas do modelo em blocos de 12,5 cm (a
    /// escala do RE4: a Shotgun de ~1 m tem 8 blocos, game/puzzle.cpp piece_info). Ícone: uma foto do modelo
    /// visto de lado (a maior medida na horizontal), numa câmera HDRP longe de tudo, com luz própria; o fundo
    /// sai transparente comparando duas fotos (fundo preto e fundo branco) e a luz é ajustada até a foto ficar
    /// com brilho médio. Se a foto falhar, usa o ícone do item no jogo.
    /// </summary>
    internal static class ItemIcons
    {
        // os itens do Lethal são bem maiores que os do RE4 (onde o bloco é ~12,5 cm): 20 cm por bloco, e um
        // item nunca ocupa mais que 8 × 4 da maleta S
        public const float BlockSize = 0.2f;
        public const int MaxW = 8, MaxH = 4;
        private const int PixelsPerBlock = 48;
        private static readonly Vector3 Studio = new Vector3(0f, -4000f, 0f);

        public sealed class Info
        {
            public int W, H;
            public Texture Texture;
            public Rect Uv = new Rect(0f, 0f, 1f, 1f);
            // a luz que deixou a foto com brilho médio (a tela "Take" usa a mesma)
            public float Lumen;
            // ícone dado pelo item (ICaseItem): a tela "Take" gira a imagem em vez do modelo
            public bool Flat;
        }

        private static readonly Dictionary<string, Info> cache = new Dictionary<string, Info>();
        private static int studioLayer = -1;

        public static Info Get(GrabbableObject item)
        {
            string key = item.itemProperties != null ? item.itemProperties.itemName : item.name;
            if (cache.TryGetValue(key, out var info) && info.Texture != null)
            {
                return info;
            }
            info = new Info();
            if (item is ICaseItem own && own.CaseLook(out int ow, out int oh, out var tex, out var uv) && tex != null)
            {
                info.W = Mathf.Clamp(ow, 1, MaxW);
                info.H = Mathf.Clamp(oh, 1, MaxH);
                info.Texture = tex;
                info.Uv = uv;
                info.Flat = true;
                Plugin.Log.LogInfo($"Leon's case: {key} is {info.W}x{info.H} blocks (its own icon).");
                cache[key] = info;
                return info;
            }
            var parts = Parts(item);
            var bounds = LocalBounds(item, parts);
            var size = Vector3.Scale(bounds.size, Abs(item.transform.lossyScale));
            SortAxes(size, out int longAxis, out int midAxis, out _);
            // o que passa de CompressFrom conta pela metade (um eixo de 2 m não precisa de 10 blocos); passando
            // de 8 × 4, encolhe os dois lados juntos (mantendo a proporção, senão o modelo sobra na peça);
            // sobra de menos de 30% de um bloco não conta
            float w = Compress(size[longAxis]) / BlockSize, h = Compress(size[midAxis]) / BlockSize;
            float fit = Mathf.Min(1f, MaxW / w, MaxH / h);
            info.W = Mathf.Clamp(Mathf.CeilToInt(w * fit - 0.3f), 1, MaxW);
            info.H = Mathf.Clamp(Mathf.CeilToInt(h * fit - 0.3f), 1, MaxH);
            info.Lumen = StudioSet.DefaultLumen(item);
            try
            {
                info.Texture = Photograph(item, info.W, info.H, out info.Lumen);
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogWarning($"Leon's case: icon photo of {key} failed ({e.Message}); using the game's icon.");
            }
            if (info.Texture == null && item.itemProperties != null && item.itemProperties.itemIcon != null)
            {
                var sprite = item.itemProperties.itemIcon;
                info.Texture = sprite.texture;
                var r = sprite.textureRect;
                info.Uv = new Rect(r.x / sprite.texture.width, r.y / sprite.texture.height, r.width / sprite.texture.width, r.height / sprite.texture.height);
            }
            Plugin.Log.LogInfo($"Leon's case: {key} is {info.W}x{info.H} blocks ({size.x:F2} x {size.y:F2} x {size.z:F2} m).");
            cache[key] = info;
            return info;
        }

        private static Vector3 Abs(Vector3 v) => new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));

        private const float CompressFrom = 0.5f;

        private static float Compress(float meters) => meters <= CompressFrom ? meters : CompressFrom + (meters - CompressFrom) * 0.5f;

        private static void SortAxes(Vector3 size, out int longAxis, out int midAxis, out int shortAxis)
        {
            int[] axes = { 0, 1, 2 };
            System.Array.Sort(axes, (a, b) => size[b].CompareTo(size[a]));
            longAxis = axes[0];
            midAxis = axes[1];
            shortAxis = axes[2];
        }

        /// <summary>As malhas visíveis do item (sem o cubo do scan, camada 22).</summary>
        private static List<(Mesh mesh, Material[] mats, Matrix4x4 local)> Parts(GrabbableObject item)
        {
            var list = new List<(Mesh, Material[], Matrix4x4)>();
            var toItem = item.transform.worldToLocalMatrix;
            var prefab = item.itemProperties != null && item.itemProperties.spawnPrefab != null ? item.itemProperties.spawnPrefab.transform : null;
            foreach (var r in item.GetComponentsInChildren<Renderer>(true))
            {
                if (r.gameObject.layer == 22 || !Visible(r, item.transform, prefab))
                {
                    continue;
                }
                Mesh mesh = null;
                if (r is SkinnedMeshRenderer smr && smr.sharedMesh != null)
                {
                    mesh = new Mesh();
                    smr.BakeMesh(mesh, true);
                }
                else if (r is MeshRenderer)
                {
                    var mf = r.GetComponent<MeshFilter>();
                    mesh = mf != null ? mf.sharedMesh : null;
                }
                if (mesh == null)
                {
                    continue;
                }
                list.Add((mesh, r.sharedMaterials, toItem * r.transform.localToWorldMatrix));
            }
            return list;
        }

        /// <summary>
        /// Cópia só visual do item (malhas e materiais) dentro de parent, na camada do estúdio (só as câmeras
        /// do mod veem). center/size: a caixa dela no espaço da cópia, já com a escala do item; os eixos em
        /// ordem de tamanho (0 x, 1 y, 2 z).
        /// </summary>
        public static GameObject BuildCopy(GrabbableObject item, Transform parent, out Vector3 center, out Vector3 size,
            out int longAxis, out int midAxis, out int shortAxis)
        {
            var parts = Parts(item);
            var bounds = LocalBounds(item, parts);
            var scale = Abs(item.transform.lossyScale);
            int layer = StudioLayer();
            var root = new GameObject("BowserMod.ItemCopy");
            root.layer = layer;
            root.transform.SetParent(parent, false);
            root.transform.localScale = scale;
            foreach (var (mesh, mats, local) in parts)
            {
                var go = new GameObject("part");
                go.layer = layer;
                go.transform.SetParent(root.transform, false);
                go.transform.localPosition = local.GetColumn(3);
                go.transform.localRotation = local.rotation;
                go.transform.localScale = local.lossyScale;
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterials = mats;
                mr.shadowCastingMode = ShadowCastingMode.Off;
            }
            center = Vector3.Scale(bounds.center, scale);
            size = Vector3.Scale(bounds.size, scale);
            SortAxes(size, out longAxis, out midAxis, out shortAxis);
            return root;
        }

        /// <summary>A camada sem nome que só as câmeras do mod desenham.</summary>
        public static int Layer => StudioLayer();

        /// <summary>
        /// A peça aparece no item de verdade? Efeitos (clarão da flashbang, feixes, partes de animação) ficam
        /// desligados no prefab e só ligam no uso: a mesma peça desligada no prefab (pelo caminho) não conta.
        /// Itens montados em tempo de execução (os do mod) não têm a peça no prefab: valem as ligadas.
        /// </summary>
        private static bool Visible(Renderer r, Transform root, Transform prefab)
        {
            if (!r.gameObject.activeSelf && r.transform != root)
            {
                return false;
            }
            // dentro de uma alternativa desligada (os olhos do pinguim, *_caseN do TrophyModel); outros grupos
            // desligados podem ser o modelo de um item do mod guardado no bolso, que conta
            for (var t = r.transform.parent; t != null && t != root; t = t.parent)
            {
                if (!t.gameObject.activeSelf && t.name.Contains("_case"))
                {
                    return false;
                }
            }
            if (prefab == null)
            {
                return true;
            }
            string path = PathFrom(root, r.transform);
            var twin = path.Length == 0 ? prefab : prefab.Find(path);
            if (twin == null)
            {
                // não existe no prefab: o modelo posto em tempo de execução (itens do mod), que fica desligado
                // no bolso mas é o item de verdade
                return true;
            }
            var pr = twin.GetComponent(r.GetType()) as Renderer;
            return pr != null && pr.enabled && twin.gameObject.activeSelf;
        }

        private static string PathFrom(Transform root, Transform t)
        {
            var names = new List<string>();
            for (var x = t; x != null && x != root; x = x.parent)
            {
                names.Add(x.name);
            }
            names.Reverse();
            return string.Join("/", names);
        }

        /// <summary>Caixa das malhas no espaço do item (sem a escala da raiz).</summary>
        private static Bounds LocalBounds(GrabbableObject item, List<(Mesh mesh, Material[] mats, Matrix4x4 local)> parts)
        {
            bool any = false;
            var b = new Bounds();
            foreach (var (mesh, _, local) in parts)
            {
                var mb = mesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var corner = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var p = local.MultiplyPoint3x4(corner);
                    if (!any)
                    {
                        b = new Bounds(p, Vector3.zero);
                        any = true;
                    }
                    else
                    {
                        b.Encapsulate(p);
                    }
                }
            }
            if (!any)
            {
                b = new Bounds(Vector3.zero, Vector3.one * 0.2f);
            }
            return b;
        }

        private static int StudioLayer()
        {
            if (studioLayer >= 0)
            {
                return studioLayer;
            }
            // a camada sem nome mais alta (o jogo não desenha nada nela)
            for (int i = 31; i >= 8; i--)
            {
                if (string.IsNullOrEmpty(LayerMask.LayerToName(i)))
                {
                    return studioLayer = i;
                }
            }
            return studioLayer = 31;
        }

        /// <summary>
        /// O "estúdio": uma cópia das malhas do item longe de tudo, numa camada que só a câmera dele vê, com
        /// duas luzes próprias e as configurações do HDRP que mudariam a cor desligadas (pós-processo, exposição
        /// automática, neblina). Serve para a foto do ícone e para o item girando na tela "Take".
        /// </summary>
        internal sealed class StudioSet
        {
            public GameObject Root;
            public Camera Camera;
            public HDAdditionalCameraData Hd;
            public RenderTexture Target;
            public Vector3 Center;
            public Vector3 Up;
            private HDAdditionalLightData key, fill;
            private readonly List<Object> objects = new List<Object>();

            /// <summary>
            /// Monta o estúdio. turntable: câmera que cabe o item girando em volta do eixo "para cima" (a medida
            /// do meio), senão a câmera justa na vista de lado (aspect = largura/altura da foto).
            /// </summary>
            public static StudioSet Build(GrabbableObject item, int pw, int ph, bool turntable)
            {
                var parts = Parts(item);
                var bounds = LocalBounds(item, parts);
                var scaled = Vector3.Scale(bounds.size, Abs(item.transform.lossyScale));
                SortAxes(scaled, out int longAxis, out int midAxis, out int shortAxis);
                int layer = StudioLayer();
                var set = new StudioSet();
                var root = new GameObject("BowserMod.IconStudio");
                set.Root = root;
                set.objects.Add(root);
                root.transform.position = Studio + (turntable ? Vector3.right * 50f : Vector3.zero);
                root.transform.localScale = Abs(item.transform.lossyScale);
                foreach (var (mesh, mats, local) in parts)
                {
                    var go = new GameObject("part");
                    go.layer = layer;
                    go.transform.SetParent(root.transform, false);
                    go.transform.localPosition = local.GetColumn(3);
                    go.transform.localRotation = local.rotation;
                    go.transform.localScale = local.lossyScale;
                    go.AddComponent<MeshFilter>().sharedMesh = mesh;
                    var mr = go.AddComponent<MeshRenderer>();
                    mr.sharedMaterials = mats;
                    mr.shadowCastingMode = ShadowCastingMode.Off;
                }
                // a câmera olha ao longo da menor medida, com a do meio para cima: a maior fica na horizontal
                Vector3 Axis(int a) => root.transform.TransformDirection(a == 0 ? Vector3.right : a == 1 ? Vector3.up : Vector3.forward).normalized;
                var center = root.transform.TransformPoint(bounds.center);
                var size = scaled;
                var look = Axis(shortAxis);
                var up = Axis(midAxis);
                set.Center = center;
                set.Up = up;
                float radius = size.magnitude / 2f;
                float depth = size.magnitude + 1f;

                var camGo = new GameObject("BowserMod.IconCamera");
                set.objects.Add(camGo);
                camGo.transform.position = center - look * depth;
                camGo.transform.rotation = Quaternion.LookRotation(look, up);
                var cam = camGo.AddComponent<Camera>();
                cam.enabled = false;
                cam.orthographic = true;
                float aspect = (float)pw / ph;
                cam.orthographicSize = turntable
                    ? Mathf.Max(radius, radius / aspect) * 1.05f
                    : Mathf.Max(size[midAxis] / 2f, size[longAxis] / 2f / aspect) * 1.08f;
                cam.nearClipPlane = 0.01f;
                cam.farClipPlane = depth * 2f + 1f;
                cam.cullingMask = 1 << layer;
                cam.aspect = aspect;
                var hd = camGo.AddComponent<HDAdditionalCameraData>();
                hd.volumeLayerMask = 0;
                hd.probeLayerMask = 0;
                hd.clearColorMode = HDAdditionalCameraData.ClearColorMode.Color;
                hd.backgroundColorHDR = Color.black;
                hd.customRenderingSettings = true;
                foreach (var field in new[]
                         {
                             FrameSettingsField.Postprocess, FrameSettingsField.ExposureControl, FrameSettingsField.AtmosphericScattering,
                             FrameSettingsField.Volumetrics, FrameSettingsField.SSAO, FrameSettingsField.SSR, FrameSettingsField.ContactShadows,
                             FrameSettingsField.MotionVectors, FrameSettingsField.ShadowMaps,
                         })
                {
                    hd.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)field] = true;
                    hd.renderingPathCustomFrameSettings.SetEnabled(field, false);
                }
                set.Camera = cam;
                set.Hd = hd;

                // luz principal de cima/frente e uma de preenchimento do outro lado
                float away = size.magnitude + 0.6f;
                set.key = set.Light(center - look * away + up * size.magnitude, size.magnitude * 4f + 3f);
                set.fill = set.Light(center - look * away - Vector3.Cross(look, up) * size.magnitude, size.magnitude * 4f + 3f);

                set.Target = new RenderTexture(pw, ph, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                set.objects.Add(set.Target);
                cam.targetTexture = set.Target;
                return set;
            }

            /// <summary>Luz inicial pelo tamanho (o ajuste fino é o da foto).</summary>
            public static float DefaultLumen(GrabbableObject item)
            {
                var b = LocalBounds(item, Parts(item));
                float away = Vector3.Scale(b.size, Abs(item.transform.lossyScale)).magnitude + 0.6f;
                return 60f * Mathf.Max(1f, away * away);
            }

            public void SetLumen(float lumen)
            {
                key.SetIntensity(lumen, LightUnit.Lumen);
                fill.SetIntensity(lumen * 0.4f, LightUnit.Lumen);
            }

            private HDAdditionalLightData Light(Vector3 at, float range)
            {
                var go = new GameObject("BowserMod.IconLight");
                objects.Add(go);
                go.transform.position = at;
                var hd = go.AddHDLight(HDLightTypeAndShape.Point);
                hd.SetRange(range);
                hd.affectsVolumetric = false;
                go.GetComponent<Light>().shadows = LightShadows.None;
                return hd;
            }

            public void Destroy()
            {
                foreach (var o in objects)
                {
                    if (o != null)
                    {
                        Object.Destroy(o);
                    }
                }
                objects.Clear();
            }
        }

        private static Texture2D Photograph(GrabbableObject item, int w, int h, out float lumen)
        {
            int pw = w * PixelsPerBlock, ph = h * PixelsPerBlock;
            var set = StudioSet.Build(item, pw, ph, turntable: false);
            lumen = StudioSet.DefaultLumen(item);
            try
            {
                Texture2D result = null;
                for (int attempt = 0; attempt < 4; attempt++)
                {
                    set.SetLumen(lumen);
                    var black = Shoot(set.Camera, set.Hd, set.Target, Color.black);
                    var white = Shoot(set.Camera, set.Hd, set.Target, Color.white);
                    if (result != null)
                    {
                        Object.Destroy(result);
                    }
                    result = Matte(black, white, pw, ph, out float coverage, out float brightness);
                    if (coverage < 0.01f)
                    {
                        Object.Destroy(result);
                        return null;
                    }
                    // brilho médio do item (sRGB) perto de 0,5
                    if (brightness > 0.35f && brightness < 0.7f)
                    {
                        break;
                    }
                    float linear = Mathf.Pow(Mathf.Max(brightness, 0.01f), 2.2f);
                    lumen *= Mathf.Clamp(0.22f / linear, 0.05f, 40f);
                }
                return result;
            }
            finally
            {
                set.Destroy();
            }
        }

        private static Color32[] Shoot(Camera cam, HDAdditionalCameraData hd, RenderTexture rt, Color background)
        {
            hd.backgroundColorHDR = background;
            cam.Render();
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            tex.Apply(false);
            RenderTexture.active = prev;
            var px = tex.GetPixels32();
            Object.Destroy(tex);
            return px;
        }

        /// <summary>Fundo transparente: onde as duas fotos diferem é fundo (alfa = 1 − (branco − preto)).</summary>
        private static Texture2D Matte(Color32[] black, Color32[] white, int w, int h, out float coverage, out float brightness)
        {
            var px = new Color32[black.Length];
            int solid = 0;
            float sum = 0f;
            for (int i = 0; i < px.Length; i++)
            {
                var b = black[i];
                var wh = white[i];
                float diff = ((wh.r - b.r) + (wh.g - b.g) + (wh.b - b.b)) / (3f * 255f);
                float a = Mathf.Clamp01(1f - diff);
                if (a < 0.02f)
                {
                    px[i] = new Color32(0, 0, 0, 0);
                    continue;
                }
                // a foto com fundo preto é a cor já multiplicada pelo alfa
                px[i] = new Color32((byte)Mathf.Min(255, b.r / a), (byte)Mathf.Min(255, b.g / a), (byte)Mathf.Min(255, b.b / a), (byte)(a * 255f));
                if (a > 0.5f)
                {
                    solid++;
                    sum += (px[i].r + px[i].g + px[i].b) / (3f * 255f);
                }
            }
            coverage = (float)solid / px.Length;
            brightness = solid > 0 ? sum / solid : 0f;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.SetPixels32(px);
            tex.Apply(false);
            tex.wrapMode = TextureWrapMode.Clamp;
            return tex;
        }
    }
}

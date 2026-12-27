using System.Collections.Generic;
using BowserMod.Assets;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace BowserMod.Leon
{
    /// <summary>
    /// A maleta em 3D como na tela do RE4 (Sscrn/ss_pzzl.cpp + ss_main.cpp), longe de tudo, numa camada que só
    /// a câmera dela vê, desenhada numa textura que a CaseUI mostra:
    /// - câmera em perspectiva, fovy 20°, 4:3, a 5000 (5 m) olhando a maleta (sscrnCameraInit);
    /// - o modelo da maleta S (ss_pzzl.dat 0x1A6 / TPL 0x1A5), girado case_rot = -0,57 rad em X, tampa aberta;
    /// - a grade: células de pzlGrid::size = 100 (0,1 m) no plano z = 0 do modelo, de x = -w/2 · 100, y = 0
    ///   descendo (drawGridLine; no Unity o X do glTF é invertido, então a célula 0 fica em x = +0,5);
    /// - os itens como modelos 3D deitados no fundo da maleta (z = -0,034), a maior medida ao longo da peça.
    /// </summary>
    internal sealed class CaseScene
    {
        private const float Cell = 0.1f;
        private const float FloorZ = -0.034f;
        private const float CaseRot = -0.57f;
        private static readonly Vector3 Origin = new Vector3(100f, -4000f, 0f);
        private static readonly Color GridColor = new Color(0.42f, 0.42f, 0.42f, 1f);
        private static float lumen = 2500f;
        private static bool lumenTuned;

        private readonly int width, height;
        private GameObject root;
        private Transform caseT;
        private Camera cam;
        private HDAdditionalLightData key, fill;
        private readonly Dictionary<CaseBoard.Piece, GameObject> models = new Dictionary<CaseBoard.Piece, GameObject>();
        private GameObject handModel;
        private CaseBoard.Piece handPiece;
        private bool handRotated;
        private GameObject footprint;
        private Material fitMat, noFitMat;

        public RenderTexture Target { get; private set; }

        private CaseScene(int w, int h)
        {
            width = w;
            height = h;
        }

        public static CaseScene Create(int boardW, int boardH)
        {
            var s = new CaseScene(boardW, boardH);
            s.Build();
            return s;
        }

        private void Build()
        {
            int layer = ItemIcons.Layer;
            root = new GameObject("BowserMod.CaseScene");
            root.transform.position = Origin;
            caseT = new GameObject("Case").transform;
            caseT.SetParent(root.transform, false);
            caseT.localRotation = Quaternion.AngleAxis(CaseRot * Mathf.Rad2Deg, Vector3.right);
            foreach (var glb in new[] { ModAssets.Re4CaseBody, ModAssets.Re4CaseLid })
            {
                if (glb == null)
                {
                    continue;
                }
                var go = glb.Spawn(Vector3.zero, Quaternion.identity, 1f, caseT);
                go.transform.localPosition = Vector3.zero;
                go.transform.localRotation = Quaternion.identity;
                SetLayer(go, layer);
            }
            BuildGrid(layer);

            fitMat = MaterialFactory.CreateUnlitTransparent("BowserMod.CaseFit", null, new Color(0.3f, 1f, 0.4f, 0.35f), additive: false);
            noFitMat = MaterialFactory.CreateUnlitTransparent("BowserMod.CaseNoFit", null, new Color(1f, 0.25f, 0.2f, 0.4f), additive: false);
            footprint = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Object.Destroy(footprint.GetComponent<Collider>());
            footprint.name = "Footprint";
            footprint.layer = layer;
            footprint.transform.SetParent(caseT, false);
            footprint.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
            footprint.SetActive(false);

            // a câmera do RE4: 5 m na frente, olhando para trás (-Z), mirando o meio da grade
            var gridCenter = caseT.TransformPoint(new Vector3(0f, -height * Cell / 2f, 0f));
            var camGo = new GameObject("BowserMod.CaseCamera");
            camGo.transform.SetParent(root.transform, false);
            camGo.transform.position = new Vector3(gridCenter.x, gridCenter.y, Origin.z + 5f);
            camGo.transform.rotation = Quaternion.LookRotation(Vector3.back, Vector3.up);
            cam = camGo.AddComponent<Camera>();
            cam.enabled = false;
            cam.fieldOfView = 20f;
            cam.aspect = 4f / 3f;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 20f;
            cam.cullingMask = 1 << layer;
            var hd = camGo.AddComponent<HDAdditionalCameraData>();
            hd.volumeLayerMask = 0;
            hd.probeLayerMask = 0;
            hd.clearColorMode = HDAdditionalCameraData.ClearColorMode.Color;
            hd.backgroundColorHDR = new Color(0.02f, 0.02f, 0.025f, 1f);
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
            Target = new RenderTexture(1280, 960, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            cam.targetTexture = Target;

            key = Light(root.transform, new Vector3(gridCenter.x + 0.8f, gridCenter.y + 1.2f, Origin.z + 2.5f));
            fill = Light(root.transform, new Vector3(gridCenter.x - 1.2f, gridCenter.y + 0.2f, Origin.z + 2.5f));
            SetLumen(lumen);
            if (!lumenTuned)
            {
                TuneLight();
            }
        }

        private static HDAdditionalLightData Light(Transform parent, Vector3 at)
        {
            var go = new GameObject("BowserMod.CaseLight");
            go.transform.SetParent(parent, true);
            go.transform.position = at;
            var hd = go.AddHDLight(HDLightTypeAndShape.Point);
            hd.SetRange(12f);
            hd.affectsVolumetric = false;
            go.GetComponent<Light>().shadows = LightShadows.None;
            return hd;
        }

        private void SetLumen(float l)
        {
            key.SetIntensity(l, LightUnit.Lumen);
            fill.SetIntensity(l * 0.35f, LightUnit.Lumen);
        }

        /// <summary>Uma vez por sessão: acerta a luz até a maleta (o meio da imagem) ficar com brilho de couro escuro.</summary>
        private void TuneLight()
        {
            lumenTuned = true;
            var tex = new Texture2D(Target.width, Target.height, TextureFormat.RGBA32, false);
            try
            {
                for (int attempt = 0; attempt < 4; attempt++)
                {
                    SetLumen(lumen);
                    cam.Render();
                    var prev = RenderTexture.active;
                    RenderTexture.active = Target;
                    tex.ReadPixels(new Rect(0, 0, Target.width, Target.height), 0, 0);
                    tex.Apply(false);
                    RenderTexture.active = prev;
                    float sum = 0f;
                    int n = 0;
                    var px = tex.GetPixels32();
                    for (int y = Target.height / 4; y < Target.height * 3 / 4; y += 4)
                    {
                        for (int x = Target.width / 4; x < Target.width * 3 / 4; x += 4)
                        {
                            var c = px[y * Target.width + x];
                            sum += (c.r + c.g + c.b) / (3f * 255f);
                            n++;
                        }
                    }
                    float mean = n > 0 ? sum / n : 0f;
                    if (mean > 0.18f && mean < 0.4f)
                    {
                        break;
                    }
                    float linear = Mathf.Pow(Mathf.Max(mean, 0.01f), 2.2f);
                    lumen *= Mathf.Clamp(0.06f / linear, 0.05f, 40f);
                }
                Plugin.Log.LogInfo($"Leon's case: case light set to {lumen:F0} lm.");
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogWarning("Leon's case: light tuning failed: " + e.Message);
            }
            finally
            {
                Object.Destroy(tex);
            }
        }

        private void BuildGrid(int layer)
        {
            var mat = MaterialFactory.CreateUnlitTransparent("BowserMod.CaseGrid", null, GridColor, additive: false);
            void Line(Vector3 a, Vector3 b)
            {
                var go = new GameObject("GridLine");
                go.layer = layer;
                go.transform.SetParent(caseT, false);
                var l = go.AddComponent<LineRenderer>();
                l.useWorldSpace = false;
                l.positionCount = 2;
                l.SetPosition(0, a);
                l.SetPosition(1, b);
                l.widthMultiplier = 0.004f;
                l.sharedMaterial = mat;
                l.shadowCastingMode = ShadowCastingMode.Off;
                l.alignment = LineAlignment.TransformZ;
            }
            for (int i = 0; i <= width; i++)
            {
                Line(Corner(i, 0), Corner(i, height));
            }
            for (int j = 0; j <= height; j++)
            {
                Line(Corner(0, j), Corner(width, j));
            }
        }

        /// <summary>Canto (x, y) da grade no espaço da maleta (no Unity a célula 0 fica em x = +0,5).</summary>
        private Vector3 Corner(float x, float y) => new Vector3(width * Cell / 2f - x * Cell, -y * Cell, 0f);

        public void SetActive(bool on)
        {
            if (cam != null)
            {
                cam.enabled = on;
            }
        }

        /// <summary>Ponto da tela (0-1 na imagem) → célula da grade (fracionária); false fora do plano.</summary>
        public bool ViewportToCell(Vector2 viewport, out float cx, out float cy)
        {
            cx = cy = -1f;
            var ray = cam.ViewportPointToRay(new Vector3(viewport.x, viewport.y, 0f));
            var plane = new Plane(caseT.forward, caseT.position);
            if (!plane.Raycast(ray, out float d))
            {
                return false;
            }
            var local = caseT.InverseTransformPoint(ray.GetPoint(d));
            cx = (width * Cell / 2f - local.x) / Cell;
            cy = -local.y / Cell;
            return true;
        }

        /// <summary>Os modelos dos itens guardados acompanham a grade.</summary>
        public void Sync(List<CaseBoard.Piece> pieces)
        {
            var gone = new List<CaseBoard.Piece>();
            foreach (var kv in models)
            {
                if (!pieces.Contains(kv.Key) || kv.Key.Item == null)
                {
                    gone.Add(kv.Key);
                }
            }
            foreach (var p in gone)
            {
                Object.Destroy(models[p]);
                models.Remove(p);
            }
            foreach (var p in pieces)
            {
                if (p.Item == null)
                {
                    continue;
                }
                if (!models.TryGetValue(p, out var go))
                {
                    go = Place(p);
                    if (go == null)
                    {
                        continue;
                    }
                    models[p] = go;
                }
                Pose(go, p, p.X, p.Y, 0f);
            }
        }

        /// <summary>A peça na mão do cursor: flutua sobre as células, com a marca verde/vermelha embaixo.</summary>
        public void SetHand(CaseBoard.Piece piece, int x, int y, bool fits)
        {
            if (piece != handPiece || piece != null && piece.Rotated != handRotated && handModel == null)
            {
                if (handModel != null)
                {
                    Object.Destroy(handModel);
                }
                handModel = piece != null ? Place(piece) : null;
                handPiece = piece;
            }
            footprint.SetActive(piece != null);
            if (piece == null)
            {
                return;
            }
            handRotated = piece.Rotated;
            if (handModel != null)
            {
                Pose(handModel, piece, x, y, 0.07f);
            }
            var a = Corner(x, y);
            var b = Corner(x + piece.SizeX, y + piece.SizeY);
            footprint.transform.localPosition = (a + b) / 2f + Vector3.forward * 0.002f;
            footprint.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            footprint.transform.localScale = new Vector3(Mathf.Abs(b.x - a.x), Mathf.Abs(b.y - a.y), 1f);
            footprint.GetComponent<MeshRenderer>().sharedMaterial = fits ? fitMat : noFitMat;
        }

        /// <summary>Cópia do item com um pivô no meio da caixa dele (o Pose orienta e encaixa).</summary>
        private GameObject Place(CaseBoard.Piece p)
        {
            try
            {
                var pivot = new GameObject("Piece");
                pivot.layer = ItemIcons.Layer;
                pivot.transform.SetParent(caseT, false);
                var info = ItemIcons.Get(p.Item);
                if (info.Flat && info.Texture is Texture2D flatTex)
                {
                    // ícone próprio (sprite): a figura deitada no fundo da maleta
                    var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
                    Object.Destroy(quad.GetComponent<Collider>());
                    quad.layer = ItemIcons.Layer;
                    quad.transform.SetParent(pivot.transform, false);
                    var mat = MaterialFactory.CreateUnlitCutout("BowserMod.CaseFlat", flatTex);
                    mat.SetVector("_UnlitColorMap_ST", new Vector4(info.Uv.width, info.Uv.height, info.Uv.x, info.Uv.y));
                    var mr = quad.GetComponent<MeshRenderer>();
                    mr.sharedMaterial = mat;
                    mr.shadowCastingMode = ShadowCastingMode.Off;
                    var flat = pivot.AddComponent<PieceShape>();
                    flat.Copy = quad.transform;
                    flat.Flat = true;
                    return pivot;
                }
                var copy = ItemIcons.BuildCopy(p.Item, pivot.transform, out var center, out var size, out int longA, out int midA, out int shortA);
                var holder = pivot.AddComponent<PieceShape>();
                holder.Copy = copy.transform;
                holder.Center = center;
                holder.Size = size;
                holder.Long = longA;
                holder.Mid = midA;
                holder.Short = shortA;
                holder.BaseScale = copy.transform.localScale;
                return pivot;
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogWarning($"Leon's case: 3D model of {p.Item.itemProperties.itemName} failed: {e.Message}");
                return null;
            }
        }

        /// <summary>
        /// Deita o item na peça: a maior medida ao longo da largura da peça (ou da altura, girada), a do meio
        /// na outra direção, a menor para cima (para a câmera); encaixa no retângulo com uma folga.
        /// </summary>
        private void Pose(GameObject pivot, CaseBoard.Piece p, int x, int y, float lift)
        {
            var shape = pivot.GetComponent<PieceShape>();
            if (shape.Flat)
            {
                var c0 = Corner(x, y);
                var c1 = Corner(x + p.SizeX, y + p.SizeY);
                pivot.transform.localPosition = new Vector3((c0.x + c1.x) / 2f, (c0.y + c1.y) / 2f, FloorZ + 0.003f + lift);
                pivot.transform.localRotation = Quaternion.identity;
                // o quad olha para -Z: vira para a câmera; girada, a figura gira junto
                shape.Copy.localRotation = Quaternion.AngleAxis(p.Rotated ? 90f : 0f, Vector3.forward) * Quaternion.Euler(0f, 180f, 0f);
                shape.Copy.localScale = new Vector3(p.W * Cell * 0.9f, p.H * Cell * 0.9f, 1f);
                shape.Copy.localPosition = Vector3.zero;
                return;
            }
            Vector3 Axis(int a) => a == 0 ? Vector3.right : a == 1 ? Vector3.up : Vector3.forward;
            var rot = Quaternion.Inverse(Quaternion.LookRotation(Axis(shape.Short), Axis(shape.Mid)));
            float lenX = p.Rotated ? shape.Size[shape.Mid] : shape.Size[shape.Long];
            float lenY = p.Rotated ? shape.Size[shape.Long] : shape.Size[shape.Mid];
            if (p.Rotated)
            {
                rot = Quaternion.AngleAxis(90f, Vector3.forward) * rot;
            }
            float s = Mathf.Min(p.SizeX * Cell * 0.9f / Mathf.Max(lenX, 0.001f), p.SizeY * Cell * 0.9f / Mathf.Max(lenY, 0.001f));
            var a = Corner(x, y);
            var b = Corner(x + p.SizeX, y + p.SizeY);
            float thick = shape.Size[shape.Short] * s;
            pivot.transform.localPosition = new Vector3((a.x + b.x) / 2f, (a.y + b.y) / 2f, FloorZ + thick / 2f + 0.002f + lift);
            pivot.transform.localRotation = Quaternion.identity;
            shape.Copy.localScale = shape.BaseScale * s;
            shape.Copy.localRotation = rot;
            shape.Copy.localPosition = -(rot * (shape.Center * s));
        }

        public void Destroy()
        {
            if (root != null)
            {
                Object.Destroy(root);
            }
            if (Target != null)
            {
                Target.Release();
                Object.Destroy(Target);
            }
            models.Clear();
        }

        private static void SetLayer(GameObject go, int layer)
        {
            foreach (var t in go.GetComponentsInChildren<Transform>(true))
            {
                t.gameObject.layer = layer;
            }
        }

        /// <summary>O que o Pose precisa saber da cópia de um item.</summary>
        private sealed class PieceShape : MonoBehaviour
        {
            public Transform Copy;
            public Vector3 Center, Size, BaseScale;
            public int Long, Mid, Short;
            public bool Flat;
        }
    }
}

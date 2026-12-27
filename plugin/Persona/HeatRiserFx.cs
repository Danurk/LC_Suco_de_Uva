using System.IO;
using BowserMod.Assets;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace BowserMod.Persona
{
    /// <summary>
    /// Heat Riser do Persona 3 Reload. O efeito original (NS_FX_S0188_00) é um sistema Niagara, que não roda aqui:
    /// esta é uma versão montada à mão com o que ele usa, três auras subindo em volta do alvo (uma para cada atributo)
    /// com a textura T_FX_Aura_00_Alp do próprio jogo. Depois fica um brilho fraco enquanto o efeito durar.
    /// </summary>
    internal class HeatRiserFx : MonoBehaviour
    {
        private const float AuraSeconds = 1.6f;
        private const float AuraHeight = 4.2f;
        private const int Sides = 24;

        private static readonly Color[] Colors =
        {
            new Color(1f, 0.1f, 0.08f),     // ataque
            new Color(0.12f, 0.3f, 1f),     // defesa
            new Color(0.15f, 1f, 0.3f),     // agilidade
        };

        private static Mesh ring;
        private static Texture2D texture;

        private readonly Transform[] rings = new Transform[Colors.Length];
        private readonly Material[] materials = new Material[Colors.Length];
        private HDAdditionalLightData glow;
        private float age;

        public static void Attach(Transform parent)
        {
            var go = new GameObject("BowserMod.HeatRiser");
            go.transform.SetParent(parent, false);
            go.AddComponent<HeatRiserFx>();
        }

        private void Start()
        {
            var tex = Texture();
            for (int i = 0; i < rings.Length; i++)
            {
                var part = new GameObject("Aura" + i);
                part.transform.SetParent(transform, false);
                part.AddComponent<MeshFilter>().sharedMesh = Ring();
                var r = part.AddComponent<MeshRenderer>();
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                materials[i] = MaterialFactory.CreateUnlitTransparent("HeatRiser" + i, tex, Color.black, additive: true);
                r.sharedMaterial = materials[i];
                rings[i] = part.transform;
            }
            var lightObject = new GameObject("Glow");
            lightObject.transform.SetParent(transform, false);
            lightObject.transform.localPosition = Vector3.up * 1.6f;
            glow = lightObject.AddHDLight(HDLightTypeAndShape.Point);
            glow.SetColor(new Color(1f, 0.35f, 0.2f));
            glow.SetRange(9f);
            glow.affectsVolumetric = false;
        }

        private void Update()
        {
            age += Time.deltaTime;
            float t = age / AuraSeconds;
            if (t < 1f)
            {
                float fade = Mathf.Clamp01(t * 6f) * Mathf.Clamp01((1f - t) * 3f);
                for (int i = 0; i < rings.Length; i++)
                {
                    // cada aura sobe um pouco depois da anterior, girando para um lado
                    float rise = Mathf.Clamp01(t * 1.6f - i * 0.12f);
                    float width = 1.1f + i * 0.22f;
                    rings[i].localScale = new Vector3(width, AuraHeight * Mathf.Sqrt(rise), width);
                    rings[i].localRotation = Quaternion.Euler(0f, (i % 2 == 0 ? 1f : -1f) * age * 220f, 0f);
                    materials[i].SetColor("_UnlitColor", Colors[i] * (fade * 2.2f));
                }
            }
            else if (rings[0] != null)
            {
                for (int i = 0; i < rings.Length; i++)
                {
                    Destroy(rings[i].gameObject);
                    Destroy(materials[i]);
                    rings[i] = null;
                }
            }
            float pulse = 0.85f + 0.15f * Mathf.Sin(age * 3f);
            float lumen = Mathf.Lerp(900f * pulse, 7000f, Mathf.Clamp01(1f - t));
            glow.SetIntensity(lumen, LightUnit.Lumen);
        }

        private void OnDestroy()
        {
            foreach (var m in materials)
            {
                if (m != null)
                {
                    Destroy(m);
                }
            }
        }

        /// <summary>Cilindro aberto de altura e raio 1, com a base na origem.</summary>
        private static Mesh Ring()
        {
            if (ring != null)
            {
                return ring;
            }
            var vertices = new Vector3[(Sides + 1) * 2];
            var uvs = new Vector2[vertices.Length];
            var triangles = new int[Sides * 6];
            for (int i = 0; i <= Sides; i++)
            {
                float a = i / (float)Sides * Mathf.PI * 2f;
                var p = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
                float u = i / (float)Sides * 2f;
                vertices[i * 2] = p;
                vertices[i * 2 + 1] = p + Vector3.up;
                uvs[i * 2] = new Vector2(u, 0f);
                uvs[i * 2 + 1] = new Vector2(u, 1f);
                if (i < Sides)
                {
                    int n = i * 6, v = i * 2;
                    triangles[n] = v;
                    triangles[n + 1] = v + 1;
                    triangles[n + 2] = v + 2;
                    triangles[n + 3] = v + 2;
                    triangles[n + 4] = v + 1;
                    triangles[n + 5] = v + 3;
                }
            }
            ring = new Mesh { name = "BowserMod.HeatRiserRing", vertices = vertices, uv = uvs, triangles = triangles };
            ring.RecalculateNormals();
            ring.RecalculateBounds();
            return ring;
        }

        /// <summary>A textura do jogo, some nas pontas de cima e de baixo (no original isso vem do material).</summary>
        private static Texture2D Texture()
        {
            if (texture != null)
            {
                return texture;
            }
            var source = MaterialFactory.LoadPng(Path.Combine(ModAssets.Folder, "textures", "reaper_aura.png"));
            int w = source.width, h = source.height;
            var px = source.GetPixels32();
            for (int y = 0; y < h; y++)
            {
                float k = Mathf.Sin((y + 0.5f) / h * Mathf.PI);
                for (int x = 0; x < w; x++)
                {
                    byte v = (byte)(px[y * w + x].r * k);
                    px[y * w + x] = new Color32(v, v, v, 255);
                }
            }
            texture = new Texture2D(w, h, TextureFormat.RGBA32, true) { name = "BowserMod.HeatRiserAura", wrapMode = TextureWrapMode.Repeat, wrapModeV = TextureWrapMode.Clamp };
            texture.SetPixels32(px);
            texture.Apply(true, true);
            Destroy(source);
            return texture;
        }
    }
}

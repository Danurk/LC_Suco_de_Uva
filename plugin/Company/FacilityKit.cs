using System;
using System.Collections.Generic;
using System.Linq;
using BowserMod.Assets;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.SceneManagement;

namespace BowserMod.Company
{
    /// <summary>
    /// Ferramentas para montar a instalação escondida peça por peça, no espaço de um "quadro" (x = direita, y = para
    /// cima a partir do chão, z = para a frente). As malhas são juntadas por material (poucos objetos no fim), com UV
    /// projetado na posição (as texturas continuam de uma caixa para a outra) e na mesma densidade que os objetos do
    /// jogo usam para aquele material. Os materiais vêm da própria cena da Company (grade da passarela, concreto,
    /// porta de aço, corrimão amarelo, canos...); se algum faltar, uma cor parecida.
    /// </summary>
    internal class FacilityKit
    {
        [Flags]
        public enum Faces
        {
            None = 0,
            PX = 1,
            NX = 2,
            PY = 4,
            NY = 8,
            PZ = 16,
            NZ = 32,
            All = 63,
        }

        /// <summary>UV por metro de cada material do jogo (medido nos objetos da cena que o usam).</summary>
        private static readonly Dictionary<string, Vector2> Density = new Dictionary<string, Vector2>
        {
            ["CatwalkGrate"] = new Vector2(0.025f, 0.028f),
            ["Cement1"] = new Vector2(0.014f, 0.014f),
            ["Cement2"] = new Vector2(0.071f, 0.071f),
            ["DarkSteel"] = new Vector2(0.03f, 0.03f),
            ["DoorMetal"] = new Vector2(0.28f, 0.28f),
            ["SteelBar"] = new Vector2(0.25f, 0.25f),
            ["ChainLink"] = new Vector2(0.05f, 0.05f),
            ["CorrugatedPlate"] = new Vector2(0.049f, 0.049f),
            ["WhitePipe"] = new Vector2(0.112f, 0.071f),
            ["DirtySmoothSteel"] = new Vector2(0.061f, 0.061f),
            ["BrickWallA"] = new Vector2(0.008f, 0.008f),
            ["DoorFrame"] = new Vector2(0.005f, 0.005f),
            ["CatwalkRail"] = new Vector2(0.016f, 0.016f),
            ["CoalMat"] = new Vector2(0.35f, 0.35f),
            ["RockTexture2"] = new Vector2(0.2f, 0.2f),
            ["RustedMetalSheet"] = new Vector2(0.25f, 0.25f),
            ["ShippingContainerBlue"] = new Vector2(0.12f, 0.12f),
        };

        public readonly Transform Root;
        private readonly Transform colliders;
        private readonly Shared shared;
        private readonly Dictionary<Material, MeshBuilder> builders = new Dictionary<Material, MeshBuilder>();

        /// <summary>Materiais e camadas compartilhados entre o quadro principal e as partes que se mexem.</summary>
        private class Shared
        {
            public Dictionary<string, Material> Scene;
            public readonly Dictionary<string, Material> Made = new Dictionary<string, Material>();
            public readonly Dictionary<Material, Vector2> Uv = new Dictionary<Material, Vector2>();
            public readonly Dictionary<Material, ShadowCastingMode> Shadows = new Dictionary<Material, ShadowCastingMode>();
            public int Layer;
            public string Tag;
            public string GrateTag;
        }

        public FacilityKit(Transform root, Scene scene, int layer, string tag)
        {
            Root = root;
            shared = new Shared { Layer = layer, Tag = tag };
            shared.Scene = new Dictionary<string, Material>();
            foreach (var go in scene.GetRootGameObjects())
            {
                foreach (var r in go.GetComponentsInChildren<Renderer>(true))
                {
                    foreach (var m in r.sharedMaterials)
                    {
                        if (m != null && !shared.Scene.ContainsKey(m.name))
                        {
                            shared.Scene[m.name] = m;
                        }
                    }
                    // o chão de grade do jogo tem a tag do som de passos de metal
                    if (shared.GrateTag == null && r.GetComponent<Collider>() != null && !r.CompareTag("Untagged")
                        && r.sharedMaterials.Any(m => m != null && m.name == "CatwalkGrate"))
                    {
                        shared.GrateTag = r.tag;
                    }
                }
            }
            colliders = new GameObject("Colliders").transform;
            colliders.SetParent(root, false);
        }

        private FacilityKit(Transform root, Shared s)
        {
            Root = root;
            shared = s;
            colliders = root;
        }

        /// <summary>Uma parte que se mexe (folha do portão): mesmo material, malhas e colisores próprios.</summary>
        public FacilityKit Part(string name, Vector3 localPosition)
        {
            var t = new GameObject(name).transform;
            t.SetParent(Root, false);
            t.localPosition = localPosition;
            return new FacilityKit(t, shared);
        }

        public string GrateTag => shared.GrateTag ?? shared.Tag;

        /// <summary>Camada e tag dos colisores do kit (para objetos montados fora do kit, como os modelos .glb).</summary>
        public int Layer => shared.Layer;
        public string Tag => shared.Tag;

        // ------------------------------------------------------------------ materiais

        /// <summary>Material da cena pelo nome (escurecido/clareado por <paramref name="tint"/>), ou uma cor parecida.</summary>
        public Material Mat(string vanilla, Color fallback, float tint = 1f)
        {
            string key = vanilla + "|" + tint.ToString("0.###");
            if (shared.Made.TryGetValue(key, out var made))
            {
                return made;
            }
            Material m;
            // fora da cena da Company, os materiais das instalações do jogo (prefabs carregados) também servem
            if (!shared.Scene.ContainsKey(vanilla))
            {
                var any = Resources.FindObjectsOfTypeAll<Material>().FirstOrDefault(x => x != null && x.name == vanilla && x.shader != null);
                if (any != null)
                {
                    shared.Scene[vanilla] = any;
                }
            }
            if (shared.Scene.TryGetValue(vanilla, out var found))
            {
                m = found;
                if (Mathf.Abs(tint - 1f) > 0.001f)
                {
                    m = new Material(found) { name = "BowserMod." + vanilla + "x" + tint.ToString("0.##") };
                    if (m.HasProperty("_BaseColor"))
                    {
                        var c = m.GetColor("_BaseColor");
                        m.SetColor("_BaseColor", new Color(c.r * tint, c.g * tint, c.b * tint, c.a));
                    }
                }
            }
            else
            {
                m = MaterialFactory.CreateLit("BowserMod." + vanilla, null, fallback * tint, "OPAQUE", 0.5f, false);
                Plugin.Log.LogInfo($"Company facility: material '{vanilla}' not in the scene, using a plain color.");
            }
            shared.Made[key] = m;
            if (!shared.Uv.ContainsKey(m))
            {
                shared.Uv[m] = Density.TryGetValue(vanilla, out var d) ? d : new Vector2(0.1f, 0.1f);
            }
            return m;
        }

        public Material Plain(string name, Color color)
        {
            if (shared.Made.TryGetValue("plain|" + name, out var m))
            {
                return m;
            }
            m = MaterialFactory.CreateLit("BowserMod." + name, null, color, "OPAQUE", 0.5f, false);
            shared.Made["plain|" + name] = m;
            shared.Uv[m] = new Vector2(0.1f, 0.1f);
            return m;
        }

        /// <summary>Material que brilha sozinho (tubo de luz, vidro da lâmpada vermelha, tela).</summary>
        public Material Glow(string name, Color color)
        {
            if (shared.Made.TryGetValue("glow|" + name, out var m))
            {
                return m;
            }
            m = MaterialFactory.CreateUnlitCutout("BowserMod." + name, null);
            m.SetColor("_UnlitColor", color);
            shared.Made["glow|" + name] = m;
            shared.Uv[m] = new Vector2(1f, 1f);
            shared.Shadows[m] = ShadowCastingMode.Off;
            return m;
        }

        private static Dictionary<string, Texture2D> gameTextures;

        /// <summary>Textura do jogo pelo nome (dos materiais/prefabs carregados), ou null.</summary>
        public static Texture2D GameTexture(string name)
        {
            if (gameTextures == null)
            {
                gameTextures = new Dictionary<string, Texture2D>();
                foreach (var t in Resources.FindObjectsOfTypeAll<Texture2D>())
                {
                    if (t != null && !string.IsNullOrEmpty(t.name) && !gameTextures.ContainsKey(t.name))
                    {
                        gameTextures[t.name] = t;
                    }
                }
            }
            return gameTextures.TryGetValue(name, out var tex) ? tex : null;
        }

        /// <summary>
        /// Material com uma textura do jogo (aço galvanizado gasto, ferrugem, aço batido...) tingida por
        /// <paramref name="tint"/>: para as peças grandes que usavam materiais do jogo sem textura (DarkSteel, RustySteel...).
        /// Se a textura não existir, cai no material do jogo <paramref name="fallbackVanilla"/>.
        /// </summary>
        public Material TexMat(string name, string texture, Color tint, Vector2 uvPerMeter, string fallbackVanilla)
        {
            if (shared.Made.TryGetValue("texmat|" + name, out var m))
            {
                return m;
            }
            var tex = GameTexture(texture);
            if (tex == null)
            {
                Plugin.Log.LogInfo($"Company facility: texture '{texture}' not found, '{name}' uses '{fallbackVanilla}'.");
                m = Mat(fallbackVanilla, tint);
            }
            else
            {
                m = MaterialFactory.CreateLit("BowserMod." + name, tex, tint, "OPAQUE", 0.5f, false);
                shared.Uv[m] = uvPerMeter;
            }
            shared.Made["texmat|" + name] = m;
            return m;
        }

        /// <summary>Material que brilha sozinho com uma imagem (tela de console): use com Quad (a imagem inteira).</summary>
        public Material GlowTex(string name, Texture2D tex, float intensity = 1f, Vector2? uvPerMeter = null)
        {
            if (shared.Made.TryGetValue("glowtex|" + name, out var m))
            {
                return m;
            }
            m = MaterialFactory.CreateUnlitCutout("BowserMod." + name, tex);
            m.SetColor("_UnlitColor", Color.white * intensity);
            shared.Made["glowtex|" + name] = m;
            shared.Uv[m] = uvPerMeter ?? new Vector2(1f, 1f);
            shared.Shadows[m] = ShadowCastingMode.Off;
            return m;
        }

        public Material Textured(string name, Texture2D tex, bool cutout, Vector2 uvPerMeter)
        {
            if (shared.Made.TryGetValue("tex|" + name, out var m))
            {
                return m;
            }
            m = MaterialFactory.CreateLit("BowserMod." + name, tex, Color.white, cutout ? "MASK" : "OPAQUE", 0.5f, false);
            shared.Made["tex|" + name] = m;
            shared.Uv[m] = uvPerMeter;
            if (cutout)
            {
                shared.Shadows[m] = ShadowCastingMode.Off;
            }
            return m;
        }

        // ------------------------------------------------------------------ geometria

        private MeshBuilder B(Material m)
        {
            if (!builders.TryGetValue(m, out var b))
            {
                b = new MeshBuilder();
                builders[m] = b;
            }
            return b;
        }

        private Vector2 K(Material m) => shared.Uv.TryGetValue(m, out var k) ? k : new Vector2(0.1f, 0.1f);

        private static Vector2 Planar(Vector3 p, Vector3 n, Vector2 k)
        {
            float ax = Mathf.Abs(n.x), ay = Mathf.Abs(n.y), az = Mathf.Abs(n.z);
            if (ax >= ay && ax >= az)
            {
                return new Vector2(p.z * k.x, p.y * k.y);
            }
            if (ay >= az)
            {
                return new Vector2(p.x * k.x, p.z * k.y);
            }
            return new Vector2(p.x * k.x, p.y * k.y);
        }

        private void Face(Material m, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n)
        {
            var mb = B(m);
            var k = K(m);
            int i0 = mb.Add(a, n, Planar(a, n, k)), i1 = mb.Add(b, n, Planar(b, n, k)), i2 = mb.Add(c, n, Planar(c, n, k)), i3 = mb.Add(d, n, Planar(d, n, k));
            mb.Tri(i0, i1, i2, n);
            mb.Tri(i0, i2, i3, n);
        }

        /// <summary>Caixa alinhada ao quadro (só visual), faces para fora (ou para dentro: uma sala).</summary>
        public void Box(Material m, Vector3 min, Vector3 max, Faces faces = Faces.All, bool inward = false)
        {
            Order(ref min, ref max);
            float s = inward ? -1f : 1f;
            Vector3 P(float x, float y, float z) => new Vector3(x, y, z);
            if ((faces & Faces.PX) != 0)
            {
                Face(m, P(max.x, min.y, min.z), P(max.x, min.y, max.z), P(max.x, max.y, max.z), P(max.x, max.y, min.z), Vector3.right * s);
            }
            if ((faces & Faces.NX) != 0)
            {
                Face(m, P(min.x, min.y, min.z), P(min.x, min.y, max.z), P(min.x, max.y, max.z), P(min.x, max.y, min.z), Vector3.left * s);
            }
            if ((faces & Faces.PY) != 0)
            {
                Face(m, P(min.x, max.y, min.z), P(max.x, max.y, min.z), P(max.x, max.y, max.z), P(min.x, max.y, max.z), Vector3.up * s);
            }
            if ((faces & Faces.NY) != 0)
            {
                Face(m, P(min.x, min.y, min.z), P(max.x, min.y, min.z), P(max.x, min.y, max.z), P(min.x, min.y, max.z), Vector3.down * s);
            }
            if ((faces & Faces.PZ) != 0)
            {
                Face(m, P(min.x, min.y, max.z), P(max.x, min.y, max.z), P(max.x, max.y, max.z), P(min.x, max.y, max.z), Vector3.forward * s);
            }
            if ((faces & Faces.NZ) != 0)
            {
                Face(m, P(min.x, min.y, min.z), P(max.x, min.y, min.z), P(max.x, max.y, min.z), P(min.x, max.y, min.z), Vector3.back * s);
            }
        }

        /// <summary>Caixa com colisão.</summary>
        public void Solid(Material m, Vector3 min, Vector3 max, Faces faces = Faces.All, string tag = null)
        {
            Box(m, min, max, faces);
            Collider(min, max, tag);
        }

        public BoxCollider Collider(Vector3 min, Vector3 max, string tag = null)
        {
            Order(ref min, ref max);
            var go = new GameObject("Col");
            go.transform.SetParent(colliders, false);
            go.transform.localPosition = (min + max) / 2f;
            go.layer = shared.Layer;
            SetTag(go, tag ?? shared.Tag);
            var c = go.AddComponent<BoxCollider>();
            c.size = max - min;
            return c;
        }

        private static void SetTag(GameObject go, string tag)
        {
            if (string.IsNullOrEmpty(tag))
            {
                return;
            }
            try
            {
                go.tag = tag;
            }
            catch (UnityException)
            {
            }
        }

        private static void Order(ref Vector3 a, ref Vector3 b)
        {
            var lo = Vector3.Min(a, b);
            var hi = Vector3.Max(a, b);
            a = lo;
            b = hi;
        }

        /// <summary>Barra de <paramref name="from"/> até <paramref name="to"/> (seção quadrada).</summary>
        public void Beam(Material m, Vector3 from, Vector3 to, float thick)
        {
            var d = to - from;
            if (d.sqrMagnitude < 1e-6f)
            {
                return;
            }
            var rot = Quaternion.FromToRotation(Vector3.forward, d.normalized);
            B(m).Box((from + to) / 2f, rot, new Vector3(thick, thick, d.magnitude), K(m).x);
        }

        /// <summary>Caixa girada (tampo inclinado de um painel).</summary>
        public void RotBox(Material m, Vector3 center, Quaternion rot, Vector3 size) => B(m).Box(center, rot, size, K(m).x);

        /// <summary>Cilindro (cano) de <paramref name="a"/> até <paramref name="b"/>.</summary>
        public void Cylinder(Material m, Vector3 a, Vector3 b, float r, int sides = 12, bool caps = false)
        {
            var axis = b - a;
            float len = axis.magnitude;
            if (len < 1e-4f)
            {
                return;
            }
            axis /= len;
            var u = Vector3.Cross(axis, Mathf.Abs(axis.y) > 0.9f ? Vector3.right : Vector3.up).normalized;
            var v = Vector3.Cross(axis, u);
            var mb = B(m);
            var k = K(m);
            float circ = 2f * Mathf.PI * r;
            for (int i = 0; i < sides; i++)
            {
                float a0 = (float)i / sides * Mathf.PI * 2f, a1 = (float)(i + 1) / sides * Mathf.PI * 2f;
                var n0 = u * Mathf.Cos(a0) + v * Mathf.Sin(a0);
                var n1 = u * Mathf.Cos(a1) + v * Mathf.Sin(a1);
                float u0 = (float)i / sides * circ * k.x, u1 = (float)(i + 1) / sides * circ * k.x;
                int p0 = mb.Add(a + n0 * r, n0, new Vector2(u0, 0f));
                int p1 = mb.Add(a + n1 * r, n1, new Vector2(u1, 0f));
                int p2 = mb.Add(b + n1 * r, n1, new Vector2(u1, len * k.y));
                int p3 = mb.Add(b + n0 * r, n0, new Vector2(u0, len * k.y));
                var outward = n0 + n1;
                mb.Tri(p0, p1, p2, outward);
                mb.Tri(p0, p2, p3, outward);
                if (caps)
                {
                    int c0 = mb.Add(a, -axis, Vector2.zero), q0 = mb.Add(a + n0 * r, -axis, Vector2.zero), q1 = mb.Add(a + n1 * r, -axis, Vector2.zero);
                    mb.Tri(c0, q0, q1, -axis);
                    int c1 = mb.Add(b, axis, Vector2.zero), w0 = mb.Add(b + n0 * r, axis, Vector2.zero), w1 = mb.Add(b + n1 * r, axis, Vector2.zero);
                    mb.Tri(c1, w0, w1, axis);
                }
            }
        }

        /// <summary>Retângulo virado para <paramref name="normal"/> com a textura inteira (ou só o pedaço <paramref name="uv"/>).</summary>
        public void Quad(Material m, Vector3 center, Vector3 normal, float width, float height, Rect? uv = null)
        {
            // quem olha está do lado da normal, olhando para -normal: direita = up x frente (Unity é canhoto)
            var up = Mathf.Abs(normal.y) > 0.9f ? Vector3.forward : Vector3.up;
            var right = Vector3.Cross(up, -normal).normalized;
            up = Vector3.Cross(-normal, right).normalized;
            var r = uv ?? new Rect(0f, 0f, 1f, 1f);
            var mb = B(m);
            var hw = right * (width / 2f);
            var hh = up * (height / 2f);
            int a = mb.Add(center - hw - hh, normal, new Vector2(r.xMin, r.yMin));
            int b = mb.Add(center + hw - hh, normal, new Vector2(r.xMax, r.yMin));
            int c = mb.Add(center + hw + hh, normal, new Vector2(r.xMax, r.yMax));
            int d = mb.Add(center - hw + hh, normal, new Vector2(r.xMin, r.yMax));
            mb.Tri(a, b, c, normal);
            mb.Tri(a, c, d, normal);
        }

        /// <summary>Letreiro pintado (tinta gasta) de largura <paramref name="width"/>; devolve a altura.</summary>
        public float Label(string text, Vector3 center, Vector3 normal, float width, Color ink, int seed, Rect? uv = null, float wear = 0.18f)
        {
            var m = Textured("Label." + text + "." + seed, Stencil.Text(text, ink, seed, wear), true, Vector2.one);
            float h = width / Stencil.Aspect(text);
            Quad(m, center, normal, width, h, uv);
            return h;
        }

        /// <summary>Material de um letreiro já feito (para dividir o mesmo texto entre duas partes).</summary>
        public Material LabelMaterial(string text, Color ink, int seed) =>
            Textured("Label." + text + "." + seed, Stencil.Text(text, ink, seed), true, Vector2.one);

        /// <summary>Cria os objetos (um por material) com as malhas juntadas até aqui.</summary>
        public List<Renderer> Flush(string prefix)
        {
            var list = new List<Renderer>();
            foreach (var kv in builders)
            {
                if (kv.Value.T.Count == 0)
                {
                    continue;
                }
                var go = new GameObject(prefix + "." + kv.Key.name);
                go.transform.SetParent(Root, false);
                go.layer = shared.Layer;
                go.AddComponent<MeshFilter>().sharedMesh = kv.Value.Build("BowserMod." + prefix + "." + kv.Key.name);
                var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterial = kv.Key;
                r.allowOcclusionWhenDynamic = false;
                r.shadowCastingMode = shared.Shadows.TryGetValue(kv.Key, out var sh) ? sh : ShadowCastingMode.On;
                list.Add(r);
            }
            builders.Clear();
            return list;
        }

        // ------------------------------------------------------------------ luzes

        public HDAdditionalLightData Spot(Vector3 local, Vector3 direction, Color color, float candela, float range, float angle, bool volumetric)
        {
            var go = new GameObject("BowserMod.FacilitySpot");
            go.transform.SetParent(Root, false);
            go.transform.localPosition = local;
            go.transform.localRotation = Quaternion.LookRotation(direction, Mathf.Abs(direction.y) > 0.9f ? Vector3.forward : Vector3.up);
            var hd = go.AddHDLight(HDLightTypeAndShape.ConeSpot);
            hd.SetColor(color);
            hd.SetSpotAngle(angle);
            hd.SetIntensity(candela, LightUnit.Candela);
            hd.SetRange(range);
            hd.affectsVolumetric = volumetric;
            go.GetComponent<Light>().shadows = LightShadows.None;
            return hd;
        }

        public HDAdditionalLightData Point(Vector3 local, Color color, float candela, float range, bool volumetric)
        {
            var go = new GameObject("BowserMod.FacilityLight");
            go.transform.SetParent(Root, false);
            go.transform.localPosition = local;
            var hd = go.AddHDLight(HDLightTypeAndShape.Point);
            hd.SetColor(color);
            hd.SetIntensity(candela, LightUnit.Candela);
            hd.SetRange(range);
            hd.affectsVolumetric = volumetric;
            go.GetComponent<Light>().shadows = LightShadows.None;
            return hd;
        }
    }
}

using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace BowserMod.Assets
{
    /// <summary>
    /// Cria materiais com os shaders HDRP que o próprio jogo já carregou, para não depender
    /// de um AssetBundle compilado com a mesma versão do HDRP.
    /// </summary>
    internal static class MaterialFactory
    {
        private static Shader lit;
        private static Shader unlit;
        private static Material fallback;

        public static Material Fallback => fallback ?? (fallback = CreateLit("fallback", null, Color.magenta, "OPAQUE", 0.5f, false));

        private static Shader FindShader(string name)
        {
            var s = Shader.Find(name);
            if (s != null)
            {
                return s;
            }
            foreach (var candidate in Resources.FindObjectsOfTypeAll<Shader>())
            {
                if (candidate.name == name)
                {
                    return candidate;
                }
            }
            return null;
        }

        public static bool Ready()
        {
            if (lit == null)
            {
                lit = FindShader("HDRP/Lit");
            }
            if (unlit == null)
            {
                unlit = FindShader("HDRP/Unlit");
            }
            return lit != null && unlit != null;
        }

        public static Material CreateLit(string name, Texture2D texture, Color color, string alphaMode, float cutoff, bool doubleSided)
        {
            Ready();
            var m = new Material(lit) { name = name };
            m.SetColor("_BaseColor", color);
            if (texture != null)
            {
                m.SetTexture("_BaseColorMap", texture);
            }
            m.SetFloat("_Metallic", 0f);
            m.SetFloat("_Smoothness", 0.15f);
            if (alphaMode == "MASK")
            {
                HDMaterial.SetAlphaClipping(m, true);
                HDMaterial.SetAlphaCutoff(m, cutoff);
            }
            else if (alphaMode == "BLEND")
            {
                HDMaterial.SetSurfaceType(m, true);
            }
            if (doubleSided)
            {
                m.SetFloat("_DoubleSidedEnable", 1f);
            }
            HDMaterial.ValidateMaterial(m);
            return m;
        }

        /// <summary>Material sem iluminação, transparente, para chamas e efeitos.</summary>
        /// <summary>Sem iluminação, opaco, sem recorte (a imagem do portal, que vem de uma RenderTexture).</summary>
        public static Material CreateUnlitOpaque(string name, Texture texture)
        {
            Ready();
            var m = new Material(unlit) { name = name };
            m.SetColor("_UnlitColor", Color.white);
            if (texture != null)
            {
                m.SetTexture("_UnlitColorMap", texture);
            }
            HDMaterial.SetSurfaceType(m, false);
            HDMaterial.SetAlphaClipping(m, false);
            m.SetFloat("_DoubleSidedEnable", 1f);
            HDMaterial.ValidateMaterial(m);
            return m;
        }

        public static Material CreateUnlitTransparent(string name, Texture2D texture, Color color, bool additive)
        {
            Ready();
            var m = new Material(unlit) { name = name };
            m.SetColor("_UnlitColor", color);
            if (texture != null)
            {
                m.SetTexture("_UnlitColorMap", texture);
            }
            HDMaterial.SetSurfaceType(m, true);
            m.SetFloat("_BlendMode", additive ? 1f : 0f);
            m.SetFloat("_DoubleSidedEnable", 1f);
            HDMaterial.ValidateMaterial(m);
            return m;
        }

        /// <summary>
        /// Escurece o que está atrás pelo brilho da textura (preto = não mexe). Com um material que soma luz por cima dá a
        /// opacidade de verdade: o jogo não traz a variante do HDRP/Unlit que usa o alfa (sai um retângulo cheio).
        /// </summary>
        public static Material CreateUnlitShade(string name, Texture2D texture, Color color)
        {
            var m = CreateUnlitTransparent(name, texture, color, additive: true);
            m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.Zero);
            m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcColor);
            return m;
        }

        /// <summary>
        /// Material sem iluminação e opaco com recorte pelo alfa da textura: para pixel art, em que
        /// cada pixel é cheio ou vazio (a mistura transparente do HDRP deixava fundo preto).
        /// </summary>
        public static Material CreateUnlitCutout(string name, Texture2D texture, float cutoff = 0.5f)
        {
            Ready();
            var m = new Material(unlit) { name = name };
            m.SetColor("_UnlitColor", Color.white);
            if (texture != null)
            {
                m.SetTexture("_UnlitColorMap", texture);
            }
            HDMaterial.SetSurfaceType(m, false);
            HDMaterial.SetAlphaClipping(m, true);
            HDMaterial.SetAlphaCutoff(m, cutoff);
            m.SetFloat("_DoubleSidedEnable", 1f);
            HDMaterial.ValidateMaterial(m);
            return m;
        }

        public static Texture2D LoadPng(string path, TextureWrapMode wrap = TextureWrapMode.Clamp)
        {
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true);
            tex.LoadImage(System.IO.File.ReadAllBytes(path), false);
            tex.name = System.IO.Path.GetFileNameWithoutExtension(path);
            tex.wrapMode = wrap;
            tex.filterMode = FilterMode.Bilinear;
            return tex;
        }
    }
}

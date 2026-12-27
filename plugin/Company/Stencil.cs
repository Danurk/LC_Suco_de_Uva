using System.Collections.Generic;
using UnityEngine;

namespace BowserMod.Company
{
    /// <summary>
    /// Letreiros pintados (C-01, Q-2, RESTRICTED...) e a faixa amarela e preta de perigo, desenhados em textura na hora:
    /// uma fonte 5x7 feita à mão, com a tinta meio gasta (buracos de ruído no alfa, para material com recorte).
    /// </summary>
    internal static class Stencil
    {
        private const int Cell = 10;
        private const int Pad = 8;

        private static readonly Dictionary<char, string[]> Glyphs = new Dictionary<char, string[]>
        {
            ['A'] = new[] { " ### ", "#   #", "#   #", "#####", "#   #", "#   #", "#   #" },
            ['B'] = new[] { "#### ", "#   #", "#   #", "#### ", "#   #", "#   #", "#### " },
            ['C'] = new[] { " ### ", "#   #", "#    ", "#    ", "#    ", "#   #", " ### " },
            ['D'] = new[] { "#### ", "#   #", "#   #", "#   #", "#   #", "#   #", "#### " },
            ['E'] = new[] { "#####", "#    ", "#    ", "#### ", "#    ", "#    ", "#####" },
            ['F'] = new[] { "#####", "#    ", "#    ", "#### ", "#    ", "#    ", "#    " },
            ['G'] = new[] { " ### ", "#   #", "#    ", "# ###", "#   #", "#   #", " ####" },
            ['H'] = new[] { "#   #", "#   #", "#   #", "#####", "#   #", "#   #", "#   #" },
            ['I'] = new[] { "#####", "  #  ", "  #  ", "  #  ", "  #  ", "  #  ", "#####" },
            ['J'] = new[] { "  ###", "   # ", "   # ", "   # ", "   # ", "#  # ", " ##  " },
            ['K'] = new[] { "#   #", "#  # ", "# #  ", "##   ", "# #  ", "#  # ", "#   #" },
            ['L'] = new[] { "#    ", "#    ", "#    ", "#    ", "#    ", "#    ", "#####" },
            ['M'] = new[] { "#   #", "## ##", "# # #", "# # #", "#   #", "#   #", "#   #" },
            ['N'] = new[] { "#   #", "#   #", "##  #", "# # #", "#  ##", "#   #", "#   #" },
            ['O'] = new[] { " ### ", "#   #", "#   #", "#   #", "#   #", "#   #", " ### " },
            ['P'] = new[] { "#### ", "#   #", "#   #", "#### ", "#    ", "#    ", "#    " },
            ['Q'] = new[] { " ### ", "#   #", "#   #", "#   #", "# # #", "#  # ", " ## #" },
            ['R'] = new[] { "#### ", "#   #", "#   #", "#### ", "# #  ", "#  # ", "#   #" },
            ['S'] = new[] { " ####", "#    ", "#    ", " ### ", "    #", "    #", "#### " },
            ['T'] = new[] { "#####", "  #  ", "  #  ", "  #  ", "  #  ", "  #  ", "  #  " },
            ['U'] = new[] { "#   #", "#   #", "#   #", "#   #", "#   #", "#   #", " ### " },
            ['V'] = new[] { "#   #", "#   #", "#   #", "#   #", "#   #", " # # ", "  #  " },
            ['W'] = new[] { "#   #", "#   #", "#   #", "# # #", "# # #", "# # #", " # # " },
            ['X'] = new[] { "#   #", "#   #", " # # ", "  #  ", " # # ", "#   #", "#   #" },
            ['Y'] = new[] { "#   #", "#   #", " # # ", "  #  ", "  #  ", "  #  ", "  #  " },
            ['Z'] = new[] { "#####", "    #", "   # ", "  #  ", " #   ", "#    ", "#####" },
            ['0'] = new[] { " ### ", "#   #", "#  ##", "# # #", "##  #", "#   #", " ### " },
            ['1'] = new[] { "  #  ", " ##  ", "  #  ", "  #  ", "  #  ", "  #  ", " ### " },
            ['2'] = new[] { " ### ", "#   #", "    #", "   # ", "  #  ", " #   ", "#####" },
            ['3'] = new[] { "#####", "   # ", "  #  ", "   # ", "    #", "#   #", " ### " },
            ['4'] = new[] { "   # ", "  ## ", " # # ", "#  # ", "#####", "   # ", "   # " },
            ['5'] = new[] { "#####", "#    ", "#### ", "    #", "    #", "#   #", " ### " },
            ['6'] = new[] { "  ## ", " #   ", "#    ", "#### ", "#   #", "#   #", " ### " },
            ['7'] = new[] { "#####", "    #", "   # ", "  #  ", " #   ", " #   ", " #   " },
            ['8'] = new[] { " ### ", "#   #", "#   #", " ### ", "#   #", "#   #", " ### " },
            ['9'] = new[] { " ### ", "#   #", "#   #", " ####", "    #", "   # ", " ##  " },
            ['-'] = new[] { "     ", "     ", "     ", " ### ", "     ", "     ", "     " },
            ['.'] = new[] { "     ", "     ", "     ", "     ", "     ", "     ", "  #  " },
            // seta das placas de direção ("STORAGE B-D >")
            ['>'] = new[] { "     ", "  #  ", "   # ", "#####", "   # ", "  #  ", "     " },
            ['/'] = new[] { "    #", "    #", "   # ", "  #  ", " #   ", "#    ", "#    " },
            [':'] = new[] { "     ", "  #  ", "     ", "     ", "     ", "  #  ", "     " },
            ['&'] = new[] { " ##  ", "#  # ", "#  # ", " ##  ", "# # #", "#  # ", " ## #" },
            [' '] = new[] { "     ", "     ", "     ", "     ", "     ", "     ", "     " },
        };

        /// <summary>Largura / altura do texto (para fazer o quadro com a proporção certa).</summary>
        public static float Aspect(string text)
        {
            int w = Pad * 2 + (text.Length * 6 - 1) * Cell;
            int h = Pad * 2 + 7 * Cell;
            return (float)w / h;
        }

        /// <summary>Texto em tinta (cor) sobre fundo transparente, com desgaste; para material com recorte.</summary>
        public static Texture2D Text(string text, Color ink, int seed, float wear = 0.18f)
        {
            text = text.ToUpperInvariant();
            int w = Pad * 2 + (text.Length * 6 - 1) * Cell;
            int h = Pad * 2 + 7 * Cell;
            var px = new Color32[w * h];
            var rng = new System.Random(seed);
            float ox = (float)rng.NextDouble() * 100f, oy = (float)rng.NextDouble() * 100f;
            Color32 inkc = ink;
            for (int c = 0; c < text.Length; c++)
            {
                if (!Glyphs.TryGetValue(text[c], out var g))
                {
                    continue;
                }
                for (int row = 0; row < 7; row++)
                {
                    for (int col = 0; col < 5; col++)
                    {
                        if (g[row][col] != '#')
                        {
                            continue;
                        }
                        int x0 = Pad + (c * 6 + col) * Cell;
                        int y0 = h - Pad - (row + 1) * Cell;
                        for (int y = y0; y < y0 + Cell; y++)
                        {
                            for (int x = x0; x < x0 + Cell; x++)
                            {
                                // tinta gasta: manchas de ruído sem tinta
                                float n = Mathf.PerlinNoise(ox + x * 0.09f, oy + y * 0.09f) * 0.7f + Mathf.PerlinNoise(ox + x * 0.4f, oy + y * 0.4f) * 0.3f;
                                if (n < wear + 0.12f)
                                {
                                    continue;
                                }
                                px[y * w + x] = inkc;
                            }
                        }
                    }
                }
            }
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, true) { name = "BowserMod.Stencil." + text, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            tex.SetPixels32(px);
            tex.Apply(true, true);
            return tex;
        }

        private static Texture2D hazard;

        /// <summary>Faixas diagonais amarelas e pretas (repete), um pouco sujas.</summary>
        public static Texture2D Hazard()
        {
            if (hazard != null)
            {
                return hazard;
            }
            const int n = 128;
            var px = new Color32[n * n];
            var yellow = new Color(0.85f, 0.65f, 0.12f);
            var black = new Color(0.07f, 0.07f, 0.07f);
            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++)
                {
                    bool stripe = ((x + y) / (n / 4)) % 2 == 0;
                    float dirt = 0.75f + 0.25f * Mathf.PerlinNoise(x * 0.05f, y * 0.05f);
                    float scratch = Mathf.PerlinNoise(x * 0.6f + 13f, y * 0.04f) > 0.78f ? 0.6f : 1f;
                    var c = (stripe ? yellow : black) * dirt * (stripe ? scratch : 1f);
                    c.a = 1f;
                    px[y * n + x] = c;
                }
            }
            hazard = new Texture2D(n, n, TextureFormat.RGBA32, true) { name = "BowserMod.Hazard", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear };
            hazard.SetPixels32(px);
            hazard.Apply(true, true);
            return hazard;
        }
    }
}

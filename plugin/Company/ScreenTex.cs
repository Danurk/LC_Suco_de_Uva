using UnityEngine;

namespace BowserMod.Company
{
    /// <summary>
    /// Imagens das telas dos consoles (no lugar dos quadrados de cor lisa): monitor CRT de fósforo com linhas de status,
    /// gráfico de onda, planta de setor com grade e um alerta. Desenhadas na hora, com linhas de varredura e cantos
    /// escurecidos. Brilho fixo (nada pisca).
    /// </summary>
    internal static class ScreenTex
    {
        public enum Kind
        {
            Status,
            Wave,
            Map,
            Alert,
            /// <summary>Diagrama do corpo (monitor de sinais vitais / suporte de vida).</summary>
            Body,
        }

        private static readonly Texture2D[,] cache = new Texture2D[5, 3];

        // fonte 3x5 bem pequena para encher a tela de "texto" (só a silhueta importa)
        private static readonly string[] Tiny =
        {
            "###", "# #", "# #", "# #", "###",
            " # ", "## ", " # ", " # ", "###",
            "## ", "  #", " # ", "#  ", "###",
            "###", "  #", " ##", "  #", "###",
            "# #", "# #", "###", "  #", "  #",
            "###", "#  ", "###", "  #", "## ",
            "#  ", "#  ", "###", "# #", "###",
            "###", "  #", " # ", " # ", " # ",
            "###", "# #", "###", "# #", "###",
            "###", "# #", "###", "  #", "  #",
            " # ", "# #", "###", "# #", "# #",
            "## ", "# #", "## ", "# #", "## ",
            "###", "#  ", "#  ", "#  ", "###",
            "## ", "# #", "# #", "# #", "## ",
            "###", "#  ", "## ", "#  ", "###",
            "# #", "# #", "###", "# #", "# #",
        };

        /// <summary>Cor: 0 = verde, 1 = ciano, 2 = âmbar.</summary>
        public static Texture2D Get(Kind kind, int color)
        {
            int k = (int)kind, c = Mathf.Clamp(color, 0, 2);
            if (cache[k, c] != null)
            {
                return cache[k, c];
            }
            const int w = 192, h = 144;
            var fg = c == 0 ? new Color(0.35f, 1f, 0.45f) : c == 1 ? new Color(0.35f, 0.95f, 1f) : new Color(1f, 0.7f, 0.25f);
            var px = new Color[w * h];
            var rng = new System.Random(1000 + k * 7 + c);
            var bg = fg * 0.06f;
            for (int i = 0; i < px.Length; i++)
            {
                px[i] = bg;
            }
            void Dot(int x, int y, float a)
            {
                if (x >= 0 && y >= 0 && x < w && y < h)
                {
                    px[y * w + x] = Color.Lerp(px[y * w + x], fg, a);
                }
            }
            void Rect(int x0, int y0, int x1, int y1, float a)
            {
                for (int y = y0; y <= y1; y++)
                {
                    for (int x = x0; x <= x1; x++)
                    {
                        Dot(x, y, a);
                    }
                }
            }
            void Text(int x, int y, int chars, float a)
            {
                for (int i = 0; i < chars; i++)
                {
                    int g = rng.Next(Tiny.Length / 5);
                    if (rng.NextDouble() < 0.15)
                    {
                        continue;
                    }
                    for (int row = 0; row < 5; row++)
                    {
                        for (int col = 0; col < 3; col++)
                        {
                            if (Tiny[g * 5 + row][col] == '#')
                            {
                                Rect(x + i * 8 + col * 2, y - row * 2, x + i * 8 + col * 2 + 1, y - row * 2 + 1, a);
                            }
                        }
                    }
                }
            }

            // moldura e cabeçalho
            Rect(4, h - 18, w - 5, h - 16, 0.5f);
            Text(8, h - 6, 9, 0.95f);
            Text(w - 60, h - 6, 6, 0.6f);
            switch (kind)
            {
                case Kind.Status:
                    for (int line = 0; line < 9; line++)
                    {
                        int y = h - 26 - line * 13;
                        Text(8, y, 6 + rng.Next(8), 0.8f);
                        int bar = 30 + rng.Next(60);
                        Rect(w - 100, y - 8, w - 100 + bar, y - 3, 0.55f);
                    }
                    break;
                case Kind.Wave:
                    for (int x = 8; x < w - 8; x += 12)
                    {
                        Rect(x, 14, x, h - 24, 0.12f);
                    }
                    for (int y = 14; y < h - 24; y += 12)
                    {
                        Rect(8, y, w - 8, y, 0.12f);
                    }
                    int prev = h / 2;
                    for (int x = 8; x < w - 8; x++)
                    {
                        float t = x / (float)w;
                        int y = (int)(h / 2 - 8 + Mathf.Sin(t * 19f) * 18f + Mathf.Sin(t * 53f) * 7f + (Mathf.PerlinNoise(t * 9f, 3f) - 0.5f) * 20f);
                        for (int yy = Mathf.Min(prev, y); yy <= Mathf.Max(prev, y); yy++)
                        {
                            Dot(x, yy, 0.95f);
                            Dot(x, yy + 1, 0.45f);
                        }
                        prev = y;
                    }
                    Text(8, 12, 12, 0.7f);
                    break;
                case Kind.Map:
                    // planta: salas (retângulos vazados) ligadas por corredores, e um ponto "você está aqui"
                    for (int i = 0; i < 7; i++)
                    {
                        int x0 = 12 + rng.Next(w - 70), y0 = 14 + rng.Next(h - 70);
                        int x1 = x0 + 18 + rng.Next(36), y1 = y0 + 14 + rng.Next(28);
                        Rect(x0, y0, x1, y0, 0.8f);
                        Rect(x0, y1, x1, y1, 0.8f);
                        Rect(x0, y0, x0, y1, 0.8f);
                        Rect(x1, y0, x1, y1, 0.8f);
                        if (i > 0)
                        {
                            Rect(x0 - 10, (y0 + y1) / 2, x0, (y0 + y1) / 2 + 1, 0.5f);
                        }
                    }
                    Rect(w / 2 - 3, h / 2 - 3, w / 2 + 3, h / 2 + 3, 1f);
                    break;
                case Kind.Body:
                    // silhueta do corpo à esquerda, linhas de sinais vitais e barras à direita
                    for (int y = 14; y < h - 24; y++)
                    {
                        for (int x = 10; x < 70; x++)
                        {
                            float u = (x - 10) / 60f, v = (y - 14) / (float)(h - 38);
                            float bx = (u - 0.5f) * 2.2f;
                            bool head = bx * bx / 0.06f + (v - 0.88f) * (v - 0.88f) / 0.008f < 1f;
                            bool torso = v < 0.8f && v > 0.42f && Mathf.Abs(bx) < 0.42f;
                            bool arms = v < 0.78f && v > 0.45f && Mathf.Abs(bx) > 0.48f && Mathf.Abs(bx) < 0.62f;
                            bool legs = v < 0.42f && v > 0.02f && Mathf.Abs(Mathf.Abs(bx) - 0.2f) < 0.14f;
                            if (head || torso || arms || legs)
                            {
                                bool edge = (x + y) % 2 == 0;
                                Dot(x, y, edge ? 0.85f : 0.4f);
                            }
                        }
                    }
                    int prevY = h / 2;
                    for (int x = 80; x < w - 8; x++)
                    {
                        float t = (x - 80) / 30f;
                        int y = h - 46 + (int)((t % 1f) < 0.15f ? Mathf.Sin((t % 1f) / 0.15f * Mathf.PI) * 16f : 0f);
                        for (int yy = Mathf.Min(prevY, y); yy <= Mathf.Max(prevY, y); yy++)
                        {
                            Dot(x, yy, 0.95f);
                        }
                        prevY = y;
                    }
                    for (int i = 0; i < 4; i++)
                    {
                        Text(84, h - 66 - i * 14, 5, 0.75f);
                        Rect(132, h - 74 - i * 14, 132 + 20 + rng.Next(30), h - 70 - i * 14, 0.55f);
                    }
                    break;
                default:
                    // alerta: faixa cheia no meio com texto apagado, triângulo
                    Rect(10, h / 2 - 16, w - 11, h / 2 + 12, 0.75f);
                    for (int i = 0; i < 26; i++)
                    {
                        Rect(w / 2 - i, 20 + i, w / 2 + i, 20 + i, 0.85f);
                    }
                    Text(16, 40, 18, 0.6f);
                    break;
            }
            // linhas de varredura e cantos escurecidos
            for (int y = 0; y < h; y++)
            {
                float scan = y % 3 == 0 ? 0.7f : 1f;
                for (int x = 0; x < w; x++)
                {
                    float dx = (x - w / 2f) / (w / 2f), dy = (y - h / 2f) / (h / 2f);
                    float vig = Mathf.Clamp01(1.1f - 0.35f * (dx * dx + dy * dy));
                    var col = px[y * w + x] * scan * vig;
                    col.a = 1f;
                    px[y * w + x] = col;
                }
            }
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, true) { name = $"BowserMod.Screen.{kind}.{c}", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            tex.SetPixels(px);
            tex.Apply(true, true);
            cache[k, c] = tex;
            return tex;
        }
    }
}

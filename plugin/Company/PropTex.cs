using System.Collections.Generic;
using UnityEngine;

namespace BowserMod.Company
{
    /// <summary>
    /// Texturas desenhadas na hora para as salas das profundezas (as referências 8-17): líquido de tanque com espécime,
    /// vidro congelado de cápsula com silhueta, cápsula de teste iluminada com alguém sentado, fogo de fornalha, câmera
    /// de segurança, quadro de avisos, lombadas de pastas, máquina de venda, geladeira de remédios, placas de perigo.
    /// Nada anima/pisca. Cache por nome.
    /// </summary>
    internal static class PropTex
    {
        private static readonly Dictionary<string, Texture2D> cache = new Dictionary<string, Texture2D>();

        private static Texture2D Make(string name, int w, int h, System.Func<int, int, Color> pixel, TextureWrapMode wrap = TextureWrapMode.Repeat)
        {
            if (cache.TryGetValue(name, out var t) && t != null)
            {
                return t;
            }
            var px = new Color[w * h];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    var c = pixel(x, y);
                    c.a = 1f;
                    px[y * w + x] = c;
                }
            }
            t = new Texture2D(w, h, TextureFormat.RGBA32, true) { name = "BowserMod.Prop." + name, wrapMode = wrap, filterMode = FilterMode.Bilinear };
            t.SetPixels(px);
            t.Apply(true, true);
            cache[name] = t;
            return t;
        }

        private static float N(float x, float y) => Mathf.PerlinNoise(x, y);

        /// <summary>Silhueta humana (cabeça, tronco, braços, pernas) em coordenadas 0-1; sentada dobra as pernas.</summary>
        private static bool Person(float u, float v, bool seated, float cx = 0.5f)
        {
            float x = (u - cx) * 2.2f;
            // cabeça
            float hy = seated ? 0.72f : 0.83f;
            if ((x * x) / 0.012f + ((v - hy) * (v - hy)) / 0.006f < 1f)
            {
                return true;
            }
            // tronco
            float top = hy - 0.07f, bottom = seated ? 0.42f : 0.45f;
            if (v < top && v > bottom && Mathf.Abs(x) < 0.2f - (top - v) * 0.1f)
            {
                return true;
            }
            // braços
            if (v < top - 0.02f && v > bottom + 0.02f && Mathf.Abs(x) > 0.2f && Mathf.Abs(x) < 0.27f)
            {
                return true;
            }
            // pernas
            if (seated)
            {
                if (v < bottom + 0.04f && v > bottom - 0.05f && Mathf.Abs(x) < 0.2f)
                {
                    return true;
                }
                return v < bottom && v > 0.1f && Mathf.Abs(Mathf.Abs(x) - 0.1f) < 0.07f;
            }
            return v < bottom && v > 0.05f && Mathf.Abs(Mathf.Abs(x) - 0.08f) < 0.065f;
        }

        /// <summary>Líquido do tanque de espécime (gira em volta do cilindro), com bolhas e uma forma de coral no meio.</summary>
        public static Texture2D Specimen(Color liquid)
        {
            return Make("Specimen" + liquid, 256, 256, (x, y) =>
            {
                float u = x / 256f, v = y / 256f;
                var c = liquid * (0.55f + 0.45f * N(u * 4f, v * 6f));
                // brilho de cima para baixo
                c *= 0.75f + 0.35f * v;
                // espécime: galhos de coral na metade da frente
                float cx = 0.25f, dx = Mathf.Abs(u - cx);
                float branch = Mathf.Abs(Mathf.Sin(v * 18f + u * 9f)) * 0.04f + 0.02f;
                bool coral = v > 0.12f && v < 0.82f && dx < 0.03f + (0.82f - v) * 0.05f && N(u * 20f, v * 20f) > 0.35f
                             || (v > 0.35f && v < 0.8f && Mathf.Abs(dx - (v - 0.35f) * 0.3f) < branch);
                if (coral)
                {
                    c = Color.Lerp(c, new Color(0.25f, 0.18f, 0.08f), 0.75f);
                }
                // bolhas
                if (N(u * 40f, v * 12f) > 0.82f && (x + y) % 3 == 0)
                {
                    c = Color.Lerp(c, Color.white, 0.5f);
                }
                return c;
            });
        }

        /// <summary>Vidro congelado de cápsula de estase, com alguém deitado/em pé atrás (silhueta escura).</summary>
        public static Texture2D FrostPod()
        {
            return Make("FrostPod", 128, 256, (x, y) =>
            {
                float u = x / 128f, v = y / 256f;
                float frost = 0.55f + 0.45f * N(u * 7f, v * 5f) * N(u * 23f + 3f, v * 17f);
                var c = new Color(0.55f, 0.68f, 0.78f) * frost;
                if (Person(u, v * 0.95f + 0.03f, false))
                {
                    c = Color.Lerp(c, new Color(0.12f, 0.16f, 0.2f), 0.6f * (1.1f - frost * 0.6f));
                }
                // borda mais branca (gelo acumulado)
                float edge = Mathf.Min(Mathf.Min(u, 1f - u), Mathf.Min(v, 1f - v));
                if (edge < 0.08f)
                {
                    c = Color.Lerp(c, new Color(0.9f, 0.95f, 1f), (0.08f - edge) / 0.08f * 0.8f);
                }
                return c;
            }, TextureWrapMode.Clamp);
        }

        /// <summary>Câmara de teste iluminada por dentro, com um funcionário sentado (gira em volta do vidro).</summary>
        public static Texture2D TestPod()
        {
            return Make("TestPod", 256, 256, (x, y) =>
            {
                float u = x / 256f, v = y / 256f;
                var c = new Color(0.55f, 0.6f, 0.62f) * (0.55f + 0.45f * v) * (0.85f + 0.15f * N(u * 9f, v * 9f));
                // reflexo vertical no vidro
                if (Mathf.Abs(u - 0.62f) < 0.02f || Mathf.Abs(u - 0.67f) < 0.008f)
                {
                    c = Color.Lerp(c, Color.white, 0.45f);
                }
                // pessoa sentada (macacão laranja apagado, capacete escuro)
                if (Person(u, v, true, 0.25f))
                {
                    c = v > 0.66f ? new Color(0.1f, 0.1f, 0.12f) : new Color(0.55f, 0.25f, 0.1f) * 0.8f;
                }
                // cadeira
                if (Mathf.Abs(u - 0.25f) < 0.12f && v > 0.08f && v < 0.13f)
                {
                    c = new Color(0.15f, 0.15f, 0.15f);
                }
                return c;
            });
        }

        /// <summary>Boca de fornalha: brasa no fundo, chamas para cima.</summary>
        public static Texture2D Fire()
        {
            return Make("Fire", 256, 128, (x, y) =>
            {
                float u = x / 256f, v = y / 128f;
                float flame = N(u * 8f, v * 3f - 2f) * (1.2f - v);
                float t = Mathf.Clamp01(flame * 1.4f);
                var c = Color.Lerp(new Color(0.35f, 0.05f, 0.02f), new Color(1f, 0.55f, 0.1f), t);
                c = Color.Lerp(c, new Color(1f, 0.92f, 0.6f), Mathf.Clamp01((t - 0.75f) * 3f));
                return c;
            }, TextureWrapMode.Clamp);
        }

        /// <summary>Imagem de câmera de segurança (cinza, granulada): um corredor ou uma sala com mesa.</summary>
        public static Texture2D Cctv(int variant)
        {
            return Make("Cctv" + variant, 160, 120, (x, y) =>
            {
                float u = x / 160f, v = y / 120f;
                float g = 0.25f + 0.1f * N(u * 30f + variant, v * 30f);
                if (variant % 2 == 0)
                {
                    // corredor em perspectiva
                    float dx = Mathf.Abs(u - 0.5f);
                    if (dx < 0.12f + (0.6f - v) * 0.5f && v < 0.6f)
                    {
                        g += 0.15f;
                    }
                    if (Mathf.Abs(dx - (0.12f + (0.6f - v) * 0.5f)) < 0.01f)
                    {
                        g += 0.25f;
                    }
                }
                else
                {
                    // sala com mesa e cadeira
                    if (v > 0.25f && v < 0.32f && Mathf.Abs(u - 0.5f) < 0.2f)
                    {
                        g += 0.3f;
                    }
                    if (v < 0.25f && v > 0.08f && (Mathf.Abs(u - 0.34f) < 0.015f || Mathf.Abs(u - 0.66f) < 0.015f))
                    {
                        g += 0.2f;
                    }
                    if (v > 0.6f && v < 0.85f && Mathf.Abs(u - 0.8f) < 0.07f)
                    {
                        g += 0.12f;
                    }
                }
                if (y % 3 == 0)
                {
                    g *= 0.8f;
                }
                // carimbo de hora (barrinha clara no canto)
                if (v > 0.88f && v < 0.94f && u > 0.05f && u < 0.4f && x % 4 != 0)
                {
                    g = 0.7f;
                }
                return new Color(g * 0.95f, g, g * 0.95f);
            }, TextureWrapMode.Clamp);
        }

        /// <summary>Quadro de cortiça com papéis presos.</summary>
        public static Texture2D Bulletin()
        {
            var rng = new System.Random(77);
            var papers = new List<Rect>();
            for (int i = 0; i < 9; i++)
            {
                papers.Add(new Rect((float)rng.NextDouble() * 0.75f, (float)rng.NextDouble() * 0.7f, 0.12f + (float)rng.NextDouble() * 0.12f, 0.15f + (float)rng.NextDouble() * 0.12f));
            }
            return Make("Bulletin", 256, 160, (x, y) =>
            {
                float u = x / 256f, v = y / 160f;
                var c = new Color(0.45f, 0.32f, 0.2f) * (0.8f + 0.25f * N(u * 40f, v * 40f));
                for (int i = 0; i < papers.Count; i++)
                {
                    if (papers[i].Contains(new Vector2(u, v)))
                    {
                        c = new Color(0.82f, 0.8f, 0.72f) * (0.9f + 0.1f * N(u * 10f + i, v * 10f));
                        float lv = (v - papers[i].y) / papers[i].height;
                        if (lv < 0.85f && (int)(lv * 12f) % 2 == 0 && (u - papers[i].x) / papers[i].width < 0.85f)
                        {
                            c *= 0.75f;
                        }
                    }
                }
                return c;
            }, TextureWrapMode.Clamp);
        }

        /// <summary>Lombadas de pastas e caixas de arquivo numa prateleira (repete na horizontal).</summary>
        public static Texture2D Binders()
        {
            var colors = new[] { new Color(0.15f, 0.2f, 0.32f), new Color(0.32f, 0.12f, 0.1f), new Color(0.2f, 0.22f, 0.2f), new Color(0.45f, 0.38f, 0.25f), new Color(0.1f, 0.1f, 0.1f) };
            return Make("Binders", 256, 64, (x, y) =>
            {
                int col = x / 14;
                var rng = new System.Random(col * 31 + 7);
                var c = colors[rng.Next(colors.Length)];
                float v = y / 64f;
                // etiqueta branca no meio da lombada e bordas escuras
                if (v > 0.45f && v < 0.6f && x % 14 > 3 && x % 14 < 11)
                {
                    c = new Color(0.8f, 0.78f, 0.7f);
                }
                if (x % 14 == 0 || v > 0.92f || v < 0.04f)
                {
                    c *= 0.4f;
                }
                return c * (0.85f + 0.15f * N(x * 0.3f, y * 0.3f));
            });
        }

        /// <summary>Janela iluminada de máquina de venda (fileiras de pacotes).</summary>
        public static Texture2D Vending()
        {
            return Make("Vending", 128, 256, (x, y) =>
            {
                float u = x / 128f, v = y / 256f;
                var c = new Color(0.9f, 0.85f, 0.6f) * 0.4f;
                int row = (int)(v * 6f);
                float rv = v * 6f - row;
                if (rv < 0.08f)
                {
                    return new Color(0.2f, 0.2f, 0.2f);
                }
                int item = (int)(u * 5f);
                var rng = new System.Random(row * 13 + item);
                if (rv > 0.15f && rv < 0.8f && (u * 5f - item) > 0.12f && (u * 5f - item) < 0.88f)
                {
                    c = Color.HSVToRGB((float)rng.NextDouble(), 0.6f, 0.9f);
                }
                return c;
            }, TextureWrapMode.Clamp);
        }

        /// <summary>Geladeira de remédios: prateleiras com frascos, luz fria.</summary>
        public static Texture2D Cooler()
        {
            return Make("Cooler", 128, 256, (x, y) =>
            {
                float u = x / 128f, v = y / 256f;
                var c = new Color(0.75f, 0.88f, 0.95f) * 0.55f;
                int row = (int)(v * 5f);
                float rv = v * 5f - row;
                if (rv < 0.05f)
                {
                    return new Color(0.85f, 0.9f, 0.95f);
                }
                float b = u * 9f;
                if (rv > 0.08f && rv < 0.55f && (b - (int)b) > 0.25f && (b - (int)b) < 0.75f)
                {
                    var rng = new System.Random(row * 17 + (int)b);
                    c = rng.NextDouble() < 0.5 ? new Color(0.9f, 0.9f, 0.85f) : new Color(0.55f, 0.3f, 0.15f);
                }
                return c;
            }, TextureWrapMode.Clamp);
        }

        /// <summary>Placa de aviso: 0 = risco biológico (amarela), 1 = radiação (amarela), 2 = cruz vermelha (branca).</summary>
        public static Texture2D Sign(int kind)
        {
            return Make("Sign" + kind, 128, 128, (x, y) =>
            {
                float u = x / 128f - 0.5f, v = y / 128f - 0.5f;
                var bg = kind == 2 ? new Color(0.85f, 0.85f, 0.82f) : new Color(0.85f, 0.65f, 0.1f);
                var ink = kind == 2 ? new Color(0.75f, 0.08f, 0.06f) : new Color(0.06f, 0.06f, 0.06f);
                if (Mathf.Abs(u) > 0.45f || Mathf.Abs(v) > 0.45f)
                {
                    return ink * 0.8f;
                }
                float r = Mathf.Sqrt(u * u + v * v);
                float a = Mathf.Atan2(v, u);
                bool on;
                if (kind == 2)
                {
                    on = (Mathf.Abs(u) < 0.1f && Mathf.Abs(v) < 0.32f) || (Mathf.Abs(v) < 0.1f && Mathf.Abs(u) < 0.32f);
                }
                else if (kind == 1)
                {
                    // trevo: três pás e o círculo do meio
                    float sector = Mathf.Repeat(a + Mathf.PI / 2f, Mathf.PI * 2f / 3f);
                    on = r < 0.07f || (r > 0.12f && r < 0.34f && sector < Mathf.PI / 3f);
                }
                else
                {
                    // risco biológico simplificado: três anéis e o centro
                    on = false;
                    for (int i = 0; i < 3; i++)
                    {
                        float ang = Mathf.PI / 2f + i * Mathf.PI * 2f / 3f;
                        float cx = Mathf.Cos(ang) * 0.14f, cy = Mathf.Sin(ang) * 0.14f;
                        float d = Mathf.Sqrt((u - cx) * (u - cx) + (v - cy) * (v - cy));
                        on |= d > 0.13f && d < 0.18f;
                    }
                    on |= r > 0.04f && r < 0.07f;
                }
                return (on ? ink : bg) * (0.9f + 0.1f * N(x * 0.2f, y * 0.2f));
            }, TextureWrapMode.Clamp);
        }

        /// <summary>
        /// Camada de gelo da cápsula, com recorte (alfa 0 = dá para ver o corpo atrás): grossa nas bordas, rala no meio,
        /// com manchas. Para material com recorte (MASK).
        /// </summary>
        public static Texture2D FrostCutout()
        {
            if (cache.TryGetValue("FrostCutout", out var t) && t != null)
            {
                return t;
            }
            const int w = 128, h = 256;
            var px = new Color[w * h];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    float u = x / (float)w, v = y / (float)h;
                    float edge = Mathf.Min(Mathf.Min(u, 1f - u) * 2.2f, Mathf.Min(v, 1f - v) * 1.4f);
                    float n = N(u * 9f, v * 7f) * 0.6f + N(u * 31f + 5f, v * 27f) * 0.4f;
                    float cover = n + (0.35f - edge) * 1.6f;
                    float a = cover > 0.62f ? 1f : 0f;
                    var c = new Color(0.82f, 0.9f, 0.97f) * (0.8f + 0.2f * n);
                    c.a = a;
                    px[y * w + x] = c;
                }
            }
            t = new Texture2D(w, h, TextureFormat.RGBA32, true) { name = "BowserMod.Prop.FrostCutout", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            t.SetPixels(px);
            t.Apply(true, true);
            cache["FrostCutout"] = t;
            return t;
        }

        /// <summary>Ponto macio (alfa) para partículas de chama.</summary>
        public static Texture2D Flame()
        {
            if (cache.TryGetValue("Flame", out var t) && t != null)
            {
                return t;
            }
            const int n = 64;
            var px = new Color[n * n];
            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++)
                {
                    float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                    // mais comprida para cima (forma de língua de fogo)
                    float d = Mathf.Sqrt(dx * dx * 1.6f + (dy < 0f ? dy * dy * 1.4f : dy * dy * 0.55f));
                    float a = Mathf.Clamp01(1f - d);
                    a = a * a;
                    px[y * n + x] = new Color(1f, 1f, 1f, a);
                }
            }
            t = new Texture2D(n, n, TextureFormat.RGBA32, true) { name = "BowserMod.Prop.Flame", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            t.SetPixels(px);
            t.Apply(true, true);
            cache["Flame"] = t;
            return t;
        }

        /// <summary>Painel fosco (vidro de partição da quarentena): claro, manchado.</summary>
        public static Texture2D Frosted()
        {
            return Make("Frosted", 128, 128, (x, y) =>
            {
                float u = x / 128f, v = y / 128f;
                float f = 0.7f + 0.3f * N(u * 6f, v * 6f);
                return new Color(0.72f, 0.76f, 0.78f) * f;
            });
        }
    }
}

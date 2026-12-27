using System.Collections.Generic;
using UnityEngine;

namespace BowserMod.Company
{
    /// <summary>
    /// Texturas desenhadas na hora para as salas das referências de 3/12 (gravidade, mutação, acústica, descontaminação,
    /// servidor de IA, viveiro, estande de tiro, depósito de resíduos, suíte de simulação, salão da entidade): azulejo,
    /// piso elevado, assoalho, papel de parede, tapete, quadro, alvo de tiro, espuma acústica, chão molhado com musgo,
    /// janela falsa, vista da câmara da entidade, fuligem, rachadura, luzes de rack, pôster da Company, mostradores.
    /// Nada anima nem pisca. Cache por nome.
    /// </summary>
    internal static class RoomTex
    {
        private static readonly Dictionary<string, Texture2D> cache = new Dictionary<string, Texture2D>();

        /// <summary>Textura opaca (alfa sempre 1) ou com recorte (o alfa que a função devolver).</summary>
        private static Texture2D Make(string name, int w, int h, System.Func<int, int, Color> pixel, TextureWrapMode wrap = TextureWrapMode.Repeat, bool alpha = false)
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
                    if (!alpha)
                    {
                        c.a = 1f;
                    }
                    px[y * w + x] = c;
                }
            }
            t = new Texture2D(w, h, TextureFormat.RGBA32, true) { name = "BowserMod.Room." + name, wrapMode = wrap, filterMode = FilterMode.Bilinear };
            t.SetPixels(px);
            t.Apply(true, true);
            cache[name] = t;
            return t;
        }

        private static float N(float x, float y) => Mathf.PerlinNoise(x, y);

        /// <summary>Azulejo (4x4 peças por imagem) com rejunte e manchas leves.</summary>
        public static Texture2D Tiles(string name, Color tile, Color grout, int perSide = 4)
        {
            return Make("Tiles" + name, 128, 128, (x, y) =>
            {
                float cell = 128f / perSide;
                float fx = x % cell, fy = y % cell;
                bool line = fx < 1.5f || fy < 1.5f;
                var c = line ? grout : tile * (0.9f + 0.1f * N(x * 0.05f + (int)(x / cell) * 3.1f, y * 0.05f + (int)(y / cell) * 1.7f));
                return c * (0.93f + 0.07f * N(x * 0.3f, y * 0.3f));
            });
        }

        /// <summary>Piso elevado de sala de computador: placas 2x2 com furinhos (perfuradas) e juntas escuras.</summary>
        public static Texture2D RaisedFloor()
        {
            return Make("RaisedFloor", 128, 128, (x, y) =>
            {
                float fx = x % 64, fy = y % 64;
                var c = new Color(0.62f, 0.58f, 0.5f) * (0.88f + 0.12f * N(x * 0.04f, y * 0.04f));
                if (fx < 1.5f || fy < 1.5f || fx > 62.5f || fy > 62.5f)
                {
                    return new Color(0.16f, 0.14f, 0.12f);
                }
                // metade das placas é perfurada (grade de ventilação)
                bool perforated = ((x / 64) + (y / 64)) % 2 == 0;
                if (perforated && fx > 8 && fx < 56 && fy > 8 && fy < 56 && x % 4 < 2 && y % 4 < 2)
                {
                    c *= 0.35f;
                }
                return c;
            });
        }

        /// <summary>Assoalho de tábuas (repete): tábuas compridas com veios e emendas desencontradas.</summary>
        public static Texture2D WoodFloor()
        {
            return Make("WoodFloor", 256, 256, (x, y) =>
            {
                int plank = y / 32;
                int offset = (plank * 97) % 256;
                int xx = (x + offset) % 256;
                float grain = N(xx * 0.02f, y * 0.35f + plank * 5f);
                var c = Color.Lerp(new Color(0.36f, 0.22f, 0.12f), new Color(0.55f, 0.36f, 0.2f), grain);
                c *= 0.85f + 0.15f * N(plank * 3.7f, 0.5f);
                if (y % 32 < 1 || xx % 128 < 1)
                {
                    c *= 0.4f;
                }
                return c;
            });
        }

        /// <summary>Madeira de móvel (mais escura, veio fino).</summary>
        public static Texture2D FurnitureWood()
        {
            return Make("FurnitureWood", 128, 128, (x, y) =>
            {
                float grain = N(x * 0.03f, y * 0.4f) * 0.7f + N(x * 0.2f, y * 1.5f) * 0.3f;
                return Color.Lerp(new Color(0.22f, 0.12f, 0.06f), new Color(0.4f, 0.24f, 0.12f), grain);
            });
        }

        /// <summary>Papel de parede antigo (listras e um losango), creme e dourado.</summary>
        public static Texture2D Wallpaper()
        {
            return Make("Wallpaper", 128, 128, (x, y) =>
            {
                float u = x / 128f, v = y / 128f;
                var c = new Color(0.78f, 0.68f, 0.5f) * (0.92f + 0.08f * N(u * 20f, v * 20f));
                float du = Mathf.Abs(Mathf.Repeat(u * 2f, 1f) - 0.5f), dv = Mathf.Abs(Mathf.Repeat(v * 2f, 1f) - 0.5f);
                // losango com uma flor no meio
                if (Mathf.Abs(du + dv - 0.32f) < 0.025f || du * du + dv * dv < 0.006f)
                {
                    c = Color.Lerp(c, new Color(0.6f, 0.45f, 0.22f), 0.7f);
                }
                if (Mathf.Abs(Mathf.Repeat(u * 4f, 1f) - 0.5f) < 0.02f)
                {
                    c *= 0.92f;
                }
                return c;
            });
        }

        /// <summary>Tapete persa (borda, medalhão no meio), vermelho e azul.</summary>
        public static Texture2D Rug()
        {
            return Make("Rug", 256, 160, (x, y) =>
            {
                float u = x / 256f, v = y / 160f;
                float edge = Mathf.Min(Mathf.Min(u, 1f - u) * 1.6f, Mathf.Min(v, 1f - v));
                var red = new Color(0.5f, 0.1f, 0.08f);
                var navy = new Color(0.12f, 0.12f, 0.22f);
                var cream = new Color(0.78f, 0.68f, 0.5f);
                Color c;
                if (edge < 0.03f)
                {
                    c = navy;
                }
                else if (edge < 0.1f)
                {
                    c = (int)((u + v) * 60f) % 2 == 0 ? cream : red;
                }
                else if (edge < 0.12f)
                {
                    c = navy;
                }
                else
                {
                    c = red;
                    float du = (u - 0.5f) * 1.6f, dv = v - 0.5f;
                    float r = Mathf.Abs(du) + Mathf.Abs(dv);
                    if (r < 0.22f)
                    {
                        c = r < 0.1f ? cream : navy;
                    }
                    else if (Mathf.Abs(r - 0.3f) < 0.015f)
                    {
                        c = cream;
                    }
                    if (N(u * 30f, v * 30f) > 0.72f)
                    {
                        c = Color.Lerp(c, cream, 0.35f);
                    }
                }
                return c * (0.85f + 0.15f * N(x * 0.5f, y * 0.5f));
            }, TextureWrapMode.Clamp);
        }

        /// <summary>Quadro de paisagem (céu, morros, lago).</summary>
        public static Texture2D Painting()
        {
            return Make("Painting", 192, 128, (x, y) =>
            {
                float u = x / 192f, v = y / 128f;
                var sky = Color.Lerp(new Color(0.85f, 0.65f, 0.4f), new Color(0.35f, 0.45f, 0.55f), v);
                float hill = 0.45f + 0.12f * Mathf.Sin(u * 7f) + 0.05f * N(u * 10f, 1f);
                float hill2 = 0.35f + 0.08f * Mathf.Sin(u * 11f + 2f);
                Color c = sky;
                if (v < hill)
                {
                    c = new Color(0.22f, 0.3f, 0.16f) * (0.7f + 0.3f * N(u * 20f, v * 20f));
                }
                if (v < hill2)
                {
                    c = new Color(0.16f, 0.22f, 0.12f);
                }
                if (v < 0.2f)
                {
                    c = Color.Lerp(new Color(0.3f, 0.4f, 0.45f), sky, 0.3f) * (0.8f + 0.2f * N(u * 40f, v * 5f));
                }
                return c * (0.85f + 0.15f * N(x * 0.4f, y * 0.4f));
            }, TextureWrapMode.Clamp);
        }

        /// <summary>Alvo de papel: silhueta preta com anéis, furos de bala.</summary>
        public static Texture2D Target()
        {
            var rng = new System.Random(5);
            var holes = new List<Vector2>();
            for (int i = 0; i < 14; i++)
            {
                holes.Add(new Vector2(0.5f + (float)(rng.NextDouble() - 0.5) * 0.4f, 0.55f + (float)(rng.NextDouble() - 0.5) * 0.5f));
            }
            return Make("Target", 128, 192, (x, y) =>
            {
                float u = x / 128f, v = y / 192f;
                var c = new Color(0.85f, 0.82f, 0.72f);
                float hx = (u - 0.5f) * 2.4f;
                bool head = hx * hx / 0.04f + (v - 0.78f) * (v - 0.78f) / 0.006f < 1f;
                bool body = v < 0.7f && v > 0.08f && Mathf.Abs(hx) < 0.55f - (0.7f - v) * -0.25f;
                if (head || body)
                {
                    c = new Color(0.06f, 0.06f, 0.06f);
                    float r = Mathf.Sqrt(hx * hx * 0.3f + (v - 0.5f) * (v - 0.5f));
                    if (Mathf.Abs(Mathf.Repeat(r * 12f, 1f) - 0.5f) < 0.06f && r < 0.3f)
                    {
                        c = new Color(0.8f, 0.78f, 0.7f);
                    }
                }
                foreach (var h in holes)
                {
                    if ((new Vector2(u, v) - h).sqrMagnitude < 0.0002f)
                    {
                        c = new Color(0.02f, 0.02f, 0.02f);
                    }
                }
                return c * (0.9f + 0.1f * N(x * 0.2f, y * 0.2f));
            }, TextureWrapMode.Clamp);
        }

        /// <summary>Painel acústico estofado (oliva), em quadrados acolchoados com sombra nas emendas.</summary>
        public static Texture2D AcousticPanel()
        {
            return Make("AcousticPanel", 128, 128, (x, y) =>
            {
                float fx = (x % 64) / 64f, fy = (y % 64) / 64f;
                float edge = Mathf.Min(Mathf.Min(fx, 1f - fx), Mathf.Min(fy, 1f - fy));
                float shade = Mathf.Clamp01(edge * 8f);
                var c = new Color(0.3f, 0.32f, 0.18f) * (0.45f + 0.55f * shade) * (0.85f + 0.15f * N(x * 0.3f, y * 0.3f));
                return c;
            });
        }

        /// <summary>Chão molhado escuro com manchas de musgo.</summary>
        public static Texture2D MossFloor()
        {
            return Make("MossFloor", 256, 256, (x, y) =>
            {
                float u = x / 256f, v = y / 256f;
                float moss = N(u * 6f, v * 6f) * 0.7f + N(u * 25f, v * 25f) * 0.3f;
                var stone = new Color(0.2f, 0.22f, 0.2f) * (0.75f + 0.25f * N(u * 40f, v * 40f));
                var green = new Color(0.12f, 0.28f, 0.1f) * (0.8f + 0.3f * N(u * 60f, v * 60f));
                return Color.Lerp(stone, green, Mathf.Clamp01((moss - 0.45f) * 3f));
            });
        }

        /// <summary>Janela falsa do cenário: entardecer, árvores ao longe, caixilho em cruz (brilha sozinha).</summary>
        public static Texture2D FakeWindow()
        {
            return Make("FakeWindow", 128, 192, (x, y) =>
            {
                float u = x / 128f, v = y / 192f;
                var c = Color.Lerp(new Color(0.95f, 0.6f, 0.35f), new Color(0.25f, 0.3f, 0.5f), Mathf.Clamp01((v - 0.25f) * 1.4f));
                float trees = 0.3f + 0.08f * N(u * 12f, 3f) + 0.04f * Mathf.Sin(u * 40f);
                if (v < trees)
                {
                    c = new Color(0.08f, 0.08f, 0.1f);
                }
                if (Mathf.Abs(u - 0.5f) < 0.025f || Mathf.Abs(v - 0.55f) < 0.02f || u < 0.04f || u > 0.96f || v < 0.03f || v > 0.97f)
                {
                    c = new Color(0.9f, 0.88f, 0.82f) * 0.6f;
                }
                return c;
            }, TextureWrapMode.Clamp);
        }

        /// <summary>
        /// O que se vê pela janela do salão da entidade: névoa verde, chuva e raízes/tentáculos enormes saindo do
        /// escuro (brilha sozinha, fraca).
        /// </summary>
        public static Texture2D EntityView()
        {
            return Make("EntityView", 512, 256, (x, y) =>
            {
                float u = x / 512f, v = y / 256f;
                float fog = 0.55f + 0.45f * N(u * 3f, v * 2f);
                var c = Color.Lerp(new Color(0.04f, 0.09f, 0.07f), new Color(0.3f, 0.45f, 0.38f), fog * (0.4f + 0.6f * v));
                // troncos/tentáculos grossos que se curvam
                for (int i = 0; i < 5; i++)
                {
                    float cx = 0.1f + i * 0.2f + 0.08f * Mathf.Sin(v * 4f + i * 1.7f);
                    float w = 0.035f + 0.03f * (1f - v) + 0.01f * i % 3;
                    if (Mathf.Abs(u - cx) < w)
                    {
                        float depth = 0.25f + 0.15f * (i % 3);
                        c = Color.Lerp(c, new Color(0.02f, 0.04f, 0.03f), 1f - depth);
                    }
                }
                // um arco grande atravessando
                float arc = 0.55f + 0.35f * Mathf.Sin(u * 3.2f + 0.6f);
                if (Mathf.Abs(v - arc) < 0.05f)
                {
                    c = Color.Lerp(c, new Color(0.02f, 0.04f, 0.03f), 0.7f);
                }
                // chuva
                if ((x * 7 + y * 3) % 61 < 2 && N(u * 80f, v * 3f) > 0.5f)
                {
                    c = Color.Lerp(c, new Color(0.6f, 0.75f, 0.7f), 0.25f);
                }
                return c;
            }, TextureWrapMode.Clamp);
        }

        /// <summary>Silhueta de tentáculo para passar devagar atrás do vidro (recorte).</summary>
        public static Texture2D TentacleShadow()
        {
            return Make("TentacleShadow", 128, 256, (x, y) =>
            {
                float u = x / 128f, v = y / 256f;
                float cx = 0.5f + 0.25f * Mathf.Sin(v * 5f) * v;
                float w = 0.22f * (1f - v * 0.85f);
                bool on = Mathf.Abs(u - cx) < w;
                return on ? new Color(0.02f, 0.035f, 0.03f, 1f) : new Color(0f, 0f, 0f, 0f);
            }, TextureWrapMode.Clamp, alpha: true);
        }

        /// <summary>Riscos de reflexo de vidro (recorte): o resto é transparente, dá para ver através.</summary>
        public static Texture2D GlassStreaks()
        {
            return Make("GlassStreaks", 128, 128, (x, y) =>
            {
                float d = Mathf.Repeat((x + y * 0.6f) / 128f, 1f);
                bool on = Mathf.Abs(d - 0.3f) < 0.012f || Mathf.Abs(d - 0.36f) < 0.005f || Mathf.Abs(d - 0.78f) < 0.008f;
                return on ? new Color(0.75f, 0.88f, 0.95f, 1f) : new Color(0f, 0f, 0f, 0f);
            }, TextureWrapMode.Repeat, alpha: true);
        }

        /// <summary>Vidro rachado (recorte): raios saindo de um ponto de impacto.</summary>
        public static Texture2D GlassCrack()
        {
            return Make("GlassCrack", 256, 256, (x, y) =>
            {
                float u = x / 256f - 0.45f, v = y / 256f - 0.55f;
                float r = Mathf.Sqrt(u * u + v * v);
                float a = Mathf.Atan2(v, u);
                bool on = false;
                for (int i = 0; i < 9; i++)
                {
                    float ang = i * 0.7f + 0.3f * Mathf.Sin(i * 3f);
                    float da = Mathf.DeltaAngle(a * Mathf.Rad2Deg, ang * Mathf.Rad2Deg) * Mathf.Deg2Rad;
                    if (Mathf.Abs(da) * r < 0.004f + 0.002f * N(r * 30f, i) && r < 0.45f + 0.05f * (i % 3))
                    {
                        on = true;
                    }
                }
                foreach (float ring in new[] { 0.06f, 0.15f })
                {
                    if (Mathf.Abs(r - ring - 0.02f * Mathf.Sin(a * 5f)) < 0.004f)
                    {
                        on = true;
                    }
                }
                return on ? new Color(0.85f, 0.95f, 0.95f, 1f) : new Color(0f, 0f, 0f, 0f);
            }, TextureWrapMode.Clamp, alpha: true);
        }

        /// <summary>Fuligem de explosão/tiros na parede (recorte): mancha escura irregular com respingos.</summary>
        public static Texture2D Soot()
        {
            return Make("Soot", 256, 256, (x, y) =>
            {
                float u = x / 256f - 0.5f, v = y / 256f - 0.5f;
                float r = Mathf.Sqrt(u * u + v * v);
                float n = N(u * 8f + 3f, v * 8f + 3f);
                float cover = 0.42f - r + (n - 0.5f) * 0.35f;
                bool spray = N(u * 60f, v * 60f) > 0.8f && r < 0.48f;
                bool on = cover > 0f || spray;
                var c = new Color(0.03f, 0.025f, 0.02f) * (0.6f + 0.4f * n);
                c.a = on ? 1f : 0f;
                return c;
            }, TextureWrapMode.Clamp, alpha: true);
        }

        /// <summary>Frente de rack de computador antigo: linhas de leds âmbar e verdes num painel escuro (brilha).</summary>
        public static Texture2D RackLeds()
        {
            return Make("RackLeds", 64, 128, (x, y) =>
            {
                var c = new Color(0.06f, 0.05f, 0.04f);
                int row = y / 8, col = x / 6;
                var rng = new System.Random(row * 31 + col * 7 + 3);
                if (y % 8 >= 3 && y % 8 <= 5 && x % 6 >= 2 && x % 6 <= 4 && rng.NextDouble() < 0.55)
                {
                    c = rng.NextDouble() < 0.75 ? new Color(1f, 0.6f, 0.15f) : new Color(0.35f, 1f, 0.35f);
                }
                if (y % 32 < 1)
                {
                    c = new Color(0.25f, 0.22f, 0.18f);
                }
                return c;
            });
        }

        /// <summary>Pôster da Company (três barras, faixas de texto).</summary>
        public static Texture2D Poster(int variant)
        {
            return Make("Poster" + variant, 96, 128, (x, y) =>
            {
                float u = x / 96f, v = y / 128f;
                var bg = variant % 2 == 0 ? new Color(0.82f, 0.78f, 0.66f) : new Color(0.62f, 0.2f, 0.12f);
                var ink = variant % 2 == 0 ? new Color(0.15f, 0.12f, 0.1f) : new Color(0.9f, 0.85f, 0.7f);
                var c = bg;
                // logo: três barras subindo
                for (int i = 0; i < 3; i++)
                {
                    float bx = 0.32f + i * 0.13f;
                    if (u > bx && u < bx + 0.09f && v > 0.62f && v < 0.7f + i * 0.06f)
                    {
                        c = ink;
                    }
                }
                // "texto"
                if (v > 0.2f && v < 0.5f && u > 0.12f && u < 0.88f && (int)(v * 40f) % 3 == 0 && N(u * 18f, v * 9f) > 0.3f)
                {
                    c = ink;
                }
                if (v > 0.52f && v < 0.57f && u > 0.12f && u < 0.88f)
                {
                    c = ink;
                }
                float edge = Mathf.Min(Mathf.Min(u, 1f - u), Mathf.Min(v, 1f - v));
                if (edge < 0.04f)
                {
                    c *= 0.8f;
                }
                return c * (0.85f + 0.15f * N(x * 0.3f, y * 0.3f));
            }, TextureWrapMode.Clamp);
        }

        /// <summary>Mostrador analógico (manômetro, monitor de exposição, relógio): fundo claro, marcas, ponteiro.</summary>
        public static Texture2D Dial(int variant)
        {
            return Make("Dial" + variant, 64, 64, (x, y) =>
            {
                float u = x / 64f - 0.5f, v = y / 64f - 0.5f;
                float r = Mathf.Sqrt(u * u + v * v);
                if (r > 0.48f)
                {
                    return new Color(0.15f, 0.15f, 0.15f);
                }
                var c = new Color(0.88f, 0.86f, 0.78f);
                float a = Mathf.Atan2(v, u) * Mathf.Rad2Deg;
                int ticks = variant == 2 ? 12 : 10;
                if (r > 0.36f && r < 0.44f && Mathf.Abs(Mathf.Repeat(a, 360f / ticks) - 180f / ticks) > 180f / ticks - 2.5f)
                {
                    c = new Color(0.1f, 0.1f, 0.1f);
                }
                if (variant != 2 && r > 0.3f && r < 0.44f && a > -60f && a < -20f)
                {
                    c = new Color(0.75f, 0.15f, 0.1f);
                }
                // ponteiro(s)
                float pa = variant == 0 ? 120f : variant == 1 ? 35f : 75f;
                var dir = new Vector2(Mathf.Cos(pa * Mathf.Deg2Rad), Mathf.Sin(pa * Mathf.Deg2Rad));
                float along = u * dir.x + v * dir.y, across = Mathf.Abs(-u * dir.y + v * dir.x);
                if (along > 0f && along < 0.38f && across < 0.018f)
                {
                    c = new Color(0.08f, 0.08f, 0.08f);
                }
                if (variant == 2)
                {
                    var d2 = new Vector2(Mathf.Cos(-30f * Mathf.Deg2Rad), Mathf.Sin(-30f * Mathf.Deg2Rad));
                    float al2 = u * d2.x + v * d2.y, ac2 = Mathf.Abs(-u * d2.y + v * d2.x);
                    if (al2 > 0f && al2 < 0.26f && ac2 < 0.025f)
                    {
                        c = new Color(0.08f, 0.08f, 0.08f);
                    }
                }
                return c;
            }, TextureWrapMode.Clamp);
        }

        /// <summary>Água caindo do chuveiro (recorte): fios verticais finos.</summary>
        public static Texture2D Water()
        {
            return Make("Water", 64, 128, (x, y) =>
            {
                float n = N(x * 0.9f, y * 0.04f);
                bool on = x % 5 == 0 && n > 0.45f;
                return on ? new Color(0.8f, 0.9f, 0.95f, 1f) : new Color(0f, 0f, 0f, 0f);
            }, TextureWrapMode.Repeat, alpha: true);
        }

        /// <summary>Tela de estática (TV ligada sem sinal): granulado cinza fixo.</summary>
        public static Texture2D Static()
        {
            return Make("Static", 96, 72, (x, y) =>
            {
                var rng = new System.Random(x * 7919 + y * 104729);
                float g = 0.25f + 0.55f * (float)rng.NextDouble();
                if (y % 3 == 0)
                {
                    g *= 0.75f;
                }
                return new Color(g, g, g * 1.05f);
            }, TextureWrapMode.Clamp);
        }

        /// <summary>Folha de planta alienígena (recorte): folha comprida com nervura clara e borda escura.</summary>
        public static Texture2D Leaf(int variant)
        {
            return Make("Leaf" + variant, 64, 128, (x, y) =>
            {
                float u = x / 64f - 0.5f, v = y / 128f;
                float w = 0.45f * Mathf.Sin(v * Mathf.PI) * (variant == 1 ? 0.6f : 1f);
                if (Mathf.Abs(u) > w)
                {
                    return new Color(0f, 0f, 0f, 0f);
                }
                var baseC = variant == 0 ? new Color(0.12f, 0.4f, 0.16f) : variant == 1 ? new Color(0.35f, 0.12f, 0.3f) : new Color(0.1f, 0.35f, 0.32f);
                var c = baseC * (0.7f + 0.3f * N(x * 0.2f, y * 0.1f));
                if (Mathf.Abs(u) < 0.025f || Mathf.Abs(Mathf.Repeat(v * 8f + Mathf.Abs(u) * 6f, 1f) - 0.5f) < 0.04f)
                {
                    c = Color.Lerp(c, new Color(0.5f, 0.95f, 0.8f), 0.55f);
                }
                c.a = 1f;
                return c;
            }, TextureWrapMode.Clamp, alpha: true);
        }
        /// <summary>Placa acústica de forro (repete a cada 0,6 m): fibra off-white pontilhada com fissuras curtas.</summary>
        public static Texture2D CeilingTile()
        {
            return Make("CeilingTile", 128, 128, (x, y) =>
            {
                var c = new Color(0.86f, 0.85f, 0.8f) * (0.94f + 0.06f * N(x * 0.03f, y * 0.03f));
                // poros e fissuras da fibra mineral
                float pore = N(x * 0.9f + 3.1f, y * 0.9f + 7.7f);
                if (pore > 0.74f)
                {
                    c *= 0.62f;
                }
                float fiss = Mathf.Abs(N(x * 0.12f, y * 0.45f) - 0.5f);
                if (fiss < 0.012f)
                {
                    c *= 0.75f;
                }
                // borda chanfrada da placa (meia-luz junto do perfil)
                int e = Mathf.Min(Mathf.Min(x, 127 - x), Mathf.Min(y, 127 - y));
                if (e < 3)
                {
                    c *= 0.82f + e * 0.05f;
                }
                return c;
            });
        }
    }
}

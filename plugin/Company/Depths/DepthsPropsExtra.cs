using UnityEngine;
using Faces = BowserMod.Company.FacilityKit.Faces;
using Random = System.Random;

namespace BowserMod.Company
{
    /// <summary>
    /// Os props das listas de "modular assets" das imagens de referência que ainda faltavam: armário de traje de
    /// proteção, caixas etiquetadas, quiosque de terminal, cano de refrigeração com válvula, armário de energia, duto
    /// com cotovelo, painel de proteção térmica, feixe de cabos, plataforma com degraus, cápsula de descanso, porta de
    /// instalação, entulho, tela de corpo (sinais vitais).
    /// </summary>
    internal partial class DepthsManager
    {
        private Material screenBody, yellowSuit;

        private void ExtraMaterials()
        {
            screenBody = kit.GlowTex("ScreenBody", ScreenTex.Get(ScreenTex.Kind.Body, 1), 0.9f);
            yellowSuit = kit.TexMat("TexHazmat", "Tarp", new Color(0.95f, 0.8f, 0.2f), new Vector2(0.8f, 0.8f), "Tarp");
        }

        /// <summary>Armário aberto com dois trajes de proteção amarelos pendurados e as botas embaixo.</summary>
        private bool HazmatLocker(FacilityKit k, DepthsNode n, int d, float half, float u)
        {
            half = Wd(d, half);
            if (!OffDoor(n, d, u, 0.9f) || !Claim(S(d, u - 0.95f, 0f, half - 1.6f), S(d, u + 0.95f, 0f, half)))
            {
                return false;
            }
            var inward = -DirVec(d);
            float vf = half - 0.75f;
            // trajes = a malha real do funcionário tingida de amarelo, um pouco murcha (achatada) e pendurada em cabides;
            // o armário cresce para caber o traje inteiro (antes eram caixas sem proporção)
            bool real = EnsureBody();
            float suitScale = 0.95f;
            float suitH = real ? bodyHeight * suitScale : 2.2f;
            float feetY = 0.16f, barY = feetY + suitH + 0.12f, H = barY + 0.3f;
            k.Box(steel, S(d, u - 0.9f, 0f, half - 0.06f), S(d, u + 0.9f, H, half));
            k.Box(steel, S(d, u - 0.9f, 0f, vf), S(d, u - 0.84f, H, half));
            k.Box(steel, S(d, u + 0.84f, 0f, vf), S(d, u + 0.9f, H, half));
            k.Box(steel, S(d, u - 0.9f, H - 0.1f, vf), S(d, u + 0.9f, H, half));
            k.Box(steel, S(d, u - 0.9f, 0f, vf), S(d, u + 0.9f, 0.1f, half));
            // varão com 2 suportes
            var barA = S(d, u - 0.84f, barY, half - 0.38f);
            var barB = S(d, u + 0.84f, barY, half - 0.38f);
            k.Cylinder(steel, barA, barB, 0.018f, 8, caps: true);
            foreach (float du in new[] { -0.4f, 0.4f })
            {
                float uu = u + du;
                // cabide: gancho no varão, haste e o arco dos ombros
                var hook = S(d, uu, barY, half - 0.38f);
                k.Cylinder(steel, hook + Vector3.up * 0.03f, hook - Vector3.up * 0.1f, 0.008f, 6);
                var sl = S(d, uu - 0.22f, barY - 0.14f, half - 0.38f);
                var sr = S(d, uu + 0.22f, barY - 0.14f, half - 0.38f);
                k.Cylinder(steel, hook - Vector3.up * 0.1f, sl, 0.01f, 6);
                k.Cylinder(steel, hook - Vector3.up * 0.1f, sr, 0.01f, 6);
                k.Cylinder(steel, sl, sr, 0.01f, 6);
                if (real)
                {
                    float sx = Mathf.Min(suitScale, 0.74f / Mathf.Max(0.3f, bodyWidth));
                    var go = new GameObject("BowserMod.HazmatSuit");
                    go.transform.SetParent(k.Root, false);
                    go.transform.localPosition = S(d, uu, feetY, half - 0.38f);
                    go.transform.localRotation = Quaternion.LookRotation(inward) * Quaternion.Euler(0f, du < 0 ? 4f : -6f, du < 0 ? 1.5f : -1f);
                    go.transform.localScale = new Vector3(sx, suitScale, suitScale * 0.62f);
                    go.AddComponent<MeshFilter>().sharedMesh = bodyMesh;
                    var r = go.AddComponent<MeshRenderer>();
                    r.sharedMaterials = bodyMaterialsHazmat;
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                }
                // botas de borracha no chão do armário, embaixo de cada traje
                foreach (float s in new[] { -0.1f, 0.1f })
                {
                    k.Box(rubber, S(d, uu + s - 0.06f, 0.1f, half - 0.5f), S(d, uu + s + 0.06f, 0.36f, half - 0.36f));
                    k.Box(rubber, S(d, uu + s - 0.065f, 0.1f, half - 0.62f), S(d, uu + s + 0.065f, 0.18f, half - 0.36f));
                }
            }
            // gancho lateral com uma máscara de filtro pendurada e o aviso
            var maskHook = S(d, u + 0.8f, 1.7f, half - 0.3f);
            k.Cylinder(rubber, maskHook + Vector3.up * 0.0f, maskHook - Vector3.up * 0.18f, 0.08f, 12, caps: true);
            k.Cylinder(obsGlass, maskHook - Vector3.up * 0.06f - DirVec(d) * 0.075f, maskHook - Vector3.up * 0.06f - DirVec(d) * 0.085f, 0.05f, 10, caps: true);
            k.Label("HAZMAT", S(d, u, H - 0.2f, vf - 0.01f), inward, 0.9f, Yellow, 2000 + (int)(u * 10));
            k.Collider(S(d, u - 0.9f, 0f, vf), S(d, u + 0.9f, H, half));
            return true;
        }

        /// <summary>Caixa de madeira/aço etiquetada (registros de experimento, propriedade da Company).</summary>
        private bool LabeledCrate(FacilityKit k, Vector3 c, int f, Random rng)
        {
            var fwd = DirVec(f);
            var r = Vector3.Cross(Vector3.up, fwd);
            if (!Claim(c - V(1.3f, 0f, 1.3f), c + V(1.3f, 0f, 1.3f)))
            {
                return false;
            }
            var wood = kit.Mat("RoughWood", new Color(0.45f, 0.35f, 0.25f));
            var a = c - r * 0.9f - fwd * 0.6f;
            var b = c + r * 0.9f + fwd * 0.6f + Vector3.up * 1.1f;
            k.Solid(wood, Vector3.Min(a, b), Vector3.Max(a, b));
            foreach (float s in new[] { -0.82f, 0.82f })
            {
                k.Box(steel, Vector3.Min(c + r * s - r * 0.06f - fwd * 0.61f, c + r * s + r * 0.06f + fwd * 0.61f + Vector3.up * 1.11f),
                    Vector3.Max(c + r * s - r * 0.06f - fwd * 0.61f, c + r * s + r * 0.06f + fwd * 0.61f + Vector3.up * 1.11f));
            }
            string[] labels = { "EXP-037 RECORDS", "COMPANY", "SEALED", "EXP-112", "ARCHIVE A-SEC" };
            k.Label(labels[rng.Next(labels.Length)], c + fwd * 0.605f + Vector3.up * 0.65f, fwd, 1.4f, Ink, rng.Next(1, 9999));
            k.Box(hazard, c - r * 0.75f + fwd * 0.6f + Vector3.up * 0.12f, c + r * 0.75f + fwd * 0.605f + Vector3.up * 0.25f);
            return true;
        }

        /// <summary>Quiosque de terminal de pé (tela âmbar na cabeça, teclado na frente), o "data terminal"/"control kiosk".</summary>
        private bool Kiosk(FacilityKit k, Vector3 c, int f, Random rng)
        {
            var fwd = DirVec(f);
            var r = Vector3.Cross(Vector3.up, fwd);
            if (!Claim(c - V(0.9f, 0f, 0.9f), c + V(0.9f, 0f, 0.9f)))
            {
                return false;
            }
            // tudo em caixas alinhadas ao quiosque (u = lado, v = para a frente): a tela fica colada na cabeça
            Vector3 P(float u, float y, float v) => c + r * u + Vector3.up * y + fwd * v;
            void B(Material m, float u0, float y0, float v0, float u1, float y1, float v1) =>
                k.Box(m, Vector3.Min(P(u0, y0, v0), P(u1, y1, v1)), Vector3.Max(P(u0, y0, v0), P(u1, y1, v1)));
            B(steel, -0.32f, 0f, -0.25f, 0.32f, 1.0f, 0.2f);
            B(yellow, -0.36f, 0f, -0.29f, 0.36f, 0.08f, 0.24f);
            B(deskMetal, -0.38f, 1.0f, -0.25f, 0.38f, 1.06f, 0.36f);
            B(black, -0.3f, 1.06f, 0.0f, 0.3f, 1.08f, 0.3f);
            B(deskMetal, -0.4f, 1.06f, -0.28f, 0.4f, 1.78f, -0.02f);
            B(steel, -0.42f, 1.78f, -0.3f, 0.42f, 1.84f, 0f);
            k.Quad(screens[4 % screens.Length], P(0f, 1.44f, -0.015f), fwd, 0.62f, 0.5f);
            B(ledRed, 0.28f, 1.1f, 0.25f, 0.33f, 1.13f, 0.3f);
            k.Collider(Vector3.Min(P(-0.4f, 0f, -0.3f), P(0.4f, 1.84f, 0.36f)), Vector3.Max(P(-0.4f, 0f, -0.3f), P(0.4f, 1.84f, 0.36f)));
            return true;
        }

        /// <summary>Cano de refrigeração isolado descendo pela parede, com a válvula de volante vermelha.</summary>
        private bool CoolantValve(FacilityKit k, DepthsNode n, int d, float half, float u)
        {
            half = Wd(d, half);
            if (!OffDoor(n, d, u, 0.8f) || !Claim(S(d, u - 0.8f, 0f, half - 1.4f), S(d, u + 0.8f, 0f, half)))
            {
                return false;
            }
            var inward = -DirVec(d);
            var top = S(d, u, 7f, half - 0.4f);
            var bot = S(d, u, 0.5f, half - 0.4f);
            k.Cylinder(yellowPipe, bot, top, 0.24f, 14);
            k.Cylinder(steel, bot + Vector3.down * 0.5f, bot, 0.3f, 14, caps: true);
            for (int i = 0; i < 4; i++)
            {
                var p = bot + Vector3.up * (0.6f + i * 1.5f);
                k.Cylinder(steel, p, p + Vector3.up * 0.08f, 0.28f, 14);
            }
            var v = bot + Vector3.up * 1.2f;
            k.Cylinder(steel, v, v + inward * 0.4f, 0.08f, 8, caps: true);
            var wheel = v + inward * 0.42f;
            k.Cylinder(redBody, wheel, wheel + inward * 0.05f, 0.28f, 16);
            for (int i = 0; i < 3; i++)
            {
                float a = i * Mathf.PI / 3f;
                var t = Vector3.Cross(Vector3.up, inward);
                k.Beam(redBody, wheel + (t * Mathf.Cos(a) + Vector3.up * Mathf.Sin(a)) * 0.27f, wheel - (t * Mathf.Cos(a) + Vector3.up * Mathf.Sin(a)) * 0.27f, 0.04f);
            }
            return true;
        }

        /// <summary>Armário de energia de pé, com o raio de alta tensão e luzes.</summary>
        private bool PowerCabinet(FacilityKit k, DepthsNode n, int d, float half, float u)
        {
            half = Wd(d, half);
            if (!OffDoor(n, d, u, 0.6f) || !Claim(S(d, u - 0.65f, 0f, half - 1.5f), S(d, u + 0.65f, 0f, half)))
            {
                return false;
            }
            var inward = -DirVec(d);
            k.Solid(steel, S(d, u - 0.55f, 0f, half - 0.7f), S(d, u + 0.55f, 2.3f, half));
            k.Box(steel, S(d, u - 0.5f, 0.1f, half - 0.72f), S(d, u - 0.02f, 2.2f, half - 0.7f));
            k.Box(steel, S(d, u + 0.02f, 0.1f, half - 0.72f), S(d, u + 0.5f, 2.2f, half - 0.7f));
            Sign(k, S(d, u, 1.7f, half - 0.72f), inward, signRad, 0.42f);
            for (int i = 0; i < 3; i++)
            {
                k.Box(i == 0 ? screenGreen : ledRed, S(d, u - 0.3f + i * 0.2f, 2.0f, half - 0.725f), S(d, u - 0.24f + i * 0.2f, 2.06f, half - 0.72f));
            }
            return true;
        }

        /// <summary>Duto de exaustão com cotovelo: sobe, faz a curva e entra na parede.</summary>
        private void DuctElbow(FacilityKit k, Vector3 bottom, Vector3 toWall, float height, float r)
        {
            var bend = bottom + Vector3.up * height;
            k.Cylinder(rusty, bottom, bend, r, 16);
            k.Cylinder(steel, bend - Vector3.up * r * 0.2f, bend + Vector3.up * r * 0.9f, r * 1.08f, 16, caps: true);
            k.Cylinder(rusty, bend + Vector3.up * r * 0.4f, bend + Vector3.up * r * 0.4f + toWall * 4f, r, 16);
            foreach (float t in new[] { 0.3f, 0.65f })
            {
                k.Cylinder(steel, bottom + Vector3.up * height * t, bottom + Vector3.up * (height * t + 0.12f), r * 1.06f, 16);
            }
        }

        /// <summary>Painel de proteção térmica (chapa com aletas) ao lado da fornalha.</summary>
        private void HeatShield(FacilityKit k, Vector3 floor, Vector3 facing, float width, float height)
        {
            var r = Vector3.Cross(Vector3.up, facing);
            var a = floor - r * (width / 2f);
            var b = floor + r * (width / 2f) + facing * 0.15f + Vector3.up * height;
            k.Solid(rusty, Vector3.Min(a, b), Vector3.Max(a, b));
            for (float x = -width / 2f + 0.15f; x < width / 2f; x += 0.3f)
            {
                var p = floor + r * x + facing * 0.15f;
                k.Box(steel, p - r * 0.03f + Vector3.up * 0.2f, p + r * 0.03f + facing * 0.08f + Vector3.up * (height - 0.2f));
            }
            k.Box(hazard, floor - r * (width / 2f) + facing * 0.151f, floor + r * (width / 2f) + facing * 0.155f + Vector3.up * 0.4f);
        }

        /// <summary>Feixe de cabos grossos correndo de a até b (no teto ou na parede).</summary>
        private void CableBundle(FacilityKit k, Vector3 a, Vector3 b)
        {
            var d = (b - a).normalized;
            var side = Vector3.Cross(Vector3.up, d);
            if (side.sqrMagnitude < 0.01f)
            {
                side = Vector3.right;
            }
            side.Normalize();
            for (int i = 0; i < 5; i++)
            {
                var off = side * ((i - 2) * 0.11f) + Vector3.up * ((i % 2) * 0.08f);
                k.Cylinder(rubber, a + off, b + off, 0.05f + (i % 3) * 0.01f, 6);
            }
            float len = (b - a).magnitude;
            for (float t = 1.5f; t < len; t += 3f)
            {
                var p = a + d * t;
                k.Box(steel, p - side * 0.35f - d * 0.03f + Vector3.up * 0.1f, p + side * 0.35f + d * 0.03f + Vector3.up * 0.16f);
            }
        }

        /// <summary>Plataforma elevada com degraus de frente e corrimão em volta (o deck dos consoles do reator).</summary>
        private void Deck(FacilityKit k, Vector3 c, int f, float w, float dpt, float h)
        {
            var fwd = DirVec(f);
            var r = Vector3.Cross(Vector3.up, fwd);
            var a = c - r * (w / 2f) - fwd * (dpt / 2f);
            var b = c + r * (w / 2f) + fwd * (dpt / 2f);
            k.Box(steel, Vector3.Min(a, b), Vector3.Max(a, b) + Vector3.up * (h - 0.08f));
            k.Box(grate, Vector3.Min(a, b) + Vector3.up * (h - 0.08f), Vector3.Max(a, b) + Vector3.up * h);
            k.Collider(Vector3.Min(a, b), Vector3.Max(a, b) + Vector3.up * h, k.GrateTag);
            // degraus na frente (do lado "fwd"), no meio
            int steps = Mathf.CeilToInt(h / 0.25f);
            for (int i = 0; i < steps; i++)
            {
                float y = h - (i + 1) * (h / steps);
                var p0 = c + fwd * (dpt / 2f + i * 0.35f) - r * 1.0f;
                var p1 = c + fwd * (dpt / 2f + (i + 1) * 0.35f) + r * 1.0f + Vector3.up * (y + h / steps);
                k.Box(grate, Vector3.Min(p0 + Vector3.up * y, p1), Vector3.Max(p0 + Vector3.up * y, p1));
                k.Collider(Vector3.Min(p0, p1), Vector3.Max(p0, p1), k.GrateTag);
            }
            // corrimão nos lados e atrás (a frente tem a escada no meio)
            var y0 = Vector3.up * h;
            Railing(k, a + y0, a + fwd * dpt + y0);
            Railing(k, b - fwd * dpt + y0, b + y0);
            Railing(k, a + y0, a + r * w + y0);
            Railing(k, a + fwd * dpt + y0, c + fwd * (dpt / 2f) - r * 1.1f + y0);
            Railing(k, c + fwd * (dpt / 2f) + r * 1.1f + y0, b + y0);
        }

        /// <summary>Cápsula de descanso individual (cama embutida com luzinha), encostada na parede d.</summary>
        private bool RestPod(FacilityKit k, DepthsNode n, int d, float half, float u, float y)
        {
            half = Wd(d, half);
            if (!OffDoor(n, d, u, 1.3f) || (y < 0.1f && !Claim(S(d, u - 1.3f, 0f, half - 2.4f), S(d, u + 1.3f, 0f, half))))
            {
                return false;
            }
            var inward = -DirVec(d);
            k.Solid(ceramic, S(d, u - 1.2f, y, half - 1.3f), S(d, u + 1.2f, y + 0.15f, half));
            k.Box(ceramic, S(d, u - 1.2f, y + 1.15f, half - 1.3f), S(d, u + 1.2f, y + 1.3f, half));
            k.Box(ceramic, S(d, u - 1.2f, y + 0.15f, half - 1.3f), S(d, u - 1.1f, y + 1.15f, half));
            k.Box(ceramic, S(d, u + 1.1f, y + 0.15f, half - 1.3f), S(d, u + 1.2f, y + 1.15f, half));
            k.Box(tarp, S(d, u - 1.05f, y + 0.15f, half - 1.2f), S(d, u + 1.05f, y + 0.32f, half - 0.05f));
            k.Box(yellowSuit, S(d, u - 1.0f, y + 0.32f, half - 1.15f), S(d, u + 0.4f, y + 0.4f, half - 0.1f));
            k.Box(tube, S(d, u - 0.2f, y + 1.1f, half - 0.4f), S(d, u + 0.2f, y + 1.15f, half - 0.2f));
            k.Point(S(d, u, y + 0.9f, half - 0.6f), new Color(1f, 0.85f, 0.6f), 10f, 2f, false);
            return true;
        }

        /// <summary>Porta de instalação na parede (folha de aço com visor e luz vermelha em cima), só decoração.</summary>
        private bool FacilityDoor(FacilityKit k, DepthsNode n, int d, float half, float u)
        {
            half = Wd(d, half);
            if (!OffDoor(n, d, u, 1.1f) || !Claim(S(d, u - 1.1f, 0f, half - 1.4f), S(d, u + 1.1f, 0f, half)))
            {
                return false;
            }
            FlatCellDoor(k, d, half, u, 0f, $"L-{(int)Mathf.Abs(u * 7) % 90 + 10}", 2100 + (int)(u * 13));
            return true;
        }

        /// <summary>Entulho: pedaços de concreto e chapa no chão (do corredor da referência 4).</summary>
        private void Rubble(FacilityKit k, Vector3 c, Random rng)
        {
            for (int i = 0; i < 7; i++)
            {
                var p = c + V((float)(rng.NextDouble() - 0.5) * 1.6f, 0.08f, (float)(rng.NextDouble() - 0.5) * 1.6f);
                var size = V(0.2f + (float)rng.NextDouble() * 0.5f, 0.12f + (float)rng.NextDouble() * 0.25f, 0.2f + (float)rng.NextDouble() * 0.45f);
                k.RotBox(i % 3 == 0 ? corrugated : darkConcrete, p, Quaternion.Euler((float)rng.NextDouble() * 30f, rng.Next(360), (float)rng.NextDouble() * 30f), size);
            }
        }
    }
}

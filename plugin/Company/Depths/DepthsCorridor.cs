using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Faces = BowserMod.Company.FacilityKit.Faces;
using Random = System.Random;

namespace BowserMod.Company
{
    /// <summary>
    /// Corredor padrão (referência 4) entre dois módulos: celas lacradas dos dois lados, às vezes uma janela grande de
    /// observação com um console embaixo, passarelas com corrimão amarelo dos dois lados, canos e calha de cabos no
    /// teto, luz fria e lâmpadas vermelhas. Quadro: z = 0 na parede da sala A até L na parede da sala B, x = através.
    /// </summary>
    internal partial class DepthsManager
    {
        /// <summary>Janela de observação na altura dos olhos do funcionário (uns 2,2 m).</summary>
        private const float WindowY0 = 1.5f, WindowY1 = 3.2f;

        private struct Opening
        {
            public float Z, Half, Y0, Y1;
        }

        private void BuildCorridor(DepthsEdge e, Random rng)
        {
            SetRoom(null, 0f);
            float ha = e.A.HalfAt(e.Dir), hb = e.B.HalfAt((e.Dir + 2) % 4);
            float start = ha > 0f ? ha + Wall : 0f;
            float end = Spacing - (hb > 0f ? hb + Wall : 0f);
            float L = end - start;
            if (L < 2f)
            {
                return;
            }
            keepClear.Clear();
            if (e.Narrow || e.Bent)
            {
                BuildServiceCorridor(e, start, L, rng);
                return;
            }
            var dir = DirVec(e.Dir);
            string name = $"Corridor{e.A.Sector}{e.B.Sector}";
            // o corredor largo fica alinhado com as portas (que agora nem sempre estão no meio da parede)
            var k = Begin(name, NodeLocal(e.A) + dir * start + Vector3.Cross(Vector3.up, dir) * e.WA, Quaternion.LookRotation(dir));

            // posições das portas das celas, centradas no corredor
            const float slot = 4.6f;
            int count = Mathf.Max(0, Mathf.FloorToInt((L - 2.6f) / slot));
            float first = (L - count * slot) / 2f + slot / 2f;
            int windowSlot = count >= 2 && rng.NextDouble() < 0.7 ? rng.Next(0, count) : -1;
            float windowSide = rng.NextDouble() < 0.5 ? -1f : 1f;
            int number = 1;

            foreach (float s in new[] { -1f, 1f })
            {
                var openings = new List<Opening>();
                for (int i = 0; i < count; i++)
                {
                    float zc = first + i * slot;
                    // a frente de cada porta de cela e janela fica livre (coisas nasciam na frente das portas)
                    Keep(V(s * CorHalf, 0f, zc - 1.6f), V(s * (CorHalf - 2.2f), 0f, zc + 1.6f));
                    if (i == windowSlot && s == windowSide)
                    {
                        openings.Add(new Opening { Z = zc, Half = 1.5f, Y0 = WindowY0, Y1 = WindowY1 });
                        ObservationWindow(k, s, zc, rng);
                    }
                    else if (rng.NextDouble() < 0.7)
                    {
                        openings.Add(new Opening { Z = zc, Half = CellDoorHalf, Y0 = 0f, Y1 = CellDoorTop });
                        CellDoor(k, s, zc, $"{e.B.Sector}-{number++:00}", 1000 + e.Index * 40 + number);
                        float x0 = s * (CorHalf + Wall), x1 = s * (CorHalf + Wall + 3.6f);
                        k.Box(cellConcrete, V(x0, 0f, zc - 1.9f), V(x1, 3.9f, zc + 1.9f), Faces.All & ~(s > 0f ? Faces.NX : Faces.PX), inward: true);
                    }
                }
                SideWallZ(k, s, L, openings);
            }

            // chão: grade no meio, concreto junto às paredes, linhas pintadas
            Floor(k, -CorHalf, CorHalf, 0f, L);
            k.Box(darkConcrete, V(-CorHalf, -0.3f, 0f), V(-2.6f, 0.003f, L), Faces.PY | Faces.PX);
            k.Box(darkConcrete, V(2.6f, -0.3f, 0f), V(CorHalf, 0.003f, L), Faces.PY | Faces.NX);
            foreach (float x in new[] { -1.6f, 1.6f })
            {
                k.Box(paint, V(x - 0.035f, 0.002f, 0.4f), V(x + 0.035f, 0.007f, L - 0.4f), Faces.PY);
            }

            // pilares entre as portas, lâmpadas vermelhas
            int pil = 0;
            for (int j = 0; j <= count; j++)
            {
                float z = first - slot / 2f + j * slot;
                if (z < 0.4f || z > L - 0.4f)
                {
                    continue;
                }
                foreach (float s in new[] { -1f, 1f })
                {
                    k.Solid(steel, V(s * (CorHalf - 0.25f), 0f, z - 0.2f), V(s * CorHalf, CatwalkY - 0.25f, z + 0.2f));
                    k.Beam(steel, V(s * CorHalf, CatwalkY - 1.1f, z), V(s * (CorHalf - 1.4f), CatwalkY - 0.25f, z), 0.1f);
                    if ((j + (s > 0f ? 0 : 1)) % 2 == 0)
                    {
                        RedLamp(k, V(s * (CorHalf - 0.25f), 3.4f, z), V(-s, 0f, 0f));
                    }
                }
                if (pil++ % 2 == 1)
                {
                    float s = pil % 4 == 0 ? 1f : -1f;
                    k.Point(V(s * 3.0f, 3.4f, z), Red, RedCandela, 7f, false);
                }
            }

            // passarelas dos dois lados
            foreach (float s in new[] { -1f, 1f })
            {
                float xi = s * (CorHalf - 1.6f), xo = s * CorHalf;
                Walkway(k, Mathf.Min(xi, xo), Mathf.Max(xi, xo), 0f, L, CatwalkY);
                Railing(k, V(xi, CatwalkY, 0.05f), V(xi, CatwalkY, L - 0.05f));
            }

            // teto, canos, calha de cabos e luminárias
            k.Solid(darkConcrete, V(-CorHalf - Wall, CorTop, 0f), V(CorHalf + Wall, CorTop + Wall, L));
            k.Cylinder(rusty, V(1.9f, CorTop - 1.0f, 0f), V(1.9f, CorTop - 1.0f, L), 0.26f, 12);
            k.Cylinder(yellowPipe, V(2.7f, CorTop - 0.8f, 0f), V(2.7f, CorTop - 0.8f, L), 0.15f, 10);
            float yt = CorTop - 0.9f;
            k.Box(steel, V(-2.9f, yt, 0f), V(-2.0f, yt + 0.05f, L));
            for (int c = 0; c < 3; c++)
            {
                k.Cylinder(rubber, V(-2.75f + c * 0.25f, yt + 0.09f, 0f), V(-2.75f + c * 0.25f, yt + 0.09f, L), 0.035f, 6);
            }
            int fixtures = Mathf.Max(1, Mathf.RoundToInt(L / 8f));
            for (int i = 0; i < fixtures; i++)
            {
                Fixture(k, V(0f, CorTop - 2.3f, (i + 0.5f) * L / fixtures), CorTop, alongX: false);
            }

            // entulho num canto às vezes (referência 4)
            if (rng.NextDouble() < 0.35)
            {
                float rz = 2f + (float)rng.NextDouble() * Mathf.Max(0.1f, L - 4f);
                Rubble(k, V((rng.NextDouble() < 0.5 ? -1f : 1f) * 2.9f, 0f, rz), rng);
            }
            // coisas largadas: carrinho, caixas, barreira
            var used = new List<float>();
            bool Free(float z) => z > 1.2f && z < L - 1.2f && used.All(u => Mathf.Abs(u - z) > 2.2f);
            for (int t = 0; t < 3; t++)
            {
                float z = (float)(rng.NextDouble() * L);
                if (!Free(z))
                {
                    continue;
                }
                used.Add(z);
                float s = rng.NextDouble() < 0.5 ? -1f : 1f;
                switch (rng.Next(4))
                {
                    case 3:
                        if (!Vanilla(k, rng.NextDouble() < 0.5 ? "AmpBox" : "MiscMachine1", rng.NextDouble() < 0.5 ? "AmpBox" : "MiscMachine1", V(s * 2.7f, 0f, z), s > 0f ? 3 : 1, 1.4f))
                        {
                            CrateStack(k, V(s * 2.9f, 0f, z), rng);
                        }
                        break;
                    case 0:
                        Cart(k, V(s * 2.9f, 0f, z));
                        break;
                    case 1:
                        CrateStack(k, V(s * 2.9f, 0f, z), rng);
                        break;
                    default:
                        Barrier(k, V(s * 2.6f, 0f, z), alongX: false);
                        break;
                }
            }

            End(k, name, L / 2f + 4f, V(0f, 3f, L / 2f));
        }

        /// <summary>Parede lateral (x = s·CorHalf) de 0 a L, com os vãos das portas e da janela.</summary>
        private void SideWallZ(FacilityKit k, float s, float L, List<Opening> openings)
        {
            float xa = s > 0f ? CorHalf : -CorHalf - Wall, xb = xa + Wall;
            float top = CorTop + Wall;
            float z = 0f;
            foreach (var o in openings.OrderBy(o => o.Z))
            {
                k.Solid(concrete, V(xa, -0.3f, z), V(xb, top, o.Z - o.Half));
                k.Solid(concrete, V(xa, o.Y1, o.Z - o.Half), V(xb, top, o.Z + o.Half));
                k.Solid(concrete, V(xa, -0.3f, o.Z - o.Half), V(xb, o.Y0, o.Z + o.Half));
                z = o.Z + o.Half;
            }
            k.Solid(concrete, V(xa, -0.3f, z), V(xb, top, L));
        }

        /// <summary>Porta de cela (do tamanho das portas do jogo), lacrada, com janelinha gradeada e o número.</summary>
        private void CellDoor(FacilityKit k, float s, float zc, string label, int seed)
        {
            const float wf = CorHalf, h = CellDoorHalf, top = CellDoorTop;
            k.Solid(steel, V(s * (wf - 0.12f), 0f, zc - h - 0.14f), V(s * wf, top + 0.14f, zc - h));
            k.Solid(steel, V(s * (wf - 0.12f), 0f, zc + h), V(s * wf, top + 0.14f, zc + h + 0.14f));
            k.Box(steel, V(s * (wf - 0.12f), top, zc - h), V(s * wf, top + 0.14f, zc + h));
            const float w0 = 2.0f, w1 = 2.4f;
            float a = s * (wf + 0.08f), b = s * (wf + 0.2f);
            k.Box(door, V(a, 0f, zc - h), V(b, w0, zc + h));
            k.Box(door, V(a, w1, zc - h), V(b, top, zc + h));
            k.Box(door, V(a, w0, zc - h), V(b, w1, zc - 0.22f));
            k.Box(door, V(a, w0, zc + 0.22f), V(b, w1, zc + h));
            for (int j = -1; j <= 1; j++)
            {
                k.Box(bars, V(s * (wf + 0.125f), w0, zc + 0.11f * j - 0.012f), V(s * (wf + 0.15f), w1, zc + 0.11f * j + 0.012f));
            }
            k.Collider(V(a, 0f, zc - h), V(b, top, zc + h));
            k.Label(label, V(s * (wf + 0.075f), 2.78f, zc), V(-s, 0f, 0f), 0.95f, Ink, seed);
            k.Box(hazard, V(s * (wf - 0.01f), 0.02f, zc + h + 0.2f), V(s * wf, 1.1f, zc + h + 0.5f));
            k.Box(steel, V(s * (wf - 0.1f), 1.5f, zc - h - 0.4f), V(s * wf, 1.85f, zc - h - 0.2f));
            k.Box(ledRed, V(s * (wf - 0.104f), 1.72f, zc - h - 0.33f), V(s * (wf - 0.1f), 1.78f, zc - h - 0.27f));
        }

        /// <summary>Janela grande para uma câmara (um tanque escuro, luz fraca) com um console embaixo, como na referência 4.</summary>
        private void ObservationWindow(FacilityKit k, float s, float zc, Random rng)
        {
            const float hw = 1.5f, y0 = WindowY0, y1 = WindowY1;
            float wf = CorHalf;
            // moldura saliente
            k.Box(steel, V(s * (wf - 0.1f), y0 - 0.15f, zc - hw - 0.15f), V(s * wf, y0, zc + hw + 0.15f));
            k.Box(steel, V(s * (wf - 0.1f), y1, zc - hw - 0.15f), V(s * wf, y1 + 0.15f, zc + hw + 0.15f));
            k.Box(steel, V(s * (wf - 0.1f), y0, zc - hw - 0.15f), V(s * wf, y1, zc - hw));
            k.Box(steel, V(s * (wf - 0.1f), y0, zc + hw), V(s * wf, y1, zc + hw + 0.15f));
            k.Collider(V(s * wf, y0, zc - hw), V(s * (wf + Wall), y1, zc + hw));
            // a câmara atrás
            float x0 = s * (wf + Wall), x1 = s * (wf + Wall + 4.4f);
            k.Box(cellConcrete, V(x0, -0.5f, zc - 2.3f), V(x1, 4.2f, zc + 2.3f), Faces.All & ~(s > 0f ? Faces.NX : Faces.PX), inward: true);
            var c = V(s * (wf + Wall + 2.3f), 0f, zc);
            k.Cylinder(steel, c + V(0f, -0.5f, 0f), c + V(0f, 0.4f, 0f), 1.0f, 16, caps: true);
            k.Cylinder(obsGlass, c + V(0f, 0.4f, 0f), c + V(0f, 3.4f, 0f), 0.85f, 16);
            k.Cylinder(screenTeal, c + V(0f, 0.42f, 0f), c + V(0f, 0.5f, 0f), 0.87f, 16);
            k.Cylinder(steel, c + V(0f, 3.4f, 0f), c + V(0f, 4.2f, 0f), 1.0f, 16, caps: true);
            k.Point(c + V(-s * 1.2f, 2.0f, 0f), new Color(0.3f, 0.75f, 0.8f), 18f, 5f, false);
            Console(k, V(s * (wf - 0.75f), 0f, zc), s > 0f ? 3 : 1, 2.4f, rng);
        }

        private bool Cart(FacilityKit k, Vector3 c)
        {
            const float hx = 0.3f * Prop, hz = 0.38f * Prop, mid = 0.3f * Prop, top = 0.9f * Prop, h = 1.12f * Prop;
            float x0 = c.x - hx, x1 = c.x + hx, z0 = c.z - hz, z1 = c.z + hz;
            if (!Claim(V(x0 - 0.3f, 0f, z0 - 0.3f), V(x1 + 0.3f, 0f, z1 + 0.3f)))
            {
                return false;
            }
            // estrutura e prateleiras de aço com textura (antes, cores lisas), caixa de ferramentas amarela enferrujada
            var frame = deskMetal;
            var shelf = crate;
            var toolbox = yellowPipe;
            k.Box(shelf, V(x0, mid - 0.03f, z0), V(x1, mid + 0.03f, z1));
            k.Box(shelf, V(x0, top - 0.03f, z0), V(x1, top + 0.03f, z1));
            foreach (float x in new[] { x0 + 0.03f, x1 - 0.03f })
            {
                foreach (float z in new[] { z0 + 0.03f, z1 - 0.03f })
                {
                    k.Box(frame, V(x - 0.025f, 0.1f, z - 0.025f), V(x + 0.025f, top, z + 0.025f));
                    k.Cylinder(rubber, V(x - 0.03f, 0.06f, z), V(x + 0.03f, 0.06f, z), 0.06f, 10, caps: true);
                }
            }
            // alça
            k.Box(frame, V(x0, top, z1 - 0.04f), V(x0 + 0.04f, top + 0.45f, z1));
            k.Box(frame, V(x1 - 0.04f, top, z1 - 0.04f), V(x1, top + 0.45f, z1));
            k.Box(frame, V(x0, top + 0.41f, z1 - 0.04f), V(x1, top + 0.45f, z1));
            // caixa de ferramentas com tampa e trinco
            k.Box(toolbox, V(x0 + 0.08f, top + 0.03f, z0 + 0.08f), V(x1 - 0.08f, h - 0.04f, z0 + 0.55f));
            k.Box(toolbox, V(x0 + 0.06f, h - 0.04f, z0 + 0.06f), V(x1 - 0.06f, h, z0 + 0.57f));
            k.Box(frame, V(c.x - 0.06f, h - 0.12f, z0 + 0.05f), V(c.x + 0.06f, h - 0.04f, z0 + 0.07f));
            // umas peças soltas na prateleira de baixo
            k.Box(crate, V(x0 + 0.1f, mid + 0.03f, z0 + 0.1f), V(x0 + 0.35f, mid + 0.25f, z0 + 0.4f));
            k.Cylinder(rusty, V(x1 - 0.15f, mid + 0.03f, z1 - 0.25f), V(x1 - 0.15f, mid + 0.33f, z1 - 0.25f), 0.09f, 10, caps: true);
            k.Collider(V(x0, 0f, z0), V(x1, h, z1));
            return true;
        }
    }
}

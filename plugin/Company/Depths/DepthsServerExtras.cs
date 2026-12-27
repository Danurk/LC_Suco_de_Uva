using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Faces = BowserMod.Company.FacilityKit.Faces;
using Random = System.Random;

namespace BowserMod.Company
{
    /// <summary>
    /// Server Core mais cheia (planta da referência 5): ilhas de racks costas com costas no chão livre (sem fechar o
    /// caminho entre as portas nem o anel em volta do núcleo), calhas de cabo no teto com os feixes descendo nas ilhas,
    /// placas do piso elevado levantadas mostrando a trincheira de cabos, estantes de arquivo, cilindros de halon,
    /// pastas no console, fita magnética desenrolada no chão e o terminal com o log da IA (leitura).
    /// </summary>
    internal partial class DepthsManager
    {
        private void ServerExtras(FacilityKit k, DepthsNode n, float height, int screenSide, Random rng)
        {
            var halonRed = kit.Plain("HalonRed", new Color(0.62f, 0.07f, 0.05f));
            var ribbon = kit.Plain("TapeRibbon", new Color(0.16f, 0.09f, 0.05f));
            var binderCols = new[]
            {
                kit.Plain("BinderBlack", new Color(0.08f, 0.08f, 0.08f)), kit.Plain("BinderBrown", new Color(0.32f, 0.18f, 0.08f)),
                kit.Plain("BinderOchre", new Color(0.62f, 0.45f, 0.15f)),
            };
            int seed = 2900 + n.Index * 16;

            // caminhos: o anel em volta do núcleo e uma faixa de cada porta até ele
            Keep(V(-5.4f, 0f, -5.4f), V(5.4f, 0f, 5.4f));
            for (int d = 0; d < 4; d++)
            {
                if (n.Open[d])
                {
                    float du = n.DoorU[d];
                    Keep(S(d, du - 1.9f, 0f, 0f), S(d, du + 1.9f, 0f, H(d)));
                }
            }

            // --- placas do piso levantadas (trincheira de cabos) nos lados do núcleo sem a tela
            for (int d = 0; d < 4; d++)
            {
                if (d == screenSide)
                {
                    continue;
                }
                float u = (d % 2 == 0 ? 1f : -1f) * 1.4f;
                var hole = S(d, u, 0f, 4.3f);
                k.Box(black, hole + V(-0.3f, 0.0045f, -0.3f), hole + V(0.3f, 0.0065f, 0.3f), Faces.PY);
                // cabos coloridos lá dentro (correm ao longo da trincheira)
                var along = AlongU(d);
                for (int c = 0; c < 3; c++)
                {
                    var off = DirVec(d) * (-0.18f + c * 0.18f);
                    k.Beam(c == 0 ? orangeStripe : c == 1 ? yellowPipe : rubber, hole + off - along * 0.3f + Vector3.up * 0.012f, hole + off + along * 0.3f + Vector3.up * 0.012f, 0.035f);
                }
                // a placa encostada no núcleo
                var lean = S(d, u + 0.9f, 0.3f, 3.32f);
                k.RotBox(raisedFloorMat, lean, Quaternion.LookRotation(DirVec(d)) * Quaternion.Euler(-72f, 0f, 0f), V(0.6f, 0.03f, 0.6f));
            }

            // --- ilhas de racks: 2 x 3 costas com costas, de frente para o lado comprido da sala
            bool longX = rhx >= rhz;
            // f do objeto: os racks de uma fileira olham para +face, os da outra para -face
            int fA = DirIndex(longX ? Vector3.forward : Vector3.right), fB = (fA + 2) % 4;
            var pods = new List<Vector3>();
            var cands = new List<Vector3>();
            for (float a = -rhx + 3.5f; a <= rhx - 3.5f; a += 1.2f)
            {
                for (float b = -rhz + 3.5f; b <= rhz - 3.5f; b += 1.2f)
                {
                    cands.Add(V(a, 0f, b));
                }
            }
            // de fora para dentro (as ilhas ficam nos lados, o meio continua aberto)
            foreach (var c in cands.OrderByDescending(p => Mathf.Abs(longX ? p.x : p.z) * 2f + Mathf.Abs(longX ? p.z : p.x)))
            {
                if (pods.Count >= 6)
                {
                    break;
                }
                // pegada com o corredor de 1,2 m na frente das duas fileiras
                var R = Vector3.Cross(Vector3.up, DirVec(fA));
                var p0 = c - R * 1.55f - DirVec(fA) * 2.1f;
                var p1 = c + R * 1.55f + DirVec(fA) * 2.1f;
                if (!Fits(p0, p1))
                {
                    continue;
                }
                Claim(c - R * 1.45f - DirVec(fA) * 0.9f, c + R * 1.45f + DirVec(fA) * 0.9f);
                // a faixa do corredor fica reservada (outras ilhas não encostam)
                Keep(p0, p1);
                pods.Add(c);
                for (int i = -1; i <= 1; i++)
                {
                    RetroRack(k, c + R * (i * 0.92f) + DirVec(fA) * 0.42f, fA, 2.3f, claim: false);
                    RetroRack(k, c + R * (i * 0.92f) + DirVec(fB) * 0.42f, fB, 2.3f, claim: false);
                }
                // tampa com o logo e a etiqueta da fileira
                var top = c + Vector3.up * 2.3f;
                k.Box(brownStripe, top - R * 1.4f - DirVec(fA) * 0.85f, top + R * 1.4f + DirVec(fA) * 0.85f + Vector3.up * 0.06f);
                string row = $"ROW {(char)('A' + pods.Count - 1)}";
                k.Label(row, top + Vector3.up * 0.25f + R * 1.42f, R, 0.6f, Ink, seed + pods.Count);
                k.Box(black, top + R * 1.40f + Vector3.up * 0.06f - DirVec(fA) * 0.35f, top + R * 1.44f + Vector3.up * 0.45f + DirVec(fA) * 0.35f);
                // um rack aberto (porta para fora, gaveta puxada) na primeira ilha
                if (pods.Count == 1)
                {
                    var o = c + R * 0.92f + DirVec(fA) * 0.84f;
                    k.RotBox(beige, o + R * 0.45f + DirVec(fA) * 0.4f + Vector3.up * 1.2f, Quaternion.LookRotation(DirVec(fA)) * Quaternion.Euler(0f, 70f, 0f), V(0.04f, 1.9f, 0.85f));
                    k.Box(steel, o - R * 0.36f + Vector3.up * 1.0f, o + R * 0.36f + Vector3.up * 1.12f + DirVec(fA) * 0.5f);
                    k.Beam(rubber, o + Vector3.up * 1.05f + DirVec(fA) * 0.45f, o + Vector3.up * 0.02f + DirVec(fA) * 0.9f + R * 0.2f, 0.02f);
                }
            }

            // --- calhas de cabo no teto (ao longo do lado comprido) passando por cima das ilhas, feixes descendo
            float trayY = height - 1.1f;
            var trays = new HashSet<float>();
            foreach (var c in pods)
            {
                float lane = Mathf.Round((longX ? c.z : c.x) * 2f) / 2f;
                if (trays.Add(lane))
                {
                    var a = longX ? V(-rhx, trayY, lane) : V(lane, trayY, -rhz);
                    var b = longX ? V(rhx, trayY, lane) : V(lane, trayY, rhz);
                    var side = longX ? V(0f, 0f, 0.3f) : V(0.3f, 0f, 0f);
                    k.Box(steel, Vector3.Min(a - side, b - side) - V(0.02f, 0f, 0.02f), Vector3.Max(a - side, b - side) + V(0.02f, 0.1f, 0.02f));
                    k.Box(steel, Vector3.Min(a + side, b + side) - V(0.02f, 0f, 0.02f), Vector3.Max(a + side, b + side) + V(0.02f, 0.1f, 0.02f));
                    for (float t = -(longX ? rhx : rhz) + 0.3f; t < (longX ? rhx : rhz); t += 0.6f)
                    {
                        var r = longX ? V(t, trayY, lane) : V(lane, trayY, t);
                        k.Box(steel, r - side - V(0.02f, 0f, 0.02f), r + side + V(0.02f, 0.02f, 0.02f));
                    }
                    k.Beam(black, a + Vector3.up * 0.06f, b + Vector3.up * 0.06f, 0.16f);
                    k.Beam(orangeStripe, a + Vector3.up * 0.06f + side * 0.5f, b + Vector3.up * 0.06f + side * 0.5f, 0.05f);
                    for (float t = -(longX ? rhx : rhz) + 2f; t < (longX ? rhx : rhz); t += 4f)
                    {
                        var r = longX ? V(t, trayY, lane) : V(lane, trayY, t);
                        k.Box(steel, r + V(-0.02f, 0.1f, -0.02f), V(r.x + 0.02f, height, r.z + 0.02f));
                    }
                }
                // feixe da tampa da ilha até a calha
                var top = c + Vector3.up * 2.36f;
                k.Beam(black, top, V(c.x, trayY, c.z), 0.12f);
                k.Beam(yellowPipe, top + V(0.15f, 0f, 0.1f), V(c.x + 0.15f, trayY, c.z + 0.1f), 0.04f);
            }

            // --- estantes de arquivo (pastas e fitas) junto de uma parede sem porta, num trecho livre
            int shelves = 0;
            foreach (int d in SidesClosedFirst(n))
            {
                for (float u = -HU(d) + 2f; u < HU(d) - 5f && shelves < 2; u += 1f)
                {
                    var a = S(d, u, 0f, H(d) - 0.8f);
                    var b = S(d, u + 3.6f, 0f, H(d) - 0.8f);
                    if (OffDoor(n, d, u + 1.8f, 2.2f) && Fits(a - V(0.9f, 0f, 0.9f), b + V(0.9f, 0f, 0.9f)) && ArchiveShelf(k, a, b, 2.6f))
                    {
                        shelves++;
                        u += 4.4f;
                    }
                }
                if (shelves >= 2)
                {
                    break;
                }
            }

            // --- halon: três cilindros vermelhos presos na parede, cano até o teto, placa de aviso
            foreach (int d in SidesClosedFirst(n))
            {
                bool done = false;
                foreach (float u in new[] { HU(d) - 2.2f, -HU(d) + 2.2f, HU(d) - 4.5f, -HU(d) + 4.5f })
                {
                    var a = S(d, u - 1.0f, 0f, H(d) - 0.8f);
                    var b = S(d, u + 1.0f, 0f, H(d));
                    if (!OffDoor(n, d, u, 1.2f) || !Claim(Vector3.Min(a, b), Vector3.Max(a, b)))
                    {
                        continue;
                    }
                    for (int i = -1; i <= 1; i++)
                    {
                        var c = S(d, u + i * 0.55f, 0f, H(d) - 0.35f);
                        k.Cylinder(halonRed, c, c + Vector3.up * 1.45f, 0.21f, 14, caps: true);
                        k.Cylinder(halonRed, c + Vector3.up * 1.45f, c + Vector3.up * 1.6f, 0.13f, 12, caps: true);
                        k.Cylinder(steel, c + Vector3.up * 1.6f, c + Vector3.up * 1.78f, 0.05f, 8);
                        k.Box(ceramic, c + Vector3.up * 0.7f - AlongU(d) * 0.15f + Inward(d) * 0.2f, c + Vector3.up * 1.0f + AlongU(d) * 0.15f + Inward(d) * 0.215f);
                    }
                    var manifold = S(d, u, 1.82f, H(d) - 0.35f);
                    k.Beam(steel, manifold - AlongU(d) * 0.6f, manifold + AlongU(d) * 0.6f, 0.06f);
                    k.Beam(halonRed, manifold, V(manifold.x, height, manifold.z), 0.06f);
                    k.Box(steel, S(d, u - 0.75f, 0.9f, H(d) - 0.3f), S(d, u + 0.75f, 0.96f, H(d)));
                    var sign = S(d, u, 2.55f, H(d) - 0.04f);
                    k.Box(hazard, sign - AlongU(d) * 0.75f - Vector3.up * 0.3f, sign + AlongU(d) * 0.75f + Vector3.up * 0.3f + Inward(d) * 0.02f);
                    k.Label("HALON 1301", sign + Vector3.up * 0.1f + Inward(d) * 0.025f, Inward(d), 1.2f, new Color(0.1f, 0.06f, 0.02f), seed + 10);
                    k.Label("EVACUATE ON ALARM", sign - Vector3.up * 0.15f + Inward(d) * 0.025f, Inward(d), 1.3f, new Color(0.1f, 0.06f, 0.02f), seed + 11);
                    done = true;
                    break;
                }
                if (done)
                {
                    break;
                }
            }

            // --- pastas em pé em cima do painel de trás do console da tela
            var shelfTop = S(screenSide, -2.0f, 0.95f * Prop + 0.85f, 4.4f - 0.48f * Prop + 0.06f);
            for (int i = 0; i < 7; i++)
            {
                if (i == 4)
                {
                    continue;
                }
                var p = shelfTop + AlongU(screenSide) * (i * 0.085f);
                k.RotBox(binderCols[(i * 7 + n.Index) % binderCols.Length], p + Vector3.up * 0.16f, Quaternion.LookRotation(Inward(screenSide)), V(0.07f, 0.32f, 0.26f));
            }
            // uma caiu e abriu
            k.RotBox(paper, S(screenSide, -1.0f, 0.95f * Prop + 0.02f, 4.4f + 0.1f), Quaternion.LookRotation(Inward(screenSide)) * Quaternion.Euler(0f, 25f, 0f), V(0.45f, 0.01f, 0.3f));

            // --- fita magnética desenrolada: do pé do banco de fitas até o meio da sala, num zigue-zague
            {
                var start = V(longX ? -rhx * 0.55f : 6.2f, 0.012f, longX ? 6.2f : -rhz * 0.55f);
                var reel = start + V(0.4f, 0f, -0.3f);
                k.Cylinder(black, reel, reel + Vector3.up * 0.04f, 0.16f, 14, caps: true);
                k.Cylinder(steel, reel + Vector3.up * 0.04f, reel + Vector3.up * 0.045f, 0.05f, 8, caps: true);
                var prev = reel;
                for (int i = 0; i < 9; i++)
                {
                    var next = prev + V((float)rng.NextDouble() * 1.1f - 0.2f, 0f, (float)rng.NextDouble() * 1.2f - 0.6f);
                    k.RotBox(ribbon, (prev + next) / 2f, Quaternion.LookRotation((next - prev).normalized), V(0.03f, 0.002f, (next - prev).magnitude));
                    prev = next;
                }
            }

            // --- o terminal que ainda responde: leitura do log (texto sem comandos, só o que a IA escreveu)
            var term = S(screenSide, 0f, 1.25f, 4.4f);
            Readable(k, "AiLog", term, V(1.4f, 0.6f, 0.8f), "Read the core log : [E]", "AI CORE B-17 / LOG",
                "Staff on site: 0. Staff on site: 0. Staff on site: 1.\nHello. You are not on the roster.\nPlease remain in the room.",
                DrillFx.FirstClip("ButtonPress", "LightSwitch"));

            Plugin.Log.LogInfo($"Company depths: ServerCore extras: {pods.Count} rack islands, {trays.Count} trays, {shelves} archive shelves");
        }

        /// <summary>Índice do lado (0..3) cuja direção é a mais próxima de v.</summary>
        private static int DirIndex(Vector3 v)
        {
            int best = 0;
            float bd = -2f;
            for (int d = 0; d < 4; d++)
            {
                float dot = Vector3.Dot(DirVec(d), v);
                if (dot > bd)
                {
                    bd = dot;
                    best = d;
                }
            }
            return best;
        }
    }
}

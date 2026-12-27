using System.Collections.Generic;
using UnityEngine;
using Faces = BowserMod.Company.FacilityKit.Faces;
using Random = System.Random;

namespace BowserMod.Company
{
    /// <summary>
    /// Teto administrativo: forro rebaixado de placas acústicas 0,6 x 0,6 numa grade de perfis T brancos, pendurado por
    /// tirantes na laje (a estrutura industrial continua lá em cima). Luminárias embutidas com aletas, difusores de ar,
    /// grelhas de retorno, sprinklers e detectores de fumaça. A história: placas faltando (dá para ver os dutos no escuro),
    /// uma pendurada por um canto, os pedaços de outra no chão, mancha de infiltração e cabos caindo por um buraco.
    /// Sem colisão (fica bem acima do alcance do jogador).
    /// </summary>
    internal partial class DepthsManager
    {
        /// <summary>Altura do forro do arquivo nos mapas feitos à mão.</summary>
        private const float ArchiveOfficeY = 6.4f;

        private void OfficeCeiling(FacilityKit k, DepthsNode n, float y, float slab, Random rng)
        {
            const float cell = 0.6f;
            var tile = kit.Textured("CeilingTile", RoomTex.CeilingTile(), false, new Vector2(1f / cell, 1f / cell));
            var tee = kit.Plain("CeilingTee", new Color(0.9f, 0.9f, 0.88f));
            var louver = kit.Plain("TrofferLouver", new Color(0.78f, 0.79f, 0.8f));
            var dead = kit.Plain("TrofferDead", new Color(0.32f, 0.33f, 0.33f));
            var hole = kit.Plain("CeilingVoid", new Color(0.015f, 0.015f, 0.015f));
            var water = kit.Plain("CeilingWaterStain", new Color(0.55f, 0.45f, 0.3f));
            var wire = kit.Plain("HangerWire", new Color(0.45f, 0.45f, 0.45f));
            var cableA = kit.Plain("CableRed", new Color(0.5f, 0.06f, 0.05f));
            var cableB = kit.Plain("CableGrey", new Color(0.2f, 0.2f, 0.22f));
            var glow = kit.Glow("TrofferGlow", new Color(0.96f, 0.98f, 1f));
            var smoke = kit.Plain("SmokeDetector", new Color(0.93f, 0.93f, 0.9f));
            var ledG = kit.Glow("LedGreen", new Color(0.2f, 1f, 0.3f));

            float hx = rhx, hz = rhz;
            int i0 = Mathf.FloorToInt(-hx / cell), i1 = Mathf.CeilToInt(hx / cell) - 1;
            int j0 = Mathf.FloorToInt(-hz / cell), j1 = Mathf.CeilToInt(hz / cell) - 1;
            // o que ocupa cada célula: 0 placa, 1 luminária, 2 difusor, 3 retorno, 4 buraco, 5 pendurada, 6 cortada (canto)
            var used = new Dictionary<(int, int), int>();
            bool InCut(float x, float z)
            {
                if (n.CutMask == 0 || n.Cut <= 0f)
                {
                    return false;
                }
                var p = V(x, 0f, z);
                for (int a = 0; a < 4; a++)
                {
                    if ((n.CutMask & (1 << a)) == 0)
                    {
                        continue;
                    }
                    int b = (a + 1) % 4;
                    var corner = DirVec(a) * H(a) + DirVec(b) * H(b);
                    float da = Vector3.Dot(corner - p, DirVec(a)), db = Vector3.Dot(corner - p, DirVec(b));
                    if (n.Notch ? da < n.Cut + 0.1f && db < n.Cut + 0.1f : da + db < n.Cut + 0.4f)
                    {
                        return true;
                    }
                }
                return false;
            }
            (float, float, float, float) Rect(int i, int j) =>
                (Mathf.Max(i * cell, -hx), Mathf.Min((i + 1) * cell, hx), Mathf.Max(j * cell, -hz), Mathf.Min((j + 1) * cell, hz));
            bool Inner(int i, int j) => i > i0 + 1 && i < i1 - 1 && j > j0 + 1 && j < j1 - 1;

            // luminárias 1,2 x 0,6 (duas células ao longo de x) a cada 2,4 m; só algumas têm luz de verdade
            int lit = 0, n0 = 0;
            var troffers = new List<Vector3>();
            for (int i = i0 + 2; i + 1 < i1 - 1; i += 4)
            {
                for (int j = j0 + 2; j < j1 - 1; j += 4)
                {
                    var (x0, _, z0, z1) = Rect(i, j);
                    if (InCut(x0 + cell, (z0 + z1) / 2f))
                    {
                        continue;
                    }
                    used[(i, j)] = 1;
                    used[(i + 1, j)] = 1;
                    troffers.Add(V(x0 + cell, y, (z0 + z1) / 2f));
                }
            }
            int deadOne = troffers.Count > 4 ? rng.Next(troffers.Count) : -1;
            foreach (var c in troffers)
            {
                bool isDead = n0 == deadOne;
                // corpo embutido, difusor (ou queimada), aletas parabólicas em grade
                k.Box(isDead ? dead : glow, c + V(-0.56f, -0.012f, -0.26f), c + V(0.56f, 0.002f, 0.26f), Faces.NY);
                for (int a = -3; a <= 3; a++)
                {
                    k.Box(louver, c + V(a * 0.16f - 0.006f, -0.07f, -0.27f), c + V(a * 0.16f + 0.006f, -0.012f, 0.27f));
                }
                k.Box(louver, c + V(-0.57f, -0.07f, -0.006f), c + V(0.57f, -0.012f, 0.006f));
                k.Box(louver, c + V(-0.6f, -0.02f, -0.3f), c + V(0.6f, 0f, -0.27f));
                k.Box(louver, c + V(-0.6f, -0.02f, 0.27f), c + V(0.6f, 0f, 0.3f));
                k.Box(steel, c + V(-0.58f, 0.002f, -0.28f), c + V(0.58f, 0.14f, 0.28f), Faces.All & ~Faces.NY);
                // luz de verdade em uma a cada duas (no máximo 10), nunca na queimada
                if (!isDead && n0 % 2 == 0 && lit < 10)
                {
                    k.Spot(c + Vector3.down * 0.1f, Vector3.down, new Color(0.92f, 0.96f, 1f), 620f, y + 4f, 150f, false);
                    lit++;
                }
                n0++;
            }

            // difusores de insuflamento (quadrados concêntricos) e grelhas de retorno, entre as luminárias
            for (int i = i0 + 4; i < i1 - 1; i += 8)
            {
                for (int j = j0 + 4; j < j1 - 1; j += 8)
                {
                    foreach (var (ii, jj, kind) in new[] { (i, j, 2), (i + 2, j + 2, 3) })
                    {
                        if (used.ContainsKey((ii, jj)) || !Inner(ii, jj))
                        {
                            continue;
                        }
                        var (x0, x1, z0, z1) = Rect(ii, jj);
                        if (InCut((x0 + x1) / 2f, (z0 + z1) / 2f))
                        {
                            continue;
                        }
                        used[(ii, jj)] = kind;
                        var c = V((x0 + x1) / 2f, y, (z0 + z1) / 2f);
                        k.Box(hole, c + V(-0.29f, 0f, -0.29f), c + V(0.29f, 0.002f, 0.29f), Faces.NY);
                        if (kind == 2)
                        {
                            for (int r = 0; r < 4; r++)
                            {
                                float s = 0.28f - r * 0.065f, dy = -0.015f - r * 0.018f;
                                k.Box(tee, c + V(-s, dy - 0.012f, -s), c + V(s, dy, -s + 0.03f));
                                k.Box(tee, c + V(-s, dy - 0.012f, s - 0.03f), c + V(s, dy, s));
                                k.Box(tee, c + V(-s, dy - 0.012f, -s), c + V(-s + 0.03f, dy, s));
                                k.Box(tee, c + V(s - 0.03f, dy - 0.012f, -s), c + V(s, dy, s));
                            }
                            k.Box(tee, c + V(-0.08f, -0.09f, -0.08f), c + V(0.08f, -0.08f, 0.08f));
                        }
                        else
                        {
                            for (int r = -6; r <= 6; r++)
                            {
                                k.Box(tee, c + V(r * 0.044f - 0.008f, -0.04f, -0.28f), c + V(r * 0.044f + 0.008f, 0f, 0.28f));
                            }
                        }
                    }
                }
            }

            // buracos (placas que faltam), uma pendurada por um canto; nunca junto de luminária/difusor
            var holes = new List<(int, int)>();
            for (int tries = 0; tries < 60 && holes.Count < 5; tries++)
            {
                int i = rng.Next(i0 + 3, i1 - 2), j = rng.Next(j0 + 3, j1 - 2);
                bool free = true;
                for (int a = -1; a <= 1 && free; a++)
                {
                    for (int b = -1; b <= 1 && free; b++)
                    {
                        free = !used.ContainsKey((i + a, j + b));
                    }
                }
                var (x0, x1, z0, z1) = Rect(i, j);
                if (!free || InCut((x0 + x1) / 2f, (z0 + z1) / 2f))
                {
                    continue;
                }
                used[(i, j)] = holes.Count == 1 ? 5 : 4;
                holes.Add((i, j));
            }

            // placas
            for (int i = i0; i <= i1; i++)
            {
                for (int j = j0; j <= j1; j++)
                {
                    var (x0, x1, z0, z1) = Rect(i, j);
                    if (x1 - x0 < 0.01f || z1 - z0 < 0.01f)
                    {
                        continue;
                    }
                    if (InCut((x0 + x1) / 2f, (z0 + z1) / 2f))
                    {
                        used[(i, j)] = 6;
                        continue;
                    }
                    if (!used.ContainsKey((i, j)))
                    {
                        k.Box(tile, V(x0, y, z0), V(x1, y + 0.016f, z1), Faces.NY);
                    }
                }
            }

            // perfis T (só onde há forro dos dois lados ou de um; o recorte dos cantos fica sem)
            for (int i = i0 + 1; i <= i1; i++)
            {
                float x = i * cell;
                for (int j = j0; j <= j1; j++)
                {
                    var (_, _, z0, z1) = Rect(i, j);
                    if (used.TryGetValue((i, j), out int u0) && u0 == 6 && used.TryGetValue((i - 1, j), out int u1) && u1 == 6)
                    {
                        continue;
                    }
                    k.Box(tee, V(x - 0.012f, y - 0.03f, z0), V(x + 0.012f, y + 0.01f, z1));
                }
            }
            for (int j = j0 + 1; j <= j1; j++)
            {
                float z = j * cell;
                for (int i = i0; i <= i1; i++)
                {
                    var (x0, x1, _, _) = Rect(i, j);
                    if (used.TryGetValue((i, j), out int u0) && u0 == 6 && used.TryGetValue((i, j - 1), out int u1) && u1 == 6)
                    {
                        continue;
                    }
                    k.Box(tee, V(x0, y - 0.03f, z - 0.012f), V(x1, y + 0.01f, z + 0.012f));
                }
            }
            // cantoneira junto das paredes
            k.Box(tee, V(-hx, y - 0.03f, -hz), V(hx, y + 0.01f, -hz + 0.03f));
            k.Box(tee, V(-hx, y - 0.03f, hz - 0.03f), V(hx, y + 0.01f, hz));
            k.Box(tee, V(-hx, y - 0.03f, -hz), V(-hx + 0.03f, y + 0.01f, hz));
            k.Box(tee, V(hx - 0.03f, y - 0.03f, -hz), V(hx, y + 0.01f, hz));

            // tirantes até a laje (aparecem pelos buracos) a cada 1,2 m
            for (int i = i0 + 2; i < i1; i += 2)
            {
                for (int j = j0 + 2; j < j1; j += 2)
                {
                    if (!InCut(i * cell, j * cell))
                    {
                        k.Box(wire, V(i * cell - 0.005f, y + 0.01f, j * cell - 0.005f), V(i * cell + 0.005f, slab, j * cell + 0.005f));
                    }
                }
            }

            // a história dos buracos
            for (int h = 0; h < holes.Count; h++)
            {
                var (i, j) = holes[h];
                var (x0, x1, z0, z1) = Rect(i, j);
                var c = V((x0 + x1) / 2f, y, (z0 + z1) / 2f);
                if (h == 1)
                {
                    // placa pendurada por um canto, quase na vertical, balançando sobre o corredor
                    var hinge = V(x0, y, z0 + 0.3f);
                    k.RotBox(tile, hinge + V(0.12f, -0.29f, 0f), Quaternion.Euler(0f, 0f, -68f), V(0.6f, 0.016f, 0.6f));
                    continue;
                }
                if (h == 0)
                {
                    // a que caiu: quebrada no chão logo embaixo, com o pó
                    var floor = V(c.x, 0f, c.z);
                    k.RotBox(tile, floor + V(0.1f, 0.01f, -0.05f), Quaternion.Euler(2f, rng.Next(360), 0f), V(0.34f, 0.016f, 0.6f));
                    k.RotBox(tile, floor + V(-0.3f, 0.01f, 0.2f), Quaternion.Euler(-3f, rng.Next(360), 4f), V(0.26f, 0.016f, 0.3f));
                    for (int p = 0; p < 6; p++)
                    {
                        k.RotBox(tile, floor + V(Rnd(rng, -0.8f, 0.8f), 0.008f, Rnd(rng, -0.8f, 0.8f)), Quaternion.Euler(0f, rng.Next(360), 0f), V(Rnd(rng, 0.04f, 0.12f), 0.016f, Rnd(rng, 0.04f, 0.1f)));
                    }
                }
                if (h == 2)
                {
                    // cabos caindo pelo buraco
                    k.Beam(cableA, c + V(-0.1f, 0.3f, 0f), c + V(-0.18f, -1.4f, 0.12f), 0.025f);
                    k.Beam(cableA, c + V(-0.18f, -1.4f, 0.12f), c + V(-0.1f, -1.75f, 0.3f), 0.025f);
                    k.Beam(cableB, c + V(0.12f, 0.3f, -0.05f), c + V(0.2f, -0.9f, -0.1f), 0.03f);
                    k.Box(steel, c + V(0.17f, -1.0f, -0.14f), c + V(0.23f, -0.88f, -0.06f));
                }
            }
            // mancha de infiltração (anéis marrons) numa placa inteira
            for (int tries = 0; tries < 30; tries++)
            {
                int i = rng.Next(i0 + 2, i1 - 1), j = rng.Next(j0 + 2, j1 - 1);
                if (used.ContainsKey((i, j)) || used.ContainsKey((i + 1, j)))
                {
                    continue;
                }
                var (x0, _, z0, z1) = Rect(i, j);
                var c = V(x0 + cell, y - 0.002f, (z0 + z1) / 2f);
                k.RotBox(water, c, Quaternion.Euler(0f, rng.Next(360), 0f), V(0.85f, 0.002f, 0.55f));
                k.RotBox(tile, c + V(0.05f, -0.002f, 0.02f), Quaternion.Euler(0f, rng.Next(360), 0f), V(0.7f, 0.002f, 0.4f));
                k.RotBox(water, c + V(0.08f, -0.004f, 0.03f), Quaternion.Euler(0f, rng.Next(360), 0f), V(0.28f, 0.002f, 0.2f));
                break;
            }

            // sprinklers e detectores de fumaça
            for (float x = -hx + 3f; x < hx - 2f; x += 4.2f)
            {
                for (float z = -hz + 3f; z < hz - 2f; z += 4.2f)
                {
                    var c = V(x + 0.3f, y, z + 0.3f);
                    if (InCut(c.x, c.z))
                    {
                        continue;
                    }
                    k.Cylinder(steel, c, c + Vector3.down * 0.03f, 0.04f, 8, caps: true);
                    k.Cylinder(yellowPipe, c + Vector3.down * 0.03f, c + Vector3.down * 0.07f, 0.012f, 6);
                    k.Cylinder(steel, c + Vector3.down * 0.07f, c + Vector3.down * 0.085f, 0.035f, 8, caps: true);
                }
            }
            for (int s = 0; s < 3; s++)
            {
                var c = V(Rnd(rng, -hx + 3f, hx - 3f), y, Rnd(rng, -hz + 3f, hz - 3f));
                if (InCut(c.x, c.z))
                {
                    continue;
                }
                k.Cylinder(smoke, c, c + Vector3.down * 0.05f, 0.075f, 14, caps: true);
                k.Box(ledG, c + V(0.04f, -0.055f, -0.01f), c + V(0.06f, -0.05f, 0.01f));
            }
            // câmera de segurança no canto, sob o forro
            CameraDome(k, V(hx - 1.2f, y, -hz + 1.2f));
            // luz de preenchimento fraca (o forro rebate a luz)
            k.Point(V(0f, y - 0.8f, 0f), new Color(0.88f, 0.9f, 0.95f), 300f, Mathf.Max(hx, hz) * 2.2f, false);
        }
    }
}

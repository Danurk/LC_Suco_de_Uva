using UnityEngine;
using Faces = BowserMod.Company.FacilityKit.Faces;
using Random = System.Random;

namespace BowserMod.Company
{
    /// <summary>
    /// Props de laboratório, contenção, computação e experimentos físicos da lista props.txt / referências de 3/12:
    /// cápsula médica horizontal, terminal de diagnóstico, bancada, geladeira de amostras, freezer, capela de exaustão,
    /// cadeira de procedimento, tubos de ensaio, frascos, centrífuga, partição e sala de vidro, torre de sensores, gaiola
    /// de quarentena, contêiner anômalo, guarita elevada, núcleo de IA, rack antigo, estante de fitas, arquivo de fichas,
    /// balcão de recepção, telefone, pastas, caneca, impressora matricial, emissor de campo, plataforma de teste
    /// inclinável, rack de instrumentos, maleta de pesquisa, caixas de som, anel de microfones, difusor acústico.
    /// </summary>
    internal partial class DepthsManager
    {
        /// <summary>Monta sem checar/reservar espaço (peças dentro de algo que já reservou a área inteira).</summary>
        private void Unclaimed(System.Action build)
        {
            var saved = keepClear.ToArray();
            keepClear.Clear();
            try
            {
                build();
            }
            finally
            {
                keepClear.Clear();
                keepClear.AddRange(saved);
            }
        }

        // ------------------------------------------------------------------ laboratório / biomedicina

        /// <summary>
        /// Cápsula médica horizontal (P-01): pedestal branco, banheira com forro, tampa de vidro (aberta ou fechada),
        /// faixa de led ciano, telinha na ponta; às vezes um funcionário deitado dentro.
        /// </summary>
        private bool HorizontalPod(FacilityKit k, Vector3 c, int f, string label, int seed, bool occupied, bool open)
        {
            // o comprimento segue o corpo de verdade (meio corpo + folga); a cama fica rebaixada dentro de uma banheira
            // com bordas dos 4 lados, então o corpo deita DENTRO da cápsula e não em cima dela
            float L = Mathf.Max(1.15f, BodyHeight() * 0.5f + 0.2f), E = L + 0.17f;
            if (!OClaim(c, f, -E - 0.3f, -0.9f, E + 0.3f, 1.7f))
            {
                return false;
            }
            const float bedY = 0.62f, rimY = 1.12f;
            OBox(k, whitePanel, c, f, -L + 0.1f, 0f, -0.5f, L - 0.1f, 0.55f, 0.5f);
            OBox(k, cyanGlow, c, f, -L + 0.2f, 0.04f, 0.5f, L - 0.2f, 0.09f, 0.505f);
            OBox(k, whitePanel, c, f, -E, 0.55f, -0.65f, E, bedY, 0.65f);
            OBox(k, podInner, c, f, -L, bedY, -0.55f, L, bedY + 0.01f, 0.55f);
            // bordas compridas (frente/trás) e das pontas
            OBox(k, whitePanel, c, f, -E, bedY, 0.55f, E, rimY, 0.65f);
            OBox(k, whitePanel, c, f, -E, bedY, -0.65f, E, rimY, -0.55f);
            OBox(k, cyanGlow, c, f, -L + 0.1f, 0.85f, 0.65f, L - 0.1f, 0.9f, 0.655f);
            OBox(k, podInner, c, f, -L, rimY - 0.01f, 0.55f, L, rimY, 0.65f);
            foreach (float s in new[] { -1f, 1f })
            {
                OBox(k, whitePanel, c, f, s * L, bedY, -0.65f, s * E, 1.6f, 0.65f);
            }
            // travesseiro na cabeceira (+u, para onde a cabeça aponta)
            OBox(k, cream, c, f, L - 0.42f, bedY + 0.01f, -0.3f, L - 0.08f, bedY + 0.1f, 0.3f);
            if (open)
            {
                // tampa levantada para trás (presa na dobradiça de trás)
                var hinge = At(c, f, 0f, rimY, -0.6f);
                var rot = Quaternion.LookRotation(DirVec(f)) * Quaternion.Euler(-70f, 0f, 0f);
                k.RotBox(glassStreak, hinge + rot * V(0f, 0.25f, 0.55f), rot, V(2f * L, 0.5f, 1.1f));
                k.RotBox(steel, hinge + rot * V(0f, 0f, 0.55f), rot, V(2f * L, 0.04f, 0.04f));
            }
            else
            {
                OBox(k, glassStreak, c, f, -L, rimY, -0.55f, L, 1.55f, 0.55f);
                OBox(k, steel, c, f, -L, 1.53f, -0.05f, L, 1.57f, 0.05f);
            }
            if (occupied)
            {
                LyingBody(k, At(c, f, 0f, bedY + 0.01f, 0f), Vector3.Cross(Vector3.up, DirVec(f)), 2f * L - 0.15f);
            }
            var end = At(c, f, E, 1.3f, 0f);
            k.Quad(screenStatusCyan, end + Vector3.Cross(Vector3.up, DirVec(f)) * 0.005f, Vector3.Cross(Vector3.up, DirVec(f)), 0.5f, 0.3f);
            k.Label(label, At(c, f, -0.6f, 0.3f, 0.505f), DirVec(f), 0.55f, new Color(0.2f, 0.25f, 0.27f), seed, wear: 0.05f);
            OCol(k, c, f, -E, 0f, -0.65f, E, 0.62f, 0.65f);
            OCol(k, c, f, -E, 0.62f, 0.55f, E, 1.6f, 0.65f);
            OCol(k, c, f, -E, 0.62f, -0.65f, E, 1.6f, -0.55f);
            return true;
        }

        /// <summary>Terminal de diagnóstico de pé (bege, CRT em cima, teclado inclinado), de frente para f.</summary>
        private bool DiagnosticTerminal(FacilityKit k, Vector3 c, int f, Material screen)
        {
            if (!OClaim(c, f, -0.8f, -0.6f, 0.8f, 1.4f))
            {
                return false;
            }
            OBox(k, beige, c, f, -0.45f, 0f, -0.35f, 0.45f, 0.95f, 0.35f);
            for (int i = 0; i < 5; i++)
            {
                OBox(k, black, c, f, -0.35f, 0.15f + i * 0.08f, 0.35f, 0.35f, 0.18f + i * 0.08f, 0.355f);
            }
            k.RotBox(beige, At(c, f, 0f, 1.0f, 0.42f), Quaternion.LookRotation(DirVec(f)) * Quaternion.Euler(-15f, 0f, 0f), V(0.9f, 0.06f, 0.4f));
            k.RotBox(black, At(c, f, 0f, 1.04f, 0.42f), Quaternion.LookRotation(DirVec(f)) * Quaternion.Euler(-15f, 0f, 0f), V(0.7f, 0.02f, 0.25f));
            OBox(k, beige, c, f, -0.42f, 0.95f, -0.35f, 0.42f, 1.7f, 0.18f);
            OBox(k, beige, c, f, -0.3f, 1.05f, -0.5f, 0.3f, 1.6f, -0.35f);
            k.Quad(screen, At(c, f, 0f, 1.34f, 0.185f), DirVec(f), 0.6f, 0.45f);
            OCol(k, c, f, -0.45f, 0f, -0.5f, 0.45f, 1.7f, 0.5f);
            return true;
        }

        /// <summary>Bancada de laboratório em ilha: armários brancos, tampo de aço, pia, tubos, frascos, microscópio, CRT, banquinhos.</summary>
        private bool ResearchBench(FacilityKit k, Vector3 c, int f, float len, Random rng, Material screen)
        {
            float L = len / 2f;
            if (!OClaim(c, f, -L - 0.4f, -1.6f, L + 0.4f, 1.6f))
            {
                return false;
            }
            OBox(k, whitePanel, c, f, -L + 0.05f, 0f, -0.42f, L - 0.05f, 0.9f, 0.42f);
            OBox(k, steel, c, f, -L, 0.9f, -0.48f, L, 0.96f, 0.48f);
            for (float u = -L + 0.1f; u < L - 0.5f; u += 0.6f)
            {
                foreach (float s in new[] { -1f, 1f })
                {
                    OBox(k, steel, c, f, u + 0.05f, 0.1f, s * 0.42f - (s > 0 ? 0f : 0.004f), u + 0.55f, 0.85f, s * 0.42f + (s > 0 ? 0.004f : 0f));
                    OBox(k, black, c, f, u + 0.22f, 0.7f, s * 0.425f - 0.003f, u + 0.38f, 0.73f, s * 0.425f + 0.003f);
                }
            }
            OCol(k, c, f, -L, 0f, -0.48f, L, 0.96f, 0.48f);
            var top = At(c, f, 0f, 0.96f, 0f);
            // pia numa ponta
            OBox(k, black, c, f, L - 0.75f, 0.961f, -0.25f, L - 0.2f, 0.963f, 0.25f);
            var tap = At(c, f, L - 0.47f, 0.96f, -0.32f);
            k.Cylinder(steel, tap, tap + Vector3.up * 0.35f, 0.025f, 6);
            k.Beam(steel, tap + Vector3.up * 0.35f, tap + Vector3.up * 0.35f + DirVec(f) * 0.18f, 0.03f);
            TestTubeRack(k, At(c, f, -L + 0.5f, 0.96f, 0.15f), f, rng);
            Flasks(k, At(c, f, -L + 1.2f, 0.96f, -0.15f), rng);
            Microscope(k, At(c, f, 0.2f, 0.96f, 0.2f));
            Centrifuge(k, At(c, f, -0.6f, 0.96f, -0.2f), f);
            Crt(k, At(c, f, L - 1.4f, 0.96f, -0.1f), f, screen);
            Stool(k, At(c, f, -0.6f, 0f, 1.0f));
            Stool(k, At(c, f, 0.8f, 0f, -1.0f));
            return true;
        }

        private void TestTubeRack(FacilityKit k, Vector3 top, int f, Random rng)
        {
            OBox(k, whitePanel, top, f, -0.2f, 0f, -0.06f, 0.2f, 0.12f, 0.06f);
            var colors = new[] { ledRed, cyanGlow, greenGlow, amberGlow, purpleGlow };
            for (int i = 0; i < 6; i++)
            {
                var p = At(top, f, -0.16f + i * 0.065f, 0.02f, 0f);
                k.Cylinder(glassSheen, p + Vector3.up * 0.1f, p + Vector3.up * 0.2f, 0.016f, 6, caps: true);
                k.Cylinder(colors[rng.Next(colors.Length)], p, p + Vector3.up * 0.1f, 0.016f, 6, caps: true);
            }
        }

        private void Flasks(FacilityKit k, Vector3 top, Random rng)
        {
            var colors = new[] { cyanGlow, greenGlow, amberGlow, purpleGlow };
            for (int i = 0; i < 3; i++)
            {
                var p = top + V((i - 1) * 0.16f, 0f, (i % 2) * 0.08f);
                var m = colors[rng.Next(colors.Length)];
                k.Cylinder(m, p, p + Vector3.up * 0.05f, 0.07f, 10, caps: true);
                k.Cylinder(m, p + Vector3.up * 0.05f, p + Vector3.up * 0.09f, 0.05f, 10, caps: true);
                k.Cylinder(glassSheen, p + Vector3.up * 0.09f, p + Vector3.up * 0.18f, 0.02f, 8, caps: true);
            }
        }

        private void Centrifuge(FacilityKit k, Vector3 top, int f)
        {
            OBox(k, ceramic, top, f, -0.18f, 0f, -0.18f, 0.18f, 0.2f, 0.18f);
            k.Cylinder(steel, top + Vector3.up * 0.2f, top + Vector3.up * 0.23f, 0.15f, 14, caps: true);
            OBox(k, screenGreen, top, f, -0.1f, 0.1f, 0.18f, 0.02f, 0.15f, 0.185f);
        }

        /// <summary>Geladeira de amostras (várias portas de vidro SR-0n) com o letreiro em cima, na parede d.</summary>
        private bool SpecimenFridge(FacilityKit k, DepthsNode n, int d, float half, float u, int doors, int seed)
        {
            half = Wd(d, half);
            float w = doors * 0.9f / 2f;
            if (!OffDoor(n, d, u, w) || !Claim(S(d, u - w - 0.2f, 0f, half - 2.0f), S(d, u + w + 0.2f, 0f, half)))
            {
                return false;
            }
            var inward = -DirVec(d);
            WBox(k, whitePanel, d, u - w, 0f, half - 0.95f, u + w, 2.45f, half);
            WBox(k, whitePanel, d, u - w - 0.05f, 2.45f, half - 1.0f, u + w + 0.05f, 2.95f, half);
            k.Label("SPECIMEN REFRIGERATION", S(d, u, 2.7f, half - 1.005f), inward, Mathf.Min(w * 2f - 0.2f, 2.6f), new Color(0.15f, 0.25f, 0.3f), seed, wear: 0.03f);
            for (int i = 0; i < doors; i++)
            {
                float du = u - w + 0.45f + i * 0.9f;
                k.Quad(cooler, S(d, du, 1.2f, half - 0.955f), inward, 0.78f, 1.95f);
                WBox(k, steel, d, du + 0.3f, 0.9f, half - 1.0f, du + 0.34f, 1.6f, half - 0.95f);
                k.Label($"SR-0{i + 1}", S(d, du, 2.3f, half - 0.956f), inward, 0.35f, new Color(0.15f, 0.25f, 0.3f), seed + 1 + i, wear: 0.03f);
            }
            k.Point(S(d, u, 1.3f, half - 1.6f), new Color(0.75f, 0.9f, 1f), 30f, 3.5f, false);
            k.Collider(Vector3.Min(S(d, u - w, 0f, half - 0.95f), S(d, u + w, 2.95f, half)), Vector3.Max(S(d, u - w, 0f, half - 0.95f), S(d, u + w, 2.95f, half)));
            return true;
        }

        /// <summary>Freezer criogênico horizontal (tampa com gelo, puxador, rótulo).</summary>
        private bool ChestFreezer(FacilityKit k, Vector3 c, int f, int seed)
        {
            if (!OClaim(c, f, -1.1f, -0.7f, 1.1f, 1.2f))
            {
                return false;
            }
            OBox(k, whitePanel, c, f, -0.9f, 0f, -0.45f, 0.9f, 0.85f, 0.45f);
            OBox(k, frosted, c, f, -0.85f, 0.85f, -0.4f, 0.85f, 0.95f, 0.4f);
            OBox(k, steel, c, f, -0.4f, 0.7f, 0.45f, 0.4f, 0.76f, 0.5f);
            OBox(k, screenStatusCyan, c, f, 0.55f, 0.55f, 0.45f, 0.8f, 0.7f, 0.455f);
            k.Label("CRYO", At(c, f, -0.5f, 0.45f, 0.456f), DirVec(f), 0.45f, new Color(0.15f, 0.25f, 0.3f), seed);
            OCol(k, c, f, -0.9f, 0f, -0.45f, 0.9f, 0.95f, 0.45f);
            return true;
        }

        /// <summary>Capela de exaustão de laboratório (vidro meio aberto, luz dentro, duto até o teto), na parede d.</summary>
        private bool FumeHood(FacilityKit k, DepthsNode n, int d, float half, float u, float ceiling)
        {
            half = Wd(d, half);
            if (!OffDoor(n, d, u, 1.0f) || !Claim(S(d, u - 1.0f, 0f, half - 1.9f), S(d, u + 1.0f, 0f, half)))
            {
                return false;
            }
            var inward = -DirVec(d);
            WBox(k, whitePanel, d, u - 0.9f, 0f, half - 0.85f, u + 0.9f, 0.9f, half);
            WBox(k, steel, d, u - 0.92f, 0.9f, half - 0.9f, u + 0.92f, 0.95f, half);
            WBox(k, whitePanel, d, u - 0.9f, 0.95f, half - 0.85f, u - 0.8f, 2.3f, half);
            WBox(k, whitePanel, d, u + 0.8f, 0.95f, half - 0.85f, u + 0.9f, 2.3f, half);
            WBox(k, whitePanel, d, u - 0.9f, 2.3f, half - 0.85f, u + 0.9f, 2.6f, half);
            WBox(k, ceramic, d, u - 0.8f, 0.95f, half - 0.05f, u + 0.8f, 2.3f, half);
            k.Quad(glassStreak, S(d, u, 1.95f, half - 0.84f), inward, 1.6f, 0.7f);
            WBox(k, steel, d, u - 0.8f, 1.58f, half - 0.88f, u + 0.8f, 1.62f, half - 0.82f);
            WBox(k, tube, d, u - 0.6f, 2.25f, half - 0.5f, u + 0.6f, 2.28f, half - 0.3f);
            Flasks(k, S(d, u - 0.3f, 0.95f, half - 0.45f), new Random((int)(u * 100f)));
            k.Point(S(d, u, 1.6f, half - 0.5f), new Color(0.9f, 0.95f, 1f), 15f, 2.5f, false);
            if (ceiling > 3f)
            {
                k.Cylinder(steel, S(d, u, 2.6f, half - 0.45f), S(d, u, ceiling, half - 0.45f), 0.25f, 12);
            }
            k.Collider(Vector3.Min(S(d, u - 0.9f, 0f, half - 0.85f), S(d, u + 0.9f, 2.6f, half)), Vector3.Max(S(d, u - 0.9f, 0f, half - 0.85f), S(d, u + 0.9f, 2.6f, half)));
            return true;
        }

        /// <summary>Cadeira de procedimento reclinada (assento, encosto inclinado, apoio de pernas, braços com tiras).</summary>
        private bool ProcedureChair(FacilityKit k, Vector3 c, int f)
        {
            if (!OClaim(c, f, -0.9f, -1.3f, 0.9f, 1.4f))
            {
                return false;
            }
            var rot = Quaternion.LookRotation(DirVec(f));
            k.Cylinder(steel, c, c + Vector3.up * 0.08f, 0.35f, 14, caps: true);
            k.Cylinder(steel, c, c + Vector3.up * 0.55f, 0.08f, 10);
            k.RotBox(rubber, c + Vector3.up * 0.62f, rot, V(0.6f, 0.14f, 0.6f));
            k.RotBox(rubber, c + rot * V(0f, 0.95f, -0.5f), rot * Quaternion.Euler(-55f, 0f, 0f), V(0.58f, 0.14f, 0.9f));
            k.RotBox(rubber, c + rot * V(0f, 0.42f, 0.6f), rot * Quaternion.Euler(35f, 0f, 0f), V(0.55f, 0.12f, 0.7f));
            foreach (float s in new[] { -1f, 1f })
            {
                k.RotBox(steel, c + rot * V(s * 0.36f, 0.82f, 0f), rot, V(0.1f, 0.06f, 0.55f));
                k.RotBox(black, c + rot * V(s * 0.36f, 0.86f, 0.1f), rot, V(0.12f, 0.03f, 0.08f));
            }
            k.RotBox(black, c + rot * V(0f, 0.5f, 0.72f), rot * Quaternion.Euler(35f, 0f, 0f), V(0.6f, 0.04f, 0.08f));
            RotCollider(k, c + Vector3.up * 0.6f, rot, V(0.75f, 1.2f, 1.7f));
            return true;
        }

        /// <summary>Partição de vidro de a até b (montantes de aço, reflexos dos dois lados, colisão).</summary>
        private void GlassPanel(FacilityKit k, Vector3 a, Vector3 b, float y0, float y1, Material frame = null)
        {
            var d = b - a;
            float len = d.magnitude;
            if (len < 0.05f)
            {
                return;
            }
            var dir = d / len;
            var nrm = Vector3.Cross(Vector3.up, dir);
            var mid = (a + b) / 2f + Vector3.up * ((y0 + y1) / 2f);
            k.Quad(glassStreak, mid + nrm * 0.01f, nrm, len, y1 - y0);
            k.Quad(glassStreak, mid - nrm * 0.01f, -nrm, len, y1 - y0);
            var rot = Quaternion.LookRotation(dir);
            var fm = frame ?? steel;
            k.RotBox(fm, (a + b) / 2f + Vector3.up * (y0 - 0.04f), rot, V(0.08f, 0.08f, len));
            k.RotBox(fm, (a + b) / 2f + Vector3.up * (y1 + 0.04f), rot, V(0.08f, 0.08f, len));
            int posts = Mathf.Max(1, Mathf.CeilToInt(len / 2.2f));
            for (int i = 0; i <= posts; i++)
            {
                var p = a + d * ((float)i / posts);
                k.Box(fm, p + V(-0.05f, y0 - 0.08f, -0.05f), p + V(0.05f, y1 + 0.08f, 0.05f));
            }
            RotCollider(k, mid, rot, V(0.1f, y1 - y0 + 0.16f, len));
        }

        /// <summary>Câmara de vidro fechada (contenção / câmara de teste): base, quatro paredes de vidro, teto, faixa com o nome.</summary>
        private bool GlassRoom(FacilityKit k, Vector3 min, Vector3 max, float height, string label, int labelSide, int seed, Color light)
        {
            if (!Claim(min - V(0.5f, 0f, 0.5f), max + V(0.5f, 0f, 0.5f)))
            {
                return false;
            }
            var corners = new[] { V(min.x, 0f, min.z), V(max.x, 0f, min.z), V(max.x, 0f, max.z), V(min.x, 0f, max.z) };
            for (int i = 0; i < 4; i++)
            {
                var a = corners[i];
                var b = corners[(i + 1) % 4];
                k.Box(whitePanel, Vector3.Min(a, b) - V(0.06f, 0f, 0.06f), Vector3.Max(a, b) + V(0.06f, 0.35f, 0.06f));
                GlassPanel(k, a, b, 0.35f, height - 0.35f, whitePanel);
            }
            k.Box(whitePanel, V(min.x - 0.08f, height - 0.35f, min.z - 0.08f), V(max.x + 0.08f, height, max.z + 0.08f));
            k.Box(tube, V((min.x + max.x) / 2f - 0.6f, height - 0.37f, (min.z + max.z) / 2f - 0.15f), V((min.x + max.x) / 2f + 0.6f, height - 0.35f, (min.z + max.z) / 2f + 0.15f), Faces.NY);
            k.Point((min + max) / 2f + Vector3.up * (height - 0.8f), light, 90f, 6f, false);
            var center = (min + max) / 2f;
            var outward = DirVec(labelSide);
            float ext = labelSide % 2 == 0 ? (max.z - min.z) / 2f : (max.x - min.x) / 2f;
            float width = labelSide % 2 == 0 ? max.x - min.x : max.z - min.z;
            k.Label(label, center + outward * (ext + 0.09f) + Vector3.up * (height - 0.175f), outward, Mathf.Min(width - 0.4f, 0.22f * label.Length), new Color(0.15f, 0.22f, 0.25f), seed, wear: 0.04f);
            var stripeA = center + outward * (ext + 0.085f) - Vector3.Cross(Vector3.up, outward) * (width / 2f - 0.3f) + Vector3.up * (height - 0.9f);
            var stripeB = stripeA + Vector3.Cross(Vector3.up, outward) * 1.2f + Vector3.up * 0.12f + outward * 0.005f;
            k.Box(cyanGlow, Vector3.Min(stripeA, stripeB), Vector3.Max(stripeA, stripeB));
            return true;
        }

        // ------------------------------------------------------------------ contenção e segurança

        /// <summary>Torre de sensores (pilar escuro com faixa verde acesa, antenas e prato no topo).</summary>
        private bool SensorPylon(FacilityKit k, Vector3 c, float h = 5f)
        {
            if (!Claim(c - V(0.8f, 0f, 0.8f), c + V(0.8f, 0f, 0.8f)))
            {
                return false;
            }
            k.Box(steel, c - V(0.5f, 0f, 0.5f), c + V(0.5f, 0.5f, 0.5f));
            k.Box(darkConcrete, c - V(0.3f, -0.5f, 0.3f), c + V(0.3f, h, 0.3f));
            foreach (var n in new[] { Vector3.forward, Vector3.back, Vector3.left, Vector3.right })
            {
                var p = c + n * 0.301f;
                var t = Vector3.Cross(Vector3.up, n) * 0.06f;
                k.Box(greenGlow, Vector3.Min(p - t + Vector3.up * 1.6f, p + t + Vector3.up * 3.6f + n * 0.01f), Vector3.Max(p - t + Vector3.up * 1.6f, p + t + Vector3.up * 3.6f + n * 0.01f));
            }
            foreach (float y in new[] { 1.3f, 3.9f })
            {
                k.Box(steel, c - V(0.36f, -y, 0.36f), c + V(0.36f, y + 0.2f, 0.36f));
            }
            k.Cylinder(steel, c + Vector3.up * h, c + Vector3.up * (h + 0.3f), 0.35f, 12, caps: true);
            for (int i = 0; i < 3; i++)
            {
                var b = c + V(-0.2f + i * 0.2f, h + 0.3f, (i - 1) * 0.12f);
                k.Cylinder(black, b, b + Vector3.up * (0.9f + i * 0.35f), 0.02f, 6, caps: true);
            }
            k.RotBox(ceramic, c + V(0.3f, h + 0.1f, 0f), Quaternion.Euler(0f, 0f, -40f), V(0.04f, 0.5f, 0.5f));
            k.Point(c + Vector3.up * 2.6f + Vector3.forward * 0.6f, new Color(0.5f, 1f, 0.6f), 25f, 4f, false);
            k.Collider(c - V(0.5f, 0f, 0.5f), c + V(0.5f, h + 0.3f, 0.5f));
            return true;
        }

        /// <summary>
        /// Contêiner anômalo selado: base e tampa de aço, cilindro com o conteúdo aceso (verde/roxo), grades, luz.
        /// Sem reservar espaço (quem chama reserva).
        /// </summary>
        private void AnomalyContainer(FacilityKit k, Vector3 floor, Material glow, Color light, float h = 1.7f, bool cracked = false)
        {
            k.Cylinder(steel, floor, floor + Vector3.up * 0.4f, 0.55f, 16, caps: true);
            k.Cylinder(yellowPipe, floor + Vector3.up * 0.32f, floor + Vector3.up * 0.4f, 0.57f, 16);
            if (!cracked)
            {
                k.Cylinder(glow, floor + Vector3.up * 0.4f, floor + Vector3.up * (0.4f + h), 0.42f, 16, caps: true);
            }
            else
            {
                k.Cylinder(glow, floor + Vector3.up * 0.4f, floor + Vector3.up * 0.65f, 0.42f, 16, caps: true);
                for (int i = 0; i < 5; i++)
                {
                    float a = i * 1.3f;
                    k.RotBox(glassSheen, floor + V(Mathf.Cos(a) * 0.42f, 0.9f + (i % 2) * 0.3f, Mathf.Sin(a) * 0.42f), Quaternion.Euler(0f, -a * Mathf.Rad2Deg, 10f * i), V(0.02f, 0.5f, 0.25f));
                }
            }
            k.Cylinder(steel, floor + Vector3.up * (0.4f + h), floor + Vector3.up * (0.65f + h), 0.5f, 16, caps: true);
            for (int i = 0; i < 4; i++)
            {
                float a = i * Mathf.PI / 2f + Mathf.PI / 4f;
                var p = floor + V(Mathf.Cos(a), 0f, Mathf.Sin(a)) * 0.47f;
                k.Box(steel, p + V(-0.04f, 0.4f, -0.04f), p + V(0.04f, 0.4f + h, 0.04f));
            }
            k.Point(floor + Vector3.up * (0.4f + h * 0.5f), light, 45f, 5f, false);
        }

        /// <summary>Gaiola de quarentena (tela de arame com montantes listrados) com um contêiner anômalo dentro e a placa.</summary>
        private bool QuarantineCage(FacilityKit k, Vector3 c, int f, string label, Material glow, Color light, int seed, bool broken)
        {
            const float w = 1.25f, h = 3.0f;
            if (!OClaim(c, f, -w - 0.5f, -w - 0.5f, w + 0.5f, w + 1.2f))
            {
                return false;
            }
            OBox(k, steel, c, f, -w, 0f, -w, w, 0.08f, w);
            foreach (float su in new[] { -1f, 1f })
            {
                foreach (float sv in new[] { -1f, 1f })
                {
                    OBox(k, hazard, c, f, su * w - 0.06f, 0f, sv * w - 0.06f, su * w + 0.06f, h, sv * w + 0.06f);
                }
            }
            OBox(k, steel, c, f, -w, h - 0.1f, -w, w, h, w);
            for (int s = 0; s < 4; s++)
            {
                if (broken && s == 0)
                {
                    // a tela da frente foi arrancada: pedaço torto no chão
                    k.RotBox(chain, At(c, f, 0.2f, 0.06f, w + 0.9f), Quaternion.LookRotation(DirVec(f)) * Quaternion.Euler(84f, 15f, 0f), V(2.2f, 2.4f, 0.03f));
                    continue;
                }
                int dd = (f + s) % 4;
                var a = c + DirVec(dd) * w - Vector3.Cross(Vector3.up, DirVec(dd)) * w;
                var b = c + DirVec(dd) * w + Vector3.Cross(Vector3.up, DirVec(dd)) * w;
                k.Box(chain, Vector3.Min(a, b) - V(0.015f, -0.1f, 0.015f), Vector3.Max(a, b) + V(0.015f, h - 0.12f, 0.015f));
                k.Collider(Vector3.Min(a, b) - V(0.05f, 0f, 0.05f), Vector3.Max(a, b) + V(0.05f, h, 0.05f));
            }
            AnomalyContainer(k, c + Vector3.up * 0.08f, glow, light, 1.6f, broken);
            var plate = At(c, f, 0f, h + 0.35f, w + 0.07f);
            OBox(k, kit.Plain("CagePlate", new Color(0.85f, 0.83f, 0.78f)), c, f, -0.8f, h + 0.05f, w + 0.02f, 0.8f, h + 0.65f, w + 0.06f);
            k.Label(label, plate, DirVec(f), 1.4f, new Color(0.1f, 0.1f, 0.1f), seed, wear: 0.1f);
            return true;
        }

        // ------------------------------------------------------------------ computação e arquivos

        /// <summary>Rack de computador antigo (bege, frente de leds âmbar, venezianas, faixa marrom), de frente para f.</summary>
        private bool RetroRack(FacilityKit k, Vector3 c, int f, float h = 2.3f, bool claim = true)
        {
            if (claim && !OClaim(c, f, -0.65f, -0.6f, 0.65f, 1.2f))
            {
                return false;
            }
            OBox(k, beige, c, f, -0.45f, 0f, -0.4f, 0.45f, h, 0.4f);
            OBox(k, black, c, f, -0.38f, 0.35f, 0.4f, 0.38f, h - 0.3f, 0.402f);
            k.Quad(rackLedMat, At(c, f, 0f, (h + 0.05f) / 2f, 0.405f), DirVec(f), 0.7f, h - 0.75f);
            for (int i = 0; i < 4; i++)
            {
                OBox(k, black, c, f, -0.35f, 0.08f + i * 0.06f, 0.4f, 0.35f, 0.1f + i * 0.06f, 0.404f);
            }
            OBox(k, brownStripe, c, f, -0.45f, h - 0.22f, 0.4f, 0.45f, h - 0.16f, 0.403f);
            OBox(k, orangeStripe, c, f, -0.45f, h - 0.14f, 0.4f, 0.45f, h - 0.11f, 0.403f);
            OCol(k, c, f, -0.45f, 0f, -0.4f, 0.45f, h, 0.4f);
            return true;
        }

        private bool RetroRackWall(FacilityKit k, DepthsNode n, int d, float half, float u)
        {
            half = Wd(d, half);
            if (!OffDoor(n, d, u, 0.5f))
            {
                return false;
            }
            return RetroRack(k, S(d, u, 0f, half - 0.42f), (d + 2) % 4);
        }

        /// <summary>Estante de fitas (caixas de fita e carretéis), na parede d.</summary>
        private bool TapeShelf(FacilityKit k, DepthsNode n, int d, float half, float u, Random rng)
        {
            half = Wd(d, half);
            if (!OffDoor(n, d, u, 1.0f) || !Claim(S(d, u - 1.0f, 0f, half - 1.4f), S(d, u + 1.0f, 0f, half)))
            {
                return false;
            }
            var inward = -DirVec(d);
            var t = Vector3.Cross(Vector3.up, inward);
            WBox(k, steel, d, u - 0.95f, 0f, half - 0.5f, u - 0.9f, 2.4f, half);
            WBox(k, steel, d, u + 0.9f, 0f, half - 0.5f, u + 0.95f, 2.4f, half);
            for (int s = 0; s < 5; s++)
            {
                float y = 0.15f + s * 0.48f;
                WBox(k, steel, d, u - 0.9f, y, half - 0.5f, u + 0.9f, y + 0.03f, half);
                for (int i = 0; i < 7; i++)
                {
                    if (rng.NextDouble() < 0.2)
                    {
                        continue;
                    }
                    var p = S(d, u - 0.75f + i * 0.25f, y + 0.03f, half - 0.25f);
                    if (rng.NextDouble() < 0.5)
                    {
                        // carretel de pé
                        k.Cylinder(black, p + Vector3.up * 0.17f - t * 0.02f, p + Vector3.up * 0.17f + t * 0.02f, 0.16f, 14, caps: true);
                        k.Cylinder(steel, p + Vector3.up * 0.17f - t * 0.025f, p + Vector3.up * 0.17f + t * 0.025f, 0.04f, 8, caps: true);
                    }
                    else
                    {
                        k.Box(rng.NextDouble() < 0.5 ? beige : black, p - t * 0.1f - inward * 0.18f, p + t * 0.1f + inward * 0.18f + Vector3.up * 0.34f);
                    }
                }
            }
            k.Collider(Vector3.Min(S(d, u - 0.95f, 0f, half - 0.5f), S(d, u + 0.95f, 2.4f, half)), Vector3.Max(S(d, u - 0.95f, 0f, half - 0.5f), S(d, u + 0.95f, 2.4f, half)));
            return true;
        }

        /// <summary>Arquivo de fichas (móvel de madeira com gavetinhas e puxadores de latão), na parede d.</summary>
        private bool CardCatalog(FacilityKit k, DepthsNode n, int d, float half, float u)
        {
            half = Wd(d, half);
            if (!OffDoor(n, d, u, 0.7f) || !Claim(S(d, u - 0.7f, 0f, half - 1.4f), S(d, u + 0.7f, 0f, half)))
            {
                return false;
            }
            WBox(k, furnWood, d, u - 0.6f, 0f, half - 0.55f, u + 0.6f, 1.35f, half);
            for (int row = 0; row < 6; row++)
            {
                for (int col = 0; col < 4; col++)
                {
                    float du = u - 0.45f + col * 0.3f, y = 0.2f + row * 0.19f;
                    WBox(k, furnWood, d, du - 0.13f, y, half - 0.565f, du + 0.13f, y + 0.16f, half - 0.55f);
                    WBox(k, brass, d, du - 0.03f, y + 0.06f, half - 0.58f, du + 0.03f, y + 0.09f, half - 0.565f);
                }
            }
            k.Collider(Vector3.Min(S(d, u - 0.6f, 0f, half - 0.55f), S(d, u + 0.6f, 1.35f, half)), Vector3.Max(S(d, u - 0.6f, 0f, half - 0.55f), S(d, u + 0.6f, 1.35f, half)));
            return true;
        }

        /// <summary>Balcão de recepção (frente alta, mesa atrás com CRT, telefone, campainha, papéis, cadeira).</summary>
        private bool ReceptionDesk(FacilityKit k, Vector3 c, int f, Random rng)
        {
            if (!OClaim(c, f, -2.0f, -1.8f, 2.0f, 1.0f))
            {
                return false;
            }
            OBox(k, furnWood, c, f, -1.6f, 0f, 0.3f, 1.6f, 1.15f, 0.45f);
            OBox(k, beige, c, f, -1.7f, 1.15f, 0.2f, 1.7f, 1.2f, 0.6f);
            OBox(k, furnWood, c, f, -1.6f, 0f, -0.5f, -1.45f, 0.8f, 0.3f);
            OBox(k, furnWood, c, f, 1.45f, 0f, -0.5f, 1.6f, 0.8f, 0.3f);
            OBox(k, beige, c, f, -1.6f, 0.8f, -0.55f, 1.6f, 0.85f, 0.3f);
            OCol(k, c, f, -1.7f, 0f, -0.55f, 1.7f, 1.2f, 0.6f);
            var top = At(c, f, 0f, 0.85f, -0.15f);
            Crt(k, At(c, f, -0.6f, 0.85f, -0.15f), (f + 2) % 4, screens[0]);
            Phone(k, At(c, f, 0.5f, 0.85f, -0.1f), (f + 2) % 4);
            k.Cylinder(brass, At(c, f, 1.2f, 1.2f, 0.4f), At(c, f, 1.2f, 1.26f, 0.4f), 0.06f, 10, caps: true);
            for (int i = 0; i < 3; i++)
            {
                k.RotBox(paper, top + Vector3.up * (0.003f + i * 0.003f) + DirVec(f) * Rnd(rng, -0.1f, 0.1f) + Vector3.Cross(Vector3.up, DirVec(f)) * Rnd(rng, 0.8f, 1.2f), Quaternion.Euler(0f, rng.Next(360), 0f), V(0.3f, 0.004f, 0.42f));
            }
            Chair(k, At(c, f, -0.2f, 0f, -1.2f), Quaternion.LookRotation(DirVec(f)).eulerAngles.y, knocked: rng.NextDouble() < 0.3);
            return true;
        }

        /// <summary>Telefone antigo de mesa (base, fone, fio).</summary>
        private void Phone(FacilityKit k, Vector3 top, int f)
        {
            OBox(k, black, top, f, -0.12f, 0f, -0.1f, 0.12f, 0.08f, 0.12f);
            OBox(k, black, top, f, -0.14f, 0.09f, -0.03f, 0.14f, 0.13f, 0.03f);
            OBox(k, black, top, f, -0.15f, 0.08f, -0.05f, -0.1f, 0.14f, 0.05f);
            OBox(k, black, top, f, 0.1f, 0.08f, -0.05f, 0.15f, 0.14f, 0.05f);
            OBox(k, steel, top, f, -0.06f, 0.081f, 0.03f, 0.06f, 0.083f, 0.1f);
            k.Beam(rubber, At(top, f, -0.13f, 0.05f, -0.05f), At(top, f, -0.25f, 0.01f, -0.1f), 0.012f);
        }

        /// <summary>Fileira de pastas de pé em cima de uma mesa.</summary>
        private void BinderRow(FacilityKit k, Vector3 top, int f, int count, Random rng)
        {
            var colors = new[] { brownStripe, black, redBody, kit.Plain("BinderBlue", new Color(0.15f, 0.2f, 0.35f)), beige };
            for (int i = 0; i < count; i++)
            {
                OBox(k, colors[rng.Next(colors.Length)], top, f, -count * 0.04f + i * 0.08f, 0f, -0.14f, -count * 0.04f + i * 0.08f + 0.07f, 0.32f, 0.14f);
            }
        }

        private void Mug(FacilityKit k, Vector3 top)
        {
            k.Cylinder(ceramic, top, top + Vector3.up * 0.11f, 0.045f, 10, caps: true);
            k.Box(ceramic, top + V(0.04f, 0.03f, -0.01f), top + V(0.07f, 0.08f, 0.01f));
        }

        /// <summary>Impressora matricial na mesa, com a fita de papel caindo e dobrando no chão.</summary>
        private void DotPrinter(FacilityKit k, Vector3 top, int f, Random rng)
        {
            OBox(k, beige, top, f, -0.3f, 0f, -0.2f, 0.3f, 0.16f, 0.2f);
            OBox(k, black, top, f, -0.22f, 0.16f, -0.05f, 0.22f, 0.17f, 0.05f);
            // papel saindo pela frente e caindo até o chão (sanfona)
            var lip = At(top, f, 0f, 0.15f, 0.22f);
            k.RotBox(paper, lip + DirVec(f) * 0.05f + Vector3.down * 0.02f, Quaternion.LookRotation(DirVec(f)) * Quaternion.Euler(20f, 0f, 0f), V(0.38f, 0.004f, 0.12f));
            float drop = top.y;
            k.RotBox(paper, lip + DirVec(f) * 0.12f + Vector3.down * (drop / 2f), Quaternion.LookRotation(DirVec(f)) * Quaternion.Euler(84f, 0f, 0f), V(0.38f, 0.004f, drop));
            var floor = new Vector3(lip.x, 0.01f, lip.z) + DirVec(f) * 0.25f;
            for (int i = 0; i < 6; i++)
            {
                k.RotBox(paper, floor + DirVec(f) * (i * 0.3f) + Vector3.up * (i % 2 == 0 ? 0.01f : 0.04f), Quaternion.LookRotation(DirVec(f)) * Quaternion.Euler(i % 2 == 0 ? 8f : -8f, rng.Next(-4, 4), 0f), V(0.38f, 0.004f, 0.3f));
            }
        }

        // ------------------------------------------------------------------ experimentos físicos

        /// <summary>Emissor de campo no teto: carcaça octogonal, disco aceso por baixo, hastes, luz descendo.</summary>
        private void FieldEmitter(FacilityKit k, Vector3 ceiling, float r, Material glow, Color light, float candela)
        {
            var bottom = ceiling + Vector3.down * 0.9f;
            k.Cylinder(steel, bottom + Vector3.up * 0.15f, ceiling + Vector3.down * 0.3f, r, 8, caps: true);
            k.Cylinder(steel, bottom, bottom + Vector3.up * 0.15f, r + 0.15f, 8, caps: true);
            k.Cylinder(glow, bottom + Vector3.down * 0.02f, bottom, r * 0.75f, 16, caps: true);
            k.Cylinder(black, bottom + Vector3.down * 0.03f, bottom + Vector3.down * 0.02f, r * 0.35f, 12, caps: true);
            for (int i = 0; i < 8; i++)
            {
                float a = (i + 0.5f) * Mathf.PI / 4f;
                var p = bottom + V(Mathf.Cos(a), 0f, Mathf.Sin(a)) * (r * 0.92f) + Vector3.down * 0.02f;
                k.Box(glow, p - V(0.06f, 0.02f, 0.06f), p + V(0.06f, 0f, 0.06f));
            }
            for (int i = 0; i < 3; i++)
            {
                float a = i * Mathf.PI * 2f / 3f;
                var p = V(Mathf.Cos(a), 0f, Mathf.Sin(a)) * (r * 0.6f);
                k.Cylinder(steel, ceiling + p + Vector3.down * 0.3f, ceiling + p, 0.05f, 6);
            }
            k.Spot(bottom + Vector3.down * 0.1f, Vector3.down, light, candela, 18f, 80f, false);
        }

        /// <summary>Plataforma de teste inclinável (T-0n): base hidráulica, pistões, laje inclinada com faixa de perigo.</summary>
        private bool TestPlatform(FacilityKit k, Vector3 c, int f, string label, int seed, float tilt)
        {
            if (!OClaim(c, f, -2.3f, -1.9f, 2.3f, 1.9f))
            {
                return false;
            }
            OBox(k, steel, c, f, -1.1f, 0f, -0.9f, 1.1f, 0.55f, 0.9f);
            OBox(k, hazard, c, f, -1.11f, 0.05f, -0.91f, 1.11f, 0.2f, 0.91f);
            OCol(k, c, f, -1.1f, 0f, -0.9f, 1.1f, 0.55f, 0.9f);
            var rot = Quaternion.LookRotation(DirVec(f)) * Quaternion.Euler(-tilt, 0f, 0f);
            var center = c + Vector3.up * 1.35f;
            foreach (float s in new[] { -0.7f, 0.7f })
            {
                var basePt = At(c, f, s, 0.55f, 0.2f);
                var top = center + rot * V(s, -0.15f, 0.2f);
                k.Cylinder(steel, basePt, top, 0.13f, 10);
                k.Cylinder(yellowPipe, basePt, Vector3.Lerp(basePt, top, 0.45f), 0.17f, 10);
            }
            k.Box(steel, At(c, f, -0.25f, 0.55f, -0.85f), At(c, f, 0.25f, 1.1f, -0.5f));
            k.RotBox(steel, center, rot, V(3.8f, 0.28f, 2.8f));
            k.RotBox(grate, center + rot * V(0f, 0.15f, 0f), rot, V(3.5f, 0.02f, 2.5f));
            foreach (float s in new[] { -1f, 1f })
            {
                k.RotBox(hazard, center + rot * V(0f, 0.15f, s * 1.33f), rot, V(3.8f, 0.03f, 0.14f));
            }
            k.Label(label, center + rot * V(1.25f, 0f, 1.41f), rot * Vector3.forward, 0.7f, Ink, seed);
            RotCollider(k, center, rot, V(3.8f, 0.3f, 2.8f), k.GrateTag);
            return true;
        }

        /// <summary>Rack de instrumentos (aparelhos com telinhas, botões e leds) na parede d.</summary>
        private bool InstrumentRack(FacilityKit k, DepthsNode n, int d, float half, float u, Random rng)
        {
            half = Wd(d, half);
            if (!OffDoor(n, d, u, 0.6f) || !Claim(S(d, u - 0.65f, 0f, half - 1.5f), S(d, u + 0.65f, 0f, half)))
            {
                return false;
            }
            var inward = -DirVec(d);
            WBox(k, black, d, u - 0.55f, 0f, half - 0.75f, u + 0.55f, 2.3f, half);
            for (int i = 0; i < 5; i++)
            {
                float y = 0.2f + i * 0.42f;
                var body = i % 2 == 0 ? steel : beige;
                WBox(k, body, d, u - 0.5f, y, half - 0.77f, u + 0.5f, y + 0.36f, half - 0.75f);
                if (rng.NextDouble() < 0.7)
                {
                    k.Quad(rng.NextDouble() < 0.5 ? screenWaveAmber : screens[rng.Next(screens.Length)], S(d, u - 0.18f, y + 0.18f, half - 0.775f), inward, 0.4f, 0.26f);
                }
                for (int b = 0; b < 3; b++)
                {
                    WBox(k, b == 0 ? ledRed : black, d, u + 0.12f + b * 0.11f, y + 0.12f, half - 0.785f, u + 0.18f + b * 0.11f, y + 0.18f, half - 0.775f);
                }
            }
            k.Collider(Vector3.Min(S(d, u - 0.55f, 0f, half - 0.77f), S(d, u + 0.55f, 2.3f, half)), Vector3.Max(S(d, u - 0.55f, 0f, half - 0.77f), S(d, u + 0.55f, 2.3f, half)));
            return true;
        }

        /// <summary>Maleta de pesquisa (caixa rígida oliva com travas e o logo); às vezes uma menor em cima.</summary>
        private bool ResearchCrate(FacilityKit k, Vector3 c, int f, Random rng)
        {
            if (!OClaim(c, f, -0.85f, -0.7f, 0.85f, 0.7f))
            {
                return false;
            }
            void Case(Vector3 b, float w, float h, float dp)
            {
                OBox(k, olive, b, f, -w, 0f, -dp, w, h, dp);
                OBox(k, black, b, f, -w - 0.005f, h * 0.62f, -dp - 0.005f, w + 0.005f, h * 0.66f, dp + 0.005f);
                foreach (float s in new[] { -0.6f, 0.6f })
                {
                    OBox(k, steel, b, f, s * w - 0.05f, h * 0.55f, dp, s * w + 0.05f, h * 0.72f, dp + 0.03f);
                }
                for (int i = 0; i < 3; i++)
                {
                    OBox(k, kit.Plain("LogoPale", new Color(0.7f, 0.68f, 0.6f)), b, f, -0.12f + i * 0.09f, h * 0.2f, dp, -0.06f + i * 0.09f, h * (0.3f + i * 0.06f), dp + 0.004f);
                }
            }
            Case(c, 0.6f, 0.55f, 0.42f);
            float top = 0.55f;
            if (rng.NextDouble() < 0.55)
            {
                Case(At(c, f, Rnd(rng, -0.1f, 0.1f), top, 0f), 0.45f, 0.4f, 0.32f);
                top += 0.4f;
            }
            OCol(k, c, f, -0.6f, 0f, -0.42f, 0.6f, top, 0.42f);
            return true;
        }

        /// <summary>Pilha de caixas de som (cols x rows), de frente para f, com a armação.</summary>
        private bool SpeakerStack(FacilityKit k, Vector3 c, int f, int cols, int rows)
        {
            const float s = 1.0f, dp = 0.8f;
            float w = cols * s / 2f;
            if (!OClaim(c, f, -w - 0.4f, -dp / 2f - 0.4f, w + 0.4f, dp / 2f + 1.2f))
            {
                return false;
            }
            var fwd = DirVec(f);
            for (int col = 0; col < cols; col++)
            {
                for (int row = 0; row < rows; row++)
                {
                    float u = -w + s * (col + 0.5f), y = s * row;
                    OBox(k, black, c, f, u - s / 2f + 0.02f, y + 0.02f, -dp / 2f, u + s / 2f - 0.02f, y + s - 0.02f, dp / 2f);
                    var cone = At(c, f, u, y + s / 2f, dp / 2f);
                    k.Cylinder(steel, cone, cone + fwd * 0.02f, 0.4f, 18);
                    k.Cylinder(kit.Plain("SpeakerCone", new Color(0.08f, 0.08f, 0.08f)), cone - fwd * 0.12f, cone + fwd * 0.005f, 0.36f, 18, caps: true);
                    k.Cylinder(rubber, cone - fwd * 0.1f, cone + fwd * 0.02f, 0.1f, 10, caps: true);
                }
            }
            float h = rows * s;
            foreach (float su in new[] { -1f, 1f })
            {
                OBox(k, steel, c, f, su * (w + 0.05f) - 0.05f, 0f, -dp / 2f - 0.05f, su * (w + 0.05f) + 0.05f, h + 0.3f, -dp / 2f + 0.05f);
                OBox(k, steel, c, f, su * (w + 0.05f) - 0.05f, 0f, dp / 2f - 0.05f, su * (w + 0.05f) + 0.05f, h + 0.3f, dp / 2f + 0.05f);
            }
            OBox(k, steel, c, f, -w - 0.1f, h + 0.2f, -dp / 2f - 0.05f, w + 0.1f, h + 0.3f, dp / 2f + 0.05f);
            OCol(k, c, f, -w - 0.1f, 0f, -dp / 2f - 0.05f, w + 0.1f, h + 0.3f, dp / 2f + 0.05f);
            return true;
        }

        /// <summary>Anel de microfones pendurado (aro, cabos até o teto, microfones descendo em alturas diferentes).</summary>
        private void MicRing(FacilityKit k, Vector3 center, float ringY, float ceiling, float r, int mics, Random rng)
        {
            var c = new Vector3(center.x, ringY, center.z);
            const int segs = 20;
            for (int i = 0; i < segs; i++)
            {
                float a0 = i * Mathf.PI * 2f / segs, a1 = (i + 1) * Mathf.PI * 2f / segs;
                k.Beam(steel, c + V(Mathf.Cos(a0), 0f, Mathf.Sin(a0)) * r, c + V(Mathf.Cos(a1), 0f, Mathf.Sin(a1)) * r, 0.07f);
            }
            for (int i = 0; i < 3; i++)
            {
                float a = i * Mathf.PI * 2f / 3f + 0.3f;
                var p = c + V(Mathf.Cos(a), 0f, Mathf.Sin(a)) * r;
                k.Cylinder(rubber, p, new Vector3(p.x * 0.7f + center.x * 0.3f, ceiling, p.z * 0.7f + center.z * 0.3f), 0.015f, 5);
            }
            for (int i = 0; i < mics; i++)
            {
                float a = (i + 0.5f) * Mathf.PI * 2f / mics;
                var top = c + V(Mathf.Cos(a), 0f, Mathf.Sin(a)) * r;
                float drop = Rnd(rng, 0.6f, 2.2f);
                var m = top + Vector3.down * drop;
                k.Cylinder(rubber, top, m, 0.012f, 5);
                k.Cylinder(black, m, m + Vector3.down * 0.3f, 0.05f, 10, caps: true);
                k.Cylinder(steel, m + Vector3.down * 0.3f, m + Vector3.down * 0.4f, 0.06f, 10, caps: true);
            }
        }

        /// <summary>Microfone de medição num tripé.</summary>
        private bool MeasureMic(FacilityKit k, Vector3 c)
        {
            if (!Claim(c - V(0.5f, 0f, 0.5f), c + V(0.5f, 0f, 0.5f)))
            {
                return false;
            }
            var head = c + Vector3.up * 1.5f;
            for (int i = 0; i < 3; i++)
            {
                float a = i * Mathf.PI * 2f / 3f;
                k.Beam(black, head + Vector3.down * 0.2f, c + V(Mathf.Cos(a), 0f, Mathf.Sin(a)) * 0.4f, 0.025f);
            }
            k.Cylinder(black, head + Vector3.down * 0.2f, head, 0.02f, 6);
            k.Cylinder(steel, head, head + V(0.25f, 0.1f, 0f), 0.025f, 8, caps: true);
            k.Collider(c - V(0.25f, 0f, 0.25f), c + V(0.25f, 1.6f, 0.25f));
            return true;
        }

        /// <summary>Difusor acústico (ripas de profundidades diferentes) na parede d, de y0 a y1.</summary>
        private void Diffuser(FacilityKit k, int d, float half, float u, float width, float y0, float y1)
        {
            half = Wd(d, half);
            int slats = Mathf.Max(3, Mathf.RoundToInt(width / 0.12f));
            for (int i = 0; i < slats; i++)
            {
                float du = u - width / 2f + (i + 0.5f) * width / slats;
                float depth = 0.08f + 0.2f * Mathf.Abs(Mathf.Sin(i * 1.7f));
                WBox(k, i % 2 == 0 ? furnWood : black, d, du - width / slats / 2f + 0.005f, y0, half - depth, du + width / slats / 2f - 0.005f, y1, half);
            }
        }
    }
}

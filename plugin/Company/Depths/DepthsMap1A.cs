using System.Linq;
using BowserMod.World;
using UnityEngine;
using Faces = BowserMod.Company.FacilityKit.Faces;
using Random = System.Random;

namespace BowserMod.Company
{
    /// <summary>
    /// Salas do mapa 1 feitas à mão (referências de 3/12): acústica, descontaminação, núcleo de servidores e viveiro.
    /// Cada peça tem lugar fixo (nada de props sorteados pelas paredes); o rng só varia detalhes pequenos.
    /// </summary>
    internal partial class DepthsManager
    {
        // ------------------------------------------------------------------ ajudas comuns

        /// <summary>Sólido (com colisão) em coordenadas de parede (u ao longo, v do centro para fora).</summary>
        private void WSolid(FacilityKit k, Material m, int d, float u0, float y0, float v0, float u1, float y1, float v1)
        {
            var a = S(d, u0, y0, v0);
            var b = S(d, u1, y1, v1);
            k.Solid(m, Vector3.Min(a, b), Vector3.Max(a, b));
        }

        private static Vector3 Inward(int d) => -DirVec(d);

        /// <summary>Caixa entre dois cantos quaisquer (ordena min/max).</summary>
        private static void BoxAB(FacilityKit k, Material m, Vector3 a, Vector3 b, Faces faces = Faces.All) => k.Box(m, Vector3.Min(a, b), Vector3.Max(a, b), faces);

        /// <summary>Yaw de quem olha para a parede d.</summary>
        private static float YawTo(int d) => Quaternion.LookRotation(DirVec(d)).eulerAngles.y;

        /// <summary>Direção de +u ao longo da parede d.</summary>
        private static Vector3 AlongU(int d) => S(d, 1f, 0f, 0f) - S(d, 0f, 0f, 0f);

        /// <summary>Revestimento do piso com um buraco quadrado no meio.</summary>
        private void HoleFloorSkin(FacilityKit k, float half, float hole, Material m)
        {
            k.Box(m, V(-half, 0.003f, -half), V(half, 0.004f, -hole), Faces.PY);
            k.Box(m, V(-half, 0.003f, hole), V(half, 0.004f, half), Faces.PY);
            k.Box(m, V(-half, 0.003f, -hole), V(-hole, 0.004f, hole), Faces.PY);
            k.Box(m, V(hole, 0.003f, -hole), V(half, 0.004f, hole), Faces.PY);
        }

        // ------------------------------------------------------------------ 3. câmara de ressonância acústica

        /// <summary>
        /// Câmara acústica da referência 3: poço de ressonância de verdade no meio (5,5 m, cunhas nas paredes, o
        /// emissor no fundo, uma escada para sair e alguém que não saiu), corrimão octogonal com um portão, anel de
        /// microfones, holofotes no poço, torres de caixas de som nos quatro lados, a cela de teste anecoica atrás do
        /// vidro, a porta blindada, a mesa de controle com as ondas na tela, painéis oliva e defletores no teto.
        /// </summary>
        private void BuildAcousticLab(FacilityKit k, DepthsNode n, float half, float height, Random rng)
        {
            const float pit = 4.6f, depth = 5.5f;
            Shell(k, n, half, height, darkConcrete, sealedDoors: false, pit: pit);
            HoleFloorSkin(k, half, pit, darkConcrete);
            RoomBand(k, n, half, darkConcrete, 0f, 1.3f, 0.03f);
            RoomSkin(k, n, half, acousticMat, 1.3f, height - 0.8f);
            RoomBand(k, n, half, orangeGlow, 1.3f, 1.34f, 0.035f);
            var warm = new Color(1f, 0.93f, 0.8f);
            var orange = new Color(1f, 0.55f, 0.2f);
            for (float x = -half + 0.7f; x < half - 0.4f; x += 1.1f)
            {
                k.Box(rubber, V(x - 0.05f, height - 1.5f, -half), V(x + 0.05f, height - 0.02f, half));
            }

            // --- o poço
            for (int d = 0; d < 4; d++)
            {
                WSolid(k, darkConcrete, d, -pit - 0.3f, -depth - 0.3f, pit, pit + 0.3f, 0f, pit + 0.3f);
                WBox(k, steel, d, -pit - 0.3f, 0f, pit - 0.05f, pit + 0.3f, 0.07f, pit + 0.35f);
                WBox(k, orangeGlow, d, -pit, -0.3f, pit - 0.012f, pit, -0.25f, pit);
                WBox(k, floorYellow, d, -pit - 0.35f, 0.004f, pit + 0.35f, pit + 0.35f, 0.009f, pit + 0.6f);
                var rot = Quaternion.LookRotation(DirVec(d)) * Quaternion.Euler(0f, 0f, 45f);
                for (float u = -pit + 0.5f; u < pit - 0.3f; u += 0.92f)
                {
                    for (float y = -depth + 0.55f; y < -0.45f; y += 0.92f)
                    {
                        k.RotBox(rubber, S(d, u, y, pit - 0.12f), rot, V(0.55f, 0.55f, 0.22f));
                    }
                }
            }
            k.Collider(V(-pit, -depth - 0.3f, -pit), V(pit, -depth, pit), k.GrateTag);
            k.Box(grate, V(-pit, -depth - 0.02f, -pit), V(pit, -depth + 0.002f, pit), Faces.PY);
            var core = V(0f, -depth, 0f);
            k.Cylinder(steel, core, core + Vector3.up * 0.7f, 1.2f, 24, caps: true);
            k.Cylinder(orangeGlow, core + Vector3.up * 0.66f, core + Vector3.up * 0.7f, 1.22f, 24);
            k.Cylinder(black, core + Vector3.up * 0.7f, core + Vector3.up * 0.74f, 1.0f, 24, caps: true);
            k.Cylinder(orangeGlow, core + Vector3.up * 0.74f, core + Vector3.up * 0.76f, 0.25f, 16, caps: true);
            k.Collider(core - V(1.2f, 0f, 1.2f), core + V(1.2f, 0.75f, 1.2f));
            k.Point(core + Vector3.up * 2f, orange, 90f, 7f, false);
            // a escada para sair e quem não saiu
            Ladder(k, V(-2.5f, -depth, -pit), Vector3.forward, depth, V(-2.5f, 0.1f, -pit - 1.0f));
            LyingBody(k, V(2.0f, -depth + 0.01f, 1.9f), new Vector3(-0.6f, 0f, 1f).normalized);
            for (int i = 0; i < 4; i++)
            {
                k.RotBox(paper, V(Rnd(rng, -3f, 3f), -depth + 0.012f + i * 0.001f, Rnd(rng, -3f, 3f)), Quaternion.Euler(0f, rng.Next(360), 0f), V(0.22f, 0.004f, 0.3f));
            }

            // --- guarda-corpo quadrado acompanhando a borda do poço, portão do lado da escada (x = -2,5, lado -z)
            PitGuardrail(k, 6.0f, DirIndex(Vector3.back), -2.5f, 1.0f, 2505 + n.Index * 8);
            MicRing(k, Vector3.zero, 7.8f, height, 4.0f, 8, rng);
            foreach (float a in new[] { 30f, 150f, 270f })
            {
                var p = V(Mathf.Cos(a * Mathf.Deg2Rad) * 6f, height - 0.4f, Mathf.Sin(a * Mathf.Deg2Rad) * 6f);
                k.Cylinder(steel, p, p + Vector3.up * 0.4f, 0.3f, 12, caps: true);
                k.Cylinder(warmGlow, p - Vector3.up * 0.03f, p, 0.24f, 12, caps: true);
                k.Spot(p - Vector3.up * 0.1f, (V(0f, -depth * 0.5f, 0f) - p).normalized, warm, 1800f, 32f, 38f, false);
            }

            // --- cela de teste e porta blindada nas paredes sem passagem
            var closed = ClosedSides(n);
            int cell = closed.Count > 0 ? closed[0] : BackSide(n);
            int blast = closed.Count > 1 ? closed[1] : -1;
            TestCell(k, cell, half, 2500 + n.Index * 8, rng);
            Diffuser(k, cell, half, 0f, 7.6f, 5.8f, height - 1.6f);
            if (blast >= 0)
            {
                StyledDoor(k, n, blast, half, 0f, DoorStyle.Blast, "ACOUSTIC CELL A-7", 2501 + n.Index * 8);
                Diffuser(k, blast, half, 0f, 5.2f, 6.4f, height - 1.6f);
                ResearchCrate(k, S(blast, 3.6f, 0f, H(blast) - 1.0f), (blast + 2) % 4, rng);
                ResearchCrate(k, S(blast, -3.6f, 0f, H(blast) - 1.0f), (blast + 2) % 4, rng);
            }

            // --- mesa de controle (na parede de uma das passagens, longe da porta)
            int ctl = n.Open[3] ? 3 : (cell + 1) % 4;
            float side = n.Open[ctl] && n.DoorU[ctl] > 0f ? -1f : 1f;
            for (int i = 0; i < 2; i++)
            {
                float u = side * (6.2f + i * 3.6f);
                if (Console(k, S(ctl, u, 0f, H(ctl) - 0.9f), (ctl + 2) % 4, 3.0f, rng))
                {
                    Chair(k, S(ctl, u, 0f, H(ctl) - 2.6f), YawTo(ctl), knocked: i == 1);
                }
            }
            k.Label("MONITORING", S(ctl, side * 8.0f, 3.0f, H(ctl) - 0.04f), Inward(ctl), 2.2f, new Color(0.95f, 0.6f, 0.25f), 2502 + n.Index * 8);
            CompanyLogo(k, S(ctl, side * 8.0f, 5.6f, H(ctl) - 0.04f), Inward(ctl), 1.3f, Ink, 2503 + n.Index * 8, "COMPANY ACOUSTIC RESEARCH");

            // --- torres de caixas de som (onde couber) e microfones de medição
            for (int d = 0; d < 4; d++)
            {
                foreach (float u in new[] { -7.6f, 7.6f })
                {
                    SpeakerStack(k, S(d, u, 0f, H(d) - 0.8f), (d + 2) % 4, 2, 3);
                }
            }
            MeasureMic(k, V(7.4f, 0f, -7.8f));
            MeasureMic(k, V(-7.8f, 0f, 7.4f));
            for (int d = 0; d < 4; d++)
            {
                Floodlight(k, S(d, 10.5f, 6.8f, H(d)), Inward(d), V(0f, -2f, 0f), 700f, 26f);
            }
            int titleSide = n.Open[2] ? 2 : (cell + 2) % 4;
            WallText(k, titleSide, half, n.Open[titleSide] ? n.DoorU[titleSide] : 0f, 6.4f, "ACOUSTIC RESONANCE TEST CHAMBER", 11f, Ink, 2504 + n.Index * 8, orangeGlow);

            Fill(k, V(0f, height - 3f, 0f), 30f);
            var hum = DrillFx.Source(k.Root, k.Root.TransformPoint(V(0f, -2f, 0f)), 24f, true);
            DrillFx.Loop(hum, DrillFx.FirstClip("GhostDeviceHum", "BigMachineRoom1"), 0.35f, 0.55f);
            ScanNode.Create(k.Root, V(0f, 0.5f, 0f), "Resonance pit", "Do not stand at the rim during a test", ScanNode.Danger, 1, 25);
        }

        /// <summary>
        /// Guarda-corpo industrial quadrado (meia largura <paramref name="R"/>) em volta de um poço: postes de aço a cada
        /// ~1,5 m, corrimão amarelo em cima, travessa no meio, rodapé listrado, postes reforçados nos cantos. No lado
        /// <paramref name="gateSide"/> fica o portão (vão de 2 x <paramref name="gateHalf"/> em <paramref name="gateU"/>),
        /// aberto para fora, com a placa. Colisão em cada trecho.
        /// </summary>
        private void PitGuardrail(FacilityKit k, float R, int gateSide, float gateU, float gateHalf, int seed)
        {
            float h = RailHeight;
            void Run(int d, float u0, float u1)
            {
                if (u1 - u0 < 0.1f)
                {
                    return;
                }
                var a = S(d, u0, 0f, R);
                var b = S(d, u1, 0f, R);
                int posts = Mathf.Max(1, Mathf.CeilToInt((u1 - u0) / 1.5f));
                for (int i = 0; i <= posts; i++)
                {
                    var p = Vector3.Lerp(a, b, (float)i / posts);
                    k.Box(steel, p + V(-0.045f, 0f, -0.045f), p + V(0.045f, h, 0.045f));
                    k.Box(steel, p + V(-0.09f, 0f, -0.09f), p + V(0.09f, 0.03f, 0.09f));
                }
                var lo = Vector3.Min(a, b);
                var hi = Vector3.Max(a, b);
                var t = V(hi.x - lo.x > 0.01f ? 0f : 0.04f, 0f, hi.z - lo.z > 0.01f ? 0f : 0.04f);
                k.Box(yellow, lo - t + Vector3.up * (h - 0.02f), hi + t + Vector3.up * (h + 0.06f));
                k.Box(steel, lo - t * 0.6f + Vector3.up * (h * 0.5f - 0.025f), hi + t * 0.6f + Vector3.up * (h * 0.5f + 0.025f));
                var t2 = V(t.x * 0.3f, 0f, t.z * 0.3f);
                k.Box(hazard, lo - t2 + Vector3.up * 0.03f, hi + t2 + Vector3.up * 0.2f);
                k.Collider(lo - t * 1.5f, hi + t * 1.5f + Vector3.up * h);
            }
            for (int d = 0; d < 4; d++)
            {
                if (d == gateSide)
                {
                    Run(d, -R, gateU - gateHalf);
                    Run(d, gateU + gateHalf, R);
                }
                else
                {
                    Run(d, -R, R);
                }
                // poste de canto reforçado
                var corner = S(d, R, 0f, R);
                k.Box(steel, corner + V(-0.08f, 0f, -0.08f), corner + V(0.08f, h + 0.1f, 0.08f));
                k.Box(yellow, corner + V(-0.09f, h + 0.1f, -0.09f), corner + V(0.09f, h + 0.16f, 0.09f));
            }
            // portão: postes listrados, a folha aberta para fora (girada 90 graus), corrente solta e a placa
            var g0 = S(gateSide, gateU - gateHalf, 0f, R);
            var g1 = S(gateSide, gateU + gateHalf, 0f, R);
            foreach (var p in new[] { g0, g1 })
            {
                k.Box(steel, p + V(-0.07f, 0f, -0.07f), p + V(0.07f, h + 0.15f, 0.07f));
                k.Box(hazard, p + V(-0.075f, h - 0.4f, -0.075f), p + V(0.075f, h - 0.1f, 0.075f));
            }
            var outward = DirVec(gateSide);
            var leafEnd = g1 + outward * (gateHalf * 2f - 0.1f);
            k.Box(yellow, Vector3.Min(g1, leafEnd) + V(-0.03f, h - 0.03f, -0.03f), Vector3.Max(g1, leafEnd) + V(0.03f, h + 0.04f, 0.03f));
            k.Box(steel, Vector3.Min(g1, leafEnd) + V(-0.02f, h * 0.5f - 0.02f, -0.02f), Vector3.Max(g1, leafEnd) + V(0.02f, h * 0.5f + 0.02f, 0.02f));
            k.Box(steel, leafEnd + V(-0.03f, 0.1f, -0.03f), leafEnd + V(0.03f, h, 0.03f));
            k.Collider(Vector3.Min(g1, leafEnd) + V(-0.05f, 0f, -0.05f), Vector3.Max(g1, leafEnd) + V(0.05f, h, 0.05f));
            for (int i = 0; i < 7; i++)
            {
                var c = g0 + AlongU(gateSide) * (0.1f + i * 0.08f) - outward * (0.04f * (i % 2)) + Vector3.up * 0.02f;
                k.RotBox(steel, c, Quaternion.LookRotation(AlongU(gateSide)) * Quaternion.Euler(0f, 0f, i % 2 == 0 ? 0f : 90f), V(0.025f, 0.05f, 0.08f));
            }
            var sign = g0 + Vector3.up * (h - 0.25f) + outward * 0.08f;
            k.Box(hazard, sign - AlongU(gateSide) * 0.5f - Vector3.up * 0.2f, sign + AlongU(gateSide) * 0.5f + Vector3.up * 0.2f + outward * 0.02f);
            k.Label("PIT ACCESS", sign + Vector3.up * 0.07f + outward * 0.025f, outward, 0.85f, new Color(0.1f, 0.06f, 0.02f), seed);
            k.Label("HARNESS REQUIRED", sign - Vector3.up * 0.1f + outward * 0.025f, outward, 0.85f, new Color(0.1f, 0.06f, 0.02f), seed + 1);
        }

        /// <summary>Cela de teste anecoica encostada na parede d: concreto, janela grossa com moldura, cunhas por dentro, caixa de som num pedestal, luz fria.</summary>
        private void TestCell(FacilityKit k, int d, float half, int seed, Random rng)
        {
            half = Wd(d, half);
            const float hw = 4.0f, dep = 3.6f, top = 4.8f, sill = 1.0f, lintel = 3.6f, t = 0.3f;
            if (!Claim(S(d, -hw - 0.6f, 0f, H(d) - dep - 1.2f), S(d, hw + 0.6f, 0f, H(d))))
            {
                return;
            }
            var inward = Inward(d);
            float front = half - dep;
            WSolid(k, darkConcrete, d, -hw - t, 0f, front - t, -hw, top, H(d));
            WSolid(k, darkConcrete, d, hw, 0f, front - t, hw + t, top, H(d));
            WSolid(k, darkConcrete, d, -hw - t, top, front - t, hw + t, top + t, H(d));
            WSolid(k, darkConcrete, d, -hw, 0f, front - t, hw, sill, front);
            WSolid(k, darkConcrete, d, -hw, lintel, front - t, hw, top, front);
            WSolid(k, darkConcrete, d, -hw, sill, front - t, -hw + 0.6f, lintel, front);
            WSolid(k, darkConcrete, d, hw - 0.6f, sill, front - t, hw, lintel, front);
            WBox(k, steel, d, -hw + 0.45f, sill - 0.14f, front - t - 0.12f, hw - 0.45f, sill, front - t);
            WBox(k, steel, d, -hw + 0.45f, lintel, front - t - 0.12f, hw - 0.45f, lintel + 0.14f, front - t);
            WBox(k, steel, d, -hw + 0.45f, sill, front - t - 0.12f, -hw + 0.6f, lintel, front - t);
            WBox(k, steel, d, hw - 0.6f, sill, front - t - 0.12f, hw - 0.45f, lintel, front - t);
            for (float u = -hw + 0.7f; u < hw - 0.6f; u += 0.55f)
            {
                WBox(k, black, d, u - 0.03f, lintel + 0.05f, front - t - 0.13f, u + 0.03f, lintel + 0.09f, front - t - 0.12f);
                WBox(k, black, d, u - 0.03f, sill - 0.09f, front - t - 0.13f, u + 0.03f, sill - 0.05f, front - t - 0.12f);
            }
            var gc = S(d, 0f, (sill + lintel) / 2f, front - t / 2f);
            k.Quad(glassStreak, gc + inward * 0.02f, inward, 2f * hw - 1.2f, lintel - sill);
            k.Quad(glassStreak, gc - inward * 0.02f, -inward, 2f * hw - 1.2f, lintel - sill);
            var ga = S(d, -hw + 0.6f, sill, front - t / 2f - 0.04f);
            var gb = S(d, hw - 0.6f, lintel, front - t / 2f + 0.04f);
            k.Collider(Vector3.Min(ga, gb), Vector3.Max(ga, gb));
            k.Label("SEALED TEST CELL", S(d, 0f, lintel + 0.6f, front - t - 0.01f), inward, 3.0f, Ink, seed);
            // cunhas por dentro (fundo e lados)
            var back = Quaternion.LookRotation(DirVec(d)) * Quaternion.Euler(0f, 0f, 45f);
            for (float u = -hw + 0.4f; u < hw - 0.3f; u += 0.8f)
            {
                for (float y = 0.5f; y < top - 0.3f; y += 0.8f)
                {
                    k.RotBox(rubber, S(d, u, y, H(d) - 0.14f), back, V(0.5f, 0.5f, 0.2f));
                }
            }
            foreach (float s in new[] { -1f, 1f })
            {
                var sideDir = AlongU(d) * s;
                var rot = Quaternion.LookRotation(sideDir) * Quaternion.Euler(0f, 0f, 45f);
                for (float v = front + 0.4f; v < half - 0.3f; v += 0.8f)
                {
                    for (float y = 0.5f; y < top - 0.3f; y += 0.8f)
                    {
                        k.RotBox(rubber, S(d, s * (hw - 0.14f), y, v), rot, V(0.5f, 0.5f, 0.2f));
                    }
                }
            }
            // caixa de som no pedestal, virada para o vidro
            var stand = S(d, 0f, 0f, front + dep * 0.5f);
            k.Cylinder(steel, stand, stand + Vector3.up * 1.2f, 0.06f, 8);
            k.Cylinder(steel, stand, stand + Vector3.up * 0.05f, 0.4f, 12, caps: true);
            var box = stand + Vector3.up * 1.6f;
            k.RotBox(black, box, Quaternion.LookRotation(inward), V(0.8f, 0.8f, 0.7f));
            k.Cylinder(rubber, box + inward * 0.35f, box + inward * 0.38f, 0.28f, 16, caps: true);
            k.Label("TC-1", box + inward * 0.36f + Vector3.up * 0.33f, inward, 0.25f, Ink, seed + 1);
            k.Spot(S(d, 0f, top - 0.15f, front + dep * 0.5f), Vector3.down, new Color(0.85f, 0.9f, 1f), 500f, 8f, 120f, false);
            BoxAB(k, tube, S(d, -0.5f, top - 0.04f, front + dep * 0.5f - 0.2f), S(d, 0.5f, top, front + dep * 0.5f + 0.2f), Faces.NY);
        }

        // ------------------------------------------------------------------ 4. hall de descontaminação

        /// <summary>
        /// Hall de descontaminação da referência 4 (planta comprida: 38 x 12 m), percorrido de uma ponta à outra.
        /// Zona de chegada contaminada (monitor de exposição em alarme, tambores, lona, piso marcado) → eclusa de vidro 1
        /// → chuveiros 01 pré-enxágue / 02 químico / 03 final no fundo, com o ralo e o suprimento químico em frente
        /// (a passagem para a mutação fica neste trecho) → o scanner de contaminação no meio do hall, com vidro dos
        /// pilares até as paredes (só se passa por dentro dele) → armários, banco, trajes e o purificador AS-7 → eclusa
        /// 2 → setor limpo. Pegadas sujas vão direto da entrada até o scanner, e logo depois dele alguém largou o traje.
        /// </summary>
        private void BuildDeconHall(FacilityKit k, DepthsNode n, float half, float height, Random rng)
        {
            Shell(k, n, half, height, concrete, sealedDoors: false);
            FloorSkin(k, half, tileWhite);
            RoomSkin(k, n, half, tileWall, 0f, height);
            RoomBand(k, n, half, steel, 0f, 0.15f, 0.03f);
            RoomBand(k, n, half, cyanGlow, 3.95f, 3.99f, 0.03f);
            PanelCeiling(k, half, height, whitePanel, steel, 2.0f, new Color(0.88f, 0.96f, 1f), 650f);
            var ink = new Color(0.12f, 0.2f, 0.24f);
            var hot = new Color(0.8f, 0.35f, 0.1f);
            // o hall corre ao longo do lado fechado mais comprido; +u ao longo dele = lado de quem chega contaminado
            int back = n.HalfX >= n.HalfZ ? (!n.Open[2] ? 2 : 0) : (!n.Open[1] ? 1 : 3);
            int face = (back + 2) % 4;
            int up = (back + 1) % 4;
            int down = (back + 3) % 4;
            float L = HU(back), vb = H(back), vf = H(face);
            float P = Mathf.Max(L - 6f, 8f);    // as duas eclusas em u = ±P
            int seed = 2520 + n.Index * 16;

            // corredor central sempre livre (de porta a porta)
            Keep(S(back, -L, 0f, -1.8f), S(back, L, 0f, 1.8f));

            // --- eclusas de vidro (abertura de 3,4 m no meio, parede branca em cima)
            for (int i = 0; i < 2; i++)
            {
                float u = i == 0 ? P : -P;
                Claim(S(back, u - 0.25f, 0f, -vf), S(back, u + 0.25f, 0f, vb));
                foreach (float s in new[] { -1f, 1f })
                {
                    float v0 = s * 1.7f, v1 = s > 0 ? vb - 0.05f : -vf + 0.05f;
                    BoxAB(k, whitePanel, S(back, u - 0.12f, 0f, v0), S(back, u + 0.12f, 0.35f, v1));
                    GlassPanel(k, S(back, u, 0f, v0), S(back, u, 0f, v1), 0.35f, 3.85f, whitePanel);
                    WSolid(k, steel, back, u - 0.16f, 0f, v0 - 0.08f, u + 0.16f, 3.95f, v0 + 0.08f);
                    WBox(k, floorYellow, back, u - 0.2f, 0.004f, v0 - 0.12f, u + 0.2f, 0.009f, v0 + 0.12f);
                }
                BoxAB(k, whitePanel, S(back, u - 0.12f, 3.95f, -vf), S(back, u + 0.12f, height, vb));
                LedBar(k, S(back, u, 3.88f, -1.6f), S(back, u, 3.88f, 1.6f), cyanGlow, 0.03f);
                FloorLine(k, S(back, u + 0.3f, 0f, -1.6f), S(back, u + 0.3f, 0f, 1.6f), i == 0 ? floorYellow : cyanGlow, 0.1f);
                FloorLine(k, S(back, u - 0.3f, 0f, -1.6f), S(back, u - 0.3f, 0f, 1.6f), i == 0 ? floorYellow : cyanGlow, 0.1f);
                var along = AlongU(back);
                k.Label(i == 0 ? "AIRLOCK 1" : "AIRLOCK 2", S(back, u, 4.4f, 0f) + along * 0.13f, along, 2.2f, ink, seed + i * 2);
                k.Label(i == 0 ? "AIRLOCK 1" : "AIRLOCK 2", S(back, u, 4.4f, 0f) - along * 0.13f, -along, 2.2f, ink, seed + i * 2 + 1);
                k.Label(i == 0 ? "RINSE BEFORE SCAN" : "CLEAN SECTOR", S(back, u, 3.3f, -1.75f - 0.6f) + along * 0.02f, along, 1.3f, ink, seed + 4 + i);
            }

            // --- zona de chegada (contaminada): u > P
            float za = (P + L) / 2f;
            ExposureMonitor(k, n, back, half, za, seed + 6, alarm: true);
            if (Assets.ModAssets.Depths("barrel_03") == null)
            {
                Barrel(k, S(back, L - 1.0f, 0f, vb - 1.0f), rng);
                Barrel(k, S(back, L - 2.0f, 0f, vb - 2.1f), rng, tipped: rng.NextDouble() < 0.5);
            }
            TarpPile(k, S(back, za - 1.0f, 0f, -vf + 1.4f), rng.Next(360));
            HazmatLocker(k, n, face, half, -(L - 1.3f));
            k.Label("CONTAMINATED ZONE", S(back, za, 0.013f, 0f), Vector3.up, 3.4f, hot, seed + 7, wear: 0.35f);
            for (float v = -vf + 0.6f; v < vb - 0.5f; v += 0.9f)
            {
                if (Mathf.Abs(v) < 1.9f)
                {
                    continue;
                }
                var a = S(back, P + 0.6f, 0.005f, v);
                var b = S(back, P + 1.0f, 0.009f, v + 0.45f);
                k.Box(floorYellow, Vector3.Min(a, b), Vector3.Max(a, b), Faces.PY);
            }
            DirectionSign(k, S(back, P + 1.6f, height - 1.6f, 0f), DirVec(up), 4.4f, height, seed + 8, "SHOWERS  01  02  03", "SCAN", "CLEAN FACILITY");

            // --- chuveiros no fundo, ralo comprido e suprimento químico em frente
            var stages = new[] { ("01", "PRE-RINSE", "(DEBRIS)"), ("02", "CHEMICAL RINSE", "(NEUTRALIZE)"), ("03", "FINAL RINSE", "(PURGE)") };
            float s0 = P - 2.0f;
            for (int i = 0; i < 3; i++)
            {
                ShowerStall(k, back, half, s0 - i * 2.4f, stages[i].Item1, stages[i].Item2, stages[i].Item3, i < 2, seed + 9 + i * 3, ink, rng);
            }
            float d0 = s0 - 2 * 2.4f - 1.2f, d1 = s0 + 1.2f;
            var da = S(back, d0, 0.005f, vb - 2.75f);
            var db = S(back, d1, 0.007f, vb - 2.3f);
            k.Box(black, Vector3.Min(da, db), Vector3.Max(da, db), Faces.PY);
            for (float u = d0 + 0.1f; u < d1 - 0.05f; u += 0.16f)
            {
                var a = S(back, u, 0.007f, vb - 2.73f);
                var b = S(back, u + 0.06f, 0.012f, vb - 2.32f);
                k.Box(steel, Vector3.Min(a, b), Vector3.Max(a, b), Faces.PY);
            }
            GasCylinders(k, S(back, s0 - 3.0f, 0f, -vf + 0.33f), back);
            k.Label("CHEMICAL SUPPLY", S(face, -(s0 - 1.6f), 3.1f, vf - 0.03f), Inward(face), 2.2f, ink, seed + 18, wear: 0.03f);
            Gauge(k, S(face, -(s0 - 1.6f), 2.4f, vf - 0.03f), Inward(face), 0.4f);

            // --- scanner no meio do hall; vidro dos pilares até as paredes (só se passa por dentro)
            const float span = 2.9f, scanU = -2.5f;
            ScannerArch(k, back, scanU, span, 3.8f, seed + 19);
            GlassPanel(k, S(back, scanU, 0f, span + 0.35f), S(back, scanU, 0f, vb - 0.05f), 0.1f, 2.6f, whitePanel);
            GlassPanel(k, S(back, scanU, 0f, -span - 0.35f), S(back, scanU, 0f, -vf + 0.05f), 0.1f, 2.6f, whitePanel);
            Claim(S(back, scanU - 0.2f, 0f, span), S(back, scanU + 0.2f, 0f, vb));
            Claim(S(back, scanU - 0.2f, 0f, -vf), S(back, scanU + 0.2f, 0f, -span));
            k.Label("HOLD STILL  -  3 SEC", S(back, scanU + 1.2f, 0.013f, 0f), Vector3.up, 2.2f, ink, seed + 20, wear: 0.3f);

            // --- trecho limpo: armários + banco + trajes na frente, purificador no fundo
            float lockU = -(scanU - 2.0f);   // em u da parede da frente
            if (Lockers(k, n, face, half, lockU, 6, steel))
            {
                if (Claim(S(face, lockU, 0f, vf - 2.4f), S(face, lockU + 3.7f, 0f, vf - 1.6f)))
                {
                    WSolid(k, steel, face, lockU + 0.1f, 0.55f, vf - 2.25f, lockU + 3.6f, 0.62f, vf - 1.75f);
                    foreach (float u in new[] { lockU + 0.3f, lockU + 3.4f })
                    {
                        WBox(k, steel, face, u - 0.03f, 0f, vf - 2.2f, u + 0.03f, 0.55f, vf - 1.8f);
                    }
                }
                k.Label("EQUIPMENT LOCKERS", S(face, lockU + 1.85f, 2.95f, vf - 0.03f), Inward(face), 2.4f, ink, seed + 21, wear: 0.03f);
            }
            HazmatLocker(k, n, face, half, lockU + 5.2f);
            AirScrubber(k, back, half, scanU - 5.2f, height, seed + 22, ink);

            // --- setor limpo: u < -P
            float zc = -(P + L) / 2f;
            Bench(k, n, back, half, zc);
            // bebedouro longe da alavanca do ciclo (caixa em u -P-1.15 na parede da frente): ela precisa de espaço livre
            WaterCooler(k, n, face, half, -Mathf.Max(Mathf.Min(zc + 0.6f, -P - 2.4f), -L + 0.6f));
            ExposureMonitor(k, n, face, half, -zc + 1.4f, seed + 23, alarm: false);
            k.Label("CLEAN SECTOR", S(back, zc, 0.013f, 0f), Vector3.up, 3.0f, new Color(0.2f, 0.55f, 0.6f), seed + 24, wear: 0.3f);

            // --- letreiros, câmeras e tubulação
            WallText(k, back, half, 0f, 6.5f, "DECONTAMINATION AIRLOCK HALL", 8.0f, ink, seed + 25, cyanGlow);
            if (n.Open[up])
            {
                WallText(k, up, half, n.DoorU[up], 5.9f, "FROM EXCAVATION", 4.2f, ink, seed + 26, floorYellow);
                k.Label("(CONTAMINATED)", S(up, n.DoorU[up], 5.35f, H(up) - 0.04f), Inward(up), 2.4f, new Color(0.75f, 0.35f, 0.1f), seed + 27);
            }
            if (n.Open[down])
            {
                WallText(k, down, half, n.DoorU[down], 5.9f, "TO CLEAN FACILITY", 4.6f, ink, seed + 28, cyanGlow);
            }
            CompanyLogo(k, S(face, -(zc + 0.2f), 5.4f, vf - 0.03f), Inward(face), 1.1f, ink, seed + 29);
            WallCamera(k, S(up, n.DoorU[up] + 3.2f, 5.0f, H(up) - 0.02f), Inward(up));
            WallCamera(k, S(down, n.DoorU[down] - 3.2f, 5.0f, H(down) - 0.02f), Inward(down));
            WallCamera(k, S(back, scanU, 5.2f, vb - 0.02f), Inward(back));

            // --- padrão novo: modelos prontos + o ciclo de descontaminação (armadilha)
            var showerUs = new[] { s0, s0 - 2.4f, s0 - 4.8f };
            BuildDeconPurge(k, n, back, P, L, vb, vf, height, showerUs, scanU, span, seed);
            DeconDressing(k, n, back, L, P, vb, vf, s0, zc, height, half, rng);
            k.Cylinder(steel, S(back, -L, height - 0.7f, vb - 0.5f), S(back, L, height - 0.7f, vb - 0.5f), 0.25f, 14);
            k.Cylinder(steel, S(back, -L, height - 1.25f, vb - 0.4f), S(back, L, height - 1.25f, vb - 0.4f), 0.12f, 10);
            k.Cylinder(yellowPipe, S(back, -L, height - 0.6f, -vf + 0.45f), S(back, L, height - 0.6f, -vf + 0.45f), 0.14f, 10);

            // --- o que aconteceu: pegadas sujas da porta direto até o scanner (sem passar pelos chuveiros),
            //     o traje largado logo depois dele e pegadas limpas correndo para a saída
            var from = n.Open[up] ? S(up, n.DoorU[up], 0f, H(up) - 1f) : S(back, L - 1f, 0f, 0f);
            var scan = S(back, scanU + 0.8f, 0f, 0.3f);
            int steps = Mathf.Max(10, Mathf.RoundToInt(Vector3.Distance(from, scan) / 0.9f));
            for (int i = 0; i < steps; i++)
            {
                float f = (i + 0.5f) / steps;
                var p = Vector3.Lerp(from, scan, f) + Inward(back) * (i % 2 == 0 ? 0.22f : -0.22f);
                Puddle(k, p, 0.15f, stain, rng);
            }
            var suit = S(back, scanU - 1.9f, 0f, -0.9f);
            k.RotBox(yellowSuit, suit + Vector3.up * 0.12f, Quaternion.Euler(0f, rng.Next(360), 0f), V(0.6f, 0.2f, 1.5f));
            k.Cylinder(obsGlass, suit + V(0.5f, 0.17f, 0.6f), suit + V(0.5f, 0.32f, 0.6f), 0.17f, 12, caps: true);
            var exit = n.Open[down] ? S(down, n.DoorU[down], 0f, H(down) - 1.2f) : S(back, -L + 1f, 0f, 0f);
            for (int i = 0; i < 6; i++)
            {
                float f = (i + 0.5f) / 6f;
                var p = Vector3.Lerp(suit, exit, f * 0.35f) + Inward(back) * (i % 2 == 0 ? 0.2f : -0.2f);
                Puddle(k, p, 0.09f, stain, rng);
            }

            Fill(k, S(back, P, height - 2f, 0f), 18f);
            Fill(k, S(back, -P, height - 2f, 0f), 18f);
            ScanNode.Create(k.Root, S(back, za, 1.6f, vb - 0.6f), "Exposure monitor", "Biological contamination detected", ScanNode.Danger, 1, 15);
            ScanNode.Create(k.Root, S(back, scanU, 2.4f, 0f), "Contamination scanner", "Rinse, scan, change", ScanNode.Info, 1, 25);
        }

        /// <summary>Box de chuveiro aberto na frente (vidro dos lados, arco com led, ralo, chuveiro, barra) com a placa da etapa em cima.</summary>
        private void ShowerStall(FacilityKit k, int d, float half, float u, string num, string stage, string sub, bool running, int seed, Color ink, Random rng)
        {
            half = Wd(d, half);
            const float hw = 1.1f, dep = 1.7f, top = 3.5f;
            if (!Claim(S(d, u - hw - 0.1f, 0f, H(d) - dep - 0.4f), S(d, u + hw + 0.1f, 0f, H(d))))
            {
                return;
            }
            var inward = Inward(d);
            foreach (float s in new[] { -1f, 1f })
            {
                GlassPanel(k, S(d, u + s * hw, 0f, H(d) - 0.02f), S(d, u + s * hw, 0f, H(d) - dep), 0.1f, top - 0.2f, steel);
            }
            WBox(k, steel, d, u - hw - 0.08f, top - 0.2f, H(d) - dep - 0.1f, u + hw + 0.08f, top + 0.15f, H(d));
            WBox(k, cyanGlow, d, u - hw + 0.1f, top - 0.24f, H(d) - dep - 0.11f, u + hw - 0.1f, top - 0.2f, H(d) - dep - 0.05f);
            WBox(k, grate, d, u - hw + 0.05f, 0.006f, H(d) - dep + 0.1f, u + hw - 0.05f, 0.03f, H(d) - 0.05f);
            var head = S(d, u, top - 0.55f, H(d) - 0.75f);
            k.Beam(steel, S(d, u, top - 0.5f, H(d) - 0.02f), head + Vector3.up * 0.05f, 0.05f);
            k.Cylinder(steel, head, head - Vector3.up * 0.08f, 0.18f, 14, caps: true);
            k.Beam(steel, S(d, u - 0.6f, 1.3f, H(d) - 0.12f), S(d, u + 0.6f, 1.3f, H(d) - 0.12f), 0.035f);
            WBox(k, steel, d, u + 0.4f, 1.55f, H(d) - 0.25f, u + 0.95f, 1.58f, H(d) - 0.02f);
            k.Cylinder(whitePanel, S(d, u + 0.55f, 1.58f, H(d) - 0.13f), S(d, u + 0.55f, 1.85f, H(d) - 0.13f), 0.05f, 8, caps: true);
            k.Cylinder(cyanGlow, S(d, u + 0.78f, 1.58f, H(d) - 0.13f), S(d, u + 0.78f, 1.8f, H(d) - 0.13f), 0.05f, 8, caps: true);
            if (running)
            {
                var c = S(d, u, (top - 0.6f) / 2f, H(d) - 0.75f);
                var side = AlongU(d);
                k.Quad(waterMat, c, inward, 0.7f, top - 0.65f);
                k.Quad(waterMat, c, -inward, 0.7f, top - 0.65f);
                k.Quad(waterMat, c, side, 0.7f, top - 0.65f);
                k.Quad(waterMat, c, -side, 0.7f, top - 0.65f);
                Puddle(k, S(d, u, 0f, H(d) - dep - 0.35f), 0.7f, obsGlass, rng);
            }
            WBox(k, whitePanel, d, u - hw, top + 0.3f, H(d) - 0.06f, u + hw, top + 1.6f, H(d) - 0.01f);
            k.Label(num, S(d, u, top + 1.3f, H(d) - 0.065f), inward, 0.45f, ink, seed, wear: 0.02f);
            k.Label(stage, S(d, u, top + 0.9f, H(d) - 0.065f), inward, 1.8f, ink, seed + 1, wear: 0.02f);
            k.Label(sub, S(d, u, top + 0.55f, H(d) - 0.065f), inward, 1.1f, ink, seed + 2, wear: 0.02f);
        }

        /// <summary>Arco do scanner de contaminação atravessando o caminho (pilares em v = ±span da parede d, na posição u).</summary>
        private void ScannerArch(FacilityKit k, int d, float u, float span, float h, int seed)
        {
            var pa = S(d, u, 0f, span);
            var pb = S(d, u, 0f, -span);
            if (!Fits(pa - V(0.45f, 0f, 0.45f), pa + V(0.45f, 0f, 0.45f)) || !Fits(pb - V(0.45f, 0f, 0.45f), pb + V(0.45f, 0f, 0.45f)))
            {
                return;
            }
            Claim(pa - V(0.45f, 0f, 0.45f), pa + V(0.45f, 0f, 0.45f));
            Claim(pb - V(0.45f, 0f, 0.45f), pb + V(0.45f, 0f, 0.45f));
            foreach (float s in new[] { -1f, 1f })
            {
                var p = S(d, u, 0f, s * span);
                k.Solid(whitePanel, p - V(0.35f, 0f, 0.35f), p + V(0.35f, h, 0.35f));
                var a = S(d, u - 0.1f, 0.4f, s * (span - 0.36f));
                var b = S(d, u + 0.1f, h - 0.4f, s * (span - 0.35f));
                k.Box(cyanGlow, Vector3.Min(a, b), Vector3.Max(a, b));
                var nrm = -s * DirVec(d);
                k.Label("SCAN", S(d, u, h - 0.7f, s * (span - 0.37f)) + Vector3.up * 0f, nrm, 0.5f, new Color(0.2f, 0.3f, 0.32f), seed + (s > 0 ? 1 : 2));
                k.Box(black, Vector3.Min(S(d, u - 0.2f, 1.2f, s * (span - 0.355f)), S(d, u + 0.2f, 1.9f, s * (span - 0.37f))), Vector3.Max(S(d, u - 0.2f, 1.2f, s * (span - 0.355f)), S(d, u + 0.2f, 1.9f, s * (span - 0.37f))));
            }
            var ta = S(d, u - 0.4f, h, -span - 0.35f);
            var tb = S(d, u + 0.4f, h + 0.6f, span + 0.35f);
            k.Solid(whitePanel, Vector3.Min(ta, tb), Vector3.Max(ta, tb));
            var along = AlongU(d);
            k.Label("CONTAMINATION SCANNER", S(d, u, h + 0.3f, 0f) + along * 0.41f, along, span * 1.5f, new Color(0.15f, 0.22f, 0.25f), seed + 3);
            k.Label("CONTAMINATION SCANNER", S(d, u, h + 0.3f, 0f) - along * 0.41f, -along, span * 1.5f, new Color(0.15f, 0.22f, 0.25f), seed + 4);
            foreach (float e in new[] { -0.5f, 0.44f })
            {
                var fa = S(d, u + e, 0.006f, -span + 0.45f);
                var fb = S(d, u + e + 0.06f, 0.011f, span - 0.45f);
                k.Box(cyanGlow, Vector3.Min(fa, fb), Vector3.Max(fa, fb), Faces.PY);
            }
            k.Point(S(d, u, h - 0.5f, 0f), new Color(0.5f, 1f, 1f), 60f, 5f, false);
        }

        /// <summary>Purificador de ar (unidade de descontaminação AS-7) encostado na parede d: corpo de aço, tanque deitado em cima, saídas acesas, placa de cuidado, dutos ao teto.</summary>
        private bool AirScrubber(FacilityKit k, int d, float half, float u, float ceiling, int seed, Color ink)
        {
            half = Wd(d, half);
            const float hw = 2.3f, dep = 1.9f, h = 3.0f;
            if (!Claim(S(d, u - hw - 0.3f, 0f, H(d) - dep - 1.0f), S(d, u + hw + 0.3f, 0f, H(d))))
            {
                return false;
            }
            var inward = Inward(d);
            WSolid(k, steel, d, u - hw, 0f, H(d) - dep, u + hw, h, H(d));
            k.Cylinder(steel, S(d, u - hw + 0.1f, h + 0.45f, H(d) - dep / 2f), S(d, u + hw - 0.1f, h + 0.45f, H(d) - dep / 2f), 0.55f, 18, caps: true);
            WBox(k, black, d, u - hw + 0.4f, 0.5f, H(d) - dep - 0.01f, u + 0.4f, 1.95f, H(d) - dep);
            for (int i = 0; i < 6; i++)
            {
                WBox(k, cyanGlow, d, u - hw + 0.5f, 0.6f + i * 0.22f, H(d) - dep - 0.02f, u + 0.3f, 0.68f + i * 0.22f, H(d) - dep - 0.01f);
            }
            k.Quad(screenStatusCyan, S(d, u + 1.45f, 2.1f, H(d) - dep - 0.02f), inward, 0.6f, 0.45f);
            WBox(k, yellow, d, u + 0.7f, 0.45f, H(d) - dep - 0.03f, u + hw - 0.15f, 1.5f, H(d) - dep);
            k.Label("CAUTION", S(d, u + 1.45f, 1.25f, H(d) - dep - 0.035f), inward, 1.0f, new Color(0.08f, 0.07f, 0.05f), seed);
            k.Label("CHEMICAL DECONTAMINATION", S(d, u + 1.45f, 0.95f, H(d) - dep - 0.035f), inward, 1.3f, new Color(0.08f, 0.07f, 0.05f), seed + 1);
            k.Label("AUTHORIZED USE ONLY", S(d, u + 1.45f, 0.7f, H(d) - dep - 0.035f), inward, 1.0f, new Color(0.08f, 0.07f, 0.05f), seed + 2);
            k.Label("AIR SCRUBBER", S(d, u - 0.4f, 2.6f, H(d) - dep - 0.01f), inward, 2.0f, ink, seed + 3);
            k.Label("DECON UNIT AS-7", S(d, u - 0.4f, 2.25f, H(d) - dep - 0.01f), inward, 1.6f, ink, seed + 4);
            foreach (float du in new[] { -hw + 0.6f, hw - 0.6f })
            {
                k.Cylinder(steel, S(d, du + u, h + 0.9f, H(d) - 0.6f), S(d, du + u, ceiling, H(d) - 0.6f), 0.22f, 12);
            }
            k.Point(S(d, u - 0.6f, 1.2f, H(d) - dep - 0.8f), new Color(0.45f, 1f, 1f), 30f, 3.5f, false);
            return true;
        }

        /// <summary>Monitor de exposição de parede (mostrador em mSv/h, tela de leituras, led de estado).</summary>
        private bool ExposureMonitor(FacilityKit k, DepthsNode n, int d, float half, float u, int seed, bool alarm)
        {
            half = Wd(d, half);
            if (!OffDoor(n, d, u, 0.7f) || !Claim(S(d, u - 0.7f, 0f, H(d) - 1.2f), S(d, u + 0.7f, 0f, H(d))))
            {
                return false;
            }
            var inward = Inward(d);
            WSolid(k, steel, d, u - 0.6f, 0f, H(d) - 0.55f, u + 0.6f, 2.3f, H(d));
            Gauge(k, S(d, u, 1.85f, H(d) - 0.56f), inward, 0.55f, dialExposure);
            k.Quad(screenStatusCyan, S(d, u, 1.2f, H(d) - 0.56f), inward, 0.9f, 0.55f);
            k.Label("EXPOSURE MONITOR", S(d, u, 2.2f, H(d) - 0.56f), inward, 1.0f, Ink, seed);
            WBox(k, alarm ? ledRed : cyanGlow, d, u + 0.35f, 0.75f, H(d) - 0.57f, u + 0.45f, 0.85f, H(d) - 0.55f);
            k.Label(alarm ? "BIOLOGICAL  DETECTED" : "STATUS  CLEAR", S(d, u - 0.1f, 0.8f, H(d) - 0.56f), inward, 0.75f, alarm ? new Color(1f, 0.6f, 0.2f) : new Color(0.5f, 1f, 0.6f), seed + 1, wear: 0f);
            for (int i = 0; i < 4; i++)
            {
                WBox(k, black, d, u - 0.45f, 0.15f + i * 0.08f, H(d) - 0.565f, u + 0.45f, 0.18f + i * 0.08f, H(d) - 0.55f);
            }
            return true;
        }

        // ------------------------------------------------------------------ 5. núcleo de servidores de IA

        /// <summary>
        /// Núcleo experimental de IA da referência 5 (bege, marrom e âmbar, anos 70): piso elevado, o bloco do núcleo no
        /// meio (racks de leds, a tela grande "[ONLINE]", faixas da Company, canos ao teto), a mesa de operação na
        /// frente dele, canaletas de cabo no chão, banco de fitas, racks de arquivo, unidades de resfriamento, a sala
        /// de observação envidraçada, terminais de dados e um funcionário que ficou parado olhando para a tela.
        /// </summary>
        private void BuildServerCore(FacilityKit k, DepthsNode n, float half, float height, Random rng)
        {
            Shell(k, n, half, height, concrete, sealedDoors: false);
            FloorSkin(k, half, raisedFloorMat);
            RoomSkin(k, n, half, beige, 0f, height);
            RoomBand(k, n, half, brownStripe, 0f, 0.15f, 0.03f);
            RoomBand(k, n, half, brownStripe, 2.5f, 2.72f, 0.03f);
            RoomBand(k, n, half, orangeStripe, 2.78f, 2.88f, 0.03f);
            var warm = new Color(1f, 0.86f, 0.62f);
            var amber = new Color(1f, 0.68f, 0.2f);
            var brown = new Color(0.35f, 0.2f, 0.1f);
            PanelCeiling(k, half, height, cream, steel, 2.0f, warm, 800f);
            int back = BackSide(n, 2);
            int screenSide = n.Open[3] ? 3 : (back + 2) % 4;

            AiCore(k, height, screenSide, amber, brown, 2560 + n.Index * 8);
            if (Console(k, S(screenSide, 0f, 0f, 4.4f), screenSide, 4.5f, rng))
            {
                Chair(k, S(screenSide, -0.6f, 0f, 6.0f), YawTo((screenSide + 2) % 4) + 8f);
            }
            // quem ficou olhando para a tela
            FrozenBody(k, S(screenSide, 1.6f, 0f, 6.4f), Quaternion.LookRotation(Inward(screenSide)), frozen: false);
            // canaletas de cabo em volta (menos na frente da tela)
            for (int d = 0; d < 4; d++)
            {
                if (d == screenSide)
                {
                    continue;
                }
                var a = S(d, -4.6f, 0.0045f, 4.0f);
                var b = S(d, 4.6f, 0.0065f, 4.6f);
                k.Box(black, Vector3.Min(a, b), Vector3.Max(a, b), Faces.PY);
                k.Beam(orangeStripe, S(d, -4.4f, 0.03f, 4.2f), S(d, 4.4f, 0.03f, 4.2f), 0.06f);
                k.Beam(yellowPipe, S(d, -4.4f, 0.03f, 4.4f), S(d, 4.4f, 0.03f, 4.4f), 0.05f);
            }

            // banco de fitas, racks de arquivo, resfriamento
            int tapeSide = (back + 3) % 4;
            for (int i = 0; i < 5; i++)
            {
                TapeMachine(k, n, tapeSide, half, (n.Open[tapeSide] && n.DoorU[tapeSide] > 0f ? -1f : 1f) * (2.2f + i * 1.8f));
            }
            k.Label("TAPE ARCHIVE", S(tapeSide, (n.Open[tapeSide] && n.DoorU[tapeSide] > 0f ? -1f : 1f) * 5.8f, 3.4f, H(tapeSide) - 0.04f), Inward(tapeSide), 2.4f, brown, 2561 + n.Index * 8);
            StyledDoor(k, n, back, half, 0f, DoorStyle.Industrial, "B-17 SERVER CORE", 2562 + n.Index * 8);
            k.Label("RESTRICTED", S(back, 0f, 5.2f, H(back) - 0.04f), Inward(back), 1.8f, new Color(0.7f, 0.25f, 0.1f), 2563 + n.Index * 8);
            for (float u = 2.9f; u < half - 0.6f; u += 1.2f)
            {
                RetroRackWall(k, n, back, half, u);
                RetroRackWall(k, n, back, half, -u);
            }
            int coolSide = (back + 2) % 4;
            float coolDir = n.Open[coolSide] && n.DoorU[coolSide] > 0f ? -1f : 1f;
            for (int i = 0; i < 3; i++)
            {
                HvacUnit(k, n, coolSide, half, coolDir * (4.6f + i * 3.3f), height, $"COOLING UNIT 0{i + 1}", 2564 + n.Index * 8 + i, beige);
            }

            // sala de observação no canto (entre a parede de resfriamento e a da tela) e terminais de dados
            var cornerU = -coolDir;
            var oa = S(coolSide, cornerU * (HU(coolSide) - 0.4f), 0f, H(coolSide) - 0.4f);
            var ob = S(coolSide, cornerU * (HU(coolSide) - 7.0f), 0f, H(coolSide) - 7.2f);
            var omin = Vector3.Min(oa, ob);
            var omax = Vector3.Max(oa, ob);
            if (Enclosure(k, omin, omax, 3.6f, back, "OBSERVATION", 2570 + n.Index * 8, beige))
            {
                Unclaimed(() =>
                {
                    var desk = S(coolSide, cornerU * (HU(coolSide) - 3.7f), 0f, H(coolSide) - 1.2f);
                    if (Desk(k, desk, back, 2.6f))
                    {
                        var top = desk + Vector3.up * 1.02f;
                        Crt(k, top - AlongU(coolSide) * 0.5f, back, screenGreen);
                        DotPrinter(k, top + AlongU(coolSide) * 0.6f, back, rng);
                        Chair(k, desk + DirVec(back) * 1.1f, YawTo(coolSide), knocked: true);
                    }
                });
            }
            int termSide = (back + 1) % 4;
            if (termSide == screenSide)
            {
                termSide = (back + 3) % 4;
            }
            float termDir = n.Open[termSide] && n.DoorU[termSide] > 0f ? -1f : 1f;
            for (int i = 0; i < 3; i++)
            {
                float u = termDir * -(5.5f + i * 3.3f);
                var c = S(termSide, u, 0f, H(termSide) - 0.6f);
                if (Desk(k, c, (termSide + 2) % 4, 2.2f))
                {
                    var top = c + Vector3.up * 1.02f;
                    Crt(k, top, (termSide + 2) % 4, i == 1 ? screenWaveAmber : screenGreen);
                    if (i == 0)
                    {
                        DeskLamp(k, top + AlongU(termSide) * 0.75f, (termSide + 2) % 4);
                    }
                    Mug(k, top - AlongU(termSide) * 0.7f + Inward(termSide) * 0.2f);
                    Chair(k, c + Inward(termSide) * 1.1f, YawTo(termSide), knocked: i == 2);
                }
            }
            Cart(k, S(back, -HU(back) + 3.0f, 0f, H(back) - 3.4f));
            LabeledCrate(k, S(back, HU(back) - 3.0f, 0f, H(back) - 3.4f), (back + 2) % 4, rng);

            // letreiros
            WallText(k, termSide, half, termDir * -9f, 5.4f, "AI RESEARCH DIVISION", 6f, brown, 2574 + n.Index * 8, brownStripe);
            k.Label("FACILITY B-17", S(termSide, termDir * -9f, 4.6f, H(termSide) - 0.04f), Inward(termSide), 2.2f, brown, 2575 + n.Index * 8);
            CompanyLogo(k, S(coolSide, cornerU * (HU(coolSide) - 3.7f), 5.6f, H(coolSide) - 0.04f), Inward(coolSide), 1.3f, brown, 2576 + n.Index * 8);

            ServerExtras(k, n, height, screenSide, rng);
            Fill(k, V(0f, height - 2.5f, 0f), 30f);
            var hum = DrillFx.Source(k.Root, k.Root.TransformPoint(V(0f, 2f, 0f)), 22f, true);
            DrillFx.Loop(hum, DrillFx.FirstClip("BigMachineRoom1", "FactoryAmbience1"), 0.35f, 0.9f);
            ScanNode.Create(k.Root, S(screenSide, 0f, 3.4f, 3.4f), "AI processing core", "It is still online", ScanNode.Danger, 1, 25);
        }

        /// <summary>O bloco do núcleo de IA no meio da sala (3,2 m de meia-largura), com a tela grande virada para screenSide.</summary>
        private void AiCore(FacilityKit k, float height, int screenSide, Color amber, Color brown, int seed)
        {
            const float c = 3.2f, top = 6.4f;
            Claim(V(-c - 0.3f, 0f, -c - 0.3f), V(c + 0.3f, 0f, c + 0.3f));
            k.Solid(beige, V(-c, 0f, -c), V(c, top, c));
            k.Box(brownStripe, V(-c - 0.02f, 0f, -c - 0.02f), V(c + 0.02f, 0.3f, c + 0.02f));
            k.Box(brownStripe, V(-c - 0.03f, top - 0.95f, -c - 0.03f), V(c + 0.03f, top - 0.7f, c + 0.03f));
            k.Box(orangeStripe, V(-c - 0.03f, top - 0.62f, -c - 0.03f), V(c + 0.03f, top - 0.52f, c + 0.03f));
            for (int d = 0; d < 4; d++)
            {
                var nrm = DirVec(d);
                foreach (float u in new[] { -2.1f, 0f, 2.1f })
                {
                    if (d == screenSide && u == 0f)
                    {
                        continue;
                    }
                    var a = S(d, u - 0.85f, 0.45f, c);
                    var b = S(d, u + 0.85f, 5.3f, c + 0.03f);
                    k.Box(black, Vector3.Min(a, b), Vector3.Max(a, b));
                    k.Quad(rackLedMat, S(d, u, 2.875f, c + 0.035f), nrm, 1.6f, 4.75f);
                }
                if (d != screenSide)
                {
                    // venezianas embaixo
                    for (int i = 0; i < 3; i++)
                    {
                        var a = S(d, -2.9f, 0.32f + i * 0.04f, c);
                        var b = S(d, 2.9f, 0.34f + i * 0.04f, c + 0.02f);
                        k.Box(black, Vector3.Min(a, b), Vector3.Max(a, b));
                    }
                }
            }
            var fa = S(screenSide, -1.25f, 2.2f, c);
            var fb = S(screenSide, 1.25f, 4.7f, c + 0.15f);
            k.Box(black, Vector3.Min(fa, fb), Vector3.Max(fa, fb));
            var nm = DirVec(screenSide);
            k.Quad(screenWaveAmber, S(screenSide, 0f, 3.45f, c + 0.155f), nm, 2.2f, 2.2f);
            k.Label("EXPERIMENTAL AI", S(screenSide, 0f, 4.25f, c + 0.16f), nm, 1.7f, amber, seed, wear: 0f);
            k.Label("SERVER CORE", S(screenSide, 0f, 3.95f, c + 0.16f), nm, 1.3f, amber, seed + 1, wear: 0f);
            k.Label("[ONLINE]", S(screenSide, 0f, 3.6f, c + 0.16f), nm, 0.8f, amber, seed + 2, wear: 0f);
            k.Label("AI PROCESSING CORE", S(screenSide, 1.1f, top - 0.32f, c + 0.035f), nm, 2.6f, brown, seed + 3);
            CompanyLogo(k, S(screenSide, -2.2f, top - 0.32f, c + 0.035f), nm, 0.45f, brown, seed + 4, "COMPANY");
            for (int i = -1; i <= 1; i++)
            {
                for (int j = -1; j <= 1; j++)
                {
                    var p = V(i * 1.8f, top, j * 1.8f);
                    k.Cylinder(black, p, V(p.x, height, p.z), 0.22f, 10);
                    k.Cylinder(brass, p + Vector3.up * 0.3f, p + Vector3.up * 0.42f, 0.26f, 10);
                }
            }
            k.Point(S(screenSide, 0f, 3.4f, c + 1.5f), amber, 160f, 9f, false);
        }

        // ------------------------------------------------------------------ 6. viveiro de organismos alienígenas

        /// <summary>
        /// Viveiro da referência 6: caverna tomada pela Company (rocha, musgo, raízes, trepadeiras), o habitat central
        /// octogonal de vidro com a planta gigante que brilha, os habitats A-01..A-04 numa parede (o A-03 quebrado por
        /// dentro, as plantas saindo pelo chão), bandejas de cultivo G-01..G-04 com luz roxa, a estante de espécimes
        /// S-02, o console de clima, a porta "VIVARIUM NURSERY B", irrigação e caminhos de grade.
        /// </summary>
        private void BuildVivarium(FacilityKit k, DepthsNode n, float half, float height, Random rng)
        {
            Shell(k, n, half, height, darkConcrete, sealedDoors: false);
            FloorSkin(k, half, mossFloorMat);
            RoomSkin(k, n, half, rock, 0f, height);
            var teal = new Color(0.35f, 1f, 0.85f);
            var amberInk = new Color(0.95f, 0.75f, 0.35f);
            var closed = ClosedSides(n);
            int bays = closed.Count > 0 ? closed[0] : BackSide(n);
            int trays = closed.Count > 1 ? closed[1] : (bays + 1) % 4;

            // caminhos de grade: anel em volta do habitat e das portas até ele
            const float hab = 4.6f;
            for (int i = 0; i < 16; i++)
            {
                float a0 = i * Mathf.PI / 8f, a1 = (i + 1) * Mathf.PI / 8f;
                var p0 = V(Mathf.Cos(a0), 0f, Mathf.Sin(a0)) * 7.0f;
                var p1 = V(Mathf.Cos(a1), 0f, Mathf.Sin(a1)) * 7.0f;
                k.RotBox(grate, (p0 + p1) / 2f + Vector3.up * 0.008f, Quaternion.LookRotation(p1 - p0), V(2.0f, 0.01f, (p1 - p0).magnitude + 0.05f));
            }
            for (int d = 0; d < 4; d++)
            {
                if (n.Open[d])
                {
                    var door = S(d, n.DoorU[d], 0f, H(d) - 0.3f);
                    FloorLine(k, door, d % 2 == 0 ? V(door.x, 0f, Mathf.Sign(door.z) * 7.5f) : V(Mathf.Sign(door.x) * 7.5f, 0f, door.z), grate, 2.4f);
                }
            }

            CentralHabitat(k, hab, height, rng, 2580 + n.Index * 8);

            // habitats na parede
            string[] bayNames = { "A-01", "A-02", "A-03", "A-04" };
            for (int i = 0; i < 4; i++)
            {
                HabitatBay(k, n, bays, half, -9.6f + i * 4.4f, "HABITAT " + bayNames[i], 2582 + n.Index * 8 + i, i == 2, rng);
            }
            // bandejas de cultivo, estante de espécimes, porta da Company, console de clima
            for (int i = 0; i < 3; i++)
            {
                GrowTray(k, n, trays, half, -11.0f + i * 3.8f, $"GROW TRAY G-0{i + 1}", 2588 + n.Index * 8 + i, rng);
            }
            ShelfJars(k, n, trays, half, 1.8f, rng);
            ShelfJars(k, n, trays, half, 3.6f, rng);
            k.Label("SPECIMEN RACK S-02", S(trays, 2.7f, 3.3f, H(trays) - 0.04f), Inward(trays), 2.4f, amberInk, 2592 + n.Index * 8);
            StyledDoor(k, n, trays, half, 9.0f, DoorStyle.Hermetic, "VIVARIUM NURSERY B", 2593 + n.Index * 8);
            ClimateConsole(k, n, bays, half, 9.4f, 2594 + n.Index * 8, teal);

            // rochas nos cantos, raízes e trepadeiras descendo, irrigação
            foreach (var (x, z) in new[] { (-1f, -1f), (1f, 1f), (-1f, 1f), (1f, -1f) })
            {
                var corner = V(x * (half - 1.6f), 0f, z * (half - 1.6f));
                if (!Fits(corner - V(1.4f, 0f, 1.4f), corner + V(1.4f, 0f, 1.4f)))
                {
                    continue;
                }
                Claim(corner - V(1.4f, 0f, 1.4f), corner + V(1.4f, 0f, 1.4f));
                for (int i = 0; i < 4; i++)
                {
                    var p = corner + V(Rnd(rng, -0.8f, 0.8f), Rnd(rng, 0.2f, 0.9f), Rnd(rng, -0.8f, 0.8f));
                    k.RotBox(rock, p, Quaternion.Euler(rng.Next(-25, 25), rng.Next(360), rng.Next(-25, 25)), V(Rnd(rng, 1.0f, 1.9f), Rnd(rng, 0.8f, 1.8f), Rnd(rng, 1.0f, 1.8f)));
                }
                k.Collider(corner - V(1.3f, 0f, 1.3f), corner + V(1.3f, 1.6f, 1.3f));
                Plant(k, corner + V(-x * 1.4f, 0f, -z * 1.2f), 1.2f, leafGreen, 7, rng);
                Plant(k, corner + V(-x * 0.6f, 0f, -z * 1.6f), 0.7f, leafTealGlow, 5, rng);
            }
            for (int i = 0; i < 28; i++)
            {
                int d = rng.Next(4);
                var top = S(d, Rnd(rng, -HU(d) + 1f, HU(d) - 1f), height, H(d) - 0.1f);
                float len = Rnd(rng, 2.5f, 6.5f);
                var p = top;
                int segs = 4;
                for (int s = 0; s < segs; s++)
                {
                    var q = p + Vector3.down * (len / segs) + Inward(d) * Rnd(rng, -0.05f, 0.2f) + AlongU(d) * Rnd(rng, -0.3f, 0.3f);
                    k.Beam(i % 3 == 0 ? rootWood : vineMat, p, q, i % 3 == 0 ? 0.12f : 0.05f);
                    p = q;
                }
            }
            for (int i = 0; i < 14; i++)
            {
                var top = V(Rnd(rng, -half + 2f, half - 2f), height, Rnd(rng, -half + 2f, half - 2f));
                k.Beam(vineMat, top, top + Vector3.down * Rnd(rng, 1.0f, 3.5f), 0.04f);
            }
            foreach (int d in new[] { bays, trays })
            {
                k.Cylinder(steel, S(d, -HU(d), height - 1.4f, H(d) - 0.4f), S(d, HU(d), height - 1.4f, H(d) - 0.4f), 0.14f, 10);
                for (float u = -half + 2f; u < half - 1f; u += 3f)
                {
                    k.Cylinder(steel, S(d, u, height - 1.4f, H(d) - 0.4f), S(d, u, height - 1.75f, H(d) - 0.4f), 0.04f, 6);
                }
            }

            // o que aconteceu: o A-03 foi quebrado por dentro; as plantas avançaram pelo chão até a passagem
            int exit = Enumerable.Range(0, 4).FirstOrDefault(d => n.Open[d]);
            var from = S(bays, -9.6f + 2 * 4.4f, 0f, H(bays) - 2.4f);
            var to = S(exit, n.DoorU[exit], 0f, H(exit) - 4f);
            for (int i = 0; i < 9; i++)
            {
                var p = Vector3.Lerp(from, to, i / 9f) + V(Rnd(rng, -0.6f, 0.6f), 0f, Rnd(rng, -0.6f, 0.6f));
                var q = p + V(Rnd(rng, -0.9f, 0.9f), 0.02f, Rnd(rng, -0.9f, 0.9f));
                k.Beam(vineMat, p + Vector3.up * 0.03f, q, 0.05f);
                if (i % 2 == 0)
                {
                    Plant(k, p, Rnd(rng, 0.4f, 0.9f), i % 4 == 0 ? leafTealGlow : leafPurple, 5, rng);
                }
            }
            BrokenGlass(k, from + Inward(bays) * 0.6f, rng);
            k.RotBox(paper, from + Inward(bays) * 1.8f + V(0.6f, 0.012f, 0f), Quaternion.Euler(0f, rng.Next(360), 0f), V(0.3f, 0.01f, 0.4f));

            VivariumExtras(k, n, height, hab, rng);
            Fill(k, V(0f, height - 3f, 0f), 34f);
            k.Point(V(0f, height - 2f, 0f), teal, 300f, 30f, false);
            var hum = DrillFx.Source(k.Root, k.Root.TransformPoint(V(0f, 2f, 0f)), 22f, true);
            DrillFx.Loop(hum, DrillFx.FirstClip("FactoryAmbience1", "GhostDeviceHum"), 0.25f, 0.7f);
            ScanNode.Create(k.Root, from + Vector3.up * 2f, "Habitat A-03", "Broken from the inside", ScanNode.Danger, 1, 20);
            ScanNode.Create(k.Root, V(0f, 3f, 0f), "Central habitat", "Alien organism vivarium", ScanNode.Info, 1, 30);
        }

        /// <summary>Habitat central octogonal (raio R): base de concreto com o nome, vidro, aro aceso, morro de musgo e pedra, a planta gigante, plantas menores e cogumelos que brilham.</summary>
        private void CentralHabitat(FacilityKit k, float R, float height, Random rng, int seed)
        {
            Claim(V(-R - 0.8f, 0f, -R - 0.8f), V(R + 0.8f, 0f, R + 0.8f));
            const float baseH = 0.9f, top = 5.6f;
            var verts = new Vector3[8];
            for (int i = 0; i < 8; i++)
            {
                float a = i * Mathf.PI / 4f;
                verts[i] = V(Mathf.Cos(a), 0f, Mathf.Sin(a)) * R;
            }
            for (int i = 0; i < 8; i++)
            {
                var a = verts[i];
                var b = verts[(i + 1) % 8];
                var mid = (a + b) / 2f;
                var rot = Quaternion.LookRotation(b - a);
                k.RotBox(darkConcrete, mid + Vector3.up * (baseH / 2f), rot, V(0.5f, baseH, (b - a).magnitude + 0.2f));
                RotCollider(k, mid + Vector3.up * (baseH / 2f), rot, V(0.5f, baseH, (b - a).magnitude + 0.2f));
                GlassPanel(k, a, b, baseH, top, steel);
                k.RotBox(steel, mid + Vector3.up * (top + 0.12f), rot, V(0.3f, 0.25f, (b - a).magnitude + 0.15f));
                k.RotBox(cyanGlow, mid + Vector3.up * (top - 0.02f) - mid.normalized * 0.16f, rot, V(0.04f, 0.04f, (b - a).magnitude));
                k.RotBox(amberGlow, mid + Vector3.up * (baseH + 0.04f) + mid.normalized * 0.26f, rot, V(0.03f, 0.03f, (b - a).magnitude - 0.4f));
            }
            // placa da Company na face voltada para -z
            {
                var a = verts[5];
                var b = verts[6];
                var mid = (a + b) / 2f;
                var nrm = mid.normalized;
                k.Label("THE COMPANY  BIORESEARCH DIVISION", mid + nrm * 0.26f + Vector3.up * 0.5f, nrm, 2.6f, new Color(0.95f, 0.75f, 0.35f), seed, wear: 0.05f);
            }
            for (int i = 0; i < 4; i++)
            {
                var v = verts[i * 2];
                k.Beam(steel, v + Vector3.up * (top + 0.25f), V(v.x * 0.55f, height, v.z * 0.55f), 0.1f);
            }
            // dentro: morro, planta gigante, plantas menores, cogumelos
            k.Box(mossFloorMat, V(-R * 0.72f, 0.02f, -R * 0.72f), V(R * 0.72f, baseH - 0.2f, R * 0.72f), Faces.PY);
            for (int i = 0; i < 6; i++)
            {
                var p = V(Rnd(rng, -1.6f, 1.6f), baseH - 0.1f + Rnd(rng, 0f, 0.4f), Rnd(rng, -1.6f, 1.6f));
                k.RotBox(i % 2 == 0 ? rock : mossFloorMat, p, Quaternion.Euler(rng.Next(-20, 20), rng.Next(360), rng.Next(-20, 20)), V(Rnd(rng, 1.0f, 2.0f), Rnd(rng, 0.6f, 1.2f), Rnd(rng, 1.0f, 2.0f)));
            }
            Plant(k, V(0f, baseH + 0.4f, 0f), 3.9f, leafTealGlow, 20, rng);
            for (int i = 0; i < 7; i++)
            {
                float a = i / 7f * Mathf.PI * 2f;
                Plant(k, V(Mathf.Cos(a), 0f, Mathf.Sin(a)) * Rnd(rng, 2.0f, R - 0.8f) + Vector3.up * (baseH - 0.2f), Rnd(rng, 0.8f, 1.8f), i % 2 == 0 ? leafPurple : leafGreen, 6, rng);
            }
            for (int i = 0; i < 10; i++)
            {
                float a = (float)rng.NextDouble() * Mathf.PI * 2f;
                var p = V(Mathf.Cos(a), 0f, Mathf.Sin(a)) * Rnd(rng, 1.2f, R - 0.6f) + Vector3.up * (baseH - 0.2f);
                float h = Rnd(rng, 0.15f, 0.45f);
                k.Cylinder(cream, p, p + Vector3.up * h, 0.035f, 6);
                k.Cylinder(fungiGlow, p + Vector3.up * h, p + Vector3.up * (h + 0.06f), Rnd(rng, 0.08f, 0.17f), 10, caps: true);
            }
            k.Point(V(0f, 2.8f, 0f), new Color(0.35f, 1f, 0.85f), 260f, 10f, false);
            k.Spot(V(0f, height - 0.3f, 0f), Vector3.down, new Color(0.8f, 1f, 0.9f), 900f, height + 2f, 50f, false);
        }

        /// <summary>Habitat de parede (terrário): gabinete, vidro de frente e dos lados, cabeçalho com o nome, barra de cultivo, plantas; quebrado = sem o vidro da frente, cacos e plantas saindo.</summary>
        private bool HabitatBay(FacilityKit k, DepthsNode n, int d, float half, float u, string label, int seed, bool broken, Random rng)
        {
            half = Wd(d, half);
            const float hw = 1.9f, dep = 1.7f, baseH = 0.9f, top = 3.3f;
            if (!OffDoor(n, d, u, hw) || !Claim(S(d, u - hw - 0.15f, 0f, H(d) - dep - 1.0f), S(d, u + hw + 0.15f, 0f, H(d))))
            {
                return false;
            }
            var inward = Inward(d);
            WSolid(k, darkConcrete, d, u - hw, 0f, H(d) - dep, u + hw, baseH, H(d));
            WBox(k, steel, d, u - hw, baseH - 0.05f, H(d) - dep - 0.03f, u + hw, baseH, H(d));
            WBox(k, mossFloorMat, d, u - hw + 0.1f, baseH, H(d) - dep + 0.1f, u + hw - 0.1f, baseH + 0.05f, H(d) - 0.1f);
            foreach (float s in new[] { -1f, 1f })
            {
                WBox(k, steel, d, u + s * hw - 0.06f, baseH, H(d) - dep, u + s * hw + 0.06f, top, H(d) - dep + 0.12f);
                GlassPanel(k, S(d, u + s * hw, 0f, H(d) - dep), S(d, u + s * hw, 0f, H(d) - 0.02f), baseH, top, steel);
            }
            WBox(k, steel, d, u - hw, top, H(d) - dep, u + hw, top + 0.5f, H(d));
            k.Label(label, S(d, u, top + 0.25f, H(d) - dep - 0.01f), inward, 1.8f, new Color(0.95f, 0.75f, 0.35f), seed, wear: 0.05f);
            WBox(k, growGlow, d, u - hw + 0.2f, top - 0.06f, H(d) - dep + 0.3f, u + hw - 0.2f, top - 0.02f, H(d) - dep + 0.4f);
            for (int i = 0; i < 6; i++)
            {
                var p = S(d, u + Rnd(rng, -hw + 0.4f, hw - 0.4f), baseH + 0.05f, Rnd(rng, H(d) - dep + 0.4f, H(d) - 0.3f));
                Plant(k, p, Rnd(rng, 0.6f, 1.6f), i % 3 == 0 ? leafTealGlow : i % 3 == 1 ? leafPurple : leafGreen, 6, rng);
            }
            k.Point(S(d, u, top - 0.6f, H(d) - dep / 2f), new Color(1f, 0.55f, 0.95f), 40f, 3.5f, false);
            if (!broken)
            {
                GlassPanel(k, S(d, u - hw, 0f, H(d) - dep), S(d, u + hw, 0f, H(d) - dep), baseH, top, steel);
            }
            else
            {
                for (int i = 0; i < 6; i++)
                {
                    float su = Rnd(rng, -hw + 0.2f, hw - 0.2f);
                    bool low = i % 2 == 0;
                    float len = Rnd(rng, 0.2f, 0.6f);
                    k.RotBox(obsGlass, S(d, u + su, low ? baseH + len / 2f : top - len / 2f, H(d) - dep), Quaternion.LookRotation(inward) * Quaternion.Euler(0f, 0f, Rnd(rng, -15f, 15f)), V(Rnd(rng, 0.15f, 0.35f), len, 0.02f));
                }
                for (int i = 0; i < 4; i++)
                {
                    var p = S(d, u + Rnd(rng, -hw, hw), 0f, H(d) - dep - Rnd(rng, 0.3f, 1.2f));
                    var q = S(d, u + Rnd(rng, -hw + 0.4f, hw - 0.4f), baseH + 0.05f, H(d) - dep + 0.3f);
                    k.Beam(vineMat, q, p + Vector3.up * 0.03f, 0.05f);
                    Plant(k, p, Rnd(rng, 0.4f, 0.9f), leafTealGlow, 4, rng);
                }
            }
            return true;
        }

        /// <summary>Bandeja de cultivo na parede d: bancada, terra, fileiras de mudas, luz de cultivo roxa num pórtico.</summary>
        private bool GrowTray(FacilityKit k, DepthsNode n, int d, float half, float u, string label, int seed, Random rng)
        {
            half = Wd(d, half);
            const float hw = 1.6f, dep = 1.1f, h = 0.95f;
            if (!OffDoor(n, d, u, hw) || !Claim(S(d, u - hw - 0.1f, 0f, H(d) - dep - 1.0f), S(d, u + hw + 0.1f, 0f, H(d))))
            {
                return false;
            }
            var inward = Inward(d);
            WSolid(k, darkConcrete, d, u - hw, 0f, H(d) - dep, u + hw, h, H(d) - 0.05f);
            WBox(k, black, d, u - hw + 0.05f, h, H(d) - dep + 0.05f, u + hw - 0.05f, h + 0.12f, H(d) - 0.1f);
            WBox(k, mossFloorMat, d, u - hw + 0.1f, h + 0.12f, H(d) - dep + 0.1f, u + hw - 0.1f, h + 0.13f, H(d) - 0.15f);
            for (float pu = u - hw + 0.3f; pu < u + hw - 0.2f; pu += 0.42f)
            {
                for (int r = 0; r < 2; r++)
                {
                    Plant(k, S(d, pu, h + 0.13f, H(d) - dep + 0.3f + r * 0.45f), Rnd(rng, 0.25f, 0.45f), r == 0 ? leafTealGlow : leafGreen, 4, rng);
                }
            }
            foreach (float s in new[] { -1f, 1f })
            {
                WBox(k, steel, d, u + s * (hw - 0.05f) - 0.03f, h, H(d) - 0.15f, u + s * (hw - 0.05f) + 0.03f, h + 1.3f, H(d) - 0.09f);
            }
            WBox(k, steel, d, u - hw, h + 1.3f, H(d) - dep + 0.1f, u + hw, h + 1.38f, H(d) - 0.09f);
            WBox(k, growGlow, d, u - hw + 0.1f, h + 1.27f, H(d) - dep + 0.3f, u + hw - 0.1f, h + 1.3f, H(d) - dep + 0.45f);
            k.Label(label, S(d, u, 0.55f, H(d) - dep - 0.01f), inward, 1.4f, new Color(0.95f, 0.75f, 0.35f), seed);
            k.Point(S(d, u, h + 1.0f, H(d) - dep / 2f), new Color(1f, 0.5f, 0.9f), 30f, 3f, false);
            return true;
        }

        /// <summary>Console de clima de parede: tela com a planta, leituras (temperatura, umidade, CO2, névoa), teclinhas.</summary>
        private bool ClimateConsole(FacilityKit k, DepthsNode n, int d, float half, float u, int seed, Color teal)
        {
            half = Wd(d, half);
            if (!OffDoor(n, d, u, 1.2f) || !Claim(S(d, u - 1.2f, 0f, H(d) - 1.6f), S(d, u + 1.2f, 0f, H(d))))
            {
                return false;
            }
            var inward = Inward(d);
            WSolid(k, darkConcrete, d, u - 1.1f, 0f, H(d) - 0.7f, u + 1.1f, 1.0f, H(d));
            k.RotBox(steel, S(d, u, 1.05f, H(d) - 0.55f), Quaternion.LookRotation(inward) * Quaternion.Euler(-20f, 0f, 0f), V(2.2f, 0.08f, 0.5f));
            WBox(k, steel, d, u - 1.1f, 1.0f, H(d) - 0.25f, u + 1.1f, 3.0f, H(d));
            k.Quad(plantScreen, S(d, u - 0.45f, 2.05f, H(d) - 0.26f), inward, 0.9f, 0.75f);
            k.Label("CLIMATE CONTROL", S(d, u, 2.75f, H(d) - 0.26f), inward, 1.6f, teal, seed, wear: 0f);
            string[] lines = { "TEMP  27.8 C", "HUMID  94 %", "CO2  1200 PPM", "MIST  AUTO" };
            for (int i = 0; i < lines.Length; i++)
            {
                k.Label(lines[i], S(d, u + 0.55f, 2.3f - i * 0.2f, H(d) - 0.26f), inward, 0.75f, teal, seed + 1 + i, wear: 0f);
            }
            for (int i = 0; i < 6; i++)
            {
                WBox(k, i % 3 == 0 ? cyanGlow : black, d, u - 0.8f + i * 0.3f, 1.1f, H(d) - 0.62f, u - 0.65f + i * 0.3f, 1.16f, H(d) - 0.5f);
            }
            k.Point(S(d, u, 2.0f, H(d) - 1.0f), teal, 25f, 3f, false);
            return true;
        }
    }
}

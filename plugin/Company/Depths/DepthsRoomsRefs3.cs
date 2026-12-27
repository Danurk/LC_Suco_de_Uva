using System.Collections.Generic;
using System.Linq;
using BowserMod.World;
using UnityEngine;
using Faces = BowserMod.Company.FacilityKit.Faces;
using Random = System.Random;

namespace BowserMod.Company
{
    /// <summary>
    /// Salas das referências de 3/12 (tools/company/refs, "Imagem do ChatGPT 3 de dez..."). Por enquanto só a 1:
    /// câmara de teste de gravidade anômala.
    /// </summary>
    internal partial class DepthsManager
    {
        private bool BuildRefs3Room(FacilityKit k, DepthsNode n, float half, float height, Random rng)
        {
            switch (n.Kind)
            {
                case DepthsKind.GravityLab: BuildGravityLab(k, n, half, height, rng); return true;
                case DepthsKind.MutationLab: BuildMutationLab(k, n, half, height, rng); return true;
                // ainda não feitas à mão: a sala antiga mais parecida no lugar, para o mapa já dar para jogar
                case DepthsKind.AcousticLab: BuildAcousticLab(k, n, half, height, rng); return true;
                case DepthsKind.DeconHall: BuildDeconHall(k, n, half, height, rng); return true;
                case DepthsKind.ServerCore: BuildServerCore(k, n, half, height, rng); return true;
                case DepthsKind.Vivarium: BuildVivarium(k, n, half, height, rng); return true;
                case DepthsKind.WeaponsRange: BuildWeaponsRange(k, n, half, height, rng); return true;
                case DepthsKind.WasteRepository: BuildWasteRepository(k, n, half, height, rng); return true;
                case DepthsKind.SimSuite: BuildSimSuite(k, n, half, height, rng); return true;
                case DepthsKind.EntityHall: BuildEntityHall(k, n, half, height, rng); return true;
                default: return false;
            }
        }

        // ------------------------------------------------------------------ 1. câmara de teste de gravidade anômala

        private void BuildGravityLab(FacilityKit k, DepthsNode n, float half, float height, Random rng)
        {
            Shell(k, n, half, height, darkConcrete, sealedDoors: false);
            FloorSkin(k, half, concrete);
            int back = BackSide(n);
            int face = (back + 2) % 4;
            var inward = -DirVec(back);
            var violet = new Color(0.65f, 0.35f, 1f);

            // a coluna de distorção no meio (encolhe se as passagens não deixarem)
            float r = 0f;
            foreach (float tryR in new[] { 3.2f, 2.7f, 2.2f })
            {
                if (Claim(V(-tryR - 1.6f, 0f, -tryR - 1.6f), V(tryR + 1.6f, 0f, tryR + 1.6f)))
                {
                    r = tryR;
                    break;
                }
            }
            if (r > 0f)
            {
                GravityColumn(k, r, height, rng, violet, DirVec(face));
            }

            // deque de observação baixo na parede do fundo, com terminais virados para a coluna
            const float wy = 1.5f, ww = 3.2f;
            bool deck = !n.Open[back] && Fits(S(back, -HU(back), 0f, H(back) - ww - StairRun(wy) - 2.2f), S(back, HU(back), 0f, H(back)));
            if (deck)
            {
                Claim(S(back, -HU(back), 0f, H(back) - ww - 0.2f), S(back, HU(back), 0f, H(back)));
                k.Solid(darkConcrete, Vector3.Min(S(back, -HU(back), 0f, H(back) - ww), S(back, HU(back), wy - 0.12f, H(back))), Vector3.Max(S(back, -HU(back), 0f, H(back) - ww), S(back, HU(back), wy - 0.12f, H(back))));
                WBox(k, hazard, back, -HU(back), wy - 0.3f, H(back) - ww - 0.01f, HU(back), wy - 0.12f, H(back) - ww);
                float stairU = (rng.NextDouble() < 0.5 ? -1f : 1f) * (half * 0.45f);
                WalkwaySide(k, back, half, ww, wy, -half, half, -half + 0.3f, half - 0.3f, stairU, 2.2f);
                Unclaimed(() =>
                {
                    for (int i = -1; i <= 1; i++)
                    {
                        float u = i * 3.2f;
                        if (Mathf.Abs(u - stairU) < 2.2f)
                        {
                            u += 1.6f * Mathf.Sign(u - stairU + 0.01f);
                        }
                        DiagnosticTerminal(k, S(back, u, wy, H(back) - 1.2f), face, i == 0 ? screenWaveAmber : screens[(i + 5) % screens.Length]);
                        Chair(k, S(back, u, wy, H(back) - 2.5f), Quaternion.LookRotation(DirVec(back)).eulerAngles.y + rng.Next(-20, 20), knocked: i == 1 && rng.NextDouble() < 0.5);
                    }
                    RetroRack(k, S(back, -HU(back) + 1.2f, wy, H(back) - 0.5f), face, 2.3f, claim: false);
                    RetroRack(k, S(back, HU(back) - 1.2f, wy, H(back) - 0.5f), face, 2.3f, claim: false);
                    ResearchCrate(k, S(back, -HU(back) + 2.8f, wy, H(back) - 0.8f), face, rng);
                });
            }
            else
            {
                Console(k, S(back, -3f, 0f, H(back) - 1.2f), face, 3.0f, rng);
                Console(k, S(back, 3f, 0f, H(back) - 1.2f), face, 3.0f, rng);
            }

            // plataformas de teste inclinadas nos quadrantes (até três)
            int platforms = 0;
            var quads = new[] { (-1f, -1f), (1f, -1f), (-1f, 1f), (1f, 1f) }.OrderBy(_ => rng.Next()).ToList();
            foreach (var (sx, sz) in quads)
            {
                if (platforms >= 3)
                {
                    break;
                }
                var c = V(sx * half * 0.55f, 0f, sz * half * 0.55f);
                int f = Mathf.Abs(c.x) > Mathf.Abs(c.z) ? (c.x > 0f ? 3 : 1) : (c.z > 0f ? 2 : 0);
                if (TestPlatform(k, c, f, $"T-0{platforms + 1}", 2300 + n.Index * 4 + platforms, Rnd(rng, 12f, 24f)))
                {
                    platforms++;
                    var tape = At(c, f, 0f, 0f, 0f);
                    k.Box(floorYellow, tape + V(-2.4f, 0.004f, -2.4f), tape + V(2.4f, 0.009f, -2.3f), Faces.PY);
                    k.Box(floorYellow, tape + V(-2.4f, 0.004f, 2.3f), tape + V(2.4f, 0.009f, 2.4f), Faces.PY);
                }
            }

            // porta de pesquisa, letreiros e logo
            foreach (int d in SidesClosedFirst(n).Where(d => d != back))
            {
                if (StyledDoor(k, n, d, half, rng.NextDouble() < 0.5 ? -half * 0.45f : half * 0.45f, DoorStyle.Clinical, "RESEARCH ACCESS", 2320 + n.Index))
                {
                    break;
                }
            }
            int sideA = (back + 1) % 4, sideB = (back + 3) % 4;
            WallText(k, sideA, half, 0f, 5.6f, "TEST SECTOR G-3", 5.0f, Ink, 2330 + n.Index, floorYellow);
            WallText(k, sideB, half, 0f, 5.8f, "GRAVITY DISTORTION RESEARCH", 6.5f, new Color(0.95f, 0.6f, 0.2f), 2331 + n.Index);
            k.Label("TEST PLATFORMS  OBSERVATION  DATA ARCHIVE >", S(sideB, 0f, 4.7f, H(sideB) - 0.02f), -DirVec(sideB), 6.0f, Ink, 2332 + n.Index);
            CompanyLogo(k, S(back, 0f, deck ? 5.6f : 4.6f, H(back) - 0.02f), inward, 1.6f, Ink, 2333 + n.Index, "THE COMPANY  SITE C-17");

            // emissores menores nos cantos do teto
            foreach (var (x, z) in new[] { (-1f, -1f), (1f, 1f) })
            {
                FieldEmitter(k, V(x * (half - 4.5f), height, z * (half - 4.5f)), 0.9f, violetGlow, violet, 260f);
            }

            // o que aconteceu: caixa arrebentada no chão perto da coluna, prancheta largada
            if (r > 0f)
            {
                var spot = V(r + 1.0f, 0f, -r * 0.4f);
                Rubble(k, spot, rng);
                k.RotBox(paper, V(-r - 0.9f, 0.015f, r * 0.5f), Quaternion.Euler(0f, rng.Next(360), 0f), V(0.3f, 0.005f, 0.42f));
            }

            Lights(k, half, height, 6f);
            Story(k, n, half, height, rng);
            Clutter(k, n, half, rng, PaletteFor(n.Kind));
            var hum = DrillFx.Source(k.Root, k.Root.TransformPoint(V(0f, 3f, 0f)), 26f, true);
            DrillFx.Loop(hum, DrillFx.FirstClip("GhostDeviceHum", "BigMachineRoom1", "FactoryAmbience1"), 0.45f, 0.75f);
            ScanNode.Create(k.Root, V(0f, 2.4f, 0f), "Gravity test chamber", "Field active. Do not cross the rail", ScanNode.Danger, 1, 25);
        }

        // ------------------------------------------------------------------ 2. laboratório de mutação (mapa 1)

        /// <summary>
        /// Laboratório de pesquisa de mutação, branco e frio como a referência: tanques de crescimento G-01..G-03 numa
        /// parede (o G-03 estourou e o rastro vai até a porta), a refrigeração de espécimes e a porta R-204 ao lado;
        /// na outra parede a câmara de teste B (vidro, tomada por planta mutante, vidro trincado) e as cápsulas
        /// P-01/P-02 com o terminal; duas bancadas em ilha no meio, corredor livre entre as portas.
        /// </summary>
        private void BuildMutationLab(FacilityKit k, DepthsNode n, float half, float height, Random rng)
        {
            Shell(k, n, half, height, concrete, sealedDoors: false);
            FloorSkin(k, half, tileWhite);
            RoomSkin(k, n, half, whitePanel, 0f, height);
            RoomBand(k, n, half, steel, 0f, 0.16f, 0.03f);
            RoomBand(k, n, half, cyanGlow, 3.02f, 3.07f, 0.03f);
            PanelCeiling(k, half, height, whitePanel, steel, 2.0f, new Color(0.85f, 0.95f, 1f), 700f);
            var ink = new Color(0.12f, 0.22f, 0.27f);
            int t = BackSide(n, 1);
            int c = (t + 2) % 4;
            Vector3 In(int d) => -DirVec(d);

            // --- parede dos tanques: G-01..G-03, porta R-204, refrigeração, armário de vidro
            var tankU = new[] { -10.2f, -7.0f, -3.8f };
            for (int i = 0; i < tankU.Length; i++)
            {
                GrowthTank(k, S(t, tankU[i], 0f, H(t) - 1.7f), In(t), 1.0f, 3.3f, $"G-0{i + 1}", 2400 + n.Index * 8 + i, specimenCyan, height, broken: i == 2, rng);
            }
            k.Label("GROWTH TANKS", S(t, -7.0f, 6.0f, H(t) - 0.02f), In(t), 3.2f, ink, 2410 + n.Index, wear: 0.03f);
            StyledDoor(k, n, t, half, -0.2f, DoorStyle.Clinical, "R-204 RESEARCH", 2411 + n.Index);
            SpecimenFridge(k, n, t, half, 3.5f, 3, 2412 + n.Index);
            GlassCabinet(k, n, t, half, 7.0f);
            Sink(k, n, t, half, 9.2f);
            Extinguisher(k, n, t, half, 11.4f);
            Intercom(k, S(t, 1.5f, 1.5f, H(t) - 0.02f), In(t));

            // --- parede da câmara: câmara de teste B (vidro), cápsulas P-01/P-02, terminal
            var ca = S(c, -11.6f, 0f, H(c) - 0.25f);
            var cb = S(c, -3.4f, 0f, H(c) - 5.4f);
            var cmin = Vector3.Min(ca, cb);
            var cmax = Vector3.Max(ca, cb);
            if (GlassRoom(k, cmin, cmax, 4.4f, "TEST CHAMBER B", (c + 2) % 4, 2420 + n.Index, new Color(0.45f, 0.95f, 0.85f)))
            {
                Unclaimed(() => MutantGrowth(k, cmin, cmax, c, half, rng));
            }
            WallText(k, c, half, -7.5f, 5.6f, "TEST CHAMBER B", 4.6f, ink, 2421 + n.Index, cyanGlow);
            k.Label("CONTAINMENT // MUTATION STUDY", S(c, -7.5f, 4.95f, H(c) - 0.02f), In(c), 4.2f, ink, 2422 + n.Index, wear: 0.03f);
            Sign(k, S(c, -1.9f, 3.6f, H(c) - 0.02f), In(c), signBio, 0.75f);
            for (int i = 0; i < 3; i++)
            {
                var p = S(c, -1.9f, 2.5f - i * 0.42f, H(c) - 0.02f);
                k.Label($"B-0{i + 1}", p - Vector3.Cross(Vector3.up, In(c)) * 0.12f, In(c), 0.42f, ink, 2423 + n.Index + i, wear: 0.02f);
                var led = S(c, -1.55f, 2.5f - i * 0.42f, H(c) - 0.03f);
                k.Box(i == 0 ? ledRed : cyanGlow, led - V(0.06f, 0.06f, 0.06f), led + V(0.06f, 0.06f, 0.06f));
            }
            HorizontalPod(k, S(c, 0.6f, 0f, H(c) - 1.4f), (c + 2) % 4, "P-01", 2430 + n.Index, occupied: false, open: false);
            HorizontalPod(k, S(c, 4.4f, 0f, H(c) - 1.4f), (c + 2) % 4, "P-02", 2431 + n.Index, occupied: true, open: true);
            DiagnosticTerminal(k, S(c, 7.6f, 0f, H(c) - 1.0f), (c + 2) % 4, plantScreen);
            GlassCabinet(k, n, c, half, 10.0f);
            Extinguisher(k, n, c, half, 11.8f);

            // --- ilhas de bancada (o meio fica livre entre as duas portas)
            ResearchBench(k, S(t, 0f, 0f, 5.0f), t, 5.0f, rng, screenStatusCyan);
            ResearchBench(k, S(c, 0f, 0f, 5.0f), c, 5.0f, rng, plantScreen);
            Cart(k, S(t, -9.0f, 0f, 5.2f));
            Cart(k, S(c, 6.5f, 0f, 6.0f));

            // --- faixas de guia no chão (ciano) de uma porta a outra, como na planta da referência
            for (int d = 0; d < 4; d++)
            {
                if (!n.Open[d])
                {
                    continue;
                }
                var door = S(d, n.DoorU[d], 0f, H(d) - 0.3f);
                var mid = d % 2 == 0 ? V(door.x, 0f, 0f) : V(0f, 0f, door.z);
                FloorLine(k, door, mid, cyanGlow);
                FloorLine(k, mid, Vector3.zero, cyanGlow);
            }

            // --- câmeras, sensores, saídas de ar
            WallCamera(k, S(t, 12.0f, 7.0f, H(t) - 0.02f), In(t));
            WallCamera(k, S(c, 12.0f, 7.0f, H(c) - 0.02f), In(c));
            EnvSensor(k, S(c, 2.6f, 2.6f, H(c) - 0.02f), In(c));
            foreach (var (x, z) in new[] { (-5f, -9f), (5f, 9f), (-9f, 5f), (9f, -5f) })
            {
                k.Box(grate, V(x - 0.6f, height - 0.045f, z - 0.3f), V(x + 0.6f, height - 0.03f, z + 0.3f), Faces.NY);
            }

            // --- letreiros
            WallText(k, 0, half, n.Open[0] ? n.DoorU[0] : 0f, 6.3f, "MUTATION RESEARCH LAB", 8.0f, ink, 2440 + n.Index, cyanGlow);
            CompanyLogo(k, S(2, n.Open[2] ? 6.5f : 0f, 5.8f, H(2) - 0.02f), In(2), 1.5f, ink, 2441 + n.Index, "THE COMPANY  BIOMEDICAL DIVISION");

            // --- o que aconteceu: o G-03 estourou; o rastro sai pela porta sul; papéis no chão, banco caído
            var burst = S(t, -3.8f, 0f, H(t) - 1.7f);
            int exit = n.Open[2] ? 2 : n.Open[0] ? 0 : (t + 1) % 4;
            var exitDoor = S(exit, n.DoorU[exit], 0f, H(exit) - 1.0f);
            CautionTape(k, S(t, -6.0f, 0f, H(t) - 3.6f), S(t, -1.6f, 0f, H(t) - 3.6f));
            for (int i = 1; i <= 7; i++)
            {
                float f = i / 8f;
                var p = Vector3.Lerp(burst, exitDoor, f) + V(Rnd(rng, -0.4f, 0.4f), 0f, Rnd(rng, -0.4f, 0.4f));
                Puddle(k, p, Mathf.Lerp(0.9f, 0.35f, f), spill, rng);
            }
            Chair(k, S(t, -2.0f, 0f, 7.6f), rng.Next(360), knocked: true);
            for (int i = 0; i < 6; i++)
            {
                var p = S(t, Rnd(rng, -3f, 1f), 0.012f + i * 0.001f, Rnd(rng, 6.8f, 8.4f));
                k.RotBox(paper, p, Quaternion.Euler(0f, rng.Next(360), 0f), V(0.22f, 0.004f, 0.3f));
            }

            k.Point(V(0f, height - 2.2f, 0f), new Color(0.85f, 0.95f, 1f), 380f, half * 2.2f, false);
            var hum = DrillFx.Source(k.Root, k.Root.TransformPoint(V(0f, 3f, 0f)), 22f, true);
            DrillFx.Loop(hum, DrillFx.FirstClip("FactoryAmbience1", "BigMachineRoom1"), 0.3f, 1.05f);
            ScanNode.Create(k.Root, S(t, -3.8f, 2.0f, H(t) - 1.7f), "Growth tank G-03", "Ruptured. Specimen not recovered", ScanNode.Danger, 1, 20);
            ScanNode.Create(k.Root, V(0f, 2.4f, 0f), "Mutation research lab", "Biomedical division", ScanNode.Info, 1, 30);
        }

        /// <summary>
        /// Tanque de crescimento da referência: base e tampa brancas com anel de led ciano, cilindro de vidro com o
        /// espécime (coral no líquido), quatro hastes, mangueiras até o teto. Estourado: só cacos e um resto de líquido.
        /// </summary>
        private bool GrowthTank(FacilityKit k, Vector3 floor, Vector3 front, float r, float h, string label, int seed, Material liquid, float ceiling, bool broken, Random rng)
        {
            if (!Claim(floor - V(r + 0.6f, 0f, r + 0.6f), floor + V(r + 0.6f, 0f, r + 0.6f)))
            {
                return false;
            }
            const float baseH = 0.9f, capH = 0.7f;
            float top = baseH + h;
            k.Cylinder(whitePanel, floor, floor + Vector3.up * baseH, r + 0.28f, 24, caps: true);
            k.Cylinder(cyanGlow, floor + Vector3.up * 0.1f, floor + Vector3.up * 0.16f, r + 0.29f, 24);
            k.Cylinder(cyanGlow, floor + Vector3.up * (baseH - 0.05f), floor + Vector3.up * baseH, r + 0.29f, 24);
            k.Cylinder(whitePanel, floor + Vector3.up * top, floor + Vector3.up * (top + capH), r + 0.28f, 24, caps: true);
            k.Cylinder(cyanGlow, floor + Vector3.up * top, floor + Vector3.up * (top + 0.05f), r + 0.29f, 24);
            k.Label(label, floor + front * (r + 0.29f) + Vector3.up * 0.5f, front, 0.62f, new Color(0.15f, 0.22f, 0.25f), seed, wear: 0.04f);
            for (int i = 0; i < 4; i++)
            {
                float a = i * Mathf.PI / 2f + Mathf.PI / 4f;
                var p = floor + V(Mathf.Cos(a), 0f, Mathf.Sin(a)) * (r + 0.06f);
                k.Box(steel, p + V(-0.04f, baseH, -0.04f), p + V(0.04f, top, 0.04f));
            }
            // mangueiras e tubos até o teto
            var side = Vector3.Cross(Vector3.up, front);
            foreach (float s in new[] { -0.45f, 0.35f })
            {
                var p = floor - front * (r * 0.4f) + side * s;
                k.Cylinder(steel, p + Vector3.up * (top + capH), p + Vector3.up * ceiling, s < 0f ? 0.09f : 0.06f, 10);
            }
            if (!broken)
            {
                k.Cylinder(liquid, floor + Vector3.up * baseH, floor + Vector3.up * top, r, 24);
                k.Point(floor + Vector3.up * (baseH + h * 0.55f) + front * (r + 0.4f), new Color(0.5f, 0.95f, 1f), 45f, 4.5f, false);
            }
            else
            {
                // resto do líquido no fundo e cacos presos na borda de baixo e de cima
                k.Cylinder(liquid, floor + Vector3.up * baseH, floor + Vector3.up * (baseH + 0.12f), r * 0.98f, 24, caps: true);
                for (int i = 0; i < 14; i++)
                {
                    float a = i / 14f * Mathf.PI * 2f + Rnd(rng, -0.1f, 0.1f);
                    bool low = i % 2 == 0;
                    float len = low ? Rnd(rng, 0.25f, 0.8f) : Rnd(rng, 0.15f, 0.5f);
                    var p = floor + V(Mathf.Cos(a), 0f, Mathf.Sin(a)) * r + Vector3.up * (low ? baseH + len / 2f : top - len / 2f);
                    k.RotBox(obsGlass, p, Quaternion.Euler(0f, -a * Mathf.Rad2Deg + 90f, Rnd(rng, -12f, 12f)), V(Rnd(rng, 0.12f, 0.3f), len, 0.02f));
                }
                for (int i = 0; i < 10; i++)
                {
                    var p = floor + front * Rnd(rng, r + 0.5f, r + 2.2f) + side * Rnd(rng, -1.4f, 1.4f) + Vector3.up * 0.012f;
                    k.RotBox(obsGlass, p, Quaternion.Euler(0f, rng.Next(360), 0f), V(Rnd(rng, 0.1f, 0.35f), 0.015f, Rnd(rng, 0.08f, 0.3f)));
                }
                k.Point(floor + Vector3.up * 1.2f + front * (r + 0.4f), new Color(0.5f, 0.95f, 1f), 12f, 3f, false);
            }
            k.Collider(floor - V(r + 0.28f, 0f, r + 0.28f), floor + V(r + 0.28f, top + capH, r + 0.28f));
            return true;
        }

        /// <summary>A planta mutante tomando a câmara B: canteiro de musgo, touceiras de folhas (algumas acesas), trepadeiras pelo vidro e uma rachadura por onde ela começa a sair.</summary>
        private void MutantGrowth(FacilityKit k, Vector3 min, Vector3 max, int wallSide, float half, Random rng)
        {
            half = Wd(wallSide, half);
            var center = (min + max) / 2f;
            k.Box(mossFloorMat, V(min.x + 0.15f, 0.01f, min.z + 0.15f), V(max.x - 0.15f, 0.06f, max.z - 0.15f), Faces.PY);
            k.Box(steel, V(center.x - 0.9f, 0f, center.z - 0.9f), V(center.x + 0.9f, 0.5f, center.z + 0.9f));
            k.Box(mossFloorMat, V(center.x - 0.85f, 0.5f, center.z - 0.85f), V(center.x + 0.85f, 0.52f, center.z + 0.85f), Faces.PY);
            Plant(k, center + Vector3.up * 0.5f, 3.4f, leafTealGlow, 14, rng);
            for (int i = 0; i < 9; i++)
            {
                var p = V(Rnd(rng, min.x + 0.5f, max.x - 0.5f), 0.05f, Rnd(rng, min.z + 0.5f, max.z - 0.5f));
                Plant(k, p, Rnd(rng, 0.9f, 2.4f), i % 3 == 0 ? leafTealGlow : i % 3 == 1 ? leafPurple : leafGreen, 7, rng);
            }
            // trepadeiras subindo pelos cantos e pelo teto da câmara
            var corners = new[] { V(min.x + 0.1f, 0f, min.z + 0.1f), V(max.x - 0.1f, 0f, min.z + 0.1f), V(max.x - 0.1f, 0f, max.z - 0.1f), V(min.x + 0.1f, 0f, max.z - 0.1f) };
            foreach (var corner in corners)
            {
                var p = corner;
                for (int s = 0; s < 6; s++)
                {
                    var q = p + V(Rnd(rng, -0.25f, 0.25f), 0.7f, Rnd(rng, -0.25f, 0.25f));
                    q.x = Mathf.Clamp(q.x, min.x + 0.08f, max.x - 0.08f);
                    q.z = Mathf.Clamp(q.z, min.z + 0.08f, max.z - 0.08f);
                    k.Beam(vineMat, p, q, 0.06f);
                    p = q;
                }
                k.Beam(vineMat, p, Vector3.Lerp(p, center + Vector3.up * p.y, 0.6f), 0.05f);
            }
            // a rachadura no vidro da frente e a planta escapando por ela
            var outward = -DirVec(wallSide);
            var crack = center + outward * (Mathf.Abs(Vector3.Dot(max - min, outward)) / 2f + 0.075f);
            crack.y = 1.6f;
            var along = Vector3.Cross(Vector3.up, outward);
            crack += along * 1.6f;
            k.Quad(glassCrack, crack, outward, 2.0f, 2.0f);
            var tip = crack + outward * 0.1f;
            for (int i = 0; i < 3; i++)
            {
                var p = tip + Vector3.up * (0.2f - i * 0.25f);
                var q = p + outward * Rnd(rng, 0.8f, 1.6f) + along * Rnd(rng, -0.6f, 0.6f);
                q.y = 0.03f;
                k.Beam(vineMat, p, Vector3.Lerp(p, q, 0.5f) + Vector3.up * 0.3f, 0.05f);
                k.Beam(vineMat, Vector3.Lerp(p, q, 0.5f) + Vector3.up * 0.3f, q, 0.045f);
                Plant(k, q, 0.6f, leafTealGlow, 4, rng);
            }
            k.Point(center + Vector3.up * 2.2f, new Color(0.4f, 1f, 0.85f), 60f, 6f, false);
        }

        /// <summary>Touceira: folhas em pares de quads (dos dois lados), em leque e de alturas diferentes.</summary>
        private void Plant(FacilityKit k, Vector3 root, float h, Material leaf, int blades, Random rng)
        {
            for (int i = 0; i < blades; i++)
            {
                float a = (i + Rnd(rng, -0.3f, 0.3f)) / blades * Mathf.PI * 2f;
                var dir = V(Mathf.Cos(a), 0f, Mathf.Sin(a));
                float bh = h * Rnd(rng, 0.55f, 1f), bw = bh * 0.38f;
                var normal = Vector3.Cross(Vector3.up, dir);
                var center = root + dir * Rnd(rng, 0.05f, 0.25f) * h + Vector3.up * (bh / 2f);
                k.Quad(leaf, center, normal, bw, bh);
                k.Quad(leaf, center, -normal, bw, bh);
            }
        }

        /// <summary>Faixa fina pintada no chão de a até b (só eixos: faz um L se precisar).</summary>
        private void FloorLine(FacilityKit k, Vector3 a, Vector3 b, Material m, float w = 0.1f)
        {
            var corner = V(b.x, 0f, a.z);
            foreach (var (p, q) in new[] { (a, corner), (corner, b) })
            {
                var lo = Vector3.Min(p, q) - V(w / 2f, 0f, w / 2f);
                var hi = Vector3.Max(p, q) + V(w / 2f, 0f, w / 2f);
                if (hi.x - lo.x > w + 0.01f || hi.z - lo.z > w + 0.01f)
                {
                    k.Box(m, V(lo.x, 0.006f, lo.z), V(hi.x, 0.011f, hi.z), Faces.PY);
                }
            }
        }

        /// <summary>
        /// Coluna de distorção gravitacional no meio da sala: disco e anel aceso no chão, barras de luz violeta em volta,
        /// aros em várias alturas, espiral girando, o emissor no teto, corrimão octogonal e as coisas flutuando dentro
        /// (caixas, ferramenta, um cilindro e um funcionário de cabeça para baixo, girando devagar).
        /// </summary>
        private void GravityColumn(FacilityKit k, float r, float height, Random rng, Color violet, Vector3 gateDir)
        {
            float top = height - 1.3f;
            k.Box(black, V(-r, 0.005f, -r), V(r, 0.01f, r), Faces.PY);
            k.Cylinder(grate, V(0f, 0.01f, 0f), V(0f, 0.03f, 0f), r - 0.1f, 24, caps: true);
            for (int i = 0; i < 40; i++)
            {
                float a = i / 40f * Mathf.PI * 2f;
                foreach (float rr in new[] { r, r * 0.6f })
                {
                    var p = V(Mathf.Cos(a) * rr, 0.035f, Mathf.Sin(a) * rr);
                    k.RotBox(violetGlow, p, Quaternion.Euler(0f, -a * Mathf.Rad2Deg, 0f), V(0.1f, 0.01f, rr * Mathf.PI * 2f / 40f + 0.02f));
                }
            }
            // barras verticais de luz (o "tubo" do campo) e aros
            for (int i = 0; i < 24; i++)
            {
                if (i % 3 == 1)
                {
                    continue;
                }
                float a = i / 24f * Mathf.PI * 2f;
                var p = V(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r);
                k.Box(violetGlow, p + V(-0.015f, 0.2f, -0.015f), p + V(0.015f, top, 0.015f));
            }
            for (float y = 1.5f; y < top; y += 2.2f)
            {
                k.Cylinder(violetGlow, V(0f, y, 0f), V(0f, y + 0.03f, 0f), r, 32);
            }
            // espiral girando
            var spiral = k.Part("GravitySpiral", Vector3.zero);
            for (int i = 0; i < 60; i++)
            {
                float t = i / 60f;
                float a = t * Mathf.PI * 2f * 3f;
                var p = V(Mathf.Cos(a) * r * 0.85f, 0.6f + t * (top - 1.2f), Mathf.Sin(a) * r * 0.85f);
                spiral.RotBox(violetGlow, p, Quaternion.Euler(0f, -a * Mathf.Rad2Deg, 15f), V(0.04f, 0.04f, 0.35f));
            }
            spiral.Flush("GravitySpiral");
            var sh = spiral.Root.gameObject.AddComponent<Hover>();
            sh.Home = Vector3.zero;
            sh.SpinSpeed = 14f;

            FieldEmitter(k, V(0f, height, 0f), r + 0.4f, violetGlow, violet, 700f);
            k.Point(V(0f, 3.2f, 0f), violet, 420f, 14f, false);

            // corrimão octogonal em volta com um portão de acesso aberto (virado para a frente da sala) e faixa de perigo
            float R = r + 1.2f;
            int gate = 0;
            float best = -2f;
            for (int i = 0; i < 8; i++)
            {
                float am = (i + 1f) / 8f * Mathf.PI * 2f;
                float dot = Vector3.Dot(V(Mathf.Cos(am), 0f, Mathf.Sin(am)), gateDir);
                if (dot > best)
                {
                    best = dot;
                    gate = i;
                }
            }
            for (int i = 0; i < 8; i++)
            {
                float a0 = (i + 0.5f) / 8f * Mathf.PI * 2f, a1 = (i + 1.5f) / 8f * Mathf.PI * 2f;
                var p0 = V(Mathf.Cos(a0) * R, 0f, Mathf.Sin(a0) * R);
                var p1 = V(Mathf.Cos(a1) * R, 0f, Mathf.Sin(a1) * R);
                if (i == gate)
                {
                    GravityGate(k, p0, p1);
                }
                else
                {
                    Railing(k, p0, p1);
                }
                var mid = (p0 + p1) / 2f;
                k.RotBox(floorYellow, mid + Vector3.up * 0.012f - mid.normalized * 0.4f, Quaternion.LookRotation(p1 - p0), V(0.12f, 0.01f, (p1 - p0).magnitude));
            }

            // coisas flutuando
            int count = 5;
            for (int i = 0; i < count; i++)
            {
                float a = i * Mathf.PI * 2f / count + Rnd(rng, -0.3f, 0.3f);
                float rr = Rnd(rng, 0.6f, r - 0.7f);
                var home = V(Mathf.Cos(a) * rr, Rnd(rng, 1.8f, top - 1.5f), Mathf.Sin(a) * rr);
                var part = k.Part("Floating" + i, home);
                switch (i % 4)
                {
                    case 0:
                        part.Box(olive, V(-0.45f, -0.3f, -0.35f), V(0.45f, 0.3f, 0.35f));
                        part.Box(black, V(-0.46f, 0.05f, -0.36f), V(0.46f, 0.09f, 0.36f));
                        break;
                    case 1:
                        part.Box(crate, V(-0.3f, -0.3f, -0.3f), V(0.3f, 0.3f, 0.3f));
                        part.Box(steel, V(-0.31f, -0.04f, -0.31f), V(0.31f, 0.04f, 0.31f));
                        break;
                    case 2:
                        part.Beam(steel, V(-0.3f, 0f, 0f), V(0.3f, 0f, 0f), 0.05f);
                        part.Box(steel, V(0.25f, -0.07f, -0.04f), V(0.38f, 0.07f, 0.04f));
                        break;
                    default:
                        part.Cylinder(yellowPipe, V(0f, -0.35f, 0f), V(0f, 0.35f, 0f), 0.18f, 12, caps: true);
                        break;
                }
                part.Flush("Floating" + i);
                var h = part.Root.gameObject.AddComponent<Hover>();
                h.Home = home;
                h.BobHeight = Rnd(rng, 0.2f, 0.5f);
                h.BobPeriod = Rnd(rng, 5f, 9f);
                h.SpinAxis = new Vector3(Rnd(rng, -1f, 1f), 1f, Rnd(rng, -1f, 1f)).normalized;
                h.SpinSpeed = Rnd(rng, 8f, 20f) * (rng.NextDouble() < 0.5 ? -1f : 1f);
                h.OrbitSpeed = Rnd(rng, 4f, 9f);
                h.Phase = Rnd(rng, 0f, 20f);
            }
            // o funcionário que ficou preso no campo
            var bodyHome = V(0.4f, Mathf.Min(top - 0.5f, 6.0f), -0.3f);
            var body = k.Part("FloatingEmployee", bodyHome);
            FrozenBody(body, Vector3.zero, Quaternion.Euler(165f, rng.Next(360), 12f), frozen: false);
            var bh = body.Root.gameObject.AddComponent<Hover>();
            bh.Home = bodyHome;
            bh.BobHeight = 0.25f;
            bh.BobPeriod = 11f;
            bh.SpinSpeed = 5f;
            bh.OrbitSpeed = 2.5f;
            // o campo de verdade: quem entra flutua (GravityField, cada cliente o seu jogador)
            GravityField.Register(k.Root, r, top);
        }

        /// <summary>Portão aberto no corrimão da coluna: dois postes listrados, placa de aviso e o texto no chão.</summary>
        private void GravityGate(FacilityKit k, Vector3 p0, Vector3 p1)
        {
            var along = (p1 - p0).normalized;
            var outward = ((p0 + p1) / 2f).normalized;
            foreach (var p in new[] { p0, p1 })
            {
                k.Solid(steel, p + V(-0.08f, 0f, -0.08f), p + V(0.08f, 1.5f, 0.08f));
                k.Box(hazard, p + V(-0.09f, 0.9f, -0.09f), p + V(0.09f, 1.2f, 0.09f));
                k.Cylinder(redGlass, p + Vector3.up * 1.5f, p + Vector3.up * 1.62f, 0.07f, 10, caps: true);
            }
            // a corrente que fechava o portão, solta no chão de um lado
            for (int i = 0; i < 8; i++)
            {
                var c = p0 + along * (0.12f + i * 0.09f) + outward * (0.05f * (i % 2)) + Vector3.up * 0.02f;
                k.RotBox(steel, c, Quaternion.LookRotation(along) * Quaternion.Euler(0f, 0f, i % 2 == 0 ? 0f : 90f), V(0.025f, 0.05f, 0.09f));
            }
            var sign = p1 + Vector3.up * 1.25f + outward * 0.1f;
            k.RotBox(hazard, sign, Quaternion.LookRotation(outward), V(0.7f, 0.42f, 0.02f));
            k.Label("FIELD ACCESS", sign + Vector3.up * 0.09f + outward * 0.012f, outward, 0.6f, new Color(0.1f, 0.06f, 0.02f), 2399);
            k.Label("TETHER REQUIRED", sign - Vector3.up * 0.09f + outward * 0.012f, outward, 0.6f, new Color(0.1f, 0.06f, 0.02f), 2398);
            var mid = (p0 + p1) / 2f;
            k.Label("ZERO-G ZONE", mid + outward * 0.9f + Vector3.up * 0.015f, Vector3.up, 1.6f, floorYellow.color, 2397);
        }
    }
}

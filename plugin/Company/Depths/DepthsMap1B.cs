using System.Linq;
using BowserMod.World;
using UnityEngine;
using Faces = BowserMod.Company.FacilityKit.Faces;
using Random = System.Random;

namespace BowserMod.Company
{
    /// <summary>Salas do mapa 1 feitas à mão (referências de 3/12): campo de tiro, depósito de resíduos, simulação e salão da entidade.</summary>
    internal partial class DepthsManager
    {
        // ------------------------------------------------------------------ 7. câmara de provas de armas

        /// <summary>
        /// Campo de tiro B-3 da referência 7: quatro pistas com barreiras de concreto até a parede de impacto (fuligem,
        /// furos, arranhões de algo que não caiu), alvos pendurados em trilhos, a ponte rolante amarela "TEST RANGE
        /// B-3", a cabine de observação elevada com escada, a mesa de análise balística, prateleiras de munição,
        /// cápsulas no chão atrás da linha amarela e a porta blindada B-3.
        /// </summary>
        private void BuildWeaponsRange(FacilityKit k, DepthsNode n, float half, float height, Random rng)
        {
            Shell(k, n, half, height, darkConcrete, sealedDoors: false);
            FloorSkin(k, half, darkConcrete);
            RoomBand(k, n, half, olive, 0f, 2.2f, 0.03f);
            RoomBand(k, n, half, hazard, 2.2f, 2.45f, 0.035f);
            var closed = ClosedSides(n);
            int b = closed.Count > 0 ? closed[closed.Count - 1] : BackSide(n);    // parede de impacto
            int o = closed.Count > 1 ? closed[0] : (b + 3) % 4;                   // parede da cabine
            var ink = new Color(0.85f, 0.78f, 0.6f);
            var lampOrange = new Color(1f, 0.6f, 0.3f);
            // de que lado de u fica a cabine (u de b): a parede o
            float oSide = Vector3.Dot(DirVec(o), AlongU(b)) > 0f ? 1f : -1f;

            // --- parede de impacto
            WallSkin(k, n, b, half, sootMat, 0f, height, 0.03f);
            for (int i = 0; i < 7; i++)
            {
                k.Quad(sootMat, S(b, Rnd(rng, -10f, 10f), Rnd(rng, 1.5f, 5.5f), H(b) - 0.04f - i * 0.002f), Inward(b), Rnd(rng, 2.5f, 5f), Rnd(rng, 2f, 4f));
            }
            for (int i = 0; i < 90; i++)
            {
                var p = S(b, Rnd(rng, -9f, 9f), Rnd(rng, 0.8f, 5f), H(b) - 0.05f);
                k.Box(black, p - V(0.035f, 0.035f, 0.035f), p + V(0.035f, 0.035f, 0.035f));
            }
            Scratches(k, b, half, 3.6f, 2.2f, rng);
            Scratches(k, b, half, 4.4f, 3.4f, rng);
            WBox(k, rubber, b, -8f, 0f, H(b) - 1.2f, 8f, 0.6f, H(b));
            k.RotBox(rubber, S(b, 0f, 0.9f, H(b) - 1.0f), Quaternion.LookRotation(Inward(b)) * Quaternion.Euler(-40f, 0f, 0f), V(16f, 0.2f, 1.6f));

            // --- pistas
            const float line = -2f;
            float end = half - 2.4f;
            var laneU = new[] { -5.4f, -1.8f, 1.8f, 5.4f };
            Claim(S(b, -7.6f, 0f, line + 0.4f), S(b, 7.6f, 0f, H(b)));
            for (int i = 0; i < 5; i++)
            {
                float u = -7.2f + i * 3.6f;
                bool damaged = i == 3;
                float e = damaged ? line + 6f : end;
                WSolid(k, concrete, b, u - 0.3f, 0f, line + 0.8f, u + 0.3f, 0.55f, e);
                WSolid(k, concrete, b, u - 0.16f, 0.55f, line + 0.8f, u + 0.16f, 1.15f, e);
                WBox(k, hazard, b, u - 0.17f, 1.0f, line + 0.79f, u + 0.17f, 1.15f, line + 1.4f);
                if (damaged)
                {
                    Rubble(k, S(b, u, 0f, e + 1.2f), rng);
                    WSolid(k, concrete, b, u - 0.3f, 0f, e + 2.6f, u + 0.3f, 0.55f, end);
                }
            }
            WBox(k, floorYellow, b, -7.6f, 0.004f, line - 0.1f, 7.6f, 0.01f, line + 0.1f);
            for (int i = 0; i < 4; i++)
            {
                k.Label($"B3-{i + 1}", S(b, laneU[i], 0.012f, line - 0.7f), Vector3.up, 1.1f, new Color(0.9f, 0.75f, 0.3f), 2600 + n.Index * 8 + i, wear: 0.3f);
                // trilho do alvo e o alvo pendurado
                var r0 = S(b, laneU[i], 6.2f, line + 1f);
                var r1 = S(b, laneU[i], 6.2f, H(b) - 1f);
                k.Beam(steel, r0, r1, 0.14f);
                float tv = new[] { 6f, 10.5f, 4.2f, 12f }[i];
                var hook = S(b, laneU[i], 6.1f, tv);
                k.Box(steel, hook - V(0.15f, 0.15f, 0.15f), hook + V(0.15f, 0.1f, 0.15f));
                k.Beam(steel, hook, hook + Vector3.down * 2.0f, 0.02f);
                var t = hook + Vector3.down * 2.8f;
                k.Quad(targetMat, t, -DirVec(b), 0.95f, 1.45f);
                k.Quad(targetMat, t, DirVec(b), 0.95f, 1.45f);
                k.Beam(steel, t + Vector3.up * 0.73f + AlongU(b) * -0.5f, t + Vector3.up * 0.73f + AlongU(b) * 0.5f, 0.03f);
            }
            for (int i = 0; i < 70; i++)
            {
                var p = S(b, Rnd(rng, -7f, 7f), 0.03f, Rnd(rng, line - 3.5f, line - 0.3f));
                k.Cylinder(brass, p, p + Quaternion.Euler(0f, rng.Next(360), 0f) * V(0f, 0f, 0.06f), 0.012f, 6, caps: true);
            }

            // --- ponte rolante e trilhos laterais
            float gv = 4.0f, gy = height - 1.2f;
            foreach (float s in new[] { -1f, 1f })
            {
                var a = S(b, s * (HU(b) - 0.3f), gy - 0.3f, -H(b) + 1f);
                var c = S(b, s * (HU(b) - 0.05f), gy - 0.1f, H(b) - 1f);
                k.Box(yellow, Vector3.Min(a, c), Vector3.Max(a, c));
            }
            var ga = S(b, -HU(b) + 0.3f, gy, gv - 0.45f);
            var gb = S(b, HU(b) - 0.3f, gy + 0.8f, gv + 0.45f);
            k.Box(yellow, Vector3.Min(ga, gb), Vector3.Max(ga, gb));
            k.Label("COMPANY   TEST RANGE B-3", S(b, 0f, gy + 0.4f, gv - 0.46f), -DirVec(b), 6f, new Color(0.12f, 0.1f, 0.05f), 2605 + n.Index * 8);
            k.Label("LOAD 500 KG", S(b, HU(b) - 4f, gy + 0.4f, gv - 0.46f), -DirVec(b), 1.6f, new Color(0.12f, 0.1f, 0.05f), 2606 + n.Index * 8);
            var trolley = S(b, -2f, gy - 0.3f, gv);
            k.Box(steel, trolley - V(0.5f, 0.3f, 0.5f), trolley + V(0.5f, 0.3f, 0.5f));
            HangingChain(k, trolley - Vector3.up * 0.3f, 3.2f);

            // --- cabine de observação elevada (encostada na parede o, do lado da linha de tiro)
            Booth(k, n, o, b, half, oSide, height, ink, 2610 + n.Index * 8, rng);

            // --- mesa de análise balística, munição, bancada
            int ana = (o + 2) % 4;
            float anaU = Vector3.Dot(-DirVec(b), AlongU(ana)) > 0f ? 1f : -1f;   // do lado da linha de tiro
            var desk = S(ana, anaU * 2.5f, 0f, H(ana) - 0.8f);
            if (Desk(k, desk, (ana + 2) % 4, 3.2f, 1.0f))
            {
                var top = desk + Vector3.up * 1.02f;
                Crt(k, top - AlongU(ana) * 0.8f, (ana + 2) % 4, screenWaveAmber);
                Crt(k, top + AlongU(ana) * 0.3f, (ana + 2) % 4, screenStatusCyan);
                Microscope(k, top + AlongU(ana) * 1.2f);
                WBox(k, olive, ana, anaU * 2.5f - 1.6f, 0.1f, H(ana) - 1.32f, anaU * 2.5f + 1.6f, 0.95f, H(ana) - 1.3f);
                k.Label("BALLISTIC ANALYSIS", S(ana, anaU * 2.5f, 0.55f, H(ana) - 1.33f), Inward(ana), 2.2f, ink, 2620 + n.Index * 8);
                Chair(k, desk + Inward(ana) * 1.2f, YawTo(ana));
            }
            Ship(k, "File Cabinet", S(ana, anaU * 4.7f, 0f, H(ana) - 0.7f), (ana + 2) % 4);
            Barrel(k, S(ana, anaU * 5.8f, 0f, H(ana) - 0.8f), rng);
            for (int i = 0; i < 2; i++)
            {
                AmmoRack(k, n, ana, half, anaU * (8.6f + i * 2.8f), 2621 + n.Index * 8 + i, rng);
            }
            WorkBench(k, S(b, 3.5f, 0f, line - 3.6f), (b + 2) % 4, rng);
            ResearchCrate(k, S(b, -3.0f, 0f, line - 4.0f), (b + 2) % 4, rng);
            ResearchCrate(k, S(b, -5.0f, 0f, line - 4.2f), (b + 2) % 4, rng);
            StyledDoor(k, n, o, half, -oSide * 4f, DoorStyle.Industrial, "B-3", 2624 + n.Index * 8);
            WallText(k, o, half, -oSide * 4f, 6.0f, "WEAPONS PROVING RANGE B-3", 7.5f, ink, 2625 + n.Index * 8, hazard);
            for (int i = 0; i < 6; i++)
            {
                OilStain(k, S(b, Rnd(rng, -7f, 7f), 0f, Rnd(rng, line, H(b) - 3f)), Rnd(rng, 0.4f, 1.1f), rng);
            }

            // luz: tubos frios em cima das pistas e lâmpadas laranja nas paredes
            for (int i = 0; i < 3; i++)
            {
                Fixture(k, S(b, 0f, height - 1.6f, line + 2f + i * 5f), height, Mathf.Abs(DirVec(b).x) > 0.5f);
            }
            for (int d = 0; d < 4; d++)
            {
                foreach (float u in new[] { -9f, 9f })
                {
                    var p = S(d, u, 3.4f, H(d) - 0.02f);
                    RedLamp(k, p, Inward(d));
                    k.Point(p + Inward(d) * 0.6f, lampOrange, 60f, 7f, false);
                }
            }
            Fill(k, V(0f, height - 2f, 0f), 30f);
            ScanNode.Create(k.Root, S(b, 0f, 1.5f, line - 1f), "Firing range B-3", "Live fire. Stay behind the yellow line", ScanNode.Info, 1, 25);
            ScanNode.Create(k.Root, S(b, 4f, 2.6f, H(b) - 1f), "Impact wall", "Something here did not go down", ScanNode.Danger, 1, 20);
        }

        /// <summary>Cabine de observação elevada no canto (paredes o e a linha de tiro): base sólida com "RANGE B-3", cabine envidraçada, varanda, escada.</summary>
        private void Booth(FacilityKit k, DepthsNode n, int o, int b, float half, float oSide, float height, Color ink, int seed, Random rng)
        {
            half = Wd(b, half);
            // u de o: a cabine fica do lado oposto à parede de impacto
            float far = Vector3.Dot(AlongU(o), -DirVec(b)) > 0f ? 1f : -1f;
            float u0 = far * (half - 0.0f), u1 = far * (half - 7.4f), uP = far * (half - 10.4f);
            const float wy = 2.8f, dep = 6.0f, top = 6.5f;
            float uMin = Mathf.Min(u0, uP), uMax = Mathf.Max(u0, uP);
            if (!Claim(S(o, uMin, 0f, H(o) - dep - 0.3f), S(o, uMax, 0f, H(o))))
            {
                return;
            }
            float cMin = Mathf.Min(u0, u1), cMax = Mathf.Max(u0, u1);
            // base sólida embaixo da cabine e a varanda com pilares
            WSolid(k, olive, o, cMin, 0f, H(o) - dep, cMax, wy - 0.1f, H(o));
            var wa = S(o, uMin, wy, H(o) - dep);
            var wb = S(o, uMax, wy, H(o));
            Walkway(k, Mathf.Min(wa.x, wb.x), Mathf.Max(wa.x, wb.x), Mathf.Min(wa.z, wb.z), Mathf.Max(wa.z, wb.z), wy);
            float pMin = Mathf.Min(u1, uP), pMax = Mathf.Max(u1, uP);
            foreach (float pu in new[] { pMin + 0.2f, pMax - 0.2f })
            {
                foreach (float pv in new[] { half - dep + 0.2f, half - 0.3f })
                {
                    WSolid(k, steel, o, pu - 0.1f, 0f, pv - 0.1f, pu + 0.1f, wy - 0.1f, pv + 0.1f);
                }
            }
            k.Label("RANGE", S(o, (cMin + cMax) / 2f, 1.9f, H(o) - dep - 0.01f), Inward(o), 2.0f, ink, seed);
            k.Label("B-3", S(o, (cMin + cMax) / 2f, 1.0f, H(o) - dep - 0.01f), Inward(o), 1.6f, ink, seed + 1);
            CompanyLogo(k, S(o, (cMin + cMax) / 2f - far * 2.4f, 1.5f, H(o) - dep - 0.01f), Inward(o), 0.8f, ink, seed + 2, "COMPANY");
            // cabine: frente com janela, lado com porta, teto
            float f0 = half - dep;
            WSolid(k, olive, o, cMin, wy, f0, cMax, wy + 1.1f, f0 + 0.2f);
            WSolid(k, olive, o, cMin, wy + 2.7f, f0, cMax, top, f0 + 0.2f);
            GlassPanel(k, S(o, cMin + 0.1f, 0f, f0 + 0.1f), S(o, cMax - 0.1f, 0f, f0 + 0.1f), wy + 1.1f, wy + 2.7f, steel);
            float doorU = u1;
            WSolid(k, olive, o, doorU - 0.1f, wy, f0, doorU + 0.1f, top, f0 + 0.9f);
            WSolid(k, olive, o, doorU - 0.1f, wy, f0 + 2.7f, doorU + 0.1f, top, H(o));
            WSolid(k, olive, o, doorU - 0.1f, wy + 3.4f, f0 + 0.9f, doorU + 0.1f, top, f0 + 2.7f);
            WSolid(k, olive, o, cMin, top, f0, cMax, top + 0.25f, H(o));
            BoxAB(k, tube, S(o, (cMin + cMax) / 2f - 0.6f, top - 0.04f, f0 + 2.8f), S(o, (cMin + cMax) / 2f + 0.6f, top, f0 + 3.2f), Faces.NY);
            k.Point(S(o, (cMin + cMax) / 2f, top - 0.6f, f0 + 3f), new Color(1f, 0.85f, 0.65f), 90f, 7f, false);
            // dentro: mesas com monitores viradas para a janela
            foreach (float s in new[] { 0.3f, 0.7f })
            {
                var c = S(o, Mathf.Lerp(cMin, cMax, s), wy, f0 + 0.85f);
                Unclaimed(() =>
                {
                    if (Desk(k, c, o, 2.2f, 0.8f))
                    {
                        var t = c + Vector3.up * 1.02f;
                        Crt(k, t, o, s < 0.5f ? cctvA : screenWaveAmber);
                        Chair(k, c + DirVec(o) * 1.0f, YawTo((o + 2) % 4));
                    }
                });
            }
            // varanda: corrimão na borda livre e escada descendo para a linha de tiro
            Railing(k, S(o, uP, wy, H(o) - 0.2f), S(o, uP, wy, H(o) - dep));
            float stairU = (u1 + uP) / 2f;
            Stairs(k, S(o, stairU, 0f, H(o) - dep - StairRun(wy)), o, wy, 2.0f);
            Railing(k, S(o, pMin, wy, H(o) - dep), S(o, stairU - 1.05f, wy, H(o) - dep));
            Railing(k, S(o, stairU + 1.05f, wy, H(o) - dep), S(o, pMax, wy, H(o) - dep));
        }

        /// <summary>Prateleira de munição na parede d: estrutura laranja-ferrugem, caixas oliva "AMMO" / "5.56x45" e estojos.</summary>
        private bool AmmoRack(FacilityKit k, DepthsNode n, int d, float half, float u, int seed, Random rng)
        {
            half = Wd(d, half);
            const float hw = 1.25f, dep = 0.8f, h = 2.7f;
            if (!OffDoor(n, d, u, hw) || !Claim(S(d, u - hw - 0.1f, 0f, H(d) - dep - 1.0f), S(d, u + hw + 0.1f, 0f, H(d))))
            {
                return false;
            }
            var inward = Inward(d);
            foreach (float s in new[] { -1f, 1f })
            {
                foreach (float v in new[] { half - 0.05f, half - dep + 0.05f })
                {
                    WBox(k, rusty, d, u + s * hw - 0.05f, 0f, v - 0.05f, u + s * hw + 0.05f, h, v + 0.05f);
                }
            }
            for (int i = 0; i < 4; i++)
            {
                float y = 0.1f + i * 0.85f;
                WBox(k, rusty, d, u - hw, y, H(d) - dep, u + hw, y + 0.06f, H(d) - 0.02f);
                if (i == 3)
                {
                    break;
                }
                for (float bu = u - hw + 0.15f; bu < u + hw - 0.55f; bu += 0.75f)
                {
                    if (rng.NextDouble() < 0.15)
                    {
                        continue;
                    }
                    WBox(k, olive, d, bu, y + 0.06f, H(d) - dep + 0.12f, bu + 0.65f, y + 0.5f, H(d) - 0.12f);
                    WBox(k, black, d, bu + 0.05f, y + 0.38f, H(d) - dep + 0.11f, bu + 0.6f, y + 0.41f, H(d) - dep + 0.12f);
                    k.Label(rng.NextDouble() < 0.5 ? "AMMO" : "5.56x45", S(d, bu + 0.325f, y + 0.25f, H(d) - dep + 0.115f), inward, 0.45f, new Color(0.85f, 0.8f, 0.6f), seed + (int)(bu * 10f) + i * 31, wear: 0.25f);
                }
            }
            k.Collider(Vector3.Min(S(d, u - hw, 0f, H(d) - dep), S(d, u + hw, h, H(d))), Vector3.Max(S(d, u - hw, 0f, H(d) - dep), S(d, u + hw, h, H(d))));
            return true;
        }

        // ------------------------------------------------------------------ 8. depósito de resíduos anômalos

        /// <summary>
        /// Depósito de resíduos anômalos W-03 da referência 8: o cofre de descarte, a esteira parada saindo dele, o
        /// terminal de arquivo com a placa amarela, gaiolas de quarentena (uma, a roxa, arrombada; o rastro dela vai
        /// até a saída), tambores lacrados que vazam, estantes, armários, pilares, a placa de direções pendurada.
        /// </summary>
        private void BuildWasteRepository(FacilityKit k, DepthsNode n, float half, float height, Random rng)
        {
            Shell(k, n, half, height, darkConcrete, sealedDoors: false);
            FloorSkin(k, half, darkConcrete);
            RoomBand(k, n, half, rusty, 0f, 1.4f, 0.03f);
            RoomBand(k, n, half, hazard, 1.4f, 1.6f, 0.035f);
            var green = new Color(0.45f, 1f, 0.35f);
            var purple = new Color(0.8f, 0.35f, 1f);
            var ink = new Color(0.8f, 0.78f, 0.72f);
            int entry = Enumerable.Range(0, 4).FirstOrDefault(d => n.Open[d]);
            int vault = (entry + 2) % 4;
            int left = (entry + 1) % 4, right = (entry + 3) % 4;

            // cofre, esteira e o que estava saindo dele
            VaultDoor(k, vault, half, 0f, 2640 + n.Index * 8, "DISPOSAL VAULT");
            Scratches(k, vault, half, 2.8f, 2.0f, rng);
            Conveyor(k, S(vault, 0f, 0f, H(vault) - 4.2f), S(vault, 0f, 0f, H(vault) - 10.5f), 2641 + n.Index * 8);
            k.Label("DISPOSAL CONVEYOR (INACTIVE)", S(vault, 1.6f, 0.012f, H(vault) - 7f), Vector3.up, 2.6f, new Color(0.75f, 0.72f, 0.6f), 2642 + n.Index * 8, wear: 0.35f);
            AnomalousDrum(k, S(vault, 2.2f, 0f, H(vault) - 8.4f), 2643 + n.Index * 8, rng, leaking: true, green);
            AnomalousDrum(k, S(vault, 2.4f, 0f, H(vault) - 9.6f), 2644 + n.Index * 8, rng, leaking: false, green);
            AnomalousDrum(k, S(vault, -2.2f, 0f, H(vault) - 9.0f), 2645 + n.Index * 8, rng, leaking: false, green);
            ChemDrums(k, S(vault, -4.6f, 0f, H(vault) - 4.0f), rng);
            foreach (float u in new[] { -8.5f, 8.5f })
            {
                StorageRack(k, n, vault, half, u, rng);
            }

            // terminal de arquivo
            var desk = S(left, 2.5f, 0f, H(left) - 0.8f);
            if (Desk(k, desk, (left + 2) % 4, 2.6f))
            {
                var top = desk + Vector3.up * 1.02f;
                Crt(k, top, (left + 2) % 4, screenGreen);
                BinderRow(k, top + AlongU(left) * 0.9f, (left + 2) % 4, 4, rng);
                Chair(k, desk + Inward(left) * 1.1f, YawTo(left) + 25f);
            }
            Ship(k, "File Cabinet", S(left, 5.0f, 0f, H(left) - 0.7f), (left + 2) % 4);
            Ship(k, "File Cabinet", S(left, 6.0f, 0f, H(left) - 0.7f), (left + 2) % 4);
            WBox(k, yellow, left, 0.6f, 2.4f, H(left) - 0.04f, 4.4f, 4.0f, H(left) - 0.01f);
            k.Label("ANOMALOUS", S(left, 2.5f, 3.6f, H(left) - 0.045f), Inward(left), 2.4f, new Color(0.1f, 0.08f, 0.04f), 2646 + n.Index * 8);
            k.Label("WASTE REPOSITORY", S(left, 2.5f, 3.1f, H(left) - 0.045f), Inward(left), 3.2f, new Color(0.1f, 0.08f, 0.04f), 2647 + n.Index * 8);
            WBox(k, hazard, left, 0.6f, 2.4f, H(left) - 0.045f, 4.4f, 2.62f, H(left) - 0.04f);
            Lockers(k, n, left, half, -9.5f, 5, rusty);

            // gaiolas de quarentena na outra parede (a B-04 arrombada)
            var cages = new[] { ("QUARANTINE A-17", greenGlow, green, false), ("QUARANTINE B-04", purpleGlow, purple, true), ("QUARANTINE A-22", greenGlow, green, false) };
            for (int i = 0; i < cages.Length; i++)
            {
                QuarantineCage(k, S(right, -6f + i * 4.6f, 0f, H(right) - 2.2f), (right + 2) % 4, cages[i].Item1, cages[i].Item2, cages[i].Item3, 2650 + n.Index * 8 + i, cages[i].Item4);
            }
            var broken = S(right, -6f + 4.6f, 0f, H(right) - 2.2f);
            var exitP = S(entry, n.DoorU[entry], 0f, H(entry) - 1.5f);
            for (int i = 1; i <= 8; i++)
            {
                float f = i / 9f;
                Puddle(k, Vector3.Lerp(broken, exitP, f) + V(Rnd(rng, -0.4f, 0.4f), 0f, Rnd(rng, -0.4f, 0.4f)), Mathf.Lerp(0.8f, 0.3f, f), purpleGlow, rng);
            }

            // pilares, placa de direções, letreiros
            wastePiers.Clear();
            foreach (var (x, z) in new[] { (-5.5f, -5.5f), (5.5f, -5.5f), (-5.5f, 5.5f), (5.5f, 5.5f) })
            {
                if (Pier(k, V(x, 0f, z), 0.8f, height, rusty))
                {
                    wastePiers.Add(V(x, 0f, z));
                    k.Box(hazard, V(x - 0.42f, 0f, z - 0.42f), V(x + 0.42f, 1.4f, z + 0.42f));
                }
            }
            DirectionSign(k, S(entry, n.DoorU[entry], height - 1.8f, H(entry) - 5f), DirVec(entry), 4.6f, height, 2655 + n.Index * 8, "STORAGE B-D", "CONTAINMENT E-H", "DISPOSAL OPS", "MAINTENANCE");
            WallText(k, left, half, -3f, 6.2f, "W-03", 3.0f, ink, 2656 + n.Index * 8);
            k.Label("MAINTENANCE & DISPOSAL WING", S(left, -3f, 5.3f, H(left) - 0.04f), Inward(left), 4.2f, ink, 2657 + n.Index * 8);
            CompanyLogo(k, S(left, -3f, 8.2f, H(left) - 0.04f), Inward(left), 1.3f, ink, 2658 + n.Index * 8);

            WasteExtras(k, n, height, entry, vault, left, right, broken, exitP, rng);
            foreach (var (x, z) in new[] { (-4f, 0f), (4f, 0f), (0f, -7f), (0f, 6f) })
            {
                PendantLamp(k, V(x, height, z), 1.6f, new Color(1f, 0.85f, 0.6f), 220f, 12f);
            }
            k.Point(S(right, 0f, 2.0f, H(right) - 4f), green, 90f, 10f, false);
            Fill(k, V(0f, height - 3f, 0f), 24f);
            var hum = DrillFx.Source(k.Root, k.Root.TransformPoint(V(0f, 2f, 0f)), 20f, true);
            DrillFx.Loop(hum, DrillFx.FirstClip("GhostDeviceHum", "FactoryAmbience1"), 0.3f, 0.8f);
            ScanNode.Create(k.Root, broken + Vector3.up * 1.6f, "Quarantine B-04", "Container breached. Contents missing", ScanNode.Danger, 1, 20);
            ScanNode.Create(k.Root, S(vault, 0f, 2.2f, H(vault) - 1f), "Disposal vault", "Sealed. Do not open", ScanNode.Info, 1, 25);
        }

        /// <summary>Esteira transportadora parada de a até b (eixo): estrutura, rolos, trilhos amarelos, pernas.</summary>
        private void Conveyor(FacilityKit k, Vector3 a, Vector3 b, int seed)
        {
            var dir = (b - a).normalized;
            var side = Vector3.Cross(Vector3.up, dir);
            const float w = 0.75f, h = 0.85f;
            if (!Claim(Vector3.Min(a, b) - V(1.0f, 0f, 1.0f), Vector3.Max(a, b) + V(1.0f, 0f, 1.0f)))
            {
                return;
            }
            float len = (b - a).magnitude;
            var rot = Quaternion.LookRotation(dir);
            var mid = (a + b) / 2f;
            foreach (float s in new[] { -1f, 1f })
            {
                k.RotBox(steel, mid + side * (s * w) + Vector3.up * h, rot, V(0.08f, 0.2f, len));
                k.RotBox(yellow, mid + side * (s * (w + 0.12f)) + Vector3.up * (h + 0.55f), rot, V(0.06f, 0.06f, len));
                for (float t = 0.3f; t < len; t += 1.5f)
                {
                    var p = a + dir * t + side * (s * w);
                    k.Box(steel, p - V(0.05f, 0f, 0.05f), p + V(0.05f, h, 0.05f));
                    var q = a + dir * t + side * (s * (w + 0.12f));
                    k.Box(yellow, q - V(0.03f, -h, 0.03f), q + V(0.03f, h + 0.55f, 0.03f));
                }
            }
            for (float t = 0.2f; t < len; t += 0.32f)
            {
                var p = a + dir * t + Vector3.up * (h + 0.05f);
                k.Cylinder(rusty, p - side * w, p + side * w, 0.07f, 8);
            }
            RotCollider(k, mid + Vector3.up * ((h + 0.6f) / 2f), rot, V(2f * w + 0.3f, h + 0.6f, len));
        }

        /// <summary>Tambor de resíduo anômalo (lacrado, placa de risco biológico); vazando = poça verde que brilha.</summary>
        private void AnomalousDrum(FacilityKit k, Vector3 c, int seed, Random rng, bool leaking, Color glow)
        {
            if (!Claim(c - V(0.6f, 0f, 0.6f), c + V(0.6f, 0f, 0.6f)))
            {
                return;
            }
            const float r = 0.42f, h = 1.25f;
            k.Cylinder(rusty, c, c + Vector3.up * h, r, 16, caps: true);
            foreach (float y in new[] { 0.25f, h - 0.25f })
            {
                k.Cylinder(steel, c + Vector3.up * (y - 0.03f), c + Vector3.up * (y + 0.03f), r + 0.02f, 16);
            }
            var front = Quaternion.Euler(0f, rng.Next(360), 0f) * Vector3.forward;
            k.Cylinder(yellow, c + Vector3.up * 0.4f, c + Vector3.up * 0.95f, r + 0.005f, 16);
            Sign(k, c + front * (r + 0.012f) + Vector3.up * 0.75f, front, signBio, 0.28f);
            k.Label("ANOMALOUS WASTE", c + front * (r + 0.012f) + Vector3.up * 0.5f, front, 0.5f, new Color(0.1f, 0.08f, 0.04f), seed);
            k.Collider(c - V(r, 0f, r), c + V(r, h, r));
            if (leaking)
            {
                Puddle(k, c + front * 0.9f, 0.9f, spill, rng);
                k.Point(c + front * 0.9f + Vector3.up * 0.3f, glow, 25f, 2.5f, false);
            }
        }

        /// <summary>Estante de armazenagem (porta-palete baixo) na parede d com caixas, um tambor e uma caixa etiquetada.</summary>
        private bool StorageRack(FacilityKit k, DepthsNode n, int d, float half, float u, Random rng)
        {
            half = Wd(d, half);
            const float hw = 1.8f, dep = 1.1f, h = 3.6f;
            if (!OffDoor(n, d, u, hw) || !Claim(S(d, u - hw - 0.1f, 0f, H(d) - dep - 1.0f), S(d, u + hw + 0.1f, 0f, H(d))))
            {
                return false;
            }
            foreach (float s in new[] { -1f, 1f })
            {
                foreach (float v in new[] { half - 0.05f, half - dep + 0.05f })
                {
                    WBox(k, yellow, d, u + s * hw - 0.06f, 0f, v - 0.06f, u + s * hw + 0.06f, h, v + 0.06f);
                }
            }
            for (int i = 0; i < 3; i++)
            {
                float y = 0.15f + i * 1.2f;
                WBox(k, rusty, d, u - hw, y, H(d) - dep, u + hw, y + 0.08f, H(d) - 0.02f);
                for (float bu = u - hw + 0.2f; bu < u + hw - 0.6f; bu += 0.9f)
                {
                    if (rng.NextDouble() < 0.25)
                    {
                        continue;
                    }
                    float bh = Rnd(rng, 0.4f, 0.8f);
                    WBox(k, rng.NextDouble() < 0.5 ? crate : corrugated, d, bu, y + 0.08f, H(d) - dep + 0.15f, bu + 0.75f, y + 0.08f + bh, H(d) - 0.15f);
                }
            }
            k.Collider(Vector3.Min(S(d, u - hw, 0f, H(d) - dep), S(d, u + hw, h, H(d))), Vector3.Max(S(d, u - hw, 0f, H(d) - dep), S(d, u + hw, h, H(d))));
            return true;
        }

        // ------------------------------------------------------------------ 9. suíte de simulação

        /// <summary>
        /// Suíte de simulação S-04 da referência 9: uma sala de estar inteira (papel de parede, assoalho, tapete, sofá,
        /// poltrona, mesinha, abajures, estante, quadro, janela falsa com cortina, planta, TV de tubo) montada dentro
        /// da instalação, atrás de um vidro espelhado; do lado de cá a mesa de controle comprida com cadeiras, racks,
        /// a porta de serviço, os letreiros. Alguém continua deitado no sofá, e a TV só mostra chiado.
        /// </summary>
        private void BuildSimSuite(FacilityKit k, DepthsNode n, float half, float height, Random rng)
        {
            Shell(k, n, half, height, darkConcrete, sealedDoors: false);
            FloorSkin(k, half, darkConcrete);
            RoomBand(k, n, half, steel, 0f, 0.15f, 0.03f);
            var closed = ClosedSides(n);
            int set = closed.Count > 0 ? closed[0] : BackSide(n);
            foreach (int cand in closed)
            {
                if (Fits(S(cand, -8.6f, 0f, 1.1f), S(cand, 8.6f, 0f, H(cand))))
                {
                    set = cand;
                    break;
                }
            }
            simSetSide = set;
            int ctl = (set + 2) % 4;
            var warm = new Color(1f, 0.8f, 0.55f);
            var ink = new Color(0.75f, 0.78f, 0.76f);
            const float sv0 = 1.6f, sh = 4.4f, su = 8.2f;
            float sMid = (sv0 + half) / 2f;

            bool setBuilt = false;
            if (Claim(S(set, -su - 0.4f, 0f, sv0 - 0.5f), S(set, su + 0.4f, 0f, H(set))))
            {
                LivingSet(k, n, set, half, sv0, sh, su, warm, 2670 + n.Index * 8, rng);
                setBuilt = true;
                // corredor livre até a porta de casa (lado -u do cenário): nenhum prop extra pode parar ali
                float dv = H(set) - 1.6f;
                Claim(S(set, -HU(set), 0f, dv - 1.4f), S(set, -su - 0.2f, 0f, dv + 1.4f));
                Claim(S(set, -HU(set), 0f, sv0 - 2.0f), S(set, -su - 0.2f, 0f, dv - 1.4f));
            }

            // mesa de controle comprida de frente para o vidro
            // (a reserva do console começa 0,75 m à frente do centro: em sv0 - 1.3 ela invadia 5 cm a do cenário e o
            // console inteiro não era feito, deixando a placa e a prancheta soltas no ar)
            if (Console(k, S(set, 0f, 0f, sv0 - 1.45f), ctl, 6.4f, rng))
            {
                for (int i = -1; i <= 1; i++)
                {
                    Chair(k, S(set, i * 2.0f, 0f, sv0 - 3.15f), YawTo(set) + Rnd(rng, -15f, 15f));
                }
                k.Label("SCENARIO CONTROL", S(set, 0f, 2.35f, sv0 - 2.1f), -DirVec(set), 1.6f, new Color(0.6f, 0.9f, 0.95f), 2680 + n.Index * 8, wear: 0f);
                simConsole = true;
            }
            else
            {
                simConsole = false;
                Plugin.Log.LogWarning("Company depths: Sim console did not fit");
            }
            if (setBuilt)
            {
                SimExtras(k, n, half, rng);
            }
            WallVanilla(k, "ServerRack1", "ServerRacksAndOutlets", ctl, half, 6.5f, 3.2f);
            WallVanilla(k, "ServerRack2", "ServerRacksAndOutlets", ctl, half, 8.0f, 3.2f);
            StyledDoor(k, n, ctl, half, -2.0f, DoorStyle.Maintenance, "SERVICE ACCESS S-04A", 2681 + n.Index * 8);
            WallText(k, ctl, half, -7.5f, 5.2f, "SIMULATION SUITE S-04", 5.8f, ink, 2682 + n.Index * 8);
            k.Label("BEHAVIORAL RESEARCH DIVISION", S(ctl, -7.5f, 4.4f, H(ctl) - 0.04f), Inward(ctl), 4.2f, ink, 2683 + n.Index * 8);
            CompanyLogo(k, S(ctl, -7.5f, 6.6f, H(ctl) - 0.04f), Inward(ctl), 1.1f, ink, 2684 + n.Index * 8);
            // placa do setor no lado de fora do cenário
            var plate = S(set, -su - 0.33f, 2.6f, sv0 + 1.2f);
            var pn = -AlongU(set);
            k.RotBox(black, plate, Quaternion.LookRotation(pn), V(1.4f, 1.6f, 0.04f));
            string[] lines = { "S-04 SIMULATION SUITE", "> CONTROL", "> OBSERVATION", "> SCENARIO OPS", "> SERVICE (RESTRICTED)" };
            for (int i = 0; i < lines.Length; i++)
            {
                k.Label(lines[i], plate + pn * 0.025f + Vector3.up * (0.55f - i * 0.27f), pn, i == 0 ? 1.2f : 0.9f, ink, 2685 + n.Index * 8 + i, wear: 0.02f);
            }
            // lado de cá: escuro, canos, luz fria baixa
            k.Cylinder(steel, S(ctl, -HU(ctl), height - 0.6f, H(ctl) - 0.4f), S(ctl, HU(ctl), height - 0.6f, H(ctl) - 0.4f), 0.2f, 12);
            k.Cylinder(steel, S(ctl, -HU(ctl), height - 1.0f, H(ctl) - 0.3f), S(ctl, HU(ctl), height - 1.0f, H(ctl) - 0.3f), 0.1f, 8);
            for (int i = -1; i <= 1; i++)
            {
                Fixture(k, S(set, i * 6f, height - 1.2f, -5.5f), height, Mathf.Abs(AlongU(set).x) > 0.5f);
            }
            var hum = DrillFx.Source(k.Root, k.Root.TransformPoint(S(set, 0f, 2f, sMid)), 14f, true);
            DrillFx.Loop(hum, DrillFx.FirstClip("FactoryAmbience1", "GhostDeviceHum"), 0.2f, 1.1f);
            ScanNode.Create(k.Root, S(set, 0f, 1.6f, sMid), "Simulation set", "Subject must not know it is a test", ScanNode.Info, 1, 20);
        }

        /// <summary>A sala de estar falsa (do vidro em v = v0 até a parede, u de -su a su, altura h), com a porta de casa num dos lados.</summary>
        private void LivingSet(FacilityKit k, DepthsNode n, int d, float half, float v0, float h, float su, Color warm, int seed, Random rng)
        {
            half = Wd(d, half);
            var inward = Inward(d);   // do fundo para o vidro
            var along = AlongU(d);
            // piso, paredes, teto
            WSolid(k, woodFloorMat, d, -su, 0f, v0, su, 0.1f, H(d));
            WBox(k, rugMat, d, -2.4f, 0.1f, v0 + 2.2f, 2.4f, 0.11f, H(d) - 1.4f);
            WBox(k, wallpaperMat, d, -su, 0.1f, H(d) - 0.02f, su, h, H(d) - 0.01f);
            // laterais: a do lado +u inteira; a do lado -u com o vão da porta de casa (1,8 x 3,4 m)
            float doorV = half - 1.6f;
            WSolid(k, darkConcrete, d, su - 0.15f, 0f, v0, su + 0.15f, h + 0.2f, H(d));
            WBox(k, wallpaperMat, d, su - 0.16f, 0.1f, v0 + 0.2f, su - 0.15f, h, H(d));
            WSolid(k, darkConcrete, d, -su - 0.15f, 0f, v0, -su + 0.15f, h + 0.2f, doorV - 0.9f);
            WSolid(k, darkConcrete, d, -su - 0.15f, 0f, doorV + 0.9f, -su + 0.15f, h + 0.2f, H(d));
            WSolid(k, darkConcrete, d, -su - 0.15f, 3.4f, doorV - 0.9f, -su + 0.15f, h + 0.2f, doorV + 0.9f);
            WBox(k, wallpaperMat, d, -su + 0.15f, 0.1f, v0 + 0.2f, -su + 0.16f, h, doorV - 0.9f);
            WBox(k, wallpaperMat, d, -su + 0.15f, 0.1f, doorV + 0.9f, -su + 0.16f, h, H(d));
            WBox(k, wallpaperMat, d, -su + 0.15f, 3.4f, doorV - 0.9f, -su + 0.16f, h, doorV + 0.9f);
            WBox(k, furnWood, d, -su - 0.17f, 3.4f, doorV - 0.98f, -su + 0.17f, 3.5f, doorV + 0.98f);
            WSolid(k, darkConcrete, d, -su - 0.15f, h, v0, su + 0.15f, h + 0.25f, H(d));
            WBox(k, cream, d, -su + 0.15f, h - 0.02f, v0 + 0.2f, su - 0.15f, h, H(d) - 0.02f);
            WBox(k, furnWood, d, -su + 0.15f, h - 0.14f, H(d) - 0.12f, su - 0.15f, h - 0.02f, H(d) - 0.02f);
            WBox(k, furnWood, d, -su + 0.15f, 0.1f, H(d) - 0.05f, su - 0.15f, 0.25f, H(d) - 0.02f);
            // vidro espelhado: moldura, montantes, vidro
            WSolid(k, darkConcrete, d, -su - 0.15f, 0f, v0 - 0.15f, su + 0.15f, 0.9f, v0 + 0.2f);
            WSolid(k, darkConcrete, d, -su - 0.15f, 3.4f, v0 - 0.15f, su + 0.15f, h + 0.2f, v0 + 0.2f);
            WSolid(k, darkConcrete, d, -su - 0.15f, 0.9f, v0 - 0.15f, -su + 1.2f, 3.4f, v0 + 0.2f);
            WSolid(k, darkConcrete, d, su - 1.2f, 0.9f, v0 - 0.15f, su + 0.15f, 3.4f, v0 + 0.2f);
            WBox(k, steel, d, -su + 1.1f, 0.85f, v0 - 0.2f, su - 1.1f, 0.95f, v0 - 0.12f);
            WBox(k, steel, d, -su + 1.1f, 3.35f, v0 - 0.2f, su - 1.1f, 3.45f, v0 - 0.12f);
            var gc = S(d, 0f, 2.15f, v0);
            k.Quad(glassStreak, gc - inward * 0.02f, -inward, 2f * su - 2.4f, 2.5f);
            k.Quad(glassStreak, gc + inward * 0.02f, inward, 2f * su - 2.4f, 2.5f);
            var ga = S(d, -su + 1.2f, 0.9f, v0 - 0.04f);
            var gb = S(d, su - 1.2f, 3.4f, v0 + 0.04f);
            k.Collider(Vector3.Min(ga, gb), Vector3.Max(ga, gb));
            // a folha da porta, aberta para dentro (presa no batente do lado do vidro)
            var hinge = S(d, -su, 0.1f, doorV - 0.9f);
            var leafDir = (DirVec(d) * Mathf.Cos(70f * Mathf.Deg2Rad) + along * Mathf.Sin(70f * Mathf.Deg2Rad)).normalized;
            k.RotBox(furnWood, hinge + leafDir * 0.85f + Vector3.up * 1.65f, Quaternion.LookRotation(leafDir), V(0.06f, 3.25f, 1.7f));
            k.Cylinder(brass, hinge + leafDir * 1.5f + Vector3.up * 1.6f - Vector3.Cross(Vector3.up, leafDir) * 0.05f, hinge + leafDir * 1.5f + Vector3.up * 1.6f - Vector3.Cross(Vector3.up, leafDir) * 0.1f, 0.04f, 8, caps: true);
            // móveis
            Sofa(k, S(d, 0f, 0.1f, H(d) - 0.95f), inward, 2.6f);
            LyingBody(k, S(d, 0f, 0.62f, H(d) - 0.95f), along, 2.45f);
            WBox(k, furnWood, d, -0.75f, 0.5f, H(d) - 2.95f, 0.75f, 0.56f, H(d) - 2.25f);
            foreach (var (lu, lv) in new[] { (-0.7f, half - 2.9f), (0.7f, half - 2.9f), (-0.7f, half - 2.3f), (0.7f, half - 2.3f) })
            {
                WBox(k, furnWood, d, lu - 0.03f, 0.1f, lv - 0.03f, lu + 0.03f, 0.5f, lv + 0.03f);
            }
            k.Collider(Vector3.Min(S(d, -0.75f, 0.1f, H(d) - 2.95f), S(d, 0.75f, 0.56f, H(d) - 2.25f)), Vector3.Max(S(d, -0.75f, 0.1f, H(d) - 2.95f), S(d, 0.75f, 0.56f, H(d) - 2.25f)));
            WBox(k, fabricRed, d, -0.4f, 0.56f, H(d) - 2.7f, -0.1f, 0.62f, H(d) - 2.5f);
            WBox(k, olive, d, -0.05f, 0.56f, H(d) - 2.75f, 0.3f, 0.64f, H(d) - 2.45f);
            Mug(k, S(d, 0.45f, 0.56f, H(d) - 2.55f));
            Armchair(k, S(d, 3.8f, 0.1f, H(d) - 2.2f), Quaternion.Euler(0f, YawTo((d + 2) % 4) - 35f, 0f) * Vector3.forward);
            foreach (float s in new[] { -1f, 1f })
            {
                var t = S(d, s * 1.95f, 0.1f, H(d) - 0.6f);
                SideTable(k, t, warm, true);
            }
            FloorLamp(k, S(d, -3.2f, 0.1f, H(d) - 0.6f), warm);
            Bookcase(k, d, half, su, v0, rng);
            // quadro, janela falsa com cortina, relógio
            var paint = S(d, 0f, 2.6f, H(d) - 0.03f);
            BoxAB(k, furnWood, paint - along * 0.88f - Vector3.up * 0.58f, paint + along * 0.88f + Vector3.up * 0.58f + inward * 0.03f);
            k.Quad(paintingMat, paint + inward * 0.035f, inward, 1.6f, 1.0f);
            var win = S(d, -5.0f, 2.2f, H(d) - 0.03f);
            k.Quad(fakeWindowMat, win + inward * 0.01f, inward, 1.3f, 1.7f);
            BoxAB(k, furnWood, win - along * 0.75f - Vector3.up * 0.95f, win + along * 0.75f - Vector3.up * 0.85f + inward * 0.18f);
            foreach (float s in new[] { -1f, 1f })
            {
                var cpos = win + along * (s * 0.95f) + inward * 0.08f;
                k.RotBox(fabricRed, cpos, Quaternion.LookRotation(inward), V(0.5f, 2.6f, 0.06f));
            }
            k.Beam(brass, win - along * 1.3f + Vector3.up * 1.35f + inward * 0.12f, win + along * 1.3f + Vector3.up * 1.35f + inward * 0.12f, 0.03f);
            Gauge(k, S(d, 5.0f, 3.3f, H(d) - 0.03f), inward, 0.45f, dialClock);
            // TV de tubo virada para o sofá e a mesa com luminária verde
            var tv = S(d, -3.0f, 0.1f, v0 + 1.1f);
            BoxAB(k, furnWood, tv - along * 0.6f - inward * 0.3f, tv + along * 0.6f + inward * 0.3f + Vector3.up * 0.55f);
            var tvc = tv + Vector3.up * 0.95f;
            k.RotBox(black, tvc, Quaternion.LookRotation(-inward), V(0.85f, 0.7f, 0.6f));
            k.Quad(tvStatic, tvc - inward * 0.305f, -inward, 0.65f, 0.5f);
            k.Point(tvc - inward * 0.8f, new Color(0.7f, 0.8f, 0.9f), 15f, 3f, false);
            k.Collider(Vector3.Min(tv - along * 0.6f - inward * 0.3f, tv + along * 0.6f + inward * 0.3f + Vector3.up * 1.3f), Vector3.Max(tv - along * 0.6f - inward * 0.3f, tv + along * 0.6f + inward * 0.3f + Vector3.up * 1.3f));
            var desk = S(d, 5.6f, 0.1f, v0 + 1.4f);
            BoxAB(k, furnWood, desk - along * 0.8f - inward * 0.4f + Vector3.up * 0.72f, desk + along * 0.8f + inward * 0.4f + Vector3.up * 0.78f);
            foreach (float s in new[] { -1f, 1f })
            {
                BoxAB(k, furnWood, desk + along * (s * 0.7f) - inward * 0.35f - along * 0.08f, desk + along * (s * 0.7f) + inward * 0.35f + along * 0.08f + Vector3.up * 0.72f);
            }
            k.Collider(Vector3.Min(desk - along * 0.8f - inward * 0.4f, desk + along * 0.8f + inward * 0.4f + Vector3.up * 0.78f), Vector3.Max(desk - along * 0.8f - inward * 0.4f, desk + along * 0.8f + inward * 0.4f + Vector3.up * 0.78f));
            DeskLamp(k, desk + Vector3.up * 0.78f + along * 0.5f, (d + 2) % 4);
            Chair(k, desk + inward * 0.9f, YawTo(d));
            // planta no vaso, câmeras escondidas, luzes de "casa"
            var pot = S(d, 6.8f, 0.1f, H(d) - 0.7f);
            k.Cylinder(brownStripe, pot, pot + Vector3.up * 0.55f, 0.28f, 12, caps: true);
            Plant(k, pot + Vector3.up * 0.55f, 1.2f, leafGreen, 9, rng);
            WallCamera(k, S(d, su - 0.6f, h - 0.4f, H(d) - 0.03f), inward);
            WallCamera(k, S(d, -su + 0.6f, h - 0.4f, H(d) - 0.03f), inward);
            foreach (float u in new[] { -3.5f, 3.5f })
            {
                PendantLamp(k, S(d, u, h, (v0 + H(d)) / 2f), 0.9f, warm, 160f, 8f, cream);
            }
            k.Point(S(d, 0f, h - 0.8f, (v0 + H(d)) / 2f), warm, 200f, 10f, false);
        }

        private void Sofa(FacilityKit k, Vector3 c, Vector3 front, float len)
        {
            var side = Vector3.Cross(Vector3.up, front);
            Vector3 P(float u, float y, float v) => c + side * u + Vector3.up * y + front * v;
            void B(Material m, float u0, float y0, float v0, float u1, float y1, float v1)
            {
                var a = P(u0, y0, v0);
                var b = P(u1, y1, v1);
                k.Box(m, Vector3.Min(a, b), Vector3.Max(a, b));
            }
            float L = len / 2f;
            B(fabricBeige, -L, 0f, -0.45f, L, 0.45f, 0.45f);
            B(fabricBeige, -L, 0.45f, -0.45f, L, 1.05f, -0.2f);
            B(fabricBeige, -L, 0.45f, -0.45f, -L + 0.25f, 0.75f, 0.45f);
            B(fabricBeige, L - 0.25f, 0.45f, -0.45f, L, 0.75f, 0.45f);
            B(fabricRed, -0.9f, 0.45f, -0.2f, -0.3f, 0.85f, -0.08f);
            B(fabricRed, 0.3f, 0.45f, -0.2f, 0.9f, 0.85f, -0.08f);
            var a0 = P(-L, 0f, -0.45f);
            var a1 = P(L, 0.6f, 0.45f);
            k.Collider(Vector3.Min(a0, a1), Vector3.Max(a0, a1));
        }

        private void Armchair(FacilityKit k, Vector3 c, Vector3 front)
        {
            var rot = Quaternion.LookRotation(front);
            k.RotBox(fabricRed, c + Vector3.up * 0.25f, rot, V(1.0f, 0.5f, 0.95f));
            k.RotBox(fabricRed, c + rot * V(0f, 0.85f, -0.4f), rot, V(1.0f, 1.2f, 0.22f));
            foreach (float s in new[] { -1f, 1f })
            {
                k.RotBox(fabricRed, c + rot * V(s * 0.45f, 0.65f, 0f), rot, V(0.16f, 0.32f, 0.9f));
            }
            RotCollider(k, c + Vector3.up * 0.4f, rot, V(1.0f, 0.8f, 0.95f));
        }

        private void SideTable(FacilityKit k, Vector3 c, Color warm, bool lamp)
        {
            k.Box(furnWood, c + V(-0.3f, 0.55f, -0.3f), c + V(0.3f, 0.6f, 0.3f));
            foreach (var (x, z) in new[] { (-0.25f, -0.25f), (0.25f, -0.25f), (-0.25f, 0.25f), (0.25f, 0.25f) })
            {
                k.Box(furnWood, c + V(x - 0.025f, 0f, z - 0.025f), c + V(x + 0.025f, 0.55f, z + 0.025f));
            }
            k.Collider(c + V(-0.3f, 0f, -0.3f), c + V(0.3f, 0.6f, 0.3f));
            if (lamp)
            {
                k.Cylinder(brass, c + Vector3.up * 0.6f, c + Vector3.up * 0.95f, 0.06f, 8, caps: true);
                k.Cylinder(warmGlow, c + Vector3.up * 0.95f, c + Vector3.up * 1.3f, 0.2f, 12, caps: true);
                k.Point(c + Vector3.up * 1.1f, warm, 35f, 4f, false);
            }
        }

        private void FloorLamp(FacilityKit k, Vector3 c, Color warm)
        {
            k.Cylinder(brass, c, c + Vector3.up * 0.04f, 0.22f, 12, caps: true);
            k.Cylinder(brass, c, c + Vector3.up * 1.6f, 0.025f, 6);
            k.Cylinder(warmGlow, c + Vector3.up * 1.6f, c + Vector3.up * 1.95f, 0.24f, 12, caps: true);
            k.Point(c + Vector3.up * 1.75f, warm, 45f, 5f, false);
            k.Collider(c + V(-0.15f, 0f, -0.15f), c + V(0.15f, 1.9f, 0.15f));
        }

        /// <summary>Estante de livros de madeira encostada na lateral +u do cenário.</summary>
        private void Bookcase(FacilityKit k, int d, float half, float su, float v0, Random rng)
        {
            half = Wd(d, half);
            var bookMats = new[] { brownStripe, orangeStripe, fabricRed, olive, cream };
            float u0 = su - 0.5f, v1 = half - 0.5f, va = half - 2.6f;
            WSolid(k, furnWood, d, u0 - 0.02f, 0.1f, va, su - 0.16f, 2.6f, va + 0.05f);
            WSolid(k, furnWood, d, u0 - 0.02f, 0.1f, v1 - 0.05f, su - 0.16f, 2.6f, v1);
            for (int i = 0; i < 5; i++)
            {
                float y = 0.15f + i * 0.55f;
                WBox(k, furnWood, d, u0, y, va, su - 0.16f, y + 0.04f, v1);
                if (i == 4)
                {
                    break;
                }
                for (float v = va + 0.08f; v < v1 - 0.12f;)
                {
                    float w = Rnd(rng, 0.04f, 0.09f), bh = Rnd(rng, 0.28f, 0.45f);
                    if (rng.NextDouble() < 0.08)
                    {
                        v += 0.2f;
                        continue;
                    }
                    WBox(k, bookMats[rng.Next(bookMats.Length)], d, u0 + 0.05f, y + 0.04f, v, su - 0.2f, y + 0.04f + bh, v + w);
                    v += w + 0.005f;
                }
            }
            k.Collider(Vector3.Min(S(d, u0, 0f, va), S(d, su - 0.16f, 2.6f, v1)), Vector3.Max(S(d, u0, 0f, va), S(d, su - 0.16f, 2.6f, v1)));
        }

        // ------------------------------------------------------------------ 10. salão de observação da entidade

        /// <summary>
        /// Salão de observação da entidade (SEC-07) da referência 10: a janela gigante de vidro blindado (com a mata
        /// verde e a sombra dos tentáculos passando devagar atrás), pilares enormes, sacadas de observação em três
        /// andares (a primeira com escada), bancos de controle e torres de sensores na frente do vidro, a porta
        /// blindada de contenção A-07, caixas lacradas e a luz fria e esverdeada. Logo depois fica o portão do chefe.
        /// </summary>
        private void BuildEntityHall(FacilityKit k, DepthsNode n, float half, float height, Random rng)
        {
            Shell(k, n, half, height, darkConcrete, sealedDoors: false);
            FloorSkin(k, half, darkConcrete);
            RoomBand(k, n, half, concrete, 0f, height, 0.012f);
            var closed = ClosedSides(n);
            int view = closed.Count > 0 ? closed[0] : BackSide(n);
            int balc = closed.Count > 1 ? closed[1] : (view + 1) % 4;
            var pale = new Color(0.7f, 1f, 0.8f);
            var cold = new Color(0.85f, 0.95f, 1f);
            var ink = new Color(0.25f, 0.25f, 0.23f);

            // --- a janela
            const float wu = 11f, wy0 = 2.0f, wy1 = 14.0f;
            float wc = (wy0 + wy1) / 2f;
            k.Quad(entityViewMat, S(view, 0f, wc, H(view) - 0.04f), Inward(view), 2f * wu, wy1 - wy0);
            var shadowHome = S(view, 0f, wc, H(view) - 0.1f);
            var shadow = k.Part("EntityShadow", shadowHome);
            shadow.Quad(tentacleMat, Vector3.zero, Inward(view), 2f * wu * 0.8f, (wy1 - wy0) * 0.85f);
            shadow.Flush("EntityShadow");
            var hover = shadow.Root.gameObject.AddComponent<Hover>();
            hover.Home = shadowHome;
            hover.BobHeight = 0.8f;
            hover.BobPeriod = 17f;
            hover.Sweep = AlongU(view) * 2.5f;
            hover.SweepPeriod = 31f;
            k.Quad(glassStreak, S(view, 0f, wc, H(view) - 0.3f), Inward(view), 2f * wu, wy1 - wy0);
            k.Quad(glassCrack, S(view, 6.5f, 4.2f, H(view) - 0.31f), Inward(view), 2.4f, 2.4f);
            WSolid(k, darkConcrete, view, -HU(view), 0f, H(view) - 0.6f, HU(view), wy0, H(view));
            WBox(k, steel, view, -wu, wy0 - 0.25f, H(view) - 0.75f, wu, wy0, H(view) - 0.3f);
            WSolid(k, darkConcrete, view, -HU(view), wy1, H(view) - 0.8f, HU(view), wy1 + 1.4f, H(view));
            WBox(k, steel, view, -wu, 7.85f, H(view) - 0.55f, wu, 8.25f, H(view) - 0.3f);
            foreach (float u in new[] { -wu - 0.5f, -3.7f, 3.7f, wu + 0.5f })
            {
                float w = Mathf.Abs(u) > wu ? 1.4f : 0.9f;
                WSolid(k, darkConcrete, view, u - w / 2f, 0f, H(view) - 1.0f, u + w / 2f, wy1 + 0.5f, H(view));
                WSolid(k, darkConcrete, view, u - w / 2f - 0.3f, 0f, H(view) - 1.6f, u + w / 2f + 0.3f, 1.4f, H(view));
                WBox(k, steel, view, u - w / 2f - 0.01f, 9f, H(view) - 1.02f, u + w / 2f + 0.01f, 9.4f, H(view) - 0.98f);
            }
            k.Collider(Vector3.Min(S(view, -wu, wy0, H(view) - 0.34f), S(view, wu, wy1, H(view))), Vector3.Max(S(view, -wu, wy0, H(view) - 0.34f), S(view, wu, wy1, H(view))));
            for (int i = 0; i < 5; i++)
            {
                k.Point(S(view, -8f + i * 4f, 2.5f, H(view) - 2.5f), pale, 140f, 12f, false);
            }
            // corrimão e faixa na frente do vidro
            Railing(k, S(view, -HU(view) + 1.6f, 0f, H(view) - 3.4f), S(view, HU(view) - 1.6f, 0f, H(view) - 3.4f));
            WBox(k, hazard, view, -HU(view) + 1.6f, 0.004f, H(view) - 3.2f, HU(view) - 1.6f, 0.009f, H(view) - 2.8f);
            Claim(S(view, -HU(view), 0f, H(view) - 3.6f), S(view, HU(view), 0f, H(view)));

            // --- bancos de controle e sensores
            for (int i = -1; i <= 1; i++)
            {
                if (Console(k, S(view, i * 5f, 0f, H(view) - 6.5f), (view + 2) % 4, 3.2f, rng))
                {
                    Chair(k, S(view, i * 5f, 0f, H(view) - 8.2f), YawTo(view) + Rnd(rng, -20f, 20f));
                }
            }
            foreach (float s in new[] { -1f, 1f })
            {
                SensorPylon(k, S(view, s * 9.5f, 0f, H(view) - 6.0f), 6.5f);
            }

            // --- sacadas em três andares (a primeira com escada; nas de cima as salas OBS)
            float bDir = Vector3.Dot(AlongU(balc), -DirVec(view)) > 0f ? 1f : -1f;   // escada do lado oposto ao vidro
            const float ww = 3.0f;
            WalkwaySide(k, balc, half, ww, 5.2f, -half + 0.5f, half - 0.5f, -half + 0.8f, half - 0.8f, bDir * (half - 4.5f), 2.2f);
            for (int i = 0; i < 3; i++)
            {
                float wy = 5.2f + i * 3.6f;
                if (i > 0)
                {
                    var a = S(balc, -HU(balc) + 0.5f, wy, H(balc) - ww);
                    var b = S(balc, HU(balc) - 0.5f, wy, H(balc));
                    Walkway(k, Mathf.Min(a.x, b.x), Mathf.Max(a.x, b.x), Mathf.Min(a.z, b.z), Mathf.Max(a.z, b.z), wy);
                    Railing(k, S(balc, -HU(balc) + 0.8f, wy, H(balc) - ww), S(balc, HU(balc) - 0.8f, wy, H(balc) - ww));
                    for (float x = -half + 2.5f; x < half - 1.5f; x += 4.5f)
                    {
                        k.Beam(steel, S(balc, x, wy - 1.3f, H(balc)), S(balc, x, wy - 0.25f, H(balc) - ww + 0.2f), 0.1f);
                    }
                }
                float bu = -bDir * 3.0f;
                WSolid(k, darkConcrete, balc, bu - 2.2f, wy, H(balc) - 1.4f, bu + 2.2f, wy + 3.0f, H(balc));
                k.Quad(obsGlass, S(balc, bu, wy + 1.9f, H(balc) - 1.41f), Inward(balc), 3.4f, 1.0f);
                k.Label($"OBS-{i + 1}", S(balc, bu, wy + 2.65f, H(balc) - 1.41f), Inward(balc), 1.0f, ink, 2700 + n.Index * 8 + i);
                k.Point(S(balc, bu, wy + 2.5f, H(balc) - 2.2f), cold, 60f, 6f, false);
            }
            StyledDoor(k, n, balc, half, bDir * -9.5f, DoorStyle.Industrial, "A-07 CONTAINMENT ACCESS", 2705 + n.Index * 8);

            // --- letreiros, caixas lacradas, racks de equipamento
            int titleSide = (view + 2) % 4;
            WallText(k, titleSide, half, n.Open[titleSide] ? n.DoorU[titleSide] - 8f : -8f, 9.5f, "SEC-07", 4.5f, ink, 2706 + n.Index * 8);
            k.Label("ENTITY OBSERVATION HALL", S(titleSide, n.Open[titleSide] ? n.DoorU[titleSide] - 8f : -8f, 8.3f, H(titleSide) - 0.04f), Inward(titleSide), 5.2f, ink, 2707 + n.Index * 8);
            CompanyLogo(k, S(titleSide, n.Open[titleSide] ? n.DoorU[titleSide] - 8f : -8f, 12.4f, H(titleSide) - 0.04f), Inward(titleSide), 2.0f, ink, 2708 + n.Index * 8, "THE COMPANY  CONTAINMENT DIVISION");
            int ring = (balc + 2) % 4;
            WallText(k, ring, half, n.Open[ring] ? n.DoorU[ring] + 7.5f : 0f, 9.5f, "CONTAINMENT RING-07", 6.5f, ink, 2709 + n.Index * 8);
            for (int i = 0; i < 3; i++)
            {
                InstrumentRack(k, n, ring, half, (n.Open[ring] ? n.DoorU[ring] : 0f) + 5.5f + i * 1.6f, rng);
            }
            foreach (float u in new[] { -9f, -7.4f })
            {
                var c = S(ring, u, 0f, H(ring) - 1.2f);
                if (Crate(k, c, V(1.3f, 1.0f, 1.0f)) > 0f)
                {
                    Crate(k, c + V(0.1f, 1.0f, 0.05f), V(1.0f, 0.8f, 0.8f), stacked: true);
                }
            }

            EntityExtras(k, n, height, view, wu, wy0, wy1, rng);

            // --- luz: fria de cima, esverdeada perto do vidro
            for (int i = -1; i <= 1; i++)
            {
                for (int j = -1; j <= 1; j++)
                {
                    var p = V(i * 8f, height - 0.3f, j * 8f);
                    k.Box(tube, p + V(-0.6f, 0.05f, -0.3f), p + V(0.6f, 0.28f, 0.3f), Faces.NY);
                    k.Spot(p, Vector3.down, cold, 2400f, height + 4f, 95f, false);
                }
            }
            Fill(k, V(0f, height - 4f, 0f), 34f);
            var hum = DrillFx.Source(k.Root, k.Root.TransformPoint(S(view, 0f, 4f, H(view) - 4f)), 30f, true);
            DrillFx.Loop(hum, DrillFx.FirstClip("BigMachineRoom1", "GhostDeviceHum"), 0.4f, 0.4f);
            ScanNode.Create(k.Root, S(view, 0f, 3f, H(view) - 3.6f), "Entity viewport", "Do not tap on the glass", ScanNode.Danger, 1, 30);
        }
    }
}

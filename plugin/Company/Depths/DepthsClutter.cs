using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Faces = BowserMod.Company.FacilityKit.Faces;
using Random = System.Random;

namespace BowserMod.Company
{
    /// <summary>
    /// Enchimento das salas (o usuário quer as salas "bem cheias", como nas imagens de referência): depois das peças
    /// principais, cada parede é percorrida a cada ~2 m e o chão numa grade, tentando objetos de uma paleta do tema da
    /// sala; só fica o que couber fora das áreas reservadas (passagens, escadas, o caminho entre as portas).
    /// </summary>
    internal partial class DepthsManager
    {
        /// <summary>Objeto de parede no lado d, na posição u ao longo dela (devolve se coube).</summary>
        private delegate bool WallProp(FacilityKit k, DepthsNode n, int d, float half, float u, Random rng);

        /// <summary>Objeto de chão no ponto c, de frente para "facing" (devolve se coube).</summary>
        private delegate bool FloorProp(FacilityKit k, Vector3 c, int facing, Random rng);

        private class Palette
        {
            public WallProp[] Wall;
            public FloorProp[] Floor;
            public float WallChance = 0.8f, FloorChance = 0.65f;
        }

        /// <summary>Caminho livre do centro até cada porta (para nunca fechar a passagem entre elas).</summary>
        private void KeepPaths(DepthsNode n, float half)
        {
            // do centro até cada porta: um trecho reto saindo da porta e outro de lado até o meio
            Keep(V(-1.8f, 0f, -1.8f), V(1.8f, 0f, 1.8f));
            for (int d = 0; d < 4; d++)
            {
                if (n.Open[d])
                {
                    float du = n.DoorU[d];
                    Keep(S(d, du - 1.8f, 0f, 0f), S(d, du + 1.8f, 0f, half));
                    Keep(S(d, Mathf.Min(0f, du) - 1.8f, 0f, -1.8f), S(d, Mathf.Max(0f, du) + 1.8f, 0f, 1.8f));
                }
            }
        }

        private void Clutter(FacilityKit k, DepthsNode n, float half, Random rng, Palette p)
        {
            if (layout != null && layout.Variation > 0)
            {
                // mapas feitos à mão: nada de props sorteados; cada sala recebe as peças dela em HandmadeExtras
                return;
            }
            KeepPaths(n, half);
            extinguisherWalls.Clear();
            int placed = 0;
            // paredes: cada parede escolhe um tipo e repete (fileira de armários, de racks...), com um segundo
            // tipo de reserva onde o primeiro não couber: arrumado, não um objeto diferente a cada 2 m
            if (p.Wall != null && p.Wall.Length > 0)
            {
                for (int d = 0; d < 4; d++)
                {
                    var first = p.Wall[rng.Next(p.Wall.Length)];
                    var second = p.Wall[rng.Next(p.Wall.Length)];
                    for (float u = -half + 1.4f; u < half - 1.2f; u += 2.1f)
                    {
                        if (rng.NextDouble() > p.WallChance)
                        {
                            continue;
                        }
                        if (first(k, n, d, half, u, rng) || second(k, n, d, half, u, rng))
                        {
                            placed++;
                        }
                    }
                }
            }
            // chão: uma fileira alinhada a ~3,4 m de DUAS paredes (as outras ficam livres), um tipo por fileira
            if (p.Floor != null && p.Floor.Length > 0)
            {
                int skipA = rng.Next(4), skipB = (skipA + 1 + rng.Next(3)) % 4;
                for (int d = 0; d < 4; d++)
                {
                    if (d == skipA || d == skipB)
                    {
                        continue;
                    }
                    var kind = p.Floor[rng.Next(p.Floor.Length)];
                    for (float u = -half + 3.4f; u <= half - 3.4f; u += 3.3f)
                    {
                        if (rng.NextDouble() > p.FloorChance)
                        {
                            continue;
                        }
                        if (kind(k, S(d, u, 0f, half - 3.4f), (d + 2) % 4, rng))
                        {
                            placed++;
                        }
                    }
                }
            }
            if (placed < 6)
            {
                Plugin.Log.LogInfo($"Company depths: room {n.Sector} ({n.Kind}) got only {placed} filler props.");
            }
        }

        // ------------------------------------------------------------------ paletas por sala

        private Palette PaletteFor(DepthsKind kind)
        {
            WallProp lockers = (k, n, d, h, u, r) => OffDoor(n, d, u, 1.0f) && Lockers(k, n, d, h, u - 0.93f, 3, r.NextDouble() < 0.5 ? crate : steel);
            WallProp fuse = (k, n, d, h, u, r) => OffDoor(n, d, u, 1.0f) && WallVanilla(k, "FuseRack", "FuseRackmat", d, h, u, 2.4f);
            WallProp server = (k, n, d, h, u, r) => OffDoor(n, d, u, 1.0f) && WallVanilla(k, "ServerRack" + (1 + r.Next(5)), "ServerRacksAndOutlets", d, h, u, 3.2f);
            WallProp amp = (k, n, d, h, u, r) => OffDoor(n, d, u, 1.0f) && WallVanilla(k, "AmpBox", "AmpBox", d, h, u, 1.2f);
            WallProp boxRack = (k, n, d, h, u, r) => OffDoor(n, d, u, 1.4f) && WallVanilla(k, "LongBoxRackDefault", "LongBoxRackMat", d, h, u, 1.4f);
            WallProp cooler = (k, n, d, h, u, r) => OffDoor(n, d, u, 0.8f) && MedCooler(k, d, h, u);
            WallProp tape = (k, n, d, h, u, r) => TapeMachine(k, n, d, h, u);
            WallProp glove = (k, n, d, h, u, r) => GloveBox(k, n, d, h, u);
            WallProp bench = (k, n, d, h, u, r) => Bench(k, n, d, h, u);
            WallProp vend = (k, n, d, h, u, r) => VendingMachine(k, n, d, h, u);
            WallProp coffee = (k, n, d, h, u, r) => CoffeeStation(k, n, d, h, u);
            WallProp coolUnit = (k, n, d, h, u, r) => OffDoor(n, d, u, 1.5f) && CoolingUnit(k, d, h, u);
            WallProp fileCab = (k, n, d, h, u, r) => OffDoor(n, d, u, 0.7f) && Ship(k, "File Cabinet", S(d, u, 0f, h - 0.7f), (d + 2) % 4);
            WallProp cupboard = (k, n, d, h, u, r) => OffDoor(n, d, u, 0.9f) && Ship(k, "Cupboard", S(d, u, 0f, h - 0.6f), (d + 2) % 4);
            WallProp bunk = (k, n, d, h, u, r) => OffDoor(n, d, u, 1.3f) && (Ship(k, "Bunkbeds", S(d, u, 0f, h - 1.2f), (d + 2) % 4) || Bunk(k, d, h, u));
            WallProp jars = (k, n, d, h, u, r) => ShelfJars(k, n, d, h, u, r);
            WallProp glassCab = (k, n, d, h, u, r) => GlassCabinet(k, n, d, h, u);
            WallProp extinguisher = (k, n, d, h, u, r) => Extinguisher(k, n, d, h, u);
            WallProp sink = (k, n, d, h, u, r) => Sink(k, n, d, h, u);
            WallProp pipes = (k, n, d, h, u, r) => WallPipes(k, n, d, h, u);
            WallProp board = (k, n, d, h, u, r) => NoticeBoard(k, n, d, h, u);

            WallProp hazmat = (k, n, d, h, u, r) => HazmatLocker(k, n, d, h, u);
            WallProp coolant = (k, n, d, h, u, r) => CoolantValve(k, n, d, h, u);
            WallProp powerCab = (k, n, d, h, u, r) => PowerCabinet(k, n, d, h, u);
            WallProp restPod = (k, n, d, h, u, r) => RestPod(k, n, d, h, u, 0f);
            WallProp facDoor = (k, n, d, h, u, r) => FacilityDoor(k, n, d, h, u);
            FloorProp labeled = (k, c, f, r) => LabeledCrate(k, c, f, r);
            FloorProp kiosk = (k, c, f, r) => Kiosk(k, c, f, r);
            FloorProp crates = (k, c, f, r) => CrateAt(k, c, r);
            FloorProp cart = (k, c, f, r) => Cart(k, c);
            FloorProp drums = (k, c, f, r) => ChemDrums(k, c, r);
            FloorProp gas = (k, c, f, r) => GasCylinders(k, c, f);
            FloorProp gurney = (k, c, f, r) => Gurney(k, c, f);
            FloorProp screen = (k, c, f, r) => FoldingScreen(k, c, f);
            FloorProp desk = (k, c, f, r) => DeskSet(k, c, f, r);
            FloorProp pallet = (k, c, f, r) => Pallet(k, c, r);
            FloorProp spool = (k, c, f, r) => CableSpool(k, c);
            FloorProp work = (k, c, f, r) => WorkBench(k, c, f, r);
            FloorProp iv = (k, c, f, r) => IvStand(k, c);
            FloorProp trash = (k, c, f, r) => TrashBin(k, c, r);
            FloorProp barrier = (k, c, f, r) => BarrierAt(k, c, f);
            FloorProp machine = (k, c, f, r) => Vanilla(k, r.NextDouble() < 0.5 ? "MiscMachine1" : "AmpBox", r.NextDouble() < 0.5 ? "MiscMachine1" : "AmpBox", c, f, 1.6f);
            FloorProp generator = (k, c, f, r) => Vanilla(k, "GeneratorLOD0", "ElectricGeneratorMat", c, f, 2.2f);
            FloorProp stools = (k, c, f, r) => TableSet(k, c, f, r);

            switch (kind)
            {
                case DepthsKind.MedBay:
                    return new Palette { Wall = new[] { cooler, glassCab, cupboard, sink, lockers, jars, extinguisher, facDoor }, Floor = new[] { gurney, iv, screen, cart, gas, crates, desk } };
                case DepthsKind.TestLab:
                    return new Palette { Wall = new[] { server, lockers, glassCab, cooler, fuse, extinguisher, board, facDoor, facDoor }, Floor = new[] { cart, gurney, iv, gas, desk, crates, screen } };
                case DepthsKind.BioLab:
                    return new Palette { Wall = new[] { jars, glassCab, cooler, glove, hazmat, hazmat, lockers, sink, extinguisher }, Floor = new[] { desk, drums, cart, gas, crates, work } };
                case DepthsKind.Archive:
                    return new Palette { Wall = new[] { fileCab, fileCab, lockers, server, tape, boxRack, board }, Floor = new[] { labeled, labeled, crates, pallet, desk } };
                case DepthsKind.Detention:
                    return new Palette { Wall = new[] { bench, lockers, fuse, extinguisher, board, facDoor }, Floor = new[] { barrier, crates, desk, kiosk, labeled } };
                case DepthsKind.Observation:
                    return new Palette { Wall = new[] { fileCab, server, board, lockers, tape, cupboard }, Floor = new[] { desk, desk, kiosk, kiosk, crates, trash } };
                case DepthsKind.Cryo:
                    return new Palette { Wall = new[] { coolUnit, coolant, coolant, powerCab, powerCab, fuse, glassCab, extinguisher }, Floor = new[] { gas, crates, drums } };
                case DepthsKind.Incinerator:
                    return new Palette { Wall = new[] { pipes, fuse, lockers, extinguisher, powerCab, hazmat }, Floor = new[] { drums, crates, pallet, spool, labeled } };
                case DepthsKind.Reactor:
                    return new Palette { Wall = new[] { fuse, fuse, server, amp, pipes, lockers, powerCab, coolant }, Floor = new[] { spool, drums, crates, machine, generator, work } };
                case DepthsKind.Quarters:
                    return new Palette { Wall = new[] { bunk, restPod, restPod, lockers, vend, coffee, board, cupboard, sink }, Floor = new[] { stools, stools, crates, trash } };
                case DepthsKind.GravityLab:
                    return new Palette { Wall = new[] { server, server, fuse, powerCab, lockers, extinguisher }, Floor = new[] { crates, cart, work }, FloorChance = 0.4f };
                case DepthsKind.Utility:
                    return new Palette { Wall = new[] { fuse, pipes, amp, boxRack, lockers, powerCab, coolant }, Floor = new[] { drums, spool, crates, pallet, work, machine } };
                case DepthsKind.Containment:
                    return new Palette { Wall = new[] { server, fuse, lockers, extinguisher }, Floor = new[] { crates }, FloorChance = 0.25f };
                case DepthsKind.Junction:
                    return new Palette { Wall = new[] { lockers, fuse, extinguisher, board, server }, Floor = new[] { crates, barrier }, FloorChance = 0.3f };
                default:
                    return new Palette { Wall = new[] { lockers, fuse, extinguisher }, Floor = new[] { crates, cart } };
            }
        }

        // ------------------------------------------------------------------ objetos de chão

        private bool CrateAt(FacilityKit k, Vector3 c, Random rng)
        {
            int before = keepClear.Count;
            CrateStack(k, c, rng);
            return keepClear.Count > before;
        }

        private bool BarrierAt(FacilityKit k, Vector3 c, int f)
        {
            int before = keepClear.Count;
            Barrier(k, c, f % 2 == 0);
            return keepClear.Count > before;
        }

        /// <summary>Três tambores de produto químico (azul/amarelo, faixa de perigo, placa).</summary>
        private bool ChemDrums(FacilityKit k, Vector3 c, Random rng)
        {
            if (!Claim(c - V(1.3f, 0f, 1.3f), c + V(1.3f, 0f, 1.3f)))
            {
                return false;
            }
            var body = rng.NextDouble() < 0.5 ? redBody : yellowPipe;
            for (int i = 0; i < 3; i++)
            {
                var p = c + V(i == 1 ? 0.55f : -0.35f, 0f, i == 2 ? 0.5f : -0.3f + i * 0.1f);
                k.Cylinder(i == 1 ? rusty : body, p, p + Vector3.up * 1.15f, 0.4f, 16, caps: true);
                k.Cylinder(steel, p + Vector3.up * 0.38f, p + Vector3.up * 0.42f, 0.41f, 16);
                k.Cylinder(steel, p + Vector3.up * 0.76f, p + Vector3.up * 0.8f, 0.41f, 16);
            }
            k.Collider(c - V(0.8f, 0f, 0.75f), c + V(1.0f, 1.15f, 0.95f));
            return true;
        }

        /// <summary>Cilindros de gás presos num suporte (verde e cinza, com as válvulas).</summary>
        private bool GasCylinders(FacilityKit k, Vector3 c, int f)
        {
            var r = Vector3.Cross(Vector3.up, DirVec(f));
            if (!Claim(c - V(1.1f, 0f, 1.1f), c + V(1.1f, 0f, 1.1f)))
            {
                return false;
            }
            for (int i = 0; i < 4; i++)
            {
                var p = c + r * (-0.6f + i * 0.4f);
                k.Cylinder(i % 2 == 0 ? kit.TexMat("TexGasGreen", "TexturesCom_Metal_SteelBattered_512_albedo", new Color(0.3f, 0.5f, 0.3f), new Vector2(0.7f, 0.7f), "DirtySmoothSteel") : ceramic,
                    p, p + Vector3.up * 1.55f, 0.15f, 12, caps: true);
                k.Cylinder(steel, p + Vector3.up * 1.55f, p + Vector3.up * 1.75f, 0.05f, 8, caps: true);
            }
            // suporte de parede: o centro dos cilindros fica a 0,3 m da parede (atrás = -DirVec(f));
            // trilho na parede + braços + duas correntes passando pela frente de cada cilindro
            var a = DirVec(f);
            foreach (float y in new[] { 0.85f, 1.3f })
            {
                var wall = c - a * 0.3f + Vector3.up * y;
                k.Box(steel, Vector3.Min(wall - r * 0.85f, wall + r * 0.85f + a * 0.04f + Vector3.up * 0.08f),
                    Vector3.Max(wall - r * 0.85f, wall + r * 0.85f + a * 0.04f + Vector3.up * 0.08f));
                foreach (float s in new[] { -0.82f, 0.82f })
                {
                    var arm = wall + r * s + Vector3.up * 0.04f;
                    k.Cylinder(steel, arm, arm + a * 0.32f, 0.018f, 6, caps: true);
                }
                for (int i = 0; i < 4; i++)
                {
                    // corrente na frente do cilindro (pequenos elos)
                    var p = c + r * (-0.6f + i * 0.4f) + Vector3.up * (y + 0.04f) + a * 0.155f;
                    k.Cylinder(rubber, p - r * 0.16f, p + r * 0.16f, 0.012f, 6, caps: true);
                }
            }
            var plate = c - a * 0.29f + Vector3.up * 1.6f;
            k.Label("COMPRESSED GAS - SECURE AT ALL TIMES", plate, a, 1.1f, new Color(0.85f, 0.65f, 0.1f), 2280 + (int)(c.x * 3 + c.z), wear: 0.15f);
            k.Collider(c - r * 0.8f - DirVec(f) * 0.2f, c + r * 0.8f + DirVec(f) * 0.2f + Vector3.up * 1.75f);
            return true;
        }

        /// <summary>Maca de rodinhas com lençol (às vezes alguém coberto em cima).</summary>
        private bool Gurney(FacilityKit k, Vector3 c, int f)
        {
            var a = DirVec(f);
            var r = Vector3.Cross(Vector3.up, a);
            if (!Claim(c - a * 1.4f - r * 0.8f, c + a * 1.4f + r * 0.8f))
            {
                return false;
            }
            var lo = c - a * 1.05f - r * 0.4f;
            var hi = c + a * 1.05f + r * 0.4f;
            k.Box(steel, Vector3.Min(lo, hi) + Vector3.up * 0.8f, Vector3.Max(lo, hi) + Vector3.up * 0.88f);
            k.Box(tarp, Vector3.Min(lo, hi) + Vector3.up * 0.88f + V(0.02f, 0f, 0.02f), Vector3.Max(lo, hi) + Vector3.up * 0.98f - V(0.02f, 0f, 0.02f));
            k.Box(ceramic, c + a * 0.75f - r * 0.3f + Vector3.up * 0.98f, c + a * 1.0f + r * 0.3f + Vector3.up * 1.08f);
            foreach (float s in new[] { -1f, 1f })
            {
                foreach (float t in new[] { -0.9f, 0.9f })
                {
                    var p = c + a * t + r * (s * 0.35f);
                    k.Box(steel, p - V(0.025f, -0.12f, 0.025f), p + V(0.025f, 0.8f, 0.025f));
                    k.Cylinder(rubber, p + V(-0.03f, 0.07f, 0f), p + V(0.03f, 0.07f, 0f), 0.07f, 8, caps: true);
                }
            }
            k.Collider(Vector3.Min(lo, hi), Vector3.Max(lo, hi) + Vector3.up * 1.0f);
            return true;
        }

        /// <summary>Biombo de três folhas (pano fosco) em zigue-zague.</summary>
        private bool FoldingScreen(FacilityKit k, Vector3 c, int f)
        {
            var r = Vector3.Cross(Vector3.up, DirVec(f));
            if (!Claim(c - V(1.4f, 0f, 1.4f), c + V(1.4f, 0f, 1.4f)))
            {
                return false;
            }
            for (int i = -1; i <= 1; i++)
            {
                var p = c + r * (i * 0.82f) + DirVec(f) * (i == 0 ? 0.2f : 0f);
                var rot = Quaternion.LookRotation(DirVec(f)) * Quaternion.Euler(0f, i * 25f, 0f);
                k.RotBox(steel, p + Vector3.up * 0.95f, rot, V(0.86f, 1.9f, 0.04f));
                k.RotBox(curtainCloth, p + Vector3.up * 1.0f + rot * V(0f, 0f, 0.025f), rot, V(0.78f, 1.6f, 0.012f));
            }
            k.Collider(c - r * 1.2f - DirVec(f) * 0.15f, c + r * 1.2f + DirVec(f) * 0.35f + Vector3.up * 1.9f);
            return true;
        }

        /// <summary>Mesa com monitor, luminária e cadeira.</summary>
        private bool DeskSet(FacilityKit k, Vector3 c, int f, Random rng)
        {
            if (!Desk(k, c, f, 2.2f))
            {
                return false;
            }
            var top = c + Vector3.up * 1.02f;
            var r = Vector3.Cross(Vector3.up, DirVec(f));
            Crt(k, top - r * 0.3f, f, rng.NextDouble() < 0.5 ? screens[rng.Next(screens.Length)] : cctvA);
            if (rng.NextDouble() < 0.6)
            {
                DeskLamp(k, top + r * 0.75f, f);
            }
            for (int i = 0; i < 3; i++)
            {
                k.RotBox(paper, top + r * (0.2f + i * 0.15f) + DirVec(f) * 0.15f + Vector3.up * (0.005f + i * 0.004f), Quaternion.Euler(0f, rng.Next(360), 0f), V(0.3f, 0.004f, 0.42f));
            }
            Chair(k, c + DirVec(f) * 1.0f, Quaternion.LookRotation(-DirVec(f)).eulerAngles.y, knocked: rng.NextDouble() < 0.15);
            return true;
        }

        /// <summary>Palete de madeira com caixas embrulhadas.</summary>
        private bool Pallet(FacilityKit k, Vector3 c, Random rng)
        {
            if (!Claim(c - V(1.2f, 0f, 1.2f), c + V(1.2f, 0f, 1.2f)))
            {
                return false;
            }
            var wood = kit.Mat("RoughWood", new Color(0.45f, 0.35f, 0.25f));
            k.Box(wood, c - V(0.75f, 0f, 0.6f), c + V(0.75f, 0.15f, 0.6f));
            int n = 2 + rng.Next(3);
            for (int i = 0; i < n; i++)
            {
                var p = c + V(-0.35f + (i % 2) * 0.7f, 0.15f + (i / 2) * 0.6f, 0f);
                k.Box(i % 2 == 0 ? crate : kit.Mat("CardboardBox", new Color(0.6f, 0.48f, 0.32f)), p - V(0.33f, 0f, 0.5f), p + V(0.33f, 0.58f, 0.5f));
            }
            k.Collider(c - V(0.75f, 0f, 0.6f), c + V(0.75f, 0.15f + ((n + 1) / 2) * 0.6f, 0.6f));
            return true;
        }

        /// <summary>Carretel grande de cabo (de pé).</summary>
        private bool CableSpool(FacilityKit k, Vector3 c)
        {
            if (!Claim(c - V(1.1f, 0f, 1.1f), c + V(1.1f, 0f, 1.1f)))
            {
                return false;
            }
            var wood = kit.Mat("RoughWood", new Color(0.45f, 0.35f, 0.25f));
            k.Cylinder(wood, c, c + Vector3.up * 0.1f, 0.85f, 18, caps: true);
            k.Cylinder(rubber, c + Vector3.up * 0.1f, c + Vector3.up * 0.95f, 0.6f, 18, caps: true);
            k.Cylinder(wood, c + Vector3.up * 0.95f, c + Vector3.up * 1.05f, 0.85f, 18, caps: true);
            k.Collider(c - V(0.85f, 0f, 0.85f), c + V(0.85f, 1.05f, 0.85f));
            return true;
        }

        /// <summary>Bancada de trabalho com ferramentas e caixas.</summary>
        private bool WorkBench(FacilityKit k, Vector3 c, int f, Random rng)
        {
            if (!Desk(k, c, f, 2.4f, 1.0f))
            {
                return false;
            }
            var top = c + Vector3.up * 1.02f;
            var r = Vector3.Cross(Vector3.up, DirVec(f));
            k.Box(yellowPipe, top - r * 0.9f - DirVec(f) * 0.3f, top - r * 0.4f + DirVec(f) * 0.05f + Vector3.up * 0.25f);
            k.Box(rusty, top + r * 0.2f - DirVec(f) * 0.2f, top + r * 0.6f + DirVec(f) * 0.15f + Vector3.up * 0.18f);
            k.Cylinder(steel, top + r * 0.85f, top + r * 0.85f + Vector3.up * 0.3f, 0.06f, 8, caps: true);
            return true;
        }

        private bool IvStand(FacilityKit k, Vector3 c)
        {
            if (!Claim(c - V(0.5f, 0f, 0.5f), c + V(0.5f, 0f, 0.5f)))
            {
                return false;
            }
            k.Cylinder(steel, c, c + Vector3.up * 0.05f, 0.3f, 10, caps: true);
            k.Cylinder(steel, c, c + Vector3.up * 2.1f, 0.025f, 6);
            k.Box(steel, c + V(-0.25f, 2.05f, -0.01f), c + V(0.25f, 2.08f, 0.01f));
            k.Box(frosted, c + V(0.12f, 1.65f, -0.05f), c + V(0.24f, 2.0f, 0.05f));
            k.Collider(c - V(0.25f, 0f, 0.25f), c + V(0.25f, 2.1f, 0.25f));
            return true;
        }

        private bool TrashBin(FacilityKit k, Vector3 c, Random rng)
        {
            if (!Claim(c - V(0.6f, 0f, 0.6f), c + V(0.6f, 0f, 0.6f)))
            {
                return false;
            }
            k.Cylinder(rusty, c, c + Vector3.up * 0.8f, 0.3f, 12, caps: true);
            k.Collider(c - V(0.3f, 0f, 0.3f), c + V(0.3f, 0.8f, 0.3f));
            for (int i = 0; i < 4; i++)
            {
                var p = c + V((float)(rng.NextDouble() - 0.5) * 1.2f, 0.012f, (float)(rng.NextDouble() - 0.5) * 1.2f);
                k.RotBox(paper, p, Quaternion.Euler(0f, rng.Next(360), 0f), V(0.3f, 0.005f, 0.42f));
            }
            return true;
        }

        /// <summary>Mesa da nave com banquinhos (ou mesa montada).</summary>
        private bool TableSet(FacilityKit k, Vector3 c, int f, Random rng)
        {
            bool shipTable = Ship(k, "Table", c, f);
            if (!shipTable && !Desk(k, c, f, 2.0f, 1.2f))
            {
                return false;
            }
            var r = Vector3.Cross(Vector3.up, DirVec(f));
            var tt = shipTable ? World.VanillaProps.Get("Table") : null;
            float top = tt != null ? tt.Bounds.max.y - tt.Bottom : 1.02f;
            if (rng.NextDouble() < 0.7)
            {
                MealTray(k, c + r * 0.3f + Vector3.up * top, rng.Next(360), rng);
            }
            Stool(k, c + r * 1.2f);
            Stool(k, c - r * 1.2f);
            if (rng.NextDouble() < 0.5)
            {
                Chair(k, c + DirVec(f) * 1.3f, rng.Next(360), knocked: rng.NextDouble() < 0.4);
            }
            return true;
        }

        // ------------------------------------------------------------------ objetos de parede

        /// <summary>Estante de parede com frascos e caixinhas.</summary>
        private bool ShelfJars(FacilityKit k, DepthsNode n, int d, float half, float u, Random rng)
        {
            half = Wd(d, half);
            if (!OffDoor(n, d, u, 1.0f) || !Claim(S(d, u - 1.0f, 0f, half - 1.4f), S(d, u + 1.0f, 0f, half)))
            {
                return false;
            }
            k.Box(steel, S(d, u - 0.95f, 0f, half - 0.5f), S(d, u - 0.9f, 2.4f, half));
            k.Box(steel, S(d, u + 0.9f, 0f, half - 0.5f), S(d, u + 0.95f, 2.4f, half));
            for (int s = 0; s < 4; s++)
            {
                float y = 0.3f + s * 0.6f;
                k.Box(steel, S(d, u - 0.9f, y, half - 0.5f), S(d, u + 0.9f, y + 0.04f, half));
                for (int j = 0; j < 5; j++)
                {
                    if (rng.NextDouble() < 0.3)
                    {
                        continue;
                    }
                    var p = S(d, u - 0.7f + j * 0.35f, y + 0.04f, half - 0.25f);
                    double kind = rng.NextDouble();
                    if (kind < 0.45)
                    {
                        // pote de vidro: casca escura, líquido do espécime dentro, tampa de aço e etiqueta
                        k.Cylinder(rng.NextDouble() < 0.5 ? specimenYellow : specimenGreen, p + Vector3.up * 0.02f, p + Vector3.up * 0.24f, 0.075f, 12, caps: true);
                        k.Cylinder(obsGlass, p, p + Vector3.up * 0.02f, 0.1f, 12, caps: true);
                        k.Cylinder(steel, p + Vector3.up * 0.26f, p + Vector3.up * 0.31f, 0.095f, 12, caps: true);
                        k.Box(paper, p + Vector3.Scale(-DirVec(d), V(0.09f, 0f, 0.09f)) + V(-0.04f, 0.1f, -0.04f), p + Vector3.Scale(-DirVec(d), V(0.1f, 0f, 0.1f)) + V(0.04f, 0.17f, 0.04f));
                        foreach (float dx in new[] { -0.095f, 0.095f })
                        {
                            k.Box(obsGlass, p + Vector3.Cross(Vector3.up, DirVec(d)) * dx + V(-0.006f, 0.02f, -0.006f), p + Vector3.Cross(Vector3.up, DirVec(d)) * dx + V(0.006f, 0.26f, 0.006f));
                        }
                    }
                    else if (kind < 0.75)
                    {
                        // frascos brancos de remédio em fila
                        for (int b = 0; b < 3; b++)
                        {
                            var q = p + Vector3.Cross(Vector3.up, DirVec(d)) * ((b - 1) * 0.08f);
                            k.Cylinder(ceramic, q, q + Vector3.up * 0.16f, 0.035f, 8, caps: true);
                            k.Cylinder(redBody, q + Vector3.up * 0.16f, q + Vector3.up * 0.19f, 0.03f, 8, caps: true);
                        }
                    }
                    else
                    {
                        k.Box(kit.Mat("CardboardBox", new Color(0.6f, 0.48f, 0.32f)), p - V(0.13f, 0f, 0.13f), p + V(0.13f, 0.24f, 0.13f));
                    }
                }
            }
            k.Collider(S(d, u - 0.95f, 0f, half - 0.5f), S(d, u + 0.95f, 2.4f, half));
            return true;
        }

        /// <summary>Armário alto de vidro com prateleiras iluminadas.</summary>
        private bool GlassCabinet(FacilityKit k, DepthsNode n, int d, float half, float u)
        {
            half = Wd(d, half);
            if (!OffDoor(n, d, u, 0.8f) || !Claim(S(d, u - 0.8f, 0f, half - 1.6f), S(d, u + 0.8f, 0f, half)))
            {
                return false;
            }
            var inward = -DirVec(d);
            k.Solid(steel, S(d, u - 0.7f, 0f, half - 0.6f), S(d, u + 0.7f, 2.5f, half));
            k.Quad(cooler, S(d, u, 1.45f, half - 0.605f), inward, 1.2f, 1.9f);
            k.Box(steel, S(d, u - 0.02f, 0.5f, half - 0.62f), S(d, u + 0.02f, 2.4f, half - 0.6f));
            return true;
        }

        /// <summary>Paredes desta sala que já têm extintor (um por parede, não uma fileira deles).</summary>
        private readonly System.Collections.Generic.HashSet<int> extinguisherWalls = new System.Collections.Generic.HashSet<int>();

        private bool Extinguisher(FacilityKit k, DepthsNode n, int d, float half, float u)
        {
            half = Wd(d, half);
            if (extinguisherWalls.Contains(d) || !OffDoor(n, d, u, 0.4f) || !Claim(S(d, u - 0.4f, 0f, half - 0.8f), S(d, u + 0.4f, 0f, half)))
            {
                return false;
            }
            extinguisherWalls.Add(d);
            var inward = -DirVec(d);
            // suporte na parede e a cinta que segura o cilindro
            k.Box(steel, S(d, u - 0.1f, 0.95f, half - 0.04f), S(d, u + 0.1f, 1.5f, half));
            k.Box(black, S(d, u - 0.125f, 1.25f, half - 0.27f), S(d, u + 0.125f, 1.3f, half - 0.04f));
            var p = S(d, u, 0.9f, half - 0.16f);
            k.Cylinder(redBody, p, p + Vector3.up * 0.6f, 0.11f, 12, caps: true);
            k.Box(black, p + Vector3.up * 0.6f + V(-0.04f, 0f, -0.04f), p + Vector3.up * 0.72f + V(0.04f, 0f, 0.04f));
            k.Box(redBody, S(d, u - 0.25f, 1.75f, half - 0.02f), S(d, u + 0.25f, 2.05f, half));
            k.Label("FIRE", S(d, u, 1.9f, half - 0.025f), inward, 0.4f, Ink, 1900, wear: 0.05f);
            return true;
        }

        private bool Sink(FacilityKit k, DepthsNode n, int d, float half, float u)
        {
            half = Wd(d, half);
            if (!OffDoor(n, d, u, 0.8f) || !Claim(S(d, u - 0.8f, 0f, half - 1.5f), S(d, u + 0.8f, 0f, half)))
            {
                return false;
            }
            k.Solid(ceramic, S(d, u - 0.6f, 0.75f, half - 0.6f), S(d, u + 0.6f, 0.95f, half));
            k.Box(black, S(d, u - 0.45f, 0.951f, half - 0.5f), S(d, u + 0.45f, 0.955f, half - 0.1f), Faces.PY);
            k.Box(steel, S(d, u - 0.03f, 0.95f, half - 0.12f), S(d, u + 0.03f, 1.25f, half - 0.06f));
            k.Box(steel, S(d, u - 0.03f, 1.2f, half - 0.35f), S(d, u + 0.03f, 1.25f, half - 0.06f));
            k.Box(steel, S(d, u - 0.05f, 0f, half - 0.3f), S(d, u + 0.05f, 0.75f, half - 0.2f));
            k.Box(steel, S(d, u - 0.45f, 1.45f, half - 0.04f), S(d, u + 0.45f, 2.05f, half));
            k.Box(obsGlass, S(d, u - 0.4f, 1.5f, half - 0.045f), S(d, u + 0.4f, 2.0f, half - 0.04f));
            return true;
        }

        /// <summary>Canos subindo pela parede com válvula.</summary>
        private bool WallPipes(FacilityKit k, DepthsNode n, int d, float half, float u)
        {
            half = Wd(d, half);
            if (!OffDoor(n, d, u, 0.7f) || !Claim(S(d, u - 0.7f, 0f, half - 1.0f), S(d, u + 0.7f, 0f, half)))
            {
                return false;
            }
            k.Cylinder(rusty, S(d, u - 0.3f, 0f, half - 0.3f), S(d, u - 0.3f, 7f, half - 0.3f), 0.18f, 12);
            k.Cylinder(yellowPipe, S(d, u + 0.25f, 0f, half - 0.25f), S(d, u + 0.25f, 7f, half - 0.25f), 0.12f, 10);
            var v = S(d, u - 0.3f, 1.4f, half - 0.3f);
            k.Cylinder(redBody, v - DirVec(d) * 0.25f, v - DirVec(d) * 0.3f, 0.2f, 12, caps: true);
            k.Cylinder(steel, v - DirVec(d) * 0.18f, v - DirVec(d) * 0.25f, 0.05f, 8, caps: true);
            return true;
        }

        private bool NoticeBoard(FacilityKit k, DepthsNode n, int d, float half, float u)
        {
            half = Wd(d, half);
            if (!OffDoor(n, d, u, 1.0f) || !Claim(S(d, u - 0.9f, 0f, half - 0.6f), S(d, u + 0.9f, 0f, half)))
            {
                return false;
            }
            var inward = -DirVec(d);
            k.Box(steel, S(d, u - 0.85f, 1.5f, half - 0.05f), S(d, u + 0.85f, 2.6f, half));
            k.Quad(bulletin, S(d, u, 2.05f, half - 0.055f), inward, 1.6f, 1.0f);
            return true;
        }
    }
}

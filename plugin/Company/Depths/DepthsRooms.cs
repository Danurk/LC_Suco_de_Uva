using System.Linq;
using BowserMod.World;
using UnityEngine;
using Faces = BowserMod.Company.FacilityKit.Faces;
using Random = System.Random;

namespace BowserMod.Company
{
    /// <summary>
    /// Os módulos (salas) das profundezas, cada um no quadro do seu nó: centro em (0, 0, 0), piso em y = 0.
    /// Ordem de montagem: casca (as passagens reservam o corredor até o meio), passarelas e escadas (reservam a área
    /// delas e o pé da escada), e só então os objetos, que pulam o que estiver reservado.
    /// </summary>
    internal partial class DepthsManager
    {
        private void BuildNode(DepthsNode n, Random rng)
        {
            if (n.Kind == DepthsKind.Pass)
            {
                return;
            }
            keepClear.Clear();
            string name = $"Module{n.Sector}.{n.Kind}";
            var k = Begin(name, NodeLocal(n), Quaternion.identity);
            float half = n.Half > 0f ? n.Half : HalfOf(n.Kind), height = HeightOf(n.Kind);
            SetRoom(n, half);
            switch (n.Kind)
            {
                case DepthsKind.Lift:
                    BuildLiftRoom(k, n, half, height, rng);
                    break;
                case DepthsKind.Junction:
                    BuildJunction(k, n, half, height, rng);
                    break;
                case DepthsKind.Containment:
                    BuildContainment(k, n, half, height, rng);
                    break;
                case DepthsKind.Utility:
                    BuildUtility(k, n, half, height, rng);
                    break;
                case DepthsKind.Boss:
                    BuildBossGate(k, n, half, height, rng);
                    break;
                default:
                    BuildNewRoom(k, n, half, height, rng);
                    break;
            }
            HandmadeExtras(k, n, half, height, rng);
            End(k, name, half * 1.45f);
        }

        // ------------------------------------------------------------------ elevador (chegada)

        private void BuildLiftRoom(FacilityKit k, DepthsNode n, float half, float height, Random rng)
        {
            // o elevador fica no lado oeste (atrás dele, nada); a sala abre para o leste
            const int liftSide = 3;
            Shell(k, n, half, height, concrete, sealedDoors: false, skipSide: liftSide);
            var liftPos = NodeLocal(n) + S(liftSide, 0f, 0f, half);
            FreightLift.Build(kit, liftPos, Quaternion.LookRotation(DirVec(liftSide)), 1);
            Keep(S(liftSide, -FreightLift.Half - 0.6f, 0f, half - 4.5f), S(liftSide, FreightLift.Half + 0.6f, 0f, half));

            // placa grande na parede do fundo e luzes
            k.Box(steel, V(-2.6f, 6.3f, half - 0.08f), V(2.6f, 7.4f, half));
            k.Label("SUBLEVEL 1", V(0f, 6.85f, half - 0.085f), Vector3.back, 4.6f, Yellow, 501);
            k.Box(steel, V(-2.6f, 6.3f, -half), V(2.6f, 7.4f, -half + 0.08f));
            k.Label("NO UNAUTHORIZED", V(0f, 6.85f, -half + 0.085f), Vector3.forward, 4.6f, Ink, 502);
            WallVanilla(k, "controlBox", "ElevatorControlPanel", liftSide, half, FreightLift.Half + 1.4f, 1.2f, lift: 0.9f);
            Console(k, V(3.0f, 0f, half - 1.1f), 2, 2.7f, rng);
            CrateStack(k, V(-4.3f, 0f, -half + 1.3f), rng);
            Barrier(k, V(2.8f, 0f, -half + 1.4f), alongX: true);
            Fixture(k, V(-2.5f, height - 1.8f, 0f), height, alongX: false);
            Fixture(k, V(2.5f, height - 1.8f, 0f), height, alongX: false);
            Fill(k, V(0f, height - 3f, 0f), 18f);
            RedLamp(k, V(half, 4.0f, -3f), Vector3.left);
            RedLamp(k, V(half, 4.0f, 3f), Vector3.left);
            ScanNode.Create(k.Root, V(0f, 2f, 0f), "Sublevel 1", "Lift landing", ScanNode.Info, 1, 20);
        }

        // ------------------------------------------------------------------ cruzamento (referência 5)

        private void BuildJunction(FacilityKit k, DepthsNode n, float half, float height, Random rng)
        {
            Shell(k, n, half, height, concrete, sealedDoors: true);
            // faixas pintadas no chão ligando as passagens ao centro
            for (int d = 0; d < 4; d++)
            {
                if (!n.Open[d])
                {
                    continue;
                }
                foreach (float u in new[] { -DoorHalf + 0.25f, DoorHalf - 0.25f })
                {
                    float uu = u + n.DoorU[d];
                    k.Box(floorYellow, S(d, uu - 0.06f, 0.002f, 4.4f), S(d, uu + 0.06f, 0.008f, half - 0.9f), Faces.PY);
                }
            }

            // passarela em volta (os quatro lados ligados pelos cantos), ponte por cima da guarita e uma escada
            const float wy = 5.8f, ww = 2.1f, bridge = 1.2f;
            int doorSide = Enumerable.Range(0, 4).FirstOrDefault(d => n.Open[d]);
            bool bridgeAlongZ = doorSide % 2 == 1;
            int stairSide = Enumerable.Range(0, 4).Select(x => (x + 1) % 4).Where(d => !n.Open[d]).DefaultIfEmpty(1).First();
            float inner = half - ww;
            for (int d = 0; d < 4; d++)
            {
                // piso: lados pares de canto a canto, ímpares entre eles (sem sobrepor); corrimão só entre os cantos
                float lim = d % 2 == 0 ? half : inner;
                bool bridgeSide = bridgeAlongZ ? d % 2 == 0 : d % 2 == 1;
                var gaps = bridgeSide ? new[] { 0f, bridge * 2f } : new float[0];
                WalkwaySide(k, d, half, ww, wy, -lim, lim, -inner, inner, d == stairSide ? -inner + 1.7f : float.NaN, 2.4f, gaps);
            }
            CatwalkDoor(k, (stairSide + 2) % 4, half, wy, inner - 2.2f, $"{n.Sector}-M{n.Index % 9 + 1}", 1400 + n.Index);
            if (bridgeAlongZ)
            {
                Walkway(k, -bridge, bridge, -inner, inner, wy);
                Railing(k, V(-bridge, wy, -inner), V(-bridge, wy, inner));
                Railing(k, V(bridge, wy, -inner), V(bridge, wy, inner));
            }
            else
            {
                Walkway(k, -inner, inner, -bridge, bridge, wy);
                Railing(k, V(-inner, wy, -bridge), V(inner, wy, -bridge));
                Railing(k, V(-inner, wy, bridge), V(inner, wy, bridge));
            }

            // guarita no meio (vidro = vão com colisão invisível)
            const float bx = 3.4f, bz = 2.8f, sill = 1.35f, lintel = 3.1f, wallTop = 3.8f;
            Keep(V(-bx - 1.2f, 0f, -bz - 1.2f), V(bx + 1.2f, 0f, bz + 1.2f));
            for (int d = 0; d < 4; d++)
            {
                float hw = d % 2 == 0 ? bx : bz;
                float dist = d % 2 == 0 ? bz : bx;
                k.Solid(steel, S(d, -hw, 0f, dist - 0.15f), S(d, hw, sill, dist));
                k.Solid(steel, S(d, -hw, lintel, dist - 0.15f), S(d, hw, wallTop, dist));
                k.Collider(S(d, -hw, sill, dist - 0.15f), S(d, hw, lintel, dist));
                for (float u = -hw; u <= hw + 0.01f; u += hw / 2f)
                {
                    k.Box(steel, S(d, u - 0.06f, sill, dist - 0.15f), S(d, u + 0.06f, lintel, dist));
                }
                if (d == doorSide)
                {
                    k.Box(door, S(d, hw - 1.75f, 0f, dist + 0.001f), S(d, hw - 0.25f, 3.0f, dist + 0.05f));
                }
            }
            k.Solid(steel, V(-bx - 0.2f, wallTop, -bz - 0.2f), V(bx + 0.2f, wallTop + 0.3f, bz + 0.2f));
            k.Box(corrugated, V(-1f, wallTop + 0.3f, -0.8f), V(1f, wallTop + 0.8f, 0.8f));
            RedLamp(k, V(-bx - 0.2f, wallTop - 0.3f, 0f), Vector3.left);
            RedLamp(k, V(bx + 0.2f, wallTop - 0.3f, 0f), Vector3.right);
            BoothConsole(k, V(0f, 0f, bz - 0.75f), 2, 4.2f, rng);
            BoothConsole(k, V(0f, 0f, -bz + 0.75f), 0, 3.2f, rng);
            k.Point(V(0f, wallTop - 0.4f, 0f), Cold, 90f, 7f, false);

            if (layout.Variation == 0)
            {
                // barreiras, caixas e um console solto (o que cair na escada ou nas passagens não aparece)
                foreach (int d in new[] { 0, 1, 2, 3 })
                {
                    if (rng.NextDouble() < 0.6)
                    {
                        float u = (rng.NextDouble() < 0.5 ? -1f : 1f) * (float)(4.8 + rng.NextDouble() * 3.0);
                        Barrier(k, S(d, u, 0f, 6.6f), alongX: d % 2 == 0);
                    }
                    if (rng.NextDouble() < 0.6)
                    {
                        var corner = S(d, (rng.NextDouble() < 0.5 ? -1f : 1f) * (half - 1.8f), 0f, half - 1.4f);
                        if (rng.NextDouble() >= 0.45 || !Vanilla(k, "ServerRack" + (1 + rng.Next(5)), "ServerRacksAndOutlets", corner, (d + 2) % 4, 3.2f))
                        {
                            CrateStack(k, corner, rng);
                        }
                    }
                }
                if (rng.NextDouble() < 0.6)
                {
                    int d = rng.Next(4);
                    if (!Vanilla(k, "MiscMachine1", "MiscMachine1", S(d, 5.5f, 0f, 5.2f), (d + 2) % 4, 2.6f))
                    {
                        Console(k, S(d, 5.5f, 0f, 4.8f), (d + 2) % 4, 2.7f, rng);
                    }
                }

            }
            foreach (var (x, z) in new[] { (-5.5f, -5.5f), (5.5f, -5.5f), (-5.5f, 5.5f), (5.5f, 5.5f) })
            {
                Fixture(k, V(x, height - 2.2f, z), height, alongX: false);
            }
            Fill(k, V(0f, height - 3f, 0f), 26f);
            Story(k, n, half, height, rng);
            Clutter(k, n, half, rng, PaletteFor(n.Kind));
            ScanNode.Create(k.Root, V(0f, 2.4f, 0f), $"Checkpoint {n.Sector}", "Security junction", ScanNode.Info, 1, 25);
        }

        /// <summary>Console de dentro da guarita (a guarita já está reservada inteira).</summary>
        private void BoothConsole(FacilityKit k, Vector3 c, int d, float width, Random rng)
        {
            var saved = keepClear.ToArray();
            keepClear.Clear();
            Console(k, c, d, width, rng);
            keepClear.Clear();
            keepClear.AddRange(saved);
        }

        // ------------------------------------------------------------------ câmara de contenção (referência 6)

        private void BuildContainment(FacilityKit k, DepthsNode n, float half, float height, Random rng)
        {
            Shell(k, n, half, height, darkConcrete, sealedDoors: false);
            // cantos chanfrados (octógono): paredes em diagonal
            const float cut = 5.5f;
            for (int c = 0; c < 4; c++)
            {
                float sx = c % 2 == 0 ? 1f : -1f, sz = c < 2 ? 1f : -1f;
                var center = V(sx * (half - cut / 2f), height / 2f, sz * (half - cut / 2f));
                var rot = Quaternion.Euler(0f, sx * sz > 0f ? 45f : -45f, 0f);
                k.RotBox(darkConcrete, center, rot, V(cut * 1.42f, height, 0.4f));
                RotCollider(k, center, rot, V(cut * 1.42f, height, 0.4f));
                RedLamp(k, center + V(-sx, 0f, -sz).normalized * 0.25f + Vector3.up * (4.2f - height / 2f), sx * sz > 0f ? V(-sx, 0f, 0f) : V(0f, 0f, -sz));
            }

            // passarela alta em volta: os quatro lados e um pedaço diagonal em cada canto, uma escada num lado
            const float wy = 6.5f, ww = 2.2f;
            float lim = half - cut - 0.5f;
            int stairSide = Enumerable.Range(0, 4).Where(d => !n.Open[d]).DefaultIfEmpty(0).First();
            for (int d = 0; d < 4; d++)
            {
                WalkwaySide(k, d, half, ww, wy, -lim, lim, -lim, lim, d == stairSide ? -lim + 1.8f : float.NaN, 2.4f);
                if (d == (stairSide + 2) % 4)
                {
                    CatwalkDoor(k, d, half, wy, lim - 2.2f, $"OBS-{n.Index + 1}", 1500 + n.Index);
                }
            }
            for (int c = 0; c < 4; c++)
            {
                float sx = c % 2 == 0 ? 1f : -1f, sz = c < 2 ? 1f : -1f;
                // de (lim, half - ww/2) até (half - ww/2, lim): passa a 1,1 m da parede diagonal
                var a = V(sx * lim, wy, sz * (half - ww / 2f));
                var b = V(sx * (half - ww / 2f), wy, sz * lim);
                var mid = (a + b) / 2f;
                var along = (b - a).normalized;
                var rot = Quaternion.LookRotation(along);
                float len = (b - a).magnitude + ww;
                k.RotBox(grate, mid + V(0f, -0.04f + 0.004f, 0f), rot, V(ww, 0.08f, len));
                RotCollider(k, mid + V(0f, -0.06f, 0f), rot, V(ww, 0.12f, len), k.GrateTag);
                // corrimão do lado de dentro, ligando os corrimãos dos lados
                Railing(k, V(sx * lim, wy, sz * (half - ww)), V(sx * (half - ww), wy, sz * lim));
            }

            // anel vermelho no chão e o piso escuro em volta da gaiola
            const float ring = 7f, cageR = 5f, cageTop = 7f;
            SolidFloor(k, darkConcrete, -ring, ring, -ring, ring, 0.01f);
            for (int i = 0; i < 40; i++)
            {
                float a = i / 40f * Mathf.PI * 2f;
                var p = V(Mathf.Cos(a) * ring, 0.015f, Mathf.Sin(a) * ring);
                k.RotBox(redRing, p, Quaternion.Euler(0f, -a * Mathf.Rad2Deg, 0f), V(0.12f, 0.01f, ring * Mathf.PI * 2f / 40f + 0.02f));
            }
            Keep(V(-cageR - 0.8f, 0f, -cageR - 0.8f), V(cageR + 0.8f, 0f, cageR + 0.8f));

            // gaiola octogonal: pilares, telas de arame, aro em cima
            for (int i = 0; i < 8; i++)
            {
                float a0 = (i + 0.5f) / 8f * Mathf.PI * 2f, a1 = (i + 1.5f) / 8f * Mathf.PI * 2f;
                var p0 = V(Mathf.Cos(a0) * cageR, 0f, Mathf.Sin(a0) * cageR);
                var p1 = V(Mathf.Cos(a1) * cageR, 0f, Mathf.Sin(a1) * cageR);
                k.Box(steel, p0 + V(-0.3f, 0f, -0.3f), p0 + V(0.3f, cageTop + 0.4f, 0.3f));
                RedLamp(k, p0 + p0.normalized * 0.3f + Vector3.up * (cageTop - 0.6f), Mathf.Abs(p0.x) > Mathf.Abs(p0.z) ? V(Mathf.Sign(p0.x), 0f, 0f) : V(0f, 0f, Mathf.Sign(p0.z)));
                var mid = (p0 + p1) / 2f;
                var rot = Quaternion.LookRotation(p1 - p0);
                float len = (p1 - p0).magnitude - 0.6f;
                k.RotBox(chain, mid + Vector3.up * (cageTop / 2f + 0.2f), rot, V(0.03f, cageTop - 0.6f, len));
                k.RotBox(steel, mid + Vector3.up * 0.2f, rot, V(0.12f, 0.4f, len));
                k.RotBox(steel, mid + Vector3.up * cageTop, rot, V(0.15f, 0.25f, len));
                k.RotBox(steel, mid + Vector3.up * (cageTop / 2f), rot, V(0.08f, 0.1f, len));
                RotCollider(k, mid + Vector3.up * (cageTop / 2f), rot, V(0.15f, cageTop, len + 0.6f));
            }
            // o monólito: laje preta, um pouco torta, com luz vermelha por baixo
            k.RotBox(monolith, V(0f, 3.6f, 0f), Quaternion.Euler(3f, 17f, -4f), V(2.1f, 7.4f, 1.2f));
            k.RotBox(monolith, V(0.9f, 0.5f, -0.7f), Quaternion.Euler(12f, 40f, 8f), V(1.0f, 1.0f, 0.8f));
            k.Box(redRing, V(-1.6f, 0.012f, -1.6f), V(1.6f, 0.02f, 1.6f), Faces.PY);
            k.Point(V(0f, 0.6f, 0f), Red, 160f, 10f, false);
            k.Point(V(0f, cageTop + 1.5f, 0f), Red, 60f, 9f, false);

            // a máquina no teto: cilindro grande com o aro vermelho e os cabos pendurados até a gaiola
            float ry = height - 2.6f;
            k.Cylinder(rusty, V(0f, ry, 0f), V(0f, height, 0f), 5.5f, 24, caps: true);
            k.Cylinder(redRing, V(0f, ry - 0.12f, 0f), V(0f, ry, 0f), 3.2f, 24, caps: true);
            k.Cylinder(steel, V(0f, ry - 0.5f, 0f), V(0f, ry - 0.12f, 0f), 4.2f, 24, caps: true);
            for (int i = 0; i < 12; i++)
            {
                float a = (i + (float)rng.NextDouble() * 0.5f) / 12f * Mathf.PI * 2f;
                var top = V(Mathf.Cos(a) * 4.6f, ry - 0.3f, Mathf.Sin(a) * 4.6f);
                var bottom = V(Mathf.Cos(a) * cageR * 0.9f, cageTop + 0.2f, Mathf.Sin(a) * cageR * 0.9f);
                var sag = (top + bottom) / 2f + V(Mathf.Cos(a), 0f, Mathf.Sin(a)) * (1.2f + (float)rng.NextDouble()) + Vector3.down * 0.8f;
                k.Cylinder(rubber, top, sag, 0.07f, 6);
                k.Cylinder(rubber, sag, bottom, 0.07f, 6);
            }

            // terminais virados para a gaiola (quem usa fica do lado da parede, olhando a gaiola)
            for (int d = 0; d < 4; d++)
            {
                foreach (float u in new[] { 0f, 5f, -5f })
                {
                    if (Console(k, S(d, u, 0f, ring + 1.1f), d, 2.7f, rng))
                    {
                        break;
                    }
                }
            }

            // janelas de observação acima da passarela, em dois lados
            for (int d = 0; d < 4; d += 2)
            {
                float y0 = wy + 2.2f, y1 = wy + 4.4f;
                k.Box(steel, S(d, -3.4f, y0 - 0.2f, half - 0.12f), S(d, 3.4f, y1 + 0.2f, half));
                k.Quad(obsGlass, S(d, 0f, (y0 + y1) / 2f, half - 0.13f), -DirVec(d), 6.4f, y1 - y0);
                for (int m = -2; m <= 2; m++)
                {
                    k.Quad(screenTeal, S(d, m * 1.2f, y0 + 0.5f, half - 0.135f), -DirVec(d), 0.5f, 0.32f);
                }
                k.Point(S(d, 0f, (y0 + y1) / 2f, half - 1.0f), new Color(0.55f, 0.8f, 0.9f), 40f, 6f, false);
            }

            foreach (var (x, z) in new[] { (-8f, -8f), (8f, -8f), (-8f, 8f), (8f, 8f) })
            {
                k.Spot(V(x, height - 1.0f, z), Vector3.down, Cold, 1600f, 28f, 120f, false);
                k.Box(tube, V(x - 0.3f, height - 0.9f, z - 0.3f), V(x + 0.3f, height - 0.8f, z + 0.3f));
            }
            Fill(k, V(0f, wy + 1.5f, 0f), 30f);
            var hum = DrillFx.Source(k.Root, k.Root.TransformPoint(V(0f, 3f, 0f)), 26f, true);
            DrillFx.Loop(hum, DrillFx.FirstClip("GhostDeviceHum", "BigMachineRoom1", "FactoryAmbience1"), 0.5f, 0.6f);
            Clutter(k, n, half, rng, PaletteFor(n.Kind));
            ScanNode.Create(k.Root, V(0f, 4f, 0f), "Containment", "Do not open", ScanNode.Danger, 1, 30);
        }

        // ------------------------------------------------------------------ sala de máquinas (referência 7)

        private void BuildUtility(FacilityKit k, DepthsNode n, float half, float height, Random rng)
        {
            Shell(k, n, half, height, concrete, sealedDoors: false);
            // caminho pintado de amarelo entre as passagens (pelo centro), reservado
            for (int d = 0; d < 4; d++)
            {
                if (!n.Open[d])
                {
                    continue;
                }
                float du = n.DoorU[d];
                foreach (float u in new[] { -1.6f, 1.6f })
                {
                    k.Box(floorYellow, S(d, du + u - 0.07f, 0.002f, 1.6f), S(d, du + u + 0.07f, 0.008f, half - 0.4f), Faces.PY);
                }
                Keep(S(d, du - 1.9f, 0f, -1.9f), S(d, du + 1.9f, 0f, half));
            }

            // passarela num lado fechado, com escada junto ao canto
            const float wy = 5.6f, ww = 2.2f;
            int side = Enumerable.Range(0, 4).Where(d => !n.Open[d]).DefaultIfEmpty(0).First();
            WalkwaySide(k, side, half, ww, wy, -half, half, -half, half, -half + 1.4f, 2.2f);
            CatwalkDoor(k, side, half, wy, half - 3.2f, $"M-{n.Index + 1:00}", 1300 + n.Index);

            // as máquinas ficam nos quadrantes, longe do caminho; o que não couber vira pilha de caixas
            var quads = new[] { (-1f, -1f), (1f, -1f), (-1f, 1f), (1f, 1f) };
            int g = 0;
            foreach (var (sx, sz) in quads.OrderBy(_ => rng.Next()))
            {
                var c = V(sx * half * 0.55f, 0f, sz * half * 0.55f);
                bool placed = false;
                if (g < 2)
                {
                    bool alongX = rng.NextDouble() < 0.5;
                    placed = Generator(k, c, alongX, rng) || Generator(k, c, !alongX, rng);
                }
                else if (g == 2)
                {
                    placed = PowerNode(k, c);
                }
                if (!placed)
                {
                    // gerador elétrico do jogo, amplificador e prateleira de caixas compridas
                    placed = Vanilla(k, "GeneratorLOD0", "ElectricGeneratorMat", c, rng.Next(4), 2.4f);
                    // caixa de parede e prateleira de caixas encostadas nas paredes mais próximas do quadrante
                    int wallX = sx > 0f ? 1 : 3, wallZ = sz > 0f ? 0 : 2;
                    float uX = wallX == 1 ? -c.z : c.z, uZ = wallZ == 0 ? c.x : -c.x;
                    WallVanilla(k, "AmpBox", "AmpBox", wallX, half, uX, 1.2f);
                    WallVanilla(k, "LongBoxRackDefault", "LongBoxRackMat", wallZ, half, uZ, 1.4f);
                }
                if (!placed)
                {
                    CrateStack(k, c + V(-1.2f, 0f, 0f), rng);
                    CrateStack(k, c + V(0.6f, 0f, 0.5f), rng);
                    if (SteamFree(c + V(1.6f, 0f, -1.6f)))
                    {
                        Steam(k, c + V(1.6f, 0f, -1.6f));
                    }
                }
                g++;
            }

            // painéis de disjuntores nas paredes fechadas (fora da escada)
            for (int d = 0; d < 4; d++)
            {
                if (n.Open[d])
                {
                    continue;
                }
                for (int i = -1; i <= 1; i++)
                {
                    // rack de fusíveis do jogo; se não couber/achar, o painel montado à mão
                    if (WallVanilla(k, "FuseRack", "FuseRackmat", d, half, i * 2.6f, 2.4f))
                    {
                        continue;
                    }
                    var p0 = S(d, i * 2.6f - 0.9f, 0.8f, half - 0.45f);
                    var p1 = S(d, i * 2.6f + 0.9f, 3.3f, half);
                    if (!Claim(S(d, i * 2.6f - 1.0f, 0f, half - 1.4f), S(d, i * 2.6f + 1.0f, 0f, half)))
                    {
                        continue;
                    }
                    k.Solid(steel, p0, p1);
                    for (int l = 0; l < 4; l++)
                    {
                        k.Box(rng.NextDouble() < 0.6 ? ledRed : screenGreen, S(d, i * 2.6f - 0.6f + l * 0.38f, 2.9f, half - 0.455f), S(d, i * 2.6f - 0.5f + l * 0.38f, 3.0f, half - 0.45f));
                    }
                }
                // canos subindo pela parede
                k.Cylinder(rusty, S(d, half - 1.2f, 0f, half - 0.5f), S(d, half - 1.2f, height, half - 0.5f), 0.25f, 12);
                k.Cylinder(yellowPipe, S(d, half - 1.9f, 0f, half - 0.4f), S(d, half - 1.9f, height, half - 0.4f), 0.14f, 10);
            }

            // canos grossos no teto, de lado a lado
            k.Cylinder(rusty, V(-half, height - 1.2f, -3f), V(half, height - 1.2f, -3f), 0.4f, 14);
            CableBundle(k, V(-half, height - 0.8f, 3.5f), V(half, height - 0.8f, 3.5f));
            k.Cylinder(yellowPipe, V(-3.5f, height - 0.9f, -half), V(-3.5f, height - 0.9f, half), 0.22f, 12);

            foreach (var (x, z) in new[] { (-5.5f, -5.5f), (5.5f, -5.5f), (-5.5f, 5.5f), (5.5f, 5.5f) })
            {
                Fixture(k, V(x, height - 2.4f, z), height, alongX: false);
            }
            Fill(k, V(0f, height - 3f, 0f), 26f);
            k.Point(V(0f, 3f, 0f), new Color(1f, 0.55f, 0.2f), 70f, 12f, false);
            var hum = DrillFx.Source(k.Root, k.Root.TransformPoint(V(0f, 2f, 0f)), 30f, true);
            DrillFx.Loop(hum, DrillFx.FirstClip("BigMachineRoom1", "FactoryAmbience1", "GhostDeviceHum"), 0.6f, 1f);
            Story(k, n, half, height, rng);
            Clutter(k, n, half, rng, PaletteFor(n.Kind));
            ScanNode.Create(k.Root, V(0f, 2.4f, 0f), $"Power room {n.Sector}", "", ScanNode.Info, 1, 25);
        }

        private bool SteamFree(Vector3 c) => Claim(c - V(0.6f, 0f, 0.6f), c + V(0.6f, 0f, 0.6f));

        /// <summary>Gerador/turbina: cilindro deitado com carcaça, anéis amarelos e janelas da fornalha acesas.</summary>
        private bool Generator(FacilityKit k, Vector3 c, bool alongX, Random rng)
        {
            var axis = alongX ? Vector3.right : Vector3.forward;
            var side = alongX ? Vector3.forward : Vector3.right;
            const float len = 6.5f, r = 1.6f, cy = 2.0f;
            var lo = c - axis * (len / 2f + 0.3f) - side * 2.0f;
            var hi = c + axis * (len / 2f + 0.3f) + side * 2.0f;
            if (!Claim(lo - axis * 0.6f - side * 0.6f, hi + axis * 0.6f + side * 0.6f))
            {
                return false;
            }
            k.Box(hazard, lo, hi + Vector3.up * 0.35f);
            k.Cylinder(steel, c + Vector3.up * cy - axis * (len / 2f), c + Vector3.up * cy + axis * (len / 2f), r, 20, caps: true);
            for (int i = 0; i < 4; i++)
            {
                var p = c + Vector3.up * cy + axis * (-len / 2f + 0.6f + i * (len - 1.2f) / 3f);
                k.Cylinder(yellowPipe, p - axis * 0.08f, p + axis * 0.08f, r + 0.08f, 20);
            }
            k.Box(steel, c + Vector3.up * 0.35f - axis * (len / 2f) - side * 1.3f, c + Vector3.up * 1.0f + axis * (len / 2f) + side * 1.3f);
            // janelas da fornalha (laranja) num lado
            for (int i = 0; i < 3; i++)
            {
                var p = c + Vector3.up * cy + side * (r + 0.02f) + axis * (-1.5f + i * 1.5f);
                k.Box(orangeGlow, p - axis * 0.5f - Vector3.up * 0.2f, p + axis * 0.5f + Vector3.up * 0.2f + side * 0.02f);
            }
            k.Point(c + Vector3.up * cy + side * (r + 1.0f), new Color(1f, 0.45f, 0.1f), 60f, 6f, false);
            // cano saindo de cima e subindo
            var top = c + Vector3.up * (cy + r) + axis * 1.5f;
            k.Cylinder(rusty, top, top + Vector3.up * 5f, 0.35f, 12);
            k.Collider(lo, hi + Vector3.up * (cy + r));
            return true;
        }

        /// <summary>Torre de distribuição com luzes vermelhas e plataforma de manutenção com escada de mão.</summary>
        private bool PowerNode(FacilityKit k, Vector3 c)
        {
            const float h = 7f, pw = 1.7f, py = 3.2f, o = pw + 1.3f;
            if (!Claim(c - V(o + 0.5f, 0f, o + 1.8f), c + V(o + 0.5f, 0f, pw + 0.5f)))
            {
                return false;
            }
            k.Solid(steel, c + V(-pw, 0f, -pw), c + V(pw, h, pw));
            for (int i = 0; i < 5; i++)
            {
                k.Box(redRing, c + V(-pw - 0.01f, 3.9f + i * 0.45f, -0.7f), c + V(-pw, 4.05f + i * 0.45f, 0.7f));
                k.Box(redRing, c + V(pw, 3.9f + i * 0.45f, -0.7f), c + V(pw + 0.01f, 4.05f + i * 0.45f, 0.7f));
            }
            k.Point(c + V(0f, 4.6f, -pw - 0.8f), Red, 60f, 7f, false);
            for (int i = 0; i < 6; i++)
            {
                float a = i / 6f * Mathf.PI * 2f;
                k.Cylinder(rubber, c + V(Mathf.Cos(a) * 0.9f, h, Mathf.Sin(a) * 0.9f), c + V(Mathf.Cos(a) * 1.2f, h + 4f, Mathf.Sin(a) * 1.2f), 0.06f, 6);
            }
            // plataforma de manutenção na frente (-z), com corrimão (vão onde a escada chega) e a escada de mão de verdade
            Walkway(k, c.x - o, c.x + o, c.z - o, c.z - pw, py);
            Railing(k, c + V(-o, py, -o), c + V(o - 1.25f, py, -o));
            Railing(k, c + V(-o, py, -o), c + V(-o, py, -pw));
            Railing(k, c + V(o, py, -o + 0.05f), c + V(o, py, -pw));
            float lx = o - 0.65f;
            Ladder(k, c + V(lx, 0f, -o), Vector3.back, py, c + V(lx, py, -o + 0.65f));
            return true;
        }

        /// <summary>Respiro no chão soltando vapor devagar (sem pisca nada).</summary>
        private void Steam(FacilityKit k, Vector3 floor)
        {
            k.Box(steel, floor + V(-0.5f, 0f, -0.5f), floor + V(0.5f, 0.14f, 0.5f));
            k.Box(black, floor + V(-0.4f, 0.141f, -0.4f), floor + V(0.4f, 0.145f, 0.4f), Faces.PY);
            var ps = DrillFx.Dust(k.Root, k.Root.TransformPoint(floor + V(0f, 0.15f, 0f)), Vector3.up);
            var main = ps.main;
            main.startColor = new Color(0.85f, 0.85f, 0.85f, 0.28f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.6f, 1.3f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.6f, 1.4f);
            main.startLifetime = new ParticleSystem.MinMaxCurve(2f, 3.5f);
            var shape = ps.shape;
            shape.radius = 0.25f;
            shape.angle = 12f;
            var em = ps.emission;
            em.rateOverTime = 6f;
        }

        // ------------------------------------------------------------------ portão do chefe

        private void BuildBossGate(FacilityKit k, DepthsNode n, float half, float height, Random rng)
        {
            int entry = Enumerable.Range(0, 4).First(d => n.Open[d]);
            int gate = (entry + 2) % 4;
            Shell(k, n, half, height, darkConcrete, sealedDoors: false);
            var inward = -DirVec(gate);
            // portão blindado enorme na parede do fundo
            const float gw = 3.8f, gh = 8f;
            k.Solid(steel, S(gate, -gw - 0.8f, 0f, half - 0.5f), S(gate, -gw, gh + 0.8f, half));
            k.Solid(steel, S(gate, gw, 0f, half - 0.5f), S(gate, gw + 0.8f, gh + 0.8f, half));
            k.Solid(steel, S(gate, -gw - 0.8f, gh, half - 0.5f), S(gate, gw + 0.8f, gh + 0.8f, half));
            k.Solid(door, S(gate, -gw, 0f, half - 0.35f), S(gate, -0.03f, gh, half - 0.1f));
            k.Solid(door, S(gate, 0.03f, 0f, half - 0.35f), S(gate, gw, gh, half - 0.1f));
            for (int i = 0; i < 4; i++)
            {
                float y = 0.8f + i * 1.9f;
                k.Box(hazard, S(gate, -gw, y, half - 0.38f), S(gate, gw, y + 0.45f, half - 0.35f));
            }
            k.Box(steel, S(gate, -0.4f, 0f, half - 0.42f), S(gate, 0.4f, gh, half - 0.35f));
            k.Label("Q-0", S(gate, 0f, gh + 0.4f, half - 0.505f), inward, 2.2f, Yellow, 811);
            RedLamp(k, S(gate, -gw - 1.6f, gh - 1f, half), inward);
            RedLamp(k, S(gate, gw + 1.6f, gh - 1f, half), inward);
            k.Point(S(gate, 0f, gh - 1f, half - 2.5f), Red, 120f, 16f, false);
            // marcas: arranhões fundos no aço (riscos pretos) e destroços no chão
            for (int i = 0; i < 9; i++)
            {
                float u = (float)(rng.NextDouble() * 2 - 1) * (gw - 0.4f);
                float y = 1f + (float)rng.NextDouble() * 5f;
                var a = S(gate, u, y, half - 0.355f);
                var b = S(gate, u + 0.3f, y + 1.2f + (float)rng.NextDouble(), half - 0.355f);
                k.Beam(black, a, b, 0.05f);
            }
            for (int i = 0; i < 7; i++)
            {
                var c = S(gate, (float)(rng.NextDouble() * 2 - 1) * (half - 2f), 0.08f, half - 1.5f - (float)rng.NextDouble() * 5f);
                k.RotBox(corrugated, c, Quaternion.Euler((float)rng.NextDouble() * 20f, (float)rng.NextDouble() * 180f, (float)rng.NextDouble() * 20f), V(0.5f + (float)rng.NextDouble(), 0.08f, 0.4f + (float)rng.NextDouble() * 0.6f));
            }
            Fixture(k, V(0f, height - 2.5f, 0f), height, alongX: gate % 2 == 1);
            Fill(k, V(0f, height - 3.5f, 0f), 22f);
            var rumble = DrillFx.Source(k.Root, k.Root.TransformPoint(S(gate, 0f, 3f, half)), 35f, true);
            DrillFx.Loop(rumble, DrillFx.FirstClip("BurrowingRumble", "BigMachineRoom1", "GhostDeviceHum"), 0.55f, 0.45f);
            ScanNode.Create(k.Root, S(gate, 0f, 3f, half - 1.5f), "Blast door Q-0", "Something is breathing behind it", ScanNode.Danger, 1, 35);
        }
    }
}

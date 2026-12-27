using System.Linq;
using BowserMod.World;
using UnityEngine;
using Faces = BowserMod.Company.FacilityKit.Faces;
using Random = System.Random;

namespace BowserMod.Company
{
    /// <summary>
    /// As dez salas das referências 8-17 (tools/company/refs, "Imagem do ChatGPT ... -1..-10"): laboratório de testes
    /// humanos, laboratório de amostras/quarentena, enfermaria cirúrgica, arquivo, bloco de detenção, suíte de observação,
    /// criogenia, incineração, controle do reator e alojamento abandonado. Cada uma usa a casca comum (Shell), monta as
    /// peças grandes nas paredes fechadas e põe o resto só onde couber (keepClear), como as outras.
    /// </summary>
    internal partial class DepthsManager
    {
        private bool BuildNewRoom(FacilityKit k, DepthsNode n, float half, float height, Random rng)
        {
            switch (n.Kind)
            {
                case DepthsKind.TestLab: BuildTestLab(k, n, half, height, rng); return true;
                case DepthsKind.BioLab: BuildBioLab(k, n, half, height, rng); return true;
                case DepthsKind.MedBay: BuildMedBay(k, n, half, height, rng); return true;
                case DepthsKind.Archive: BuildArchive(k, n, half, height, rng); return true;
                case DepthsKind.Detention: BuildDetention(k, n, half, height, rng); return true;
                case DepthsKind.Observation: BuildObservation(k, n, half, height, rng); return true;
                case DepthsKind.Cryo: BuildCryo(k, n, half, height, rng); return true;
                case DepthsKind.Incinerator: BuildIncinerator(k, n, half, height, rng); return true;
                case DepthsKind.Reactor: BuildReactor(k, n, half, height, rng); return true;
                case DepthsKind.Quarters: BuildQuarters(k, n, half, height, rng); return true;
                default: return BuildRefs3Room(k, n, half, height, rng);
            }
        }

        private void Lights(FacilityKit k, float half, float height, float spread = 5.5f)
        {
            foreach (var (x, z) in new[] { (-spread, -spread), (spread, -spread), (-spread, spread), (spread, spread) })
            {
                Fixture(k, V(x, height - 2.2f, z), height, alongX: false);
            }
            Fill(k, V(0f, height - 3f, 0f), half * 2.2f);
        }

        // ------------------------------------------------------------------ 1. laboratório de testes humanos

        private void BuildTestLab(FacilityKit k, DepthsNode n, float half, float height, Random rng)
        {
            Shell(k, n, half, height, concrete, sealedDoors: false);
            int back = BackSide(n);
            var inward = -DirVec(back);
            int face = (back + 2) % 4;
            // duas câmaras de teste na parede do fundo, com corrimão na frente de cada uma
            for (int i = 0; i < 2; i++)
            {
                float u = i == 0 ? -4.5f : 4.5f;
                var f = S(back, u, 0f, half - 2.4f);
                if (!Claim(f - V(1.8f, 0f, 1.8f), f + V(1.8f, 0f, 1.8f)))
                {
                    continue;
                }
                TestChamber(k, f, back, $"TEST A-0{i + 1}", 1700 + n.Index * 4 + i);
                Railing(k, S(back, u - 1.9f, 0f, half - 4.4f), S(back, u + 1.9f, 0f, half - 4.4f));
            }
            // tomógrafo, consoles de monitoramento e carrinhos
            int side = (back + 1) % 4;
            if (OffDoor(n, side, 0f, 1.5f))
            {
                Scanner(k, S(side, 0f, 0f, half - 3.2f), side);
            }
            Console(k, S(back, 0f, 0f, half - 5.5f), face, 2.7f, rng);
            Console(k, S((back + 3) % 4, -3.5f, 0f, half - 1.2f), (back + 1) % 4, 2.7f, rng);
            Cart(k, S(back, -8.5f, 0f, half - 6f));
            Cart(k, S(back, 8.5f, 0f, half - 6.5f));
            // sala de controle elevada: janela comprida no alto da parede do fundo, com telas atrás
            float y0 = 5.2f, y1 = 7.6f;
            k.Box(steel, S(back, -7f, y0 - 0.25f, half - 0.15f), S(back, 7f, y1 + 0.25f, half));
            k.Quad(obsGlass, S(back, 0f, (y0 + y1) / 2f, half - 0.16f), inward, 13.6f, y1 - y0);
            for (int m = -4; m <= 4; m++)
            {
                k.Quad(screens[(m + 8) % screens.Length], S(back, m * 1.4f, y0 + 0.45f, half - 0.165f), inward, 0.6f, 0.45f);
            }
            k.Point(S(back, 0f, (y0 + y1) / 2f, half - 1.0f), new Color(0.9f, 0.35f, 0.3f), 50f, 7f, false);
            k.Label("OBSERVATION CONTROL", S(back, 0f, y1 + 0.75f, half - 0.02f), inward, 5.5f, Ink, 1720 + n.Index);
            RedLamp(k, S(back, -8f, y0 + 1f, half), inward);
            RedLamp(k, S(back, 8f, y0 + 1f, half), inward);
            Lights(k, half, height);
            Story(k, n, half, height, rng);
            Clutter(k, n, half, rng, PaletteFor(n.Kind));
            ScanNode.Create(k.Root, V(0f, 2.4f, 0f), "Test lab", "Human trials", ScanNode.Info, 1, 25);
        }

        /// <summary>Câmara de teste (cápsula de vidro com um funcionário sentado lá dentro), de frente para longe de d.</summary>
        private void TestChamber(FacilityKit k, Vector3 f, int back, string label, int seed)
        {
            var inward = -DirVec(back);
            k.Solid(steel, f - V(1.3f, 0f, 1.3f), f + V(1.3f, 0.5f, 1.3f));
            k.Box(hazard, f - V(1.31f, 0f, 1.31f), f + V(1.31f, 0.12f, 1.31f));
            // tubo de vidro de verdade (só os reflexos e os aros aparecem) com o funcionário preso em pé lá dentro
            float tubeTop = Mathf.Max(3.3f, 0.53f + BodyHeight() + 0.25f);
            for (int i = 0; i < 20; i++)
            {
                float a = i * Mathf.PI * 2f / 20f;
                var dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                float facing = Vector3.Dot(dir, inward);
                if (facing > 0.55f && i % 3 != 0)
                {
                    // reflexos verticais finos no lado da frente
                    k.Box(glassSheen, f + dir * 0.99f + V(-0.012f, 0.7f, -0.012f), f + dir * 0.99f + V(0.012f, tubeTop - 0.2f, 0.012f));
                }
            }
            foreach (float y in new[] { 0.5f, tubeTop })
            {
                k.Cylinder(steel, f + Vector3.up * y, f + Vector3.up * (y + 0.1f), 1.04f, 20, caps: false);
            }
            k.Cylinder(black, f + Vector3.up * 0.5f, f + Vector3.up * 0.52f, 0.98f, 20, caps: true);
            // encosto com as travas (peito, cintura, tornozelos) e o grampo da cabeça
            var prot = Quaternion.LookRotation(inward);
            k.RotBox(steel, f - inward * 0.45f + Vector3.up * 1.56f, prot, V(0.64f, 2.08f, 0.06f));
            FrozenBody(k, f + Vector3.up * 0.53f - inward * 0.12f, prot, frozen: false);
            foreach (float y in new[] { 0.75f, 1.45f, 1.95f })
            {
                k.RotBox(black, f - inward * 0.12f + Vector3.up * (y + 0.5f), prot, V(0.66f, 0.08f, 0.4f));
            }
            k.RotBox(steel, f - inward * 0.22f + Vector3.up * 2.4f, prot, V(0.34f, 0.07f, 0.45f));
            foreach (var (x, z) in new[] { (-1f, -1f), (1f, -1f), (-1f, 1f), (1f, 1f) })
            {
                k.Box(steel, f + V(x * 1.05f - 0.1f, 0.5f, z * 1.05f - 0.1f), f + V(x * 1.05f + 0.1f, 3.4f, z * 1.05f + 0.1f));
            }
            k.Solid(steel, f - V(1.3f, -3.4f, 1.3f), f + V(1.3f, 4.5f, 1.3f));
            k.Box(hazard, f + inward * 1.31f + V(-1.2f, 4.2f, -1.2f) + Vector3.Scale(inward, V(0f, 0f, 0f)), f + inward * 1.3f + V(1.2f, 4.45f, 1.2f));
            k.Label(label, f + inward * 1.32f + Vector3.up * 3.85f, inward, 1.6f, Ink, seed);
            k.Point(f + Vector3.up * 3.1f, new Color(0.9f, 0.95f, 1f), 60f, 4f, false);
            k.Collider(f - V(1.3f, 0f, 1.3f), f + V(1.3f, 4.5f, 1.3f));
        }

        /// <summary>Tomógrafo: o anel grande com a maca saindo dele (de frente para longe da parede d).</summary>
        private void Scanner(FacilityKit k, Vector3 c, int d)
        {
            var inward = -DirVec(d);
            if (!Claim(c - V(2f, 0f, 2f) + inward * 0f, c + V(2f, 0f, 2f) + inward * 2.6f))
            {
                return;
            }
            var center = c + Vector3.up * 1.6f;
            k.Cylinder(ceramic, center - inward * 0.5f, center + inward * 0.5f, 1.45f, 24, caps: true);
            k.Cylinder(black, center - inward * 0.52f, center + inward * 0.52f, 0.7f, 20, caps: true);
            k.Cylinder(screenTeal, center + inward * 0.505f, center + inward * 0.51f, 0.9f, 20);
            k.Box(ceramic, c - V(1.2f, 0f, 1.2f) * 0.5f - inward * 0.6f, c + V(1.2f, 0f, 1.2f) * 0.5f + inward * 0.6f + Vector3.up * 0.25f);
            // maca
            var b0 = c + inward * 0.3f;
            var b1 = c + inward * 3.1f;
            var side = Vector3.Cross(Vector3.up, inward) * 0.42f;
            k.Box(steel, Vector3.Min(b0 - side, b1 + side) + Vector3.up * 0.95f, Vector3.Max(b0 - side, b1 + side) + Vector3.up * 1.12f);
            k.Box(ceramic, Vector3.Min(b0 - side * 0.9f, b1 + side * 0.9f) + Vector3.up * 1.12f, Vector3.Max(b0 - side * 0.9f, b1 + side * 0.9f) + Vector3.up * 1.22f);
            k.Box(steel, b1 - side * 0.5f + V(-0.1f, 0f, -0.1f), b1 + side * 0.5f + V(0.1f, 0.95f, 0.1f));
            k.Collider(c - V(1.5f, 0f, 1.5f), c + V(1.5f, 3.1f, 1.5f));
            k.Collider(Vector3.Min(b0 - side, b1 + side), Vector3.Max(b0 - side, b1 + side) + Vector3.up * 1.22f);
        }

        // ------------------------------------------------------------------ 2. laboratório de amostras / quarentena

        private void BuildBioLab(FacilityKit k, DepthsNode n, float half, float height, Random rng)
        {
            Shell(k, n, half, height, concrete, sealedDoors: false);
            int back = BackSide(n);
            var inward = -DirVec(back);
            int face = (back + 2) % 4;
            // tanques de espécime na parede do fundo
            for (int i = 0; i < 3; i++)
            {
                Tank(k, S(back, -7f + i * 2.8f, 0f, half - 1.5f), 0.95f, 3.0f, i == 1 ? specimenGreen : specimenYellow, true, height);
            }
            Railing(k, S(back, -8.6f, 0f, half - 3.1f), S(back, -0.6f, 0f, half - 3.1f));
            HazmatLocker(k, n, (back + 1) % 4, half, half - 2.5f);
            Sign(k, S(back, 3.5f, 3.4f, half - 0.02f), inward, signBio, 1.2f);
            k.Label("RESTRICTED RESEARCH", S(back, 3.5f, 2.5f, half - 0.02f), inward, 2.6f, Yellow, 1730 + n.Index);
            // bancadas de análise (microscópio, monitor) e a cabine de luvas
            for (int i = 0; i < 2; i++)
            {
                var c = S(back, 5.5f + i * 3.2f, 0f, half - 4.5f);
                if (Desk(k, c, face, 2.6f))
                {
                    var top = c + Vector3.up * 1.02f;
                    Microscope(k, top + Vector3.Cross(Vector3.up, DirVec(face)) * 0.6f);
                    Crt(k, top - Vector3.Cross(Vector3.up, DirVec(face)) * 0.4f, face, screens[i % screens.Length]);
                    Chair(k, c + DirVec(face) * 1.0f, Quaternion.LookRotation(-DirVec(face)).eulerAngles.y);
                }
            }
            int side = (back + 1) % 4;
            GloveBox(k, n, side, half, -4.5f);
            // partição da quarentena num canto (painéis foscos) e prateleiras
            int other = (back + 3) % 4;
            var qa = S(other, 3.5f, 0f, half - 0.4f);
            var qb = S(other, 9.5f, 0f, half - 5.8f);
            if (Enclosure(k, Vector3.Min(qa, qb), Vector3.Max(qa, qb), 3.6f, face, "QUARANTINE", 1740 + n.Index, frosted))
            {
                Sign(k, (qa + qb) / 2f + Vector3.up * 2.0f + DirVec(face) * (Mathf.Abs(Vector3.Dot(qb - qa, DirVec(face))) / 2f + 0.01f), DirVec(face), signBio, 0.7f);
            }
            Lockers(k, n, other, half, -9.5f, 5, crate);
            // chuveiro de descontaminação na primeira passagem
            for (int d = 0; d < 4; d++)
            {
                if (n.Open[d])
                {
                    DeconArch(k, d, half, 1750 + n.Index, n.DoorU[d]);
                    break;
                }
            }
            Lights(k, half, height);
            Story(k, n, half, height, rng);
            Clutter(k, n, half, rng, PaletteFor(n.Kind));
            ScanNode.Create(k.Root, V(0f, 2.4f, 0f), "Bio-sample lab", "Quarantine analysis", ScanNode.Danger, 1, 25);
        }

        private void Microscope(FacilityKit k, Vector3 top)
        {
            k.Box(ceramic, top + V(-0.15f, 0f, -0.2f), top + V(0.15f, 0.06f, 0.2f));
            k.Box(ceramic, top + V(-0.04f, 0.06f, 0.1f), top + V(0.04f, 0.5f, 0.18f));
            k.Cylinder(black, top + V(0f, 0.32f, 0.05f), top + V(0f, 0.55f, -0.08f), 0.04f, 8, caps: true);
            k.Box(steel, top + V(-0.1f, 0.18f, -0.1f), top + V(0.1f, 0.2f, 0.1f));
        }

        /// <summary>Cabine de luvas (vidro inclinado, dois buracos de luva) na parede do lado d.</summary>
        private bool GloveBox(FacilityKit k, DepthsNode n, int d, float half, float u)
        {
            half = Wd(d, half);
            if (!OffDoor(n, d, u, 1.2f) || !Claim(S(d, u - 1.2f, 0f, half - 2.4f), S(d, u + 1.2f, 0f, half)))
            {
                return false;
            }
            var inward = -DirVec(d);
            k.Solid(ceramic, S(d, u - 1.0f, 0f, half - 1.2f), S(d, u + 1.0f, 1.0f, half));
            k.Solid(ceramic, S(d, u - 1.0f, 1.0f, half - 0.5f), S(d, u + 1.0f, 2.3f, half));
            var glassC = S(d, u, 1.6f, half - 0.85f);
            k.RotBox(obsGlass, glassC, Quaternion.LookRotation(inward) * Quaternion.Euler(-28f, 0f, 0f), V(1.9f, 1.25f, 0.04f));
            foreach (float du in new[] { -0.4f, 0.4f })
            {
                k.Cylinder(black, S(d, u + du, 1.35f, half - 1.15f), S(d, u + du, 1.4f, half - 1.22f), 0.14f, 12, caps: true);
            }
            Sign(k, S(d, u, 2.05f, half - 0.51f), inward, signBio, 0.35f);
            k.Collider(S(d, u - 1.0f, 1.0f, half - 1.2f), S(d, u + 1.0f, 2.3f, half));
            return true;
        }

        /// <summary>Arco do chuveiro de descontaminação logo depois de uma passagem (tubos de luz nos montantes).</summary>
        private void DeconArch(FacilityKit k, int d, float half, int seed, float du)
        {
            half = Wd(d, half);
            // tudo deslocado para onde a porta está nesta parede
            Vector3 S(int dd, float u, float y, float v) => DepthsManager.S(dd, u + du, y, v);
            var inward = -DirVec(d);
            float v0 = half - 2.6f, v1 = half - 0.4f;
            Keep(S(d, -DoorHalf - 0.7f, 0f, v0 - 1.5f), S(d, DoorHalf + 0.7f, 0f, half));
            foreach (float s in new[] { -1f, 1f })
            {
                k.Solid(steel, S(d, s * (DoorHalf + 0.6f), 0f, v0), S(d, s * (DoorHalf + 0.25f), 4.0f, v1));
                k.Box(tube, S(d, s * (DoorHalf + 0.25f), 0.6f, v0 + 0.4f), S(d, s * (DoorHalf + 0.23f), 3.2f, v1 - 0.4f));
                k.Box(hazard, S(d, s * (DoorHalf + 0.6f), 0f, v0 - 0.01f), S(d, s * (DoorHalf + 0.25f), 1.2f, v0));
            }
            k.Solid(steel, S(d, -DoorHalf - 0.6f, 4.0f, v0), S(d, DoorHalf + 0.6f, 4.5f, v1));
            for (int i = 0; i < 4; i++)
            {
                k.Cylinder(steel, S(d, -1.2f + i * 0.8f, 4.0f, (v0 + v1) / 2f), S(d, -1.2f + i * 0.8f, 3.85f, (v0 + v1) / 2f), 0.12f, 10, caps: true);
            }
            k.Box(steel, S(d, -1.6f, 4.5f, v0 - 0.02f), S(d, 1.6f, 5.05f, v0));
            k.Label("DECONTAMINATION", S(d, 0f, 4.78f, v0 - 0.025f), inward, 3.0f, Ink, seed);
            k.Point(S(d, 0f, 3.4f, (v0 + v1) / 2f), new Color(0.75f, 0.95f, 1f), 70f, 5f, false);
            // grade de ralo no chão embaixo dos chuveiros
            k.Box(black, S(d, -1.4f, 0f, v0 + 0.3f), S(d, 1.4f, 0.012f, v1 - 0.3f), Faces.PY);
        }

        // ------------------------------------------------------------------ 3. enfermaria cirúrgica

        private void BuildMedBay(FacilityKit k, DepthsNode n, float half, float height, Random rng)
        {
            Shell(k, n, half, height, concrete, sealedDoors: false);
            int back = BackSide(n);
            var inward = -DirVec(back);
            int face = (back + 2) % 4;
            // duas mesas de cirurgia com as luzes cirúrgicas em cima e cortinas entre elas
            for (int i = 0; i < 2; i++)
            {
                var c = S(back, i == 0 ? -3.5f : 3.5f, 0f, 1.5f);
                if (OperatingTable(k, c, back))
                {
                    SurgicalLight(k, c, height);
                    Cart(k, c + Vector3.Cross(Vector3.up, DirVec(back)) * 1.6f);
                    VitalsMonitor(k, c - Vector3.Cross(Vector3.up, DirVec(back)) * 1.5f);
                }
            }
            Curtain(k, S(back, 0f, 0f, -1.5f), S(back, 0f, 0f, 4.5f), height);
            // tomógrafo e geladeiras de remédio
            int side = (back + 1) % 4;
            if (OffDoor(n, side, 3f, 1.5f))
            {
                Scanner(k, S(side, 3f, 0f, half - 3.2f), side);
            }
            for (int i = 0; i < 2; i++)
            {
                MedCooler(k, back, half, -9f + i * 1.4f);
            }
            Ship(k, "Cupboard", S(back, -5.5f, 0f, half - 0.6f), face);
            // posto de enfermagem atrás de vidro, num canto
            int other = (back + 3) % 4;
            var na = S(other, 4f, 0f, half - 0.4f);
            var nb = S(other, 9.5f, 0f, half - 4.8f);
            if (Enclosure(k, Vector3.Min(na, nb), Vector3.Max(na, nb), 3.5f, face, "NURSE STATION", 1760 + n.Index, steel))
            {
                var saved = keepClear.ToArray();
                keepClear.Clear();
                var dc = (na + nb) / 2f - DirVec(face) * 0.6f;
                if (Desk(k, dc, face, 2.6f))
                {
                    var r = Vector3.Cross(Vector3.up, DirVec(face));
                    Crt(k, dc + Vector3.up * 1.02f - r * 0.5f, face, screens[0]);
                    Crt(k, dc + Vector3.up * 1.02f + r * 0.4f, face, cctvA);
                    DeskLamp(k, dc + Vector3.up * 1.02f + r * 1.0f, face);
                    Chair(k, dc + DirVec(face) * 1.0f, Quaternion.LookRotation(-DirVec(face)).eulerAngles.y);
                }
                keepClear.Clear();
                keepClear.AddRange(saved);
            }
            Sign(k, S(back, 0f, 5.2f, half - 0.02f), inward, signCross, 1.4f);
            k.Label("MEDICAL BAY", S(back, 0f, 4.1f, half - 0.02f), inward, 3.6f, Ink, 1765 + n.Index);
            Lights(k, half, height);
            Story(k, n, half, height, rng);
            Clutter(k, n, half, rng, PaletteFor(n.Kind));
            ScanNode.Create(k.Root, V(0f, 2.4f, 0f), "Medical bay", "Surgical prep", ScanNode.Info, 1, 25);
        }

        private bool OperatingTable(FacilityKit k, Vector3 c, int d)
        {
            var along = DirVec(d);
            var side = Vector3.Cross(Vector3.up, along);
            if (!Claim(c - along * 1.6f - side * 1.2f, c + along * 1.6f + side * 1.2f))
            {
                return false;
            }
            k.Cylinder(steel, c, c + Vector3.up * 0.08f, 0.45f, 14, caps: true);
            k.Box(steel, c + V(-0.18f, 0f, -0.18f), c + V(0.18f, 0.85f, 0.18f));
            var a = c - along * 1.1f - side * 0.42f + Vector3.up * 0.85f;
            var b = c + along * 1.1f + side * 0.42f + Vector3.up * 1.0f;
            k.Box(steel, Vector3.Min(a, b), Vector3.Max(a, b));
            k.Box(black, Vector3.Min(a, b) + Vector3.up * 0.15f + Vector3.Scale(V(0.03f, 0f, 0.03f), Vector3.one), Vector3.Max(a, b) + Vector3.up * 0.1f);
            k.Collider(Vector3.Min(a, b) - Vector3.up * 0.85f, Vector3.Max(a, b) + Vector3.up * 0.1f);
            return true;
        }

        private void SurgicalLight(FacilityKit k, Vector3 c, float height)
        {
            var top = c + Vector3.up * height;
            var hub = c + Vector3.up * (height - 1.6f) + V(0.6f, 0f, 0f);
            var head = c + Vector3.up * 2.9f;
            k.Cylinder(steel, top, top + Vector3.down * 0.3f, 0.15f, 10, caps: true);
            k.Beam(steel, top + Vector3.down * 0.3f, hub, 0.09f);
            k.Beam(steel, hub, head + Vector3.up * 0.25f, 0.08f);
            k.Cylinder(ceramic, head + Vector3.up * 0.25f, head, 0.7f, 20, caps: true);
            for (int i = 0; i < 4; i++)
            {
                float a = i * Mathf.PI / 2f + Mathf.PI / 4f;
                var p = head + V(Mathf.Cos(a), 0f, Mathf.Sin(a)) * 0.35f;
                k.Cylinder(tube, p, p + Vector3.down * 0.02f, 0.12f, 10, caps: true);
            }
            k.Spot(head + Vector3.down * 0.1f, Vector3.down, new Color(1f, 0.97f, 0.9f), 700f, 6f, 70f, false);
        }

        private void VitalsMonitor(FacilityKit k, Vector3 c)
        {
            k.Cylinder(steel, c, c + Vector3.up * 0.05f, 0.3f, 10, caps: true);
            k.Cylinder(steel, c, c + Vector3.up * 1.6f, 0.03f, 6);
            k.Box(ceramic, c + V(-0.25f, 1.5f, -0.08f), c + V(0.25f, 1.85f, 0.08f));
            k.Quad(screenTeal, c + V(0f, 1.675f, 0.082f), Vector3.forward, 0.42f, 0.28f);
            k.Quad(screenTeal, c + V(0f, 1.675f, -0.082f), Vector3.back, 0.42f, 0.28f);
            k.Collider(c - V(0.3f, 0f, 0.3f), c + V(0.3f, 1.85f, 0.3f));
        }

        /// <summary>Cortina hospitalar num trilho do teto, de a até b (aberta em parte).</summary>
        private void Curtain(FacilityKit k, Vector3 a, Vector3 b, float height)
        {
            float rail = 3.4f;
            k.Beam(steel, a + Vector3.up * rail, b + Vector3.up * rail, 0.05f);
            foreach (var p in new[] { a, b })
            {
                k.Beam(steel, p + Vector3.up * rail, p + Vector3.up * height, 0.03f);
            }
            var dir = (b - a);
            int folds = Mathf.CeilToInt(dir.magnitude * 0.6f / 0.35f);
            var side = Vector3.Cross(Vector3.up, dir.normalized);
            for (int i = 0; i < folds; i++)
            {
                var p = a + dir.normalized * (i * 0.35f + 0.2f);
                k.RotBox(curtainCloth, p + Vector3.up * (rail / 2f + 0.15f) + side * ((i % 2) * 0.08f - 0.04f), Quaternion.LookRotation(dir.normalized) * Quaternion.Euler(0f, i % 2 == 0 ? 25f : -25f, 0f), V(0.02f, rail - 0.3f, 0.4f));
            }
        }

        /// <summary>Geladeira de remédios com porta de vidro iluminada, encostada na parede d.</summary>
        private bool MedCooler(FacilityKit k, int d, float half, float u)
        {
            half = Wd(d, half);
            if (!Claim(S(d, u - 0.75f, 0f, half - 1.8f), S(d, u + 0.75f, 0f, half)))
            {
                return false;
            }
            var inward = -DirVec(d);
            k.Solid(ceramic, S(d, u - 0.65f, 0f, half - 0.85f), S(d, u + 0.65f, 2.4f, half));
            k.Quad(cooler, S(d, u, 1.3f, half - 0.855f), inward, 1.1f, 1.9f);
            k.Box(steel, S(d, u + 0.45f, 0.9f, half - 0.92f), S(d, u + 0.5f, 1.6f, half - 0.86f));
            k.Point(S(d, u, 1.3f, half - 1.3f), new Color(0.75f, 0.9f, 1f), 20f, 3f, false);
            return true;
        }

        // ------------------------------------------------------------------ 4. arquivo / cofre

        private void BuildArchive(FacilityKit k, DepthsNode n, float half, float height, Random rng)
        {
            Shell(k, n, half, height, darkConcrete, sealedDoors: false);
            int back = BackSide(n);
            var inward = -DirVec(back);
            int face = (back + 2) % 4;
            // cofre: na parede do fundo se couber, senão em outro ponto/parede
            bool vault = false;
            foreach (int d in SidesClosedFirst(n))
            {
                foreach (float u in WallOffsets)
                {
                    if (!vault && OffDoor(n, d, u, 3.4f) && Fits(S(d, u - 3.2f, 0f, half - 3f), S(d, u + 3.2f, 0f, half)))
                    {
                        VaultDoor(k, d, half, u, 1770 + n.Index);
                        vault = true;
                    }
                }
            }
            // corredores de estantes perpendiculares à parede do fundo, dos dois lados do meio
            foreach (float s in new[] { -1f, 1f })
            {
                for (int i = 0; i < 3; i++)
                {
                    float u = s * (4.6f + i * 2.6f);
                    ArchiveShelf(k, S(back, u, 0f, half - 4.5f), S(back, u, 0f, half - 11.5f), 3.4f);
                }
            }
            // balcão do arquivista com luminária e CRT, cadeira
            var dc = S(back, 0f, 0f, -half + 5.5f);
            if (Desk(k, dc, back, 2.4f))
            {
                var top = dc + Vector3.up * 1.02f;
                DeskLamp(k, top + Vector3.Cross(Vector3.up, DirVec(back)) * 0.8f, back);
                Crt(k, top, back, screens[4 % screens.Length]);
                Chair(k, dc + DirVec(back) * -1.0f, Quaternion.LookRotation(DirVec(back)).eulerAngles.y);
            }
            // máquinas de fita, racks de servidor, arquivos de gaveta, armários de evidência, caixas
            int side = (back + 1) % 4, other = (back + 3) % 4;
            for (int i = 0; i < 2; i++)
            {
                TapeMachine(k, n, side, half, -8f + i * 1.5f);
            }
            WallVanilla(k, "ServerRack" + (1 + rng.Next(5)), "ServerRacksAndOutlets", side, half, 8f, 3.2f);
            Lockers(k, n, other, half, -10f, 6, crate);
            Ship(k, "File Cabinet", S(other, 6.5f, 0f, half - 0.7f), (other + 2) % 4);
            Ship(k, "File Cabinet", S(other, 7.6f, 0f, half - 0.7f), (other + 2) % 4);
            for (int i = 0; i < 3; i++)
            {
                CrateStack(k, S(face, -9f + i * 2.2f, 0f, half - 1.5f), rng);
            }
            // mapas feitos à mão: forro rebaixado de escritório (com as luzes dele); a estrutura fica escondida em cima
            if (layout != null && layout.Variation != 0)
            {
                OfficeCeiling(k, n, ArchiveOfficeY, height, rng);
            }
            else
            {
                Lights(k, half, height, 6f);
            }
            Story(k, n, half, height, rng);
            Clutter(k, n, half, rng, PaletteFor(n.Kind));
            ScanNode.Create(k.Root, V(0f, 2.4f, 0f), "Records archive", "Experiment records", ScanNode.Info, 1, 25);
        }

        /// <summary>Porta do cofre: disco grosso com volante de raios, moldura com faixas, painel de segurança.</summary>
        private void VaultDoor(FacilityKit k, int d, float half, float u, int seed, string label = "ARCHIVE VAULT A-SEC-4")
        {
            half = Wd(d, half);
            var inward = -DirVec(d);
            if (!Claim(S(d, u - 3.2f, 0f, half - 3f), S(d, u + 3.2f, 0f, half)))
            {
                return;
            }
            var c = S(d, u, 2.2f, half);
            k.Solid(steel, S(d, u - 2.6f, 0f, half - 0.3f), S(d, u + 2.6f, 4.6f, half));
            k.Box(hazard, S(d, u - 2.6f, 0f, half - 0.31f), S(d, u - 2.2f, 4.6f, half - 0.3f));
            k.Box(hazard, S(d, u + 2.2f, 0f, half - 0.31f), S(d, u + 2.6f, 4.6f, half - 0.3f));
            k.Cylinder(door, c - inward * 0.3f, c + inward * 0.25f, 1.85f, 32, caps: true);
            k.Cylinder(steel, c + inward * 0.25f, c + inward * 0.32f, 1.6f, 32);
            k.Cylinder(steel, c + inward * 0.25f, c + inward * 0.6f, 0.25f, 16, caps: true);
            var wheel = c + inward * 0.55f;
            k.Cylinder(steel, wheel, wheel + inward * 0.08f, 0.85f, 24);
            for (int i = 0; i < 6; i++)
            {
                float a = i * Mathf.PI / 3f;
                var t = Vector3.Cross(Vector3.up, inward);
                var dir = t * Mathf.Cos(a) + Vector3.up * Mathf.Sin(a);
                k.Beam(steel, wheel, wheel + dir * 0.85f, 0.07f);
            }
            k.Label(label, S(d, u, 5.1f, half - 0.02f), inward, 4.2f, Ink, seed);
            k.Box(steel, S(d, u + 3.0f, 1.2f, half - 0.12f), S(d, u + 3.5f, 2.0f, half));
            for (int i = 0; i < 6; i++)
            {
                k.Box(i < 2 ? ledRed : steel, S(d, u + 3.07f + (i % 3) * 0.12f, 1.75f - (i / 3) * 0.2f, half - 0.125f), S(d, u + 3.15f + (i % 3) * 0.12f, 1.83f - (i / 3) * 0.2f, half - 0.12f));
            }
            RedLamp(k, S(d, u - 3.2f, 4.2f, half), inward);
            RedLamp(k, S(d, u + 3.2f, 4.2f, half), inward);
            k.Collider(S(d, u - 1.9f, 0.3f, half - 0.6f), S(d, u + 1.9f, 4.1f, half));
        }

        /// <summary>Máquina de fita de rolo (dois carretéis, medidores), encostada na parede d.</summary>
        private bool TapeMachine(FacilityKit k, DepthsNode n, int d, float half, float u)
        {
            half = Wd(d, half);
            if (!OffDoor(n, d, u, 0.8f) || !Claim(S(d, u - 0.75f, 0f, half - 1.6f), S(d, u + 0.75f, 0f, half)))
            {
                return false;
            }
            var inward = -DirVec(d);
            k.Solid(ceramic, S(d, u - 0.65f, 0f, half - 0.75f), S(d, u + 0.65f, 2.1f, half));
            foreach (float du in new[] { -0.3f, 0.3f })
            {
                var c = S(d, u + du, 1.65f, half - 0.75f);
                k.Cylinder(black, c, c + inward * 0.06f, 0.26f, 18, caps: true);
                k.Cylinder(steel, c + inward * 0.06f, c + inward * 0.08f, 0.06f, 10, caps: true);
            }
            k.Box(steel, S(d, u - 0.5f, 0.9f, half - 0.76f), S(d, u + 0.5f, 1.25f, half - 0.75f));
            for (int i = 0; i < 4; i++)
            {
                k.Box(i % 2 == 0 ? screenGreen : ledRed, S(d, u - 0.4f + i * 0.25f, 1.05f, half - 0.765f), S(d, u - 0.3f + i * 0.25f, 1.15f, half - 0.76f));
            }
            return true;
        }

        // ------------------------------------------------------------------ 5. bloco de detenção

        private void BuildDetention(FacilityKit k, DepthsNode n, float half, float height, Random rng)
        {
            Shell(k, n, half, height, concrete, sealedDoors: false);
            int back = BackSide(n);
            var inward = -DirVec(back);
            int face = (back + 2) % 4;
            // passarela de segurança no alto da parede das celas, com escada
            const float wy = 5.4f, ww = 2.0f;
            WalkwaySide(k, back, half, ww, wy, -half, half, -half, half, half - 1.6f, 2.2f);
            // duas fileiras de portas de cela (chão e passarela) com interfone e lâmpada gaiola
            for (int tier = 0; tier < 2; tier++)
            {
                float y = tier == 0 ? 0f : wy;
                for (int i = 0; i < 6; i++)
                {
                    float u = -half + 2.2f + i * 3.4f;
                    if (u > half - 3.5f)
                    {
                        break;
                    }
                    if (tier == 0 && !Claim(S(back, u - 1.0f, 0f, half - 1.4f), S(back, u + 1.0f, 0f, half)))
                    {
                        continue;
                    }
                    FlatCellDoor(k, back, half, u, y, $"C-{tier * 6 + i + 1:00}", 1780 + n.Index * 16 + tier * 8 + i);
                }
            }
            // mesa de segurança com monitores de câmera, luminária, cadeira
            var dc = S(back, 0f, 0f, half - 8f);
            if (Desk(k, dc, back, 2.8f))
            {
                var top = dc + Vector3.up * 1.02f;
                var r = Vector3.Cross(Vector3.up, DirVec(back));
                Crt(k, top - r * 0.6f, (back + 2) % 4 == face ? face : face, cctvA);
                Crt(k, top + r * 0.1f, face, cctvB);
                DeskLamp(k, top + r * 0.9f, face);
                Chair(k, dc + DirVec(face) * 1.0f, Quaternion.LookRotation(-DirVec(face)).eulerAngles.y);
            }
            // sala de contenção com a cadeira de contenção (a cadeira elétrica do jogo) atrás de uma janela
            int other = (back + 3) % 4;
            var ra = S(other, 3.5f, 0f, half - 0.4f);
            var rb = S(other, 9.0f, 0f, half - 5.0f);
            if (Enclosure(k, Vector3.Min(ra, rb), Vector3.Max(ra, rb), 3.4f, face, "R-01", 1800 + n.Index, steel))
            {
                var saved = keepClear.ToArray();
                keepClear.Clear();
                Ship(k, "Electric chair", (ra + rb) / 2f + DirVec(other) * 0.6f, face, 0f, 0f);
                keepClear.Clear();
                keepClear.AddRange(saved);
            }
            // bancos chumbados na parede da frente
            for (int i = 0; i < 2; i++)
            {
                Bench(k, n, face, half, -6f + i * 4f);
            }
            CameraDome(k, S(face, 0f, height, half - 2f));
            Speaker(k, S((back + 1) % 4, 0f, 3.2f, half), DirVec((back + 3) % 4));
            Fill(k, V(0f, height - 3f, 0f), half * 2.2f);
            for (int i = 0; i < 2; i++)
            {
                Fixture(k, S(back, -4f + i * 8f, height - 2.2f, 0f), height, alongX: back % 2 == 1);
            }
            Story(k, n, half, height, rng);
            Clutter(k, n, half, rng, PaletteFor(n.Kind));
            ScanNode.Create(k.Root, V(0f, 2.4f, 0f), "Detention block", "Employee holding cells", ScanNode.Info, 1, 25);
        }

        /// <summary>Porta de cela encostada na parede (sem vão): folha de aço, visor, número, interfone e lâmpada gaiola.</summary>
        private void FlatCellDoor(FacilityKit k, int d, float half, float u, float y, string label, int seed)
        {
            half = Wd(d, half);
            var inward = -DirVec(d);
            const float hw = CellDoorHalf, h = CellDoorTop;
            k.Box(steel, S(d, u - hw - 0.15f, y, half - 0.12f), S(d, u + hw + 0.15f, y + h + 0.15f, half));
            k.Box(door, S(d, u - hw, y, half - 0.2f), S(d, u + hw, y + h, half - 0.12f));
            k.Box(black, S(d, u - 0.45f, y + 1.9f, half - 0.205f), S(d, u + 0.45f, y + 2.15f, half - 0.2f));
            k.Box(steel, S(d, u - 0.5f, y + 0.3f, half - 0.21f), S(d, u + 0.5f, y + 0.55f, half - 0.2f));
            k.Label(label, S(d, u, y + 2.7f, half - 0.205f), inward, 0.9f, Red, seed, wear: 0.1f);
            k.Box(steel, S(d, u + hw + 0.35f, y + 1.3f, half - 0.12f), S(d, u + hw + 0.75f, y + 1.85f, half));
            k.Box(ledRed, S(d, u + hw + 0.5f, y + 1.4f, half - 0.125f), S(d, u + hw + 0.6f, y + 1.5f, half - 0.12f));
            var lamp = S(d, u, y + h + 0.45f, half);
            k.Box(steel, lamp - inward * 0f + V(-0.18f, -0.12f, -0.18f) + inward * 0.0f, lamp + V(0.18f, 0.12f, 0.18f) - inward * 0f);
            k.Box(tube, lamp + inward * 0.18f + V(-0.12f, -0.07f, -0.12f), lamp + inward * 0.22f + V(0.12f, 0.07f, 0.12f));
            k.Point(lamp + inward * 0.6f, new Color(1f, 0.85f, 0.6f), 25f, 3.5f, false);
        }

        private bool Bench(FacilityKit k, DepthsNode n, int d, float half, float u)
        {
            half = Wd(d, half);
            if (!OffDoor(n, d, u, 1.1f) || !Claim(S(d, u - 1.1f, 0f, half - 1.2f), S(d, u + 1.1f, 0f, half)))
            {
                return false;
            }
            k.Solid(steel, S(d, u - 1.0f, 0.55f, half - 0.6f), S(d, u + 1.0f, 0.65f, half - 0.05f));
            foreach (float du in new[] { -0.85f, 0.85f })
            {
                k.Box(steel, S(d, u + du - 0.05f, 0f, half - 0.55f), S(d, u + du + 0.05f, 0.55f, half - 0.1f));
            }
            k.Box(steel, S(d, u - 1.0f, 0.9f, half - 0.08f), S(d, u + 1.0f, 1.2f, half));
            return true;
        }

        // ------------------------------------------------------------------ 6. suíte de observação

        private void BuildObservation(FacilityKit k, DepthsNode n, float half, float height, Random rng)
        {
            Shell(k, n, half, height, concrete, sealedDoors: false);
            int back = BackSide(n);
            int face = (back + 2) % 4;
            // duas salas de entrevista com mesa e cadeiras, janelas viradas para a sala de controle
            for (int i = 0; i < 2; i++)
            {
                float u0 = i == 0 ? -10.5f : 1.0f, u1 = i == 0 ? -1.0f : 10.5f;
                var a = S(back, u0, 0f, half - 0.4f);
                var b = S(back, u1, 0f, half - 5.6f);
                if (Enclosure(k, Vector3.Min(a, b), Vector3.Max(a, b), 3.8f, face, $"OBS-0{i + 1}", 1810 + n.Index * 2 + i, darkConcrete))
                {
                    var c = (a + b) / 2f + DirVec(back) * 0.4f;
                    var saved = keepClear.ToArray();
                    keepClear.Clear();
                    Ship(k, "Table", c, face);
                    keepClear.Clear();
                    keepClear.AddRange(saved);
                    var r = Vector3.Cross(Vector3.up, DirVec(face));
                    Chair(k, c + r * 1.3f, Quaternion.LookRotation(-r).eulerAngles.y);
                    Chair(k, c - r * 1.3f, Quaternion.LookRotation(r).eulerAngles.y, knocked: rng.NextDouble() < 0.4);
                    k.Label($"TEST-0{i + 1}", c + DirVec(back) * 2.0f + Vector3.up * 2.4f, -DirVec(back), 1.6f, Ink, 1820 + i);
                    CameraDome(k, c + Vector3.up * 3.8f);
                }
            }
            // parede de monitores CCTV num lado, mesas com terminais na frente
            int side = (back + 1) % 4;
            MonitorWall(k, n, side, half, rng);
            Console(k, S(side, 0f, 0f, half - 4.0f), (side + 2) % 4, 4.0f, rng);
            Console(k, S(face, 4f, 0f, half - 1.2f), back, 2.7f, rng);
            WallVanilla(k, "ServerRack" + (1 + rng.Next(5)), "ServerRacksAndOutlets", (back + 3) % 4, half, -6f, 3.2f);
            Speaker(k, S(face, -4f, 3.4f, half), DirVec(back));
            RedLamp(k, S(face, -6f, 4.2f, half), DirVec(back));
            CameraDome(k, V(0f, height, 0f));
            Lights(k, half, height);
            Story(k, n, half, height, rng);
            Clutter(k, n, half, rng, PaletteFor(n.Kind));
            ScanNode.Create(k.Root, V(0f, 2.4f, 0f), "Observation suite", "Subject monitoring", ScanNode.Info, 1, 25);
        }

        /// <summary>Parede de monitores de câmera (CRTs embutidos em grade de aço), no lado d.</summary>
        private void MonitorWall(FacilityKit k, DepthsNode n, int d, float half, Random rng)
        {
            half = Wd(d, half);
            const float w = 6.4f;
            if (!OffDoor(n, d, 0f, w / 2f) || !Claim(S(d, -w / 2f, 0f, half - 1.6f), S(d, w / 2f, 0f, half)))
            {
                return;
            }
            var inward = -DirVec(d);
            k.Solid(steel, S(d, -w / 2f, 0f, half - 0.6f), S(d, w / 2f, 4.2f, half));
            for (int row = 0; row < 3; row++)
            {
                for (int col = 0; col < 5; col++)
                {
                    float u = -w / 2f + 0.65f + col * 1.27f, y = 1.4f + row * 0.9f;
                    k.Box(black, S(d, u - 0.55f, y - 0.38f, half - 0.62f), S(d, u + 0.55f, y + 0.38f, half - 0.6f));
                    k.Quad((row + col) % 2 == 0 ? cctvA : cctvB, S(d, u, y, half - 0.625f), inward, 0.95f, 0.68f);
                }
            }
            k.Point(S(d, 0f, 2.4f, half - 2.0f), new Color(0.7f, 0.78f, 0.8f), 40f, 6f, false);
        }

        // ------------------------------------------------------------------ 7. criogenia

        private void BuildCryo(FacilityKit k, DepthsNode n, float half, float height, Random rng)
        {
            Shell(k, n, half, height, darkConcrete, sealedDoors: false);
            // corredor central ao longo do eixo que tem passagem (ou de frente para o fundo)
            int along = n.Open[1] || n.Open[3] ? 1 : 0;
            int sideA = (along + 1) % 4, sideB = (along + 3) % 4;
            var axis = DirVec(along);
            // fileiras de cápsulas inclinadas nas duas paredes compridas
            foreach (int side in new[] { sideA, sideB })
            {
                for (float u = -half + 1.8f; u < half - 1.4f; u += 2.25f)
                {
                    StasisPod(k, n, side, half, u, rng);
                }
            }
            // canos de refrigeração no teto ao longo do corredor
            foreach (float s in new[] { -1.4f, 0f, 1.4f })
            {
                var off = Vector3.Cross(Vector3.up, axis) * s;
                k.Cylinder(s == 0f ? ceramic : yellowPipe, -axis * half + off + Vector3.up * (height - 1.0f), axis * half + off + Vector3.up * (height - 1.0f), s == 0f ? 0.3f : 0.16f, 12);
            }
            // consoles de suporte de vida e unidades de resfriamento nas pontas fechadas
            foreach (int end in new[] { along, (along + 2) % 4 })
            {
                if (n.Open[end])
                {
                    Console(k, S(end, 5f, 0f, half - 1.2f), (end + 2) % 4, 2.7f, rng);
                    continue;
                }
                Console(k, S(end, -3.5f, 0f, half - 1.2f), (end + 2) % 4, 2.7f, rng);
                CoolingUnit(k, end, half, 3.5f);
                k.Label("CRYO STORAGE", S(end, 0f, 5.2f, half - 0.02f), -DirVec(end), 4.0f, Ink, 1830 + n.Index);
            }
            // luz fria azulada
            for (int i = 0; i < 3; i++)
            {
                var p = axis * (-half + 4f + i * (half - 4f)) + Vector3.up * (height - 2f);
                k.Spot(p, Vector3.down, new Color(0.7f, 0.85f, 1f), 900f, 20f, 140f, false);
                k.Box(tube, p + V(-0.4f, 0.2f, -0.4f), p + V(0.4f, 0.25f, 0.4f));
            }
            Fill(k, V(0f, height - 3f, 0f), half * 2.2f);
            Story(k, n, half, height, rng);
            Clutter(k, n, half, rng, PaletteFor(n.Kind));
            ScanNode.Create(k.Root, V(0f, 2.4f, 0f), "Cryostorage", "Subjects in stasis", ScanNode.Info, 1, 25);
        }

        /// <summary>
        /// Cápsula de estase de pé contra a parede d: casca de aço, fundo iluminado azul, um funcionário congelado dentro
        /// (a malha do jogo), gelo recortado na frente (dá para ver o corpo pelos buracos), alças, luz de status e número.
        /// </summary>
        private bool StasisPod(FacilityKit k, DepthsNode n, int d, float half, float u, Random rng)
        {
            half = Wd(d, half);
            const float pd = 1.15f, plinth = 0.3f;
            float ph = Mathf.Max(2.9f, BodyHeight() + 0.75f), pw = Mathf.Max(1.5f, 0.42f * BodyHeight() + 0.5f);
            if (!OffDoor(n, d, u, pw / 2f + 0.2f) || !Claim(S(d, u - pw / 2f - 0.2f, 0f, half - pd - 1.6f), S(d, u + pw / 2f + 0.2f, 0f, half)))
            {
                return false;
            }
            var inward = -DirVec(d);
            float vb = half - 0.05f, vf = half - 0.05f - pd;
            k.Solid(steel, S(d, u - pw / 2f - 0.1f, 0f, vf - 0.15f), S(d, u + pw / 2f + 0.1f, plinth, vb));
            k.Box(hazard, S(d, u - pw / 2f - 0.1f, 0f, vf - 0.16f), S(d, u + pw / 2f + 0.1f, 0.12f, vf - 0.15f));
            float y0 = plinth, y1 = plinth + ph;
            // casca: fundo, lados, teto inclinado, base
            k.Box(steel, S(d, u - pw / 2f, y0, vb - 0.1f), S(d, u + pw / 2f, y1, vb));
            k.Box(steel, S(d, u - pw / 2f, y0, vf), S(d, u - pw / 2f + 0.14f, y1, vb));
            k.Box(steel, S(d, u + pw / 2f - 0.14f, y0, vf), S(d, u + pw / 2f, y1, vb));
            k.Box(steel, S(d, u - pw / 2f, y1 - 0.35f, vf), S(d, u + pw / 2f, y1, vb));
            k.RotBox(steel, (S(d, u, y1, vf) + S(d, u, y1 + 0.35f, vb)) / 2f, Quaternion.LookRotation(inward) * Quaternion.Euler(20f, 0f, 0f), V(pw, 0.12f, pd + 0.1f));
            k.Box(steel, S(d, u - pw / 2f, y0, vf), S(d, u + pw / 2f, y0 + 0.22f, vb));
            k.Box(podInner, S(d, u - pw / 2f + 0.14f, y0 + 0.22f, vb - 0.11f), S(d, u + pw / 2f - 0.14f, y1 - 0.35f, vb - 0.1f));
            // o funcionário congelado (de frente para fora)
            FrozenBody(k, S(d, u, y0 + 0.22f, vb - 0.55f), Quaternion.LookRotation(inward), ph - 0.6f);
            // gelo na frente (recorte) e a moldura
            k.Quad(frostCut, S(d, u, (y0 + 0.22f + y1 - 0.35f) / 2f, vf - 0.01f), inward, pw - 0.28f, ph - 0.57f);
            k.Box(steel, S(d, u - pw / 2f, y0 + 0.22f, vf - 0.06f), S(d, u - pw / 2f + 0.14f, y1 - 0.35f, vf));
            k.Box(steel, S(d, u + pw / 2f - 0.14f, y0 + 0.22f, vf - 0.06f), S(d, u + pw / 2f, y1 - 0.35f, vf));
            foreach (float s in new[] { -1f, 1f })
            {
                k.Box(yellowPipe, S(d, u + s * (pw / 2f - 0.07f) - 0.03f, y0 + 0.9f, vf - 0.12f), S(d, u + s * (pw / 2f - 0.07f) + 0.03f, y0 + 1.9f, vf - 0.06f));
            }
            // etiqueta na face da caixa de cima da cápsula (antes flutuava acima dela) e o led de status ao lado
            k.Label($"{(char)('A' + (int)(rng.NextDouble() * 4))}-{rng.Next(1, 40):00}", S(d, u - 0.1f, y1 - 0.175f, vf - 0.006f), inward, 0.55f, Ink, rng.Next(1, 9999), wear: 0.08f);
            k.Box(rng.NextDouble() < 0.85 ? screenGreen : ledRed, S(d, u + 0.42f, y1 - 0.22f, vf - 0.005f), S(d, u + 0.56f, y1 - 0.13f, vf));
            k.Point(S(d, u, y0 + 1.6f, vb - 0.45f), new Color(0.6f, 0.8f, 1f), 18f, 2.6f, false);
            k.Collider(S(d, u - pw / 2f - 0.1f, 0f, vf - 0.15f), S(d, u + pw / 2f + 0.1f, y1 + 0.35f, vb));
            return true;
        }

        /// <summary>Unidade de resfriamento na parede d (caixa com duas ventoinhas).</summary>
        private bool CoolingUnit(FacilityKit k, int d, float half, float u)
        {
            half = Wd(d, half);
            if (!Claim(S(d, u - 1.5f, 0f, half - 1.8f), S(d, u + 1.5f, 0f, half)))
            {
                return false;
            }
            var inward = -DirVec(d);
            k.Solid(ceramic, S(d, u - 1.3f, 2.0f, half - 0.9f), S(d, u + 1.3f, 3.4f, half));
            foreach (float du in new[] { -0.62f, 0.62f })
            {
                var c = S(d, u + du, 2.7f, half - 0.9f);
                k.Cylinder(black, c, c + inward * 0.03f, 0.5f, 20, caps: true);
                for (int i = 0; i < 4; i++)
                {
                    float a = i * Mathf.PI / 4f;
                    var t = Vector3.Cross(Vector3.up, inward);
                    k.Beam(steel, c + inward * 0.04f + (t * Mathf.Cos(a) + Vector3.up * Mathf.Sin(a)) * 0.48f, c + inward * 0.04f - (t * Mathf.Cos(a) + Vector3.up * Mathf.Sin(a)) * 0.48f, 0.03f);
                }
            }
            k.Box(steel, S(d, u - 0.3f, 0f, half - 0.5f), S(d, u + 0.3f, 2.0f, half - 0.2f));
            return true;
        }

        // ------------------------------------------------------------------ 8. incineração

        private void BuildIncinerator(FacilityKit k, DepthsNode n, float half, float height, Random rng)
        {
            Shell(k, n, half, height, darkConcrete, sealedDoors: false);
            const float fd = 3.2f;
            // a fornalha é a peça da sala: procura uma parede e um ponto onde ela caiba (sem fechar passagens)
            int back = -1;
            float u0 = 0f, fw = 5.5f;
            foreach (float width in new[] { 5.5f, 4.2f, 3.2f })
            {
                foreach (int d in SidesClosedFirst(n))
                {
                    foreach (float u in WallOffsets)
                    {
                        if (back < 0 && OffDoor(n, d, u, width + 0.6f) && Fits(S(d, u - width - 0.5f, 0f, half - fd - 1.2f), S(d, u + width + 0.5f, 0f, half)))
                        {
                            back = d;
                            u0 = u;
                            fw = width;
                        }
                    }
                }
                if (back >= 0)
                {
                    break;
                }
            }
            if (back >= 0)
            {
                Claim(S(back, u0 - fw - 0.5f, 0f, half - fd - 1.2f), S(back, u0 + fw + 0.5f, 0f, half));
                BuildFurnace(k, n, back, half, height, fw, 6f, fd, rng, u0);
            }
            else
            {
                back = BackSide(n);
                Plugin.Log.LogWarning($"Company depths: no wall fits the furnace in room {n.Sector} (half {half:F1}).");
            }
            // caçambas e tambores de cinza
            for (int i = 0; i < 2; i++)
            {
                DisposalBin(k, S(back, 1.5f + i * 2.6f, 0f, half - fd - 4.5f), back);
            }
            for (int i = 0; i < 4; i++)
            {
                AshDrum(k, S((back + 1) % 4, -half + 2f + (i % 2) * 1.0f, 0f, half - 1.0f - (i / 2) * 1.0f), (back + 3) % 4, 1850 + i);
            }
            // passarela num lado com escada
            int cat = (back + 3) % 4;
            if (!n.Open[cat])
            {
                WalkwaySide(k, cat, half, 2.2f, 5.8f, -half, half, -half, half, half - 1.8f, 2.2f);
            }
            Fill(k, V(0f, height - 3f, 0f), half * 2.2f);
            for (int i = 0; i < 2; i++)
            {
                Fixture(k, S(back, -5f + i * 10f, height - 2.4f, -2f), height, alongX: back % 2 == 1);
            }
            Story(k, n, half, height, rng);
            Clutter(k, n, half, rng, PaletteFor(n.Kind));
            ScanNode.Create(k.Root, V(0f, 2.4f, 0f), "Incineration room", "Disposal", ScanNode.Danger, 1, 25);
        }

        /// <summary>A fornalha (bloco com as duas bocas acesas), os dutos de exaustão e a esteira até a boca da esquerda.</summary>
        private void BuildFurnace(FacilityKit k, DepthsNode n, int back, float half, float height, float fw, float fh, float fd, Random rng, float u0)
        {
            half = Wd(back, half);
            // tudo deslocado para o ponto escolhido da parede
            Vector3 S(int dd, float u, float y, float v) => DepthsManager.S(dd, u + u0, y, v);
            var inward = -DirVec(back);
            k.Solid(steel, S(back, -fw, 0f, half - fd), S(back, fw, fh, half));
            k.Box(hazard, S(back, -fw, 0f, half - fd - 0.01f), S(back, fw, 0.6f, half - fd));
            for (int i = 0; i < 2; i++)
            {
                float u = i == 0 ? -2.6f : 2.6f;
                k.Box(steel, S(back, u - 1.6f, 1.1f, half - fd - 0.2f), S(back, u + 1.6f, 3.5f, half - fd));
                k.Quad(fire, S(back, u, 2.2f, half - fd - 0.205f), inward, 2.6f, 1.5f);
                k.Box(hazard, S(back, u - 1.6f, 3.5f, half - fd - 0.21f), S(back, u + 1.6f, 3.75f, half - fd - 0.2f));
                k.Box(tube, S(back, u - 0.5f, 3.9f, half - fd - 0.05f), S(back, u + 0.5f, 4.0f, half - fd));
                var glow = k.Point(S(back, u, 2.2f, half - fd - 1.2f), new Color(1f, 0.45f, 0.12f), 140f, 9f, false);
                Flames(k, S(back, u, 1.5f, half - fd - 0.3f), inward, 2.4f, glow);
            }
            k.Label("DISPOSAL", S(back, -2.6f, 4.9f, half - fd - 0.01f), inward, 3.4f, Ink, 1840 + n.Index);
            k.Label("INCINERATION UNIT", S(back, 2.8f, 4.9f, half - fd - 0.01f), inward, 3.4f, Ink, 1841 + n.Index);
            Sign(k, S(back, 0f, 4.9f, half - fd), inward, signBio, 0.9f);
            RedLamp(k, S(back, -fw - 0.8f, 5f, half), inward);
            RedLamp(k, S(back, fw + 0.8f, 5f, half), inward);
            foreach (float s in new[] { -1f, 1f })
            {
                if (Claim(S(back, s * (fw + 0.5f), 0f, half - 2.4f), S(back, s * (fw + 2.4f), 0f, half)))
                {
                    HeatShield(k, S(back, s * (fw + 0.4f), 0f, half - fd + 0.1f), inward, 0.8f, fh - 0.4f);
                    DuctElbow(k, S(back, s * (fw + 1.5f), 0f, half - 1.0f), DirVec(back), height - 2.2f, 0.6f);
                }
            }
            // dutos de exaustão subindo para o teto
            foreach (float u in new[] { -3.5f, 3.5f })
            {
                var a = S(back, u, fh, half - fd / 2f);
                k.Cylinder(rusty, a, a + Vector3.up * (height - fh), 0.85f, 16);
                k.Cylinder(steel, a + Vector3.up * 1.5f, a + Vector3.up * 1.7f, 0.92f, 16);
            }
            // esteira levando até a boca da esquerda
            var c0 = S(back, -2.6f, 0f, half - fd - 0.2f);
            var c1 = S(back, -2.6f, 0f, half - fd - 7.5f);
            if (Claim(Vector3.Min(c0, c1) - V(0.9f, 0f, 0.9f), Vector3.Max(c0, c1) + V(0.9f, 0f, 0.9f)))
            {
                var side = Vector3.Cross(Vector3.up, inward) * 0.7f;
                k.Box(steel, Vector3.Min(c0 - side, c1 + side) + Vector3.up * 0.9f, Vector3.Max(c0 - side, c1 + side) + Vector3.up * 1.0f);
                for (float t = 0.2f; t < 7.3f; t += 0.35f)
                {
                    var p = c0 + inward * t + Vector3.up * 1.03f;
                    k.Cylinder(rubber, p - side, p + side, 0.06f, 8);
                }
                foreach (float t in new[] { 0.5f, 3.5f, 6.8f })
                {
                    foreach (float sgn in new[] { -1f, 1f })
                    {
                        var p = c0 + inward * t + side * sgn;
                        k.Box(steel, p - V(0.05f, 0f, 0.05f), p + V(0.05f, 0.9f, 0.05f));
                    }
                }
                k.Collider(Vector3.Min(c0 - side, c1 + side), Vector3.Max(c0 - side, c1 + side) + Vector3.up * 1.1f);
            }
        }

        private bool DisposalBin(FacilityKit k, Vector3 c, int d)
        {
            if (!Claim(c - V(1.2f, 0f, 1.2f), c + V(1.2f, 0f, 1.2f)))
            {
                return false;
            }
            k.Box(rusty, c + V(-0.95f, 0.25f, -0.7f), c + V(0.95f, 1.4f, 0.7f));
            k.Box(black, c + V(-0.85f, 1.39f, -0.6f), c + V(0.85f, 1.41f, 0.6f), Faces.PY);
            k.Box(steel, c + V(-1.0f, 1.3f, -0.75f), c + V(1.0f, 1.45f, -0.65f));
            foreach (var (x, z) in new[] { (-0.75f, -0.5f), (0.75f, -0.5f), (-0.75f, 0.5f), (0.75f, 0.5f) })
            {
                k.Cylinder(rubber, c + V(x - 0.05f, 0.12f, z), c + V(x + 0.05f, 0.12f, z), 0.12f, 10, caps: true);
            }
            Sign(k, c + V(0f, 0.85f, 0.7f), Vector3.forward, signBio, 0.5f);
            Sign(k, c + V(0f, 0.85f, -0.7f), Vector3.back, signBio, 0.5f);
            k.Collider(c + V(-0.95f, 0f, -0.7f), c + V(0.95f, 1.45f, 0.7f));
            return true;
        }

        private void AshDrum(FacilityKit k, Vector3 c, int d, int seed)
        {
            if (!Claim(c - V(0.5f, 0f, 0.5f), c + V(0.5f, 0f, 0.5f)))
            {
                return;
            }
            k.Cylinder(rusty, c, c + Vector3.up * 1.2f, 0.42f, 16, caps: true);
            k.Cylinder(hazard, c + Vector3.up * 0.15f, c + Vector3.up * 0.32f, 0.43f, 16);
            k.Cylinder(steel, c + Vector3.up * 0.8f, c + Vector3.up * 0.84f, 0.44f, 16);
            k.Label("ASH", c + Vector3.up * 0.6f + DirVec(d) * 0.43f, DirVec(d), 0.5f, Ink, seed);
            k.Collider(c - V(0.42f, 0f, 0.42f), c + V(0.42f, 1.2f, 0.42f));
        }

        // ------------------------------------------------------------------ 9. controle do reator

        private void BuildReactor(FacilityKit k, DepthsNode n, float half, float height, Random rng)
        {
            Shell(k, n, half, height, concrete, sealedDoors: true);
            // dois reatores R-01 e R-02 lado a lado numa parede onde os dois caibam (sem porta no caminho)
            int back = -1;
            float gapU = 6f;
            foreach (int d in SidesClosedFirst(n))
            {
                foreach (float g in new[] { 6f, 5.6f, 6.6f })
                {
                    if (back < 0 && OffDoor(n, d, -g, 3.2f) && OffDoor(n, d, g, 3.2f)
                        && Fits(S(d, -g - 3.2f, 0f, half - 9.2f), S(d, -g + 3.2f, 0f, half)) && Fits(S(d, g - 3.2f, 0f, half - 9.2f), S(d, g + 3.2f, 0f, half)))
                    {
                        back = d;
                        gapU = g;
                    }
                }
            }
            if (back < 0)
            {
                back = BackSide(n);
                Plugin.Log.LogWarning($"Company depths: reactors did not fit side by side in room {n.Sector}; trying the back wall anyway.");
            }
            var inward = -DirVec(back);
            int face = (back + 2) % 4;
            for (int i = 0; i < 2; i++)
            {
                ReactorUnit(k, back, half, i == 0 ? -gapU : gapU, $"R-0{i + 1}", 1860 + n.Index * 2 + i);
            }
            // console principal no meio, de frente para os reatores
            var deckC = S(back, 0f, 0f, half - 12.2f);
            if (Claim(deckC - V(4.3f, 0f, 4.3f), deckC + V(4.3f, 0f, 4.3f)))
            {
                Deck(k, deckC, face, 7.5f, 4.0f, 0.6f);
                var saved = keepClear.ToArray();
                keepClear.Clear();
                Console(k, S(back, 0f, 0.6f, half - 11.2f), face, 5.0f, rng);
                Kiosk(k, S(back, -3f, 0.6f, half - 13.0f), face, rng);
                Kiosk(k, S(back, 3f, 0.6f, half - 13.0f), face, rng);
                keepClear.Clear();
                keepClear.AddRange(saved);
            }
            foreach (float u in new[] { -6f, 6f })
            {
                CableBundle(k, S(back, u, height - 0.9f, half - 1.0f), S(back, u * 0.3f, height - 0.9f, -half + 1.0f));
            }
            // parede de disjuntores e o transformador
            int side = (back + 1) % 4, other = (back + 3) % 4;
            for (int i = -1; i <= 1; i++)
            {
                if (!WallVanilla(k, "FuseRack", "FuseRackmat", side, half, i * 2.6f - 5f, 2.4f))
                {
                    Lockers(k, n, side, half, i * 2.6f - 6f, 2, steel);
                }
            }
            Transformer(k, n, other, half, -6f);
            Sign(k, S(other, -6f, 4.6f, half - 0.02f), DirVec(side), signRad, 1.0f);
            // pórtico no teto com a talha
            float gy = height - 1.8f;
            foreach (float s in new[] { -2.5f, 2.5f })
            {
                k.Box(yellowPipe, S(back, -half, gy, s - 0.2f), S(back, half, gy + 0.5f, s + 0.2f));
            }
            var hoist = S(back, 2f, gy - 0.5f, 0f);
            k.Box(yellowPipe, hoist + V(-0.8f, 0f, -2.6f), hoist + V(0.8f, 0.5f, 2.6f));
            k.Box(steel, hoist + V(-0.4f, -0.6f, -0.4f), hoist + V(0.4f, 0f, 0.4f));
            k.Beam(steel, hoist + V(0f, -0.6f, 0f), hoist + V(0f, -4.5f, 0f), 0.03f);
            k.Box(yellow, hoist + V(-0.12f, -4.8f, -0.05f), hoist + V(0.12f, -4.5f, 0.05f));
            k.Label("SECTOR ROUTING A-F", S(face, 5f, 5.4f, half - 0.02f), DirVec(back), 4.6f, Ink, 1870 + n.Index);
            Lights(k, half, height, 6.5f);
            Story(k, n, half, height, rng);
            Clutter(k, n, half, rng, PaletteFor(n.Kind));
            ScanNode.Create(k.Root, V(0f, 2.4f, 0f), "Reactor control", "Power for the drill", ScanNode.Danger, 1, 30);
        }

        /// <summary>Unidade de reator: cilindro grande deitado em berços, ventoinhas na ponta, rótulo, corrimão em volta.</summary>
        private void ReactorUnit(FacilityKit k, int d, float half, float u, string label, int seed)
        {
            half = Wd(d, half);
            var inward = -DirVec(d);
            var r = Vector3.Cross(Vector3.up, inward);
            float v0 = half - 1.2f, v1 = half - 8.0f;
            if (!Claim(S(d, u - 3.2f, 0f, v1 - 1.2f), S(d, u + 3.2f, 0f, half)))
            {
                return;
            }
            var a = S(d, u, 2.6f, v0);
            var b = S(d, u, 2.6f, v1);
            k.Cylinder(steel, a, b, 2.1f, 24, caps: true);
            foreach (float t in new[] { 0.15f, 0.5f, 0.85f })
            {
                var p = Vector3.Lerp(a, b, t);
                k.Cylinder(yellowPipe, p - inward * 0.1f, p + inward * 0.1f, 2.18f, 24);
                k.Box(steel, p - r * 1.6f - inward * 0.4f + Vector3.down * 2.6f, p + r * 1.6f + inward * 0.4f + Vector3.down * 1.4f);
            }
            foreach (float s in new[] { -0.9f, 0.9f })
            {
                var fan = b + r * s + Vector3.up * 0.2f;
                k.Cylinder(black, fan, fan + inward * 0.04f, 0.75f, 20, caps: true);
                for (int i = 0; i < 4; i++)
                {
                    float ang = i * Mathf.PI / 4f;
                    k.Beam(steel, fan + inward * 0.05f + (r * Mathf.Cos(ang) + Vector3.up * Mathf.Sin(ang)) * 0.72f, fan + inward * 0.05f - (r * Mathf.Cos(ang) + Vector3.up * Mathf.Sin(ang)) * 0.72f, 0.04f);
                }
            }
            k.Label(label, Vector3.Lerp(a, b, 0.32f) + r * 2.13f + Vector3.up * 0.3f, r, 1.4f, Ink, seed);
            k.Label(label, Vector3.Lerp(a, b, 0.32f) - r * 2.13f + Vector3.up * 0.3f, -r, 1.4f, Ink, seed + 100);
            k.Cylinder(rusty, a + Vector3.up * 2.0f, a + Vector3.up * 5.5f, 0.35f, 12);
            k.Collider(S(d, u - 2.2f, 0f, v1), S(d, u + 2.2f, 4.8f, v0));
            Railing(k, S(d, u - 2.9f, 0f, v0), S(d, u - 2.9f, 0f, v1 - 0.8f));
            Railing(k, S(d, u + 2.9f, 0f, v0), S(d, u + 2.9f, 0f, v1 - 0.8f));
            k.Point(Vector3.Lerp(a, b, 0.5f) + Vector3.up * 3f, new Color(1f, 0.85f, 0.55f), 60f, 7f, false);
        }

        /// <summary>Transformador: caixa com aletas e três isoladores de cerâmica em cima, na parede d.</summary>
        private bool Transformer(FacilityKit k, DepthsNode n, int d, float half, float u)
        {
            half = Wd(d, half);
            if (!OffDoor(n, d, u, 1.6f) || !Claim(S(d, u - 1.8f, 0f, half - 3.0f), S(d, u + 1.8f, 0f, half)))
            {
                return false;
            }
            k.Solid(rusty, S(d, u - 1.4f, 0f, half - 2.2f), S(d, u + 1.4f, 3.0f, half - 0.3f));
            for (int i = 0; i < 7; i++)
            {
                float du = -1.2f + i * 0.4f;
                k.Box(steel, S(d, u + du - 0.03f, 0.3f, half - 2.45f), S(d, u + du + 0.03f, 2.7f, half - 2.2f));
            }
            for (int i = 0; i < 3; i++)
            {
                var p = S(d, u - 0.8f + i * 0.8f, 3.0f, half - 1.25f);
                for (int s = 0; s < 5; s++)
                {
                    k.Cylinder(ceramic, p + Vector3.up * (s * 0.18f), p + Vector3.up * (s * 0.18f + 0.12f), 0.16f - s * 0.015f, 10, caps: true);
                }
                k.Cylinder(steel, p, p + Vector3.up * 1.0f, 0.05f, 6);
            }
            Sign(k, S(d, u, 1.8f, half - 2.46f), -DirVec(d), signRad, 0.7f);
            return true;
        }

        // ------------------------------------------------------------------ 10. alojamento abandonado

        private void BuildQuarters(FacilityKit k, DepthsNode n, float half, float height, Random rng)
        {
            Shell(k, n, half, height, darkConcrete, sealedDoors: false);
            int back = BackSide(n);
            var inward = -DirVec(back);
            int face = (back + 2) % 4;
            // beliches na parede do fundo (os da nave; sem eles, montados)
            for (int i = 0; i < 3; i++)
            {
                var p = S(back, -7f + i * 3.4f, 0f, half - 1.2f);
                if (!Ship(k, "Bunkbeds", p, face))
                {
                    Bunk(k, back, half, -7f + i * 3.4f);
                }
            }
            // armários, máquina de venda, café, quadro de avisos
            int side = (back + 1) % 4, other = (back + 3) % 4;
            Lockers(k, n, side, half, -9.5f, 5, crate);
            for (int i = 0; i < 2; i++)
            {
                float u = 3.5f + i * 2.8f;
                if (RestPod(k, n, side, half, u, 0f))
                {
                    RestPod(k, n, side, half, u, 1.4f);
                }
            }
            VendingMachine(k, n, other, half, -6.5f);
            CoffeeStation(k, n, other, half, -3.6f);
            k.Box(steel, S(back, 4.6f, 1.8f, half - 0.06f), S(back, 7.4f, 3.6f, half));
            k.Quad(bulletin, S(back, 6f, 2.7f, half - 0.065f), inward, 2.7f, 1.7f);
            // mesas com banquinhos, uma cadeira derrubada, papéis no chão
            for (int i = 0; i < 2; i++)
            {
                var c = S(face, -2.5f + i * 5f, 0f, 2.0f);
                if (Ship(k, "Table", c, back))
                {
                    var r = Vector3.Cross(Vector3.up, DirVec(back));
                    Stool(k, c + r * 1.2f + DirVec(back) * 0.5f);
                    Stool(k, c - r * 1.2f - DirVec(back) * 0.4f);
                    // as refeições largadas em cima da mesa (na altura real do tampo da mesa da nave)
                    var tt = World.VanillaProps.Get("Table");
                    float top = tt != null ? tt.Bounds.max.y - tt.Bottom : 0.8f;
                    MealTray(k, c + r * 0.35f + Vector3.up * top, rng.Next(360), rng);
                    MealTray(k, c - r * 0.35f + Vector3.up * top, rng.Next(360), rng);
                }
            }
            Chair(k, S(face, 1f, 0f, 5.5f), (float)rng.NextDouble() * 360f, knocked: true);
            for (int i = 0; i < 18; i++)
            {
                var p = V((float)(rng.NextDouble() * 2 - 1) * (half - 1.5f), 0.012f + i * 0.0005f, (float)(rng.NextDouble() * 2 - 1) * (half - 1.5f));
                k.RotBox(paper, p, Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f), V(0.3f, 0.005f, 0.42f));
            }
            for (int i = 0; i < 2; i++)
            {
                CrateStack(k, S(face, half - 2f, 0f, half - 1.6f - i * 1.8f), rng);
            }
            CameraDome(k, S(face, -half + 1.5f, height, half - 1.5f));
            RedLamp(k, S(side, 6f, 3.6f, half), -DirVec(side));
            // luz baixa e quente (as luminárias do alojamento morreram quase todas)
            Fixture(k, V(0f, height - 2.0f, 0f), height, alongX: false);
            k.Point(S(back, 0f, 2.6f, half - 1.4f), new Color(1f, 0.8f, 0.55f), 50f, 6f, false);
            Fill(k, V(0f, height - 2.5f, 0f), half * 2f);
            Story(k, n, half, height, rng);
            Clutter(k, n, half, rng, PaletteFor(n.Kind));
            ScanNode.Create(k.Root, V(0f, 2.4f, 0f), "Staff quarters", "Abandoned in a hurry", ScanNode.Info, 1, 25);
        }

        /// <summary>Beliche montado (se o da nave faltar), encostado na parede d.</summary>
        private bool Bunk(FacilityKit k, int d, float half, float u)
        {
            half = Wd(d, half);
            if (!Claim(S(d, u - 1.3f, 0f, half - 2.4f), S(d, u + 1.3f, 0f, half)))
            {
                return false;
            }
            foreach (float y in new[] { 0.5f, 1.9f })
            {
                k.Box(steel, S(d, u - 1.1f, y, half - 1.2f), S(d, u + 1.1f, y + 0.1f, half - 0.1f));
                k.Box(tarp, S(d, u - 1.05f, y + 0.1f, half - 1.15f), S(d, u + 1.05f, y + 0.28f, half - 0.15f));
            }
            foreach (float du in new[] { -1.1f, 1.1f })
            {
                foreach (float v in new[] { half - 1.2f, half - 0.15f })
                {
                    k.Box(steel, S(d, u + du - 0.04f, 0f, v - 0.04f), S(d, u + du + 0.04f, 2.6f, v + 0.04f));
                }
            }
            k.Collider(S(d, u - 1.1f, 0f, half - 1.2f), S(d, u + 1.1f, 2.6f, half - 0.1f));
            return true;
        }

        private bool VendingMachine(FacilityKit k, DepthsNode n, int d, float half, float u)
        {
            half = Wd(d, half);
            if (!OffDoor(n, d, u, 0.8f) || !Claim(S(d, u - 0.8f, 0f, half - 2.0f), S(d, u + 0.8f, 0f, half)))
            {
                return false;
            }
            var inward = -DirVec(d);
            k.Solid(redBody, S(d, u - 0.7f, 0f, half - 0.95f), S(d, u + 0.7f, 2.6f, half));
            k.Quad(vending, S(d, u - 0.12f, 1.55f, half - 0.955f), inward, 0.95f, 1.75f);
            k.Box(steel, S(d, u + 0.42f, 1.3f, half - 0.97f), S(d, u + 0.62f, 1.9f, half - 0.95f));
            k.Box(black, S(d, u - 0.5f, 0.25f, half - 0.97f), S(d, u + 0.3f, 0.5f, half - 0.95f));
            k.Point(S(d, u, 1.5f, half - 1.5f), new Color(1f, 0.92f, 0.7f), 30f, 3.5f, false);
            return true;
        }

        private bool CoffeeStation(FacilityKit k, DepthsNode n, int d, float half, float u)
        {
            half = Wd(d, half);
            if (!OffDoor(n, d, u, 1.2f) || !Claim(S(d, u - 1.2f, 0f, half - 1.8f), S(d, u + 1.2f, 0f, half)))
            {
                return false;
            }
            k.Solid(crate, S(d, u - 1.1f, 0f, half - 0.7f), S(d, u + 1.1f, 1.0f, half));
            k.Box(deskMetal, S(d, u - 1.15f, 1.0f, half - 0.75f), S(d, u + 1.15f, 1.05f, half));
            k.Box(black, S(d, u - 0.75f, 1.05f, half - 0.55f), S(d, u - 0.25f, 1.75f, half - 0.1f));
            k.Box(ledRed, S(d, u - 0.6f, 1.6f, half - 0.56f), S(d, u - 0.52f, 1.65f, half - 0.55f));
            k.Cylinder(obsGlass, S(d, u - 0.5f, 1.1f, half - 0.38f), S(d, u - 0.5f, 1.3f, half - 0.38f), 0.09f, 10, caps: true);
            foreach (float du in new[] { 0.3f, 0.55f })
            {
                k.Cylinder(ceramic, S(d, u + du, 1.05f, half - 0.4f), S(d, u + du, 1.16f, half - 0.4f), 0.05f, 8, caps: true);
            }
            return true;
        }
    }
}

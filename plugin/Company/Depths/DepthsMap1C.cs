using System.Linq;
using BowserMod.World;
using UnityEngine;
using Random = System.Random;

namespace BowserMod.Company
{
    /// <summary>
    /// Rework das salas antigas nos mapas feitos à mão: sem os props sorteados (Clutter), cada uma recebe aqui as
    /// peças dela, em lugares fixos e com sentido (sinalização para as salas vizinhas, balcão, freezers, racks).
    /// </summary>
    internal partial class DepthsManager
    {
        private void HandmadeExtras(FacilityKit k, DepthsNode n, float half, float height, Random rng)
        {
            if (layout == null || layout.Variation == 0)
            {
                return;
            }
            KeepPaths(n, half);
            switch (n.Kind)
            {
                case DepthsKind.Lift: LiftExtras(k, n, half, height, rng); break;
                case DepthsKind.Junction: CheckpointExtras(k, n, half, height, rng); break;
                case DepthsKind.Archive: ArchiveExtras(k, n, half, height, rng); break;
                case DepthsKind.Cryo: CryoExtras(k, n, half, height, rng); break;
                case DepthsKind.GravityLab: GravityExtras(k, n, half, height, rng); break;
            }
            DarkRoomLights(k, n, height);
            DetailExtras(k, n, half, height, rng);
        }

        /// <summary>
        /// Salas escuras do mapa 1: luzes de trabalho fortes (começam desligadas) e interruptores nas portas. A luz de
        /// base de cada sala continua (o clima fica), o interruptor é para quem quer enxergar.
        /// </summary>
        private void DarkRoomLights(FacilityKit k, DepthsNode n, float height)
        {
            var white = new Color(0.95f, 0.97f, 1f);
            var warm = new Color(1f, 0.9f, 0.75f);
            switch (n.Kind)
            {
                case DepthsKind.WeaponsRange:
                    RoomWorkLights(k, n, height, white, spacing: 6f, offset: 3f);
                    break;
                case DepthsKind.WasteRepository:
                    // os quatro pilares em (+-5,5, +-5,5)
                    RoomWorkLights(k, n, height, warm, spacing: 5.5f, offset: 2.75f,
                        avoid: new[] { (V(-5.5f, 0f, -5.5f), 1.3f), (V(5.5f, 0f, -5.5f), 1.3f), (V(-5.5f, 0f, 5.5f), 1.3f), (V(5.5f, 0f, 5.5f), 1.3f) });
                    break;
                case DepthsKind.SimSuite:
                    RoomWorkLights(k, n, height, warm, spacing: 6f, offset: 3f, maxSpots: 8);
                    break;
                case DepthsKind.ServerCore:
                    // o núcleo de IA no meio (3,2 m de meia largura) e os cabos dele até o teto
                    RoomWorkLights(k, n, height, white, spacing: 6.5f, avoid: new[] { (Vector3.zero, 5.2f) });
                    break;
                case DepthsKind.Vivarium:
                    // o habitat central (raio 4,6) e as vigas dele até o teto
                    RoomWorkLights(k, n, height, warm, spacing: 6.5f, avoid: new[] { (Vector3.zero, 6.4f) });
                    break;
                case DepthsKind.AcousticLab:
                    // pendurados abaixo dos painéis acústicos do teto; longe do poço e do anel de microfones
                    RoomWorkLights(k, n, height, warm, spacing: 6.5f, y: height - 1.8f, avoid: new[] { (Vector3.zero, 9.2f) });
                    break;
                case DepthsKind.EntityHall:
                    // entre os tubos frios que já existem (grade de 8 m no meio)
                    RoomWorkLights(k, n, height, white, spacing: 8f, offset: 4f, maxSpots: 12);
                    break;
            }
        }

        /// <summary>Nome da sala vizinha pelo lado d (para placas e letreiros no chão).</summary>
        private string NeighbourName(DepthsNode n, int d)
        {
            var m = layout.At(n.X + DepthsLayout.Dirs[d].x, n.Z + DepthsLayout.Dirs[d].y);
            if (m == null)
            {
                return "";
            }
            switch (m.Kind)
            {
                case DepthsKind.Lift: return "FREIGHT LIFT";
                case DepthsKind.Junction: return "CHECKPOINT";
                case DepthsKind.Archive: return "RECORDS ARCHIVE";
                case DepthsKind.Cryo: return "CRYOSTORAGE";
                case DepthsKind.DeconHall: return "DECONTAMINATION";
                case DepthsKind.MutationLab: return "MUTATION LAB";
                case DepthsKind.Vivarium: return "VIVARIUM";
                case DepthsKind.GravityLab: return "GRAVITY LAB";
                case DepthsKind.SimSuite: return "SIMULATION S-04";
                case DepthsKind.ServerCore: return "SERVER CORE B-17";
                case DepthsKind.WeaponsRange: return "RANGE B-3";
                case DepthsKind.WasteRepository: return "DISPOSAL W-03";
                case DepthsKind.AcousticLab: return "ACOUSTIC LAB";
                case DepthsKind.EntityHall: return "SEC-07";
                case DepthsKind.Boss: return "Q-0";
                default: return m.Kind.ToString().ToUpperInvariant();
            }
        }

        // ------------------------------------------------------------------ elevador

        private void LiftExtras(FacilityKit k, DepthsNode n, float half, float height, Random rng)
        {
            foreach (int d in new[] { 0, 2 })
            {
                if (n.Open[d])
                {
                    continue;
                }
                CrateStack(k, S(d, 4.6f, 0f, half - 1.3f), rng);
                Lockers(k, n, d, half, -2.2f, 3, steel);
            }
            HandTruck(k, S(2, 2.6f, 0f, half - 0.6f), YawTo(2));
            Barrel(k, S(0, 2.8f, 0f, half - 0.8f), rng);
            int exit = n.Open[1] ? 1 : Enumerable.Range(0, 4).First(d => n.Open[d]);
            k.Label(NeighbourName(n, exit), S(exit, n.DoorU[exit], 0.013f, half - 3.0f), Vector3.up, 3.0f, new Color(0.86f, 0.72f, 0.3f), 2800 + n.Index, wear: 0.35f);
        }

        // ------------------------------------------------------------------ checkpoint

        private void CheckpointExtras(FacilityKit k, DepthsNode n, float half, float height, Random rng)
        {
            var yellowInk = new Color(0.86f, 0.72f, 0.3f);
            for (int d = 0; d < 4; d++)
            {
                if (!n.Open[d])
                {
                    continue;
                }
                // para onde vai cada passagem, pintado no chão; barreiras guiando a fila
                string name = NeighbourName(n, d);
                k.Label(name, S(d, n.DoorU[d], 0.013f, half - 4.2f), Vector3.up, Mathf.Min(4.2f, 0.32f * name.Length + 0.4f), yellowInk, 2810 + n.Index * 8 + d, wear: 0.35f);
                foreach (float s in new[] { -1f, 1f })
                {
                    Barrier(k, S(d, n.DoorU[d] + s * 4.2f, 0f, half - 5.6f), alongX: d % 2 == 1);
                }
            }
            // racks nos cantos, câmeras no teto, placas na guarita
            for (int d = 0; d < 4; d++)
            {
                Vanilla(k, "ServerRack" + (d + 1), "ServerRacksAndOutlets", S(d, half - 1.8f, 0f, half - 1.4f), (d + 2) % 4, 3.2f);
                k.Label("SECURITY CHECKPOINT", S(d, 0f, 3.45f, (d % 2 == 0 ? 2.8f : 3.4f) + 0.005f), DirVec(d), d % 2 == 0 ? 4.2f : 3.6f, Ink, 2820 + n.Index * 8 + d);
            }
            foreach (var (x, z) in new[] { (-6f, -6f), (6f, 6f) })
            {
                CameraDome(k, V(x, height, z));
            }
        }

        // ------------------------------------------------------------------ arquivo

        private void ArchiveExtras(FacilityKit k, DepthsNode n, float half, float height, Random rng)
        {
            int back = BackSide(n);
            int f = (back + 2) % 4, e = (back + 1) % 4, w = (back + 3) % 4;
            float du = n.Open[f] ? n.DoorU[f] : 0f;
            float deskU = du + (du > 0f ? -6.8f : 6.8f);
            // balcão do arquivista logo na entrada, de frente para quem chega
            ReceptionDesk(k, S(f, deskU, 0f, half - 5f), du > deskU ? (f + 1) % 4 : (f + 3) % 4, rng);
            CardCatalog(k, n, e, half, 1.5f);
            CardCatalog(k, n, e, half, 3.0f);
            TapeShelf(k, n, e, half, 5.0f, rng);
            Whiteboard(k, n, w, half, 1.5f, "AUDIT  EXP-031 TO EXP-040  MISSING", 2830 + n.Index);
            TapeShelf(k, n, w, half, -3.6f, rng);
            HandTruck(k, S(w, 3.8f, 0f, half - 0.5f), YawTo(w));
            WallText(k, f, half, deskU, 5.2f, "RECORDS ARCHIVE", 5.5f, Ink, 2831 + n.Index, floorYellow);
            DirectionSign(k, S(back, 0f, ArchiveOfficeY - 0.9f, 0f), DirVec(f), 3.6f, ArchiveOfficeY, 2832 + n.Index, "RECORDS A-F", "TAPE ARCHIVE", "VAULT");
            // papéis caídos de uma caixa aberta no corredor do meio
            var box = S(back, 1.2f, 0f, 0.5f);
            if (Crate(k, box, V(0.8f, 0.5f, 0.6f)) > 0f)
            {
                for (int i = 0; i < 8; i++)
                {
                    k.RotBox(paper, box + V(Rnd(rng, -1.6f, 1.6f), 0.012f + i * 0.001f, Rnd(rng, -1.6f, 1.6f)), Quaternion.Euler(0f, rng.Next(360), 0f), V(0.22f, 0.004f, 0.3f));
                }
            }
        }

        // ------------------------------------------------------------------ criogenia

        private void CryoExtras(FacilityKit k, DepthsNode n, float half, float height, Random rng)
        {
            int along = n.Open[1] || n.Open[3] ? 1 : 0;
            // no corredor do meio: freezers e colunas de suporte de vida, em fila
            foreach (float s in new[] { -1f, 1f })
            {
                int face = s > 0f ? (along + 3) % 4 : (along + 1) % 4;
                ChestFreezer(k, S(along, s * 3.0f, 0f, -2.8f), face, 2840 + n.Index + (s > 0f ? 1 : 0));
                Kiosk(k, S(along, s * 3.0f, 0f, 2.4f), face, rng);
            }
            foreach (int end in new[] { along, (along + 2) % 4 })
            {
                if (n.Open[end])
                {
                    continue;
                }
                GasCylinders(k, S(end, 8.2f, 0f, H(end) - 0.33f), (end + 2) % 4);
                GasCylinders(k, S(end, -8.2f, 0f, H(end) - 0.33f), (end + 2) % 4);
            }
            DirectionSign(k, S(along, 0f, height - 1.8f, half - 4.5f), DirVec(along), 3.8f, height, 2842 + n.Index, "CRYO STORAGE B", "SUBJECTS 01 - 16");
            // um dos que estavam nas cápsulas saiu (e não foi longe)
            var body = S(along, -5.2f, 0.01f, -5.5f);
            LyingBody(k, body, (AlongU(along) * 0.3f + DirVec(along)).normalized);
            Puddle(k, body + V(0.4f, 0f, 0.2f), 1.3f, frosted, rng);
            BrokenGlass(k, S(along, -7.6f, 0f, -5.0f), rng);
            for (int i = 0; i < 5; i++)
            {
                Puddle(k, S(along, Rnd(rng, -2f, 2f), 0f, -half + 2f + i * 4.5f), Rnd(rng, 0.5f, 0.9f), frosted, rng);
            }
        }

        // ------------------------------------------------------------------ gravidade

        private void GravityExtras(FacilityKit k, DepthsNode n, float half, float height, Random rng)
        {
            int back = BackSide(n);
            int e = (back + 1) % 4, w = (back + 3) % 4, f = (back + 2) % 4;
            // racks antigos numa lateral, instrumentos na outra (do lado do deque, longe das passagens)
            float eDir = n.Open[e] && n.DoorU[e] > 0f ? -1f : 1f;
            for (int i = 0; i < 5; i++)
            {
                RetroRackWall(k, n, e, half, eDir * (5.5f + i * 1.2f));
            }
            float wDir = n.Open[w] && n.DoorU[w] > 0f ? -1f : 1f;
            for (int i = 0; i < 3; i++)
            {
                InstrumentRack(k, n, w, half, wDir * (4.5f + i * 2.0f), rng);
            }
            float fDir = n.Open[f] && n.DoorU[f] > 0f ? -1f : 1f;
            Lockers(k, n, f, half, fDir > 0f ? 1.5f : -4.6f, 5, steel);
            HvacUnit(k, n, f, half, fDir * 9.5f, height, "FIELD COOLING 01", 2850 + n.Index, olive);
            Extinguisher(k, n, f, half, fDir * 6.6f);
        }
    }
}

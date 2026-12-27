using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace BowserMod.Company
{
    /// <summary>Tipos de módulo das profundezas (as imagens de referência 4-7, mais o elevador e o portão do chefe).</summary>
    internal enum DepthsKind
    {
        Lift,
        Junction,
        Containment,
        Utility,
        Boss,
        /// <summary>Sem sala: o corredor só continua (ou faz a curva) por aqui.</summary>
        Pass,
        // salas das referências 8-17 (tools/company/refs, "Imagem do ChatGPT ... -N")
        TestLab,
        BioLab,
        MedBay,
        Archive,
        Detention,
        Observation,
        Cryo,
        Incinerator,
        Reactor,
        Quarters,
        GravityLab,
        // salas das referências de 3/12 (mapa feito à mão)
        MutationLab,
        AcousticLab,
        DeconHall,
        ServerCore,
        Vivarium,
        WeaponsRange,
        WasteRepository,
        SimSuite,
        EntityHall,
    }

    internal class DepthsNode
    {
        public int X, Z;
        public DepthsKind Kind;
        /// <summary>Lados ligados: 0 = +z (norte), 1 = +x (leste), 2 = -z (sul), 3 = -x (oeste).</summary>
        public readonly bool[] Open = new bool[4];
        public int Depth;
        public char Sector;
        public int Index;
        /// <summary>Meia-largura da sala (sorteada por tipo; 0 = sem sala).</summary>
        public float Half;
        /// <summary>Salas retangulares (mapas feitos à mão): meia-largura em x e em z (0 = usa Half).</summary>
        public float HalfX, HalfZ;
        /// <summary>Cantos cortados: bit i = canto entre o lado i e o lado i+1; Notch = recorte quadrado (planta em cruz), senão chanfro.</summary>
        public int CutMask;
        public float Cut;
        public bool Notch;

        /// <summary>Distância do centro até a parede do lado d.</summary>
        public float HalfAt(int d) => d % 2 == 0 ? (HalfZ > 0f ? HalfZ : Half) : (HalfX > 0f ? HalfX : Half);
        /// <summary>Posição da porta ao longo de cada parede (u do lado, 0 = meio).</summary>
        public readonly float[] DoorU = new float[4];

        public int Degree => Open.Count(o => o);
    }

    internal class DepthsEdge
    {
        public DepthsNode A, B;
        /// <summary>Direção de A para B.</summary>
        public int Dir;
        public int Index;
        /// <summary>Deslocamento lateral do corredor na porta de A e na de B (no lado de A: +u da parede de A).</summary>
        public float WA, WB;
        /// <summary>Corredor de serviço estreito (os que fazem curva são sempre estreitos).</summary>
        public bool Narrow;
        public bool Bent => Math.Abs(WA - WB) > 0.5f;
    }

    /// <summary>
    /// A planta das profundezas: uma grade de nós (um módulo em cada) ligados por corredores (referência 4).
    /// Determinística pela seed (StartOfRound.randomMapSeed, igual em todos os clientes, como nas Backrooms):
    /// começa no elevador, na borda oeste; cresce como uma árvore puxada para longe (caminhos compridos), ganha
    /// alguns laços, e a sala mais funda vira o portão do chefe.
    /// </summary>
    internal partial class DepthsLayout
    {
        public const int Grid = 6;
        public const float Spacing = 46f, DoorHalf = 2.2f, WideHalf = 3.8f, NarrowHalf = 2.2f;

        /// <summary>Faixa da meia-largura de cada tipo de sala (as salas não são mais todas do mesmo tamanho).</summary>
        private static (float min, float max) SizeRange(DepthsKind k)
        {
            switch (k)
            {
                case DepthsKind.Lift: return (7f, 7f);
                case DepthsKind.Boss: return (11f, 11f);
                case DepthsKind.Pass: return (0f, 0f);
                case DepthsKind.Junction: return (10f, 14f);
                case DepthsKind.Containment: return (13.5f, 16f);
                case DepthsKind.Utility: return (11f, 15f);
                case DepthsKind.Archive: return (11f, 15f);
                case DepthsKind.Detention: return (11f, 15f);
                case DepthsKind.Cryo: return (10.5f, 15f);
                case DepthsKind.Incinerator: return (12f, 15f);
                case DepthsKind.Reactor: return (13f, 16f);
                case DepthsKind.Quarters: return (9.5f, 13f);
                case DepthsKind.GravityLab: return (12f, 15f);
                default: return (10f, 14f);
            }
        }
        public static readonly Vector2Int[] Dirs = { new Vector2Int(0, 1), new Vector2Int(1, 0), new Vector2Int(0, -1), new Vector2Int(-1, 0) };

        public readonly List<DepthsNode> Nodes = new List<DepthsNode>();
        public readonly List<DepthsEdge> Edges = new List<DepthsEdge>();
        private readonly DepthsNode[,] at = new DepthsNode[Grid, Grid];
        public DepthsNode Start, Boss;

        public static int Opposite(int d) => (d + 2) % 4;

        public DepthsNode At(int x, int z) => x >= 0 && z >= 0 && x < Grid && z < Grid ? at[x, z] : null;

        public static DepthsLayout Generate(int seed)
        {
            var rng = new System.Random(seed);
            var L = new DepthsLayout();
            int target = 11 + rng.Next(0, 5);
            L.Start = L.Add(0, 1 + rng.Next(0, Grid - 2), 0);
            L.Start.Kind = DepthsKind.Lift;
            // o elevador só abre para o leste (atrás dele, a oeste, fica o poço)
            var first = L.Add(1, L.Start.Z, 1);
            L.Connect(L.Start, first, 1);

            int guard = 0;
            while (L.Nodes.Count < target && guard++ < 2000)
            {
                var open = L.Nodes.Where(n => n != L.Start && L.FreeDirs(n).Count > 0).ToList();
                if (open.Count == 0)
                {
                    break;
                }
                DepthsNode parent;
                if (rng.NextDouble() < 0.65)
                {
                    int max = open.Max(n => n.Depth);
                    var deep = open.Where(n => n.Depth >= max - 1).ToList();
                    parent = deep[rng.Next(deep.Count)];
                }
                else
                {
                    parent = open[rng.Next(open.Count)];
                }
                if (parent.Degree >= 3 && rng.NextDouble() < 0.6)
                {
                    continue;
                }
                var dirs = L.FreeDirs(parent);
                int d = dirs[rng.Next(dirs.Count)];
                var child = L.Add(parent.X + Dirs[d].x, parent.Z + Dirs[d].y, parent.Depth + 1);
                L.Connect(parent, child, d);
            }

            // alguns laços (nunca no elevador)
            foreach (var n in L.Nodes.ToList())
            {
                for (int d = 0; d < 2; d++)
                {
                    var m = L.At(n.X + Dirs[d].x, n.Z + Dirs[d].y);
                    if (m == null || n.Open[d] || n == L.Start || m == L.Start)
                    {
                        continue;
                    }
                    if (rng.NextDouble() < 0.16)
                    {
                        L.Connect(n, m, d);
                    }
                }
            }

            // profundidade real (BFS) depois dos laços
            foreach (var n in L.Nodes)
            {
                n.Depth = int.MaxValue;
            }
            var queue = new Queue<DepthsNode>();
            L.Start.Depth = 0;
            queue.Enqueue(L.Start);
            while (queue.Count > 0)
            {
                var n = queue.Dequeue();
                for (int d = 0; d < 4; d++)
                {
                    if (!n.Open[d])
                    {
                        continue;
                    }
                    var m = L.At(n.X + Dirs[d].x, n.Z + Dirs[d].y);
                    if (m != null && m.Depth > n.Depth + 1)
                    {
                        m.Depth = n.Depth + 1;
                        queue.Enqueue(m);
                    }
                }
            }

            var leaves = L.Nodes.Where(n => n != L.Start && n.Degree == 1).ToList();
            L.Boss = (leaves.Count > 0 ? leaves : L.Nodes.Where(n => n != L.Start).ToList()).OrderByDescending(n => n.Depth).ThenBy(n => n.Index).First();
            L.Boss.Kind = DepthsKind.Boss;

            // baralho com um de cada sala (embaralhado pela seed); cada mapa tira em ordem, sem repetir até acabar
            var rooms = new[]
            {
                DepthsKind.Containment, DepthsKind.Utility, DepthsKind.TestLab, DepthsKind.BioLab, DepthsKind.MedBay, DepthsKind.Archive,
                DepthsKind.Detention, DepthsKind.Observation, DepthsKind.Cryo, DepthsKind.Incinerator, DepthsKind.Reactor, DepthsKind.Quarters, DepthsKind.GravityLab,
            };
            var deck = new List<DepthsKind>();
            DepthsKind Draw()
            {
                if (deck.Count == 0)
                {
                    deck.AddRange(rooms.OrderBy(_ => rng.Next()));
                }
                var k = deck[0];
                deck.RemoveAt(0);
                return k;
            }
            foreach (var n in L.Nodes.OrderBy(n => n.Depth).ThenBy(n => n.Index))
            {
                if (n == L.Start || n == L.Boss)
                {
                    continue;
                }
                bool through = n.Degree == 2 && ((n.Open[0] && n.Open[2]) || (n.Open[1] && n.Open[3]));
                if (n.Depth == 1 || (n.Degree >= 3 && rng.NextDouble() < 0.45))
                {
                    // logo depois do elevador sempre o checkpoint; nos cruzamentos de 3-4 corredores às vezes também
                    n.Kind = DepthsKind.Junction;
                }
                else if (through && rng.NextDouble() < 0.15)
                {
                    n.Kind = DepthsKind.Pass;
                }
                else
                {
                    n.Kind = Draw();
                }
            }
            // tamanho de cada sala
            foreach (var n in L.Nodes)
            {
                var (lo, hi) = SizeRange(n.Kind);
                n.Half = lo + (float)rng.NextDouble() * (hi - lo);
            }
            // portas e corredores: alinhados mas fora do meio, ou em Z (corredor de serviço com duas curvas)
            foreach (var e in L.Edges)
            {
                float gap = Spacing - (e.A.Half > 0f ? e.A.Half + 0.3f : 0f) - (e.B.Half > 0f ? e.B.Half + 0.3f : 0f);
                bool fixedA = e.A.Kind == DepthsKind.Lift || e.A.Kind == DepthsKind.Pass;
                bool fixedB = e.B.Kind == DepthsKind.Lift || e.B.Kind == DepthsKind.Pass;
                e.Narrow = rng.NextDouble() < 0.5;
                if (e.A.Kind == DepthsKind.Pass || e.B.Kind == DepthsKind.Pass)
                {
                    // os dois corredores se encontram no meio do ponto de passagem: mesma largura
                    e.Narrow = false;
                }
                float room = e.Narrow ? NarrowHalf + 0.6f : WideHalf + 0.6f;
                float maxA = fixedA ? 0f : Math.Max(0f, e.A.Half - room);
                float maxB = fixedB ? 0f : Math.Max(0f, e.B.Half - room);
                float Pick(float max) => max <= 0f ? 0f : (float)(rng.NextDouble() * 2 - 1) * max;
                float zMaxA = fixedA ? 0f : Math.Max(0f, e.A.Half - NarrowHalf - 0.6f);
                float zMaxB = fixedB ? 0f : Math.Max(0f, e.B.Half - NarrowHalf - 0.6f);
                bool bent = false;
                if (gap >= 19f && zMaxA >= 2f && zMaxB >= 2f && rng.NextDouble() < 0.45)
                {
                    // em Z: as duas portas a pelo menos 7 m uma da outra de lado
                    for (int t = 0; t < 8 && !bent; t++)
                    {
                        float wa = Pick(zMaxA), wb = Pick(zMaxB);
                        if (Math.Abs(wa - wb) >= 7f)
                        {
                            e.WA = wa;
                            e.WB = wb;
                            e.Narrow = true;
                            bent = true;
                        }
                    }
                }
                if (!bent)
                {
                    float w = Pick(Math.Min(maxA, maxB));
                    if (fixedA || fixedB)
                    {
                        w = 0f;
                    }
                    e.WA = e.WB = w;
                }
                e.A.DoorU[e.Dir] = e.WA;
                e.B.DoorU[Opposite(e.Dir)] = -e.WB;
            }

            // setores A, B, C... pela distância do elevador
            int s = 0;
            foreach (var n in L.Nodes.OrderBy(n => n.Depth).ThenBy(n => n.Index))
            {
                n.Sector = (char)('A' + Mathf.Min(s++, 25));
            }
            return L;
        }

        private DepthsNode Add(int x, int z, int depth)
        {
            var n = new DepthsNode { X = x, Z = z, Depth = depth, Index = Nodes.Count, Kind = DepthsKind.Junction };
            Nodes.Add(n);
            at[x, z] = n;
            return n;
        }

        private void Connect(DepthsNode a, DepthsNode b, int d)
        {
            a.Open[d] = true;
            b.Open[Opposite(d)] = true;
            Edges.Add(new DepthsEdge { A = a, B = b, Dir = d, Index = Edges.Count });
        }

        private List<int> FreeDirs(DepthsNode n)
        {
            var list = new List<int>();
            for (int d = 0; d < 4; d++)
            {
                int x = n.X + Dirs[d].x, z = n.Z + Dirs[d].y;
                // a coluna 0 é só do elevador
                if (x >= 1 && z >= 0 && x < Grid && z < Grid && at[x, z] == null)
                {
                    list.Add(d);
                }
            }
            return list;
        }

        public string Describe()
        {
            return string.Join(", ", Nodes.OrderBy(n => n.Depth).Select(n => $"{n.Sector}:{n.Kind}@{n.X},{n.Z}"));
        }
    }
}

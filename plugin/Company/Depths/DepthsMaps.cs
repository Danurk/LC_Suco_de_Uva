using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace BowserMod.Company
{
    /// <summary>
    /// Mapas das profundezas feitos à mão (o gerador procedural ficou desligado, o código continua lá). Cada variação
    /// tem a planta fixa: que sala fica onde, o tamanho de cada uma, de que lado ficam as portas e como são os
    /// corredores. A seed (StartOfRound.randomMapSeed, igual em todos os clientes) só escolhe qual variação sai.
    /// </summary>
    internal partial class DepthsLayout
    {
        /// <summary>Quantas variações feitas à mão existem.</summary>
        public const int Variations = 1;

        public int Variation;

        public static int PickVariation(int seed)
        {
            int forced = ModConfig.DepthsVariation.Value;
            if (forced >= 1 && forced <= Variations)
            {
                return forced;
            }
            return 1 + (int)((uint)seed % Variations);
        }

        public static DepthsLayout Handmade(int variation)
        {
            var L = new DepthsLayout { Variation = variation };
            switch (variation)
            {
                default:
                    L.Map1();
                    break;
            }
            L.Finish();
            return L;
        }

        /// <summary>Sala em (x, z): meia-largura em x e em z (retangular se forem diferentes).</summary>
        private DepthsNode Room(int x, int z, DepthsKind kind, float hx, float hz = 0f)
        {
            var n = Add(x, z, 0);
            n.Kind = kind;
            n.HalfX = hx;
            n.HalfZ = hz > 0f ? hz : hx;
            n.Half = Math.Max(n.HalfX, n.HalfZ);
            return n;
        }

        /// <summary>Corta cantos da sala (bit i = canto entre o lado i e o i+1: 1 = NE, 2 = SE, 4 = SW, 8 = NW).</summary>
        private static DepthsNode Cut(DepthsNode n, int mask, float size, bool notch = false)
        {
            n.CutMask = mask;
            n.Cut = size;
            n.Notch = notch;
            return n;
        }

        /// <summary>Corredor de a até b (vizinhos na grade). w = deslocamento da porta (do lado de a, +u da parede de a).</summary>
        private void Link(DepthsNode a, DepthsNode b, float wa, float wb, bool narrow)
        {
            int d = Array.FindIndex(Dirs, v => v.x == b.X - a.X && v.y == b.Z - a.Z);
            if (d < 0)
            {
                throw new ArgumentException($"rooms {a.Kind} and {b.Kind} are not neighbours");
            }
            Connect(a, b, d);
            var e = Edges[Edges.Count - 1];
            e.WA = wa;
            e.WB = wb;
            e.Narrow = narrow || Math.Abs(wa - wb) > 0.5f;
            a.DoorU[d] = wa;
            b.DoorU[Opposite(d)] = -wb;
        }

        /// <summary>
        /// Mapa 1. Elevador → checkpoint (arquivo ao norte, criogenia ao sul) → descontaminação, que abre a ala de
        /// pesquisa: ao norte mutação → viveiro → gravidade; a leste o núcleo de servidores (balística e resíduos
        /// mais adiante). A simulação liga os servidores à gravidade (um laço). Depois da gravidade, a acústica e o
        /// salão da entidade, com o portão do chefe no fim.
        /// </summary>
        private void Map1()
        {
            // tamanhos e formatos tirados das plantas das referências (descontaminação comprida e estreita, campo de
            // tiro longo, acústica octogonal, entidade com o lado da janela chanfrado, resíduos em cruz)
            Start = Room(0, 2, DepthsKind.Lift, 7f);
            var check = Room(1, 2, DepthsKind.Junction, 12f);
            var archive = Room(1, 3, DepthsKind.Archive, 13f);
            var cryo = Room(1, 1, DepthsKind.Cryo, 12f);
            var decon = Room(2, 2, DepthsKind.DeconHall, 19f, 6f);
            var mutation = Room(2, 3, DepthsKind.MutationLab, 15f, 10f);
            var vivarium = Room(2, 4, DepthsKind.Vivarium, 15f, 15f);
            var gravity = Cut(Room(3, 4, DepthsKind.GravityLab, 17f, 12f), 1 | 8, 5f);
            var sim = Room(3, 3, DepthsKind.SimSuite, 9f, 13f);
            var server = Room(3, 2, DepthsKind.ServerCore, 16f, 11f);
            var weapons = Room(4, 2, DepthsKind.WeaponsRange, 21f, 10f);
            var waste = Cut(Room(4, 1, DepthsKind.WasteRepository, 14f, 13f), 15, 4f, notch: true);
            var acoustic = Cut(Room(4, 4, DepthsKind.AcousticLab, 13f), 15, 4f);
            var entity = Cut(Room(4, 3, DepthsKind.EntityHall, 17f, 14f), 2 | 4, 6f);
            Boss = Room(5, 3, DepthsKind.Boss, 11f);

            Link(Start, check, 0f, 0f, false);
            Link(check, archive, -3f, -3f, false);
            Link(check, cryo, 2f, 2f, true);
            Link(check, decon, 0f, 0f, false);
            Link(decon, mutation, -2f, -2f, false);
            Link(mutation, vivarium, 3f, 3f, true);
            Link(vivarium, gravity, -4f, -4f, false);
            Link(gravity, sim, -5f, 3f, true);
            Link(sim, server, 2f, 2f, false);
            Link(decon, server, 0f, 0f, false);
            Link(server, weapons, -3f, -3f, false);
            Link(weapons, waste, -5f, -5f, true);
            Link(gravity, acoustic, 3f, 3f, false);
            Link(acoustic, entity, 0f, 0f, false);
            Link(entity, Boss, 0f, 0f, false);
        }

        /// <summary>Profundidade (BFS a partir do elevador) e setores A, B, C... pela distância.</summary>
        private void Finish()
        {
            foreach (var n in Nodes)
            {
                n.Depth = int.MaxValue;
            }
            var queue = new Queue<DepthsNode>();
            Start.Depth = 0;
            queue.Enqueue(Start);
            while (queue.Count > 0)
            {
                var n = queue.Dequeue();
                for (int d = 0; d < 4; d++)
                {
                    var m = n.Open[d] ? At(n.X + Dirs[d].x, n.Z + Dirs[d].y) : null;
                    if (m != null && m.Depth > n.Depth + 1)
                    {
                        m.Depth = n.Depth + 1;
                        queue.Enqueue(m);
                    }
                }
            }
            int s = 0;
            foreach (var n in Nodes.OrderBy(n => n.Depth).ThenBy(n => n.Index))
            {
                n.Sector = (char)('A' + Mathf.Min(s++, 25));
            }
        }
    }
}

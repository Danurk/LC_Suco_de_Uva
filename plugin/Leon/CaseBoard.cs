using System.Collections.Generic;

namespace BowserMod.Leon
{
    /// <summary>
    /// A grade da maleta (game/puzzle.cpp pzlBoard): células de largura × altura, cada peça é um retângulo
    /// de w × h blocos que pode girar 90° (pzlPiece::size_x/size_y trocam). Só a lógica; o desenho é da CaseUI.
    /// </summary>
    internal class CaseBoard
    {
        public sealed class Piece
        {
            public GrabbableObject Item;
            public int X, Y;
            // tamanho sem giro (o "deitado" do ícone)
            public int W, H;
            public bool Rotated;

            public int SizeX => Rotated ? H : W;
            public int SizeY => Rotated ? W : H;
        }

        public readonly int Width, Height;
        public readonly List<Piece> Pieces = new List<Piece>();

        public CaseBoard(int width, int height)
        {
            Width = width;
            Height = height;
        }

        /// <summary>Uma peça de sx × sy cabe com o canto em (x, y), ignorando "ignore" (a que está sendo movida)?</summary>
        public bool Fits(int x, int y, int sx, int sy, Piece ignore = null)
        {
            if (x < 0 || y < 0 || x + sx > Width || y + sy > Height)
            {
                return false;
            }
            foreach (var p in Pieces)
            {
                if (p == ignore)
                {
                    continue;
                }
                if (x < p.X + p.SizeX && p.X < x + sx && y < p.Y + p.SizeY && p.Y < y + sy)
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>A peça na célula (x, y), ou null.</summary>
        public Piece At(int x, int y)
        {
            foreach (var p in Pieces)
            {
                if (x >= p.X && x < p.X + p.SizeX && y >= p.Y && y < p.Y + p.SizeY)
                {
                    return p;
                }
            }
            return null;
        }

        public Piece Find(GrabbableObject item)
        {
            foreach (var p in Pieces)
            {
                if (p.Item == item)
                {
                    return p;
                }
            }
            return null;
        }

        /// <summary>
        /// Primeiro lugar livre (de cima para baixo, da esquerda para a direita), deitado ou girado.
        /// false = não cabe em lugar nenhum.
        /// </summary>
        public bool FindSpot(int w, int h, out int x, out int y, out bool rotated)
        {
            for (int pass = 0; pass < 2; pass++)
            {
                rotated = pass == 1;
                int sx = rotated ? h : w, sy = rotated ? w : h;
                for (y = 0; y <= Height - sy; y++)
                {
                    for (x = 0; x <= Width - sx; x++)
                    {
                        if (Fits(x, y, sx, sy))
                        {
                            return true;
                        }
                    }
                }
            }
            x = y = 0;
            rotated = false;
            return false;
        }

        /// <summary>Quantas células livres sobram (para o texto da tela).</summary>
        public int FreeCells()
        {
            int used = 0;
            foreach (var p in Pieces)
            {
                used += p.W * p.H;
            }
            return Width * Height - used;
        }
    }
}

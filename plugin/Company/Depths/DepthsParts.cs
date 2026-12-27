using System.Collections.Generic;
using UnityEngine;
using Faces = BowserMod.Company.FacilityKit.Faces;
using Random = System.Random;

namespace BowserMod.Company
{
    /// <summary>Materiais e peças repetidas das profundezas (as mesmas do bloco C, no mesmo kit).</summary>
    internal partial class DepthsManager
    {
        private Material concrete, darkConcrete, cellConcrete, steel, rusty, door, grate, subfloor, yellow, yellowPipe, bars, cage, corrugated,
            rubber, crate, chain, hazard, paint, floorYellow, black, monolith, redGlass, tube, screenGreen, screenTeal, ledRed, orangeGlow, obsGlass, redRing;
        private int kitLayer;
        private string kitTag;
        private Material[] screens;
        private Material deskMetal;

        /// <summary>
        /// Escala dos objetos soltos: o funcionário do jogo tem uns 2,5 m (as portas do jogo têm 3,22 m), então console,
        /// caixa e barreira do tamanho "real" ficavam baixos demais.
        /// </summary>
        private const float Prop = 1.35f;

        /// <summary>Áreas do módulo atual (no plano xz do quadro) que ficam livres: escadas, pés de escada, passagens.</summary>
        private readonly List<Rect> keepClear = new List<Rect>();

        private static Rect RectOf(Vector3 a, Vector3 b) =>
            Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.z, b.z), Mathf.Max(a.x, b.x), Mathf.Max(a.z, b.z));

        private void Keep(Vector3 a, Vector3 b) => keepClear.Add(RectOf(a, b));

        /// <summary>O retângulo de a até b não encosta em nada reservado? (Se sim, reserva ele também.)</summary>
        /// <summary>Meia-largura da sala sendo montada (nada pode passar da parede); corredores: sem limite.</summary>
        private float rhx = float.MaxValue, rhz = float.MaxValue;
        /// <summary>O "half" que o construtor da sala recebeu: ajudantes que recebem exatamente ele usam a distância real do lado.</summary>
        private float nominalHalf = float.NaN;
        private DepthsNode curNode;

        /// <summary>Distância do centro até a parede do lado d (sala sendo montada).</summary>
        private float H(int d) => (d & 1) == 0 ? rhz : rhx;

        /// <summary>Meio comprimento da parede do lado d (até os cantos).</summary>
        private float HU(int d) => (d & 1) == 0 ? rhx : rhz;

        /// <summary>Ajudantes de parede: se receberam o half da sala, valem para a distância real desse lado.</summary>
        private float Wd(int d, float half) => !float.IsNaN(nominalHalf) && Mathf.Abs(half - nominalHalf) < 0.0005f ? H(d) : half;

        /// <summary>Meio comprimento ao longo da parede d para um ajudante que recebeu <paramref name="half"/> (já convertido por Wd).</summary>
        private float WdU(int d, float half) => Mathf.Abs(half - H(d)) < 0.0005f ? HU(d) : half;

        private void SetRoom(DepthsNode n, float half)
        {
            curNode = n;
            nominalHalf = n == null ? float.NaN : half;
            rhx = n == null ? float.MaxValue : (n.HalfX > 0f ? n.HalfX : half);
            rhz = n == null ? float.MaxValue : (n.HalfZ > 0f ? n.HalfZ : half);
        }

        /// <summary>O retângulo caberia (sem reservar)?</summary>
        private bool Fits(Vector3 a, Vector3 b)
        {
            var r = RectOf(a, b);
            if (r.xMin < -rhx - 0.05f || r.xMax > rhx + 0.05f || r.yMin < -rhz - 0.05f || r.yMax > rhz + 0.05f)
            {
                return false;
            }
            foreach (var c in keepClear)
            {
                if (c.Overlaps(r))
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>Os lados para tentar a peça principal: primeiro os sem porta, depois os outros.</summary>
        private static System.Collections.Generic.IEnumerable<int> SidesClosedFirst(DepthsNode n)
        {
            for (int d = 0; d < 4; d++)
            {
                if (!n.Open[d])
                {
                    yield return d;
                }
            }
            for (int d = 0; d < 4; d++)
            {
                if (n.Open[d])
                {
                    yield return d;
                }
            }
        }

        private static readonly float[] WallOffsets = { 0f, -2.5f, 2.5f, -4.5f, 4.5f, -6.5f, 6.5f };

        private bool Claim(Vector3 a, Vector3 b)
        {
            var r = RectOf(a, b);
            if (r.xMin < -rhx - 0.05f || r.xMax > rhx + 0.05f || r.yMin < -rhz - 0.05f || r.yMax > rhz + 0.05f)
            {
                return false;
            }
            foreach (var c in keepClear)
            {
                if (c.Overlaps(r))
                {
                    return false;
                }
            }
            keepClear.Add(r);
            return true;
        }

        private void Materials()
        {
            concrete = kit.Mat("Cement1", new Color(0.5f, 0.5f, 0.48f), 0.5f);
            darkConcrete = kit.Mat("Cement1", new Color(0.5f, 0.5f, 0.48f), 0.33f);
            cellConcrete = kit.Mat("Cement1", new Color(0.5f, 0.5f, 0.48f), 0.26f);
            steel = kit.TexMat("TexSteel", "TexturesCom_Metal_GalvanizedSteel_Old_512_albedo", new Color(0.36f, 0.37f, 0.39f), new Vector2(0.45f, 0.45f), "DarkSteel");
            rusty = kit.TexMat("TexRust", "RustedMetalAlbedo", new Color(0.75f, 0.68f, 0.64f), new Vector2(0.55f, 0.55f), "RustySteel");
            door = kit.Mat("DoorMetal", new Color(0.6f, 0.6f, 0.62f), 0.7f);
            grate = kit.Mat("CatwalkGrate", new Color(0.45f, 0.45f, 0.45f));
            subfloor = kit.TexMat("TexTread", "MetalTreadplateAlbedo", new Color(0.32f, 0.32f, 0.33f), new Vector2(0.6f, 0.6f), "TreadplateStairs");
            yellow = kit.Mat("YellowSteel", new Color(0.77f, 0.56f, 0.3f));
            yellowPipe = kit.TexMat("TexYellowPipe", "TexturesCom_Metal_SteelBattered_512_albedo", new Color(1f, 0.78f, 0.22f), new Vector2(0.7f, 0.7f), "YellowSteel");
            bars = kit.Mat("SteelBar", new Color(0.38f, 0.38f, 0.38f));
            cage = kit.Mat("LampGrating", new Color(0.48f, 0.48f, 0.48f));
            corrugated = kit.Mat("CorrugatedPlate", new Color(0.5f, 0.42f, 0.38f), 0.6f);
            rubber = kit.Mat("BlackRubber", new Color(0.05f, 0.05f, 0.05f));
            crate = kit.Mat("DirtySmoothSteel", new Color(0.5f, 0.48f, 0.46f), 0.65f);
            chain = kit.Mat("ChainLink", new Color(0.4f, 0.4f, 0.4f));
            hazard = kit.Textured("Hazard", Stencil.Hazard(), false, new Vector2(2.2f, 2.2f));
            paint = kit.Plain("FloorPaint", new Color(0.72f, 0.72f, 0.68f));
            floorYellow = kit.Plain("FloorYellow", new Color(0.78f, 0.6f, 0.12f));
            black = kit.Plain("Keyhole", new Color(0.02f, 0.02f, 0.02f));
            deskMetal = kit.Mat("Desk", new Color(0.36f, 0.36f, 0.37f));
            monolith = kit.Mat("CoalMat", new Color(0.035f, 0.03f, 0.035f), 0.35f);
            redGlass = kit.Glow("RedLamp", new Color(0.85f, 0.08f, 0.04f));
            tube = kit.Glow("Tube", new Color(0.95f, 1f, 1.05f));
            screenGreen = kit.GlowTex("ScreenStatus", ScreenTex.Get(ScreenTex.Kind.Status, 0), 0.9f);
            screenTeal = kit.GlowTex("ScreenWave", ScreenTex.Get(ScreenTex.Kind.Wave, 1), 0.9f);
            screens = new[]
            {
                screenGreen, screenTeal,
                kit.GlowTex("ScreenMap", ScreenTex.Get(ScreenTex.Kind.Map, 0), 0.9f),
                kit.GlowTex("ScreenAlert", ScreenTex.Get(ScreenTex.Kind.Alert, 2), 0.9f),
                kit.GlowTex("ScreenStatusAmber", ScreenTex.Get(ScreenTex.Kind.Status, 2), 0.9f),
            };
            ledRed = kit.Glow("Led", new Color(1.3f, 0.08f, 0.05f));
            orangeGlow = kit.Glow("Furnace", new Color(1.6f, 0.45f, 0.08f));
            obsGlass = kit.Glow("ObservationGlass", new Color(0.05f, 0.08f, 0.1f));
            redRing = kit.Glow("RedRing", new Color(1.2f, 0.06f, 0.03f));
        }

        // ------------------------------------------------------------------ eixos

        public static Vector3 DirVec(int d) => new Vector3(DepthsLayout.Dirs[d].x, 0f, DepthsLayout.Dirs[d].y);

        /// <summary>
        /// Ponto no quadro do módulo a partir de coordenadas de um lado: u = ao longo da parede, v = para fora
        /// (distância do centro), y = altura. Assim cada lado é montado com o mesmo código.
        /// </summary>
        private static Vector3 S(int d, float u, float y, float v)
        {
            switch (d)
            {
                case 0: return new Vector3(u, y, v);
                case 1: return new Vector3(v, y, -u);
                case 2: return new Vector3(-u, y, -v);
                default: return new Vector3(-v, y, u);
            }
        }

        // ------------------------------------------------------------------ casca das salas

        private void Floor(FacilityKit k, float x0, float x1, float z0, float z1)
        {
            k.Collider(V(x0, -0.3f, z0), V(x1, 0f, z1), k.GrateTag);
            k.Box(subfloor, V(x0, -0.3f, z0), V(x1, -0.25f, z1), Faces.PY);
            k.Box(grate, V(x0, -0.02f, z0), V(x1, 0.002f, z1), Faces.PY);
        }

        /// <summary>Piso de concreto liso (com colisão), para salas de máquinas e faixas junto às paredes.</summary>
        private void SolidFloor(FacilityKit k, Material m, float x0, float x1, float z0, float z1, float top = 0f)
        {
            k.Solid(m, V(x0, -0.3f, z0), V(x1, top, z1), Faces.PY);
        }

        /// <summary>Uma parede da sala quadrada (meia-largura <paramref name="half"/>), com o vão da porta se aberta.</summary>
        private void SideWall(FacilityKit k, int d, float half, float height, bool open, Material m, float du = 0f)
        {
            half = Wd(d, half);
            float L = WdU(d, half);
            float a = -L - Wall, b = L + Wall, v0 = half, v1 = half + Wall, top = height + Wall;
            if (!open)
            {
                k.Solid(m, S(d, a, -0.4f, v0), S(d, b, top, v1));
                return;
            }
            k.Solid(m, S(d, a, -0.4f, v0), S(d, du - DoorHalf, top, v1));
            k.Solid(m, S(d, du + DoorHalf, -0.4f, v0), S(d, b, top, v1));
            k.Solid(m, S(d, du - DoorHalf, DoorTop, v0), S(d, du + DoorHalf, top, v1));
            k.Solid(m, S(d, du - DoorHalf, -0.4f, v0), S(d, du + DoorHalf, 0f, v1));
        }

        /// <summary>Moldura da passagem (dos dois lados da parede), código do setor em cima e as lâmpadas vermelhas.</summary>
        private void Doorway(FacilityKit k, int d, float half, string code, int seed, float du = 0f)
        {
            half = Wd(d, half);
            // tudo da passagem deslocado para onde a porta está nesta parede
            Vector3 S(int dd, float u, float y, float v) => DepthsManager.S(dd, u + du, y, v);
            var inward = -DirVec(d);
            float vi = half, vo = half + Wall;
            foreach (var (va, vb, n) in new[] { (vi - 0.15f, vi, inward), (vo, vo + 0.15f, -inward) })
            {
                k.Solid(steel, S(d, -DoorHalf - 0.3f, 0f, va), S(d, -DoorHalf, DoorTop, vb));
                k.Solid(steel, S(d, DoorHalf, 0f, va), S(d, DoorHalf + 0.3f, DoorTop, vb));
                k.Box(hazard, S(d, -DoorHalf - 0.3f, DoorTop, va), S(d, DoorHalf + 0.3f, DoorTop + 0.38f, vb));
                k.Box(hazard, S(d, -DoorHalf - 0.3f, 0.02f, va - 0.002f), S(d, -DoorHalf, 1.2f, va));
            }
            k.Box(hazard, S(d, -DoorHalf, -0.02f, vi - 0.9f), S(d, DoorHalf, 0.006f, vi), Faces.PY);
            // placa com o código (do lado de dentro e do lado do corredor)
            k.Box(steel, S(d, -0.9f, DoorTop + 0.6f, vi - 0.06f), S(d, 0.9f, DoorTop + 1.25f, vi));
            k.Label(code, S(d, 0f, DoorTop + 0.925f, vi - 0.064f), inward, 1.45f, Ink, seed);
            k.Box(steel, S(d, -0.9f, DoorTop + 0.6f, vo), S(d, 0.9f, DoorTop + 1.25f, vo + 0.06f));
            k.Label(code, S(d, 0f, DoorTop + 0.925f, vo + 0.064f), -inward, 1.45f, Ink, seed + 1);
            RedLamp(k, S(d, -DoorHalf - 0.75f, DoorTop + 0.35f, vi), inward);
            RedLamp(k, S(d, DoorHalf + 0.75f, DoorTop + 0.35f, vi), inward);
            k.Point(S(d, 0f, DoorTop + 0.2f, vi - 1.0f), Red, RedCandela, 7f, false);
        }

        /// <summary>Porta de setor lacrada (lado sem ligação), como as A-01..D-04 da referência 5.</summary>
        private void SealedDoor(FacilityKit k, int d, float half, string code, int seed)
        {
            half = Wd(d, half);
            var inward = -DirVec(d);
            float v = half;
            k.Box(steel, S(d, -1.9f, 0f, v - 0.2f), S(d, 1.9f, 4.4f, v));
            k.Box(door, S(d, -1.55f, 0f, v - 0.28f), S(d, -0.02f, 3.9f, v - 0.2f));
            k.Box(door, S(d, 0.02f, 0f, v - 0.28f), S(d, 1.55f, 3.9f, v - 0.2f));
            k.Box(hazard, S(d, -1.55f, 0.05f, v - 0.29f), S(d, 1.55f, 0.6f, v - 0.28f));
            k.Box(steel, S(d, -1.4f, 1.9f, v - 0.31f), S(d, 1.4f, 2.0f, v - 0.28f));
            k.Label(code, S(d, 0f, 3.1f, v - 0.285f), inward, 1.5f, Ink, seed);
            k.Box(steel, S(d, 2.1f, 1.4f, v - 0.12f), S(d, 2.45f, 1.9f, v));
            k.Box(ledRed, S(d, 2.2f, 1.75f, v - 0.125f), S(d, 2.3f, 1.83f, v - 0.12f));
            k.Collider(S(d, -1.9f, 0f, v - 0.3f), S(d, 1.9f, 4.4f, v));
            RedLamp(k, S(d, 0f, 4.75f, v), inward);
        }

        private void Ceiling(FacilityKit k, float half, float height)
        {
            float hx = half == nominalHalf ? rhx : half, hz = half == nominalHalf ? rhz : half;
            k.Solid(darkConcrete, V(-hx - Wall, height, -hz - Wall), V(hx + Wall, height + Wall, hz + Wall));
        }

        /// <summary>Cantos cortados da sala (chanfro diagonal ou recorte quadrado), com colisão; a área fica reservada.</summary>
        private void Cuts(FacilityKit k, DepthsNode n, float height, Material m)
        {
            if (n.CutMask == 0 || n.Cut <= 0f)
            {
                return;
            }
            for (int i = 0; i < 4; i++)
            {
                if ((n.CutMask & (1 << i)) == 0)
                {
                    continue;
                }
                int j = (i + 1) % 4;
                var corner = DirVec(i) * H(i) + DirVec(j) * H(j);
                float c = n.Cut;
                if (n.Notch)
                {
                    var a = corner - DirVec(i) * c - DirVec(j) * c;
                    k.Solid(m, Vector3.Min(a, corner) + V(0f, -0.4f, 0f), Vector3.Max(a, corner) + V(0f, height + Wall + 0.4f, 0f));
                    k.Box(hazard, Vector3.Min(a, corner) - V(0.02f, 0f, 0.02f), Vector3.Max(a, corner) + V(0.02f, 0.25f, 0.02f));
                    Keep(a - (DirVec(i) + DirVec(j)) * 0.3f, corner);
                }
                else
                {
                    var p1 = corner - DirVec(j) * c;
                    var p2 = corner - DirVec(i) * c;
                    var mid = (p1 + p2) / 2f;
                    var along = (p2 - p1).normalized;
                    var outN = (DirVec(i) + DirVec(j)).normalized;
                    var rot = Quaternion.LookRotation(outN);
                    var size = V((p2 - p1).magnitude + 1.2f, height + Wall + 0.8f, 1.0f);
                    var center = mid + outN * 0.5f + Vector3.up * (size.y / 2f - 0.4f);
                    k.RotBox(m, center, rot, size);
                    RotCollider(k, center, rot, size);
                    k.RotBox(hazard, mid - outN * 0.01f + Vector3.up * 0.12f, rot, V((p2 - p1).magnitude, 0.25f, 0.04f));
                    Keep(corner - (DirVec(i) + DirVec(j)) * (c * 0.75f), corner);
                }
            }
        }

        /// <summary>Casca inteira: piso de grade, paredes, teto, passagens (com código) e portas lacradas nos lados fechados.</summary>
        private void Shell(FacilityKit k, DepthsNode n, float half, float height, Material wall, bool sealedDoors, int skipSide = -1, float pit = 0f)
        {
            if (pit > 0f)
            {
                // piso com um buraco quadrado no meio (o poço da sala acústica)
                Floor(k, -half, half, -half, -pit);
                Floor(k, -half, half, pit, half);
                Floor(k, -half, -pit, -pit, pit);
                Floor(k, pit, half, -pit, pit);
            }
            else
            {
                Floor(k, -rhx, rhx, -rhz, rhz);
            }
            Ceiling(k, half, height);
            for (int d = 0; d < 4; d++)
            {
                float hd = Wd(d, half);
                bool open = n.Open[d] || d == skipSide;
                float du = n.Open[d] ? n.DoorU[d] : 0f;
                SideWall(k, d, hd, height, open, wall, du);
                if (n.Open[d])
                {
                    Doorway(k, d, hd, $"{n.Sector}-{d + 1:00}", 700 + n.Index * 8 + d * 2, du);
                    Keep(S(d, du - DoorHalf - 0.6f, 0f, hd - 7f), S(d, du + DoorHalf + 0.6f, 0f, hd));
                }
                else if (sealedDoors && d != skipSide)
                {
                    Keep(S(d, -2.6f, 0f, hd - 3f), S(d, 2.6f, 0f, hd));
                    SealedDoor(k, d, hd, $"{(char)('A' + (n.Index + d) % 8)}-{10 + n.Index * 4 + d:00}", 900 + n.Index * 8 + d);
                }
            }
            Cuts(k, n, height, wall);
        }

        // ------------------------------------------------------------------ peças

        /// <summary>Lâmpada vermelha com grade, presa numa superfície (n = para fora da superfície, num eixo).</summary>
        private void RedLamp(FacilityKit k, Vector3 c, Vector3 n)
        {
            var t = Vector3.Cross(Vector3.up, n).normalized;
            void Ab(Material m, float d0, float d1, float halfT, float y0, float y1)
            {
                var p0 = c + n * d0 - t * halfT;
                var p1 = c + n * d1 + t * halfT;
                p0.y = c.y + y0;
                p1.y = c.y + y1;
                k.Box(m, p0, p1);
            }
            Ab(steel, 0f, 0.05f, 0.12f, -0.15f, 0.15f);
            Ab(redGlass, 0.05f, 0.19f, 0.07f, -0.1f, 0.1f);
            Ab(cage, 0.05f, 0.21f, 0.09f, 0.1f, 0.12f);
            Ab(cage, 0.05f, 0.21f, 0.09f, -0.12f, -0.1f);
        }

        /// <summary>Corrimão amarelo de a até b (no nível do piso), com colisão.</summary>
        private void Railing(FacilityKit k, Vector3 a, Vector3 b)
        {
            var d = b - a;
            if (d.sqrMagnitude < 0.01f)
            {
                return;
            }
            var side = Vector3.Cross(Vector3.up, d.normalized);
            int count = Mathf.Max(1, Mathf.CeilToInt(d.magnitude / 1.8f));
            for (int i = 0; i <= count; i++)
            {
                var p = a + d * ((float)i / count);
                k.Box(yellow, p + V(-0.03f, 0f, -0.03f), p + V(0.03f, RailHeight, 0.03f));
            }
            k.Beam(yellow, a + Vector3.up * RailHeight, b + Vector3.up * RailHeight, 0.07f);
            k.Beam(yellow, a + Vector3.up * (RailHeight * 0.52f), b + Vector3.up * (RailHeight * 0.52f), 0.05f);
            var dir = d.normalized;
            if (Mathf.Abs(dir.x) > 0.01f && Mathf.Abs(dir.z) > 0.01f)
            {
                // corrimão na diagonal (cantos da contenção): a caixa alinhada aos eixos virava um bloco invisível
                // cobrindo o canto inteiro; aqui o colisor segue o corrimão
                RotCollider(k, (a + b) / 2f + Vector3.up * (RailHeight / 2f), Quaternion.LookRotation(dir), V(0.12f, RailHeight, d.magnitude));
            }
            else
            {
                k.Collider(a - side * 0.06f, b + side * 0.06f + Vector3.up * RailHeight);
            }
        }

        /// <summary>Passarela de grade num retângulo (piso em y), com colisão e vigas de apoio na parede.</summary>
        private void Walkway(FacilityKit k, float x0, float x1, float z0, float z1, float y)
        {
            k.Box(grate, V(x0, y - 0.08f, z0), V(x1, y, z1), Faces.PY | Faces.NY);
            k.Collider(V(x0, y - 0.12f, z0), V(x1, y, z1), k.GrateTag);
            k.Box(steel, V(x0, y - 0.25f, z0), V(x1, y - 0.08f, z0 + 0.1f));
            k.Box(steel, V(x0, y - 0.25f, z1 - 0.1f), V(x1, y - 0.08f, z1));
        }

        /// <summary>Luminária fria pendurada (dois tubos), ao longo de x ou de z.</summary>
        private void Fixture(FacilityKit k, Vector3 p, float ceiling, bool alongX)
        {
            Vector3 A(float a, float y, float b) => alongX ? V(p.x + b, y, p.z + a) : V(p.x + a, y, p.z + b);
            k.Box(steel, A(-0.2f, p.y + 0.02f, -1.0f), A(0.2f, p.y + 0.14f, 1.0f));
            k.Box(tube, A(-0.13f, p.y - 0.03f, -0.92f), A(-0.07f, p.y + 0.02f, 0.92f));
            k.Box(tube, A(0.07f, p.y - 0.03f, -0.92f), A(0.13f, p.y + 0.02f, 0.92f));
            foreach (float dz in new[] { -0.8f, 0.8f })
            {
                k.Box(steel, A(-0.01f, p.y + 0.14f, dz - 0.01f), A(0.01f, ceiling, dz + 0.01f));
            }
            k.Spot(V(p.x, p.y - 0.15f, p.z), Vector3.down, Cold, TubeCandela, 24f, 150f, false);
        }

        /// <summary>
        /// Console com tampo inclinado e telas (na escala do jogador), de frente para <paramref name="d"/> (num eixo):
        /// quem usa fica do lado +d. Não aparece se cair numa área livre (escada, passagem).
        /// </summary>
        private bool Console(FacilityKit k, Vector3 c, int d, float width, Random rng)
        {
            var f = DirVec(d);
            var r = Vector3.Cross(Vector3.up, f);
            const float depth = 0.48f * Prop, deskH = 0.95f * Prop;
            Vector3 P(float u, float y, float v) => c + r * u + Vector3.up * y + f * v;
            if (!Claim(P(-width / 2f - 0.2f, 0f, -depth - 0.1f), P(width / 2f + 0.2f, 0f, depth + 0.9f)))
            {
                return false;
            }
            k.Box(deskMetal, P(-width / 2f, 0f, -depth), P(width / 2f, deskH, depth));
            k.Box(steel, P(-width / 2f + 0.05f, 0f, depth - 0.02f), P(width / 2f - 0.05f, 0.12f, depth + 0.02f));
            k.RotBox(deskMetal, P(0f, deskH + 0.08f, 0.08f), Quaternion.LookRotation(f) * Quaternion.Euler(-22f, 0f, 0f), V(width, 0.07f, depth * 1.7f));
            // painel de trás onde os monitores ficam presos (antes eles flutuavam em cima da mesa)
            k.Box(deskMetal, P(-width / 2f, deskH, -depth), P(width / 2f, deskH + 0.85f, -depth + 0.12f));
            int count = Mathf.Max(1, Mathf.RoundToInt(width / 0.75f));
            for (int i = 0; i < count; i++)
            {
                float u = -width / 2f + (i + 0.5f) * width / count;
                k.Box(steel, P(u - 0.32f, deskH + 0.22f, -depth + 0.12f), P(u + 0.32f, deskH + 0.77f, -depth + 0.2f));
                k.Quad(screens[rng.Next(screens.Length)], P(u, deskH + 0.495f, -depth + 0.205f), f, 0.56f, 0.42f);
            }
            k.Box(ledRed, P(width / 2f - 0.22f, deskH + 0.1f, 0.2f), P(width / 2f - 0.17f, deskH + 0.13f, 0.25f));
            k.Collider(P(-width / 2f, 0f, -depth), P(width / 2f, deskH + 0.85f, depth));
            return true;
        }

        /// <summary>Caixa de metal (tamanho já multiplicado pela escala); devolve a altura do topo, ou -1 se não coube.</summary>
        private float Crate(FacilityKit k, Vector3 floor, Vector3 size, bool stacked = false)
        {
            size *= Prop;
            var a = floor + V(-size.x / 2f, 0f, -size.z / 2f);
            var b = floor + V(size.x / 2f, size.y, size.z / 2f);
            if (!stacked && !Claim(a - V(0.3f, 0f, 0.3f), b + V(0.3f, 0f, 0.3f)))
            {
                return -1f;
            }
            k.Solid(crate, a, b);
            k.Box(steel, floor + V(-size.x / 2f - 0.01f, size.y * 0.45f, -size.z / 2f - 0.01f), floor + V(size.x / 2f + 0.01f, size.y * 0.55f, size.z / 2f + 0.01f));
            return floor.y + size.y;
        }

        /// <summary>Caixas do jogo (amarrada ou de papelão) ou, se não acharem lugar/modelo, uma caixa e outra menor em cima.</summary>
        private void CrateStack(FacilityKit k, Vector3 floor, Random rng)
        {
            int d = rng.Next(4);
            switch (rng.Next(3))
            {
                case 0:
                    if (Vanilla(k, "RopedCrateLOD0", "RopedCrateMat", floor, d, 1.35f))
                    {
                        return;
                    }
                    break;
                case 1:
                    if (Vanilla(k, "Cube.000", "CardboardBox", floor, d, 1.5f))
                    {
                        return;
                    }
                    break;
                default:
                    if (Vanilla(k, "Cube.002", "CardboardBox", floor, d, 1.7f))
                    {
                        return;
                    }
                    break;
            }
            float top = Crate(k, floor, V(1.1f, 0.9f, 1.0f));
            if (top > 0f && rng.NextDouble() < 0.6)
            {
                Crate(k, V(floor.x + 0.08f, top, floor.z + 0.05f), V(0.75f, 0.6f, 0.75f), stacked: true);
            }
        }

        /// <summary>Barreira de concreto com faixas de perigo (como as da referência 5), deitada ao longo de x ou z.</summary>
        private void Barrier(FacilityKit k, Vector3 floor, bool alongX)
        {
            Vector3 A(float a, float y, float b) => alongX ? floor + V(b, y, a) : floor + V(a, y, b);
            const float len = 1.0f * Prop, wide = 0.32f * Prop, h = 0.95f * Prop;
            if (!Claim(A(-wide - 0.4f, 0f, -len - 0.4f), A(wide + 0.4f, 0f, len + 0.4f)))
            {
                return;
            }
            k.Box(concrete, A(-wide, 0f, -len), A(wide, 0.32f * Prop, len));
            k.Box(hazard, A(-wide * 0.62f, 0.32f * Prop, -len), A(wide * 0.62f, 0.85f * Prop, len));
            k.Box(concrete, A(-wide * 0.44f, 0.85f * Prop, -len), A(wide * 0.44f, h, len));
            k.Collider(A(-wide, 0f, -len), A(wide, h, len));
        }

        /// <summary>Colisor girado (o kit só faz caixas alinhadas): rampas de escada, grades da gaiola.</summary>
        private void RotCollider(FacilityKit k, Vector3 center, Quaternion rot, Vector3 size, string tag = null)
        {
            var go = new GameObject("Col");
            go.transform.SetParent(k.Root, false);
            go.transform.localPosition = center;
            go.transform.localRotation = rot;
            go.layer = kitLayer;
            try
            {
                go.tag = tag ?? kitTag;
            }
            catch (UnityException)
            {
            }
            go.AddComponent<BoxCollider>().size = size;
        }

        public const float StepRise = 0.3f, StepTread = 0.45f;

        public static float StairRun(float rise) => Mathf.CeilToInt(rise / StepRise) * StepTread;

        /// <summary>
        /// Escada de degraus de aço de <paramref name="bottom"/> (chão) subindo na direção <paramref name="d"/> até a
        /// altura <paramref name="rise"/>, com corrimãos e uma rampa invisível por baixo (anda-se sem tropeçar). Reserva
        /// a área dela e um pé de escada de 2 m.
        /// </summary>
        private void Stairs(FacilityKit k, Vector3 bottom, int d, float rise, float width)
        {
            int steps = Mathf.CeilToInt(rise / StepRise);
            float step = rise / steps;
            float run = steps * StepTread;
            var f = DirVec(d);
            var r = Vector3.Cross(Vector3.up, f);
            Keep(bottom - f * 2.2f - r * (width / 2f + 0.4f), bottom + f * run + r * (width / 2f + 0.4f));
            for (int i = 0; i < steps; i++)
            {
                var c = bottom + f * (StepTread * (i + 0.5f)) + Vector3.up * (step * (i + 1) - 0.05f);
                k.RotBox(grate, c, Quaternion.LookRotation(f), V(width, 0.08f, StepTread + 0.03f));
                k.RotBox(steel, c + Vector3.down * 0.1f + f * (StepTread / 2f), Quaternion.LookRotation(f), V(width, 0.12f, 0.05f));
            }
            foreach (float s in new[] { -1f, 1f })
            {
                var a = bottom + r * (s * width / 2f);
                k.Beam(steel, a, a + f * run + Vector3.up * rise, 0.14f);
                k.Beam(yellow, a + Vector3.up * RailHeight * 0.75f, a + f * run + Vector3.up * (rise + RailHeight * 0.75f), 0.07f);
                for (int i = 0; i <= 4; i++)
                {
                    var p = a + (f * run + Vector3.up * rise) * (i / 4f);
                    k.Box(yellow, p + V(-0.035f, 0f, -0.035f), p + V(0.035f, RailHeight * 0.75f, 0.035f));
                }
            }
            float len = Mathf.Sqrt(run * run + rise * rise);
            float angle = Mathf.Atan2(rise, run) * Mathf.Rad2Deg;
            var rot = Quaternion.LookRotation(f) * Quaternion.Euler(-angle, 0f, 0f);
            var mid = bottom + f * (run / 2f) + Vector3.up * (rise / 2f);
            // rampa: a face de cima passa pela quina dos degraus
            RotCollider(k, mid + Vector3.up * (step * 0.5f) + rot * V(0f, -0.08f, 0f), rot, V(width, 0.16f, len), k.GrateTag);
            foreach (float s in new[] { -1f, 1f })
            {
                RotCollider(k, mid + r * (s * (width / 2f + 0.06f)) + Vector3.up * 0.9f, rot, V(0.1f, 1.8f, len), null);
            }
        }

        /// <summary>
        /// Passarela junto à parede do lado <paramref name="d"/> (piso de u0 a u1), corrimão na borda de dentro de r0 a r1
        /// com vãos (centro, largura) e, se <paramref name="stairU"/> não for NaN, a escada subindo de frente para a
        /// parede até a borda da passarela (com o vão dela no corrimão).
        /// </summary>
        private void WalkwaySide(FacilityKit k, int d, float half, float ww, float wy, float u0, float u1, float r0, float r1,
            float stairU, float stairW, params float[] gaps)
        {
            half = Wd(d, half);
            var a = S(d, u0, wy, half - ww);
            var b = S(d, u1, wy, half);
            Walkway(k, Mathf.Min(a.x, b.x), Mathf.Max(a.x, b.x), Mathf.Min(a.z, b.z), Mathf.Max(a.z, b.z), wy);
            var holes = new List<(float, float)>();
            for (int i = 0; i + 1 < gaps.Length; i += 2)
            {
                holes.Add((gaps[i] - gaps[i + 1] / 2f - 0.1f, gaps[i] + gaps[i + 1] / 2f + 0.1f));
            }
            if (!float.IsNaN(stairU))
            {
                holes.Add((stairU - stairW / 2f - 0.1f, stairU + stairW / 2f + 0.1f));
                Stairs(k, S(d, stairU, 0f, half - ww - StairRun(wy)), d, wy, stairW);
            }
            holes.Sort((x, y) => x.Item1.CompareTo(y.Item1));
            float u = r0;
            foreach (var (h0, h1) in holes)
            {
                if (h1 <= u || h0 >= r1)
                {
                    continue;
                }
                if (h0 - u > 0.3f)
                {
                    Railing(k, S(d, u, wy, half - ww), S(d, h0, wy, half - ww));
                }
                u = Mathf.Max(u, h1);
            }
            if (r1 - u > 0.3f)
            {
                Railing(k, S(d, u, wy, half - ww), S(d, r1, wy, half - ww));
            }
            // vigas embaixo, presas na parede
            for (float x = u0 + 2.5f; x < u1 - 1.5f; x += 4.5f)
            {
                k.Beam(steel, S(d, x, wy - 1.3f, half), S(d, x, wy - 0.25f, half - ww + 0.2f), 0.1f);
            }
            // luz ao longo da passarela (lá de baixo dá para ver que ela existe e aonde vai)
            float len = u1 - u0;
            int lamps = Mathf.Max(1, Mathf.RoundToInt(len / 9f));
            for (int i = 0; i < lamps; i++)
            {
                float lu = u0 + (i + 0.5f) * len / lamps;
                k.Box(steel, S(d, lu - 0.3f, wy + 2.55f, half - 0.12f), S(d, lu + 0.3f, wy + 2.7f, half));
                k.Box(tube, S(d, lu - 0.25f, wy + 2.5f, half - 0.1f), S(d, lu + 0.25f, wy + 2.55f, half - 0.02f));
                k.Point(S(d, lu, wy + 2.2f, half - 0.8f), Cold, 140f, 8f, false);
            }
        }

        /// <summary>
        /// Destino da passarela: porta de manutenção na parede, na altura dela (lacrada por enquanto: o que tem atrás
        /// vem depois), com placa, lâmpada vermelha e um painel ao lado.
        /// </summary>
        private void CatwalkDoor(FacilityKit k, int d, float half, float wy, float u, string code, int seed)
        {
            half = Wd(d, half);
            var inward = -DirVec(d);
            k.Box(steel, S(d, u - CellDoorHalf - 0.15f, wy, half - 0.15f), S(d, u + CellDoorHalf + 0.15f, wy + CellDoorTop + 0.15f, half));
            k.Box(door, S(d, u - CellDoorHalf, wy, half - 0.22f), S(d, u + CellDoorHalf, wy + CellDoorTop, half - 0.15f));
            k.Box(hazard, S(d, u - CellDoorHalf, wy + 0.02f, half - 0.225f), S(d, u + CellDoorHalf, wy + 0.4f, half - 0.22f));
            k.Box(steel, S(d, u - 0.12f, wy + 1.4f, half - 0.3f), S(d, u + 0.12f, wy + 1.55f, half - 0.22f));
            k.Label(code, S(d, u, wy + 2.75f, half - 0.226f), inward, 1.1f, Ink, seed);
            k.Collider(S(d, u - CellDoorHalf, wy, half - 0.25f), S(d, u + CellDoorHalf, wy + CellDoorTop, half));
            k.Box(steel, S(d, u + CellDoorHalf + 0.35f, wy + 1.3f, half - 0.12f), S(d, u + CellDoorHalf + 0.75f, wy + 1.9f, half));
            k.Box(ledRed, S(d, u + CellDoorHalf + 0.5f, wy + 1.65f, half - 0.125f), S(d, u + CellDoorHalf + 0.6f, wy + 1.75f, half - 0.12f));
            RedLamp(k, S(d, u, wy + CellDoorTop + 0.45f, half), inward);
        }

        /// <summary>
        /// Um objeto de verdade do jogo (CompanyProps) com a base em <paramref name="floor"/> (quadro do módulo), de frente
        /// para <paramref name="d"/>; só se couber fora das áreas reservadas (aí reserva o lugar dele).
        /// </summary>
        private bool Vanilla(FacilityKit k, string mesh, string material, Vector3 floor, int d, float wantHeight, float margin = 0.35f, float lift = 0f)
        {
            var t = CompanyProps.Get(mesh, material);
            if (t == null)
            {
                return false;
            }
            float scale = CompanyProps.ScaleFor(t, wantHeight);
            bool swap = d % 2 == 1;
            float ex = (swap ? t.Bounds.size.z : t.Bounds.size.x) * scale / 2f + margin;
            float ez = (swap ? t.Bounds.size.x : t.Bounds.size.z) * scale / 2f + margin;
            if (!Claim(floor - V(ex, 0f, ez), floor + V(ex, 0f, ez)))
            {
                return false;
            }
            CompanyProps.Spawn(t, k.Root, floor + Vector3.up * lift, d * 90f, scale, kitLayer, kitTag, out _);
            return true;
        }

        /// <summary>
        /// Objeto do jogo preso na parede do lado <paramref name="d"/> da sala (meia-largura <paramref name="half"/>), na
        /// posição <paramref name="u"/> ao longo dela: costas encostadas na parede, frente para dentro, base em <paramref name="lift"/>.
        /// </summary>
        private bool WallVanilla(FacilityKit k, string mesh, string material, int d, float half, float u, float wantHeight, float lift = 0f)
        {
            half = Wd(d, half);
            var t = CompanyProps.Get(mesh, material);
            if (t == null)
            {
                return false;
            }
            float scale = CompanyProps.ScaleFor(t, wantHeight);
            CompanyProps.WallFacing(t, out bool thinIsX, out float front);
            float depth = (thinIsX ? t.Bounds.size.x : t.Bounds.size.z) * scale;
            float width = (thinIsX ? t.Bounds.size.z : t.Bounds.size.x) * scale;
            var inward = -DirVec(d);
            // giro que leva a frente do modelo (+-x ou +-z local) para "inward"
            var localFront = thinIsX ? new Vector3(front, 0f, 0f) : new Vector3(0f, 0f, front);
            float yaw = Quaternion.FromToRotation(localFront, inward).eulerAngles.y;
            yaw = Mathf.Round(yaw / 90f) * 90f;
            var floor = S(d, u, 0f, half - depth / 2f - 0.02f);
            var a = S(d, u - width / 2f - 0.1f, 0f, half - depth - 0.5f);
            var b = S(d, u + width / 2f + 0.1f, 0f, half);
            if (!Claim(a, b))
            {
                return false;
            }
            CompanyProps.Spawn(t, k.Root, floor + Vector3.up * lift, yaw, scale, kitLayer, kitTag, out _);
            return true;
        }

        /// <summary>
        /// Escada de mão de verdade (a do jogo: InteractTrigger com isLadder), presa numa face virada para
        /// <paramref name="facing"/> (num eixo), da base <paramref name="bottom"/> até a altura <paramref name="top"/>,
        /// saindo em <paramref name="exit"/> (em cima). Mario e Leon também sobem (patches de escada do mod).
        /// </summary>
        private void Ladder(FacilityKit k, Vector3 bottom, Vector3 facing, float top, Vector3 exit)
        {
            var r = Vector3.Cross(Vector3.up, facing);
            const float w = 0.9f;
            // trilhos e degraus (o funcionário tem ~2,5 m: degrau a cada 0,4 m)
            foreach (float s in new[] { -1f, 1f })
            {
                var p = bottom + r * (s * w / 2f);
                k.Box(yellow, p - r * 0.04f - facing * 0.02f, p + r * 0.04f + facing * 0.08f + Vector3.up * (top + 1.3f));
            }
            for (float y = 0.4f; y < top + 1.0f; y += 0.4f)
            {
                k.Beam(yellow, bottom + r * (-w / 2f) + facing * 0.03f + Vector3.up * y, bottom + r * (w / 2f) + facing * 0.03f + Vector3.up * y, 0.05f);
            }
            Transform Node(string name, Vector3 local)
            {
                var t = new GameObject(name).transform;
                t.SetParent(k.Root, false);
                t.localPosition = local;
                t.localRotation = Quaternion.LookRotation(-facing);
                return t;
            }
            var stand = bottom + facing * 0.55f;
            var trigger = DrillFx.Trigger(k.Root, "BowserMod.Ladder", bottom + facing * 0.25f + Vector3.up * ((top + 1.2f) / 2f), V(1.0f, top + 1.2f, 0.5f), 0f, null);
            trigger.holdInteraction = false;
            trigger.isLadder = true;
            trigger.interactable = true;
            trigger.hidePlayerItem = true;
            trigger.animationWaitTime = 0.5f;
            trigger.hoverTip = "Climb : [E]";
            trigger.topOfLadderPosition = Node("LadderTop", exit);
            trigger.bottomOfLadderPosition = Node("LadderBottom", bottom + facing * 1.0f);
            trigger.ladderHorizontalPosition = Node("LadderHorizontal", stand);
            trigger.ladderPlayerPositionNode = Node("LadderNode", stand);
        }

        /// <summary>Luz de enchimento fraca e larga no meio da sala (as salas eram escuras demais).</summary>
        private void Fill(FacilityKit k, Vector3 at, float range)
        {
            k.Point(at, new Color(0.85f, 0.9f, 1f), 480f, range, false);
        }
    }
}

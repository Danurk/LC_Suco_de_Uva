using UnityEngine;
using Faces = BowserMod.Company.FacilityKit.Faces;
using Random = System.Random;

namespace BowserMod.Company
{
    /// <summary>Estilos das portas de enfeite (props.txt: industrial, clínica, administrativa, blindada, hermética...).</summary>
    internal enum DoorStyle
    {
        Industrial,
        Clinical,
        Admin,
        Blast,
        Hermetic,
        Containment,
        Maintenance,
        Residential,
    }

    /// <summary>
    /// Kit das salas das referências de 3/12 e da lista tools/company/refs/props.txt: materiais novos, ajudas para
    /// montar objetos virados para um lado, revestimento de parede/piso/teto, colunas, portas de enfeite, letreiros,
    /// iluminação e infraestrutura (luminária pendente, refletor, barra de led, ventilador, manômetro, placa de direção,
    /// câmera de parede, interfone, sensor, HVAC), ambientação (carrinho de carga, escada portátil, cabo solto, mangueira,
    /// corrente, barril, lona, chapa quebrada, peças, pôster, mancha de óleo, vidro quebrado, contêiner) e áreas de apoio
    /// (cama, colchão, micro-ondas, geladeira, bebedouro, carrinho de limpeza, mesa de reunião, divisória, quadro branco).
    /// </summary>
    internal partial class DepthsManager
    {
        private Material tileWhite, tileWall, tileGray, raisedFloorMat, woodFloorMat, furnWood, wallpaperMat, rugMat, paintingMat, targetMat,
            acousticMat, mossFloorMat, fakeWindowMat, entityViewMat, tentacleMat, glassStreak, glassCrack, sootMat, rackLedMat, posterA, posterB,
            dialGauge, dialExposure, dialClock, waterMat, tvStatic, leafGreen, leafPurple, leafTealGlow, specimenCyan;
        private Material violetGlow, cyanGlow, greenGlow, purpleGlow, amberGlow, uvGlow, growGlow, warmGlow, fungiGlow, waterGlow;
        private Material brass, beige, brownStripe, orangeStripe, olive, whitePanel, fabricBeige, fabricRed, fabricGray, rock, rootWood, vineMat,
            mossMat, cream, oil, screenWaveAmber, screenMapCyan, screenStatusCyan, plantScreen;

        private void KitMaterials()
        {
            tileWhite = kit.Textured("TileWhite", RoomTex.Tiles("White", new Color(0.86f, 0.88f, 0.88f), new Color(0.55f, 0.58f, 0.58f)), false, new Vector2(0.5f, 0.5f));
            tileWall = kit.Textured("TileWall", RoomTex.Tiles("Wall", new Color(0.88f, 0.9f, 0.9f), new Color(0.62f, 0.64f, 0.64f)), false, new Vector2(0.8f, 0.8f));
            tileGray = kit.Textured("TileGray", RoomTex.Tiles("Gray", new Color(0.58f, 0.6f, 0.6f), new Color(0.35f, 0.36f, 0.36f), 2), false, new Vector2(0.4f, 0.4f));
            raisedFloorMat = kit.Textured("RaisedFloor", RoomTex.RaisedFloor(), false, new Vector2(0.83f, 0.83f));
            woodFloorMat = kit.Textured("WoodFloor", RoomTex.WoodFloor(), false, new Vector2(0.4f, 0.4f));
            furnWood = kit.Textured("FurnitureWood", RoomTex.FurnitureWood(), false, new Vector2(0.8f, 0.8f));
            wallpaperMat = kit.Textured("Wallpaper", RoomTex.Wallpaper(), false, new Vector2(0.8f, 0.8f));
            rugMat = kit.Textured("Rug", RoomTex.Rug(), false, Vector2.one);
            paintingMat = kit.Textured("Painting", RoomTex.Painting(), false, Vector2.one);
            targetMat = kit.Textured("Target", RoomTex.Target(), false, Vector2.one);
            acousticMat = kit.Textured("AcousticPanel", RoomTex.AcousticPanel(), false, new Vector2(1f, 1f));
            mossFloorMat = kit.Textured("MossFloor", RoomTex.MossFloor(), false, new Vector2(0.25f, 0.25f));
            fakeWindowMat = kit.GlowTex("FakeWindow", RoomTex.FakeWindow(), 0.9f);
            entityViewMat = kit.GlowTex("EntityView", RoomTex.EntityView(), 0.8f);
            tentacleMat = kit.GlowTex("TentacleShadow", RoomTex.TentacleShadow(), 1f);
            glassStreak = kit.GlowTex("GlassStreaks", RoomTex.GlassStreaks(), 0.35f, new Vector2(0.5f, 0.5f));
            glassCrack = kit.GlowTex("GlassCrack", RoomTex.GlassCrack(), 0.45f);
            sootMat = kit.Textured("Soot", RoomTex.Soot(), true, Vector2.one);
            rackLedMat = kit.GlowTex("RackLeds", RoomTex.RackLeds(), 0.9f, new Vector2(1.2f, 0.6f));
            posterA = kit.Textured("PosterA", RoomTex.Poster(0), false, Vector2.one);
            posterB = kit.Textured("PosterB", RoomTex.Poster(1), false, Vector2.one);
            dialGauge = kit.Textured("DialGauge", RoomTex.Dial(0), false, Vector2.one);
            dialExposure = kit.Textured("DialExposure", RoomTex.Dial(1), false, Vector2.one);
            dialClock = kit.Textured("DialClock", RoomTex.Dial(2), false, Vector2.one);
            waterMat = kit.GlowTex("WaterFall", RoomTex.Water(), 0.55f, new Vector2(1.5f, 0.8f));
            tvStatic = kit.GlowTex("TvStatic", RoomTex.Static(), 0.7f);
            leafGreen = kit.Textured("LeafGreen", RoomTex.Leaf(0), true, Vector2.one);
            leafPurple = kit.Textured("LeafPurple", RoomTex.Leaf(1), true, Vector2.one);
            leafTealGlow = kit.GlowTex("LeafTeal", RoomTex.Leaf(2), 0.9f);

            violetGlow = kit.Glow("Violet", new Color(0.75f, 0.35f, 1.4f));
            cyanGlow = kit.Glow("Cyan", new Color(0.4f, 1.15f, 1.3f));
            greenGlow = kit.Glow("ToxicGreen", new Color(0.45f, 1.3f, 0.35f));
            purpleGlow = kit.Glow("ToxicPurple", new Color(0.9f, 0.3f, 1.3f));
            amberGlow = kit.Glow("Amber", new Color(1.4f, 0.75f, 0.2f));
            uvGlow = kit.Glow("UvBar", new Color(0.55f, 0.25f, 1.4f));
            growGlow = kit.Glow("GrowBar", new Color(1.3f, 0.4f, 1.1f));
            warmGlow = kit.Glow("WarmBulb", new Color(1.4f, 1.1f, 0.7f));
            fungiGlow = kit.Glow("Fungi", new Color(0.35f, 1.2f, 1.0f));
            waterGlow = kit.Glow("WaterBottle", new Color(0.25f, 0.45f, 0.65f));

            brass = kit.Mat("Brass", new Color(0.75f, 0.6f, 0.25f));
            beige = kit.TexMat("TexBeige", "TexturesCom_Metal_SteelBattered_512_albedo", new Color(0.78f, 0.72f, 0.6f), new Vector2(0.6f, 0.6f), "DirtySmoothSteel");
            whitePanel = kit.TexMat("TexWhitePanel", "TexturesCom_Metal_SteelBattered_512_albedo", new Color(0.97f, 0.98f, 1f), new Vector2(0.35f, 0.35f), "DirtySmoothSteel");
            olive = kit.TexMat("TexOlive", "TexturesCom_Metal_SteelBattered_512_albedo", new Color(0.36f, 0.38f, 0.24f), new Vector2(0.7f, 0.7f), "DirtySmoothSteel");
            brownStripe = kit.Plain("BrownStripe", new Color(0.42f, 0.22f, 0.1f));
            orangeStripe = kit.Plain("OrangeStripe", new Color(0.8f, 0.45f, 0.15f));
            fabricBeige = kit.TexMat("TexSofa", "Tarp", new Color(0.8f, 0.72f, 0.56f), new Vector2(1f, 1f), "Tarp");
            fabricRed = kit.TexMat("TexArmchair", "Tarp", new Color(0.6f, 0.24f, 0.16f), new Vector2(1f, 1f), "Tarp");
            fabricGray = kit.TexMat("TexPartition", "Tarp", new Color(0.45f, 0.47f, 0.5f), new Vector2(1f, 1f), "Tarp");
            rock = kit.Mat("RockTexture2", new Color(0.3f, 0.3f, 0.28f), 0.75f);
            rootWood = kit.Plain("Root", new Color(0.22f, 0.16f, 0.1f));
            vineMat = kit.Plain("Vine", new Color(0.1f, 0.26f, 0.09f));
            mossMat = kit.Plain("Moss", new Color(0.13f, 0.28f, 0.1f));
            cream = kit.Plain("Cream", new Color(0.86f, 0.82f, 0.7f));
            oil = kit.Plain("OilStain", new Color(0.04f, 0.035f, 0.03f));
            screenWaveAmber = kit.GlowTex("ScreenWaveAmber", ScreenTex.Get(ScreenTex.Kind.Wave, 2), 0.95f);
            screenMapCyan = kit.GlowTex("ScreenMapCyan", ScreenTex.Get(ScreenTex.Kind.Map, 1), 0.9f);
            specimenCyan = kit.GlowTex("SpecimenCyan", PropTex.Specimen(new Color(0.35f, 0.85f, 0.95f)), 0.75f, new Vector2(0.18f, 0.33f));
            screenStatusCyan = kit.GlowTex("ScreenStatusCyan", ScreenTex.Get(ScreenTex.Kind.Status, 1), 0.9f);
            plantScreen = kit.GlowTex("ScreenBodyGreen", ScreenTex.Get(ScreenTex.Kind.Body, 0), 0.9f);
        }

        // ------------------------------------------------------------------ ajudas: objeto virado para f

        /// <summary>Ponto de um objeto no chão em c, de frente para f: u = para a direita, v = para a frente.</summary>
        private static Vector3 At(Vector3 c, int f, float u, float y, float v)
        {
            var F = DirVec(f);
            var R = Vector3.Cross(Vector3.up, F);
            return c + R * u + Vector3.up * y + F * v;
        }

        private void OBox(FacilityKit k, Material m, Vector3 c, int f, float u0, float y0, float v0, float u1, float y1, float v1)
        {
            var a = At(c, f, u0, y0, v0);
            var b = At(c, f, u1, y1, v1);
            k.Box(m, Vector3.Min(a, b), Vector3.Max(a, b));
        }

        private void OCol(FacilityKit k, Vector3 c, int f, float u0, float y0, float v0, float u1, float y1, float v1)
        {
            var a = At(c, f, u0, y0, v0);
            var b = At(c, f, u1, y1, v1);
            k.Collider(Vector3.Min(a, b), Vector3.Max(a, b));
        }

        private bool OClaim(Vector3 c, int f, float u0, float v0, float u1, float v1) => Claim(At(c, f, u0, 0f, v0), At(c, f, u1, 0f, v1));

        /// <summary>Caixa na parede d (coordenadas do lado: u ao longo, v do centro para fora).</summary>
        private void WBox(FacilityKit k, Material m, int d, float u0, float y0, float v0, float u1, float y1, float v1)
        {
            var a = S(d, u0, y0, v0);
            var b = S(d, u1, y1, v1);
            k.Box(m, Vector3.Min(a, b), Vector3.Max(a, b));
        }

        /// <summary>Face de dentro de uma parede (a que olha para o centro da sala).</summary>
        private static Faces InwardFace(int d)
        {
            switch (d)
            {
                case 0: return Faces.NZ;
                case 1: return Faces.NX;
                case 2: return Faces.PZ;
                default: return Faces.PX;
            }
        }

        /// <summary>Lado mais perto de um ponto do quadro (para virar algo para a parede mais próxima).</summary>
        private static int NearestWall(Vector3 p) => Mathf.Abs(p.x) > Mathf.Abs(p.z) ? (p.x > 0f ? 1 : 3) : (p.z > 0f ? 0 : 2);

        private static float Rnd(Random rng, float a, float b) => a + (float)rng.NextDouble() * (b - a);

        // ------------------------------------------------------------------ revestimentos

        /// <summary>
        /// Revestimento fino na face de dentro da parede d (painel clínico, azulejo, espuma acústica, papel de parede),
        /// de y0 a y1, com o vão da passagem (e a placa em cima dela) livre.
        /// </summary>
        private void WallSkin(FacilityKit k, DepthsNode n, int d, float half, Material m, float y0, float y1, float inset = 0.012f)
        {
            half = Wd(d, half);
            float L = WdU(d, half);
            float v0 = half - inset;
            var face = InwardFace(d);
            void Seg(float u0, float u1, float a, float b)
            {
                if (u1 - u0 > 0.05f && b - a > 0.05f)
                {
                    var p = S(d, u0, a, v0);
                    var q = S(d, u1, b, half);
                    k.Box(m, Vector3.Min(p, q), Vector3.Max(p, q), face);
                }
            }
            if (!n.Open[d])
            {
                Seg(-L, L, y0, y1);
                return;
            }
            float du = n.DoorU[d];
            float g0 = du - DoorHalf - 0.32f, g1 = du + DoorHalf + 0.32f;
            Seg(-L, g0, y0, y1);
            Seg(g1, L, y0, y1);
            Seg(g0, g1, Mathf.Max(y0, DoorTop + 1.3f), y1);
        }

        private void RoomSkin(FacilityKit k, DepthsNode n, float half, Material m, float y0, float y1)
        {
            for (int d = 0; d < 4; d++)
            {
                WallSkin(k, n, d, half, m, y0, y1);
            }
        }

        /// <summary>Faixa (rodapé, listra pintada, barra de led) em volta da sala, na altura y0..y1.</summary>
        private void RoomBand(FacilityKit k, DepthsNode n, float half, Material m, float y0, float y1, float inset = 0.02f)
        {
            for (int d = 0; d < 4; d++)
            {
                WallSkin(k, n, d, half, m, y0, y1, inset);
            }
        }

        /// <summary>Piso por cima da grade (azulejo, piso elevado, assoalho, concreto molhado), sem colisão nova.</summary>
        private void FloorSkin(FacilityKit k, float half, Material m)
        {
            float hx = half == nominalHalf ? rhx : half, hz = half == nominalHalf ? rhz : half;
            k.Box(m, V(-hx, 0.003f, -hz), V(hx, 0.004f, hz), Faces.PY);
        }

        /// <summary>
        /// Forro de placas (clínico/administrativo): placas, perfis da grade e módulos de luz embutidos; só alguns têm
        /// luz de verdade (as outras ficam acesas só na aparência).
        /// </summary>
        private void PanelCeiling(FacilityKit k, float half, float height, Material panel, Material grid, float cell, Color light, float candela)
        {
            float y = height - 0.02f;
            float hx = half == nominalHalf ? rhx : half, hz = half == nominalHalf ? rhz : half;
            k.Box(panel, V(-hx, y - 0.01f, -hz), V(hx, y, hz), Faces.NY);
            for (float a = -hx + cell; a < hx - 0.1f; a += cell)
            {
                k.Box(grid, V(a - 0.025f, y - 0.03f, -hz), V(a + 0.025f, y - 0.01f, hz), Faces.NY);
            }
            for (float a = -hz + cell; a < hz - 0.1f; a += cell)
            {
                k.Box(grid, V(-hx, y - 0.03f, a - 0.025f), V(hx, y - 0.01f, a + 0.025f), Faces.NY);
            }
            int lit = 0, i = 0;
            for (float x = -hx + cell * 1.5f; x < hx - cell; x += cell * 2f, i++)
            {
                int j = 0;
                for (float z = -hz + cell * 1.5f; z < hz - cell; z += cell * 2f, j++)
                {
                    k.Box(tube, V(x - 0.55f, y - 0.035f, z - 0.28f), V(x + 0.55f, y - 0.012f, z + 0.28f), Faces.NY);
                    // luz de verdade só em um módulo a cada dois (não dá para acender todos)
                    if (i % 2 == 0 && j % 2 == 0 && lit < 12)
                    {
                        k.Spot(V(x, y - 0.1f, z), Vector3.down, light, candela, height + 6f, 150f, false);
                        lit++;
                    }
                }
            }
        }

        // ------------------------------------------------------------------ estrutura

        /// <summary>Coluna estrutural (pilar de concreto com base e capitel), de c até a altura h.</summary>
        private bool Pier(FacilityKit k, Vector3 c, float w, float h, Material m, bool claim = true)
        {
            if (claim && !Claim(c - V(w / 2f + 0.4f, 0f, w / 2f + 0.4f), c + V(w / 2f + 0.4f, 0f, w / 2f + 0.4f)))
            {
                return false;
            }
            k.Solid(m, c - V(w / 2f, 0f, w / 2f), c + V(w / 2f, h, w / 2f));
            k.Box(m, c - V(w / 2f + 0.15f, 0f, w / 2f + 0.15f), c + V(w / 2f + 0.15f, 0.6f, w / 2f + 0.15f));
            k.Box(m, c + V(-w / 2f - 0.2f, h - 0.7f, -w / 2f - 0.2f), c + V(w / 2f + 0.2f, h, w / 2f + 0.2f));
            k.Box(hazard, c + V(-w / 2f - 0.16f, 0.6f, -w / 2f - 0.16f), c + V(w / 2f + 0.16f, 0.9f, w / 2f + 0.16f));
            return true;
        }

        /// <summary>Pilar de parede (meio pilar encostado na parede d, em u).</summary>
        private void WallPier(FacilityKit k, int d, float half, float u, float w, float depth, float h, Material m)
        {
            half = Wd(d, half);
            k.Solid(m, Vector3.Min(S(d, u - w / 2f, 0f, half - depth), S(d, u + w / 2f, h, half)), Vector3.Max(S(d, u - w / 2f, 0f, half - depth), S(d, u + w / 2f, h, half)));
            k.Box(m, Vector3.Min(S(d, u - w / 2f - 0.15f, 0f, half - depth - 0.15f), S(d, u + w / 2f + 0.15f, 0.5f, half)),
                Vector3.Max(S(d, u - w / 2f - 0.15f, 0f, half - depth - 0.15f), S(d, u + w / 2f + 0.15f, 0.5f, half)));
        }

        /// <summary>
        /// Porta de enfeite na parede d (não abre): industrial (dupla, com visores), clínica (branca, visor, led ciano),
        /// administrativa (madeira, vidro aramado), blindada (grande, chanfrada, faixas, parafusos), hermética (volante),
        /// de contenção (listrada, lâmpada vermelha), de manutenção (estreita, venezianas), residencial (madeira almofadada).
        /// </summary>
        private bool StyledDoor(FacilityKit k, DepthsNode n, int d, float half, float u, DoorStyle style, string label, int seed, float y = 0f)
        {
            half = Wd(d, half);
            float hw, h;
            switch (style)
            {
                // nunca menor que o jogador (~2,5 m): mínimo 3,2 m de altura e 1,6 m de largura
                case DoorStyle.Blast: hw = 1.9f; h = 4.2f; break;
                case DoorStyle.Industrial: hw = 1.4f; h = 3.6f; break;
                case DoorStyle.Maintenance: hw = 0.82f; h = 3.2f; break;
                case DoorStyle.Hermetic: hw = 1.1f; h = 3.4f; break;
                default: hw = 0.95f; h = 3.3f; break;
            }
            if (!OffDoor(n, d, u, hw + 0.5f) || (y < 0.1f && !Claim(S(d, u - hw - 0.5f, 0f, half - 1.5f), S(d, u + hw + 0.5f, 0f, half))))
            {
                return false;
            }
            var inward = -DirVec(d);
            Material leaf, frame;
            switch (style)
            {
                case DoorStyle.Clinical: leaf = whitePanel; frame = ceramic; break;
                case DoorStyle.Admin: leaf = furnWood; frame = beige; break;
                case DoorStyle.Residential: leaf = furnWood; frame = cream; break;
                case DoorStyle.Containment: leaf = door; frame = steel; break;
                default: leaf = door; frame = steel; break;
            }
            float vf = half - 0.2f;
            void B(Material m, float u0, float y0, float v0, float u1, float y1, float v1) => WBox(k, m, d, u + u0, y + y0, v0, u + u1, y + y1, v1);
            B(frame, -hw - 0.2f, 0f, half - 0.14f, hw + 0.2f, h + 0.2f, half);
            B(leaf, -hw, 0f, vf, hw, h, half - 0.14f);
            switch (style)
            {
                case DoorStyle.Industrial:
                    B(steel, -0.03f, 0f, vf - 0.01f, 0.03f, h, vf);
                    foreach (float s in new[] { -1f, 1f })
                    {
                        B(black, s * 0.35f - 0.25f, 2.1f, vf - 0.006f, s * 0.35f + 0.25f, 2.7f, vf);
                        B(steel, s * hw * 0.5f - 0.05f, 1.3f, vf - 0.08f, s * hw * 0.5f + 0.05f, 1.6f, vf);
                    }
                    B(hazard, -hw, 0.05f, vf - 0.005f, hw, 0.55f, vf);
                    break;
                case DoorStyle.Clinical:
                    B(obsGlass, -0.3f, 1.8f, vf - 0.006f, 0.3f, 2.4f, vf);
                    B(cyanGlow, hw + 0.05f, 0.4f, half - 0.15f, hw + 0.12f, h - 0.3f, half - 0.14f);
                    B(steel, hw - 0.25f, 1.2f, vf - 0.06f, hw - 0.12f, 1.5f, vf);
                    B(black, hw + 0.3f, 1.3f, half - 0.06f, hw + 0.55f, 1.65f, half);
                    B(screenGreen, hw + 0.34f, 1.5f, half - 0.065f, hw + 0.51f, 1.6f, half - 0.06f);
                    break;
                case DoorStyle.Admin:
                case DoorStyle.Residential:
                    if (style == DoorStyle.Admin)
                    {
                        B(frosted, -0.45f, 1.7f, vf - 0.006f, 0.45f, 2.6f, vf);
                    }
                    else
                    {
                        foreach (var (a, b) in new[] { (0.3f, 1.4f), (1.7f, 2.8f) })
                        {
                            B(furnWood, -hw + 0.15f, a, vf - 0.03f, -0.07f, b, vf);
                            B(furnWood, 0.07f, a, vf - 0.03f, hw - 0.15f, b, vf);
                        }
                    }
                    B(brass, hw - 0.22f, 1.35f, vf - 0.07f, hw - 0.12f, 1.45f, vf);
                    B(steel, -hw, 0.02f, vf - 0.005f, hw, 0.3f, vf);
                    break;
                case DoorStyle.Blast:
                    B(steel, -0.04f, 0f, vf - 0.03f, 0.04f, h, vf);
                    B(hazard, -hw, 0.05f, vf - 0.02f, hw, 0.75f, vf);
                    foreach (float s in new[] { -1f, 1f })
                    {
                        // cantos chanfrados (peças diagonais em cima) e reforços horizontais
                        var corner = S(d, u + s * (hw - 0.35f), y + h - 0.35f, vf - 0.05f);
                        k.RotBox(steel, corner, Quaternion.LookRotation(inward) * Quaternion.Euler(0f, 0f, s * 45f), V(1.0f, 0.3f, 0.12f));
                        for (int i = 0; i < 3; i++)
                        {
                            B(steel, s * 0.15f, 1.2f + i * 1.1f, vf - 0.06f, s * (hw - 0.15f), 1.4f + i * 1.1f, vf);
                        }
                        for (int i = 0; i < 6; i++)
                        {
                            var bolt = S(d, u + s * (hw - 0.12f), y + 0.5f + i * 0.65f, vf - 0.01f);
                            k.Cylinder(steel, bolt, bolt + inward * 0.05f, 0.05f, 8, caps: true);
                        }
                    }
                    B(black, hw + 0.35f, 1.3f, half - 0.08f, hw + 0.75f, 1.9f, half);
                    B(ledRed, hw + 0.48f, 1.7f, half - 0.085f, hw + 0.62f, 1.8f, half - 0.08f);
                    RedLamp(k, S(d, u, y + h + 0.5f, half), inward);
                    break;
                case DoorStyle.Hermetic:
                {
                    var c = S(d, u, y + h * 0.55f, vf);
                    k.Cylinder(steel, c, c + inward * 0.08f, 0.55f, 18);
                    k.Cylinder(steel, c, c + inward * 0.2f, 0.1f, 10, caps: true);
                    for (int i = 0; i < 4; i++)
                    {
                        float a = i * Mathf.PI / 4f;
                        var t = Vector3.Cross(Vector3.up, inward);
                        var dir = t * Mathf.Cos(a) + Vector3.up * Mathf.Sin(a);
                        k.Beam(steel, c + inward * 0.12f - dir * 0.52f, c + inward * 0.12f + dir * 0.52f, 0.05f);
                    }
                    B(yellowPipe, -hw - 0.2f, h + 0.2f, half - 0.16f, hw + 0.2f, h + 0.35f, half);
                    break;
                }
                case DoorStyle.Containment:
                    B(hazard, -hw, 0.05f, vf - 0.005f, hw, h * 0.45f, vf);
                    B(black, -0.35f, 2.0f, vf - 0.006f, 0.35f, 2.35f, vf);
                    RedLamp(k, S(d, u, y + h + 0.5f, half), inward);
                    break;
                case DoorStyle.Maintenance:
                    for (int i = 0; i < 6; i++)
                    {
                        B(black, -0.4f, 0.3f + i * 0.1f, vf - 0.006f, 0.4f, 0.34f + i * 0.1f, vf);
                    }
                    B(steel, hw - 0.18f, 1.3f, vf - 0.06f, hw - 0.1f, 1.5f, vf);
                    break;
            }
            if (!string.IsNullOrEmpty(label))
            {
                float lw = Mathf.Min(hw * 2f + 0.2f, 0.16f * label.Length + 0.4f);
                B(style == DoorStyle.Clinical ? whitePanel : steel, -lw / 2f - 0.1f, h + 0.3f, half - 0.04f, lw / 2f + 0.1f, h + 0.3f + lw / Stencil.Aspect(label) + 0.2f, half);
                k.Label(label, S(d, u, y + h + 0.4f + lw / Stencil.Aspect(label) / 2f, half - 0.045f), inward, lw, style == DoorStyle.Clinical ? new Color(0.15f, 0.2f, 0.22f) : Ink, seed);
            }
            k.Collider(Vector3.Min(S(d, u - hw - 0.2f, y, half - 0.25f), S(d, u + hw + 0.2f, y + h + 0.2f, half)), Vector3.Max(S(d, u - hw - 0.2f, y, half - 0.25f), S(d, u + hw + 0.2f, y + h + 0.2f, half)));
            return true;
        }

        /// <summary>Logotipo da Company (três barras subindo) com o nome embaixo, pintado numa parede (normal num eixo).</summary>
        private void CompanyLogo(FacilityKit k, Vector3 center, Vector3 normal, float size, Color ink, int seed, string text = "THE COMPANY")
        {
            var r = Vector3.Cross(Vector3.up, -normal).normalized;
            var mat = kit.Plain("LogoInk" + ink.GetHashCode(), ink * 0.85f);
            for (int i = 0; i < 3; i++)
            {
                float x = (-0.32f + i * 0.32f) * size;
                var a = center + r * (x - 0.12f * size) + Vector3.up * (0.05f * size) + normal * 0.002f;
                var b = center + r * (x + 0.12f * size) + Vector3.up * ((0.45f + i * 0.2f) * size) + normal * 0.012f;
                k.Box(mat, Vector3.Min(a, b), Vector3.Max(a, b));
            }
            if (!string.IsNullOrEmpty(text))
            {
                k.Label(text, center - Vector3.up * (0.18f * size) + normal * 0.012f, normal, size * 1.5f, ink, seed);
            }
        }

        /// <summary>Letreiro grande pintado na parede d (com uma faixa embaixo).</summary>
        private void WallText(FacilityKit k, int d, float half, float u, float y, string text, float width, Color ink, int seed, Material underline = null)
        {
            half = Wd(d, half);
            var inward = -DirVec(d);
            float h = k.Label(text, S(d, u, y, half - 0.02f), inward, width, ink, seed);
            if (underline != null)
            {
                WBox(k, underline, d, u - width / 2f, y - h / 2f - 0.18f, half - 0.025f, u + width / 2f, y - h / 2f - 0.1f, half);
            }
        }

        // ------------------------------------------------------------------ iluminação e infraestrutura

        /// <summary>Luminária industrial pendurada (cúpula de aço, lâmpada quente), com luz de verdade.</summary>
        private void PendantLamp(FacilityKit k, Vector3 ceiling, float drop, Color color, float candela, float range, Material shade = null)
        {
            var lamp = ceiling + Vector3.down * drop;
            k.Cylinder(steel, ceiling, lamp + Vector3.up * 0.25f, 0.015f, 6);
            k.Cylinder(shade ?? steel, lamp + Vector3.up * 0.25f, lamp + Vector3.up * 0.3f, 0.08f, 10, caps: true);
            k.Cylinder(shade ?? steel, lamp, lamp + Vector3.up * 0.25f, 0.38f, 16, caps: false);
            k.Cylinder(shade ?? steel, lamp + Vector3.up * 0.18f, lamp + Vector3.up * 0.25f, 0.3f, 16, caps: true);
            k.Cylinder(warmGlow, lamp + Vector3.up * 0.02f, lamp + Vector3.up * 0.12f, 0.12f, 10, caps: true);
            k.Spot(lamp, Vector3.down, color, candela, range, 120f, false);
        }

        /// <summary>Refletor preso na parede, mirando para <paramref name="aim"/>.</summary>
        private void Floodlight(FacilityKit k, Vector3 wall, Vector3 normal, Vector3 aim, float candela, float range)
        {
            var head = wall + normal * 0.45f;
            k.Beam(steel, wall, head, 0.06f);
            var rot = Quaternion.LookRotation(aim.normalized);
            k.RotBox(steel, head, rot, V(0.5f, 0.35f, 0.3f));
            k.RotBox(warmGlow, head + aim.normalized * 0.16f, rot, V(0.42f, 0.28f, 0.02f));
            k.Spot(head + aim.normalized * 0.25f, aim.normalized, new Color(1f, 0.95f, 0.88f), candela, range, 50f, false);
        }

        /// <summary>Barra de led (ou luz UV / de cultivo) de a até b.</summary>
        private void LedBar(FacilityKit k, Vector3 a, Vector3 b, Material glow, float thick = 0.05f)
        {
            k.Beam(steel, a + Vector3.up * 0.04f, b + Vector3.up * 0.04f, thick + 0.03f);
            k.Beam(glow, a, b, thick);
        }

        /// <summary>Ventilador industrial de parede (aro, grade, pás paradas).</summary>
        private void WallFan(FacilityKit k, Vector3 wall, Vector3 normal, float r)
        {
            var t = Vector3.Cross(Vector3.up, normal).normalized;
            k.Cylinder(steel, wall, wall + normal * 0.35f, r + 0.08f, 20);
            k.Cylinder(black, wall + normal * 0.02f, wall + normal * 0.03f, r, 20, caps: true);
            k.Cylinder(steel, wall + normal * 0.1f, wall + normal * 0.3f, 0.12f, 10, caps: true);
            for (int i = 0; i < 5; i++)
            {
                float a = i * Mathf.PI * 2f / 5f;
                var dir = t * Mathf.Cos(a) + Vector3.up * Mathf.Sin(a);
                k.RotBox(steel, wall + normal * 0.2f + dir * r * 0.5f, Quaternion.LookRotation(normal, dir) * Quaternion.Euler(0f, 0f, 20f), V(0.22f, r * 0.85f, 0.02f));
            }
            for (int i = 0; i < 6; i++)
            {
                float a = i * Mathf.PI / 6f;
                var dir = t * Mathf.Cos(a) + Vector3.up * Mathf.Sin(a);
                k.Beam(steel, wall + normal * 0.36f - dir * r, wall + normal * 0.36f + dir * r, 0.02f);
            }
        }

        /// <summary>Manômetro (mostrador redondo com aro) virado para <paramref name="normal"/>.</summary>
        private void Gauge(FacilityKit k, Vector3 center, Vector3 normal, float size, Material dial = null)
        {
            k.Cylinder(steel, center - normal * 0.04f, center + normal * 0.03f, size / 2f + 0.03f, 16, caps: true);
            k.Quad(dial ?? dialGauge, center + normal * 0.031f, normal, size, size);
        }

        /// <summary>Placa de direção pendurada no teto, com uma linha de texto e seta em cada linha (dos dois lados).</summary>
        private void DirectionSign(FacilityKit k, Vector3 center, Vector3 facing, float width, float ceiling, int seed, params string[] lines)
        {
            float lh = 0.32f;
            float h = lines.Length * lh + 0.2f;
            var r = Vector3.Cross(Vector3.up, facing).normalized;
            var a = center - r * (width / 2f) - facing * 0.04f - Vector3.up * (h / 2f);
            var b = center + r * (width / 2f) + facing * 0.04f + Vector3.up * (h / 2f);
            k.Box(kit.Plain("SignBoard", new Color(0.1f, 0.1f, 0.1f)), Vector3.Min(a, b), Vector3.Max(a, b));
            for (int i = 0; i < lines.Length; i++)
            {
                float y = h / 2f - 0.1f - lh * (i + 0.5f);
                float w = Mathf.Min(width - 0.2f, lh * 0.75f * Stencil.Aspect(lines[i]));
                k.Label(lines[i], center + Vector3.up * y + facing * 0.045f, facing, w, Ink, seed + i, wear: 0.05f);
                k.Label(lines[i], center + Vector3.up * y - facing * 0.045f, -facing, w, Ink, seed + 50 + i, wear: 0.05f);
            }
            foreach (float s in new[] { -1f, 1f })
            {
                var p = center + r * (s * (width / 2f - 0.15f)) + Vector3.up * (h / 2f);
                k.Cylinder(steel, p, new Vector3(p.x, ceiling, p.z), 0.015f, 6);
            }
        }

        /// <summary>Câmera de segurança de parede (braço, corpo, lente, led).</summary>
        private void WallCamera(FacilityKit k, Vector3 wall, Vector3 normal)
        {
            var head = wall + normal * 0.4f + Vector3.down * 0.15f;
            k.Box(steel, wall - V(0.08f, 0.08f, 0.08f), wall + V(0.08f, 0.08f, 0.08f));
            k.Beam(steel, wall, head, 0.04f);
            var aim = (normal + Vector3.down * 0.4f).normalized;
            var rot = Quaternion.LookRotation(aim);
            k.RotBox(ceramic, head, rot, V(0.16f, 0.14f, 0.38f));
            k.RotBox(black, head + aim * 0.2f, rot, V(0.1f, 0.1f, 0.03f));
            k.RotBox(ledRed, head + aim * 0.12f + Vector3.up * 0.08f, rot, V(0.03f, 0.02f, 0.03f));
        }

        /// <summary>Interfone de parede (grade, botão aceso).</summary>
        private void Intercom(FacilityKit k, Vector3 wall, Vector3 normal)
        {
            var t = Vector3.Cross(Vector3.up, normal).normalized;
            var a = wall - t * 0.14f + Vector3.down * 0.2f;
            var b = wall + t * 0.14f + Vector3.up * 0.2f + normal * 0.05f;
            k.Box(steel, Vector3.Min(a, b), Vector3.Max(a, b));
            for (int i = 0; i < 4; i++)
            {
                var p = wall + normal * 0.051f + Vector3.up * (0.05f + i * 0.04f);
                k.Box(black, Vector3.Min(p - t * 0.08f, p + t * 0.08f + Vector3.up * 0.015f + normal * 0.002f), Vector3.Max(p - t * 0.08f, p + t * 0.08f + Vector3.up * 0.015f + normal * 0.002f));
            }
            var btn = wall + normal * 0.051f + Vector3.down * 0.1f;
            k.Box(screenGreen, Vector3.Min(btn - t * 0.03f - Vector3.up * 0.03f, btn + t * 0.03f + Vector3.up * 0.03f + normal * 0.01f), Vector3.Max(btn - t * 0.03f - Vector3.up * 0.03f, btn + t * 0.03f + Vector3.up * 0.03f + normal * 0.01f));
        }

        /// <summary>Sensor ambiental de parede (caixinha com respiros e led verde).</summary>
        private void EnvSensor(FacilityKit k, Vector3 wall, Vector3 normal)
        {
            var t = Vector3.Cross(Vector3.up, normal).normalized;
            var a = wall - t * 0.12f + Vector3.down * 0.1f;
            var b = wall + t * 0.12f + Vector3.up * 0.1f + normal * 0.07f;
            k.Box(ceramic, Vector3.Min(a, b), Vector3.Max(a, b));
            var led = wall + normal * 0.071f + t * 0.07f + Vector3.up * 0.05f;
            k.Box(screenGreen, Vector3.Min(led - V(0.015f, 0.015f, 0.015f), led + V(0.015f, 0.015f, 0.015f)), Vector3.Max(led - V(0.015f, 0.015f, 0.015f), led + V(0.015f, 0.015f, 0.015f)));
        }

        /// <summary>Unidade de HVAC / resfriamento de servidores: armário grande com venezianas e duto até o teto.</summary>
        private bool HvacUnit(FacilityKit k, DepthsNode n, int d, float half, float u, float ceiling, string label, int seed, Material body = null)
        {
            half = Wd(d, half);
            const float w = 1.3f, dep = 1.2f, h = 2.7f;
            if (!OffDoor(n, d, u, w) || !Claim(S(d, u - w - 0.2f, 0f, half - dep - 1.0f), S(d, u + w + 0.2f, 0f, half)))
            {
                return false;
            }
            var inward = -DirVec(d);
            var m = body ?? beige;
            WBox(k, m, d, u - w, 0f, half - dep, u + w, h, half);
            k.Collider(Vector3.Min(S(d, u - w, 0f, half - dep), S(d, u + w, h, half)), Vector3.Max(S(d, u - w, 0f, half - dep), S(d, u + w, h, half)));
            for (int i = 0; i < 9; i++)
            {
                WBox(k, black, d, u - w + 0.2f, 1.2f + i * 0.13f, half - dep - 0.005f, u + w - 0.2f, 1.26f + i * 0.13f, half - dep);
            }
            WBox(k, steel, d, u - w + 0.2f, 0.25f, half - dep - 0.01f, u + w - 0.2f, 0.95f, half - dep);
            WBox(k, brownStripe, d, u - w, 2.35f, half - dep - 0.006f, u + w, 2.45f, half - dep);
            WBox(k, orangeStripe, d, u - w, 2.47f, half - dep - 0.006f, u + w, 2.52f, half - dep);
            if (!string.IsNullOrEmpty(label))
            {
                k.Label(label, S(d, u, 2.1f, half - dep - 0.008f), inward, Mathf.Min(2.2f, 0.16f * label.Length), Ink, seed);
            }
            if (ceiling > h + 0.5f)
            {
                WBox(k, corrugated, d, u - 0.7f, h, half - 0.9f, u + 0.7f, ceiling, half - 0.1f);
            }
            return true;
        }

        // ------------------------------------------------------------------ ambientação

        /// <summary>Carrinho de carga (de mão) encostado, de pé.</summary>
        private bool HandTruck(FacilityKit k, Vector3 c, float yaw)
        {
            if (!Claim(c - V(0.7f, 0f, 0.7f), c + V(0.7f, 0f, 0.7f)))
            {
                return false;
            }
            var rot = Quaternion.Euler(0f, yaw, 0f);
            var tilt = rot * Quaternion.Euler(-12f, 0f, 0f);
            foreach (float s in new[] { -0.22f, 0.22f })
            {
                k.RotBox(redBody, c + rot * V(s, 0.75f, 0.05f), tilt, V(0.04f, 1.45f, 0.04f));
                k.Cylinder(rubber, c + rot * V(s * 1.25f - 0.04f, 0.14f, -0.12f), c + rot * V(s * 1.25f + 0.04f, 0.14f, -0.12f), 0.14f, 12, caps: true);
            }
            for (int i = 0; i < 4; i++)
            {
                k.RotBox(redBody, c + rot * V(0f, 0.4f + i * 0.33f, 0.05f - i * 0.07f), tilt, V(0.46f, 0.03f, 0.03f));
            }
            k.RotBox(steel, c + rot * V(0f, 0.03f, 0.2f), rot, V(0.46f, 0.03f, 0.3f));
            RotCollider(k, c + rot * V(0f, 0.7f, 0.05f), rot, V(0.56f, 1.4f, 0.45f));
            return true;
        }

        /// <summary>Escada portátil (em A) aberta.</summary>
        private bool StepLadder(FacilityKit k, Vector3 c, float yaw)
        {
            if (!Claim(c - V(0.8f, 0f, 0.8f), c + V(0.8f, 0f, 0.8f)))
            {
                return false;
            }
            var rot = Quaternion.Euler(0f, yaw, 0f);
            const float h = 2.0f;
            foreach (float side in new[] { -1f, 1f })
            {
                var tilt = rot * Quaternion.Euler(side * 14f, 0f, 0f);
                foreach (float s in new[] { -0.28f, 0.28f })
                {
                    k.RotBox(yellow, c + rot * V(s, h / 2f, side * 0.25f), tilt, V(0.05f, h, 0.05f));
                }
                if (side > 0f)
                {
                    for (int i = 1; i < 5; i++)
                    {
                        float y = i * h / 5f;
                        k.RotBox(steel, c + rot * V(0f, y, side * (0.5f - y * 0.25f / h * 2f)), rot, V(0.56f, 0.03f, 0.1f));
                    }
                }
            }
            k.RotBox(yellow, c + rot * V(0f, h, 0f), rot, V(0.62f, 0.06f, 0.2f));
            RotCollider(k, c + Vector3.up * (h / 2f), rot, V(0.62f, h, 0.9f));
            return true;
        }

        /// <summary>Cabo solto no chão, serpenteando de a até b (sem colisão).</summary>
        private void LooseCable(FacilityKit k, Vector3 a, Vector3 b, Random rng)
        {
            var dir = b - a;
            var side = Vector3.Cross(Vector3.up, dir.normalized);
            int segs = Mathf.Max(3, Mathf.CeilToInt(dir.magnitude / 0.5f));
            var prev = a + Vector3.up * 0.03f;
            float phase = (float)rng.NextDouble() * 6f;
            for (int i = 1; i <= segs; i++)
            {
                float t = (float)i / segs;
                var p = a + dir * t + side * (Mathf.Sin(t * 9f + phase) * 0.25f * Mathf.Sin(t * Mathf.PI)) + Vector3.up * 0.03f;
                k.Cylinder(rubber, prev, p, 0.03f, 6);
                prev = p;
            }
        }

        /// <summary>Mangueira enrolada no chão.</summary>
        private void HoseCoil(FacilityKit k, Vector3 c, Material m)
        {
            for (int loop = 0; loop < 3; loop++)
            {
                float r = 0.32f + loop * 0.07f;
                Vector3 prev = c + V(r, 0.05f + loop * 0.02f, 0f);
                for (int i = 1; i <= 14; i++)
                {
                    float a = i / 14f * Mathf.PI * 2f;
                    var p = c + V(Mathf.Cos(a) * r, 0.05f + loop * 0.02f, Mathf.Sin(a) * r);
                    k.Cylinder(m, prev, p, 0.045f, 6);
                    prev = p;
                }
            }
        }

        /// <summary>Corrente pendurada (elos alternados) de top descendo len.</summary>
        private void HangingChain(FacilityKit k, Vector3 top, float len)
        {
            int links = Mathf.Max(2, Mathf.RoundToInt(len / 0.12f));
            for (int i = 0; i < links; i++)
            {
                var p = top + Vector3.down * (i * 0.12f + 0.06f);
                if (i % 2 == 0)
                {
                    k.Box(steel, p - V(0.035f, 0.07f, 0.008f), p + V(0.035f, 0.07f, 0.008f));
                }
                else
                {
                    k.Box(steel, p - V(0.008f, 0.07f, 0.035f), p + V(0.008f, 0.07f, 0.035f));
                }
            }
        }

        /// <summary>Barril (tambor de óleo) azul, vermelho ou enferrujado.</summary>
        private bool Barrel(FacilityKit k, Vector3 c, Random rng, bool tipped = false)
        {
            if (!Claim(c - V(0.6f, 0f, 0.6f), c + V(0.6f, 0f, 0.6f)))
            {
                return false;
            }
            var m = rng.NextDouble() < 0.4 ? kit.TexMat("TexBlueDrum", "TexturesCom_Metal_SteelBattered_512_albedo", new Color(0.2f, 0.32f, 0.55f), new Vector2(0.7f, 0.7f), "DirtySmoothSteel") : rng.NextDouble() < 0.5 ? redBody : rusty;
            if (tipped)
            {
                float yaw = rng.Next(360);
                var dir = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
                k.Cylinder(m, c + Vector3.up * 0.4f - dir * 0.55f, c + Vector3.up * 0.4f + dir * 0.55f, 0.4f, 16, caps: true);
                RotCollider(k, c + Vector3.up * 0.4f, Quaternion.LookRotation(dir), V(0.8f, 0.8f, 1.1f));
                return true;
            }
            k.Cylinder(m, c, c + Vector3.up * 1.15f, 0.4f, 16, caps: true);
            k.Cylinder(steel, c + Vector3.up * 0.38f, c + Vector3.up * 0.42f, 0.41f, 16);
            k.Cylinder(steel, c + Vector3.up * 0.76f, c + Vector3.up * 0.8f, 0.41f, 16);
            k.Cylinder(black, c + Vector3.up * 1.15f + V(0.2f, 0f, 0f), c + Vector3.up * 1.17f + V(0.2f, 0f, 0f), 0.05f, 8, caps: true);
            k.Collider(c - V(0.4f, 0f, 0.4f), c + V(0.4f, 1.15f, 0.4f));
            return true;
        }

        /// <summary>Lona jogada por cima de caixas (formas inclinadas) com colisão.</summary>
        private bool TarpPile(FacilityKit k, Vector3 c, float yaw)
        {
            if (!Claim(c - V(1.3f, 0f, 1.3f), c + V(1.3f, 0f, 1.3f)))
            {
                return false;
            }
            var rot = Quaternion.Euler(0f, yaw, 0f);
            k.RotBox(crate, c + rot * V(-0.3f, 0.45f, 0f), rot, V(0.9f, 0.9f, 0.9f));
            k.RotBox(crate, c + rot * V(0.5f, 0.3f, 0.2f), rot, V(0.6f, 0.6f, 0.7f));
            k.RotBox(tarp, c + rot * V(-0.3f, 0.92f, 0f), rot * Quaternion.Euler(0f, 0f, 4f), V(1.1f, 0.04f, 1.15f));
            k.RotBox(tarp, c + rot * V(0.35f, 0.75f, 0.05f), rot * Quaternion.Euler(0f, 0f, -28f), V(0.8f, 0.04f, 1.15f));
            foreach (float s in new[] { -1f, 1f })
            {
                k.RotBox(tarp, c + rot * V(-0.3f, 0.5f, s * 0.58f), rot * Quaternion.Euler(s * 8f, 0f, 0f), V(1.05f, 0.85f, 0.03f));
            }
            k.RotBox(tarp, c + rot * V(-0.86f, 0.5f, 0f), rot * Quaternion.Euler(0f, 0f, -6f), V(0.03f, 0.9f, 1.1f));
            RotCollider(k, c + rot * V(0f, 0.47f, 0f), rot, V(1.8f, 0.95f, 1.2f));
            return true;
        }

        /// <summary>Chapa de metal quebrada/torta encostada (no chão).</summary>
        private void BrokenPanel(FacilityKit k, Vector3 c, Random rng)
        {
            float yaw = rng.Next(360);
            var rot = Quaternion.Euler(0f, yaw, 0f);
            k.RotBox(corrugated, c + rot * V(0f, 0.55f, 0f), rot * Quaternion.Euler(-62f, 0f, 6f), V(1.2f, 1.3f, 0.03f));
            k.RotBox(corrugated, c + rot * V(0.4f, 0.04f, 0.7f), rot * Quaternion.Euler(0f, 30f, 3f), V(0.6f, 0.03f, 0.5f));
        }

        /// <summary>Peças mecânicas espalhadas (engrenagens, parafusos, pedaços de cano).</summary>
        private void MechParts(FacilityKit k, Vector3 c, Random rng)
        {
            for (int i = 0; i < 6; i++)
            {
                var p = c + V(Rnd(rng, -0.7f, 0.7f), 0f, Rnd(rng, -0.7f, 0.7f));
                switch (i % 3)
                {
                    case 0:
                        k.Cylinder(steel, p, p + Vector3.up * 0.05f, Rnd(rng, 0.08f, 0.18f), 12, caps: true);
                        break;
                    case 1:
                        var dir = Quaternion.Euler(0f, rng.Next(360), 0f) * Vector3.forward;
                        k.Cylinder(rusty, p + Vector3.up * 0.05f, p + Vector3.up * 0.05f + dir * Rnd(rng, 0.3f, 0.6f), 0.05f, 8, caps: true);
                        break;
                    default:
                        k.RotBox(steel, p + Vector3.up * 0.03f, Quaternion.Euler(0f, rng.Next(360), 0f), V(0.12f, 0.06f, 0.06f));
                        break;
                }
            }
        }

        /// <summary>Pôster da Company colado na parede (normal num eixo), com fita nos cantos.</summary>
        private void PosterAt(FacilityKit k, Vector3 wall, Vector3 normal, int variant)
        {
            k.Quad(variant % 2 == 0 ? posterA : posterB, wall + normal * 0.016f, normal, 0.75f, 1.0f);
        }

        /// <summary>Mancha de óleo no chão.</summary>
        private void OilStain(FacilityKit k, Vector3 c, float r, Random rng) => Puddle(k, c, r, oil, rng);

        /// <summary>Cacos de vidro no chão.</summary>
        private void BrokenGlass(FacilityKit k, Vector3 c, Random rng)
        {
            for (int i = 0; i < 10; i++)
            {
                var p = c + V(Rnd(rng, -0.8f, 0.8f), 0.012f, Rnd(rng, -0.8f, 0.8f));
                k.RotBox(glassSheen, p, Quaternion.Euler(rng.Next(-10, 10), rng.Next(360), rng.Next(-10, 10)), V(Rnd(rng, 0.06f, 0.22f), 0.01f, Rnd(rng, 0.05f, 0.18f)));
            }
        }

        /// <summary>Contêiner de armazenamento (de navio, corrugado) com as portas na frente (f).</summary>
        private bool StorageContainer(FacilityKit k, Vector3 c, int f, string label, int seed)
        {
            const float w = 1.25f, len = 3.1f, h = 2.7f;
            if (!OClaim(c, f, -w - 0.4f, -len - 0.4f, w + 0.4f, len + 1.2f))
            {
                return false;
            }
            var body = kit.Mat("ShippingContainerBlue", new Color(0.2f, 0.3f, 0.45f));
            OBox(k, body, c, f, -w, 0f, -len, w, h, len);
            OCol(k, c, f, -w, 0f, -len, w, h, len);
            OBox(k, steel, c, f, -w - 0.03f, h - 0.12f, -len - 0.03f, w + 0.03f, h + 0.03f, len + 0.03f);
            OBox(k, steel, c, f, -w - 0.03f, 0f, -len - 0.03f, w + 0.03f, 0.12f, len + 0.03f);
            OBox(k, body, c, f, -w + 0.05f, 0.12f, len, -0.02f, h - 0.12f, len + 0.05f);
            OBox(k, body, c, f, 0.02f, 0.12f, len, w - 0.05f, h - 0.12f, len + 0.05f);
            foreach (float u in new[] { -0.75f, -0.35f, 0.35f, 0.75f })
            {
                OBox(k, steel, c, f, u - 0.03f, 0.15f, len + 0.05f, u + 0.03f, h - 0.15f, len + 0.1f);
            }
            k.Label(label, At(c, f, 0f, h * 0.62f, len + 0.11f), DirVec(f), 1.5f, Ink, seed);
            return true;
        }

        // ------------------------------------------------------------------ áreas de apoio

        /// <summary>Cama de solteiro de ferro na parede d (colchão, travesseiro, cobertor bagunçado).</summary>
        private bool SingleBed(FacilityKit k, DepthsNode n, int d, float half, float u, Random rng)
        {
            half = Wd(d, half);
            if (!OffDoor(n, d, u, 0.7f) || !Claim(S(d, u - 0.7f, 0f, half - 2.8f), S(d, u + 0.7f, 0f, half)))
            {
                return false;
            }
            WBox(k, steel, d, u - 0.55f, 0.4f, half - 2.4f, u + 0.55f, 0.48f, half - 0.05f);
            foreach (float du in new[] { -0.52f, 0.52f })
            {
                foreach (float v in new[] { half - 2.37f, half - 0.08f })
                {
                    WBox(k, steel, d, u + du - 0.03f, 0f, v - 0.03f, u + du + 0.03f, v > half - 1f ? 1.1f : 0.8f, v + 0.03f);
                }
            }
            WBox(k, steel, d, u - 0.55f, 0.9f, half - 0.11f, u + 0.55f, 1.05f, half - 0.05f);
            WBox(k, tarp, d, u - 0.5f, 0.48f, half - 2.35f, u + 0.5f, 0.66f, half - 0.1f);
            WBox(k, cream, d, u - 0.35f, 0.66f, half - 0.55f, u + 0.35f, 0.8f, half - 0.15f);
            var blanket = S(d, u + Rnd(rng, -0.1f, 0.1f), 0.68f, half - 1.4f);
            k.RotBox(fabricGray, blanket, Quaternion.LookRotation(-DirVec(d)) * Quaternion.Euler(0f, rng.Next(-15, 15), 2f), V(1.0f, 0.05f, 1.1f));
            k.Collider(Vector3.Min(S(d, u - 0.55f, 0f, half - 2.4f), S(d, u + 0.55f, 0.66f, half)), Vector3.Max(S(d, u - 0.55f, 0f, half - 2.4f), S(d, u + 0.55f, 0.66f, half)));
            return true;
        }

        /// <summary>Colchão velho no chão (manchado).</summary>
        private bool Mattress(FacilityKit k, Vector3 c, float yaw, Random rng)
        {
            if (!Claim(c - V(1.2f, 0f, 1.2f), c + V(1.2f, 0f, 1.2f)))
            {
                return false;
            }
            var rot = Quaternion.Euler(0f, yaw, 0f);
            k.RotBox(tarp, c + Vector3.up * 0.1f, rot, V(1.0f, 0.2f, 2.0f));
            k.RotBox(stain, c + rot * V(0.15f, 0.201f, 0.3f), rot, V(0.35f, 0.002f, 0.45f));
            RotCollider(k, c + Vector3.up * 0.1f, rot, V(1.0f, 0.2f, 2.0f));
            return true;
        }

        /// <summary>Micro-ondas em cima de um tampo (porta de vidro escura, painel).</summary>
        private void Microwave(FacilityKit k, Vector3 top, int f)
        {
            OBox(k, ceramic, top, f, -0.3f, 0f, -0.22f, 0.3f, 0.32f, 0.2f);
            OBox(k, black, top, f, -0.26f, 0.05f, 0.2f, 0.1f, 0.28f, 0.205f);
            OBox(k, steel, top, f, 0.14f, 0.05f, 0.2f, 0.27f, 0.28f, 0.205f);
            OBox(k, screenGreen, top, f, 0.16f, 0.22f, 0.205f, 0.25f, 0.26f, 0.21f);
        }

        /// <summary>Geladeira alta (duas portas, puxadores) na parede d.</summary>
        private bool Fridge(FacilityKit k, DepthsNode n, int d, float half, float u)
        {
            half = Wd(d, half);
            if (!OffDoor(n, d, u, 0.6f) || !Claim(S(d, u - 0.6f, 0f, half - 1.8f), S(d, u + 0.6f, 0f, half)))
            {
                return false;
            }
            WBox(k, whitePanel, d, u - 0.5f, 0f, half - 0.85f, u + 0.5f, 2.3f, half);
            WBox(k, steel, d, u - 0.5f, 1.45f, half - 0.86f, u + 0.5f, 1.48f, half - 0.85f);
            WBox(k, steel, d, u + 0.36f, 1.6f, half - 0.92f, u + 0.42f, 2.0f, half - 0.85f);
            WBox(k, steel, d, u + 0.36f, 0.8f, half - 0.92f, u + 0.42f, 1.3f, half - 0.85f);
            k.Collider(Vector3.Min(S(d, u - 0.5f, 0f, half - 0.85f), S(d, u + 0.5f, 2.3f, half)), Vector3.Max(S(d, u - 0.5f, 0f, half - 0.85f), S(d, u + 0.5f, 2.3f, half)));
            return true;
        }

        /// <summary>Bebedouro de galão (azul) na parede d.</summary>
        private bool WaterCooler(FacilityKit k, DepthsNode n, int d, float half, float u)
        {
            half = Wd(d, half);
            if (!OffDoor(n, d, u, 0.4f) || !Claim(S(d, u - 0.45f, 0f, half - 1.3f), S(d, u + 0.45f, 0f, half)))
            {
                return false;
            }
            // corpo de plástico creme encostado na parede (rodapé escuro, frisos, grade de ventilação atrás/dos lados)
            var plastic = kit.Plain("CoolerPlastic", new Color(0.82f, 0.8f, 0.74f));
            var darkPlastic = kit.Plain("CoolerDark", new Color(0.16f, 0.17f, 0.18f));
            float back = half - 0.04f, front = half - 0.5f, w = 0.24f;
            WBox(k, darkPlastic, d, u - w, 0f, front + 0.02f, u + w, 0.08f, back);
            WBox(k, plastic, d, u - w, 0.08f, front, u + w, 1.12f, back);
            foreach (float s in new[] { -1f, 1f })
            {
                // friso vertical nas quinas da frente e grade lateral do compressor
                WBox(k, darkPlastic, d, u + s * w - 0.012f, 0.1f, front - 0.004f, u + s * w + 0.012f, 1.1f, front + 0.02f);
                for (float y = 0.18f; y < 0.5f; y += 0.06f)
                {
                    WBox(k, darkPlastic, d, s > 0 ? u + w : u - w - 0.004f, y, back - 0.3f, s > 0 ? u + w + 0.004f : u - w, y + 0.025f, back - 0.06f);
                }
            }
            // tampo com colar escuro onde o galão encaixa
            WBox(k, plastic, d, u - w - 0.01f, 1.12f, front - 0.01f, u + w + 0.01f, 1.16f, back);
            var seat = S(d, u, 1.16f, (front + back) / 2f);
            k.Cylinder(darkPlastic, seat, seat + Vector3.up * 0.05f, 0.15f, 18, caps: true);
            // galão de 20 L de cabeça para baixo: gargalo, ombro, corpo com 3 anéis, fundo, linha d'água
            var jug = kit.Glow("CoolerJug", new Color(0.32f, 0.52f, 0.7f));
            var jugDark = kit.Glow("CoolerJugEmpty", new Color(0.12f, 0.2f, 0.28f));
            var b0 = seat + Vector3.up * 0.05f;
            k.Cylinder(jug, b0, b0 + Vector3.up * 0.07f, 0.055f, 12, caps: true);
            k.Cylinder(jug, b0 + Vector3.up * 0.07f, b0 + Vector3.up * 0.12f, 0.11f, 16, caps: true);
            k.Cylinder(jug, b0 + Vector3.up * 0.12f, b0 + Vector3.up * 0.16f, 0.15f, 16, caps: true);
            k.Cylinder(jug, b0 + Vector3.up * 0.16f, b0 + Vector3.up * 0.42f, 0.17f, 18, caps: true);
            k.Cylinder(jugDark, b0 + Vector3.up * 0.42f, b0 + Vector3.up * 0.58f, 0.17f, 18, caps: true);   // parte vazia (o fundo, em cima)
            foreach (float y in new[] { 0.22f, 0.34f, 0.5f })
            {
                k.Cylinder(y < 0.42f ? jug : jugDark, b0 + Vector3.up * y, b0 + Vector3.up * (y + 0.025f), 0.178f, 18, caps: true);
            }
            k.Cylinder(jugDark, b0 + Vector3.up * 0.58f, b0 + Vector3.up * 0.6f, 0.15f, 16, caps: true);
            // nicho do dispensador: fundo escuro, 2 torneiras (vermelha quente, azul fria), bandeja com grade
            WBox(k, black, d, u - 0.17f, 0.62f, front - 0.002f, u + 0.17f, 0.95f, front + 0.08f);
            var hot = kit.Plain("TapHot", new Color(0.75f, 0.1f, 0.08f));
            var cold = kit.Plain("TapCold", new Color(0.1f, 0.3f, 0.8f));
            foreach (float s in new[] { -1f, 1f })
            {
                var tap = S(d, u + s * 0.08f, 0.86f, front);
                k.Cylinder(steel, tap, tap - DirVec(d) * 0.05f, 0.022f, 8, caps: true);
                k.Cylinder(s < 0 ? hot : cold, tap - DirVec(d) * 0.05f + Vector3.up * 0.01f, tap - DirVec(d) * 0.05f + Vector3.up * 0.06f, 0.018f, 8, caps: true);
                k.Cylinder(steel, tap - DirVec(d) * 0.05f, tap - DirVec(d) * 0.05f - Vector3.up * 0.04f, 0.01f, 6);
            }
            WBox(k, darkPlastic, d, u - 0.16f, 0.62f, front - 0.1f, u + 0.16f, 0.66f, front + 0.02f);
            for (float s = -0.13f; s <= 0.131f; s += 0.035f)
            {
                WBox(k, steel, d, u + s - 0.006f, 0.66f, front - 0.095f, u + s + 0.006f, 0.665f, front);
            }
            // luzes de aquecendo/resfriando acima do nicho e a etiqueta de manutenção
            var ledR = S(d, u - 0.06f, 1.02f, front - 0.004f);
            var ledB = S(d, u + 0.06f, 1.02f, front - 0.004f);
            k.Cylinder(kit.Glow("CoolerLedRed", new Color(1.4f, 0.2f, 0.1f)), ledR, ledR - DirVec(d) * 0.006f, 0.012f, 8, caps: true);
            k.Cylinder(kit.Glow("CoolerLedBlue", new Color(0.2f, 0.5f, 1.4f)), ledB, ledB - DirVec(d) * 0.006f, 0.012f, 8, caps: true);
            k.Label("SERVICED 03/??", S(d, u, 0.35f, front - 0.003f), Inward(d), 0.32f, new Color(0.2f, 0.2f, 0.2f), 8760 + (int)(u * 10), wear: 0.25f);
            // porta-copos de papel na lateral + 2 copos amassados no chão
            var side = Vector3.Cross(Vector3.up, DirVec(d));
            var cupTube = S(d, u, 0.7f, front + 0.15f) + side * (w + 0.05f);
            k.Cylinder(steel, cupTube, cupTube + Vector3.up * 0.32f, 0.045f, 10, caps: true);
            var cupMat = kit.Plain("PaperCup", new Color(0.93f, 0.92f, 0.88f));
            k.Cylinder(cupMat, cupTube - Vector3.up * 0.05f, cupTube, 0.04f, 10, caps: true);
            var c1 = S(d, u - 0.35f, 0f, front - 0.25f);
            k.RotBox(cupMat, c1 + Vector3.up * 0.035f, Quaternion.Euler(90f, 30f, 0f), V(0.07f, 0.1f, 0.06f));
            k.Collider(Vector3.Min(S(d, u - 0.3f, 0f, front), S(d, u + 0.3f, 1.8f, half)), Vector3.Max(S(d, u - 0.3f, 0f, front), S(d, u + 0.3f, 1.8f, half)));
            return true;
        }

        /// <summary>Carrinho de limpeza (balde, esfregão, saco de lixo).</summary>
        private bool JanitorCart(FacilityKit k, Vector3 c, int f)
        {
            if (!OClaim(c, f, -0.9f, -0.7f, 0.9f, 0.7f))
            {
                return false;
            }
            var yb = kit.Plain("JanitorYellow", new Color(0.85f, 0.65f, 0.1f));
            OBox(k, yb, c, f, -0.55f, 0.15f, -0.3f, 0.55f, 0.2f, 0.3f);
            OBox(k, yb, c, f, -0.55f, 0.2f, -0.3f, -0.5f, 1.0f, 0.3f);
            OBox(k, yb, c, f, -0.55f, 0.95f, -0.3f, 0.1f, 1.0f, 0.3f);
            var bucket = At(c, f, 0.25f, 0.2f, 0f);
            k.Cylinder(yb, bucket, bucket + Vector3.up * 0.35f, 0.22f, 12, caps: true);
            k.Cylinder(steel, bucket + Vector3.up * 0.2f, bucket + Vector3.up * 1.4f + DirVec(f) * 0.1f, 0.02f, 6);
            var bag = At(c, f, -0.25f, 0.2f, 0f);
            k.Cylinder(bodyBag, bag, bag + Vector3.up * 0.6f, 0.22f, 10, caps: true);
            foreach (float u in new[] { -0.5f, 0.5f })
            {
                foreach (float v in new[] { -0.25f, 0.25f })
                {
                    var w = At(c, f, u, 0.06f, v);
                    k.Cylinder(rubber, w - V(0.03f, 0f, 0f), w + V(0.03f, 0f, 0f), 0.06f, 8, caps: true);
                }
            }
            OCol(k, c, f, -0.55f, 0f, -0.3f, 0.55f, 1.0f, 0.3f);
            return true;
        }

        /// <summary>Mesa de reunião comprida com cadeiras dos dois lados.</summary>
        private bool MeetingTable(FacilityKit k, Vector3 c, int f, Random rng)
        {
            const float hl = 1.6f, hw = 0.6f;
            if (!OClaim(c, f, -hl - 1.2f, -hw - 1.2f, hl + 1.2f, hw + 1.2f))
            {
                return false;
            }
            OBox(k, furnWood, c, f, -hl, 0.95f, -hw, hl, 1.02f, hw);
            foreach (float u in new[] { -hl + 0.3f, hl - 0.3f })
            {
                OBox(k, steel, c, f, u - 0.05f, 0f, -0.3f, u + 0.05f, 0.95f, 0.3f);
                OBox(k, steel, c, f, u - 0.25f, 0f, -0.35f, u + 0.25f, 0.05f, 0.35f);
            }
            OCol(k, c, f, -hl, 0f, -hw, hl, 1.02f, hw);
            for (int i = 0; i < 3; i++)
            {
                float u = -1.0f + i * 1.0f;
                Chair(k, At(c, f, u, 0f, hw + 0.55f), Quaternion.LookRotation(-DirVec(f)).eulerAngles.y + rng.Next(-10, 10), knocked: rng.NextDouble() < 0.1);
                Chair(k, At(c, f, u, 0f, -hw - 0.55f), Quaternion.LookRotation(DirVec(f)).eulerAngles.y + rng.Next(-10, 10));
            }
            for (int i = 0; i < 4; i++)
            {
                k.RotBox(paper, At(c, f, Rnd(rng, -1.3f, 1.3f), 1.025f + i * 0.002f, Rnd(rng, -0.4f, 0.4f)), Quaternion.Euler(0f, rng.Next(360), 0f), V(0.3f, 0.004f, 0.42f));
            }
            return true;
        }

        /// <summary>Divisória de escritório (painéis de tecido com moldura) de a até b.</summary>
        private void Partition(FacilityKit k, Vector3 a, Vector3 b)
        {
            var d = b - a;
            var rot = Quaternion.LookRotation(d.normalized);
            int panels = Mathf.Max(1, Mathf.RoundToInt(d.magnitude / 1.2f));
            for (int i = 0; i < panels; i++)
            {
                var p = a + d * ((i + 0.5f) / panels);
                k.RotBox(fabricGray, p + Vector3.up * 0.85f, rot, V(0.05f, 1.6f, d.magnitude / panels - 0.06f));
                k.RotBox(steel, p - d.normalized * (d.magnitude / panels / 2f) + Vector3.up * 0.85f, rot, V(0.07f, 1.7f, 0.06f));
            }
            k.RotBox(steel, (a + b) / 2f + Vector3.up * 1.7f, rot, V(0.07f, 0.04f, d.magnitude));
            RotCollider(k, (a + b) / 2f + Vector3.up * 0.85f, rot, V(0.1f, 1.7f, d.magnitude));
        }

        /// <summary>Quadro branco na parede d (rabiscos, a bandeja dos pincéis).</summary>
        private bool Whiteboard(FacilityKit k, DepthsNode n, int d, float half, float u, string text, int seed)
        {
            half = Wd(d, half);
            if (!OffDoor(n, d, u, 1.2f) || !Claim(S(d, u - 1.2f, 0f, half - 0.6f), S(d, u + 1.2f, 0f, half)))
            {
                return false;
            }
            var inward = -DirVec(d);
            WBox(k, steel, d, u - 1.15f, 1.2f, half - 0.04f, u + 1.15f, 2.5f, half);
            WBox(k, kit.Plain("Whiteboard", new Color(0.92f, 0.93f, 0.92f)), d, u - 1.1f, 1.25f, half - 0.045f, u + 1.1f, 2.45f, half - 0.04f);
            WBox(k, steel, d, u - 0.8f, 1.15f, half - 0.12f, u + 0.8f, 1.2f, half);
            if (!string.IsNullOrEmpty(text))
            {
                k.Label(text, S(d, u - 0.1f, 2.1f, half - 0.047f), inward, Mathf.Min(1.9f, 0.13f * text.Length), new Color(0.1f, 0.15f, 0.45f), seed, wear: 0.05f);
            }
            var rng = new Random(seed);
            for (int i = 0; i < 5; i++)
            {
                var a = S(d, u - 0.9f + (float)rng.NextDouble() * 1.6f, 1.4f + (float)rng.NextDouble() * 0.5f, half - 0.047f);
                var b = a + Vector3.up * Rnd(rng, -0.1f, 0.1f) + Vector3.Cross(Vector3.up, inward) * Rnd(rng, 0.2f, 0.5f);
                k.Beam(i % 2 == 0 ? black : redBody, a, b, 0.012f);
            }
            return true;
        }
    }
}

using System.Collections.Generic;
using BowserMod.World;
using UnityEngine;
using Faces = BowserMod.Company.FacilityKit.Faces;
using Random = System.Random;

namespace BowserMod.Company
{
    /// <summary>Peças das salas novas (referências 8-17): tanques, cápsulas, mesas, cadeiras, armários, prateleiras, CRTs, salinhas.</summary>
    internal partial class DepthsManager
    {
        private Material frostCut, podInner, curtainCloth;
        private Material glassSheen;
        private Material specimenYellow, specimenGreen, testPodGlass, frostPod, fire, frosted, binders, bulletin, vending, cooler, paper, tarp,
            signBio, signRad, signCross, ceramic, redBody, cctvA, cctvB;

        private void DecorMaterials()
        {
            // as imagens que dão a volta no cilindro: ~1 repetição na volta, 1 na altura
            specimenYellow = kit.GlowTex("SpecimenYellow", PropTex.Specimen(new Color(0.95f, 0.85f, 0.25f)), 0.8f, new Vector2(0.18f, 0.33f));
            specimenGreen = kit.GlowTex("SpecimenGreen", PropTex.Specimen(new Color(0.35f, 0.95f, 0.45f)), 0.7f, new Vector2(0.18f, 0.33f));
            glassSheen = kit.Glow("TestPodSheen", new Color(0.32f, 0.38f, 0.42f));
            testPodGlass = kit.GlowTex("TestPodGlass", PropTex.TestPod(), 0.85f, new Vector2(0.16f, 0.34f));
            frostPod = kit.GlowTex("FrostPod", PropTex.FrostPod(), 0.75f);
            fire = kit.GlowTex("Fire", PropTex.Fire(), 1.3f);
            frosted = kit.Textured("Frosted", PropTex.Frosted(), false, new Vector2(0.3f, 0.3f));
            binders = kit.Textured("Binders", PropTex.Binders(), false, new Vector2(0.55f, 2.4f));
            bulletin = kit.Textured("Bulletin", PropTex.Bulletin(), false, Vector2.one);
            vending = kit.GlowTex("Vending", PropTex.Vending(), 0.9f);
            cooler = kit.GlowTex("Cooler", PropTex.Cooler(), 0.8f);
            paper = kit.Plain("Paper", new Color(0.82f, 0.8f, 0.74f));
            tarp = kit.Mat("Tarp", new Color(0.55f, 0.6f, 0.58f));
            signBio = kit.Textured("SignBio", PropTex.Sign(0), false, Vector2.one);
            signRad = kit.Textured("SignRad", PropTex.Sign(1), false, Vector2.one);
            signCross = kit.Textured("SignCross", PropTex.Sign(2), false, Vector2.one);
            ceramic = kit.TexMat("TexPanel", "TexturesCom_Metal_SteelBattered_512_albedo", new Color(0.86f, 0.84f, 0.78f), new Vector2(0.6f, 0.6f), "DirtySmoothSteel");
            redBody = kit.TexMat("TexRedPaint", "TexturesCom_Metal_SteelBattered_512_albedo", new Color(0.78f, 0.16f, 0.12f), new Vector2(0.6f, 0.6f), "DirtySmoothSteel");
            cctvA = kit.GlowTex("CctvA", PropTex.Cctv(0), 0.8f);
            cctvB = kit.GlowTex("CctvB", PropTex.Cctv(1), 0.8f);
            frostCut = kit.Textured("FrostCut", PropTex.FrostCutout(), true, Vector2.one);
            podInner = kit.Glow("PodInner", new Color(0.32f, 0.45f, 0.55f));
            curtainCloth = kit.TexMat("TexCurtain", "Tarp", new Color(0.72f, 0.82f, 0.8f), new Vector2(0.5f, 0.5f), "Tarp");
        }

        // ------------------------------------------------------------------ lados

        /// <summary>Primeiro lado fechado a partir de <paramref name="prefer"/> (ou o próprio, se todos têm porta).</summary>
        private static int BackSide(DepthsNode n, int prefer = 0)
        {
            for (int i = 0; i < 4; i++)
            {
                int d = (prefer + i) % 4;
                if (!n.Open[d])
                {
                    return d;
                }
            }
            return prefer;
        }

        private static List<int> ClosedSides(DepthsNode n)
        {
            var list = new List<int>();
            for (int d = 0; d < 4; d++)
            {
                if (!n.Open[d])
                {
                    list.Add(d);
                }
            }
            return list;
        }

        /// <summary>Faixa de u ao longo de um lado que não cai na passagem (se houver porta nele).</summary>
        private static bool OffDoor(DepthsNode n, int d, float u, float halfWidth) => !n.Open[d] || Mathf.Abs(u - n.DoorU[d]) - halfWidth > DoorHalf + 1.4f;

        // ------------------------------------------------------------------ móveis da nave

        /// <summary>Móvel da nave do jogo (VanillaProps: frente +Z; arquivo e armário ao contrário) de frente para <paramref name="d"/>.</summary>
        private bool Ship(FacilityKit k, string name, Vector3 floor, int d, float extraYaw = 0f, float margin = 0.25f)
        {
            var t = VanillaProps.Get(name);
            if (t == null)
            {
                return false;
            }
            float yaw = d * 90f + (name == "File Cabinet" || name == "Cupboard" ? 180f : 0f) + extraYaw;
            bool swap = Mathf.RoundToInt(yaw / 90f) % 2 != 0;
            float ex = (swap ? t.Bounds.size.z : t.Bounds.size.x) / 2f + margin;
            float ez = (swap ? t.Bounds.size.x : t.Bounds.size.z) / 2f + margin;
            if (!Claim(floor - V(ex, 0f, ez), floor + V(ex, 0f, ez)))
            {
                return false;
            }
            CompanyProps.Spawn(t, k.Root, floor, yaw, 1f, kitLayer, kitTag, out _);
            return true;
        }

        // ------------------------------------------------------------------ peças montadas

        /// <summary>Tanque de vidro com líquido (imagem que dá a volta), base e tampa de aço, anel amarelo.</summary>
        private bool Tank(FacilityKit k, Vector3 floor, float r, float h, Material liquid, bool pipeUp, float ceiling)
        {
            if (!Claim(floor - V(r + 0.5f, 0f, r + 0.5f), floor + V(r + 0.5f, 0f, r + 0.5f)))
            {
                return false;
            }
            const float baseH = 0.7f, capH = 0.6f;
            k.Cylinder(steel, floor, floor + Vector3.up * baseH, r + 0.18f, 20, caps: true);
            k.Cylinder(liquid, floor + Vector3.up * baseH, floor + Vector3.up * (baseH + h), r, 20);
            k.Cylinder(steel, floor + Vector3.up * (baseH + h), floor + Vector3.up * (baseH + h + capH), r + 0.18f, 20, caps: true);
            k.Cylinder(yellowPipe, floor + Vector3.up * (baseH - 0.08f), floor + Vector3.up * baseH, r + 0.22f, 20);
            for (int i = 0; i < 4; i++)
            {
                float a = i * Mathf.PI / 2f + Mathf.PI / 4f;
                var p = floor + V(Mathf.Cos(a), 0f, Mathf.Sin(a)) * (r + 0.05f);
                k.Box(steel, p + V(-0.05f, baseH, -0.05f), p + V(0.05f, baseH + h, 0.05f));
            }
            if (pipeUp)
            {
                k.Cylinder(yellowPipe, floor + Vector3.up * (baseH + h + capH), floor + Vector3.up * ceiling, 0.14f, 10);
            }
            k.Point(floor + Vector3.up * (baseH + h * 0.6f), Color.Lerp(Color.white, new Color(1f, 0.9f, 0.4f), 0.5f), 35f, 4f, false);
            k.Collider(floor - V(r + 0.18f, 0f, r + 0.18f), floor + V(r + 0.18f, baseH + h + capH, r + 0.18f));
            return true;
        }

        /// <summary>Mesa simples de aço (tampo, pés, gaveteiro), de frente para d (quem usa fica do lado +d).</summary>
        private bool Desk(FacilityKit k, Vector3 c, int d, float width, float depth = 0.9f)
        {
            var f = DirVec(d);
            var r = Vector3.Cross(Vector3.up, f);
            Vector3 P(float u, float y, float v) => c + r * u + Vector3.up * y + f * v;
            const float top = 1.02f;
            if (!Claim(P(-width / 2f - 0.2f, 0f, -depth / 2f - 0.1f), P(width / 2f + 0.2f, 0f, depth / 2f + 1.1f)))
            {
                return false;
            }
            k.Box(deskMetal, P(-width / 2f, top - 0.06f, -depth / 2f), P(width / 2f, top, depth / 2f));
            foreach (float u in new[] { -width / 2f + 0.06f, width / 2f - 0.06f })
            {
                foreach (float v in new[] { -depth / 2f + 0.06f, depth / 2f - 0.06f })
                {
                    k.Box(steel, P(u - 0.04f, 0f, v - 0.04f), P(u + 0.04f, top - 0.06f, v + 0.04f));
                }
            }
            k.Box(deskMetal, P(width / 2f - 0.55f, 0.05f, -depth / 2f + 0.05f), P(width / 2f - 0.08f, top - 0.08f, depth / 2f - 0.05f));
            for (int i = 0; i < 3; i++)
            {
                float y = 0.2f + i * 0.28f;
                k.Box(steel, P(width / 2f - 0.4f, y, depth / 2f - 0.04f), P(width / 2f - 0.22f, y + 0.03f, depth / 2f - 0.01f));
            }
            k.Collider(P(-width / 2f, 0f, -depth / 2f), P(width / 2f, top, depth / 2f));
            return true;
        }

        /// <summary>Cadeira de escritório: assento e encosto estofados, estrutura de aço, colisão; derrubada = deitada de lado.</summary>
        private void Chair(FacilityKit k, Vector3 c, float yaw, bool knocked = false)
        {
            var rot = Quaternion.Euler(knocked ? 80f : 0f, yaw, knocked ? 20f : 0f);
            var o = c + (knocked ? Vector3.up * 0.3f : Vector3.zero);
            void B(Material m, Vector3 center, Vector3 size) => k.RotBox(m, o + rot * center, rot, size);
            // estrutura
            foreach (float x in new[] { -0.27f, 0.27f })
            {
                foreach (float z in new[] { -0.26f, 0.26f })
                {
                    B(steel, V(x, 0.33f, z), V(0.05f, 0.66f, 0.05f));
                }
                B(steel, V(x, 0.12f, 0f), V(0.04f, 0.04f, 0.56f));
                B(steel, V(x, 0.95f, -0.29f), V(0.05f, 0.62f, 0.05f));
            }
            B(steel, V(0f, 0.64f, 0f), V(0.62f, 0.04f, 0.6f));
            // estofado
            B(rubber, V(0f, 0.71f, 0.01f), V(0.6f, 0.1f, 0.58f));
            B(rubber, V(0f, 1.05f, -0.3f), V(0.56f, 0.5f, 0.09f));
            if (!knocked)
            {
                RotCollider(k, o + rot * V(0f, 0.55f, 0f), rot, V(0.64f, 1.1f, 0.64f));
            }
            else
            {
                RotCollider(k, o + rot * V(0f, 0.6f, -0.05f), rot, V(0.64f, 1.1f, 0.7f));
            }
        }

        private void Stool(FacilityKit k, Vector3 c)
        {
            k.Cylinder(steel, c + Vector3.up * 0.7f, c + Vector3.up * 0.78f, 0.22f, 12, caps: true);
            k.Cylinder(steel, c, c + Vector3.up * 0.7f, 0.04f, 6);
            k.Cylinder(steel, c, c + Vector3.up * 0.04f, 0.2f, 12, caps: true);
            k.Collider(c - V(0.22f, 0f, 0.22f), c + V(0.22f, 0.78f, 0.22f));
        }

        /// <summary>Luminária de mesa (luz quente pequena).</summary>
        private void DeskLamp(FacilityKit k, Vector3 deskTop, int d)
        {
            var f = DirVec(d);
            k.Cylinder(steel, deskTop, deskTop + Vector3.up * 0.04f, 0.1f, 10, caps: true);
            k.Beam(steel, deskTop, deskTop + Vector3.up * 0.45f - f * 0.05f, 0.025f);
            k.Beam(steel, deskTop + Vector3.up * 0.45f - f * 0.05f, deskTop + Vector3.up * 0.5f + f * 0.25f, 0.025f);
            k.Cylinder(steel, deskTop + Vector3.up * 0.5f + f * 0.25f, deskTop + Vector3.up * 0.38f + f * 0.32f, 0.11f, 10, caps: true);
            k.Point(deskTop + Vector3.up * 0.3f + f * 0.32f, new Color(1f, 0.82f, 0.55f), 5f, 2.2f, false);
        }

        /// <summary>Monitor de tubo (CRT) em cima de uma mesa, de frente para d.</summary>
        private void Crt(FacilityKit k, Vector3 deskTop, int d, Material screen)
        {
            var f = DirVec(d);
            var r = Vector3.Cross(Vector3.up, f);
            Vector3 P(float u, float y, float v) => deskTop + r * u + Vector3.up * y + f * v;
            k.Box(ceramic, P(-0.28f, 0f, -0.3f), P(0.28f, 0.48f, 0.15f));
            k.Box(ceramic, P(-0.2f, 0.06f, -0.48f), P(0.2f, 0.42f, -0.3f));
            k.Quad(screen, P(0f, 0.25f, 0.152f), f, 0.42f, 0.32f);
        }

        /// <summary>Fileira de armários de aço com frestas e números, encostada na parede do lado d.</summary>
        private bool Lockers(FacilityKit k, DepthsNode n, int d, float half, float u0, int count, Material body)
        {
            half = Wd(d, half);
            const float w = 0.62f, h = 2.5f, depth = 0.6f;
            if (!Claim(S(d, u0 - 0.1f, 0f, half - depth - 1.0f), S(d, u0 + count * w + 0.1f, 0f, half)))
            {
                return false;
            }
            var inward = -DirVec(d);
            for (int i = 0; i < count; i++)
            {
                float u = u0 + i * w;
                k.Box(body, S(d, u + 0.01f, 0f, half - depth), S(d, u + w - 0.01f, h, half));
                for (int s = 0; s < 4; s++)
                {
                    float y = h - 0.35f - s * 0.07f;
                    k.Box(black, S(d, u + 0.15f, y, half - depth - 0.004f), S(d, u + w - 0.15f, y + 0.03f, half - depth));
                }
                k.Box(steel, S(d, u + w - 0.14f, 1.2f, half - depth - 0.03f), S(d, u + w - 0.1f, 1.45f, half - depth));
                k.Label($"{i + 1:00}", S(d, u + w / 2f, h - 0.7f, half - depth - 0.006f), inward, 0.22f, Ink, 1600 + i, wear: 0.05f);
            }
            k.Collider(S(d, u0, 0f, half - depth), S(d, u0 + count * w, h, half));
            return true;
        }

        /// <summary>Estante de arquivo (montantes, prateleiras, pastas dos dois lados) de <paramref name="a"/> a <paramref name="b"/> no chão.</summary>
        private bool ArchiveShelf(FacilityKit k, Vector3 a, Vector3 b, float height)
        {
            var dir = (b - a).normalized;
            var side = Vector3.Cross(Vector3.up, dir);
            const float depth = 0.45f;
            if (!Claim(a - side * (depth + 0.3f) - dir * 0.3f, b + side * (depth + 0.3f) + dir * 0.3f))
            {
                return false;
            }
            float len = (b - a).magnitude;
            int posts = Mathf.Max(2, Mathf.CeilToInt(len / 1.8f) + 1);
            for (int i = 0; i < posts; i++)
            {
                var p = a + dir * (len * i / (posts - 1));
                foreach (float s in new[] { -1f, 1f })
                {
                    var q = p + side * (s * depth);
                    k.Box(steel, q - V(0.03f, 0f, 0.03f), q + V(0.03f, height, 0.03f));
                }
            }
            for (float y = 0.15f; y < height; y += 0.6f)
            {
                k.Box(steel, Vector3.Min(a - side * depth, b + side * depth) + Vector3.up * y, Vector3.Max(a - side * depth, b + side * depth) + Vector3.up * (y + 0.04f));
                if (y + 0.45f < height)
                {
                    // pastas (a imagem das lombadas), dos dois lados
                    k.Box(binders, Vector3.Min(a - side * (depth - 0.05f), b + side * (depth - 0.05f)) + Vector3.up * (y + 0.04f),
                        Vector3.Max(a - side * (depth - 0.05f), b + side * (depth - 0.05f)) + Vector3.up * (y + 0.42f));
                }
            }
            k.Collider(Vector3.Min(a - side * depth, b + side * depth), Vector3.Max(a - side * depth, b + side * depth) + Vector3.up * height);
            return true;
        }

        /// <summary>Placa quadrada (imagem) na parede.</summary>
        private void Sign(FacilityKit k, Vector3 center, Vector3 normal, Material m, float size)
        {
            k.Quad(m, center + normal * 0.012f, normal, size, size);
        }

        /// <summary>Câmera de segurança no teto (cúpula escura com o led vermelho).</summary>
        private void CameraDome(FacilityKit k, Vector3 ceiling)
        {
            k.Cylinder(ceramic, ceiling, ceiling + Vector3.down * 0.08f, 0.22f, 14, caps: true);
            k.Cylinder(black, ceiling + Vector3.down * 0.08f, ceiling + Vector3.down * 0.22f, 0.16f, 14, caps: true);
            k.Box(ledRed, ceiling + V(0.17f, -0.1f, -0.02f), ceiling + V(0.21f, -0.07f, 0.02f));
        }

        /// <summary>Grade de alto-falante na parede.</summary>
        private void Speaker(FacilityKit k, Vector3 wall, Vector3 normal)
        {
            var t = Vector3.Cross(Vector3.up, normal);
            k.Box(steel, wall - t * 0.3f + Vector3.down * 0.3f, wall + t * 0.3f + Vector3.up * 0.3f + normal * 0.08f);
            for (int i = -3; i <= 3; i++)
            {
                k.Box(black, wall + normal * 0.081f + Vector3.up * (i * 0.07f) - t * 0.22f, wall + normal * 0.083f + Vector3.up * (i * 0.07f + 0.03f) + t * 0.22f);
            }
        }

        /// <summary>
        /// Salinha dentro da sala (guarita, sala de entrevista, enfermagem): paredes de aço com uma janela grande no lado
        /// <paramref name="windowSide"/>, porta pintada num canto, teto e luz. min/max = canto do chão (quadro do módulo).
        /// </summary>
        private bool Enclosure(FacilityKit k, Vector3 min, Vector3 max, float height, int windowSide, string label, int seed, Material wall)
        {
            if (!Claim(min - V(0.4f, 0f, 0.4f), max + V(0.4f, 0f, 0.4f)))
            {
                return false;
            }
            var c = (min + max) / 2f;
            float hx = (max.x - min.x) / 2f, hz = (max.z - min.z) / 2f;
            const float t = 0.15f, sill = 1.2f, lintel = 2.9f;
            // a porta vai no lado vizinho da janela que tem mais espaço livre até a parede da sala
            int doorSide = (windowSide + 1) % 4;
            {
                int alt = (windowSide + 3) % 4;
                float Clear(int dd) => H(dd) - (Vector3.Dot(c, DirVec(dd)) + (dd % 2 == 0 ? hz : hx));
                if (Clear(alt) > Clear(doorSide))
                {
                    doorSide = alt;
                }
            }
            for (int d = 0; d < 4; d++)
            {
                // os lados ímpares param na face de dentro dos pares (sem dois sólidos ocupando o mesmo canto)
                float hu = d % 2 == 0 ? hx : hz - t, dist = d % 2 == 0 ? hz : hx;
                Vector3 W(float u, float y, float v) => c + S(d, u, y, v);
                if (d == windowSide)
                {
                    k.Solid(wall, W(-hu, 0f, dist - t), W(hu, sill, dist));
                    k.Solid(wall, W(-hu, lintel, dist - t), W(hu, height, dist));
                    k.Solid(steel, W(-hu, sill, dist - t), W(-hu + 0.3f, lintel, dist));
                    k.Solid(steel, W(hu - 0.3f, sill, dist - t), W(hu, lintel, dist));
                    k.Collider(W(-hu, sill, dist - t), W(hu, lintel, dist));
                    k.Box(steel, W(-hu + 0.3f, sill - 0.06f, dist - t - 0.05f), W(hu - 0.3f, sill + 0.03f, dist + 0.05f));
                }
                else if (d == doorSide)
                {
                    // parede com a porta de verdade, no canto do lado da janela (a frente da salinha, onde dá para chegar)
                    float sgn = Vector3.Dot(S(d, 1f, 0f, 0f), DirVec(windowSide)) > 0f ? 1f : -1f;
                    float d0 = sgn * (hu - 1.95f), d1 = sgn * (hu - 0.25f);
                    float lo = Mathf.Min(d0, d1), hi = Mathf.Max(d0, d1);
                    const float doorTop = 2.9f;
                    k.Solid(wall, W(-hu, 0f, dist - t), W(lo, height, dist));
                    k.Solid(wall, W(hi, 0f, dist - t), W(hu, height, dist));
                    k.Solid(wall, W(lo, doorTop, dist - t), W(hi, height, dist));
                    k.Box(steel, W(lo - 0.08f, 0f, dist - t - 0.04f), W(lo, doorTop, dist + 0.04f));
                    k.Box(steel, W(hi, 0f, dist - t - 0.04f), W(hi + 0.08f, doorTop, dist + 0.04f));
                    k.Box(hazard, W(lo - 0.08f, doorTop, dist - t - 0.04f), W(hi + 0.08f, doorTop + 0.18f, dist + 0.04f));
                    // a folha corre para dentro da parede (afastando-se do canto)
                    var leaf = k.Part("AutoDoor", Vector3.zero);
                    leaf.Box(door, W(lo, 0f, dist - t / 2f - 0.03f), W(hi, doorTop - 0.02f, dist - t / 2f + 0.03f));
                    leaf.Box(black, W(lo + 0.5f, 1.85f, dist - t / 2f - 0.035f), W(hi - 0.5f, 2.15f, dist - t / 2f + 0.035f));
                    leaf.Collider(W(lo, 0f, dist - t / 2f - 0.05f), W(hi, doorTop, dist - t / 2f + 0.05f));
                    leaf.Flush("AutoDoor");
                    // a frente da porta fica livre (nada do enchimento na entrada)
                    Keep(W(lo - 0.3f, 0f, dist), W(hi + 0.3f, 0f, dist + 2.0f));
                    var auto = leaf.Root.gameObject.AddComponent<AutoDoor>();
                    auto.Closed = Vector3.zero;
                    auto.Center = W((lo + hi) / 2f, 1.2f, dist - t / 2f);
                    auto.Open = S(d, -sgn * (hi - lo - 0.15f), 0f, 0f);
                }
                else
                {
                    k.Solid(wall, W(-hu, 0f, dist - t), W(hu, height, dist));
                }
            }
            k.Solid(steel, V(min.x - t, height, min.z - t), V(max.x + t, height + 0.2f, max.z + t));
            k.Box(tube, c + V(-0.5f, height - 0.08f, -0.1f), c + V(0.5f, height - 0.02f, 0.1f));
            k.Point(c + Vector3.up * (height - 0.4f), Cold, 70f, 6f, false);
            var outward = DirVec(windowSide);
            k.Label(label, c + S(windowSide, 0f, height - 0.35f, (windowSide % 2 == 0 ? hz : hx) + 0.01f) - c + c, outward, 1.1f, Ink, seed);
            return true;
        }
    }
}

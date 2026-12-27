using UnityEngine;
using Faces = BowserMod.Company.FacilityKit.Faces;
using Random = System.Random;

namespace BowserMod.Company
{
    /// <summary>
    /// O que faz as salas contarem uma história (o usuário achou as salas "sem vida"): o teto de instalação (vigas,
    /// dutos de ventilação com grelhas, canos com suportes, calhas, luminárias penduradas, ventilador, câmera) e cenas
    /// de cada sala — corpo coberto na maca, sacos de corpo na esteira da fornalha, tanque quebrado com o espécime
    /// derramado, bandejas de comida largadas, fita de isolamento, manchas, arranhões, ferramentas largadas.
    /// </summary>
    internal partial class DepthsManager
    {
        private Material stain, spill, bodyBag;

        private Material sheetCloth;

        private void StoryMaterials()
        {
            sheetCloth = kit.TexMat("TexBodySheet", "Tarp", new Color(0.78f, 0.8f, 0.78f), new Vector2(0.6f, 0.6f), "BlackRubber");
            stain = kit.Plain("Stain", new Color(0.16f, 0.04f, 0.03f));
            spill = kit.Glow("Spill", new Color(0.25f, 0.6f, 0.2f));
            bodyBag = kit.TexMat("TexBodyBag", "Tarp", new Color(0.12f, 0.12f, 0.13f), new Vector2(0.8f, 0.8f), "BlackRubber");
        }

        // ------------------------------------------------------------------ teto

        /// <summary>
        /// Teto de instalação: vigas de aço atravessando, um duto de ventilação retangular com grelhas e suportes, dois
        /// canos com braçadeiras, calha de cabos, luminárias penduradas, um ventilador e uma câmera num canto.
        /// </summary>
        private void CeilingKit(FacilityKit k, DepthsNode n, float half, float height, Random rng, bool duct = true)
        {
            int axis = rng.Next(2);
            Vector3 A(float a, float y, float b) => axis == 0 ? V(a, y, b) : V(b, y, a);
            // vigas em I a cada ~4 m
            for (float b = -half + 2f; b < half - 1f; b += 4f)
            {
                k.Box(steel, A(-half, height - 0.5f, b - 0.08f), A(half, height, b + 0.08f));
                k.Box(steel, A(-half, height - 0.55f, b - 0.22f), A(half, height - 0.5f, b + 0.22f));
            }
            // duto de ventilação com grelhas
            if (duct)
            {
                float b0 = (float)(rng.NextDouble() * 2 - 1) * (half - 4f);
                float y0 = height - 1.6f;
                k.Box(corrugated, A(-half, y0, b0 - 0.6f), A(half, y0 + 0.8f, b0 + 0.6f));
                for (float a = -half + 3f; a < half - 2f; a += 5f)
                {
                    k.Box(black, A(a - 0.4f, y0 - 0.01f, b0 - 0.4f), A(a + 0.4f, y0, b0 + 0.4f), Faces.NY);
                    for (int i = 0; i < 5; i++)
                    {
                        k.Box(steel, A(a - 0.4f + i * 0.2f, y0 - 0.03f, b0 - 0.4f), A(a - 0.37f + i * 0.2f, y0, b0 + 0.4f));
                    }
                    k.Box(steel, A(a - 0.03f, y0 + 0.8f, b0 - 0.65f), A(a + 0.03f, height - 0.5f, b0 - 0.6f));
                    k.Box(steel, A(a - 0.03f, y0 + 0.8f, b0 + 0.6f), A(a + 0.03f, height - 0.5f, b0 + 0.65f));
                }
            }
            // canos com braçadeiras e a calha de cabos, junto de uma parede
            float side = rng.NextDouble() < 0.5 ? -1f : 1f;
            float pb = side * (half - 1.2f);
            k.Cylinder(rusty, A(-half, height - 0.9f, pb), A(half, height - 0.9f, pb), 0.25f, 12);
            k.Cylinder(yellowPipe, A(-half, height - 0.85f, pb - side * 0.7f), A(half, height - 0.85f, pb - side * 0.7f), 0.15f, 10);
            for (float a = -half + 1.5f; a < half; a += 3f)
            {
                k.Box(steel, A(a - 0.04f, height - 1.2f, pb - side * 1.0f - 0.04f), A(a + 0.04f, height - 0.5f, pb + 0.3f));
                k.Cylinder(steel, A(a - 0.05f, height - 0.9f, pb), A(a + 0.05f, height - 0.9f, pb), 0.28f, 12);
            }
            float tb = -side * (half - 1.5f);
            k.Box(steel, A(-half, height - 1.1f, tb - 0.4f), A(half, height - 1.06f, tb + 0.4f));
            for (int c = 0; c < 3; c++)
            {
                k.Cylinder(rubber, A(-half, height - 1.02f, tb - 0.25f + c * 0.25f), A(half, height - 1.02f, tb - 0.25f + c * 0.25f), 0.04f, 6);
            }
            // ventilador de teto parado num canto e uma câmera
            var fan = V(-side * (half - 4f), height - 0.6f, side * (half - 4f));
            k.Cylinder(steel, fan + Vector3.up * 0.6f, fan, 0.05f, 6);
            k.Cylinder(steel, fan, fan + Vector3.down * 0.2f, 0.2f, 10, caps: true);
            for (int i = 0; i < 4; i++)
            {
                float a = i * Mathf.PI / 2f + 0.3f;
                k.RotBox(steel, fan + V(Mathf.Cos(a), -0.12f, Mathf.Sin(a)) * 0.6f, Quaternion.Euler(8f, -a * Mathf.Rad2Deg, 0f), V(0.9f, 0.02f, 0.2f));
            }
            CameraDome(k, V(side * (half - 1f), height, -side * (half - 1f)));
        }

        // ------------------------------------------------------------------ peças das cenas

        /// <summary>Saco de corpo (preto, comprido, com o zíper).</summary>
        private void BodyBag(FacilityKit k, Vector3 floor, float yaw)
        {
            var rot = Quaternion.Euler(0f, yaw, 0f);
            k.RotBox(bodyBag, floor + Vector3.up * 0.16f, rot, V(0.62f, 0.3f, 1.95f));
            k.RotBox(bodyBag, floor + rot * V(0f, 0.2f, 0.78f), rot, V(0.48f, 0.34f, 0.4f));
            k.RotBox(steel, floor + rot * V(0f, 0.315f, 0f), rot, V(0.03f, 0.01f, 1.7f));
        }

        /// <summary>Corpo deitado coberto por um lençol, com um pé de fora (em cima de uma maca/mesa).</summary>
        private void CoveredBody(FacilityKit k, Vector3 bedTop, Vector3 headDir)
        {
            // lençol branco moldado por cima do corpo (cobre da cabeça às canelas, os pés ficam para fora): topo plano,
            // lados inclinados até o colchão e uma aba curta caindo pela borda da maca (não uma caixa até o chão)
            float t = Mathf.Clamp(LyingBody(k, bedTop, headDir), 0.22f, 0.4f) + 0.04f;
            var rot = Quaternion.LookRotation(headDir);
            void P(Vector3 lc, Quaternion lr, Vector3 size) => k.RotBox(sheetCloth, bedTop + rot * lc, rot * lr, size);
            const float z0 = -0.58f, z1 = 0.84f, half = 0.3f;
            float zc = (z0 + z1) / 2f, len = z1 - z0;
            P(V(0f, t, zc), Quaternion.identity, V(half * 2f, 0.025f, len));
            float dx = 0.15f, dy = t - 0.02f, w = Mathf.Sqrt(dx * dx + dy * dy), ang = Mathf.Atan2(dy, dx) * Mathf.Rad2Deg;
            foreach (float s in new[] { -1f, 1f })
            {
                P(V(s * (half + dx / 2f), (t + 0.02f) / 2f, zc), Quaternion.Euler(0f, 0f, -s * ang), V(w, 0.025f, len));
                P(V(s * (half + dx + 0.01f), -0.06f, zc), Quaternion.identity, V(0.02f, 0.16f, len));
            }
            float hz = 0.16f, hw = Mathf.Sqrt(hz * hz + dy * dy);
            P(V(0f, (t + 0.02f) / 2f, z1 + hz / 2f), Quaternion.Euler(Mathf.Atan2(dy, hz) * Mathf.Rad2Deg, 0f, 0f), V(half * 2f + 0.1f, 0.025f, hw));
        }

        /// <summary>Mancha no chão (escura) ou líquido derramado (verde que brilha fraco).</summary>
        private void Puddle(FacilityKit k, Vector3 floor, float radius, Material m, Random rng)
        {
            for (int i = 0; i < 6; i++)
            {
                var p = floor + V((float)(rng.NextDouble() - 0.5) * radius, 0.006f + i * 0.0006f, (float)(rng.NextDouble() - 0.5) * radius);
                k.Cylinder(m, p, p + Vector3.up * 0.003f, radius * (0.25f + (float)rng.NextDouble() * 0.35f), 14, caps: true);
            }
        }

        /// <summary>Tanque de espécime quebrado: base e tampa, vidro estilhaçado no chão, líquido derramado.</summary>
        private bool BrokenTank(FacilityKit k, Vector3 floor, float r, float ceiling, Random rng)
        {
            if (!Claim(floor - V(r + 0.6f, 0f, r + 0.6f), floor + V(r + 0.6f, 0f, r + 0.6f)))
            {
                return false;
            }
            const float baseH = 0.7f, h = 3f, capH = 0.6f;
            k.Cylinder(steel, floor, floor + Vector3.up * baseH, r + 0.18f, 20, caps: true);
            k.Cylinder(steel, floor + Vector3.up * (baseH + h), floor + Vector3.up * (baseH + h + capH), r + 0.18f, 20, caps: true);
            k.Cylinder(yellowPipe, floor + Vector3.up * (baseH + h + capH), floor + Vector3.up * ceiling, 0.14f, 10);
            for (int i = 0; i < 4; i++)
            {
                float a = i * Mathf.PI / 2f + Mathf.PI / 4f;
                var p = floor + V(Mathf.Cos(a), 0f, Mathf.Sin(a)) * (r + 0.05f);
                k.Box(steel, p + V(-0.05f, baseH, -0.05f), p + V(0.05f, baseH + h, 0.05f));
            }
            // pedaços de vidro presos na base e no chão
            for (int i = 0; i < 9; i++)
            {
                float a = (float)rng.NextDouble() * Mathf.PI * 2f;
                var p = floor + V(Mathf.Cos(a), 0f, Mathf.Sin(a)) * (r * (0.9f + (float)rng.NextDouble() * 0.9f)) + Vector3.up * 0.02f;
                k.RotBox(obsGlass, i < 3 ? floor + V(Mathf.Cos(a), 0f, Mathf.Sin(a)) * r + Vector3.up * (baseH + 0.25f) : p,
                    Quaternion.Euler(rng.Next(-40, 40), rng.Next(360), rng.Next(-40, 40)), V(0.25f + (float)rng.NextDouble() * 0.3f, 0.02f, 0.15f + (float)rng.NextDouble() * 0.3f));
            }
            Puddle(k, floor + V(0.4f, 0f, 0.3f), r * 3.2f, spill, rng);
            k.Point(floor + Vector3.up * 0.4f, new Color(0.35f, 0.9f, 0.4f), 20f, 3f, false);
            k.Collider(floor - V(r + 0.18f, 0f, r + 0.18f), floor + V(r + 0.18f, baseH, r + 0.18f));
            return true;
        }

        /// <summary>Bandeja de refeição largada (prato, caneca) em cima de uma mesa.</summary>
        private void MealTray(FacilityKit k, Vector3 top, float yaw, Random rng)
        {
            var rot = Quaternion.Euler(0f, yaw, 0f);
            k.RotBox(steel, top + Vector3.up * 0.01f, rot, V(0.45f, 0.02f, 0.32f));
            k.Cylinder(ceramic, top + rot * V(-0.08f, 0.02f, 0f), top + rot * V(-0.08f, 0.04f, 0f), 0.11f, 12, caps: true);
            k.Box(stain, top + rot * V(-0.12f, 0.04f, -0.03f), top + rot * V(-0.04f, 0.05f, 0.04f));
            var mug = top + rot * V(0.14f, 0.02f, 0.06f);
            if (rng.NextDouble() < 0.3)
            {
                // caneca caída
                k.Cylinder(ceramic, mug, mug + rot * V(0.12f, 0.04f, 0f), 0.045f, 10, caps: true);
            }
            else
            {
                k.Cylinder(ceramic, mug, mug + Vector3.up * 0.11f, 0.045f, 10, caps: true);
            }
        }

        /// <summary>Bandeja de instrumentos cirúrgicos (bisturis, pinças, gaze manchada).</summary>
        private void InstrumentTray(FacilityKit k, Vector3 top, float yaw)
        {
            var rot = Quaternion.Euler(0f, yaw, 0f);
            k.RotBox(steel, top + Vector3.up * 0.01f, rot, V(0.55f, 0.02f, 0.38f));
            for (int i = 0; i < 5; i++)
            {
                k.RotBox(ceramic, top + rot * V(-0.2f + i * 0.09f, 0.03f, 0f), rot * Quaternion.Euler(0f, (i % 2) * 8f, 0f), V(0.015f, 0.01f, 0.26f));
            }
            k.RotBox(paper, top + rot * V(0.18f, 0.03f, 0.08f), rot, V(0.12f, 0.02f, 0.12f));
            k.RotBox(stain, top + rot * V(0.18f, 0.041f, 0.08f), rot, V(0.07f, 0.002f, 0.07f));
        }

        /// <summary>Fita de isolamento amarela e preta entre dois pontos (na altura da cintura), com dois postes.</summary>
        private void CautionTape(FacilityKit k, Vector3 a, Vector3 b)
        {
            foreach (var p in new[] { a, b })
            {
                k.Cylinder(steel, p, p + Vector3.up * 1.1f, 0.04f, 8, caps: true);
                k.Cylinder(rubber, p, p + Vector3.up * 0.06f, 0.18f, 10, caps: true);
            }
            var d = b - a;
            var rot = Quaternion.LookRotation(d.normalized);
            k.RotBox(hazard, (a + b) / 2f + Vector3.up * 1.0f, rot * Quaternion.Euler(0f, 0f, 0f), V(0.01f, 0.08f, d.magnitude));
            RotCollider(k, (a + b) / 2f + Vector3.up * 0.6f, rot, V(0.15f, 1.2f, d.magnitude + 0.2f));
        }

        /// <summary>Arranhões fundos numa parede (riscos escuros em grupo).</summary>
        private void Scratches(FacilityKit k, int d, float half, float u, float y, Random rng)
        {
            half = Wd(d, half);
            for (int i = 0; i < 4; i++)
            {
                var a = S(d, u + i * 0.12f, y + (float)rng.NextDouble() * 0.2f, half - 0.01f);
                var b = S(d, u + i * 0.12f + 0.25f, y + 1.0f + (float)rng.NextDouble() * 0.3f, half - 0.01f);
                k.Beam(stain, a, b, 0.035f);
            }
        }

        /// <summary>Caixa de ferramentas aberta e ferramentas espalhadas no chão.</summary>
        private void Tools(FacilityKit k, Vector3 floor, Random rng)
        {
            k.Box(redBody, floor + V(-0.3f, 0f, -0.15f), floor + V(0.3f, 0.25f, 0.15f));
            k.RotBox(redBody, floor + V(0f, 0.32f, -0.2f), Quaternion.Euler(-70f, 0f, 0f), V(0.6f, 0.02f, 0.3f));
            for (int i = 0; i < 4; i++)
            {
                var p = floor + V((float)(rng.NextDouble() - 0.5) * 1.4f, 0.025f, (float)(rng.NextDouble() - 0.5) * 1.4f);
                k.RotBox(steel, p, Quaternion.Euler(0f, rng.Next(360), 0f), V(0.04f, 0.04f, 0.3f + (float)rng.NextDouble() * 0.2f));
            }
        }

        // ------------------------------------------------------------------ cenas por sala

        /// <summary>A cena de cada sala (o que aconteceu ali) e o teto; chamada depois das peças principais.</summary>
        private void Story(FacilityKit k, DepthsNode n, float half, float height, Random rng)
        {
            int back = BackSide(n);
            int face = (back + 2) % 4;
            var inward = -DirVec(back);
            switch (n.Kind)
            {
                case DepthsKind.TestLab:
                {
                    // o último teste: alguém numa maca, coberto; fita isolando a câmara A-02
                    var g = S(face, 4f, 0f, half - 4.5f);
                    if (Gurney(k, g, back))
                    {
                        CoveredBody(k, g + Vector3.up * 0.98f, DirVec(back));
                    }
                    CautionTape(k, S(back, 1.8f, 0f, half - 4.8f), S(back, 7.2f, 0f, half - 4.8f));
                    Puddle(k, S(back, 4.5f, 0f, half - 5.5f), 1.2f, stain, rng);
                    break;
                }
                case DepthsKind.BioLab:
                {
                    // um tanque se rompeu: o espécime vazou, alguém largou o traje no chão
                    BrokenTank(k, S(back, 5.5f, 0f, half - 7.5f), 0.95f, height, rng);
                    var suit = S(face, -3f, 0f, half - 4f);
                    k.RotBox(yellowSuit, suit + Vector3.up * 0.12f, Quaternion.Euler(0f, rng.Next(360), 0f), V(0.6f, 0.2f, 1.5f));
                    k.Cylinder(obsGlass, suit + V(0.5f, 0.17f, 0.6f), suit + V(0.5f, 0.32f, 0.6f), 0.17f, 12, caps: true);
                    CautionTape(k, S(back, 2.5f, 0f, half - 9.5f), S(back, 8.5f, 0f, half - 9.5f));
                    break;
                }
                case DepthsKind.MedBay:
                {
                    // um paciente que não resistiu, coberto na mesa de cirurgia; bandeja com sangue
                    CoveredBody(k, S(back, -3.5f, 1.0f, 1.5f), DirVec(back));
                    Puddle(k, S(back, -3.5f, 0f, 0.2f), 1.0f, stain, rng);
                    InstrumentTray(k, S(back, 3.5f, 1.12f, 1.2f), back * 90f);
                    break;
                }
                case DepthsKind.Archive:
                {
                    // caixas abertas e papéis espalhados no corredor das estantes
                    for (int i = 0; i < 14; i++)
                    {
                        var p = S(back, (float)(rng.NextDouble() * 2 - 1) * 3f, 0.012f + i * 0.0005f, half - 4.5f - (float)rng.NextDouble() * 7f);
                        k.RotBox(paper, p, Quaternion.Euler(0f, rng.Next(360), 0f), V(0.3f, 0.005f, 0.42f));
                    }
                    break;
                }
                case DepthsKind.Detention:
                {
                    // arranhões nas portas das celas, bandejas de comida no chão, manchas
                    for (int i = 0; i < 3; i++)
                    {
                        Scratches(k, back, half, -half + 1.6f + i * 6.8f, 0.6f, rng);
                    }
                    for (int i = 0; i < 2; i++)
                    {
                        MealTray(k, S(back, -half + 2.6f + i * 3.4f, 0f, half - 1.3f), rng.Next(360), rng);
                    }
                    Puddle(k, S(back, 2f, 0f, half - 2.5f), 1.4f, stain, rng);
                    break;
                }
                case DepthsKind.Observation:
                {
                    // a entrevista terminou mal: papéis, caneca, mancha na sala OBS-02
                    Puddle(k, S(back, 5.5f, 0f, half - 3f), 1.0f, stain, rng);
                    for (int i = 0; i < 8; i++)
                    {
                        var p = S(back, -5f + (float)rng.NextDouble() * 4f, 0.012f + i * 0.0005f, half - 2f - (float)rng.NextDouble() * 3f);
                        k.RotBox(paper, p, Quaternion.Euler(0f, rng.Next(360), 0f), V(0.3f, 0.005f, 0.42f));
                    }
                    break;
                }
                case DepthsKind.Incinerator:
                {
                    // sacos de corpo esperando: no chão perto da esteira e dentro das caçambas
                    for (int i = 0; i < 4; i++)
                    {
                        var p = S(back, -6f + i * 1.0f, 0f, half - 9.5f - (i % 2) * 0.3f);
                        if (Fits(p - V(1.1f, 0f, 1.1f), p + V(1.1f, 0f, 1.1f)))
                        {
                            BodyBag(k, p, back * 90f + 90f + rng.Next(-10, 10));
                        }
                    }
                    Puddle(k, S(back, -2f, 0f, half - 6f), 2.4f, kit.Plain("Ash", new Color(0.12f, 0.12f, 0.12f)), rng);
                    break;
                }
                case DepthsKind.Reactor:
                {
                    // manutenção interrompida: painel aberto e ferramentas largadas junto do R-01
                    Tools(k, S(back, -2.5f, 0f, half - 6f), rng);
                    CautionTape(k, S(back, -9.5f, 0f, half - 10f), S(back, -2.5f, 0f, half - 10f));
                    break;
                }
                case DepthsKind.Quarters:
                {
                    // saíram correndo: refeições nas mesas, cobertor no chão, armário aberto com o traje
                    k.RotBox(tarp, S(face, 0f, 0.05f, 4f), Quaternion.Euler(0f, rng.Next(360), 3f), V(1.4f, 0.06f, 1.0f));
                    HazmatLocker(k, n, (back + 1) % 4, half, half - 2.5f);
                    break;
                }
                case DepthsKind.Cryo:
                {
                    // uma cápsula vazia: o gelo quebrado no chão
                    Puddle(k, V(0f, 0f, 0f), 2.0f, frostCut, rng);
                    break;
                }
            }
            if (n.Kind != DepthsKind.Containment)
            {
                bool custom = n.Kind == DepthsKind.Reactor || n.Kind == DepthsKind.Detention;
                CeilingKit(k, n, half, height, rng, duct: !custom);
            }
        }
    }
}

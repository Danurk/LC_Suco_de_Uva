using System.Collections.Generic;
using System.Linq;
using BowserMod.Assets;
using UnityEngine;
using Random = System.Random;

namespace BowserMod.Company
{
    /// <summary>
    /// Props da entrada aberta pela broca: anel de reforço aparafusado na face da parede, cambotas de aço (arcos de
    /// sustentação) no túnel atrás dela, canos rompidos saindo do corte (um pingando), feixes de cabos cortados
    /// pendurados, vergalhões tortos e fragmentos de metal no chão. Tudo só visual (sem colisão) e fora do vão livre
    /// do jogador (1,6 m de largura x 3,2 m de altura a partir do chão do buraco).
    /// </summary>
    internal partial class WallHole
    {
        /// <summary>Meia largura e altura (acima do chão do buraco) que ficam livres para passar.</summary>
        private const float ClearHalf = 0.95f, ClearTop = 3.3f;

        private void BuildBreachProps(Vector3 center, Vector3 dir, Vector3 across, float[] front, float[] back)
        {
            var rng = new Random(23);
            float R() => (float)rng.NextDouble();
            float floorRel = -FloorDrop;
            float tFront = front.Average(), tBack = back.Average();
            // posição no quadro do buraco: x ao longo de across, y relativo ao eixo, t ao longo de dir
            Vector3 P(float x, float y, float t) => center + across * x + Vector3.up * y + dir * t;
            Vector3 Polar(float deg, float r, float t) => P(Mathf.Cos(deg * Mathf.Deg2Rad) * r, Mathf.Sin(deg * Mathf.Deg2Rad) * r, t);
            bool Clear(float x, float y) => Mathf.Abs(x) > ClearHalf || y > floorRel + ClearTop || y < floorRel;
            bool ClearPt(Vector3 w)
            {
                var d = w - center;
                return Clear(Vector3.Dot(d, across), d.y);
            }

            var steel = Mat("BreachSteel", new Color(0.28f, 0.27f, 0.25f));
            var rust = Mat("BreachRust", new Color(0.42f, 0.24f, 0.13f));
            var pipe = Mat("BreachPipe", new Color(0.5f, 0.36f, 0.18f));
            var copper = Mat("BreachCopper", new Color(0.62f, 0.33f, 0.18f));
            var hazard = Mat("BreachHazard", new Color(0.85f, 0.65f, 0.08f));
            var cableBlack = Mat("BreachCableBlack", new Color(0.04f, 0.04f, 0.045f));
            var cableRed = Mat("BreachCableRed", new Color(0.45f, 0.05f, 0.04f));
            var cableYellow = Mat("BreachCableYellow", new Color(0.75f, 0.6f, 0.08f));
            var wet = Mat("BreachWet", new Color(0.06f, 0.06f, 0.07f));
            var builders = new Dictionary<Material, MeshBuilder>();
            MeshBuilder B(Material m)
            {
                if (!builders.TryGetValue(m, out var b))
                {
                    builders[m] = b = new MeshBuilder();
                }
                return b;
            }
            void Bar(Material m, Vector3 a, Vector3 b, float w, float h)
            {
                var d = b - a;
                if (d.sqrMagnitude < 1e-6f)
                {
                    return;
                }
                var up = Mathf.Abs(Vector3.Dot(d.normalized, Vector3.up)) > 0.95f ? dir : Vector3.up;
                B(m).Box((a + b) / 2f, Quaternion.LookRotation(d, up), new Vector3(w, h, d.magnitude), 0.5f);
            }
            void Tube(Material m, Vector3 a, Vector3 b, float r, int sides = 10, bool caps = false)
            {
                var d = b - a;
                if (d.sqrMagnitude < 1e-6f)
                {
                    return;
                }
                var f = d.normalized;
                var u = Vector3.Cross(f, Mathf.Abs(f.y) > 0.9f ? dir : Vector3.up).normalized;
                var v = Vector3.Cross(f, u);
                var mb = B(m);
                for (int i = 0; i < sides; i++)
                {
                    float a0 = i * Mathf.PI * 2f / sides, a1 = (i + 1) * Mathf.PI * 2f / sides;
                    var n0 = u * Mathf.Cos(a0) + v * Mathf.Sin(a0);
                    var n1 = u * Mathf.Cos(a1) + v * Mathf.Sin(a1);
                    int i0 = mb.Add(a + n0 * r, n0, new Vector2(a0 * r, 0f));
                    int i1 = mb.Add(a + n1 * r, n1, new Vector2(a1 * r, 0f));
                    int i2 = mb.Add(b + n1 * r, n1, new Vector2(a1 * r, d.magnitude));
                    int i3 = mb.Add(b + n0 * r, n0, new Vector2(a0 * r, d.magnitude));
                    mb.Tri(i0, i1, i2, n0 + n1);
                    mb.Tri(i0, i2, i3, n0 + n1);
                    if (caps)
                    {
                        int c0 = mb.Add(a, -f, Vector2.zero), c1 = mb.Add(b, f, Vector2.zero);
                        mb.Tri(c0, mb.Add(a + n1 * r, -f, Vector2.zero), mb.Add(a + n0 * r, -f, Vector2.zero), -f);
                        mb.Tri(c1, mb.Add(b + n0 * r, f, Vector2.zero), mb.Add(b + n1 * r, f, Vector2.zero), f);
                    }
                }
            }
            // cabo que cai em catenária curta entre dois pontos (vários segmentos)
            void Sag(Material m, Vector3 a, Vector3 b, float sag, float r)
            {
                const int segs = 6;
                var prev = a;
                for (int i = 1; i <= segs; i++)
                {
                    float s = (float)i / segs;
                    var p = Vector3.Lerp(a, b, s) + Vector3.down * (sag * 4f * s * (1f - s));
                    Tube(m, prev, p, r, 6);
                    prev = p;
                }
            }

            // ---------------------------------------------------------------- anel de reforço na face da parede
            const int collar = 24;
            for (int i = 0; i < collar; i++)
            {
                float a0 = (i + 0.5f) / collar * 360f, a1 = (i + 1.5f) / collar * 360f;
                if (Mathf.Min(Mathf.Sin(a0 * Mathf.Deg2Rad), Mathf.Sin(a1 * Mathf.Deg2Rad)) * 2.75f < floorRel)
                {
                    continue;
                }
                int fi = Mathf.Clamp(Mathf.RoundToInt(a0 / 360f * front.Length) % front.Length, 0, front.Length - 1);
                float tf = front[fi] - 0.06f;
                // chapa larga (2,2 -> 2,75 m) e um perfil grosso na borda de dentro
                var o0 = Polar(a0, 2.48f, tf);
                var o1 = Polar(a1, 2.48f, tf);
                var mid = (o0 + o1) / 2f;
                B(steel).Box(mid, Quaternion.LookRotation(dir, (mid - P(0f, 0f, tf)).normalized), new Vector3((o1 - o0).magnitude + 0.02f, 0.58f, 0.06f), 0.5f);
                var e0 = Polar(a0, 2.2f, tf - 0.08f);
                var e1 = Polar(a1, 2.2f, tf - 0.08f);
                Bar(rust, e0, e1, 0.14f, 0.16f);
                // parafusos de ancoragem
                var bolt = Polar((a0 + a1) / 2f, 2.62f, tf - 0.04f);
                Tube(rust, bolt, bolt - dir * 0.08f, 0.035f, 6, caps: true);
                // faixa de aviso em metade dos segmentos
                if (i % 2 == 0)
                {
                    var h0 = Polar(a0, 2.68f, tf - 0.035f);
                    var h1 = Polar(a1, 2.68f, tf - 0.035f);
                    Bar(hazard, h0, h1, 0.12f, 0.01f);
                }
            }

            // ---------------------------------------------------------------- cambotas no túnel atrás da parede
            bool toGate = TunnelEnd > 0f;
            float ribEnd = toGate ? TunnelEnd - FlareLength - 0.4f : tBack + CavityLength - 1.4f;
            float floorAngle = Mathf.Asin(Mathf.Clamp((floorRel - 0.05f) / 2.12f, -1f, 1f)) * Mathf.Rad2Deg;
            var ribTs = new List<float>();
            for (float t = back.Max() + 0.7f; t <= ribEnd; t += 1.35f)
            {
                ribTs.Add(t);
            }
            foreach (float t in ribTs)
            {
                // arco de perfil I de um pé ao outro (16 segmentos), sapatas no chão
                const int segs = 16;
                float aStart = floorAngle, aEnd = 180f - floorAngle;
                for (int i = 0; i < segs; i++)
                {
                    float a0 = Mathf.Lerp(aStart, aEnd, (float)i / segs), a1 = Mathf.Lerp(aStart, aEnd, (float)(i + 1) / segs);
                    var p0 = Polar(a0, 2.12f, t);
                    var p1 = Polar(a1, 2.12f, t);
                    var mid = (p0 + p1) / 2f;
                    var inward = (P(0f, 0f, t) - mid).normalized;
                    var rot = Quaternion.LookRotation(p1 - p0, inward);
                    B(steel).Box(mid, rot, new Vector3(0.2f, 0.03f, (p1 - p0).magnitude + 0.02f), 0.5f);
                    B(steel).Box(mid + inward * 0.075f, rot, new Vector3(0.03f, 0.15f, (p1 - p0).magnitude + 0.02f), 0.5f);
                    B(steel).Box(mid + inward * 0.15f, rot, new Vector3(0.2f, 0.03f, (p1 - p0).magnitude + 0.02f), 0.5f);
                }
                foreach (float a in new[] { aStart, aEnd })
                {
                    var foot = Polar(a, 2.05f, t);
                    foot.y = center.y + floorRel;
                    B(rust).Box(foot + Vector3.up * 0.02f, Quaternion.LookRotation(dir), new Vector3(0.42f, 0.04f, 0.42f), 0.5f);
                }
            }
            // travessas longitudinais (perfis C) ligando as cambotas por cima e pelos lados
            if (ribTs.Count >= 2)
            {
                foreach (float a in new[] { 25f, 65f, 90f, 115f, 155f })
                {
                    Bar(rust, Polar(a, 1.98f, ribTs[0] - 0.3f), Polar(a, 1.98f, ribTs[ribTs.Count - 1] + 0.3f), 0.12f, 0.07f);
                }
                // tela de contenção (malha) entre as duas primeiras, em cima: fios cruzados
                for (int g = 0; g <= 8; g++)
                {
                    float a = 70f + g * 5f;
                    Tube(steel, Polar(a, 2.05f, ribTs[0]), Polar(a, 2.05f, ribTs[1]), 0.006f, 4);
                }
                for (float t = ribTs[0]; t <= ribTs[1] + 0.01f; t += 0.15f)
                {
                    Tube(steel, Polar(70f, 2.05f, t), Polar(110f, 2.05f, t), 0.006f, 4);
                }
            }

            // ---------------------------------------------------------------- canos rompidos saindo do corte
            float tMid = (tFront + tBack) / 2f;
            var pipes = new[]
            {
                (deg: 28f, r: 0.17f, t: tMid - 0.25f, mat: pipe, drip: true),
                (deg: 152f, r: 0.12f, t: tMid + 0.3f, mat: pipe, drip: false),
                (deg: -22f, r: 0.07f, t: tMid + 0.05f, mat: copper, drip: false),
                (deg: 196f, r: 0.09f, t: tMid - 0.35f, mat: copper, drip: false),
            };
            foreach (var pp in pipes)
            {
                // o cano corria paralelo à face (ao longo do anel): sai da rocha e termina num corte torto
                var root = Polar(pp.deg, Radius + 0.1f, pp.t);
                var tip = Polar(pp.deg, Radius - 0.28f, pp.t + 0.12f);
                if (!ClearPt(tip))
                {
                    continue;
                }
                Tube(pp.mat, root, tip, pp.r, 12);
                // borda rasgada: dentes em volta da ponta
                var f = (tip - root).normalized;
                var u = Vector3.Cross(f, Vector3.up).normalized;
                var v = Vector3.Cross(f, u);
                for (int i = 0; i < 6; i++)
                {
                    float a = i * Mathf.PI / 3f + R() * 0.4f;
                    var n = u * Mathf.Cos(a) + v * Mathf.Sin(a);
                    var tooth = tip + n * pp.r * 0.9f;
                    Bar(pp.mat, tooth, tooth + f * (0.04f + R() * 0.09f) + n * 0.03f, 0.05f, 0.012f);
                }
                // flange e braçadeira presas no rebordo
                Tube(rust, root + f * 0.06f, root + f * 0.11f, pp.r + 0.05f, 12, caps: true);
                if (pp.drip)
                {
                    // vazamento: poça escura no chão embaixo da ponta e um rastro na parede do buraco
                    var under = tip;
                    under.y = center.y + floorRel + 0.012f;
                    for (int i = 0; i < 4; i++)
                    {
                        var c = under + across * ((R() - 0.5f) * 0.7f) + dir * ((R() - 0.5f) * 0.6f);
                        B(wet).Box(c, Quaternion.Euler(0f, R() * 360f, 0f), new Vector3(0.4f + R() * 0.5f, 0.004f, 0.3f + R() * 0.4f), 0.5f);
                    }
                    Bar(wet, tip + Vector3.down * 0.05f, Polar(pp.deg - 18f, Radius - 0.02f, pp.t + 0.12f) + Vector3.down * 0.4f, 0.12f, 0.005f);
                }
            }

            // ---------------------------------------------------------------- feixes de cabos cortados
            foreach (float side in new[] { -1f, 1f })
            {
                // saem do rebordo alto, descem colados ao lado e acabam no chão (pontas de cobre)
                for (int c = 0; c < 3; c++)
                {
                    var mat = c == 0 ? cableBlack : c == 1 ? cableRed : cableYellow;
                    float t = tFront + 0.25f + c * 0.18f + (side > 0f ? 0.4f : 0f);
                    float x0 = side * (1.35f + c * 0.07f);
                    float y0 = Mathf.Sqrt(Mathf.Max(0f, Radius * Radius - x0 * x0)) - 0.05f;
                    var a = P(x0, y0, t);
                    var mid = P(side * (1.55f + c * 0.05f), 0.2f - c * 0.15f, t + 0.1f);
                    var end = P(side * (1.3f + c * 0.12f), floorRel + 0.04f, t + 0.45f + c * 0.15f);
                    if (!ClearPt(mid))
                    {
                        continue;
                    }
                    Sag(mat, a, mid, 0.08f, 0.028f);
                    Sag(mat, mid, end, 0.05f, 0.028f);
                    var tipDir = (end - mid).normalized;
                    Tube(copper, end, end + tipDir * 0.07f, 0.014f, 5);
                }
                // um cabo grosso rompido que ficou pendendo do alto do túnel atrás da parede
                var top = Polar(90f + side * 38f, 2.05f, tBack + 0.45f);
                var hang = top + Vector3.down * 0.9f + dir * 0.1f;
                if (ClearPt(hang))
                {
                    Sag(cableBlack, top, hang, 0.03f, 0.045f);
                    Tube(copper, hang, hang + Vector3.down * 0.08f, 0.025f, 6);
                }
            }

            // ---------------------------------------------------------------- vergalhões tortos no concreto cortado
            for (int i = 0; i < 18; i++)
            {
                float deg = R() * 260f - 40f;
                float y = Mathf.Sin(deg * Mathf.Deg2Rad) * Radius;
                if (y < floorRel + 0.1f)
                {
                    continue;
                }
                bool atFront = i % 2 == 0;
                float t = atFront ? tFront + 0.05f : tBack - 0.05f;
                var root = Polar(deg, Radius + 0.05f, t);
                var knee = Polar(deg + (R() - 0.5f) * 10f, Radius - 0.12f - R() * 0.12f, t + (atFront ? -0.05f : 0.05f));
                var end = knee + (atFront ? -dir : dir) * (0.15f + R() * 0.35f) + Vector3.down * (R() * 0.15f);
                if (!ClearPt(knee) || !ClearPt(end))
                {
                    continue;
                }
                Tube(rust, root, knee, 0.014f, 5);
                Tube(rust, knee, end, 0.014f, 5);
            }

            // ---------------------------------------------------------------- fragmentos de metal no chão (planos, sem colisão)
            float floorY = center.y + floorRel;
            for (int i = 0; i < 16; i++)
            {
                float t = Mathf.Lerp(tFront - 1.8f, toGate ? ribEnd : tBack + 2.5f, R());
                bool inHole = t > tFront - 0.2f;
                float x = (R() - 0.5f) * (inHole ? 2.6f : 3.6f);
                var p = P(x, 0f, t);
                p.y = floorY;
                if (!inHole)
                {
                    // fora do buraco: em cima do que estiver embaixo (rampa de entulho ou piso da broca)
                    if (!Physics.Raycast(p + Vector3.up * 1.5f, Vector3.down, out var hit, 6f, StartOfRound.Instance.collidersAndRoomMaskAndDefault, QueryTriggerInteraction.Ignore))
                    {
                        continue;
                    }
                    p.y = hit.point.y;
                }
                var rot = Quaternion.Euler((R() - 0.5f) * 14f, R() * 360f, (R() - 0.5f) * 14f);
                var mat = i % 3 == 0 ? rust : steel;
                // chapa dobrada: duas abas em ângulo
                var s = new Vector3(0.18f + R() * 0.35f, 0.012f, 0.12f + R() * 0.3f);
                B(mat).Box(p + Vector3.up * 0.02f, rot, s, 0.5f);
                if (i % 2 == 0)
                {
                    var fold = rot * Quaternion.Euler(0f, 0f, 35f + R() * 40f);
                    B(mat).Box(p + Vector3.up * 0.05f + rot * Vector3.right * (s.x / 2f), fold, new Vector3(s.x * 0.5f, 0.012f, s.z), 0.5f);
                }
            }
            // um pedaço grande do anel original, entortado, encostado na lateral da entrada (fora do vão)
            var bent = P(-1.75f, floorRel + 0.45f, tFront - 0.8f);
            B(steel).Box(bent, Quaternion.LookRotation(dir, across) * Quaternion.Euler(0f, 0f, 20f), new Vector3(0.06f, 1.1f, 0.5f), 0.5f);
            B(hazard).Box(bent + across * 0.035f, Quaternion.LookRotation(dir, across) * Quaternion.Euler(0f, 0f, 20f), new Vector3(0.01f, 0.25f, 0.5f), 0.5f);

            int parts = 0;
            foreach (var kv in builders)
            {
                if (kv.Value.T.Count == 0)
                {
                    continue;
                }
                var go = new GameObject("BreachProps." + kv.Key.name);
                go.transform.SetParent(Root.transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = kv.Value.Build("BowserMod.BreachProps");
                var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterial = kv.Key;
                r.allowOcclusionWhenDynamic = false;
                parts++;
            }
            Plugin.Log.LogInfo($"Company drill: breach props built ({ribTs.Count} ribs, {parts} meshes)");
        }

        private Material Mat(string name, Color color)
        {
            return OwnedAssets.Track(Root, MaterialFactory.CreateLit("BowserMod." + name, null, color, "OPAQUE", 0.5f, false));
        }
    }
}

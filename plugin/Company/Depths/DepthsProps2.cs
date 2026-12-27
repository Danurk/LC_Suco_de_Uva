using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using BowserMod.Assets;
using BowserMod.World;
using GameNetcodeStuff;
using Unity.Netcode;
using UnityEngine;
using Faces = BowserMod.Company.FacilityKit.Faces;
using Random = System.Random;

namespace BowserMod.Company
{
    /// <summary>
    /// Os props da lista de referência que ainda faltavam (props.txt), alguns interativos, e a distribuição deles nas
    /// salas do mapa feito à mão. A posição de cada peça é procurada: o lugar precisa estar livre de verdade (sem
    /// colisor da sala ali, com chão embaixo) além de fora das passagens reservadas, então nada atravessa o que a sala
    /// já tem. A ordem das tentativas é fixa, então a planta sai igual em todos os clientes.
    /// </summary>
    internal partial class DepthsManager
    {
        private Material cork, pillAmber, pillBlue, pillWhite;
        /// <summary>Lado do cenário da simulação (gravado pelo construtor da sala, -1 = nenhum).</summary>
        private int simSetSide = -1;

        // ------------------------------------------------------------------ quadro local de um prop

        private struct Fr
        {
            public Vector3 O, R, F;
            public Quaternion Q;

            public Fr(Vector3 origin, Vector3 forward)
            {
                O = origin;
                F = forward.normalized;
                R = Vector3.Cross(Vector3.up, F);
                Q = Quaternion.LookRotation(F);
            }

            public Vector3 P(float x, float y, float z) => O + R * x + Vector3.up * y + F * z;
        }

        private Fr WallFr(int d, float u) => new Fr(S(d, u, 0f, H(d)), Inward(d));

        private static Fr FloorFr(Vector3 c, int f) => new Fr(c, DirVec(f));

        private static void RB(FacilityKit k, Material m, Fr f, float x, float y, float z, float sx, float sy, float sz) =>
            k.RotBox(m, f.P(x, y, z), f.Q, V(sx, sy, sz));

        private void RS(FacilityKit k, Material m, Fr f, float x, float y, float z, float sx, float sy, float sz)
        {
            k.RotBox(m, f.P(x, y, z), f.Q, V(sx, sy, sz));
            RotCollider(k, f.P(x, y, z), f.Q, V(sx, sy, sz));
        }

        private void PropMaterials()
        {
            if (cork != null)
            {
                return;
            }
            cork = kit.Plain("Cork", new Color(0.55f, 0.4f, 0.24f));
            pillAmber = kit.Plain("PillAmber", new Color(0.5f, 0.26f, 0.06f));
            pillBlue = kit.Plain("PillBlue", new Color(0.2f, 0.35f, 0.6f));
            pillWhite = kit.Plain("PillWhite", new Color(0.9f, 0.9f, 0.88f));
        }

        // ------------------------------------------------------------------ procura de lugar

        /// <summary>Caixa livre de colisores da sala (entre y0 e y1) e, se pedido, com chão embaixo dos cantos e do meio.</summary>
        private bool FreeBox(FacilityKit k, Vector3 a, Vector3 b, float y0, float y1, bool floor)
        {
            var lo = Vector3.Min(a, b);
            var hi = Vector3.Max(a, b);
            lo.y = y0;
            hi.y = y1;
            var c = k.Root.TransformPoint((lo + hi) * 0.5f);
            int mask = 1 << kitLayer;
            if (Physics.CheckBox(c, (hi - lo) * 0.5f, k.Root.rotation, mask, QueryTriggerInteraction.Ignore))
            {
                return false;
            }
            if (floor)
            {
                var pts = new[]
                {
                    V(lo.x + 0.05f, 0f, lo.z + 0.05f), V(hi.x - 0.05f, 0f, lo.z + 0.05f), V(lo.x + 0.05f, 0f, hi.z - 0.05f),
                    V(hi.x - 0.05f, 0f, hi.z - 0.05f), V((lo.x + hi.x) / 2f, 0f, (lo.z + hi.z) / 2f),
                };
                foreach (var p in pts)
                {
                    if (!Physics.Raycast(k.Root.TransformPoint(p + Vector3.up * 0.4f), Vector3.down, out var hit, 0.9f, mask, QueryTriggerInteraction.Ignore) ||
                        Mathf.Abs(k.Root.InverseTransformPoint(hit.point).y) > 0.12f)
                    {
                        return false;
                    }
                }
            }
            return true;
        }

        /// <summary>Lados na ordem: os pedidos, depois os fechados, depois os com porta.</summary>
        private static IEnumerable<int> SidesFor(DepthsNode n, params int[] first)
        {
            var seen = new HashSet<int>();
            foreach (int d in first.Concat(SidesClosedFirst(n)))
            {
                if (d >= 0 && d < 4 && seen.Add(d))
                {
                    yield return d;
                }
            }
        }

        /// <summary>
        /// Peça encostada numa parede: procura u a partir de <paramref name="start"/> (indo e voltando de 0,8 em 0,8 m)
        /// em cada lado. hw = meia-largura, dep = quanto ocupa para dentro (com folga para usar), y0..y1 = altura ocupada.
        /// </summary>
        private bool PlaceWall(FacilityKit k, DepthsNode n, IEnumerable<int> sides, float hw, float dep, float y0, float y1, Func<int, float, bool> draw,
            float start = 0f, bool claim = true)
        {
            foreach (int d in sides)
            {
                float lim = HU(d) - hw - 0.25f;
                for (int i = 0; i < 64; i++)
                {
                    float u = start + ((i + 1) / 2) * 0.8f * (i % 2 == 0 ? 1f : -1f);
                    if (Mathf.Abs(u) > lim || !OffDoor(n, d, u, hw))
                    {
                        continue;
                    }
                    var a = S(d, u - hw, 0f, H(d) - dep);
                    var b = S(d, u + hw, 0f, H(d) - 0.08f);
                    bool low = y0 < 2.2f;
                    if (low && !Fits(a, b))
                    {
                        continue;
                    }
                    if (!FreeBox(k, a, b, Mathf.Max(y0, 0.12f), y1, low))
                    {
                        continue;
                    }
                    if (claim && low)
                    {
                        Claim(a, b);
                    }
                    if (draw(d, u))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        /// <summary>
        /// Peça solta no chão (w de largura, dep de fundo, virada para o meio da sala). Sem <paramref name="near"/>,
        /// prefere os lugares perto das paredes; com, os mais perto do ponto.
        /// </summary>
        private bool PlaceFloor(FacilityKit k, float w, float dep, float y1, Func<Vector3, int, bool> draw, Vector3? near = null, bool claim = true, float margin = 0.35f)
        {
            var cands = new List<(Vector3 c, int f, float score)>();
            for (float x = -rhx + 0.6f; x <= rhx - 0.6f; x += 0.75f)
            {
                for (float z = -rhz + 0.6f; z <= rhz - 0.6f; z += 0.75f)
                {
                    float ex = rhx - Mathf.Abs(x), ez = rhz - Mathf.Abs(z);
                    int f = ex < ez ? (x > 0f ? 3 : 1) : (z > 0f ? 2 : 0);
                    var c = V(x, 0f, z);
                    cands.Add((c, f, near.HasValue ? (c - near.Value).sqrMagnitude : Mathf.Min(ex, ez)));
                }
            }
            foreach (var (c, f, _) in cands.OrderBy(t => t.score))
            {
                bool side = f == 1 || f == 3;
                float hx = (side ? dep : w) / 2f + margin, hz = (side ? w : dep) / 2f + margin;
                var a = c - V(hx, 0f, hz);
                var b = c + V(hx, 0f, hz);
                if (!Fits(a, b) || !FreeBox(k, a, b, 0.12f, y1, true))
                {
                    continue;
                }
                if (claim)
                {
                    Claim(a, b);
                }
                if (draw(c, f))
                {
                    return true;
                }
            }
            return false;
        }

        // ================================================================== infraestrutura

        /// <summary>Eletrocalha ao longo da parede d (de u0 a u1, na altura y): bandeja, cabos coloridos, mãos-francesas, uma descida até uma caixa de passagem.</summary>
        private void CableTray(FacilityKit k, int d, float u0, float u1, float y, Random rng)
        {
            float v = H(d);
            WBox(k, steel, d, u0, y, v - 0.5f, u1, y + 0.02f, v - 0.1f);
            WBox(k, steel, d, u0, y, v - 0.52f, u1, y + 0.13f, v - 0.5f);
            WBox(k, steel, d, u0, y, v - 0.1f, u1, y + 0.13f, v - 0.08f);
            var cables = new[] { rubber, redBody, yellowPipe, rubber, pillBlue };
            for (int i = 0; i < cables.Length; i++)
            {
                float cv = v - 0.16f - i * 0.075f;
                k.Cylinder(cables[i], S(d, u0, y + 0.06f, cv), S(d, u1, y + 0.06f, cv), 0.032f, 6);
            }
            for (float u = u0 + 0.4f; u < u1; u += 1.6f)
            {
                WBox(k, steel, d, u - 0.03f, y - 0.3f, v - 0.5f, u + 0.03f, y, v - 0.44f);
                k.Beam(steel, S(d, u, y - 0.3f, v - 0.04f), S(d, u, y - 0.02f, v - 0.46f), 0.04f);
            }
            float du = Mathf.Lerp(u0, u1, 0.25f + 0.5f * (float)rng.NextDouble());
            k.Beam(rubber, S(d, du, y + 0.04f, v - 0.2f), S(d, du, y - 2.2f, v - 0.12f), 0.05f);
            WBox(k, steel, d, du - 0.25f, y - 2.7f, v - 0.18f, du + 0.25f, y - 2.2f, v - 0.01f);
            k.Label("J-BOX", S(d, du, y - 2.45f, v - 0.185f), Inward(d), 0.32f, Ink, 3200 + (int)(du * 10f));
        }

        /// <summary>Luz de emergência sobre a porta: caixa com dois faróis apagados, led vermelho e a placa.</summary>
        private void EmergencyLight(FacilityKit k, int d, float u, float y, int seed)
        {
            float v = H(d);
            WBox(k, whitePanel, d, u - 0.4f, y, v - 0.2f, u + 0.4f, y + 0.24f, v);
            foreach (float s in new[] { -1f, 1f })
            {
                var a = S(d, u + s * 0.24f, y + 0.12f, v - 0.2f);
                var b = S(d, u + s * 0.32f, y + 0.02f, v - 0.36f);
                k.Cylinder(steel, a, b, 0.075f, 10, caps: true);
                k.Cylinder(warmGlow, b, b + (b - a).normalized * 0.01f, 0.06f, 10, caps: true);
            }
            WBox(k, ledRed, d, u - 0.03f, y + 0.17f, v - 0.205f, u + 0.03f, y + 0.21f, v - 0.2f);
            k.Label("EMERGENCY", S(d, u, y + 0.07f, v - 0.205f), Inward(d), 0.5f, new Color(0.15f, 0.16f, 0.16f), seed, wear: 0.05f);
        }

        /// <summary>Sensor de movimento no alto da parede: suporte, cunha inclinada, lente escura e led.</summary>
        private void MotionSensor(FacilityKit k, int d, float u, float y)
        {
            var f = new Fr(S(d, u, y, H(d)), Inward(d));
            RB(k, whitePanel, f, 0f, 0f, 0.04f, 0.16f, 0.2f, 0.08f);
            var tilt = f.Q * Quaternion.Euler(28f, 0f, 0f);
            k.RotBox(whitePanel, f.P(0f, -0.04f, 0.15f), tilt, V(0.2f, 0.16f, 0.16f));
            k.RotBox(black, f.P(0f, -0.07f, 0.23f), tilt, V(0.13f, 0.08f, 0.01f));
            k.RotBox(ledRed, f.P(0.07f, 0.01f, 0.235f), tilt, V(0.02f, 0.02f, 0.01f));
        }

        /// <summary>Painel de manutenção na parede: moldura, tampa com venezianas e placa amarela. Interativo = a tampa abre e mostra os disjuntores.</summary>
        private bool MaintenancePanel(FacilityKit k, int d, float u, int seed, bool interactive)
        {
            var f = WallFr(d, u);
            RB(k, steel, f, 0f, 1.3f, 0.03f, 1.2f, 1.7f, 0.06f);
            RB(k, black, f, 0f, 1.3f, 0.065f, 1.0f, 1.5f, 0.01f);
            // por dentro (só aparece com a tampa aberta): disjuntores, cabos
            for (int r = 0; r < 3; r++)
            {
                for (int c = 0; c < 5; c++)
                {
                    RB(k, c == 3 && r == 1 ? redBody : whitePanel, f, -0.36f + c * 0.18f, 0.85f + r * 0.38f, 0.08f, 0.12f, 0.22f, 0.04f);
                }
            }
            foreach (float x in new[] { -0.3f, 0f, 0.25f })
            {
                k.Beam(x > 0f ? yellowPipe : rubber, f.P(x, 0.62f, 0.08f), f.P(x + 0.05f, 2.0f, 0.08f), 0.025f);
            }
            // tampa (pivô na dobradiça)
            var hinge = f.P(-0.5f, 0f, 0.075f);
            var lid = k.Part("MaintLid", hinge);
            lid.Root.localRotation = f.Q;
            lid.Box(steel, V(0f, 0.55f, 0f), V(1.0f, 2.05f, 0.04f));
            for (int i = 0; i < 6; i++)
            {
                lid.Box(black, V(0.25f, 1.55f + i * 0.06f, 0.04f), V(0.75f, 1.58f + i * 0.06f, 0.045f));
            }
            lid.Box(steel, V(0.86f, 1.1f, 0.04f), V(0.92f, 1.4f, 0.08f));
            lid.Box(yellow, V(0.2f, 0.75f, 0.04f), V(0.8f, 1.05f, 0.045f));
            lid.Label("MAINTENANCE ACCESS", V(0.5f, 0.95f, 0.047f), Vector3.forward, 0.55f, new Color(0.08f, 0.07f, 0.05f), seed, wear: 0.05f);
            lid.Label("AUTHORIZED PERSONNEL ONLY", V(0.5f, 0.84f, 0.047f), Vector3.forward, 0.5f, new Color(0.08f, 0.07f, 0.05f), seed + 1, wear: 0.05f);
            lid.Flush("MaintLid");
            for (int i = 0; i < 2; i++)
            {
                k.Cylinder(steel, f.P(-0.52f, 0.7f + i * 1.15f, 0.08f), f.P(-0.52f, 0.85f + i * 1.15f, 0.08f), 0.025f, 6);
            }
            if (!interactive)
            {
                return true;
            }
            var lidT = lid.Root;
            var closed = lidT.localRotation;
            var src = DrillFx.Source(k.Root, k.Root.TransformPoint(f.P(0f, 1.3f, 0.2f)), 10f, false);
            var clip = DrillFx.FirstClip("MetalDoorShut1", "SteelDoorClose1New", "DropMetalObject1");
            Interactive(k, "Maint", f.P(0f, 1.3f, 0.25f), V(1.0f, 1.4f, 1.0f), 0.3f, 0,
                (v, who) => 1 - v,
                (v, who) =>
                {
                    lidT.localRotation = closed * Quaternion.Euler(0f, v == 1 ? -105f : 0f, 0f);
                    PlayAt(src, clip, 0.6f);
                },
                v => v == 1 ? "Close panel : [E]" : "Open panel : [E]");
            return true;
        }

        /// <summary>Quadro de escala de turnos (cortiça, grade, fichas presas, uma foto riscada). Lê com [E].</summary>
        private bool RosterBoard(FacilityKit k, DepthsNode n, int d, float u, string title, string body, Random rng)
        {
            PropMaterials();
            var f = WallFr(d, u);
            RB(k, furnWood, f, 0f, 1.8f, 0.03f, 1.7f, 1.1f, 0.05f);
            RB(k, cork, f, 0f, 1.8f, 0.058f, 1.58f, 0.98f, 0.01f);
            k.Label(title, f.P(0f, 2.22f, 0.065f), f.F, 1.2f, new Color(0.12f, 0.1f, 0.08f), 3300 + n.Index * 4, wear: 0.1f);
            for (int r = 0; r < 5; r++)
            {
                RB(k, black, f, 0f, 1.42f + r * 0.15f, 0.064f, 1.5f, 0.008f, 0.002f);
            }
            for (int c = 0; c < 7; c++)
            {
                RB(k, black, f, -0.66f + c * 0.22f, 1.72f, 0.064f, 0.008f, 0.62f, 0.002f);
            }
            for (int i = 0; i < 9; i++)
            {
                float x = -0.62f + rng.Next(7) * 0.22f, y = 1.45f + rng.Next(5) * 0.15f;
                RB(k, paper, f, x, y, 0.066f, 0.16f, 0.11f, 0.003f);
                RB(k, i % 3 == 0 ? redGlass : pillBlue, f, x, y + 0.04f, 0.07f, 0.025f, 0.025f, 0.01f);
            }
            // a foto riscada de alguém que "não voltou"
            RB(k, whitePanel, f, 0.62f, 1.18f, 0.066f, 0.24f, 0.3f, 0.003f);
            RB(k, black, f, 0.62f, 1.2f, 0.068f, 0.18f, 0.2f, 0.002f);
            k.RotBox(redBody, f.P(0.62f, 1.2f, 0.071f), f.Q * Quaternion.Euler(0f, 0f, 45f), V(0.3f, 0.025f, 0.004f));
            k.RotBox(redBody, f.P(0.62f, 1.2f, 0.071f), f.Q * Quaternion.Euler(0f, 0f, -45f), V(0.3f, 0.025f, 0.004f));
            Readable(k, "Roster", f.P(0f, 1.8f, 0.3f), V(1.6f, 1.1f, 0.6f), "Read : [E]", title, body);
            return true;
        }

        // ================================================================== laboratório e enfermaria

        /// <summary>
        /// Armário de remédios (gabinete embaixo, armário de vidro em cima com frascos). [E] toma uma dose: cura 30, mas
        /// os remédios são velhos: 1 em 3 deixa a pessoa tonta e sem fôlego. Três doses por armário (no host).
        /// </summary>
        private bool MedicineCabinet(FacilityKit k, DepthsNode n, int d, float u, Random rng)
        {
            PropMaterials();
            var f = WallFr(d, u);
            RS(k, whitePanel, f, 0f, 0.45f, 0.28f, 1.3f, 0.9f, 0.56f);
            RB(k, steel, f, 0f, 0.92f, 0.3f, 1.36f, 0.04f, 0.6f);
            RB(k, black, f, 0f, 0.45f, 0.565f, 0.02f, 0.8f, 0.005f);
            RB(k, steel, f, -0.1f, 0.6f, 0.57f, 0.03f, 0.2f, 0.03f);
            RB(k, steel, f, 0.1f, 0.6f, 0.57f, 0.03f, 0.2f, 0.03f);
            // armário de cima: fundo, lados, teto, prateleiras
            RB(k, whitePanel, f, 0f, 1.85f, 0.02f, 1.3f, 1.1f, 0.04f);
            RB(k, whitePanel, f, -0.63f, 1.85f, 0.18f, 0.04f, 1.1f, 0.34f);
            RB(k, whitePanel, f, 0.63f, 1.85f, 0.18f, 0.04f, 1.1f, 0.34f);
            RB(k, whitePanel, f, 0f, 2.38f, 0.18f, 1.3f, 0.04f, 0.34f);
            RB(k, whitePanel, f, 0f, 1.32f, 0.18f, 1.3f, 0.04f, 0.34f);
            RB(k, whitePanel, f, 0f, 1.78f, 0.18f, 1.22f, 0.03f, 0.32f);
            // vidro: a porta esquerda fechada, a direita aberta
            k.Quad(glassStreak, f.P(-0.31f, 1.85f, 0.36f), f.F, 0.6f, 1.02f);
            var door = f.P(0.62f, 1.85f, 0.35f) + Quaternion.AngleAxis(-70f, Vector3.up) * (-f.R * 0.3f);
            k.Quad(glassStreak, door, Quaternion.AngleAxis(-70f, Vector3.up) * f.F, 0.6f, 1.02f);
            // cruz vermelha e a placa
            RB(k, redBody, f, 0f, 2.55f, 0.04f, 0.3f, 0.09f, 0.02f);
            RB(k, redBody, f, 0f, 2.55f, 0.04f, 0.09f, 0.3f, 0.02f);
            k.Label("MEDICAL SUPPLIES", f.P(0f, 2.33f, 0.351f), f.F, 0.8f, new Color(0.5f, 0.1f, 0.08f), 3400 + n.Index * 4, wear: 0.05f);
            // frascos em 3 grupos (cada dose tomada some com um)
            var groups = new GameObject[3];
            var mats = new[] { pillAmber, pillWhite, pillBlue };
            for (int g = 0; g < 3; g++)
            {
                var part = k.Part("Meds" + g, Vector3.zero);
                for (int i = 0; i < 5; i++)
                {
                    float x = -0.5f + g * 0.36f + i * 0.065f;
                    float y = i % 2 == 0 ? 1.34f : 1.8f;
                    float h = 0.12f + 0.06f * (float)rng.NextDouble();
                    var p = f.P(x, y, 0.16f + 0.08f * (i % 3));
                    part.Cylinder(mats[(g + i) % 3], p, p + Vector3.up * h, 0.028f, 8, caps: true);
                    part.Cylinder(pillWhite, p + Vector3.up * h, p + Vector3.up * (h + 0.025f), 0.022f, 8, caps: true);
                }
                part.Flush("Meds" + g);
                groups[g] = part.Root.gameObject;
            }
            // um frasco tombado e comprimidos no balcão
            k.Cylinder(pillAmber, f.P(0.3f, 0.97f, 0.35f), f.P(0.42f, 0.97f, 0.38f), 0.03f, 8, caps: true);
            for (int i = 0; i < 6; i++)
            {
                RB(k, pillWhite, f, 0.45f + Rnd(rng, 0f, 0.2f), 0.945f, 0.3f + Rnd(rng, 0f, 0.2f), 0.02f, 0.01f, 0.01f);
            }
            Interactive(k, "Meds", f.P(0f, 1.6f, 0.5f), V(1.3f, 1.2f, 0.8f), 1.0f, 3,
                (v, who) => v > 0 ? v - 1 : (int?)null,
                (v, who) =>
                {
                    for (int g = 0; g < 3; g++)
                    {
                        groups[g].SetActive(g < v);
                    }
                    if (!IsLocal(who))
                    {
                        return;
                    }
                    var p = LocalPlayer;
                    p.health = Mathf.Min(100, p.health + 30);
                    HUDManager.Instance?.UpdateHealthUI(p.health, false);
                    if (p.criticallyInjured && p.health >= 20)
                    {
                        p.MakeCriticallyInjured(false);
                    }
                    if (UnityEngine.Random.value < 0.34f)
                    {
                        p.drunkness = Mathf.Max(p.drunkness, 0.6f);
                        p.sprintMeter = 0f;
                        World.Hints.Tip("Expired medication", "You feel dizzy and out of breath.", isWarning: true);
                    }
                    else
                    {
                        World.Hints.Tip("Medication", "That helped a little.");
                    }
                },
                v => v > 0 ? $"Take medicine ({v} left) : [E]" : "");
            return true;
        }

        // ================================================================== contenção e segurança

        /// <summary>Mesa de interrogatório aparafusada (argola), duas cadeiras, lâmpada pendurada, gravador de fita (toca com [E]) e a pasta.</summary>
        private bool InterrogationSet(FacilityKit k, DepthsNode n, Vector3 c, int face, float height, Random rng)
        {
            var f = FloorFr(c, face);
            RS(k, steel, f, 0f, 0.76f, 0f, 1.8f, 0.05f, 0.9f);
            foreach (var (x, z) in new[] { (-0.8f, -0.38f), (0.8f, -0.38f), (-0.8f, 0.38f), (0.8f, 0.38f) })
            {
                RB(k, steel, f, x, 0.37f, z, 0.06f, 0.74f, 0.06f);
                RB(k, steel, f, x, 0.01f, z, 0.16f, 0.02f, 0.16f);
            }
            k.Cylinder(steel, f.P(0f, 0.79f, 0f), f.P(0f, 0.86f, 0f), 0.06f, 10);
            Chair(k, f.P(0f, 0f, -0.95f), Quaternion.LookRotation(f.F).eulerAngles.y);
            Chair(k, f.P(0.2f, 0f, 1.0f), Quaternion.LookRotation(-f.F).eulerAngles.y + 20f, knocked: rng.NextDouble() < 0.5);
            // lâmpada pendurada
            var top = f.P(0f, height, 0f);
            var shade = f.P(0f, 2.35f, 0f);
            k.Beam(rubber, top, shade + Vector3.up * 0.2f, 0.015f);
            k.Cylinder(steel, shade + Vector3.up * 0.2f, shade + Vector3.up * 0.05f, 0.12f, 12, caps: true);
            k.Cylinder(steel, shade + Vector3.up * 0.05f, shade, 0.32f, 16);
            k.Cylinder(warmGlow, shade + Vector3.up * 0.03f, shade + Vector3.up * 0.06f, 0.08f, 10, caps: true);
            k.Spot(shade - Vector3.up * 0.05f, Vector3.down, new Color(1f, 0.85f, 0.6f), 420f, 5f, 75f, false);
            // gravador e pasta
            var rec = f.P(0.5f, 0.785f, 0.1f);
            k.RotBox(black, rec + Vector3.up * 0.05f, f.Q, V(0.36f, 0.1f, 0.24f));
            foreach (float x in new[] { -0.08f, 0.08f })
            {
                var p = rec + f.R * x + Vector3.up * 0.1f;
                k.Cylinder(steel, p, p + Vector3.up * 0.015f, 0.055f, 10, caps: true);
            }
            k.RotBox(beige, f.P(-0.4f, 0.79f, -0.05f), f.Q * Quaternion.Euler(0f, 12f, 0f), V(0.3f, 0.02f, 0.4f));
            for (int i = 0; i < 3; i++)
            {
                k.RotBox(paper, f.P(-0.45f + i * 0.12f, 0.802f + i * 0.002f, 0.1f), f.Q * Quaternion.Euler(0f, rng.Next(-30, 30), 0f), V(0.21f, 0.003f, 0.29f));
            }
            Puddle(k, f.P(0f, 0f, 0.3f), 0.35f, stain, rng);
            Readable(k, "Tape", rec + Vector3.up * 0.1f, V(0.5f, 0.4f, 0.5f), "Play tape : [E]", "TAPE  INT-0412",
                "\"...it was in the cage when we locked up. In the morning the cage was still locked.\"  \"Then where is it?\"  \"...It answers when you call the cages by number.\"",
                DrillFx.FirstClip("LightSwitch", "ButtonPress"));
            return true;
        }

        /// <summary>Banco de concreto da cela encostado na parede, argolas de algema com corrente e marcas riscadas contando dias.</summary>
        private bool CellBench(FacilityKit k, DepthsNode n, int d, float u, Random rng)
        {
            var f = WallFr(d, u);
            RS(k, cellConcrete, f, 0f, 0.23f, 0.28f, 2.2f, 0.46f, 0.56f);
            foreach (float x in new[] { -0.6f, 0.6f })
            {
                RB(k, steel, f, x, 0.95f, 0.02f, 0.14f, 0.14f, 0.04f);
                var ring = f.P(x, 0.88f, 0.08f);
                k.Cylinder(steel, ring, ring + f.F * 0.02f, 0.06f, 10);
                k.Beam(chain, ring, f.P(x + 0.15f, 0.47f, 0.35f), 0.02f);
            }
            k.Label("HOLDING", f.P(0f, 2.3f, 0.01f), f.F, 1.2f, Ink, 3500 + n.Index * 4);
            // marcas de dias (grupos de 5)
            for (int g = 0; g < 3; g++)
            {
                for (int i = 0; i < 4; i++)
                {
                    RB(k, black, f, 0.55f + g * 0.17f + i * 0.03f, 1.45f, 0.005f, 0.008f, 0.15f, 0.003f);
                }
                k.RotBox(black, f.P(0.6f + g * 0.17f, 1.45f, 0.006f), f.Q * Quaternion.Euler(0f, 0f, 60f), V(0.008f, 0.18f, 0.003f));
            }
            return true;
        }

        /// <summary>
        /// Torre de vigilância interna: quatro pernas com travamento, plataforma a 3,6 m, cabine envidraçada, escada no
        /// fundo e o holofote no teto (liga e desliga no painel do pé da escada).
        /// </summary>
        private bool Watchtower(FacilityKit k, DepthsNode n, Vector3 c, int face, int seed)
        {
            var f = FloorFr(c, face);
            const float h = 3.6f, top = 5.9f, s = 1.2f;
            foreach (var (x, z) in new[] { (-s, -s), (s, -s), (-s, s), (s, s) })
            {
                RS(k, yellow, f, x, h / 2f, z, 0.16f, h, 0.16f);
            }
            foreach (float z in new[] { -s, s })
            {
                k.Beam(steel, f.P(-s, 0.4f, z), f.P(s, h - 0.3f, z), 0.06f);
                k.Beam(steel, f.P(z, 0.4f, -s), f.P(z, h - 0.3f, s), 0.06f);
            }
            RS(k, steel, f, 0f, h + 0.1f, 0f, 2.8f, 0.2f, 2.8f);
            foreach (var (x, z) in new[] { (-s, -s), (s, -s), (-s, s), (s, s) })
            {
                RB(k, steel, f, x * 1.08f, (h + top) / 2f + 0.1f, z * 1.08f, 0.1f, top - h, 0.1f);
            }
            for (int side = 0; side < 4; side++)
            {
                var dir = Quaternion.AngleAxis(side * 90f, Vector3.up) * f.F;
                var sf = new Fr(c, dir);
                RB(k, steel, sf, 0f, h + 0.6f, 1.3f, 2.6f, 0.8f, 0.06f);
                k.Quad(glassStreak, sf.P(0f, h + 1.55f, 1.32f), dir, 2.5f, 1.1f);
                k.Quad(glassStreak, sf.P(0f, h + 1.55f, 1.28f), -dir, 2.5f, 1.1f);
            }
            RS(k, steel, f, 0f, top + 0.08f, 0f, 3.1f, 0.16f, 3.1f);
            k.Label("POST 2", f.P(0f, h + 0.75f, 1.34f), f.F, 0.9f, Ink, seed);
            // dentro: cadeira e console, luz baixa
            RB(k, deskMetal, f, 0f, h + 0.6f, 0.9f, 1.6f, 0.8f, 0.5f);
            k.Quad(screenGreen, f.P(0f, h + 1.12f, 0.64f), -f.F, 0.6f, 0.3f);
            k.Point(f.P(0f, top - 0.4f, 0f), new Color(0.9f, 0.85f, 0.7f), 25f, 3.5f, false);
            // escada no fundo (só visual: a cabine é fechada)
            foreach (float x in new[] { -0.25f, 0.25f })
            {
                k.Beam(steel, f.P(x, 0f, -s - 0.25f), f.P(x, h + 0.2f, -s - 0.25f), 0.05f);
            }
            for (float y = 0.3f; y < h; y += 0.3f)
            {
                k.Beam(steel, f.P(-0.25f, y, -s - 0.25f), f.P(0.25f, y, -s - 0.25f), 0.03f);
            }
            // holofote no teto, virado para a frente e para baixo
            var lamp = f.P(0f, top + 0.35f, 1.0f);
            k.Cylinder(steel, f.P(0f, top + 0.16f, 1.0f), lamp, 0.06f, 8);
            k.Cylinder(steel, lamp - f.F * 0.25f, lamp + f.F * 0.2f, 0.28f, 14, caps: true);
            var beam = k.Part("Searchlight", Vector3.zero);
            beam.Cylinder(warmGlow, lamp + f.F * 0.2f, lamp + f.F * 0.22f, 0.25f, 14, caps: true);
            beam.Spot(lamp + f.F * 0.3f, (f.F * 2f + Vector3.down).normalized, new Color(1f, 0.92f, 0.75f), 2600f, 26f, 28f, false);
            beam.Flush("Searchlight");
            var light = beam.Root.gameObject;
            light.SetActive(false);
            RB(k, steel, f, 0.6f, 1.3f, -s - 0.1f, 0.4f, 0.5f, 0.14f);
            RB(k, redGlass, f, 0.6f, 1.35f, -s - 0.18f, 0.08f, 0.08f, 0.02f);
            var src = DrillFx.Source(k.Root, k.Root.TransformPoint(f.P(0f, top, 0f)), 14f, false);
            var clip = DrillFx.FirstClip("LightSwitch", "FlashlightClick", "ButtonPress");
            Interactive(k, "Searchlight", f.P(0.6f, 1.3f, -s - 0.35f), V(0.7f, 0.7f, 0.7f), 0.3f, 0,
                (v, who) => 1 - v,
                (v, who) =>
                {
                    light.SetActive(v == 1);
                    PlayAt(src, clip, 0.8f);
                },
                v => v == 1 ? "Searchlight off : [E]" : "Searchlight on : [E]");
            return true;
        }

        /// <summary>Plataforma circular de observação (1 m de altura, degraus na frente, corrimão com vão, console no meio com o diário).</summary>
        private bool CircularPlatform(FacilityKit k, DepthsNode n, Vector3 footprint, int face, int seed)
        {
            const float r = 2.4f, h = 0.9f;
            var f = FloorFr(footprint - DirVec(face) * 0.5f, face);
            var c = f.O;
            k.Cylinder(steel, c, c + Vector3.up * h, r, 28, caps: true);
            k.Cylinder(grate, c + Vector3.up * (h - 0.005f), c + Vector3.up * (h + 0.01f), r - 0.06f, 28, caps: true);
            k.Cylinder(cyanGlow, c + Vector3.up * (h - 0.12f), c + Vector3.up * (h - 0.08f), r + 0.01f, 28);
            for (int i = 0; i < 4; i++)
            {
                RotCollider(k, c + Vector3.up * (h / 2f), Quaternion.Euler(0f, i * 22.5f, 0f), V(2f * r * 0.93f, h, 2f * r * 0.93f));
            }
            for (int i = 0; i < 3; i++)
            {
                float y = h - 0.3f * (i + 1) + 0.3f;
                RS(k, steel, f, 0f, (y - 0.3f) / 2f + 0.15f, r + 0.15f + 0.35f * i, 1.5f, y, 0.35f);
            }
            const int segs = 16;
            for (int i = 0; i < segs; i++)
            {
                float a0 = i * 360f / segs, a1 = (i + 1) * 360f / segs, mid = (a0 + a1) / 2f;
                if (Mathf.Abs(Mathf.DeltaAngle(mid, 0f)) < 25f)
                {
                    continue;
                }
                var p0 = c + Vector3.up * h + Quaternion.AngleAxis(a0, Vector3.up) * f.F * (r - 0.1f);
                var p1 = c + Vector3.up * h + Quaternion.AngleAxis(a1, Vector3.up) * f.F * (r - 0.1f);
                Railing(k, p0, p1);
                RotCollider(k, (p0 + p1) / 2f + Vector3.up * 0.55f, Quaternion.LookRotation(p1 - p0), V(0.08f, 1.1f, (p1 - p0).magnitude));
            }
            RS(k, deskMetal, f, 0f, h + 0.5f, -0.2f, 0.7f, 1.0f, 0.5f);
            k.RotBox(black, f.P(0f, h + 1.12f, 0.02f), f.Q * Quaternion.Euler(-30f, 0f, 0f), V(0.62f, 0.4f, 0.03f));
            k.Quad(screenMapCyan, f.P(0f, h + 1.13f, 0.045f), (f.F + Vector3.up * 0.55f).normalized, 0.56f, 0.34f);
            k.Label("OBSERVATION RING", f.P(0f, h - 0.4f, r + 0.02f), f.F, 1.6f, Ink, seed);
            Readable(k, "ObsLog", f.P(0f, h + 1.1f, 0.3f), V(0.8f, 0.6f, 0.6f), "Read log : [E]", "OBSERVATION LOG  SEC-07",
                "Day 212: it has learned where the cameras are.  Day 219: it stopped moving when we watch.  Day 220: night shift reports it moves when NO ONE watches.");
            return true;
        }

        // ================================================================== experimentos físicos

        /// <summary>
        /// Anel de contenção magnética: base, dois pilares, o anel vertical com bobinas e o objeto preso no meio.
        /// [E] no console liga o campo (o objeto sobe e gira, o anel acende, zumbido); desligado, ele cai no berço.
        /// </summary>
        private bool MagneticRing(FacilityKit k, DepthsNode n, Vector3 c, int face, int seed)
        {
            var f = FloorFr(c, face);
            const float R = 1.5f, cy = 2.2f;
            RS(k, steel, f, 0f, 0.15f, 0f, 3.8f, 0.3f, 1.3f);
            RB(k, hazard, f, 0f, 0.15f, 0.655f, 3.8f, 0.2f, 0.01f);
            foreach (float x in new[] { -1.8f, 1.8f })
            {
                RS(k, steel, f, x, 2.0f, 0f, 0.3f, 3.7f, 0.4f);
            }
            const int segs = 24;
            for (int i = 0; i < segs; i++)
            {
                float a0 = i * Mathf.PI * 2f / segs, a1 = (i + 1) * Mathf.PI * 2f / segs;
                var p0 = f.P(Mathf.Cos(a0) * R, cy + Mathf.Sin(a0) * R, 0f);
                var p1 = f.P(Mathf.Cos(a1) * R, cy + Mathf.Sin(a1) * R, 0f);
                k.Beam(steel, p0, p1, 0.24f);
                if (i % 3 == 0)
                {
                    k.Cylinder(brass, p0 - f.F * 0.2f, p0 + f.F * 0.2f, 0.2f, 10, caps: true);
                }
            }
            var glow = k.Part("RingGlow", Vector3.zero);
            for (int i = 0; i < segs; i++)
            {
                float a0 = i * Mathf.PI * 2f / segs, a1 = (i + 1) * Mathf.PI * 2f / segs;
                glow.Beam(violetGlow, f.P(Mathf.Cos(a0) * (R - 0.15f), cy + Mathf.Sin(a0) * (R - 0.15f), 0f), f.P(Mathf.Cos(a1) * (R - 0.15f), cy + Mathf.Sin(a1) * (R - 0.15f), 0f), 0.05f);
            }
            glow.Point(f.P(0f, cy, 0.6f), new Color(0.7f, 0.4f, 1f), 120f, 6f, false);
            glow.Flush("RingGlow");
            // berço embaixo do anel e o objeto (parado no berço / flutuando)
            RS(k, steel, f, 0f, 0.55f, 0f, 0.8f, 0.5f, 0.8f);
            var rest = k.Part("RingObjectRest", f.P(0f, 1.1f, 0f));
            rest.RotBox(monolith, Vector3.zero, Quaternion.Euler(0f, 20f, 8f), V(0.6f, 0.6f, 0.6f));
            rest.Flush("RingObjectRest");
            var home = f.P(0f, cy, 0f);
            var flo = k.Part("RingObjectFloat", home);
            flo.RotBox(monolith, Vector3.zero, Quaternion.Euler(25f, 20f, 35f), V(0.6f, 0.6f, 0.6f));
            flo.RotBox(violetGlow, Vector3.zero, Quaternion.Euler(25f, 20f, 35f), V(0.62f, 0.05f, 0.62f));
            flo.Flush("RingObjectFloat");
            var hov = flo.Root.gameObject.AddComponent<Hover>();
            hov.Home = home;
            hov.BobHeight = 0.12f;
            hov.BobPeriod = 5f;
            hov.SpinSpeed = 18f;
            k.Label("MAGNETIC CONTAINMENT  MC-2", f.P(0f, 0.2f, 0.665f), f.F, 2.0f, new Color(0.1f, 0.08f, 0.05f), seed);
            // console ao lado
            RS(k, deskMetal, f, 2.45f, 0.55f, 0.3f, 0.6f, 1.1f, 0.5f);
            k.Quad(screenStatusCyan, f.P(2.45f, 1.0f, 0.56f), f.F, 0.4f, 0.25f);
            var on = glow.Root.gameObject;
            var restGo = rest.Root.gameObject;
            var floGo = flo.Root.gameObject;
            on.SetActive(false);
            floGo.SetActive(false);
            var hum = DrillFx.Source(k.Root, k.Root.TransformPoint(home), 14f, true);
            var humClip = DrillFx.FirstClip("GhostDeviceHum", "BigMachineRoom1");
            var click = DrillFx.Source(k.Root, k.Root.TransformPoint(f.P(2.45f, 1f, 0.5f)), 10f, false);
            var clickClip = DrillFx.FirstClip("BreakerLever1", "LightSwitch");
            Interactive(k, "MagRing", f.P(2.45f, 1.0f, 0.75f), V(0.8f, 0.8f, 0.6f), 0.6f, 0,
                (v, who) => 1 - v,
                (v, who) =>
                {
                    on.SetActive(v == 1);
                    floGo.SetActive(v == 1);
                    restGo.SetActive(v == 0);
                    PlayAt(click, clickClip, 0.8f);
                    if (v == 1 && humClip != null)
                    {
                        DrillFx.Loop(hum, humClip, 0.5f, 1.4f);
                    }
                    else if (hum != null)
                    {
                        hum.Stop();
                    }
                },
                v => v == 1 ? "Field off : [E]" : "Field on : [E]");
            return true;
        }

        /// <summary>Âncora de objeto flutuante: placa no chão, olhal, cabo esticado até a coisa que flutua presa nele.</summary>
        private bool FloatAnchor(FacilityKit k, DepthsNode n, Vector3 c, int index, Random rng)
        {
            k.Cylinder(steel, c, c + Vector3.up * 0.06f, 0.45f, 14, caps: true);
            for (int i = 0; i < 6; i++)
            {
                float a = i * 60f * Mathf.Deg2Rad;
                k.Cylinder(black, c + V(Mathf.Cos(a) * 0.36f, 0.06f, Mathf.Sin(a) * 0.36f), c + V(Mathf.Cos(a) * 0.36f, 0.08f, Mathf.Sin(a) * 0.36f), 0.03f, 6, caps: true);
            }
            k.Collider(c - V(0.45f, 0f, 0.45f), c + V(0.45f, 0.08f, 0.45f));
            k.Beam(steel, c + Vector3.up * 0.06f, c + Vector3.up * 0.25f, 0.04f);
            k.Cylinder(steel, c + V(-0.08f, 0.32f, 0f), c + V(0.08f, 0.32f, 0f), 0.07f, 10);
            var home = c + V(Rnd(rng, -0.3f, 0.3f), 3.0f + Rnd(rng, 0f, 0.6f), Rnd(rng, -0.3f, 0.3f));
            k.Beam(steel, c + Vector3.up * 0.35f, home - Vector3.up * 0.3f, 0.02f);
            var obj = k.Part("Anchored" + index, home);
            if (index % 2 == 0)
            {
                obj.RotBox(crate, Vector3.zero, Quaternion.Euler(15f, 30f, -10f), V(0.7f, 0.5f, 0.6f));
            }
            else
            {
                obj.Cylinder(rusty, V(0f, -0.4f, 0f), V(0.15f, 0.4f, 0.1f), 0.3f, 12, caps: true);
            }
            obj.Flush("Anchored" + index);
            var hov = obj.Root.gameObject.AddComponent<Hover>();
            hov.Home = home;
            hov.BobHeight = 0.08f;
            hov.BobPeriod = 7f + index;
            hov.SpinSpeed = 4f;
            k.Label($"ANCHOR {index + 1:00}", c + V(0f, 0.065f, 0.3f), Vector3.up, 0.5f, new Color(0.85f, 0.2f, 0.1f), 3600 + n.Index * 4 + index);
            return true;
        }

        /// <summary>Estrutura de retenção: cubo de vigas com cintas amarelas segurando um objeto escuro no meio.</summary>
        private bool RetentionFrame(FacilityKit k, DepthsNode n, Vector3 c, int face, int seed)
        {
            var f = FloorFr(c, face);
            const float s = 1.0f, h = 2.1f;
            var corners = new[] { (-s, -s), (s, -s), (s, s), (-s, s) };
            foreach (var (x, z) in corners)
            {
                RB(k, steel, f, x, h / 2f, z, 0.1f, h, 0.1f);
            }
            for (int i = 0; i < 4; i++)
            {
                var (x0, z0) = corners[i];
                var (x1, z1) = corners[(i + 1) % 4];
                foreach (float y in new[] { 0.05f, h })
                {
                    k.Beam(yellow, f.P(x0, y, z0), f.P(x1, y, z1), 0.09f);
                }
            }
            var mid = f.P(0f, 1.15f, 0f);
            k.RotBox(monolith, mid, f.Q * Quaternion.Euler(20f, 35f, 10f), V(0.8f, 0.8f, 0.8f));
            foreach (var (x, z) in corners)
            {
                k.Beam(floorYellow, f.P(x, h, z), mid + (f.P(x, h, z) - mid) * 0.3f, 0.04f);
                k.Beam(floorYellow, f.P(x, 0.05f, z), mid + (f.P(x, 0.05f, z) - mid) * 0.3f, 0.04f);
            }
            RotCollider(k, f.P(0f, h / 2f, 0f), f.Q, V(2.1f, h, 2.1f));
            RB(k, black, f, 0f, 0.6f, s + 0.06f, 1.2f, 0.5f, 0.02f);
            k.Label("RETAINED OBJECT 0-14", f.P(0f, 0.7f, s + 0.075f), f.F, 1.1f, Ink, seed);
            k.Label("DO NOT RELEASE", f.P(0f, 0.5f, s + 0.075f), f.F, 0.9f, new Color(1f, 0.5f, 0.2f), seed + 1);
            return true;
        }

        // ================================================================== viveiro

        /// <summary>Linha de nebulização na parede (cano com bicos inclinados; a névoa é uma peça que liga com o reservatório).</summary>
        private GameObject MistLine(FacilityKit k, int d, float u0, float u1, float y)
        {
            float v = H(d);
            k.Cylinder(steel, S(d, u0, y, v - 0.2f), S(d, u1, y, v - 0.2f), 0.05f, 8);
            var mist = k.Part("Mist", Vector3.zero);
            for (float u = u0 + 0.6f; u < u1; u += 1.2f)
            {
                WBox(k, steel, d, u - 0.03f, y - 0.05f, v - 0.25f, u + 0.03f, y + 0.05f, v);
                var a = S(d, u, y, v - 0.2f);
                var b = S(d, u, y - 0.18f, v - 0.36f);
                k.Cylinder(brass, a, b, 0.025f, 6, caps: true);
                mist.Quad(waterMat, b + (b - a).normalized * 0.4f + Vector3.down * 0.2f, Inward(d), 0.5f, 0.9f);
            }
            mist.Flush("Mist");
            var go = mist.Root.gameObject;
            go.SetActive(false);
            return go;
        }

        /// <summary>Reservatório de irrigação (tanque em pé com visor de nível, manômetro, canos, escadinha). A válvula liga a névoa do viveiro.</summary>
        private bool WaterReservoir(FacilityKit k, DepthsNode n, Vector3 c, int face, List<GameObject> mist, int seed)
        {
            var f = FloorFr(c, face);
            k.Cylinder(steel, c, c + Vector3.up * 0.25f, 0.95f, 18, caps: true);
            k.Cylinder(steel, c + Vector3.up * 0.25f, c + Vector3.up * 2.8f, 0.85f, 20, caps: true);
            k.Cylinder(steel, c + Vector3.up * 2.8f, c + Vector3.up * 3.0f, 0.5f, 16, caps: true);
            k.Cylinder(olive, c + Vector3.up * 1.9f, c + Vector3.up * 2.1f, 0.86f, 20);
            RotCollider(k, c + Vector3.up * 1.5f, f.Q, V(1.7f, 3.0f, 1.7f));
            RB(k, black, f, 0f, 1.45f, 0.86f, 0.18f, 1.9f, 0.03f);
            RB(k, waterGlow, f, 0f, 1.15f, 0.875f, 0.12f, 1.25f, 0.01f);
            Gauge(k, f.P(0.45f, 1.5f, 0.78f), (f.F + f.R * 0.5f).normalized, 0.35f);
            k.Label("IRRIGATION RESERVOIR R-2", f.P(0f, 2.0f, 0.875f), f.F, 1.5f, Ink, seed);
            k.Cylinder(steel, f.P(-0.6f, 0.6f, 0.55f), f.P(-0.6f, 0.6f, 1.0f), 0.09f, 8, caps: true);
            k.Cylinder(steel, f.P(-0.6f, 0.6f, 1.0f), f.P(-0.6f, 0f, 1.0f), 0.09f, 8);
            k.Cylinder(steel, f.P(0f, 3.0f, 0f), f.P(0f, 4.2f, 0f), 0.08f, 8);
            for (float y = 0.4f; y < 2.8f; y += 0.32f)
            {
                k.Beam(steel, f.P(-0.62f - 0.2f, y, -0.62f), f.P(-0.62f + 0.05f, y, -0.62f - 0.2f), 0.025f);
            }
            // válvula (volante vermelho)
            var wheel = f.P(0.55f, 1.05f, 0.95f);
            k.Cylinder(steel, f.P(0.55f, 1.05f, 0.8f), wheel, 0.04f, 6);
            k.Cylinder(redBody, wheel, wheel + f.F * 0.04f, 0.18f, 12, caps: true);
            var hiss = DrillFx.Source(k.Root, k.Root.TransformPoint(c + Vector3.up * 2f), 20f, true);
            var hissClip = DrillFx.FirstClip("PipeBurstBlowingSteam", "ShipDoorOpenPressurize");
            Interactive(k, "Mist", wheel + f.F * 0.25f, V(0.7f, 0.7f, 0.6f), 0.8f, 0,
                (v, who) => 1 - v,
                (v, who) =>
                {
                    foreach (var m in mist)
                    {
                        m.SetActive(v == 1);
                    }
                    if (v == 1 && hissClip != null)
                    {
                        DrillFx.Loop(hiss, hissClip, 0.18f, 1.6f);
                    }
                    else if (hiss != null)
                    {
                        hiss.Stop();
                    }
                },
                v => v == 1 ? "Close mist valve : [E]" : "Open mist valve : [E]");
            return true;
        }

        // ================================================================== testes balísticos

        /// <summary>
        /// Armário de armamentos: corpo oliva aberto na frente, três espingardas no suporte, munição embaixo, porta de
        /// grade aberta, teclado. Interativo: tira uma espingarda de verdade (do jogo), mas dispara o alarme do arsenal
        /// (barulho alto que chama os monstros) e acende a luz vermelha.
        /// </summary>
        private bool WeaponsLocker(FacilityKit k, DepthsNode n, int d, float u, bool armed, int seed)
        {
            var f = WallFr(d, u);
            RB(k, olive, f, 0f, 1.1f, 0.02f, 1.8f, 2.2f, 0.04f);
            RB(k, olive, f, -0.88f, 1.1f, 0.3f, 0.04f, 2.2f, 0.6f);
            RB(k, olive, f, 0.88f, 1.1f, 0.3f, 0.04f, 2.2f, 0.6f);
            RB(k, olive, f, 0f, 2.18f, 0.3f, 1.8f, 0.04f, 0.6f);
            RB(k, olive, f, 0f, 0.3f, 0.3f, 1.8f, 0.6f, 0.6f);
            RotCollider(k, f.P(0f, 1.1f, 0.3f), f.Q, V(1.8f, 2.2f, 0.6f));
            RB(k, steel, f, 0f, 0.65f, 0.35f, 1.6f, 0.05f, 0.4f);
            var guns = new GameObject[3];
            for (int i = 0; i < 3; i++)
            {
                float x = -0.5f + i * 0.5f;
                var part = k.Part("LockerGun" + i, Vector3.zero);
                part.RotBox(furnWood, f.P(x, 0.95f, 0.3f), f.Q * Quaternion.Euler(0f, 0f, 4f), V(0.08f, 0.5f, 0.06f));
                part.RotBox(black, f.P(x, 1.5f, 0.3f), f.Q, V(0.07f, 0.6f, 0.06f));
                part.Cylinder(black, f.P(x, 1.75f, 0.3f), f.P(x, 2.05f, 0.3f), 0.02f, 6, caps: true);
                part.Flush("LockerGun" + i);
                guns[i] = part.Root.gameObject;
            }
            for (int i = 0; i < 3; i++)
            {
                RB(k, olive, f, -0.5f + i * 0.45f, 0.75f, 0.35f, 0.3f, 0.16f, 0.22f);
                k.Label("12 GA", f.P(-0.5f + i * 0.45f, 0.75f, 0.462f), f.F, 0.18f, Ink, seed + 2 + i);
            }
            // porta de grade aberta
            var hinge = f.P(0.9f, 1.1f, 0.6f);
            var doorDir = Quaternion.AngleAxis(-100f, Vector3.up) * -f.R;
            k.RotBox(cage, hinge + doorDir * 0.9f, Quaternion.LookRotation(Vector3.Cross(doorDir, Vector3.up)), V(1.8f, 2.1f, 0.03f));
            RB(k, black, f, 0.7f, 1.4f, 0.62f, 0.14f, 0.2f, 0.04f);
            var alarm = k.Part("ArmoryAlarm", Vector3.zero);
            alarm.RotBox(redGlass, f.P(0f, 2.35f, 0.1f), f.Q, V(0.25f, 0.12f, 0.12f));
            alarm.Point(f.P(0f, 2.3f, 0.4f), new Color(1f, 0.15f, 0.1f), 90f, 7f, false);
            alarm.Flush("ArmoryAlarm");
            var alarmGo = alarm.Root.gameObject;
            alarmGo.SetActive(false);
            k.Label("ARMORY", f.P(0f, 2.05f, 0.61f), f.F, 0.8f, Ink, seed);
            k.Label("SIGN-OUT REQUIRED", f.P(0f, 1.92f, 0.61f), f.F, 0.9f, new Color(0.95f, 0.75f, 0.3f), seed + 1);
            if (!armed)
            {
                guns[0].SetActive(false);
                guns[2].SetActive(false);
                return true;
            }
            var front = f.P(0f, 0f, 1.1f);
            var src = DrillFx.Source(k.Root, k.Root.TransformPoint(f.P(0f, 2f, 0.4f)), 40f, false);
            var clip = DrillFx.FirstClip("LungMachineDisconnect", "PowerDown");
            Interactive(k, "Armory", f.P(0f, 1.3f, 0.6f), V(1.6f, 1.6f, 0.8f), 1.5f, 1,
                (v, who) =>
                {
                    if (v != 1)
                    {
                        return null;
                    }
                    HostSpawnShotgun(k.Root.TransformPoint(front));
                    Noise(k, f.P(0f, 1.5f, 0.5f), 45f, 1f);
                    return 0;
                },
                (v, who) =>
                {
                    guns[1].SetActive(false);
                    alarmGo.SetActive(true);
                    PlayAt(src, clip, 1f);
                    if (IsLocal(who))
                    {
                        World.Hints.Tip("ARMORY ALARM", "Unauthorized sign-out. Something heard that.", isWarning: true);
                    }
                },
                v => v == 1 ? "Take shotgun : [E]" : "");
            return true;
        }

        private static void HostSpawnShotgun(Vector3 at)
        {
            var list = StartOfRound.Instance != null && StartOfRound.Instance.allItemsList != null ? StartOfRound.Instance.allItemsList.itemsList : null;
            var item = list?.FirstOrDefault(i => i != null && i.spawnPrefab != null && i.spawnPrefab.GetComponent<ShotgunItem>() != null);
            if (item == null || RoundManager.Instance == null)
            {
                Plugin.Log.LogWarning("Company depths: no shotgun item to spawn in the armory.");
                return;
            }
            var go = UnityEngine.Object.Instantiate(item.spawnPrefab, at + Vector3.up * (item.verticalOffset + 0.3f), Quaternion.identity, RoundManager.Instance.spawnedScrapContainer);
            var g = go.GetComponent<GrabbableObject>();
            g.fallTime = 0f;
            g.hasHitGround = false;
            g.isInFactory = true;
            var net = go.GetComponent<NetworkObject>();
            net.Spawn();
            Items.ScrapValue.HostSet(net, 40);
        }

        /// <summary>
        /// Braço mecânico de teste balístico: base com faixa de risco, torre, braço amarelo e a arma presa na garra.
        /// [E] no botão dispara um tiro de teste para a frente: barulho, e quem estiver na linha leva dano.
        /// </summary>
        private bool RobotArm(FacilityKit k, DepthsNode n, Vector3 c, int face, int seed)
        {
            var f = FloorFr(c, face);
            RS(k, steel, f, 0f, 0.25f, 0f, 1.0f, 0.5f, 1.0f);
            RB(k, hazard, f, 0f, 0.42f, 0.505f, 1.0f, 0.12f, 0.01f);
            k.Cylinder(steel, f.P(0f, 0.5f, 0f), f.P(0f, 0.95f, 0f), 0.36f, 16, caps: true);
            k.Cylinder(yellow, f.P(-0.25f, 1.15f, 0f), f.P(0.25f, 1.15f, 0f), 0.2f, 12, caps: true);
            var elbow = f.P(0f, 2.15f, 0.45f);
            var wrist = f.P(0f, 1.75f, 1.25f);
            k.Beam(yellow, f.P(0f, 1.15f, 0f), elbow, 0.2f);
            k.Cylinder(steel, elbow - f.R * 0.16f, elbow + f.R * 0.16f, 0.15f, 10, caps: true);
            k.Beam(yellow, elbow, wrist, 0.16f);
            k.Cylinder(steel, wrist - f.F * 0.05f, wrist + f.F * 0.12f, 0.12f, 10, caps: true);
            RB(k, steel, f, 0f, 1.75f, 1.38f, 0.24f, 0.26f, 0.12f);
            // a arma na garra
            var muzzle = f.P(0f, 1.62f, 2.05f);
            RB(k, black, f, 0f, 1.62f, 1.6f, 0.08f, 0.14f, 0.5f);
            k.Cylinder(black, f.P(0f, 1.66f, 1.8f), muzzle, 0.025f, 8, caps: true);
            RB(k, black, f, 0f, 1.5f, 1.55f, 0.05f, 0.12f, 0.07f);
            k.Beam(rubber, f.P(0.3f, 0.5f, -0.4f), f.P(0.15f, 1.2f, -0.1f), 0.03f);
            k.Label("BALLISTIC TEST ARM  BTA-1", f.P(0f, 0.25f, 0.506f), f.F, 0.9f, Ink, seed);
            // botão de disparo num pedestal ao lado
            var btn = f.P(-1.0f, 0f, -0.3f);
            k.Cylinder(steel, btn, btn + Vector3.up * 1.0f, 0.05f, 8);
            k.RotBox(steel, btn + Vector3.up * 1.05f, f.Q, V(0.25f, 0.12f, 0.2f));
            k.Cylinder(redGlass, btn + Vector3.up * 1.11f, btn + Vector3.up * 1.14f, 0.06f, 10, caps: true);
            k.Label("TEST FIRE", btn + Vector3.up * 1.05f + f.F * 0.105f, f.F, 0.22f, Ink, seed + 1);
            float lastFire = -10f;
            Interactive(k, "TestArm", btn + Vector3.up * 1.1f, V(0.5f, 0.5f, 0.5f), 0.5f, 0,
                (v, who) =>
                {
                    if (Time.time - lastFire < 1.5f)
                    {
                        return null;
                    }
                    lastFire = Time.time;
                    Noise(k, muzzle, 30f, 0.9f);
                    return v + 1;
                },
                (v, who) =>
                {
                    var wm = k.Root.TransformPoint(muzzle);
                    var wdir = k.Root.TransformDirection(f.F);
                    ModAudio.PlayAt("re4_punisher_shot", wm, 1f, 3f, 60f);
                    var p = LocalPlayer;
                    if (p == null || p.isPlayerDead)
                    {
                        return;
                    }
                    var to = p.gameplayCamera.transform.position - Vector3.up * 0.4f - wm;
                    float along = Vector3.Dot(to, wdir);
                    if (along > 0f && along < 25f && (to - wdir * along).magnitude < 0.7f &&
                        !Physics.Linecast(wm, wm + wdir * along, 1 << kitLayer, QueryTriggerInteraction.Ignore))
                    {
                        p.DamagePlayer(35, causeOfDeath: CauseOfDeath.Gunshots);
                    }
                },
                v => "Test fire : [E]");
            return true;
        }

        // ================================================================== descarte

        /// <summary>
        /// Prensa industrial contra a parede: colunas, mesa com um tambor já esmagado, cabeçote amarelo, pistões e a
        /// placa. [E] no botão vermelho desce a placa: quem estiver em cima da mesa morre esmagado.
        /// </summary>
        private bool IndustrialPress(FacilityKit k, DepthsNode n, int d, float u, Random rng, int seed)
        {
            var f = WallFr(d, u);
            foreach (float x in new[] { -1.45f, 1.45f })
            {
                RS(k, steel, f, x, 2.3f, 1.2f, 0.3f, 4.6f, 2.3f);
            }
            RS(k, steel, f, 0f, 0.45f, 1.2f, 2.6f, 0.9f, 2.1f);
            RB(k, hazard, f, 0f, 0.75f, 2.255f, 2.6f, 0.3f, 0.01f);
            RS(k, yellow, f, 0f, 4.1f, 1.2f, 3.2f, 1.0f, 2.4f);
            k.RotBox(rusty, f.P(0.2f, 1.02f, 1.2f), f.Q * Quaternion.Euler(0f, 30f, 4f), V(1.1f, 0.22f, 0.95f));
            k.Label("COMPACTOR P-2", f.P(0f, 4.2f, 2.41f), f.F, 1.8f, new Color(0.1f, 0.08f, 0.05f), seed);
            k.Label("KEEP HANDS CLEAR", f.P(0f, 3.85f, 2.41f), f.F, 1.6f, new Color(0.1f, 0.08f, 0.05f), seed + 1);
            const float upY = 3.35f, downY = 1.0f;
            var ram = k.Part("PressRam", f.P(0f, upY, 1.2f));
            ram.RotBox(steel, Vector3.zero, f.Q, V(2.5f, 0.2f, 2.0f));
            foreach (float x in new[] { -0.6f, 0.6f })
            {
                ram.Cylinder(steel, f.R * x, f.R * x + Vector3.up * 0.3f, 0.12f, 10);
            }
            ram.Flush("PressRam");
            foreach (float x in new[] { -0.6f, 0.6f })
            {
                k.Cylinder(yellowPipe, f.P(x, 3.6f, 1.2f), f.P(x, 3.0f, 1.2f), 0.2f, 12, caps: true);
            }
            // botão na coluna
            var btn = f.P(1.75f, 1.2f, 2.0f);
            k.RotBox(steel, btn, f.Q, V(0.22f, 0.3f, 0.16f));
            k.Cylinder(redGlass, btn + f.F * 0.08f, btn + f.F * 0.12f, 0.06f, 10, caps: true);
            Puddle(k, f.P(0.3f, 0f, 2.7f), 0.6f, oil, rng);
            var ramT = ram.Root;
            var hiss = DrillFx.Source(k.Root, k.Root.TransformPoint(f.P(0f, 3f, 1.5f)), 24f, false);
            var slam = DrillFx.FirstClip("HangarDoorShut", "MetalDoorShut1", "SteelDoorClose1New");
            var air = DrillFx.FirstClip("ShipDoorOpenPressurize", "VentOpen1");
            var bedMin = f.P(-1.3f, 0.85f, 0.15f);
            var bedMax = f.P(1.3f, 3.2f, 2.25f);
            var lo = Vector3.Min(bedMin, bedMax);
            var hi = Vector3.Max(bedMin, bedMax);
            float busyUntil = 0f;
            Interactive(k, "Press", btn + f.F * 0.3f, V(0.5f, 0.6f, 0.5f), 0.4f, 0,
                (v, who) =>
                {
                    if (Time.time < busyUntil)
                    {
                        return null;
                    }
                    busyUntil = Time.time + 5f;
                    Noise(k, f.P(0f, 2f, 1.2f), 25f, 0.8f);
                    return v + 1;
                },
                (v, who) => StartCoroutine(PressCycle(k, ramT, upY, downY, lo, hi, hiss, air, slam)),
                v => "Run compactor : [E]");
            return true;
        }

        private IEnumerator PressCycle(FacilityKit k, Transform ram, float upY, float downY, Vector3 lo, Vector3 hi, AudioSource a, AudioClip air, AudioClip slam)
        {
            PlayAt(a, air, 0.7f);
            yield return new WaitForSeconds(0.8f);
            var p0 = ram.localPosition;
            for (float t = 0f; t < 1f; t += Time.deltaTime / 0.5f)
            {
                if (ram == null)
                {
                    yield break;
                }
                ram.localPosition = new Vector3(p0.x, Mathf.Lerp(upY, downY, t * t), p0.z);
                yield return null;
            }
            ram.localPosition = new Vector3(p0.x, downY, p0.z);
            PlayAt(a, slam, 1f);
            var p = LocalPlayer;
            if (p != null && !p.isPlayerDead)
            {
                var lp = k.Root.InverseTransformPoint(p.transform.position + Vector3.up * 0.2f);
                if (lp.x > lo.x && lp.x < hi.x && lp.z > lo.z && lp.z < hi.z && lp.y > lo.y - 0.2f && lp.y < hi.y)
                {
                    p.DamagePlayer(100, causeOfDeath: CauseOfDeath.Crushing);
                }
            }
            yield return new WaitForSeconds(1.2f);
            for (float t = 0f; t < 1f; t += Time.deltaTime / 2.2f)
            {
                if (ram == null)
                {
                    yield break;
                }
                ram.localPosition = new Vector3(p0.x, Mathf.Lerp(downY, upY, t), p0.z);
                yield return null;
            }
            ram.localPosition = new Vector3(p0.x, upY, p0.z);
        }

        /// <summary>Tanque de resíduos líquidos deitado em berços: faixa laranja, visor verde, escotilha, cano para o ralo e um vazamento.</summary>
        private bool WasteTank(FacilityKit k, DepthsNode n, Vector3 c, int face, Random rng, int seed)
        {
            var f = FloorFr(c, face);
            foreach (float x in new[] { -1.1f, 1.1f })
            {
                RS(k, steel, f, x, 0.35f, 0f, 0.3f, 0.7f, 1.5f);
            }
            k.Cylinder(rusty, f.P(-1.6f, 1.3f, 0f), f.P(1.6f, 1.3f, 0f), 0.8f, 20, caps: true);
            k.Cylinder(orangeStripe, f.P(0.3f, 1.3f, 0f), f.P(0.7f, 1.3f, 0f), 0.81f, 20);
            RotCollider(k, f.P(0f, 1.05f, 0f), f.Q, V(3.2f, 2.1f, 1.6f));
            RB(k, greenGlow, f, -0.5f, 1.3f, 0.8f, 0.6f, 0.1f, 0.02f);
            k.Cylinder(steel, f.P(-0.6f, 2.05f, 0f), f.P(-0.6f, 2.2f, 0f), 0.25f, 12, caps: true);
            k.Cylinder(steel, f.P(1.2f, 0.6f, 0.3f), f.P(1.2f, 0f, 0.9f), 0.08f, 8);
            Puddle(k, f.P(1.2f, 0f, 1.1f), 0.55f, spill, rng);
            k.Label("LIQUID WASTE  T-3", f.P(-0.6f, 1.75f, 0.69f), (f.F + Vector3.up * 0.6f).normalized, 1.2f, Ink, seed);
            k.Label("BIOHAZARD", f.P(-0.6f, 1.55f, 0.77f), (f.F + Vector3.up * 0.3f).normalized, 0.8f, new Color(1f, 0.5f, 0.2f), seed + 1);
            return true;
        }

        // ================================================================== simulação

        /// <summary>Detalhes da suíte de simulação: alto-falantes embutidos no cenário, painel falso entreaberto com a câmera atrás, e a grade de luz de cena (liga com [E]).</summary>
        private void SimDetails(FacilityKit k, DepthsNode n, float height, int seed)
        {
            int d = simSetSide;
            if (d < 0)
            {
                return;
            }
            const float sv0 = 1.6f, sh = 4.4f, su = 8.2f;
            float v = H(d);
            var inward = Inward(d);
            // alto-falantes embutidos no papel de parede (fundo do cenário)
            foreach (float u in new[] { -2.6f, 2.6f })
            {
                WBox(k, cream, d, u - 0.28f, sh - 0.62f, v - 0.03f, u + 0.28f, sh - 0.3f, v - 0.01f);
                for (int i = 0; i < 5; i++)
                {
                    WBox(k, black, d, u - 0.22f, sh - 0.58f + i * 0.055f, v - 0.035f, u + 0.22f, sh - 0.56f + i * 0.055f, v - 0.03f);
                }
            }
            // painel falso entreaberto: atrás dele, fios e a lente de uma câmera
            WBox(k, black, d, -7.75f, 0.15f, v - 0.02f, -6.85f, 2.1f, v - 0.01f);
            k.Beam(rubber, S(d, -7.5f, 0.2f, v - 0.05f), S(d, -7.2f, 2.0f, v - 0.05f), 0.02f);
            k.Beam(redBody, S(d, -7.1f, 0.3f, v - 0.05f), S(d, -7.4f, 1.9f, v - 0.05f), 0.02f);
            var cam = S(d, -7.3f, 1.55f, v - 0.08f);
            k.Cylinder(steel, cam, cam + inward * 0.12f, 0.06f, 10, caps: true);
            k.Cylinder(obsGlass, cam + inward * 0.12f, cam + inward * 0.13f, 0.04f, 10, caps: true);
            var hinge = S(d, -6.85f, 0.15f, v - 0.03f);
            var dir = Quaternion.AngleAxis(25f, Vector3.up) * (S(d, -7.75f, 0f, 0f) - S(d, -6.85f, 0f, 0f)).normalized;
            k.RotBox(wallpaperMat, hinge + dir * 0.45f + Vector3.up * 0.97f, Quaternion.LookRotation(Vector3.Cross(Vector3.up, dir)), V(0.9f, 1.94f, 0.03f));
            // grade de luz de cena por cima do vidro (do lado de cá), apontada para dentro do cenário
            float rv = sv0 - 0.6f;
            k.Beam(steel, S(d, -su, sh + 0.5f, rv), S(d, su, sh + 0.5f, rv), 0.12f);
            k.Beam(steel, S(d, -su, sh + 0.8f, rv), S(d, su, sh + 0.8f, rv), 0.08f);
            for (float u = -su; u <= su + 0.01f; u += 1.0f)
            {
                k.Beam(steel, S(d, u, sh + 0.5f, rv), S(d, u + 0.5f, sh + 0.8f, rv), 0.03f);
            }
            foreach (float u in new[] { -su, su })
            {
                k.Beam(steel, S(d, u, sh + 0.8f, rv), S(d, u, height, rv), 0.06f);
            }
            var rig = k.Part("SceneLights", Vector3.zero);
            for (int i = 0; i < 5; i++)
            {
                float u = -6f + i * 3f;
                var can = S(d, u, sh + 0.2f, rv);
                var aim = (S(d, u * 0.6f, 0.8f, (sv0 + v) / 2f) - can).normalized;
                k.Beam(steel, S(d, u, sh + 0.5f, rv), can, 0.03f);
                k.Cylinder(black, can - aim * 0.25f, can + aim * 0.15f, 0.16f, 12, caps: true);
                rig.Cylinder(warmGlow, can + aim * 0.15f, can + aim * 0.16f, 0.13f, 12, caps: true);
                if (i % 2 == 0)
                {
                    rig.Spot(can + aim * 0.3f, aim, new Color(1f, 0.9f, 0.75f), 1400f, 12f, 40f, false);
                }
            }
            rig.Flush("SceneLights");
            var rigGo = rig.Root.gameObject;
            rigGo.SetActive(false);
            // painel de controle na lateral de fora do cenário
            var panel = S(d, su + 0.36f, 1.4f, sv0 + 1.2f);
            var pn = AlongU(d);
            k.RotBox(steel, panel, Quaternion.LookRotation(pn), V(0.6f, 0.8f, 0.1f));
            for (int i = 0; i < 4; i++)
            {
                k.RotBox(i == 0 ? redGlass : whitePanel, panel + pn * 0.06f + Vector3.up * (0.2f - i * 0.12f), Quaternion.LookRotation(pn), V(0.4f, 0.06f, 0.02f));
            }
            k.Label("SCENE LIGHTING", panel + pn * 0.06f + Vector3.up * 0.32f, pn, 0.5f, Ink, seed);
            var src = DrillFx.Source(k.Root, k.Root.TransformPoint(panel), 10f, false);
            var clip = DrillFx.FirstClip("BreakerLever1", "LightSwitch");
            Interactive(k, "SceneLights", panel + pn * 0.35f, V(0.7f, 0.9f, 0.7f), 0.3f, 0,
                (val, who) => 1 - val,
                (val, who) =>
                {
                    rigGo.SetActive(val == 1);
                    PlayAt(src, clip, 0.8f);
                },
                val => val == 1 ? "Scene lights off : [E]" : "Scene lights on : [E]");
        }

        // ================================================================== distribuição nas salas

        /// <summary>Peças da lista que faltavam + detalhes de ambiente, em toda sala do mapa feito à mão.</summary>
        private void DetailExtras(FacilityKit k, DepthsNode n, float half, float height, Random rng)
        {
            Physics.SyncTransforms();
            PropMaterials();
            int seed = 3700 + n.Index * 40;
            int placed = 0;
            void Count(bool ok)
            {
                if (ok)
                {
                    placed++;
                }
            }
            var closed = ClosedSides(n);

            // --- ambiente: luz de emergência sobre as portas, eletrocalha, painel de manutenção
            for (int d = 0; d < 4; d++)
            {
                if (n.Open[d] && n.Kind != DepthsKind.Boss)
                {
                    EmergencyLight(k, d, n.DoorU[d], DoorTop + 0.3f, seed + d);
                }
            }
            if (height >= 7f)
            {
                float trayY = height - 0.75f;
                foreach (int d in SidesFor(n))
                {
                    float lim = HU(d) - (n.CutMask != 0 ? n.Cut + 0.5f : 0.3f);
                    if (lim < 3f || !FreeBox(k, S(d, -lim, 0f, H(d) - 0.55f), S(d, lim, 0f, H(d) - 0.08f), trayY - 0.3f, trayY + 0.2f, false))
                    {
                        continue;
                    }
                    CableTray(k, d, -lim, lim, trayY, rng);
                    placed++;
                    break;
                }
            }
            bool panelDone = false;
            Count(PlaceWall(k, n, SidesFor(n), 0.65f, 1.0f, 0.12f, 2.2f, (d, u) =>
            {
                panelDone = MaintenancePanel(k, d, u, seed + 5, interactive: true);
                return panelDone;
            }, start: 3f));

            // --- por sala
            switch (n.Kind)
            {
                case DepthsKind.Junction:
                    Count(PlaceFloor(k, 3.0f, 3.0f, 6.3f, (c, f) => Watchtower(k, n, c, f, seed + 8)));
                    Count(PlaceFloor(k, 3.2f, 3.2f, 2.4f, (c, f) => InterrogationSet(k, n, c, f, height, rng)));
                    Count(PlaceWall(k, n, SidesFor(n), 1.2f, 1.0f, 0.12f, 2.0f, (d, u) => CellBench(k, n, d, u, rng), start: 6f));
                    Count(PlaceWall(k, n, SidesFor(n), 0.9f, 0.6f, 0.12f, 2.4f, (d, u) => RosterBoard(k, n, d, u, "SHIFT ROSTER  CHECKPOINT",
                        "Night shift: 4 guards.  Present at 06:00: 1.  Note: do NOT open the holding cell for anyone who knows your name.", rng), start: -4f));
                    foreach (int d in closed.Take(2))
                    {
                        float c = n.CutMask != 0 ? n.Cut : 0f;
                        MotionSensor(k, d, HU(d) - c - 0.7f, height - 0.8f);
                        MotionSensor(k, d, -HU(d) + c + 0.7f, height - 0.8f);
                    }
                    break;
                case DepthsKind.Lift:
                    Count(PlaceWall(k, n, SidesFor(n), 0.9f, 0.6f, 0.12f, 2.4f, (d, u) => RosterBoard(k, n, d, u, "SHIFT ROSTER  LIFT B",
                        "Freight lift B: 3 descents scheduled.  2 returned.  Ascent log for the 3rd was removed by order of management.", rng), start: 2f));
                    Count(PlaceWall(k, n, SidesFor(n), 0.65f, 1.4f, 0.12f, 2.2f, (d, u) => VendingMachine(k, n, d, H(d), u), start: -2f, claim: false));
                    Count(PlaceWall(k, n, SidesFor(n), 0.8f, 1.2f, 0.12f, 2.2f, (d, u) => CoffeeStation(k, n, d, H(d), u), start: 4f, claim: false));
                    Count(PlaceFloor(k, 0.8f, 0.8f, 1.2f, (c, f) => TrashBin(k, c, rng), claim: false));
                    break;
                case DepthsKind.Cryo:
                    Count(PlaceWall(k, n, SidesFor(n), 0.75f, 1.4f, 0.12f, 2.6f, (d, u) => MedicineCabinet(k, n, d, u, rng), start: 2f));
                    Count(PlaceFloor(k, 0.8f, 0.8f, 1.9f, (c, f) =>
                    {
                        VitalsMonitor(k, c);
                        return true;
                    }));
                    Count(PlaceFloor(k, 1.0f, 1.0f, 2.0f, (c, f) => IvStand(k, c), claim: false));
                    break;
                case DepthsKind.MutationLab:
                    Count(PlaceWall(k, n, SidesFor(n), 0.75f, 1.4f, 0.12f, 2.6f, (d, u) => MedicineCabinet(k, n, d, u, rng), start: -4f));
                    Count(PlaceFloor(k, 2.4f, 3.2f, 2.2f, (c, f) =>
                    {
                        if (!OperatingTable(k, c, f))
                        {
                            return false;
                        }
                        SurgicalLight(k, c, height);
                        var side = Vector3.Cross(Vector3.up, DirVec(f));
                        if (FreeBox(k, c + side * 1.8f - DirVec(f) * 1.6f - V(0.05f, 0f, 0.05f), c + side * 1.9f + DirVec(f) * 1.6f + V(0.05f, 0f, 0.05f), 0.12f, 3.4f, false))
                        {
                            Curtain(k, c + side * 1.85f - DirVec(f) * 1.6f, c + side * 1.85f + DirVec(f) * 1.6f, height);
                        }
                        PlaceFloor(k, 0.7f, 0.7f, 1.9f, (c2, f2) =>
                        {
                            VitalsMonitor(k, c2);
                            return true;
                        }, near: c - side * 1.6f, margin: 0.1f);
                        PlaceFloor(k, 1.0f, 1.0f, 2.0f, (c2, f2) => IvStand(k, c2), near: c - side * 1.4f + DirVec(f) * 1.2f, claim: false, margin: 0.05f);
                        return true;
                    }, claim: false));
                    foreach (int d in closed.Take(1))
                    {
                        MotionSensor(k, d, HU(d) - 0.7f, height - 0.8f);
                    }
                    break;
                case DepthsKind.GravityLab:
                    Count(PlaceFloor(k, 4.6f, 2.0f, 3.9f, (c, f) => MagneticRing(k, n, c, f, seed + 10)));
                    Count(PlaceFloor(k, 2.2f, 2.2f, 2.3f, (c, f) => RetentionFrame(k, n, c, f, seed + 12)));
                    for (int i = 0; i < 2; i++)
                    {
                        int idx = i;
                        Count(PlaceFloor(k, 1.0f, 1.0f, 3.0f, (c, f) => FloatAnchor(k, n, c, idx, rng)));
                    }
                    break;
                case DepthsKind.Vivarium:
                {
                    var mist = new List<GameObject>();
                    foreach (int d in SidesFor(n))
                    {
                        float lim = HU(d) - 1.0f;
                        float y = Mathf.Min(4.6f, height - 1.5f);
                        if (mist.Count >= 2 || !FreeBox(k, S(d, -lim, 0f, H(d) - 0.45f), S(d, lim, 0f, H(d) - 0.08f), y - 0.3f, y + 0.1f, false))
                        {
                            continue;
                        }
                        mist.Add(MistLine(k, d, -lim, lim, y));
                    }
                    Count(PlaceFloor(k, 2.2f, 2.2f, 3.0f, (c, f) => WaterReservoir(k, n, c, f, mist, seed + 14)));
                    foreach (int d in closed.Take(1))
                    {
                        MotionSensor(k, d, -HU(d) + 0.7f, height - 0.8f);
                    }
                    break;
                }
                case DepthsKind.WeaponsRange:
                {
                    bool first = true;
                    Count(PlaceWall(k, n, SidesFor(n), 1.0f, 1.5f, 0.12f, 2.5f, (d, u) =>
                    {
                        bool ok = WeaponsLocker(k, n, d, u, first, seed + 16);
                        first = false;
                        return ok;
                    }, start: 4f));
                    Count(PlaceWall(k, n, SidesFor(n), 1.0f, 1.5f, 0.12f, 2.5f, (d, u) => WeaponsLocker(k, n, d, u, false, seed + 20), start: -4f));
                    Count(PlaceFloor(k, 2.6f, 2.6f, 2.4f, (c, f) => RobotArm(k, n, c, f, seed + 24)));
                    break;
                }
                case DepthsKind.WasteRepository:
                    Count(PlaceWall(k, n, SidesFor(n), 1.75f, 3.4f, 0.12f, 4.7f, (d, u) => IndustrialPress(k, n, d, u, rng, seed + 26)));
                    Count(PlaceFloor(k, 3.6f, 1.8f, 2.3f, (c, f) => WasteTank(k, n, c, f, rng, seed + 28)));
                    foreach (int d in closed.Take(2))
                    {
                        MotionSensor(k, d, HU(d) - (n.CutMask != 0 ? n.Cut : 0f) - 0.7f, height - 0.8f);
                    }
                    break;
                case DepthsKind.ServerCore:
                    Count(PlaceWall(k, n, SidesFor(n), 0.9f, 0.6f, 0.12f, 2.4f, (d, u) => RosterBoard(k, n, d, u, "MAINTENANCE ROSTER  B-17",
                        "Core reboot: weekly.  Last reboot: 41 weeks ago.  Core refused.  Do not answer the terminal if it greets you by name.", rng), start: 3f));
                    foreach (int d in closed.Take(1))
                    {
                        MotionSensor(k, d, HU(d) - 0.7f, height - 0.8f);
                    }
                    break;
                case DepthsKind.DeconHall:
                    Count(PlaceWall(k, n, SidesFor(n), 0.9f, 0.6f, 0.12f, 2.4f, (d, u) => RosterBoard(k, n, d, u, "DECON LOG",
                        "Entries this week: 14.  Full cycle completed: 9.  Skipped rinse: 5.  All 5 reported 'feeling fine'.", rng), start: -15f));
                    break;
                case DepthsKind.SimSuite:
                    SimDetails(k, n, height, seed + 30);
                    break;
                case DepthsKind.EntityHall:
                    Count(PlaceFloor(k, 5.2f, 6.4f, 2.4f, (c, f) => CircularPlatform(k, n, c, f, seed + 32)));
                    foreach (int d in closed.Take(2))
                    {
                        MotionSensor(k, d, HU(d) - (n.CutMask != 0 ? n.Cut : 0f) - 0.7f, height - 0.8f);
                        MotionSensor(k, d, -HU(d) + (n.CutMask != 0 ? n.Cut : 0f) + 0.7f, height - 0.8f);
                    }
                    break;
                case DepthsKind.AcousticLab:
                    Count(PlaceWall(k, n, SidesFor(n), 0.65f, 1.0f, 0.12f, 2.2f, (d, u) => MaintenancePanel(k, d, u, seed + 34, interactive: false), start: -5f));
                    break;
            }
            Plugin.Log.LogInfo($"Company depths: {n.Kind} detail props placed: {placed}{(panelDone ? "" : " (no room for the maintenance panel)")}.");
        }
    }
}

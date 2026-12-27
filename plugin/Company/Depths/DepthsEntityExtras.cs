using UnityEngine;
using Faces = BowserMod.Company.FacilityKit.Faces;
using Random = System.Random;

namespace BowserMod.Company
{
    /// <summary>
    /// Detalhes do salão SEC-07 em volta da janela: a persiana de emergência (desce e sobe devagar pela alavanca no
    /// pedestal; o host decide, todos veem), marcas de ventosa dos tentáculos no vidro, a gosma escorrendo da trinca
    /// até uma poça, remendos de resina, a placa "não bata no vidro" no corrimão, o painel de integridade do vidro, o
    /// registrador de atividade da entidade e o log da sala (leitura).
    /// </summary>
    internal partial class DepthsManager
    {
        private void EntityExtras(FacilityKit k, DepthsNode n, float height, int view, float wu, float wy0, float wy1, Random rng)
        {
            int seed = 2980 + n.Index * 16;
            var ink = new Color(0.1f, 0.08f, 0.04f);
            var inward = Inward(view);
            var along = AlongU(view);
            float vGlass = H(view) - 0.3f;
            var sucker = kit.Plain("SuckerMark", new Color(0.12f, 0.2f, 0.14f));
            var resin = kit.Plain("ResinPatch", new Color(0.55f, 0.4f, 0.12f));

            // --- marcas de ventosa do lado de fora do vidro (entre a sombra e o vidro): duas trilhas curvas
            for (int trail = 0; trail < 2; trail++)
            {
                float u0 = trail == 0 ? -8.5f : 2.0f, y0 = trail == 0 ? 3.0f : 5.5f;
                for (int i = 0; i < 9; i++)
                {
                    float u = u0 + i * 0.75f;
                    float y = y0 + Mathf.Sin(i * 0.55f + trail) * 1.2f + i * 0.25f;
                    float r = 0.16f - i * 0.01f;
                    var c = S(view, u, y, vGlass + 0.03f);
                    for (int s = 0; s < 12; s++)
                    {
                        float a = s * Mathf.PI * 2f / 12f;
                        var p = c + along * (Mathf.Cos(a) * r) + Vector3.up * (Mathf.Sin(a) * r);
                        k.RotBox(sucker, p, Quaternion.LookRotation(inward) * Quaternion.Euler(0f, 0f, a * Mathf.Rad2Deg), V(r * 0.5f, 0.025f, 0.004f));
                    }
                }
            }

            // --- a trinca: gosma escorrendo por dentro até o peitoril, poça além do corrimão, remendos de resina
            var crack = S(view, 6.5f, 4.2f, vGlass - 0.02f);
            k.Box(greenGlow, Vector3.Min(crack - along * 0.04f, crack + along * 0.04f + Vector3.down * (4.2f - wy0)) + inward * 0.0f,
                Vector3.Max(crack - along * 0.04f, crack + along * 0.04f + Vector3.down * (4.2f - wy0)) + inward * 0.004f);
            Puddle(k, S(view, 6.6f, 0f, H(view) - 1.3f), 0.7f, greenGlow, rng);
            foreach (var (du, dy) in new[] { (-0.9f, 0.6f), (0.8f, -0.5f), (0.3f, 1.0f) })
            {
                var p = crack + along * du + Vector3.up * dy;
                k.Cylinder(resin, p, p + inward * 0.02f, 0.14f, 12, caps: true);
            }
            k.Point(S(view, 6.5f, 2.0f, H(view) - 1.2f), new Color(0.45f, 1f, 0.35f), 25f, 4f, false);

            // --- placa no corrimão
            var plate = S(view, 0f, 1.15f, H(view) - 3.48f);
            k.RotBox(hazard, plate, Quaternion.LookRotation(inward), V(1.6f, 0.5f, 0.02f));
            k.Label("DO NOT TAP", plate + inward * 0.012f + Vector3.up * 0.1f, inward, 1.3f, ink, seed);
            k.Label("ON THE GLASS", plate + inward * 0.012f - Vector3.up * 0.12f, inward, 1.3f, ink, seed + 1);

            // --- painel de integridade do vidro (na parede, ao lado da janela)
            float pu = -(wu + 2.6f);
            if (HU(view) > wu + 3.6f)
            {
                var panel = S(view, pu, 3.6f, H(view) - 0.03f);
                k.RotBox(steel, panel + inward * 0.04f, Quaternion.LookRotation(inward), V(1.6f, 1.2f, 0.08f));
                k.RotBox(black, panel + inward * 0.085f, Quaternion.LookRotation(inward), V(1.4f, 0.7f, 0.01f));
                k.Label("GLASS INTEGRITY", panel + inward * 0.09f + Vector3.up * 0.48f, inward, 1.3f, Ink, seed + 2);
                k.Label("63%", panel + inward * 0.091f + Vector3.up * 0.05f, inward, 0.7f, new Color(1f, 0.55f, 0.15f), seed + 3, wear: 0f);
                for (int i = 0; i < 10; i++)
                {
                    var bar = panel + inward * 0.091f - Vector3.up * 0.25f + along * (-0.6f + i * 0.13f);
                    k.RotBox(i < 6 ? amberGlow : black, bar, Quaternion.LookRotation(inward), V(0.1f, 0.12f, 0.004f));
                }
            }

            // --- persiana de emergência: caixa por cima da janela, folha que se desenrola (escala a partir do topo)
            float sv = H(view) - 1.15f, top = wy1 + 0.3f;
            WBox(k, steel, view, -wu - 0.3f, top - 0.2f, sv - 0.45f, wu + 0.3f, top + 0.9f, sv + 0.1f);
            WBox(k, hazard, view, -wu - 0.3f, top - 0.2f, sv - 0.46f, wu + 0.3f, top + 0.05f, sv - 0.45f);
            foreach (float s in new[] { -1f, 1f })
            {
                // trilhos laterais
                WBox(k, steel, view, s * (wu + 0.05f) - 0.12f, 1.4f, sv - 0.12f, s * (wu + 0.05f) + 0.12f, top, sv + 0.1f);
            }
            var sheetRoot = S(view, 0f, top - 0.2f, sv);
            var sheet = k.Part("EmergencyShutter", sheetRoot);
            float len = top - 0.2f - 1.45f;
            for (float y = 0f; y < len; y += 0.3f)
            {
                var a = S(view, -wu, -y - 0.27f, 0f) - S(view, 0f, 0f, 0f);
                var b = S(view, wu, -y, 0f) - S(view, 0f, 0f, 0f) + inward * 0.06f;
                sheet.Box(steel, Vector3.Min(a, b), Vector3.Max(a, b));
            }
            var lip = S(view, -wu, -len - 0.1f, 0f) - S(view, 0f, 0f, 0f);
            var lip2 = S(view, wu, -len, 0f) - S(view, 0f, 0f, 0f) + inward * 0.1f;
            sheet.Box(hazard, Vector3.Min(lip, lip2), Vector3.Max(lip, lip2));
            sheet.Flush("EmergencyShutter");
            var mover = sheet.Root.gameObject.AddComponent<ShutterMover>();
            mover.SetInstant(0f);

            // pedestal com a alavanca, ao lado dos consoles
            var ped = S(view, -7.6f, 0f, H(view) - 7.8f);
            if (Claim(ped - V(0.6f, 0f, 0.6f), ped + V(0.6f, 0f, 0.6f)))
            {
                var f = (view + 2) % 4;
                OBox(k, steel, ped, f, -0.3f, 0f, -0.25f, 0.3f, 1.1f, 0.25f);
                OBox(k, hazard, ped, f, -0.31f, 0.9f, -0.26f, 0.31f, 1.1f, 0.26f);
                OBox(k, black, ped, f, -0.22f, 1.1f, -0.18f, 0.22f, 1.14f, 0.18f);
                k.Label("EMERGENCY SHUTTER", At(ped, f, 0f, 0.6f, 0.255f), DirVec(f), 0.55f, ink, seed + 4);
                OCol(k, ped, f, -0.3f, 0f, -0.25f, 0.3f, 1.1f, 0.25f);
                var lever = k.Part("ShutterLever", ped + Vector3.up * 1.14f);
                lever.Root.localRotation = Quaternion.LookRotation(DirVec(f));
                lever.Box(steel, V(-0.025f, 0f, -0.025f), V(0.025f, 0.45f, 0.025f));
                lever.Box(redGlass, V(-0.06f, 0.42f, -0.06f), V(0.06f, 0.52f, 0.06f));
                lever.Flush("ShutterLever");
                var leverRest = lever.Root.localRotation;
                lever.Root.localRotation = leverRest * Quaternion.Euler(-30f, 0f, 0f);
                var src = DrillFx.Source(k.Root, k.Root.TransformPoint(S(view, 0f, top, sv)), 40f, false);
                var clip = DrillFx.FirstClip("HangarDoorOpening", "GarageDoorSlide1", "GarageDoorMove");
                var click = DrillFx.FirstClip("BreakerLever1", "LightSwitch");
                var leverRoot = lever.Root;
                Interactive(k, "Shutter", ped + Vector3.up * 1.3f, V(0.8f, 0.8f, 0.8f), 0.6f, 0,
                    (v, who) => mover.Moving ? (int?)null : 1 - v,
                    (v, who) =>
                    {
                        mover.Target = v;
                        if (leverRoot != null)
                        {
                            leverRoot.localRotation = leverRest * Quaternion.Euler(v == 1 ? 30f : -30f, 0f, 0f);
                        }
                        PlayAt(src, clip, 0.9f);
                        PlayAt(src, click, 0.6f);
                    },
                    v => v == 0 ? "Lower the shutter : [E]" : "Raise the shutter : [E]");
            }

            // --- registrador de atividade (papel com o traço) no console da direita
            var rec = S(view, 5f + 1.0f, 0.95f * Prop + 0.12f, H(view) - 6.5f - 0.15f);
            k.RotBox(beige, rec + Vector3.up * 0.1f, Quaternion.LookRotation(-inward), V(0.6f, 0.2f, 0.35f));
            var paperStart = rec + Vector3.up * 0.21f - along * 0.25f;
            BoxAB(k, paper, paperStart, paperStart + along * 0.5f + Vector3.up * 0.004f + inward * 0.2f);
            var prev = paperStart + inward * 0.1f + Vector3.up * 0.006f;
            for (int i = 1; i <= 16; i++)
            {
                float amp = i > 10 ? 0.09f : 0.02f;
                var p = paperStart + along * (i * 0.03f) + inward * (0.1f + (i % 2 == 0 ? amp : -amp)) + Vector3.up * 0.006f;
                k.Beam(black, prev, p, 0.004f);
                prev = p;
            }
            k.Label("ENTITY ACTIVITY", rec + Vector3.up * 0.1f - inward * 0.18f, -inward, 0.5f, ink, seed + 5);

            // --- o log da sala, no console do meio
            Readable(k, "EntityLog", S(view, 0f, 1.25f, H(view) - 6.5f), V(1.6f, 0.6f, 0.9f), "Read the SEC-07 log : [E]", "SEC-07 LOG",
                "Day 1: someone tapped the glass.\nDay 2: it tapped back.\nDay 9: it learned the shift schedule. Keep the shutter DOWN during maintenance.");
        }
    }

    /// <summary>Folha da persiana: escala em Y a partir do topo (0 = enrolada, 1 = fechada), devagar e contínuo.</summary>
    internal class ShutterMover : MonoBehaviour
    {
        public float Target;
        private float current;
        public bool Moving => Mathf.Abs(current - Target) > 0.001f;

        public void SetInstant(float v)
        {
            Target = current = v;
            Apply();
        }

        private void Update()
        {
            if (!Moving)
            {
                return;
            }
            current = Mathf.MoveTowards(current, Target, Time.deltaTime * 0.12f);
            Apply();
        }

        private void Apply()
        {
            transform.localScale = new Vector3(1f, Mathf.Max(0.015f, current), 1f);
        }
    }
}

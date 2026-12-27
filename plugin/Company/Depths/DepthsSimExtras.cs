using UnityEngine;
using Random = System.Random;

namespace BowserMod.Company
{
    /// <summary>
    /// Suíte de simulação com mais "vida" (planta da referência 9): dentro do cenário, cabideiro com casaco e chapéu,
    /// porta-guarda-chuva, cantinho de jantar com comida de mentira ("PROP"), calendário com todos os dias riscados,
    /// fotos de família do "SUBJECT 04" e o telefone de disco que dá para atender; do lado de cá, a prancheta com o
    /// log de observação, o quadro com a programação e o gravador de rolo ao lado do console.
    /// </summary>
    internal partial class DepthsManager
    {
        /// <summary>O console do Sim foi feito (a prancheta vai em cima dele).</summary>
        private bool simConsole;

        private void SimExtras(FacilityKit k, DepthsNode n, float half, Random rng)
        {
            int d = simSetSide;
            if (d < 0)
            {
                return;
            }
            const float sv0 = 1.6f, su = 8.2f;
            float v = H(d);
            int ctl = (d + 2) % 4;
            var inward = Inward(d);
            var along = AlongU(d);
            var ink = new Color(0.12f, 0.1f, 0.08f);
            int seed = 2700 + n.Index * 16;
            var white = kit.Plain("PlateWhite", new Color(0.92f, 0.91f, 0.86f));
            var fakeRed = kit.Plain("FakeFoodRed", new Color(0.8f, 0.2f, 0.12f));
            var fakeGreen = kit.Plain("FakeFoodGreen", new Color(0.35f, 0.65f, 0.2f));
            var fakeYellow = kit.Plain("FakeFoodYellow", new Color(0.9f, 0.75f, 0.2f));
            var coat = kit.Plain("CoatBrown", new Color(0.3f, 0.2f, 0.13f));
            var photo = kit.Plain("PhotoBlank", new Color(0.78f, 0.74f, 0.66f));
            var phoneBody = kit.Plain("PhoneBody", new Color(0.55f, 0.12f, 0.08f));
            const float floor = 0.1f;

            // --- cabideiro (casaco e chapéu) e porta-guarda-chuva junto da porta de casa (lado -u)
            var rack = S(d, -su + 0.75f, floor, v - 3.3f);
            k.Cylinder(furnWood, rack, rack + Vector3.up * 1.9f, 0.035f, 8);
            for (int i = 0; i < 3; i++)
            {
                float a = i * Mathf.PI * 2f / 3f;
                var foot = rack + V(Mathf.Cos(a), 0f, Mathf.Sin(a)) * 0.35f;
                k.Beam(furnWood, rack + Vector3.up * 0.25f, foot + Vector3.up * 0.02f, 0.025f);
                k.Beam(furnWood, rack + Vector3.up * 1.75f, rack + Vector3.up * 1.85f + V(Mathf.Cos(a + 1f), 0f, Mathf.Sin(a + 1f)) * 0.22f, 0.02f);
            }
            k.RotBox(coat, rack + Vector3.up * 1.25f + along * 0.12f, Quaternion.LookRotation(along) * Quaternion.Euler(4f, 0f, 0f), V(0.55f, 1.15f, 0.18f));
            k.Cylinder(coat, rack + Vector3.up * 1.88f + along * 0.05f, rack + Vector3.up * 2.02f + along * 0.05f, 0.14f, 12, caps: true);
            k.Cylinder(coat, rack + Vector3.up * 1.87f + along * 0.05f, rack + Vector3.up * 1.89f + along * 0.05f, 0.24f, 14, caps: true);
            k.Collider(rack - V(0.2f, 0f, 0.2f), rack + V(0.2f, 1.9f, 0.2f));
            var stand = S(d, -su + 0.55f, floor, v - 4.1f);
            k.Cylinder(brass, stand, stand + Vector3.up * 0.55f, 0.15f, 12, caps: true);
            k.Beam(black, stand + Vector3.up * 0.3f, stand + Vector3.up * 0.95f + along * 0.08f, 0.025f);
            k.Beam(black, stand + Vector3.up * 0.95f + along * 0.08f, stand + Vector3.up * 0.9f + along * 0.16f, 0.02f);
            // capacho na entrada
            WBox(k, rugMat, d, -su + 0.17f, floor + 0.005f, v - 2.4f, -su + 1.0f, floor + 0.015f, v - 0.8f);

            // --- cantinho de jantar: mesa redonda, duas cadeiras, pratos com comida de mentira
            var table = S(d, -5.8f, floor, sv0 + 3.0f);
            // (a área do cenário inteira já foi reservada pelo LivingSet; os lugares aqui foram escolhidos à mão)
            {
                k.Cylinder(furnWood, table + Vector3.up * 0.74f, table + Vector3.up * 0.78f, 0.6f, 20, caps: true);
                k.Cylinder(furnWood, table, table + Vector3.up * 0.74f, 0.06f, 8);
                k.Cylinder(furnWood, table, table + Vector3.up * 0.04f, 0.3f, 12, caps: true);
                k.Collider(table - V(0.6f, 0f, 0.6f), table + V(0.6f, 0.78f, 0.6f));
                foreach (float s in new[] { -1f, 1f })
                {
                    var chairAt = table + along * (s * 0.95f);
                    Chair(k, chairAt, Quaternion.LookRotation(-along * s).eulerAngles.y);
                    var plate = table + along * (s * 0.32f) + Vector3.up * 0.785f;
                    k.Cylinder(white, plate, plate + Vector3.up * 0.015f, 0.16f, 16, caps: true);
                    k.Box(fakeRed, plate + V(-0.06f, 0.015f, -0.04f), plate + V(0.04f, 0.05f, 0.05f));
                    k.Box(fakeGreen, plate + V(0.04f, 0.015f, -0.06f), plate + V(0.1f, 0.035f, 0.02f));
                    k.Label("PROP", plate + V(0f, 0.052f, 0f), Vector3.up, 0.08f, ink, seed + (s > 0f ? 1 : 0), wear: 0f);
                }
                // fruteira com fruta de plástico (uma etiqueta de preço ainda colada)
                var bowl = table + Vector3.up * 0.785f + inward * 0.25f;
                k.Cylinder(white, bowl, bowl + Vector3.up * 0.08f, 0.15f, 14, caps: true);
                for (int i = 0; i < 4; i++)
                {
                    var f = bowl + V(Mathf.Cos(i * 1.6f) * 0.07f, 0.1f, Mathf.Sin(i * 1.6f) * 0.07f);
                    k.Cylinder(i % 2 == 0 ? fakeRed : fakeYellow, f, f + Vector3.up * 0.07f, 0.04f, 8, caps: true);
                }
                k.Box(white, bowl + V(0.02f, 0.17f, 0.02f), bowl + V(0.05f, 0.172f, 0.04f));
            }

            // --- calendário na parede lateral (-u): todos os dias riscados, o mês ainda é o mesmo
            var cal = S(d, -su + 0.17f, 2.0f, sv0 + 1.4f);
            k.RotBox(white, cal + along * 0.005f, Quaternion.LookRotation(along), V(0.42f, 0.6f, 0.01f));
            k.Label("OCTOBER", cal + along * 0.012f + Vector3.up * 0.22f, along, 0.3f, new Color(0.6f, 0.1f, 0.08f), seed + 2, wear: 0f);
            for (int r = 0; r < 5; r++)
            {
                for (int c = 0; c < 7; c++)
                {
                    var cell = cal + along * 0.012f + Vector3.up * (0.1f - r * 0.075f) + Vector3.Cross(along, Vector3.up) * (-0.15f + c * 0.05f);
                    k.RotBox(fakeRed, cell, Quaternion.LookRotation(along) * Quaternion.Euler(0f, 0f, 45f), V(0.045f, 0.006f, 0.002f));
                    k.RotBox(fakeRed, cell, Quaternion.LookRotation(along) * Quaternion.Euler(0f, 0f, -45f), V(0.045f, 0.006f, 0.002f));
                }
            }

            // --- fotos de família na parede do fundo (os rostos nunca foram impressos)
            float[] us = { 2.4f, 2.95f, 3.45f };
            float[] ys = { 2.15f, 1.8f, 2.35f };
            for (int i = 0; i < 3; i++)
            {
                var fp = S(d, us[i], ys[i], v - 0.03f);
                BoxAB(k, furnWood, fp - along * 0.17f - Vector3.up * 0.21f, fp + along * 0.17f + Vector3.up * 0.21f + inward * 0.025f);
                k.Quad(photo, fp + inward * 0.03f, inward, 0.26f, 0.33f);
                for (int p = 0; p < 1 + i % 2 + 1; p++)
                {
                    var head = fp + inward * 0.032f + along * (-0.06f + p * 0.08f) + Vector3.up * 0.04f;
                    k.Cylinder(black, head - inward * 0.001f, head, 0.03f, 10, caps: true);
                    k.Box(black, head - along * 0.035f - Vector3.up * 0.14f, head + along * 0.035f - Vector3.up * 0.04f + inward * 0.001f);
                }
                k.Label("SUBJECT 04", fp + inward * 0.033f - Vector3.up * 0.13f, inward, 0.16f, ink, seed + 3 + i, wear: 0f);
            }

            // --- telefone de disco na escrivaninha: dá para atender
            var desk = S(d, 5.6f, floor, sv0 + 1.4f);
            var phone = desk + Vector3.up * 0.78f - along * 0.45f;
            k.RotBox(phoneBody, phone + Vector3.up * 0.05f, Quaternion.LookRotation(-inward), V(0.22f, 0.1f, 0.24f));
            k.RotBox(phoneBody, phone + Vector3.up * 0.13f - inward * 0.0f, Quaternion.LookRotation(-inward) * Quaternion.Euler(0f, 90f, 0f), V(0.26f, 0.05f, 0.07f));
            k.Cylinder(white, phone + Vector3.up * 0.1f - inward * 0.07f, phone + Vector3.up * 0.105f - inward * 0.07f, 0.06f, 12, caps: true);
            k.Beam(black, phone + Vector3.up * 0.03f + along * 0.11f, desk + Vector3.up * 0.1f + along * 0.1f + inward * 0.3f, 0.01f);
            Readable(k, "SimPhone", phone + Vector3.up * 0.1f, V(0.6f, 0.5f, 0.6f), "Pick up the phone : [E]", "Telephone",
                "A calm voice: \"You're doing great. Please sit on the sofa at 8 PM, like always.\"\nThe line goes dead.",
                DrillFx.FirstClip("LightSwitch", "ButtonPress"));

            // --- lado de cá: prancheta com o log no console, quadro da programação, gravador de rolo
            float deskH = 0.95f * Prop;
            var board = S(d, 2.4f, deskH + 0.17f, sv0 - 1.45f - 0.05f);
            if (simConsole)
            {
            k.RotBox(brownStripe, board, Quaternion.LookRotation(-inward) * Quaternion.Euler(22f, 0f, 0f), V(0.3f, 0.012f, 0.4f));
            k.RotBox(paper, board + Vector3.up * 0.008f, Quaternion.LookRotation(-inward) * Quaternion.Euler(22f, 0f, 0f), V(0.26f, 0.004f, 0.34f));
            Readable(k, "SimLog", board, V(0.6f, 0.5f, 0.6f), "Read the observation log : [E]", "OBSERVATION LOG S-04",
                "Day 212: Subject watched static for six hours. Laughed at the right moments.\nDay 213: Subject asked who is behind the mirror.\nScenario reset.");
            }
            Whiteboard(k, n, ctl, half, 3.6f, "DAY 213  SCENARIO 7  ORDINARY EVENING", seed + 8);
            var reel = S(d, 4.4f, 0f, sv0 - 1.4f);
            if (Claim(reel - V(0.6f, 0f, 0.6f), reel + V(0.6f, 0f, 0.6f)))
            {
                var f = -inward;
                var r = Vector3.Cross(Vector3.up, f);
                k.RotBox(beige, reel + Vector3.up * 0.65f, Quaternion.LookRotation(f), V(0.7f, 1.3f, 0.5f));
                foreach (float s in new[] { -1f, 1f })
                {
                    var hub = reel + Vector3.up * 1.05f + r * (s * 0.17f) + f * 0.26f;
                    k.Cylinder(black, hub, hub + f * 0.02f, 0.14f, 16, caps: true);
                    k.Cylinder(steel, hub + f * 0.02f, hub + f * 0.03f, 0.035f, 8, caps: true);
                }
                k.Box(black, Vector3.Min(reel + Vector3.up * 0.55f + f * 0.25f - r * 0.25f, reel + Vector3.up * 0.7f + f * 0.27f + r * 0.25f),
                    Vector3.Max(reel + Vector3.up * 0.55f + f * 0.25f - r * 0.25f, reel + Vector3.up * 0.7f + f * 0.27f + r * 0.25f));
                k.Label("REC", reel + Vector3.up * 0.42f + f * 0.255f, f, 0.12f, new Color(0.8f, 0.15f, 0.1f), seed + 9, wear: 0f);
                k.Collider(reel - V(0.35f, 0f, 0.35f), reel + V(0.35f, 1.3f, 0.35f));
            }
        }
    }
}

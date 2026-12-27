using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Faces = BowserMod.Company.FacilityKit.Faces;
using Random = System.Random;

namespace BowserMod.Company
{
    /// <summary>
    /// Depósito W-03 mais cheio: zona de paletes com tambores lacrados (faixas pintadas no chão), fileira de lixeiras
    /// com rótulo, a maca com sacos de corpo "aguardando descarte", talha de corrente por cima da esteira, mangueira no
    /// pilar e ralo no chão, placas de zona nos pilares. A história da B-04 continua: a porta da jaula arrancada e
    /// jogada longe, marcas de garra ao longo do rastro e a prancheta do inventário (leitura).
    /// </summary>
    internal partial class DepthsManager
    {
        /// <summary>Pilares do Waste que foram de fato construídos (as placas de zona só vão neles).</summary>
        private readonly System.Collections.Generic.List<Vector3> wastePiers = new System.Collections.Generic.List<Vector3>();

        private void WasteExtras(FacilityKit k, DepthsNode n, float height, int entry, int vault, int left, int right, Vector3 broken, Vector3 exitP, Random rng)
        {
            int seed = 2950 + n.Index * 16;
            var ink = new Color(0.1f, 0.08f, 0.04f);
            // caminhos livres: das portas até o meio e o rastro da jaula até a saída
            for (int d = 0; d < 4; d++)
            {
                if (n.Open[d])
                {
                    float du = n.DoorU[d];
                    Keep(S(d, du - 1.9f, 0f, 0f), S(d, du + 1.9f, 0f, H(d)));
                }
            }
            for (int i = 0; i < 6; i++)
            {
                var p = Vector3.Lerp(broken, exitP, i / 5f);
                Keep(p - V(0.9f, 0f, 0.9f), p + V(0.9f, 0f, 0.9f));
            }

            // --- a porta da jaula arrancada, jogada no chão a uns metros, torta
            {
                var door = broken + Inward(right) * 2.6f + AlongU(right) * 1.4f;
                var rot = Quaternion.LookRotation(AlongU(right)) * Quaternion.Euler(84f, 18f, 9f);
                var frame = new[] { V(-0.6f, -1.1f, 0f), V(0.6f, -1.1f, 0f), V(0.6f, 1.1f, 0f), V(-0.6f, 1.1f, 0f) };
                var c = door + Vector3.up * 0.18f;
                for (int i = 0; i < 4; i++)
                {
                    k.Beam(steel, c + rot * frame[i], c + rot * frame[(i + 1) % 4], 0.04f);
                }
                for (int i = 0; i < 6; i++)
                {
                    float x = -0.45f + i * 0.18f;
                    // duas barras dobradas para fora (foi puxada por dentro)
                    float bend = i == 2 || i == 3 ? 0.25f : 0f;
                    k.Beam(steel, c + rot * V(x, -1.1f, 0f), c + rot * V(x, 0f, bend), 0.018f);
                    k.Beam(steel, c + rot * V(x, 0f, bend), c + rot * V(x, 1.1f, 0f), 0.018f);
                }
                Puddle(k, door + AlongU(right) * 0.4f, 0.45f, purpleGlow, rng);
            }
            // marcas de garra no chão ao longo do rastro (três riscos paralelos)
            for (int i = 1; i <= 7; i += 2)
            {
                var p = Vector3.Lerp(broken, exitP, i / 8f);
                var dir = (exitP - broken).normalized;
                var side = Vector3.Cross(Vector3.up, dir);
                for (int s = -1; s <= 1; s++)
                {
                    var a = p + side * (s * 0.09f) + Vector3.up * 0.012f;
                    k.RotBox(black, a, Quaternion.LookRotation(dir) * Quaternion.Euler(0f, Rnd(rng, -6f, 6f), 0f), V(0.025f, 0.004f, 0.55f));
                }
            }

            // --- zona de paletes com tambores lacrados
            int pallets = 0;
            for (int i = 0; i < 3; i++)
            {
                if (PlaceFloor(k, 1.6f, 1.6f, 2.0f, (c, f) =>
                    {
                        if (!Pallet(k, c, rng))
                        {
                            return false;
                        }
                        // faixa pintada em volta
                        foreach (var (a, b) in new[] { (V(-1f, 0f, -1f), V(1f, 0f, -0.92f)), (V(-1f, 0f, 0.92f), V(1f, 0f, 1f)), (V(-1f, 0f, -1f), V(-0.92f, 0f, 1f)), (V(0.92f, 0f, -1f), V(1f, 0f, 1f)) })
                        {
                            k.Box(floorYellow, c + a + Vector3.up * 0.004f, c + b + Vector3.up * 0.009f, Faces.PY);
                        }
                        return true;
                    }, margin: 0.5f))
                {
                    pallets++;
                }
            }

            // --- lixeiras com rótulo numa parede
            var bins = new[]
            {
                ("BIOHAZARD", kit.Plain("BinRed", new Color(0.6f, 0.1f, 0.07f))),
                ("SHARPS", kit.Plain("BinYellow", new Color(0.8f, 0.65f, 0.1f))),
                ("ANOMALOUS C", kit.Plain("BinPurple", new Color(0.38f, 0.18f, 0.5f))),
                ("ORGANIC", kit.Plain("BinGreen", new Color(0.2f, 0.42f, 0.18f))),
            };
            bool binsDone = PlaceWall(k, n, new[] { left, vault, right, entry }, 2.6f, 1.2f, 0f, 1.5f, (d, u) =>
            {
                for (int i = 0; i < bins.Length; i++)
                {
                    var c = S(d, u - 1.95f + i * 1.3f, 0f, H(d) - 0.6f);
                    var f = (d + 2) % 4;
                    OBox(k, bins[i].Item2, c, f, -0.5f, 0.12f, -0.4f, 0.5f, 1.15f, 0.4f);
                    OBox(k, black, c, f, -0.52f, 1.15f, -0.42f, 0.52f, 1.22f, 0.44f);
                    OBox(k, black, c, f, -0.45f, 0f, -0.3f, -0.3f, 0.14f, -0.15f);
                    OBox(k, black, c, f, 0.3f, 0f, -0.3f, 0.45f, 0.14f, -0.15f);
                    OBox(k, black, c, f, -0.45f, 0f, 0.15f, -0.3f, 0.14f, 0.3f);
                    OBox(k, black, c, f, 0.3f, 0f, 0.15f, 0.45f, 0.14f, 0.3f);
                    k.Label(bins[i].Item1, At(c, f, 0f, 0.8f, 0.405f), DirVec(f), 0.8f, new Color(0.9f, 0.88f, 0.8f), seed + i);
                    OCol(k, c, f, -0.5f, 0f, -0.4f, 0.5f, 1.22f, 0.4f);
                }
                return true;
            });

            // --- maca com sacos de corpo aguardando descarte (perto do cofre)
            bool bags = PlaceFloor(k, 2.4f, 1.0f, 1.2f, (c, f) =>
            {
                var fw = DirVec(f);
                var r = Vector3.Cross(Vector3.up, fw);
                float yaw = Quaternion.LookRotation(r).eulerAngles.y;
                k.Box(steel, c - r * 1.1f - fw * 0.4f + Vector3.up * 0.6f, c + r * 1.1f + fw * 0.4f + Vector3.up * 0.66f);
                foreach (var (a, b) in new[] { (-1f, -1f), (1f, -1f), (-1f, 1f), (1f, 1f) })
                {
                    var leg = c + r * (a * 1.0f) + fw * (b * 0.33f);
                    k.Box(steel, leg - V(0.02f, 0f, 0.02f), leg + V(0.02f, 0.6f, 0.02f));
                    k.Cylinder(black, leg - r * 0.06f + Vector3.up * 0.06f, leg + r * 0.06f + Vector3.up * 0.06f, 0.06f, 8, caps: true);
                }
                BodyBag(k, c + Vector3.up * 0.66f, yaw);
                var tag = c + r * 1.12f + Vector3.up * 0.5f;
                k.RotBox(paper, tag, Quaternion.LookRotation(r), V(0.12f, 0.18f, 0.005f));
                k.Label("AWAITING DISPOSAL", c + fw * 0.42f + Vector3.up * 0.63f, fw, 0.9f, ink, seed + 10, wear: 0.05f);
                k.Collider(Vector3.Min(c - r * 1.1f - fw * 0.4f, c + r * 1.1f + fw * 0.4f), Vector3.Max(c - r * 1.1f - fw * 0.4f, c + r * 1.1f + fw * 0.4f) + Vector3.up * 0.9f);
                return true;
            }, near: S(vault, 5.5f, 0f, H(vault) - 3f));

            // --- talha de corrente por cima da esteira (trilho no teto, carrinho, corrente com gancho)
            {
                var a = S(vault, 0f, height - 0.6f, H(vault) - 3.5f);
                var b = S(vault, 0f, height - 0.6f, H(vault) - 11f);
                k.Box(steel, Vector3.Min(a, b) - V(0.12f, 0.1f, 0.12f), Vector3.Max(a, b) + V(0.12f, 0.1f, 0.12f));
                for (float t = 0f; t <= 1.01f; t += 0.25f)
                {
                    var p = Vector3.Lerp(a, b, t);
                    k.Box(steel, p + V(-0.03f, 0.1f, -0.03f), V(p.x + 0.03f, height, p.z + 0.03f));
                }
                var trolley = Vector3.Lerp(a, b, 0.55f);
                k.Box(yellow, trolley - V(0.25f, 0.3f, 0.25f), trolley + V(0.25f, -0.1f, 0.25f));
                HangingChain(k, trolley - Vector3.up * 0.3f, height - 3.6f);
            }

            // --- mangueira num pilar e o ralo no meio
            if (wastePiers.Contains(V(-5.5f, 0f, -5.5f)))
            {
                HoseCoil(k, V(-4.5f, 0f, -4.6f), rusty);
            }
            k.Box(black, V(-0.45f, 0.004f, -0.45f), V(0.45f, 0.008f, 0.45f), Faces.PY);
            for (int i = 0; i < 6; i++)
            {
                k.Box(steel, V(-0.42f + i * 0.165f, 0.008f, -0.42f), V(-0.38f + i * 0.165f, 0.012f, 0.42f), Faces.PY);
            }
            // placas de zona nos pilares (na face virada para o meio)
            string[] zones = { "ZONE A", "ZONE B", "ZONE C", "ZONE D" };
            var piers = new[] { V(-5.5f, 0f, -5.5f), V(5.5f, 0f, -5.5f), V(-5.5f, 0f, 5.5f), V(5.5f, 0f, 5.5f) };
            for (int i = 0; i < 4; i++)
            {
                // só nos pilares que foram construídos (se um não coube, a placa ficava flutuando no ar)
                if (!wastePiers.Contains(piers[i]))
                {
                    continue;
                }
                var toC = -piers[i];
                var fc = Mathf.Abs(toC.x) > Mathf.Abs(toC.z) ? V(Mathf.Sign(toC.x), 0f, 0f) : V(0f, 0f, Mathf.Sign(toC.z));
                var face = piers[i] + fc * 0.42f + Vector3.up * 2.4f;
                k.Box(yellow, face - V(Mathf.Abs(fc.z) * 0.38f, 0.22f, Mathf.Abs(fc.x) * 0.38f), face + V(Mathf.Abs(fc.z) * 0.38f, 0.22f, Mathf.Abs(fc.x) * 0.38f) + fc * 0.01f);
                k.Label(zones[i], face + fc * 0.015f, fc, 0.65f, ink, seed + 20 + i);
            }

            // --- prancheta do inventário no terminal de arquivo
            var desk = S(left, 2.5f, 0f, H(left) - 0.8f);
            var clip = desk + Vector3.up * 1.03f - AlongU(left) * 0.75f;
            k.RotBox(brownStripe, clip, Quaternion.LookRotation(Inward(left)), V(0.3f, 0.012f, 0.4f));
            k.RotBox(paper, clip + Vector3.up * 0.008f, Quaternion.LookRotation(Inward(left)), V(0.26f, 0.004f, 0.34f));
            Readable(k, "WasteInventory", clip, V(0.6f, 0.5f, 0.6f), "Read the inventory : [E]", "W-03 INVENTORY",
                "A-17: sealed. A-22: sealed.\nB-04: non-biological, mimetic. Feeds on noise.\nStatus: MISSING. Do not report to the crew.");
            Plugin.Log.LogInfo($"Company depths: WasteRepository extras: {pallets} pallets, bins {binsDone}, body bags {bags}");
        }
    }
}

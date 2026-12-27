using UnityEngine;
using Faces = BowserMod.Company.FacilityKit.Faces;
using Random = System.Random;

namespace BowserMod.Company
{
    /// <summary>
    /// Corredores de serviço: estreitos (4,4 m) e baixos (5,2 m), concreto e chapa, canos e calha de cabos no teto,
    /// luminárias de gaiola. Retos ou em Z (dois trechos na direção do corredor ligados por um trecho de lado, com
    /// juntas quadradas nas curvas) quando as portas das duas salas não estão alinhadas.
    /// </summary>
    internal partial class DepthsManager
    {
        private const float SvcHalf = DepthsLayout.NarrowHalf, SvcTop = 5.2f;

        /// <summary>Corredor da aresta e em A (estreito reto, ou em Z). Quadro: x = lateral (+u da parede de A), z = de A para B.</summary>
        private void BuildServiceCorridor(DepthsEdge e, float start, float length, Random rng)
        {
            var dir = DirVec(e.Dir);
            var right = Vector3.Cross(Vector3.up, dir);
            var origin = NodeLocal(e.A) + dir * start;
            Vector3 P(float x, float z) => origin + right * x + dir * z;
            string name = $"Service{e.A.Sector}{e.B.Sector}";
            if (!e.Bent)
            {
                ServiceSegment(P(e.WA, 0f), dir, length, name, rng);
                return;
            }
            const float w = SvcHalf * 2f;
            float a = Mathf.Max(2f, (length - w) / 2f);
            float s = Mathf.Sign(e.WB - e.WA);
            ServiceSegment(P(e.WA, 0f), dir, a, name + ".1", rng);
            ServiceJoint(P(e.WA, a + SvcHalf), dir, -dir, right * s, name + ".J1");
            float cross = Mathf.Abs(e.WB - e.WA) - w;
            if (cross > 0.05f)
            {
                ServiceSegment(P(e.WA + s * SvcHalf, a + SvcHalf), right * s, cross, name + ".2", rng);
            }
            ServiceJoint(P(e.WB, a + SvcHalf), dir, -right * s, dir, name + ".J2");
            ServiceSegment(P(e.WB, a + w), dir, length - a - w, name + ".3", rng);
        }

        /// <summary>Um trecho reto do corredor de serviço começando em <paramref name="at"/> (meio do piso) na direção <paramref name="fwd"/>.</summary>
        private void ServiceSegment(Vector3 at, Vector3 fwd, float len, string name, Random rng)
        {
            if (len < 0.2f)
            {
                return;
            }
            var k = Begin(name, at, Quaternion.LookRotation(fwd));
            keepClear.Clear();
            Floor(k, -SvcHalf, SvcHalf, 0f, len);
            k.Box(subfloor, V(-SvcHalf, -0.3f, 0f), V(-SvcHalf + 0.5f, 0.004f, len), Faces.PY);
            k.Box(subfloor, V(SvcHalf - 0.5f, -0.3f, 0f), V(SvcHalf, 0.004f, len), Faces.PY);
            foreach (float s in new[] { -1f, 1f })
            {
                float xa = s > 0f ? SvcHalf : -SvcHalf - Wall;
                k.Solid(concrete, V(xa, -0.3f, 0f), V(xa + Wall, SvcTop + Wall, len));
                // rodapé de chapa e faixa de perigo baixa
                k.Box(crate, V(s * (SvcHalf - 0.02f), 0f, 0f), V(s * SvcHalf, 1.1f, len));
                k.Box(hazard, V(s * (SvcHalf - 0.025f), 1.1f, 0f), V(s * (SvcHalf - 0.02f), 1.22f, len));
            }
            k.Solid(darkConcrete, V(-SvcHalf - Wall, SvcTop, 0f), V(SvcHalf + Wall, SvcTop + Wall, len));
            // canos e calha no teto
            k.Cylinder(rusty, V(-1.4f, SvcTop - 0.45f, 0f), V(-1.4f, SvcTop - 0.45f, len), 0.2f, 12);
            k.Cylinder(yellowPipe, V(-0.9f, SvcTop - 0.35f, 0f), V(-0.9f, SvcTop - 0.35f, len), 0.12f, 10);
            k.Box(steel, V(0.9f, SvcTop - 0.5f, 0f), V(1.7f, SvcTop - 0.46f, len));
            for (int c = 0; c < 3; c++)
            {
                k.Cylinder(rubber, V(1.05f + c * 0.25f, SvcTop - 0.42f, 0f), V(1.05f + c * 0.25f, SvcTop - 0.42f, len), 0.035f, 6);
            }
            // luminárias de gaiola a cada ~5 m, lâmpada vermelha de vez em quando, coisas nas paredes
            int lamps = Mathf.Max(1, Mathf.RoundToInt(len / 5f));
            for (int i = 0; i < lamps; i++)
            {
                float z = (i + 0.5f) * len / lamps;
                k.Box(steel, V(-0.25f, SvcTop - 0.08f, z - 0.25f), V(0.25f, SvcTop, z + 0.25f));
                k.Box(tube, V(-0.12f, SvcTop - 0.2f, z - 0.12f), V(0.12f, SvcTop - 0.08f, z + 0.12f));
                k.Box(cage, V(-0.15f, SvcTop - 0.23f, z - 0.15f), V(0.15f, SvcTop - 0.21f, z + 0.15f));
                k.Spot(V(0f, SvcTop - 0.3f, z), Vector3.down, Cold, 520f, 9f, 150f, false);
                if (i % 2 == 1)
                {
                    RedLamp(k, V(SvcHalf, 3.2f, z), Vector3.left);
                }
                double r = rng.NextDouble();
                float side = rng.NextDouble() < 0.5 ? -1f : 1f;
                if (r < 0.25)
                {
                    // válvula e cano descendo
                    k.Cylinder(rusty, V(side * (SvcHalf - 0.25f), 0f, z + 1.2f), V(side * (SvcHalf - 0.25f), SvcTop, z + 1.2f), 0.12f, 10);
                    k.Cylinder(redBody, V(side * (SvcHalf - 0.42f), 1.5f, z + 1.2f), V(side * (SvcHalf - 0.48f), 1.5f, z + 1.2f), 0.16f, 12, caps: true);
                }
                else if (r < 0.45)
                {
                    // caixa elétrica
                    k.Box(steel, V(side * (SvcHalf - 0.25f), 1.3f, z + 1.0f), V(side * SvcHalf, 2.1f, z + 1.6f));
                    k.Box(ledRed, V(side * (SvcHalf - 0.255f), 1.95f, z + 1.1f), V(side * (SvcHalf - 0.25f), 2.0f, z + 1.15f));
                }
                else if (r < 0.6)
                {
                    // extintor
                    k.Cylinder(redBody, V(side * (SvcHalf - 0.15f), 0.9f, z - 1.2f), V(side * (SvcHalf - 0.15f), 1.5f, z - 1.2f), 0.11f, 12, caps: true);
                }
            }
            k.Point(V(0f, SvcTop - 1.2f, len / 2f), Cold, 140f, Mathf.Max(8f, len * 0.7f), false);
            End(k, name, len / 2f + 3f, V(0f, 2.5f, len / 2f));
        }

        /// <summary>Junta quadrada da curva: aberta para <paramref name="openA"/> e <paramref name="openB"/>, paredes nos outros lados.</summary>
        private void ServiceJoint(Vector3 center, Vector3 along, Vector3 openA, Vector3 openB, string name)
        {
            var k = Begin(name, center, Quaternion.LookRotation(along));
            keepClear.Clear();
            Floor(k, -SvcHalf, SvcHalf, -SvcHalf, SvcHalf);
            k.Solid(darkConcrete, V(-SvcHalf - Wall, SvcTop, -SvcHalf - Wall), V(SvcHalf + Wall, SvcTop + Wall, SvcHalf + Wall));
            var invRot = Quaternion.Inverse(Quaternion.LookRotation(along));
            var la = invRot * openA;
            var lb = invRot * openB;
            for (int d = 0; d < 4; d++)
            {
                var dv = DirVec(d);
                if (Vector3.Dot(dv, la) > 0.7f || Vector3.Dot(dv, lb) > 0.7f)
                {
                    continue;
                }
                k.Solid(concrete, S(d, -SvcHalf - Wall, -0.3f, SvcHalf), S(d, SvcHalf + Wall, SvcTop + Wall, SvcHalf + Wall));
                k.Box(crate, S(d, -SvcHalf, 0f, SvcHalf - 0.02f), S(d, SvcHalf, 1.1f, SvcHalf));
                k.Box(hazard, S(d, -SvcHalf, 1.1f, SvcHalf - 0.025f), S(d, SvcHalf, 1.22f, SvcHalf - 0.02f));
            }
            // pilar e espelho de curva no canto de fora, luminária
            k.Box(tube, V(-0.15f, SvcTop - 0.2f, -0.15f), V(0.15f, SvcTop - 0.08f, 0.15f));
            k.Spot(V(0f, SvcTop - 0.3f, 0f), Vector3.down, Cold, 450f, 8f, 150f, false);
            // espelho convexo no canto de fora, virado para a curva
            var toIn = (la + lb).normalized;
            var corner = -toIn * (SvcHalf - 0.3f) * 1.41f + Vector3.up * 3.5f;
            k.Cylinder(steel, corner, corner + toIn * 0.06f, 0.36f, 16, caps: true);
            k.Cylinder(obsGlass, corner + toIn * 0.06f, corner + toIn * 0.08f, 0.31f, 16, caps: true);
            End(k, name, SvcHalf * 2f, V(0f, 2.5f, 0f));
        }
    }
}

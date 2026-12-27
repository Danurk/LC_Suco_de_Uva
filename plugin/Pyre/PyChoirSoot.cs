using UnityEngine;
using UnityEngine.Rendering;

namespace BowserMod.Pyre
{
    /// <summary>The black soot that comes off The Choir's hair and hangs in the air behind it. Sixty puffs in one mesh, each copy by itself.</summary>
    internal sealed partial class PyChoir
    {
        private const int Puffs = 60;

        private struct Bit
        {
            public Vector3 At, Go;
            public float Age, Life, Size, Seed, Turn;
        }

        private readonly Bit[] bits = new Bit[Puffs];
        private readonly Vector3[] corners = new Vector3[Puffs * 4];
        private readonly Color[] tints = new Color[Puffs * 4];
        private Mesh sootMesh;
        private Renderer sootDraw;
        private float sootIn;
        private int sootNext;

        private void Soot(Transform on)
        {
            if (on == null)
            {
                return;
            }
            var uv = new Vector2[Puffs * 4];
            var tri = new int[Puffs * 6];
            for (int i = 0; i < Puffs; i++)
            {
                for (int j = 0; j < 4; j++)
                {
                    uv[i * 4 + j] = new Vector2(j == 1 || j == 2 ? 1f : 0f, j > 1 ? 1f : 0f);
                }
                new[] { 0, 1, 2, 0, 2, 3 }.CopyTo(tri, i * 6);
                for (int j = 0; j < 6; j++)
                {
                    tri[i * 6 + j] += i * 4;
                }
            }
            sootMesh = new Mesh { name = "ChoirSoot" };
            sootMesh.MarkDynamic();
            sootMesh.vertices = corners;
            sootMesh.colors = tints;
            sootMesh.uv = uv;
            sootMesh.triangles = tri;
            sootMesh.bounds = new Bounds(Vector3.zero, Vector3.one * 2000f);
            on.position = Vector3.zero;
            on.GetComponent<MeshFilter>().sharedMesh = sootMesh;
            sootDraw = on.GetComponent<MeshRenderer>();
            sootDraw.shadowCastingMode = ShadowCastingMode.Off;
            on.gameObject.SetActive(true);
            sootDraw.enabled = false;
        }

        private void Puff(Vector3 where, int count, float size)
        {
            for (int i = 0; i < count; i++)
            {
                ref var b = ref bits[sootNext = (sootNext + 1) % Puffs];
                b.At = where + Random.insideUnitSphere * 0.7f;
                b.Go = Random.insideUnitSphere * 1.1f + Vector3.up * 0.5f;
                b.Age = 0f;
                b.Life = Random.Range(1.4f, 2.6f);
                b.Size = size * Random.Range(0.8f, 1.5f);
                b.Seed = Random.value;
                b.Turn = Random.Range(-0.4f, 0.4f);
            }
        }

        private void Smoke(float dt, bool inside, Vector3 cam)
        {
            if (sootDraw == null)
            {
                return;
            }
            bool show = !inside && (chest - cam).sqrMagnitude < 110f * 110f;
            sootDraw.enabled = show;
            if (!show)
            {
                return;
            }
            float every = state == Is.Rising ? 0.035f : state == Is.Sleep ? 0.22f : Mathf.Lerp(0.13f, 0.05f, speed / 5f);
            for (sootIn -= dt; sootIn <= 0f; sootIn += every)
            {
                int s = Random.Range(0, PyChoirRig.Spine);
                var p = ground[s] + Vector3.up * (PyChoirRig.High[s] * Random.Range(0.2f, 1.5f) + sunk) + Random.insideUnitSphere * PyChoirRig.Thick[s] * 0.8f;
                Puff(p, 1, state == Is.Rising ? 2.4f : 1.5f);
                bits[sootNext].Life *= 1.5f;
            }
            for (int i = 0; i < Puffs; i++)
            {
                ref var b = ref bits[i];
                b.Age += dt;
                float t = b.Life > 0f ? b.Age / b.Life : 1f;
                int v = i * 4;
                if (t >= 1f)
                {
                    corners[v] = corners[v + 1] = corners[v + 2] = corners[v + 3] = Vector3.zero;
                    continue;
                }
                b.Go = Vector3.Lerp(b.Go, new Vector3(0.35f, 0.45f, 0.1f), dt * 0.9f);
                b.At += b.Go * dt;
                var n = (b.At - cam).normalized;
                var x = Vector3.Cross(Vector3.up, n).normalized;
                var y = Vector3.Cross(n, x);
                float a = b.Turn * t * 4f + b.Seed * 6.28f, r = b.Size * (0.55f + 0.75f * t);
                var e = (x * Mathf.Cos(a) + y * Mathf.Sin(a)) * r;
                var f = (y * Mathf.Cos(a) - x * Mathf.Sin(a)) * r;
                corners[v] = b.At - e - f;
                corners[v + 1] = b.At + e - f;
                corners[v + 2] = b.At + e + f;
                corners[v + 3] = b.At - e + f;
                var c = new Color(Mathf.Clamp01(t * 6f) * (1f - t) * 0.46f, b.Seed, 0.35f, 1f);
                tints[v] = tints[v + 1] = tints[v + 2] = tints[v + 3] = c;
            }
            sootMesh.vertices = corners;
            sootMesh.colors = tints;
        }
    }
}

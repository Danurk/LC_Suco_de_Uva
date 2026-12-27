using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;

namespace BowserMod.Pyre
{
    /// <summary>
    /// The body of the Multitude: living flesh from wall to wall and from the floor to the ceiling. It has no bones and no fixed size: its outline is
    /// whatever the room is where it stands (Slice), and it always comes out of the rim of the room and closes towards the middle. What stays open
    /// there is its mouth. Eyes, teeth, stalks and those who are half in it are put on by their numbers. The doors that shut are the same thing, small.
    /// +z is where it goes, x 0 and y 0 are the point it walks along. Shared with the Unity project (tools/unity.sh), which takes the pictures.
    /// </summary>
    public sealed class PyFlesh
    {
        /// <summary>The single parts that are put on it, in this order.</summary>
        public enum Part { Eye, Lid, Rib, Tooth, Petal, Figure0, Figure1, Figure2, Figure3, Figure4, Count }

        /// <summary>The room at one place: how far to both sides, and floor and ceiling at K places from left to right.</summary>
        public sealed class Slice
        {
            public const int K = 17;
            public float l = 1.6f, r = 1.6f;
            public readonly float[] lo = new float[K], hi = new float[K];

            public float Lo(float x) => At(lo, x);

            public float Hi(float x) => At(hi, x);

            private float At(float[] a, float x)
            {
                float t = Mathf.Clamp01((x + l) / Mathf.Max(l + r, 0.1f)) * (K - 1);
                int i = Mathf.Min((int)t, K - 2);
                return Mathf.Lerp(a[i], a[i + 1], t - i);
            }

            /// <summary>A door with a round top.</summary>
            public static Slice Arch(float half, float high)
            {
                var s = Box(half, half, 0f, high);
                const float Round = 1.7f;
                for (int i = 0; i < K; i++)
                {
                    float x = Mathf.Max(0f, Mathf.Abs(i / (K - 1f) * 2f - 1f) * half - (half - Round));
                    s.hi[i] = high - Round + Mathf.Sqrt(Mathf.Max(0.05f, Round * Round - x * x));
                }
                return s;
            }

            public static Slice Box(float l, float r, float lo, float hi)
            {
                var s = new Slice { l = l, r = r };
                for (int i = 0; i < K; i++)
                {
                    s.lo[i] = lo;
                    s.hi[i] = hi;
                }
                return s;
            }
        }

        public interface ITake
        {
            void Take(Part part, Matrix4x4 m);
        }

        private struct Eye
        {
            public float x, y, r, open;
        }

        private const int MostEyes = 34, Segments = 13, Round = 7;

        public readonly Mesh Body, Ropes;

        /// <summary>The biting ends of the stalks as they are now, in its own coordinates, and how many.</summary>
        public readonly Vector3[] Heads;
        public int HeadCount { get; private set; }

        /// <summary>Middle, half width and half height of the mouth.</summary>
        public float MouthX { get; private set; }
        public float MouthY { get; private set; }
        public float MouthW { get; private set; }
        public float MouthH { get; private set; }

        private readonly int around, front, throat, back, rings;
        private readonly Vector3[] v, n, ropeV, ropeN;
        private readonly Vector4[] tan, ropeT;
        private readonly Vector2[] uv, ropeU;
        private readonly Vector2[] rimA, rimB, lip;
        private readonly Eye[] eyes = new Eye[MostEyes];
        private int eyeCount;
        private bool small;

        // of this lay-out
        private Slice f;
        private float zf, zb, zm, walkedNow, timeNow, heaveNow, grownNow, wild, lipBig;

        // ------------------------------------------------------------------ noise that repeats, from a table: folds, not hills

        private const int Size = 128;
        private static float[] table;

        private static float Noise(float x, float y)
        {
            x = (x - Mathf.Floor(x)) * Size;
            y = (y - Mathf.Floor(y)) * Size;
            int i = (int)x & (Size - 1), j = (int)y & (Size - 1), i1 = (i + 1) & (Size - 1), j1 = (j + 1) & (Size - 1);
            float a = x - (int)x, b = y - (int)y;
            float p = table[j * Size + i], q = table[j * Size + i1], s = table[j1 * Size + i], t = table[j1 * Size + i1];
            return (p + (q - p) * a) * (1f - b) + (s + (t - s) * a) * b;
        }

        private static void Make()
        {
            var t = new float[Size * Size];
            var r = new System.Random(1326);
            float most = 0f;
            for (int w = 0; w < 22; w++)
            {
                int a = r.Next(-6, 7), b = r.Next(-6, 7);
                if (a * a + b * b < 3 || a * a + b * b > 40)
                {
                    w--;
                    continue;
                }
                float shift = (float)r.NextDouble() * 6.283f, high = 1f / Mathf.Sqrt(a * a + b * b);
                for (int j = 0; j < Size; j++)
                {
                    for (int i = 0; i < Size; i++)
                    {
                        t[j * Size + i] += high * Mathf.Sin((a * i + b * j) * 6.2831853f / Size + shift);
                    }
                }
            }
            for (int i = 0; i < t.Length; i++)
            {
                most = Mathf.Max(most, Mathf.Abs(t[i]));
            }
            for (int i = 0; i < t.Length; i++)
            {
                t[i] = Mathf.Clamp(t[i] / most * 1.5f, -1f, 1f);
            }
            table = t;
        }

        private static float Dice(int a, int b, int c)
        {
            unchecked
            {
                uint h = (uint)(a * 73856093) ^ (uint)(b * 19349663) ^ (uint)(c * 83492791);
                h = (h ^ (h >> 13)) * 1274126177u;
                return ((h ^ (h >> 16)) & 0xFFFF) / 65536f;
            }
        }

        private static float Soft(float a, float b, float x)
        {
            x = Mathf.Clamp01((x - a) / (b - a));
            return x * x * (3f - 2f * x);
        }

        // ------------------------------------------------------------------ the mesh: a ring that is closed in itself, with the mouth as its hole

        public PyFlesh(int around, int front, int throat, int back, int stalks)
        {
            if (table == null)
            {
                Make();
            }
            this.around = around;
            this.front = front;
            this.throat = throat;
            this.back = back;
            rings = front + throat + back;
            v = new Vector3[around * rings];
            n = new Vector3[v.Length];
            tan = new Vector4[v.Length];
            uv = new Vector2[v.Length];
            rimA = new Vector2[around];
            rimB = new Vector2[around];
            lip = new Vector2[around];
            Heads = new Vector3[stalks];
            Body = new Mesh { name = "Py.Flesh", indexFormat = IndexFormat.UInt16 };
            Body.MarkDynamic();
            Body.vertices = v;
            Body.subMeshCount = 2;
            var skin = new int[around * (rings - throat) * 6];
            var gum = new int[around * throat * 6];
            int a = 0, b = 0;
            for (int k = 0; k < rings; k++)
            {
                bool deep = k >= front + 1 && k < front + throat + 1;
                for (int i = 0; i < around; i++)
                {
                    int i1 = (i + 1) % around, k1 = (k + 1) % rings;
                    int p = k * around + i, q = k * around + i1, s = k1 * around + i, t = k1 * around + i1;
                    if (deep)
                    {
                        gum[b++] = p; gum[b++] = q; gum[b++] = s; gum[b++] = q; gum[b++] = t; gum[b++] = s;
                    }
                    else
                    {
                        skin[a++] = p; skin[a++] = q; skin[a++] = s; skin[a++] = q; skin[a++] = t; skin[a++] = s;
                    }
                }
            }
            Body.SetTriangles(skin, 0, false);
            Body.SetTriangles(gum, 1, false);
            if (stalks <= 0)
            {
                return;
            }
            ropeV = new Vector3[stalks * Segments * Round];
            ropeN = new Vector3[ropeV.Length];
            ropeT = new Vector4[ropeV.Length];
            ropeU = new Vector2[ropeV.Length];
            var ix = new int[stalks * (Segments - 1) * Round * 6];
            a = 0;
            for (int s = 0; s < stalks; s++)
            {
                for (int k = 0; k < Segments - 1; k++)
                {
                    for (int i = 0; i < Round; i++)
                    {
                        int o = (s * Segments + k) * Round, p = o + i, q = o + (i + 1) % Round;
                        ix[a++] = p; ix[a++] = q; ix[a++] = p + Round; ix[a++] = q; ix[a++] = q + Round; ix[a++] = p + Round;
                    }
                }
            }
            Ropes = new Mesh { name = "Py.Stalks" };
            Ropes.MarkDynamic();
            Ropes.vertices = ropeV;
            Ropes.SetTriangles(ix, 0, false);
        }

        // ------------------------------------------------------------------ made beside the game, not in its way

        private Task work;
        private bool fresh;

        /// <summary>Lay, on another core. Nothing it was given may change before Settle.</summary>
        public void Begin(Slice a, Slice b, float from, float to, float grown, float time, float walked, float heave, float open, Vector3 heart, bool door, ITake put)
        {
            Settle();
            work = Task.Run(() => Work(a, b, from, to, grown, time, walked, heave, open, heart, door, put));
        }

        /// <summary>Waits for what was begun (as a rule it is long done) and hands it to the graphics card.</summary>
        public void Settle()
        {
            if (work != null)
            {
                var w = work;
                work = null;
                w.Wait();
                fresh = true;
            }
            if (fresh)
            {
                fresh = false;
                Upload();
            }
        }

        public void Lay(Slice a, Slice b, float from, float to, float grown, float time, float walked, float heave, float open, Vector3 heart, bool door, ITake put)
        {
            Settle();
            Work(a, b, from, to, grown, time, walked, heave, open, heart, door, put);
            Upload();
        }

        private void Upload()
        {
            Body.vertices = v;
            Body.normals = n;
            Body.tangents = tan;
            Body.uv = uv;
            Body.bounds = bounds;
            if (Ropes != null && HeadCount > 0)
            {
                Ropes.vertices = ropeV;
                Ropes.normals = ropeN;
                Ropes.tangents = ropeT;
                Ropes.uv = ropeU;
                Ropes.bounds = bounds;
            }
        }

        private Bounds bounds;

        /// <summary>
        /// a, b: the room at its front and at its back. from, to: where front and back lie along z. grown 0..1: how far it has closed. walked: metres so
        /// far. open 0..1: its mouth. heart: what it looks at, in its own coordinates. door: only flesh and teeth, and it closes without a gap.
        /// </summary>
        private void Work(Slice a, Slice b, float from, float to, float grown, float time, float walked, float heave, float open, Vector3 heart, bool door, ITake put)
        {
            f = a;
            zf = from;
            zb = to;
            zm = (from + to) * 0.5f;
            timeNow = time;
            walkedNow = walked;
            heaveNow = heave;
            grownNow = Mathf.Clamp01(grown);
            small = door;
            float wide = a.l + a.r, cx = (a.r - a.l) * 0.5f, low = a.Lo(cx), high = Mathf.Min(a.Hi(cx), Mathf.Min(a.Hi(cx - wide * 0.12f), a.Hi(cx + wide * 0.12f)));
            float tall = Mathf.Max(high - low, 1.5f);
            // in a passage everything on it is smaller
            wild = Mathf.Clamp01(Mathf.Min(wide / 7f, tall / 5f));
            if (door)
            {
                wild = 0.6f;
                MouthX = cx;
                MouthY = low + tall * 0.44f;
                MouthW = 0.05f;
                MouthH = 0.30f;
            }
            else
            {
                MouthX = cx + 0.12f * wild * Mathf.Sin(time * 0.37f);
                MouthW = Mathf.Clamp(0.17f * wide, 0.52f, 2.1f);
                MouthH = Mathf.Clamp(0.29f * tall, 0.85f, 3.5f);
                MouthY = low + MouthH + 0.42f + 0.05f * tall;
                MouthW *= Mathf.Lerp(0.34f, 1f, open);
                MouthH *= Mathf.Lerp(0.93f, 1.04f, open);
            }
            lipBig = door ? 0.22f : Mathf.Lerp(0.22f, 0.66f, wild);
            eyeCount = 0;
            if (!door && grownNow > 0.55f)
            {
                PlaceEyes(wide, tall, cx);
            }
            Rims(a, b, cx, (low + high) * 0.5f);
            Rings(b);
            Finish(v, n, tan, around, rings, 0, true);
            float far = Mathf.Max(a.l + a.r, b.l + b.r) + 4f;
            bounds = new Bounds(new Vector3(cx, (low + high) * 0.5f, zm), new Vector3(far * 1.5f, Mathf.Max(tall * 2f, 12f), Mathf.Abs(from - to) + 8f));
            if (put != null)
            {
                Teeth(door, open, put);
                if (!door)
                {
                    PutEyes(heart, put);
                    PutFigures(wide, cx, put);
                }
            }
            HeadCount = 0;
            if (!door && Heads.Length > 0)
            {
                Stalks(wide, cx, heart, put);
            }
        }

        /// <summary>The outline of the room at the front and at the back, and the outline of the mouth, from the middle of the floor counter-clockwise.</summary>
        private void Rims(Slice a, Slice b, float cx, float cy)
        {
            float into = small ? 0.2f : 0.45f;
            float w = a.l + a.r, h = Mathf.Max(cy * 2f - 2f * a.Lo(cx), 2f), all = 2f * (w + h);
            for (int i = 0; i < around; i++)
            {
                float t = Mathf.Repeat(i / (float)around * all, all), x, y;
                if (t < w * 0.5f)
                {
                    x = t / (w * 0.5f);
                    y = -1f;
                }
                else if (t < w * 0.5f + h)
                {
                    x = 1f;
                    y = (t - w * 0.5f) / h * 2f - 1f;
                }
                else if (t < w * 1.5f + h)
                {
                    x = 1f - (t - w * 0.5f - h) / w * 2f;
                    y = 1f;
                }
                else if (t < w * 1.5f + 2f * h)
                {
                    x = -1f;
                    y = 1f - (t - w * 1.5f - h) / h * 2f;
                }
                else
                {
                    x = -1f + (t - w * 1.5f - 2f * h) / (w * 0.5f);
                    y = -1f;
                }
                rimA[i] = Rim(a, x, y, into);
                rimB[i] = Rim(b, x, y, into);
                float turn = Mathf.Atan2(y, x), ragged = 1f + 0.10f * Mathf.Sin(turn * 3f + 1.3f) + 0.06f * Mathf.Sin(turn * 7f + timeNow * 0.5f);
                lip[i] = new Vector2(MouthX + Mathf.Cos(turn) * MouthW * ragged, MouthY + Mathf.Sin(turn) * MouthH * ragged);
            }
        }

        private static Vector2 Rim(Slice s, float x, float y, float into)
        {
            float px = x < 0f ? x * (s.l + into) : x * (s.r + into);
            // (the middle between left and right is the middle of both halves, not the line it walks on)
            px = Mathf.Lerp(-s.l - into, s.r + into, (x + 1f) * 0.5f);
            return new Vector2(px, Mathf.Lerp(s.Lo(px) - into, s.Hi(px) + into, (y + 1f) * 0.5f));
        }

        private void Rings(Slice b)
        {
            float g = grownNow, shut = Soft(0.55f, 1f, g);
            var mid = new Vector2(MouthX, MouthY);
            for (int i = 0; i < around; i++)
            {
                Vector2 ra = rimA[i], rb = rimB[i], hole = Vector2.LerpUnclamped(ra, lip[i], g), hole2 = Vector2.LerpUnclamped(rb, mid, Mathf.Clamp01(g * 1.04f));
                float len = Mathf.Max((ra - hole).magnitude, 0.01f), rimLip = 0f;
                var dir = (hole - ra) / len;
                for (int k = 0; k < front; k++)
                {
                    float s = k / (front - 1f);
                    var p = Vector2.LerpUnclamped(ra, hole, s);
                    float d = s * len, z = Front(p.x, p.y, d, (1f - s) * len);
                    Put(k, i, p, z, dir);
                    rimLip = z;
                }
                for (int k = 0; k < throat; k++)
                {
                    // from the lip inwards: first round the lip, then down
                    float s = (k + 1f) / (throat + 1f), e = Mathf.Lerp(s, s * s, 0.35f);
                    var p = Vector2.LerpUnclamped(hole, hole2, Mathf.Lerp(e, 0.62f * s, shut * (1f - s)));
                    float z = Mathf.Lerp(rimLip, zb + (zf - zb) * 0.28f, Mathf.Pow(s, 0.8f)) + 0.10f * wild * Mathf.Sin(s * 19f - timeNow * 1.1f);
                    Put(front + k, i, p, z, dir);
                }
                for (int k = 0; k < back; k++)
                {
                    float s = k / (back - 1f), d = (1f - s) * (rb - hole2).magnitude;
                    var p = Vector2.LerpUnclamped(hole2, rb, s);
                    float z = zb - wild * 0.55f * Fold(p.x + 3.7f, p.y - 2.2f, 0.6f);
                    z = Mathf.Lerp(zm - 0.05f, z, Soft(0f, 1.1f, d));
                    Put(front + throat + k, i, p, z, Vector2.zero);
                }
            }
        }

        private void Put(int ring, int i, Vector2 p, float z, Vector2 dir)
        {
            int at = ring * around + i;
            v[at] = new Vector3(p.x, p.y, z);
            // along the surface where it turns inwards, so that nothing is drawn out long; the skin rolls slowly upwards as it walks
            uv[at] = new Vector2((p.x + dir.x * (zf - z) * 0.8f) * 0.36f, (p.y + dir.y * (zf - z) * 0.8f - walkedNow * 0.10f) * 0.36f);
        }

        /// <summary>Folds: round on top, sharp where two of them meet. About -1 to 1.</summary>
        private float Fold(float x, float y, float fast)
        {
            float roll = walkedNow * 0.10f * fast;
            float a = Noise(x / 11f, (y - roll) / 11f + timeNow * 0.004f * heaveNow), b = Noise(x / 5.3f + a * 0.16f, (y - roll) / 5.3f - timeNow * 0.006f * heaveNow);
            return 0.55f * a + 0.75f * Mathf.Sqrt(Mathf.Abs(b)) - 0.35f;
        }

        /// <summary>Metres from the lip of the mouth, outside.</summary>
        private float ToMouth(float x, float y)
        {
            float a = (x - MouthX) / MouthW, b = (y - MouthY) / MouthH;
            return (Mathf.Sqrt(a * a + b * b) - 1f) * (MouthW + MouthH) * 0.5f;
        }

        /// <summary>Metres to the nearest wall, floor or ceiling.</summary>
        private float ToRim(float x, float y) => Mathf.Min(Mathf.Min(x + f.l, f.r - x), Mathf.Min(y - f.Lo(x), f.Hi(x) - y));

        /// <summary>How far forward the flesh stands at this place.</summary>
        public float Front(float x, float y) => Front(x, y, ToRim(x, y) + 0.45f, Mathf.Max(0f, ToMouth(x, y)));

        private float Front(float x, float y, float rim, float mouth)
        {
            // ropes that wind through it: round, and as long as the noise is even
            float slow = (y - walkedNow * 0.10f) / 8.7f, rope = Noise(x / 8.7f + 0.37f, slow + 0.11f) / 0.17f, thin = Noise(x / 4.9f + 0.71f, slow * 1.78f + 0.53f) / 0.24f;
            rope = Mathf.Sqrt(Mathf.Max(0f, 1f - rope * rope));
            thin = Mathf.Sqrt(Mathf.Max(0f, 1f - thin * thin));
            float fold = Fold(x, y, 1f), z = zf - 0.80f * wild + wild * (0.95f * fold + (0.62f * rope + 0.26f * thin * (1f - rope)) * Soft(0.3f, 2.2f, rim) + 0.10f * heaveNow * Mathf.Sin(timeNow * 0.8f + x * 0.7f + y * 0.45f));
            float near = mouth / lipBig, about = Mathf.Exp(-mouth / (lipBig * 3f));
            // the lip, and the rings of muscle round it that pull it shut
            z += lipBig * (0.95f * Mathf.Exp(-near * near) + 0.24f * Mathf.Sin(mouth / lipBig * 4.4f - fold * 2f) * about);
            for (int i = 0; i < eyeCount; i++)
            {
                float dx = x - eyes[i].x, dy = y - eyes[i].y, r = eyes[i].r, d2 = (dx * dx + dy * dy) / (r * r);
                if (d2 < 5f)
                {
                    // the brow and the bag under it stand out, the eye lies in a hollow
                    float d = Mathf.Sqrt(d2) - 1.38f;
                    z += r * (0.42f * Mathf.Exp(-d * d * 9f) - 0.55f * (1f - Soft(0.7f, 1.25f, d + 1.38f)));
                }
            }
            return Mathf.Lerp(zm, z, Soft(0f, Mathf.Lerp(0.8f, 1.7f, wild), rim));
        }

        // ------------------------------------------------------------------ eyes

        private void PlaceEyes(float wide, float tall, float cx)
        {
            float big = Mathf.Clamp(0.135f * Mathf.Min(tall * 1.15f, wide), 0.33f, 2.2f), aside = Mathf.Clamp(wide * 0.255f, MouthW + big * 1.55f, 7.4f);
            AddEye(cx - aside, f.Lo(cx - aside) + Mathf.Min(tall * 0.70f, 10.5f), big);
            AddEye(cx + aside * 0.94f, f.Lo(cx + aside) + Mathf.Min(tall * 0.56f, 8.2f), big * 0.82f);
            const float Cell = 2.35f;
            int across = Mathf.CeilToInt(wide * 0.5f / Cell), up = Mathf.CeilToInt(tall / Cell);
            for (int j = 0; j <= up; j++)
            {
                for (int i = -across; i <= across && eyeCount < MostEyes; i++)
                {
                    float a = Dice(i, j, 5);
                    if (a > 0.46f)
                    {
                        continue;
                    }
                    float x = cx + (i + 0.76f * (Dice(i, j, 11) - 0.5f)) * Cell, y = f.Lo(x) + (j + 0.5f + 0.76f * (Dice(i, j, 17) - 0.5f)) * Cell, b = Dice(i, j, 23);
                    AddEye(x, y, 0.15f + 0.50f * b * b * Mathf.Lerp(0.5f, 1f, wild));
                }
            }
        }

        private void AddEye(float x, float y, float r)
        {
            float fit = Soft(r * 0.9f, r * 1.25f + 0.25f, ToRim(x, y)) * Soft(r * 1.0f, r * 1.4f + 0.1f, ToMouth(x, y) - lipBig * 0.4f) * Soft(0.72f, 1f, grownNow);
            for (int i = 0; i < eyeCount; i++)
            {
                float dx = eyes[i].x - x, dy = eyes[i].y - y;
                fit *= Soft(1.15f, 1.55f, Mathf.Sqrt(dx * dx + dy * dy) / (eyes[i].r + r));
            }
            if (fit > 0.35f)
            {
                eyes[eyeCount++] = new Eye { x = x, y = y, r = r * fit, open = Soft(0.35f, 0.8f, fit) };
            }
        }

        private void PutEyes(Vector3 heart, ITake put)
        {
            for (int i = 0; i < eyeCount; i++)
            {
                var e = eyes[i];
                // (without the hollow it lies in)
                var at = new Vector3(e.x, e.y, Front(e.x, e.y) + e.r * 0.30f);
                var to = heart - at;
                to.z = Mathf.Max(to.z, 1.2f);
                // it is not quite sure of all of them
                var look = Quaternion.RotateTowards(Quaternion.identity, Quaternion.LookRotation(to), 38f) * Quaternion.Euler(3f * Mathf.Sin(timeNow * 0.7f + i * 2.1f), 4f * Mathf.Sin(timeNow * 0.53f + i * 1.3f), 0f);
                put.Take(Part.Eye, Matrix4x4.TRS(at, look, Vector3.one * e.r));
                // each on its own, slowly, a few seconds apart
                float own = Mathf.Repeat(timeNow * (0.13f + 0.05f * Dice(i, 3, 1)) + Dice(i, 7, 2), 1f), wide = e.open * (1f - Mathf.Exp(-Mathf.Pow((own - 0.5f) / 0.028f, 2f)));
                var tilt = Quaternion.Euler(0f, 0f, 26f * (Dice(i, 9, 4) - 0.5f)) * Quaternion.Slerp(Quaternion.identity, look, 0.35f);
                put.Take(Part.Lid, Matrix4x4.TRS(at, tilt * Quaternion.Euler(-40f * wide, 0f, 0f), Vector3.one * e.r));
                put.Take(Part.Lid, Matrix4x4.TRS(at, tilt * Quaternion.Euler(33f * wide, 0f, 0f) * Quaternion.Euler(0f, 0f, 180f), Vector3.one * e.r));
            }
        }

        // ------------------------------------------------------------------ teeth: a chest that opens, with the ribs for teeth, and small ones behind them

        private void Teeth(bool door, float open, ITake put)
        {
            float g = grownNow;
            if (door)
            {
                const int N = 22;
                for (int j = 0; j < N; j++)
                {
                    float at = (j + 0.5f * Dice(j, 1, 3)) / N * around;
                    int i = (int)at % around;
                    var edge = Vector2.LerpUnclamped(rimA[i], lip[i], g);
                    var to = lip[i] - rimA[i];
                    to = (new Vector2(MouthX, MouthY) - rimA[i]).normalized;
                    float size = (0.42f + 0.40f * Dice(j, 2, 3)) * Mathf.Clamp01(g * 4f);
                    put.Take(Part.Tooth, Matrix4x4.TRS(new Vector3(edge.x - to.x * 0.10f, edge.y - to.y * 0.10f, j % 2 == 0 ? zf * 0.45f : zb * 0.45f), Quaternion.LookRotation(new Vector3(to.x, to.y, j % 2 == 0 ? 0.35f : -0.35f)), new Vector3(0.42f, 0.42f, size)));
                }
                return;
            }
            float there = Soft(0.80f, 1f, g);
            if (there < 0.02f)
            {
                return;
            }
            float lipZ = Front(MouthX + MouthW * 1.02f, MouthY);
            const int Ribs = 7;
            for (int j = 0; j < Ribs; j++)
            {
                foreach (int s in Sides)
                {
                    float a = Dice(j, s, 41), h = (j + (s > 0 ? 0.5f : 0.05f) + 0.2f * a) / Ribs * 1.62f - 0.80f, x = Mathf.Sqrt(Mathf.Max(0f, 1f - h * h));
                    var at = new Vector3(MouthX + s * MouthW * x * 1.12f, MouthY + h * MouthH, lipZ - lipBig * 0.35f);
                    float turn = Mathf.Lerp(12f, 58f, open) + 8f * (a - 0.5f) + 3f * Mathf.Sin(timeNow * 1.3f + j);
                    var to = Quaternion.Euler(0f, s * turn, 0f) * new Vector3(-s, 0.22f * (a - 0.5f) - 0.12f * h, 0f);
                    float len = MouthH * (0.36f + 0.16f * a) * (0.62f + 0.38f * x) * there;
                    put.Take(Part.Rib, Matrix4x4.TRS(at, Quaternion.LookRotation(to, s * Vector3.up), new Vector3(len * 0.86f, len * 0.86f, len)));
                }
            }
            for (int row = 0; row < 2; row++)
            {
                int many = row == 0 ? 34 : 24;
                for (int j = 0; j < many; j++)
                {
                    float turn = (j + 0.4f * Dice(j, row, 51)) / many * 6.2831853f, c = Mathf.Cos(turn), s = Mathf.Sin(turn), k = row == 0 ? 0.97f : 0.74f;
                    var at = new Vector3(MouthX + c * MouthW * k, MouthY + s * MouthH * k, lipZ - lipBig * (0.5f + row * 1.5f));
                    float size = MouthH * (0.13f + 0.13f * Dice(j, row, 57)) * there;
                    put.Take(Part.Tooth, Matrix4x4.TRS(at, Quaternion.LookRotation(new Vector3(-c, -s, 0.45f - row * 0.3f)), new Vector3(size * 0.62f, size * 0.62f, size)));
                }
            }
        }

        private static readonly int[] Sides = { -1, 1 };

        // ------------------------------------------------------------------ those who are in it already

        private void PutFigures(float wide, float cx, ITake put)
        {
            const float Cell = 3.1f;
            int across = Mathf.CeilToInt(wide * 0.5f / Cell), many = 0;
            for (int j = 0; j < 4; j++)
            {
                for (int i = -across; i <= across && many < 34; i++)
                {
                    if (Dice(i, j, 71) > 0.62f)
                    {
                        continue;
                    }
                    float a = Dice(i, j, 73), b = Dice(i, j, 79), x = cx + (i + 0.7f * (a - 0.5f)) * Cell, y = f.Lo(x) + 0.5f + (j + 0.6f * b) * Cell * 0.8f;
                    float fit = Soft(0.5f, 1.3f, ToRim(x, y + 0.7f)) * Soft(0.4f, 1.0f, ToMouth(x, y + 0.6f)) * Soft(0.6f, 1f, grownNow);
                    for (int e = 0; e < eyeCount; e++)
                    {
                        float dx = eyes[e].x - x, dy = eyes[e].y - y - 0.8f;
                        fit *= Soft(0.55f, 1.0f, Mathf.Sqrt(dx * dx + dy * dy) - eyes[e].r * 1.3f);
                    }
                    if (fit < 0.3f)
                    {
                        continue;
                    }
                    many++;
                    float pull = Mathf.Sin(timeNow * (0.6f + 0.4f * a) + b * 6.3f);
                    var at = new Vector3(x, y - 0.6f, Front(x, y + 0.5f) - 0.62f + 0.10f * pull * heaveNow - (1f - fit) * 0.8f);
                    put.Take(a < 0.72f ? Part.Figure2 : Part.Figure1, Matrix4x4.TRS(at, Quaternion.Euler(16f * (b - 0.3f) + 5f * pull * heaveNow, 54f * (a - 0.5f), 70f * (b - 0.5f)), Vector3.one * (0.95f + 0.25f * b)));
                }
            }
        }

        // ------------------------------------------------------------------ the small mouths on stalks

        private void Stalks(float wide, float cx, Vector3 heart, ITake put)
        {
            float there = Soft(0.85f, 1f, grownNow);
            for (int s = 0; s < Heads.Length; s++)
            {
                float a = Dice(s, 1, 91), b = Dice(s, 2, 91), c = Dice(s, 3, 91);
                // spread from side to side, low enough to reach somebody
                float x = cx + ((s + 0.5f) / Heads.Length * 2f - 1f) * wide * 0.5f * 0.92f, tall = f.Hi(x) - f.Lo(x), y = f.Lo(x) + Mathf.Lerp(0.8f, Mathf.Min(tall * 0.8f, 5.2f), b);
                float fit = Soft(0.35f, 0.9f, ToRim(x, y)) * Soft(0.1f, 0.6f, ToMouth(x, y)) * there * (wide < 5f && s % 2 == 1 ? 0f : 1f);
                var root = new Vector3(x, y, Front(x, y) - 0.45f);
                var to = heart + Vector3.up * 1.2f - root;
                to.z = Mathf.Max(to.z, 2.5f);
                to = Vector3.RotateTowards(Vector3.forward, to.normalized, 0.75f, 0f);
                float reach = fit * (0.75f + Mathf.Lerp(0.6f, 2.1f, a) * Mathf.Lerp(0.55f, 1f, wild) * (0.72f + 0.28f * Mathf.Sin(timeNow * (0.7f + 0.3f * c) + c * 6.3f)));
                var sway = new Vector3(Mathf.Sin(timeNow * 1.1f + a * 6.3f), Mathf.Cos(timeNow * 0.9f + b * 6.3f), 0f) * 0.28f * reach;
                var bend = root + Vector3.forward * reach * 0.55f + Vector3.down * reach * 0.22f + sway * 0.6f;
                var tip = root + to * reach + sway;
                float thick = fit * Mathf.Lerp(0.13f, 0.22f, a) * Mathf.Lerp(0.7f, 1.15f, wild);
                var last = root;
                var way = to;
                for (int k = 0; k < Segments; k++)
                {
                    float t = k / (Segments - 1f);
                    var p = Vector3.Lerp(Vector3.Lerp(root, bend, t), Vector3.Lerp(bend, tip, t), t);
                    way = k == 0 ? Vector3.forward : (p - last).sqrMagnitude > 1e-6f ? (p - last).normalized : way;
                    last = p;
                    var u = Vector3.Cross(Vector3.up, way).normalized;
                    var w = Vector3.Cross(way, u);
                    // thick where it comes out, knots along it, a neck before the head
                    float r = thick * (1f + 1.3f * (1f - t) * (1f - t)) * (1f + 0.16f * Mathf.Sin(t * 26f - timeNow * 2f)) + 0.05f * fit * Soft(0.85f, 1f, t);
                    for (int i = 0; i < Round; i++)
                    {
                        float q = i / (float)Round * 6.2831853f;
                        var d = u * Mathf.Cos(q) + w * Mathf.Sin(q);
                        int o = (s * Segments + k) * Round + i;
                        ropeV[o] = p + d * r;
                        ropeN[o] = d;
                        ropeT[o] = new Vector4(way.x, way.y, way.z, 1f);
                        ropeU[o] = new Vector2(t * reach * 0.5f + a, i / (float)Round * 0.5f);
                    }
                }
                Heads[s] = fit > 0.5f ? tip + way * 0.18f : new Vector3(0f, -99f, 0f);
                if (fit > 0.1f && put != null)
                {
                    float bite = 24f + 22f * Mathf.Sin(timeNow * (1.7f + 0.6f * b) + a * 6.3f);
                    var face = Quaternion.LookRotation(way) * Quaternion.Euler(0f, 0f, 40f * a);
                    for (int i = 0; i < 3; i++)
                    {
                        put.Take(Part.Petal, Matrix4x4.TRS(tip - way * 0.04f, face * Quaternion.Euler(0f, 0f, i * 120f) * Quaternion.Euler(-bite, 0f, 0f), Vector3.one * fit * Mathf.Lerp(0.46f, 0.80f, a) * Mathf.Lerp(0.7f, 1.1f, wild)));
                    }
                }
            }
            HeadCount = Heads.Length;
        }

        // ------------------------------------------------------------------ light on it

        private static void Finish(Vector3[] v, Vector3[] n, Vector4[] tan, int around, int rings, int first, bool closed)
        {
            for (int k = 0; k < rings; k++)
            {
                int up = (k + 1) % rings * around, down = (k + rings - 1) % rings * around, here = k * around;
                for (int i = 0; i < around; i++)
                {
                    int left = i == 0 ? around - 1 : i - 1, right = i == around - 1 ? 0 : i + 1;
                    Vector3 a = v[here + right], b = v[here + left], c = v[up + i], d = v[down + i];
                    float ax = a.x - b.x, ay = a.y - b.y, az = a.z - b.z, cx = c.x - d.x, cy = c.y - d.y, cz = c.z - d.z;
                    float x = ay * cz - az * cy, y = az * cx - ax * cz, z = ax * cy - ay * cx, l = Mathf.Sqrt(x * x + y * y + z * z);
                    if (l < 1e-9f)
                    {
                        n[here + i] = Vector3.forward;
                        tan[here + i] = new Vector4(1f, 0f, 0f, 1f);
                        continue;
                    }
                    x /= l;
                    y /= l;
                    z /= l;
                    n[here + i] = new Vector3(x, y, z);
                    // the texture runs along x
                    float tx = 1f - x * x, ty = -x * y, tz = -x * z, tl = Mathf.Sqrt(tx * tx + ty * ty + tz * tz);
                    tan[here + i] = tl < 1e-4f ? new Vector4(0f, 0f, 1f, 1f) : new Vector4(tx / tl, ty / tl, tz / tl, z >= 0f ? 1f : -1f);
                }
            }
        }
    }
}

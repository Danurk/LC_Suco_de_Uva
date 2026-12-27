using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// How the walker of the ruins moon stands and walks. Shared with the Unity project (copied to Assets/Editor by tools/unity.sh), which uses it
/// to look for the places where its feet go (VtHolds.cs) and for the previews. The whole pose follows from one number, the metres walked
/// along a closed way, so every copy of the game shows the same thing.
/// </summary>
public static partial class VtGait
{
    /// The body is built three times as large as it is written below: about fifty metres long, on legs of a hundred and fifty.
    public const float Size = 3f;

    /// Way of the body: x, height of the hips, z. A closed line: asleep behind the wall over the main entrance, over the great well and along the
    /// gorge with its feet on the mountains on both sides, over the gate and a part of the plain, back low along the
    /// north rim of the gorge, near enough for its legs to reach whoever it sees down there.
    public static readonly Vector3[] Way =
    {
        new Vector3(-284, 116, -14), new Vector3(-244, 117, -14), new Vector3(-204, 115, -8), new Vector3(-168, 113, -2), new Vector3(-132, 112, 4), new Vector3(-98, 113, 0),
        new Vector3(-66, 114, -6), new Vector3(-44, 114, 12), new Vector3(-42, 115, 44), new Vector3(-66, 112, 66), new Vector3(-106, 104, 56), new Vector3(-156, 103, 50),
        new Vector3(-208, 103, 50), new Vector3(-256, 108, 56), new Vector3(-290, 114, 48), new Vector3(-304, 116, 22),
    };

    public const float Upper = 47f, Mid = 43f, Lower = 60f;       // the three pieces of a leg
    public const float Stride = 52f, Swing = .22f;                // metres per round of the four legs, part of it a foot is in the air
    public const float Speed = 4.6f;                              // metres per second

    // hind left, fore left, hind right, fore right: one foot at a time
    public static readonly Vector3[] Hip = { new Vector3(-2.3f, -.4f, -4.6f) * Size, new Vector3(-2.7f, -.8f, 4.4f) * Size, new Vector3(2.3f, -.4f, -4.6f) * Size, new Vector3(2.7f, -.8f, 4.4f) * Size };
    static readonly Vector3[] Out = { new Vector3(-32f, 0, -25f), new Vector3(-33f, 0, 25f), new Vector3(32f, 0, -25f), new Vector3(33f, 0, 25f) };

    static Vector3[] line; static float[] run; static float length;
    public static float Length { get { Prepare(); return length; } }
    public static int Rounds => Mathf.RoundToInt(Length / Stride);
    public static float Step => Length / Rounds;

    static void Prepare()
    {
        if (line != null)
        {
            return;
        }
        var p = new List<Vector3>(); int n = Way.Length;
        for (int i = 0; i < n; i++)
        {
            Vector3 a = Way[(i + n - 1) % n], b = Way[i], c = Way[(i + 1) % n], d = Way[(i + 2) % n];
            for (int k = 0; k < 24; k++)
            {
                float t = k / 24f;
                p.Add(.5f * (2 * b + (c - a) * t + (2 * a - 5 * b + 4 * c - d) * t * t + (3 * b - a - 3 * c + d) * t * t * t));
            }
        }
        p.Add(p[0]);
        run = new float[p.Count];
        for (int i = 1; i < p.Count; i++)
        {
            var d = p[i] - p[i - 1]; d.y = 0;
            run[i] = run[i - 1] + d.magnitude;
        }
        length = run[p.Count - 1];
        line = p.ToArray();
    }

    public static Vector3 At(float u)
    {
        Prepare();
        u = Mathf.Repeat(u, length);
        int a = 0, b = run.Length - 1;
        while (b - a > 1)
        {
            int m = (a + b) / 2;
            if (run[m] <= u) a = m; else b = m;
        }
        return Vector3.Lerp(line[a], line[b], (u - run[a]) / Mathf.Max(run[b] - run[a], 1e-4f));
    }

    /// Where it looks along the way: over the length of its own body, so it turns slowly.
    public static Quaternion Turn(float u)
    {
        var d = At(u + 9f * Size) - At(u - 9f * Size);
        float slope = Mathf.Clamp(d.y / (18f * Size), -.5f, .5f);
        d.y = 0;
        return Quaternion.LookRotation(d.normalized) * Quaternion.Euler(-slope * 26f, 0, 0);
    }

    /// How far a leg gets: along the ground from its hip, and straight from the hip to the foot.
    public const float ReachFlat = 131f, ReachLeg = 146f;

    /// How far it can bow down: with its hips lower the same leg gets much farther out.
    public const float Lowest = 52f;

    /// Does a leg reach p when the body stands at u, bowed down by so many metres? With a little to spare, because the body sways.
    public static bool Reaches(float u, Vector3 p, float low = 0f)
    {
        var at = At(u) + Vector3.down * low;
        var q = Quaternion.Euler(0, Turn(u).eulerAngles.y, 0);
        for (int i = 0; i < 4; i++)
        {
            var d = p - (at + q * Hip[i]);
            if (new Vector2(d.x, d.z).magnitude < ReachFlat - 4f && d.magnitude < ReachLeg - 3f && d.y < -52f)
            {
                return true;
            }
        }
        return false;
    }

    /// How deep it has to bow at u for a leg to reach p: 0 not at all, -1 not even then. free: is there room for the body down there?
    public static float Bow(float u, Vector3 p, System.Func<float, float, bool> free = null)
    {
        for (float low = 0f; low <= Lowest; low += Lowest / 4f)
        {
            if (Reaches(u, p, low))
            {
                return low == 0f || free == null || free(u, low) ? low : -1f;
            }
        }
        return -1f;
    }

    /// The nearest place to stop (all four feet down) from which a leg reaches p, bowed or not; -1: none on its whole way.
    public static float Nearest(float stop, Vector3 p, out float low, System.Func<float, float, bool> free = null)
    {
        int half = Rounds * 2;
        for (int k = 1; k <= half; k++)
        {
            foreach (int way in new[] { 1, -1 })
            {
                float u = Mathf.Repeat(stop + way * k * Step / 4f, Length);
                low = Bow(u, p, free);
                if (low >= 0f)
                {
                    return u;
                }
            }
        }
        low = 0f;
        return -1f;
    }

    /// The nearest place to stop, a few steps on or back from this one, from which a leg reaches p without bowing; -1: none.
    public static float Nearer(float stop, Vector3 p, int on = 5, int back = 4)
    {
        for (int k = 1; k <= Mathf.Max(on, back); k++)
        {
            foreach (int way in new[] { 1, -1 })
            {
                float u = Mathf.Repeat(stop + way * k * Step / 4f, Length);
                if (k <= (way > 0 ? on : back) && Reaches(u, p))
                {
                    return u;
                }
            }
        }
        return -1f;
    }

    /// Where a foot would like to stand in round k.
    public static Vector3 Wish(int leg, int k, out float u)
    {
        u = (k + leg * .25f + (Swing + 1f) / 2f) * Step;
        var q = Quaternion.Euler(0, Turn(u).eulerAngles.y, 0);
        return At(u) + q * Out[leg];
    }

    /// The four feet, how far each one is into its swing (0: it stands) and the round it is in.
    public static void Feet(float u, Vector3[] foot, float[] swing, int[] round)
    {
        int n = Rounds;
        for (int i = 0; i < 4; i++)
        {
            float c = Mathf.Repeat(u, Length) / Step - i * .25f;
            int k = Mathf.FloorToInt(c); float f = Mathf.Max(0f, c - k); /* a hair below zero just as a foot lifts broke the leg for a frame */
            Vector3 b = Hold(i, k, n), a = Hold(i, k - 1, n);
            round[i] = ((k % n) + n) % n;
            if (f >= Swing)
            {
                swing[i] = 0f; foot[i] = b;
                continue;
            }
            float t = f / Swing, s = t * t * (3 - 2 * t);
            swing[i] = Mathf.Max(t, .0001f);
            var p = Vector3.Lerp(a, b, s);
            // up first, over what stands in between, then straight down
            float top = Mathf.Max(Mathf.Max(a.y, b.y) + 14f, Clear[i * n + round[i]] + 5f), up = Mathf.Sin(Mathf.PI * Mathf.Pow(t, .82f));
            p.y = Mathf.Lerp(Mathf.Lerp(a.y, b.y, s), top, Mathf.Clamp01(up * 1.12f));
            foot[i] = p;
        }
    }

    static Vector3 Hold(int leg, int k, int n)
    {
        k = ((k % n) + n) % n;
        int i = (leg * n + k) * 3;
        return new Vector3(Holds[i], Holds[i + 1], Holds[i + 2]);
    }

    public class Body
    {
        public Transform root, chest, loin, head, sun, tail;
        public readonly Transform[] upper = new Transform[4], mid = new Transform[4], lower = new Transform[4];
        public readonly Vector3[] foot = new Vector3[4]; public readonly float[] swing = new float[4]; public readonly int[] round = new int[4];
        public Vector3 sunAt;

        public Body(Transform root)
        {
            this.root = root;
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                switch (t.name)
                {
                    case "Chest": chest = t; break;
                    case "Loin": loin = t; break;
                    case "Head": head = t; break;
                    case "Sun": sun = t; break;
                    case "Tail": tail = t; break;
                    default:
                        if (t.name.Length == 6 && t.name.StartsWith("Upper")) upper[t.name[5] - '0'] = t;
                        if (t.name.Length == 4 && t.name.StartsWith("Mid")) mid[t.name[3] - '0'] = t;
                        if (t.name.Length == 6 && t.name.StartsWith("Lower")) lower[t.name[5] - '0'] = t;
                        break;
                }
            }
        }

        /// u: metres walked. rest: 1 = folded up asleep. gaze: the point the sphere looks at. time: for breath and sway.
        /// strike: leg that leaves its place for a while (-1 none), at: where it goes, way: 0..1 of the way there. low: metres it bows down.
        public void Pose(float u, float rest, Vector3 gaze, float time, int strike = -1, Vector3 at = default, float way = 0f, float low = 0f)
        {
            Feet(u, foot, swing, round);
            if (strike >= 0)
            {
                foot[strike] = Vector3.LerpUnclamped(foot[strike], at, way);
            }
            var p = At(u); var q = Turn(u);
            // the weight goes over the feet that stand
            var yaw = Quaternion.Euler(0, q.eulerAngles.y, 0); float roll = 0, bob = 0;
            for (int i = 0; i < 4; i++)
            {
                float s = Mathf.Sin(Mathf.PI * swing[i]);
                roll += (i < 2 ? 1 : -1) * s * 3.0f; bob -= s * .55f * Size;
            }
            float breath = Mathf.Sin(time * .34f);
            p += yaw * new Vector3(-roll * .16f * Size, bob + breath * .10f * Size - low, 0);
            // asleep: down on the stone, legs folded beside it
            p.y = Mathf.Lerp(p.y, RestY + breath * .06f * Size, rest);
            root.SetPositionAndRotation(p, Quaternion.Slerp(q * Quaternion.Euler(5f, 0, roll), Quaternion.Euler(9f, RestYaw, 4f), rest));
            var ahead = At(u + 14f * Size) - At(u); var back = At(u) - At(u - 14f * Size); ahead.y = back.y = 0;
            float bend = Mathf.Clamp(Vector3.SignedAngle(back, ahead, Vector3.up), -30, 30) * (1 - rest);
            chest.localRotation = Quaternion.Euler(breath * .8f, bend * .35f, -roll * .5f); loin.localRotation = Quaternion.Euler(-breath * .5f, -bend * .35f, roll * .4f);
            if (tail != null)
            {
                tail.localRotation = Quaternion.Euler(Mathf.Sin(time * .42f) * 4f, Mathf.Sin(time * .26f) * 9f, 0);
            }
            // the sphere floats before and above it
            var rise = new Vector3(Mathf.Sin(time * .19f) * .5f, 9.6f + Mathf.Sin(time * .28f) * .45f, 11.8f) * Size;
            sunAt = p + yaw * Vector3.Lerp(rise, Quaternion.Inverse(yaw) * Quaternion.Euler(0, RestYaw, 0) * new Vector3(0, 7.8f + breath * .1f, 9.4f) * Size, rest);
            var look = gaze - sunAt;
            sun.SetPositionAndRotation(sunAt, Quaternion.LookRotation(look.sqrMagnitude > 1f ? look : Quaternion.Euler(0, RestYaw, 0) * Vector3.forward));
            // the head bows to what the sphere looks at
            var h = root.rotation * Quaternion.Euler(38f * rest, 0, 0); var to = Quaternion.LookRotation(gaze - head.position, Vector3.up);
            head.rotation = Quaternion.RotateTowards(h, to, Mathf.Lerp(46f, 0f, rest));
            for (int i = 0; i < 4; i++)
            {
                Leg(i, rest);
            }
        }

        private void Leg(int i, float rest)
        {
            var part = i % 2 == 1 ? chest : loin; float side = i < 2 ? -1 : 1, fore = i % 2 == 1 ? 1 : -1;
            var a = part.TransformPoint(Hip[i] - part.localPosition); var f = foot[i];
            var yaw = Quaternion.Euler(0, root.eulerAngles.y, 0); var outwards = f - a; outwards.y = 0; float flat = outwards.magnitude; outwards = flat > .5f ? outwards / flat : yaw * new Vector3(side, 0, 0);
            // the last piece stands nearly upright and leans over the foot; more when there is little room above
            float room = a.y - f.y, lean = Mathf.Lerp(.60f, .10f, Mathf.InverseLerp(12f * Size, 34f * Size, room));
            var dir = (Vector3.up + outwards * lean * .55f + yaw * new Vector3(0, 0, fore) * (.10f + lean * .2f)).normalized;
            if (flat > 22f * Size)
            {
                dir = (dir - outwards * (flat - 22f * Size) * .05f / Size).normalized;
            }
            var ankle = f + dir * Lower;
            // hip to ankle: the knee hangs low and a little inwards
            var d = ankle - a; float l = Mathf.Clamp(d.magnitude, Mathf.Abs(Upper - Mid) + 2f, Upper + Mid - .05f);
            if (d.magnitude > l)
            {
                // out of reach: the last piece gives way
                ankle = a + d.normalized * l; dir = (ankle - f).normalized;
            }
            d = d.normalized; float x = (l * l + Upper * Upper - Mid * Mid) / (2 * l), y = Mathf.Sqrt(Mathf.Max(Upper * Upper - x * x, 0));
            var pole = Vector3.down * 1.0f + yaw * new Vector3(0, 0, fore * -.55f) + outwards * .15f; pole = (pole - d * Vector3.Dot(pole, d)).normalized;
            var knee = a + d * x + pole * y; ankle = a + d * l;
            Set(upper[i], a, knee, yaw * new Vector3(side, 0, 0)); Set(mid[i], knee, ankle, yaw * new Vector3(side, 0, 0)); Set(lower[i], ankle, f, yaw * new Vector3(side, 0, 0));
        }

        /// A piece lies along its own -y.
        private static void Set(Transform t, Vector3 a, Vector3 b, Vector3 side)
        {
            var y = (a - b).normalized;
            t.SetPositionAndRotation(a, Quaternion.LookRotation(Vector3.Cross(side, y).normalized, y));
        }
    }

    /// Where it sleeps (metres of the way) and how high its hips lie then.
    public const float RestU = 0f, RestY = 42f, RestYaw = 90f;
}

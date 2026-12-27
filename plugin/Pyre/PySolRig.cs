using UnityEngine;

/// <summary>
/// The bones of Solitude and its mouth. A tall thin body whose limbs and neck stretch: the arms reach for somebody many metres away and put
/// them into the mouth, the legs make it as tall as the room allows. The jaw can hang down to the floor until the mouth is as large as a passage. Shared with the Unity project (copied to Assets/Editor by tools/unity.sh): the model is built round the
/// rest pose made here, and pictures and game move it the same way. What it wants to do comes from outside (<see cref="Stance"/>).
/// Every bone is a direct child of the root, looking along its limb.
/// </summary>
public static class PySolRig
{
    public const int Hips = 0, Spine = 1, Chest = 2, Neck = 3, Necks = 4, Head = 7, Wheel = 8, Sides = 9, PerSide = 20;
    /// An arm is a chain: three pieces to the elbow, three to the hand.
    public const int Arm = 0, Links = 6, Hand = 6, Finger = 7, Fingers = 5, Thigh = 17, Shin = 18, Foot = 19, Count = Sides + 2 * PerSide;

    public const float UpperArm = .97f, ForeArm = .90f, ThighLong = .74f, ShinLong = .72f;

    /// Rest pose, feet on the ground, looking along +z. Side 0 = left (-x), 1 = right.
    public static readonly Vector3 HipsAt = new Vector3(0f, 1.54f, 0f), ChestAt = new Vector3(0f, 2.24f, -.02f), NapeAt = new Vector3(0f, 2.64f, .0f), HeadAt = new Vector3(0f, 3.26f, .09f);
    /// Where the arms begin (from the chest) and the legs (from the hips), right side.
    public static readonly Vector3 ShoulderOff = new Vector3(.47f, .27f, .0f), HipOff = new Vector3(.17f, -.04f, 0f);
    /// The wheel in its back, from the chest.
    public static readonly Vector3 WheelOff = new Vector3(0f, .02f, -.235f);
    public const float WheelRadius = .30f;
    /// The middle of the closed mouth, from the head.
    public static readonly Vector3 MouthOff = new Vector3(0f, -.150f, .125f);

    public static float Sign(int side) => side == 0 ? -1f : 1f;

    public static Vector3 RestElbow(int s) => new Vector3(Sign(s) * .64f, 1.57f, -.05f);

    public static Vector3 RestHand(int s) => new Vector3(Sign(s) * .73f, .68f, .05f);

    public static Vector3 RestAnkle(int s) => new Vector3(Sign(s) * .20f, .09f, -.03f);

    /// One finger: the root and the two joints, from the hand (looking down the arm: +z along it, +x outwards from the body, +y forwards).
    public static void FingerAt(int n, out Vector3 a, out Vector3 b, out Vector3 c)
    {
        float u = n - 1.5f;
        if (n == 4)
        {
            a = new Vector3(-.035f, .045f, .05f);
            b = a + new Vector3(-.045f, .085f, .12f);
            c = b + new Vector3(.01f, .035f, .16f);
            return;
        }
        a = new Vector3(.012f * Mathf.Abs(u), u * -.036f, .17f - .012f * u * u);
        b = a + new Vector3(.03f, u * -.050f, .185f - .02f * Mathf.Abs(u));
        c = b + new Vector3(-.03f, u * -.022f, .225f - .03f * Mathf.Abs(u));
    }

    /// <summary>What the body should do right now, all in world space.</summary>
    public struct Stance
    {
        public Vector3 hips, chest, head;
        public Quaternion hipsTurn, chestTurn, headTurn;
        public Vector3 handL, handR, footL, footR;
        public Quaternion palmL, palmR, soleL, soleR;
        /// Which way the elbows and knees point.
        public Vector3 elbowL, elbowR, knee;
        /// How long the legs are (1 = as they were made).
        public float legs;
        /// Fingers: 0 straight, 1 a fist.
        public float curl;
        /// 0..1 from head to belly: something large goes down (below 0: nothing). belly 0..1: somebody is in there.
        public float gulp, belly;
        /// Degrees the wheel has been turned.
        public float wheel;
        public MawShape maw;
    }

    /// <summary>The mouth. drop: metres from the upper lip to the lower one. wide: half its width. turn: which way it opens. arch 0..1: posed as a passage at foot/facing.</summary>
    public struct MawShape
    {
        public float drop, wide, arch, half, high, deep, time;
        public Quaternion turn, facing;
        public Vector3 foot;
    }

    public sealed class Body
    {
        public readonly Transform root;
        public readonly Transform[] b = new Transform[Count];
        public readonly Maw maw = new Maw();
        /// The middle line from the head down to the hips, for the skin of the open jaw.
        public readonly Vector3[] line = new Vector3[8];

        public Body(Transform root)
        {
            this.root = root;
            for (int i = 0; i < Count; i++)
            {
                b[i] = Bone(Name(i));
            }
        }

        private Transform Bone(string name)
        {
            var t = root.Find(name);
            if (t == null)
            {
                t = new GameObject(name).transform;
                t.SetParent(root, false);
            }
            return t;
        }

        public void Pose(Stance s)
        {
            float full = Mathf.Clamp01(s.belly);
            var up = s.chestTurn * Vector3.up;
            Put(Hips, s.hips, s.hipsTurn, Vector3.one);
            var mid = Vector3.Lerp(s.hips, s.chest, .5f) - Quaternion.Slerp(s.hipsTurn, s.chestTurn, .5f) * Vector3.forward * (.05f - .10f * full);
            Put(Spine, mid, Quaternion.LookRotation(Quaternion.Slerp(s.hipsTurn, s.chestTurn, .5f) * Vector3.forward, s.chest - s.hips), new Vector3(1f + .55f * full, 1f, 1f + 1.05f * full));
            Put(Chest, s.chest, s.chestTurn, new Vector3(1f + .06f * full, 1f, 1f + .12f * full));
            // the neck: leaves the chest upwards, comes into the head from behind and below
            var from = s.chest + s.chestTurn * (NapeAt - ChestAt);
            float far = (s.head - from).magnitude, rest = (HeadAt - NapeAt).magnitude;
            var p1 = from + up * Mathf.Min(far * .42f, .9f);
            // (with the mouth wide open it comes out of the back of the head, or one would see it between the lips)
            var p2 = s.head - (s.headTurn * Vector3.Lerp(new Vector3(0f, .80f, .45f), new Vector3(0f, -.10f, 1f), Mathf.Clamp01(s.maw.drop / .7f))).normalized * Mathf.Min(far * .42f, 1.1f);
            float thin = Mathf.Clamp(Mathf.Sqrt(rest / Mathf.Max(far, .05f)), .56f, 1.1f);
            line[0] = s.head;
            for (int i = 0; i < Necks; i++)
            {
                float t = i / (float)Necks;
                var at = Bezier(from, p1, p2, s.head, t);
                var go = Tangent(from, p1, p2, s.head, t);
                float w = Mathf.Lerp(1f, thin, Mathf.Clamp01(t * 2.2f));
                if (s.gulp >= 0f)
                {
                    float d = (1f - t) - s.gulp * 1.25f;
                    w *= 1f + 1.35f * Mathf.Exp(-d * d * 26f);
                }
                Put(Neck + i, at, Quaternion.LookRotation(go, s.chestTurn * Vector3.back), new Vector3(w, w, 1f));
                line[Necks - i] = at;
            }
            line[5] = s.chest;
            line[6] = mid;
            line[7] = s.hips;
            Put(Head, s.head, s.headTurn, Vector3.one);
            Put(Wheel, s.chest + s.chestTurn * WheelOff, s.chestTurn * Quaternion.Euler(0f, 180f, 0f) * Quaternion.Euler(0f, 0f, s.wheel), Vector3.one);
            for (int k = 0; k < 2; k++)
            {
                float e = Sign(k);
                int o = Sides + k * PerSide;
                var shoulder = s.chest + s.chestTurn * new Vector3(ShoulderOff.x * e, ShoulderOff.y, ShoulderOff.z);
                var hand = k == 0 ? s.handL : s.handR;
                var bow = k == 0 ? s.elbowL : s.elbowR;
                var far0 = hand;
                Reach(shoulder, ref far0, UpperArm, ForeArm, bow, out var elbow);
                // further than an arm is long: it grows, and what was an elbow becomes a long bend
                float need = (hand - shoulder).magnitude, grown = Mathf.Clamp01((need / (UpperArm + ForeArm) - .97f) / .5f);
                var side0 = bow - (hand - shoulder) * (Vector3.Dot(bow, hand - shoulder) / Mathf.Max(need * need, 1e-4f));
                side0 = side0.sqrMagnitude > 1e-6f ? side0.normalized : Vector3.zero;
                var g1 = shoulder + (hand - shoulder) * .30f + side0 * (.10f + .10f * need) + Vector3.up * (.05f * need);
                var g2 = shoulder + (hand - shoulder) * .72f + side0 * (.05f + .05f * need) - Vector3.up * (.02f * need);
                Vector3 On(float t)
                {
                    float q = t * 2f;
                    var bent = q <= 1f ? Vector3.Lerp(shoulder, elbow, q) : Vector3.Lerp(elbow, hand, q - 1f);
                    return grown <= 0f ? bent : Vector3.Lerp(bent, Bezier(shoulder, g1, g2, hand, t), grown);
                }
                var pole = Vector3.Cross(hand - shoulder, side0);
                for (int i = 0; i < Links; i++)
                {
                    var p0 = On(i / (float)Links);
                    var p3 = On((i + 1f) / Links);
                    float l = (p3 - p0).magnitude / ((i < Links / 2 ? UpperArm : ForeArm) / (Links * .5f));
                    float w = Mathf.Clamp(1f / Mathf.Sqrt(Mathf.Max(l, .2f)), .50f, 1f);
                    Put(o + Arm + i, p0, Limb(p3 - p0, pole, s.chestTurn), new Vector3(w, w, Mathf.Max(l, .2f)));
                }
                var palm = k == 0 ? s.palmL : s.palmR;
                Put(o + Hand, hand, palm, Vector3.one);
                for (int n = 0; n < Fingers; n++)
                {
                    FingerAt(n, out var fa, out var fb, out var fc);
                    var side = new Vector3(e, 1f, 1f);
                    fa.Scale(side);
                    fb.Scale(side);
                    fc.Scale(side);
                    // curling: towards the palm (inwards, -x on the right hand)
                    var c1 = Quaternion.AngleAxis(-e * s.curl * (n == 4 ? 40f : 58f), Vector3.up);
                    var c2 = Quaternion.AngleAxis(-e * s.curl * (n == 4 ? 85f : 150f), Vector3.up);
                    var root0 = hand + palm * fa;
                    var knuckle = root0 + palm * (c1 * (fb - fa));
                    Put(o + Finger + n * 2, root0, Limb(palm * (c1 * (fb - fa)), palm * Vector3.up, palm), Vector3.one);
                    Put(o + Finger + n * 2 + 1, knuckle, Limb(palm * (c2 * (fc - fb)), palm * Vector3.up, palm), Vector3.one);
                }
                var hip = s.hips + s.hipsTurn * new Vector3(HipOff.x * e, HipOff.y, HipOff.z);
                var foot = k == 0 ? s.footL : s.footR;
                float tall = Mathf.Max(.5f, s.legs);
                Reach(hip, ref foot, ThighLong * tall, ShinLong * tall, s.knee, out var knee);
                var bend = Vector3.Cross(foot - hip, knee - Vector3.Lerp(hip, foot, .5f));
                Put(o + Thigh, hip, Limb(knee - hip, bend, s.hipsTurn), new Vector3(1f, 1f, tall));
                Put(o + Shin, knee, Limb(foot - knee, bend, s.hipsTurn), new Vector3(1f, 1f, tall));
                Put(o + Foot, foot, k == 0 ? s.soleL : s.soleR, Vector3.one);
            }
            maw.Lay(this, s);
        }

        private void Put(int i, Vector3 at, Quaternion turn, Vector3 size)
        {
            b[i].SetPositionAndRotation(at, turn);
            b[i].localScale = size;
        }
    }

    public static string Name(int i)
    {
        if (i < Sides)
        {
            return i == Hips ? "Hips" : i == Spine ? "Spine" : i == Chest ? "Chest" : i == Head ? "Head" : i == Wheel ? "WheelAt" : "Neck" + (i - Neck);
        }
        int k = (i - Sides) / PerSide, q = (i - Sides) % PerSide;
        string s = k == 0 ? "L" : "R";
        return (q < Hand ? "Arm" + q : q == Hand ? "Hand" : q == Thigh ? "Thigh" : q == Shin ? "Shin" : q == Foot ? "Foot" : "Finger" + (q - Finger)) + s;
    }

    private static Quaternion Limb(Vector3 along, Vector3 pole, Quaternion otherwise)
    {
        if (along.sqrMagnitude < 1e-8f)
        {
            return otherwise;
        }
        return Quaternion.LookRotation(along, pole.sqrMagnitude > 1e-8f ? pole : otherwise * Vector3.right);
    }

    /// Two bones from a to b (b is pulled in when it is too far), the joint pushed towards "to".
    public static void Reach(Vector3 a, ref Vector3 b, float l0, float l1, Vector3 to, out Vector3 joint)
    {
        var d = b - a;
        float m = d.magnitude, most = (l0 + l1) * .998f;
        if (m > most)
        {
            b = a + d * (most / m);
            m = most;
            d = b - a;
        }
        m = Mathf.Max(m, .05f);
        var dir = d / Mathf.Max(d.magnitude, 1e-5f);
        float along = Mathf.Clamp((l0 * l0 - l1 * l1 + m * m) / (2f * m), -l0, l0), off = Mathf.Sqrt(Mathf.Max(0f, l0 * l0 - along * along));
        var side = to - dir * Vector3.Dot(to, dir);
        joint = a + dir * along + (side.sqrMagnitude > 1e-8f ? side.normalized : Vector3.zero) * off;
    }

    public static Vector3 Bezier(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float t)
    {
        float s = 1f - t;
        return s * s * s * a + 3f * s * s * t * b + 3f * s * t * t * c + t * t * t * d;
    }

    public static Vector3 Tangent(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float t)
    {
        float s = 1f - t;
        var v = 3f * s * s * (b - a) + 6f * s * t * (c - b) + 3f * t * t * (d - c);
        return v.sqrMagnitude > 1e-6f ? v.normalized : Vector3.up;
    }

    /// The hand hangs down, its back outwards.
    public static Quaternion Hang(int side, Quaternion body, Vector3 down) => Quaternion.LookRotation(down, body * Vector3.forward);

    /// <summary>Standing upright with the arms hanging, mouth shut: what the model is built round.</summary>
    public static Stance Rest()
    {
        var q = Quaternion.identity;
        return new Stance
        {
            hips = HipsAt, chest = ChestAt, head = HeadAt, hipsTurn = q, chestTurn = q, headTurn = q,
            handL = RestHand(0), handR = RestHand(1), footL = RestAnkle(0), footR = RestAnkle(1),
            palmL = Hang(0, q, RestHand(0) - RestElbow(0)), palmR = Hang(1, q, RestHand(1) - RestElbow(1)), soleL = q, soleR = q,
            elbowL = new Vector3(-.3f, 0f, -1f), elbowR = new Vector3(.3f, 0f, -1f), knee = Vector3.forward, legs = 1f, gulp = -1f,
            maw = new MawShape { drop = .012f, wide = .075f, turn = q, facing = q },
        };
    }

    /// <summary>
    /// The skin of the mouth, laid anew every frame: lips, the pouch that hangs from them back to the neck and the body, and the dark inside.
    /// As a passage the pouch spreads into a mound that fills a walled-up doorway.
    /// </summary>
    public sealed class Maw
    {
        private const int Round = 56, Out = 11, In = 4;
        private Mesh mesh;
        private readonly Vector3[] v = new Vector3[Round * (Out + 1) + Round * (In + 1) + 1];
        private readonly Vector2[] uv = new Vector2[Round * (Out + 1) + Round * (In + 1) + 1];
        /// Middle of the opening in the world, for whoever walks into it.
        public Vector3 Middle { get; private set; }

        public Mesh Make()
        {
            mesh = new Mesh { name = "Maw" };
            mesh.MarkDynamic();
            mesh.vertices = v;
            mesh.uv = uv;
            mesh.subMeshCount = 2;
            var a = new int[Round * Out * 6 + Round * 6];
            int n = 0;
            void Quad(int[] t, int p, int q, int r, int s)
            {
                t[n++] = p;
                t[n++] = q;
                t[n++] = r;
                t[n++] = q;
                t[n++] = s;
                t[n++] = r;
            }
            for (int k = 0; k < Out; k++)
            {
                for (int i = 0; i < Round; i++)
                {
                    int j = (i + 1) % Round;
                    Quad(a, k * Round + i, (k + 1) * Round + i, k * Round + j, (k + 1) * Round + j);
                }
            }
            int o = Round * (Out + 1);
            for (int i = 0; i < Round; i++)
            {
                int j = (i + 1) % Round;
                Quad(a, o + Round + i, o + i, o + Round + j, o + j);
            }
            mesh.SetTriangles(a, 0);
            var b = new int[Round * (In - 1) * 6 + Round * 3];
            n = 0;
            for (int k = 1; k < In; k++)
            {
                for (int i = 0; i < Round; i++)
                {
                    int j = (i + 1) % Round;
                    Quad(b, o + (k + 1) * Round + i, o + k * Round + i, o + (k + 1) * Round + j, o + k * Round + j);
                }
            }
            for (int i = 0; i < Round; i++)
            {
                b[n++] = o + (In + 1) * Round;
                b[n++] = o + In * Round + i;
                b[n++] = o + In * Round + (i + 1) % Round;
            }
            mesh.SetTriangles(b, 1);
            mesh.bounds = new Bounds(new Vector3(0f, 1.5f, 0f), Vector3.one * 16f);
            return mesh;
        }

        private static float Pow(float x, float e) => Mathf.Sign(x) * Mathf.Pow(Mathf.Abs(x), e);

        private static Vector3 Along(Vector3[] line, float metres)
        {
            for (int i = 0; i + 1 < line.Length; i++)
            {
                float d = Vector3.Distance(line[i], line[i + 1]);
                if (metres <= d || i + 2 == line.Length)
                {
                    return Vector3.Lerp(line[i], line[i + 1], metres / Mathf.Max(d, 1e-4f));
                }
                metres -= d;
            }
            return line[0];
        }

        internal void Lay(Body body, Stance s)
        {
            if (mesh == null)
            {
                return;
            }
            var m = s.maw;
            float arch = Mathf.Clamp01(m.arch);
            var zero = body.root.position;
            var lip = s.head + s.headTurn * MouthOff;
            var right = Vector3.Slerp(m.turn * Vector3.right, m.facing * Vector3.right, arch);
            var up = Vector3.Slerp(m.turn * Vector3.up, Vector3.up, arch);
            var fwd = Vector3.Cross(right, up).normalized;
            float open = Mathf.Clamp01(m.drop / .5f);
            // the jaw takes the chin down with it
            lip += s.headTurn * new Vector3(0f, -.075f, .02f) * open;
            float e = Mathf.Lerp(1f, .40f, arch), top = Mathf.Lerp(.068f, Mathf.Max(.13f, m.wide * Mathf.Lerp(.30f, .60f, arch)), Mathf.Clamp01(m.drop / .9f));
            Middle = lip - up * m.drop * .5f;
            for (int i = 0; i < Round; i++)
            {
                float a = i * 2f * Mathf.PI / Round, cx = Mathf.Sin(a), cy = Mathf.Cos(a), sx = Pow(cx, e), sy = Pow(cy, e), t = (1f - sy) * .5f;
                float half = Mathf.Lerp(top, m.wide, Mathf.SmoothStep(0f, 1f, t / Mathf.Lerp(.62f, .42f, arch)));
                // closed, the corners of the mouth hang a little
                float frown = -.026f * cx * cx * (1f - open);
                float bow = Mathf.Sin(Mathf.PI * t) * Mathf.Lerp(.02f, .10f, open) * (1f - arch) - .055f * cx * cx * (1f - open);
                var plane = lip - up * (m.drop * t - frown) + right * (half * sx) + fwd * bow;
                if (arch > 0f)
                {
                    // the lower lip lies on the floor, a little ahead of the face
                    plane += fwd * (.16f * t * arch) + right * (.03f * Mathf.Sin(t * 9f + 1.3f) * sx * arch);
                }
                var away = (right * (sx * Mathf.Max(.2f, m.drop)) + up * (sy * Mathf.Max(.08f, m.wide) * 1.2f)).normalized;
                float thick = Mathf.Lerp(.006f, .055f, open) * (1f + .6f * arch);
                // where the pouch ends: inside the body, or as the edge of the mound
                float path = t * Mathf.Min(m.drop, 2.6f) * .92f;
                float girth = Mathf.Lerp(.055f, .13f, Mathf.Clamp01(path / .5f)) + .12f * Mathf.Clamp01((path - .7f) / .6f);
                var end = Along(body.line, path) + right * (girth * sx) + (arch < .999f ? s.headTurn * new Vector3(0f, -.05f, .02f) * (1f - t) : Vector3.zero);
                if (arch > 0f)
                {
                    float rim = Mathf.Lerp(1f, .93f + .07f * Mathf.Sin(a * 5f + 2f), .8f);
                    var mound = m.foot + m.facing * new Vector3(m.half * Pow(cx, .50f) * rim, m.high * (.5f + .5f * Pow(cy, .50f)) - .02f, -m.deep);
                    end = Vector3.Lerp(end, mound, Mathf.SmoothStep(0f, 1f, arch));
                }
                float fold = Mathf.Sin(a * 9f + 1.7f * Mathf.Sin(a * 3f)) * .6f + Mathf.Sin(a * 19f + 2f) * .4f, breath = Mathf.Sin(m.time * .9f + t * 2f);
                float mirror = Mathf.Abs(Mathf.PI - a) / Mathf.PI;
                for (int k = 0; k <= Out; k++)
                {
                    Vector3 p;
                    float dark;
                    if (k == 0)
                    {
                        p = plane;
                        dark = .72f;
                    }
                    else if (k == 1)
                    {
                        p = plane + away * thick * .55f + fwd * thick * .75f;
                        dark = .42f + .24f * arch;
                    }
                    else if (k == 2)
                    {
                        p = plane + away * thick * 1.45f + fwd * thick * .45f;
                        dark = .20f + .36f * arch;
                    }
                    else
                    {
                        float q = (k - 2f) / (Out - 2f);
                        var p0 = plane + away * thick * 1.45f + fwd * thick * .45f;
                        // the skin leaves the lip forwards and falls back
                        var c = Vector3.Lerp(p0, end, .42f) + fwd * Mathf.Lerp(.05f * open, .26f, arch) + away * (.05f * open + .10f * arch);
                        p = (1f - q) * (1f - q) * p0 + 2f * q * (1f - q) * c + q * q * end;
                        float bump = Mathf.Sin(Mathf.PI * Mathf.Clamp01(q * 1.05f));
                        p += (fwd * .8f + away * .2f) * (fold * bump * Mathf.Lerp(.012f * open, .075f, arch) + breath * bump * .018f * arch);
                        dark = Mathf.Lerp(.16f, .10f + .10f * fold, bump) + arch * (.40f - .16f * fold) + .40f * arch * Mathf.SmoothStep(0f, 1f, (q - .55f) / .45f) + .25f * arch * Mathf.SmoothStep(.72f, 1f, t);
                    }
                    if (arch > .5f)
                    {
                        // the floor
                        p.y = Mathf.Max(p.y, m.foot.y + .012f * (1f + k % 2));
                    }
                    v[k * Round + i] = p - zero;
                    uv[k * Round + i] = new Vector2(mirror * 3f + k * .013f, Mathf.Clamp(dark, .02f, .98f));
                }
                int o = Round * (Out + 1);
                float back = Mathf.Lerp(Mathf.Min(.15f, m.drop * .4f), .20f, arch);
                for (int k = 0; k <= In; k++)
                {
                    float q = k / (float)In;
                    var p = plane - fwd * (back * Mathf.Lerp(q, Mathf.Sqrt(q), .5f)) + (Middle - plane) * (q * q * Mathf.Lerp(.55f, .10f, arch));
                    if (arch > .5f)
                    {
                        p.y = Mathf.Max(p.y, m.foot.y + .010f);
                    }
                    v[o + k * Round + i] = p - zero;
                    uv[o + k * Round + i] = new Vector2(mirror * 3f, Mathf.Lerp(.74f, .97f, q));
                }
            }
            v[v.Length - 1] = Middle - fwd * Mathf.Lerp(Mathf.Min(.15f, m.drop * .4f), .20f, arch) - zero;
            uv[v.Length - 1] = new Vector2(.5f, .97f);
            mesh.vertices = v;
            mesh.uv = uv;
            mesh.RecalculateNormals();
        }
    }
}

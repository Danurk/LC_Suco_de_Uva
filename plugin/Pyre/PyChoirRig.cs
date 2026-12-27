using UnityEngine;

/// <summary>
/// The bones of The Choir: a back that follows where the chest has been, four necks and four heads with jaws. Shared with the Unity project
/// (copied to Assets/Editor by tools/unity.sh): the model is built round the rest pose made here, and pictures and game move it the same way.
/// Everything that is decided (where a head wants to be, how wide its jaw stands open) comes from outside.
/// </summary>
public static class PyChoirRig
{
    public const int Spine = 10, Heads = 4, Neck = 4;
    /// Metres between two bones of the back.
    public const float Gap = 0.95f;
    /// Height over the ground and thickness of the back, from the chest to the tail.
    public static readonly float[] High = { 1.62f, 1.72f, 1.62f, 1.42f, 1.18f, 0.96f, 0.76f, 0.58f, 0.42f, 0.30f };
    public static readonly float[] Thick = { 1.12f, 1.30f, 1.26f, 1.12f, 0.96f, 0.80f, 0.62f, 0.45f, 0.28f, 0.12f };
    /// Where a neck leaves the chest and where its head rests (seen from the ground under the chest, looking along +z), and how large the head is.
    public static readonly Vector3[] Root = { new Vector3(-.38f, 2.15f, .15f), new Vector3(.50f, 1.85f, .25f), new Vector3(-.68f, 1.35f, .25f), new Vector3(.45f, 1.15f, .35f) };
    public static readonly Vector3[] Seat = { new Vector3(-.62f, 3.45f, 1.35f), new Vector3(1.22f, 2.62f, 1.75f), new Vector3(-1.52f, 1.62f, 1.85f), new Vector3(.92f, 1.22f, 2.35f) };
    public static readonly float[] Size = { .86f, .94f, 1.14f, 1.0f };
    /// Asleep: the heads lie round the body, each looking another way (degrees from ahead), metres from the chest.
    public static readonly float[] LieYaw = { -98f, 76f, -34f, 26f }, LieFar = { 2.15f, 2.2f, 2.45f, 2.5f };
    /// The mouth in a head of size 1: middle of the jaws, seen from the joint.
    public static readonly Vector3 Mouth = new Vector3(0f, -.02f, 1.35f);
    /// From the joint to the ground when a head lies on its jaw.
    public const float Chin = .56f;

    /// When each voice sings (second it begins, how long), in the two loops of tools/pyre/gen_choir.py.
    public const float CalmLoop = 24f, HuntLoop = 12f;
    public static readonly Vector2[][] Calm =
    {
        new[] { new Vector2(0f, 9.6f), new Vector2(12.4f, 10f) }, new[] { new Vector2(1.4f, 8.4f), new Vector2(12f, 5.6f), new Vector2(18.8f, 4f) },
        new[] { new Vector2(3f, 7f), new Vector2(13.4f, 8.2f) }, new[] { new Vector2(5f, 6.4f), new Vector2(14.6f, 3.8f), new Vector2(19.6f, 3.4f) },
    };
    public static readonly Vector2[][] Hunt =
    {
        new[] { new Vector2(0f, 5f), new Vector2(6f, 5.2f) }, new[] { new Vector2(.3f, 3.5f), new Vector2(4.4f, 3.1f), new Vector2(8.2f, 3.3f) },
        new[] { new Vector2(.1f, 2.3f), new Vector2(3f, 2.6f), new Vector2(6.2f, 2.4f), new Vector2(9.2f, 2.3f) },
        new[] { new Vector2(0f, 1.9f), new Vector2(2.4f, 2.1f), new Vector2(5f, 2.1f), new Vector2(7.6f, 1.9f), new Vector2(10f, 1.6f) },
    };
    /// The voices, deepest first, belong to these heads: the largest head has the deepest one.
    public static readonly int[] VoiceOf = { 2, 1, 0, 3 };

    /// 0..1: how much a voice sings at this second of its loop.
    public static float Sings(Vector2[] when, float second, float swell)
    {
        float most = 0f;
        foreach (var w in when)
        {
            float t = second - w.x;
            most = Mathf.Max(most, Mathf.Clamp01(t / swell) * Mathf.Clamp01((w.y + .4f - t) / .55f));
        }
        return most * most * (3f - 2f * most);
    }

    public sealed class Body
    {
        public readonly Transform root;
        public readonly Transform[] spine = new Transform[Spine], head = new Transform[Heads], jaw = new Transform[Heads], mane = new Transform[Heads], tip = new Transform[Heads];
        public readonly Transform[][] neck = new Transform[Heads][];
        private readonly Vector3[] lag = new Vector3[Heads];
        private bool lagging;

        public Body(Transform root)
        {
            this.root = root;
            for (int i = 0; i < Spine; i++)
            {
                spine[i] = Bone("S" + i);
            }
            for (int k = 0; k < Heads; k++)
            {
                neck[k] = new Transform[Neck];
                for (int i = 0; i < Neck; i++)
                {
                    neck[k][i] = Bone("N" + k + i);
                }
                head[k] = Bone("H" + k);
                jaw[k] = Bone("J" + k);
                mane[k] = Bone("M" + k);
                tip[k] = Bone("T" + k);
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

        public Transform[] Bones()
        {
            var l = new System.Collections.Generic.List<Transform>(spine);
            for (int k = 0; k < Heads; k++)
            {
                l.AddRange(neck[k]);
                l.Add(head[k]);
                l.Add(jaw[k]);
                l.Add(mane[k]);
                l.Add(tip[k]);
            }
            return l.ToArray();
        }

        public static int HeadBone(int k) => Spine + k * (Neck + 4) + Neck;

        /// <summary>
        /// ground: the ground under each bone of the back, chest first. flat 0..1: how far it has let itself down. time: for its breath.
        /// at/turn: the joint and the look of each head. open: degrees. dt 0 = a still picture.
        /// </summary>
        public void Pose(Vector3[] ground, float flat, float time, Vector3[] at, Quaternion[] turn, float[] open, float dt)
        {
            for (int i = 0; i < Spine; i++)
            {
                float breath = 1f + .035f * Mathf.Sin(time * 1.15f - i * .55f);
                float y = High[i] * Mathf.Lerp(1f, .52f, flat) * breath + (i == 0 ? 0f : .10f * Mathf.Sin(time * .9f - i * .8f) * (1f - flat));
                var side = i == 0 ? Vector3.zero : Vector3.Cross(Vector3.up, Along(ground, i)) * (.05f * i * Mathf.Sin(time * .7f - i * .62f) * (1f - flat));
                spine[i].position = ground[i] + Vector3.up * y + side;
                spine[i].localScale = new Vector3(1f + .16f * flat, 1f - .22f * flat, 1f) * breath;
            }
            for (int i = 0; i < Spine; i++)
            {
                var d = spine[Mathf.Max(i - 1, 0)].position - spine[Mathf.Min(i + 1, Spine - 1)].position;
                spine[i].rotation = d.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(d, Vector3.up) : root.rotation;
            }
            var ahead = Quaternion.LookRotation(Along(ground, 0), Vector3.up);
            for (int k = 0; k < Heads; k++)
            {
                var from = ground[0] + ahead * new Vector3(Root[k].x, Root[k].y * Mathf.Lerp(1f, .5f, flat), Root[k].z);
                var look = turn[k] * Vector3.forward;
                float far = (at[k] - from).magnitude, rest = (Seat[k] - Root[k]).magnitude;
                var b = from + (ahead * Vector3.forward * .55f + (at[k] - from).normalized * .45f) * far * .42f;
                var c = at[k] - look * Mathf.Min(far * .5f, 1.6f);
                // the further it reaches, the thinner it gets
                float thin = Mathf.Clamp(Mathf.Sqrt(rest / Mathf.Max(far, .1f)), .5f, 1.12f);
                for (int i = 0; i < Neck; i++)
                {
                    float t = i / (float)Neck;
                    neck[k][i].SetPositionAndRotation(Bezier(from, b, c, at[k], t), Quaternion.LookRotation(Tangent(from, b, c, at[k], t), Vector3.up));
                    float s = Mathf.Lerp(1f, thin, Mathf.Clamp01(t * 2.5f));
                    neck[k][i].localScale = new Vector3(s, s, 1f);
                }
                head[k].SetPositionAndRotation(at[k], turn[k]);
                jaw[k].SetPositionAndRotation(at[k] + turn[k] * (JawAt * Size[k]), turn[k] * Quaternion.Euler(open[k], 0f, 0f));
                // the hair behind a head comes after it
                var hang = at[k] - look * (1.75f * Size[k]) + Vector3.up * (.18f - .5f * flat) + new Vector3(Mathf.Sin(time * 1.3f + k * 2f), Mathf.Sin(time * 1.7f + k), Mathf.Cos(time * 1.1f + k * 3f)) * .10f;
                lag[k] = dt <= 0f || !lagging || (lag[k] - hang).sqrMagnitude > 64f ? hang : Vector3.Lerp(lag[k], hang, 1f - Mathf.Exp(-dt * 5.5f));
                var nape = at[k] + turn[k] * (new Vector3(0f, .30f, -.05f) * Size[k]);
                var back = lag[k] - nape;
                mane[k].SetPositionAndRotation(nape + back * .4f, Quaternion.LookRotation(-back.normalized, turn[k] * Vector3.up));
                tip[k].SetPositionAndRotation(lag[k], mane[k].rotation);
            }
            lagging = true;
        }

        private static Vector3 Along(Vector3[] g, int i)
        {
            var d = g[Mathf.Max(i - 1, 0)] - g[Mathf.Min(i + 1, Spine - 1)];
            d.y *= .5f;
            return d.sqrMagnitude > 1e-6f ? d.normalized : Vector3.forward;
        }
    }

    /// A mouth that opens lifts its upper half as well, and stays out of the ground.
    public static void Settle(ref Vector3 at, ref Quaternion turn, float open, float size, float ground, bool lying)
    {
        turn *= Quaternion.Euler(-open * (lying ? .5f : .38f), 0f, 0f);
        if (ground < -900f)
        {
            return;
        }
        // the end of the lower jaw
        var end = at + turn * (JawAt * size + Quaternion.Euler(open, 0f, 0f) * new Vector3(0f, -.30f, 2.05f) * size);
        float need = ground + (lying ? .03f : .22f) - Mathf.Min(end.y, at.y - .50f * size);
        if (need > 0f || lying)
        {
            at.y += need;
        }
    }

    /// The hinge of the jaw, in a head of size 1.
    public static readonly Vector3 JawAt = new Vector3(0f, -.06f, .02f);

    public static Vector3 Bezier(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float t)
    {
        float s = 1f - t;
        return s * s * s * a + 3f * s * s * t * b + 3f * s * t * t * c + t * t * t * d;
    }

    public static Vector3 Tangent(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float t)
    {
        float s = 1f - t;
        var v = 3f * s * s * (b - a) + 6f * s * t * (c - b) + 3f * t * t * (d - c);
        return v.sqrMagnitude > 1e-6f ? v.normalized : Vector3.forward;
    }

    /// The pose the model is built round: on flat ground, looking along +z, mouths shut.
    public static void Rest(Body b)
    {
        var g = new Vector3[Spine];
        for (int i = 0; i < Spine; i++)
        {
            g[i] = new Vector3(0f, 0f, -i * Gap);
        }
        var q = new Quaternion[Heads];
        for (int k = 0; k < Heads; k++)
        {
            q[k] = Quaternion.identity;
        }
        b.Pose(g, 0f, 0f, (Vector3[])Seat.Clone(), q, new float[Heads], 0f);
    }
}

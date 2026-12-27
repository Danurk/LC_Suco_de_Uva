using UnityEngine;

/// <summary>
/// Look of the moon 113 Halcyon for a given time of day. Shared with the Unity project (copied to Assets/Editor by tools/unity.sh)
/// so the editor previews and the game show the same thing. t = normalizedTimeOfDay: 0 = 6 AM, 1 = midnight.
/// </summary>
public static class HcLook
{
    public struct Look
    {
        public Vector4 phase;          // day, dusk, night weights + luminance of white
        public Vector3 sun;            // direction towards the sun (or the faint night light)
        public Color sunColor; public float sunLux, glint;
        public Color top, mid, low;    // gradient sky (ambient light only, the visible sky is the dome)
        public Color fog; public float fogDist;
        public float sea;              // tide, 0 low .. 1 high
        public float moon, wake;       // the moon with the face: 0 far away over the sea .. 1 right above the lagoon; eyes 0 closed .. 1 open
        public float haze;             // metres of air until the sky has swallowed half of it
    }
    static float S(float a, float b, float x) { x = Mathf.Clamp01((x - a) / (b - a)); return x * x * (3 - 2 * x); }
    static Color Mix(Look l, Color d, Color u, Color n) => d * l.phase.x + u * l.phase.y + n * l.phase.z;

    public static Look Eval(float t)
    {
        var l = new Look(); float night = S(.655f, .775f, t), day = 1 - S(.50f, .645f, t); l.phase = new Vector4(day, Mathf.Max(0, 1 - day - night), night, 2.5f);
        // the sun rises in the east (behind the walk to the temple) and goes down behind the temple
        float a = Mathf.InverseLerp(.0f, .70f, t); float el = Mathf.Lerp(24, 66, Mathf.Sin(a * Mathf.PI)) * (1 - S(.36f, .70f, t)) + 3.5f * S(.36f, .70f, t); float az = Mathf.Lerp(62, 292, S(0, 1, a));
        bool moon = t > .705f; if (moon) { el = 58; az = 200; }
        l.sun = Quaternion.Euler(-el, az, 0) * Vector3.forward;
        l.sunColor = moon ? new Color(.40f, .62f, .85f) : Color.Lerp(new Color(1f, .965f, .90f), new Color(1f, .50f, .24f), S(.44f, .62f, t));
        l.sunLux = moon ? .95f * S(.71f, .80f, t) : Mathf.Lerp(15f, 6f, S(.45f, .62f, t)) * (1 - S(.645f, .705f, t)); l.glint = moon ? .15f : 2.6f;
        l.top = Mix(l, new Color(.68f, 1.02f, 1.60f), new Color(.30f, .26f, .52f), new Color(.034f, .075f, .125f));
        l.mid = Mix(l, new Color(.95f, 1.35f, 1.65f), new Color(.80f, .46f, .42f), new Color(.045f, .095f, .135f));
        l.low = Mix(l, new Color(.72f, .82f, .70f), new Color(.30f, .22f, .22f), new Color(.018f, .035f, .045f));
        l.fog = Mix(l, new Color(1.25f, 2.0f, 2.45f), new Color(1.35f, .72f, .62f), new Color(.018f, .052f, .075f)); l.fogDist = Mathf.Lerp(Mathf.Lerp(900, 420, l.phase.y), 150, l.phase.z);
        l.sea = S(.42f, .90f, t); l.moon = 1 - Mathf.Pow(1 - Mathf.Clamp01(t / .97f), 1.35f); l.wake = S(.62f, .72f, t); l.haze = Mathf.Lerp(820f, 1500f, l.phase.z); return l;
    }

    /// <summary>Radius of the moon with the face, and where it hangs in the morning (far out behind the temple).</summary>
    public const float MoonR = 34f;
    public static readonly Vector3 MoonFar = new Vector3(-700, 392, 170);
    static float Box(Vector2 p, float x, float z, float hx, float hz) => new Vector2(Mathf.Max(0, Mathf.Abs(p.x - x) - hx), Mathf.Max(0, Mathf.Abs(p.y - z) - hz)).magnitude;

    /// <summary>near: 0 = far out, 1 = above its shadow. dive: 1 = right over the water (higher where palms and the temple stand).</summary>
    public static Vector3 MoonAt(float near, float dive, Vector2 shadow, float seaY)
    {
        float land = Mathf.Min(Box(shadow, -153, -12, 45, 23), Mathf.Min(new Vector2(shadow.x - 8, shadow.y + 14).magnitude - 52, Mathf.Min(new Vector2(shadow.x - 96, shadow.y + 20).magnitude - 18, new Vector2(shadow.x + 68, shadow.y - 68).magnitude - 12)));
        var over = new Vector3(shadow.x, seaY + MoonR + 48, shadow.y); var p = Vector3.Lerp(MoonFar, over, near);
        return Vector3.Lerp(p, new Vector3(shadow.x, seaY + MoonR + 17 + 7 * (1 - S(6, 34, land)), shadow.y), S(0, 1, dive));
    }

    /// <summary>How it is turned: at the point it looks at, in the strike with the mouth in front.</summary>
    public static Quaternion MoonAim(Vector3 dir, Vector3 up, float dive) => Quaternion.LookRotation(dir, up) * Quaternion.Euler(-17 * S(0, 1, dive), 0, 0);

    /// <summary>Values the moon, the water that mirrors it and its shadow are drawn from. eyes and mouth: 0 closed, 1 open.</summary>
    public static void Moon(Transform face, float eyes, float mouth, Look l)
    {
        var p = face.position; Shader.SetGlobalVector("_HcMoonP", new Vector4(p.x, p.y, p.z, face.localScale.x)); Shader.SetGlobalVector("_HcMoonK", new Vector4(eyes, mouth, l.haze, 0));
        Shader.SetGlobalVector("_HcMoonX", face.right); Shader.SetGlobalVector("_HcMoonY", face.up); Shader.SetGlobalVector("_HcMoonZ", face.forward);
    }

    /// Lux of the shadowless fill light.
    public static float Indirect(Look l) => .6f * l.phase.x + .34f * l.phase.y + .10f * l.phase.z;

    /// Global values read by the Halcyon shaders.
    public static void Shaders(Look l, float time)
    {
        Shader.SetGlobalVector("_HcPhase", l.phase); Shader.SetGlobalVector("_HcSun", new Vector4(l.sun.x, l.sun.y, l.sun.z, l.glint)); Shader.SetGlobalVector("_HcWind", new Vector4(time * .0011f, time * .0004f, time, 0));
    }
}

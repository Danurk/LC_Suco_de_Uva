using UnityEngine;

/// <summary>
/// Look of the Gallifrey moon (code name Galli) for a time of day. Shared with the Unity project (copied to Assets/Editor by tools/unity.sh)
/// so the editor previews and the game show the same thing. t = normalizedTimeOfDay: 0 = 6 AM, 1 = midnight.
/// The user's wish: the day begins in the gold of a late afternoon and turns violet earlier than on the other moons.
/// </summary>
public static class GaLook
{
    public struct Look
    {
        public Vector4 phase;          // gold, violet dusk, night weights + luminance of white
        public Vector3 disc;           // where the great sun stands in the sky
        public Vector3 sun;            // direction towards the light that throws the shadows
        public Vector3 fillDir; public Color fillColor;
        public Color sunColor; public float sunLux, fill;
        public bool moon;              // the copper moon throws the light: without a glint of its own, it would sparkle on every tile
        public Color top, mid, low;    // gradient sky (ambient light only, the visible sky is the dome)
        public Color fog; public float fogStart, fogRange, fogTop, fogUneven;
        public float glow;             // lines, lamps and the beam
        public float windows;          // light behind the windows
        public float post, contrast, sat;
    }
    static float S(float a, float b, float x) { x = Mathf.Clamp01((x - a) / (b - a)); return x * x * (3 - 2 * x); }
    static Color Mix(Look l, Color d, Color u, Color n) => d * l.phase.x + u * l.phase.y + n * l.phase.z;
    static float Mix(Look l, float d, float u, float n) => d * l.phase.x + u * l.phase.y + n * l.phase.z;

    /// The gold begins to go (about noon), all is violet (about 3 PM), night falls (5 to 8 PM).
    public const float Turn = .33f, Violet = .50f, Fall = .62f, Night = .78f;
    /// Middle of the city, height of the sea of cloud below the bridge.
    public static readonly Vector3 City = new Vector3(-880, 0, 0); public const float Cloud = -40f;

    static Vector3 Dir(float az, float el) => Quaternion.Euler(-el, az, 0) * Vector3.forward;

    public static Look Eval(float t)
    {
        var l = new Look(); float dusk = S(Turn, Violet, t), night = S(Fall, Night, t);
        l.phase = new Vector4(1 - dusk, dusk * (1 - night), night, 1f); l.phase.w = Mix(l, 1.45f, 1.35f, 1.30f);
        // the great sun rests on the mountains south of the Citadel, sinks, and is gone at night; its light comes from a little higher
        float az = Mathf.Lerp(228, 236, S(0, .7f, t)), el = Mathf.Lerp(Mathf.Lerp(21f, 16f, S(.05f, Turn, t)), 8f, dusk) - 22f * S(Violet, Night, t);
        l.disc = Dir(az, el);
        var day = Dir(az, Mathf.Max(el, 6) + 9); var moon = Dir(318, 38); // at night the copper moon
        float swap = S(Fall + .02f, Night - .04f, t); l.sun = Vector3.Slerp(day, moon, swap > .5f ? 1 : 0).normalized; l.moon = swap > .5f;
        float dip = 1 - .92f * (1 - Mathf.Abs(swap * 2 - 1)); // hardly any direct light while it changes sides
        l.sunColor = Mix(l, new Color(1f, .84f, .62f), new Color(1f, .50f, .36f), new Color(.66f, .60f, 1f));
        l.sunLux = Mix(l, 9.2f, 3.4f, 1.15f) * dip; l.fill = Mix(l, 1.9f, .85f, .32f);
        l.fillDir = Dir(az + 165, 38); l.fillColor = Mix(l, new Color(.92f, .78f, .96f), new Color(.62f, .48f, 1f), new Color(.42f, .42f, 1f));
        l.top = Mix(l, new Color(1.10f, .72f, .92f), new Color(.40f, .28f, .74f), new Color(.115f, .110f, .26f));
        l.mid = Mix(l, new Color(1.70f, 1.05f, .66f), new Color(.72f, .36f, .58f), new Color(.150f, .115f, .27f));
        l.low = Mix(l, new Color(.86f, .46f, .30f), new Color(.30f, .16f, .27f), new Color(.060f, .046f, .095f));
        l.fog = Mix(l, new Color(.92f, .55f, .33f), new Color(.34f, .15f, .30f), new Color(.030f, .020f, .055f));
        l.fogStart = Mix(l, 60, 50, 40); l.fogRange = Mix(l, 1500, 1350, 1150); l.fogTop = Mix(l, 210, 200, 170); l.fogUneven = .5f;
        l.glow = Mix(l, 1f, .95f, .80f); l.windows = Mix(l, 1.6f, 3.0f, 2.6f);
        l.post = Mix(l, .10f, .14f, .20f); l.contrast = Mix(l, 12, 13, 12); l.sat = Mix(l, 6, 8, 6); return l;
    }

    /// Global values read by the Galli shaders.
    public static void Shaders(Look l, float time)
    {
        Shader.SetGlobalVector("_DpTime", new Vector4(time, 0, 0, 0)); // the braziers' clock; without it the flames stand still
        Shader.SetGlobalVector("_GaPhase", l.phase); Shader.SetGlobalVector("_GaSun", new Vector4(l.disc.x, l.disc.y, l.disc.z, l.glow)); Shader.SetGlobalColor("_GaFog", l.fog); Shader.SetGlobalVector("_GaFogP", new Vector4(l.fogStart, l.fogRange, l.fogTop, l.fogUneven));
        Shader.SetGlobalVector("_GaWind", new Vector4(time * .0014f, time * .0005f, time, 0)); Shader.SetGlobalVector("_GaCity", new Vector4(City.x, City.y, City.z, Cloud));
    }

    /// Materials with light behind their windows ("GaF" + stone + pattern): their glow follows the day.
    public static void Windows(Look l, System.Collections.Generic.IEnumerable<Material> mats)
    {
        foreach (var m in mats) m.SetColor("_EmissiveColor", Color.white * l.windows);
    }
}

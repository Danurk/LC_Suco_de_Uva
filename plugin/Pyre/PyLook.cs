using UnityEngine;

/// <summary>
/// Look of the lava moon (code name Pyre) for a time of day, and how high the lava stands. Shared with the Unity project (copied to
/// Assets/Editor by tools/unity.sh) so the editor previews and the game show the same thing. t = normalizedTimeOfDay: 0 = 6 AM, 1 = midnight.
/// </summary>
public static class PyLook
{
    public struct Look
    {
        public Vector4 phase;          // ashen day, red dusk, night weights + luminance of white
        public Vector3 sun;            // direction towards the light
        public Vector3 fillDir; public Color fillColor;
        public Color sunColor; public float sunLux, fill;
        public Color top, mid, low;    // gradient sky (ambient light only, the visible sky is the dome)
        public Color fog; public float fogStart, fogRange;
        public float lava;             // height of the lava
        public float heat;             // how brightly it burns
        public float post, contrast, sat;
        public Vector4 day;            // lava as stone, lava as hot water, steam over it, how much steam hangs in the air
    }

    /// What the weather does to the lava: it rises after noon, it rises all day, it is black glass (rain, storm), or hot springs (fog).
    public enum Day { Ash, Eclipse, Rain, Storm, Steam }
    static float S(float a, float b, float x) { x = Mathf.Clamp01((x - a) / (b - a)); return x * x * (3 - 2 * x); }
    static Color Mix(Look l, Color d, Color u, Color n) => d * l.phase.x + u * l.phase.y + n * l.phase.z;
    static float Mix(Look l, float d, float u, float n) => d * l.phase.x + u * l.phase.y + n * l.phase.z;

    /// The lava stands low in the morning, begins to rise after noon and has covered the low road (-12.6) by about 6 PM.
    public const float Low = -15.2f, High = -5.0f, Rise = .40f, Full = .92f;
    /// On eclipsed days it rises from the start, at about the same pace, and ends a hand below the plateau the ship stands on (-2.4).
    public const float Brim = -2.75f, EarlyRise = .03f, EarlyFull = .80f;
    /// Rain only cools the lava near the land: out on the open sea it still burns (x, metres).
    public const float SeaWarm = 114f, SeaBurns = 126f;
    public static bool Glass(Day d) => d == Day.Rain || d == Day.Storm;
    /// The highest it gets on such a day.
    public static float Top(Day d) => d == Day.Eclipse ? Brim : d == Day.Ash ? High : Low;
    public static float Lava(float t, Day d = Day.Ash) => d == Day.Eclipse ? Mathf.Lerp(Low, Brim, S(EarlyRise, EarlyFull, t)) : d == Day.Ash ? Mathf.Lerp(Low, High, S(Rise, Full, t)) : Low;

    public static Look Eval(float t, Day d = Day.Ash)
    {
        // on eclipsed days it is dusk from the start; the lava keeps its own hours
        float clock = t; if (d == Day.Eclipse) t = Mathf.Max(t, .62f + .15f * t);
        var l = Air(t); l.lava = Lava(clock, d);
        if (Glass(d))
        {
            // heavy low clouds, cold light; the glass keeps a last dull glow in its cracks
            float k = d == Day.Storm ? .62f : .80f; l.day = new Vector4(1, 0, .40f, .30f); l.heat *= .07f; l.sunLux *= .30f * k; l.fill *= 1.15f * k;
            var cold = new Color(.80f, .92f, 1.10f); l.sunColor = Color.Lerp(l.sunColor, new Color(.72f, .82f, 1f), .7f); l.top = l.top * cold * k; l.mid = l.mid * cold * k; l.low = l.low * cold * k;
            l.fog = Color.Lerp(l.fog, Grey(l.fog), .75f) * cold * (.78f * k); l.fog.a = 1; l.fogStart *= .7f; l.fogRange *= d == Day.Storm ? .55f : .68f; l.sat -= 8; l.contrast += 3;
        }
        else if (d == Day.Steam)
        {
            // hot springs: pale, soft, the air is full of steam and nothing glows
            l.day = new Vector4(0, 1, 1, 1); l.heat = 0; l.sunLux *= .75f; l.sunColor = Color.Lerp(l.sunColor, new Color(1f, .96f, .88f), .5f); l.fill *= 1.5f;
            l.fog = Mix(l, new Color(.375f, .400f, .395f), new Color(.250f, .205f, .185f), new Color(.040f, .046f, .052f)); l.fogStart = Mix(l, 7, 6, 5); l.fogRange = Mix(l, 74, 66, 56);
            l.mid = Color.Lerp(l.mid, new Color(.80f, .86f, .85f), .35f * l.phase.x); l.low = l.low * 1.25f; l.sat += 6; l.contrast -= 4;
        }
        return l;
    }
    static Color Grey(Color c) { float g = c.grayscale; return new Color(g, g, g, 1); }

    static Look Air(float t)
    {
        var l = new Look(); float dusk = S(.52f, .68f, t), night = S(.74f, .90f, t);
        l.phase = new Vector4(1 - dusk, dusk * (1 - night), night, 1f); l.phase.w = Mix(l, 1.7f, 1.55f, 1.45f);
        l.heat = Mix(l, 1.05f, 1.1f, 1.1f);
        // a dull disc behind the ash; most of the light down here comes from below
        float az = Mathf.Lerp(70, -60, S(0, .8f, t)), el = Mathf.Lerp(Mathf.Lerp(30, 56, S(0, .36f, t)), 20, S(.42f, .78f, t));
        l.sun = Quaternion.Euler(-el, az, 0) * Vector3.forward;
        l.sunColor = Mix(l, new Color(1f, .95f, .90f), new Color(1f, .60f, .38f), new Color(.62f, .66f, .85f));
        l.sunLux = Mix(l, 5.2f, 2.8f, 1.6f); l.fill = Mix(l, 1.0f, .5f, .2f);
        l.fillDir = Quaternion.Euler(-25, az + 160, 0) * Vector3.forward; l.fillColor = Mix(l, new Color(.80f, .84f, .92f), new Color(.70f, .62f, .70f), new Color(.45f, .52f, .75f));
        l.top = Mix(l, new Color(.80f, .81f, .85f), new Color(.31f, .27f, .29f), new Color(.20f, .21f, .27f));
        l.mid = Mix(l, new Color(.84f, .80f, .79f), new Color(.42f, .30f, .26f), new Color(.24f, .215f, .245f));
        l.low = Mix(l, new Color(.40f, .36f, .35f), new Color(.19f, .13f, .11f), new Color(.105f, .09f, .095f));
        l.fog = Mix(l, new Color(.262f, .250f, .250f), new Color(.150f, .096f, .078f), new Color(.030f, .021f, .021f));
        l.fogStart = Mix(l, 22, 16, 12); l.fogRange = Mix(l, 380, 290, 215);
        l.post = Mix(l, .58f, .55f, .52f); l.contrast = Mix(l, 14, 16, 16); l.sat = Mix(l, -4, 0, 0); return l;
    }

    /// Where the map of the lava's glow lies (x, z of its corner, 1/size).
    public const float MapX = -285f, MapZ = -165f, MapW = 396f, MapH = 330f;

    /// Global values read by the Pyre shaders.
    public static void Shaders(Look l, float time)
    {
        Shader.SetGlobalVector("_PyPhase", l.phase); Shader.SetGlobalVector("_PySun", new Vector4(l.sun.x, l.sun.y, l.sun.z, Mathf.Max(l.heat, .85f))); Shader.SetGlobalColor("_PyFog", l.fog); Shader.SetGlobalVector("_PyFogP", new Vector4(l.fogStart, l.fogRange, l.lava, l.heat)); Shader.SetGlobalVector("_PyDay", l.day);
        Shader.SetGlobalVector("_DpTime", new Vector4(time, 0, 0, 0)); // the flames' clock; without it they stand still
        Shader.SetGlobalVector("_PyWind", new Vector4(time * .0016f, time * .0007f, time, 0)); Shader.SetGlobalVector("_PyMapP", new Vector4(MapX, MapZ, 1f / MapW, 1f / MapH));
        Shader.SetGlobalVector("_PyTop", l.top); Shader.SetGlobalVector("_PyMid", l.mid); Shader.SetGlobalVector("_PyLow", l.low); Shader.SetGlobalVector("_PyLit", new Vector4(l.sunLux, l.fill, 0, 0));
    }
}

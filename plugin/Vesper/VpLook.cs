using UnityEngine;

/// <summary>
/// Look of the moon Vesper for a time of day and a place. Shared with the Unity project (copied to Assets/Editor by tools/unity.sh)
/// so the editor previews and the game show the same thing. t = normalizedTimeOfDay: 0 = 6 AM, 1 = midnight.
/// town = 0 out in the field .. 1 in the streets: the fog is thickest there by day.
/// </summary>
public static class VpLook
{
    public struct Look
    {
        public Vector4 phase;          // grey day, red dusk, night weights + luminance of white
        public Vector3 sun;            // direction towards the light behind the clouds
        public Color sunColor; public float sunLux, fill;
        public Color top, mid, low;    // gradient sky (ambient light only, the visible sky is the dome)
        public Color fog; public float fogStart, fogRange, fogTop, fogBanks;
        public float fogCut;           // > 1: the fog closes completely in the distance. The game draws outlines around the faintest contrast, so nothing may be left there
        public float post, contrast, sat;
    }
    static float S(float a, float b, float x) { x = Mathf.Clamp01((x - a) / (b - a)); return x * x * (3 - 2 * x); }
    static Color Mix(Look l, Color d, Color u, Color n) => d * l.phase.x + u * l.phase.y + n * l.phase.z;
    static float Mix(Look l, float d, float u, float n) => d * l.phase.x + u * l.phase.y + n * l.phase.z;

    /// When the siren sounds and the sky starts to burn.
    public const float Turn = .585f, Red = .665f, Night = .80f;

    /// Street lamps: a faint glow in the fog by day, full once the sky turns.
    public static float Lamps(float t) => Mathf.Lerp(.22f, 1f, S(Turn + .01f, Red - .02f, t));

    public static Look Eval(float t, float town)
    {
        var l = new Look(); float red = S(Turn, Red, t), night = S(Night, .93f, t); l.phase = new Vector4(1 - red, red * (1 - night), night, 2.5f); l.phase.w = Mix(l, 1.55f, 2.5f, 2.5f);
        // the light comes from the west, low behind the hospital, once the sky turns
        float az = Mathf.Lerp(150, 292, S(0, .62f, t)), el = Mathf.Lerp(Mathf.Lerp(34, 52, S(0, .3f, t)), 15, S(.45f, Red, t));
        l.sun = Quaternion.Euler(-el, az, 0) * Vector3.forward;
        l.sunColor = Mix(l, new Color(.90f, .92f, 1f), new Color(1f, .46f, .22f), new Color(.80f, .16f, .10f));
        // the day values were tuned inside the game: its outline filter turns a brighter day into a coloured drawing
        l.sunLux = Mix(l, .9f, 11.5f, 1.1f); l.fill = Mix(l, .44f, .8f, .2f);
        l.top = Mix(l, new Color(1.33f, 1.31f, 1.41f), new Color(1.5f, .34f, .20f), new Color(.10f, .026f, .024f));
        l.mid = Mix(l, new Color(1.50f, 1.41f, 1.46f), new Color(2.8f, .95f, .40f), new Color(.13f, .036f, .030f));
        l.low = Mix(l, new Color(.88f, .83f, .82f), new Color(1.2f, .46f, .22f), new Color(.06f, .024f, .022f));
        l.fog = Mix(l, new Color(.555f, .500f, .517f), new Color(.80f, .19f, .055f), new Color(.075f, .015f, .010f));
        l.fogStart = Mix(l, Mathf.Lerp(6, 2, town), Mathf.Lerp(20, 12, town), 5); l.fogRange = Mix(l, Mathf.Lerp(82, 22, town), Mathf.Lerp(260, 150, town), Mathf.Lerp(95, 75, town)); l.fogTop = Mix(l, 30, 36, 34); l.fogBanks = Mix(l, .55f, .6f, .8f);
        l.fogCut = Mix(l, 1.25f, 1f, 1.03f); l.post = Mix(l, .1f, .1f, .1f); l.contrast = Mix(l, 4, 18, 18); l.sat = Mix(l, -38, 4, 4); return l;
    }

    /// The game's foggy weather: its cloud hides what is near, the moon's own fog closes completely behind it and leaves no outline standing.
    /// Its colour is that of the lit cloud, measured in the game (tools/vesper/fog_fit.sh); .725 is what the shader makes of a light that comes from nowhere.
    public static void Murk(ref Look l)
    {
        l.fog = Mix(l, new Color(.672f, .585f, .600f), new Color(1.12f, .315f, .144f), new Color(.073f, .0225f, .0163f)) / Mathf.Lerp(1f, .725f, l.phase.y + l.phase.z);
        l.fogStart = 9f; l.fogRange = 12f; l.fogTop = 60f; l.fogBanks = .25f; l.fogCut = 1.3f; l.sunLux *= .45f; l.sun = Vector3.Lerp(l.sun, Vector3.up, .6f).normalized;
    }

    /// Under a roof (k = 0..1): less light from the sky, and the fog only begins some metres further away, so rooms and the tunnel are dark and clear while the way out glows.
    public static void Cover(ref Look l, float dim, float clear, float k)
    {
        if (k <= 0f)
        {
            return;
        }
        float f = Mathf.Lerp(1f, dim, k);
        l.fill *= f; l.top *= f; l.mid *= f; l.low *= f; l.fogStart += clear * k;
    }

    /// Name of a room volume made by the generator: "VP_Dim_38_9" = 38 % light, fog 9 m further away.
    public static bool Room(string name, out float dim, out float clear)
    {
        dim = 1f; clear = 0f;
        var p = name.Split('_');
        if (p.Length < 4 || p[1] != "Dim" || !int.TryParse(p[2], out int d) || !int.TryParse(p[3], out int c))
        {
            return false;
        }
        dim = d * .01f; clear = c;
        return true;
    }

    /// The two mouths of the tunnel (w of the first is 1 when there is a tunnel); the fog between them gets no daylight.
    public static Vector4 TunnelA, TunnelB;

    /// Global values read by the Vesper shaders.
    public static void Shaders(Look l, float time)
    {
        Shader.SetGlobalVector("_VpPhase", l.phase); Shader.SetGlobalVector("_VpTunA", TunnelA); Shader.SetGlobalVector("_VpTunB", TunnelB); Shader.SetGlobalVector("_VpSun", l.sun); Shader.SetGlobalColor("_VpFog", l.fog); Shader.SetGlobalVector("_VpFogP", new Vector4(l.fogStart, l.fogRange, l.fogTop, l.fogBanks)); Shader.SetGlobalVector("_VpFogQ", new Vector4(l.fogCut, 0, 0, 0)); Shader.SetGlobalVector("_VpWind", new Vector4(time * .0016f, time * .0005f, time, 0));
    }
}

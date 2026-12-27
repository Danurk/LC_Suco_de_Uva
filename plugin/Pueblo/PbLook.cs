using UnityEngine;

/// <summary>
/// Look of the village moon (code name Pueblo) for a time of day. Shared with the Unity project (copied to Assets/Editor by tools/unity.sh)
/// so the editor previews and the game show the same thing. t = normalizedTimeOfDay: 0 = 6 AM, 1 = midnight.
/// </summary>
public static class PbLook
{
    public struct Look
    {
        public Vector4 phase;          // overcast day, last light, night weights + luminance of white
        public Vector3 sun;            // direction towards the light behind the clouds
        public Vector3 fillDir; public Color fillColor;   // light thrown back by the ground and the clouds, from the side away from the sun
        public Color sunColor; public float sunLux, fill;
        public Color top, mid, low;    // gradient sky (ambient light only, the visible sky is the dome)
        public Color fog; public float fogStart, fogRange, fogTop, fogBanks, fogCut;
        public float post, contrast, sat;
    }
    static float S(float a, float b, float x) { x = Mathf.Clamp01((x - a) / (b - a)); return x * x * (3 - 2 * x); }
    static Color Mix(Look l, Color d, Color u, Color n) => d * l.phase.x + u * l.phase.y + n * l.phase.z;
    static float Mix(Look l, float d, float u, float n) => d * l.phase.x + u * l.phase.y + n * l.phase.z;

    /// The light begins to go, the last of it, and night.
    public const float Turn = .56f, Dusk = .70f, Night = .84f;

    public static Look Eval(float t)
    {
        var l = new Look(); float dusk = S(Turn, Dusk, t), night = S(Dusk + .04f, Night, t);
        l.phase = new Vector4(1 - dusk, dusk * (1 - night), night, 1f); l.phase.w = Mix(l, 1.5f, 1.4f, 1.3f);
        float az = Mathf.Lerp(120, 285, S(0, .72f, t)), el = Mathf.Lerp(Mathf.Lerp(32, 50, S(0, .32f, t)), 14, S(.42f, Dusk, t));
        l.sun = Quaternion.Euler(-el, az, 0) * Vector3.forward;
        l.sunColor = Mix(l, new Color(1f, .95f, .84f), new Color(1f, .72f, .44f), new Color(.55f, .66f, .95f));
        l.sunLux = Mix(l, 5.0f, 3.6f, 1.35f); l.fill = Mix(l, .6f, .42f, .22f);
        l.fillDir = Quaternion.Euler(-35, az + 160, 0) * Vector3.forward; l.fillColor = Mix(l, new Color(.95f, .95f, .90f), new Color(.85f, .72f, .62f), new Color(.50f, .60f, .90f));
        l.top = Mix(l, new Color(1.04f, 1.02f, .94f), new Color(.62f, .51f, .40f), new Color(.110f, .136f, .200f));
        l.mid = Mix(l, new Color(1.08f, 1.03f, .90f), new Color(.84f, .61f, .40f), new Color(.130f, .153f, .214f));
        l.low = Mix(l, new Color(.50f, .46f, .37f), new Color(.33f, .25f, .165f), new Color(.055f, .061f, .080f));
        l.fog = Mix(l, new Color(.60f, .575f, .48f), new Color(.40f, .285f, .175f), new Color(.016f, .020f, .030f));
        l.fogStart = Mix(l, 14, 12, 7); l.fogRange = Mix(l, 175, 150, 85); l.fogTop = Mix(l, 46, 46, 40); l.fogBanks = Mix(l, .5f, .55f, .7f); l.fogCut = Mix(l, 1.05f, 1.05f, 1.03f);
        l.post = .1f; l.contrast = Mix(l, 15, 16, 16); l.sat = Mix(l, -14, -6, -10); return l;
    }

    /// Global values read by the Pueblo shaders.
    public static void Shaders(Look l, float time)
    {
        Shader.SetGlobalVector("_DpTime", new Vector4(time, 0, 0, 0)); // the bonfire's clock; without it the flames stand still
        Shader.SetGlobalVector("_PbPhase", l.phase); Shader.SetGlobalVector("_PbSun", l.sun); Shader.SetGlobalColor("_PbFog", l.fog); Shader.SetGlobalVector("_PbFogP", new Vector4(l.fogStart, l.fogRange, l.fogTop, l.fogBanks)); Shader.SetGlobalVector("_PbFogQ", new Vector4(l.fogCut, 0, 0, 0)); Shader.SetGlobalVector("_PbWind", new Vector4(time * .0018f, time * .0006f, time, 0));
    }
}

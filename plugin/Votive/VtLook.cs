using UnityEngine;

/// <summary>
/// Look of the ruins moon (code name Votive) for a time of day. Shared with the Unity project (copied to Assets/Editor by tools/unity.sh)
/// so the editor previews and the game show the same thing. t = normalizedTimeOfDay: 0 = 6 AM, 1 = midnight.
/// </summary>
public static class VtLook
{
    public struct Look
    {
        public Vector4 phase;          // dusty day, black sun, night weights + luminance of white
        public Vector3 sun;            // direction towards the light
        public Vector3 fillDir; public Color fillColor;   // light thrown back by the walls, from the side away from the sun
        public Color sunColor; public float sunLux, fill;
        public Color top, mid, low;    // gradient sky (ambient light only, the visible sky is the dome)
        public Color fog; public float fogStart, fogRange;
        public float cover;            // 0..1: how much of the sun the black disc hides
        public float post, contrast, sat;
    }
    static float S(float a, float b, float x) { x = Mathf.Clamp01((x - a) / (b - a)); return x * x * (3 - 2 * x); }
    static Color Mix(Look l, Color d, Color u, Color n) => d * l.phase.x + u * l.phase.y + n * l.phase.z;
    static float Mix(Look l, float d, float u, float n) => d * l.phase.x + u * l.phase.y + n * l.phase.z;

    /// The disc touches the sun, has swallowed it, and the last light goes.
    public const float Turn = .56f, Black = .66f, Night = .80f;

    public static Look Eval(float t)
    {
        var l = new Look(); float black = S(Turn, Black, t), night = S(Night, .93f, t);
        l.phase = new Vector4(1 - black, black * (1 - night), night, 1f); l.phase.w = Mix(l, 1.75f, 1.55f, 1.5f);
        l.cover = S(Turn - .02f, Black, t);
        // it climbs in the north-east, shines through the arches of the gallery onto the paintings, and stands in front of whoever walks west when it goes black
        float az = Mathf.Lerp(66, -76, S(0, .74f, t)), el = Mathf.Lerp(Mathf.Lerp(33, 58, S(0, .34f, t)), 27, S(.40f, .78f, t));
        l.sun = Quaternion.Euler(-el, az, 0) * Vector3.forward;
        l.sunColor = Mix(l, new Color(1f, .89f, .73f), new Color(.80f, .84f, 1f), new Color(.55f, .66f, .95f));
        l.sunLux = Mix(l, 18f, 2.6f, 1.25f); l.fill = Mix(l, 1.5f, 1.4f, .55f);
        l.fillDir = Quaternion.Euler(-30, az + 155, 0) * Vector3.forward; l.fillColor = Mix(l, new Color(1f, .88f, .72f), new Color(.80f, .82f, .95f), new Color(.50f, .60f, .90f));
        l.top = Mix(l, new Color(.42f, .48f, .60f), new Color(.34f, .35f, .45f), new Color(.085f, .108f, .180f));
        l.mid = Mix(l, new Color(.62f, .60f, .60f), new Color(.42f, .41f, .46f), new Color(.108f, .128f, .193f));
        l.low = Mix(l, new Color(.46f, .35f, .24f), new Color(.20f, .18f, .18f), new Color(.046f, .051f, .070f));
        l.fog = Mix(l, new Color(.96f, .80f, .62f), new Color(.150f, .138f, .150f), new Color(.018f, .021f, .033f));
        l.fogStart = Mix(l, 34, 16, 9); l.fogRange = Mix(l, 520, 230, 125);
        l.post = .1f; l.contrast = Mix(l, 20, 16, 16); l.sat = Mix(l, 2, -14, -6); return l;
    }

    /// Global values read by the Votive shaders.
    public static void Shaders(Look l, float time)
    {
        Shader.SetGlobalVector("_VtPhase", l.phase); Shader.SetGlobalVector("_VtSun", new Vector4(l.sun.x, l.sun.y, l.sun.z, l.cover)); Shader.SetGlobalColor("_VtFog", l.fog); Shader.SetGlobalVector("_VtFogP", new Vector4(l.fogStart, l.fogRange, AbyssTop, AbyssDeep)); Shader.SetGlobalVector("_VtWind", new Vector4(time * .0021f, time * .0006f, time, 0));
    }

    /// The gorge swallows the light between these two heights.
    public const float AbyssTop = -17f, AbyssDeep = -58f;
}

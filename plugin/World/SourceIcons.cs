using UnityEngine;

namespace BowserMod.World
{
    /// <summary>Signs for the slots of the two sources: white on nothing, like the game's own.</summary>
    internal static class SourceIcons
    {
        private const int N = 128;

        private static Sprite Draw(string name, System.Func<float, float, float> inside)
        {
            var t = new Texture2D(N, N, TextureFormat.RGBA32, false) { name = name, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var c = new Color[N * N];
            for (int j = 0; j < N; j++)
            {
                for (int i = 0; i < N; i++)
                {
                    // the distance to the edge, negative inside
                    float d = inside((i + 0.5f) / N * 2f - 1f, (j + 0.5f) / N * 2f - 1f);
                    c[j * N + i] = new Color(1f, 1f, 1f, Mathf.Clamp01(0.5f - d * N * 0.5f));
                }
            }
            t.SetPixels(c);
            t.Apply();
            return Sprite.Create(t, new Rect(0f, 0f, N, N), new Vector2(0.5f, 0.5f), 100f);
        }

        /// <summary>Two wings around a disc, a body and a tail.</summary>
        public static Sprite Falcon() => Draw("SunFalconIcon", (x, y) =>
        {
            float ax = Mathf.Abs(x), disc = new Vector2(x, y - 0.28f).magnitude - 0.17f;
            float outer = new Vector2(ax * 0.98f, (y - 0.02f) * 1.12f).magnitude - 0.86f, inner = 0.42f - new Vector2(ax * 1.05f, y - 0.30f).magnitude;
            float wing = Mathf.Max(Mathf.Max(outer, inner), y - 0.62f);
            // feathers: thin gaps that run out from the disc
            float a = Mathf.Atan2(y - 0.30f, ax) / Mathf.PI * 13f, r = new Vector2(ax, y - 0.30f).magnitude;
            float gap = (Mathf.Abs(a - Mathf.Round(a)) - 0.10f) * r * 0.24f;
            wing = Mathf.Max(wing, r > 0.55f ? -gap : wing);
            float body = Mathf.Max(Mathf.Abs(x) - 0.12f - 0.05f * Mathf.Sin((y + 0.55f) * 3f), Mathf.Max(y - 0.06f, -0.62f - y));
            float tail = Mathf.Max(ax - 0.10f - 0.32f * (-0.50f - y), Mathf.Max(y + 0.50f, -0.92f - y));
            float cut = Mathf.Max(0.045f - Mathf.Abs(ax - 0.17f), y + 0.02f);
            return Mathf.Min(disc, Mathf.Min(Mathf.Max(wing, ax < 0.30f && y < 0f ? 0.03f - Mathf.Abs(ax - 0.19f) : -1f), Mathf.Min(body, tail)));
        });

        /// <summary>A stone with a hole, and in the hole a ball that is half full.</summary>
        public static Sprite Stone() => Draw("OceanHeartIcon", (x, y) =>
        {
            float body = new Vector2(x / 0.72f, (y + 0.02f) / 0.88f).magnitude - 1f;
            body *= 0.75f;
            float r = new Vector2(x - 0.05f, y - 0.14f).magnitude;
            float ring = Mathf.Abs(r - 0.52f) - 0.022f, stone = Mathf.Max(Mathf.Max(body, 0.40f - r), -Mathf.Max(ring, -0.35f - y));
            float ball = Mathf.Max(r - 0.29f, y - 0.14f - 0.025f * Mathf.Sin(x * 14f)), rim = Mathf.Abs(r - 0.28f) - 0.016f;
            return Mathf.Min(stone, Mathf.Min(ball, rim));
        });
    }
}

using System.Collections.Generic;
using BowserMod.Assets;
using BowserMod.World;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace BowserMod.Items
{
    /// <summary>
    /// The light the artefact sends out: it keeps a few metres ahead of whoever holds it, along the way it was given, waits when they
    /// fall behind, and swells and fades once they have got there. Every copy walks its own, from the holder it sees.
    /// </summary>
    internal sealed class ArtefactLight : MonoBehaviour
    {
        private const float Ahead = 6.5f, Above = 1.25f, FadeSeconds = 1.3f;
        private const int Sparks = 5;
        private static readonly int ColorId = Shader.PropertyToID("_UnlitColor");
        private static Material dotMaterial, trailMaterial;

        private ArtefactItem from;
        private Vector3[] way;
        private float[] far;
        private float at, walked, born, endAt = -1f, floor;
        private Vector3 drawnAt;
        private readonly Transform[] dots = new Transform[2 + Sparks];
        private readonly MeshRenderer[] dotLooks = new MeshRenderer[2 + Sparks];
        private TrailRenderer trail;
        private HDAdditionalLightData lampData;
        private AudioSource sound;
        private MaterialPropertyBlock block;
        private Color tint;

        public bool Dead { get; private set; }

        public bool Ending => endAt >= 0f;

        /// <summary>The holder is not on the way any more.</summary>
        public bool Astray { get; private set; }

        public static ArtefactLight Send(ArtefactItem from, Vector3 start, Vector3[] way, bool dead)
        {
            var light = new GameObject("BowserMod.ArtefactLight").AddComponent<ArtefactLight>();
            light.from = from;
            light.transform.position = start;
            light.drawnAt = start;
            light.born = Time.time;
            light.Take(way, dead);
            light.tint = dead ? ArtefactItem.Red : ArtefactItem.Gold;
            light.Build();
            return light;
        }

        /// <summary>Another way to walk, from where it is.</summary>
        public void Take(Vector3[] to, bool dead)
        {
            way = to;
            Dead = dead;
            far = new float[way.Length];
            for (int i = 1; i < way.Length; i++)
            {
                far[i] = far[i - 1] + Vector3.Distance(way[i - 1], way[i]);
            }
            walked = 0f;
            at = Nearest(drawnAt - Vector3.up * Above, 0f, 14f, out _);
            floor = way[0].y;
            Astray = false;
        }

        public void End()
        {
            if (!Ending)
            {
                endAt = Time.time;
            }
        }

        private Vector3 On(float s)
        {
            for (int i = 1; i < way.Length; i++)
            {
                if (s <= far[i] || i == way.Length - 1)
                {
                    return Vector3.Lerp(way[i - 1], way[i], Mathf.InverseLerp(far[i - 1], far[i], s));
                }
            }
            return way[0];
        }

        /// <summary>How far along the way the nearest place to this point is, between two distances.</summary>
        private float Nearest(Vector3 to, float low, float high, out float off)
        {
            float best = low;
            off = float.MaxValue;
            for (int i = 1; i < way.Length; i++)
            {
                if (far[i] < low || far[i - 1] > high)
                {
                    continue;
                }
                var step = way[i] - way[i - 1];
                float t = step.sqrMagnitude < 1e-6f ? 0f : Mathf.Clamp01(Vector3.Dot(to - way[i - 1], step) / step.sqrMagnitude);
                float s = Mathf.Clamp(Mathf.Lerp(far[i - 1], far[i], t), low, high), d = Vector3.Distance(On(s), to);
                if (d < off)
                {
                    off = d;
                    best = s;
                }
            }
            return best;
        }

        private static Texture2D Dot()
        {
            const int n = 64;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, true) { name = "BowserMod.ArtefactDot", wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++)
                {
                    float r = new Vector2((x + 0.5f) / n * 2f - 1f, (y + 0.5f) / n * 2f - 1f).magnitude;
                    float a = Mathf.Pow(Mathf.Clamp01(1f - r), 2.2f);
                    tex.SetPixel(x, y, new Color(a, a, a, a));
                }
            }
            tex.Apply();
            return tex;
        }

        internal static Material DotMaterial => dotMaterial != null ? dotMaterial : dotMaterial = MaterialFactory.CreateUnlitTransparent("BowserMod.ArtefactDot", Dot(), Color.white, additive: true);

        internal static MeshRenderer Quad(Transform parent)
        {
            var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Destroy(quad.GetComponent<Collider>());
            quad.transform.SetParent(parent, false);
            var r = quad.GetComponent<MeshRenderer>();
            r.sharedMaterial = DotMaterial;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return r;
        }

        private void Build()
        {
            block = new MaterialPropertyBlock();
            for (int i = 0; i < dots.Length; i++)
            {
                dotLooks[i] = Quad(transform);
                dots[i] = dotLooks[i].transform;
            }
            if (trailMaterial == null)
            {
                // soft across, the same all along: the width does the fading
                var across = new Texture2D(4, 32, TextureFormat.RGBA32, false) { name = "BowserMod.ArtefactTrail", wrapMode = TextureWrapMode.Clamp };
                for (int y = 0; y < 32; y++)
                {
                    float a = Mathf.Pow(Mathf.Sin((y + 0.5f) / 32f * Mathf.PI), 2f);
                    for (int x = 0; x < 4; x++)
                    {
                        across.SetPixel(x, y, new Color(a, a, a, a));
                    }
                }
                across.Apply();
                trailMaterial = MaterialFactory.CreateUnlitTransparent("BowserMod.ArtefactTrail", across, Color.white, additive: true);
            }
            var tail = new GameObject("Trail");
            tail.transform.SetParent(transform, false);
            trail = tail.AddComponent<TrailRenderer>();
            trail.sharedMaterial = trailMaterial;
            trail.time = 2.2f;
            trail.minVertexDistance = 0.12f;
            trail.widthMultiplier = 0.13f;
            trail.widthCurve = AnimationCurve.EaseInOut(0f, 1f, 1f, 0f);
            trail.numCornerVertices = 2;
            trail.alignment = LineAlignment.View;
            trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            trail.receiveShadows = false;
            var lamp = new GameObject("Glow");
            lamp.transform.SetParent(transform, false);
            lampData = lamp.AddHDLight(HDLightTypeAndShape.Point);
            lampData.SetIntensity(0f, LightUnit.Lumen);
            lampData.SetRange(9f);
            lampData.affectsVolumetric = false;
            sound = ModAudio.AddSource(gameObject, 1.5f, 15f);
            sound.clip = ModAudio.Clip("artefact_light");
            sound.loop = true;
            sound.volume = 0f;
            sound.Play();
        }

        private void Update()
        {
            var holder = from != null && from.isHeld ? from.playerHeldBy : null;
            float total = far[far.Length - 1];
            if (!Ending && (holder == null || holder.isPlayerDead || from.isPocketed || Time.time - born > Mathf.Max(5f, ModConfig.ArtefactSeek.Value)))
            {
                End();
            }
            if (!Ending)
            {
                var feet = holder.transform.position;
                walked = Nearest(feet, Mathf.Max(0f, walked - 6f), walked + 14f, out float off);
                Astray = off > 6f;
                if (walked > total - 2.5f || (feet - way[way.Length - 1]).sqrMagnitude < 6.25f)
                {
                    End();
                }
                float goal = Mathf.Min(total, walked + Ahead);
                // backwards too: they may have turned round
                at = Mathf.MoveTowards(at, goal, Time.deltaTime * (3.5f + 1.6f * Mathf.Abs(goal - at)));
            }
            var on = On(at);
            // the corners of the way are far apart: the floor between them is asked for
            if (Physics.Raycast(on + Vector3.up * 1.6f, Vector3.down, out var hit, 5f, StartOfRound.Instance.collidersAndRoomMaskAndDefault, QueryTriggerInteraction.Ignore))
            {
                on.y = hit.point.y;
            }
            floor = Mathf.Lerp(floor, on.y, 1f - Mathf.Exp(-7f * Time.deltaTime));
            on.y = floor + Above + 0.12f * Mathf.Sin(Time.time * 1.9f);
            drawnAt = Vector3.Lerp(drawnAt, on, 1f - Mathf.Exp(-5f * Time.deltaTime));
            transform.position = drawnAt;

            float shown = Mathf.SmoothStep(0f, 1f, (Time.time - born) / 0.6f), swell = 1f;
            if (Ending)
            {
                float t = (Time.time - endAt) / FadeSeconds;
                shown *= 1f - Mathf.SmoothStep(0f, 1f, t);
                swell = 1f + 1.4f * Mathf.Clamp01(t);
                if (t >= 1f)
                {
                    Destroy(gameObject);
                    return;
                }
            }
            tint = Color.Lerp(tint, Dead ? ArtefactItem.Red : ArtefactItem.Gold, 1f - Mathf.Exp(-4f * Time.deltaTime));
            lampData.SetColor(tint);
            lampData.SetIntensity(230f * shown * (0.94f + 0.06f * Mathf.Sin(Time.time * 1.7f)), LightUnit.Lumen);
            sound.volume = 0.42f * shown * ModAudio.SfxVolume;
            Draw(shown, swell);
        }

        private void Draw(float shown, float swell)
        {
            var cam = StartOfRound.Instance != null ? StartOfRound.Instance.activeCamera : null;
            if (cam == null)
            {
                return;
            }
            var facing = cam.transform.rotation;
            for (int i = 0; i < dots.Length; i++)
            {
                float size, bright;
                var off = Vector3.zero;
                if (i == 0)
                {
                    size = 1.5f * swell;
                    bright = 0.55f;
                }
                else if (i == 1)
                {
                    size = 0.42f;
                    bright = 3.4f;
                }
                else
                {
                    float a = Time.time * (0.9f + 0.17f * i) + i * 2.1f, tilt = i * 1.3f;
                    off = Quaternion.Euler(tilt * 40f, tilt * 90f, 0f) * new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f) * (0.24f * swell);
                    size = 0.13f;
                    bright = 2.2f;
                }
                dots[i].SetPositionAndRotation(transform.position + off, facing);
                dots[i].localScale = Vector3.one * size;
                block.SetColor(ColorId, Color.Lerp(tint, Color.white, i == 1 ? 0.35f : 0f) * (bright * shown));
                dotLooks[i].SetPropertyBlock(block);
            }
            block.SetColor(ColorId, tint * (0.9f * shown));
            trail.SetPropertyBlock(block);
        }

        private void OnDestroy()
        {
            if (from != null)
            {
                from.GuideEnded();
            }
        }

        internal string Report() => $"{(Dead ? "red" : "gold")} {at:0.0} of {far[far.Length - 1]:0.0} m, holder at {walked:0.0}{(Ending ? ", going out" : "")} at {drawnAt}";
    }
}

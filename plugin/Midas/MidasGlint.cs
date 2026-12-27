using BowserMod.Assets;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace BowserMod.Midas
{
    /// <summary>
    /// What gives a cursed item away to whoever looks closely: a little gold dust rising around it and a faint warm shine on the floor beside it.
    /// Both come and go slowly, never in flashes. It follows the item, also in the hands of a creature that carries it off.
    /// Every machine draws its own; nothing goes over the network.
    /// </summary>
    internal sealed class MidasGlint : MonoBehaviour
    {
        /// <summary>Beyond this nobody would see it anyway.</summary>
        private const float Far = 32f;

        private static Material gold;

        private MidasCurseTag tag;
        private ParticleSystem motes;
        private HDAdditionalLightData shine;
        private Light lamp;
        private Renderer[] looks;
        private float beat, lookIn;
        private bool near;

        public static void Create(MidasCurseTag on)
        {
            if (ModConfig.MidasCurseGlint.Value <= 0f)
            {
                return;
            }
            // not a child of the item: some are scaled, spin or are held upside down, and the dust has to rise anyway
            var g = new GameObject("BowserMod.MidasGlint").AddComponent<MidasGlint>();
            g.tag = on;
            g.transform.position = on.transform.position;
        }

        private void Start()
        {
            looks = System.Array.FindAll(tag.GetComponentsInChildren<Renderer>(true), r => (r is MeshRenderer || r is SkinnedMeshRenderer) && r.gameObject.layer != 14 && r.gameObject.layer != 22);
            beat = Random.value * 6f;
            Motes();
            shine = new GameObject("Shine").AddHDLight(HDLightTypeAndShape.Point);
            shine.transform.SetParent(transform, false);
            shine.SetColor(new Color(1f, 0.72f, 0.26f));
            shine.EnableShadows(false);
            shine.affectsVolumetric = false;
            shine.affectSpecular = false;
            lamp = shine.GetComponent<Light>();
            near = true;
            Near(false);
        }

        private static Material Gold()
        {
            if (gold == null)
            {
                // it adds light by the brightness of its picture, so the dot fades to black, not to clear
                const int n = 32;
                var t = new Texture2D(n, n, TextureFormat.RGB24, true) { name = "BowserMod.GoldDust", wrapMode = TextureWrapMode.Clamp };
                for (int y = 0; y < n; y++)
                {
                    for (int x = 0; x < n; x++)
                    {
                        float a = Mathf.Clamp01(1f - new Vector2((x + 0.5f) / n * 2f - 1f, (y + 0.5f) / n * 2f - 1f).magnitude);
                        // a small bright grain in a soft halo
                        float k = 0.35f * a * a + 0.65f * Mathf.SmoothStep(0f, 1f, (a - 0.55f) / 0.3f);
                        t.SetPixel(x, y, new Color(k, k, k));
                    }
                }
                t.Apply(true, true);
                gold = MaterialFactory.CreateUnlitTransparent("BowserMod.GoldDust", t, new Color(3f, 1.98f, 0.6f), true);
            }
            return gold;
        }

        private void Motes()
        {
            var go = new GameObject("Dust");
            go.transform.SetParent(transform, false);
            motes = go.AddComponent<ParticleSystem>();
            motes.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = motes.main;
            main.loop = true;
            main.playOnAwake = false;
            main.startLifetime = new ParticleSystem.MinMaxCurve(2.8f, 5f);
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.024f, 0.058f);
            main.maxParticles = 110;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var shape = motes.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            var go2 = motes.velocityOverLifetime;
            go2.enabled = true;
            go2.space = ParticleSystemSimulationSpace.World;
            go2.x = new ParticleSystem.MinMaxCurve(-0.03f, 0.03f);
            go2.y = new ParticleSystem.MinMaxCurve(0.05f, 0.15f);
            go2.z = new ParticleSystem.MinMaxCurve(-0.03f, 0.03f);
            var noise = motes.noise;
            noise.enabled = true;
            noise.strength = 0.05f;
            noise.frequency = 0.6f;
            noise.scrollSpeed = 0.15f;
            // they swell and shrink away: the game's shaders do not fade a single grain
            var size = motes.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0f, 0f, 3f), new Keyframe(0.35f, 1f, 0f, 0f), new Keyframe(0.6f, 0.9f, 0f, 0f), new Keyframe(1f, 0f, -2f, 0f)));
            var look = go.GetComponent<ParticleSystemRenderer>();
            look.sharedMaterial = Gold();
            look.renderMode = ParticleSystemRenderMode.Billboard;
            look.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            look.receiveShadows = false;
        }

        private void Near(bool on)
        {
            if (near == on)
            {
                return;
            }
            near = on;
            lamp.enabled = on;
            if (on)
            {
                motes.Play();
            }
            else
            {
                motes.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            }
        }

        private void LateUpdate()
        {
            if (tag == null)
            {
                Destroy(gameObject);
                return;
            }
            var eye = StartOfRound.Instance != null ? StartOfRound.Instance.activeCamera : null;
            if ((lookIn -= Time.deltaTime) <= 0f)
            {
                lookIn = 0.4f;
                Near(eye != null && tag.gameObject.activeInHierarchy && (eye.transform.position - tag.transform.position).sqrMagnitude < Far * Far && Seen(out _));
            }
            if (!near || !Seen(out var b))
            {
                return;
            }
            transform.position = b.center;
            float level = ModConfig.MidasCurseGlint.Value;
            var shape = motes.shape;
            shape.scale = new Vector3(b.size.x + 0.22f, b.size.y * 0.8f + 0.06f, b.size.z + 0.22f);
            var pour = motes.emission;
            float round = Mathf.Clamp(b.size.x + b.size.z + b.size.y, 0.4f, 2.5f);
            pour.rateOverTime = (2.2f + 5f * round) * level;
            // one slow breath every six seconds, and never dark
            beat += Time.deltaTime;
            float breath = 0.82f + 0.18f * Mathf.Sin(beat * (Mathf.PI * 2f / 6f));
            float reach = Mathf.Clamp(b.extents.magnitude + 1.1f, 1.3f, 2.4f);
            shine.transform.position = new Vector3(b.center.x, b.max.y + 0.42f, b.center.z);
            shine.SetRange(reach + 0.3f);
            shine.SetIntensity(250f * (reach - 0.75f) * breath * level, UnityEngine.Rendering.HighDefinition.LightUnit.Lumen);
        }

        /// <summary>Where the item is seen right now; nothing while all of it is hidden.</summary>
        private bool Seen(out Bounds b)
        {
            b = default;
            bool any = false;
            foreach (var r in looks)
            {
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy)
                {
                    continue;
                }
                if (any)
                {
                    b.Encapsulate(r.bounds);
                }
                else
                {
                    b = r.bounds;
                    any = true;
                }
            }
            return any;
        }
    }
}

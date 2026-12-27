using System.Collections.Generic;
using BowserMod.Assets;
using BowserMod.World;
using GameNetcodeStuff;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace BowserMod.Items
{
    /// <summary>
    /// The lightning Mjolnir calls: one bolt out of the sky (or the ceiling), one arc to each creature it takes, one flash that swells and
    /// fades (never a flicker, and it can be turned off), thunder and a burnt mark on the ground.
    /// </summary>
    internal sealed class MjolnirBolt : MonoBehaviour
    {
        private const float Life = 1.15f, KillAfter = 0.16f, MarkSeconds = 45f;
        private const int Hitboxes = 1 << 19;
        private static readonly Color Core = new Color(2.2f, 2.6f, 3.2f), Halo = new Color(0.32f, 0.62f, 1.35f);
        private static readonly int ColorId = Shader.PropertyToID("_UnlitColor");
        private static Texture2D across, burnt;

        private readonly List<(LineRenderer line, Color color, float delay)> lines = new List<(LineRenderer, Color, float)>();
        private MaterialPropertyBlock block;
        private HDAdditionalLightData flash;
        private MeshRenderer mark;
        private Material lineMaterial, markMaterial;
        private readonly List<(EnemyAI enemy, Vector3 body)> prey = new List<(EnemyAI, Vector3)>();
        private PlayerControllerB caller;
        private Vector3 ground;
        private float age;
        private bool killed;

        private static float Reach => Mathf.Clamp(ModConfig.MjolnirRadius.Value, 1f, 30f);

        /// <summary>In every copy.</summary>
        public static void Strike(Vector3 at, PlayerControllerB who)
        {
            var bolt = new GameObject("BowserMod.MjolnirBolt").AddComponent<MjolnirBolt>();
            bolt.caller = who;
            bolt.ground = at;
            bolt.Build();
        }

        private void Build()
        {
            block = new MaterialPropertyBlock();
            lineMaterial = MaterialFactory.CreateUnlitTransparent("BowserMod.MjolnirBolt", across != null ? across : across = Across(), Color.white, additive: true);
            var solid = StartOfRound.Instance.collidersAndRoomMaskAndDefault;
            var tip = ground + Vector3.up * 2.1f;
            // under a roof it comes out of the roof
            bool roof = Physics.Raycast(ground + Vector3.up * 1.2f, Vector3.up, out var above, 60f, solid, QueryTriggerInteraction.Ignore);
            var from = roof ? above.point : ground + new Vector3(Random.Range(-14f, 14f), 85f, Random.Range(-14f, 14f));
            if (roof && above.distance < 1.6f)
            {
                tip = ground + Vector3.up;
            }
            float length = Vector3.Distance(from, tip);
            var way = Path(from, tip, Mathf.Clamp(Mathf.RoundToInt(length * 0.7f), 6, 48), length * (roof ? 0.09f : 0.045f));
            Line(way, roof ? 0.10f : 0.24f, Core, 0f, Tip(length, 0.3f));
            Line(way, roof ? 0.6f : 1.7f, Halo, 0f, Tip(length, 0.06f));
            for (int i = 0; i < (roof ? 2 : 6); i++)
            {
                var start = way[Random.Range(1, Mathf.Max(2, way.Length * 3 / 4))];
                var dir = (Vector3.down + Random.insideUnitSphere * 1.1f).normalized;
                float far = length * Random.Range(0.12f, 0.26f);
                var twig = Path(start, start + dir * far, 9, far * 0.1f);
                Line(twig, roof ? 0.04f : 0.10f, Core * 0.7f, 0f, Twig);
                Line(twig, roof ? 0.22f : 0.7f, Halo * 0.7f, 0f, Twig);
            }

            if (ModConfig.MjolnirFlash.Value)
            {
                var go = new GameObject("Flash");
                go.transform.SetParent(transform, false);
                go.transform.position = ground + Vector3.up * (roof ? 1.8f : 3.2f);
                flash = go.AddHDLight(HDLightTypeAndShape.Point);
                flash.SetColor(new Color(0.66f, 0.82f, 1f));
                flash.SetIntensity(0f, LightUnit.Lumen);
                flash.SetRange(roof ? 18f : 45f);
                flash.affectsVolumetric = false;
                flashLumens = 3600f * Room(go.transform.position, solid);
            }
            Mark(solid);
            Choose();

            ModAudio.PlayAt("mjolnir_thunder", ground + Vector3.up * 2f, 1f, 14f, 190f);
            var me = PlayerWarp.Local;
            if (me != null && HUDManager.Instance != null)
            {
                float far = Vector3.Distance(me.transform.position, ground);
                if (far < 14f)
                {
                    HUDManager.Instance.ShakeCamera(ScreenShakeType.Big);
                }
                else if (far < 40f)
                {
                    HUDManager.Instance.ShakeCamera(ScreenShakeType.Small);
                }
            }
            if (Net.IsHost && RoundManager.Instance != null)
            {
                RoundManager.Instance.PlayAudibleNoise(ground, 60f, 1f, 0, StartOfRound.Instance.hangarDoorsClosed && caller.isInHangarShipRoom);
            }
        }

        /// <summary>How much of the flash the place can take: a wall at arm's length would turn the whole screen white.</summary>
        private static float Room(Vector3 at, int solid)
        {
            float nearest = 5f;
            for (int i = 0; i < 12; i++)
            {
                // level and a little downwards, where whoever calls it is looking
                var way = Quaternion.Euler(i % 2 == 0 ? 0f : 35f, i * 30f, 0f) * Vector3.forward;
                if (Physics.Raycast(at, way, out var wall, nearest, solid, QueryTriggerInteraction.Ignore))
                {
                    nearest = wall.distance;
                }
            }
            return Mathf.Clamp(nearest * nearest / 25f, 0.06f, 1f);
        }

        private float flashLumens;

        private void Update()
        {
            age += Time.deltaTime;
            if (!killed && age >= KillAfter)
            {
                killed = true;
                Kill();
            }
            foreach (var l in lines)
            {
                float t = Mathf.Clamp01((age - l.delay) / Life);
                // there at once, then it only fades
                float shown = age < l.delay ? 0f : (1f - t) * (1f - t);
                block.SetColor(ColorId, l.color * shown);
                l.line.SetPropertyBlock(block);
                l.line.enabled = shown > 0.004f;
            }
            if (flash != null)
            {
                float up = Mathf.SmoothStep(0f, 1f, age / 0.14f), down = Mathf.Clamp01(1f - (age - 0.14f) / 1.3f);
                flash.SetIntensity(flashLumens * up * down * down, LightUnit.Lumen);
                if (down <= 0f)
                {
                    Destroy(flash.gameObject);
                    flash = null;
                }
            }
            if (mark != null)
            {
                block.SetColor(ColorId, Color.white * (0.9f * Mathf.Clamp01((MarkSeconds - age) / 12f)));
                mark.SetPropertyBlock(block);
            }
            if (age > (mark != null ? MarkSeconds : Life + 1f))
            {
                Destroy(gameObject);
            }
        }

        private void OnDestroy()
        {
            Destroy(lineMaterial);
            Destroy(markMaterial);
        }

        private bool Open(Vector3 to)
        {
            // from the hammer over the head or from the chest: a crate in between does not save anybody, a wall does
            var solid = StartOfRound.Instance.collidersAndRoomMaskAndDefault;
            return !Physics.Linecast(ground + Vector3.up * 1.9f, to, solid, QueryTriggerInteraction.Ignore) ||
                   !Physics.Linecast(ground + Vector3.up * 1.1f, to, solid, QueryTriggerInteraction.Ignore);
        }

        /// <summary>Who is in reach when the bolt falls: another copy may have killed them a moment before this one gets to it.</summary>
        private void Choose()
        {
            foreach (var e in FindObjectsOfType<EnemyAI>())
            {
                if (e == null || e.isEnemyDead || !e.IsSpawned || e.enemyType == null)
                {
                    continue;
                }
                var feet = e.transform.position;
                var body = e.eye != null ? e.eye.position : feet + Vector3.up;
                if (((feet - ground).magnitude <= Reach || (body - ground).magnitude <= Reach) && (Open(body) || Open(feet + Vector3.up * 0.6f)))
                {
                    prey.Add((e, body - feet));
                }
            }
        }

        private void Kill()
        {
            bool mine = caller != null && caller == PlayerWarp.Local;
            int taken = prey.Count;
            foreach (var (e, body) in prey)
            {
                Arc(e != null ? e.transform.position + body : ground + body);
                if (e == null || e.isEnemyDead || !e.IsSpawned)
                {
                    continue;
                }
                if (e is RadMechAI)
                {
                    // the game's Old Bird has neither health nor death: Mario's way of breaking it
                    if (mine)
                    {
                        Mario.OldBirdBreak.Hit(e, 99);
                    }
                }
                else if (!e.IsOwner)
                {
                    continue;
                }
                else if (e.enemyType.canDie || e.enemyType.destroyOnDeath)
                {
                    e.KillEnemyOnOwnerClient();
                }
                else if (e.enemyType.canBeStunned)
                {
                    e.SetEnemyStunned(true, 6f, caller);
                }
            }

            var seen = new HashSet<object>();
            foreach (var c in Physics.OverlapSphere(ground + Vector3.up, Reach, Hitboxes, QueryTriggerInteraction.Collide))
            {
                // Bongo Bongo is a fight of its own, with its own rules
                if (!c.TryGetComponent<IHittable>(out var h) || h.GetType().Assembly != typeof(Plugin).Assembly || h is Zelda.BongoHitbox || !Open(c.bounds.center) ||
                    !seen.Add(WeaponPatches.Whose(h)))
                {
                    continue;
                }
                Arc(c.bounds.center);
                taken++;
                if (mine)
                {
                    h.Hit(Mathf.Max(1, ModConfig.MjolnirForce.Value), (c.bounds.center - ground).normalized, caller, true);
                }
            }
            if (mine)
            {
                Plugin.Log.LogInfo($"Mjolnir: {caller.playerUsername} called the lightning at {ground}, {taken} creatures within {Reach:0.#} m.");
                caller.KillPlayer(Vector3.up * 5f, true, CauseOfDeath.Electrocution, 3);
            }
        }

        private void Arc(Vector3 to)
        {
            var from = ground + Vector3.up * 2f;
            float far = Vector3.Distance(from, to);
            var way = Path(from, to, Mathf.Clamp(Mathf.RoundToInt(far * 2.2f), 5, 20), far * 0.09f);
            Line(way, 0.07f, Core, age);
            Line(way, 0.42f, Halo, age);
        }

        /// <summary>A broken line: halves pushed aside, and the halves of the halves by less.</summary>
        private static Vector3[] Path(Vector3 a, Vector3 b, int steps, float wild)
        {
            var p = new Vector3[steps + 1];
            var dir = (b - a).normalized;
            for (int i = 0; i <= steps; i++)
            {
                p[i] = Vector3.Lerp(a, b, i / (float)steps);
            }
            for (int size = steps; size > 1; size = (size + 1) / 2, wild *= 0.56f)
            {
                for (int s = 0; s + size <= steps + 1; s += size)
                {
                    int end = Mathf.Min(s + size, steps), mid = (s + end) / 2;
                    if (mid == s || mid == end)
                    {
                        continue;
                    }
                    var push = Vector3.ProjectOnPlane(Random.insideUnitSphere, dir) * wild;
                    for (int i = s + 1; i < end; i++)
                    {
                        p[i] += push * (1f - Mathf.Abs(i - mid) / (float)Mathf.Max(mid - s, end - mid));
                    }
                }
            }
            return p;
        }

        private static AnimationCurve Twig => AnimationCurve.Linear(0f, 1f, 1f, 0.05f);

        /// <summary>Thin over the last ten metres: whoever stands right under it would see where the glow is cut off.</summary>
        private static AnimationCurve Tip(float length, float end)
        {
            float from = Mathf.Clamp01(1f - 10f / Mathf.Max(length, 12f));
            return new AnimationCurve(new Keyframe(0f, 1f, 0f, 0f), new Keyframe(from, 1f, 0f, 0f), new Keyframe(1f, end, 0f, 0f));
        }

        private void Line(Vector3[] way, float wide, Color color, float delay, AnimationCurve width = null)
        {
            var go = new GameObject("Line");
            go.transform.SetParent(transform, false);
            var l = go.AddComponent<LineRenderer>();
            l.sharedMaterial = lineMaterial;
            l.useWorldSpace = true;
            l.textureMode = LineTextureMode.Stretch;
            l.alignment = LineAlignment.View;
            l.numCornerVertices = 2;
            l.widthMultiplier = wide;
            l.widthCurve = width ?? AnimationCurve.Constant(0f, 1f, 1f);
            l.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            l.receiveShadows = false;
            l.positionCount = way.Length;
            l.SetPositions(way);
            l.enabled = false;
            lines.Add((l, color, delay));
        }

        private void Mark(int solid)
        {
            if (!Physics.Raycast(ground + Vector3.up * 0.6f, Vector3.down, out var floor, 2f, solid, QueryTriggerInteraction.Ignore) || caller != null && caller.isInHangarShipRoom)
            {
                return;
            }
            var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Destroy(quad.GetComponent<Collider>());
            quad.transform.SetParent(transform, false);
            quad.transform.SetPositionAndRotation(floor.point + floor.normal * 0.025f, Quaternion.LookRotation(-floor.normal, Random.onUnitSphere));
            quad.transform.localScale = Vector3.one * 3.2f;
            mark = quad.GetComponent<MeshRenderer>();
            mark.sharedMaterial = markMaterial = MaterialFactory.CreateUnlitShade("BowserMod.MjolnirMark", burnt != null ? burnt : burnt = Burnt(), Color.white);
            mark.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mark.receiveShadows = false;
        }

        /// <summary>Bright in the middle, nothing at both sides.</summary>
        private static Texture2D Across()
        {
            var t = new Texture2D(4, 64, TextureFormat.RGBA32, true) { name = "MjolnirBolt", wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < 64; y++)
            {
                float d = Mathf.Abs(y - 31.5f) / 31.5f, a = Mathf.Pow(Mathf.Clamp01(1f - d), 2.2f);
                for (int x = 0; x < 4; x++)
                {
                    t.SetPixel(x, y, new Color(a, a, a, a));
                }
            }
            t.Apply();
            return t;
        }

        /// <summary>How much darker the ground gets: a burnt middle and fingers running outwards.</summary>
        private static Texture2D Burnt()
        {
            const int size = 128;
            var t = new Texture2D(size, size, TextureFormat.RGBA32, true) { name = "MjolnirMark", wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    var p = new Vector2(x - 63.5f, y - 63.5f) / 63.5f;
                    float r = p.magnitude, angle = Mathf.Atan2(p.y, p.x);
                    float finger = Mathf.PerlinNoise(5f + Mathf.Cos(angle) * 4.5f, 5f + Mathf.Sin(angle) * 4.5f), grain = Mathf.PerlinNoise(x * 0.16f, y * 0.16f);
                    float a = Mathf.Clamp01((0.34f + 0.62f * finger - r) * 3.2f) * (0.72f + 0.28f * grain) * Mathf.Clamp01((1f - r) * 5f);
                    t.SetPixel(x, y, new Color(a, a, a, a));
                }
            }
            t.Apply();
            return t;
        }
    }
}

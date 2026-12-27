using System.Collections.Generic;
using System.IO;
using System.Linq;
using BowserMod.Assets;
using BowserMod.World;
using GameNetcodeStuff;
using HarmonyLib;
using Unity.Netcode;
using UnityEngine;

namespace BowserMod.Sump
{
    /// <summary>
    /// The falling pipes, a trap of the pipes interior beside the game's own: a bundle of steel pipes hangs from a hoist across a passage. Somebody
    /// walks under it, or it is simply time again, the hook lets go, and whoever stands there is dead before the noise is over. Then the
    /// hoist winds everything up again. Whoever keeps running gets through; whoever walks or stops does not.
    ///
    /// Underneath it is one of the game's spike traps (the network, the code that switches it off from the terminal, who is told of a drop), with
    /// its look taken away. The host picks the places (DunHazards) and tells everybody which traps are pipes; the fall is
    /// the same clockwork in every copy, each looks after its own player and the monsters it runs.
    /// </summary>
    internal sealed class SuFall : MonoBehaviour
    {
        private const int Count = 8;
        private const float Long = 2.6f, R = 0.085f, BundleHigh = 0.52f, BundleHalf = 0.30f;
        /// <summary>How fast they come down, and how they hop afterwards: a walker (4.6 m/s) is hit, a runner is through.</summary>
        private const float Fall = 36f, Pull = 24f;
        /// <summary>Height under the bundle: right below the roof, where nobody looks (the user found 3.4 m too easy to notice).</summary>
        private const float LowestHang = 3.9f, HighestHang = 5.3f, HoistHigh = 0.42f;
        /// <summary>It lets go before they are under it, by as much as somebody who walks covers until it is at their head.</summary>
        private const float WalkSpeed = 4.6f, Head = 2.1f;
        /// <summary>Where the hit is in the user's sound.</summary>
        private const float HitInSound = 0.175f;
        private const float LieFor = 2.4f, WindFor = 3.4f, KillHalfLong = Long * 0.5f + 0.2f, KillHalfWide = 0.85f;

        private static readonly Dictionary<SpikeRoofTrap, SuFall> All = new Dictionary<SpikeRoofTrap, SuFall>();
        private static Mesh tube, ring, rod, box;
        private static Material steel, dark, marks, lampOn, lampOff;
        private static int lyingLayer = -1;

        private struct Pipe
        {
            public Transform at;
            public Collider body;
            // in the bundle; on the floor; how it gets from one to the other
            public Vector3 hung, lies;
            public float yaw, late, hop, tilt, roll;
        }

        private SpikeRoofTrap trap;
        private readonly Pipe[] pipes = new Pipe[Count];
        private Transform[] cables, slings;
        private MeshRenderer lamp;
        private AudioSource sound;
        private float high, roof, every, creak, fallFor, begun = -100f, lastZ, pace;
        private int drops, step;
        private bool falling, armedLook = true;

        internal static IEnumerable<SuFall> Hung => All.Values;

        // ------------------------------------------------------------------ host: where they hang

        /// <summary>How many the day gets, and where. Returns what was done, for the log.</summary>
        internal static string Place(RoundManager rm, List<Vector3> spots, List<Vector3> taken, System.Random dice, int force)
        {
            float most = Mathf.Clamp(ModConfig.SumpFallingPipes.Value, 0, 20);
            int n = force >= 0 ? force : Mathf.RoundToInt(most * (0.5f + (float)dice.NextDouble()));
            var spike = StartOfRound.Instance.levels.Where(l => l != null && l.indoorMapHazards != null).SelectMany(l => l.indoorMapHazards)
                .Select(h => h?.hazardType != null ? h.hazardType.prefabToSpawn : null).FirstOrDefault(p => p != null && p.GetComponentInChildren<SpikeRoofTrap>(true) != null);
            if (n <= 0 || spike == null)
            {
                return spike == null ? "no falling pipes (the game has no spike trap)" : "0 falling pipes";
            }
            var hung = new List<(ulong id, float high, float roof, float every)>();
            // the passages first, where one has to go through under them; then the rooms
            foreach (float widest in new[] { 7f, 16f })
            {
                foreach (var at in spots)
                {
                    if (hung.Count >= n)
                    {
                        break;
                    }
                    if (taken.Any(o => (o - at).sqrMagnitude < 81f) || !Fits(at, widest, out var pose, out float under, out float ceiling))
                    {
                        continue;
                    }
                    var made = Instantiate(spike, pose.position, pose.rotation, rm.mapPropsContainer.transform);
                    var net = made.GetComponent<NetworkObject>();
                    net.Spawn(destroyWithScene: true);
                    taken.Add(at);
                    // two out of three wait for somebody, the others go by the clock
                    hung.Add((net.NetworkObjectId, under, ceiling, dice.Next(3) > 0 ? 0f : 4f + (float)dice.NextDouble() * 6f));
                }
            }
            Net.ToAll("SuHang", w =>
            {
                w.WriteValueSafe((byte)hung.Count);
                foreach (var h in hung)
                {
                    w.WriteValueSafe(h.id);
                    w.WriteValueSafe(h.high);
                    w.WriteValueSafe(h.roof);
                    w.WriteValueSafe(h.every);
                }
            });
            return $"{hung.Count} falling pipes{(hung.Count < n ? $" (wanted {n})" : "")}";
        }

        private static bool Fits(Vector3 at, float widest, out Pose pose, out float under, out float ceiling)
        {
            pose = default;
            under = ceiling = 0f;
            if (!DunHazards.Floor(at, out var g) || g.normal.y < 0.985f || !DunHazards.Dry(g.point))
            {
                return false;
            }
            // across the narrowest way through: nobody walks round it
            var ways = Enumerable.Range(0, 8).Select(i => Quaternion.Euler(0f, i * 22.5f, 0f) * Vector3.right)
                .Select(d => (d, a: DunHazards.Free(g.point + Vector3.up * 1.2f, d, 9f), b: DunHazards.Free(g.point + Vector3.up * 1.2f, -d, 9f))).OrderBy(w => w.a + w.b).ToList();
            if (ways[0].a + ways[0].b > widest)
            {
                return false;
            }
            foreach (var (d, a, b) in ways.Where(w => w.a + w.b > Long + 0.4f).Take(3))
            {
                if (!DunHazards.Floor(g.point + d * (a + b < 7f ? (a - b) * 0.5f : 0f), out var mid) || mid.normal.y < 0.985f || Mathf.Abs(mid.point.y - g.point.y) > 0.1f)
                {
                    continue;
                }
                var turn = Quaternion.FromToRotation(Vector3.right, d);
                turn = Quaternion.Euler(0f, turn.eulerAngles.y, 0f);
                var foot = mid.point;
                float lowest = 99f;
                bool good = true;
                for (int k = 0; k < 5 && good; k++)
                {
                    var p = foot + turn * new Vector3(k == 0 ? 0f : k % 2 == 0 ? -1.15f : 1.15f, 0f, k == 0 ? 0f : k < 3 ? 0.6f : -0.6f);
                    good = DunHazards.Floor(p, out var h) && Mathf.Abs(h.point.y - foot.y) < 0.07f && Physics.Raycast(p + Vector3.up, Vector3.up, out var c, 9f, 1 << 8 | 1 << 11, QueryTriggerInteraction.Ignore) && (lowest = Mathf.Min(lowest, c.distance + 1f)) > 0f;
                }
                // as high as the roof lets it, in a round passage a little lower
                for (under = Mathf.Min(HighestHang, lowest - BundleHigh - HoistHigh); good && under >= LowestHang; under -= 0.12f)
                {
                    float low = 0.25f, top = under + BundleHigh;
                    if (!Physics.CheckBox(foot + Vector3.up * (low + top) * 0.5f, new Vector3(Long * 0.5f + 0.06f, (top - low) * 0.5f, 0.5f), turn, 1 << 8 | 1 << 11, QueryTriggerInteraction.Ignore))
                    {
                        break;
                    }
                }
                if (!good || under < LowestHang || Physics.CheckBox(foot + Vector3.up * 1.4f, new Vector3(Long * 0.5f + 0.12f, 1.1f, 0.95f), turn, 1 << 8 | 1 << 11, QueryTriggerInteraction.Ignore))
                {
                    continue;
                }
                pose = new Pose(foot, turn);
                ceiling = lowest;
                return true;
            }
            return false;
        }

        // ------------------------------------------------------------------ every copy: from a spike trap to a bundle of pipes

        public static void RegisterMessages() => Net.On("SuHang", (sender, r) =>
        {
            r.ReadValueSafe(out byte n);
            for (int i = 0; i < n; i++)
            {
                r.ReadValueSafe(out ulong id);
                r.ReadValueSafe(out float under);
                r.ReadValueSafe(out float ceiling);
                r.ReadValueSafe(out float every);
                StartOfRound.Instance.StartCoroutine(Take(id, under, ceiling, every));
            }
        });

        private static System.Collections.IEnumerator Take(ulong id, float under, float ceiling, float every)
        {
            // the trap itself may still be on its way
            for (float t = 0f; t < 20f; t += Time.deltaTime)
            {
                if (Net.Manager != null && Net.Manager.SpawnManager != null && Net.Manager.SpawnManager.SpawnedObjects.TryGetValue(id, out var net) && net != null)
                {
                    var trap = net.GetComponentInChildren<SpikeRoofTrap>(true);
                    if (trap != null)
                    {
                        net.gameObject.AddComponent<SuFall>().Hang(trap, under, ceiling, every);
                    }
                    yield break;
                }
                yield return null;
            }
            Plugin.Log.LogWarning($"Falling pipes: trap {id} never came.");
        }

        private void Hang(SpikeRoofTrap spikes, float under, float ceiling, float seconds)
        {
            trap = spikes;
            high = under;
            roof = ceiling;
            every = seconds;
            creak = every > 0f ? 0.65f : 0.03f;
            fallFor = Mathf.Sqrt(2f * high / Fall);
            foreach (var r in GetComponentsInChildren<Renderer>(true))
            {
                // what the ship's map shows of it stays
                if (r.gameObject.layer != 14)
                {
                    r.enabled = false;
                }
            }
            foreach (var c in GetComponentsInChildren<Collider>(true))
            {
                c.enabled = false;
            }
            foreach (var l in GetComponentsInChildren<Light>(true))
            {
                l.enabled = false;
            }
            foreach (var s in GetComponentsInChildren<AudioSource>(true))
            {
                s.Stop();
                s.mute = true;
            }
            if (trap.spikeTrapAnimator != null)
            {
                trap.spikeTrapAnimator.enabled = false;
            }
            Build();
            All[trap] = this;
            trap.timeSinceMovingUp = Time.realtimeSinceStartup;
            Plugin.Log.LogInfo($"Falling pipes at {transform.position}, {high:0.0} m up, {(every > 0f ? $"every {every:0.0} s" : "for whoever walks under them")}.");
        }

        private void OnDestroy()
        {
            if (trap != null)
            {
                All.Remove(trap);
            }
            foreach (var gone in All.Where(k => k.Key == null || k.Value == null).Select(k => k.Key).ToList())
            {
                All.Remove(gone);
            }
        }

        // ------------------------------------------------------------------ shapes

        private static void Shapes()
        {
            if (tube != null)
            {
                return;
            }
            // along x, one metre is one metre; two collars; open at both ends
            var prof = new[] { (-1.3f, 0.066f), (-1.3f, 0.085f), (-1.298f, 0.087f), (-1.17f, 0.087f), (-1.168f, 0.099f), (-1.10f, 0.099f), (-1.098f, 0.085f), (0f, 0.085f), (1.298f, 0.085f), (1.3f, 0.083f), (1.3f, 0.066f), (0f, 0.066f), (-1.3f, 0.066f) };
            tube = Turned("Pipe", prof, 16, 1f / Long);
            rod = Turned("Rod", new[] { (0f, 0f), (0f, 1f), (0.001f, 1f), (0.999f, 1f), (1f, 1f), (1f, 0f) }, 10, 1f);
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box = go.GetComponent<MeshFilter>().sharedMesh;
            Destroy(go);
            // a sling: a flat band once round the bundle, in the plane across the pipes
            const int n = 28;
            var v = new List<Vector3>();
            var uv = new List<Vector2>();
            var f = new List<int>();
            for (int i = 0; i <= n; i++)
            {
                float a = i * Mathf.PI * 2f / n, c = Mathf.Cos(a), s = Mathf.Sin(a), k = Mathf.Pow(Mathf.Pow(Mathf.Abs(c), 3f) + Mathf.Pow(Mathf.Abs(s), 3f), -1f / 3f);
                foreach (var (x, grow) in new[] { (-0.03f, 1f), (0.03f, 1f), (0.03f, 1.05f), (-0.03f, 1.05f) })
                {
                    v.Add(new Vector3(x, 0.5f + s * k * 0.5f * grow, c * k * 0.5f * grow));
                    uv.Add(new Vector2(0.1f + x, i * 0.2f));
                }
            }
            for (int i = 0; i < n; i++)
            {
                for (int j = 0; j < 4; j++)
                {
                    int a = i * 4 + j, b = i * 4 + (j + 1) % 4;
                    f.AddRange(new[] { a, a + 4, b, b, a + 4, b + 4 });
                }
            }
            ring = Finish("Sling", v, uv, f);

            steel = MaterialFactory.CreateLit("BowserMod.FallPipe", MaterialFactory.LoadPng(Path.Combine(ModAssets.Folder, "textures", "fall_pipe.png"), TextureWrapMode.Repeat), new Color(0.60f, 0.53f, 0.47f), "OPAQUE", 0.5f, true);
            steel.SetFloat("_Metallic", 0.45f);
            steel.SetFloat("_Smoothness", 0.36f);
            dark = MaterialFactory.CreateLit("BowserMod.FallHoist", (Texture2D)steel.GetTexture("_BaseColorMap"), new Color(0.34f, 0.30f, 0.27f), "OPAQUE", 0.5f, true);
            dark.SetFloat("_Metallic", 0.4f);
            dark.SetFloat("_Smoothness", 0.35f);
            marks = MaterialFactory.CreateUnlitShade("BowserMod.FallMarks", MaterialFactory.LoadPng(Path.Combine(ModAssets.Folder, "textures", "fall_marks.png")), new Color(0.75f, 0.75f, 0.75f));
            lampOn = MaterialFactory.CreateUnlitOpaque("BowserMod.FallLampOn", null);
            lampOn.SetColor("_UnlitColor", new Color(0.30f, 0.045f, 0.018f));
            lampOff = MaterialFactory.CreateUnlitOpaque("BowserMod.FallLampOff", null);
            lampOff.SetColor("_UnlitColor", new Color(0.05f, 0.012f, 0.008f));
        }

        private static Mesh Turned(string name, (float x, float r)[] prof, int n, float perMetre)
        {
            var v = new List<Vector3>();
            var uv = new List<Vector2>();
            var f = new List<int>();
            for (int i = 0; i + 1 < prof.Length; i++)
            {
                // every stretch by itself: sharp between them, round about the pipe
                int start = v.Count;
                for (int e = 0; e < 2; e++)
                {
                    var (x, r) = prof[i + e];
                    for (int j = 0; j <= n; j++)
                    {
                        float a = j * Mathf.PI * 2f / n;
                        v.Add(new Vector3(x, Mathf.Cos(a) * r, Mathf.Sin(a) * r));
                        uv.Add(new Vector2(x * perMetre + 0.5f, (float)j / n));
                    }
                }
                for (int j = 0; j < n; j++)
                {
                    int a = start + j, b = a + n + 1;
                    f.AddRange(new[] { a, a + 1, b, a + 1, b + 1, b });
                }
            }
            return Finish(name, v, uv, f);
        }

        private static Mesh Finish(string name, List<Vector3> v, List<Vector2> uv, List<int> f)
        {
            var m = new Mesh { name = "BowserMod." + name };
            m.SetVertices(v);
            m.SetUVs(0, uv);
            m.SetTriangles(f, 0);
            m.RecalculateNormals();
            m.RecalculateTangents();
            m.RecalculateBounds();
            return m;
        }

        private static Transform Part(Transform parent, string name, Mesh mesh, Material material)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = material;
            return go.transform;
        }

        /// <summary>People bump into the pipes on the floor, but nothing that is dropped comes to lie on them: they go up again.</summary>
        private static int LyingLayer()
        {
            if (lyingLayer < 0)
            {
                lyingLayer = 8;
                foreach (int l in new[] { 21, 25, 12, 26 })
                {
                    if (!Physics.GetIgnoreLayerCollision(3, l) && (StartOfRound.Instance.collidersAndRoomMaskAndDefault & 1 << l) == 0)
                    {
                        lyingLayer = l;
                        break;
                    }
                }
            }
            return lyingLayer;
        }

        private void Build()
        {
            Shapes();
            var all = new GameObject("BowserMod.FallingPipes").transform;
            all.SetParent(transform, false);
            // rows of three, three and two
            var rows = new[] { (0f, -1), (0f, 0), (0f, 1), (1f, -1), (1f, 0), (1f, 1), (2f, 0), (2f, 1) };
            for (int i = 0; i < Count; i++)
            {
                var (row, col) = rows[i];
                float z = row == 1f ? col * 0.178f : row == 2f ? (col - 0.5f) * 0.178f : col * 0.178f;
                var t = Part(all, "Pipe" + i, tube, steel);
                var body = t.gameObject.AddComponent<CapsuleCollider>();
                body.direction = 0;
                body.radius = R;
                body.height = Long;
                body.enabled = false;
                t.gameObject.layer = LyingLayer();
                pipes[i] = new Pipe { at = t, body = body, hung = new Vector3((i * 37 % 7 - 3) * 0.022f, R + row * 0.172f, z), roll = i * 77f };
            }
            // the hoist: a beam across, hung from the roof at both ends, two drums, a motor with a lamp
            float beam = roof - 0.16f;
            var b = Part(all, "Beam", box, dark);
            b.localPosition = new Vector3(0f, beam, 0f);
            b.localScale = new Vector3(2.3f, 0.12f, 0.16f);
            for (int e = -1; e <= 1; e += 2)
            {
                var from = new Vector3(e * 1.05f, beam, 0f);
                float up = Physics.Raycast(transform.TransformPoint(from), Vector3.up, out var c, 6f, 1 << 8 | 1 << 11, QueryTriggerInteraction.Ignore) ? c.distance + 0.05f : 0.2f;
                var post = Part(all, "Post", box, dark);
                post.localPosition = from + Vector3.up * (up * 0.5f);
                post.localScale = new Vector3(0.10f, up, 0.10f);
            }
            cables = new Transform[2];
            slings = new Transform[2];
            for (int e = 0; e < 2; e++)
            {
                float x = e == 0 ? -0.85f : 0.85f;
                var drum = Part(all, "Drum", rod, dark);
                drum.localPosition = new Vector3(x - 0.09f, beam - 0.02f, 0f);
                drum.localScale = new Vector3(0.18f, 0.15f, 0.15f);
                cables[e] = Part(all, "Cable", rod, dark);
                cables[e].localPosition = new Vector3(x, beam, 0f);
                cables[e].localRotation = Quaternion.Euler(0f, 0f, -90f);
                slings[e] = Part(all, "Sling", ring, dark);
            }
            var motor = Part(all, "Motor", box, dark);
            motor.localPosition = new Vector3(0f, beam - 0.10f, 0f);
            motor.localScale = new Vector3(0.42f, 0.24f, 0.30f);
            var glass = Part(all, "Lamp", rod, lampOn);
            glass.localPosition = new Vector3(0f, beam - 0.225f, 0f);
            glass.localRotation = Quaternion.Euler(0f, 0f, -90f);
            glass.localScale = new Vector3(0.03f, 0.035f, 0.035f);
            lamp = glass.GetComponent<MeshRenderer>();
            var floor = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Destroy(floor.GetComponent<Collider>());
            floor.name = "Marks";
            floor.transform.SetParent(all, false);
            floor.transform.localPosition = new Vector3(0f, 0.022f, 0f);
            floor.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            floor.transform.localScale = new Vector3(3.0f, 2.06f, 1f);
            var m = floor.GetComponent<MeshRenderer>();
            m.sharedMaterial = marks;
            m.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            foreach (var r in all.GetComponentsInChildren<MeshRenderer>())
            {
                r.renderingLayerMask = uint.MaxValue;
            }
            var ear = new GameObject("Sound");
            ear.transform.SetParent(all, false);
            ear.transform.localPosition = Vector3.up * 0.8f;
            sound = ModAudio.AddSource(ear, 4f, 42f);
            Show(-1f);
        }

        // ------------------------------------------------------------------ when it falls

        [HarmonyPatch(typeof(SpikeRoofTrap))]
        private static class Patches
        {
            [HarmonyPrefix]
            [HarmonyPatch(nameof(SpikeRoofTrap.Update))]
            private static bool BeforeUpdate(SpikeRoofTrap __instance)
            {
                if (All.Count == 0 || !All.TryGetValue(__instance, out var pipes))
                {
                    return true;
                }
                pipes.Watch();
                return false;
            }

            [HarmonyPrefix]
            [HarmonyPatch(nameof(SpikeRoofTrap.SpikeTrapSlam))]
            private static bool BeforeSlam(SpikeRoofTrap __instance)
            {
                if (All.Count == 0 || !All.TryGetValue(__instance, out var pipes))
                {
                    return true;
                }
                pipes.Drop();
                return false;
            }

            [HarmonyPrefix]
            [HarmonyPatch(nameof(SpikeRoofTrap.OnTriggerStay))]
            private static bool BeforeTouch(SpikeRoofTrap __instance) => All.Count == 0 || !All.ContainsKey(__instance);
        }

        private void Watch()
        {
            var me = PlayerWarp.Local;
            if (!trap.trapActive || trap.slammingDown || me == null)
            {
                return;
            }
            float idle = Time.realtimeSinceStartup - trap.timeSinceMovingUp;
            if (every > 0f)
            {
                // nobody near: it hangs still
                if (trap.IsServer && idle > every && StartOfRound.Instance.allPlayerScripts.Any(p => p.isPlayerControlled && !p.isPlayerDead && (p.transform.position - transform.position).sqrMagnitude < 900f))
                {
                    LetGo(me);
                }
                return;
            }
            bool below = Under(me.transform.position, Long * 0.5f, 4f, out var at);
            float speed = Mathf.Abs(at.z - lastZ) < 1f && Time.deltaTime > 0f ? (at.z - lastZ) / Time.deltaTime : 0f;
            lastZ = at.z;
            pace = Mathf.Lerp(pace, speed, 1f - Mathf.Exp(-12f * Time.deltaTime));
            if (idle < 0.8f || me.isPlayerDead || !below)
            {
                return;
            }
            float ahead = WalkSpeed * (creak + Mathf.Sqrt(2f * Mathf.Max(0f, high - Head) / Fall));
            if (Mathf.Abs(at.z) < 0.6f || (Mathf.Abs(at.z) < ahead && pace * at.z < 0f && Mathf.Abs(pace) > 1.5f))
            {
                LetGo(me);
            }
        }

        private void LetGo(PlayerControllerB me)
        {
            trap.SpikeTrapSlam();
            trap.SpikeTrapSlamServerRpc((int)me.playerClientId);
        }

        private bool Under(Vector3 at, float halfLong, float halfWide, out Vector3 local)
        {
            local = transform.InverseTransformPoint(at);
            return Mathf.Abs(local.x) < halfLong && Mathf.Abs(local.z) < halfWide && local.y > -0.6f && local.y < high;
        }

        /// <summary>Every copy: from now on it goes by the clock.</summary>
        internal void Drop()
        {
            trap.slammingDown = true;
            begun = Time.time;
            falling = true;
            step = 0;
            drops++;
            var dice = new System.Random(drops * 7919 + Mathf.RoundToInt(transform.position.x * 10f) + Mathf.RoundToInt(transform.position.z * 10f) * 31);
            float R1(float a, float b) => a + (float)dice.NextDouble() * (b - a);
            // seven beside each other, the last across them
            for (int i = 0; i < Count; i++)
            {
                bool over = i == Count - 1;
                pipes[i].late = R1(0f, 0.018f);
                pipes[i].hop = R1(0.16f, 0.42f);
                pipes[i].tilt = R1(5f, 12f) * (dice.Next(2) == 0 ? -1f : 1f);
                pipes[i].yaw = over ? R1(17f, 34f) * (dice.Next(2) == 0 ? -1f : 1f) : R1(-2.5f, 2.5f);
                int place = over ? 0 : Order[i];
                pipes[i].lies = over ? new Vector3(R1(-0.2f, 0.2f), R * 3f, R1(-0.2f, 0.2f)) : new Vector3(R1(-0.28f, 0.28f), R, (place - 3) * 0.265f + R1(-0.015f, 0.015f));
            }
            if (Near(45f))
            {
                Say(every > 0f ? "pipes_creak" : "pipes_latch", 0.8f);
            }
        }

        /// <summary>From left to right in the bundle, so that they do not pass through each other on the floor.</summary>
        private static readonly int[] Order = { 1, 3, 5, 0, 2, 4, 6 };

        private bool Near(float reach)
        {
            var cam = StartOfRound.Instance.activeCamera;
            return cam != null && (cam.transform.position - transform.position).sqrMagnitude < reach * reach;
        }

        private void Say(string clip, float volume)
        {
            var c = ModAudio.Clip(clip);
            if (c != null)
            {
                sound.PlayOneShot(c, volume * ModAudio.SfxVolume);
            }
        }

        private void Update()
        {
            if (trap == null)
            {
                return;
            }
            bool armed = trap.trapActive && !falling;
            if (armed != armedLook)
            {
                armedLook = armed;
                lamp.sharedMaterial = armed ? lampOn : lampOff;
            }
            if (!falling)
            {
                return;
            }
            float t = Time.time - begun, hit = creak + fallFor;
            if (step == 0 && t >= creak)
            {
                step = 1;
                if (every > 0f)
                {
                    Say("pipes_latch", 0.8f);
                }
            }
            if (step == 1 && t >= hit - HitInSound)
            {
                step = 2;
                float loud = Mathf.Clamp01(ModConfig.SumpFallingPipesVolume.Value);
                Say("pipes_fall", loud);
                WalkieTalkie.TransmitOneShotAudio(sound, ModAudio.Clip("pipes_fall"), loud * 0.8f);
            }
            if (step >= 1 && step < 3)
            {
                Strike(high - 0.5f * Fall * Mathf.Pow(Mathf.Min(t, hit) - creak, 2f));
            }
            if (step == 2 && t >= hit)
            {
                step = 3;
                Hit();
            }
            if (step == 3 && t >= hit + 0.75f)
            {
                step = 4;
                Bodies(true);
            }
            if (step == 4 && t >= hit + LieFor)
            {
                step = 5;
                Bodies(false);
                if (Near(30f))
                {
                    Say("pipes_hoist", 0.55f);
                }
            }
            if (t >= hit + LieFor + WindFor)
            {
                falling = false;
                trap.slammingDown = false;
                trap.timeSinceMovingUp = Time.realtimeSinceStartup;
            }
            if (Near(60f))
            {
                Show(falling ? t : -1f);
            }
        }

        private void Bodies(bool on)
        {
            foreach (var p in pipes)
            {
                p.body.enabled = on;
            }
        }

        /// <summary>The bundle is this high: whoever it has reached.</summary>
        private void Strike(float bottom)
        {
            var me = PlayerWarp.Local;
            if (me != null && !me.isPlayerDead && Under(me.transform.position, KillHalfLong, KillHalfWide, out var at) && bottom < at.y + (me.isCrouching ? 1.4f : Head))
            {
                Plugin.Log.LogInfo($"Falling pipes: on the head at {at}.");
                me.KillPlayer(Vector3.down * 17f, spawnBody: true, CauseOfDeath.Crushing);
            }
        }

        private void Hit()
        {
            RoundManager.Instance.PlayAudibleNoise(transform.position, 28f, 0.9f, 0, false, 14643);
            if (Near(9f))
            {
                HUDManager.Instance.ShakeCamera(Near(5f) ? ScreenShakeType.Big : ScreenShakeType.Small);
            }
            foreach (var mob in RoundManager.Instance.SpawnedEnemies.ToArray())
            {
                if (mob != null && !mob.isEnemyDead && mob.IsOwner && mob.enemyType.canDie && Under(mob.transform.position, KillHalfLong, KillHalfWide, out _))
                {
                    Plugin.Log.LogInfo($"Falling pipes: on {mob.enemyType.enemyName}.");
                    mob.KillEnemyOnOwnerClient();
                }
            }
        }

        // ------------------------------------------------------------------ where everything is at a moment of the fall

        private static float Smooth(float t) => Mathf.SmoothStep(0f, 1f, t);

        private void Show(float t)
        {
            float hit = creak + fallFor, up = Smooth((t - hit - LieFor - 0.75f) / (WindFor - 0.95f)), gather = Smooth((t - hit - LieFor) / 0.9f);
            bool hangs = t < 0f, wound = !hangs && t > hit + LieFor;
            for (int i = 0; i < Count; i++)
            {
                ref var p = ref pipes[i];
                var hung = p.hung + Vector3.up * high;
                Vector3 at;
                float yaw = 0f, tilt = 0f, roll = p.roll;
                if (hangs)
                {
                    at = hung;
                }
                else if (wound)
                {
                    at = Vector3.Lerp(p.lies, p.hung + Vector3.up * 0.05f, gather);
                    at.y += Mathf.Sin(gather * Mathf.PI) * 0.12f + up * (high - 0.05f);
                    yaw = p.yaw * (1f - gather);
                    tilt = Mathf.Sin(t * 2.3f) * 1.6f * gather * (1f - up);
                    roll += (p.lies.z - p.hung.z) / R * Mathf.Rad2Deg * (1f - gather);
                }
                else if (t < creak)
                {
                    at = hung + Vector3.down * (0.05f * Smooth(t / 0.12f) * (creak > 0.2f ? 1f : 0f)) + new Vector3(0f, 0f, creak > 0.2f ? 0.012f * Mathf.Sin(t * 19f + i) : 0f);
                }
                else
                {
                    float since = t - creak - p.late, floor = Mathf.Max(p.hung.y, p.lies.y), down = Mathf.Sqrt(2f * Mathf.Max(0.1f, hung.y - floor) / Fall);
                    if (since < down)
                    {
                        at = hung + Vector3.down * (0.5f * Fall * Mathf.Max(0f, since) * Mathf.Max(0f, since));
                        tilt = p.tilt * 0.35f * Mathf.Clamp01(since / down);
                    }
                    else
                    {
                        // two hops, each lower than the one before, while they roll apart
                        float s = since - down, long1 = 2f * Mathf.Sqrt(2f * p.hop / Pull), low = p.hop * 0.2f, long2 = 2f * Mathf.Sqrt(2f * low / Pull), hop = 0f;
                        if (s < long1)
                        {
                            hop = p.hop * (1f - Mathf.Pow(2f * s / long1 - 1f, 2f));
                            tilt = p.tilt * Mathf.Sin(Mathf.PI * s / long1 + 0.35f * (1f - s / long1));
                        }
                        else if (s < long1 + long2)
                        {
                            hop = low * (1f - Mathf.Pow(2f * (s - long1) / long2 - 1f, 2f));
                            tilt = -p.tilt * 0.4f * Mathf.Sin(Mathf.PI * (s - long1) / long2);
                        }
                        float apart = 1f - Mathf.Pow(1f - Mathf.Clamp01(s / 0.7f), 2f);
                        at = Vector3.Lerp(p.hung, p.lies, apart);
                        at.y = Mathf.Lerp(floor, p.lies.y, apart) + hop + Mathf.Abs(Mathf.Sin(tilt * Mathf.Deg2Rad)) * Long * 0.5f;
                        yaw = p.yaw * apart;
                        roll += (p.lies.z - p.hung.z) / R * Mathf.Rad2Deg * apart;
                    }
                }
                p.at.localPosition = at;
                p.at.localRotation = Quaternion.Euler(0f, yaw, tilt) * Quaternion.Euler(roll, 0f, 0f);
            }
            // the slings go down with them, lie flat when they burst apart, and close again
            float bundle = hangs || t < creak ? high : wound ? 0.05f + up * (high - 0.05f) : Mathf.Max(0f, high - 0.5f * Fall * (t - creak) * (t - creak));
            float flat = hangs ? 0f : wound ? 1f - gather : Mathf.Clamp01((t - hit) / 0.25f);
            for (int e = 0; e < 2; e++)
            {
                float x = e == 0 ? -0.85f : 0.85f, tall = Mathf.Lerp(BundleHigh, 0.05f, flat), top = bundle - 0.012f + tall;
                slings[e].localPosition = new Vector3(x, bundle - 0.012f, 0f);
                slings[e].localScale = new Vector3(1f, tall + 0.024f, Mathf.Lerp(BundleHalf * 2f, 0.9f, flat));
                float beam = roof - 0.16f;
                cables[e].localScale = new Vector3(Mathf.Max(0.05f, beam - top), 0.011f, 0.011f);
            }
        }

        // ------------------------------------------------------------------ tests

        internal string Report() => $"at {transform.position} turn {transform.eulerAngles.y:0} high {high:0.00} roof {roof:0.00} {(every > 0f ? $"every {every:0.0} s" : "eye")} active {trap.trapActive} falling {falling} drops {drops} layer {LyingLayer()} code {trap.transform.root.GetComponentInChildren<TerminalAccessibleObject>()?.objectCode}";

        internal bool Clocked => every > 0f;
    }
}

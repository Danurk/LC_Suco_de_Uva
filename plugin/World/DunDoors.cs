using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DunGen;
using HarmonyLib;
using Unity.Netcode;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BowserMod.World
{
    /// <summary>
    /// Doors that can be locked, for the mod's own interiors: the game's double door in the look of the place. The game locks some of them by itself
    /// every day and leaves keys lying about, as in its own interiors. A door only stands where everything that matters (the front door, the fire
    /// exits, the last room) can still be reached with all doors shut, so a lock never keeps anybody in: it hides rooms, or a shorter way.
    /// Which passages get one follows from the day's seed, so every copy builds the same walls round them; the host's game spawns the doors.
    /// </summary>
    [HarmonyPatch]
    internal class DunDoors : MonoBehaviour
    {
        private const string Prefab = "GlassDoubleDoorsMapModel";
        // the game's door: outside of its frame, and where the middle of the frame lies seen from the door's own origin
        private const float FrameW = 3.44f, FrameH = 3.30f;

        /// <summary>
        /// One kind of door and the rooms it belongs in. It only hangs between two rooms of the same kind, built by somebody: never in the mouth of
        /// a cave, in a pipe or in flesh.
        /// </summary>
        private class Look
        {
            /// <summary>Materials of the place: plate, what lies on it, what is set into it, the frame and the wall around it. Null: as the game made it.</summary>
            public string leaf, trim, pane, frame, wall;
            public Action<Leaf> shape;
            public HashSet<string> rooms;
            /// <summary>The passages laid between the rooms carry no name of their own; they belong here if they are made of one of these, and of none of those.</summary>
            public string[] passage, never = new string[0];
            /// <summary>The rooms bring leaves of their own for each doorway (the hospital).</summary>
            public bool own;

            public Look(string names) => rooms = names == null ? null : new HashSet<string>(names.Split(' '));

            public bool Has(Tile t)
            {
                string n = t.name.Replace("(Clone)", "");
                if (rooms == null || rooms.Contains(n))
                {
                    return true;
                }
                if (passage == null || !n.StartsWith("Tunnel"))
                {
                    return false;
                }
                var made = new HashSet<string>(t.GetComponentsInChildren<Renderer>(true).SelectMany(r => r.sharedMaterials).Where(m => m != null).Select(m => m.name.Replace(" (Instance)", "")));
                return passage.Any(made.Contains) && !never.Any(made.Contains);
            }
        }

        // Halcyon has none: its rooms are caves, and its ruins lie under water
        private static readonly Dictionary<string, Look[]> Looks = new Dictionary<string, Look[]>
        {
            [Vesper.VpWard.FlowName] = new[] { new Look(null) { own = true } },
            [Votive.VtCrypt.FlowName] = new[]
            {
                new Look("Baths BellRoom Camp Canal Causeway Cells Chasm Cistern Colonnade CrossVault EyeWell FeedFloor Idol JarStore Lanes LowCrypt MuralHall MuralHallB PoolCourt Rotunda Shaft Shrine Stairs StepWell Tablets Terraces Throat Treasury Zig")
                    { shape = Leaf.Stone, leaf = "CrStone", trim = "CrStone", pane = "VtBronze", frame = "CrStone", wall = "CrStone", passage = new[] { "CrStone" } },
            },
            [Pyre.PyHell.FlowName] = new[]
            {
                new Look("Bellows ChainPit Confession Crossing Descent Furnace Gallery GalleryB Ossuary Oubliette Reliquary ScaleHall Threshold Toll Winding")
                    { shape = Leaf.Planks, leaf = "HlWood", trim = "HlIron", pane = "HlIron", frame = "HlStone", wall = "HlStone", passage = new[] { "HlStone" }, never = new[] { "HlFlesh", "HlRock", "HlBasalt", "HlSkin" } },
            },
            [Sump.SuPipes.FlowName] = new[]
            {
                new Look("Drain Filters Gears Gorge Heart Intake Junction Mouths PumpHall Stairwell Store Sunk SwitchRoom ValveRoom Watch")
                    { shape = Leaf.Hatch, leaf = "SuPlate", trim = "SuRust", pane = "SuYellow", frame = "SuRust", wall = "SuConcrete", passage = new[] { "SuConcrete" }, never = new[] { "SuRock", "SuSheet", "SuTimber" } },
            },
            [Gallifrey.GaArk.FlowName] = new[]
            {
                new Look("Engine Pool RoundBend RoundHall RoundHallB RoundKnot")
                    { shape = Leaf.Roundels, leaf = "AkShell", trim = "AkBrass", pane = "AkRoundDim", frame = "AkBrass", wall = "AkShell", passage = new[] { "AkRound", "AkRoundDim", "AkRoundBlue" }, never = new[] { "AkCoral", "AkCut" } },
                new Look("BookVoid ClockHall Council GrandStair Lounge MarbleCross MarbleGallery Orrery Palace Scriptorium SpiralLib StatueGallery Study Throne Vestry Wardrobe")
                    { shape = Leaf.Panels, leaf = "AkWoodDark", trim = "AkGold", pane = "AkWood", frame = "AkWoodDark", wall = "AkCream", passage = new[] { "AkGold", "AkCream" }, never = new[] { "AkRound", "AkRoundDim", "AkCoral", "AkCut" } },
                new Look("Cell Cloister StoneWalk Tombs")
                    { shape = Leaf.Planks, leaf = "AkWoodDark", trim = "AkIron", pane = "AkIron", frame = "AkCut", wall = "AkCut", passage = new[] { "AkCut" }, never = new[] { "AkCoral" } },
                new Look("Console RingTunnel Workshop")
                    { shape = Leaf.Iron, leaf = "AkBrass", trim = "AkIron", pane = "AkDark", frame = "AkIron", wall = "AkRivet" },
            },
        };

        /// <summary>
        /// One leaf in the measures of the game's own (x through the door, y from the hinge 0..1.5, z up -2.52..0.62), the same from both sides.
        /// Parts: 0 plate, 1 what lies on it, 2 what is set into it.
        /// </summary>
        private class Leaf
        {
            private const float Mid = 0.035f, Low = -2.515f, Top = 0.615f, Wide = 1.505f;
            private readonly List<Vector3> v = new List<Vector3>(), n = new List<Vector3>();
            private readonly List<Vector2> uv = new List<Vector2>();
            private readonly List<Color> tones = new List<Color>();
            /// <summary>The layers of the rooms' stone: black is the plain block, red the pale sand on it, green the dark rock.</summary>
            private Color tone = Color.black;
            private readonly List<int>[] t = { new List<int>(), new List<int>(), new List<int>() };

            /// <summary>A block: y from-to, up from-to (0 = foot of the leaf, 3.13 = top), how thick.</summary>
            private void Block(int part, float y0, float y1, float up0, float up1, float thick)
            {
                var c = new Vector3(Mid, (y0 + y1) / 2f, Low + (up0 + up1) / 2f);
                var e = new Vector3(thick / 2f, (y1 - y0) / 2f, (up1 - up0) / 2f);
                foreach (var f in new[] { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back })
                {
                    var a = Mathf.Abs(f.z) > 0.5f ? Vector3.up : Vector3.forward;
                    var b = Vector3.Cross(f, a);
                    int q = v.Count;
                    for (int i = 0; i < 4; i++)
                    {
                        Point(c + Vector3.Scale(e, f + b * (i % 2 == 0 ? -1 : 1) + a * (i < 2 ? -1 : 1)), f, b, a);
                    }
                    Face(part, q, q + 2, q + 1, f);
                    Face(part, q + 1, q + 2, q + 3, f);
                }
            }

            private void Point(Vector3 p, Vector3 normal, Vector3 b, Vector3 a)
            {
                v.Add(p);
                n.Add(normal);
                tones.Add(tone);
                uv.Add(new Vector2(Vector3.Dot(p, b), Vector3.Dot(p, a)) * 0.45f);
            }

            private void Face(int part, int a, int b, int c, Vector3 f)
            {
                bool over = Vector3.Dot(Vector3.Cross(v[b] - v[a], v[c] - v[a]), f) < 0f;
                t[part].Add(a);
                t[part].Add(over ? c : b);
                t[part].Add(over ? b : c);
            }

            /// <summary>A disc on both sides, with a slanted rim; inside: how far in the flat part begins.</summary>
            private void Disc(int part, float y, float up, float r, float thick, float inside, int sides = 24)
            {
                foreach (int s in new[] { -1, 1 })
                {
                    var f = Vector3.right * s;
                    int q = v.Count;
                    Point(new Vector3(Mid + s * thick / 2f, y, Low + up), f, Vector3.up, Vector3.forward);
                    for (int ring = 0; ring < 3; ring++)
                    {
                        for (int i = 0; i < sides; i++)
                        {
                            float a = i * Mathf.PI * 2f / sides, w = ring == 0 ? r * inside : ring == 1 ? r * inside : r;
                            var o = new Vector3(0f, Mathf.Cos(a), Mathf.Sin(a));
                            Point(new Vector3(Mid + s * (ring == 2 ? 0.03f : thick / 2f), y, Low + up) + o * w, ring == 0 ? f : (f + o * 0.9f).normalized, Vector3.up, Vector3.forward);
                        }
                    }
                    for (int i = 0; i < sides; i++)
                    {
                        int k = (i + 1) % sides, a = q + 1 + sides, b = a + sides;
                        Face(part, q, q + 1 + i, q + 1 + k, f);
                        Face(part, a + i, b + i, a + k, f);
                        Face(part, a + k, b + i, b + k, f);
                    }
                }
            }

            private void Border(int part, float w, float thick)
            {
                Block(part, 0f, Wide, 0f, w, thick);
                Block(part, 0f, Wide, 3.13f - w, 3.13f, thick);
                Block(part, 0f, w, w, 3.13f - w, thick);
                Block(part, Wide - w, Wide, w, 3.13f - w, thick);
            }

            /// <summary>The bar one pulls at, held off the plate.</summary>
            private void Handle(int part, float up, float half)
            {
                Block(part, 1.30f, 1.36f, up - half, up + half, 0.24f);
                Block(0, 1.29f, 1.37f, up - half + 0.05f, up + half - 0.05f, 0.18f);
            }

            /// <summary>A line that winds into itself in a square, as on the pillars of the old city.</summary>
            private void Fret(int part, float y, float up, float half, float bar, float thick)
            {
                float a = -half, b = half, c = -half, d = half;   // left, right, low, high edge of what is still free
                for (int i = 0; b - a > bar * 1.5f && d - c > bar * 1.5f; i++)
                {
                    switch (i % 4)
                    {
                        case 0: Block(part, y + a - (i > 0 ? bar : 0f), y + b, up + c, up + c + bar, thick); c += bar * 2f; break;
                        case 1: Block(part, y + b - bar, y + b, up + c - bar, up + d, thick); b -= bar * 2f; break;
                        case 2: Block(part, y + a, y + b + bar, up + d - bar, up + d, thick); d -= bar * 2f; break;
                        default: Block(part, y + a, y + a + bar, up + c, up + d + bar, thick); a += bar * 2f; break;
                    }
                }
            }

            /// <summary>The old city: a heavy slab, cut with the winding squares and waves of its pillars, with a bronze ring to pull at.</summary>
            public static void Stone(Leaf l)
            {
                l.tone = new Color(0f, 1f, 0f, 1f);
                l.Block(0, 0f, Wide, 0f, 3.13f, 0.11f);
                l.tone = new Color(0.25f, 0f, 0f, 1f);
                l.Border(0, 0.13f, 0.20f);
                l.Block(0, 0.13f, Wide - 0.13f, 1.18f, 1.27f, 0.20f);
                l.Block(0, 0.13f, Wide - 0.13f, 1.70f, 1.79f, 0.20f);
                l.tone = new Color(0.6f, 0f, 0f, 1f);
                l.Fret(1, 0.7525f, 2.395f, 0.54f, 0.085f, 0.19f);
                l.Fret(1, 0.7525f, 0.655f, 0.46f, 0.085f, 0.19f);
                for (int i = 0; i < 3; i++)
                {
                    l.Block(1, 0.20f, 1.30f, 1.335f + i * 0.125f, 1.395f + i * 0.125f, 0.175f);
                }
                l.tone = Color.black;
                l.Disc(2, 1.33f, 1.485f, 0.13f, 0.27f, 0.75f, 16);
            }

            /// <summary>The keep, and the old stone under the ship: thick planks, held by iron.</summary>
            public static void Planks(Leaf l)
            {
                float[] deep = { 0.100f, 0.088f, 0.106f, 0.092f, 0.102f, 0.090f };
                for (int i = 0; i < 6; i++)
                {
                    l.Block(0, i * Wide / 6f + 0.004f, (i + 1) * Wide / 6f - 0.004f, 0f, 3.13f, deep[i]);
                }
                l.Block(1, 0.01f, Wide - 0.01f, 0.01f, 3.12f, 0.05f);
                foreach (float up in new[] { 0.42f, 1.58f, 2.74f })
                {
                    l.Block(1, 0f, 1.10f, up - 0.065f, up + 0.065f, 0.135f);
                    l.Block(1, 1.10f, 1.30f, up - 0.040f, up + 0.040f, 0.130f);
                    l.Disc(1, 1.32f, up, 0.075f, 0.140f, 0.8f, 12);
                    for (int i = 0; i < 5; i++)
                    {
                        l.Disc(1, 0.125f + i * 0.25f, up, 0.030f, 0.175f, 0.5f, 8);
                    }
                }
                l.Block(1, 1.24f, 1.42f, 1.20f, 1.40f, 0.125f);
                l.Disc(2, 1.33f, 1.18f, 0.095f, 0.21f, 0.8f, 16);
            }

            /// <summary>The halls of Gallifrey: dark panelled wood with golden beads, and the round writing of the place.</summary>
            public static void Panels(Leaf l)
            {
                l.Block(0, 0f, Wide, 0f, 3.13f, 0.08f);
                l.Border(0, 0.15f, 0.115f);
                l.Block(0, 0.15f, Wide - 0.15f, 1.16f, 1.34f, 0.115f);
                void Bead(float y0, float y1, float u0, float u1)
                {
                    const float w = 0.028f;
                    l.Block(1, y0, y1, u0, u0 + w, 0.125f);
                    l.Block(1, y0, y1, u1 - w, u1, 0.125f);
                    l.Block(1, y0, y0 + w, u0 + w, u1 - w, 0.125f);
                    l.Block(1, y1 - w, y1, u0 + w, u1 - w, 0.125f);
                }
                Bead(0.15f, Wide - 0.15f, 0.15f, 1.16f);
                Bead(0.15f, Wide - 0.15f, 1.34f, 2.98f);
                l.Block(2, 0.30f, Wide - 0.30f, 0.30f, 1.01f, 0.10f);
                l.Block(2, 0.30f, Wide - 0.30f, 1.49f, 2.83f, 0.10f);
                l.Disc(1, 0.7525f, 2.16f, 0.37f, 0.118f, 0.96f, 32);
                l.Disc(0, 0.7525f, 2.16f, 0.335f, 0.126f, 0.97f, 32);
                foreach (var (y, up, r) in new[] { (0.66f, 2.25f, 0.135f), (0.90f, 2.06f, 0.095f), (0.70f, 1.96f, 0.060f), (0.93f, 2.27f, 0.045f) })
                {
                    l.Disc(1, y, up, r, 0.133f, 0.95f, 20);
                    l.Disc(0, y, up, r * 0.80f, 0.140f, 0.95f, 20);
                }
                l.Handle(1, 1.62f, 0.26f);
            }

            /// <summary>The engine side of the ship: riveted metal with a barred slit.</summary>
            public static void Iron(Leaf l)
            {
                l.Block(0, 0f, Wide, 0f, 2.05f, 0.08f);
                l.Block(0, 0f, Wide, 2.35f, 3.13f, 0.08f);
                l.Block(0, 0f, 0.30f, 2.05f, 2.35f, 0.08f);
                l.Block(0, 1.20f, Wide, 2.05f, 2.35f, 0.08f);
                l.Block(2, 0.30f, 1.20f, 2.05f, 2.35f, 0.02f);
                for (int i = 0; i < 5; i++)
                {
                    l.Block(1, 0.42f + i * 0.165f, 0.46f + i * 0.165f, 2.03f, 2.37f, 0.10f);
                }
                foreach (float up in new[] { 0.12f, 0.98f, 1.86f, 2.52f, 2.92f })
                {
                    l.Block(1, 0f, Wide, up - 0.075f, up + 0.075f, 0.13f);
                    for (int i = 0; i < 6; i++)
                    {
                        l.Disc(0, 0.12f + i * 0.252f, up, 0.042f, 0.19f, 0.5f, 10);
                    }
                }
                for (int i = 1; i < 4; i++)
                {
                    l.Block(0, i * 0.376f - 0.02f, i * 0.376f + 0.02f, 0.2f, 1.78f, 0.11f);
                }
                l.Handle(1, 1.42f, 0.24f);
            }

            /// <summary>Between the pipes: pressed steel, ribs, a lever across and a warning strip at the foot.</summary>
            public static void Hatch(Leaf l)
            {
                l.Block(0, 0f, Wide, 0f, 3.13f, 0.07f);
                l.Border(1, 0.09f, 0.13f);
                for (int i = 0; i < 6; i++)
                {
                    float up = 0.62f + i * 0.41f;
                    if (i != 2)
                    {
                        l.Block(0, 0.17f, 1.33f, up - 0.055f, up + 0.055f, 0.12f);
                    }
                }
                l.Block(2, 0.12f, 1.38f, 0.14f, 0.34f, 0.085f);
                l.Block(1, 0.14f, 1.42f, 1.385f, 1.495f, 0.16f);
                l.Disc(1, 0.76f, 1.44f, 0.19f, 0.22f, 0.7f);
                l.Disc(2, 0.76f, 1.44f, 0.07f, 0.27f, 0.6f, 12);
            }

            /// <summary>The rooms with the round lights: the same lights, one over the other.</summary>
            public static void Roundels(Leaf l)
            {
                l.Block(0, 0f, Wide, 0f, 3.13f, 0.07f);
                l.Border(1, 0.05f, 0.10f);
                for (int i = 0; i < 4; i++)
                {
                    float up = 0.45f + i * 0.743f;
                    l.Disc(0, 0.70f, up, 0.350f, 0.150f, 0.90f, 32);
                    l.Disc(2, 0.70f, up, 0.290f, 0.165f, 0.93f, 32);
                }
                l.Handle(1, 1.56f, 0.34f);
            }

            public Mesh Make()
            {
                var m = new Mesh { name = "DD_Leaf", subMeshCount = 3 };
                m.SetVertices(v);
                m.SetNormals(n);
                m.SetUVs(0, uv);
                m.SetColors(tones);
                for (int i = 0; i < 3; i++)
                {
                    m.SetTriangles(t[i], i);
                }
                m.RecalculateTangents();
                return m;
            }
        }

        private readonly Dictionary<Look, Mesh> leaves = new Dictionary<Look, Mesh>();

        private class Door
        {
            public Transform mark;
            public Vector3 scale, at;
            public Vector2 size;
            public bool done;
            public DoorLock door;
            public Look look;
            public Transform own;
            public float wait;
        }

        private readonly List<Door> doors = new List<Door>();
        private readonly HashSet<Doorway> ways = new HashSet<Doorway>();

        /// <summary>A door of ours hangs in this passage: whatever the room would put there itself stays away.</summary>
        internal static bool Has(Doorway w) => Instance != null && w != null && (Instance.ways.Contains(w) || Instance.ways.Contains(w.ConnectedDoorway));
        private readonly Dictionary<string, Material> mats = new Dictionary<string, Material>();
        internal static DunDoors Instance;
        internal static string Last = "no doors today";

        /// <summary>After the passages between the rooms are laid (they are part of the plan), before anything is counted, baked or spawned.</summary>
        [HarmonyPrefix]
        [HarmonyPriority(Priority.Last)]
        [HarmonyPatch(typeof(Dungeon), "PostGenerateDungeon")]
        private static void Plan(Dungeon __instance, DungeonGenerator dungeonGenerator)
        {
            if (dungeonGenerator?.DungeonFlow == null || !Looks.TryGetValue(dungeonGenerator.DungeonFlow.name, out var looks) || ModConfig.InteriorDoors.Value <= 0)
            {
                return;
            }
            try
            {
                var go = new GameObject("BowserMod.Doors");
                go.transform.SetParent(__instance.transform, false);
                go.AddComponent<DunDoors>().Build(__instance, looks, dungeonGenerator.Seed);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("Interior doors failed: " + e);
            }
        }

        private static GameObject Source() => Resources.FindObjectsOfTypeAll<NetworkObject>().Select(n => n.gameObject).FirstOrDefault(g => g.name == Prefab && !g.scene.IsValid());

        private void Build(Dungeon d, Look[] looks, int seed)
        {
            Instance = this;
            var prefab = Source();
            if (prefab == null)
            {
                Last = "the game's double door is missing";
                Plugin.Log.LogWarning("Interior doors: " + Last);
                return;
            }
            foreach (var m in d.GetComponentsInChildren<Renderer>(true).SelectMany(r => r.sharedMaterials).Where(m => m != null))
            {
                mats[m.name.Replace(" (Instance)", "")] = m;
            }
            // rooms that are not in today's plan are loaded all the same
            var wanted = new HashSet<string>(looks.SelectMany(l => new[] { l.leaf, l.trim, l.pane, l.frame, l.wall }).Where(n => n != null && !mats.ContainsKey(n)));
            if (wanted.Count > 0)
            {
                foreach (var m in Resources.FindObjectsOfTypeAll<Material>().Where(m => wanted.Contains(m.name)))
                {
                    mats[m.name] = m;
                }
                foreach (var n in wanted.Where(n => !mats.ContainsKey(n)))
                {
                    Plugin.Log.LogWarning($"Interior doors: no material {n}.");
                }
            }
            var root = prefab.transform;
            var frame = root.Find("DoorFrame");
            var fb = frame.GetComponent<MeshFilter>().sharedMesh.bounds;
            var middle = root.InverseTransformPoint(frame.TransformPoint(fb.center));
            var picked = Choose(d, looks, new System.Random(seed * 31 + 7), out int could);
            foreach (var way in picked)
            {
                ways.Add(way);
                var turn = Quaternion.LookRotation(way.transform.forward);
                var at = way.transform.position;
                var size = Opening(at, turn);
                var look = Kind(way, looks);
                var scale = new Vector3(Mathf.Clamp((size.x + 0.12f) / FrameW, 1f, 1.12f), Mathf.Clamp((size.y + 0.06f) / FrameH, 1f, 1.2f), 1f);
                if (look.own)
                {
                    // the leaves of the house fill the whole doorway, and it has a frame
                    scale = new Vector3(1.067f, 1.115f, 1f);
                }
                var mark = new GameObject("DD_Door").transform;
                mark.SetParent(way.Tile.transform, false);
                mark.SetPositionAndRotation(at - turn * new Vector3(middle.x * scale.x, 0f, middle.z), turn);
                mark.gameObject.AddComponent<SpawnSyncedObject>().spawnPrefab = prefab;
                if (!look.own)
                {
                    Wall(way, look, size, scale, at, turn);
                }
                doors.Add(new Door { mark = mark, scale = scale, at = at, size = size, look = look, own = look.own ? Leaves(way) : null });
            }
            Last = $"{doors.Count} of {could} possible";
            Plugin.Log.LogInfo($"Interior doors: {Last}, between {string.Join(", ", picked.Select(w => w.Tile.name.Replace("(Clone)", "") + " and " + w.ConnectedDoorway.Tile.name.Replace("(Clone)", "") + " (" + (Kind(w, looks).shape?.Method.Name ?? "own") + ")"))}.");
            StartCoroutine(Dress());
        }

        // ------------------------------------------------------------------ where

        private static List<Doorway> Choose(Dungeon d, Look[] looks, System.Random dice, out int could)
        {
            var start = d.MainPathTiles[0];
            var need = new HashSet<Tile> { start, d.MainPathTiles[d.MainPathTiles.Count - 1] };
            foreach (var t in d.AllTiles)
            {
                // fire exits, and rooms with a machine or a creature of their own the day is built around
                if (t.GetComponentsInChildren<SpawnSyncedObject>().Any(s => s.spawnPrefab != null && s.spawnPrefab.GetComponentInChildren<EntranceTeleport>(true) != null) || t.GetComponentsInChildren<Transform>().Any(x => x.name.EndsWith("ApparatusSpawn")) || Vesper.VpPatients.IsRoom(t))
                {
                    need.Add(t);
                }
            }
            var all = d.AllTiles.SelectMany(t => t.UsedDoorways).Where(w => w.ConnectedDoorway != null && w.ConnectedDoorway.Tile != null && Before(w) && Kind(w, looks) != null && Fits(w, start)).ToList();
            could = all.Count;
            all = all.OrderBy(Order).ToList();
            for (int i = all.Count - 1; i > 0; i--)
            {
                int j = dice.Next(i + 1);
                (all[i], all[j]) = (all[j], all[i]);
            }
            // rooms nobody has to go through come first: something to find behind the lock
            var shut = new HashSet<Doorway>();
            var chosen = new List<Doorway>();
            int most = Mathf.Clamp(Mathf.RoundToInt(d.AllTiles.Count / 9f), 3, ModConfig.InteriorDoors.Value);
            for (int round = 0; round < 2; round++)
            {
                foreach (var w in all)
                {
                    if (chosen.Count >= (round == 0 ? (most + 1) / 2 : most))
                    {
                        break;
                    }
                    if (chosen.Contains(w) || chosen.Any(c => (c.transform.position - w.transform.position).sqrMagnitude < 144f))
                    {
                        continue;
                    }
                    shut.Add(w);
                    shut.Add(w.ConnectedDoorway);
                    var open = Reach(start, shut);
                    int lost = d.AllTiles.Count - open.Count;
                    if (need.All(open.Contains) && lost <= d.AllTiles.Count / 5 && (round == 1 || lost > 0 && !open.Contains(w.ConnectedDoorway.Tile) | !open.Contains(w.Tile)))
                    {
                        chosen.Add(w);
                    }
                    else
                    {
                        shut.Remove(w);
                        shut.Remove(w.ConnectedDoorway);
                    }
                }
            }
            return chosen;
        }

        private static Look Kind(Doorway w, Look[] looks) => looks.FirstOrDefault(l => l.Has(w.Tile) && l.Has(w.ConnectedDoorway.Tile) && (!l.own || Leaves(w) != null));

        /// <summary>The pair of leaves the room itself has for this doorway.</summary>
        private static Transform Leaves(Doorway w) => new[] { w.Tile, w.ConnectedDoorway.Tile }.SelectMany(t => t.GetComponentsInChildren<Transform>(true))
            .FirstOrDefault(t => t.name == "WD_Leaves" && (t.position - w.transform.position).sqrMagnitude < 0.25f);

        private static float Order(Doorway w) => w.transform.position.x * 7.13f + w.transform.position.z * 3.71f + w.transform.position.y;

        /// <summary>Each pair once.</summary>
        private static bool Before(Doorway w)
        {
            var o = w.ConnectedDoorway.Tile.transform.position - w.Tile.transform.position;
            return Mathf.Abs(o.x) > 0.01f ? o.x > 0f : Mathf.Abs(o.z) > 0.01f ? o.z > 0f : o.y > 0f;
        }

        private static HashSet<Tile> Reach(Tile from, HashSet<Doorway> shut)
        {
            var open = new HashSet<Tile> { from };
            var todo = new Queue<Tile>(open);
            while (todo.Count > 0)
            {
                foreach (var w in todo.Dequeue().UsedDoorways)
                {
                    if (w.ConnectedDoorway != null && !shut.Contains(w) && open.Add(w.ConnectedDoorway.Tile))
                    {
                        todo.Enqueue(w.ConnectedDoorway.Tile);
                    }
                }
            }
            return open;
        }

        /// <summary>Two rooms door to door (no passage between), on level dry ground, not the first room.</summary>
        private static bool Fits(Doorway w, Tile start)
        {
            var o = w.ConnectedDoorway;
            if (Vesper.VpPatients.IsRoom(w.Tile) || Vesper.VpPatients.IsRoom(o.Tile))
            {
                return false;
            }
            if (w.Tile == start || o.Tile == start || (w.transform.position - o.transform.position).sqrMagnitude > 0.25f || Mathf.Abs(w.transform.forward.y) > 0.05f || w.Socket.name.Contains("Wet") || o.Socket.name.Contains("Wet"))
            {
                return false;
            }
            Physics.SyncTransforms();
            float y = w.transform.position.y;
            for (int i = -2; i <= 2; i++)
            {
                var p = w.transform.position + w.transform.forward * (i * 0.8f);
                for (int k = -1; k <= 1; k++)
                {
                    if (!Physics.Raycast(p + w.transform.right * k * 0.9f + Vector3.up * 1.2f, Vector3.down, out var hit, 2f, 1 << 8, QueryTriggerInteraction.Ignore) || Mathf.Abs(hit.point.y - y) > 0.14f)
                    {
                        return false;
                    }
                }
            }
            // room for the leaves to swing
            return !Physics.CheckBox(w.transform.position + Vector3.up * 1.6f, new Vector3(1.4f, 1.2f, 1.5f), Quaternion.LookRotation(w.transform.forward), 1 << 8, QueryTriggerInteraction.Ignore);
        }

        // ------------------------------------------------------------------ the wall around it

        private void Wall(Doorway way, Look look, Vector2 size, Vector3 scale, Vector3 at, Quaternion turn)
        {
            float w = FrameW * scale.x - 0.10f, h = FrameH * scale.y - 0.06f;
            float W = Mathf.Max(size.x + 0.6f, w), H = Mathf.Max(size.y + 0.4f, h);
            var boxes = new List<Bounds>();
            // the frame, in place of the game's: posts and lintel round the leaves (3.01 m x 3.13 m before they are stretched)
            float post = 1.505f * scale.x, head = 3.135f * scale.y;
            var frame = new List<Bounds> { new Bounds(new Vector3(0f, head + 0.09f, 0f), new Vector3(post * 2f + 0.40f, 0.18f, 0.40f)) };
            foreach (int s in new[] { -1, 1 })
            {
                frame.Add(new Bounds(new Vector3(s * (post + 0.10f), head / 2f - 0.04f, 0f), new Vector3(0.20f, head + 0.08f, 0.36f)));
            }
            if (size.y > h + 0.04f)
            {
                boxes.Add(new Bounds(new Vector3(0f, (h + H) / 2f, 0f), new Vector3(W, H - h, 0.34f)));
            }
            if (size.x > w + 0.04f)
            {
                foreach (int s in new[] { -1, 1 })
                {
                    boxes.Add(new Bounds(new Vector3(s * (w + W) / 4f, h / 2f - 0.05f, 0f), new Vector3((W - w) / 2f, h + 0.1f, 0.34f)));
                }
            }
            var go = new GameObject("DD_Wall") { layer = 8 };
            go.transform.SetParent(way.Tile.transform, false);
            go.transform.SetPositionAndRotation(at, turn);
            var v = new List<Vector3>();
            var n = new List<Vector3>();
            var uv = new List<Vector2>();
            var sides = new[] { new List<int>(), new List<int>() };
            foreach (var b in boxes)
            {
                var c = go.AddComponent<BoxCollider>();
                c.center = b.center;
                c.size = b.size;
            }
            foreach (var b in boxes.Concat(frame))
            {
                var t = sides[frame.Contains(b) ? 1 : 0];
                foreach (var f in new[] { Vector3.forward, Vector3.back, Vector3.left, Vector3.right, Vector3.up, Vector3.down })
                {
                    var side = Mathf.Abs(f.y) > 0.5f ? Vector3.right : Vector3.Cross(Vector3.up, f);
                    var up = Vector3.Cross(f, side);
                    int q = v.Count;
                    for (int i = 0; i < 4; i++)
                    {
                        var p = b.center + Vector3.Scale(b.extents, f + side * (i % 2 == 0 ? -1 : 1) + up * (i < 2 ? -1 : 1));
                        v.Add(p);
                        n.Add(f);
                        uv.Add(new Vector2(Vector3.Dot(p, side), Vector3.Dot(p, up)) * 0.4f);
                    }
                    bool turnOver = Vector3.Dot(Vector3.Cross(v[q + 2] - v[q], v[q + 1] - v[q]), f) < 0f;
                    t.AddRange(turnOver ? new[] { q, q + 1, q + 2, q + 2, q + 1, q + 3 } : new[] { q, q + 2, q + 1, q + 1, q + 2, q + 3 });
                }
            }
            var m = new Mesh { name = "DD_Wall" };
            m.SetVertices(v);
            m.SetNormals(n);
            m.SetUVs(0, uv);
            m.SetColors(v.Select(_ => Color.black).ToList());
            m.subMeshCount = 2;
            m.SetTriangles(sides[0], 0);
            m.SetTriangles(sides[1], 1);
            m.RecalculateTangents();
            go.AddComponent<MeshFilter>().sharedMesh = m;
            go.AddComponent<MeshRenderer>().sharedMaterials = new[] { Mat(look.wall) ?? mats.Values.First(), Mat(look.frame) ?? mats.Values.First() };
        }

        /// <summary>
        /// How far the hole in the rock really reaches from the middle of the doorway: to the side (the wider one) and up. A cave mouth is rounder and
        /// larger than the measure its doorway is given. Felt on both sides of the plane, for right in it there may be a seam between the two rooms.
        /// </summary>
        private static Vector2 Opening(Vector3 at, Quaternion turn)
        {
            float Feel(Vector3 from, Vector3 dir)
            {
                float near = float.MaxValue;
                foreach (float z in new[] { -0.14f, 0.14f })
                {
                    if (Physics.Raycast(at + turn * (from + Vector3.forward * z), turn * dir, out var hit, 5f, 1 << 8, QueryTriggerInteraction.Ignore))
                    {
                        near = Mathf.Min(near, hit.distance);
                    }
                }
                return near;
            }

            float side = 0f, top = 0f;
            foreach (float y in new[] { 0.5f, 1.1f, 1.7f, 2.3f, 2.9f })
            {
                foreach (int s in new[] { -1, 1 })
                {
                    float d = Feel(new Vector3(0f, y, 0f), new Vector3(s, 0f, 0f));
                    side = Mathf.Max(side, d > 4f ? 0f : d);
                }
            }
            for (int i = -2; i <= 2; i++)
            {
                float d = Feel(new Vector3(i * 0.5f, 1.4f, 0f), Vector3.up);
                top = Mathf.Max(top, d > 4.5f ? 0f : d + 1.4f);
            }
            return new Vector2(side < 1.4f ? 3.4f : side * 2f, top < 2.8f ? 3.9f : top);
        }

        private Material Mat(string name) => name != null && mats.TryGetValue(name, out var m) ? m : null;

        /// <summary>
        /// Host, for creatures that take their own steps: is one of these doors shut right in front? Then it is pushed open, and until the leaves
        /// are out of the way there is no going on.
        /// </summary>
        internal static bool Barred(Vector3 at, Vector3 way, float dt)
        {
            if (Instance == null)
            {
                return false;
            }
            way.y = 0f;
            foreach (var x in Instance.doors)
            {
                if (x.wait > 0f)
                {
                    x.wait -= dt;
                }
                var o = Quaternion.Inverse(x.mark.rotation) * (at - x.at);
                if (x.door == null || Mathf.Abs(o.y) > 1.5f || Mathf.Abs(o.x) > 1.9f || Mathf.Abs(o.z) > 1.5f)
                {
                    continue;
                }
                var trigger = x.door.GetComponent<AnimatedObjectTrigger>();
                if (trigger != null && !trigger.boolValue && !x.door.isLocked && (Quaternion.Inverse(x.mark.rotation) * way).z * o.z < -0.01f)
                {
                    trigger.TriggerAnimationNonPlayer(false, overrideBool: true);
                    x.door.OpenDoorAsEnemyServerRpc();
                    x.wait = 0.45f;
                }
                return x.wait > 0f && (Quaternion.Inverse(x.mark.rotation) * way).z * o.z < 0f;
            }
            return false;
        }

        // ------------------------------------------------------------------ the doors, as soon as the host's game has made them

        private IEnumerator Dress()
        {
            for (float t = 0f; t < 90f && doors.Any(x => !x.done); t += 0.5f)
            {
                yield return new WaitForSeconds(0.5f);
                DoorLock[] there = null;
                foreach (var x in doors.Where(x => !x.done && x.mark != null))
                {
                    there = there ?? Object.FindObjectsOfType<DoorLock>();
                    var found = there.Select(k => k.transform.root == k.transform ? k.transform : k.GetComponentInParent<NetworkObject>()?.transform).FirstOrDefault(k => k != null && (k.position - x.mark.position).sqrMagnitude < 0.09f);
                    if (found != null)
                    {
                        Dress(found, x);
                    }
                }
            }
            Plugin.Log.LogInfo($"Interior doors: {doors.Count(x => x.done)} of {doors.Count} there.");
        }

        private void Dress(Transform door, Door x)
        {
            x.done = true;
            var look = x.look;
            x.door = door.GetComponentInChildren<DoorLock>();
            door.localScale = Vector3.Scale(door.localScale, x.scale);
            foreach (var r in door.GetComponentsInChildren<MeshRenderer>(true).Where(r => r.gameObject.layer == 24))
            {
                var own = r.sharedMaterials;
                bool frame = r.name == "DoorFrame";
                if (frame)
                {
                    r.enabled = false;
                }
                if (look.own)
                {
                    r.enabled = false;
                    if (!frame && r.name.StartsWith("DoorMesh") && x.own != null)
                    {
                        // the hinge of the house nearest to the hinge of this leaf
                        var hinge = new[] { "WD_HingeL", "WD_HingeR" }.Select(n => x.own.Find(n)).OrderBy(h => (h.position - new Vector3(r.transform.position.x, h.position.y, r.transform.position.z)).sqrMagnitude).First();
                        var mine = Instantiate(hinge.GetComponentInChildren<MeshFilter>(true).gameObject, hinge.position, hinge.rotation);
                        mine.name = "DD_Leaf";
                        mine.transform.SetParent(r.transform, true);
                        mine.SetActive(true);
                    }
                    continue;
                }
                if (!frame && look.shape != null && r.name.StartsWith("DoorMesh"))
                {
                    if (!leaves.TryGetValue(look, out var leaf))
                    {
                        var l = new Leaf();
                        look.shape(l);
                        leaves[look] = leaf = l.Make();
                    }
                    r.GetComponent<MeshFilter>().sharedMesh = leaf;
                    var plain = Mat(look.leaf) ?? own[0];
                    r.sharedMaterials = new[] { plain, Mat(look.trim) ?? plain, Mat(look.pane) ?? plain };
                    continue;
                }
                for (int i = 0; i < own.Length; i++)
                {
                    bool glass = own[i] != null && own[i].name.IndexOf("glass", StringComparison.OrdinalIgnoreCase) >= 0;
                    own[i] = Mat(glass ? look.pane : look.leaf) ?? own[i];
                }
                r.sharedMaterials = own;
            }
        }

        private void OnDestroy()
        {
            foreach (var m in leaves.Values)
            {
                Destroy(m);
            }
        }

        /// <summary>Test: do what a key ("unlock") or a hand ("open") does to a door, and say what a person in front of it aims at from both sides.</summary>
        /// <summary>For the quick check: where one of today's doors is and which way it faces.</summary>
        internal static (Vector3 at, Vector3 ahead)? Where(int n)
        {
            var x = Instance?.doors.ElementAtOrDefault(n);
            return x == null ? ((Vector3, Vector3)?)null : (x.at, x.mark.rotation * Vector3.forward);
        }

        internal static string Use(string what, int n, GameNetcodeStuff.PlayerControllerB p)
        {
            var x = Instance?.doors.ElementAtOrDefault(n);
            var k = x == null ? null : Object.FindObjectsOfType<DoorLock>().FirstOrDefault(o => (o.GetComponentInParent<NetworkObject>().transform.position - x.mark.position).sqrMagnitude < 0.09f);
            if (k == null)
            {
                return "no such door";
            }
            var aim = new List<string>();
            foreach (int s in new[] { -1, 1 })
            {
                var from = x.at + x.mark.rotation * new Vector3(0.5f, 1.9f, s * 2.6f);
                aim.Add(Physics.Raycast(from, x.at + x.mark.rotation * new Vector3(0.5f, 1.5f, 0f) - from, out var hit, 5f, 832) ? $"{hit.collider.name} (layer {hit.collider.gameObject.layer}, {hit.collider.tag}, {hit.distance:0.0} m)" : "nothing");
            }
            if (what == "pale" && Vesper.VpPale.Instance != null)
            {
                var ahead = x.mark.rotation * Vector3.forward * 5f;
                Vesper.VpPale.Instance.DebugGo(x.at - ahead, x.at + ahead);
            }
            else if (what == "unlock")
            {
                k.UnlockDoorSyncWithServer();
            }
            else if (what == "open")
            {
                k.gameObject.GetComponent<AnimatedObjectTrigger>().TriggerAnimation(p);
            }
            return $"door {n}: {what}, before: locked {k.isLocked}, open {k.gameObject.GetComponent<AnimatedObjectTrigger>().boolValue}; aimed at {string.Join(" / ", aim)}";
        }

        /// <summary>Test: how much of the plane of a door is still open around it, felt with rays through it. 0 = tight.</summary>
        private static string Hole(Door x)
        {
            int through = 0, all = 0;
            var turn = x.mark.rotation;
            for (float u = -2.6f; u <= 2.6f; u += 0.13f)
            {
                for (float y = 0.1f; y < 5.4f; y += 0.13f)
                {
                    if (Mathf.Abs(u) < FrameW * x.scale.x / 2f - 0.05f && y < FrameH * x.scale.y - 0.05f)
                    {
                        continue;
                    }
                    var p = x.at + turn * new Vector3(u, y, -0.45f);
                    var e = turn * Vector3.forward;
                    all++;
                    // in the open on one side, and nothing in the way to the other
                    if (!Physics.CheckSphere(p, 0.05f, 1 << 8, QueryTriggerInteraction.Ignore) && !Physics.CheckSphere(p + e * 0.9f, 0.05f, 1 << 8, QueryTriggerInteraction.Ignore) && !Physics.Raycast(p, e, 0.9f, 1 << 8, QueryTriggerInteraction.Ignore) && !Physics.Raycast(p + e * 0.9f, -e, 0.9f, 1 << 8, QueryTriggerInteraction.Ignore)
                        && !Physics.Linecast(x.at - turn * new Vector3(0f, -1.6f, 0.6f), p, 1 << 8, QueryTriggerInteraction.Ignore))
                    {
                        through++;
                    }
                }
            }
            return $"{through}/{all}";
        }

        /// <summary>Test: every door, whether it is locked, and what can be reached with all locked ones shut.</summary>
        internal static IEnumerable<string> Check()
        {
            yield return "doors: " + Last;
            if (Instance == null)
            {
                yield break;
            }
            foreach (var x in Instance.doors)
            {
                var k = Object.FindObjectsOfType<DoorLock>().FirstOrDefault(o => (o.GetComponentInParent<NetworkObject>().transform.position - x.mark.position).sqrMagnitude < 0.09f);
                yield return $"door at {x.at} facing {x.mark.eulerAngles.y:0} there {k != null} opening {x.size.x:0.00} x {x.size.y:0.00} hole {Hole(x)} locked {(k != null && k.isLocked)} dressed {x.done} scale {x.scale} looks {(k == null ? "" : string.Join("/", k.GetComponentInParent<NetworkObject>().GetComponentsInChildren<MeshRenderer>().Where(r => r.enabled && r.gameObject.layer == 24).SelectMany(r => r.sharedMaterials).Select(m => m.name).Distinct()))}";
            }
            var from = Object.FindObjectsOfType<EntranceTeleport>().Where(e => !e.isEntranceToBuilding && e.entrancePoint != null).ToList();
            var path = new UnityEngine.AI.NavMeshPath();
            foreach (var e in from)
            {
                foreach (var o in from.Where(o => o.entranceId > e.entranceId))
                {
                    UnityEngine.AI.NavMesh.SamplePosition(e.entrancePoint.position, out var p, 4f, -1);
                    UnityEngine.AI.NavMesh.SamplePosition(o.entrancePoint.position, out var q, 4f, -1);
                    UnityEngine.AI.NavMesh.CalculatePath(p.position, q.position, -1, path);
                    yield return $"way from exit {e.entranceId} to exit {o.entranceId} with the locks shut: {path.status}";
                }
            }
            yield return $"keys: {string.Join(" ", Object.FindObjectsOfType<KeyItem>().Select(k => k.transform.position.ToString()))}";
        }
    }
}

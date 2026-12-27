using System.Collections;
using System.Collections.Generic;
using System.Linq;
using BowserMod.Assets;
using BowserMod.Halcyon;
using BowserMod.World;
using DunGen;
using DunGen.Graph;
using GameNetcodeStuff;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace BowserMod.Vesper
{
    /// <summary>
    /// The hospital's own interior ("Respite General"): reception, wards, down the stairs, plant and sewer. The rooms come
    /// ready in respite.lethalbundle (unity/Assets/Editor/Ward*.cs), the game draws which and in what order from the seed.
    /// Here is what a bundle cannot hold: the game's own objects (exits, vents, scrap groups, breaker box, apparatus), the mains
    /// (lamps go out one after another, slowly), the swing doors and which way out leads where.
    /// </summary>
    [HarmonyPatch]
    internal class VpWard : MonoBehaviour
    {
        public const string FlowName = "WardFlow";

        public static VpWard Instance { get; private set; }

        private class Lamp
        {
            public HDAdditionalLightData[] lights;
            public float[] full;
            public MeshRenderer glass;
            public Color[] glow;
            public Vector3 at;
            public float level = 1f, shown = -1f, phase;
            public bool tired;
        }

        private class Door
        {
            public Transform at, left, right;
            public Collider[] leaves;
            public float angle, speed, to, quiet;
            public bool asleep = true;
        }

        /// <summary>A pane with the sky behind it, or the light that falls in through it.</summary>
        private class Pane
        {
            public MeshRenderer glass;
            public int slot;
            public Color glow;
            public HDAdditionalLightData light;
            public float full;
        }

        private static readonly int Emissive = Shader.PropertyToID("_EmissiveColor");

        private readonly Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>();
        private readonly List<Lamp> lamps = new List<Lamp>();
        private readonly List<Pane> panes = new List<Pane>();
        private readonly List<Door> doors = new List<Door>();
        private readonly List<Vector3> movers = new List<Vector3>();
        private MaterialPropertyBlock block;
        private Dungeon dungeon;
        private Bounds all;
        private Volume look;
        private Renderer dome;
        private readonly Dictionary<string, ReverbPreset> echoes = new Dictionary<string, ReverbPreset>();
        private ReverbPreset echo;
        private float echoCheck;
        private Vector3 source;
        private Vector3 sky = Vector3.one * -1f;
        private float powerAt = -100f, dipAt = -100f, dipFor;
        private bool power = true, viewInside, exitsDone;

        public static bool ViewInside => Instance != null && Instance.viewInside;

        public Dungeon Dungeon => dungeon;

        /// <summary>The mains are on: without them nothing in here that hums works.</summary>
        public bool Power => power;

        /// <summary>Group of the fire doors among the generator's drawn things (the number the game itself uses).</summary>
        private const int FireExits = 1231;

        // ------------------------------------------------------------------ before the game starts: the game's own objects

        /// <summary>Called by VpLevel before LethalLevelLoader builds its lists.</summary>
        public static void Fill()
        {
            var flow = Resources.FindObjectsOfTypeAll<DungeonFlow>().FirstOrDefault(f => f.name == FlowName);
            if (flow == null)
            {
                Plugin.Log.LogInfo("Respite: own interior not found, only the game's own ones will be used.");
                return;
            }
            HcDeep.GameParts(out var spawn, out var groups);
            GameObject Get(string name)
            {
                if (spawn.TryGetValue(name, out var g))
                {
                    return g;
                }
                Plugin.Log.LogWarning($"Respite interior: the game has no {name} (it has {string.Join(", ", spawn.Keys)})");
                return null;
            }
            ItemGroup Group(string part) => groups.Values.FirstOrDefault(g => g.name.Contains(part)) ?? groups.Values.FirstOrDefault(g => g.name.Contains("General")) ?? groups.Values.FirstOrDefault();

            var parts = new Dictionary<string, GameObject>
            {
                ["WD_MainExitSpawn"] = Get("EntranceTeleportA"),
                ["WD_FireExitSpawn"] = Get("EntranceTeleportB"),
                ["WD_Vent"] = Get("VentEntrance"),
                ["WD_ApparatusSpawn"] = Get("LungApparatus"),
                ["WD_BreakerSpawn"] = Get("BreakerBox"),
            };
            int things = 0, scrap = 0;
            foreach (var tile in World.DunRoutes.Rooms(flow))
            {
                foreach (var s in tile.GetComponentsInChildren<SpawnSyncedObject>(true))
                {
                    s.spawnPrefab = parts.TryGetValue(s.name, out var g) ? g : null;
                    things++;
                }
                foreach (var s in tile.GetComponentsInChildren<RandomScrapSpawn>(true))
                {
                    s.spawnableItems = Group(s.name.EndsWith("Tabletop") ? "Tabletop" : s.name.EndsWith("Small") ? "Small" : "General");
                    scrap++;
                }
            }
            SetWeight(ModConfig.RespiteInteriorWeight.Value);
            Plugin.Log.LogInfo($"Respite interior: {World.DunRoutes.Rooms(flow).Count()} rooms, {things} game objects, {scrap} scrap spots.");
        }

        /// <summary>Weight in the draw (the moon's two game interiors add up to 160). The host draws, through LethalLevelLoader.</summary>
        public static void SetWeight(int weight) => HcDeep.SetWeight("WardMatch", weight);

        // ------------------------------------------------------------------ setup, on every client, with the rooms in place

        /// <summary>Before the first room is laid: the plan of the day, from the seed that every client got from the host.</summary>
        [HarmonyPrefix]
        [HarmonyPatch(typeof(DungeonGenerator), nameof(DungeonGenerator.Generate))]
        private static void BeforeDrawing(DungeonGenerator __instance)
        {
            if (__instance.DungeonFlow == null || __instance.DungeonFlow.name != FlowName || __instance.IsGenerating)
            {
                return;
            }
            try
            {
                World.DunRoutes.Hospital(__instance);
                Plugin.Log.LogInfo($"Respite interior: seed {__instance.Seed}, {World.DunRoutes.Last}.");
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogError("Respite interior: no plan for today: " + e);
            }
        }

        /// <summary>
        /// The rooms stand, nothing has been counted yet: lay the staff passages between doors that would stay barred. They follow
        /// from the rooms alone, so every client gets the same ones.
        /// </summary>
        [HarmonyPrefix]
        [HarmonyPatch(typeof(Dungeon), "PostGenerateDungeon")]
        private static void BeforeCounting(Dungeon __instance, DungeonGenerator dungeonGenerator)
        {
            if (dungeonGenerator?.DungeonFlow == null || dungeonGenerator.DungeonFlow.name != FlowName)
            {
                return;
            }
            var watch = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                int n = World.DunLinks.Hospital(__instance);
                VpPatients.KeepDoor(__instance);
                var outs = World.DunRoutes.Exits(__instance, dungeonGenerator.Seed, FireExits, dungeonGenerator.DungeonFlow.GlobalProps.FirstOrDefault(g => g.ID == FireExits)?.Count.Max ?? 2);
                Plugin.Log.LogInfo($"Respite interior: {__instance.AllTiles.Count} rooms and passages, fire doors in {string.Join(" and ", outs.Select(t => t.name.Replace("(Clone)", "")))}.");
                Plugin.Log.LogInfo($"Respite interior: {n} staff passages laid in {watch.ElapsedMilliseconds} ms.");
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogError("Respite interior: passages failed: " + e);
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(RoundManager), "FinishGeneratingLevel")]
        private static void AfterGenerating(RoundManager __instance)
        {
            var gen = __instance.dungeonGenerator != null ? __instance.dungeonGenerator.Generator : null;
            if (gen == null || gen.DungeonFlow == null || gen.DungeonFlow.name != FlowName || gen.CurrentDungeon == null)
            {
                return;
            }
            try
            {
                var go = new GameObject("BowserMod.RespiteInterior");
                go.transform.SetParent(gen.CurrentDungeon.transform, false);
                go.AddComponent<VpWard>().Setup(gen.CurrentDungeon);
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogError("Respite interior: setup failed: " + e);
            }
        }

        public static bool IsOurs(DungeonGenerator gen) => gen?.DungeonFlow != null && gen.DungeonFlow.name == FlowName;

        private void Setup(Dungeon d)
        {
            Instance = this;
            dungeon = d;
            block = new MaterialPropertyBlock();
            all = d.AllTiles[0].Bounds;
            foreach (var t in d.AllTiles)
            {
                all.Encapsulate(t.Bounds);
            }
            source = all.center;
            var found = d.GetComponentsInChildren<Transform>(true);
            foreach (var t in found)
            {
                // the looks the generator did not take for a room are switched off and go away at the end of the frame
                if (Unused(t))
                {
                    continue;
                }
                switch (t.name)
                {
                    case "SolidsNav":
                        // only there for the monsters' paths
                        t.GetComponent<Renderer>().forceRenderingOff = true;
                        break;
                    case "WD_Lamp":
                        AddLamp(t);
                        break;
                    case "WD_Day":
                        foreach (var l in t.GetComponentsInChildren<HDAdditionalLightData>(true))
                        {
                            panes.Add(new Pane { light = l, full = l.lightDimmer, glow = l.color });
                        }
                        break;
                    case "WD_ApparatusSpawn":
                        source = t.position;
                        break;
                    case "WD_Audio":
                        foreach (Transform c in t)
                        {
                            clips[c.name] = c.GetComponent<AudioSource>().clip;
                        }
                        break;
                    case "WD_Look":
                        look = t.GetComponent<Volume>();
                        break;
                }
            }
            foreach (var g in d.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (Unused(g.transform))
                {
                    continue;
                }
                var mats = g.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (mats[i] != null && (mats[i].name == "PaneGlow" || mats[i].name == "PaneDim"))
                    {
                        panes.Add(new Pane { glass = g, slot = i, glow = mats[i].GetColor(Emissive) });
                    }
                }
            }
            foreach (var tile in d.AllTiles)
            {
                foreach (var way in tile.UsedDoorways)
                {
                    // two rooms, two frames, one pair of leaves: the room that was placed first brings it
                    if (d.AllTiles.IndexOf(tile) < d.AllTiles.IndexOf(way.ConnectedDoorway.Tile))
                    {
                        AddDoor(tile, way);
                    }
                }
            }
            foreach (var e in Resources.FindObjectsOfTypeAll<ReverbPreset>())
            {
                echoes[e.name] = e;
            }
            gameObject.AddComponent<VpMachines>().Setup(this, found);
            var shape = found.FirstOrDefault(t => t.name == "WD_Pale");
            if (gameObject.AddComponent<VpPatients>().Setup(this, d) && shape != null && VpPale.Today)
            {
                VpPale.Create(this, VpPatients.Instance, shape.gameObject);
                if (Net.IsHost && VpLevel.Is(RoundManager.Instance.currentLevel))
                {
                    VpLevel.Day(true);
                    RoundManager.Instance.currentMaxOutsidePower = VpLevel.Level.maxOutsideEnemyPowerCount;
                }
            }
            else
            {
                Plugin.Log.LogInfo("Respite: the pale one is not in today, its room is empty.");
            }
            Plugin.Log.LogInfo($"Respite interior: {d.AllTiles.Count} rooms ({string.Join(", ", d.AllTiles.Select(t => t.name.Replace("(Clone)", "")))}), {lamps.Count} lamps ({lamps.Count(l => l.tired)} tired), {doors.Count} doors, {panes.Count} panes, {clips.Count} sounds, look {(look != null ? "ok" : "MISSING")}, echoes {string.Join("/", echoes.Keys)}.");
        }

        /// <summary>Part of a look ("LookA", "LookB"...) that was not drawn for this copy of the room.</summary>
        private static bool Unused(Transform t)
        {
            for (; t != null; t = t.parent)
            {
                if (t.name.Length == 5 && t.name.StartsWith("Look") && !t.gameObject.activeSelf)
                {
                    return true;
                }
            }
            return false;
        }

        private void OnDestroy()
        {
            if (dome != null)
            {
                dome.forceRenderingOff = false;
            }
            if (Instance == this)
            {
                Instance = null;
            }
        }

        public AudioClip Clip(string name) => clips.TryGetValue(name, out var c) ? c : null;

        public void PlayAt(string clip, Vector3 at, float min, float max, float volume, float pitch = 1f)
        {
            var c = Clip(clip);
            if (c == null)
            {
                return;
            }
            var go = new GameObject("Wd." + clip);
            go.transform.SetParent(transform, false);
            go.transform.position = at;
            var s = ModAudio.AddSource(go, min, max);
            s.clip = c;
            s.pitch = pitch;
            s.volume = volume * Mathf.Clamp01(ModConfig.RespiteAmbienceVolume.Value * 1.4f);
            s.Play();
            Destroy(go, c.length / pitch + 0.5f);
        }

        // ------------------------------------------------------------------ every frame

        private void LateUpdate()
        {
            var sor = StartOfRound.Instance;
            var p = HcMoon.Viewed();
            if (sor == null || p == null || dungeon == null)
            {
                return;
            }
            var cam = sor.activeCamera != null ? sor.activeCamera.transform.position : p.gameplayCamera.transform.position;
            var near = all;
            near.Expand(12f);
            viewInside = p.isInsideFactory && near.Contains(cam);
            if (look != null)
            {
                look.weight = viewInside ? 1f : 0f;
            }
            if (dome == null)
            {
                dome = GameObject.Find("VP_SkyDome")?.GetComponent<Renderer>();
            }
            if (dome != null)
            {
                // the sky reaches down here: through a hair between two walls it would shine white
                dome.forceRenderingOff = viewInside;
            }
            var local = PlayerWarp.Local;
            if (local != null && !local.isPlayerDead && viewInside && local == p)
            {
                echoCheck -= Time.deltaTime;
                if (echoCheck <= 0f)
                {
                    echoCheck = 0.4f;
                    var here = dungeon.AllTiles.FirstOrDefault(t => t.Bounds.Contains(cam));
                    if (here != null)
                    {
                        string n = here.name;
                        echoes.TryGetValue(n.StartsWith("Sewer") || n.StartsWith("DarkHall") || n.StartsWith("Underpass") || n.StartsWith("PumpCross") || n.StartsWith("Cistern") || n.StartsWith("PassageLow") ? "ConcreteTunnel" : n.StartsWith("Lobby") || n.StartsWith("Emergency") || n.StartsWith("GrandStair") || n.StartsWith("RampHall") || n.StartsWith("Solarium") || n.StartsWith("Stairwell") || n.StartsWith("WardB") || n.StartsWith("Plant") ? "LargeRoom" : "SmallRoomReverb", out echo);
                    }
                }
                if (echo != null)
                {
                    local.reverbPreset = echo;
                }
            }
            UpdateLamps();
            UpdateSky();
            UpdateDoors(sor);
            if (!exitsDone)
            {
                PairExits();
            }
        }

        // ------------------------------------------------------------------ the mains

        [HarmonyPostfix]
        [HarmonyPatch(typeof(RoundManager), nameof(RoundManager.TurnOnAllLights))]
        private static void AfterPower(bool on) => Instance?.SetPower(on);

        /// <summary>The game wants its lamps to flicker: here they only sink for a moment and come back.</summary>
        [HarmonyPostfix]
        [HarmonyPatch(typeof(RoundManager), nameof(RoundManager.FlickerLights))]
        private static void AfterFlicker() => Instance?.Dip(1.2f);

        public void SetPower(bool on)
        {
            if (power == on)
            {
                return;
            }
            power = on;
            powerAt = Time.time;
            // while the ship is still coming down nobody needs to hear the mains being switched
            if (StartOfRound.Instance != null && StartOfRound.Instance.shipHasLanded)
            {
                PlayAt(on ? "wd_powerup" : "wd_powerdown", source, 25f, 240f, 1f);
            }
        }

        public void Dip(float seconds)
        {
            dipAt = Time.time;
            dipFor = seconds;
        }

        private void AddLamp(Transform t)
        {
            var lights = t.GetComponentsInChildren<HDAdditionalLightData>(true);
            var glass = t.GetComponentInChildren<MeshRenderer>(true);
            int h = Mathf.Abs(Mathf.RoundToInt(t.position.x * 7f) * 31 + Mathf.RoundToInt(t.position.z * 7f) * 17);
            lamps.Add(new Lamp
            {
                lights = lights,
                full = lights.Select(l => l.lightDimmer).ToArray(),
                glass = glass,
                glow = glass != null ? glass.sharedMaterials.Select(m => m != null && m.HasProperty(Emissive) ? m.GetColor(Emissive) : Color.black).ToArray() : new Color[0],
                at = lights.Length > 0 ? lights[0].transform.position : glass != null ? glass.bounds.center : t.position,
                phase = h % 628 * 0.01f,
                tired = lights.Length > 0 && h % 7 == 0,
            });
        }

        /// <summary>Everything moves slowly on purpose: no flicker, ever.</summary>
        private void UpdateLamps()
        {
            float since = Time.time - powerAt, dip = Time.time - dipAt;
            float sink = 1f - 0.65f * Mathf.SmoothStep(0f, 1f, dip / 0.9f) * (1f - Mathf.SmoothStep(0f, 1f, (dip - 0.9f - dipFor) / 1.6f));
            foreach (var l in lamps)
            {
                // a wave that starts at the plant room
                if (since > (l.at - source).magnitude * 0.045f)
                {
                    l.level = Mathf.MoveTowards(l.level, power ? 1f : 0f, Time.deltaTime / (power ? 1.8f : 1.1f));
                }
                float v = l.level * l.level * sink;
                if (l.tired && ModConfig.RespiteDimmingLamps.Value)
                {
                    v *= 0.62f + 0.38f * Mathf.SmoothStep(0f, 1f, 0.5f + 0.9f * Mathf.Sin(Time.time * 0.55f + l.phase) * Mathf.Sin(Time.time * 0.21f + l.phase * 2f));
                }
                if (Mathf.Abs(v - l.shown) < 0.002f)
                {
                    continue;
                }
                l.shown = v;
                for (int i = 0; i < l.lights.Length; i++)
                {
                    l.lights[i].lightDimmer = l.full[i] * v;
                }
                for (int i = 0; i < l.glow.Length; i++)
                {
                    l.glass.GetPropertyBlock(block, i);
                    block.SetColor(Emissive, l.glow[i] * Mathf.Max(v, 0.004f));
                    l.glass.SetPropertyBlock(block, i);
                }
            }
        }

        /// <summary>The windows are the clock of this place: grey by day, red when the sky turns, next to nothing at night.</summary>
        private void UpdateSky()
        {
            if (VpMoon.Instance == null)
            {
                return;
            }
            var phase = VpMoon.Instance.Look.phase;
            var to = (VpWeather.Wet ? 0.72f : 1f) * phase.x * Vector3.one + phase.y * new Vector3(0.52f, 0.13f, 0.075f) + phase.z * new Vector3(0.085f, 0.016f, 0.012f);
            if ((to - sky).magnitude < 0.004f)
            {
                return;
            }
            sky = to;
            float most = Mathf.Max(sky.x, sky.y, sky.z);
            var tint = new Color(sky.x / most, sky.y / most, sky.z / most);
            foreach (var p in panes)
            {
                if (p.light != null)
                {
                    p.light.color = p.glow * tint;
                    p.light.lightDimmer = p.full * most;
                    continue;
                }
                p.glass.GetPropertyBlock(block, p.slot);
                block.SetColor(Emissive, p.glow * tint * most);
                p.glass.SetPropertyBlock(block, p.slot);
            }
        }

        // ------------------------------------------------------------------ swing doors

        private void AddDoor(Tile tile, Doorway way)
        {
            if (World.DunDoors.Has(way) || VpPatients.IsRoom(tile) || VpPatients.IsRoom(way.ConnectedDoorway.Tile))
            {
                // the quiet room has a door of its own
                return;
            }
            var at = tile.GetComponentsInChildren<Transform>(true).Where(t => t.name == "WD_Leaves").OrderBy(t => (t.position - way.transform.position).sqrMagnitude).FirstOrDefault();
            if (at == null || (at.position - way.transform.position).sqrMagnitude > 0.5f)
            {
                return;
            }
            at.gameObject.SetActive(true);
            var d = new Door { at = at, left = at.Find("WD_HingeL"), right = at.Find("WD_HingeR") };
            // they stop looks (monsters' too), but nobody bumps into them
            d.leaves = new[] { d.left, d.right }.Select(h =>
            {
                var f = h.GetComponentInChildren<MeshFilter>(true);
                // a layer of its own: what lies on "Colliders" is not drawn
                var stop = new GameObject("WD_Stop") { layer = 11 };
                stop.transform.SetParent(f.transform, false);
                var box = stop.AddComponent<BoxCollider>();
                box.center = f.sharedMesh.bounds.center;
                box.size = f.sharedMesh.bounds.size;
                return (Collider)box;
            }).ToArray();
            foreach (var p in StartOfRound.Instance.allPlayerScripts)
            {
                foreach (var c in d.leaves)
                {
                    Physics.IgnoreCollision(c, p.thisController, true);
                    if (p.playerCollider != null)
                    {
                        Physics.IgnoreCollision(c, p.playerCollider, true);
                    }
                }
            }
            doors.Add(d);
        }

        private void UpdateDoors(StartOfRound sor)
        {
            movers.Clear();
            foreach (var p in sor.allPlayerScripts)
            {
                if (p != null && p.isPlayerControlled && !p.isPlayerDead && p.isInsideFactory)
                {
                    movers.Add(p.transform.position);
                }
            }
            foreach (var e in RoundManager.Instance.SpawnedEnemies)
            {
                if (e != null && !e.isEnemyDead && !e.isOutside)
                {
                    movers.Add(e.transform.position);
                }
            }
            if (VpPale.Instance != null)
            {
                movers.Add(VpPale.Instance.Ground);
            }
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            foreach (var d in doors)
            {
                float best = 99f, side = 0f;
                foreach (var m in movers)
                {
                    var v = d.at.InverseTransformPoint(m);
                    if (Mathf.Abs(v.y) < 2f && Mathf.Abs(v.x) < 1.7f && Mathf.Abs(v.z) < best)
                    {
                        best = Mathf.Abs(v.z);
                        side = v.z;
                    }
                }
                d.quiet -= dt;
                if (best < 1.35f)
                {
                    if (d.to == 0f)
                    {
                        d.to = side > 0f ? -98f : 98f;
                        d.asleep = false;
                        if (d.quiet <= 0f)
                        {
                            PlayAt("wd_swing", d.at.position + Vector3.up * 1.6f, 2.5f, 26f, 0.6f, Random.Range(0.93f, 1.06f));
                            d.quiet = 1.2f;
                        }
                    }
                }
                else if (best > 1.6f)
                {
                    d.to = 0f;
                }
                if (d.asleep)
                {
                    continue;
                }
                // pushed: follows at once; let go: swings through a few times and rests
                float k = d.to != 0f ? 120f : 26f, c = d.to != 0f ? 20f : 2.7f;
                d.speed += (-k * (d.angle - d.to) - c * d.speed) * dt;
                d.angle = Mathf.Clamp(d.angle + d.speed * dt, -105f, 105f);
                if (d.to == 0f && Mathf.Abs(d.angle) < 0.4f && Mathf.Abs(d.speed) < 2f)
                {
                    d.angle = d.speed = 0f;
                    d.asleep = true;
                }
                d.left.localRotation = Quaternion.Euler(0f, -d.angle, 0f);
                d.right.localRotation = Quaternion.Euler(0f, d.angle, 0f);
            }
        }

        // ------------------------------------------------------------------ which way out leads where

        /// <summary>
        /// The game numbers the ways out by their distance from the front door. Here the numbers have to match the places: the
        /// sewer, and otherwise the lower one of the two fire doors, comes out at the drain in the hill, far from the hospital; the
        /// other one is the service door on the yard. The level loader numbers the outer doors its own way, so they are told
        /// apart by where they stand.
        /// </summary>
        [HarmonyPostfix]
        [HarmonyPatch(typeof(RoundManager), "SetExitIDs")]
        private static void AfterExitIds() => Instance?.PairExits();

        private void PairExits()
        {
            var every = FindObjectsOfType<EntranceTeleport>();
            var ways = every.Where(e => !e.isEntranceToBuilding && e.entranceId != 0).ToList();
            var front = every.FirstOrDefault(e => e.isEntranceToBuilding && e.entranceId == 0);
            var outer = front == null ? new List<EntranceTeleport>() : every.Where(e => e.isEntranceToBuilding && e.entranceId != 0).OrderBy(e => (e.transform.position - front.transform.position).sqrMagnitude).ToList();
            if (ways.Count < 2 || outer.Count < 2)
            {
                return;
            }
            string Room(EntranceTeleport e) => dungeon.AllTiles.OrderBy(t => t.Bounds.SqrDistance(e.transform.position)).First().name.Replace("(Clone)", "");
            // equal heights: the one farther from the front door inside (the same on every client, the rooms are)
            var inside = every.FirstOrDefault(e => !e.isEntranceToBuilding && e.entranceId == 0);
            var order = ways.OrderBy(e => Room(e) == "Sewer" ? 0 : 1).ThenBy(e => Mathf.Round(e.transform.position.y)).ThenByDescending(e => inside != null ? (e.transform.position - inside.transform.position).sqrMagnitude : 0f).ToList();
            for (int i = 0; i < order.Count; i++)
            {
                order[i].entranceId = (i == 0 ? outer[outer.Count - 1] : outer[Mathf.Min(i - 1, outer.Count - 1)]).entranceId;
            }
            exitsDone = true;
            Plugin.Log.LogInfo($"Respite interior: {string.Join(", ", order.Select(e => $"{Room(e)} leads to {every.First(o => o.isEntranceToBuilding && o.entranceId == e.entranceId).transform.position}"))}.");
        }

        public string Debug() => $"ward: power {power} sky {sky} lamps {lamps.Count(l => l.level > 0.5f)}/{lamps.Count} dim {lamps.Where(l => l.shown < 0.99f).Count()} doors moving {doors.Count(d => !d.asleep)}/{doors.Count} look {look?.weight} reverb {PlayerWarp.Local?.reverbPreset?.name}; " + GetComponent<VpMachines>().Debug();
    }
}

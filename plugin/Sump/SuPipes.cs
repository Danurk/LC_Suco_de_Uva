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

namespace BowserMod.Sump
{
    /// <summary>
    /// The pipes ("The Undertow"): an interior without a moon of its own, drawn now and then on the game's moons. A pumping station on top,
    /// giant pipes under it, drowned machine halls at the bottom. The rooms come ready in sump.lethalbundle (unity/Assets/Editor/Sump*.cs),
    /// the game draws which and in what order from the seed. Here is what a bundle cannot hold: the game's own objects, the mains, what is
    /// heard, and (SuMachines, SuDucts) what moves.
    /// </summary>
    [HarmonyPatch]
    internal class SuPipes : MonoBehaviour
    {
        public const string FlowName = "SumpFlow";

        /// <summary>Group of the ways out among the generator's drawn things (the number the game itself uses).</summary>
        private const int FireExits = 1231;

        public static SuPipes Instance { get; private set; }

        private class Lamp
        {
            public HDAdditionalLightData[] lights;
            public float[] full;
            public MeshRenderer glass;
            public Renderer[] halos;
            public Color[] glow;
            public Vector3 at;
            public float level = 1f, shown = -1f;
        }

        private static readonly int Emissive = Shader.PropertyToID("_EmissiveColor");

        private readonly Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>();
        private readonly Dictionary<string, ReverbPreset> echoes = new Dictionary<string, ReverbPreset>();
        private readonly List<Lamp> lamps = new List<Lamp>();
        private readonly List<Transform> pits = new List<Transform>(), water = new List<Transform>();
        private readonly List<Vector3> safeDeep = new List<Vector3>(), safe = new List<Vector3>();
        private MaterialPropertyBlock block;
        private Dungeon dungeon;
        private Tile here;
        private Bounds all;
        private Volume look;
        private AudioSource works, pipes, deep, lap, song;
        private World.MoonMusic music;
        private ReverbPreset echo;
        private Vector3 source, camera, dimAt;
        private float top, powerAt = -100f, dipAt = -100f, dimSince = -100f, dimFor, placeCheck, dripWait = 5f, groanWait = 40f;
        private bool power = true, viewInside, lootDone;
        private HDAdditionalCameraData eye;
        private HDAdditionalCameraData.ClearColorMode eyeMode;
        private Color eyeColor;

        public Dungeon Dungeon => dungeon;

        public Tile Here => here;

        public bool Inside => viewInside;

        public bool CameraNear(Vector3 at, float reach) => viewInside && (at - camera).sqrMagnitude < reach * reach;

        public static float Loudness => Mathf.Clamp01(ModConfig.SumpAmbienceVolume.Value * 1.4f);

        // ------------------------------------------------------------------ before the game starts: the game's own objects

        public static void Register()
        {
            SuMachines.RegisterMessages();
            SuDucts.RegisterMessages();
            SuFall.RegisterMessages();
        }

        /// <summary>Before LethalLevelLoader builds its lists (priority 200).</summary>
        [HarmonyPrefix]
        [HarmonyPriority(Priority.High)]
        [HarmonyPatch(typeof(StartOfRound), "Awake")]
        private static void BeforeAwake()
        {
            try
            {
                Fill();
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogError("Sump: could not prepare the interior: " + e);
            }
        }

        private static void Fill()
        {
            var flow = Resources.FindObjectsOfTypeAll<DungeonFlow>().FirstOrDefault(f => f.name == FlowName);
            if (flow == null)
            {
                Plugin.Log.LogInfo("Sump: interior not found (is LethalLevelLoader installed, with sump.lethalbundle next to the mod?).");
                return;
            }
            HcDeep.GameParts(out var spawn, out var groups);
            GameObject Get(string name)
            {
                if (spawn.TryGetValue(name, out var g))
                {
                    return g;
                }
                Plugin.Log.LogWarning($"Sump: the game has no {name} (it has {string.Join(", ", spawn.Keys)})");
                return null;
            }
            ItemGroup Group(string part) => groups.Values.FirstOrDefault(g => g.name.Contains(part)) ?? groups.Values.FirstOrDefault(g => g.name.Contains("General")) ?? groups.Values.FirstOrDefault();

            var parts = new Dictionary<string, GameObject>
            {
                ["CR_MainExitSpawn"] = Get("EntranceTeleportA"),
                ["CR_FireExitSpawn"] = Get("EntranceTeleportB"),
                ["CR_Vent"] = Get("VentEntrance"),
                ["CR_ApparatusSpawn"] = Get("LungApparatus"),
                ["CR_BreakerSpawn"] = Get("BreakerBox"),
            };
            int things = 0, scrap = 0;
            foreach (var tile in DunRoutes.Rooms(flow))
            {
                foreach (var s in tile.GetComponentsInChildren<SpawnSyncedObject>(true))
                {
                    s.spawnPrefab = parts.TryGetValue(s.name, out var g) ? g : null;
                    things++;
                }
                foreach (var s in tile.GetComponentsInChildren<RandomScrapSpawn>(true))
                {
                    s.spawnableItems = Group(s.name.EndsWith("Tabletop") ? "Tabletop" : "General");
                    scrap++;
                }
            }
            HcDeep.SetWeight("SumpMatch", ModConfig.SumpInteriorWeight.Value);
            HcDeep.SetWeight("SumpMatch", ModConfig.SumpTitanWeight.Value, "Titan");
            Plugin.Log.LogInfo($"Sump: {DunRoutes.Rooms(flow).Count()} rooms, {things} game objects, {scrap} scrap spots.");
        }

        // ------------------------------------------------------------------ setup, on every client, with the rooms in place

        public static bool IsOurs(DungeonGenerator gen) => gen?.DungeonFlow != null && gen.DungeonFlow.name == FlowName;

        /// <summary>Before the first room is laid: the plan of the day, from the seed that every client got from the host.</summary>
        [HarmonyPrefix]
        [HarmonyPatch(typeof(DungeonGenerator), nameof(DungeonGenerator.Generate))]
        private static void BeforeDrawing(DungeonGenerator __instance)
        {
            if (!IsOurs(__instance) || __instance.IsGenerating)
            {
                return;
            }
            try
            {
                DunRoutes.Sump(__instance);
                Plugin.Log.LogInfo($"Sump: seed {__instance.Seed}, {DunRoutes.Last}.");
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogError("Sump: no plan for today: " + e);
            }
        }

        /// <summary>
        /// The rooms stand, nothing has been counted yet: lay the passages between doors that would stay walled up. They follow from the
        /// rooms alone, so every client gets the same ones.
        /// </summary>
        [HarmonyPrefix]
        [HarmonyPatch(typeof(Dungeon), "PostGenerateDungeon")]
        private static void BeforeCounting(Dungeon __instance, DungeonGenerator dungeonGenerator)
        {
            if (!IsOurs(dungeonGenerator))
            {
                return;
            }
            var watch = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                int n = DunLinks.Sump(__instance);
                var outs = DunRoutes.Exits(__instance, dungeonGenerator.Seed, FireExits, dungeonGenerator.DungeonFlow.GlobalProps.FirstOrDefault(g => g.ID == FireExits)?.Count.Max ?? 1);
                Plugin.Log.LogInfo($"Sump: {__instance.AllTiles.Count} rooms and passages, other ways out in {string.Join(" and ", outs.Select(t => t.name.Replace("(Clone)", "")))}; {n} passages laid in {watch.ElapsedMilliseconds} ms.");
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogError("Sump: passages failed: " + e);
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(RoundManager), "FinishGeneratingLevel")]
        private static void AfterGenerating(RoundManager __instance)
        {
            var gen = __instance.dungeonGenerator != null ? __instance.dungeonGenerator.Generator : null;
            if (!IsOurs(gen) || gen.CurrentDungeon == null)
            {
                return;
            }
            try
            {
                var go = new GameObject("BowserMod.SumpInterior");
                go.transform.SetParent(gen.CurrentDungeon.transform, false);
                go.AddComponent<SuPipes>().Setup(gen.CurrentDungeon);
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogError("Sump: setup failed: " + e);
            }
        }

        private void Setup(Dungeon d)
        {
            Instance = this;
            dungeon = d;
            block = new MaterialPropertyBlock();
            top = d.MainPathTiles[0].transform.position.y;
            all = d.AllTiles[0].Bounds;
            foreach (var t in d.AllTiles)
            {
                all.Encapsulate(t.Bounds);
            }
            source = all.center;
            var found = d.GetComponentsInChildren<Transform>(true);
            foreach (var t in found)
            {
                switch (t.name)
                {
                    case "SolidsNav":
                        // only there for the monsters' paths
                        t.GetComponent<Renderer>().forceRenderingOff = true;
                        break;
                    case "CR_Lamp":
                    case "CR_HeartGlow":
                        AddLamp(t);
                        break;
                    case "CR_Water":
                        water.Add(t);
                        break;
                    case "CR_ApparatusSpawn":
                        source = t.position;
                        break;
                    case "CR_LootSafe":
                        (t.GetComponentInParent<Tile>().name.StartsWith("Sunk") ? safeDeep : safe).Add(t.position);
                        break;
                    case "CR_Audio":
                        foreach (Transform c in t)
                        {
                            clips[c.name] = c.GetComponent<AudioSource>().clip;
                        }
                        break;
                    case "CR_Look":
                        look = t.GetComponent<Volume>();
                        break;
                    default:
                        if (t.name.StartsWith("CR_Kill_"))
                        {
                            pits.Add(t);
                        }
                        break;
                }
            }
            foreach (var e in Resources.FindObjectsOfTypeAll<ReverbPreset>())
            {
                echoes[e.name] = e;
            }
            works = Loop("su_amb_works", 0f);
            pipes = Loop("su_amb_pipes", 0f);
            deep = Loop("su_amb_deep", 0f);
            song = Loop("su_music", 0f);
            music = new World.MoonMusic(song);
            lap = Loop("su_lap", 1f);
            lap.minDistance = 3f;
            lap.maxDistance = 22f;
            gameObject.AddComponent<SuMachines>().Setup(this, found);
            gameObject.AddComponent<SuDucts>().Setup(this, found);
            Plugin.Log.LogInfo($"Sump: {d.AllTiles.Count} rooms ({string.Join(", ", d.AllTiles.Select(t => t.name.Replace("(Clone)", "")).Where(n => !n.StartsWith("Tunnel")))}), {lamps.Count} lamps, {water.Count} pools, {pits.Count} pits, {clips.Count} sounds.");
        }

        public AudioSource Loop(string clip, float spatial)
        {
            var go = new GameObject("Su." + clip);
            go.transform.SetParent(transform, false);
            var s = ModAudio.AddSource(go, 2f, 30f);
            s.spatialBlend = spatial;
            s.clip = Clip(clip);
            s.loop = true;
            s.volume = 0f;
            return s;
        }

        public AudioClip Clip(string name) => clips.TryGetValue(name, out var c) ? c : null;

        public AudioSource PlayAt(string clip, Vector3 at, float min, float max, float volume, float pitch = 1f)
        {
            var c = Clip(clip);
            if (c == null)
            {
                return null;
            }
            var go = new GameObject("Su." + clip);
            go.transform.SetParent(transform, false);
            go.transform.position = at;
            var s = ModAudio.AddSource(go, min, max);
            s.clip = c;
            s.pitch = pitch;
            s.volume = volume * Loudness;
            s.Play();
            Destroy(go, c.length / pitch + 0.5f);
            return s;
        }

        /// <summary>What the engine takes for a sky must not be seen through a joint: behind everything it is black.</summary>
        private void DarkBehind(Camera cam)
        {
            if (eye != null && (cam == null || eye.gameObject != cam.gameObject))
            {
                eye.clearColorMode = eyeMode;
                eye.backgroundColorHDR = eyeColor;
                eye = null;
            }
            if (cam != null && eye == null && cam.TryGetComponent(out eye))
            {
                eyeMode = eye.clearColorMode;
                eyeColor = eye.backgroundColorHDR;
                eye.clearColorMode = HDAdditionalCameraData.ClearColorMode.Color;
                eye.backgroundColorHDR = Color.black;
            }
        }

        private void OnDestroy()
        {
            DarkBehind(null);
            if (Instance == this)
            {
                Instance = null;
            }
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
            camera = sor.activeCamera != null ? sor.activeCamera.transform.position : p.gameplayCamera.transform.position;
            var around = all;
            around.Expand(12f);
            viewInside = p.isInsideFactory && around.Contains(camera);
            if (look != null)
            {
                look.weight = viewInside ? 1f : 0f;
            }
            DarkBehind(viewInside ? sor.activeCamera != null ? sor.activeCamera : p.gameplayCamera : null);
            if (viewInside)
            {
                Shader.SetGlobalVector("_DpTime", new Vector4(Time.time, 0f, 0f, 0f));
                Shader.SetGlobalVector("_HcPhase", new Vector4(0f, 0f, 1f, 2.5f));
            }
            if (!lootDone && sor.shipHasLanded && Net.IsHost)
            {
                // what lies at the bottom of the drowned hall is there every day the hall is
                lootDone = true;
                Items.BackroomsScrap.HostSpawnMoonScrap(safeDeep, 3, "Undertow, drowned hall");
                Items.BackroomsScrap.HostSpawnMoonScrap(safe, 1, "Undertow, stores");
            }
            placeCheck -= Time.deltaTime;
            if (placeCheck <= 0f)
            {
                placeCheck = 0.4f;
                here = viewInside ? dungeon.AllTiles.FirstOrDefault(t => t.Bounds.Contains(camera)) ?? here : null;
                if (here != null)
                {
                    float size = Mathf.Max(here.Bounds.size.x, here.Bounds.size.z);
                    bool narrow = here.name.StartsWith("Tunnel") || here.name.StartsWith("BigPipe") || here.name.StartsWith("PipeCross");
                    echoes.TryGetValue(narrow ? "ConcreteTunnel" : size > 19f ? "LargeRoom" : "SmallRoomReverb", out echo);
                }
            }
            var local = PlayerWarp.Local;
            if (local != null && !local.isPlayerDead && local.isPlayerControlled && local.isInsideFactory)
            {
                if (viewInside && local == p && echo != null)
                {
                    local.reverbPreset = echo;
                }
                Fall(local);
            }
            UpdateLamps();
            UpdateSound();
        }

        private void Fall(PlayerControllerB p)
        {
            var at = p.transform.position;
            foreach (var pit in pits)
            {
                var v = pit.InverseTransformPoint(at);
                if (Mathf.Abs(v.x) < 0.5f && Mathf.Abs(v.y) < 0.5f && Mathf.Abs(v.z) < 0.5f)
                {
                    p.KillPlayer(Vector3.zero, true, CauseOfDeath.Gravity);
                    return;
                }
            }
        }

        // ------------------------------------------------------------------ the mains

        [HarmonyPostfix]
        [HarmonyPatch(typeof(RoundManager), nameof(RoundManager.TurnOnAllLights))]
        private static void AfterPower(bool on) => Instance?.SetPower(on);

        /// <summary>The game wants its lamps to flicker: here they only sink for a moment and come back.</summary>
        [HarmonyPostfix]
        [HarmonyPatch(typeof(RoundManager), nameof(RoundManager.FlickerLights))]
        private static void AfterFlicker()
        {
            if (Instance != null)
            {
                Instance.dipAt = Time.time;
            }
        }

        private void SetPower(bool on)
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
                PlayAt(on ? "su_powerup" : "su_powerdown", source, 12f, 130f, 1f);
            }
        }

        /// <summary>The lamps round a spot sink for a while and come back.</summary>
        public void Dim(Vector3 at, float seconds)
        {
            dimAt = at;
            dimSince = Time.time;
            dimFor = seconds;
        }

        private void AddLamp(Transform t)
        {
            var lights = t.GetComponentsInChildren<HDAdditionalLightData>(true);
            var glass = t.Find("Glow")?.GetComponent<MeshRenderer>();
            lamps.Add(new Lamp
            {
                lights = lights,
                full = lights.Select(l => l.lightDimmer).ToArray(),
                glass = glass,
                halos = t.GetComponentsInChildren<MeshRenderer>(true).Where(r => r.name == "Halo").Cast<Renderer>().ToArray(),
                glow = glass != null ? glass.sharedMaterials.Select(m => m != null && m.HasProperty(Emissive) ? m.GetColor(Emissive) : Color.black).ToArray() : new Color[0],
                at = lights.Length > 0 ? lights[0].transform.position : t.position,
            });
        }

        /// <summary>Everything moves slowly on purpose: no flicker, ever.</summary>
        private void UpdateLamps()
        {
            float since = Time.time - powerAt, dip = Time.time - dipAt, dim = Time.time - dimSince;
            float sink = 1f - 0.65f * Mathf.SmoothStep(0f, 1f, dip / 0.9f) * (1f - Mathf.SmoothStep(0f, 1f, (dip - 2.1f) / 1.6f));
            float low = 0.85f * Mathf.SmoothStep(0f, 1f, dim / 1.6f) * (1f - Mathf.SmoothStep(0f, 1f, (dim - dimFor) / 2.2f));
            foreach (var l in lamps)
            {
                // a wave that starts at the main pump
                if (since > (l.at - source).magnitude * 0.03f)
                {
                    l.level = Mathf.MoveTowards(l.level, power ? 1f : 0f, Time.deltaTime / (power ? 1.8f : 1.3f));
                }
                float v = l.level * l.level * sink;
                if (low > 0.001f && (l.at - dimAt).sqrMagnitude < 14f * 14f)
                {
                    v *= 1f - low;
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
                foreach (var h in l.halos)
                {
                    h.forceRenderingOff = v < 0.3f;
                }
                for (int i = 0; i < l.glow.Length; i++)
                {
                    l.glass.GetPropertyBlock(block, i);
                    block.SetColor(Emissive, l.glow[i] * Mathf.Max(v, 0.004f));
                    l.glass.SetPropertyBlock(block, i);
                }
            }
        }

        // ------------------------------------------------------------------ sound

        private Vector3 shore;
        private float soundCheck;
        private bool nearWater;

        private void UpdateSound()
        {
            float amb = ModConfig.SumpAmbienceVolume.Value, on = viewInside ? 1f : 0f, dt = Time.deltaTime, y = camera.y - top;
            float low = Mathf.SmoothStep(0f, 1f, (-3f - y) / 3f), lowest = Mathf.SmoothStep(0f, 1f, (-15f - y) / 3f);
            HcDeep.Fade(works, on * amb * 0.55f * (1f - low) * (power ? 1f : 0.25f), 0.4f);
            HcDeep.Fade(pipes, on * amb * 0.66f * low * (1f - lowest), 0.4f);
            HcDeep.Fade(deep, on * amb * 0.72f * lowest, 0.4f);
            // only early in the day, and not while the black water rises
            music.Tick(power && Vesper.VpMoon.DayTime < ModConfig.SumpMusicUntil.Value ? song : null, ModConfig.SumpMusicVolume.Value * ModAudio.MapMusicVolume * 0.4f, on, 60f, 120f);
            soundCheck -= dt;
            if (soundCheck <= 0f && viewInside)
            {
                soundCheck = 0.4f;
                nearWater = false;
                float best = 20f * 20f;
                foreach (var w in water)
                {
                    var r = w.GetComponent<Renderer>().bounds.ClosestPoint(camera);
                    float d = (r - camera).sqrMagnitude;
                    if (d < best)
                    {
                        best = d;
                        shore = r;
                        nearWater = true;
                    }
                }
            }
            if (nearWater)
            {
                lap.transform.position = Vector3.MoveTowards(lap.transform.position, shore, (lap.volume < 0.02f ? 1000f : 14f) * dt);
            }
            HcDeep.Fade(lap, on * (nearWater ? Loudness * 0.42f : 0f), 0.4f);
            if (!viewInside)
            {
                return;
            }
            dripWait -= dt * (nearWater ? 2f : 1f);
            if (dripWait <= 0f)
            {
                dripWait = Random.Range(4f, 14f);
                PlayAt("su_drip" + Random.Range(1, 4), camera + new Vector3(Random.Range(-11f, 11f), Random.Range(-1f, 3f), Random.Range(-11f, 11f)), 2f, 26f, Random.Range(0.3f, 0.65f), Random.Range(0.85f, 1.15f));
            }
            groanWait -= dt * (0.7f + low * 0.6f + lowest * 0.6f);
            if (groanWait <= 0f)
            {
                groanWait = Random.Range(45f, 110f);
                PlayAt("su_groan" + Random.Range(1, 4), camera + new Vector3(Random.Range(-18f, 18f), Random.Range(-16f, 4f), Random.Range(-18f, 18f)), 12f, 80f, Random.Range(0.5f, 0.85f), Random.Range(0.88f, 1.06f));
            }
        }

        public string Debug() => $"pipes: {music.Debug()} | inside {viewInside} room {(here != null ? here.name : "-")} depth {camera.y - top:0.0} power {power} lamps {lamps.Count(l => l.level > 0.5f)}/{lamps.Count} look {look?.weight} reverb {PlayerWarp.Local?.reverbPreset?.name} | works {works.volume:0.00} pipes {pipes.volume:0.00} deep {deep.volume:0.00} lap {lap.volume:0.00} | {GetComponent<SuMachines>()?.Debug()} | {GetComponent<SuDucts>()?.Debug()}";
    }
}

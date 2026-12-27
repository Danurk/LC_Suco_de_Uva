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

namespace BowserMod.Votive
{
    /// <summary>
    /// The city under the wells: the ruins moon's own interior. The rooms come ready in votive.lethalbundle (unity/Assets/Editor/Crypt*.cs),
    /// the game draws which and in what order from the seed. Here is what a bundle cannot hold: the game's own objects, the Company's lamps
    /// (one generator feeds them), daylight that follows the sun outside, the fires, the sounds and the pits.
    /// </summary>
    [HarmonyPatch]
    internal class VtCrypt : MonoBehaviour
    {
        public const string FlowName = "CryptFlow";

        /// <summary>Group of the ways out among the generator's drawn things (the number the game itself uses).</summary>
        private const int FireExits = 1231;

        public static VtCrypt Instance { get; private set; }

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

        private class Blaze
        {
            public HDAdditionalLightData[] lights;
            public float[] full;
            public Vector3 at;
            public float phase;
            public bool flame;
        }

        private class Sunbeam
        {
            public HDAdditionalLightData light;
            public float full;
            public Color tone;
        }

        private static readonly int Emissive = Shader.PropertyToID("_EmissiveColor"), Tint = Shader.PropertyToID("_Color");

        /// <summary>Colours of the daylight materials as they came out of the bundle; they are shared by all rooms and changed in place.</summary>
        private static readonly Dictionary<Material, Color> dayMats = new Dictionary<Material, Color>();

        private readonly Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>();
        private readonly Dictionary<string, ReverbPreset> echoes = new Dictionary<string, ReverbPreset>();
        private readonly List<Lamp> lamps = new List<Lamp>();
        private readonly List<Blaze> fires = new List<Blaze>();
        private readonly List<Sunbeam> beams = new List<Sunbeam>();
        private readonly List<Transform> pits = new List<Transform>();
        private readonly HashSet<Tile> wet = new HashSet<Tile>();
        private readonly AudioSource[] crackle = new AudioSource[2];
        private readonly Vector3[] crackleAt = new Vector3[2];
        private MaterialPropertyBlock block;
        private Dungeon dungeon;
        private Tile here;
        private Bounds all;
        private Volume look;
        private AudioSource hush, deep, water, hum;
        private ReverbPreset echo;
        private Vector3 source, sky = Vector3.one * -1f;
        private float powerAt = -100f, dipAt = -100f, dipFor, placeCheck, dripWait = 6f, moanWait = 70f, sandWait = 20f;
        private bool power = true, viewInside, taken;
        private AudioSource song;
        private MoonMusic music;
        private HDAdditionalCameraData eye;
        private HDAdditionalCameraData.ClearColorMode eyeMode;
        private Color eyeColor;

        public static bool ViewInside => Instance != null && Instance.viewInside;

        public Dungeon Dungeon => dungeon;

        /// <summary>Rooms with a long way down: there one hears it breathe.</summary>
        private static readonly string[] DeepRooms = { "Causeway", "Chasm", "EyeWell", "Cenote", "FeedFloor", "Idol", "Shaft" };

        // ------------------------------------------------------------------ before the game starts: the game's own objects

        /// <summary>Called by VtLevel before LethalLevelLoader builds its lists.</summary>
        public static void Fill()
        {
            var flow = Resources.FindObjectsOfTypeAll<DungeonFlow>().FirstOrDefault(f => f.name == FlowName);
            if (flow == null)
            {
                Plugin.Log.LogInfo("Votive: own interior not found, only the game's own ones will be used.");
                return;
            }
            HcDeep.GameParts(out var spawn, out var groups);
            GameObject Get(string name)
            {
                if (spawn.TryGetValue(name, out var g))
                {
                    return g;
                }
                Plugin.Log.LogWarning($"Votive interior: the game has no {name} (it has {string.Join(", ", spawn.Keys)})");
                return null;
            }
            ItemGroup Group(string part) => groups.Values.FirstOrDefault(g => g.name.Contains(part)) ?? groups.Values.FirstOrDefault(g => g.name.Contains("General")) ?? groups.Values.FirstOrDefault();

            var parts = new Dictionary<string, GameObject>
            {
                ["CR_MainExitSpawn"] = Get("EntranceTeleportA"),
                ["CR_FireExitSpawn"] = Get("EntranceTeleportB"),
                ["CR_Vent"] = Get("VentEntrance"),
                ["CR_ApparatusSpawn"] = VtFalcon.Prepare(Get("LungApparatus")) ?? Get("LungApparatus"),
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
            HcDeep.SetWeight("CryptMatch", ModConfig.VotiveInteriorWeight.Value);
            Plugin.Log.LogInfo($"Votive interior: {DunRoutes.Rooms(flow).Count()} rooms, {things} game objects, {scrap} scrap spots.");
        }

        // ------------------------------------------------------------------ setup, on every client, with the rooms in place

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
                DunRoutes.Ruins(__instance);
                Plugin.Log.LogInfo($"Votive interior: seed {__instance.Seed}, {DunRoutes.Last}.");
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogError("Votive interior: no plan for today: " + e);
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
                int n = DunLinks.Ruins(__instance);
                var outs = DunRoutes.Exits(__instance, dungeonGenerator.Seed, FireExits, dungeonGenerator.DungeonFlow.GlobalProps.FirstOrDefault(g => g.ID == FireExits)?.Count.Max ?? 1);
                Plugin.Log.LogInfo($"Votive interior: {__instance.AllTiles.Count} rooms and passages, other way out in {string.Join(" and ", outs.Select(t => t.name.Replace("(Clone)", "")))}; {n} passages laid in {watch.ElapsedMilliseconds} ms.");
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogError("Votive interior: passages failed: " + e);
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
                var go = new GameObject("BowserMod.VotiveInterior");
                go.transform.SetParent(gen.CurrentDungeon.transform, false);
                go.AddComponent<VtCrypt>().Setup(gen.CurrentDungeon);
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogError("Votive interior: setup failed: " + e);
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
                switch (t.name)
                {
                    case "SolidsNav":
                        // only there for the monsters' paths
                        t.GetComponent<Renderer>().forceRenderingOff = true;
                        break;
                    case "CR_Lamp":
                        AddLamp(t);
                        break;
                    case "CR_Fire":
                        var lights = t.GetComponentsInChildren<HDAdditionalLightData>(true);
                        fires.Add(new Blaze { lights = lights, full = lights.Select(l => l.lightDimmer).ToArray(), at = lights.Length > 0 ? lights[0].transform.position : t.position, phase = Mathf.Abs(t.position.x * 1.7f + t.position.z * 0.9f), flame = t.Find("Flame") != null });
                        break;
                    case "CR_Day":
                        foreach (var l in t.GetComponentsInChildren<HDAdditionalLightData>(true))
                        {
                            beams.Add(new Sunbeam { light = l, full = l.lightDimmer, tone = l.color });
                        }
                        foreach (var r in t.GetComponentsInChildren<MeshRenderer>(true))
                        {
                            var m = r.sharedMaterial;
                            if (m != null && !dayMats.ContainsKey(m))
                            {
                                dayMats[m] = m.GetColor(r.name == "Sky" ? Emissive : Tint);
                            }
                        }
                        break;
                    case "CR_Water":
                        wet.Add(t.GetComponentInParent<Tile>());
                        break;
                    case "CR_ApparatusSpawn":
                        source = t.position;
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
            hush = Loop("cr_amb", 0f);
            deep = Loop("cr_amb_deep", 0f);
            water = Loop("cr_lap", 0f);
            song = Loop("cr_music", 0f);
            music = new MoonMusic(song);
            hum = Loop("cr_gen", 1f);
            hum.transform.position = source;
            hum.minDistance = 2.5f;
            hum.maxDistance = 26f;
            for (int i = 0; i < crackle.Length; i++)
            {
                crackle[i] = Loop("cr_fire", 1f);
                crackle[i].minDistance = 1.5f;
                crackle[i].maxDistance = 15f;
                crackle[i].time = i * 5f;
            }
            gameObject.AddComponent<VtTraps>().Setup(this, found);
            VtIdol.Setup(this, d, found);
            Plugin.Log.LogInfo($"Votive interior: {d.AllTiles.Count} rooms ({string.Join(", ", d.AllTiles.Select(t => t.name.Replace("(Clone)", "")).Where(n => !n.StartsWith("Tunnel")))}), {lamps.Count} lamps, {fires.Count} fires, {beams.Count} beams of daylight, {pits.Count} pits, {clips.Count} sounds.");
        }

        /// <summary>On every copy: the falcon has been taken off its stone.</summary>
        public void SourceTaken() => taken = true;

        private AudioSource Loop(string clip, float spatial)
        {
            var go = new GameObject("Cr." + clip);
            go.transform.SetParent(transform, false);
            var s = ModAudio.AddSource(go, 2f, 30f);
            s.spatialBlend = spatial;
            s.clip = Clip(clip);
            s.loop = true;
            s.volume = 0f;
            return s;
        }

        /// <summary>
        /// The light that is everywhere down here is a sky as far as the engine is concerned. Nobody should see it: not through a joint between
        /// two stones, nor where a room far away is not drawn. Behind everything it is black.
        /// </summary>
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
            foreach (var m in dayMats)
            {
                if (m.Key != null)
                {
                    m.Key.SetColor(m.Key.HasProperty(Emissive) ? Emissive : Tint, m.Value);
                }
            }
            if (Instance == this)
            {
                Instance = null;
            }
        }

        public AudioClip Clip(string name) => clips.TryGetValue(name, out var c) ? c : null;

        public static float Loudness => Mathf.Clamp01(ModConfig.VotiveAmbienceVolume.Value * 1.4f);

        public AudioSource PlayAt(string clip, Vector3 at, float min, float max, float volume, float pitch = 1f)
        {
            var c = Clip(clip);
            if (c == null)
            {
                return null;
            }
            var go = new GameObject("Cr." + clip);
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
            DarkBehind(viewInside ? sor.activeCamera != null ? sor.activeCamera : p.gameplayCamera : null);
            if (viewInside)
            {
                Shader.SetGlobalVector("_DpTime", new Vector4(Time.time, 0f, 0f, 0f));
                Shader.SetGlobalVector("_HcPhase", new Vector4(0f, 0f, 1f, 2.5f));
            }
            placeCheck -= Time.deltaTime;
            if (placeCheck <= 0f)
            {
                placeCheck = 0.4f;
                here = viewInside ? dungeon.AllTiles.FirstOrDefault(t => t.Bounds.Contains(cam)) ?? here : null;
                if (here != null)
                {
                    string n = here.name;
                    echoes.TryGetValue(n.StartsWith("Tunnel") || n.StartsWith("Cistern") || n.StartsWith("LowCrypt") || n.StartsWith("Canal") ? "ConcreteTunnel" : DeepRooms.Any(n.StartsWith) || n.StartsWith("Marsh") || n.StartsWith("PoolCourt") || n.StartsWith("StepWell") || n.StartsWith("BellRoom") || n.StartsWith("Throat") || n.StartsWith("Rotunda") || n.StartsWith("Colonnade") || n.StartsWith("Terraces") || n.StartsWith("Baths") ? "LargeRoom" : "SmallRoomReverb", out echo);
                }
            }
            var local = PlayerWarp.Local;
            if (local != null && !local.isPlayerDead && local.isPlayerControlled && local.isInsideFactory)
            {
                if (viewInside && local == p && echo != null)
                {
                    local.reverbPreset = echo;
                }
                CheckPits(local);
            }
            UpdateLamps();
            UpdateDaylight();
            UpdateFires(cam);
            UpdateSound(cam);
        }

        /// <summary>Nobody comes back from down there.</summary>
        private void CheckPits(PlayerControllerB p)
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

        // ------------------------------------------------------------------ the generator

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
                Instance.dipFor = 1.2f;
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
                PlayAt(on ? "cr_powerup" : "cr_powerdown", source, 12f, 130f, 1f);
            }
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
            float since = Time.time - powerAt, dip = Time.time - dipAt;
            float sink = 1f - 0.65f * Mathf.SmoothStep(0f, 1f, dip / 0.9f) * (1f - Mathf.SmoothStep(0f, 1f, (dip - 0.9f - dipFor) / 1.6f));
            foreach (var l in lamps)
            {
                // a wave that starts at the generator
                if (since > (l.at - source).magnitude * 0.03f)
                {
                    l.level = Mathf.MoveTowards(l.level, power ? 1f : 0f, Time.deltaTime / (power ? 1.8f : 1.3f));
                }
                float v = l.level * l.level * sink;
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

        // ------------------------------------------------------------------ daylight and fire

        /// <summary>The holes in the roofs are the clock down here: bright, then the black disc, then next to nothing.</summary>
        private void UpdateDaylight()
        {
            if (VtMoon.Instance == null)
            {
                return;
            }
            var phase = VtMoon.Instance.Look.phase;
            var to = phase.x * Vector3.one + phase.y * new Vector3(0.20f, 0.215f, 0.27f) + phase.z * new Vector3(0.050f, 0.064f, 0.095f);
            if ((to - sky).magnitude < 0.003f)
            {
                return;
            }
            sky = to;
            float most = Mathf.Max(sky.x, sky.y, sky.z);
            var tint = new Color(sky.x / most, sky.y / most, sky.z / most);
            foreach (var b in beams)
            {
                b.light.color = b.tone * tint;
                b.light.lightDimmer = b.full * most;
            }
            foreach (var m in dayMats)
            {
                if (m.Key != null)
                {
                    m.Key.SetColor(m.Key.HasProperty(Emissive) ? Emissive : Tint, m.Value * tint * most);
                }
            }
        }

        private void UpdateFires(Vector3 cam)
        {
            float t = Time.time;
            foreach (var f in fires)
            {
                if ((f.at - cam).sqrMagnitude > 55f * 55f)
                {
                    continue;
                }
                // breathes, a few seconds in and out
                float k = 1f + 0.07f * Mathf.Sin(t * 1.3f + f.phase) + 0.05f * Mathf.Sin(t * 2.1f + f.phase * 2.3f);
                for (int i = 0; i < f.lights.Length; i++)
                {
                    f.lights[i].lightDimmer = f.full[i] * k;
                }
            }
        }

        // ------------------------------------------------------------------ sound

        private void UpdateSound(Vector3 cam)
        {
            float amb = ModConfig.VotiveAmbienceVolume.Value, on = viewInside ? 1f : 0f, dt = Time.deltaTime;
            bool drop = here != null && DeepRooms.Any(here.name.StartsWith), wetHere = here != null && wet.Contains(here);
            HcDeep.Fade(hush, on * amb * 0.62f, 0.4f);
            HcDeep.Fade(deep, on * amb * (drop ? 0.72f : 0f), 0.22f);
            HcDeep.Fade(water, on * amb * (wetHere ? 0.30f : 0f), 0.3f);
            HcDeep.Fade(hum, on * Loudness * (power ? 0.42f : 0f), 0.5f);
            // only early in the day, and not after somebody took the sun away
            music.Tick(!taken && VtMoon.DayTime < ModConfig.VotiveInteriorMusicUntil.Value ? song : null, ModConfig.VotiveMusicVolume.Value * ModAudio.MapMusicVolume * 0.50f, on, 60f, 120f);
            // two sources are enough for all the fires: they sit on the nearest ones
            var closest = fires.Where(f => f.flame).OrderBy(f => (f.at - cam).sqrMagnitude).Take(crackle.Length).Select(f => f.at).ToList();
            for (int i = 0; i < crackle.Length; i++)
            {
                bool heard = viewInside && i < closest.Count && (closest[i] - cam).sqrMagnitude < 16f * 16f;
                if (heard && (crackleAt[i] - closest[i]).sqrMagnitude > 0.1f && crackle[i].volume > 0.02f)
                {
                    // goes quiet before it moves over
                    HcDeep.Fade(crackle[i], 0f, 2.5f);
                    continue;
                }
                if (heard)
                {
                    crackleAt[i] = crackle[i].transform.position = closest[i];
                }
                HcDeep.Fade(crackle[i], heard ? Loudness * 0.5f : 0f, 1.4f);
            }
            if (!viewInside)
            {
                return;
            }
            dripWait -= dt * (wetHere ? 2.6f : 1f);
            if (dripWait <= 0f)
            {
                dripWait = Random.Range(6f, 19f);
                PlayAt("cr_drip" + Random.Range(1, 4), cam + new Vector3(Random.Range(-11f, 11f), Random.Range(-1f, 3f), Random.Range(-11f, 11f)), 2f, 26f, wetHere ? 0.75f : 0.4f, Random.Range(0.85f, 1.15f));
            }
            sandWait -= dt;
            if (sandWait <= 0f)
            {
                sandWait = Random.Range(24f, 60f);
                var s = PlayAt("cr_sand", cam + new Vector3(Random.Range(-9f, 9f), Random.Range(2f, 5f), Random.Range(-9f, 9f)), 1.5f, 17f, 0.35f);
                if (s != null)
                {
                    Destroy(s.gameObject, Random.Range(1.6f, 3.4f));
                }
            }
            // it turns over in its sleep: only a sound, more often where there is a way down and after the sun is gone
            var phase = VtMoon.Instance != null ? VtMoon.Instance.Look.phase : Vector4.zero;
            moanWait -= dt * (drop ? 2f : 1f) * (1f + phase.y * 0.4f + phase.z * 0.8f);
            if (moanWait <= 0f)
            {
                moanWait = Random.Range(110f, 210f);
                PlayAt(Random.value < 0.5f ? "cr_moan1" : "cr_moan2", cam + new Vector3(Random.Range(-14f, 14f), -24f, Random.Range(-14f, 14f)), 14f, 95f, drop ? 0.95f : 0.6f, Random.Range(0.9f, 1.05f));
            }
        }

        public string Debug() => $"crypt: inside {viewInside} room {(here != null ? here.name : "-")} power {power} lamps {lamps.Count(l => l.level > 0.5f)}/{lamps.Count} fires {fires.Count} sky {sky} look {look?.weight} reverb {PlayerWarp.Local?.reverbPreset?.name} | hush {hush.volume:0.00} deep {deep.volume:0.00} water {water.volume:0.00} hum {hum.volume:0.00} fire {crackle[0].volume:0.00}/{crackle[1].volume:0.00} | falcon taken {taken} {music.Debug()} | {GetComponent<VtTraps>()?.Debug()}";
    }
}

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

namespace BowserMod.Gallifrey
{
    /// <summary>
    /// The inside of 63 Gallifrey ("The Cloisters"): behind the doors of the TARDIS lie her own rooms, under them the halls of the Capitol,
    /// under those the Cloisters with the Eye of Harmony. The rooms come ready in galli.lethalbundle (unity/Assets/Editor/Ark*.cs), the game
    /// draws which and in what order from the seed. Here is what a bundle cannot hold: the game's own objects, the mains, what is heard, and
    /// (GaArkMachines, GaAngels, GaEye) what moves.
    /// </summary>
    [HarmonyPatch]
    internal class GaArk : MonoBehaviour
    {
        public const string FlowName = "ArkFlow";

        /// <summary>Group of the ways out among the generator's drawn things (the number the game itself uses).</summary>
        private const int FireExits = 1231;

        public static GaArk Instance { get; private set; }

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

        private static readonly int Emissive = Shader.PropertyToID("_EmissiveColor"), ArkOff = Shader.PropertyToID("_ArkOff");

        /// <summary>Sounds, the poses of the statues and the heart of the star, as they lie in the bundle: they are there whatever the day's interior is.</summary>
        private static readonly Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>();
        public static Transform Poses { get; private set; }

        private readonly Dictionary<string, ReverbPreset> echoes = new Dictionary<string, ReverbPreset>();
        private readonly List<Lamp> lamps = new List<Lamp>();
        private readonly List<Transform> pits = new List<Transform>();
        private readonly List<(Material mat, Color full)> panes = new List<(Material, Color)>();
        private readonly List<Vector3> isle = new List<Vector3>(), vault = new List<Vector3>();
        private MaterialPropertyBlock block;
        private Dungeon dungeon;
        private Tile here;
        private Bounds all;
        private Volume look;
        private AudioSource ship, halls, deep, song;
        private World.MoonMusic music;
        private ReverbPreset echo;
        private Vector3 source, camera, dimAt;
        private float top, powerAt = -100f, dipAt = -100f, dimSince = -100f, dimFor, placeCheck, creakWait = 40f, paneLevel = 1f, paneShown = 1f, heartAt = -1f;
        private bool power = true, viewInside, lootDone;
        private HDAdditionalCameraData eye;
        private HDAdditionalCameraData.ClearColorMode eyeMode;
        private Color eyeColor;

        public Dungeon Dungeon => dungeon;

        public Tile Here => here;

        public bool Inside => viewInside;

        /// <summary>0 the star burns .. 1 its heart has been carried away.</summary>
        public float HeartOut => heartAt < 0f ? 0f : Mathf.SmoothStep(0f, 1f, (Time.time - heartAt) / 7f);

        public bool CameraNear(Vector3 at, float reach) => viewInside && (at - camera).sqrMagnitude < reach * reach;

        public static float Loudness => Mathf.Clamp01(ModConfig.GallifreyAmbienceVolume.Value * 1.4f);

        // ------------------------------------------------------------------ before the game starts: the game's own objects

        public static void Register()
        {
            GaEye.Register();
            GaArkMachines.RegisterMessages();
            GaAngels.RegisterMessages();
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
                Plugin.Log.LogError("Gallifrey: could not prepare the interior: " + e);
            }
        }

        private static void Fill()
        {
            var flow = Resources.FindObjectsOfTypeAll<DungeonFlow>().FirstOrDefault(f => f.name == FlowName);
            if (flow == null)
            {
                Plugin.Log.LogInfo("Gallifrey: interior not found (is LethalLevelLoader installed, with galli.lethalbundle next to the mod?).");
                return;
            }
            HcDeep.GameParts(out var spawn, out var groups);
            GameObject Get(string name)
            {
                if (spawn.TryGetValue(name, out var g))
                {
                    return g;
                }
                Plugin.Log.LogWarning($"Gallifrey: the game has no {name} (it has {string.Join(", ", spawn.Keys)})");
                return null;
            }
            ItemGroup Group(string part) => groups.Values.FirstOrDefault(g => g.name.Contains(part)) ?? groups.Values.FirstOrDefault(g => g.name.Contains("General")) ?? groups.Values.FirstOrDefault();

            var rooms = DunRoutes.Rooms(flow).ToList();
            clips.Clear();
            Poses = null;
            foreach (var t in rooms.SelectMany(r => r.GetComponentsInChildren<Transform>(true)))
            {
                if (t.name == "CR_Audio")
                {
                    foreach (Transform c in t)
                    {
                        clips[c.name] = c.GetComponent<AudioSource>().clip;
                    }
                }
                else if (t.name == "CR_Poses")
                {
                    Poses = t;
                }
            }
            var lung = Get("LungApparatus");
            var parts = new Dictionary<string, GameObject>
            {
                ["CR_MainExitSpawn"] = Get("EntranceTeleportA"),
                ["CR_FireExitSpawn"] = Get("EntranceTeleportB"),
                ["CR_Vent"] = Get("VentEntrance"),
                ["CR_ApparatusSpawn"] = GaEye.Prepare(lung) ?? lung,
                ["CR_BreakerSpawn"] = Get("BreakerBox"),
            };
            int things = 0, scrap = 0;
            foreach (var tile in rooms)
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
            HcDeep.SetWeight("ArkMatch", ModConfig.GallifreyInteriorWeight.Value);
            Plugin.Log.LogInfo($"Gallifrey: {rooms.Count} rooms, {things} game objects, {scrap} scrap spots, {clips.Count} sounds, poses {(Poses != null ? Poses.childCount : 0)}.");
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
                DunRoutes.Ark(__instance);
                Plugin.Log.LogInfo($"Gallifrey: seed {__instance.Seed}, {DunRoutes.Last}.");
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogError("Gallifrey: no plan for today: " + e);
            }
        }

        /// <summary>
        /// The rooms stand, nothing has been counted yet: lay the passages between doors that would stay walled up. They follow from the
        /// rooms alone, so every client gets the same ones. The gangways are drawn up here too, before the monsters' paths are made.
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
                int n = DunLinks.Ark(__instance);
                var outs = DunRoutes.Exits(__instance, dungeonGenerator.Seed, FireExits, dungeonGenerator.DungeonFlow.GlobalProps.FirstOrDefault(g => g.ID == FireExits)?.Count.Max ?? 1);
                GaArkMachines.DrawUp(__instance);
                Plugin.Log.LogInfo($"Gallifrey: {__instance.AllTiles.Count} rooms and passages, other ways out in {string.Join(" and ", outs.Select(t => t.name.Replace("(Clone)", "")))}; {n} passages laid in {watch.ElapsedMilliseconds} ms.");
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogError("Gallifrey: passages failed: " + e);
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
                var go = new GameObject("BowserMod.ArkInterior");
                go.transform.SetParent(gen.CurrentDungeon.transform, false);
                go.AddComponent<GaArk>().Setup(gen.CurrentDungeon);
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogError("Gallifrey: interior setup failed: " + e);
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
                        AddLamp(t);
                        break;
                    case "CR_ApparatusSpawn":
                        source = t.position;
                        break;
                    case "CR_LootIsle":
                        (t.GetComponentInParent<Tile>().name.StartsWith("BookVoid") ? isle : vault).Add(t.position);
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
            // what shines without being a lamp: the round panes of the walls, the strips, the clocks
            var glass = new HashSet<Renderer>(lamps.Where(l => l.glass != null).Select(l => (Renderer)l.glass));
            var known = new HashSet<Material>();
            foreach (var r in d.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (glass.Contains(r))
                {
                    continue;
                }
                foreach (var m in r.sharedMaterials)
                {
                    if (m != null && m.name.StartsWith("Ak") && known.Add(m) && m.HasProperty(Emissive) && m.GetColor(Emissive).maxColorComponent > 0.001f)
                    {
                        panes.Add((m, m.GetColor(Emissive)));
                    }
                }
            }
            foreach (var e in Resources.FindObjectsOfTypeAll<ReverbPreset>())
            {
                echoes[e.name] = e;
            }
            Shader.SetGlobalFloat(ArkOff, 0f);
            ship = Loop("ak_amb_ship", 0f);
            halls = Loop("ak_amb_hall", 0f);
            deep = Loop("ak_amb_deep", 0f);
            song = Loop("ak_music", 0f);
            music = new World.MoonMusic(song);
            gameObject.AddComponent<GaArkMachines>().Setup(this, found);
            GaAngels.Begin(this, found);
            GaLevel.CoilHeads(false);
            Plugin.Log.LogInfo($"Gallifrey: {d.AllTiles.Count} rooms ({string.Join(", ", d.AllTiles.Select(t => t.name.Replace("(Clone)", "")).Where(n => !n.StartsWith("Tunnel")))}), {lamps.Count} lamps, {panes.Count} panes, {pits.Count} pits, {clips.Count} sounds.");
        }

        public AudioSource Loop(string clip, float spatial)
        {
            var go = new GameObject("Ga." + clip);
            go.transform.SetParent(transform, false);
            var s = ModAudio.AddSource(go, 2f, 30f);
            s.spatialBlend = spatial;
            s.clip = Clip(clip);
            s.loop = true;
            s.volume = 0f;
            return s;
        }

        public static AudioClip Clip(string name) => clips.TryGetValue(name, out var c) ? c : null;

        /// <summary>One sound at a spot (min 0: in the head of the listener).</summary>
        public static AudioSource PlayAt(string clip, Vector3 at, float min, float max, float volume, float pitch = 1f)
        {
            var c = Clip(clip);
            if (c == null)
            {
                return null;
            }
            var go = new GameObject("Ga." + clip);
            go.transform.position = at;
            var s = ModAudio.AddSource(go, Mathf.Max(min, 0.5f), max);
            if (min <= 0f)
            {
                s.spatialBlend = 0f;
            }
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
            // the materials belong to the bundle: tomorrow they must shine again
            foreach (var (mat, full) in panes)
            {
                mat.SetColor(Emissive, full);
            }
            Shader.SetGlobalFloat(ArkOff, 0f);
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
                Shader.SetGlobalFloat(ArkOff, HeartOut);
            }
            if (!lootDone && sor.shipHasLanded && Net.IsHost)
            {
                // behind what only a lever opens there is always something
                lootDone = true;
                Items.BackroomsScrap.HostSpawnMoonScrap(isle, 2, "Gallifrey, island of books");
                Items.BackroomsScrap.HostSpawnMoonScrap(vault, 2, "Gallifrey, orrery vault");
            }
            placeCheck -= Time.deltaTime;
            if (placeCheck <= 0f)
            {
                placeCheck = 0.4f;
                here = viewInside ? dungeon.AllTiles.FirstOrDefault(t => t.Bounds.Contains(camera)) ?? here : null;
                if (here != null)
                {
                    float size = Mathf.Max(here.Bounds.size.x, here.Bounds.size.z);
                    bool narrow = here.name.StartsWith("Tunnel") || here.name.StartsWith("R") && here.name.Contains("Tunnel") || here.name.StartsWith("StoneWalk");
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
                if (Within(pit, at))
                {
                    p.KillPlayer(Vector3.zero, true, pit.name.EndsWith("Burn") ? CauseOfDeath.Burning : CauseOfDeath.Gravity);
                    return;
                }
            }
        }

        /// <summary>Is this point inside the box that the marker spans?</summary>
        public static bool Within(Transform box, Vector3 at)
        {
            var v = box.InverseTransformPoint(at);
            return Mathf.Abs(v.x) < 0.5f && Mathf.Abs(v.y) < 0.5f && Mathf.Abs(v.z) < 0.5f;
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

        /// <summary>The heart has been pulled out of the star (told by the item itself, on every client).</summary>
        public static void HeartTaken()
        {
            if (Instance == null || Instance.heartAt >= 0f)
            {
                return;
            }
            Instance.heartAt = Time.time;
            GaAngels.HostStir(1);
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
                PlayAt(on ? "ak_powerup" : "ak_powerdown", source, 12f, 130f, 1f);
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
            float low = 0.8f * Mathf.SmoothStep(0f, 1f, dim / 1.6f) * (1f - Mathf.SmoothStep(0f, 1f, (dim - dimFor) / 2.2f));
            foreach (var l in lamps)
            {
                // a wave that starts at the star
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
            paneLevel = Mathf.MoveTowards(paneLevel, power ? 1f : 0.035f, Time.deltaTime / 3.2f);
            float shine = paneLevel * sink;
            if (Mathf.Abs(shine - paneShown) > 0.003f)
            {
                paneShown = shine;
                foreach (var (mat, full) in panes)
                {
                    mat.SetColor(Emissive, full * shine);
                }
            }
        }

        // ------------------------------------------------------------------ sound

        private void UpdateSound()
        {
            float amb = ModConfig.GallifreyAmbienceVolume.Value, on = viewInside ? 1f : 0f, y = camera.y - top;
            float low = Mathf.SmoothStep(0f, 1f, (-4f - y) / 4f), lowest = Mathf.SmoothStep(0f, 1f, (-16f - y) / 4f);
            HcDeep.Fade(ship, on * amb * 0.50f * (1f - low) * (power ? 1f : 0.2f), 0.4f);
            HcDeep.Fade(halls, on * amb * 0.62f * low * (1f - lowest), 0.4f);
            HcDeep.Fade(deep, on * amb * 0.72f * lowest, 0.4f);
            // only early in the day, and not in a dead ship
            music.Tick(power && GaMoon.DayTime < ModConfig.GallifreyInteriorMusicUntil.Value ? song : null, ModConfig.GallifreyMusicVolume.Value * ModAudio.MapMusicVolume * 0.61f, on, 60f, 120f);
            if (!viewInside)
            {
                return;
            }
            creakWait -= Time.deltaTime * (0.6f + low * 0.4f + lowest * 0.5f);
            if (creakWait <= 0f)
            {
                creakWait = Random.Range(50f, 120f);
                PlayAt("ak_creak" + Random.Range(1, 4), camera + new Vector3(Random.Range(-18f, 18f), Random.Range(-6f, 6f), Random.Range(-18f, 18f)), 9f, 70f, Random.Range(0.4f, 0.75f), Random.Range(0.88f, 1.08f));
            }
        }

        public string Debug() => $"ark: {music.Debug()} | inside {viewInside} room {(here != null ? here.name : "-")} depth {camera.y - top:0.0} power {power} heart {HeartOut:0.00} lamps {lamps.Count(l => l.level > 0.5f)}/{lamps.Count} panes {paneShown:0.00} look {look?.weight} reverb {PlayerWarp.Local?.reverbPreset?.name} | ship {ship.volume:0.00} halls {halls.volume:0.00} deep {deep.volume:0.00} | {GetComponent<GaArkMachines>()?.Debug()} | {GaAngels.Debug()}";
    }
}

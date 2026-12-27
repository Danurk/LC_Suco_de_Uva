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

namespace BowserMod.Pyre
{
    /// <summary>
    /// The pit under the lava moon: its own interior. A keep on top, caves full of fire below it, and at the bottom something that lives. The
    /// rooms come ready in pyre.lethalbundle (unity/Assets/Editor/Hell*.cs), the game draws which and in what order from the seed. Here is
    /// what a bundle cannot hold: the game's own objects, lava that burns, the heart that beats, the eye that looks, and the sounds.
    /// </summary>
    [HarmonyPatch]
    internal class PyHell : MonoBehaviour
    {
        public const string FlowName = "HellFlow";

        /// <summary>Group of the ways out among the generator's drawn things (the number the game itself uses).</summary>
        private const int FireExits = 1231;

        private const float EyeSpeed = 13f, EyeFar = 40f;

        public static PyHell Instance { get; private set; }

        /// <summary>A light that breathes: candles, bowls of fire, the glow over the lava.</summary>
        private class Glow
        {
            public HDAdditionalLightData[] lights;
            public float[] full;
            public Vector3 at;
            public float phase;
            public bool flame;
        }

        private static readonly int Beat = Shader.PropertyToID("_HlBeat");

        private readonly Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>();
        private readonly Dictionary<string, ReverbPreset> echoes = new Dictionary<string, ReverbPreset>();
        private readonly List<Glow> glows = new List<Glow>();
        private readonly List<Transform> lava = new List<Transform>(), falls = new List<Transform>(), eyes = new List<Transform>();
        private readonly List<Quaternion> eyeRest = new List<Quaternion>();
        private readonly List<Vector3> safeVault = new List<Vector3>(), safeBasin = new List<Vector3>();
        private readonly Near[] near = new Near[3];
        private Dungeon dungeon;
        private Tile here;
        private Bounds all;
        private Volume look;
        private Transform heart, red, mass;
        private AudioSource keep, fire, life, heartSound, song;
        private World.MoonMusic music;
        private ReverbPreset echo;
        private float top, burnWait, placeCheck, popWait = 3f, wailWait = 40f, chainWait = 30f, wetWait = 8f, beatPhase, pulse;
        private bool viewInside, calm = true, lootDone, beaten;
        private LungProp lung;
        private HDAdditionalCameraData eye;
        private HDAdditionalCameraData.ClearColorMode eyeMode;
        private Color eyeColor;
        private Vector3 camera;

        /// <summary>Two sources are enough for everything of a kind: they sit on the nearest ones.</summary>
        private class Near
        {
            public AudioSource[] sources;
            public Vector3[] at;
            public float reach, volume;
        }

        public static bool ViewInside => Instance != null && Instance.viewInside;

        public static float Loudness => Mathf.Clamp01(ModConfig.PyreAmbienceVolume.Value * 1.4f);

        public bool CameraNear(Vector3 at, float reach) => viewInside && (at - camera).sqrMagnitude < reach * reach;

        // ------------------------------------------------------------------ before the game starts: the game's own objects

        /// <summary>Called by PyLevel before LethalLevelLoader builds its lists.</summary>
        /// <summary>The figures of the Multitude and the Cinder Heart, as they lie in the bundle.</summary>
        public static Transform MassKit { get; private set; }

        private static readonly Dictionary<string, AudioClip> KitClips = new Dictionary<string, AudioClip>();

        public static AudioClip KitClip(string name) => KitClips.TryGetValue(name, out var c) ? c : null;

        public static void Fill()
        {
            var flow = Resources.FindObjectsOfTypeAll<DungeonFlow>().FirstOrDefault(f => f.name == FlowName);
            if (flow == null)
            {
                Plugin.Log.LogInfo("Pyre: own interior not found, only the game's own ones will be used.");
                return;
            }
            HcDeep.GameParts(out var spawn, out var groups);
            GameObject Get(string name)
            {
                if (spawn.TryGetValue(name, out var g))
                {
                    return g;
                }
                Plugin.Log.LogWarning($"Pyre interior: the game has no {name} (it has {string.Join(", ", spawn.Keys)})");
                return null;
            }
            ItemGroup Group(string part) => groups.Values.FirstOrDefault(g => g.name.Contains(part)) ?? groups.Values.FirstOrDefault(g => g.name.Contains("General")) ?? groups.Values.FirstOrDefault();

            // (both entrance halls carry the same box of parts)
            KitClips.Clear();
            MassKit = null;
            foreach (var t in DunRoutes.Rooms(flow).SelectMany(r => r.GetComponentsInChildren<Transform>(true)))
            {
                if (t.name == "CR_Mass")
                {
                    MassKit = t;
                }
                else if (t.name == "CR_Audio")
                {
                    foreach (Transform c in t)
                    {
                        KitClips[c.name] = c.GetComponent<AudioSource>().clip;
                    }
                }
            }
            var parts = new Dictionary<string, GameObject>
            {
                ["CR_MainExitSpawn"] = Get("EntranceTeleportA"),
                ["CR_FireExitSpawn"] = Get("EntranceTeleportB"),
                ["CR_Vent"] = Get("VentEntrance"),
                ["CR_ApparatusSpawn"] = PyCinder.Prepare(Get("LungApparatus")) ?? Get("LungApparatus"),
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
            HcDeep.SetWeight("HellMatch", ModConfig.PyreInteriorWeight.Value);
            Plugin.Log.LogInfo($"Pyre interior: {DunRoutes.Rooms(flow).Count()} rooms, {things} game objects, {scrap} scrap spots.");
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
                DunRoutes.Pit(__instance);
                Plugin.Log.LogInfo($"Pyre interior: seed {__instance.Seed}, {DunRoutes.Last}.");
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogError("Pyre interior: no plan for today: " + e);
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
                int n = DunLinks.Pit(__instance);
                var outs = DunRoutes.Exits(__instance, dungeonGenerator.Seed, FireExits, dungeonGenerator.DungeonFlow.GlobalProps.FirstOrDefault(g => g.ID == FireExits)?.Count.Max ?? 1, null, __instance.MainPathTiles.Last());
                Plugin.Log.LogInfo($"Pyre interior: {__instance.AllTiles.Count} rooms and passages, other way out in {string.Join(" and ", outs.Select(t => t.name.Replace("(Clone)", "")))}; {DunRoutes.Far} the heart; {n} passages laid in {watch.ElapsedMilliseconds} ms.");
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogError("Pyre interior: passages failed: " + e);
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
                var go = new GameObject("BowserMod.PyreInterior");
                go.transform.SetParent(gen.CurrentDungeon.transform, false);
                go.AddComponent<PyHell>().Setup(gen.CurrentDungeon);
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogError("Pyre interior: setup failed: " + e);
            }
        }

        public static bool IsOurs(DungeonGenerator gen) => gen?.DungeonFlow != null && gen.DungeonFlow.name == FlowName;

        private void Setup(Dungeon d)
        {
            Instance = this;
            dungeon = d;
            top = d.MainPathTiles[0].transform.position.y;
            all = d.AllTiles[0].Bounds;
            foreach (var t in d.AllTiles)
            {
                all.Encapsulate(t.Bounds);
            }
            var found = d.GetComponentsInChildren<Transform>(true);
            foreach (var t in found)
            {
                switch (t.name)
                {
                    case "SolidsNav":
                        // only there for the monsters' paths
                        t.GetComponent<Renderer>().forceRenderingOff = true;
                        break;
                    case "CR_Fire":
                    case "CR_Glare":
                        var lights = t.GetComponentsInChildren<HDAdditionalLightData>(true);
                        if (lights.Length > 0)
                        {
                            var at = lights[0].transform.position;
                            glows.Add(new Glow { lights = lights, full = lights.Select(l => l.lightDimmer).ToArray(), at = at, phase = Mathf.Abs(at.x * 1.7f + at.z * 0.9f), flame = t.name == "CR_Fire" });
                        }
                        break;
                    case "CR_Lava":
                        lava.Add(t);
                        break;
                    case "CR_FallFoot":
                        falls.Add(t);
                        break;
                    case "CR_Heart":
                        heart = t;
                        break;
                    case "CR_Eye":
                        eyes.Add(t);
                        eyeRest.Add(t.rotation);
                        break;
                    case "CR_LootSafe":
                        (t.GetComponentInParent<Tile>().name.StartsWith("Sluice") ? safeBasin : safeVault).Add(t.position);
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
                    case "CR_Sol":
                        red = t;
                        break;
                    case "CR_Mass":
                        mass = t;
                        break;
                }
            }
            foreach (var e in Resources.FindObjectsOfTypeAll<ReverbPreset>())
            {
                echoes[e.name] = e;
            }
            keep = Loop("hl_amb_keep", 0f);
            fire = Loop("hl_amb_fire", 0f);
            life = Loop("hl_amb_life", 0f);
            song = Loop("hl_music", 0f);
            music = new World.MoonMusic(song);
            near[0] = Sources("hl_fire", 1.5f, 15f, 0.5f);
            near[1] = Sources("hl_lava", 4f, 27f, 0.75f);
            near[2] = Sources("hl_fall", 4f, 30f, 0.7f);
            if (heart != null)
            {
                heartSound = Loop("hl_beat", 1f);
                heartSound.loop = false;
                heartSound.volume = 1f;
                heartSound.minDistance = 9f;
                heartSound.maxDistance = 75f;
                heartSound.transform.position = heart.position;
            }
            gameObject.AddComponent<PyMachines>().Setup(this, found);
            PySol.Create(this, red);
            PyMass.Create(this, mass, d);
            Plugin.Log.LogInfo($"Pyre interior: {d.AllTiles.Count} rooms ({string.Join(", ", d.AllTiles.Select(t => t.name.Replace("(Clone)", "")).Where(n => !n.StartsWith("Tunnel")))}), {glows.Count} lights, {lava.Count} pools of lava, {falls.Count} falls, {eyes.Count} eyes, {clips.Count} sounds.");
        }

        private AudioSource Loop(string clip, float spatial)
        {
            var go = new GameObject("Hl." + clip);
            go.transform.SetParent(transform, false);
            var s = ModAudio.AddSource(go, 2f, 30f);
            s.spatialBlend = spatial;
            s.clip = Clip(clip);
            s.loop = true;
            s.volume = 0f;
            return s;
        }

        private Near Sources(string clip, float min, float max, float volume)
        {
            var n = new Near { sources = new AudioSource[2], at = new Vector3[2], reach = max + 1f, volume = volume };
            for (int i = 0; i < 2; i++)
            {
                n.sources[i] = Loop(clip, 1f);
                n.sources[i].minDistance = min;
                n.sources[i].maxDistance = max;
                n.sources[i].time = n.sources[i].clip != null ? n.sources[i].clip.length * 0.45f * i : 0f;
            }
            return n;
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
            if (Instance == this)
            {
                Instance = null;
            }
        }

        /// <summary>The great heart that hangs in the last room.</summary>
        public Vector3 HeartAt => heart != null ? heart.position : all.center;

        public bool Inside(Vector3 at) => all.Contains(at) || all.SqrDistance(at) < 36f;

        /// <summary>On every copy: the Cinder Heart has left its stone.</summary>
        public void HeartTaken(LungProp what)
        {
            if (Inside(what.transform.position) || what.playerHeldBy != null && what.playerHeldBy.isInsideFactory)
            {
                PyMass.Instance?.HostWake(what, PyMass.Force);
            }
        }

        public AudioClip Clip(string name) => clips.TryGetValue(name, out var c) ? c : null;

        public AudioSource PlayAt(string clip, Vector3 at, float min, float max, float volume, float pitch = 1f)
        {
            var c = Clip(clip);
            if (c == null)
            {
                return null;
            }
            var go = new GameObject("Hl." + clip);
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
                // what the machines guard is there every day they are
                lootDone = true;
                Items.BackroomsScrap.HostSpawnMoonScrap(safeVault, 2, "Pyre vault");
                Items.BackroomsScrap.HostSpawnMoonScrap(safeBasin, 2, "Pyre basin");
            }
            placeCheck -= Time.deltaTime;
            if (placeCheck <= 0f)
            {
                placeCheck = 0.4f;
                Listen();
                here = viewInside ? dungeon.AllTiles.FirstOrDefault(t => t.Bounds.Contains(camera)) ?? here : null;
                if (here != null)
                {
                    float size = Mathf.Max(here.Bounds.size.x, here.Bounds.size.z);
                    echoes.TryGetValue(here.name.StartsWith("Tunnel") || here.name.StartsWith("Gallery") || here.name.StartsWith("Bellows") || here.name.StartsWith("VeinTunnel") ? "ConcreteTunnel" : size > 19f ? "LargeRoom" : "SmallRoomReverb", out echo);
                }
            }
            var local = PlayerWarp.Local;
            if (local != null && !local.isPlayerDead && local.isPlayerControlled && local.isInsideFactory)
            {
                if (viewInside && local == p && echo != null)
                {
                    local.reverbPreset = echo;
                }
                Burn(local);
            }
            UpdateHeart();
            UpdateEyes();
            UpdateGlows();
            UpdateSound();
        }

        /// <summary>Like the lava outside: its edge hurts, the middle takes you.</summary>
        private void Burn(PlayerControllerB p)
        {
            burnWait -= Time.deltaTime;
            if (burnWait > 0f)
            {
                return;
            }
            var at = p.transform.position;
            foreach (var l in lava)
            {
                var v = at - l.position;
                if (v.y > 0.06f || v.y < -7f)
                {
                    continue;
                }
                // rooms are turned in quarter turns: ask the room, not the world
                var q = l.InverseTransformPoint(at);
                if (Mathf.Abs(q.x) > 0.5f || Mathf.Abs(q.z) > 0.5f)
                {
                    continue;
                }
                burnWait = 0.5f;
                PlayAt("hl_burn", at, 4f, 30f, v.y < -0.15f ? 1f : 0.7f);
                if (v.y < -0.15f)
                {
                    Plugin.Log.LogInfo($"Pyre interior: the lava took the player at {at}.");
                    p.KillPlayer(Vector3.zero, false, CauseOfDeath.Burning);
                }
                else
                {
                    p.DamagePlayer(Mathf.Clamp(ModConfig.PyreBurnDamage.Value, 0, 100), true, true, CauseOfDeath.Burning);
                }
                return;
            }
        }

        // ------------------------------------------------------------------ the heart

        /// <summary>There is nothing electric down here. But whoever pulls out what the Company put there will notice that it was keeping something calm.</summary>
        private void Listen()
        {
            if (lung == null && calm && StartOfRound.Instance.shipHasLanded)
            {
                lung = FindObjectsOfType<LungProp>().FirstOrDefault(l => l.isLungDocked && all.Contains(l.transform.position));
            }
            if (!calm || lung == null || lung.isLungDocked)
            {
                return;
            }
            calm = false;
            Plugin.Log.LogInfo("Pyre interior: the apparatus was pulled out, the heart is awake.");
            PlayAt("hl_wake", heart != null ? heart.position : all.center, 20f, 160f, 1f);
            if (viewInside && PlayerWarp.Local != null && !PlayerWarp.Local.isPlayerDead)
            {
                HUDManager.Instance.ShakeCamera(ScreenShakeType.Long);
            }
        }

        private void UpdateHeart()
        {
            // two soft blows, then a long rest. Quicker once it is awake, but always a slow swell and never a flash
            float every = calm ? 3.0f : 1.7f;
            beatPhase += Time.deltaTime / every;
            if (beatPhase >= 1f)
            {
                beatPhase -= 1f;
                beaten = false;
            }
            float t = beatPhase * every;
            float Blow(float x) => x < 0f ? 0f : Mathf.SmoothStep(0f, 1f, x / 0.16f) * Mathf.Exp(-Mathf.Max(0f, x - 0.16f) * 3.2f);
            pulse = Mathf.Clamp01(Mathf.Max(Blow(t), 0.62f * Blow(t - 0.42f)));
            if (!beaten && t < 0.5f)
            {
                beaten = true;
                if (heartSound != null && heartSound.clip != null && CameraNear(heart.position, 80f))
                {
                    heartSound.pitch = calm ? 1f : 1.12f;
                    heartSound.PlayOneShot(heartSound.clip, Loudness * 0.95f);
                }
            }
            if (viewInside)
            {
                Shader.SetGlobalVector(Beat, new Vector4(pulse * 0.7f, 0f, 0f, 0f));
            }
            if (heart != null)
            {
                heart.localScale = new Vector3(1f + 0.045f * pulse, 1f - 0.018f * pulse, 1f + 0.045f * pulse);
            }
        }

        // ------------------------------------------------------------------ the eye

        /// <summary>It looks at whoever is nearest. It does nothing else.</summary>
        private void UpdateEyes()
        {
            for (int i = 0; i < eyes.Count; i++)
            {
                var e = eyes[i];
                if ((e.position - camera).sqrMagnitude > 60f * 60f)
                {
                    continue;
                }
                PlayerControllerB who = null;
                float best = EyeFar * EyeFar;
                foreach (var p in StartOfRound.Instance.allPlayerScripts)
                {
                    float d = (p.transform.position - e.position).sqrMagnitude;
                    if (p.isPlayerControlled && !p.isPlayerDead && p.isInsideFactory && d < best)
                    {
                        best = d;
                        who = p;
                    }
                }
                var to = eyeRest[i];
                if (who != null)
                {
                    to = Quaternion.LookRotation(who.gameplayCamera.transform.position - e.position);
                    float off = Quaternion.Angle(eyeRest[i], to);
                    if (off > 34f)
                    {
                        to = Quaternion.Slerp(eyeRest[i], to, 34f / off);
                    }
                }
                e.rotation = Quaternion.RotateTowards(e.rotation, to, EyeSpeed * Time.deltaTime);
            }
        }

        // ------------------------------------------------------------------ light and sound

        private void UpdateGlows()
        {
            float t = Time.time;
            foreach (var g in glows)
            {
                if ((g.at - camera).sqrMagnitude > 55f * 55f)
                {
                    continue;
                }
                // breathes, a few seconds in and out; what lies at the bottom breathes with the heart
                float k = g.flame ? 1f + 0.07f * Mathf.Sin(t * 1.3f + g.phase) + 0.05f * Mathf.Sin(t * 2.1f + g.phase * 2.3f) : 1f + 0.09f * Mathf.Sin(t * 0.55f + g.phase) + (g.at.y < top - 9f ? 0.14f * pulse : 0f);
                for (int i = 0; i < g.lights.Length; i++)
                {
                    g.lights[i].lightDimmer = g.full[i] * k;
                }
            }
        }

        private void Settle(Near n, List<Vector3> closest)
        {
            for (int i = 0; i < n.sources.Length; i++)
            {
                var s = n.sources[i];
                bool heard = viewInside && i < closest.Count && (closest[i] - camera).sqrMagnitude < n.reach * n.reach;
                if (heard && (n.at[i] - closest[i]).sqrMagnitude > 4f && s.volume > 0.02f)
                {
                    // goes quiet before it moves over
                    HcDeep.Fade(s, 0f, 2.5f);
                    continue;
                }
                if (heard && s.volume <= 0.02f)
                {
                    n.at[i] = s.transform.position = closest[i];
                }
                HcDeep.Fade(s, heard ? Loudness * n.volume : 0f, 1.4f);
            }
        }

        private Vector3 OnLava(Transform l)
        {
            var q = l.InverseTransformPoint(camera);
            return l.TransformPoint(new Vector3(Mathf.Clamp(q.x, -0.42f, 0.42f), 0f, Mathf.Clamp(q.z, -0.42f, 0.42f)));
        }

        private float soundCheck;

        private void UpdateSound()
        {
            // (for whoever Solitude has chosen, the place falls silent)
            float amb = ModConfig.PyreAmbienceVolume.Value * (1f - 0.88f * PySol.Hush), on = viewInside ? 1f : 0f, dt = Time.deltaTime, y = camera.y - top;
            float deep = Mathf.SmoothStep(0f, 1f, (-2f - y) / 3f), deeper = Mathf.SmoothStep(0f, 1f, (-7.5f - y) / 3f);
            HcDeep.Fade(keep, on * amb * 0.60f * (1f - deep), 0.4f);
            HcDeep.Fade(fire, on * amb * 0.62f * deep * (1f - deeper), 0.4f);
            HcDeep.Fade(life, on * amb * 0.66f * deeper, 0.4f);
            // only early in the day: afterwards one has to listen
            music.Tick(PyMoon.DayTime < ModConfig.PyreInteriorMusicUntil.Value && !PyMass.Loud ? song : null, ModConfig.PyreMusicVolume.Value * ModAudio.MapMusicVolume * 0.72f * (1f - PySol.Hush), PyMass.Loud ? 0f : on, 60f, 120f);
            soundCheck -= dt;
            var lavaNear = soundCheck <= 0f && viewInside ? lava.Select(OnLava).OrderBy(v => (v - camera).sqrMagnitude).Take(2).ToList() : null;
            if (lavaNear != null)
            {
                soundCheck = 0.35f;
                closestLava = lavaNear;
                closestFire = glows.Where(g => g.flame).OrderBy(g => (g.at - camera).sqrMagnitude).Take(2).Select(g => g.at).ToList();
                closestFall = falls.OrderBy(f => (f.position - camera).sqrMagnitude).Take(2).Select(f => f.position).ToList();
            }
            Settle(near[0], closestFire);
            Settle(near[1], closestLava);
            Settle(near[2], closestFall);
            if (!viewInside)
            {
                return;
            }
            popWait -= dt;
            if (popWait <= 0f)
            {
                popWait = Random.Range(1.6f, 6f);
                if (closestLava.Count > 0 && (closestLava[0] - camera).sqrMagnitude < 26f * 26f)
                {
                    PlayAt("hl_pop" + Random.Range(1, 4), closestLava[0] + new Vector3(Random.Range(-3f, 3f), 0f, Random.Range(-3f, 3f)), 3f, 28f, Random.Range(0.3f, 0.65f), Random.Range(0.85f, 1.1f));
                }
            }
            wailWait -= dt * (1f + deep * 0.3f - deeper * 0.5f);
            if (wailWait <= 0f)
            {
                // somebody, a long way off, for a long time already
                wailWait = Random.Range(55f, 130f);
                var o = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f) * new Vector3(0f, 0f, 30f);
                PlayAt("hl_wail" + Random.Range(1, 4), camera + o + Vector3.down * Random.Range(0f, 14f), 12f, 80f, Random.Range(0.45f, 0.75f), Random.Range(0.88f, 1.06f));
            }
            chainWait -= dt * (1f - deep);
            if (chainWait <= 0f)
            {
                chainWait = Random.Range(26f, 70f);
                PlayAt("hl_chain" + Random.Range(1, 3), camera + new Vector3(Random.Range(-13f, 13f), Random.Range(2f, 6f), Random.Range(-13f, 13f)), 3f, 30f, Random.Range(0.25f, 0.5f), Random.Range(0.85f, 1.1f));
            }
            wetWait -= dt * deeper;
            if (wetWait <= 0f)
            {
                wetWait = Random.Range(4f, 13f);
                PlayAt("hl_wet" + Random.Range(1, 4), camera + new Vector3(Random.Range(-10f, 10f), Random.Range(-1f, 3f), Random.Range(-10f, 10f)), 2f, 24f, Random.Range(0.35f, 0.7f), Random.Range(0.8f, 1.15f));
            }
        }

        private List<Vector3> closestLava = new List<Vector3>(), closestFire = new List<Vector3>(), closestFall = new List<Vector3>();

        public string Debug() => $"{music.Debug()} | hell: inside {viewInside} room {(here != null ? here.name : "-")} calm {calm} lung {(lung != null ? lung.isLungDocked.ToString() : "-")} beat {pulse:0.00} heart {(heart != null ? heart.position.ToString() : "-")} eye {(eyes.Count > 0 ? $"{eyes[0].position} off {Quaternion.Angle(eyes[0].rotation, eyeRest[0]):0}" : "none")} look {look?.weight} reverb {PlayerWarp.Local?.reverbPreset?.name} | keep {keep.volume:0.00} fire {fire.volume:0.00} life {life.volume:0.00} | {string.Join(" ", near.Select(n => $"{n.sources[0].clip?.name} {n.sources[0].volume:0.00}/{n.sources[1].volume:0.00}"))} | {GetComponent<PyMachines>()?.Debug()}";
    }
}

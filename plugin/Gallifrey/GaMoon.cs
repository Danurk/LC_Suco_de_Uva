using System.Collections.Generic;
using System.Linq;
using BowserMod.Assets;
using BowserMod.Halcyon;
using GameNetcodeStuff;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.SceneManagement;

namespace BowserMod.Gallifrey
{
    /// <summary>
    /// The Gallifrey moon while its scene is loaded: light that goes from late gold over a violet dusk into the night, windows and lines of
    /// light, the brass worlds that turn, wind, water, the hum of the beam and three strokes of a bell when night falls. All of it follows
    /// the game's clock, which is the same for everyone, so nothing here goes over the network.
    /// </summary>
    internal class GaMoon : MonoBehaviour
    {
        public static GaMoon Instance { get; private set; }

        public GaLook.Look Look { get; private set; }

        private readonly Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>();
        private readonly Dictionary<string, Transform> anchors = new Dictionary<string, Transform>();
        private readonly List<Vector3> loot = new List<Vector3>();
        private readonly List<Renderer> onlyOutside = new List<Renderer>();
        private readonly List<Transform> worlds = new List<Transform>();
        private readonly List<Material> windows = new List<Material>();
        private readonly List<AudioSource> places = new List<AudioSource>();
        private Volume main, ambient;
        private ColorAdjustments grade;
        private GradientSky sky;
        private animatedSun sun;
        private HDAdditionalLightData sunData, fillData;
        private GameObject fogPass;
        private AudioSource desert, city, night, musicDay, musicNight;
        private World.MoonMusic music;
        private Transform chart;
        private float ambientScale = 1f, ambientLeft, chimeWait = 14f, lastWindows = -1f;
        private bool lootDone, rung;
        private Vector4 lastSky;

        public static float DayTime => Vesper.VpMoon.DayTime;

        public static void Create(Scene scene)
        {
            var go = new GameObject("BowserMod.Gallifrey");
            SceneManager.MoveGameObjectToScene(go, scene);
            try
            {
                go.AddComponent<GaMoon>().Setup(scene);
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogError("Gallifrey: setup failed: " + e);
            }
        }

        public Transform At(string name) => anchors.TryGetValue(name, out var t) ? t : transform;

        // ------------------------------------------------------------------ setup

        private void Setup(Scene scene)
        {
            Instance = this;
            var roots = scene.GetRootGameObjects();
            foreach (var t in roots.SelectMany(r => r.GetComponentsInChildren<Transform>(true)).Where(t => t.name.StartsWith("GA_")))
            {
                if (t.name == "GA_Loot")
                {
                    loot.Add(t.position);
                }
                else if (t.name.StartsWith("GA_Spin"))
                {
                    worlds.Add(t);
                }
                else if (!anchors.ContainsKey(t.name))
                {
                    anchors[t.name] = t;
                }
                if (t.name == "GA_SkyDome" || t.name == "GA_Dome" || t.name == "GA_Dust" || t.name == "GA_Beam" || t.name.StartsWith("GA_Mist"))
                {
                    onlyOutside.AddRange(t.GetComponents<Renderer>());
                }
            }
            foreach (var a in roots.SelectMany(r => r.GetComponentsInChildren<AudioSource>(true)))
            {
                a.outputAudioMixerGroup = ModAudio.MixerGroup;
            }
            foreach (Transform t in At("GA_Audio"))
            {
                clips[t.name] = t.GetComponent<AudioSource>().clip;
            }
            var icon = World.WarpPipe.HoverIcon();
            foreach (var t in roots.SelectMany(r => r.GetComponentsInChildren<InteractTrigger>(true)))
            {
                t.hoverIcon = t.hoverIcon != null ? t.hoverIcon : icon;
            }
            // the game mixes these two by height; here the wind knows where the city is
            foreach (var h in roots.SelectMany(r => r.GetComponentsInChildren<HighAndLowAltitudeAudio>(true)))
            {
                h.enabled = false;
                h.HighAudio?.Stop();
                h.LowAudio?.Stop();
            }
            windows.AddRange(roots.SelectMany(r => r.GetComponentsInChildren<MeshRenderer>(true)).SelectMany(r => r.sharedMaterials)
                .Where(m => m != null && m.name.StartsWith("GaF") && !m.name.StartsWith("GaFlag") && !m.name.StartsWith("GaFog") && !m.name.StartsWith("GaFire")).Distinct());
            sun = roots.SelectMany(r => r.GetComponentsInChildren<animatedSun>(true)).First();
            sunData = sun.directLight.GetComponent<HDAdditionalLightData>();
            fillData = sun.indirectLight.GetComponent<HDAdditionalLightData>();
            main = At("GA_VolumeMain").GetComponent<Volume>();
            ambient = At("GA_VolumeAmbient").GetComponent<Volume>();
            main.profile.TryGet(out grade);
            ambient.profile.TryGet(out sky);
            fogPass = At("GA_Fog").gameObject;
            chart = roots.SelectMany(r => r.GetComponentsInChildren<Transform>(true)).FirstOrDefault(t => t.name == "ContourMapTerrain");
            desert = Source("ga_amb_desert");
            city = Source("ga_amb_city");
            night = Source("ga_amb_night");
            musicDay = Source("ga_music_day");
            musicNight = Source("ga_music_night");
            music = new World.MoonMusic(musicDay, musicNight);
            float v = Mathf.Clamp01(1.3f * ModConfig.GallifreyAmbienceVolume.Value);
            Place("ga_beam", GaLook.City + Vector3.up * 47f, 12f, 230f, 0.55f * v);
            Place("ga_box", At("GA_Main").position + Vector3.up * 1.6f - At("GA_Main").forward * 1.4f, 2f, 20f, 0.6f * v);
            foreach (var (n, far) in new[] { ("GA_WaterFall", 46f), ("GA_Water1", 26f), ("GA_Water2", 26f), ("GA_Water3", 26f) })
            {
                Place("ga_water", At(n).position, 2.5f, far, (n == "GA_WaterFall" ? 0.7f : 0.35f) * v);
            }
            rung = DayTime > GaLook.Fall + 0.01f;
            UpdateLook(true);
            Plugin.Log.LogInfo($"Gallifrey: scene ready ({clips.Count} sounds, {loot.Count} places for loot, {worlds.Count} rings, {windows.Count} kinds of windows, {onlyOutside.Count} things only outside).");
        }

        private AudioSource Source(string clip)
        {
            var go = new GameObject("Ga." + clip);
            go.transform.SetParent(transform, false);
            var s = go.AddComponent<AudioSource>();
            s.clip = clips.TryGetValue(clip, out var c) ? c : null;
            s.loop = true;
            s.playOnAwake = false;
            s.spatialBlend = 0f;
            s.volume = 0f;
            s.outputAudioMixerGroup = ModAudio.MixerGroup;
            return s;
        }

        private void Place(string clip, Vector3 at, float min, float max, float volume)
        {
            var go = new GameObject("Ga." + clip);
            go.transform.SetParent(transform, false);
            go.transform.position = at;
            var s = ModAudio.AddSource(go, min, max);
            s.clip = clips.TryGetValue(clip, out var c) ? c : null;
            s.loop = true;
            s.volume = volume;
            s.Play();
            places.Add(s);
        }

        private void OnDestroy()
        {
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
            if (TimeOfDay.Instance == null || sor == null || p == null || main == null)
            {
                return;
            }
            var cam = sor.activeCamera != null ? sor.activeCamera.transform.position : p.gameplayCamera.transform.position;
            bool inside = p.isInsideFactory || cam.y < -100f, ship = p.isInHangarShipRoom;
            UpdateLook(false);
            main.weight = ambient.weight = inside ? 0f : 1f;
            ambientScale = Mathf.MoveTowards(ambientScale, ship ? 0.4f : 1f, Time.deltaTime * 1.6f);
            if (fogPass.activeSelf == inside)
            {
                fogPass.SetActive(!inside);
                foreach (var r in onlyOutside)
                {
                    // the sky would shine through a hair between two walls of the facility
                    r.forceRenderingOff = inside;
                }
                foreach (var s in places)
                {
                    s.mute = inside;
                }
            }
            if (!inside)
            {
                Turn(cam);
            }
            if (!lootDone && sor.shipHasLanded && Net.IsHost)
            {
                lootDone = true;
                Items.BackroomsScrap.HostSpawnMoonScrap(loot, Mathf.Clamp(ModConfig.GallifreyOutsideLoot.Value, 0, loot.Count), "Gallifrey", false);
            }
            Chart(sor);
            UpdateSound(sor, p, cam, inside, ship);
        }

        /// <summary>The rings of the brass worlds, each at its own slow pace; only those near enough to be seen.</summary>
        private void Turn(Vector3 cam)
        {
            for (int i = 0; i < worlds.Count; i++)
            {
                var w = worlds[i];
                if ((w.position - cam).sqrMagnitude < 130f * 130f)
                {
                    int ring = w.name[w.name.Length - 1] - '0';
                    w.Rotate(0f, (ring % 2 == 0 ? 1f : -1f) * (13f - 2.5f * ring) * Time.deltaTime, 0f, Space.Self);
                }
            }
        }

        private void UpdateLook(bool force)
        {
            float t = DayTime;
            if (TimeOfDay.Instance != null && TimeOfDay.Instance.currentLevelWeather == LevelWeatherType.Eclipsed)
            {
                // on these days it is dusk from the start
                t = Mathf.Max(t, GaLook.Violet - 0.04f + 0.16f * t);
            }
            var l = GaLook.Eval(t);
            Look = l;
            GaLook.Shaders(l, Time.time);
            sun.directLight.transform.rotation = Quaternion.LookRotation(-l.sun);
            sunData.intensity = l.sunLux;
            sunData.color = l.sunColor;
            if (sunData.affectSpecular == l.moon)
            {
                sunData.affectSpecular = !l.moon;
            }
            fillData.transform.rotation = Quaternion.LookRotation(-l.fillDir);
            fillData.intensity = l.fill;
            fillData.color = l.fillColor;
            if (force || Mathf.Abs(l.windows - lastWindows) > 0.01f)
            {
                lastWindows = l.windows;
                GaLook.Windows(l, windows);
            }
            // the ambient light is rebuilt only when it really changed
            ambientLeft -= Time.deltaTime;
            var now = new Vector4(l.mid.r, l.mid.g, l.mid.b, ambientScale * 2f);
            if (force || (ambientLeft <= 0f && (now - lastSky).sqrMagnitude > 0.0004f))
            {
                ambientLeft = 0.25f;
                lastSky = now;
                sky.top.value = l.top * ambientScale;
                sky.middle.value = l.mid * ambientScale;
                sky.bottom.value = l.low * ambientScale;
            }
            grade.postExposure.value = l.post;
            grade.contrast.value = l.contrast;
            grade.saturation.value = l.sat;
        }

        /// <summary>The ship's screen sees 22 m down from whoever it shows, and bridge and temple stand higher than that: the drawing comes along.</summary>
        private void Chart(StartOfRound sor)
        {
            var who = sor.mapScreen != null ? sor.mapScreen.targetedPlayer : null;
            if (chart == null || who == null || who.isInsideFactory)
            {
                return;
            }
            var at = chart.position;
            at.y = Mathf.Max(-3.6f, who.transform.position.y - 17f);
            chart.position = at;
        }

        // ------------------------------------------------------------------ sound

        private void UpdateSound(StartOfRound sor, PlayerControllerB p, Vector3 cam, bool inside, bool ship)
        {
            float amb = ModConfig.GallifreyAmbienceVolume.Value, k = inside ? 0f : ship ? 0.3f : 1f, dark = Look.phase.z;
            // 1 in the crater, 0 in the desert and on the bridge
            float town = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(225f, 285f, new Vector2(cam.x - GaLook.City.x, cam.z).magnitude));
            Fade(desert, k * amb * (0.85f - 0.55f * town) * (1f - 0.35f * dark));
            Fade(city, k * amb * 0.7f * town * (1f - 0.35f * dark));
            Fade(night, k * amb * 0.8f * dark);
            // the orchestra until the bell, then nothing, and the lonely one when it is dark
            var tune = dark > 0.5f ? musicNight : DayTime < GaLook.Fall ? musicDay : null;
            music.Tick(tune, ModConfig.GallifreyMusicVolume.Value * ModAudio.MapMusicVolume * (tune == musicNight ? 0.56f : 0.51f), inside ? 0f : ship ? 0.35f : 1f);
            if (!sor.shipHasLanded)
            {
                return;
            }
            if (!rung && DayTime >= GaLook.Fall)
            {
                rung = true;
                PlayAt("ga_bell", GaLook.City + new Vector3(-190f, 60f, 0f), 120f, 1300f, inside ? 0.22f : 0.95f);
                Plugin.Log.LogInfo($"Gallifrey: the bell strikes at {DayTime:0.000}.");
            }
            if (inside || ship || p.isPlayerDead || town < 0.5f)
            {
                return;
            }
            chimeWait -= Time.deltaTime;
            if (chimeWait <= 0f)
            {
                chimeWait = Random.Range(22f, 60f);
                PlayAt("ga_chime" + Random.Range(1, 4), cam + new Vector3(Random.Range(-24f, 24f), Random.Range(3f, 12f), Random.Range(-24f, 24f)), 6f, 60f, 0.4f, Random.Range(0.92f, 1.04f));
            }
        }

        private static void Fade(AudioSource s, float to)
        {
            if (s.clip == null)
            {
                return;
            }
            s.volume = Mathf.MoveTowards(s.volume, Mathf.Clamp01(to), Time.deltaTime * 0.5f);
            if (s.volume > 0.001f && !s.isPlaying)
            {
                s.Play();
            }
            else if (s.volume <= 0.001f && s.isPlaying)
            {
                s.Pause();
            }
        }

        public void PlayAt(string clip, Vector3 at, float min, float max, float volume, float pitch = 1f)
        {
            if (!clips.TryGetValue(clip, out var c))
            {
                return;
            }
            var go = new GameObject("Ga." + clip);
            SceneManager.MoveGameObjectToScene(go, gameObject.scene);
            go.transform.position = at;
            var s = ModAudio.AddSource(go, min, max);
            s.clip = c;
            s.pitch = pitch;
            s.volume = volume * Mathf.Clamp01(ModConfig.GallifreyAmbienceVolume.Value * 1.4f);
            s.Play();
            Destroy(go, c.length / pitch + 0.5f);
        }

        public string DebugState() => $"{music.Debug()} | phase {Look.phase} pass {fogPass.activeSelf} rung {rung} | desert {desert.volume:0.00} city {city.volume:0.00} night {night.volume:0.00} beam {places[0].isPlaying} | worlds {worlds.Count} windows {windows.Count}";
    }
}

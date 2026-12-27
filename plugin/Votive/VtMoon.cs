using System.Collections.Generic;
using System.Linq;
using BowserMod.Assets;
using BowserMod.Halcyon;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.SceneManagement;

namespace BowserMod.Votive
{
    /// <summary>
    /// The ruins moon while its scene is loaded: the sun that is slowly covered, dust, the dark in the gorge and the sounds.
    /// Everything follows the game's clock, which is the same for everyone, so nothing here goes over the network.
    /// </summary>
    internal class VtMoon : MonoBehaviour
    {
        public static VtMoon Instance { get; private set; }

        public VtLook.Look Look { get; private set; }

        private readonly Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>();
        private readonly Dictionary<string, Transform> anchors = new Dictionary<string, Transform>();
        private readonly List<Vector3> loot = new List<Vector3>();
        private Volume main, ambient;
        private Fog mainFog;
        private ColorAdjustments grade;
        private GradientSky sky;
        private animatedSun sun;
        private HDAdditionalLightData sunData, fillData;
        private GameObject fogPass;
        private Renderer dome;
        private AudioSource wind, gorge, night, musicDay, musicNight;
        private AudioSource lastTrack;
        private float musicWait = 22f;
        private float ambientScale = 1f, ambientLeft, belowWait = 35f, pebbleWait = 25f;
        private bool bellDone, lootDone;
        private Vector4 lastSky;

        public static float DayTime => Vesper.VpMoon.DayTime;

        public static void Create(Scene scene)
        {
            var go = new GameObject("BowserMod.Votive");
            SceneManager.MoveGameObjectToScene(go, scene);
            try
            {
                go.AddComponent<VtMoon>().Setup(scene);
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogError("Votive: setup failed: " + e);
            }
        }

        public Transform At(string name) => anchors.TryGetValue(name, out var t) ? t : transform;

        // ------------------------------------------------------------------ setup

        private void Setup(Scene scene)
        {
            Instance = this;
            var roots = scene.GetRootGameObjects();
            foreach (var t in roots.SelectMany(r => r.GetComponentsInChildren<Transform>(true)).Where(t => t.name.StartsWith("VT_")))
            {
                if (t.name == "VT_Loot")
                {
                    loot.Add(t.position);
                }
                else if (!anchors.ContainsKey(t.name))
                {
                    anchors[t.name] = t;
                }
            }
            foreach (var a in roots.SelectMany(r => r.GetComponentsInChildren<AudioSource>(true)))
            {
                a.outputAudioMixerGroup = ModAudio.MixerGroup;
            }
            foreach (Transform t in At("VT_Audio"))
            {
                clips[t.name] = t.GetComponent<AudioSource>().clip;
            }
            var icon = World.WarpPipe.HoverIcon();
            foreach (var t in roots.SelectMany(r => r.GetComponentsInChildren<InteractTrigger>(true)))
            {
                t.hoverIcon = t.hoverIcon != null ? t.hoverIcon : icon;
            }
            // the game mixes these two by height; here the gorge is a place
            foreach (var h in roots.SelectMany(r => r.GetComponentsInChildren<HighAndLowAltitudeAudio>(true)))
            {
                h.enabled = false;
                h.HighAudio?.Stop();
                h.LowAudio?.Stop();
            }
            sun = roots.SelectMany(r => r.GetComponentsInChildren<animatedSun>(true)).First();
            sunData = sun.directLight.GetComponent<HDAdditionalLightData>();
            fillData = sun.indirectLight.GetComponent<HDAdditionalLightData>();
            main = At("VT_VolumeMain").GetComponent<Volume>();
            ambient = At("VT_VolumeAmbient").GetComponent<Volume>();
            main.profile.TryGet(out mainFog);
            main.profile.TryGet(out grade);
            ambient.profile.TryGet(out sky);
            fogPass = At("VT_Fog").gameObject;
            dome = At("VT_SkyDome").GetComponent<Renderer>();
            wind = Source("vt_amb_wind");
            gorge = Source("vt_amb_gorge");
            night = Source("vt_amb_night");
            musicDay = Source("vt_music_day");
            musicNight = Source("vt_music_night");
            musicDay.loop = musicNight.loop = false;
            bellDone = DayTime > VtLook.Turn + 0.02f;
            UpdateLook(true);
            VtWalker.Create(this, anchors.TryGetValue("VT_Walker", out var walker) ? walker : null);
            Plugin.Log.LogInfo($"Votive: scene ready ({clips.Count} sounds, {loot.Count} places for loot).");
        }

        private AudioSource Source(string clip)
        {
            var go = new GameObject("Vt." + clip);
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
            if (dome != null)
            {
                // the sky reaches down to the facility: through a hair between two walls it would shine white
                dome.forceRenderingOff = inside;
            }
            ambientScale = Mathf.MoveTowards(ambientScale, ship ? 0.3f : 1f, Time.deltaTime * 1.6f);
            if (fogPass.activeSelf == inside)
            {
                fogPass.SetActive(!inside);
            }
            if (!lootDone && sor.shipHasLanded && Net.IsHost)
            {
                lootDone = true;
                Items.BackroomsScrap.HostSpawnMoonScrap(loot, Mathf.Clamp(ModConfig.VotiveOutsideLoot.Value, 0, Mathf.Min(30, loot.Count)), "Votive ruins", false);
            }
            UpdateSound(sor, p, cam, inside, ship);
        }

        private void UpdateLook(bool force)
        {
            float t = DayTime;
            if (TimeOfDay.Instance != null && TimeOfDay.Instance.currentLevelWeather == LevelWeatherType.Eclipsed)
            {
                // on these days the sun is black from the start
                t = Mathf.Max(t, VtLook.Black + 0.2f * t);
            }
            var l = VtLook.Eval(t);
            Look = l;
            VtLook.Shaders(l, Time.time);
            sun.directLight.transform.rotation = Quaternion.LookRotation(-l.sun);
            sunData.intensity = l.sunLux;
            sunData.color = l.sunColor;
            fillData.transform.rotation = Quaternion.LookRotation(-l.fillDir);
            fillData.intensity = l.fill;
            fillData.color = l.fillColor;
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
            mainFog.color.value = l.fog;
            grade.postExposure.value = l.post;
            grade.contrast.value = l.contrast;
            grade.saturation.value = l.sat;
        }

        // ------------------------------------------------------------------ sound

        /// <summary>1 between the walls of the gorge and in the wells, 0 on the open plain.</summary>
        private static float Deep(Vector3 c)
        {
            float west = Mathf.InverseLerp(-52f, -68f, c.x), well = Mathf.InverseLerp(26f, 14f, new Vector2(c.x + 16f, c.z - 50f).magnitude) * Mathf.InverseLerp(-1f, -7f, c.y);
            return Mathf.Max(west, well);
        }

        private void UpdateSound(StartOfRound sor, GameNetcodeStuff.PlayerControllerB p, Vector3 cam, bool inside, bool ship)
        {
            float amb = ModConfig.VotiveAmbienceVolume.Value, k = inside ? 0f : ship ? 0.3f : 1f, t = DayTime, dt = Time.deltaTime, dark = Look.phase.y * 0.5f + Look.phase.z, deep = Deep(cam);
            Fade(wind, k * amb * 0.62f * Mathf.Lerp(1f, 0.35f, deep) * (1f - 0.35f * dark));
            Fade(gorge, k * amb * 0.85f * deep);
            Fade(night, k * amb * 0.8f * Look.phase.z);
            UpdateMusic(sor, inside ? 0f : ship ? 0.35f : 1f);
            if (!bellDone && t >= VtLook.Turn)
            {
                bellDone = true;
                PlayAt("vt_bell", At("VT_Main").position, inside ? 400f : 260f, 1200f, inside ? 0.35f : 1f);
                Plugin.Log.LogInfo($"Votive: bell at {t:0.000}.");
            }
            if (!sor.shipHasLanded || inside || ship || p.isPlayerDead)
            {
                return;
            }
            pebbleWait -= dt;
            if (pebbleWait <= 0f)
            {
                pebbleWait = Random.Range(28f, 75f);
                if (deep > 0.5f)
                {
                    PlayAt(Random.value < 0.5f ? "vt_pebbles" : "vt_pebbles2", cam + new Vector3(Random.Range(-22f, 22f), Random.Range(3f, 14f), Random.Range(-14f, 14f)), 6f, 60f, 0.55f);
                }
            }
            // from the afternoon on something moves far below; only a sound, and only near the drop
            belowWait -= dt * (dark > 0.5f ? 1.7f : 1f);
            if (belowWait <= 0f)
            {
                belowWait = Random.Range(70f, 150f);
                if (deep > 0.5f && t > 0.35f)
                {
                    PlayAt("vt_below", new Vector3(cam.x + Random.Range(-30f, 30f), -55f, cam.z + Random.Range(-10f, 10f)), 45f, 190f, 0.95f);
                }
            }
        }

        /// <summary>
        /// The tune of the ruins, now and then, with long rests. By day it stops when the bell rings the sun out; once the sun is black the
        /// other one takes over. That one has nothing in the range of The Ancient's steps, and falls silent as soon as it notices somebody.
        /// </summary>
        private void UpdateMusic(StartOfRound sor, float k)
        {
            var track = Look.phase.x < 0.5f ? musicNight : musicDay;
            float vol = ModConfig.VotiveMusicVolume.Value * ModAudio.MapMusicVolume * (track == musicNight ? 0.66f : 0.6f);
            bool hunted = VtWalker.Hunting;
            bool want = k > 0f && vol > 0f && track.clip != null && sor.shipHasLanded && !sor.shipIsLeaving
                && (track == musicNight ? !hunted : !bellDone && !VtWalker.Up);
            if (track != lastTrack)
            {
                lastTrack = track;
                musicWait = Mathf.Min(musicWait, Random.Range(15f, 30f));
            }
            if (track.isPlaying)
            {
                musicWait = Random.Range(75f, 150f);
            }
            else if (want)
            {
                musicWait -= Time.deltaTime;
                if (musicWait <= 0f)
                {
                    track.time = 0f;
                    track.volume = 0f;
                    track.Play();
                }
            }
            foreach (var s in new[] { musicDay, musicNight })
            {
                bool on = s == track && want;
                s.volume = Mathf.MoveTowards(s.volume, on ? vol * k : 0f, Time.deltaTime * Mathf.Max(vol, 0.05f) / (on ? 3f : hunted || k <= 0f ? 1.5f : 7f));
                // going in for a moment does not end it; the sun going out does
                if (s.isPlaying && s.volume <= 0.001f && (s != track || (!want && s == musicDay && (bellDone || VtWalker.Up))))
                {
                    s.Stop();
                }
            }
        }

        private static void Fade(AudioSource s, float to)
        {
            if (s.clip == null)
            {
                return;
            }
            s.volume = Mathf.MoveTowards(s.volume, to, Time.deltaTime * 0.5f);
            if (s.volume > 0.001f && !s.isPlaying)
            {
                s.Play();
            }
            else if (s.volume <= 0.001f && s.isPlaying)
            {
                s.Pause();
            }
        }

        /// <summary>A sound that stays on something that moves.</summary>
        public AudioSource Voice(string clip, Transform on, float min, float max)
        {
            var go = new GameObject("Vt." + clip);
            go.transform.SetParent(on, false);
            var s = ModAudio.AddSource(go, min, max);
            s.clip = clips.TryGetValue(clip, out var c) ? c : null;
            return s;
        }

        public AudioSource PlayAt(string clip, Vector3 at, float min, float max, float volume, float muffle = 0f)
        {
            if (!clips.TryGetValue(clip, out var c))
            {
                return null;
            }
            var go = new GameObject("Vt." + clip);
            SceneManager.MoveGameObjectToScene(go, gameObject.scene);
            go.transform.position = at;
            var s = ModAudio.AddSource(go, min, max);
            s.clip = c;
            s.volume = volume * Mathf.Clamp01(ModConfig.VotiveAmbienceVolume.Value * 1.4f);
            if (muffle > 0f)
            {
                go.AddComponent<AudioLowPassFilter>().cutoffFrequency = muffle;
            }
            s.Play();
            Destroy(go, c.length + 0.5f);
            return s;
        }

        public string DebugState() => $"music {musicDay.isPlaying}/{musicDay.volume:0.000}/{musicDay.time:0} wait {musicWait:0} night {musicNight.isPlaying}/{musicNight.volume:0.000}/{musicNight.time:0} up {VtWalker.Up} hunting {VtWalker.Hunting} | phase {Look.phase} cover {Look.cover:0.00} fog {Look.fogStart:0}+{Look.fogRange:0} pass {fogPass.activeSelf} | wind {wind.volume:0.00} gorge {gorge.volume:0.00} night {night.volume:0.00} bell {bellDone} loot {loot.Count}";
    }
}

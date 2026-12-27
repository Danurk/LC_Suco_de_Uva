using System.Collections.Generic;
using System.Linq;
using BowserMod.Assets;
using BowserMod.Halcyon;
using GameNetcodeStuff;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.SceneManagement;

namespace BowserMod.Pueblo
{
    /// <summary>
    /// The village moon while its scene is loaded: light that goes from an overcast day over a yellow dusk into the night, wind, the bonfire
    /// and the church bell at six. All of it follows the game's clock, which is the same for everyone, so nothing here goes over the network.
    /// </summary>
    internal class PbMoon : MonoBehaviour
    {
        /// <summary>6 PM: the bell strikes six.</summary>
        private const float Bell = 12f / 18f;

        public static PbMoon Instance { get; private set; }

        public PbLook.Look Look { get; private set; }

        private readonly Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>();
        private readonly Dictionary<string, Transform> anchors = new Dictionary<string, Transform>();
        private readonly List<Vector3> loot = new List<Vector3>();
        private readonly List<GameObject> onlyOutside = new List<GameObject>();
        private Volume main, ambient;
        private Fog mainFog;
        private ColorAdjustments grade;
        private GradientSky sky;
        private animatedSun sun;
        private HDAdditionalLightData sunData, fillData, fireData;
        private GameObject fogPass;
        private AudioSource wind, night, fire;
        private World.ChaseMusic music;
        private Transform chart;
        private float ambientScale = 1f, ambientLeft, burnWait, creakWait = 12f, fireLumen;
        private bool lootDone, rung;
        private Vector4 lastSky;

        public static float DayTime => Vesper.VpMoon.DayTime;

        public static void Create(Scene scene)
        {
            var go = new GameObject("BowserMod.Pueblo");
            SceneManager.MoveGameObjectToScene(go, scene);
            try
            {
                go.AddComponent<PbMoon>().Setup(scene);
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogError("Pueblo: setup failed: " + e);
            }
        }

        public AudioClip Clip(string name) => clips.TryGetValue(name, out var c) ? c : null;

        public Transform At(string name) => anchors.TryGetValue(name, out var t) ? t : transform;

        // ------------------------------------------------------------------ setup

        private void Setup(Scene scene)
        {
            Instance = this;
            var roots = scene.GetRootGameObjects();
            foreach (var t in roots.SelectMany(r => r.GetComponentsInChildren<Transform>(true)).Where(t => t.name.StartsWith("PB_")))
            {
                if (t.name == "PB_Loot")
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
            foreach (Transform t in At("PB_Audio"))
            {
                clips[t.name] = t.GetComponent<AudioSource>().clip;
            }
            var icon = World.WarpPipe.HoverIcon();
            foreach (var t in roots.SelectMany(r => r.GetComponentsInChildren<InteractTrigger>(true)))
            {
                t.hoverIcon = t.hoverIcon != null ? t.hoverIcon : icon;
            }
            // the game mixes these two by height; here the wind has its own hours
            foreach (var h in roots.SelectMany(r => r.GetComponentsInChildren<HighAndLowAltitudeAudio>(true)))
            {
                h.enabled = false;
                h.HighAudio?.Stop();
                h.LowAudio?.Stop();
            }
            sun = roots.SelectMany(r => r.GetComponentsInChildren<animatedSun>(true)).First();
            sunData = sun.directLight.GetComponent<HDAdditionalLightData>();
            fillData = sun.indirectLight.GetComponent<HDAdditionalLightData>();
            fireData = At("PB_FireLight").GetComponent<HDAdditionalLightData>();
            fireLumen = fireData != null ? fireData.intensity : 0f;
            main = At("PB_VolumeMain").GetComponent<Volume>();
            ambient = At("PB_VolumeAmbient").GetComponent<Volume>();
            main.profile.TryGet(out mainFog);
            main.profile.TryGet(out grade);
            ambient.profile.TryGet(out sky);
            fogPass = At("PB_Fog").gameObject;
            onlyOutside.AddRange(new[] { "PB_SkyDome", "PB_Water" }.Where(anchors.ContainsKey).Select(n => At(n).gameObject));
            chart = roots.SelectMany(r => r.GetComponentsInChildren<Transform>(true)).FirstOrDefault(t => t.name == "ContourMapTerrain");
            wind = Source("pb_amb_wind");
            night = Source("pb_amb_night");
            // 42 slow bars and 56 fast ones: every 3 and 4 of them begin together
            music = new World.ChaseMusic(Source("pb_music_calm"), Source("pb_music_hunt"), 14, 2, 8, 9, 10);
            var go = new GameObject("Pb.fire");
            go.transform.SetParent(transform, false);
            go.transform.position = At("PB_Bonfire").position + Vector3.up;
            fire = ModAudio.AddSource(go, 4f, 34f);
            fire.clip = clips.TryGetValue("pb_fire", out var c) ? c : null;
            fire.loop = true;
            fire.volume = Mathf.Clamp01(1.2f * ModConfig.PuebloAmbienceVolume.Value);
            fire.Play();
            rung = DayTime > Bell + 0.01f;
            UpdateLook(true);
            Plugin.Log.LogInfo($"Pueblo: scene ready ({clips.Count} sounds, {loot.Count} places for loot, {onlyOutside.Count} things only outside).");
            try
            {
                PbFolk.Create(this);
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogError("Pueblo: the villagers failed: " + e);
            }
        }

        private AudioSource Source(string clip)
        {
            var go = new GameObject("Pb." + clip);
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
            ambientScale = Mathf.MoveTowards(ambientScale, ship ? 0.4f : 1f, Time.deltaTime * 1.6f);
            if (fogPass.activeSelf == inside)
            {
                fogPass.SetActive(!inside);
                foreach (var g in onlyOutside)
                {
                    // the sky would shine through a hair between two walls of the facility
                    g.GetComponent<Renderer>().forceRenderingOff = inside;
                }
            }
            if (!lootDone && sor.shipHasLanded && Net.IsHost)
            {
                lootDone = true;
                Items.BackroomsScrap.HostSpawnMoonScrap(loot, Mathf.Clamp(ModConfig.PuebloOutsideLoot.Value, 0, loot.Count), "Pueblo", false);
            }
            Burn(sor);
            Chart(sor);
            UpdateSound(sor, p, cam, inside, ship);
        }

        private void UpdateLook(bool force)
        {
            float t = DayTime;
            if (TimeOfDay.Instance != null && TimeOfDay.Instance.currentLevelWeather == LevelWeatherType.Eclipsed)
            {
                // on these days it is dusk from the start
                t = Mathf.Max(t, 0.64f + 0.14f * t);
            }
            var l = PbLook.Eval(t);
            Look = l;
            PbLook.Shaders(l, Time.time);
            sun.directLight.transform.rotation = Quaternion.LookRotation(-l.sun);
            sunData.intensity = l.sunLux;
            sunData.color = l.sunColor;
            fillData.transform.rotation = Quaternion.LookRotation(-l.fillDir);
            fillData.intensity = l.fill;
            fillData.color = l.fillColor;
            if (fireData != null)
            {
                // the fire breathes slowly, never by much
                fireData.intensity = fireLumen * (0.93f + 0.05f * Mathf.Sin(Time.time * 1.3f) + 0.03f * Mathf.Sin(Time.time * 2.1f + 1f));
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
            mainFog.color.value = l.fog;
            grade.postExposure.value = l.post;
            grade.contrast.value = l.contrast;
            grade.saturation.value = l.sat;
        }

        /// <summary>The ship's screen sees 22 m down from whoever it shows, and the churchyard lies higher than that above the ship: the drawing comes along.</summary>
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

        /// <summary>Whoever stands in the bonfire burns.</summary>
        private void Burn(StartOfRound sor)
        {
            burnWait -= Time.deltaTime;
            var p = GameNetworkManager.Instance != null ? GameNetworkManager.Instance.localPlayerController : null;
            if (burnWait > 0f || p == null || !p.isPlayerControlled || p.isPlayerDead || p.isInsideFactory || !sor.shipHasLanded)
            {
                return;
            }
            var d = p.transform.position - At("PB_Bonfire").position;
            if (new Vector2(d.x, d.z).magnitude < 1.7f && d.y > -1.2f && d.y < 2.6f)
            {
                burnWait = 0.5f;
                PlayAt("pb_burn", p.transform.position, 4f, 30f, 0.7f);
                p.DamagePlayer(Mathf.Clamp(ModConfig.PuebloFireDamage.Value, 0, 100), true, true, CauseOfDeath.Burning);
            }
        }

        // ------------------------------------------------------------------ sound

        private void UpdateSound(StartOfRound sor, PlayerControllerB p, Vector3 cam, bool inside, bool ship)
        {
            float amb = ModConfig.PuebloAmbienceVolume.Value, k = inside ? 0f : ship ? 0.3f : 1f, t = DayTime, dark = Look.phase.z;
            Fade(wind, k * amb * 0.75f * (1f - 0.45f * dark));
            Fade(night, k * amb * 0.85f * dark);
            // the drums only while villagers really come after somebody here; who stares or runs for the others leaves it calm
            float loud = ModConfig.PuebloMusicVolume.Value * ModAudio.MapMusicVolume;
            bool chased = PbFolk.Instance != null && PbFolk.Instance.Chasing(p.isPlayerDead ? -9 : (int)p.playerClientId, cam);
            music.Tick(chased, loud * 0.72f, loud * 0.6f, inside ? 0f : ship ? 0.35f : 1f, 60f, 120f);
            if (!sor.shipHasLanded)
            {
                return;
            }
            if (!rung && t >= Bell)
            {
                rung = true;
                PlayAt("pb_bell", At("PB_Main").position + Vector3.up * 24f - At("PB_Main").forward * 6f, 70f, 620f, inside ? 0.25f : 1f);
                Plugin.Log.LogInfo($"Pueblo: the bell strikes at {t:0.000}.");
            }
            if (inside || ship || p.isPlayerDead)
            {
                return;
            }
            creakWait -= Time.deltaTime;
            if (creakWait <= 0f)
            {
                creakWait = Random.Range(25f, 70f);
                PlayAt("pb_creak" + Random.Range(1, 3), cam + new Vector3(Random.Range(-18f, 18f), Random.Range(0f, 5f), Random.Range(-18f, 18f)), 5f, 45f, 0.5f, Random.Range(0.85f, 1.05f));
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
            var go = new GameObject("Pb." + clip);
            SceneManager.MoveGameObjectToScene(go, gameObject.scene);
            go.transform.position = at;
            var s = ModAudio.AddSource(go, min, max);
            s.clip = c;
            s.pitch = pitch;
            s.volume = volume * Mathf.Clamp01(ModConfig.PuebloAmbienceVolume.Value * 1.4f);
            s.Play();
            Destroy(go, c.length / pitch + 0.5f);
        }

        public string DebugState() => $"{music.Debug()} | phase {Look.phase} pass {fogPass.activeSelf} rung {rung} | wind {wind.volume:0.00} night {night.volume:0.00} fire {fire.isPlaying}";
    }
}

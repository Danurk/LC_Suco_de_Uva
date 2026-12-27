using System.Collections;
using System.Collections.Generic;
using System.Linq;
using BowserMod.Assets;
using BowserMod.Company;
using BowserMod.World;
using GameNetcodeStuff;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.SceneManagement;

namespace BowserMod.Halcyon
{
    /// <summary>
    /// A lua viva enquanto a cena está carregada: hora do dia (céu, sol, neblina), maré, portal de atravessar, som
    /// ambiente e música, visão debaixo d'água, comporta e ídolo. Tudo sai do relógio do jogo, que já é igual para
    /// todos; o que alguém dispara (comporta, ídolo) passa pelo host.
    /// </summary>
    internal class HcMoon : MonoBehaviour
    {
        // iguais aos do gerador do cenário (unity/Assets/Editor/World.cs)
        public const float Low = -4.6f, High = -2.9f, PoolLevel = -2.68f;
        public static readonly Vector3 Temple = new Vector3(-150f, 0f, -10f);

        private const float DrainSeconds = 66f, DrainWarning = 5f, DrainDepth = 1.4f;

        public static HcMoon Instance { get; private set; }

        /// <summary>Altura do mar agora.</summary>
        public static float SeaLevel { get; private set; } = Low;

        public HcLook.Look Look { get; private set; }
        public bool Eclipsed { get; private set; }
        /// <summary>The stone that keeps the tides (HcHeart) is away from its foot.</summary>
        public bool TideFree { get; private set; }
        public int DrainsUsed { get; private set; }

        private readonly Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>();
        private readonly Dictionary<string, Transform> anchors = new Dictionary<string, Transform>();
        private Transform env, sea, seaTrigger, leverArm;
        private Volume main, ambient, under;
        private Fog mainFog, underFog;
        private GradientSky sky;
        private animatedSun sun;
        private HDAdditionalLightData sunData, fillData;
        private EntranceTeleport portal;
        private InteractTrigger leverTrigger;
        private GameObject beams, torrent;
        private HighAndLowAltitudeAudio waves;
        private float wavesLow = 1f, wavesHigh = 1f;
        private AudioSource jungle, night, underSound, musicDay, musicDusk, torrentSound;
        private readonly List<(HDAdditionalLightData light, Transform at, float dim)> lamps = new List<(HDAdditionalLightData, Transform, float)>();
        private readonly List<(Transform t, Quaternion rest, float phase)> crowns = new List<(Transform, Quaternion, float)>();

        private float ambientScale = 1f, ambientLeft, early, portalCooldown, musicWait = 24f, drainAt = -1000f, hurtLeft, idolCheck;
        private bool bellRung, wasInside, relicsSpawned, cameraUnder;
        private Vector4 lastSky;

        /// <summary>Só para testes: hora forçada (0..1), ou negativo para o relógio do jogo.</summary>
        public static float DebugTime = -1f;

        public static void RegisterMessages()
        {
            Net.On("HcSluiceAsk", (sender, r) =>
            {
                if (Net.IsHost && Instance != null && Instance.CanDrain)
                {
                    Net.ToAll("HcSluice", w => { });
                }
            });
            Net.On("HcSluice", (sender, r) => Instance?.StartDrain());
            Net.On("HcTide", (sender, r) =>
            {
                r.ReadValueSafe(out bool taken);
                Instance?.SetTide(taken);
            });
        }

        public static void Create(Scene scene)
        {
            var go = new GameObject("BowserMod.Halcyon");
            SceneManager.MoveGameObjectToScene(go, scene);
            try
            {
                go.AddComponent<HcMoon>().Setup(scene);
                go.AddComponent<HcShadow>();
                go.AddComponent<HcFace>();
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogError("Halcyon: setup failed: " + e);
            }
        }

        public AudioClip Clip(string name) => clips.TryGetValue(name, out var c) ? c : null;

        public Transform At(string name) => anchors.TryGetValue(name, out var t) ? t : transform;

        // ------------------------------------------------------------------ montagem

        private void Setup(Scene scene)
        {
            Instance = this;
            var roots = scene.GetRootGameObjects();
            env = roots.First(r => r.name == "Environment").transform;
            foreach (var t in roots.SelectMany(r => r.GetComponentsInChildren<Transform>(true)))
            {
                if (t.name == "HC_Lamp")
                {
                    var l = t.GetComponentInChildren<HDAdditionalLightData>(true);
                    if (l != null)
                    {
                        lamps.Add((l, t, 1f));
                    }
                }
                else if (t.name == "HC_Crown")
                {
                    crowns.Add((t, t.localRotation, Random.value * 6.28f));
                }
                else if (t.name.StartsWith("HC_") && !anchors.ContainsKey(t.name))
                {
                    anchors[t.name] = t;
                }
            }
            foreach (var a in roots.SelectMany(r => r.GetComponentsInChildren<AudioSource>(true)))
            {
                a.outputAudioMixerGroup = ModAudio.MixerGroup;
            }
            foreach (Transform t in At("HC_Audio"))
            {
                clips[t.name] = t.GetComponent<AudioSource>().clip;
            }
            var icon = WarpPipe.HoverIcon();
            foreach (var t in roots.SelectMany(r => r.GetComponentsInChildren<InteractTrigger>(true)))
            {
                t.hoverIcon = t.hoverIcon != null ? t.hoverIcon : icon;
            }

            sea = At("HC_Sea");
            seaTrigger = At("HC_SeaTrigger");
            leverArm = At("HC_LeverArm");
            beams = At("HC_Beams").gameObject;
            torrent = At("HC_Torrent").gameObject;
            sun = env.GetComponentInChildren<animatedSun>(true);
            sunData = sun.directLight.GetComponent<HDAdditionalLightData>();
            fillData = sun.indirectLight.GetComponent<HDAdditionalLightData>();
            main = At("HC_VolumeMain").GetComponent<Volume>();
            ambient = At("HC_VolumeAmbient").GetComponent<Volume>();
            main.profile.TryGet(out mainFog);
            ambient.profile.TryGet(out sky);
            BuildUnderwater();
            portal = env.GetComponentsInChildren<EntranceTeleport>(true).FirstOrDefault(e => e.entranceId == 0);

            waves = env.GetComponentInChildren<HighAndLowAltitudeAudio>(true) ?? FindObjectOfType<HighAndLowAltitudeAudio>(true);
            jungle = Loop("amb_jungle");
            night = Loop("amb_night");
            underSound = Loop("amb_under");
            musicDay = Loop("music_day");
            musicDusk = Loop("music_dusk");
            musicDay.loop = musicDusk.loop = false;
            Loop3D("fall", At("HC_FallFoot").position, 5f, 34f, 0.55f);
            Loop3D("portal_hum", At("HC_Portal").position, 3f, 22f, 0.5f);
            torrentSound = Loop3D("fall", At("HC_LowPassage").position + Vector3.right * 20f, 10f, 70f, 0f);

            leverTrigger = DrillFx.Trigger(transform, "HcLeverTrigger", At("HC_Lever").position, new Vector3(1.4f, 1.6f, 1.9f), 1.2f, p => Net.ToHost("HcSluiceAsk", w => { }));
            leverTrigger.hoverTip = "Open the sluice : [LMB]";
            leverTrigger.disabledHoverTip = "[The sluice won't move]";
            leverTrigger.interactable = true;

            SeaLevel = Low;
            UpdateLook(true);
            Plugin.Log.LogInfo($"Halcyon: scene ready ({lamps.Count} lamps, {crowns.Count} palms, {clips.Count} sounds, portal {(portal != null ? "ok" : "MISSING")}).");
        }

        private AudioSource Loop(string clip)
        {
            var go = new GameObject("Hc." + clip);
            go.transform.SetParent(transform, false);
            var s = go.AddComponent<AudioSource>();
            s.clip = Clip(clip);
            s.loop = true;
            s.playOnAwake = false;
            s.spatialBlend = 0f;
            s.volume = 0f;
            s.outputAudioMixerGroup = ModAudio.MixerGroup;
            return s;
        }

        private AudioSource Loop3D(string clip, Vector3 at, float min, float max, float volume)
        {
            var s = Loop(clip);
            s.transform.position = at;
            s.spatialBlend = 1f;
            s.rolloffMode = AudioRolloffMode.Linear;
            s.minDistance = min;
            s.maxDistance = max;
            s.dopplerLevel = 0f;
            s.volume = volume * ModConfig.HalcyonAmbienceVolume.Value;
            if (volume > 0f)
            {
                s.Play();
            }
            return s;
        }

        private void BuildUnderwater()
        {
            var go = new GameObject("HcUnderwater");
            go.transform.SetParent(transform, false);
            under = go.AddComponent<Volume>();
            under.isGlobal = true;
            under.priority = 60f;
            under.weight = 0f;
            var p = ScriptableObject.CreateInstance<VolumeProfile>();
            underFog = p.Add<Fog>(false);
            underFog.enabled.Override(true);
            underFog.enableVolumetricFog.Override(false);
            underFog.colorMode.Override(FogColorMode.ConstantColor);
            underFog.color.Override(Color.black);
            underFog.meanFreePath.Override(11f);
            underFog.baseHeight.Override(40f);
            underFog.maximumHeight.Override(80f);
            underFog.maxFogDistance.Override(400f);
            under.sharedProfile = p;
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
                SeaLevel = Low;
                Shader.SetGlobalVector("_HcShadow", Vector4.zero);
            }
        }

        // ------------------------------------------------------------------ a cada quadro

        /// <summary>Quem está na tela: o jogador local, ou quem ele assiste depois de morto.</summary>
        public static PlayerControllerB Viewed()
        {
            var p = PlayerWarp.Local;
            return p != null && p.isPlayerDead && p.spectatedPlayerScript != null ? p.spectatedPlayerScript : p;
        }

        public static float DayTime => DebugTime >= 0f ? DebugTime : Clock();

        /// <summary>
        /// The hour of this day for all our moons. The game keeps yesterday's hour in normalizedTimeOfDay until its clock starts, about 25 s
        /// after the scene is there: read directly, the ship came down through last night's sky and bells and warnings counted as done.
        /// </summary>
        public static float Clock()
        {
            var tod = TimeOfDay.Instance;
            var sor = StartOfRound.Instance;
            if (tod == null || sor == null || sor.currentLevel == null || tod.totalTime <= 0f)
            {
                return 0f;
            }
            if (tod.currentDayTimeStarted)
            {
                return Mathf.Clamp01(tod.CalculatePlanetTime(sor.currentLevel) / tod.totalTime);
            }
            return sor.shipIsLeaving || sor.shipHasLanded
                ? Mathf.Clamp01(tod.normalizedTimeOfDay)
                : Mathf.Clamp01((100f + sor.currentLevel.OffsetFromGlobalTime) * sor.currentLevel.DaySpeedMultiplier / tod.totalTime);
        }

        private void LateUpdate()
        {
            HcPerf.Moon.Start();
            Tick();
            HcPerf.Moon.Stop();
        }

        private void Tick()
        {
            var sor = StartOfRound.Instance;
            var p = Viewed();
            if (TimeOfDay.Instance == null || sor == null || p == null || main == null)
            {
                return;
            }
            var cam = sor.activeCamera != null ? sor.activeCamera.transform.position : p.gameplayCamera.transform.position;
            bool inside = p.isInsideFactory || cam.y < -100f;
            bool ship = p.isInHangarShipRoom;
            UpdateTide();
            UpdateLook(false);
            UpdateVolumes(cam, inside, ship);
            UpdateSound(cam, inside, ship);
            UpdateScenery(cam, inside);
            UpdatePortal();
            UpdateDrain();
            HcDeep.Instance?.Tick();
            if (Net.IsHost)
            {
                HostUpdate(sor);
            }
        }

        private void UpdateTide()
        {
            early = Mathf.MoveTowards(early, TideFree ? 0.92f : 0f, Time.deltaTime / Mathf.Max(20f, ModConfig.HalcyonHeartTideSeconds.Value));
            float level = Mathf.Lerp(Low, High, Mathf.Max(HcLook.Eval(DayTime).sea, early));
            float since = Time.time - drainAt - DrainWarning;
            // a comporta esvazia a lagoa por um tempo e a maré volta um pouco mais alta
            float drained = since < 0f ? 0f : Mathf.SmoothStep(0f, 1f, since / 9f) * (1f - Mathf.SmoothStep(0f, 1f, (since - DrainSeconds + 16f) / 16f));
            int paid = DrainsUsed - (since < DrainSeconds ? 1 : 0);
            level += Mathf.Max(0, paid) * 0.28f - drained * DrainDepth;
            SeaLevel = Mathf.MoveTowards(SeaLevel, level, Time.deltaTime * (DebugTime >= 0f ? 100f : 0.6f));
            sea.position = new Vector3(sea.position.x, SeaLevel, sea.position.z);
            float top = seaTrigger.position.y + seaTrigger.localScale.y * 0.5f;
            if (Mathf.Abs(top - SeaLevel) > 0.02f)
            {
                seaTrigger.position += Vector3.up * (SeaLevel - top);
            }
            if (!bellRung && DayTime > 0.42f)
            {
                bellRung = true;
                PlayAt("tide_bell", Temple + Vector3.up * 4f, 40f, 330f, 0.9f);
            }
        }

        private void UpdateLook(bool force)
        {
            float t = DayTime;
            var weather = TimeOfDay.Instance != null ? TimeOfDay.Instance.currentLevelWeather : LevelWeatherType.None;
            Eclipsed = weather == LevelWeatherType.Eclipsed;
            if (Eclipsed)
            {
                t = Mathf.Max(t, 0.635f + 0.3f * t);
            }
            var l = HcLook.Eval(t);
            if (weather == LevelWeatherType.Foggy)
            {
                l.fogDist = Mathf.Min(l.fogDist * 0.075f, 48f);
                l.sunLux *= 0.35f;
            }
            Look = l;
            HcLook.Shaders(l, Time.time);
            sun.directLight.transform.rotation = Quaternion.LookRotation(-l.sun);
            sunData.intensity = l.sunLux;
            sunData.color = l.sunColor;
            fillData.intensity = HcLook.Indirect(l);
            // a luz ambiente é refeita só quando muda de verdade
            ambientLeft -= Time.deltaTime;
            var now = new Vector4(l.mid.r, l.mid.g, l.mid.b, ambientScale * 3f);
            if (force || (ambientLeft <= 0f && (now - lastSky).sqrMagnitude > 0.0004f))
            {
                ambientLeft = 0.25f;
                lastSky = now;
                sky.top.value = l.top * ambientScale;
                sky.middle.value = l.mid * ambientScale;
                sky.bottom.value = l.low * ambientScale;
            }
            mainFog.color.value = l.fog;
            mainFog.meanFreePath.value = l.fogDist;
        }

        private void UpdateVolumes(Vector3 cam, bool inside, bool ship)
        {
            // na facility o visual é o do próprio jogo; na nave entra pouca luz do céu
            main.weight = inside ? 0f : 1f;
            ambient.weight = inside ? 0f : 1f;
            ambientScale = Mathf.MoveTowards(ambientScale, ship ? 0.22f : 1f, Time.deltaTime * 1.6f);
            float surface = InPool(cam) ? PoolLevel : SeaLevel;
            bool wet = !inside && !ship && !(InCourt(cam) && !InPool(cam)) && cam.y < surface - 0.04f && cam.y > -40f;
            if (wet != cameraUnder)
            {
                cameraUnder = wet;
                if (wet)
                {
                    OneShot("splash", 0.35f);
                }
            }
            under.weight = wet ? 1f : 0f;
            if (wet)
            {
                var ph = Look.phase;
                underFog.color.value = new Color(0.10f, 0.95f, 1.05f) * ph.x + new Color(0.20f, 0.26f, 0.42f) * ph.y + new Color(0.010f, 0.055f, 0.075f) * ph.z;
                underFog.meanFreePath.value = Mathf.Lerp(20f, 10f, ph.z);
            }
            if (inside != wasInside)
            {
                wasInside = inside;
                portalCooldown = Mathf.Max(portalCooldown, 1.5f);
            }
        }

        public static bool InPool(Vector3 p) => p.x > Temple.x - 51f && p.x < Temple.x - 33f && p.z > Temple.z - 16.8f && p.z < Temple.z - 6.8f;

        /// <summary>Pátio do templo: seco, não conta como mar mesmo na maré cheia.</summary>
        public static bool InCourt(Vector3 p) => p.x > Temple.x - 68f && p.x < Temple.x - 21f && Mathf.Abs(p.z - Temple.z) < 21.5f && p.y > -4.3f;

        public static bool InLowPassage(Vector3 p) => p.x > Temple.x - 25f && p.x < Temple.x + 23.5f && p.z > Temple.z + 10.8f && p.z < Temple.z + 15.2f && p.y < -2.2f;

        // ------------------------------------------------------------------ som

        private void UpdateSound(Vector3 cam, bool inside, bool ship)
        {
            float amb = ModConfig.HalcyonAmbienceVolume.Value, k = inside ? 0f : ship ? 0.25f : 1f;
            if (cameraUnder)
            {
                k *= 0.12f;
            }
            // os pássaros se calam quando a Sombra está atrás de alguém por perto
            float hush = HcShadow.Instance != null ? HcShadow.Instance.HushAt(cam) : 0f;
            float land = Mathf.Clamp01(1.25f - Vector2.Distance(new Vector2(cam.x, cam.z), new Vector2(8f, -14f)) / 110f);
            Fade(jungle, k * amb * 0.75f * (0.25f + 0.75f * land) * (1f - Look.phase.z) * (1f - 0.7f * Look.phase.y) * (1f - hush));
            Fade(night, k * amb * 0.7f * Look.phase.z);
            Fade(underSound, cameraUnder ? amb * 0.9f : 0f, 3f);
            UpdateMusic(k, hush);
        }

        /// <summary>
        /// As ondas tocam pelo componente do jogo, que ignora o config e no começo do dia, sem música por cima, cobria tudo.
        /// Ele calcula o volume a partir do volume do quadro anterior: por isso recebe de volta o valor cru antes de cada
        /// conta, e só o que se ouve é baixado depois.
        /// </summary>
        [HarmonyPatch(typeof(HighAndLowAltitudeAudio), "Update")]
        private static class Waves
        {
            private static void Prefix(HighAndLowAltitudeAudio __instance)
            {
                if (Instance != null && Instance.waves == __instance)
                {
                    __instance.LowAudio.volume = Instance.wavesLow;
                    __instance.HighAudio.volume = Instance.wavesHigh;
                }
            }

            private static void Postfix(HighAndLowAltitudeAudio __instance)
            {
                if (Instance != null && Instance.waves == __instance)
                {
                    float level = Mathf.Clamp01(ModConfig.HalcyonAmbienceVolume.Value * 0.4f);
                    Instance.wavesLow = __instance.LowAudio.volume;
                    Instance.wavesHigh = __instance.HighAudio.volume;
                    __instance.LowAudio.volume = Instance.wavesLow * level;
                    __instance.HighAudio.volume = Instance.wavesHigh * level;
                }
            }
        }

        /// <summary>Teste: volume de cada camada agora.</summary>
        public string DebugAudio() => $"waves {(waves != null ? waves.LowAudio.volume : -1f):0.00}/{(waves != null ? waves.HighAudio.volume : -1f):0.00} (raw {wavesLow:0.00}/{wavesHigh:0.00}) day {musicDay.volume:0.00}/{musicDay.isPlaying}/{musicDay.time:0} dusk {musicDusk.volume:0.00}/{musicDusk.isPlaying}/{musicDusk.time:0} wait {musicWait:0} | jungle {jungle.volume:0.00} night {night.volume:0.00} under {underSound.volume:0.00} torrent {torrentSound.volume:0.00}";

        private void UpdateMusic(float k, float hush)
        {
            float t = DayTime, vol = ModConfig.HalcyonMusicVolume.Value * ModAudio.MapMusicVolume * 0.5f;
            float duskness = Mathf.InverseLerp(0.50f, 0.60f, Eclipsed ? 1f : t), end = 1f - Mathf.InverseLerp(0.72f, 0.80f, t);
            bool want = k > 0.2f && hush < 0.5f && vol > 0f;
            var track = duskness > 0.5f ? musicDusk : musicDay;
            var other = track == musicDusk ? musicDay : musicDusk;
            if (musicWait > 0f)
            {
                if (want && StartOfRound.Instance.shipHasLanded)
                {
                    musicWait -= Time.deltaTime;
                }
                if (musicWait <= 0f && end > 0f)
                {
                    track.time = 0f;
                    track.volume = 0f;
                    track.Play();
                }
            }
            else if (!track.isPlaying)
            {
                // acabou (ou o dia virou): um respiro antes de voltar
                musicWait = other.isPlaying ? 6f : Random.Range(45f, 100f);
            }
            float level = want ? vol * (track == musicDusk ? end : 1f) * k : 0f;
            track.volume = Mathf.MoveTowards(track.volume, level, Time.deltaTime * vol / 4f);
            if (other.isPlaying)
            {
                other.volume = Mathf.MoveTowards(other.volume, 0f, Time.deltaTime * vol / 7f);
                if (other.volume <= 0.001f)
                {
                    other.Stop();
                }
            }
        }

        private static void Fade(AudioSource s, float to, float speed = 0.6f)
        {
            if (s.clip == null)
            {
                return;
            }
            s.volume = Mathf.MoveTowards(s.volume, to, Time.deltaTime * speed);
            if (s.volume > 0.001f && !s.isPlaying)
            {
                s.Play();
            }
            else if (s.volume <= 0.001f && s.isPlaying)
            {
                s.Pause();
            }
        }

        /// <summary>Som solto só para quem está nesta tela.</summary>
        public void OneShot(string clip, float volume)
        {
            var c = Clip(clip);
            if (c == null)
            {
                return;
            }
            var go = new GameObject("Hc2D." + clip);
            SceneManager.MoveGameObjectToScene(go, gameObject.scene);
            var s = go.AddComponent<AudioSource>();
            s.outputAudioMixerGroup = ModAudio.MixerGroup;
            s.spatialBlend = 0f;
            s.clip = c;
            s.volume = volume * Mathf.Clamp01(ModConfig.HalcyonAmbienceVolume.Value * 1.4f);
            s.Play();
            Destroy(go, c.length + 0.5f);
        }

        /// <summary>Som solto num ponto do mundo.</summary>
        public AudioSource PlayAt(string clip, Vector3 at, float min, float max, float volume)
        {
            var c = Clip(clip);
            if (c == null)
            {
                return null;
            }
            var go = new GameObject("Hc." + clip);
            SceneManager.MoveGameObjectToScene(go, gameObject.scene);
            go.transform.position = at;
            var s = ModAudio.AddSource(go, min, max);
            s.clip = c;
            s.volume = volume * Mathf.Clamp01(ModConfig.HalcyonAmbienceVolume.Value * 1.4f);
            s.Play();
            Destroy(go, c.length + 0.5f);
            return s;
        }

        // ------------------------------------------------------------------ cenário

        private void UpdateScenery(Vector3 cam, bool inside)
        {
            if (inside)
            {
                return;
            }
            bool shafts = Look.phase.x > 0.35f && !Eclipsed;
            if (beams.activeSelf != shafts)
            {
                beams.SetActive(shafts);
            }
            // copas das palmeiras balançando devagar
            float now = Time.time;
            foreach (var (t, rest, phase) in crowns)
            {
                if ((t.position - cam).sqrMagnitude < 8100f)
                {
                    t.localRotation = Quaternion.Euler(Mathf.Sin(now * 0.7f + phase) * 1.6f, Mathf.Sin(now * 0.43f + phase * 2f) * 2f, Mathf.Sin(now * 0.55f + phase * 1.3f) * 1.6f) * rest;
                }
            }
            // os cristais perdem força, devagar, onde a Sombra está; sem a pedra das marés ficam todos mais fracos
            var shadow = HcShadow.Instance;
            for (int i = 0; i < lamps.Count; i++)
            {
                var (light, at, dim) = lamps[i];
                float to = (TideFree ? 0.5f : 1f) * (shadow != null ? 1f - 0.85f * shadow.PresenceAt(at.position) : 1f);
                if (Mathf.Abs(to - dim) > 0.004f)
                {
                    dim = Mathf.MoveTowards(dim, to, Time.deltaTime * 0.45f);
                    light.lightDimmer = dim;
                    lamps[i] = (light, at, dim);
                }
            }
        }

        // ------------------------------------------------------------------ portal

        /// <summary>A entrada principal: basta atravessar o anel (ou usar o clique, como nas outras luas).</summary>
        private void UpdatePortal()
        {
            portalCooldown -= Time.deltaTime;
            var p = PlayerWarp.Local;
            if (portal == null || p == null || p.isPlayerDead || p.isInsideFactory || portalCooldown > 0f || p.inSpecialInteractAnimation)
            {
                return;
            }
            var d = p.transform.position + Vector3.up * 1.2f - At("HC_Portal").position;
            if (Mathf.Abs(d.x) > 1.1f || d.y * d.y + d.z * d.z > 2.75f * 2.75f)
            {
                return;
            }
            portalCooldown = 2.5f;
            StartCoroutine(EnterPortal(p));
        }

        private IEnumerator EnterPortal(PlayerControllerB p)
        {
            ScreenFade.To(1f, 0.16f);
            OneShot("portal_enter", 0.7f);
            yield return new WaitForSeconds(0.18f);
            if (!p.isPlayerDead)
            {
                portal.TeleportPlayer();
            }
            yield return new WaitForSeconds(0.15f);
            ScreenFade.To(0f, 0.8f);
        }

        // ------------------------------------------------------------------ comporta e ídolo

        private bool CanDrain => DrainsUsed < 2 && Time.time - drainAt > DrainWarning + DrainSeconds + 20f;

        private void StartDrain()
        {
            drainAt = Time.time;
            DrainsUsed++;
            PlayAt("lever", At("HC_Lever").position, 4f, 40f, 1f);
            PlayAt("stone_grind", At("HC_LowPassage").position + Vector3.right * 18f, 15f, 160f, 1f);
            PlayAt("stone_groan", Temple, 30f, 260f, 0.8f);
            Plugin.Log.LogInfo($"Halcyon: sluice opened ({DrainsUsed}/2).");
        }

        private void UpdateDrain()
        {
            float since = Time.time - drainAt;
            bool open = since < DrainWarning + DrainSeconds, flowing = since > DrainWarning && since < DrainWarning + DrainSeconds - 8f;
            var rest = Quaternion.Euler(0f, 0f, open ? 42f : -38f);
            leverArm.rotation = Quaternion.RotateTowards(leverArm.rotation, rest, Time.deltaTime * (open ? 70f : 9f));
            leverTrigger.interactable = CanDrain;
            if (torrent.activeSelf != flowing)
            {
                torrent.SetActive(flowing);
            }
            Fade(torrentSound, flowing ? ModConfig.HalcyonAmbienceVolume.Value : 0f, 0.8f);
            var p = PlayerWarp.Local;
            hurtLeft -= Time.deltaTime;
            if (!flowing || p == null || p.isPlayerDead || p.isInsideFactory || !InLowPassage(p.transform.position + Vector3.up * 0.3f))
            {
                return;
            }
            // a água da lagoa inteira passa por aqui: leva quem estiver no caminho
            p.externalForces += Vector3.right * 13f;
            if (hurtLeft <= 0f)
            {
                hurtLeft = 0.7f;
                p.DamagePlayer(14, true, true, CauseOfDeath.Drowning);
            }
        }

        private void SetTide(bool taken)
        {
            if (TideFree == taken)
            {
                return;
            }
            TideFree = taken;
            // the temple outside answers; whoever is down there hears the stone itself
            PlayAt("tide_bell", Temple + Vector3.up * 4f, 40f, 330f, 0.9f);
            Plugin.Log.LogInfo($"Halcyon: the stone of the tides is {(taken ? "gone, the sea comes early" : "back, the sea goes down")}.");
            if (!taken)
            {
                return;
            }
            PlayAt("stone_groan", Temple, 30f, 260f, 0.9f);
            var p = PlayerWarp.Local;
            if (p != null && Vector3.Distance(p.transform.position, Temple) < 70f)
            {
                HUDManager.Instance.ShakeCamera(ScreenShakeType.Small);
            }
        }

        private void HostUpdate(StartOfRound sor)
        {
            if (!relicsSpawned && sor.shipHasLanded && !sor.shipIsLeaving)
            {
                relicsSpawned = true;
                if (ModConfig.HalcyonRelics.Value)
                {
                    HcRelic.HostSpawn(this);
                }
            }
            idolCheck -= Time.deltaTime;
            if (idolCheck > 0f || !relicsSpawned)
            {
                return;
            }
            idolCheck = 0.4f;
            bool taken = HcHeart.Away;
            if (taken != TideFree)
            {
                Net.ToAll("HcTide", w => w.WriteValueSafe(taken));
            }
        }
    }
}

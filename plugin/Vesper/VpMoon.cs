using System.Collections.Generic;
using System.Linq;
using BowserMod.Assets;
using BowserMod.Halcyon;
using BowserMod.World;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.SceneManagement;

namespace BowserMod.Vesper
{
    /// <summary>
    /// The hospital moon while its scene is loaded: sky, fog (thicker in the streets), siren, street lamps, sounds and music.
    /// Everything follows the game's clock, which is the same for everyone, so nothing here goes over the network.
    /// </summary>
    internal class VpMoon : MonoBehaviour
    {
        private class Lamp
        {
            public HDAdditionalLightData light;
            public Transform at;
            public Renderer glass;
            public int slot;
            public float off, level;     // clock time when it dies, 1 = burning
            public bool died;
        }

        public static VpMoon Instance { get; private set; }

        /// <summary>Tests only: forced time of day (0..1), negative = the game's clock.</summary>
        public static float DebugTime = -1f;

        private static readonly Vector3 Hospital = new Vector3(TownX - 272f, 14f, 84f), Sea = new Vector3(TownX - 285f, 0f, -230f), Cove = new Vector3(-330f, 0f, -250f);

        /// <summary>The town lies this far west (the same number as Town.T in unity/Assets/Editor).</summary>
        private const float TownX = -520f;
        private static readonly int Emissive = Shader.PropertyToID("_EmissiveColor");

        private const float LampFade = 3.2f;

        public VpLook.Look Look { get; private set; }
        public bool Eclipsed { get; private set; }

        private readonly Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>();
        private readonly Dictionary<string, Transform> anchors = new Dictionary<string, Transform>();
        private readonly List<Lamp> lamps = new List<Lamp>();
        private readonly List<(Transform box, float dim, float clear)> rooms = new List<(Transform, float, float)>();
        private readonly List<Vector3> loot = new List<Vector3>();
        private MaterialPropertyBlock block;
        private Volume main, ambient;
        private Fog mainFog;
        private ColorAdjustments grade;
        private GradientSky sky;
        private animatedSun sun;
        private HDAdditionalLightData sunData, fillData;
        private GameObject fogPass;
        private AudioSource wind, sea, woods, hum, day, dusk, night, siren, insideWet, insideDry;
        private AudioLowPassFilter sirenMuffle;
        private float town, ambientScale = 1f, ambientLeft, musicWait = 26f, hornWait = 50f, stepWait = 40f;
        private float roof, roofDim = 1f, roofClear;
        private bool sirenDone, lootDone;
        private Vector3 lastCam;
        private Vector4 lastSky;

        public static float DayTime => DebugTime >= 0f ? DebugTime : Halcyon.HcMoon.Clock();

        public static void Create(Scene scene)
        {
            var go = new GameObject("BowserMod.Respite");
            SceneManager.MoveGameObjectToScene(go, scene);
            try
            {
                go.AddComponent<VpMoon>().Setup(scene);
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogError("Respite: setup failed: " + e);
            }
        }

        public AudioClip Clip(string name) => clips.TryGetValue(name, out var c) ? c : null;

        public Transform At(string name) => anchors.TryGetValue(name, out var t) ? t : transform;

        // ------------------------------------------------------------------ setup

        private void Setup(Scene scene)
        {
            Instance = this;
            block = new MaterialPropertyBlock();
            var roots = scene.GetRootGameObjects();
            var all = roots.SelectMany(r => r.GetComponentsInChildren<Transform>(true)).ToList();
            foreach (var t in all.Where(t => t.name.StartsWith("VP_")))
            {
                if (t.name == "VP_LampLight")
                {
                    lamps.Add(new Lamp { light = t.GetComponent<HDAdditionalLightData>(), at = t, level = 1f });
                }
                else if (VpLook.Room(t.name, out float dim, out float clear))
                {
                    rooms.Add((t, dim, clear));
                }
                else if (t.name == "VP_Loot")
                {
                    loot.Add(t.position);
                }
                else if (!anchors.ContainsKey(t.name))
                {
                    anchors[t.name] = t;
                }
            }
            FindGlass(all);
            // they die one after the other, from the hospital towards the bridge, once it is dark
            lamps.Sort((a, b) => Flat(a.at.position, Hospital).CompareTo(Flat(b.at.position, Hospital)));
            for (int i = 0; i < lamps.Count; i++)
            {
                lamps[i].off = Mathf.Lerp(VpLook.Night + 0.015f, 0.925f, lamps.Count > 1 ? (float)i / (lamps.Count - 1) : 0f);
                lamps[i].died = DayTime > lamps[i].off + 0.01f;
                lamps[i].level = lamps[i].died ? 0f : 1f;
            }
            foreach (var a in roots.SelectMany(r => r.GetComponentsInChildren<AudioSource>(true)))
            {
                a.outputAudioMixerGroup = ModAudio.MixerGroup;
            }
            foreach (Transform t in At("VP_Audio"))
            {
                clips[t.name] = t.GetComponent<AudioSource>().clip;
            }
            var icon = WarpPipe.HoverIcon();
            foreach (var t in roots.SelectMany(r => r.GetComponentsInChildren<InteractTrigger>(true)))
            {
                t.hoverIcon = t.hoverIcon != null ? t.hoverIcon : icon;
            }
            // the game mixes these two by height, but here the sea is a place, not an altitude
            foreach (var h in roots.SelectMany(r => r.GetComponentsInChildren<HighAndLowAltitudeAudio>(true)))
            {
                h.enabled = false;
                h.HighAudio?.Stop();
                h.LowAudio?.Stop();
            }

            sun = roots.SelectMany(r => r.GetComponentsInChildren<animatedSun>(true)).First();
            sunData = sun.directLight.GetComponent<HDAdditionalLightData>();
            fillData = sun.indirectLight.GetComponent<HDAdditionalLightData>();
            main = At("VP_VolumeMain").GetComponent<Volume>();
            ambient = At("VP_VolumeAmbient").GetComponent<Volume>();
            main.profile.TryGet(out mainFog);
            main.profile.TryGet(out grade);
            ambient.profile.TryGet(out sky);
            fogPass = At("VP_Fog").gameObject;
            var mouth = At("VP_TunnelA").position;
            VpLook.TunnelA = new Vector4(mouth.x, mouth.y, mouth.z, 1f);
            VpLook.TunnelB = At("VP_TunnelB").position;

            wind = Source("vp_amb_fog", true);
            sea = Source("vp_amb_sea", true);
            woods = Source("vp_amb_night", true);
            hum = Source("vp_lamp_hum", true);
            hum.spatialBlend = 1f;
            hum.rolloffMode = AudioRolloffMode.Linear;
            hum.minDistance = 1.5f;
            hum.maxDistance = 13f;
            hum.dopplerLevel = 0f;
            day = Source("vp_day", false);
            dusk = Source("vp_dusk", false);
            night = Source("vp_night", false);
            siren = Source("vp_siren", false);
            insideWet = Source("vp_inside_rain", true);
            insideDry = Source("vp_inside_dry", true);
            siren.transform.position = Hospital + Vector3.up * 30f;
            siren.spatialBlend = 1f;
            siren.rolloffMode = AudioRolloffMode.Linear;
            siren.minDistance = 120f;
            siren.maxDistance = 1750f;
            siren.dopplerLevel = 0f;
            sirenMuffle = siren.gameObject.AddComponent<AudioLowPassFilter>();
            sirenMuffle.cutoffFrequency = 22000f;
            sirenDone = DayTime > VpLook.Turn + 0.02f;

            UpdateLook(true, StartOfRound.Instance != null ? StartOfRound.Instance.middleOfShipNode.position : Vector3.zero);
            Plugin.Log.LogInfo($"Respite: scene ready ({lamps.Count} lamps, {lamps.Count(l => l.glass != null)} with glass, {clips.Count} sounds, {rooms.Count} rooms, {loot.Count} places for loot).");
        }

        private static float Flat(Vector3 a, Vector3 b) => new Vector2(a.x - b.x, a.z - b.z).magnitude;

        /// <summary>The bulb of each street lamp is a slot of the lamp's own mesh, so it can go dark together with the light.</summary>
        private void FindGlass(List<Transform> all)
        {
            foreach (var r in all.Select(t => t.GetComponent<MeshRenderer>()).Where(r => r != null))
            {
                var mats = r.sharedMaterials;
                int slot = System.Array.FindIndex(mats, m => m != null && m.name.StartsWith("LampOn"));
                if (slot < 0)
                {
                    continue;
                }
                var near = lamps.OrderBy(l => Flat(l.at.position, r.transform.position)).FirstOrDefault();
                if (near != null && Flat(near.at.position, r.transform.position) < 2f)
                {
                    near.glass = r;
                    near.slot = slot;
                }
            }
        }

        private AudioSource Source(string clip, bool loop)
        {
            var go = new GameObject("Vp." + clip);
            go.transform.SetParent(transform, false);
            var s = go.AddComponent<AudioSource>();
            s.clip = Clip(clip);
            s.loop = loop;
            s.playOnAwake = false;
            s.spatialBlend = 0f;
            s.volume = 0f;
            s.outputAudioMixerGroup = ModAudio.MixerGroup;
            return s;
        }

        private void OnDestroy()
        {
            CloudHome();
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
            UpdateLook(false, cam);
            main.weight = ambient.weight = inside ? 0f : 1f;
            ambientScale = Mathf.MoveTowards(ambientScale, ship ? 0.22f : 1f, Time.deltaTime * 1.6f);
            if (fogPass.activeSelf == inside)
            {
                fogPass.SetActive(!inside);
            }
            UpdateLoot(sor);
            UpdateLamps();
            UpdateSound(sor, p, cam, inside, ship);
            lastCam = cam;
        }

        /// <summary>Fog along the way, by x: clear field, woods, open coast, valley of the motel, streets.</summary>
        private static readonly Vector2[] Mist =
        {
            new Vector2(-50f, 0f), new Vector2(-113f, 0.38f), new Vector2(-235f, 0.42f), new Vector2(-280f, 0.10f), new Vector2(-370f, 0.10f), new Vector2(-400f, 0.35f),
            new Vector2(-475f, 0.42f), new Vector2(TownX - 66f, 0.48f), new Vector2(TownX - 135f, 1f), new Vector2(-1200f, 1f),
        };

        /// <summary>Host: a few things of value lie in the houses, the motel and the shops, in other places every day.</summary>
        private void UpdateLoot(StartOfRound sor)
        {
            if (lootDone || !sor.shipHasLanded || !Net.IsHost)
            {
                return;
            }
            lootDone = true;
            Items.BackroomsScrap.HostSpawnMoonScrap(loot, Mathf.Clamp(ModConfig.RespiteTownLoot.Value, 0, Mathf.Min(40, loot.Count)), "Respite town", false);
        }

        /// <summary>Is the camera in a room or in the tunnel? The light follows within a second, never at once.</summary>
        private void UpdateRoof(bool force, Vector3 cam)
        {
            bool under = false;
            foreach (var r in rooms)
            {
                var q = r.box.InverseTransformPoint(cam);
                if (Mathf.Abs(q.x) < 0.5f && Mathf.Abs(q.y) < 0.5f && Mathf.Abs(q.z) < 0.5f)
                {
                    under = true;
                    roofDim = r.dim;
                    roofClear = r.clear;
                    break;
                }
            }
            roof = force ? (under ? 1f : 0f) : Mathf.MoveTowards(roof, under ? 1f : 0f, Time.deltaTime * 1.1f);
        }

        /// <summary>How deep in the town this point is (0 field, 1 street): the fog is thickest there.</summary>
        public static float Town(Vector3 c)
        {
            float a = 0f;
            for (int i = 1; i < Mist.Length; i++)
            {
                if (c.x > Mist[i].x || i == Mist.Length - 1)
                {
                    a = Mathf.Lerp(Mist[i].y, Mist[i - 1].y, Mathf.InverseLerp(Mist[i].x, Mist[i - 1].x, c.x));
                    break;
                }
            }
            if (c.x > TownX - 60f)
            {
                return a;
            }
            float open = Mathf.Max(Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(16f, 46f, c.z)), 0.75f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-64f, -86f, c.z)));
            return Mathf.Lerp(a, Mathf.Min(a, 0.36f), open);
        }

        /// <summary>
        /// The game's foggy weather is a cloud of real, lit fog around the player. This scene has its own fog and leaves that kind switched off, so on
        /// such days it goes on, and the light of the hour colours it. The cloud reaches 178 m to each side of the ship; the way to the hospital is four times that,
        /// so it comes along with whoever is outside.
        /// </summary>
        private void GameFog(bool on, Vector3 cam)
        {
            if (on != murky)
            {
                murky = on;
                mainFog.enableVolumetricFog.Override(on);
                mainFog.depthExtent.Override(64f);
                foreach (var dome in At("VP_SkyDome").GetComponentsInChildren<Renderer>(true))
                {
                    dome.enabled = !on; // it is painted over everything behind it, the cloud included
                }
                // so is the water: it gets as much of the moon's own fog as the cloud would put in front of it
                var thick = new MaterialPropertyBlock();
                if (on)
                {
                    thick.SetVector("_VpFogP", new Vector4(0f, 4.6f, 60f, 0f));
                }
                foreach (var r in gameObject.scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Renderer>(true)).Where(r => r.sharedMaterial != null && r.sharedMaterial.shader.name == "Vesper/Water"))
                {
                    r.SetPropertyBlock(on ? thick : null);
                }
            }
            var cloud = on ? TimeOfDay.Instance.foggyWeather : null;
            if (cloud != null)
            {
                if (!cloudKnown)
                {
                    cloudKnown = true;
                    cloudHome = cloud.transform.position;
                }
                if (cam.y > -100f)
                {
                    cloud.transform.position = cam;
                }
            }
        }

        private bool murky, cloudKnown;
        private Vector3 cloudHome;

        /// <summary>The cloud belongs to the game: back to where it stands on every other moon.</summary>
        private void CloudHome()
        {
            if (cloudKnown && TimeOfDay.Instance != null && TimeOfDay.Instance.foggyWeather != null)
            {
                TimeOfDay.Instance.foggyWeather.transform.position = cloudHome;
            }
        }

        private void UpdateLook(bool force, Vector3 cam)
        {
            float t = DayTime, to = Town(cam);
            Eclipsed = TimeOfDay.Instance != null && TimeOfDay.Instance.currentLevelWeather == LevelWeatherType.Eclipsed;
            if (Eclipsed)
            {
                t = Mathf.Max(t, VpLook.Red + 0.25f * t);
            }
            town = force || (cam - lastCam).sqrMagnitude > 900f ? to : Mathf.MoveTowards(town, to, Time.deltaTime * 0.3f);
            var l = VpLook.Eval(t, town);
            bool murk = TimeOfDay.Instance != null && TimeOfDay.Instance.currentLevelWeather == LevelWeatherType.Foggy;
            if (murk)
            {
                VpLook.Murk(ref l);
            }
            GameFog(murk && !(Tune.TryGetValue("vol", out float vol) && vol <= 0f), cam);
            UpdateRoof(force, cam);
            VpLook.Cover(ref l, roofDim, roofClear, roof);
            Adjust(ref l);
            Look = l;
            VpLook.Shaders(l, Time.time);
            if (murk)
            {
                Shader.SetGlobalVector("_VpSun", new Vector4(-1e-5f, 1f, -1e-5f, 0f)); // no side of the sky is brighter: the shader adds 1e-5 to x and z
            }
            sun.directLight.transform.rotation = Quaternion.LookRotation(-l.sun);
            sunData.intensity = l.sunLux;
            sunData.color = l.sunColor;
            fillData.intensity = l.fill;
            // the ambient light is rebuilt only when it really changed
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
            if (grade != null)
            {
                grade.postExposure.value = l.post;
                grade.contrast.value = l.contrast;
                grade.saturation.value = l.sat;
            }
        }

        // ------------------------------------------------------------------ street lamps

        private void UpdateLamps()
        {
            float t = DayTime, level = VpLook.Lamps(Eclipsed ? 1f : t);
            foreach (var l in lamps)
            {
                bool dead = t > l.off;
                if (dead && !l.died)
                {
                    PlayAt("vp_lamp_off", l.at.position, 5f, 55f, 0.8f);
                }
                l.died = dead;
                float to = dead ? 0f : 1f;
                if (l.level != to)
                {
                    // one long sigh, never a flicker
                    l.level = Mathf.MoveTowards(l.level, to, Time.deltaTime / LampFade);
                    if (l.glass != null)
                    {
                        l.glass.GetPropertyBlock(block, l.slot);
                        block.SetColor(Emissive, l.glass.sharedMaterials[l.slot].GetColor(Emissive) * (l.level * l.level));
                        l.glass.SetPropertyBlock(block, l.slot);
                    }
                }
                l.light.lightDimmer = level * l.level * l.level;
                bool on = l.level > 0.003f;
                if (l.at.gameObject.activeSelf != on)
                {
                    l.at.gameObject.SetActive(on);
                }
            }
        }

        // ------------------------------------------------------------------ sound

        private void UpdateSound(StartOfRound sor, GameNetcodeStuff.PlayerControllerB p, Vector3 cam, bool inside, bool ship)
        {
            float amb = ModConfig.RespiteAmbienceVolume.Value, k = inside ? 0f : ship ? 0.3f : 1f, t = DayTime, dt = Time.deltaTime;
            float dark = Look.phase.z, coast = Mathf.InverseLerp(95f, 8f, Mathf.Max(0f, cam.z + 74f)) * Mathf.InverseLerp(TownX - 10f, TownX - 80f, cam.x);
            // on the coast road the sea lies right below the rail
            coast = Mathf.Max(coast, Mathf.InverseLerp(70f, 12f, Mathf.Max(0f, cam.z + 60f)) * Mathf.InverseLerp(-215f, -275f, cam.x) * Mathf.InverseLerp(-440f, -384f, cam.x)) * Mathf.Lerp(1f, 0.45f, roof);
            float trees = 1f - Mathf.InverseLerp(TownX - 40f, TownX - 105f, cam.x);
            Fade(wind, k * amb * 0.42f * (1f - 0.35f * dark));
            Fade(sea, k * amb * 0.75f * coast);
            Fade(woods, k * amb * 0.8f * dark * Mathf.Lerp(0.45f, 1f, trees));
            var lit = lamps.Where(l => l.level > 0.5f && l.glass != null).OrderBy(l => (l.at.position - cam).sqrMagnitude).FirstOrDefault();
            if (lit != null)
            {
                hum.transform.position = lit.at.position;
            }
            Fade(hum, lit != null ? k * amb * 0.22f * VpLook.Lamps(t) : 0f);

            // inside the hospital: one air while it rains outside, another while it does not
            float deep = inside && !p.isPlayerDead && !World.BackroomsManager.IsIn(cam) ? amb * 0.85f : 0f;
            Fade(insideWet, VpWeather.Wet ? deep : 0f, 0.35f);
            Fade(insideDry, VpWeather.Wet ? 0f : deep, 0.35f);

            // the siren: once, when the sky turns; indoors only a trace of it comes through the walls
            if (!sirenDone && t >= VpLook.Turn)
            {
                sirenDone = true;
                siren.Play();
                Plugin.Log.LogInfo($"Respite: siren at {t:0.000}.");
            }
            siren.volume = Mathf.Clamp01(amb * 1.35f) * (inside ? 0.30f : ship ? 0.7f : 1f);
            siren.spatialBlend = inside ? 0f : 1f;
            sirenMuffle.cutoffFrequency = inside ? 420f : ship ? 2600f : 22000f;

            if (sor.shipHasLanded && !inside && !p.isPlayerDead)
            {
                hornWait -= dt;
                if (hornWait <= 0f)
                {
                    hornWait = Random.Range(80f, 170f);
                    if (dark < 0.5f)
                    {
                        PlayAt("vp_horn", (cam.x > TownX + 60f ? Cove : Sea) + Vector3.right * Random.Range(-60f, 60f), 90f, 520f, 0.75f);
                    }
                }
                // something keeps pace among the trees; only this player hears it
                if (dark > 0.5f && !ship && trees > 0.5f)
                {
                    stepWait -= dt;
                    if (stepWait <= 0f)
                    {
                        stepWait = Random.Range(22f, 55f);
                        var back = -p.transform.forward + p.transform.right * Random.Range(-1.1f, 1.1f);
                        PlayAt(Random.value < 0.5f ? "vp_steps" : Random.value < 0.5f ? "vp_twig" : "vp_twig2", p.transform.position + back.normalized * Random.Range(13f, 20f), 4f, 38f, 0.75f);
                    }
                }
            }
            UpdateMusic(sor, k, t);
        }

        private void UpdateMusic(StartOfRound sor, float k, float t)
        {
            float vol = ModConfig.RespiteMusicVolume.Value * ModAudio.MapMusicVolume * 0.5f;
            var track = t > VpLook.Night - 0.01f ? night : t > VpLook.Turn || Eclipsed ? dusk : day;
            // the music gives way to the siren
            bool want = k > 0.2f && vol > 0f && !siren.isPlaying;
            if (musicWait > 0f)
            {
                if (want && sor.shipHasLanded)
                {
                    musicWait -= Time.deltaTime;
                }
                if (musicWait <= 0f)
                {
                    track.time = 0f;
                    track.volume = 0f;
                    track.Play();
                }
            }
            else if (!track.isPlaying)
            {
                musicWait = track == day ? Random.Range(40f, 90f) : day.isPlaying || dusk.isPlaying || night.isPlaying ? 5f : Random.Range(20f, 45f);
            }
            foreach (var s in new[] { day, dusk, night })
            {
                bool on = s == track;
                s.volume = Mathf.MoveTowards(s.volume, on && want ? vol * k : 0f, Time.deltaTime * vol / (on ? 4f : 6f));
                if (!on && s.isPlaying && s.volume <= 0.001f)
                {
                    s.Stop();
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

        /// <summary>A loose sound at a point of the world.</summary>
        public AudioSource PlayAt(string clip, Vector3 at, float min, float max, float volume)
        {
            var c = Clip(clip);
            if (c == null)
            {
                return null;
            }
            var go = new GameObject("Vp." + clip);
            SceneManager.MoveGameObjectToScene(go, gameObject.scene);
            go.transform.position = at;
            var s = ModAudio.AddSource(go, min, max);
            s.clip = c;
            s.volume = volume * Mathf.Clamp01(ModConfig.RespiteAmbienceVolume.Value * 1.4f);
            s.Play();
            Destroy(go, c.length + 0.5f);
            return s;
        }

        // ------------------------------------------------------------------ tests

        /// <summary>Tests only: values that replace the look's while it is being tuned inside the game (command "tune").</summary>
        public static readonly Dictionary<string, float> Tune = new Dictionary<string, float>();

        private static void Adjust(ref VpLook.Look l)
        {
            if (Tune.Count == 0)
            {
                return;
            }
            float G(string k, float v) => Tune.TryGetValue(k, out float x) ? x : v;
            l.fog *= G("fog", 1f);
            l.fog.r *= G("fr", 1f);
            l.fog.g *= G("fg", 1f);
            l.fog.b *= G("fb", 1f);
            l.sunLux *= G("sun", 1f);
            l.fill *= G("fill", 1f);
            l.top *= G("sky", 1f);
            l.mid *= G("sky", 1f);
            l.low *= G("sky", 1f);
            l.phase.w *= G("dome", 1f);
            l.fogStart *= G("start", 1f);
            l.fogRange *= G("range", 1f);
            l.fogCut = G("cut", l.fogCut);
            l.fogBanks = G("banks", l.fogBanks);
            l.post = G("post", l.post);
            l.contrast = G("contrast", l.contrast);
            l.sat = G("sat", l.sat);
        }

        public string DebugState() => $"town {town:0.00} phase {Look.phase} fog {Look.fogStart:0}+{Look.fogRange:0} lamps lit {lamps.Count(l => l.level > 0.5f)}/{lamps.Count} glass {lamps.Count(l => l.glass != null)} fog pass {fogPass.activeSelf} eclipse {Eclipsed}";

        public string DebugAudio() => $"wind {wind.volume:0.00} sea {sea.volume:0.00} woods {woods.volume:0.00} hum {hum.volume:0.00} inside rain {insideWet.isPlaying}/{insideWet.volume:0.00}/{insideWet.time:0} dry {insideDry.isPlaying}/{insideDry.volume:0.00}/{insideDry.time:0} siren {siren.isPlaying}/{siren.volume:0.00} done {sirenDone} | day {day.isPlaying}/{day.volume:0.00}/{day.time:0} dusk {dusk.isPlaying}/{dusk.volume:0.00}/{dusk.time:0} night {night.isPlaying}/{night.volume:0.00}/{night.time:0} wait {musicWait:0} | missing {string.Join(",", new[] { wind, sea, woods, hum, day, dusk, night, siren }.Where(s => s.clip == null).Select(s => s.name))}";
    }
}

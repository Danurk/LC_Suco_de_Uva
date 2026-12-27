using System.Collections.Generic;
using System.Linq;
using BowserMod.Assets;
using BowserMod.Halcyon;
using GameNetcodeStuff;
using HarmonyLib;
using UnityEngine;
using Unity.AI.Navigation;
using UnityEngine.AI;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.SceneManagement;

namespace BowserMod.Pyre
{
    /// <summary>
    /// The lava moon while its scene is loaded: light, ash, sounds and the lava that rises through the afternoon and covers the low road.
    /// All of it follows the game's clock, which is the same for everyone, so nothing here goes over the network: each copy burns its own player.
    /// </summary>
    internal class PyMoon : MonoBehaviour
    {
        /// <summary>The lowest stretch of the low road; monsters stop using it a little before the lava reaches it.</summary>
        private const float RoadBed = -12.6f; // the lowest stretch of the low road

        public static PyMoon Instance { get; private set; }

        public PyLook.Look Look { get; private set; }

        /// <summary>What today's weather does to the lava.</summary>
        public static PyLook.Day Today
        {
            get
            {
                switch (TimeOfDay.Instance != null ? TimeOfDay.Instance.currentLevelWeather : LevelWeatherType.None)
                {
                    case LevelWeatherType.Eclipsed: return PyLook.Day.Eclipse;
                    case LevelWeatherType.Rainy:
                    case LevelWeatherType.Flooded: return PyLook.Day.Rain;
                    case LevelWeatherType.Stormy: return PyLook.Day.Storm;
                    case LevelWeatherType.Foggy: return PyLook.Day.Steam;
                    default: return PyLook.Day.Ash;
                }
            }
        }

        /// <summary>Height of the lava right now.</summary>
        public static float Level => Instance != null ? Instance.Look.lava : -999f;

        private readonly Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>();
        private readonly Dictionary<string, Transform> anchors = new Dictionary<string, Transform>();
        private readonly List<Vector3> loot = new List<Vector3>();
        private readonly List<NavMeshObstacle> flood = new List<NavMeshObstacle>();
        private readonly List<GameObject> onlyOutside = new List<GameObject>();
        private Volume main, ambient;
        private Fog mainFog;
        private ColorAdjustments grade;
        private GradientSky sky;
        private animatedSun sun;
        private HDAdditionalLightData sunData, fillData;
        private GameObject fogPass;
        private Transform lava;
        private Texture2D map;
        private AudioSource wind, boil, night, musicDay, musicRise, musicGlass, musicSteam, musicGlassLate, musicSteamLate;
        private World.MoonMusic music;
        private float floodCheck, ambientScale = 1f, ambientLeft, burnWait, popWait = 3f, rumbleWait, crackWait = 40f, carWait, near;
        private bool lootDone, flooded, warned, told, doorShut;
        private PyLook.Day day = PyLook.Day.Ash;
        private float soak, soakWait, landed;
        private GameObject deepWater;
        private bool cameraUnder;
        private Vector4 lastSky;

        public static float DayTime => Vesper.VpMoon.DayTime;

        public static void Create(Scene scene)
        {
            var go = new GameObject("BowserMod.Pyre");
            SceneManager.MoveGameObjectToScene(go, scene);
            try
            {
                go.AddComponent<PyMoon>().Setup(scene);
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogError("Pyre: setup failed: " + e);
            }
        }

        public Transform At(string name) => anchors.TryGetValue(name, out var t) ? t : transform;

        // ------------------------------------------------------------------ setup

        private void Setup(Scene scene)
        {
            Instance = this;
            var roots = scene.GetRootGameObjects();
            foreach (var t in roots.SelectMany(r => r.GetComponentsInChildren<Transform>(true)).Where(t => t.name.StartsWith("PY_")))
            {
                switch (t.name)
                {
                    case "PY_Loot":
                        loot.Add(t.position);
                        break;
                    case "PY_Flood":
                    case "PY_Dip": // only an eclipse gets that high
                        var o = t.gameObject.AddComponent<NavMeshObstacle>();
                        o.shape = NavMeshObstacleShape.Box;
                        o.size = t.name == "PY_Dip" ? new Vector3(5.2f, 1.2f, 5.2f) : new Vector3(7.6f, 3f, 7.6f);
                        o.carving = true;
                        o.enabled = false;
                        flood.Add(o);
                        break;
                    default:
                        if (!anchors.ContainsKey(t.name))
                        {
                            anchors[t.name] = t;
                        }
                        break;
                }
            }
            foreach (var a in roots.SelectMany(r => r.GetComponentsInChildren<AudioSource>(true)))
            {
                a.outputAudioMixerGroup = ModAudio.MixerGroup;
            }
            foreach (Transform t in At("PY_Audio"))
            {
                clips[t.name] = t.GetComponent<AudioSource>().clip;
            }
            var icon = World.WarpPipe.HoverIcon();
            foreach (var t in roots.SelectMany(r => r.GetComponentsInChildren<InteractTrigger>(true)))
            {
                t.hoverIcon = t.hoverIcon != null ? t.hoverIcon : icon;
            }
            // the game mixes these two by height; here the lava is a place
            foreach (var h in roots.SelectMany(r => r.GetComponentsInChildren<HighAndLowAltitudeAudio>(true)))
            {
                h.enabled = false;
                h.HighAudio?.Stop();
                h.LowAudio?.Stop();
            }
            sun = roots.SelectMany(r => r.GetComponentsInChildren<animatedSun>(true)).First();
            sunData = sun.directLight.GetComponent<HDAdditionalLightData>();
            fillData = sun.indirectLight.GetComponent<HDAdditionalLightData>();
            main = At("PY_VolumeMain").GetComponent<Volume>();
            ambient = At("PY_VolumeAmbient").GetComponent<Volume>();
            main.profile.TryGet(out mainFog);
            main.profile.TryGet(out grade);
            ambient.profile.TryGet(out sky);
            fogPass = At("PY_Fog").gameObject;
            lava = At("PY_Lava");
            map = lava.GetComponent<Renderer>().sharedMaterial.GetTexture("_PyMap") as Texture2D;
            onlyOutside.AddRange(new[] { "PY_SkyDome", "PY_Lava", "PY_Embers", "PY_Ash" }.Select(n => At(n).gameObject));
            wind = Source("py_amb_wind");
            boil = Source("py_amb_lava");
            night = Source("py_amb_night");
            musicDay = Source("py_music_day");
            musicRise = Source("py_music_rise");
            musicGlass = Source("py_music_glass");
            musicSteam = Source("py_music_steam");
            musicGlassLate = Source("py_music_glass_late");
            musicSteamLate = Source("py_music_steam_late");
            music = new World.MoonMusic(musicDay, musicRise, musicGlass, musicSteam, musicGlassLate, musicSteamLate);
            Fire(At("PY_Channel").position + Vector3.up, 13f, 46f, 0.8f);
            Fire(At("PY_Fire").position + At("PY_Fire").forward * 14f, 11f, 34f, 0.6f);
            PyChoir.Create(this, anchors.TryGetValue("PY_Choir", out var choir) ? choir : null, anchors.TryGetValue("PY_ChoirSoot", out var soot) ? soot : null);
            Dress(Today);
            warned = day == PyLook.Day.Ash && DayTime > PyLook.Rise + 0.02f;
            UpdateLook(true);
            Plugin.Log.LogInfo($"Pyre: scene ready ({clips.Count} sounds, {loot.Count} places for loot, {flood.Count} flood points, map {(map != null && map.isReadable)}).");
        }

        /// <summary>
        /// Rain makes black glass of the lava: people and monsters walk on it, and frozen tongues lead back up. Fog makes hot springs of the pits.
        /// Every copy does this by itself from the day's weather, which the game shares.
        /// </summary>
        private void Dress(PyLook.Day now)
        {
            day = now;
            bool glass = PyLook.Glass(now), steam = now == PyLook.Day.Steam;
            foreach (var (name, on) in new[] { ("PY_Pools", glass || steam), ("PY_Glass", glass), ("PY_Bath", steam), ("PY_Steam", glass || steam) })
            {
                if (anchors.TryGetValue(name, out var t))
                {
                    t.gameObject.SetActive(on);
                }
                else
                {
                    Plugin.Log.LogWarning($"Pyre: {name} is missing in the scene.");
                }
            }
            DeepWater(steam);
            if (anchors.TryGetValue("PY_GlassNav", out var nav) && nav.TryGetComponent<NavMeshSurface>(out var wet))
            {
                var dry = GameObject.FindGameObjectWithTag("OutsideLevelNavMesh")?.GetComponent<NavMeshSurface>();
                if (dry != null && wet.enabled != glass)
                {
                    wet.enabled = glass;
                    dry.enabled = !glass;
                    World.BigShip.GroundChanged();
                }
            }
            Plugin.Log.LogInfo($"Pyre: the lava's day is {now} (weather {TimeOfDay.Instance?.currentLevelWeather}), it gets up to {PyLook.Top(now):0.0}.");
        }

        /// <summary>On days of hot springs the river is water, not lava: one splashes in, sinks slowly with the game's own look of being under water, and is boiled.</summary>
        private void DeepWater(bool on)
        {
            if (on && deepWater == null)
            {
                deepWater = new GameObject("PyDeepWater") { layer = 13 };
                deepWater.transform.SetParent(transform, false);
                deepWater.transform.position = new Vector3(100f, (PyLook.Low - 45f) * 0.5f, -10f);
                var box = deepWater.AddComponent<BoxCollider>();
                box.isTrigger = true;
                box.size = new Vector3(860f, PyLook.Low + 45f, 700f);
                var q = deepWater.AddComponent<QuicksandTrigger>();
                q.isWater = true;
                q.isInsideWater = false;
                q.audioClipIndex = 1;
                q.movementHinderance = 1.6f;
                var rb = deepWater.AddComponent<Rigidbody>();
                rb.isKinematic = true;
                rb.useGravity = false;
            }
            if (deepWater != null && deepWater.activeSelf != on)
            {
                var me = World.PlayerWarp.Local;
                if (!on && me != null)
                {
                    deepWater.GetComponent<QuicksandTrigger>().StopSinkingLocalPlayer(me);
                }
                deepWater.SetActive(on);
            }
        }

        private AudioSource Source(string clip)
        {
            var go = new GameObject("Py." + clip);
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

        private void Fire(Vector3 at, float min, float max, float volume, float pitch = 1f)
        {
            if (!clips.TryGetValue("py_fire", out var c))
            {
                return;
            }
            var go = new GameObject("Py.fire");
            go.transform.SetParent(transform, false);
            go.transform.position = at;
            var s = ModAudio.AddSource(go, min, max);
            s.clip = c;
            s.loop = true;
            s.volume = volume * ModConfig.PyreAmbienceVolume.Value;
            s.Play();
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
            cameraUnder = !inside && day == PyLook.Day.Steam && cam.y < PyLook.Low - 0.05f;
            if (Today != day)
            {
                Dress(Today);
            }
            UpdateLook(false);
            main.weight = ambient.weight = inside ? 0f : 1f;
            ambientScale = Mathf.MoveTowards(ambientScale, ship ? 0.4f : 1f, Time.deltaTime * 1.6f);
            if (fogPass.activeSelf == inside)
            {
                fogPass.SetActive(!inside);
                foreach (var g in onlyOutside)
                {
                    // the sky and the sheet of lava would shine through a hair between two walls of the facility
                    g.GetComponent<Renderer>().forceRenderingOff = inside;
                }
            }
            if (!lootDone && sor.shipHasLanded && Net.IsHost)
            {
                lootDone = true;
                Items.BackroomsScrap.HostSpawnMoonScrap(loot, Mathf.Clamp(ModConfig.PyreOutsideLoot.Value, 0, Mathf.Min(30, loot.Count)), "Pyre", false);
            }
            Flood();
            FireExit();
            Burn(sor);
            Bathe();
            UpdateSound(sor, p, cam, inside, ship);
        }

        private void UpdateLook(bool force)
        {
            var l = PyLook.Eval(DayTime, day);
            float high = l.lava = PyLook.Lava(ModConfig.PyreRisingLava.Value ? DayTime : 0f, day);
            Look = l;
            if (cameraUnder)
            {
                l.fog = new Color(0.045f, 0.190f, 0.205f) * (0.35f + 0.65f * l.phase.x);
                l.fogStart = 0.5f;
                l.fogRange = 9f;
            }
            PyLook.Shaders(l, Time.time);
            lava.localPosition = new Vector3(lava.localPosition.x, high, lava.localPosition.z);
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

        // ------------------------------------------------------------------ the lava

        /// <summary>How much lava lies around a spot of the map (r 1.2 m, g 5 m, b 12 m, a 28 m).</summary>
        private Color Around(Vector3 p)
        {
            float u = (p.x - PyLook.MapX) / PyLook.MapW, v = (p.z - PyLook.MapZ) / PyLook.MapH;
            return map == null || !map.isReadable || u < 0f || u > 1f || v < 0f || v > 1f ? Color.clear : map.GetPixelBilinear(u, v);
        }

        /// <summary>Ground under lava closes for monsters, spot by spot, and the places they wander to move to the nearest dry one.</summary>
        private void Flood()
        {
            if ((floodCheck -= Time.deltaTime) > 0f)
            {
                return;
            }
            floodCheck = 1f;
            foreach (var o in flood)
            {
                bool wet = Look.lava > o.transform.position.y - 0.35f;
                if (o.enabled != wet)
                {
                    o.enabled = wet;
                }
            }
            var nodes = RoundManager.Instance != null && RoundManager.Instance.outsideAINodes != null ? RoundManager.Instance.outsideAINodes.Where(n => n != null).ToList() : new List<GameObject>();
            for (int i = 0; i < nodes.Count; i++)
            {
                var n = nodes[i].transform;
                if (n.position.y - 0.6f > Look.lava + (day == PyLook.Day.Eclipse ? 0.1f : 0.3f))
                {
                    continue;
                }
                var dry = nodes.Where(d => d.transform.position.y - 0.6f > Mathf.Max(Look.lava, PyLook.Top(day)) + (day == PyLook.Day.Eclipse ? 0.15f : 0.5f)).OrderBy(d => (d.transform.position - n.position).sqrMagnitude).Skip(i % 3).FirstOrDefault();
                if (dry != null)
                {
                    n.position = dry.transform.position + Quaternion.Euler(0f, 97f * i, 0f) * Vector3.forward * 1.5f;
                }
            }
            bool now = Look.lava > RoadBed - 0.35f;
            if (now != flooded)
            {
                flooded = now;
                Plugin.Log.LogInfo($"Pyre: low road {(now ? "under lava" : "open")} at {DayTime:0.000}.");
            }
        }

        /// <summary>On an eclipsed evening the lava stands in front of the fire exit: nobody may walk out into it.</summary>
        private void FireExit()
        {
            if ((doorCheck -= Time.deltaTime) > 0f)
            {
                return;
            }
            doorCheck = 1f;
            bool shut = Look.lava > At("PY_Fire").position.y - 0.3f;
            if (shut == doorShut)
            {
                return;
            }
            doorShut = shut;
            foreach (var e in FindObjectsOfType<EntranceTeleport>().Where(e => e.entranceId != 0))
            {
                var t = e.GetComponent<InteractTrigger>();
                if (t != null)
                {
                    t.interactable = !shut;
                    t.disabledHoverTip = shut ? "[Red hot. There is lava behind it]" : "";
                }
            }
            Plugin.Log.LogInfo($"Pyre: fire exit {(shut ? "shut by the lava" : "open")} at {DayTime:0.000}.");
            var p = GameNetworkManager.Instance != null ? GameNetworkManager.Instance.localPlayerController : null;
            if (shut && p != null && !p.isPlayerDead)
            {
                World.Hints.Tip("Seismic warning", "The fire exit is under lava. Only the main entrance is left.", true);
            }
        }

        private float doorCheck;
        private const float HotAfter = 25f; // seconds one can stay in a spring

        /// <summary>Hot springs: good for whoever sits in one for a moment, too hot for whoever stays.</summary>
        private void Bathe()
        {
            if ((soakWait -= Time.deltaTime) > 0f)
            {
                return;
            }
            soakWait = 1f;
            var p = GameNetworkManager.Instance != null ? GameNetworkManager.Instance.localPlayerController : null;
            bool wet = day == PyLook.Day.Steam && p != null && p.isPlayerControlled && !p.isPlayerDead && !p.isInsideFactory
                && Physics.Raycast(p.transform.position + Vector3.up * 0.5f, Vector3.down, out var hit, 0.9f, 1 << 8, QueryTriggerInteraction.Ignore) && hit.collider.name == "BathFloor"
                && hit.point.y < hit.collider.bounds.min.y + 0.5f; // on the shore one stands dry
            if (!wet)
            {
                soak = Mathf.Max(0f, soak - 2f);
                return;
            }
            soak += 1f;
            int heal = Mathf.Clamp(ModConfig.PyreSpringHealing.Value, 0, 20);
            if (soak <= HotAfter)
            {
                if (heal > 0 && p.health < 100)
                {
                    p.health = Mathf.Min(100, p.health + heal);
                    if (p.criticallyInjured && p.health >= 20)
                    {
                        p.MakeCriticallyInjured(false);
                    }
                    HUDManager.Instance.UpdateHealthUI(p.health, false);
                }
                if (soak == HotAfter - 5f)
                {
                    World.Hints.Tip("Hot spring", "It is getting too hot in here.", true);
                }
                return;
            }
            PlayAt("py_burn", p.transform.position, 4f, 24f, 0.35f);
            p.DamagePlayer(5, true, true, CauseOfDeath.Burning);
        }

        private void Burn(StartOfRound sor)
        {
            burnWait -= Time.deltaTime;
            var p = GameNetworkManager.Instance != null ? GameNetworkManager.Instance.localPlayerController : null;
            if (p != null && p.isPlayerControlled && !p.isPlayerDead && !p.isInsideFactory && !p.isInHangarShipRoom && sor.shipHasLanded)
            {
                float feet = p.transform.position.y;
                bool glass = PyLook.Glass(day), warm = glass && feet < Look.lava + 0.6f && p.transform.position.x > PyLook.SeaWarm;
                if (day == PyLook.Day.Steam && feet > -60f && feet < Look.lava - 0.15f)
                {
                    // boiling water, not lava: it holds the body and takes a moment
                    if (p.fallValue < -3f)
                    {
                        p.fallValue = p.fallValueUncapped = Mathf.MoveTowards(p.fallValue, -2.6f, Time.deltaTime * 130f);
                    }
                    if (burnWait <= 0f)
                    {
                        burnWait = 0.5f;
                        PlayAt("py_burn", p.transform.position, 6f, 40f, 0.7f);
                        p.DamagePlayer(34, true, true, CauseOfDeath.Burning);
                    }
                }
                else if (feet > -60f && (glass ? warm && p.transform.position.x > PyLook.SeaBurns : feet < Look.lava - 0.15f))
                {
                    // somebody who cannot die (test mode) would burn, loudly, in every frame
                    if (burnWait <= 0f)
                    {
                        burnWait = 0.5f;
                        PlayAt("py_burn", p.transform.position, 6f, 50f, 1f);
                        Plugin.Log.LogInfo($"Pyre: the lava took the player at {p.transform.position}.");
                        p.KillPlayer(Vector3.zero, false, CauseOfDeath.Burning);
                    }
                }
                else if (burnWait <= 0f && ((feet > -60f && (glass ? warm : feet < Look.lava + 0.06f)) || (!glass && day != PyLook.Day.Steam && InChannel(p.transform.position))))
                {
                    burnWait = 0.5f;
                    PlayAt("py_burn", p.transform.position, 4f, 30f, 0.7f);
                    p.DamagePlayer(Mathf.Clamp(ModConfig.PyreBurnDamage.Value, 0, 100), true, true, CauseOfDeath.Burning);
                }
            }
            carWait -= Time.deltaTime;
            if (carWait <= 0f)
            {
                carWait = 1f;
                foreach (var car in FindObjectsOfType<VehicleController>())
                {
                    if (car.IsOwner && !car.carDestroyed && !car.magnetedToShip && !PyLook.Glass(day) && car.transform.position.y < Look.lava && car.transform.position.y > -60f)
                    {
                        AccessTools.Method(typeof(VehicleController), "DealPermanentDamage").Invoke(car, new object[] { 100, car.transform.position });
                    }
                }
            }
        }

        /// <summary>The ring of fire around the square, open at the viaduct, the fortress and the wooden stair.</summary>
        private bool InChannel(Vector3 p)
        {
            var d = p - At("PY_Channel").position;
            float r = new Vector2(d.x, d.z).magnitude, a = Mathf.Atan2(d.z, d.x) * Mathf.Rad2Deg;
            return d.y > -1f && d.y < 0.42f && r > 14.8f && r < 16.5f && Mathf.Abs(Mathf.DeltaAngle(a, 0f)) > 16f && Mathf.Abs(Mathf.DeltaAngle(a, 180f)) > 16f && Mathf.Abs(Mathf.DeltaAngle(a, -86f)) > 11f;
        }

        // ------------------------------------------------------------------ sound

        private void UpdateSound(StartOfRound sor, PlayerControllerB p, Vector3 cam, bool inside, bool ship)
        {
            float amb = ModConfig.PyreAmbienceVolume.Value, k = inside ? 0f : ship ? 0.3f : 1f, t = DayTime, dt = Time.deltaTime, dark = Look.phase.y * 0.5f + Look.phase.z;
            var c = Around(cam);
            near = Mathf.Clamp01(Mathf.Max(c.g * 1.4f, Mathf.Max(c.b * 1.6f, c.a * 1.5f))) * Mathf.Exp(-Mathf.Max(0f, cam.y - Look.lava) / 26f);
            Fade(wind, k * amb * 0.6f * (1f - 0.4f * near) * (1f - 0.3f * dark));
            // glass is silent; hot water bubbles higher and softer than lava
            boil.pitch = day == PyLook.Day.Steam ? 1.35f : 1f;
            Fade(boil, k * amb * near * (PyLook.Glass(day) ? 0.06f : day == PyLook.Day.Steam ? 0.7f : 1.15f));
            Fade(night, k * amb * 0.75f * Look.phase.z);
            bool rises = ModConfig.PyreRisingLava.Value && (day == PyLook.Day.Ash || day == PyLook.Day.Eclipse);
            float full = day == PyLook.Day.Eclipse ? PyLook.EarlyFull : PyLook.Full;
            // the theme by day, colder over glass and at ease among the springs, both with an evening of their own; from the warning on the hard one, until the
            // lava stands still. Then the night is left alone.
            bool late = Look.phase.x <= 0.5f;
            var own = PyLook.Glass(day) ? (late ? musicGlassLate : musicGlass) : day == PyLook.Day.Steam ? (late ? musicSteamLate : musicSteam) : late ? null : musicDay;
            var tune = t >= full || PyChoir.Sings(cam) ? null : rises && warned ? musicRise : own;
            float level = tune == musicRise ? 0.64f : tune == musicDay ? 0.56f : tune == musicGlass || tune == musicSteam ? 0.53f : 0.58f;
            music.Tick(tune, ModConfig.PyreMusicVolume.Value * ModAudio.MapMusicVolume * level, inside ? 0f : ship ? 0.35f : 1f, tune == musicRise ? 50f : 75f, tune == musicRise ? 100f : 150f);
            if (!sor.shipHasLanded)
            {
                return;
            }
            if (!told && (landed += dt) > 7f)
            {
                told = true;
                if (!p.isPlayerDead && t < 0.35f && PyLook.Glass(day))
                {
                    World.Hints.Tip("Rain", "The lava has cooled to black glass. It carries you, except far out at sea.");
                }
                else if (!p.isPlayerDead && t < 0.35f && day == PyLook.Day.Steam)
                {
                    World.Hints.Tip("Hot springs", "The pits are full of water. A short bath heals, a long one burns.");
                }
            }
            if (!warned && rises && t >= (day == PyLook.Day.Eclipse ? PyLook.EarlyRise : PyLook.Rise) && (day != PyLook.Day.Eclipse || landed > 9f))
            {
                warned = true;
                rumbleWait = Random.Range(45f, 70f);
                PlayAt("py_rumble", cam + new Vector3(-60f, 0f, 30f), 90f, 600f, inside ? 0.45f : 1f);
                if (!p.isPlayerDead)
                {
                    HUDManager.Instance.ShakeCamera(ScreenShakeType.Small);
                    World.Hints.Tip("Seismic warning", day == PyLook.Day.Eclipse ? "The lava is already rising. By night it stands just below the ship." : "The lava is rising. The low road goes first, and it will not stop there.", true);
                }
                Plugin.Log.LogInfo($"Pyre: the lava begins to rise at {t:0.000}.");
            }
            if (inside || ship || p.isPlayerDead)
            {
                return;
            }
            rumbleWait -= dt;
            if (warned && rises && t < full && rumbleWait <= 0f)
            {
                rumbleWait = Random.Range(55f, 95f);
                PlayAt("py_rumble", cam + new Vector3(-60f, 0f, 30f), 80f, 600f, 0.6f);
            }
            crackWait -= dt;
            if (crackWait <= 0f)
            {
                crackWait = PyLook.Glass(day) ? Random.Range(12f, 34f) : Random.Range(30f, 80f);
                PlayAt("py_crack", cam + new Vector3(Random.Range(-26f, 26f), Random.Range(0f, 9f), Random.Range(-22f, 22f)), 7f, 70f, 0.5f);
            }
            // bubbles burst somewhere on the lava close by
            popWait -= dt;
            if (popWait <= 0f && !PyLook.Glass(day))
            {
                popWait = Random.Range(1.2f, 4.5f);
                for (int i = 0; i < 6; i++)
                {
                    var q = cam + new Vector3(Random.Range(-24f, 24f), 0f, Random.Range(-24f, 24f));
                    q.y = Look.lava;
                    if (Around(q).r > 0.6f)
                    {
                        PlayAt("py_pop" + Random.Range(1, 4), q, 7f, 48f, day == PyLook.Day.Steam ? 0.45f : 0.8f, Random.Range(0.82f, 1.08f) * (day == PyLook.Day.Steam ? 1.5f : 1f));
                        break;
                    }
                }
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

        /// <summary>A source of its own on something that moves.</summary>
        public AudioSource Voice(string clip, Transform on, float min, float max)
        {
            var go = new GameObject("Py." + clip);
            go.transform.SetParent(on, false);
            var s = ModAudio.AddSource(go, min, max);
            s.clip = clips.TryGetValue(clip, out var c) ? c : null;
            return s;
        }

        public void PlayAt(string clip, Vector3 at, float min, float max, float volume, float pitch = 1f)
        {
            if (!clips.TryGetValue(clip, out var c))
            {
                return;
            }
            var go = new GameObject("Py." + clip);
            SceneManager.MoveGameObjectToScene(go, gameObject.scene);
            go.transform.position = at;
            var s = ModAudio.AddSource(go, min, max);
            s.clip = c;
            s.pitch = pitch;
            s.volume = volume * Mathf.Clamp01(ModConfig.PyreAmbienceVolume.Value * 1.4f);
            s.Play();
            Destroy(go, c.length / pitch + 0.5f);
        }

        /// <summary>For tests: do monsters still find the low road and the wooden stair, and do all their places stand above the lava?</summary>
        public string DebugRoads()
        {
            string Way(Vector3 a, Vector3 b)
            {
                var path = new NavMeshPath();
                if (!NavMesh.SamplePosition(a, out var u, 4f, -1) || !NavMesh.SamplePosition(b, out var v, 4f, -1))
                {
                    return "off";
                }
                NavMesh.CalculatePath(u.position, v.position, -1, path);
                float far = 0f, low = 99f;
                for (int i = 1; i < path.corners.Length; i++)
                {
                    far += Vector3.Distance(path.corners[i - 1], path.corners[i]);
                    low = Mathf.Min(low, path.corners[i].y);
                }
                return $"{path.status} {far:0} m lowest {low:0.0}";
            }
            var hollow = At("PY_Fire").position + At("PY_Fire").forward * 14f;
            var nodes = RoundManager.Instance.outsideAINodes.Where(n => n != null).ToList();
            return $"roads: ship to first hollow {Way(new Vector3(-28f, -2.4f, -19f), new Vector3(-58f, -9.6f, -43f))} | first hollow to hollow {Way(new Vector3(-58f, -9.6f, -43f), hollow)} | hollow to square {Way(hollow, At("PY_Channel").position)} | places {nodes.Count}, under lava {nodes.Count(n => n.transform.position.y < Look.lava)}";
        }

        public string DebugState() => $"{music.Debug()} | day {day} (glass {At("PY_Glass").gameObject.activeSelf}, bath {At("PY_Bath").gameObject.activeSelf}, fire exit shut {doorShut}, soak {soak:0}) phase {Look.phase} lava {Look.lava:0.00} flooded {flooded} pass {fogPass.activeSelf} near {near:0.00} | wind {wind.volume:0.00} boil {boil.volume:0.00} night {night.volume:0.00} warned {warned} loot {loot.Count}";
    }
}

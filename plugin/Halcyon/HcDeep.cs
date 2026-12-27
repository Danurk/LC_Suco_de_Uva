using System.Collections;
using System.Collections.Generic;
using System.Linq;
using BowserMod.Assets;
using BowserMod.Company;
using BowserMod.Items;
using BowserMod.World;
using DunGen;
using DunGen.Graph;
using GameNetcodeStuff;
using HarmonyLib;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace BowserMod.Halcyon
{
    /// <summary>
    /// O interior próprio de Halcyon ("Drowned Halls"): grutas alagadas e ruínas submersas. As salas vêm prontas no
    /// halcyon.lethalbundle (unity/Assets/Editor/Deep*.cs) e o jogo sorteia quais e em que ordem, pela seed.
    /// Aqui entra o que um bundle não tem: referências do jogo (saídas, respiros dos monstros, grupos de sucata),
    /// a aparência própria (de dia ou de noite lá fora, aqui é sempre a mesma), música, som, água de sala em sala,
    /// o portal de volta e a sala da oferenda (HcTrap).
    /// </summary>
    [HarmonyPatch]
    internal class HcDeep : MonoBehaviour
    {
        public const string FlowName = "DeepFlow";

        public static HcDeep Instance { get; private set; }

        /// <summary>Partes que a primeira sala carrega: sons e modelos dos itens. Nulo sem o LethalLevelLoader.</summary>
        private static Transform kit;
        private static LevelAmbienceLibrary mineAmbience;

        private readonly Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>();
        private readonly List<Collider> pools = new List<Collider>();
        private readonly List<(AudioSource src, float volume)> places = new List<(AudioSource, float)>();
        private Dungeon dungeon;
        private Bounds all;
        private Volume look, under;
        private Fog underFog;
        private AudioSource bed, underBed, dry, wet, alone;
        private Transform portal, portalFloor;
        private Vector3 portalOut;
        private EntranceTeleport exit;
        private ReverbPreset cave;
        private HcTrap trap;
        private float wetMix, exitCheck, portalCooldown = 3f, musicWait = 5f, aloneFor, aloneWait, placeCheck;
        private bool viewInside, cameraUnder, hostDone;

        /// <summary>A câmera desta tela está dentro deste interior.</summary>
        public static bool ViewInside => Instance != null && Instance.viewInside;

        public Dungeon Dungeon => dungeon;
        public HcTrap Trap => trap;

        // ------------------------------------------------------------------ antes da partida: referências do jogo

        public static void Register()
        {
            HcTrap.RegisterMessages();
            HcLevi.RegisterMessages();
        }

        /// <summary>O que as salas do próprio jogo usam: objetos que o host cria (saídas, respiros, disjuntor...) e grupos de sucata, por nome.</summary>
        public static void GameParts(out Dictionary<string, GameObject> spawn, out Dictionary<string, ItemGroup> groups)
        {
            spawn = new Dictionary<string, GameObject>();
            groups = new Dictionary<string, ItemGroup>();
            var rm = FindObjectOfType<RoundManager>();
            foreach (var tile in rm.dungeonFlowTypes.Where(t => t != null && t.dungeonFlow != null && t.dungeonFlow.name != FlowName && t.dungeonFlow.name != Vesper.VpWard.FlowName && t.dungeonFlow.name != Votive.VtCrypt.FlowName && t.dungeonFlow.name != Pyre.PyHell.FlowName && t.dungeonFlow.name != Sump.SuPipes.FlowName && t.dungeonFlow.name != Gallifrey.GaArk.FlowName).SelectMany(t => Tiles(t.dungeonFlow)).Distinct())
            {
                foreach (var s in tile.GetComponentsInChildren<SpawnSyncedObject>(true))
                {
                    if (s.spawnPrefab != null)
                    {
                        spawn[s.spawnPrefab.name] = s.spawnPrefab;
                    }
                }
                foreach (var s in tile.GetComponentsInChildren<RandomScrapSpawn>(true))
                {
                    if (s.spawnableItems != null)
                    {
                        groups[s.spawnableItems.name] = s.spawnableItems;
                    }
                }
            }
        }

        /// <summary>Chamado por HcLevel antes do LethalLevelLoader montar as listas dele.</summary>
        public static void Fill(StartOfRound sor, SelectableLevel mines)
        {
            var flow = Resources.FindObjectsOfTypeAll<DungeonFlow>().FirstOrDefault(f => f.name == FlowName);
            if (flow == null)
            {
                Plugin.Log.LogInfo("Halcyon: own interior not found, only the game's own ones will be used.");
                return;
            }
            mineAmbience = mines?.dungeonFlowTypes?.FirstOrDefault(f => f.id == 4)?.overrideLevelAmbience;
            GameParts(out var spawn, out var groups);
            GameObject Get(string name)
            {
                if (spawn.TryGetValue(name, out var g))
                {
                    return g;
                }
                Plugin.Log.LogWarning("Halcyon interior: the game has no " + name);
                return null;
            }
            ItemGroup Group(string part) => groups.Values.FirstOrDefault(g => g.name.Contains(part)) ?? groups.Values.FirstOrDefault(g => g.name.Contains("General")) ?? groups.Values.FirstOrDefault();

            var main = Get("EntranceTeleportA");
            var fire = Get("EntranceTeleportB");
            var vent = Get("VentEntranceCave") ?? Get("VentEntrance");
            HcHeart.Prepare(Get("LungApparatus"));
            int vents = 0, scrap = 0;
            foreach (var tile in Tiles(flow))
            {
                foreach (var s in tile.GetComponentsInChildren<SpawnSyncedObject>(true))
                {
                    s.spawnPrefab = s.name == "DP_MainExit" ? main : s.name == "DP_FireExitSpawn" ? fire : vent;
                    vents += s.name == "DP_Vent" ? 1 : 0;
                }
                foreach (var s in tile.GetComponentsInChildren<RandomScrapSpawn>(true))
                {
                    s.spawnableItems = Group(s.name.EndsWith("Tabletop") ? "Tabletop" : s.name.EndsWith("Small") ? "Small" : "General");
                    scrap++;
                }
                kit = tile.transform.Find("DP_Kit") ?? kit;
            }
            SetWeight(ModConfig.HalcyonInteriorWeight.Value);
            Plugin.Log.LogInfo($"Halcyon interior: {Tiles(flow).Count()} rooms, {vents} vents, {scrap} scrap spots, groups {string.Join("/", groups.Keys)}, kit {(kit != null ? "ok" : "MISSING")}, exits {(main != null && fire != null ? "ok" : "MISSING")}.");
        }

        /// <summary>Peso no sorteio (os interiores do jogo têm 100 cada). Quem sorteia é o host, pelo LethalLevelLoader.</summary>
        public static void SetWeight(int weight) => SetWeight("DeepMatch", weight);

        public static void SetWeight(string asset, int weight, string planet = null)
        {
            var match = Resources.FindObjectsOfTypeAll<ScriptableObject>().FirstOrDefault(o => o.name == asset);
            if (match == null || !(Traverse.Create(match).Field("planetNames").GetValue() is IEnumerable names))
            {
                return;
            }
            foreach (var n in names)
            {
                var entry = Traverse.Create(n);
                if (planet == null || entry.Property("Name").GetValue<string>() == planet)
                {
                    entry.Property("Rarity").SetValue(Mathf.Max(0, weight));
                }
            }
        }

        public static IEnumerable<GameObject> Tiles(DungeonFlow flow) => DunRoutes.Rooms(flow);

        /// <summary>Modelo de um item feito em Unity ("Tank", "Suit"): malha e materiais, ou nulo.</summary>
        public static (Mesh mesh, Material[] materials) Model(string name)
        {
            var filter = kit != null ? kit.Find("DP_Models/" + name)?.GetComponentInChildren<MeshFilter>(true) : null;
            return filter != null ? (filter.sharedMesh, filter.GetComponent<MeshRenderer>().sharedMaterials) : (null, null);
        }

        public static AudioClip KitClip(string name) => kit != null ? kit.Find("DP_Audio/" + name)?.GetComponent<AudioSource>()?.clip : null;

        // ------------------------------------------------------------------ montagem, em cada cliente, com as salas no lugar

        /// <summary>O roteiro do dia, tirado da seed: qual caverna de chegada, onde se sobe e desce, em que ordem vêm os salões.</summary>
        [HarmonyPrefix]
        [HarmonyPatch(typeof(DungeonGenerator), "Generate")]
        private static void BeforeGenerating(DungeonGenerator __instance)
        {
            if (__instance.DungeonFlow == null || __instance.DungeonFlow.name != FlowName || __instance.IsGenerating)
            {
                return;
            }
            try
            {
                DunRoutes.Caves(__instance);
                Plugin.Log.LogInfo($"Halcyon interior: seed {__instance.Seed}, {DunRoutes.Last}.");
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogError("Halcyon interior: no plan for today: " + e);
            }
        }

        /// <summary>
        /// Com as salas no lugar e antes do jogo contar qualquer coisa: túneis entre portas que ficariam fechadas. Saem só da
        /// posição das salas, então todos os clientes fazem os mesmos.
        /// </summary>
        [HarmonyPrefix]
        [HarmonyPatch(typeof(Dungeon), "PostGenerateDungeon")]
        private static void BeforeCounting(Dungeon __instance, DungeonGenerator dungeonGenerator)
        {
            if (dungeonGenerator?.DungeonFlow == null || dungeonGenerator.DungeonFlow.name != FlowName)
            {
                return;
            }
            var watch = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                int n = DunLinks.Caves(__instance);
                foreach (var t in __instance.GetComponentsInChildren<Transform>(true).Where(t => t.name == "DP_Levi").ToList())
                {
                    t.gameObject.SetActive(false);
                }
                var outs = DunRoutes.CaveExit(__instance, dungeonGenerator.Seed);
                Plugin.Log.LogInfo($"Halcyon interior: {__instance.AllTiles.Count} caves and tunnels, way out in {string.Join(" and ", outs.Select(t => t.name.Replace("(Clone)", "")))}; {n} tunnels laid in {watch.ElapsedMilliseconds} ms.");
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogError("Halcyon interior: tunnels failed: " + e);
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(RoundManager), "FinishGeneratingLevel")]
        private static void AfterGenerating(RoundManager __instance)
        {
            var gen = __instance.dungeonGenerator != null ? __instance.dungeonGenerator.Generator : null;
            if (gen == null || gen.DungeonFlow == null || gen.DungeonFlow.name != FlowName || gen.CurrentDungeon == null)
            {
                return;
            }
            try
            {
                var go = new GameObject("BowserMod.HalcyonInterior");
                go.transform.SetParent(gen.CurrentDungeon.transform, false);
                go.AddComponent<HcDeep>().Setup(gen.CurrentDungeon);
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogError("Halcyon interior: setup failed: " + e);
            }
        }

        private void Setup(Dungeon d)
        {
            Instance = this;
            dungeon = d;
            var tiles = d.AllTiles;
            all = tiles[0].Bounds;
            foreach (var t in tiles)
            {
                all.Encapsulate(t.Bounds);
            }
            foreach (var t in d.GetComponentsInChildren<Transform>(true))
            {
                switch (t.name)
                {
                    case "WaterTrigger":
                        pools.Add(t.GetComponent<Collider>());
                        break;
                    case "ShellNav":
                    case "SolidsNav":
                        // só existem para o caminho dos monstros
                        t.GetComponent<Renderer>().forceRenderingOff = true;
                        break;
                    case "DP_Portal":
                        portal = t;
                        break;
                    case "DP_PortalFloor":
                        portalFloor = t;
                        break;
                    case "DP_Sound" when !t.gameObject.activeInHierarchy:
                        // de uma aparência da sala que não foi sorteada
                        break;
                    case "DP_Sound":
                        var s = t.GetComponent<AudioSource>();
                        s.outputAudioMixerGroup = ModAudio.MixerGroup;
                        s.time = Random.value * (s.clip != null ? s.clip.length * 0.9f : 0f);
                        places.Add((s, s.volume));
                        break;
                    case "DP_TrapSlab":
                        trap = gameObject.AddComponent<HcTrap>();
                        trap.Setup(this, t.parent);
                        break;
                }
            }
            var mine = d.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "DP_Kit");
            if (mine != null)
            {
                foreach (Transform t in mine.Find("DP_Audio"))
                {
                    clips[t.name] = t.GetComponent<AudioSource>().clip;
                }
                look = mine.Find("DP_Look").GetComponent<Volume>();
            }
            BuildUnderwater();
            HcLevi.Setup(this, gameObject);
            bed = Loop("cave_amb");
            underBed = Loop("d_amb_under");
            dry = Loop("deep_dry");
            wet = Loop("deep_wet");
            alone = Loop("deep_alone");
            dry.loop = wet.loop = alone.loop = false;
            if (portal != null)
            {
                // o lado do anel que dá para a sala
                var toRoom = tiles[0].Bounds.center - portal.position;
                portalOut = portal.forward * Mathf.Sign(Vector3.Dot(toRoom, portal.forward));
                portalOut.y = 0f;
                portalOut.Normalize();
                var hum = Loop("d_portal_hum");
                hum.transform.position = portal.position;
                hum.spatialBlend = 1f;
                hum.rolloffMode = AudioRolloffMode.Linear;
                hum.minDistance = 3f;
                hum.maxDistance = 22f;
                hum.volume = 0.5f;
                places.Add((hum, 0.5f));
                hum.Play();
            }
            cave = Resources.FindObjectsOfTypeAll<ReverbPreset>().FirstOrDefault(p => p.name.Contains("Cave"));
            if (mineAmbience != null && SoundManager.Instance != null)
            {
                SoundManager.Instance.currentLevelAmbience = mineAmbience;
            }
            Plugin.Log.LogInfo($"Halcyon interior: {tiles.Count} rooms ({string.Join(", ", tiles.Select(t => t.name.Replace("(Clone)", "")))}), {pools.Count} pools, {places.Count} falls, trap {(trap != null ? "yes" : "no")}, portal {(portal != null ? "ok" : "MISSING")}, look {(look != null ? "ok" : "MISSING")}.");
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }
        }

        public AudioClip Clip(string name) => clips.TryGetValue(name, out var c) ? c : null;

        public AudioSource Loop(string clip)
        {
            var go = new GameObject("Dp." + clip);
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

        public void PlayAt(string clip, Vector3 at, float min, float max, float volume)
        {
            var c = Clip(clip);
            if (c == null)
            {
                return;
            }
            var go = new GameObject("Dp1." + clip);
            go.transform.SetParent(transform, false);
            go.transform.position = at;
            var s = ModAudio.AddSource(go, min, max);
            s.clip = c;
            s.volume = volume * Mathf.Clamp01(ModConfig.HalcyonAmbienceVolume.Value * 1.4f);
            s.Play();
            Destroy(go, c.length + 0.5f);
        }

        private void BuildUnderwater()
        {
            var go = new GameObject("DpUnderwater");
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
            underFog.color.Override(new Color(0.010f, 0.078f, 0.118f));
            underFog.meanFreePath.Override(22f);
            underFog.baseHeight.Override(400f);
            underFog.maximumHeight.Override(800f);
            underFog.maxFogDistance.Override(400f);
            under.sharedProfile = p;
        }

        // ------------------------------------------------------------------ a cada quadro

        private void LateUpdate()
        {
            // na ilha quem chama é HcMoon, depois de escrever os valores do lado de fora nos mesmos shaders
            if (HcMoon.Instance == null)
            {
                Tick();
            }
        }

        public void Tick()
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
            if (viewInside)
            {
                Shader.SetGlobalVector("_HcPhase", new Vector4(0f, 0f, 1f, 2.5f));
                Shader.SetGlobalVector("_DpTime", new Vector4(Time.time, 0f, 0f, 0f));
            }
            bool wetNow = viewInside && PoolAt(cam) != null;
            if (wetNow != cameraUnder)
            {
                cameraUnder = wetNow;
                if (wetNow)
                {
                    PlayAt("d_splash", cam, 4f, 30f, 0.5f);
                }
            }
            under.weight = cameraUnder ? 1f : 0f;
            if (cameraUnder)
            {
                // nas salas fundas a água é mais escura; no abismo ela deixa ver ao longe as luzes do fundo
                string where = PoolAt(cam).GetComponentInParent<Tile>()?.name ?? "";
                bool abyss = where.StartsWith("Abyss"), dark = where.StartsWith("DrownedHall") || where.StartsWith("Sinkhole");
                underFog.color.value = abyss ? new Color(0.0022f, 0.020f, 0.034f) : dark ? new Color(0.0030f, 0.028f, 0.042f) : new Color(0.010f, 0.078f, 0.118f);
                underFog.meanFreePath.value = abyss ? 17f : dark ? 13f : 22f;
            }
            var filter = HUDManager.Instance != null ? HUDManager.Instance.underwaterScreenFilter : null;
            if (viewInside && filter != null && filter.weight > 0.45f)
            {
                // o filtro azul do jogo é para água turva; aqui a pessoa precisa enxergar as ruínas
                filter.weight = 0.45f;
            }
            wetMix = Mathf.MoveTowards(wetMix, cameraUnder ? 1f : 0f, Time.deltaTime * 1.1f);
            UpdateSound(cam);
            UpdateExit();
            var local = PlayerWarp.Local;
            if (local != null && !local.isPlayerDead && viewInside && local == p && cave != null)
            {
                local.reverbPreset = cave;
            }
            if (local != null && !local.isPlayerDead && local.isInsideFactory && local.fallValue < -3f)
            {
                Sink(local);
            }
            if (Net.IsHost && !hostDone && exit != null && exit.IsSpawned)
            {
                hostDone = true;
                HostFurnish();
            }
        }

        /// <summary>O jogo deixa cair dentro d'água como se fosse ar. Aqui quem perde o pé afunda devagar, olhando a superfície se afastar.</summary>
        private void Sink(PlayerControllerB p)
        {
            if (PoolAt(p.transform.position + Vector3.up * 1.3f) == null)
            {
                return;
            }
            float slow = HcSuit.Of(p) != null ? -5.5f : -3.3f;
            p.fallValue = Mathf.MoveTowards(p.fallValue, slow, Time.deltaTime * 130f);
            p.fallValueUncapped = p.fallValue;
        }

        /// <summary>A água que cobre este ponto, ou nulo.</summary>
        public Collider PoolAt(Vector3 at)
        {
            foreach (var c in pools)
            {
                if (c != null && c.enabled && c.gameObject.activeInHierarchy && c.bounds.Contains(at))
                {
                    return c;
                }
            }
            return null;
        }

        public void AddPool(Collider c) => pools.Add(c);

        /// <summary>Test: the ground of the deepest water of today.</summary>
        public Vector3 DebugDeepest
        {
            get
            {
                var best = Vector3.zero;
                float most = 0f;
                foreach (var c in pools.Where(c => c.bounds.size.y < 9f))
                {
                    var b = c.bounds;
                    for (int i = 1; i < 12; i++)
                    {
                        for (int j = 1; j < 12; j++)
                        {
                            var top = new Vector3(Mathf.Lerp(b.min.x, b.max.x, i / 12f), b.max.y - 0.1f, Mathf.Lerp(b.min.z, b.max.z, j / 12f));
                            if (!Physics.CheckSphere(top, 0.4f, 1 << 8) && Physics.Raycast(top, Vector3.down, out var hit, 9f, 1 << 8, QueryTriggerInteraction.Ignore) && hit.normal.y > 0.8f && hit.distance > most
                                && PoolAt(hit.point + Vector3.up) == c && Physics.OverlapSphere(hit.point + Vector3.up * 1.2f, 0.9f, 1 << 8).Length == 0)
                            {
                                most = hit.distance;
                                best = hit.point + Vector3.up * 0.1f;
                            }
                        }
                    }
                }
                Plugin.Log.LogInfo($"test: water {most:0.0} m deep at {best}");
                return best;
            }
        }

        /// <summary>
        /// O jogo guarda uma água por jogador, a primeira em que ele entrou. Passando por uma porta submersa para outra
        /// sala, essa referência ficava na sala de trás e a pessoa respirava debaixo d'água. Chamado antes da conta do ar.
        /// </summary>
        public void FixBreath(PlayerControllerB p)
        {
            if (p.isUnderwater && p.isInsideFactory)
            {
                var c = PoolAt(p.gameplayCamera.transform.position);
                if (c != null)
                {
                    p.underwaterCollider = c;
                }
            }
        }

        // ------------------------------------------------------------------ som e música

        private void UpdateSound(Vector3 cam)
        {
            float amb = ModConfig.HalcyonAmbienceVolume.Value, k = viewInside ? 1f : 0f;
            Fade(bed, k * amb * 0.75f * (1f - wetMix), 0.8f);
            Fade(underBed, k * amb * 0.85f * wetMix, 2.5f);
            placeCheck -= Time.deltaTime;
            if (placeCheck <= 0f)
            {
                placeCheck = 0.5f;
                foreach (var (s, v) in places)
                {
                    bool on = viewInside && (s.transform.position - cam).sqrMagnitude < (s.maxDistance + 6f) * (s.maxDistance + 6f);
                    if (s.enabled != on)
                    {
                        s.enabled = on;
                        if (on)
                        {
                            s.Play();
                        }
                    }
                    s.volume = v * Mathf.Clamp01(amb * 1.4f) * (cameraUnder ? 0.25f : 1f);
                }
            }
            UpdateMusic();
        }

        /// <summary>
        /// A música do lugar é dos primeiros momentos do dia: seca e molhada tocam juntas e trocam de volume quando a
        /// cabeça afunda. Depois ela acaba e fica só o jogo. Quem passa muito tempo sem mais ninguém vivo aqui dentro
        /// começa a ouvir a outra versão, só na tela dele.
        /// </summary>
        private void UpdateMusic()
        {
            float vol = ModConfig.HalcyonMusicVolume.Value * ModAudio.MapMusicVolume * 0.5f;
            var viewed = HcMoon.Viewed();
            bool lonely = viewInside && viewed != null && !viewed.isPlayerDead && !StartOfRound.Instance.allPlayerScripts.Any(o => o != viewed && o.isPlayerControlled && !o.isPlayerDead && o.isInsideFactory);
            aloneFor = lonely ? aloneFor + Time.deltaTime : 0f;
            aloneWait -= Time.deltaTime;
            bool dread = lonely && aloneFor > ModConfig.HalcyonAloneMinutes.Value * 60f && ModConfig.HalcyonAloneMinutes.Value > 0f;
            bool threat = trap != null && trap.LocalInside && trap.Closed;
            if ((dread || threat) && !alone.isPlaying && aloneWait <= 0f && vol > 0f && !dry.isPlaying)
            {
                alone.time = 0f;
                alone.volume = 0f;
                alone.Play();
                aloneWait = alone.clip != null ? alone.clip.length + 170f : 300f;
            }
            Ramp(alone, dread || threat ? vol * 1.05f : 0f, vol / 5f);

            bool early = HcMoon.DayTime < ModConfig.HalcyonInteriorMusicUntil.Value;
            bool want = viewInside && early && !threat && !alone.isPlaying && !dread;
            if (!dry.isPlaying)
            {
                musicWait -= want ? Time.deltaTime : 0f;
                if (want && musicWait <= 0f && vol > 0f && dry.clip != null)
                {
                    double at = AudioSettings.dspTime + 0.2;
                    dry.volume = wet.volume = 0f;
                    dry.PlayScheduled(at);
                    wet.PlayScheduled(at);
                    musicWait = 70f;
                }
                return;
            }
            float level = want ? vol : 0f;
            // sai devagar quando a hora passa, e depressa quando a sala fecha
            float speed = vol / (want ? 3f : threat ? 2f : viewInside ? 9f : 2f);
            float now = Mathf.MoveTowards(dry.volume + wet.volume, level, speed * Time.deltaTime);
            dry.volume = now * (1f - wetMix);
            wet.volume = now * wetMix;
            if (now <= 0.0005f && !want)
            {
                dry.Stop();
                wet.Stop();
            }
        }

        private static void Ramp(AudioSource s, float to, float speed)
        {
            if (!s.isPlaying)
            {
                return;
            }
            s.volume = Mathf.MoveTowards(s.volume, to, speed * Time.deltaTime);
            if (s.volume <= 0.0005f && to <= 0f)
            {
                s.Stop();
            }
        }

        public static void Fade(AudioSource s, float to, float speed = 0.6f)
        {
            if (s == null || s.clip == null)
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

        public string DebugAudio() => $"bed {bed.volume:0.00} under {underBed.volume:0.00} dry {dry.volume:0.00}/{dry.isPlaying}/{dry.time:0.0} wet {wet.volume:0.00}/{wet.time:0.0} alone {alone.volume:0.00}/{alone.isPlaying}/{alone.time:0} aloneFor {aloneFor:0} wait {musicWait:0} falls on {places.Count(x => x.src.enabled)}/{places.Count} reverb {PlayerWarp.Local?.reverbPreset?.name}";

        public void DebugAlone() => aloneFor = 100000f;

        // ------------------------------------------------------------------ portal de volta

        /// <summary>A saída é a do jogo (existe em todos os clientes); aqui ela fica no anel e basta atravessar.</summary>
        private void UpdateExit()
        {
            if (portal == null)
            {
                return;
            }
            if (exit == null)
            {
                exitCheck -= Time.deltaTime;
                if (exitCheck > 0f)
                {
                    return;
                }
                exitCheck = 0.5f;
                exit = FindObjectsOfType<EntranceTeleport>().FirstOrDefault(e => !e.isEntranceToBuilding && e.entranceId == 0 && (e.transform.position - portal.position).sqrMagnitude < 25f);
                if (exit == null)
                {
                    return;
                }
                exit.entrancePoint.position = (portalFloor != null ? portalFloor.position : portal.position - Vector3.up * 2.6f) + portalOut * 2.9f + Vector3.up * 0.15f;
                exit.entrancePoint.rotation = Quaternion.LookRotation(portalOut);
                foreach (var l in exit.GetComponentsInChildren<Light>(true))
                {
                    l.enabled = false;
                }
            }
            var p = PlayerWarp.Local;
            if (p == null || p.isPlayerDead || !p.isInsideFactory || p.inSpecialInteractAnimation)
            {
                portalCooldown = Mathf.Max(portalCooldown, 1.5f);
                return;
            }
            portalCooldown -= Time.deltaTime;
            var d = p.transform.position + Vector3.up * 1.2f - portal.position;
            float along = Vector3.Dot(d, portalOut), across = (d - portalOut * along).sqrMagnitude;
            if (portalCooldown > 0f || Mathf.Abs(along) > 1f || across > 2.4f * 2.4f)
            {
                return;
            }
            portalCooldown = 3f;
            StartCoroutine(Leave(p));
        }

        private IEnumerator Leave(PlayerControllerB p)
        {
            ScreenFade.To(1f, 0.16f);
            ModAudioOneShot("d_portal_enter", 0.7f);
            yield return new WaitForSeconds(0.18f);
            if (!p.isPlayerDead && exit != null)
            {
                exit.TeleportPlayer();
            }
            yield return new WaitForSeconds(0.15f);
            ScreenFade.To(0f, 0.8f);
        }

        /// <summary>Som só desta tela, num objeto que não some se a pessoa sair daqui.</summary>
        private void ModAudioOneShot(string clip, float volume)
        {
            var c = Clip(clip);
            if (c == null)
            {
                return;
            }
            var go = new GameObject("Dp2D." + clip);
            var s = go.AddComponent<AudioSource>();
            s.outputAudioMixerGroup = ModAudio.MixerGroup;
            s.spatialBlend = 0f;
            s.clip = c;
            s.volume = volume * Mathf.Clamp01(ModConfig.HalcyonAmbienceVolume.Value * 1.4f);
            s.Play();
            Destroy(go, c.length + 0.5f);
        }

        // ------------------------------------------------------------------ o que o host põe nas salas

        private void HostFurnish()
        {
            var rnd = new System.Random(StartOfRound.Instance.randomMapSeed + 11310);
            var level = RoundManager.Instance.currentLevel;
            var bait = dungeon.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "DP_Bait");
            string offered = "nothing";
            if (bait != null && trap != null && level != null)
            {
                // na mesa da oferenda, uma das peças mais valiosas da lua que caibam na mão
                var best = level.spawnableScrap.Where(s => s != null && s.spawnableItem != null && s.rarity > 0 && !s.spawnableItem.twoHanded && s.spawnableItem.spawnPrefab != null)
                    .Select(s => s.spawnableItem).OrderByDescending(i => i.maxValue).Take(7).ToList();
                if (best.Count > 0)
                {
                    var item = best[rnd.Next(best.Count)];
                    var go = Instantiate(item.spawnPrefab, bait.position + Vector3.up * (0.05f + item.verticalOffset), Quaternion.Euler(item.restingRotation), RoundManager.Instance.spawnedScrapContainer);
                    var g = go.GetComponent<GrabbableObject>();
                    g.fallTime = 0f;
                    var net = go.GetComponent<NetworkObject>();
                    net.Spawn();
                    int value = Mathf.Clamp((int)(Mathf.Lerp(item.minValue, item.maxValue, 0.5f + 0.5f * (float)rnd.NextDouble()) * RoundManager.Instance.scrapValueMultiplier * 1.6f), 90, 230);
                    ScrapValue.HostSet(net, value);
                    offered = $"{item.itemName} (${value})";
                }
            }
            var relic = dungeon.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "DP_Relic");
            bool suit = relic != null && rnd.NextDouble() < ModConfig.GravitySuitChance.Value;
            // the stone of the tides has the middle of the altar; on the days without ruins it stands before the round window, or at the end of the way
            string where = "nowhere";
            HcHeart.Forget();
            if (HeartPlace(relic, rnd, out var foot, out float turn, out var room))
            {
                where = HcHeart.HostSpawn(foot, turn) != null ? room : "nowhere (no model)";
            }
            if (suit)
            {
                bool shared = where == "RuinVault";
                HcSuit.HostSpawn(relic.position + (shared ? relic.right * 0.62f + relic.forward * 0.25f : Vector3.zero), relic.eulerAngles.y + (shared ? 18f : 0f), rnd);
            }
            Plugin.Log.LogInfo($"Halcyon interior: offering {offered}, gravity suit {(suit ? "in the ruins" : relic != null ? "not today" : "no ruins today")}, stone of the tides in {where}.");
        }

        /// <summary>Test, host: the stone as if there were no ruins today (and no round window either).</summary>
        public string DebugHeart(bool noWindow, int seed)
        {
            if (!HeartPlace(null, new System.Random(seed), out var foot, out float turn, out var room, noWindow))
            {
                return "no place found";
            }
            return $"{room} at {foot} spawned {HcHeart.HostSpawn(foot, turn) != null}";
        }

        private static string Name(Tile t) => t.name.Replace("(Clone)", "");

        /// <summary>Where the stone of the tides stands today: the altar at the end of the ruins, the table before the window, else dry ground in the last room of the way.</summary>
        private bool HeartPlace(Transform relic, System.Random rnd, out Vector3 foot, out float turn, out string room, bool noWindow = false)
        {
            foot = Vector3.zero;
            turn = 0f;
            room = null;
            if (relic != null)
            {
                foot = relic.position + Vector3.down * 0.04f;
                turn = relic.eulerAngles.y;
                room = "RuinVault";
                return true;
            }
            var window = noWindow ? null : dungeon.AllTiles.FirstOrDefault(t => Name(t) == "Oculus");
            if (window != null)
            {
                foot = window.transform.TransformPoint(0f, 1.075f, -3.4f);
                turn = window.transform.eulerAngles.y + 180f;
                room = "Oculus";
                return true;
            }
            foreach (var t in dungeon.MainPathTiles.Reverse().Skip(1).Concat(dungeon.MainPathTiles.Reverse().Take(1)))
            {
                var spots = t.GetComponentsInChildren<Transform>(true).Where(n => n.CompareTag("AINode")).Select(n => n.position).OrderBy(_ => rnd.Next()).ToList();
                foreach (var p in spots)
                {
                    if (Physics.Raycast(p + Vector3.up * 0.5f, Vector3.down, out var hit, 2f, 1 << 8, QueryTriggerInteraction.Ignore) && hit.normal.y > 0.93f && PoolAt(hit.point + Vector3.up * 0.3f) == null
                        && t.UsedDoorways.All(d => (d.transform.position - hit.point).sqrMagnitude > 16f) && !Physics.CheckSphere(hit.point + Vector3.up * 0.7f, 0.5f, 1 << 8, QueryTriggerInteraction.Ignore))
                    {
                        foot = hit.point;
                        turn = rnd.Next(0, 360);
                        room = Name(t);
                        return true;
                    }
                }
            }
            return false;
        }

        /// <summary>O que está nas ruínas afogadas vale mais: é preciso ar para chegar lá. Antes do jogo mandar os valores.</summary>
        [HarmonyPrefix]
        [HarmonyPatch(typeof(RoundManager), "waitForScrapToSpawnToSync")]
        private static void RichScrap(NetworkObjectReference[] spawnedScrap, int[] scrapValues)
        {
            if (Instance == null || spawnedScrap == null || scrapValues == null)
            {
                return;
            }
            var rich = Instance.dungeon.GetComponentsInChildren<RandomScrapSpawn>(true).Where(s => s.name.StartsWith("DP_ScrapRich")).Select(s => s.transform.position).ToList();
            int n = 0;
            for (int i = 0; i < spawnedScrap.Length && i < scrapValues.Length; i++)
            {
                if (!spawnedScrap[i].TryGet(out var net))
                {
                    continue;
                }
                var at = net.transform.position;
                if (rich.Any(r => (new Vector2(r.x, r.z) - new Vector2(at.x, at.z)).sqrMagnitude < 2.25f && Mathf.Abs(r.y - at.y) < 4f))
                {
                    scrapValues[i] = Mathf.RoundToInt(scrapValues[i] * 1.6f);
                    n++;
                }
            }
            Plugin.Log.LogInfo($"Halcyon interior: {spawnedScrap.Length} scrap, {n} of them in the ruins (worth more).");
        }
    }
}

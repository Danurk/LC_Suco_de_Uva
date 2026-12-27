using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using BowserMod.Assets;
using DunGen;
using DunGen.Collision;
using DunGen.Graph;
using GameNetcodeStuff;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace BowserMod.World
{
    /// <summary>
    /// The Backrooms: a second facility far from the map, put together by the game's own generator out of ready rooms
    /// (backrooms.bundle, built by unity/Assets/Editor/Back*.cs). The seed is the day's, so every client gets the same place without
    /// a message. Nothing of it exists until somebody is about to fall in: the door that takes a player is drawn beforehand, and two
    /// doors before it (or on a day with the yellow room's portal) everybody loads and builds it, a few milliseconds a frame.
    /// In orbit all of it is let go again.
    /// </summary>
    [HarmonyPatch]
    internal partial class BackroomsManager : MonoBehaviour
    {
        public static BackroomsManager Instance;

        /// <summary>Where the first room stands; the same band of height as the arena (between y = -100 and -600).</summary>
        private static readonly Vector3 Origin = new Vector3(-2500f, -350f, 2500f);

        /// <summary>Half of the box that belongs to the Backrooms (the longest of 150 days was 237 m across).</summary>
        private static readonly Vector3 Reach = new Vector3(330f, 75f, 330f);

        private const string File_ = "backrooms.bundle";
        private const int FireExits = 1231;
        private const int LayerRoom = 8, LayerMapRadar = 14;
        private const float FrameBudget = 4f;

        /// <summary>
        /// LethalLevelLoader takes hold of DungeonGenerator.Generate(), which has to stay the facility's: this one starts the same work
        /// without going through it.
        /// </summary>
        private sealed class Maker : DungeonGenerator
        {
            public void Begin()
            {
                CollisionManager.Settings = CollisionSettings;
                DoorwayPairFinder.SortCustomConnectionRules();
                typeof(DungeonGenerator).GetProperty(nameof(IsGenerating)).GetSetMethod(true).Invoke(this, new object[] { true });
                CoroutineHelper.Start(OuterGenerate());
            }

            /// <summary>
            /// The rooms stand and nothing is counted yet: passages between doors that would stay walled up, and today's ways out. They
            /// follow from the rooms alone, so every client gets the same ones.
            /// </summary>
            protected override IEnumerator PostProcess()
            {
                var made = new List<DunLinks.Route>();
                var watch = System.Diagnostics.Stopwatch.StartNew();
                foreach (int _ in DunLinks.BackWork(CurrentDungeon, made))
                {
                    if (watch.Elapsed.TotalMilliseconds > FrameBudget)
                    {
                        yield return null;
                        watch.Restart();
                    }
                }
                int outs = Mathf.Clamp(ModConfig.BackroomsExitCount.Value, 1, 8);
                DungeonFlow.GlobalProps.First(g => g.ID == FireExits).Count = new IntRange(outs, outs);
                DunRoutes.Exits(CurrentDungeon, Seed, FireExits, outs);
                yield return null;
                var rest = Rest();
                while (rest.MoveNext())
                {
                    yield return rest.Current;
                }
            }

            private IEnumerator Rest() => base.PostProcess();
        }

        private AssetBundle bundle;
        private DungeonFlow flow;
        private Maker maker;
        private Dungeon dungeon;
        private GameObject root;
        private BackroomsMonsters monsters;
        private bool wanted, asked, making, ready, dayOver, dropAfter, scrapAsked;
        private int daySeen = int.MinValue, readySeed = int.MinValue, scrapSeed = int.MinValue;
        private float worstFrame;

        private static int CurrentSeed => StartOfRound.Instance.randomMapSeed + 0x4243;

        /// <summary>The rooms of today stand.</summary>
        public bool IsReady => ready && readySeed == CurrentSeed;

        public Dungeon Dungeon => dungeon;

        /// <summary>The monsters' nodes in here (without the tag AINode: those of the facility never see them).</summary>
        public GameObject[] AiNodes { get; private set; }

        /// <summary>Whether a point lies in the Backrooms (the Reaper does not hunt here, for example).</summary>
        public static bool IsIn(Vector3 world)
        {
            var d = world - Origin;
            return Mathf.Abs(d.x) < Reach.x && Mathf.Abs(d.y) < Reach.y && Mathf.Abs(d.z) < Reach.z;
        }

        public static void Register()
        {
            Net.On("BREnter", (s, r) => Instance?.HostSpawnScrap());
            Net.On("BRNav", (s, r) => Instance?.StartNav());
            Net.On("BkWake", (s, r) => Net.ToAll("BkMake", w => { }));
            Net.On("BkMake", (s, r) =>
            {
                if (Instance != null)
                {
                    Instance.wanted = true;
                }
            });
            RegisterMachines();
        }

        public static void Create()
        {
            if (Instance != null)
            {
                return;
            }
            Instance = new GameObject("BowserMod.Backrooms").AddComponent<BackroomsManager>();
            BackroomsSignal.Create(Instance.gameObject);
            BackroomsPortal.Create(Instance.gameObject);
            Instance.monsters = Instance.gameObject.AddComponent<BackroomsMonsters>();
        }

        private void OnDestroy()
        {
            ShowTo(null);
            if (bundle != null)
            {
                bundle.Unload(false);
            }
            if (Instance == this)
            {
                Instance = null;
            }
        }

        // ------------------------------------------------------------------ building it, a little every frame

        /// <summary>This client wants the place built (the same decision is made on all of them: nothing to send).</summary>
        public void Want(string why)
        {
            if (!wanted && !IsReady)
            {
                wanted = true;
                Plugin.Log.LogInfo($"Backrooms: building them today ({why}).");
            }
        }

        /// <summary>Everybody builds it: only one player knows that their next door may lead there.</summary>
        public void WantAll(string why)
        {
            if (!asked && Net.Active)
            {
                asked = true;
                Want(why);
                Net.ToHost("BkWake", w => { });
            }
        }

        private IEnumerator Make(int seed)
        {
            making = true;
            worstFrame = 0f;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            string file = Path.Combine(ModAssets.Folder, File_);
            if (bundle == null && File.Exists(file))
            {
                var open = AssetBundle.LoadFromFileAsync(file);
                yield return open;
                bundle = open.assetBundle;
            }
            if (bundle != null)
            {
                var a = bundle.LoadAssetAsync<DungeonFlow>("BackFlow");
                yield return a;
                flow = a.asset as DungeonFlow;
                var b = bundle.LoadAssetAsync<VolumeProfile>("BackLook");
                yield return b;
                lookProfile = b.asset as VolumeProfile;
            }
            if (flow == null)
            {
                Plugin.Log.LogError($"Backrooms: could not load {file}; nobody falls in today.");
                making = false;
                dayOver = true;
                yield break;
            }
            long loaded = watch.ElapsedMilliseconds;
            float loadFrame = worstFrame;
            worstFrame = 0f;
            Asleep(flow);
            yield return null;
            root = new GameObject("BowserMod.BackroomsRooms");
            root.transform.SetParent(transform, false);
            root.transform.position = Origin;
            maker = new Maker
            {
                Root = root, DungeonFlow = flow, Seed = seed, ShouldRandomizeSeed = false, AllowTilePooling = false,
                GenerateAsynchronously = true, MaxAsyncFrameMilliseconds = FrameBudget, TriggerPlacement = TriggerPlacementMode.None,
                CollisionSettings = new DungeonCollisionSettings { AvoidCollisionsWithOtherDungeons = false },
            };
            DunRoutes.Back(maker);
            string plan = DunRoutes.Last;
            maker.Begin();
            float until = Time.realtimeSinceStartup + 60f;
            while (maker.IsGenerating && Time.realtimeSinceStartup < until)
            {
                yield return null;
            }
            if (maker.IsGenerating || maker.Status != GenerationStatus.Complete)
            {
                Plugin.Log.LogError($"Backrooms: no rooms for seed {seed} ({maker.Status}); nobody falls in today.");
                making = false;
                dayOver = true;
                Drop();
                yield break;
            }
            dungeon = maker.CurrentDungeon;
            long laid = watch.ElapsedMilliseconds;
            float layFrame = worstFrame;
            worstFrame = 0f;
            yield return Furnish(seed);
            readySeed = seed;
            ready = true;
            making = false;
            Plugin.Log.LogInfo($"Backrooms: seed {seed}, {plan}; {dungeon.AllTiles.Count} rooms and passages, {exits.Count} ways out in {string.Join(", ", exits.Select(e => e.room.name))}, {arrivals.Count} entry spots, {loot.Count}+{rich.Count} scrap spots, {AiNodes.Length} nodes, {machines.Count} machines.");
            Plugin.Log.LogInfo($"Backrooms: ready in {watch.ElapsedMilliseconds} ms of the background (bundle {loaded}, rooms {laid - loaded}, fittings {watch.ElapsedMilliseconds - laid}); longest frame {loadFrame * 1000f:0} / {layFrame * 1000f:0} / {worstFrame * 1000f:0} ms.");
            if (dropAfter)
            {
                Drop();
            }
            else if (scrapAsked)
            {
                HostSpawnScrap();
            }
        }

        /// <summary>
        /// The rooms come out of the bundle dark and undrawn, so that neither their lamps nor their fog are there for a moment while
        /// they are being set up; whoever comes near them switches them on (Look).
        /// </summary>
        private static void Asleep(DungeonFlow flow)
        {
            foreach (var room in DunRoutes.Rooms(flow))
            {
                foreach (var v in room.GetComponentsInChildren<Volume>(true))
                {
                    v.enabled = false;
                }
                foreach (var l in room.GetComponentsInChildren<Light>(true))
                {
                    l.enabled = false;
                }
                foreach (var r in room.GetComponentsInChildren<MeshRenderer>(true))
                {
                    // the floor plan on the ship's screen is always there
                    r.enabled = r.gameObject.layer == LayerMapRadar;
                }
            }
        }

        /// <summary>Back in orbit (each client by itself): all of it goes, the bundle too.</summary>
        public void Release()
        {
            wanted = asked = scrapAsked = false;
            dayOver = true;
            if (making)
            {
                dropAfter = true;
            }
            else
            {
                Drop();
            }
        }

        /// <summary>Test: let go of it in the middle of the day; it may be asked for again.</summary>
        public void DebugDrop()
        {
            Release();
            dayOver = false;
        }

        private void Drop()
        {
            dropAfter = ready = false;
            readySeed = int.MinValue;
            monsters.ResetNav();
            StopMachines();
            Unfurnish();
            AiNodes = null;
            HasPortalArrival = false;
            dungeon = null;
            maker = null;
            flow = null;
            if (root != null)
            {
                root.SetActive(false);
                Destroy(root);
                root = null;
            }
            if (bundle != null)
            {
                StartCoroutine(Close(bundle));
                bundle = null;
            }
        }

        private static IEnumerator Close(AssetBundle b)
        {
            yield return null;
            b.Unload(true);
            Plugin.Log.LogInfo("Backrooms: let go.");
        }

        // ------------------------------------------------------------------ who falls in

        private int usesLeft = -1;
        private float drawnWith = -1f;

        /// <summary>After how many doors this player falls: drawn at once, with the same chance for every door as before.</summary>
        private void DrawFall()
        {
            drawnWith = Mathf.Clamp01(ModConfig.BackroomsChance.Value);
            usesLeft = drawnWith <= 0f ? int.MaxValue : drawnWith >= 1f ? 1 : 1 + Mathf.FloorToInt(Mathf.Log(1f - Mathf.Min(Random.value, 0.999999f)) / Mathf.Log(1f - drawnWith));
        }

        private int UsesLeft()
        {
            if (usesLeft < 1 || drawnWith != Mathf.Clamp01(ModConfig.BackroomsChance.Value))
            {
                DrawFall();
            }
            return usesLeft;
        }

        /// <summary>Test: the fall comes with the given door use.</summary>
        public int DebugFall(int uses)
        {
            UsesLeft();
            return usesLeft = uses;
        }

        /// <summary>A facility door is being used by the local player: does it lead here?</summary>
        public bool RollDoor()
        {
            var p = PlayerWarp.Local;
            if (p == null || p.isPlayerDead || StartOfRound.Instance.inShipPhase || IsIn(p.transform.position) || UsesLeft() == int.MaxValue)
            {
                return false;
            }
            usesLeft--;
            if (usesLeft <= 2)
            {
                WantAll("a door is about to lead there");
            }
            if (usesLeft > 0)
            {
                return false;
            }
            if (!IsReady)
            {
                // still being built: the next door, then
                usesLeft = 1;
                return false;
            }
            DrawFall();
            return true;
        }

        public void Enter(string how = "facility door roll")
        {
            if (!IsReady || arrivals.Count == 0)
            {
                return;
            }
            Plugin.Log.LogInfo($"Local player fell into the Backrooms ({how}).");
            Net.ToHost("BREnter", w => { });
            PlayDoorSound();
            var at = arrivals[Random.Range(0, arrivals.Count)];
            PlayerWarp.WarpLocal(at.position + Vector3.up * 0.2f, at.eulerAngles.y, toArena: true, inside: true);
        }

        public void Leave()
        {
            if (!TryFacilitySpot(out var pos, out float yaw))
            {
                Hints.Note("The door won't open");
                return;
            }
            Pyre.PyMass.Open(ref pos, ref yaw);
            Plugin.Log.LogInfo($"Local player left the Backrooms at {pos}.");
            PlayDoorSound();
            WarpPipe.DisarmTrapFor(3f);
            PlayerWarp.WarpLocal(pos, yaw, toArena: false, inside: true);
            // like the game's main entrance: whoever fell in straight from the door outside had never been through it, and the facility
            // looked empty until they walked
            var culler = StartOfRound.Instance.occlusionCuller;
            if (culler != null && culler.enabled)
            {
                culler.SetToStartTile();
            }
        }

        /// <summary>The inside of the main entrance.</summary>
        private static bool TryFacilitySpot(out Vector3 pos, out float yaw)
        {
            foreach (var e in FindObjectsOfType<EntranceTeleport>())
            {
                if (e.entranceId == 0 && !e.isEntranceToBuilding && e.entrancePoint != null)
                {
                    pos = e.entrancePoint.position;
                    yaw = e.entrancePoint.eulerAngles.y;
                    return true;
                }
            }
            pos = Vector3.zero;
            yaw = 0f;
            return false;
        }

        private static void PlayDoorSound()
        {
            var clips = StartOfRound.Instance.shutDoorMetal;
            if (clips != null && clips.Length > 0 && HUDManager.Instance != null)
            {
                HUDManager.Instance.UIAudio.PlayOneShot(clips[Random.Range(0, clips.Length)]);
            }
        }

        // ------------------------------------------------------------------ what lies about, and what walks

        /// <summary>Host: the scrap only appears when somebody falls in, so that the day's total does not swell for nothing.</summary>
        private void HostSpawnScrap()
        {
            if (!Net.IsHost)
            {
                return;
            }
            if (!IsReady)
            {
                scrapAsked = true;
                wanted = true;
                return;
            }
            if (scrapSeed == readySeed)
            {
                return;
            }
            scrapSeed = readySeed;
            scrapAsked = false;
            // the good things lie where somebody thought of putting them; the moon's own scrap lies about
            int own = ModConfig.BackroomsScrapCount.Value, placed = Mathf.Min(rich.Count, Mathf.CeilToInt(own * 0.6f));
            var spots = (loot.Count > 0 ? loot : nodeSpots).OrderBy(_ => Random.value).ToList();
            int half = spots.Count / 2;
            Items.BackroomsScrap.HostSpawn(rich, placed);
            Items.BackroomsScrap.HostSpawn(spots.GetRange(0, half), own - placed);
            Items.BackroomsScrap.HostSpawnMoonScrap(spots.GetRange(half, spots.Count - half), ModConfig.BackroomsMoonScrapCount.Value);
            Net.ToAll("BRNav", w => { });
        }

        private void StartNav()
        {
            if (IsReady)
            {
                monsters.Begin(this);
            }
            else
            {
                navAsked = true;
                wanted = true;
            }
        }

        private bool navAsked;

        /// <summary>Test key: the next monster comes now.</summary>
        public void DebugMonster() => monsters.DebugSpawn();

        /// <summary>Test key: in and out without luck or door; reads the config again to adjust light and volume while playing.</summary>
        public void DebugToggle(PlayerControllerB p)
        {
            Plugin.Instance.Config.Reload();
            if (IsIn(p.transform.position))
            {
                Leave();
            }
            else
            {
                StartCoroutine(EnterWhenReady("debug key"));
            }
        }

        private IEnumerator EnterWhenReady(string how)
        {
            WantAll(how);
            Want(how);
            float until = Time.realtimeSinceStartup + 40f;
            while (!IsReady && Time.realtimeSinceStartup < until)
            {
                yield return null;
            }
            Enter(how);
        }

        // ------------------------------------------------------------------ every frame

        private bool localWasInside;
        private float nextPositionLog;

        private void Update()
        {
            var sor = StartOfRound.Instance;
            if (sor == null)
            {
                return;
            }
            var rm = RoundManager.Instance;
            if (sor.inShipPhase)
            {
                dayOver = false;
            }
            else if (!dayOver && rm != null && (rm.dungeonCompletedGenerating || !sor.currentLevel.spawnEnemiesAndScrap))
            {
                if (daySeen != sor.randomMapSeed)
                {
                    daySeen = sor.randomMapSeed;
                    if (sor.currentLevel.spawnEnemiesAndScrap && UsesLeft() <= 2)
                    {
                        WantAll("a door is about to lead there");
                    }
                }
                if (wanted && !making && !IsReady)
                {
                    StartCoroutine(Make(CurrentSeed));
                }
            }
            if (making)
            {
                worstFrame = Mathf.Max(worstFrame, Time.unscaledDeltaTime);
                return;
            }
            if (!ready)
            {
                UpdateAudio(false, null);
                localWasInside = false;
                return;
            }
            if (navAsked)
            {
                navAsked = false;
                monsters.Begin(this);
            }
            var p = PlayerWarp.Local;
            bool localInside = p != null && !p.isPlayerDead && IsIn(p.transform.position);
            if (localInside && !localWasInside)
            {
                if (!SkipEnterMusic)
                {
                    StartEnterMusic();
                }
                SkipEnterMusic = false;
            }
            localWasInside = localInside;
            if (localInside && Time.time >= nextPositionLog)
            {
                // to read the way walked in the log afterwards
                nextPositionLog = Time.time + 10f;
                Plugin.Log.LogInfo($"Backrooms: player in {RoomAt(p.transform.position)?.name ?? "?"}, nearest way out {WayOut(p.transform.position):0} m to walk.");
            }
            if (localInside && p.transform.position.y < bounds.min.y - 6f && arrivals.Count > 0)
            {
                // should never happen; without this the game would kill the player at y = -600
                Plugin.Log.LogWarning($"Backrooms: player fell out of the world at {p.transform.position}.");
                p.TeleportPlayer(arrivals[0].position);
            }
            UpdateMachines(localInside ? p : null);
            WatchFrames(localInside);
        }

        private int lastGc, framesInside, slowFrames;
        private float slowest, nextHitchLog, nextFrameSummary, frameTimeSum;
        private double lastSpent;

        /// <summary>Slow frames in here go to the log, with what the mod itself spent and whether memory was being collected.</summary>
        private void WatchFrames(bool inside)
        {
            float dt = Time.unscaledDeltaTime;
            int gc = System.GC.CollectionCount(0);
            if (inside)
            {
                framesInside++;
                frameTimeSum += dt;
                slowest = Mathf.Max(slowest, dt);
                if (dt > 0.06f)
                {
                    slowFrames++;
                    if (Time.time >= nextHitchLog)
                    {
                        nextHitchLog = Time.time + 2f;
                        Plugin.Log.LogInfo($"Backrooms hitch: frame {dt * 1000f:0} ms; mod {lastSpent:0.0} ms; GC {(gc != lastGc ? "yes" : "no")}; {Debug()}");
                    }
                }
                if (Time.time >= nextFrameSummary && framesInside > 0)
                {
                    nextFrameSummary = Time.time + 30f;
                    Plugin.Log.LogInfo($"Backrooms frames: avg {framesInside / Mathf.Max(0.001f, frameTimeSum):0} fps, worst {slowest * 1000f:0} ms, {slowFrames} frames over 60 ms in the last {frameTimeSum:0} s; {Debug()}");
                    framesInside = slowFrames = 0;
                    frameTimeSum = slowest = 0f;
                }
            }
            lastGc = gc;
        }

        /// <summary>A facility door (main entrance or fire exit, either way) now and then leads here.</summary>
        [HarmonyPrefix]
        [HarmonyPatch(typeof(EntranceTeleport), nameof(EntranceTeleport.TeleportPlayer))]
        private static bool BeforeDoorTeleport(EntranceTeleport __instance)
        {
            if (Instance == null || !__instance.FindExitPoint() || !Instance.RollDoor())
            {
                return true;
            }
            __instance.FinishOpeningEntrance(playShutAudio: false);
            __instance.timeAtLastUse = Time.realtimeSinceStartup;
            Instance.Enter();
            return false;
        }
    }
}

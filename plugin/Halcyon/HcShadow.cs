using System.Collections;
using System.Collections.Generic;
using System.Linq;
using BowserMod.Company;
using BowserMod.World;
using GameNetcodeStuff;
using Unity.Netcode;
using UnityEngine;

namespace BowserMod.Halcyon
{
    /// <summary>
    /// A sombra da lua com rosto (HcFace) na lagoa: uma mancha enorme na água, sons que não deviam vir dali, cristais
    /// que enfraquecem e pássaros que se calam. Quem mexe na água chama a atenção dela: ela dá voltas cada vez mais
    /// perto e, se a pessoa continuar na água, puxa para o fundo. As pedras e o templo são seguros enquanto ficam
    /// fora d'água, e na areia seca ninguém é pego.
    /// O host simula e manda posição e intenção; cada cliente cuida do que se vê e ouve.
    /// </summary>
    internal class HcShadow : MonoBehaviour
    {
        private enum Mode : byte
        {
            Roam,
            Stalk,
            Strike,
            Retreat,
        }

        private const float Cell = 3f, Tick = 0.1f;
        private const float StalkAt = 30f, StrikeAt = 85f, Reach = 8.5f;
        private static readonly Vector2 Center = new Vector2(-48f, -14f), Radii = new Vector2(196f, 114f);

        public static HcShadow Instance { get; private set; }

        // estado que todos têm
        private Vector2 pos, shown, shownVel;
        private float heading, shownHeading, presence, strike, seen, radius = 13f;
        private Mode mode;
        private int target = -1;
        private bool known;

        // host
        private float[,] ground;
        private Vector2 origin, waypoint;
        private float[] heat;
        private Vector3[] last;
        private float tickLeft, modeTime, callLeft = 50f, orbit, orbitSign = 1f, awake, pace;
        private int leg = -1, round = 1;

        /// <summary>
        /// The round it swims all day, in sight of every shore: the bay north of the stepping stones, round the back of the temple, the bay south of
        /// them, and behind the main island. It never comes out of nowhere: whoever looks at the water long enough sees it pass.
        /// </summary>
        private static readonly Vector2[] Round =
        {
            new Vector2(-98f, 12f), new Vector2(-106f, 46f), new Vector2(-152f, 50f), new Vector2(-204f, 44f), new Vector2(-228f, -8f), new Vector2(-212f, -76f), new Vector2(-150f, -72f),
            new Vector2(-104f, -44f), new Vector2(-62f, -72f), new Vector2(-14f, -92f), new Vector2(44f, -84f), new Vector2(78f, -50f), new Vector2(84f, 18f), new Vector2(54f, 66f), new Vector2(2f, 84f),
            new Vector2(-28f, 62f), new Vector2(-66f, 34f),
        };

        /// <summary>Whether it is there today: drawn from the day's seed, the same for everyone.</summary>
        public static bool Here { get; private set; }
        /// <summary>Test: 1 = always, 0 = never, -1 = as drawn.</summary>
        public static int DebugHere = -1;
        private bool drawn;

        public Vector2 Shown => shown;
        public bool Hunting => known && (mode == Mode.Stalk || mode == Mode.Strike);
        public float Strike => mode == Mode.Strike ? Mathf.Max(0.02f, strike) : 0f;

        /// <summary>What the face looks at: whoever it hunts; awake, the person nearest to the shadow; asleep, the stepping stones.</summary>
        public Vector3 Gaze(bool awakeNow)
        {
            var all = StartOfRound.Instance.allPlayerScripts;
            var found = Hunting && target >= 0 && target < all.Length ? all[target] : null;
            float best = 260f;
            for (int i = 0; found == null && awakeNow && i < all.Length; i++)
            {
                var p = all[i];
                if (p != null && p.isPlayerControlled && !p.isPlayerDead && !p.isInsideFactory)
                {
                    best = Mathf.Min(best, Vector2.Distance(Flat(p), shown));
                }
            }
            for (int i = 0; found == null && awakeNow && best < 260f && i < all.Length; i++)
            {
                var p = all[i];
                if (p != null && p.isPlayerControlled && !p.isPlayerDead && !p.isInsideFactory && Vector2.Distance(Flat(p), shown) <= best + 0.01f)
                {
                    found = p;
                }
            }
            return found != null ? found.transform.position + Vector3.up : new Vector3(-62f, -4f, -14f);
        }

        private AudioSource near;
        private static bool dragging;

        public static void RegisterMessages()
        {
            Net.On("HcShadow", (sender, r) =>
            {
                r.ReadValueSafe(out Vector2 at);
                r.ReadValueSafe(out float angle);
                r.ReadValueSafe(out byte m);
                r.ReadValueSafe(out sbyte who);
                r.ReadValueSafe(out byte s);
                Instance?.OnState(at, angle, (Mode)m, who, s / 255f);
            });
            Net.On("HcCall", (sender, r) =>
            {
                r.ReadValueSafe(out byte kind);
                r.ReadValueSafe(out Vector3 at);
                Instance?.OnCall(kind, at);
            });
            Net.On("HcGrab", (sender, r) =>
            {
                r.ReadValueSafe(out byte who);
                r.ReadValueSafe(out Vector3 at);
                Instance?.OnGrab(who, at);
            });
        }

        private void Awake()
        {
            Instance = this;
            dragging = false;
        }

        private void Start()
        {
            var go = new GameObject("HcShadowSound");
            go.transform.SetParent(transform, false);
            near = Assets.ModAudio.AddSource(go, 9f, 62f);
            near.clip = HcMoon.Instance.Clip("moon_near");
            near.loop = true;
            near.volume = 0f;
            pos = shown = Round[9];
            if (Net.IsHost)
            {
                BuildGround();
                heat = new float[StartOfRound.Instance.allPlayerScripts.Length];
                last = new Vector3[heat.Length];
                NewWaypoint();
            }
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }
            if (dragging)
            {
                EndDrag(PlayerWarp.Local);
                ScreenFade.To(0f, 0.3f);
            }
        }

        private void Update()
        {
            HcPerf.Shadow.Start();
            Step();
            HcPerf.Shadow.Stop();
        }

        private void Step()
        {
            if (StartOfRound.Instance != null && !drawn && !StartOfRound.Instance.inShipPhase)
            {
                drawn = true;
                Here = new System.Random(StartOfRound.Instance.randomMapSeed + 11399).NextDouble() < ModConfig.HalcyonMoonChance.Value;
                Plugin.Log.LogInfo($"Halcyon: the moon {(Here ? "is there" : "is not there")} today.");
            }
            if (drawn && DebugHere >= 0)
            {
                Here = DebugHere == 1;
            }
            if (!ModConfig.HalcyonShadow.Value || HcMoon.Instance == null || StartOfRound.Instance == null || !drawn || !Here)
            {
                Here &= drawn && ModConfig.HalcyonShadow.Value;
                seen = presence = near.volume = 0f;
                Shader.SetGlobalVector("_HcShadow", Vector4.zero);
                Shader.SetGlobalVector("_HcShadow2", Vector4.zero);
                return;
            }
            // it is already on its round while the ship comes down
            if (Net.IsHost && !StartOfRound.Instance.inShipPhase)
            {
                tickLeft -= Time.deltaTime;
                if (tickLeft <= 0f)
                {
                    tickLeft += Tick;
                    if (tickLeft < 0f)
                    {
                        tickLeft = 0f;
                    }
                    Simulate();
                }
            }
            Present();
        }

        // ------------------------------------------------------------------ o que se percebe

        private void OnState(Vector2 at, float angle, Mode m, int who, float strikeNow)
        {
            if (!known)
            {
                known = true;
                shown = at;
                shownHeading = angle;
            }
            if (m == Mode.Strike && mode != Mode.Strike)
            {
                // o aviso: quem ainda está na água tem dois ou três segundos
                HcMoon.Instance.PlayAt("moon_surface", new Vector3(at.x, HcMoon.SeaLevel, at.y), 10f, 70f, 1f);
                if (IsLocal(who))
                {
                    HUDManager.Instance.ShakeCamera(ScreenShakeType.Small);
                    StartOfRound.Instance.fearLevel = Mathf.Max(StartOfRound.Instance.fearLevel, 0.75f);
                    StartOfRound.Instance.fearLevelIncreasing = false;
                }
            }
            pos = at;
            heading = angle;
            mode = m;
            target = who;
            strike = strikeNow;
        }

        private static bool IsLocal(int who)
        {
            var p = PlayerWarp.Local;
            return p != null && who >= 0 && (int)p.playerClientId == who;
        }

        private void Present()
        {
            var moon = HcMoon.Instance;
            var viewed = HcMoon.Viewed();
            shown = Vector2.SmoothDamp(shown, pos, ref shownVel, 0.28f);
            shownHeading = Mathf.LerpAngle(shownHeading * Mathf.Rad2Deg, heading * Mathf.Rad2Deg, Time.deltaTime * 1.6f) * Mathf.Deg2Rad;
            float want = !known ? 0f : mode == Mode.Roam ? 0.9f : mode == Mode.Retreat ? 0.7f : 1f;
            seen = Mathf.MoveTowards(seen, want, Time.deltaTime * 0.3f);
            presence = Mathf.MoveTowards(presence, known && (mode == Mode.Stalk || mode == Mode.Strike) ? 1f : 0f, Time.deltaTime * 0.35f);
            // no bote a mancha se fecha em volta da pessoa
            float size = mode == Mode.Strike ? Mathf.Lerp(17f, 9f, strike) : mode == Mode.Stalk ? 15f : Mathf.Lerp(13f, 21f, moon.Look.moon);
            radius = Mathf.MoveTowards(radius, size, Time.deltaTime * 4f);
            Shader.SetGlobalVector("_HcShadow", new Vector4(shown.x, -6f, shown.y, seen > 0.01f ? radius : 0f));
            Shader.SetGlobalVector("_HcShadow2", new Vector4(seen, 1f, shownHeading, 0f));

            near.transform.position = new Vector3(shown.x, HcMoon.SeaLevel - 1f, shown.y);
            bool outside = viewed != null && !viewed.isInsideFactory;
            float volume = !outside ? 0f : Mathf.Lerp(0.12f, 0.95f, presence) * seen * Mathf.Clamp01(ModConfig.HalcyonAmbienceVolume.Value * 1.4f);
            near.volume = Mathf.MoveTowards(near.volume, volume, Time.deltaTime * 0.6f);
            near.pitch = Mathf.MoveTowards(near.pitch, mode == Mode.Strike ? 1.16f : 0.94f, Time.deltaTime * 0.15f);
            if (near.volume > 0.002f && !near.isPlaying)
            {
                near.Play();
            }
            else if (near.volume <= 0.002f && near.isPlaying)
            {
                near.Pause();
            }
            if (outside && presence > 0.5f && viewed == PlayerWarp.Local && IsLocal(target) && StartOfRound.Instance.fearLevel < 0.35f)
            {
                StartOfRound.Instance.fearLevel = Mathf.MoveTowards(StartOfRound.Instance.fearLevel, 0.4f, Time.deltaTime * 0.2f);
            }
        }

        /// <summary>0..1: quanto ela pesa num lugar (cristais por perto enfraquecem).</summary>
        public float PresenceAt(Vector3 at)
        {
            float d = Vector2.Distance(new Vector2(at.x, at.z), shown);
            return Mathf.Lerp(0.35f, 1f, presence) * seen * (1f - Mathf.SmoothStep(0f, 1f, (d - 10f) / 22f));
        }

        /// <summary>0..1: silêncio dos pássaros e da música em volta da caça.</summary>
        public float HushAt(Vector3 at)
        {
            float d = Vector2.Distance(new Vector2(at.x, at.z), shown);
            return presence * (1f - Mathf.SmoothStep(0f, 1f, (d - 45f) / 40f));
        }

        private void OnCall(byte kind, Vector3 at)
        {
            var viewed = HcMoon.Viewed();
            if (viewed == null || viewed.isInsideFactory)
            {
                return;
            }
            string clip = kind == 0 ? "moon_call1" : kind == 1 ? "moon_call2" : kind == 2 ? "moon_call3" : kind == 3 ? "moon_mimic" : "moon_surface";
            var s = HcMoon.Instance.PlayAt(clip, at, 14f, kind == 4 ? 80f : 260f, kind == 3 ? 0.6f : 0.8f);
            if (s != null)
            {
                s.pitch = Random.Range(0.92f, 1.04f);
            }
        }

        // ------------------------------------------------------------------ captura

        private void OnGrab(byte who, Vector3 at)
        {
            HcFace.Instance?.Hold();
            HcMoon.Instance.PlayAt("moon_grab", at, 8f, 90f, 1f);
            HcMoon.Instance.PlayAt("splash", at, 6f, 50f, 1f);
            var p = PlayerWarp.Local;
            if (IsLocal(who) && p != null && !p.isPlayerDead && !dragging)
            {
                StartCoroutine(Drag(p));
            }
        }

        /// <summary>No cliente de quem foi pego: some para baixo e a tela escurece devagar.</summary>
        private IEnumerator Drag(PlayerControllerB p)
        {
            bool own = Mario.MarioPlayer.IsLocalMario(p) || Leon.LeonPlayer.IsLocalLeon(p);
            dragging = true;
            var start = p.transform.position;
            HUDManager.Instance.ShakeCamera(ScreenShakeType.Big);
            StartOfRound.Instance.fearLevel = 1f;
            if (!own)
            {
                p.inSpecialInteractAnimation = true;
            }
            HcMoon.Instance.OneShot("moon_pull", 0.9f);
            ScreenFade.To(1f, 2.9f);
            for (float t = 0f; t < 3.4f; t += Time.deltaTime)
            {
                if (p.isPlayerDead)
                {
                    break;
                }
                if (!own)
                {
                    var side = new Vector3(shown.x - start.x, 0f, shown.y - start.z);
                    float k = Mathf.SmoothStep(0f, 1f, t / 3.4f);
                    Place(p, start + Vector3.ClampMagnitude(side, 5f) * k + Vector3.down * (3.2f * k));
                }
                yield return null;
            }
            EndDrag(p);
            if (!p.isPlayerDead)
            {
                // de volta à superfície do fundo antes de morrer: o que a pessoa carregava cai num lugar alcançável
                Place(p, start + Vector3.up * 0.2f);
                p.KillPlayer(Vector3.zero, ModConfig.HalcyonShadowLeavesBody.Value, CauseOfDeath.Drowning);
            }
            yield return new WaitForSeconds(0.6f);
            ScreenFade.To(0f, 1.6f);
        }

        private static void Place(PlayerControllerB p, Vector3 at)
        {
            bool cc = p.thisController.enabled;
            p.thisController.enabled = false;
            p.transform.position = at;
            p.thisController.enabled = cc;
            p.fallValue = 0f;
            p.fallValueUncapped = 0f;
        }

        private static void EndDrag(PlayerControllerB p)
        {
            dragging = false;
            if (p != null)
            {
                p.inSpecialInteractAnimation = false;
                p.fallValue = 0f;
                p.fallValueUncapped = 0f;
            }
        }

        // ------------------------------------------------------------------ host: o mapa da água

        private void BuildGround()
        {
            origin = Center - Radii - Vector2.one * 12f;
            int w = Mathf.CeilToInt((Radii.x + 12f) * 2f / Cell), h = Mathf.CeilToInt((Radii.y + 12f) * 2f / Cell);
            ground = new float[w, h];
            for (int i = 0; i < w; i++)
            {
                for (int j = 0; j < h; j++)
                {
                    var from = new Vector3(origin.x + (i + 0.5f) * Cell, 60f, origin.y + (j + 0.5f) * Cell);
                    ground[i, j] = Physics.Raycast(from, Vector3.down, out var hit, 110f, 1 << 8, QueryTriggerInteraction.Ignore) ? hit.point.y : -17f;
                }
            }
        }

        private float GroundAt(Vector2 p)
        {
            int i = Mathf.FloorToInt((p.x - origin.x) / Cell), j = Mathf.FloorToInt((p.y - origin.y) / Cell);
            return i < 0 || j < 0 || i >= ground.GetLength(0) || j >= ground.GetLength(1) ? 10f : ground[i, j];
        }

        private bool Wet(Vector2 p) => GroundAt(p) < HcMoon.SeaLevel - 1.25f;

        /// <summary>The next place of its round. Now and then, more often towards the night, it turns back or goes to the water somebody is near.</summary>
        private void NewWaypoint()
        {
            RefreshOpen();
            fieldLeft = 0f;
            if (leg < 0)
            {
                // start of the day, or back from a hunt: from the place of the round that is nearest
                leg = Nearest(pos);
                round = Random.value < 0.5f ? 1 : -1;
            }
            else
            {
                if (Random.value < 0.08f)
                {
                    round = -round;
                }
                leg = (leg + round + Round.Length) % Round.Length;
                if (Random.value < 0.12f + 0.25f * awake)
                {
                    var outside = new List<Vector2>();
                    foreach (var p in StartOfRound.Instance.allPlayerScripts)
                    {
                        if (p != null && p.isPlayerControlled && !p.isPlayerDead && !p.isInsideFactory && !p.isInHangarShipRoom && p.transform.position.y > -40f)
                        {
                            outside.Add(Flat(p));
                        }
                    }
                    if (outside.Count > 0)
                    {
                        // by the short way round, not across
                        int to = Nearest(outside[Random.Range(0, outside.Count)]), d = (to - leg + Round.Length) % Round.Length;
                        round = d == 0 ? round : d <= Round.Length / 2 ? 1 : -1;
                    }
                }
            }
            waypoint = Roomy(Round[leg]);
        }

        private static int Nearest(Vector2 p)
        {
            int best = 0;
            for (int i = 1; i < Round.Length; i++)
            {
                if ((Round[i] - p).sqrMagnitude < (Round[best] - p).sqrMagnitude)
                {
                    best = i;
                }
            }
            return best;
        }

        /// <summary>The place with the most room around it within a few steps of this one.</summary>
        private Vector2 Roomy(Vector2 p)
        {
            var c = NearestOpen(p);
            var best = c;
            for (int a = -4; a <= 4; a++)
            {
                for (int b = -4; b <= 4; b++)
                {
                    if (Inside(c.x + a, c.y + b) && Open(c.x + a, c.y + b) && room[c.x + a, c.y + b] > room[best.x, best.y])
                    {
                        best = new Vector2Int(c.x + a, c.y + b);
                    }
                }
            }
            return CellCenter(best);
        }

        /// <summary>Água funda o bastante para ela, contando as pedras isoladas (passa por baixo delas).</summary>
        private bool Open(int i, int j) => openMap[i, j];

        /// <summary>Refeito só quando a maré muda de verdade: a busca de caminho consulta isto dezenas de milhares de vezes.</summary>
        private void RefreshOpen()
        {
            if (openMap != null && Mathf.Abs(openLevel - HcMoon.SeaLevel) < 0.06f)
            {
                return;
            }
            int w = ground.GetLength(0), h = ground.GetLength(1);
            openMap = openMap ?? new bool[w, h];
            openLevel = HcMoon.SeaLevel;
            for (int i = 0; i < w; i++)
            {
                for (int j = 0; j < h; j++)
                {
                    openMap[i, j] = IsOpen(i, j);
                }
            }
            // steps to the nearest thing that stands out of the water, a single stone too: it is wide and keeps away from them
            room = room ?? new byte[w, h];
            float limit = HcMoon.SeaLevel - 1.25f;
            for (int i = 0; i < w; i++)
            {
                for (int j = 0; j < h; j++)
                {
                    room[i, j] = (byte)(ground[i, j] < limit ? Wide : 0);
                }
            }
            for (int r = 1; r < Wide; r++)
            {
                for (int i = 1; i < w - 1; i++)
                {
                    for (int j = 1; j < h - 1; j++)
                    {
                        if (room[i, j] == Wide && (room[i - 1, j] == r - 1 || room[i + 1, j] == r - 1 || room[i, j - 1] == r - 1 || room[i, j + 1] == r - 1))
                        {
                            room[i, j] = (byte)r;
                        }
                    }
                }
            }
            fieldLeft = 0f;
        }

        private const int Wide = 5;
        private byte[,] room;

        private bool[,] openMap;
        private float openLevel;

        private bool IsOpen(int i, int j)
        {
            float limit = HcMoon.SeaLevel - 1.25f;
            if (i < 1 || j < 1 || i >= ground.GetLength(0) - 1 || j >= ground.GetLength(1) - 1)
            {
                return false;
            }
            if (ground[i, j] < limit)
            {
                return true;
            }
            int wet = 0;
            for (int a = -1; a <= 1; a++)
            {
                for (int b = -1; b <= 1; b++)
                {
                    wet += ground[i + a, j + b] < limit ? 1 : 0;
                }
            }
            return wet >= 5;
        }

        private bool Inside(int i, int j) => i >= 0 && j >= 0 && i < ground.GetLength(0) && j < ground.GetLength(1);

        private Vector2Int CellOf(Vector2 p) => new Vector2Int(
            Mathf.Clamp(Mathf.FloorToInt((p.x - origin.x) / Cell), 1, ground.GetLength(0) - 2),
            Mathf.Clamp(Mathf.FloorToInt((p.y - origin.y) / Cell), 1, ground.GetLength(1) - 2));

        private Vector2 CellCenter(Vector2Int c) => origin + new Vector2((c.x + 0.5f) * Cell, (c.y + 0.5f) * Cell);

        private Vector2Int NearestOpen(Vector2 p)
        {
            var c = CellOf(p);
            for (int r = 0; r < 40; r++)
            {
                var best = c;
                float dist = float.MaxValue;
                for (int a = -r; a <= r; a++)
                {
                    for (int b = -r; b <= r; b++)
                    {
                        if (Mathf.Max(Mathf.Abs(a), Mathf.Abs(b)) == r && Inside(c.x + a, c.y + b) && Open(c.x + a, c.y + b) && a * a + b * b < dist)
                        {
                            dist = a * a + b * b;
                            best = new Vector2Int(c.x + a, c.y + b);
                        }
                    }
                }
                if (dist < float.MaxValue)
                {
                    return best;
                }
            }
            return c;
        }

        /// <summary>Passos até o destino por água, a partir do destino (refeito duas vezes por segundo: maré e alvo mudam).</summary>
        private void BuildField(Vector2 goal)
        {
            int w = ground.GetLength(0), h = ground.GetLength(1);
            field = field ?? new int[w, h];
            for (int i = 0; i < w; i++)
            {
                for (int j = 0; j < h; j++)
                {
                    field[i, j] = int.MaxValue;
                }
            }
            var start = NearestOpen(goal);
            foreach (var b in near8)
            {
                b.Clear();
            }
            near8[0].Enqueue(start);
            field[start.x, start.y] = 0;
            // steps cost more the closer something stands: it takes the open water where there is any
            for (int cost = 0, idle = 0; idle < near8.Length; cost++)
            {
                var bucket = near8[cost % near8.Length];
                idle = bucket.Count == 0 ? idle + 1 : 0;
                while (bucket.Count > 0)
                {
                    var c = bucket.Dequeue();
                    if (field[c.x, c.y] != cost)
                    {
                        continue;
                    }
                    foreach (var n in Around)
                    {
                        var k = c + n;
                        if (!Open(k.x, k.y))
                        {
                            continue;
                        }
                        int next = cost + StepCost[room[k.x, k.y]];
                        if (next < field[k.x, k.y])
                        {
                            field[k.x, k.y] = next;
                            near8[next % near8.Length].Enqueue(k);
                        }
                    }
                }
            }
        }

        private static readonly int[] StepCost = { 11, 8, 5, 3, 2, 1 };
        private readonly Queue<Vector2Int>[] near8 = Enumerable.Range(0, 12).Select(_ => new Queue<Vector2Int>()).ToArray();

        private static readonly Vector2Int[] Around =
        {
            new Vector2Int(1, 0), new Vector2Int(-1, 0), new Vector2Int(0, 1), new Vector2Int(0, -1),
            new Vector2Int(1, 1), new Vector2Int(-1, 1), new Vector2Int(1, -1), new Vector2Int(-1, -1),
        };

        private int[,] field;
        private float fieldLeft;

        private void Steer(Vector2 to, float speed)
        {
            if ((to - pos).magnitude < 0.5f)
            {
                return;
            }
            RefreshOpen();
            fieldLeft -= Tick;
            if (fieldLeft <= 0f || field == null)
            {
                // passeando, o destino fica parado: não precisa refazer tão cedo
                fieldLeft = mode == Mode.Stalk ? 0.6f : 4f;
                BuildField(to);
            }
            var c = CellOf(pos);
            var aim = to;
            if (!Open(c.x, c.y))
            {
                // ficou no raso (a maré baixou): volta para a água funda mais perto
                aim = CellCenter(NearestOpen(pos));
            }
            else if (field[c.x, c.y] == int.MaxValue)
            {
                // outra bacia, sem ligação: desliza por baixo, devagar
                speed *= 0.6f;
            }
            else
            {
                for (int step = 0; step < 4 && field[c.x, c.y] > 0; step++)
                {
                    var next = c;
                    foreach (var n in Around)
                    {
                        var k = c + n;
                        if (field[k.x, k.y] < field[next.x, next.y])
                        {
                            next = k;
                        }
                    }
                    c = next;
                }
                if (field[c.x, c.y] > 0)
                {
                    aim = CellCenter(c);
                }
            }
            Swim(aim, speed, mode == Mode.Stalk ? 62f : 30f);
        }

        /// <summary>Something this large does not turn on the spot: it swims where it looks, turns slowly and slows down in a bend.</summary>
        private void Swim(Vector2 aim, float speed, float turn)
        {
            var d = aim - pos;
            if (d.magnitude < 0.05f)
            {
                return;
            }
            float off = Mathf.DeltaAngle(heading * Mathf.Rad2Deg, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg);
            // no room ahead: a tighter bend
            var ahead = CellOf(pos + new Vector2(Mathf.Cos(heading), Mathf.Sin(heading)) * 9f);
            if (!Open(ahead.x, ahead.y))
            {
                turn *= 1.8f;
                speed *= 0.6f;
            }
            speed *= Mathf.Lerp(1f, 0.35f, Mathf.InverseLerp(25f, 120f, Mathf.Abs(off)));
            pace = Mathf.MoveTowards(pace, speed, (speed > pace ? 2.2f : 5f) * Tick);
            heading += Mathf.Clamp(off, -turn * Tick, turn * Tick) * Mathf.Deg2Rad;
            pos += new Vector2(Mathf.Cos(heading), Mathf.Sin(heading)) * Mathf.Min(pace * Tick, d.magnitude);
        }

        // ------------------------------------------------------------------ host: a caça

        /// <summary>0 = fora do alcance dela; 1 = dentro d'água; um pouco menos em cima de uma pedra coberta pela maré.</summary>
        private static float Exposed(PlayerControllerB p)
        {
            if (p == null || !p.isPlayerControlled || p.isPlayerDead || p.isInsideFactory || p.isInElevator || p.isInHangarShipRoom || p.isClimbingLadder)
            {
                return 0f;
            }
            var feet = p.transform.position;
            if (feet.y < -40f || HcMoon.InCourt(feet))
            {
                return 0f;
            }
            float depth = HcMoon.SeaLevel - feet.y;
            bool stone = Physics.Raycast(feet + Vector3.up * 0.4f, Vector3.down, out var hit, 1.2f, 1 << 8, QueryTriggerInteraction.Ignore) && hit.collider.CompareTag("Rock");
            if (stone)
            {
                return depth > 0.95f ? 0.7f : 0f;
            }
            // só dentro d'água, a qualquer hora: na areia seca, mesmo na beira, ninguém é pego
            return depth > 0.35f ? 1f : 0f;
        }

        private void Simulate()
        {
            var sor = StartOfRound.Instance;
            var moon = HcMoon.Instance;
            var players = sor.allPlayerScripts;
            var phase = moon.Look.phase;
            awake = Mathf.Clamp01(phase.y * 0.6f + phase.z);
            float anger = (0.65f * phase.x + 1.4f * phase.y + 2.4f * phase.z) * (moon.TideFree ? 1.3f : 1f) * (1f + 0.2f * moon.DrainsUsed) * ModConfig.HalcyonShadowAggression.Value;
            int best = -1;
            for (int i = 0; i < players.Length && i < heat.Length; i++)
            {
                var p = players[i];
                float exposed = Exposed(p);
                float speed = p != null ? Mathf.Min(8f, new Vector2(p.transform.position.x - last[i].x, p.transform.position.z - last[i].z).magnitude / Tick) : 0f;
                last[i] = p != null ? p.transform.position : Vector3.zero;
                if (exposed > 0f)
                {
                    // parado quase não chama; correr e pular na água chama muito
                    heat[i] += (1.0f + speed * 0.62f) * exposed * anger * HcRelic.Lure(p) * Tick;
                }
                else
                {
                    heat[i] -= (p != null && p.isInsideFactory ? 30f : 11f) * Tick;
                }
                heat[i] = Mathf.Clamp(heat[i], Time.time < keenUntil && exposed > 0f ? 90f : 0f, 100f);
                if (heat[i] > 0f && (best < 0 || heat[i] > heat[best]))
                {
                    best = i;
                }
            }
            modeTime += Tick;
            float now = 0f;
            switch (mode)
            {
                case Mode.Roam:
                    if (best >= 0 && heat[best] >= StalkAt)
                    {
                        Set(Mode.Stalk, best);
                        orbitSign = Random.value < 0.5f ? 1f : -1f;
                        var from = pos - Flat(players[best]);
                        orbit = Mathf.Atan2(from.y, from.x);
                        callLeft = 2.5f;
                        break;
                    }
                    Steer(waypoint, Mathf.Lerp(3.6f, 4.8f, awake));
                    if ((waypoint - pos).magnitude < 11f || modeTime > 70f)
                    {
                        modeTime = 0f;
                        NewWaypoint();
                    }
                    break;
                case Mode.Stalk:
                    if (best < 0 || heat[best] < 12f)
                    {
                        Set(Mode.Roam, -1);
                        leg = -1;
                        NewWaypoint();
                        break;
                    }
                    if (best != target && (target < 0 || heat[best] > heat[target] + 12f))
                    {
                        target = best;
                    }
                    var at = Flat(players[target]);
                    float d = (at - pos).magnitude, k = Mathf.InverseLerp(StalkAt, StrikeAt, heat[target]);
                    // voltas que vão fechando
                    float ring = Mathf.Lerp(34f, 7f, k);
                    orbit += orbitSign * Tick * Mathf.Lerp(0.16f, 0.55f, k);
                    var goal = at + new Vector2(Mathf.Cos(orbit), Mathf.Sin(orbit)) * ring;
                    Steer(goal, d > 50f ? 11f : Mathf.Lerp(5f, 7.5f, k) * Mathf.Lerp(0.9f, 1.15f, awake));
                    if (heat[target] >= StrikeAt && d < 16f)
                    {
                        Set(Mode.Strike, target);
                    }
                    break;
                case Mode.Strike:
                    float wind = Mathf.Lerp(3.1f, 2.1f, phase.z);
                    now = Mathf.Clamp01(modeTime / wind);
                    var prey = Flat(players[target]);
                    Swim(prey, 9f, 170f);
                    if (modeTime < wind)
                    {
                        break;
                    }
                    if (Exposed(players[target]) > 0f && (prey - pos).magnitude < Reach)
                    {
                        byte who = (byte)target;
                        var where = players[target].transform.position;
                        Plugin.Log.LogInfo($"Halcyon: the moon took player {who}.");
                        // (in the quick check nobody dies, and it stays as eager as the step asks for)
                        keenUntil = TestTour.Running ? keenUntil : 0f;
                        Net.ToAll("HcGrab", w =>
                        {
                            w.WriteValueSafe(who);
                            w.WriteValueSafe(where);
                        });
                        for (int i = 0; i < heat.Length; i++)
                        {
                            // whoever else is in the water has not become less interesting
                            heat[i] *= i == who ? 0f : 0.5f;
                        }
                        Set(Mode.Retreat, -1);
                        modeTime = -4f;
                    }
                    else
                    {
                        heat[target] = 38f;
                        Set(Mode.Retreat, -1);
                    }
                    leg = -1;
                    NewWaypoint();
                    break;
                case Mode.Retreat:
                    Steer(waypoint, 6f);
                    if (modeTime > 9f)
                    {
                        Set(Mode.Roam, -1);
                    }
                    break;
            }
            Calls(phase);
            var sent = pos;
            float angle = heading;
            byte m = (byte)mode, s = (byte)Mathf.RoundToInt(now * 255f);
            sbyte t = (sbyte)target;
            Net.ToAll("HcShadow", w =>
            {
                w.WriteValueSafe(sent);
                w.WriteValueSafe(angle);
                w.WriteValueSafe(m);
                w.WriteValueSafe(t);
                w.WriteValueSafe(s);
            }, NetworkDelivery.UnreliableSequenced);
        }

        private static Vector2 Flat(PlayerControllerB p) => new Vector2(p.transform.position.x, p.transform.position.z);

        private void Set(Mode m, int who)
        {
            // a transição para o bote é avisada em OnState, igual para host e clientes
            if (m == Mode.Strike)
            {
                OnState(pos, heading, m, who, 0f);
            }
            mode = m;
            target = who;
            modeTime = 0f;
            fieldLeft = 0f;
        }

        private void Calls(Vector4 phase)
        {
            callLeft -= Tick;
            if (callLeft > 0f || mode == Mode.Strike)
            {
                return;
            }
            bool hunting = mode == Mode.Stalk;
            byte kind = hunting ? (byte)(Random.value < 0.45f ? 2 : 4) : Random.value < 0.12f + 0.3f * phase.y + 0.2f * phase.z ? (byte)3 : (byte)Random.Range(0, 2);
            callLeft = hunting ? Random.Range(8f, 15f) : Random.Range(75f, 150f) * phase.x + Random.Range(38f, 75f) * phase.y + Random.Range(22f, 48f) * phase.z;
            var at = new Vector3(pos.x, HcMoon.SeaLevel, pos.y);
            Net.ToAll("HcCall", w =>
            {
                w.WriteValueSafe(kind);
                w.WriteValueSafe(at);
            });
        }

        /// <summary>Is there water it can swim in within this many metres?</summary>
        private bool OpenNear(Vector2 p, float far)
        {
            RefreshOpen();
            for (int i = 0; i < 8; i++)
            {
                var c = CellOf(p + new Vector2(Mathf.Cos(i * Mathf.PI / 4f), Mathf.Sin(i * Mathf.PI / 4f)) * far);
                if (Open(c.x, c.y))
                {
                    return true;
                }
            }
            return false;
        }

        private float keenUntil;

        /// <summary>The quick check (host): the next three minutes it comes at once for whoever is in the water. Where to stand: up to the hips in the lagoon, near this point.</summary>
        public Vector3? DebugKeen(Vector3 near0)
        {
            keenUntil = Time.time + 600f;
            if (mode == Mode.Retreat)
            {
                Set(Mode.Roam, -1);
            }
            for (float r = 6f; r < 90f; r += 3f)
            {
                for (int i = 0; i < 24; i++)
                {
                    var o = Quaternion.Euler(0f, i * 15f, 0f) * Vector3.forward * r;
                    var from = new Vector3(near0.x + o.x, HcMoon.SeaLevel + 6f, near0.z + o.z);
                    if (Physics.Raycast(from, Vector3.down, out var h, 9f, StartOfRound.Instance.collidersAndRoomMaskAndDefault, QueryTriggerInteraction.Ignore) && !h.collider.CompareTag("Rock")
                        && HcMoon.SeaLevel - h.point.y > 0.6f && HcMoon.SeaLevel - h.point.y < 1.1f && !HcMoon.InCourt(h.point) && OpenNear(new Vector2(h.point.x, h.point.z), 5f))
                    {
                        pos = new Vector2(h.point.x, h.point.z) + new Vector2(o.x, o.z).normalized * 45f;
                        return h.point;
                    }
                }
            }
            return null;
        }

        /// <summary>Teste (host): vem agora atrás do jogador local, ou do jogador dado.</summary>
        public void DebugHunt(float amount, int player = -1)
        {
            var p = player < 0 ? PlayerWarp.Local : StartOfRound.Instance.allPlayerScripts[player];
            if (Net.IsHost && heat != null && p != null)
            {
                heat[(int)p.playerClientId] = amount;
                pos = Flat(p) + new Vector2(30f, 0f);
            }
        }

        /// <summary>Test (host): swims this many seconds at once and tells where it was, with the room it had.</summary>
        public string DebugPatrol(float seconds)
        {
            if (ground == null)
            {
                return "patrol: not the host";
            }
            var way = new System.Text.StringBuilder("patrol:");
            var clock = System.Diagnostics.Stopwatch.StartNew();
            double worst = 0;
            for (float t = 0f; t < seconds; t += Tick)
            {
                double before = clock.Elapsed.TotalMilliseconds;
                modeTime += Tick;
                Steer(waypoint, Mathf.Lerp(3.6f, 4.8f, awake));
                if ((waypoint - pos).magnitude < 11f || modeTime > 70f)
                {
                    modeTime = 0f;
                    NewWaypoint();
                }
                worst = System.Math.Max(worst, clock.Elapsed.TotalMilliseconds - before);
                if (Mathf.Repeat(t, 2f) < Tick)
                {
                    var c = CellOf(pos);
                    way.Append(System.FormattableString.Invariant($" {pos.x:0},{pos.y:0},{room[c.x, c.y]},{leg}"));
                }
            }
            return way.ToString() + System.FormattableString.Invariant($" | worst step {worst:0.0} ms");
        }

        public string DebugState()
        {
            var p = PlayerWarp.Local;
            float h = heat != null && p != null ? heat[(int)p.playerClientId] : -1f;
            return $"{mode} target {target} heat {h:0} at {pos.x:0},{pos.y:0} presence {presence:0.00} sea {HcMoon.SeaLevel:0.00} | {(HcFace.Instance != null ? HcFace.Instance.DebugState() : "no face")}";
        }
    }
}

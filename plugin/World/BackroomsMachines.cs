using System.Collections.Generic;
using System.Linq;
using BowserMod.Assets;
using GameNetcodeStuff;
using TMPro;
using Unity.Netcode;
using UnityEngine;

namespace BowserMod.World
{
    /// <summary>
    /// What can be used in the Backrooms, each thing good and bad at once: the soda machine that leans a little further with every can,
    /// the counter that still takes orders but is heard far and wide, the ORACLE that shows the way and tells the monsters who asked,
    /// two slides that go one way only, the pits full of balls. And a cat that knows where the way out is. The host decides, everybody
    /// sees the same.
    /// </summary>
    internal partial class BackroomsManager
    {
        private enum Use : byte
        {
            Soda,
            Bell,
            Oracle,
        }

        private sealed class Machine
        {
            public int id;
            public Use use;
            public Room room;
            public Transform at, slot, screen;
            public InteractTrigger trigger;
            public Quaternion stand;
            public TextMeshPro text;
            public MeshRenderer picture;
            // soda: how far it leans, and how it falls
            public float lean, leanTo, speed;
            public bool falling, down;
            // the host's own
            public int count, limit;
            public float next, serveAt, riseAt;
            public Collider[] solid;
        }

        private sealed class Slide
        {
            public Vector3[] way;
            public float[] far;
        }

        private const float SodaHeight = 2.6f, OracleSeconds = 45f;
        private const byte Clunk = 0, Serve = 1, Tip = 2, Rise = 3, Answer = 4, Nobody = 5;

        private readonly List<Machine> machines = new List<Machine>();
        private readonly List<Slide> slides = new List<Slide>();
        private readonly List<BoxCollider> balls = new List<BoxCollider>();
        private readonly List<(Transform cat, Transform head, Quaternion rest)> cats = new List<(Transform, Transform, Quaternion)>();
        private float answerUntil = -1f, catCheck, rideAt, rideSpeed, rideAgain;
        private Slide ride;
        private bool inBalls;
        private readonly Dictionary<PlayerControllerB, (Vector3 at, float next)> wading = new Dictionary<PlayerControllerB, (Vector3, float)>();

        private static readonly (string room, string says)[] Says =
        {
            ("Lobby", "THE FIRST HALL"), ("Maze", "YELLOW ROOMS"), ("Pillars", "THE PILLARS"), ("SodaHall", "BLUE MACHINES"), ("Diner", "THE DINER"), ("Nursery", "THE NURSERY"),
            ("Hotel", "THE HOTEL"), ("Office", "THE OFFICE"), ("Kiosk", "THE KIOSK"), ("Attic", "THE ATTIC"), ("Oracle", "HERE"), ("Flats", "THE FLATS"),
            ("PoolHall", "THE POOL HALL"), ("PoolKnot", "THE POOLS"), ("GreenTunnel", "THE GREEN TUNNEL"), ("GreenStairs", "THE FLOODED STAIRS"), ("StairWater", "THE SHAFT"), ("Slides", "THE SLIDES"),
            ("BallPit", "THE BALL PIT"), ("PlayDark", "THE DARK PLAYROOM"), ("Tubes", "THE TUBES"), ("Funhall", "THE FUN HALL"), ("Balconies", "THE BALCONIES"), ("RailTunnel", "THE RAILS"),
        };

        private static void RegisterMachines()
        {
            Net.On("BkUse", (s, r) =>
            {
                r.ReadValueSafe(out int id);
                Instance?.HostUse(id);
            });
            Net.On("BkDo", (s, r) =>
            {
                r.ReadValueSafe(out int id);
                r.ReadValueSafe(out byte what);
                r.ReadValueSafe(out float value);
                Instance?.Do(id, what, value);
            });
        }

        private void SetupMachines(List<(Room room, Transform t)> found, int seed)
        {
            StopMachines();
            Machine Add(Use use, Room room, Transform at)
            {
                var m = new Machine { id = machines.Count, use = use, room = room, at = at, stand = at.rotation, limit = 3 + (seed / 7 + machines.Count * 5 & 3) };
                machines.Add(m);
                return m;
            }
            foreach (var (room, t) in found)
            {
                switch (t.name)
                {
                    case "BK_Soda":
                        var soda = Add(Use.Soda, room, t);
                        soda.slot = t.Find("BK_SodaSlot");
                        soda.trigger = Button(soda, t, t.InverseTransformPoint(t.Find("BK_SodaButton").position), new Vector3(1.3f, 2.5f, 0.3f), "Get a can : [E]"); // the whole front of it
                        ScanNode.Create(t, new Vector3(0f, 1.6f, 0.2f), "Soda machine", "It is not bolted down", ScanNode.Info, 1, 9);
                        break;
                    case "BK_Bell":
                        var bell = Add(Use.Bell, room, t);
                        bell.slot = found.First(f => f.room == room && f.t.name == "BK_Tray").t;
                        bell.trigger = Button(bell, t, Vector3.zero, new Vector3(0.5f, 0.5f, 0.5f), "Ring for service : [E]");
                        break;
                    case "BK_Oracle":
                        var oracle = Add(Use.Oracle, room, t);
                        oracle.screen = found.First(f => f.room == room && f.t.name == "BK_OracleScreen").t;
                        oracle.picture = oracle.screen.Find("Screen")?.GetComponent<MeshRenderer>();
                        oracle.trigger = Button(oracle, t, Vector3.zero, new Vector3(1.8f, 0.8f, 0.9f), "Ask for the way : [E]");
                        oracle.text = Lettering(oracle.screen);
                        break;
                    case "BK_Balls":
                        balls.Add(t.GetComponent<BoxCollider>());
                        break;
                    case "BK_Cat":
                        var head = t.Find("BK_CatHead");
                        cats.Add((t, head, head.localRotation));
                        break;
                    default:
                        if (t.name.StartsWith("BK_Slide"))
                        {
                            var way = t.Cast<Transform>().Where(c => c.name.StartsWith("P")).OrderBy(c => c.name).Select(c => c.position).ToArray();
                            var far = new float[way.Length];
                            for (int i = 1; i < way.Length; i++)
                            {
                                far[i] = far[i - 1] + (way[i] - way[i - 1]).magnitude;
                            }
                            slides.Add(new Slide { way = way, far = far });
                        }
                        break;
                }
            }
        }

        private InteractTrigger Button(Machine m, Transform parent, Vector3 local, Vector3 size, string tip)
        {
            var t = Company.DrillFx.Trigger(parent, "InteractTrigger", local, size, 0f, p => Net.ToHost("BkUse", w => w.WriteValueSafe(m.id)));
            t.hoverTip = tip;
            t.holdInteraction = false;
            t.cooldownTime = 1.2f;
            t.interactable = true;
            return t;
        }

        private static TextMeshPro Lettering(Transform screen)
        {
            var go = new GameObject("Text");
            go.transform.SetParent(screen, false);
            // text is read from behind its own forward
            go.transform.localPosition = new Vector3(0f, 0f, 0.02f);
            go.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            var t = go.AddComponent<TextMeshPro>();
            t.font = HUDManager.Instance.controlTipLines[0].font;
            t.fontSize = 1.28f;
            t.color = new Color(0.45f, 1f, 0.62f);
            t.alignment = TextAlignmentOptions.TopLeft;
            t.rectTransform.sizeDelta = new Vector2(1.36f, 1.04f);
            t.enableWordWrapping = true;
            t.gameObject.SetActive(false);
            return t;
        }

        private void StopMachines()
        {
            EndRide(PlayerWarp.Local, false);
            Wade(PlayerWarp.Local, false);
            machines.Clear();
            slides.Clear();
            balls.Clear();
            cats.Clear();
            wading.Clear();
            answerUntil = -1f;
        }

        // ------------------------------------------------------------------ the host decides

        private void HostDo(Machine m, byte what, float value = 0f) => Net.ToAll("BkDo", w =>
        {
            w.WriteValueSafe(m.id);
            w.WriteValueSafe(what);
            w.WriteValueSafe(value);
        });

        private static bool Anyone(Vector3 at, float reach) => StartOfRound.Instance.allPlayerScripts.Any(p => p != null && p.isPlayerControlled && !p.isPlayerDead && (p.transform.position - at).sqrMagnitude < reach * reach);

        private void HostUse(int id)
        {
            if (!Net.IsHost || !ready || id < 0 || id >= machines.Count || Time.time < machines[id].next)
            {
                return;
            }
            var m = machines[id];
            switch (m.use)
            {
                case Use.Soda:
                    if (m.falling || m.down)
                    {
                        return;
                    }
                    m.next = Time.time + 1.4f;
                    m.count++;
                    if (m.count >= m.limit)
                    {
                        HostDo(m, Tip);
                        m.riseAt = Time.time + 24f;
                        return;
                    }
                    Items.BackroomsScrap.HostSpawnGameItem(new[] { "Red soda" }, m.slot.position + m.at.forward * 0.15f, "Backrooms, soda machine");
                    HostDo(m, Clunk, m.count * 3.4f + 1.5f);
                    break;
                case Use.Bell:
                    m.next = Time.time + 6f;
                    m.count++;
                    HostDo(m, Clunk);
                    m.serveAt = m.count <= m.limit ? Time.time + 3.6f : 0f;
                    break;
                case Use.Oracle:
                    m.next = Time.time + OracleSeconds + 30f;
                    HostDo(m, Answer);
                    monsters.HostCall("the ORACLE was asked");
                    break;
            }
        }

        private void HostTick(Machine m)
        {
            if (m.use == Use.Bell && m.serveAt > 0f && Time.time > m.serveAt)
            {
                m.serveAt = 0f;
                if (m.count >= m.limit)
                {
                    // the last order of the day: somebody comes, but not with food
                    HostDo(m, Nobody);
                    monsters.HostCall("the last order at the counter");
                    return;
                }
                Items.BackroomsScrap.HostSpawnGameItem(new[] { "Jar of pickles", "Candy", "Red soda", "Tea kettle", "Cookie mold pan" }, m.slot.position + Vector3.up * 0.1f, "Backrooms, counter");
                HostDo(m, Serve);
            }
            if (m.use == Use.Soda && m.down && m.riseAt > 0f && Time.time > m.riseAt && !Anyone(m.at.position, 6f))
            {
                m.riseAt = 0f;
                m.count = 0;
                m.limit = Random.Range(3, 7);
                HostDo(m, Rise);
            }
        }

        // ------------------------------------------------------------------ everybody sees and hears it

        private void Noise(Vector3 at, float range, float loud)
        {
            if (RoundManager.Instance != null)
            {
                RoundManager.Instance.PlayAudibleNoise(at, range, loud, 0, false, 14660);
            }
        }

        private void Do(int id, byte what, float value)
        {
            if (!ready || id < 0 || id >= machines.Count)
            {
                return;
            }
            var m = machines[id];
            switch (what)
            {
                case Clunk when m.use == Use.Soda:
                    m.leanTo = value;
                    ModAudio.PlayAt("bk_can", m.slot.position, 0.8f, 2f, 24f);
                    ModAudio.PlayAt("bk_creak", m.at.position + Vector3.up * 1.5f, 0.35f + value * 0.03f, 2f, 22f, 0.5f);
                    Noise(m.at.position, 14f, 0.5f);
                    break;
                case Clunk:
                    ModAudio.PlayAt("bk_bell", m.at.position, 0.9f, 4f, 60f);
                    Noise(m.at.position, 38f, 0.9f);
                    break;
                case Tip:
                    m.falling = true;
                    m.speed = 6f;
                    m.trigger.interactable = false;
                    ModAudio.PlayAt("bk_creak", m.at.position + Vector3.up * 1.5f, 1f, 3f, 34f);
                    break;
                case Rise:
                    m.down = false;
                    m.leanTo = 0f;
                    ModAudio.PlayAt("bk_creak", m.at.position + Vector3.up, 0.6f, 2f, 24f);
                    break;
                case Serve:
                    ModAudio.PlayAt("bk_plate", m.slot.position, 0.8f, 2f, 24f);
                    break;
                case Nobody:
                    ModAudio.PlayAt("bk_far_door", m.slot.position + Vector3.right * 4f, 1f, 4f, 40f);
                    break;
                case Answer:
                    ModAudio.PlayAt("bk_oracle", m.at.position, 0.8f, 3f, 45f);
                    Noise(m.at.position, 45f, 1f);
                    Reveal(m);
                    break;
            }
        }

        /// <summary>For a while the lamps on the way to the nearest door burn brighter and all others sink.</summary>
        private void Reveal(Machine m)
        {
            var through = new List<Room>();
            float far = Steps(m.at.position, null, through);
            foreach (var r in rooms)
            {
                r.wish = through.Contains(r) ? 1.35f : 0.3f;
            }
            answerUntil = Time.time + OracleSeconds;
            var names = new List<string>();
            foreach (var r in through)
            {
                string says = Says.FirstOrDefault(s => r.name.StartsWith(s.room)).says;
                if (says != null && says != "HERE" && (names.Count == 0 || names[names.Count - 1] != says))
                {
                    names.Add(says);
                }
            }
            names.Add("THE DOOR");
            m.text.text = $"NEAREST DOOR: {far:0} M\n\n{string.Join(" > ", names)}\n\nFOLLOW THE LIGHT.\nALL HAVE HEARD IT.";
            m.text.gameObject.SetActive(true);
            Screen_(m, 0.5f);
            Plugin.Log.LogInfo($"Backrooms: ORACLE answers {far:0} m, {string.Join(" > ", names)}.");
        }

        /// <summary>The next picture of the screen's sheet, by a quarter of its width.</summary>
        private void Screen_(Machine m, float shift)
        {
            if (m.picture == null)
            {
                return;
            }
            m.picture.GetPropertyBlock(block);
            block.SetVector("_BaseColorMap_ST", new Vector4(1f, 1f, shift, 0f));
            block.SetVector("_EmissiveColorMap_ST", new Vector4(1f, 1f, shift, 0f));
            m.picture.SetPropertyBlock(block);
            block.Clear();
        }

        private void UpdateMachines(PlayerControllerB local)
        {
            float dt = Time.deltaTime;
            foreach (var m in machines)
            {
                if (m.use == Use.Soda)
                {
                    Lean(m, local, dt);
                }
                if (Net.IsHost)
                {
                    HostTick(m);
                }
            }
            if (answerUntil > 0f && Time.time > answerUntil)
            {
                answerUntil = -1f;
                foreach (var r in rooms)
                {
                    r.wish = 1f;
                }
                foreach (var m in machines.Where(m => m.text != null))
                {
                    m.text.gameObject.SetActive(false);
                    Screen_(m, 0f);
                }
            }
            Look(dt);
            UpdateBalls(local);
            UpdateRide(local, dt);
        }

        private void Lean(Machine m, PlayerControllerB local, float dt)
        {
            if (m.falling)
            {
                float was = m.lean;
                if (m.solid == null)
                {
                    // solid, it would only push away whoever it falls on
                    m.solid = m.at.GetComponentsInChildren<Collider>().Where(c => !c.isTrigger && c.enabled).ToArray();
                    Solid(m, false);
                }
                m.speed += dt * (30f + 520f * Mathf.Sin(m.lean * Mathf.Deg2Rad));
                m.lean = Mathf.Min(90f, m.lean + m.speed * dt);
                m.at.rotation = m.stand * Quaternion.Euler(m.lean, 0f, 0f);
                if (was < 72f && m.lean >= 72f && local != null)
                {
                    var v = Quaternion.Inverse(m.stand) * (local.transform.position - m.at.position);
                    if (Mathf.Abs(v.x) < 0.85f && v.z > -0.1f && v.z < SodaHeight && v.y < 1.2f && v.y > -0.6f)
                    {
                        local.KillPlayer(m.stand * new Vector3(0f, -4f, 2f), true, CauseOfDeath.Crushing);
                    }
                }
                if (m.lean >= 90f)
                {
                    m.falling = false;
                    m.down = true;
                    Solid(m, true);
                    m.solid = null;
                    m.leanTo = 90f;
                    ModAudio.PlayAt("bk_fall", m.at.position + m.stand * new Vector3(0f, 0.4f, 1.2f), 1f, 5f, 70f);
                    Noise(m.at.position, 45f, 1f);
                    if (local != null && (local.transform.position - m.at.position).sqrMagnitude < 14f * 14f)
                    {
                        HUDManager.Instance.ShakeCamera(ScreenShakeType.Big);
                    }
                }
                return;
            }
            if (m.down || Mathf.Abs(m.lean - m.leanTo) < 0.01f)
            {
                return;
            }
            // by itself, slowly, when nobody is near
            m.lean = Mathf.MoveTowards(m.lean, m.leanTo, dt * (m.leanTo > 0f ? 6f : 14f));
            m.at.rotation = m.stand * Quaternion.Euler(m.lean, 0f, 0f);
            if (m.lean <= 0.01f)
            {
                m.trigger.interactable = true;
            }
        }

        private static void Solid(Machine m, bool on)
        {
            foreach (var c in m.solid)
            {
                c.enabled = on;
            }
        }

        /// <summary>The cat turns its head to where the way out is, at its own pace.</summary>
        private readonly List<Vector3> catWay = new List<Vector3>();
        private readonly List<float> catYaw = new List<float>();

        private void Look(float dt)
        {
            if (cats.Count == 0)
            {
                return;
            }
            catCheck -= dt;
            if (catCheck <= 0f || catYaw.Count != cats.Count)
            {
                catCheck = 5f;
                catYaw.Clear();
                foreach (var (cat, _, _) in cats)
                {
                    catWay.Clear();
                    Steps(cat.position, catWay, null);
                    var to = catWay.Count > 0 ? cat.InverseTransformDirection(catWay[0] - cat.position) : Vector3.forward;
                    catYaw.Add(Mathf.Clamp(Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg, -150f, 150f));
                }
            }
            for (int i = 0; i < cats.Count; i++)
            {
                cats[i].head.localRotation = Quaternion.RotateTowards(cats[i].head.localRotation, cats[i].rest * Quaternion.Euler(0f, catYaw[i], 0f), dt * 28f);
            }
        }

        // ------------------------------------------------------------------ balls

        private void UpdateBalls(PlayerControllerB local)
        {
            bool deep = false;
            foreach (var p in StartOfRound.Instance.allPlayerScripts)
            {
                if (balls.Count == 0 || p == null || !p.isPlayerControlled || p.isPlayerDead || !IsIn(p.transform.position))
                {
                    continue;
                }
                var at = p.transform.position;
                if (!balls.Any(b => b.bounds.Contains(at + Vector3.up * 0.15f)))
                {
                    wading.Remove(p);
                    continue;
                }
                deep |= p == local;
                if (!wading.TryGetValue(p, out var w))
                {
                    w = (at, 0f);
                }
                if (Time.time >= w.next)
                {
                    float moved = (at - w.at).magnitude;
                    if (moved > 0.25f || w.next == 0f)
                    {
                        ModAudio.PlayAt("bk_balls" + Random.Range(1, 4), at, Mathf.Clamp(0.25f + moved * 0.2f, 0.25f, 0.6f), 2f, 20f);
                        Noise(at, 13f, 0.45f);
                    }
                    w = (at, Time.time + 0.45f);
                }
                wading[p] = w;
            }
            Wade(local, deep);
        }

        /// <summary>Slow in there, the way the game does it for its own quicksand.</summary>
        private void Wade(PlayerControllerB p, bool on)
        {
            if (on == inBalls)
            {
                return;
            }
            inBalls = on;
            p = p != null ? p : PlayerWarp.Local;
            if (p != null)
            {
                p.isMovementHindered = Mathf.Max(0, p.isMovementHindered + (on ? 1 : -1));
            }
        }

        // ------------------------------------------------------------------ the slides

        private void UpdateRide(PlayerControllerB p, float dt)
        {
            if (ride == null)
            {
                if (p == null || Time.time < rideAgain || p.inSpecialInteractAnimation || Mario.MarioPlayer.IsLocalMario(p) || Leon.LeonPlayer.IsLocalLeon(p))
                {
                    return;
                }
                foreach (var s in slides)
                {
                    var to = s.way[0] - p.transform.position;
                    if (to.x * to.x + to.z * to.z < 0.75f * 0.75f && Mathf.Abs(to.y) < 1.3f)
                    {
                        ride = s;
                        rideAt = 0f;
                        rideSpeed = 2.5f;
                        ModAudio.PlayAt("bk_slide", p.transform.position, 0.8f, 3f, 30f);
                        break;
                    }
                }
                return;
            }
            float end = ride.far[ride.far.Length - 1];
            if (p == null || p.isPlayerDead || (At(rideAt) - p.transform.position).sqrMagnitude > 36f)
            {
                // something stronger took them: the ship's teleporter
                EndRide(p, false);
                return;
            }
            rideSpeed = Mathf.Min(rideSpeed + dt * 5.5f, 11f);
            rideAt = Mathf.Min(rideAt + rideSpeed * dt, end);
            bool cc = p.thisController.enabled;
            p.thisController.enabled = false;
            p.transform.position = At(rideAt) + Vector3.up * 0.05f;
            p.thisController.enabled = cc;
            p.fallValue = p.fallValueUncapped = 0f;
            p.ResetFallGravity();
            if (rideAt >= end)
            {
                EndRide(p, true);
            }
        }

        private Vector3 At(float metres)
        {
            int i = 1;
            while (i < ride.far.Length - 1 && ride.far[i] < metres)
            {
                i++;
            }
            return Vector3.Lerp(ride.way[i - 1], ride.way[i], Mathf.InverseLerp(ride.far[i - 1], ride.far[i], metres));
        }

        private void EndRide(PlayerControllerB p, bool splash)
        {
            if (ride == null)
            {
                return;
            }
            var way = ride.way;
            ride = null;
            rideAgain = Time.time + 1.5f;
            if (splash && p != null)
            {
                p.externalForceAutoFade += Vector3.ProjectOnPlane(way[way.Length - 1] - way[way.Length - 2], Vector3.up).normalized * 9f;
                ModAudio.PlayAt("bk_splash", p.transform.position, 0.9f, 4f, 40f);
                Noise(p.transform.position, 25f, 0.8f);
            }
        }

        /// <summary>Test: into the middle of a pit of balls, or to the top of a slide.</summary>
        public Vector3 DebugSpot(string what) => what == "balls" ? balls[0].transform.position + Vector3.up : slides[0].way[0] + Vector3.up * 0.3f;

        /// <summary>Test: what the machines are doing, or use one like a player.</summary>
        public IEnumerable<string> DebugMachines(int use)
        {
            if (use >= 0)
            {
                Net.ToHost("BkUse", w => w.WriteValueSafe(use));
            }
            return machines.Select(m => $"machine {m.id} {m.use} in {m.room.name} at {m.at.position} count {m.count}/{m.limit} lean {m.lean:0} down {m.down}").Concat(new[] { Debug() + $", {slides.Count} slides, {balls.Count} ball pits, riding {ride != null}, in balls {inBalls}" }).Concat(balls.Select(b => $"  balls {b.bounds} on {b.enabled} {b.gameObject.activeInHierarchy}, local player {PlayerWarp.Local.transform.position}")).Concat(slides.Select(s => $"  slide {s.way[0]} to {s.way[s.way.Length - 1]}, {s.far[s.far.Length - 1]:0} m"));
        }
    }
}

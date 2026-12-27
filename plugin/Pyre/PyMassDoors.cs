using System.Collections.Generic;
using System.Linq;
using BowserMod.World;
using DunGen;
using GameNetcodeStuff;
using UnityEngine;
using UnityEngine.AI;

namespace BowserMod.Pyre
{
    /// <summary>
    /// The other thing the Multitude does: no wall walks, it shuts the rooms of the flesh, from the bottom up. Flesh comes up at the far end of a room and
    /// runs to its way out, and in the doors a mouth with teeth closes meanwhile. The rooms go in the order of their distance from the front door, the
    /// farthest first, so what is still open always has its shortest way out; where nobody is left it hurries, and so it is always at somebody's heels.
    /// And wherever the heart is carried, up to the front door, the doors around it come alive: they look at the bearer, draw back, and bite.
    /// Above the flesh it comes up in the room the bearer stays in (PyMassSurge). Once the heart is out of the building everything opens again.
    /// </summary>
    internal sealed partial class PyMass
    {
        /// <summary>Metres a second the flesh runs through a room, and how many times quicker where nobody is left. (4.2 and 2.6 were too quick for the user.)</summary>
        private const float FrontSpeed = 3.4f, Hurry = 1.8f;

        private const float WarnTime = 3.2f, Jamb = 2.05f, Tall = 4.3f;
        private const int Upstairs = 999;

        private sealed class Door
        {
            public Vector3 at;
            public Quaternion turn;
            public int step;
            public float shut, seed;
            public GameObject solid;
            public bool rang, done, bites, joined;
            /// <summary>0 to 1: how much it has come alive because the heart is near.</summary>
            public float live;
            public int phase;
            public PyFlesh flesh;
            public readonly Bag bag = new Bag();
            public float laid = -9f, laidShut = -1f;
        }

        private sealed class Step
        {
            public List<Tile> rooms = new List<Tile>();
            public float time;
            public readonly Dictionary<Tile, Ground> floors = new Dictionary<Tile, Ground>();
        }

        private readonly List<Door> doors = new List<Door>();
        private readonly List<Step> steps = new List<Step>();

        /// <summary>Rooms from the front door.</summary>
        private readonly Dictionary<Tile, int> far = new Dictionary<Tile, int>();

        private void DoorsSetup()
        {
            var way = dungeon.MainPathTiles;
            int sink = -1;
            for (int i = 0; i < way.Count; i++)
            {
                sink = way[i].name.StartsWith("CaveDown") ? i : sink;
            }
            if (sink < 0 || sink + 1 >= way.Count)
            {
                return;
            }
            // whatever lies on the floor of the flesh, however one gets there
            float level = way[way.Count - 1].transform.position.y + 2f;
            far.Clear();
            far[way[0]] = 0;
            var line = new Queue<Tile>();
            line.Enqueue(way[0]);
            while (line.Count > 0)
            {
                var t = line.Dequeue();
                foreach (var n in DunLayout.Next(t))
                {
                    if (!far.ContainsKey(n))
                    {
                        far[n] = far[t] + 1;
                        line.Enqueue(n);
                    }
                }
            }
            var low = far.Where(k => k.Key.transform.position.y <= level && !k.Key.name.StartsWith("CaveDown")).GroupBy(k => k.Value).OrderByDescending(g => g.Key).ToList();
            var used = new HashSet<Doorway>();
            foreach (var g in low)
            {
                var s = new Step { rooms = g.Select(k => k.Key).ToList() };
                // long enough to cross the longest of them at a run, after the warning
                float size = s.rooms.Max(t => Mathf.Max(t.Bounds.size.x, t.Bounds.size.z));
                s.time = WarnTime + Mathf.Clamp(size / (FrontSpeed * Pace), 4.5f, 17f) + (steps.Count == 0 ? /* whoever has just pulled the heart out needs a moment to understand */ 4f : 0f);
                foreach (var t in s.rooms)
                {
                    foreach (var d in t.UsedDoorways)
                    {
                        if (d.ConnectedDoorway == null || !used.Add(d))
                        {
                            continue;
                        }
                        used.Add(d.ConnectedDoorway);
                        doors.Add(new Door { at = d.transform.position, turn = Quaternion.LookRotation(d.transform.forward), step = steps.Count, seed = doors.Count * 3.7f, bites = doors.Count % 4 != 3 });
                    }
                }
                steps.Add(s);
            }
            // and all others, which only bite: not those of the first room
            foreach (var t in far.Keys)
            {
                foreach (var d in t.UsedDoorways)
                {
                    if (d.ConnectedDoorway == null || t == way[0] || d.ConnectedDoorway.Tile == way[0] || !used.Add(d))
                    {
                        continue;
                    }
                    used.Add(d.ConnectedDoorway);
                    doors.Add(new Door { at = d.transform.position, turn = Quaternion.LookRotation(d.transform.forward), step = Upstairs, seed = doors.Count * 3.7f, bites = doors.Count % 4 != 3 });
                }
            }
        }

        /// <summary>Host: one room after the other. Where nobody is left it hurries, so that it is always at somebody's heels.</summary>
        private void HostShut()
        {
            HostSurge(Time.deltaTime);
            float rate = 1f, t = Time.time - step0;
            if (step < steps.Count && t > WarnTime * 0.6f && !HeartAway && !All.Any(p => Alive(p) && steps[step].rooms.Any(r => r.Bounds.SqrDistance(p.transform.position + Vector3.up) < 3.5f * 3.5f)))
            {
                rate = Hurry;
                step0 -= Time.deltaTime * (rate - 1f);
            }
            if (Mathf.Abs(netGo.x - rate) > 0.1f)
            {
                netGo = new Vector3(rate, 0f, 0f);
                Tell();
            }
            if (step < steps.Count && Time.time - step0 > steps[step].time)
            {
                Swallow(steps[step]);
                step++;
                step0 = Time.time;
                Plugin.Log.LogInfo(step < steps.Count ? $"Multitude: shuts {string.Join(", ", steps[step].rooms.Select(r => r.name.Replace("(Clone)", "")))} in {steps[step].time:0} s ({step + 1} of {steps.Count})." : "Multitude: everything at the bottom is shut.");
                Tell();
            }
        }

        /// <summary>Host: whatever else lived in there is gone too.</summary>
        private void Swallow(Step s)
        {
            foreach (var e in RoundManager.Instance.SpawnedEnemies.ToArray())
            {
                if (e != null && !e.isEnemyDead && !e.isOutside && e.enemyType != null && e.enemyType.canDie && s.rooms.Contains(RoomOf(e.transform.position)))
                {
                    Plugin.Log.LogInfo($"Multitude: shut {e.enemyType.enemyName} in.");
                    e.KillEnemyOnOwnerClient();
                }
            }
        }

        // ------------------------------------------------------------------ the doors around the heart

        private const float BiteNear = 23f, /* less than this lies hidden in the depth of the frame */ BiteRest = 0.34f;

        /// <summary>The same on every copy, so that two people see the same mouth shut.</summary>
        private static float Clock => Unity.Netcode.NetworkManager.Singleton != null ? (float)(Unity.Netcode.NetworkManager.Singleton.ServerTime.Time % 7200.0) : Time.time;

        private static float BiteLong(Door d) => 4.3f + 0.9f * Mathf.Repeat(d.seed * 0.37f, 1f);

        /// <summary>Seconds of its round: it rests open, draws back for a moment (that is the warning), bites, holds and lets go.</summary>
        private static float BiteAt(Door d) => Mathf.Repeat(Clock + d.seed * 1.7f, BiteLong(d));

        private static float Bite(Door d, out int phase)
        {
            float t = BiteAt(d) - (BiteLong(d) - 2.3f);
            phase = t < 0f ? 0 : t < 0.75f ? 1 : t < 1.42f ? 2 : 3;
            return t < 0f ? BiteRest + 0.02f * Mathf.Sin(Clock * 1.4f + d.seed) - 0.02f : t < 0.75f ? Mathf.Lerp(BiteRest, 0.13f, Mathf.SmoothStep(0f, 1f, t / 0.6f)) : t < 0.97f ? Mathf.Lerp(0.13f, 0.97f, (t - 0.75f) / 0.22f) : t < 1.42f ? 0.97f : Mathf.Lerp(0.97f, BiteRest, Mathf.SmoothStep(0f, 1f, (t - 1.42f) / 0.88f));
        }

        /// <summary>Test walks: is there a mouth right ahead that one should not walk into now?</summary>
        public static bool Bites(Vector3 from, Vector3 to)
        {
            var m = Instance;
            if (m == null || m.state != Is.Shut)
            {
                return false;
            }
            foreach (var d in m.doors)
            {
                var q = d.at - from;
                q.y = 0f;
                float ahead = Vector3.Dot(q, to);
                if (d.live > 0.4f && ahead > 1.0f && ahead < 2.6f && q.magnitude < 3.2f && (d.shut > BiteRest + 0.02f || BiteLong(d) - 2.3f + 0.75f - BiteAt(d) < 1.1f))
                {
                    return true;
                }
            }
            return false;
        }

        private int heardStep = -1;
        private float heardRoar = -99f;

        /// <summary>It has begun with the next rooms: it is heard from down there, and felt when it is near.</summary>
        private void Call(PlayerControllerB me)
        {
            if (state != Is.Shut || heardStep == step || step >= steps.Count)
            {
                heardStep = state == Is.Shut ? step : -1;
                return;
            }
            heardStep = step;
            if (Time.time - heardRoar < 7f)
            {
                return;
            }
            heardRoar = roarAt = Time.time;
            var from = steps[step].rooms.OrderBy(r => (r.Bounds.center - me.transform.position).sqrMagnitude).First().Bounds;
            hell.PlayAt("mt_roar", new Vector3(from.center.x, from.min.y + 2f, from.center.z), 9f, 95f, 1f);
            if (Alive(me) && from.SqrDistance(me.transform.position) < 20f * 20f)
            {
                HUDManager.Instance.ShakeCamera(ScreenShakeType.Long);
                StartOfRound.Instance.fearLevel = Mathf.Max(StartOfRound.Instance.fearLevel, 0.6f);
            }
        }

        private void DoorsFrame(float dt)
        {
            bool cooling = state == Is.Cool;
            if (state != Is.Shut && !cooling || doors.Count == 0)
            {
                SurgeClear();
                return;
            }
            if (!Net.IsHost && state == Is.Shut && netGo.x > 1f)
            {
                step0 -= Time.deltaTime * (netGo.x - 1f);
            }
            float t = Time.time - step0;
            var me = Me;
            Call(me);
            // (whether it is out for good is the host's business)
            bool hunts = state == Is.Shut && heart != null && Since > 4f && hell.Inside(HeartAt);
            var bearer = hunts ? HeartAt : Vector3.zero;
            for (int i = 0; i < doors.Count; i++)
            {
                var d = doors[i];
                // those around whoever carries the heart come alive
                bool near = hunts && d.bites && d.step > step && Mathf.Abs(d.at.y - bearer.y) < 6f && (d.at - bearer).sqrMagnitude < BiteNear * BiteNear;
                d.live = Mathf.MoveTowards(d.live, near ? 1f : 0f, dt / (near ? 2.2f : 1.3f));
                float to = d.step < step ? 1f : d.step > step || cooling && d.step == step ? BiteRest * Mathf.SmoothStep(0f, 1f, d.live) : t < 0.4f ? 0f : t < WarnTime ? 0.32f * Mathf.Clamp01((t - 0.4f) / 1.5f) : Mathf.Lerp(0.32f, 1f, Mathf.Pow(Mathf.Clamp01((t - WarnTime) / (steps[step].time - WarnTime)), 1.6f));
                if (cooling)
                {
                    to = Mathf.Min(d.shut, 1f - Mathf.SmoothStep(0f, 1f, (Since - 2.5f) / (CoolTime - 2.5f)));
                }
                bool biting = d.live >= 1f && !cooling && d.step > step;
                if (biting)
                {
                    float jaw = Bite(d, out int phase);
                    // (it joins in where its round begins, and not in the middle of a bite)
                    d.joined |= phase == 0 && d.shut <= BiteRest + 0.03f;
                    if (d.joined)
                    {
                        if (phase != d.phase && hell.CameraNear(d.at, 34f))
                        {
                            if (phase == 1)
                            {
                                hell.PlayAt("mt_swell", d.at + Vector3.up * 2f, 4f, 26f, 0.7f, 1.55f);
                            }
                            else if (phase == 2)
                            {
                                hell.PlayAt("mt_shut", d.at + Vector3.up * 2f, 5f, 38f, 0.85f, 1.12f);
                                if (Alive(me) && (d.at - me.transform.position).sqrMagnitude < 9f * 9f)
                                {
                                    HUDManager.Instance.ShakeCamera(ScreenShakeType.Small);
                                }
                            }
                        }
                        d.phase = phase;
                        d.shut = jaw;
                    }
                }
                else
                {
                    d.joined = false;
                    d.phase = 0;
                }
                if (!d.joined)
                {
                    d.shut = Mathf.MoveTowards(d.shut, to, dt * 0.6f);
                }
                if (!d.rang && d.shut > 0.01f)
                {
                    d.rang = true;
                    hell.PlayAt("mt_swell", d.at + Vector3.up * 2f, 6f, 48f, 0.9f, 0.9f + 0.2f * Mathf.Repeat(d.seed, 1f));
                }
                if (!d.done && d.shut > 0.97f && d.step <= step)
                {
                    d.done = true;
                    hell.PlayAt("mt_shut", d.at + Vector3.up * 2f, 7f, 60f, 1f);
                    if (Alive(me) && (d.at - me.transform.position).sqrMagnitude < 16f * 16f)
                    {
                        HUDManager.Instance.ShakeCamera(ScreenShakeType.Big);
                    }
                }
                Solid(d, d.shut > 0.9f && d.step <= step && !cooling);
                if (d.shut < 0.01f)
                {
                    d.rang = false;
                    continue;
                }
                if (!cooling && d.shut > BiteRest + 0.02f && Alive(me))
                {
                    // what is still open is in the middle
                    var q = Quaternion.Inverse(d.turn) * (me.transform.position + Vector3.up * 0.9f - d.at);
                    if (Mathf.Abs(q.z) < (d.joined ? 0.85f : 1.0f) && Mathf.Abs(q.x) < Jamb + 0.1f && q.y > -0.5f && q.y < Tall && (Mathf.Abs(q.x) > Jamb * (1f - d.shut) + 0.12f || d.shut > 0.88f))
                    {
                        Take(me, d.joined ? "in a door that bit" : "in a door that shut");
                    }
                }
                if (PyHell.ViewInside && hell.CameraNear(d.at, 60f))
                {
                    Plug(d, i);
                    if (hunts && hell.CameraNear(d.at, 40f))
                    {
                        Watch(d, bearer);
                    }
                }
            }
            for (int s = Mathf.Max(0, step - 2); s <= Mathf.Min(step, steps.Count - 1); s++)
            {
                // the front of it, from the far end of the room (0) to its way out (1): it gets there when the doors are shut
                float front = s < step ? 1.2f : (t - WarnTime) / Mathf.Max(steps[s].time - WarnTime, 0.1f) * 1.08f;
                Fill(steps[s], front, s < step - 1 || s == step - 1 && t > 2.5f, cooling, me);
            }
            SurgeFrame(cooling, me);
        }

        private static readonly Vector3[] Sockets = { new Vector3(-1f, 1.75f, 0.17f), new Vector3(1f, 2.65f, 0.21f), new Vector3(0.45f, 9f, 0.15f) };

        /// <summary>Eyes in the flesh of a door, on both of its sides. They follow the bearer.</summary>
        private void Watch(Door d, Vector3 bearer)
        {
            float wide = Mathf.Clamp01(d.shut / BiteRest);
            if (wide < 0.3f || d.shut > 0.995f)
            {
                return;
            }
            float side = Quaternion.Inverse(d.turn) * (bearer - d.at) is var q && q.z < 0f ? -1f : 1f;
            for (int i = 0; i < Sockets.Length; i++)
            {
                var o = Sockets[(i + (int)d.seed) % Sockets.Length];
                float shut = Mathf.Min(d.shut, 0.75f);
                // on the lip, halfway between the frame and the hole
                var p = o.y > 5f ? new Vector3(o.x, Tall - 0.22f - Tall * 0.27f * shut, 0f) : new Vector3(o.x * Jamb * (1f - 0.6f * shut), o.y, 0f);
                p.z = side * 0.74f;
                var at = d.at + d.turn * p;
                var look = Quaternion.LookRotation(bearer + Vector3.up * 1.5f - at);
                float r = o.z * wide;
                Add(Matrix4x4.TRS(at, look, Vector3.one * r), (int)PyFlesh.Part.Eye);
                float lid = d.phase == 1 ? 14f : 0f;
                Add(Matrix4x4.TRS(at, look * Quaternion.Euler(-34f - lid, 0f, 0f), Vector3.one * r), (int)PyFlesh.Part.Lid);
                Add(Matrix4x4.TRS(at, look * Quaternion.Euler(28f + lid, 0f, 180f), Vector3.one * r), (int)PyFlesh.Part.Lid);
            }
        }

        private readonly PyFlesh.Slice frame = PyFlesh.Slice.Arch(2.1f, 4.4f);

        /// <summary>The flesh of one door. It is made when somebody first comes near, and again only as often as it takes.</summary>
        private void Plug(Door d, int number)
        {
            d.flesh = d.flesh ?? new PyFlesh(64, 14, 6, 8, 0);
            var root = Matrix4x4.TRS(d.at, d.turn, Vector3.one);
            d.flesh.Settle();
            Show(d.flesh, root);
            d.bag.Pour(this, root);
            float wait = !hell.CameraNear(d.at, 26f) ? 0.4f : Mathf.Abs(d.shut - d.laidShut) > 0.0005f ? 0f : 0.05f;
            if (Time.time - d.laid >= wait)
            {
                d.laid = Time.time + 0.013f * (number % 4) * (wait > 0f ? 1f : 0f);
                d.laidShut = d.shut;
                d.bag.count = 0;
                d.flesh.Begin(frame, frame, 0.75f, -0.75f, d.shut, Time.time * 0.8f + d.seed * 11f, d.seed * 3f, 0.7f, 0f, Vector3.forward * 5f, true, d.bag);
            }
        }

        private void Solid(Door d, bool on)
        {
            if (on && d.solid == null)
            {
                d.solid = new GameObject("Py.Shut") { layer = 8, tag = "Rock" };
                d.solid.transform.SetParent(transform, false);
                d.solid.transform.SetPositionAndRotation(d.at + Vector3.up * Tall / 2f, d.turn);
                var b = d.solid.AddComponent<BoxCollider>();
                b.size = new Vector3(2f * Jamb + 0.3f, Tall, 1.6f);
                var o = d.solid.AddComponent<NavMeshObstacle>();
                o.shape = NavMeshObstacleShape.Box;
                o.size = b.size;
                o.carving = true;
            }
            if (d.solid != null && d.solid.activeSelf != on)
            {
                d.solid.SetActive(on);
            }
        }

        // ------------------------------------------------------------------ what happens behind the doors

        /// <summary>
        /// The room fills from the floor, as a front that comes from its far end and drives everybody to the way out. Whoever is still in there when it stands
        /// is one of them.
        /// </summary>
        private void Fill(Step s, float front, bool full, bool cooling, PlayerControllerB me)
        {
            float melt = cooling ? 1f - Mathf.SmoothStep(0f, 1f, (Since - 2f) / (CoolTime - 2f)) : 1f;
            if (!PyHell.ViewInside || front < 0f)
            {
                return;
            }
            var eye = me.isPlayerDead && me.spectatedPlayerScript != null ? me.spectatedPlayerScript.transform.position : me.transform.position;
            bool mine = Alive(me) && !cooling, touched = false;
            var feet = me.transform.position;
            foreach (var room in s.rooms)
            {
                var b = room.Bounds;
                bool inside = b.Contains(eye + Vector3.up);
                // through the door one sees it coming
                if (!inside && b.SqrDistance(eye + Vector3.up) > 13f * 13f)
                {
                    continue;
                }
                if (mine && full)
                {
                    b.Expand(new Vector3(-1.8f, 0f, -1.8f));
                    touched |= b.Contains(feet + Vector3.up);
                }
                if (!s.floors.TryGetValue(room, out var floor))
                {
                    s.floors[room] = floor = Floor(room);
                }
                float reach = floor.gap * 0.72f;
                for (int i = 0; i < floor.at.Count; i++)
                {
                    float a = Mathf.Repeat(i * 0.618f, 1f), c = Mathf.Repeat(i * 0.377f, 1f), k = Mathf.SmoothStep(0f, 1f, (front - floor.when[i] * 0.94f - 0.05f * a) / 0.09f) * melt;
                    if (k < 0.02f)
                    {
                        continue;
                    }
                    var p = floor.at[i];
                    touched |= mine && inside && k > 0.7f && (p - feet).sqrMagnitude < reach * reach;
                    Add(Matrix4x4.TRS(p + Vector3.down * (1f - k) * 2.1f + Vector3.up * 0.06f * Mathf.Sin(Time.time * 1.3f + a * 6f), Quaternion.Euler(8f * Mathf.Sin(Time.time * 0.9f + c * 6f), Yaw(eye - p, c * 360f), 8f * (a - 0.5f)), Vector3.one * (i % 3 == 0 ? 1.0f + 0.3f * c : 1.25f + 0.5f * c)), (int)PyFlesh.Part.Figure0 + (i % 3 == 0 ? i % 4 : 4));
                    if (i % 3 == 1 && k > 0.5f)
                    {
                        // and it looks at them
                        float big = 1.25f + 0.5f * c;
                        var side = eye - p;
                        side.y = 0f;
                        var ball = p + side.normalized * 0.62f * big + Vector3.up * (1.28f * big - (1f - k) * 2.1f);
                        var look = Quaternion.LookRotation(eye + Vector3.up * 1.6f - ball);
                        float r = (0.22f + 0.20f * a) * Mathf.Clamp01((k - 0.5f) * 3f);
                        Add(Matrix4x4.TRS(ball, look, Vector3.one * r), (int)PyFlesh.Part.Eye);
                        Add(Matrix4x4.TRS(ball, look * Quaternion.Euler(-38f, 0f, 0f), Vector3.one * r), (int)PyFlesh.Part.Lid);
                        Add(Matrix4x4.TRS(ball, look * Quaternion.Euler(30f, 0f, 180f), Vector3.one * r), (int)PyFlesh.Part.Lid);
                    }
                }
            }
            if (touched)
            {
                Take(me, full ? "in a room that was shut" : "in a room that filled");
            }
        }

        /// <summary>Where flesh comes up in a room, and when: 0 at its far end, 1 at the door that leads up and out.</summary>
        private sealed class Ground
        {
            public readonly List<Vector3> at = new List<Vector3>();
            public readonly List<float> when = new List<float>();
            public float gap;
        }

        private Ground Floor(Tile r)
        {
            var l = new Ground();
            var b = r.Bounds;
            l.gap = Mathf.Max(1.35f, Mathf.Sqrt(b.size.x * b.size.z / 420f));
            for (float x = b.min.x + 0.8f; x < b.max.x; x += l.gap)
            {
                for (float z = b.min.z + 0.8f; z < b.max.z; z += l.gap)
                {
                    var p = new Vector3(x + 0.4f * Mathf.Sin(z * 3.1f), r.transform.position.y + 1f, z + 0.4f * Mathf.Sin(x * 2.7f));
                    if (NavMesh.SamplePosition(p, out var h, 1.6f, NavMesh.AllAreas) && Mathf.Abs(h.position.x - p.x) < 0.3f && Mathf.Abs(h.position.z - p.z) < 0.3f)
                    {
                        l.at.Add(h.position);
                    }
                }
            }
            far.TryGetValue(r, out int mine);
            var outs = r.UsedDoorways.Where(d => d.ConnectedDoorway != null && far.TryGetValue(d.ConnectedDoorway.Tile, out int next) && next < mine).Select(d => d.transform.position).ToList();
            if (outs.Count == 0)
            {
                outs.Add(b.center);
            }
            float most = 1f;
            foreach (var p in l.at)
            {
                float d = outs.Min(o => new Vector2(o.x - p.x, o.z - p.z).magnitude);
                l.when.Add(d);
                most = Mathf.Max(most, d);
            }
            for (int i = 0; i < l.when.Count; i++)
            {
                l.when[i] = 1f - l.when[i] / most;
            }
            return l;
        }

        /// <summary>For the heart: how far the nearest danger is (a door that moves counts as the wall).</summary>
        public static float Distance(Vector3 from)
        {
            var m = Instance;
            if (m == null || m.state == Is.Asleep || m.state == Is.Cold || m.state == Is.Cool)
            {
                return 99f;
            }
            if (m.state != Is.Shut)
            {
                return m.state == Is.Rest ? 40f : m.Off(from);
            }
            float best = Mathf.Min(45f, m.SurgeNear(from));
            foreach (var d in m.doors)
            {
                if (d.step == m.step || d.live > 0.5f)
                {
                    best = Mathf.Min(best, (d.at - from).magnitude);
                }
            }
            return best;
        }
    }
}

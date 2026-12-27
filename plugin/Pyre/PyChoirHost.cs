using System.Collections.Generic;
using System.Linq;
using GameNetcodeStuff;
using UnityEngine;
using UnityEngine.AI;

namespace BowserMod.Pyre
{
    /// <summary>What The Choir does, decided by the host alone.</summary>
    internal sealed partial class PyChoir
    {
        private const float Near = 6.3f, FarReach = 7.4f, FullFor = 200f, FullOfOne = 90f, SleepFor = 75f, ShipRing = 9f, HoardGain = 0.35f;

        private NavMeshAgent agent;
        private readonly NavMeshPath path = new NavMeshPath();
        private float tellIn, thinkIn, itemsIn, pathIn, appearAt = -1f, restUntil, recoverUntil, eatUntil, sleepUntil, lostFor, pauseUntil, nodeUntil, noiseAt, carAt, stuckFor, againAt;
        private readonly float[] fullUntil = new float[N], shutUntil = new float[N];
        private readonly HashSet<GrabbableObject> touched = new HashSet<GrabbableObject>();
        private readonly List<GrabbableObject> lying = new List<GrabbableObject>();
        private readonly Dictionary<int, float> giveUp = new Dictionary<int, float>();
        private readonly Dictionary<PlayerControllerB, (Vector3 at, Vector3 go)> moves = new Dictionary<PlayerControllerB, (Vector3, Vector3)>();
        private GrabbableObject bait;
        private GameObject[] nodes;
        private bool rolled, today;
        private int pure;

        private void HostSetup()
        {
            if (!Net.IsHost)
            {
                return;
            }
            var go = new GameObject("Py.ChoirFeet");
            go.transform.SetParent(transform, false);
            agent = go.AddComponent<NavMeshAgent>();
            agent.enabled = false;
            agent.agentTypeID = 0;
            agent.radius = 0.9f;
            agent.height = 2.4f;
            agent.acceleration = 7f;
            agent.angularSpeed = 0f;
            agent.updateRotation = false;
            agent.stoppingDistance = 0.4f;
            agent.autoTraverseOffMeshLink = true;
            agent.obstacleAvoidanceType = ObstacleAvoidanceType.NoObstacleAvoidance;
        }

        private static float Smell(int worth) => (worth <= 0 ? 6f : Mathf.Min(90f, 10f + 0.22f * worth)) * Mathf.Clamp(ModConfig.PyreChoirHunger.Value, 0.3f, 2f);

        private static float ShipGap(Vector3 p)
        {
            var b = StartOfRound.Instance.shipInnerRoomBounds.bounds;
            return new Vector2(Mathf.Max(0f, Mathf.Abs(p.x - b.center.x) - b.extents.x), Mathf.Max(0f, Mathf.Abs(p.z - b.center.z) - b.extents.z)).magnitude;
        }

        private void Set(Is s)
        {
            Enter(s);
            Tell();
        }

        // ------------------------------------------------------------------ every frame

        private void Think(StartOfRound sor, float dt)
        {
            if (!sor.shipHasLanded || sor.shipIsLeaving)
            {
                return;
            }
            float now = Time.time;
            if (!rolled)
            {
                rolled = true;
                var dice = new System.Random(sor.randomMapSeed + 1326);
                today = dice.Next(100) < ModConfig.PyreChoirChance.Value;
                appearAt = Mathf.Lerp(0.34f, 0.46f, (float)dice.NextDouble());
                Plugin.Log.LogInfo($"The Choir: {(today ? $"comes today at {appearAt:0.00} of the day" : "stays under the ground today")}.");
            }
            foreach (var p in sor.allPlayerScripts)
            {
                if (p == null || !p.isPlayerControlled)
                {
                    continue;
                }
                var at0 = p.transform.position;
                if (moves.TryGetValue(p, out var m) && dt > 0f)
                {
                    var go = (at0 - m.at) / dt;
                    moves[p] = (at0, go.sqrMagnitude > 400f ? Vector3.zero : Vector3.Lerp(m.go, go, 1f - Mathf.Exp(-dt * 7f)));
                }
                else
                {
                    moves[p] = (at0, Vector3.zero);
                }
            }
            if (state == Is.Away)
            {
                if (today && PyMoon.DayTime >= appearAt && now > againAt && (thinkIn -= dt) <= 0f)
                {
                    thinkIn = 2f;
                    if (Place(out var where))
                    {
                        Rise(where, Random.Range(0f, 360f));
                    }
                }
                return;
            }
            byte f = 0, c = 0;
            for (int k = 0; k < N; k++)
            {
                f |= (byte)(now < fullUntil[k] ? 1 << k : 0);
                c |= (byte)(now < shutUntil[k] ? 1 << k : 0);
            }
            bool changed = f != full || c != shut;
            full = f;
            shut = c;
            Walk(dt);
            if ((itemsIn -= dt) <= 0f)
            {
                itemsIn = 0.8f;
                Lying(sor);
                Cars();
            }
            if ((thinkIn -= dt) <= 0f)
            {
                thinkIn = 0.2f;
                Decide(sor, 0.2f);
            }
            Timed(sor, now);
            if (changed || (tellIn -= dt) <= 0f)
            {
                Tell();
            }
        }

        private void Walk(float dt)
        {
            if (!agent.enabled)
            {
                return;
            }
            if (!agent.isOnNavMesh)
            {
                // the ground was exchanged under it (rain turns the lava to glass)
                if (NavMesh.SamplePosition(chest, out var h, 12f, NavMesh.AllAreas))
                {
                    agent.Warp(h.position);
                }
                return;
            }
            chest = agent.nextPosition;
            netGo = agent.velocity;
            if (netGo.sqrMagnitude > 0.1f)
            {
                yaw = Mathf.MoveTowardsAngle(yaw, Yaw(Flat(netGo), yaw), dt * 200f);
            }
            if (!PyLook.Glass(PyMoon.Today) && PyMoon.Level > chest.y + 0.15f)
            {
                // the lava has caught up with it: it goes under and comes out somewhere else
                Plugin.Log.LogInfo("The Choir: the lava covers this place, it goes under.");
                againAt = Time.time + 12f;
                Halt();
                agent.enabled = false;
                Set(Is.Away);
            }
        }

        private void Halt()
        {
            if (agent.enabled && agent.isOnNavMesh && agent.hasPath)
            {
                agent.ResetPath();
            }
        }

        private void Go(Vector3 to, float pace)
        {
            if (!agent.enabled || !agent.isOnNavMesh)
            {
                return;
            }
            agent.speed = pace;
            if ((pathIn -= 0.2f) <= 0f || !agent.hasPath)
            {
                pathIn = 0.35f;
                agent.SetDestination(to);
            }
        }

        private bool Way(Vector3 to, float slack)
        {
            if (!NavMesh.SamplePosition(chest, out var a, 4f, NavMesh.AllAreas) || !NavMesh.SamplePosition(to, out var b, slack, NavMesh.AllAreas))
            {
                return false;
            }
            return NavMesh.CalculatePath(a.position, b.position, NavMesh.AllAreas, path) && path.status == NavMeshPathStatus.PathComplete;
        }

        // ------------------------------------------------------------------ coming out

        private bool Place(out Vector3 where)
        {
            nodes = nodes ?? GameObject.FindGameObjectsWithTag("OutsideAINode");
            var people = StartOfRound.Instance.allPlayerScripts.Where(p => p != null && p.isPlayerControlled && !p.isPlayerDead && !p.isInsideFactory).Select(p => p.transform.position).ToArray();
            var found = new List<(Vector3 p, float w)>();
            foreach (var n in nodes)
            {
                if (!NavMesh.SamplePosition(n.transform.position, out var h, 4f, NavMesh.AllAreas) || ShipGap(h.position) < 42f || !Earth(h.position))
                {
                    continue;
                }
                float near = people.Length == 0 ? 60f : people.Min(q => (q - h.position).magnitude);
                if (near > 34f)
                {
                    found.Add((h.position, near < 95f ? 4f : 1f));
                }
            }
            where = Vector3.zero;
            if (found.Count == 0)
            {
                return false;
            }
            float r = Random.value * found.Sum(q => q.w);
            foreach (var (p, w) in found)
            {
                where = p;
                if ((r -= w) <= 0f)
                {
                    break;
                }
            }
            return true;
        }

        /// <summary>Solid ground, level enough, with room round it: not a bridge, not the glass over the lava.</summary>
        private static bool Earth(Vector3 p)
        {
            if (!NavMesh.FindClosestEdge(p, out var e, NavMesh.AllAreas) || e.distance < 2.6f || (!PyLook.Glass(PyMoon.Today) && PyMoon.Level > p.y - 1f))
            {
                return false;
            }
            float low = 999f, high = -999f;
            for (int i = 0; i < 6; i++)
            {
                var q = p + (i == 0 ? Vector3.zero : Quaternion.Euler(0f, i * 72f, 0f) * Vector3.forward * 3f);
                if (!Physics.Raycast(q + Vector3.up * 2.5f, Vector3.down, out var h, 6f, Walls, QueryTriggerInteraction.Ignore) || h.collider.name != "sand")
                {
                    return false;
                }
                low = Mathf.Min(low, h.point.y);
                high = Mathf.Max(high, h.point.y);
            }
            return high - low < 1.6f;
        }

        private void Rise(Vector3 where, float turned)
        {
            chest = where;
            yaw = turned;
            prey = mouth = -1;
            bait = null;
            netGo = Vector3.zero;
            laid = false;
            agent.enabled = false;
            agent.transform.position = where;
            agent.enabled = true;
            agent.Warp(where);
            Set(Is.Rising);
        }

        // ------------------------------------------------------------------ smelling

        private void Lying(StartOfRound sor)
        {
            foreach (var p in sor.allPlayerScripts)
            {
                if (p != null && p.isPlayerControlled)
                {
                    foreach (var g in p.ItemSlots)
                    {
                        if (g != null)
                        {
                            touched.Add(g);
                        }
                    }
                }
            }
            lying.Clear();
            foreach (var g in Object.FindObjectsOfType<GrabbableObject>())
            {
                // what nobody has touched yet does not smell of anybody
                if (IsScrap(g) && !g.isHeld && !g.isPocketed && !g.isHeldByEnemy && !g.isInFactory && !g.isInShipRoom && !g.isInElevator && (g.hasBeenHeld || touched.Contains(g)) && g.transform.position.y > -60f
                    && ShipGap(g.transform.position) > 6f && g.GetComponentInParent<VehicleController>() == null)
                {
                    lying.Add(g);
                }
            }
        }

        private bool Forgets(Object what) => giveUp.TryGetValue(what.GetInstanceID(), out var until) && Time.time < until;

        private void Forget(Object what, float seconds) => giveUp[what.GetInstanceID()] = Time.time + seconds;

        /// <summary>Scrap that lies about comes first; then whoever carries the most, nearest.</summary>
        private bool Sniff(StartOfRound sor, out GrabbableObject item, out int who)
        {
            item = null;
            who = -1;
            float best = 0f;
            foreach (var g in lying)
            {
                if (g == null || g.isHeld || Forgets(g))
                {
                    continue;
                }
                float r = Smell(g.scrapValue), d = (g.transform.position - chest).magnitude, s = 1f - d / r;
                if (s > best)
                {
                    best = s;
                    item = g;
                }
            }
            if (item != null)
            {
                return true;
            }
            foreach (var p in sor.allPlayerScripts)
            {
                if (!Smells(p) || Forgets(p))
                {
                    continue;
                }
                float r = Smell(Carried(p)), d = (p.transform.position - chest).magnitude, s = 1f - d / r;
                if (s > best && ShipGap(p.transform.position) > 3.5f)
                {
                    best = s;
                    who = (int)p.playerClientId;
                }
            }
            return who >= 0;
        }

        private int Hungry(Vector3 at0)
        {
            int best = -1;
            float far = float.MaxValue;
            for (int k = 0; k < N; k++)
            {
                float d = (pose[k] - at0).magnitude + Random.value * 0.8f;
                if (((full | shut) >> k & 1) == 0 && d < far)
                {
                    far = d;
                    best = k;
                }
            }
            return best;
        }

        // ------------------------------------------------------------------ deciding

        private void Decide(StartOfRound sor, float dt)
        {
            float now = Time.time;
            if (state != Is.Prowl && state != Is.Follow)
            {
                Halt();
                return;
            }
            bool hungry = (full | shut) != 15;
            if (state == Is.Prowl)
            {
                if (hungry && now > restUntil && Sniff(sor, out var g, out int who))
                {
                    var to = g != null ? g.transform.position : sor.allPlayerScripts[who].transform.position;
                    if (!Way(to, 4f) && (to - chest).magnitude > Near)
                    {
                        // across the lava
                        Forget(g != null ? (Object)g : sor.allPlayerScripts[who], 6f);
                        return;
                    }
                    bait = g;
                    prey = who;
                    aim = to + Vector3.up * 0.3f;
                    lostFor = 0f;
                    Set(Is.Follow);
                    if (who >= 0)
                    {
                        Say(Ev.Notice, 0, who);
                    }
                    return;
                }
                Wander(sor, now);
                return;
            }
            // following: a player or a thing
            var p = prey >= 0 ? sor.allPlayerScripts[prey] : null;
            Vector3 goal;
            int worth;
            if (p != null)
            {
                // something was thrown down: that one first
                if (Sniff(sor, out var g, out _) && g != null && (Way(g.transform.position, 4f) || (g.transform.position - chest).magnitude < Near))
                {
                    bait = g;
                    prey = -1;
                    Tell();
                    return;
                }
                worth = Carried(p);
                goal = p.transform.position;
                float d = (goal - chest).magnitude;
                lostFor = !Smells(p) ? lostFor + dt * 3f : d > Smell(worth) * 1.3f + 4f ? lostFor + dt : 0f;
                if (lostFor > 2.4f || ShipGap(goal) < 1.5f)
                {
                    Lose(goal, 1f);
                    return;
                }
            }
            else
            {
                if (bait == null || bait.isHeld || bait.isInShipRoom || bait.isInElevator)
                {
                    bait = null;
                    Lose(aim, 0.3f);
                    return;
                }
                worth = bait.scrapValue;
                goal = bait.transform.position;
                aim = goal + Vector3.up * 0.25f;
            }
            float far = Flat(goal - chest).magnitude;
            if (ShipGap(chest) < ShipRing && far > Near)
            {
                Forget(p != null ? (Object)p : bait, 14f);
                Lose(chest, 4f);
                return;
            }
            var chestOf = p != null ? Chest(p) : aim;
            if (far < Near && now > restUntil && hungry && !Physics.Linecast(chest + Vector3.up * 2.2f, chestOf, Walls, QueryTriggerInteraction.Ignore))
            {
                mouth = Hungry(chestOf);
                if (mouth >= 0)
                {
                    Halt();
                    agent.velocity *= 0.35f;
                    Set(Is.Hush);
                    return;
                }
            }
            if (!hungry)
            {
                Lose(chest, 2f);
                return;
            }
            stuckFor = agent.velocity.sqrMagnitude < 0.2f && far > Near ? stuckFor + dt : 0f;
            if (stuckFor > 1.6f)
            {
                stuckFor = 0f;
                if (!Way(goal, 4f))
                {
                    Forget(p != null ? (Object)p : bait, 9f);
                    Lose(chest, 1f);
                    return;
                }
            }
            Go(goal, far < 3.2f ? 0.6f : Mathf.Lerp(4f, 6.2f, worth / 260f));
        }

        private void Lose(Vector3 last, float rest)
        {
            prey = -1;
            bait = null;
            mouth = -1;
            restUntil = Time.time + rest;
            nodeUntil = Time.time + 9f;
            pauseUntil = 0f;
            Set(Is.Prowl);
            pathIn = 0f;
            Go(last, 2.6f);
        }

        private void Wander(StartOfRound sor, float now)
        {
            if (!agent.isOnNavMesh || now < pauseUntil)
            {
                return;
            }
            if (now < nodeUntil && agent.hasPath && agent.remainingDistance > 1.6f)
            {
                return;
            }
            if (agent.hasPath)
            {
                agent.ResetPath();
                pauseUntil = now + Random.Range(1.2f, 4f);
                return;
            }
            nodes = nodes ?? GameObject.FindGameObjectsWithTag("OutsideAINode");
            var people = sor.allPlayerScripts.Where(Smells).Select(p => p.transform.position).ToArray();
            for (int i = 0; i < 12; i++)
            {
                var to = nodes[Random.Range(0, nodes.Length)].transform.position;
                float d = (to - chest).magnitude;
                // it drifts to where people are, without knowing why
                if (d < 12f || d > 85f || ShipGap(to) < 26f || (i < 6 && people.Length > 0 && people.Min(q => (q - to).magnitude) > 45f) || !Way(to, 4f))
                {
                    continue;
                }
                nodeUntil = now + 45f;
                pathIn = 0f;
                Go(to, 1.9f);
                return;
            }
            pauseUntil = now + 2f;
        }

        private void Timed(StartOfRound sor, float now)
        {
            float t = now - stateAt;
            switch (state)
            {
                case Is.Rising:
                    if (t > RiseTime)
                    {
                        Set(Is.Prowl);
                    }
                    break;
                case Is.Hush:
                    if (t < (prey >= 0 ? HushTime : HushFood))
                    {
                        break;
                    }
                    if (prey >= 0)
                    {
                        var p = sor.allPlayerScripts[prey];
                        if (!Smells(p) || (Chest(p) - chest).magnitude > 11f)
                        {
                            recoverUntil = now + 0.9f;
                            Set(Is.Recover);
                            break;
                        }
                        aim = Chest(p) + Vector3.ClampMagnitude(Flat(moves.TryGetValue(p, out var m) ? m.go : Vector3.zero) * (Lunge * 0.75f), 1.5f);
                    }
                    var root0 = chest + Vector3.up * 1.7f;
                    aim = root0 + Vector3.ClampMagnitude(aim - root0, FarReach);
                    Set(Is.Strike);
                    break;
                case Is.Strike:
                    if (t > StrikeTime)
                    {
                        recoverUntil = now + 1.7f;
                        Set(Is.Recover);
                    }
                    break;
                case Is.Recover:
                    if (now > recoverUntil)
                    {
                        mouth = -1;
                        var p = prey >= 0 ? sor.allPlayerScripts[prey] : null;
                        restUntil = now + 0.8f;
                        if (p != null && Smells(p) || bait != null)
                        {
                            Set(Is.Follow);
                        }
                        else
                        {
                            Lose(chest, 1f);
                        }
                    }
                    break;
                case Is.Eat:
                    if (now > eatUntil)
                    {
                        if (full == 15)
                        {
                            sleepUntil = now + SleepFor;
                            prey = -1;
                            Set(Is.Sleep);
                        }
                        else
                        {
                            Lose(chest, 3f);
                        }
                    }
                    break;
                case Is.Sleep:
                    if (now > sleepUntil)
                    {
                        Set(Is.Waking);
                    }
                    break;
                case Is.Waking:
                    if (t > WakeTime)
                    {
                        for (int k = 0; k < N; k++)
                        {
                            fullUntil[k] = 0f;
                        }
                        Lose(chest, 1.5f);
                    }
                    break;
            }
        }

        // ------------------------------------------------------------------ what happens to it

        /// <summary>The mouth has shut: was there something on the ground?</summary>
        private void HostSnap()
        {
            if (bait == null)
            {
                return;
            }
            var g = bait;
            bait = null;
            if (g.isHeld || (g.transform.position - aim).magnitude > 1.8f)
            {
                return;
            }
            int worth = g.scrapValue;
            pure += g is PyChoirHoard ? worth : 0;
            if (g.NetworkObject != null && g.NetworkObject.IsSpawned)
            {
                g.NetworkObject.Despawn(true);
            }
            Swallow(mouth, worth);
        }

        /// <summary>worth: of what was bitten out of somebody's hands; -1 = somebody was taken, -2 = only hurt. A piece it had pulled out of it before comes as value | 1 << 30.</summary>
        private void HostBit(int head, int worth)
        {
            if (!Net.IsHost || state == Is.Away || state == Is.Sleep || worth == -2 || head >= N)
            {
                return;
            }
            if (worth > 0 && (worth & 1 << 30) != 0)
            {
                worth &= ~(1 << 30);
                pure += worth;
            }
            Swallow(head, worth);
        }

        private void Swallow(int head, int worth)
        {
            float now = Time.time;
            mouth = head;
            hoard += Mathf.Max(0, worth);
            eatUntil = now + (worth < 0 ? 7f : Mathf.Clamp(3f + 0.05f * worth, 3f, 18f));
            fullUntil[head] = eatUntil + (worth < 0 ? FullOfOne : FullFor);
            full |= (byte)(1 << head);
            prey = -1;
            Plugin.Log.LogInfo($"The Choir: mouth {head} has {(worth < 0 ? "somebody" : $"something worth {worth}")}, it chews for {eatUntil - now:0} s.");
            Set(Is.Eat);
        }

        private void HostHit(int head, int force)
        {
            if (!Net.IsHost || state == Is.Away || state == Is.Rising || head >= N)
            {
                return;
            }
            Say(Ev.Hurt, head);
            shutUntil[head] = Time.time + 3.5f + Mathf.Min(force, 4) * 0.6f;
            if (state == Is.Sleep)
            {
                Set(Is.Waking);
            }
            else if ((state == Is.Hush || state == Is.Strike && !snapped) && head == mouth)
            {
                recoverUntil = Time.time + 1.9f;
                Set(Is.Recover);
            }
        }

        internal void HostBlast(Vector3 where, float range)
        {
            if (!Net.IsHost || state == Is.Away || state == Is.Rising || (chest + Vector3.up - where).magnitude > range + 1.5f && pose.All(p => (p - where).magnitude > range))
            {
                return;
            }
            Plugin.Log.LogInfo($"The Choir: a blast {(chest - where).magnitude:0.0} m away shuts all its mouths.");
            for (int k = 0; k < N; k++)
            {
                shutUntil[k] = Time.time + 6f;
            }
            Say(Ev.Hurt, 0);
            Say(Ev.Hurt, 2);
            if (state == Is.Sleep)
            {
                Set(Is.Waking);
            }
            else if (state != Is.Eat && state != Is.Waking)
            {
                recoverUntil = Time.time + 6f;
                Set(Is.Recover);
            }
        }

        private float shockAt = -99f;

        /// <summary>Host: the arc of a zap gun is on one of its heads (every frame): all four mouths clench. Asleep, that wakes it.</summary>
        private void HostShock(int who)
        {
            if (!Net.IsHost || state == Is.Away || state == Is.Rising)
            {
                return;
            }
            float now = Time.time;
            if (now - shockAt > 1f)
            {
                Say(Ev.Hurt, 0);
                Say(Ev.Hurt, 2);
            }
            shockAt = now;
            for (int k = 0; k < N; k++)
            {
                shutUntil[k] = Mathf.Max(shutUntil[k], now + 1.6f);
            }
            if (state == Is.Sleep)
            {
                Set(Is.Waking);
            }
            else if (state != Is.Eat && state != Is.Waking)
            {
                recoverUntil = now + 1.4f;
                if (state != Is.Recover)
                {
                    Set(Is.Recover);
                }
            }
        }

        internal void HostNoise(Vector3 where, float loud)
        {
            if (state != Is.Sleep || loud < 0.5f || Time.time - noiseAt < 1.2f || (where - chest).magnitude > 18f)
            {
                return;
            }
            noiseAt = Time.time;
            sleepUntil -= 7f * Mathf.Clamp(loud, 0.5f, 1.5f);
            Say(Ev.Shudder, 0);
        }

        private void Cars()
        {
            if (Time.time - carAt < 8f)
            {
                return;
            }
            foreach (var v in Object.FindObjectsOfType<VehicleController>())
            {
                if (v.mainRigidbody != null && v.mainRigidbody.velocity.magnitude > 6f && (v.transform.position - chest).magnitude < 6f)
                {
                    carAt = Time.time;
                    HostBlast(chest + Vector3.up, 3f);
                    return;
                }
            }
        }

        /// <summary>1: somebody has pulled the hoard out. 2: its teeth tremble. 3: they shut on the arm.</summary>
        private void HostArm(int kind, int who)
        {
            if (!Net.IsHost || state != Is.Sleep || mouth < 0)
            {
                return;
            }
            if (kind == 2)
            {
                Say(Ev.Chatter, mouth, who);
            }
            else if (kind == 3)
            {
                Say(Ev.Snap, mouth, who);
                sleepUntil -= 6f;
            }
            else if (hoard > 0)
            {
                int worth = hoard + Mathf.RoundToInt((hoard - Mathf.Min(pure, hoard)) * HoardGain);
                // into the arms that pulled it out; with no hand free it falls at their feet
                var by = StartOfRound.Instance.allPlayerScripts[who];
                var to = by.transform.position + Flat(by.transform.forward).normalized * 0.5f + Vector3.up * 1.1f;
                hoard = pure = 0;
                ulong id = PyChoirHoard.HostSpawn(to, worth);
                if (id != 0)
                {
                    Net.ToAll("PyChoirHand", w =>
                    {
                        w.WriteValueSafe(id);
                        w.WriteValueSafe((sbyte)who);
                    });
                }
                sleepUntil = Mathf.Min(sleepUntil, Time.time + 15f);
                Say(Ev.Pull, mouth, who);
                Tell();
            }
        }

        // ------------------------------------------------------------------ tests

        private string HostDebug() => $" | today {today} at {appearAt:0.00}, lying {lying.Count}, bait {(bait != null ? bait.itemProperties.itemName : "-")}, agent {(agent.enabled ? $"{agent.isOnNavMesh}/{agent.hasPath}/{agent.speed:0.0}" : "off")}, sleeps {Mathf.Max(0f, sleepUntil - Time.time):0}";

        /// <summary>choir | choir now [distance] | choir at x y z [yaw] | choir feed VALUE [times] | choir sleep | choir wake | choir hit HEAD | choir blast | choir noise | choir off | choir strike</summary>
        public string DebugDo(string[] a)
        {
            float F(int i, float d) => a.Length > i ? float.Parse(a[i], System.Globalization.CultureInfo.InvariantCulture) : d;
            if (a.Length < 2 || !Net.IsHost)
            {
                return DebugState();
            }
            rolled = true;
            switch (a[1])
            {
                case "now":
                    var ahead = Flat(StartOfRound.Instance.activeCamera != null ? Me.gameplayCamera.transform.forward : Vector3.forward).normalized;
                    var spot = Me.transform.position + ahead * F(2, 25f);
                    if (!NavMesh.SamplePosition(spot, out var h, 12f, NavMesh.AllAreas))
                    {
                        return "choir: no ground there";
                    }
                    Rise(h.position, Yaw(-ahead, 0f));
                    break;
                case "at":
                    Rise(NavMesh.SamplePosition(new Vector3(F(2, 0f), F(3, 0f), F(4, 0f)), out var h2, 8f, NavMesh.AllAreas) ? h2.position : chest, F(5, 0f));
                    stateAt = Time.time - RiseTime;
                    break;
                case "feed":
                    for (int i = 0; i < (int)F(3, 1f); i++)
                    {
                        int k = Hungry(chest);
                        if (k >= 0)
                        {
                            Swallow(k, (int)F(2, 40f));
                        }
                    }
                    break;
                case "sleep":
                    for (int k = 0; k < N; k++)
                    {
                        fullUntil[k] = Time.time + FullFor;
                    }
                    mouth = (int)F(2, 2f);
                    hoard = (int)F(3, 200f);
                    sleepUntil = Time.time + SleepFor;
                    Set(Is.Sleep);
                    break;
                case "wake":
                    sleepUntil = 0f;
                    break;
                case "face":
                    // in front of the mouth with the hoard, looking into it
                    var stand = reachAt + reach.transform.forward * F(2, 2.4f);
                    World.PlayerWarp.WarpLocal(NavMesh.SamplePosition(stand, out var h3, 3f, NavMesh.AllAreas) ? h3.position : stand, 0f, false, false);
                    Halcyon.HcDebug.Eyes(Me, reachAt);
                    break;
                case "reach":
                    var maw = body.head[Mathf.Max(0, mouth)];
                    var g = Object.FindObjectsOfType<PyChoirHoard>().FirstOrDefault();
                    return $"reach: at {reach.transform.position:0.000} turned {reach.transform.eulerAngles.y:0.0} head {maw.position:0.000} looked at {Me.hoveringOverTrigger == reach} | hoard {(g == null ? "none" : $"{g.transform.position} held {g.isHeld} mine {g.playerHeldBy == Me} ground {g.hasHitGround}")}";
                case "hit":
                    HostHit((int)F(2, 0f), 1);
                    break;
                case "blast":
                    HostBlast(chest + Vector3.up, 5f);
                    break;
                case "tremble":
                    debugTremble = !debugTremble;
                    return "choir: its teeth tremble every time " + debugTremble;
                case "noise":
                    HostNoise(chest, 0.8f);
                    break;
                case "off":
                    today = false;
                    agent.enabled = false;
                    Set(Is.Away);
                    break;
                case "hungry":
                    for (int k = 0; k < N; k++)
                    {
                        fullUntil[k] = shutUntil[k] = 0f;
                    }
                    break;
            }
            return DebugState();
        }

        /// <summary>The Choir's plan for today (null: stays away).</summary>
        public string DebugPlaces()
        {
            nodes = nodes ?? GameObject.FindGameObjectsWithTag("OutsideAINode");
            var ok = new List<Vector3>();
            var no = new List<string>();
            foreach (var n in nodes)
            {
                var at0 = n.transform.position;
                bool mesh = NavMesh.SamplePosition(at0, out var h, 4f, NavMesh.AllAreas);
                if (mesh && ShipGap(h.position) > 42f && Earth(h.position))
                {
                    ok.Add(at0);
                    continue;
                }
                float edge = mesh && NavMesh.FindClosestEdge(h.position, out var e, NavMesh.AllAreas) ? e.distance : -1f;
                string under = Physics.Raycast(at0 + Vector3.up * 2.5f, Vector3.down, out var g, 8f, Walls, QueryTriggerInteraction.Ignore) ? g.collider.name : "nothing";
                no.Add($"{at0.x:0},{at0.y:0},{at0.z:0} ship {ShipGap(at0):0} edge {edge:0.0} on {under}");
            }
            return $"choir: {ok.Count} of {nodes.Length} places to come out: {string.Join(" ", ok.Take(20).Select(p => $"{p.x:0},{p.y:0},{p.z:0}"))} | not: {string.Join(" / ", no.Take(30))}";
        }
    }
}

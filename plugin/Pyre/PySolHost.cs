using System.Collections.Generic;
using System.Linq;
using GameNetcodeStuff;
using UnityEngine;
using UnityEngine.AI;

namespace BowserMod.Pyre
{
    /// <summary>What Solitude does, decided by the host alone.</summary>
    internal sealed partial class PySol
    {
        private const float Apart = 13f, Together = 9f, LonelyFor = 9f;

        private NavMeshAgent agent;
        private readonly NavMeshPath path = new NavMeshPath();
        private readonly List<(Vector3 foot, Quaternion turn, Vector3 stand)> gates = new List<(Vector3, Quaternion, Vector3)>();
        private readonly Dictionary<int, float> lonely = new Dictionary<int, float>();
        private readonly Dictionary<PlayerControllerB, (Vector3 at, Vector3 go)> moves = new Dictionary<PlayerControllerB, (Vector3, Vector3)>();
        private float tellIn, thinkIn, pathIn, appearAfter, insideFor, restUntil, archAfter, stalkFrom, togetherFor, lostFor, noticed, nearest, digestAt, turnedFor, swatIn, pauseUntil, goalUntil, doorIn, sneakUntil, watchUntil, flinchUntil;
        private bool rolled, today, spat;
        private int misses, pain, relicFor = -1;
        private DoorLock[] doors;
        private GameObject[] nodes;
        private Vector3 goal, home, homeFoot;
        private Quaternion homeTurn;
        private bool homeGate, homing, atHome;
        private float homeSince, groundIn, homeLost;
        private int groundTurn;
        private readonly Dictionary<int, (Vector3 at, float when)> ground = new Dictionary<int, (Vector3, float)>();

        private void HostSetup()
        {
            foreach (var d in hell.GetComponentInParent<DunGen.Dungeon>().GetComponentsInChildren<DunGen.Doorway>(true))
            {
                if (!d.BlockerSceneObjects.Any(b => b != null && b.activeInHierarchy && b.name.StartsWith("Closed")))
                {
                    continue;
                }
                var into = Quaternion.LookRotation(-d.transform.forward);
                gates.Add((d.transform.position + into * new Vector3(0f, 0f, 1.62f), into, Vector3.zero));
            }
            if (!Net.IsHost)
            {
                return;
            }
            var go = new GameObject("Py.SolFeet");
            go.transform.SetParent(transform, false);
            agent = go.AddComponent<NavMeshAgent>();
            agent.enabled = false;
            agent.agentTypeID = 0;
            agent.radius = 0.45f;
            agent.height = 2.2f;
            agent.acceleration = 9f;
            agent.angularSpeed = 0f;
            agent.updateRotation = false;
            agent.stoppingDistance = 0.3f;
            agent.autoTraverseOffMeshLink = true;
            agent.obstacleAvoidanceType = ObstacleAvoidanceType.NoObstacleAvoidance;
            Plugin.Log.LogInfo($"Solitude: {gates.Count} walled-up doorways to pose in.");
        }

        private void Set(Is s)
        {
            Enter(s);
            Tell();
        }

        // ------------------------------------------------------------------ people

        private static bool In(PlayerControllerB p) => p != null && p.isPlayerControlled && !p.isPlayerDead && p.isInsideFactory;

        private bool Prey(PlayerControllerB p) => Within(p) && p.inAnimationWithEnemy == null && Id(p) != victim;

        /// <summary>Can it get there on foot? "Inside" is not enough: the game says it as well of somebody beyond the walls.</summary>
        private bool Within(PlayerControllerB p) => In(p) && !Unseen(p) && ground.TryGetValue(Id(p), out var g) && Time.time - g.when < 3f;

        private static bool Unseen(PlayerControllerB p) => World.DebugGodMode.Active && ModConfig.GodModeUnseen.Value && p == Me;

        /// <summary>Where each one last stood on ground it can walk to: the one it hunts and one more at a time.</summary>
        private void Ground(float dt)
        {
            if ((groundIn -= dt) > 0f || !agent.enabled || !agent.isOnNavMesh)
            {
                return;
            }
            groundIn = 0.3f;
            groundTurn = (groundTurn + 1) % All.Length;
            for (int i = 0; i < All.Length && !In(All[groundTurn]); i++)
            {
                groundTurn = (groundTurn + 1) % All.Length;
            }
            Ground(All[groundTurn]);
            if (prey >= 0 && prey != groundTurn)
            {
                Ground(All[prey]);
            }
        }

        private void Ground(PlayerControllerB p)
        {
            if (!In(p))
            {
                return;
            }
            if (p.isClimbingLadder && ground.TryGetValue(Id(p), out var g))
            {
                ground[Id(p)] = (g.at, Time.time);
                return;
            }
            if (Physics.Raycast(p.transform.position + Vector3.up * 0.6f, Vector3.down, out var h, 4.5f, Walls, QueryTriggerInteraction.Ignore)
                && NavMesh.SamplePosition(h.point, out var n, 2.5f, NavMesh.AllAreas) && Mathf.Abs(n.position.y - h.point.y) < 1.6f && Way(pos, n.position, out _))
            {
                ground[Id(p)] = (n.position, Time.time);
            }
        }

        /// <summary>How far the nearest other living person is from this one (999: there is nobody).</summary>
        private float Nearest(PlayerControllerB p)
        {
            float best = 999f;
            foreach (var o in All)
            {
                if (o != p && In(o) && Id(o) != victim)
                {
                    best = Mathf.Min(best, (o.transform.position - p.transform.position).magnitude);
                }
            }
            return best;
        }

        private PlayerControllerB Loneliest(float now)
        {
            PlayerControllerB best = null;
            float most = 0f;
            foreach (var p in All)
            {
                if (!Prey(p) || !lonely.TryGetValue(Id(p), out float f) || f < LonelyFor || Nearest(p) < Apart)
                {
                    continue;
                }
                // (those who only look in at the door are left alone)
                float s = 60f + Mathf.Min(Nearest(p), 40f) - (p.transform.position - pos).magnitude;
                if (s > most)
                {
                    most = s;
                    best = p;
                }
            }
            return best;
        }

        private float calmUntil, metFor;

        /// <summary>
        /// While it rests from somebody it hunts nobody by itself; but whoever is alone and stands eye to eye with it is not ignored. Only the first
        /// moments after it let go of somebody are theirs.
        /// </summary>
        private PlayerControllerB Met(float now, float dt)
        {
            PlayerControllerB seen = null;
            float best = 26f;
            var head = pos + Vector3.up * 2.3f;
            if (now > calmUntil)
            {
                foreach (var p in All)
                {
                    if (!Prey(p) || Nearest(p) < Apart)
                    {
                        continue;
                    }
                    var eye = p.gameplayCamera.transform;
                    var d = eye.position - head;
                    if (d.magnitude < best && (Vector3.Angle(Facing * Vector3.forward, Flat(d)) < 75f || Vector3.Angle(eye.forward, -d) < 45f) && Clear(head, eye.position))
                    {
                        best = d.magnitude;
                        seen = p;
                    }
                }
            }
            metFor = seen != null ? metFor + dt : Mathf.Max(0f, metFor - dt);
            return metFor > 0.7f ? seen : null;
        }

        private bool Watched(Vector3 at0)
        {
            foreach (var p in All)
            {
                if (!In(p) || state != Is.Away && !Within(p))
                {
                    continue;
                }
                var eye = p.gameplayCamera.transform;
                var d = at0 - eye.position;
                if (d.magnitude < 40f && Vector3.Angle(eye.forward, d) < 52f && Clear(eye.position, at0))
                {
                    return true;
                }
            }
            return false;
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
                var dice = new System.Random(sor.randomMapSeed + 1310);
                today = dice.Next(100) < ModConfig.PyreSolitudeChance.Value;
                appearAfter = Mathf.Lerp(80f, 190f, (float)dice.NextDouble());
                Plugin.Log.LogInfo($"Solitude: {(today ? $"comes today, once somebody has been inside for {appearAfter:0} s" : "stays away today")}.");
            }
            bool anybody = false;
            foreach (var p in All)
            {
                if (p == null)
                {
                    continue;
                }
                if (!In(p))
                {
                    lonely.Remove(Id(p));
                    continue;
                }
                anybody = true;
                var at0 = p.transform.position;
                if (moves.TryGetValue(p, out var m) && dt > 0f)
                {
                    var go = (at0 - m.at) / dt;
                    moves[p] = (at0, go.sqrMagnitude > 300f ? Vector3.zero : Vector3.Lerp(m.go, go, 1f - Mathf.Exp(-dt * 7f)));
                }
                else
                {
                    moves[p] = (at0, Vector3.zero);
                }
                lonely.TryGetValue(Id(p), out float f);
                lonely[Id(p)] = Nearest(p) > Apart ? Mathf.Min(f + dt, 60f) : Mathf.Max(0f, f - dt * 6f);
            }
            insideFor += anybody ? dt : 0f;
            if (state == Is.Away)
            {
                if (today && insideFor > appearAfter && (thinkIn -= dt) <= 0f)
                {
                    thinkIn = 2f;
                    if (Place(out var where))
                    {
                        Appear(where);
                    }
                }
                return;
            }
            if (leaving)
            {
                if (state == Is.Full || state == Is.Gulp)
                {
                    Spit("the Multitude is awake");
                }
                else if (victim < 0 && state != Is.Spit && state != Is.Reach && state != Is.Drag)
                {
                    Halt();
                    agent.enabled = false;
                    prey = -1;
                    Set(Is.Away);
                    return;
                }
            }
            Feet(dt);
            Ground(dt);
            if ((doorIn -= dt) <= 0f)
            {
                doorIn = 0.25f;
                Doors();
            }
            if ((thinkIn -= dt) <= 0f)
            {
                thinkIn = 0.2f;
                solo = All.Count(p => p != null && p.isPlayerControlled && !p.isPlayerDead) <= 1;
                Decide(now, 0.2f);
            }
            Timed(now, dt);
            if ((tellIn -= dt) <= 0f)
            {
                Tell();
            }
        }

        private bool leaving;

        /// <summary>The Multitude is awake: Solitude lets go of whoever it has and is not seen again today.</summary>
        public void HostLeave()
        {
            rolled = true;
            today = false;
            leaving = true;
        }

        private void Feet(float dt)
        {
            if (!agent.enabled)
            {
                return;
            }
            if (!agent.isOnNavMesh)
            {
                if (NavMesh.SamplePosition(pos, out var h, 8f, NavMesh.AllAreas))
                {
                    agent.Warp(h.position);
                }
                return;
            }
            pos = agent.nextPosition;
            netGo = agent.velocity;
            Vector3? face = null;
            float rate = 170f;
            switch (state)
            {
                case Is.Watch:
                    var near0 = All.Where(Within).OrderBy(p => (p.transform.position - pos).sqrMagnitude).FirstOrDefault();
                    face = near0 != null ? near0.transform.position : (Vector3?)null;
                    rate = 40f;
                    break;
                case Is.Wind:
                case Is.Reach:
                case Is.Recover:
                    face = prey >= 0 ? All[prey].transform.position : aim;
                    break;
                case Is.Drag:
                    face = aim;
                    break;
                case Is.Full:
                    // it turns to keep its back away from whoever is close, but not quickly
                    var close = All.Where(p => In(p) && Id(p) != victim && (p.transform.position - pos).magnitude < 4.5f).OrderBy(p => (p.transform.position - pos).sqrMagnitude).FirstOrDefault();
                    if (Time.time < flinchUntil)
                    {
                        // struck from behind it arches its back, and does not turn round
                        rate = 0f;
                        Halt();
                    }
                    else if (close != null && turning < 0)
                    {
                        face = close.transform.position;
                        rate = 42f;
                        Halt();
                    }
                    else if (turning >= 0)
                    {
                        rate = 0f;
                    }
                    break;
                case Is.Arch:
                    yaw = Mathf.MoveTowardsAngle(yaw, footYaw, dt * 220f);
                    return;
            }
            if (posed && (state == Is.Wind || state == Is.Reach || state == Is.Drag))
            {
                face = foot + FootTurn * Vector3.forward * 5f;
            }
            if (face.HasValue)
            {
                yaw = Mathf.MoveTowardsAngle(yaw, Yaw(Flat(face.Value - pos), yaw), dt * rate);
            }
            else if (netGo.sqrMagnitude > 0.1f)
            {
                yaw = Mathf.MoveTowardsAngle(yaw, Yaw(Flat(netGo), yaw), dt * 200f);
            }
        }

        private void Halt()
        {
            if (agent.enabled && agent.isOnNavMesh && agent.hasPath)
            {
                agent.ResetPath();
                agent.velocity *= 0.3f;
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

        private bool Way(Vector3 from, Vector3 to, out float length)
        {
            length = 0f;
            if (!NavMesh.SamplePosition(from, out var a, 3f, NavMesh.AllAreas) || !NavMesh.SamplePosition(to, out var b, 3f, NavMesh.AllAreas) || !NavMesh.CalculatePath(a.position, b.position, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete)
            {
                return false;
            }
            var c = path.corners;
            for (int i = 1; i < c.Length; i++)
            {
                length += (c[i] - c[i - 1]).magnitude;
            }
            return true;
        }

        /// <summary>It opens what is only shut, and leaves alone what is locked.</summary>
        private void Doors()
        {
            doors = doors ?? Object.FindObjectsOfType<DoorLock>();
            var on = pos + (agent.enabled && agent.hasPath ? Vector3.ClampMagnitude(agent.steeringTarget - pos, 1.4f) : Vector3.zero);
            foreach (var d in doors)
            {
                if (d == null || d.isLocked || (d.transform.position - on).sqrMagnitude > 2.6f * 2.6f)
                {
                    continue;
                }
                var a = d.GetComponent<AnimatedObjectTrigger>();
                if (a != null && !a.boolValue)
                {
                    a.TriggerAnimationNonPlayer(false, overrideBool: true);
                    d.OpenDoorAsEnemyServerRpc();
                    pathIn = 0f;
                }
            }
        }

        // ------------------------------------------------------------------ places

        private GameObject[] Nodes => nodes ?? (nodes = GameObject.FindGameObjectsWithTag("AINode"));

        private bool Place(out Vector3 where)
        {
            where = Vector3.zero;
            float most = 0f;
            foreach (var n in Nodes)
            {
                if (!NavMesh.SamplePosition(n.transform.position, out var h, 3f, NavMesh.AllAreas))
                {
                    continue;
                }
                float near0 = All.Where(In).Select(p => (p.transform.position - h.position).magnitude).DefaultIfEmpty(50f).Min();
                float s = Mathf.Min(near0, 60f) * Random.Range(0.6f, 1f);
                if (near0 > 24f && s > most && !Watched(h.position + Vector3.up * 1.8f))
                {
                    most = s;
                    where = h.position;
                }
            }
            return most > 0f;
        }

        private void Appear(Vector3 where)
        {
            pos = where;
            Holds(-1);
            prey = -1;
            netGo = Vector3.zero;
            laid = posed = homing = atHome = false;
            misses = pain = 0;
            agent.enabled = false;
            agent.transform.position = where;
            agent.enabled = true;
            agent.Warp(where);
            restUntil = Time.time + 6f;
            // the walled-up doorway nearest to where it came from is its own: it goes back there
            home = where;
            homeGate = false;
            foreach (var g in gates.OrderBy(q => (q.foot - where).sqrMagnitude).Take(8))
            {
                if (Fits(g.foot, g.turn, out var stand) && Way(where, stand, out float l) && l < 45f)
                {
                    home = stand;
                    homeFoot = g.foot;
                    homeTurn = g.turn;
                    homeGate = true;
                    break;
                }
            }
            Set(Is.Walk);
        }

        /// <summary>Back to its own doorway, where it opens its mouth again and waits.</summary>
        private void Home(float now)
        {
            if (!agent.isOnNavMesh || now < pauseUntil)
            {
                return;
            }
            var way = home - pos;
            if (Flat(way).magnitude > 0.9f || Mathf.Abs(way.y) > 2f)
            {
                homeSince = now;
                Go(home, 3.2f);
                homeLost = !agent.pathPending && (!agent.hasPath || agent.pathStatus != NavMeshPathStatus.PathComplete) ? homeLost + 0.2f : 0f;
                if (homeLost > 5f)
                {
                    // shut off from it: here is as good
                    home = pos;
                    homeGate = false;
                    homeLost = 0f;
                }
                return;
            }
            Halt();
            if (homeGate && !Watched(homeFoot + Vector3.up * 2f) && Fits(homeFoot, homeTurn, out _))
            {
                foot = homeFoot;
                footYaw = homeTurn.eulerAngles.y;
                posed = atHome = true;
                homing = false;
                prey = -1;
                noticed = 0f;
                nearest = 99f;
                Set(Is.Arch);
                return;
            }
            if (now - homeSince > 30f && All.Any(Within))
            {
                homing = false;
            }
        }

        /// <summary>A walled-up doorway on the way of this one, that nobody looks at, with room to stand in it.</summary>
        private bool Gate(PlayerControllerB p, out Vector3 at0, out float turned0)
        {
            at0 = Vector3.zero;
            turned0 = 0f;
            var who = p.transform.position;
            var go = moves.TryGetValue(p, out var m) ? Flat(m.go) : Vector3.zero;
            float most = float.MinValue;
            foreach (var g in gates.OrderBy(q => (q.foot - who).sqrMagnitude).Take(14))
            {
                float d = (g.foot - who).magnitude;
                if (d < 7f || d > 36f || Watched(g.foot + Vector3.up * 2f) || Watched(g.foot + Vector3.up * 0.4f) || !Fits(g.foot, g.turn, out var stand) || !Way(pos, stand, out _) || Passes(who, 6.5f) || !Way(who, stand, out float l) || l > 48f)
                {
                    continue;
                }
                float s = -Mathf.Abs(l - 14f) + Random.Range(0f, 5f) + (go.sqrMagnitude > 0.5f ? 7f * Vector3.Dot(go.normalized, Flat(g.foot - who).normalized) : 0f);
                if (s > most)
                {
                    most = s;
                    at0 = g.foot;
                    turned0 = g.turn.eulerAngles.y;
                    goal = stand;
                }
            }
            return most > float.MinValue;
        }

        /// <summary>Does the way just looked for lead past this place?</summary>
        private bool Passes(Vector3 who, float near0)
        {
            var c = path.corners;
            for (int i = 1; i < c.Length; i++)
            {
                var d = c[i] - c[i - 1];
                float t = d.sqrMagnitude > 0.001f ? Mathf.Clamp01(Vector3.Dot(who - c[i - 1], d) / d.sqrMagnitude) : 0f;
                if ((c[i - 1] + d * t - who).sqrMagnitude < near0 * near0)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Level ground, nothing standing there, high enough.</summary>
        private static bool Fits(Vector3 f, Quaternion turn, out Vector3 stand)
        {
            stand = f;
            if (!Physics.Raycast(f + Vector3.up * 1.2f, Vector3.down, out var h, 2f, Walls, QueryTriggerInteraction.Ignore) || Mathf.Abs(h.point.y - f.y) > 0.22f)
            {
                return false;
            }
            if (Physics.CheckBox(f + turn * new Vector3(0f, 1.95f, 0.25f), new Vector3(1.35f, 1.55f, 0.30f), turn, Walls, QueryTriggerInteraction.Ignore))
            {
                return false;
            }
            if (!NavMesh.SamplePosition(f + turn * new Vector3(0f, 0f, 1.0f), out var n, 1.6f, NavMesh.AllAreas))
            {
                return false;
            }
            stand = n.position;
            return true;
        }

        // ------------------------------------------------------------------ deciding

        private void Decide(float now, float dt)
        {
            var p = prey >= 0 ? All[prey] : null;
            if ((state == Is.Walk || state == Is.Flee) && (now < restUntil || homing || state == Is.Flee) && Met(now, dt) is var met && met != null)
            {
                Plugin.Log.LogInfo($"Solitude: meets player {Id(met)} again, {(met.transform.position - pos).magnitude:0} m away.");
                metFor = 0f;
                misses = 0;
                prey = Id(met);
                restUntil = now + 1.2f;
                Stalk(now);
                return;
            }
            switch (state)
            {
                case Is.Walk:
                case Is.Watch:
                    if (now > restUntil)
                    {
                        var next = Loneliest(now);
                        if (next != null)
                        {
                            Hunt(next, now);
                            return;
                        }
                    }
                    if (state == Is.Watch)
                    {
                        bool close = All.Any(o => Within(o) && (o.transform.position - pos).magnitude < 8f);
                        if (close || now > watchUntil)
                        {
                            Away(now, close ? 3.6f : 2.2f);
                            Set(Is.Walk);
                        }
                        return;
                    }
                    if (homing || !All.Any(Within))
                    {
                        Home(now);
                        return;
                    }
                    Wander(now);
                    return;
                case Is.Flee:
                    if (agent.isOnNavMesh && (!agent.hasPath || agent.remainingDistance < 1.5f || now > goalUntil))
                    {
                        homing = true;
                        Set(Is.Walk);
                    }
                    return;
                case Is.Sneak:
                    if (p == null || !Prey(p) || Nearest(p) < Together || now > sneakUntil)
                    {
                        Lose(now, 4f);
                        return;
                    }
                    if ((p.transform.position - pos).magnitude < 7f && Clear(pos + Vector3.up * 2f, Chest(p)))
                    {
                        // met on the way
                        Stalk(now);
                        return;
                    }
                    if (Flat(goal - pos).magnitude < 0.8f)
                    {
                        Halt();
                        posed = true;
                        noticed = 0f;
                        nearest = 99f;
                        Set(Is.Arch);
                        return;
                    }
                    Go(goal, Watched(pos + Vector3.up * 2f) ? 3f : 7f);
                    return;
                case Is.Arch:
                    Pose(now, dt);
                    return;
                case Is.Stalk:
                    Follow(p, now, dt);
                    return;
                case Is.Full:
                    Carry(now);
                    return;
            }
        }

        private void Hunt(PlayerControllerB p, float now)
        {
            prey = Id(p);
            misses = 0;
            homing = atHome = false;
            togetherFor = lostFor = 0f;
            if (now > archAfter && Gate(p, out var f, out float y))
            {
                foot = f;
                footYaw = y;
                posed = false;
                sneakUntil = now + 40f;
                pathIn = 0f;
                Set(Is.Sneak);
                return;
            }
            Stalk(now);
        }

        private void Stalk(float now)
        {
            posed = homing = atHome = false;
            stalkFrom = now;
            togetherFor = lostFor = 0f;
            pathIn = 0f;
            Set(Is.Stalk);
        }

        private void Lose(float now, float rest)
        {
            prey = -1;
            posed = atHome = false;
            homing = true;
            restUntil = now + rest;
            calmUntil = now + Mathf.Min(rest, 15f);
            goalUntil = 0f;
            Halt();
            Set(Is.Walk);
        }

        private void Pose(float now, float dt)
        {
            float t = now - stateAt;
            if (t < ArchTime)
            {
                return;
            }
            var middle = foot + Vector3.up * 1.7f;
            PlayerControllerB near0 = null;
            float best = 60f;
            foreach (var o in All)
            {
                if (!Prey(o))
                {
                    continue;
                }
                float d = (Chest(o) - middle).magnitude;
                if (d < best)
                {
                    best = d;
                    near0 = o;
                }
            }
            if (near0 != null)
            {
                bool sees = Clear(middle, Chest(near0)), alone = Nearest(near0) > Together;
                var eye = near0.gameplayCamera.transform;
                if (sees && best < 17f && Vector3.Angle(eye.forward, middle - eye.position) < 24f)
                {
                    noticed += dt;
                    nearest = Mathf.Min(nearest, best);
                }
                if (sees && alone && best < 5.6f)
                {
                    prey = Id(near0);
                    Set(Is.Wind);
                    return;
                }
                if (sees && noticed > 1.6f && best > nearest + 2.2f && best < 18f)
                {
                    // seen through: the mouth shuts, and it comes after them
                    prey = Id(near0);
                    Set(Is.Rise);
                    return;
                }
            }
            if (atHome)
            {
                // at home it waits as long as it takes, and leaves only for somebody it can get to
                if (t > 25f && now > restUntil && (near0 == null || best > 12f))
                {
                    var next = Loneliest(now);
                    if (next != null || t > 45f && All.Any(Within))
                    {
                        prey = next != null ? Id(next) : -1;
                        Set(Is.Rise);
                    }
                }
                return;
            }
            if (t > 55f || t > 25f && best > 40f)
            {
                archAfter = now + 30f;
                Set(Is.Rise);
            }
        }

        private void Follow(PlayerControllerB p, float now, float dt)
        {
            if (p == null || !Prey(p))
            {
                Lose(now, 12f);
                return;
            }
            togetherFor = Nearest(p) < Together ? togetherFor + dt : 0f;
            if (togetherFor > 2.4f)
            {
                // they are two again
                Away(now, 3f);
                Lose(now, 14f);
                return;
            }
            if (now - stalkFrom > 85f)
            {
                archAfter = 0f;
                Lose(now, solo ? 45f : 28f);
                return;
            }
            // out of its reach for a moment: to where they last stood
            var to = ground.TryGetValue(prey, out var g) && now - g.when > 0.8f ? g.at : p.transform.position;
            float d = (Chest(p) - (pos + Vector3.up * 2f)).magnitude;
            if (d < 7.4f && now > restUntil && togetherFor <= 0f && Clear(pos + Vector3.up * 2.1f, Chest(p)) && Clear(pos + Vector3.up * 1.2f, Chest(p)))
            {
                Halt();
                Set(Is.Wind);
                return;
            }
            float pace = Mathf.Lerp(2.7f, solo ? 3.4f : 4.3f, (now - stalkFrom) / 35f);
            Go(to, pace);
            bool stuck = agent.isOnNavMesh && !agent.pathPending && agent.pathStatus != NavMeshPathStatus.PathComplete;
            lostFor = stuck ? lostFor + dt : 0f;
            if (lostFor > 5f)
            {
                Lose(now, 10f);
            }
        }

        /// <summary>With nobody alone it keeps to the ends of corridors, where they can see it.</summary>
        private void Wander(float now)
        {
            if (!agent.isOnNavMesh || now < pauseUntil)
            {
                return;
            }
            if (now < goalUntil && agent.hasPath && agent.remainingDistance > 1f)
            {
                return;
            }
            var people = All.Where(Within).ToArray();
            if (agent.hasPath || now < goalUntil)
            {
                Halt();
                goalUntil = 0f;
                if (people.Any(p => (p.transform.position - pos).magnitude < 34f && Clear(pos + Vector3.up * 2.4f, p.gameplayCamera.transform.position)))
                {
                    watchUntil = now + Random.Range(14f, 32f);
                    Set(Is.Watch);
                    return;
                }
                pauseUntil = now + Random.Range(1f, 3.5f);
                return;
            }
            Vector3 best = Vector3.zero;
            float most = float.MinValue;
            for (int i = 0; i < 16 && Nodes.Length > 0; i++)
            {
                var n = Nodes[Random.Range(0, Nodes.Length)].transform.position;
                float d = people.Length > 0 ? people.Min(p => (p.transform.position - n).magnitude) : 30f, s = Random.Range(0f, 8f) - Mathf.Abs(d - 21f);
                if (d > 10f && people.Any(p => (p.transform.position - n).magnitude < 34f && Clear(n + Vector3.up * 2.2f, p.gameplayCamera.transform.position)))
                {
                    s += 22f;
                }
                if (s > most && (n - pos).magnitude > 5f && Way(pos, n, out _))
                {
                    most = s;
                    best = n;
                }
            }
            if (most == float.MinValue)
            {
                pauseUntil = now + 2f;
                return;
            }
            goalUntil = now + 40f;
            pathIn = 0f;
            Go(best, 2.4f);
        }

        /// <summary>To a place far from everybody.</summary>
        private void Away(float now, float pace)
        {
            var best = pos;
            float most = float.MinValue;
            for (int i = 0; i < 18 && Nodes.Length > 0; i++)
            {
                var n = Nodes[Random.Range(0, Nodes.Length)].transform.position;
                float s = All.Where(o => In(o) && Id(o) != victim).Select(o => Mathf.Min(45f, (o.transform.position - n).magnitude)).DefaultIfEmpty(20f).Min() - 0.35f * (n - pos).magnitude;
                if (s > most && Way(pos, n, out _))
                {
                    most = s;
                    best = n;
                }
            }
            goalUntil = now + 18f;
            pathIn = 0f;
            Go(best, pace);
        }

        private void Carry(float now)
        {
            if (turning >= 0 || All.Any(o => In(o) && Id(o) != victim && (o.transform.position - pos).magnitude < 4.5f))
            {
                Halt();
                goalUntil = 0f;
                return;
            }
            if (now > goalUntil || !agent.hasPath || agent.remainingDistance < 1.2f)
            {
                Away(now, 2f);
            }
        }

        private void Timed(float now, float dt)
        {
            float t = now - stateAt;
            var p = prey >= 0 ? All[prey] : null;
            if (victim >= 0 && !In(All[victim]))
            {
                // dead, gone, or taken out of the building
                Plugin.Log.LogInfo("Solitude: what it held is gone.");
                Holds(-1);
                relicFor = -1;
                if (state == Is.Drag || state == Is.Gulp || state == Is.Full)
                {
                    Lose(now, 40f);
                }
            }
            switch (state)
            {
                case Is.Wind:
                    Halt();
                    if (t < (posed ? WindArch : WindTime))
                    {
                        break;
                    }
                    var from = posed ? foot + Vector3.up * 2f : pos + Vector3.up * 2.1f;
                    if (p == null || !Prey(p) || (Chest(p) - from).magnitude > FarReach || !Clear(from, Chest(p)))
                    {
                        Set(Is.Recover);
                        break;
                    }
                    aim = Chest(p) + Vector3.ClampMagnitude(Flat(moves.TryGetValue(p, out var m) ? m.go : Vector3.zero) * (ReachTime * 0.7f), 1.4f);
                    Set(Is.Reach);
                    break;
                case Is.Reach:
                    if (t > ReachTime + 0.45f)
                    {
                        misses++;
                        Set(Is.Recover);
                    }
                    break;
                case Is.Recover:
                    if (t < 1.5f)
                    {
                        break;
                    }
                    if (posed)
                    {
                        Set(Is.Rise);
                    }
                    else if (misses >= (solo ? 2 : 3))
                    {
                        misses = 0;
                        Lose(now, 22f);
                    }
                    else
                    {
                        restUntil = now + 0.8f;
                        float since = stalkFrom;
                        Stalk(now);
                        stalkFrom = since;
                    }
                    break;
                case Is.Rise:
                    if (t > RiseTime)
                    {
                        posed = false;
                        if (atHome && p == null)
                        {
                            // people about, nobody alone: it goes and looks at them
                            atHome = false;
                            Set(Is.Walk);
                            break;
                        }
                        if (atHome && Prey(p) && (p.transform.position - pos).magnitude > 20f)
                        {
                            Hunt(p, now);
                            break;
                        }
                        archAfter = Mathf.Max(archAfter, now + 45f);
                        if (p != null && Prey(p) && Nearest(p) > Together)
                        {
                            restUntil = now + 1f;
                            Stalk(now);
                        }
                        else
                        {
                            Lose(now, 6f);
                        }
                    }
                    break;
                case Is.Drag:
                    if (t > DragTime)
                    {
                        Set(Is.Gulp);
                    }
                    break;
                case Is.Gulp:
                    if (t > GulpTime)
                    {
                        posed = false;
                        prey = -1;
                        turned = turnedFor = 0f;
                        turning = -1;
                        pain = 0;
                        digestAt = now + Mathf.Clamp(ModConfig.PyreSolitudeSeconds.Value, 20f, 240f);
                        goalUntil = 0f;
                        Set(Is.Full);
                    }
                    break;
                case Is.Full:
                    Holding(now, dt);
                    break;
                case Is.Spit:
                    if (!spat && t > 0.55f)
                    {
                        spat = true;
                        Out();
                    }
                    if (t > SpitTime)
                    {
                        archAfter = now + 60f;
                        restUntil = now + 45f;
                        calmUntil = now + 11f;
                        prey = -1;
                        Away(now, 5.4f);
                        Set(Is.Flee);
                    }
                    break;
                case Is.Stun:
                    Halt();
                    if (t > StunTime && now > shockUntil)
                    {
                        prey = -1;
                        posed = false;
                        restUntil = now + 35f;
                        calmUntil = now + 9f;
                        Away(now, 5.2f);
                        Set(Is.Flee);
                    }
                    break;
            }
        }

        private void Holding(float now, float dt)
        {
            if (turning >= 0 && (!In(All[turning]) || (All[turning].transform.position - pos).magnitude > 5f))
            {
                turning = -1;
            }
            turnedFor = turning >= 0 ? turnedFor + dt : Mathf.Max(0f, turnedFor - dt * 2f);
            turned = Mathf.Clamp01(Mathf.Max(turnedFor / 3f, pain / 3f));
            if (now > digestAt)
            {
                int who = victim;
                Plugin.Log.LogInfo($"Solitude: nobody came for player {who}.");
                Say(Ev.Digest, who, pos);
                Holds(-1);
                relicFor = -1;
                Lose(now, 100f);
                return;
            }
            swatIn -= dt;
            if (swatIn > 0f || turning >= 0)
            {
                return;
            }
            foreach (var o in All)
            {
                if (!In(o) || Id(o) == victim)
                {
                    continue;
                }
                var d = Flat(o.transform.position - pos);
                if (d.magnitude < 2.6f && Vector3.Angle(Facing * Vector3.forward, d) < 48f)
                {
                    swatIn = 2.6f;
                    Say(Ev.Swat, Id(o), Chest(o));
                    return;
                }
            }
            swatIn = 0.3f;
        }

        // ------------------------------------------------------------------ what happens to it

        private void Spit(string why)
        {
            if (state != Is.Full && state != Is.Gulp)
            {
                return;
            }
            Plugin.Log.LogInfo($"Solitude: gives player {victim} back ({why}).");
            Halt();
            spat = false;
            turning = -1;
            posed = false;
            Set(Is.Spit);
        }

        /// <summary>In front of it, on ground one can stand on.</summary>
        private void Out()
        {
            int who = victim;
            var to = pos + Facing * new Vector3(0f, 0f, 1.7f);
            foreach (float a in new[] { 0f, 35f, -35f, 80f, -80f, 140f, -140f, 180f })
            {
                var q = pos + Quaternion.Euler(0f, yaw + a, 0f) * new Vector3(0f, 0f, 1.7f);
                if (NavMesh.SamplePosition(q, out var h, 0.8f, NavMesh.AllAreas) && Clear(pos + Vector3.up * 1.3f, h.position + Vector3.up * 1.3f))
                {
                    to = h.position;
                    break;
                }
            }
            Say(Ev.Out, who, to);
            Holds(-1);
            if (relicFor >= 0 && relicFor == who)
            {
                PenanceBell.HostSpawn(to + Vector3.up * 0.7f + Facing * Vector3.right * 0.5f);
            }
            relicFor = -1;
            Tell();
        }

        private void LetGo(string why)
        {
            Plugin.Log.LogInfo($"Solitude: loses player {victim} on the way to its mouth ({why}).");
            Holds(-1);
            misses++;
            Set(Is.Recover);
        }

        /// <summary>Whoever strikes it tells the host.</summary>
        public void Struck(int force) => Tell(Ask.Hit, force);

        private void HostAsk(Ask what, int who, int more)
        {
            if (!Net.IsHost || state == Is.Away || who < 0 || who >= All.Length)
            {
                return;
            }
            switch (what)
            {
                case Ask.Caught:
                    if (state == Is.Reach && victim < 0 && In(All[who]))
                    {
                        Take(who);
                        Set(Is.Drag);
                    }
                    break;
                case Ask.Entered:
                    if (posed && (state == Is.Arch || state == Is.Wind) && victim < 0 && In(All[who]))
                    {
                        aim = Chest(All[who]);
                        Take(who);
                        Set(Is.Gulp);
                    }
                    break;
                case Ask.Gone:
                    if (who == victim)
                    {
                        Holds(-1);
                        relicFor = -1;
                        Lose(Time.time, 40f);
                    }
                    break;
                case Ask.Broke:
                    if (who == victim && state == Is.Drag)
                    {
                        LetGo("broke free");
                    }
                    break;
                case Ask.Forced:
                    if (who == victim)
                    {
                        Spit("forced its way out");
                    }
                    break;
                case Ask.Hit:
                    if (who != victim)
                    {
                        HostHit(who, more);
                    }
                    break;
                case Ask.WheelOn:
                    if (state == Is.Full && who != victim)
                    {
                        turning = who;
                        Halt();
                        Tell();
                    }
                    break;
                case Ask.WheelOff:
                    if (turning == who)
                    {
                        turning = -1;
                        Tell();
                    }
                    break;
                case Ask.WheelDone:
                    if (who != victim)
                    {
                        Spit($"player {who} turned the wheel");
                    }
                    break;
                case Ask.Scream:
                    if (who == victim)
                    {
                        Say(Ev.Scream, who, new Vector3(more, 0f, 0f));
                        RoundManager.Instance.PlayAudibleNoise(pos, 16f, 0.5f);
                    }
                    break;
                case Ask.Thump:
                    if (who == victim)
                    {
                        Say(Ev.Thump, who, pos);
                    }
                    break;
                case Ask.Relic:
                    if (who == victim && relicLeft)
                    {
                        relicFor = who;
                        Say(Ev.Relic, who, pos);
                    }
                    break;
            }
        }

        private void Take(int who)
        {
            Holds(who);
            prey = who;
            misses = 0;
            relicFor = -1;
            Halt();
        }

        private void HostHit(int who, int force)
        {
            float now = Time.time;
            if (state == Is.Spit || state == Is.Stun || state == Is.Flee || now - painAt < 0.25f)
            {
                return;
            }
            Say(Ev.Hurt, who, pos);
            pain += Mathf.Clamp(force, 1, 3);
            if (state == Is.Drag)
            {
                LetGo("was struck");
            }
            else if (state == Is.Full)
            {
                // only its back gives: the wheel moves a third of the way with every blow
                var d = Flat(All[who].transform.position - pos);
                if (Vector3.Angle(Facing * Vector3.back, d) > 75f)
                {
                    pain = Mathf.Max(0, pain - Mathf.Clamp(force, 1, 3));
                }
                else if (pain >= 3)
                {
                    Spit("struck on the wheel");
                }
                else
                {
                    flinchUntil = now + 1.7f;
                    swatIn = Mathf.Max(swatIn, 1.9f);
                }
            }
            else if (state == Is.Arch)
            {
                prey = who;
                Set(Is.Rise);
            }
            else if (pain >= 5)
            {
                pain = 0;
                posed = false;
                Set(Is.Stun);
            }
            else if (state == Is.Wind || state == Is.Reach)
            {
                Set(Is.Recover);
            }
            else if (state == Is.Watch || state == Is.Walk)
            {
                Away(now, 4.4f);
                goalUntil = now + 12f;
                Set(Is.Flee);
            }
        }

        internal void HostBlast(Vector3 where, float range)
        {
            if (!Net.IsHost || state == Is.Away || (pos + Vector3.up * 1.5f - where).magnitude > range)
            {
                return;
            }
            Burnt("a blast");
        }

        /// <summary>Host: the stone faces breathe fire. at: is this point in it?</summary>
        internal void HostFire(System.Func<Vector3, bool> at0)
        {
            if (state != Is.Away && state != Is.Spit && state != Is.Stun && (at0(pos + Vector3.up) || at0(chest)))
            {
                Burnt("fire");
            }
        }

        private float shockUntil, shockFrom, shockAt = -99f;

        /// <summary>Host: the arc of a zap gun is on it (every frame). It cannot move; with somebody inside it takes a while until it brings them up.</summary>
        private void HostShock(int who)
        {
            if (!Net.IsHost || state == Is.Away || state == Is.Spit || state == Is.Gulp || who == victim)
            {
                return;
            }
            float now = Time.time;
            if (now - shockAt > 1f)
            {
                shockFrom = now;
                Say(Ev.Hurt, who, pos);
            }
            shockAt = now;
            if (state == Is.Full && now - shockFrom < 1.8f)
            {
                flinchUntil = now + 0.6f;
                swatIn = Mathf.Max(swatIn, 1f);
                return;
            }
            shockUntil = now + 0.8f;
            if (state != Is.Stun)
            {
                Burnt("a shock");
            }
        }

        private void Burnt(string what)
        {
            if (state == Is.Full || state == Is.Gulp)
            {
                Spit(what);
                return;
            }
            Plugin.Log.LogInfo($"Solitude: {what} drives it off.");
            if (state == Is.Drag)
            {
                Holds(-1);
            }
            posed = false;
            Set(Is.Stun);
        }

        // ------------------------------------------------------------------ tests

        private string HostDebug() => $" | home {home.x:0.0} {home.y:0.0} {home.z:0.0} gate {homeGate} homing {homing} at home {atHome} within {string.Join("/", All.Where(Within).Select(Id))} | today {today} after {appearAfter:0} s (inside {insideFor:0}), gates {gates.Count}, rest {Mathf.Max(0f, restUntil - Time.time):0}, lonely {string.Join("/", lonely.Select(l => $"{l.Key}:{l.Value:0}"))}, solo {solo}, misses {misses}, pain {pain}, noticed {noticed:0.0}, digest {digestAt - Time.time:0}, agent {(agent.enabled ? $"{agent.isOnNavMesh}/{agent.hasPath}/{agent.pathStatus} {agent.remainingDistance:0.0} m at {agent.speed:0.0}" : "off")}";

        /// <summary>sol | sol now [distance] | sol arch [n] (in the n-th nearest doorway) | sol stalk | sol wind | sol take [who] | sol swallow [who] | sol spit | sol burn | sol lit 0.15 | sol hit | sol digest S | sol watch | sol rest S | sol off | sol gates</summary>
        public string DebugDo(string[] a)
        {
            float F(int i, float d) => a.Length > i ? float.Parse(a[i], System.Globalization.CultureInfo.InvariantCulture) : d;
            if (a.Length < 2 || !Net.IsHost)
            {
                return DebugState();
            }
            rolled = true;
            float now = Time.time;
            var me = Me;
            switch (a[1])
            {
                case "now":
                    var ahead = Flat(me.gameplayCamera.transform.forward).normalized;
                    if (!NavMesh.SamplePosition(me.transform.position + ahead * F(2, 10f), out var h, 5f, NavMesh.AllAreas))
                    {
                        return "sol: no ground there";
                    }
                    Appear(h.position);
                    yaw = Yaw(-ahead, 0f);
                    restUntil = now + F(3, 9999f);
                    pauseUntil = now + 9999f;
                    break;
                case "gates":
                    return "sol: " + string.Join(" | ", gates.OrderBy(g => (g.foot - me.transform.position).sqrMagnitude).Take((int)F(2, 12f)).Select(g => $"{g.foot.x:0.0} {g.foot.y:0.0} {g.foot.z:0.0} yaw {g.turn.eulerAngles.y:0} {(Fits(g.foot, g.turn, out _) ? "ok" : "blocked")}")) + $" | {gates.Count(g => Fits(g.foot, g.turn, out _))} of {gates.Count} fit";
                case "arch":
                    leaving = false;
                    var g0 = gates.OrderBy(g => (g.foot - me.transform.position).sqrMagnitude).Where(g => Fits(g.foot, g.turn, out _)).Skip((int)F(2, 0f)).FirstOrDefault();
                    if (g0.foot == Vector3.zero || !Fits(g0.foot, g0.turn, out var stand))
                    {
                        return "sol: no doorway";
                    }
                    Appear(stand);
                    foot = g0.foot;
                    footYaw = g0.turn.eulerAngles.y;
                    prey = Id(me);
                    posed = true;
                    noticed = 0f;
                    nearest = 99f;
                    Set(Is.Arch);
                    return $"sol: passage at {foot.x:0.0} {foot.y:0.0} {foot.z:0.0} yaw {footYaw:0}";
                case "stalk":
                    prey = (int)F(2, Id(me));
                    restUntil = 0f;
                    Stalk(now);
                    break;
                case "hunt":
                    pauseUntil = restUntil = archAfter = 0f;
                    Hunt(All[(int)F(2, Id(me))], now);
                    break;
                case "wind":
                    prey = (int)F(2, Id(me));
                    Set(Is.Wind);
                    break;
                case "swallow":
                    Take((int)F(2, Id(me)));
                    aim = Chest(All[victim]);
                    Set(Is.Gulp);
                    break;
                case "spit":
                    Spit("test");
                    break;
                case "burn":
                    Burnt("test");
                    break;
                case "hit":
                    HostHit((int)F(2, Id(me)), 1);
                    break;
                case "digest":
                    digestAt = now + F(2, 3f);
                    break;
                case "lit":
                    Lit = F(2, 0.15f);
                    break;
                case "watch":
                    watchUntil = now + F(2, 60f);
                    Halt();
                    Set(Is.Watch);
                    break;
                case "rest":
                    restUntil = now + F(2, 0f);
                    pauseUntil = 0f;
                    break;
                case "today":
                    today = true;
                    appearAfter = F(2, 0f);
                    break;
                case "off":
                    today = false;
                    Holds(-1);
                    prey = -1;
                    agent.enabled = false;
                    Set(Is.Away);
                    break;
            }
            return DebugState();
        }
    }
}

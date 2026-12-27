using System.Collections.Generic;
using System.Linq;
using GameNetcodeStuff;
using UnityEngine;
using UnityEngine.AI;

namespace BowserMod.Pueblo
{
    /// <summary>What they want and where they go: only on the host.</summary>
    internal sealed partial class PbFolk
    {
        /// <summary>Nobody goes nearer to the ship than this.</summary>
        private const float Leash = 30f;

        private FolkDay.Step StepOf(Man m) => m.Who.Plan[Mathf.Max(0, m.Part)];

        private void HostStart(Man m)
        {
            m.Known = true;
            m.Hp = Mathf.Clamp(ModConfig.PuebloGanadoHealth.Value, 1, 20) + m.Who.Extra;
            m.Part = part;
            m.Hand = (byte)(m.Gears[0] != null ? 1 : 0);
            bool church = StepOf(m).Deed == Deed.Church;
            if (church)
            {
                m.Spot = nave.position;
                m.SpotYaw = nave.eulerAngles.y;
            }
            else
            {
                Aimed(m);
            }
            if (!NavMesh.SamplePosition(m.Spot, out var h, 4f, NavMesh.AllAreas) && !NavMesh.SamplePosition(nave.position, out h, 6f, NavMesh.AllAreas))
            {
                Plugin.Log.LogWarning($"Pueblo: villager {m.Id} has no ground to stand on at {m.Spot}.");
                m.Mode = Mode.Dead;
                return;
            }
            m.Go.transform.position = m.At = m.Was = h.position;
            m.Yaw = m.SpotYaw;
            Facing(m);
            var a = m.Agent = m.Go.AddComponent<NavMeshAgent>();
            a.agentTypeID = 0;
            a.radius = 0.42f;
            a.height = 2.4f;
            a.acceleration = 16f;
            a.angularSpeed = 0f;
            a.updateRotation = false;
            a.stoppingDistance = 0.15f;
            a.autoBraking = true;
            a.autoTraverseOffMeshLink = false;
            a.obstacleAvoidanceType = ObstacleAvoidanceType.LowQualityObstacleAvoidance;
            a.avoidancePriority = 40 + m.Id;
            if (church)
            {
                m.Mode = Mode.Church;
                a.enabled = false;
                return;
            }
            SetAct(m, Act.Stand);
            Enter(m, Mode.Chore);
            BeginStep(m);
        }

        private void Host(float dt, StartOfRound sor)
        {
            if ((aboutLeft -= dt) <= 0f)
            {
                aboutLeft = 0.2f;
                about.Clear();
                foreach (var p in All)
                {
                    if (p != null && p.isPlayerControlled && !p.isPlayerDead && !p.isInsideFactory && !p.isInHangarShipRoom && !p.inVehicleAnimation && p.transform.position.y > -60f)
                    {
                        about.Add(p);
                    }
                }
            }
            Hours(sor);
            Bell(dt);
            Cars(dt);
            Hops(dt);
            sight = 0;
            foreach (var m in men)
            {
                if (m.Agent == null || m.Mode == Mode.Church)
                {
                    continue;
                }
                m.HostTime += dt;
                if (m.Mode != Mode.Dead && m.Agent.enabled && m.Agent.isOnOffMeshLink)
                {
                    Climb(m, dt);
                }
                if (m.Mode == Mode.Dead)
                {
                    if (m.Agent.enabled)
                    {
                        Busy(m, dt);
                        m.At = m.Go.transform.position;
                        m.Agent.enabled = m.HostTime < 6f || m.Act == Act.Blow;
                    }
                    continue;
                }
                if (!Grounded(m, dt))
                {
                    continue;
                }
                m.ModeTime += dt;
                m.Calm -= dt;
                m.HearWait -= dt;
                if (!Busy(m, dt))
                {
                    m.Think -= dt;
                    if (m.Think <= 0f)
                    {
                        float every = about.Count == 0 ? 1f : m.Mode == Mode.Hunt ? 0.12f : 0.22f;
                        m.Think = every;
                        Think(m, every);
                    }
                    Turn(m, dt);
                }
                m.At = m.Go.transform.position;
            }
            if ((sendLeft -= dt) <= 0f)
            {
                sendLeft = about.Count > 0 ? 0.1f : 0.6f;
                Send();
            }
        }

        /// <summary>
        /// The game makes the walkable ground anew after the landing (what it scattered outside is cut out of it), and whoever stands on it then
        /// has none under the feet: put back on it. True: they can walk.
        /// </summary>
        private bool Grounded(Man m, float dt)
        {
            if (!m.Agent.enabled || m.Agent.isOnNavMesh)
            {
                m.NoGround = 0f;
                return true;
            }
            hopsOld = true;
            if ((m.NoGround -= dt) <= 0f)
            {
                m.NoGround = 0.5f;
                if (NavMesh.SamplePosition(m.Go.transform.position, out var h, 6f, NavMesh.AllAreas))
                {
                    m.Agent.enabled = false;
                    m.Go.transform.position = h.position;
                    m.Agent.enabled = true;
                    m.Goal = Vector3.one * 9999f;
                }
            }
            return m.Agent.isOnNavMesh;
        }

        /// <summary>The parts of the day: everybody goes over to what comes next, not all in the same moment.</summary>
        private void Hours(StartOfRound sor)
        {
            int now = PartNow;
            if (now != part)
            {
                part = now;
                Plugin.Log.LogInfo($"Pueblo: part {part} of the day ({day.Script[part]}).");
                if (phase == 0 && men.Count(m => m.Mode != Mode.Dead && m.Mode != Mode.Church && m.Who.Plan[part].Deed == Deed.Church) >= 2)
                {
                    tolls++;
                }
                foreach (var m in men)
                {
                    m.TurnAt = Time.time + (m.Who.Plan[part].Deed == Deed.Church ? Random.Range(1f, 6f) : Random.Range(0f, 28f));
                }
            }
            foreach (var m in men)
            {
                if (m.Part != part && Time.time > m.TurnAt && (m.Mode == Mode.Chore || m.Mode == Mode.Home) && m.Agent != null && m.Act != Act.Climb)
                {
                    m.Part = part;
                    Enter(m, Mode.Chore);
                    SetAct(m, Act.Stand);
                    BeginStep(m);
                }
            }
        }

        // ------------------------------------------------------------------ moves

        private void SetAct(Man m, Act a)
        {
            if (m.Act == Act.Climb && a != Act.Climb && m.Agent != null && !m.Agent.enabled)
            {
                Ashore(m);
            }
            m.Act = a;
            m.Count++;
            m.HostTime = 0f;
            m.Start = m.Go.transform.position;
            m.StartYaw = m.Yaw;
            m.Went = Vector3.zero;
            if (m.Agent != null && m.Agent.enabled && m.Agent.isOnNavMesh && a != Act.Go && a != Act.Carry && a != Act.Cart)
            {
                m.Agent.ResetPath();
                m.Agent.velocity = Vector3.zero;
            }
        }

        private void Enter(Man m, Mode mode)
        {
            m.Mode = mode;
            m.ModeTime = 0f;
            m.Wait = 0f;
            m.Late = 0f;
            m.Stage = 0;
            m.Engaged = false;
            if (mode != Mode.Hunt && mode != Mode.Stare && mode != Mode.Fetch)
            {
                m.Face = -1;
                m.Target = -1;
            }
        }

        /// <summary>A move that has to be finished: carries the body along and says what comes after it.</summary>
        private bool Busy(Man m, float dt)
        {
            if (m.Act == Act.Climb)
            {
                Climbing(m, dt);
                return true;
            }
            if (m.Act == Act.Neck)
            {
                Facing(m);
                if (m.Victim < 0 || m.Victim >= All.Length || All[m.Victim].isPlayerDead)
                {
                    m.Victim = -1;
                    After(m);
                }
                else if (m.HostTime > 4.5f)
                {
                    SetAct(m, Act.Throw);
                }
                return true;
            }
            if (m.Act == Act.Lie)
            {
                if (m.HostTime > 1.3f)
                {
                    SetAct(m, Act.Rise);
                }
                return true;
            }
            string clip = m.Act == Act.Swing || m.Act == Act.Swing2 || Once.ContainsKey(m.Act) ? Pick(m) : null;
            if (clip == null)
            {
                return false;
            }
            var move = Move.All[clip];
            if ((m.Act == Act.Swing || m.Act == Act.Swing2 || m.Act == Act.Catch) && m.HostTime < 0.38f && m.Target >= 0)
            {
                Aim(m, All[m.Target].transform.position, 260f * dt);
                m.StartYaw = m.Yaw;
            }
            else if (m.Act == Act.Find && m.Target >= 0)
            {
                Aim(m, seenAt[m.Target], 200f * dt);
                m.StartYaw = m.Yaw;
            }
            move.At(m.HostTime, out float right, out float ahead, out float turn);
            var way = Quaternion.Euler(0f, m.StartYaw, 0f) * new Vector3(right, 0f, ahead) * Size;
            if (m.Agent.enabled && m.Agent.isOnNavMesh)
            {
                m.Agent.Move(way - m.Went);
            }
            m.Went = way;
            m.Yaw = m.StartYaw + turn;
            Facing(m);
            if (m.HostTime < (Cut.TryGetValue(clip, out float cut) ? cut : move.Seconds))
            {
                return true;
            }
            switch (m.Act)
            {
                case Act.Off:
                case Act.Blow: SetAct(m, m.Hp <= 0 ? Act.DieDown : Act.Lie); break;
                case Act.Die:
                case Act.DieDown: break;
                case Act.Throw: m.Victim = -1; After(m); break;
                default: After(m); break;
            }
            return true;
        }

        private void After(Man m)
        {
            m.Think = 0f;
            m.NextBlow = Time.time + Random.Range(0.5f, 1.7f);
            m.Engaged = false;
            SetAct(m, Act.Stand);
        }

        private static void Facing(Man m) => m.Go.transform.rotation = Quaternion.Euler(0f, m.Yaw, 0f);

        private static void Aim(Man m, Vector3 at, float most)
        {
            var d = at - m.Go.transform.position;
            if (d.x * d.x + d.z * d.z > 0.01f)
            {
                m.Yaw = Mathf.MoveTowardsAngle(m.Yaw, Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg, most);
            }
        }

        private void Turn(Man m, float dt)
        {
            var v = m.Agent.velocity;
            if (v.x * v.x + v.z * v.z > 0.04f)
            {
                Aim(m, m.Go.transform.position + v, (m.Act == Act.Cart ? 80f : 300f) * dt);
            }
            else if ((m.Mode == Mode.Hunt || m.Mode == Mode.Stare) && m.Target >= 0)
            {
                Aim(m, seenAt[m.Target], (m.Mode == Mode.Stare ? 120f : 240f) * dt);
            }
            else if (m.Mode == Mode.Listen)
            {
                Aim(m, m.Heard, 170f * dt);
            }
            else if (m.Mode == Mode.Chore && m.There)
            {
                m.Yaw = Mathf.MoveTowardsAngle(m.Yaw, m.SpotYaw + m.Glance, 95f * dt);
            }
            Facing(m);
        }

        /// <summary>Walks there; true once it has arrived.</summary>
        private bool Go(Man m, Vector3 to, float speed, Act how, float near = 0.6f)
        {
            var d = to - m.Go.transform.position;
            float dy = Mathf.Abs(d.y);
            d.y = 0f;
            if (d.magnitude < near && dy < 2.5f)
            {
                m.Fenced = false;
                if (m.Act == Act.Go || m.Act == Act.Carry || m.Act == Act.Cart)
                {
                    SetAct(m, Act.Stand);
                }
                return true;
            }
            if (m.Act != how)
            {
                SetAct(m, how);
                m.Goal = Vector3.one * 9999f;
            }
            m.Agent.speed = speed;
            // nobody climbs a fence with a bucket, or on an ordinary walk unless there is no other way
            if (how == Act.Go && !m.Fenced && !m.Agent.pathPending && m.Agent.hasPath && m.Agent.pathStatus == NavMeshPathStatus.PathPartial && m.Agent.remainingDistance < 0.8f)
            {
                m.Fenced = true;
            }
            int ground = how == Act.Go && (m.Mode != Mode.Chore || m.Fenced) ? NavMesh.AllAreas : NoHop;
            if (m.Agent.areaMask != ground)
            {
                m.Agent.areaMask = ground;
                m.Goal = Vector3.one * 9999f;
            }
            if ((m.Goal - to).sqrMagnitude > 0.5f || (!m.Agent.hasPath && !m.Agent.pathPending))
            {
                m.Goal = to;
                m.Agent.SetDestination(to);
            }
            return false;
        }

        // ------------------------------------------------------------------ what they do all day

        /// <summary>Where this step of the day takes them now, and which way they look there.</summary>
        private void Aimed(Man m)
        {
            var s = StepOf(m);
            var of = places[(int)s.Deed];
            var spots = of[s.Place % of.Length];
            var p = spots[m.Leg % spots.Length];
            m.Spot = p.position;
            m.SpotYaw = p.eulerAngles.y;
            m.Glance = 0f;
            if (s.Deed == Deed.Talk)
            {
                int side = s.Slot == 0 ? -1 : 1;
                m.Spot += p.right * side * 0.85f;
                m.SpotYaw = Quaternion.LookRotation(-p.right * side).eulerAngles.y;
            }
            else if (s.Deed == Deed.Fire)
            {
                m.Spot = fire.position + Quaternion.Euler(0f, s.Slot, 0f) * Vector3.forward * (4.1f + 0.35f * (m.Id % 3));
                m.SpotYaw = s.Slot + 180f;
            }
            if (NavMesh.SamplePosition(m.Spot, out var h, 2.5f, NavMesh.AllAreas))
            {
                m.Spot = h.position;
            }
        }

        private static string Needs(Deed d) => d == Deed.Water ? "bucket" : d == Deed.Dig ? "hoe" : d == Deed.Cart ? "cart" : null;

        /// <summary>In the evening some of them have something else in the hand: changed when nobody is near enough to see it.</summary>
        private void Evening(Man m, bool unseen)
        {
            if (m.Part < FolkDay.Parts - 1 || m.Changed)
            {
                return;
            }
            if (m.Gears[0] == m.Gears[1])
            {
                m.Changed = true;
            }
            else if (unseen || about.All(p => (p.transform.position - m.At).sqrMagnitude > 45f * 45f))
            {
                m.Changed = true;
                m.Down = 0;
                m.Hand = (byte)(m.Gears[1] != null ? 2 : 0);
            }
        }

        /// <summary>Their tool lies somewhere and they want it back for what they do now.</summary>
        private bool Misses(Man m)
        {
            if (m.Hand != 0 || m.Down == 0)
            {
                return false;
            }
            string kind = m.Gears[m.Down - 1].Kind;
            return kind == "bucket" || kind == "cart" ? Needs(StepOf(m).Deed) == kind : m.Part < FolkDay.Parts - 1 || m.Gears[0] == m.Gears[1] || m.Down == 2;
        }

        private void BeginStep(Man m)
        {
            var s = StepOf(m);
            m.Late = 0f;
            m.Wait = 0f;
            m.There = false;
            m.NextThreat = Time.time + Random.Range(6f, 20f);
            Evening(m, false);
            if (s.Deed == Deed.Church)
            {
                Enter(m, Mode.Bell);
                Drop(m, true);
                m.BellWait = Random.Range(0.5f, 5f);
                return;
            }
            if ((m.Job == "bucket" || m.Job == "cart") && m.Job != Needs(s.Deed))
            {
                Drop(m, true);
            }
            if (Misses(m))
            {
                Enter(m, Mode.Home);
                return;
            }
            int n = places[(int)s.Deed][s.Place % places[(int)s.Deed].Length].Length;
            m.Leg = s.Deed == Deed.Walk || s.Deed == Deed.Cart ? Near(m, places[(int)s.Deed][s.Place % places[(int)s.Deed].Length]) : m.Leg % n;
            Aimed(m);
        }

        /// <summary>A way is joined at its nearest point.</summary>
        private static int Near(Man m, Transform[] way)
        {
            int best = 0;
            for (int i = 1; i < way.Length; i++)
            {
                if ((way[i].position - m.Go.transform.position).sqrMagnitude < (way[best].position - m.Go.transform.position).sqrMagnitude)
                {
                    best = i;
                }
            }
            return best;
        }

        private void Home(Man m)
        {
            if (Misses(m))
            {
                bool cart = m.Gears[m.Down - 1].Kind == "cart";
                if (!Go(m, m.DownAt, Haste, Act.Go, cart ? 0.4f : 0.8f) && m.ModeTime < 200f)
                {
                    return;
                }
                m.Hand = m.Down;
                m.Down = 0;
                m.Yaw = cart ? m.DownYaw : m.Yaw;
            }
            m.Notice = 0f;
            Enter(m, Mode.Chore);
            BeginStep(m);
            m.Wait = 0.6f;
        }

        private void Chore(Man m, float dt)
        {
            var s = StepOf(m);
            Evening(m, false);
            if (m.Wait > 0f && s.Deed != Deed.Dig)
            {
                // standing about for a moment
                m.Wait -= dt;
                return;
            }
            float stroll = Stroll * m.Who.Pace;
            if (!m.There && (m.Late += dt) > 100f)
            {
                // something is in the way: the next one
                m.Late = 0f;
                m.Leg++;
                Aimed(m);
                return;
            }
            switch (s.Deed)
            {
                case Deed.Water:
                    if (Go(m, m.Spot, stroll * 0.95f, Act.Carry, 0.7f))
                    {
                        m.Late = 0f;
                        m.Yaw = m.SpotYaw;
                        SetAct(m, m.Leg++ % 2 == 0 ? Act.Fill : Act.Pour);
                        Aimed(m);
                    }
                    break;
                case Deed.Cart:
                    if (Go(m, m.Spot, stroll, Act.Cart, 1.4f))
                    {
                        m.Late = 0f;
                        m.Leg++;
                        m.Wait = Random.value < 0.4f ? Random.Range(2f, 7f) : 0f;
                        Aimed(m);
                    }
                    break;
                case Deed.Dig:
                    if (!m.There)
                    {
                        if (!Go(m, m.Spot, stroll, Act.Go, 0.8f))
                        {
                            break;
                        }
                        m.There = true;
                    }
                    if (m.Act == Act.Stand)
                    {
                        m.Wait = Random.Range(12f, 30f);
                        SetAct(m, Act.Dig);
                    }
                    else if ((m.Wait -= dt) <= 0f)
                    {
                        SetAct(m, Act.Rest);
                    }
                    break;
                case Deed.Walk:
                    var lead = s.Lead >= 0 ? men[s.Lead] : null;
                    if (lead != null && lead.Mode == Mode.Chore && lead.Part == m.Part)
                    {
                        // two of them side by side, one half a step behind
                        var beside = lead.At + Quaternion.Euler(0f, lead.Yaw, 0f) * new Vector3(1.15f, 0f, -1.3f);
                        float d = (beside - m.At).magnitude;
                        m.Late = 0f;
                        if (d > (m.Act == Act.Go ? 0.6f : 1.2f))
                        {
                            Go(m, beside, Stroll * lead.Who.Pace * (d > 4f ? 1.7f : 1.12f), Act.Go, 0.5f);
                        }
                        else if (m.Act == Act.Go)
                        {
                            SetAct(m, Act.Stand);
                        }
                        break;
                    }
                    if (Go(m, m.Spot, stroll, Act.Go, 1f))
                    {
                        m.Late = 0f;
                        m.Leg++;
                        m.Wait = Random.value < 0.6f ? Random.Range(2f, 9f) : 0f;
                        Aimed(m);
                    }
                    break;
                default:
                    Post(m, s, dt, stroll);
                    break;
            }
        }

        /// <summary>The ones that stay where they are: talking, on guard, around the fire, behind a door.</summary>
        private void Post(Man m, FolkDay.Step s, float dt, float stroll)
        {
            if (m.There)
            {
                m.There = (m.Spot - m.At).sqrMagnitude < 2.2f;
            }
            if (!m.There)
            {
                if (!Go(m, m.Spot, stroll * 1.1f, Act.Go, 0.5f))
                {
                    return;
                }
                m.There = true;
                m.Late = 0f;
                if (s.Deed == Deed.House)
                {
                    m.Face = -2;
                    m.SpotYaw = Corner(m);
                }
            }
            if (Time.time < m.NextThreat)
            {
                return;
            }
            m.NextThreat = Time.time + Random.Range(5f, 14f);
            if (s.Deed == Deed.Guard)
            {
                m.Glance = Random.Range(-60f, 60f);
            }
            else if (s.Deed == Deed.Fire && Random.value < 0.35f)
            {
                SetAct(m, Act.Threat);
            }
            else if (s.Deed == Deed.Talk)
            {
                m.Glance = Random.Range(-18f, 18f);
            }
        }

        /// <summary>Behind a door: some look at the way in, some at the wall.</summary>
        private float Corner(Man m)
        {
            float best = 0f, far = -1f;
            bool wall = m.Id % 3 == 1;
            var eye = m.At + Vector3.up * 1.5f;
            for (int i = 0; i < 16; i++)
            {
                float d = Physics.Raycast(eye, Quaternion.Euler(0f, i * 22.5f, 0f) * Vector3.forward, out var h, 9f, Walls, QueryTriggerInteraction.Ignore) ? h.distance : 9f;
                d = wall ? 9f - d : d;
                if (d > far)
                {
                    far = d;
                    best = i * 22.5f;
                }
            }
            return best;
        }

        // ------------------------------------------------------------------ noticing

        private float Range => 24f * (TimeOfDay.Instance.currentLevelWeather == LevelWeatherType.Foggy ? 0.6f : 1f) * (PbMoon.DayTime > 0.72f ? 0.78f : 1f);

        private bool Sees(Man m, PlayerControllerB p, out float d)
        {
            var eye = m.Go.transform.position + Vector3.up * 2.15f;
            var to = p.gameplayCamera.transform.position;
            d = Vector3.Distance(eye, to);
            float far = Range * m.Who.Sight * (p.isCrouching ? 0.55f : 1f) * (m.Mode == Mode.Hunt ? 1.6f : m.Mode == Mode.Stare ? 1.3f : 1f);
            if (d > far || sight > 6)
            {
                return false;
            }
            var flat = to - eye;
            flat.y = 0f;
            if (m.Mode != Mode.Hunt && Vector3.Angle(m.Go.transform.forward, flat) > 65f && d > (p.isCrouching ? 1.3f : 3f))
            {
                return false;
            }
            // a handful of these a frame, never more
            sight++;
            return !Physics.Linecast(eye, to, StartOfRound.Instance.collidersAndRoomMaskAndDefault, QueryTriggerInteraction.Ignore);
        }

        private static bool Forbidden(Vector3 at) => (at - new Vector3(0f, at.y, -14f)).sqrMagnitude < Leash * Leash;

        private void Saw(int who)
        {
            seenAt[who] = All[who].transform.position;
            seenTime[who] = Time.time;
        }

        /// <summary>One of them is sure that there is somebody. What comes of it is a matter of who it is.</summary>
        private void Spotted(Man m, int who, float d)
        {
            Saw(who);
            if (men.Any(o => o != m && o.Mode == Mode.Hunt && o.Target == who && (o.At - m.At).sqrMagnitude < 35f * 35f))
            {
                After(m, who);
                return;
            }
            switch (m.Who.Temper)
            {
                case Temper.Silent:
                    After(m, who);
                    break;
                case Temper.Starer when d > 7.5f:
                    Enter(m, Mode.Stare);
                    m.Target = who;
                    m.Face = (sbyte)who;
                    m.StareFor = 7f + 8f * m.Who.Nerve;
                    SetAct(m, Act.Stand);
                    break;
                case Temper.Fetcher:
                    var at = All[who].transform.position;
                    var mate = men.Where(o => o != m && (o.Mode == Mode.Chore || o.Mode == Mode.Home || o.Mode == Mode.Listen) && (o.At - m.At).sqrMagnitude > 81f && (o.At - m.At).sqrMagnitude < 110f * 110f && (o.At - at).sqrMagnitude > 100f)
                        .OrderBy(o => (o.At - m.At).sqrMagnitude).FirstOrDefault();
                    if (mate == null || d < 5f)
                    {
                        Alarm(m, who, true);
                        break;
                    }
                    Drop(m, false);
                    Enter(m, Mode.Fetch);
                    m.Target = who;
                    m.Face = -1;
                    m.Mate = mate.Id;
                    break;
                default:
                    Alarm(m, who, true);
                    break;
            }
        }

        /// <summary>Goes after somebody.</summary>
        private void After(Man m, int who)
        {
            Drop(m, false);
            Enter(m, Mode.Hunt);
            m.Target = who;
            m.Face = (sbyte)who;
            m.WakeFor = -1;
        }

        private void Alarm(Man m, int who, bool point)
        {
            After(m, who);
            if (point && Time.time > nextFind)
            {
                nextFind = Time.time + 16f;
                SetAct(m, Act.Find);
            }
            Rouse(m, who, 38f);
        }

        /// <summary>The others hear it.</summary>
        private void Rouse(Man m, int who, float range)
        {
            foreach (var o in men)
            {
                float d = (o.At - m.At).magnitude;
                if (o != m && o.WakeFor < 0 && d < range && o.Calm <= 0f && (o.Mode == Mode.Chore || o.Mode == Mode.Listen || o.Mode == Mode.Search || o.Mode == Mode.Home || o.Mode == Mode.Stare))
                {
                    o.WakeFor = who;
                    o.WakeAt = Time.time + 0.7f + d / 18f + Random.Range(0f, 1.3f);
                }
            }
        }

        public void HostHear(byte id, Vector3 at, float loud)
        {
            if (id >= men.Count)
            {
                return;
            }
            var m = men[id];
            if (Blind || m.HearWait > 0f || (m.Mode != Mode.Chore && m.Mode != Mode.Home) || m.Calm > 0f || m.Act == Act.Fill || m.Act == Act.Pour || Forbidden(at) || about.Count == 0)
            {
                return;
            }
            float d = (at - m.At).magnitude;
            if (loud < 0.35f || (loud < 0.55f && d > 8f * m.Who.Nerve) || d > 40f || Mathf.Abs(at.y - m.At.y) > 9f)
            {
                return;
            }
            m.HearWait = 6f;
            m.Heard = at;
            Enter(m, Mode.Listen);
            SetAct(m, Act.Stand);
        }

        /// <summary>Puts down what is in the hands: the bucket and the cart when there is somebody to go after, everything when the bell calls.</summary>
        private void Drop(Man m, bool everything)
        {
            if (m.Hand == 0 || (!everything && m.Tooled))
            {
                return;
            }
            m.Down = m.Hand;
            m.Hand = 0;
            m.DownAt = m.Go.transform.position;
            m.DownYaw = m.Yaw;
        }

        // ------------------------------------------------------------------ thinking

        private void Think(Man m, float dt)
        {
            if (m.Mode != Mode.Hunt && m.Mode != Mode.Bell && m.Mode != Mode.Fetch && !Blind && Watch(m, dt))
            {
                return;
            }
            float pace = m.Who.Pace;
            switch (m.Mode)
            {
                case Mode.Chore: Chore(m, dt); break;
                case Mode.Listen:
                    if (m.ModeTime > 1.6f && m.Tooled && m.ModeTime < 9f && !Go(m, m.Heard, Stroll * 1.2f, Act.Go, 2.5f))
                    {
                        break;
                    }
                    if (m.Act == Act.Go)
                    {
                        SetAct(m, Act.Stand);
                    }
                    if (m.ModeTime > (m.Tooled ? 6f : 3f) && (m.Wait += dt) > 1.5f)
                    {
                        Enter(m, Mode.Home);
                    }
                    break;
                case Mode.Stare: Stare(m); break;
                case Mode.Fetch:
                    var mate = men[m.Mate];
                    if (mate.Mode == Mode.Dead || mate.Mode == Mode.Church || mate.Mode == Mode.Hunt || m.ModeTime > 16f || Go(m, mate.At, Dash * 0.95f * pace, Act.Go, 3.2f))
                    {
                        // out of breath, but they are told
                        seenTime[m.Target] = Time.time;
                        Alarm(m, m.Target, true);
                    }
                    break;
                case Mode.Hunt: Hunt(m); break;
                case Mode.Search: Search(m, dt); break;
                case Mode.Home: Home(m); break;
                case Mode.Bell:
                    if (m.ModeTime < m.BellWait)
                    {
                        break;
                    }
                    if (Go(m, nave.position, Haste * pace, Act.Go, 0.75f) || m.ModeTime > 260f)
                    {
                        Enter(m, Mode.Church);
                        SetAct(m, Act.Gone);
                        m.Agent.enabled = false;
                    }
                    break;
            }
        }

        /// <summary>Looks and listens beside whatever it is doing. True: it has something else to do now.</summary>
        private bool Watch(Man m, float dt)
        {
            if (m.WakeFor >= 0 && Time.time > m.WakeAt)
            {
                int who = m.WakeFor;
                m.WakeFor = -1;
                if (Time.time - seenTime[who] < 6f && !Forbidden(seenAt[who]))
                {
                    After(m, who);
                    return true;
                }
            }
            if (m.Calm > 0f || m.Mode == Mode.Stare)
            {
                return false;
            }
            bool any = false;
            foreach (var p in about)
            {
                if (Forbidden(p.transform.position) || !Sees(m, p, out float d))
                {
                    continue;
                }
                any = true;
                m.Notice += dt * Mathf.Lerp(3.4f, 0.8f, d / (Range * m.Who.Sight)) * m.Who.Nerve * (m.Mode == Mode.Search ? 2f : 1f);
                if (m.Notice > 1f)
                {
                    m.Notice = 0f;
                    Spotted(m, (int)p.playerClientId, d);
                    return true;
                }
            }
            if (!any)
            {
                m.Notice = Mathf.Max(0f, m.Notice - dt * 0.5f);
            }
            return false;
        }

        /// <summary>Only looks. Come too near, or let it look for too long, and it is over.</summary>
        private void Stare(Man m)
        {
            var p = All[m.Target];
            bool there = about.Contains(p) && Sees(m, p, out _);
            if (there)
            {
                Saw(m.Target);
                if ((p.transform.position - m.At).magnitude < 6.5f)
                {
                    After(m, m.Target);
                    Rouse(m, m.Target, 16f);
                }
                else if (m.ModeTime > m.StareFor)
                {
                    Alarm(m, m.Target, true);
                }
            }
            else if (Time.time - seenTime[m.Target] > 3.5f)
            {
                Enter(m, Mode.Home);
                m.Calm = 2f;
            }
        }

        private void Search(Man m, float dt)
        {
            if (m.Stage == 0)
            {
                if (Go(m, m.Heard, Dash * 0.8f * m.Who.Pace, Act.Go, 1.2f) || m.ModeTime > 11f)
                {
                    m.Stage = 1;
                    m.Wait = 1.8f;
                }
                return;
            }
            if (m.Wait > 0f)
            {
                m.Wait -= dt;
                return;
            }
            if (m.ModeTime > m.Who.Grudge)
            {
                Enter(m, Mode.Home);
                return;
            }
            if (m.Stage == 2 && !Go(m, m.Heard, Haste, Act.Go, 0.8f) && (m.Late += dt) < 7f)
            {
                return;
            }
            m.Stage = 2;
            m.Late = 0f;
            m.Wait = Random.Range(0.6f, 2.2f);
            var r = Random.insideUnitCircle * 9f;
            m.Heard = NavMesh.SamplePosition(m.At + new Vector3(r.x, 0f, r.y), out var h, 3f, NavMesh.AllAreas) ? h.position : m.At;
        }

        private void Hunt(Man m)
        {
            float now = Time.time;
            // whom: the nearest one that somebody of them still sees
            int best = -1;
            float bestD = 1e9f;
            foreach (var p in about)
            {
                int i = (int)p.playerClientId;
                if (Sees(m, p, out _))
                {
                    Saw(i);
                }
                float d = (seenAt[i] - m.At).magnitude - (i == m.Target ? 3f : 0f);
                if (now - seenTime[i] < 3.5f && !Forbidden(seenAt[i]) && d < bestD)
                {
                    bestD = d;
                    best = i;
                }
            }
            if (best < 0)
            {
                bool left = m.Target < 0 || Forbidden(seenAt[m.Target]);
                m.Heard = m.Target >= 0 ? seenAt[m.Target] : m.At;
                Enter(m, left ? Mode.Home : Mode.Search);
                m.Calm = left ? 6f : 0f;
                SetAct(m, Act.Stand);
                return;
            }
            m.Target = best;
            m.Face = (sbyte)best;
            var style = m.Who.Style;
            var to = seenAt[best];
            var gapTo = to - m.At;
            gapTo.y *= 0.5f;
            float dist = gapTo.magnitude;
            bool bare = !m.Tooled;
            float reach = bare ? 2.5f : m.Job == "hoe" ? 3.0f : 2.05f;
            int busy = 0;
            bool grabbed = false;
            foreach (var o in men)
            {
                if (o != m && o.Target == best && (o.Engaged || o.Act == Act.Swing || o.Act == Act.Swing2 || o.Act == Act.Catch))
                {
                    busy++;
                }
                grabbed |= o.Victim == best;
            }
            if (!m.Engaged && !grabbed && now > m.NextBlow && dist < 9f && (busy < day.Crowd || dist < 1.8f || style == Style.Rash))
            {
                // the patient ones wait until you are busy, or look the other way
                bool back = Vector3.Dot(All[best].transform.forward, m.At - All[best].transform.position) < 0f;
                m.Engaged = style != Style.Patient || busy > 0 || back || dist < 2.4f || m.ModeTime > 14f;
            }
            if (grabbed)
            {
                m.Engaged = false;
            }
            float speed = Mathf.Clamp(ModConfig.PuebloGanadoSpeed.Value, 0.3f, 2f) * m.Who.Pace;
            if (m.Engaged)
            {
                if (dist < reach)
                {
                    var flat = to - m.At;
                    flat.y = 0f;
                    if (Vector3.Angle(Quaternion.Euler(0f, m.Yaw, 0f) * Vector3.forward, flat) < 40f && Mathf.Abs(to.y - m.At.y) < 2f)
                    {
                        SetAct(m, bare ? Act.Catch : m.Job == "hoe" && Random.value < 0.3f ? Act.Swing2 : Act.Swing);
                        Rouse(m, best, 14f);
                    }
                    else if (m.Act != Act.Stand)
                    {
                        SetAct(m, Act.Stand);
                    }
                    return;
                }
                Go(m, to, (dist > 3.6f ? Dash : Haste * 1.5f) * speed, Act.Go, reach * 0.7f);
                return;
            }
            float ring = (style == Style.Patient ? 6.2f : 3.8f) + 0.35f * m.Id;
            if (dist > ring + (m.Act == Act.Stand ? 1.2f : 0f))
            {
                // around one side, while there is room for it
                if ((style == Style.Left || style == Style.Right) && dist > 8f && dist < 45f)
                {
                    var line = (to - m.At).normalized;
                    var via = to + Vector3.Cross(Vector3.up, line) * (style == Style.Left ? -1f : 1f) * Mathf.Min(8f, dist * 0.5f) - line * 2f;
                    to = NavMesh.SamplePosition(via, out var h, 2.5f, NavMesh.AllAreas) ? h.position : to;
                }
                // first they come at a walk
                bool run = style == Style.Rash || (dist < 11f ? dist > ring + 2f : m.ModeTime > 3f);
                Go(m, to, (run ? Dash : Haste) * speed, Act.Go, 1f);
                return;
            }
            if (m.Act != Act.Stand)
            {
                SetAct(m, Act.Stand);
            }
            if (now > m.NextThreat)
            {
                m.NextThreat = now + Random.Range(5f, 9f);
                if (m.ModeTime > 1.5f && m.Who.Temper != Temper.Silent)
                {
                    SetAct(m, Act.Threat);
                }
            }
        }

        // ------------------------------------------------------------------ the bell

        private static bool OnFeet(Man m) => m.Act != Act.Neck && m.Act != Act.Throw && m.Act != Act.Lie && m.Act != Act.Rise && m.Act != Act.Off && m.Act != Act.Blow && m.Act != Act.Hurt && m.Act != Act.Hurt2 && m.Act != Act.Climb;

        private void Bell(float dt)
        {
            if (!called && day.Call > 0f && StartOfRound.Instance.shipHasLanded && PbMoon.DayTime >= day.Call)
            {
                called = true;
                if (PbMoon.DayTime < 0.62f)
                {
                    Call();
                }
            }
            if (phase == 1)
            {
                bellTime += dt;
                foreach (var m in men)
                {
                    // whoever had somebody by the neck, or lay on the ground, follows when that is over
                    if (bellTime < 150f && m.Agent != null && m.Mode != Mode.Bell && m.Mode != Mode.Church && m.Mode != Mode.Dead && OnFeet(m) && m.Knocked < Time.time)
                    {
                        m.WakeFor = -1;
                        Drop(m, true);
                        Enter(m, Mode.Bell);
                        m.BellWait = Random.Range(1.6f, 4.5f);
                        SetAct(m, Act.Stand);
                    }
                }
                if (bellTime > 20f && (bellTime > 270f || men.All(m => m.Agent == null || m.Mode == Mode.Church || m.Mode == Mode.Dead || m.Mode == Mode.Hunt)))
                {
                    phase = 2;
                    inUntil = Time.time + day.Stay;
                    Plugin.Log.LogInfo($"Pueblo: they are in the church after {bellTime:0} s.");
                }
            }
            else if (phase == 2 && Time.time > inUntil)
            {
                phase = 0;
            }
            if (phase != 0 || Time.time < nextOut || !StartOfRound.Instance.shipHasLanded)
            {
                return;
            }
            // out again, one after the other
            var next = men.FirstOrDefault(m => m.Mode == Mode.Church && m.Who.Plan[part].Deed != Deed.Church);
            if (next == null)
            {
                return;
            }
            if (Time.time - lastOut > 25f)
            {
                outs++;
                Plugin.Log.LogInfo("Pueblo: they come out of the church.");
            }
            lastOut = Time.time;
            nextOut = Time.time + Random.Range(1.6f, 3.4f);
            next.Part = part;
            Evening(next, true);
            next.Agent.enabled = true;
            next.Agent.Warp(NavMesh.SamplePosition(nave.position, out var h, 4f, NavMesh.AllAreas) ? h.position : nave.position);
            next.Yaw = nave.eulerAngles.y;
            Facing(next);
            Enter(next, Mode.Chore);
            SetAct(next, Act.Stand);
            BeginStep(next);
            next.Calm = 3f;
        }

        private void Call()
        {
            phase = 1;
            bellTime = 0f;
            tolls++;
            Plugin.Log.LogInfo($"Pueblo: the bell calls at {PbMoon.DayTime:0.000}.");
        }

        // ------------------------------------------------------------------ blows, blasts, cars

        private void Cars(float dt)
        {
            if ((carsLeft -= dt) <= 0f)
            {
                carsLeft = 4f;
                cars.Clear();
                foreach (var c in FindObjectsOfType<VehicleController>())
                {
                    cars.Add((c.transform, c.transform.position, 0f));
                }
            }
            if (cars.Count == 0 || dt <= 0f)
            {
                return;
            }
            for (int i = 0; i < cars.Count; i++)
            {
                var (car, was, speed) = cars[i];
                if (car == null)
                {
                    continue;
                }
                speed = Mathf.Lerp(speed, (car.position - was).magnitude / dt, 0.2f);
                cars[i] = (car, car.position, speed);
                if (speed < 3.2f)
                {
                    continue;
                }
                foreach (var m in men)
                {
                    if (m.Mode == Mode.Dead || m.Mode == Mode.Church || m.Rammed > Time.time)
                    {
                        continue;
                    }
                    var q = car.InverseTransformPoint(m.At + Vector3.up);
                    // wider than the car: its obstacle pushes everybody out of the way before the metal gets there (measured: 2.13 to the side)
                    if (Mathf.Abs(q.x) < 2.35f && Mathf.Abs(q.z) < 4.2f && Mathf.Abs(q.y) < 2.6f)
                    {
                        // thrown away from the car, not under it
                        Aim(m, car.position, 180f);
                        HostHit((byte)m.Id, speed > 8f ? 50 : 2, -1);
                        m.Rammed = Time.time + 1.5f;
                    }
                }
            }
        }

        public void HostHit(byte id, int force, int who)
        {
            var m = id < men.Count ? men[id] : null;
            if (m == null || m.Agent == null || m.Mode == Mode.Dead || m.Mode == Mode.Church)
            {
                return;
            }
            m.Hp -= force;
            bool down = m.Act == Act.Lie || m.Act == Act.Off || m.Act == Act.Blow || (m.Act == Act.Rise && m.HostTime < 2f);
            m.Victim = -1;
            if (m.Hp <= 0)
            {
                Enter(m, Mode.Dead);
                Drop(m, true);
                m.Agent.obstacleAvoidanceType = ObstacleAvoidanceType.NoObstacleAvoidance;
                SetAct(m, down ? Act.DieDown : force >= 3 ? Act.Blow : Act.Die);
                Plugin.Log.LogInfo($"Pueblo: villager {id} is dead ({men.Count(x => x.Mode != Mode.Dead)} left).");
                return;
            }
            if (who >= 0 && who < All.Length)
            {
                // that hurt: now they know where you are, and so does everybody near
                Saw(who);
                if (m.Mode != Mode.Hunt)
                {
                    Alarm(m, who, false);
                    m.Knocked = Time.time + 20f;
                }
                m.Target = who;
                m.Face = (sbyte)who;
            }
            if (down)
            {
                return;
            }
            if (force >= 2)
            {
                if (who >= 0 && who < All.Length)
                {
                    Aim(m, All[who].transform.position, 180f);
                }
                SetAct(m, Act.Blow);
            }
            else if (Time.time > m.NextFlinch && m.Act != Act.Climb)
            {
                m.NextFlinch = Time.time + 2f;
                SetAct(m, m.Hp % 2 == 0 ? Act.Hurt : Act.Hurt2);
            }
        }

        private void HostGrab(byte id, sbyte who)
        {
            var m = id < men.Count ? men[id] : null;
            if (m == null || m.Act != Act.Catch || m.Victim >= 0 || men.Any(o => o.Victim == who))
            {
                return;
            }
            Aim(m, All[who].transform.position, 180f);
            m.Victim = who;
            m.Target = who;
            SetAct(m, Act.Neck);
        }

        private void HostFree(byte id, sbyte who, bool fought)
        {
            var m = id < men.Count ? men[id] : null;
            if (m == null || m.Victim != who)
            {
                return;
            }
            m.Victim = -1;
            if (fought && m.Act == Act.Neck)
            {
                SetAct(m, Act.Off);
            }
            else if (m.Act == Act.Neck)
            {
                After(m);
            }
        }

        public void HostBlast(Vector3 at, float range)
        {
            foreach (var m in men)
            {
                if ((m.At - at).sqrMagnitude < range * range && !Physics.Linecast(at + Vector3.up * 0.4f, m.At + Vector3.up * 1.4f, Walls, QueryTriggerInteraction.Ignore))
                {
                    Aim(m, at, 180f);
                    HostHit((byte)m.Id, 6, -1);
                }
            }
        }

        /// <summary>The arc of a zap gun is on this one (every frame): it falls over and stays on the ground for as long as that lasts.</summary>
        private void HostShock(Man m, int who)
        {
            if (!Net.IsHost || m.Agent == null || m.Mode == Mode.Dead || m.Mode == Mode.Church || m.Act == Act.Climb)
            {
                return;
            }
            m.Victim = -1;
            m.Knocked = Time.time + 5f;
            if (m.Act == Act.Lie)
            {
                m.HostTime = Mathf.Min(m.HostTime, 0.6f);
            }
            else if (m.Act != Act.Blow && m.Act != Act.Off)
            {
                Saw(who);
                m.Target = who;
                SetAct(m, Act.Blow);
            }
        }

        public void HostDazzle(Vector3 at)
        {
            foreach (var m in men)
            {
                if ((m.At - at).sqrMagnitude < 120f && m.Agent != null && m.Mode != Mode.Dead && m.Mode != Mode.Church && !Physics.Linecast(at + Vector3.up * 0.5f, m.At + Vector3.up * 1.9f, Walls, QueryTriggerInteraction.Ignore))
                {
                    m.Victim = -1;
                    m.Calm = 5f;
                    SetAct(m, Act.Blow);
                }
            }
        }

        // ------------------------------------------------------------------ tests

        /// <summary>For tests: every car it knows and how fast it takes it to be.</summary>
        public string CarState => string.Join(" ", cars.Select(c => c.car == null ? "gone" : $"[{c.car.name} {c.speed:0.0} m/s]"));

        public Vector3 BodyAt(int id) => men[Mathf.Clamp(id, 0, men.Count - 1)].Go.transform.position;

        public float BodyYaw(int id) => men[Mathf.Clamp(id, 0, men.Count - 1)].Go.transform.eulerAngles.y;

        public string DebugDo(string what, int id, int who)
        {
            if (day == null || men.Count == 0)
            {
                return "folk: nobody here";
            }
            var m = men[Mathf.Clamp(id, 0, men.Count - 1)];
            switch (what)
            {
                case "off": men.ForEach(o => o.Go.SetActive(id == 0)); enabled = id == 0; break;
                case "plan": return $"folk {day}\n" + string.Join("\n", Enumerable.Range(0, men.Count).Select(i => $"folk {i} {day.Describe(i)}"));
                case "bell": called = true; Call(); break;
                case "out": inUntil = 0f; phase = 2; break;
                case "hit": HostHit((byte)m.Id, 1, who); break;
                case "blow": HostHit((byte)m.Id, 2, who); break;
                case "kill": HostHit((byte)m.Id, 99, who); break;
                case "alarm": Saw(who); Alarm(m, who, true); break;
                case "spot": Spotted(m, who, (All[who].transform.position - m.At).magnitude); break;
                case "dazzle": HostDazzle(m.At); break;
                case "blast": HostBlast(m.At + m.Go.transform.forward * 2f, 5f); break;
                case "temper": m.Who.Temper = (Temper)(who & 3); break;
                case "calm":
                    foreach (var o in men.Where(o => o.Mode == Mode.Hunt || o.Mode == Mode.Search || o.Mode == Mode.Listen || o.Mode == Mode.Stare || o.Mode == Mode.Fetch))
                    {
                        o.WakeFor = -1;
                        Enter(o, Mode.Home);
                        o.Calm = 5f;
                    }
                    break;
            }
            return State;
        }
    }
}

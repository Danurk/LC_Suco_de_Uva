using System.Collections.Generic;
using System.Linq;
using BowserMod.World;
using DunGen;
using GameNetcodeStuff;
using UnityEngine;
using UnityEngine.AI;

namespace BowserMod.Pyre
{
    /// <summary>What the Multitude does, decided by the host alone. It follows the heart and not a person: put it down or hand it on, and the wall turns that way.</summary>
    internal sealed partial class PyMass
    {
        /// <summary>Metres a second, at the start and after a minute and a half. Somebody running with light pockets is quicker, somebody loaded and tired is not.</summary>
        internal static float Slow = 4.0f, Quick = 5.2f;

        private const float Lost = 44f, Again = 14f, SwellBehind = 1.2f;

        private readonly NavMeshPath path = new NavMeshPath();
        private LungProp heart;
        private float tellIn, pathIn, hunted, goneFor, surfaced, restTurn, restFor;
        private bool closing, catchUp;
        private Vector3 swellAt;
        private float swellYaw;

        /// <summary>Host: the heart was taken from its stone.</summary>
        public void HostWake(LungProp taken, bool? shut = null)
        {
            if (state != Is.Asleep)
            {
                return;
            }
            // (every copy knows which one it is)
            heart = taken;
            if (!Net.IsHost)
            {
                return;
            }
            awayFor = 0f;
            closing = shut ?? new System.Random(StartOfRound.Instance.randomMapSeed + 1326).Next(100) < ModConfig.PyreMultitudeDoors.Value;
            PySol.Instance?.HostLeave();
            hunted = goneFor = surfaced = 0f;
            trail.Clear();
            on = 0;
            catchUp = false;
            foreach (var l in leaps)
            {
                // the ground they hang on was baked after the rooms stood
                l.UpdatePositions();
            }
            Plugin.Log.LogInfo($"Multitude: wakes and {(closing ? "shuts the rooms from the bottom up" : "follows the heart")}.");
            if (closing)
            {
                step = 0;
                step0 = Time.time;
                Set(Is.Shut);
                return;
            }
            // out of the wall of the heart's room that is farthest from whoever holds it, and never on a door
            var who = heart != null ? heart.transform.position : hell.HeartAt;
            var b = dungeon.MainPathTiles.Last().Bounds;
            var best = b.center;
            float most = -1f;
            for (int i = 0; i < 24; i++)
            {
                var o = Quaternion.Euler(0f, i * 15f, 0f) * Vector3.forward;
                var c = new Vector3(b.center.x, who.y + 0.5f, b.center.z);
                float d = Free(c + Vector3.up * 1.5f, o, 30f) - 2.5f;
                if (d < 6f || !NavMesh.SamplePosition(c + o * d, out var h, 4f, NavMesh.AllAreas))
                {
                    continue;
                }
                float door = dungeon.MainPathTiles.Last().UsedDoorways.Min(x => (x.transform.position - h.position).magnitude);
                float far = (h.position - who).magnitude - (door < 8f ? 30f : 0f);
                if (far > most)
                {
                    most = far;
                    best = h.position;
                }
            }
            pos = posWas = best;
            yaw = Yaw(who - best, yaw);
            Set(Is.Wake);
        }

        private void Set(Is s)
        {
            Enter(s);
            Tell();
        }

        private static float Yaw(Vector3 d, float otherwise) => d.x * d.x + d.z * d.z > 0.01f ? Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg : otherwise;

        private Vector3 HeartAt => heart.isHeld && heart.playerHeldBy != null ? heart.playerHeldBy.transform.position : heart.transform.position;

        /// <summary>It is out of the building for good: on the ship, outside, sold or gone.</summary>
        private bool HeartGone => heart == null || heart.isInShipRoom || (heart.isHeld && heart.playerHeldBy != null ? !heart.playerHeldBy.isInsideFactory : !heart.isInFactory && !hell.Inside(HeartAt));

        /// <summary>It is where the wall cannot go and people come back from: Bowser's arena, the Backrooms, beyond the walls. The wall waits.</summary>
        private bool HeartAway => heart != null && !HeartGone && !hell.Inside(HeartAt);

        private float awayFor;

        /// <summary>For the music of the place itself: silent only while this one has something to go after.</summary>
        public static bool Loud => Awake && !Instance.HeartAway;

        /// <summary>Whoever comes back from another place into a room that was shut meanwhile would be dead on the spot: they come out at the way in.</summary>
        public static void Open(ref Vector3 to, ref float turned)
        {
            var m = Instance;
            if (m == null || m.state != Is.Shut || !m.hell.Inside(to))
            {
                return;
            }
            var room = m.RoomOf(to);
            if (!m.steps.Take(m.step + 1).Any(s => s.rooms.Contains(room)))
            {
                return;
            }
            var way = DunLayout.Way(room, m.dungeon.MainPathTiles[0]);
            var next = way.FirstOrDefault(t => !m.steps.Take(m.step + 2).Any(s => s.rooms.Contains(t))) ?? m.dungeon.MainPathTiles[0];
            var c = next.Bounds.center;
            if (NavMesh.SamplePosition(new Vector3(c.x, next.transform.position.y + 0.5f, c.z), out var h, 9f, NavMesh.AllAreas))
            {
                Plugin.Log.LogInfo($"Multitude: {room.name} was shut meanwhile, back in {next.name} at {h.position}.");
                to = h.position + Vector3.up * 0.1f;
            }
        }

        private void Think(StartOfRound sor, float dt)
        {
            if (state == Is.Asleep || state == Is.Cold)
            {
                return;
            }
            if (sor.shipIsLeaving || !sor.shipHasLanded)
            {
                Set(Is.Cold);
                return;
            }
            if (state == Is.Cool)
            {
                if (Since > CoolTime)
                {
                    Set(Is.Cold);
                }
                return;
            }
            goneFor = HeartGone ? goneFor + dt : 0f;
            if (goneFor > 1.2f)
            {
                Plugin.Log.LogInfo($"Multitude: the heart has left the building ({(heart == null ? "gone" : heart.isInShipRoom ? "on the ship" : "carried out")}), it cools.");
                netGo = Vector3.zero;
                Set(Is.Cool);
                return;
            }
            bool away = HeartAway;
            if (away != awayFor > 0f)
            {
                Plugin.Log.LogInfo(away ? $"Multitude: the heart is where it cannot go ({HeartAt}), it waits." : "Multitude: the heart is back.");
            }
            awayFor = away ? awayFor + dt : 0f;
            if (!away && state != Is.Shut)
            {
                Track();
            }
            switch (state)
            {
                case Is.Wake:
                    if (Since > WakeTime)
                    {
                        pathIn = 0f;
                        Onto();
                        Set(Is.Hunt);
                    }
                    break;
                case Is.Hunt:
                    if (awayFor > 0.5f)
                    {
                        swellAt = Vector3.zero;
                        catchUp = false;
                        restTurn = 0f;
                        Set(Is.Sink);
                        break;
                    }
                    Hunt(dt);
                    break;
                case Is.Sink:
                    netGo = Vector3.zero;
                    if (Since > SinkTime)
                    {
                        if (away)
                        {
                            swellAt = Vector3.zero;
                        }
                        else if (catchUp && !Behind(out swellAt, out swellYaw))
                        {
                            // they came back, or stand still: it waits for the next chance under the floor
                            swellAt = Vector3.zero;
                        }
                        if (swellAt == Vector3.zero)
                        {
                            Set(Is.Rest);
                        }
                        else
                        {
                            pos = posWas = swellAt;
                            yaw = swellYaw;
                            Set(Is.Swell);
                        }
                    }
                    break;
                case Is.Rest:
                    // it waits under the floor until somebody takes the heart again, and gives them a start
                    restTurn = heart.isHeld && !away ? restTurn + dt : 0f;
                    restFor = restTurn > 0f ? restFor + dt : 0f;
                    if (restTurn > 1.5f)
                    {
                        if (Behind(out swellAt, out swellYaw) || restFor > 9f && FromStone(out swellAt, out swellYaw))
                        {
                            restTurn = restFor = 0f;
                            catchUp = false;
                            pos = posWas = swellAt;
                            yaw = swellYaw;
                            Set(Is.Swell);
                        }
                        else
                        {
                            restTurn = 1.2f;
                        }
                    }
                    break;
                case Is.Swell:
                    // ahead of somebody the rock warns for three seconds; behind them it has no reason to
                    if (Since > (catchUp ? SwellBehind : SwellTime))
                    {
                        catchUp = false;
                        surfaced = hunted;
                        Set(Is.Rise);
                    }
                    break;
                case Is.Rise:
                    if (Since > RiseTime)
                    {
                        pathIn = 0f;
                        Onto();
                        Set(Is.Hunt);
                    }
                    break;
                case Is.Shut:
                    HostShut();
                    break;
            }
            if ((tellIn -= dt) <= 0f)
            {
                Tell();
            }
        }

        // ------------------------------------------------------------------ walking

        private bool Way(Vector3 from, Vector3 to, out float length)
        {
            length = 0f;
            if (!NavMesh.SamplePosition(from, out var a, 5f, NavMesh.AllAreas) || !NavMesh.SamplePosition(to, out var b, 5f, NavMesh.AllAreas) || !NavMesh.CalculatePath(a.position, b.position, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete)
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

        private float gap;

        private void Hunt(float dt)
        {
            hunted += dt;
            var to = HeartAt;
            if ((pathIn -= dt) <= 0f)
            {
                pathIn = 0.35f;
                gap = Ahead();
                if (gap > Lost && hunted > surfaced + 5f && Behind(out swellAt, out swellYaw))
                {
                    // nobody is to be rid of it by running alone
                    Plugin.Log.LogInfo($"Multitude: {gap:0} m behind, comes up nearer on their way at {swellAt}.");
                    catchUp = true;
                    Set(Is.Sink);
                    return;
                }
                Crush();
            }
            if (!heart.isHeld && ((to - pos).magnitude < 2.6f || gap < 0.5f))
            {
                // it has what it came for, and lies down on it (or as near as it gets: in the lava nobody can walk)
                swellAt = Vector3.zero;
                catchUp = false;
                Set(Is.Sink);
                return;
            }
            float pace = Mathf.Lerp(Slow, Quick, hunted / 90f) * Mathf.Clamp(ModConfig.PyreMultitudePace.Value, 0.5f, 1.6f) * (gap > 26f ? 1.3f : gap < 6f ? 0.93f : 1f);
            if (PyMassGate.Blocks(pos, Facing, out var gate))
            {
                // iron holds it for a while
                gate.Lean(dt);
                pace = 0f;
            }
            float left = pace * dt;
            var before = pos;
            while (left > 0f && on < trail.Count)
            {
                var d = trail[on] - pos;
                float l = d.magnitude;
                if (l <= left)
                {
                    pos = trail[on++];
                    left -= l;
                }
                else
                {
                    pos += d / l * left;
                    left = 0f;
                }
            }
            if (left > 0f && Flat(to - pos) < 4f && Mathf.Abs(to.y - pos.y) < 1.6f)
            {
                // the last step, onto them
                pos = Vector3.MoveTowards(pos, new Vector3(to.x, pos.y, to.z), left);
            }
            netGo = (pos - before) / Mathf.Max(dt, 0.001f);
            // it looks a little ahead, or it would jerk at every corner
            var look = on < trail.Count ? trail[on] : to;
            for (int i = on; i < trail.Count && (look - pos).magnitude < 4f; i++)
            {
                look = trail[i];
            }
            // where it is wide it turns slowly, or its ends would sweep through the room
            yaw = Mathf.MoveTowardsAngle(yaw, Yaw(look - pos, yaw), dt * Mathf.Min(75f, 370f / Mathf.Max(Half, 1f)));
        }

        /// <summary>
        /// How far the room goes to both sides of a place: as far as one can walk there, over pillars and gaps, up to the wall. Passages that leave the
        /// room at its sides do not belong to it: whoever stands in one sees it go by.
        /// </summary>
        private void Span(Vector3 where, Quaternion q, out float l, out float r)
        {
            if (NavMesh.SamplePosition(where, out var h, 2.5f, NavMesh.AllAreas) && Mathf.Abs(h.position.y - where.y) < 2f)
            {
                where.y = h.position.y;
            }
            var room = RoomOf(where);
            var b = room != null ? room.Bounds : new Bounds(where, Vector3.one * 60f);
            l = Reach(where, q * Vector3.left, q * Vector3.forward, b);
            r = Reach(where, q * Vector3.right, q * Vector3.forward, b);
        }

        private static float Reach(Vector3 from, Vector3 to, Vector3 along, Bounds b)
        {
            const float Step = 0.8f, Arm = 5.7f;
            float good = 0f, last = 0f, most = 30f;
            Vector3 goodAt = from, lastAt = from;
            for (float d = Step; d < 30f; d += Step)
            {
                var p = from + to * d;
                p.y = lastAt.y;
                if (!b.Contains(p + Vector3.up))
                {
                    most = d;
                    break;
                }
                if (!NavMesh.SamplePosition(p, out var h, 1.7f, NavMesh.AllAreas) || new Vector2(h.position.x - p.x, h.position.z - p.z).sqrMagnitude > 0.35f)
                {
                    continue;
                }
                float gap = d - last;
                if (gap > 7f || gap > 3f && Physics.Linecast(lastAt + Vector3.up * 1.5f, h.position + Vector3.up * 1.5f, Walls, QueryTriggerInteraction.Ignore))
                {
                    // another room behind a wall
                    break;
                }
                last = d;
                lastAt = h.position;
                var eye = h.position + Vector3.up * 1.5f;
                if (d < 3.3f || Free(eye, along, 6f) + Free(eye, -along, 6f) > Arm)
                {
                    good = d;
                    goodAt = h.position;
                }
            }
            if (last - good > 0f && last - good < 2.6f)
            {
                // a niche is not a passage
                good = last;
                goodAt = lastAt;
            }
            float wall = Mathf.Min(Free(goodAt + Vector3.up * 1.5f, to, 9f), Free(goodAt + Vector3.up * 2.4f, to, 9f) + 1f);
            return Mathf.Clamp(last - good > 2.5f ? good + Mathf.Min(wall, 1f) : good + wall, 1.2f, most);
        }

        /// <summary>Would it come up right on somebody, if it came out here?</summary>
        private bool Clear(Vector3 where, float turned)
        {
            var q = Quaternion.Euler(0f, turned, 0f);
            Span(where, q, out float l, out float r);
            foreach (var p in All)
            {
                if (Alive(p))
                {
                    var o = Quaternion.Inverse(q) * (p.transform.position - where);
                    if (o.z > -6.5f && o.z < 7f && o.x > -l - 1.5f && o.x < r + 1.5f && Mathf.Abs(o.y) < 6f)
                    {
                        return false;
                    }
                }
            }
            return true;
        }

        /// <summary>Whatever else walks down here is in its way too.</summary>
        private void Crush()
        {
            foreach (var e in RoundManager.Instance.SpawnedEnemies.ToArray())
            {
                if (e != null && !e.isEnemyDead && !e.isOutside && e.enemyType != null && e.enemyType.canDie && Holds(e.transform.position + Vector3.up))
                {
                    Plugin.Log.LogInfo($"Multitude: walked over {e.enemyType.enemyName}.");
                    e.KillEnemyOnOwnerClient();
                }
            }
        }

        // ------------------------------------------------------------------ coming up elsewhere

        /// <summary>For somebody who does not move at all (or has just come back from another place): on the way from the stone of the heart to them.</summary>
        private bool FromStone(out Vector3 where, out float turned)
        {
            where = Vector3.zero;
            turned = 0f;
            var to = HeartAt;
            var from = hell.HeartAt;
            if (!Way(new Vector3(from.x, dungeon.MainPathTiles.Last().transform.position.y + 1f, from.z), to, out float all) || all < Again)
            {
                return false;
            }
            var c = path.corners;
            float need = all - Again;
            for (int i = 1; i < c.Length; i++)
            {
                float l = (c[i] - c[i - 1]).magnitude;
                if (need > l)
                {
                    need -= l;
                    continue;
                }
                where = Vector3.Lerp(c[i - 1], c[i], need / Mathf.Max(l, 0.01f));
                turned = Yaw(c[i] - c[i - 1], yaw);
                return (where - to).magnitude > 7f && Clear(where, turned);
            }
            return false;
        }

        private Tile RoomOf(Vector3 p)
        {
            Tile best = null;
            float near = 9e9f;
            foreach (var t in dungeon.AllTiles)
            {
                float d = t.Bounds.SqrDistance(p + Vector3.up);
                if (d < near)
                {
                    near = d;
                    best = t;
                }
            }
            return best;
        }

        // ------------------------------------------------------------------ tests

        /// <summary>mass | mass wake [chase|shut] | mass cool | mass swell | mass pace SLOW QUICK | mass step N</summary>
        public string DebugDo(string[] a)
        {
            float F(int i, float d) => a.Length > i ? float.Parse(a[i], System.Globalization.CultureInfo.InvariantCulture) : d;
            if (a.Length > 3 && a[1] == "tape")
            {
                // mass tape SECONDS FILE [in]: what the music really plays
#if !STORE
                PyTape.Start(a.Length > 4 ? opening : tune, F(2, 4f), a[3]);
#endif
            }
            if (a.Length > 1 && Net.IsHost)
            {
                switch (a[1])
                {
                    case "wake":
                        HostWake(heart != null ? heart : FindObjectsOfType<LungProp>().FirstOrDefault(l => hell.Inside(l.transform.position)), a.Length > 2 ? a[2] == "shut" : (bool?)null);
                        break;
                    case "force":
                        force = a.Length > 2 ? a[2] == "shut" : (bool?)null;
                        break;
                    case "again":
                        Set(Is.Asleep);
                        trail.Clear();
                        on = 0;
                        restFor = 0f;
                        SurgeClear();
                        heat = 1f;
                        foreach (var d in doors)
                        {
                            d.shut = 0f;
                            d.rang = d.done = d.joined = false;
                            d.live = 0f;
                            Solid(d, false);
                        }
                        break;
                    case "cool":
                        Set(Is.Cool);
                        break;
                    case "back":
                        if (Behind(out swellAt, out swellYaw))
                        {
                            Set(Is.Sink);
                        }
                        break;
                    case "pace":
                        Slow = F(2, Slow);
                        Quick = F(3, Slow);
                        break;
                    case "door":
                        // mass door [N] [METRES]: in front of the Nth nearest door that can bite, looking at it
                        var gate = doors.Where(d => d.bites && d.step > step).OrderBy(d => (d.at - Me.transform.position).sqrMagnitude).Skip((int)F(2, 0f)).First();
                        PlayerWarp.WarpLocal(gate.at + gate.turn * Vector3.forward * F(3, 5.5f) + Vector3.up * 0.2f, gate.turn.eulerAngles.y + 180f, false, true);
                        break;
                    case "step":
                        step = (int)F(2, step);
                        step0 = Time.time;
                        Tell();
                        break;
                }
            }
            string shut = state == Is.Shut ? $" step {step + 1}/{steps.Count} {Time.time - step0:0.0}s of {(step < steps.Count ? steps[step].time : 0f):0.0} rooms {(step < steps.Count ? string.Join(",", steps[step].rooms.Select(t => t.name.Replace("(Clone)", ""))) : "-")} rate {netGo.x:0.0} live {doors.Count(d => d.live > 0.4f)} biting {doors.Count(d => d.joined)} clock {Clock:0.0} mouths {string.Join(" ", doors.Where(d => d.joined).Take(6).Select(d => $"{doors.IndexOf(d)}:{d.phase}"))} {SurgeDebug()}" : "";
            return MusicDebug() + "\n" + $"mass: {state} away {HeartAway} {Since:0.0}s at {pos.x:0.0} {pos.y:0.0} {pos.z:0.0} yaw {yaw:0} wide {front.l:0.0}+{front.r:0.0} (room {want[0]:0.0}+{want[1]:0.0}, back {want[2]:0.0}+{want[3]:0.0}) high {front.Hi(Aside):0.0} open {open:0.0} grown {grown:0.00} speed {netGo.magnitude:0.0} gap {gap:0.0} hunted {hunted:0} trail {on}/{trail.Count} heart {(heart == null ? "-" : $"{HeartAt.x:0.0} {HeartAt.y:0.0} {HeartAt.z:0.0} held {heart.isHeld}")} drawn {lots.Sum(k => k.count)} me {(Me.isPlayerDead ? "dead" : "alive")}{shut} | {PyMassGate.Report()}";
        }

        private static bool? force;

        /// <summary>Test: which of the two the next one does.</summary>
        public static bool? Force => force;
    }
}

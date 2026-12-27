using UnityEngine;

namespace BowserMod.Vesper
{
    /// <summary>
    /// What one sees of the pale one, worked out on every client from the little the host sends: a point on a surface, which
    /// way the surface faces, where it is heading and what it is doing. Every hand and foot looks for its own hold and keeps
    /// it until the body has moved on, so it walks on floors, walls and ceilings with the same few lines.
    /// </summary>
    internal class PaleBody
    {
        public enum Act : byte { Calm, Watch, Rage, Scream, Carry, Tie, Pain, Dead }

        private class Hold
        {
            public Vector3 at, from, normal = Vector3.up;
            public float step = 1f;
            public bool gripped;
        }

        private const float K = PaleRig.Size;
        private const int Rooms = 1 << 8 | 1 << 0;

        // 0 right hand, 1 left hand, 2 right foot, 3 left foot
        private readonly Hold[] holds = { new Hold(), new Hold(), new Hold(), new Hold() };
        private readonly PaleRig rig;
        private readonly Transform root;
        private readonly System.Action<string, Vector3, float> sound;
        private Vector3 at, up = Vector3.up, ahead = Vector3.forward, vel, last;
        private Vector3 hips, bend;
        private Quaternion body = Quaternion.identity, head = Quaternion.identity;
        private readonly Vector3[] limbAt = new Vector3[4];
        private readonly Quaternion[] limbTurn = new Quaternion[4];
        private float crawl, jaw, tilt, seed, clear = 4f, clearLeft, creak = 4f, speed, dead;
        private bool fresh = true;

        public Vector3 HeadAt => rig["Head"].position;

        public PaleBody(Transform root, System.Action<string, Vector3, float> sound)
        {
            this.root = root;
            this.sound = sound;
            rig = new PaleRig(root);
            seed = Random.value * 50f;
        }

        public void Jump() => fresh = true;

        /// <param name="look">Point its face turns to, or null for straight on.</param>
        public void Step(float dt, Vector3 point, Vector3 normal, Vector3 forward, Act act, Vector3? look)
        {
            if (fresh)
            {
                at = last = point;
                up = normal;
                ahead = forward;
            }
            float soft = 1f - Mathf.Exp(-dt * 11f);
            at = Vector3.Lerp(at, point, soft);
            up = Vector3.Slerp(up, normal, 1f - Mathf.Exp(-dt * (act == Act.Carry ? 18f : 5f))).normalized;
            ahead = Vector3.ProjectOnPlane(Vector3.Slerp(ahead, forward, 1f - Mathf.Exp(-dt * 7f)), up).normalized;
            if (ahead.sqrMagnitude < 0.5f)
            {
                ahead = Vector3.ProjectOnPlane(Vector3.forward + Vector3.right * 0.3f, up).normalized;
            }
            vel = Vector3.Lerp(vel, dt > 1e-5f ? (at - last) / dt : Vector3.zero, 1f - Mathf.Exp(-dt * 9f));
            last = at;
            speed = vel.magnitude;
            dead = act == Act.Dead ? Mathf.MoveTowards(dead, 1f, dt * 0.75f) : 0f;
            bool onFloor = up.y > 0.55f;
            // on all fours along walls and ceilings, and when it runs somebody down
            // (slow in the morning, it walks after them upright: that is worse)
            bool four = !onFloor || act == Act.Rage && speed > (crawl > 0.5f ? 4.2f : 4.7f) || act == Act.Dead;
            crawl = fresh ? four ? 1f : 0f : Mathf.MoveTowards(crawl, four ? 1f : 0f, dt * 3.2f);
            clearLeft -= dt;
            if (clearLeft <= 0f || fresh)
            {
                clearLeft = 0.25f;
                float room = onFloor && Physics.Raycast(at + Vector3.up * 0.4f, Vector3.up, out var roof, 6f, Rooms, QueryTriggerInteraction.Ignore) ? roof.distance + 0.4f : 6f;
                // the lintel ahead counts too: it ducks before it gets there
                if (onFloor && Physics.Raycast(at + ahead * 1.1f + Vector3.up * 0.6f, Vector3.up, out roof, 6f, Rooms, QueryTriggerInteraction.Ignore))
                {
                    room = Mathf.Min(room, roof.distance + 0.6f);
                }
                clear = room;
            }
            var side = Vector3.Cross(up, ahead);
            Pose(dt, act, side, look, onFloor);
            Holds(dt, act, side);
            Write(dt, act, side);
            Creak(dt);
            fresh = false;
        }

        private void Pose(float dt, Act act, Vector3 side, Vector3? look, bool onFloor)
        {
            float t = Time.time + seed, sway = Mathf.Sin(t * 1.1f);
            // upright
            float low = Mathf.Clamp01((3.95f - clear) / 0.85f), hunch = 14f + 34f * low + Mathf.Min(speed * 2.2f, 14f);
            float drop = 0.30f * low;
            float lean = 0f;
            if (act == Act.Watch)
            {
                hunch += 8f;
                lean = 7f * Mathf.Sin(t * 0.55f);
            }
            else if (act == Act.Scream)
            {
                hunch += 16f;
                drop += 0.12f;
            }
            else if (act == Act.Tie)
            {
                // down on its haunches, face to face with whoever sits there
                hunch = 60f;
                drop = 1.10f;
            }
            else if (act == Act.Carry)
            {
                hunch += 12f;
            }
            else if (act == Act.Pain)
            {
                hunch += 30f;
                drop += 0.35f;
            }
            var stand = at + up * (1.36f * K - drop + 0.02f * sway) - ahead * (0.10f + 0.005f * hunch);
            var standTurn = Quaternion.LookRotation(ahead, up) * Quaternion.Euler(6f + hunch * 0.22f, 0f, lean);
            var standBend = new Vector3(hunch, 5f * Mathf.Sin(t * 0.8f), lean * 0.8f);
            // on all fours: belly to the surface
            float gallop = act == Act.Rage && onFloor ? 1f : 0f;
            float high = Mathf.Lerp(0.66f, 0.98f, gallop) + 0.05f * Mathf.Sin(t * (4f + speed));
            var low4 = at + up * high - ahead * 0.35f;
            var fourTurn = Quaternion.LookRotation(-up, ahead) * Quaternion.Euler(-10f * gallop, 0f, 5f * Mathf.Sin(t * 2.1f) * Mathf.Clamp01(speed));
            var fourBend = new Vector3(-16f, 9f * Mathf.Sin(t * 1.7f), 8f * Mathf.Sin(t * 2.3f) * Mathf.Clamp01(speed * 0.6f));
            if (dead > 0f)
            {
                float k = Mathf.SmoothStep(0f, 1f, dead);
                low4 = Vector3.Lerp(low4, at + up * 0.17f, k);
                fourTurn = Quaternion.Slerp(fourTurn, Quaternion.LookRotation(-up, ahead) * Quaternion.Euler(0f, 0f, 14f), k);
                fourBend = Vector3.Lerp(fourBend, new Vector3(4f, 12f, 16f), k);
            }
            float c = Mathf.SmoothStep(0f, 1f, crawl), s = fresh ? 1f : 1f - Mathf.Exp(-dt * 10f);
            hips = Vector3.Lerp(hips, Vector3.Lerp(stand, low4, c), fresh ? 1f : 1f - Mathf.Exp(-dt * 16f));
            body = Quaternion.Slerp(body, Quaternion.Slerp(standTurn, fourTurn, c), s);
            bend = Vector3.Lerp(bend, Vector3.Lerp(standBend, fourBend, c), s);

            // the face
            var from = hips + body * Quaternion.Euler(bend * 0.5f) * Vector3.up * (0.95f * K);
            var dir = look.HasValue ? look.Value - from : ahead * 4f + up * (onFloor ? -0.4f : 1.2f);
            if (dead > 0f)
            {
                dir = ahead + up * 0.1f;
            }
            float wantTilt = act == Act.Watch ? 24f * Mathf.Sin(t * 0.37f) + 12f : act == Act.Scream ? 14f : act == Act.Tie ? 20f * Mathf.Sin(t * 0.6f) : 6f * sway;
            tilt = Mathf.Lerp(tilt, wantTilt, 1f - Mathf.Exp(-dt * 2.2f));
            var chest = body * Quaternion.Euler(bend);
            var face = Quaternion.LookRotation(dir.normalized, up + ahead * 0.02f);
            // a neck turns far, but not all the way round
            face = Quaternion.RotateTowards(Quaternion.LookRotation(Vector3.Slerp(chest * Vector3.forward, chest * Vector3.up, c * 0.75f), Vector3.Slerp(chest * Vector3.up, -(chest * Vector3.forward), c * 0.75f)), face, 105f);
            face *= Quaternion.Euler(act == Act.Scream ? -8f + 2f * Mathf.Sin(t * 23f) : 0f, 0f, tilt);
            head = Quaternion.Slerp(head, face, fresh ? 1f : 1f - Mathf.Exp(-dt * 6f));
            float open = act == Act.Scream ? 1f : act == Act.Dead ? 0.55f * dead : act == Act.Pain ? 0.8f : act == Act.Rage ? 0.35f : 0.02f + 0.03f * Mathf.Max(0f, sway);
            jaw = Mathf.MoveTowards(jaw, open, dt * (open > jaw ? 5f : 1.6f));
        }

        private void Holds(float dt, Act act, Vector3 side)
        {
            bool four = crawl > 0.5f;
            var lead = Vector3.ClampMagnitude(vel, 7f) * 0.13f;
            float stride = four ? 0.62f + speed * 0.035f : 0.42f + speed * 0.05f;
            float time = Mathf.Lerp(0.30f, 0.13f, Mathf.Clamp01(speed / 8f));
            for (int i = 0; i < 4; i++)
            {
                var h = holds[i];
                bool hand = i < 2;
                float e = (i & 1) == 0 ? 1f : -1f;
                bool grips = four || !hand;
                if (!grips)
                {
                    h.gripped = false;
                    h.step = 1f;
                    continue;
                }
                var home = four ? hand ? at + ahead * 0.95f + side * (e * 0.78f) : at - ahead * 0.72f + side * (e * 0.72f)
                                : at + side * (e * (act == Act.Tie || act == Act.Scream ? 0.24f : 0.15f)) + ahead * (act == Act.Tie ? e * 0.35f : 0f);
                bool start = fresh || !h.gripped;
                // two and two: one hand and the foot across from it
                var other = holds[four ? hand ? 1 - i : 5 - i : 5 - i];
                float far = Vector3.ProjectOnPlane(home - h.at, up).magnitude;
                if (start || h.step >= 1f && (far > stride && (other.step >= 0.7f || far > stride * 1.9f) || Vector3.Dot(h.normal, up) < 0.35f && far > 0.25f))
                {
                    h.from = start ? home : h.at;
                    Find(home + lead, four ? 1.25f : 0.9f, out h.at, out h.normal);
                    h.step = start ? 1f : 0f;
                    h.gripped = true;
                }
                if (h.step < 1f)
                {
                    h.step += dt / time;
                    if (h.step >= 1f && act != Act.Dead)
                    {
                        float v = Mathf.Clamp01(0.25f + speed * 0.11f);
                        sound(hand || four ? "palm" : "foot", h.at, v);
                    }
                }
            }
        }

        /// <summary>The surface under a limb; without one the plane the body is on.</summary>
        private void Find(Vector3 home, float above, out Vector3 at_, out Vector3 normal)
        {
            // edges: a little closer to the body if the first try finds nothing
            for (int i = 0; i < 3; i++)
            {
                var p = Vector3.Lerp(home, at, i * 0.35f);
                if (Physics.Raycast(p + up * above, -up, out var hit, above + 0.75f, Rooms, QueryTriggerInteraction.Ignore) && Vector3.Dot(hit.normal, up) > 0.2f)
                {
                    at_ = hit.point;
                    normal = hit.normal;
                    return;
                }
            }
            at_ = home;
            normal = up;
        }

        private void Write(float dt, Act act, Vector3 side)
        {
            bool four = crawl > 0.5f;
            var chest = body * Quaternion.Euler(bend);
            rig.hips = hips;
            rig.body = body;
            rig.bend = bend;
            rig.head = head;
            rig.jaw = jaw;
            float t = Time.time + seed;
            for (int i = 0; i < 4; i++)
            {
                var h = holds[i];
                bool hand = i < 2;
                int s = i & 1;
                float e = s == 0 ? 1f : -1f;
                var limb = hand ? rig.hand[s] : rig.foot[s];
                Vector3 to;
                Quaternion turn;
                float curl = 0.06f, spread = 1f;
                if (h.gripped)
                {
                    float k = Mathf.Clamp01(h.step), arc = Mathf.Sin(k * Mathf.PI);
                    to = Vector3.Lerp(h.from, h.at, Mathf.SmoothStep(0f, 1f, k)) + up * (arc * (four ? 0.26f : 0.13f + speed * 0.02f));
                    if (hand)
                    {
                        to += h.normal * 0.035f;
                        turn = Look(ahead + side * (e * 0.35f), h.normal);
                        limb.pole = side * (e * 0.85f) + up - ahead * 0.45f;
                        curl = 0.05f + 0.35f * arc;
                    }
                    else
                    {
                        to += h.normal * (0.085f * K);
                        turn = Look(four ? side * (e * 0.8f) - ahead * 0.1f : ahead + side * (e * 0.16f), h.normal);
                        limb.pole = four ? side * e + up * 0.9f + ahead * 0.5f : ahead + side * (e * 0.12f);
                    }
                }
                else
                {
                    // free hands
                    float swing = Mathf.Sin(Phase(1 - s)) * Mathf.Clamp01(speed * 0.35f);
                    to = at + up * (0.98f * K) + side * (e * 0.40f) + ahead * (0.22f + 0.28f * swing);
                    turn = Look(-up + ahead * (0.15f + 0.2f * swing), side * e + ahead * 0.3f);
                    limb.pole = -ahead + side * (e * 0.45f);
                    curl = 0.24f;
                    spread = 0f;
                    var shoulder = hips + chest * new Vector3(e * 0.215f, 0.73f, 0f) * K;
                    if (act == Act.Scream)
                    {
                        to = shoulder + ahead * 0.75f + side * (e * 0.72f) + up * (0.05f + 0.04f * Mathf.Sin(t * 21f + i));
                        turn = Look(ahead * 0.6f + up * 0.6f - side * (e * 0.3f), up * 0.7f - ahead * 0.6f);
                        limb.pole = side * e - up * 0.8f;
                        curl = 0.45f;
                        spread = 1f;
                    }
                    else if (act == Act.Tie)
                    {
                        to = wristsAt + side * (e * 0.13f) + up * (0.05f * Mathf.Sin(t * 3.1f + i * 2f)) + ahead * (0.05f * Mathf.Cos(t * 2.7f + i * 2f)) - ahead * 0.22f;
                        turn = Look(ahead - side * (e * 0.35f), up + side * (e * 0.4f));
                        limb.pole = side * (e * 0.7f) - up * 0.6f;
                        curl = 0.42f + 0.18f * Mathf.Sin(t * 4f + i);
                    }
                    else if (act == Act.Carry && eyes.HasValue)
                    {
                        if (s == 1)
                        {
                            // over the face, from behind
                            var f = eyesTurn * Vector3.forward;
                            to = eyes.Value + f * 0.17f - eyesTurn * Vector3.right * 0.21f - eyesTurn * Vector3.up * 0.12f;
                            turn = Quaternion.LookRotation(eyesTurn * new Vector3(0.80f, 0.58f, 0.02f), f);
                            curl = 0.13f;
                            spread = 0.3f;
                        }
                        else
                        {
                            to = eyes.Value - up * 0.85f + ahead * 0.10f + side * (e * 0.30f);
                            turn = Look(ahead * 0.6f - side * (e * 0.8f), side * (e * 0.6f) + ahead * 0.5f);
                            curl = 0.4f;
                        }
                        limb.pole = side * e - up * 0.5f;
                    }
                    else if (WallBeside(shoulder, side * e, s, out var wall, out var wn))
                    {
                        // it feels its way along the wall
                        to = wall + wn * 0.03f;
                        turn = Look(ahead + up * 0.9f, wn);
                        limb.pole = -ahead + up * 0.4f;
                        curl = 0.08f;
                        spread = 1f;
                    }
                    else if (act == Act.Pain)
                    {
                        to = shoulder + ahead * 0.35f - side * (e * 0.12f) - up * 0.2f;
                        curl = 0.7f;
                    }
                }
                bool held_ = act == Act.Carry && !h.gripped;
                float f1 = fresh || held_ ? 1f : 1f - Mathf.Exp(-dt * (h.gripped ? 34f : 9f));
                limbAt[i] = Vector3.Lerp(limbAt[i], to, f1);
                limbTurn[i] = fresh ? turn : Quaternion.Slerp(limbTurn[i], turn, held_ ? 1f : 1f - Mathf.Exp(-dt * 13f));
                limb.at = limbAt[i];
                limb.turn = limbTurn[i];
                float slow = fresh ? 1f : 1f - Mathf.Exp(-dt * 8f);
                limb.curl = Mathf.Lerp(limb.curl, curl, slow);
                limb.thumb = Mathf.Lerp(limb.thumb, curl * 0.7f, slow);
                limb.spread = Mathf.Lerp(limb.spread, spread, slow);
            }
            root.position = at;
            rig.Solve();
        }

        /// <summary>For Tie and Carry; set before Step.</summary>
        public Vector3 wristsAt;
        public Vector3? eyes;
        public Quaternion eyesTurn = Quaternion.identity;

        private float Phase(int foot)
        {
            var h = holds[2 + foot];
            return h.step < 1f ? h.step * Mathf.PI : 0f;
        }

        private readonly Vector3[] wallAt = new Vector3[2], wallNormal = new Vector3[2];
        private readonly float[] wallLeft = new float[2];

        private bool WallBeside(Vector3 shoulder, Vector3 dir, int s, out Vector3 p, out Vector3 n)
        {
            p = wallAt[s];
            n = wallNormal[s];
            bool has = wallLeft[s] > 0f && (p - shoulder).sqrMagnitude < 1.25f * 1.25f && Vector3.Dot(p - shoulder, ahead) > -0.35f;
            wallLeft[s] -= Time.deltaTime;
            if (!has && Physics.Raycast(shoulder - up * 0.15f, (dir + ahead * 0.65f).normalized, out var hit, 1.15f, Rooms, QueryTriggerInteraction.Ignore) && Mathf.Abs(hit.normal.y) < 0.2f)
            {
                p = wallAt[s] = hit.point;
                n = wallNormal[s] = hit.normal;
                wallLeft[s] = 6f;
                sound("palm", p, 0.3f);
                return true;
            }
            return has;
        }

        private static Quaternion Look(Vector3 forward, Vector3 up)
        {
            forward = Vector3.ProjectOnPlane(forward, up);
            return Quaternion.LookRotation(forward.sqrMagnitude > 1e-4f ? forward : Vector3.Cross(up, Vector3.right), up);
        }

        private void Creak(float dt)
        {
            creak -= dt * (0.4f + Mathf.Min(speed, 3f) * 0.5f);
            if (creak <= 0f)
            {
                creak = Random.Range(3.5f, 9f);
                if (dead <= 0f)
                {
                    sound("joints", hips, 0.55f);
                }
            }
        }
    }
}

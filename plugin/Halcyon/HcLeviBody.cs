using System.Collections.Generic;
using UnityEngine;

namespace BowserMod.Halcyon
{
    /// <summary>
    /// Cabeça que anda e um rastro: cada osso fica onde a cabeça passou um metro antes. O que ainda não saiu da toca
    /// (ou já entrou) encolhe dentro dela.
    /// </summary>
    internal class HcLeviBody
    {
        private const float Gap = 1f, Grain = 0.2f;

        private readonly Transform root;
        private readonly Transform[] bones;
        private readonly Transform[] eyes;
        private readonly Vector3 from, to;
        private readonly List<Vector3> trail = new List<Vector3>();
        private Vector3[] path;
        private float[] cum;
        private float along, wave, orbit;
        private bool ending;
        private Transform prey;
        private float lunge;

        public float Pace;
        public Vector3 Head { get; private set; }
        public Vector3 Forward { get; private set; } = Vector3.forward;
        public bool Awake { get; private set; }

        /// <summary>Saindo da toca para caçar: primeiro o túnel, depois a pessoa.</summary>
        public bool Leaving;

        /// <summary>A cabeça já está dentro da toca.</summary>
        public bool Hidden => !Awake || ending;

        public HcLeviBody(Transform root, Vector3 from, Vector3 to)
        {
            this.root = root;
            this.from = from;
            this.to = to;
            var l = new List<Transform>();
            for (var b = root.Find("B0"); b != null; b = root.Find("B" + l.Count))
            {
                l.Add(b);
            }
            bones = l.ToArray();
            eyes = new[] { bones[0].Find("EyeL"), bones[0].Find("EyeR") };
            Head = from;
        }

        public Vector3 Middle => trail.Count > 40 ? trail[trail.Count - 40] : Head;

        public Vector3 Mouth => Head - Forward * 0.9f - Vector3.up * 0.4f;

        /// <summary>Metros de caminho que ainda faltam (contando o corpo todo passar).</summary>
        public float Left => path == null ? 0f : cum[cum.Length - 1] - along + bones.Length * Gap;

        public bool Passed(Vector3 point)
        {
            int i = path == null ? -1 : System.Array.IndexOf(path, point);
            return i >= 0 && along > cum[i] + 0.1f;
        }

        public void Wake(Vector3 at)
        {
            Head = at;
            trail.Clear();
            trail.Add(at);
            path = null;
            ending = false;
            Awake = true;
            root.gameObject.SetActive(true);
        }

        public void Follow(Vector3[] points, float pace, bool fresh)
        {
            if (fresh || !Awake)
            {
                Wake(points[0]);
            }
            path = points;
            cum = new float[points.Length];
            for (int i = 1; i < points.Length; i++)
            {
                cum[i] = cum[i - 1] + (points[i] - points[i - 1]).magnitude;
            }
            along = 0f;
            ending = false;
            Leaving = false;
            prey = null;
            homeward = null;
            Pace = pace;
        }

        /// <summary>Back to the den, from wherever it is.</summary>
        public void Return(Vector3[] home, float pace, float dt)
        {
            path = null;
            ending = false;
            Leaving = false;
            prey = null;
            Pace = pace;
            homeward = home;
            homeFor = 0f;
        }

        public void Lunge(Transform p)
        {
            prey = p;
            lunge = 1.1f;
        }

        /// <summary>Em volta de um ponto, com curvas largas: nada desse tamanho vira no lugar.</summary>
        public void Circle(Vector3 center, float radius, float pace, float top, Vector3 middle, float dt)
        {
            if (Leaving)
            {
                return;
            }
            homeward = null;
            ceiling = top;
            path = null;
            ending = false;
            Pace = pace;
            if (lunge > 0f && prey != null)
            {
                lunge -= dt;
                center = prey.position;
                if (Physics.Linecast(Head, center, Stone, QueryTriggerInteraction.Ignore))
                {
                    // a pillar in between: round it, still fast
                    Swim(center, 12f, 260f, dt);
                    return;
                }
                Turn(center - Head, 260f, dt);
                Advance(Mathf.Min(15f * dt, Mathf.Max(0.02f, (center - Mouth).magnitude * 0.5f)));
                return;
            }
            var flat = Head - center;
            orbit = Mathf.Atan2(flat.z, flat.x) + 0.75f;
            var goal = center + new Vector3(Mathf.Cos(orbit), 0.22f * Mathf.Sin(orbit * 1.7f), Mathf.Sin(orbit)) * radius;
            // não encosta na parede do poço nem põe as costas para fora d'água
            var side = new Vector2(goal.x - middle.x, goal.z - middle.z);
            side = Vector2.ClampMagnitude(side, 15.5f);
            goal = new Vector3(middle.x + side.x, Mathf.Min(goal.y, top), middle.z + side.y);
            Swim(goal, pace, 75f, dt);
        }

        // ---------------------------------------------------------------- stone

        private const int Stone = 1 << 8;
        private const float Girth = 1.65f, Look = 7.5f;
        private static readonly Collider[] close = new Collider[8];

        private Vector3[] homeward;
        private float homeFor, wayAge, ceiling = float.MaxValue;
        private Vector3 way = Vector3.forward;

        /// <summary>How far the body fits in this direction, up to a distance.</summary>
        private float Room(Vector3 dir, float far) =>
            Physics.SphereCast(Head, Girth, dir, out var hit, far, Stone, QueryTriggerInteraction.Ignore) ? hit.distance : far;

        /// <summary>One step towards a point, round whatever stands in the way. The rest of the body passes where the head has passed.</summary>
        private void Swim(Vector3 goal, float pace, float degrees, float dt)
        {
            var want = goal - Head;
            float far = want.magnitude;
            if (far < 0.05f)
            {
                return;
            }
            want /= far;
            wayAge -= dt;
            if (wayAge <= 0f)
            {
                wayAge = 0.06f;
                float look = Mathf.Clamp(far, 2.5f, Look), least = float.MaxValue;
                var side = Vector3.Cross(want, Mathf.Abs(want.y) > 0.9f ? Vector3.right : Vector3.up).normalized;
                for (int ring = 0; ring < 8; ring++)
                {
                    for (int k = 0; k < (ring == 0 ? 1 : 10); k++)
                    {
                        var dir = Quaternion.AngleAxis(k * 36f, want) * Quaternion.AngleAxis(ring * 22f, side) * want;
                        if (Head.y + dir.y * look > ceiling + 0.3f && dir.y > 0f)
                        {
                            continue;
                        }
                        float cost = ring * 22f + 0.55f * Vector3.Angle(Forward, dir);
                        if (cost < least)
                        {
                            cost += (1f - Room(dir, look) / look) * 260f;
                        }
                        if (cost < least)
                        {
                            least = cost;
                            way = dir;
                        }
                    }
                }
            }
            // the closer the stone ahead, the slower it goes and the tighter it turns
            float tight = 1f - Room(Forward, 5.5f) / 5.5f;
            Turn(way, Mathf.Lerp(degrees, Mathf.Max(degrees, 230f), tight), dt);
            var at = Head + Forward * pace * Mathf.Lerp(1f, 0.35f, tight) * dt;
            int n = Physics.OverlapSphereNonAlloc(at, Girth, close, Stone, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                if (close[i] is MeshCollider m && !m.convex)
                {
                    continue;
                }
                var off = at - close[i].ClosestPoint(at);
                float d = off.magnitude;
                if (d > 0.01f && d < Girth)
                {
                    at += off / d * Mathf.Min(Girth - d, 5f * dt);
                }
            }
            Push(at);
        }

        /// <summary>Is any part of it against this point?</summary>
        public bool Touches(Vector3 at, float reach)
        {
            foreach (var b in bones)
            {
                if (b.localScale.x > 0.9f && (b.position - at).sqrMagnitude < reach * reach)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Right in front of its eyes, with no stone in between.</summary>
        public bool Sees(Vector3 at, float range)
        {
            var to = at - Head;
            return to.magnitude < range && Vector3.Dot(to.normalized, Forward) > 0.6f && !Physics.Linecast(Head, at, Stone, QueryTriggerInteraction.Ignore);
        }

        /// <summary>What a scan finds.</summary>
        public Transform Skull => bones[0];

        private void Turn(Vector3 to, float degrees, float dt)
        {
            if (to.sqrMagnitude > 0.01f)
            {
                Forward = Vector3.RotateTowards(Forward, to.normalized, degrees * Mathf.Deg2Rad * dt, 0f).normalized;
            }
        }

        private void Advance(float meters)
        {
            Push(Head + Forward * meters);
        }

        private void Push(Vector3 at)
        {
            var step = at - Head;
            if (step.sqrMagnitude > 1e-8f)
            {
                Forward = Vector3.Slerp(Forward, step.normalized, 0.35f);
            }
            Head = at;
            if ((trail[trail.Count - 1] - at).sqrMagnitude >= Grain * Grain)
            {
                trail.Add(at);
            }
            int most = (int)(bones.Length * Gap / Grain) + 30;
            if (trail.Count > most + 60)
            {
                trail.RemoveRange(0, trail.Count - most);
            }
        }

        private Vector3 OnPath(float s)
        {
            int i = 1;
            while (i < path.Length - 1 && cum[i] < s)
            {
                i++;
            }
            float t = Mathf.Clamp01((s - cum[i - 1]) / Mathf.Max(0.001f, cum[i] - cum[i - 1]));
            Vector3 a = path[Mathf.Max(i - 2, 0)], b = path[i - 1], c = path[i], d = path[Mathf.Min(i + 1, path.Length - 1)];
            return 0.5f * (2f * b + (c - a) * t + (2f * a - 5f * b + 4f * c - d) * t * t + (3f * b - a - 3f * c + d) * t * t * t);
        }

        private float inside;

        public void Step(float dt, Vector3? look)
        {
            if (!Awake)
            {
                return;
            }
            if (homeward != null)
            {
                homeFor += dt;
                Swim(homeward[0], Pace, 75f + 14f * homeFor, dt);
                if ((Head - homeward[0]).magnitude < 2.6f || homeFor > 20f)
                {
                    var l = new List<Vector3> { Head };
                    l.AddRange(homeward);
                    Follow(l.ToArray(), Pace, false);
                }
            }
            else if (path != null && !ending)
            {
                along += Pace * dt;
                float end = cum[cum.Length - 1];
                Push(OnPath(Mathf.Min(along, end)));
                if (along >= end && Leaving)
                {
                    Leaving = false;
                    path = null;
                }
                else if (along >= end)
                {
                    ending = true;
                    inside = 0f;
                }
            }
            else if (ending)
            {
                // a cabeça já entrou: o resto do corpo vem atrás
                inside += Pace * dt;
                along += Pace * dt;
                if (inside > bones.Length * Gap)
                {
                    Awake = false;
                    path = null;
                    root.gameObject.SetActive(false);
                    return;
                }
            }
            Pose(dt, look);
        }

        private void Pose(float dt, Vector3? look)
        {
            wave += dt * (0.9f + Pace * 0.28f);
            int k = trail.Count - 1;
            var at = Head;
            float done = 0f;
            var dir = Forward;
            for (int i = 0; i < bones.Length; i++)
            {
                float want = i * Gap - (ending ? inside : 0f);
                bool gone = want < 0f;
                var here = to;
                while (!gone)
                {
                    if (k < 0)
                    {
                        here = from;
                        gone = true;
                        break;
                    }
                    float l = (trail[k] - at).magnitude;
                    if (done + l >= want)
                    {
                        here = l > 1e-5f ? Vector3.Lerp(at, trail[k], (want - done) / l) : at;
                        break;
                    }
                    done += l;
                    at = trail[k--];
                }
                var b = bones[i];
                if (gone)
                {
                    b.position = here;
                    b.localScale = Vector3.one * 0.01f;
                    continue;
                }
                var before = i == 0 ? here + dir : bones[i - 1].position;
                var toward = i == 0 ? dir : before - here;
                if (toward.sqrMagnitude > 1e-6f)
                {
                    dir = toward.normalized;
                }
                var turn = Quaternion.LookRotation(dir, Vector3.up);
                float sway = Mathf.Sin(wave * 1.7f - i * 0.42f) * 0.34f * Mathf.Clamp01((i - 2) / 8f);
                b.SetPositionAndRotation(here + turn * new Vector3(sway, 0f, 0f), turn);
                b.localScale = Vector3.one * Mathf.Clamp01(Mathf.Min((here - from).magnitude, (here - to).magnitude) / 0.8f + 0.01f);
            }
            for (int e = 0; e < 2; e++)
            {
                var rest = e == 0 ? -bones[0].right : bones[0].right;
                var aim = rest;
                if (look.HasValue)
                {
                    aim = Vector3.RotateTowards(rest, (look.Value - eyes[e].position).normalized, 0.75f, 0f);
                }
                var turned = Quaternion.FromToRotation(rest, aim) * bones[0].rotation;
                eyes[e].rotation = Quaternion.Slerp(eyes[e].rotation, turned, dt * 3f);
            }
        }
    }
}

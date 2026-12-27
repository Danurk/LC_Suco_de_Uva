using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace BowserMod.Pyre
{
    /// <summary>
    /// The way the heart was carried, step by step. The wall walks this way and no other: it always comes from behind, however the passages cross.
    /// (The shortest way to the heart may lead round a ring and meet the bearer from the front.) Host only.
    /// </summary>
    internal sealed partial class PyMass
    {
        private const float Stride = 1.5f;

        private readonly List<Vector3> trail = new List<Vector3>();
        private readonly NavMeshPath joint = new NavMeshPath();

        /// <summary>The next place of the trail the wall walks to.</summary>
        private int on;

        /// <summary>Host, all the time while it is awake: where is the heart now?</summary>
        private void Track()
        {
            if (!NavMesh.SamplePosition(HeartAt, out var h, 2.2f, NavMesh.AllAreas))
            {
                // in the air, or down in the lava: the way goes on where they stand again
                return;
            }
            var at = h.position;
            if (trail.Count == 0)
            {
                trail.Add(at);
                return;
            }
            var last = trail[trail.Count - 1];
            float d = (at - last).magnitude;
            if (d < Stride)
            {
                return;
            }
            if (d > 4f && NavMesh.Raycast(last, at, out _, NavMesh.AllAreas))
            {
                // a fall, a throw, or another place altogether
                if (!Joined(last, at, 45f))
                {
                    trail.Clear();
                    on = 0;
                    trail.Add(at);
                    return;
                }
                for (int i = 1; i < joint.corners.Length; i++)
                {
                    trail.Add(joint.corners[i]);
                }
                return;
            }
            // back at a place it has not come to yet: whatever lies between was a detour
            for (int i = on; i < trail.Count - 4; i++)
            {
                if (Mathf.Abs(trail[i].y - at.y) < 1.2f && (trail[i] - at).sqrMagnitude < 4f && !NavMesh.Raycast(trail[i], at, out _, NavMesh.AllAreas))
                {
                    trail.RemoveRange(i + 1, trail.Count - i - 1);
                    break;
                }
            }
            trail.Add(at);
            if (on > 60)
            {
                trail.RemoveRange(0, on - 20);
                on = 20;
            }
        }

        private bool Joined(Vector3 a, Vector3 b, float most)
        {
            if (!NavMesh.CalculatePath(a, b, NavMesh.AllAreas, joint) || joint.status != NavMeshPathStatus.PathComplete)
            {
                return false;
            }
            float l = 0f;
            for (int i = 1; i < joint.corners.Length; i++)
            {
                l += (joint.corners[i] - joint.corners[i - 1]).magnitude;
            }
            return l < most;
        }

        /// <summary>It stands somewhere new (just woken, or come up again): from here onto the trail.</summary>
        private void Onto()
        {
            if (trail.Count == 0)
            {
                Track();
            }
            on = 0;
            float best = 9e9f;
            for (int i = 0; i < trail.Count; i++)
            {
                float d = (trail[i] - pos).sqrMagnitude;
                if (d <= best)
                {
                    best = d;
                    on = i;
                }
            }
            if (best > 9f && NavMesh.SamplePosition(pos, out var h, 5f, NavMesh.AllAreas) && Joined(h.position, trail[on], 400f))
            {
                // to the nearest place they came by, and from there after them
                trail.RemoveRange(0, on);
                trail.InsertRange(0, joint.corners);
                on = 0;
            }
        }

        /// <summary>Metres of the way still before it. Straight on where the way is open, so that it does not copy every sidestep.</summary>
        private float Ahead()
        {
            if (trail.Count == 0)
            {
                return 0f;
            }
            on = Mathf.Min(on, trail.Count - 1);
            if (NavMesh.SamplePosition(pos, out var h, 2f, NavMesh.AllAreas))
            {
                for (int k = Mathf.Min(on + 7, trail.Count - 1); k > on; k--)
                {
                    if ((trail[k] - pos).sqrMagnitude < 100f && Mathf.Abs(trail[k].y - pos.y) < 2f && !NavMesh.Raycast(h.position, trail[k], out _, NavMesh.AllAreas))
                    {
                        on = k;
                        break;
                    }
                }
            }
            float l = (trail[on] - pos).magnitude;
            for (int i = on + 1; i < trail.Count; i++)
            {
                l += (trail[i] - trail[i - 1]).magnitude;
            }
            return l;
        }

        /// <summary>On the way they came, a good piece behind them and where nobody stands. False while that way is still too short.</summary>
        private bool Behind(out Vector3 where, out float turned)
        {
            where = Vector3.zero;
            turned = 0f;
            float l = 0f;
            for (int i = trail.Count - 1; i > 0; i--)
            {
                var d = trail[i] - trail[i - 1];
                l += d.magnitude;
                if (l < Again || Flat(trail[i - 1] - HeartAt) < 9f)
                {
                    continue;
                }
                if (l > Again + 16f)
                {
                    return false;
                }
                where = trail[i - 1];
                turned = Yaw(trail[Mathf.Min(i + 1, trail.Count - 1)] - where, yaw);
                if (Clear(where, turned))
                {
                    return true;
                }
            }
            return false;
        }

        private static float Flat(Vector3 d) => new Vector2(d.x, d.z).magnitude;
    }
}

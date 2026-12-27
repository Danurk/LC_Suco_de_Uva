using System.Collections.Generic;
using UnityEngine;

namespace BowserMod.Vesper
{
    /// <summary>
    /// The skeleton of the pale one and the solver that poses it. No animation clips: hands and feet are told where to hold on,
    /// on any surface, and the limbs follow. Shared with the Unity project, where the body is sculpted around the same joints.
    /// At rest (arms spread) every bone has no rotation of its own.
    /// </summary>
    public class PaleRig
    {
        /// <summary>The skeleton is written down for 2.65 m; it stands this much taller, a head above any door.</summary>
        public const float Size = 1.28f;

        /// <summary>From the shoulder down the arm at rest, and across it towards the body (the side of the thumb).</summary>
        public static readonly Vector3 Along = new Vector3(0.62f, -0.7846f, 0f), Inner = new Vector3(-0.7846f, -0.62f, 0f);

        private static readonly (string name, string parent, Vector3 at)[] Middle =
        {
            ("Hips", null, new Vector3(0f, 1.40f, 0f)), ("Spine", "Hips", new Vector3(0f, 1.60f, 0.005f)), ("Chest", "Spine", new Vector3(0f, 1.84f, 0f)),
            ("Neck", "Chest", new Vector3(0f, 2.20f, -0.015f)), ("Head", "Neck", new Vector3(0f, 2.36f, 0f)), ("Jaw", "Head", new Vector3(0f, 2.455f, 0.015f)),
        };

        /// <summary>Joints in rest, right side (x positive) for the ones that exist twice.</summary>
        public static IEnumerable<(string name, string parent, Vector3 at)> Joints()
        {
            foreach (var m in Middle)
            {
                yield return m;
            }
            foreach (string s in new[] { "R", "L" })
            {
                Vector3 M(Vector3 v) => s == "R" ? v : new Vector3(-v.x, v.y, v.z);
                var arm = new Vector3(0.215f, 2.13f, -0.015f);
                yield return ("Clav" + s, "Chest", M(new Vector3(0.04f, 2.14f, 0.01f)));
                yield return ("Arm" + s, "Clav" + s, M(arm));
                yield return ("Fore" + s, "Arm" + s, M(arm + Along * 0.66f + Vector3.back * 0.01f));
                yield return ("Hand" + s, "Fore" + s, M(arm + Along * 1.30f));
                for (int f = 0; f < 5; f++)
                {
                    Finger(f, out var a, out var b, out _);
                    yield return ("F" + f + "A" + s, "Hand" + s, M(a));
                    yield return ("F" + f + "B" + s, "F" + f + "A" + s, M(b));
                }
                yield return ("Thigh" + s, "Hips", M(new Vector3(0.105f, 1.36f, 0f)));
                yield return ("Shin" + s, "Thigh" + s, M(new Vector3(0.125f, 0.73f, 0.02f)));
                yield return ("Foot" + s, "Shin" + s, M(new Vector3(0.13f, 0.085f, -0.015f)));
            }
        }

        /// <summary>The joints of a finger of the right hand at rest. 0 is the thumb.</summary>
        public static void Finger(int f, out Vector3 a, out Vector3 b, out Vector3 tip)
        {
            var wrist = new Vector3(0.215f, 2.13f, -0.015f) + Along * 1.30f;
            float across = new[] { 0.034f, 0.034f, 0.011f, -0.012f, -0.034f }[f], one = new[] { 0.085f, 0.135f, 0.150f, 0.140f, 0.110f }[f], two = new[] { 0.080f, 0.120f, 0.135f, 0.125f, 0.100f }[f];
            var dir = f == 0 ? (Along * 0.72f + Inner * 0.69f).normalized : (Along + Inner * (across * 7.5f)).normalized;
            a = wrist + Along * (f == 0 ? 0.035f : 0.125f) + Inner * across;
            b = a + dir * one;
            tip = b + dir * two;
        }

        public class Limb
        {
            /// <summary>Wrist or ankle.</summary>
            public Vector3 at;

            /// <summary>Hand: z along the fingers, y out of the back of the hand. Foot: z to the toes, y away from the sole.</summary>
            public Quaternion turn = Quaternion.identity;

            /// <summary>Which way the elbow or knee points.</summary>
            public Vector3 pole = Vector3.back;

            /// <summary>0 = fingers straight, 1 = fist.</summary>
            public float curl = 0.25f, thumb = 0.2f, spread;
        }

        public Vector3 hips;

        /// <summary>y: along the spine to the head, z: out of the belly.</summary>
        public Quaternion body = Quaternion.identity;

        /// <summary>Bend of the back in degrees, spread over it (x forward, y twist, z sideways).</summary>
        public Vector3 bend;
        public Quaternion head = Quaternion.identity;
        public float jaw;

        /// <summary>0 = right, 1 = left.</summary>
        public readonly Limb[] hand = { new Limb(), new Limb() }, foot = { new Limb { pole = Vector3.forward }, new Limb { pole = Vector3.forward } };

        private readonly Dictionary<string, Transform> bone = new Dictionary<string, Transform>();
        private readonly Dictionary<string, Vector3> rest = new Dictionary<string, Vector3>();

        public PaleRig(Transform root)
        {
            foreach (var j in Joints())
            {
                rest[j.name] = j.at;
            }
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                if (rest.ContainsKey(t.name))
                {
                    bone[t.name] = t;
                }
            }
        }

        public Transform this[string name] => bone[name];

        /// <summary>How far a hand or foot reaches from its shoulder or hip.</summary>
        public const float ArmReach = 1.29f * Size, LegReach = 1.26f * Size;

        public Vector3 Shoulder(int side) => bone[side == 0 ? "ArmR" : "ArmL"].position;

        public void Solve()
        {
            bone["Hips"].SetPositionAndRotation(hips, body);
            bone["Spine"].rotation = body * Quaternion.Euler(bend * 0.45f);
            var chest = body * Quaternion.Euler(bend);
            bone["Chest"].rotation = chest;
            bone["Neck"].rotation = Quaternion.Slerp(chest, head, 0.45f);
            bone["Head"].rotation = head;
            bone["Jaw"].localRotation = Quaternion.AngleAxis(jaw * 54f, Vector3.right);
            for (int s = 0; s < 2; s++)
            {
                string n = s == 0 ? "R" : "L";
                float e = s == 0 ? 1f : -1f;
                // the shoulder blade goes along with a raised or stretched arm
                var clav = bone["Clav" + n];
                clav.rotation = chest;
                var to = Quaternion.Inverse(chest) * (hand[s].at - bone["Arm" + n].position);
                float up = Mathf.Clamp01(to.y / ArmReach + 0.25f), ahead = Mathf.Clamp(to.z / ArmReach, -0.3f, 1f);
                clav.rotation = chest * Quaternion.Euler(0f, -e * ahead * 22f, e * up * 26f);
                Reach("Arm" + n, "Fore" + n, "Hand" + n, hand[s], Vector3.back);
                bone["Hand" + n].rotation = hand[s].turn * Quaternion.Inverse(Quaternion.LookRotation(Mirror(Along, e), Vector3.forward));
                for (int f = 0; f < 5; f++)
                {
                    var dir = Mirror((rest["F" + f + "BR"] - rest["F" + f + "AR"]).normalized, e);
                    var axis = Vector3.Cross(dir, Vector3.back).normalized;
                    float c = f == 0 ? hand[s].thumb : hand[s].curl;
                    var fan = Quaternion.AngleAxis(e * hand[s].spread * (f == 0 ? -14f : (f - 2.5f) * 9f), Vector3.forward);
                    bone["F" + f + "A" + n].localRotation = fan * Quaternion.AngleAxis(c * (f == 0 ? 45f : 78f), axis);
                    bone["F" + f + "B" + n].localRotation = Quaternion.AngleAxis(c * (f == 0 ? 55f : 92f), axis);
                }
                Reach("Thigh" + n, "Shin" + n, "Foot" + n, foot[s], Vector3.forward);
                bone["Foot" + n].rotation = foot[s].turn;
            }
        }

        private static Vector3 Mirror(Vector3 v, float e) => new Vector3(v.x * e, v.y, v.z);

        private void Reach(string a, string b, string c, Limb limb, Vector3 restPole)
        {
            Vector3 one = rest[b] - rest[a], two = rest[c] - rest[b], from = bone[a].position, d = limb.at - from;
            float l1 = one.magnitude * Size, l2 = two.magnitude * Size, l = Mathf.Clamp(d.magnitude, Mathf.Abs(l1 - l2) + 0.02f, (l1 + l2) * 0.998f);
            var dir = d.sqrMagnitude > 1e-6f ? d.normalized : Vector3.down;
            var pole = Vector3.ProjectOnPlane(limb.pole, dir);
            pole = pole.sqrMagnitude > 1e-4f ? pole.normalized : Vector3.ProjectOnPlane(Vector3.forward + Vector3.up * 0.3f, dir).normalized;
            float cos = Mathf.Clamp((l1 * l1 + l * l - l2 * l2) / (2f * l1 * l), -1f, 1f);
            var joint = from + dir * (cos * l1) + pole * (Mathf.Sqrt(1f - cos * cos) * l1);
            bone[a].rotation = Quaternion.LookRotation(joint - from, pole) * Quaternion.Inverse(Quaternion.LookRotation(one, restPole));
            bone[b].rotation = Quaternion.LookRotation(from + dir * l - joint, pole) * Quaternion.Inverse(Quaternion.LookRotation(two, restPole));
        }
    }
}

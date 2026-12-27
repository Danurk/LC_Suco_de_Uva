using System.Collections.Generic;
using System.Linq;
using BowserMod.Company;
using GameNetcodeStuff;
using Unity.Netcode;
using UnityEngine;

namespace BowserMod.Pyre
{
    /// <summary>The iron in the hall of the gate: a lever on either side lets it fall. It does not stay down, and the Multitude only needs a few seconds for it.</summary>
    internal sealed class PyMassGate
    {
        private const float Up = 4.45f, FallTime = 0.55f, Stays = 9f, LiftTime = 3.2f, LeanFor = 5.5f;

        private static readonly List<PyMassGate> all = new List<PyMassGate>();

        public static int Count => all.Count;

        private byte id;
        private PyHell hell;
        private Transform frame, gate;
        private BoxCollider solid;
        private readonly List<(InteractTrigger use, Transform arm)> levers = new List<(InteractTrigger, Transform)>();
        private bool down;
        private float at = 1f, since = -99f, pulled = -99f, lean;

        public static void Clear() => all.Clear();

        public static void Create(PyHell hell, Transform t)
        {
            var g = new PyMassGate { id = (byte)all.Count, hell = hell, frame = t, gate = t.Find("Gate") };
            g.solid = g.gate.GetComponentInChildren<BoxCollider>(true);
            g.solid.enabled = false;
            foreach (var post in t.parent.GetComponentsInChildren<Transform>(true).Where(x => x.name.StartsWith("CR_Lever_Gate")).ToList())
            {
                byte me = g.id;
                var use = DrillFx.Trigger(post, "CR_Use", new Vector3(0f, 0.35f, 0f), new Vector3(0.8f, 1f, 0.8f), 0.3f, p => Net.ToHost("PyMassGateAsk", w => w.WriteValueSafe(me)));
                use.hoverTip = "Drop the gate : [LMB]";
                use.disabledHoverTip = "[It will not move yet]";
                use.interactable = true;
                g.levers.Add((use, post.Find("Arm")));
            }
            all.Add(g);
        }

        public static void HostAsk(int which)
        {
            if (which < all.Count && !all[which].down && all[which].at > 0.98f)
            {
                Tell(which, true);
            }
        }

        private static void Tell(int which, bool drop) => Net.ToAll("PyMassGate", w =>
        {
            w.WriteValueSafe((byte)which);
            w.WriteValueSafe(drop);
        });

        public static void Hear(int which, bool drop)
        {
            if (which >= all.Count)
            {
                return;
            }
            var g = all[which];
            g.down = drop;
            g.since = Time.time;
            g.lean = 0f;
            if (drop)
            {
                g.pulled = Time.time;
                g.hell.PlayAt("hl_lever", g.frame.position + Vector3.up, 3f, 30f, 0.9f);
                g.hell.PlayAt("hl_bars_down", g.frame.position + Vector3.up * 2f, 6f, 55f, 1f);
                RoundManager.Instance.PlayAudibleNoise(g.frame.position, 26f, 0.8f, 0, false, 14633);
            }
            else
            {
                g.hell.PlayAt("hl_bars_up", g.frame.position + Vector3.up * 2f, 5f, 45f, 0.9f);
            }
            Plugin.Log.LogInfo($"Multitude: the gate goes {(drop ? "down" : "up")}.");
        }

        public static void Tick(float dt)
        {
            foreach (var g in all)
            {
                if (g.gate == null)
                {
                    continue;
                }
                g.at = Mathf.MoveTowards(g.at, g.down ? 0f : 1f, dt / (g.down ? FallTime : LiftTime));
                // falls quicker and quicker
                float y = g.down ? 1f - (1f - g.at) * (1f - g.at) : g.at;
                g.gate.localPosition = new Vector3(0f, Up * y, 0f);
                var p = GameNetworkManager.Instance.localPlayerController;
                var q = p != null ? Quaternion.Inverse(g.frame.rotation) * (p.transform.position - g.frame.position) : Vector3.one * 99f;
                // nobody gets stuck in the iron
                g.solid.enabled = y < 0.45f && (g.solid.enabled || Mathf.Abs(q.z) > 0.55f || Mathf.Abs(q.x) > 2.7f || Mathf.Abs(q.y) > 3f);
                foreach (var (use, arm) in g.levers)
                {
                    use.interactable = !g.down && g.at > 0.98f;
                    if (arm != null)
                    {
                        arm.localRotation = Quaternion.Euler(-55f * Mathf.Clamp01((Time.time - g.pulled) * 4f) * (g.at < 0.98f ? 1f : 0f), 0f, 0f);
                    }
                }
                if (Net.IsHost && g.down && Time.time - g.since > Stays)
                {
                    g.down = false;
                    Tell(g.id, false);
                }
            }
        }

        /// <summary>Is there iron right in front of the wall?</summary>
        public static bool Blocks(Vector3 pos, Quaternion facing, out PyMassGate gate)
        {
            foreach (var g in all)
            {
                var d = Quaternion.Inverse(facing) * (g.frame.position - pos);
                if (g.down && g.at < 0.5f && d.z > 0f && d.z < 1.6f && Mathf.Abs(d.x) < 5f && Mathf.Abs(d.y) < 3f)
                {
                    gate = g;
                    return true;
                }
            }
            gate = null;
            return false;
        }

        /// <summary>Host: they lift it.</summary>
        public void Lean(float dt)
        {
            lean += dt;
            if (lean > LeanFor)
            {
                down = false;
                Tell(id, false);
            }
        }

        public static string Report() => all.Count == 0 ? "no gate" : string.Join(" ", all.Select(g => $"gate {(g.down ? "down" : "up")} {g.at:0.00} solid {g.solid.enabled} at {g.frame.position.x:0.0} {g.frame.position.y:0.0} {g.frame.position.z:0.0} yaw {g.frame.eulerAngles.y:0}"));
    }
}

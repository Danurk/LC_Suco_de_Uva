using System.Collections.Generic;
using BowserMod.World;
using UnityEngine;
using UnityEngine.AI;

namespace BowserMod.Pueblo
{
    /// <summary>
    /// Over the fences. The yards of the village are cut off from the roads for anything that walks, while a player simply jumps the fence: whoever stood
    /// in one was safe from everybody. So the villagers climb over, as they do in the original: at the places listed in <see cref="FolkHops"/> their
    /// ground is joined across the fence. Only they may use these places; the game's own monsters would slide through the boards.
    /// </summary>
    internal sealed partial class PbFolk
    {
        private const int HopArea = 30;
        private const int NoHop = ~(1 << HopArea);

        private readonly List<NavMeshLinkInstance> hops = new List<NavMeshLinkInstance>();
        private float hopsLeft = 1.5f;
        private bool hopsOld = true;

        /// <summary>Host: lays the links, again after the game has made the ground anew, and keeps other monsters off them.</summary>
        private void Hops(float dt)
        {
            if ((hopsLeft -= dt) > 0f)
            {
                return;
            }
            hopsLeft = 3f;
            if (hopsOld)
            {
                hopsOld = false;
                Unhop();
                int fences = Lay(FolkHops.At, HopArea, 5f), cuts = Lay(FolkHops.Seams, 0, 1f);
                Plugin.Log.LogInfo($"Pueblo: {fences} of {FolkHops.At.Length / 6} places to climb over a fence, {cuts} of {FolkHops.Seams.Length / 6} cuts in the ground closed.");
            }
            foreach (var e in RoundManager.Instance.SpawnedEnemies)
            {
                if (e != null && e.agent != null && (e.agent.areaMask & ~NoHop) != 0)
                {
                    e.agent.areaMask &= NoHop;
                }
            }
        }

        private int Lay(float[] at, int area, float cost)
        {
            int n = 0;
            for (int i = 0; i + 5 < at.Length; i += 6)
            {
                Vector3 a = new Vector3(at[i], at[i + 1], at[i + 2]), b = new Vector3(at[i + 3], at[i + 4], at[i + 5]);
                // what the game scattered this day may lie there
                float slack = area == HopArea ? 0.6f : 0.2f;
                if (!NavMesh.SamplePosition(a, out var ha, slack, NavMesh.AllAreas) || !NavMesh.SamplePosition(b, out var hb, slack, NavMesh.AllAreas))
                {
                    continue;
                }
                var link = NavMesh.AddLink(new NavMeshLinkData
                {
                    startPosition = ha.position, endPosition = hb.position, width = 0f, costModifier = cost, bidirectional = true, area = area, agentTypeID = 0,
                });
                if (link.valid)
                {
                    hops.Add(link);
                    n++;
                }
            }
            return n;
        }

        /// <summary>Test: the ground as it is without them, until the next landing.</summary>
        public void NoLinks()
        {
            Unhop();
            hopsLeft = 1e6f;
        }

        private void Unhop()
        {
            foreach (var h in hops)
            {
                if (h.valid)
                {
                    NavMesh.RemoveLink(h);
                }
            }
            hops.Clear();
        }

        /// <summary>Where two pieces of ground are joined: a step over a mere cut in it, or up the fence; from there on the move carries the body, not the agent.</summary>
        private void Climb(Man m, float dt)
        {
            var link = m.Agent.currentOffMeshLinkData;
            var here = m.Go.transform.position;
            var flat = link.endPos - link.startPos;
            flat.y = 0f;
            if (flat.sqrMagnitude < 1.65f * 1.65f)
            {
                m.Go.transform.position = Vector3.MoveTowards(here, link.endPos, Mathf.Max(m.Agent.speed, 1f) * dt);
                if ((m.Go.transform.position - link.endPos).sqrMagnitude < 0.0025f)
                {
                    m.Agent.CompleteOffMeshLink();
                }
                return;
            }
            bool turned = (link.endPos - here).sqrMagnitude < (link.startPos - here).sqrMagnitude;
            SetAct(m, Act.Climb);
            m.HopFrom = here;
            m.HopTo = turned ? link.startPos : link.endPos;
            m.HopShare = 0f;
            m.Agent.enabled = false;
        }

        private void Climbing(Man m, float dt)
        {
            var move = Move.All["climb"];
            move.At(m.HostTime, out float right, out float ahead, out _);
            move.At(move.Seconds, out float allRight, out float all, out _);
            var line = m.HopTo - m.HopFrom;
            line.y = 0f;
            Aim(m, m.HopTo, m.HostTime < 0.5f ? 480f * dt : 0f);
            Facing(m);
            float k = m.HopShare = Mathf.Clamp01(ahead / all);
            m.Go.transform.position = Vector3.Lerp(m.HopFrom, m.HopTo, k) + Vector3.Cross(Vector3.up, line.normalized) * ((right - allRight * k) * Size);
            if (m.HostTime >= move.Seconds)
            {
                m.Think = 0f;
                SetAct(m, Act.Stand);
            }
        }

        /// <summary>Whatever ends the climb: down on the side that is nearer, and on the feet again.</summary>
        private static void Ashore(Man m)
        {
            m.Go.transform.position = m.HopShare > 0.5f ? m.HopTo : m.HopFrom;
            m.Agent.enabled = true;
            m.Goal = Vector3.one * 9999f;
        }
    }
}

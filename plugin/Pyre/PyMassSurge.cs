using System.Collections.Generic;
using System.Linq;
using BowserMod.World;
using DunGen;
using Unity.Netcode;
using UnityEngine;

namespace BowserMod.Pyre
{
    /// <summary>
    /// Nobody waits it out: in the rooms the Multitude does not shut (everything above the flesh) it comes up wherever the bearer of the heart stays too
    /// long. The flesh runs through that one room from its far end to the way out, stands there for a while, and sinks again once everybody has left, so no
    /// way is closed for good. Going in circles does not help: a room forgets slowly.
    /// </summary>
    internal sealed partial class PyMass
    {
        private sealed class Surge
        {
            public Tile room;
            public Step where;
            public float from, melt = -1f, empty;
            public bool full, risen;
        }

        private const float SurgeStand = 5f, SurgeMelt = 4.5f;

        private readonly List<Surge> surges = new List<Surge>();
        private readonly Dictionary<Tile, float> stays = new Dictionary<Tile, float>();

        private static float Pace => Mathf.Clamp(ModConfig.PyreMultitudePace.Value, 0.5f, 1.6f);

        private static float Size(Tile r) => Mathf.Max(r.Bounds.size.x, r.Bounds.size.z);

        /// <summary>Seconds in one room before it comes: enough to cross it without haste and to wait for a mouth to open.</summary>
        private float Patience(Tile r) => (r == dungeon.MainPathTiles[0] ? 20f : Mathf.Clamp(6f + Size(r) / 3f, 10f, 18f)) / Pace;

        /// <summary>The room the heart is in, if it is one that nobody shuts and somebody is there with it.</summary>
        private Tile Lingers()
        {
            if (heart == null || HeartAway || HeartGone || Since < 4f)
            {
                return null;
            }
            var r = RoomOf(HeartAt);
            // the way up stays free while the rooms below are being shut: others may still have to come through
            if (r == null || steps.Any(s => s.rooms.Contains(r)) || step < steps.Count && r.name.StartsWith("CaveDown"))
            {
                return null;
            }
            return All.Any(p => Alive(p) && RoomOf(p.transform.position) == r) ? r : null;
        }

        private float lingerIn;

        private void HostSurge(float dt)
        {
            if ((lingerIn -= dt) > 0f)
            {
                return;
            }
            const float Beat = 0.25f;
            lingerIn = Beat;
            var here = Lingers();
            foreach (var r in stays.Keys.ToArray())
            {
                if (r != here && (stays[r] -= Beat * 0.25f) <= 0f)
                {
                    stays.Remove(r);
                }
            }
            if (here != null && !surges.Any(s => s.room == here))
            {
                stays.TryGetValue(here, out float stay);
                stays[here] = stay += Beat;
                if (stay >= Patience(here))
                {
                    stays.Remove(here);
                    TellSurge(here, false);
                }
            }
            foreach (var s in surges.ToArray())
            {
                if (!s.full || s.melt >= 0f)
                {
                    continue;
                }
                bool anybody = All.Any(p => Alive(p) && s.room.Bounds.SqrDistance(p.transform.position + Vector3.up) < 0.5f);
                s.empty = anybody ? 0f : s.empty + Beat;
                if (s.empty >= SurgeStand)
                {
                    TellSurge(s.room, true);
                }
            }
        }

        private static void TellSurge(Tile room, bool melt)
        {
            var at = room.transform.position;
            Net.ToAll("PyMassSurge", w =>
            {
                w.WriteValueSafe(at);
                w.WriteValueSafe(melt);
            });
        }

        private static void HearSurge(Vector3 at, bool melt)
        {
            var m = Instance;
            if (m == null || m.dungeon == null)
            {
                return;
            }
            var room = m.dungeon.AllTiles.OrderBy(t => (t.transform.position - at).sqrMagnitude).First();
            var s = m.surges.FirstOrDefault(x => x.room == room);
            if (melt)
            {
                if (s != null)
                {
                    s.melt = Time.time;
                }
                return;
            }
            if (s != null)
            {
                m.surges.Remove(s);
            }
            s = new Surge { room = room, from = Time.time, where = new Step { rooms = new List<Tile> { room }, time = WarnTime + Mathf.Clamp(Size(room) / (FrontSpeed * Pace), 6f, 15f) } };
            s.where.floors[room] = m.Floor(room);
            m.surges.Add(s);
            Plugin.Log.LogInfo($"Multitude: comes up in {room.name.Replace("(Clone)", "")} at {room.transform.position}, full in {s.where.time:0} s.");
            // it is heard where it will come up
            var floor = s.where.floors[room];
            int first = 0;
            for (int i = 1; i < floor.when.Count; i++)
            {
                first = floor.when[i] < floor.when[first] ? i : first;
            }
            var far = floor.at.Count > 0 ? floor.at[first] : room.Bounds.center;
            m.hell.PlayAt("mt_swell", far + Vector3.up, 7f, 55f, 1f, 0.9f);
            if (Time.time - m.heardRoar > 7f)
            {
                m.heardRoar = m.roarAt = Time.time;
                m.hell.PlayAt("mt_roar", far + Vector3.up * 2f, 9f, 95f, 1f);
            }
            var me = Me;
            if (Alive(me) && room.Bounds.SqrDistance(me.transform.position) < 15f * 15f)
            {
                HUDManager.Instance.ShakeCamera(ScreenShakeType.Long);
                StartOfRound.Instance.fearLevel = Mathf.Max(StartOfRound.Instance.fearLevel, 0.6f);
            }
        }

        private void SurgeFrame(bool cooling, GameNetcodeStuff.PlayerControllerB me)
        {
            for (int i = surges.Count - 1; i >= 0; i--)
            {
                var s = surges[i];
                if (s.melt >= 0f && Time.time - s.melt > SurgeMelt)
                {
                    surges.RemoveAt(i);
                    continue;
                }
                float t = Time.time - s.from, front = s.melt < 0f ? Mathf.Min((t - WarnTime) / (s.where.time - WarnTime) * 1.08f, 1.2f) : 1.2f * (1f - (Time.time - s.melt) / SurgeMelt);
                s.full = s.melt < 0f && t > s.where.time + 2.5f;
                if (!s.risen && front > 0.5f)
                {
                    s.risen = true;
                    hell.PlayAt("mt_swell", s.room.Bounds.center, 7f, 50f, 0.9f, 1.05f);
                }
                Fill(s.where, front, s.full, cooling, me);
            }
        }

        private void SurgeClear()
        {
            surges.Clear();
            stays.Clear();
            lingerIn = 0f;
        }

        /// <summary>For the heart's beat: how near the flesh that comes up in a room is.</summary>
        private float SurgeNear(Vector3 from)
        {
            float best = 99f;
            foreach (var s in surges)
            {
                float t = Time.time - s.from, front = s.melt < 0f ? (t - WarnTime) / (s.where.time - WarnTime) * 1.08f : -1f;
                var floor = s.where.floors[s.room];
                for (int i = 0; i < floor.at.Count; i++)
                {
                    if (floor.when[i] * 0.94f <= Mathf.Max(front, 0.05f) && s.melt < 0f)
                    {
                        best = Mathf.Min(best, (floor.at[i] - from).sqrMagnitude < best * best ? (floor.at[i] - from).magnitude : best);
                    }
                }
            }
            return best;
        }

        private string SurgeDebug() => $"stays {string.Join(" ", stays.Select(k => $"{k.Key.name.Replace("(Clone)", "")}:{k.Value:0.0}/{Patience(k.Key):0}"))} surges {string.Join(" ", surges.Select(s => $"{s.room.name.Replace("(Clone)", "")}:{Time.time - s.from:0.0}/{s.where.time:0.0}{(s.full ? " full" : "")}{(s.melt >= 0f ? " melts" : "")}"))}";
    }
}

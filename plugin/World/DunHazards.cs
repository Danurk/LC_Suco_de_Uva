using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;
using Object = UnityEngine.Object;

namespace BowserMod.World
{
    /// <summary>
    /// Turrets, landmines and spike traps for the mod's own interiors. The game only puts them on marks that lie in its own rooms, so ours had none.
    /// How many there are is drawn as in the game, from the moon's own list; where they stand is looked for here: a turret needs a stretch to shoot
    /// along, a mine needs flat dry ground, a spike trap needs a wall behind it and its full height free. Runs on the host, the game shares the rest.
    /// </summary>
    [HarmonyPatch]
    internal static class DunHazards
    {
        private const int Solid = 1 << 8 | 1 << 11;
        private static readonly System.Reflection.FieldInfo MoreOf = AccessTools.Field(typeof(RoundManager), "increasedMapHazardSpawnRateIndex");

        /// <summary>Test: this many of each kind, whatever the day draws.</summary>
        internal static int Force = -1;
        internal static string Last = "nothing placed yet";

        [HarmonyPrefix]
        [HarmonyPatch(typeof(RoundManager), nameof(RoundManager.SpawnMapObjects))]
        private static bool Instead(RoundManager __instance)
        {
            if (!InsideSpots.Ours())
            {
                return true;
            }
            try
            {
                Place(__instance);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("Interior traps failed: " + e);
            }
            return false;
        }

        private static void Place(RoundManager rm)
        {
            var dice = new System.Random(StartOfRound.Instance.randomMapSeed + 587);
            rm.mapPropsContainer = GameObject.FindGameObjectWithTag("MapPropsContainer");
            var list = Wanted(rm.currentLevel);
            var ways = Object.FindObjectsByType<EntranceTeleport>(FindObjectsSortMode.None).Where(e => !e.isEntranceToBuilding && e.entrancePoint != null).Select(e => e.entrancePoint.position).ToList();
            var tiles = rm.dungeonGenerator.Generator.CurrentDungeon.AllTiles;
            ways.Add(tiles[0].Bounds.center);
            var spots = Spots(ways, dice);
            var taken = new List<Vector3>();
            var told = new List<string>();
            for (int i = 0; i < list.Count; i++)
            {
                var type = list[i].hazardType;
                float roll = (float)dice.NextDouble();
                int n = Mathf.RoundToInt((int)list[i].numberToSpawn.Evaluate(roll) * ModConfig.InteriorTraps.Value);
                if ((int)MoreOf.GetValue(rm) == i)
                {
                    n *= 2;
                }
                n = Force >= 0 ? Force : Mathf.Min(n, 60);
                bool spikes = type.prefabToSpawn.GetComponentInChildren<SpikeRoofTrap>(true) != null, turret = type.prefabToSpawn.GetComponentInChildren<Turret>(true) != null;
                int done = 0;
                foreach (var at in spots)
                {
                    if (done >= n)
                    {
                        break;
                    }
                    if (taken.Any(o => (o - at).sqrMagnitude < (spikes || turret ? 64f : 25f)))
                    {
                        continue;
                    }
                    Pose pose;
                    if (spikes ? !Spike(at, out pose) : turret ? !Gun(at, out pose) : !Mine(at, dice, out pose))
                    {
                        continue;
                    }
                    var made = Object.Instantiate(type.prefabToSpawn, pose.position, pose.rotation, rm.mapPropsContainer.transform);
                    made.GetComponent<NetworkObject>().Spawn(destroyWithScene: true);
                    taken.Add(at);
                    done++;
                }
                told.Add($"{done} {type.name}{(done < n ? $" (wanted {n})" : "")}");
            }
            if (Sump.SuPipes.IsOurs(rm.dungeonGenerator.Generator))
            {
                told.Add(Sump.SuFall.Place(rm, spots, taken, dice, Force));
            }
            Last = string.Join(", ", told);
            Plugin.Log.LogInfo($"Interior traps: {Last}, {spots.Count} places looked at.");
        }

        /// <summary>What the moon asks for. A kind it does not know at all comes from Adamance, where every kind is rare.</summary>
        private static List<IndoorMapHazard> Wanted(SelectableLevel level)
        {
            var list = (level.indoorMapHazards ?? new IndoorMapHazard[0]).Where(h => h?.hazardType != null && h.hazardType.prefabToSpawn != null).ToList();
            var other = StartOfRound.Instance.levels.FirstOrDefault(l => l != null && l.PlanetName.Contains("Adamance"));
            foreach (var h in other?.indoorMapHazards ?? new IndoorMapHazard[0])
            {
                if (h?.hazardType != null && h.hazardType.prefabToSpawn != null && list.All(o => o.hazardType != h.hazardType))
                {
                    list.Add(h);
                }
            }
            return list;
        }

        /// <summary>Open ground all over the place, in an order drawn for the day, away from the ways in and out.</summary>
        private static List<Vector3> Spots(List<Vector3> ways, System.Random dice)
        {
            var found = new List<Vector3>();
            var doors = RoundManager.Instance.dungeonGenerator.Generator.CurrentDungeon.AllTiles.SelectMany(t => t.UsedDoorways).Select(w => w.transform.position).ToList();
            foreach (var node in GameObject.FindGameObjectsWithTag("AINode").OrderBy(o => o.transform.position.x).ThenBy(o => o.transform.position.z).ThenBy(o => o.transform.position.y))
            {
                var c = node.transform.position;
                for (int k = 0; k < 4; k++)
                {
                    double a = dice.NextDouble() * Math.PI * 2, r = k == 0 ? 0 : 2 + dice.NextDouble() * 5;
                    var p = c + new Vector3((float)(Math.Cos(a) * r), 0f, (float)(Math.Sin(a) * r));
                    if (c.y > -80f || !NavMesh.SamplePosition(p, out var hit, 1.6f, NavMesh.AllAreas) || !NavMesh.SamplePosition(c, out var home, 3f, NavMesh.AllAreas))
                    {
                        continue;
                    }
                    // nor right in a doorway: a gun on its legs would stand in the way there
                    if (doors.All(w => (w - hit.position).sqrMagnitude > 7.3f) && ways.All(w => (w - hit.position).sqrMagnitude > 144f) && InsideSpots.Good(home.position, hit.position, NavMesh.AllAreas) && !Votive.VtTraps.OnLeaves(hit.position))
                    {
                        found.Add(hit.position);
                    }
                }
            }
            for (int i = found.Count - 1; i > 0; i--)
            {
                int j = dice.Next(i + 1);
                (found[i], found[j]) = (found[j], found[i]);
            }
            return found;
        }

        internal static bool Floor(Vector3 at, out RaycastHit hit) => Physics.Raycast(at + Vector3.up * 0.8f, Vector3.down, out hit, 1.6f, Solid, QueryTriggerInteraction.Ignore);

        internal static float Free(Vector3 from, Vector3 dir, float most) => Physics.Raycast(from, dir, out var hit, most, Solid, QueryTriggerInteraction.Ignore) ? hit.distance : most;

        internal static bool Dry(Vector3 at) => !Physics.OverlapSphere(at + Vector3.up * 0.25f, 0.1f, 1 << 13 | 1 << 4, QueryTriggerInteraction.Collide).Any(c => c.name.Contains("Water") || c.name.Contains("Lava"));

        private static bool Mine(Vector3 at, System.Random dice, out Pose pose)
        {
            pose = default;
            if (!Floor(at, out var g) || g.normal.y < 0.985f || !Dry(g.point) || Physics.CheckSphere(g.point + Vector3.up * 0.75f, 0.6f, Solid, QueryTriggerInteraction.Ignore))
            {
                return false;
            }
            // the whole plate on the ground, not over an edge
            for (int i = 0; i < 4; i++)
            {
                if (!Floor(g.point + Quaternion.Euler(0f, i * 90f, 0f) * Vector3.forward * 0.6f, out var side) || Mathf.Abs(side.point.y - g.point.y) > 0.06f)
                {
                    return false;
                }
            }
            pose = new Pose(g.point, Quaternion.Euler(0f, dice.Next(360), 0f));
            return true;
        }

        private static bool Gun(Vector3 at, out Pose pose)
        {
            pose = default;
            if (!Floor(at, out var g) || g.normal.y < 0.97f || !Dry(g.point) || Physics.CheckCapsule(g.point + Vector3.up * 0.75f, g.point + Vector3.up * 1.6f, 0.6f, Solid, QueryTriggerInteraction.Ignore))
            {
                return false;
            }
            float best = 0f;
            var dir = Vector3.forward;
            for (int i = 0; i < 24; i++)
            {
                var d = Quaternion.Euler(0f, i * 15f, 0f) * Vector3.forward;
                float f = Free(g.point + Vector3.up * 1.2f, d, 22f);
                if (f > best)
                {
                    best = f;
                    dir = d;
                }
            }
            // it has to see something, and people must be able to get past behind it
            if (best < 6f)
            {
                return false;
            }
            pose = new Pose(g.point, Quaternion.LookRotation(dir));
            return true;
        }

        private static bool Spike(Vector3 at, out Pose pose)
        {
            pose = default;
            if (!Floor(at, out var g) || g.normal.y < 0.985f || !Dry(g.point))
            {
                return false;
            }
            for (int i = 0; i < 16; i++)
            {
                var d = Quaternion.Euler(0f, i * 22.5f, 0f) * Vector3.forward;
                if (!Physics.Raycast(g.point + Vector3.up * 1.4f, d, out var wall, 5f, Solid, QueryTriggerInteraction.Ignore) || Mathf.Abs(wall.normal.y) > 0.1f)
                {
                    continue;
                }
                var face = new Vector3(wall.normal.x, 0f, wall.normal.z).normalized;
                var foot = new Vector3(wall.point.x, g.point.y, wall.point.z) + face * 0.06f;
                var turn = Quaternion.LookRotation(face);
                // 4.8 m of machine, 4.4 m wide: all of it free, floor under all of it, wall behind the post
                if (Physics.CheckBox(foot + Vector3.up * 2.65f + face * 2.2f, new Vector3(2.15f, 2.25f, 1.95f), turn, Solid, QueryTriggerInteraction.Ignore)
                    || !Physics.Raycast(foot + Vector3.up * 3.8f + face * 0.3f, -face, 0.8f, Solid, QueryTriggerInteraction.Ignore))
                {
                    continue;
                }
                bool even = true;
                for (int k = 0; k < 4 && even; k++)
                {
                    even = Floor(foot + turn * new Vector3(k % 2 == 0 ? -1.7f : 1.7f, 0f, k < 2 ? 0.6f : 3.8f), out var h) && Mathf.Abs(h.point.y - foot.y) < 0.08f;
                }
                if (even)
                {
                    pose = new Pose(foot, turn);
                    return true;
                }
            }
            return false;
        }

        /// <summary>Something solid that way. Felt at five points, for a single ray may slip through the seam between two pieces of a passage.</summary>
        private static bool Covered(Vector3 p, Vector3 way) => new[] { Vector3.zero, new Vector3(0.15f, 0f, 0.07f), new Vector3(-0.15f, 0f, -0.07f), new Vector3(0.07f, 0f, -0.15f), new Vector3(-0.07f, 0f, 0.15f) }
            .Any(o => Physics.Raycast(p + o, way, 14f, Solid, QueryTriggerInteraction.Ignore));

        /// <summary>Follows a shot: from one room into the next only through a door, and never out of the building.</summary>
        private static string Leak(Vector3 from, Vector3 dir, float far, IEnumerable<DunGen.Tile> tiles)
        {
            DunGen.Tile here = null;
            for (float x = 0f; x < far - 0.3f; x += 0.4f)
            {
                var p = from + dir * x;
                var now = here != null && here.Bounds.Contains(p) ? here : tiles.FirstOrDefault(t => t.Bounds.Contains(p));
                if (now == null)
                {
                    // the passages laid between rooms belong to no room, but they have a floor and a ceiling
                    if (!Covered(p, Vector3.down) || !Covered(p, Vector3.up))
                    {
                        return $"out of the building at {p}, after {(here != null ? here.name : "a passage")}, turret {from}";
                    }
                }
                else if (here != null && now != here && !here.UsedDoorways.Concat(now.UsedDoorways).Any(g => (g.transform.position + Vector3.up * 1.5f - p).sqrMagnitude < 16f))
                {
                    return $"from {here.name} into {now.name} at {p}, turret {from}";
                }
                here = now ?? here;
            }
            return null;
        }

        /// <summary>Test: fires along what every turret and every spike trap sees, and says what stops the shots.</summary>
        internal static IEnumerable<string> Check()
        {
            yield return "traps: " + Last;
            var stop = new Dictionary<string, int>();
            int shots = 0, through = 0, leaks = 0;
            var tiles = RoundManager.Instance.dungeonGenerator.Generator.CurrentDungeon.AllTiles;
            int mask = StartOfRound.Instance.collidersAndRoomMask;
            foreach (var t in Object.FindObjectsOfType<Turret>())
            {
                var eye = t.aimPoint != null ? t.aimPoint.position : t.transform.position + Vector3.up;
                yield return $"turret at {t.transform.position}, sees up to {Enumerable.Range(0, 24).Max(i => Free(eye, Quaternion.Euler(0f, i * 15f, 0f) * Vector3.forward, 30f)):0.0} m";
                for (int i = 0; i < 180; i++)
                {
                    var d = Quaternion.Euler(0f, i * 2f, 0f) * Vector3.forward;
                    shots++;
                    string leak = Leak(eye, d, Free(eye, d, 30f), tiles);
                    if (leak != null)
                    {
                        leaks++;
                        if (leaks <= 6)
                        {
                            yield return "SHOT THROUGH A WALL: " + leak;
                        }
                    }
                    if (Physics.Raycast(eye, d, out var hit, 30f, mask, QueryTriggerInteraction.Ignore))
                    {
                        string layer = LayerMask.LayerToName(hit.collider.gameObject.layer);
                        stop[layer] = stop.TryGetValue(layer, out int n) ? n + 1 : 1;
                    }
                    else
                    {
                        through++;
                    }
                }
            }
            foreach (var s in Object.FindObjectsOfType<SpikeRoofTrap>())
            {
                yield return $"{(s.GetComponentInParent<Sump.SuFall>() != null ? "falling pipes" : "spikes")} at {s.transform.root.name} {s.transform.position}";
            }
            foreach (var m in Object.FindObjectsOfType<Landmine>())
            {
                yield return $"mine at {m.transform.position}";
            }
            yield return $"shots {shots}, through a wall {leaks}, went 30 m without a wall {through}, stopped by {string.Join(", ", stop.Select(k => $"{k.Key} {k.Value}"))}";
        }
    }
}

using System.Collections.Generic;
using System.Linq;
using DunGen;
using UnityEngine;

namespace BowserMod.World
{
    /// <summary>Test: walks down every passage laid between rooms and feels for slits in its walls, a hand's breadth at a time.</summary>
    internal static class DunSlits
    {
        private const float Step = 0.04f;

        internal static IEnumerable<string> Check()
        {
            var d = RoundManager.Instance.dungeonGenerator.Generator.CurrentDungeon;
            Physics.SyncTransforms();
            int tiles = 0, slits = 0;
            float metres = 0f;
            foreach (var t in d.AllTiles.Where(x => x.name.StartsWith("Tunnel") || x.name.StartsWith("Passage")))
            {
                var parts = t.transform.Cast<Transform>().Where(c => new[] { "Straight", "End", "Climb", "Corner" }.Any(c.name.StartsWith)).OrderBy(c => c.localPosition.z).ToList();
                if (parts.Count == 0)
                {
                    continue;
                }
                tiles++;
                var bend = parts.FirstOrDefault(c => c.name == "Corner");
                var box = t.TileBoundsOverride;
                // up to the corner piece; that one is round and is felt from its own middle line less exactly
                float stop = bend != null ? box.max.z - 2f * (box.max.x) : box.max.z;
                float y = 0f;
                var open = new Dictionary<string, float>();
                var found = new List<string>();
                for (float z = 0.03f; z < stop - 0.02f; z += Step)
                {
                    var mid = t.transform.TransformPoint(new Vector3(0f, y + 1.3f, z));
                    if (Physics.Raycast(mid, Vector3.down, out var floor, 2.6f, 1 << 8, QueryTriggerInteraction.Ignore))
                    {
                        y = t.transform.InverseTransformPoint(floor.point).y;
                    }
                    metres += Step;
                    foreach (int s in new[] { -1, 1 })
                    {
                        foreach (float h in new[] { 0.7f, 1.2f, 1.8f })
                        {
                            string key = (s < 0 ? "left" : "right") + " " + h.ToString("0.0");
                            var from = t.transform.TransformPoint(new Vector3(0f, y + h, z));
                            // straight across and slanting: folds let a shot through that one cannot see through from the front
                            bool wall = true;
                            foreach (float slant in new[] { 0f, -28f, 28f, -52f, 52f })
                            {
                                var dir = Quaternion.AngleAxis(slant, Vector3.up) * t.transform.right * s;
                                float far = 2.75f / Mathf.Cos(slant * Mathf.Deg2Rad), end = t.transform.InverseTransformPoint(from + dir * far).z;
                                wall &= end < 0f || end > stop || Physics.Raycast(from, dir, far, 1 << 8, QueryTriggerInteraction.Ignore);
                            }
                            if (!wall && !open.ContainsKey(key))
                            {
                                open[key] = z;
                            }
                            else if (wall && open.TryGetValue(key, out float since))
                            {
                                found.Add($"{key} at {since:0.00}-{z:0.00}");
                                open.Remove(key);
                            }
                        }
                    }
                }
                found.AddRange(open.Select(o => $"{o.Key} at {o.Value:0.00}-end"));
                if (found.Count > 0)
                {
                    slits += found.Count;
                    yield return $"slit in {t.name} at {t.transform.position} facing {t.transform.eulerAngles.y:0}, length {stop:0.00}: {string.Join(", ", found.Take(6))} | {string.Join(" ", parts.Select(c => $"{c.name}@{c.localPosition.z:0.00}x{c.localScale.z:0.000}y{c.localEulerAngles.y:0}"))}";
                }
            }
            yield return $"slits: {slits} in {tiles} passages, {metres:0} m felt";
        }
    }
}

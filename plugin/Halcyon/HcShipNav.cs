using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Unity.AI.Navigation;
using UnityEngine;
using UnityEngine.AI;
using Object = UnityEngine.Object;

namespace BowserMod.Halcyon
{
    /// <summary>
    /// Test only: how monsters get to, into and out of the landed ship, with the game's ship or a bigger one from another mod.
    ///   shipnav            the links around the ship, a map of what can be walked on, and ways in from all sides
    ///   shipwalk TYPE X Z  a real monster without a mind of its own walks from there to the middle of the ship
    ///   shipbake           bakes the outside again and says how long it took
    ///   shipdoor 0|1       opens / shuts the ship's door
    /// </summary>
    internal static class HcShipNav
    {
        private static readonly Vector2 Low = new Vector2(-14f, -30f), High = new Vector2(18f, 2f);
        private const float Step = 0.75f;

        private static string Path(Transform t)
        {
            string s = t.name;
            for (int i = 0; i < 3 && t.parent != null; i++)
            {
                t = t.parent;
                s = t.name + "/" + s;
            }
            return s;
        }

        private static string Foot(Vector3 at)
        {
            return NavMesh.SamplePosition(at, out var hit, 4f, -1) ? $"{(hit.position - at).magnitude:0.00} m from the mesh, up {at.y - hit.position.y:0.00}, area {Area(hit.mask)}" : "no mesh within 4 m";
        }

        private static int Area(int mask)
        {
            for (int i = 0; i < 32; i++)
            {
                if ((mask & 1 << i) != 0)
                {
                    return i;
                }
            }
            return -1;
        }

        internal static Vector3 Middle()
        {
            var room = StartOfRound.Instance.shipInnerRoomBounds.bounds;
            var at = new Vector3(room.center.x, 0.6f, room.center.z);
            return NavMesh.SamplePosition(at, out var hit, 2f, -1) ? hit.position : at;
        }

        public static IEnumerable<string> Report()
        {
            var sor = StartOfRound.Instance;
            var room = sor.shipInnerRoomBounds.bounds;
            yield return $"shipnav: {sor.currentLevel.PlanetName}, door shut {sor.hangarDoorsClosed}, room {room.min:F1} to {room.max:F1}, middle {Middle():F2}, ship stands at {sor.elevatorTransform.position:F2} turned {sor.elevatorTransform.eulerAngles:F1}";
            bool Near(Vector3 v) => v.x > Low.x && v.x < High.x && v.z > Low.y && v.z < High.y && v.y > -8f;
            foreach (var l in Object.FindObjectsOfType<OffMeshLink>().Where(l => l.startTransform != null && l.endTransform != null && (Near(l.startTransform.position) || Near(l.endTransform.position))))
            {
                yield return $"shipnav: link {Path(l.transform)} on {l.isActiveAndEnabled && l.activated} area {l.area} both {l.biDirectional}";
                yield return $"shipnav:    from {l.startTransform.position:F2} ({Foot(l.startTransform.position)}) to {l.endTransform.position:F2} ({Foot(l.endTransform.position)})";
            }
            foreach (var l in Object.FindObjectsOfType<NavMeshLink>().Where(l => Near(l.transform.position)))
            {
                yield return $"shipnav: new link {Path(l.transform)} on {l.isActiveAndEnabled} area {l.area} from {l.transform.TransformPoint(l.startPoint):F2} to {l.transform.TransformPoint(l.endPoint):F2}";
            }
            foreach (var s in Object.FindObjectsOfType<NavMeshSurface>())
            {
                yield return $"shipnav: surface {Path(s.transform)} on {s.isActiveAndEnabled} data {(s.navMeshData != null ? s.navMeshData.name + " " + s.navMeshData.sourceBounds.size.ToString("F0") : "none")}";
            }
            foreach (var o in Object.FindObjectsOfType<NavMeshObstacle>().Where(o => Near(o.transform.position)))
            {
                yield return $"shipnav: block {Path(o.transform)} on {o.isActiveAndEnabled} carves {o.carving} at {o.transform.position:F1} size {Vector3.Scale(o.size, o.transform.lossyScale):F1}";
            }
            foreach (var c in Object.FindObjectsOfType<MeshCollider>().Where(c => c.sharedMesh != null && !c.sharedMesh.isReadable && !c.isTrigger && (35073 & 1 << c.gameObject.layer | 1 << 25 & 1 << c.gameObject.layer) != 0
                && c.GetComponentInParent<NavMeshSurface>() != null))
            {
                yield return $"shipnav: mesh a baking cannot read: {c.sharedMesh.name} on {Path(c.transform)} of {c.GetComponentInParent<NavMeshSurface>().name} at {c.transform.position:F1}";
            }
            // the floor of the ship: letters = area a..n; capital = there is more than one floor within a man's height
            yield return "shipnav: floor at the ship's height, x " + Low.x + " to " + High.x + ", top line z " + High.y;
            for (float z = High.y; z >= Low.y; z -= Step)
            {
                var row = new System.Text.StringBuilder();
                for (float x = Low.x; x <= High.x; x += Step)
                {
                    char c = room.min.x < x && x < room.max.x && room.min.z < z && z < room.max.z ? ',' : ' ';
                    if (NavMesh.SamplePosition(new Vector3(x, 0.15f, z), out var hit, 0.6f, -1) && Mathf.Abs(hit.position.x - x) < Step * 0.5f && Mathf.Abs(hit.position.z - z) < Step * 0.5f)
                    {
                        c = (char)('a' + Area(hit.mask));
                    }
                    row.Append(c);
                }
                yield return $"map {z,6:0.0} |{row}|";
            }
            var path = new NavMeshPath();
            foreach (var kind in new[] { "MouthDog", "BaboonHawk", "MaskedPlayerEnemy", "Crawler" })
            {
                var type = Resources.FindObjectsOfTypeAll<EnemyType>().FirstOrDefault(t => t.name.StartsWith(kind));
                int mask = type != null ? RoundManager.Instance.GetLayermaskForEnemySizeLimit(type) : -1;
                foreach (var (name, x, z) in new[] { ("door side", -20f, -14f), ("north", 7f, 6f), ("south", -2f, -32f), ("back", 20f, -14f) })
                {
                    if (!Ground(x, z, mask, out var from))
                    {
                        yield return $"shipnav: way {kind} {name}: no ground";
                        continue;
                    }
                    NavMesh.CalculatePath(from, Middle(), mask, path);
                    yield return $"shipnav: way {kind} (mask {mask:X}) {name}: {path.status} {string.Join(" ", path.corners.Select(c => $"({c.x:0.0},{c.y:0.0},{c.z:0.0})"))}";
                }
            }
        }

        private static bool Ground(float x, float z, int mask, out Vector3 at)
        {
            at = default;
            if (!Physics.Raycast(new Vector3(x, 1f, z), Vector3.down, out var hit, 20f, StartOfRound.Instance.collidersAndRoomMaskAndDefault, QueryTriggerInteraction.Ignore) || !NavMesh.SamplePosition(hit.point, out var on, 4f, mask))
            {
                return false;
            }
            at = on.position;
            return true;
        }

        public static IEnumerator Walk(string kind, float x, float z, float seconds, Action<string> say)
        {
            var type = Resources.FindObjectsOfTypeAll<EnemyType>().FirstOrDefault(t => t.name.StartsWith(kind) && t.enemyPrefab != null);
            if (type == null || !Ground(x, z, RoundManager.Instance.GetLayermaskForEnemySizeLimit(type), out var from))
            {
                say($"shipwalk: no {kind} or no ground there");
                yield break;
            }
            RoundManager.Instance.SpawnEnemyGameObject(from, 0f, -1, type);
            yield return new WaitForSeconds(0.7f);
            var foe = Object.FindObjectsOfType<EnemyAI>().Where(e => e.enemyType == type).OrderBy(e => (e.transform.position - from).sqrMagnitude).First();
            foe.enabled = false;
            var room = StartOfRound.Instance.shipInnerRoomBounds.bounds;
            var to = Middle();
            foe.agent.speed = 6f;
            foe.agent.acceleration = 40f;
            foe.agent.isStopped = false;
            foe.agent.SetDestination(to);
            say($"shipwalk: {type.name} mask {foe.agent.areaMask:X} from {from:F1} to {to:F1}, door shut {StartOfRound.Instance.hangarDoorsClosed}, crosses links by itself {foe.agent.autoTraverseOffMeshLink}");
            string last = null;
            bool inside = false;
            for (float t = 0f; t < seconds; t += Time.deltaTime)
            {
                var at = foe.transform.position;
                string on = foe.agent.isOnOffMeshLink ? (foe.agent.currentOffMeshLinkData.offMeshLink != null ? foe.agent.currentOffMeshLinkData.offMeshLink.name : "a link") : null;
                if (on != last)
                {
                    say($"shipwalk: {t:0.0} s {(on != null ? "takes " + on : "leaves the link")} at {at:F1}");
                    last = on;
                }
                if (!inside && room.Contains(at + Vector3.up * 0.5f))
                {
                    inside = true;
                    say($"shipwalk: {t:0.0} s INSIDE the ship at {at:F1}, came {(on != null ? "over " + on : "on foot")}, door shut {StartOfRound.Instance.hangarDoorsClosed}");
                }
                if ((at - to).magnitude < 1.5f)
                {
                    break;
                }
                yield return null;
            }
            say($"shipwalk: ends at {foe.transform.position:F1}, {(foe.transform.position - to).magnitude:0.0} m from the middle, way {foe.agent.pathStatus}, inside {inside}");
            foe.GetComponent<Unity.Netcode.NetworkObject>().Despawn(true);
        }

        /// <summary>The local player goes to the foot of every ladder that starts on the ground, takes it as with the key and climbs it with W held.</summary>
        public static IEnumerator Climb(Action<string> say)
        {
            var p = World.PlayerWarp.Local;
            var ladders = StartOfRound.Instance.elevatorTransform.GetComponentsInChildren<InteractTrigger>()
                .Where(t => t.isLadder && t.bottomOfLadderPosition != null && t.bottomOfLadderPosition.position.y < 0f && t.topOfLadderPosition.position.y < 3f).ToList();
            say($"shipclimb: {ladders.Count} ladders from the ground");
            foreach (var l in ladders)
            {
                var away = l.bottomOfLadderPosition.position - l.topOfLadderPosition.position;
                away.y = 0f;
                var foot = l.bottomOfLadderPosition.position + away.normalized * 0.8f;
                if (!Physics.Raycast(new Vector3(foot.x, 0.5f, foot.z), Vector3.down, out var hit, 20f, StartOfRound.Instance.collidersAndRoomMaskAndDefault, QueryTriggerInteraction.Ignore))
                {
                    say("shipclimb: no ground at " + foot);
                    continue;
                }
                p.isInElevator = p.isInHangarShipRoom = false;
                World.PlayerWarp.WarpLocal(hit.point + Vector3.up * 0.1f, Quaternion.LookRotation(-away).eulerAngles.y, false, false);
                yield return new WaitForSeconds(1.2f);
                var eyes = p.gameplayCamera.transform;
                bool seen = Physics.Raycast(eyes.position, l.transform.position - eyes.position, out var look, 8f, ~0, QueryTriggerInteraction.Collide);
                float far = l.GetComponent<Collider>().bounds.SqrDistance(eyes.position);
                say($"shipclimb: at {p.transform.position:F1} on {hit.collider.name}, ladder {Mathf.Sqrt(far):0.0} m from the eyes (reach {p.grabDistance}), first thing towards it {(seen ? look.collider.name : "none")}, in the room {p.isInHangarShipRoom}");
                l.Interact(p.thisPlayerBody);
                yield return new WaitForSeconds(l.animationWaitTime + 0.3f);
                bool on = p.isClimbingLadder;
                if (!UnityEngine.InputSystem.Keyboard.current.enabled)
                {
                    UnityEngine.InputSystem.InputSystem.EnableDevice(UnityEngine.InputSystem.Keyboard.current);
                }
                float t = 0f;
                for (; t < 6f && p.isClimbingLadder; t += Time.deltaTime)
                {
                    UnityEngine.InputSystem.InputSystem.QueueStateEvent(UnityEngine.InputSystem.Keyboard.current, new UnityEngine.InputSystem.LowLevel.KeyboardState(UnityEngine.InputSystem.Key.W));
                    yield return null;
                }
                UnityEngine.InputSystem.InputSystem.QueueStateEvent(UnityEngine.InputSystem.Keyboard.current, new UnityEngine.InputSystem.LowLevel.KeyboardState());
                yield return new WaitForSeconds(1f);
                Physics.Raycast(p.transform.position + Vector3.up * 0.5f, Vector3.down, out var under, 3f, StartOfRound.Instance.collidersAndRoomMaskAndDefault, QueryTriggerInteraction.Ignore);
                say($"shipclimb: took it {on}, {t:0.0} s up, now at {p.transform.position:F1} standing on {(under.collider != null ? under.collider.name : "nothing")}, still climbing {p.isClimbingLadder}");
            }
        }

        /// <summary>How near the parts of the planet come to the ship while it lands or leaves (runs beside the other commands).</summary>
        public static IEnumerator Track(Action<string> say, float seconds)
        {
            var near = new System.Collections.Generic.Dictionary<string, (float gap, float at)>();
            for (float t = 0f; t < seconds; t += Time.deltaTime)
            {
                var root = StartOfRound.Instance.currentPlanetPrefab;
                if (root != null && root.activeInHierarchy)
                {
                    var ship = StartOfRound.Instance.elevatorTransform.position + Vector3.up * 2f;
                    foreach (var r in root.GetComponentsInChildren<Renderer>())
                    {
                        float gap = Vector3.Distance(r.transform.position, ship) - r.transform.lossyScale.x * (r.name == "Sleeper" || r.name.StartsWith("Moon1") ? 1f : 0.5f);
                        if (!near.TryGetValue(r.name, out var had) || gap < had.gap)
                        {
                            near[r.name] = (gap, t);
                        }
                    }
                }
                yield return null;
            }
            say("planettrack: " + string.Join(", ", near.Select(kv => $"{kv.Key} {kv.Value.gap:0} m after {kv.Value.at:0.0} s")));
        }

        private static IEnumerator Said(Action<string> say, Transform root, Light[] sun)
        {
            yield return new WaitForSeconds(0.5f);
            var ship = StartOfRound.Instance.elevatorTransform.position + Vector3.up * 2f;
            foreach (Transform part in root)
            {
                say($"planetpart: {part.name} at {part.position:F1} size {part.lossyScale.x:0.00} from the ship {Vector3.Distance(part.position, ship):0} m, ship lies {root.InverseTransformDirection((ship - part.position).normalized):F3} up {root.InverseTransformDirection(Vector3.up):F3} root turned {root.eulerAngles:F1} scale {root.lossyScale.x:0.00}");
            }
            foreach (var l in sun)
            {
                say($"planetsun: {l.name} {l.intensity:0.00} comes from {root.InverseTransformDirection(-l.transform.forward):F3}, world {-l.transform.forward:F2}");
            }
        }

        /// <summary>In orbit: which planet hangs there, and a place outside the hull that looks at it.</summary>
        public static string Planet(Action<string> say, string near, out Vector3 eye, out Vector2 look)
        {
            var sor = StartOfRound.Instance;
            var at = sor.currentPlanetPrefab != null ? sor.currentPlanetPrefab.transform.position : sor.planetContainer.position;
            var ship = sor.elevatorTransform.position;
            var to = (at - ship).normalized;
            eye = ship + to * 30f;
            var turn = Quaternion.LookRotation(at - eye).eulerAngles;
            look = new Vector2(turn.y, Mathf.DeltaAngle(0f, turn.x));
            var close = near != null && sor.currentPlanetPrefab != null ? sor.currentPlanetPrefab.transform.Find(near) : null;
            if (close != null)
            {
                // from the same side as the ship, but near enough to judge the picture
                eye = close.position + (ship - close.position).normalized * close.lossyScale.x * 4.5f;
                turn = Quaternion.LookRotation(close.position - eye).eulerAngles;
                look = new Vector2(turn.y, Mathf.DeltaAngle(0f, turn.x));
            }
            var parts = sor.currentPlanetPrefab != null ? sor.currentPlanetPrefab.GetComponentsInChildren<Renderer>().Where(r => r.enabled).Select(r => r.name + "/" + r.sharedMaterial?.name).ToArray() : new string[0];
            var root = sor.currentPlanetPrefab != null ? sor.currentPlanetPrefab.transform : sor.planetContainer;
            var sun = UnityEngine.Object.FindObjectsOfType<Light>().Where(l => l.type == LightType.Directional && l.isActiveAndEnabled).ToArray();
            World.PlayerWarp.Local.StartCoroutine(Said(say, root, sun));
            return $"shipplanet: {sor.currentLevel.PlanetName}: {(sor.currentPlanetPrefab != null ? sor.currentPlanetPrefab.name : "NONE")} at {at:F0}, on {sor.currentPlanetPrefab != null && sor.currentPlanetPrefab.activeInHierarchy}, {string.Join(" ", parts)}";
        }

        /// <summary>What the second baking lost or added, away from the ship: square metres and where.</summary>
        public static IEnumerable<string> Compare()
        {
            var env = GameObject.FindGameObjectWithTag("OutsideLevelNavMesh");
            var now = env.GetComponentsInChildren<NavMeshSurface>(true).First(s => s.enabled);
            var before = World.BigShip.Before;
            if (before == null)
            {
                yield return "shipcompare: never baked again here";
                yield break;
            }
            var after = now.navMeshData;
            var newOnes = Triangles();
            var clock = Stopwatch.StartNew();
            Swap(now, before);
            var oldOnes = Triangles();
            var added = Missing(newOnes);
            string nodesBefore = Joined();
            Swap(now, after);
            var lost = Missing(oldOnes);
            yield return $"shipcompare: {StartOfRound.Instance.currentLevel.PlanetName} on {now.name}: {oldOnes.Sum(t => t.size):0} m2 before, {newOnes.Sum(t => t.size):0} after; nodes joined to a neighbour before {nodesBefore}, after {Joined()} ({clock.ElapsedMilliseconds} ms)";
            foreach (var (what, set) in new[] { ("lost", lost), ("added", added) })
            {
                yield return $"shipcompare: {what} {set.Sum(t => t.size):0.0} m2: " + string.Join("  ", set.GroupBy(t => (Mathf.RoundToInt(t.at.x / 8f), Mathf.RoundToInt(t.at.z / 8f)))
                    .OrderByDescending(g => g.Sum(t => t.size)).Take(8).Select(g => $"{g.Sum(t => t.size):0.0} at {g.OrderByDescending(t => t.size).First().at:F1}"));
            }
        }

        private static void Swap(NavMeshSurface s, NavMeshData to)
        {
            s.RemoveData();
            s.navMeshData = to;
            s.AddData();
        }

        private static List<(Vector3 at, float size)> Triangles()
        {
            var mesh = NavMesh.CalculateTriangulation();
            var all = new List<(Vector3, float)>();
            for (int i = 0; i + 2 < mesh.indices.Length; i += 3)
            {
                Vector3 a = mesh.vertices[mesh.indices[i]], b = mesh.vertices[mesh.indices[i + 1]], c = mesh.vertices[mesh.indices[i + 2]], mid = (a + b + c) / 3f;
                bool ship = mid.x > -14f && mid.x < 18f && mid.z > -30f && mid.z < 2f;
                if (mid.y > -100f && !ship && mesh.areas[i / 3] != 1)
                {
                    all.Add((mid, Vector3.Cross(b - a, c - a).magnitude * 0.5f));
                }
            }
            return all;
        }

        private static List<(Vector3 at, float size)> Missing(List<(Vector3 at, float size)> of) => of.Where(t => !NavMesh.SamplePosition(t.at, out var h, 5f, -1) || new Vector2(h.position.x - t.at.x, h.position.z - t.at.z).magnitude > 0.5f).ToList(); // big triangles cut under or over the real ground

        // CalculatePath gives up on long ways: from each node to its three nearest
        private static string Joined()
        {
            var nodes = GameObject.FindGameObjectsWithTag("OutsideAINode").Select(n => NavMesh.SamplePosition(n.transform.position, out var h, 4f, -1) ? h.position : (Vector3?)null).ToList();
            var on = nodes.Where(n => n != null).Select(n => n.Value).ToList();
            var path = new NavMeshPath();
            int joined = on.Count(n => on.Where(o => o != n).OrderBy(o => (o - n).sqrMagnitude).Take(3).Any(o => NavMesh.CalculatePath(n, o, -1, path) && path.status == NavMeshPathStatus.PathComplete));
            return $"{joined}/{nodes.Count}";
        }

        public static string Bake()
        {
            var s = GameObject.FindGameObjectWithTag("OutsideLevelNavMesh")?.GetComponent<NavMeshSurface>();
            if (s == null)
            {
                return "shipbake: this moon has no surface";
            }
            var clock = Stopwatch.StartNew();
            s.BuildNavMesh();
            return $"shipbake: {s.name} in {clock.ElapsedMilliseconds} ms, voxel {s.voxelSize}, tile {s.tileSize}";
        }

        public static string Door(bool shut)
        {
            var sor = StartOfRound.Instance;
            var name = shut ? "StopButton" : "StartButton";
            var button = Object.FindObjectsOfType<InteractTrigger>().FirstOrDefault(t => Path(t.transform).Contains("HangarDoorButtonPanel") && Path(t.transform).Contains(name));
            if (button == null)
            {
                return "shipdoor: no button";
            }
            button.onInteract.Invoke(World.PlayerWarp.Local);
            return $"shipdoor: pressed {Path(button.transform)}, shut before {sor.hangarDoorsClosed}";
        }
    }
}

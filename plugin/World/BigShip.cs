using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using BepInEx.Bootstrap;
using HarmonyLib;
using Unity.AI.Navigation;
using UnityEngine;
using UnityEngine.AI;

namespace BowserMod.World
{
    /// <summary>
    /// Mods that make the ship bigger move the ways monsters take up to it. They look for them where the game's own moons keep them, and they count on
    /// the game baking the walking mesh again on landing, which it only does on moons with things strewn about. Ours have neither, so the small ship's
    /// floor and ladders stayed where they were: inside the bigger room, and dogs came up through the hull with the door shut.
    /// Only on our moons and only with such a mod; with the game's ship nothing of this runs. Every copy does it for itself, as the game does.
    /// </summary>
    [HarmonyPatch]
    internal static class BigShip
    {
        private const string TwoStoryGuid = "MelanieMelicious.2StoryShip", WiderGuid = "mborsh.WiderShipMod";

        // where the game's moons have these; the ship mods write the ends as seen from here
        private static readonly Dictionary<string, Vector3> Origins = new Dictionary<string, Vector3>
        {
            { "ShipLadder", new Vector3(7.47f, 1.03f, -8.74f) },
            { "ShipLadder2", new Vector3(-5.23f, 1.03f, -18.19f) },
            { "ShipLadder3", new Vector3(7.47f, 1.03f, -8.74f) },
        };

        // the ship once it stands on the ground
        private static readonly Vector3 Landed = new Vector3(1.27f, 0.28f, -7.5f);

        /// <summary>For tests: the walking mesh as it came with the moon.</summary>
        internal static NavMeshData Before { get; private set; }

        // Wider Ship leaves everything to the other one when both are there, and bakes by itself when it is alone
        private static bool TwoStory => Chainloader.PluginInfos.ContainsKey(TwoStoryGuid);

        private static bool Wider => Chainloader.PluginInfos.ContainsKey(WiderGuid);

        private static bool Ours(SelectableLevel level) => Halcyon.HcLevel.Is(level) || Vesper.VpLevel.Is(level) || Votive.VtLevel.Is(level)
            || Pyre.PyLevel.Is(level) || Pueblo.PbLevel.Is(level) || Gallifrey.GaLevel.Is(level);

        private static Transform Outside => GameObject.FindGameObjectWithTag("OutsideLevelNavMesh")?.transform;

        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        [HarmonyPatch(typeof(RoundManager), "FinishGeneratingLevel")]
        private static void LikeTheGame(RoundManager __instance)
        {
            if (!Ours(__instance.currentLevel) || !TwoStory && !Wider)
            {
                return;
            }
            var env = Outside;
            var links = env != null ? env.Find("OffMeshLinks") : null;
            var floor = env != null ? env.Find("PlayerShipNavmesh") : null;
            if (links == null || floor == null)
            {
                Plugin.Log.LogWarning("Bigger ship: this moon's ways up to the ship are not where they should be; left alone.");
                return;
            }
            var group = new GameObject("NavMeshColliders").transform;
            group.SetParent(env, false);
            links.SetParent(group, true);
            floor.SetParent(group, true);
            foreach (var link in links.GetComponentsInChildren<OffMeshLink>(true).Where(l => Origins.ContainsKey(l.name)).ToList())
            {
                Vector3 from = link.startTransform.position, to = link.endTransform.position;
                if (link.name == "ShipLadder3")
                {
                    link.transform.SetParent(floor, true);
                }
                link.transform.position = Origins[link.name];
                Put(link, from, to);
            }
        }

        [HarmonyPostfix]
        [HarmonyPriority(Priority.Last)]
        [HarmonyPatch(typeof(RoundManager), "SpawnOutsideHazards")]
        private static void AfterHazards(RoundManager __instance)
        {
            if (Ours(__instance.currentLevel) && TwoStory)
            {
                Settle();
            }
        }

        /// <summary>Pyre changed the ground after the landing step (rain sets in as the ship comes down): the new one needs the same care.</summary>
        internal static void GroundChanged()
        {
            if (TwoStory && Outside?.Find("NavMeshColliders") != null)
            {
                Settle();
            }
        }

        private static void Put(OffMeshLink link, Vector3 from, Vector3 to)
        {
            link.startTransform.position = from;
            link.endTransform.position = to;
            link.UpdatePositions();
        }

        /// <summary>The small ship's floor goes out of the walking mesh, and monsters climb where the ladders of the bigger ship really are.</summary>
        private static void Settle()
        {
            var env = Outside;
            var group = env != null ? env.Find("NavMeshColliders") : null;
            if (group == null)
            {
                return;
            }
            var clock = Stopwatch.StartNew();
            Bake(env);
            long took = clock.ElapsedMilliseconds;
            // the ladders as they will stand once the ship is down
            var ship = StartOfRound.Instance.elevatorTransform;
            var ladders = ship.GetComponentsInChildren<InteractTrigger>()
                .Where(t => t.isLadder && t.topOfLadderPosition != null && t.bottomOfLadderPosition != null)
                .Select(t => (top: Landed + ship.InverseTransformPoint(t.topOfLadderPosition.position), foot: Landed + ship.InverseTransformPoint(t.bottomOfLadderPosition.position)))
                .Where(l => l.foot.y < -0.3f && l.top.y > 0f && l.top.y < 2.5f).ToList(); // from the ground to the walkway, not the ones further up
            int set = 0;
            foreach (var link in group.GetComponentsInChildren<OffMeshLink>(true))
            {
                if (link.name == "ShipLadder3")
                {
                    link.activated = false; // up to a roof that is now a floor in the middle of the room
                    continue;
                }
                if (link.name != "ShipLadder" && link.name != "ShipLadder2" || ladders.Count == 0)
                {
                    continue;
                }
                var near = ladders.OrderBy(l => Flat(l.top - link.startTransform.position)).First();
                var away = near.foot - near.top;
                away.y = 0f;
                var foot = near.foot + away.normalized * 0.3f;
                var ground = Physics.RaycastAll(new Vector3(foot.x, 1f, foot.z), Vector3.down, 20f, StartOfRound.Instance.collidersAndRoomMaskAndDefault, QueryTriggerInteraction.Ignore)
                    .Where(h => h.collider.transform.IsChildOf(env)).OrderBy(h => h.distance).Select(h => (Vector3?)h.point).FirstOrDefault(); // never the ship itself
                if (ground != null && NavMesh.SamplePosition(ground.Value, out var on, 1.5f, -1))
                {
                    Put(link, new Vector3(near.top.x, 0.1f, near.top.z), on.position);
                    link.activated = true;
                    set++;
                }
                else
                {
                    link.activated = false;
                }
            }
            Plugin.Log.LogInfo($"Bigger ship: walking mesh of {StartOfRound.Instance.currentLevel.PlanetName} baked again in {took} ms, {set} of 2 ladders set ({ladders.Count} on the ship).");
        }

        private static float Flat(Vector3 v) => v.x * v.x + v.z * v.z;

        private static void Bake(Transform env)
        {
            if (!env.TryGetComponent<NavMeshSurface>(out var dry))
            {
                return;
            }
            Before = dry.navMeshData;
            var glass = env.Find("PY_GlassNav");
            if (glass == null || !glass.TryGetComponent<NavMeshSurface>(out var wet))
            {
                dry.BuildNavMesh();
                return;
            }
            // Pyre has two: on rainy days the lava is a floor. The second one knows only its result, so the first one bakes for both.
            var bed = env.Find("LavaBed");
            if (!wet.enabled)
            {
                dry.BuildNavMesh();
                return;
            }
            var kept = dry.navMeshData;
            Before = wet.navMeshData;
            bed?.gameObject.SetActive(false);
            dry.BuildNavMesh();
            bed?.gameObject.SetActive(true);
            wet.enabled = false;
            wet.navMeshData = dry.navMeshData;
            dry.navMeshData = kept;
            wet.enabled = true;
        }
    }
}

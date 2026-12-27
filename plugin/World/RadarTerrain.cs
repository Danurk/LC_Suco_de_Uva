using HarmonyLib;
using UnityEngine;

namespace BowserMod.World
{
    /// <summary>
    /// The terrain drawing on the ship's screen. The game looks for it only once, and when that look comes before the moon
    /// has finished loading it never tries again: the drawing then stays at the height it was built at and leaves the
    /// radar camera's reach as soon as the player is much higher or lower. Here it keeps looking until it finds it.
    /// </summary>
    [HarmonyPatch(typeof(ManualCameraRenderer), "Update")]
    internal static class RadarTerrain
    {
        private static float next;

        [HarmonyPostfix]
        private static void AfterUpdate(ManualCameraRenderer __instance)
        {
            if (__instance.contourMap != null || __instance.cam != __instance.mapCamera || Time.unscaledTime < next)
            {
                return;
            }
            next = Time.unscaledTime + 2f;
            var round = StartOfRound.Instance;
            if (round == null || round.inShipPhase)
            {
                return;
            }
            var map = GameObject.FindGameObjectWithTag("TerrainContourMap");
            if (map != null)
            {
                __instance.contourMap = map;
                Plugin.Log.LogInfo($"Radar: terrain map found late ({map.scene.name}).");
            }
        }
    }

    /// <summary>
    /// The drawing of our own interiors on the ship's screen lies a hand (on slopes up to half a metre) above the floor,
    /// and the dot of an item sits exactly where the item is: whatever is flat, like the toy train, had its dot under the
    /// drawing. From above nobody sees how high the drawing is, so it goes well below the floor.
    /// </summary>
    [HarmonyPatch(typeof(RoundManager), "FinishGeneratingLevel")]
    internal static class RadarSheets
    {
        private const int LayerMapRadar = 14;
        private const float Down = 0.6f;

        [HarmonyPostfix]
        private static void AfterGenerated()
        {
            var dungeon = Object.FindObjectOfType<DunGen.Dungeon>();
            if (dungeon == null)
            {
                return;
            }
            int n = 0;
            foreach (var r in dungeon.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (r.gameObject.layer == LayerMapRadar && r.name.StartsWith("MapRadar"))
                {
                    r.transform.position += Vector3.down * Down;
                    n++;
                }
            }
            if (n > 0)
            {
                Plugin.Log.LogInfo($"Radar: {n} pieces of the interior's drawing laid under the floor, so every item's dot shows.");
            }
        }
    }
}

using GameNetcodeStuff;
using HarmonyLib;
using UnityEngine;

namespace BowserMod.Votive
{
    /// <summary>
    /// The game lets go of an item at the feet of whoever drops it, so in front of the altar it would land on the floor. Whoever looks at the altar
    /// lays the item on it, where they look. No prompt: the paintings in the hall show what to do.
    /// </summary>
    [HarmonyPatch]
    internal static class VtAltar
    {
        private static Vector3? spot;

        [HarmonyPatch(typeof(PlayerControllerB), nameof(PlayerControllerB.DiscardHeldObject)), HarmonyPrefix]
        private static void Before(PlayerControllerB __instance, bool placeObject)
        {
            spot = !placeObject && __instance.IsOwner && __instance.currentlyHeldObjectServer != null && VtIdol.Aimed(__instance, out var at) ? at : (Vector3?)null;
        }

        [HarmonyPatch(typeof(PlayerControllerB), nameof(PlayerControllerB.DiscardHeldObject)), HarmonyFinalizer]
        private static void After() => spot = null;

        [HarmonyPatch(typeof(GrabbableObject), nameof(GrabbableObject.GetItemFloorPosition)), HarmonyPrefix]
        private static bool Floor(GrabbableObject __instance, ref Vector3 __result)
        {
            if (!spot.HasValue)
            {
                return true;
            }
            __result = spot.Value + Vector3.up * (0.04f + __instance.itemProperties.verticalOffset);
            return false;
        }
    }
}

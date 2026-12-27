using HarmonyLib;
using UnityEngine;

namespace BowserMod.Gallifrey
{
    /// <summary>
    /// The long day of Gallifrey: dunes, a bridge, a city and a temple lie between the ship and the door, so the clock runs
    /// slower there. Same way as the long night of Respite (VpNight): every machine follows the same rule, the host's own time
    /// sync corrects the rest. Deadline and creatures count in clock time, so the longer day costs nothing and brings no extra waves.
    /// </summary>
    internal static class GaClock
    {
        [HarmonyPatch(typeof(TimeOfDay), nameof(TimeOfDay.MoveGlobalTime))]
        private static class Clock
        {
            private static void Prefix(TimeOfDay __instance, out float __state)
            {
                __state = __instance.globalTimeSpeedMultiplier;
                // after a vote to leave early the clock goes back to normal, or the vote would take twice as long
                bool leavingEarly = __instance.shipLeavingAlertCalled && __instance.shipLeaveAutomaticallyTime < 0.99f;
                if (GaLevel.Is(__instance.currentLevel) && !leavingEarly && !StartOfRound.Instance.shipIsLeaving)
                {
                    __instance.globalTimeSpeedMultiplier = __state / Mathf.Clamp(ModConfig.GallifreyDayLength.Value, 1f, 3f);
                }
            }

            private static void Finalizer(TimeOfDay __instance, float __state) => __instance.globalTimeSpeedMultiplier = __state;
        }
    }
}

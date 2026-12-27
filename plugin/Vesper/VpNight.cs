using System;
using HarmonyLib;
using UnityEngine;

namespace BowserMod.Vesper
{
    /// <summary>
    /// The long night of the hospital moon. The game's clock is slowed down once it gets dark, so the way back to the ship
    /// happens at night, while the ship still leaves at midnight. Every machine runs the same clock from the same rule and the
    /// host's own time sync corrects the rest, so nothing extra goes over the network. The deadline counts in clock time and
    /// the monsters come by the hour, so a longer night costs no day and brings no extra waves: they are just out there for longer.
    /// </summary>
    internal static class VpNight
    {
        /// Test only: apply the rule on any moon.
        public static bool Force;

        public static bool Here
        {
            get
            {
                if (Force)
                {
                    return true;
                }
                var level = TimeOfDay.Instance != null ? TimeOfDay.Instance.currentLevel : null;
                return VpLevel.Is(level);
            }
        }

        /// How fast the clock runs at this time of day: 1 = normal.
        public static float Rate(float t)
        {
            float x = Mathf.Clamp01((t - (VpLook.Night - 0.04f)) / 0.05f);
            return Mathf.Lerp(1f, 1f / Mathf.Clamp(ModConfig.RespiteNightLength.Value, 1f, 4f), x * x * (3f - 2f * x));
        }

        [HarmonyPatch(typeof(TimeOfDay), nameof(TimeOfDay.MoveGlobalTime))]
        private static class Clock
        {
            private static void Prefix(TimeOfDay __instance, out float __state)
            {
                __state = __instance.globalTimeSpeedMultiplier;
                // after the crew votes to leave early the clock goes back to normal, so the vote does not take twice as long
                bool leavingEarly = __instance.shipLeavingAlertCalled && __instance.shipLeaveAutomaticallyTime < 0.99f;
                if (Here && !leavingEarly && !StartOfRound.Instance.shipIsLeaving)
                {
                    __instance.globalTimeSpeedMultiplier = __state * Rate(__instance.normalizedTimeOfDay);
                }
            }

            private static void Finalizer(TimeOfDay __instance, float __state) => __instance.globalTimeSpeedMultiplier = __state;
        }
    }
}

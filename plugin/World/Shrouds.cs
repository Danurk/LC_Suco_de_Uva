using System;
using HarmonyLib;

namespace BowserMod.World
{
    /// <summary>
    /// The kidnapper fox lives in vain shrouds. On some mornings, drawn from the day's seed, they start to grow on the island and around the hospital;
    /// after that the game keeps them and lets them spread like on its own moons, until somebody clears them. Only the host decides: the game sends the
    /// amount to the others together with the seed.
    /// </summary>
    [HarmonyPatch(typeof(StartOfRound), nameof(StartOfRound.SetPlanetsMold))]
    internal static class Shrouds
    {
        [HarmonyPostfix]
        private static void AfterMold(StartOfRound __instance)
        {
            if (!Net.IsHost)
            {
                return;
            }
            Sow(Halcyon.HcLevel.Level, __instance.randomMapSeed + 11301, ModConfig.HalcyonFoxChance.Value, 4, 7);
            Sow(Vesper.VpLevel.Level, __instance.randomMapSeed + 14661, ModConfig.RespiteFoxChance.Value, 6, 8); // fewer rounds often leave too few for her here
        }

        private static void Sow(SelectableLevel level, int seed, float chance, int least, int most)
        {
            if (level == null || level.moldSpreadIterations > 0)
            {
                return;
            }
            var dice = new Random(seed);
            if (dice.NextDouble() < chance)
            {
                level.moldSpreadIterations = dice.Next(least, most + 1);
                level.moldStartPosition = -1;
                Plugin.Log.LogInfo($"{level.PlanetName}: vain shroud today ({level.moldSpreadIterations} iterations), the kidnapper fox may show up.");
            }
        }
    }
}

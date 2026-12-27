using System.Collections.Generic;
using System.Linq;
using HarmonyLib;

namespace BowserMod.World
{
    /// <summary>
    /// The game rolls its outdoor monsters several times a day, so any weight worth its name put an Old Bird on our moons nearly every day. Here the day
    /// is drawn first, and on a day with one there is one. The game's own moons are left as they are. Host only, like the roll itself.
    /// </summary>
    [HarmonyPatch(typeof(RoundManager), nameof(RoundManager.PredictAllOutsideEnemies))]
    internal static class OldBirds
    {
        private static readonly Dictionary<SpawnableEnemyWithRarity, int> weights = new Dictionary<SpawnableEnemyWithRarity, int>();
        private static int most = -1;

        internal static bool Ours(SelectableLevel l) => Halcyon.HcLevel.Is(l) || Vesper.VpLevel.Is(l) || Votive.VtLevel.Is(l) || Pyre.PyLevel.Is(l) || Pueblo.PbLevel.Is(l) || Gallifrey.GaLevel.Is(l);

        [HarmonyPrefix]
        private static void Draw(RoundManager __instance, ref int ___increasedOutsideEnemySpawnRateIndex)
        {
            var level = __instance.currentLevel;
            if (!__instance.IsServer || level == null)
            {
                return;
            }
            var type = StartOfRound.Instance.levels.Where(l => l != null).SelectMany(l => l.OutsideEnemies).Select(e => e?.enemyType).FirstOrDefault(t => t != null && t.name == "RadMech");
            if (type == null)
            {
                return;
            }
            most = most < 0 ? type.MaxCount : most;
            type.MaxCount = most;
            int at = level.OutsideEnemies.FindIndex(e => e != null && e.enemyType == type);
            if (at < 0 || !Ours(level))
            {
                return;
            }
            var bird = level.OutsideEnemies[at];
            if (!weights.TryGetValue(bird, out int weight))
            {
                weights[bird] = weight = bird.rarity;
            }
            bool today = new System.Random(StartOfRound.Instance.randomMapSeed + 7717).Next(100) < ModConfig.OldBirdDays.Value;
            bird.rarity = today ? UnityEngine.Mathf.Max(weight, 40) : 0;
            type.MaxCount = 1;
            if (!today && ___increasedOutsideEnemySpawnRateIndex == at)
            {
                ___increasedOutsideEnemySpawnRateIndex = -1;
            }
            Plugin.Log.LogInfo($"Old Birds: {(today ? "one may come today" : "none today")} on {level.PlanetName}.");
        }
    }
}

using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace BowserMod.Vesper
{
    /// <summary>
    /// It rains often on 146 Respite: the chance is the host's setting, the roll comes from the day's seed, so every player
    /// gets the same weather. The eclipse is rolled here too: the game's own first roll can differ between host and guest,
    /// because a guest does not know the deadline yet. Quicksand never forms on asphalt, planks or floors.
    /// </summary>
    [HarmonyPatch]
    internal static class VpWeather
    {
        private static readonly HashSet<string> Soft = new HashSet<string> { "Grass", "Dirt", "Gravel", "Snow" };

        public static bool Wet
        {
            get
            {
                var w = TimeOfDay.Instance != null ? TimeOfDay.Instance.currentLevelWeather : LevelWeatherType.None;
                return w == LevelWeatherType.Rainy || w == LevelWeatherType.Stormy || w == LevelWeatherType.Flooded;
            }
        }

        [HarmonyPostfix]
        [HarmonyPriority(Priority.Last)]
        [HarmonyPatch(typeof(StartOfRound), nameof(StartOfRound.SetPlanetsWeather))]
        private static void AfterWeather(StartOfRound __instance) => Roll(__instance);

        private const double EclipseChance = 0.06;

        public static LevelWeatherType Pick(int seed)
        {
            var random = new System.Random(seed + 146);
            double sky = random.NextDouble() * 100.0;
            int rain = Mathf.Clamp(ModConfig.RespiteRainChance.Value, 0, 100);
            return random.NextDouble() < EclipseChance ? LevelWeatherType.Eclipsed
                : sky < rain ? LevelWeatherType.Rainy
                : sky < rain + ModConfig.RespiteFogChance.Value ? LevelWeatherType.Foggy : LevelWeatherType.None;
        }

        /// <summary>
        /// The game's own foggy weather in its thickest form: it never lets anybody see less far than 4, and draws up to the second number.
        /// </summary>
        public static void AddFog(SelectableLevel level)
        {
            if (level.randomWeathers == null || level.randomWeathers.All(w => w.weatherType != LevelWeatherType.Foggy))
            {
                level.randomWeathers = (level.randomWeathers ?? new RandomWeatherWithVariables[0]).Append(new RandomWeatherWithVariables
                {
                    weatherType = LevelWeatherType.Foggy, weatherVariable = 4, weatherVariable2 = 5, weatherVariableColor = new Color(0.62f, 0.56f, 0.58f),
                }).ToArray();
            }
        }

        private static void Roll(StartOfRound sor)
        {
            var level = sor != null && sor.levels != null ? sor.levels.FirstOrDefault(VpLevel.Is) : null;
            if (level == null || level.overrideWeather)
            {
                return;
            }
            level.currentWeather = Pick(sor.randomMapSeed);
            Plugin.Log.LogInfo($"Respite: weather of the day {level.currentWeather} (rain {ModConfig.RespiteRainChance.Value}%, fog {ModConfig.RespiteFogChance.Value}%, seed {sor.randomMapSeed}).");
        }

        /// <summary>A client rolls before the host's settings arrive: once they are here, roll again.</summary>
        public static void HostSettingsArrived()
        {
            var sor = StartOfRound.Instance;
            if (sor == null || !sor.inShipPhase)
            {
                return;
            }
            Roll(sor);
            if (VpLevel.Is(sor.currentLevel))
            {
                sor.SetMapScreenInfoToCurrentLevel();
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(RoundManager), "SpawnOutsideHazards")]
        private static void AfterHazards(RoundManager __instance)
        {
            if (!VpLevel.Is(__instance.currentLevel) || __instance.quicksandPrefab == null || __instance.mapPropsContainer == null)
            {
                return;
            }
            // asphalt, planks and floors do not swallow anybody: such a patch moves to the nearest open ground, the same for everyone
            int kept = 0, moved = 0, gone = 0, n = 0;
            foreach (var t in __instance.mapPropsContainer.transform.Cast<Transform>().Where(t => t.name.StartsWith(__instance.quicksandPrefab.name)).ToList())
            {
                var random = new System.Random(StartOfRound.Instance.randomMapSeed + 7919 * ++n);
                var from = t.position;
                if (OnSoftGround(from, out _))
                {
                    kept++;
                    continue;
                }
                bool found = false;
                for (int i = 0; i < 24 && !found; i++)
                {
                    float angle = (float)random.NextDouble() * Mathf.PI * 2f, far = Mathf.Lerp(7f, 26f, i / 23f);
                    found = OnSoftGround(from + new Vector3(Mathf.Cos(angle) * far, 0f, Mathf.Sin(angle) * far), out var ground);
                    if (found)
                    {
                        t.position = ground + Vector3.up;
                        moved++;
                    }
                }
                if (!found)
                {
                    gone++;
                    Object.Destroy(t.gameObject);
                }
            }
            if (n > 0)
            {
                Plugin.Log.LogInfo($"Respite: quicksand {kept} where it was, {moved} moved to soft ground, {gone} removed.");
            }
        }

        /// <summary>The whole patch lies on earth, about level, with open sky above: not only its middle.</summary>
        private static bool OnSoftGround(Vector3 at, out Vector3 ground)
        {
            ground = at;
            float low = float.MaxValue, high = float.MinValue;
            foreach (var o in new[] { Vector3.zero, Vector3.forward, Vector3.back, Vector3.left, Vector3.right })
            {
                if (!Physics.Raycast(at + o * 2.2f + Vector3.up * 14f, Vector3.down, out var hit, 30f, 1 << 8 | 1 << 11, QueryTriggerInteraction.Ignore) || !Soft.Contains(hit.collider.tag))
                {
                    return false;
                }
                low = Mathf.Min(low, hit.point.y);
                high = Mathf.Max(high, hit.point.y);
                if (o == Vector3.zero)
                {
                    ground = hit.point;
                }
            }
            return high - low < 1.1f && Mathf.Abs(ground.y - at.y) < 5f && UnityEngine.AI.NavMesh.SamplePosition(ground, out _, 1.2f, UnityEngine.AI.NavMesh.AllAreas);
        }
    }
}

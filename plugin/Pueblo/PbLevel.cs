using System.Collections.Generic;
using System.Linq;
using BowserMod.Halcyon;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace BowserMod.Pueblo
{
    /// <summary>
    /// The moon 104 Pueblo: the village, the farm and the church of Resident Evil 4 (from the user's own copy), empty, on the way to a facility behind the church.
    /// Scene and data come from pueblo.lethalbundle + puebloscene.lethalbundle (made in unity/) through LethalLevelLoader; the game's own
    /// monsters, scrap and hazards are copied here from the original moons.
    /// </summary>
    [HarmonyPatch]
    internal static class PbLevel
    {
        public const string SceneName = "PuebloLevel";

        public static SelectableLevel Level;

        public static void Register()
        {
            PbFolk.RegisterMessages();
            SceneManager.sceneLoaded += (scene, mode) =>
            {
                if (scene.name == SceneName)
                {
                    PbMoon.Create(scene);
                }
            };
        }

        public static bool Is(SelectableLevel level) => level != null && level.sceneName == SceneName;

        /// <summary>Before LethalLevelLoader builds its lists (priority 200).</summary>
        [HarmonyPrefix]
        [HarmonyPriority(Priority.High)]
        [HarmonyPatch(typeof(StartOfRound), "Awake")]
        private static void BeforeAwake(StartOfRound __instance)
        {
            try
            {
                Fill(__instance);
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogError("Pueblo: could not prepare the level: " + e);
            }
        }

        private static void Fill(StartOfRound sor)
        {
            Level = Resources.FindObjectsOfTypeAll<SelectableLevel>().FirstOrDefault(Is);
            if (Level == null)
            {
                Plugin.Log.LogInfo("Pueblo: level not found (is LethalLevelLoader installed, with pueblo.lethalbundle next to the mod?).");
                return;
            }
            var vanilla = sor.levels.Where(l => l != null && !Is(l) && !HcLevel.Is(l) && !Vesper.VpLevel.Is(l) && !Votive.VtLevel.Is(l) && !Pyre.PyLevel.Is(l) && !Gallifrey.GaLevel.Is(l)).ToList();
            var manor = HcLevel.Find(vanilla, "RendLevel") ?? vanilla[0];
            var rich = HcLevel.Find(vanilla, "DineLevel") ?? manor;

            // nobody lives here any more: birds and bees by day, what hunts by ear and what stands taller than the trees by night
            Level.OutsideEnemies = HcLevel.Pick(vanilla, ("MouthDog", 60), ("ForestGiant", 45), ("BaboonHawk", 25));
            Level.DaytimeEnemies = HcLevel.Pick(vanilla, ("Doublewing", 60), ("RedLocustBees", 30), ("DocileLocustBees", 25));
            Level.Enemies = manor.Enemies.Where(e => e != null && e.enemyType != null).Select(e => new SpawnableEnemyWithRarity(e.enemyType, e.rarity)).ToList();
            Level.enemySpawnChanceThroughoutDay = manor.enemySpawnChanceThroughoutDay;

            var scrap = new Dictionary<Item, int>();
            foreach (var s in rich.spawnableScrap.Concat(manor.spawnableScrap))
            {
                if (s != null && s.spawnableItem != null && s.rarity > 0)
                {
                    scrap[s.spawnableItem] = scrap.TryGetValue(s.spawnableItem, out int r) ? Mathf.Max(r, s.rarity) : s.rarity;
                }
            }
            Level.spawnableScrap = scrap.Select(kv => new SpawnableItemWithRarity(kv.Key, kv.Value)).ToList();
            Level.indoorMapHazards = manor.indoorMapHazards;
            Level.spawnableMapObjects = manor.spawnableMapObjects ?? new SpawnableMapObject[0];
            Level.spawnableOutsideObjects = new SpawnableOutsideObjectWithRarity[0];
            Level.levelAmbienceClips = manor.levelAmbienceClips;
            HcLevel.FixPlanet(Level, vanilla);
            Plugin.Log.LogInfo($"Pueblo: {Level.OutsideEnemies.Count} outside, {Level.Enemies.Count} inside enemies, {Level.spawnableScrap.Count} scrap types.");
        }
    }
}

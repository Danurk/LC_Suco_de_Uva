using System.Collections.Generic;
using System.Linq;
using BowserMod.Halcyon;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace BowserMod.Pyre
{
    /// <summary>
    /// The moon 132 Pyre: glowing pits, a viaduct over a river of lava, a fortress and a low road the lava swallows in the evening.
    /// Scene and data come from pyre.lethalbundle + pyrescene.lethalbundle (made in unity/) through LethalLevelLoader; the game's own
    /// monsters, scrap and hazards are copied here from the original moons.
    /// </summary>
    [HarmonyPatch]
    internal static class PyLevel
    {
        public const string SceneName = "PyreLevel";

        public static SelectableLevel Level;

        public static void Register()
        {
            PyMachines.RegisterMessages();
            PyChoir.RegisterMessages();
            PySol.RegisterMessages();
            PyMass.RegisterMessages();
            PyCinder.Register();
            PenanceBell.RegisterMessages();
            SceneManager.sceneLoaded += (scene, mode) =>
            {
                if (scene.name == SceneName)
                {
                    PyMoon.Create(scene);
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
                Plugin.Log.LogError("Pyre: could not prepare the level: " + e);
            }
        }

        /// <summary>Rain on other moons softens the ground to quicksand; here it falls on rock and glass.</summary>
        [HarmonyPostfix]
        [HarmonyPatch(typeof(RoundManager), "SpawnOutsideHazards")]
        private static void NoQuicksand(RoundManager __instance)
        {
            if (!Is(__instance.currentLevel) || __instance.quicksandPrefab == null || __instance.mapPropsContainer == null)
            {
                return;
            }
            foreach (var t in __instance.mapPropsContainer.transform.Cast<Transform>().Where(t => t.name.StartsWith(__instance.quicksandPrefab.name)).ToList())
            {
                Object.Destroy(t.gameObject);
            }
        }

        private static void Fill(StartOfRound sor)
        {
            Level = Resources.FindObjectsOfTypeAll<SelectableLevel>().FirstOrDefault(Is);
            if (Level == null)
            {
                Plugin.Log.LogInfo("Pyre: level not found (is LethalLevelLoader installed, with pyre.lethalbundle next to the mod?).");
                return;
            }
            var vanilla = sor.levels.Where(l => l != null && !Is(l) && !HcLevel.Is(l) && !Vesper.VpLevel.Is(l) && !Votive.VtLevel.Is(l) && !Pueblo.PbLevel.Is(l) && !Gallifrey.GaLevel.Is(l)).ToList();
            var titan = HcLevel.Find(vanilla, "TitanLevel") ?? vanilla[0];
            var rich = HcLevel.Find(vanilla, "ArtificeLevel") ?? titan;

            // machines that were left walking, the birds that follow them, what hunts by ear at night and what sees over the rocks
            Level.OutsideEnemies = HcLevel.Pick(vanilla, ("RadMech", 55), ("MouthDog", 50), ("BaboonHawk", 40), ("ForestGiant", 35));
            Level.DaytimeEnemies = new List<SpawnableEnemyWithRarity>();
            Level.Enemies = titan.Enemies.Where(e => e != null && e.enemyType != null).Select(e => new SpawnableEnemyWithRarity(e.enemyType, e.rarity)).ToList();
            Level.enemySpawnChanceThroughoutDay = titan.enemySpawnChanceThroughoutDay;

            var scrap = new Dictionary<Item, int>();
            foreach (var s in rich.spawnableScrap.Concat(titan.spawnableScrap))
            {
                if (s != null && s.spawnableItem != null && s.rarity > 0)
                {
                    scrap[s.spawnableItem] = scrap.TryGetValue(s.spawnableItem, out int r) ? Mathf.Max(r, s.rarity) : s.rarity;
                }
            }
            Level.spawnableScrap = scrap.Select(kv => new SpawnableItemWithRarity(kv.Key, kv.Value)).ToList();
            Level.indoorMapHazards = titan.indoorMapHazards;
            Level.spawnableMapObjects = titan.spawnableMapObjects ?? new SpawnableMapObject[0];
            Level.spawnableOutsideObjects = new SpawnableOutsideObjectWithRarity[0];
            Level.levelAmbienceClips = titan.levelAmbienceClips;
            PyHell.Fill();
            HcLevel.FixPlanet(Level, vanilla);
            Plugin.Log.LogInfo($"Pyre: {Level.OutsideEnemies.Count} outside, {Level.Enemies.Count} inside enemies, {Level.spawnableScrap.Count} scrap types.");
        }
    }
}

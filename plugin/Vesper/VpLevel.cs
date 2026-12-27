using System.Collections.Generic;
using System.Linq;
using BowserMod.Halcyon;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace BowserMod.Vesper
{
    /// <summary>
    /// The moon 146 Respite ("Vesper" is only its code name): field, road, ravine, foggy town and the hospital. Scene and data
    /// come from respite.lethalbundle + respitescene.lethalbundle (made in unity/) through LethalLevelLoader. What a bundle
    /// cannot hold (the game's own monsters, scrap, hazards, orbit animation) is copied here from the original moons.
    /// </summary>
    [HarmonyPatch]
    internal static class VpLevel
    {
        public const string SceneName = "VesperLevel";

        public static SelectableLevel Level;

        public static void Register()
        {
            VpMachines.RegisterMessages();
            VpPatients.RegisterMessages();
            VpPale.RegisterMessages();
            SceneManager.sceneLoaded += (scene, mode) =>
            {
                if (scene.name == SceneName)
                {
                    VpMoon.Create(scene);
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
                Plugin.Log.LogError("Respite: could not prepare the level: " + e);
            }
        }

        private const int InsidePower = 14, OutsidePower = 9, OutsidePowerWithHim = 5;
        private static readonly Dictionary<SpawnableEnemyWithRarity, int> usual = new Dictionary<SpawnableEnemyWithRarity, int>();

        /// <summary>
        /// Host, every landing: an ordinary hard moon. On a day with the Orderly inside it is half as busy at night and there is hardly ever
        /// the one that must be stared at; how many others may be inside then: <see cref="Crowd"/>.
        /// </summary>
        public static void Day(bool orderly)
        {
            foreach (var e in Level.Enemies)
            {
                // other mods add monsters of their own to the list (DawnLib does): those keep the weight they came with
                if (usual.TryGetValue(e, out int weight))
                {
                    e.rarity = orderly && e.enemyType.name == "SpringMan" ? Mathf.CeilToInt(weight * 0.2f) : weight;
                }
            }
            Level.maxOutsideEnemyPowerCount = orderly ? OutsidePowerWithHim : OutsidePower;
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(RoundManager), "RefreshEnemiesList")]
        private static void BeforeRefresh(RoundManager __instance)
        {
            if (Level != null && Is(__instance.currentLevel))
            {
                Day(false);
            }
        }

        /// <summary>Other monsters inside right now, with those still in the vents and the mod's own runner.</summary>
        public static int Others => RoundManager.Instance.SpawnedEnemies.Count(e => e != null && !e.isEnemyDead && !e.isOutside && !e.enemyType.isOutsideEnemy && !e.enemyType.isDaytimeEnemy)
            + (RoundManager.Instance.allEnemyVents?.Count(v => v != null && v.occupied) ?? 0) + (Umamusume.KitasanBlack.Instance != null ? 1 : 0);

        /// <summary>Host: with the Orderly in the building there is room for only a few others.</summary>
        public static bool Crowd => VpPale.Instance != null && Others >= Mathf.Max(0, ModConfig.PaleOneCompany.Value);

        [HarmonyPrefix]
        [HarmonyPatch(typeof(RoundManager), "AssignRandomEnemyToVent")]
        private static bool NoMore(ref bool __result)
        {
            if (!Crowd)
            {
                return true;
            }
            __result = false;
            return false;
        }

        private static void Fill(StartOfRound sor)
        {
            Level = Resources.FindObjectsOfTypeAll<SelectableLevel>().FirstOrDefault(Is);
            if (Level == null)
            {
                Plugin.Log.LogInfo("Respite: level not found (is LethalLevelLoader installed, with respite.lethalbundle next to the mod?).");
                return;
            }
            var vanilla = sor.levels.Where(l => l != null && !Is(l) && !HcLevel.Is(l) && !Votive.VtLevel.Is(l) && !Pyre.PyLevel.Is(l) && !Pueblo.PbLevel.Is(l) && !Gallifrey.GaLevel.Is(l)).ToList();
            var rend = HcLevel.Find(vanilla, "RendLevel") ?? vanilla[0];
            var dine = HcLevel.Find(vanilla, "DineLevel") ?? rend;
            var vow = HcLevel.Find(vanilla, "VowLevel") ?? rend;

            // by day only birds and bees; what walks the road at night hunts by ear or stands taller than the fog
            Level.OutsideEnemies = HcLevel.Pick(vanilla, ("MouthDog", 70), ("ForestGiant", 32), ("RadMech", 10));
            Level.DaytimeEnemies = HcLevel.Pick(vanilla, ("Doublewing", 60), ("RedLocustBees", 25), ("DocileLocustBees", 25));
            Level.Enemies = rend.Enemies.Where(e => e != null && e.enemyType != null).Select(e => new SpawnableEnemyWithRarity(e.enemyType, e.rarity)).ToList();
            HcLevel.Weigh(Level, "Cadaver Growths", 100); // the user's number: common in the hospital, 6 on Rend
            usual.Clear();
            foreach (var e in Level.Enemies)
            {
                usual[e] = e.rarity;
            }
            Level.enemySpawnChanceThroughoutDay = rend.enemySpawnChanceThroughoutDay;
            Level.maxEnemyPowerCount = InsidePower;
            Level.canSpawnMold = true; // vain shrouds, and the kidnapper fox that lives in them (World.Shrouds)
            Day(false);

            var scrap = new Dictionary<Item, int>();
            foreach (var s in rend.spawnableScrap.Concat(dine.spawnableScrap))
            {
                if (s != null && s.spawnableItem != null && s.rarity > 0)
                {
                    scrap[s.spawnableItem] = scrap.TryGetValue(s.spawnableItem, out int r) ? Mathf.Max(r, s.rarity) : s.rarity;
                }
            }
            Level.spawnableScrap = scrap.Select(kv => new SpawnableItemWithRarity(kv.Key, kv.Value)).ToList();
            Level.indoorMapHazards = rend.indoorMapHazards;
            Level.spawnableMapObjects = rend.spawnableMapObjects ?? new SpawnableMapObject[0];
            Level.spawnableOutsideObjects = new SpawnableOutsideObjectWithRarity[0];
            Level.levelAmbienceClips = vow.levelAmbienceClips;
            VpWeather.AddFog(Level);
            VpWard.Fill();
            HcLevel.FixPlanet(Level, vanilla);
            Plugin.Log.LogInfo($"Respite: {Level.OutsideEnemies.Count}+{Level.DaytimeEnemies.Count} outside, {Level.Enemies.Count} inside enemies (power {Level.maxEnemyPowerCount} in, {Level.maxOutsideEnemyPowerCount} out), {Level.spawnableScrap.Count} scrap types.");
        }
    }
}

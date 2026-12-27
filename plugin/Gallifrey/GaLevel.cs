using System.Collections.Generic;
using System.Linq;
using BowserMod.Halcyon;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace BowserMod.Gallifrey
{
    /// <summary>
    /// The moon 63 Gallifrey: dunes, a gorge, a bridge over an abyss of cloud, and the city in its crater with the TARDIS on top of the middle building.
    /// Scene and data come from galli.lethalbundle + galliscene.lethalbundle (made in unity/) through LethalLevelLoader; the game's own
    /// monsters, scrap and hazards are copied here from the original moons.
    /// </summary>
    [HarmonyPatch]
    internal static class GaLevel
    {
        public const string SceneName = "GalliLevel";

        /// <summary>Where the bridge begins; west of it there is no sand any more.</summary>
        internal const float Edge = -388f;

        public static SelectableLevel Level;

        public static void Register()
        {
            SceneManager.sceneLoaded += (scene, mode) =>
            {
                if (scene.name == SceneName)
                {
                    GaMoon.Create(scene);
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
                Plugin.Log.LogError("Gallifrey: could not prepare the level: " + e);
            }
        }

        private static void Fill(StartOfRound sor)
        {
            Level = Resources.FindObjectsOfTypeAll<SelectableLevel>().FirstOrDefault(Is);
            if (Level == null)
            {
                Plugin.Log.LogInfo("Gallifrey: level not found (is LethalLevelLoader installed, with galli.lethalbundle next to the mod?).");
                return;
            }
            var vanilla = sor.levels.Where(l => l != null && !Is(l) && !HcLevel.Is(l) && !Vesper.VpLevel.Is(l) && !Votive.VtLevel.Is(l) && !Pyre.PyLevel.Is(l) && !Pueblo.PbLevel.Is(l)).ToList();
            var manor = HcLevel.Find(vanilla, "RendLevel") ?? vanilla[0];
            var rich = HcLevel.Find(vanilla, "DineLevel") ?? manor;

            // the desert belongs to what lives under the sand, the streets to what hunts by ear, to the giants and to the old guards that still walk their rounds
            Level.OutsideEnemies = HcLevel.Pick(vanilla, ("SandWorm", 45), ("MouthDog", 60), ("ForestGiant", 40), ("RadMech", 22));
            Level.DaytimeEnemies = HcLevel.Pick(vanilla, ("Doublewing", 60), ("RedLocustBees", 20), ("DocileLocustBees", 30));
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
            Plugin.Log.LogInfo($"Gallifrey: {Level.OutsideEnemies.Count} outside, {Level.Enemies.Count} inside enemies, {Level.spawnableScrap.Count} scrap types.");
        }

        /// <summary>Usual rarity of the coil-head here; with the Cloisters inside there are none: the angels are what does not move while you look.</summary>
        private static int coilUsual = -1;

        public static void CoilHeads(bool on)
        {
            var coil = Level != null ? Level.Enemies.FirstOrDefault(e => e.enemyType != null && e.enemyType.name == "SpringMan") : null;
            if (coil == null)
            {
                return;
            }
            if (coilUsual < 0)
            {
                coilUsual = coil.rarity;
            }
            coil.rarity = on ? coilUsual : 0;
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(RoundManager), "RefreshEnemiesList")]
        private static void BeforeRefresh(RoundManager __instance)
        {
            if (Level != null && Is(__instance.currentLevel))
            {
                CoilHeads(GaArk.Instance == null);
            }
        }

        /// <summary>Host: with the angels about there is room for only a few others.</summary>
        [HarmonyPrefix]
        [HarmonyPatch(typeof(RoundManager), "AssignRandomEnemyToVent")]
        private static bool NoMore(ref bool __result)
        {
            if (GaArk.Instance == null || Vesper.VpLevel.Others - GaAngels.Awake_ < Mathf.Max(0, ModConfig.GallifreyAngelCompany.Value))
            {
                return true;
            }
            __result = false;
            return false;
        }

        /// <summary>The worm of the game keeps to the sand: in the city there is stone under every street, and it could never come up there.</summary>
        [HarmonyPostfix]
        [HarmonyPatch(typeof(SandWormAI), "Start")]
        private static void WormStart(SandWormAI __instance)
        {
            if (StartOfRound.Instance == null || !Is(StartOfRound.Instance.currentLevel) || __instance.allAINodes == null)
            {
                return;
            }
            var sand = __instance.allAINodes.Where(n => n != null && n.transform.position.x > Edge).ToArray();
            if (sand.Length == 0)
            {
                return;
            }
            __instance.allAINodes = sand;
            if (__instance.IsServer && __instance.transform.position.x < Edge && __instance.agent != null)
            {
                __instance.agent.Warp(sand[Random.Range(0, sand.Length)].transform.position);
            }
        }
    }
}

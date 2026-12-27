using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace BowserMod.Halcyon
{
    /// <summary>
    /// A lua 113 Halcyon (falso paraíso). A cena e os dados vêm de dois arquivos .lethalbundle (feitos em unity/),
    /// carregados pelo LethalLevelLoader. Aqui entram as referências do jogo que um bundle não tem: monstros,
    /// sucata, armadilhas e a animação do planeta, copiadas das luas originais.
    /// Sem o LethalLevelLoader a lua não aparece e nada aqui roda.
    /// </summary>
    [HarmonyPatch]
    internal static class HcLevel
    {
        public const string SceneName = "HalcyonLevel";

        public static SelectableLevel Level;

        public static void Register()
        {
            SceneManager.sceneLoaded += (scene, mode) =>
            {
                if (scene.name == SceneName)
                {
                    HcMoon.Create(scene);
                }
            };
            HcMoon.RegisterMessages();
            HcShadow.RegisterMessages();
            HcRelic.Register();
            HcHeart.Register();
            HcDeep.Register();
            HcTank.Register();
            HcSuit.Register();
            HcDebug.Register();
        }

        public static bool Is(SelectableLevel level) => level != null && level.sceneName == SceneName;

        /// <summary>Antes do LethalLevelLoader montar as listas dele (prioridade 200).</summary>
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
                Plugin.Log.LogError("Halcyon: could not prepare the level: " + e);
            }
        }

        private static void Fill(StartOfRound sor)
        {
            Level = Resources.FindObjectsOfTypeAll<SelectableLevel>().FirstOrDefault(Is);
            if (Level == null)
            {
                Plugin.Log.LogInfo("Halcyon: level not found (is LethalLevelLoader installed, with halcyon.lethalbundle next to the mod?).");
                return;
            }
            var vanilla = sor.levels.Where(l => l != null && !Is(l) && !Vesper.VpLevel.Is(l) && !Votive.VtLevel.Is(l) && !Pyre.PyLevel.Is(l) && !Pueblo.PbLevel.Is(l) && !Gallifrey.GaLevel.Is(l)).ToList();
            var adamance = Find(vanilla, "AdamanceLevel") ?? vanilla[0];
            var rend = Find(vanilla, "RendLevel") ?? adamance;
            var vow = Find(vanilla, "VowLevel") ?? adamance;

            // lá fora só os moradores da ilha
            Level.OutsideEnemies = Pick(vanilla, ("Puma", 50), ("RadMech", 45), ("BaboonHawk", 40));
            // o pica-pau mora na ilhota dele: com este peso ele vem quase todo dia; os outros dividem o resto
            Level.DaytimeEnemies = Pick(vanilla, ("GiantKiwi", 300), ("Doublewing", 80), ("DocileLocustBees", 50), ("RedLocustBees", 40), ("FlowerSnake", 15));
            Level.Enemies = adamance.Enemies.Select(e => new SpawnableEnemyWithRarity(e.enemyType, e.rarity)).ToList();
            Weigh(Level, "Cadaver Growths", 100); // Adamance has 200: it would grow here nearly every day
            Level.enemySpawnChanceThroughoutDay = adamance.enemySpawnChanceThroughoutDay;

            var scrap = new Dictionary<Item, int>();
            foreach (var s in rend.spawnableScrap.Concat(adamance.spawnableScrap))
            {
                if (s != null && s.spawnableItem != null && s.rarity > 0)
                {
                    scrap[s.spawnableItem] = scrap.TryGetValue(s.spawnableItem, out int r) ? Mathf.Max(r, s.rarity) : s.rarity;
                }
            }
            Level.spawnableScrap = scrap.Select(kv => new SpawnableItemWithRarity(kv.Key, kv.Value)).ToList();
            Level.indoorMapHazards = adamance.indoorMapHazards;
            Level.spawnableMapObjects = adamance.spawnableMapObjects ?? new SpawnableMapObject[0];
            Level.spawnableOutsideObjects = new SpawnableOutsideObjectWithRarity[0];
            Level.levelAmbienceClips = vow.levelAmbienceClips;
            foreach (var flow in Level.dungeonFlowTypes)
            {
                // nas minas, os sons de mina (como nas outras luas)
                var same = flow.id == 4 ? vow.dungeonFlowTypes.FirstOrDefault(f => f.id == 4) : null;
                flow.overrideLevelAmbience = same != null ? same.overrideLevelAmbience : null;
            }
            FixPlanet(Level, vanilla);
            HcDeep.Fill(sor, vow);
            Plugin.Log.LogInfo($"Halcyon: {Level.OutsideEnemies.Count}+{Level.DaytimeEnemies.Count} outside, {Level.Enemies.Count} inside enemies, {Level.spawnableScrap.Count} scrap types.");
        }

        internal static SelectableLevel Find(List<SelectableLevel> levels, string name) => levels.FirstOrDefault(l => l.name == name);

        /// <summary>Another weight than the moon the list was copied from.</summary>
        internal static void Weigh(SelectableLevel level, string enemyName, int rarity)
        {
            var e = level.Enemies.FirstOrDefault(x => x.enemyType != null && x.enemyType.enemyName == enemyName);
            if (e == null)
            {
                Plugin.Log.LogWarning($"{level.PlanetName}: {enemyName} is not in the list copied from the game.");
                return;
            }
            e.rarity = rarity;
        }

        internal static List<SpawnableEnemyWithRarity> Pick(List<SelectableLevel> levels, params (string name, int rarity)[] want)
        {
            var list = new List<SpawnableEnemyWithRarity>();
            foreach (var (name, rarity) in want)
            {
                var found = levels.SelectMany(l => l.OutsideEnemies.Concat(l.DaytimeEnemies).Concat(l.Enemies)).FirstOrDefault(e => e != null && e.enemyType != null && e.enemyType.name == name);
                if (found == null)
                {
                    Plugin.Log.LogWarning("Halcyon: enemy not found in the game: " + name);
                    continue;
                }
                list.Add(new SpawnableEnemyWithRarity(found.enemyType, rarity));
            }
            return list;
        }

        /// <summary>O planeta visto da órbita usa a mesma animação de chegada e partida das luas do jogo.</summary>
        internal static void FixPlanet(SelectableLevel level, List<SelectableLevel> vanilla)
        {
            World.Planets.Dress(level);
            var anim = level.planetPrefab != null ? level.planetPrefab.GetComponent<Animator>() : null;
            var controllers = vanilla.Select(l => l.planetPrefab != null ? l.planetPrefab.GetComponent<Animator>() : null)
                .Where(a => a != null && a.runtimeAnimatorController != null).Select(a => a.runtimeAnimatorController).ToList();
            var pick = controllers.FirstOrDefault(c => c.name.Contains("GasGiant")) ?? controllers.FirstOrDefault();
            if (anim != null && pick != null)
            {
                anim.runtimeAnimatorController = pick;
            }
        }

        private static readonly Dictionary<EnemyType, int> limited = new Dictionary<EnemyType, int>();

        /// <summary>
        /// O jogo deixa até 6 jaguares e 15 baboon hawks por dia, e aqui saíam os 6. O limite fica no tipo do monstro, que é
        /// o mesmo em todas as luas: baixa ao pousar em Halcyon e volta ao original em qualquer outra. Só o host sorteia.
        /// </summary>
        [HarmonyPrefix]
        [HarmonyPatch(typeof(RoundManager), nameof(RoundManager.LoadNewLevel))]
        private static void BeforeLoad(SelectableLevel newLevel)
        {
            foreach (var kv in limited)
            {
                kv.Key.MaxCount = kv.Value;
            }
            limited.Clear();
            if (!Is(newLevel))
            {
                return;
            }
            Limit(newLevel, "Puma", ModConfig.HalcyonMaxJaguars.Value);
            Limit(newLevel, "BaboonHawk", ModConfig.HalcyonMaxHawks.Value);
        }

        private static void Limit(SelectableLevel level, string name, int most)
        {
            var type = level.OutsideEnemies.Select(e => e.enemyType).FirstOrDefault(t => t != null && t.name == name);
            if (type != null)
            {
                limited[type] = type.MaxCount;
                type.MaxCount = Mathf.Clamp(most, 0, type.MaxCount);
            }
        }
    }
}

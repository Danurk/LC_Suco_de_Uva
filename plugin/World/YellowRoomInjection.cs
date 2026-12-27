using System.Collections.Generic;
using System.Linq;
using DunGen;
using DunGen.Graph;
using HarmonyLib;
using UnityEngine;

namespace BowserMod.World
{
    /// <summary>
    /// Teste do portal da sala amarela (<see cref="BackroomsPortal"/>): com [Backrooms] DebugForceYellowRoom (e as
    /// teclas de teste ligadas), todo mapa que tem a sala amarela de carpete entre as peças pede uma no caminho principal.
    /// Usa a própria peça do jogo, sem cópia.
    /// </summary>
    [HarmonyPatch]
    internal static class YellowRoomInjection
    {
        private static DungeonGenerator hooked;
        private static GameObject holder;
        private static int attempts;
        private const int MaxAttempts = 3;
        private static readonly Dictionary<GameObject, TileSet> sets = new Dictionary<GameObject, TileSet>();

        [HarmonyPrefix]
        [HarmonyPatch(typeof(RoundManager), nameof(RoundManager.GenerateNewFloor))]
        private static void BeforeGenerate(RoundManager __instance)
        {
            var gen = __instance.dungeonGenerator != null ? __instance.dungeonGenerator.Generator : null;
            if (gen != null && gen != hooked)
            {
                gen.TileInjectionMethods += Inject;
                hooked = gen;
            }
            attempts = 0;
        }

        private static bool HasCarpet(GameObject tile) =>
            tile.GetComponentsInChildren<Renderer>(true).Any(r => r.sharedMaterials.Any(m =>
            {
                if (m == null)
                {
                    return false;
                }
                var t = m.HasProperty("_BaseColorMap") ? m.GetTexture("_BaseColorMap") : m.HasProperty("_MainTex") ? m.GetTexture("_MainTex") : null;
                return t != null && t.name.IndexOf("CarpetTiles", System.StringComparison.OrdinalIgnoreCase) >= 0;
            }));

        private static bool surveyed;

        /// <summary>Uma vez: onde a textura de carpete aparece (outros interiores, objetos soltos, prefabs).</summary>
        private static void Survey()
        {
            if (surveyed)
            {
                return;
            }
            surveyed = true;
            var rm = RoundManager.Instance;
            foreach (var ft in rm.dungeonFlowTypes)
            {
                var f = ft.dungeonFlow;
                if (f == null)
                {
                    continue;
                }
                var tiles = f.GetUsedTileSets().Where(s => s != null).SelectMany(s => s.TileWeights.Weights).Select(w => w.Value).Where(v => v != null).Distinct().ToList();
                var c = tiles.Where(HasCarpet).Select(t => t.name).ToList();
                Plugin.Log.LogInfo($"Yellow room debug: flow '{f.name}' has {tiles.Count} tiles, carpet in: {(c.Count > 0 ? string.Join(", ", c) : "none")}.");
            }
            var seen = new HashSet<string>();
            foreach (var r in Resources.FindObjectsOfTypeAll<Renderer>())
            {
                if (r == null || !HasCarpet(r.gameObject))
                {
                    continue;
                }
                var path = r.name;
                for (var t = r.transform.parent; t != null; t = t.parent)
                {
                    path = t.name + "/" + path;
                }
                if (seen.Add(path))
                {
                    Plugin.Log.LogInfo($"Yellow room debug: carpet renderer '{path}' (scene '{r.gameObject.scene.name}', active {r.gameObject.activeInHierarchy}).");
                }
                if (seen.Count > 40)
                {
                    break;
                }
            }
            foreach (var m in Resources.FindObjectsOfTypeAll<Material>())
            {
                var t = m != null && m.HasProperty("_BaseColorMap") ? m.GetTexture("_BaseColorMap") : null;
                if (t != null && (t.name.IndexOf("Carpet", System.StringComparison.OrdinalIgnoreCase) >= 0 || t.name.IndexOf("Wallpaper", System.StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    Plugin.Log.LogInfo($"Yellow room debug: material '{m.name}' uses texture '{t.name}'.");
                }
            }
        }

        private static void Inject(RandomStream random, ref List<InjectedTile> tiles)
        {
            if (!ModConfig.DebugKeys.Value || !ModConfig.BackroomsForceYellowRoom.Value || RoundManager.Instance == null)
            {
                return;
            }
            var flow = RoundManager.Instance.dungeonGenerator.Generator.DungeonFlow;
            if (flow == null)
            {
                return;
            }
            var all = flow.GetUsedTileSets().Where(s => s != null).SelectMany(s => s.TileWeights.Weights).Select(w => w.Value)
                .Where(v => v != null && v.GetComponent<Tile>() != null).Distinct().ToList();
            var carpet = all.Where(HasCarpet).ToList();
            // as salas especiais ficam nas regras de injeção do interior (fora das listas normais): a amarela nasce por aí
            foreach (var rule in flow.TileInjectionRules)
            {
                if (rule?.TileSet == null)
                {
                    continue;
                }
                var weights = rule.TileSet.TileWeights.Weights.Where(w => w.Value != null).ToList();
                Plugin.Log.LogInfo($"Yellow room debug: injection rule '{rule.TileSet.name}': " +
                    string.Join(", ", weights.Select(w => $"{w.Value.name} (main {w.MainPathWeight:0.##}, branch {w.BranchPathWeight:0.##})")) +
                    $"; main {rule.CanAppearOnMainPath}, branch {rule.CanAppearOnBranchPath}, depth {rule.NormalizedPathDepth.Min:0.##}-{rule.NormalizedPathDepth.Max:0.##}, required {rule.IsRequired}.");
                var original = weights.Select(w => w.Value).FirstOrDefault(HasCarpet);
                if (original != null && ++attempts <= MaxAttempts)
                {
                    if (!sets.TryGetValue(original, out var only))
                    {
                        only = ScriptableObject.CreateInstance<TileSet>();
                        only.name = "BowserMod.YellowRoomOriginalSet";
                        only.AddTile(original, 1f, 1f);
                        sets[original] = only;
                    }
                    bool main = rule.CanAppearOnMainPath && !rule.CanAppearOnBranchPath;
                    tiles.Add(new InjectedTile(only, main, rule.NormalizedPathDepth.GetRandom(random), rule.NormalizedBranchDepth.GetRandom(random), isRequired: false));
                    Plugin.Log.LogInfo($"Yellow room debug: '{original.name}' forced through its own injection rule ({(main ? "main path" : "branch")}).");
                    return;
                }
            }
            if (carpet.Count == 0 && all.Any(t => t.name == "StartRoom"))
            {
                // a sala amarela (SmallRoom2) existe carregada, mas fora das listas de peças da Facility: usa ela mesma
                carpet = Resources.FindObjectsOfTypeAll<Tile>().Select(t => t.gameObject)
                    .Where(g => !g.scene.IsValid() && HasCarpet(g)).Distinct().ToList();
            }
            if (carpet.Count == 0)
            {
                Plugin.Log.LogInfo($"Yellow room debug: no carpet tile in this interior ({all.Count} tiles: {string.Join(", ", all.Select(t => t.name))}).");
                Survey();
                return;
            }
            // a cada tentativa de gerar o mapa o DunGen chama isto de novo: se a sala não encaixar, desiste (o mapa sai sem ela)
            if (++attempts > MaxAttempts)
            {
                if (attempts == MaxAttempts + 1)
                {
                    Plugin.Log.LogWarning($"Yellow room debug: gave up after {MaxAttempts} generation attempts, this map goes without it.");
                }
                return;
            }
            Plugin.Log.LogInfo("Yellow room debug: carpet tiles: " + string.Join(", ", carpet.Select(t => t.name)));
            var pick = carpet.OrderByDescending(t => t.GetComponentsInChildren<Doorway>(true).Length).First();
            if (!sets.TryGetValue(pick, out var set))
            {
                // cópia com as portas no mesmo tipo de encaixe das peças deste interior (a original é de outra época)
                var socket = all.SelectMany(t => t.GetComponentsInChildren<Doorway>(true)).Where(d => d.HasSocketAssigned)
                    .GroupBy(d => d.Socket).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();
                if (holder == null)
                {
                    holder = new GameObject("BowserMod.YellowRoomTemplates");
                    holder.SetActive(false);
                    Object.DontDestroyOnLoad(holder);
                    holder.hideFlags = HideFlags.HideAndDontSave;
                }
                var template = Object.Instantiate(pick, holder.transform);
                template.name = pick.name;
                var field = AccessTools.Field(typeof(Doorway), "socket");
                var doors = template.GetComponentsInChildren<Doorway>(true);
                Plugin.Log.LogInfo($"Yellow room debug: '{pick.name}' has {doors.Length} doorways (sockets: {string.Join(", ", doors.Select(d => d.Socket != null ? d.Socket.name : "none"))}); " +
                    $"using socket '{(socket != null ? socket.name : "default")}'.");
                if (socket != null)
                {
                    foreach (var d in doors)
                    {
                        field.SetValue(d, socket);
                    }
                }
                set = ScriptableObject.CreateInstance<TileSet>();
                set.name = "BowserMod.YellowRoomDebugSet";
                set.AddTile(template, 1f, 1f);
                sets[pick] = set;
            }
            // num galho (falhar num galho não refaz o mapa inteiro, como no caminho principal)
            tiles.Add(new InjectedTile(set, false, 0.2f + (float)random.NextDouble() * 0.3f, 0f, isRequired: false));
            Plugin.Log.LogInfo($"Yellow room debug: '{pick.name}' forced into this map.");
        }
    }
}

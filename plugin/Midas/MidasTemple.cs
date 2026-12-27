using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BowserMod.Assets;
using DunGen;
using DunGen.Graph;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering.HighDefinition;

namespace BowserMod.Midas
{
    /// <summary>
    /// O templo do Midas nas minas: uma sala NOVA no gerador do mapa (DunGen). É uma cópia de uma caverna das próprias
    /// minas (mesmas paredes, portas e encaixes, então a geração não quebra), com outro nome e este componente, posta
    /// no mapa pelo gancho de injeção do DunGen (TileInjectionMethods) uma vez por mapa das minas. Quando a sala existe
    /// e o mapa terminou de gerar, cada jogador monta o templo nela (mesma seed para todos): sonda o chão, o teto e as
    /// paredes pelo NavMesh e por raios, deixa os caminhos entre as passagens livres e monta, como na imagem de
    /// referência do usuário: altar de pedra em três degraus com um sol entalhado e panos vermelhos, a mão dourada em
    /// pé sobre uma base de sino, dois braseiros acesos, pilares quadrados entalhados (figura erguendo um sol) com
    /// tochas, halo de raios na parede atrás, coluna caída, laje entalhada, pedras soltas, urnas, moedas, poeira
    /// dourada no ar e um zumbido grave. A pedra usa o material de rocha da própria caverna; o ouro, o do Gold bar.
    /// </summary>
    [HarmonyPatch]
    internal static class MidasTempleInjection
    {
        private const string TemplateName = "BowserMod.MidasTemple";
        private static GameObject holder;
        private static readonly Dictionary<GameObject, TileSet> sets = new Dictionary<GameObject, TileSet>();
        private static DungeonGenerator hooked;
        private static IntWithRarity[] savedFlows;

        public static bool PlacedThisMap { get; set; }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(RoundManager), nameof(RoundManager.GenerateNewFloor))]
        private static void BeforeGenerate(RoundManager __instance)
        {
            PlacedThisMap = false;
            var gen = __instance.dungeonGenerator != null ? __instance.dungeonGenerator.Generator : null;
            if (gen != null && gen != hooked)
            {
                gen.TileInjectionMethods += Inject;
                hooked = gen;
            }
            // teste: força as minas nesta lua
            savedFlows = null;
            if (ModConfig.DebugKeys.Value && ModConfig.MidasForceMines.Value && __instance.currentLevel != null)
            {
                for (int i = 0; i < __instance.dungeonFlowTypes.Length; i++)
                {
                    if (IsMines(__instance.dungeonFlowTypes[i].dungeonFlow))
                    {
                        savedFlows = __instance.currentLevel.dungeonFlowTypes;
                        __instance.currentLevel.dungeonFlowTypes = new[] { new IntWithRarity(i, 100, null) };
                        Plugin.Log.LogInfo($"Midas: debug, forcing the mines interior (flow {i}).");
                        break;
                    }
                }
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(RoundManager), nameof(RoundManager.GenerateNewFloor))]
        private static void AfterGenerate(RoundManager __instance)
        {
            if (savedFlows != null && __instance.currentLevel != null)
            {
                __instance.currentLevel.dungeonFlowTypes = savedFlows;
                savedFlows = null;
            }
        }

        private static IEnumerable<GameObject> Tiles(DungeonFlow flow) =>
            flow == null ? Enumerable.Empty<GameObject>() :
            flow.GetUsedTileSets().Where(s => s != null).SelectMany(s => s.TileWeights.Weights).Select(w => w.Value).Where(v => v != null).Distinct();

        /// <summary>As minas são o interior feito de cavernas ("Cave...Tile").</summary>
        public static bool IsMines(DungeonFlow flow) => flow != null && flow.name != Pyre.PyHell.FlowName && Tiles(flow).Any(t => t.name.StartsWith("Cave"));

        private static void Inject(RandomStream random, ref List<InjectedTile> tiles)
        {
            if (!ModConfig.MidasTempleEnabled.Value || RoundManager.Instance == null)
            {
                return;
            }
            var flow = RoundManager.Instance.dungeonGenerator.Generator.DungeonFlow;
            if (!IsMines(flow))
            {
                return;
            }
            var set = SetFor(flow);
            if (set == null)
            {
                return;
            }
            float depth = 0.35f + (float)random.NextDouble() * 0.4f;
            tiles.Add(new InjectedTile(set, true, depth, 0f, isRequired: false));
            Plugin.Log.LogInfo($"Midas: temple room queued for the mines (main path, depth {depth:0.00}).");
        }

        private static TileSet SetFor(DungeonFlow flow)
        {
            var candidates = Tiles(flow)
                .Where(t => t.name.StartsWith("Cave") && t.GetComponent<Tile>() != null)
                // a da água tem um poço fundo (o templo foi parar embaixo d'água no primeiro teste)
                .Where(t => !new[] { "Entrance", "Exit", "Ramp", "Stair", "Shaft", "Water" }.Any(x => t.name.Contains(x)))
                .ToList();
            string wanted = ModConfig.MidasBaseTile.Value;
            var pick = candidates.FirstOrDefault(t => t.name == wanted);
            if (pick == null)
            {
                pick = candidates
                    .Where(t => t.GetComponentsInChildren<Doorway>(true).Length >= 2)
                    .OrderByDescending(t => { var s = TileSize(t); return s.x * s.z; })
                    .FirstOrDefault();
            }
            if (pick == null)
            {
                Plugin.Log.LogWarning("Midas: no cave tile to build the temple from: " + string.Join(", ", Tiles(flow).Select(t => t.name)));
                return null;
            }
            if (sets.TryGetValue(pick, out var cached))
            {
                return cached;
            }
            Plugin.Log.LogInfo("Midas: cave tiles: " + string.Join(", ", candidates.Select(t =>
            {
                var s = TileSize(t);
                return $"{t.name} {s.x:0.#}x{s.y:0.#}x{s.z:0.#} ({t.GetComponentsInChildren<Doorway>(true).Length} doorways)";
            })) + $"; temple built from {pick.name}.");
            if (holder == null)
            {
                holder = new GameObject("BowserMod.MidasTemplates");
                holder.SetActive(false);
                Object.DontDestroyOnLoad(holder);
                holder.hideFlags = HideFlags.HideAndDontSave;
            }
            var template = Object.Instantiate(pick, holder.transform);
            template.name = TemplateName;
            template.AddComponent<MidasTempleRoom>();
            var set = ScriptableObject.CreateInstance<TileSet>();
            set.name = "BowserMod.MidasTempleSet";
            set.AddTile(template, 1f, 1f);
            sets[pick] = set;
            return set;
        }

        private static Vector3 TileSize(GameObject t)
        {
            var tile = t.GetComponent<Tile>();
            if (tile == null)
            {
                return Vector3.zero;
            }
            if (tile.OverrideAutomaticTileBounds)
            {
                return tile.TileBoundsOverride.size;
            }
            var r = t.GetComponentsInChildren<Renderer>(true);
            if (r.Length == 0)
            {
                return Vector3.zero;
            }
            var b = r[0].bounds;
            foreach (var x in r)
            {
                b.Encapsulate(x.bounds);
            }
            return b.size;
        }
    }

    /// <summary>Na sala do templo gerada: monta tudo quando o mapa termina de gerar.</summary>
    internal class MidasTempleRoom : MonoBehaviour
    {
        public static MidasTempleRoom Current { get; private set; }

        /// <summary>Onde fica a mão (para o teste e para a próxima parte: oferecer itens).</summary>
        public Vector3 HandPoint { get; private set; }
        public Vector3 Front { get; private set; }
        public bool Built { get; private set; }

        private void Start()
        {
            Current = this;
            MidasTempleInjection.PlacedThisMap = true;
            StartCoroutine(BuildWhenReady());
        }

        private void OnDestroy()
        {
            if (Current == this)
            {
                Current = null;
            }

        }

        private IEnumerator BuildWhenReady()
        {
            while (RoundManager.Instance == null || !RoundManager.Instance.dungeonCompletedGenerating)
            {
                yield return null;
            }
            yield return new WaitForSeconds(0.5f);
            // o NavMesh do interior pode ficar pronto um pouco depois
            var c = GetComponent<Tile>() != null ? GetComponent<Tile>().Bounds.center : transform.position;
            for (float t = 0f; t < 10f && !NavMesh.SamplePosition(c, out _, 12f, NavMesh.AllAreas); t += 0.5f)
            {
                yield return new WaitForSeconds(0.5f);
            }
            try
            {
                new MidasTempleBuilder(this).Build();
                Built = true;
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogError("Midas: failed to build the temple: " + e);
            }
        }

        public void SetHand(Vector3 point, Vector3 front)
        {
            HandPoint = point;
            Front = front;
        }
    }

    /// <summary>Monta o templo dentro da caverna (só visual + colisão; mesma seed em todos os clientes).</summary>
    internal class MidasTempleBuilder
    {
        private const float Step = 0.5f;
        private const int RoomLayer = 8;

        private readonly MidasTempleRoom room;
        private readonly Transform root;
        private readonly System.Random rng;
        private readonly int mask;

        private Bounds bounds;
        private int nx, nz;
        private Vector3 origin;
        private float[,] floor;      // altura do chão (NaN = sem chão aqui)
        private float[,] ceiling;    // distância até o teto
        private float[,] clearance;  // distância até a borda do chão
        private bool[,] path;        // caminho entre passagens / perto de passagem
        private bool[,] used;        // já tem coisa
        private float level;

        private Material stone, darkStone, gold, bronze, clay, figureMat, sunMat, haloMat, clothMat;
        private readonly List<HDAdditionalLightData> flickers = new List<HDAdditionalLightData>();

        public MidasTempleBuilder(MidasTempleRoom room)
        {
            this.room = room;
            var go = new GameObject("BowserMod.MidasTempleDressing");
            go.transform.SetParent(room.transform, false);
            // as cavernas das minas ficam em escala 0,85: sem compensar, cada peça encolhia em volta do próprio
            // centro e os entalhes, panos e colisões ficavam fora do lugar
            var parentScale = room.transform.lossyScale;
            go.transform.localScale = new Vector3(1f / parentScale.x, 1f / parentScale.y, 1f / parentScale.z);
            root = go.transform;
            int seed = StartOfRound.Instance != null ? StartOfRound.Instance.randomMapSeed : 1;
            rng = new System.Random(seed ^ 0x4D1DA5);
            mask = StartOfRound.Instance.collidersAndRoomMaskAndDefault;
        }

        private float Rand(float a, float b) => a + (float)rng.NextDouble() * (b - a);

        // ------------------------------------------------------------------
        // Leitura da caverna
        // ------------------------------------------------------------------

        private Vector3 Cell(int i, int j) => new Vector3(origin.x + i * Step, floor[i, j], origin.z + j * Step);

        private bool IsFloor(int i, int j) => i >= 0 && j >= 0 && i < nx && j < nz && !float.IsNaN(floor[i, j]);

        private void Survey()
        {
            var tile = room.GetComponent<Tile>();
            bounds = tile != null ? tile.Bounds : new Bounds(room.transform.position, Vector3.one * 20f);
            origin = new Vector3(bounds.min.x + Step / 2f, 0f, bounds.min.z + Step / 2f);
            nx = Mathf.Max(1, Mathf.FloorToInt(bounds.size.x / Step));
            nz = Mathf.Max(1, Mathf.FloorToInt(bounds.size.z / Step));
            floor = new float[nx, nz];
            ceiling = new float[nx, nz];
            var heights = new List<float>();
            for (int i = 0; i < nx; i++)
            {
                for (int j = 0; j < nz; j++)
                {
                    floor[i, j] = float.NaN;
                    var p = new Vector3(origin.x + i * Step, bounds.center.y, origin.z + j * Step);
                    if (NavMesh.SamplePosition(p, out var hit, bounds.extents.y + 1f, NavMesh.AllAreas)
                        && Mathf.Abs(hit.position.x - p.x) < 0.3f && Mathf.Abs(hit.position.z - p.z) < 0.3f
                        && hit.position.y > bounds.min.y - 0.5f && hit.position.y < bounds.max.y)
                    {
                        floor[i, j] = hit.position.y;
                        heights.Add(hit.position.y);
                    }
                }
            }
            if (heights.Count == 0)
            {
                throw new System.Exception("no NavMesh floor in the temple room");
            }
            // o andar principal: a altura das passagens usadas (onde se pisa ao entrar); sem elas, a faixa com mais chão
            var doorYs = (tile != null ? tile.UsedDoorways : new List<Doorway>()).Where(d => d != null)
                .Select(d => NavMesh.SamplePosition(d.transform.position, out var dh, 2f, NavMesh.AllAreas) ? dh.position.y : d.transform.position.y).ToList();
            level = doorYs.Count > 0 ? doorYs.OrderBy(y => y).ElementAt(doorYs.Count / 2)
                : heights.GroupBy(h => Mathf.Round(h / 0.5f)).OrderByDescending(g => g.Count()).First().Average();
            for (int i = 0; i < nx; i++)
            {
                for (int j = 0; j < nz; j++)
                {
                    if (!float.IsNaN(floor[i, j]) && Mathf.Abs(floor[i, j] - level) > 0.6f)
                    {
                        floor[i, j] = float.NaN;
                    }
                    if (!float.IsNaN(floor[i, j]))
                    {
                        var p = Cell(i, j) + Vector3.up * 0.3f;
                        ceiling[i, j] = Physics.Raycast(p, Vector3.up, out var h, 15f, mask, QueryTriggerInteraction.Ignore) ? h.distance + 0.3f : 15f;
                    }
                }
            }
            // distância até a borda do chão (aprox. em grade, 8 vizinhos)
            clearance = new float[nx, nz];
            var q = new Queue<(int, int)>();
            for (int i = 0; i < nx; i++)
            {
                for (int j = 0; j < nz; j++)
                {
                    bool edge = !IsFloor(i, j);
                    clearance[i, j] = edge ? 0f : float.MaxValue;
                    if (edge)
                    {
                        q.Enqueue((i, j));
                    }
                }
            }
            // a borda do retângulo também conta como parede
            for (int i = 0; i < nx; i++)
            {
                for (int j = 0; j < nz; j++)
                {
                    if (IsFloor(i, j) && (i == 0 || j == 0 || i == nx - 1 || j == nz - 1))
                    {
                        clearance[i, j] = Step;
                        q.Enqueue((i, j));
                    }
                }
            }
            while (q.Count > 0)
            {
                var (i, j) = q.Dequeue();
                for (int di = -1; di <= 1; di++)
                {
                    for (int dj = -1; dj <= 1; dj++)
                    {
                        int a = i + di, b = j + dj;
                        if ((di == 0 && dj == 0) || !IsFloor(a, b))
                        {
                            continue;
                        }
                        float d = clearance[i, j] + (di != 0 && dj != 0 ? Step * 1.414f : Step);
                        if (d < clearance[a, b])
                        {
                            clearance[a, b] = d;
                            q.Enqueue((a, b));
                        }
                    }
                }
            }
            // caminhos entre as passagens usadas ficam livres
            path = new bool[nx, nz];
            used = new bool[nx, nz];
            var doors = tile != null && tile.UsedDoorways.Count > 0 ? tile.UsedDoorways.Where(d => d != null).Select(d => d.transform.position).ToList()
                : room.GetComponentsInChildren<Doorway>().Select(d => d.transform.position).ToList();
            foreach (var d in doors)
            {
                MarkPath(d, 2.4f);
            }
            for (int a = 0; a < doors.Count; a++)
            {
                for (int b = a + 1; b < doors.Count; b++)
                {
                    if (!NavMesh.SamplePosition(doors[a], out var ha, 3f, NavMesh.AllAreas) || !NavMesh.SamplePosition(doors[b], out var hb, 3f, NavMesh.AllAreas))
                    {
                        continue;
                    }
                    var np = new NavMeshPath();
                    if (!NavMesh.CalculatePath(ha.position, hb.position, NavMesh.AllAreas, np))
                    {
                        continue;
                    }
                    for (int k = 1; k < np.corners.Length; k++)
                    {
                        float len = Vector3.Distance(np.corners[k - 1], np.corners[k]);
                        for (float t = 0f; t <= len; t += Step)
                        {
                            MarkPath(Vector3.Lerp(np.corners[k - 1], np.corners[k], t / Mathf.Max(len, 0.01f)), 1.3f);
                        }
                    }
                }
            }
            doorPositions = doors;
            if (tile != null)
            {
                foreach (var d in room.GetComponentsInChildren<Doorway>(true))
                {
                    var other = d.ConnectedDoorway;
                    string state = tile.UsedDoorways.Contains(d)
                        ? (other != null ? $"connected to {other.transform.root.name}/{other.GetComponentInParent<Tile>()?.name}, offset {Vector3.Distance(d.transform.position, other.transform.position):0.00} m" : "used, no partner")
                        : "unused (blocked)";
                    Plugin.Log.LogInfo($"Midas: doorway {d.name} at {d.transform.position}: {state}.");
                }
            }
            Plugin.Log.LogInfo($"Midas: temple room {bounds.size.x:0.#} x {bounds.size.z:0.#} m, {heights.Count} floor cells, level {level:0.00}, {doors.Count} doorways.");
        }

        private List<Vector3> doorPositions = new List<Vector3>();

        private void MarkPath(Vector3 p, float radius)
        {
            int r = Mathf.CeilToInt(radius / Step);
            int ci = Mathf.RoundToInt((p.x - origin.x) / Step), cj = Mathf.RoundToInt((p.z - origin.z) / Step);
            for (int i = ci - r; i <= ci + r; i++)
            {
                for (int j = cj - r; j <= cj + r; j++)
                {
                    if (i >= 0 && j >= 0 && i < nx && j < nz && new Vector2((i - ci) * Step, (j - cj) * Step).magnitude <= radius)
                    {
                        path[i, j] = true;
                    }
                }
            }
        }

        private void MarkUsed(Vector3 p, float radius)
        {
            int r = Mathf.CeilToInt(radius / Step);
            int ci = Mathf.RoundToInt((p.x - origin.x) / Step), cj = Mathf.RoundToInt((p.z - origin.z) / Step);
            for (int i = ci - r; i <= ci + r; i++)
            {
                for (int j = cj - r; j <= cj + r; j++)
                {
                    if (i >= 0 && j >= 0 && i < nx && j < nz && new Vector2((i - ci) * Step, (j - cj) * Step).magnitude <= radius)
                    {
                        used[i, j] = true;
                    }
                }
            }
        }

        private IEnumerable<(int i, int j)> Free(float minClear, float maxClear, float minCeil)
        {
            for (int i = 0; i < nx; i++)
            {
                for (int j = 0; j < nz; j++)
                {
                    if (IsFloor(i, j) && !path[i, j] && !used[i, j] && clearance[i, j] >= minClear && clearance[i, j] <= maxClear && ceiling[i, j] >= minCeil)
                    {
                        yield return (i, j);
                    }
                }
            }
        }

        // ------------------------------------------------------------------
        // Montagem
        // ------------------------------------------------------------------

        public void Build()
        {
            Survey();
            Materials();
            // altar: o ponto mais folgado fora dos caminhos
            var spots = Free(1.7f, 99f, 3.0f).ToList();
            if (spots.Count == 0)
            {
                spots = Free(1.2f, 99f, 2.4f).ToList();
            }
            if (spots.Count == 0)
            {
                spots = Enumerable.Range(0, nx).SelectMany(i => Enumerable.Range(0, nz).Select(j => (i, j))).Where(c => IsFloor(c.i, c.j)).ToList();
            }
            var best = spots.OrderByDescending(c => clearance[c.i, c.j] + 0.12f * doorPositions.Select(d => Vector3.Distance(d, Cell(c.i, c.j))).DefaultIfEmpty(0f).Min()).First();
            var center = Cell(best.i, best.j);
            float clear = clearance[best.i, best.j];
            float ceil = ceiling[best.i, best.j];
            // de costas para a parede mais perto (onde vai a parede do halo) e de frente para o lado mais aberto da sala
            var front = FacingFromWalls(center, out float backDist);
            float scale = Mathf.Clamp((clear - 0.2f) / 2.0f, 0.6f, 1f);
            Plugin.Log.LogInfo($"Midas: altar at {center} (clearance {clear:0.0} m, ceiling {ceil:0.0} m, scale {scale:0.00}).");

            BuildAltar(center, front, scale, ceil);
            MarkUsed(center, 2.3f * scale);
            BuildBraziers(center, front, scale);
            BuildPillars(center, front);
            BuildHalo(center, front, ceil, backDist, scale);
            BuildFallenColumn(center);
            BuildSlab(center);
            BuildUrns();
            BuildRubble();
            BuildAtmosphere(center, front);
            root.gameObject.AddComponent<MidasTempleLights>().Init(flickers);
            Plugin.Log.LogInfo($"Midas: temple built ({root.childCount} pieces).");
        }

        private void Materials()
        {
            // a pedra é a rocha da própria caverna (o maior pedaço de malha da sala), um pouco mais quente
            var big = room.GetComponentsInChildren<MeshRenderer>(true)
                .Where(r => r.sharedMaterial != null && !r.transform.IsChildOf(root))
                .OrderByDescending(r => r.bounds.size.sqrMagnitude).FirstOrDefault();
            if (big != null)
            {
                stone = new Material(big.sharedMaterial) { name = "MidasStone" };
                if (stone.HasProperty("_BaseColor"))
                {
                    stone.SetColor("_BaseColor", stone.GetColor("_BaseColor") * new Color(1.08f, 1.02f, 0.96f));
                }
            }
            else
            {
                stone = MaterialFactory.CreateLit("MidasStone", null, new Color(0.42f, 0.34f, 0.26f), "OPAQUE", 0.5f, false);
            }
            darkStone = new Material(stone) { name = "MidasDarkStone" };
            if (darkStone.HasProperty("_BaseColor"))
            {
                darkStone.SetColor("_BaseColor", stone.GetColor("_BaseColor") * 0.7f);
            }
            // o ouro do Gold bar do jogo
            var goldBar = StartOfRound.Instance.allItemsList.itemsList.FirstOrDefault(it => it != null && it.itemName == "Gold bar");
            var goldRenderer = goldBar != null && goldBar.spawnPrefab != null ? goldBar.spawnPrefab.GetComponentInChildren<MeshRenderer>() : null;
            gold = goldRenderer != null ? new Material(goldRenderer.sharedMaterial) { name = "MidasGold" } : null;
            if (gold == null)
            {
                gold = MaterialFactory.CreateLit("MidasGold", null, new Color(1f, 0.74f, 0.3f), "OPAQUE", 0.5f, false);
                gold.SetFloat("_Metallic", 1f);
                gold.SetFloat("_Smoothness", 0.72f);
            }
            bronze = MaterialFactory.CreateLit("MidasBronze", null, new Color(0.36f, 0.24f, 0.13f), "OPAQUE", 0.5f, false);
            bronze.SetFloat("_Metallic", 0.8f);
            bronze.SetFloat("_Smoothness", 0.4f);
            clay = MaterialFactory.CreateLit("MidasClay", null, new Color(0.42f, 0.25f, 0.15f), "OPAQUE", 0.5f, false);
            figureMat = Decal("midas_relief_figure");
            sunMat = Decal("midas_relief_sun");
            haloMat = Decal("midas_halo");
            clothMat = MaterialFactory.CreateLit("MidasCloth", MaterialFactory.LoadPng(Path.Combine(ModAssets.Folder, "textures", "midas_cloth.png")),
                Color.white, "MASK", 0.5f, true);
            // materiais e texturas deste templo: apagados quando a sala some (antes ficavam a cada mapa com templo)
            foreach (var m in new[] { stone, darkStone, gold, bronze, clay, figureMat, sunMat, haloMat, clothMat })
            {
                OwnedAssets.Track(root.gameObject, m);
            }
            foreach (var m in new[] { figureMat, sunMat, haloMat, clothMat })
            {
                OwnedAssets.Track(root.gameObject, m != null && m.HasProperty("_BaseColorMap") ? m.GetTexture("_BaseColorMap") : null);
            }
        }

        private static Material Decal(string name)
        {
            var tex = MaterialFactory.LoadPng(Path.Combine(ModAssets.Folder, "textures", name + ".png"));
            return MaterialFactory.CreateLit("Midas_" + name, tex, Color.white, "MASK", 0.35f, false);
        }

        // ---------------- peças ----------------

        private GameObject Piece(string name, Mesh mesh, Material mat, Vector3 pos, Quaternion rot, bool collide, bool obstacle = false)
        {
            var go = new GameObject(name);
            go.layer = RoomLayer;
            go.transform.SetParent(root, false);
            go.transform.SetPositionAndRotation(pos, rot);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            // as malhas das peças são feitas para este templo (TMesh): vão embora com ele
            OwnedAssets.Track(root.gameObject, mesh);
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            if (collide)
            {
                go.AddComponent<MeshCollider>().sharedMesh = mesh;
            }
            if (obstacle)
            {
                var o = go.AddComponent<NavMeshObstacle>();
                o.carving = true;
                o.shape = NavMeshObstacleShape.Box;
                o.center = mesh.bounds.center;
                o.size = mesh.bounds.size;
            }
            return go;
        }

        private GameObject Block(string name, Vector3 baseCenter, Vector3 size, Quaternion rot, Material mat, bool collide = true, bool obstacle = false)
        {
            var m = TMesh.Box(size);
            return Piece(name, m, mat, baseCenter + rot * (Vector3.up * size.y / 2f), rot, collide, obstacle);
        }

        private GameObject DecalQuad(string name, Material mat, Vector3 center, Vector3 normal, Vector3 up, float w, float h)
        {
            var rot = Quaternion.LookRotation(-normal, up);
            return Piece(name, TMesh.Quad(w, h), mat, center + normal * 0.012f, rot, false);
        }

        private void BuildAltar(Vector3 c, Vector3 f, float s, float ceil)
        {
            var rot = Quaternion.LookRotation(f, Vector3.up);
            var r = rot * Vector3.right;
            // três degraus (a frente dá para as passagens); o altar fica no fundo do último
            float y = 0f;
            var tiers = new[] { new Vector3(3.8f, 0.17f, 3.2f), new Vector3(3.1f, 0.17f, 2.5f), new Vector3(2.4f, 0.17f, 1.85f) };
            float back = 0f;
            for (int i = 0; i < tiers.Length; i++)
            {
                var t = tiers[i] * s;
                t.y = tiers[i].y;
                back = (tiers[0].z - tiers[i].z) * s * 0.45f;
                Block("MidasStep" + i, c + Vector3.up * y - f * back, t, rot, i == 0 ? darkStone : stone, true, i == 0);
                // beiradas gastas: uma lasca faltando em cada degrau
                y += t.y;
            }
            var top = c + Vector3.up * y - f * back;
            // altar: plinto, bloco, tampo com beiral
            Block("MidasAltarPlinth", top, new Vector3(1.9f, 0.12f, 1.05f) * s, rot, darkStone);
            var body = top + Vector3.up * 0.12f;
            float bodyH = 0.85f;
            Block("MidasAltar", body, new Vector3(1.7f * s, bodyH, 0.9f * s), rot, stone, true, true);
            Block("MidasAltarTop", body + Vector3.up * bodyH, new Vector3(1.9f, 0.1f, 1.05f) * s, rot, darkStone);
            float altarTop = bodyH + 0.1f;
            // sol entalhado na frente do altar e figuras dos lados
            DecalQuad("MidasAltarSun", sunMat, body + Vector3.up * (bodyH * 0.5f) + f * (0.45f * s), f, Vector3.up, 0.75f * s, 0.75f * s);
            DecalQuad("MidasAltarSideL", sunMat, body + Vector3.up * (bodyH * 0.5f) - r * (0.85f * s), -r, Vector3.up, 0.55f * s, 0.55f * s);
            DecalQuad("MidasAltarSideR", sunMat, body + Vector3.up * (bodyH * 0.5f) + r * (0.85f * s), r, Vector3.up, 0.55f * s, 0.55f * s);
            // panos vermelhos caindo do tampo nas duas pontas da frente
            // deitados no tampo, dobrando pela beirada e descendo colados na frente do bloco
            float overhang = (1.05f - 0.9f) / 2f * s;
            foreach (float side in new[] { -1f, 1f })
            {
                var at = body + Vector3.up * altarTop + f * (0.45f * s) + r * (side * 0.6f * s);
                var cloth = Piece("MidasCloth", TMesh.DrapedCloth(0.34f * s, 0.32f, overhang, 0.1f, bodyH - 0.12f), clothMat, at,
                    Quaternion.LookRotation(f, Vector3.up), false);
                cloth.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.TwoSided;
            }
            // base de sino dourada e a mão em pé
            var bellAt = body + Vector3.up * altarTop;
            var bell = TMesh.Lathe(new[]
            {
                new Vector2(0.40f, 0f), new Vector2(0.40f, 0.05f), new Vector2(0.33f, 0.08f), new Vector2(0.28f, 0.16f),
                new Vector2(0.24f, 0.22f), new Vector2(0.30f, 0.25f), new Vector2(0.30f, 0.29f), new Vector2(0.21f, 0.31f),
                new Vector2(0.17f, 0.40f), new Vector2(0.20f, 0.43f), new Vector2(0.20f, 0.47f), new Vector2(0.0f, 0.47f),
            }, 40);
            float bs = s * 0.95f;
            Piece("MidasBell", bell, gold, bellAt, rot, true).transform.localScale = Vector3.one * bs;
            // medalhão de sol na frente do sino
            Piece("MidasMedallion", TMesh.Lathe(new[] { new Vector2(0.09f, 0f), new Vector2(0.09f, 0.025f), new Vector2(0.05f, 0.035f), new Vector2(0f, 0.035f) }, 24),
                gold, bellAt + Vector3.up * (0.12f * bs) + f * (0.28f * bs), Quaternion.FromToRotation(Vector3.up, f), false);
            float handBase = altarTop + 0.47f * bs;
            float room = ceil - (y + 0.12f + handBase) - 0.3f;
            float handScale = Mathf.Clamp(room / 1.33f, 0.55f, 1.15f) * s;
            var hand = ModAssets.MidasHand;
            var handAt = bellAt + Vector3.up * (0.47f * bs);
            if (hand != null)
            {
                // o glb olha para -Z com a palma: girado para a palma dar para a frente do altar
                var go = hand.Spawn(handAt, Quaternion.LookRotation(-f, Vector3.up), handScale, root);
                foreach (var mr in go.GetComponentsInChildren<MeshRenderer>())
                {
                    mr.sharedMaterial = gold;
                }
                foreach (var mf in go.GetComponentsInChildren<MeshFilter>())
                {
                    mf.gameObject.layer = RoomLayer;
                    mf.gameObject.AddComponent<MeshCollider>().sharedMesh = mf.sharedMesh;
                }
            }
            else
            {
                Plugin.Log.LogWarning("Midas: midas_hand.glb not found.");
            }
            room_SetHand(handAt + Vector3.up * (0.75f * handScale) + f * 0.1f, f);
            // a palma: onde se oferece a sucata (segurar [E])
            MidasOfferPoint.Create(root, handAt + Vector3.up * (0.8f * handScale) + f * (0.12f * handScale),
                new Vector3(0.95f, 1.2f * handScale + 0.3f, 0.95f));
            // moedas espalhadas ao pé do altar
            for (int p = 0; p < 3; p++)
            {
                var pile = c + f * (Rand(1.0f, 1.5f) * s) + r * (Rand(-1.4f, 1.4f) * s) + Vector3.up * tiers[0].y;
                int coins = rng.Next(8, 16);
                for (int k = 0; k < coins; k++)
                {
                    var at = pile + new Vector3(Rand(-0.18f, 0.18f), k * 0.012f * Rand(0.3f, 1f), Rand(-0.18f, 0.18f));
                    Piece("MidasCoin", TMesh.Coin(), gold, at, Quaternion.Euler(Rand(-25f, 25f), Rand(0f, 360f), Rand(-25f, 25f)), false);
                }
            }
            // luz dourada suave em cima da mão
            var glow = new GameObject("MidasHandGlow");
            glow.transform.SetParent(root, false);
            glow.transform.position = handAt + Vector3.up * (handScale * 1.0f) + f * 1.6f;
            var spot = glow.AddHDLight(HDLightTypeAndShape.Point);
            spot.SetColor(new Color(1f, 0.78f, 0.45f));
            spot.SetIntensity(380f, LightUnit.Lumen);
            spot.SetRange(6f);
            spot.affectsVolumetric = true;
        }

        private void room_SetHand(Vector3 p, Vector3 f) => room.SetHand(p, f);

        /// <summary>16 direções a 1,8 m de altura: as costas vão para a parede mais perto (mas com espaço para o altar).</summary>
        private Vector3 FacingFromWalls(Vector3 c, out float backDist)
        {
            var dirs = Enumerable.Range(0, 16).Select(k => Quaternion.Euler(0f, k * 22.5f, 0f) * Vector3.forward).ToList();
            var dist = dirs.Select(d => Physics.Raycast(c + Vector3.up * 1.8f, d, out var h, 25f, mask, QueryTriggerInteraction.Ignore) ? h.distance : 25f).ToList();
            int back = -1;
            for (int k = 0; k < dirs.Count; k++)
            {
                if (dist[k] >= 1.9f && (back < 0 || dist[k] < dist[back]))
                {
                    back = k;
                }
            }
            if (back < 0)
            {
                back = (dist.IndexOf(dist.Max()) + 8) % 16;
            }
            backDist = dist[back];
            Plugin.Log.LogInfo($"Midas: altar backs onto a wall {backDist:0.0} m away; open side {dist[(back + 8) % 16]:0.0} m.");
            return -dirs[back];
        }

        private void BuildBraziers(Vector3 c, Vector3 f, float s)
        {
            var r = Vector3.Cross(Vector3.up, f);
            foreach (float side in new[] { -1f, 1f })
            {
                var at = c + f * (1.75f * s) + r * (side * 2.35f * s);
                if (!Grounded(ref at))
                {
                    continue;
                }
                var rot = Quaternion.LookRotation(f, Vector3.up);
                Block("MidasBrazierPlinth", at, new Vector3(0.62f, 0.14f, 0.62f), rot, darkStone);
                Block("MidasBrazierPost", at + Vector3.up * 0.14f, new Vector3(0.46f, 0.72f, 0.46f), rot, stone, true, true);
                Block("MidasBrazierCap", at + Vector3.up * 0.86f, new Vector3(0.56f, 0.08f, 0.56f), rot, darkStone);
                var bowl = TMesh.Lathe(new[]
                {
                    new Vector2(0.10f, 0f), new Vector2(0.14f, 0.04f), new Vector2(0.10f, 0.10f), new Vector2(0.30f, 0.20f),
                    new Vector2(0.34f, 0.28f), new Vector2(0.31f, 0.29f), new Vector2(0.27f, 0.22f), new Vector2(0.0f, 0.18f),
                }, 28);
                Piece("MidasBrazierBowl", bowl, bronze, at + Vector3.up * 0.94f, rot, false);
                Flame(at + Vector3.up * 1.18f, 0.55f, 600f, 8f);
                DecalQuad("MidasBrazierSun", sunMat, at + Vector3.up * 0.5f + f * 0.23f, f, Vector3.up, 0.32f, 0.32f);
                MarkUsed(at, 0.8f);
            }
        }

        private bool Grounded(ref Vector3 p)
        {
            if (Physics.Raycast(p + Vector3.up * 1.2f, Vector3.down, out var hit, 3f, mask, QueryTriggerInteraction.Ignore))
            {
                p = hit.point;
                return true;
            }
            return false;
        }

        private void Flame(Vector3 at, float size, float lumen, float range)
        {
            var go = new GameObject("MidasFlame");
            go.transform.SetParent(root, false);
            go.transform.position = at;
            go.AddComponent<MidasFlame>().Init(size);
            var lightGo = new GameObject("MidasFireLight");
            lightGo.transform.SetParent(go.transform, false);
            lightGo.transform.localPosition = Vector3.up * 0.25f;
            var l = lightGo.AddHDLight(HDLightTypeAndShape.Point);
            l.SetColor(new Color(1f, 0.64f, 0.36f));
            l.SetIntensity(lumen, LightUnit.Lumen);
            l.SetRange(range);
            l.affectsVolumetric = true;
            flickers.Add(l);
            var clip = ModAudio.Clip("midas_fire");
            if (clip != null)
            {
                var src = ModAudio.AddSource(go, 1f, 9f);
                src.clip = clip;
                src.loop = true;
                src.volume = 0.45f * ModAudio.SfxVolume;
                src.time = Rand(0f, clip.length * 0.9f);
                src.Play();
            }
        }

        private void BuildPillars(Vector3 altar, Vector3 f)
        {
            var chosen = new List<Vector3>();
            var pool = Free(1.0f, 2.4f, 2.6f).Select(c => Cell(c.i, c.j)).Where(p => Vector3.Distance(p, altar) > 3.2f).ToList();
            for (int k = 0; k < 6 && pool.Count > 0; k++)
            {
                // o mais longe dos já escolhidos (espalhados pela sala), com um pouco de sorte
                var pick = pool.OrderByDescending(p => (chosen.Count == 0 ? Vector3.Distance(p, altar) : chosen.Min(x => Vector3.Distance(x, p))) + Rand(0f, 0.8f)).First();
                if (chosen.Count > 0 && chosen.Min(x => Vector3.Distance(x, pick)) < 3.2f)
                {
                    break;
                }
                chosen.Add(pick);
                pool.RemoveAll(p => Vector3.Distance(p, pick) < 3.2f);
                MarkUsed(pick, 0.9f);
            }
            int torches = 0;
            foreach (var p in chosen)
            {
                int ci = Mathf.RoundToInt((p.x - origin.x) / Step), cj = Mathf.RoundToInt((p.z - origin.z) / Step);
                float h = Mathf.Min(ceiling[ci, cj] + 0.15f, 6.5f);
                var toAltar = altar - p;
                toAltar.y = 0f;
                var face = toAltar.sqrMagnitude > 0.01f ? toAltar.normalized : Vector3.forward;
                var rot = Quaternion.LookRotation(face, Vector3.up);
                Block("MidasPillarBase", p, new Vector3(1.0f, 0.35f, 1.0f), rot, darkStone, true, true);
                Block("MidasPillarBase2", p + Vector3.up * 0.35f, new Vector3(0.88f, 0.15f, 0.88f), rot, stone);
                Block("MidasPillar", p + Vector3.up * 0.5f, new Vector3(0.74f, Mathf.Max(0.5f, h - 0.95f), 0.74f), rot, stone, true);
                Block("MidasPillarCap", p + Vector3.up * (h - 0.45f), new Vector3(0.9f, 0.2f, 0.9f), rot, stone);
                Block("MidasPillarCap2", p + Vector3.up * (h - 0.25f), new Vector3(1.04f, 0.25f, 1.04f), rot, darkStone);
                // painéis entalhados nas quatro faces
                // painel do tamanho da face (0,74 m): antes era mais largo que o pilar e as bordas ficavam no ar
                float panelH = Mathf.Min(1.2f, h - 1.6f);
                if (panelH > 0.8f)
                {
                    float panelW = panelH * 0.5f;
                    for (int side = 0; side < 4; side++)
                    {
                        var n = Quaternion.Euler(0f, side * 90f, 0f) * face;
                        DecalQuad("MidasPillarRelief", figureMat, p + Vector3.up * (0.95f + panelH / 2f) + n * 0.37f, n, Vector3.up, panelW, panelH);
                    }
                }
                // tocha na face virada para o altar (nos que ficam mais perto das paredes)
                if (torches < 4)
                {
                    var torchAt = p + Vector3.up * 2.05f + face * 0.37f;
                    Block("MidasTorchBracket", torchAt - Vector3.up * 0.12f, new Vector3(0.06f, 0.06f, 0.28f), rot, bronze, false);
                    Piece("MidasTorchCup", TMesh.Lathe(new[] { new Vector2(0.03f, 0f), new Vector2(0.09f, 0.16f), new Vector2(0.07f, 0.17f), new Vector2(0f, 0.12f) }, 16),
                        bronze, torchAt + face * 0.16f - Vector3.up * 0.1f, rot, false);
                    Flame(torchAt + face * 0.16f + Vector3.up * 0.1f, 0.3f, 300f, 6f);
                    torches++;
                }
            }
            Plugin.Log.LogInfo($"Midas: {chosen.Count} pillars, {torches} torches.");
        }

        /// <summary>
        /// Parede de pedra entalhada atrás do altar (como na referência), com o halo de raios em volta da mão. Fica
        /// encostada na parede da caverna quando dá; de trás, é só pedra.
        /// </summary>
        private void BuildHalo(Vector3 altar, Vector3 f, float ceil, float backDist, float scale)
        {
            float gap = Mathf.Clamp(backDist - 0.35f, 1.9f * scale, 3.2f);
            var at = altar - f * gap;
            if (!Grounded(ref at))
            {
                at = altar - f * gap;
            }
            var r = Vector3.Cross(Vector3.up, f);
            float width = 3.6f;
            foreach (float side in new[] { -1f, 1f })
            {
                if (Physics.Raycast(at + Vector3.up * 1.5f, r * side, out var h, 2.2f, mask, QueryTriggerInteraction.Ignore))
                {
                    width = Mathf.Min(width, (h.distance - 0.05f) * 2f);
                }
            }
            width = Mathf.Max(2.2f, width);
            float height = Mathf.Clamp(ceil + 0.3f, 2.6f, 4.6f);
            var rot = Quaternion.LookRotation(f, Vector3.up);
            Block("MidasBackWall", at - f * 0.2f, new Vector3(width, height, 0.4f), rot, stone, true, true);
            Block("MidasBackWallBase", at - f * 0.15f, new Vector3(width + 0.2f, 0.25f, 0.55f), rot, darkStone);
            float size = Mathf.Min(width - 0.3f, height - 0.9f, 3.4f);
            DecalQuad("MidasHalo", haloMat, at + Vector3.up * Mathf.Min(height - size / 2f - 0.15f, 1.35f + size / 2f), f, Vector3.up, size, size);
            // faixas com a figura dos lados do halo, se couber
            float side2 = (width - size) / 2f;
            if (side2 > 0.45f)
            {
                float pw = Mathf.Min(side2 - 0.1f, 0.6f);
                foreach (float sd in new[] { -1f, 1f })
                {
                    DecalQuad("MidasBackRelief", figureMat, at + r * (sd * (size / 2f + side2 / 2f)) + Vector3.up * (0.3f + pw), f, Vector3.up, pw, pw * 2f);
                }
            }
            MarkUsed(at, 1.2f);
            Plugin.Log.LogInfo($"Midas: halo wall {width:0.0} x {height:0.0} m, {gap:0.0} m behind the altar.");
        }

        private void BuildFallenColumn(Vector3 altar)
        {
            var spot = Free(1.2f, 3.5f, 1.6f).Select(c => Cell(c.i, c.j)).Where(p => Vector3.Distance(p, altar) > 3.5f)
                .OrderBy(_ => rng.NextDouble()).FirstOrDefault();
            if (spot == Vector3.zero)
            {
                return;
            }
            float yaw = Rand(0f, 360f);
            var dir = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
            var lying = Quaternion.LookRotation(Vector3.up, dir) * Quaternion.Euler(90f, 0f, 0f);
            // três tambores caídos em fila, um pouco desalinhados, e o capitel no fim
            var drum = TMesh.FlutedDrum(0.34f, 0.78f, 16);
            for (int k = 0; k < 3; k++)
            {
                var at = spot + dir * ((k - 1) * 0.84f) + Vector3.up * 0.34f + Vector3.Cross(Vector3.up, dir) * Rand(-0.06f, 0.06f);
                var rot = Quaternion.LookRotation(dir, Vector3.up) * Quaternion.Euler(90f, Rand(-6f, 6f), Rand(0f, 360f));
                Piece("MidasDrum", drum, stone, at, rot, true, true);
            }
            Block("MidasFallenCapital", spot + dir * 1.75f, new Vector3(0.9f, 0.32f, 0.9f), Quaternion.Euler(Rand(-8f, 8f), yaw + 20f, Rand(70f, 85f)), darkStone);
            MarkUsed(spot, 2f);
        }

        private void BuildSlab(Vector3 altar)
        {
            var spot = Free(0.6f, 1.4f, 1.6f).Select(c => Cell(c.i, c.j)).Where(p => Vector3.Distance(p, altar) > 3f)
                .OrderBy(_ => rng.NextDouble()).FirstOrDefault();
            if (spot == Vector3.zero)
            {
                return;
            }
            var toAltar = altar - spot;
            toAltar.y = 0f;
            var rot = Quaternion.LookRotation(toAltar.normalized, Vector3.up) * Quaternion.Euler(-22f, 0f, Rand(-6f, 6f));
            var slab = Block("MidasSlab", spot, new Vector3(1.15f, 0.95f, 0.22f), rot, stone);
            DecalQuad("MidasSlabSun", sunMat, spot + rot * new Vector3(0f, 0.48f, 0.111f), rot * Vector3.forward, rot * Vector3.up, 0.8f, 0.8f);
            MarkUsed(spot, 0.9f);
        }

        private void BuildUrns()
        {
            var spots = Free(0.5f, 1.0f, 1.6f).Select(c => Cell(c.i, c.j)).OrderBy(_ => rng.NextDouble()).ToList();
            int placed = 0;
            foreach (var s in spots)
            {
                if (placed >= 4)
                {
                    break;
                }
                int ci = Mathf.RoundToInt((s.x - origin.x) / Step), cj = Mathf.RoundToInt((s.z - origin.z) / Step);
                if (used[ci, cj])
                {
                    continue;
                }
                float k = Rand(0.8f, 1.2f);
                var urn = TMesh.Lathe(new[]
                {
                    new Vector2(0.10f, 0f), new Vector2(0.16f, 0.06f), new Vector2(0.24f, 0.25f), new Vector2(0.22f, 0.42f),
                    new Vector2(0.11f, 0.55f), new Vector2(0.10f, 0.62f), new Vector2(0.15f, 0.66f), new Vector2(0.0f, 0.66f),
                }, 20);
                Piece("MidasUrn", urn, clay, s, Quaternion.Euler(0f, Rand(0f, 360f), 0f), true).transform.localScale = Vector3.one * k;
                Piece("MidasUrnBand", TMesh.Lathe(new[] { new Vector2(0.235f, 0.22f), new Vector2(0.245f, 0.25f), new Vector2(0.235f, 0.28f) }, 20, capped: false),
                    gold, s, Quaternion.identity, false).transform.localScale = Vector3.one * k;
                MarkUsed(s, 0.6f);
                placed++;
            }
        }

        private void BuildRubble()
        {
            var spots = Free(0.0f, 1.3f, 1.0f).Select(c => Cell(c.i, c.j)).OrderBy(_ => rng.NextDouble()).Take(26).ToList();
            foreach (var s in spots)
            {
                float big = Rand(0.12f, 0.45f);
                var size = new Vector3(big * Rand(0.8f, 1.6f), big * Rand(0.5f, 1f), big * Rand(0.8f, 1.4f));
                var rot = Quaternion.Euler(Rand(-20f, 20f), Rand(0f, 360f), Rand(-20f, 20f));
                Block("MidasRubble", s + new Vector3(Rand(-0.2f, 0.2f), -0.05f, Rand(-0.2f, 0.2f)), size, rot, rng.NextDouble() < 0.5 ? stone : darkStone, big > 0.3f);
            }
        }

        private void BuildAtmosphere(Vector3 altar, Vector3 f)
        {
            try
            {
                var fogGo = new GameObject("MidasDust");
                fogGo.transform.SetParent(root, false);
                fogGo.transform.position = new Vector3(bounds.center.x, level + 3f, bounds.center.z);
                var fog = fogGo.AddComponent<LocalVolumetricFog>();
                var prm = fog.parameters;
                prm.size = new Vector3(bounds.size.x, 6f, bounds.size.z);
                prm.meanFreePath = 55f;
                prm.albedo = new Color(0.7f, 0.6f, 0.5f);
                prm.positiveFade = prm.negativeFade = new Vector3(0.15f, 0.3f, 0.15f);
                prm.distanceFadeStart = 40f;
                prm.distanceFadeEnd = 60f;
                fog.parameters = prm;
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogWarning("Midas: no dust fog (" + e.Message + ").");
            }
            var clip = ModAudio.Clip("midas_drone");
            if (clip != null)
            {
                var go = new GameObject("MidasDrone");
                go.transform.SetParent(root, false);
                go.transform.position = altar + Vector3.up * 2f;
                var src = ModAudio.AddSource(go, 3f, 24f);
                src.clip = clip;
                src.loop = true;
                src.volume = 0.55f * ModAudio.SfxVolume;
                src.Play();
            }
        }
    }

    /// <summary>Fogo dos braseiros e tochas: as chamas do SM64 em quadros virados para a câmera, trocando devagar.</summary>
    internal class MidasFlame : MonoBehaviour
    {
        private MeshRenderer[] parts;
        private float size;
        private float phase;

        public void Init(float s)
        {
            size = s;
            phase = Random.value * 10f;
            ModAssets.TryLoad();
            var mats = ModAssets.RedFlameMaterials;
            if (mats == null || mats.Length == 0)
            {
                return;
            }
            parts = new MeshRenderer[3];
            for (int i = 0; i < parts.Length; i++)
            {
                var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
                Destroy(q.GetComponent<Collider>());
                q.transform.SetParent(transform, false);
                q.transform.localPosition = new Vector3((i - 1) * 0.12f * s, (i == 1 ? 0.15f : 0.05f) * s, 0f);
                q.transform.localScale = Vector3.one * s * (i == 1 ? 1f : 0.7f);
                parts[i] = q.GetComponent<MeshRenderer>();
                parts[i].shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                parts[i].sharedMaterial = mats[i * 3 % mats.Length];
            }
        }

        private void LateUpdate()
        {
            if (parts == null)
            {
                return;
            }
            var cam = StartOfRound.Instance != null ? StartOfRound.Instance.activeCamera : null;
            var mats = ModAssets.RedFlameMaterials;
            int frame = (int)((Time.time + phase) * 12f);
            for (int i = 0; i < parts.Length; i++)
            {
                if (cam != null)
                {
                    var to = parts[i].transform.position - cam.transform.position;
                    to.y = 0f;
                    if (to.sqrMagnitude > 0.001f)
                    {
                        parts[i].transform.rotation = Quaternion.LookRotation(to);
                    }
                }
                parts[i].sharedMaterial = mats[(frame + i * 3) % mats.Length];
            }
        }
    }

    /// <summary>Luz do fogo oscilando devagar e pouco (nada de piscar).</summary>
    internal class MidasTempleLights : MonoBehaviour
    {
        private List<HDAdditionalLightData> lights;
        private float[] base0;

        public void Init(List<HDAdditionalLightData> l)
        {
            lights = l;
            base0 = l.Select(x => x.intensity).ToArray();
        }

        private void Update()
        {
            if (lights == null)
            {
                return;
            }
            for (int i = 0; i < lights.Count; i++)
            {
                if (lights[i] != null)
                {
                    float n = Mathf.PerlinNoise(Time.time * 0.9f, i * 7.3f);
                    lights[i].intensity = base0[i] * (0.86f + 0.14f * n);
                }
            }
        }
    }

    /// <summary>Malhas simples com UV em metros (a textura de pedra repete do mesmo tamanho em tudo).</summary>
    internal static class TMesh
    {
        public static Mesh Box(Vector3 size)
        {
            var h = size / 2f;
            var v = new List<Vector3>();
            var n = new List<Vector3>();
            var uv = new List<Vector2>();
            var t = new List<int>();
            void Face(Vector3 normal, Vector3 u, Vector3 w, float su, float sw)
            {
                int i0 = v.Count;
                var c = Vector3.Scale(normal, h);
                var du = Vector3.Scale(u, h);
                var dw = Vector3.Scale(w, h);
                v.Add(c - du - dw); v.Add(c + du - dw); v.Add(c + du + dw); v.Add(c - du + dw);
                for (int k = 0; k < 4; k++)
                {
                    n.Add(normal);
                }
                uv.Add(new Vector2(0, 0)); uv.Add(new Vector2(su, 0)); uv.Add(new Vector2(su, sw)); uv.Add(new Vector2(0, sw));
                t.AddRange(new[] { i0, i0 + 2, i0 + 1, i0, i0 + 3, i0 + 2 });
            }
            Face(Vector3.up, Vector3.right, Vector3.forward, size.x, size.z);
            Face(Vector3.down, Vector3.right, Vector3.back, size.x, size.z);
            Face(Vector3.forward, Vector3.left, Vector3.up, size.x, size.y);
            Face(Vector3.back, Vector3.right, Vector3.up, size.x, size.y);
            Face(Vector3.right, Vector3.forward, Vector3.up, size.z, size.y);
            Face(Vector3.left, Vector3.back, Vector3.up, size.z, size.y);
            return Make("MidasBox", v, n, uv, t);
        }

        public static Mesh Quad(float w, float h)
        {
            var v = new List<Vector3> { new Vector3(-w / 2, -h / 2, 0), new Vector3(w / 2, -h / 2, 0), new Vector3(w / 2, h / 2, 0), new Vector3(-w / 2, h / 2, 0) };
            var n = Enumerable.Repeat(Vector3.back, 4).ToList();
            var uv = new List<Vector2> { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) };
            return Make("MidasQuad", v, n, uv, new List<int> { 0, 2, 1, 0, 3, 2 });
        }

        /// <summary>
        /// Pano dobrado sobre a borda de um tampo. Origem = topo da face da frente do bloco (z+ = frente): deitado no
        /// tampo (para trás), passa pela beirada (que avança 'overhang'), desce a espessura do tampo e volta colado
        /// na face do bloco até 'hang' para baixo.
        /// </summary>
        public static Mesh DrapedCloth(float w, float onTop, float overhang, float slab, float hang)
        {
            const float lift = 0.006f;
            var path = new List<Vector2>   // (y, z)
            {
                new Vector2(lift, -onTop), new Vector2(lift, overhang + lift), new Vector2(-slab, overhang + lift),
                new Vector2(-slab - 0.02f, lift), new Vector2(-slab - hang * 0.5f, lift + 0.004f), new Vector2(-slab - hang, lift + 0.012f),
            };
            var v = new List<Vector3>();
            var uv = new List<Vector2>();
            var t = new List<int>();
            float total = 0f;
            for (int i = 1; i < path.Count; i++)
            {
                total += Vector2.Distance(path[i], path[i - 1]);
            }
            float along = 0f;
            for (int i = 0; i < path.Count; i++)
            {
                if (i > 0)
                {
                    along += Vector2.Distance(path[i], path[i - 1]);
                }
                v.Add(new Vector3(-w / 2, path[i].x, path[i].y));
                v.Add(new Vector3(w / 2, path[i].x, path[i].y));
                uv.Add(new Vector2(0, 1f - along / total));
                uv.Add(new Vector2(1, 1f - along / total));
                if (i > 0)
                {
                    int a = (i - 1) * 2;
                    t.AddRange(new[] { a, a + 2, a + 1, a + 1, a + 2, a + 3 });
                }
            }
            return Make("MidasDrape", v, null, uv, t);
        }

        /// <summary>Faixa de pano que cai do ponto de origem para baixo, com uma leve ondulação.</summary>
        public static Mesh HangingCloth(float w, float h, float wave)
        {
            var v = new List<Vector3>();
            var n = new List<Vector3>();
            var uv = new List<Vector2>();
            var t = new List<int>();
            const int rows = 10;
            for (int r = 0; r <= rows; r++)
            {
                float y = -h * r / rows;
                float z = wave * Mathf.Sin(r * 1.3f) * (r / (float)rows) + 0.02f * r / rows;
                v.Add(new Vector3(-w / 2, y, z));
                v.Add(new Vector3(w / 2, y, z));
                n.Add(Vector3.forward);
                n.Add(Vector3.forward);
                uv.Add(new Vector2(0, 1f - r / (float)rows));
                uv.Add(new Vector2(1, 1f - r / (float)rows));
                if (r > 0)
                {
                    int a = (r - 1) * 2;
                    t.AddRange(new[] { a, a + 1, a + 2, a + 1, a + 3, a + 2 });
                }
            }
            var m = Make("MidasCloth", v, n, uv, t);
            m.RecalculateNormals();
            return m;
        }

        /// <summary>Sólido de revolução em volta do eixo Y (perfil em (raio, altura)).</summary>
        public static Mesh Lathe(Vector2[] profile, int sides, bool capped = true)
        {
            var v = new List<Vector3>();
            var uv = new List<Vector2>();
            var t = new List<int>();
            float along = 0f;
            for (int p = 0; p < profile.Length; p++)
            {
                if (p > 0)
                {
                    along += Vector2.Distance(profile[p], profile[p - 1]);
                }
                for (int s = 0; s <= sides; s++)
                {
                    float a = s / (float)sides * Mathf.PI * 2f;
                    v.Add(new Vector3(Mathf.Cos(a) * profile[p].x, profile[p].y, Mathf.Sin(a) * profile[p].x));
                    uv.Add(new Vector2(s / (float)sides * Mathf.PI * 2f * 0.3f, along));
                }
            }
            int ring = sides + 1;
            for (int p = 1; p < profile.Length; p++)
            {
                for (int s = 0; s < sides; s++)
                {
                    int a = (p - 1) * ring + s, b = a + 1, c = p * ring + s, d = c + 1;
                    t.AddRange(new[] { a, c, b, b, c, d });
                }
            }
            if (capped && profile[0].x > 0.001f)
            {
                int center = v.Count;
                v.Add(new Vector3(0f, profile[0].y, 0f));
                uv.Add(Vector2.zero);
                for (int s = 0; s < sides; s++)
                {
                    t.AddRange(new[] { center, s, s + 1 });
                }
            }
            var m = Make("MidasLathe", v, null, uv, t);
            m.RecalculateNormals();
            return m;
        }

        public static Mesh Coin() => Lathe(new[] { new Vector2(0.035f, 0f), new Vector2(0.035f, 0.008f), new Vector2(0f, 0.008f) }, 12);

        /// <summary>Tambor de coluna com caneluras (o raio ondula em volta), deitado depois pela rotação.</summary>
        public static Mesh FlutedDrum(float radius, float length, int flutes)
        {
            int sides = flutes * 4;
            var v = new List<Vector3>();
            var uv = new List<Vector2>();
            var t = new List<int>();
            for (int row = 0; row <= 1; row++)
            {
                for (int s = 0; s <= sides; s++)
                {
                    float a = s / (float)sides * Mathf.PI * 2f;
                    float r = radius * (1f - 0.05f * Mathf.Abs(Mathf.Sin(a * flutes / 2f)));
                    v.Add(new Vector3(Mathf.Cos(a) * r, (row - 0.5f) * length, Mathf.Sin(a) * r));
                    uv.Add(new Vector2(a * radius, row * length));
                }
            }
            int ring = sides + 1;
            for (int s = 0; s < sides; s++)
            {
                t.AddRange(new[] { s, ring + s, s + 1, s + 1, ring + s, ring + s + 1 });
            }
            foreach (int row in new[] { 0, 1 })
            {
                int c = v.Count;
                v.Add(new Vector3(0f, (row - 0.5f) * length, 0f));
                uv.Add(Vector2.zero);
                for (int s = 0; s < sides; s++)
                {
                    if (row == 0)
                    {
                        t.AddRange(new[] { c, s, s + 1 });
                    }
                    else
                    {
                        t.AddRange(new[] { c, ring + s + 1, ring + s });
                    }
                }
            }
            var m = Make("MidasDrum", v, null, uv, t);
            m.RecalculateNormals();
            return m;
        }

        private static Mesh Make(string name, List<Vector3> v, List<Vector3> n, List<Vector2> uv, List<int> t)
        {
            var m = new Mesh { name = name };
            if (v.Count > 65000)
            {
                m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            }
            m.SetVertices(v);
            if (n != null)
            {
                m.SetNormals(n);
            }
            m.SetUVs(0, uv);
            m.SetTriangles(t, 0);
            if (n == null)
            {
                m.RecalculateNormals();
            }
            m.RecalculateBounds();
            m.RecalculateTangents();
            return m;
        }
    }
}

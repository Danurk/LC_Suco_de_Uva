using System;
using System.Collections.Generic;
using System.Linq;
using GameNetcodeStuff;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;
using NavBuilder = UnityEngine.AI.NavMeshBuilder;

namespace BowserMod.World
{
    /// <summary>
    /// Os monstros das Backrooms são os do próprio jogo, só os que mexem com a cabeça: Barber, Coil-Head, Thumper, Hoarding Bug,
    /// aranha, Snare Flea, Hygrodere, Nutcracker, Butler e (mais rara) a Dress Girl; Bracken e Masked também; o Jester fica no config, desligado. O labirinto não tem NavMesh nem nós de IA, então o NavMesh é montado em segundo plano em todos os
    /// clientes quando alguém cai lá pela primeira vez no dia (as salas são as mesmas em todos, vindas da mesma
    /// seed), e quem nasce aqui recebe os nós daqui. Os monstros vêm um de cada vez, longe de quem está lá dentro.
    /// </summary>
    internal class BackroomsMonsters : MonoBehaviour
    {
        private const float MinSpawnDistance = 40f;

        private sealed class Kind
        {
            public Type Ai;
            public Func<bool> Enabled;
            public Func<float> Weight = () => 1f;
            public EnemyType Type;
        }

        private static readonly Kind[] Kinds =
        {
            new Kind { Ai = typeof(ClaySurgeonAI), Enabled = () => ModConfig.BackroomsBarber.Value },
            new Kind { Ai = typeof(FlowermanAI), Enabled = () => ModConfig.BackroomsBracken.Value },
            new Kind { Ai = typeof(DressGirlAI), Enabled = () => ModConfig.BackroomsDressGirl.Value, Weight = () => ModConfig.BackroomsDressGirlWeight.Value },
            new Kind { Ai = typeof(MaskedPlayerEnemy), Enabled = () => ModConfig.BackroomsMasked.Value },
            new Kind { Ai = typeof(SpringManAI), Enabled = () => ModConfig.BackroomsCoilHead.Value },
            new Kind { Ai = typeof(CrawlerAI), Enabled = () => ModConfig.BackroomsThumper.Value },
            new Kind { Ai = typeof(HoarderBugAI), Enabled = () => ModConfig.BackroomsHoardingBug.Value },
            new Kind { Ai = typeof(SandSpiderAI), Enabled = () => ModConfig.BackroomsSpider.Value },
            new Kind { Ai = typeof(CentipedeAI), Enabled = () => ModConfig.BackroomsSnareFlea.Value },
            new Kind { Ai = typeof(BlobAI), Enabled = () => ModConfig.BackroomsHygrodere.Value },
            new Kind { Ai = typeof(NutcrackerEnemyAI), Enabled = () => ModConfig.BackroomsNutcracker.Value },
            new Kind { Ai = typeof(ButlerEnemyAI), Enabled = () => ModConfig.BackroomsButler.Value },
            new Kind { Ai = typeof(JesterAI), Enabled = () => ModConfig.BackroomsJester.Value },
        };

        private readonly List<NavMeshDataInstance> navData = new List<NavMeshDataInstance>();
        private readonly List<NavMeshData> navAssets = new List<NavMeshData>();
        private readonly List<AsyncOperation> baking = new List<AsyncOperation>();
        private readonly List<Kind> pool = new List<Kind>();
        private bool armed;
        private bool announced;
        private bool force;
        private int spawned;
        private float nextSpawn;

        private static EnemyType Find(Kind k)
        {
            if (k.Type != null)
            {
                return k.Type;
            }
            foreach (var level in StartOfRound.Instance.levels)
            {
                foreach (var e in level.Enemies.Concat(level.OutsideEnemies).Concat(level.DaytimeEnemies))
                {
                    if (e?.enemyType?.enemyPrefab != null && e.enemyType.enemyPrefab.GetComponentInChildren(k.Ai) != null)
                    {
                        return k.Type = e.enemyType;
                    }
                }
            }
            return null;
        }

        public bool Armed => armed;

        /// <summary>Todos os clientes: alguém caiu aqui pela primeira vez no dia.</summary>
        public void Begin(BackroomsManager maze)
        {
            if (armed)
            {
                return;
            }
            armed = true;
            announced = false;
            spawned = 0;
            nextSpawn = Time.time + ModConfig.BackroomsFirstMonster.Value;
            var agents = new HashSet<int> { 0 };
            foreach (var k in Kinds)
            {
                var agent = Find(k)?.enemyPrefab.GetComponentInChildren<NavMeshAgent>();
                if (agent != null)
                {
                    agents.Add(agent.agentTypeID);
                }
            }
            var sources = maze.NavSources(out var bounds);
            foreach (int id in agents)
            {
                var data = new NavMeshData(id);
                navAssets.Add(data);
                navData.Add(NavMesh.AddNavMeshData(data));
                baking.Add(NavBuilder.UpdateNavMeshDataAsync(data, NavMesh.GetSettingsByID(id), sources, bounds));
            }
        }

        /// <summary>O labirinto vai ser trocado (outro dia).</summary>
        public void ResetNav()
        {
            foreach (var d in navData)
            {
                d.Remove();
            }
            navData.Clear();
            // o NavMesh de cada montagem (vários MB): antes só saía do mundo e ficava na memória
            foreach (var a in navAssets)
            {
                if (a != null)
                {
                    UnityEngine.Object.Destroy(a);
                }
            }
            navAssets.Clear();
            baking.Clear();
            pool.Clear();
            armed = false;
        }

        /// <summary>Host: something in here made itself heard: the next monster comes now, and not before the others are due again.</summary>
        public void HostCall(string why)
        {
            if (Net.IsHost && armed && spawned < ModConfig.BackroomsMonsterCount.Value + 2)
            {
                Plugin.Log.LogInfo($"Backrooms: a monster is called ({why}).");
                force = true;
            }
        }

        /// <summary>Tecla de teste: o próximo monstro vem agora.</summary>
        public void DebugSpawn()
        {
            force = armed;
            if (!armed)
            {
                Plugin.Log.LogInfo("Backrooms: nobody has fallen in yet today (press F1 first).");
            }
        }

        private void Update()
        {
            if (!armed || !Net.IsHost || baking.Any(b => !b.isDone))
            {
                return;
            }
            if (!announced)
            {
                announced = true;
                Plugin.Log.LogInfo($"Backrooms: NavMesh ready for {navData.Count} agent types.");
            }
            if (!force && (spawned >= ModConfig.BackroomsMonsterCount.Value || Time.time < nextSpawn))
            {
                return;
            }
            var inside = StartOfRound.Instance.allPlayerScripts
                .Where(p => p != null && p.isPlayerControlled && !p.isPlayerDead && BackroomsManager.IsIn(p.transform.position)).ToList();
            if (inside.Count == 0)
            {
                return;
            }
            force = false;
            nextSpawn = Time.time + ModConfig.BackroomsMonsterInterval.Value;
            Spawn(inside);
        }

        private void Spawn(List<PlayerControllerB> inside)
        {
            var kind = NextKind();
            var type = kind != null ? Find(kind) : null;
            var maze = BackroomsManager.Instance;
            if (type == null || maze == null)
            {
                return;
            }
            var spots = maze.SpawnPoints.Where(s => inside.All(p => Vector3.Distance(p.transform.position, s) > MinSpawnDistance)).ToList();
            if (spots.Count == 0)
            {
                spots = maze.SpawnPoints.ToList();
            }
            var at = spots[UnityEngine.Random.Range(0, spots.Count)];
            RoundManager.Instance.SpawnEnemyGameObject(at, UnityEngine.Random.Range(0f, 360f), -1, type);
            spawned++;
            Plugin.Log.LogInfo($"Backrooms: {type.enemyName} spawned at {at} (monster {spawned}).");
        }

        /// <summary>
        /// Sorteio por peso, sem repetir até passar por todos. A Dress Girl tem peso baixo, nunca é a primeira do dia e
        /// só vem se ainda não houver uma na lua.
        /// </summary>
        private Kind NextKind()
        {
            if (pool.Count == 0)
            {
                pool.AddRange(Kinds.Where(k => k.Enabled() && k.Weight() > 0f && Find(k) != null));
            }
            var options = pool.Where(Allowed).ToList();
            if (options.Count == 0)
            {
                // Só sobrou quem não pode vir agora: recomeça a rodada com os outros.
                pool.Clear();
                pool.AddRange(Kinds.Where(k => k.Enabled() && k.Weight() > 0f && Find(k) != null));
                options = pool.Where(Allowed).ToList();
                if (options.Count == 0)
                {
                    return null;
                }
            }
            float roll = UnityEngine.Random.value * options.Sum(k => k.Weight());
            var pick = options[options.Count - 1];
            foreach (var k in options)
            {
                roll -= k.Weight();
                if (roll <= 0f)
                {
                    pick = k;
                    break;
                }
            }
            pool.Remove(pick);
            return pick;
        }

        private bool Allowed(Kind k)
        {
            if (k.Ai != typeof(DressGirlAI))
            {
                return true;
            }
            return spawned > 0 && FindObjectOfType<DressGirlAI>() == null;
        }
    }

    [HarmonyPatch]
    internal static class BackroomsMonsterPatches
    {
        /// <summary>Quem nasce no labirinto usa os nós dele (cópia: a IA do jogo ordena esse vetor).</summary>
        [HarmonyPostfix]
        [HarmonyPatch(typeof(EnemyAI), nameof(EnemyAI.GetAINodes))]
        private static void AfterGetNodes(EnemyAI __instance)
        {
            var nodes = BackroomsManager.Instance != null ? BackroomsManager.Instance.AiNodes : null;
            if (nodes != null && BackroomsManager.IsIn(__instance.transform.position))
            {
                __instance.allAINodes = (GameObject[])nodes.Clone();
            }
        }

        /// <summary>A Dress Girl daqui só assombra quem está aqui.</summary>
        [HarmonyPostfix]
        [HarmonyPatch(typeof(DressGirlAI), "ChoosePlayerToHaunt")]
        private static void AfterChooseHaunt(DressGirlAI __instance)
        {
            if (!BackroomsManager.IsIn(__instance.transform.position) || BackroomsManager.IsIn(__instance.hauntingPlayer.transform.position))
            {
                return;
            }
            var player = StartOfRound.Instance.allPlayerScripts.FirstOrDefault(p => p != null && p.isPlayerControlled && !p.isPlayerDead && BackroomsManager.IsIn(p.transform.position));
            if (player != null)
            {
                __instance.hauntingPlayer = player;
                Traverse.Create(__instance).Field("hauntingLocalPlayer").SetValue(GameNetworkManager.Instance.localPlayerController == player);
            }
        }

        /// <summary>
        /// A do labirinto fica nele: com o jogador na nave o jogo a teleportaria para os nós de fora, atrás dele.
        /// Se ele voltar, ela volta a assombrar.
        /// </summary>
        [HarmonyPrefix]
        [HarmonyPatch(typeof(DressGirlAI), "TryFindingHauntPosition")]
        private static bool BeforeFindHaunt(DressGirlAI __instance, ref Vector3 __result)
        {
            if (BackroomsManager.IsIn(__instance.transform.position) && !BackroomsManager.IsIn(__instance.hauntingPlayer.transform.position))
            {
                __result = Vector3.zero;
                return false;
            }
            return true;
        }

        /// <summary>Não desliga o disjuntor da facility lá de dentro do labirinto.</summary>
        [HarmonyPrefix]
        [HarmonyPatch(typeof(DressGirlAI), "FlipLightsBreakerServerRpc")]
        private static bool BeforeFlipBreaker(DressGirlAI __instance) => !BackroomsManager.IsIn(__instance.transform.position);
    }
}

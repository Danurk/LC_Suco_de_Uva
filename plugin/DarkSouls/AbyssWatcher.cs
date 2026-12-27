using System.Collections.Generic;
using System.IO;
using System.Linq;
using BowserMod.Assets;
using GameNetcodeStuff;
using Newtonsoft.Json.Linq;
using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.UI;

namespace BowserMod.DarkSouls
{
    /// <summary>
    /// O Abyss Watcher do Dark Souls III (c3040: modelo, 85 animações, eventos do .tae e movimento da raiz tirados do
    /// jogo do usuário com DarkSouls/tools). Chefe raro: à noite, fora da facility. O host decide tudo (alvo,
    /// passos, golpes, vida) e manda a todos 15 vezes por segundo, como o Bowser; os clientes só desenham.
    /// - Golpes: os 21 ataques do jogo (a000_003000-003020), escolhidos pela distância, com o movimento da raiz real
    ///   (preso ao NavMesh) e as janelas de acerto reais (eventos tipo 1 do .tae). Uma pausa entre golpes: no
    ///   Lethal ninguém rola nem tem invencibilidade.
    /// - Acerta jogadores (o dono do jogador aplica o dano, como um golpe do jogo) e os monstros de fora.
    /// - Leva dano de pá, shotgun e afins pelo IHittable (camada 19), e das armas do Leon; com dano acumulado cambaleia.
    /// - Sons: os do próprio jogo (fdp_c3040.fsb, convertidos com o vgmstream) nos tempos dos eventos 128-132 do .tae,
    ///   sorteando entre as variações (c304001001, ...b, ...c). A música (fdp_xm33.fsb y330000000: 8 canais, 1-4
    ///   mudos, 5+6 e 7+8 duas camadas da mesma música) toca enquanto a barra de vida aparece: a camada A sempre,
    ///   a B entra por cima na segunda metade da vida.
    /// - Fica no NavMesh do lado de fora: o teto da nave tem NavMesh próprio, desconectado do chão; ele só nasce
    ///   onde há caminho até um nó de IA de fora, não "gruda" em NavMesh mais de 0,8 m acima/abaixo, e se ficar
    ///   ilhado volta para o nó mais perto.
    /// </summary>
    internal class AbyssWatcher : MonoBehaviour
    {
        /// <summary>O principal (o da barra de vida); os outros da Legião ficam só em All.</summary>
        public static AbyssWatcher Instance { get; private set; }

        private static readonly List<AbyssWatcher> All = new List<AbyssWatcher>();

        private static AbyssWatcher Find(byte id) => All.FirstOrDefault(w => w != null && w.id == id);

        private const string Idle = "a000_000020", Walk = "a000_002000", Run = "a000_002100", Death = "a000_011001", Stagger = "a000_008010";
        private const float WalkSpeed = 1.64f, RunSpeed = 5.7f, TurnSpeed = 150f;
        private const float AggroRange = 35f, MonsterRange = 25f, LoseRange = 60f;
        // a Legião briga entre si: só larga o colega por quem chega bem perto
        private const float RivalRange = 45f, LeadNoticeRange = 12f, CompanionNoticeRange = 8f;
        // os colegas sozinhos não terminam o chefe: daqui para baixo só jogador tira vida dele
        private const float InfightFloor = 0.5f;
        private const byte AllWatchers = 255;
        private const float HitRadius = 1.7f;
        private const float SendInterval = 1f / 15f;

        // ataques por distância (perto / médio / longe), de acordo com o quanto cada um avança
        private static readonly string[] Close = { "a000_003004", "a000_003005", "a000_003006", "a000_003011", "a000_003012", "a000_003013", "a000_003014", "a000_003020" };
        private static readonly string[] Mid = { "a000_003000", "a000_003001", "a000_003009", "a000_003010", "a000_003016", "a000_003017", "a000_003018" };
        private static readonly string[] Far = { "a000_003002", "a000_003003", "a000_003007", "a000_003015", "a000_003008", "a000_003019" };

        private enum Mode : byte
        {
            Idle,
            Chase,
            Attack,
            Recover,
            Stagger,
            Dead,
            Leap,
        }

        private byte id;
        private bool lead;
        private Animation anim;
        private Transform model;
        private ScanNodeProperties scanNode;
        private string soundClip;
        private float soundTime;
        private static List<string> clipNames;
        private string current;

        // estado (host decide; clientes recebem)
        private Mode mode;
        private float modeTime;
        private float hp;
        private float maxHp;
        private bool engaged;
        private Vector3 targetPos;
        private float targetYaw;
        private float lastSend;

        // host
        private Transform target;
        private PlayerControllerB targetPlayer;
        private float retarget;
        private float poise;
        private float recoverFor;
        private float lastMotionTime;
        private readonly HashSet<int> hitThisWindow = new HashSet<int>();
        private int window = -1;
        private float deadFor;
        private float islandCheck;
        private int islandStrikes;
        // caminho até o alvo pelo NavMesh (refeito a cada meio segundo); alvo sem caminho completo por
        // GiveUpSeconds: chega o mais perto que dá e desiste dele por IgnoreSeconds
        private const float GiveUpSeconds = 4f, IgnoreSeconds = 12f;
        private readonly List<Vector3> corners = new List<Vector3>();
        private NavMeshPath navPath;
        private float repath;
        private float unreachableFor;
        private bool pathComplete;
        private readonly Dictionary<Transform, float> ignoreUntil = new Dictionary<Transform, float>();

        // salto até quem está fora do NavMesh (passarelas, escadas, contêineres): o ataque de salto do DS3
        // (a000_003003: prepara até ~1,2 s, voa 10 m até ~1,8 s e acerta na descida); a trajetória é nossa
        private const string LeapClip = "a000_003003";
        private const float LeapT0 = 1.15f, LeapT1 = 1.8f;
        private const float LeapMaxDistance = 11f, LeapMaxUp = 6.5f, LeapMaxDown = 10f;
        private Vector3 leapFrom, leapTo;
        private float leapArc;
        private float leapReady;
        // em cima de algo sem NavMesh: anda pela física (paredes, corrimãos e bordas seguram)
        private bool onPlatform;
        // caminho "válido" que não anda (ponto solto do NavMesh, ligação de escada): parado aqui, tenta saltar e depois desiste
        private const float StuckSeconds = 2.5f;
        private Vector3 stuckAt;
        private float stuckFor;
        private int stuckStrikes;
        private string lastLeapFail;
        private float platformAlone;

        public static void Register()
        {
            Net.On("AWSpawn", (s, r) =>
            {
                r.ReadValueSafe(out byte id);
                r.ReadValueSafe(out Vector3 pos);
                r.ReadValueSafe(out float yaw);
                r.ReadValueSafe(out float health);
                Spawn(id, pos, yaw, health);
            });
            Net.On("AWState", (s, r) =>
            {
                r.ReadValueSafe(out byte id);
                Find(id)?.OnState(r);
            });
            Net.On("AWGone", (s, r) =>
            {
                r.ReadValueSafe(out byte id);
                if (id == AllWatchers)
                {
                    Despawn();
                }
                else if (Find(id) != null)
                {
                    Destroy(Find(id).gameObject);
                }
            });
            Net.On("AWHitP", (s, r) =>
            {
                r.ReadValueSafe(out byte index);
                r.ReadValueSafe(out int damage);
                r.ReadValueSafe(out Vector3 dir);
                var players = StartOfRound.Instance != null ? StartOfRound.Instance.allPlayerScripts : null;
                if (players != null && index < players.Length && players[index] != null)
                {
                    ModAudio.PlayAt("aw_hit_" + Random.Range(1, 3), players[index].transform.position + Vector3.up, 1f, 4f, 40f);
                }
                var local = GameNetworkManager.Instance != null ? GameNetworkManager.Instance.localPlayerController : null;
                if (local != null && (int)local.playerClientId == index && !local.isPlayerDead)
                {
                    local.DamagePlayer(damage, true, true, CauseOfDeath.Stabbing, 0, false, dir * 20f);
                }
            });
            Net.On("AWSfx", (s, r) =>
            {
                r.ReadValueSafe(out byte kind);
                r.ReadValueSafe(out Vector3 at);
                ModAudio.PlayAt((kind == 0 ? "aw_hit_" : "aw_hurt_") + Random.Range(1, 3), at, 1f, 4f, 40f);
            });
            Net.On("AWDmgUp", (s, r) =>
            {
                r.ReadValueSafe(out byte id);
                r.ReadValueSafe(out int force);
                var hit = Find(id);
                if (Net.IsHost && hit != null)
                {
                    // impacto na armadura dele, para todos ouvirem
                    var at = hit.transform.position + Vector3.up * 1.2f;
                    Net.ToAll("AWSfx", w =>
                    {
                        w.WriteValueSafe((byte)1);
                        w.WriteValueSafe(at);
                    });
                    hit.HostDamage(force);
                }
            });
            var director = new GameObject("BowserMod.AbyssWatcherDirector");
            DontDestroyOnLoad(director);
            director.hideFlags = HideFlags.HideAndDontSave;
            director.AddComponent<AbyssWatcherDirector>();
        }

        // ------------------------------------------------------------------
        // Criação (todos os clientes)
        // ------------------------------------------------------------------

        public static void HostSpawn(Vector3 pos, float yaw)
        {
            if (!Net.IsHost || Instance != null)
            {
                return;
            }
            float health = Mathf.Max(1, ModConfig.AbyssWatcherHealth.Value);
            SendSpawn(0, pos, yaw, health);
            Plugin.Log.LogInfo($"Abyss Watcher spawned at {pos} ({health} hp).");
            // a Legião: nascem em volta do principal, como no DS3
            int extra = Mathf.Clamp(ModConfig.AbyssWatcherCompanions.Value, 0, 4);
            float companionHealth = Mathf.Max(1, ModConfig.AbyssWatcherCompanionHealth.Value);
            for (int i = 0; i < extra; i++)
            {
                float angle = yaw + 90f + i * 360f / extra;
                var at = GroundSpot(pos + Quaternion.Euler(0f, angle, 0f) * Vector3.forward * 5f);
                SendSpawn((byte)(i + 1), at, angle + 180f, companionHealth);
            }
        }

        private static void SendSpawn(byte id, Vector3 pos, float yaw, float health)
        {
            Net.ToAll("AWSpawn", w =>
            {
                w.WriteValueSafe(id);
                w.WriteValueSafe(pos);
                w.WriteValueSafe(yaw);
                w.WriteValueSafe(health);
            });
        }

        /// <summary>Host: tira todos de cena (tecla de teste).</summary>
        public static void HostRemoveAll()
        {
            Net.ToAll("AWGone", w => w.WriteValueSafe(AllWatchers));
        }

        private static void Spawn(byte id, Vector3 pos, float yaw, float health)
        {
            bool lead = id == 0;
            if (lead)
            {
                Despawn();
            }
            var glb = ModAssets.AbyssWatcher;
            if (glb == null)
            {
                Plugin.Log.LogWarning("Abyss Watcher model (abyss_watcher.glb) not found.");
                return;
            }
            AbyssWatcherData.Load();
            Items.AbyssSoulItem.Warm();
            var root = new GameObject("BowserMod.AbyssWatcher");
            root.transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));
            var aw = root.AddComponent<AbyssWatcher>();
            aw.id = id;
            aw.lead = lead;
            // o modelo olha para -Z: um filho girado 180° deixa a frente da raiz em +Z
            var go = glb.Spawn(pos, root.transform.rotation * Quaternion.Euler(0f, 180f, 0f), 1f, root.transform);
            aw.model = go.transform;
            aw.anim = go.GetComponent<Animation>() ?? go.GetComponentInChildren<Animation>();
            if (aw.anim != null)
            {
                aw.anim.cullingType = AnimationCullingType.AlwaysAnimate;
                if (clipNames == null)
                {
                    clipNames = new List<string>();
                    foreach (AnimationState st in aw.anim)
                    {
                        clipNames.Add(st.name);
                    }
                    clipNames.Sort(System.StringComparer.Ordinal);
                }
            }
            aw.hp = aw.maxHp = health;
            aw.targetPos = pos;
            aw.targetYaw = yaw;
            aw.Play(Idle, 0f, true);
            // alvo das armas do jogo (pá, shotgun...): uma cápsula na camada dos monstros
            var hit = new GameObject("Hitbox");
            hit.layer = 19;
            hit.transform.SetParent(root.transform, false);
            var cap = hit.AddComponent<CapsuleCollider>();
            cap.isTrigger = true;
            cap.radius = 0.55f;
            cap.height = 2.3f;
            cap.center = new Vector3(0f, 1.15f, 0f);
            hit.AddComponent<AbyssWatcherHitbox>().Owner = id;
            World.Zappable.Put(hit, "Abyss Watcher", id, 1f, () => aw != null && !aw.Down, who => aw.HostShock());
            World.Voices.Put(hit, "Abyss Watcher", () => aw != null && !aw.Down);
            // scan (botão direito) como os monstros do jogo, ligado à ficha do bestiário
            aw.scanNode = World.ScanNode.Create(root.transform, new Vector3(0f, 2f, 0f), "Abyss Watchers", "Farron Legion", World.ScanNode.Danger, 1, 90);
            World.RadarDot.Add(root.transform);
            All.Add(aw);
            if (lead)
            {
                Instance = aw;
                AbyssWatcherBar.Show(aw);
            }
        }

        public static void Despawn()
        {
            foreach (var w in All.ToArray())
            {
                if (w != null)
                {
                    Destroy(w.gameObject);
                }
            }
            All.Clear();
            Instance = null;
            AbyssWatcherBar.Hide();
        }

        public bool Engaged => engaged && mode != Mode.Dead;

        public float Health01 => maxHp > 0f ? Mathf.Clamp01(hp / maxHp) : 0f;

        private void Play(string clip, float fade = 0.2f, bool loop = false)
        {
            if (anim == null || anim[clip] == null)
            {
                return;
            }
            var st = anim[clip];
            st.wrapMode = loop ? WrapMode.Loop : WrapMode.ClampForever;
            if (current != clip || !loop)
            {
                current = clip;
                if (fade > 0f)
                {
                    anim.CrossFade(clip, fade);
                }
                else
                {
                    anim.Play(clip);
                }
                st.time = 0f;
            }
        }

        /// <summary>Os sons do .tae que o tempo da animação acabou de cruzar (todos os clientes, cada um no seu).</summary>
        private void SoundEvents()
        {
            float t = ClipTime;
            float len = ClipLength;
            if (len > 0f && current != null && anim[current].wrapMode == WrapMode.Loop)
            {
                t = Mathf.Repeat(t, len);
            }
            // clipe novo, recomeçado ou dando a volta no laço: conta desde o começo
            if (current != soundClip || t < soundTime)
            {
                soundClip = current;
                soundTime = -0.0001f;
            }
            var data = AbyssWatcherData.Get(current);
            if (data != null)
            {
                foreach (var ev in data.Sounds)
                {
                    if (ev.x > soundTime && ev.x <= t)
                    {
                        PlaySound((int)ev.y);
                    }
                }
                // no DS3 o vush e o impacto vêm da arma (parâmetros de ataque), não do .tae: o vush da espada
                // grande (fdp banco comum "swing-sword-large"/"swing-sword") quando abre cada janela de golpe
                foreach (var hit in data.Hits)
                {
                    if (hit.x > soundTime && hit.x <= t)
                    {
                        ModAudio.PlayAt("aw_swing_" + Random.Range(1, 3), transform.position + Vector3.up * 1.5f, 1f, 4f, 40f);
                    }
                }
            }
            soundTime = t;
        }

        private static readonly Dictionary<int, string[]> variants = new Dictionary<int, string[]>();

        private void PlaySound(int id)
        {
            if (!variants.TryGetValue(id, out var names))
            {
                var list = new List<string>();
                string baseName = "aw_c" + id;
                if (ModAudio.Clip(baseName) != null)
                {
                    list.Add(baseName);
                }
                for (char c = 'b'; c <= 'z'; c++)
                {
                    if (ModAudio.Clip(baseName + c) != null)
                    {
                        list.Add(baseName + c);
                    }
                }
                variants[id] = names = list.ToArray();
            }
            if (names.Length > 0)
            {
                ModAudio.PlayAt(names[Random.Range(0, names.Length)], transform.position + Vector3.up * 1.2f, 1f, 4f, 45f);
            }
        }

        private float ClipTime => current != null && anim != null && anim[current] != null ? anim[current].time : 0f;

        private float ClipLength => current != null && anim != null && anim[current] != null ? anim[current].length : 0f;

        // ------------------------------------------------------------------
        // Laço
        // ------------------------------------------------------------------

        private void Update()
        {
            SoundEvents();
            if (scanNode != null)
            {
                // o terminal pode carregar depois: o ID da ficha chega aqui quando existir
                scanNode.creatureScanID = World.Bestiary.AbyssWatchers.FileId;
            }
            if (Net.IsHost)
            {
                HostUpdate(Time.deltaTime);
                if (Time.time - lastSend >= SendInterval)
                {
                    lastSend = Time.time;
                    SendState();
                }
                return;
            }
            // clientes: seguem o host
            transform.position = Vector3.Lerp(transform.position, targetPos, Mathf.Clamp01(Time.deltaTime * 12f));
            var e = transform.eulerAngles;
            transform.rotation = Quaternion.Euler(0f, Mathf.LerpAngle(e.y, targetYaw, Mathf.Clamp01(Time.deltaTime * 12f)), 0f);
        }

        private void HostUpdate(float dt)
        {
            modeTime += dt;
            if (mode == Mode.Dead)
            {
                deadFor += dt;
                // caído no último quadro da morte por uns segundos, depois some (uma mensagem só); a alma fica
                // onde o principal caiu
                if (deadFor > ClipLength + 4f && deadFor - dt <= ClipLength + 4f)
                {
                    if (lead)
                    {
                        Items.AbyssSoulItem.HostSpawn(transform.position);
                    }
                    byte gone = lead ? AllWatchers : id;
                    Net.ToAll("AWGone", w => w.WriteValueSafe(gone));
                }
                return;
            }
            retarget -= dt;
            if (retarget <= 0f)
            {
                retarget = 0.5f;
                PickTarget();
            }
            leapReady -= dt;
            islandCheck -= dt;
            if (islandCheck <= 0f && mode != Mode.Attack && mode != Mode.Leap)
            {
                islandCheck = 1.5f;
                Unstuck();
            }
            switch (mode)
            {
                case Mode.Idle:
                    Play(Idle, 0.3f, true);
                    if (target != null)
                    {
                        engaged = true;
                        Enter(Mode.Chase);
                    }
                    break;
                case Mode.Chase:
                    Chase(dt);
                    break;
                case Mode.Recover:
                    Play(Idle, 0.3f, true);
                    Face(dt, 0.6f);
                    if (modeTime >= recoverFor)
                    {
                        Enter(target != null ? Mode.Chase : Mode.Idle);
                    }
                    break;
                case Mode.Leap:
                    LeapUpdate();
                    break;
                case Mode.Attack:
                case Mode.Stagger:
                    if (mode == Mode.Attack && ClipTime < 0.35f)
                    {
                        // como no DS3: acompanha o alvo no começo do golpe
                        Face(dt, 1f);
                    }
                    RootMotion();
                    if (mode == Mode.Attack)
                    {
                        HitWindows();
                    }
                    if (ClipTime >= ClipLength - 0.05f)
                    {
                        recoverFor = mode == Mode.Attack ? Random.Range(0.7f, 1.4f) : 0.3f;
                        Enter(Mode.Recover);
                    }
                    break;
            }
        }

        private void Enter(Mode m)
        {
            mode = m;
            modeTime = 0f;
            lastMotionTime = 0f;
            window = -1;
            hitThisWindow.Clear();
        }

        private void PickTarget()
        {
            target = null;
            targetPlayer = null;
            float range = engaged ? LoseRange : AggroRange;
            // cada um prefere a briga da Legião; só quem chega perto rouba a atenção
            if (TargetPlayer(lead ? LeadNoticeRange : CompanionNoticeRange) || TargetWatcher() || TargetPlayer(range))
            {
                return;
            }
            TargetMonster();
        }

        private bool TargetPlayer(float best)
        {
            foreach (var p in StartOfRound.Instance.allPlayerScripts)
            {
                if (p == null || !p.isPlayerControlled || p.isPlayerDead || p.isInsideFactory || p.isInHangarShipRoom || Ignored(p.transform))
                {
                    continue;
                }
                float d = Vector3.Distance(p.transform.position, transform.position);
                if (d < best)
                {
                    best = d;
                    target = p.transform;
                    targetPlayer = p;
                }
            }
            return target != null;
        }

        private bool TargetWatcher()
        {
            float best = RivalRange;
            foreach (var w in All)
            {
                if (w == null || w == this || w.mode == Mode.Dead || Ignored(w.transform))
                {
                    continue;
                }
                float d = Vector3.Distance(w.transform.position, transform.position);
                if (d < best)
                {
                    best = d;
                    target = w.transform;
                }
            }
            return target != null;
        }

        /// <summary>Monstros de fora que podem morrer (ou o Old Bird, que o host desmonta por contagem de golpes).</summary>
        private static bool Fightable(EnemyAI e) =>
            e != null && !e.isEnemyDead && e.isOutside && (e is RadMechAI || (e.enemyType != null && e.enemyType.canDie));

        private void TargetMonster()
        {
            if (RoundManager.Instance == null || !ModConfig.AbyssWatcherFightsMonsters.Value)
            {
                return;
            }
            float best = MonsterRange;
            foreach (var e in RoundManager.Instance.SpawnedEnemies)
            {
                if (!Fightable(e) || Ignored(e.transform))
                {
                    continue;
                }
                float d = Vector3.Distance(e.transform.position, transform.position);
                if (d < best)
                {
                    best = d;
                    target = e.transform;
                }
            }
        }

        private void Face(float dt, float rate)
        {
            if (target == null)
            {
                return;
            }
            var to = target.position - transform.position;
            to.y = 0f;
            if (to.sqrMagnitude < 0.01f)
            {
                return;
            }
            float want = Quaternion.LookRotation(to).eulerAngles.y;
            float yaw = Mathf.MoveTowardsAngle(transform.eulerAngles.y, want, TurnSpeed * rate * dt);
            transform.rotation = Quaternion.Euler(0f, yaw, 0f);
        }

        private bool Ignored(Transform t) => ignoreUntil.TryGetValue(t, out float until) && Time.time < until;

        /// <summary>
        /// Refaz o caminho até o alvo e devolve o próximo canto. Sem caminho completo (alvo no teto da nave, numa
        /// passarela...) vai até o fim do caminho parcial; parado lá por GiveUpSeconds, larga o alvo.
        /// </summary>
        private Vector3 Steer(float dt)
        {
            if (onPlatform)
            {
                // sem NavMesh: direto até o alvo se ele está no mesmo nível e sem parede no meio
                corners.Clear();
                var me = transform.position;
                pathComplete = Mathf.Abs(target.position.y - me.y) < 1.5f &&
                    !Physics.Linecast(me + Vector3.up * 1.2f, target.position + Vector3.up * 1.2f, Mask, QueryTriggerInteraction.Ignore);
                unreachableFor = pathComplete ? 0f : unreachableFor + dt;
                return target.position;
            }
            repath -= dt;
            if (repath <= 0f)
            {
                repath = 0.5f;
                corners.Clear();
                navPath = navPath ?? new NavMeshPath();
                pathComplete = false;
                if (NavMesh.SamplePosition(transform.position, out var a, 2f, NavMesh.AllAreas) &&
                    NavMesh.SamplePosition(target.position, out var b, 2f, NavMesh.AllAreas) &&
                    NavMesh.CalculatePath(a.position, b.position, NavMesh.AllAreas, navPath))
                {
                    pathComplete = navPath.status == NavMeshPathStatus.PathComplete && Mathf.Abs(b.position.y - target.position.y) < 1.5f;
                    corners.AddRange(navPath.corners.Skip(1));
                }
                if (pathComplete)
                {
                    unreachableFor = 0f;
                }
            }
            if (!pathComplete)
            {
                unreachableFor += dt;
                if (unreachableFor > 1.2f && TryStartLeap())
                {
                    return transform.position;
                }
                if (unreachableFor > GiveUpSeconds && (corners.Count == 0 || Flat(corners[corners.Count - 1] - transform.position).magnitude < 1.5f))
                {
                    ignoreUntil[target] = Time.time + IgnoreSeconds;
                    Plugin.Log.LogInfo($"Abyss Watcher can't reach {target.name}; ignoring it for {IgnoreSeconds} s.");
                    unreachableFor = 0f;
                    target = null;
                    targetPlayer = null;
                    return transform.position;
                }
            }
            while (corners.Count > 0 && Flat(corners[0] - transform.position).magnitude < 0.6f)
            {
                corners.RemoveAt(0);
            }
            return corners.Count > 0 ? corners[0] : target.position;
        }

        private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

        private void FaceTo(Vector3 point, float dt, float rate)
        {
            var to = point - transform.position;
            to.y = 0f;
            if (to.sqrMagnitude < 0.01f)
            {
                return;
            }
            float want = Quaternion.LookRotation(to).eulerAngles.y;
            float yaw = Mathf.MoveTowardsAngle(transform.eulerAngles.y, want, TurnSpeed * rate * dt);
            transform.rotation = Quaternion.Euler(0f, yaw, 0f);
        }

        private void Chase(float dt)
        {
            if (target == null)
            {
                engaged = false;
                Enter(Mode.Idle);
                return;
            }
            var steer = Steer(dt);
            if (mode == Mode.Leap)
            {
                return;
            }
            if (onPlatform && !pathComplete && unreachableFor > 1.2f && TryStartLeap())
            {
                return;
            }
            if (target == null)
            {
                Enter(Mode.Idle);
                return;
            }
            float dist = Vector3.Distance(target.position, transform.position);
            if ((transform.position - stuckAt).sqrMagnitude > 0.25f)
            {
                stuckAt = transform.position;
                stuckFor = 0f;
                stuckStrikes = 0;
            }
            else
            {
                stuckFor += dt;
            }
            if (stuckFor > StuckSeconds && dist > 3f)
            {
                stuckFor = 0f;
                if (TryStartLeap())
                {
                    return;
                }
                if (++stuckStrikes >= 2)
                {
                    Plugin.Log.LogInfo($"Abyss Watcher is stuck at {transform.position} chasing {target.name} (path complete: {pathComplete}, {corners.Count} corners); ignoring it for {IgnoreSeconds} s.");
                    ignoreUntil[target] = Time.time + IgnoreSeconds;
                    stuckStrikes = 0;
                    target = null;
                    targetPlayer = null;
                    Enter(Mode.Idle);
                    return;
                }
            }
            // perto e com caminho direto: encara o alvo (para atacar); senão, segue o caminho
            if (dist < 6f && pathComplete && corners.Count <= 1)
            {
                Face(dt, 1f);
            }
            else
            {
                FaceTo(steer, dt, 1f);
            }
            string[] pool = dist < 4f ? Close : dist < 8f ? Mid : dist < 13f ? Far : null;
            var to = target.position - transform.position;
            to.y = 0f;
            // em cima do alvo não há lado para virar: ataca assim mesmo (o golpe o tira dali), senão trava para sempre
            float facing = to.magnitude < 0.5f ? 0f : Vector3.Angle(transform.forward, to);
            // de longe só ataca quem consegue alcançar (não golpeia o ar embaixo de uma passarela)
            bool canReach = pathComplete && stuckFor < 1f;
            if (pool != null && facing < 30f && (dist < 4f || (canReach && Random.value < dt * 1.5f)))
            {
                Enter(Mode.Attack);
                Play(pool[Random.Range(0, pool.Length)], 0.15f);
                return;
            }
            // no fim de um caminho que não chega: espera em guarda
            if (!pathComplete && corners.Count == 0)
            {
                Play(Idle, 0.3f, true);
                return;
            }
            bool run = dist > 9f;
            Play(run ? Run : Walk, 0.25f, true);
            // só anda quando está mais ou menos virado para o próximo canto (não desliza de lado nas curvas)
            var toSteer = Flat(steer - transform.position);
            if (toSteer.sqrMagnitude > 0.0001f && Vector3.Angle(transform.forward, toSteer) < 60f)
            {
                Move(transform.forward * ((run ? RunSpeed : WalkSpeed) * dt));
            }
        }

        private static int Mask => StartOfRound.Instance != null ? StartOfRound.Instance.collidersAndRoomMaskAndDefault : ~0;

        /// <summary>
        /// Alvo fora de alcance a pé (passarela, escada, em cima de algo; ou ele mesmo numa plataforma e o alvo
        /// lá embaixo): salta se o alvo está a até LeapMaxDistance na horizontal e o lugar de pouso tem espaço.
        /// </summary>
        private bool TryStartLeap()
        {
            if (targetPlayer == null || leapReady > 0f || mode == Mode.Leap || anim == null || anim[LeapClip] == null)
            {
                return false;
            }
            leapReady = 1f;
            if (LeapToward(target.position))
            {
                return true;
            }
            // o alvo está fora de alcance: salta para o canto mais longe do caminho que der (vence o trecho travado)
            for (int i = corners.Count - 1; i >= 0; i--)
            {
                if (Flat(corners[i] - transform.position).magnitude > 1.5f && LeapToward(corners[i]))
                {
                    return true;
                }
            }
            return false;
        }

        private bool LeapFail(string why)
        {
            if (why != lastLeapFail)
            {
                lastLeapFail = why;
                Plugin.Log.LogInfo($"Abyss Watcher can't leap: {why}.");
            }
            return false;
        }

        private bool LeapToward(Vector3 tp)
        {
            var me = transform.position;
            var flat = Flat(tp - me);
            float d = flat.magnitude;
            // preso numa plataforma com o alvo longe: desce pulando na direção dele (chão com NavMesh)
            if (onPlatform && d > LeapMaxDistance && d > 0.1f &&
                NavMesh.SamplePosition(me + flat / d * 7f + Vector3.down * 3f, out var down, 6f, NavMesh.AllAreas))
            {
                tp = down.position;
                flat = Flat(tp - me);
                d = flat.magnitude;
            }
            float dy = tp.y - me.y;
            if (d > LeapMaxDistance || dy > LeapMaxUp || dy < -LeapMaxDown)
            {
                return LeapFail($"out of range ({d:F0} m away, {dy:F0} m high)");
            }
            Vector3 land;
            if (NavMesh.SamplePosition(tp, out var nh, 1.5f, NavMesh.AllAreas) && Mathf.Abs(nh.position.y - tp.y) < 1f)
            {
                land = nh.position;
            }
            else
            {
                // um pouco antes do alvo (cai na frente dele), senão nele mesmo
                var near = d > 0.1f ? tp - flat / d * 1f : tp;
                if (!Ground(near, tp.y, out land) && !Ground(tp, tp.y, out land))
                {
                    return LeapFail("no ground at the landing spot");
                }
            }
            int mask = Mask;
            if (Physics.CheckCapsule(land + Vector3.up * 0.7f, land + Vector3.up * 2.1f, 0.4f, mask, QueryTriggerInteraction.Ignore))
            {
                return LeapFail("no room at the landing spot");
            }
            // nada no caminho do arco (teto, parede alta)
            float top = Mathf.Max(me.y, land.y) + 2.5f;
            if (Physics.Linecast(new Vector3(me.x, top, me.z), new Vector3(land.x, top, land.z), mask, QueryTriggerInteraction.Ignore))
            {
                return LeapFail("something above the arc");
            }
            leapReady = 3f;
            lastLeapFail = null;
            leapFrom = me;
            leapTo = land;
            leapArc = Mathf.Max(0f, land.y - me.y) + 1.5f;
            Enter(Mode.Leap);
            Play(LeapClip, 0.15f);
            Plugin.Log.LogInfo($"Abyss Watcher leaps {d:F1} m (height {dy:F1} m) toward {target.name}{(onPlatform ? " from a platform" : "")}.");
            return true;
        }

        private static bool Ground(Vector3 at, float nearY, out Vector3 point)
        {
            if (Physics.Raycast(at + Vector3.up * 1.5f, Vector3.down, out var hit, 4f, Mask, QueryTriggerInteraction.Ignore) && Mathf.Abs(hit.point.y - nearY) < 1.2f)
            {
                point = hit.point;
                return true;
            }
            point = at;
            return false;
        }

        /// <summary>Prepara virado para o pouso, voa num arco entre LeapT0 e LeapT1 e acerta na descida.</summary>
        private void LeapUpdate()
        {
            float t = ClipTime;
            if (t < LeapT0)
            {
                var to = Flat(leapTo - transform.position);
                if (to.sqrMagnitude > 0.01f)
                {
                    float yaw = Mathf.MoveTowardsAngle(transform.eulerAngles.y, Quaternion.LookRotation(to).eulerAngles.y, TurnSpeed * 1.5f * Time.deltaTime);
                    transform.rotation = Quaternion.Euler(0f, yaw, 0f);
                }
                leapFrom = transform.position;
            }
            else
            {
                float k = Mathf.Clamp01((t - LeapT0) / (LeapT1 - LeapT0));
                transform.position = Vector3.Lerp(leapFrom, leapTo, k) + Vector3.up * (leapArc * 4f * k * (1f - k));
            }
            HitWindows();
            if (t >= ClipLength - 0.05f)
            {
                transform.position = leapTo;
                onPlatform = !(NavMesh.SamplePosition(leapTo, out var nh, 0.6f, NavMesh.AllAreas) && Mathf.Abs(nh.position.y - leapTo.y) < 0.4f);
                unreachableFor = 0f;
                repath = 0f;
                recoverFor = 0.6f;
                Enter(Mode.Recover);
            }
        }

        /// <summary>Fora do NavMesh: anda se não há parede/corrimão na frente e há chão (não cai da borda).</summary>
        private void PlatformMove(Vector3 delta)
        {
            var from = transform.position;
            var dir = Flat(delta);
            float len = dir.magnitude;
            if (len < 0.00001f)
            {
                return;
            }
            int mask = Mask;
            if (Physics.CapsuleCast(from + Vector3.up * 0.6f, from + Vector3.up * 2f, 0.4f, dir / len, len + 0.05f, mask, QueryTriggerInteraction.Ignore))
            {
                return;
            }
            var to = from + dir;
            if (!Physics.Raycast(to + Vector3.up * 1f, Vector3.down, out var g, 1.6f, mask, QueryTriggerInteraction.Ignore))
            {
                return;
            }
            to.y = g.point.y;
            transform.position = to;
            // desceu de volta para onde há NavMesh
            if (NavMesh.SamplePosition(to, out var nh, 0.4f, NavMesh.AllAreas) && Mathf.Abs(nh.position.y - to.y) < 0.3f)
            {
                onPlatform = false;
            }
        }

        /// <summary>
        /// Anda no NavMesh: não atravessa paredes nem sai do mapa, e não "gruda" num NavMesh bem mais alto ou mais
        /// baixo (o teto da nave é uma ilha de NavMesh).
        /// </summary>
        private void Move(Vector3 delta)
        {
            if (onPlatform)
            {
                PlatformMove(delta);
                return;
            }
            var from = transform.position;
            var to = from + delta;
            if (NavMesh.Raycast(from, to, out var block, NavMesh.AllAreas))
            {
                to = block.position;
            }
            if (NavMesh.SamplePosition(to, out var hit, 1f, NavMesh.AllAreas))
            {
                if (Mathf.Abs(hit.position.y - from.y) > 0.8f + Mathf.Abs(delta.y))
                {
                    return;
                }
                to = hit.position;
            }
            transform.position = to;
        }

        /// <summary>Sem caminho até nenhum nó de IA de fora por umas checagens seguidas: volta para o mais perto.</summary>
        private void Unstuck()
        {
            if (onPlatform)
            {
                // em cima de algo de propósito (saltou atrás de alguém); sozinho lá por muito tempo, volta ao chão
                platformAlone = target != null ? 0f : platformAlone + 1.5f;
                if (platformAlone < 8f)
                {
                    return;
                }
                onPlatform = false;
                platformAlone = 0f;
                islandStrikes = 2;
            }
            var node = NearestReachableNode(transform.position, out bool reachable);
            bool roof = OnShipRoof(transform.position);
            if ((reachable && !roof) || node == null)
            {
                islandStrikes = 0;
                return;
            }
            if (++islandStrikes < (roof ? 1 : 3))
            {
                return;
            }
            islandStrikes = 0;
            if (NavMesh.SamplePosition(node.position, out var hit, 3f, NavMesh.AllAreas))
            {
                Plugin.Log.LogInfo($"Abyss Watcher was stranded at {transform.position}; back to the ground at {hit.position}.");
                transform.position = hit.position;
            }
        }

        /// <summary>
        /// Em cima da nave (teto, antenas): acima do teto da sala da nave e dentro da área dela (com folga). Em
        /// algumas luas o NavMesh do teto chega a ligar no chão, então só o caminho não basta para saber.
        /// </summary>
        public static bool OnShipRoof(Vector3 pos)
        {
            var room = StartOfRound.Instance != null ? StartOfRound.Instance.shipInnerRoomBounds : null;
            if (room == null)
            {
                return false;
            }
            var b = room.bounds;
            b.Expand(new Vector3(12f, 0f, 12f));
            return pos.y > b.max.y - 0.5f && pos.x > b.min.x && pos.x < b.max.x && pos.z > b.min.z && pos.z < b.max.z;
        }

        /// <summary>O nó de IA de fora mais perto; reachable = há caminho completo pelo NavMesh até ele.</summary>
        public static Transform NearestReachableNode(Vector3 from, out bool reachable)
        {
            reachable = false;
            var nodes = RoundManager.Instance != null ? RoundManager.Instance.outsideAINodes : null;
            if (nodes == null || nodes.Length == 0)
            {
                reachable = true;
                return null;
            }
            Transform best = null;
            float bestD = float.MaxValue;
            foreach (var n in nodes)
            {
                if (n == null)
                {
                    continue;
                }
                float d = (n.transform.position - from).sqrMagnitude;
                if (d < bestD)
                {
                    bestD = d;
                    best = n.transform;
                }
            }
            if (best == null || !NavMesh.SamplePosition(from, out var a, 1.5f, NavMesh.AllAreas) ||
                !NavMesh.SamplePosition(best.position, out var b, 3f, NavMesh.AllAreas))
            {
                return best;
            }
            var path = new NavMeshPath();
            reachable = NavMesh.CalculatePath(a.position, b.position, NavMesh.AllAreas, path) && path.status == NavMeshPathStatus.PathComplete;
            return best;
        }

        /// <summary>Um ponto perto de "near" no NavMesh do chão (com caminho até um nó de fora), ou o próprio nó.</summary>
        public static Vector3 GroundSpot(Vector3 near)
        {
            for (int i = 0; i < 12; i++)
            {
                var probe = near + (i == 0 ? Vector3.zero : Quaternion.Euler(0f, i * 30f, 0f) * Vector3.forward * (2f + i * 0.5f));
                if (!NavMesh.SamplePosition(probe, out var hit, 3f, NavMesh.AllAreas) || Mathf.Abs(hit.position.y - near.y) > 2f)
                {
                    continue;
                }
                NearestReachableNode(hit.position, out bool ok);
                if (ok && !OnShipRoof(hit.position))
                {
                    return hit.position;
                }
            }
            var node = NearestReachableNode(near, out _);
            return node != null && NavMesh.SamplePosition(node.position, out var nh, 3f, NavMesh.AllAreas) ? nh.position : near;
        }

        /// <summary>O movimento da raiz da animação (hkaDefaultAnimatedReferenceFrame), no espaço da raiz.</summary>
        private void RootMotion()
        {
            var data = AbyssWatcherData.Get(current);
            float t = ClipTime;
            if (data == null || data.Samples.Length < 2 || t <= lastMotionTime)
            {
                lastMotionTime = t;
                return;
            }
            var a = data.Sample(lastMotionTime);
            var b = data.Sample(t);
            lastMotionTime = t;
            // glb (x, y, z) → modelo girado 180° → raiz: (x, y, -z); o giro: -yaw
            var local = new Vector3(b.x - a.x, 0f, -(b.z - a.z));
            Move(transform.rotation * local);
            float dyaw = -(b.w - a.w) * Mathf.Rad2Deg;
            if (Mathf.Abs(dyaw) > 0.001f)
            {
                transform.rotation = Quaternion.Euler(0f, transform.eulerAngles.y + dyaw, 0f);
            }
        }

        /// <summary>Nas janelas de acerto do .tae: tudo dentro do arco à frente leva o golpe uma vez por janela.</summary>
        private void HitWindows()
        {
            var data = AbyssWatcherData.Get(current);
            if (data == null)
            {
                return;
            }
            float t = ClipTime;
            int open = -1;
            for (int i = 0; i < data.Hits.Count; i++)
            {
                if (t >= data.Hits[i].x && t <= data.Hits[i].y)
                {
                    open = i;
                    break;
                }
            }
            if (open != window)
            {
                window = open;
                hitThisWindow.Clear();
            }
            if (open < 0)
            {
                return;
            }
            var center = transform.position + transform.forward * 1.6f + Vector3.up * 1.2f;
            var dir = transform.forward;
            int damage = Mathf.Max(1, ModConfig.AbyssWatcherDamage.Value);
            foreach (var p in StartOfRound.Instance.allPlayerScripts)
            {
                if (p == null || !p.isPlayerControlled || p.isPlayerDead)
                {
                    continue;
                }
                var body = p.transform.position + Vector3.up * 1f;
                if (Vector3.Distance(body, center) > HitRadius + 0.4f || !hitThisWindow.Add((int)p.playerClientId))
                {
                    continue;
                }
                byte index = (byte)p.playerClientId;
                Net.ToAll("AWHitP", w =>
                {
                    w.WriteValueSafe(index);
                    w.WriteValueSafe(damage);
                    w.WriteValueSafe(dir);
                });
            }
            foreach (var w in All)
            {
                if (w == null || w == this || w.mode == Mode.Dead)
                {
                    continue;
                }
                var at = w.transform.position + Vector3.up * 1.2f;
                if (Vector3.Distance(at, center) > HitRadius + 0.4f || !hitThisWindow.Add(500 + w.id))
                {
                    continue;
                }
                w.HostInfight();
                Net.ToAll("AWSfx", m =>
                {
                    m.WriteValueSafe((byte)1);
                    m.WriteValueSafe(at);
                });
            }
            if (RoundManager.Instance == null || !ModConfig.AbyssWatcherFightsMonsters.Value)
            {
                return;
            }
            int monsterDamage = Mathf.Max(1, ModConfig.AbyssWatcherMonsterDamage.Value);
            foreach (var e in RoundManager.Instance.SpawnedEnemies)
            {
                if (!Fightable(e))
                {
                    continue;
                }
                if (Vector3.Distance(e.transform.position + Vector3.up, center) > HitRadius + 1f || !hitThisWindow.Add(1000 + e.GetInstanceID()))
                {
                    continue;
                }
                if (e is RadMechAI)
                {
                    Mario.OldBirdBreak.Hit(e, 1);
                }
                else
                {
                    e.HitEnemyOnLocalClient(monsterDamage, dir, null, true);
                }
                Plugin.Log.LogInfo($"Abyss Watcher hit {e.enemyType.enemyName} ({monsterDamage} damage, {e.enemyHP} hp before).");
                var hitAt = e.transform.position + Vector3.up;
                Net.ToAll("AWSfx", w =>
                {
                    w.WriteValueSafe((byte)0);
                    w.WriteValueSafe(hitAt);
                });
            }
        }

        /// <summary>Host: dano (força das armas do jogo). Cambaleia a cada tanto de dano; morre no zero.</summary>
        public void HostDamage(int force)
        {
            if (mode == Mode.Dead)
            {
                return;
            }
            hp -= Mathf.Max(1, force);
            poise += force;
            engaged = true;
            if (hp <= 0f)
            {
                HostDie();
                return;
            }
            if (poise >= Mathf.Max(1, ModConfig.AbyssWatcherPoise.Value) && mode != Mode.Stagger)
            {
                poise = 0f;
                Enter(Mode.Stagger);
                Play(Stagger, 0.1f);
            }
        }

        /// <summary>Uma linha por Watcher, para os testes.</summary>
        internal static string Report() => string.Join(" | ", All.ConvertAll(w => $"{w.id} {w.mode} hp {w.hp:0}"));

        /// <summary>Caiu, em qualquer cópia (o convidado só sabe pela animação).</summary>
        internal static bool IsDown(byte id) => Find(id) is AbyssWatcher w && w != null && w.Down;

        private bool Down => mode == Mode.Dead || current == Death;

        /// <summary>Host: o arco da zap gun está nele (todo frame), ou uma granada de luz estourou perto: cambaleia de novo e de novo.</summary>
        internal void HostShock()
        {
            if (!Net.IsHost || mode == Mode.Dead)
            {
                return;
            }
            engaged = true;
            if (mode != Mode.Stagger || ClipTime > ClipLength * 0.6f)
            {
                Enter(Mode.Stagger);
                Play(Stagger, 0.15f);
            }
        }

        /// <summary>Host: uma granada de luz a até 10 m, sem parede no meio.</summary>
        internal static void HostDazzle(Vector3 at)
        {
            foreach (var w in All)
            {
                if (w != null && (w.transform.position - at).sqrMagnitude < 100f &&
                    !Physics.Linecast(at + Vector3.up * 0.4f, w.transform.position + Vector3.up * 1.5f, StartOfRound.Instance.collidersAndRoomMaskAndDefault, QueryTriggerInteraction.Ignore))
                {
                    w.HostShock();
                }
            }
        }

        /// <summary>Golpe de outro da Legião. Os colegas nunca levam o principal abaixo de InfightFloor.</summary>
        private void HostInfight()
        {
            float force = Mathf.Max(1, ModConfig.AbyssWatcherInfightDamage.Value);
            if (lead)
            {
                force = Mathf.Min(force, hp - maxHp * InfightFloor);
            }
            if (force >= 1f)
            {
                HostDamage((int)force);
            }
        }

        /// <summary>Morreu: o principal leva os colegas junto, como no DS3.</summary>
        private void HostDie()
        {
            hp = 0f;
            Enter(Mode.Dead);
            Play(Death, 0.15f);
            Plugin.Log.LogInfo(lead ? "Abyss Watcher defeated." : "A companion Abyss Watcher fell.");
            if (lead)
            {
                foreach (var w in All)
                {
                    if (w != null && w != this && w.mode != Mode.Dead)
                    {
                        w.HostDie();
                    }
                }
            }
        }

        // ------------------------------------------------------------------
        // Rede
        // ------------------------------------------------------------------

        private void SendState()
        {
            int idx = clipNames != null && current != null ? clipNames.IndexOf(current) : -1;
            var pos = transform.position;
            float yaw = transform.eulerAngles.y;
            byte clip = (byte)Mathf.Clamp(idx, 0, 255);
            float time = ClipTime;
            short health = (short)Mathf.CeilToInt(hp);
            byte flags = (byte)((engaged ? 1 : 0) | (mode == Mode.Dead ? 2 : 0));
            byte me = id;
            Net.ToAll("AWState", w =>
            {
                w.WriteValueSafe(me);
                w.WriteValueSafe(pos);
                w.WriteValueSafe(yaw);
                w.WriteValueSafe(clip);
                w.WriteValueSafe(time);
                w.WriteValueSafe(health);
                w.WriteValueSafe(flags);
            }, NetworkDelivery.UnreliableSequenced);
        }

        private void OnState(FastBufferReader r)
        {
            r.ReadValueSafe(out Vector3 pos);
            r.ReadValueSafe(out float yaw);
            r.ReadValueSafe(out byte clip);
            r.ReadValueSafe(out float time);
            r.ReadValueSafe(out short health);
            r.ReadValueSafe(out byte flags);
            if (Net.IsHost)
            {
                return;
            }
            targetPos = pos;
            targetYaw = yaw;
            hp = health;
            engaged = (flags & 1) != 0;
            if ((flags & 2) != 0)
            {
                mode = Mode.Dead;
            }
            if (clipNames == null || clip >= clipNames.Count)
            {
                return;
            }
            string name = clipNames[clip];
            bool loop = name == Idle || name == Walk || name == Run;
            if (name != current)
            {
                Play(name, 0.15f, loop);
            }
            if (anim != null && anim[name] != null && Mathf.Abs(anim[name].time - time) > 0.2f)
            {
                anim[name].time = time;
            }
        }

        private void OnDestroy()
        {
            All.Remove(this);
            if (Instance == this)
            {
                Instance = null;
                AbyssWatcherBar.Hide();
            }
        }
    }

    /// <summary>A cápsula que as armas do jogo acertam (IHittable): o dano vai para o host.</summary>
    internal class AbyssWatcherHitbox : MonoBehaviour, IHittable, Items.IMortal
    {
        public byte Owner;

        public bool Down => AbyssWatcher.IsDown(Owner);

        public bool Hit(int force, Vector3 hitDirection, PlayerControllerB playerWhoHit = null, bool playHitSFX = false, int hitID = -1)
        {
            int f = Mathf.Max(1, force);
            byte owner = Owner;
            Net.ToHost("AWDmgUp", w =>
            {
                w.WriteValueSafe(owner);
                w.WriteValueSafe(f);
            });
            return true;
        }
    }

    /// <summary>Os dados do .tae (janelas de acerto) e o movimento da raiz de cada animação.</summary>
    internal sealed class AbyssWatcherData
    {
        public List<Vector2> Hits = new List<Vector2>();
        // (tempo, id do som) dos eventos 128-132 de tipo 1 (sons do personagem: fdp_c3040 "c<id>")
        public List<Vector2> Sounds = new List<Vector2>();
        public Vector4[] Samples = new Vector4[0];
        public float FrameDuration = 1f / 30f;

        private static Dictionary<string, AbyssWatcherData> all;

        public static void Load()
        {
            if (all != null)
            {
                return;
            }
            all = new Dictionary<string, AbyssWatcherData>();
            try
            {
                var tae = JObject.Parse(File.ReadAllText(Path.Combine(ModAssets.Folder, "abyss_watcher_tae.json")));
                var motion = JObject.Parse(File.ReadAllText(Path.Combine(ModAssets.Folder, "abyss_watcher_motion.json")));
                foreach (var p in motion)
                {
                    var d = new AbyssWatcherData { FrameDuration = (float)p.Value["frameDuration"] };
                    d.Samples = ((JArray)p.Value["samples"]).Select(s => new Vector4((float)s[0], (float)s[1], (float)s[2], (float)s[3])).ToArray();
                    if (tae[p.Key] is JObject t)
                    {
                        foreach (var h in (JArray)t["hits"])
                        {
                            d.Hits.Add(new Vector2((float)h[0], (float)h[1]));
                        }
                        foreach (var snd in (JArray)t["sounds"])
                        {
                            if ((int)snd[1] == 1)
                            {
                                d.Sounds.Add(new Vector2((float)snd[0], (int)snd[2]));
                            }
                        }
                    }
                    all[p.Key] = d;
                }
                Plugin.Log.LogInfo($"Abyss Watcher: {all.Count} animations with events and root motion.");
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogWarning("Abyss Watcher data failed to load: " + e.Message);
            }
        }

        public static AbyssWatcherData Get(string clip) => clip != null && all != null && all.TryGetValue(clip, out var d) ? d : null;

        /// <summary>Amostra (x, y, z, giro) no tempo t, interpolada entre os quadros.</summary>
        public Vector4 Sample(float t)
        {
            float f = t / FrameDuration;
            int i = Mathf.Clamp((int)f, 0, Samples.Length - 1);
            int j = Mathf.Min(i + 1, Samples.Length - 1);
            return Vector4.Lerp(Samples[i], Samples[j], Mathf.Clamp01(f - i));
        }
    }

    /// <summary>Quando aparece: à noite, fora da facility, raramente (uma tentativa por dia). Só o host.</summary>
    internal class AbyssWatcherDirector : MonoBehaviour
    {
        private int triedDay = -1;

        private void Update()
        {
            var sor = StartOfRound.Instance;
            if (!Net.IsHost || sor == null || TimeOfDay.Instance == null || !ModConfig.AbyssWatcherEnabled.Value)
            {
                return;
            }
            if (sor.inShipPhase || !sor.shipHasLanded || sor.currentLevel == null || !sor.currentLevel.planetHasTime || !sor.currentLevel.spawnEnemiesAndScrap)
            {
                return;
            }
            int day = sor.gameStats != null ? sor.gameStats.daysSpent : 0;
            if (triedDay == day || TimeOfDay.Instance.normalizedTimeOfDay < ModConfig.AbyssWatcherNightStart.Value || AbyssWatcher.Instance != null)
            {
                return;
            }
            triedDay = day;
            if (Random.value >= ModConfig.AbyssWatcherChance.Value)
            {
                Plugin.Log.LogInfo("Abyss Watcher: not tonight.");
                return;
            }
            var nodes = RoundManager.Instance != null ? RoundManager.Instance.outsideAINodes : null;
            if (nodes == null || nodes.Length == 0)
            {
                return;
            }
            var ship = sor.elevatorTransform.position;
            var far = nodes.Where(n => n != null && Vector3.Distance(n.transform.position, ship) > 40f).ToArray();
            var node = (far.Length > 0 ? far : nodes)[Random.Range(0, far.Length > 0 ? far.Length : nodes.Length)];
            Plugin.Log.LogInfo($"Abyss Watcher: natural night spawn (chance {ModConfig.AbyssWatcherChance.Value:P0}).");
            AbyssWatcher.HostSpawn(AbyssWatcher.GroundSpot(node.transform.position), Random.Range(0f, 360f));
        }
    }

    /// <summary>
    /// A barra de vida do chefe com as peças da HUD do próprio Dark Souls III (menu/01_common.tpf, MENU_PlayerHUD2:
    /// a moldura com os fios dourados e o fundo escuro, as faixas vermelha e amarela, os colchetes dos cantos de cima à
    /// esquerda e de baixo à direita): o nome em cima à esquerda, o dano acumulado em cima à direita, a vida perdida
    /// em amarelo que escoa depois de um instante.
    /// </summary>
    internal class AbyssWatcherBar : MonoBehaviour
    {
        // tamanho na tela de 1080 linhas, como a barra de chefe do DS3 (fina e longa)
        private const float Width = 1060f, Height = 17f;
        // a vida em "pontos do DS3" só para o número de dano (o Abyss Watcher tem uns 4750)
        private const float DisplayHp = 4750f;

        private static AbyssWatcherBar instance;
        private AbyssWatcher boss;
        private RectTransform root;
        private RawImage fill;
        private RawImage trail;
        private TextMeshProUGUI damageText;
        private float shown = 1f;
        private float trailValue = 1f;
        private float trailHold;
        private float damageSum;
        private float damageShow;
        private AudioSource music;
        private AudioSource layerB;
        private float musicLevel;
        private float layerLevel;

        public static void Show(AbyssWatcher boss)
        {
            if (instance == null)
            {
                var go = new GameObject("BowserMod.AbyssWatcherBar");
                DontDestroyOnLoad(go);
                instance = go.AddComponent<AbyssWatcherBar>();
                instance.Build();
            }
            instance.boss = boss;
            instance.shown = instance.trailValue = 1f;
            instance.damageSum = 0f;
        }

        public static void Hide()
        {
            if (instance != null)
            {
                instance.boss = null;
                instance.root.gameObject.SetActive(false);
            }
        }

        private void Build()
        {
            var canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 150;
            var scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 1f;
            root = new GameObject("Bar", typeof(RectTransform)).GetComponent<RectTransform>();
            root.SetParent(transform, false);
            root.anchorMin = root.anchorMax = new Vector2(0.5f, 0f);
            root.pivot = new Vector2(0.5f, 0f);
            root.anchoredPosition = new Vector2(0f, 110f);
            root.sizeDelta = new Vector2(Width, Height);

            string dir = Path.Combine(ModAssets.Folder, "textures");
            Texture2D Tex(string n)
            {
                string path = Path.Combine(dir, n + ".png");
                return File.Exists(path) ? MaterialFactory.LoadPng(path) : null;
            }
            // a moldura (fios dourados e fundo escuro) por baixo; as faixas por cima, no miolo (linhas 2-13 das 16)
            var frame = Raw("Frame", Tex("ds3_bar_frame"), root, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            float inset = Height * 2f / 16f;
            trail = Raw("Trail", Tex("ds3_bar_yellow"), root, Vector2.zero, Vector2.one, new Vector2(1f, inset), new Vector2(-1f, -inset));
            fill = Raw("Fill", Tex("ds3_bar_red"), root, Vector2.zero, Vector2.one, new Vector2(1f, inset), new Vector2(-1f, -inset));
            // as faixas vermelha e amarela têm um brilho no meio: usa só a parte de dentro (linhas 4-20 das 24)
            fill.uvRect = trail.uvRect = new Rect(0f, 4f / 24f, 1f, 16f / 24f);
            // colchetes: o de cima à esquerda e o de baixo à direita, um pouco para fora da moldura
            var capL = Raw("CapL", Tex("ds3_bar_cap_l"), root, new Vector2(0f, 1f), new Vector2(0f, 1f), Vector2.zero, Vector2.zero);
            capL.rectTransform.pivot = new Vector2(0f, 1f);
            capL.rectTransform.sizeDelta = new Vector2(43f, 23f);
            capL.rectTransform.anchoredPosition = new Vector2(-9f, 7f);
            var capR = Raw("CapR", Tex("ds3_bar_cap_r"), root, new Vector2(1f, 0f), new Vector2(1f, 0f), Vector2.zero, Vector2.zero);
            capR.rectTransform.pivot = new Vector2(1f, 0f);
            capR.rectTransform.sizeDelta = new Vector2(44f, 25f);
            capR.rectTransform.anchoredPosition = new Vector2(9f, -7f);

            var font = SerifFont();
            var name = Text("Name", font, 30f, TextAlignmentOptions.BottomLeft);
            name.text = "Abyss Watchers";
            name.rectTransform.anchoredPosition = new Vector2(4f, 6f);
            damageText = Text("Damage", font, 26f, TextAlignmentOptions.BottomRight);
            damageText.rectTransform.anchoredPosition = new Vector2(-4f, 6f);
            damageText.text = "";
            root.gameObject.SetActive(false);
            music = MusicSource();
            layerB = MusicSource();
        }

        private static RawImage Raw(string name, Texture2D tex, Transform parent, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax)
        {
            var img = new GameObject(name, typeof(RectTransform)).AddComponent<RawImage>();
            img.transform.SetParent(parent, false);
            img.texture = tex;
            img.raycastTarget = false;
            if (tex == null)
            {
                img.color = new Color(0.1f, 0.08f, 0.08f, 0.8f);
            }
            var r = img.rectTransform;
            r.anchorMin = aMin;
            r.anchorMax = aMax;
            r.offsetMin = oMin;
            r.offsetMax = oMax;
            return img;
        }

        private TextMeshProUGUI Text(string name, TMP_FontAsset font, float size, TextAlignmentOptions align)
        {
            var t = new GameObject(name, typeof(RectTransform)).AddComponent<TextMeshProUGUI>();
            t.transform.SetParent(root, false);
            if (font != null)
            {
                t.font = font;
            }
            t.fontSize = size;
            t.alignment = align;
            t.color = new Color(0.93f, 0.91f, 0.86f);
            t.raycastTarget = false;
            t.enableWordWrapping = false;
            // sombra escura em volta, como o texto da HUD do DS3
            t.outlineWidth = 0.18f;
            t.outlineColor = new Color32(0, 0, 0, 200);
            var r = t.rectTransform;
            r.anchorMin = new Vector2(0f, 1f);
            r.anchorMax = new Vector2(1f, 1f);
            r.pivot = new Vector2(0.5f, 0f);
            r.sizeDelta = new Vector2(0f, 40f);
            return t;
        }

        /// <summary>
        /// Uma fonte serifada do Windows, perto da do DS3 (que fica dentro da interface Scaleform do jogo); sem ela, a
        /// fonte do chat do Lethal.
        /// </summary>
        private static TMP_FontAsset SerifFont()
        {
            foreach (var name in new[] { "Garamond", "Georgia", "Palatino Linotype", "Times New Roman" })
            {
                try
                {
                    var os = Font.CreateDynamicFontFromOSFont(name, 64);
                    if (os == null)
                    {
                        continue;
                    }
                    var asset = TMP_FontAsset.CreateFontAsset(os);
                    if (asset != null)
                    {
                        asset.name = "BowserMod.DS3." + name;
                        Plugin.Log.LogInfo($"Abyss Watcher bar font: {name}.");
                        return asset;
                    }
                }
                catch (System.Exception e)
                {
                    Plugin.Log.LogWarning($"Font {name} failed: {e.Message}");
                }
            }
            return HUDManager.Instance != null && HUDManager.Instance.chatText != null ? HUDManager.Instance.chatText.font : null;
        }

        private AudioSource MusicSource()
        {
            var src = gameObject.AddComponent<AudioSource>();
            src.playOnAwake = false;
            src.loop = true;
            src.spatialBlend = 0f;
            src.priority = 0;
            return src;
        }

        /// <summary>A música do chefe: entra e sai devagar com a barra; abaixo de metade da vida troca para a música da fase 2.</summary>
        private void Music(bool on)
        {
            if (music == null)
            {
                return;
            }
            if (on && music.clip == null)
            {
                // com loop do próprio FSB5 (audio.json "music": loopStart/loopEnd); decodificar em laço dava ruído
                music.clip = ModAudio.Music("aw_music_a") ?? ModAudio.Clip("aw_music_a");
                layerB.clip = ModAudio.Music("aw_music_b") ?? ModAudio.Clip("aw_music_b");
                if (music.clip == null)
                {
                    Plugin.Log.LogWarning("Abyss Watcher music (aw_music_a.wav) not found.");
                }
            }
            if (music.outputAudioMixerGroup == null)
            {
                music.outputAudioMixerGroup = layerB.outputAudioMixerGroup = ModAudio.MixerGroup;
            }
            musicLevel = Mathf.MoveTowards(musicLevel, on ? 1f : 0f, Time.deltaTime / (on ? 1.5f : 3f));
            bool phase2 = boss != null && boss.Health01 < 0.5f;
            layerLevel = Mathf.MoveTowards(layerLevel, phase2 ? 1f : 0f, Time.deltaTime / 2f);
            // A = fase 1 (sm33 m330000000, começa com o sino), B = fase 2 (m330000001): faixas diferentes; a fase 2
            // começa B do início e A some
            music.volume = musicLevel * (layerB.clip != null ? 1f - layerLevel : 1f) * ModAudio.MusicVolume;
            layerB.volume = musicLevel * layerLevel * ModAudio.MusicVolume;
            if (musicLevel > 0f && !music.isPlaying && !layerB.isPlaying && music.clip != null)
            {
                ModAudio.RestartMusic("aw_music_a");
                music.timeSamples = 0;
                music.Play();
                Plugin.Log.LogInfo("Abyss Watcher music started.");
            }
            if (phase2 && musicLevel > 0f && layerB.clip != null && !layerB.isPlaying)
            {
                ModAudio.RestartMusic("aw_music_b");
                layerB.timeSamples = 0;
                layerB.Play();
                Plugin.Log.LogInfo("Abyss Watcher music: phase 2.");
            }
            if (layerLevel >= 1f && music.isPlaying)
            {
                music.Stop();
            }
            else if (musicLevel <= 0f && (music.isPlaying || layerB.isPlaying))
            {
                music.Stop();
                layerB.Stop();
                layerLevel = 0f;
            }
        }

        /// <summary>A faixa vai até "value" da largura (o recorte da textura acompanha, sem esticar).</summary>
        private static void SetFill(RawImage img, float value)
        {
            var r = img.rectTransform;
            r.anchorMax = new Vector2(value, 1f);
            var uv = img.uvRect;
            img.uvRect = new Rect(uv.x, uv.y, Mathf.Max(0.001f, value), uv.height);
        }

        private void LateUpdate()
        {
            var local = GameNetworkManager.Instance != null ? GameNetworkManager.Instance.localPlayerController : null;
            bool show = boss != null && boss.Engaged && local != null && !local.isPlayerDead &&
                        Vector3.Distance(local.transform.position, boss.transform.position) < 50f;
            if (root.gameObject.activeSelf != show)
            {
                root.gameObject.SetActive(show);
            }
            Music(show);
            if (!show)
            {
                return;
            }
            float value = boss.Health01;
            if (value < shown)
            {
                // como no DS3: o dano soma enquanto os golpes vêm seguidos; a parte amarela espera e escoa
                damageSum += (shown - value) * DisplayHp;
                damageShow = 2.2f;
                trailHold = 0.8f;
            }
            shown = value;
            trailHold -= Time.deltaTime;
            if (trailHold <= 0f)
            {
                trailValue = Mathf.MoveTowards(trailValue, shown, Time.deltaTime * 0.5f);
            }
            trailValue = Mathf.Max(trailValue, shown);
            damageShow -= Time.deltaTime;
            if (damageShow <= 0f)
            {
                damageSum = 0f;
            }
            damageText.text = damageSum > 0f ? Mathf.RoundToInt(damageSum).ToString() : "";
            SetFill(fill, shown);
            SetFill(trail, trailValue);
        }
    }
}

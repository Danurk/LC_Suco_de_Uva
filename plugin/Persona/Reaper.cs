using System.Collections;
using System.Collections.Generic;
using System.Linq;
using BowserMod.Assets;
using GameNetcodeStuff;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.UI;

namespace BowserMod.Persona
{
    /// <summary>
    /// O Reaper ("Death") do Persona 3 Reload no Lethal: quem fica tempo demais dentro da facility (cronômetro por
    /// jogador, contínuo; sair zera) é caçado por ele, como em um andar do Tartarus. Imbatível; some quando o caçado
    /// sai da facility ou morre (ou vai atrás de outro que também passou do tempo).
    /// Segue o alvo para qualquer lugar da facility: destranca e abre portas (as de segurança também), usa o
    /// elevador da mina (chama, entra, aperta o botão, sai do outro lado) e, sem progresso por um tempo, atravessa e
    /// reaparece fora da vista do alvo. Host decide tudo e manda a todos 15 vezes por segundo (como o Bowser).
    /// Modelo, animações e sons do próprio P3 Reload (Em0131; Persona/tools/P3RTool): flutua no idle de batalha,
    /// avança com a corrida, golpeia com o ataque de masmorra (o dano sai no quadro do golpe) e de vez em quando ergue
    /// o revólver e dá uns tiros para cima (as "magias" A -> C -> E), que chamam os monstros. Correntes chacoalham
    /// enquanto ele anda. Sem o reaper.glb, a figura provisória.
    /// </summary>
    internal class Reaper : MonoBehaviour
    {
        public static Reaper Instance { get; private set; }

        private const float SendInterval = 1f / 15f;
        private const float Reach = 1.7f;
        private const float HitCooldown = 1.3f;
        private const float StuckSeconds = 10f;
        private const float NoRouteSeconds = 45f;
        /// <summary>Do começo da digitação no terminal até a porta de segurança abrir.</summary>
        private const float HackSeconds = 1.1f;
        private const float FloatHeight = 0.25f;
        // o modelo tem 2,8 m; menor cabe nas portas da facility
        private const float ModelScale = 0.85f;
        private const string ClipIdle = "BTL0001_BASE_Idle", ClipRun = "BTL0004_BASE_Run", ClipSwing = "DNG0005_BASE_Attack",
            ClipRaise = "BTL0006_BASE_MagicA", ClipFire = "BTL0008_BASE_MagicC", ClipLower = "BTL0010_BASE_MagicE";
        /// <summary>Quadro do golpe no ataque de masmorra (as armas descem em ~0,85 s de 2 s).</summary>
        private const float StrikeTime = 0.85f;
        private const float SwingSeconds = 2f;
        /// <summary>O tranco do recuo na magia C (o tiro).</summary>
        private const float FireShotTime = 0.33f;
        private const byte ActSwing = 0, ActShoot = 1, ActAim = 2, ActRise = 3;
        private const float AimMinDistance = 4f;
        private const float AimMaxDistance = 25f;
        /// <summary>Quanto antes do tiro a mira trava (a chance de sair da linha).</summary>
        private const float AimLockSeconds = 0.4f;
        /// <summary>Distância máxima da linha de tiro até o peito do jogador.</summary>
        private const float ShotRadius = 0.6f;

        private enum Mode : byte
        {
            Chase,
            ToElevator,
            Leaving,
        }

        // host
        private PlayerControllerB target;
        private Mode mode;
        private float modeTime;
        private readonly List<Vector3> path = new List<Vector3>();
        private float repath;
        private float doorCheck;
        private float hitReady;
        private float bestDistance;
        private float lastProgress;
        private float lastRoute;
        private DoorLock doorGoal;
        private Vector3 doorSide;
        private Vector3 progressPos;
        private bool pathComplete;
        private MineshaftElevatorController elevator;
        private float lastSend;
        private float fade = 1f;
        private float strikeAt = -1f;
        private float shootTimer;
        private float aimLockAt;
        private float aimFireAt = -1f;
        private bool aimLocked;
        private Vector3 aimDirection;
        private float riseAt;
        private bool risen;

        // clientes
        private Vector3 targetPos;
        private float targetYaw;
        private Transform body;

        // todos: modelo e animação
        private Animation anim;
        private ScanNodeProperties scanNode;
        private string currentClip;
        private Transform gunL, gunR;
        private float actionLeft;
        private Vector3 lastPos;
        private float moveSpeed;
        private float chainTimer;
        /// <summary>Multiplicador de andar e de todas as ações; passa de 1 com o Heat Riser.</summary>
        private float rate = 1f;
        private bool aiming;
        private float aimBlend;
        private float aimTrackUntil;
        private int aimPlayer;
        private Vector3 aimPoint;
        private Transform aimGun;

        public static void Register()
        {
            Net.On("RSpawn", (s, r) =>
            {
                r.ReadValueSafe(out Vector3 pos);
                r.ReadValueSafe(out byte index);
                Spawn(pos, index);
            });
            Net.On("RState", (s, r) => Instance?.OnState(r));
            Net.On("RAct", (s, r) =>
            {
                r.ReadValueSafe(out byte kind);
                r.ReadValueSafe(out byte shots);
                Instance?.OnAct(kind, shots);
            });
            Net.On("RHack", (s, r) =>
            {
                // roda no próprio terminal: termina mesmo se o Reaper sumir no meio
                var terminal = FindObjectOfType<Terminal>();
                if (terminal != null)
                {
                    terminal.StartCoroutine(HackTerminal(terminal));
                }
            });
            Net.On("RGone", (s, r) =>
            {
                Despawn();
                // quem ele caçava recomeça a contar (senão ele voltaria no quadro seguinte)
                ReaperDirector.ResetAll();
            });
            Net.On("RHit", (s, r) =>
            {
                r.ReadValueSafe(out byte index);
                r.ReadValueSafe(out int damage);
                r.ReadValueSafe(out Vector3 dir);
                var local = GameNetworkManager.Instance != null ? GameNetworkManager.Instance.localPlayerController : null;
                if (local != null && (int)local.playerClientId == index && !local.isPlayerDead)
                {
                    local.DamagePlayer(damage, true, true, CauseOfDeath.Unknown, 0, false, dir * 25f);
                    // o golpe tem peso: tela tremendo forte e arremessado para trás (o Mario também, pelo empurrão)
                    HUDManager.Instance.ShakeCamera(ScreenShakeType.VeryStrong);
                    var flat = new Vector3(dir.x, 0f, dir.z).normalized;
                    local.externalForceAutoFade += flat * 22f + Vector3.up * 6f;
                }
            });
            var go = new GameObject("BowserMod.ReaperDirector");
            DontDestroyOnLoad(go);
            go.hideFlags = HideFlags.HideAndDontSave;
            go.AddComponent<ReaperDirector>();
        }

        // ------------------------------------------------------------------
        // Aparecer e sumir
        // ------------------------------------------------------------------

        /// <summary>Host: o Reaper entra pela porta da facility e vem atrás deste jogador.</summary>
        public static void HostSpawnFor(PlayerControllerB player)
        {
            if (!Net.IsHost || Instance != null || player == null)
            {
                return;
            }
            var pos = SpawnPoint(player);
            byte index = (byte)player.playerClientId;
            Net.ToAll("RSpawn", w =>
            {
                w.WriteValueSafe(pos);
                w.WriteValueSafe(index);
            });
            Plugin.Log.LogInfo($"The Reaper came in through the facility door for {player.playerUsername} ({pos}).");
        }

        /// <summary>
        /// Ele entra pela porta principal da facility (o lado de dentro dela) e faz o caminho todo até o alvo; sem
        /// essa porta (ou sem caminho dela até o alvo), a qualquer porta de dentro; senão, um ponto longe do alvo.
        /// </summary>
        private static Vector3 SpawnPoint(PlayerControllerB player)
        {
            var from = player.transform.position;
            var doors = FindObjectsOfType<EntranceTeleport>()
                .Where(e => e != null && !e.isEntranceToBuilding && e.entrancePoint != null)
                .OrderBy(e => e.entranceId == 0 ? 0 : 1)
                .ThenBy(e => Vector3.Distance(e.entrancePoint.position, from));
            foreach (var door in doors)
            {
                var at = door.entrancePoint.position;
                if (NavMesh.SamplePosition(at, out var hit, 3f, NavMesh.AllAreas) && (door.entranceId == 0 || Reachable(hit.position, from)))
                {
                    return hit.position;
                }
            }
            return FarPoint(player);
        }

        private static Vector3 FarPoint(PlayerControllerB player)
        {
            var from = player.transform.position;
            var nodes = RoundManager.Instance != null ? RoundManager.Instance.insideAINodes : null;
            if (nodes != null && nodes.Length > 0)
            {
                var good = nodes.Where(n => n != null)
                    .Select(n => n.transform.position)
                    .Where(p => { float d = Vector3.Distance(p, from); return d > 25f && d < 45f; })
                    .Where(p => Reachable(p, from))
                    .ToList();
                if (good.Count > 0)
                {
                    return good[Random.Range(0, good.Count)];
                }
                // sem ponto bom: o nó mais longe (até 60 m)
                var far = nodes.Where(n => n != null).Select(n => n.transform.position)
                    .Where(p => Vector3.Distance(p, from) < 60f).OrderByDescending(p => Vector3.Distance(p, from)).FirstOrDefault();
                if (far != Vector3.zero)
                {
                    return far;
                }
            }
            return from - player.transform.forward * 20f;
        }

        private static bool Reachable(Vector3 a, Vector3 b)
        {
            if (!NavMesh.SamplePosition(a, out var ha, 2f, NavMesh.AllAreas) || !NavMesh.SamplePosition(b, out var hb, 2f, NavMesh.AllAreas))
            {
                return false;
            }
            var p = new NavMeshPath();
            return NavMesh.CalculatePath(ha.position, hb.position, NavMesh.AllAreas, p) && p.status == NavMeshPathStatus.PathComplete;
        }

        private static void Spawn(Vector3 pos, byte index)
        {
            Despawn();
            var root = new GameObject("BowserMod.Reaper");
            root.transform.position = pos;
            var r = root.AddComponent<Reaper>();
            r.targetPos = pos;
            var players = StartOfRound.Instance.allPlayerScripts;
            r.target = index < players.Length ? players[index] : null;
            r.BuildBody(root.transform);
            r.lastPos = pos;
            r.shootTimer = Random.Range(6f, 12f);
            r.riseAt = Time.time + ModConfig.ReaperHeatRiserSeconds.Value;
            r.bestDistance = float.MaxValue;
            r.lastProgress = r.lastRoute = Time.time;
            // a pá acerta, mas ele não sente nada
            var hit = new GameObject("Hitbox");
            hit.layer = 19;
            hit.transform.SetParent(root.transform, false);
            var cap = hit.AddComponent<CapsuleCollider>();
            cap.isTrigger = true;
            cap.radius = 0.5f;
            cap.height = 2.4f;
            cap.center = new Vector3(0f, 1.2f, 0f);
            hit.AddComponent<ReaperHitbox>();
            World.Voices.Put(hit, "Reaper", () => true);
            World.RadarDot.Add(root.transform);
            r.scanNode = World.ScanNode.Create(root.transform, new Vector3(0f, 1.8f, 0f), "Reaper", "Run.", World.ScanNode.Danger, 1, 60);
            Instance = r;
            var local = GameNetworkManager.Instance != null ? GameNetworkManager.Instance.localPlayerController : null;
            if (local != null && local == r.target)
            {
                World.Hints.Tip("???", "You stayed too long. Something just came through the main entrance. It is coming for you.", isWarning: true);
            }
        }

        public static void Despawn()
        {
            if (Instance != null)
            {
                Destroy(Instance.gameObject);
                Instance = null;
            }
        }

        // ------------------------------------------------------------------
        // Laço
        // ------------------------------------------------------------------

        private void Update()
        {
            if (scanNode != null)
            {
                // o terminal pode carregar depois: o ID da ficha chega aqui quando existir
                scanNode.creatureScanID = World.Bestiary.Reaper.FileId;
            }
            if (Net.IsHost)
            {
                HostUpdate(Time.deltaTime);
                if (Time.time - lastSend >= SendInterval)
                {
                    lastSend = Time.time;
                    SendState();
                }
            }
            else
            {
                transform.position = Vector3.Lerp(transform.position, targetPos, Mathf.Clamp01(Time.deltaTime * 10f));
                var e = transform.eulerAngles;
                transform.rotation = Quaternion.Euler(0f, Mathf.LerpAngle(e.y, targetYaw, Mathf.Clamp01(Time.deltaTime * 10f)), 0f);
            }
            // o provisório flutua e balança devagar (o modelo do P3R já flutua na animação)
            if (body != null && anim == null)
            {
                body.localPosition = new Vector3(0f, FloatHeight + Mathf.Sin(Time.time * 1.6f) * 0.08f, 0f);
            }
            Animate(Time.deltaTime);
        }

        // ------------------------------------------------------------------
        // Modelo, animação e som (em todos)
        // ------------------------------------------------------------------

        private void BuildBody(Transform root)
        {
            var glb = ModAssets.Reaper;
            if (glb == null)
            {
                Plugin.Log.LogWarning("Reaper model (reaper.glb) not found; using the placeholder.");
                body = ReaperPlaceholder.Build(root);
                return;
            }
            var go = glb.Spawn(root.position, root.rotation, ModelScale, root);
            body = go.transform;
            anim = go.GetComponent<Animation>();
            if (anim != null)
            {
                foreach (AnimationState st in anim)
                {
                    st.wrapMode = st.name == ClipIdle || st.name == ClipRun ? WrapMode.Loop : WrapMode.ClampForever;
                }
                Play(ClipIdle, 0f);
            }
            foreach (var t in go.GetComponentsInChildren<Transform>())
            {
                if (t.name == "Jnt_L_Gun_00")
                {
                    gunL = t;
                }
                else if (t.name == "Jnt_R_Gun_00")
                {
                    gunR = t;
                }
            }
        }

        private void Play(string clip, float fade, bool restart = false)
        {
            if (anim == null || anim[clip] == null || (clip == currentClip && !restart))
            {
                return;
            }
            if (restart)
            {
                anim.Rewind(clip);
            }
            if (fade <= 0f)
            {
                anim.Play(clip);
            }
            else
            {
                anim.CrossFade(clip, fade);
            }
            currentClip = clip;
        }

        private float Length(string clip) => (anim != null && anim[clip] != null ? anim[clip].length : 1f) / rate;

        /// <summary>Idle ou corrida pela velocidade de verdade (no host e nos clientes); correntes enquanto anda.</summary>
        private void Animate(float dt)
        {
            if (dt <= 0f)
            {
                return;
            }
            var delta = transform.position - lastPos;
            lastPos = transform.position;
            delta.y = 0f;
            float speed = delta.magnitude / dt;
            // atravessar/elevador não contam
            moveSpeed = Mathf.Lerp(moveSpeed, speed > 20f ? 0f : speed, Mathf.Clamp01(dt * 6f));
            actionLeft -= dt;
            if (actionLeft <= 0f)
            {
                Play(moveSpeed > 0.4f ? ClipRun : ClipIdle, 0.3f);
            }
            chainTimer -= dt;
            if (chainTimer <= 0f)
            {
                bool moving = moveSpeed > 0.4f;
                chainTimer = moving ? Random.Range(0.8f, 1.5f) : Random.Range(3f, 6f);
                ModAudio.PlayAt("reaper_chain_" + Random.Range(1, 6), transform.position + Vector3.up * 1.5f, moving ? 0.9f : 0.6f, 3f, 30f);
            }
        }

        /// <summary>Golpe ou tiros para cima, vindos do host (todos tocam a mesma sequência).</summary>
        private void OnAct(byte kind, byte shots)
        {
            StopAllCoroutines();
            if (kind == ActSwing)
            {
                actionLeft = SwingSeconds / rate;
                Play(ClipSwing, 0.15f, restart: true);
                ModAudio.PlayAt("reaper_chain_" + Random.Range(1, 6), transform.position + Vector3.up * 1.5f, 1f, 3f, 30f, 0.5f);
                // o impacto no quadro em que as armas descem (sons de golpe do próprio Em0131)
                ModAudio.PlayAt("reaper_strike_" + Random.Range(1, 5), transform.position + transform.forward * 1.2f + Vector3.up * 1.2f, 1f, 5f, 40f, StrikeTime / rate);
            }
            else if (kind == ActRise)
            {
                StartCoroutine(HeatRiser(shots / 100f));
            }
            else if (kind == ActAim)
            {
                aimPlayer = shots;
                aimGun = null;
                aiming = true;
                aimTrackUntil = Time.time + Mathf.Max(0f, Length(ClipRaise) - 0.1f) + FireShotTime / rate - AimLockSeconds;
                StartCoroutine(Shoot(1));
            }
            else
            {
                StartCoroutine(Shoot(Mathf.Clamp(shots, 1, 4)));
            }
        }

        /// <summary>Ergue o revólver (magia A), atira 1-3 vezes (magia C, o recuo em 0,33 s) e abaixa (magia E).</summary>
        private IEnumerator Shoot(int shots)
        {
            float raise = Length(ClipRaise), fire = Length(ClipFire), lower = Length(ClipLower);
            actionLeft = raise + shots * fire + lower;
            Play(ClipRaise, 0.2f, restart: true);
            yield return new WaitForSeconds(Mathf.Max(0f, raise - 0.1f));
            for (int i = 0; i < shots; i++)
            {
                Play(ClipFire, 0.1f, restart: true);
                yield return new WaitForSeconds(FireShotTime / rate);
                Fire();
                yield return new WaitForSeconds(Mathf.Max(0f, fire - FireShotTime / rate - 0.1f));
            }
            aiming = false;
            Play(ClipLower, 0.15f, restart: true);
        }

        /// <summary>Ergue a arma, as auras sobem com o som do Heat Riser e, ao baixar, ele já está mais rápido em tudo.</summary>
        private IEnumerator HeatRiser(float newRate)
        {
            float raise = Length(ClipRaise), lower = Length(ClipLower);
            actionLeft = raise + lower;
            Play(ClipRaise, 0.2f, restart: true);
            HeatRiserFx.Attach(transform);
            ModAudio.PlayAt("reaper_heat_riser", transform.position + Vector3.up * 1.5f, 1f, 8f, 50f);
            yield return new WaitForSeconds(Mathf.Max(0f, raise - 0.1f));
            rate = newRate;
            if (anim != null)
            {
                foreach (AnimationState st in anim)
                {
                    st.speed = rate;
                }
            }
            Play(ClipLower, 0.15f, restart: true);
        }

        /// <summary>Um tiro para o alto: som do P3R, clarão na boca do cano erguido e barulho que atrai monstros.</summary>
        private void Fire()
        {
            var gun = gunL != null && gunR != null ? (gunL.position.y > gunR.position.y ? gunL : gunR) : (gunL ?? gunR);
            var barrel = aiming ? (aimPoint - (gun != null ? gun.position : transform.position)).normalized : Vector3.up;
            var muzzle = gun != null ? gun.position + barrel * 0.65f * ModelScale : transform.position + Vector3.up * 3f;
            ModAudio.PlayAt("reaper_gun_" + Random.Range(1, 4), muzzle, 1f, 6f, 60f);
            ReaperPlaceholder.MuzzleFlash(muzzle);
            if (Net.IsHost && RoundManager.Instance != null)
            {
                RoundManager.Instance.PlayAudibleNoise(muzzle, 30f, 1f, 0, false, 0);
            }
        }

        private void HostUpdate(float dt)
        {
            modeTime += dt;
            if (mode == Mode.Leaving)
            {
                fade -= dt;
                if (fade <= 0f)
                {
                    Net.ToAll("RGone", w => { });
                    mode = Mode.Chase;
                    enabled = false;
                }
                return;
            }
            if (!ValidTarget(target))
            {
                // outro que também passou do tempo; senão, vai embora
                target = ReaperDirector.NextOverdue(target);
                if (target == null)
                {
                    Plugin.Log.LogInfo("The Reaper left (its target got out or died).");
                    mode = Mode.Leaving;
                    return;
                }
                Enter(Mode.Chase);
            }
            doorCheck -= dt;
            if (doorCheck <= 0f)
            {
                doorCheck = 0.2f;
                ForceDoors();
            }
            Attack(dt);
            Strike();
            StartHeatRiser();
            ShootUp(dt);
            AimedShot();
            switch (mode)
            {
                case Mode.Chase:
                    Chase(dt);
                    break;
                case Mode.ToElevator:
                    ElevatorStep(dt);
                    break;
            }
        }

        private void Enter(Mode m)
        {
            mode = m;
            modeTime = 0f;
            path.Clear();
            repath = 0f;
        }

        /// <summary>
        /// Dentro da facility de verdade: a arena do Bowser (pelo cano) também conta como "dentro" para o jogo, mas
        /// lá ele não entra nem caça.
        /// </summary>
        public static bool InFacility(PlayerControllerB p) => p.isInsideFactory && !Sm64Space.IsInArena(p.transform.position)
            && !World.BackroomsManager.IsIn(p.transform.position)
            // as profundezas da Company ainda não têm NavMesh: monstros nasciam lá e ficavam parados
            && !Company.DepthsManager.InDepths(p.transform.position);

        private static bool ValidTarget(PlayerControllerB p) =>
            p != null && p.isPlayerControlled && !p.isPlayerDead && InFacility(p);

        // golpeando ou atirando ele quase para
        private float Speed => Mathf.Max(0.5f, ModConfig.ReaperSpeed.Value) * rate * (actionLeft > 0f ? 0.3f : 1f);

        /// <summary>
        /// Persegue pelo NavMesh (caminho refeito a cada meio segundo). Caminho incompleto: tenta o elevador; senão
        /// anda o que dá (as portas abrem no caminho). Sem chegar perto por StuckSeconds: atravessa.
        /// </summary>
        private void Chase(float dt)
        {
            repath -= dt;
            if (repath <= 0f)
            {
                repath = 0.5f;
                pathComplete = PathTo(target.transform.position) == NavMeshPathStatus.PathComplete;
                if (pathComplete)
                {
                    lastRoute = Time.time;
                    doorGoal = null;
                }
                else
                {
                    if (TryElevator())
                    {
                        return;
                    }
                    RouteToLockedDoor();
                }
            }
            // progresso = andando, mesmo que o percurso dê voltas e se afaste do alvo; parado por StuckSeconds
            // (nada a abrir) ou sem rota até o alvo por NoRouteSeconds: atravessa
            float d = Vector3.Distance(transform.position, target.transform.position);
            if (d < bestDistance - 1f || (path.Count > 0 && Vector3.Distance(transform.position, progressPos) > 1f))
            {
                bestDistance = Mathf.Min(bestDistance, d);
                progressPos = transform.position;
                lastProgress = Time.time;
            }
            if (d > 6f && (Time.time - lastProgress > StuckSeconds || Time.time - lastRoute > NoRouteSeconds))
            {
                Phase();
                return;
            }
            FollowPath(dt);
            Face(target.transform.position, dt);
        }

        /// <summary>
        /// Porta trancada recorta o NavMesh, e o caminho incompleto termina no ponto mais perto do alvo em linha reta,
        /// que costuma ser do outro lado de uma parede e não na porta. Sem rota: vai até uma porta trancada que dá para
        /// alcançar, de preferência uma que o alvo também alcança pelo outro lado (ForceDoors abre ao chegar perto).
        /// </summary>
        private void RouteToLockedDoor()
        {
            if (doorGoal == null || !doorGoal.isLocked)
            {
                doorGoal = null;
                FindDoors();
                var me = transform.position;
                var them = target.transform.position;
                float best = float.MaxValue;
                foreach (var door in doors)
                {
                    if (door == null || !door.isLocked || !TryDoorSide(door, me, out var side))
                    {
                        continue;
                    }
                    // as que levam ao alvo sempre antes das outras
                    float score = Vector3.Distance(me, side) + (TryDoorSide(door, them, out _) ? 0f : 1000f);
                    if (score < best)
                    {
                        best = score;
                        doorGoal = door;
                        doorSide = side;
                    }
                }
                if (doorGoal != null)
                {
                    Plugin.Log.LogInfo($"The Reaper has no way to its target; heading to a locked door at {doorSide}.");
                }
            }
            if (doorGoal != null)
            {
                PathTo(doorSide);
            }
        }

        /// <summary>Um ponto junto da porta que dá para alcançar de "from".</summary>
        private static bool TryDoorSide(DoorLock door, Vector3 from, out Vector3 side)
        {
            var center = DoorCenter(door);
            var t = door.transform;
            foreach (var dir in new[] { t.forward, -t.forward, t.right, -t.right })
            {
                if (NavMesh.SamplePosition(center + dir * 1.5f, out var hit, 1.2f, NavMesh.AllAreas) && Reachable(from, hit.position))
                {
                    side = hit.position;
                    return true;
                }
            }
            side = Vector3.zero;
            return false;
        }

        private NavMeshPathStatus PathTo(Vector3 goal)
        {
            path.Clear();
            if (!NavMesh.SamplePosition(transform.position, out var a, 3f, NavMesh.AllAreas) || !NavMesh.SamplePosition(goal, out var b, 3f, NavMesh.AllAreas))
            {
                return NavMeshPathStatus.PathInvalid;
            }
            var p = new NavMeshPath();
            NavMesh.CalculatePath(a.position, b.position, NavMesh.AllAreas, p);
            path.AddRange(p.corners.Skip(1));
            return p.status;
        }

        private void FollowPath(float dt)
        {
            if (path.Count == 0)
            {
                return;
            }
            var next = path[0];
            var pos = transform.position;
            var to = next - pos;
            float step = Speed * dt;
            if (to.magnitude <= step)
            {
                transform.position = next;
                path.RemoveAt(0);
                return;
            }
            transform.position = pos + to.normalized * step;
        }

        /// <summary>Anda até um ponto (refaz o caminho de vez em quando); true quando chegou.</summary>
        private bool Walk(Vector3 goal, float dt, float within)
        {
            repath -= dt;
            if (repath <= 0f || path.Count == 0)
            {
                repath = 0.7f;
                PathTo(goal);
            }
            FollowPath(dt);
            Face(goal, dt);
            return Vector3.Distance(Flat(transform.position), Flat(goal)) < within && Mathf.Abs(transform.position.y - goal.y) < 2f;
        }

        private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

        private void Face(Vector3 at, float dt)
        {
            var to = at - transform.position;
            to.y = 0f;
            if (to.sqrMagnitude < 0.01f)
            {
                return;
            }
            float yaw = Mathf.MoveTowardsAngle(transform.eulerAngles.y, Quaternion.LookRotation(to).eulerAngles.y, 220f * dt);
            transform.rotation = Quaternion.Euler(0f, yaw, 0f);
        }

        private DoorLock[] doors;
        private TerminalAccessibleObject[] bigDoors;
        private readonly Dictionary<TerminalAccessibleObject, float> hackedDoors = new Dictionary<TerminalAccessibleObject, float>();

        /// <summary>
        /// Imparável: toda porta perto dele ou logo à frente é destrancada e escancarada (a animação de verdade,
        /// sincronizada com todos, com o som forte de porta arrombada, como os monstros do jogo fazem), e as de
        /// segurança abrem. A lista de portas é da facility inteira (pela posição, não por colisão: nenhuma escapa).
        /// </summary>
        private void ForceDoors()
        {
            FindDoors();
            var here = transform.position;
            var ahead = here + transform.forward * 1.5f;
            if (path.Count > 0)
            {
                ahead = here + Vector3.ClampMagnitude(path[0] - here, 2f);
            }
            // porta trancada recorta o NavMesh: o caminho para antes dela, mais longe; o fim do caminho incompleto
            // também conta
            var pathEnd = path.Count > 0 ? path[path.Count - 1] : here;
            foreach (var door in doors)
            {
                if (door == null)
                {
                    continue;
                }
                var center = DoorCenter(door);
                bool near = Near(center, here, ahead, 2.4f) ||
                            (door.isLocked && (Near(center, here, ahead, 4.5f) || (!pathComplete && Near(center, pathEnd, pathEnd, 4f))));
                if (!near)
                {
                    continue;
                }
                if (door.isLocked)
                {
                    door.UnlockDoorSyncWithServer();
                    Plugin.Log.LogInfo("The Reaper unlocked a door.");
                    repath = 0f;
                }
                var anim = door.GetComponent<AnimatedObjectTrigger>();
                if (anim != null && !anim.boolValue)
                {
                    anim.TriggerAnimationNonPlayer(playSecondaryAudios: true, overrideBool: true);
                    door.OpenDoorAsEnemyServerRpc();
                    Plugin.Log.LogInfo($"The Reaper bashed a door open ({(anim.secondaryAudios != null ? anim.secondaryAudios.Length : 0)} bash sounds).");
                    repath = 0f;
                }
                else if (!DoorOpen(door))
                {
                    door.OpenDoorAsEnemyServerRpc();
                }
            }
            foreach (var big in bigDoors)
            {
                if (big == null)
                {
                    continue;
                }
                if (BigDoorOpen(big) || !BigPowered(big))
                {
                    hackedDoors.Remove(big);
                    continue;
                }
                if (hackedDoors.TryGetValue(big, out float openAt))
                {
                    if (Time.time >= openAt)
                    {
                        hackedDoors.Remove(big);
                        big.SetDoorOpenServerRpc(true);
                        Plugin.Log.LogInfo("The Reaper opened a secure door.");
                    }
                }
                else if (Near(big.transform.position, here, ahead, 3.5f))
                {
                    hackedDoors[big] = Time.time + HackSeconds;
                    Net.ToAll("RHack", w => { });
                }
            }
        }

        /// <summary>
        /// Porta de segurança: alguém digita no terminal da nave sem ninguém lá, igual a um código de verdade
        /// (teclas, a tela acendendo e o sinal de código enviado). A porta abre quando termina.
        /// </summary>
        private static IEnumerator HackTerminal(Terminal terminal)
        {
            bool lightWas = terminal.terminalLight.enabled;
            terminal.terminalLight.enabled = true;
            var keys = terminal.keyboardClips;
            for (int i = 0; i < 6 && keys != null && keys.Length > 0; i++)
            {
                terminal.terminalAudio.PlayOneShot(keys[Random.Range(0, keys.Length)]);
                yield return new WaitForSeconds(Random.Range(0.1f, 0.2f));
            }
            terminal.codeBroadcastAnimator.SetTrigger("display");
            terminal.terminalAudio.PlayOneShot(terminal.codeBroadcastSFX, 1f);
            yield return new WaitForSeconds(0.4f);
            terminal.terminalLight.enabled = lightWas;
        }

        private void FindDoors()
        {
            if (doors == null)
            {
                doors = FindObjectsOfType<DoorLock>();
                bigDoors = FindObjectsOfType<TerminalAccessibleObject>().Where(t => t.isBigDoor).ToArray();
                Plugin.Log.LogInfo($"The Reaper knows {doors.Length} doors and {bigDoors.Length} secure doors.");
            }
        }

        /// <summary>O meio da porta (o pivô fica na dobradiça).</summary>
        private static Vector3 DoorCenter(DoorLock d)
        {
            var col = d.GetComponent<Collider>();
            return col != null ? col.bounds.center : d.transform.position;
        }

        private static bool Near(Vector3 p, Vector3 a, Vector3 b, float r) =>
            Mathf.Abs(p.y - a.y - 1f) < 2.5f && (Vector3.Distance(Flat(p), Flat(a)) < r || Vector3.Distance(Flat(p), Flat(b)) < r);

        private static readonly System.Reflection.FieldInfo DoorOpened = HarmonyLib.AccessTools.Field(typeof(DoorLock), "isDoorOpened");
        private static readonly System.Reflection.FieldInfo BigOpened = HarmonyLib.AccessTools.Field(typeof(TerminalAccessibleObject), "isDoorOpen");

        private static bool DoorOpen(DoorLock d) => DoorOpened != null && (bool)DoorOpened.GetValue(d);

        private static bool BigDoorOpen(TerminalAccessibleObject t) => BigOpened != null && (bool)BigOpened.GetValue(t);

        private static readonly System.Reflection.FieldInfo BigPower = HarmonyLib.AccessTools.Field(typeof(TerminalAccessibleObject), "isPoweredOn");

        private static bool BigPowered(TerminalAccessibleObject t) => BigPower == null || (bool)BigPower.GetValue(t);

        // ------------------------------------------------------------------
        // Elevador da mina
        // ------------------------------------------------------------------

        /// <summary>
        /// O alvo está do outro lado do elevador (o Reaper chega à plataforma do seu nível e o alvo à do outro):
        /// vai até o elevador e anda nele.
        /// </summary>
        private bool TryElevator()
        {
            if (elevator == null)
            {
                elevator = FindObjectOfType<MineshaftElevatorController>();
            }
            if (elevator == null || elevator.elevatorTopPoint == null || elevator.elevatorBottomPoint == null || elevator.elevatorInsidePoint == null)
            {
                return false;
            }
            var top = elevator.elevatorTopPoint.position;
            var bottom = elevator.elevatorBottomPoint.position;
            var me = transform.position;
            var them = target.transform.position;
            if (Reachable(me, top) && Reachable(them, bottom))
            {
                goUp = false;
            }
            else if (Reachable(me, bottom) && Reachable(them, top))
            {
                goUp = true;
            }
            else
            {
                return false;
            }
            Plugin.Log.LogInfo($"The Reaper is taking the elevator ({(goUp ? "up" : "down")}).");
            prevInside = elevator.elevatorInsidePoint.position;
            Enter(Mode.ToElevator);
            return true;
        }

        private bool goUp;
        private Vector3 prevInside;

        /// <summary>
        /// Como o Masked do jogo usa o elevador: a cabine está no andar dele quando há caminho até o ponto de dentro
        /// (elevatorInsidePoint) com ela parada; entra andando e aperta o botão lá dentro com a porta aberta. Senão vai
        /// até o ponto de espera do andar dele e chama a cabine. Dentro, acompanha a cabine pelo deslocamento do ponto
        /// de dentro (como EnemyAI faz com os monstros). Chegou: volta a caçar.
        /// </summary>
        private void ElevatorStep(float dt)
        {
            var inside = elevator.elevatorInsidePoint.position;
            var delta = inside - prevInside;
            prevInside = inside;
            bool inCar = elevator.elevatorBounds != null
                ? elevator.elevatorBounds.bounds.Contains(transform.position + Vector3.up * 0.5f)
                : Vector3.Distance(transform.position, inside) < 1.5f;
            if (inCar && delta.sqrMagnitude > 0f)
            {
                transform.position += delta;
            }
            bool arrived = elevator.elevatorFinishedMoving && elevator.elevatorMovingDown != goUp;
            if (inCar && arrived && Reachable(transform.position, target.transform.position))
            {
                Plugin.Log.LogInfo("The Reaper got off the elevator.");
                Enter(Mode.Chase);
                return;
            }
            if (!elevator.elevatorFinishedMoving)
            {
                // viajando (dentro) ou esperando ela chegar (fora)
                if (!inCar)
                {
                    Face(inside, dt);
                }
            }
            else if (Reachable(transform.position, inside))
            {
                // a cabine está aqui: entra; dentro e com a porta aberta, aperta o botão
                if (Vector3.Distance(Flat(transform.position), Flat(inside)) < 0.6f)
                {
                    transform.position = new Vector3(inside.x, transform.position.y, inside.z);
                    if (elevator.elevatorDoorOpen && elevator.elevatorMovingDown == goUp)
                    {
                        elevator.PressElevatorButtonOnServer(requireFinishedMoving: true);
                    }
                }
                else
                {
                    Walk(inside, dt, 0.5f);
                }
            }
            else
            {
                // a cabine está no outro andar: espera no ponto deste e chama
                var wait = goUp ? elevator.elevatorBottomPoint.position : elevator.elevatorTopPoint.position;
                if (Walk(wait, dt, 1f) && elevator.elevatorMovingDown != goUp && !elevator.elevatorCalled)
                {
                    elevator.CallElevatorOnServer(goUp);
                }
            }
            if (modeTime > 60f)
            {
                Phase();
            }
        }

        // ------------------------------------------------------------------
        // Atravessar, atacar
        // ------------------------------------------------------------------

        /// <summary>Sem jeito de chegar: some e reaparece perto do alvo, fora da vista dele.</summary>
        private void Phase()
        {
            var them = target.transform.position;
            var look = target.gameplayCamera != null ? target.gameplayCamera.transform.forward : target.transform.forward;
            Vector3 best = them - Flat(look).normalized * 12f;
            for (int i = 0; i < 16; i++)
            {
                var probe = them + Quaternion.Euler(0f, i * 22.5f, 0f) * Vector3.forward * Random.Range(9f, 16f);
                if (!NavMesh.SamplePosition(probe, out var hit, 3f, NavMesh.AllAreas) || !Reachable(hit.position, them))
                {
                    continue;
                }
                var dir = (hit.position - them).normalized;
                // atrás do alvo (fora do campo de visão)
                if (Vector3.Dot(Flat(look).normalized, Flat(dir).normalized) < -0.2f)
                {
                    best = hit.position;
                    break;
                }
                best = hit.position;
            }
            transform.position = best;
            bestDistance = float.MaxValue;
            lastProgress = lastRoute = Time.time;
            doorGoal = null;
            Plugin.Log.LogInfo($"The Reaper phased to {best} (no way through).");
            Enter(Mode.Chase);
        }

        private static bool InReach(PlayerControllerB p, Vector3 from, float reach) =>
            p != null && p.isPlayerControlled && !p.isPlayerDead && InFacility(p)
            && Vector3.Distance(Flat(p.transform.position), Flat(from)) <= reach && Mathf.Abs(p.transform.position.y - from.y) <= 2.5f;

        /// <summary>Alguém ao alcance: começa o golpe (o dano sai em Strike, no quadro em que as armas descem).</summary>
        private void Attack(float dt)
        {
            hitReady -= dt;
            if (hitReady > 0f || actionLeft > 0f)
            {
                return;
            }
            if (StartOfRound.Instance.allPlayerScripts.Any(p => InReach(p, transform.position, Reach)))
            {
                hitReady = (SwingSeconds + HitCooldown * 0.5f) / rate;
                strikeAt = Time.time + StrikeTime / rate;
                SendAct(ActSwing, 0);
            }
        }

        /// <summary>O golpe desce: acerta quem ainda está perto (um pouco mais longe que o alcance, as armas são longas).</summary>
        private void Strike()
        {
            if (strikeAt < 0f || Time.time < strikeAt)
            {
                return;
            }
            strikeAt = -1f;
            int damage = Mathf.Max(1, ModConfig.ReaperDamage.Value);
            foreach (var p in StartOfRound.Instance.allPlayerScripts)
            {
                if (!InReach(p, transform.position, Reach + 0.6f))
                {
                    continue;
                }
                byte index = (byte)p.playerClientId;
                var dir = (p.transform.position - transform.position).normalized;
                Net.ToAll("RHit", w =>
                {
                    w.WriteValueSafe(index);
                    w.WriteValueSafe(damage);
                    w.WriteValueSafe(dir);
                });
            }
        }

        /// <summary>Depois de um tempo caçando, uma vez só, ele usa o Heat Riser.</summary>
        private void StartHeatRiser()
        {
            float seconds = ModConfig.ReaperHeatRiserSeconds.Value;
            if (risen || seconds <= 0f || Time.time < riseAt || mode != Mode.Chase || actionLeft > 0f || aimFireAt >= 0f || strikeAt >= 0f)
            {
                return;
            }
            risen = true;
            Plugin.Log.LogInfo("The Reaper used Heat Riser.");
            SendAct(ActRise, (byte)(Mathf.Clamp(ModConfig.ReaperHeatRiserRate.Value, 1f, 2.5f) * 100f));
        }

        /// <summary>De tempos em tempos, longe do alvo, ergue o revólver e dá 1-3 tiros para cima.</summary>
        private void ShootUp(float dt)
        {
            if (mode != Mode.Chase || actionLeft > 0f)
            {
                return;
            }
            shootTimer -= dt;
            if (shootTimer > 0f || Vector3.Distance(transform.position, target.transform.position) < Reach + 2f)
            {
                return;
            }
            shootTimer = Random.Range(10f, 20f);
            if (HasShot(target))
            {
                aimLockAt = Time.time + Mathf.Max(0f, Length(ClipRaise) - 0.1f) + FireShotTime / rate - AimLockSeconds;
                aimFireAt = aimLockAt + AimLockSeconds;
                aimLocked = false;
                SendAct(ActAim, (byte)target.playerClientId);
                return;
            }
            SendAct(ActShoot, (byte)Random.Range(1, 4));
        }

        private Vector3 Chest => transform.position + Vector3.up * 1.6f;

        private static Vector3 ChestOf(PlayerControllerB p) => p.transform.position + Vector3.up * 1.3f;

        private static bool Blocked(Vector3 from, Vector3 to) =>
            Physics.Linecast(from, to, StartOfRound.Instance.collidersAndRoomMaskAndDefault, QueryTriggerInteraction.Ignore);

        /// <summary>Ele só mira em quem enxerga, a uma distância de tiro; senão, atira para o alto como sempre.</summary>
        private bool HasShot(PlayerControllerB p)
        {
            float d = Vector3.Distance(transform.position, p.transform.position);
            return d >= AimMinDistance && d <= AimMaxDistance && !Blocked(Chest, ChestOf(p));
        }

        /// <summary>
        /// A mira acompanha o alvo até AimLockSeconds antes do tiro e trava: quem sair da linha nesse instante escapa.
        /// O tiro acerta o primeiro jogador na linha, se nenhuma parede ou porta estiver no meio.
        /// </summary>
        private void AimedShot()
        {
            if (aimFireAt < 0f)
            {
                return;
            }
            if (!aimLocked && Time.time >= aimLockAt)
            {
                aimLocked = true;
                aimDirection = (ChestOf(target) - Chest).normalized;
            }
            if (Time.time < aimFireAt)
            {
                return;
            }
            aimFireAt = -1f;
            PlayerControllerB hit = null;
            float nearest = float.MaxValue;
            foreach (var p in StartOfRound.Instance.allPlayerScripts)
            {
                if (p == null || !p.isPlayerControlled || p.isPlayerDead || !InFacility(p))
                {
                    continue;
                }
                var to = ChestOf(p) - Chest;
                float along = Vector3.Dot(to, aimDirection);
                if (along > 0f && along < nearest && (to - aimDirection * along).magnitude <= ShotRadius && !Blocked(Chest, ChestOf(p)))
                {
                    nearest = along;
                    hit = p;
                }
            }
            if (hit == null)
            {
                return;
            }
            byte index = (byte)hit.playerClientId;
            int damage = Mathf.Max(1, ModConfig.ReaperShotDamage.Value);
            var dir = aimDirection;
            Plugin.Log.LogInfo($"The Reaper shot {hit.playerUsername} from {nearest:0.0} m.");
            Net.ToAll("RHit", w =>
            {
                w.WriteValueSafe(index);
                w.WriteValueSafe(damage);
                w.WriteValueSafe(dir);
            });
        }

        /// <summary>A animação só aponta o revólver para o alto: durante a mira, o braço gira até o alvo.</summary>
        private void LateUpdate()
        {
            aimBlend = Mathf.MoveTowards(aimBlend, aiming ? 1f : 0f, Time.deltaTime * 4f);
            if (aimBlend <= 0f || gunL == null || gunR == null)
            {
                return;
            }
            var players = StartOfRound.Instance.allPlayerScripts;
            if (Time.time < aimTrackUntil && aimPlayer < players.Length && players[aimPlayer] != null)
            {
                aimPoint = ChestOf(players[aimPlayer]);
            }
            if (aimGun == null)
            {
                aimGun = gunL.position.y > gunR.position.y ? gunL : gunR;
            }
            var arm = aimGun.parent.parent.parent;
            arm.rotation = Quaternion.Slerp(Quaternion.identity,
                Quaternion.FromToRotation(aimGun.position - arm.position, aimPoint - arm.position), aimBlend) * arm.rotation;
        }

        private static void SendAct(byte kind, byte shots)
        {
            Net.ToAll("RAct", w =>
            {
                w.WriteValueSafe(kind);
                w.WriteValueSafe(shots);
            });
        }

        // ------------------------------------------------------------------
        // Rede
        // ------------------------------------------------------------------

        private void SendState()
        {
            var pos = transform.position;
            float yaw = transform.eulerAngles.y;
            byte index = (byte)(target != null ? target.playerClientId : 255);
            Net.ToAll("RState", w =>
            {
                w.WriteValueSafe(pos);
                w.WriteValueSafe(yaw);
                w.WriteValueSafe(index);
            }, NetworkDelivery.UnreliableSequenced);
        }

        private void OnState(FastBufferReader r)
        {
            r.ReadValueSafe(out Vector3 pos);
            r.ReadValueSafe(out float yaw);
            r.ReadValueSafe(out byte index);
            if (Net.IsHost)
            {
                return;
            }
            // pulos grandes (atravessar, elevador) não deslizam
            if (Vector3.Distance(pos, transform.position) > 8f)
            {
                transform.position = pos;
            }
            targetPos = pos;
            targetYaw = yaw;
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }
        }
    }

    /// <summary>Pá e tiro acertam, mas não fazem nada (o Reaper não pode ser morto).</summary>
    internal class ReaperHitbox : MonoBehaviour, IHittable
    {
        public bool Hit(int force, Vector3 hitDirection, PlayerControllerB playerWhoHit = null, bool playHitSFX = false, int hitID = -1) => true;
    }

    /// <summary>
    /// Cronômetro de cada jogador dentro da facility (contínuo; sair zera). O host decide quando o Reaper vem;
    /// cada cliente avisa o próprio jogador (60 s e 20 s antes).
    /// </summary>
    internal class ReaperDirector : MonoBehaviour
    {
        private static readonly Dictionary<ulong, float> inside = new Dictionary<ulong, float>();
        private float localInside;
        private int localWarned;
        // a tela escurece e clareia devagar nos últimos PulseSeconds antes dele nascer
        private const float PulseSeconds = 30f;
        private RawImage pulse;
        private float pulseAlpha;
        private float pulsePhase;

        /// <summary>Segundos reais permitidos lá dentro: a fração do dia configurada, na velocidade do relógio da lua.</summary>
        private static float Limit => Mathf.Max(10f, Mathf.Clamp(ModConfig.ReaperDayFraction.Value, 0.01f, 1f) * DaySeconds());

        /// <summary>Duração (segundos reais) de um dia inteiro nesta lua; ~11-12 min se o relógio não estiver pronto.</summary>
        private static float DaySeconds()
        {
            var tod = TimeOfDay.Instance;
            float speed = tod != null && tod.currentLevel != null ? tod.currentLevel.DaySpeedMultiplier * tod.globalTimeSpeedMultiplier : 0f;
            return tod != null && tod.totalTime > 0f && speed > 0.01f ? tod.totalTime / speed : 690f;
        }

        /// <summary>Outro jogador que também passou do tempo (o mais perto do Reaper).</summary>
        public static PlayerControllerB NextOverdue(PlayerControllerB except)
        {
            var sor = StartOfRound.Instance;
            if (sor == null)
            {
                return null;
            }
            var pos = Reaper.Instance != null ? Reaper.Instance.transform.position : Vector3.zero;
            return sor.allPlayerScripts
                .Where(p => p != null && p != except && p.isPlayerControlled && !p.isPlayerDead && Reaper.InFacility(p) &&
                            inside.TryGetValue(p.playerClientId, out float t) && t >= Limit)
                .OrderBy(p => Vector3.Distance(p.transform.position, pos))
                .FirstOrDefault();
        }

        public static void ResetAll() => inside.Clear();

        /// <summary>Teste (host): o cronômetro deste jogador passa do limite agora.</summary>
        public static void ForceOverdue(PlayerControllerB p)
        {
            if (p != null)
            {
                inside[p.playerClientId] = Limit;
            }
        }

        private void Update()
        {
            var sor = StartOfRound.Instance;
            if (sor == null || !ModConfig.ReaperEnabled.Value || sor.inShipPhase)
            {
                inside.Clear();
                localInside = 0f;
                localWarned = 0;
                Pulse(0f, Time.deltaTime);
                return;
            }
            float dt = Time.deltaTime;
            Warn(dt);
            if (!Net.IsHost)
            {
                return;
            }
            foreach (var p in sor.allPlayerScripts)
            {
                if (p == null || !p.isPlayerControlled || p.isPlayerDead || !p.isInsideFactory)
                {
                    if (p != null)
                    {
                        inside.Remove(p.playerClientId);
                    }
                    continue;
                }
                if (!Reaper.InFacility(p))
                {
                    continue;
                }
                inside.TryGetValue(p.playerClientId, out float t);
                inside[p.playerClientId] = t + dt;
                if (t + dt >= Limit && Reaper.Instance == null)
                {
                    Reaper.HostSpawnFor(p);
                }
            }
        }

        /// <summary>
        /// A visão fecha pelas bordas e abre de novo, devagar (de 4 s a 2 s por pulso); força 0 apaga aos poucos.
        /// Só preto (uma cor clara, mesmo escura, "levanta" os pretos da facility e parece neblina).
        /// </summary>
        private void Pulse(float strength, float dt)
        {
            if (strength <= 0f && pulse == null)
            {
                return;
            }
            if (pulse == null)
            {
                var go = new GameObject("BowserMod.ReaperPulse");
                go.transform.SetParent(transform, false);
                var canvas = go.AddComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 140;
                pulse = new GameObject("Veil", typeof(RectTransform)).AddComponent<RawImage>();
                pulse.texture = Vignette();
                pulse.transform.SetParent(go.transform, false);
                pulse.raycastTarget = false;
                var r = pulse.rectTransform;
                r.anchorMin = Vector2.zero;
                r.anchorMax = Vector2.one;
                r.offsetMin = r.offsetMax = Vector2.zero;
            }
            float period = Mathf.Lerp(4f, 2f, strength);
            pulsePhase = (pulsePhase + dt / period) % 1f;
            float wave = 0.5f - 0.5f * Mathf.Cos(pulsePhase * Mathf.PI * 2f);
            float want = strength > 0f ? Mathf.Lerp(0.35f, 1f, strength) * wave : 0f;
            pulseAlpha = strength > 0f ? want : Mathf.MoveTowards(pulseAlpha, 0f, dt * 0.5f);
            if (strength <= 0f && pulseAlpha <= 0f)
            {
                pulsePhase = 0f;
            }
            pulse.color = new Color(0f, 0f, 0f, pulseAlpha);
            pulse.enabled = pulseAlpha > 0.001f;
        }

        /// <summary>Vinheta: transparente no meio, preta nas bordas (com o centro ainda um pouco escurecido no fim).</summary>
        private static Texture2D Vignette()
        {
            const int n = 128;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "BowserMod.ReaperVignette" };
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++)
                {
                    float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                    float d = Mathf.Sqrt(dx * dx + dy * dy) / 1.41421f;
                    float a = 0.12f + 0.88f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.25f, 0.95f, d));
                    px[y * n + x] = new Color32(255, 255, 255, (byte)(a * 255f));
                }
            }
            tex.SetPixels32(px);
            tex.Apply();
            return tex;
        }

        /// <summary>O próprio jogador: o frio de antes, como as correntes no Tartarus.</summary>
        private void Warn(float dt)
        {
            var local = GameNetworkManager.Instance != null ? GameNetworkManager.Instance.localPlayerController : null;
            if (local == null || !local.isInsideFactory || local.isPlayerDead)
            {
                localInside = 0f;
                localWarned = 0;
                Pulse(0f, dt);
                return;
            }
            if (!Reaper.InFacility(local))
            {
                // na arena: o tempo pausa e a vista clareia
                Pulse(0f, dt);
                return;
            }
            localInside += dt;
            float left = Limit - localInside;
            // mais forte e mais rápido quanto mais perto; para quando ele já veio
            bool coming = Reaper.Instance != null;
            Pulse(coming ? 0f : Mathf.Clamp01(1f - left / PulseSeconds), dt);
            if (localWarned == 0 && left <= 60f && left > 20f)
            {
                localWarned = 1;
                World.Hints.Tip("???", "You feel a chill. You have been inside for a long time.", isWarning: false);
            }
            else if (localWarned <= 1 && left <= 20f && left > 0f)
            {
                localWarned = 2;
                World.Hints.Tip("???", "Chains... somewhere close. Leave the facility.", isWarning: true);
            }
        }
    }

    /// <summary>Modelo provisório: uma figura escura flutuante com olhos vermelhos (até o Reaper do P3 Reload).</summary>
    internal static class ReaperPlaceholder
    {
        private static Material dark, eye;

        public static Transform Build(Transform root)
        {
            dark = dark ?? MaterialFactory.CreateLit("BowserMod.ReaperBody", null, new Color(0.03f, 0.03f, 0.035f), "OPAQUE", 0f, false);
            eye = eye ?? MaterialFactory.CreateUnlitTransparent("BowserMod.ReaperEye", null, new Color(1f, 0.1f, 0.05f, 1f), additive: true);
            var body = new GameObject("Body").transform;
            body.SetParent(root, false);
            Part(PrimitiveType.Capsule, body, new Vector3(0f, 1.05f, 0f), new Vector3(0.75f, 1.05f, 0.6f), dark);
            Part(PrimitiveType.Sphere, body, new Vector3(0f, 2.15f, 0f), new Vector3(0.45f, 0.5f, 0.45f), dark);
            Part(PrimitiveType.Sphere, body, new Vector3(-0.1f, 2.2f, 0.2f), Vector3.one * 0.07f, eye);
            Part(PrimitiveType.Sphere, body, new Vector3(0.1f, 2.2f, 0.2f), Vector3.one * 0.07f, eye);
            // os dois revólveres longos, apontados para baixo
            Part(PrimitiveType.Cylinder, body, new Vector3(-0.55f, 1.2f, 0.25f), new Vector3(0.06f, 0.4f, 0.06f), dark);
            Part(PrimitiveType.Cylinder, body, new Vector3(0.55f, 1.2f, 0.25f), new Vector3(0.06f, 0.4f, 0.06f), dark);
            return body;
        }

        private static Material flash;

        /// <summary>Clarão rápido na boca do cano (esfera aditiva, some em 0,06 s).</summary>
        public static void MuzzleFlash(Vector3 at)
        {
            flash = flash ?? MaterialFactory.CreateUnlitTransparent("BowserMod.ReaperFlash", null, new Color(1f, 0.85f, 0.5f, 1f), additive: true);
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Object.Destroy(go.GetComponent<Collider>());
            go.transform.position = at;
            go.transform.localScale = Vector3.one * 0.3f;
            go.GetComponent<MeshRenderer>().sharedMaterial = flash;
            Object.Destroy(go, 0.06f);
        }

        private static void Part(PrimitiveType type, Transform parent, Vector3 pos, Vector3 scale, Material mat)
        {
            var go = GameObject.CreatePrimitive(type);
            Object.Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            go.GetComponent<MeshRenderer>().sharedMaterial = mat;
        }
    }
}

using System.Collections.Generic;
using System.Linq;
using BowserMod.Assets;
using GameNetcodeStuff;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

namespace BowserMod.Umamusume
{
    /// <summary>
    /// Kitasan Black (Umamusume) dentro da facility: um "monstro" cômico. Primeiro só se ouve o "Harikitte ikou!"
    /// algumas vezes, cada vez mais perto de alguém (o diretor cuida disso); depois ela aparece em disparada e faz uma
    /// de três coisas: atropela (dano e arremesso, comemora e vai embora), leva a pessoa num "treino" carregada pelos
    /// corredores e solta longe (o item da mão cai na hora), ou só passa correndo do lado gritando.
    /// Modelo, animações e voz do próprio jogo (Umamusume/tools/uma2glb.py). Host decide tudo e manda 15 vezes por
    /// segundo, como o Reaper; quem é carregado se move sozinho no próprio cliente, preso ao lado dela.
    /// </summary>
    internal class KitasanBlack : MonoBehaviour
    {
        public static KitasanBlack Instance { get; private set; }

        private const float SendInterval = 1f / 15f;
        private const string ClipRun = "run01_loop", ClipJoy = "joy01_loop";
        private const string VoiceCall = "kitasan_harikitte";
        private static readonly string[] CheerLines = { "kitasan_line_3", "kitasan_line_4", "kitasan_line_5" };
        private const float HitRange = 1.25f;
        private const float CheerSeconds = 1.8f;
        private const float ChargeTimeout = 25f;
        private const float CarrySeconds = 9f;
        private const float LeaveSeconds = 14f;
        /// <summary>Passada da corrida do jogo (m por ciclo do run01_loop a 1x), para os pés não deslizarem.</summary>
        private const float StrideSpeed = 7f;

        public enum Outcome : byte
        {
            Trample,
            Training,
            PassBy,
        }

        private enum Mode : byte
        {
            Charge,
            Carry,
            Cheer,
            Leave,
        }

        // host
        private PlayerControllerB target;
        private Outcome outcome;
        private Mode mode;
        private float modeTime;
        private readonly List<Vector3> path = new List<Vector3>();
        /// <summary>jumps[i]: o trecho até path[i] é um vão (ligação de pulo do NavMesh), feito em arco.</summary>
        private readonly List<bool> jumps = new List<bool>();
        private Vector3 jumpFrom;
        private float jumpT = -1f;
        private float jumpHeight;
        private bool pathPartial;
        private float stuckTime;
        private float repath;
        private Vector3 goal;
        private Vector3 passPoint;
        private bool passed;
        private float lastSend;
        private DoorLock[] doors;

        // clientes
        private Vector3 targetPos;
        private float targetYaw;
        private byte animState;

        // todos
        private Animation anim;
        private string currentClip;
        private AudioSource voice, steps;
        private Transform[] tail;
        private Quaternion[] tailRest;
        private Vector3 lastPos;
        private float moveSpeed;
        private float stepTimer;
        private ScanNodeProperties scanNode;

        // quem está sendo carregado (só no cliente dele)
        private static bool carried;

        /// <summary>O modelo tem 1,67 m (a altura dela no jogo); os funcionários são bem maiores.</summary>
        private static float Scale => Mathf.Clamp(ModConfig.KitasanScale.Value, 0.5f, 2.5f);

        public static void Register()
        {
            Net.On("KVoice", (s, r) =>
            {
                r.ReadValueSafe(out Vector3 pos);
                ModAudio.PlayAt(VoiceCall, pos, 1f, 4f, 55f);
            });
            Net.On("KSpawn", (s, r) =>
            {
                r.ReadValueSafe(out Vector3 pos);
                r.ReadValueSafe(out float yaw);
                r.ReadValueSafe(out byte index);
                r.ReadValueSafe(out byte kind);
                Spawn(pos, yaw, index, (Outcome)kind);
            });
            Net.On("KState", (s, r) => Instance?.OnState(r));
            Net.On("KLine", (s, r) =>
            {
                r.ReadValueSafe(out byte line);
                Instance?.Say(line == 255 ? VoiceCall : CheerLines[line % CheerLines.Length]);
            });
            Net.On("KHit", (s, r) =>
            {
                r.ReadValueSafe(out byte index);
                r.ReadValueSafe(out int damage);
                r.ReadValueSafe(out Vector3 dir);
                var local = Local;
                if (local != null && (int)local.playerClientId == index && !local.isPlayerDead)
                {
                    var flat = new Vector3(dir.x, 0f, dir.z).normalized;
                    local.DamagePlayer(damage, true, true, CauseOfDeath.Bludgeoning, 0, false, flat * 20f);
                    HUDManager.Instance.ShakeCamera(ScreenShakeType.Big);
                    local.externalForceAutoFade += flat * 18f + Vector3.up * 5f;
                    if (!local.isPlayerDead)
                    {
                        World.Hints.Tip("Harikitte ikou!", "You got run over by a very motivated horse girl.");
                    }
                }
            });
            Net.On("KCarry", (s, r) =>
            {
                r.ReadValueSafe(out byte index);
                r.ReadValueSafe(out bool on);
                r.ReadValueSafe(out Vector3 drop);
                var local = Local;
                if (local != null && (int)local.playerClientId == index)
                {
                    if (on)
                    {
                        StartCarry(local);
                    }
                    else
                    {
                        EndCarry(local, drop, tip: true);
                    }
                }
            });
            Net.On("KGone", (s, r) => Despawn());
            Net.On("KShoo", (s, r) =>
            {
                if (Net.IsHost)
                {
                    Instance?.HostShoo();
                }
            });
            var go = new GameObject("BowserMod.KitasanDirector");
            DontDestroyOnLoad(go);
            go.hideFlags = HideFlags.HideAndDontSave;
            go.AddComponent<KitasanDirector>();
        }

        private static PlayerControllerB Local => GameNetworkManager.Instance != null ? GameNetworkManager.Instance.localPlayerController : null;

        // ------------------------------------------------------------------
        // Aparecer e sumir
        // ------------------------------------------------------------------

        /// <summary>Host: ela aparece longe do alvo (de preferência fora da vista) e vem correndo.</summary>
        public static void HostSpawnFor(PlayerControllerB player, Outcome kind)
        {
            if (!Net.IsHost || Instance != null || player == null)
            {
                return;
            }
            var pos = SpawnPoint(player);
            var to = player.transform.position - pos;
            to.y = 0f;
            float yaw = to.sqrMagnitude > 0.01f ? Quaternion.LookRotation(to).eulerAngles.y : 0f;
            byte index = (byte)player.playerClientId;
            Net.ToAll("KSpawn", w =>
            {
                w.WriteValueSafe(pos);
                w.WriteValueSafe(yaw);
                w.WriteValueSafe(index);
                w.WriteValueSafe((byte)kind);
            });
            Plugin.Log.LogInfo($"Kitasan Black: here she comes for {player.playerUsername} ({kind}) from {pos}.");
        }

        private static Vector3 SpawnPoint(PlayerControllerB player)
        {
            var from = player.transform.position;
            var eye = player.gameplayCamera != null ? player.gameplayCamera.transform.position : from + Vector3.up * 1.6f;
            var nodes = RoundManager.Instance != null ? RoundManager.Instance.insideAINodes : null;
            if (nodes != null)
            {
                var good = nodes.Where(n => n != null).Select(n => n.transform.position)
                    .Where(p => { float d = Vector3.Distance(p, from); return d > 16f && d < 32f; })
                    .Where(p => Reachable(p, from))
                    .OrderBy(p => Physics.Linecast(eye, p + Vector3.up * 1.2f, StartOfRound.Instance.collidersAndRoomMaskAndDefault,
                        QueryTriggerInteraction.Ignore) ? 0 : 1)
                    .ThenBy(_ => Random.value)
                    .ToList();
                if (good.Count > 0)
                {
                    return good[0];
                }
            }
            return NavMesh.SamplePosition(from - player.transform.forward * 15f, out var hit, 6f, NavMesh.AllAreas) ? hit.position : from;
        }

        public static bool Reachable(Vector3 a, Vector3 b)
        {
            if (!NavMesh.SamplePosition(a, out var ha, 2f, NavMesh.AllAreas) || !NavMesh.SamplePosition(b, out var hb, 2f, NavMesh.AllAreas))
            {
                return false;
            }
            var p = new NavMeshPath();
            return NavMesh.CalculatePath(ha.position, hb.position, NavMesh.AllAreas, p) && p.status == NavMeshPathStatus.PathComplete;
        }

        private static void Spawn(Vector3 pos, float yaw, byte index, Outcome kind)
        {
            Despawn();
            var root = new GameObject("BowserMod.KitasanBlack");
            root.transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));
            var k = root.AddComponent<KitasanBlack>();
            k.targetPos = pos;
            k.targetYaw = yaw;
            k.lastPos = pos;
            var players = StartOfRound.Instance.allPlayerScripts;
            k.target = index < players.Length ? players[index] : null;
            k.outcome = kind;
            k.BuildBody(root.transform);
            var hit = new GameObject("Hitbox");
            hit.layer = 19;
            hit.transform.SetParent(root.transform, false);
            var cap = hit.AddComponent<CapsuleCollider>();
            cap.isTrigger = true;
            cap.radius = 0.4f * Scale;
            cap.height = 1.7f * Scale;
            cap.center = new Vector3(0f, 0.85f * Scale, 0f);
            hit.AddComponent<KitasanHitbox>();
            World.Zappable.Put(hit, "Kitasan Black", 0, 0.3f, () => true, who => k.HostShoo());
            World.Voices.Put(hit, "Kitasan Black", () => true);
            World.RadarDot.Add(root.transform);
            k.scanNode = World.ScanNode.Create(root.transform, new Vector3(0f, 1.5f * Scale, 0f), "Kitasan Black", "Harikitte ikou!", World.ScanNode.Danger, 1, 40);
            Instance = k;
            k.Say(VoiceCall);
        }

        public static void Despawn()
        {
            var local = Local;
            if (carried && local != null)
            {
                EndCarry(local, local.transform.position, tip: false);
            }
            if (Instance != null)
            {
                Destroy(Instance.gameObject);
                Instance = null;
            }
        }

        // ------------------------------------------------------------------
        // Modelo, animação e som (em todos)
        // ------------------------------------------------------------------

        private void BuildBody(Transform root)
        {
            voice = ModAudio.AddSource(gameObject, 4f, 50f);
            steps = ModAudio.AddSource(gameObject, 2f, 28f);
            var glb = ModAssets.Kitasan;
            if (glb == null)
            {
                Plugin.Log.LogWarning("Kitasan Black model (kitasan.glb) not found; she is invisible.");
                return;
            }
            var go = glb.Spawn(root.position, root.rotation, Scale, root);
            anim = go.GetComponent<Animation>();
            if (anim != null)
            {
                foreach (AnimationState st in anim)
                {
                    st.wrapMode = WrapMode.Loop;
                }
                Play(ClipRun, 0f);
            }
            var bones = go.GetComponentsInChildren<Transform>();
            tail = Enumerable.Range(0, 5).Select(i => bones.FirstOrDefault(t => t.name == "Sp_Hi_Tail0_B_0" + i)).Where(t => t != null).ToArray();
            tailRest = tail.Select(t => t.localRotation).ToArray();
            foreach (var r in go.GetComponentsInChildren<Renderer>())
            {
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            }
        }

        private void Play(string clip, float fade)
        {
            if (anim == null || anim[clip] == null || clip == currentClip)
            {
                return;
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

        private void Say(string clip)
        {
            var c = ModAudio.Clip(clip);
            if (c != null && voice != null)
            {
                voice.PlayOneShot(c, ModAudio.SfxVolume);
            }
        }

        private void Update()
        {
            if (scanNode != null)
            {
                // o terminal pode carregar depois: o ID da ficha chega aqui quando existir
                scanNode.creatureScanID = World.Bestiary.Kitasan.FileId;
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
                transform.position = Vector3.Lerp(transform.position, targetPos, Mathf.Clamp01(Time.deltaTime * 12f));
                var e = transform.eulerAngles;
                transform.rotation = Quaternion.Euler(0f, Mathf.LerpAngle(e.y, targetYaw, Mathf.Clamp01(Time.deltaTime * 12f)), 0f);
            }
            Animate(Time.deltaTime);
        }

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
            moveSpeed = Mathf.Lerp(moveSpeed, speed > 30f ? 0f : speed, Mathf.Clamp01(dt * 8f));
            if (animState == 1)
            {
                Play(ClipJoy, 0.2f);
            }
            else
            {
                Play(ClipRun, 0.2f);
                if (anim != null && anim[ClipRun] != null)
                {
                    anim[ClipRun].speed = Mathf.Clamp(moveSpeed / (StrideSpeed * Scale), 0.5f, 1.8f);
                }
            }
            stepTimer -= dt;
            if (moveSpeed > 1.5f && stepTimer <= 0f)
            {
                stepTimer = 0.43f / Mathf.Clamp(moveSpeed / (StrideSpeed * Scale), 0.5f, 1.8f);
                var surfaces = StartOfRound.Instance != null ? StartOfRound.Instance.footstepSurfaces : null;
                var clips = surfaces != null && surfaces.Length > 0 ? surfaces[0].clips : null;
                if (clips != null && clips.Length > 0 && steps != null)
                {
                    steps.pitch = Random.Range(0.95f, 1.1f);
                    steps.PlayOneShot(clips[Random.Range(0, clips.Length)], 0.9f * ModAudio.SfxVolume);
                }
            }
        }

        /// <summary>O rabo é física no jogo original: aqui balança sozinho, mais forte correndo.</summary>
        private void LateUpdate()
        {
            if (tail != null && tail.Length > 0)
            {
                float t = Time.time;
                float amp = Mathf.Lerp(6f, 16f, Mathf.Clamp01(moveSpeed / 8f));
                for (int i = 0; i < tail.Length; i++)
                {
                    float phase = t * 7f - i * 0.7f;
                    tail[i].localRotation = tailRest[i] * Quaternion.Euler(Mathf.Sin(phase) * amp * 0.5f, Mathf.Cos(phase * 0.8f) * amp, 0f);
                }
            }
            var local = Local;
            if (carried && local != null)
            {
                HoldCarried(local);
            }
        }

        // ------------------------------------------------------------------
        // Carregar alguém (no cliente da pessoa carregada)
        // ------------------------------------------------------------------

        /// <summary>Arrastado logo atrás dela, no caminho por onde ela acabou de correr (sempre chão de verdade).</summary>
        private Vector3 CarryPoint => transform.position - transform.forward * (0.75f * Scale) + Vector3.up * 0.1f;

        private static void StartCarry(PlayerControllerB local)
        {
            // o Mario e o Leon têm o próprio controle: em vez de carregar, só um esbarrão
            if (Mario.MarioPlayer.IsLocalMario(local) || Leon.LeonPlayer.IsLocalLeon(local))
            {
                local.externalForceAutoFade += Vector3.up * 6f;
                World.Hints.Tip("Harikitte ikou!", "She tried to take you to training, but you're too... unusual.");
                return;
            }
            if (local.currentlyHeldObjectServer != null)
            {
                local.DiscardHeldObject();
            }
            carried = true;
            local.inSpecialInteractAnimation = true;
            HUDManager.Instance.ShakeCamera(ScreenShakeType.Small);
            World.Hints.Tip("Harikitte ikou!", "Training time! (You don't get a say in this.)");
        }

        private static void HoldCarried(PlayerControllerB local)
        {
            if (Instance == null || local.isPlayerDead)
            {
                EndCarry(local, local.transform.position, tip: false);
                return;
            }
            // como o TeleportPlayer do jogo: com o CharacterController ligado a posição nova seria ignorada
            bool cc = local.thisController.enabled;
            local.thisController.enabled = false;
            local.transform.position = Instance.CarryPoint;
            local.thisController.enabled = cc;
            local.fallValue = 0f;
            local.fallValueUncapped = 0f;
        }

        private static void EndCarry(PlayerControllerB local, Vector3 drop, bool tip)
        {
            if (!carried)
            {
                return;
            }
            carried = false;
            local.inSpecialInteractAnimation = false;
            local.fallValue = 0f;
            local.fallValueUncapped = 0f;
            if (!local.isPlayerDead)
            {
                local.TeleportPlayer(drop);
                if (tip)
                {
                    World.Hints.Tip("Training complete!", "Good work today! ...Where even is this?");
                }
            }
        }

        // ------------------------------------------------------------------
        // Host
        // ------------------------------------------------------------------

        private void HostUpdate(float dt)
        {
            modeTime += dt;
            float speed = Mathf.Max(3f, ModConfig.KitasanSpeed.Value);
            switch (mode)
            {
                case Mode.Charge:
                    if (target == null || target.isPlayerDead || !Persona.Reaper.InFacility(target) || modeTime > ChargeTimeout)
                    {
                        Enter(Mode.Leave);
                        break;
                    }
                    Charge(dt, speed);
                    break;
                case Mode.Carry:
                    bool arrived = Run(goal, dt, speed * 0.8f, 1.5f);
                    if (jumpT < 0f && (arrived || modeTime > CarrySeconds || target == null || target.isPlayerDead))
                    {
                        var drop = NavMesh.SamplePosition(CarryPointHost(), out var hit, 2f, NavMesh.AllAreas) ? hit.position : transform.position;
                        SendCarry(false, drop);
                        Line(Random.Range(0, CheerLines.Length));
                        Enter(Mode.Cheer);
                    }
                    break;
                case Mode.Cheer:
                    if (target != null)
                    {
                        Face(target.transform.position, dt);
                    }
                    if (modeTime > CheerSeconds)
                    {
                        Enter(Mode.Leave);
                    }
                    break;
                case Mode.Leave:
                    if (Run(goal, dt, speed, 2f) || modeTime > LeaveSeconds)
                    {
                        Net.ToAll("KGone", w => { });
                    }
                    break;
            }
            animState = (byte)(mode == Mode.Cheer ? 1 : 0);
        }

        private Vector3 CarryPointHost() => transform.position - transform.forward * (0.75f * Scale);

        private void Charge(float dt, float speed)
        {
            var tp = target.transform.position;
            if (outcome == Outcome.PassBy)
            {
                // passa a 1,8 m do lado, gritando, e segue reto
                if (!passed)
                {
                    var side = Vector3.Cross(Vector3.up, (tp - transform.position).normalized);
                    if (passPoint == Vector3.zero || Vector3.Distance(passPoint, tp) > 2.5f)
                    {
                        passPoint = NavMesh.SamplePosition(tp + side * 1.8f, out var h, 1.5f, NavMesh.AllAreas) ? h.position : tp;
                    }
                    if (Run(passPoint, dt, speed, 1.2f))
                    {
                        passed = true;
                        Line(255);
                        goal = FarFrom(transform.position, 15f, 60f, transform.forward);
                        Enter(Mode.Leave);
                    }
                }
                return;
            }
            Run(tp, dt, speed, 0.4f, repathEvery: 0.3f);
            var flat = tp - transform.position;
            // sem caminho nenhum até a pessoa (do outro lado de um vão sem volta): ela grita e desiste
            stuckTime = pathPartial && path.Count == 0 && jumpT < 0f ? stuckTime + dt : 0f;
            if (stuckTime > 2.5f)
            {
                Plugin.Log.LogInfo($"Kitasan Black: no way to reach {target.playerUsername}; she gave up.");
                Line(255);
                Enter(Mode.Leave);
                return;
            }
            if (Mathf.Abs(flat.y) < 1.6f && new Vector2(flat.x, flat.z).magnitude < HitRange)
            {
                var dir = transform.forward;
                byte index = (byte)target.playerClientId;
                if (outcome == Outcome.Trample)
                {
                    int damage = Mathf.Max(0, ModConfig.KitasanDamage.Value);
                    Net.ToAll("KHit", w =>
                    {
                        w.WriteValueSafe(index);
                        w.WriteValueSafe(damage);
                        w.WriteValueSafe(dir);
                    });
                    Plugin.Log.LogInfo($"Kitasan Black ran over {target.playerUsername}.");
                    Line(Random.Range(0, CheerLines.Length));
                    Enter(Mode.Cheer);
                }
                else
                {
                    SendCarry(true, Vector3.zero);
                    goal = FarFrom(transform.position, 30f, 70f);
                    Plugin.Log.LogInfo($"Kitasan Black took {target.playerUsername} to training (to {goal}).");
                    Line(255);
                    Enter(Mode.Carry);
                }
            }
        }

        /// <summary>Uma pá ou um tiro: ela se assusta e vai embora (soltando quem estiver carregando).</summary>
        public void HostShoo()
        {
            if (mode == Mode.Leave)
            {
                return;
            }
            if (mode == Mode.Carry)
            {
                SendCarry(false, NavMesh.SamplePosition(CarryPointHost(), out var hit, 2f, NavMesh.AllAreas) ? hit.position : transform.position);
            }
            Plugin.Log.LogInfo("Kitasan Black got hit and ran off.");
            Enter(Mode.Leave);
        }

        private void Enter(Mode m)
        {
            mode = m;
            modeTime = 0f;
            path.Clear();
            jumps.Clear();
            if (jumpT >= 0f)
            {
                SnapToGround();
            }
            jumpT = -1f;
            stuckTime = 0f;
            repath = 0f;
            if (m == Mode.Leave && (goal == Vector3.zero || Vector3.Distance(goal, transform.position) < 5f))
            {
                goal = FarFrom(transform.position, 25f, 60f);
            }
        }

        private void SendCarry(bool on, Vector3 drop)
        {
            if (target == null)
            {
                return;
            }
            byte index = (byte)target.playerClientId;
            Net.ToAll("KCarry", w =>
            {
                w.WriteValueSafe(index);
                w.WriteValueSafe(on);
                w.WriteValueSafe(drop);
            });
        }

        private static void Line(byte line)
        {
            Net.ToAll("KLine", w => w.WriteValueSafe(line));
        }

        private static void Line(int line) => Line((byte)line);

        /// <summary>
        /// Um ponto da facility a essa distância, com caminho a partir daqui; com <paramref name="ahead"/>, de preferência
        /// para esse lado (ela passa e segue reto). Um ponto qualquer à frente não serve: pode cair dentro da parede, e ela
        /// ficava parada até o tempo acabar.
        /// </summary>
        private static Vector3 FarFrom(Vector3 from, float min, float max, Vector3 ahead = default)
        {
            var nodes = RoundManager.Instance != null ? RoundManager.Instance.insideAINodes : null;
            if (nodes != null)
            {
                var good = nodes.Where(n => n != null).Select(n => n.transform.position)
                    .Where(p => { float d = Vector3.Distance(p, from); return d > min && d < max; })
                    .OrderBy(p => (ahead != default && Vector3.Dot((p - from).normalized, ahead) < 0.5f ? 1f : 0f) + Random.value * 0.9f).Take(12)
                    .FirstOrDefault(p => Reachable(from, p));
                if (good != Vector3.zero)
                {
                    return good;
                }
            }
            return from;
        }

        /// <summary>Fora do NavMesh (no meio de um salto, por exemplo): volta para o chão mais perto.</summary>
        private void SnapToGround()
        {
            if (NavMesh.SamplePosition(transform.position, out var hit, 8f, NavMesh.AllAreas))
            {
                transform.position = hit.position;
            }
        }

        private static int noJumpMask = -2;

        /// <summary>Todas as áreas menos a de pulo ("Jump"), quando o jogo tem uma.</summary>
        private static int NoJumpMask
        {
            get
            {
                if (noJumpMask == -2)
                {
                    int jump = NavMesh.GetAreaFromName("Jump");
                    noJumpMask = jump >= 0 ? NavMesh.AllAreas & ~(1 << jump) : NavMesh.AllAreas;
                }
                return noJumpMask;
            }
        }

        /// <summary>
        /// Caminho até o ponto: primeiro um que não precise pular (dá a volta pelo outro lado); só sem desvio usa
        /// os vãos. Trecho que sai do NavMesh entre dois cantos é uma ligação de pulo e vira um salto em arco.
        /// </summary>
        private void PlanPath(Vector3 to)
        {
            path.Clear();
            jumps.Clear();
            pathPartial = true;
            if (!NavMesh.SamplePosition(transform.position, out _, 1.5f, NavMesh.AllAreas))
            {
                SnapToGround();
            }
            if (!NavMesh.SamplePosition(transform.position, out var a, 2f, NavMesh.AllAreas) ||
                !NavMesh.SamplePosition(to, out var b, 2.5f, NavMesh.AllAreas))
            {
                return;
            }
            var p = new NavMeshPath();
            if (!NavMesh.CalculatePath(a.position, b.position, NoJumpMask, p) || p.status != NavMeshPathStatus.PathComplete)
            {
                NavMesh.CalculatePath(a.position, b.position, NavMesh.AllAreas, p);
            }
            pathPartial = p.status != NavMeshPathStatus.PathComplete;
            var corners = p.corners;
            for (int i = 1; i < corners.Length; i++)
            {
                bool gap = IsGap(corners[i - 1], corners[i]);
                path.Add(corners[i]);
                jumps.Add(gap);
            }
        }

        /// <summary>
        /// Trecho entre dois cantos que passa por cima do vazio = ligação de pulo. Amostra a cada ~0,5 m: se em algum
        /// ponto não há NavMesh a menos de 0,6 m da linha, é vão. (O NavMesh.Raycast dava falso em escada e andar
        /// sobreposto: ela "pulava" 20 m.)
        /// </summary>
        private static bool IsGap(Vector3 a, Vector3 b)
        {
            float len = Vector3.Distance(a, b);
            if (len < 0.4f)
            {
                return false;
            }
            int n = Mathf.Clamp(Mathf.CeilToInt(len / 0.5f), 2, 80);
            for (int i = 1; i < n; i++)
            {
                var p = Vector3.Lerp(a, b, i / (float)n);
                if (!NavMesh.SamplePosition(p, out var hit, 0.6f, NavMesh.AllAreas) || Mathf.Abs(hit.position.y - p.y) > 0.6f)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Corre até o ponto pelo NavMesh (abre as portas no caminho, pula os vãos); true quando chegou.</summary>
        private bool Run(Vector3 to, float dt, float speed, float within, float repathEvery = 0.6f)
        {
            repath -= dt;
            if (jumpT < 0f && (repath <= 0f || path.Count == 0))
            {
                repath = repathEvery;
                PlanPath(to);
            }
            float step = speed * dt;
            while (step > 0f && path.Count > 0)
            {
                var next = path[0];
                if (jumps[0])
                {
                    // salto em arco até o outro lado do vão (sem atravessar o ar em linha reta)
                    if (jumpT < 0f)
                    {
                        jumpT = 0f;
                        jumpFrom = transform.position;
                        float d0 = Vector3.Distance(jumpFrom, next);
                        float room = 3f;
                        var mid = (jumpFrom + next) * 0.5f + Vector3.up * 0.2f;
                        if (Physics.Raycast(mid, Vector3.up, out var ceiling, 4f, StartOfRound.Instance.collidersAndRoomMaskAndDefault, QueryTriggerInteraction.Ignore))
                        {
                            room = ceiling.distance;
                        }
                        jumpHeight = Mathf.Clamp(Mathf.Min(0.5f + 0.2f * d0, 1.5f), 0.15f, Mathf.Max(0.15f, room - 1.8f * Scale));
                        Plugin.Log.LogInfo($"Kitasan Black: jumping a gap ({Vector3.Distance(jumpFrom, next):0.0} m).");
                    }
                    float dist = Vector3.Distance(jumpFrom, next);
                    float duration = Mathf.Max(0.4f, dist / (speed * 0.8f));
                    jumpT = Mathf.Min(1f, jumpT + dt / duration);
                    transform.position = Vector3.Lerp(jumpFrom, next, jumpT) + Vector3.up * (jumpHeight * 4f * jumpT * (1f - jumpT));
                    if (jumpT >= 1f)
                    {
                        jumpT = -1f;
                        path.RemoveAt(0);
                        jumps.RemoveAt(0);
                        repath = 0f;
                    }
                    step = 0f;
                    break;
                }
                var d = next - transform.position;
                if (d.magnitude <= step)
                {
                    transform.position = next;
                    step -= d.magnitude;
                    path.RemoveAt(0);
                    jumps.RemoveAt(0);
                }
                else
                {
                    transform.position += d.normalized * step;
                    step = 0f;
                }
            }
            Face(path.Count > 0 ? path[0] : to, dt);
            OpenDoors();
            var flat = to - transform.position;
            return jumpT < 0f && Mathf.Abs(flat.y) < 2f && new Vector2(flat.x, flat.z).magnitude < within;
        }

        private void Face(Vector3 at, float dt)
        {
            var to = at - transform.position;
            to.y = 0f;
            if (to.sqrMagnitude < 0.01f)
            {
                return;
            }
            float yaw = Mathf.MoveTowardsAngle(transform.eulerAngles.y, Quaternion.LookRotation(to).eulerAngles.y, 540f * dt);
            transform.rotation = Quaternion.Euler(0f, yaw, 0f);
        }

        /// <summary>Portas fechadas (não trancadas) logo à frente abrem como quando um monstro passa.</summary>
        private void OpenDoors()
        {
            if (doors == null)
            {
                doors = FindObjectsOfType<DoorLock>();
            }
            var here = transform.position;
            var ahead = here + transform.forward * 2f;
            foreach (var door in doors)
            {
                if (door == null || door.isLocked)
                {
                    continue;
                }
                var c = door.transform.position;
                if (Vector3.Distance(c, here) > 3f && Vector3.Distance(c, ahead) > 2.2f)
                {
                    continue;
                }
                var trigger = door.GetComponent<AnimatedObjectTrigger>();
                if (trigger != null && !trigger.boolValue)
                {
                    trigger.TriggerAnimationNonPlayer(playSecondaryAudios: true, overrideBool: true);
                    door.OpenDoorAsEnemyServerRpc();
                }
            }
        }

        // ------------------------------------------------------------------
        // Rede
        // ------------------------------------------------------------------

        private void SendState()
        {
            var pos = transform.position;
            float yaw = transform.eulerAngles.y;
            byte state = animState;
            Net.ToAll("KState", w =>
            {
                w.WriteValueSafe(pos);
                w.WriteValueSafe(yaw);
                w.WriteValueSafe(state);
            }, NetworkDelivery.UnreliableSequenced);
        }

        private void OnState(FastBufferReader r)
        {
            r.ReadValueSafe(out Vector3 pos);
            r.ReadValueSafe(out float yaw);
            r.ReadValueSafe(out byte state);
            if (Net.IsHost)
            {
                return;
            }
            if (Vector3.Distance(pos, transform.position) > 8f)
            {
                transform.position = pos;
            }
            targetPos = pos;
            targetYaw = yaw;
            animState = state;
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }
        }
    }

    /// <summary>Pá ou tiro: ela não se machuca, mas vai embora (soltando quem estiver carregando).</summary>
    internal class KitasanHitbox : MonoBehaviour, IHittable
    {
        public bool Hit(int force, Vector3 hitDirection, PlayerControllerB playerWhoHit = null, bool playHitSFX = false, int hitID = -1)
        {
            Net.ToHost("KShoo", w => { });
            return true;
        }
    }

    /// <summary>
    /// Host: uma vez por dia, com alguma chance, escolhe alguém dentro da facility. Primeiro só a voz, algumas vezes,
    /// cada vez mais perto dele; depois de alguns segundos de silêncio, ela aparece.
    /// </summary>
    internal class KitasanDirector : MonoBehaviour
    {
        private static KitasanDirector instance;
        private int seed = int.MinValue;
        private float startAt = -1f;
        private bool teasing;
        private int callsLeft;
        private int callsTotal;
        private float nextCall;
        private bool quick;
        private PlayerControllerB target;
        private KitasanBlack.Outcome? forced;
        private static int debugCycle;

        private void Awake() => instance = this;

        /// <summary>Tecla de teste: começa agora com você, chamadas rápidas, os três finais em sequência.</summary>
        public static void DebugStart(PlayerControllerB p)
        {
            if (instance == null || !Net.IsHost)
            {
                return;
            }
            if (KitasanBlack.Instance != null || instance.teasing)
            {
                instance.teasing = false;
                Net.ToAll("KGone", w => { });
                Plugin.Log.LogInfo("Kitasan Black: debug stop.");
                return;
            }
            instance.forced = (KitasanBlack.Outcome)(debugCycle++ % 3);
            instance.quick = true;
            instance.Begin(p);
            Plugin.Log.LogInfo($"Kitasan Black: debug start ({instance.forced}).");
        }

        private void Begin(PlayerControllerB p)
        {
            target = p;
            teasing = true;
            callsTotal = callsLeft = Mathf.Clamp(ModConfig.KitasanCalls.Value, 1, 10);
            nextCall = Time.time + (quick ? 1f : 0f);
        }

        private void Update()
        {
            if (!Net.IsHost)
            {
                return;
            }
            var sor = StartOfRound.Instance;
            if (sor == null || sor.inShipPhase || RoundManager.Instance == null)
            {
                teasing = false;
                startAt = -1f;
                return;
            }
            if (seed != sor.randomMapSeed)
            {
                seed = sor.randomMapSeed;
                teasing = false;
                quick = false;
                forced = null;
                startAt = ModConfig.KitasanEnabled.Value && Random.value < ModConfig.KitasanDayChance.Value
                    ? Time.time + Random.Range(90f, 480f) : -1f;
                if (startAt > 0f)
                {
                    Plugin.Log.LogInfo($"Kitasan Black: she'll show up today, in {startAt - Time.time:0} s.");
                }
            }
            if (!teasing && startAt > 0f && Time.time >= startAt && KitasanBlack.Instance == null)
            {
                var inside = sor.allPlayerScripts.Where(p => p != null && p.isPlayerControlled && !p.isPlayerDead && Persona.Reaper.InFacility(p)).ToList();
                if (inside.Count == 0 || Vesper.VpLevel.Crowd)
                {
                    startAt = Time.time + 30f;
                    return;
                }
                startAt = -1f;
                Begin(inside[Random.Range(0, inside.Count)]);
                Plugin.Log.LogInfo($"Kitasan Black: calling out to {target.playerUsername}.");
            }
            if (!teasing || Time.time < nextCall)
            {
                return;
            }
            if (target == null || target.isPlayerDead || !Persona.Reaper.InFacility(target))
            {
                teasing = false;
                Plugin.Log.LogInfo("Kitasan Black: her target left; she gave up for today.");
                return;
            }
            if (callsLeft > 0)
            {
                float progress = 1f - (callsLeft - 1) / (float)Mathf.Max(1, callsTotal - 1);
                var at = CallPoint(target, Mathf.Lerp(40f, 12f, callsTotal > 1 ? progress : 1f));
                Net.ToAll("KVoice", w => w.WriteValueSafe(at));
                callsLeft--;
                nextCall = Time.time + (callsLeft > 0 ? (quick ? Random.Range(3f, 5f) : Random.Range(9f, 18f)) : (quick ? 2f : Random.Range(4f, 7f)));
                return;
            }
            teasing = false;
            var kind = forced ?? (KitasanBlack.Outcome)Random.Range(0, 3);
            KitasanBlack.HostSpawnFor(target, kind);
        }

        /// <summary>De onde a voz vem: um ponto da facility a mais ou menos essa distância do alvo.</summary>
        private static Vector3 CallPoint(PlayerControllerB p, float distance)
        {
            var from = p.transform.position;
            var nodes = RoundManager.Instance.insideAINodes;
            if (nodes != null)
            {
                var pick = nodes.Where(n => n != null).Select(n => n.transform.position)
                    .Where(x => Mathf.Abs(Vector3.Distance(x, from) - distance) < 7f)
                    .OrderBy(_ => Random.value).FirstOrDefault();
                if (pick != Vector3.zero)
                {
                    return pick + Vector3.up * 1.4f;
                }
            }
            var dir = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f) * Vector3.forward;
            return from + dir * distance + Vector3.up * 1.4f;
        }
    }
}

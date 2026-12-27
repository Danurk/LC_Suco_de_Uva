using System.Collections.Generic;
using BowserMod.Assets;
using BowserMod.World;
using GameNetcodeStuff;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

namespace BowserMod.Boss
{
    internal enum BowserEvent : byte
    {
        Land,
        Bounce,
        MineHit,
        Defeated,
        Vanished,
        /// <summary>Alguém soltou o Bowser. arg = índice do jogador | 0x100 se o giro estava forte.</summary>
        Thrown,
        /// <summary>Onda de choque do Bowser in the Sky (at = centro, no chão).</summary>
        Shockwave,
        /// <summary>Um pedaço da arena do Sky começou a cair (arg = 1 a 10).</summary>
        PlatformFall,
        /// <summary>Os tiros do Leon derrubaram o Bowser.</summary>
        LeonStunned,
        /// <summary>Facada do Leon no casco (arg = facadas até agora).</summary>
        Stab,
        /// <summary>O Leon sai de cima do Bowser (arg = índice do jogador | 0x100 se caiu com dano).</summary>
        RiderOff,
    }

    /// <summary>
    /// O Bowser da arena. O host roda a IA (BowserAI.cs) e manda snapshots; todos desenham
    /// a partir deles. Dano em jogador é sempre testado localmente por cada cliente.
    /// Quem segura a cauda controla a pose do Bowser e manda para o host.
    /// </summary>
    internal partial class BowserController : MonoBehaviour
    {
        public static BowserController Instance;

        private const float TickTime = 1f / Sm64Space.FrameRate;
        private const float MarioRadius = 40f;

        // visual
        private GameObject model;
        private Animation animationComponent;
        private readonly List<GameObject> eyes = new List<GameObject>();
        private Renderer[] renderers;
        private InteractTrigger tailTrigger;
        private string playingClip;
        private ScanNodeProperties scanNode;

        // host
        private float tickAccumulator;
        private Vector3 prevTickPos;
        private int prevTickYaw;
        private int ticksSinceSend;
        private bool sendNow;

        // o que está sendo desenhado (host: interpolado; cliente: snapshot suavizado)
        private Vector3 drawPos;
        private float drawYawDeg;
        private int drawAnim;
        private float drawFrame;
        private float drawScaleXZ = 1f;
        private float drawScaleY = 1f;
        private bool drawHidden;
        private bool drawEyesShut;
        private bool drawTangible;
        private bool drawGrabbable;
        private int drawHolder = -1;
        private BowserAct drawAct;
        private Quaternion drawTilt = Quaternion.identity;
        private int drawFallenMask;
        // depois de um reset, um estado antigo (canal não confiável) ainda pode chegar com peças caídas
        private float ignoreFallenUntil;
        private int drawSeed;

        // chamas dos ataques do Fire Sea / Sky, pelo frame da animação
        private int lastAttackAnim = -1;
        private int lastAttackFrame = -1;

        // cliente: último snapshot
        private Vector3 netPos;
        private float netYawDeg;
        private Quaternion netTilt = Quaternion.identity;
        private bool hasSnapshot;

        // efeitos locais
        private int lastFlameFrame = -1;
        private int lastFlameAnim = -1;
        private float lastContactDamage;
        private float blinkTimer = 3f;
        private int blinkFrame = -1;

        // quem segura (local). spinVel em unidades de ângulo do SM64 por frame; positivo = horário (D)
        private const float MaxSpin = 0x1000;     // limite de act_holding_bowser (675 graus/s)
        /// <summary>
        /// bowser_thrown_dropped_update multiplica a velocidade por 2,5 quando ela passa de 90, ou seja,
        /// com o giro acima de 90 * 3000 / 70 (~94% do máximo). Abaixo disso o Bowser cai perto.
        /// </summary>
        private const float PowerThrowSpin = 90f * 3000f / 70f;
        private const float SpinBrake = 0x60;     // por frame apertando o lado contrário
        private const float SpinDecay = 0x14;     // por frame sem apertar nada (o embalo dura uns 6 s)

        /// <summary>
        /// Aceleração do giro: começa devagar (o Bowser é pesado) e pega embalo conforme gira.
        /// a(x) = a0 * (0,4 + 1,2x), com x = velocidade / máxima; a0 sai da integral
        /// de 0 a 1 de dx / a(x) = ln(4) / 1,2 ≈ 1,155, para o tempo total bater com a config.
        /// </summary>
        private float SpinAccel(float speed)
        {
            float a0 = MaxSpin * 1.155f / (Mathf.Max(0.5f, ModConfig.SpinUpSeconds.Value) * Sm64Space.FrameRate);
            return a0 * (0.4f + 1.2f * Mathf.Clamp01(Mathf.Abs(speed) / MaxSpin));
        }
        private bool holdingLocal;
        private float holdStart;
        private float heldBodyYaw;
        private float spinVel;
        private float spinAccumulator;
        private float degreesSinceShake;
        private int noSpinFrames;
        private float poseSendTimer;
        private Vector3 heldPos;
        private int heldYaw;
        /// <summary>Quem segura é o Mario local: as ações do SM64 (libsm64) fazem o agarrar/girar/soltar.</summary>
        private bool marioHold;
        private float marioGrabRetry;

        public static BowserController Create(Vector3 smHome, BowserStage stage, Transform parent)
        {
            var go = new GameObject("BowserMod.Bowser");
            go.transform.SetParent(parent, false);
            var b = go.AddComponent<BowserController>();
            b.home = smHome;
            b.stage = stage;
            b.BuildModel();
            b.scanNode.subText = StageInfo.Get(stage).Title;
            b.SetupSounds();
            Instance = b;
            return b;
        }

        public static void RegisterMessages()
        {
            Net.On("BState", (s, r) => Instance?.OnSnapshot(r));
            Net.On("BEvent", (s, r) => Instance?.OnEvent(r));
            Net.On("BGrab", (s, r) => { r.ReadValueSafe(out int p); if (Net.IsHost && Net.Owns(s, p)) Instance?.HostGrab(p); });
            Net.On("BHeld", (s, r) => Instance?.OnHeldPose(s, r));
            Net.On("BThrow", (s, r) => Instance?.OnThrow(s, r));
            RegisterLeon();
        }

        private void BuildModel()
        {
            model = ModAssets.Bowser.Spawn(transform.position, Quaternion.identity, Sm64Space.ModelScale, transform);
            model.transform.localPosition = Vector3.zero;
            model.transform.localRotation = Quaternion.identity;
            animationComponent = model.GetComponent<Animation>();
            animationComponent.wrapMode = WrapMode.ClampForever;
            foreach (AnimationState st in animationComponent)
            {
                st.wrapMode = WrapMode.ClampForever;
            }
            foreach (var name in ModAssets.BowserEyeMeshes)
            {
                var t = model.transform.Find(name);
                if (t != null)
                {
                    eyes.Add(t.gameObject);
                }
            }
            renderers = model.GetComponentsInChildren<Renderer>(true);

            // âncora da cauda: 90 unidades à frente do osso da cauda (oParentRelativePosX), como no original
            var tail = FindDeep(model.transform, "part09");
            var anchor = new GameObject("BowserMod.TailTrigger");
            anchor.transform.SetParent(tail != null ? tail : model.transform, false);
            anchor.transform.localPosition = new Vector3(-0.9f, 0f, 0f);
            anchor.layer = 9;
            anchor.tag = "InteractTrigger";
            var sphere = anchor.AddComponent<SphereCollider>();
            sphere.isTrigger = true;
            sphere.radius = 1.4f;
            tailTrigger = anchor.AddComponent<InteractTrigger>();
            tailTrigger.hoverTip = "Grab tail : [E]";
            tailTrigger.disabledHoverTip = "";
            tailTrigger.hoverIcon = FindHoverIcon();
            tailTrigger.interactable = false;
            tailTrigger.oneHandedItemAllowed = true;
            tailTrigger.twoHandedItemAllowed = false;
            tailTrigger.interactCooldown = true;
            tailTrigger.cooldownTime = 0.5f;
            tailTrigger.onInteract = new InteractEvent();
            tailTrigger.onInteractEarly = new InteractEvent();
            tailTrigger.onInteractEarlyOtherClients = new InteractEvent();
            tailTrigger.onStopInteract = new InteractEvent();
            tailTrigger.onCancelAnimation = new InteractEvent();
            tailTrigger.holdingInteractEvent = new InteractEventFloat();
            tailTrigger.onInteract.AddListener(OnTailInteract);

            // scan (botão direito) como os monstros do jogo; fica na altura do peito
            scanNode = ScanNode.Create(transform, new Vector3(0f, 2.6f, 0f), "Bowser", "King of the Koopas", ScanNode.Danger, 1, 90);
        }

        private static Transform FindDeep(Transform root, string name)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t.name == name)
                {
                    return t;
                }
            }
            return null;
        }

        private static Sprite FindHoverIcon()
        {
            foreach (var it in Resources.FindObjectsOfTypeAll<InteractTrigger>())
            {
                if (it.hoverIcon != null)
                {
                    return it.hoverIcon;
                }
            }
            return null;
        }

        private static string AnimName(int index) =>
            index >= 0 && index < ModAssets.BowserAnimOrder.Count ? ModAssets.BowserAnimOrder[index] : null;

        private static int AnimIndexOf(string name) => ModAssets.BowserAnimOrder.IndexOf(name);

        public void ResetBowser()
        {
            if (Net.IsHost || !Net.Active)
            {
                HostResetState();
                prevTickPos = pos;
                prevTickYaw = yaw;
            }
            drawPos = netPos = home;
            drawYawDeg = netYawDeg = 0f;
            drawAnim = AnimIndexOf("idle");
            drawFrame = 0f;
            drawScaleXZ = drawScaleY = 1f;
            drawHidden = false;
            drawHolder = -1;
            drawAct = BowserAct.Wait;
            drawTilt = netTilt = Quaternion.identity;
            drawFallenMask = 0;
            drawRider = -1;
            drawStabs = 0;
            ignoreFallenUntil = Time.time + 0.5f;
            hasSnapshot = false;
            ResetSounds();
            if (holdingLocal)
            {
                EndHold();
            }
        }

        // ------------------------------------------------------------------
        // Loop
        // ------------------------------------------------------------------

        private void Update()
        {
            float dt = Time.deltaTime;
            if (Net.IsHost)
            {
                HostUpdate(dt);
            }
            else
            {
                ClientUpdate(dt);
            }
            UpdateLocalHolder(dt);
            ApplyVisuals(dt);
            ApplyArena();
            UpdateSounds(dt);
            SpawnBreathFlames();
            SpawnAttackFlames();
            CheckLocalContact();
            FlushLeonHits();
        }

        private void HostUpdate(float dt)
        {
            tickAccumulator += dt;
            int guard = 0;
            while (tickAccumulator >= TickTime && guard++ < 5)
            {
                tickAccumulator -= TickTime;
                prevTickPos = pos;
                prevTickYaw = yaw;
                HostTick();
                ticksSinceSend++;
                bool active = act != BowserAct.Wait || mario != null;
                if (sendNow || ticksSinceSend >= (active ? 2 : 15))
                {
                    SendSnapshot();
                }
            }
            if (guard >= 5)
            {
                tickAccumulator = 0f;
            }
            float alpha = Mathf.Clamp01(tickAccumulator / TickTime);
            drawPos = Vector3.Lerp(prevTickPos, pos, alpha);
            drawYawDeg = Mathf.LerpAngle(YawDeg(prevTickYaw), YawDeg(yaw), alpha);
            drawAnim = animIndex;
            drawFrame = animFrame + (animJustSet ? 0f : alpha);
            drawScaleXZ = scaleXZ;
            drawScaleY = scaleY;
            // a transparência do teleporte vira "some e aparece"
            drawHidden = hidden || opacity < 100;
            drawEyesShut = eyesShut;
            drawTangible = HostTangible();
            drawGrabbable = HostGrabbable();
            drawHolder = holder;
            drawAct = act;
            drawTilt = ArenaManager.TiltFromSm64(tiltPitch, tiltRoll);
            drawFallenMask = fallenMask;
            drawSeed = attackSeed;
            drawRider = rider;
            drawStabs = stabs;
        }

        private static float YawDeg(int sm64Yaw) => -(sm64Yaw & 0xFFFF) / 65536f * 360f;

        private bool HostTangible()
        {
            if (hidden || opacity < 100 || holder >= 0)
            {
                return false;
            }
            return act != BowserAct.Dead && act != BowserAct.JumpOntoStage && act != BowserAct.LeonStun
                && !(act == BowserAct.Thrown && actTimer < 15);
        }

        private void ClientUpdate(float dt)
        {
            float k = 1f - Mathf.Exp(-14f * dt);
            if ((netPos - drawPos).sqrMagnitude > 1500f * 1500f)
            {
                drawPos = netPos;
            }
            drawPos = Vector3.Lerp(drawPos, netPos, k);
            drawYawDeg = Mathf.LerpAngle(drawYawDeg, netYawDeg, k);
            drawTilt = Quaternion.Slerp(drawTilt, netTilt, k);
            var info = ModAssets.BowserAnims.TryGetValue(AnimName(drawAnim) ?? "", out var a) ? a : null;
            if (info != null)
            {
                drawFrame += dt * Sm64Space.FrameRate;
                if (drawFrame >= info.Frames)
                {
                    drawFrame = info.Loop ? info.LoopStart + (drawFrame - info.Frames) : info.Frames - 1;
                }
            }
        }

        // ------------------------------------------------------------------
        // Visual
        // ------------------------------------------------------------------

        private void ApplyVisuals(float dt)
        {
            var p = drawPos;
            float yawDeg = drawYawDeg;
            if (holdingLocal)
            {
                p = heldPos;
                yawDeg = YawDeg(heldYaw);
            }
            transform.position = Sm64Space.ToWorld(p);
            transform.rotation = Quaternion.Euler(0f, yawDeg, 0f);
            model.transform.localScale = new Vector3(Sm64Space.ModelScale * drawScaleXZ, Sm64Space.ModelScale * drawScaleY,
                Sm64Space.ModelScale * drawScaleXZ);

            bool visible = !drawHidden && drawScaleY > 0.01f;
            foreach (var r in renderers)
            {
                if (r != null)
                {
                    r.enabled = visible;
                }
            }

            string clip = AnimName(drawAnim);
            if (clip != null && animationComponent[clip] != null)
            {
                var st = animationComponent[clip];
                if (playingClip != clip)
                {
                    animationComponent.Stop();
                    animationComponent.Play(clip);
                    playingClip = clip;
                }
                st.enabled = true;
                st.weight = 1f;
                st.speed = 0f;
                st.time = Mathf.Max(0f, drawFrame) / Sm64Space.FrameRate;
            }

            // olhos: fechados quando atordoado/derrotado, piscando de vez em quando
            int eyeCase = 0;
            if (drawEyesShut)
            {
                eyeCase = 2;
            }
            else
            {
                blinkTimer -= dt;
                if (blinkTimer <= 0f)
                {
                    blinkFrame = 0;
                    blinkTimer = Random.Range(2f, 5f);
                }
                if (blinkFrame >= 0)
                {
                    blinkFrame++;
                    eyeCase = blinkFrame < 4 ? 1 : blinkFrame < 8 ? 2 : blinkFrame < 12 ? 1 : 0;
                    if (blinkFrame >= 12)
                    {
                        blinkFrame = -1;
                    }
                }
            }
            for (int i = 0; i < eyes.Count; i++)
            {
                eyes[i].SetActive(i == eyeCase);
            }

            var local = PlayerWarp.Local;
            tailTrigger.interactable = drawGrabbable && visible && !holdingLocal && local != null && !local.isPlayerDead;
            if (scanNode.gameObject.activeSelf != visible)
            {
                scanNode.gameObject.SetActive(visible);
            }
            // o terminal pode carregar depois da arena: o ID do bestiário chega aqui quando existir
            scanNode.creatureScanID = Bestiary.BowserFileId;
        }

        /// <summary>bhv_bowser_flame_spawn_loop: chamas nos frames 46-84 da animação de bafo.</summary>
        private void SpawnBreathFlames()
        {
            int breath = AnimIndexOf("breath");
            if (drawAnim != breath || drawHidden)
            {
                lastFlameAnim = drawAnim;
                lastFlameFrame = -1;
                return;
            }
            int frame = Mathf.FloorToInt(drawFrame);
            if (lastFlameAnim != breath || frame < lastFlameFrame)
            {
                lastFlameFrame = frame - 1;
                lastFlameAnim = breath;
            }
            var table = ModAssets.FlameTable;
            int frames = ModAssets.BowserAnims["breath"].Frames;
            int yawSm = Sm64Space.WorldYawToSm64(drawYawDeg);
            float s = Sm64Space.Sins(yawSm), c = Sm64Space.Coss(yawSm);
            for (int f = lastFlameFrame + 1; f <= frame; f++)
            {
                int af = f + 1;
                if (af == frames)
                {
                    af = 0;
                }
                if (af <= 45 || af >= 85 || (af & 1) != 0 || af >= table.Length)
                {
                    continue;
                }
                var d = table[af];
                var origin = drawPos + new Vector3(d[2] * s + d[0] * c, d[1], d[2] * c - d[0] * s);
                BowserFlame.SpawnGrowing(origin, (d[3] + yawSm) & 0xFFFF, d[4] + 0xC00, transform.parent);
            }
            lastFlameFrame = frame;
        }

        /// <summary>Inclinação da plataforma do Fire Sea e pedaços do Sky que já caíram (para quem perdeu o evento).</summary>
        private void ApplyArena()
        {
            var arena = ArenaManager.Instance;
            if (arena == null)
            {
                return;
            }
            arena.SetTilt(drawTilt);
            if (drawFallenMask != 0)
            {
                foreach (var piece in arena.SkyPlatforms)
                {
                    if ((drawFallenMask & (1 << (piece.Index - 1))) != 0 && !piece.Fallen)
                    {
                        piece.StartFall();
                    }
                }
            }
        }

        /// <summary>
        /// Fogo dos ataques novos, pelo frame da animação (como o bafo): "breath_quick" cospe a bola
        /// de fogo no frame 5 e "breath_up" solta as chamas para o céu do frame 25 ao 35.
        /// </summary>
        private void SpawnAttackFlames()
        {
            string anim = AnimName(drawAnim);
            bool spit = anim == "breath_quick", sky = anim == "breath_up";
            int frame = Mathf.FloorToInt(drawFrame);
            if ((!spit && !sky) || drawHidden)
            {
                lastAttackAnim = drawAnim;
                lastAttackFrame = -1;
                return;
            }
            if (lastAttackAnim != drawAnim || frame < lastAttackFrame)
            {
                lastAttackFrame = frame - 1;
                lastAttackAnim = drawAnim;
            }
            int yawSm = Sm64Space.WorldYawToSm64(drawYawDeg);
            for (int f = lastAttackFrame + 1; f <= frame; f++)
            {
                int seed = drawSeed * 977 + f * 31;
                if (spit && f == 5)
                {
                    BowserFlame.SpawnSpit(drawPos + Relative(yawSm, 0f, 200f, 180f), yawSm, seed, transform.parent);
                }
                else if (sky && f > 24 && f < 36)
                {
                    // frame 35: chama azul; antes, vermelhas
                    BowserFlame.SpawnSkyBurst(drawPos + Relative(yawSm, 0f, 400f, 100f), yawSm, f == 35 ? 1 : 0, seed, transform.parent);
                }
            }
            lastAttackFrame = frame;
        }

        /// <summary>spawn_object_relative: deslocamento (x, y, z) girado pelo yaw do Bowser.</summary>
        private static Vector3 Relative(int yawSm, float x, float y, float z)
        {
            float s = Sm64Space.Sins(yawSm), c = Sm64Space.Coss(yawSm);
            return new Vector3(z * s + x * c, y, z * c - x * s);
        }

        public bool IsHeld => drawAct == BowserAct.Held;

        public Vector3 SmPosition => drawPos;

        /// <summary>Ângulo (SM64) de um ponto para o jogador vivo mais próximo na arena (o "Mario" das chamas).</summary>
        public static bool NearestPlayerAngle(Vector3 smFrom, out int angle)
        {
            angle = 0;
            float best = float.MaxValue;
            bool found = false;
            foreach (var p in StartOfRound.Instance.allPlayerScripts)
            {
                if (p == null || !p.isPlayerControlled || p.isPlayerDead || !Sm64Space.IsInArena(p.transform.position))
                {
                    continue;
                }
                var sm = Sm64Space.ToSm64(p.transform.position);
                float d = (sm - smFrom).sqrMagnitude;
                if (d < best)
                {
                    best = d;
                    angle = Sm64Space.Atan2s(sm.z - smFrom.z, sm.x - smFrom.x);
                    found = true;
                }
            }
            return found;
        }

        /// <summary>Encostar no corpo (bhvBowserBodyAnchor: raio 100, altura 300) machuca e empurra.</summary>
        private void CheckLocalContact()
        {
            if (!drawTangible || Time.time - lastContactDamage < 1.5f)
            {
                return;
            }
            var p = PlayerWarp.Local;
            if (p == null || p.isPlayerDead || holdingLocal || !Sm64Space.IsInArena(p.transform.position))
            {
                return;
            }
            var ps = Sm64Space.ToSm64(p.transform.position);
            float dx = ps.x - drawPos.x, dz = ps.z - drawPos.z;
            float r = 100f + MarioRadius;
            if (dx * dx + dz * dz > r * r || ps.y > drawPos.y + 300f || ps.y + 160f < drawPos.y)
            {
                return;
            }
            lastContactDamage = Time.time;
            p.DamagePlayer(ModConfig.ContactDamage.Value, causeOfDeath: CauseOfDeath.Mauling);
            var away = new Vector3(-dx, 0f, dz).normalized; // espelho X: SM64 -> mundo
            p.externalForceAutoFade += away * 18f + Vector3.up * 8f;
        }

        // ------------------------------------------------------------------
        // Rede
        // ------------------------------------------------------------------

        private void SendSnapshot()
        {
            ticksSinceSend = 0;
            sendNow = false;
            byte flags = 0;
            if (eyesShut) flags |= 1;
            if (hidden || opacity < 100) flags |= 2;
            if (HostTangible()) flags |= 4;
            if (HostGrabbable()) flags |= 8;
            var p = pos;
            ushort y = (ushort)yaw;
            byte a = (byte)act;
            short anim = (short)animIndex;
            short frame = (short)animFrame;
            sbyte h = (sbyte)holder;
            float sxz = scaleXZ, sy = scaleY;
            short tp = (short)tiltPitch, tr = (short)tiltRoll;
            ushort fallen = (ushort)fallenMask, seed = (ushort)attackSeed;
            sbyte rd = (sbyte)rider;
            byte st = (byte)Mathf.Clamp(stabs, 0, 255);
            Net.ToAll("BState", w =>
            {
                w.WriteValueSafe(p);
                w.WriteValueSafe(y);
                w.WriteValueSafe(a);
                w.WriteValueSafe(anim);
                w.WriteValueSafe(frame);
                w.WriteValueSafe(h);
                w.WriteValueSafe(sxz);
                w.WriteValueSafe(sy);
                w.WriteValueSafe(flags);
                w.WriteValueSafe(tp);
                w.WriteValueSafe(tr);
                w.WriteValueSafe(fallen);
                w.WriteValueSafe(seed);
                w.WriteValueSafe(rd);
                w.WriteValueSafe(st);
            }, NetworkDelivery.UnreliableSequenced);
        }

        private void OnSnapshot(FastBufferReader r)
        {
            if (Net.IsHost)
            {
                return;
            }
            r.ReadValueSafe(out Vector3 p);
            r.ReadValueSafe(out ushort y);
            r.ReadValueSafe(out byte a);
            r.ReadValueSafe(out short anim);
            r.ReadValueSafe(out short frame);
            r.ReadValueSafe(out sbyte h);
            r.ReadValueSafe(out float sxz);
            r.ReadValueSafe(out float sy);
            r.ReadValueSafe(out byte flags);
            r.ReadValueSafe(out short tp);
            r.ReadValueSafe(out short tr);
            r.ReadValueSafe(out ushort fallen);
            r.ReadValueSafe(out ushort seed);
            r.ReadValueSafe(out sbyte rd);
            r.ReadValueSafe(out byte st);
            drawRider = rd;
            drawStabs = st;
            netTilt = ArenaManager.TiltFromSm64(tp, tr);
            drawFallenMask = Time.time < ignoreFallenUntil ? 0 : fallen;
            drawSeed = seed;
            netPos = p;
            netYawDeg = YawDeg(y);
            if (!hasSnapshot)
            {
                drawPos = p;
                drawYawDeg = netYawDeg;
                hasSnapshot = true;
            }
            if (anim != drawAnim || Mathf.Abs(drawFrame - frame) > 3f)
            {
                drawFrame = frame;
            }
            drawAnim = anim;
            drawAct = (BowserAct)a;
            drawHolder = h;
            drawScaleXZ = sxz;
            drawScaleY = sy;
            drawEyesShut = (flags & 1) != 0;
            drawHidden = (flags & 2) != 0;
            drawTangible = (flags & 4) != 0;
            drawGrabbable = (flags & 8) != 0;
        }

        private void SendEvent(BowserEvent e, Vector3 at, int arg)
        {
            byte t = (byte)e;
            Net.ToAll("BEvent", w =>
            {
                w.WriteValueSafe(t);
                w.WriteValueSafe(at);
                w.WriteValueSafe(arg);
            });
        }

        private void OnEvent(FastBufferReader r)
        {
            r.ReadValueSafe(out byte t);
            r.ReadValueSafe(out Vector3 at);
            r.ReadValueSafe(out int arg);
            var e = (BowserEvent)t;
            PlayEventSound(e, at, arg);
            var p = PlayerWarp.Local;
            bool localInArena = p != null && !p.isPlayerDead && Sm64Space.IsInArena(p.transform.position);
            float dist = localInArena ? Vector3.Distance(Sm64Space.ToSm64(p.transform.position), at) : float.MaxValue;
            switch (e)
            {
                case BowserEvent.Land:
                    if (arg == 1 && dist < 850f)
                    {
                        // INT_STATUS_MARIO_KNOCKBACK_DMG
                        p.DamagePlayer(ModConfig.LandingDamage.Value, causeOfDeath: CauseOfDeath.Crushing);
                        var away = Sm64Space.ToWorld(Sm64Space.ToSm64(p.transform.position)) - Sm64Space.ToWorld(at);
                        away.y = 0f;
                        p.externalForceAutoFade += away.normalized * 14f + Vector3.up * 6f;
                        HUDManager.Instance.ShakeCamera(ScreenShakeType.Big);
                    }
                    else if (dist < 6000f)
                    {
                        // INT_STATUS_MARIO_STUNNED
                        HUDManager.Instance.ShakeCamera(ScreenShakeType.Big);
                    }
                    break;
                case BowserEvent.Bounce:
                    if (dist < 2500f)
                    {
                        HUDManager.Instance.ShakeCamera(ScreenShakeType.Small);
                    }
                    break;
                case BowserEvent.MineHit:
                    var arena = ArenaManager.Instance;
                    if (arena != null && arg >= 0 && arg < arena.Mines.Count)
                    {
                        arena.Mines[arg].Explode();
                    }
                    break;
                case BowserEvent.Vanished:
                    ArenaManager.Instance?.SetCenterPipe(true);
                    // bowser_spawn_collectable: chave (Dark World, Fire Sea) ou Grand Star (Sky)
                    if (Net.IsHost && ModConfig.RewardsEnabled.Value)
                    {
                        Items.BowserRewards.HostSpawn(stage, at);
                    }
                    break;
                case BowserEvent.Shockwave:
                    BowserShockwave.Spawn(at, transform.parent);
                    break;
                case BowserEvent.PlatformFall:
                    var pieces = ArenaManager.Instance != null ? ArenaManager.Instance.SkyPlatforms : null;
                    if (pieces != null && arg >= 1 && arg <= pieces.Count)
                    {
                        pieces[arg - 1].StartFall();
                    }
                    break;
                case BowserEvent.LeonStunned:
                case BowserEvent.Stab:
                case BowserEvent.RiderOff:
                    OnLeonEvent(e, at, arg);
                    break;
            }
        }

        private void OnHeldPose(ulong sender, FastBufferReader r)
        {
            r.ReadValueSafe(out int player);
            r.ReadValueSafe(out Vector3 p);
            r.ReadValueSafe(out ushort y);
            if (Net.IsHost && act == BowserAct.Held && player == holder && Net.Owns(sender, player))
            {
                pos = p;
                yaw = y;
            }
        }

        private void OnThrow(ulong sender, FastBufferReader r)
        {
            r.ReadValueSafe(out int player);
            r.ReadValueSafe(out Vector3 playerSm);
            r.ReadValueSafe(out ushort y);
            r.ReadValueSafe(out int spin);
            if (Net.IsHost && Net.Owns(sender, player))
            {
                HostThrow(player, playerSm, y, spin);
            }
        }

        // ------------------------------------------------------------------
        // Segurar e girar (jogador local)
        // ------------------------------------------------------------------

        private void OnTailInteract(PlayerControllerB player)
        {
            if (player == null || player != PlayerWarp.Local || holdingLocal)
            {
                return;
            }
            // o Mario precisa das mãos livres (no SM64 o B com algo nas mãos arremessa o objeto)
            if (Mario.MarioPlayer.IsLocalMario(player) && player.currentlyHeldObjectServer != null)
            {
                World.Hints.Note("Mario needs empty hands");
                return;
            }
            int index = (int)player.playerClientId;
            Net.ToHost("BGrab", w => w.WriteValueSafe(index));
        }

        private void UpdateLocalHolder(float dt)
        {
            var p = PlayerWarp.Local;
            if (p == null)
            {
                return;
            }
            int me = (int)p.playerClientId;
            TryMarioGrab(p, me);
            bool shouldHold = drawHolder == me && !p.isPlayerDead && drawAct == BowserAct.Held;
            if (shouldHold && !holdingLocal)
            {
                BeginHold(p);
            }
            else if (!shouldHold && holdingLocal)
            {
                EndHold();
            }
            if (!holdingLocal)
            {
                return;
            }

            // act_holding_bowser, com A/D no lugar do analógico: o giro ganha velocidade aos poucos
            float input = 0f;
            var move = InputSystem.actions != null ? InputSystem.actions.FindAction("Move") : null;
            if (move != null)
            {
                input = move.ReadValue<Vector2>().x;
            }
            spinAccumulator += dt * Sm64Space.FrameRate;
            while (spinAccumulator >= 1f)
            {
                spinAccumulator -= 1f;
                if (Mathf.Abs(input) > 0.3f)
                {
                    float dirInput = Mathf.Sign(input);
                    bool braking = spinVel != 0f && Mathf.Sign(spinVel) != dirInput;
                    spinVel += dirInput * (braking ? SpinBrake : SpinAccel(spinVel)) * Mathf.Abs(input);
                    noSpinFrames = 0;
                }
                else
                {
                    spinVel = Mathf.MoveTowards(spinVel, 0f, SpinDecay);
                    noSpinFrames = Mathf.Abs(spinVel) < 0x40 ? noSpinFrames + 1 : 0;
                }
                spinVel = Mathf.Clamp(spinVel, -MaxSpin, MaxSpin);
            }
            float degreesPerSecond = spinVel / 65536f * 360f * Sm64Space.FrameRate;
            if (!marioHold)
            {
                heldBodyYaw += degreesPerSecond * dt;
                ApplyHeldRotation(p);
            }

            // a cada volta rápida a câmera treme (no N64 era o rumble + som de giro)
            degreesSinceShake += Mathf.Abs(degreesPerSecond * dt);
            if (degreesSinceShake >= 360f)
            {
                degreesSinceShake -= 360f;
                if (Mathf.Abs(spinVel) > MaxSpin * 0.5f)
                {
                    HUDManager.Instance.ShakeCamera(ScreenShakeType.Small);
                }
            }

            if (marioHold)
            {
                MarioHoldStep(p, me);
                return;
            }

            // o Bowser fica um pouco à direita, para dar para ver as bombas em primeira pessoa
            var flat = Quaternion.Euler(0f, heldBodyYaw, 0f) * Vector3.forward;
            var dir = Quaternion.Euler(0f, 50f, 0f) * flat;
            var world = p.transform.position + dir * (380f * Sm64Space.Scale);
            heldPos = Sm64Space.ToSm64(world);
            heldPos.y = Sm64Space.ToSm64(p.transform.position).y;
            heldYaw = Sm64Space.WorldYawToSm64(Quaternion.LookRotation(dir).eulerAngles.y);

            SendHeldPose(me, dt);

            bool release = false;
            if (Time.time - holdStart > 0.4f)
            {
                var actions = IngamePlayerSettings.Instance != null && IngamePlayerSettings.Instance.playerInput != null
                    ? IngamePlayerSettings.Instance.playerInput.actions : null;
                var interact = actions?.FindAction("Interact");
                var activate = actions?.FindAction("ActivateItem");
                release = (interact != null && interact.WasPressedThisFrame()) || (activate != null && activate.WasPressedThisFrame());
            }
            // 120 frames sem girar: solta sozinho (ACT_RELEASING_BOWSER com arg 1)
            if (release || noSpinFrames > 120)
            {
                Throw(p, me, release ? (int)spinVel : 0);
            }
        }

        private void SendHeldPose(int me, float dt)
        {
            poseSendTimer -= dt;
            if (poseSendTimer <= 0f)
            {
                poseSendTimer = 0.05f;
                var hp = heldPos;
                ushort hy = (ushort)heldYaw;
                Net.ToHost("BHeld", w =>
                {
                    w.WriteValueSafe(me);
                    w.WriteValueSafe(hp);
                    w.WriteValueSafe(hy);
                }, NetworkDelivery.UnreliableSequenced);
            }
        }

        /// <summary>
        /// Mario: como no SM64, o soco (ou o mergulho) na âncora da cauda, olhando para o mesmo lado que o
        /// Bowser (até 120 graus de diferença, mario_check_object_grab), agarra. O host confirma pelo BGrab.
        /// </summary>
        private void TryMarioGrab(PlayerControllerB p, int me)
        {
            var mp = Mario.MarioPlayer.Local;
            if (holdingLocal || mp == null || mp.Player != p || !drawGrabbable || drawHidden || p.isPlayerDead
                || Time.time < marioGrabRetry || !mp.CanGrabNow)
            {
                return;
            }
            var face = Quaternion.Euler(0f, YawDeg(mp.FaceYawSm), 0f) * Vector3.forward;
            var hand = mp.WorldPosition + face * 0.5f;
            var tail = tailTrigger.transform.position;
            var d = tail - hand;
            if (Mathf.Abs(d.y) > 1.6f || new Vector2(d.x, d.z).sqrMagnitude > 1.3f * 1.3f)
            {
                return;
            }
            if (Sm64Space.AbsAngleDiff(mp.FaceYawSm, Sm64Space.WorldYawToSm64(drawYawDeg)) > 0x5555)
            {
                return;
            }
            marioGrabRetry = Time.time + 0.5f;
            Net.ToHost("BGrab", w => w.WriteValueSafe(me));
        }

        /// <summary>Mario segurando: o A/D vira o angleVel do SM64; o Bowser fica no HOLP das mãos dele.</summary>
        private void MarioHoldStep(PlayerControllerB p, int me)
        {
            var mp = Mario.MarioPlayer.Local;
            if (mp == null || mp.Player != p)
            {
                // deixou de ser Mario segurando o Bowser: cai onde está
                Throw(p, me, 0);
                return;
            }
            // positivo no SM64 gira para a esquerda no mundo (X espelhado); D (spinVel > 0) gira para a direita
            mp.BowserSpin = -(int)spinVel;
            heldPos = Sm64Space.ToSm64(mp.BowserHandWorld);
            heldYaw = mp.FaceYawSm;
            SendHeldPose(me, Time.deltaTime);
            if (mp.BowserRelease != 0)
            {
                int release = mp.BowserRelease;
                mp.BowserRelease = 0;
                Throw(p, me, release == 2 ? (int)spinVel : 0);
            }
        }

        private void BeginHold(PlayerControllerB p)
        {
            holdingLocal = true;
            holdStart = Time.time;
            heldBodyYaw = p.thisPlayerBody.eulerAngles.y;
            spinVel = 0f;
            spinAccumulator = 0f;
            degreesSinceShake = 0f;
            noSpinFrames = 0;
            var mp = Mario.MarioPlayer.Local;
            marioHold = mp != null && mp.Player == p;
            if (marioHold)
            {
                mp.GrabBowser(Sm64Space.WorldYawToSm64(drawYawDeg));
                heldPos = Sm64Space.ToSm64(mp.BowserHandWorld);
                heldYaw = mp.FaceYawSm;
                Plugin.Log.LogInfo("Mario grabbed Bowser's tail (SM64 actions).");
            }
            else
            {
                p.disableMoveInput = true;
            }
        }

        /// <summary>
        /// Enquanto segura, o giro manda na direção do corpo e o mouse só mexe a câmera na vertical.
        /// Chamado depois de PlayerControllerB.PlayerLookInput (que sincroniza a rotação com os outros).
        /// </summary>
        public void ApplyHeldRotation(PlayerControllerB p)
        {
            if (!holdingLocal || marioHold || p == null || p != PlayerWarp.Local)
            {
                return;
            }
            var e = p.thisPlayerBody.eulerAngles;
            p.thisPlayerBody.eulerAngles = new Vector3(e.x, heldBodyYaw, e.z);
            if (p.smoothLookTurnCompass != null && p.smoothLookMultiplier != 25f)
            {
                var c = p.smoothLookTurnCompass.eulerAngles;
                p.smoothLookTurnCompass.eulerAngles = new Vector3(c.x, heldBodyYaw, c.z);
            }
        }

        private void LateUpdate()
        {
            var p = PlayerWarp.Local;
            if (!holdingLocal || p == null || p.cursorTip == null)
            {
                return;
            }
            ApplyHeldRotation(p);
            int percent = Mathf.RoundToInt(Mathf.Abs(spinVel) / MaxSpin * 100f);
            string keys = marioHold ? "A/D: spin   [LMB] or [E]: let go" : "A/D: spin   [E]: let go";
            int filled = Mathf.Clamp(percent / 10, 0, 10);
            bool power = Mathf.Abs(spinVel) >= PowerThrowSpin;
            p.cursorTip.text = "Power: [" + new string('|', filled) + new string('.', 10 - filled) + "] " + percent + "%"
                + (power ? "  FULL POWER!" : "") + "\n"
                + keys;
        }

        private void EndHold()
        {
            holdingLocal = false;
            var p = PlayerWarp.Local;
            if (marioHold)
            {
                marioHold = false;
                // o host tirou o Bowser (ou o Mario já soltou: aí não faz nada)
                var mp = Mario.MarioPlayer.Local;
                if (mp != null)
                {
                    mp.BowserSpin = 0;
                    mp.DropBowser();
                }
                if (p != null && p.cursorTip != null)
                {
                    p.cursorTip.text = "";
                }
                return;
            }
            if (p != null)
            {
                p.disableMoveInput = false;
                if (p.cursorTip != null)
                {
                    p.cursorTip.text = "";
                }
            }
        }

        private void Throw(PlayerControllerB p, int me, int spin)
        {
            var mp = Mario.MarioPlayer.Local;
            bool asMario = marioHold && mp != null && mp.Player == p;
            var playerSm = Sm64Space.ToSm64(asMario ? mp.WorldPosition : p.transform.position);
            ushort y = (ushort)(asMario ? mp.FaceYawSm : Sm64Space.WorldYawToSm64(heldBodyYaw));
            Net.ToHost("BThrow", w =>
            {
                w.WriteValueSafe(me);
                w.WriteValueSafe(playerSm);
                w.WriteValueSafe(y);
                w.WriteValueSafe(spin);
            });
            EndHold();
            // até o snapshot chegar, desenha a partir da pose de soltura
            drawPos = heldPos;
            drawYawDeg = YawDeg(heldYaw);
            drawHolder = -1;
        }

        private void OnDestroy()
        {
            if (holdingLocal)
            {
                EndHold();
            }
            if (Instance == this)
            {
                Instance = null;
            }
        }
    }
}

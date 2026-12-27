using BowserMod.World;
using GameNetcodeStuff;
using UnityEngine;

namespace BowserMod.Boss
{
    internal enum BowserAct : byte
    {
        Wait,
        IntroWalk,
        Default,
        WalkToMario,
        BreathFire,
        QuickJump,
        Dance,
        Held,
        Thrown,
        HitMine,
        JumpOntoStage,
        Dead,
        // Bowser in the Fire Sea / in the Sky
        Teleport,
        SpitFireIntoSky,
        SpitFireOntoFloor,
        BigJump,
        Charge,
        HitEdge,
        TurnFromEdge,
        TiltPlatform,
        // Leon (BowserLeon.cs): derrubado pelos tiros, de barriga; o Leon sobe no casco e esfaqueia
        LeonStun,
    }

    /// <summary>
    /// Simulação do Bowser, portada de src/game/behaviors/bowser.inc.c (as ações das outras lutas
    /// ficam em BowserAIStages.cs).
    /// Roda só no host, a 30 ticks por segundo, em unidades do SM64. "Mario" é o jogador vivo
    /// mais próximo dentro da arena.
    /// </summary>
    internal partial class BowserController
    {
        private const float DefaultGravity = -4f;   // SET_OBJ_PHYSICS gravity -400
        private const float Bounciness = -0.7f;     // bounciness -70
        private const float DefaultDrag = 10f;      // drag strength 1000
        private const float DeathPlaneY = -6143f;
        private const float DeathPlaneRadius = 10137f;

        // estado da simulação (o que vai no snapshot está marcado em WriteSnapshot)
        private Vector3 home;
        private Vector3 pos;
        private int yaw;
        private float velY;
        private float forwardVel;
        private float gravity = DefaultGravity;
        private float drag = DefaultDrag;
        private BowserAct act = BowserAct.Wait;
        private BowserAct prevAct = BowserAct.Wait;
        private int subAction;
        private int actTimer;
        private int bowserTimer;
        private int animIndex;
        private int animFrame;
        private bool animJustSet;
        private int health;
        private bool eyesShut;
        private bool isReacting = true;
        private int holder = -1;
        private int grabStatus;
        private int opacity = 255;
        private int targetOpacity = 255;
        private float scaleXZ = 1f;
        private float scaleY = 1f;
        private bool hidden;
        private int angleVelYaw;
        private float floorHeight;
        private bool floorIsDeathPlane;
        private bool landed;
        private bool onGround;
        private int ticksWithoutPlayers;
        private int ticksSincePlayersArrived;

        // "Mario"
        private PlayerControllerB mario;
        private Vector3 marioPos;
        private float distToMario = 99999f;
        private int angleToMario;
        private int marioYaw;

        private int AngleToCenter => Sm64Space.Atan2s(-pos.z, -pos.x);

        private float DistToCenter => Mathf.Sqrt(pos.x * pos.x + pos.z * pos.z);

        /// <summary>
        /// Bowser parado no centro, esperando. keepProgress (todos saíram da arena): mantém a vida e o estado da
        /// arena (plataformas do Sky, inclinação do Fire Sea), só esquece o ataque que estava fazendo.
        /// </summary>
        private void HostResetState(bool keepProgress = false)
        {
            pos = home;
            yaw = 0;
            velY = 0f;
            forwardVel = 0f;
            gravity = DefaultGravity;
            drag = DefaultDrag;
            act = prevAct = BowserAct.Wait;
            subAction = actTimer = bowserTimer = 0;
            if (keepProgress)
            {
                ForgetAttack();
            }
            else
            {
                health = Mathf.Max(1, StageInfo.Get(stage).Health);
                ResetStageState();
            }
            eyesShut = false;
            isReacting = true;
            holder = -1;
            grabStatus = 0;
            LeonReset(keepProgress);
            opacity = targetOpacity = 255;
            scaleXZ = scaleY = 1f;
            hidden = false;
            angleVelYaw = 0;
            landed = false;
            onGround = true;
            ticksWithoutPlayers = 0;
            ticksSincePlayersArrived = 0;
            animIndex = -1;
            SetAnim("idle");
            UpdateFloor();
            sendNow = true;
        }

        /// <summary>Um frame do SM64 (bhv_bowser_loop).</summary>
        private void HostTick()
        {
            UpdateMario();
            UpdateFloor();
            LeonHostTick();

            if (act == BowserAct.Held)
            {
                HeldUpdate();
            }
            else
            {
                if (act != prevAct)
                {
                    actTimer = 0;
                    subAction = 0;
                    prevAct = act;
                    attackSeed = Random.Range(1, 0xFFFF);
                }
                RunAction();
                if (act != BowserAct.Held)
                {
                    MoveStandard();
                }
                if (act == BowserAct.Dead)
                {
                    RescueDeadFromFall();
                }
                else if (CheckFallenOffStage())
                {
                    act = BowserAct.JumpOntoStage;
                }
                actTimer++;
            }

            if (act != BowserAct.Dead && opacity != targetOpacity)
            {
                opacity = targetOpacity > opacity ? Mathf.Min(255, opacity + 20) : Mathf.Max(0, opacity - 20);
            }
            TickTiltPlatform();
            TickFallingPlatforms();
            AdvanceAnim();
        }

        private void UpdateMario()
        {
            mario = null;
            distToMario = 99999f;
            int alive = 0;
            foreach (var p in StartOfRound.Instance.allPlayerScripts)
            {
                if (p == null || !p.isPlayerControlled || p.isPlayerDead || !Sm64Space.IsInArena(p.transform.position))
                {
                    continue;
                }
                alive++;
                var sm = Sm64Space.ToSm64(p.transform.position);
                float d = Vector3.Distance(sm, pos);
                if (d < distToMario)
                {
                    distToMario = d;
                    mario = p;
                    marioPos = sm;
                }
            }
            if (mario != null)
            {
                angleToMario = Sm64Space.Atan2s(marioPos.z - pos.z, marioPos.x - pos.x);
                marioYaw = Sm64Space.WorldYawToSm64(mario.transform.eulerAngles.y);
                ticksWithoutPlayers = 0;
                ticksSincePlayersArrived++;
            }
            else
            {
                ticksSincePlayersArrived = 0;
                // ninguém na arena por 3 s: o Bowser volta ao centro e espera (a não ser que já tenha sido
                // derrotado), mas a luta não recomeça: vida, bombas explodidas e plataformas caídas ficam
                if (++ticksWithoutPlayers == 90 && act != BowserAct.Dead && act != BowserAct.Wait)
                {
                    HostResetState(keepProgress: true);
                }
            }
        }

        // ------------------------------------------------------------------
        // Animação (frames do SM64)
        // ------------------------------------------------------------------

        private int AnimFrames => Assets.ModAssets.BowserAnims.TryGetValue(AnimName(animIndex), out var a) ? a.Frames : 1;

        /// <summary>cur_obj_init_animation_with_sound: só reinicia se for outra animação.</summary>
        private void SetAnim(string name)
        {
            int idx = AnimIndexOf(name);
            if (idx != animIndex)
            {
                animIndex = idx;
                animFrame = 0;
                animJustSet = true;
            }
        }

        private bool CheckAnimFrame(int frame) => animFrame == frame;

        /// <summary>cur_obj_check_if_near_animation_end: o penúltimo frame (e o último, sem laço).</summary>
        private bool NearAnimEnd()
        {
            bool loop = Assets.ModAssets.BowserAnims.TryGetValue(AnimName(animIndex) ?? "", out var a) && a.Loop;
            return animFrame == AnimFrames - 2 || (!loop && animFrame == AnimFrames - 1);
        }

        private bool InitAnimAndCheckNearEnd(string name)
        {
            SetAnim(name);
            return NearAnimEnd();
        }

        private void ExtendAnimIfAtEnd()
        {
            if (animFrame >= AnimFrames - 2)
            {
                animFrame = AnimFrames - 3;
            }
        }

        private void AdvanceAnim()
        {
            if (animJustSet)
            {
                animJustSet = false;
                return;
            }
            var info = Assets.ModAssets.BowserAnims.TryGetValue(AnimName(animIndex), out var a) ? a : null;
            if (info == null)
            {
                return;
            }
            animFrame++;
            if (animFrame >= info.Frames)
            {
                animFrame = info.Loop ? info.LoopStart : info.Frames - 1;
            }
        }

        // ------------------------------------------------------------------
        // Física (cur_obj_move_standard com careAboutEdges, sem água e sem paredes)
        // ------------------------------------------------------------------

        public static float FindFloor(Vector3 sm, out bool hasFloor) => FindFloor(sm, out hasFloor, out _, out _);

        /// <summary>
        /// find_floor na arena. Abaixo de tudo há o plano de morte do SM64 (sem collider, para o
        /// jogador não ficar em pé nele): devolve a altura dele com o tipo DEATH_PLANE.
        /// </summary>
        public static float FindFloor(Vector3 sm, out bool hasFloor, out string surface, out Collider collider)
        {
            var arena = ArenaManager.Instance;
            if (arena != null && arena.RaycastFloor(sm, out float y, out collider))
            {
                hasFloor = true;
                surface = arena.SurfaceOf(collider);
                return y;
            }
            collider = null;
            hasFloor = sm.x * sm.x + sm.z * sm.z < DeathPlaneRadius * DeathPlaneRadius;
            surface = hasFloor ? "DEATH_PLANE" : "NONE";
            return hasFloor ? DeathPlaneY : -11000f;
        }

        /// <summary>Chão em que uma chama some e o Bowser volta pulando (lava e plano de morte).</summary>
        public static bool IsLethalSurface(string surface) => surface == "BURNING" || surface == "DEATH_PLANE";

        private void UpdateFloor()
        {
            floorHeight = FindFloor(pos, out bool has, out floorSurface, out floorCollider);
            floorIsDeathPlane = IsLethalSurface(floorSurface);
            if (!has)
            {
                floorHeight = -11000f;
            }
        }

        private static float ApplyDrag(float v, float strength)
        {
            if (v == 0f)
            {
                return 0f;
            }
            float decel = v * v * (strength * 0.0001f);
            if (v > 0f)
            {
                v -= decel;
                return v < 0.001f ? 0f : v;
            }
            v += decel;
            return v > -0.001f ? 0f : v;
        }

        private void MoveStandard()
        {
            float velX = ApplyDrag(forwardVel * Sm64Space.Sins(yaw), drag);
            float velZ = ApplyDrag(forwardVel * Sm64Space.Coss(yaw), drag);

            // cur_obj_move_xz
            hitEdge = false;
            float ix = pos.x + velX, iz = pos.z + velZ;
            float intendedFloor = FindFloor(new Vector3(ix, pos.y, iz), out bool hasIntended);
            float delta = intendedFloor - floorHeight;
            if (hasIntended)
            {
                if (delta < 5f)
                {
                    if (delta < -50f && onGround)
                    {
                        hitEdge = true;
                    }
                    else
                    {
                        pos.x = ix;
                        pos.z = iz;
                    }
                }
                else if (pos.y > intendedFloor)
                {
                    pos.x = ix;
                    pos.z = iz;
                }
            }

            // cur_obj_move_y
            velY += gravity;
            if (velY < -78f)
            {
                velY = -78f;
            }
            pos.y += velY;
            if (pos.y < floorHeight)
            {
                if (!onGround)
                {
                    if (landed)
                    {
                        landed = false;
                        onGround = true;
                    }
                    else
                    {
                        landed = true;
                    }
                }
                pos.y = floorHeight;
                if (velY < 0f)
                {
                    velY *= Bounciness;
                }
            }
            else
            {
                landed = false;
                onGround = false;
            }

            bool negative = forwardVel < 0f;
            forwardVel = Mathf.Sqrt(velX * velX + velZ * velZ) * (negative ? -1f : 1f);
        }

        /// <summary>
        /// Derrotado e caiu da plataforma (o Leon derruba o Bowser em qualquer ponto, e o voo da derrota podia
        /// passar da beira): não "pula de volta para o palco" como um Bowser vivo, o que o fazia voltar a lutar.
        /// Reaparece deitado no centro e a sequência da derrota continua.
        /// </summary>
        private void RescueDeadFromFall()
        {
            if (pos.y >= home.y - 300f && !(landed && floorIsDeathPlane))
            {
                return;
            }
            pos = new Vector3(0f, home.y + 50f, 0f);
            velY = 0f;
            forwardVel = 0f;
            if (subAction < 1)
            {
                subAction = 1;
            }
            Plugin.Log.LogInfo("Defeated Bowser fell off the stage; put back in the center (still defeated).");
        }

        private bool CheckFallenOffStage()
        {
            if (act == BowserAct.JumpOntoStage || act == BowserAct.Held || act == BowserAct.TiltPlatform)
            {
                return false;
            }
            if (pos.y < home.y - 1000f)
            {
                return true;
            }
            return landed && floorIsDeathPlane;
        }

        private void RotateYawToward(int target, int speed)
        {
            int diff = (short)(target - yaw);
            if (diff > speed)
            {
                diff = speed;
            }
            else if (diff < -speed)
            {
                diff = -speed;
            }
            yaw = (yaw + diff) & 0xFFFF;
        }

        private bool AngleMario => mario != null && Sm64Space.AbsAngleDiff(yaw, angleToMario) < 0x2000;

        // ------------------------------------------------------------------
        // Ações
        // ------------------------------------------------------------------

        private void RunAction()
        {
            switch (act)
            {
                case BowserAct.Wait: ActWait(); break;
                case BowserAct.IntroWalk: ActIntroWalk(); break;
                case BowserAct.Default: ActDefault(); break;
                case BowserAct.WalkToMario: ActWalkToMario(); break;
                case BowserAct.BreathFire: ActBreathFire(); break;
                case BowserAct.QuickJump: ActQuickJump(); break;
                case BowserAct.Dance: ActDance(); break;
                case BowserAct.Thrown: ActThrown(); break;
                case BowserAct.HitMine: ActHitMine(); break;
                case BowserAct.JumpOntoStage: ActJumpOntoStage(); break;
                case BowserAct.Dead: ActDead(); break;
                case BowserAct.Teleport: ActTeleport(); break;
                case BowserAct.SpitFireIntoSky: ActSpitFireIntoSky(); break;
                case BowserAct.SpitFireOntoFloor: ActSpitFireOntoFloor(); break;
                case BowserAct.BigJump: ActBigJump(); break;
                case BowserAct.Charge: ActCharge(); break;
                case BowserAct.HitEdge: ActHitEdge(); break;
                case BowserAct.TurnFromEdge: ActTurnFromEdge(); break;
                case BowserAct.TiltPlatform: ActTiltPlatform(); break;
                case BowserAct.LeonStun: ActLeonStun(); break;
            }
        }

        private void ActWait()
        {
            forwardVel = 0f;
            SetAnim("idle");
            // no jogo original a cutscene libera o Bowser; aqui, um instante depois que alguém chega
            if (mario != null && ticksSincePlayersArrived > 45)
            {
                act = BowserAct.IntroWalk;
            }
        }

        private bool LookUpAndWalk()
        {
            SetAnim("look_up_start_walk");
            if (CheckAnimFrame(21))
            {
                forwardVel = 3f;
            }
            return NearAnimEnd();
        }

        private bool SlowGait()
        {
            forwardVel = 3f;
            SetAnim("slow_gait");
            return NearAnimEnd();
        }

        private bool LookDownStopWalk()
        {
            SetAnim("look_down_stop_walk");
            if (CheckAnimFrame(20))
            {
                forwardVel = 0f;
            }
            return NearAnimEnd();
        }

        private void ActIntroWalk()
        {
            if (subAction == 0)
            {
                if (LookUpAndWalk())
                {
                    subAction++;
                }
            }
            else if (subAction == 1)
            {
                if (SlowGait())
                {
                    subAction++;
                }
            }
            else if (LookDownStopWalk())
            {
                act = BowserAct.Default;
            }
        }

        private void ActDefault()
        {
            eyesShut = false;
            SetAnim("idle");
            angleVelYaw = 0;
            forwardVel = 0f;
            velY = 0f;
            if (mario == null)
            {
                return;
            }
            if (stage == BowserStage.FireSea)
            {
                FireSeaActions();
                return;
            }
            if (stage == BowserStage.Sky)
            {
                SkyActions();
                return;
            }
            // bowser_bitdw_actions
            if (!isReacting)
            {
                act = AngleMario ? (distToMario < 1500f ? BowserAct.BreathFire : BowserAct.QuickJump) : BowserAct.WalkToMario;
                isReacting = true;
            }
            else
            {
                isReacting = false;
                act = Random.value < 0.1f ? BowserAct.Dance : BowserAct.WalkToMario;
            }
        }

        private void ActWalkToMario()
        {
            int angleFromMario = Sm64Space.AbsAngleDiff(yaw, angleToMario);
            int turnSpeed = stage == BowserStage.FireSea || health >= 3 ? 0x400 : health == 2 ? 0x300 : 0x200;
            if (mario != null)
            {
                RotateYawToward(angleToMario, turnSpeed);
            }
            if (subAction == 0)
            {
                bowserTimer = 0;
                if (LookUpAndWalk())
                {
                    subAction++;
                }
            }
            else if (subAction == 1)
            {
                if (SlowGait())
                {
                    bowserTimer++;
                    // depois do fogo para o céu ele anda um pouco antes de atacar de novo
                    if (statusFireSky)
                    {
                        if (bowserTimer > 4)
                        {
                            statusFireSky = false;
                        }
                    }
                    else if (angleFromMario < 0x2000)
                    {
                        subAction++;
                    }
                }
            }
            else if (LookDownStopWalk())
            {
                act = BowserAct.Default;
            }
        }

        private void ActBreathFire()
        {
            forwardVel = 0f;
            if (InitAnimAndCheckNearEnd("breath"))
            {
                act = BowserAct.Default;
            }
        }

        private bool SetAnimJump()
        {
            SetAnim("jump_start");
            return CheckAnimFrame(11);
        }

        /// <summary>bowser_land: na Dark World, quem está perto toma dano e quem está longe treme.</summary>
        private bool Land()
        {
            if (!landed)
            {
                return false;
            }
            forwardVel = 0f;
            velY = 0f;
            SetAnim("jump_stop");
            animFrame = 0;
            // só no Dark World o pulo machuca quem está perto; nas outras lutas só treme
            SendEvent(BowserEvent.Land, pos, stage == BowserStage.DarkWorld ? 1 : 0);
            return true;
        }

        private void ActQuickJump()
        {
            if (subAction == 0)
            {
                if (SetAnimJump())
                {
                    velY = 60f;
                    forwardVel = 50f;
                    bowserTimer = 0;
                    subAction++;
                }
            }
            else if (subAction == 1)
            {
                if (Land())
                {
                    subAction++;
                }
            }
            else if (NearAnimEnd())
            {
                act = BowserAct.Default;
            }
        }

        private void ActDance()
        {
            if (InitAnimAndCheckNearEnd("dance"))
            {
                act = BowserAct.Default;
            }
        }

        private void BounceEffects()
        {
            if (landed)
            {
                bowserTimer++;
                if (bowserTimer < 4)
                {
                    SendEvent(BowserEvent.Bounce, pos, 0);
                }
            }
        }

        private void ActThrown()
        {
            if (actTimer < 2)
            {
                bowserTimer = 0;
            }
            if (subAction == 0)
            {
                SetAnim("shaking");
                BounceEffects();
                if (onGround)
                {
                    forwardVel = 0f;
                    subAction++;
                }
            }
            else if (InitAnimAndCheckNearEnd("stand_up"))
            {
                act = BowserAct.Default;
            }
            if (CheckHitMine())
            {
                health--;
                act = health <= 0 ? BowserAct.Dead : BowserAct.HitMine;
            }
        }

        private bool CheckHitMine()
        {
            var arena = ArenaManager.Instance;
            if (arena == null)
            {
                return false;
            }
            BowserMine nearest = null;
            float best = float.MaxValue;
            foreach (var m in arena.Mines)
            {
                if (m.Exploded)
                {
                    continue;
                }
                float d = Vector3.Distance(m.SmPosition, pos);
                if (d < best)
                {
                    best = d;
                    nearest = m;
                }
            }
            if (nearest != null && best < Mathf.Max(100f, ModConfig.MineHitRadius.Value))
            {
                SendEvent(BowserEvent.MineHit, nearest.SmPosition, nearest.Index);
                return true;
            }
            return false;
        }

        private void ActHitMine()
        {
            if (actTimer == 0)
            {
                if (softFlip)
                {
                    // facadas do Leon: vira de costas no lugar, sem voar até a borda
                    softFlip = false;
                    forwardVel = -60f;
                    velY = 70f;
                }
                else
                {
                    forwardVel = -400f;
                    velY = 100f;
                    yaw = (AngleToCenter + 0x8000) & 0xFFFF;
                }
                eyesShut = true;
            }
            if (subAction == 0)
            {
                SetAnim("flip");
                subAction++;
                bowserTimer = 0;
            }
            else if (subAction == 1)
            {
                SetAnim("flip");
                ExtendAnimIfAtEnd();
                BounceEffects();
                if (bowserTimer > 2)
                {
                    SetAnim("stand_up_from_flip");
                    velY = 0f;
                    forwardVel = 0f;
                    subAction++;
                }
            }
            else if (subAction == 2 && NearAnimEnd())
            {
                act = health == 1 ? BowserAct.Dance : BowserAct.Default;
                eyesShut = false;
            }
        }

        private void SetGoalInvisible()
        {
            targetOpacity = 0;
            if (opacity == 0)
            {
                forwardVel = 0f;
                velY = 0f;
                pos.y = home.y - 1000f;
            }
        }

        private void ResetFallenOffStage()
        {
            if (velY < 0f && pos.y < home.y - 300f)
            {
                pos.x = pos.z = 0f;
                pos.y = home.y + 2000f;
                velY = 0f;
                forwardVel = 0f;
            }
        }

        private void ActJumpOntoStage()
        {
            bool onDynamicFloor = OnDynamicFloor;
            statusBigJump = true;
            switch (subAction)
            {
                case 0:
                    // no original ele gira 32 frames enquanto some
                    if (actTimer >= 32)
                    {
                        subAction++;
                    }
                    SetGoalInvisible();
                    break;
                case 1:
                    SetAnim("jump_start");
                    if (CheckAnimFrame(11))
                    {
                        yaw = AngleToCenter;
                        velY = 150f;
                        targetOpacity = 255;
                        bowserTimer = 0;
                        subAction++;
                    }
                    else
                    {
                        SetGoalInvisible();
                    }
                    break;
                case 2:
                    if (pos.y > home.y)
                    {
                        drag = 0f;
                        if (DistToCenter < 2500f && Mathf.Abs(floorHeight - home.y) < 100f)
                        {
                            forwardVel = Mathf.Max(0f, forwardVel - 5f);
                        }
                        else
                        {
                            forwardVel = forwardVel >= 150f ? 150f : forwardVel + 2f;
                        }
                    }
                    if (Land())
                    {
                        drag = DefaultDrag;
                        subAction++;
                        if (!onDynamicFloor)
                        {
                            SpawnShockwave();
                        }
                        else if (stage == BowserStage.Sky)
                        {
                            // caiu num pedaço da borda: pula de novo e o pedaço despenca
                            act = BowserAct.BigJump;
                        }
                        if (stage == BowserStage.FireSea)
                        {
                            act = BowserAct.TiltPlatform;
                        }
                    }
                    ResetFallenOffStage();
                    break;
                case 3:
                    if (NearAnimEnd())
                    {
                        act = BowserAct.Default;
                        statusBigJump = false;
                        ExtendAnimIfAtEnd();
                    }
                    break;
            }
        }

        private void ActDead()
        {
            switch (subAction)
            {
                case 0: // voa para trás derrotado (para o centro)
                {
                    SetAnim("flip_down");
                    // no SM64 ele sempre morre na beira (a bomba) e o voo o leva até o meio; derrubado pelo Leon
                    // pode estar em qualquer lugar: perto do centro voa menos, senão passaria da beira do outro lado
                    float fromCenter = Mathf.Sqrt(pos.x * pos.x + pos.z * pos.z);
                    forwardVel = -200f * Mathf.Clamp(fromCenter / 1500f, 0.2f, 1f);
                    velY = 100f;
                    yaw = (AngleToCenter + 0x8000) & 0xFFFF;
                    bowserTimer = 0;
                    subAction++;
                    break;
                }
                case 1: // quica até parar
                    eyesShut = true;
                    BounceEffects();
                    if (onGround)
                    {
                        forwardVel = 0f;
                        subAction++;
                    }
                    break;
                case 2: // deitado, espera alguém chegar perto olhando para ele (ou 6 s)
                {
                    bool atEnd = InitAnimAndCheckNearEnd("lay_down");
                    bool marioNear = mario != null && distToMario < 700f && Sm64Space.AbsAngleDiff(marioYaw, angleToMario) > 0x6000;
                    ExtendAnimIfAtEnd();
                    if (atEnd && (marioNear || actTimer > 180))
                    {
                        bowserTimer = 0;
                        subAction++;
                    }
                    break;
                }
                case 3: // bowser_dead_default_stage_ending, sem o diálogo
                    if (bowserTimer < 2)
                    {
                        bowserTimer = 2;
                        SendEvent(BowserEvent.Defeated, pos, 0);
                    }
                    else if (DeadTwirlUp())
                    {
                        hidden = true;
                        scaleXZ = scaleY = 0f;
                        forwardVel = velY = 0f;
                        gravity = 0f;
                        SendEvent(BowserEvent.Vanished, pos, 0);
                        subAction++;
                    }
                    break;
            }
        }

        private bool DeadTwirlUp()
        {
            bool done = false;
            if (scaleXZ < 0.8f)
            {
                angleVelYaw += 0x80;
            }
            if (scaleXZ > 0.2f)
            {
                scaleXZ -= 0.02f;
            }
            else
            {
                scaleY -= 0.01f;
                velY = 20f;
                gravity = 0f;
            }
            if (scaleY < 0.5f)
            {
                done = true;
            }
            yaw = (yaw + angleVelYaw) & 0xFFFF;
            if (opacity >= 3)
            {
                opacity -= 2;
            }
            return done;
        }

        // ------------------------------------------------------------------
        // Segurado pela cauda
        // ------------------------------------------------------------------

        private bool HostGrabbable()
        {
            if (hidden || holder >= 0 || opacity < 255)
            {
                return false;
            }
            switch (act)
            {
                case BowserAct.Wait:
                case BowserAct.IntroWalk:
                case BowserAct.Default:
                case BowserAct.WalkToMario:
                case BowserAct.BreathFire:
                case BowserAct.Dance:
                case BowserAct.SpitFireIntoSky:
                case BowserAct.SpitFireOntoFloor:
                case BowserAct.Charge:
                case BowserAct.HitEdge:
                case BowserAct.TurnFromEdge:
                    return true;
                case BowserAct.Thrown:
                    // a âncora da cauda espera 30 frames depois do arremesso
                    return subAction == 1 && actTimer > 30;
                default:
                    return false;
            }
        }

        private void HostGrab(int playerIndex)
        {
            if (!HostGrabbable())
            {
                return;
            }
            holder = playerIndex;
            grabStatus = 0;
            act = prevAct = BowserAct.Held;
            forwardVel = velY = 0f;
            sendNow = true;
        }

        private void HeldUpdate()
        {
            var players = StartOfRound.Instance.allPlayerScripts;
            if (holder < 0 || holder >= players.Length || players[holder].isPlayerDead || !players[holder].isPlayerControlled
                || !Sm64Space.IsInArena(players[holder].transform.position))
            {
                HostDrop();
                return;
            }
            switch (grabStatus)
            {
                case 0:
                    SetAnim("grabbed");
                    grabStatus++;
                    break;
                case 1:
                    if (NearAnimEnd())
                    {
                        SetAnim("shaking");
                        grabStatus++;
                    }
                    break;
            }
            onGround = false;
            landed = false;
        }

        /// <summary>Quem segurava morreu, saiu ou desconectou: o Bowser cai onde está.</summary>
        private void HostDrop()
        {
            holder = -1;
            forwardVel = 0f;
            velY = 0f;
            act = prevAct = BowserAct.Thrown;
            subAction = 0;
            actTimer = 0;
            onGround = false;
            landed = false;
            sendNow = true;
        }

        /// <summary>
        /// Em primeira pessoa, girando a 675 graus/s, é difícil soltar na hora exata: se uma bomba
        /// estiver a poucos graus da direção do arremesso, o Bowser vai nela (AjudaDeMira).
        /// </summary>
        private int AimAssist(int throwYaw)
        {
            float maxDeg = ModConfig.AimAssist.Value;
            var arena = ArenaManager.Instance;
            if (maxDeg <= 0f || arena == null)
            {
                return throwYaw;
            }
            int best = throwYaw;
            int bestDiff = (int)(maxDeg / 360f * 65536f);
            foreach (var m in arena.Mines)
            {
                if (m.Exploded)
                {
                    continue;
                }
                int toMine = Sm64Space.Atan2s(m.SmPosition.z - pos.z, m.SmPosition.x - pos.x);
                int diff = Sm64Space.AbsAngleDiff(toMine, throwYaw);
                if (diff <= bestDiff)
                {
                    bestDiff = diff;
                    best = toMine;
                }
            }
            return best;
        }

        /// <summary>bowser_thrown_dropped_update: a velocidade vem da rotação de quem segurava.</summary>
        private void HostThrow(int fromPlayer, Vector3 playerSm, int playerYaw, int spin)
        {
            if (act != BowserAct.Held || fromPlayer != holder)
            {
                return;
            }
            float swing = spin / 3000f * 70f;
            if (swing < 0f)
            {
                swing = -swing;
            }
            bool power = swing > 90f;
            if (ModConfig.ForgivingThrow.Value)
            {
                // o x2,5 do original vira uma rampa de 70% a 94% do giro
                float frac = Mathf.Abs(spin) / MaxSpin;
                swing *= 1f + 1.5f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.7f, PowerThrowSpin / MaxSpin, frac));
            }
            else if (power)
            {
                swing *= 2.5f;
            }
            // act_holding_bowser: "So long-a Bowser" só quando o arremesso é o forte de verdade
            SendEvent(BowserEvent.Thrown, playerSm, fromPlayer | (power ? 0x100 : 0));
            // cur_obj_get_thrown_or_placed: o Bowser sai um pouco à direita e à frente do Mario
            float s = Sm64Space.Sins(playerYaw), c = Sm64Space.Coss(playerYaw);
            const float ox = -41.684f, oy = 85.859f, oz = 321.577f;
            pos = playerSm + new Vector3(oz * s + ox * c, oy, oz * c - ox * s);
            yaw = AimAssist(playerYaw);
            forwardVel = swing;
            // no SM64 o arremesso é reto; aqui sai num arco proporcional à força (ThrowArc)
            velY = Mathf.Max(0f, ModConfig.ThrowLift.Value) * Mathf.Clamp01(swing / (MaxSpin / 3000f * 70f * 2.5f));
            holder = -1;
            act = BowserAct.Thrown;
            prevAct = BowserAct.Thrown;
            subAction = 0;
            actTimer = 0;
            onGround = false;
            landed = false;
            UpdateFloor();
            sendNow = true;
        }
    }
}

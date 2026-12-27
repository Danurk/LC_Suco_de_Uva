using BowserMod.World;
using UnityEngine;

namespace BowserMod.Boss
{
    /// <summary>
    /// Ações do Bowser in the Fire Sea e do Bowser in the Sky (bowser.inc.c): teleporte,
    /// investida, pulo grande, fogo no chão e para o céu, plataforma que inclina e pedaços que caem.
    /// Roda só no host, como o resto da IA.
    /// </summary>
    internal partial class BowserController
    {
        /// <summary>sBowsertiltPlatformData: (flag, angSpeed, tempo).</summary>
        private static readonly int[,] TiltData =
        {
            { 1, 10, 40 },
            { 0, 0, 74 },
            { -1, -10, 114 },
            { 1, -20, 134 },
            { -1, 20, 154 },
            { 1, 40, 164 },
            { -1, -40, 174 },
            { 1, -80, 179 },
            { -1, 80, 184 },
            { 1, 160, 186 },
            { -1, -160, 186 },
            { 1, 0, 0 },
        };

        private BowserStage stage = BowserStage.DarkWorld;

        // oBowserStatus
        private bool statusBigJump;
        private bool statusFireSky;

        /// <summary>OBJ_MOVE_HIT_EDGE: o passo foi barrado por um precipício.</summary>
        private bool hitEdge;

        private Collider floorCollider;
        private string floorSurface = "DEFAULT";
        private int splitFloorCount;

        // plataforma do Fire Sea (oFaceAnglePitch/Roll e oAngleVelPitch/Roll)
        private int tiltPitch;
        private int tiltRoll;
        private int tiltVelPitch;
        private int tiltVelRoll;

        // pedaços do Sky
        private int fallenMask;
        private bool platformsArmed;
        private int platformArmTimer;

        /// <summary>Semente dos ataques de fogo: o host troca a cada ação e todo cliente gera as mesmas chamas.</summary>
        private int attackSeed;

        private bool OnDynamicFloor => floorCollider != null && ArenaManager.Instance != null
            && (ArenaManager.Instance.IsTiltPlatform(floorCollider) || ArenaManager.Instance.PlatformOf(floorCollider) != null);

        private void ResetStageState()
        {
            statusBigJump = statusFireSky = hitEdge = false;
            tiltPitch = tiltRoll = tiltVelPitch = tiltVelRoll = 0;
            fallenMask = 0;
            platformsArmed = false;
            platformArmTimer = 0;
            attackSeed = Random.Range(1, 0xFFFF);
        }

        /// <summary>Só o que é do ataque em andamento; a arena fica como está (a plataforma para onde estiver).</summary>
        private void ForgetAttack()
        {
            statusBigJump = statusFireSky = hitEdge = false;
            tiltVelPitch = tiltVelRoll = 0;
        }

        /// <summary>bowser_bitfs_actions</summary>
        private void FireSeaActions()
        {
            float rand = Random.value;
            if (!isReacting)
            {
                if (AngleMario)
                {
                    if (distToMario < 1300f)
                    {
                        act = rand < 0.5f ? BowserAct.Teleport : BowserAct.SpitFireOntoFloor;
                    }
                    else
                    {
                        act = BowserAct.Charge;
                        if (500f < DistToCenter && DistToCenter < 1500f && rand < 0.5f)
                        {
                            act = BowserAct.BigJump;
                        }
                    }
                }
                else
                {
                    act = BowserAct.WalkToMario;
                }
                isReacting = true;
            }
            else
            {
                isReacting = false;
                act = BowserAct.WalkToMario;
            }
        }

        /// <summary>bowser_bits_actions + bowser_bits_action_list</summary>
        private void SkyActions()
        {
            if (!isReacting)
            {
                float rand = Random.value;
                if (AngleMario)
                {
                    if (distToMario < 1000f)
                    {
                        act = rand < 0.4f ? BowserAct.SpitFireOntoFloor : rand < 0.8f ? BowserAct.SpitFireIntoSky : BowserAct.BreathFire;
                    }
                    else
                    {
                        act = rand < 0.5f ? BowserAct.BigJump : BowserAct.Charge;
                    }
                }
                else
                {
                    act = BowserAct.WalkToMario;
                }
                isReacting = true;
            }
            else
            {
                isReacting = false;
                act = BowserAct.WalkToMario;
            }
        }

        // ------------------------------------------------------------------
        // Ações
        // ------------------------------------------------------------------

        private void ActTeleport()
        {
            switch (subAction)
            {
                case 0:
                    targetOpacity = 0;
                    bowserTimer = 30;
                    if (opacity == 0)
                    {
                        subAction++;
                        yaw = angleToMario;
                    }
                    break;
                case 1:
                    if (bowserTimer-- > 0)
                    {
                        forwardVel = 100f;
                    }
                    else
                    {
                        subAction = 2;
                        yaw = angleToMario;
                    }
                    if (Sm64Space.AbsAngleDiff(yaw, angleToMario) > 0x4000 && distToMario > 500f)
                    {
                        subAction = 2;
                        yaw = angleToMario;
                    }
                    break;
                case 2:
                    forwardVel = 0f;
                    targetOpacity = 255;
                    if (opacity == 255)
                    {
                        act = BowserAct.Default;
                    }
                    break;
            }
        }

        /// <summary>Chamas para o céu: as chamas em si saem em cada cliente pelo frame da animação.</summary>
        private void ActSpitFireIntoSky()
        {
            SetAnim("breath_up");
            if (NearAnimEnd())
            {
                act = BowserAct.Default;
            }
            statusFireSky = true;
        }

        private void ActSpitFireOntoFloor()
        {
            if (actTimer == 0)
            {
                // com o Mario fraco ele cospe sempre 3 vezes; aqui, sorteia de 1 a 3
                splitFloorCount = Random.Range(1, 4);
            }
            SetAnim("breath_quick");
            if (NearAnimEnd())
            {
                subAction++;
            }
            if (subAction >= splitFloorCount)
            {
                act = BowserAct.Default;
            }
        }

        private void ActBigJump()
        {
            if (subAction == 0)
            {
                if (SetAnimJump())
                {
                    bool fromStage = stage == BowserStage.Sky && statusBigJump;
                    velY = fromStage ? 70f : 80f;
                    bowserTimer = 0;
                    // bowser_short_second_hop
                    if (fromStage && DistToCenter > 1000f)
                    {
                        forwardVel = 60f;
                    }
                    subAction++;
                }
            }
            else if (subAction == 1)
            {
                if (stage == BowserStage.Sky && statusBigJump)
                {
                    ResetFallenOffStage();
                }
                if (Land())
                {
                    statusBigJump = false;
                    forwardVel = 0f;
                    subAction++;
                    SpawnShockwave();
                    if (stage == BowserStage.FireSea)
                    {
                        act = BowserAct.TiltPlatform;
                    }
                }
            }
            else if (NearAnimEnd())
            {
                act = BowserAct.Default;
            }
        }

        /// <summary>bowser_spawn_shockwave: só no Sky.</summary>
        private void SpawnShockwave()
        {
            if (stage == BowserStage.Sky)
            {
                SendEvent(BowserEvent.Shockwave, new Vector3(pos.x, floorHeight, pos.z), 0);
            }
        }

        private void ActCharge()
        {
            if (actTimer == 0)
            {
                forwardVel = 0f;
            }
            switch (subAction)
            {
                case 0:
                    bowserTimer = 0;
                    if (InitAnimAndCheckNearEnd("run_start"))
                    {
                        subAction = 1;
                    }
                    break;
                case 1:
                    forwardVel = 50f;
                    if (InitAnimAndCheckNearEnd("run"))
                    {
                        bowserTimer++;
                        if (bowserTimer >= 6)
                        {
                            subAction = 2;
                        }
                        if (bowserTimer >= 2 && Sm64Space.AbsAngleDiff(angleToMario, yaw) > 0x2000)
                        {
                            subAction = 2;
                        }
                    }
                    if (mario != null)
                    {
                        RotateYawToward(angleToMario, 0x200);
                    }
                    break;
                case 2:
                    // derrapando
                    bowserTimer = 0;
                    SetAnim("run_slip");
                    forwardVel = Mathf.MoveTowards(forwardVel, 0f, 1f);
                    if (forwardVel == 0f)
                    {
                        subAction = 3;
                    }
                    ExtendAnimIfAtEnd();
                    break;
                case 3:
                    forwardVel = 0f;
                    SetAnim("run_stop");
                    if (NearAnimEnd())
                    {
                        if (bowserTimer > (stage == BowserStage.Sky ? 10 : 30))
                        {
                            act = BowserAct.Default;
                        }
                        bowserTimer++;
                    }
                    ExtendAnimIfAtEnd();
                    break;
            }
            if (hitEdge)
            {
                act = BowserAct.HitEdge;
            }
        }

        private void ActHitEdge()
        {
            forwardVel = 0f;
            if (actTimer == 0)
            {
                bowserTimer = 0;
            }
            if (subAction == 0)
            {
                SetAnim("edge_move");
                if (NearAnimEnd())
                {
                    bowserTimer++;
                }
                if (bowserTimer > 0)
                {
                    subAction++;
                }
            }
            else
            {
                SetAnim("edge_stop");
                if (NearAnimEnd())
                {
                    act = BowserAct.TurnFromEdge;
                }
            }
        }

        /// <summary>bowser_turn_on_timer(63, 0x200)</summary>
        private void ActTurnFromEdge()
        {
            if (subAction == 0)
            {
                if (InitAnimAndCheckNearEnd("look_up_start_walk"))
                {
                    subAction++;
                }
            }
            else if (subAction == 1)
            {
                if (InitAnimAndCheckNearEnd("look_down_stop_walk"))
                {
                    subAction++;
                }
            }
            else
            {
                SetAnim("idle");
            }
            forwardVel = 0f;
            yaw = (yaw + 0x200) & 0xFFFF;
            if (actTimer >= 63)
            {
                act = BowserAct.Default;
            }
        }

        /// <summary>bowser_act_tilt_lava_platform</summary>
        private void ActTiltPlatform()
        {
            if (ArenaManager.Instance == null || ArenaManager.Instance.TiltPlatform == null)
            {
                act = BowserAct.Default;
                return;
            }
            bool tilting = false;
            for (int i = 0; TiltData[i, 2] != 0; i++)
            {
                int time = TiltData[i, 2];
                if (actTimer < time)
                {
                    int speed = TiltData[i, 1];
                    speed = TiltData[i, 0] > 0 ? (time - actTimer - 1) * speed : (actTimer - TiltData[i - 1, 2]) * speed;
                    // bowser_tilt_platform: inclina para o lado de onde o Bowser está
                    int angle = (AngleToCenter + 0x8000) & 0xFFFF;
                    tiltVelPitch = (int)(Sm64Space.Coss(angle) * speed);
                    tiltVelRoll = (int)(-Sm64Space.Sins(angle) * speed);
                    tilting = true;
                    break;
                }
            }
            if (!tilting)
            {
                act = BowserAct.Default;
                tiltVelPitch = tiltVelRoll = 0;
                tiltPitch = tiltRoll = 0;
            }
            ExtendAnimIfAtEnd();
        }

        /// <summary>cur_obj_rotate_face_angle_using_vel da plataforma, todo frame.</summary>
        private void TickTiltPlatform()
        {
            if (stage != BowserStage.FireSea)
            {
                return;
            }
            tiltPitch = (short)(tiltPitch + tiltVelPitch);
            tiltRoll = (short)(tiltRoll + tiltVelRoll);
        }

        /// <summary>falling_bowser_plat_act_check, para os 10 pedaços.</summary>
        private void TickFallingPlatforms()
        {
            var arena = ArenaManager.Instance;
            if (stage != BowserStage.Sky || arena == null)
            {
                return;
            }
            // pulando de um pedaço depois de voltar para a arena: o pedaço cai
            var under = arena.PlatformOf(floorCollider);
            if (under != null && act == BowserAct.BigJump && statusBigJump && !StaysUp(under.Index))
            {
                HostDropPlatform(under.Index);
            }
            // com 1 de vida, dançando ou nas mãos do jogador, tudo em volta do miolo cai em sequência
            if (health == 1 && (act == BowserAct.Dance || act == BowserAct.Held))
            {
                platformsArmed = true;
            }
            if (!platformsArmed)
            {
                return;
            }
            platformArmTimer++;
            foreach (var p in arena.SkyPlatforms)
            {
                if (20 * (p.Index - 1) < platformArmTimer && !StaysUp(p.Index))
                {
                    HostDropPlatform(p.Index);
                }
            }
        }

        /// <summary>
        /// SkyFinalCollapse: os pedaços vêm em pares (2-3, 4-5, 6-7, 8-9, 10-1), cada par chegando
        /// perto de uma bomba. No modo Half os pares ficam com o pedaço de número par, que nunca cai.
        /// </summary>
        private static bool StaysUp(int index)
        {
            switch (ModConfig.SkyFinalCollapse.Value)
            {
                case SkyCollapse.None: return true;
                case SkyCollapse.Half: return index % 2 == 0;
                default: return false;
            }
        }

        private void HostDropPlatform(int index)
        {
            int bit = 1 << (index - 1);
            if ((fallenMask & bit) != 0)
            {
                return;
            }
            fallenMask |= bit;
            SendEvent(BowserEvent.PlatformFall, pos, index);
            sendNow = true;
        }
    }
}

using System.Collections.Generic;
using BowserMod.World;
using GameNetcodeStuff;
using UnityEngine;
using UnityEngine.InputSystem;

namespace BowserMod.Mario
{
    /// <summary>
    /// O jogador local virado Mario. O libsm64 manda no movimento: a cada tick (30 Hz) recebe o
    /// teclado e a direção da câmera e devolve a posição e a malha. O PlayerControllerB do jogo
    /// continua existindo (rede, monstros, itens, scan), com o movimento dele desligado e a posição
    /// copiada do Mario (Patches: antes e depois de PlayerControllerB.Update).
    /// </summary>
    internal class MarioPlayer : MonoBehaviour
    {
        public static MarioPlayer Local { get; private set; }

        private const float TickTime = 1f / 30f;
        private const ushort FullHealth = 0x880;

        public PlayerControllerB Player { get; private set; }
        public MarioCamera Camera { get; private set; }

        /// <summary>O boné que transformou este jogador (null = tecla de teste); sai da cabeça no End.</summary>
        public Items.MarioCapItem WornCap;

        private int marioId = -1;
        private MarioRenderer view;
        private MarioAudio sound;
        private MarioLadder ladder;
        private MarioCarry carry;
        private LibSm64.MarioState state;
        private float accumulator;
        private int lastHealth = FullHealth;
        private Vector3 prevPos;
        // empurrões do jogo no jogador (língua do Kidnapper Fox, sucção do cano...): o jogo os soma em
        // externalForces e aplica no CharacterController, que o Mario não usa; vão para o Mario no próximo tick
        private Vector3 pendingPush;

        // medidor de energia: golpes do Lethal viram fatias; ele só passa o dano adiante quando zera
        private const uint ActFlagInvulnerable = 0x00020000;
        /// <summary>Depois de levar um golpe, piscando e sem levar outro, como no SM64.</summary>
        private const float HitInvulnerability = 2f;
        /// <summary>Cada ciclo do pisca: 2,5 por segundo, abaixo do limite de clarões (e só no boneco).</summary>
        private const float BlinkPeriod = 0.4f;
        private const float GrabInvulnerability = 2f;
        /// <summary>Acertou um monstro: não leva o troco dele no mesmo instante, por estar colado nele.</summary>
        private const float HitShieldSeconds = 0.6f;
        private const uint ActThrownBackward = 0x010208BE;
        // monstro que tentou agarrar (o golpe vira um arremesso para trás); só durante o DamagePlayer
        private Vector3? throwFrom;
        private const float ShipHealSeconds = 2f;
        private PowerMeter meter;
        private float invulnerableUntil;
        private float blinkUntil;
        private float nextShipHeal;
        private int recentLoss;
        private float recentLossTime;
        private bool emptied;

        // hitbox do jogador do jogo (o que torretas e monstros acertam) acompanha a altura do Mario
        private float originalHeight;
        private Vector3 originalCenter;

        // buffer de pulo: A apertado pouco antes de aterrissar ou de bater na parede vale na hora certa
        private const int JumpBufferTicks = 5;
        private const uint ActFlagAir = 0x00000800;
        private const uint ActAirHitWall = 0x000008A7;
        private const uint ActLongJump = 0x03000888;
        private const uint ActLongJumpLand = 0x00000479;
        private bool prevJumpKey;
        private bool lastSentA;
        private int jumpBuffer;
        private float lastNoise;
        private bool ending;
        private readonly List<Vector3> centers = new List<Vector3>(1);
        private readonly List<Renderer> hidden = new List<Renderer>();

        public static bool IsLocalMario(PlayerControllerB p) => Local != null && Local.Player == p && !Local.ending;

        // ------------------------------------------------------------------
        // Bowser pela cauda (BowserController): ações do SM64, giro vindo do A/D
        // ------------------------------------------------------------------

        private const uint ActPunching = 0x00800380;
        private const uint ActMovePunching = 0x00800457;
        private const uint ActDive = 0x0188088A;
        private const uint ActDiveSlide = 0x00880456;
        private const uint ActReleasingBowser = 0x00000392;
        private readonly float[] bowserBuf = new float[3];
        private bool bowserFlush;
        private bool bowserInteractArmed;

        /// <summary>O Mario está com o Bowser nas mãos (ACT_PICKING_UP_BOWSER / ACT_HOLDING_BOWSER).</summary>
        public bool HoldingBowser { get; private set; }

        /// <summary>No chão (nem no ar, nem nadando), para as regras do jogo que pedem o jogador no chão.</summary>
        public bool OnGround => (state.action & ActFlagAir) == 0 && (state.action & 0x1C0) != 0x0C0;

        /// <summary>Velocidade do giro (ângulo do SM64 por frame) que o BowserController manda a cada frame.</summary>
        public int BowserSpin;

        /// <summary>Onde fica a origem do Bowser nas mãos do Mario (HOLP do SM64), no mundo.</summary>
        public Vector3 BowserHandWorld { get; private set; }

        /// <summary>Como o Mario soltou: 0 = ainda não, 1 = largou (parado, golpe...), 2 = arremessou (B).</summary>
        public int BowserRelease;

        /// <summary>Para onde o Mario olha (ângulo do SM64; a arena usa a mesma convenção, com X espelhado nas duas).</summary>
        public int FaceYawSm => (int)Mathf.Round(state.faceAngle / Mathf.PI * 32768f) & 0xFFFF;

        /// <summary>Soco, soco andando ou mergulho: as ações em que o SM64 deixa agarrar (able_to_grab_object).</summary>
        public bool CanGrabNow => !HoldingBowser && !ladder.Active && Player.currentlyHeldObjectServer == null
            && (state.action == ActPunching || state.action == ActMovePunching || state.action == ActDive || state.action == ActDiveSlide);

        public void GrabBowser(int bowserYawSm)
        {
            LibSm64.sm64_mario_bowser_grab(marioId, (short)bowserYawSm / 32768f * Mathf.PI);
            HoldingBowser = true;
            bowserFlush = false;
            bowserInteractArmed = false;
            BowserRelease = 0;
            BowserSpin = 0;
            BowserHandWorld = WorldPosition + Quaternion.Euler(0f, -bowserYawSm / 65536f * 360f, 0f) * Vector3.forward * 3.4f;
        }

        /// <summary>O host tirou o Bowser (outra regra): o Mario faz a animação de soltar sem avisar de novo.</summary>
        public void DropBowser()
        {
            if (!HoldingBowser)
            {
                return;
            }
            LibSm64.sm64_set_mario_action(marioId, ActReleasingBowser);
            HoldingBowser = false;
            bowserFlush = true;
            BowserRelease = 0;
        }

        private void BowserAfterTick()
        {
            if (!HoldingBowser && !bowserFlush)
            {
                return;
            }
            int held = LibSm64.sm64_mario_bowser_state(marioId, bowserBuf, out int release);
            if (bowserFlush)
            {
                bowserFlush = held != 0;
                return;
            }
            BowserHandWorld = MarioRuntime.ToWorld(bowserBuf[0], bowserBuf[1], bowserBuf[2]);
            if (held == 0)
            {
                HoldingBowser = false;
                BowserRelease = release == 2 ? 2 : 1;
            }
        }

        public int MarioId => marioId;

        public Vector3 WorldPosition => MarioRuntime.ToWorld(state.posX, state.posY, state.posZ);

        /// <summary>Fatias do medidor de energia (0-8).</summary>
        public int Wedges => Mathf.Clamp(state.health >> 8, 0, 8);

        /// <summary>Vira Mario. Devolve false (com aviso na tela) se o libsm64 ou a ROM não estiverem prontos.</summary>
        public static bool Begin(PlayerControllerB player)
        {
            if (Local != null || player == null || player.isPlayerDead)
            {
                return false;
            }
            if (player.inVehicleAnimation)
            {
                // o Mario não anda de Cruiser (o banco prende o jogador e o SM64 brigaria pela posição)
                World.Hints.Note("Get out of the Cruiser first");
                return false;
            }
            if (!MarioRuntime.Init())
            {
                HUDManager.Instance.DisplayTip("Mario cap", MarioRuntime.Error ?? "libsm64 is not available.", isWarning: true); // a broken installation, not a hint
                return false;
            }
            var go = new GameObject("BowserMod.MarioPlayer");
            var m = go.AddComponent<MarioPlayer>();
            m.Player = player;
            if (!m.Spawn())
            {
                Destroy(go);
                World.Hints.Note("No floor to stand on");
                return false;
            }
            Local = m;
            return true;
        }

        /// <summary>Longe disso da âncora, recentra (as coordenadas do SM64 ficam pequenas).</summary>
        private const float RecenterDistance = 60f;

        private bool Spawn()
        {
            var start = Player.transform.position + Vector3.up * 0.05f;
            MarioRuntime.Anchor = Player.transform.position;
            centers.Clear();
            centers.Add(start);
            MarioSurfaces.logNextLoad = true;
            MarioSurfaces.Update(centers, force: true);
            var p = MarioRuntime.ToSm64(start);
            marioId = LibSm64.sm64_mario_create(p.x, p.y, p.z);
            if (marioId < 0)
            {
                MarioSurfaces.Reset();
                return false;
            }
            LibSm64.sm64_set_mario_faceangle(marioId, -Player.transform.eulerAngles.y * Mathf.Deg2Rad);
            view = new MarioRenderer("BowserMod.Mario", 0);
            Camera = MarioCamera.Create(Player);
            sound = MarioAudio.Create(transform);
            MarioRuntime.SoundPlayed += OnSound;
            HideBody(true);
            originalHeight = Player.thisController.height;
            originalCenter = Player.thisController.center;
            state.posX = p.x;
            state.posY = p.y;
            state.posZ = p.z;
            prevPos = WorldPosition;
            lastHealth = FullHealth;
            state.health = (short)FullHealth;
            meter = gameObject.AddComponent<PowerMeter>();
            ladder = new MarioLadder(this);
            carry = new MarioCarry(this);
            Plugin.Log.LogInfo("Local player is now Mario.");
            return true;
        }

        /// <summary>Morte instantânea ou dano que zerou o medidor: volta a ser funcionário e o boné some.</summary>
        public void EndByDamage()
        {
            emptied = true;
            End();
        }

        /// <summary>Volta a ser funcionário (dano, morte, fim da rodada ou tecla de teste).</summary>
        /// <param name="capToInventory">tecla de tirar: o boné volta para o inventário (cai só sem espaço).</param>
        public void End(bool capToInventory = false)
        {
            if (ending)
            {
                return;
            }
            ending = true;
            ladder?.Cancel();
            MarioHands.Clear(Player);
            MarioNet.SendOff(Player);
            if (WornCap != null)
            {
                // perdeu a transformação por dano: o boné some; tirado com a tecla de tirar: volta para o inventário
                // com o medidor que tinha; outros fins (rodada acabou, F6...): cai perto
                Items.MarioCapItem.SendTakeOff(WornCap, Player, WorldPosition, emptied ? 0 : Wedges, destroy: emptied, toInventory: capToInventory);
                WornCap = null;
            }
            MarioRuntime.SoundPlayed -= OnSound;
            if (marioId >= 0)
            {
                LibSm64.sm64_mario_delete(marioId);
                marioId = -1;
            }
            MarioSurfaces.Reset();
            MarioCombat.Reset();
            MarioLandmines.Reset();
            MarioHazards.Reset();
            view?.Destroy();
            Camera?.Restore();
            HideBody(false);
            if (Player != null && originalHeight > 0f)
            {
                Player.thisController.height = originalHeight;
                Player.thisController.center = originalCenter;
            }
            if (Player != null)
            {
                Player.disableMoveInput = false;
            }
            if (Local == this)
            {
                Local = null;
            }
            Destroy(gameObject);
            Plugin.Log.LogInfo("Local player is no longer Mario.");
        }

        private void HideBody(bool hide)
        {
            if (hide)
            {
                hidden.Clear();
                foreach (var r in new Renderer[] { Player.thisPlayerModel, Player.thisPlayerModelLOD1, Player.thisPlayerModelLOD2, Player.thisPlayerModelArms })
                {
                    if (r != null && r.enabled)
                    {
                        r.enabled = false;
                        hidden.Add(r);
                    }
                }
                return;
            }
            foreach (var r in hidden)
            {
                if (r != null)
                {
                    r.enabled = true;
                }
            }
            hidden.Clear();
        }

        // ------------------------------------------------------------------
        // Loop
        // ------------------------------------------------------------------

        private void Update()
        {
            if (Player == null || Player.isPlayerDead || !Player.isPlayerControlled)
            {
                emptied = Player != null && Player.isPlayerDead;
                End();
                return;
            }
            if (Items.WornItem.Gone(WornCap))
            {
                End();
                return;
            }
            if (Items.TakeOffHold.Poll(Player, canTakeOff: WornCap != null))
            {
                End(capToInventory: true);
                return;
            }
            accumulator += Time.deltaTime;
            int guard = 0;
            while (accumulator >= TickTime && guard++ < 4)
            {
                accumulator -= TickTime;
                Tick();
                if (ending)
                {
                    return;
                }
            }
            if (guard >= 4)
            {
                accumulator = 0f;
            }
        }

        private void Tick()
        {
            if ((WorldPosition - MarioRuntime.Anchor).sqrMagnitude > RecenterDistance * RecenterDistance)
            {
                Recenter(WorldPosition);
            }
            centers.Clear();
            centers.Add(WorldPosition);
            MarioSurfaces.Update(centers);
            var input = ReadInput();
            if (ladder.Active)
            {
                ladder.BeforeTick(ref input, state.forwardVelocity);
            }
            else
            {
                MarioHazards.Hinder(Player, marioId, ref input, state.action, state.forwardVelocity);
            }
            prevPos = WorldPosition;
            ApplyPush();
            if (HoldingBowser)
            {
                LibSm64.sm64_mario_bowser_spin(marioId, BowserSpin);
            }
            LibSm64.sm64_mario_tick(marioId, ref input, ref state, ref view.Buffers);
            BowserAfterTick();
            ladder.AfterTick(state.action);
            carry.AfterTick(state.action, state.faceAngle, ladder.Active);
            view.OnTick(WorldPosition);
            MarioNet.SendPose(Player, marioId);
            MarioCombat.Tick(marioId, Player, WorldPosition, state.action, state.faceAngle);
            MarioLandmines.Tick(Player, WorldPosition);
            MarioHazards.Tick(Player, marioId, WorldPosition, view.TopY - WorldPosition.y, state.action, -FaceYawSm / 65536f * 360f);
            sound.Tick();
            FitHitbox();
            CheckHealth();
            if (ending)
            {
                return;
            }
            HealInShip();
            meter.Wedges = Wedges;
        }

        private void LateUpdate()
        {
            if (ending || view == null)
            {
                return;
            }
            float alpha = Mathf.Clamp01(accumulator / TickTime);
            view.Interpolate(alpha);
            view.SetVisible(Time.time >= blinkUntil || Mathf.Repeat(Time.time, BlinkPeriod) < BlinkPeriod * 0.6f);
            // o Mario tem ~1,85 m; a câmera mira um pouco acima da cintura
            // afundando na areia movediça (o jogo conta em sinkingValue, 1 = sufocou): o Mario e a câmera descem
            float sink = Mathf.Clamp01(Player.sinkingValue) * 1.5f;
            view.Root.transform.position = Vector3.down * sink;
            Camera.Follow(Vector3.Lerp(prevPos, WorldPosition, alpha) + Vector3.up * (0.9f - sink));
        }

        private LibSm64.MarioInputs ReadInput()
        {
            var input = new LibSm64.MarioInputs();
            var actions = IngamePlayerSettings.Instance != null && IngamePlayerSettings.Instance.playerInput != null
                ? IngamePlayerSettings.Instance.playerInput.actions : null;
            var fwd = Camera.transform.forward;
            var look = new Vector2(-fwd.x, fwd.z);
            if (look.sqrMagnitude < 0.0001f)
            {
                look = new Vector2(0f, 1f);
            }
            look.Normalize();
            input.camLookX = look.x;
            input.camLookZ = look.y;
            bool blocked = Player.isTypingChat || Player.inTerminalMenu || Player.quickMenuManager.isMenuOpen;
            if (actions == null || blocked)
            {
                return input;
            }
            var move = actions.FindAction("Move")?.ReadValue<Vector2>() ?? Vector2.zero;
            // segurando Shift o Mario anda devagar (no teclado o analógico seria sempre "no máximo")
            var sprint = actions.FindAction("Sprint");
            float k = sprint != null && sprint.IsPressed() ? 0.45f : 1f;
            input.stickX = Mathf.Clamp(move.x, -1f, 1f) * k;
            input.stickY = -Mathf.Clamp(move.y, -1f, 1f) * k;
            input.buttonZ = (byte)(actions.FindAction("Crouch")?.IsPressed() == true ? 1 : 0);
            input.buttonA = (byte)(BufferedJump(actions.FindAction("Jump")?.IsPressed() == true, input.buttonZ != 0) ? 1 : 0);
            // B no botão esquerdo: de mãos vazias soco, chute, mergulho; com scrap sem uso próprio, arremessa
            bool emptyHands = Player.currentlyHeldObjectServer == null;
            input.buttonB = (byte)((emptyHands || carry.WantsB) && actions.FindAction("ActivateItem")?.IsPressed() == true ? 1 : 0);
            // segurando o Bowser, [E] também solta (como o funcionário faz)
            // (só depois de soltar a tecla uma vez: o [E] que agarrou a cauda não pode soltar na hora)
            bool interact = actions.FindAction("Interact")?.IsPressed() == true;
            if (!interact)
            {
                bowserInteractArmed = true;
            }
            if (HoldingBowser && interact && bowserInteractArmed)
            {
                input.buttonB = 1;
            }
            return input;
        }

        /// <summary>
        /// O SM64 lê o A pela borda (o frame em que foi apertado). Apertado no ar pouco antes de aterrissar
        /// ou de bater na parede, o aperto se perderia; aqui ele é guardado por alguns ticks e entregue
        /// (soltando um tick antes, se a tecla ainda estiver segurada) quando a janela abre.
        /// </summary>
        private bool BufferedJump(bool key, bool crouch)
        {
            bool edge = key && !prevJumpKey;
            prevJumpKey = key;
            // BLJ facilitado: no pulo longo para trás, Z + pulo segurados viram um aperto novo a cada aterrissagem
            // (no SM64 seria apertar A muito rápido, no quadro exato em que ele encosta no degrau)
            if (key && crouch && ModConfig.MarioEasyBlj.Value && state.forwardVelocity < 0f
                && (state.action == ActLongJump || state.action == ActLongJumpLand))
            {
                bool again = state.action == ActLongJumpLand && !lastSentA;
                jumpBuffer = 0;
                lastSentA = again;
                return again;
            }
            bool airborne = (state.action & ActFlagAir) != 0 && state.action != ActAirHitWall;
            if (edge && airborne)
            {
                jumpBuffer = JumpBufferTicks;
            }
            bool send = key;
            if (jumpBuffer > 0)
            {
                jumpBuffer--;
                if (!airborne)
                {
                    // a janela abriu: o aperto guardado vira uma borda nova
                    if (lastSentA)
                    {
                        send = false;
                        jumpBuffer = Mathf.Max(jumpBuffer, 1);
                    }
                    else
                    {
                        send = true;
                        jumpBuffer = 0;
                    }
                }
            }
            lastSentA = send;
            return send;
        }

        /// <summary>O CharacterController (a hitbox do jogo) com a altura do Mario: agachado, ele fica baixo.</summary>
        private void FitHitbox()
        {
            var cc = Player.thisController;
            float bottom = originalCenter.y - originalHeight / 2f;
            float h = Mathf.Clamp(view.TopY - WorldPosition.y + 0.05f, cc.radius * 2f + 0.01f, originalHeight);
            if (Mathf.Abs(cc.height - h) > 0.02f)
            {
                cc.height = h;
                cc.center = new Vector3(originalCenter.x, bottom + h / 2f, originalCenter.z);
            }
        }

        /// <summary>Começa com o medidor que o boné guardou (0-8 fatias).</summary>
        public void SetWedges(int wedges)
        {
            wedges = Mathf.Clamp(wedges, 1, 8);
            ushort health = (ushort)((wedges << 8) | 0x80);
            LibSm64.sm64_set_mario_health(marioId, health);
            state.health = (short)health;
            lastHealth = health;
            if (meter != null)
            {
                meter.Wedges = wedges;
            }
        }

        /// <summary>
        /// Dano do Lethal no Mario (prefixo de DamagePlayer). true = o Mario absorveu: perde fatias e
        /// quica para trás como no SM64, sem tocar na vida do jogador. false = esse golpe zeraria o
        /// medidor: o jogo aplica o dano normalmente e o boné cai.
        /// </summary>
        public bool AbsorbDamage(int damage, Vector3 force)
        {
            if (ending || marioId < 0)
            {
                return false;
            }
            // piscando depois de um golpe, ou no meio do quique: ignora, como no SM64
            if (damage <= 0 || Time.time < invulnerableUntil || state.invincTimer > 0 || (state.action & ActFlagInvulnerable) != 0)
            {
                return true;
            }
            int perWedge = Mathf.Max(1, ModConfig.MarioDamagePerWedge.Value);
            // tiro de espingarda (100) e afins não zeram um medidor cheio de uma vez
            int wedges = Mathf.Clamp(Mathf.CeilToInt(damage / (float)perWedge), 1, Mathf.Clamp(ModConfig.MarioMaxWedgesPerHit.Value, 1, 8));
            if (wedges >= Wedges)
            {
                Plugin.Log.LogInfo($"Mario's power meter ran out ({damage} damage); the cap is lost.");
                emptied = true;
                return false;
            }
            invulnerableUntil = blinkUntil = Time.time + HitInvulnerability;
            Plugin.Log.LogInfo($"Mario took a hit: {damage} damage = {wedges} wedge(s), {Wedges - wedges} left.");
            // golpe na escada: solta e quica como numa barra do SM64
            ladder.Cancel();
            var source = throwFrom ?? DamageSource(force);
            var src = MarioRuntime.ToSm64(source);
            LibSm64.sm64_mario_take_damage(marioId, (uint)wedges, 0, src.x, src.y, src.z);
            if (throwFrom.HasValue)
            {
                ThrowBack(source);
                invulnerableUntil = blinkUntil = Time.time + GrabInvulnerability;
            }
            return true;
        }

        public void GrantHitShield()
        {
            invulnerableUntil = Mathf.Max(invulnerableUntil, Time.time + HitShieldSeconds);
        }

        /// <summary>
        /// Um monstro tentou agarrar ou abocanhar o Mario (o gigante, o cachorro): em vez de morrer, leva um golpe que
        /// tira fatias e é arremessado para trás. Se o golpe zerar o medidor, o funcionário leva o dano (sem morrer na hora).
        /// </summary>
        public void GrabbedBy(EnemyAI enemy, int damage, CauseOfDeath cause)
        {
            if (ending || marioId < 0 || enemy == null)
            {
                return;
            }
            var away = WorldPosition - enemy.transform.position;
            away.y = 0f;
            Plugin.Log.LogInfo($"{enemy.enemyType.enemyName} tried to grab Mario.");
            throwFrom = enemy.transform.position;
            try
            {
                Player.DamagePlayer(Mathf.Max(1, damage), hasDamageSFX: true, callRPC: true,
                    cause, 0, fallDamage: false, away.sqrMagnitude > 0.0001f ? away.normalized : -Player.transform.forward);
            }
            finally
            {
                throwFrom = null;
            }
        }

        /// <summary>Arremessado de costas como pelo Chuckya do SM64 ("Waaaooow!"), caindo sentado.</summary>
        private void ThrowBack(Vector3 from)
        {
            var to = from - WorldPosition;
            to.y = 0f;
            float yaw = to.sqrMagnitude > 0.0001f ? Quaternion.LookRotation(to).eulerAngles.y : Player.transform.eulerAngles.y;
            LibSm64.sm64_set_mario_faceangle(marioId, -yaw * Mathf.Deg2Rad);
            LibSm64.sm64_set_mario_action(marioId, ActThrownBackward);
            LibSm64.sm64_set_mario_velocity(marioId, 0f, 40f, 0f);
            LibSm64.sm64_set_mario_forward_velocity(marioId, -32f);
        }

        /// <summary>De onde veio o golpe (o SM64 decide o quique para frente ou para trás por isso).</summary>
        private Vector3 DamageSource(Vector3 force)
        {
            var pos = WorldPosition;
            var enemies = RoundManager.Instance != null ? RoundManager.Instance.SpawnedEnemies : null;
            EnemyAI nearest = null;
            float best = 6f * 6f;
            if (enemies != null)
            {
                foreach (var e in enemies)
                {
                    if (e == null || e.isEnemyDead)
                    {
                        continue;
                    }
                    float d = (e.transform.position - pos).sqrMagnitude;
                    if (d < best)
                    {
                        best = d;
                        nearest = e;
                    }
                }
            }
            if (nearest != null)
            {
                return nearest.transform.position;
            }
            var flat = new Vector3(force.x, 0f, force.z);
            return flat.sqrMagnitude > 0.0001f ? pos - flat.normalized : pos + Player.transform.forward;
        }

        /// <summary>
        /// Quedas tiram fatias do medidor (o SM64 cuida disso sozinho). Se ele zerar, o boné cai e o
        /// jogador leva o dano da queda no Lethal. (Golpes do Lethal que zerariam nem chegam aqui.)
        /// </summary>
        private void CheckHealth()
        {
            int lost = (lastHealth >> 8) - (state.health >> 8);
            lastHealth = state.health;
            if (Time.time - recentLossTime > 2f)
            {
                recentLoss = 0;
            }
            if (lost > 0)
            {
                recentLoss += lost;
                recentLossTime = Time.time;
                Plugin.Log.LogInfo($"Mario's power meter: {Mathf.Max(0, state.health >> 8)} wedge(s).");
            }
            if (state.health >= 0x100)
            {
                return;
            }
            // no SM64 uma queda tira no máximo 3 fatias; mais que isso é o Mario caindo no vazio
            int damage = Mathf.Clamp(recentLoss, 1, 3) * Mathf.Max(0, ModConfig.MarioDamagePerWedge.Value);
            emptied = true;
            var p = Player;
            End();
            if (damage > 0)
            {
                p.DamagePlayer(damage, hasDamageSFX: true, callRPC: true, CauseOfDeath.Gravity, 0, fallDamage: true);
            }
        }

        /// <summary>Dentro da nave o medidor enche aos poucos (no SM64 seriam as moedas).</summary>
        private void HealInShip()
        {
            if (!Player.isInHangarShipRoom || Wedges >= 8 || Time.time < invulnerableUntil + 1f || Time.time < nextShipHeal)
            {
                return;
            }
            nextShipHeal = Time.time + ShipHealSeconds;
            LibSm64.sm64_mario_heal(marioId, 4); // 4 = uma fatia
        }

        /// <summary>A voz do Mario ("Yahoo!", "Wahoo!") é ouvida pelos monstros.</summary>
        private void OnSound(uint bits)
        {
            const uint VoiceBank = 2;
            if ((bits >> 28) != VoiceBank || Time.time - lastNoise < 0.4f || RoundManager.Instance == null || Player == null)
            {
                return;
            }
            lastNoise = Time.time;
            bool inShip = Player.isInHangarShipRoom && StartOfRound.Instance.hangarDoorsClosed;
            RoundManager.Instance.PlayAudibleNoise(Player.transform.position, 18f, 0.8f, 0, inShip, 0);
        }

        // ------------------------------------------------------------------
        // Integração com o PlayerControllerB (chamado pelos patches)
        // ------------------------------------------------------------------

        /// <summary>Antes do Update do jogador: sem movimento próprio e sem queda (o Mario cuida disso).</summary>
        public void BeforePlayerUpdate()
        {
            // o que os inimigos somaram desde o último Update do jogador (o jogo zera no Update)
            var force = Player.externalForces + Player.externalForceAutoFade;
            if (force.sqrMagnitude > 0.01f)
            {
                pendingPush += force * Time.deltaTime;
            }
            Player.disableMoveInput = true;
            Player.fallValue = 0f;
            Player.fallValueUncapped = 0f;
            Player.takingFallDamage = false;
        }

        /// <summary>Depois do Update do jogador: o jogador fica onde o Mario está.</summary>
        public void AfterPlayerUpdate()
        {
            if (marioId < 0)
            {
                return;
            }
            // como o TeleportPlayer do jogo: com o CharacterController ligado a posição nova seria ignorada
            bool cc = Player.thisController.enabled;
            Player.thisController.enabled = false;
            Player.transform.position = WorldPosition;
            Player.thisController.enabled = cc;
        }

        /// <summary>
        /// Leva o Mario pelo empurrão acumulado, parando antes de paredes (o SM64 acerta o chão no tick). Para
        /// cima só o que o jogo der (a língua não levanta).
        /// </summary>
        private void ApplyPush()
        {
            var push = pendingPush;
            pendingPush = Vector3.zero;
            if (push.sqrMagnitude < 0.000001f)
            {
                return;
            }
            var from = WorldPosition + Vector3.up * 0.6f;
            float dist = push.magnitude;
            var dir = push / dist;
            int mask = StartOfRound.Instance != null ? StartOfRound.Instance.collidersAndRoomMaskAndDefault : ~0;
            if (Physics.SphereCast(from, 0.3f, dir, out var hit, dist, mask, QueryTriggerInteraction.Ignore))
            {
                dist = Mathf.Max(0f, hit.distance - 0.05f);
            }
            if (dist <= 0f)
            {
                return;
            }
            var to = MarioRuntime.ToSm64(WorldPosition + dir * dist);
            LibSm64.sm64_set_mario_position(marioId, to.x, to.y, to.z);
            state.posX = to.x;
            state.posY = to.y;
            state.posZ = to.z;
        }

        /// <summary>Muda a âncora sem mexer no Mario no mundo (mesma posição, coordenadas novas).</summary>
        private void Recenter(Vector3 world)
        {
            var keep = WorldPosition;
            MarioRuntime.Anchor = world;
            centers.Clear();
            centers.Add(keep);
            MarioSurfaces.Update(centers, force: true);
            var p = MarioRuntime.ToSm64(keep);
            LibSm64.sm64_set_mario_position(marioId, p.x, p.y, p.z);
            state.posX = p.x;
            state.posY = p.y;
            state.posZ = p.z;
        }

        /// <summary>
        /// O jogo teleportou o jogador (porta da instalação, cano, teleportador): o Mario vai junto.
        /// Vem do patch em PlayerControllerB.TeleportPlayer (medir a distância confundia com o empurrão
        /// do CharacterController, por exemplo em cima de um corrimão).
        /// </summary>
        public void OnGameTeleport(Vector3 world)
        {
            if (marioId >= 0 && !ending)
            {
                ladder.Cancel();
                TeleportTo(world);
            }
        }

        /// <summary>[G] com um item nas mãos: põe no chão como no SM64.</summary>
        public void PlaceDownPressed()
        {
            if (marioId >= 0 && !ending)
            {
                carry.PlaceDown(state.action, state.faceAngle);
            }
        }

        /// <summary>Tentou pegar outro item com as mãos cheias.</summary>
        public void HandsFull() => carry?.HandsFullTip();

        /// <summary>[E] numa escada do jogo (patch em InteractTrigger.Interact).</summary>
        public void UseLadder(InteractTrigger trigger)
        {
            if (marioId >= 0 && !ending)
            {
                ladder.Use(trigger);
            }
        }

        /// <summary>Coloca o Mario num ponto do mundo sem recarregar a colisão (fim da subida na borda).</summary>
        public void PlaceAt(Vector3 world)
        {
            var p = MarioRuntime.ToSm64(world);
            LibSm64.sm64_set_mario_position(marioId, p.x, p.y, p.z);
            state.posX = p.x;
            state.posY = p.y;
            state.posZ = p.z;
        }

        private void TeleportTo(Vector3 world)
        {
            MarioRuntime.Anchor = world;
            centers.Clear();
            centers.Add(world);
            MarioSurfaces.logNextLoad = true;
            MarioSurfaces.Update(centers, force: true);
            var p = MarioRuntime.ToSm64(world + Vector3.up * 0.05f);
            LibSm64.sm64_set_mario_position(marioId, p.x, p.y, p.z);
            LibSm64.sm64_set_mario_velocity(marioId, 0f, 0f, 0f);
            LibSm64.sm64_set_mario_forward_velocity(marioId, 0f);
            LibSm64.sm64_set_mario_faceangle(marioId, -Player.transform.eulerAngles.y * Mathf.Deg2Rad);
            state.posX = p.x;
            state.posY = p.y;
            state.posZ = p.z;
            prevPos = WorldPosition;
        }

        private void OnDestroy()
        {
            if (!ending)
            {
                End();
            }
        }
    }
}

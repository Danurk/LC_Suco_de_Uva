using HarmonyLib;
using System.Collections.Generic;
using BowserMod.Assets;
using BowserMod.Mario;
using GameNetcodeStuff;
using UnityEngine;
using UnityEngine.InputSystem;

namespace BowserMod.Leon
{
    /// <summary>
    /// O jogador local vestindo a jaqueta do Leon: controles e animações do RE4 original (decomp
    /// adonis-singh/re4, game/player.cpp, game/pl_class.cpp, wep/pl_handgun.cpp, game/pl_knife.cpp).
    /// Controle "tanque": W anda para onde o Leon olha, S dá passos para trás, A/D giram (parado, gira no
    /// lugar), Shift corre, S + Shift faz o giro rápido de 180°. Botão direito mira a arma (parado, como
    /// no RE4: a mira não anda), esquerdo atira, R recarrega, X troca a Punisher pela Shotgun (wep/pl_shotgun.cpp,
    /// que o Leon carrega na mão); Q segura a faca, esquerdo corta; [E] perto de um
    /// monstro atordoado por um tiro chuta (de frente) ou dá o suplex (por trás). A vida é a do Lethal.
    /// O PlayerControllerB continua (rede, monstros, itens, gravidade); o movimento dele é desligado e o do
    /// Leon entra depois do Update dele, com as velocidades medidas das animações do jogo.
    /// </summary>
    internal class LeonPlayer : MonoBehaviour
    {
        public static LeonPlayer Local { get; private set; }

        // velocidades (m/s) e giros (°/s) do movimento da raiz das animações (Leon/tools: leon_motions.json)
        private const float WalkSpeed = 1.742f, BackSpeed = 1.958f, RunSpeed = 4.389f;
        private const float HurtWalkSpeed = 1.619f, HurtBackSpeed = 1.856f, HurtRunSpeed = 3.609f;
        // cPlayer::SPEED_WALK_TURN = 0,0418879 rad por quadro (30/s); correndo × 1,1 (pl_R1_Run)
        private const float WalkTurn = 0.0418879f * Mathf.Rad2Deg * 30f;
        private const float RunTurn = WalkTurn * 1.1f;
        private const float InPlaceTurn = 131.7f;
        private const float QuickTurn = 234.8f;

        // a animação 0xD ("esquerda" no decomp) gira a raiz −180° no glTF = +180° (horário) no Unity:
        // é ela que acompanha o giro para a direita
        private const string TurnClipRight = "turn_left";
        private const string TurnClipLeft = "turn_right";

        // PlShotFrameTbl da Punisher (nível 1: 14 quadros); o próximo tiro sai ao cruzar o quadro 14 − 2
        private const float FireInterval = (14f - 2f) / 30f;
        // balanço da mira (PlWepLockRand) com a cObjRuger::setAbility(5.73, 2.86, 0.2864, 0.2864) em graus:
        // passeio aleatório por quadro dentro do alcance; o tiro sorteia um ponto novo a 0,2 do alcance
        private const float SwayRange = 5.73f, SwayYawRange = 2.86f, SwayStep = 0.2864f, LockRandCtr = 0.2f;
        // espalhamento do tiro: ±200 numa linha de 50000 (wep02_r3_fire00)
        private const float ShotSpread = 0.229f;
        // Shotgun (wep/pl_shotgun.cpp, wep07/wep07.cpp): o recuo + bombeada dura 40 quadros (wep07_r3_fire10)
        // antes do próximo tiro; a recarga põe todos os cartuchos no quadro 30 (cObjShotgun::moveReload)
        private const float ShotgunFireInterval = 40f / 30f;
        private const float ShotgunRefill = 30f / 30f;
        private const int Pellets = 13;
        // dano cheio dos bagos até 6 m (PlWepHitCheck2 .., 6000); some aos 12 m
        private const float PelletFullRange = 6f, PelletMaxRange = 12f;
        private const float KickRange = 2.5f;
        private const float LadderClimbRate = 1f / (21f / 30f);
        private string ladderClip = "ladder_2";
        private const int MaxHealth = 100;

        private enum State { Idle, Walk, Back, Run, Turn, QuickTurn, Draw, Aim, Holster, Fire, Reload, Knife, Slash, Kick, Suplex, Hurt, Ladder, Vault, Climb, Ride }

        public PlayerControllerB Player { get; private set; }
        public MarioCamera Camera => cam;
        public Items.JacketItem WornJacket;

        private LeonModel model;
        private MarioCamera cam;
        private LeonHud hud;
        private LineRenderer laser;
        private State state;
        private float stateTime;
        private float yaw;
        private float pitch;
        private float speed;
        private float turnLeft;
        private readonly int[] ammo = new int[2];
        // a maleta S do RE4 (game/puzzle.cpp pzlPlayer: 10 × 6)
        private readonly CaseBoard board = new CaseBoard(10, 6);
        private CaseUI caseUi;
        private GrabbableObject pickup;
        private LeonWeapon weapon;
        private bool refilled;
        private float nextShot;
        private float swayP;
        private float swayY;
        private float swayClock;
        private bool hitDone;
        private EnemyAI target;
        private float nextStep;
        private float nextSend;
        private bool prevRun;
        private bool ending;
        private readonly List<Renderer> hidden = new List<Renderer>();

        public static bool IsLocalLeon(PlayerControllerB p) => Local != null && Local.Player == p && !Local.ending;

        public int Ammo => Shells;

        private int Shells
        {
            get => ammo[(int)weapon];
            set => ammo[(int)weapon] = value;
        }

        private static int Magazine(LeonWeapon w) =>
            Mathf.Max(1, w == LeonWeapon.Shotgun ? ModConfig.LeonShotgunShells.Value : ModConfig.LeonMagazine.Value);

        /// <summary>A Shotgun fica nas mãos o tempo todo (as animações de andar dela a seguram), como no RE4.</summary>
        private bool Carry => weapon == LeonWeapon.Shotgun;

        /// <summary>Animação da arma equipada ("gun_draw" / "sg_draw").</summary>
        private string G(string clip) => (weapon == LeonWeapon.Shotgun ? "sg_" : "gun_") + clip;

        /// <summary>Andar/girar: com a Shotgun as dela (wep07 setMotion), senão as normais (ou as de ferido).</summary>
        private string Loco(string clip) => weapon == LeonWeapon.Shotgun ? "sg_" + clip : Hurtify(clip);

        // ------------------------------------------------------------------
        // Começo e fim
        // ------------------------------------------------------------------

        public static bool Begin(PlayerControllerB player)
        {
            if (Local != null || player == null || player.isPlayerDead || MarioPlayer.Local != null)
            {
                return false;
            }
            if (player.inVehicleAnimation)
            {
                World.Hints.Note("Get out of the Cruiser first");
                return false;
            }
            var go = new GameObject("BowserMod.LeonPlayer");
            var leon = go.AddComponent<LeonPlayer>();
            leon.Player = player;
            leon.yaw = player.transform.eulerAngles.y;
            leon.model = LeonModel.Spawn(player.transform.position, leon.yaw, "BowserMod.Leon");
            if (leon.model == null)
            {
                Destroy(go);
                HUDManager.Instance.DisplayTip("Leon's badge", "Leon's model is missing from the mod's assets.", isWarning: true);
                return false;
            }
            leon.cam = MarioCamera.Create(player);
            leon.hud = go.AddComponent<LeonHud>();
            leon.laser = LeonFx.CreateLaser(go.transform);
            leon.ammo[(int)LeonWeapon.Punisher] = Magazine(LeonWeapon.Punisher);
            leon.ammo[(int)LeonWeapon.Shotgun] = Magazine(LeonWeapon.Shotgun);
            leon.HideBody(true);
            leon.caseUi = CaseUI.Create(leon, leon.board);
            leon.StartCoroutine(leon.StashStartingItems());
            Local = leon;
            leon.Enter(State.Idle);
            Plugin.Log.LogInfo("Local player is now Leon.");
            return true;
        }

        /// <param name="jacketToInventory">tecla de tirar: a jaqueta volta para o inventário (cai só sem espaço).</param>
        public void End(bool jacketToInventory = false)
        {
            if (ending)
            {
                return;
            }
            ending = true;
            caseUi?.Close();
            EmptyCase();
            LeonNet.SendOff(Player);
            if (WornJacket != null)
            {
                Items.JacketItem.SendTakeOff(WornJacket, Player, Player != null ? Player.transform.position : transform.position, jacketToInventory);
                WornJacket = null;
            }
            MarioHands.Clear(Player);
            cam?.Restore();
            HideBody(false);
            if (Player != null)
            {
                Player.disableMoveInput = false;
                // a câmera da cabeça foi apontada por inteiro (LookRotation para portas/escadas); o jogo depois só
                // escreve o X (cameraUp) e mantinha o giro/inclinação que sobrou: volta a olhar reto para a frente
                Traverse.Create(Player).Field("cameraUp").SetValue(0f);
                Player.gameplayCamera.transform.localRotation = Quaternion.identity;
            }
            if (model != null)
            {
                Destroy(model.gameObject);
            }
            if (Local == this)
            {
                Local = null;
            }
            Destroy(gameObject);
            Plugin.Log.LogInfo("Local player is no longer Leon.");
        }

        private void OnDestroy()
        {
            if (!ending)
            {
                End();
            }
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
        // Entrada
        // ------------------------------------------------------------------

        private struct Input
        {
            public float Forward;
            public float Side;
            public bool Run;
            public bool RunPressed;
            public bool Aim;
            public bool Fire;
            public bool Knife;
            public bool Reload;
            public bool Jump;
            public bool Switch;
            public Vector2 Look;
        }

        private Input ReadInput()
        {
            var input = new Input();
            var actions = IngamePlayerSettings.Instance != null && IngamePlayerSettings.Instance.playerInput != null
                ? IngamePlayerSettings.Instance.playerInput.actions : null;
            if (actions == null || Player.isTypingChat || Player.inTerminalMenu || Player.quickMenuManager.isMenuOpen || CaseOpen)
            {
                prevRun = false;
                return input;
            }
            var move = actions.FindAction("Move")?.ReadValue<Vector2>() ?? Vector2.zero;
            input.Forward = move.y;
            input.Side = move.x;
            input.Run = actions.FindAction("Sprint")?.IsPressed() == true;
            input.RunPressed = input.Run && !prevRun;
            prevRun = input.Run;
            bool emptyHands = Player.currentlyHeldObjectServer == null;
            var mouse = Mouse.current;
            input.Aim = emptyHands && mouse != null && mouse.rightButton.isPressed;
            input.Fire = mouse != null && mouse.leftButton.wasPressedThisFrame;
            input.Knife = emptyHands && actions.FindAction("ItemSecondaryUse")?.IsPressed() == true;
            input.Reload = Keyboard.current != null && Keyboard.current.rKey.wasPressedThisFrame;
            input.Jump = actions.FindAction("Jump")?.WasPressedThisFrame() == true;
            var switchKey = ModConfig.LeonSwitchWeaponKey.Value;
            input.Switch = Keyboard.current != null && switchKey != Key.None && Keyboard.current[switchKey].wasPressedThisFrame;
            // o mesmo cálculo do PlayerLookInput do jogo (que fica desligado para o Leon)
            var look = actions.FindAction("Look")?.ReadValue<Vector2>() ?? Vector2.zero;
            float sens = IngamePlayerSettings.Instance.settings != null ? IngamePlayerSettings.Instance.settings.lookSensitivity : 10;
            input.Look = look * 0.008f * sens * Mathf.Max(0.1f, ModConfig.LeonAimSensitivity.Value);
            if (IngamePlayerSettings.Instance.settings != null && IngamePlayerSettings.Instance.settings.invertYAxis)
            {
                input.Look.y = -input.Look.y;
            }
            return input;
        }

        // ------------------------------------------------------------------
        // Laço
        // ------------------------------------------------------------------

        private bool Hurt => Player.health < MaxHealth * 2 / 3; // dmMotCk: as animações de ferido abaixo de 2/3 da vida

        private void Update()
        {
            if (Player == null || Player.isPlayerDead || !Player.isPlayerControlled)
            {
                End();
                return;
            }
            var input = ReadInput();
            if (Items.WornItem.Gone(WornJacket))
            {
                End();
                return;
            }
            if (Items.TakeOffHold.Poll(Player, canTakeOff: WornJacket != null))
            {
                End(jacketToInventory: true);
                return;
            }
            float dt = Time.deltaTime;
            stateTime += dt;
            speed = 0f;
            // em cima do Bowser caído (o host confirmou): sai quando ele levanta ou perde a vida
            var bowser = Boss.BowserController.Instance;
            bool riding = bowser != null && bowser.IsLocalRider;
            if (riding && state != State.Ride)
            {
                Enter(State.Ride);
            }
            else if (!riding && state == State.Ride)
            {
                Enter(State.Idle);
            }
            if (Player.isClimbingLadder)
            {
                if (state != State.Ladder)
                {
                    Enter(State.Ladder);
                }
            }
            else if (state == State.Ladder)
            {
                Enter(State.Idle);
            }
            if (Player.isClimbingLadder || Player.inSpecialInteractAnimation)
            {
                // a escada e as animações do jogo giram o jogador: o Leon acompanha
                yaw = Player.transform.eulerAngles.y;
            }
            if (Player.inSpecialInteractAnimation && !Player.isClimbingLadder)
            {
                if (state != State.Idle)
                {
                    Enter(State.Idle);
                }
                Animate(State.Idle);
            }
            else
            {
                Step(input, dt);
            }
            Footsteps();
            hud.Health = Player.health;
            hud.Ammo = Shells;
            hud.Weapon = weapon;
            hud.ShowAmmo = state != State.Knife && state != State.Slash && state != State.Ride;
            pickup = Locomotion && !CaseOpen ? FindPickup() : null;
            hud.Prompt = state == State.Ride ? $"[LMB] Stab!  {bowser.StabsDone}/{Boss.BowserController.StabsTotal}"
                : !Locomotion || CaseOpen ? null
                : bowser != null && bowser.LeonCanClimb(Player.transform.position) ? "[E] Climb on Bowser"
                : FindStunned(out _, out _) ? "[E] Kick"
                : pickup != null ? "[E] Take " + pickup.itemProperties.itemName
                : FindClimb(out _, out _) ? "[" + JumpKey() + "] Climb up"
                : FindVault(out _, out _) ? "[" + JumpKey() + "] Jump" : null;
            if (Time.time >= nextSend)
            {
                nextSend = Time.time + 1f / 15f;
                LeonNet.SendPose(Player, model, yaw, pitch + swayP, Aiming, state == State.Knife || state == State.Slash, weapon);
            }
        }

        private bool Aiming => state == State.Draw || state == State.Aim || state == State.Fire;

        private bool Locomotion => state <= State.Turn || state == State.Back;

        private void Step(Input input, float dt)
        {
            switch (state)
            {
                case State.Ladder:
                    // pl_R1_Ladder: o meio da subida é o laço 0x28 (ladder_2) e o da descida 0x2B (ladder_4),
                    // 1 m (1000) por volta de 21 quadros; ladder_3 é a saída no topo. Parado, a pose congela
                    float climb = Player.moveInputVector.y;
                    if (Mathf.Abs(climb) > 0.1f)
                    {
                        ladderClip = climb > 0f ? "ladder_2" : "ladder_4";
                    }
                    model.Play(ladderClip, 0.2f, true, Mathf.Abs(climb) * Player.climbSpeed / LadderClimbRate);
                    return;
                case State.Hurt:
                case State.Kick:
                case State.Suplex:
                    Action(dt);
                    return;
                case State.QuickTurn:
                    // pl_R1_Turn180: termina no quadro 0x13 (0x10 ferido)
                    float end = (Hurt ? 0x10 : 0x13) / 30f;
                    float turn = Mathf.Min(QuickTurn * dt, Mathf.Max(0f, turnLeft));
                    yaw += turn;
                    turnLeft -= turn;
                    if (stateTime >= end && turnLeft <= 0f)
                    {
                        Enter(State.Idle);
                    }
                    return;
                case State.Draw:
                case State.Aim:
                case State.Fire:
                case State.Reload:
                case State.Holster:
                    Gun(input, dt);
                    return;
                case State.Knife:
                case State.Slash:
                    KnifeStep(input);
                    return;
                case State.Vault:
                    Vault(input);
                    return;
                case State.Climb:
                    Climb();
                    return;
                case State.Ride:
                    RideStep(input);
                    return;
            }

            // a tecla de pulo é a ação do RE4 diante da cerca: só pula onde dá
            if (input.Jump)
            {
                // um degrau com chão em cima (levelUpOn) vem antes de pular por cima
                if (FindClimb(out var ledge, out float ledgeHeight, out string climbWhy))
                {
                    StartClimb(ledge, ledgeHeight);
                    return;
                }
                if (FindVault(out var face, out float landY, out string why))
                {
                    StartVault(face, landY);
                    return;
                }
                Plugin.Log.LogInfo("Leon can't jump here: " + why + "; can't climb either: " + climbWhy + ".");
            }

            // actionSelect: mira e faca primeiro, depois o giro rápido, andar, recuar e girar
            if (input.Aim)
            {
                Enter(State.Draw);
                return;
            }
            if (input.Knife)
            {
                Enter(State.Knife);
                return;
            }
            if (input.Reload && Shells < Magazine(weapon))
            {
                Enter(State.Reload);
                return;
            }
            if (input.Switch)
            {
                SwitchWeapon();
                return;
            }
            if (CaseUI.CaseKeyPressed(Keyboard.current) && !CaseOpen)
            {
                if (Player.currentlyHeldObjectServer != null && !Player.isGrabbingObjectAnimation)
                {
                    caseUi.OpenWithHeld(Player.currentlyHeldObjectServer);
                }
                else
                {
                    caseUi.Open();
                }
                return;
            }
            if (input.Forward < -0.5f && input.RunPressed)
            {
                Enter(State.QuickTurn);
                return;
            }
            float side = Mathf.Abs(input.Side) > 0.3f ? Mathf.Sign(input.Side) : 0f;
            if (input.Forward > 0.3f)
            {
                var want = input.Run ? State.Run : State.Walk;
                if (state != want)
                {
                    Enter(want);
                }
                speed = want == State.Run ? (Hurt ? HurtRunSpeed : RunSpeed) : (Hurt ? HurtWalkSpeed : WalkSpeed);
                yaw += side * (want == State.Run ? RunTurn : WalkTurn) * dt;
                Animate(want);
                return;
            }
            if (input.Forward < -0.3f)
            {
                if (state != State.Back)
                {
                    Enter(State.Back);
                }
                speed = -(Hurt ? HurtBackSpeed : BackSpeed);
                yaw += side * WalkTurn * dt;
                Animate(State.Back);
                return;
            }
            if (side != 0f)
            {
                if (state != State.Turn || Mathf.Sign(turnLeft) != side)
                {
                    turnLeft = side;
                    Enter(State.Turn);
                }
                yaw += side * InPlaceTurn * dt;
                Animate(State.Turn);
                return;
            }
            if (state != State.Idle)
            {
                Enter(State.Idle);
            }
            Animate(State.Idle);
        }

        private string Hurtify(string clip) => Hurt && model.Has("hurt_" + clip) ? "hurt_" + clip : clip;

        private void Animate(State s)
        {
            switch (s)
            {
                case State.Idle:
                    model.Play(Loco("idle"), 0.25f);
                    break;
                case State.Walk:
                    model.Play(Loco("walk"), 0.2f);
                    break;
                case State.Run:
                    model.Play(Loco("run"), 0.15f);
                    break;
                case State.Back:
                    model.Play(Loco("back"), 0.2f);
                    break;
                case State.Turn:
                    model.Play(Loco(turnLeft > 0f ? TurnClipRight : TurnClipLeft), 0.2f);
                    break;
            }
        }

        private void Enter(State s)
        {
            state = s;
            stateTime = 0f;
            hitDone = false;
            switch (s)
            {
                case State.QuickTurn:
                    model.SetLoadout(gun: Carry, knife: false);
                    turnLeft = 180f;
                    model.Play(Loco("turn_180"), 0.1f, loop: false);
                    break;
                case State.Draw:
                    swayP = swayY = 0f;
                    model.SetLoadout(gun: true, knife: false);
                    model.Play(G("draw"), 0.1f, loop: false);
                    LeonFx.PlayDraw(weapon, Player.transform.position);
                    break;
                case State.Holster:
                    model.Play(G("holster"), 0.1f, loop: false);
                    break;
                case State.Reload:
                    refilled = false;
                    model.SetLoadout(gun: true, knife: false);
                    model.Play(G("reload"), 0.15f, loop: false);
                    LeonFx.PlayReload(weapon, Player.transform.position);
                    break;
                case State.Knife:
                    model.SetLoadout(gun: false, knife: true);
                    model.Play("knife_set", 0.12f);
                    break;
                case State.Slash:
                    model.Play("knife_slash", 0.06f, loop: false);
                    break;
                case State.Kick:
                    model.SetLoadout(gun: false, knife: false);
                    model.Play("kick_roundhouse", 0.1f, loop: false);
                    break;
                case State.Suplex:
                    model.SetLoadout(gun: false, knife: false);
                    model.Play("suplex", 0.1f, loop: false);
                    break;
                case State.Hurt:
                    model.SetLoadout(gun: Carry, knife: false);
                    break;
                case State.Vault:
                    model.SetLoadout(gun: false, knife: false);
                    model.Play("fence_vault", 0.1f, loop: false);
                    break;
                case State.Climb:
                    model.SetLoadout(gun: false, knife: false);
                    model.Play("step_up", 0.1f, loop: false);
                    break;
                case State.Idle:
                case State.Walk:
                case State.Run:
                case State.Back:
                case State.Turn:
                    model.SetLoadout(gun: Carry, knife: false);
                    break;
                case State.Ladder:
                    model.SetLoadout(gun: false, knife: false);
                    break;
                case State.Ride:
                    model.SetLoadout(gun: false, knife: true);
                    model.Play("knife_set", 0.15f);
                    rideSlashing = false;
                    nextRideSlash = 0f;
                    Plugin.Log.LogInfo("Leon climbed on Bowser's shell.");
                    break;
            }
        }

        // ------------------------------------------------------------------
        // Em cima do Bowser caído (El Gigante): faca no casco
        // ------------------------------------------------------------------

        private bool rideSlashing;
        private float rideSlashAt;
        private float nextRideSlash;

        private void RideStep(Input input)
        {
            var bowser = Boss.BowserController.Instance;
            if (bowser == null)
            {
                Enter(State.Idle);
                return;
            }
            vaultPos = bowser.RidePoint;
            yaw = bowser.RideYaw;
            bool slash = input.Fire || (Keyboard.current != null && Keyboard.current.eKey.wasPressedThisFrame);
            if (rideSlashing)
            {
                // a faca encontra o casco por volta de 0,2 s (como o golpe normal)
                if (!hitDone && Time.time - rideSlashAt >= 0.2f)
                {
                    hitDone = true;
                    bowser.LeonStab(vaultPos);
                }
                if (Time.time - rideSlashAt >= 0.35f && (model.Finished || slash))
                {
                    rideSlashing = false;
                    if (!slash)
                    {
                        model.Play("knife_set", 0.1f);
                    }
                }
            }
            if (!rideSlashing && slash && Time.time >= nextRideSlash)
            {
                rideSlashing = true;
                hitDone = false;
                rideSlashAt = Time.time;
                nextRideSlash = Time.time + 0.35f;
                model.Play("knife_slash", 0.06f, loop: false);
            }
        }

        /// <summary>O Bowser jogou o Leon de cima do casco (BowserController, evento RiderOff).</summary>
        public void ThrownOffBowser()
        {
            if (state == State.Ride)
            {
                Enter(State.Idle);
            }
        }

        // ------------------------------------------------------------------
        // Armas (wep/pl_handgun.cpp, wep/pl_shotgun.cpp: sacar, mira em três, tiro, recarga, guardar)
        // ------------------------------------------------------------------

        /// <summary>[X] parado: troca de arma (o RE4 troca pelo menu; aqui é direto).</summary>
        private void SwitchWeapon()
        {
            weapon = weapon == LeonWeapon.Shotgun ? LeonWeapon.Punisher : LeonWeapon.Shotgun;
            model.Weapon = weapon;
            Enter(State.Idle);
            ModAudio.PlayAt("re4_draw", Player.transform.position + Vector3.up, 0.7f, 2f, 12f);
            Plugin.Log.LogInfo($"Leon switched to the {weapon} ({Shells}/{Magazine(weapon)}).");
        }

        private void Gun(Input input, float dt)
        {
            if (state == State.Reload)
            {
                // a Punisher enche no fim; a Shotgun no quadro 30 da recarga (cObjShotgun::moveReload)
                float refill = weapon == LeonWeapon.Shotgun ? ShotgunRefill : float.MaxValue;
                if (!refilled && (stateTime >= refill || model.Finished))
                {
                    Shells = Magazine(weapon);
                    refilled = true;
                }
                if (model.Finished)
                {
                    Enter(input.Aim ? State.Aim : State.Holster);
                }
                return;
            }
            if (state == State.Holster)
            {
                if (model.Finished)
                {
                    Enter(State.Idle);
                }
                return;
            }
            if (!input.Aim)
            {
                Enter(State.Holster);
                return;
            }
            // mirando: o mouse gira o Leon e inclina a mira (parado, como no RE4)
            yaw += input.Look.x;
            pitch = Mathf.Clamp(pitch + input.Look.y, -55f, 55f);
            if (state == State.Draw)
            {
                if (model.Finished)
                {
                    Enter(State.Aim);
                }
                return;
            }
            float interval = weapon == LeonWeapon.Shotgun ? ShotgunFireInterval : FireInterval;
            if (state == State.Fire && stateTime > interval * 1.2f)
            {
                state = State.Aim;
            }
            if (input.Look == Vector2.zero)
            {
                Sway(dt);
            }
            // os braços seguem o balanço, como o m3r do jogo
            float tilt = (pitch + swayP) / 55f;
            if (state == State.Fire)
            {
                model.PlayAim(G("fire"), G("fire_up"), G("fire_down"), tilt, loop: false, fade: 0.05f);
            }
            else
            {
                model.PlayAim(G("aim"), G("aim_up"), G("aim_down"), tilt, loop: true);
            }
            if (input.Reload && Shells < Magazine(weapon))
            {
                Enter(State.Reload);
                return;
            }
            if (input.Fire && Time.time >= nextShot)
            {
                if (Shells <= 0)
                {
                    Enter(State.Reload);
                    return;
                }
                nextShot = Time.time + interval;
                Shells--;
                if (weapon == LeonWeapon.Shotgun)
                {
                    ShootShotgun();
                }
                else
                {
                    Shoot();
                }
                // o recuo do RE4: a animação do braço e a mira pula para um ponto novo perto do centro
                swayP = Random.Range(-1f, 1f) * SwayRange * LockRandCtr;
                swayY = Random.Range(-1f, 1f) * SwayYawRange * LockRandCtr;
                state = State.Fire;
                stateTime = 0f;
                // tiro atrás de tiro: a animação recomeça (senão ficava parada no fim da anterior)
                model.PlayAim(G("fire"), G("fire_up"), G("fire_down"), tilt, loop: false, fade: 0.03f, restart: true);
            }
        }

        /// <summary>Passeio da mira a 30 quadros/s; o jogo limita os dois eixos pelo alcance vertical.</summary>
        private void Sway(float dt)
        {
            swayClock += dt;
            while (swayClock >= 1f / 30f)
            {
                swayClock -= 1f / 30f;
                swayP = Mathf.Clamp(swayP + SwayStep * Random.Range(-1f, 1f), -SwayRange, SwayRange);
                swayY = Mathf.Clamp(swayY + SwayStep * Random.Range(-1f, 1f), -SwayRange, SwayRange);
            }
        }

        /// <summary>Para onde a mira aponta: do centro da câmera com o balanço, até a parede ou 60 m.</summary>
        private void AimRay(out Vector3 muzzle, out Vector3 point, float spread = 0f)
        {
            var c = cam.transform;
            var off = Quaternion.Euler(-swayP + Random.Range(-spread, spread), swayY + Random.Range(-spread, spread), 0f);
            var ray = new Ray(c.position, c.rotation * off * Vector3.forward);
            point = Physics.Raycast(ray, out var hit, 60f, StartOfRound.Instance.collidersAndRoomMaskAndDefault, QueryTriggerInteraction.Ignore)
                ? hit.point : ray.GetPoint(60f);
            muzzle = model.Muzzle;
        }

        private void Shoot()
        {
            AimRay(out var muzzle, out var point, ShotSpread);
            var dir = (point - muzzle).normalized;
            float dist = Vector3.Distance(muzzle, point);
            // a Punisher atravessa: até 2 monstros na linha (RE4: perfura)
            var hits = Physics.SphereCastAll(muzzle, 0.12f, dir, dist + 0.2f, 1 << 19, QueryTriggerInteraction.Collide);
            System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
            var done = new HashSet<EnemyAI>();
            int force = Mathf.Max(1, ModConfig.LeonGunDamage.Value);
            foreach (var h in hits)
            {
                var detect = h.collider.GetComponent<EnemyAICollisionDetect>();
                var enemy = detect != null ? detect.mainScript : null;
                if (enemy == null && h.collider.TryGetComponent<IHittable>(out var hittable) && !(hittable is PlayerControllerB))
                {
                    hittable.Hit(force, dir, Player, playHitSFX: true);
                    break;
                }
                if (enemy == null || enemy.isEnemyDead || !done.Add(enemy))
                {
                    continue;
                }
                enemy.HitEnemyOnLocalClient(force, dir, Player, playHitSFX: true);
                if (Random.value < ModConfig.LeonStunChance.Value)
                {
                    LeonNet.SendStun(enemy, 2.5f);
                }
                if (done.Count >= 2)
                {
                    break;
                }
            }
            // o Bowser não tem colisor: o tiro testa o corpo dele à parte (cabeça vale o dobro)
            var bowser = Boss.BowserController.Instance;
            if (bowser != null && bowser.RayHitsBody(muzzle, dir, dist + 0.2f, out bool head, out var bodyPoint))
            {
                bowser.LeonDamage(head ? 2f : 1f, bodyPoint);
                Plugin.Log.LogInfo("Leon shot Bowser" + (head ? " in the head." : "."));
            }
            var points = new[] { point };
            LeonFx.Shot(LeonWeapon.Punisher, muzzle, points);
            LeonNet.SendShot(Player, LeonWeapon.Punisher, muzzle, points);
            // o tiro é alto: os monstros escutam de longe
            bool inShip = Player.isInHangarShipRoom && StartOfRound.Instance.hangarDoorsClosed;
            RoundManager.Instance.PlayAudibleNoise(muzzle, 30f, 1f, 0, inShip, 0);
        }

        /// <summary>
        /// wep07_r3_fire00: 13 bagos. O 0 vai reto (±100 numa linha de 50000); os outros saem em anéis de
        /// 1500 a 6000 numa linha de 50000 (1,7° a 6,8°), com o ângulo girando π + um sorteio a cada bago. Cada
        /// bago acerta o primeiro monstro na frente; o dano do monstro vai pela fração dos bagos (mais fracos
        /// depois de 6 m) e cada um atingido pode ficar atordoado.
        /// </summary>
        private void ShootShotgun()
        {
            var c = cam.transform;
            var axis = c.rotation * Quaternion.Euler(-swayP, swayY, 0f);
            var muzzle = model.Muzzle;
            var points = new Vector3[Pellets];
            var struck = new Dictionary<EnemyAI, (float weight, int count, Vector3 dir)>();
            var struckOther = new Dictionary<IHittable, int>();
            int walls = StartOfRound.Instance.collidersAndRoomMaskAndDefault;
            float rnd = Random.Range(-1f, 1f);
            var bowser = Boss.BowserController.Instance;
            float bowserHit = 0f;
            int bowserPellets = 0;
            var bowserPoint = Vector3.zero;
            for (int i = 0; i < Pellets; i++)
            {
                Quaternion off;
                if (i == 0)
                {
                    off = Quaternion.Euler(Random.Range(-0.115f, 0.115f), Random.Range(-0.115f, 0.115f), 0f);
                }
                else
                {
                    rnd += Random.value + Mathf.PI;
                    float ring = (i - 1) / 3 + 1;
                    float deg = Mathf.Atan(ring * 1500f / 50000f) * Mathf.Rad2Deg;
                    off = Quaternion.Euler(Mathf.Sin(rnd) * deg, Mathf.Cos(rnd) * deg, 0f);
                }
                var ray = new Ray(c.position, axis * off * Vector3.forward);
                var point = Physics.Raycast(ray, out var wall, 60f, walls, QueryTriggerInteraction.Ignore) ? wall.point : ray.GetPoint(60f);
                points[i] = point;
                var dir = point - muzzle;
                float dist = dir.magnitude;
                if (dist < 0.01f)
                {
                    continue;
                }
                dir /= dist;
                // bago no Bowser: um tiro cheio de perto vale ~4 da Punisher (cabeça em dobro, mais fraco depois de 6 m)
                if (bowser != null && bowser.RayHitsBody(muzzle, dir, dist + 0.2f, out bool head, out var bp))
                {
                    float d = Vector3.Distance(muzzle, bp);
                    float w = d <= PelletFullRange ? 1f : Mathf.Clamp01(1f - (d - PelletFullRange) / (PelletMaxRange - PelletFullRange));
                    bowserHit += 4f / Pellets * w * (head ? 2f : 1f);
                    bowserPellets++;
                    bowserPoint = bp;
                    continue;
                }
                if (!Physics.SphereCast(muzzle, 0.05f, dir, out var hit, dist + 0.2f, 1 << 19, QueryTriggerInteraction.Collide))
                {
                    continue;
                }
                var detect = hit.collider.GetComponent<EnemyAICollisionDetect>();
                var enemy = detect != null ? detect.mainScript : null;
                if (enemy == null && hit.collider.TryGetComponent<IHittable>(out var hittable) && !(hittable is PlayerControllerB))
                {
                    struckOther.TryGetValue(hittable, out int n);
                    struckOther[hittable] = n + 1;
                    continue;
                }
                if (enemy == null || enemy.isEnemyDead)
                {
                    continue;
                }
                float weight = hit.distance <= PelletFullRange ? 1f
                    : Mathf.Clamp01(1f - (hit.distance - PelletFullRange) / (PelletMaxRange - PelletFullRange));
                struck.TryGetValue(enemy, out var sum);
                struck[enemy] = (sum.weight + weight, sum.count + 1, dir);
            }
            foreach (var kv in struck)
            {
                if (kv.Value.weight <= 0f)
                {
                    continue;
                }
                int force = Mathf.Max(1, Mathf.RoundToInt(Mathf.Max(1, ModConfig.LeonShotgunDamage.Value) * kv.Value.weight / Pellets));
                kv.Key.HitEnemyOnLocalClient(force, kv.Value.dir, Player, playHitSFX: true);
                if (Random.value < ModConfig.LeonShotgunStunChance.Value)
                {
                    LeonNet.SendStun(kv.Key, 2.5f);
                }
                Plugin.Log.LogInfo($"Leon's Shotgun hit {kv.Key.enemyType.enemyName}: {kv.Value.count} pellets, damage {force}.");
            }
            if (bowserHit > 0f)
            {
                bowser.LeonDamage(bowserHit, bowserPoint);
                Plugin.Log.LogInfo($"Leon's Shotgun hit Bowser: {bowserPellets} pellets, worth {bowserHit:F1} Punisher hits.");
            }
            foreach (var kv in struckOther)
            {
                int force = Mathf.Max(1, Mathf.RoundToInt(Mathf.Max(1, ModConfig.LeonShotgunDamage.Value) * (float)kv.Value / Pellets));
                kv.Key.Hit(force, axis * Vector3.forward, Player, playHitSFX: true);
            }
            LeonFx.Shot(LeonWeapon.Shotgun, muzzle, points);
            LeonNet.SendShot(Player, LeonWeapon.Shotgun, muzzle, points);
            // mais alto que a Punisher
            bool inShip = Player.isInHangarShipRoom && StartOfRound.Instance.hangarDoorsClosed;
            RoundManager.Instance.PlayAudibleNoise(muzzle, 40f, 1f, 0, inShip, 0);
        }

        // ------------------------------------------------------------------
        // Faca (game/pl_knife.cpp)
        // ------------------------------------------------------------------

        private void KnifeStep(Input input)
        {
            if (state == State.Slash)
            {
                if (!hitDone && stateTime >= 0.2f)
                {
                    hitDone = true;
                    MeleeHit(1.7f, 70f, Mathf.Max(1, ModConfig.LeonKnifeDamage.Value), 0f);
                }
                if (model.Finished)
                {
                    Enter(input.Knife ? State.Knife : State.Idle);
                }
                return;
            }
            if (!input.Knife)
            {
                Enter(State.Idle);
                return;
            }
            yaw += input.Look.x;
            if (input.Fire)
            {
                Enter(State.Slash);
            }
        }

        // ------------------------------------------------------------------
        // Pular cerca e corrimão (game/player.cpp pl_R1_Fance)
        // ------------------------------------------------------------------

        // a base da animação fica 400 (0,4 m) na frente da parede, chega em 10 quadros (MotBase->set(.., 10))
        // e a raiz da 0x53 anda 1,9 m em 48 quadros: o Leon termina 1,5 m depois da cerca
        private const float VaultStand = 0.4f;
        // os colisores dos corrimões do jogo vão até ~1,45 m (mais altos que o tubo visível)
        private const float VaultMinHeight = 0.3f, VaultMaxHeight = 1.6f, VaultReach = 1.2f;
        private static readonly float[] VaultRoot =
        {
            0.000f, -0.001f, -0.003f, -0.004f, -0.005f, -0.004f, 0.015f, 0.048f, 0.083f, 0.115f, 0.154f, 0.194f, 0.237f,
            0.285f, 0.339f, 0.398f, 0.463f, 0.532f, 0.605f, 0.685f, 0.776f, 0.871f, 0.964f, 1.048f, 1.119f, 1.182f, 1.239f,
            1.286f, 1.330f, 1.374f, 1.418f, 1.464f, 1.503f, 1.533f, 1.565f, 1.608f, 1.648f, 1.679f, 1.706f, 1.727f, 1.749f,
            1.774f, 1.801f, 1.827f, 1.850f, 1.870f, 1.883f, 1.892f, 1.896f,
        };
        private Vector3 vaultFrom;
        private Vector3 vaultBase;
        private Vector3 vaultFwd;
        private Vector3 vaultPos;
        private float vaultLandY;
        private int vaultSteps;

        /// <summary>
        /// Um obstáculo baixo e fino à frente (corrimão, cerca, caixa) com espaço livre por cima e onde cair
        /// do outro lado. face = ponto da frente do obstáculo na altura dos pés; landY = chão do outro lado
        /// (mais baixo: o Leon cai dali, como o funcionário que pula o corrimão).
        /// </summary>
        private bool FindVault(out Vector3 face, out float landY) => FindVault(out face, out landY, out _);

        private bool FindVault(out Vector3 face, out float landY, out string why)
        {
            face = default;
            landY = 0f;
            var feet = Player.transform.position;
            var fwd = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
            // tudo o que bloqueia o jogador pela matriz de colisão (inclui a camada dos corrimãos)
            int mask = Mario.MarioSurfaces.CollisionMask();
            // uma cápsula da canela à cintura varrida para a frente: os tubos finos do corrimão passavam
            // entre os raios
            const float radius = 0.08f;
            if (!Physics.CapsuleCast(feet + Vector3.up * (VaultMinHeight + radius), feet + Vector3.up * (VaultMaxHeight - 0.1f - radius),
                    radius, fwd, out var hit, VaultReach, mask, QueryTriggerInteraction.Ignore))
            {
                why = "nothing in front";
                return false;
            }
            float near = hit.distance + radius;
            float probe = VaultMaxHeight + 0.4f;
            if (!Physics.SphereCast(feet + fwd * (near + radius) + Vector3.up * probe, radius, Vector3.down, out var top, probe, mask, QueryTriggerInteraction.Ignore))
            {
                why = "no top found";
                return false;
            }
            float height = top.point.y - feet.y;
            if (height < VaultMinHeight || height > VaultMaxHeight)
            {
                why = $"obstacle {height:F2} m tall";
                return false;
            }
            float past = VaultRoot[VaultRoot.Length - 1] - VaultStand;
            var land = feet + fwd * (near + past);
            // livre por cima do obstáculo até a aterrissagem, e cabe de pé do outro lado
            if (Physics.Raycast(feet + Vector3.up * (height + 0.4f), fwd, out var block, near + past + 0.3f, mask, QueryTriggerInteraction.Ignore))
            {
                why = $"blocked above by {block.collider.name} at {block.distance:F2} m";
                return false;
            }
            if (Physics.CheckCapsule(land + Vector3.up * 0.65f, land + Vector3.up * 1.7f, 0.3f, mask, QueryTriggerInteraction.Ignore))
            {
                why = "no room on the other side";
                return false;
            }
            // do outro lado: chão no mesmo nível ou abaixo (queda), nunca o vazio
            if (!Physics.Raycast(land + Vector3.up * 0.5f, Vector3.down, out var floor, 60f, mask, QueryTriggerInteraction.Ignore))
            {
                why = "no floor on the other side";
                return false;
            }
            why = null;
            face = feet + fwd * near;
            landY = floor.point.y;
            return true;
        }

        private void StartVault(Vector3 face, float landY)
        {
            vaultFwd = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
            vaultFrom = Player.transform.position;
            vaultBase = face - vaultFwd * VaultStand;
            vaultBase.y = vaultFrom.y;
            vaultPos = vaultFrom;
            // degrau até 0,35 m: termina nele; mais baixo, termina na altura de partida e cai
            vaultLandY = Mathf.Abs(landY - vaultFrom.y) <= 0.35f ? landY : vaultFrom.y;
            vaultSteps = 0;
            Enter(State.Vault);
        }

        private void Vault(Input input)
        {
            float frame = stateTime * 30f;
            int i = Mathf.Clamp((int)frame, 0, VaultRoot.Length - 2);
            float along = Mathf.Lerp(VaultRoot[i], VaultRoot[i + 1], Mathf.Clamp01(frame - i));
            var basePos = Vector3.Lerp(vaultFrom, vaultBase, Mathf.SmoothStep(0f, 1f, frame / 10f));
            vaultPos = basePos + vaultFwd * along;
            vaultPos.y = Mathf.Lerp(vaultFrom.y, vaultLandY, Mathf.InverseLerp(20f, 32f, frame));
            // os pés tocam o chão nos quadros 27,7 e 29,7 (SndCall 5, 0xE / 0xD)
            if (vaultSteps < 2 && frame >= (vaultSteps == 0 ? 27.7f : 29.7f))
            {
                vaultSteps++;
                Player.PlayFootstepSound();
                bool inShip = Player.isInHangarShipRoom && StartOfRound.Instance.hangarDoorsClosed;
                RoundManager.Instance.PlayAudibleNoise(Player.transform.position, 17f, 0.5f, 0, inShip, 6);
            }
            // passado o quadro 30 uma direção encerra; senão vai até o fim
            bool key = Mathf.Abs(input.Forward) > 0.3f || Mathf.Abs(input.Side) > 0.3f;
            if (model.Finished || frame >= VaultRoot.Length - 1 || (frame >= 30f && key))
            {
                Enter(State.Idle);
            }
        }

        // ------------------------------------------------------------------
        // Subir no degrau (game/player.cpp pl_R1_LevelUp, levelUpOn; animação da sala r21b, 0x2A)
        // ------------------------------------------------------------------

        // a raiz da step_up sobe 1 m (1000) e anda 0,8 m em 51 quadros, partindo 0,4 m antes da parede
        // (MotBase->set(m_ActNorm * 400 + m_ActCross, .., 10)): termina 0,4 m em cima do degrau. Degraus
        // de outra altura escalam a subida
        private const float ClimbMinHeight = 0.45f, ClimbMaxHeight = 1.5f, ClimbAnimHeight = 1f;
        private static readonly float[] ClimbRootZ =
        {
            0.000f, -0.034f, -0.068f, -0.085f, -0.099f, -0.121f, -0.147f, -0.169f, -0.172f, -0.148f, -0.086f, -0.025f, 0.011f,
            0.021f, 0.044f, 0.081f, 0.116f, 0.154f, 0.190f, 0.218f, 0.232f, 0.239f, 0.247f, 0.258f, 0.270f, 0.285f, 0.303f,
            0.327f, 0.358f, 0.391f, 0.424f, 0.476f, 0.527f, 0.578f, 0.630f, 0.671f, 0.707f, 0.732f, 0.753f, 0.768f, 0.776f,
            0.779f, 0.783f, 0.787f, 0.788f, 0.789f, 0.792f, 0.795f, 0.797f, 0.799f, 0.800f,
        };
        // depois do quadro 20 fica em 1
        private static readonly float[] ClimbRootY =
        {
            0.000f, 0.000f, 0.000f, 0.000f, 0.000f, 0.000f, 0.000f, 0.000f, 0.000f, 0.000f, 0.000f, 0.174f, 0.384f,
            0.593f, 0.765f, 0.864f, 0.910f, 0.948f, 0.976f, 0.994f, 1.000f,
        };
        private float climbHeight;

        private bool FindClimb(out Vector3 face, out float height) => FindClimb(out face, out height, out _);

        /// <summary>
        /// Um degrau à frente (beirada, caixa larga, plataforma) com chão em cima onde o Leon termina e espaço
        /// para ficar de pé. face = frente do degrau na altura dos pés; height = altura do degrau.
        /// </summary>
        private bool FindClimb(out Vector3 face, out float height, out string why)
        {
            face = default;
            height = 0f;
            var feet = Player.transform.position;
            var fwd = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
            int mask = Mario.MarioSurfaces.CollisionMask();
            const float radius = 0.08f;
            if (!Physics.CapsuleCast(feet + Vector3.up * (ClimbMinHeight + radius), feet + Vector3.up * (ClimbMaxHeight - 0.1f - radius),
                    radius, fwd, out var hit, VaultReach, mask, QueryTriggerInteraction.Ignore))
            {
                why = "nothing in front";
                return false;
            }
            float near = hit.distance + radius;
            var end = feet + fwd * (near - VaultStand + ClimbRootZ[ClimbRootZ.Length - 1]);
            // o chão em cima, onde a animação termina (0,4 m depois da beirada)
            float probe = ClimbMaxHeight + 0.4f;
            if (!Physics.Raycast(end + Vector3.up * probe, Vector3.down, out var top, probe + 0.2f, mask, QueryTriggerInteraction.Ignore))
            {
                why = "no floor on top";
                return false;
            }
            height = top.point.y - feet.y;
            if (height < ClimbMinHeight || height > ClimbMaxHeight)
            {
                why = $"ledge {height:F2} m tall";
                return false;
            }
            // chão de verdade em cima: virado para cima e na mesma altura logo depois da beirada, onde o Leon
            // termina e um pouco além (o tubo de um corrimão visto de lado também tem "topo", mas de 5 cm)
            if (top.normal.y < 0.7f)
            {
                why = $"top is not a floor ({top.collider.name})";
                return false;
            }
            foreach (float ahead in new[] { near + 0.1f, near - VaultStand + ClimbRootZ[ClimbRootZ.Length - 1] + 0.3f })
            {
                var probeAt = feet + fwd * ahead + Vector3.up * probe;
                if (!Physics.Raycast(probeAt, Vector3.down, out var more, probe + 0.2f, mask, QueryTriggerInteraction.Ignore)
                    || Mathf.Abs(more.point.y - top.point.y) > 0.15f || more.normal.y < 0.7f)
                {
                    why = $"top too narrow ({top.collider.name})";
                    return false;
                }
            }
            // a frente do degrau termina no topo (uma parede alta não é degrau)
            if (Physics.Raycast(feet + Vector3.up * (height + 0.15f), fwd, near + 0.45f, mask, QueryTriggerInteraction.Ignore))
            {
                why = "wall above the ledge";
                return false;
            }
            if (Physics.CheckCapsule(top.point + Vector3.up * 0.4f, top.point + Vector3.up * 1.7f, 0.25f, mask, QueryTriggerInteraction.Ignore))
            {
                why = "no room on top";
                return false;
            }
            why = null;
            face = feet + fwd * near;
            return true;
        }

        private void StartClimb(Vector3 face, float height)
        {
            vaultFwd = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
            vaultFrom = Player.transform.position;
            vaultBase = face - vaultFwd * VaultStand;
            vaultBase.y = vaultFrom.y;
            vaultPos = vaultFrom;
            climbHeight = height;
            Plugin.Log.LogInfo($"Leon climbs a {height:F2} m ledge.");
            Enter(State.Climb);
        }

        private void Climb()
        {
            float frame = stateTime * 30f;
            int i = Mathf.Clamp((int)frame, 0, ClimbRootZ.Length - 2);
            float t = Mathf.Clamp01(frame - i);
            float along = Mathf.Lerp(ClimbRootZ[i], ClimbRootZ[i + 1], t);
            float up = i >= ClimbRootY.Length - 1 ? 1f : Mathf.Lerp(ClimbRootY[i], ClimbRootY[i + 1], t);
            var basePos = Vector3.Lerp(vaultFrom, vaultBase, Mathf.SmoothStep(0f, 1f, frame / 10f));
            vaultPos = basePos + vaultFwd * along + Vector3.up * (up / ClimbAnimHeight * climbHeight);
            if (frame >= ClimbRootZ.Length - 1 || model.Finished)
            {
                Player.PlayFootstepSound();
                Enter(State.Idle);
            }
        }

        // ------------------------------------------------------------------
        // Maleta (Sscrn/ss_pzzl.cpp; itens do jogo, sem limite de slots: LeonCase)
        // ------------------------------------------------------------------

        public bool CaseOpen => caseUi != null && caseUi.IsOpen;

        /// <summary>O item no chão logo à frente do Leon que dá para pegar ([E] Take).</summary>
        private GrabbableObject FindPickup()
        {
            var feet = Player.transform.position;
            var fwd = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
            var chest = feet + Vector3.up * 1.2f;
            GrabbableObject best = null;
            float bestScore = float.MaxValue;
            foreach (var col in Physics.OverlapSphere(feet + fwd * 0.7f + Vector3.up * 0.6f, 1.1f, 1 << 6, QueryTriggerInteraction.Collide))
            {
                var g = col.GetComponentInParent<GrabbableObject>();
                if (g == null || !g.grabbable || g.isHeld || g.isHeldByEnemy || g.deactivated || g.isPocketed || g == WornJacket)
                {
                    continue;
                }
                var to = g.transform.position - feet;
                to.y = 0f;
                float dist = to.magnitude;
                float facing = dist > 0.05f ? Vector3.Dot(fwd, to / dist) : 1f;
                if (facing < 0.2f)
                {
                    continue;
                }
                var mid = col.bounds.center;
                if (Physics.Linecast(chest, mid, out var block, StartOfRound.Instance.collidersAndRoomMaskAndDefault, QueryTriggerInteraction.Ignore)
                    && block.collider.GetComponentInParent<GrabbableObject>() != g)
                {
                    continue;
                }
                float score = dist - facing * 0.5f;
                if (score < bestScore)
                {
                    bestScore = score;
                    best = g;
                }
            }
            return best;
        }

        /// <summary>Encaixou um item do chão: o jogo pega (rede, dono) e ele vai para a maleta.</summary>
        public void PickUpIntoCase(CaseBoard.Piece piece)
        {
            StartCoroutine(PickUp(piece));
        }

        private System.Collections.IEnumerator PickUp(CaseBoard.Piece piece)
        {
            var item = piece.Item;
            if (Midas.MidasCurse.IsCursed(item) && !item.isHeld)
            {
                // a maleta não protege: encostou, virou ouro
                board.Pieces.Remove(piece);
                Midas.MidasCurse.TurnToGold(Player, "put the cursed " + item.itemProperties.itemName + " in the case");
                yield break;
            }
            int restore = Player.currentlyHeldObjectServer != null ? Player.currentItemSlot : 255;
            if (!Items.TakeOffHold.GrabIntoInventory(Player, item))
            {
                board.Pieces.Remove(piece);
                World.Hints.Note("Can't take that now");
                yield break;
            }
            for (float t = 0f; t < 4f; t += Time.deltaTime)
            {
                yield return null;
                if (item != null && item.isHeld && item.playerHeldBy == Player && Player.currentlyHeldObjectServer == item && !Player.isGrabbingObjectAnimation)
                {
                    LeonCase.SendStash(Player, item, restore);
                    Plugin.Log.LogInfo($"Leon put {item.itemProperties.itemName} in the case at {piece.X},{piece.Y} ({piece.SizeX}x{piece.SizeY}).");
                    yield break;
                }
                if (item == null || t > 0.3f && !Player.isGrabbingObjectAnimation && Player.currentlyHeldObjectServer != item)
                {
                    break;
                }
            }
            board.Pieces.Remove(piece);
            World.Hints.Note("Someone else got it first");
        }

        /// <summary>[E] na maleta: o item vai para a mão (o que estava na mão é guardado antes, se couber).</summary>
        public bool HoldFromCase(CaseBoard.Piece piece)
        {
            var current = Player.currentlyHeldObjectServer;
            int slot;
            if (current != null)
            {
                var info = ItemIcons.Get(current);
                if (!board.FindSpot(info.W, info.H, out int x, out int y, out bool rotated))
                {
                    World.Hints.Note($"No room for {current.itemProperties.itemName}");
                    return false;
                }
                board.Pieces.Add(new CaseBoard.Piece { Item = current, X = x, Y = y, W = info.W, H = info.H, Rotated = rotated });
                LeonCase.SendStash(Player, current);
                slot = Player.currentItemSlot < Player.ItemSlots.Length ? Player.currentItemSlot : LeonCase.FreeSlot(Player, false);
            }
            else
            {
                slot = LeonCase.FreeSlot(Player);
            }
            if (slot < 0)
            {
                World.Hints.Note("Hands full");
                return false;
            }
            LeonCase.SendHold(Player, piece.Item, slot);
            return true;
        }

        /// <summary>[G] na maleta: larga aos pés do Leon.</summary>
        public void DropFromCase(GrabbableObject item)
        {
            LeonCase.SendDrop(Player, item);
        }

        /// <summary>Vestiu a jaqueta: o que o funcionário carregava entra na maleta (o que não couber cai).</summary>
        private System.Collections.IEnumerator StashStartingItems()
        {
            // um quadro: a jaqueta sai da mão (PutOn chama DiscardHeldObject depois do Begin)
            yield return null;
            yield return null;
            var items = new List<GrabbableObject>(Player.ItemSlots);
            items.Add(Player.ItemOnlySlot);
            foreach (var item in items)
            {
                if (item == null || item == WornJacket || board.Find(item) != null)
                {
                    continue;
                }
                var info = ItemIcons.Get(item);
                if (board.FindSpot(info.W, info.H, out int x, out int y, out bool rotated))
                {
                    board.Pieces.Add(new CaseBoard.Piece { Item = item, X = x, Y = y, W = info.W, H = info.H, Rotated = rotated });
                    LeonCase.SendStash(Player, item);
                }
                else
                {
                    LeonCase.SendDrop(Player, item);
                    World.Hints.Note($"No room: dropped {item.itemProperties.itemName}");
                }
            }
        }

        /// <summary>
        /// Tirou a jaqueta: a maleta vai para os slots do jogo (o utilitário fica livre para a jaqueta); o que
        /// não couber cai aos pés. Morto, o DropAllHeldItems do jogo já derrubou tudo (LeonCase).
        /// </summary>
        private void EmptyCase()
        {
            var items = new List<GrabbableObject>(LeonCase.Items(Player));
            board.Pieces.Clear();
            if (Player == null || Player.isPlayerDead || items.Count == 0)
            {
                return;
            }
            var taken = new bool[Player.ItemSlots.Length];
            int dropped = 0;
            int NextSlot()
            {
                for (int i = 0; i < Player.ItemSlots.Length; i++)
                {
                    if (Player.ItemSlots[i] == null && !taken[i])
                    {
                        taken[i] = true;
                        return i;
                    }
                }
                return -1;
            }
            // no jogo um item de duas mãos nunca fica no bolso (segurando um, não dá para trocar de slot nem
            // pegar outro): só um sai da maleta, direto para a mão; os outros caem
            GrabbableObject twoHanded = null;
            int twoHandedSlot = -1;
            foreach (var item in items)
            {
                if (item == null || !item.itemProperties.twoHanded)
                {
                    continue;
                }
                if (twoHanded == null && (twoHandedSlot = NextSlot()) >= 0)
                {
                    twoHanded = item;
                    continue;
                }
                LeonCase.SendDrop(Player, item);
                dropped++;
            }
            foreach (var item in items)
            {
                if (item == null || item.itemProperties.twoHanded)
                {
                    continue;
                }
                int slot = NextSlot();
                if (slot >= 0)
                {
                    LeonCase.SendToSlot(Player, item, slot);
                }
                else
                {
                    LeonCase.SendDrop(Player, item);
                    dropped++;
                }
            }
            if (twoHanded != null)
            {
                Player.StartCoroutine(HoldAfterJacket(Player, twoHanded, twoHandedSlot));
            }
            if (dropped > 0)
            {
                World.Hints.Note($"No room: {dropped} item(s) dropped");
            }
        }

        /// <summary>
        /// O item de duas mãos vai para a mão só depois que a jaqueta voltou para o inventário (segurando algo
        /// de duas mãos o jogo não deixa pegar nada). Até lá ele continua na maleta (e cai se o jogador morrer).
        /// </summary>
        private static System.Collections.IEnumerator HoldAfterJacket(PlayerControllerB player, GrabbableObject item, int slot)
        {
            yield return null;
            yield return null;
            for (float t = 0f; t < 2f && player != null && player.isGrabbingObjectAnimation; t += Time.deltaTime)
            {
                yield return null;
            }
            if (player == null || item == null || player.isPlayerDead || !LeonCase.Contains(player, item))
            {
                yield break;
            }
            LeonCase.SendHold(player, item, slot);
            Plugin.Log.LogInfo($"Leon's case: {item.itemProperties.itemName} (two-handed) back in {player.playerUsername}'s hands.");
        }

        private static string JumpKey()
        {
            var action = IngamePlayerSettings.Instance != null && IngamePlayerSettings.Instance.playerInput != null
                ? IngamePlayerSettings.Instance.playerInput.actions.FindAction("Jump") : null;
            string key = action != null ? action.GetBindingDisplayString() : null;
            return string.IsNullOrEmpty(key) ? "Space" : key;
        }

        // ------------------------------------------------------------------
        // Chute e suplex no monstro atordoado (em10KickAction / suplex: animações do em10 no Leon)
        // ------------------------------------------------------------------

        /// <summary>[E] (patch em Interact_performed): chuta ou dá o suplex se houver um monstro atordoado perto.</summary>
        public bool TryContextAction()
        {
            if (CaseOpen)
            {
                return true;
            }
            if (ending || state > State.Turn)
            {
                return false;
            }
            var bowser = Boss.BowserController.Instance;
            if (bowser != null && bowser.LeonCanClimb(Player.transform.position))
            {
                bowser.RequestClimb();
                return true;
            }
            if (!FindStunned(out var enemy, out bool behind))
            {
                // pegar: só quando o jogo não está apontando uma porta/alavanca
                if (pickup != null && Player.hoveringOverTrigger == null)
                {
                    caseUi.OpenTake(pickup);
                    return true;
                }
                return false;
            }
            target = enemy;
            var to = enemy.transform.position - Player.transform.position;
            to.y = 0f;
            if (to.sqrMagnitude > 0.01f)
            {
                yaw = Quaternion.LookRotation(to).eulerAngles.y;
            }
            Enter(behind ? State.Suplex : State.Kick);
            return true;
        }

        private bool FindStunned(out EnemyAI enemy, out bool behind)
        {
            enemy = null;
            behind = false;
            var list = RoundManager.Instance != null ? RoundManager.Instance.SpawnedEnemies : null;
            if (list == null)
            {
                return false;
            }
            float best = KickRange;
            var pos = Player.transform.position;
            var fwd = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
            foreach (var e in list)
            {
                if (e == null || e.isEnemyDead || e.stunNormalizedTimer <= 0f)
                {
                    continue;
                }
                var to = e.transform.position - pos;
                to.y = 0f;
                float d = to.magnitude;
                if (d < best && Vector3.Dot(fwd, to.normalized) > 0.3f)
                {
                    best = d;
                    enemy = e;
                }
            }
            if (enemy != null)
            {
                var toLeon = (pos - enemy.transform.position).normalized;
                behind = Vector3.Dot(enemy.transform.forward, toLeon) < -0.4f;
            }
            return enemy != null;
        }

        private void Action(float dt)
        {
            switch (state)
            {
                case State.Kick:
                    // o pé encontra o alvo por volta do quadro 14
                    if (!hitDone && stateTime >= 14f / 30f)
                    {
                        hitDone = true;
                        MeleeHit(KickRange, 80f, Mathf.Max(1, ModConfig.LeonKickDamage.Value), 3f);
                    }
                    break;
                case State.Suplex:
                    if (!hitDone && stateTime >= 50f / 30f)
                    {
                        hitDone = true;
                        if (target != null && !target.isEnemyDead)
                        {
                            target.HitEnemyOnLocalClient(Mathf.Max(1, ModConfig.LeonSuplexDamage.Value), Vector3.down, Player, playHitSFX: true);
                        }
                    }
                    break;
            }
            if (model.Finished)
            {
                Enter(State.Idle);
            }
        }

        /// <summary>Golpe de perto: monstros num cone à frente; knockback &gt; 0 empurra (como o chute).</summary>
        private void MeleeHit(float range, float coneDeg, int force, float knockback)
        {
            var list = RoundManager.Instance != null ? RoundManager.Instance.SpawnedEnemies : null;
            if (list == null)
            {
                return;
            }
            var pos = Player.transform.position;
            var fwd = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
            float minDot = Mathf.Cos(coneDeg * Mathf.Deg2Rad);
            // a faca (e o chute) rasgam teia de aranha, como a pá
            MarioHazards.BreakWebs(pos + fwd * (range * 0.5f) + Vector3.up * 0.9f, Mathf.Max(0.6f, range * 0.5f), fwd, Player);
            var bowser = Boss.BowserController.Instance;
            if (bowser != null && bowser.MeleeReaches(pos, fwd, range, coneDeg))
            {
                bowser.LeonDamage(knockback > 0f ? 2f : 1f, bowser.transform.position + Vector3.up * 1.5f);
            }
            foreach (var e in list.ToArray())
            {
                if (e == null || e.isEnemyDead)
                {
                    continue;
                }
                var to = e.transform.position - pos;
                to.y = 0f;
                if (to.magnitude > range || Vector3.Dot(fwd, to.normalized) < minDot)
                {
                    continue;
                }
                e.HitEnemyOnLocalClient(force, fwd, Player, playHitSFX: true);
                if (knockback > 0f)
                {
                    EnemyKnockback.Send(e, fwd, knockback, large: false);
                }
            }
        }

        // ------------------------------------------------------------------
        // Dano (patch em DamagePlayer): o Leon cambaleia como no RE4
        // ------------------------------------------------------------------

        public void OnHurt(int damage)
        {
            if (ending || Player.isPlayerDead || state == State.Ladder || state == State.Vault || state == State.Climb || state == State.Ride)
            {
                return;
            }
            Enter(State.Hurt);
            model.Play(damage >= 40 ? "damage_blow" : "damage_normal", 0.05f, loop: false);
        }

        // ------------------------------------------------------------------
        // Integração com o PlayerControllerB (patches)
        // ------------------------------------------------------------------

        /// <summary>Antes do Update do jogador: sem o movimento dele (a escada continua sendo do jogo).</summary>
        public void BeforePlayerUpdate()
        {
            Player.disableMoveInput = !Player.isClimbingLadder;
        }

        /// <summary>Depois do Update do jogador: o Leon gira e anda.</summary>
        public void AfterPlayerUpdate()
        {
            if (ending || Player.isClimbingLadder || Player.inSpecialInteractAnimation)
            {
                return;
            }
            yaw = Mathf.Repeat(yaw, 360f);
            Player.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            // a câmera da cabeça (interagir, monstros, scan) olha para onde o Leon olha; sem mirar, aponta para
            // a escada/porta/alavanca logo à frente (o raio de interação do jogo sai dela, e o Leon não tem
            // mouse livre para apontar: escadas baixas, como a da nave, ficavam abaixo do raio)
            Player.gameplayCamera.transform.localEulerAngles = new Vector3(Aiming ? -pitch : 8f, 0f, 0f);
            if (!Aiming && !CaseOpen && FindTrigger(out var triggerPoint))
            {
                Player.gameplayCamera.transform.rotation = Quaternion.LookRotation(triggerPoint - Player.gameplayCamera.transform.position);
            }
            if (state == State.Vault || state == State.Climb || state == State.Ride)
            {
                // por cima do corrimão / degrau acima o corpo vai pela animação, sem colisão nem queda acumulada
                Player.transform.position = vaultPos;
                Player.fallValue = Player.fallValueUncapped = -7f;
                return;
            }
            if (speed != 0f && Player.thisController.enabled)
            {
                // teia, areia movediça, água: a mesma lentidão do funcionário (o Leon anda com velocidade própria)
                float hinder = Player.isMovementHindered > 0 ? 1f / Mathf.Clamp(Player.hinderedMultiplier, 1f, 4f) : 1f;
                Player.thisController.Move(Player.transform.forward * (speed * hinder * Time.deltaTime));
            }
        }

        // a máscara do raio de interação do jogo (PlayerControllerB.interactableObjectsMask)
        private const int InteractMask = 1073742656;
        private readonly Collider[] triggerHits = new Collider[16];

        /// <summary>O gatilho (InteractTrigger) mais perto na frente do Leon, visível da cabeça; o ponto dele mais perto da cabeça.</summary>
        private bool FindTrigger(out Vector3 point)
        {
            point = default;
            var feet = Player.transform.position;
            var fwd = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
            var eye = Player.gameplayCamera.transform.position;
            int n = Physics.OverlapSphereNonAlloc(feet + fwd * 0.8f + Vector3.up * 1f, 1.3f, triggerHits, InteractMask, QueryTriggerInteraction.Collide);
            float best = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                var col = triggerHits[i];
                if (!col.CompareTag("InteractTrigger") || col.gameObject.layer == 8 || col.gameObject.layer == 30)
                {
                    continue;
                }
                // o jogo pega o componente do transform do raio (o dono do Rigidbody, se houver)
                var trigger = (col.attachedRigidbody != null ? col.attachedRigidbody.transform : col.transform).GetComponent<InteractTrigger>();
                if (trigger == null || !trigger.interactable)
                {
                    continue;
                }
                var p = col.ClosestPoint(eye);
                if ((p - eye).sqrMagnitude < 0.0001f)
                {
                    p = col.bounds.center;
                }
                var to = p - feet;
                to.y = 0f;
                float dist = to.magnitude;
                float facing = dist > 0.05f ? Vector3.Dot(fwd, to / dist) : 1f;
                if (facing < 0.4f || dist > 2.2f)
                {
                    continue;
                }
                float score = dist - facing;
                if (score < best)
                {
                    best = score;
                    point = p;
                }
            }
            return best < float.MaxValue;
        }

        public void OnGameTeleport()
        {
            if (model != null)
            {
                model.transform.position = Player.transform.position;
            }
        }

        // ------------------------------------------------------------------
        // Desenho, câmera, passos
        // ------------------------------------------------------------------

        private void LateUpdate()
        {
            if (ending || model == null)
            {
                return;
            }
            model.transform.SetPositionAndRotation(Player.transform.position, Quaternion.Euler(0f, yaw, 0f));
            model.ResetRoot();
            // câmera por cima do ombro direito (mais perto mirando), como a câmera de ombro do RE4
            var pivot = Player.transform.position + Vector3.up * 1.55f;
            var view = Quaternion.Euler(Aiming ? -pitch : 10f, yaw, 0f);
            var offset = Aiming ? new Vector3(0.45f, 0.1f, -0.95f) : new Vector3(0.55f, 0.15f, -1.75f);
            cam.FollowShoulder(pivot, view, offset);
            if (model.RightHand != null)
            {
                MarioHands.Set(Player, model.RightHand.position, yaw);
            }
            if (state == State.Aim || state == State.Fire)
            {
                AimRay(out var muzzle, out var point);
                LeonFx.SetLaser(laser, muzzle, point);
            }
            else
            {
                LeonFx.SetLaser(laser, Vector3.zero, Vector3.zero);
            }
        }

        /// <summary>Passos no ritmo da animação, com o barulho dos passos do jogo (os monstros escutam).</summary>
        private void Footsteps()
        {
            float interval = state == State.Walk ? 0.533f : state == State.Run ? 0.367f : state == State.Back ? 0.383f : 0f;
            if (interval <= 0f || Time.time < nextStep)
            {
                return;
            }
            nextStep = Time.time + interval;
            bool running = state == State.Run;
            bool inShip = Player.isInHangarShipRoom && StartOfRound.Instance.hangarDoorsClosed;
            RoundManager.Instance.PlayAudibleNoise(Player.transform.position, running ? 22f : 17f, running ? 0.6f : 0.4f, 0, inShip, 6);
            Player.PlayFootstepSound();
        }
    }
}

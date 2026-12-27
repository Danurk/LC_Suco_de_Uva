using BowserMod.Assets;
using BowserMod.World;
using UnityEngine;

namespace BowserMod.Boss
{
    /// <summary>Os objetos de fogo do Bowser (bowser_flame.inc.c e flame.inc.c).</summary>
    internal enum FlameKind
    {
        /// <summary>bhvFlameMovingForwardGrowing: o bafo de fogo.</summary>
        Growing,
        /// <summary>bhvFlameBowser: cai, pousa, queima um tempo e encolhe.</summary>
        Floor,
        /// <summary>bhvFlameLargeBurningOut: igual, maior (das chamas vermelhas que caem do céu).</summary>
        LargeBurningOut,
        /// <summary>bhvSmallPiranhaFlame: a bola de fogo do "cuspir no chão", que persegue o jogador.</summary>
        Spit,
        /// <summary>bhvBlueBowserFlame: sobe do bafo para o céu e se divide.</summary>
        SkyBurst,
        /// <summary>bhvFlameFloatingLanding: desce flutuando; vira fogueira (vermelha) ou grupo azul.</summary>
        Floating,
        /// <summary>bhvBlueFlamesGroup: solta chamas azuis quicando em três direções.</summary>
        BlueGroup,
        /// <summary>bhvFlameBouncing: chama azul que quica pela arena.</summary>
        Bouncing,
        /// <summary>bhvFlyguyFlame: faísca que fica para trás da bola de fogo (só visual).</summary>
        Ember,
    }

    /// <summary>
    /// Uma chama. Cada cliente simula as suas a partir da pose do Bowser e só testa colisão com o
    /// próprio jogador (o dano no Lethal Company é sempre local). Lógica a 30 fps, em unidades SM64.
    /// Cada chama tem o próprio gerador aleatório, semeado pelo host, então as chamas de um
    /// ataque saem iguais em todo cliente.
    /// </summary>
    internal class BowserFlame : MonoBehaviour
    {
        private const float QuadSize = 50f; // o quad da chama vai de -25 a 25
        private const float MarioRadius = 37f;
        private const float DefaultDrag = 10f;
        private static float lastDamageTime;

        private FlameKind kind;
        private int param;
        private bool blue;
        private System.Random rng;

        private Vector3 pos;
        private int yaw;
        private int pitch;
        private float velY;
        private float forwardVel;
        private float gravity;
        private float bounciness = -0.7f;
        private float drag = DefaultDrag;
        private float scale;
        private int timer;
        private int animState;
        private int swayOffset;
        private int action;
        private bool onGround;
        private bool landed;

        // Spit
        private float startSpeed;
        private float endSpeed;
        private float traveled;
        private int nextEmber;

        // BlueGroup
        private float nextScale;

        private float accumulator;
        private MeshRenderer quad;

        // ------------------------------------------------------------------
        // Criação
        // ------------------------------------------------------------------

        public static void SpawnGrowing(Vector3 smPos, int yaw, int pitch, Transform parent)
        {
            var f = Make(FlameKind.Growing, parent, new System.Random());
            f.pos = smPos + new Vector3(f.Range(-80f, 80f), 0f, f.Range(-80f, 80f));
            f.yaw = yaw;
            f.pitch = pitch;
            f.forwardVel = 30f;
            f.scale = 3f;
        }

        /// <summary>obj_spit_fire(0, 200, 180, 7, MODEL_RED_FLAME, 30, 10, 0x1000)</summary>
        public static void SpawnSpit(Vector3 smPos, int yaw, int seed, Transform parent)
        {
            var f = Make(FlameKind.Spit, parent, new System.Random(seed));
            f.pos = smPos;
            f.yaw = yaw;
            f.pitch = 0x1000;
            f.scale = 7f;
            f.startSpeed = 30f;
            f.endSpeed = 10f;
            f.gravity = 0f;
            f.bounciness = -0.5f;
            f.nextEmber = 8 + f.rng.Next(8);
        }

        /// <summary>bhv_blue_bowser_flame_init: param 0 vira 3 chamas vermelhas, 1 vira 2 azuis.</summary>
        public static void SpawnSkyBurst(Vector3 smPos, int yaw, int param, int seed, Transform parent)
        {
            var f = Make(FlameKind.SkyBurst, parent, new System.Random(seed));
            f.param = param;
            f.pos = smPos + new Vector3(f.Range(-80f, 80f), 0f, f.Range(-80f, 80f));
            f.yaw = yaw;
            f.velY = 7f;
            f.forwardVel = 35f;
            f.scale = 3f;
            f.gravity = 1f;
            f.swayOffset = f.rng.Next(64);
        }

        private BowserFlame Child(FlameKind childKind)
        {
            var f = Make(childKind, transform.parent, new System.Random(rng.Next()));
            f.pos = pos;
            f.yaw = yaw;
            return f;
        }

        private static BowserFlame Make(FlameKind kind, Transform parent, System.Random rng)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Destroy(go.GetComponent<Collider>());
            go.name = "BowserMod.Flame." + kind;
            go.transform.SetParent(parent, false);
            var f = go.AddComponent<BowserFlame>();
            f.kind = kind;
            f.rng = rng;
            f.gravity = -4f;
            f.animState = rng.Next(10);
            f.quad = go.GetComponent<MeshRenderer>();
            f.quad.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            f.quad.enabled = kind != FlameKind.BlueGroup;
            return f;
        }

        private float Range(float min, float max) => min + (float)rng.NextDouble() * (max - min);

        private float Rand() => (float)rng.NextDouble();

        // ------------------------------------------------------------------
        // Simulação
        // ------------------------------------------------------------------

        private void Update()
        {
            accumulator += Time.deltaTime;
            while (accumulator >= 1f / Sm64Space.FrameRate)
            {
                accumulator -= 1f / Sm64Space.FrameRate;
                if (!Tick())
                {
                    Destroy(gameObject);
                    return;
                }
                timer++;
                animState++;
            }
            Render();
            CheckLocalPlayer();
        }

        private bool Tick()
        {
            switch (kind)
            {
                case FlameKind.Growing: return TickGrowing();
                case FlameKind.Floor:
                case FlameKind.LargeBurningOut: return TickFloor();
                case FlameKind.Spit: return TickSpit();
                case FlameKind.SkyBurst: return TickSkyBurst();
                case FlameKind.Floating: return TickFloating();
                case FlameKind.BlueGroup: return TickBlueGroup();
                case FlameKind.Bouncing: return TickBouncing();
                case FlameKind.Ember:
                    // bhv_fly_guy_flame_loop: encolhe 0,6 por frame
                    scale -= 0.6f;
                    return scale > 0f;
            }
            return false;
        }

        /// <summary>bhv_flame_moving_forward_growing_loop</summary>
        private bool TickGrowing()
        {
            scale += 0.5f;
            if (pitch > 0x800)
            {
                pitch -= 0x200;
            }
            float c = Sm64Space.Coss(pitch);
            pos.x += forwardVel * Sm64Space.Sins(yaw) * c;
            pos.y -= forwardVel * Sm64Space.Sins(pitch);
            pos.z += forwardVel * Sm64Space.Coss(yaw) * c;
            if (scale > 30f)
            {
                return false;
            }
            float floorY = BowserController.FindFloor(pos, out bool hasFloor);
            if (hasFloor && pos.y < floorY)
            {
                pos.y = floorY;
                // bhv_flame_bowser_init
                var f = Child(FlameKind.Floor);
                f.yaw = rng.Next(0x10000);
                f.velY = Rand() < 0.2f ? 80f : 20f;
                f.forwardVel = 10f;
                f.gravity = -1f;
                f.scale = Rand() + 1f;
                return false;
            }
            return pos.y > Sm64Space.ArenaFloorY - 3000f;
        }

        /// <summary>bhv_flame_bowser_loop (também a LargeBurningOut)</summary>
        private bool TickFloor()
        {
            if (!MoveStandard(out string floor))
            {
                return false;
            }
            if (velY < -4f)
            {
                velY = -4f;
            }
            if (action == 0)
            {
                Sway();
                if (landed)
                {
                    action = 1;
                    scale = kind == FlameKind.LargeBurningOut ? 8f : Rand() * 2f + 6f;
                    forwardVel = 0f;
                    velY = 0f;
                    gravity = 0f;
                    timer = 0;
                }
                return true;
            }
            if (timer > scale * 10f + 5f)
            {
                scale -= 0.15f;
                if (scale <= 0f)
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>bhv_small_piranha_flame_loop (com BhvParams != 0)</summary>
        private bool TickSpit()
        {
            startSpeed = Mathf.MoveTowards(startSpeed, endSpeed, 0.6f);
            if (startSpeed == endSpeed)
            {
                // já desacelerou: começa a ir atrás do jogador mais próximo
                if (BowserController.NearestPlayerAngle(pos, out int toPlayer))
                {
                    int diff = (short)(toPlayer - yaw);
                    yaw = (yaw + Mathf.Clamp(diff, -0x200, 0x200)) & 0xFFFF;
                }
            }
            // obj_compute_vel_from_move_pitch
            forwardVel = startSpeed * Sm64Space.Coss(pitch);
            velY = -startSpeed * Sm64Space.Sins(pitch);
            if (!MoveStandard(out _))
            {
                return false;
            }
            if (--nextEmber <= 0)
            {
                var e = Child(FlameKind.Ember);
                e.scale = scale;
                nextEmber = 8 + rng.Next(8);
            }
            traveled += startSpeed;
            return traveled <= 1500f;
        }

        /// <summary>bhv_blue_bowser_flame_loop</summary>
        private bool TickSkyBurst()
        {
            if (scale < 16f)
            {
                scale += 0.5f;
            }
            if (!MoveStandard(out _))
            {
                return false;
            }
            if (timer > 20)
            {
                if (param == 0)
                {
                    for (int i = 0; i < 3; i++)
                    {
                        SpawnFloating(0, 5f);
                    }
                }
                else
                {
                    SpawnFloating(1, 8f);
                    SpawnFloating(2, 8f);
                }
                return false;
            }
            return true;
        }

        /// <summary>bhv_flame_floating_landing_init</summary>
        private void SpawnFloating(int p, float s)
        {
            var f = Child(FlameKind.Floating);
            f.param = p;
            f.blue = p != 0;
            f.scale = s;
            f.yaw = f.rng.Next(0x10000);
            f.forwardVel = p != 0 ? f.Rand() * 5f : f.Rand() * 70f;
            f.velY = f.Rand() * 20f;
            f.gravity = -1f;
            f.swayOffset = f.rng.Next(64);
        }

        private static readonly float[] FloatingYLimit = { -8f, -6f, -3f };

        /// <summary>bhv_flame_floating_landing_loop</summary>
        private bool TickFloating()
        {
            if (!MoveStandard(out string floor) || timer > 900 || BowserController.IsLethalSurface(floor) && onGround)
            {
                return false;
            }
            Sway();
            if (velY < FloatingYLimit[param])
            {
                velY = FloatingYLimit[param];
            }
            if (landed)
            {
                if (param == 0)
                {
                    // bhv_flame_large_burning_out_init
                    var f = Child(FlameKind.LargeBurningOut);
                    f.yaw = f.rng.Next(0x10000);
                    f.velY = 10f;
                    f.forwardVel = 0f;
                    f.scale = 7f;
                }
                else
                {
                    var g = Child(FlameKind.BlueGroup);
                    g.blue = true;
                }
                return false;
            }
            return true;
        }

        /// <summary>bhv_blue_flames_group_loop</summary>
        private bool TickBlueGroup()
        {
            if (timer == 0)
            {
                if (BowserController.NearestPlayerAngle(pos, out int toPlayer))
                {
                    yaw = toPlayer;
                }
                nextScale = 5f;
            }
            if (timer >= 16)
            {
                return false;
            }
            if ((timer & 1) == 0)
            {
                for (int i = 0; i < 3; i++)
                {
                    // bhv_flame_bouncing_init
                    var f = Child(FlameKind.Bouncing);
                    f.blue = true;
                    f.yaw = (yaw + i * 0x5555) & 0xFFFF;
                    f.scale = nextScale;
                    f.velY = 30f;
                    f.forwardVel = 20f;
                    f.drag = 0f;
                    f.bounciness = -1f;
                    f.swayOffset = f.rng.Next(64);
                }
                nextScale -= 0.5f;
            }
            return true;
        }

        /// <summary>bhv_flame_bouncing_loop</summary>
        private bool TickBouncing()
        {
            forwardVel = 15f;
            if (!MoveStandard(out string floor) || timer > 300 || BowserController.IsLethalSurface(floor) && onGround)
            {
                return false;
            }
            // some quando chega perto do Bowser (a não ser que ele esteja sendo segurado)
            var b = BowserController.Instance;
            if (b != null && !b.IsHeld)
            {
                var d = b.SmPosition - pos;
                if (d.x * d.x + d.z * d.z < 300f * 300f)
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>bowser_flame_move: balança de um lado para o outro.</summary>
        private void Sway()
        {
            int t = ((swayOffset + timer) & 0x3F) << 10;
            pos.x += Sm64Space.Sins(yaw) * Sm64Space.Sins(t) * 4f;
            pos.z += Sm64Space.Coss(yaw) * Sm64Space.Sins(t) * 4f;
        }

        /// <summary>
        /// cur_obj_move_standard simplificado: gravidade, arrasto, chão e quique; não anda para fora
        /// de beiradas quando está no chão. Devolve false se caiu da arena.
        /// </summary>
        private bool MoveStandard(out string floorSurface)
        {
            forwardVel = drag > 0f ? ApplyDrag(forwardVel, drag) : forwardVel;
            float ix = pos.x + forwardVel * Sm64Space.Sins(yaw);
            float iz = pos.z + forwardVel * Sm64Space.Coss(yaw);
            float floorY = BowserController.FindFloor(pos, out bool hasFloor, out floorSurface, out _);
            float nextFloor = BowserController.FindFloor(new Vector3(ix, pos.y, iz), out bool hasNext, out _, out _);
            if (hasNext)
            {
                // cur_obj_move_xz; a bola de fogo (move_standard(-78)) não liga para beiradas
                float delta = nextFloor - floorY;
                bool edge = kind != FlameKind.Spit && onGround && delta < -50f;
                if (delta < 5f ? !edge : pos.y > nextFloor)
                {
                    pos.x = ix;
                    pos.z = iz;
                    floorY = nextFloor;
                }
            }
            velY += gravity;
            if (velY < -78f)
            {
                velY = -78f;
            }
            pos.y += velY;
            landed = false;
            if (hasFloor && pos.y < floorY)
            {
                landed = !onGround;
                onGround = true;
                pos.y = floorY;
                if (velY < 0f)
                {
                    velY *= bounciness;
                }
            }
            else
            {
                onGround = false;
            }
            return hasFloor && pos.y > Sm64Space.ArenaFloorY - 3000f;
        }

        private static float ApplyDrag(float v, float strength)
        {
            float decel = v * v * (strength * 0.0001f);
            if (v > 0f)
            {
                v -= decel;
                return v < 0.001f ? 0f : v;
            }
            v += decel;
            return v > -0.001f ? 0f : v;
        }

        // ------------------------------------------------------------------
        // Desenho e dano
        // ------------------------------------------------------------------

        private float GraphYOffset
        {
            get
            {
                switch (kind)
                {
                    case FlameKind.Floor:
                    case FlameKind.LargeBurningOut:
                    case FlameKind.Floating:
                        return scale * 14f;
                    case FlameKind.Spit:
                        return scale * 15f;
                    default:
                        return 0f;
                }
            }
        }

        private void Render()
        {
            if (kind == FlameKind.BlueGroup)
            {
                return;
            }
            var cam = StartOfRound.Instance != null ? StartOfRound.Instance.activeCamera : Camera.main;
            float size = QuadSize * Mathf.Max(0f, scale) * Sm64Space.Scale;
            transform.position = Sm64Space.ToWorld(pos + Vector3.up * GraphYOffset);
            transform.localScale = new Vector3(size, size, size);
            if (cam != null)
            {
                transform.rotation = Quaternion.LookRotation(cam.transform.forward, cam.transform.up);
            }
            // ANIMATE_TEXTURE(oAnimState, 2): troca de quadro a cada 2 frames
            var mats = blue ? ModAssets.BlueFlameMaterials : ModAssets.RedFlameMaterials;
            quad.sharedMaterial = mats[(animState / 2) & 7];
        }

        /// <summary>Hitbox do SM64 (raio, altura, deslocamento para baixo), já escalada; false se não machuca.</summary>
        private bool Hitbox(out float radius, out float height, out float down)
        {
            radius = height = down = 0f;
            switch (kind)
            {
                case FlameKind.Growing:
                case FlameKind.SkyBurst:
                case FlameKind.Bouncing:
                    // sGrowingBowserFlameHitbox
                    radius = 10f * scale;
                    height = 40f * scale;
                    down = 20f * scale;
                    return true;
                case FlameKind.Floor:
                case FlameKind.LargeBurningOut:
                    // sBowserFlameHitbox, só depois de pousar; a chama é desenhada acima do ponto
                    if (action == 0)
                    {
                        return false;
                    }
                    radius = 10f * scale;
                    height = 40f * scale + GraphYOffset;
                    return true;
                case FlameKind.Spit:
                    // sPiranhaPlantFireHitbox
                    radius = 10f * scale;
                    height = 20f * scale + GraphYOffset;
                    down = 10f * scale;
                    return true;
                default:
                    return false;
            }
        }

        private void CheckLocalPlayer()
        {
            if (Time.time - lastDamageTime < 0.6f || !Hitbox(out float radius, out float height, out float down))
            {
                return;
            }
            var p = PlayerWarp.Local;
            if (p == null || p.isPlayerDead || !Sm64Space.IsInArena(p.transform.position))
            {
                return;
            }
            var ps = Sm64Space.ToSm64(p.transform.position);
            float r = radius + MarioRadius;
            float bottom = pos.y - down;
            float top = bottom + height;
            float dx = ps.x - pos.x, dz = ps.z - pos.z;
            if (dx * dx + dz * dz > r * r || ps.y + 160f < bottom || ps.y > top)
            {
                return;
            }
            lastDamageTime = Time.time;
            p.DamagePlayer(ModConfig.FlameDamage.Value, causeOfDeath: CauseOfDeath.Burning);
            var away = new Vector3(dx, 0f, dz).normalized;
            p.externalForceAutoFade += new Vector3(-away.x, 0f, away.z) * 6f + Vector3.up * 3f;
        }
    }
}

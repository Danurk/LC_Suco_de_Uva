using System.Collections.Generic;
using GameNetcodeStuff;
using UnityEngine;

namespace BowserMod.Mario
{
    /// <summary>Algo do mod que não é um EnemyAI do jogo, mas em que o Mario também bate (os aldeões de 104 Pueblo).</summary>
    internal interface IMarioTarget
    {
        bool Standing { get; }
        Bounds Body { get; }
        string Name { get; }
        void Struck(int force, Vector3 direction, PlayerControllerB who);
    }

    /// <summary>
    /// Golpes do Mario nos monstros do Lethal. A cada tick, a hitbox do Mario (o cilindro do SM64:
    /// raio 37, altura 160) é testada contra a de cada monstro; encostando, o libsm64 decide como no
    /// jogo original se aquilo é um ataque (soco ou chute na frente, pisão caindo por cima, ground
    /// pound, rasteira, mergulho...) e aplica o quique/recuo do Mario. O dano vira um golpe do jogo
    /// (HitEnemyOnLocalClient, o mesmo caminho da pá), então funciona igual no multiplayer.
    /// </summary>
    internal static class MarioCombat
    {
        /// <summary>Quem mais o Mario pode acertar; cada um se inscreve sozinho.</summary>
        public static readonly List<IMarioTarget> Others = new List<IMarioTarget>();
        private static readonly Dictionary<IMarioTarget, float> lastStruck = new Dictionary<IMarioTarget, float>();

        // bits devolvidos por sm64_mario_attack_kind (INT_* do interaction.c)
        private const uint GroundPoundOrTwirl = 0x01;
        private const uint Punch = 0x02;
        private const uint Kick = 0x04;
        private const uint Trip = 0x08;
        private const uint SlideKick = 0x10;
        private const uint FastAttack = 0x20;
        private const uint Stomp = 0x40;

        private const float MarioRadius = 37f;
        private const float MarioHeight = 160f;
        /// <summary>Um golpe acerta o mesmo monstro uma vez só (o SM64 não tem isso: lá o inimigo morre).</summary>
        private const float HitCooldown = 0.35f;

        // o SM64 só conta o soco encostando num objeto pequeno, nuns poucos frames e olhando para ele: contra os
        // monstros do Lethal quase nunca acertava. Durante essas ações, o golpe alcança até aqui à frente do Mario
        private const uint ActPunching = 0x00800380;
        private const uint ActMovePunching = 0x00800457;
        private const uint ActJumpKick = 0x018008AC;
        private const float MeleeReach = 0.9f;
        private const float MeleeConeCos = 0.34f; // 70 graus para cada lado
        // o jogo só marca a garra do Old Bird como corpo (alta e uns 2,5 m à frente): do chão o Mario nunca o alcançava
        private static readonly Vector3 OldBirdBody = new Vector3(2.4f, 5f, 2.4f);
        private const float StunRepeat = 3f;

        private static readonly Dictionary<EnemyAI, float> lastStun = new Dictionary<EnemyAI, float>();
        private static readonly Dictionary<EnemyAI, int> fullHealth = new Dictionary<EnemyAI, int>();

        private static readonly Dictionary<EnemyAI, float> lastHit = new Dictionary<EnemyAI, float>();
        private static readonly Dictionary<EnemyAI, Collider[]> colliders = new Dictionary<EnemyAI, Collider[]>();
        // altura dos pés no tick anterior: o ground pound só achata quem foi pego por cima
        private static float prevFeetY = float.MinValue;
        private const float FromAboveMargin = 0.3f;

        public static void Reset()
        {
            lastHit.Clear();
            lastStruck.Clear();
            lastStun.Clear();
            fullHealth.Clear();
            colliders.Clear();
            prevFeetY = float.MinValue;
        }

        /// <summary>Depois de cada tick do Mario local.</summary>
        public static void Tick(int marioId, PlayerControllerB player, Vector3 marioWorld, uint action, float faceAngle)
        {
            bool melee = action == ActPunching || action == ActMovePunching || action == ActJumpKick;
            var facing = Quaternion.Euler(0f, MarioRuntime.FaceAngleToYaw(faceAngle), 0f) * Vector3.forward;
            var enemies = RoundManager.Instance != null ? RoundManager.Instance.SpawnedEnemies : null;
            float feetBefore = prevFeetY;
            prevFeetY = marioWorld.y;
            if (player != null && Others.Count > 0)
            {
                Strike(marioId, player, marioWorld, action, melee, facing);
            }
            if (enemies == null || player == null)
            {
                return;
            }
            float radius = MarioRadius * MarioRuntime.Scale;
            float height = MarioHeight * MarioRuntime.Scale;
            for (int i = 0; i < enemies.Count; i++)
            {
                var enemy = enemies[i];
                if (enemy == null || enemy.isEnemyDead || !TryBounds(enemy, out var b))
                {
                    continue;
                }
                if (lastHit.TryGetValue(enemy, out float t) && Time.time - t < HitCooldown)
                {
                    continue;
                }
                if (enemy is RadMechAI)
                {
                    bool atClaw = marioWorld.y <= b.max.y && marioWorld.y + height >= b.min.y &&
                        new Vector2(b.center.x - marioWorld.x, b.center.z - marioWorld.z).magnitude <= radius + Mathf.Max(b.extents.x, b.extents.z);
                    if (!atClaw)
                    {
                        b = new Bounds(enemy.transform.position + Vector3.up * (OldBirdBody.y / 2f), OldBirdBody);
                    }
                }
                // sobreposição dos cilindros, como detect_object_hitbox_overlap do SM64
                float enemyRadius = Mathf.Max(b.extents.x, b.extents.z);
                var d = new Vector2(b.center.x - marioWorld.x, b.center.z - marioWorld.z);
                float gap = d.magnitude - radius - enemyRadius;
                bool inHeight = marioWorld.y <= b.max.y && marioWorld.y + height >= b.min.y;
                bool touching = gap <= 0f && inHeight;
                bool meleeHit = melee && inHeight && (touching ||
                    (gap <= MeleeReach && Vector3.Dot(facing, new Vector3(d.x, 0f, d.y).normalized) >= MeleeConeCos));
                if (!touching && !meleeHit)
                {
                    continue;
                }
                // posição do "objeto" no SM64: o pé do monstro (o pisão vale com o Mario acima disso, caindo)
                var p = MarioRuntime.ToSm64(new Vector3(b.center.x, b.min.y, b.center.z));
                uint kind = LibSm64.sm64_mario_attack_kind(marioId, p.x, p.y, p.z, b.size.y / MarioRuntime.Scale);
                if (kind == 0 && meleeHit)
                {
                    kind = action == ActJumpKick ? Kick : Punch;
                }
                if (kind == 0)
                {
                    continue;
                }
                lastHit[enemy] = Time.time;
                MarioPlayer.Local?.GrantHitShield();
                // ground pound caindo por cima de um monstro pequeno: achatado como um Goomba
                if ((kind & GroundPoundOrTwirl) != 0 && feetBefore >= b.max.y - FromAboveMargin &&
                    b.size.y <= ModConfig.MarioSquishMaxHeight.Value)
                {
                    EnemySquish.Send(enemy, player);
                    Plugin.Log.LogInfo($"Mario squished {enemy.enemyType.enemyName} with a ground pound ({b.size.y:F1} m tall).");
                    continue;
                }
                int force = Force(kind, enemy);
                var dir = new Vector3(d.x, 0f, d.y);
                dir = dir.sqrMagnitude > 0.0001f ? dir.normalized : player.transform.forward;
                if ((kind & Stomp) != 0)
                {
                    dir = Vector3.down;
                }
                enemy.HitEnemyOnLocalClient(force, dir, player, playHitSFX: true);
                if (enemy is RadMechAI)
                {
                    OldBirdBreak.Hit(enemy, (kind & GroundPoundOrTwirl) != 0 ? 2 : 1);
                }
                Push(enemy, kind, dir, b.size.y);
                Plugin.Log.LogInfo($"Mario hit {enemy.enemyType.enemyName} ({Describe(kind)}, force {force}).");
            }
        }

        /// <summary>O mesmo teste de golpe, para o que não é um EnemyAI.</summary>
        private static void Strike(int marioId, PlayerControllerB player, Vector3 marioWorld, uint action, bool melee, Vector3 facing)
        {
            float height = MarioHeight * MarioRuntime.Scale;
            for (int i = Others.Count - 1; i >= 0; i--)
            {
                var o = Others[i];
                if (!o.Standing || (lastStruck.TryGetValue(o, out float t) && Time.time - t < HitCooldown))
                {
                    continue;
                }
                var b = o.Body;
                var d = new Vector2(b.center.x - marioWorld.x, b.center.z - marioWorld.z);
                float gap = d.magnitude - MarioRadius * MarioRuntime.Scale - Mathf.Max(b.extents.x, b.extents.z);
                bool inHeight = marioWorld.y <= b.max.y && marioWorld.y + height >= b.min.y, touching = gap <= 0f && inHeight;
                bool meleeHit = melee && inHeight && (touching || (gap <= MeleeReach && Vector3.Dot(facing, new Vector3(d.x, 0f, d.y).normalized) >= MeleeConeCos));
                if (!touching && !meleeHit)
                {
                    continue;
                }
                var p = MarioRuntime.ToSm64(new Vector3(b.center.x, b.min.y, b.center.z));
                uint kind = LibSm64.sm64_mario_attack_kind(marioId, p.x, p.y, p.z, b.size.y / MarioRuntime.Scale);
                if (kind == 0 && meleeHit)
                {
                    kind = action == ActJumpKick ? Kick : Punch;
                }
                if (kind == 0)
                {
                    continue;
                }
                lastStruck[o] = Time.time;
                MarioPlayer.Local?.GrantHitShield();
                int force = Mathf.Max(1, ModConfig.MarioHitForce.Value) * ((kind & GroundPoundOrTwirl) != 0 ? 2 : 1);
                var dir = new Vector3(d.x, 0f, d.y);
                o.Struck(force, dir.sqrMagnitude > 0.0001f ? dir.normalized : player.transform.forward, player);
                Plugin.Log.LogInfo($"Mario hit {o.Name} ({Describe(kind)}, force {force}).");
            }
        }

        /// <summary>
        /// Soco, chute, rasteira e mergulho empurram o monstro para longe do Mario (os grandes, menos);
        /// pisão e ground pound só fazem o som (o monstro é amassado, não empurrado).
        /// </summary>
        private static void Push(EnemyAI enemy, uint kind, Vector3 dir, float enemyHeight)
        {
            bool fromAbove = (kind & (Stomp | GroundPoundOrTwirl)) != 0;
            float size = Mathf.Clamp(1.6f / Mathf.Max(enemyHeight, 0.1f), 0.2f, 1f);
            float distance = fromAbove ? 0f : Mathf.Max(0f, ModConfig.MarioHitKnockback.Value) * size;
            // um instante atordoado para o golpe seguinte entrar; o mesmo monstro não fica preso nisso
            float stun = 0f;
            if (!lastStun.TryGetValue(enemy, out float t) || Time.time - t >= StunRepeat)
            {
                lastStun[enemy] = Time.time;
                stun = Mathf.Max(0f, ModConfig.MarioHitStun.Value) * size;
            }
            EnemyKnockback.Send(enemy, dir, distance, large: enemyHeight > 3f, stun);
        }

        /// <summary>Força do golpe no Lethal (a pá dá 1). O ground pound, o golpe mais lento, vale dobrado.</summary>
        private static int Force(uint kind, EnemyAI enemy)
        {
            int baseForce = Mathf.Max(1, ModConfig.MarioHitForce.Value);
            // o cachorro e o gigante caem em poucos golpes, seja qual for a vida deles
            int hits = enemy is MouthDogAI ? ModConfig.MarioDogHits.Value : enemy is ForestGiantAI ? ModConfig.MarioGiantHits.Value : 0;
            if (hits > 0)
            {
                if (!fullHealth.TryGetValue(enemy, out int health))
                {
                    health = fullHealth[enemy] = Mathf.Max(1, enemy.enemyHP);
                }
                baseForce = Mathf.Max(baseForce, Mathf.CeilToInt(health / (float)hits));
            }
            return (kind & GroundPoundOrTwirl) != 0 ? baseForce * 2 : baseForce;
        }

        private static string Describe(uint kind)
        {
            if ((kind & GroundPoundOrTwirl) != 0) return "ground pound";
            if ((kind & Stomp) != 0) return "stomp";
            if ((kind & Kick) != 0) return "kick";
            if ((kind & Punch) != 0) return "punch";
            if ((kind & Trip) != 0) return "sweep kick";
            if ((kind & SlideKick) != 0) return "slide kick";
            if ((kind & FastAttack) != 0) return "dive";
            return "attack";
        }

        /// <summary>Caixa dos colliders que o jogo usa para o monstro encostar no jogador.</summary>
        private static bool TryBounds(EnemyAI enemy, out Bounds bounds)
        {
            bounds = default;
            if (!colliders.TryGetValue(enemy, out var list))
            {
                var detect = enemy.GetComponentsInChildren<EnemyAICollisionDetect>();
                var found = new List<Collider>();
                foreach (var c in detect)
                {
                    var col = c.GetComponent<Collider>();
                    if (col != null)
                    {
                        found.Add(col);
                    }
                }
                list = found.ToArray();
                colliders[enemy] = list;
            }
            bool any = false;
            foreach (var col in list)
            {
                if (col == null || !col.enabled || !col.gameObject.activeInHierarchy)
                {
                    continue;
                }
                if (!any)
                {
                    bounds = col.bounds;
                    any = true;
                }
                else
                {
                    bounds.Encapsulate(col.bounds);
                }
            }
            return any;
        }
    }
}

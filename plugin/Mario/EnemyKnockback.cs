using BowserMod.Assets;
using Unity.Netcode;
using UnityEngine;

namespace BowserMod.Mario
{
    /// <summary>
    /// Golpes do Mario empurram o monstro para trás com o som do Bully do SM64 (o inimigo que lá não
    /// morre com um soco, só desliza para trás). Quem acertou avisa o host, que repassa a todos: cada
    /// um toca o som no monstro, e só o dono do monstro (quem move o NavMeshAgent dele) faz o empurrão;
    /// a posição nova vai pela rede do próprio jogo.
    /// </summary>
    internal static class EnemyKnockback
    {
        public static void RegisterMessages()
        {
            Net.On("EPushUp", (s, r) =>
            {
                Read(r, out ulong id, out var dir, out float distance, out bool large, out float stun);
                Net.ToAll("EPush", w => Write(w, id, dir, distance, large, stun));
            });
            Net.On("EPush", (s, r) =>
            {
                Read(r, out ulong id, out var dir, out float distance, out bool large, out float stun);
                Apply(id, dir, distance, large, stun);
            });
        }

        /// <summary>Mario local acertou: dir no chão, distance em metros (0 = só o som), stun em segundos.</summary>
        public static void Send(EnemyAI enemy, Vector3 dir, float distance, bool large, float stun = 0f)
        {
            if (enemy == null || enemy.NetworkObject == null)
            {
                return;
            }
            ulong id = enemy.NetworkObjectId;
            Net.ToHost("EPushUp", w => Write(w, id, dir, distance, large, stun));
        }

        private static void Write(FastBufferWriter w, ulong id, Vector3 dir, float distance, bool large, float stun)
        {
            w.WriteValueSafe(id);
            w.WriteValueSafe(dir);
            w.WriteValueSafe(distance);
            w.WriteValueSafe(large);
            w.WriteValueSafe(stun);
        }

        private static void Read(FastBufferReader r, out ulong id, out Vector3 dir, out float distance, out bool large, out float stun)
        {
            r.ReadValueSafe(out id);
            r.ReadValueSafe(out dir);
            r.ReadValueSafe(out distance);
            r.ReadValueSafe(out large);
            r.ReadValueSafe(out stun);
        }

        private static void Apply(ulong id, Vector3 dir, float distance, bool large, float stun)
        {
            var spawned = Net.Manager != null ? Net.Manager.SpawnManager : null;
            if (spawned == null || !spawned.SpawnedObjects.TryGetValue(id, out var obj) || obj == null)
            {
                return;
            }
            var enemy = obj.GetComponentInChildren<EnemyAI>();
            if (enemy == null || enemy.isEnemyDead)
            {
                return;
            }
            ModAudio.PlayAt(large ? "enemy_hit_large" : "enemy_hit", enemy.transform.position + Vector3.up, 1f, 5f, 40f);
            if (stun > 0f)
            {
                enemy.SetEnemyStunned(true, stun);
            }
            if (enemy.IsOwner && distance > 0.01f)
            {
                var motion = enemy.GetComponent<KnockbackMotion>() ?? enemy.gameObject.AddComponent<KnockbackMotion>();
                motion.Begin(enemy, dir, distance);
            }
        }
    }

    /// <summary>O empurrão no dono do monstro: desliza pelo NavMesh (não atravessa paredes) e freia.</summary>
    internal class KnockbackMotion : MonoBehaviour
    {
        private const float Duration = 0.3f;

        private EnemyAI enemy;
        private Vector3 direction;
        private float distance;
        private float timer = Duration;

        public void Begin(EnemyAI target, Vector3 dir, float meters)
        {
            enemy = target;
            direction = new Vector3(dir.x, 0f, dir.z).normalized;
            distance = meters;
            timer = 0f;
        }

        private void Update()
        {
            if (timer >= Duration)
            {
                return;
            }
            var agent = enemy != null ? enemy.agent : null;
            if (agent == null || !agent.enabled || !agent.isOnNavMesh || enemy.isEnemyDead)
            {
                timer = Duration;
                return;
            }
            float before = Ease(timer / Duration);
            timer = Mathf.Min(Duration, timer + Time.deltaTime);
            agent.Move(direction * (distance * (Ease(timer / Duration) - before)));
        }

        // rápido no começo e freando, como o Bully deslizando
        private static float Ease(float x) => 1f - (1f - x) * (1f - x);
    }
}

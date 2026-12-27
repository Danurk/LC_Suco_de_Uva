using BowserMod.Assets;
using GameNetcodeStuff;
using Unity.Netcode;
using UnityEngine;

namespace BowserMod.Mario
{
    /// <summary>
    /// Ground pound em cima de um monstro pequeno: achatado como um Goomba do SM64 (obj_act_squished:
    /// altura vai a 0,3 em ~5 quadros, largura a 1,7, som OBJ_STOMPED) e, 16 quadros depois, morre com
    /// OBJ_DEFAULT_DEATH. Os que não morrem no Lethal ficam achatados e atordoados um tempo e voltam ao
    /// normal. Quem acertou avisa o host, que repassa a todos: cada um achata o modelo e toca os sons; o
    /// dono do monstro é quem o mata (KillEnemyOnOwnerClient) e todos atordoam, como a granada do jogo.
    /// </summary>
    internal static class EnemySquish
    {
        public static void RegisterMessages()
        {
            Net.On("ESquishUp", (s, r) =>
            {
                Read(r, out ulong id, out byte player);
                if (!Net.IsHost || !Net.Owns(s, player))
                {
                    return;
                }
                Net.ToAll("ESquish", w => Write(w, id, player));
            });
            Net.On("ESquish", (s, r) =>
            {
                Read(r, out ulong id, out byte player);
                Apply(id, player);
            });
        }

        /// <summary>Mario local achatou o monstro.</summary>
        public static void Send(EnemyAI enemy, PlayerControllerB player)
        {
            if (enemy == null || enemy.NetworkObject == null || player == null)
            {
                return;
            }
            ulong id = enemy.NetworkObjectId;
            byte index = (byte)player.playerClientId;
            Net.ToHost("ESquishUp", w => Write(w, id, index));
        }

        private static void Write(FastBufferWriter w, ulong id, byte player)
        {
            w.WriteValueSafe(id);
            w.WriteValueSafe(player);
        }

        private static void Read(FastBufferReader r, out ulong id, out byte player)
        {
            r.ReadValueSafe(out id);
            r.ReadValueSafe(out player);
        }

        private static void Apply(ulong id, byte playerIndex)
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
            var players = StartOfRound.Instance != null ? StartOfRound.Instance.allPlayerScripts : null;
            var by = players != null && playerIndex < players.Length ? players[playerIndex] : null;
            var squash = enemy.GetComponent<SquashedEnemy>() ?? enemy.gameObject.AddComponent<SquashedEnemy>();
            squash.Begin(enemy, by);
        }
    }

    /// <summary>O achatamento em um cliente: escala, sons, atordoamento e (no dono) a morte.</summary>
    internal class SquashedEnemy : MonoBehaviour
    {
        private const float FlatY = 0.3f;
        // approach_f32 de 0,14 da escala por quadro do SM64 (30 por segundo)
        private const float SquashSpeed = 0.14f * 30f;
        private const float DeathDelay = 16f / 30f;
        private const float RecoverSpeed = 4f;

        private EnemyAI enemy;
        private PlayerControllerB by;
        private Vector3 baseScale;
        private bool hasBase;
        private float y = 1f;
        private float timer;
        private bool kills;
        private bool died;
        private float flatUntil;

        public void Begin(EnemyAI target, PlayerControllerB player)
        {
            enemy = target;
            by = player;
            if (!hasBase)
            {
                baseScale = transform.localScale;
                hasBase = true;
            }
            timer = 0f;
            died = false;
            kills = enemy.enemyType != null && enemy.enemyType.canDie;
            float stun = Mathf.Max(0f, ModConfig.MarioSquishStunSeconds.Value);
            flatUntil = kills ? float.MaxValue : stun;
            ModAudio.PlayAt("enemy_stomped", enemy.transform.position + Vector3.up * 0.5f, 1f, 5f, 40f);
            // parado enquanto achata (e, se não morre, pelo tempo do atordoamento)
            enemy.SetEnemyStunned(true, kills ? DeathDelay + 0.2f : stun, by);
            enabled = true;
        }

        private void Update()
        {
            if (enemy == null)
            {
                Destroy(this);
                return;
            }
            timer += Time.deltaTime;
            float target = timer < flatUntil ? FlatY : 1f;
            float speed = target < y ? SquashSpeed : RecoverSpeed;
            y = Mathf.MoveTowards(y, target, speed * Time.deltaTime);
            // como o SM64: a largura cresce o que a altura perde
            float xz = 2f - y;
            transform.localScale = new Vector3(baseScale.x * xz, baseScale.y * y, baseScale.z * xz);

            if (kills && !died && timer >= DeathDelay)
            {
                died = true;
                if (!enemy.isEnemyDead)
                {
                    ModAudio.PlayAt("enemy_death", enemy.transform.position + Vector3.up * 0.5f, 1f, 5f, 40f);
                    enemy.KillEnemyOnOwnerClient();
                }
            }
            // o corpo de quem morreu fica achatado; quem não morre volta e o componente para
            if (!kills && timer >= flatUntil && Mathf.Approximately(y, 1f))
            {
                transform.localScale = baseScale;
                enabled = false;
            }
        }
    }
}

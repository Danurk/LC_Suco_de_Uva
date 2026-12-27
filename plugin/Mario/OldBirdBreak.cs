using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace BowserMod.Mario
{
    /// <summary>
    /// No jogo o Old Bird não tem vida nem morte. Para o Mario, o host conta os golpes e, no último, ele explode
    /// para todos: quem bateu avisa o host, que decide (dois Marios batendo somam).
    /// </summary>
    internal static class OldBirdBreak
    {
        private static readonly Dictionary<ulong, int> hits = new Dictionary<ulong, int>();

        public static void RegisterMessages()
        {
            Net.On("EBirdHit", (s, r) =>
            {
                r.ReadValueSafe(out ulong id);
                r.ReadValueSafe(out int amount);
                hits.TryGetValue(id, out int total);
                total += amount;
                hits[id] = total;
                int need = Mathf.Max(1, ModConfig.MarioOldBirdHits.Value);
                if (total >= need)
                {
                    hits.Remove(id);
                    Net.ToAll("EBirdBreak", w => w.WriteValueSafe(id));
                    return;
                }
                Net.ToAll("EBirdHurt", w =>
                {
                    w.WriteValueSafe(total);
                    w.WriteValueSafe(need);
                });
            });
            // no jogo nada mostra dano no Old Bird: sem isto parecia que os golpes não faziam nada
            Net.On("EBirdHurt", (s, r) =>
            {
                r.ReadValueSafe(out int total);
                r.ReadValueSafe(out int need);
                if (MarioPlayer.Local != null && HUDManager.Instance != null)
                {
                    World.Hints.Note($"Old Bird : {total} / {need}");
                }
            });
            Net.On("EBirdBreak", (s, r) =>
            {
                r.ReadValueSafe(out ulong id);
                Break(id);
            });
        }

        public static void Hit(EnemyAI enemy, int amount)
        {
            if (enemy != null && enemy.NetworkObject != null)
            {
                ulong id = enemy.NetworkObjectId;
                Net.ToHost("EBirdHit", w =>
                {
                    w.WriteValueSafe(id);
                    w.WriteValueSafe(amount);
                });
            }
        }

        private static void Break(ulong id)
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
            enemy.isEnemyDead = true;
            // só a explosão visual: alcance zero, não machuca ninguém
            Landmine.SpawnExplosion(enemy.transform.position + Vector3.up * 2f, spawnExplosionEffect: true, 0f, 0f, 0, 0f);
            Plugin.Log.LogInfo("An Old Bird was destroyed.");
            if (Net.IsHost)
            {
                obj.Despawn();
            }
        }
    }
}

using System;
using System.Collections.Generic;
using GameNetcodeStuff;
using HarmonyLib;
using UnityEngine;

namespace BowserMod.Mario
{
    /// <summary>
    /// Minas terrestres com o Mario. A mina do jogo só reage a OnTriggerEnter/Exit do CharacterController,
    /// mas o Mario move o jogador desligando e religando o controller a cada tick (como o TeleportPlayer),
    /// e com isso o PhysX perde o contato com o gatilho: a mina nunca era pisada. Aqui os pés do Mario são
    /// testados direto contra os gatilhos das minas e as regras do Landmine são repetidas: pisar faz o
    /// clique (PressMineServerRpc), sair de cima explode. Os gatilhos do jogo ignoram o Mario local para
    /// não contar duas vezes.
    /// </summary>
    [HarmonyPatch]
    internal static class MarioLandmines
    {
        private const float RefreshSeconds = 1f;
        // folga em volta do gatilho e altura do segundo ponto testado (canela)
        private const float Padding = 0.08f;
        private const float ShinHeight = 0.35f;

        private static readonly AccessTools.FieldRef<Landmine, float> debounce =
            AccessTools.FieldRefAccess<Landmine, float>("pressMineDebounceTimer");
        private static readonly AccessTools.FieldRef<Landmine, bool> activated =
            AccessTools.FieldRefAccess<Landmine, bool>("mineActivated");
        private static readonly AccessTools.FieldRef<Landmine, bool> localOnMine =
            AccessTools.FieldRefAccess<Landmine, bool>("localPlayerOnMine");
        private static readonly Action<Landmine> explodeByExiting =
            AccessTools.MethodDelegate<Action<Landmine>>(AccessTools.Method(typeof(Landmine), "TriggerMineOnLocalClientByExiting"));

        private static readonly List<Landmine> mines = new List<Landmine>();
        private static readonly Dictionary<Landmine, Collider[]> triggers = new Dictionary<Landmine, Collider[]>();
        private static readonly HashSet<Landmine> onMines = new HashSet<Landmine>();
        private static readonly List<Landmine> left = new List<Landmine>();
        private static float nextRefresh;

        public static void Reset()
        {
            mines.Clear();
            triggers.Clear();
            onMines.Clear();
            nextRefresh = 0f;
        }

        /// <summary>Depois de cada tick do Mario local.</summary>
        public static void Tick(PlayerControllerB player, Vector3 marioWorld)
        {
            if (player == null || player.isPlayerDead)
            {
                return;
            }
            if (Time.time >= nextRefresh)
            {
                nextRefresh = Time.time + RefreshSeconds;
                mines.Clear();
                mines.AddRange(UnityEngine.Object.FindObjectsOfType<Landmine>());
            }
            Vector3 shin = marioWorld + Vector3.up * ShinHeight;
            for (int i = 0; i < mines.Count; i++)
            {
                var mine = mines[i];
                if (mine == null || mine.hasExploded)
                {
                    continue;
                }
                bool inside = Touches(mine, marioWorld) || Touches(mine, shin);
                bool wasInside = onMines.Contains(mine);
                if (inside && !wasInside)
                {
                    onMines.Add(mine);
                    // OnTriggerEnter: com o debounce ativo o jogo ignora a pisada
                    if (debounce(mine) <= 0f)
                    {
                        localOnMine(mine) = true;
                        debounce(mine) = 0.5f;
                        mine.PressMineServerRpc();
                        Plugin.Log.LogInfo("Mario stepped on a landmine.");
                    }
                }
                else if (!inside && wasInside)
                {
                    onMines.Remove(mine);
                    // OnTriggerExit: mina desligada (zap gun, terminal) não explode
                    if (activated(mine))
                    {
                        localOnMine(mine) = false;
                        explodeByExiting(mine);
                        Plugin.Log.LogInfo("Mario stepped off a landmine.");
                    }
                }
            }
            // minas destruídas ou que explodiram por outro motivo
            left.Clear();
            foreach (var mine in onMines)
            {
                if (mine == null || mine.hasExploded)
                {
                    left.Add(mine);
                }
            }
            for (int i = 0; i < left.Count; i++)
            {
                onMines.Remove(left[i]);
            }
        }

        private static bool Touches(Landmine mine, Vector3 point)
        {
            if (!triggers.TryGetValue(mine, out var cols))
            {
                cols = Array.FindAll(mine.GetComponents<Collider>(), c => c.isTrigger);
                triggers[mine] = cols;
                if (cols.Length == 0)
                {
                    // só os do próprio objeto: nos filhos há o gatilho do scan, bem maior que a mina
                    Plugin.Log.LogWarning($"Landmine '{mine.name}' has no trigger collider; Mario can't step on it.");
                }
            }
            for (int i = 0; i < cols.Length; i++)
            {
                var c = cols[i];
                if (c == null || !c.enabled)
                {
                    continue;
                }
                // ClosestPoint devolve o próprio ponto quando ele está dentro do gatilho
                if ((c.ClosestPoint(point) - point).sqrMagnitude <= Padding * Padding)
                {
                    return true;
                }
            }
            return false;
        }

        private static bool IsLocalMarioCollider(Collider other)
        {
            return other != null && other.CompareTag("Player") && MarioPlayer.IsLocalMario(other.GetComponent<PlayerControllerB>());
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(Landmine), "OnTriggerEnter")]
        private static bool BeforeTriggerEnter(Collider other) => !IsLocalMarioCollider(other);

        [HarmonyPrefix]
        [HarmonyPatch(typeof(Landmine), "OnTriggerExit")]
        private static bool BeforeTriggerExit(Collider other) => !IsLocalMarioCollider(other);
    }
}

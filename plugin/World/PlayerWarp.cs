using System;
using BowserMod.Assets;
using GameNetcodeStuff;
using Unity.Netcode;
using UnityEngine;

namespace BowserMod.World
{
    /// <summary>Sons de cano no teleporte (SOUND_MENU_ENTER_PIPE / SOUND_MENU_EXIT_PIPE).</summary>
    [Flags]
    internal enum WarpSound : byte
    {
        None = 0,
        /// <summary>Entra num cano de onde está.</summary>
        EnterPipe = 1,
        /// <summary>Sai de um cano no destino.</summary>
        ExitPipe = 2,
    }

    /// <summary>
    /// Teleporte de jogador entre a facility e a arena. O próprio jogador se teleporta e
    /// avisa o host, que repassa para os outros (mesmo esquema do EntranceTeleport do jogo).
    /// </summary>
    internal static class PlayerWarp
    {
        public static void Register()
        {
            Net.On("Warp", OnWarp);
        }

        public static PlayerControllerB Local => GameNetworkManager.Instance != null ? GameNetworkManager.Instance.localPlayerController : null;

        /// <param name="inside">Destino conta como "dentro da facility" (a arena conta; um cano do lado de fora não).</param>
        /// <param name="sound">Sons de cano; os outros jogadores ouvem na origem e no destino.</param>
        /// <param name="enterAlreadyPlayed">O som de entrar já tocou para o jogador local (ver ArenaManager.LeaveArena).</param>
        public static void WarpLocal(Vector3 position, float yaw, bool toArena, bool inside, WarpSound sound = WarpSound.None,
            bool enterAlreadyPlayed = false)
        {
            var player = Local;
            if (player == null || player.isPlayerDead)
            {
                return;
            }
            if ((sound & WarpSound.EnterPipe) != 0 && !enterAlreadyPlayed)
            {
                ModAudio.Play2D("pipe_enter");
            }
            if ((sound & WarpSound.ExitPipe) != 0)
            {
                ModAudio.Play2D("pipe_exit");
            }
            Teleport(player, position, yaw, inside);
            if (!toArena && StartOfRound.Instance.occlusionCuller != null)
            {
                // força o culling de salas a procurar a sala certa a partir da nova posição
                StartOfRound.Instance.occlusionCuller.currentTile = null;
            }
            int id = (int)player.playerClientId;
            byte s = (byte)sound;
            Net.ToHost("Warp", w =>
            {
                w.WriteValueSafe(id);
                w.WriteValueSafe(position);
                w.WriteValueSafe(yaw);
                w.WriteValueSafe(inside);
                w.WriteValueSafe(s);
            });
        }

        private static void OnWarp(ulong sender, FastBufferReader r)
        {
            r.ReadValueSafe(out int id);
            r.ReadValueSafe(out Vector3 position);
            r.ReadValueSafe(out float yaw);
            r.ReadValueSafe(out bool inside);
            r.ReadValueSafe(out byte s);
            if (Net.IsHost)
            {
                // repassa para todos menos quem pediu
                Net.ToAll("Warp", w =>
                {
                    w.WriteValueSafe(id);
                    w.WriteValueSafe(position);
                    w.WriteValueSafe(yaw);
                    w.WriteValueSafe(inside);
                    w.WriteValueSafe(s);
                }, except: sender);
                if (sender == Net.LocalId)
                {
                    return;
                }
            }
            var players = StartOfRound.Instance.allPlayerScripts;
            if (id < 0 || id >= players.Length || players[id] == Local)
            {
                return;
            }
            var sound = (WarpSound)s;
            if ((sound & WarpSound.EnterPipe) != 0)
            {
                ModAudio.PlayAt("pipe_enter", players[id].transform.position, 1f, 2f, 30f);
            }
            if ((sound & WarpSound.ExitPipe) != 0)
            {
                ModAudio.PlayAt("pipe_exit", position, 1f, 2f, 30f);
            }
            Teleport(players[id], position, yaw, inside);
        }

        private static void Teleport(PlayerControllerB player, Vector3 position, float yaw, bool inside)
        {
            player.TeleportPlayer(position, withRotation: true, rot: yaw);
            player.isInElevator = false;
            player.isInHangarShipRoom = false;
            // "dentro" desliga sol e clima (TimeOfDay); a arena conta como dentro, um cano lá fora não
            player.isInsideFactory = inside;
            foreach (var item in player.ItemSlots)
            {
                if (item != null)
                {
                    item.isInFactory = inside;
                }
            }
            if (player.ItemOnlySlot != null)
            {
                player.ItemOnlySlot.isInFactory = inside;
            }
            if (player == Local)
            {
                SetLocalAtmosphere(inside);
            }
        }

        /// <summary>
        /// O que os AudioReverbTrigger do jogo fazem ao passar pela porta da facility: dentro, luz interna e
        /// clima da lua desligado; fora, o clima volta. A arena não tem esses gatilhos: entrando por um cano lá
        /// fora, a neblina da lua vinha junto (ela segue o jogador) e a arena ficava escura, com o relógio na tela.
        /// </summary>
        private static void SetLocalAtmosphere(bool inside)
        {
            var tod = TimeOfDay.Instance;
            if (tod == null)
            {
                return;
            }
            tod.insideLighting = inside;
            if (inside)
            {
                tod.DisableAllWeather();
            }
            else if (tod.currentLevelWeather != LevelWeatherType.None && (int)tod.currentLevelWeather < tod.effects.Length)
            {
                tod.effects[(int)tod.currentLevelWeather].effectEnabled = true;
            }
        }
    }
}

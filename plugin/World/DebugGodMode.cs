using GameNetcodeStuff;
using HarmonyLib;
using UnityEngine;
using UnityEngine.InputSystem;

namespace BowserMod.World
{
    /// <summary>
    /// Teste: voa atravessando tudo, sem morrer, para observar os monstros. O movimento do jogo fica desligado e a
    /// posição é trocada depois do Update do jogador, como no Mario. Com [Debug] GodModeUnseen os monstros nem
    /// olham para você; desligado, eles caçam normalmente e os golpes não fazem nada.
    /// </summary>
    [HarmonyPatch]
    internal static class DebugGodMode
    {
        private const float Speed = 9f, FastSpeed = 30f;

        public static bool Active { get; private set; }

        private static Vector3 position;

        public static void Toggle(PlayerControllerB p)
        {
            if (!Active && (Mario.MarioPlayer.IsLocalMario(p) || Leon.LeonPlayer.IsLocalLeon(p)))
            {
                HUDManager.Instance.DisplayTip("God mode", "Take off the cap or badge first.");
                return;
            }
            Active = !Active;
            StartOfRound.Instance.allowLocalPlayerDeath = !Active;
            p.disableMoveInput = false;
            HUDManager.Instance.DisplayTip("God mode", Active ? "On: WASD to fly, Space up, Ctrl down, Shift fast." : "Off.");
            Plugin.Log.LogInfo($"God mode {(Active ? "on" : "off")}.");
        }

        public static void BeforePlayerUpdate(PlayerControllerB p)
        {
            // lê daqui e não de um valor guardado: os teleportes do jogo continuam valendo
            position = p.transform.position;
            p.disableMoveInput = true;
            p.fallValue = 0f;
            p.fallValueUncapped = 0f;
            p.takingFallDamage = false;
        }

        public static void AfterPlayerUpdate(PlayerControllerB p)
        {
            // teleporte do jogo DENTRO do Update (a porta da facility é interação de segurar, tratada no Update do
            // jogador): o movimento do jogo está desligado, então um pulo grande só pode ser teleporte. Fica com ele,
            // senão a posição guardada antes do Update levava o jogador de volta para o lado de onde saiu.
            if ((p.transform.position - position).sqrMagnitude > 1f)
            {
                position = p.transform.position;
                return;
            }
            var kb = Keyboard.current;
            if (kb != null && !p.isTypingChat && !p.inTerminalMenu)
            {
                var view = p.gameplayCamera.transform;
                var move = Vector3.zero;
                if (kb.wKey.isPressed) move += view.forward;
                if (kb.sKey.isPressed) move -= view.forward;
                if (kb.dKey.isPressed) move += view.right;
                if (kb.aKey.isPressed) move -= view.right;
                if (kb.spaceKey.isPressed) move += Vector3.up;
                if (kb.leftCtrlKey.isPressed) move -= Vector3.up;
                position += Vector3.ClampMagnitude(move, 1f) * ((kb.leftShiftKey.isPressed ? FastSpeed : Speed) * Time.deltaTime);
            }
            // como o TeleportPlayer do jogo: com o CharacterController ligado a posição nova seria ignorada
            bool cc = p.thisController.enabled;
            p.thisController.enabled = false;
            p.transform.position = position;
            p.thisController.enabled = cc;
        }

        /// <summary>O jogo guarda "pode morrer" na sala aberta: ao sair e abrir outra ele volta a valer, com o voo ainda ligado.</summary>
        [HarmonyPostfix]
        [HarmonyPatch(typeof(PlayerControllerB), nameof(PlayerControllerB.AllowPlayerDeath))]
        private static void AfterAllowDeath(PlayerControllerB __instance, ref bool __result)
        {
            if (Active && __instance == PlayerWarp.Local)
            {
                __result = false;
            }
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(EnemyAI), nameof(EnemyAI.PlayerIsTargetable))]
        private static bool BeforeTargetable(PlayerControllerB playerScript, ref bool __result)
        {
            if (Active && ModConfig.GodModeUnseen.Value && playerScript == PlayerWarp.Local)
            {
                __result = false;
                return false;
            }
            return true;
        }
    }
}

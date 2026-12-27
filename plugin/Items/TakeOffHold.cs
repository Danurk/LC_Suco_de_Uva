using GameNetcodeStuff;
using HarmonyLib;
using UnityEngine;
using UnityEngine.InputSystem;

namespace BowserMod.Items
{
    /// <summary>
    /// Tecla própria de tirar o boné/a jaqueta (config [Controls] TakeOffKey, padrão H), separada do [G] de
    /// largar item: segurar ~1 s tira (o círculo de "segurar" do jogo enche), mesmo com item na mão.
    /// </summary>
    internal static class TakeOffHold
    {
        public const float HoldSeconds = 1f;

        private static float held = -1f;
        private static bool fired;

        /// <summary>Nome da tecla para os textos ("H").</summary>
        public static string KeyName => ModConfig.TakeOffKey.Value.ToString();

        /// <summary>Uma vez por quadro, do Update da transformação local. True = tirar agora.</summary>
        public static bool Poll(PlayerControllerB player, bool canTakeOff)
        {
            var kb = Keyboard.current;
            var key = ModConfig.TakeOffKey.Value;
            if (!canTakeOff || kb == null || key == Key.None || player.isTypingChat || player.inTerminalMenu || player.quickMenuManager.isMenuOpen
                || !kb[key].isPressed)
            {
                Reset();
                return false;
            }
            if (held < 0f)
            {
                held = 0f;
                fired = false;
            }
            if (fired)
            {
                return false;
            }
            held += Time.deltaTime;
            // só mostra o círculo depois de um instante (um toque não pisca nada)
            ShowFill(held > 0.15f ? held / HoldSeconds : 0f);
            if (held < HoldSeconds)
            {
                return false;
            }
            fired = true;
            ShowFill(0f);
            return true;
        }

        private static void Reset()
        {
            if (held >= 0f && !fired)
            {
                ShowFill(0f);
            }
            held = -1f;
            fired = false;
        }

        private static void ShowFill(float amount)
        {
            var hud = HUDManager.Instance;
            if (hud == null || hud.holdInteractionFillAmount == null)
            {
                return;
            }
            hud.holdFillAmount = amount > 0f ? amount * HoldSeconds : 0f;
            hud.holdInteractionFillAmount.fillAmount = Mathf.Clamp01(amount);
        }

        private static readonly System.Reflection.MethodInfo FirstEmptySlot = AccessTools.Method(typeof(PlayerControllerB), "FirstEmptyItemSlot");
        private static readonly System.Reflection.MethodInfo SpecialGrabBool = AccessTools.Method(typeof(PlayerControllerB), "SetSpecialGrabAnimationBool");
        private static readonly System.Reflection.MethodInfo GrabServerRpc = AccessTools.Method(typeof(PlayerControllerB), "GrabObjectServerRpc");
        private static readonly System.Reflection.MethodInfo GrabRoutine = AccessTools.Method(typeof(PlayerControllerB), "GrabObject");

        /// <summary>
        /// Regra de todo item de transformação tirado com a tecla: volta para o inventário. Onde ele fica parado
        /// (visível para os outros) até o pegar do jogo chegar: na mão do jogador.
        /// </summary>
        public static Vector3 ParkPosition(PlayerControllerB p, Vector3 fallback)
        {
            return p != null && p.localItemHolder != null ? p.localItemHolder.position : fallback;
        }

        /// <summary>
        /// Pega o item no quadro seguinte (depois do End da transformação terminar e da mensagem de "tirou" já
        /// ter saído, então os outros o mostram antes de vê-lo na mão). Sem espaço: cai no chão.
        /// </summary>
        public static void ReturnNextFrame(PlayerControllerB p, GrabbableObject item)
        {
            p.StartCoroutine(ReturnRoutine(p, item));
        }

        private static System.Collections.IEnumerator ReturnRoutine(PlayerControllerB p, GrabbableObject item)
        {
            yield return null;
            if (item == null || p == null || item is IWearable w && w.Wearer != null)
            {
                yield break;
            }
            string name = item.itemProperties != null ? item.itemProperties.itemName : item.name;
            if (GrabIntoInventory(p, item))
            {
                Plugin.Log.LogInfo(name + " went back to the inventory.");
                yield break;
            }
            Plugin.Log.LogWarning(name + ": no room to take it back, dropping it.");
            item.hasHitGround = false;
            item.FallToGround();
        }

        /// <summary>O dono local consegue pegar este item agora (há espaço, não está de mãos ocupadas com algo de duas mãos)?</summary>
        public static bool CanGrab(PlayerControllerB p, GrabbableObject item)
        {
            if (p == null || item == null || p.twoHanded || p.isGrabbingObjectAnimation || p.inSpecialInteractAnimation || p.isPlayerDead)
            {
                return false;
            }
            return (int)FirstEmptySlot.Invoke(p, new object[] { item }) != -1;
        }

        /// <summary>
        /// O resto do BeginGrabObject do jogo, sem o raio da câmera: o item vai para o inventário pela rede do
        /// jogo (GrabObjectServerRpc → GrabObjectClientRpc), como se o jogador o tivesse pegado.
        /// </summary>
        public static bool GrabIntoInventory(PlayerControllerB p, GrabbableObject item)
        {
            var net = item != null ? item.NetworkObject : null;
            if (!CanGrab(p, item) || net == null || !net.IsSpawned || item.isHeld || item.isPocketed || !item.grabbable)
            {
                return false;
            }
            var t = Traverse.Create(p);
            t.Field("currentlyGrabbingObject").SetValue(item);
            t.Field("grabInvalidated").SetValue(false);
            item.InteractItem();
            p.playerBodyAnimator.SetBool("GrabInvalidated", false);
            p.playerBodyAnimator.SetBool("GrabValidated", false);
            p.playerBodyAnimator.SetBool("cancelHolding", false);
            p.playerBodyAnimator.ResetTrigger("Throw");
            SpecialGrabBool.Invoke(p, new object[] { true, null });
            p.isGrabbingObjectAnimation = true;
            p.cursorIcon.enabled = false;
            p.cursorTip.text = "";
            p.twoHanded = item.itemProperties.twoHanded;
            p.carryWeight = Mathf.Clamp(p.carryWeight + (item.itemProperties.weight - 1f), 1f, 10f);
            StartOfRound.Instance.SendChangedWeightEvent();
            p.grabObjectAnimationTime = item.itemProperties.grabAnimationTime > 0f ? item.itemProperties.grabAnimationTime : 0.4f;
            GrabServerRpc.Invoke(p, new object[] { new Unity.Netcode.NetworkObjectReference(net) });
            var old = t.Field("grabObjectCoroutine").GetValue<Coroutine>();
            if (old != null)
            {
                p.StopCoroutine(old);
            }
            t.Field("grabObjectCoroutine").SetValue(p.StartCoroutine((System.Collections.IEnumerator)GrabRoutine.Invoke(p, null)));
            return true;
        }
    }
}

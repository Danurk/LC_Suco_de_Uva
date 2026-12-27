using GameNetcodeStuff;
using HarmonyLib;
using UnityEngine;

namespace BowserMod.World
{
    /// <summary>
    /// Transformados (Mario, Leon) não dirigem nem sentam no Cruiser: o banco prende o jogador numa animação do
    /// jogo, que brigava com o movimento próprio deles. As portas, a caçamba e o resto do carro continuam liberados.
    /// </summary>
    [HarmonyPatch]
    internal static class CruiserBlock
    {
        public static bool IsTransformed(PlayerControllerB p) =>
            p != null && (Mario.MarioPlayer.IsLocalMario(p) || Leon.LeonPlayer.IsLocalLeon(p));

        private static bool IsSeat(InteractTrigger t)
        {
            var v = t != null ? t.GetComponentInParent<VehicleController>() : null;
            return v != null && (t == v.driverSeatTrigger || t == v.passengerSeatTrigger);
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(InteractTrigger), nameof(InteractTrigger.Interact))]
        private static bool BeforeInteract(InteractTrigger __instance, Transform playerTransform)
        {
            var p = playerTransform != null ? playerTransform.GetComponent<PlayerControllerB>() : null;
            if (!IsTransformed(p) || !IsSeat(__instance))
            {
                return true;
            }
            World.Hints.Note(Mario.MarioPlayer.IsLocalMario(p) ? "Mario can't fit in the Cruiser" : "Leon can't use the Cruiser");
            return false;
        }
    }
}

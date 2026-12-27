using System.Linq;
using GameNetcodeStuff;
using HarmonyLib;
using UnityEngine;

namespace BowserMod.World
{
    /// <summary>
    /// The invisible walls round our moons end somewhere, and a jetpack goes over them. The deadly ground below reaches a few hundred metres past
    /// the edge; whoever comes down further out fell for the rest of the day. Whoever falls on one of our moons with nothing at all below dies of it.
    /// </summary>
    [HarmonyPatch(typeof(PlayerControllerB), "Update")]
    internal static class Overboard
    {
        private const float Every = 0.7f;
        private const int Sure = 3;
        private static float next;
        private static int count;

        [HarmonyPostfix]
        private static void Fall(PlayerControllerB __instance)
        {
            if (Time.time < next || GameNetworkManager.Instance == null || __instance != GameNetworkManager.Instance.localPlayerController)
            {
                return;
            }
            next = Time.time + Every;
            var sor = StartOfRound.Instance;
            var p = __instance;
            if (sor == null || !sor.shipHasLanded || p.isPlayerDead || !p.isPlayerControlled || p.isInsideFactory || p.isInHangarShipRoom || p.jetpackControls ||
                p.inSpecialInteractAnimation || p.inAnimationWithEnemy != null || p.thisController == null || !p.thisController.enabled || p.thisController.isGrounded ||
                p.transform.position.y > sor.elevatorTransform.position.y - 40f || !OldBirds.Ours(sor.currentLevel) || Something(p.transform.position, sor))
            {
                count = 0;
                return;
            }
            if (++count < Sure)
            {
                return;
            }
            count = 0;
            Plugin.Log.LogInfo($"Overboard: fell past the edge of the map at {p.transform.position:0}.");
            p.KillPlayer(Vector3.zero, false, CauseOfDeath.Gravity);
        }

        private static bool Something(Vector3 at, StartOfRound sor) =>
            Physics.Raycast(at, Vector3.down, 3000f, sor.allPlayersCollideWithMask, QueryTriggerInteraction.Ignore) ||
            Physics.RaycastAll(at, Vector3.down, 3000f, ~0, QueryTriggerInteraction.Collide).Any(h => h.collider.isTrigger &&
                (h.collider.GetComponent<KillLocalPlayer>() != null || h.collider.GetComponent<OutOfBoundsTrigger>() != null));
    }
}

using System.Collections;
using GameNetcodeStuff;
using HarmonyLib;
using UnityEngine;

namespace BowserMod.World
{
    /// <summary>
    /// O teleporter da nave tira gente das Backrooms (o jogo não confere onde o alvo está), mas o sinal às vezes se perde
    /// na estática: o feixe começa, brilha e some sem levar ninguém. O botão roda em todos os clientes ao mesmo tempo
    /// (ClientRpc), então o sorteio vem de uma seed do dia + quantas vezes ele já foi usado, igual para todos.
    /// </summary>
    [HarmonyPatch]
    internal static class BackroomsTeleporter
    {
        private static int seed = int.MinValue;
        private static int uses;

        [HarmonyPrefix]
        [HarmonyPatch(typeof(ShipTeleporter), "beamUpPlayer")]
        private static bool BeforeBeamUp(ShipTeleporter __instance, ref IEnumerator __result)
        {
            var sor = StartOfRound.Instance;
            var target = sor != null && sor.mapScreen != null ? sor.mapScreen.targetedPlayer : null;
            if (target == null || target.redirectToEnemy != null || BackroomsManager.Instance == null)
            {
                return true;
            }
            var at = target.deadBody != null ? target.deadBody.transform.position : target.transform.position;
            if (!BackroomsManager.IsIn(at))
            {
                return true;
            }
            if (seed != sor.randomMapSeed)
            {
                seed = sor.randomMapSeed;
                uses = 0;
            }
            uses++;
            float roll = (float)new System.Random(seed * 397 + uses * 7919).NextDouble();
            float chance = Mathf.Clamp01(ModConfig.BackroomsTeleporterFail.Value);
            bool fails = roll < chance;
            Plugin.Log.LogInfo($"Backrooms: teleporter on {target.playerUsername} inside (roll {roll:0.00} vs fail {chance:0.00}) -> {(fails ? "lost the signal" : "beams up")}.");
            if (!fails)
            {
                return true;
            }
            __result = FailedBeam(__instance, target);
            return false;
        }

        /// <summary>Mesmo começo do feixe de verdade; depois de 3 s ele apaga e o jogador continua lá.</summary>
        private static IEnumerator FailedBeam(ShipTeleporter tp, PlayerControllerB target)
        {
            tp.shipTeleporterAudio.PlayOneShot(tp.teleporterSpinSFX);
            var body = target.deadBody;
            if (body != null)
            {
                if (body.beamUpParticle != null) body.beamUpParticle.Play();
                if (body.bodyAudio != null) body.bodyAudio.PlayOneShot(tp.beamUpPlayerBodySFX);
            }
            else
            {
                if (target.beamUpParticle != null) target.beamUpParticle.Play();
                if (target.movementAudio != null) target.movementAudio.PlayOneShot(tp.beamUpPlayerBodySFX);
            }
            yield return new WaitForSeconds(3f);
            if (body != null)
            {
                if (body.beamUpParticle != null) body.beamUpParticle.Stop();
            }
            else
            {
                if (target.beamUpParticle != null) target.beamUpParticle.Stop();
            }
            var local = GameNetworkManager.Instance != null ? GameNetworkManager.Instance.localPlayerController : null;
            if (local == null || HUDManager.Instance == null)
            {
                yield break;
            }
            if (local == target && !local.isPlayerDead)
            {
                World.Hints.Note("The beam faded");
            }
            else if (local.isInHangarShipRoom)
            {
                World.Hints.Note("No signal");
            }
        }
    }
}

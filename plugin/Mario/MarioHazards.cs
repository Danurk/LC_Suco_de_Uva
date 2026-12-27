using System.Collections.Generic;
using System.Reflection;
using GameNetcodeStuff;
using HarmonyLib;
using UnityEngine;

namespace BowserMod.Mario
{
    /// <summary>
    /// Perigos do Lethal com as transformações (Mario e Leon): teia de aranha, areia movediça, água e espinhos do teto.
    ///
    /// Mario: o jogador é movido desligando e religando o CharacterController a cada tick, e com isso os gatilhos do
    /// PhysX perdem o contato (o mesmo problema das minas, ver MarioLandmines): OnTriggerExit falso, OnTriggerStay
    /// falhando. Aqui o corpo do Mario é testado direto contra os gatilhos e os métodos do jogo são chamados por nós
    /// (Stay enquanto está dentro, Exit ao sair); os eventos do PhysX para o Mario local são ignorados na teia e na
    /// areia. A lentidão do jogo (isMovementHindered / hinderedMultiplier) vira analógico mais curto e velocidade
    /// máxima menor no SM64. Na água o Mario nada (nível da água do SM64 = topo do gatilho).
    ///
    /// Leon: os gatilhos funcionam (ele anda com CharacterController.Move); falta só a lentidão, que o
    /// LeonPlayer aplica, e a faca cortar a teia (BreakWebs).
    /// </summary>
    [HarmonyPatch]
    internal static class MarioHazards
    {
        private static readonly MethodInfo WebStay = AccessTools.Method(typeof(SandSpiderWebTrap), "OnTriggerStay");
        private static readonly MethodInfo WebExit = AccessTools.Method(typeof(SandSpiderWebTrap), "OnTriggerExit");
        private static readonly MethodInfo SandStay = AccessTools.Method(typeof(QuicksandTrigger), "OnTriggerStay");
        private static readonly AccessTools.FieldRef<PlayerControllerB, bool> standingOnTerrain =
            AccessTools.FieldRefAccess<PlayerControllerB, bool>("standingOnTerrain");

        private const uint ActFlagAir = 0x00000800;
        private const uint ActGroupMask = 0x000001C0;
        private const uint ActGroupSubmerged = 0x000000C0;
        private const uint ActPunching = 0x00800380;
        private const uint ActMovePunching = 0x00800457;
        private const uint ActJumpKick = 0x018008AC;
        private const int NoWater = -32000;

        private static readonly Collider[] hits = new Collider[48];
        private static readonly HashSet<SandSpiderWebTrap> webs = new HashSet<SandSpiderWebTrap>();
        private static readonly HashSet<QuicksandTrigger> sands = new HashSet<QuicksandTrigger>();
        private static readonly HashSet<SandSpiderWebTrap> websNow = new HashSet<SandSpiderWebTrap>();
        private static readonly HashSet<QuicksandTrigger> sandsNow = new HashSet<QuicksandTrigger>();
        private static readonly List<SandSpiderWebTrap> websLeft = new List<SandSpiderWebTrap>();
        private static readonly List<QuicksandTrigger> sandsLeft = new List<QuicksandTrigger>();
        private static bool forwarding;
        private static int waterLevel = int.MinValue;
        private static float nextWebBreak;

        /// <summary>O Mario acabou: a partir daqui os gatilhos do jogo voltam a cuidar do funcionário.</summary>
        public static void Reset()
        {
            webs.Clear();
            sands.Clear();
            waterLevel = int.MinValue;
        }

        /// <summary>Antes do tick: preso na teia ou afundando, o Mario anda devagar (como o funcionário).</summary>
        public static void Hinder(PlayerControllerB player, int marioId, ref LibSm64.MarioInputs input, uint action, float forwardVel)
        {
            if (player.isMovementHindered <= 0 || (action & ActGroupMask) == ActGroupSubmerged)
            {
                return;
            }
            float k = 1f / Mathf.Clamp(player.hinderedMultiplier, 1f, 4f);
            input.stickX *= k;
            input.stickY *= k;
            // embalo de fora (pulo longo para dentro da teia) também para
            float max = 32f * k;
            if (Mathf.Abs(forwardVel) > max)
            {
                LibSm64.sm64_set_mario_forward_velocity(marioId, Mathf.Sign(forwardVel) * max);
            }
        }

        /// <summary>Depois do tick do Mario local: gatilhos que o corpo dele toca.</summary>
        public static void Tick(PlayerControllerB player, int marioId, Vector3 feet, float height, uint action, float faceYawDeg)
        {
            var cc = player.thisController;
            float h = Mathf.Max(0.5f, height);
            var bottom = feet + Vector3.up * 0.3f;
            var top = feet + Vector3.up * Mathf.Max(0.3f, h - 0.3f);
            int n = Physics.OverlapCapsuleNonAlloc(bottom, top, 0.32f, hits, ~0, QueryTriggerInteraction.Collide);
            websNow.Clear();
            sandsNow.Clear();
            QuicksandTrigger water = null;
            float waterTop = float.MinValue;
            for (int i = 0; i < n; i++)
            {
                var col = hits[i];
                if (col == null || !col.isTrigger || !col.enabled)
                {
                    continue;
                }
                var web = col.GetComponentInParent<SandSpiderWebTrap>();
                if (web != null)
                {
                    websNow.Add(web);
                    continue;
                }
                var sand = col.GetComponent<QuicksandTrigger>();
                if (sand != null)
                {
                    sandsNow.Add(sand);
                    if (sand.isWater && col.bounds.max.y > waterTop)
                    {
                        water = sand;
                        waterTop = col.bounds.max.y;
                    }
                    continue;
                }
                var spikes = col.GetComponentInParent<SpikeRoofTrap>();
                if (spikes != null)
                {
                    // descendo agora: esmaga como o funcionário (KillPlayer acaba o Mario)
                    spikes.OnTriggerStay(cc);
                }
            }

            forwarding = true;
            try
            {
                foreach (var web in websNow)
                {
                    WebStay.Invoke(web, new object[] { cc });
                    webs.Add(web);
                }
                websLeft.Clear();
                foreach (var web in webs)
                {
                    if (!websNow.Contains(web))
                    {
                        websLeft.Add(web);
                    }
                }
                foreach (var web in websLeft)
                {
                    webs.Remove(web);
                    if (web != null)
                    {
                        WebExit.Invoke(web, new object[] { cc });
                    }
                }

                foreach (var sand in sandsNow)
                {
                    SandStay.Invoke(sand, new object[] { cc });
                    sands.Add(sand);
                }
                sandsLeft.Clear();
                foreach (var sand in sands)
                {
                    if (!sandsNow.Contains(sand))
                    {
                        sandsLeft.Add(sand);
                    }
                }
                foreach (var sand in sandsLeft)
                {
                    sands.Remove(sand);
                    if (sand != null)
                    {
                        sand.OnExit(cc);
                    }
                }
            }
            finally
            {
                forwarding = false;
            }

            // água: o Mario nada (SM64), com o nível no topo do gatilho
            int level = water != null ? Mathf.RoundToInt(MarioRuntime.ToSm64(new Vector3(feet.x, waterTop, feet.z)).y) : NoWater;
            if (level != waterLevel)
            {
                waterLevel = level;
                LibSm64.sm64_set_mario_water_level(marioId, level);
            }

            // soco e chute rasgam a teia (no jogo, a pá)
            if ((action == ActPunching || action == ActMovePunching || action == ActJumpKick) && Time.time >= nextWebBreak)
            {
                var fwd = Quaternion.Euler(0f, faceYawDeg, 0f) * Vector3.forward;
                if (BreakWebs(feet + fwd * 0.6f + Vector3.up * 0.6f, 0.7f, fwd, player))
                {
                    nextWebBreak = Time.time + 0.3f;
                }
            }
        }

        /// <summary>Rasga as teias que encostam na esfera (faca do Leon, soco do Mario).</summary>
        public static bool BreakWebs(Vector3 center, float radius, Vector3 dir, PlayerControllerB player)
        {
            int n = Physics.OverlapSphereNonAlloc(center, radius, hits, ~0, QueryTriggerInteraction.Collide);
            bool any = false;
            for (int i = 0; i < n; i++)
            {
                var web = hits[i] != null ? hits[i].GetComponentInParent<SandSpiderWebTrap>() : null;
                if (web != null)
                {
                    web.Hit(1, dir, player, playHitSFX: true);
                    any = true;
                }
            }
            if (any)
            {
                Plugin.Log.LogInfo("A spider web was cut.");
            }
            return any;
        }

        // ------------------------------------------------------------------
        // Os eventos do PhysX para o Mario local são falsos (CharacterController liga/desliga): só os nossos valem
        // ------------------------------------------------------------------

        private static bool IgnoreForMario(Collider other)
        {
            if (forwarding || MarioPlayer.Local == null || other == null)
            {
                return false;
            }
            return MarioPlayer.IsLocalMario(other.GetComponent<PlayerControllerB>());
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(SandSpiderWebTrap), "OnTriggerStay")]
        private static bool BeforeWebStay(Collider other) => !IgnoreForMario(other);

        [HarmonyPrefix]
        [HarmonyPatch(typeof(SandSpiderWebTrap), "OnTriggerExit")]
        private static bool BeforeWebExit(Collider other) => !IgnoreForMario(other);

        [HarmonyPrefix]
        [HarmonyPatch(typeof(QuicksandTrigger), "OnTriggerStay")]
        private static bool BeforeSandStay(Collider other) => !IgnoreForMario(other);

        [HarmonyPrefix]
        [HarmonyPatch(typeof(QuicksandTrigger), "OnTriggerExit")]
        private static bool BeforeSandExit(Collider other) => !IgnoreForMario(other);

        /// <summary>
        /// Afundar exige thisController.isGrounded, que nunca vale para o Mario (controller ligado e desligado) e
        /// pode falhar para o Leon (anda só na horizontal). Para eles o "no chão" vem do SM64 / de um raio para baixo;
        /// o resto das condições é o mesmo do jogo.
        /// </summary>
        [HarmonyPostfix]
        [HarmonyPatch(typeof(PlayerControllerB), nameof(PlayerControllerB.CheckConditionsForSinkingInQuicksand))]
        private static void AfterSinkCheck(PlayerControllerB __instance, ref bool __result)
        {
            if (__result || __instance.thisController.isGrounded)
            {
                return;
            }
            bool grounded;
            var mario = MarioPlayer.Local;
            if (mario != null && mario.Player == __instance)
            {
                grounded = mario.OnGround;
            }
            else if (Leon.LeonPlayer.IsLocalLeon(__instance))
            {
                grounded = Physics.Raycast(__instance.transform.position + Vector3.up * 0.2f, Vector3.down, 0.45f,
                    StartOfRound.Instance.collidersAndRoomMaskAndDefault, QueryTriggerInteraction.Ignore);
            }
            else
            {
                return;
            }
            if (!grounded || __instance.inSpecialInteractAnimation || (bool)__instance.inAnimationWithEnemy || __instance.isClimbingLadder
                || __instance.physicsParent != null || __instance.isInHangarShipRoom || __instance.isInElevator)
            {
                return;
            }
            __instance.GetCurrentMaterialStandingOn(checkStandingOnTerrain: true);
            int s = __instance.currentFootstepSurfaceIndex;
            __result = standingOnTerrain(__instance) || s == 1 || s == 4 || s == 8 || s == 7 || (__instance.isInsideFactory && s == 5);
        }
    }
}

using BowserMod.Boss;
using BowserMod.World;
using GameNetcodeStuff;
using HarmonyLib;
using UnityEngine;

namespace BowserMod
{
    [HarmonyPatch]
    internal static class Patches
    {
        /// <summary>A partida carregou (host ou cliente): registra mensagens, carrega assets e monta a arena.</summary>
        [HarmonyPostfix]
        [HarmonyPatch(typeof(StartOfRound), "Start")]
        private static void StartOfRoundStart()
        {
            ConfigSync.RestoreLocal();
            Net.RegisterAll();
            Items.LateJoinSync.Request();
            MirageVoices.MatchStarted();
            if (Assets.ModAssets.TryLoad())
            {
                if (Modules.Has(Module.Events))
                {
                    ArenaManager.Create();
                    BackroomsManager.Create();
                    Zelda.BongoArena.Create();
                }
            }
        }

        /// <summary>Host: o nível terminou de gerar para todos; sorteia o cano na facility.</summary>
        [HarmonyPostfix]
        [HarmonyPatch(typeof(RoundManager), nameof(RoundManager.GeneratedFloorPostProcessing))]
        private static void AfterFloorGenerated()
        {
            if (Modules.Has(Module.Events))
            {
                ArenaManager.HostChooseStage();
                FacilityPipe.HostTrySpawn();
                Zelda.BongoPit.HostTrySpawn();
            }
        }

        /// <summary>Quem segura o Bowser gira com A/D: a direção do corpo vem do giro, não do mouse.</summary>
        [HarmonyPostfix]
        [HarmonyPatch(typeof(PlayerControllerB), "PlayerLookInput")]
        private static void AfterLookInput(PlayerControllerB __instance)
        {
            BowserController.Instance?.ApplyHeldRotation(__instance);
        }

        /// <summary>O cano da facility puxa o jogador local (externalForces é zerado no fim do Update).</summary>
        [HarmonyPrefix]
        [HarmonyPatch(typeof(PlayerControllerB), "Update")]
        private static void BeforePlayerUpdate(PlayerControllerB __instance)
        {
            if (DebugGodMode.Active && __instance == PlayerWarp.Local)
            {
                DebugGodMode.BeforePlayerUpdate(__instance);
                return;
            }
            if (Mario.MarioPlayer.IsLocalMario(__instance))
            {
                Mario.MarioPlayer.Local.BeforePlayerUpdate();
                return;
            }
            if (Leon.LeonPlayer.IsLocalLeon(__instance))
            {
                Leon.LeonPlayer.Local.BeforePlayerUpdate();
            }
            WarpPipe.ApplyPull(__instance);
            ArenaManager.ApplyArenaForces(__instance);
            Company.GravityField.Apply(__instance);
        }

        /// <summary>Mario: depois do movimento (desligado) do jogo, o jogador vai para onde o Mario está.</summary>
        [HarmonyPostfix]
        [HarmonyPatch(typeof(PlayerControllerB), "Update")]
        private static void AfterPlayerUpdate(PlayerControllerB __instance)
        {
            if (DebugGodMode.Active && __instance == PlayerWarp.Local)
            {
                DebugGodMode.AfterPlayerUpdate(__instance);
                return;
            }
            if (Mario.MarioPlayer.IsLocalMario(__instance))
            {
                Mario.MarioPlayer.Local.AfterPlayerUpdate();
            }
            else if (Leon.LeonPlayer.IsLocalLeon(__instance))
            {
                Leon.LeonPlayer.Local.AfterPlayerUpdate();
            }
        }

        /// <summary>Mario: quando o jogo teleporta o jogador, o Mario vai junto.</summary>
        [HarmonyPostfix]
        [HarmonyPatch(typeof(PlayerControllerB), nameof(PlayerControllerB.TeleportPlayer))]
        private static void AfterTeleport(PlayerControllerB __instance, Vector3 pos)
        {
            if (Mario.MarioPlayer.IsLocalMario(__instance))
            {
                Mario.MarioPlayer.Local.OnGameTeleport(pos);
            }
            else if (Leon.LeonPlayer.IsLocalLeon(__instance))
            {
                Leon.LeonPlayer.Local.OnGameTeleport();
            }
        }

        /// <summary>Mario: pular e agachar são do libsm64, não do jogo. Leon: no RE4 não se pula nem agacha.</summary>
        [HarmonyPrefix]
        [HarmonyPatch(typeof(PlayerControllerB), "Jump_performed")]
        private static bool BeforeJump(PlayerControllerB __instance) => !Mario.MarioPlayer.IsLocalMario(__instance) && !Leon.LeonPlayer.IsLocalLeon(__instance);

        [HarmonyPrefix]
        [HarmonyPatch(typeof(PlayerControllerB), "Crouch_performed")]
        private static bool BeforeCrouch(PlayerControllerB __instance) => !Mario.MarioPlayer.IsLocalMario(__instance) && !Leon.LeonPlayer.IsLocalLeon(__instance);

        /// <summary>Leon: o mouse não gira o corpo (controle tanque); o LeonPlayer cuida da direção e da câmera da cabeça.</summary>
        [HarmonyPrefix]
        [HarmonyPatch(typeof(PlayerControllerB), "PlayerLookInput")]
        private static bool BeforeLookInput(PlayerControllerB __instance) => !Leon.LeonPlayer.IsLocalLeon(__instance) || __instance.isClimbingLadder;

        /// <summary>Leon: [E] perto de um monstro atordoado chuta (ou dá o suplex) em vez de interagir.</summary>
        [HarmonyPrefix]
        [HarmonyPatch(typeof(PlayerControllerB), "Interact_performed")]
        private static bool BeforeInteract(PlayerControllerB __instance)
        {
            return !(Leon.LeonPlayer.IsLocalLeon(__instance) && Leon.LeonPlayer.Local.TryContextAction());
        }

        private static readonly AccessTools.FieldRef<InteractTrigger, StartOfRound> TriggerPlayersManager =
            AccessTools.FieldRefAccess<InteractTrigger, StartOfRound>("playersManager");

        /// <summary>
        /// O Start do gatilho de interação faz FindObjectOfType&lt;StartOfRound&gt;, que varre a cena inteira. Nas
        /// Backrooms (dezenas de milhares de objetos) cada porta/TV/armário que liga ao chegar perto custava isso: andando,
        /// dezenas ligavam juntas = travadas. Mesmo resultado, sem a busca.
        /// </summary>
        [HarmonyPrefix]
        [HarmonyPatch(typeof(InteractTrigger), "Start")]
        private static bool BeforeTriggerStart(InteractTrigger __instance)
        {
            if (StartOfRound.Instance == null)
            {
                return true;
            }
            if (__instance.disableTriggerMesh && __instance.TryGetComponent<MeshRenderer>(out var mr))
            {
                mr.enabled = false;
            }
            TriggerPlayersManager(__instance) = StartOfRound.Instance;
            return false;
        }

        /// <summary>Mario: as escadas do jogo são do Mario ([E] agarra e solta), não da animação do funcionário.</summary>
        [HarmonyPrefix]
        [HarmonyPatch(typeof(InteractTrigger), nameof(InteractTrigger.Interact))]
        private static bool BeforeInteract(InteractTrigger __instance, Transform playerTransform)
        {
            if (!__instance.isLadder || playerTransform == null)
            {
                return true;
            }
            var player = playerTransform.GetComponent<PlayerControllerB>();
            if (!Mario.MarioPlayer.IsLocalMario(player))
            {
                return true;
            }
            Mario.MarioPlayer.Local.UseLadder(__instance);
            return false;
        }

        private static readonly AccessTools.FieldRef<BushWolfEnemy, bool> foxDragging = AccessTools.FieldRefAccess<BushWolfEnemy, bool>("dragging");
        private static readonly AccessTools.FieldRef<BushWolfEnemy, bool> foxShooting = AccessTools.FieldRefAccess<BushWolfEnemy, bool>("startedShootingTongue");
        private static readonly AccessTools.FieldRef<BushWolfEnemy, Vector3> foxNest = AccessTools.FieldRefAccess<BushWolfEnemy, Vector3>("currentHidingSpot");
        private static readonly AccessTools.FieldRef<BushWolfEnemy, float> foxSinceHurt = AccessTools.FieldRefAccess<BushWolfEnemy, float>("timeSinceTakingDamage");
        private static float foxBiteReady;

        /// <summary>
        /// Mario e o Kidnapper Fox: no jogo, encostar na raposa até 2,5 s depois de bater nela mata na hora (revanche);
        /// o soco do Mario é corpo a corpo, então era morte certa. Para o Mario a revanche vira uma mordida (dano no
        /// medidor e empurrão); arrastado pela língua até perto da toca continua sendo a morte do jogo.
        /// </summary>
        [HarmonyPrefix]
        [HarmonyPatch(typeof(BushWolfEnemy), nameof(BushWolfEnemy.OnCollideWithPlayer))]
        private static bool BeforeFoxCollide(BushWolfEnemy __instance, Collider other)
        {
            var local = GameNetworkManager.Instance != null ? GameNetworkManager.Instance.localPlayerController : null;
            if (!Mario.MarioPlayer.IsLocalMario(local) || other == null || other.GetComponent<PlayerControllerB>() != local)
            {
                return true;
            }
            bool dragKill = foxDragging(__instance) && !foxShooting(__instance) && __instance.targetPlayer == local
                && Vector3.Distance(__instance.transform.position, foxNest(__instance)) < 7f;
            if (dragKill)
            {
                return true;
            }
            if (foxSinceHurt(__instance) < 2.5f && Time.time >= foxBiteReady && !__instance.isEnemyDead)
            {
                foxBiteReady = Time.time + 1.5f;
                var away = local.transform.position - __instance.transform.position;
                away.y = 0f;
                local.DamagePlayer(30, true, true, CauseOfDeath.Mauling, 0, false, away.normalized * 10f);
                Plugin.Log.LogInfo("Kidnapper Fox bit Mario back (instead of the instant kill).");
            }
            return false;
        }

        /// <summary>Mario: o gigante não consegue agarrar; o agarrão vira um golpe que arremessa para trás.</summary>
        [HarmonyPrefix]
        [HarmonyPatch(typeof(ForestGiantAI), "GrabPlayerServerRpc")]
        private static bool BeforeGiantGrab(ForestGiantAI __instance, int playerId)
        {
            var players = StartOfRound.Instance != null ? StartOfRound.Instance.allPlayerScripts : null;
            if (players == null || playerId < 0 || playerId >= players.Length || !Mario.MarioPlayer.IsLocalMario(players[playerId]))
            {
                return true;
            }
            Mario.MarioPlayer.Local.GrabbedBy(__instance, ModConfig.MarioGrabDamage.Value, CauseOfDeath.Crushing);
            return false;
        }

        /// <summary>Mario: o Old Bird não consegue agarrar e queimar; como o gigante, o agarrão vira um arremesso.</summary>
        [HarmonyPrefix]
        [HarmonyPatch(typeof(RadMechAI), nameof(RadMechAI.GrabPlayerServerRpc))]
        private static bool BeforeOldBirdGrab(RadMechAI __instance, int playerId)
        {
            var players = StartOfRound.Instance != null ? StartOfRound.Instance.allPlayerScripts : null;
            if (players == null || playerId < 0 || playerId >= players.Length || !Mario.MarioPlayer.IsLocalMario(players[playerId]))
            {
                return true;
            }
            Mario.MarioPlayer.Local.GrabbedBy(__instance, ModConfig.MarioGrabDamage.Value, CauseOfDeath.Burning);
            return false;
        }

        private static float dogBiteReady;

        /// <summary>
        /// Mario e o Eyeless Dog: no jogo, o cachorro em perseguição mata ao encostar. No Mario isso vira uma mordida,
        /// que tira fatias do medidor e arremessa para trás, com um intervalo entre uma e outra.
        /// </summary>
        [HarmonyPrefix]
        [HarmonyPatch(typeof(MouthDogAI), nameof(MouthDogAI.OnCollideWithPlayer))]
        private static bool BeforeDogCollide(MouthDogAI __instance, Collider other)
        {
            var local = GameNetworkManager.Instance != null ? GameNetworkManager.Instance.localPlayerController : null;
            if (!Mario.MarioPlayer.IsLocalMario(local) || other == null || other.GetComponent<PlayerControllerB>() != local
                || __instance.currentBehaviourStateIndex != 3)
            {
                return true;
            }
            if (Time.time >= dogBiteReady && !__instance.isEnemyDead && __instance.stunNormalizedTimer <= 0f)
            {
                dogBiteReady = Time.time + 2f;
                Mario.MarioPlayer.Local.GrabbedBy(__instance, ModConfig.MarioDogBiteDamage.Value, CauseOfDeath.Mauling);
            }
            return false;
        }

        /// <summary>Mario: o item segurado fica nas mãos do Mario (o local e os bonecos), não na do funcionário.</summary>
        [HarmonyPostfix]
        [HarmonyPatch(typeof(GrabbableObject), nameof(GrabbableObject.LateUpdate))]
        private static void AfterItemLateUpdate(GrabbableObject __instance)
        {
            Mario.MarioHands.Place(__instance);
        }

        /// <summary>Mario carrega um item só, nas mãos: sem trocar de slot.</summary>
        [HarmonyPrefix]
        [HarmonyPatch(typeof(PlayerControllerB), "ScrollMouse_performed")]
        private static bool BeforeScrollItems(PlayerControllerB __instance) => !Mario.MarioPlayer.IsLocalMario(__instance);

        [HarmonyPrefix]
        [HarmonyPatch(typeof(PlayerControllerB), "UseUtilitySlot_performed")]
        private static bool BeforeUtilitySlot(PlayerControllerB __instance) => !Mario.MarioPlayer.IsLocalMario(__instance) && !Leon.LeonPlayer.IsLocalLeon(__instance);

        /// <summary>
        /// Leon: o jogo não mexe nos slots dele (só a maleta guarda; a mão é um slot): sem trocar de slot, sem
        /// o slot utilitário; com a maleta aberta, os botões de item do jogo ficam desligados.
        /// </summary>
        [HarmonyPrefix]
        [HarmonyPatch(typeof(PlayerControllerB), "ScrollMouse_performed")]
        private static bool BeforeLeonScroll(PlayerControllerB __instance) => !Leon.LeonPlayer.IsLocalLeon(__instance);

        [HarmonyPrefix]
        [HarmonyPatch(typeof(PlayerControllerB), "ActivateItem_performed")]
        private static bool BeforeLeonActivate(PlayerControllerB __instance) => !LeonCaseOpen(__instance);

        [HarmonyPrefix]
        [HarmonyPatch(typeof(PlayerControllerB), "ItemSecondaryUse_performed")]
        private static bool BeforeLeonSecondary(PlayerControllerB __instance) => !LeonCaseOpen(__instance);

        [HarmonyPrefix]
        [HarmonyPatch(typeof(PlayerControllerB), "ItemTertiaryUse_performed")]
        private static bool BeforeLeonTertiary(PlayerControllerB __instance) => !LeonCaseOpen(__instance);

        [HarmonyPrefix]
        [HarmonyPatch(typeof(PlayerControllerB), "InspectItem_performed")]
        private static bool BeforeLeonInspect(PlayerControllerB __instance) => !LeonCaseOpen(__instance);

        [HarmonyPrefix]
        [HarmonyPatch(typeof(PlayerControllerB), "QEItemInteract_performed")]
        private static bool BeforeLeonQE(PlayerControllerB __instance) => !LeonCaseOpen(__instance);

        private static bool LeonCaseOpen(PlayerControllerB p) => Leon.LeonPlayer.IsLocalLeon(p) && Leon.LeonPlayer.Local.CaseOpen;

        /// <summary>Mario de mãos cheias não pega outro item; o Leon só pega pela maleta ([E] Take).</summary>
        [HarmonyPrefix]
        [HarmonyPatch(typeof(PlayerControllerB), "BeginGrabObject")]
        private static bool BeforeGrab(PlayerControllerB __instance)
        {
            if (Leon.LeonPlayer.IsLocalLeon(__instance))
            {
                return false;
            }
            if (!Mario.MarioPlayer.IsLocalMario(__instance) || __instance.currentlyHeldObjectServer == null)
            {
                return true;
            }
            Mario.MarioPlayer.Local.HandsFull();
            return false;
        }

        /// <summary>
        /// Mario: [G] põe o item no chão com a animação do SM64 em vez do largar do jogo. (Tirar o boné/a
        /// jaqueta é outra tecla, Items.TakeOffHold.)
        /// </summary>
        [HarmonyPrefix]
        [HarmonyPatch(typeof(PlayerControllerB), "Discard_performed")]
        private static bool BeforeDiscard(PlayerControllerB __instance)
        {
            if (LeonCaseOpen(__instance))
            {
                return false;
            }
            if (!Mario.MarioPlayer.IsLocalMario(__instance))
            {
                return true;
            }
            if (__instance.currentlyHeldObjectServer != null)
            {
                Mario.MarioPlayer.Local.PlaceDownPressed();
            }
            return false;
        }

        /// <summary>Mario: os ícones do scan são posicionados pela câmera em terceira pessoa.</summary>
        [HarmonyPrefix]
        [HarmonyPatch(typeof(HUDManager), "UpdateScanNodes")]
        private static void BeforeScanNodes(PlayerControllerB playerScript, out (bool, Vector3, Quaternion) __state)
        {
            bool moved = Mario.MarioCamera.PushView(playerScript, out var pos, out var rot);
            __state = (moved, pos, rot);
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(HUDManager), "UpdateScanNodes")]
        private static void AfterScanNodes(PlayerControllerB playerScript, (bool, Vector3, Quaternion) __state)
        {
            if (__state.Item1)
            {
                Mario.MarioCamera.PopView(playerScript, __state.Item2, __state.Item3);
            }
        }

        /// <summary>
        /// Mario: o dano vira fatias do medidor de energia (com o quique do SM64) e não chega na vida
        /// do jogador; só o golpe que zeraria o medidor passa, e aí o boné cai.
        /// </summary>
        [HarmonyPrefix]
        [HarmonyPatch(typeof(PlayerControllerB), nameof(PlayerControllerB.DamagePlayer))]
        private static bool BeforeDamage(PlayerControllerB __instance, int damageNumber, Vector3 force, out bool __state)
        {
            __state = false;
            if (!Mario.MarioPlayer.IsLocalMario(__instance) || !__instance.IsOwner || __instance.isPlayerDead || !__instance.AllowPlayerDeath())
            {
                return true;
            }
            if (Mario.MarioPlayer.Local.AbsorbDamage(damageNumber, force))
            {
                return false;
            }
            __state = true;
            return true;
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(PlayerControllerB), nameof(PlayerControllerB.DamagePlayer))]
        private static void AfterDamage(PlayerControllerB __instance, int damageNumber, bool __state)
        {
            if (__state && Mario.MarioPlayer.IsLocalMario(__instance))
            {
                Mario.MarioPlayer.Local.End();
            }
            else if (Leon.LeonPlayer.IsLocalLeon(__instance) && damageNumber > 0)
            {
                Leon.LeonPlayer.Local.OnHurt(damageNumber);
            }
        }

        // durante o chute do Quebra-Nozes no Mario: o KillPlayer lá dentro não vale, o resto do chute sim
        private static bool spareMarioKill;

        /// <summary>
        /// Mario e o Nutcracker: o chute de perto mata no jogo. No Mario vira um golpe que tira fatias e arremessa;
        /// a animação, o som e a perseguição do chute continuam para todos.
        /// </summary>
        [HarmonyPrefix]
        [HarmonyPatch(typeof(NutcrackerEnemyAI), "LegKickPlayer")]
        private static void BeforeNutcrackerKick(NutcrackerEnemyAI __instance, int playerId)
        {
            var players = StartOfRound.Instance.allPlayerScripts;
            if (playerId >= 0 && playerId < players.Length && Mario.MarioPlayer.IsLocalMario(players[playerId]))
            {
                Mario.MarioPlayer.Local.GrabbedBy(__instance, ModConfig.MarioKickDamage.Value, CauseOfDeath.Kicking);
                spareMarioKill = true;
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(NutcrackerEnemyAI), "LegKickPlayer")]
        private static void AfterNutcrackerKick()
        {
            spareMarioKill = false;
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(PlayerControllerB), nameof(PlayerControllerB.KillPlayer))]
        private static bool BeforeKill() => !spareMarioKill;

        /// <summary>Morte instantânea (Jester, gigante, cair no abismo...) continua matando.</summary>
        [HarmonyPostfix]
        [HarmonyPatch(typeof(PlayerControllerB), nameof(PlayerControllerB.KillPlayer))]
        private static void AfterKill(PlayerControllerB __instance)
        {
            if (spareMarioKill)
            {
                return;
            }
            if (Mario.MarioPlayer.IsLocalMario(__instance))
            {
                Mario.MarioPlayer.Local.EndByDamage();
            }
            else if (Leon.LeonPlayer.IsLocalLeon(__instance))
            {
                Leon.LeonPlayer.Local.End();
            }
        }

        /// <summary>A nave decolou (todos os clientes): limpa o cano e reinicia a arena.</summary>
        [HarmonyPostfix]
        [HarmonyPatch(typeof(StartOfRound), nameof(StartOfRound.ShipHasLeft))]
        private static void AfterShipLeft()
        {
            FacilityPipe.Despawn();
            ArenaManager.Instance?.ResetForNewRound();
            Zelda.BongoPit.Despawn();
            Zelda.BongoArena.Instance?.ResetForNewRound();
            DarkSouls.AbyssWatcher.Despawn();
            Persona.Reaper.Despawn();
            Umamusume.KitasanBlack.Despawn();
        }
    }
}

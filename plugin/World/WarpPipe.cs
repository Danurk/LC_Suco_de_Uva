using BowserMod.Assets;
using GameNetcodeStuff;
using UnityEngine;

namespace BowserMod.World
{
    /// <summary>
    /// Cano verde do SM64. Na arena é um cano normal com colisão e [E]; na facility é uma
    /// armadilha: só a borda aparece acima do chão e quem pisa na boca é sugado para a arena.
    /// </summary>
    internal class WarpPipe : MonoBehaviour
    {
        public enum Kind
        {
            /// <summary>Na facility: armadilha que leva para a arena.</summary>
            ToArena,
            /// <summary>Na arena: leva de volta para a facility.</summary>
            ToFacility,
        }

        private const int LayerRoom = 8;
        private const int LayerInteractable = 9;

        // medidas do modelo (actors/warp_pipe/collision.inc.c) em metros no .glb, escala 1
        private const float ModelHeight = 2.05f;
        private const float ModelOuterRadius = 1.54f;
        private const float ModelOpeningRadius = 1.02f;

        // armadilha
        private const float PullReach = 1.3f;   // além da borda, até onde puxa
        private const float PullSpeed = 2.4f;   // m/s na borda, com ForcaDeSuccao = 1
        private const float TrapAbove = 1.5f;   // pular por cima do cano até essa altura ainda pega

        private static float disarmedUntil;
        private static Sprite hoverIcon;

        public Kind kind;
        private InteractTrigger trigger;
        private float outerRadius;
        private float openingRadius;
        private float rimHeight;

        public float OuterRadius => outerRadius;

        /// <summary>Distância do centro a partir da qual o cano não puxa mais.</summary>
        public float SafeRadius => outerRadius + PullReach;

        public static WarpPipe Create(Kind kind, Vector3 position, float yaw, float scale, Transform parent)
        {
            bool trap = kind == Kind.ToArena;
            var go = ModAssets.WarpPipe.Spawn(position, Quaternion.Euler(0f, yaw, 0f), scale, parent);
            go.name = trap ? "BowserMod.FacilityPipe" : "BowserMod.ExitPipe";

            var pipe = go.AddComponent<WarpPipe>();
            pipe.kind = kind;
            pipe.outerRadius = ModelOuterRadius * scale;
            pipe.openingRadius = ModelOpeningRadius * scale;
            pipe.rimHeight = ModelHeight * scale;

            if (trap)
            {
                // achata o cano em vez de enterrar: não atravessa o teto da sala de baixo, e o
                // fundo escuro do cano fica rente ao chão, parecendo um buraco
                pipe.rimHeight = Mathf.Clamp(ModConfig.PipeRimHeight.Value, 0.05f, ModelHeight * scale);
                go.transform.localScale = new Vector3(scale, pipe.rimHeight / ModelHeight, scale);
                go.transform.position = position + Vector3.up * 0.003f;
                // como as minas: dá para descobrir a armadilha com o scan
                ScanNode.Create(go.transform, Vector3.zero, "Green pipe", "Don't step in!", ScanNode.Danger, 1, 25)
                    .transform.position = position + Vector3.up * 0.5f;
                pipe.CreatePortal(position, parent);
                return pipe;
            }

            foreach (var mf in go.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.GetComponent<Renderer>() != null)
                {
                    continue;
                }
                // malha de colisão original do cano
                var col = mf.gameObject.AddComponent<MeshCollider>();
                col.sharedMesh = mf.sharedMesh;
                mf.gameObject.layer = LayerRoom;
                mf.gameObject.tag = SurfaceTags.Stone();
            }
            pipe.CreateTrigger();
            ScanNode.Create(go.transform, Vector3.zero, "Green pipe", "Back to the facility", ScanNode.Info, 1, 60)
                .transform.position = position + Vector3.up * 2f;
            return pipe;
        }

        private GameObject portalGo;

        /// <summary>
        /// Como o buraco do Bongo: a boca do cano mostra a arena lá embaixo, ao vivo, e quem entra cai de verdade
        /// até lá (como o Mario caindo do céu na arena do Bowser no SM64). O Mario (libsm64) não usa a física do
        /// jogo: para ele o cano continua levando direto.
        /// </summary>
        private void CreatePortal(Vector3 position, Transform parent)
        {
            portalGo = new GameObject("BowserMod.FacilityPipePortal");
            portalGo.transform.SetParent(parent, true);
            portalGo.transform.position = position;
            var portal = portalGo.AddComponent<FloorPortal>();
            portal.Radius = Mathf.Max(0.3f, openingRadius - 0.05f);
            portal.FallRadius = Mathf.Max(0.25f, openingRadius - 0.1f);
            portal.SurfaceY = 0.015f;
            portal.SoftEdge = false;
            portal.Destination = () => ArenaManager.Instance != null
                ? Sm64Space.ToWorld(ArenaManager.Instance.Info.Spawn + new Vector3(0f, 30f, 0f)) + Vector3.up * PortalDrop
                : Sm64Space.ArenaOrigin;
            portal.InDestination = Sm64Space.IsInArena;
            portal.CanFall = p => ArenaManager.Instance != null && !Mario.MarioPlayer.IsLocalMario(p) && CanCatch(p, out _, out _);
            portal.OnStartFall = () => ModAudio.Play2D("pipe_enter");
            portal.OnCross = (world, yaw) =>
            {
                Plugin.Log.LogInfo("Local player fell through the facility pipe.");
                ArenaManager.Instance.EnterFromPipe(world, yaw);
            };
        }

        /// <summary>Metros acima do ponto de chegada da arena onde fica o "plano" do cano.</summary>
        private const float PortalDrop = 12f;

        private void OnDestroy()
        {
            if (portalGo != null)
            {
                Destroy(portalGo);
            }
        }

        /// <summary>Depois de voltar da arena, o cano não pega o jogador por alguns segundos.</summary>
        public static void DisarmTrapFor(float seconds)
        {
            disarmedUntil = Time.time + seconds;
        }

        private void CreateTrigger()
        {
            // caixa um pouco maior que o cano (raio 154 e altura 205 unidades = 1,54 x 2,05 no .glb)
            var t = new GameObject("InteractTrigger");
            t.transform.SetParent(transform, false);
            t.layer = LayerInteractable;
            t.tag = "InteractTrigger";
            var box = t.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.center = new Vector3(0f, 1.15f, 0f);
            box.size = new Vector3(3.4f, 2.4f, 3.4f);
            // o jogo pega o InteractTrigger em hit.transform, que é o dono do Rigidbody: preso na plataforma
            // do Fire Sea (Rigidbody cinemático) o raio devolvia a plataforma e o [E] não aparecia
            t.AddComponent<Rigidbody>().isKinematic = true;

            trigger = t.AddComponent<InteractTrigger>();
            trigger.hoverTip = "Back to facility : [E]";
            trigger.disabledHoverTip = "";
            trigger.hoverIcon = HoverIcon();
            trigger.interactable = true;
            trigger.oneHandedItemAllowed = true;
            trigger.twoHandedItemAllowed = true;
            trigger.holdInteraction = false;
            trigger.interactCooldown = true;
            trigger.cooldownTime = 1.5f;
            trigger.onInteract = new InteractEvent();
            trigger.onInteractEarly = new InteractEvent();
            trigger.onInteractEarlyOtherClients = new InteractEvent();
            trigger.onStopInteract = new InteractEvent();
            trigger.onCancelAnimation = new InteractEvent();
            trigger.holdingInteractEvent = new InteractEventFloat();
            trigger.onInteract.AddListener(OnUse);
        }

        internal static Sprite HoverIcon()
        {
            if (hoverIcon != null)
            {
                return hoverIcon;
            }
            foreach (var it in Resources.FindObjectsOfTypeAll<InteractTrigger>())
            {
                if (it.hoverIcon != null)
                {
                    hoverIcon = it.hoverIcon;
                    break;
                }
            }
            return hoverIcon;
        }

        private void OnUse(PlayerControllerB player)
        {
            if (player == null || player != PlayerWarp.Local)
            {
                return;
            }
            ArenaManager.Instance?.LeaveArena();
        }

        // ------------------------------------------------------------------
        // Armadilha (cano da facility)
        // ------------------------------------------------------------------

        private bool CanCatch(PlayerControllerB p, out Vector3 toCenter, out float distance)
        {
            toCenter = Vector3.zero;
            distance = float.MaxValue;
            if (kind != Kind.ToArena || p == null || p != PlayerWarp.Local || p.isPlayerDead || !p.isPlayerControlled
                || p.isClimbingLadder || p.inTerminalMenu || Time.time < disarmedUntil
                || StartOfRound.Instance == null || StartOfRound.Instance.inShipPhase)
            {
                return false;
            }
            var d = transform.position - p.transform.position;
            float above = -d.y;
            if (above < -0.6f || above > rimHeight + TrapAbove)
            {
                return false;
            }
            d.y = 0f;
            toCenter = d;
            distance = d.magnitude;
            return true;
        }

        private void Update()
        {
            if (kind != Kind.ToArena)
            {
                return;
            }
            var p = PlayerWarp.Local;
            // o centro do jogador passou da boca do cano: sugado
            // só o Mario é levado direto: os outros caem pelo portal (FloorPortal)
            if (portalGo != null && !Mario.MarioPlayer.IsLocalMario(p))
            {
                return;
            }
            if (CanCatch(p, out _, out float distance) && distance < openingRadius - 0.1f && ArenaManager.Instance != null)
            {
                Plugin.Log.LogInfo("Local player fell into the facility pipe.");
                ArenaManager.Instance.EnterArena(WarpSound.EnterPipe);
            }
        }

        /// <summary>
        /// Puxa o jogador local para a boca do cano. Chamado antes de PlayerControllerB.Update,
        /// que soma externalForces ao movimento e depois zera.
        /// </summary>
        public static void ApplyPull(PlayerControllerB p)
        {
            var pipe = FacilityPipe.Current;
            float strength = ModConfig.PipePull.Value;
            if (pipe == null || strength <= 0f || !p.IsOwner || !pipe.CanCatch(p, out var toCenter, out float distance)
                || distance > pipe.SafeRadius || distance < 0.01f)
            {
                return;
            }
            float k = 1f - Mathf.Clamp01((distance - pipe.openingRadius) / (pipe.SafeRadius - pipe.openingRadius));
            p.externalForces += toCenter / distance * (PullSpeed * strength * k);
        }
    }
}

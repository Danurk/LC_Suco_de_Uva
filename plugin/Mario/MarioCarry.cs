using System;
using System.Collections.Generic;
using GameNetcodeStuff;
using UnityEngine;

namespace BowserMod.Mario
{
    /// <summary>
    /// Mario carrega itens como no SM64 (o pinguim, a Bob-omb): um só, nas duas mãos, andando devagar
    /// e desajeitado (as ações ACT_HOLD_* do libsm64). O item continua sendo do inventário do jogo; aqui
    /// o libsm64 fica sabendo que há um objeto nas mãos (sm64_mario_set_held) e, quando o Mario solta
    /// (B arremessa scrap sem uso próprio, [G] põe no chão, um golpe derruba), o item sai pelo
    /// DiscardHeldObject do jogo até onde o SM64 o soltou.
    /// </summary>
    internal class MarioCarry
    {
        private const uint ActPlacingDown = 0x00000387;
        private const uint ActFlagAir = 0x00000800;
        private const uint ActFlagIntangible = 0x00001000;
        private const uint ActFlagInvulnerable = 0x00020000;
        private const uint ActFlagSwimming = 0x00002000;

        // objeto arremessado no SM64 (Bob-omb): 25 unidades/quadro para frente, 20 para cima, gravidade 2,5
        private const float ThrowForward = 25f;
        private const float ThrowUp = 20f;
        private const float ThrowGravity = 2.5f;

        private static readonly Dictionary<Type, bool> hasOwnUse = new Dictionary<Type, bool>();

        private readonly MarioPlayer owner;
        private readonly float[] buffer = new float[3];
        private bool holding;
        private Vector3 hand;
        private float lastTip = -100f;

        public MarioCarry(MarioPlayer owner)
        {
            this.owner = owner;
        }

        /// <summary>O libsm64 está com o objeto nas mãos.</summary>
        public bool Holding => holding;

        /// <summary>LMB vira o B do SM64 (arremessar): só scrap sem uso próprio, e nunca o pinguim.</summary>
        public bool WantsB
        {
            get
            {
                var item = owner.Player.currentlyHeldObjectServer;
                return holding && item != null && Throwable(item);
            }
        }

        public static bool Throwable(GrabbableObject item)
        {
            if (item == null || !item.itemProperties.isScrap || item is Items.PenguinItem)
            {
                return false;
            }
            var type = item.GetType();
            if (!hasOwnUse.TryGetValue(type, out bool own))
            {
                var m = type.GetMethod(nameof(GrabbableObject.ItemActivate));
                own = m != null && m.DeclaringType != typeof(GrabbableObject);
                hasOwnUse[type] = own;
            }
            return !own;
        }

        /// <summary>Depois de cada tick: acompanha o item do jogo, solta o que o SM64 soltou e publica as mãos.</summary>
        public void AfterTick(uint action, float faceAngle, bool onLadder)
        {
            int id = owner.MarioId;
            var player = owner.Player;
            var item = player.currentlyHeldObjectServer;
            int held = LibSm64.sm64_mario_held_state(id, buffer, out int release);
            var pos = MarioRuntime.ToWorld(buffer[0], buffer[1], buffer[2]);
            float yaw = MarioRuntime.FaceAngleToYaw(faceAngle);

            if (release != 0 && item != null)
            {
                Release(item, pos, yaw, thrown: release == 2);
                item = null;
            }

            bool want = item != null && !onLadder && CanStartHolding(action);
            if (held == 0 && want)
            {
                LibSm64.sm64_mario_set_held(id, 1, item is Items.PenguinItem ? 1 : 0);
            }
            else if (held == 1 && (item == null || onLadder))
            {
                LibSm64.sm64_mario_set_held(id, 0, 0);
                held = 0;
            }
            holding = held == 1;

            if (holding)
            {
                hand = pos;
            }
            else
            {
                // antes do libsm64 pegar (um tick) ou fora das ações de segurar: na frente da barriga
                hand = owner.WorldPosition + Quaternion.Euler(0f, yaw, 0f) * new Vector3(0f, 0.75f, 0.55f);
            }
            if (item != null && !onLadder)
            {
                MarioHands.Set(player, hand, yaw);
            }
            else
            {
                MarioHands.Clear(player);
            }
        }

        private static bool CanStartHolding(uint action)
        {
            return action != MarioLadder.ActLadder && (action & (ActFlagIntangible | ActFlagInvulnerable)) == 0;
        }

        /// <summary>[G] com o item: põe no chão com a animação do SM64 (no ar, larga na hora).</summary>
        public void PlaceDown(uint action, float faceAngle)
        {
            var item = owner.Player.currentlyHeldObjectServer;
            if (item == null)
            {
                return;
            }
            if (holding && (action & (ActFlagAir | ActFlagSwimming)) == 0 && action != ActPlacingDown)
            {
                LibSm64.sm64_set_mario_action(owner.MarioId, ActPlacingDown);
                return;
            }
            if (action == ActPlacingDown)
            {
                return;
            }
            LibSm64.sm64_mario_set_held(owner.MarioId, 0, 0);
            holding = false;
            Release(item, hand, MarioRuntime.FaceAngleToYaw(faceAngle), thrown: false);
        }

        /// <summary>Mãos cheias: o Mario não pega outro item (como no SM64, um de cada vez).</summary>
        public void HandsFullTip()
        {
            if (Time.time - lastTip < 4f)
            {
                return;
            }
            lastTip = Time.time;
            World.Hints.Note("Hands full. Put it down : [G]");
        }

        private void Release(GrabbableObject item, Vector3 from, float yaw, bool thrown)
        {
            var target = thrown ? ThrowLanding(from, yaw) : FloorBelow(from, from);
            target += Vector3.up * item.itemProperties.verticalOffset;
            // o item sai de onde está (nas mãos) e cai até o alvo, aqui e nos outros clientes
            owner.Player.DiscardHeldObject(placeObject: true, parentObjectTo: null, placePosition: target, matchRotationOfParent: false);
            MarioHands.Clear(owner.Player);
            Plugin.Log.LogInfo($"Mario {(thrown ? "threw" : "put down")} {item.itemProperties.itemName}.");
        }

        /// <summary>Trajetória do objeto arremessado do SM64, em passos de um quadro, até bater em algo.</summary>
        private static Vector3 ThrowLanding(Vector3 from, float yaw)
        {
            float s = MarioRuntime.Scale * 30f;
            var forward = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
            var velocity = forward * (ThrowForward * s) + Vector3.up * (ThrowUp * s);
            float gravity = ThrowGravity * MarioRuntime.Scale * 900f;
            int mask = StartOfRound.Instance.collidersAndRoomMaskAndDefault;
            var p = from;
            const float dt = 1f / 30f;
            for (int i = 0; i < 90; i++)
            {
                var next = p + velocity * dt;
                if (Physics.Linecast(p, next, out var hit, mask, QueryTriggerInteraction.Ignore))
                {
                    // bateu numa parede: cai junto dela; no chão: ali mesmo
                    var back = hit.normal.y > 0.5f ? hit.point : hit.point + hit.normal * 0.25f;
                    return FloorBelow(back + Vector3.up * 0.1f, from);
                }
                p = next;
                velocity += Vector3.down * (gravity * dt);
            }
            return FloorBelow(p, from);
        }

        private static Vector3 FloorBelow(Vector3 p, Vector3 fallback)
        {
            int mask = StartOfRound.Instance.collidersAndRoomMaskAndDefault;
            if (Physics.Raycast(p + Vector3.up * 0.2f, Vector3.down, out var hit, 80f, mask, QueryTriggerInteraction.Ignore))
            {
                return hit.point;
            }
            return fallback;
        }
    }

    /// <summary>
    /// Onde ficam as mãos de cada Mario (o local e os bonecos de outros jogadores), para o item segurado
    /// ser desenhado nelas e não na mão escondida do funcionário (patch em GrabbableObject.LateUpdate).
    /// </summary>
    internal static class MarioHands
    {
        private const float TickTime = 1f / 30f;

        private struct Hand
        {
            public Vector3 Prev;
            public Vector3 Curr;
            public float Yaw;
            public float Time;
        }

        private static readonly Dictionary<int, Hand> hands = new Dictionary<int, Hand>();
        private static readonly Dictionary<GrabbableObject, Renderer[]> renderers = new Dictionary<GrabbableObject, Renderer[]>();

        public static void Set(PlayerControllerB player, Vector3 position, float yaw)
        {
            int key = (int)player.playerClientId;
            var h = hands.TryGetValue(key, out var old) ? old : new Hand { Curr = position };
            h.Prev = h.Curr;
            h.Curr = position;
            h.Yaw = yaw;
            h.Time = Time.time;
            hands[key] = h;
        }

        public static void Clear(PlayerControllerB player)
        {
            if (player != null)
            {
                hands.Remove((int)player.playerClientId);
            }
        }

        public static bool Has(PlayerControllerB player) => player != null && hands.ContainsKey((int)player.playerClientId);

        /// <summary>A última posição (sem interpolar), para mandar pela rede.</summary>
        public static bool TryGetLatest(PlayerControllerB player, out Vector3 position, out float yaw)
        {
            position = default;
            yaw = 0f;
            if (player == null || !hands.TryGetValue((int)player.playerClientId, out var h))
            {
                return false;
            }
            position = h.Curr;
            yaw = h.Yaw;
            return true;
        }

        public static bool TryGet(PlayerControllerB player, out Vector3 position, out float yaw)
        {
            position = default;
            yaw = 0f;
            if (player == null || !hands.TryGetValue((int)player.playerClientId, out var h))
            {
                return false;
            }
            position = Vector3.Lerp(h.Prev, h.Curr, Mathf.Clamp01((Time.time - h.Time) / TickTime));
            yaw = h.Yaw;
            return true;
        }

        /// <summary>Depois do LateUpdate do item: apoiado nas mãos do Mario, de pé como no chão, virado para onde ele olha.</summary>
        public static void Place(GrabbableObject item)
        {
            if (item.playerHeldBy == null || item.isPocketed || !TryGet(item.playerHeldBy, out var hand, out float yaw))
            {
                return;
            }
            var rest = item.itemProperties.restingRotation;
            item.transform.rotation = Quaternion.Euler(rest.x, yaw + rest.y, rest.z);
            item.transform.position = hand;
            if (!TryBounds(item, out var b))
            {
                return;
            }
            // como no SM64: a base do objeto no HOLP, centralizado
            item.transform.position += hand - new Vector3(b.center.x, b.min.y, b.center.z);
        }

        private static bool TryBounds(GrabbableObject item, out Bounds bounds)
        {
            bounds = default;
            if (!renderers.TryGetValue(item, out var list) || list == null)
            {
                if (renderers.Count > 64)
                {
                    renderers.Clear();
                }
                list = item.GetComponentsInChildren<Renderer>(true);
                renderers[item] = list;
            }
            bool any = false;
            foreach (var r in list)
            {
                // o ScanNode tem um cubo com renderer (layer 22)
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy || r.gameObject.layer == 22 || !(r is MeshRenderer || r is SkinnedMeshRenderer))
                {
                    continue;
                }
                if (!any)
                {
                    bounds = r.bounds;
                    any = true;
                }
                else
                {
                    bounds.Encapsulate(r.bounds);
                }
            }
            return any;
        }
    }
}

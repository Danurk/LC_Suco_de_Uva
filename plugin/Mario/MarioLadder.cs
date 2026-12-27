using UnityEngine;

namespace BowserMod.Mario
{
    /// <summary>
    /// Escadas do jogo com o Mario, do jeito que o funcionário sobe: [E] agarra e solta, W/S sobe e
    /// desce na velocidade do jogo (climbSpeed), com a animação de subir na barra do SM64. Chegando no
    /// topo ele sobe na borda com a animação do SM64 e termina no ponto de cima da escada. Pulo solta
    /// para trás (como numa barra do SM64), agachar só solta. A ação ACT_LC_LADDER vem do patch do libsm64.
    /// </summary>
    internal class MarioLadder
    {
        public const uint ActLadder = 0x0010037F;
        private const uint ActFreefall = 0x0100088C;
        private const uint ActWallKickAir = 0x03000886;

        private const float TickTime = 1f / 30f;
        // na barra do SM64 o Mario segura a barra na origem e o corpo fica atrás dela: a origem vai
        // para dentro da escada (até os degraus, medidos ao agarrar) e o corpo fica onde o funcionário ficaria
        private const float DefaultPoleOffset = 0.35f;
        // sem degraus com colisão, só a parede: as mãos ficam essa distância na frente dela
        private const float WallGap = 0.1f;
        // dos pés até as mãos: com elas no topo da escada, sobe na borda
        private const float TopReach = 1.6f;
        // origem da subida na borda: um pouco à frente da escada, na altura do topo
        private const float LedgeForward = 0.45f;
        private const float SnapTime = 0.2f;
        private const float HeadHeight = 1.6f;

        private enum Phase { Snap, Climb, Top }

        private readonly MarioPlayer owner;
        private InteractTrigger trigger;
        private Phase phase;
        private Vector3 feet;
        private Vector3 snapFrom;
        private float snapTimer;
        private Vector3 edge;
        private Vector3 target;
        private float yaw;
        private Vector3 forward;
        private float poleOffset;
        private bool prevA;
        private bool prevZ;
        private GrabbableObject hiddenItem;

        public MarioLadder(MarioPlayer owner)
        {
            this.owner = owner;
        }

        public bool Active => trigger != null;

        /// <summary>[E] numa escada: agarra, ou solta se já estiver nela.</summary>
        public void Use(InteractTrigger t)
        {
            if (t == trigger)
            {
                Release(ActFreefall);
                return;
            }
            if (!t.interactable || owner.Player.isInHangarShipRoom || t.ladderHorizontalPosition == null ||
                t.topOfLadderPosition == null || t.bottomOfLadderPosition == null)
            {
                return;
            }
            if (Active)
            {
                Cancel();
            }
            trigger = t;
            yaw = (t.ladderPlayerPositionNode != null ? t.ladderPlayerPositionNode : t.ladderHorizontalPosition).eulerAngles.y;
            forward = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
            float bottom = t.bottomOfLadderPosition.position.y + 0.3f;
            float top = Mathf.Max(bottom, t.topOfLadderPosition.position.y - TopReach - 0.1f);
            var h = t.ladderHorizontalPosition.position;
            float y = Mathf.Clamp(owner.WorldPosition.y, bottom, top);
            poleOffset = MeasurePoleOffset(new Vector3(h.x, y, h.z));
            feet = new Vector3(h.x, y, h.z) + forward * poleOffset;
            snapFrom = owner.WorldPosition;
            snapTimer = 0f;
            phase = Phase.Snap;
            prevA = prevZ = true; // a tecla que já estava apertada não solta na hora
            t.usingLadder = true;
            t.hoverTip = "Let go : [LMB]";
            t.onInteractEarly?.Invoke(null);
            var held = owner.Player.currentlyHeldObjectServer;
            if (t.hidePlayerItem && held != null)
            {
                held.EnableItemMeshes(enable: false);
                hiddenItem = held;
            }
        }

        /// <summary>Antes do tick: põe o Mario na escada e consome a entrada (o libsm64 não deve andar nem pular).</summary>
        public void BeforeTick(ref LibSm64.MarioInputs input, float progress)
        {
            bool a = input.buttonA != 0;
            bool z = input.buttonZ != 0;
            bool aEdge = a && !prevA;
            bool zEdge = z && !prevZ;
            prevA = a;
            prevZ = z;
            float climb = -input.stickY;
            input.stickX = 0f;
            input.stickY = 0f;
            input.buttonA = 0;
            input.buttonB = 0;
            input.buttonZ = 0;

            switch (phase)
            {
                case Phase.Snap:
                    snapTimer += TickTime;
                    Send(Vector3.Lerp(snapFrom, feet, Mathf.SmoothStep(0f, 1f, snapTimer / SnapTime)), 0f, top: false);
                    if (snapTimer >= SnapTime)
                    {
                        phase = Phase.Climb;
                    }
                    return;

                case Phase.Climb:
                    if (aEdge)
                    {
                        JumpOff();
                        return;
                    }
                    if (zEdge)
                    {
                        Release(ActFreefall);
                        return;
                    }
                    float speed = climb * owner.Player.climbSpeed;
                    // como o jogo: o corpo (atrás da origem) não atravessa teto nem chão
                    var body = feet - forward * poleOffset;
                    int mask = StartOfRound.Instance.allPlayersCollideWithMask;
                    if (speed > 0f && Physics.Raycast(body + Vector3.up * HeadHeight, Vector3.up, 0.15f, mask, QueryTriggerInteraction.Ignore))
                    {
                        speed = 0f;
                    }
                    if (speed < 0f && Physics.Raycast(body + Vector3.up * 0.1f, Vector3.down, 0.15f, mask, QueryTriggerInteraction.Ignore))
                    {
                        Release(ActFreefall);
                        return;
                    }
                    feet.y += speed * TickTime;
                    if (feet.y < trigger.bottomOfLadderPosition.position.y)
                    {
                        Release(ActFreefall);
                        return;
                    }
                    if (feet.y + TopReach > trigger.topOfLadderPosition.position.y)
                    {
                        StartTop();
                        Send(edge, 0f, top: true);
                        return;
                    }
                    Send(feet, speed * TickTime / MarioRuntime.Scale, top: false);
                    return;

                case Phase.Top:
                    // a origem fica na borda enquanto o corpo sobe; na segunda metade vai para o topo da escada
                    float k = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.45f, 1f, Mathf.Clamp01(progress)));
                    Send(Vector3.Lerp(edge, target, k), 0f, top: true);
                    return;
            }
        }

        /// <summary>Depois do tick: a ação saiu da escada (fim da subida na borda, ou golpe/queda do SM64).</summary>
        public void AfterTick(uint action)
        {
            if (!Active || action == ActLadder)
            {
                return;
            }
            if (phase == Phase.Top)
            {
                owner.PlaceAt(target);
            }
            Cleanup();
        }

        /// <summary>
        /// Distância do ponto do funcionário até onde as mãos seguram, por raios para a escada em várias
        /// alturas: se uns acertam mais perto que outros, os mais perto são degraus (as mãos vão neles);
        /// todos iguais é só a parede atrás. Cada escada do jogo tem uma distância diferente.
        /// </summary>
        private float MeasurePoleOffset(Vector3 at)
        {
            int mask = StartOfRound.Instance.collidersAndRoomMaskAndDefault;
            float near = float.MaxValue, far = 0f;
            for (float k = 0.3f; k <= 1.8f; k += 0.1f)
            {
                if (Physics.Raycast(at + Vector3.up * k, forward, out var hit, 1.5f, mask, QueryTriggerInteraction.Ignore))
                {
                    near = Mathf.Min(near, hit.distance);
                    far = Mathf.Max(far, hit.distance);
                }
            }
            float offset = near == float.MaxValue ? DefaultPoleOffset
                : far - near > 0.04f ? near + 0.02f
                : near - WallGap;
            if (offset < 0.1f || offset > 1.2f)
            {
                offset = DefaultPoleOffset;
            }
            Plugin.Log.LogInfo($"Mario ladder: hands {offset:F2} m ahead (rays {(near == float.MaxValue ? "missed" : $"{near:F2}-{far:F2} m")}).");
            return offset;
        }

        private void StartTop()
        {
            phase = Phase.Top;
            var top = trigger.topOfLadderPosition.position;
            edge = new Vector3(feet.x, top.y, feet.z) + forward * (LedgeForward - poleOffset);
            target = top;
            // como o jogo: se algo bloqueia o caminho até o topo, para antes
            var from = edge + Vector3.up;
            if (Physics.Linecast(from, top + Vector3.up, out var hit, StartOfRound.Instance.collidersAndRoomMaskAndDefault, QueryTriggerInteraction.Ignore))
            {
                var dir = (top - edge).normalized;
                target = edge + dir * Mathf.Max(hit.distance - 0.4f, 0f);
            }
        }

        private void JumpOff()
        {
            int id = owner.MarioId;
            var body = MarioRuntime.ToSm64(feet - forward * poleOffset);
            LibSm64.sm64_set_mario_position(id, body.x, body.y, body.z);
            LibSm64.sm64_set_mario_faceangle(id, -(yaw + 180f) * Mathf.Deg2Rad);
            LibSm64.sm64_set_mario_forward_velocity(id, 0f);
            LibSm64.sm64_set_mario_action(id, ActWallKickAir);
            Cleanup();
        }

        private void Release(uint action)
        {
            int id = owner.MarioId;
            var body = MarioRuntime.ToSm64(feet - forward * poleOffset);
            LibSm64.sm64_set_mario_position(id, body.x, body.y, body.z);
            LibSm64.sm64_set_mario_forward_velocity(id, 0f);
            LibSm64.sm64_set_mario_action(id, action);
            Cleanup();
        }

        /// <summary>Sai da escada sem mexer no Mario (golpe, teleporte, fim da transformação).</summary>
        public void Cancel()
        {
            if (Active)
            {
                Cleanup();
            }
        }

        private void Cleanup()
        {
            var t = trigger;
            trigger = null;
            if (hiddenItem != null)
            {
                if (hiddenItem == owner.Player.currentlyHeldObjectServer)
                {
                    hiddenItem.EnableItemMeshes(enable: true);
                }
                hiddenItem = null;
            }
            if (t != null)
            {
                t.usingLadder = false;
                t.hoverTip = "Climb : [LMB]";
                t.onInteract?.Invoke(null);
            }
        }

        private void Send(Vector3 world, float climbPerFrame, bool top)
        {
            var p = MarioRuntime.ToSm64(world);
            LibSm64.sm64_mario_ladder(owner.MarioId, p.x, p.y, p.z, -yaw * Mathf.Deg2Rad, climbPerFrame, top ? 1 : 0);
        }
    }
}

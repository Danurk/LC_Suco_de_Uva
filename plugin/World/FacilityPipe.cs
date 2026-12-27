using Unity.Netcode;
using UnityEngine;

namespace BowserMod.World
{
    /// <summary>
    /// O host escolhe onde o cano aparece dentro da facility depois que o nível é gerado
    /// e manda a posição para todos. Cada cliente cria o seu cano local.
    /// </summary>
    internal static class FacilityPipe
    {
        private const float ClearRadius = 1.4f;
        private const float ClearHeight = 2.4f;
        private const float MinDistanceFromEntrance = 25f;

        public static WarpPipe Current;
        public static Vector3 Position;
        public static float Yaw;

        /// <summary>Se o cano está dentro da facility (o normal) ou do lado de fora (tecla de teste).</summary>
        public static bool Inside = true;

        public static bool Exists => Current != null;

        public static void Register()
        {
            Net.On("PipeSpawn", OnPipeSpawn);
        }

        /// <summary>Host: chamado depois de GeneratedFloorPostProcessing.</summary>
        public static void HostTrySpawn()
        {
            if (!Net.IsHost)
            {
                return;
            }
            var rng = new System.Random(StartOfRound.Instance.randomMapSeed + 0x5364);
            if (rng.NextDouble() >= ModConfig.PipeSpawnChance.Value)
            {
                Plugin.Log.LogInfo("No pipe on this moon (spawn chance roll failed).");
                return;
            }
            if (TryFindSpot(rng, out var pos, out float yaw))
            {
                HostSpawnAt(pos, yaw, inside: true);
            }
            else
            {
                Plugin.Log.LogWarning("Could not find a free spot for the pipe in the facility.");
            }
        }

        public static void HostSpawnAt(Vector3 pos, float yaw, bool inside)
        {
            Net.ToAll("PipeSpawn", w =>
            {
                w.WriteValueSafe(pos);
                w.WriteValueSafe(yaw);
                w.WriteValueSafe(inside);
            });
        }

        private static void OnPipeSpawn(ulong sender, FastBufferReader r)
        {
            r.ReadValueSafe(out Vector3 pos);
            r.ReadValueSafe(out float yaw);
            r.ReadValueSafe(out bool inside);
            Despawn();
            if (!Assets.ModAssets.TryLoad())
            {
                return;
            }
            var container = RoundManager.Instance != null ? RoundManager.Instance.mapPropsContainer : null;
            if (container == null)
            {
                container = GameObject.FindGameObjectWithTag("MapPropsContainer");
            }
            Current = WarpPipe.Create(WarpPipe.Kind.ToArena, pos, yaw, Sm64Space.FacilityPipeScale, container != null ? container.transform : null);
            Position = pos;
            Yaw = yaw;
            Inside = inside;
            Plugin.Log.LogInfo($"Pipe spawned {(inside ? "inside" : "outside")} the facility at {pos}.");
        }

        public static void Despawn()
        {
            if (Current != null)
            {
                Object.Destroy(Current.gameObject);
            }
            Current = null;
        }

        /// <summary>
        /// Ponto de saída ao voltar da arena: no chão ao lado do cano, fora do alcance da sucção,
        /// olhando para o cano. Tenta a frente primeiro e depois gira até achar um lugar livre.
        /// </summary>
        public static bool TryGetReturnPoint(out Vector3 pos, out float yaw, out bool inside)
        {
            inside = true;
            if (Current != null)
            {
                inside = Inside;
                int mask = StartOfRound.Instance.collidersAndRoomMaskAndDefault;
                float radius = Current.SafeRadius + 0.5f;
                for (int i = 0; i < 8; i++)
                {
                    float angle = Yaw + (i % 2 == 0 ? 1 : -1) * ((i + 1) / 2) * 45f;
                    var dir = Quaternion.Euler(0f, angle, 0f) * Vector3.forward;
                    var start = Position + Vector3.up * 1.2f;
                    // caminho do cano até o ponto livre (sem parede no meio) e chão embaixo
                    if (Physics.Raycast(start, dir, radius + 0.4f, mask, QueryTriggerInteraction.Ignore))
                    {
                        continue;
                    }
                    if (!Physics.Raycast(start + dir * radius, Vector3.down, out var hit, 3f, mask, QueryTriggerInteraction.Ignore))
                    {
                        continue;
                    }
                    pos = hit.point + Vector3.up * 0.1f;
                    yaw = angle + 180f;
                    return true;
                }
                // nada livre: na frente mesmo
                yaw = Yaw + 180f;
                pos = Position + Quaternion.Euler(0f, Yaw, 0f) * Vector3.forward * radius + Vector3.up * 0.5f;
                return true;
            }
            // sem cano (ex.: tecla de teste): volta pela entrada principal, do lado de dentro
            foreach (var e in Object.FindObjectsOfType<EntranceTeleport>())
            {
                if (e.entranceId == 0 && !e.isEntranceToBuilding && e.entrancePoint != null)
                {
                    pos = e.entrancePoint.position;
                    yaw = e.entrancePoint.eulerAngles.y;
                    return true;
                }
            }
            pos = Vector3.zero;
            yaw = 0f;
            return false;
        }

        private static bool TryFindSpot(System.Random rng, out Vector3 pos, out float yaw)
        {
            pos = Vector3.zero;
            yaw = 0f;
            var nodes = RoundManager.Instance.insideAINodes;
            if (nodes == null || nodes.Length == 0)
            {
                return false;
            }
            Vector3? entrance = null;
            foreach (var e in Object.FindObjectsOfType<EntranceTeleport>())
            {
                if (e.entranceId == 0 && !e.isEntranceToBuilding && e.entrancePoint != null)
                {
                    entrance = e.entrancePoint.position;
                }
            }
            int mask = StartOfRound.Instance.collidersAndRoomMaskAndDefault;
            for (int attempt = 0; attempt < 60; attempt++)
            {
                var node = nodes[rng.Next(nodes.Length)];
                if (node == null)
                {
                    continue;
                }
                var p = node.transform.position;
                if (entrance.HasValue && Vector3.Distance(p, entrance.Value) < MinDistanceFromEntrance)
                {
                    continue;
                }
                if (!Physics.Raycast(p + Vector3.up * 1.5f, Vector3.down, out var hit, 5f, mask, QueryTriggerInteraction.Ignore))
                {
                    continue;
                }
                var floor = hit.point;
                var bottom = floor + Vector3.up * (ClearRadius + 0.15f);
                var top = floor + Vector3.up * ClearHeight;
                if (Physics.CheckCapsule(bottom, top, ClearRadius, mask, QueryTriggerInteraction.Ignore))
                {
                    continue;
                }
                pos = floor;
                yaw = rng.Next(0, 8) * 45f;
                return true;
            }
            return false;
        }
    }
}

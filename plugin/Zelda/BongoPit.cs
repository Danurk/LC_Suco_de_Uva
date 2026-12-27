using BowserMod.Assets;
using BowserMod.World;
using Unity.Netcode;
using UnityEngine;

namespace BowserMod.Zelda
{
    /// <summary>
    /// O buraco escuro na facility (o poço do Shadow Temple que leva à sala do Bongo Bongo). O host sorteia se há um
    /// nesta lua e onde (como o cano do Bowser) e manda a posição; cada cliente cria o seu. Pisou no meio: cai (vai
    /// para o tambor). 3,6 m de largura, longe da entrada e do cano.
    ///
    /// Como o portal das Backrooms (estilo Immersive Portals): o disco mostra, ao vivo, a arena lá embaixo (uma
    /// segunda câmera no ponto correspondente, bem acima do tambor; a imagem vai no disco com coordenadas de tela).
    /// Quem pisa no meio deixa de colidir com o chão ali, cai de verdade e, ao passar do plano, continua a queda
    /// em cima do tambor, sem corte. Depois que o Bongo morre o buraco se fecha (some), para ninguém cair de novo.
    /// </summary>
    internal sealed class BongoPit : MonoBehaviour
    {
        public static BongoPit Current;

        private const float Radius = 1.25f;
        private const float FallRadius = 0.8f; // with the body round it (0.4) nobody scrapes the rim
        private const float MinDistanceFromEntrance = 25f;
        private const float MinDistanceFromFireExit = 9f;

        /// <summary>Altura (unidades do OoT) acima do tambor onde o centro do buraco "fica" do lado de lá.</summary>
        private const float DropHeight = 420f;
        private float nextDrum;
        private bool sealedShut;
        private FloorPortal portal;

        public static void Register()
        {
            Net.On("BgPit", (s, r) =>
            {
                r.ReadValueSafe(out bool on);
                r.ReadValueSafe(out Vector3 pos);
                Despawn();
                if (on)
                {
                    Spawn(pos);
                }
            });
        }

        /// <summary>Host: depois que o nível foi gerado.</summary>
        public static void HostTrySpawn()
        {
            if (!Net.IsHost || RoundManager.Instance == null)
            {
                return;
            }
            var rng = new System.Random(StartOfRound.Instance.randomMapSeed + 0x0B0B);
            if (rng.NextDouble() >= ModConfig.BongoPitChance.Value)
            {
                Plugin.Log.LogInfo("No Bongo Bongo pit on this moon (chance roll failed).");
                return;
            }
            if (TryFindSpot(rng, out var pos))
            {
                HostSpawnAt(pos);
            }
            else
            {
                Plugin.Log.LogWarning("Could not find a free spot for the Bongo Bongo pit.");
            }
        }

        public static void HostSpawnAt(Vector3 pos)
        {
            Net.ToAll("BgPit", w =>
            {
                w.WriteValueSafe(true);
                w.WriteValueSafe(pos);
            });
        }

        private static void Spawn(Vector3 pos)
        {
            if (!ModAssets.TryLoad())
            {
                return;
            }
            var container = RoundManager.Instance != null && RoundManager.Instance.mapPropsContainer != null
                ? RoundManager.Instance.mapPropsContainer.transform
                : null;
            var go = new GameObject("BowserMod.BongoPit");
            go.transform.SetParent(container, true);
            go.transform.position = pos;
            Current = go.AddComponent<BongoPit>();
            Current.BuildVisual();
            ScanNode.Create(go.transform, new Vector3(0f, 0.6f, 0f), "Dark Pit", "Something is drumming down there", ScanNode.Danger, 1, 30);
            Plugin.Log.LogInfo($"Bongo Bongo pit at {pos}.");
        }

        public static void Despawn()
        {
            if (Current != null)
            {
                Destroy(Current.gameObject);
            }
            Current = null;
        }

        private void BuildVisual()
        {
            portal = gameObject.AddComponent<FloorPortal>();
            portal.Radius = Radius;
            portal.FallRadius = FallRadius;
            portal.Rim = 0.1f;
            portal.Destination = () => Oot.ToWorld(new Vector3(-50f, DropHeight, 380f));
            portal.InDestination = BongoArena.IsInArena;
            portal.OnCross = BongoArena.EnterFromPit;
        }

        /// <summary>O Bongo morreu: o buraco se fecha (fica só o ponto de volta do portal azul).</summary>
        public static void SealCurrent()
        {
            var pit = Current;
            if (pit == null || pit.sealedShut)
            {
                return;
            }
            pit.sealedShut = true;
            pit.portal?.Seal();
            var scan = pit.GetComponentInChildren<ScanNodeProperties>(true);
            if (scan != null)
            {
                Destroy(scan.gameObject);
            }
            Plugin.Log.LogInfo("Bongo Bongo pit sealed (boss defeated).");
        }

        private void Update()
        {
            var p = PlayerWarp.Local;
            if (sealedShut || p == null || p.isPlayerDead || StartOfRound.Instance.inShipPhase)
            {
                return;
            }
            // o tambor lá embaixo, baixo e espaçado, para quem está por perto
            var d = p.transform.position - transform.position;
            if (new Vector2(d.x, d.z).magnitude < 14f && Time.time > nextDrum)
            {
                nextDrum = Time.time + Random.Range(2.5f, 4.5f);
                ModAudio.PlayAt("oot_bongo_taiko_low", transform.position + Vector3.down * 2f, 0.35f, 2f, 14f);
            }
        }

        /// <summary>Saída do portal azul: no chão ao lado do buraco (fora dele), olhando para ele.</summary>
        public static bool TryGetReturnPoint(out Vector3 pos, out float yaw)
        {
            int mask = StartOfRound.Instance.collidersAndRoomMaskAndDefault;
            if (Current != null)
            {
                var c = Current.transform.position;
                for (int i = 0; i < 8; i++)
                {
                    float angle = i * 45f;
                    var dir = Quaternion.Euler(0f, angle, 0f) * Vector3.forward;
                    var start = c + Vector3.up * 1.2f;
                    float r = Radius + 1f;
                    if (Physics.Raycast(start, dir, r + 0.4f, mask, QueryTriggerInteraction.Ignore))
                    {
                        continue;
                    }
                    if (!Physics.Raycast(start + dir * r, Vector3.down, out var hit, 3f, mask, QueryTriggerInteraction.Ignore))
                    {
                        continue;
                    }
                    pos = hit.point + Vector3.up * 0.1f;
                    yaw = angle + 180f;
                    return true;
                }
            }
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

        private static bool TryFindSpot(System.Random rng, out Vector3 pos)
        {
            pos = Vector3.zero;
            var nodes = RoundManager.Instance.insideAINodes;
            if (nodes == null || nodes.Length == 0)
            {
                return false;
            }
            // longe da entrada principal, e nunca onde alguém chega por uma saída de incêndio (cairia direto no buraco)
            var arrivals = new System.Collections.Generic.List<(Vector3 at, float far)>();
            foreach (var e in Object.FindObjectsOfType<EntranceTeleport>())
            {
                if (!e.isEntranceToBuilding && e.entrancePoint != null)
                {
                    arrivals.Add((e.entrancePoint.position, e.entranceId == 0 ? MinDistanceFromEntrance : MinDistanceFromFireExit));
                }
            }
            int mask = StartOfRound.Instance.collidersAndRoomMaskAndDefault;
            for (int attempt = 0; attempt < 80; attempt++)
            {
                var node = nodes[rng.Next(nodes.Length)];
                if (node == null)
                {
                    continue;
                }
                var p = node.transform.position;
                if (arrivals.Exists(a => Vector3.Distance(p, a.at) < a.far))
                {
                    continue;
                }
                if (FacilityPipe.Exists && Vector3.Distance(p, FacilityPipe.Position) < 12f)
                {
                    continue;
                }
                if (!Physics.Raycast(p + Vector3.up * 1.5f, Vector3.down, out var hit, 5f, mask, QueryTriggerInteraction.Ignore))
                {
                    continue;
                }
                var floor = hit.point;
                // chão reto em volta (o disco não pode ficar pendurado num degrau) e espaço livre em cima
                bool flat = true;
                for (int i = 0; i < 8 && flat; i++)
                {
                    var dir = Quaternion.Euler(0f, i * 45f, 0f) * Vector3.forward;
                    if (!Physics.Raycast(floor + dir * Radius + Vector3.up * 0.5f, Vector3.down, out var h2, 1f, mask, QueryTriggerInteraction.Ignore)
                        || Mathf.Abs(h2.point.y - floor.y) > 0.15f)
                    {
                        flat = false;
                    }
                }
                if (!flat || Physics.CheckCapsule(floor + Vector3.up * (Radius + 0.15f), floor + Vector3.up * 2.4f, Radius, mask, QueryTriggerInteraction.Ignore))
                {
                    continue;
                }
                pos = floor;
                return true;
            }
            return false;
        }
    }
}

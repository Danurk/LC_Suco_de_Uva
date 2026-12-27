using System.Collections.Generic;
using GameNetcodeStuff;
using Unity.Netcode;
using UnityEngine;

namespace BowserMod.Mario
{
    /// <summary>
    /// Mario no multiplayer. Quem virou Mario manda a pose a cada tick (30 Hz, sem garantia de entrega:
    /// pose velha não serve para nada) e os outros desenham um boneco com o libsm64 no lugar do
    /// funcionário. O movimento do jogador em si já vai pela rede do jogo (o PlayerControllerB fica onde
    /// o Mario está); aqui é só o visual. Sem pose por um tempo (saiu da partida, travou) o boneco some.
    /// </summary>
    internal static class MarioNet
    {
        private const float Timeout = 1.5f;

        private static readonly Dictionary<int, MarioPuppet> puppets = new Dictionary<int, MarioPuppet>();
        private static bool warnedNoRuntime;

        /// <summary>Este jogador (outro, não o local) está desenhado aqui como Mario, com o funcionário escondido?</summary>
        public static bool Drawn(PlayerControllerB p) => p != null && puppets.TryGetValue((int)p.playerClientId, out var puppet) && puppet != null;

        public static void RegisterMessages()
        {
            // cliente -> host: o host confere que quem mandou é dono daquele jogador e repassa aos outros
            Net.On("MPoseUp", (s, r) => Relay("MPose", s, r, NetworkDelivery.UnreliableSequenced));
            Net.On("MOffUp", (s, r) => Relay("MOff", s, r, NetworkDelivery.Reliable));
            Net.On("MPose", (s, r) => OnPose(r));
            Net.On("MOff", (s, r) => OnOff(r));
        }

        // ------------------------------------------------------------------
        // Envio (Mario local)
        // ------------------------------------------------------------------

        /// <summary>Depois de cada tick do Mario local: a pose, com a posição no mundo.</summary>
        public static void SendPose(PlayerControllerB player, int marioId)
        {
            if (!Net.Active || player == null)
            {
                return;
            }
            LibSm64.sm64_mario_get_pose(marioId, out var pose);
            var world = MarioRuntime.ToWorld(pose.posX, pose.posY, pose.posZ);
            // o boneco é desenhado em volta da própria origem; a posição vai à parte, no mundo
            pose.posX = pose.posY = pose.posZ = 0f;
            byte index = (byte)player.playerClientId;
            // item nas mãos: onde desenhar (os outros não rodam o libsm64 deste Mario)
            bool hasHand = MarioHands.TryGetLatest(player, out var hand, out float handYaw);
            Net.ToHost("MPoseUp", w =>
            {
                w.WriteValueSafe(index);
                w.WriteValueSafe(world);
                w.WriteValueSafe(pose);
                w.WriteValueSafe(hasHand);
                w.WriteValueSafe(hand);
                w.WriteValueSafe(handYaw);
            }, NetworkDelivery.UnreliableSequenced);
        }

        /// <summary>O Mario local acabou: os outros voltam a ver o funcionário na hora.</summary>
        public static void SendOff(PlayerControllerB player)
        {
            if (!Net.Active || player == null)
            {
                return;
            }
            byte index = (byte)player.playerClientId;
            Net.ToHost("MOffUp", w => w.WriteValueSafe(index));
        }

        private static void Relay(string name, ulong sender, FastBufferReader r, NetworkDelivery delivery)
        {
            if (!Net.IsHost)
            {
                return;
            }
            r.ReadValueSafe(out byte index);
            var player = Player(index);
            if (player == null || player.actualClientId != sender)
            {
                return;
            }
            var payload = new byte[r.Length - r.Position];
            r.ReadBytesSafe(ref payload, payload.Length);
            Net.ToAll(name, w =>
            {
                w.WriteValueSafe(index);
                w.WriteBytesSafe(payload);
            }, delivery, except: sender);
        }

        // ------------------------------------------------------------------
        // Recebimento (bonecos)
        // ------------------------------------------------------------------

        private static PlayerControllerB Player(int index)
        {
            var all = StartOfRound.Instance != null ? StartOfRound.Instance.allPlayerScripts : null;
            return all != null && index >= 0 && index < all.Length ? all[index] : null;
        }

        private static void OnPose(FastBufferReader r)
        {
            r.ReadValueSafe(out byte index);
            r.ReadValueSafe(out Vector3 world);
            r.ReadValueSafe(out LibSm64.MarioPose pose);
            r.ReadValueSafe(out bool hasHand);
            r.ReadValueSafe(out Vector3 hand);
            r.ReadValueSafe(out float handYaw);
            var player = Player(index);
            if (player == null || player == GameNetworkManager.Instance.localPlayerController)
            {
                return;
            }
            if (hasHand)
            {
                MarioHands.Set(player, hand, handYaw);
            }
            else
            {
                MarioHands.Clear(player);
            }
            if (!puppets.TryGetValue(index, out var puppet) || puppet == null)
            {
                if (!MarioRuntime.Init())
                {
                    if (!warnedNoRuntime)
                    {
                        warnedNoRuntime = true;
                        Plugin.Log.LogWarning($"Another player is Mario, but it can't be drawn here: {MarioRuntime.Error}");
                    }
                    return;
                }
                puppet = MarioPuppet.Create(player);
                if (puppet == null)
                {
                    return;
                }
                puppets[index] = puppet;
                Plugin.Log.LogInfo($"{player.playerUsername} is Mario (drawing puppet).");
            }
            puppet.Apply(world, ref pose);
        }

        private static void OnOff(FastBufferReader r)
        {
            r.ReadValueSafe(out byte index);
            Remove(index);
        }

        private static void Remove(int index)
        {
            MarioHands.Clear(Player(index));
            if (puppets.TryGetValue(index, out var puppet))
            {
                puppets.Remove(index);
                if (puppet != null)
                {
                    puppet.Despawn();
                }
            }
        }

        /// <summary>Boneco sem pose há muito tempo, ou jogador que morreu/saiu: some.</summary>
        public static void Expire(MarioPuppet puppet, int index)
        {
            if (puppets.TryGetValue(index, out var p) && p == puppet)
            {
                puppets.Remove(index);
            }
            puppet.Despawn();
        }

        public static bool Stale(float lastPose) => Time.time - lastPose > Timeout;
    }

    /// <summary>O Mario de outro jogador, desenhado aqui com a pose que veio pela rede.</summary>
    internal class MarioPuppet : MonoBehaviour
    {
        private const float TickTime = 1f / 30f;

        private PlayerControllerB player;
        private int index;
        private int marioId = -1;
        private MarioRenderer view;
        private Vector3 prevWorld, currWorld;
        private bool hasPose;
        private float lastPose;
        private bool destroyed;
        private readonly List<Renderer> hidden = new List<Renderer>();

        public static MarioPuppet Create(PlayerControllerB player)
        {
            int id = LibSm64.sm64_mario_create_puppet();
            if (id < 0)
            {
                return null;
            }
            var go = new GameObject("BowserMod.MarioPuppet." + player.playerClientId);
            var p = go.AddComponent<MarioPuppet>();
            p.player = player;
            p.index = (int)player.playerClientId;
            p.marioId = id;
            p.view = new MarioRenderer("BowserMod.MarioPuppetMesh", 0, localSpace: true);
            p.view.Root.transform.SetParent(go.transform, false);
            p.lastPose = Time.time;
            return p;
        }

        /// <summary>Pose nova: desenha o quadro (o anterior vira a base da interpolação).</summary>
        public void Apply(Vector3 world, ref LibSm64.MarioPose pose)
        {
            if (destroyed)
            {
                return;
            }
            prevWorld = hasPose ? currWorld : world;
            currWorld = world;
            hasPose = true;
            lastPose = Time.time;
            LibSm64.sm64_mario_puppet_render(marioId, ref pose, ref view.Buffers);
            view.OnTick(Vector3.zero);
        }

        private void LateUpdate()
        {
            if (destroyed)
            {
                return;
            }
            if (player == null || player.isPlayerDead || !player.isPlayerControlled || MarioNet.Stale(lastPose))
            {
                MarioNet.Expire(this, index);
                return;
            }
            HideBody();
            if (!hasPose)
            {
                return;
            }
            float alpha = Mathf.Clamp01((Time.time - lastPose) / TickTime);
            transform.position = Vector3.Lerp(prevWorld, currWorld, alpha);
            view.Interpolate(alpha);
        }

        /// <summary>Esconde o funcionário (de novo a cada frame: o jogo religa os renderers em vários lugares).</summary>
        private void HideBody()
        {
            foreach (var r in new Renderer[] { player.thisPlayerModel, player.thisPlayerModelLOD1, player.thisPlayerModelLOD2 })
            {
                if (r != null && r.enabled)
                {
                    r.enabled = false;
                    if (!hidden.Contains(r))
                    {
                        hidden.Add(r);
                    }
                }
            }
        }

        public void Despawn()
        {
            if (destroyed)
            {
                return;
            }
            destroyed = true;
            foreach (var r in hidden)
            {
                if (r != null)
                {
                    r.enabled = true;
                }
            }
            hidden.Clear();
            if (marioId >= 0)
            {
                LibSm64.sm64_mario_delete(marioId);
                marioId = -1;
            }
            view?.Destroy();
            view = null;
            Object.Destroy(gameObject);
        }

        private void OnDestroy()
        {
            Despawn();
        }
    }
}

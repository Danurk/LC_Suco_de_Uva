using System.Collections.Generic;
using BowserMod.Mario;
using GameNetcodeStuff;
using Unity.Netcode;
using UnityEngine;

namespace BowserMod.Leon
{
    /// <summary>
    /// O Leon no multiplayer. Quem é Leon manda a pose 15 vezes por segundo (animação, tempo, direção,
    /// inclinação da mira e o que está na mão) e os outros desenham o mesmo modelo no lugar do funcionário
    /// (o modelo vai com o mod: ninguém precisa do RE4). A posição vem do próprio jogo. Tiros (som, clarão,
    /// rastro) vão a todos; o atordoamento de um monstro atingido é aplicado em todos, como a granada do jogo.
    /// </summary>
    internal static class LeonNet
    {
        private const float Timeout = 1.5f;

        public const byte FlagAim = 1;
        public const byte FlagKnife = 2;
        public const byte FlagShotgun = 4;
        // bagos da Shotgun mandados por tiro
        private const int MaxPoints = 16;

        private static readonly Dictionary<int, LeonPuppet> puppets = new Dictionary<int, LeonPuppet>();
        private static readonly Dictionary<string, int> clipIndex = new Dictionary<string, int>();

        /// <summary>Este jogador (outro, não o local) está desenhado aqui como Leon, com o funcionário escondido?</summary>
        public static bool Drawn(PlayerControllerB p) => p != null && puppets.TryGetValue((int)p.playerClientId, out var puppet) && puppet != null;

        public static void RegisterMessages()
        {
            Net.On("LPoseUp", (s, r) => Relay("LPose", s, r, NetworkDelivery.UnreliableSequenced));
            Net.On("LOffUp", (s, r) => Relay("LOff", s, r, NetworkDelivery.Reliable));
            Net.On("LShotUp", (s, r) => Relay("LShot", s, r, NetworkDelivery.Reliable));
            Net.On("LPose", (s, r) => OnPose(r));
            Net.On("LOff", (s, r) =>
            {
                r.ReadValueSafe(out byte index);
                Remove(index);
            });
            Net.On("LShot", (s, r) =>
            {
                r.ReadValueSafe(out byte index);
                r.ReadValueSafe(out byte weapon);
                r.ReadValueSafe(out Vector3 muzzle);
                r.ReadValueSafe(out byte count);
                var points = new Vector3[Mathf.Min(count, MaxPoints)];
                for (int i = 0; i < count; i++)
                {
                    r.ReadValueSafe(out Vector3 p);
                    if (i < points.Length)
                    {
                        points[i] = p;
                    }
                }
                LeonFx.Shot((LeonWeapon)weapon, muzzle, points);
                if (puppets.TryGetValue(index, out var puppet) && puppet != null)
                {
                    puppet.Fired((LeonWeapon)weapon);
                }
            });
            Net.On("LStunUp", (s, r) =>
            {
                r.ReadValueSafe(out ulong id);
                r.ReadValueSafe(out float seconds);
                r.ReadValueSafe(out byte by);
                if (!Net.IsHost || !Net.Owns(s, by))
                {
                    return;
                }
                Net.ToAll("LStun", w =>
                {
                    w.WriteValueSafe(id);
                    w.WriteValueSafe(seconds);
                    w.WriteValueSafe(by);
                });
            });
            Net.On("LStun", (s, r) =>
            {
                r.ReadValueSafe(out ulong id);
                r.ReadValueSafe(out float seconds);
                r.ReadValueSafe(out byte by);
                var spawned = Net.Manager != null ? Net.Manager.SpawnManager : null;
                if (spawned != null && spawned.SpawnedObjects.TryGetValue(id, out var obj) && obj != null)
                {
                    var enemy = obj.GetComponentInChildren<EnemyAI>();
                    if (enemy != null && !enemy.isEnemyDead)
                    {
                        enemy.SetEnemyStunned(true, seconds, Player(by));
                    }
                }
            });
        }

        private static PlayerControllerB Player(int index)
        {
            var all = StartOfRound.Instance != null ? StartOfRound.Instance.allPlayerScripts : null;
            return all != null && index >= 0 && index < all.Length ? all[index] : null;
        }

        /// <summary>Host: confere que quem mandou é dono do jogador e repassa aos outros.</summary>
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

        public static void SendPose(PlayerControllerB player, LeonModel model, float yaw, float pitch, bool aim, bool knife, LeonWeapon weapon)
        {
            if (!Net.Active || player == null || model == null || model.Current == null)
            {
                return;
            }
            if (clipIndex.Count == 0)
            {
                for (int i = 0; i < LeonModel.ClipNames.Count; i++)
                {
                    clipIndex[LeonModel.ClipNames[i]] = i;
                }
            }
            byte clip = (byte)(clipIndex.TryGetValue(model.Current, out int c) ? c : 0);
            float time = model.Time;
            byte index = (byte)player.playerClientId;
            byte flags = (byte)((aim ? FlagAim : 0) | (knife ? FlagKnife : 0) | (weapon == LeonWeapon.Shotgun ? FlagShotgun : 0));
            sbyte p = (sbyte)Mathf.Clamp(Mathf.RoundToInt(pitch), -90, 90);
            Net.ToHost("LPoseUp", w =>
            {
                w.WriteValueSafe(index);
                w.WriteValueSafe(clip);
                w.WriteValueSafe(time);
                w.WriteValueSafe(yaw);
                w.WriteValueSafe(p);
                w.WriteValueSafe(flags);
            }, NetworkDelivery.UnreliableSequenced);
        }

        public static void SendOff(PlayerControllerB player)
        {
            if (!Net.Active || player == null)
            {
                return;
            }
            byte index = (byte)player.playerClientId;
            Net.ToHost("LOffUp", w => w.WriteValueSafe(index));
        }

        public static void SendShot(PlayerControllerB player, LeonWeapon weapon, Vector3 muzzle, Vector3[] points)
        {
            if (!Net.Active || player == null)
            {
                return;
            }
            byte index = (byte)player.playerClientId;
            byte count = (byte)Mathf.Min(points.Length, MaxPoints);
            Net.ToHost("LShotUp", w =>
            {
                w.WriteValueSafe(index);
                w.WriteValueSafe((byte)weapon);
                w.WriteValueSafe(muzzle);
                w.WriteValueSafe(count);
                for (int i = 0; i < count; i++)
                {
                    w.WriteValueSafe(points[i]);
                }
            });
        }

        public static void SendStun(EnemyAI enemy, float seconds)
        {
            if (enemy == null || enemy.NetworkObject == null || !enemy.enemyType.canBeStunned)
            {
                return;
            }
            ulong id = enemy.NetworkObjectId;
            var local = GameNetworkManager.Instance.localPlayerController;
            byte by = (byte)(local != null ? local.playerClientId : 0);
            Net.ToHost("LStunUp", w =>
            {
                w.WriteValueSafe(id);
                w.WriteValueSafe(seconds);
                w.WriteValueSafe(by);
            });
        }

        private static void OnPose(FastBufferReader r)
        {
            r.ReadValueSafe(out byte index);
            r.ReadValueSafe(out byte clip);
            r.ReadValueSafe(out float time);
            r.ReadValueSafe(out float yaw);
            r.ReadValueSafe(out sbyte pitch);
            r.ReadValueSafe(out byte flags);
            var player = Player(index);
            if (player == null || player == GameNetworkManager.Instance.localPlayerController)
            {
                return;
            }
            if (!puppets.TryGetValue(index, out var puppet) || puppet == null)
            {
                puppet = LeonPuppet.Create(player);
                if (puppet == null)
                {
                    return;
                }
                puppets[index] = puppet;
                Plugin.Log.LogInfo($"{player.playerUsername} is Leon (drawing puppet).");
            }
            string name = clip < LeonModel.ClipNames.Count ? LeonModel.ClipNames[clip] : "idle";
            puppet.Apply(name, time, yaw, pitch, flags);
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

        public static void Expire(LeonPuppet puppet, int index)
        {
            if (puppets.TryGetValue(index, out var p) && p == puppet)
            {
                puppets.Remove(index);
            }
            puppet.Despawn();
        }

        public static bool Stale(float lastPose) => Time.time - lastPose > Timeout;
    }

    /// <summary>O Leon de outro jogador, no lugar do funcionário dele.</summary>
    internal class LeonPuppet : MonoBehaviour
    {
        private PlayerControllerB player;
        private int index;
        private LeonModel model;
        private LineRenderer laser;
        private float lastPose;
        private float yaw;
        private float targetYaw;
        private float pitch;
        private byte flags;
        private string clip;
        private float nextStep;
        private float ladderTime;
        private float ladderRecv;
        private float ladderRate;
        private bool destroyed;
        private readonly List<Renderer> hidden = new List<Renderer>();

        public static LeonPuppet Create(PlayerControllerB player)
        {
            var model = LeonModel.Spawn(player.transform.position, player.transform.eulerAngles.y, "BowserMod.LeonPuppet." + player.playerClientId);
            if (model == null)
            {
                return null;
            }
            var go = new GameObject("BowserMod.LeonPuppetCtl." + player.playerClientId);
            var p = go.AddComponent<LeonPuppet>();
            p.player = player;
            p.index = (int)player.playerClientId;
            p.model = model;
            p.laser = LeonFx.CreateLaser(go.transform);
            p.yaw = p.targetYaw = player.transform.eulerAngles.y;
            p.lastPose = Time.time;
            return p;
        }

        /// <summary>Tiro atrás de tiro: o clipe de tiro é o mesmo, então recomeça aqui (a pose só traz o nome).</summary>
        public void Fired(LeonWeapon weapon)
        {
            if (destroyed)
            {
                return;
            }
            model.Weapon = weapon;
            model.SetLoadout(gun: true, knife: false);
            string w = weapon == LeonWeapon.Shotgun ? "sg_" : "gun_";
            model.PlayAim(w + "fire", w + "fire_up", w + "fire_down", pitch / 55f, loop: false, fade: 0.03f, restart: true);
            clip = w + "fire";
        }

        public void Apply(string clipName, float time, float newYaw, float newPitch, byte newFlags)
        {
            if (destroyed)
            {
                return;
            }
            lastPose = Time.time;
            targetYaw = newYaw;
            pitch = newPitch;
            flags = newFlags;
            bool aim = (flags & LeonNet.FlagAim) != 0;
            var weapon = (flags & LeonNet.FlagShotgun) != 0 ? LeonWeapon.Shotgun : LeonWeapon.Punisher;
            model.Weapon = weapon;
            // a Shotgun fica na mão andando (as animações sg_ a seguram)
            bool gun = aim || clipName.StartsWith("gun_") || clipName.StartsWith("sg_");
            model.SetLoadout(gun, (flags & LeonNet.FlagKnife) != 0);
            if (clipName != clip)
            {
                // sons que só o dono tocava: sacar e recarregar
                if (clipName.EndsWith("_draw"))
                {
                    LeonFx.PlayDraw(weapon, player.transform.position);
                }
                else if (clipName.EndsWith("_reload"))
                {
                    LeonFx.PlayReload(weapon, player.transform.position);
                }
            }
            float tilt = pitch / 55f;
            string w = weapon == LeonWeapon.Shotgun ? "sg_" : "gun_";
            if (clipName.StartsWith(w + "fire"))
            {
                model.PlayAim(w + "fire", w + "fire_up", w + "fire_down", tilt, loop: false, fade: 0.05f);
            }
            else if (clipName.StartsWith(w + "aim"))
            {
                model.PlayAim(w + "aim", w + "aim_up", w + "aim_down", tilt, loop: true);
            }
            else
            {
                string bare = clipName.StartsWith("sg_") ? clipName.Substring(3) : clipName;
                bool loop = bare == "idle" || bare == "walk" || bare == "run" || bare == "back" || clipName.StartsWith("hurt_") ||
                            bare.StartsWith("turn_") || clipName == "knife_set" || clipName.StartsWith("ladder");
                float speed = 1f;
                if (clipName.StartsWith("ladder"))
                {
                    // na escada a velocidade segue a do jogador (parado = 0): estima pelo tempo entre poses
                    float len = model.Length(clipName);
                    if (clipName == clip && len > 0f && Time.time > ladderRecv)
                    {
                        ladderRate = Mathf.Clamp(Mathf.Repeat(time - ladderTime, len) / (Time.time - ladderRecv), 0f, 4f);
                    }
                    ladderTime = time;
                    ladderRecv = Time.time;
                    speed = ladderRate;
                }
                model.Play(clipName, 0.15f, loop, speed);
                if (Mathf.Abs(model.Time - time) > 0.25f)
                {
                    model.Time = time;
                }
            }
            clip = clipName;
        }

        private void LateUpdate()
        {
            if (destroyed)
            {
                return;
            }
            if (player == null || player.isPlayerDead || !player.isPlayerControlled || LeonNet.Stale(lastPose))
            {
                LeonNet.Expire(this, index);
                return;
            }
            HideBody();
            yaw = Mathf.LerpAngle(yaw, targetYaw, Mathf.Clamp01(Time.deltaTime * 15f));
            model.transform.SetPositionAndRotation(player.transform.position, Quaternion.Euler(0f, yaw, 0f));
            model.ResetRoot();
            if (model.RightHand != null)
            {
                MarioHands.Set(player, model.RightHand.position, yaw);
            }
            if ((flags & LeonNet.FlagAim) != 0 && model.RightHand != null)
            {
                var dir = Quaternion.Euler(-pitch, yaw, 0f) * Vector3.forward;
                var from = model.Muzzle;
                var to = Physics.Raycast(from, dir, out var hit, 60f, StartOfRound.Instance.collidersAndRoomMaskAndDefault, QueryTriggerInteraction.Ignore)
                    ? hit.point : from + dir * 60f;
                LeonFx.SetLaser(laser, from, to);
            }
            else
            {
                LeonFx.SetLaser(laser, Vector3.zero, Vector3.zero);
            }
            // passos (o funcionário escondido não anda, então os passos dele não tocam)
            string step = clip != null && clip.StartsWith("sg_") ? clip.Substring(3) : clip;
            float interval = step == "walk" || step == "hurt_walk" ? 0.533f : step == "run" || step == "hurt_run" ? 0.367f : step == "back" || step == "hurt_back" ? 0.383f : 0f;
            if (interval > 0f && Time.time >= nextStep)
            {
                nextStep = Time.time + interval;
                player.PlayFootstepSound();
            }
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
            if (model != null)
            {
                Destroy(model.gameObject);
            }
            Destroy(gameObject);
        }

        private void OnDestroy()
        {
            Despawn();
        }
    }
}

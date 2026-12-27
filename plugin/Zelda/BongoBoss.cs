using System.Collections.Generic;
using BowserMod.Assets;
using BowserMod.World;
using GameNetcodeStuff;
using Unity.Netcode;
using UnityEngine;

namespace BowserMod.Zelda
{
    /// <summary>
    /// Bongo Bongo (Ocarina of Time, ovl_Boss_Sst / z_boss_sst.c): a cabeça invisível e as duas mãos que tocam o
    /// tambor. Porta da lógica do decomp no passo do jogo (20 frames/s), rodando só no host; os clientes recebem um
    /// retrato (posição, giro, animação e quadro de cada parte) 20 vezes por segundo e interpolam.
    ///
    /// Mudanças para o Lethal Company: "o jogador" do OoT vira um alvo escolhido entre quem está no tambor (a cada
    /// ataque); qualquer arma do jogo (pá, shotgun, ...) atordoa uma mão (a flecha/espada do OoT) e acerta o olho; o
    /// olho caído aceita qualquer arma (no OoT só a espada) e fica caído mais tempo (config). Sem a cena de abertura de
    /// 611 quadros: uma aparição curta. Sem o gelo (flecha de gelo) e sem itens largados.
    /// Dano aos jogadores: unidades do OoT (1/16 de coração) * DamageScale.
    /// </summary>
    internal sealed class BongoBoss : MonoBehaviour
    {
        public static BongoBoss Instance;

        private const int Left = 0, Right = 1;
        private static readonly Vector3 RoomCenter = new Vector3(-50f, 0f, 0f);
        private const float DrumRadius = 600f;
        /// <summary>Quanto a cabeça caída desce além do OoT (unidades): olho de ~3,7 m para ~1,8 m acima do tambor.</summary>
        private const float VulnerableDrop = 62f;
        private const float MetersPerModelUnit = 0.02f * Oot.Unit;

        private static readonly string[] HeadAnims =
            { "EyeOpenIdle", "EyeCloseIdle", "EyeOpen", "EyeClose", "DamagedHand", "Charge", "Knockout", "Stunned", "Damage", "Recover" };
        private static readonly string[] HandAnims = { "Idle", "Flat", "Open", "Fist", "Clench", "DamagePose", "Pushoff", "Hang" };

        public static readonly string[] Sounds =
        {
            "oot_bongo_taiko_low", "oot_bongo_taiko_high", "oot_bongo_clap", "oot_bongo_fly_attack", "oot_bongo_catch",
            "oot_bongo_land", "oot_bongo_shakehand", "oot_bongo_damage", "oot_bongo_damage_hand", "oot_bongo_disappear",
            "oot_bongo_freeze", "oot_bongo_dead", "oot_bongo_pray",
        };

        private enum Snd : byte
        {
            TaikoLow, TaikoHigh, Clap, FlyAttack, Catch, Land, ShakeHand, Damage, DamageHand, Disappear, Freeze, Dead, Pray,
        }

        private enum HeadAct : byte
        {
            Lurk, Intro, Neutral, Wait, DamagedHand, ReadyCharge, Charge, EndCharge, UnfreezeHand, Stunned, Vulnerable, Damage,
            Recover, Death, Thrash, Darken, Fall, Melt, Finish, Done,
        }

        private enum HandAct : byte
        {
            Wait, Downbeat, DownbeatEnd, Offbeat, OffbeatEnd, ReadySlam, Slam, EndSlam, Retreat, ReadySweep, Sweep, ReadyPunch,
            Punch, ReadyClap, Clap, EndClap, ReadyGrab, Grab, Crush, EndCrush, Swing, Reel, ReadyShake, Shake, ReadyCharge,
            Stunned, Damage, Recover, Thrash, Darken, Fall, Melt, Finish,
        }

        private enum HState : byte { Wait, Beat, Retreat, Slam, Sweep, Punch, Clap, Grab, Damaged, Death }

        /// <summary>Esferas de colisão do decomp (z_boss_sst_colchk.inc.c): membro (1 = raiz), centro no membro, raio.</summary>
        private struct Sph
        {
            public int Limb;
            public Vector3 Center;
            public float Radius;

            public Sph(int limb, float x, float y, float z, float r)
            {
                Limb = limb;
                Center = new Vector3(x, y, z);
                Radius = r;
            }
        }

        private static readonly Sph[] HandSpheres =
        {
            new Sph(2, 2000, -1500, 250, 65), new Sph(10, 0, 0, 0, 22), new Sph(11, 500, 0, 0, 22), new Sph(15, -250, -250, 0, 25),
            new Sph(16, 500, -250, 0, 25), new Sph(20, 250, -250, 0, 25), new Sph(21, 500, -250, 0, 25), new Sph(25, 0, 0, 0, 27),
            new Sph(26, 750, 0, 0, 26), new Sph(5, 750, -150, 0, 21), new Sph(6, 750, 0, 0, 20),
        };

        private static readonly Sph[] HeadSpheres =
        {
            new Sph(7, 1500, 0, 0, 70), new Sph(6, 0, 0, 0, 75), new Sph(4, 5000, 0, 0, 120), new Sph(3, -2500, 0, 0, 150),
            new Sph(43, 1500, 0, 0, 80), new Sph(43, 7500, 0, 0, 70), new Sph(44, 3000, 0, 0, 60), new Sph(40, 1500, 0, 0, 80),
            new Sph(40, 7500, 0, 0, 70), new Sph(41, 3000, 0, 0, 60), new Sph(8, 1500, 0, 0, 70),
        };

        // ------------------------------------------------------------------
        // Partes (estado do host)
        // ------------------------------------------------------------------

        private class Part
        {
            public OotSkel Skel;
            public OotActorModel Model;
            public string[] AnimNames;
            public Vector3 Pos, Home, Center;
            public short RotX, RotY, RotZ, HomeRotX, HomeRotY, HomeRotZ, WorldRotY;
            public float Speed, VelY, Radius;
            public short Timer, TargetYaw, TargetRoll;
            public bool Ready, Drawn;
            public Vector3 Scale = new Vector3(0.02f, 0.02f, 0.02f);
            public bool AtOn, AtHit;
            public int AtDamage;
            public int AtVictim = -1;
            public byte TintKind;   // 0 nada, 1 azul, 2 vermelho
            public int TintTimer;
            public bool FlyLoop;
        }

        private sealed class HeadPart : Part
        {
            public HeadAct Act;
            public bool Vanish, CylAcOn;
            public int Hp;
            public float Dark;      // 0 = cor normal, 1 = preto (morte)
        }

        private sealed class HandPart : Part
        {
            public HandAct Act;
            public HState State;
            public int Parity, Index;
            public short ZMod = -3500, YMod, AngSpeed, MaxSpeed, Amplitude;
            public bool AcOn = true, Hard;
            public bool CylAtOn;
            public readonly int[] WaveScale = new int[3];
            public readonly int[] WaveMove = new int[3];
            public int Grabbed = -1;
            public HandPart Other;
        }

        private HeadPart head;
        private readonly HandPart[] hands = new HandPart[2];
        private readonly Vector3[] handOffsets = new Vector3[2];
        private readonly short[] handYawOffsets = new short[2];
        private PlayerControllerB target;
        private float clock;
        private int tick;
        private readonly Queue<(byte part, int force)> pendingHits = new Queue<(byte, int)>();
        private readonly float[] lastHitTime = new float[3];

        // ------------------------------------------------------------------
        // Retrato (todos)
        // ------------------------------------------------------------------

        private struct Snap
        {
            public Vector3 Pos, Scale;
            public short Rx, Ry, Rz, ZMod, YMod, Timer;
            public byte Anim, Serial, Morph, Flags, Tint, Mode, Dark;
            public float Frame;
        }

        private const byte FDrawn = 1, FVanish = 2, FFly = 4, FMove = 8;

        private readonly Snap[] prev = new Snap[3];
        private readonly Snap[] cur = new Snap[3];
        private float recvTime;
        private bool haveSnap;

        // visual local
        private OotActorModel[] models = new OotActorModel[3];
        private ScanNodeProperties scanNode;
        private AudioSource[] loops = new AudioSource[3];
        private readonly List<BongoHitbox> hitboxes = new List<BongoHitbox>();

        // jogador local agarrado (no cliente dele)
        private static int localGrabHand = -1;

        public static void Register()
        {
            Net.On("BgSnap", (s, r) => Instance?.OnSnap(r));
            Net.On("BgSfx", (s, r) =>
            {
                r.ReadValueSafe(out byte snd);
                r.ReadValueSafe(out byte part);
                Instance?.PlaySound(snd, part);
            });
            Net.On("BgWave", (s, r) =>
            {
                r.ReadValueSafe(out Vector3 pos);
                BongoWaveFx.Spawn(Oot.ToWorld(pos));
            });
            Net.On("BgHurt", (s, r) =>
            {
                r.ReadValueSafe(out int dmg);
                r.ReadValueSafe(out Vector3 force);
                OnHurt(dmg, force);
            });
            Net.On("BgGrab", (s, r) =>
            {
                r.ReadValueSafe(out int hand);
                OnGrab(hand);
            });
            Net.On("BgDmgUp", (s, r) =>
            {
                r.ReadValueSafe(out byte part);
                r.ReadValueSafe(out int force);
                if (Net.IsHost && Instance != null)
                {
                    Instance.pendingHits.Enqueue((part, force));
                }
            });
        }

        public static BongoBoss Create(Transform parent)
        {
            var go = new GameObject("BowserMod.BongoBongo");
            go.transform.SetParent(parent, false);
            var b = go.AddComponent<BongoBoss>();
            Instance = b;
            b.Build();
            return b;
        }

        private void Build()
        {
            var a = Assets.ModAssets.BongoHead;
            var l = Assets.ModAssets.BongoHandLeft;
            var r = Assets.ModAssets.BongoHandRight;
            if (a == null || l == null || r == null)
            {
                Plugin.Log.LogWarning("Bongo Bongo: models missing.");
                return;
            }
            models[0] = new OotActorModel(a, transform);
            // ActorShape_Init(&shape, 70000.0f, ...): sem isso a cabeça ficava 42 m abaixo, dentro do vazio
            models[0].ShapeYOffset = 70000f;
            models[1] = new OotActorModel(l, transform);
            models[2] = new OotActorModel(r, transform);
            for (int i = 0; i < 3; i++)
            {
                loops[i] = ModAudio.AddSource(models[i].Root, 6f, 70f);
                loops[i].loop = true;
                loops[i].clip = ModAudio.Clip(i == 0 ? "oot_bongo_move" : "oot_bongo_hand_fly");
            }
            // alvos das armas do jogo: as esferas das mãos e o olho (o cilindro do OoT no membro 8 + 1000 em x)
            for (int h = 0; h < 2; h++)
            {
                foreach (var s in HandSpheres)
                {
                    var c = s.Center;
                    if (h == Left && s.Limb == 2)
                    {
                        c.z = -c.z;
                    }
                    AddHitbox(models[1 + h], s.Limb, c, s.Radius * Oot.Unit, (byte)h);
                }
            }
            AddHitbox(models[0], 8, new Vector3(1000f, 0f, 0f), 85f * Oot.Unit, 2);
            // scan no olho, com a ficha do bestiário
            scanNode = World.ScanNode.Create(models[0].Limb(8), Vector3.zero, "Bongo Bongo", "Phantom Shadow Beast", World.ScanNode.Danger, 1, 80);
            foreach (var m in models)
            {
                m.SetVisible(false);
            }
            ResetAll();
        }

        private void AddHitbox(OotActorModel m, int limb, Vector3 center, float radius, byte part)
        {
            var go = new GameObject("BongoHitbox");
            go.layer = 19;
            go.transform.SetParent(m.Limb(limb), false);
            go.transform.localPosition = new Vector3(-center.x, center.y, center.z) * MetersPerModelUnit;
            var col = go.AddComponent<SphereCollider>();
            col.isTrigger = true;
            col.radius = radius;
            var hb = go.AddComponent<BongoHitbox>();
            hb.Part = part;
            hitboxes.Add(hb);
        }

        /// <summary>Nova rodada (ou F11): tudo do começo, escondido, esperando alguém no tambor.</summary>
        public void ResetAll()
        {
            if (models[0] == null)
            {
                return;
            }
            head = new HeadPart { Model = models[0], AnimNames = HeadAnims };
            head.Skel = new OotSkel(models[0].LastFrame);
            for (int i = 0; i < 2; i++)
            {
                hands[i] = new HandPart { Model = models[1 + i], AnimNames = HandAnims, Index = i, Parity = i == Left ? -1 : 1 };
                hands[i].Skel = new OotSkel(models[1 + i].LastFrame);
            }
            hands[Left].Other = hands[Right];
            hands[Right].Other = hands[Left];
            head.Pos = head.Home = new Vector3(RoomCenter.x + 50f, RoomCenter.y, RoomCenter.z - 650f);
            head.Radius = -650f;
            head.Hp = Mathf.Max(1, ModConfig.BongoHealth.Value);
            head.Skel.Change("EyeOpenIdle", 1f, 0f, -1f, true, 0f);
            hands[Left].Pos = head.Pos + new Vector3(200f, 0f, 400f);
            hands[Right].Pos = head.Pos + new Vector3(-200f, 0f, 400f);
            foreach (var h in hands)
            {
                h.Home = h.Pos;
                h.Skel.Change(HandAnim(h, "Idle"), 1f, 0f, -1f, true, 0f);
                HandSetupWait(h);
            }
            handOffsets[Left] = new Vector3(200f, 0f, 400f);
            handOffsets[Right] = new Vector3(-200f, 0f, 400f);
            handYawOffsets[0] = handYawOffsets[1] = 0;
            HeadSetupLurk();
            pendingHits.Clear();
            target = null;
            if (Net.IsHost)
            {
                SendSnap();
            }
        }

        public bool Defeated => head != null && head.Act >= HeadAct.Finish;

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }
        }

        // ------------------------------------------------------------------
        // Laço
        // ------------------------------------------------------------------

        private void Update()
        {
            if (models[0] == null)
            {
                return;
            }
            if (Net.IsHost && head != null)
            {
                clock += Time.deltaTime;
                int steps = 0;
                while (clock >= Oot.Frame && steps < 4)
                {
                    clock -= Oot.Frame;
                    steps++;
                    Step();
                    tick++;
                    if (head.Act != HeadAct.Lurk || tick % 10 == 0)
                    {
                        SendSnap();
                    }
                }
                if (clock > Oot.Frame)
                {
                    clock = 0f;
                }
            }
            Render();
            if (localGrabHand >= 0)
            {
                HoldGrabbedLocal();
            }
        }

        private void LateUpdate()
        {
            if (!haveSnap || models[0] == null)
            {
                return;
            }
            // os Override*Draw do ator: depois da animação
            for (int i = 1; i < 3; i++)
            {
                var s = cur[i];
                models[i].AddLimbPos(1, new Vector3(0f, 0f, s.ZMod), MetersPerModelUnit);
                models[i].AddLimbRot(1, 0, s.YMod, 0);
            }
            HeadLimbTweaks(cur[0]);
        }

        private void HeadLimbTweaks(Snap s)
        {
            var m = models[0];
            var mode = (HeadAct)s.Mode;
            int t = s.Timer;
            if (mode == HeadAct.Thrash)
            {
                int amp = t / 10 + 1;
                float sn = Mathf.Sin(t * (Mathf.PI / 5f));
                float sn5 = Mathf.Sin(t % 5 * (Mathf.PI / 5f));
                foreach (int l in new[] { 3, 39, 42 })
                {
                    int dx = (int)((0x500 * Random.value + 0xA00) / 0x10 * amp * sn);
                    int dz = -(int)((0x800 * Random.value + 0x1000) / 0x10 * amp * sn5 + 0x1000);
                    int dy = l == 3 ? (int)((0x500 * Random.value + 0xA00) / 0x10 * amp * sn) : 0;
                    m.AddLimbRot(l, dx, dy, dz);
                }
                foreach (int l in new[] { 5, 6 })
                {
                    int dz = -(int)((0x280 * Random.value + 0x500) / 0x10 * amp * sn5 + 0x500);
                    int dxy = l == 5 ? (int)((0x500 * Random.value + 0xA00) / 0x10 * amp * sn) : 0;
                    m.AddLimbRot(l, dxy, dxy, dz);
                }
                m.AddLimbRot(2, (int)((0x200 * Random.value + 0x400) / 0x10 * amp * sn), (int)((0x200 * Random.value + 0x400) / 0x10 * amp * sn),
                    -(int)((0x100 * Random.value + 0x200) / 0x10 * amp * sn5 + 0x200));
            }
            else if (mode == HeadAct.Death)
            {
                int t12 = t > 48 ? t - 36 : Mathf.Min(t, 6) * 2;
                float f = Mathf.Sin(t12 * (Mathf.PI / 24f));
                foreach (int l in new[] { 3, 39, 42 })
                {
                    m.AddLimbRot(l, 0, 0, -(int)(0x2000 * f));
                }
                m.AddLimbRot(5, 0, 0, -(int)(0xA00 * f));
                m.AddLimbRot(6, 0, 0, -(int)(0xA00 * f));
                m.AddLimbRot(2, 0, 0, -(int)(0x400 * f));
            }
            else if (mode == HeadAct.Darken || mode == HeadAct.Fall || mode == HeadAct.Melt)
            {
                foreach (int l in new[] { 3, 39, 42 })
                {
                    m.AddLimbRot(l, 0, 0, -0x1000);
                }
                m.AddLimbRot(5, 0, 0, -0x500);
                m.AddLimbRot(6, 0, 0, -0x500);
                m.AddLimbRot(2, 0, 0, -0x200);
            }
        }

        // ------------------------------------------------------------------
        // Passo do host (BossSst_UpdateHead + BossSst_UpdateHand)
        // ------------------------------------------------------------------

        private void Step()
        {
            foreach (var p in new Part[] { head, hands[0], hands[1] })
            {
                p.FlyLoop = false;
                if (p.TintTimer > 0)
                {
                    p.TintTimer--;
                }
            }
            ValidateTarget();
            ValidateGrabs();
            while (pendingHits.Count > 0)
            {
                var (part, force) = pendingHits.Dequeue();
                if (part < 2)
                {
                    HandCollisionCheck(hands[part]);
                }
                else
                {
                    HeadCollisionCheck(force);
                }
            }

            // UpdateHead
            for (int i = 0; i < 2; i++)
            {
                var d = hands[i].Pos - head.Pos;
                float sn = Oot.SinS(head.RotY), cs = Oot.CosS(head.RotY);
                handOffsets[i] = new Vector3(d.x * cs - d.z * sn, d.y, d.x * sn + d.z * cs);
                handYawOffsets[i] = (short)(hands[i].RotY - head.RotY);
            }
            RunHead();
            MoveAround();
            if (head.AtOn)
            {
                CheckAt(head, HeadSpheres, 0);
            }

            // UpdateHand
            foreach (var h in hands)
            {
                UpdateShockwave(h);
                RunHand(h);
                if (h.AtOn)
                {
                    CheckAt(h, HandSpheres, 1 + h.Index);
                }
            }
        }

        private void RunHead()
        {
            switch (head.Act)
            {
                case HeadAct.Lurk: HeadLurk(); break;
                case HeadAct.Intro: HeadIntro(); break;
                case HeadAct.Neutral: HeadNeutral(); break;
                case HeadAct.Wait: HeadWait(); break;
                case HeadAct.DamagedHand: HeadDamagedHand(); break;
                case HeadAct.ReadyCharge: HeadReadyCharge(); break;
                case HeadAct.Charge: HeadCharge(); break;
                case HeadAct.EndCharge: HeadEndCharge(); break;
                case HeadAct.UnfreezeHand: HeadUnfreezeHand(); break;
                case HeadAct.Stunned: HeadStunned(); break;
                case HeadAct.Vulnerable: HeadVulnerable(); break;
                case HeadAct.Damage: HeadDamage(); break;
                case HeadAct.Recover: HeadRecover(); break;
                case HeadAct.Death: HeadDeath(); break;
                case HeadAct.Thrash: HeadThrash(); break;
                case HeadAct.Darken: HeadDarken(); break;
                case HeadAct.Fall: HeadFall(); break;
                case HeadAct.Melt: HeadMelt(); break;
                case HeadAct.Finish: HeadFinish(); break;
            }
        }

        private void RunHand(HandPart h)
        {
            switch (h.Act)
            {
                case HandAct.Wait: HandWait(h); break;
                case HandAct.Downbeat: HandDownbeat(h); break;
                case HandAct.DownbeatEnd: HandDownbeatEnd(h); break;
                case HandAct.Offbeat: HandOffbeat(h); break;
                case HandAct.OffbeatEnd: HandOffbeatEnd(h); break;
                case HandAct.ReadySlam: HandReadySlam(h); break;
                case HandAct.Slam: HandSlam(h); break;
                case HandAct.EndSlam: HandEndSlam(h); break;
                case HandAct.Retreat: HandRetreat(h); break;
                case HandAct.ReadySweep: HandReadySweep(h); break;
                case HandAct.Sweep: HandSweep(h); break;
                case HandAct.ReadyPunch: HandReadyPunch(h); break;
                case HandAct.Punch: HandPunch(h); break;
                case HandAct.ReadyClap: HandReadyClap(h); break;
                case HandAct.Clap: HandClap(h); break;
                case HandAct.EndClap: HandEndClap(h); break;
                case HandAct.ReadyGrab: HandReadyGrab(h); break;
                case HandAct.Grab: HandGrab(h); break;
                case HandAct.Crush: HandCrush(h); break;
                case HandAct.EndCrush: HandEndCrush(h); break;
                case HandAct.Swing: HandSwing(h); break;
                case HandAct.Reel: HandReel(h); break;
                case HandAct.ReadyShake: HandReadyShake(h); break;
                case HandAct.Shake: HandShake(h); break;
                case HandAct.ReadyCharge: HandReadyCharge(h); break;
                case HandAct.Stunned: HandStunned(h); break;
                case HandAct.Damage: HandDamage(h); break;
                case HandAct.Recover: HandRecover(h); break;
                case HandAct.Thrash: HandThrash(h); break;
                case HandAct.Darken: HandDarken(h); break;
                case HandAct.Fall: HandFall(h); break;
                case HandAct.Melt: HandMelt(h); break;
                case HandAct.Finish: HandFinish(h); break;
            }
        }

        // ------------------------------------------------------------------
        // Alvo ("o jogador" do OoT)
        // ------------------------------------------------------------------

        private static List<PlayerControllerB> ArenaPlayers()
        {
            var list = new List<PlayerControllerB>();
            var all = StartOfRound.Instance != null ? StartOfRound.Instance.allPlayerScripts : null;
            if (all == null)
            {
                return list;
            }
            foreach (var p in all)
            {
                if (p != null && p.isPlayerControlled && !p.isPlayerDead && BongoArena.IsInArena(p.transform.position))
                {
                    list.Add(p);
                }
            }
            return list;
        }

        /// <summary>No tambor (o "player y > -50" do OoT).</summary>
        private static bool OnDrum(PlayerControllerB p) => p != null && !p.isPlayerDead && Oot.ToOot(p.transform.position).y > -50f;

        private void ValidateTarget()
        {
            if (target != null && target.isPlayerControlled && !target.isPlayerDead && BongoArena.IsInArena(target.transform.position))
            {
                return;
            }
            target = null;
            float best = float.MaxValue;
            foreach (var p in ArenaPlayers())
            {
                float d = Oot.DistXZ(Oot.ToOot(p.transform.position), head.Pos);
                if (d < best)
                {
                    best = d;
                    target = p;
                }
            }
        }

        /// <summary>Um alvo novo a cada ataque: alguém no tambor, ao acaso (assim todos levam).</summary>
        private void PickTarget()
        {
            var list = ArenaPlayers().FindAll(OnDrum);
            if (list.Count > 0)
            {
                target = list[Random.Range(0, list.Count)];
            }
        }

        private bool TargetOnDrum => OnDrum(target);

        private Vector3 PlayerPos => target != null ? Oot.ToOot(target.transform.position) : RoomCenter + new Vector3(0f, 0f, 400f);

        private short YawToPlayer(Part p) => Oot.Yaw(p.Pos, PlayerPos);

        private float XzDistToPlayer(Part p) => Oot.DistXZ(p.Pos, PlayerPos);

        // ------------------------------------------------------------------
        // Utilidades do ator
        // ------------------------------------------------------------------

        private string HandAnim(HandPart h, string n) => n;

        private static float FloorHeight(Vector3 p) => Oot.DistXZ(p, RoomCenter) < DrumRadius ? 0f : -100f;

        /// <summary>Paredes da sala (a caixa da colisão da cena, menos o raio da mão).</summary>
        private static bool AtWall(Vector3 p) => p.x < -1100f || p.x > 1000f || p.z < -1320f || p.z > 1000f;

        private void Sfx(Snd s, int part)
        {
            byte a = (byte)s, b = (byte)part;
            Net.ToAll("BgSfx", w =>
            {
                w.WriteValueSafe(a);
                w.WriteValueSafe(b);
            });
        }

        private static void SetColorFilter(Part p, byte kind, int frames)
        {
            p.TintKind = kind;
            p.TintTimer = frames;
        }

        private void DrumHit() => BongoArena.HostDrumHit();

        private void HandSetDamage(HandPart h, int damage)
        {
            h.AtOn = true;
            h.AtHit = false;
            h.AtDamage = damage;
        }

        private static void AtOff(Part p)
        {
            p.AtOn = false;
            p.AtHit = false;
        }

        // ------------------------------------------------------------------
        // Cabeça
        // ------------------------------------------------------------------

        private void HeadSetupLurk()
        {
            head.Drawn = false;
            hands[Left].Drawn = hands[Right].Drawn = false;
            head.Vanish = false;
            head.Act = HeadAct.Lurk;
        }

        private void HeadLurk()
        {
            if (ArenaPlayers().Exists(OnDrum))
            {
                HeadSetupIntro();
            }
        }

        /// <summary>No lugar da cena de abertura: aparece, reza, some (o "vanish" do quadro 20 da intro).</summary>
        private void HeadSetupIntro()
        {
            head.Drawn = hands[Left].Drawn = hands[Right].Drawn = true;
            head.Vanish = false;
            head.Timer = 110;
            head.Skel.MorphToLoop("EyeOpenIdle", 5f);
            foreach (var h in hands)
            {
                h.Pos.y = 250f;
                h.Skel.Change("Hang", 1f, 0f, -1f, false, 0f);
                HandSetupWait(h);
            }
            head.Act = HeadAct.Intro;
            Sfx(Snd.Land, 0);
        }

        private void HeadIntro()
        {
            head.Skel.Update();
            if (head.Timer != 0)
            {
                head.Timer--;
            }
            ValidateTarget();
            Oot.SmoothStepToS(ref head.RotY, YawToPlayer(head), 4, 0x400, 0x100);
            if (head.Timer == 80 || head.Timer == 50)
            {
                Sfx(Snd.Pray, 0);
            }
            if (head.Timer == 20)
            {
                head.Vanish = true;
                Sfx(Snd.Disappear, 0);
                head.Skel.MorphToLoop("EyeCloseIdle", 5f);
            }
            if (head.Timer == 0)
            {
                HeadSetupNeutral();
            }
        }

        private void HeadSetupWait()
        {
            if (head.Skel.Anim != "EyeCloseIdle")
            {
                head.Skel.MorphToLoop("EyeCloseIdle", 5f);
            }
            head.Act = HeadAct.Wait;
        }

        private void HeadWait()
        {
            head.Skel.Update();
            if (hands[Left].State == HState.Wait && hands[Right].State == HState.Wait)
            {
                HeadSetupNeutral();
            }
        }

        private void HeadSetupNeutral()
        {
            head.Timer = 127;
            head.Ready = false;
            head.Act = HeadAct.Neutral;
            PickTarget();
        }

        private void HeadNeutral()
        {
            head.Skel.Update();
            var l = hands[Left].State;
            var r = hands[Right].State;
            if (!head.Ready && (l == HState.Beat || l == HState.Wait) && (r == HState.Beat || r == HState.Wait))
            {
                head.Ready = true;
            }
            if (head.Ready && head.Timer != 0)
            {
                head.Timer--;
            }
            if (head.Timer == 0)
            {
                PickTarget();
                if (TargetOnDrum)
                {
                    hands[Random.value <= 0.5f ? 1 : 0].Ready = true;
                    HeadSetupWait();
                }
                else
                {
                    head.Timer = 28;
                }
            }
            else
            {
                // de costas para o jogador, olhando o centro da sala
                Oot.ApproachS(ref head.RotY, Oot.Yaw(PlayerPos, RoomCenter) + 0x8000, 4, 0x400);
                if (head.Timer == 28 || head.Timer == 84)
                {
                    Sfx(Snd.Pray, 0);
                }
            }
        }

        private void HeadSetupDamagedHand(bool bothHands)
        {
            head.Skel.MorphToPlayOnce(bothHands ? "EyeOpen" : "DamagedHand", 5f);
            head.Act = HeadAct.DamagedHand;
        }

        private void HeadDamagedHand()
        {
            if (head.Skel.Update())
            {
                if (hands[Left].State == HState.Damaged && hands[Right].State == HState.Damaged)
                {
                    HeadSetupReadyCharge();
                }
                else if (head.Skel.Anim == "EyeOpen")
                {
                    HeadSetupUnfreezeHand();
                }
                else
                {
                    HeadSetupWait();
                }
            }
        }

        private void HeadSetupReadyCharge()
        {
            head.Skel.MorphToLoop("EyeOpenIdle", 5f);
            head.Speed = 0f;
            head.CylAcOn = true;
            head.Act = HeadAct.ReadyCharge;
            PickTarget();
        }

        private void HeadReadyCharge()
        {
            head.Skel.Update();
            if (hands[Left].Ready && hands[Left].Act == HandAct.ReadyCharge && hands[Right].Ready && hands[Right].Act == HandAct.ReadyCharge)
            {
                HeadSetupCharge();
            }
            else
            {
                Oot.SmoothStepToS(ref head.RotY, YawToPlayer(head), 4, 0x800, 0x400);
            }
        }

        private void HeadSetupCharge()
        {
            head.Skel.Change("Charge", 0.5f, 0f, -1f, false, 5f);
            HandSetDamage(hands[Left], 0x20);
            HandSetDamage(hands[Right], 0x20);
            head.AtOn = true;
            head.AtHit = false;
            head.AtDamage = 0x20;
            head.Speed = 3f;
            head.Radius = -650f;
            head.Ready = false;
            head.Act = HeadAct.Charge;
        }

        private void HeadCharge()
        {
            bool animFinish = head.Skel.Update();
            if (!head.Ready && head.Skel.OnFrame(6f))
            {
                head.Ready = true;
                head.Speed = 0.25f;
                head.Skel.PlaySpeed = 0.2f;
            }
            head.Speed = Mathf.Min(head.Speed * 1.25f, 45f);
            if (head.Ready)
            {
                if (Oot.SmoothStepToF(ref head.Radius, 650f, 0.4f, head.Speed, 1f) < 10f)
                {
                    head.Radius = 650f;
                    HeadSetupEndCharge();
                }
                else
                {
                    float chargeDist = Mathf.Min((650f - head.Radius) * 3f, 180f);
                    head.Pos.y = head.Home.y - chargeDist;
                }
                if (!animFinish)
                {
                    handOffsets[Left].z += 5f;
                    handOffsets[Right].z += 5f;
                }
            }
            else
            {
                Oot.ApproachF(ref head.Radius, -700f, 0.4f, head.Speed);
                Oot.StepToF(ref head.Pos.y, head.Home.y - 180f, 20f);
                handOffsets[Left].y += 5f;
                handOffsets[Right].y += 5f;
            }
            if (head.AtHit)
            {
                AtOff(head);
                AtOff(hands[Left]);
                AtOff(hands[Right]);
                Knockback(head.AtVictim, 10f, head.RotY, 5f);
            }
        }

        private void HeadSetupEndCharge()
        {
            head.Skel.MorphToLoop("EyeCloseIdle", 20f);
            head.TargetYaw = Oot.Yaw(head.Pos, RoomCenter);
            AtOff(head);
            head.CylAcOn = false;
            head.Radius *= -1f;
            head.Act = HeadAct.EndCharge;
        }

        private void HeadEndCharge()
        {
            head.Skel.Update();
            if (Oot.SmoothStepToS(ref head.RotY, head.TargetYaw, 4, 0x800, 0x100) == 0)
            {
                HandSetupRetreat(hands[Left]);
                HandSetupRetreat(hands[Right]);
                HeadSetupNeutral();
            }
        }

        private void HeadSetupUnfreezeHand()
        {
            head.Skel.MorphToPlayOnce("EyeClose", 5f);
            head.CylAcOn = false;
            head.Act = HeadAct.UnfreezeHand;
        }

        private void HeadUnfreezeHand()
        {
            if (head.Skel.Update())
            {
                HeadSetupWait();
            }
        }

        private void HeadSetupStunned()
        {
            head.Skel.MorphToPlayOnce("Knockout", 5f);
            SetColorFilter(head, 1, (int)head.Skel.LastFrame("Knockout"));
            AtOff(head);
            head.CylAcOn = false;
            head.Vanish = false;
            Sfx(Snd.Freeze, 0);
            head.Act = HeadAct.Stunned;
        }

        private void HeadStunned()
        {
            Oot.StepToF(ref handOffsets[Left].z, 600f, 20f);
            Oot.StepToF(ref handOffsets[Right].z, 600f, 20f);
            Oot.StepToF(ref handOffsets[Left].x, 200f, 20f);
            Oot.StepToF(ref handOffsets[Right].x, -200f, 20f);
            head.VelY += 0f; // gravidade 0 no ator
            bool animFinish = head.Skel.Update();
            float f = head.Skel.Frame;
            if (f <= 6f)
            {
                float bounce = Mathf.Sin(Mathf.PI / 11f * f) * 100f + (head.Home.y - 180f);
                if (head.Pos.y < bounce)
                {
                    head.Pos.y = bounce;
                }
            }
            else if (f <= 11f)
            {
                head.Pos.y = Mathf.Sin(Mathf.PI / 11f * f) * 170f + (head.Home.y - 250f);
            }
            else
            {
                head.Pos.y = Mathf.Sin((f - 11f) * (Mathf.PI / 5f)) * 50f + (head.Home.y - 250f);
            }
            // o funcionário é mais alto que o Link e a pá alcança menos que a espada: caído, o olho do OoT ficava a
            // ~3,7 m do tambor. Desce mais um pouco (a partir do quique), para o olho ficar na altura do peito.
            head.Pos.y -= VulnerableDrop * Mathf.Clamp01((f - 6f) / 5f);
            if (animFinish || head.Skel.OnFrame(11f))
            {
                Sfx(Snd.Land, 0);
            }
            if (head.Radius < -500f)
            {
                Oot.SmoothStepToF(ref head.Radius, -500f, 1f, 50f, 5f);
            }
            else
            {
                Oot.SmoothStepToF(ref head.Speed, 0f, 0.5f, 15f, 3f);
                head.Radius += head.Speed;
            }
            // OoT: até 400. Atingida no meio do avanço a cabeça escorregava para o outro lado e o olho (~240 unidades à
            // frente da raiz) caía fora do tambor (600): para no máximo em 120, olho a ~360 do centro, em cima do tambor
            head.Radius = Mathf.Min(head.Radius, 120f);
            head.Pos.y += head.VelY;
            if (animFinish)
            {
                HeadSetupVulnerable();
            }
        }

        private void HeadSetupVulnerable()
        {
            head.Skel.MorphToLoop("Stunned", 5f);
            head.CylAcOn = true;
            head.Speed = 0f;
            if (head.Act != HeadAct.Damage)
            {
                head.Timer = (short)Mathf.Clamp(Mathf.RoundToInt(ModConfig.BongoVulnerableSeconds.Value * Oot.Fps), 20, 600);
            }
            head.Act = HeadAct.Vulnerable;
        }

        private void HeadVulnerable()
        {
            head.Skel.Update();
            Oot.StepToF(ref handOffsets[Left].z, 600f, 20f);
            Oot.StepToF(ref handOffsets[Right].z, 600f, 20f);
            Oot.StepToF(ref handOffsets[Left].x, 200f, 20f);
            Oot.StepToF(ref handOffsets[Right].x, -200f, 20f);
            if (head.Timer != 0)
            {
                head.Timer--;
            }
            if (head.Timer == 0)
            {
                HandSetupRecover(hands[Left]);
                HandSetupRecover(hands[Right]);
                HeadSetupRecover();
            }
        }

        private void HeadSetupDamage()
        {
            head.Skel.MorphToPlayOnce("Damage", 3f);
            int n = (int)head.Skel.LastFrame("Damage");
            SetColorFilter(head, 2, n);
            SetColorFilter(hands[Left], 2, n);
            SetColorFilter(hands[Right], 2, n);
            head.CylAcOn = false;
            Sfx(Snd.Damage, 0);
            head.Act = HeadAct.Damage;
        }

        private void HeadDamage()
        {
            if (head.Timer != 0)
            {
                head.Timer--;
            }
            if (head.Skel.Update())
            {
                HeadSetupVulnerable();
            }
        }

        private void HeadSetupRecover()
        {
            head.Skel.MorphToPlayOnce("Recover", 5f);
            head.CylAcOn = false;
            head.Vanish = true;
            head.Speed = 5f;
            head.Act = HeadAct.Recover;
        }

        private void HeadRecover()
        {
            bool animFinish = head.Skel.Update();
            float diff = 0f;
            if (head.Skel.Frame < 10f)
            {
                head.Pos.y += 10f;
                handOffsets[Left].y -= 10f;
                handOffsets[Right].y -= 10f;
                Oot.SmoothStepToF(ref head.Radius, -750f, 1f, head.Speed, 2f);
                diff = 100f;
            }
            else
            {
                head.Speed = Mathf.Min(head.Speed * 1.25f, 50f);
                diff = Oot.SmoothStepToF(ref head.Radius, -650f, 1f, head.Speed, 2f);
                diff += Oot.SmoothStepToF(ref head.Pos.y, head.Home.y, 0.5f, 30f, 3f);
            }
            if (animFinish && diff < 10f)
            {
                head.Pos.y = head.Home.y;
                head.Radius = -650f;
                HandSetupRetreat(hands[Left]);
                HandSetupRetreat(hands[Right]);
                HeadSetupNeutral();
            }
        }

        private void HeadSetupDeath()
        {
            head.Skel.MorphToLoop("EyeOpenIdle", 5f);
            Sfx(Snd.Dead, 0);
            SetColorFilter(head, 2, 60);
            SetColorFilter(hands[Left], 2, 60);
            SetColorFilter(hands[Right], 2, 60);
            head.Timer = 60;
            head.CylAcOn = false;
            foreach (var h in hands)
            {
                HandReleasePlayer(h, true);
                AtOff(h);
                h.CylAtOn = false;
            }
            head.Act = HeadAct.Death;
        }

        private void HeadDeath()
        {
            head.Skel.Update();
            if (head.Timer != 0)
            {
                head.Timer--;
            }
            Oot.StepToF(ref head.Pos.y, head.Home.y - 140f, 20f);
            if (head.Timer == 0)
            {
                HandSetupThrash(hands[Left]);
                HandSetupThrash(hands[Right]);
                head.Skel.MorphToPlayOnce("EyeOpenIdle", 5f);
                head.Timer = 160;
                head.TargetYaw = head.RotY;
                head.Act = HeadAct.Thrash;
            }
            else if (head.Timer > 48)
            {
                Oot.StepToF(ref head.Radius, -350f, 10f);
            }
            else if (head.Timer == 48)
            {
                head.Radius = -350f;
            }
        }

        private void HeadThrash()
        {
            head.Skel.Update();
            if (head.Timer != 0)
            {
                head.Timer--;
            }
            // a escala sacudida do BossSst_DrawHead
            float k = head.Timer;
            head.Scale = new Vector3(0.02f * (k * 0.000375f + 1f), 0.02f * (1f - k * 0.00075f), 0.02f * (k * 0.000375f + 1f));
            if (head.Timer == 0)
            {
                head.Scale = new Vector3(0.02f, 0.02f, 0.02f);
                head.Timer = 160;
                head.Act = HeadAct.Darken;
            }
        }

        private void HeadDarken()
        {
            if (head.Timer != 0)
            {
                head.Timer--;
            }
            if (head.Timer >= 80)
            {
                head.Dark = 1f - Mathf.Clamp01((head.Timer * 3 - 240) / 255f);
            }
            else
            {
                head.Dark = 1f;
                if (head.Timer == 0)
                {
                    head.Speed = 1f;
                    head.Act = HeadAct.Fall;
                }
            }
        }

        private void HeadFall()
        {
            head.Speed *= 1.5f;
            if (Oot.StepToF(ref head.Pos.y, head.Home.y - 230f, head.Speed))
            {
                head.Timer = 80;
                head.Act = HeadAct.Melt;
            }
        }

        private void HeadMelt()
        {
            if (head.Timer != 0)
            {
                head.Timer--;
            }
            head.Scale.y = Mathf.Max(0.0001f, head.Scale.y - 0.00025f);
            head.Scale.x += 0.000075f;
            head.Scale.z += 0.000075f;
            head.Pos.y = head.Home.y - 11500f * head.Scale.y;
            if (head.Timer == 0)
            {
                head.Drawn = false;
                head.Timer = 40;
                head.Act = HeadAct.Finish;
            }
        }

        private void HeadFinish()
        {
            if (head.Timer != 0)
            {
                head.Timer--;
            }
            if (head.Timer == 0)
            {
                head.Act = HeadAct.Done;
                // o portal azul no centro e o Heart Container a 200 para o lado da cabeça
                var heart = new Vector3(Oot.SinS(head.RotY) * 200f + RoomCenter.x, RoomCenter.y, Oot.CosS(head.RotY) * 200f + RoomCenter.z);
                BongoArena.HostCleared(Oot.ToWorld(heart));
            }
        }

        // ------------------------------------------------------------------
        // Mãos
        // ------------------------------------------------------------------

        private void HandSetupWait(HandPart h)
        {
            h.State = HState.Wait;
            AtOff(h);
            h.Skel.MorphToLoop("Idle", 5f);
            h.Ready = false;
            h.Timer = 20;
            h.Act = HandAct.Wait;
        }

        private void HandWait(HandPart h)
        {
            h.Skel.Update();
            Oot.StepToF(ref h.Pos.y, FloorHeight(h.Pos), 20f);
            Oot.StepToF(ref h.Pos.x, h.Home.x, 1f);
            Oot.StepToF(ref h.Pos.z, h.Home.z, 1f);
            if (h.Other.State == HState.Damaged)
            {
                if (h.Timer != 0)
                {
                    h.Timer--;
                }
                if (h.Timer == 0)
                {
                    PickTarget();
                    if (TargetOnDrum)
                    {
                        HandSelectAttack(h);
                    }
                }
            }
            else if (head.Act == HeadAct.Neutral)
            {
                if (h.Index == Right && head.Timer % 28 == 12)
                {
                    HandSetupDownbeat(h);
                }
                else if (h.Index == Left && head.Timer % 7 == 5 && head.Timer < 112)
                {
                    HandSetupOffbeat(h);
                }
            }
        }

        private void HandSetupDownbeat(HandPart h)
        {
            h.State = HState.Beat;
            h.Skel.MorphToPlayOnce("Open", 5f);
            h.RotX = 0;
            h.Timer = 12;
            h.Act = HandAct.Downbeat;
        }

        private void HandDownbeat(HandPart h)
        {
            h.Skel.Update();
            if (h.Other.State == HState.Damaged)
            {
                HandSetupWait(h);
                return;
            }
            if (h.Timer != 0)
            {
                h.Timer--;
            }
            if (h.Timer >= 3)
            {
                h.RotX -= 0x100;
                Oot.StepToF(ref h.Pos.y, RoomCenter.y + 180f, 20f);
            }
            else
            {
                h.RotX += 0x300;
                Oot.StepToF(ref h.Pos.y, RoomCenter.y, 60f);
            }
            if (h.Timer == 0)
            {
                DrumHit();
                if (head.Act == HeadAct.Wait)
                {
                    if (h.Ready)
                    {
                        HandSelectAttack(h);
                    }
                    else
                    {
                        HandSetupWait(h);
                    }
                }
                else
                {
                    HandSetupDownbeatEnd(h);
                }
                Sfx(Snd.TaikoHigh, 1 + h.Index);
            }
        }

        private void HandSetupDownbeatEnd(HandPart h)
        {
            DrumHit();
            h.Skel.PlayOnce("Flat");
            h.Act = HandAct.DownbeatEnd;
        }

        private void HandDownbeatEnd(HandPart h)
        {
            h.Skel.Update();
            if (h.Other.State == HState.Damaged)
            {
                HandSetupWait(h);
                return;
            }
            Oot.SmoothStepToF(ref h.Pos.y, RoomCenter.y + 40f, 0.5f, 20f, 3f);
            Oot.ScaledStepToS(ref h.RotX, -0x800, 0x100);
            Oot.StepToF(ref h.Pos.x, h.Home.x, 1f);
            Oot.StepToF(ref h.Pos.z, h.Home.z, 1f);
            if (head.Act != HeadAct.Intro && head.Timer % 28 == 12)
            {
                HandSetupDownbeat(h);
            }
        }

        private void HandSetupOffbeat(HandPart h)
        {
            h.State = HState.Beat;
            h.Skel.MorphToPlayOnce("Open", 5f);
            h.RotX = 0;
            h.Timer = 5;
            h.Act = HandAct.Offbeat;
        }

        private void HandOffbeat(HandPart h)
        {
            h.Skel.Update();
            if (h.Other.State == HState.Damaged)
            {
                HandSetupWait(h);
                return;
            }
            if (h.Timer != 0)
            {
                h.Timer--;
            }
            if (h.Timer != 0)
            {
                h.RotX -= 0x140;
                Oot.StepToF(ref h.Pos.y, RoomCenter.y + 60f, 15f);
            }
            else
            {
                h.RotX += 0x500;
                Oot.StepToF(ref h.Pos.y, RoomCenter.y, 60f);
            }
            if (h.Timer == 0)
            {
                Sfx(Snd.TaikoLow, 1 + h.Index);
                h.Skel.PlayOnce("Flat");
                h.Act = HandAct.OffbeatEnd;
            }
        }

        private void HandOffbeatEnd(HandPart h)
        {
            h.Skel.Update();
            if (h.Other.State == HState.Damaged)
            {
                HandSetupWait(h);
                return;
            }
            Oot.SmoothStepToF(ref h.Pos.y, RoomCenter.y + 40f, 0.5f, 20f, 3f);
            Oot.ScaledStepToS(ref h.RotX, -0x400, 0xA0);
            Oot.StepToF(ref h.Pos.x, h.Home.x, 1f);
            Oot.StepToF(ref h.Pos.z, h.Home.z, 1f);
            if (head.Act == HeadAct.Wait)
            {
                if (h.Ready)
                {
                    HandSelectAttack(h);
                }
                else
                {
                    HandSetupWait(h);
                }
            }
            else if (head.Act != HeadAct.Intro && head.Timer % 7 == 5 && head.Timer % 28 != 5)
            {
                HandSetupOffbeat(h);
            }
        }

        private void HandSetupEndSlam(HandPart h)
        {
            h.State = HState.Retreat;
            AtOff(h);
            h.Skel.MorphToPlayOnce("Pushoff", 6f);
            h.Act = HandAct.EndSlam;
        }

        private void HandEndSlam(HandPart h)
        {
            if (h.Skel.Update())
            {
                HandSetupRetreat(h);
            }
        }

        private void HandSetupRetreat(HandPart h)
        {
            h.State = HState.Retreat;
            h.Skel.MorphToPlayOnce("Hang", 10f);
            AtOff(h);
            h.AcOn = true;
            h.Hard = false;
            h.Timer = 0;
            h.Act = HandAct.Retreat;
            h.Speed = 3f;
        }

        private void HandRetreat(HandPart h)
        {
            h.Skel.Update();
            h.Speed = Mathf.Min(h.Speed * 1.2f, 50f);
            float diff = Oot.SmoothStepToF(ref h.Pos.x, h.Home.x, 0.3f, h.Speed, 1f);
            diff += Oot.SmoothStepToF(ref h.Pos.z, h.Home.z, 0.3f, h.Speed, 1f);
            if (h.Timer != 0)
            {
                h.Timer--;
                h.Pos.y = Mathf.Sin(h.Timer * Mathf.PI / 16f) * 250f + h.Home.y;
                if (h.Timer == 0)
                {
                    HandSetupWait(h);
                }
                else if (h.Timer == 4)
                {
                    h.Skel.MorphToLoop("Idle", 4f);
                }
            }
            else
            {
                bool inPosition = Oot.ScaledStepToS(ref h.RotY, h.HomeRotY, 0x200);
                inPosition &= Oot.ScaledStepToS(ref h.RotZ, h.HomeRotZ, 0x200);
                inPosition &= Oot.ScaledStepToS(ref h.YMod, 0, 0x800);
                h.FlyLoop = true;
                if (Oot.SmoothStepToF(ref h.Pos.y, RoomCenter.y + 250f, 0.5f, 70f, 5f) < 1f && inPosition && diff < 10f)
                {
                    h.Timer = 8;
                }
            }
        }

        private void HandSetupReadySlam(HandPart h)
        {
            h.State = HState.Slam;
            h.Timer = 0;
            h.Skel.MorphToPlayOnce("Open", 10f);
            h.Act = HandAct.ReadySlam;
        }

        private void HandReadySlam(HandPart h)
        {
            h.Skel.Update();
            if (h.Timer != 0)
            {
                h.Timer--;
                if (h.Timer == 0)
                {
                    HandSetupSlam(h);
                }
            }
            else
            {
                var pp = PlayerPos;
                if (Oot.StepToF(ref h.Pos.y, RoomCenter.y + 300f, 30f) && XzDistToPlayer(h) < 140f)
                {
                    h.Timer = 20;
                }
                Oot.ScaledStepToS(ref h.RotX, -0x1000, 0x100);
                Oot.ApproachF(ref h.Pos.x, pp.x, 0.5f, 40f);
                Oot.ApproachF(ref h.Pos.z, pp.z, 0.5f, 40f);
                h.FlyLoop = true;
            }
        }

        private void HandSetupSlam(HandPart h)
        {
            h.State = HState.Slam;
            h.VelY = 1f;
            h.Skel.MorphToPlayOnce("Flat", 10f);
            HandSetDamage(h, 0x20);
            h.Ready = false;
            Sfx(Snd.FlyAttack, 1 + h.Index);
            h.Act = HandAct.Slam;
        }

        private void HandSlam(HandPart h)
        {
            h.Skel.Update();
            Oot.StepToS(ref h.ZMod, -0xDAC, 0x1F4);
            Oot.ScaledStepToS(ref h.RotX, 0, 0x1000);
            Oot.ScaledStepToS(ref h.YMod, 0, 0x1000);
            if (h.Timer != 0)
            {
                h.Timer--;
                if (h.Timer == 0)
                {
                    if (h.AcOn)
                    {
                        HandSetupEndSlam(h);
                    }
                    else
                    {
                        h.AcOn = true;
                        HandSetupWait(h);
                    }
                }
            }
            else
            {
                if (h.Ready)
                {
                    h.Timer = 30;
                    AtOff(h);
                }
                else
                {
                    h.VelY *= 1.5f;
                    if (Oot.StepToF(ref h.Pos.y, FloorHeight(h.Pos), h.VelY))
                    {
                        h.Ready = true;
                        Sfx(Snd.TaikoLow, 1 + h.Index);
                        SpawnShockwave(h);
                    }
                }
                if (h.AtHit)
                {
                    AtOff(h);
                    Knockback(h.AtVictim, 5f, YawTo(h.Pos, h.AtVictim), 0f);
                }
                Oot.ScaledStepToS(ref h.RotX, 0, 0x200);
            }
        }

        private void HandSetupReadySweep(HandPart h)
        {
            h.State = HState.Sweep;
            h.Skel.MorphToPlayOnce("Open", 10f);
            h.Radius = Oot.DistXZ(h.Pos, head.Pos);
            h.WorldRotY = Oot.Yaw(head.Pos, h.Pos);
            h.TargetYaw = (short)(h.HomeRotY + h.Parity * 0x2000);
            h.Act = HandAct.ReadySweep;
        }

        private void HandReadySweep(HandPart h)
        {
            h.Skel.Update();
            bool inPosition = Oot.StepToF(ref h.Pos.y, RoomCenter.y + 50f, 4f);
            inPosition &= Oot.ScaledStepToS(ref h.RotY, h.TargetYaw, 0x200);
            inPosition &= Oot.ScaledStepToS(ref h.WorldRotY, h.TargetYaw, 0x400);
            inPosition &= Oot.SmoothStepToF(ref h.Radius, XzDistToPlayer(head), 0.5f, 60f, 1f) < 10f;
            h.Pos.x = Oot.SinS(h.WorldRotY) * h.Radius + head.Pos.x;
            h.Pos.z = Oot.CosS(h.WorldRotY) * h.Radius + head.Pos.z;
            if (inPosition)
            {
                HandSetupSweep(h);
            }
            else
            {
                h.FlyLoop = true;
            }
        }

        private void HandSetupSweep(HandPart h)
        {
            h.Skel.MorphToPlayOnce("Flat", 5f);
            HandSetDamage(h, 0x10);
            h.TargetYaw = (short)(h.HomeRotY - h.Parity * 0x2000);
            h.MaxSpeed = 0x300;
            h.AngSpeed = 0;
            h.Ready = false;
            Sfx(Snd.FlyAttack, 1 + h.Index);
            h.Act = HandAct.Sweep;
        }

        private void HandSweep(HandPart h)
        {
            h.Skel.Update();
            h.AngSpeed = (short)Mathf.Min(h.AngSpeed + 0x60, h.MaxSpeed);
            if (Oot.SmoothStepToS(ref h.RotY, h.TargetYaw, 4, h.AngSpeed, 0x10) == 0)
            {
                HandSetupRetreat(h);
            }
            else if (h.AtHit)
            {
                AtOff(h);
                h.Ready = true;
                Knockback(h.AtVictim, 5f, (short)(h.RotY - h.Parity * 0x3800), 0f);
                short newTargetYaw = (short)(h.RotY - h.Parity * 0x1400);
                if ((short)(newTargetYaw - h.TargetYaw) * h.Parity > 0)
                {
                    h.TargetYaw = newTargetYaw;
                }
            }
            // só acerta quem está de pé (agachado passa por baixo, como o Link abaixado)
            h.AtOn = !h.Ready;
            h.Pos.x = Oot.SinS(h.RotY) * h.Radius + head.Pos.x;
            h.Pos.z = Oot.CosS(h.RotY) * h.Radius + head.Pos.z;
        }

        private void HandSetupReadyPunch(HandPart h)
        {
            h.State = HState.Punch;
            h.Skel.MorphToPlayOnce("Pushoff", 10f);
            h.Act = HandAct.ReadyPunch;
        }

        private void HandReadyPunch(HandPart h)
        {
            bool inPosition = Oot.ScaledStepToS(ref h.RotY, YawToPlayer(h), 0x400);
            if (h.Skel.Update() && inPosition)
            {
                h.Speed = 0.5f;
                h.Skel.MorphToPlayOnce("Fist", 5f);
                h.Hard = true;
                h.TargetRoll = (short)(h.Parity * 0x3F00);
                HandSetDamage(h, 0x10);
                h.Act = HandAct.Punch;
            }
        }

        private void HandPunch(HandPart h)
        {
            h.Skel.Update();
            Oot.StepToF(ref h.Pos.y, RoomCenter.y + 80f, 20f);
            if (Oot.ScaledStepToS(ref h.RotZ, h.TargetRoll, 0x400))
            {
                h.TargetRoll = (short)-h.TargetRoll;
            }
            h.Speed = Mathf.Min(h.Speed * 1.25f, 50f);
            h.Pos.x += h.Speed * Oot.SinS(h.RotY);
            h.Pos.z += h.Speed * Oot.CosS(h.RotY);
            if (AtWall(h.Pos))
            {
                HandSetupRetreat(h);
            }
            else if (h.AtHit)
            {
                Knockback(h.AtVictim, 10f, h.RotY, 5f);
                HandSetupRetreat(h);
            }
            h.FlyLoop = true;
        }

        private void HandSetupReadyClap(HandPart h)
        {
            h.State = HState.Clap;
            if (h.Other.State != HState.Clap)
            {
                HandSetupReadyClap(h.Other);
            }
            h.Skel.MorphToPlayOnce("Open", 10f);
            h.Radius = Oot.DistXZ(h.Pos, head.Pos);
            h.WorldRotY = Oot.Yaw(head.Pos, h.Pos);
            h.TargetYaw = (short)(h.HomeRotY - h.Parity * 0x1800);
            h.TargetRoll = (short)(h.Parity * 0x4000);
            h.Timer = 0;
            h.Ready = false;
            h.Other.Ready = false;
            h.Act = HandAct.ReadyClap;
        }

        private void HandReadyClap(HandPart h)
        {
            if (h.Timer != 0)
            {
                h.Timer--;
                if (h.Timer == 0)
                {
                    HandSetupClap(h);
                    HandSetupClap(h.Other);
                    h.Other.Radius = h.Radius;
                }
            }
            else if (!h.Ready)
            {
                bool r = h.Skel.Update();
                r &= Oot.ScaledStepToS(ref h.RotX, 0, 0x600);
                r &= Oot.ScaledStepToS(ref h.RotZ, h.TargetRoll, 0x600);
                r &= Oot.ScaledStepToS(ref h.RotY, h.TargetYaw, 0x200);
                r &= Oot.ScaledStepToS(ref h.WorldRotY, h.TargetYaw, 0x400);
                r &= Oot.SmoothStepToF(ref h.Radius, XzDistToPlayer(head), 0.5f, 50f, 1f) < 10f;
                r &= Oot.SmoothStepToF(ref h.Pos.y, RoomCenter.y + 95f, 0.5f, 30f, 1f) < 1f;
                h.Ready = r;
                h.Pos.x = Oot.SinS(h.WorldRotY) * h.Radius + head.Pos.x;
                h.Pos.z = Oot.CosS(h.WorldRotY) * h.Radius + head.Pos.z;
            }
            else if (h.Other.Ready)
            {
                h.Timer = 20;
            }
        }

        private void HandSetupClap(HandPart h)
        {
            h.Skel.MorphToPlayOnce("Flat", 3f);
            h.Timer = 0;
            h.MaxSpeed = 0x240;
            h.AngSpeed = 0;
            h.Ready = false;
            HandSetDamage(h, 0x20);
            h.Act = HandAct.Clap;
        }

        private void HandClap(HandPart h)
        {
            h.Skel.Update();
            if (h.Timer != 0)
            {
                h.Timer--;
                if (h.Timer == 0)
                {
                    HandReleasePlayer(h, true);
                    h.TargetYaw = (short)(h.HomeRotY - h.Parity * 0x1000);
                    h.Skel.MorphToPlayOnce("Open", 10f);
                    AtOff(h);
                    h.Act = HandAct.EndClap;
                }
                return;
            }
            if (h.AtHit)
            {
                AtOff(h);
                AtOff(h.Other);
                HandGrabPlayer(h, h.AtVictim);
            }
            if (h.Ready)
            {
                h.Timer = 30;
                AtOff(h);
            }
            else
            {
                h.AngSpeed = (short)Mathf.Min(h.AngSpeed + 0x40, h.MaxSpeed);
                if (Oot.ScaledStepToS(ref h.RotY, h.HomeRotY, h.AngSpeed))
                {
                    if (h.Index == Left)
                    {
                        Sfx(Snd.Clap, 1 + h.Index);
                    }
                    h.Ready = true;
                }
                else
                {
                    h.FlyLoop = true;
                }
                h.Pos.x = Oot.SinS(h.RotY) * h.Radius + head.Pos.x;
                h.Pos.z = Oot.CosS(h.RotY) * h.Radius + head.Pos.z;
            }
        }

        private void HandEndClap(HandPart h)
        {
            h.Skel.Update();
            Oot.ScaledStepToS(ref h.RotZ, 0, 0x200);
            if (Oot.ScaledStepToS(ref h.RotY, h.TargetYaw, 0x100))
            {
                HandSetupRetreat(h);
            }
            h.Pos.x = Oot.SinS(h.RotY) * h.Radius + head.Pos.x;
            h.Pos.z = Oot.CosS(h.RotY) * h.Radius + head.Pos.z;
        }

        private void HandSetupReadyGrab(HandPart h)
        {
            h.State = HState.Grab;
            h.Skel.MorphToPlayOnce("Open", 10f);
            h.TargetYaw = (short)(h.Parity * -0x5000);
            h.TargetRoll = (short)(h.Parity * 0x4000);
            h.Act = HandAct.ReadyGrab;
        }

        private void HandReadyGrab(HandPart h)
        {
            h.Skel.Update();
            bool inPosition = Oot.SmoothStepToS(ref h.RotZ, h.TargetRoll, 4, 0x800, 0x100) == 0;
            inPosition &= Oot.ScaledStepToS(ref h.RotY, YawToPlayer(h) + h.TargetYaw, 0xA00);
            Oot.ApproachF(ref h.Pos.y, RoomCenter.y + 95f, 0.5f, 20f);
            if (inPosition)
            {
                h.Skel.MorphToPlayOnce("Fist", 5f);
                h.WorldRotY = (short)(h.RotY + h.Parity * 0x4000);
                h.TargetYaw = h.WorldRotY;
                h.Timer = 30;
                h.Speed = 0.5f;
                HandSetDamage(h, 0x20);
                h.Act = HandAct.Grab;
            }
        }

        private void HandGrab(HandPart h)
        {
            if (h.Timer != 0)
            {
                h.Timer--;
            }
            h.WorldRotY = (short)((1f - Mathf.Sin(h.Timer * (Mathf.PI / 60f))) * (h.Parity * 0x2000) + h.TargetYaw);
            h.RotY = (short)(h.WorldRotY - h.Parity * 0x4000);
            if (h.Timer < 5)
            {
                Oot.SmoothStepToF(ref h.Speed, 0f, 0.5f, 25f, 5f);
                if (h.Skel.Update())
                {
                    AtOff(h);
                    h.Speed = 0f;
                    if (h.Grabbed >= 0)
                    {
                        if (Random.value < 0.5f)
                        {
                            h.Skel.MorphToLoop("Clench", 10f);
                            h.Timer = 20;
                            h.Act = HandAct.Crush;
                        }
                        else
                        {
                            h.Amplitude = -0x4000;
                            h.Timer = 1;
                            h.Center = new Vector3(h.Pos.x - Oot.SinS(h.RotY) * 200f, h.Pos.y, h.Pos.z - Oot.CosS(h.RotY) * 200f);
                            h.Act = HandAct.Swing;
                        }
                    }
                    else
                    {
                        HandSetupRetreat(h);
                    }
                }
            }
            else
            {
                h.Speed = Mathf.Min(h.Speed * 1.26f, 70f);
                h.FlyLoop = true;
            }
            if (h.AtHit)
            {
                AtOff(h);
                Sfx(Snd.Catch, 1 + h.Index);
                HandGrabPlayer(h, h.AtVictim);
                h.Timer = (short)Mathf.Min(h.Timer, 5);
            }
            h.Pos.x += h.Speed * Oot.SinS(h.WorldRotY);
            h.Pos.z += h.Speed * Oot.CosS(h.WorldRotY);
        }

        private void HandCrush(HandPart h)
        {
            h.Skel.Update();
            if (h.Timer != 0)
            {
                h.Timer--;
            }
            if (h.Grabbed < 0)
            {
                HandReleasePlayer(h, true);
                h.Skel.MorphToPlayOnce("Flat", 10f);
                h.Act = HandAct.EndCrush;
            }
            else
            {
                if (h.Timer == 0)
                {
                    h.Timer = 20;
                    Hurt(h.Grabbed, 8, Vector3.zero);
                }
                if (h.Skel.OnFrame(0f))
                {
                    Sfx(Snd.Catch, 1 + h.Index);
                }
            }
        }

        private void HandEndCrush(HandPart h)
        {
            if (h.Skel.Update())
            {
                HandSetupRetreat(h);
            }
        }

        private void HandSwing(HandPart h)
        {
            if (Oot.ScaledStepToS(ref h.RotX, h.Amplitude, h.Timer * 0xE4 + 0x1C8))
            {
                if (h.Amplitude != 0)
                {
                    h.Amplitude = 0;
                    if (h.Timer == 4)
                    {
                        h.Skel.MorphToPlayOnce("Flat", 4f);
                    }
                }
                else
                {
                    if (h.Timer == 4)
                    {
                        HandSetupRetreat(h);
                        return;
                    }
                    h.Amplitude = (short)(h.Timer == 3 ? -0x6000 : -0x4000);
                    h.Timer++;
                }
            }
            h.Pos.y = Oot.CosS(h.RotX + 0x4000) * 200f + h.Center.y;
            float offXZ = Oot.SinS(h.RotX + 0x4000) * 200f;
            h.Pos.x = Oot.SinS(h.RotY) * offXZ + h.Center.x;
            h.Pos.z = Oot.CosS(h.RotY) * offXZ + h.Center.z;
            if (h.Timer != 4)
            {
                h.RotZ = (short)((h.RotX + 0x4000) * h.Parity);
            }
            else
            {
                Oot.ScaledStepToS(ref h.RotZ, 0, 0x800);
            }
            if (h.Timer == 4 && h.Amplitude == 0 && h.Skel.Update() && h.Grabbed >= 0)
            {
                int victim = h.Grabbed;
                HandReleasePlayer(h, false);
                Knockback(victim, 15f, h.RotY, 2f);
            }
            h.FlyLoop = true;
        }

        private void HandSetupReel(HandPart h)
        {
            h.State = HState.Damaged;
            h.Skel.MorphToPlayOnce("Flat", 4f);
            h.Timer = 36;
            h.Center = h.Pos;
            SetColorFilter(h, 1, 200);
            h.Act = HandAct.Reel;
        }

        private void HandReel(HandPart h)
        {
            h.Skel.Update();
            if (h.Timer != 0)
            {
                h.Timer--;
            }
            if (h.Timer % 4 == 0)
            {
                if (h.Timer % 8 != 0)
                {
                    h.Skel.MorphToPlayOnce("Flat", 4f);
                }
                else
                {
                    h.Skel.MorphToPlayOnce("Fist", 6f);
                }
            }
            h.TintTimer = 200;
            h.Pos.x += Oot.RandCentered(20f);
            h.Pos.y += Oot.RandCentered(20f);
            h.Pos.z += Oot.RandCentered(20f);
            float floor = FloorHeight(h.Pos);
            if (h.Pos.y < floor + 100f)
            {
                Oot.StepToF(ref h.Pos.y, floor + 100f, 20f);
            }
            if (h.Timer == 0)
            {
                h.Skel.MorphToPlayOnce("DamagePose", 8f);
                h.Act = HandAct.ReadyShake;
            }
        }

        private void HandReadyShake(HandPart h)
        {
            float diff = Oot.SmoothStepToF(ref h.Pos.x, h.Home.x, 0.5f, 25f, 1f);
            diff += Oot.SmoothStepToF(ref h.Pos.z, h.Home.z, 0.5f, 25f, 1f);
            diff += Oot.SmoothStepToF(ref h.Pos.y, h.Home.y + 200f, 0.2f, 30f, 1f);
            bool inPosition = Oot.ScaledStepToS(ref h.RotX, 0x4000, 0x400);
            inPosition &= Oot.ScaledStepToS(ref h.RotZ, 0, 0x1000);
            inPosition &= Oot.ScaledStepToS(ref h.RotY, h.HomeRotY, 0x800);
            inPosition &= Oot.StepToS(ref h.ZMod, -0x5DC, 0x1F4);
            inPosition &= Oot.ScaledStepToS(ref h.YMod, h.Parity * -0x2000, 0x800);
            h.TintTimer = 200;
            if (diff < 30f && inPosition)
            {
                h.Timer = 200;
                h.Act = HandAct.Shake;
            }
            else
            {
                h.FlyLoop = true;
            }
        }

        private void HandShake(HandPart h)
        {
            h.Skel.Update();
            if (h.Timer != 0)
            {
                h.Timer--;
            }
            h.RotX = (short)(0x4000 + Mathf.Sin(h.Timer * (Mathf.PI / 5f)) * 0x2000);
            h.YMod = (short)(h.Parity * -0x2000 + Mathf.Sin(h.Timer * (Mathf.PI / 4f)) * 0x2800);
            if (h.Timer % 8 == 0)
            {
                Sfx(Snd.ShakeHand, 1 + h.Index);
            }
            if (h.Other.State == HState.Damaged)
            {
                if (h.Other.Act == HandAct.Shake || h.Other.Act == HandAct.ReadyCharge)
                {
                    HandSetupReadyCharge(h);
                }
                else if (h.Timer == 0)
                {
                    h.Timer = 80;
                }
            }
            else if (h.Timer == 0)
            {
                HandSetupSlam(h);
            }
        }

        private void HandSetupReadyCharge(HandPart h)
        {
            h.Skel.MorphToPlayOnce("Fist", 10f);
            h.Ready = false;
            h.Act = HandAct.ReadyCharge;
        }

        private void HandReadyCharge(HandPart h)
        {
            if (!h.Ready)
            {
                bool r = h.Skel.Update();
                r &= Oot.ScaledStepToS(ref h.RotX, 0, 0x800);
                r &= Oot.ScaledStepToS(ref h.RotY, h.HomeRotY + h.Parity * 0x1000, 0x800);
                r &= Oot.ScaledStepToS(ref h.YMod, 0, 0x800);
                r &= Oot.ScaledStepToS(ref h.RotZ, h.Parity * 0x2800, 0x800);
                r &= Oot.StepToS(ref h.ZMod, -0xDAC, 0x1F4);
                h.Ready = r;
                if (r)
                {
                    h.TintTimer = 0;
                }
            }
            else if (h.AtHit)
            {
                AtOff(h);
                AtOff(h.Other);
                AtOff(head);
                Knockback(h.AtVictim, 10f, h.RotY, 5f);
            }
        }

        private void HandSetupStunned(HandPart h)
        {
            h.Skel.MorphToPlayOnce("Idle", 10f);
            if (h.Act != HandAct.Damage)
            {
                h.Ready = false;
            }
            AtOff(h);
            h.AcOn = true;
            h.Hard = true;
            SetColorFilter(h, 1, (int)head.Skel.LastFrame("Knockout"));
            h.Act = HandAct.Stunned;
        }

        private void HandStunned(HandPart h)
        {
            h.Skel.Update();
            Oot.ApproachF(ref h.Pos.z, Oot.CosS(head.RotY) * 200f + h.Home.z, 0.5f, 25f);
            Oot.ApproachF(ref h.Pos.x, Oot.SinS(head.RotY) * 200f + h.Home.x, 0.5f, 25f);
            if (!h.Ready)
            {
                Oot.ScaledStepToS(ref h.YMod, 0, 0x800);
                Oot.StepToS(ref h.ZMod, -0xDAC, 0x1F4);
                Oot.ScaledStepToS(ref h.RotX, h.HomeRotX, 0x800);
                Oot.ScaledStepToS(ref h.RotZ, h.HomeRotZ, 0x800);
                Oot.ScaledStepToS(ref h.RotY, h.HomeRotY, 0x800);
                if (head.Act == HeadAct.Vulnerable)
                {
                    h.Ready = true;
                    h.Skel.MorphToPlayOnce("DamagePose", 10f);
                }
            }
            else
            {
                Oot.StepToF(ref h.Pos.y, FloorHeight(h.Pos), 30f);
            }
        }

        private void HandSetupDamage(HandPart h)
        {
            h.RotX = 0;
            h.Skel.MorphToPlayOnce("Open", 3f);
            h.Timer = 6;
            h.Act = HandAct.Damage;
        }

        private void HandDamage(HandPart h)
        {
            if (h.Timer != 0)
            {
                h.Timer--;
            }
            h.Skel.Update();
            float floor = FloorHeight(h.Pos);
            if (h.Timer >= 2)
            {
                h.RotX -= 0x200;
                Oot.StepToF(ref h.Pos.y, floor + 200f, 50f);
            }
            else
            {
                h.RotX += 0x400;
                Oot.StepToF(ref h.Pos.y, floor, 100f);
            }
            if (h.Timer == 0)
            {
                if (floor >= 0f)
                {
                    Sfx(Snd.TaikoHigh, 1 + h.Index);
                }
                HandSetupStunned(h);
            }
        }

        private void HandSetupRecover(HandPart h)
        {
            h.Skel.MorphToPlayOnce("Pushoff", 10f);
            h.Ready = false;
            h.Act = HandAct.Recover;
        }

        private void HandRecover(HandPart h)
        {
            Oot.SmoothStepToF(ref h.Pos.y, RoomCenter.y + 250f, 0.5f, 70f, 5f);
            if (h.Skel.Update() && !h.Ready)
            {
                h.Skel.MorphToPlayOnce("Hang", 10f);
                h.Ready = true;
            }
            h.FlyLoop = true;
        }

        private void HandSetupThrash(HandPart h)
        {
            h.State = HState.Death;
            h.Skel.MorphToPlayOnce("Open", 2f);
            h.RotX = 0;
            h.Timer = 160;
            if (h.Index == Left)
            {
                h.Amplitude = -0x800;
            }
            else
            {
                h.Amplitude = 0;
                h.RotX = -0x800;
            }
            h.AngSpeed = 0x180;
            h.Act = HandAct.Thrash;
        }

        private void HandThrash(HandPart h)
        {
            if (h.Timer != 0)
            {
                h.Timer--;
            }
            h.Skel.Update();
            Oot.ApproachF(ref h.Pos.z, Oot.CosS(head.RotY) * 200f + h.Home.z, 0.5f, 25f);
            Oot.ApproachF(ref h.Pos.x, Oot.SinS(head.RotY) * 200f + h.Home.x, 0.5f, 25f);
            if (Oot.ScaledStepToS(ref h.RotX, h.Amplitude, h.AngSpeed))
            {
                if (h.Amplitude != 0)
                {
                    h.Amplitude = 0;
                    h.Skel.MorphToPlayOnce("Flat", 5f);
                }
                else
                {
                    Sfx(Snd.TaikoHigh, 1 + h.Index);
                    h.Amplitude = -0x800;
                    h.Skel.MorphToPlayOnce("Open", 5f);
                }
                if (h.Timer < 80)
                {
                    h.AngSpeed = (short)Mathf.Max(h.AngSpeed - 0x40, 0x40);
                }
            }
            h.Pos.y = (h.AngSpeed / 256f + 0.5f) * 150f * (-1f / 0x800) * h.RotX;
            if (h.Timer == 0)
            {
                h.Skel.MorphToPlayOnce("Flat", 5f);
                h.Act = HandAct.Darken;
            }
        }

        private void HandDarken(HandPart h)
        {
            h.Skel.Update();
            Oot.ScaledStepToS(ref h.RotX, -0x800, h.AngSpeed);
            Oot.StepToF(ref h.Pos.y, RoomCenter.y + 90f, 5f);
            if (head.Act == HeadAct.Fall)
            {
                h.Skel.MorphToPlayOnce("Flat", 3f);
                h.Act = HandAct.Fall;
            }
        }

        private void HandFall(HandPart h)
        {
            h.Skel.Update();
            Oot.ScaledStepToS(ref h.RotX, 0, 0x400);
            h.Pos.y = head.Pos.y + 230f;
            if (head.Act == HeadAct.Melt)
            {
                h.Timer = 80;
                h.Act = HandAct.Melt;
            }
        }

        private void HandMelt(HandPart h)
        {
            if (h.Timer != 0)
            {
                h.Timer--;
            }
            h.Scale.y = Mathf.Max(0.0001f, h.Scale.y - 0.00025f);
            h.Scale.x += 0.000025f;
            h.Scale.z += 0.000025f;
            h.Pos.y = RoomCenter.y;
            if (h.Timer == 0)
            {
                h.Drawn = false;
                h.Act = HandAct.Finish;
            }
        }

        private void HandFinish(HandPart h)
        {
        }

        private void HandSelectAttack(HandPart h)
        {
            float rand = Random.value * 6f;
            if (h.Other.State == HState.Damaged)
            {
                rand = Mathf.Min(rand * (5f / 6f), 4f);
            }
            int r = Mathf.Min((int)rand, 5);
            PickTarget();
            if (r == 0)
            {
                HandSetupReadySlam(h);
            }
            else if (r == 1)
            {
                HandSetupReadySweep(h);
            }
            else if (r == 2)
            {
                HandSetupReadyPunch(h);
            }
            else if (r == 5)
            {
                HandSetupReadyClap(h);
            }
            else
            {
                HandSetupReadyGrab(h);
            }
        }

        private void MoveAround()
        {
            float sn = Oot.SinS(head.RotY), cs = Oot.CosS(head.RotY);
            if (head.Act != HeadAct.EndCharge)
            {
                head.Pos.x = RoomCenter.x + head.Radius * sn;
                head.Pos.z = RoomCenter.z + head.Radius * cs;
            }
            for (int i = 0; i < 2; i++)
            {
                var h = hands[i];
                var v = handOffsets[i];
                h.Pos.x = head.Pos.x + v.z * sn + v.x * cs;
                h.Pos.y = head.Pos.y + v.y;
                h.Pos.z = head.Pos.z + v.z * cs - v.x * sn;
                h.Home.x = head.Pos.x + 400f * sn + -200f * h.Parity * cs;
                h.Home.y = head.Pos.y;
                h.Home.z = head.Pos.z + 400f * cs - -200f * h.Parity * sn;
                h.HomeRotY = head.RotY;
                h.RotY = (short)(handYawOffsets[i] + head.RotY);
                float floor = FloorHeight(h.Pos);
                if (h.Pos.y < floor)
                {
                    h.Pos.y = floor;
                }
            }
        }

        // ------------------------------------------------------------------
        // Dano no chefe (as armas do jogo, via BongoHitbox -> host)
        // ------------------------------------------------------------------

        private bool AcAllowed => head.Act != HeadAct.Lurk && head.Act != HeadAct.Intro && head.Act < HeadAct.Death;

        private void HandCollisionCheck(HandPart h)
        {
            if (!AcAllowed || !h.AcOn || h.Hard || Time.time - lastHitTime[h.Index] < 0.25f)
            {
                return;
            }
            lastHitTime[h.Index] = Time.time;
            bool bothHands = true;
            AtOff(h);
            h.AcOn = false;
            HandReleasePlayer(h, true);
            if (h.Other.State == HState.Clap)
            {
                HandReleasePlayer(h.Other, true);
                HandSetupRetreat(h.Other);
            }
            HandSetupReel(h);
            if (h.Other.State != HState.Damaged)
            {
                bothHands = false;
            }
            HeadSetupDamagedHand(bothHands);
            Sfx(Snd.DamageHand, 1 + h.Index);
        }

        private void HeadCollisionCheck(int force)
        {
            if (!AcAllowed || !head.CylAcOn || Time.time - lastHitTime[2] < 0.25f)
            {
                return;
            }
            lastHitTime[2] = Time.time;
            float eyeY = models[0] != null ? models[0].Limb(8).position.y - Oot.Origin.y : 0f;
            Plugin.Log.LogInfo($"Bongo Bongo eye hit during {head.Act} (force {force}, hp {head.Hp}, eye {eyeY:F1} m above the drum).");
            if (head.Act == HeadAct.Vulnerable)
            {
                head.Hp -= Mathf.Max(1, force);
                if (head.Hp <= 0)
                {
                    HeadSetupDeath();
                    return;
                }
                HeadSetupDamage();
                HandSetupDamage(hands[Left]);
                HandSetupDamage(hands[Right]);
            }
            else
            {
                HeadSetupStunned();
                HandSetupStunned(hands[Right]);
                HandSetupStunned(hands[Left]);
            }
        }

        // ------------------------------------------------------------------
        // Dano nos jogadores
        // ------------------------------------------------------------------

        private static readonly Vector3[] BodyPoints = { new Vector3(0f, 0.3f, 0f), new Vector3(0f, 1.0f, 0f), new Vector3(0f, 1.8f, 0f) };

        /// <summary>CollisionCheck_SetAT: a primeira pessoa tocada pelas esferas leva o dano e liga AtHit.</summary>
        private void CheckAt(Part p, Sph[] spheres, int model)
        {
            if (p.AtHit || !p.Drawn)
            {
                return;
            }
            var m = models[model];
            var hand = p as HandPart;
            foreach (var pl in ArenaPlayers())
            {
                // varrida: no OoT só agachado escapa; aqui pular por cima também (pés acima de 0,3 m do tambor;
                // com 0,7 m o pulo do LC quase nunca bastava: o log mostrou acerto com os pés a 0,24 m)
                if (hand != null && hand.Act == HandAct.Sweep &&
                    (pl.isCrouching || (!pl.thisController.isGrounded && Oot.ToOot(pl.transform.position).y > 0.3f / Oot.Unit)))
                {
                    continue;
                }
                if (IsGrabbed(pl))
                {
                    continue;
                }
                var feet = pl.transform.position;
                foreach (var s in spheres)
                {
                    var c = s.Center;
                    if (hand != null && hand.Index == Left && s.Limb == 2)
                    {
                        c.z = -c.z;
                    }
                    var center = m.Limb(s.Limb).TransformPoint(new Vector3(-c.x, c.y, c.z) * MetersPerModelUnit);
                    float r = s.Radius * Oot.Unit + 0.35f;
                    bool hit = false;
                    foreach (var bp in BodyPoints)
                    {
                        if ((feet + bp - center).sqrMagnitude < r * r)
                        {
                            hit = true;
                            break;
                        }
                    }
                    if (hit)
                    {
                        p.AtHit = true;
                        p.AtVictim = (int)pl.playerClientId;
                        Plugin.Log.LogInfo($"Bongo Bongo hit {pl.playerUsername}: {(hand != null ? (hand.Index == Left ? "left " : "right ") + hand.Act : "head " + head.Act)} " +
                                           $"(feet {Oot.ToOot(feet).y:F0} units, grounded {pl.thisController.isGrounded}, crouching {pl.isCrouching}).");
                        Hurt(p.AtVictim, p.AtDamage, Vector3.zero);
                        return;
                    }
                }
            }
        }

        /// <summary>A onda do tapa (BossSst_SpawnShockwave + o cilindro de 1 de altura: pular desvia).</summary>
        private void SpawnShockwave(HandPart h)
        {
            int scale = 120;
            for (int i = 0; i < 3; i++)
            {
                h.WaveMove[i] = (i + 9) * 2;
                h.WaveScale[i] = scale;
                scale -= 50;
            }
            h.CylAtOn = true;
            h.Center = h.Pos;
            var at = h.Pos;
            Net.ToAll("BgWave", w => w.WriteValueSafe(at));
        }

        private void UpdateShockwave(HandPart h)
        {
            if (!h.CylAtOn)
            {
                return;
            }
            for (int i = 0; i < 3; i++)
            {
                h.WaveScale[i] += Mathf.Min(h.WaveMove[i] * 2, 20) + i;
                if (h.WaveMove[i] != 0)
                {
                    h.WaveMove[i]--;
                }
            }
            if (h.WaveMove[0] < 5)
            {
                h.CylAtOn = false;
                return;
            }
            float outer = h.WaveScale[0] * 0.01f * 85f;
            float inner = h.WaveScale[2] * 0.01f * 85f;
            foreach (var pl in ArenaPlayers())
            {
                var o = Oot.ToOot(pl.transform.position);
                float d = Oot.DistXZ(o, h.Center);
                // altura 1: só quem está no chão do tambor
                if (d < outer && d >= inner && Mathf.Abs(o.y - h.Center.y) < 12f && pl.thisController.isGrounded)
                {
                    h.CylAtOn = false;
                    int id = (int)pl.playerClientId;
                    Plugin.Log.LogInfo($"Bongo Bongo hit {pl.playerUsername}: shockwave (feet {o.y:F0} units).");
                    Hurt(id, 0x10, Vector3.zero);
                    Knockback(id, 8f, Oot.Yaw(h.Center, o), 4f);
                    return;
                }
            }
        }

        private static short YawTo(Vector3 from, int player)
        {
            var p = PlayerById(player);
            return p != null ? Oot.Yaw(from, Oot.ToOot(p.transform.position)) : (short)0;
        }

        private static PlayerControllerB PlayerById(int id)
        {
            var all = StartOfRound.Instance != null ? StartOfRound.Instance.allPlayerScripts : null;
            return all != null && id >= 0 && id < all.Length ? all[id] : null;
        }

        private static void Hurt(int player, int ootDamage, Vector3 force)
        {
            var p = PlayerById(player);
            if (p == null)
            {
                return;
            }
            int dmg = Mathf.Max(1, Mathf.RoundToInt(ootDamage * ModConfig.BongoDamageScale.Value));
            Net.ToClient("BgHurt", p.actualClientId, w =>
            {
                w.WriteValueSafe(dmg);
                w.WriteValueSafe(force);
            });
        }

        /// <summary>Actor_SetPlayerKnockbackLargeNoDamage: empurrão sem dano (velocidade e altura em unidades/quadro).</summary>
        private static void Knockback(int player, float speed, short yaw, float yVel)
        {
            if (player < 0)
            {
                return;
            }
            var dir = new Vector3(-Oot.SinS(yaw), 0f, Oot.CosS(yaw));
            var force = dir * (speed * 1.4f) + Vector3.up * (yVel * 1.2f + 2f);
            var p = PlayerById(player);
            if (p == null)
            {
                return;
            }
            Net.ToClient("BgHurt", p.actualClientId, w =>
            {
                w.WriteValueSafe(0);
                w.WriteValueSafe(force);
            });
        }

        private static void OnHurt(int dmg, Vector3 force)
        {
            var p = PlayerWarp.Local;
            if (p == null || p.isPlayerDead)
            {
                return;
            }
            if (dmg > 0)
            {
                p.DamagePlayer(dmg, hasDamageSFX: true, callRPC: true, CauseOfDeath.Crushing);
                HUDManager.Instance.ShakeCamera(ScreenShakeType.Big);
            }
            if (force.sqrMagnitude > 0.01f && localGrabHand < 0)
            {
                p.externalForceAutoFade += force;
            }
        }

        private bool IsGrabbed(PlayerControllerB p)
        {
            int id = (int)p.playerClientId;
            return hands[0].Grabbed == id || hands[1].Grabbed == id;
        }

        private void HandGrabPlayer(HandPart h, int player)
        {
            var p = PlayerById(player);
            if (p == null || p.isPlayerDead || h.Grabbed >= 0 || IsGrabbed(p))
            {
                return;
            }
            h.Grabbed = player;
            int hand = h.Index;
            Net.ToClient("BgGrab", p.actualClientId, w => w.WriteValueSafe(hand));
        }

        private void HandReleasePlayer(HandPart h, bool drop)
        {
            if (h.Grabbed < 0)
            {
                return;
            }
            var p = PlayerById(h.Grabbed);
            h.Grabbed = -1;
            if (p != null)
            {
                Net.ToClient("BgGrab", p.actualClientId, w => w.WriteValueSafe(-1));
            }
        }

        private void ValidateGrabs()
        {
            foreach (var h in hands)
            {
                if (h.Grabbed >= 0)
                {
                    var p = PlayerById(h.Grabbed);
                    if (p == null || p.isPlayerDead || !p.isPlayerControlled || !BongoArena.IsInArena(p.transform.position))
                    {
                        HandReleasePlayer(h, false);
                    }
                }
            }
        }

        private static void OnGrab(int hand)
        {
            var p = PlayerWarp.Local;
            if (p == null)
            {
                return;
            }
            if (hand >= 0)
            {
                if (Mario.MarioPlayer.IsLocalMario(p) || Leon.LeonPlayer.IsLocalLeon(p))
                {
                    // eles têm o próprio controle: só um tranco
                    p.externalForceAutoFade += Vector3.up * 6f;
                    return;
                }
                localGrabHand = hand;
                p.inSpecialInteractAnimation = true;
                HUDManager.Instance.ShakeCamera(ScreenShakeType.Small);
            }
            else if (localGrabHand >= 0)
            {
                localGrabHand = -1;
                p.inSpecialInteractAnimation = false;
                p.fallValue = 0f;
                p.fallValueUncapped = 0f;
            }
        }

        /// <summary>Preso na mão: a posição do jogador local segue a mão (player.world.pos = hand.world.pos).</summary>
        private void HoldGrabbedLocal()
        {
            var p = PlayerWarp.Local;
            if (p == null || p.isPlayerDead || models[1 + localGrabHand] == null)
            {
                OnGrab(-1);
                return;
            }
            var at = models[1 + localGrabHand].Root.transform.position + Vector3.down * 0.9f;
            bool cc = p.thisController.enabled;
            p.thisController.enabled = false;
            p.transform.position = at;
            p.thisController.enabled = cc;
            p.fallValue = 0f;
            p.fallValueUncapped = 0f;
        }

        /// <summary>Saiu da arena (morreu, teleporte): solta sem esperar o host.</summary>
        public static void ReleaseLocal() => OnGrab(-1);

        // ------------------------------------------------------------------
        // Rede: retrato
        // ------------------------------------------------------------------

        private Snap MakeSnap(Part p, int model)
        {
            var s = new Snap
            {
                Pos = p.Pos,
                Scale = p.Scale,
                Rx = p.RotX,
                Ry = p.RotY,
                Rz = p.RotZ,
                Frame = p.Skel.Frame,
                Serial = (byte)p.Skel.Serial,
                Morph = (byte)Mathf.Clamp(p.Skel.Morph, 0f, 255f),
                Anim = (byte)Mathf.Max(0, System.Array.IndexOf(p.AnimNames, p.Skel.Anim)),
            };
            byte f = 0;
            if (p.Drawn)
            {
                f |= FDrawn;
            }
            if (p.FlyLoop)
            {
                f |= FFly;
            }
            s.Tint = p.TintTimer > 0 ? p.TintKind : (byte)0;
            if (p is HeadPart hp)
            {
                if (hp.Vanish)
                {
                    f |= FVanish;
                }
                if (hp.Act == HeadAct.Charge)
                {
                    f |= FMove;
                }
                s.Mode = (byte)hp.Act;
                s.Timer = hp.Timer;
                s.Dark = (byte)Mathf.RoundToInt(hp.Dark * 255f);
            }
            else if (p is HandPart hd)
            {
                s.ZMod = hd.ZMod;
                s.YMod = hd.YMod;
                s.Dark = (byte)Mathf.RoundToInt(head.Dark * 255f);
            }
            s.Flags = f;
            return s;
        }

        private void SendSnap()
        {
            var a = MakeSnap(head, 0);
            var b = MakeSnap(hands[0], 1);
            var c = MakeSnap(hands[1], 2);
            Net.ToAll("BgSnap", w =>
            {
                Write(w, a);
                Write(w, b);
                Write(w, c);
            }, NetworkDelivery.UnreliableSequenced);
        }

        private static void Write(FastBufferWriter w, Snap s)
        {
            w.WriteValueSafe(s.Pos);
            w.WriteValueSafe(s.Scale);
            w.WriteValueSafe(s.Rx);
            w.WriteValueSafe(s.Ry);
            w.WriteValueSafe(s.Rz);
            w.WriteValueSafe(s.ZMod);
            w.WriteValueSafe(s.YMod);
            w.WriteValueSafe(s.Timer);
            w.WriteValueSafe(s.Anim);
            w.WriteValueSafe(s.Serial);
            w.WriteValueSafe(s.Morph);
            w.WriteValueSafe(s.Flags);
            w.WriteValueSafe(s.Tint);
            w.WriteValueSafe(s.Mode);
            w.WriteValueSafe(s.Dark);
            w.WriteValueSafe(s.Frame);
        }

        private static Snap Read(FastBufferReader r)
        {
            var s = new Snap();
            r.ReadValueSafe(out s.Pos);
            r.ReadValueSafe(out s.Scale);
            r.ReadValueSafe(out s.Rx);
            r.ReadValueSafe(out s.Ry);
            r.ReadValueSafe(out s.Rz);
            r.ReadValueSafe(out s.ZMod);
            r.ReadValueSafe(out s.YMod);
            r.ReadValueSafe(out s.Timer);
            r.ReadValueSafe(out s.Anim);
            r.ReadValueSafe(out s.Serial);
            r.ReadValueSafe(out s.Morph);
            r.ReadValueSafe(out s.Flags);
            r.ReadValueSafe(out s.Tint);
            r.ReadValueSafe(out s.Mode);
            r.ReadValueSafe(out s.Dark);
            r.ReadValueSafe(out s.Frame);
            return s;
        }

        private void OnSnap(FastBufferReader r)
        {
            for (int i = 0; i < 3; i++)
            {
                prev[i] = haveSnap ? cur[i] : default;
                cur[i] = Read(r);
                if (!haveSnap)
                {
                    prev[i] = cur[i];
                }
            }
            haveSnap = true;
            recvTime = Time.time;
        }

        // ------------------------------------------------------------------
        // Visual (todos)
        // ------------------------------------------------------------------

        private void Render()
        {
            if (!haveSnap)
            {
                return;
            }
            float a = Mathf.Clamp01((Time.time - recvTime) / Oot.Frame);
            for (int i = 0; i < 3; i++)
            {
                var p = prev[i];
                var c = cur[i];
                var m = models[i];
                bool drawn = (c.Flags & FDrawn) != 0;
                // no OoT a cabeça some (só a Lente da Verdade mostra); aqui fica sempre visível
                m.SetVisible(drawn);
                var pos = Vector3.Lerp(p.Pos, c.Pos, a);
                if ((c.Pos - p.Pos).sqrMagnitude > 400f * 400f)
                {
                    pos = c.Pos;
                }
                short rx = (short)(p.Rx + (short)(c.Rx - p.Rx) * a);
                short ry = (short)(p.Ry + (short)(c.Ry - p.Ry) * a);
                short rz = (short)(p.Rz + (short)(c.Rz - p.Rz) * a);
                m.Pose(pos, rx, ry, rz, c.Scale / 0.02f);
                string[] names = i == 0 ? HeadAnims : HandAnims;
                string clip = names[Mathf.Clamp(c.Anim, 0, names.Length - 1)];
                float frame = c.Frame;
                if (p.Serial == c.Serial && p.Anim == c.Anim && c.Frame >= p.Frame && c.Frame - p.Frame < 3f)
                {
                    frame = Mathf.Lerp(p.Frame, c.Frame, a);
                }
                m.Play(clip, frame, c.Serial, c.Morph);
                // cor de filtro (azul atordoado, vermelho dano) fixa, e o escurecer da morte
                float dark = c.Dark / 255f;
                if (dark > 0.01f)
                {
                    m.SetTint(new Color(0.02f, 0.02f, 0.08f), dark);
                }
                else if (c.Tint == 1)
                {
                    m.SetTint(new Color(0.25f, 0.35f, 1f), 0.55f);
                }
                else if (c.Tint == 2)
                {
                    m.SetTint(new Color(1f, 0.15f, 0.1f), 0.55f);
                }
                else
                {
                    m.SetTint(Color.white, 0f);
                }
                // sons contínuos (Actor_PlaySfx_Flagged)
                bool loop = drawn || i == 0 ? (c.Flags & (i == 0 ? FMove : FFly)) != 0 : false;
                var src = loops[i];
                if (src != null)
                {
                    src.volume = ModAudio.SfxVolume;
                    if (loop && !src.isPlaying)
                    {
                        src.Play();
                    }
                    else if (!loop && src.isPlaying)
                    {
                        src.Stop();
                    }
                }
            }
            foreach (var hb in hitboxes)
            {
                hb.gameObject.SetActive((cur[hb.Part < 2 ? 1 + hb.Part : 0].Flags & FDrawn) != 0);
            }
            if (scanNode != null)
            {
                bool show = (cur[0].Flags & FDrawn) != 0;
                if (scanNode.gameObject.activeSelf != show)
                {
                    scanNode.gameObject.SetActive(show);
                }
                // o terminal pode carregar depois: o ID da ficha chega aqui quando existir
                scanNode.creatureScanID = World.Bestiary.BongoBongo.FileId;
            }
        }

        private void PlaySound(byte snd, byte part)
        {
            if (snd >= Sounds.Length || models[0] == null)
            {
                return;
            }
            var at = part == 0 ? models[0].Limb(8).position : models[Mathf.Clamp(part, 1, 2)].Root.transform.position;
            ModAudio.PlayAt(Sounds[snd], at, 1f, 8f, 90f);
        }

        /// <summary>Posição do olho (para o scan e a música).</summary>
        public Vector3 EyePosition => models[0] != null ? models[0].Limb(8).position : Oot.Origin;
    }

    /// <summary>Alvo das armas do jogo (IHittable): parte 0/1 = mão esquerda/direita, 2 = olho. O host decide.</summary>
    internal class BongoHitbox : MonoBehaviour, IHittable
    {
        public byte Part;

        public bool Hit(int force, Vector3 hitDirection, PlayerControllerB playerWhoHit = null, bool playHitSFX = false, int hitID = -1)
        {
            byte part = Part;
            int f = Mathf.Max(1, force);
            Net.ToHost("BgDmgUp", w =>
            {
                w.WriteValueSafe(part);
                w.WriteValueSafe(f);
            });
            return true;
        }
    }

    /// <summary>O anel que sai do tapa no tambor (efeito BONGO_SHOCKWAVE): cresce como no jogo e some devagar.</summary>
    internal class BongoWaveFx : MonoBehaviour
    {
        private int frame;
        private float clock;
        private int scale = 120, move = 18;
        private Material mat;
        private static Mesh ring;

        public static void Spawn(Vector3 world)
        {
            var go = new GameObject("BongoWave");
            go.transform.position = world + Vector3.up * 0.05f;
            var fx = go.AddComponent<BongoWaveFx>();
            go.AddComponent<MeshFilter>().sharedMesh = Ring();
            fx.mat = Assets.MaterialFactory.CreateUnlitTransparent("BongoWave", null, new Color(0.55f, 0.45f, 1f, 0.5f), true);
            go.AddComponent<MeshRenderer>().sharedMaterial = fx.mat;
            fx.Apply();
        }

        private static Mesh Ring()
        {
            if (ring != null)
            {
                return ring;
            }
            const int n = 48;
            var v = new Vector3[n * 2];
            var t = new int[n * 6];
            for (int i = 0; i < n; i++)
            {
                float a = i * Mathf.PI * 2f / n;
                var d = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
                v[i * 2] = d * 0.8f;
                v[i * 2 + 1] = d;
                int j = (i + 1) % n;
                t[i * 6] = i * 2;
                t[i * 6 + 1] = i * 2 + 1;
                t[i * 6 + 2] = j * 2;
                t[i * 6 + 3] = j * 2;
                t[i * 6 + 4] = i * 2 + 1;
                t[i * 6 + 5] = j * 2 + 1;
            }
            ring = new Mesh { name = "BongoWaveRing", vertices = v, triangles = t };
            ring.RecalculateNormals();
            ring.RecalculateBounds();
            return ring;
        }

        private void Apply()
        {
            float r = scale * 0.01f * 85f * Oot.Unit;
            transform.localScale = new Vector3(r, 1f, r);
            if (mat != null)
            {
                mat.SetColor("_UnlitColor", new Color(0.55f, 0.45f, 1f, 0.5f * move / 18f));
            }
        }

        private void Update()
        {
            clock += Time.deltaTime;
            while (clock >= Oot.Frame)
            {
                clock -= Oot.Frame;
                frame++;
                scale += Mathf.Min(move * 2, 20);
                if (move > 0)
                {
                    move--;
                }
            }
            Apply();
            if (move == 0)
            {
                Destroy(gameObject);
            }
        }

        private void OnDestroy()
        {
            if (mat != null)
            {
                Destroy(mat);
            }
        }
    }
}

using System.Collections.Generic;
using System.Linq;
using BowserMod.Company;
using BowserMod.Halcyon;
using BowserMod.World;
using DunGen;
using GameNetcodeStuff;
using UnityEngine;

namespace BowserMod.Gallifrey
{
    /// <summary>
    /// What moves inside. The bell of the console: while it tolls every statue is only stone, afterwards more of them are awake; once a day.
    /// The two blue boxes: one step in here is a step out there, and sometimes not alone. The gangway to the island of books, which is drawn
    /// up again after a while. The orrery: its arms sweep through the hall as long as the vault behind it stands open. The clock: its
    /// pendulums can be held for a few seconds and then make up for the lost time. The blast that was stopped in the engine room slips on by
    /// a heartbeat now and then; the brake turns it back for a while.
    /// The host decides when, everybody runs the same clockwork.
    /// </summary>
    internal class GaArkMachines : MonoBehaviour
    {
        private const byte Bell = 1, Gang = 2, Orrery = 3, Clock = 4, Brake = 5, Slip = 6, Box = 7, Follow = 8;
        private const float GangMove = 4f, OrreryUp = 4f, OrreryTurn = 15f, BoxRest = 45f, Warn = 3.2f, Up = -82f;

        private static GaArkMachines instance;

        private class Arms
        {
            public Transform at;
            public float rest, speed;
        }

        private class Pendulum
        {
            public Transform at, box;
            public Vector3 mid;
            public float phase;
        }

        private GaArk owner;
        private readonly Dictionary<byte, List<(InteractTrigger use, Transform arm)>> levers = new Dictionary<byte, List<(InteractTrigger, Transform)>>();
        private readonly List<Arms> arms = new List<Arms>();
        private readonly List<Pendulum> bobs = new List<Pendulum>();
        private readonly List<(Transform at, Quaternion rest, float speed)> gears = new List<(Transform, Quaternion, float)>();
        private readonly List<(Transform at, Vector3 rest, float phase)> floats = new List<(Transform, Vector3, float)>();
        private readonly List<(Transform at, float half)> rotors = new List<(Transform, float)>();
        private readonly List<(Transform at, Vector3 rest, float wait)> shades = new List<(Transform, Vector3, float)>();
        private readonly List<Transform> blast = new List<Transform>(), boxes = new List<Transform>();
        private readonly List<InteractTrigger> boxUse = new List<InteractTrigger>();
        private Transform gang, gate, sweep, blastBox, star, disc;
        private Vector3 gateRest, starRest;
        private float gangYaw;
        private UnityEngine.Rendering.HighDefinition.HDAdditionalLightData starData;
        private float starFull;
        private Renderer starHalo;
        private AudioSource rotorSound, orrerySound, starSound, blastSound;
        private float bellAt = -1000f, bellFor, gangAt = -1000f, gangFor, orreryAt = -1000f, orreryFor, clockAt = -1000f, clockFor, brakeAt = -1000f, brakeFor, slipAt = -1000f, boxAt = -1000f, gearAngle, tick, hurt, tolls;
        private bool gangBack = true, orreryBack = true, clockBack = true, burst = true, odd, bellUsed;
        private float hostBell, hostGang, hostOrrery, hostClock, hostBrake, hostSlip = 60f, hostBox, hostHit;

        /// <summary>Seconds left in which no statue moves.</summary>
        public static float Still => instance != null ? Mathf.Max(0f, instance.bellAt + instance.bellFor - Time.time) : 0f;

        public static void RegisterMessages()
        {
            Net.On("GaAsk", (sender, r) =>
            {
                r.ReadValueSafe(out byte what);
                r.ReadValueSafe(out int which);
                if (Net.IsHost && instance != null)
                {
                    instance.HostAsk(what, which);
                }
            });
            Net.On("GaDo", (sender, r) =>
            {
                r.ReadValueSafe(out byte what);
                r.ReadValueSafe(out float seconds);
                r.ReadValueSafe(out int which);
                instance?.Apply(what, seconds, which);
            });
        }

        /// <summary>Before the monsters' paths are made: what has to be let down first is up.</summary>
        public static void DrawUp(Dungeon d)
        {
            foreach (var t in d.GetComponentsInChildren<Transform>(true))
            {
                if (t.name == "CR_Gang")
                {
                    t.localRotation *= Quaternion.Euler(Up, 0f, 0f);
                }
            }
        }

        public void Setup(GaArk ark, Transform[] all)
        {
            instance = this;
            owner = ark;
            foreach (var t in all)
            {
                string n = t.name;
                if (n.StartsWith("CR_Lever_"))
                {
                    switch (n.Substring(9))
                    {
                        case "Bell": Lever(t, Bell, "Sound the bell : [LMB]"); break;
                        case "Gang": Lever(t, Gang, "Let the gangway down : [LMB]"); break;
                        case "Orrery": Lever(t, Orrery, "Set the planets going : [LMB]"); break;
                        case "Clock": Lever(t, Clock, "Hold the pendulums : [LMB]"); break;
                        case "Brake": Lever(t, Brake, "Turn it back : [LMB]"); break;
                    }
                }
                else if (n.StartsWith("CR_Arm"))
                {
                    float[] speeds = { 1f, -1.7f, 2.6f, -0.6f };
                    arms.Add(new Arms { at = t, rest = t.localEulerAngles.y, speed = speeds[(n[6] - '0') % 4] });
                }
                else if (n == "CR_KillArm")
                {
                    sweep = t;
                }
                else if (n == "CR_Gate_Orrery")
                {
                    gate = t;
                    gateRest = t.localPosition;
                }
                else if (n.StartsWith("CR_Pendulum"))
                {
                    bobs.Add(new Pendulum { at = t, box = t.Find("CR_KillBob"), mid = t.localEulerAngles, phase = n.EndsWith("0") ? 1.2f : 3.6f });
                }
                else if (n.StartsWith("CR_Gear"))
                {
                    gears.Add((t, t.localRotation, new[] { 9f, -12.3f, 18f, -8f, 15f, 9.7f, -8.5f }[(n[7] - '0') % 7]));
                }
                else if (n.StartsWith("CR_Float"))
                {
                    floats.Add((t, t.localPosition, (n[8] - '0') * 1.37f));
                }
                else if (n.StartsWith("CR_Rotor"))
                {
                    rotors.Add((t, n.EndsWith("0") ? 0f : Mathf.PI));
                }
                else if (n.StartsWith("CR_Shade"))
                {
                    shades.Add((t, t.localPosition, Random.Range(6f, 20f)));
                }
                else if (n.StartsWith("CR_Blast"))
                {
                    blast.Add(t);
                }
                else if (n == "CR_KillBlast")
                {
                    blastBox = t;
                }
                else if (n == "CR_Gang")
                {
                    gang = t;
                    gangYaw = t.localEulerAngles.y;
                }
                else if (n == "CR_Star")
                {
                    star = t;
                    starRest = t.localScale;
                    starData = t.GetComponentInChildren<UnityEngine.Rendering.HighDefinition.HDAdditionalLightData>();
                    starFull = starData != null ? starData.lightDimmer : 1f;
                    starHalo = t.GetComponentsInChildren<MeshRenderer>(true).FirstOrDefault(r => r.name == "Halo");
                    disc = t.Find("CR_Disc");
                }
                else if (n == "CR_Box")
                {
                    int me = boxes.Count;
                    boxes.Add(t);
                    var use = DrillFx.Trigger(t, "CR_Use", new Vector3(0f, 2.1f, 0f), new Vector3(3.4f, 3.6f, 3.4f), 1.1f, p => Ask(Box, me));
                    use.hoverTip = "Step inside : [LMB]";
                    use.disabledHoverTip = "[Locked from inside]";
                    boxUse.Add(use);
                }
            }
            if (rotors.Count > 0)
            {
                rotorSound = Around("ak_rotor", rotors[0].at.position + Vector3.up * 3f, 4f, 26f);
            }
            if (sweep != null)
            {
                orrerySound = Around("ak_orrery", sweep.parent.position + Vector3.up * 3f, 6f, 48f);
            }
            if (star != null)
            {
                starSound = Around("ak_eye", star.position, 7f, 60f);
            }
            if (blastBox != null)
            {
                blastSound = Around("ak_blast_loop", blastBox.position, 4f, 26f);
            }
        }

        private AudioSource Around(string clip, Vector3 at, float min, float max)
        {
            var s = owner.Loop(clip, 1f);
            s.transform.position = at;
            s.minDistance = min;
            s.maxDistance = max;
            return s;
        }

        private void Lever(Transform post, byte ask, string tip)
        {
            var t = DrillFx.Trigger(post, "CR_Use", new Vector3(0f, 0.35f, 0f), new Vector3(0.8f, 1f, 0.8f), 0.8f, p => Ask(ask, 0));
            t.hoverTip = tip;
            t.disabledHoverTip = "[It will not move]";
            t.interactable = true;
            if (!levers.TryGetValue(ask, out var list))
            {
                levers[ask] = list = new List<(InteractTrigger, Transform)>();
            }
            list.Add((t, post.Find("Arm")));
        }

        private void OnDestroy()
        {
            if (instance == this)
            {
                instance = null;
            }
        }

        // ------------------------------------------------------------------ host

        private static void Ask(byte what, int which) => Net.ToHost("GaAsk", w =>
        {
            w.WriteValueSafe(what);
            w.WriteValueSafe(which);
        });

        private static void Tell(byte what, float seconds, int which = 0) => Net.ToAll("GaDo", w =>
        {
            w.WriteValueSafe(what);
            w.WriteValueSafe(seconds);
            w.WriteValueSafe(which);
        });

        private void HostAsk(byte what, int which)
        {
            float now = Time.time;
            switch (what)
            {
                case Bell when !bellUsed && levers.ContainsKey(Bell):
                    bellUsed = true;
                    float quiet = Mathf.Clamp(ModConfig.GallifreyBellSeconds.Value, 5f, 90f);
                    hostBell = now + quiet;
                    Tell(Bell, quiet);
                    break;
                case Gang when gang != null && now > hostGang:
                    float open = Mathf.Clamp(ModConfig.GallifreyGangwaySeconds.Value, 10f, 180f);
                    hostGang = now + open + GangMove * 2f;
                    Tell(Gang, open);
                    break;
                case Orrery when sweep != null && now > hostOrrery:
                    float turn = Mathf.Clamp(ModConfig.GallifreyOrrerySeconds.Value, 15f, 180f);
                    hostOrrery = now + turn + OrreryUp * 2f;
                    Tell(Orrery, turn);
                    break;
                case Clock when bobs.Count > 0 && now > hostClock:
                    float held = Mathf.Clamp(ModConfig.GallifreyPendulumSeconds.Value, 6f, 60f);
                    hostClock = now + held + 62f;
                    Tell(Clock, held);
                    break;
                case Brake when blastBox != null && now > hostBrake:
                    float safe = Mathf.Clamp(ModConfig.GallifreyBrakeSeconds.Value, 10f, 120f);
                    hostBrake = now + safe + 8f;
                    hostSlip = now + safe;
                    Tell(Brake, safe);
                    break;
                case Box when boxes.Count > 1 && now > hostBox:
                    hostBox = now + BoxRest;
                    Tell(Box, 0f, which);
                    // whoever was close behind comes out of it too, a little later
                    if (Random.value < Mathf.Clamp01(ModConfig.GallifreyBoxFollower.Value))
                    {
                        StartCoroutine(HostFollow(which));
                    }
                    break;
            }
        }

        private System.Collections.IEnumerator HostFollow(int from)
        {
            var who = GaAngels.Closest(boxes[from].position, 26f);
            if (who == null)
            {
                yield break;
            }
            yield return new WaitForSeconds(7f);
            if (who != null && !who.Seen)
            {
                Tell(Follow, 0f, Other(from));
                who.HostMove(Front(Other(from), 3.4f));
            }
        }

        private int Other(int from) => (from + 1) % boxes.Count;

        /// <summary>The ground in front of a box.</summary>
        private Vector3 Front(int box, float far)
        {
            var b = boxes[box];
            foreach (int turn in new[] { 0, 90, -90, 180 })
            {
                var dir = Quaternion.Euler(0f, turn, 0f) * b.forward;
                if (!Physics.Linecast(b.position + Vector3.up * 1.4f + dir * 1.8f, b.position + Vector3.up * 1.4f + dir * (far + 0.7f), StartOfRound.Instance.collidersAndRoomMaskAndDefault, QueryTriggerInteraction.Ignore)
                    && UnityEngine.AI.NavMesh.SamplePosition(b.position + dir * far, out var hit, 1.2f, -1))
                {
                    return hit.position;
                }
            }
            return UnityEngine.AI.NavMesh.SamplePosition(b.position + b.forward * far, out var any, 6f, -1) ? any.position : b.position + b.forward * far;
        }

        private void HostWatch()
        {
            if (hostBell > 0f && Time.time > hostBell)
            {
                // it calls them, too
                hostBell = 0f;
                GaAngels.HostStir(Mathf.Max(1, ModConfig.GallifreyBellWakes.Value));
            }
            if (blastBox != null && ModConfig.GallifreyMachines.Value && Time.time > hostSlip && StartOfRound.Instance.shipHasLanded)
            {
                if (StartOfRound.Instance.allPlayerScripts.Any(p => p != null && p.isPlayerControlled && !p.isPlayerDead && (p.transform.position - blastBox.position).sqrMagnitude < 30f * 30f))
                {
                    hostSlip = Time.time + Random.Range(65f, 120f);
                    Tell(Slip, 0f);
                }
                else
                {
                    hostSlip = Time.time + 8f;
                }
            }
        }

        // ------------------------------------------------------------------ everybody

        private void Apply(byte what, float seconds, int which)
        {
            float now = Time.time;
            switch (what)
            {
                case Bell:
                    bellAt = now;
                    bellFor = seconds;
                    bellUsed = true;
                    tolls = 0f;
                    GaArk.PlayAt("ak_lever", At(Bell), 3f, 30f, 0.9f);
                    Plugin.Log.LogInfo($"Gallifrey: the bell tolls, the statues stand still for {seconds:0} s.");
                    break;
                case Gang when gang != null:
                    gangAt = now;
                    gangFor = seconds;
                    gangBack = false;
                    GaArk.PlayAt("ak_lever", At(Gang), 3f, 30f, 0.9f);
                    GaArk.PlayAt("ak_gang", gang.position, 5f, 45f, 1f);
                    break;
                case Orrery when sweep != null:
                    orreryAt = now;
                    orreryFor = seconds;
                    orreryBack = false;
                    GaArk.PlayAt("ak_lever", At(Orrery), 3f, 30f, 0.9f);
                    GaArk.PlayAt("ak_gate", gate.position, 4f, 45f, 1f);
                    RoundManager.Instance.PlayAudibleNoise(sweep.parent.position, 34f, 0.8f, 0, false, 14651);
                    break;
                case Clock when bobs.Count > 0:
                    clockAt = now;
                    clockFor = seconds;
                    clockBack = false;
                    GaArk.PlayAt("ak_lever", At(Clock), 3f, 30f, 0.9f);
                    GaArk.PlayAt("ak_halted", bobs[0].at.position + Vector3.down * 8f, 6f, 50f, 1f);
                    break;
                case Brake when blastBox != null:
                    brakeAt = now;
                    brakeFor = seconds;
                    GaArk.PlayAt("ak_lever", At(Brake), 3f, 30f, 0.9f);
                    GaArk.PlayAt("ak_rewind", blastBox.position, 5f, 45f, 0.9f);
                    break;
                case Slip when blastBox != null:
                    slipAt = now;
                    burst = false;
                    GaArk.PlayAt("ak_rewind", blastBox.position, 6f, 50f, 1f);
                    break;
                case Box when boxes.Count > 1:
                    boxAt = now;
                    int to = Other(which);
                    GaArk.PlayAt("ak_vworp", boxes[which].position + Vector3.up * 2f, 4f, 45f, 1f);
                    GaArk.PlayAt("ak_arrive", boxes[to].position + Vector3.up * 2f, 4f, 45f, 1f);
                    // whoever stands at the door goes with it
                    var p = PlayerWarp.Local;
                    if (p != null && !p.isPlayerDead && p.isInsideFactory && (p.transform.position - boxes[which].position).sqrMagnitude < 4.6f * 4.6f && Mathf.Abs(p.transform.position.y - boxes[which].position.y) < 2.5f)
                    {
                        StartCoroutine(Travel(p, to));
                    }
                    break;
                case Follow when which < boxes.Count:
                    GaArk.PlayAt("ak_arrive", boxes[which].position + Vector3.up * 2f, 4f, 45f, 1f);
                    break;
            }
        }

        private System.Collections.IEnumerator Travel(PlayerControllerB p, int to)
        {
            ScreenFade.To(1f, 0.7f);
            yield return new WaitForSeconds(0.85f);
            if (p != null && !p.isPlayerDead)
            {
                var at = Front(to, 2.6f);
                var d = at - boxes[to].position;
                PlayerWarp.WarpLocal(at, Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg, false, true);
            }
            yield return new WaitForSeconds(0.35f);
            ScreenFade.To(0f, 1.1f);
        }

        private Vector3 At(byte what) => levers.TryGetValue(what, out var l) && l.Count > 0 ? l.OrderBy(x => PlayerWarp.Local != null ? (x.use.transform.position - PlayerWarp.Local.transform.position).sqrMagnitude : 0f).First().use.transform.position : transform.position;

        private void Set(byte what, float since, float back, bool free)
        {
            if (!levers.TryGetValue(what, out var list))
            {
                return;
            }
            float angle = Mathf.Lerp(-35f, 38f, Mathf.Clamp01(since / 0.28f) * (1f - Mathf.SmoothStep(0f, 1f, (since - back) / 1.8f)));
            foreach (var (use, arm) in list)
            {
                use.interactable = free && ModConfig.GallifreyMachines.Value;
                arm.localRotation = Quaternion.Euler(angle, 0f, 0f);
            }
        }

        private void Update()
        {
            float now = Time.time;
            hurt -= Time.deltaTime;
            UpdateBell(now - bellAt);
            if (gang != null)
            {
                UpdateGang(now - gangAt);
            }
            if (sweep != null)
            {
                UpdateOrrery(now - orreryAt);
            }
            if (bobs.Count > 0)
            {
                UpdateClock(now - clockAt);
            }
            if (blastBox != null)
            {
                UpdateBlast(now);
            }
            UpdateRest(now);
            if (Net.IsHost)
            {
                HostWatch();
            }
        }

        private void UpdateBell(float t)
        {
            Set(Bell, t, 1e6f, !bellUsed);
            // three strokes, heard everywhere
            if (t < bellFor && t > tolls)
            {
                tolls += 6f;
                GaArk.PlayAt("ak_bell", At(Bell) + Vector3.up * 6f, 40f, 400f, tolls < 7f ? 1f : 0.75f);
            }
        }

        private void UpdateGang(float t)
        {
            float back = GangMove + gangFor;
            bool busy = t < back + GangMove;
            Set(Gang, t, back, !busy);
            float down = busy ? t < back ? Mathf.SmoothStep(0f, 1f, t / GangMove) : 1f - Mathf.SmoothStep(0f, 1f, (t - back) / GangMove) : 0f;
            gang.localRotation = Quaternion.Euler(Mathf.Lerp(Up, 0f, down), gangYaw, 0f);
            if (!gangBack && t > back)
            {
                gangBack = true;
                GaArk.PlayAt("ak_gang", gang.position, 5f, 45f, 1f, 0.94f);
            }
        }

        private void UpdateOrrery(float t)
        {
            float back = OrreryUp + orreryFor;
            bool busy = t < back + OrreryUp;
            Set(Orrery, t, back, !busy);
            float share = busy ? t < back ? Mathf.SmoothStep(0f, 1f, t / OrreryUp) : 1f - Mathf.SmoothStep(0f, 1f, (t - back) / OrreryUp) : 0f;
            gate.localPosition = gateRest + Vector3.down * (4.3f * share);
            HcDeep.Fade(orrerySound, share * GaArk.Loudness * 0.9f, 1f);
            if (!orreryBack && t > back)
            {
                orreryBack = true;
                GaArk.PlayAt("ak_gate", gate.position, 4f, 45f, 1f, 0.92f);
            }
            if (share <= 0f)
            {
                return;
            }
            foreach (var a in arms)
            {
                a.rest = Mathf.Repeat(a.rest + 360f / OrreryTurn * a.speed * share * Time.deltaTime, 360f);
                a.at.localRotation = Quaternion.Euler(0f, a.rest, 0f);
            }
            if (share < 0.25f)
            {
                return;
            }
            var p = Target();
            if (p != null && (p.transform.position - sweep.parent.position).sqrMagnitude < 16f * 16f)
            {
                // under the rod one can duck, under the red world at its end one cannot
                float high = p.isCrouching ? 0.75f : 2.0f;
                for (float y = 0.4f; y <= high; y += 0.4f)
                {
                    var at = p.transform.position + Vector3.up * y;
                    var v = sweep.InverseTransformPoint(at);
                    bool ball = v.z * sweep.localScale.z > sweep.localScale.z * 0.5f - 2f;
                    if (Mathf.Abs(v.x) < 0.5f && Mathf.Abs(v.y) < 0.5f && Mathf.Abs(v.z) < 0.5f && (ball || y > 0.8f))
                    {
                        hurt = 1.4f;
                        GaArk.PlayAt("ak_halt1", at, 4f, 40f, 1f);
                        p.DamagePlayer(55, true, true, CauseOfDeath.Bludgeoning, 0, false, sweep.parent.right * 10f);
                        if (!p.isPlayerDead)
                        {
                            p.externalForceAutoFade += sweep.parent.right * 17f + Vector3.up * 7f;
                        }
                        break;
                    }
                }
            }
            HostStrike(sweep, 2);
        }

        /// <summary>The local player, if something may hit them right now.</summary>
        private PlayerControllerB Target()
        {
            var p = PlayerWarp.Local;
            return p != null && !p.isPlayerDead && p.isPlayerControlled && p.isInsideFactory && hurt <= 0f && ModConfig.GallifreyMachines.Value ? p : null;
        }

        private void HostStrike(Transform box, int force)
        {
            if (!Net.IsHost || Time.time < hostHit)
            {
                return;
            }
            foreach (var e in RoundManager.Instance.SpawnedEnemies.ToList())
            {
                if (e != null && !e.isEnemyDead && e.enemyType.canDie && (e.transform.position - box.position).sqrMagnitude < 200f && (GaArk.Within(box, e.transform.position + Vector3.up * 0.8f) || GaArk.Within(box, e.transform.position + Vector3.up * 1.6f)))
                {
                    hostHit = Time.time + 0.5f;
                    e.HitEnemyOnLocalClient(force, Vector3.up, null, true);
                }
            }
        }

        private void UpdateClock(float t)
        {
            const float Fast = 58f;
            bool held = t < clockFor, fast = !held && t < clockFor + Fast;
            Set(Clock, t, clockFor, t > clockFor + Fast + 3f);
            if (!clockBack && !held)
            {
                clockBack = true;
                GaArk.PlayAt("ak_powerup", bobs[0].at.position + Vector3.down * 6f, 6f, 45f, 0.6f, 1.2f);
            }
            float rate = Mathf.PI * 2f / 7.2f * (fast ? Mathf.Lerp(1f, 2f, (t - clockFor) / 4f) * Mathf.Lerp(0.5f, 1f, (clockFor + Fast - t) / 4f) : 1f);
            bool near = owner.CameraNear(bobs[0].at.position + Vector3.down * 10f, 40f);
            foreach (var b in bobs)
            {
                float before = Mathf.Sin(b.phase);
                // held at the end of a swing, never over the bridge
                if (!held || Mathf.Abs(before) < 0.985f)
                {
                    b.phase = Mathf.Repeat(b.phase + rate * Time.deltaTime, Mathf.PI * 2f);
                }
                float s = Mathf.Sin(b.phase);
                b.at.localRotation = Quaternion.Euler(b.mid.x, b.mid.y, 33f * s);
                if (near && before * s < 0f)
                {
                    GaArk.PlayAt("ak_swing", b.at.position + Vector3.down * 12f, 4f, 28f, 0.8f, fast ? 1.35f : 1f);
                }
                var p = Target();
                if (p != null && b.box != null && (p.transform.position - b.box.position).sqrMagnitude < 25f)
                {
                    float high = p.isCrouching ? 1.1f : 2.1f;
                    for (float y = 0.3f; y <= high; y += 0.4f)
                    {
                        if (GaArk.Within(b.box, p.transform.position + Vector3.up * y))
                        {
                            hurt = 1f;
                            GaArk.PlayAt("ak_snap", p.transform.position, 4f, 40f, 1f);
                            Plugin.Log.LogInfo($"Gallifrey: a pendulum took the player at {p.transform.position}.");
                            p.KillPlayer(b.at.right * (Mathf.Cos(b.phase) > 0f ? 13f : -13f) + Vector3.up * 3f, true, CauseOfDeath.Crushing);
                            break;
                        }
                    }
                }
                if (b.box != null)
                {
                    HostStrike(b.box, 3);
                }
            }
            float speed = held ? 0f : fast ? 2f : 1f;
            gearAngle += Time.deltaTime * speed;
            if (near)
            {
                foreach (var (at, rest, sp) in gears)
                {
                    at.localRotation = rest * Quaternion.Euler(0f, 0f, Mathf.Repeat(sp * gearAngle, 360f));
                }
                tick -= Time.deltaTime * speed;
                if (tick <= 0f)
                {
                    tick = 1f;
                    odd = !odd;
                    GaArk.PlayAt(odd ? "ak_tick1" : "ak_tick2", gears[0].at.position, 5f, 34f, 0.7f);
                }
            }
        }

        private void UpdateBlast(float now)
        {
            float b = now - brakeAt, s = now - slipAt;
            Set(Brake, b, brakeFor, b > brakeFor + 8f);
            float size = 1f + 0.012f * Mathf.Sin(now * 0.7f);
            if (b < brakeFor)
            {
                size = Mathf.Lerp(size, 0.13f, Mathf.SmoothStep(0f, 1f, b / 3f));
            }
            if (s < Warn)
            {
                // drawn in, like a breath; after the brake it starts from almost nothing
                size = Mathf.Min(size, Mathf.Lerp(brakeAt + brakeFor > slipAt - 1.5f ? 0.13f : 1f, 0.42f, Mathf.SmoothStep(0f, 1f, s / Warn)));
            }
            else if (s < Warn + 2.2f)
            {
                float t = s - Warn;
                size = t < 0.4f ? Mathf.Lerp(0.42f, 1.16f, 1f - (1f - t / 0.4f) * (1f - t / 0.4f)) : Mathf.Lerp(1.16f, 1f, Mathf.SmoothStep(0f, 1f, (t - 0.4f) / 1.6f));
            }
            foreach (var t in blast)
            {
                t.localScale = Vector3.one * size;
            }
            HcDeep.Fade(blastSound, owner.CameraNear(blastBox.position, 30f) ? GaArk.Loudness * 0.55f : 0f, 0.6f);
            if (burst || s < Warn)
            {
                return;
            }
            burst = true;
            GaArk.PlayAt("ak_burst", blastBox.position, 9f, 75f, 1f);
            RoundManager.Instance.PlayAudibleNoise(blastBox.position, 40f, 1f, 0, false, 14652);
            var p = PlayerWarp.Local;
            if (p != null && (p.transform.position - blastBox.position).sqrMagnitude < 25f * 25f)
            {
                HUDManager.Instance.ShakeCamera(ScreenShakeType.Big);
            }
            p = Target();
            if (p != null && GaArk.Within(blastBox, p.transform.position + Vector3.up * 0.6f))
            {
                hurt = 1f;
                p.KillPlayer((p.transform.position - blastBox.position).normalized * 16f + Vector3.up * 8f, true, CauseOfDeath.Blast);
            }
            hostHit = 0f;
            HostStrike(blastBox, 5);
        }

        /// <summary>What only moves: the column of the console, the pieces of the broken library, the star, the shadows behind the panes, the boxes.</summary>
        private void UpdateRest(float now)
        {
            if (rotors.Count > 0)
            {
                bool near = owner.CameraNear(rotors[0].at.position, 45f);
                HcDeep.Fade(rotorSound, near ? GaArk.Loudness * 0.38f : 0f, 0.5f);
                if (near)
                {
                    foreach (var (at, half) in rotors)
                    {
                        at.localPosition = new Vector3(at.localPosition.x, 0.42f * Mathf.Sin(now * Mathf.PI * 0.5f + half), at.localPosition.z);
                    }
                }
            }
            foreach (var (at, rest, phase) in floats)
            {
                at.localPosition = rest + Vector3.up * (0.4f * Mathf.Sin(now * 0.22f + phase));
            }
            if (star != null)
            {
                float heart = owner.HeartOut;
                bool near = owner.CameraNear(star.position, 60f);
                HcDeep.Fade(starSound, near ? GaArk.Loudness * 0.8f * (1f - 0.9f * heart) : 0f, 0.5f);
                star.localScale = starRest * Mathf.Lerp(1f + 0.012f * Mathf.Sin(now * 0.9f), 0.62f, heart);
                if (disc != null)
                {
                    disc.Rotate(0f, Time.deltaTime * 3f, 0f, Space.Self);
                }
                if (starData != null)
                {
                    starData.lightDimmer = starFull * Mathf.Lerp(1f, 0.03f, heart);
                }
                if (starHalo != null)
                {
                    starHalo.forceRenderingOff = heart > 0.5f;
                }
            }
            for (int i = 0; i < shades.Count; i++)
            {
                var (at, rest, wait) = shades[i];
                wait -= Time.deltaTime;
                if (wait <= 0f)
                {
                    wait = Random.Range(5f, 16f);
                    if (!GaAngels.InView(at.position + Vector3.up * 1.2f, 1.3f))
                    {
                        // nobody has ever seen one of them move
                        at.localPosition = rest + at.localRotation * new Vector3(Random.Range(-0.35f, 0.35f), 0f, 0f);
                        at.GetComponentInChildren<Renderer>().forceRenderingOff = Random.value < 0.35f;
                    }
                }
                shades[i] = (at, rest, wait);
            }
            foreach (var use in boxUse)
            {
                use.interactable = boxes.Count > 1 && now - boxAt > BoxRest && ModConfig.GallifreyMachines.Value;
            }
        }

        /// <summary>Test: as if the lever had been pulled (1 bell, 2 gangway, 3 orrery, 4 clock, 5 brake, 7 box) or the blast slipped (6).</summary>
        public static void DebugAsk(byte what, int which)
        {
            if (what == Slip)
            {
                Tell(Slip, 0f);
            }
            else if (what == Follow)
            {
                // host: an angel near this box comes after, whatever the dice say
                GaArk.Instance.GetComponentInChildren<GaArkMachines>().StartCoroutine(nameof(HostFollow), which);
            }
            else
            {
                Ask(what, which);
            }
        }

        public string Debug() => $"levers {string.Join(" ", levers.Select(l => $"{l.Key}@{l.Value[0].use.transform.position}:{(l.Value[0].use.interactable ? "free" : "busy")}"))}; still {Still:0}; gang {(gang != null ? $"{gang.localEulerAngles.x:0} at {gang.position}" : "none")}; orrery {(sweep != null ? $"{arms[0].rest:0} gate {gate.localPosition.y - gateRest.y:0.0}" : "none")}; bobs {string.Join(" ", bobs.Select(b => $"{33f * Mathf.Sin(b.phase):0}"))}; blast {(blastBox != null ? $"{blast[0].localScale.x:0.00} at {blastBox.position}" : "none")}; boxes {string.Join(" ", boxes.Select(b => b.position.ToString()))} {(boxUse.Count > 0 && boxUse[0].interactable ? "open" : "shut")}; shades {shades.Count}, floats {floats.Count}, gears {gears.Count}, star {star != null}";
    }
}

using System.Collections.Generic;
using System.Linq;
using BowserMod.Company;
using BowserMod.World;
using GameNetcodeStuff;
using Unity.Netcode;
using UnityEngine;

namespace BowserMod.Pyre
{
    /// <summary>
    /// The three machines of the pit. The scale: whoever stands in the pan goes down towards the fire, and as long as somebody hangs there the
    /// bars of the vault are up. The sluice: a lever lets the lava out of the basin for a while, and then it comes back. The stone faces:
    /// they breathe fire one pair after the other, always in the same slow time.
    /// The host decides when, everybody runs the same clockwork.
    /// </summary>
    internal class PyMachines : MonoBehaviour
    {
        private const byte Drain = 1, Pan = 2, Bars = 3, AskDrain = 11, AskHaul = 12, AskBars = 13;
        private const float PanRadius = 1.75f, PanDeep = 2.75f, PanDown = 0.21f, PanUp = 0.44f, BarsHigh = 3.9f, BarsHeld = 4f, HaulFor = 9f;
        private const float DrainTime = 5f, FillTime = 4.5f, FillWarn = 3.5f, LavaDrop = 3.75f;
        private const float JetEvery = 7.5f, JetWarn = 1.9f, JetFor = 1.7f, JetRise = 0.35f, JetSink = 0.6f;

        private static readonly int Open = Shader.PropertyToID("_Open");
        private static PyMachines instance;

        private class Jet
        {
            public Transform box;
            public Renderer flame;
            public int phase;
            public float shown = -1f;
        }

        private class JetLight
        {
            public UnityEngine.Rendering.HighDefinition.HDAdditionalLightData light;
            public float full, shown = -1f;
            public int phase;
        }

        private PyHell pit;
        private MaterialPropertyBlock block;

        // the scale
        private Transform scale, beam, pan, weight, bars, scaleArm, vaultArm;
        private Vector3 panRest, weightRest, barsRest;
        private InteractTrigger scaleLever, vaultLever;
        private float depth, barsUp, barsUntil = -100f, haulUntil = -100f, loaded, empty, scalePull = -100f, vaultPull = -100f, heat;
        private bool sinking, moving, barsWere;
        private AudioSource chain;
        private readonly List<GrabbableObject> onPan = new List<GrabbableObject>();
        private float panItems;

        // the sluice
        private Transform basin, sluiceArm;
        private Vector3 basinRest;
        private InteractTrigger sluiceLever;
        private float drainAt = -100f, dryFor = 15f, sluicePull = -100f, hostDrain;
        private bool warned = true;

        // the faces
        private readonly List<Jet> jets = new List<Jet>();
        private readonly List<JetLight> jetLights = new List<JetLight>();
        private readonly int[] jetState = new int[3];
        private readonly Vector3[] jetAt = new Vector3[3];
        private float jetHurt, solFire;

        public static void RegisterMessages()
        {
            Net.On("PyTrapAsk", (sender, r) =>
            {
                r.ReadValueSafe(out byte what);
                if (Net.IsHost && instance != null)
                {
                    instance.HostAsk(what);
                }
            });
            Net.On("PyTrap", (sender, r) =>
            {
                r.ReadValueSafe(out byte what);
                r.ReadValueSafe(out float a);
                r.ReadValueSafe(out bool b);
                instance?.Apply(what, a, b);
            });
        }

        public void Setup(PyHell owner, Transform[] all)
        {
            instance = this;
            pit = owner;
            block = new MaterialPropertyBlock();
            scale = all.FirstOrDefault(t => t.name == "CR_Scale");
            if (scale != null)
            {
                beam = scale.Find("Beam");
                pan = scale.Find("Pan");
                weight = scale.Find("Weight");
                bars = scale.Find("Bars");
                panRest = pan.localPosition;
                weightRest = weight.localPosition;
                barsRest = bars.localPosition;
                scaleLever = Lever(all.First(t => t.name == "CR_Lever_Scale"), out scaleArm, AskHaul, "Haul the pan up : [LMB]", 0.8f);
                vaultLever = Lever(all.First(t => t.name == "CR_Lever_Vault"), out vaultArm, AskBars, "Force the bars up : [LMB]", 4f);
                var sound = new GameObject("Hl.Chain");
                sound.transform.SetParent(scale, false);
                chain = Assets.ModAudio.AddSource(sound, 4f, 32f);
                chain.clip = pit.Clip("hl_chain_loop");
                chain.loop = true;
                chain.volume = 0f;
            }
            basin = all.FirstOrDefault(t => t.name == "CR_Sluice");
            if (basin != null)
            {
                basinRest = basin.localPosition;
                sluiceLever = Lever(all.First(t => t.name == "CR_Lever_Sluice"), out sluiceArm, AskDrain, "Open the sluice : [LMB]", 0.6f);
            }
            foreach (var t in all)
            {
                if (t.name == "CR_Jet")
                {
                    int n = Phase(t);
                    jets.Add(new Jet { box = t, phase = n, flame = t.Find("Tongue").GetComponent<Renderer>() });
                    jetAt[n] = t.position;
                }
                else if (t.name == "CR_JetLight")
                {
                    var l = t.GetComponentInChildren<UnityEngine.Rendering.HighDefinition.HDAdditionalLightData>(true);
                    jetLights.Add(new JetLight { light = l, full = l.lightDimmer, phase = Phase(t) });
                }
            }
        }

        private static int Phase(Transform t)
        {
            foreach (Transform c in t)
            {
                if (c.name.StartsWith("Phase"))
                {
                    return Mathf.Clamp(c.name[5] - '0', 0, 2);
                }
            }
            return 0;
        }

        private static InteractTrigger Lever(Transform post, out Transform arm, byte ask, string tip, float hold)
        {
            arm = post.Find("Arm");
            var t = DrillFx.Trigger(post, "CR_Use", new Vector3(0f, 0.35f, 0f), new Vector3(0.8f, 1f, 0.8f), hold, p => Net.ToHost("PyTrapAsk", w => w.WriteValueSafe(ask)));
            t.hoverTip = tip;
            t.disabledHoverTip = "[It will not move yet]";
            t.interactable = true;
            return t;
        }

        private void OnDestroy()
        {
            if (instance == this)
            {
                instance = null;
            }
        }

        // ------------------------------------------------------------------ host

        private void HostAsk(byte what)
        {
            if (what == AskDrain && basin != null && Time.time > hostDrain)
            {
                float dry = Mathf.Clamp(ModConfig.PyreSluiceSeconds.Value, 8f, 45f);
                hostDrain = Time.time + DrainTime + dry + FillTime + 1f;
                Tell(Drain, dry, false);
            }
            else if (what == AskHaul && scale != null)
            {
                haulUntil = Time.time + HaulFor;
                Tell(Pan, depth, false);
            }
            else if (what == AskBars && scale != null)
            {
                Tell(Bars, BarsHeld, false);
            }
        }

        private static void Tell(byte what, float a, bool b) => Net.ToAll("PyTrap", w =>
        {
            w.WriteValueSafe(what);
            w.WriteValueSafe(a);
            w.WriteValueSafe(b);
        });

        /// <summary>Somebody in the pan? A jump does not count as getting off.</summary>
        private void HostWatch()
        {
            bool someone = StartOfRound.Instance.allPlayerScripts.Any(p => p.isPlayerControlled && !p.isPlayerDead && p.isInsideFactory && InPan(p.transform.position, 2f));
            loaded = someone ? loaded + Time.deltaTime : 0f;
            empty = someone ? 0f : empty + Time.deltaTime;
            bool want = Time.time > haulUntil && (sinking ? empty < 0.7f : loaded > 0.15f);
            if (want != sinking)
            {
                Tell(Pan, depth, want);
            }
        }

        // ------------------------------------------------------------------ everybody

        private void Apply(byte what, float a, bool b)
        {
            switch (what)
            {
                case Drain when basin != null:
                    drainAt = sluicePull = Time.time;
                    dryFor = a;
                    warned = false;
                    pit.PlayAt("hl_lever", sluiceArm.position, 3f, 30f, 0.9f);
                    pit.PlayAt("hl_drain", basin.parent.position, 7f, 45f, 1f);
                    RoundManager.Instance.PlayAudibleNoise(basin.parent.position, 18f, 0.6f, 0, false, 14631);
                    Plugin.Log.LogInfo($"Pyre interior: the sluice was opened, dry for {a:0} s.");
                    break;
                case Pan when scale != null:
                    if (!b && Time.time - scalePull > 2f && sinking && InPan(PlayerOnPan(), 2f))
                    {
                        // still loaded: it was the lever
                        scalePull = Time.time;
                        pit.PlayAt("hl_lever", scaleArm.position, 3f, 30f, 0.9f);
                    }
                    if (Mathf.Abs(depth - a) > 0.3f)
                    {
                        depth = a;
                    }
                    sinking = b;
                    Plugin.Log.LogInfo($"Pyre interior: the pan goes {(b ? "down" : "up")} from {a:0.00}.");
                    break;
                case Bars when scale != null:
                    barsUntil = Time.time + a;
                    vaultPull = Time.time;
                    pit.PlayAt("hl_lever", vaultArm.position, 3f, 30f, 0.9f);
                    RoundManager.Instance.PlayAudibleNoise(vaultArm.position, 24f, 0.8f, 0, false, 14632);
                    break;
            }
        }

        private Vector3 PlayerOnPan()
        {
            var p = StartOfRound.Instance.allPlayerScripts.FirstOrDefault(x => x.isPlayerControlled && !x.isPlayerDead && InPan(x.transform.position, 2f));
            return p != null ? p.transform.position : Vector3.one * -9999f;
        }

        private bool InPan(Vector3 at, float up)
        {
            var v = at - pan.position;
            return v.y > -0.7f && v.y < up && new Vector2(v.x, v.z).sqrMagnitude < PanRadius * PanRadius;
        }

        private void Update()
        {
            if (Net.IsHost && scale != null)
            {
                HostWatch();
            }
            if (scale != null)
            {
                UpdateScale();
            }
            if (basin != null)
            {
                UpdateSluice();
            }
            if (jets.Count > 0)
            {
                UpdateJets();
            }
        }

        private static float Arm(float since, float back) => Mathf.Lerp(-35f, 38f, Mathf.Clamp01(since / 0.28f) * (1f - Mathf.SmoothStep(0f, 1f, (since - back) / 1.8f)));

        // ------------------------------------------------------------------ the scale

        private void UpdateScale()
        {
            float was = depth, dt = Time.deltaTime;
            depth = Mathf.MoveTowards(depth, sinking ? PanDeep : 0f, dt * (sinking ? PanDown : PanUp));
            bool now = Mathf.Abs(depth - was) > 0.00001f;
            if (now || !moving)
            {
                float d = depth;
                pan.localPosition = panRest + Vector3.down * d;
                weight.localPosition = weightRest + Vector3.up * d;
                beam.localRotation = Quaternion.Euler(0f, 0f, Mathf.Asin(Mathf.Clamp(d / 4.6f, -1f, 1f)) * Mathf.Rad2Deg * 0.45f);
            }
            moving = true;
            CarryItems(depth - was);
            Halcyon.HcDeep.Fade(chain, now ? PyHell.Loudness * 0.7f : 0f, 2.5f);

            float want = Mathf.Max(Mathf.SmoothStep(0f, 1f, (depth - 0.2f) / 0.8f), Time.time < barsUntil ? 1f : 0f);
            barsUp = Mathf.MoveTowards(barsUp, want, dt * (want > barsUp ? 1.1f : 0.8f));
            bars.localPosition = barsRest + Vector3.up * (BarsHigh * barsUp);
            bool open = barsUp > 0.5f;
            if (open != barsWere)
            {
                barsWere = open;
                pit.PlayAt(open ? "hl_bars_up" : "hl_bars_down", bars.TransformPoint(new Vector3(6f, 2f, 0f)), 5f, 45f, 0.9f);
            }
            scaleArm.localRotation = Quaternion.Euler(Arm(Time.time - scalePull, HaulFor - 2f), 0f, 0f);
            vaultArm.localRotation = Quaternion.Euler(Arm(Time.time - vaultPull, BarsHeld), 0f, 0f);
            scaleLever.interactable = depth > 0.6f && sinking;
            vaultLever.interactable = barsUp < 0.2f;

            // right over the fire
            var p = PlayerWarp.Local;
            heat -= dt;
            if (heat <= 0f && depth > PanDeep - 0.35f && p != null && !p.isPlayerDead && p.isInsideFactory && InPan(p.transform.position, 1.2f))
            {
                heat = 1f;
                p.DamagePlayer(Mathf.Clamp(ModConfig.PyreBurnDamage.Value, 0, 100), true, true, CauseOfDeath.Burning);
            }
        }

        /// <summary>What lies in the pan goes with it.</summary>
        private void CarryItems(float down)
        {
            panItems -= Time.deltaTime;
            if (panItems <= 0f)
            {
                panItems = 0.5f;
                onPan.Clear();
                onPan.AddRange(FindObjectsOfType<GrabbableObject>().Where(g => InPan(g.transform.position, 0.8f)));
            }
            if (Mathf.Abs(down) < 0.00001f)
            {
                return;
            }
            foreach (var g in onPan)
            {
                if (g != null && !g.isHeld && !g.isHeldByEnemy && g.parentObject == null)
                {
                    g.targetFloorPosition += Vector3.down * down;
                    g.startFallingPosition += Vector3.down * down;
                    g.transform.position += Vector3.down * down;
                }
            }
        }

        // ------------------------------------------------------------------ the sluice

        private void UpdateSluice()
        {
            float t = Time.time - drainAt - 0.6f, back = DrainTime + dryFor;
            bool busy = t < back + FillTime + 0.5f;
            sluiceLever.interactable = !busy;
            sluiceArm.localRotation = Quaternion.Euler(Arm(Time.time - sluicePull, back), 0f, 0f);
            if (!busy)
            {
                basin.localPosition = basinRest;
                return;
            }
            float down = Mathf.SmoothStep(0f, 1f, t / DrainTime) * (1f - Mathf.SmoothStep(0f, 1f, (t - back) / FillTime));
            basin.localPosition = basinRest + Vector3.down * (LavaDrop * down);
            if (!warned && t > back - FillWarn)
            {
                warned = true;
                pit.PlayAt("hl_flood", basin.parent.position, 7f, 45f, 1f);
                var p = PlayerWarp.Local;
                if (p != null && !p.isPlayerDead && (p.transform.position - basin.parent.position).sqrMagnitude < 12f * 12f)
                {
                    HUDManager.Instance.ShakeCamera(ScreenShakeType.Small);
                }
            }
        }

        // ------------------------------------------------------------------ the stone faces

        /// <summary>The same moment for everybody: the network's clock.</summary>
        private static float Clock()
        {
            var net = NetworkManager.Singleton;
            double t = net != null && net.IsListening ? net.ServerTime.Time : Time.timeAsDouble;
            return (float)(t % 3600.0);
        }

        /// <summary>0 before it comes, 1 while the fire is out. Glow: what one sees in the mouth beforehand.</summary>
        private static float Fire(float clock, int phase, out float glow, out int state)
        {
            float t = Mathf.Repeat(clock - phase * JetEvery / 3f, JetEvery);
            glow = t < JetWarn ? Mathf.SmoothStep(0f, 1f, t / JetWarn) : 1f - Mathf.SmoothStep(0f, 1f, (t - JetWarn - JetFor) / 1.2f);
            state = t < JetWarn ? 1 : t < JetWarn + JetFor ? 2 : 0;
            return Mathf.SmoothStep(0f, 1f, (t - JetWarn) / JetRise) * (1f - Mathf.SmoothStep(0f, 1f, (t - JetWarn - JetFor) / JetSink));
        }

        private void UpdateJets()
        {
            float clock = Clock();
            bool near = pit.CameraNear(jetAt[1], 45f);
            for (int n = 0; n < 3; n++)
            {
                float open = Fire(clock, n, out float glow, out int state);
                if (state != jetState[n])
                {
                    jetState[n] = state;
                    if (near && state > 0)
                    {
                        pit.PlayAt(state == 1 ? "hl_inhale" : "hl_jet", jetAt[n], 3f, 34f, state == 1 ? 0.5f : 0.85f);
                    }
                    if (state == 2 && Net.IsHost)
                    {
                        BurnMonsters(n);
                    }
                }
                foreach (var j in jets)
                {
                    if (j.phase == n && Mathf.Abs(j.shown - open) > 0.004f)
                    {
                        j.shown = open;
                        j.flame.forceRenderingOff = open < 0.01f;
                        block.SetFloat(Open, open);
                        j.flame.SetPropertyBlock(block);
                    }
                }
                foreach (var l in jetLights)
                {
                    float v = Mathf.Max(open, glow * 0.16f);
                    if (l.phase == n && Mathf.Abs(l.shown - v) > 0.004f)
                    {
                        l.shown = v;
                        l.light.lightDimmer = l.full * v;
                    }
                }
            }
            solFire -= Time.deltaTime;
            if (solFire <= 0f && Net.IsHost)
            {
                // for as long as the fire is out, not only as it comes: it may also walk into it
                solFire = 0.2f;
                PySol.Instance?.HostFire(at => jets.Any(j => j.shown > 0.6f && InJet(j, at)));
            }
            jetHurt -= Time.deltaTime;
            var p = PlayerWarp.Local;
            if (jetHurt > 0f || p == null || p.isPlayerDead || !p.isInsideFactory || !near)
            {
                return;
            }
            foreach (var j in jets)
            {
                if (j.shown > 0.6f && InJet(j, p.transform.position + Vector3.up * (p.isCrouching ? 0.6f : 1.1f)))
                {
                    jetHurt = 0.5f;
                    pit.PlayAt("hl_burn", p.transform.position, 3f, 26f, 0.7f);
                    p.DamagePlayer(Mathf.Clamp(ModConfig.PyreJetDamage.Value, 0, 100), true, true, CauseOfDeath.Burning, 0, false, j.box.forward * 4f);
                    return;
                }
            }
        }

        private static bool InJet(Jet j, Vector3 at)
        {
            var v = j.box.InverseTransformPoint(at);
            return Mathf.Abs(v.x) < 0.55f && Mathf.Abs(v.y) < 0.85f && v.z > -0.2f && v.z < 0.92f;
        }

        private void BurnMonsters(int phase)
        {
            foreach (var e in RoundManager.Instance.SpawnedEnemies.ToList())
            {
                if (e != null && !e.isEnemyDead && e.enemyType.canDie && jets.Any(j => j.phase == phase && InJet(j, e.transform.position + Vector3.up)))
                {
                    e.HitEnemyOnLocalClient(1);
                }
            }
        }

        public string Debug() => $"scale {(scale != null ? $"depth {depth:0.00} {(sinking ? "down" : "up")} bars {barsUp:0.00} pan {pan.position} weight {weight.position} lever {scaleArm.position} vault {vaultArm.position} items {onPan.Count}" : "none")}; sluice {(basin != null ? $"{Time.time - drainAt:0.0}s ago, y {basin.localPosition.y - basinRest.y:0.00}, at {basin.parent.position} lever {sluiceArm.position}" : "none")}; faces {(jets.Count > 0 ? $"{jets.Count}, clock {Clock():0.0}, states {string.Join("", jetState)}, open {string.Join("/", jets.Where((j, i) => i % 2 == 0).Select(j => j.shown.ToString("0.0")))}, at {jetAt[0]} {jetAt[1]} {jetAt[2]}" : "none")}";
    }
}

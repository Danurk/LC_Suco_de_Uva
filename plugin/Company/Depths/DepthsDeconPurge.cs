using System.Collections.Generic;
using BowserMod.World;
using GameNetcodeStuff;
using UnityEngine;
using Random = System.Random;

namespace BowserMod.Company
{
    /// <summary>
    /// Decon Hall, padrão novo (sala-modelo): modelos 3D prontos no lugar dos props de caixa e uma armadilha de verdade,
    /// o CICLO DE DESCONTAMINAÇÃO:
    ///   - alavanca "DECON CYCLE" no setor limpo (do lado de FORA da área selada): quem está seguro sela quem está dentro;
    ///   - o scanner de contaminação dispara sozinho às vezes quando alguém passa por ele segurando sucata;
    ///   - 3 s de aviso (sirene, giroflex âmbar) -> as duas eclusas fecham (portas de vidro de correr, com colisão) ->
    ///     12 s de neutralizador tóxico (chuveiros jorrando, névoa verde) que machuca quem ficou dentro ->
    ///     4 s de exaustão -> portas abrem;
    ///   - lá dentro, ao lado de cada eclusa, o botão vermelho EMERGENCY RELEASE (segurar) corta o gás e abre antes.
    /// O host manda no tempo (estado sincronizado); cada cliente faz os efeitos e o dano no próprio jogador.
    /// </summary>
    internal partial class DepthsManager
    {
        private const float PurgeWarn = 3f, PurgeGas = 12f, PurgeVent = 4f, PurgeCooldown = 45f;
        private const int PurgeDamage = 9;

        private void BuildDeconPurge(FacilityKit k, DepthsNode n, int back, float P, float L, float vb, float vf, float height,
            float[] showerUs, float scanU, float span, int seed)
        {
            var along = AlongU(back);
            var inn = DirVec(back);
            var ink = new Color(0.12f, 0.2f, 0.24f);

            // --- portas de vidro de correr nas duas eclusas (abertura v -1.7..1.7)
            var doors = new List<DeconDoor>();
            foreach (float u in new[] { P, -P })
            {
                foreach (float s in new[] { -1f, 1f })
                {
                    var leaf = k.Part("DeconLeaf", S(back, u, 0f, s * 0.86f) + along * 0.2f);
                    Vector3 C(float a, float y, float b) => inn * a + Vector3.up * y + along * b;
                    void LBox(Material m, Vector3 p0, Vector3 p1) => leaf.Box(m, Vector3.Min(p0, p1), Vector3.Max(p0, p1));
                    // moldura de aço, vidro, faixa de perigo embaixo, puxador
                    LBox(steel, C(-0.86f, 0f, -0.05f), C(0.86f, 0.12f, 0.05f));
                    LBox(steel, C(-0.86f, 3.48f, -0.05f), C(0.86f, 3.6f, 0.05f));
                    LBox(steel, C(-0.86f, 0f, -0.05f), C(-0.78f, 3.6f, 0.05f));
                    LBox(steel, C(0.78f, 0f, -0.05f), C(0.86f, 3.6f, 0.05f));
                    LBox(floorYellow, C(-0.78f, 0.12f, -0.045f), C(0.78f, 0.35f, 0.045f));
                    leaf.Quad(glassStreak, C(0f, 1.9f, 0.012f), along, 1.56f, 3.1f);
                    leaf.Quad(glassStreak, C(0f, 1.9f, -0.012f), -along, 1.56f, 3.1f);
                    LBox(steel, C(-s * 0.7f, 1.2f, -0.09f), C(-s * 0.66f, 1.7f, 0.09f));
                    var lc = leaf.Collider(Vector3.Min(C(-0.86f, 0f, -0.06f), C(0.86f, 3.6f, 0.06f)), Vector3.Max(C(-0.86f, 0f, -0.06f), C(0.86f, 3.6f, 0.06f)));
                    leaf.Flush("DeconLeaf");
                    var dd = leaf.Root.gameObject.AddComponent<DeconDoor>();
                    dd.Init(inn * (s * 1.78f), lc);
                    doors.Add(dd);
                }
                // trilho em cima da abertura
                var ta = S(back, u - 0.08f, 3.6f, -2.7f) + along * 0.2f;
                var tb = S(back, u + 0.08f, 3.75f, 2.7f) + along * 0.2f;
                k.Box(steel, Vector3.Min(ta, tb), Vector3.Max(ta, tb));
            }

            // --- giroflex âmbar em cima de cada eclusa (gira devagar; nada pisca)
            var beacons = new List<GameObject>();
            foreach (float u in new[] { P, -P })
            {
                var top = S(back, u, 3.95f, 0f) + along * (u > 0 ? -0.3f : 0.3f);
                k.Cylinder(steel, top, top - Vector3.up * 0.12f, 0.16f, 12, caps: true);
                var bk = k.Part("Beacon", top - Vector3.up * 0.12f);
                bk.Cylinder(kit.Glow("BeaconAmber", new Color(1.6f, 0.75f, 0.1f)), Vector3.zero, -Vector3.up * 0.22f, 0.13f, 12, caps: true);
                bk.Spot(-Vector3.up * 0.11f, (inn + Vector3.down * 0.35f).normalized, new Color(1f, 0.55f, 0.12f), 900f, 14f, 55f, false);
                bk.Flush("Beacon");
                bk.Root.gameObject.AddComponent<SlowSpin>().DegreesPerSecond = 70f;
                bk.Root.gameObject.SetActive(false);
                beacons.Add(bk.Root.gameObject);
            }

            // --- névoa do neutralizador (a área selada inteira) e o jato dos três chuveiros
            var zoneCenter = S(back, 0f, 1.4f, (vb - vf) / 2f);
            var gas = DeconGas(k, zoneCenter, inn, new Vector3(2f * P - 0.4f, 2.6f, vb + vf - 0.4f));
            var sprays = new List<ParticleSystem>();
            foreach (float u in showerUs)
            {
                sprays.Add(DeconSpray(k, S(back, u, 2.86f, vb - 0.75f)));
            }

            // --- sons
            var hornSrc = DrillFx.Source(k.Root, k.Root.TransformPoint(S(back, 0f, 4f, 0f)), 40f, false);
            var hissSrc = DrillFx.Source(k.Root, k.Root.TransformPoint(zoneCenter), 30f, true);
            var doorSrcA = DrillFx.Source(k.Root, k.Root.TransformPoint(S(back, P, 2f, 0f)), 25f, false);
            var doorSrcB = DrillFx.Source(k.Root, k.Root.TransformPoint(S(back, -P, 2f, 0f)), 25f, false);
            var horn = HUDManager.Instance != null ? HUDManager.Instance.shipAlarmHornSFX : null;
            var hiss = DrillFx.FirstClip("PipeBurstBlowingSteam", "ShipDoorOpenPressurize");
            var slam = DrillFx.FirstClip("HangarDoorShut", "MetalDoorShut1", "SteelDoorClose1New");
            var slide = DrillFx.FirstClip("ShipDoorOpenPressurize", "VentOpen1", "DoorUnlock");
            var lever = DrillFx.FirstClip("BreakerLever1", "StartGameLever");

            // --- área de dano (quadro da sala) e o cérebro (host: tempo; todos: efeitos + dano local)
            var brain = k.Root.gameObject.AddComponent<DeconPurgeBrain>();
            brain.Room = k.Root;
            // as folhas fecham em u = ±P + 0.2 (lado +u das eclusas): a área selada é exatamente entre elas
            brain.ZoneMin = Vector3.Min(S(back, -P + 0.25f, -1f, -vf), S(back, P + 0.15f, 5f, vb));
            brain.ZoneMax = Vector3.Max(S(back, -P + 0.25f, -1f, -vf), S(back, P + 0.15f, 5f, vb));
            brain.ScanMin = Vector3.Min(S(back, scanU - 0.35f, -1f, -span), S(back, scanU + 0.35f, 4f, span));
            brain.ScanMax = Vector3.Max(S(back, scanU - 0.35f, -1f, -span), S(back, scanU + 0.35f, 4f, span));
            brain.Manager = this;
            int state = SyncedState(0, (v, who) =>
            {
                brain.OnState(v);
                Plugin.Log.LogInfo($"Company depths: decon cycle state {v} ({doors.Count} airlock doors, gas particles {gas.particleCount}).");
                bool sealedNow = v == 2 || v == 3;
                foreach (var d in doors)
                {
                    d.Closed = sealedNow;
                }
                foreach (var b in beacons)
                {
                    b.SetActive(v != 0);
                }
                var em = gas.emission;
                em.enabled = v == 2;
                foreach (var sp in sprays)
                {
                    var e2 = sp.emission;
                    e2.enabled = v == 2;
                }
                DrillFx.Loop(hissSrc, hiss, v == 2 ? 0.7f : 0f, 0.85f);
                if (v == 1)
                {
                    PlayAt(doorSrcB, lever, 0.8f);
                }
                if (v == 2)
                {
                    PlayAt(doorSrcA, slam, 1f);
                    PlayAt(doorSrcB, slam, 1f);
                }
                if (v == 0)
                {
                    PlayAt(doorSrcA, slide, 0.8f);
                    PlayAt(doorSrcB, slide, 0.8f);
                }
                brain.Horn(hornSrc, horn, v == 1 || v == 2);
            });
            brain.StateIndex = state;

            // --- alavanca no setor limpo (parede da frente, logo depois da eclusa 2): fora da área selada.
            // Caixa de força na parede e a alavanca presa na lateral dela, do lado da eclusa (nada solto no ar).
            float lu = -P - 1.15f;
            var boxAt = S(back, lu, 1.2f, -vf + 0.02f);
            var box = Model(k, "power_box_01", boxAt, inn, Anchor.Wall, Prop, claim: false);
            float boxHalf = 0.3f;
            if (box == null)
            {
                WBox(k, steel, back, lu - 0.3f, 0.9f, -vf, lu + 0.3f, 1.6f, -vf + 0.3f);
            }
            else
            {
                var rs = box.GetComponentsInChildren<Renderer>();
                if (rs.Length > 0)
                {
                    var bb = rs[0].bounds;
                    foreach (var r in rs)
                    {
                        bb.Encapsulate(r.bounds);
                    }
                    var ext = k.Root.InverseTransformVector(bb.extents);
                    ext = new Vector3(Mathf.Abs(ext.x), Mathf.Abs(ext.y), Mathf.Abs(ext.z));
                    boxHalf = Mathf.Clamp(Mathf.Abs(Vector3.Dot(ext, new Vector3(Mathf.Abs(along.x), Mathf.Abs(along.y), Mathf.Abs(along.z)))), 0.15f, 0.5f);
                }
            }
            // lado da eclusa (+u); se não couber antes do vidro (u = -P - 0.16), vai para o outro lado
            float lev = lu + boxHalf + 0.16f;
            if (lev > -P - 0.32f)
            {
                lev = lu - boxHalf - 0.16f;
            }
            float uMin = Mathf.Min(lu - boxHalf, lev) - 0.35f, uMax = Mathf.Max(lu + boxHalf, lev) + 0.25f;
            // ninguém põe nada na frente da alavanca nem dos botões de emergência
            Claim(S(back, uMin, 0f, -vf), S(back, uMax, 0f, -vf + 1.4f));
            Claim(S(back, P - 1.3f, 0f, -vf), S(back, P - 0.5f, 0f, -vf + 1.2f));
            Claim(S(back, -P + 0.5f, 0f, -vf), S(back, -P + 1.3f, 0f, -vf + 1.2f));
            // espelho de aço na parede + mancal (o eixo sai da parede) + conduíte até a caixa
            WBox(k, steel, back, lev - 0.09f, 0.92f, -vf, lev + 0.09f, 1.5f, -vf + 0.04f);
            WBox(k, black, back, lev - 0.06f, 1.14f, -vf + 0.04f, lev + 0.06f, 1.26f, -vf + 0.16f);
            WBox(k, steel, back, Mathf.Min(lev, lu) + 0.05f, 1.46f, -vf + 0.01f, Mathf.Max(lev, lu) - 0.05f, 1.5f, -vf + 0.05f);
            var leverBase = S(back, lev, 1.2f, -vf + 0.16f);
            var leverPart = k.Part("PurgeLever", leverBase);
            leverPart.Beam(redBody, Vector3.zero, Vector3.up * 0.42f + inn * 0.06f, 0.03f);
            leverPart.Cylinder(black, Vector3.up * 0.42f + inn * 0.06f - along * 0.07f, Vector3.up * 0.42f + inn * 0.06f + along * 0.07f, 0.035f, 10, caps: true);
            leverPart.Flush("PurgeLever");
            brain.Lever = leverPart.Root;
            // eixo escolhido para a alavanca descer PARA FORA da parede (na direção de quem puxa), nunca para dentro
            brain.LeverAxis = Vector3.Cross(Vector3.up, inn).normalized;
            k.Label("DECON CYCLE", S(back, lu, 2.25f, -vf + 0.03f), inn, 0.9f, new Color(0.8f, 0.2f, 0.1f), seed + 40, wear: 0.05f);
            k.Label("MANUAL START", S(back, lu, 2.05f, -vf + 0.03f), inn, 0.75f, ink, seed + 41, wear: 0.05f);
            int leverIdx = Interactive(k, "DeconCycle", leverBase + inn * 0.25f + Vector3.up * 0.25f, V(0.7f, 0.9f, 0.7f), 0.4f, 0,
                (v, who) =>
                {
                    if (StateValue(state) == 0 && brain.CooledDown)
                    {
                        HostSet(state, 1, who);
                    }
                    return null;
                },
                (v, who) => { },
                v => "Start decontamination cycle : [E]");
            brain.LeverTrigger = propStates[leverIdx].Trigger;

            // --- botões de emergência lá dentro, junto de cada eclusa (parede da frente)
            foreach (float bu in new[] { P - 0.9f, -P + 0.9f })
            {
                var plate = S(back, bu, 1.35f, -vf + 0.02f);
                WBox(k, floorYellow, back, bu - 0.22f, 1.05f, -vf, bu + 0.22f, 1.65f, -vf + 0.1f);
                var btn = plate + inn * 0.1f;
                k.Cylinder(black, btn, btn + inn * 0.04f, 0.09f, 14, caps: true);
                k.Cylinder(kit.Glow("ReleaseRed", new Color(1.2f, 0.1f, 0.06f)), btn + inn * 0.04f, btn + inn * 0.1f, 0.075f, 14, caps: true);
                k.Label("EMERGENCY", S(back, bu, 1.95f, -vf + 0.03f), inn, 0.6f, new Color(0.8f, 0.15f, 0.08f), seed + 42 + (bu > 0 ? 0 : 1), wear: 0.05f);
                k.Label("RELEASE", S(back, bu, 1.8f, -vf + 0.03f), inn, 0.5f, ink, seed + 44 + (bu > 0 ? 0 : 1), wear: 0.05f);
                int relIdx = Interactive(k, "DeconRelease", btn + inn * 0.3f, V(0.6f, 0.7f, 0.6f), 1.2f, 0,
                    (v, who) =>
                    {
                        if (StateValue(state) == 2)
                        {
                            brain.HostReleased = true;
                            HostSet(state, 3, who);
                        }
                        return null;
                    },
                    (v, who) => { },
                    v => "Emergency release : [Hold E]");
                brain.ReleaseTriggers.Add(propStates[relIdx].Trigger);
            }

            // --- o scanner: um estado só para receber "passou com sucata" (o host sorteia)
            brain.ScanIndex = SyncedState(0, (v, who) => { }, (v, who) =>
            {
                if (StateValue(state) == 0 && brain.CooledDown && UnityEngine.Random.value < 0.35f)
                {
                    brain.ScanFlagged = true;
                    HostSet(state, 1, who);
                }
                return null;
            });
            ScanNode.Create(k.Root, S(back, lu, 1.5f, -vf + 0.5f), "Decon cycle lever", "Seals both airlocks", ScanNode.Info, 1, 10);
        }

        /// <summary>Névoa verde-amarelada que enche a área selada (só emite no estado 2; o que já saiu se dissipa).</summary>
        private ParticleSystem DeconGas(FacilityKit k, Vector3 center, Vector3 inward, Vector3 size)
        {
            var go = new GameObject("DeconGas");
            go.transform.SetParent(k.Root, false);
            go.transform.localPosition = center;
            go.transform.localRotation = Quaternion.LookRotation(inward);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true;
            main.duration = 5f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(3.5f, 6f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.05f, 0.35f);
            main.startSize = new ParticleSystem.MinMaxCurve(2.2f, 4.2f);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.62f, 0.8f, 0.32f, 0.33f), new Color(0.78f, 0.85f, 0.42f, 0.22f));
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.maxParticles = 420;
            main.playOnAwake = true;
            var em = ps.emission;
            em.rateOverTime = 70f;
            em.enabled = false;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            // x da caixa = ao longo do hall (u), z = de parede a parede
            shape.scale = new Vector3(size.x, size.y, size.z);
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.25f), new GradientAlphaKey(0.8f, 0.7f), new GradientAlphaKey(0f, 1f) });
            col.color = grad;
            var rend = go.GetComponent<ParticleSystemRenderer>();
            rend.sharedMaterial = DrillFx.TintedSmoke("BowserMod.DeconGas", new Color(0.66f, 0.82f, 0.36f, 0.3f));
            rend.renderMode = ParticleSystemRenderMode.Billboard;
            ps.Play();
            return ps;
        }

        /// <summary>Jato do chuveiro (gotas esticadas caindo do bocal).</summary>
        private ParticleSystem DeconSpray(FacilityKit k, Vector3 head)
        {
            var go = new GameObject("DeconSpray");
            go.transform.SetParent(k.Root, false);
            go.transform.localPosition = head;
            go.transform.localRotation = Quaternion.LookRotation(Vector3.down);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true;
            main.startLifetime = 0.55f;
            main.startSpeed = new ParticleSystem.MinMaxCurve(4.5f, 5.5f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.03f, 0.06f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.75f, 0.95f, 0.55f, 0.75f));
            main.gravityModifier = 0.4f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 600;
            var em = ps.emission;
            em.rateOverTime = 700f;
            em.enabled = false;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 14f;
            shape.radius = 0.14f;
            var coll = ps.collision;
            coll.enabled = false;
            var rend = go.GetComponent<ParticleSystemRenderer>();
            rend.sharedMaterial = DrillFx.TintedSmoke("BowserMod.DeconSpray", new Color(0.78f, 0.95f, 0.6f, 0.55f));
            rend.renderMode = ParticleSystemRenderMode.Stretch;
            rend.lengthScale = 6f;
            ps.Play();
            return ps;
        }
    }

    /// <summary>Folha da porta de vidro: corre entre aberta (deslocada) e fechada. Colisor desligado quando aberta.</summary>
    internal class DeconDoor : MonoBehaviour
    {
        public bool Closed;
        private Vector3 closedPos, openPos;
        private Collider col;

        public void Init(Vector3 openOffset, Collider c)
        {
            closedPos = transform.localPosition;
            openPos = closedPos + openOffset;
            transform.localPosition = openPos;
            col = c;
        }

        private void Update()
        {
            var target = Closed ? closedPos : openPos;
            transform.localPosition = Vector3.MoveTowards(transform.localPosition, target, (Closed ? 2.6f : 1.4f) * Time.deltaTime);
            if (col != null)
            {
                // a colisão liga assim que a porta começa a fechar (empurra quem está no vão: dá para sair pelo lado)
                col.enabled = Closed || (transform.localPosition - openPos).sqrMagnitude > 0.01f;
            }
        }
    }

    /// <summary>Gira em torno do eixo vertical local, devagar.</summary>
    internal class SlowSpin : MonoBehaviour
    {
        public float DegreesPerSecond = 60f;

        private void Update()
        {
            transform.Rotate(0f, DegreesPerSecond * Time.deltaTime, 0f, Space.Self);
        }
    }

    /// <summary>
    /// Cérebro do ciclo: no host conta o tempo dos estados (1 aviso, 2 gás, 3 exaustão, 0 livre); em todo cliente
    /// faz o dano no jogador local dentro da área selada durante o gás, os avisos na tela e o pedido do scanner.
    /// </summary>
    internal class DeconPurgeBrain : MonoBehaviour
    {
        public DepthsManager Manager;
        public Transform Room, Lever;
        public Vector3 LeverAxis;
        public Vector3 ZoneMin, ZoneMax, ScanMin, ScanMax;
        public int StateIndex, ScanIndex = -1;
        public bool HostReleased, ScanFlagged;
        public InteractTrigger LeverTrigger;
        public readonly List<InteractTrigger> ReleaseTriggers = new List<InteractTrigger>();
        private float nextTips;

        private int state;
        private float stateTime, nextHurt, lastEnd = -999f, nextScanSend, leverAngle;
        private bool warnedLocal, inScanner;

        public bool CooledDown => Time.time - lastEnd > 45f;

        public void OnState(int v)
        {
            if (v == 0 && state != 0)
            {
                lastEnd = Time.time;
            }
            state = v;
            stateTime = 0f;
            warnedLocal = false;
            var p = PlayerWarp.Local;
            if (p == null || p.isPlayerDead)
            {
                return;
            }
            bool inside = Inside(p.transform.position, ZoneMin, ZoneMax);
            if (v == 1)
            {
                if (ScanFlagged)
                {
                    World.Hints.Tip("CONTAMINATION DETECTED", "Decontamination cycle starting. Airlocks sealing.", isWarning: true);
                }
                else if (inside)
                {
                    World.Hints.Tip("DECONTAMINATION CYCLE", "Airlocks sealing in 3 seconds.", isWarning: true);
                }
            }
            if (v == 0)
            {
                ScanFlagged = false;
                HostReleased = false;
            }
        }

        private AudioSource hornSrc;
        private AudioClip horn;
        private bool hornOn;
        private float nextHorn;

        public void Horn(AudioSource src, AudioClip clip, bool on)
        {
            hornSrc = src;
            horn = clip;
            hornOn = on;
            nextHorn = 0f;
        }

        private void UpdateTips()
        {
            if (LeverTrigger != null)
            {
                bool ready = state == 0 && CooledDown;
                LeverTrigger.interactable = ready;
                LeverTrigger.hoverTip = "Start decontamination cycle : [E]";
                LeverTrigger.disabledHoverTip = state != 0
                    ? "Decontamination cycle running"
                    : $"Cycle recharging ({Mathf.CeilToInt(45f - (Time.time - lastEnd))} s)";
            }
            foreach (var t in ReleaseTriggers)
            {
                if (t == null)
                {
                    continue;
                }
                t.interactable = state == 2;
                t.hoverTip = "Emergency release : [Hold E]";
                t.disabledHoverTip = state == 0 ? "Emergency release (no cycle running)"
                    : state == 1 ? "Emergency release (works once the gas starts)" : "Venting... airlocks opening";
            }
        }

        private static bool Inside(Vector3 world, Vector3 min, Vector3 max, Transform room)
        {
            var l = room.InverseTransformPoint(world);
            return l.x > min.x && l.x < max.x && l.y > min.y && l.y < max.y && l.z > min.z && l.z < max.z;
        }

        private bool Inside(Vector3 world, Vector3 min, Vector3 max) => Room != null && Inside(world, min, max, Room);

        private void Update()
        {
            stateTime += Time.deltaTime;
            // alavanca: desce quando o ciclo está rodando
            if (Lever != null)
            {
                float want = state != 0 ? 105f : 0f;
                leverAngle = Mathf.MoveTowards(leverAngle, want, 240f * Time.deltaTime);
                Lever.localRotation = Quaternion.AngleAxis(leverAngle, LeverAxis);
            }
            // dicas da mira: dizem o estado (rodando / esfriando / sem ciclo) em vez de aceitar [E] e não fazer nada
            if (Time.time > nextTips)
            {
                nextTips = Time.time + 0.25f;
                UpdateTips();
            }
            if (hornOn && hornSrc != null && horn != null && Time.time > nextHorn)
            {
                nextHorn = Time.time + 1.6f;
                hornSrc.pitch = 1.15f;
                hornSrc.PlayOneShot(horn, 0.55f);
            }

            // host: tempo dos estados
            if (Net.IsHost && Manager != null)
            {
                if (state == 1 && stateTime > 3f)
                {
                    Manager.HostSetState(StateIndex, 2);
                }
                else if (state == 2 && stateTime > 12f)
                {
                    Manager.HostSetState(StateIndex, 3);
                }
                else if (state == 3 && stateTime > 4f)
                {
                    Manager.HostSetState(StateIndex, 0);
                }
            }

            var p = PlayerWarp.Local;
            if (p == null || p.isPlayerDead)
            {
                return;
            }
            bool inside = Inside(p.transform.position, ZoneMin, ZoneMax);
            // dano do neutralizador
            if (state == 2 && inside && Time.time > nextHurt)
            {
                nextHurt = Time.time + 1f;
                p.DamagePlayer(9, causeOfDeath: CauseOfDeath.Suffocation);
                p.drunkness = Mathf.Min(0.6f, p.drunkness + 0.12f);
                if (!warnedLocal)
                {
                    warnedLocal = true;
                    World.Hints.Tip("TOXIC NEUTRALIZER", "Get out, or hold the EMERGENCY RELEASE button by the airlock.", isWarning: true);
                }
            }
            // scanner: passou por ele segurando sucata -> avisa o host (que sorteia)
            bool inScan = Inside(p.transform.position, ScanMin, ScanMax);
            if (inScan && !inScanner && state == 0 && ScanIndex >= 0 && Time.time > nextScanSend)
            {
                var held = p.currentlyHeldObjectServer;
                if (held != null && held.itemProperties != null && held.itemProperties.isScrap)
                {
                    nextScanSend = Time.time + 6f;
                    int idx = ScanIndex;
                    Net.ToHost("DPropUp", w => w.WriteValueSafe(idx));
                }
            }
            inScanner = inScan;
        }
    }
}

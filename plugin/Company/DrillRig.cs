using System.Linq;
using BowserMod.Assets;
using BowserMod.World;
using GameNetcodeStuff;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.SceneManagement;

namespace BowserMod.Company
{
    /// <summary>
    /// A broca gigante na cena da Company, em cada cliente: encaixes dos aparatos e o interruptor do painel (com
    /// as dicas na mira), os aparatos encaixados, a luz e o zumbido deles, o motor, o movimento pelo trilho, a cabeça
    /// girando, as faíscas e a poeira na parede, o buraco quando ela fura e o perigo de ficar na frente dela.
    /// O estado vem de <see cref="CompanyDrill"/>; aqui só se anima e se detectam as mudanças.
    /// </summary>
    internal class DrillRig : MonoBehaviour
    {
        public static DrillRig Instance { get; private set; }

        /// <summary>Segundos girando dentro do buraco antes de dar ré.</summary>
        public const float BackingPause = 2.5f;
        public const float BackingSpeed = 0.6f;
        /// <summary>Quanto a broca recua depois de furar (a frente fica a uns 4 m da parede).</summary>
        private const float BackOff = 6f;
        private const float MaxSpin = 520f;
        /// <summary>Distância mínima da face da parede até o paredão com o primeiro portão.</summary>
        private const float FacilityGate = 7.6f;

        // medidas na malha DrillMainBody (espaço local dela): os dois encaixes redondos e o interruptor do painel
        private static readonly Vector3[] SocketLocal = { new Vector3(-1.54f, 0.56f, -0.375f), new Vector3(-1.54f, 0.56f, 0.69f) };
        private static readonly Vector3 SocketAxis = new Vector3(-0.94f, 0.34f, 0f).normalized;
        private static readonly Vector3 SwitchLocal = new Vector3(-1.35f, 0.47f, 1.6f);

        private Scene scene;
        private Transform body, spinner, mark;
        private Vector3 startPos;
        private Quaternion spinnerBase;
        private Vector3 dir;
        private float frontZ = 5.3f, backZ = -4.3f;

        public float ContactTravel { get; private set; } = 23f;
        public float Depth { get; private set; } = 1.7f;
        public float ParkTravel => Mathf.Max(0f, ContactTravel + Depth - BackOff);

        private Vector3 holeCenter;
        private MeshRenderer wallRenderer;
        private Collider wallCollider;
        private Material rock, darkRock;
        private int floorLayer = 8;
        private string floorTag;
        private WallHole hole;

        private readonly InteractTrigger[] socketTriggers = new InteractTrigger[2];
        private InteractTrigger startTrigger;
        private readonly GameObject[] apparatus = new GameObject[2];
        private readonly HDAdditionalLightData[] glows = new HDAdditionalLightData[2];
        private readonly AudioSource[] hums = new AudioSource[2];
        private AudioSource engine, rumble, grind, panel, wallAudio;
        private ParticleSystem dust;
        private ScanNodeProperties scan;

        private AudioClip engineClip, engineStart, rumbleClip, grindClip, lungClip, leverClip, insertClip;
        private AudioClip[] crumbleClips, breakClips;

        private DrillPhase lastPhase;
        private byte lastSlots;
        private float phaseClock, spin, angle, visual, power = 1f;
        private float shakeTimer, sparkTimer, crumbleTimer, scanTimer;

        public static void Setup(Scene scene)
        {
            var drill = scene.GetRootGameObjects().Select(r => FindDeep(r.transform, "GiantDrill")).FirstOrDefault(t => t != null);
            if (drill == null)
            {
                Plugin.Log.LogWarning("Company drill: GiantDrill not found in the Company scene (game update?).");
                return;
            }
            if (drill.GetComponent<DrillRig>() == null)
            {
                drill.gameObject.AddComponent<DrillRig>().Init(scene);
            }
        }

        private static Transform FindDeep(Transform t, string name)
        {
            if (t.name == name)
            {
                return t;
            }
            for (int i = 0; i < t.childCount; i++)
            {
                var hit = FindDeep(t.GetChild(i), name);
                if (hit != null)
                {
                    return hit;
                }
            }
            return null;
        }

        private void Init(Scene s)
        {
            scene = s;
            body = FindDeep(transform, "DrillMainBody");
            spinner = FindDeep(transform, "DrillHeadSpinner");
            if (body == null || spinner == null)
            {
                Plugin.Log.LogWarning("Company drill: drill parts not found (game update?).");
                Destroy(this);
                return;
            }
            mark = scene.GetRootGameObjects().Select(r => FindDeep(r.transform, "DrillWallMark")).FirstOrDefault(t => t != null);
            startPos = transform.position;
            spinnerBase = spinner.localRotation;
            foreach (var r in GetComponentsInChildren<Renderer>(true))
            {
                r.allowOcclusionWhenDynamic = false;
            }
            Instance = this;

            Measure();
            FindMaterials();
            BuildTriggers();
            BuildAudio();
            dust = DrillFx.Dust(transform.parent, holeCenter - dir * 0.4f, -dir);

            // estado atual (um save com a broca já usada, ou alguém que entrou depois)
            lastPhase = CompanyDrill.Phase;
            lastSlots = CompanyDrill.Slots;
            for (int i = 0; i < 2; i++)
            {
                if ((lastSlots & (1 << i)) != 0)
                {
                    ShowApparatus(i, false);
                }
            }
            visual = CompanyDrill.Travel;
            if (lastPhase >= DrillPhase.Backing)
            {
                OpenHole(false);
            }
            if (lastPhase == DrillPhase.Done)
            {
                power = 0.08f;
            }
            else if (CompanyDrill.Running)
            {
                spin = MaxSpin;
            }
            Place();
            Plugin.Log.LogInfo($"Company drill: ready (apparatus {CompanyDrill.Count}/2, {lastPhase}; wall {ContactTravel:0.0} m ahead, {Depth:0.00} m to dig).");
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }
            if (darkRock != null)
            {
                Destroy(darkRock);
            }
        }

        public Vector3 SocketWorld(int i) => body.TransformPoint(SocketLocal[i]);

        // ------------------------------------------------------------------ medidas

        private void Measure()
        {
            dir = body.forward;
            dir.y = 0f;
            dir.Normalize();
            if (mark != null)
            {
                var toMark = mark.position - body.position;
                toMark.y = 0f;
                float off = Vector3.Angle(dir, toMark);
                if (off > 20f)
                {
                    Plugin.Log.LogWarning($"Company drill: the drill points {off:0} degrees away from the wall mark; following the mark.");
                    dir = toMark.normalized;
                }
            }

            // frente (cabeça) e traseira, no espaço do corpo
            foreach (var mf in new[] { body.GetComponent<MeshFilter>(), spinner.GetComponent<MeshFilter>() })
            {
                if (mf == null || mf.sharedMesh == null)
                {
                    continue;
                }
                var b = mf.sharedMesh.bounds;
                for (int c = 0; c < 8; c++)
                {
                    var corner = b.center + Vector3.Scale(b.extents, new Vector3((c & 1) == 0 ? -1 : 1, (c & 2) == 0 ? -1 : 1, (c & 4) == 0 ? -1 : 1));
                    float z = body.InverseTransformPoint(mf.transform.TransformPoint(corner)).z;
                    frontZ = Mathf.Max(frontZ, z);
                    backZ = Mathf.Min(backZ, z);
                }
            }

            FindWall();
            float frontWorld = frontZ * body.lossyScale.z;
            var origin = body.position + dir * (frontWorld - 0.5f);
            holeCenter = origin + dir * 23f;
            if (wallCollider != null && wallCollider.Raycast(new Ray(origin, dir), out var hit, 80f))
            {
                ContactTravel = hit.distance - 0.5f;
                holeCenter = hit.point;
            }
            else if (mark != null)
            {
                ContactTravel = Vector3.Dot(mark.position - origin, dir) - 0.5f - 0.1f;
                holeCenter = origin + dir * (ContactTravel + 0.5f);
                Plugin.Log.LogWarning("Company drill: the wall was not hit by the drill's line; using the wall mark.");
            }
            holeCenter.y = body.position.y;
            float thickness = 1.4f;
            if (wallCollider != null && wallCollider.Raycast(new Ray(holeCenter + dir * 8f, -dir), out var back, 8f))
            {
                thickness = Mathf.Clamp(8f - back.distance, 0.3f, 4f);
            }
            Depth = thickness + 0.3f;
        }

        private void FindWall()
        {
            var axis = body.position;
            float best = float.MaxValue;
            foreach (var root in scene.GetRootGameObjects())
            {
                foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true))
                {
                    if (r.name != "Cube.003" || !r.sharedMaterials.Any(m => m != null && m.name.Contains("GiantWall")))
                    {
                        continue;
                    }
                    var b = r.bounds;
                    if (axis.z < b.min.z || axis.z > b.max.z || axis.y < b.min.y || axis.y > b.max.y)
                    {
                        continue;
                    }
                    float d = Mathf.Abs(Vector3.Dot(b.center - axis, dir));
                    if (d < best)
                    {
                        best = d;
                        wallRenderer = r;
                    }
                }
            }
            if (wallRenderer == null)
            {
                Plugin.Log.LogWarning("Company drill: the Company wall (Cube.003 / GiantWall) was not found; it can't be opened.");
                return;
            }
            wallCollider = wallRenderer.GetComponent<MeshCollider>();
        }

        private void FindMaterials()
        {
            foreach (var root in scene.GetRootGameObjects())
            {
                var platform = FindDeep(root.transform, "DrillPlatform");
                if (platform == null)
                {
                    continue;
                }
                floorLayer = platform.gameObject.layer;
                floorTag = platform.gameObject.tag;
                var r = platform.GetComponent<Renderer>();
                rock = r != null ? r.sharedMaterials.FirstOrDefault(m => m != null && m.name.Contains("Cement2Dark")) : null;
                break;
            }
            if (rock == null)
            {
                rock = MaterialFactory.CreateLit("BowserMod.DrillRock", null, new Color(0.3f, 0.29f, 0.28f), "OPAQUE", 0.5f, false);
            }
            darkRock = new Material(rock) { name = "BowserMod.DrillCave" };
            if (darkRock.HasProperty("_BaseColor"))
            {
                darkRock.SetColor("_BaseColor", darkRock.GetColor("_BaseColor") * 0.55f);
            }
        }

        // ------------------------------------------------------------------ interação

        private void BuildTriggers()
        {
            for (int i = 0; i < 2; i++)
            {
                int slot = i;
                socketTriggers[i] = Trigger("BowserMod.DrillSocket" + i, SocketLocal[i] + SocketAxis * 0.35f, Vector3.one * 0.95f, 1.5f,
                    p => CompanyDrill.Insert(p, slot));
            }
            startTrigger = Trigger("BowserMod.DrillSwitch", SwitchLocal + SocketAxis * 0.25f, Vector3.one * 0.6f, 1.0f, p => CompanyDrill.RequestStart());
            scan = ScanNode.Create(body, new Vector3(0f, 2.4f, 0f), "Giant drill", "", ScanNode.Info, 1, 40);
            UpdateTips();
        }

        private InteractTrigger Trigger(string name, Vector3 local, Vector3 size, float hold, System.Action<PlayerControllerB> use) =>
            DrillFx.Trigger(body, name, local, size, hold, use);

        private void UpdateTips()
        {
            var p = PlayerWarp.Local;
            var held = p != null ? p.currentlyHeldObjectServer : null;
            var phase = CompanyDrill.Phase;
            for (int i = 0; i < 2; i++)
            {
                var t = socketTriggers[i];
                bool filled = (CompanyDrill.Slots & (1 << i)) != 0;
                if (filled)
                {
                    t.interactable = false;
                    t.disabledHoverTip = phase == DrillPhase.Done ? "[ Apparatus drained ]" : "[ Apparatus locked in ]";
                }
                else if (held is LungProp && phase == DrillPhase.Idle)
                {
                    t.interactable = true;
                    t.hoverTip = "Insert apparatus : [E]";
                }
                else
                {
                    t.interactable = false;
                    t.disabledHoverTip = "[ Apparatus socket ]";
                }
            }
            switch (phase)
            {
                case DrillPhase.Idle:
                    startTrigger.interactable = CompanyDrill.Full;
                    startTrigger.hoverTip = "Start drill : [E]";
                    startTrigger.disabledHoverTip = $"[ Needs {2 - CompanyDrill.Count} more apparatus ]";
                    break;
                case DrillPhase.Done:
                    startTrigger.interactable = false;
                    startTrigger.disabledHoverTip = "[ Out of power ]";
                    break;
                default:
                    startTrigger.interactable = false;
                    startTrigger.disabledHoverTip = "[ Running ]";
                    break;
            }
        }

        private void UpdateScan()
        {
            if (scan == null)
            {
                return;
            }
            switch (CompanyDrill.Phase)
            {
                case DrillPhase.Idle:
                    scan.subText = CompanyDrill.Full ? "Ready" : $"Apparatus {CompanyDrill.Count}/2";
                    scan.nodeType = ScanNode.Info;
                    break;
                case DrillPhase.Done:
                    scan.subText = "Out of power";
                    scan.nodeType = ScanNode.Info;
                    break;
                default:
                    scan.subText = "Running - stay clear!";
                    scan.nodeType = ScanNode.Danger;
                    break;
            }
        }

        // ------------------------------------------------------------------ aparatos

        private void ShowApparatus(int i, bool effect)
        {
            if (apparatus[i] == null)
            {
                apparatus[i] = BuildApparatus(i);
            }
            apparatus[i].SetActive(true);
            if (glows[i] == null)
            {
                var g = new GameObject("BowserMod.SocketGlow");
                g.transform.SetParent(body, false);
                g.transform.localPosition = SocketLocal[i] + SocketAxis * 0.6f;
                var hd = g.AddHDLight(HDLightTypeAndShape.Point);
                hd.SetColor(new Color(1f, 0.5f, 0.25f));
                hd.SetRange(3f);
                hd.affectsVolumetric = false;
                g.GetComponent<Light>().shadows = LightShadows.None;
                glows[i] = hd;
            }
            glows[i].gameObject.SetActive(true);
            if (effect)
            {
                DrillFx.Once(panel, insertClip, 1f);
                DrillFx.Sparks(SocketWorld(i) + body.TransformDirection(SocketAxis) * 0.3f, Quaternion.LookRotation(body.TransformDirection(SocketAxis)), null);
            }
        }

        private void HideApparatus(int i)
        {
            if (apparatus[i] != null)
            {
                apparatus[i].SetActive(false);
            }
            if (glows[i] != null)
            {
                glows[i].gameObject.SetActive(false);
            }
        }

        /// <summary>Cópia só visual do aparato do jogo, deitada no encaixe com o eixo saindo do painel.</summary>
        private GameObject BuildApparatus(int i)
        {
            var holder = new GameObject("BowserMod.SocketApparatus" + i);
            holder.transform.SetParent(body, false);
            var model = new GameObject("Model");
            model.transform.SetParent(holder.transform, false);
            var b = new Bounds();
            bool any = false;
            var item = CompanyDrill.ApparatusItem();
            if (item != null)
            {
                var root = item.spawnPrefab.transform;
                foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
                {
                    var mr = mf.GetComponent<MeshRenderer>();
                    int layer = mf.gameObject.layer;
                    if (mr == null || mf.sharedMesh == null || layer == 22 || layer == 14 || mf.name.Contains("Scan") || mf.name.Contains("Radar"))
                    {
                        continue;
                    }
                    var m = root.worldToLocalMatrix * mf.transform.localToWorldMatrix;
                    var go = new GameObject(mf.name);
                    go.transform.SetParent(model.transform, false);
                    go.transform.localPosition = m.GetColumn(3);
                    go.transform.localRotation = m.rotation;
                    go.transform.localScale = m.lossyScale;
                    go.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
                    var r = go.AddComponent<MeshRenderer>();
                    r.sharedMaterials = mr.sharedMaterials;
                    r.allowOcclusionWhenDynamic = false;
                    var mb = mf.sharedMesh.bounds;
                    for (int c = 0; c < 8; c++)
                    {
                        var corner = m.MultiplyPoint3x4(mb.center + Vector3.Scale(mb.extents, new Vector3((c & 1) == 0 ? -1 : 1, (c & 2) == 0 ? -1 : 1, (c & 4) == 0 ? -1 : 1)));
                        if (any)
                        {
                            b.Encapsulate(corner);
                        }
                        else
                        {
                            b = new Bounds(corner, Vector3.zero);
                            any = true;
                        }
                    }
                }
            }
            if (!any)
            {
                // sem o modelo do jogo: um cilindro no lugar
                var cyl = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                Destroy(cyl.GetComponent<Collider>());
                cyl.transform.SetParent(model.transform, false);
                cyl.transform.localScale = new Vector3(0.45f, 0.35f, 0.45f);
                cyl.GetComponent<Renderer>().sharedMaterial = rock;
                b = new Bounds(Vector3.zero, new Vector3(0.45f, 0.7f, 0.45f));
            }
            // eixo mais comprido do aparato -> eixo do encaixe
            var size = b.size;
            int ax = size.x >= size.y && size.x >= size.z ? 0 : size.y >= size.z ? 1 : 2;
            var axis = ax == 0 ? Vector3.right : ax == 1 ? Vector3.up : Vector3.forward;
            float length = size[ax];
            float diameter = Mathf.Max(size[(ax + 1) % 3], size[(ax + 2) % 3]);
            float scale = diameter > 0.85f ? 0.85f / diameter : 1f;
            model.transform.localPosition = -b.center;
            // o lado +eixo do modelo é a ponta com os pinos (conector): ela entra no encaixe, a alça fica para fora
            holder.transform.localRotation = Quaternion.FromToRotation(axis, -SocketAxis);
            holder.transform.localScale = Vector3.one * scale;
            // metade para dentro do encaixe, metade para fora
            holder.transform.localPosition = SocketLocal[i] + SocketAxis * (0.05f + length * scale * 0.1f);
            return holder;
        }

        // ------------------------------------------------------------------ som

        private void BuildAudio()
        {
            engineClip = DrillFx.FirstClip("Cruiser_EngineRun", "Cruiser_EngineRun2", "BigMachineRoom1");
            engineStart = DrillFx.FirstClip("Cruiser_EngineStart", "RevEngine1", "StartGameWhir");
            rumbleClip = DrillFx.FirstClip("BurrowingRumble1", "DistantRumble1", "BigMachineRoom3");
            grindClip = DrillFx.FirstClip("BurrowingRumbleLoud1", "BurrowingRumble2", "WallRumble");
            lungClip = DrillFx.FirstClip("LungMachine");
            leverClip = DrillFx.FirstClip("BreakerLever1", "StartGameLever");
            var item = CompanyDrill.ApparatusItem();
            var lung = item != null ? item.spawnPrefab.GetComponent<LungProp>() : null;
            insertClip = lung != null && lung.connectSFX != null ? lung.connectSFX : DrillFx.FirstClip("LungMachineDisconnect");
            crumbleClips = DrillFx.Clips("RockCrumble1", "RockCrumble2", "RockCrumble3", "RockCrumble4", "RockCrumble5", "Rock1", "Rock2", "Rock3");
            breakClips = DrillFx.Clips("WallRumble", "BurrowingRumbleLoud1", "PipeCrack1", "RockCrumble1");
            DrillFx.LogMissing("Cruiser_EngineRun", "Cruiser_EngineStart", "BurrowingRumble1", "BurrowingRumbleLoud1", "LungMachine", "BreakerLever1", "RockCrumble1", "WallRumble");

            engine = DrillFx.Source(body, body.position, 45f, true);
            rumble = DrillFx.Source(body, body.position, 35f, true);
            grind = DrillFx.Source(body, body.position + dir * frontZ, 60f, true);
            panel = DrillFx.Source(body, body.TransformPoint(SwitchLocal), 18f, false);
            wallAudio = DrillFx.Source(transform.parent, holeCenter, 60f, false);
            for (int i = 0; i < 2; i++)
            {
                hums[i] = DrillFx.Source(body, SocketWorld(i), 9f, true);
            }
        }

        // ------------------------------------------------------------------ quadro a quadro

        private void Update()
        {
            float dt = Time.deltaTime;
            if (Net.IsHost)
            {
                CompanyDrill.HostTick(this, dt);
            }
            else
            {
                CompanyDrill.ClientPredict(this, dt);
            }
            DetectChanges();
            phaseClock += dt;
            var phase = CompanyDrill.Phase;

            // posição no trilho (suaviza as correções do host)
            float target = CompanyDrill.Travel;
            float gap = Mathf.Abs(target - visual);
            visual = gap > 3f ? target : Mathf.MoveTowards(visual, target, Mathf.Max(1.2f, gap * 4f) * dt);

            // cabeça girando
            float want = 0f;
            switch (phase)
            {
                case DrillPhase.SpinUp:
                    want = MaxSpin * Mathf.Clamp01(phaseClock / Mathf.Max(0.5f, ModConfig.CompanyDrillSpinUp.Value));
                    break;
                case DrillPhase.Moving:
                case DrillPhase.Drilling:
                case DrillPhase.Backing:
                    want = MaxSpin;
                    break;
            }
            spin = Mathf.MoveTowards(spin, want, (want > spin ? MaxSpin / 2f : MaxSpin / 7f) * dt);
            angle = (angle + spin * dt) % 360f;
            spinner.localRotation = spinnerBase * Quaternion.AngleAxis(angle, Vector3.forward);
            Place();

            // aparatos: acesos enquanto têm carga, apagam devagar quando a broca para de vez
            power = Mathf.MoveTowards(power, phase == DrillPhase.Done ? 0.08f : 1f, dt / 6f);
            for (int i = 0; i < 2; i++)
            {
                bool filled = (CompanyDrill.Slots & (1 << i)) != 0;
                if (glows[i] != null)
                {
                    glows[i].SetIntensity(70f * power, LightUnit.Lumen);
                }
                DrillFx.Loop(hums[i], lungClip, filled ? 0.3f * power : 0f, 1f);
            }

            float frac = spin / MaxSpin;
            DrillFx.Loop(engine, engineClip, frac * 0.9f, 0.45f + 0.3f * frac);
            DrillFx.Loop(rumble, rumbleClip, phase == DrillPhase.Moving || (phase == DrillPhase.Backing && phaseClock > BackingPause) ? 0.7f : 0f, 0.7f);
            DrillFx.Loop(grind, grindClip, phase == DrillPhase.Drilling ? 1f : 0f, 0.8f);

            if (phase == DrillPhase.Drilling)
            {
                Drilling(dt);
            }
            if (dust != null)
            {
                var em = dust.emission;
                em.rateOverTime = phase == DrillPhase.Drilling ? 6f : 0f;
            }
            Danger();
            if ((scanTimer -= dt) <= 0f)
            {
                scanTimer = 0.5f;
                UpdateScan();
            }
            UpdateTips();
            DebugKeys();
        }

        private void Place()
        {
            var shake = Vector3.zero;
            float amp = CompanyDrill.Phase == DrillPhase.Drilling ? 0.025f : spin / MaxSpin * 0.008f;
            if (amp > 0f)
            {
                float t = Time.time;
                shake = new Vector3(Mathf.PerlinNoise(t * 13f, 0.3f) - 0.5f, Mathf.PerlinNoise(0.7f, t * 11f) - 0.5f, Mathf.PerlinNoise(t * 7f, t * 5f) - 0.5f) * (2f * amp);
            }
            transform.position = startPos + dir * visual + shake;
        }

        private void Drilling(float dt)
        {
            var face = holeCenter - dir * 0.15f;
            var across = Vector3.Cross(Vector3.up, dir);
            if ((sparkTimer -= dt) <= 0f)
            {
                sparkTimer = Random.Range(0.12f, 0.3f);
                float a = Random.Range(0f, Mathf.PI * 2f);
                var at = face + (across * Mathf.Cos(a) + Vector3.up * Mathf.Sin(a)) * Random.Range(0.6f, 1.7f);
                DrillFx.Sparks(at, Quaternion.LookRotation(-dir), null);
            }
            if ((crumbleTimer -= dt) <= 0f)
            {
                crumbleTimer = Random.Range(1.0f, 2.2f);
                if (crumbleClips.Length > 0)
                {
                    DrillFx.Once(wallAudio, crumbleClips[Random.Range(0, crumbleClips.Length)], 0.8f);
                }
            }
            var p = PlayerWarp.Local;
            if (p != null && !p.isPlayerDead && (shakeTimer -= dt) <= 0f)
            {
                shakeTimer = 0.9f;
                if (Vector3.Distance(p.transform.position, holeCenter) < 20f)
                {
                    HUDManager.Instance.ShakeCamera(ScreenShakeType.Small);
                }
            }
        }

        /// <summary>Quem fica na frente da cabeça girando (ou atrás quando ela dá ré) é esmagado.</summary>
        private void Danger()
        {
            var phase = CompanyDrill.Phase;
            var p = PlayerWarp.Local;
            if (p == null || p.isPlayerDead || !p.isPlayerControlled || phase == DrillPhase.Idle || phase == DrillPhase.Done)
            {
                return;
            }
            var lp = body.InverseTransformPoint(p.transform.position + Vector3.up * 0.9f);
            float radial = new Vector2(lp.x, lp.y).magnitude;
            bool front = spin > MaxSpin * 0.3f && lp.z > frontZ - 0.7f && lp.z < frontZ + 1.0f && radial < 2.2f;
            bool rear = phase == DrillPhase.Backing && phaseClock > BackingPause && lp.z < backZ + 0.4f && lp.z > backZ - 0.9f && radial < 2.3f;
            if (front || rear)
            {
                Plugin.Log.LogInfo("Company drill: crushed the local player.");
                p.KillPlayer((front ? dir : -dir) * 12f + Vector3.up * 4f, true, CauseOfDeath.Crushing);
            }
        }

        private void DetectChanges()
        {
            byte slots = CompanyDrill.Slots;
            if (slots != lastSlots)
            {
                for (int i = 0; i < 2; i++)
                {
                    bool now = (slots & (1 << i)) != 0, before = (lastSlots & (1 << i)) != 0;
                    if (now && !before)
                    {
                        ShowApparatus(i, true);
                    }
                    else if (!now && before)
                    {
                        HideApparatus(i);
                    }
                }
                lastSlots = slots;
            }
            var phase = CompanyDrill.Phase;
            if (phase == lastPhase)
            {
                return;
            }
            var from = lastPhase;
            lastPhase = phase;
            phaseClock = 0f;
            switch (phase)
            {
                case DrillPhase.Idle:
                    Restore();
                    break;
                case DrillPhase.SpinUp:
                    DrillFx.Once(panel, leverClip, 1f);
                    DrillFx.Once(engine, engineStart, 1f);
                    break;
                case DrillPhase.Drilling:
                    if (crumbleClips.Length > 0)
                    {
                        DrillFx.Once(wallAudio, crumbleClips[0], 1f);
                    }
                    break;
            }
            if (phase >= DrillPhase.Backing && hole == null)
            {
                OpenHole(from == DrillPhase.Drilling);
            }
        }

        private void OpenHole(bool animate)
        {
            if (hole != null || wallRenderer == null)
            {
                return;
            }
            hole = WallHole.Open(scene, wallRenderer, wallCollider, holeCenter, dir, rock, darkRock, floorLayer, floorTag, animate, FacilityGate);
            if (hole == null)
            {
                return;
            }
            // atrás da parede: o túnel termina no paredão da instalação escondida
            try
            {
                HiddenFacility.Build(hole.Root.transform, scene, holeCenter + Vector3.down * WallHole.FloorDrop, dir, hole.TunnelEnd, floorLayer, floorTag);
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogError("Company facility: could not be built: " + e);
            }
            if (mark != null)
            {
                mark.gameObject.SetActive(false);
            }
            if (animate)
            {
                foreach (var c in breakClips)
                {
                    DrillFx.Once(wallAudio, c, 1f);
                }
                if (dust != null)
                {
                    dust.Emit(90);
                }
                var p = PlayerWarp.Local;
                if (p != null && !p.isPlayerDead && Vector3.Distance(p.transform.position, holeCenter) < 30f)
                {
                    HUDManager.Instance.ShakeCamera(ScreenShakeType.Big);
                }
            }
        }

        /// <summary>Estado zerado (teste ou equipe demitida com a cena aberta): fecha a parede e volta ao começo.</summary>
        private void Restore()
        {
            if (hole != null)
            {
                hole.Undo();
                hole = null;
            }
            if (mark != null)
            {
                mark.gameObject.SetActive(true);
            }
            for (int i = 0; i < 2; i++)
            {
                if ((CompanyDrill.Slots & (1 << i)) == 0)
                {
                    HideApparatus(i);
                }
            }
            visual = CompanyDrill.Travel;
            spin = 0f;
            power = 1f;
            Place();
        }

        private bool debugWarping;
        private int debugRoom = -1;

        /// <summary>
        /// Teste (Ctrl+Shift+Delete): faz o caminho todo sozinho (broca pronta, Q-2 aberta, profundezas montadas) e põe o
        /// jogador dentro de uma sala. Primeiro a Decon; cada aperto seguinte vai para a próxima sala do mapa.
        /// </summary>
        private System.Collections.IEnumerator DebugGoToDepths()
        {
            debugWarping = true;
            try
            {
                float t0 = Time.time;
                if (HiddenFacility.Instance == null)
                {
                    CompanyDrill.HostSkip(this);
                    while (HiddenFacility.Instance == null && Time.time - t0 < 10f)
                    {
                        yield return null;
                    }
                    if (HiddenFacility.Instance == null)
                    {
                        HUDManager.Instance?.DisplayTip("DEBUG", "Could not open the drill wall (are you landed at the Company?).", isWarning: true);
                        yield break;
                    }
                }
                if (!CompanyFacility.GateOpen(CompanyFacility.GateQ2))
                {
                    CompanyFacility.HostBlowQ2();
                }
                DepthsManager.EnsureStarted();
                var dm = DepthsManager.Instance;
                if (dm == null)
                {
                    HUDManager.Instance?.DisplayTip("DEBUG", "The depths could not be built (see the log).", isWarning: true);
                    yield break;
                }
                if (!dm.Complete)
                {
                    HUDManager.Instance?.DisplayTip("DEBUG", "Building the depths...");
                }
                t0 = Time.time;
                while (dm != null && !dm.Complete && Time.time - t0 < 40f)
                {
                    yield return null;
                }
                if (dm == null || !dm.Complete)
                {
                    yield break;
                }
                var rooms = dm.DebugRooms();
                if (rooms.Count == 0)
                {
                    yield break;
                }
                debugRoom = (debugRoom + 1) % rooms.Count;
                var room = rooms[debugRoom];
                if (!dm.DebugSpot(room, out var pos, out var yaw))
                {
                    Plugin.Log.LogWarning($"Company depths (debug): no free floor found in {room.Kind}, warping to its center.");
                }
                PlayerWarp.WarpLocal(pos, yaw, toArena: false, inside: true);
                DepthsManager.OnLocalArrived();
                HUDManager.Instance?.DisplayTip("DEBUG WARP", $"{room.Kind} ({debugRoom + 1}/{rooms.Count}). Ctrl+Shift+Delete = next room.");
                Plugin.Log.LogInfo($"Company depths (debug): warped to {room.Kind} at {pos}.");
            }
            finally
            {
                debugWarping = false;
            }
        }

        private void DebugKeys()
        {
            var kb = Keyboard.current;
            var p = PlayerWarp.Local;
            if (!ModConfig.DebugKeys.Value || !Net.IsHost || kb == null || p == null || p.isTypingChat || p.inTerminalMenu)
            {
                return;
            }
            bool shift = kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed;
            if (kb.pageDownKey.wasPressedThisFrame)
            {
                // PageDown: um aparato; Shift+PageDown: a chave do Bowser; Ctrl+PageDown: três granadas;
                // Ctrl+Shift+PageDown: três bombchus
                bool ctrl = kb.leftCtrlKey.isPressed || kb.rightCtrlKey.isPressed;
                if (ctrl && shift)
                {
                    Items.BombchuItem.HostSpawn(p, 3);
                }
                else if (ctrl)
                {
                    Items.Re4GrenadeItem.HostSpawn(p, 3);
                }
                else if (shift)
                {
                    CompanyDrill.HostSpawnKey(p);
                }
                else
                {
                    CompanyDrill.HostSpawnApparatus(p);
                }
            }
            if (kb.deleteKey.wasPressedThisFrame)
            {
                // Delete: tudo de volta ao começo; Shift+Delete: pula direto para a parede já furada;
                // Ctrl+Delete: arromba a Q-2 (alarme + elevador para as profundezas);
                // Ctrl+Shift+Delete: direto para dentro das profundezas (a cada aperto, a próxima sala)
                bool ctrlDel = kb.leftCtrlKey.isPressed || kb.rightCtrlKey.isPressed;
                if (ctrlDel && shift)
                {
                    if (!debugWarping)
                    {
                        StartCoroutine(DebugGoToDepths());
                    }
                }
                else if (ctrlDel)
                {
                    CompanyFacility.HostBlowQ2();
                }
                else if (shift)
                {
                    CompanyDrill.HostSkip(this);
                }
                else
                {
                    CompanyDrill.HostReset();
                }
            }
        }
    }
}

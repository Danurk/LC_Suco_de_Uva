using System.Collections;
using BowserMod.World;
using GameNetcodeStuff;
using Unity.Netcode;
using UnityEngine;
using Faces = BowserMod.Company.FacilityKit.Faces;

namespace BowserMod.Company
{
    /// <summary>
    /// O elevador de carga entre a instalação atrás da parede (topo, id 0) e as profundezas (fundo, id 1). É um elevador
    /// de verdade: a cabine se mexe no poço e leva quem está dentro.
    ///
    /// Como as profundezas ficam longe (outro "mapa"), a viagem tem duas metades com uma troca no escuro do poço: a
    /// cabine de cima desce uns metros no fosso da Company; ali, quem está dentro passa para a cabine de baixo, que está
    /// no alto de um poço comprido em cima das profundezas, na mesma posição relativa (as duas cabines e os dois poços são
    /// iguais, a troca não aparece) e continua descendo por uns 15 s. É nesse tempo que as profundezas são montadas
    /// (DepthsManager, aos poucos); se não terminarem, a cabine espera um pouco antes do fim. Na volta, o contrário.
    ///
    /// Rede: a alavanca pede ao host (DLiftUp, uma viagem por vez), o host manda a partida (DLift) e cada cliente roda a
    /// mesma linha do tempo; cada um leva só o SEU jogador (move junto com a cabine e faz a troca), e os outros veem pela
    /// sincronia normal de posição. Quadro: piso da cabine em y = 0 parada, cabine x [-2,2; 2,2], z [0; 4,4], entrada em z = 0.
    /// </summary>
    internal class FreightLift : MonoBehaviour
    {
        public const float Half = 2.2f, Depth = 4.4f, GateTop = 3.4f;
        /// <summary>Quanto a cabine de cima desce no fosso da Company até a troca (perto dali fica o mar que mata).</summary>
        public const float CompanyDrop = 3f;
        /// <summary>Altura do poço comprido em cima das profundezas (de onde a cabine de baixo desce).</summary>
        public const float DepthsShaft = 45f;
        private const float Cruise = 3f, GateSeconds = 1.2f, Cooldown = 3f;

        private static readonly FreightLift[] lifts = new FreightLift[2];
        private static float hostBusyUntil;
        private static bool rideRunning;
        /// <summary>Quando a viagem atual começou. Uma viagem dura ~25 s; passou de RideTimeout, ficou presa
        /// (a corrotina morreu: jogador levado para outro lugar no meio, quit, objeto desligado) e é liberada.</summary>
        private static float rideStarted;
        private const float RideTimeout = 60f;
        private static bool Riding => rideRunning && Time.time - rideStarted < RideTimeout;

        public byte Id { get; private set; }
        private Transform car, gate;
        private float carY;
        private Vector3 lastCarWorld;
        private bool carMoving;
        private float gateOpen = 1f, gateTarget = 1f;
        private InteractTrigger lever;
        private Renderer lamp;
        private Material lampGo, lampWait;
        private UnityEngine.Rendering.HighDefinition.HDAdditionalLightData lampLight;
        private AudioSource motor, clank;
        private AudioClip motorClip, clankClip, chimeClip;
        private string upDown;

        public static FreightLift Get(int id) => id >= 0 && id < lifts.Length ? lifts[id] : null;

        public static bool Busy => Riding;

        public static void Register()
        {
            Net.On("DLiftUp", (sender, r) =>
            {
                r.ReadValueSafe(out byte id);
                if (!Net.IsHost || id > 1 || Time.time < hostBusyUntil)
                {
                    return;
                }
                // uma viagem por vez (as duas cabines participam de toda viagem); o fim libera antes
                hostBusyUntil = Time.time + 40f;
                Net.ToAll("DLift", w => w.WriteValueSafe(id));
            });
            Net.On("DLift", (sender, r) =>
            {
                r.ReadValueSafe(out byte id);
                MonoBehaviour runner = HiddenFacility.Instance != null && HiddenFacility.Instance.isActiveAndEnabled
                    ? HiddenFacility.Instance
                    : (MonoBehaviour)Get(id);
                if (runner == null || !runner.isActiveAndEnabled)
                {
                    Plugin.Log.LogInfo($"Freight lift: ride {id} started, but nothing to run it on this client.");
                    return;
                }
                runner.StartCoroutine(id == 0 ? RideDown() : RideUp());
            });
        }

        // ------------------------------------------------------------------ montagem

        /// <summary>Monta o poço, a entrada e a cabine com o kit (materiais da Company) num quadro já posicionado.</summary>
        public static FreightLift Build(FacilityKit kit, Vector3 localPos, Quaternion localRot, byte id)
        {
            var k = kit.Part(id == 0 ? "FreightLiftTop" : "FreightLiftBottom", localPos);
            k.Root.localRotation = localRot;
            var lift = k.Root.gameObject.AddComponent<FreightLift>();
            lift.Id = id;
            lift.upDown = id == 0 ? "down" : "up";
            lift.BuildShaft(k, id == 0 ? -(CompanyDrop + 1.6f) : -0.6f, id == 0 ? 9f : DepthsShaft + GateTop + 2.5f);
            k.Flush(id == 0 ? "LiftTop" : "LiftBottom");
            lift.BuildCar(kit);
            lift.BuildGate(kit);
            lift.BuildAudio();
            lifts[id] = lift;
            if (id == 0)
            {
                // cabine de cima nova = Company carregada de novo (outra partida/dia): nada de viagem pendurada da
                // sessão anterior (a de baixo é montada NO MEIO da descida, por isso só a de cima zera)
                rideRunning = false;
                hostBusyUntil = 0f;
            }
            lift.lastCarWorld = lift.car.position;
            return lift;
        }

        private static Vector3 V(float x, float y, float z) => new Vector3(x, y, z);

        private void BuildShaft(FacilityKit k, float bottom, float top)
        {
            var steel = k.TexMat("TexSteel", "TexturesCom_Metal_GalvanizedSteel_Old_512_albedo", new Color(0.36f, 0.37f, 0.39f), new Vector2(0.45f, 0.45f), "DarkSteel");
            var concrete = k.Mat("Cement1", new Color(0.5f, 0.5f, 0.48f), 0.4f);
            var hazard = k.Textured("Hazard", Stencil.Hazard(), false, new Vector2(2.2f, 2.2f));
            var cage = k.Mat("LampGrating", new Color(0.48f, 0.48f, 0.48f));
            var tube = k.Glow("Tube", new Color(0.95f, 1f, 1.05f));
            var ink = new Color(0.82f, 0.8f, 0.74f);
            const float w = 0.3f, landingTop = GateTop + 0.6f;

            // poço: paredes de concreto dos lados e atrás, do fundo do fosso ao teto; na frente, acima e abaixo da entrada
            k.Solid(concrete, V(-Half - w, bottom, -0.35f), V(-Half, top, Depth + w));
            k.Solid(concrete, V(Half, bottom, -0.35f), V(Half + w, top, Depth + w));
            k.Solid(concrete, V(-Half, bottom, Depth), V(Half, top, Depth + w));
            k.Solid(concrete, V(-Half - w, landingTop, -0.35f), V(Half + w, top, -0.05f));
            k.Solid(concrete, V(-Half - w, bottom, -0.35f), V(Half + w, -0.45f, -0.05f));
            k.Solid(concrete, V(-Half - w, top, -0.35f), V(Half + w, top + w, Depth + w));
            k.Solid(concrete, V(-Half, bottom - w, -0.05f), V(Half, bottom, Depth));
            // trilhos-guia nas paredes laterais e o contrapeso atrás
            foreach (float x in new[] { -Half + 0.08f, Half - 0.08f })
            {
                k.Box(steel, V(x - 0.06f, bottom, Depth / 2f - 0.1f), V(x + 0.06f, top, Depth / 2f + 0.1f));
            }
            k.Box(steel, V(-0.5f, bottom, Depth - 0.25f), V(0.5f, top, Depth - 0.05f));
            // luzinhas no poço a cada 7,5 m (dão a sensação de descer) e as marcas dos andares
            int mark = 1;
            for (float y = 2f; y < top - 1f; y += 7.5f)
            {
                if (y > -0.5f && y < landingTop + 0.5f)
                {
                    continue;
                }
                foreach (float x in new[] { -Half, Half })
                {
                    float s = Mathf.Sign(x);
                    k.Box(steel, V(x - s * 0.12f, y - 0.15f, Depth - 0.9f), V(x, y + 0.15f, Depth - 0.6f));
                    k.Box(tube, V(x - s * 0.16f, y - 0.08f, Depth - 0.85f), V(x - s * 0.12f, y + 0.08f, Depth - 0.65f));
                    k.Box(cage, V(x - s * 0.18f, y - 0.1f, Depth - 0.87f), V(x - s * 0.16f, y + 0.1f, Depth - 0.63f));
                }
                k.Point(V(0f, y, Depth - 1.2f), new Color(1f, 0.92f, 0.78f), 35f, 7f, false);
                if (Id == 1 && y > landingTop + 2f)
                {
                    k.Box(hazard, V(-Half, y - 1.0f, Depth - 0.01f), V(Half, y - 0.8f, Depth));
                    k.Label("B" + mark++, V(1.2f, y - 2.2f, Depth - 0.012f), Vector3.back, 0.9f, ink, 620 + mark);
                }
            }

            // moldura da entrada, faixa de perigo, placa e a lâmpada de "pode usar"
            k.Solid(steel, V(-Half - w, 0f, -0.35f), V(-Half + 0.1f, landingTop, -0.05f));
            k.Solid(steel, V(Half - 0.1f, 0f, -0.35f), V(Half + w, landingTop, -0.05f));
            k.Box(hazard, V(-Half - w, GateTop + 0.2f, -0.38f), V(Half + w, landingTop, -0.35f));
            k.Box(hazard, V(-Half, -0.02f, -1.0f), V(Half, 0.006f, -0.35f), Faces.PY);
            k.Box(steel, V(-1.3f, GateTop + 0.85f, -0.42f), V(1.3f, GateTop + 1.45f, -0.35f));
            k.Label(Id == 0 ? "LIFT - LOWER LEVELS" : "LIFT - SURFACE", V(0f, GateTop + 1.15f, -0.425f), Vector3.back, 2.3f, ink, 610 + Id, wear: 0.1f);
            lampGo = k.Glow("LiftGo", new Color(0.12f, 1.4f, 0.25f));
            lampWait = k.Glow("LiftWait", new Color(1.5f, 0.45f, 0.05f));
            var l = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Destroy(l.GetComponent<Collider>());
            l.name = "BowserMod.LiftLamp";
            l.transform.SetParent(transform, false);
            l.transform.localPosition = V(1.55f, GateTop + 1.15f, -0.43f);
            l.transform.localScale = V(0.16f, 0.16f, 0.06f);
            lamp = l.GetComponent<Renderer>();
            lamp.sharedMaterial = lampGo;
            lampLight = k.Point(V(1.55f, GateTop + 1.15f, -0.8f), new Color(0.2f, 1f, 0.35f), 12f, 5f, false);
            ScanNode.Create(transform, V(0f, 2.2f, -0.6f), "Freight lift", Id == 0 ? "Goes down" : "Back to the surface", ScanNode.Info, 1, 20);
        }

        /// <summary>A cabine (parte que se mexe): piso, cantoneiras, tela de arame, teto com luz e o painel da alavanca.</summary>
        private void BuildCar(FacilityKit main)
        {
            var k = main.Part(Id == 0 ? "LiftCarTop" : "LiftCarBottom", Vector3.zero);
            k.Root.SetParent(transform, false);
            car = k.Root;
            var steel = k.TexMat("TexSteel", "TexturesCom_Metal_GalvanizedSteel_Old_512_albedo", new Color(0.36f, 0.37f, 0.39f), new Vector2(0.45f, 0.45f), "DarkSteel");
            var plate = k.Mat("DirtySmoothSteel", new Color(0.5f, 0.48f, 0.46f), 0.7f);
            var grate = k.Mat("CatwalkGrate", new Color(0.45f, 0.45f, 0.45f));
            var yellow = k.Mat("YellowSteel", new Color(0.77f, 0.56f, 0.3f));
            var chain = k.Mat("ChainLink", new Color(0.4f, 0.4f, 0.4f));
            var hazard = k.Textured("Hazard", Stencil.Hazard(), false, new Vector2(2.2f, 2.2f));
            var tube = k.Glow("Tube", new Color(0.95f, 1f, 1.05f));
            var ink = new Color(0.82f, 0.8f, 0.74f);
            const float inset = 0.03f, roof = GateTop + 0.35f;
            float x0 = -Half + inset, x1 = Half - inset, z0 = inset, z1 = Depth - inset - 0.25f;

            k.Solid(plate, V(x0, -0.4f, z0), V(x1, 0f, z1));
            k.Box(grate, V(x0 + 0.15f, 0.001f, z0 + 0.15f), V(x1 - 0.15f, 0.004f, z1 - 0.15f), Faces.PY);
            k.Box(steel, V(x0, roof, z0), V(x1, roof + 0.15f, z1));
            foreach (float x in new[] { x0 + 0.06f, x1 - 0.06f })
            {
                foreach (float z in new[] { z0 + 0.06f, z1 - 0.06f })
                {
                    k.Box(steel, V(x - 0.06f, 0f, z - 0.06f), V(x + 0.06f, roof, z + 0.06f));
                }
                k.Box(chain, V(x - 0.01f, 1.4f, z0 + 0.12f), V(x + 0.01f, roof - 0.05f, z1 - 0.12f));
                k.Box(steel, V(x - 0.05f, 1.3f, z0 + 0.12f), V(x + 0.05f, 1.4f, z1 - 0.12f));
                k.Box(plate, V(x - 0.02f, 0f, z0 + 0.12f), V(x + 0.02f, 1.3f, z1 - 0.12f));
            }
            k.Box(chain, V(x0 + 0.12f, 1.4f, z1 - 0.01f), V(x1 - 0.12f, roof - 0.05f, z1 + 0.01f));
            k.Box(plate, V(x0 + 0.12f, 0f, z1 - 0.02f), V(x1 - 0.12f, 1.4f, z1 + 0.02f));
            k.Collider(V(x0, 0f, z1 - 0.05f), V(x1, roof, z1 + 0.05f));
            k.Box(hazard, V(x0, 0f, z0 - 0.02f), V(x1, 0.12f, z0 + 0.04f));
            // cabos de aço subindo do teto
            foreach (float x in new[] { -0.3f, 0.3f })
            {
                k.Box(steel, V(x - 0.02f, roof + 0.15f, Depth / 2f - 0.02f), V(x + 0.02f, roof + 60f, Depth / 2f + 0.02f));
            }
            // luz da cabine
            k.Box(steel, V(-0.3f, roof - 0.08f, Depth / 2f - 0.6f), V(0.3f, roof, Depth / 2f + 0.6f));
            k.Box(tube, V(-0.08f, roof - 0.13f, Depth / 2f - 0.5f), V(0.08f, roof - 0.08f, Depth / 2f + 0.5f));
            k.Spot(V(0f, roof - 0.2f, Depth / 2f), Vector3.down, new Color(1f, 0.95f, 0.85f), 700f, 8f, 160f, false);
            k.Point(V(0f, roof - 0.5f, Depth / 2f), new Color(1f, 0.95f, 0.85f), 60f, 5f, false);
            // painel da alavanca na parede direita (altura do jogador)
            k.Box(steel, V(x1 - 0.22f, 1.2f, z1 - 1.4f), V(x1 - 0.02f, 2.15f, z1 - 0.6f));
            k.Box(yellow, V(x1 - 0.34f, 1.45f, z1 - 1.05f), V(x1 - 0.22f, 2.0f, z1 - 0.95f));
            k.Box(hazard, V(x1 - 0.225f, 1.22f, z1 - 1.38f), V(x1 - 0.22f, 1.4f, z1 - 0.62f));
            k.Label(upDown == "down" ? "DOWN" : "UP", V(x1 - 0.225f, 2.06f, z1 - 1.0f), Vector3.left, 0.42f, ink, 600 + Id, wear: 0.06f);
            k.Flush(Id == 0 ? "LiftCarTop" : "LiftCarBottom");
            lever = DrillFx.Trigger(car, "BowserMod.LiftLever", V(x1 - 0.35f, 1.7f, z1 - 1.0f), V(0.6f, 1.0f, 0.9f), 0.8f, Pull);
            lever.interactable = true;
            lever.hoverTip = $"Go {upDown} : [E]";
            lever.disabledHoverTip = "[ The lift is moving ]";
        }

        /// <summary>A grade da entrada (na parada, não na cabine): sobe para abrir.</summary>
        private void BuildGate(FacilityKit main)
        {
            var g = main.Part(Id == 0 ? "LiftGateTop" : "LiftGateBottom", Vector3.zero);
            g.Root.SetParent(transform, false);
            var yellow = g.Mat("YellowSteel", new Color(0.77f, 0.56f, 0.3f));
            for (float x = -Half + 0.12f; x <= Half - 0.1f; x += 0.22f)
            {
                g.Box(yellow, V(x - 0.02f, 0.05f, -0.2f), V(x + 0.02f, GateTop, -0.16f));
            }
            foreach (float y in new[] { 0.05f, 1.1f, 2.2f, GateTop - 0.08f })
            {
                g.Box(yellow, V(-Half + 0.1f, y, -0.21f), V(Half - 0.1f, y + 0.08f, -0.15f));
            }
            g.Collider(V(-Half + 0.1f, 0f, -0.23f), V(Half - 0.1f, GateTop, -0.13f));
            g.Flush(Id == 0 ? "LiftGateTop" : "LiftGateBottom");
            gate = g.Root;
        }

        private void BuildAudio()
        {
            motorClip = DrillFx.FirstClip("HangarDoorOpening", "GarageDoorSlide1", "GarageDoorMove", "Cruiser_EngineRun");
            clankClip = DrillFx.FirstClip("HangarDoorShut", "MetalDoorShut1", "SteelDoorClose1New", "GarageDoorSlam");
            chimeClip = DrillFx.FirstClip("ShipDoorOpenPressurize", "DoorUnlock", "LockPickerFinish");
            motor = DrillFx.Source(car, car.TransformPoint(V(0f, 2f, Depth / 2f)), 30f, true);
            clank = DrillFx.Source(transform, transform.TransformPoint(V(0f, 1.6f, 0f)), 30f, false);
        }

        // ------------------------------------------------------------------ uso

        /// <summary>O jogador está dentro da cabine (no quadro da cabine com a origem em <paramref name="carWorld"/>)?</summary>
        private bool InCar(PlayerControllerB p, Vector3 carWorld)
        {
            if (p == null || p.isPlayerDead || car == null)
            {
                return false;
            }
            var l = Quaternion.Inverse(car.rotation) * (p.transform.position - carWorld);
            return l.x > -Half && l.x < Half && l.z > 0.05f && l.z < Depth && l.y > -0.7f && l.y < GateTop + 0.3f;
        }

        public bool Contains(PlayerControllerB p) => InCar(p, car.position);

        /// <summary>Ponto (mundo) dentro da cabine, para quem precisa chegar sem viagem.</summary>
        public Vector3 ArrivalPoint(int slot)
        {
            float x = ((slot % 3) - 1) * 1.1f;
            float z = Depth - 1.4f - (slot / 3 % 2) * 1.3f;
            return car.TransformPoint(V(x, 0.05f, z));
        }

        public float ArrivalYaw => (transform.rotation * Quaternion.Euler(0f, 180f, 0f)).eulerAngles.y;

        private void Pull(PlayerControllerB p)
        {
            if (Riding)
            {
                return;
            }
            byte id = Id;
            Net.ToHost("DLiftUp", w => w.WriteValueSafe(id));
        }

        private void SetCar(float y)
        {
            carY = y;
        }

        private void LateUpdate()
        {
            car.localPosition = V(0f, carY, 0f);
            var now = car.position;
            var delta = now - lastCarWorld;
            if (delta.sqrMagnitude > 1e-8f)
            {
                // leva o jogador local junto (o controlador de personagem não anda com o chão sozinho);
                // o mesmo jeito do TeleportPlayer do jogo: desliga o controlador, move, liga
                var p = PlayerWarp.Local;
                if (InCar(p, lastCarWorld))
                {
                    p.thisController.enabled = false;
                    p.transform.position += delta;
                    p.thisController.enabled = true;
                    p.fallValue = 0f;
                    p.fallValueUncapped = 0f;
                }
            }
            lastCarWorld = now;
        }

        private void Update()
        {
            if (rideRunning && !Riding)
            {
                // viagem presa: devolve as duas cabines às paradas, abre as grades e libera a alavanca
                rideRunning = false;
                hostBusyUntil = 0f;
                foreach (var l in lifts)
                {
                    if (l != null)
                    {
                        l.Snap(0f);
                        l.Gate(true);
                    }
                }
                Plugin.Log.LogWarning("Freight lift: a ride got stuck (interrupted); both cars reset to their stops.");
            }
            gateOpen = Mathf.MoveTowards(gateOpen, gateTarget, Time.deltaTime / GateSeconds);
            if (gate != null)
            {
                // aberta, sobe inteira para dentro da parede acima da entrada (antes as barras ficavam penduradas no vão)
                gate.localPosition = V(0f, Mathf.SmoothStep(0f, 1f, gateOpen) * (GateTop + 0.75f), 0f);
            }
            if (lever != null)
            {
                lever.interactable = !Riding && Mathf.Abs(carY) < 0.05f;
            }
            if (lamp != null)
            {
                var m = Riding ? lampWait : lampGo;
                if (lamp.sharedMaterial != m)
                {
                    lamp.sharedMaterial = m;
                    if (lampLight != null)
                    {
                        lampLight.SetColor(Riding ? new Color(1f, 0.45f, 0.08f) : new Color(0.2f, 1f, 0.35f));
                    }
                }
            }
            DrillFx.Loop(motor, motorClip, carMoving ? 0.75f : 0f, Id == 0 ? 0.7f : 0.8f);
        }

        private void Gate(bool open)
        {
            if (gateTarget != (open ? 1f : 0f))
            {
                gateTarget = open ? 1f : 0f;
                DrillFx.Once(clank, open ? chimeClip : clankClip, 0.75f);
            }
        }

        /// <summary>Põe a cabine numa altura na hora (sem levar ninguém junto: quem não está vendo não percebe).</summary>
        private void Snap(float y)
        {
            StopAllCoroutines();
            carMoving = false;
            SetCar(y);
            car.localPosition = V(0f, y, 0f);
            lastCarWorld = car.position;
        }

        // ------------------------------------------------------------------ viagem

        /// <summary>Move a cabine de y0 até y1 (velocidade de cruzeiro, com arrancada e freada suaves de ~0,6 s).</summary>
        private IEnumerator Move(float y0, float y1, float speed, bool shake)
        {
            float dist = Mathf.Abs(y1 - y0);
            float ramp = 0.6f;
            float seconds = dist / speed + ramp;
            float t = 0f;
            carMoving = true;
            while (t < seconds)
            {
                t += Time.deltaTime;
                // perfil trapezoidal: acelera em "ramp", velocidade constante, freia em "ramp"
                float v = speed;
                float a = v / ramp;
                float s;
                if (t < ramp)
                {
                    s = 0.5f * a * t * t;
                }
                else if (t < seconds - ramp)
                {
                    s = 0.5f * v * ramp + v * (t - ramp);
                }
                else
                {
                    float r = Mathf.Max(0f, seconds - t);
                    s = dist - 0.5f * a * r * r;
                }
                SetCar(Mathf.Lerp(y0, y1, dist > 0f ? Mathf.Clamp01(s / dist) : 1f));
                if (shake && InCar(PlayerWarp.Local, car.position) && Random.value < Time.deltaTime * 0.4f)
                {
                    HUDManager.Instance.ShakeCamera(ScreenShakeType.Small);
                }
                yield return null;
            }
            SetCar(y1);
            carMoving = false;
        }

        /// <summary>Quem está na cabine <paramref name="from"/> passa para a cabine <paramref name="to"/>, na mesma posição relativa.</summary>
        private static void Transfer(FreightLift from, FreightLift to, bool inside)
        {
            var p = PlayerWarp.Local;
            if (from == null || to == null || !from.Contains(p))
            {
                return;
            }
            var local = Quaternion.Inverse(from.car.rotation) * (p.transform.position - from.car.position);
            var pos = to.car.position + to.car.rotation * local;
            float yaw = p.transform.eulerAngles.y + (to.car.rotation.eulerAngles.y - from.car.rotation.eulerAngles.y);
            PlayerWarp.WarpLocal(pos + Vector3.up * 0.02f, yaw, toArena: false, inside: inside);
            to.lastCarWorld = to.car.position;
            Plugin.Log.LogInfo($"Freight lift: {p.playerUsername} rode {from.upDown} (lift {from.Id} -> {to.Id}).");
        }

        private static IEnumerator RideDown()
        {
            if (Riding)
            {
                yield break;
            }
            if (rideRunning)
            {
                Plugin.Log.LogWarning("Freight lift: the previous ride never finished (interrupted); starting over.");
            }
            rideRunning = true;
            rideStarted = Time.time;
            var top = Get(0);
            if (top != null && top.Contains(PlayerWarp.Local))
            {
                // as profundezas começam a ser montadas agora: o poço e a sala do elevador na hora, o resto aos poucos
                DepthsManager.EnsureStarted();
            }
            var bottom = Get(1);
            top?.Gate(false);
            if (bottom != null)
            {
                // a cabine de baixo sobe vazia para buscar (quem está lá embaixo vê ela subir)
                bottom.Gate(false);
                bottom.StopAllCoroutines();
                bottom.StartCoroutine(bottom.Move(bottom.carY, DepthsShaft, 12f, false));
            }
            yield return new WaitForSeconds(GateSeconds + 1.2f);
            if (top != null && top.Contains(PlayerWarp.Local))
            {
                // entrou enquanto a grade fechava: também vai
                DepthsManager.EnsureStarted();
            }
            if (top != null)
            {
                yield return top.StartCoroutine(top.Move(0f, -CompanyDrop, Cruise, true));
            }
            bottom = Get(1);
            if (bottom != null)
            {
                bottom.Snap(DepthsShaft);
                Transfer(top, bottom, inside: true);
                if (top != null)
                {
                    top.StartCoroutine(top.ReturnHome(2.5f));
                }
                // desce; se as profundezas ainda não terminaram, espera um pouco antes do fim
                yield return bottom.StartCoroutine(bottom.Move(DepthsShaft, 6f, Cruise, true));
                float wait = 0f;
                while (DepthsManager.Instance != null && !DepthsManager.Instance.Complete && wait < 20f)
                {
                    wait += Time.deltaTime;
                    yield return null;
                }
                yield return bottom.StartCoroutine(bottom.Move(6f, 0f, Cruise * 0.6f, true));
                bottom.Gate(true);
                if (bottom.Contains(PlayerWarp.Local))
                {
                    DepthsManager.OnLocalArrived();
                    HUDManager.Instance.ShakeCamera(ScreenShakeType.Small);
                }
            }
            else if (top != null)
            {
                // ninguém daqui desceu: a cabine de cima volta
                yield return new WaitForSeconds(DepthsShaft / Cruise);
                yield return top.StartCoroutine(top.Move(top.carY, 0f, Cruise, false));
                top.Gate(true);
            }
            Finish();
        }

        private static IEnumerator RideUp()
        {
            if (Riding)
            {
                yield break;
            }
            if (rideRunning)
            {
                Plugin.Log.LogWarning("Freight lift: the previous ride never finished (interrupted); starting over.");
            }
            rideRunning = true;
            rideStarted = Time.time;
            var bottom = Get(1);
            var top = Get(0);
            bottom?.Gate(false);
            if (top != null)
            {
                // a cabine de cima desce no fosso para receber quem sobe
                top.Gate(false);
                top.StopAllCoroutines();
                top.StartCoroutine(top.Move(top.carY, -CompanyDrop, Cruise, false));
            }
            yield return new WaitForSeconds(GateSeconds + 1.2f);
            if (bottom != null)
            {
                yield return bottom.StartCoroutine(bottom.Move(0f, DepthsShaft, Cruise, true));
            }
            else
            {
                yield return new WaitForSeconds(DepthsShaft / Cruise + 0.6f);
            }
            if (top != null)
            {
                top.Snap(-CompanyDrop);
                Transfer(bottom, top, inside: false);
                bottom?.StartCoroutine(bottom.ReturnHome(3f));
                yield return top.StartCoroutine(top.Move(-CompanyDrop, 0f, Cruise, true));
                top.Gate(true);
            }
            Finish();
        }

        /// <summary>Cabine vazia volta para a parada dela e abre a grade.</summary>
        private IEnumerator ReturnHome(float delay)
        {
            yield return new WaitForSeconds(delay);
            yield return Move(carY, 0f, Id == 1 ? 12f : Cruise, false);
            Gate(true);
        }

        private static void Finish()
        {
            rideRunning = false;
            if (Net.IsHost)
            {
                hostBusyUntil = Mathf.Min(hostBusyUntil, Time.time + Cooldown);
            }
        }

        private void OnDestroy()
        {
            if (Id < lifts.Length && lifts[Id] == this)
            {
                lifts[Id] = null;
            }
        }
    }
}

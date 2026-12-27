using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine.Rendering.HighDefinition;
using BowserMod.Assets;
using BowserMod.Items;
using BowserMod.World;
using UnityEngine;
using UnityEngine.SceneManagement;
using Faces = BowserMod.Company.FacilityKit.Faces;

namespace BowserMod.Company
{
    /// <summary>
    /// A instalação escondida atrás da parede da Company, montada quando a broca abre o buraco.
    ///
    /// O túnel termina num paredão de concreto com o primeiro portão (duas folhas de aço que correm para dentro do
    /// paredão) e, ao lado, a fechadura da chave do Bowser: com a chave na mão, segura [E]; a chave entra, gira, fica
    /// presa ali para sempre e o portão abre. Depois vem uma antessala e o corredor do bloco de celas C (C-01 a C-12,
    /// trancadas e vazias por enquanto), com passarelas, canos, luzes frias e lâmpadas vermelhas, terminando na
    /// persiana Q-2, lacrada (o próximo portão).
    ///
    /// Tudo no espaço do quadro desta raiz: x = direita, y = para cima a partir do chão do túnel, z = para a frente a
    /// partir da face da parede da Company.
    /// </summary>
    internal class HiddenFacility : MonoBehaviour
    {
        public static HiddenFacility Instance { get; private set; }

        // primeiro portão, no paredão (face em z = G)
        private const float GateHalf = 1.5f, GateTop = 3.6f, LeafWidth = 1.56f, LeafTravel = 1.62f;
        private const float BulkFront = 0.25f, BulkSlot = 0.5f, BulkDepth = 0.8f;
        private const float LockX = 2.4f, LockY = 1.4f, LockFace = 0.262f;
        private const float KeyLength = 0.45f, KeyInsert = 0.12f;
        // antessala e corredor das celas
        private const float VestHalf = 2.2f, VestTop = 4.2f, VestLength = 2.9f;
        private const float HallHalf = 4.6f, HallTop = 9.5f, Wall = 0.3f, Spacing = 4.6f, HallLength = 31.5f;
        private const int CellsPerSide = 6;
        // portas das celas do tamanho das portas do jogo (StandardDoorSize: 1,64 x 3,22 m)
        private const float DoorHalf = 0.82f, DoorTop = 3.2f, CellTop = 3.9f;
        // passarelas como as do porão do jogo: 2,5 m de largura, corrimão de 1,6 m
        private const float CatwalkY = 5f, CatwalkWidth = 2.5f, RailHeight = 1.6f;
        // luzes (candelas; as luminárias do porão do jogo têm 1500, mas aqui a neblina estourava)
        private const float TubeCandela = 400f, RedCandela = 30f;

        private static readonly Color Ink = new Color(0.82f, 0.8f, 0.74f);
        private static readonly Color Yellow = new Color(0.86f, 0.72f, 0.3f);
        private static readonly Color Red = new Color(1f, 0.12f, 0.06f);
        private static readonly Color Cold = new Color(0.82f, 0.9f, 1f);

        private FacilityKit kit;
        private float G, V1, E, zLeaf;
        private Material concrete, darkConcrete, cellConcrete, steel, rusty, door, grate, subfloor, yellow, yellowPipe, bars, cage, corrugated,
            brass, rubber, crate, hazard, paint, redGlass, tube, screenGreen, screenTeal, ledRed, black;

        private Transform leftLeaf, rightLeaf, keyPivot;
        private GameObject keyModel;
        private Renderer lockLamp;
        private Material lampRed, lampGreen;
        private InteractTrigger lockTrigger, gateTrigger;
        private ScanNodeProperties gateScan;
        private AudioSource gateAudio, motorAudio, lockAudio, ambience;
        private AudioClip insertClip, unlockClip, hissClip, motorClip, slamClip, ambienceClip;

        private bool open, animating;
        private float animClock, leaf, keyTurn;

        // persiana Q-2: inteira ou arrombada por uma explosão (portão 1 do CompanyFacility)
        private GameObject shutterIntact, shutterBlown, beyondQ2;
        private InteractTrigger shutterTrigger;
        private ScanNodeProperties shutterScan;
        private AudioSource shutterAudio;
        private AudioClip shutterBlastClip;
        private bool blown;

        // alarme depois da Q-2: luzes frias apagando do portão para a Q-2, vermelhas pulsando devagar, buzina, batidas nas celas
        private readonly List<HDAdditionalLightData> tubeLights = new List<HDAdditionalLightData>();
        private readonly List<(HDAdditionalLightData light, float baseIntensity)> redLights = new List<(HDAdditionalLightData, float)>();
        private readonly Dictionary<HDAdditionalLightData, float> tubeBase = new Dictionary<HDAdditionalLightData, float>();
        private AudioSource hornHall, hornLift, bangSource;
        private AudioClip hornClip;
        private AudioClip[] bangClips;
        private float alarmClock, nextHorn, nextBang;
        private int tubesOut;
        private bool alarmLive;

        /// <summary>Camada e tag do chão da Company (as profundezas usam as mesmas).</summary>
        public int KitLayer { get; private set; }
        public string KitTag { get; private set; }

        /// <summary>Onde fica a fechadura do portão (para o host conferir a distância de quem usa).</summary>
        public Vector3 LockWorld(int gate) => transform.TransformPoint(new Vector3(LockX, LockY, G - LockFace));

        public static HiddenFacility Build(Transform parent, Scene scene, Vector3 floorOrigin, Vector3 dir, float gateZ, int layer, string tag)
        {
            var go = new GameObject("BowserMod.HiddenFacility");
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(floorOrigin, Quaternion.LookRotation(dir, Vector3.up));
            var f = go.AddComponent<HiddenFacility>();
            f.Init(scene, gateZ, layer, tag);
            return f;
        }

        private static Vector3 V(float x, float y, float z) => new Vector3(x, y, z);

        private void Init(Scene scene, float gateZ, int layer, string tag)
        {
            G = gateZ;
            KitLayer = layer;
            KitTag = tag;
            zLeaf = G + (BulkFront + BulkSlot) / 2f;
            V1 = G + BulkDepth + VestLength;
            E = V1 + HallLength;
            kit = new FacilityKit(transform, scene, layer, tag);
            Materials();
            Section("bulkhead", BuildBulkhead);
            Section("gate", BuildGate);
            Section("lock", BuildLock);
            Section("vestibule", BuildVestibule);
            Section("hall", BuildHall);
            Section("cells", BuildCells);
            Section("catwalks", BuildCatwalks);
            Section("ceiling", BuildCeiling);
            Section("end", BuildEnd);
            Section("props", BuildProps);
            int parts = kit.Flush("Facility").Count;
            BuildAudio();
            BuildTriggers();
            Instance = this;

            open = CompanyFacility.GateOpen(0);
            if (open)
            {
                SetOpenNow();
            }
            Apply();
            blown = CompanyFacility.GateOpen(CompanyFacility.GateQ2);
            SetShutter(blown);
            Plugin.Log.LogInfo($"Company facility: built ({parts} meshes; gate {G:0.0} m behind the wall face, cell block {HallLength:0} m long; gate 1 {(open ? "open" : "locked")}).");
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }
        }

        private static void Section(string name, Action build)
        {
            try
            {
                build();
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Company facility: could not build the {name}: {e}");
            }
        }

        private void Materials()
        {
            concrete = kit.Mat("Cement1", new Color(0.5f, 0.5f, 0.48f), 0.55f);
            darkConcrete = kit.Mat("Cement1", new Color(0.5f, 0.5f, 0.48f), 0.36f);
            cellConcrete = kit.Mat("Cement1", new Color(0.5f, 0.5f, 0.48f), 0.28f);
            steel = kit.TexMat("TexSteel", "TexturesCom_Metal_GalvanizedSteel_Old_512_albedo", new Color(0.36f, 0.37f, 0.39f), new Vector2(0.45f, 0.45f), "DarkSteel");
            rusty = kit.TexMat("TexRust", "RustedMetalAlbedo", new Color(0.75f, 0.68f, 0.64f), new Vector2(0.55f, 0.55f), "RustySteel");
            door = kit.Mat("DoorMetal", new Color(0.6f, 0.6f, 0.62f), 0.75f);
            grate = kit.Mat("CatwalkGrate", new Color(0.45f, 0.45f, 0.45f));
            subfloor = kit.TexMat("TexTread", "MetalTreadplateAlbedo", new Color(0.32f, 0.32f, 0.33f), new Vector2(0.6f, 0.6f), "TreadplateStairs");
            yellow = kit.Mat("YellowSteel", new Color(0.77f, 0.56f, 0.3f));
            yellowPipe = kit.TexMat("TexYellowPipe", "TexturesCom_Metal_SteelBattered_512_albedo", new Color(1f, 0.78f, 0.22f), new Vector2(0.7f, 0.7f), "YellowSteel");
            bars = kit.Mat("SteelBar", new Color(0.38f, 0.38f, 0.38f));
            cage = kit.Mat("LampGrating", new Color(0.48f, 0.48f, 0.48f));
            corrugated = kit.Mat("CorrugatedPlate", new Color(0.5f, 0.42f, 0.38f), 0.6f);
            brass = kit.Mat("Brass", new Color(0.7f, 0.55f, 0.25f));
            rubber = kit.Mat("BlackRubber", new Color(0.05f, 0.05f, 0.05f));
            crate = kit.Mat("DirtySmoothSteel", new Color(0.5f, 0.48f, 0.46f), 0.7f);
            hazard = kit.Textured("Hazard", Stencil.Hazard(), false, new Vector2(2.2f, 2.2f));
            paint = kit.Plain("FloorPaint", new Color(0.72f, 0.72f, 0.68f));
            black = kit.Plain("Keyhole", new Color(0.02f, 0.02f, 0.02f));
            redGlass = kit.Glow("RedLamp", new Color(0.85f, 0.08f, 0.04f));
            tube = kit.Glow("Tube", new Color(0.95f, 1f, 1.05f));
            screenGreen = kit.GlowTex("ScreenStatus", ScreenTex.Get(ScreenTex.Kind.Status, 0), 0.9f);
            screenTeal = kit.GlowTex("ScreenMap", ScreenTex.Get(ScreenTex.Kind.Map, 1), 0.9f);
            ledRed = kit.Glow("Led", new Color(1.3f, 0.08f, 0.05f));
            lampRed = kit.Glow("LockRed", new Color(1.5f, 0.1f, 0.05f));
            lampGreen = kit.Glow("LockGreen", new Color(0.12f, 1.4f, 0.25f));
        }

        private float DoorZ(int i) => V1 + 0.5f + Spacing * (i + 0.5f);

        private float PilasterZ(int k) => V1 + 0.5f + Spacing * k;

        // ------------------------------------------------------------------ paredão e portão

        private void BuildBulkhead()
        {
            const float x = 7f, top = 9f, bottom = -0.6f;
            float zA = G, zB = G + BulkFront, zC = G + BulkSlot, zD = G + BulkDepth;
            // camada da frente e de trás, com o vão do portão
            foreach (var (z0, z1) in new[] { (zA, zB), (zC, zD) })
            {
                kit.Solid(concrete, V(-x, bottom, z0), V(-GateHalf, top, z1));
                kit.Solid(concrete, V(GateHalf, bottom, z0), V(x, top, z1));
                kit.Solid(concrete, V(-GateHalf, GateTop, z0), V(GateHalf, top, z1));
                kit.Solid(concrete, V(-GateHalf, bottom, z0), V(GateHalf, 0f, z1));
            }
            // entre as camadas: o trilho onde as folhas correm, fechado em volta
            kit.Solid(concrete, V(-x, GateTop + 0.15f, zB), V(x, top, zC));
            kit.Solid(concrete, V(-x, bottom, zB), V(-3.4f, GateTop + 0.15f, zC));
            kit.Solid(concrete, V(3.4f, bottom, zB), V(x, GateTop + 0.15f, zC));
            kit.Solid(concrete, V(-3.4f, bottom, zB), V(3.4f, 0f, zC));

            // batentes de aço dos dois lados, verga com faixas de perigo
            foreach (var (z0, z1) in new[] { (zA - 0.15f, zA), (zD, zD + 0.15f) })
            {
                kit.Solid(steel, V(-1.8f, 0f, z0), V(-GateHalf, GateTop, z1));
                kit.Solid(steel, V(GateHalf, 0f, z0), V(1.8f, GateTop, z1));
                kit.Box(hazard, V(-1.8f, GateTop, z0), V(1.8f, GateTop + 0.3f, z1));
            }
            kit.Box(hazard, V(-GateHalf, -0.02f, zA - 0.6f), V(GateHalf, 0.009f, zA), Faces.PY);

            // placa acima do portão e as lâmpadas vermelhas dos cantos
            kit.Box(steel, V(-1.35f, GateTop + 0.4f, zA - 0.06f), V(1.35f, GateTop + 0.85f, zA));
            kit.Label("RESTRICTED", V(0f, GateTop + 0.625f, zA - 0.064f), Vector3.back, 2.4f, Yellow, 11);
            RedLamp(V(-1.65f, GateTop + 0.5f, zA), Vector3.back);
            RedLamp(V(1.65f, GateTop + 0.5f, zA), Vector3.back);
            kit.Point(V(0f, GateTop + 0.1f, zA - 0.9f), Red, 25f, 7f, false);
        }

        private void BuildGate()
        {
            var l = kit.Part("GateLeafL", V(0f, 0f, zLeaf));
            var r = kit.Part("GateLeafR", V(0f, 0f, zLeaf));
            var label = kit.LabelMaterial("BLOCK C", Ink, 21);
            Leaf(l, -1f, label);
            Leaf(r, 1f, label);
            leftLeaf = l.Root;
            rightLeaf = r.Root;
            l.Flush("GateL");
            r.Flush("GateR");
        }

        /// <summary>Uma folha do portão (s = -1 esquerda, +1 direita), no espaço dela: a emenda em x = 0.</summary>
        private void Leaf(FacilityKit k, float s, Material label)
        {
            float x0 = s > 0f ? -0.01f : -LeafWidth, x1 = s > 0f ? LeafWidth : 0.01f;
            k.Solid(door, V(x0, 0f, -0.1f), V(x1, GateTop + 0.08f, 0.1f));
            k.Box(hazard, V(x0 + 0.04f, 0.05f, -0.108f), V(x1 - 0.04f, 0.5f, -0.1f));
            k.Box(hazard, V(x0 + 0.04f, 0.05f, 0.1f), V(x1 - 0.04f, 0.5f, 0.108f));
            foreach (float fx in new[] { 0.35f, 0.95f, 1.45f })
            {
                float x = s * fx;
                k.Box(steel, V(x - 0.05f, 0.5f, -0.13f), V(x + 0.05f, GateTop, -0.1f));
                k.Box(steel, V(x - 0.05f, 0.5f, 0.1f), V(x + 0.05f, GateTop, 0.13f));
            }
            k.Box(steel, V(x0 + 0.04f, 1.95f, -0.125f), V(x1 - 0.04f, 2.05f, -0.1f));
            // "BLOCK C" atravessando as duas folhas, do lado do túnel
            const float w = 2.3f;
            float h = w / Stencil.Aspect("BLOCK C");
            k.Quad(label, V(s * w / 4f, 2.85f, -0.135f), Vector3.back, w / 2f, h, s < 0f ? new Rect(0f, 0f, 0.5f, 1f) : new Rect(0.5f, 0f, 0.5f, 1f));
        }

        private void BuildLock()
        {
            float zf = G;
            kit.Solid(steel, V(LockX - 0.25f, LockY - 0.4f, zf - 0.2f), V(LockX + 0.25f, LockY + 0.4f, zf));
            kit.Cylinder(brass, V(LockX, LockY, zf - 0.2f), V(LockX, LockY, zf - LockFace + 0.002f), 0.12f, 16, caps: true);
            kit.Box(black, V(LockX - 0.018f, LockY - 0.055f, zf - LockFace - 0.002f), V(LockX + 0.018f, LockY + 0.055f, zf - LockFace + 0.002f));
            kit.Label("KEY", V(LockX, LockY - 0.3f, zf - 0.203f), Vector3.back, 0.22f, Yellow, 31, wear: 0.05f);

            var lamp = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Destroy(lamp.GetComponent<Collider>());
            lamp.name = "BowserMod.LockLamp";
            lamp.transform.SetParent(transform, false);
            lamp.transform.localPosition = V(LockX, LockY + 0.28f, zf - 0.215f);
            lamp.transform.localScale = V(0.07f, 0.07f, 0.04f);
            lockLamp = lamp.GetComponent<Renderer>();
            lockLamp.sharedMaterial = lampRed;
            lockLamp.allowOcclusionWhenDynamic = false;

            keyPivot = new GameObject("BowserMod.LockKey").transform;
            keyPivot.SetParent(transform, false);
            keyPivot.localPosition = V(LockX, LockY, zf - LockFace);
            keyPivot.gameObject.SetActive(false);
        }

        // ------------------------------------------------------------------ antessala e corredor

        private void Floor(float x0, float x1, float z0, float z1)
        {
            kit.Collider(V(x0, -0.3f, z0), V(x1, 0f, z1), kit.GrateTag);
            kit.Box(subfloor, V(x0, -0.3f, z0), V(x1, -0.25f, z1), Faces.PY);
            kit.Box(grate, V(x0, -0.02f, z0), V(x1, 0.002f, z1), Faces.PY);
        }

        private void BuildVestibule()
        {
            float z0 = G + BulkDepth, z1 = V1 - Wall;
            kit.Solid(concrete, V(-VestHalf - Wall, -0.3f, z0), V(-VestHalf, VestTop + Wall, z1));
            kit.Solid(concrete, V(VestHalf, -0.3f, z0), V(VestHalf + Wall, VestTop + Wall, z1));
            kit.Solid(darkConcrete, V(-VestHalf - Wall, VestTop, z0), V(VestHalf + Wall, VestTop + Wall, z1));
            Floor(-VestHalf, VestHalf, z0, V1);
            kit.Cylinder(rusty, V(-1.75f, VestTop - 0.18f, z0), V(-1.75f, VestTop - 0.18f, z1), 0.09f, 10);
            kit.Cylinder(rusty, V(-1.45f, VestTop - 0.14f, z0), V(-1.45f, VestTop - 0.14f, z1), 0.05f, 8);
            float zm = (z0 + z1) / 2f;
            CageLight(V(0f, VestTop, zm));
            tubeLights.Add(kit.Spot(V(0f, VestTop - 0.3f, zm), Vector3.down, new Color(1f, 0.93f, 0.82f), 180f, 7f, 140f, false));
        }

        private void BuildHall()
        {
            // parede do fundo, com a passagem da antessala
            float zb = V1 - Wall;
            kit.Solid(concrete, V(-HallHalf - Wall, -0.3f, zb), V(-VestHalf, HallTop, V1));
            kit.Solid(concrete, V(VestHalf, -0.3f, zb), V(HallHalf + Wall, HallTop, V1));
            kit.Solid(concrete, V(-VestHalf, VestTop, zb), V(VestHalf, HallTop, V1));
            kit.Box(steel, V(-VestHalf - 0.2f, 0f, V1), V(-VestHalf, VestTop, V1 + 0.1f));
            kit.Box(steel, V(VestHalf, 0f, V1), V(VestHalf + 0.2f, VestTop, V1 + 0.1f));
            kit.Box(hazard, V(-VestHalf - 0.2f, VestTop, V1), V(VestHalf + 0.2f, VestTop + 0.2f, V1 + 0.1f));
            RedLamp(V(0f, VestTop + 0.55f, V1), Vector3.forward);

            // paredes dos lados, com as portas das celas
            foreach (float s in new[] { 1f, -1f })
            {
                float xa = s > 0f ? HallHalf : -HallHalf - Wall, xb = xa + Wall;
                float z = V1;
                for (int i = 0; i < CellsPerSide; i++)
                {
                    float zc = DoorZ(i);
                    kit.Solid(concrete, V(xa, -0.3f, z), V(xb, HallTop, zc - DoorHalf));
                    kit.Solid(concrete, V(xa, DoorTop, zc - DoorHalf), V(xb, HallTop, zc + DoorHalf));
                    kit.Solid(concrete, V(xa, -0.3f, zc - DoorHalf), V(xb, 0f, zc + DoorHalf));
                    z = zc + DoorHalf;
                }
                kit.Solid(concrete, V(xa, -0.3f, z), V(xb, HallTop, E));
            }

            // chão: grade no meio, faixa de concreto junto às paredes, linhas pintadas
            Floor(-HallHalf, HallHalf, V1, E);
            kit.Box(darkConcrete, V(-HallHalf, -0.3f, V1), V(-4.3f, 0.003f, E), Faces.PY | Faces.PX);
            kit.Box(darkConcrete, V(4.3f, -0.3f, V1), V(HallHalf, 0.003f, E), Faces.PY | Faces.NX);
            foreach (float x in new[] { -1.7f, 1.7f })
            {
                kit.Box(paint, V(x - 0.035f, 0.002f, V1 + 0.3f), V(x + 0.035f, 0.007f, E - 0.9f), Faces.PY);
            }
            for (float z = V1 + 2.3f; z < E - 0.5f; z += 2.3f)
            {
                kit.Box(steel, V(-4.3f, 0f, z - 0.04f), V(4.3f, 0.004f, z + 0.04f), Faces.PY);
            }

            // pilares de aço, vigas do teto e as lâmpadas vermelhas
            for (int k = 0; k <= CellsPerSide; k++)
            {
                float zk = PilasterZ(k);
                foreach (float s in new[] { 1f, -1f })
                {
                    kit.Solid(steel, V(s * 4.25f, 0f, zk - 0.2f), V(s * HallHalf, HallTop - 0.5f, zk + 0.2f));
                    RedLamp(V(s * 4.25f, 3.6f, zk), V(-s, 0f, 0f));
                }
                kit.Box(steel, V(-HallHalf, HallTop - 0.5f, zk - 0.15f), V(HallHalf, HallTop, zk + 0.15f));
                if (k % 2 == 1)
                {
                    float s = k % 4 == 1 ? 1f : -1f;
                    var red = kit.Point(V(s * 3.9f, 3.6f, zk), Red, RedCandela, 7f, false);
                    redLights.Add((red, red.intensity));
                }
            }
        }

        private void BuildCells()
        {
            foreach (float s in new[] { 1f, -1f })
            {
                for (int i = 0; i < CellsPerSide; i++)
                {
                    float zc = DoorZ(i);
                    int number = s > 0f ? i + 1 : i + 1 + CellsPerSide;
                    CellDoor(s, zc, number);
                    // a cela (vazia por enquanto): sala escura atrás da porta, vista pela janelinha
                    float x0 = s * (HallHalf + Wall), x1 = s * (HallHalf + Wall + 3.6f);
                    kit.Box(cellConcrete, V(x0, 0f, zc - 1.9f), V(x1, CellTop, zc + 1.9f), Faces.All & ~(s > 0f ? Faces.NX : Faces.PX), inward: true);
                }
            }
        }

        private void CellDoor(float s, float zc, int number)
        {
            const float wf = HallHalf, h = DoorHalf, top = DoorTop;
            // batente saliente
            kit.Solid(steel, V(s * (wf - 0.12f), 0f, zc - h - 0.14f), V(s * wf, top + 0.14f, zc - h));
            kit.Solid(steel, V(s * (wf - 0.12f), 0f, zc + h), V(s * wf, top + 0.14f, zc + h + 0.14f));
            kit.Box(steel, V(s * (wf - 0.12f), top, zc - h), V(s * wf, top + 0.14f, zc + h));
            // folha recuada, com a janelinha gradeada na altura dos olhos
            const float w0 = 2.0f, w1 = 2.4f;
            float a = s * (wf + 0.08f), b = s * (wf + 0.2f);
            kit.Box(door, V(a, 0f, zc - h), V(b, w0, zc + h));
            kit.Box(door, V(a, w1, zc - h), V(b, top, zc + h));
            kit.Box(door, V(a, w0, zc - h), V(b, w1, zc - 0.22f));
            kit.Box(door, V(a, w0, zc + 0.22f), V(b, w1, zc + h));
            for (int j = -1; j <= 1; j++)
            {
                kit.Box(bars, V(s * (wf + 0.125f), w0, zc + 0.11f * j - 0.012f), V(s * (wf + 0.15f), w1, zc + 0.11f * j + 0.012f));
            }
            kit.Collider(V(a, 0f, zc - h), V(b, top, zc + h));
            kit.Box(steel, V(s * (wf + 0.02f), 1.35f, zc + 0.52f), V(s * (wf + 0.08f), 1.47f, zc + 0.66f));
            kit.Label($"C-{number:00}", V(s * (wf + 0.075f), 2.78f, zc), V(-s, 0f, 0f), 0.95f, Ink, 100 + number);
            // faixa de perigo e a caixinha com o led ao lado
            kit.Box(hazard, V(s * (wf - 0.01f), 0.02f, zc + h + 0.2f), V(s * wf, 1.1f, zc + h + 0.5f));
            kit.Box(steel, V(s * (wf - 0.1f), 1.5f, zc - h - 0.4f), V(s * wf, 1.85f, zc - h - 0.2f));
            kit.Box(ledRed, V(s * (wf - 0.104f), 1.72f, zc - h - 0.33f), V(s * (wf - 0.1f), 1.78f, zc - h - 0.27f));
        }

        private void BuildCatwalks()
        {
            float zEnd = E - CatwalkWidth;
            float inner = HallHalf - CatwalkWidth;
            foreach (float s in new[] { 1f, -1f })
            {
                float xi = s * inner, xo = s * HallHalf;
                kit.Box(grate, V(xi, CatwalkY - 0.08f, V1), V(xo, CatwalkY, zEnd), Faces.PY | Faces.NY);
                kit.Collider(V(xi, CatwalkY - 0.12f, V1), V(xo, CatwalkY, zEnd), kit.GrateTag);
                kit.Box(steel, V(xi, CatwalkY - 0.3f, V1), V(xi + s * 0.12f, CatwalkY, zEnd));
                kit.Box(steel, V(xo - s * 0.12f, CatwalkY - 0.22f, V1), V(xo, CatwalkY, zEnd));
                for (int k = 0; k <= CellsPerSide; k++)
                {
                    float zk = PilasterZ(k);
                    if (zk > zEnd)
                    {
                        continue;
                    }
                    kit.Beam(steel, V(s * 4.25f, CatwalkY - 1.1f, zk), V(xi + s * 0.2f, CatwalkY - 0.28f, zk), 0.1f);
                }
                Railing(V(xi + s * 0.06f, CatwalkY, V1), V(xi + s * 0.06f, CatwalkY, zEnd));
            }
            // passarela de lado a lado no fim, na frente da sala de controle
            kit.Box(grate, V(-HallHalf, CatwalkY - 0.08f, zEnd), V(HallHalf, CatwalkY, E), Faces.PY | Faces.NY);
            kit.Collider(V(-HallHalf, CatwalkY - 0.12f, zEnd), V(HallHalf, CatwalkY, E), kit.GrateTag);
            kit.Box(steel, V(-inner, CatwalkY - 0.3f, zEnd), V(inner, CatwalkY, zEnd + 0.12f));
            Railing(V(-inner, CatwalkY, zEnd + 0.06f), V(inner, CatwalkY, zEnd + 0.06f));
        }

        /// <summary>Corrimão amarelo de a até b (no nível do piso da passarela), com colisão.</summary>
        private void Railing(Vector3 a, Vector3 b)
        {
            var d = b - a;
            var side = Vector3.Cross(Vector3.up, d.normalized);
            int n = Mathf.Max(1, Mathf.CeilToInt(d.magnitude / 1.8f));
            for (int i = 0; i <= n; i++)
            {
                var p = a + d * ((float)i / n);
                kit.Box(yellow, p + V(-0.03f, 0f, -0.03f), p + V(0.03f, RailHeight, 0.03f));
            }
            kit.Beam(yellow, a + Vector3.up * RailHeight, b + Vector3.up * RailHeight, 0.07f);
            kit.Beam(yellow, a + Vector3.up * (RailHeight * 0.52f), b + Vector3.up * (RailHeight * 0.52f), 0.05f);
            kit.Box(yellow, a - side * 0.015f, b + side * 0.015f + Vector3.up * 0.14f);
            kit.Collider(a - side * 0.06f, b + side * 0.06f + Vector3.up * RailHeight);
        }

        private void BuildCeiling()
        {
            kit.Solid(darkConcrete, V(-HallHalf - Wall, HallTop, V1 - Wall), V(HallHalf + Wall, HallTop + Wall, E + Wall));
            // canos grandes do lado direito, com anéis amarelos nos pilares
            const float pa = 2.85f, ya = HallTop - 1.2f, ra = 0.3f;
            kit.Cylinder(rusty, V(pa, ya, V1), V(pa, ya, E), ra, 14);
            kit.Cylinder(yellowPipe, V(3.75f, ya + 0.25f, V1), V(3.75f, ya + 0.25f, E), 0.17f, 12);
            for (int k = 0; k <= CellsPerSide; k++)
            {
                float zk = PilasterZ(k);
                kit.Cylinder(yellow, V(pa, ya, zk - 0.06f), V(pa, ya, zk + 0.06f), ra + 0.04f, 14);
                kit.Box(steel, V(pa - 0.02f, ya + ra, zk - 0.02f), V(pa + 0.02f, HallTop - 0.5f, zk + 0.02f));
            }
            // calha de cabos do lado esquerdo
            float yt = HallTop - 1f;
            kit.Box(steel, V(-3.7f, yt, V1), V(-2.7f, yt + 0.05f, E));
            kit.Box(steel, V(-3.7f, yt + 0.05f, V1), V(-3.66f, yt + 0.15f, E));
            kit.Box(steel, V(-2.74f, yt + 0.05f, V1), V(-2.7f, yt + 0.15f, E));
            for (int c = 0; c < 3; c++)
            {
                float x = -3.45f + c * 0.25f;
                kit.Cylinder(rubber, V(x, yt + 0.09f, V1), V(x, yt + 0.09f, E), 0.035f, 6);
            }
            // luminárias frias penduradas no meio
            for (int i = 0; i < 4; i++)
            {
                float zf = V1 + 3.6f + 7.7f * i;
                Fixture(V(0f, HallTop - 2.4f, zf));
                tubeLights.Add(kit.Spot(V(0f, HallTop - 2.55f, zf), Vector3.down, Cold, TubeCandela, 15f, 150f, false));
            }
        }

        private void Fixture(Vector3 p)
        {
            kit.Box(steel, V(-0.2f, p.y + 0.02f, p.z - 1.0f), V(0.2f, p.y + 0.14f, p.z + 1.0f));
            kit.Box(tube, V(-0.13f, p.y - 0.03f, p.z - 0.92f), V(-0.07f, p.y + 0.02f, p.z + 0.92f));
            kit.Box(tube, V(0.07f, p.y - 0.03f, p.z - 0.92f), V(0.13f, p.y + 0.02f, p.z + 0.92f));
            foreach (float dz in new[] { -0.8f, 0.8f })
            {
                kit.Box(steel, V(-0.01f, p.y + 0.14f, p.z + dz - 0.01f), V(0.01f, HallTop, p.z + dz + 0.01f));
            }
        }

        private void CageLight(Vector3 ceiling)
        {
            kit.Box(steel, ceiling + V(-0.22f, -0.08f, -0.22f), ceiling + V(0.22f, 0f, 0.22f));
            kit.Box(tube, ceiling + V(-0.1f, -0.2f, -0.1f), ceiling + V(0.1f, -0.08f, 0.1f));
            kit.Box(cage, ceiling + V(-0.13f, -0.23f, -0.13f), ceiling + V(0.13f, -0.21f, 0.13f));
        }

        /// <summary>Lâmpada vermelha com grade, presa numa superfície (n = para fora da superfície, num eixo).</summary>
        private void RedLamp(Vector3 c, Vector3 n)
        {
            var t = Vector3.Cross(Vector3.up, n).normalized;
            void Ab(Material m, Vector3 center, float d0, float d1, float halfT, float y0, float y1)
            {
                var p0 = center + n * d0 - t * halfT;
                var p1 = center + n * d1 + t * halfT;
                p0.y = c.y + y0;
                p1.y = c.y + y1;
                kit.Box(m, p0, p1);
            }
            Ab(steel, c, 0f, 0.05f, 0.12f, -0.15f, 0.15f);
            Ab(redGlass, c, 0.05f, 0.19f, 0.07f, -0.1f, 0.1f);
            Ab(cage, c, 0.05f, 0.21f, 0.09f, 0.1f, 0.12f);
            Ab(cage, c, 0.05f, 0.21f, 0.09f, -0.12f, -0.1f);
            Ab(cage, c, 0.19f, 0.21f, 0.012f, -0.1f, 0.1f);
            Ab(cage, c + t * 0.085f, 0.05f, 0.21f, 0.008f, -0.1f, 0.1f);
            Ab(cage, c - t * 0.085f, 0.05f, 0.21f, 0.008f, -0.1f, 0.1f);
        }

        private void BuildEnd()
        {
            // parede do fim: vão da persiana embaixo e a janela da sala de controle em cima
            kit.Solid(concrete, V(-HallHalf - Wall, -0.3f, E), V(-2.6f, HallTop, E + Wall));
            kit.Solid(concrete, V(2.6f, -0.3f, E), V(HallHalf + Wall, HallTop, E + Wall));
            kit.Solid(concrete, V(-2.6f, 7.0f, E), V(2.6f, HallTop, E + Wall));
            kit.Solid(concrete, V(-2.6f, 3.4f, E), V(2.6f, 5.6f, E + Wall));
            kit.Solid(concrete, V(-2.6f, -0.3f, E), V(-2f, 3.4f, E + Wall));
            kit.Solid(concrete, V(2f, -0.3f, E), V(2.6f, 3.4f, E + Wall));
            kit.Solid(concrete, V(-2f, -0.3f, E), V(2f, 0f, E + Wall));

            // persiana Q-2 (o próximo portão): inteira e arrombada são peças separadas; o marco fica
            BuildShutterIntact();
            BuildShutterBlown();
            BuildBeyondQ2();
            kit.Solid(steel, V(-2.25f, 0f, E - 0.12f), V(-2f, 3.65f, E));
            kit.Solid(steel, V(2f, 0f, E - 0.12f), V(2.25f, 3.65f, E));
            kit.Box(steel, V(-2.3f, 3.4f, E - 0.45f), V(2.3f, 3.95f, E));
            kit.Box(hazard, V(-2f, -0.02f, E - 0.7f), V(2f, 0.009f, E), Faces.PY);
            RedLamp(V(-2.75f, 3.0f, E), Vector3.back);
            RedLamp(V(2.75f, 3.0f, E), Vector3.back);
            var q2Red = kit.Point(V(0f, 3.1f, E - 0.8f), Red, RedCandela * 1.2f, 8f, false);
            redLights.Add((q2Red, q2Red.intensity));

            // sala de controle atrás da janela (sem acesso): mesa, três monitores, luz fraca
            float zr = E + Wall;
            kit.Box(darkConcrete, V(-2.9f, 5.25f, zr), V(2.9f, 7.6f, zr + 2.2f), Faces.All & ~Faces.NZ, inward: true);
            kit.Box(steel, V(-2.75f, 5.5f, E - 0.08f), V(2.75f, 5.6f, E));
            kit.Box(steel, V(-2.75f, 7.0f, E - 0.08f), V(2.75f, 7.1f, E));
            kit.Box(steel, V(-2.75f, 5.6f, E - 0.08f), V(-2.6f, 7.0f, E));
            kit.Box(steel, V(2.6f, 5.6f, E - 0.08f), V(2.75f, 7.0f, E));
            foreach (float x in new[] { -0.9f, 0.9f })
            {
                kit.Box(steel, V(x - 0.04f, 5.6f, E - 0.04f), V(x + 0.04f, 7.0f, E));
            }
            // vidro invisível: da passarela não se entra na sala
            kit.Collider(V(-2.6f, 5.6f, E), V(2.6f, 7.0f, E + Wall));
            kit.Box(steel, V(-1.6f, 5.25f, zr + 1.55f), V(1.6f, 6.15f, zr + 2.15f));
            for (int m = -1; m <= 1; m++)
            {
                float x = m * 1f;
                kit.Box(steel, V(x - 0.28f, 6.2f, zr + 1.85f), V(x + 0.28f, 6.6f, zr + 1.93f));
                kit.Quad(screenTeal, V(x, 6.4f, zr + 1.845f), Vector3.back, 0.5f, 0.34f);
            }
            kit.Point(V(0f, 7.3f, zr + 1f), new Color(0.6f, 0.85f, 0.9f), 8f, 4f, false);
        }

        private void BuildShutterIntact()
        {
            var k = kit.Part("ShutterQ2", Vector3.zero);
            k.Solid(corrugated, V(-2f, 0f, E + 0.05f), V(2f, 3.45f, E + 0.13f));
            k.Box(hazard, V(-2f, 0f, E + 0.02f), V(2f, 0.22f, E + 0.05f));
            k.Label("Q-2", V(0f, 2.0f, E + 0.015f), Vector3.back, 1.4f, Ink, 41);
            k.Flush("ShutterQ2");
            shutterIntact = k.Root.gameObject;
        }

        /// <summary>
        /// O que sobra da persiana depois da explosão: a faixa de cima ainda presa no enrolador, lâminas rasgadas
        /// penduradas e dobradas para dentro, tocos nos trilhos e chapas amassadas caídas na passagem.
        /// </summary>
        private void BuildShutterBlown()
        {
            var k = kit.Part("ShutterQ2Blown", Vector3.zero);
            var rng = new System.Random(4242);
            float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);
            // faixa de cima, ainda inteira
            k.Box(corrugated, V(-2f, 2.95f, E + 0.05f), V(2f, 3.45f, E + 0.13f));
            // lâminas rasgadas penduradas da faixa, dobradas para dentro da passagem
            float x = -2f;
            while (x < 1.9f)
            {
                float w = R(0.35f, 0.7f);
                float x1 = Mathf.Min(2f, x + w);
                float len = R(0.35f, 1.3f);
                float bend = R(25f, 70f);
                var top = V((x + x1) / 2f, 2.95f, E + 0.09f);
                var rot = Quaternion.Euler(-bend, R(-12f, 12f), R(-8f, 8f));
                k.RotBox(corrugated, top + rot * V(0f, -len / 2f, 0f), rot, V(x1 - x - 0.04f, len, 0.06f));
                x = x1 + R(0.05f, 0.25f);
            }
            // tocos nos trilhos dos lados
            foreach (float s in new[] { -1f, 1f })
            {
                float y = 0f;
                while (y < 2.9f)
                {
                    float h = R(0.3f, 0.8f);
                    float wd = R(0.12f, 0.45f);
                    float xa = s < 0f ? -2f : 2f - wd, xb = s < 0f ? -2f + wd : 2f;
                    k.Box(corrugated, V(xa, y, E + 0.05f), V(xb, Mathf.Min(2.95f, y + h), E + 0.13f));
                    y += h + R(0.1f, 0.6f);
                }
            }
            // a faixa de perigo de baixo, arrancada e torta no chão
            k.RotBox(hazard, V(-0.6f, 0.06f, E + 0.9f), Quaternion.Euler(0f, 18f, 6f), V(2.6f, 0.06f, 0.2f));
            // chapas amassadas caídas na passagem (sem colisão: dá para passar por cima)
            for (int i = 0; i < 5; i++)
            {
                var c = V(R(-1.6f, 1.6f), 0.05f, E + Wall + R(0.4f, 4.5f));
                var rot = Quaternion.Euler(R(-8f, 8f), R(0f, 180f), R(-10f, 10f));
                k.RotBox(corrugated, c, rot, V(R(0.6f, 1.4f), 0.06f, R(0.3f, 0.7f)));
            }
            // fuligem no vão e no piso logo atrás
            k.Box(black, V(-2.1f, -0.01f, E - 0.15f), V(2.1f, 0.012f, E + Wall + 0.6f), Faces.PY);
            k.Flush("ShutterQ2Blown");
            shutterBlown = k.Root.gameObject;
        }

        /// <summary>
        /// Atrás da Q-2: uma passagem curta e escura (marcas de queimado, cabos soltos) que termina no elevador de carga
        /// para os níveis de baixo (FreightLift id 0). Só aparece depois da explosão.
        /// </summary>
        private void BuildBeyondQ2()
        {
            var k = kit.Part("BeyondQ2", Vector3.zero);
            const float half = FreightLift.Half, top = 5.1f, length = 6f;
            float z0 = E + Wall, z1 = z0 + length;
            k.Solid(darkConcrete, V(-half, -0.3f, z0), V(half, 0f, z1));
            k.Solid(darkConcrete, V(-half - Wall, -0.3f, z0), V(-half, top, z1));
            k.Solid(darkConcrete, V(half, -0.3f, z0), V(half + Wall, top, z1));
            k.Solid(darkConcrete, V(-half - Wall, top, z0), V(half + Wall, top + Wall, z1 - 0.35f));
            k.Box(hazard, V(-half, -0.02f, z1 - 1.0f), V(half, 0.006f, z1 - 0.35f), Faces.PY);
            // faixa pintada mostrando o caminho e setas de "siga"
            k.Box(paint, V(-0.05f, 0.002f, z0 + 0.3f), V(0.05f, 0.007f, z1 - 1.1f), Faces.PY);
            k.Cylinder(rusty, V(-half + 0.25f, top - 0.25f, z0), V(-half + 0.25f, top - 0.25f, z1 - 0.4f), 0.09f, 8);
            k.Cylinder(rubber, V(half - 0.3f, top - 0.2f, z0), V(half - 0.5f, 1.2f, z0 + 2.2f), 0.04f, 6);
            RedLamp(V(-half, 3.2f, z0 + 2.5f), Vector3.right);
            RedLamp(V(half, 3.2f, z0 + 2.5f), Vector3.left);
            var red = k.Point(V(0f, top - 0.4f, z0 + 2.5f), Red, RedCandela * 0.8f, 6f, false);
            redLights.Add((red, red.intensity));
            k.Flush("BeyondQ2");
            beyondQ2 = k.Root.gameObject;
            var lift = FreightLift.Build(kit, V(0f, 0f, z1), Quaternion.identity, 0);
            lift.transform.SetParent(beyondQ2.transform, true);
        }

        /// <summary>Host: uma explosão (qualquer uma: granada, ovo, míssil, mina) perto da Q-2, do lado do corredor?</summary>
        public bool BlastHits(Vector3 world, float damageRange)
        {
            var l = transform.InverseTransformPoint(world);
            if (l.z > E + 0.4f || l.z < E - 4f || Mathf.Abs(l.x) > 3f || l.y < -0.5f || l.y > 4.5f)
            {
                return false;
            }
            float reach = Mathf.Clamp(damageRange * 0.6f, 2f, 4f);
            return Vector3.Distance(l, V(0f, 1.7f, E)) <= reach;
        }

        private void SetShutter(bool isBlown, bool live = false)
        {
            if (shutterIntact != null)
            {
                shutterIntact.SetActive(!isBlown);
            }
            if (shutterBlown != null)
            {
                shutterBlown.SetActive(isBlown);
            }
            if (beyondQ2 != null)
            {
                beyondQ2.SetActive(isBlown);
            }
            if (shutterTrigger != null)
            {
                shutterTrigger.gameObject.SetActive(!isBlown);
            }
            if (shutterScan != null)
            {
                shutterScan.subText = isBlown ? "Blown open" : "Sealed. Weak enough to blow up";
            }
            SetAlarm(isBlown, live);
        }

        /// <summary>A explosão acabou de arrombar a Q-2 (ao vivo): troca as peças, poeira para os dois lados e o estrondo do metal.</summary>
        private void BlowShutterLive()
        {
            SetShutter(true, live: true);
            var c = transform.TransformPoint(V(0f, 1.6f, E));
            foreach (var facing in new[] { -transform.forward, transform.forward })
            {
                var dust = DrillFx.Dust(transform, c, facing);
                var main = dust.main;
                main.loop = false;
                dust.Emit(45);
                Destroy(dust.gameObject, 9f);
            }
            DrillFx.Once(shutterAudio, shutterBlastClip, 1f);
            var p = PlayerWarp.Local;
            if (p != null && !p.isPlayerDead && Vector3.Distance(p.transform.position, transform.TransformPoint(V(0f, 1.6f, E))) < 70f)
            {
                World.Hints.Tip("CONTAINMENT BREACH", "Shutter Q-2 is down. All personnel, proceed to the lower levels.", isWarning: true);
            }
            Plugin.Log.LogInfo("Company facility: shutter Q-2 was blown open, alarm on.");
        }

        // ------------------------------------------------------------------ alarme

        private void SetAlarm(bool on, bool live)
        {
            if (hornHall == null)
            {
                hornClip = HUDManager.Instance != null ? HUDManager.Instance.shipAlarmHornSFX : null;
                hornHall = DrillFx.Source(transform, transform.TransformPoint(V(0f, 6f, (V1 + E) / 2f)), 60f, false);
                hornHall.minDistance = 14f;
                hornLift = DrillFx.Source(transform, transform.TransformPoint(V(0f, 3f, E + 3f)), 30f, false);
                // a sirene de invasão toca em laço contínuo (antes: buzina da nave de vez em quando)
                hornHall.loop = true;
                hornLift.loop = true;
                bangSource = DrillFx.Source(transform, transform.position, 25f, false);
                bangClips = FindBangClips();
                foreach (var l in tubeLights.Where(l => l != null))
                {
                    tubeBase[l] = l.intensity;
                }
            }
            if (on && !alarmLive && live)
            {
                // ao vivo: as luzes frias vão apagando do portão para a Q-2, uma a cada poucos segundos
                alarmClock = 0f;
                tubesOut = 0;
            }
            else if (on)
            {
                tubesOut = tubeLights.Count;
                SetTubes(tubesOut);
            }
            else
            {
                tubesOut = 0;
                SetTubes(0);
                foreach (var (light, baseIntensity) in redLights)
                {
                    if (light != null)
                    {
                        light.intensity = baseIntensity;
                    }
                }
            }
            alarmLive = on;
            nextHorn = Time.time + (live ? 0.6f : 0f);
            nextBang = Time.time + 10f;
            if (!on)
            {
                DrillFx.Loop(hornHall, null, 0f, 1f);
                DrillFx.Loop(hornLift, null, 0f, 1f);
            }
        }

        /// <summary>Apaga as primeiras <paramref name="count"/> luzes frias (da entrada para o fundo).</summary>
        private void SetTubes(int count)
        {
            var ordered = tubeLights.Where(l => l != null).OrderBy(l => transform.InverseTransformPoint(l.transform.position).z).ToList();
            for (int i = 0; i < ordered.Count; i++)
            {
                ordered[i].intensity = i < count ? 0f : (tubeBase.TryGetValue(ordered[i], out var b) ? b : ordered[i].intensity);
            }
        }

        private void UpdateAlarm()
        {
            if (!alarmLive)
            {
                return;
            }
            alarmClock += Time.deltaTime;
            if (tubesOut < tubeLights.Count && alarmClock > 2.5f + tubesOut * 4.5f)
            {
                tubesOut++;
                SetTubes(tubesOut);
                DrillFx.Once(bangSource, DrillFx.FirstClip("PowerDown", "FlashlightOutOfBattery", "LightSwitch"), 0.6f);
            }
            // vermelhas pulsando devagar (0,4 Hz, nunca apagam: nada de pisca-pisca)
            float pulse = 0.55f + 0.45f * (0.5f + 0.5f * Mathf.Sin(Time.time * Mathf.PI * 2f * 0.4f));
            foreach (var (light, baseIntensity) in redLights)
            {
                if (light != null)
                {
                    light.intensity = baseIntensity * 2.2f * pulse;
                }
            }
            // sirene de invasão: começa logo depois da explosão e não para mais
            if (Time.time > nextHorn)
            {
                DrillFx.Loop(hornHall, Siren.Wail, 0.8f, 1f);
                DrillFx.Loop(hornLift, Siren.Wail, 0.55f, 1f);
            }
            // de vez em quando, algo batendo de dentro de uma cela (detalhe; a sirene é o principal)
            if (bangClips != null && bangClips.Length > 0 && Time.time > nextBang)
            {
                nextBang = Time.time + UnityEngine.Random.Range(14f, 28f);
                int i = UnityEngine.Random.Range(0, CellsPerSide);
                float sx = UnityEngine.Random.value < 0.5f ? -1f : 1f;
                bangSource.transform.position = transform.TransformPoint(V(sx * (HallHalf + 0.15f), 1.5f, DoorZ(i)));
                bangSource.pitch = UnityEngine.Random.Range(0.8f, 1.05f);
                DrillFx.Once(bangSource, bangClips[UnityEngine.Random.Range(0, bangClips.Length)], 0.55f);
            }
        }

        /// <summary>Os sons de porta sendo arrombada das portas do jogo (os prefabs das instalações ficam carregados).</summary>
        private static AudioClip[] FindBangClips()
        {
            var clips = Resources.FindObjectsOfTypeAll<AnimatedObjectTrigger>()
                .Where(t => t != null && t.secondaryAudios != null && t.secondaryAudios.Length > 0)
                .SelectMany(t => t.secondaryAudios)
                .Where(c => c != null)
                .Distinct()
                .Take(6)
                .ToArray();
            if (clips.Length == 0)
            {
                var c = DrillFx.FirstClip("MetalDoorShut1", "SteelDoorClose1New", "DropMetalObject1");
                clips = c != null ? new[] { c } : new AudioClip[0];
            }
            Plugin.Log.LogInfo($"Company facility: {clips.Length} cell banging sounds ({string.Join(", ", clips.Select(c => c.name))}).");
            return clips;
        }

        private void BuildProps()
        {
            // console junto à passagem, à esquerda (olhando para o corredor)
            float z0 = V1, z1 = V1 + 0.75f;
            kit.Box(steel, V(-4.2f, 0f, z0), V(-2.7f, 0.95f, z1));
            kit.RotBox(steel, V(-3.45f, 1.03f, z0 + 0.42f), Quaternion.Euler(22f, 0f, 0f), V(1.5f, 0.06f, 0.62f));
            for (int i = 0; i < 3; i++)
            {
                float x = -3.9f + i * 0.45f;
                kit.Box(steel, V(x - 0.2f, 1.1f, z0 + 0.06f), V(x + 0.2f, 1.45f, z0 + 0.16f));
                kit.Quad(screenGreen, V(x, 1.28f, z0 + 0.165f), Vector3.forward, 0.34f, 0.26f);
            }
            kit.Collider(V(-4.2f, 0f, z0), V(-2.7f, 1.5f, z1));

            // carrinho com caixa de ferramentas, à direita
            float c0 = DoorZ(1) + DoorHalf + 0.55f, c1 = c0 + 0.7f;
            const float x0 = 3.65f, x1 = 4.25f;
            kit.Box(steel, V(x0, 0.28f, c0), V(x1, 0.32f, c1));
            kit.Box(steel, V(x0, 0.86f, c0), V(x1, 0.9f, c1));
            foreach (float x in new[] { x0 + 0.02f, x1 - 0.02f })
            {
                foreach (float z in new[] { c0 + 0.02f, c1 - 0.02f })
                {
                    kit.Box(steel, V(x - 0.015f, 0.08f, z - 0.015f), V(x + 0.015f, 0.9f, z + 0.015f));
                    kit.Box(rubber, V(x - 0.025f, 0f, z - 0.04f), V(x + 0.025f, 0.08f, z + 0.04f));
                }
            }
            kit.Box(yellow, V(x0 + 0.08f, 0.9f, c0 + 0.1f), V(x1 - 0.1f, 1.12f, c0 + 0.55f));
            kit.Box(steel, V(x0 + 0.06f, 0.32f, c0 + 0.12f), V(x1 - 0.06f, 0.62f, c1 - 0.1f));
            kit.Collider(V(x0, 0f, c0), V(x1, 1.12f, c1));

            // caixas no fim, à esquerda: as do jogo (amarrada e de papelão); se não acharem, caixas montadas
            var roped = CompanyProps.Get("RopedCrateLOD0", "RopedCrateMat");
            var box = CompanyProps.Get("Cube.000", "CardboardBox");
            if (roped != null && box != null)
            {
                CompanyProps.Spawn(roped, transform, V(-3.6f, 0f, E - 3.3f), 90f, CompanyProps.ScaleFor(roped, 1.35f), KitLayer, KitTag, out _);
                CompanyProps.Spawn(box, transform, V(-3.7f, 0f, E - 1.6f), 0f, CompanyProps.ScaleFor(box, 1.5f), KitLayer, KitTag, out _);
            }
            else
            {
                kit.Solid(crate, V(-4.2f, 0f, E - 3.6f), V(-3.3f, 0.9f, E - 2.6f));
                kit.Solid(crate, V(-4.1f, 0.9f, E - 3.45f), V(-3.45f, 1.5f, E - 2.8f));
                kit.Solid(crate, V(-4.2f, 0f, E - 2.45f), V(-3.55f, 0.7f, E - 1.8f));
            }
        }

        // ------------------------------------------------------------------ som e interação

        private void BuildAudio()
        {
            insertClip = DrillFx.FirstClip("LockPickerMount", "MetalClank1", "DropMetalObject1");
            unlockClip = DrillFx.FirstClip("DoorUnlock", "MineDoorUnlock", "LockPickerFinish");
            hissClip = DrillFx.FirstClip("ShipDoorOpenPressurize", "VentOpen1", "PipeBurstBlowingSteam");
            motorClip = DrillFx.FirstClip("HangarDoorOpening", "GarageDoorSlide1", "GarageDoorMove", "Cruiser_EngineRun");
            slamClip = DrillFx.FirstClip("HangarDoorShut", "GarageDoorSlam", "MetalDoorShut1", "SteelDoorClose1New");
            ambienceClip = DrillFx.FirstClip("FactoryAmbience1", "BigMachineRoom1", "GhostDeviceHum");
            DrillFx.LogMissing("LockPickerMount", "DoorUnlock", "ShipDoorOpenPressurize", "HangarDoorOpening", "HangarDoorShut", "FactoryAmbience1");

            var gateAt = transform.TransformPoint(V(0f, 1.6f, zLeaf));
            gateAudio = DrillFx.Source(transform, gateAt, 40f, false);
            motorAudio = DrillFx.Source(transform, gateAt, 40f, false);
            lockAudio = DrillFx.Source(transform, transform.TransformPoint(V(LockX, LockY, G - 0.3f)), 15f, false);
            ambience = DrillFx.Source(transform, transform.TransformPoint(V(0f, 4f, (V1 + E) / 2f)), 34f, true);
            shutterBlastClip = DrillFx.FirstClip("HangarDoorShut", "MetalDoorShut1", "SteelDoorClose1New", "GarageDoorSlam");
            shutterAudio = DrillFx.Source(transform, transform.TransformPoint(V(0f, 1.6f, E)), 45f, false);
            ambience.minDistance = 12f;
        }

        private void BuildTriggers()
        {
            lockTrigger = DrillFx.Trigger(transform, "BowserMod.GateLock", V(LockX, LockY, G - 0.4f), new Vector3(0.7f, 0.9f, 0.5f), 1.2f, p => CompanyFacility.Use(p, 0));
            gateTrigger = DrillFx.Trigger(transform, "BowserMod.Gate", V(0f, GateTop / 2f, G - 0.2f), new Vector3(2.9f, GateTop - 0.1f, 0.5f), 1f, null);
            gateTrigger.disabledHoverTip = "[ Locked ]";
            foreach (float s in new[] { 1f, -1f })
            {
                for (int i = 0; i < CellsPerSide; i++)
                {
                    var t = DrillFx.Trigger(transform, "BowserMod.CellDoor", V(s * (HallHalf + 0.1f), DoorTop / 2f, DoorZ(i)), new Vector3(0.3f, DoorTop, DoorHalf * 2f), 1f, null);
                    t.disabledHoverTip = "[ Locked ]";
                }
            }
            shutterTrigger = DrillFx.Trigger(transform, "BowserMod.ShutterQ2", V(0f, 1.7f, E), new Vector3(4f, 3.4f, 0.4f), 1f, null);
            shutterTrigger.disabledHoverTip = "[ Sealed ]";

            gateScan = ScanNode.Create(transform, V(0f, 2.2f, G - 0.4f), "Sealed gate", "Needs Bowser's key", ScanNode.Info, 1, 30);
            ScanNode.Create(transform, V(0f, 2.6f, V1 + 6f), "Cell block C", "", ScanNode.Info, 1, 25);
            shutterScan = ScanNode.Create(transform, V(0f, 2.2f, E - 0.3f), "Shutter Q-2", "Sealed. Weak enough to blow up", ScanNode.Info, 1, 30);
        }

        private void UpdateTips()
        {
            var p = PlayerWarp.Local;
            var held = p != null ? p.currentlyHeldObjectServer : null;
            if (open)
            {
                lockTrigger.interactable = false;
                lockTrigger.disabledHoverTip = "[ Bowser's key is stuck in the lock ]";
            }
            else if (CompanyFacility.Opens(0, held))
            {
                lockTrigger.interactable = true;
                lockTrigger.hoverTip = "Use Bowser's key : [E]";
            }
            else
            {
                lockTrigger.interactable = false;
                lockTrigger.disabledHoverTip = "[ Needs Bowser's key ]";
            }
            if (gateTrigger.gameObject.activeSelf == open)
            {
                gateTrigger.gameObject.SetActive(!open);
            }
            if (gateScan != null)
            {
                gateScan.headerText = open ? "Gate" : "Sealed gate";
                gateScan.subText = open ? "Open" : "Needs Bowser's key";
            }
        }

        // ------------------------------------------------------------------ portão

        private void Update()
        {
            bool want = CompanyFacility.GateOpen(0);
            if (want != open)
            {
                open = want;
                if (open)
                {
                    StartOpening();
                }
                else
                {
                    CloseNow();
                }
            }
            if (animating)
            {
                Animate(Time.deltaTime);
            }
            bool wantBlown = CompanyFacility.GateOpen(CompanyFacility.GateQ2);
            if (wantBlown != blown)
            {
                blown = wantBlown;
                if (blown)
                {
                    BlowShutterLive();
                }
                else
                {
                    SetShutter(false);
                }
            }
            EnsureKey();
            UpdateAlarm();
            DrillFx.Loop(ambience, ambienceClip, 0.3f, 1f);
            UpdateTips();
        }

        private void StartOpening()
        {
            animating = true;
            animClock = 0f;
            leaf = 0f;
            keyTurn = 0f;
            if (keyPivot != null)
            {
                keyPivot.gameObject.SetActive(true);
            }
            DrillFx.Once(lockAudio, insertClip, 1f);
            Apply();
        }

        private void Animate(float dt)
        {
            float before = animClock;
            animClock += dt;
            bool Crossed(float t) => before < t && animClock >= t;

            keyTurn = Mathf.SmoothStep(0f, 1f, (animClock - 0.3f) / 0.7f);
            if (Crossed(1.0f))
            {
                DrillFx.Once(lockAudio, unlockClip, 1f);
                if (lockLamp != null)
                {
                    lockLamp.sharedMaterial = lampGreen;
                }
            }
            if (Crossed(1.6f))
            {
                DrillFx.Once(gateAudio, hissClip, 0.7f);
                Shake(14f);
                StartMotor();
            }
            leaf = Mathf.SmoothStep(0f, 1f, (animClock - 1.6f) / 6.5f);
            if (motorAudio != null && motorAudio.isPlaying)
            {
                // Fade curto antes da batida final, caso o clip dure mais que a abertura.
                float fade = Mathf.Clamp01((8.1f - animClock) / 0.4f);
                motorAudio.volume = MotorVolume * ModConfig.CompanyDrillVolume.Value * fade;
                if (animClock >= 8.1f)
                {
                    motorAudio.Stop();
                }
            }
            if (Crossed(8.1f))
            {
                DrillFx.Once(gateAudio, slamClip, 1f);
                Shake(14f);
                animating = false;
                Plugin.Log.LogInfo("Company facility: gate 1 is open.");
            }
            Apply();
        }

        private const float MotorVolume = 0.8f;

        /// <summary>
        /// Toca o motor do portão UMA vez (não em loop — o clip é um som de abertura completo e repetia ~3x).
        /// O pitch estica/encolhe o clip para caber nos 6,5 s de abertura, dentro de um limite que ainda soa natural.
        /// </summary>
        private void StartMotor()
        {
            if (motorAudio == null || motorClip == null)
            {
                return;
            }
            const float openSeconds = 6.5f;
            float pitch = Mathf.Clamp(motorClip.length / openSeconds, 0.75f, 1.1f);
            motorAudio.Stop();
            motorAudio.loop = false;
            motorAudio.clip = motorClip;
            motorAudio.time = 0f;
            motorAudio.pitch = pitch;
            motorAudio.volume = MotorVolume * ModConfig.CompanyDrillVolume.Value;
            motorAudio.Play();
            Plugin.Log.LogInfo($"Company facility: gate motor '{motorClip.name}' {motorClip.length:0.0} s at pitch {pitch:0.00} (opening {openSeconds} s).");
        }

        private void Shake(float range)
        {
            var p = PlayerWarp.Local;
            if (p != null && !p.isPlayerDead && Vector3.Distance(p.transform.position, transform.TransformPoint(V(0f, 1.5f, G))) < range)
            {
                HUDManager.Instance.ShakeCamera(ScreenShakeType.Small);
            }
        }

        private void SetOpenNow()
        {
            animating = false;
            leaf = 1f;
            keyTurn = 1f;
            if (motorAudio != null)
            {
                motorAudio.Stop();
            }
            if (keyPivot != null)
            {
                keyPivot.gameObject.SetActive(true);
            }
            if (lockLamp != null)
            {
                lockLamp.sharedMaterial = lampGreen;
            }
        }

        private void CloseNow()
        {
            animating = false;
            leaf = 0f;
            keyTurn = 0f;
            if (keyPivot != null)
            {
                keyPivot.gameObject.SetActive(false);
            }
            if (lockLamp != null)
            {
                lockLamp.sharedMaterial = lampRed;
            }
            if (motorAudio != null)
            {
                motorAudio.Stop();
            }
            Apply();
        }

        private void Apply()
        {
            if (leftLeaf != null)
            {
                leftLeaf.localPosition = V(-LeafTravel * leaf, 0f, zLeaf);
                rightLeaf.localPosition = V(LeafTravel * leaf, 0f, zLeaf);
            }
            if (keyPivot != null)
            {
                keyPivot.localRotation = Quaternion.AngleAxis(-90f * keyTurn, Vector3.forward);
            }
        }

        /// <summary>A chave presa na fechadura: o modelo do mod, dentes para dentro, anel para fora.</summary>
        private void EnsureKey()
        {
            if (keyModel != null || keyPivot == null || !keyPivot.gameObject.activeSelf || !ModAssets.Loaded || ModAssets.Key == null)
            {
                return;
            }
            try
            {
                var turn = keyPivot.localRotation;
                keyPivot.localRotation = Quaternion.identity;
                var model = ModAssets.Key.Spawn(keyPivot.position, keyPivot.rotation, 1f, keyPivot);
                keyModel = model;
                foreach (var c in model.GetComponentsInChildren<Collider>(true))
                {
                    Destroy(c);
                }
                foreach (var t in model.GetComponentsInChildren<Transform>(true))
                {
                    if (t.name.Contains("_case") && !t.name.EndsWith("_case0"))
                    {
                        t.gameObject.SetActive(false);
                    }
                }
                foreach (var r in model.GetComponentsInChildren<Renderer>(true))
                {
                    r.allowOcclusionWhenDynamic = false;
                }
                // o anel (com os chifres) fica no +X ou -X do modelo: os dentes (o outro lado) entram na fechadura (+Z)
                float bow = BowSide(model.transform);
                model.transform.localRotation = Quaternion.Euler(0f, 90f * bow, 0f);
                var b = TrophyModel.LocalBounds(keyPivot, model);
                float k = b.size.z > 0.001f ? KeyLength / b.size.z : 1f;
                model.transform.localScale = Vector3.one * k;
                b = TrophyModel.LocalBounds(keyPivot, model);
                model.transform.localPosition -= new Vector3(b.center.x, b.center.y, b.max.z - KeyInsert);
                keyPivot.localRotation = turn;
                Plugin.Log.LogInfo($"Company facility: Bowser's key placed in the lock (bow at {(bow > 0f ? "+X" : "-X")}, scale {k:0.00}).");
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Company facility: could not show the key in the lock: " + e.Message);
                if (keyModel == null)
                {
                    keyModel = new GameObject("BowserMod.NoKey");
                    keyModel.transform.SetParent(keyPivot, false);
                }
            }
        }

        /// <summary>De que lado do X fica o anel da chave (a parte mais alta, com os chifres), no espaço de root.</summary>
        private static float BowSide(Transform root)
        {
            var points = new System.Collections.Generic.List<Vector3>();
            foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null || !mf.sharedMesh.isReadable)
                {
                    continue;
                }
                foreach (var v in mf.sharedMesh.vertices)
                {
                    points.Add(root.InverseTransformPoint(mf.transform.TransformPoint(v)));
                }
            }
            if (points.Count == 0)
            {
                return 1f;
            }
            float minY = float.MaxValue, maxY = float.MinValue, minX = float.MaxValue, maxX = float.MinValue;
            foreach (var p in points)
            {
                minY = Mathf.Min(minY, p.y);
                maxY = Mathf.Max(maxY, p.y);
                minX = Mathf.Min(minX, p.x);
                maxX = Mathf.Max(maxX, p.x);
            }
            float cy = (minY + maxY) / 2f, cx = (minX + maxX) / 2f, top = (maxY - minY) / 2f;
            float sum = 0f;
            int n = 0;
            foreach (var p in points)
            {
                if (Mathf.Abs(p.y - cy) > top * 0.8f)
                {
                    sum += p.x;
                    n++;
                }
            }
            return n > 0 && sum / n < cx ? -1f : 1f;
        }
    }
}

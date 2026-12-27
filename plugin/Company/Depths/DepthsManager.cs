using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using BowserMod.World;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.SceneManagement;
using Faces = BowserMod.Company.FacilityKit.Faces;
using Random = System.Random;

namespace BowserMod.Company
{
    /// <summary>
    /// As profundezas da Company: o "outro mapa" para onde o elevador de carga leva depois da persiana Q-2. Montadas
    /// longe da Company (Origin), na cena dela, a partir da seed do dia (StartOfRound.randomMapSeed, a mesma em todos os
    /// clientes, como as Backrooms): ninguém manda a planta pela rede, cada cliente monta igual na primeira vez que
    /// alguém dele desce. Módulos (imagens de referência): corredor de celas (4), cruzamento com guarita (5), câmara
    /// de contenção com o monólito (6), sala de máquinas (7), o elevador de chegada e, no fim, o portão do chefe.
    ///
    /// Desempenho: cada módulo/corredor é uma "seção"; luzes só perto do jogador local, malhas só dentro de um raio.
    /// </summary>
    internal partial class DepthsManager : MonoBehaviour
    {
        public static DepthsManager Instance { get; private set; }

        /// <summary>Longe de tudo na Company (a laje de morte do mar vai até x 1757, y -44..-14).</summary>
        public static readonly Vector3 Origin = new Vector3(2500f, -350f, -2500f);
        public const float Spacing = DepthsLayout.Spacing;
        private const int SeedSalt = 0x51A7;

        // corredores (referência 4) e portas entre módulo e corredor
        public const float CorHalf = 3.8f, CorTop = 8.5f, Wall = 0.3f, DoorHalf = 2.2f, DoorTop = 4.6f;
        private const float CellDoorHalf = 0.82f, CellDoorTop = 3.2f, CatwalkY = 5f, RailHeight = 1.6f;

        private static readonly Color Ink = new Color(0.82f, 0.8f, 0.74f);
        private static readonly Color Yellow = new Color(0.86f, 0.72f, 0.3f);
        private static readonly Color Red = new Color(1f, 0.12f, 0.06f);
        private static readonly Color Cold = new Color(0.82f, 0.9f, 1f);
        private const float TubeCandela = 1100f, RedCandela = 40f;

        private int seed;
        private DepthsLayout layout;
        private FacilityKit kit;
        private readonly List<Section> sections = new List<Section>();
        private float nextCull;
        private AudioSource ambience, distantAlarm;
        private AudioClip ambienceClip, alarmClip;
        private float nextAlarm, insideSince = -1f;
        private Bounds area;

        private class Section
        {
            public string Name;
            public Vector3 Center;
            public float Radius;
            public GameObject[] Lights;
            public Renderer[] Renderers;
            public bool LightsOn = true, MeshesOn = true;
        }

        /// <summary>Tudo montado (o elevador espera isso antes de chegar lá embaixo).</summary>
        public bool Complete { get; private set; }

        /// <summary>
        /// Começa a montar as profundezas do dia, se ainda não existem neste cliente: o poço e a sala do elevador na hora
        /// (a cabine precisa deles para a troca), o resto aos poucos, um módulo/corredor por quadro, enquanto a cabine desce.
        /// </summary>
        public static void EnsureStarted()
        {
            if (StartOfRound.Instance == null)
            {
                return;
            }
            int s = StartOfRound.Instance.randomMapSeed + SeedSalt;
            if (Instance != null && Instance.seed == s)
            {
                return;
            }
            if (Instance != null)
            {
                Destroy(Instance.gameObject);
                Instance = null;
            }
            var hf = HiddenFacility.Instance;
            if (hf == null)
            {
                Plugin.Log.LogWarning("Company depths: the hidden facility is not built, nothing to attach the depths to.");
                return;
            }
            var go = new GameObject("BowserMod.CompanyDepths");
            SceneManager.MoveGameObjectToScene(go, hf.gameObject.scene);
            go.transform.position = Origin;
            var m = go.AddComponent<DepthsManager>();
            Instance = m;
            try
            {
                m.StartBuild(s, hf.gameObject.scene, hf.KitLayer, hf.KitTag);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("Company depths: build failed: " + e);
            }
        }

        /// <summary>O jogador local acabou de chegar lá embaixo.</summary>
        public static void OnLocalArrived()
        {
            if (Instance != null)
            {
                Instance.nextCull = 0f;
                Instance.nextAlarm = Time.time + 6f;
            }
        }

        public static bool InDepths(Vector3 world) => Instance != null && Instance.area.Contains(world);

        /// <summary>Teste: as salas do mapa na ordem do atalho (a Decon primeiro, o elevador por último).</summary>
        public List<DepthsNode> DebugRooms()
        {
            if (layout == null)
            {
                return new List<DepthsNode>();
            }
            return layout.Nodes.OrderBy(n => n == layout.Start ? 2 : n.Kind == DepthsKind.DeconHall ? 0 : 1).ToList();
        }

        /// <summary>
        /// Teste: um lugar livre no chão da sala (espiral a partir do centro até achar espaço para o corpo inteiro),
        /// e o rumo (yaw) olhando para o centro.
        /// </summary>
        public bool DebugSpot(DepthsNode n, out Vector3 pos, out float yaw)
        {
            var center = transform.TransformPoint(NodeLocal(n));
            float reach = Mathf.Max(2f, Mathf.Min(n.HalfAt(0), n.HalfAt(1)) - 1.2f);
            for (float r = 0f; r <= reach; r += 0.8f)
            {
                int steps = r < 0.1f ? 1 : Mathf.Max(8, Mathf.RoundToInt(r * 6f));
                for (int i = 0; i < steps; i++)
                {
                    float a = i * Mathf.PI * 2f / steps;
                    var top = center + new Vector3(Mathf.Cos(a) * r, 2.4f, Mathf.Sin(a) * r);
                    if (!Physics.Raycast(top, Vector3.down, out var hit, 4f, StartOfRound.Instance.collidersAndRoomMaskAndDefault, QueryTriggerInteraction.Ignore)
                        || hit.point.y > center.y + 0.6f || hit.point.y < center.y - 0.6f)
                    {
                        continue;
                    }
                    var foot = hit.point + Vector3.up * 0.05f;
                    if (Physics.CheckCapsule(foot + Vector3.up * 0.45f, foot + Vector3.up * 2.2f, 0.42f,
                        StartOfRound.Instance.collidersAndRoomMaskAndDefault, QueryTriggerInteraction.Ignore))
                    {
                        continue;
                    }
                    pos = foot;
                    var look = center - foot;
                    yaw = look.sqrMagnitude > 0.01f ? Mathf.Atan2(look.x, look.z) * Mathf.Rad2Deg : 0f;
                    return true;
                }
            }
            pos = center;
            yaw = 0f;
            return false;
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }
        }

        // ------------------------------------------------------------------ montagem

        private static Vector3 V(float x, float y, float z) => new Vector3(x, y, z);

        public static float HalfOf(DepthsKind k)
        {
            switch (k)
            {
                case DepthsKind.Lift: return 7f;
                case DepthsKind.Junction: return 12f;
                case DepthsKind.Containment: return 15f;
                case DepthsKind.Utility: return 13f;
                case DepthsKind.Boss: return 11f;
                case DepthsKind.TestLab: return 12f;
                case DepthsKind.BioLab: return 12f;
                case DepthsKind.MedBay: return 12f;
                case DepthsKind.Archive: return 13f;
                case DepthsKind.Detention: return 13f;
                case DepthsKind.Observation: return 12f;
                case DepthsKind.Cryo: return 12f;
                case DepthsKind.Incinerator: return 13f;
                case DepthsKind.Reactor: return 14f;
                case DepthsKind.Quarters: return 11f;
                case DepthsKind.GravityLab: return 13f;
                default: return 0f;
            }
        }

        public static float HeightOf(DepthsKind k)
        {
            switch (k)
            {
                case DepthsKind.Lift: return 9.5f;
                case DepthsKind.Junction: return 11f;
                case DepthsKind.Containment: return 15f;
                case DepthsKind.Utility: return 11.5f;
                case DepthsKind.Boss: return 13f;
                case DepthsKind.TestLab: return 10f;
                case DepthsKind.BioLab: return 9.5f;
                case DepthsKind.MedBay: return 9.5f;
                case DepthsKind.Archive: return 9.5f;
                case DepthsKind.Detention: return 11f;
                case DepthsKind.Observation: return 9.5f;
                case DepthsKind.Cryo: return 9.5f;
                case DepthsKind.Incinerator: return 12.5f;
                case DepthsKind.Reactor: return 13f;
                case DepthsKind.Quarters: return 9f;
                case DepthsKind.GravityLab: return 12f;
                case DepthsKind.MutationLab: return 9f;
                case DepthsKind.AcousticLab: return 14f;
                case DepthsKind.DeconHall: return 8f;
                case DepthsKind.ServerCore: return 12f;
                case DepthsKind.Vivarium: return 13f;
                case DepthsKind.WeaponsRange: return 9f;
                case DepthsKind.WasteRepository: return 11f;
                case DepthsKind.SimSuite: return 8f;
                case DepthsKind.EntityHall: return 17f;
                default: return CorTop;
            }
        }

        private static Vector3 NodeLocal(DepthsNode n) => V(n.X * Spacing, 0f, n.Z * Spacing);

        private void StartBuild(int s, Scene scene, int layer, string tag)
        {
            seed = s;
            // mapas feitos à mão: a seed só escolhe a variação (o gerador DepthsLayout.Generate ficou desligado)
            layout = DepthsLayout.Handmade(DepthsLayout.PickVariation(s));
            kitLayer = layer;
            kitTag = tag;
            kit = new FacilityKit(transform, scene, layer, tag);
            Materials();
            DecorMaterials();
            ExtraMaterials();
            StoryMaterials();
            KitMaterials();
            screens = new System.Collections.Generic.List<Material>(screens) { screenBody }.ToArray();
            float side = (DepthsLayout.Grid - 1) * Spacing;
            // alto o bastante para o poço do elevador (45 m acima da sala dele)
            area = new Bounds(transform.position + V(side / 2f, 22f, side / 2f), V(side + 70f, 90f, side + 70f));
            BuildAudio();
            var watch = Stopwatch.StartNew();
            Guard("lift room", () => BuildNode(layout.Start, new Random(s * 31 + layout.Start.Index * 7919)));
            Plugin.Log.LogInfo($"Company depths: lift room ready in {watch.ElapsedMilliseconds} ms (seed {s}); building the rest while the lift goes down.");
            StartCoroutine(BuildRest(s));
        }

        private IEnumerator BuildRest(int s)
        {
            var watch = Stopwatch.StartNew();
            long worst = 0;
            foreach (var n in layout.Nodes)
            {
                if (n == layout.Start)
                {
                    continue;
                }
                long t0 = watch.ElapsedMilliseconds;
                Guard($"module {n.Sector} ({n.Kind})", () => BuildNode(n, new Random(s * 31 + n.Index * 7919)));
                worst = Math.Max(worst, watch.ElapsedMilliseconds - t0);
                yield return null;
            }
            foreach (var e in layout.Edges)
            {
                long t0 = watch.ElapsedMilliseconds;
                Guard($"corridor {e.A.Sector}-{e.B.Sector}", () => BuildCorridor(e, new Random(s * 17 + e.Index * 104729)));
                worst = Math.Max(worst, watch.ElapsedMilliseconds - t0);
                yield return null;
            }
            Complete = true;
            nextCull = 0f;
            FlushPendingUps();
            Plugin.Log.LogInfo($"Company depths built in {watch.ElapsedMilliseconds} ms over {layout.Nodes.Count + layout.Edges.Count} frames (worst {worst} ms, seed {s}): " +
                               $"map {layout.Variation}, {layout.Nodes.Count} modules, {layout.Edges.Count} corridors, {sections.Sum(x => x.Lights.Length)} lights; {layout.Describe()}; boss gate at {layout.Boss.Sector}.");
        }

        private static void Guard(string what, Action build)
        {
            try
            {
                build();
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Company depths: could not build the {what}: {e}");
            }
        }

        /// <summary>Uma seção nova (parte do kit) no ponto/rotação dados.</summary>
        private FacilityKit Begin(string name, Vector3 local, Quaternion rot)
        {
            var k = kit.Part(name, local);
            k.Root.localRotation = rot;
            return k;
        }

        private void End(FacilityKit k, string name, float radius, Vector3? localCenter = null)
        {
            k.Flush(name);
            var root = k.Root;
            sections.Add(new Section
            {
                Name = name,
                Center = root.TransformPoint(localCenter ?? Vector3.zero),
                Radius = radius,
                Lights = root.GetComponentsInChildren<HDAdditionalLightData>(true).Select(l => l.gameObject).ToArray(),
                Renderers = root.GetComponentsInChildren<Renderer>(true),
            });
        }

        // ------------------------------------------------------------------ som e culling

        private void BuildAudio()
        {
            ambienceClip = DrillFx.FirstClip("FactoryAmbience1", "BigMachineRoom1", "GhostDeviceHum");
            ambience = DrillFx.Source(transform, transform.position, 30f, true);
            ambience.spatialBlend = 0f;
            // a sirene lá de cima chega abafada aqui embaixo (laço contínuo, filtro passa-baixa)
            alarmClip = Siren.Wail;
            distantAlarm = DrillFx.Source(transform, transform.position, 30f, true);
            distantAlarm.spatialBlend = 0f;
            distantAlarm.gameObject.AddComponent<AudioLowPassFilter>().cutoffFrequency = 700f;
        }

        private void Update()
        {
            var p = PlayerWarp.Local;
            if (p == null)
            {
                return;
            }
            var viewer = p.isPlayerDead && p.spectatedPlayerScript != null ? p.spectatedPlayerScript.transform.position : p.transform.position;
            bool inside = area.Contains(viewer);
            DrillFx.Loop(ambience, ambienceClip, inside ? 0.35f : 0f, 0.92f);
            // o alarme lá de cima, abafado, de vez em quando: lembra que é para seguir em frente
            // ...mas só nos primeiros ~30 s depois de entrar: depois some devagar (15 s) e fica em silêncio
            if (!inside)
            {
                insideSince = -1f;
            }
            else if (insideSince < 0f)
            {
                insideSince = Time.time;
            }
            float sirenFade = insideSince < 0f ? 0f : 1f - Mathf.Clamp01((Time.time - insideSince - 30f) / 15f);
            float sirenVol = ModConfig.DepthsDistantSiren.Value && inside && Time.time > nextAlarm ? 0.14f * sirenFade : 0f;
            DrillFx.Loop(distantAlarm, alarmClip, sirenVol, 0.97f);
            if (Time.time < nextCull)
            {
                return;
            }
            nextCull = Time.time + 0.3f;
            foreach (var s in sections)
            {
                float d = inside ? Vector3.Distance(viewer, s.Center) - s.Radius : float.MaxValue;
                bool lights = d < 28f;
                bool meshes = d < 95f;
                if (lights != s.LightsOn)
                {
                    s.LightsOn = lights;
                    foreach (var l in s.Lights)
                    {
                        if (l != null)
                        {
                            l.SetActive(lights);
                        }
                    }
                }
                if (meshes != s.MeshesOn)
                {
                    s.MeshesOn = meshes;
                    foreach (var r in s.Renderers)
                    {
                        if (r != null)
                        {
                            r.enabled = meshes;
                        }
                    }
                }
            }
        }
    }
}

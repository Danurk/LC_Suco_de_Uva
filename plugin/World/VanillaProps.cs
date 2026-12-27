using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace BowserMod.World
{
    /// <summary>
    /// Móveis do próprio jogo (os da loja e os que já vêm na nave: chuveiro, privada, geladeira, micro-ondas, mesa,
    /// poltrona, TV, quadro, armário, arquivo...) copiados só como malha + material, sem scripts nem rede. Se algum não
    /// existir, quem chama usa a versão de caixas.
    /// </summary>
    internal static class VanillaProps
    {
        internal class Part
        {
            public Mesh Mesh;
            public Material[] Materials;
            public Matrix4x4 Local;
            public bool Moving;
            public Bounds Bounds;
        }

        /// <summary>Folha que abre (porta do armário): malha na pose fechada, girando em volta da dobradiça.</summary>
        internal class Leaf
        {
            public Part Part;
            public Vector3 Hinge;
            /// <summary>+1/-1: o giro em Y que leva a folha para a frente do móvel.</summary>
            public float OpenSign;
        }

        internal class Template
        {
            public string Name;
            public readonly List<Part> Parts = new List<Part>();
            public Bounds Bounds;
            /// <summary>Porta: o eixo da dobradiça (posição da parte que abre), no espaço do modelo.</summary>
            public Vector3 Hinge;
            public bool HasMoving;
            /// <summary>Altura do chão no espaço do modelo, pelo jeito que o jogo apoia o móvel (null: a base da malha).</summary>
            public float? Floor;
            public readonly List<Leaf> Leaves = new List<Leaf>();
            /// <summary>Pontos onde o jogo põe objetos dentro do móvel (prateleiras do armário).</summary>
            public readonly List<Vector3> Spots = new List<Vector3>();
            /// <summary>O objeto original (para pegar vídeo e som da TV, música da vitrola...).</summary>
            public GameObject Source;
            /// <summary>Faixa de altura de cada peça (para achar no log a que desce abaixo dos pés).</summary>
            public readonly List<string> PartRanges = new List<string>();

            public float Bottom => Floor ?? Bounds.min.y;

            /// <summary>Só as peças que passam no filtro (folha da porta, batente), com a caixa refeita.</summary>
            public Template Subset(System.Func<Part, bool> keep)
            {
                var t = new Template { Name = Name, Hinge = Hinge, Floor = Floor, Source = Source };
                bool first = true;
                foreach (var p in Parts.Where(keep))
                {
                    t.Parts.Add(p);
                    t.HasMoving |= p.Moving;
                    if (first)
                    {
                        t.Bounds = p.Bounds;
                        first = false;
                    }
                    else
                    {
                        t.Bounds.Encapsulate(p.Bounds);
                    }
                }
                return t;
            }
        }

        private static Dictionary<string, Template> cache;

        /// <summary>Móveis com portas que abrem: as folhas viram peças separadas, fechadas.</summary>
        private static readonly HashSet<string> WithLeaves = new HashSet<string> { "cupboard" };

        public static Template Get(string name)
        {
            if (cache == null || cache.Count == 0)
            {
                Load();
            }
            return cache != null && cache.TryGetValue(name.ToLowerInvariant(), out var t) ? t : null;
        }

        private static void Load()
        {
            var sor = StartOfRound.Instance;
            var list = sor != null && sor.unlockablesList != null ? sor.unlockablesList.unlockables : null;
            if (list == null)
            {
                return;
            }
            cache = new Dictionary<string, Template>();
            var placed = Object.FindObjectsOfType<PlaceableShipObject>(true);
            for (int i = 0; i < list.Count; i++)
            {
                var u = list[i];
                if (u == null || string.IsNullOrEmpty(u.unlockableName))
                {
                    continue;
                }
                GameObject root = u.prefabObject;
                if (root == null)
                {
                    var p = placed.FirstOrDefault(o => o != null && o.unlockableID == i);
                    if (p != null)
                    {
                        root = p.parentObject != null ? p.parentObject.gameObject : p.transform.root.gameObject;
                    }
                }
                if (root == null)
                {
                    continue;
                }
                var t = Build(u.unlockableName, root, null, WithLeaves.Contains(u.unlockableName.ToLowerInvariant()));
                if (t.Parts.Count > 0 || t.Leaves.Count > 0)
                {
                    cache[u.unlockableName.ToLowerInvariant()] = t;
                }
            }
            Plugin.Log.LogInfo("Vanilla props for the Backrooms: " + string.Join(", ", cache.Values.Select(t => $"{t.Name} {t.Bounds.size.x:F1}x{t.Bounds.size.y:F1}x{t.Bounds.size.z:F1}")));
            foreach (var t in cache.Values)
            {
                // para achar peças sobrando (blocos) pelo nome no log
                Plugin.Log.LogInfo($"  {t.Name} parts: {string.Join(", ", t.PartRanges)}; floor {(t.Floor.HasValue ? t.Floor.Value.ToString("F2") : "mesh")}" +
                                   (t.Leaves.Count > 0 ? $"; {t.Leaves.Count} doors, {t.Spots.Count} shelf spots" : ""));
            }
        }

        private static bool ActiveUnder(Transform t, Transform root)
        {
            for (var c = t; c != null; c = c.parent)
            {
                if (!c.gameObject.activeSelf)
                {
                    return false;
                }
                if (c == root)
                {
                    return true;
                }
            }
            return true;
        }

        /// <summary>
        /// Áreas de interação (sentar, ligar a TV, abrir a geladeira) também têm malha: ficavam como blocos brancos.
        /// Fora também a marca azul das portas no radar (camada MapRadar) e os marcadores de colocação.
        /// </summary>
        private static bool IsHelper(GameObject go, MeshRenderer mr)
        {
            int layer = go.layer;
            if (layer == 13 || layer == 14 || layer == 22 || layer == 26)
            {
                return true;
            }
            foreach (var c in go.GetComponents<Collider>())
            {
                if (c != null && c.isTrigger)
                {
                    return true;
                }
            }
            foreach (var m in mr.sharedMaterials)
            {
                string mn = m != null ? m.name.ToLowerInvariant() : "";
                if (mn.StartsWith("defaulthdmaterial") || mn.StartsWith("testtrigger") || mn.Contains("blueled"))
                {
                    return true;
                }
            }
            string n = go.name.ToLowerInvariant();
            return n.Contains("trigger") || n.Contains("collider") || n.Contains("placement") || n.Contains("ghost") || n.Contains("bounds")
                || n.Contains("interact") || n.Contains("hitbox") || n.Contains("radar");
        }

        private static Bounds MeshBounds(Mesh mesh, Matrix4x4 local)
        {
            // a caixa da malha girada fica maior que a malha (a poltrona flutuava): com a malha legível, usa os vértices
            var b = new Bounds();
            bool first = true;
            void Add(Vector3 p)
            {
                if (first)
                {
                    b = new Bounds(p, Vector3.zero);
                    first = false;
                }
                else
                {
                    b.Encapsulate(p);
                }
            }
            if (mesh.isReadable)
            {
                foreach (var v in mesh.vertices)
                {
                    Add(local.MultiplyPoint3x4(v));
                }
            }
            if (first)
            {
                var mb = mesh.bounds;
                for (int k = 0; k < 8; k++)
                {
                    Add(local.MultiplyPoint3x4(mb.center + Vector3.Scale(mb.extents, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1))));
                }
            }
            return b;
        }

        internal static Template Build(string name, GameObject root, Transform moving, bool leaves = false, Quaternion? frameRotation = null)
        {
            var t = new Template { Name = name, Source = root };
            // mantém a inclinação do modelo (alguns são de pé só por causa do giro da raiz) e tira só a direção
            var frame = Matrix4x4.TRS(root.transform.position, frameRotation ?? Quaternion.Euler(0f, root.transform.eulerAngles.y, 0f), Vector3.one);
            var inv = frame.inverse;
            bool first = true;
            var leafParts = new List<(MeshFilter mf, MeshRenderer mr)>();
            foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
            {
                var mr = mf.GetComponent<MeshRenderer>();
                if (mr == null || !mr.enabled || mf.sharedMesh == null || !ActiveUnder(mf.transform, root.transform) || IsHelper(mf.gameObject, mr))
                {
                    continue;
                }
                if (leaves && mf.transform != root.transform && mf.GetComponent<Animator>() != null)
                {
                    // porta do armário: a pose salva na cena é a de aberta; monta fechada mais abaixo
                    leafParts.Add((mf, mr));
                    continue;
                }
                var local = inv * mf.transform.localToWorldMatrix;
                bool isMoving = moving != null && (mf.transform == moving || mf.transform.IsChildOf(moving));
                var part = new Part { Mesh = mf.sharedMesh, Materials = mr.sharedMaterials, Local = local, Moving = isMoving, Bounds = MeshBounds(mf.sharedMesh, local) };
                t.Parts.Add(part);
                t.HasMoving |= isMoving;
                if (first)
                {
                    t.Bounds = part.Bounds;
                    first = false;
                }
                else
                {
                    t.Bounds.Encapsulate(part.Bounds);
                }
                t.PartRanges.Add($"{mf.sharedMesh.name}[{part.Bounds.min.y:F2}..{part.Bounds.max.y:F2}{(mf.sharedMesh.isReadable ? "" : " box")}]");
            }
            if (moving != null)
            {
                t.Hinge = inv.MultiplyPoint3x4(moving.position);
            }
            foreach (var (mf, mr) in leafParts)
            {
                AddLeaf(t, mf, mr, inv);
            }
            // o chão: o jogo põe o colisor de colocação a yOffset acima do chão (ShipBuildModeManager)
            var pso = root.GetComponentInChildren<PlaceableShipObject>(true);
            if (pso != null && pso.placeObjectCollider != null && !first)
            {
                float floor = inv.MultiplyPoint3x4(pso.placeObjectCollider.transform.position).y - pso.yOffset;
                if (floor > t.Bounds.min.y - 0.05f && floor < t.Bounds.min.y + 0.6f)
                {
                    t.Floor = floor;
                }
            }
            foreach (var tr in root.GetComponentsInChildren<Transform>(true))
            {
                if (tr.parent != null && tr.parent.name == "ObjectPlacements" && tr.GetComponent<Collider>() != null)
                {
                    t.Spots.Add(inv.MultiplyPoint3x4(tr.position));
                }
            }
            return t;
        }

        /// <summary>
        /// Folha na pose fechada: sem o giro da animação (rotação zero no pai). Se assim ela sair do corpo do móvel,
        /// é a folha do outro lado: espelha na largura (como o próprio modelo faz com escala negativa).
        /// </summary>
        private static void AddLeaf(Template t, MeshFilter mf, MeshRenderer mr, Matrix4x4 inv)
        {
            var tr = mf.transform;
            var parentM = tr.parent != null ? tr.parent.localToWorldMatrix : Matrix4x4.identity;
            var scale = new Vector3(Mathf.Abs(tr.localScale.x), Mathf.Abs(tr.localScale.y), Mathf.Abs(tr.localScale.z));
            Matrix4x4 Closed(bool mirror) => inv * parentM * Matrix4x4.TRS(tr.localPosition, Quaternion.identity, mirror ? Vector3.Scale(scale, new Vector3(-1f, 1f, 1f)) : scale);
            var local = Closed(false);
            var bounds = MeshBounds(mf.sharedMesh, local);
            if (!InsideXZ(t.Bounds, bounds.center))
            {
                local = Closed(true);
                bounds = MeshBounds(mf.sharedMesh, local);
            }
            var part = new Part { Mesh = mf.sharedMesh, Materials = mr.sharedMaterials, Local = local, Moving = true, Bounds = bounds };
            var hinge = local.MultiplyPoint3x4(Vector3.zero);
            // abre para fora: o centro da folha tem que se afastar do centro do móvel
            var arm = bounds.center - hinge;
            arm.y = 0f;
            var bodyCenter = new Vector3(t.Bounds.center.x, 0f, t.Bounds.center.z);
            var h = new Vector3(hinge.x, 0f, hinge.z);
            float plus = ((h + Quaternion.Euler(0f, 60f, 0f) * arm) - bodyCenter).sqrMagnitude;
            float minus = ((h + Quaternion.Euler(0f, -60f, 0f) * arm) - bodyCenter).sqrMagnitude;
            t.Leaves.Add(new Leaf { Part = part, Hinge = hinge, OpenSign = plus >= minus ? 1f : -1f });
            t.Bounds.Encapsulate(bounds);
            t.PartRanges.Add($"{mf.sharedMesh.name}[door {bounds.min.y:F2}..{bounds.max.y:F2}]");
        }

        private static bool InsideXZ(Bounds body, Vector3 p) =>
            p.x > body.min.x - 0.05f && p.x < body.max.x + 0.05f && p.z > body.min.z - 0.05f && p.z < body.max.z + 0.05f;

        /// <summary>Uma peça como filha de "parent", na matriz dada (espaço do pai).</summary>
        public static GameObject SpawnPart(Part p, Transform parent, Matrix4x4 local)
        {
            var part = new GameObject(p.Mesh.name);
            part.transform.SetParent(parent, false);
            part.transform.localPosition = local.GetColumn(3);
            // peça espelhada (a porta esquerda do armário): rotation/lossyScale não representam espelho; tira o
            // espelho no X, decompõe e devolve como escala negativa
            bool mirrored = local.determinant < 0f;
            var m = mirrored ? local * Matrix4x4.Scale(new Vector3(-1f, 1f, 1f)) : local;
            part.transform.localRotation = m.rotation;
            var s = m.lossyScale;
            part.transform.localScale = mirrored ? new Vector3(-s.x, s.y, s.z) : s;
            part.AddComponent<MeshFilter>().sharedMesh = p.Mesh;
            var r = part.AddComponent<MeshRenderer>();
            r.sharedMaterials = p.Materials;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return part;
        }

        /// <summary>Cria a cópia visual. openAngle gira a parte que abre em volta da dobradiça.</summary>
        public static GameObject Spawn(Template t, Transform parent, Vector3 position, Quaternion rotation, float scale = 1f, float openAngle = 0f)
        {
            var go = new GameObject("BowserMod.Vanilla." + t.Name);
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(position, rotation);
            go.transform.localScale = Vector3.one * scale;
            var swing = Matrix4x4.Translate(t.Hinge) * Matrix4x4.Rotate(Quaternion.Euler(0f, openAngle, 0f)) * Matrix4x4.Translate(-t.Hinge);
            foreach (var p in t.Parts)
            {
                SpawnPart(p, go.transform, p.Moving && openAngle != 0f ? swing * p.Local : p.Local);
            }
            return go;
        }

        /// <summary>As folhas (portas do armário), cada uma num pivô na dobradiça. Devolve os pivôs.</summary>
        public static List<Transform> SpawnLeaves(Template t, Transform go)
        {
            var pivots = new List<Transform>();
            foreach (var leaf in t.Leaves)
            {
                var pivot = new GameObject("Hinge").transform;
                pivot.SetParent(go, false);
                pivot.localPosition = leaf.Hinge;
                var part = SpawnPart(leaf.Part, pivot, Matrix4x4.Translate(-leaf.Hinge) * leaf.Part.Local);
                var box = part.AddComponent<BoxCollider>();
                box.center = leaf.Part.Mesh.bounds.center;
                box.size = leaf.Part.Mesh.bounds.size;
                pivots.Add(pivot);
            }
            return pivots;
        }
    }
}

using System.Collections.Generic;
using System.Linq;
using BowserMod.World;
using UnityEngine;

namespace BowserMod.Company
{
    /// <summary>
    /// Objetos de verdade das instalações do jogo (os prefabs das salas ficam carregados): caixas amarradas, caixas de
    /// papelão, gerador elétrico, rack de fusíveis, máquinas, racks de servidor, painel de controle. Achados pelo nome
    /// da malha (lista em BowserMod/tools/company/out/prop_meshes.txt, de find_prop_meshes.py) e copiados só como malha
    /// e material (VanillaProps.Build), sem scripts. Se não achar, quem pediu cai na peça montada à mão.
    /// </summary>
    internal static class CompanyProps
    {
        private static Dictionary<string, MeshFilter> byMesh;
        private static readonly Dictionary<string, VanillaProps.Template> cache = new Dictionary<string, VanillaProps.Template>();

        /// <summary>O modelo cuja malha se chama <paramref name="meshName"/> e usa o material <paramref name="material"/>.</summary>
        public static VanillaProps.Template Get(string meshName, string material)
        {
            string key = meshName + "|" + material;
            if (cache.TryGetValue(key, out var t))
            {
                return t;
            }
            if (byMesh == null)
            {
                byMesh = new Dictionary<string, MeshFilter>();
                foreach (var mf in Resources.FindObjectsOfTypeAll<MeshFilter>())
                {
                    var mr = mf != null ? mf.GetComponent<MeshRenderer>() : null;
                    if (mf == null || mf.sharedMesh == null || mr == null)
                    {
                        continue;
                    }
                    string n = mf.sharedMesh.name + "|" + string.Join(",", mr.sharedMaterials.Where(m => m != null).Select(m => m.name));
                    // prefere o que não está numa cena (prefab), para não pegar algo já mexido
                    if (!byMesh.ContainsKey(n) || (byMesh[n].gameObject.scene.IsValid() && !mf.gameObject.scene.IsValid()))
                    {
                        byMesh[n] = mf;
                    }
                }
            }
            t = null;
            var found = byMesh.Where(kv => kv.Key.StartsWith(meshName + "|") && kv.Key.Contains(material)).Select(kv => kv.Value).FirstOrDefault();
            if (found != null)
            {
                // no mapa original algumas caixas estão tortas: o quadro tira a parte "torta" da rotação e deixa o
                // modelo alinhado aos eixos (de pé como o artista fez, girado em múltiplos de 90°)
                var r = found.transform.rotation;
                var level = r * Quaternion.Inverse(SnapToAxes(r));
                t = VanillaProps.Build(meshName, found.gameObject, null, false, level);
                if (t.Parts.Count == 0)
                {
                    t = null;
                }
            }
            cache[key] = t;
            Plugin.Log.LogInfo(t != null
                ? $"Company props: '{meshName}' from '{found.name}' is {t.Bounds.size.x:F2} x {t.Bounds.size.y:F2} x {t.Bounds.size.z:F2} m ({t.Parts.Count} parts)."
                : $"Company props: '{meshName}' not found, using the hand-made piece.");
            return t;
        }

        /// <summary>A rotação com cada eixo puxado para o eixo do mundo mais próximo (a "intenção" de uma rotação quase reta).</summary>
        private static Quaternion SnapToAxes(Quaternion q)
        {
            Vector3 Snap(Vector3 v)
            {
                float ax = Mathf.Abs(v.x), ay = Mathf.Abs(v.y), az = Mathf.Abs(v.z);
                if (ax >= ay && ax >= az)
                {
                    return new Vector3(Mathf.Sign(v.x), 0f, 0f);
                }
                return ay >= az ? new Vector3(0f, Mathf.Sign(v.y), 0f) : new Vector3(0f, 0f, Mathf.Sign(v.z));
            }
            var f = Snap(q * Vector3.forward);
            var u = Snap(q * Vector3.up);
            if (Mathf.Abs(Vector3.Dot(f, u)) > 0.5f)
            {
                return q;
            }
            return Quaternion.LookRotation(f, u);
        }

        /// <summary>
        /// Para objetos de parede: o eixo horizontal mais fino do modelo (no quadro dele) e o lado da frente nesse eixo
        /// (+1/-1), achado pelo lado com mais vértices virados para fora (onde estão os detalhes: fusíveis, botões).
        /// </summary>
        public static void WallFacing(VanillaProps.Template t, out bool thinIsX, out float front)
        {
            thinIsX = t.Bounds.size.x < t.Bounds.size.z;
            float plus = 0f, minus = 0f;
            foreach (var p in t.Parts)
            {
                if (p.Mesh == null || !p.Mesh.isReadable)
                {
                    continue;
                }
                var normals = p.Mesh.normals;
                for (int i = 0; i < normals.Length; i++)
                {
                    var n = p.Local.MultiplyVector(normals[i]).normalized;
                    float c = thinIsX ? n.x : n.z;
                    if (c > 0.5f)
                    {
                        plus++;
                    }
                    else if (c < -0.5f)
                    {
                        minus++;
                    }
                }
            }
            front = plus >= minus ? 1f : -1f;
        }

        /// <summary>Escala que leva a altura do modelo para perto de <paramref name="wantHeight"/> (só corrige se estiver muito longe).</summary>
        public static float ScaleFor(VanillaProps.Template t, float wantHeight)
        {
            float h = t.Bounds.size.y;
            if (h < 0.01f || wantHeight <= 0f)
            {
                return 1f;
            }
            float r = wantHeight / h;
            return r > 1.35f || r < 0.74f ? r : 1f;
        }

        /// <summary>
        /// Põe o modelo com a base no chão em <paramref name="floorLocal"/> (espaço de <paramref name="parent"/>), virado
        /// para <paramref name="yaw"/>, com uma caixa de colisão. Devolve o objeto e o retângulo ocupado (xz, espaço do pai).
        /// </summary>
        public static GameObject Spawn(VanillaProps.Template t, Transform parent, Vector3 floorLocal, float yaw, float scale, int layer, string tag, out Rect footprint)
        {
            var rot = Quaternion.Euler(0f, yaw, 0f);
            var b = t.Bounds;
            var center = new Vector3(b.center.x, 0f, b.center.z) * scale;
            var local = floorLocal - rot * center - Vector3.up * (t.Bottom * scale);
            var go = VanillaProps.Spawn(t, parent, parent.TransformPoint(local), parent.rotation * rot, scale);
            go.transform.localPosition = local;
            go.transform.localRotation = rot;
            var col = new GameObject("Col");
            col.transform.SetParent(go.transform, false);
            col.layer = layer;
            try
            {
                col.tag = tag;
            }
            catch (UnityException)
            {
            }
            var box = col.AddComponent<BoxCollider>();
            box.center = b.center;
            box.size = b.size;
            foreach (var r in go.GetComponentsInChildren<Renderer>())
            {
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            }
            // retângulo ocupado no chão (o giro é sempre múltiplo de 90°)
            var ext = rot * new Vector3(b.size.x * scale / 2f, 0f, b.size.z * scale / 2f);
            float ex = Mathf.Abs(ext.x), ez = Mathf.Abs(ext.z);
            var size = new Vector3(b.size.x, 0f, b.size.z) * scale;
            var r0 = rot * new Vector3(size.x / 2f, 0f, size.z / 2f);
            var r1 = rot * new Vector3(size.x / 2f, 0f, -size.z / 2f);
            ex = Mathf.Max(Mathf.Abs(r0.x), Mathf.Abs(r1.x));
            ez = Mathf.Max(Mathf.Abs(r0.z), Mathf.Abs(r1.z));
            footprint = Rect.MinMaxRect(floorLocal.x - ex, floorLocal.z - ez, floorLocal.x + ex, floorLocal.z + ez);
            return go;
        }
    }
}

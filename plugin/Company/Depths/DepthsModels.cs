using System.Collections.Generic;
using BowserMod.Assets;
using UnityEngine;

namespace BowserMod.Company
{
    /// <summary>
    /// Modelos 3D prontos (CC0, Poly Haven, em assets/depths) nas salas das profundezas, no lugar dos props feitos de
    /// caixas. Cada modelo entra por um "pivô" (quadro da sala) e é encostado pelo ponto de apoio certo:
    ///   Floor   - meio da base no ponto (em pé no chão ou numa prateleira);
    ///   Wall    - meio das costas no ponto, de frente para "facing" (encostado na parede);
    ///   Ceiling - meio do topo no ponto (pendurado).
    /// Escala padrão = Prop (1,35): os modelos são do tamanho real de uma pessoa de 1,8 m e o funcionário tem ~2,5 m.
    /// Se o arquivo não existir, devolve null e quem chamou usa o prop antigo.
    /// </summary>
    internal partial class DepthsManager
    {
        internal enum Anchor { Floor, Wall, Ceiling }

        /// <summary>
        /// Põe o modelo <paramref name="name"/> (assets/depths/name.glb) em <paramref name="at"/>, virado para
        /// <paramref name="facing"/> (+Z do modelo). <paramref name="nodes"/>: só esses nós (kits com várias peças num
        /// arquivo); o resto é desligado. <paramref name="claim"/>: reserva o chão (e desiste se já estiver ocupado).
        /// </summary>
        private GameObject Model(FacilityKit k, string name, Vector3 at, Vector3 facing, Anchor anchor = Anchor.Floor,
            float scale = Prop, string[] nodes = null, bool collider = true, bool claim = true, float yawOffset = 0f)
        {
            var model = ModAssets.Depths(name);
            if (model == null)
            {
                return null;
            }
            facing.y = 0f;
            var rot = Quaternion.LookRotation(facing.sqrMagnitude > 1e-4f ? facing.normalized : Vector3.forward) * Quaternion.Euler(0f, yawOffset, 0f);
            var pivot = new GameObject("Model." + name).transform;
            pivot.SetParent(k.Root, false);
            pivot.localRotation = rot;
            var go = model.Spawn(Vector3.zero, Quaternion.identity, scale, pivot);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            if (nodes != null)
            {
                KeepNodes(go.transform, nodes);
            }
            // caixa do que sobrou, no quadro do pivô (exata: malha a malha, sem o AABB do mundo)
            if (!LocalBounds(go.transform, pivot, out var b))
            {
                Object.Destroy(pivot.gameObject);
                return null;
            }
            Vector3 anchorPoint;
            switch (anchor)
            {
                case Anchor.Wall: anchorPoint = new Vector3(b.center.x, b.center.y, b.min.z); break;
                case Anchor.Ceiling: anchorPoint = new Vector3(b.center.x, b.max.y, b.center.z); break;
                default: anchorPoint = new Vector3(b.center.x, b.min.y, b.center.z); break;
            }
            go.transform.localPosition = -anchorPoint;
            pivot.localPosition = at;
            b.center -= anchorPoint;
            if (claim && anchor != Anchor.Ceiling)
            {
                var c0 = at + rot * new Vector3(b.min.x, 0f, b.min.z);
                var c1 = at + rot * new Vector3(b.max.x, 0f, b.max.z);
                if (!Claim(Vector3.Min(c0, c1), Vector3.Max(c0, c1)))
                {
                    Object.Destroy(pivot.gameObject);
                    return null;
                }
            }
            if (collider)
            {
                var col = new GameObject("Col");
                col.transform.SetParent(pivot, false);
                col.transform.localPosition = b.center;
                col.layer = k.Layer;
                try
                {
                    if (!string.IsNullOrEmpty(k.Tag))
                    {
                        col.tag = k.Tag;
                    }
                }
                catch (UnityException)
                {
                }
                col.AddComponent<BoxCollider>().size = b.size;
            }
            return pivot.gameObject;
        }

        /// <summary>Desliga tudo que não estiver sob um dos nós pedidos (nomes exatos) e traz o primeiro nó para a origem.</summary>
        private static void KeepNodes(Transform root, string[] names)
        {
            var keep = new List<Transform>();
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                if (System.Array.IndexOf(names, t.name) >= 0)
                {
                    keep.Add(t);
                }
            }
            if (keep.Count == 0)
            {
                Plugin.Log.LogWarning($"Company depths: model {root.name} has none of the nodes {string.Join(", ", names)}");
                return;
            }
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                bool under = false;
                foreach (var t in keep)
                {
                    if (r.transform == t || r.transform.IsChildOf(t))
                    {
                        under = true;
                        break;
                    }
                }
                if (!under)
                {
                    r.gameObject.SetActive(false);
                }
            }
        }

        /// <summary>Caixa das malhas ativas de <paramref name="root"/> no quadro de <paramref name="frame"/>.</summary>
        private static bool LocalBounds(Transform root, Transform frame, out Bounds b)
        {
            b = default;
            bool any = false;
            foreach (var mf in root.GetComponentsInChildren<MeshFilter>(false))
            {
                if (mf.sharedMesh == null || mf.GetComponent<Renderer>() == null)
                {
                    continue;
                }
                var mb = mf.sharedMesh.bounds;
                var m = frame.worldToLocalMatrix * mf.transform.localToWorldMatrix;
                for (int i = 0; i < 8; i++)
                {
                    var p = m.MultiplyPoint3x4(new Vector3(
                        (i & 1) == 0 ? mb.min.x : mb.max.x,
                        (i & 2) == 0 ? mb.min.y : mb.max.y,
                        (i & 4) == 0 ? mb.min.z : mb.max.z));
                    if (!any)
                    {
                        b = new Bounds(p, Vector3.zero);
                        any = true;
                    }
                    else
                    {
                        b.Encapsulate(p);
                    }
                }
            }
            return any;
        }

        /// <summary>
        /// Alturas (quadro da sala) das superfícies de um móvel (prateleiras, tampo) no ponto xz dado, de cima para
        /// baixo: raio contra as malhas do próprio móvel (colisores de malha temporários). Assim o que vai em cima
        /// encosta de verdade, nada flutua.
        /// </summary>
        private List<float> Surfaces(FacilityKit k, GameObject furniture, Vector3 localXZ, float minGap = 0.18f)
        {
            var result = new List<float>();
            if (furniture == null)
            {
                return result;
            }
            var temp = new List<MeshCollider>();
            foreach (var mf in furniture.GetComponentsInChildren<MeshFilter>(false))
            {
                if (mf.sharedMesh != null && mf.GetComponent<Renderer>() != null)
                {
                    var mc = mf.gameObject.AddComponent<MeshCollider>();
                    mc.sharedMesh = mf.sharedMesh;
                    temp.Add(mc);
                }
            }
            Physics.SyncTransforms();
            var top = k.Root.TransformPoint(localXZ + Vector3.up * 12f);
            float y = float.MaxValue;
            for (int guard = 0; guard < 10; guard++)
            {
                var from = new Vector3(top.x, Mathf.Min(top.y, y), top.z);
                float best = float.MaxValue;
                RaycastHit bestHit = default;
                foreach (var mc in temp)
                {
                    if (mc.Raycast(new Ray(from, Vector3.down), out var hit, 20f) && hit.distance < best && hit.normal.y > 0.7f)
                    {
                        best = hit.distance;
                        bestHit = hit;
                    }
                }
                if (best == float.MaxValue)
                {
                    break;
                }
                float ly = k.Root.InverseTransformPoint(bestHit.point).y;
                if (result.Count == 0 || result[result.Count - 1] - ly >= minGap)
                {
                    result.Add(ly);
                }
                y = bestHit.point.y - 0.03f;
            }
            foreach (var mc in temp)
            {
                Object.Destroy(mc);
            }
            return result;
        }
    }
}

using System.Collections.Generic;
using UnityEngine;

namespace BowserMod.Assets
{
    /// <summary>
    /// Malhas, materiais e texturas criados em código para um objeto: o Unity não os apaga junto com o GameObject,
    /// então ficariam na memória a cada rodada. Este componente guarda a lista e apaga tudo quando o dono some.
    /// </summary>
    internal sealed class OwnedAssets : MonoBehaviour
    {
        private readonly HashSet<Object> owned = new HashSet<Object>();

        public static T Track<T>(GameObject owner, T asset) where T : Object
        {
            if (owner != null && asset != null)
            {
                var o = owner.GetComponent<OwnedAssets>() ?? owner.AddComponent<OwnedAssets>();
                o.owned.Add(asset);
            }
            return asset;
        }

        /// <summary>Todas as malhas dos MeshFilter/MeshCollider embaixo de <paramref name="owner"/> (só quando todas foram feitas para ele).</summary>
        public static void TrackChildMeshes(GameObject owner)
        {
            foreach (var mf in owner.GetComponentsInChildren<MeshFilter>(true))
            {
                Track(owner, mf.sharedMesh);
            }
            foreach (var mc in owner.GetComponentsInChildren<MeshCollider>(true))
            {
                Track(owner, mc.sharedMesh);
            }
        }

        private void OnDestroy()
        {
            foreach (var a in owned)
            {
                if (a != null)
                {
                    Destroy(a);
                }
            }
            owned.Clear();
        }
    }
}

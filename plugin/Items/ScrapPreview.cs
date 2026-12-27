using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace BowserMod.Items
{
    /// <summary>
    /// The little turning picture in "... collected!". The game makes it from the prefab, and most of our items put their model on when they come into the world: their picture was
    /// empty. For those it is made from the meshes of the thing itself.
    /// </summary>
    [HarmonyPatch(typeof(HUDManager), nameof(HUDManager.DisplayNewScrapFound))]
    internal static class ScrapPreview
    {
        /// <summary>The largest side in the picture, before the game's own four times.</summary>
        private const float Fit = 0.42f;

        internal struct Shown
        {
            public GrabbableObject Item;
            public Transform Box;
        }

        [HarmonyPrefix]
        private static void Before(HUDManager __instance, List<GrabbableObject> ___itemsToBeDisplayed, int ___nextBoxIndex, out Shown __state)
        {
            __state = default;
            var item = ___itemsToBeDisplayed.Count > 0 ? ___itemsToBeDisplayed[0] : null;
            if (item != null && item.GetType().Assembly == typeof(Plugin).Assembly)
            {
                __state = new Shown { Item = item, Box = __instance.ScrapItemBoxes[___nextBoxIndex].itemObjectContainer };
            }
        }

        [HarmonyPostfix]
        private static void After(HUDManager __instance, Shown __state)
        {
            if (__state.Item == null || __state.Box == null || __state.Box.childCount == 0)
            {
                return;
            }
            var made = __state.Box.GetChild(__state.Box.childCount - 1);
            if (made.GetComponentInChildren<Renderer>() != null)
            {
                return;
            }
            var parts = new List<(Mesh mesh, Matrix4x4 at, int slots)>();
            // upright, the way it was modelled, not the way it happens to lie there
            var frame = __state.Item.transform.Find("Model");
            var into = (frame != null ? frame : __state.Item.transform).worldToLocalMatrix;
            var all = new Bounds();
            foreach (var r in __state.Item.GetComponentsInChildren<Renderer>())
            {
                if (r.gameObject.layer == 22 || !(r is MeshRenderer || r is SkinnedMeshRenderer))
                {
                    continue;
                }
                var mesh = r is SkinnedMeshRenderer s ? s.sharedMesh : r.GetComponent<MeshFilter>()?.sharedMesh;
                if (mesh == null || r.shadowCastingMode == UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly)
                {
                    continue;
                }
                var m = into * r.transform.localToWorldMatrix;
                for (int i = 0; i < 8; i++)
                {
                    var corner = m.MultiplyPoint3x4(mesh.bounds.center + Vector3.Scale(mesh.bounds.extents, new Vector3((i & 1) * 2 - 1, (i & 2) - 1, (i & 4) / 2 - 1)));
                    if (parts.Count == 0 && i == 0)
                    {
                        all = new Bounds(corner, Vector3.zero);
                    }
                    all.Encapsulate(corner);
                }
                parts.Add((mesh, m, Mathf.Max(1, r.sharedMaterials.Length)));
            }
            if (parts.Count == 0)
            {
                return;
            }
            float size = Fit / Mathf.Max(0.05f, Mathf.Max(all.size.x, Mathf.Max(all.size.y, all.size.z)));
            foreach (var (mesh, at, slots) in parts)
            {
                var g = new GameObject("Part") { layer = 5 };
                g.transform.SetParent(made, false);
                g.transform.localPosition = (at.MultiplyPoint3x4(Vector3.zero) - all.center) * size;
                g.transform.localRotation = at.rotation;
                g.transform.localScale = at.lossyScale * size;
                g.AddComponent<MeshFilter>().sharedMesh = mesh;
                var r = g.AddComponent<MeshRenderer>();
                var look = new Material[slots];
                for (int i = 0; i < slots; i++)
                {
                    look[i] = __instance.hologramMaterial;
                }
                r.sharedMaterials = look;
                r.rendererPriority = 70;
            }
        }
    }
}

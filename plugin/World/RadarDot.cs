using BowserMod.Assets;
using UnityEngine;

namespace BowserMod.World
{
    /// <summary>
    /// O ponto vermelho no monitor da nave para os monstros do mod, que não vêm de um prefab do jogo. A câmera do
    /// radar só enxerga a camada MapRadar e as câmeras dos jogadores não: só aparece no monitor.
    /// </summary>
    internal static class RadarDot
    {
        private const int LayerMapRadar = 14;
        private const float Size = 1.8f;
        private const float Height = 1.5f; // dentro dos planos de corte do radar, no mesmo andar do monstro
        private static Material material;

        public static void Add(Transform parent)
        {
            if (material == null)
            {
                material = MaterialFactory.CreateUnlitCutout("RadarDot", null);
                material.SetColor("_UnlitColor", new Color(1f, 0.1f, 0.08f));
            }
            var dot = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            dot.name = "BowserMod.RadarDot";
            Object.Destroy(dot.GetComponent<Collider>());
            dot.layer = LayerMapRadar;
            dot.transform.SetParent(parent, false);
            dot.transform.localPosition = Vector3.up * Height;
            dot.transform.localScale = new Vector3(Size, 0.1f, Size);
            var r = dot.GetComponent<MeshRenderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
    }
}

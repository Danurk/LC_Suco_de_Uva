using UnityEngine;

namespace BowserMod.World
{
    /// <summary>
    /// Nó de scan do Lethal Company (botão direito): objeto na camada ScanNode com collider e
    /// ScanNodeProperties, como os monstros e as minas do jogo.
    /// </summary>
    internal static class ScanNode
    {
        private const int LayerScanNode = 22;

        /// <summary>nodeType do jogo: 0 = ponto de interesse (azul), 1 = perigo (vermelho), 2 = scrap (verde).</summary>
        public const int Info = 0;
        public const int Danger = 1;

        public static ScanNodeProperties Create(Transform parent, Vector3 localPosition, string header, string sub, int nodeType,
            int minRange = 1, int maxRange = 60, bool requiresLineOfSight = true)
        {
            var go = new GameObject("BowserMod.ScanNode");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPosition;
            go.layer = LayerScanNode;
            var box = go.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.size = Vector3.one;
            var node = go.AddComponent<ScanNodeProperties>();
            node.headerText = header;
            node.subText = sub;
            node.nodeType = nodeType;
            node.minRange = minRange;
            node.maxRange = maxRange;
            node.requiresLineOfSight = requiresLineOfSight;
            node.creatureScanID = -1;
            return node;
        }
    }
}

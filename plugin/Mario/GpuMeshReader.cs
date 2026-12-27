using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace BowserMod.Mario
{
    /// <summary>
    /// Lê vértices e triângulos de malhas sem acesso pela CPU (isReadable = false, comum nas malhas
    /// do jogo) direto dos buffers da placa de vídeo. Resultado guardado por malha.
    /// </summary>
    internal static class GpuMeshReader
    {
        private static readonly Dictionary<Mesh, (Vector3[] verts, int[] tris)> cache = new Dictionary<Mesh, (Vector3[], int[])>();

        public static bool TryRead(Mesh mesh, out Vector3[] verts, out int[] tris)
        {
            if (cache.TryGetValue(mesh, out var hit))
            {
                verts = hit.verts;
                tris = hit.tris;
                return verts != null;
            }
            verts = null;
            tris = null;
            try
            {
                Read(mesh, out verts, out tris);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Mario collision: GPU read of mesh '{mesh.name}' failed: {e.Message}");
                verts = null;
                tris = null;
            }
            cache[mesh] = (verts, tris);
            return verts != null;
        }

        private static void Read(Mesh mesh, out Vector3[] verts, out int[] tris)
        {
            verts = null;
            tris = null;
            if (!mesh.HasVertexAttribute(VertexAttribute.Position)
                || mesh.GetVertexAttributeFormat(VertexAttribute.Position) != VertexAttributeFormat.Float32
                || mesh.GetVertexAttributeDimension(VertexAttribute.Position) < 3)
            {
                return;
            }
            int stream = mesh.GetVertexAttributeStream(VertexAttribute.Position);
            int offset = mesh.GetVertexAttributeOffset(VertexAttribute.Position);
            int stride = mesh.GetVertexBufferStride(stream);
            int count = mesh.vertexCount;

            var raw = new byte[count * stride];
            using (var vb = mesh.GetVertexBuffer(stream))
            {
                vb.GetData(raw, 0, 0, Math.Min(raw.Length, vb.count * vb.stride));
            }
            verts = new Vector3[count];
            for (int i = 0; i < count; i++)
            {
                int o = i * stride + offset;
                verts[i] = new Vector3(BitConverter.ToSingle(raw, o), BitConverter.ToSingle(raw, o + 4), BitConverter.ToSingle(raw, o + 8));
            }

            int[] indices;
            using (var ib = mesh.GetIndexBuffer())
            {
                if (mesh.indexFormat == IndexFormat.UInt16)
                {
                    var shorts = new ushort[ib.count];
                    ib.GetData(shorts);
                    indices = new int[shorts.Length];
                    for (int i = 0; i < shorts.Length; i++)
                    {
                        indices[i] = shorts[i];
                    }
                }
                else
                {
                    indices = new int[ib.count];
                    ib.GetData(indices);
                }
            }

            var list = new List<int>(indices.Length);
            for (int s = 0; s < mesh.subMeshCount; s++)
            {
                var sub = mesh.GetSubMesh(s);
                if (sub.topology != MeshTopology.Triangles)
                {
                    continue;
                }
                for (int i = 0; i < sub.indexCount; i++)
                {
                    int v = indices[sub.indexStart + i] + sub.baseVertex;
                    list.Add(v);
                }
            }
            tris = list.ToArray();
        }
    }
}

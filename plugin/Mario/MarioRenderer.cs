using System.Collections.Generic;
using System.Runtime.InteropServices;
using BowserMod.Assets;
using UnityEngine;

namespace BowserMod.Mario
{
    /// <summary>
    /// Malha do Mario a partir dos buffers do libsm64. O libsm64 entrega cor por vértice (a cor do
    /// material) e UV num atlas de 11 texturas com transparência, e espera um shader que misture
    /// as duas; o HDRP/Lit não usa cor de vértice, então aqui cada textura é "pintada" sobre a cor
    /// do material num atlas próprio (e as partes sem textura viram quadrados de cor sólida).
    /// </summary>
    internal class MarioRenderer
    {
        private const int Slot = 64;          // cada textura do libsm64 tem 64 x 64
        private const int SlotsPerRow = 16;
        private const int MaxSlots = 64;

        // atlas compartilhado por todos os Marios
        private static Texture2D atlas;
        private static Material material;
        private static readonly Dictionary<long, int> slots = new Dictionary<long, int>();

        public readonly GameObject Root;
        private readonly Mesh mesh;
        private readonly float[] posBuf = new float[9 * LibSm64.GeoMaxTriangles];
        private readonly float[] nrmBuf = new float[9 * LibSm64.GeoMaxTriangles];
        private readonly float[] colBuf = new float[9 * LibSm64.GeoMaxTriangles];
        private readonly float[] uvBuf = new float[6 * LibSm64.GeoMaxTriangles];
        private readonly GCHandle[] handles;
        public LibSm64.GeometryBuffers Buffers;

        private readonly Vector3[] prev = new Vector3[3 * LibSm64.GeoMaxTriangles];
        private readonly Vector3[] curr = new Vector3[3 * LibSm64.GeoMaxTriangles];
        private readonly Vector3[] draw = new Vector3[3 * LibSm64.GeoMaxTriangles];
        private readonly Vector3[] normals = new Vector3[3 * LibSm64.GeoMaxTriangles];
        private readonly Vector2[] uvs = new Vector2[3 * LibSm64.GeoMaxTriangles];
        private int triCount;
        private int drawnCount;

        /// <summary>Altura (mundo) do ponto mais alto do Mario no último tick.</summary>
        public float TopY { get; private set; }
        private bool hasPrev;

        /// <summary>
        /// Vértices no espaço do Root (boneco de outro jogador: o Root vai até a posição recebida pela rede)
        /// em vez de no mundo pela âncora do Mario local.
        /// </summary>
        private readonly bool localSpace;

        public MarioRenderer(string name, int layer, bool localSpace = false)
        {
            this.localSpace = localSpace;
            handles = new[]
            {
                GCHandle.Alloc(posBuf, GCHandleType.Pinned), GCHandle.Alloc(nrmBuf, GCHandleType.Pinned),
                GCHandle.Alloc(colBuf, GCHandleType.Pinned), GCHandle.Alloc(uvBuf, GCHandleType.Pinned),
            };
            Buffers = new LibSm64.GeometryBuffers
            {
                position = handles[0].AddrOfPinnedObject(),
                normal = handles[1].AddrOfPinnedObject(),
                color = handles[2].AddrOfPinnedObject(),
                uv = handles[3].AddrOfPinnedObject(),
            };

            Root = new GameObject(name);
            Root.layer = layer;
            mesh = new Mesh { name = name };
            mesh.MarkDynamic();
            mesh.vertices = draw;
            mesh.normals = normals;
            mesh.uv = uvs;
            // espelho em X: a ordem dos vértices de cada triângulo é invertida
            var indices = new int[3 * LibSm64.GeoMaxTriangles];
            for (int t = 0; t < LibSm64.GeoMaxTriangles; t++)
            {
                indices[3 * t] = 3 * t;
                indices[3 * t + 1] = 3 * t + 2;
                indices[3 * t + 2] = 3 * t + 1;
            }
            mesh.triangles = indices;
            Root.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = Root.AddComponent<MeshRenderer>();
            r.sharedMaterial = SharedMaterial();
        }

        public void Destroy()
        {
            foreach (var h in handles)
            {
                if (h.IsAllocated)
                {
                    h.Free();
                }
            }
            Object.Destroy(mesh);
            Object.Destroy(Root);
        }

        public void SetVisible(bool visible)
        {
            var r = Root.GetComponent<MeshRenderer>();
            if (r.enabled != visible)
            {
                r.enabled = visible;
            }
        }

        /// <summary>Depois de cada sm64_mario_tick: guarda o quadro novo (o anterior vira base da interpolação).</summary>
        public void OnTick(Vector3 marioWorld)
        {
            int n = Mathf.Min(Buffers.numTrianglesUsed, LibSm64.GeoMaxTriangles);
            bool topologyChanged = n != triCount;
            for (int i = 0; i < 3 * n; i++)
            {
                prev[i] = curr[i];
                curr[i] = localSpace
                    ? new Vector3(-posBuf[3 * i], posBuf[3 * i + 1], posBuf[3 * i + 2]) * MarioRuntime.Scale
                    : MarioRuntime.ToWorld(posBuf[3 * i], posBuf[3 * i + 1], posBuf[3 * i + 2]);
                normals[i] = new Vector3(-nrmBuf[3 * i], nrmBuf[3 * i + 1], nrmBuf[3 * i + 2]);
            }
            float top = float.MinValue;
            for (int i = 0; i < 3 * n; i++)
            {
                if (curr[i].y > top)
                {
                    top = curr[i].y;
                }
            }
            TopY = n > 0 ? top : marioWorld.y;
            for (int t = 0; t < n; t++)
            {
                MapTriangleUv(t);
            }
            // triângulos que sobraram de um quadro com mais triângulos: degenerados em cima do Mario
            // (na origem do mundo eles esticavam a caixa da malha até lá)
            for (int i = 3 * n; i < 3 * triCount; i++)
            {
                curr[i] = prev[i] = marioWorld;
            }
            if (!hasPrev || topologyChanged)
            {
                for (int i = 0; i < 3 * n; i++)
                {
                    prev[i] = curr[i];
                }
            }
            hasPrev = true;
            triCount = n;
            mesh.normals = normals;
            mesh.uv = uvs;
        }

        /// <summary>Quadro desenhado entre os dois últimos ticks (alpha de 0 a 1).</summary>
        public void Interpolate(float alpha)
        {
            for (int i = 0; i < 3 * triCount; i++)
            {
                draw[i] = Vector3.LerpUnclamped(prev[i], curr[i], alpha);
            }
            var collapse = triCount > 0 ? draw[0] : Vector3.zero;
            for (int i = 3 * triCount; i < 3 * drawnCount; i++)
            {
                draw[i] = collapse;
            }
            drawnCount = triCount;
            mesh.vertices = draw;
            mesh.RecalculateBounds();
        }


        // ------------------------------------------------------------------
        // Atlas
        // ------------------------------------------------------------------

        private void MapTriangleUv(int t)
        {
            var color = new Color32(ToByte(colBuf[9 * t]), ToByte(colBuf[9 * t + 1]), ToByte(colBuf[9 * t + 2]), 255);
            float u0 = uvBuf[6 * t], v0 = uvBuf[6 * t + 1];
            // sem textura: o libsm64 manda UV (1, 1) nos três vértices
            bool textured = !(u0 >= 1f && v0 >= 1f && uvBuf[6 * t + 2] >= 1f && uvBuf[6 * t + 3] >= 1f);
            int tile = -1;
            if (textured)
            {
                float uc = (uvBuf[6 * t] + uvBuf[6 * t + 2] + uvBuf[6 * t + 4]) / 3f;
                tile = Mathf.Clamp((int)(uc * 11f), 0, 10);
            }
            int slot = SlotFor(tile, color);
            float sw = 1f / SlotsPerRow, sh = Slot / (float)atlas.height;
            float ox = (slot % SlotsPerRow) * sw, oy = (slot / SlotsPerRow) * sh;
            for (int k = 0; k < 3; k++)
            {
                if (tile < 0)
                {
                    uvs[3 * t + k] = new Vector2(ox + sw * 0.5f, oy + sh * 0.5f);
                    continue;
                }
                float lu = Mathf.Clamp(uvBuf[6 * t + 2 * k] * 11f - tile, 0.01f, 0.99f);
                float lv = Mathf.Clamp(uvBuf[6 * t + 2 * k + 1], 0.01f, 0.99f);
                uvs[3 * t + k] = new Vector2(ox + lu * sw, oy + lv * sh);
            }
        }

        private static byte ToByte(float f) => (byte)Mathf.Clamp(Mathf.RoundToInt(f * 255f), 0, 255);

        private static Material SharedMaterial()
        {
            if (material != null)
            {
                return material;
            }
            atlas = new Texture2D(Slot * SlotsPerRow, Slot * (MaxSlots / SlotsPerRow), TextureFormat.RGBA32, false)
            {
                name = "mario_atlas",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
            };
            material = MaterialFactory.CreateLit("mario", atlas, Color.white, "OPAQUE", 0.5f, false);
            return material;
        }

        /// <summary>Quadrado do atlas para (textura, cor): a textura do libsm64 sobre a cor do material.</summary>
        private static int SlotFor(int tile, Color32 color)
        {
            long key = ((long)(tile + 1) << 32) | ((long)color.r << 16) | ((long)color.g << 8) | color.b;
            if (slots.TryGetValue(key, out int slot))
            {
                return slot;
            }
            slot = Mathf.Min(slots.Count, MaxSlots - 1);
            slots[key] = slot;
            var raw = MarioRuntime.RawTexture;
            var pixels = new Color32[Slot * Slot];
            for (int y = 0; y < Slot; y++)
            {
                for (int x = 0; x < Slot; x++)
                {
                    Color32 c = color;
                    if (tile >= 0)
                    {
                        int i = (y * LibSm64.TextureWidth + tile * Slot + x) * 4;
                        float a = raw[i + 3] / 255f;
                        c = new Color32(
                            (byte)Mathf.Lerp(color.r, raw[i], a),
                            (byte)Mathf.Lerp(color.g, raw[i + 1], a),
                            (byte)Mathf.Lerp(color.b, raw[i + 2], a), 255);
                    }
                    pixels[y * Slot + x] = c;
                }
            }
            atlas.SetPixels32((slot % SlotsPerRow) * Slot, (slot / SlotsPerRow) * Slot, Slot, Slot, pixels);
            atlas.Apply(false);
            return slot;
        }
    }
}

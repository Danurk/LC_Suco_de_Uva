using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;
using Random = System.Random;

namespace BowserMod.Company
{
    /// <summary>
    /// O buraco que a broca abre na parede gigante da Company.
    ///
    /// A parede (objeto "Cube.003", material GiantWall) faz parte de um static batch: a malha dela está junto com
    /// outras numa malha combinada, já em coordenadas do mundo, e sem cópia na CPU. Lemos os buffers da placa de
    /// vídeo, refazemos só as partes desse objeto numa malha nova e recortamos um círculo nas faces da frente e de
    /// trás (cada triângulo que encosta no círculo vira os pedaços "triângulo menos círculo", com UV/normal
    /// interpolados). A malha original e o collider dela ficam desligados enquanto o buraco existe.
    ///
    /// Atrás da parede, um túnel escavado (com chão e uma rampa de entulho para subir do piso da broca até o buraco)
    /// que se alarga e termina no paredão de concreto da instalação escondida (<see cref="HiddenFacility"/>); sem a
    /// instalação, termina em rocha.
    /// </summary>
    internal partial class WallHole
    {
        public const float Radius = 2.15f;
        private const int Sides = 24;
        /// <summary>Quanto o chão do túnel fica abaixo do eixo do buraco.</summary>
        public const float FloorDrop = 1.45f;
        private const float CavityLength = 4.8f;
        /// <summary>Raio do túnel onde ele encontra o paredão (cabe o portão e a fechadura) e o trecho em que alarga.</summary>
        private const float FlareRadius = 3.4f;
        private const float FlareLength = 2.4f;

        public GameObject Root;
        private Renderer originalRenderer;
        private Collider originalCollider;

        /// <summary>Espessura da parede no eixo do buraco (medida no recorte).</summary>
        public float Thickness { get; private set; }

        /// <summary>Distância (da face da parede, no eixo) até o paredão onde o túnel termina; 0 = termina em rocha.</summary>
        public float TunnelEnd { get; private set; }

        public static WallHole Open(Scene scene, MeshRenderer wall, Collider wallCollider, Vector3 center, Vector3 dir, Material rock, Material darkRock,
            int floorLayer, string floorTag, bool animate, float minTunnelEnd)
        {
            dir.y = 0f;
            dir.Normalize();
            var hole = new WallHole { originalRenderer = wall, originalCollider = wallCollider };
            hole.Root = new GameObject("BowserMod.CompanyWallHole");
            SceneManager.MoveGameObjectToScene(hole.Root, scene);

            var across = Vector3.Cross(Vector3.up, dir).normalized;
            var ring = new Vector2[Sides];
            for (int i = 0; i < Sides; i++)
            {
                float a = (i + 0.5f) / Sides * Mathf.PI * 2f;
                ring[i] = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * Radius;
            }

            float[] front = null, back = null;
            try
            {
                var newWall = CutWall(wall, center, dir, across, ring, out front, out back);
                if (newWall == null)
                {
                    Object.Destroy(hole.Root);
                    return null;
                }
                var go = new GameObject("WallWithHole");
                go.transform.SetParent(hole.Root.transform, false);
                go.layer = wall.gameObject.layer;
                go.tag = wall.gameObject.tag;
                go.AddComponent<MeshFilter>().sharedMesh = newWall;
                var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterials = wall.sharedMaterials;
                r.shadowCastingMode = wall.shadowCastingMode;
                r.allowOcclusionWhenDynamic = false;
                go.AddComponent<MeshCollider>().sharedMesh = newWall;
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("Company drill: could not cut the wall: " + e);
                Object.Destroy(hole.Root);
                return null;
            }
            wall.enabled = false;
            if (wallCollider != null)
            {
                wallCollider.enabled = false;
            }

            float tBack = back.Average();
            hole.Thickness = tBack - front.Average();
            hole.TunnelEnd = minTunnelEnd > 0f ? Mathf.Max(minTunnelEnd, back.Max() + 4.5f) : 0f;
            hole.BuildTunnel(center, dir, across, ring, front, back, rock, darkRock, floorLayer, floorTag);
            hole.BuildRubble(center, dir, across, rock, wall.sharedMaterials.FirstOrDefault(), floorLayer, floorTag, animate);
            try
            {
                hole.BuildBreachProps(center, dir, across, front, back);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Company drill: breach props failed: " + e);
            }
            // parede recortada, túnel e entulho: tudo feito para este buraco, apagado junto com ele
            BowserMod.Assets.OwnedAssets.TrackChildMeshes(hole.Root);
            return hole;
        }

        public void Undo()
        {
            if (Root != null)
            {
                Object.Destroy(Root);
            }
            if (originalRenderer != null)
            {
                originalRenderer.enabled = true;
            }
            if (originalCollider != null)
            {
                originalCollider.enabled = true;
            }
        }

        // ------------------------------------------------------------------ recorte

        private struct Attr
        {
            public VertexAttribute Kind;
            public VertexAttributeFormat Format;
            public int Dim, Stream, Offset;
        }

        /// <summary>Malha nova da parede (submalhas do renderer, em coordenadas do mundo) com o círculo recortado.</summary>
        private static Mesh CutWall(MeshRenderer wall, Vector3 center, Vector3 dir, Vector3 across, Vector2[] ring, out float[] front, out float[] back)
        {
            front = null;
            back = null;
            var mesh = wall.GetComponent<MeshFilter>()?.sharedMesh;
            if (mesh == null)
            {
                Plugin.Log.LogError("Company drill: the wall has no mesh.");
                return null;
            }
            int k = wall.sharedMaterials.Length;
            int first = 0;
            Matrix4x4 toWorld = Matrix4x4.identity;

            // atributos e buffers crus
            var attrs = new List<Attr>();
            foreach (var d in mesh.GetVertexAttributes())
            {
                attrs.Add(new Attr { Kind = d.attribute, Format = d.format, Dim = d.dimension, Stream = d.stream, Offset = mesh.GetVertexAttributeOffset(d.attribute) });
            }
            if (!attrs.Any(a => a.Kind == VertexAttribute.Position))
            {
                return null;
            }
            var raw = new Dictionary<int, byte[]>();
            var stride = new Dictionary<int, int>();
            foreach (int s in attrs.Select(a => a.Stream).Distinct())
            {
                stride[s] = mesh.GetVertexBufferStride(s);
                var bytes = new byte[mesh.vertexCount * stride[s]];
                using (var vb = mesh.GetVertexBuffer(s))
                {
                    vb.GetData(bytes, 0, 0, Math.Min(bytes.Length, vb.count * vb.stride));
                }
                raw[s] = bytes;
            }
            int[] indices;
            using (var ib = mesh.GetIndexBuffer())
            {
                if (mesh.indexFormat == IndexFormat.UInt16)
                {
                    var shorts = new ushort[ib.count];
                    ib.GetData(shorts);
                    indices = shorts.Select(x => (int)x).ToArray();
                }
                else
                {
                    indices = new int[ib.count];
                    ib.GetData(indices);
                }
            }

            if (wall.isPartOfStaticBatch)
            {
                var posAttr = attrs.First(a => a.Kind == VertexAttribute.Position);
                Bounds SubBounds(int s)
                {
                    var sub = mesh.GetSubMesh(s);
                    if (sub.bounds.size.sqrMagnitude > 1e-6f)
                    {
                        return sub.bounds;
                    }
                    // sem caixa guardada: calcula pelos vértices
                    var b = new Bounds();
                    bool any = false;
                    for (int i = 0; i < sub.indexCount; i++)
                    {
                        int v = indices[sub.indexStart + i] + sub.baseVertex;
                        var p4 = Decode(raw[posAttr.Stream], v * stride[posAttr.Stream] + posAttr.Offset, posAttr.Format, 3);
                        var p = new Vector3(p4.x, p4.y, p4.z);
                        if (any)
                        {
                            b.Encapsulate(p);
                        }
                        else
                        {
                            b = new Bounds(p, Vector3.zero);
                            any = true;
                        }
                    }
                    return b;
                }
                first = FindSubMeshes(mesh.subMeshCount, SubBounds, wall.bounds, k);
                if (first < 0)
                {
                    Plugin.Log.LogError($"Company drill: could not find the wall's part of the combined mesh '{mesh.name}' ({mesh.subMeshCount} parts).");
                    return null;
                }
            }
            else
            {
                k = Mathf.Min(k, mesh.subMeshCount);
                toWorld = wall.transform.localToWorldMatrix;
            }

            // vértices usados -> listas novas (cada atributo como até 4 floats)
            var data = new Dictionary<VertexAttribute, List<Vector4>>();
            foreach (var a in attrs)
            {
                data[a.Kind] = new List<Vector4>();
            }
            var remap = new Dictionary<int, int>();
            int Use(int old)
            {
                if (remap.TryGetValue(old, out int n))
                {
                    return n;
                }
                foreach (var a in attrs)
                {
                    data[a.Kind].Add(Decode(raw[a.Stream], old * stride[a.Stream] + a.Offset, a.Format, a.Dim));
                }
                n = data[VertexAttribute.Position].Count - 1;
                if (toWorld != Matrix4x4.identity)
                {
                    var p = data[VertexAttribute.Position][n];
                    var w = toWorld.MultiplyPoint3x4(new Vector3(p.x, p.y, p.z));
                    data[VertexAttribute.Position][n] = new Vector4(w.x, w.y, w.z, 1f);
                    if (data.TryGetValue(VertexAttribute.Normal, out var nl))
                    {
                        var nn = toWorld.MultiplyVector(new Vector3(nl[n].x, nl[n].y, nl[n].z)).normalized;
                        nl[n] = new Vector4(nn.x, nn.y, nn.z, 0f);
                    }
                    if (data.TryGetValue(VertexAttribute.Tangent, out var tl))
                    {
                        var tt = toWorld.MultiplyVector(new Vector3(tl[n].x, tl[n].y, tl[n].z)).normalized;
                        tl[n] = new Vector4(tt.x, tt.y, tt.z, tl[n].w);
                    }
                }
                remap[old] = n;
                return n;
            }
            Vector3 Pos(int i)
            {
                var p = data[VertexAttribute.Position][i];
                return new Vector3(p.x, p.y, p.z);
            }
            int Mix(int i0, int i1, int i2, Vector3 bary)
            {
                foreach (var a in attrs)
                {
                    var l = data[a.Kind];
                    var v = l[i0] * bary.x + l[i1] * bary.y + l[i2] * bary.z;
                    if (a.Kind == VertexAttribute.Normal || a.Kind == VertexAttribute.Tangent)
                    {
                        var xyz = new Vector3(v.x, v.y, v.z).normalized;
                        v = new Vector4(xyz.x, xyz.y, xyz.z, l[i0].w);
                    }
                    l.Add(v);
                }
                return data[VertexAttribute.Position].Count - 1;
            }

            Vector2 To2D(Vector3 p) => new Vector2(Vector3.Dot(p - center, across), p.y - center.y);
            var hole2D = ring;
            var frontT = new List<(Vector2[] tri, Vector3 p0, Vector3 n)>();
            var backT = new List<(Vector2[] tri, Vector3 p0, Vector3 n)>();
            var subTris = new List<int>[k];
            int cutCount = 0;
            for (int s = 0; s < k; s++)
            {
                subTris[s] = new List<int>();
                var sub = mesh.GetSubMesh(first + s);
                if (sub.topology != MeshTopology.Triangles)
                {
                    continue;
                }
                for (int i = 0; i + 2 < sub.indexCount; i += 3)
                {
                    int a = Use(indices[sub.indexStart + i] + sub.baseVertex);
                    int b = Use(indices[sub.indexStart + i + 1] + sub.baseVertex);
                    int c = Use(indices[sub.indexStart + i + 2] + sub.baseVertex);
                    Vector3 pa = Pos(a), pb = Pos(b), pc = Pos(c);
                    var cross = Vector3.Cross(pb - pa, pc - pa);
                    float area = cross.magnitude;
                    bool cut = false;
                    if (area > 1e-6f)
                    {
                        var n = cross / area;
                        float facing = Vector3.Dot(n, dir);
                        if (Mathf.Abs(facing) > 0.7f)
                        {
                            float t = Vector3.Dot(pa - center, n) / Vector3.Dot(dir, n);
                            if (t > -1.5f && t < 4f)
                            {
                                var q = new[] { To2D(pa), To2D(pb), To2D(pc) };
                                if (Overlaps(q, Radius))
                                {
                                    (facing < 0f ? frontT : backT).Add((q, pa, n));
                                    foreach (var piece in Subtract(q, hole2D))
                                    {
                                        var ids = piece.Select(bary => Mix(a, b, c, bary)).ToArray();
                                        for (int j = 1; j + 1 < ids.Length; j++)
                                        {
                                            AddTri(subTris[s], ids[0], ids[j], ids[j + 1], cross, Pos);
                                        }
                                    }
                                    cut = true;
                                    cutCount++;
                                }
                            }
                        }
                    }
                    if (!cut)
                    {
                        subTris[s].Add(a);
                        subTris[s].Add(b);
                        subTris[s].Add(c);
                    }
                }
            }
            if (cutCount == 0)
            {
                Plugin.Log.LogError("Company drill: no wall face found at the drill's line; the wall was not opened.");
                return null;
            }

            // espessura em cada ponto do anel: plano da face da frente e da face de trás
            front = new float[Sides];
            back = new float[Sides];
            for (int i = 0; i < Sides; i++)
            {
                var p = center + across * ring[i].x + Vector3.up * ring[i].y;
                front[i] = PlaneT(frontT, ring[i], p, dir, 0f);
                back[i] = PlaneT(backT, ring[i], p, dir, front[i] + 1.4f);
            }

            // malha nova
            var m = new Mesh { name = "BowserMod.CompanyWallWithHole", indexFormat = IndexFormat.UInt32 };
            var pos = data[VertexAttribute.Position].Select(v => new Vector3(v.x, v.y, v.z)).ToList();
            m.SetVertices(pos);
            foreach (var a in attrs)
            {
                var l = data[a.Kind];
                switch (a.Kind)
                {
                    case VertexAttribute.Normal:
                        m.SetNormals(l.Select(v => new Vector3(v.x, v.y, v.z)).ToList());
                        break;
                    case VertexAttribute.Tangent:
                        m.SetTangents(l);
                        break;
                    case VertexAttribute.Color:
                        m.SetColors(l.Select(v => new Color(v.x, v.y, v.z, a.Dim > 3 ? v.w : 1f)).ToList());
                        break;
                    default:
                        if (a.Kind >= VertexAttribute.TexCoord0 && a.Kind <= VertexAttribute.TexCoord7)
                        {
                            int ch = a.Kind - VertexAttribute.TexCoord0;
                            if (a.Dim <= 2)
                            {
                                m.SetUVs(ch, l.Select(v => new Vector2(v.x, v.y)).ToList());
                            }
                            else if (a.Dim == 3)
                            {
                                m.SetUVs(ch, l.Select(v => new Vector3(v.x, v.y, v.z)).ToList());
                            }
                            else
                            {
                                m.SetUVs(ch, l);
                            }
                        }
                        break;
                }
            }
            m.subMeshCount = k;
            for (int s = 0; s < k; s++)
            {
                m.SetTriangles(subTris[s], s, false);
            }
            m.RecalculateBounds();
            Plugin.Log.LogInfo($"Company drill: wall cut ({cutCount} face triangle(s), {pos.Count} vertices, parts {first}..{first + k - 1} of '{mesh.name}', " +
                $"wall {back.Average() - front.Average():0.00} m thick).");
            return m;
        }

        private static int FindSubMeshes(int subMeshCount, Func<int, Bounds> subBounds, Bounds target, int count)
        {
            int best = -1;
            float bestErr = float.MaxValue;
            var cache = new Dictionary<int, Bounds>();
            Bounds B(int s) => cache.TryGetValue(s, out var b) ? b : (cache[s] = subBounds(s));
            for (int f = 0; f + count <= subMeshCount; f++)
            {
                var u = B(f);
                for (int j = 1; j < count; j++)
                {
                    u.Encapsulate(B(f + j));
                }
                float err = (u.center - target.center).magnitude + (u.size - target.size).magnitude;
                if (err < bestErr)
                {
                    bestErr = err;
                    best = f;
                }
            }
            if (bestErr > 0.5f)
            {
                Plugin.Log.LogWarning($"Company drill: best combined-mesh match for the wall is off by {bestErr:0.00} m.");
                return bestErr < 5f ? best : -1;
            }
            return best;
        }

        private static void AddTri(List<int> list, int a, int b, int c, Vector3 facing, Func<int, Vector3> pos)
        {
            var n = Vector3.Cross(pos(b) - pos(a), pos(c) - pos(a));
            if (n.sqrMagnitude < 1e-12f)
            {
                return;
            }
            if (Vector3.Dot(n, facing) < 0f)
            {
                (b, c) = (c, b);
            }
            list.Add(a);
            list.Add(b);
            list.Add(c);
        }

        /// <summary>Distância ao longo do eixo até o plano do triângulo (da lista) que cobre o ponto do anel.</summary>
        private static float PlaneT(List<(Vector2[] tri, Vector3 p0, Vector3 n)> faces, Vector2 at, Vector3 p, Vector3 dir, float fallback)
        {
            float best = fallback;
            float bestOut = float.MaxValue;
            foreach (var f in faces)
            {
                float outside = OutsideBy(f.tri, at);
                if (outside < bestOut)
                {
                    bestOut = outside;
                    best = Vector3.Dot(f.p0 - p, f.n) / Vector3.Dot(dir, f.n);
                }
            }
            return best;
        }

        /// <summary>0 se o ponto está dentro do triângulo 2D; senão, o quanto está fora (aprox.).</summary>
        private static float OutsideBy(Vector2[] t, Vector2 p)
        {
            float s = Mathf.Sign(Cross(t[1] - t[0], t[2] - t[0]));
            float worst = 0f;
            for (int i = 0; i < 3; i++)
            {
                var a = t[i];
                var b = t[(i + 1) % 3];
                var e = b - a;
                float d = Cross(e, p - a) * s / Mathf.Max(1e-6f, e.magnitude);
                worst = Mathf.Max(worst, -d);
            }
            return worst;
        }

        private static bool Overlaps(Vector2[] t, float r)
        {
            float minX = Mathf.Min(t[0].x, t[1].x, t[2].x), maxX = Mathf.Max(t[0].x, t[1].x, t[2].x);
            float minY = Mathf.Min(t[0].y, t[1].y, t[2].y), maxY = Mathf.Max(t[0].y, t[1].y, t[2].y);
            if (maxX < -r || minX > r || maxY < -r || minY > r)
            {
                return false;
            }
            return OutsideBy(t, Vector2.zero) < r;
        }

        private static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;

        /// <summary>
        /// Triângulo menos polígono convexo (anti-horário): para cada lado do polígono, a parte do que sobrou que fica
        /// do lado de fora desse lado é um pedaço (convexo); o resto segue para o próximo lado. Cada ponto vem em
        /// coordenadas baricêntricas do triângulo original.
        /// </summary>
        private static List<Vector3[]> Subtract(Vector2[] tri, Vector2[] hole)
        {
            var pieces = new List<Vector3[]>();
            var rest = new List<(Vector2 p, Vector3 b)>
            {
                (tri[0], new Vector3(1, 0, 0)), (tri[1], new Vector3(0, 1, 0)), (tri[2], new Vector3(0, 0, 1)),
            };
            for (int i = 0; i < hole.Length && rest.Count >= 3; i++)
            {
                var h0 = hole[i];
                var h1 = hole[(i + 1) % hole.Length];
                var outside = Clip(rest, h0, h1, false);
                if (outside.Count >= 3 && Mathf.Abs(Area(outside)) > 1e-5f)
                {
                    pieces.Add(outside.Select(x => x.b).ToArray());
                }
                rest = Clip(rest, h0, h1, true);
            }
            return pieces;
        }

        private static List<(Vector2 p, Vector3 b)> Clip(List<(Vector2 p, Vector3 b)> poly, Vector2 h0, Vector2 h1, bool keepInside)
        {
            var o = new List<(Vector2 p, Vector3 b)>();
            var e = h1 - h0;
            float Side(Vector2 p) => (keepInside ? 1f : -1f) * Cross(e, p - h0);
            for (int i = 0; i < poly.Count; i++)
            {
                var a = poly[i];
                var b = poly[(i + 1) % poly.Count];
                float sa = Side(a.p), sb = Side(b.p);
                if (sa >= 0f)
                {
                    o.Add(a);
                }
                if ((sa >= 0f) != (sb >= 0f))
                {
                    float t = sa / (sa - sb);
                    o.Add((Vector2.Lerp(a.p, b.p, t), Vector3.Lerp(a.b, b.b, t)));
                }
            }
            return o;
        }

        private static float Area(List<(Vector2 p, Vector3 b)> poly)
        {
            float a = 0f;
            for (int i = 0; i < poly.Count; i++)
            {
                a += Cross(poly[i].p, poly[(i + 1) % poly.Count].p);
            }
            return a / 2f;
        }

        private static Vector4 Decode(byte[] raw, int o, VertexAttributeFormat f, int dim)
        {
            var v = new Vector4(0, 0, 0, 1);
            for (int i = 0; i < Mathf.Min(dim, 4); i++)
            {
                float x;
                switch (f)
                {
                    case VertexAttributeFormat.Float32: x = BitConverter.ToSingle(raw, o + 4 * i); break;
                    case VertexAttributeFormat.Float16: x = Mathf.HalfToFloat(BitConverter.ToUInt16(raw, o + 2 * i)); break;
                    case VertexAttributeFormat.UNorm8: x = raw[o + i] / 255f; break;
                    case VertexAttributeFormat.SNorm8: x = Mathf.Max((sbyte)raw[o + i] / 127f, -1f); break;
                    case VertexAttributeFormat.UNorm16: x = BitConverter.ToUInt16(raw, o + 2 * i) / 65535f; break;
                    case VertexAttributeFormat.SNorm16: x = Mathf.Max(BitConverter.ToInt16(raw, o + 2 * i) / 32767f, -1f); break;
                    case VertexAttributeFormat.UInt8: x = raw[o + i]; break;
                    case VertexAttributeFormat.SInt8: x = (sbyte)raw[o + i]; break;
                    case VertexAttributeFormat.UInt16: x = BitConverter.ToUInt16(raw, o + 2 * i); break;
                    case VertexAttributeFormat.SInt16: x = BitConverter.ToInt16(raw, o + 2 * i); break;
                    case VertexAttributeFormat.UInt32: x = BitConverter.ToUInt32(raw, o + 4 * i); break;
                    case VertexAttributeFormat.SInt32: x = BitConverter.ToInt32(raw, o + 4 * i); break;
                    default: x = 0f; break;
                }
                v[i] = x;
            }
            return v;
        }

        // ------------------------------------------------------------------ túnel

        private void BuildTunnel(Vector3 center, Vector3 dir, Vector3 across, Vector2[] ring, float[] front, float[] back, Material rock, Material darkRock,
            int floorLayer, string floorTag)
        {
            var rng = new Random(7);
            Vector3 Ring(int i, float r, float t) => center + across * (ring[i].x / Radius * r) + Vector3.up * (ring[i].y / Radius * r) + dir * t;
            Vector3 Inward(int i) => -(across * ring[i].x + Vector3.up * ring[i].y).normalized;

            // revestimento do buraco, atravessando a espessura da parede
            var lining = new MeshBuilder();
            float circ = 2f * Mathf.PI * Radius;
            for (int i = 0; i < Sides; i++)
            {
                int j = (i + 1) % Sides;
                float u0 = (float)i / Sides * circ * 0.5f, u1 = (float)(i + 1) / Sides * circ * 0.5f;
                int a = lining.Add(Ring(i, Radius, front[i] - 0.01f), Inward(i), new Vector2(u0, front[i] * 0.5f));
                int b = lining.Add(Ring(j, Radius, front[j] - 0.01f), Inward(j), new Vector2(u1, front[j] * 0.5f));
                int c = lining.Add(Ring(j, Radius, back[j] + 0.01f), Inward(j), new Vector2(u1, back[j] * 0.5f));
                int d = lining.Add(Ring(i, Radius, back[i] + 0.01f), Inward(i), new Vector2(u0, back[i] * 0.5f));
                var inward = Inward(i) + Inward(j);
                lining.Tri(a, b, c, inward);
                lining.Tri(a, c, d, inward);
            }
            Piece("HoleLining", lining.Build("BowserMod.HoleLining"), rock, collider: true, floorLayer, floorTag);

            // túnel escavado atrás da parede: anéis irregulares; termina num fundo de rocha ou, alargando, no paredão
            var cave = new MeshBuilder();
            bool toGate = TunnelEnd > 0f;
            float tEnd = toGate ? TunnelEnd + 0.12f : back.Average() + CavityLength;
            int rings = Mathf.CeilToInt((tEnd - back.Average()) / 0.6f);
            var idx = new int[rings + 1, Sides];
            for (int k = 0; k <= rings; k++)
            {
                float f = (float)k / rings;
                for (int i = 0; i < Sides; i++)
                {
                    float t = Mathf.Lerp(back[i], tEnd, f);
                    float r;
                    if (k == 0)
                    {
                        r = Radius;
                    }
                    else if (toGate)
                    {
                        float flare = Mathf.SmoothStep(0f, 1f, (t - (tEnd - FlareLength)) / FlareLength);
                        r = Mathf.Lerp(Radius * (1.05f + 0.22f * (float)rng.NextDouble()), FlareRadius * (0.99f + 0.04f * (float)rng.NextDouble()), flare);
                        if (k < rings)
                        {
                            t += (float)(rng.NextDouble() - 0.5) * 0.25f * (1f - flare);
                        }
                    }
                    else
                    {
                        r = Radius * (1.05f + 0.22f * (float)rng.NextDouble()) * (k == rings ? 0.8f : 1f);
                        t += (float)(rng.NextDouble() - 0.5) * 0.25f;
                    }
                    idx[k, i] = cave.Add(Ring(i, r, t), Vector3.zero, new Vector2((float)i / Sides * circ * 0.4f, (t - back[i]) * 0.5f));
                }
            }
            for (int k = 0; k < rings; k++)
            {
                for (int i = 0; i < Sides; i++)
                {
                    int j = (i + 1) % Sides;
                    var inward = Inward(i) + Inward(j);
                    cave.Tri(idx[k, i], idx[k, j], idx[k + 1, j], inward);
                    cave.Tri(idx[k, i], idx[k + 1, j], idx[k + 1, i], inward);
                }
            }
            if (!toGate)
            {
                int tip = cave.Add(center + dir * (tEnd + 0.9f) + Vector3.up * 0.2f, Vector3.zero, new Vector2(0, 0));
                for (int i = 0; i < Sides; i++)
                {
                    cave.Tri(idx[rings, i], idx[rings, (i + 1) % Sides], tip, -dir);
                }
            }
            Piece("Cave", cave.Build("BowserMod.Cave", recalcNormals: true), darkRock, collider: true, floorLayer, floorTag);

            // chão plano: estreito dentro da parede, largo na caverna
            float floorY = center.y - FloorDrop;
            float half = Mathf.Sqrt(Radius * Radius - FloorDrop * FloorDrop);
            float tFront = front.Min(), tBack = back.Max();
            FloorBox("HoleFloor", center, dir, across, floorY, tFront - 0.05f, tBack + 0.05f, half * 2f, rock, floorLayer, floorTag);
            float caveWidth = toGate ? 2f * Mathf.Sqrt(FlareRadius * FlareRadius - FloorDrop * FloorDrop) + 0.5f : Radius * 2.3f;
            FloorBox("CaveFloor", center, dir, across, floorY, tBack, toGate ? TunnelEnd + 0.1f : tBack + CavityLength + 0.4f, caveWidth, darkRock, floorLayer, floorTag);
        }

        private void FloorBox(string name, Vector3 center, Vector3 dir, Vector3 across, float topY, float t0, float t1, float width, Material mat,
            int layer, string tag)
        {
            const float thick = 0.35f;
            var mid = center + dir * ((t0 + t1) / 2f);
            mid.y = topY - thick / 2f;
            var mb = new MeshBuilder();
            mb.Box(Vector3.zero, Quaternion.identity, new Vector3(width, thick, t1 - t0), 0.5f);
            var go = Piece(name, mb.Build("BowserMod." + name), mat, collider: false, layer, tag);
            go.transform.position = mid;
            go.transform.rotation = Quaternion.LookRotation(dir);
            go.AddComponent<BoxCollider>().size = new Vector3(width, thick, t1 - t0);
        }

        private GameObject Piece(string name, Mesh mesh, Material mat, bool collider, int layer, string tag)
        {
            var go = new GameObject(name);
            go.transform.SetParent(Root.transform, false);
            go.layer = layer;
            if (!string.IsNullOrEmpty(tag))
            {
                try
                {
                    go.tag = tag;
                }
                catch (UnityException)
                {
                }
            }
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.allowOcclusionWhenDynamic = false;
            if (collider)
            {
                go.AddComponent<MeshCollider>().sharedMesh = mesh;
            }
            return go;
        }

        // ------------------------------------------------------------------ entulho

        private void BuildRubble(Vector3 center, Vector3 dir, Vector3 across, Material rock, Material wallMat, int layer, string tag, bool animate)
        {
            var rng = new Random(11);
            float R() => (float)rng.NextDouble();
            float floorIn = center.y - FloorDrop;

            // chão do lado de fora (a plataforma da broca)
            float floorOut = center.y - 3.5f;
            var probe = center - dir * 1.8f;
            if (Physics.Raycast(probe + Vector3.up * 0.5f, Vector3.down, out var hit, 8f, StartOfRound.Instance.collidersAndRoomMaskAndDefault, QueryTriggerInteraction.Ignore))
            {
                floorOut = hit.point.y;
            }

            // rampa de entulho do piso até o chão do buraco
            float rise = Mathf.Max(0.1f, floorIn - floorOut);
            float run = Mathf.Max(2.2f, rise / Mathf.Tan(30f * Mathf.Deg2Rad));
            var bottom = center - dir * run;
            bottom.y = floorOut;
            var top = center + dir * 0.15f;
            top.y = floorIn;
            var slope = top - bottom;
            var rot = Quaternion.LookRotation(slope.normalized, Vector3.Cross(slope, across).normalized * Mathf.Sign(Vector3.Dot(Vector3.Cross(slope, across), Vector3.up)));
            const float thick = 0.5f;
            var rampSize = new Vector3(3.2f, thick, slope.magnitude + 0.4f);
            var mb = new MeshBuilder();
            mb.Box(Vector3.zero, Quaternion.identity, rampSize, 0.6f);
            var ramp = Piece("RubbleRamp", mb.Build("BowserMod.RubbleRamp"), rock, collider: false, layer, tag);
            ramp.transform.rotation = rot;
            ramp.transform.position = (bottom + top) / 2f - rot * Vector3.up * (thick / 2f);
            ramp.AddComponent<BoxCollider>().size = rampSize;

            // pedras e pedaços da parede: na rampa, na base e logo dentro do buraco
            var chunks = new List<(Vector3 pos, float size, bool slab)>();
            for (int i = 0; i < 14; i++)
            {
                float along = R(), side = (R() - 0.5f) * 3.0f;
                var p = Vector3.Lerp(bottom, top, along) + across * side;
                chunks.Add((p, 0.25f + R() * 0.45f, i % 3 == 0));
            }
            for (int i = 0; i < 10; i++)
            {
                var p = bottom - dir * (R() * 1.6f) + across * ((R() - 0.5f) * 5f);
                p.y = floorOut;
                chunks.Add((p, 0.12f + R() * 0.3f, i % 4 == 0));
            }
            for (int i = 0; i < 6; i++)
            {
                var p = center + dir * (0.4f + R() * 2.5f) + across * ((R() - 0.5f) * 2.4f);
                p.y = floorIn;
                chunks.Add((p, 0.15f + R() * 0.35f, false));
            }

            var rockMeshes = Enumerable.Range(0, 5).Select(i => DrillFx.Rock(new Random(100 + i))).ToArray();
            foreach (var c in chunks)
            {
                Mesh mesh;
                Material mat;
                Vector3 scale;
                if (c.slab)
                {
                    mesh = DrillFx.Slab(new Vector3(1f, 0.22f, 0.8f));
                    mat = wallMat != null ? wallMat : rock;
                    scale = Vector3.one * (c.size * 1.6f);
                }
                else
                {
                    mesh = rockMeshes[rng.Next(rockMeshes.Length)];
                    mat = rock;
                    scale = Vector3.one * c.size;
                }
                var go = Piece("Rubble", mesh, mat, collider: false, layer, tag);
                var finalRot = Quaternion.Euler(R() * 40f - 20f, R() * 360f, R() * 40f - 20f);
                var finalPos = c.pos + Vector3.up * (c.size * 0.25f);
                go.transform.localScale = scale;
                if (animate)
                {
                    var start = center + dir * 0.3f + across * ((R() - 0.5f) * 2.6f) + Vector3.up * ((R() - 0.3f) * 1.6f);
                    var fall = go.AddComponent<RubbleFall>();
                    fall.Init(start, finalPos, Quaternion.Euler(R() * 360f, R() * 360f, R() * 360f), finalRot, 0.35f + R() * 0.9f, R() * 0.5f);
                }
                else
                {
                    go.transform.SetPositionAndRotation(finalPos, finalRot);
                }
            }
        }
    }

    /// <summary>Pedaço de entulho caindo do buraco até o lugar final (só visual).</summary>
    internal class RubbleFall : MonoBehaviour
    {
        private Vector3 from, to;
        private Quaternion rotFrom, rotTo;
        private float duration, delay, t;

        public void Init(Vector3 start, Vector3 end, Quaternion startRot, Quaternion endRot, float seconds, float wait)
        {
            from = start;
            to = end;
            rotFrom = startRot;
            rotTo = endRot;
            duration = seconds;
            delay = wait;
            transform.SetPositionAndRotation(start, startRot);
            transform.localScale *= 0.001f;
            target = transform.localScale * 1000f;
        }

        private Vector3 target;

        private void Update()
        {
            t += Time.deltaTime;
            if (t < delay)
            {
                return;
            }
            float k = Mathf.Clamp01((t - delay) / duration);
            float fallK = k * k;
            var p = Vector3.Lerp(from, to, k);
            p.y = Mathf.Lerp(from.y, to.y, fallK);
            transform.SetPositionAndRotation(p, Quaternion.Slerp(rotFrom, rotTo, k));
            transform.localScale = target * Mathf.Min(1f, k * 6f + 0.3f);
            if (k >= 1f)
            {
                transform.localScale = target;
                Destroy(this);
            }
        }
    }
}

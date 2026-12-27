using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace BowserMod.Assets
{
    /// <summary>
    /// Modelo carregado de um .glb (gerado pelo tools/sm64_gltf.py). O template fica inativo;
    /// use <see cref="Spawn"/> para criar instâncias com as animações já registradas.
    /// </summary>
    internal class GlbModel
    {
        public string Name;
        public GameObject Template;
        public readonly List<AnimationClip> Clips = new List<AnimationClip>();
        public readonly List<Mesh> CollisionMeshes = new List<Mesh>();
        public readonly Dictionary<string, Mesh> CollisionByName = new Dictionary<string, Mesh>();

        public GameObject Spawn(Vector3 position, Quaternion rotation, float scale, Transform parent = null)
        {
            var go = UnityEngine.Object.Instantiate(Template, position, rotation, parent);
            go.name = Name;
            go.transform.localScale = Vector3.one * scale;
            if (Clips.Count > 0)
            {
                var anim = go.GetComponent<Animation>() ?? go.AddComponent<Animation>();
                anim.playAutomatically = false;
                anim.cullingType = AnimationCullingType.AlwaysAnimate;
                foreach (var clip in Clips)
                {
                    anim.AddClip(clip, clip.name);
                }
            }
            go.SetActive(true);
            return go;
        }
    }

    /// <summary>
    /// Leitor mínimo de glTF binário para os arquivos do conversor: nós TRS, meshes com
    /// submeshes, skin, materiais com textura PNG e animações (viram clips Legacy).
    /// Converte do sistema destro do glTF para o canhoto do Unity espelhando o eixo X.
    /// </summary>
    internal static class GlbLoader
    {
        private const uint GlbMagic = 0x46546C67;
        private const uint ChunkJson = 0x4E4F534A;
        private const uint ChunkBin = 0x004E4942;

        public static GlbModel Load(string path, Transform templateParent)
        {
            byte[] file = File.ReadAllBytes(path);
            if (BitConverter.ToUInt32(file, 0) != GlbMagic)
            {
                throw new InvalidDataException("not a .glb file: " + path);
            }
            int jsonLength = (int)BitConverter.ToUInt32(file, 12);
            if (BitConverter.ToUInt32(file, 16) != ChunkJson)
            {
                throw new InvalidDataException("missing JSON chunk: " + path);
            }
            var doc = JObject.Parse(Encoding.UTF8.GetString(file, 20, jsonLength));
            int binHeader = 20 + jsonLength;
            int binLength = (int)BitConverter.ToUInt32(file, binHeader);
            if (BitConverter.ToUInt32(file, binHeader + 4) != ChunkBin)
            {
                throw new InvalidDataException("missing BIN chunk: " + path);
            }
            var reader = new Reader(doc, file, binHeader + 8, binLength);

            var model = new GlbModel { Name = Path.GetFileNameWithoutExtension(path) };
            var root = new GameObject(model.Name);
            root.SetActive(false);
            root.transform.SetParent(templateParent, false);
            model.Template = root;

            // Nós
            var nodes = (JArray)doc["nodes"];
            var transforms = new Transform[nodes.Count];
            for (int i = 0; i < nodes.Count; i++)
            {
                var n = (JObject)nodes[i];
                var go = new GameObject((string)n["name"] ?? ("node" + i));
                transforms[i] = go.transform;
            }
            var hasParent = new bool[nodes.Count];
            for (int i = 0; i < nodes.Count; i++)
            {
                if (nodes[i]["children"] is JArray kids)
                {
                    foreach (var k in kids)
                    {
                        transforms[(int)k].SetParent(transforms[i], false);
                        hasParent[(int)k] = true;
                    }
                }
            }
            foreach (var r in (JArray)doc["scenes"][(int?)doc["scene"] ?? 0]["nodes"])
            {
                transforms[(int)r].SetParent(root.transform, false);
            }
            for (int i = 0; i < nodes.Count; i++)
            {
                if (!hasParent[i] && transforms[i].parent == null)
                {
                    transforms[i].SetParent(root.transform, false);
                }
                var n = (JObject)nodes[i];
                var t = transforms[i];
                if (n["translation"] is JArray tr)
                {
                    t.localPosition = ToUnityPosition((float)tr[0], (float)tr[1], (float)tr[2]);
                }
                if (n["rotation"] is JArray ro)
                {
                    t.localRotation = ToUnityRotation((float)ro[0], (float)ro[1], (float)ro[2], (float)ro[3]);
                }
                if (n["scale"] is JArray sc)
                {
                    t.localScale = new Vector3((float)sc[0], (float)sc[1], (float)sc[2]);
                }
            }

            var materials = BuildMaterials(doc, reader);

            // Meshes
            for (int i = 0; i < nodes.Count; i++)
            {
                var n = (JObject)nodes[i];
                if (n["mesh"] == null)
                {
                    continue;
                }
                int meshIndex = (int)n["mesh"];
                var meshJson = (JObject)doc["meshes"][meshIndex];
                string meshName = (string)meshJson["name"] ?? ("mesh" + meshIndex);
                bool collision = meshName.StartsWith("col_", StringComparison.Ordinal);
                int skinIndex = n["skin"] != null ? (int)n["skin"] : -1;
                var mesh = BuildMesh(reader, meshJson, meshName, skinIndex >= 0, out var materialIds);

                var go = transforms[i].gameObject;
                if (collision)
                {
                    model.CollisionMeshes.Add(mesh);
                    model.CollisionByName[meshName] = mesh;
                    go.AddComponent<MeshFilter>().sharedMesh = mesh;
                    continue;
                }
                var mats = new Material[materialIds.Count];
                for (int m = 0; m < mats.Length; m++)
                {
                    mats[m] = materialIds[m] >= 0 ? materials[materialIds[m]] : MaterialFactory.Fallback;
                }
                if (skinIndex >= 0)
                {
                    var skin = (JObject)doc["skins"][skinIndex];
                    var joints = (JArray)skin["joints"];
                    var bones = new Transform[joints.Count];
                    for (int j = 0; j < bones.Length; j++)
                    {
                        bones[j] = transforms[(int)joints[j]];
                    }
                    float[] ibm = reader.Floats((int)skin["inverseBindMatrices"], out _);
                    var bindposes = new Matrix4x4[bones.Length];
                    for (int j = 0; j < bones.Length; j++)
                    {
                        bindposes[j] = ToUnityMatrix(ibm, j * 16);
                    }
                    mesh.bindposes = bindposes;
                    var smr = go.AddComponent<SkinnedMeshRenderer>();
                    smr.bones = bones;
                    smr.rootBone = skin["skeleton"] != null ? transforms[(int)skin["skeleton"]] : bones[0];
                    smr.sharedMesh = mesh;
                    smr.sharedMaterials = mats;
                    smr.updateWhenOffscreen = true;
                    smr.shadowCastingMode = ShadowCastingMode.On;
                }
                else
                {
                    go.AddComponent<MeshFilter>().sharedMesh = mesh;
                    var mr = go.AddComponent<MeshRenderer>();
                    mr.sharedMaterials = mats;
                    mr.shadowCastingMode = ShadowCastingMode.On;
                }
            }

            // Animações
            if (doc["animations"] is JArray anims)
            {
                foreach (JObject a in anims)
                {
                    model.Clips.Add(BuildClip(reader, a, transforms, root.transform));
                }
            }
            return model;
        }

        // ------------------------------------------------------------------
        // Conversão de coordenadas: glTF (destro) -> Unity (canhoto), espelhando X.
        // ------------------------------------------------------------------

        public static Vector3 ToUnityPosition(float x, float y, float z) => new Vector3(-x, y, z);

        public static Quaternion ToUnityRotation(float x, float y, float z, float w) => new Quaternion(x, -y, -z, w);

        private static Matrix4x4 ToUnityMatrix(float[] a, int o)
        {
            var m = new Matrix4x4();
            for (int c = 0; c < 4; c++)
            {
                for (int r = 0; r < 4; r++)
                {
                    float sr = r == 0 ? -1f : 1f;
                    float sc = c == 0 ? -1f : 1f;
                    m[r, c] = a[o + c * 4 + r] * sr * sc;
                }
            }
            return m;
        }

        // ------------------------------------------------------------------
        // Materiais e texturas
        // ------------------------------------------------------------------

        private static List<Material> BuildMaterials(JObject doc, Reader reader)
        {
            var result = new List<Material>();
            if (!(doc["materials"] is JArray mats))
            {
                return result;
            }
            var textureCache = new Dictionary<int, Texture2D>();
            foreach (JObject m in mats)
            {
                var pbr = (JObject)m["pbrMetallicRoughness"];
                var c = pbr?["baseColorFactor"] as JArray;
                var color = c != null ? new Color((float)c[0], (float)c[1], (float)c[2], (float)c[3]) : Color.white;
                Texture2D tex = null;
                if (pbr?["baseColorTexture"] is JObject texInfo)
                {
                    int ti = (int)texInfo["index"];
                    if (!textureCache.TryGetValue(ti, out tex))
                    {
                        tex = BuildTexture(doc, reader, ti);
                        textureCache[ti] = tex;
                    }
                }
                string alphaMode = (string)m["alphaMode"] ?? "OPAQUE";
                float cutoff = m["alphaCutoff"] != null ? (float)m["alphaCutoff"] : 0.5f;
                bool doubleSided = m["doubleSided"] != null && (bool)m["doubleSided"];
                var mat = MaterialFactory.CreateLit((string)m["name"], tex, color, alphaMode, cutoff, doubleSided);
                // normal map e "mask map" do HDRP (R metal, G AO, A brilho; feito pelo tools/polyhaven/ph_pack.py)
                if (m["normalTexture"] is JObject nInfo)
                {
                    mat.SetTexture("_NormalMap", LinearTexture(doc, reader, (int)nInfo["index"], textureCache));
                    mat.SetFloat("_NormalScale", 1f);
                    mat.EnableKeyword("_NORMALMAP");
                    mat.EnableKeyword("_NORMALMAP_TANGENT_SPACE");
                }
                if (m["extras"]?["hdrpMask"] != null)
                {
                    mat.SetTexture("_MaskMap", LinearTexture(doc, reader, (int)m["extras"]["hdrpMask"], textureCache));
                    mat.SetFloat("_Metallic", 1f);
                    mat.SetFloat("_MetallicRemapMin", 0f);
                    mat.SetFloat("_MetallicRemapMax", 1f);
                    mat.SetFloat("_SmoothnessRemapMin", 0f);
                    mat.SetFloat("_SmoothnessRemapMax", 1f);
                    mat.SetFloat("_AORemapMin", 0f);
                    mat.SetFloat("_AORemapMax", 1f);
                    mat.EnableKeyword("_MASKMAP");
                    UnityEngine.Rendering.HighDefinition.HDMaterial.ValidateMaterial(mat);
                    result.Add(mat);
                    continue;
                }
                // metal e brilho só quando o arquivo diz (o padrão do glTF seria metal 1; os modelos antigos não têm)
                if (pbr?["metallicFactor"] != null || pbr?["roughnessFactor"] != null)
                {
                    if (pbr["metallicFactor"] != null)
                    {
                        mat.SetFloat("_Metallic", (float)pbr["metallicFactor"]);
                    }
                    if (pbr["roughnessFactor"] != null)
                    {
                        mat.SetFloat("_Smoothness", 1f - (float)pbr["roughnessFactor"]);
                    }
                    UnityEngine.Rendering.HighDefinition.HDMaterial.ValidateMaterial(mat);
                }
                result.Add(mat);
            }
            return result;
        }

        /// <summary>Textura de dados (normal, máscara): linear, sem conversão sRGB. Cacheada com índice negativo.</summary>
        private static Texture2D LinearTexture(JObject doc, Reader reader, int textureIndex, Dictionary<int, Texture2D> cache)
        {
            int key = -1 - textureIndex;
            if (cache.TryGetValue(key, out var cached))
            {
                return cached;
            }
            var texJson = (JObject)doc["textures"][textureIndex];
            var image = (JObject)doc["images"][(int)texJson["source"]];
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true, true);
            tex.LoadImage(reader.BufferView((int)image["bufferView"]), false);
            tex.name = (string)image["name"] ?? "data";
            tex.filterMode = FilterMode.Trilinear;
            tex.anisoLevel = 4;
            cache[key] = tex;
            return tex;
        }

        private static Texture2D BuildTexture(JObject doc, Reader reader, int textureIndex)
        {
            var texJson = (JObject)doc["textures"][textureIndex];
            var image = (JObject)doc["images"][(int)texJson["source"]];
            byte[] png = reader.BufferView((int)image["bufferView"]);
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true);
            tex.LoadImage(png, false);
            tex.name = (string)image["name"] ?? "texture";
            tex.filterMode = FilterMode.Bilinear;
            if (texJson["sampler"] != null)
            {
                var s = (JObject)doc["samplers"][(int)texJson["sampler"]];
                tex.wrapModeU = WrapFromGl((int?)s["wrapS"] ?? 10497);
                tex.wrapModeV = WrapFromGl((int?)s["wrapT"] ?? 10497);
            }
            return tex;
        }

        private static TextureWrapMode WrapFromGl(int mode)
        {
            switch (mode)
            {
                case 33071: return TextureWrapMode.Clamp;
                case 33648: return TextureWrapMode.Mirror;
                default: return TextureWrapMode.Repeat;
            }
        }

        // ------------------------------------------------------------------
        // Meshes
        // ------------------------------------------------------------------

        private static Mesh BuildMesh(Reader reader, JObject meshJson, string name, bool skinned, out List<int> materialIds)
        {
            var positions = new List<Vector3>();
            var normals = new List<Vector3>();
            var uvs = new List<Vector2>();
            var colors = new List<Color>();
            var weights = new List<BoneWeight>();
            var submeshes = new List<int[]>();
            materialIds = new List<int>();
            bool anyUv = false, anyColor = false;

            foreach (JObject prim in (JArray)meshJson["primitives"])
            {
                var attrs = (JObject)prim["attributes"];
                int baseVertex = positions.Count;
                float[] pos = reader.Floats((int)attrs["POSITION"], out int count);
                for (int v = 0; v < count; v++)
                {
                    positions.Add(ToUnityPosition(pos[v * 3], pos[v * 3 + 1], pos[v * 3 + 2]));
                }
                if (attrs["NORMAL"] != null)
                {
                    float[] nrm = reader.Floats((int)attrs["NORMAL"], out _);
                    for (int v = 0; v < count; v++)
                    {
                        normals.Add(ToUnityPosition(nrm[v * 3], nrm[v * 3 + 1], nrm[v * 3 + 2]));
                    }
                }
                else
                {
                    for (int v = 0; v < count; v++)
                    {
                        normals.Add(Vector3.up);
                    }
                }
                if (attrs["TEXCOORD_0"] != null)
                {
                    anyUv = true;
                    float[] uv = reader.Floats((int)attrs["TEXCOORD_0"], out _);
                    for (int v = 0; v < count; v++)
                    {
                        uvs.Add(new Vector2(uv[v * 2], 1f - uv[v * 2 + 1]));
                    }
                }
                else
                {
                    for (int v = 0; v < count; v++)
                    {
                        uvs.Add(Vector2.zero);
                    }
                }
                if (attrs["COLOR_0"] != null)
                {
                    anyColor = true;
                    float[] col = reader.Floats((int)attrs["COLOR_0"], out _);
                    for (int v = 0; v < count; v++)
                    {
                        colors.Add(new Color(col[v * 4], col[v * 4 + 1], col[v * 4 + 2], col[v * 4 + 3]));
                    }
                }
                else
                {
                    for (int v = 0; v < count; v++)
                    {
                        colors.Add(Color.white);
                    }
                }
                if (skinned)
                {
                    int[] joints = reader.Ints((int)attrs["JOINTS_0"], out _);
                    float[] w = reader.Floats((int)attrs["WEIGHTS_0"], out _);
                    for (int v = 0; v < count; v++)
                    {
                        weights.Add(new BoneWeight
                        {
                            boneIndex0 = joints[v * 4], weight0 = w[v * 4],
                            boneIndex1 = joints[v * 4 + 1], weight1 = w[v * 4 + 1],
                            boneIndex2 = joints[v * 4 + 2], weight2 = w[v * 4 + 2],
                            boneIndex3 = joints[v * 4 + 3], weight3 = w[v * 4 + 3],
                        });
                    }
                }
                // sem "indices" (opcional no glTF; tools/oot gera assim): triângulos em sequência
                int[] idx;
                int icount;
                if (prim["indices"] != null)
                {
                    idx = reader.Ints((int)prim["indices"], out icount);
                }
                else
                {
                    icount = count;
                    idx = new int[count];
                    for (int v = 0; v < count; v++)
                    {
                        idx[v] = v;
                    }
                }
                var tris = new int[icount];
                for (int k = 0; k + 2 < icount; k += 3)
                {
                    // espelhar X inverte a orientação dos triângulos
                    tris[k] = idx[k] + baseVertex;
                    tris[k + 1] = idx[k + 2] + baseVertex;
                    tris[k + 2] = idx[k + 1] + baseVertex;
                }
                submeshes.Add(tris);
                materialIds.Add(prim["material"] != null ? (int)prim["material"] : -1);
            }

            var mesh = new Mesh { name = name };
            if (positions.Count > 65535)
            {
                mesh.indexFormat = IndexFormat.UInt32;
            }
            mesh.SetVertices(positions);
            mesh.SetNormals(normals);
            if (anyUv)
            {
                mesh.SetUVs(0, uvs);
            }
            if (anyColor)
            {
                mesh.SetColors(colors);
            }
            if (skinned)
            {
                mesh.boneWeights = weights.ToArray();
            }
            mesh.subMeshCount = submeshes.Count;
            for (int s = 0; s < submeshes.Count; s++)
            {
                mesh.SetTriangles(submeshes[s], s);
            }
            mesh.RecalculateBounds();
            if (anyUv && normals.Count == positions.Count)
            {
                // tangentes para os normal maps (modelos da Poly Haven); os modelos antigos não usam, mas não atrapalha
                mesh.RecalculateTangents();
            }
            return mesh;
        }

        // ------------------------------------------------------------------
        // Animações -> AnimationClip legacy
        // ------------------------------------------------------------------

        private static AnimationClip BuildClip(Reader reader, JObject a, Transform[] transforms, Transform root)
        {
            var clip = new AnimationClip
            {
                name = (string)a["name"],
                legacy = true,
                frameRate = 30f,
            };
            var samplers = (JArray)a["samplers"];
            foreach (JObject ch in (JArray)a["channels"])
            {
                var target = (JObject)ch["target"];
                var t = transforms[(int)target["node"]];
                string path = RelativePath(root, t);
                var s = (JObject)samplers[(int)ch["sampler"]];
                float[] times = reader.Floats((int)s["input"], out int keyCount);
                float[] values = reader.Floats((int)s["output"], out _);
                string targetPath = (string)target["path"];
                if (targetPath == "rotation")
                {
                    var qx = new float[keyCount];
                    var qy = new float[keyCount];
                    var qz = new float[keyCount];
                    var qw = new float[keyCount];
                    Quaternion prev = Quaternion.identity;
                    for (int k = 0; k < keyCount; k++)
                    {
                        var q = ToUnityRotation(values[k * 4], values[k * 4 + 1], values[k * 4 + 2], values[k * 4 + 3]);
                        if (k > 0 && Quaternion.Dot(prev, q) < 0f)
                        {
                            q = new Quaternion(-q.x, -q.y, -q.z, -q.w);
                        }
                        prev = q;
                        qx[k] = q.x; qy[k] = q.y; qz[k] = q.z; qw[k] = q.w;
                    }
                    clip.SetCurve(path, typeof(Transform), "localRotation.x", LinearCurve(times, qx));
                    clip.SetCurve(path, typeof(Transform), "localRotation.y", LinearCurve(times, qy));
                    clip.SetCurve(path, typeof(Transform), "localRotation.z", LinearCurve(times, qz));
                    clip.SetCurve(path, typeof(Transform), "localRotation.w", LinearCurve(times, qw));
                }
                else if (targetPath == "translation")
                {
                    var px = new float[keyCount];
                    var py = new float[keyCount];
                    var pz = new float[keyCount];
                    for (int k = 0; k < keyCount; k++)
                    {
                        var p = ToUnityPosition(values[k * 3], values[k * 3 + 1], values[k * 3 + 2]);
                        px[k] = p.x; py[k] = p.y; pz[k] = p.z;
                    }
                    clip.SetCurve(path, typeof(Transform), "localPosition.x", LinearCurve(times, px));
                    clip.SetCurve(path, typeof(Transform), "localPosition.y", LinearCurve(times, py));
                    clip.SetCurve(path, typeof(Transform), "localPosition.z", LinearCurve(times, pz));
                }
            }
            clip.EnsureQuaternionContinuity();
            return clip;
        }

        private static AnimationCurve LinearCurve(float[] times, float[] values)
        {
            var keys = new Keyframe[times.Length];
            for (int k = 0; k < times.Length; k++)
            {
                float inT = k > 0 ? (values[k] - values[k - 1]) / Mathf.Max(1e-5f, times[k] - times[k - 1]) : 0f;
                float outT = k + 1 < times.Length ? (values[k + 1] - values[k]) / Mathf.Max(1e-5f, times[k + 1] - times[k]) : 0f;
                keys[k] = new Keyframe(times[k], values[k], inT, outT);
            }
            return new AnimationCurve(keys);
        }

        private static string RelativePath(Transform root, Transform t)
        {
            var parts = new List<string>();
            while (t != null && t != root)
            {
                parts.Add(t.name);
                t = t.parent;
            }
            parts.Reverse();
            return string.Join("/", parts);
        }

        // ------------------------------------------------------------------
        // Leitura de accessors (o conversor grava tudo compacto, sem byteStride)
        // ------------------------------------------------------------------

        private class Reader
        {
            private readonly JObject doc;
            private readonly byte[] file;
            private readonly int binStart;
            private readonly int binLength;

            public Reader(JObject doc, byte[] file, int binStart, int binLength)
            {
                this.doc = doc;
                this.file = file;
                this.binStart = binStart;
                this.binLength = binLength;
            }

            public byte[] BufferView(int index)
            {
                var v = (JObject)doc["bufferViews"][index];
                int offset = (int?)v["byteOffset"] ?? 0;
                int length = (int)v["byteLength"];
                if (offset + length > binLength)
                {
                    throw new InvalidDataException("bufferView outside the buffer");
                }
                var data = new byte[length];
                Buffer.BlockCopy(file, binStart + offset, data, 0, length);
                return data;
            }

            private static int Components(string type)
            {
                switch (type)
                {
                    case "SCALAR": return 1;
                    case "VEC2": return 2;
                    case "VEC3": return 3;
                    case "VEC4": return 4;
                    case "MAT4": return 16;
                    default: throw new InvalidDataException("unsupported accessor type: " + type);
                }
            }

            private int Locate(int accessor, out int count, out int components, out int componentType)
            {
                var a = (JObject)doc["accessors"][accessor];
                var v = (JObject)doc["bufferViews"][(int)a["bufferView"]];
                count = (int)a["count"];
                components = Components((string)a["type"]);
                componentType = (int)a["componentType"];
                return binStart + ((int?)v["byteOffset"] ?? 0) + ((int?)a["byteOffset"] ?? 0);
            }

            public float[] Floats(int accessor, out int count)
            {
                int p = Locate(accessor, out count, out int comps, out int type);
                if (type != 5126)
                {
                    throw new InvalidDataException("expected float data in accessor " + accessor);
                }
                var r = new float[count * comps];
                Buffer.BlockCopy(file, p, r, 0, r.Length * 4);
                return r;
            }

            public int[] Ints(int accessor, out int count)
            {
                int p = Locate(accessor, out count, out int comps, out int type);
                var r = new int[count * comps];
                for (int i = 0; i < r.Length; i++)
                {
                    switch (type)
                    {
                        case 5121: r[i] = file[p + i]; break;
                        case 5123: r[i] = BitConverter.ToUInt16(file, p + i * 2); break;
                        case 5125: r[i] = (int)BitConverter.ToUInt32(file, p + i * 4); break;
                        default: throw new InvalidDataException("unsupported integer type: " + type);
                    }
                }
                return r;
            }
        }
    }
}

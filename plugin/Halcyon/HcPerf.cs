using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;
using Object = UnityEngine.Object;

namespace BowserMod.Halcyon
{
    /// <summary>Medidor do modo de teste automático (HcDebug): tempo por quadro, RAM e o que ocupa mais.</summary>
    internal static class HcPerf
    {
        /// <summary>Tempo gasto pelo código da lua, somado entre duas medições.</summary>
        public static readonly Stopwatch Moon = new Stopwatch(), Shadow = new Stopwatch();

        public static IEnumerator Run(string label, Action<string> log)
        {
            var names = new[] { "Main Thread", "CPU Main Thread Frame Time", "CPU Render Thread Frame Time", "GPU Frame Time" };
            var recorders = names.Select(n => ProfilerRecorder.StartNew(n == "Main Thread" ? ProfilerCategory.Internal : ProfilerCategory.Render, n, 600)).ToArray();
            var gc = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame", 600);
            // sem o teto do monitor: o que interessa é o custo real
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            yield return null;
            yield return null;
            Moon.Reset();
            Shadow.Reset();
            var frames = new List<float>();
            double spike = 0;
            float start = Time.realtimeSinceStartup;
            int collections = GC.CollectionCount(0);
            while (Time.realtimeSinceStartup - start < 4f)
            {
                double before = Shadow.Elapsed.TotalMilliseconds;
                yield return null;
                frames.Add(Time.unscaledDeltaTime * 1000f);
                spike = Math.Max(spike, Shadow.Elapsed.TotalMilliseconds - before);
            }
            frames.Sort();
            int count = frames.Count;
            string extra = string.Join(", ", names.Select((n, i) => recorders[i].Valid && recorders[i].Count > 0 ? $"{n} {Average(recorders[i]) / 1e6:0.00} ms" : null).Where(s => s != null));
            log($"perf {label}: {count / 4f:0} fps, frame avg {frames.Average():0.00} ms, p95 {frames[(int)(count * 0.95f)]:0.00}, worst {frames[count - 1]:0.0} | {extra}");
            log($"perf {label}: moon code {Moon.Elapsed.TotalMilliseconds / count:0.000} ms/frame, shadow code {Shadow.Elapsed.TotalMilliseconds / count:0.000} ms/frame (worst {spike:0.00}), GC alloc {(gc.Valid && gc.Count > 0 ? Average(gc) / 1024.0 : -1):0.0} KB/frame, collections {GC.CollectionCount(0) - collections}");
            foreach (var r in recorders)
            {
                r.Dispose();
            }
            gc.Dispose();
            var mem = new[] { "System Used Memory", "Total Used Memory", "Total Reserved Memory", "GC Used Memory", "Gfx Used Memory", "Audio Used Memory" }
                .Select(n => (n, r: ProfilerRecorder.StartNew(ProfilerCategory.Memory, n))).ToArray();
            yield return null;
            yield return null;
            log($"perf {label}: " + string.Join(", ", mem.Where(m => m.r.Valid && m.r.LastValue > 0).Select(m => $"{m.n} {m.r.LastValue / 1048576f:0} MB")));
            foreach (var m in mem)
            {
                m.r.Dispose();
            }
        }

        private static double Average(ProfilerRecorder r)
        {
            double sum = 0;
            for (int i = 0; i < r.Count; i++)
            {
                sum += r.GetSample(i).Value;
            }
            return r.Count > 0 ? sum / r.Count : 0;
        }

        /// <summary>O que a cena da lua traz: tamanho estimado de cada textura, malha e som, e quantos objetos.</summary>
        public static void Weights(Action<string> log)
        {
            var scene = HcMoon.Instance.gameObject.scene;
            var roots = scene.GetRootGameObjects();
            var renderers = roots.SelectMany(r => r.GetComponentsInChildren<Renderer>(true)).ToArray();
            var mats = renderers.SelectMany(r => r.sharedMaterials).Where(m => m != null).Distinct().ToArray();
            var textures = mats.SelectMany(m => m.GetTexturePropertyNameIDs().Select(m.GetTexture)).Where(t => t != null).Distinct().ToArray();
            log($"weights: textures {textures.Length}, {textures.Sum(TextureBytes) / 1048576f:0.0} MB");
            foreach (var t in textures.OrderByDescending(TextureBytes).Take(24))
            {
                log($"  tex {t.name} {t.width}x{t.height} {t.graphicsFormat} mips {t.mipmapCount} readable {t.isReadable} {TextureBytes(t) / 1048576f:0.00} MB");
            }
            var meshes = roots.SelectMany(r => r.GetComponentsInChildren<MeshFilter>(true)).Select(f => f.sharedMesh).Concat(roots.SelectMany(r => r.GetComponentsInChildren<MeshCollider>(true)).Select(c => c.sharedMesh)).Where(m => m != null).ToArray();
            var distinct = meshes.Distinct().ToArray();
            log($"weights: meshes {distinct.Length}, {distinct.Sum(MeshBytes) / 1048576f:0.0} MB on the GPU, readable copies {distinct.Where(m => m.isReadable).Sum(MeshBytes) / 1048576f:0.0} MB");
            foreach (var m in distinct.OrderByDescending(MeshBytes).Take(24))
            {
                log($"  mesh {m.name} verts {m.vertexCount} stride {Stride(m)} readable {m.isReadable} {MeshBytes(m) / 1048576f:0.00} MB");
            }
            var clips = roots.SelectMany(r => r.GetComponentsInChildren<AudioSource>(true)).Select(a => a.clip).Where(c => c != null).Distinct().ToArray();
            foreach (var c in clips.OrderByDescending(c => c.samples * c.channels).Take(14))
            {
                log($"  clip {c.name} {c.length:0.0} s {c.channels} ch {c.frequency} Hz {c.loadType} {c.loadState} decoded {c.samples * c.channels * 2f / 1048576f:0.0} MB");
            }
            var lights = roots.SelectMany(r => r.GetComponentsInChildren<HDAdditionalLightData>(true)).ToArray();
            log($"weights: renderers {renderers.Length} (enabled {renderers.Count(r => r.enabled && r.gameObject.activeInHierarchy)}, casting {renderers.Count(r => r.shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.Off)}), materials {mats.Length}, lights {lights.Length} (shadows {lights.Count(l => l.GetComponent<Light>().shadows != LightShadows.None)}), "
                + $"colliders {roots.Sum(r => r.GetComponentsInChildren<Collider>(true).Length)}, LOD groups {roots.Sum(r => r.GetComponentsInChildren<LODGroup>(true).Length)}, transforms {roots.Sum(r => r.GetComponentsInChildren<Transform>(true).Length)}, visible now {renderers.Count(r => r.isVisible)}");
            foreach (Transform g in roots.First(r => r.name == "Environment").transform.Find("Map"))
            {
                var filters = g.GetComponentsInChildren<MeshFilter>(true).Where(f => f.sharedMesh != null).ToArray();
                log($"  group {g.name}: renderers {g.GetComponentsInChildren<Renderer>(true).Length}, triangles {filters.Sum(f => Enumerable.Range(0, f.sharedMesh.subMeshCount).Sum(i => (long)f.sharedMesh.GetIndexCount(i))) / 3000} k");
            }
        }

        /// <summary>Contagem rápida, para achar o que cresce de um dia para o outro.</summary>
        public static Dictionary<string, int> Counts(string label, Action<string> log)
        {
            var tex = Resources.FindObjectsOfTypeAll<Texture2D>();
            var mesh = Resources.FindObjectsOfTypeAll<Mesh>();
            var rts = Resources.FindObjectsOfTypeAll<RenderTexture>();
            log($"counts {label}: textures {tex.Length} ({tex.Sum(TextureBytes) / 1048576f:0} MB), render textures {rts.Length} ({rts.Sum(r => (long)r.width * r.height * Math.Max(1, r.volumeDepth) * 8) / 1048576f:0} MB?), meshes {mesh.Length} ({mesh.Sum(MeshBytes) / 1048576f:0} MB), materials {Resources.FindObjectsOfTypeAll<Material>().Length}, objects {Resources.FindObjectsOfTypeAll<GameObject>().Length}, clips {Resources.FindObjectsOfTypeAll<AudioClip>().Length}, "
                + $"managed {GC.GetTotalMemory(false) / 1048576f:0} MB, system {Read("System Used Memory")} MB, used {Read("Total Used Memory")} MB");
            var names = new Dictionary<string, int>();
            foreach (var o in tex.Cast<Object>().Concat(mesh).Concat(Resources.FindObjectsOfTypeAll<Material>()).Concat(rts))
            {
                string key = o.GetType().Name + " " + System.Text.RegularExpressions.Regex.Replace(o.name, "[0-9]+", "#");
                names[key] = names.TryGetValue(key, out int n) ? n + 1 : 1;
            }
            return names;
        }

        private static long Read(string counter)
        {
            using (var r = ProfilerRecorder.StartNew(ProfilerCategory.Memory, counter))
            {
                return r.CurrentValue / 1048576;
            }
        }

        /// <summary>Tudo que está na memória agora, do jogo e do mod, do maior para o menor.</summary>
        public static void Loaded(Action<string> log)
        {
            var tex = Resources.FindObjectsOfTypeAll<Texture2D>().Where(t => t != null).ToArray();
            log($"loaded: {tex.Length} textures, {tex.Sum(TextureBytes) / 1048576f:0} MB, of which readable {tex.Count(t => t.isReadable)}: {tex.Where(t => t.isReadable).Sum(TextureBytes) / 1048576f:0} MB");
            foreach (var t in tex.Where(t => t.isReadable).OrderByDescending(TextureBytes).Take(70))
            {
                log($"  rtex {t.name} {t.width}x{t.height} {(int)t.graphicsFormat} mips {t.mipmapCount} {TextureBytes(t) / 1048576f:0.0} MB");
            }
            var mesh = Resources.FindObjectsOfTypeAll<Mesh>().Where(m => m != null).ToArray();
            log($"loaded: {mesh.Length} meshes, {mesh.Sum(MeshBytes) / 1048576f:0} MB, of which readable {mesh.Count(m => m.isReadable)}: {mesh.Where(m => m.isReadable).Sum(MeshBytes) / 1048576f:0} MB (twice)");
            foreach (var m in mesh.OrderByDescending(MeshBytes).Take(25))
            {
                log($"  mesh {m.name} verts {m.vertexCount} stride {Stride(m)} readable {m.isReadable} {MeshBytes(m) / 1048576f:0.0} MB");
            }
            var clips = Resources.FindObjectsOfTypeAll<AudioClip>().Where(c => c != null).ToArray();
            float Decoded(AudioClip c) => c.samples * c.channels * (c.loadType == AudioClipLoadType.DecompressOnLoad ? 2f : 0f) / 1048576f;
            var full = clips.Where(c => c.loadState == AudioDataLoadState.Loaded && c.loadType == AudioClipLoadType.DecompressOnLoad).ToArray();
            log($"loaded: {clips.Length} clips, {full.Length} decompressed in memory: {full.Sum(Decoded):0} MB");
            foreach (var c in full.OrderByDescending(Decoded).Take(40))
            {
                log($"  clip {c.name} {c.length:0.0} s {c.channels} ch {c.frequency} Hz {Decoded(c):0.0} MB");
            }
        }

        private static long TextureBytes(Texture t)
        {
            long total = 0;
            long block = UnityEngine.Experimental.Rendering.GraphicsFormatUtility.GetBlockSize(t.graphicsFormat);
            uint bw = UnityEngine.Experimental.Rendering.GraphicsFormatUtility.GetBlockWidth(t.graphicsFormat), bh = UnityEngine.Experimental.Rendering.GraphicsFormatUtility.GetBlockHeight(t.graphicsFormat);
            for (int i = 0; i < t.mipmapCount; i++)
            {
                long w = Math.Max(1, t.width >> i), h = Math.Max(1, t.height >> i);
                total += (w + bw - 1) / bw * ((h + bh - 1) / bh) * block;
            }
            return t.isReadable ? total * 2 : total;
        }

        private static int Stride(Mesh m) => Enumerable.Range(0, m.vertexBufferCount).Sum(m.GetVertexBufferStride);

        private static long MeshBytes(Mesh m) => (long)m.vertexCount * Stride(m)
            + Enumerable.Range(0, m.subMeshCount).Sum(i => (long)m.GetIndexCount(i)) * (m.indexFormat == UnityEngine.Rendering.IndexFormat.UInt32 ? 4 : 2);
    }
}

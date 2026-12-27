using System.Collections.Generic;
using System.Linq;
using BowserMod.Assets;
using BowserMod.World;
using GameNetcodeStuff;
using UnityEngine;

namespace BowserMod.Company
{
    /// <summary>
    /// Sons, faíscas, poeira e pedaços de entulho da broca. Tudo emprestado do jogo quando existe: sons por nome
    /// (motor do Cruiser, tremor do Earth Leviathan, pedras caindo, zumbido do aparato), faíscas do próprio aparato
    /// (as mesmas de quando ele é arrancado da máquina) e o material de fumaça de algum efeito do jogo.
    /// </summary>
    internal static class DrillFx
    {
        private static Dictionary<string, AudioClip> clips;

        /// <summary>Um som do jogo pelo nome (null se não estiver carregado agora).</summary>
        public static AudioClip Clip(string name)
        {
            if (clips == null || clips.Count == 0 || (clips.TryGetValue(name, out var c) && c == null))
            {
                clips = new Dictionary<string, AudioClip>();
                foreach (var a in Resources.FindObjectsOfTypeAll<AudioClip>())
                {
                    if (a != null && !clips.ContainsKey(a.name))
                    {
                        clips[a.name] = a;
                    }
                }
            }
            return clips.TryGetValue(name, out var hit) ? hit : null;
        }

        /// <summary>O primeiro som que existir da lista.</summary>
        public static AudioClip FirstClip(params string[] names)
        {
            foreach (var n in names)
            {
                var c = Clip(n);
                if (c != null)
                {
                    return c;
                }
            }
            return null;
        }

        public static AudioClip[] Clips(params string[] names) => names.Select(Clip).Where(c => c != null).ToArray();

        public static void LogMissing(params string[] names)
        {
            var missing = names.Where(n => Clip(n) == null).ToArray();
            if (missing.Length > 0)
            {
                Plugin.Log.LogInfo("Company drill: sounds not loaded (skipped): " + string.Join(", ", missing));
            }
        }

        public static AudioSource Source(Transform parent, Vector3 position, float range, bool loop)
        {
            var go = new GameObject("BowserMod.DrillAudio");
            go.transform.SetParent(parent, true);
            go.transform.position = position;
            var a = go.AddComponent<AudioSource>();
            a.playOnAwake = false;
            a.loop = loop;
            a.spatialBlend = 1f;
            a.rolloffMode = AudioRolloffMode.Linear;
            a.minDistance = 3f;
            a.maxDistance = range;
            a.dopplerLevel = 0f;
            a.outputAudioMixerGroup = ModAudio.MixerGroup;
            return a;
        }

        public static void Loop(AudioSource a, AudioClip clip, float volume, float pitch)
        {
            if (a == null)
            {
                return;
            }
            if (clip == null || volume <= 0.001f)
            {
                if (a.isPlaying)
                {
                    a.Stop();
                }
                return;
            }
            if (a.clip != clip)
            {
                a.clip = clip;
            }
            a.volume = volume * ModConfig.CompanyDrillVolume.Value;
            a.pitch = pitch;
            if (!a.isPlaying)
            {
                a.time = Random.Range(0f, clip.length * 0.9f);
                a.Play();
            }
        }

        public static void Once(AudioSource a, AudioClip clip, float volume)
        {
            if (a != null && clip != null)
            {
                a.PlayOneShot(clip, volume * ModConfig.CompanyDrillVolume.Value);
            }
        }

        // ------------------------------------------------------------ interação

        /// <summary>Ponto de interação do jogo (segurar [E]) com a dica na mira; <paramref name="use"/> roda só no jogador local.</summary>
        public static InteractTrigger Trigger(Transform parent, string name, Vector3 local, Vector3 size, float hold, System.Action<PlayerControllerB> use)
        {
            var t = new GameObject(name);
            t.transform.SetParent(parent, false);
            t.transform.localPosition = local;
            t.layer = 9;
            t.tag = "InteractTrigger";
            var box = t.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.size = size;
            var trigger = t.AddComponent<InteractTrigger>();
            trigger.hoverIcon = WarpPipe.HoverIcon();
            trigger.disabledHoverIcon = trigger.hoverIcon;
            // the game reads the text of whatever is looked at every frame, and a missing one is an error every frame
            trigger.hoverTip = trigger.disabledHoverTip = "";
            trigger.interactable = false;
            trigger.oneHandedItemAllowed = true;
            trigger.twoHandedItemAllowed = true;
            trigger.holdInteraction = true;
            trigger.timeToHold = hold;
            trigger.interactCooldown = true;
            trigger.cooldownTime = 1f;
            trigger.onInteract = new InteractEvent();
            trigger.onInteractEarly = new InteractEvent();
            trigger.onInteractEarlyOtherClients = new InteractEvent();
            trigger.onStopInteract = new InteractEvent();
            trigger.onCancelAnimation = new InteractEvent();
            trigger.holdingInteractEvent = new InteractEventFloat();
            if (use != null)
            {
                trigger.onInteract.AddListener(p =>
                {
                    if (p != null && p == PlayerWarp.Local)
                    {
                        use(p);
                    }
                });
            }
            return trigger;
        }

        // ------------------------------------------------------------ faíscas

        private static GameObject sparkPrefab;

        /// <summary>As faíscas do aparato (LungProp.sparkParticle), numa posição, apagadas sozinhas depois.</summary>
        public static void Sparks(Vector3 at, Quaternion rotation, Transform parent)
        {
            if (sparkPrefab == null)
            {
                var item = CompanyDrill.ApparatusItem();
                var lung = item != null ? item.spawnPrefab.GetComponent<LungProp>() : null;
                sparkPrefab = lung != null ? lung.sparkParticle : null;
                if (sparkPrefab == null)
                {
                    return;
                }
            }
            var go = Object.Instantiate(sparkPrefab, at, rotation, parent);
            go.SetActive(true);
            foreach (var ps in go.GetComponentsInChildren<ParticleSystem>(true))
            {
                ps.Play(true);
            }
            foreach (var a in go.GetComponentsInChildren<AudioSource>(true))
            {
                a.volume *= 0.35f * ModConfig.CompanyDrillVolume.Value;
            }
            Object.Destroy(go, 4f);
        }

        // ------------------------------------------------------------ poeira

        private static Material dustMaterial;
        private static bool loggedSmoke;
        private static Texture2D softDot;

        internal static Material DustMaterial()
        {
            if (dustMaterial != null)
            {
                return dustMaterial;
            }
            // um material de fumaça de algum efeito do jogo (os do HDRP/Unlit ignoram a cor da partícula)
            string[] keys = { "smoke", "dust", "cloud" };
            var vanilla = Resources.FindObjectsOfTypeAll<ParticleSystemRenderer>()
                .Select(r => r != null ? r.sharedMaterial : null)
                .Where(m => m != null && m.shader != null && !m.shader.name.Contains("Unlit") && keys.Any(k => m.name.ToLowerInvariant().Contains(k)))
                .FirstOrDefault();
            if (vanilla != null)
            {
                dustMaterial = new Material(vanilla) { name = "BowserMod.DrillDust (" + vanilla.name + ")" };
                Plugin.Log.LogInfo($"Company drill: dust uses the game's particle material '{vanilla.name}' ({vanilla.shader.name}).");
            }
            else
            {
                dustMaterial = MaterialFactory.CreateUnlitTransparent("BowserMod.DrillDust", SoftDot(), new Color(0.42f, 0.4f, 0.37f, 0.35f), false);
                Plugin.Log.LogInfo("Company drill: no smoke material found in the game, dust uses a plain one.");
            }
            return dustMaterial;
        }

        /// <summary>
        /// Cópia tingida do material de fumaça do jogo (partícula com alfa macio). O HDRP/Unlit com textura de alfa
        /// aparecia como quadrados opacos; o de fumaça do jogo é o mesmo usado na poeira da broca.
        /// </summary>
        internal static Material TintedSmoke(string name, Color tint)
        {
            var baseMat = DustMaterial();
            var m = new Material(baseMat) { name = name };
            // só a cor: o alfa fica o do original (com recorte por alfa ligado, um alfa menor some com a partícula inteira)
            foreach (var prop in new[] { "_BaseColor", "_UnlitColor", "_Color", "_TintColor" })
            {
                if (m.HasProperty(prop))
                {
                    var c = m.GetColor(prop);
                    m.SetColor(prop, new Color(tint.r, tint.g, tint.b, c.a));
                }
            }
            if (!loggedSmoke)
            {
                loggedSmoke = true;
                string F(string prop) => m.HasProperty(prop) ? m.GetFloat(prop).ToString("0.##") : "-";
                string C(string prop) => baseMat.HasProperty(prop) ? baseMat.GetColor(prop).ToString() : "-";
                Plugin.Log.LogInfo($"Smoke material '{baseMat.name}' ({baseMat.shader.name}): queue {baseMat.renderQueue}, surface {F("_SurfaceType")}, " +
                    $"alphaClip {F("_AlphaCutoffEnable")} cutoff {F("_AlphaCutoff")}, baseColor {C("_BaseColor")}, " +
                    $"map {(baseMat.HasProperty("_BaseColorMap") && baseMat.GetTexture("_BaseColorMap") != null ? baseMat.GetTexture("_BaseColorMap").name : "-")}");
            }
            return m;
        }

        internal static Texture2D SoftDot()
        {
            if (softDot != null)
            {
                return softDot;
            }
            const int n = 64;
            softDot = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = "BowserMod.SoftDot", wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++)
                {
                    float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                    float a = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                    a = a * a * (3f - 2f * a);
                    px[y * n + x] = new Color32(255, 255, 255, (byte)(a * 255));
                }
            }
            softDot.SetPixels32(px);
            softDot.Apply(false, true);
            return softDot;
        }

        /// <summary>Nuvem de poeira saindo de um ponto na direção <paramref name="facing"/>.</summary>
        public static ParticleSystem Dust(Transform parent, Vector3 at, Vector3 facing)
        {
            var go = new GameObject("BowserMod.DrillDust");
            go.transform.SetParent(parent, true);
            go.transform.position = at;
            go.transform.rotation = Quaternion.LookRotation(facing);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true;
            main.duration = 5f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(3f, 6f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.3f, 1.4f);
            main.startSize = new ParticleSystem.MinMaxCurve(1.0f, 2.4f);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startColor = new Color(0.45f, 0.42f, 0.38f, 0.4f);
            main.gravityModifier = -0.01f;
            main.maxParticles = 300;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.playOnAwake = false;
            var emission = ps.emission;
            emission.rateOverTime = 0f;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 50f;
            shape.radius = 1.6f;
            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.6f), new Keyframe(0.5f, 1f), new Keyframe(1f, 1.4f)));
            var color = ps.colorOverLifetime;
            color.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.15f), new GradientAlphaKey(0.6f, 0.6f), new GradientAlphaKey(0f, 1f) });
            color.color = grad;
            var drag = ps.limitVelocityOverLifetime;
            drag.enabled = true;
            drag.drag = 0.6f;
            var rend = go.GetComponent<ParticleSystemRenderer>();
            rend.sharedMaterial = DustMaterial();
            rend.renderMode = ParticleSystemRenderMode.Billboard;
            rend.sortMode = ParticleSystemSortMode.Distance;
            rend.allowOcclusionWhenDynamic = false;
            ps.Play();
            return ps;
        }

        // ------------------------------------------------------------ entulho

        /// <summary>Pedra irregular de faces chapadas (icosaedro deformado), raio ~1.</summary>
        public static Mesh Rock(System.Random rng)
        {
            float t = (1f + Mathf.Sqrt(5f)) / 2f;
            var p = new List<Vector3>
            {
                new Vector3(-1, t, 0), new Vector3(1, t, 0), new Vector3(-1, -t, 0), new Vector3(1, -t, 0),
                new Vector3(0, -1, t), new Vector3(0, 1, t), new Vector3(0, -1, -t), new Vector3(0, 1, -t),
                new Vector3(t, 0, -1), new Vector3(t, 0, 1), new Vector3(-t, 0, -1), new Vector3(-t, 0, 1),
            };
            int[] f =
            {
                0, 11, 5, 0, 5, 1, 0, 1, 7, 0, 7, 10, 0, 10, 11, 1, 5, 9, 5, 11, 4, 11, 10, 2, 10, 7, 6, 7, 1, 8,
                3, 9, 4, 3, 4, 2, 3, 2, 6, 3, 6, 8, 3, 8, 9, 4, 9, 5, 2, 4, 11, 6, 2, 10, 8, 6, 7, 9, 8, 1,
            };
            var squash = new Vector3(0.8f + (float)rng.NextDouble() * 0.4f, 0.55f + (float)rng.NextDouble() * 0.35f, 0.8f + (float)rng.NextDouble() * 0.4f);
            for (int i = 0; i < p.Count; i++)
            {
                p[i] = Vector3.Scale(p[i].normalized * (0.75f + (float)rng.NextDouble() * 0.4f), squash);
            }
            var v = new List<Vector3>();
            var n = new List<Vector3>();
            var uv = new List<Vector2>();
            var tri = new List<int>();
            for (int i = 0; i < f.Length; i += 3)
            {
                Vector3 a = p[f[i]], b = p[f[i + 1]], c = p[f[i + 2]];
                var normal = Vector3.Cross(b - a, c - a).normalized;
                if (Vector3.Dot(normal, a + b + c) < 0f)
                {
                    (b, c) = (c, b);
                    normal = -normal;
                }
                int k = v.Count;
                v.Add(a); v.Add(b); v.Add(c);
                n.Add(normal); n.Add(normal); n.Add(normal);
                uv.Add(new Vector2(a.x + a.y, a.z)); uv.Add(new Vector2(b.x + b.y, b.z)); uv.Add(new Vector2(c.x + c.y, c.z));
                tri.Add(k); tri.Add(k + 1); tri.Add(k + 2);
            }
            var m = new Mesh { name = "BowserMod.Rock" };
            m.SetVertices(v);
            m.SetNormals(n);
            m.SetUVs(0, uv);
            m.SetTriangles(tri, 0);
            m.RecalculateBounds();
            m.RecalculateTangents();
            return m;
        }

        /// <summary>Caixa (pedaço chapado da parede), centrada na origem.</summary>
        public static Mesh Slab(Vector3 size)
        {
            var mb = new MeshBuilder();
            mb.Box(Vector3.zero, Quaternion.identity, size, 1f);
            return mb.Build("BowserMod.Slab");
        }
    }

    /// <summary>Monta malhas simples garantindo o lado da frente de cada triângulo (o Unity desenha só um lado).</summary>
    internal class MeshBuilder
    {
        public readonly List<Vector3> V = new List<Vector3>();
        public readonly List<Vector3> N = new List<Vector3>();
        public readonly List<Vector2> UV = new List<Vector2>();
        public readonly List<int> T = new List<int>();

        public int Add(Vector3 p, Vector3 n, Vector2 uv)
        {
            V.Add(p);
            N.Add(n);
            UV.Add(uv);
            return V.Count - 1;
        }

        /// <summary>Triângulo virado para <paramref name="facing"/> (troca a ordem se precisar).</summary>
        public void Tri(int a, int b, int c, Vector3 facing)
        {
            if (Vector3.Dot(Vector3.Cross(V[b] - V[a], V[c] - V[a]), facing) < 0f)
            {
                (b, c) = (c, b);
            }
            T.Add(a);
            T.Add(b);
            T.Add(c);
        }

        public void Quad(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, Vector3 normal, float uScale, float vScale)
        {
            float w = Vector3.Distance(p0, p1) * uScale, h = Vector3.Distance(p0, p3) * vScale;
            int a = Add(p0, normal, new Vector2(0, 0)), b = Add(p1, normal, new Vector2(w, 0)),
                c = Add(p2, normal, new Vector2(w, h)), d = Add(p3, normal, new Vector2(0, h));
            Tri(a, b, c, normal);
            Tri(a, c, d, normal);
        }

        /// <summary>Caixa com faces para fora.</summary>
        public void Box(Vector3 center, Quaternion rot, Vector3 size, float uvScale)
        {
            var h = size / 2f;
            Vector3 P(float x, float y, float z) => center + rot * new Vector3(x * h.x, y * h.y, z * h.z);
            Vector3 R(Vector3 d) => rot * d;
            Quad(P(-1, 1, -1), P(1, 1, -1), P(1, 1, 1), P(-1, 1, 1), R(Vector3.up), uvScale, uvScale);
            Quad(P(-1, -1, -1), P(1, -1, -1), P(1, -1, 1), P(-1, -1, 1), R(Vector3.down), uvScale, uvScale);
            Quad(P(-1, -1, 1), P(1, -1, 1), P(1, 1, 1), P(-1, 1, 1), R(Vector3.forward), uvScale, uvScale);
            Quad(P(-1, -1, -1), P(1, -1, -1), P(1, 1, -1), P(-1, 1, -1), R(Vector3.back), uvScale, uvScale);
            Quad(P(1, -1, -1), P(1, -1, 1), P(1, 1, 1), P(1, 1, -1), R(Vector3.right), uvScale, uvScale);
            Quad(P(-1, -1, -1), P(-1, -1, 1), P(-1, 1, 1), P(-1, 1, -1), R(Vector3.left), uvScale, uvScale);
        }

        public Mesh Build(string name, bool recalcNormals = false)
        {
            var m = new Mesh { name = name, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            m.SetVertices(V);
            m.SetNormals(N);
            m.SetUVs(0, UV);
            m.SetTriangles(T, 0);
            if (recalcNormals)
            {
                m.RecalculateNormals();
            }
            m.RecalculateBounds();
            m.RecalculateTangents();
            return m;
        }
    }
}

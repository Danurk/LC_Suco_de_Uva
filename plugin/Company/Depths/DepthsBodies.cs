using System.Collections.Generic;
using BowserMod.World;
using UnityEngine;
using Random = System.Random;

namespace BowserMod.Company
{
    /// <summary>
    /// Corpos de funcionários (para as cápsulas da criogenia): a malha do próprio funcionário do jogo, "congelada" na
    /// pose de agora do jogador local (de pé, no elevador) com SkinnedMeshRenderer.BakeMesh, passada para o quadro do
    /// jogador (pés em y = 0, de frente para +Z) e guardada. O material é o macacão do jogo, azulado (congelado).
    /// E as chamas da fornalha: partículas que sobem (somam luz), com a luz oscilando devagar (nada pisca).
    /// </summary>
    internal partial class DepthsManager
    {
        private static Mesh bodyMesh;
        private static Material[] bodyMaterials;
        /// <summary>Os materiais originais do traje (sem o tom de gelo), para quem não está congelado.</summary>
        private static Material[] bodyMaterialsPlain;
        /// <summary>Altura real do corpo do funcionário (sem os vértices soltos); os corpos usam esse tamanho, igual ao dos jogadores.</summary>
        private static float bodyHeight = 2.4f;
        /// <summary>Largura (x) e profundidade (z) reais do corpo, sem os vértices soltos.</summary>
        private static float bodyWidth = 1f, bodyDepth = 0.6f;
        /// <summary>O traje do jogo tingido de amarelo (traje de proteção vazio pendurado no armário).</summary>
        private static Material[] bodyMaterialsHazmat;

        /// <summary>Altura de um funcionário em tamanho real (para dimensionar cápsulas, macas e tubos em volta dele).</summary>
        private static float BodyHeight()
        {
            EnsureBody();
            return bodyHeight;
        }

        private static bool EnsureBody()
        {
            if (bodyMesh != null)
            {
                return true;
            }
            var p = PlayerWarp.Local;
            var smr = p != null ? p.thisPlayerModel : null;
            if (smr == null || smr.sharedMesh == null)
            {
                return false;
            }
            var baked = new Mesh();
            smr.BakeMesh(baked, true);
            var verts = baked.vertices;
            var normals = baked.normals;
            var toPlayer = Quaternion.Inverse(p.transform.rotation);
            for (int i = 0; i < verts.Length; i++)
            {
                var world = smr.transform.position + smr.transform.rotation * verts[i];
                verts[i] = toPlayer * (world - p.transform.position);
                if (i < normals.Length)
                {
                    normals[i] = toPlayer * (smr.transform.rotation * normals[i]);
                }
            }
            // recentraliza: pés em y = 0 e o meio em x = z = 0 (a malha saía deslocada e ficava fora da cápsula).
            // A caixa da malha inteira tem vértices soltos longe do corpo (dava 3,4 m de altura e o corpo, escalado
            // por ela, saía com pouco mais da metade do tamanho de um jogador): usa os percentis, sem as pontas.
            var ys = new float[verts.Length];
            var xs = new float[verts.Length];
            var zs = new float[verts.Length];
            for (int i = 0; i < verts.Length; i++)
            {
                ys[i] = verts[i].y;
                xs[i] = verts[i].x;
                zs[i] = verts[i].z;
            }
            System.Array.Sort(ys);
            System.Array.Sort(xs);
            System.Array.Sort(zs);
            int lo = Mathf.Clamp(verts.Length / 400, 0, verts.Length - 1), hi = Mathf.Clamp(verts.Length - 1 - verts.Length / 400, 0, verts.Length - 1);
            bodyHeight = Mathf.Clamp(ys[hi] - ys[lo], 1.5f, 3.2f);
            bodyWidth = Mathf.Clamp(xs[hi] - xs[lo], 0.4f, 1.6f);
            bodyDepth = Mathf.Clamp(zs[hi] - zs[lo], 0.2f, 1.0f);
            var shift = new Vector3((xs[lo] + xs[hi]) / 2f, ys[lo], (zs[lo] + zs[hi]) / 2f);
            // a malha "assada" saía maior que o jogador de verdade: usa a altura dos olhos da câmera (de pé) como
            // referência do tamanho real e reescala o corpo para ela (topo do capacete ~7% acima dos olhos)
            float rawHeight = bodyHeight, scale = 1f;
            if (p.gameplayCamera != null && !p.isCrouching)
            {
                float eye = p.gameplayCamera.transform.position.y - p.transform.position.y;
                if (eye > 1.2f && eye < 3f)
                {
                    scale = Mathf.Clamp(eye * 1.07f / rawHeight, 0.5f, 1.5f);
                }
            }
            for (int i = 0; i < verts.Length; i++)
            {
                verts[i] = (verts[i] - shift) * scale;
            }
            bodyHeight *= scale;
            bodyWidth *= scale;
            bodyDepth *= scale;
            Plugin.Log.LogInfo($"Company depths: body raw {rawHeight:F2} m -> {bodyHeight:F2} m (scale {scale:F2}, by eye height).");
            baked.vertices = verts;
            baked.normals = normals;
            baked.RecalculateBounds();
            baked.name = "BowserMod.FrozenEmployee";
            bodyMesh = baked;
            var mats = smr.sharedMaterials;
            bodyMaterialsPlain = (Material[])mats.Clone();
            bodyMaterials = new Material[mats.Length];
            bodyMaterialsHazmat = new Material[mats.Length];
            for (int i = 0; i < mats.Length; i++)
            {
                if (mats[i] == null)
                {
                    continue;
                }
                var hz = new Material(mats[i]) { name = mats[i].name + " (hazmat)" };
                if (hz.HasProperty("_BaseColor"))
                {
                    hz.SetColor("_BaseColor", new Color(1f, 0.86f, 0.22f, 1f));
                }
                bodyMaterialsHazmat[i] = hz;
                var m = new Material(mats[i]) { name = mats[i].name + " (frozen)" };
                if (m.HasProperty("_BaseColor"))
                {
                    var c = m.GetColor("_BaseColor");
                    m.SetColor("_BaseColor", new Color(c.r * 0.55f, c.g * 0.68f, c.b * 0.85f, c.a));
                }
                bodyMaterials[i] = m;
            }
            Plugin.Log.LogInfo($"Company depths: employee mesh baked ({verts.Length} verts, body {bodyHeight:F2} m tall, box {bodyMesh.bounds.size.y:F2} m).");
            return true;
        }

        /// <summary>
        /// Um funcionário congelado de pé, com os pés em <paramref name="feet"/> (quadro do módulo), girado por <paramref name="rot"/>,
        /// no tamanho real de um jogador (só encolhe se não couber em <paramref name="maxHeight"/>).
        /// </summary>
        private void FrozenBody(FacilityKit k, Vector3 feet, Quaternion rot, float maxHeight = float.MaxValue, bool frozen = true)
        {
            if (!EnsureBody())
            {
                return;
            }
            var go = new GameObject("BowserMod.FrozenEmployee");
            go.transform.SetParent(k.Root, false);
            go.transform.localPosition = feet;
            go.transform.localRotation = rot;
            go.transform.localScale = Vector3.one * Mathf.Min(1f, maxHeight / bodyHeight);
            go.AddComponent<MeshFilter>().sharedMesh = bodyMesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterials = frozen ? bodyMaterials : bodyMaterialsPlain;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        /// <summary>Um funcionário deitado de costas (maca, mesa de cirurgia): cabeça para <paramref name="headDir"/>.</summary>
        private float LyingBody(FacilityKit k, Vector3 bedTop, Vector3 headDir, float maxLength = float.MaxValue)
        {
            if (!EnsureBody())
            {
                return 0f;
            }
            float length = Mathf.Min(bodyHeight, maxLength);
            // de pé ele olha para +Z com a cabeça em +Y: deita girando para a cabeça apontar para headDir e o rosto para cima
            var rot = Quaternion.LookRotation(Vector3.up, headDir);
            float h = bodyHeight;
            float depth = Mathf.Min(bodyMesh.bounds.size.z, 0.6f * h) * (length / h);
            var go = new GameObject("BowserMod.LyingEmployee");
            go.transform.SetParent(k.Root, false);
            go.transform.localRotation = rot;
            go.transform.localScale = Vector3.one * (length / h);
            go.transform.localPosition = bedTop - headDir * (length / 2f) + Vector3.up * (depth / 2f);
            go.AddComponent<MeshFilter>().sharedMesh = bodyMesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterials = bodyMaterialsPlain ?? bodyMaterials;
            return depth;
        }

        // ------------------------------------------------------------------ chamas

        private static Material flameMaterial;

        /// <summary>Chamas subindo numa boca de fornalha (largura w, de frente para "facing"), com a luz oscilando devagar.</summary>
        private void Flames(FacilityKit k, Vector3 center, Vector3 facing, float width, UnityEngine.Rendering.HighDefinition.HDAdditionalLightData light)
        {
            if (flameMaterial == null)
            {
                flameMaterial = Assets.MaterialFactory.CreateUnlitTransparent("BowserMod.Flame", PropTex.Flame(), new Color(1f, 0.55f, 0.18f, 0.85f), additive: true);
            }
            var go = new GameObject("BowserMod.Flames");
            go.transform.SetParent(k.Root, false);
            go.transform.localPosition = center;
            go.transform.localRotation = Quaternion.LookRotation(Vector3.up, facing);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true;
            main.duration = 2f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.5f, 1.0f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.6f, 1.4f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.35f, 0.8f);
            main.startRotation = new ParticleSystem.MinMaxCurve(-0.3f, 0.3f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.75f, 0.3f, 0.9f), new Color(1f, 0.35f, 0.08f, 0.8f));
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.maxParticles = 80;
            main.playOnAwake = true;
            var em = ps.emission;
            em.rateOverTime = 28f * width;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(width, 0.15f, 0.1f);
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(new[] { new GradientColorKey(new Color(1f, 0.9f, 0.55f), 0f), new GradientColorKey(new Color(1f, 0.4f, 0.1f), 0.5f), new GradientColorKey(new Color(0.5f, 0.08f, 0.02f), 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.9f, 0.15f), new GradientAlphaKey(0.5f, 0.6f), new GradientAlphaKey(0f, 1f) });
            col.color = grad;
            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.7f), new Keyframe(0.4f, 1f), new Keyframe(1f, 0.2f)));
            var rend = go.GetComponent<ParticleSystemRenderer>();
            rend.sharedMaterial = flameMaterial;
            rend.renderMode = ParticleSystemRenderMode.Billboard;
            rend.allowOcclusionWhenDynamic = false;
            ps.Play();
            if (light != null)
            {
                go.AddComponent<FireGlow>().Light = light;
            }
        }
    }

    /// <summary>A luz da fornalha oscila devagar (duas ondas lentas, ±20%): parece fogo, sem piscar.</summary>
    internal class FireGlow : MonoBehaviour
    {
        public UnityEngine.Rendering.HighDefinition.HDAdditionalLightData Light;
        private float baseIntensity = -1f, phase;

        private void Start()
        {
            phase = UnityEngine.Random.value * 10f;
        }

        private void Update()
        {
            if (Light == null)
            {
                return;
            }
            if (baseIntensity < 0f)
            {
                baseIntensity = Light.intensity;
            }
            float t = Time.time + phase;
            Light.intensity = baseIntensity * (0.85f + 0.1f * Mathf.Sin(t * 1.7f) + 0.06f * Mathf.Sin(t * 3.1f + 1f));
        }
    }
}

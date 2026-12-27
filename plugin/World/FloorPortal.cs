using System;
using Object = UnityEngine.Object;
using System.Collections.Generic;
using BowserMod.Assets;
using GameNetcodeStuff;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace BowserMod.World
{
    /// <summary>
    /// Buraco no chão que é um portal (como o da sala amarela para as Backrooms, estilo Immersive Portals): o disco
    /// mostra, ao vivo, o lugar de destino visto de cima (uma segunda câmera no ponto correspondente; a imagem vai no
    /// disco com coordenadas de tela). Quem pisa no meio deixa de colidir com o chão ali, cai de verdade e, ao passar
    /// do plano, continua a queda do lado de lá, sem corte. Usado pelo buraco do Bongo Bongo e pelo cano do Bowser.
    /// </summary>
    [DefaultExecutionOrder(30000)]
    internal sealed class FloorPortal : MonoBehaviour
    {
        private const int Rings = 8, Segments = 48;

        /// <summary>Raio da imagem.</summary>
        public float Radius = 1.8f;

        /// <summary>Width of each of the two dark rings round it.</summary>
        public float Rim = 0.25f;
        /// <summary>Raio em que o chão some para quem pisa.</summary>
        public float FallRadius = 1.25f;
        /// <summary>Altura do disco acima do ponto do portal.</summary>
        public float SurfaceY = 0.02f;
        /// <summary>Anéis escuros em volta (o buraco do Bongo; o cano já tem a borda).</summary>
        public bool SoftEdge = true;
        /// <summary>Ponto do mundo que corresponde ao centro do buraco, do lado de lá (o plano de chegada).</summary>
        public Func<Vector3> Destination;
        /// <summary>A posição já está do lado de lá (não cai de novo, a câmera não desenha).</summary>
        public Func<Vector3, bool> InDestination;
        /// <summary>Condição extra para o jogador local poder cair.</summary>
        public Func<PlayerControllerB, bool> CanFall;
        public Action OnStartFall;
        /// <summary>Passou do plano: posição correspondente do lado de lá e direção do jogador.</summary>
        public Action<Vector3, float> OnCross;

        private bool sealedShut;
        private Vector3 srcPos;
        private GameObject visual;
        private Renderer surface;
        private Mesh surfaceMesh;
        private Vector3[] surfaceWorld;
        private readonly List<Vector2> uvs = new List<Vector2>();
        private readonly List<Collider> floorColliders = new List<Collider>();
        private CharacterController ignoring;
        private float fallingFor;
        private Camera cam;
        private HDAdditionalCameraData hd;
        private Camera copiedFrom;
        private RenderTexture rt;
        private Material imageMat;
        // malhas e materiais criados aqui: destruídos junto (senão ficariam na memória a cada rodada)
        private readonly List<Object> owned = new List<Object>();

        private void Start()
        {
            srcPos = transform.position;
            visual = new GameObject("Visual");
            visual.transform.SetParent(transform, false);

            // superfície da imagem: disco em anéis (UV por vértice em coordenadas de tela; malha densa para a
            // interpolação não entortar a imagem)
            var verts = new List<Vector3> { new Vector3(0f, SurfaceY, 0f) };
            var tris = new List<int>();
            for (int r = 1; r <= Rings; r++)
            {
                float rad = Radius * r / Rings;
                for (int k = 0; k < Segments; k++)
                {
                    float a = k * Mathf.PI * 2f / Segments;
                    verts.Add(new Vector3(Mathf.Sin(a) * rad, SurfaceY, Mathf.Cos(a) * rad));
                }
            }
            for (int k = 0; k < Segments; k++)
            {
                int n = (k + 1) % Segments;
                tris.AddRange(new[] { 0, 1 + k, 1 + n });
            }
            for (int r = 1; r < Rings; r++)
            {
                int a0 = 1 + (r - 1) * Segments, b0 = 1 + r * Segments;
                for (int k = 0; k < Segments; k++)
                {
                    int n = (k + 1) % Segments;
                    tris.AddRange(new[] { a0 + k, b0 + k, b0 + n, a0 + k, b0 + n, a0 + n });
                }
            }
            surfaceMesh = new Mesh { name = "BowserMod.FloorPortalSurface" };
            surfaceMesh.MarkDynamic();
            surfaceMesh.SetVertices(verts);
            surfaceMesh.SetTriangles(tris, 0);
            uvs.Clear();
            foreach (var _ in verts)
            {
                uvs.Add(new Vector2(0.5f, 0.5f));
            }
            surfaceMesh.SetUVs(0, uvs);
            surfaceMesh.RecalculateNormals();
            surfaceMesh.RecalculateBounds();
            surfaceWorld = new Vector3[verts.Count];
            for (int v = 0; v < verts.Count; v++)
            {
                surfaceWorld[v] = transform.TransformPoint(verts[v]);
            }
            var surfGo = new GameObject("Image");
            surfGo.transform.SetParent(visual.transform, false);
            surfGo.AddComponent<MeshFilter>().sharedMesh = surfaceMesh;
            var mr = surfGo.AddComponent<MeshRenderer>();
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            imageMat = MaterialFactory.CreateUnlitOpaque("BowserMod.FloorPortalImage", null);
            owned.Add(imageMat);
            imageMat.SetColor("_UnlitColor", Color.black);
            mr.sharedMaterial = imageMat;
            surface = mr;

            if (SoftEdge)
            {
                // borda que esmaece em volta
                AddRing("PitEdge1", Radius, Radius + Rim, SurfaceY - 0.002f, 0.6f);
                AddRing("PitEdge2", Radius + Rim, Radius + 2f * Rim, SurfaceY - 0.004f, 0.3f);
            }
        }

        /// <summary>
        /// Tudo o que é sólido para o jogador na boca do buraco e logo abaixo dela, contando a largura do corpo:
        /// ignorado por quem cai. Refeito a cada queda (móveis e portas podem ter aparecido depois do buraco).
        /// </summary>
        private void GatherFloor(CharacterController cc)
        {
            floorColliders.Clear();
            float reach = FallRadius + cc.radius + 0.1f;
            foreach (var c in Physics.OverlapBox(srcPos + Vector3.down * 0.6f, new Vector3(reach, 0.75f, reach), Quaternion.identity, ~0, QueryTriggerInteraction.Ignore))
            {
                if (c != cc && !(c is CharacterController) && !c.transform.IsChildOf(cc.transform) && !Physics.GetIgnoreLayerCollision(cc.gameObject.layer, c.gameObject.layer))
                {
                    floorColliders.Add(c);
                }
            }
        }

        private void AddRing(string name, float inner, float outer, float height, float alpha)
        {
            const int n = 64;
            var v = new Vector3[n * 2];
            var t = new int[n * 6];
            for (int i = 0; i < n; i++)
            {
                float a = i * Mathf.PI * 2f / n;
                var d = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
                v[i * 2] = d * inner;
                v[i * 2 + 1] = d * outer;
                int k = (i + 1) % n;
                t[i * 6] = i * 2;
                t[i * 6 + 1] = k * 2;
                t[i * 6 + 2] = i * 2 + 1;
                t[i * 6 + 3] = k * 2;
                t[i * 6 + 4] = k * 2 + 1;
                t[i * 6 + 5] = i * 2 + 1;
            }
            var mesh = new Mesh { name = name, vertices = v, triangles = t };
            owned.Add(mesh);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            var go = new GameObject(name);
            go.transform.SetParent(visual.transform, false);
            go.transform.localPosition = new Vector3(0f, height, 0f);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mat = MaterialFactory.CreateUnlitTransparent(name, null, new Color(0f, 0f, 0f, alpha), false);
            owned.Add(mat);
            go.AddComponent<MeshRenderer>().sharedMaterial = mat;
        }

        /// <summary>Fecha o portal: some a imagem, ninguém mais cai (o componente fica, para quem quiser a posição).</summary>
        public void Seal()
        {
            if (sealedShut)
            {
                return;
            }
            sealedShut = true;
            SetIgnore(null, false);
            if (visual != null)
            {
                Destroy(visual);
            }
            if (cam != null)
            {
                cam.enabled = false;
            }
        }

        private void SetIgnore(CharacterController cc, bool on)
        {
            if (ignoring != null && (!on || ignoring != cc))
            {
                foreach (var c in floorColliders)
                {
                    if (c != null)
                    {
                        Physics.IgnoreCollision(ignoring, c, false);
                    }
                }
                ignoring = null;
            }
            if (on && cc != null && ignoring == null)
            {
                GatherFloor(cc);
                fallingFor = 0f;
                foreach (var c in floorColliders)
                {
                    if (c != null)
                    {
                        Physics.IgnoreCollision(cc, c, true);
                    }
                }
                ignoring = cc;
            }
        }

        private void LateUpdate()
        {
            var p = PlayerWarp.Local;
            if (sealedShut || p == null || StartOfRound.Instance.inShipPhase)
            {
                SetIgnore(null, false);
                if (cam != null)
                {
                    cam.enabled = false;
                }
                return;
            }
            var dstPos = Destination();
            var d = p.transform.position - srcPos;
            float flat = new Vector2(d.x, d.z).magnitude;

            // CanFall só decide se a queda começa: perguntar de novo no meio dela devolvia o chão com a pessoa dentro.
            // a queda: no meio do buraco o chão deixa de existir para o jogador local; passou do plano, continua
            // caindo do lado de lá (mesma posição relativa, mesma direção)
            if (!p.isPlayerDead && !InDestination(p.transform.position) && !p.isClimbingLadder && !p.inSpecialInteractAnimation
                && (ignoring != null || CanFall == null || CanFall(p)))
            {
                bool over = flat < FallRadius && d.y > -3f && d.y < 1.2f;
                bool stillIn = ignoring != null && flat < Radius && d.y < 0.3f && d.y > -3f;
                bool had = ignoring != null;
                SetIgnore(p.thisController, over || stillIn);
                if (!had && ignoring != null)
                {
                    OnStartFall?.Invoke();
                }
                fallingFor += Time.deltaTime;
                // passou do plano; ou algo o segurou na boca do buraco: atravessa do mesmo jeito, nunca fica preso no chão
                if (ignoring != null && (d.y < -0.6f || fallingFor > 1.5f))
                {
                    d.y = Mathf.Min(d.y, -0.6f);
                    SetIgnore(null, false);
                    if (cam != null)
                    {
                        cam.enabled = false;
                    }
                    OnCross(dstPos + d, p.transform.eulerAngles.y);
                    return;
                }
            }
            else
            {
                SetIgnore(null, false);
            }

            // longe (ou com a visão desligada): nem procura a câmera da tela
            var who = p.isPlayerDead && p.spectatedPlayerScript != null ? p.spectatedPlayerScript : p;
            if (!PortalQuality.Enabled || Vector3.Distance(who.transform.position, srcPos) > PortalQuality.Range + 3f)
            {
                if (cam != null && cam.enabled)
                {
                    cam.enabled = false;
                }
                imageMat.SetColor("_UnlitColor", Color.black);
                return;
            }
            var main = ViewCamera(p);
            bool near = PortalQuality.Enabled && main != null && !InDestination(main.transform.position)
                && Vector3.Distance(main.transform.position, srcPos) < PortalQuality.Range && main.transform.position.y > srcPos.y + 0.05f;
            bool show = near && GeometryUtility.TestPlanesAABB(GeometryUtility.CalculateFrustumPlanes(main), surface.bounds);
            if (!show)
            {
                if (cam != null)
                {
                    cam.enabled = false;
                }
                if (!near)
                {
                    // longe: preto (a imagem guardada seria de outro ângulo)
                    imageMat.SetColor("_UnlitColor", Color.black);
                }
                return;
            }
            EnsureCamera(main);
            cam.ResetProjectionMatrix();
            cam.fieldOfView = main.fieldOfView;
            cam.aspect = (float)rt.width / rt.height;
            cam.nearClipPlane = main.nearClipPlane;
            cam.farClipPlane = main.farClipPlane;
            cam.transform.SetPositionAndRotation(dstPos + (main.transform.position - srcPos), main.transform.rotation);
            // corte oblíquo no plano do buraco do lado de lá: só o que está abaixo dele aparece
            var camSpacePos = cam.worldToCameraMatrix.MultiplyPoint(dstPos);
            var camSpaceNormal = cam.worldToCameraMatrix.MultiplyVector(Vector3.down);
            float camSpaceDst = -Vector3.Dot(camSpacePos, camSpaceNormal);
            if (Mathf.Abs(camSpaceDst) > 0.05f)
            {
                cam.projectionMatrix = cam.CalculateObliqueMatrix(new Vector4(camSpaceNormal.x, camSpaceNormal.y, camSpaceNormal.z, camSpaceDst));
            }
            cam.enabled = true;

            var vp = main.projectionMatrix * main.worldToCameraMatrix;
            for (int i = 0; i < surfaceWorld.Length; i++)
            {
                var w = surfaceWorld[i];
                var clip = vp * new Vector4(w.x, w.y, w.z, 1f);
                float cw = Mathf.Max(clip.w, 0.001f);
                uvs[i] = new Vector2(clip.x / cw * 0.5f + 0.5f, clip.y / cw * 0.5f + 0.5f);
            }
            surfaceMesh.SetUVs(0, uvs);
            imageMat.SetColor("_UnlitColor", Color.white);
        }

        /// <summary>A câmera que está desenhando a tela do jogador (a dele, a do Mario, a de quem está assistindo).</summary>
        private Camera ViewCamera(PlayerControllerB local)
        {
            var sor = StartOfRound.Instance;
            if (sor.activeCamera != null && sor.activeCamera.isActiveAndEnabled && sor.activeCamera != cam)
            {
                return sor.activeCamera;
            }
            var screen = local != null && local.gameplayCamera != null ? local.gameplayCamera.targetTexture : null;
            foreach (var c in Camera.allCameras)
            {
                if (c != cam && c.targetTexture != null && c.targetTexture == screen)
                {
                    return c;
                }
            }
            return null;
        }

        private void EnsureCamera(Camera main)
        {
            if (cam == null)
            {
                var go = new GameObject("BowserMod.FloorPortalCamera");
                go.transform.SetParent(transform, false);
                cam = go.AddComponent<Camera>();
                cam.enabled = false;
                hd = go.AddComponent<HDAdditionalCameraData>();
            }
            if (copiedFrom != main)
            {
                copiedFrom = main;
                cam.CopyFrom(main);
                var src = main.GetComponent<HDAdditionalCameraData>();
                if (src != null)
                {
                    src.CopyTo(hd);
                }
                // a imagem passa de novo pelo pós-processamento da câmera de verdade: aqui ele fica desligado
                hd.customRenderingSettings = true;
                foreach (var field in new[]
                         {
                             FrameSettingsField.Tonemapping, FrameSettingsField.ColorGrading, FrameSettingsField.Bloom, FrameSettingsField.Vignette,
                             FrameSettingsField.FilmGrain, FrameSettingsField.Dithering, FrameSettingsField.ChromaticAberration, FrameSettingsField.LensDistortion,
                             FrameSettingsField.DepthOfField, FrameSettingsField.MotionBlur, FrameSettingsField.PaniniProjection, FrameSettingsField.CustomPass,
                             FrameSettingsField.CustomPostProcess, FrameSettingsField.MotionVectors,
                         })
                {
                    hd.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)field] = true;
                    hd.renderingPathCustomFrameSettings.SetEnabled(field, false);
                }
                cam.useOcclusionCulling = false;
                PortalQuality.Strip(hd);
            }
            var screen = main.targetTexture;
            PortalQuality.Size(screen != null ? screen.width : main.pixelWidth, screen != null ? screen.height : main.pixelHeight, out int w, out int h);
            if (rt == null || rt.width != w || rt.height != h)
            {
                if (rt != null)
                {
                    rt.Release();
                    Destroy(rt);
                }
                rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGBHalf) { name = "BowserMod.FloorPortalView" };
                rt.Create();
                imageMat.SetTexture("_UnlitColorMap", rt);
            }
            cam.targetTexture = rt;
            cam.depth = main.depth - 1f;
        }

        private void OnDestroy()
        {
            SetIgnore(null, false);
            if (rt != null)
            {
                rt.Release();
                Destroy(rt);
            }
            if (surfaceMesh != null)
            {
                Destroy(surfaceMesh);
            }
            foreach (var o in owned)
            {
                if (o != null)
                {
                    Destroy(o);
                }
            }
            owned.Clear();
        }

    }

    /// <summary>
    /// Depois de cair por um portal: a queda longa não machuca (como o Link entrando na sala do Bongo e o Mario
    /// caindo na arena do Bowser). Vale até o jogador pousar.
    /// </summary>
    internal sealed class SoftLanding : MonoBehaviour
    {
        private static SoftLanding runner;
        private static bool active;
        private static float since;
        private static string landSound;

        public static void Begin(string sound = null)
        {
            if (runner == null)
            {
                var go = new GameObject("BowserMod.SoftLanding");
                DontDestroyOnLoad(go);
                runner = go.AddComponent<SoftLanding>();
            }
            active = true;
            since = Time.time;
            landSound = sound;
        }

        /// <summary>Teleporte que mantém a velocidade de queda (o TeleportPlayer do jogo zera).</summary>
        public static void WarpKeepingFall(Vector3 world, float yaw, bool toArena, bool inside)
        {
            var p = PlayerWarp.Local;
            if (p == null)
            {
                return;
            }
            float fall = p.fallValue, fallUncapped = p.fallValueUncapped;
            PlayerWarp.WarpLocal(world, yaw, toArena, inside);
            p.fallValue = fall;
            p.fallValueUncapped = fallUncapped;
        }

        private void Update()
        {
            var p = PlayerWarp.Local;
            if (!active || p == null || p.isPlayerDead || StartOfRound.Instance.inShipPhase)
            {
                active = false;
                return;
            }
            // abaixo de -35 o jogo tira vida ao pousar: a queda pelo portal nunca chega lá
            p.fallValueUncapped = Mathf.Max(p.fallValueUncapped, -30f);
            if (Time.time - since > 0.3f && p.thisController.isGrounded)
            {
                active = false;
                if (landSound != null)
                {
                    ModAudio.Play2D(landSound, 0.7f, 0.15f);
                }
            }
            else if (Time.time - since > 20f)
            {
                active = false;
            }
        }
    }
}

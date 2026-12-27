using System;
using System.Collections.Generic;
using System.Linq;
using BowserMod.Assets;
using DunGen;
using GameNetcodeStuff;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace BowserMod.World
{
    /// <summary>
    /// Portal de ida para as Backrooms na sala amarela de carpete da facility (estilo Immersive Portals).
    /// Numa parede lisa da sala aparece uma passagem; olhando por ela se vê, ao vivo, um corredor das nossas Backrooms
    /// (uma segunda câmera, lá no labirinto, na posição correspondente à da câmera do jogador; a imagem é aplicada
    /// nas faces do vão com coordenadas de tela). Ao cruzar o plano da passagem o jogador é levado para o ponto
    /// correspondente, mesma direção, sem som nem música: não percebe a troca. Do lado de lá a passagem não existe
    /// (é só parede), então não tem volta. Quem ficou na sala continua vendo pelo vão quem atravessou, mas não ouve
    /// (o rádio também não passa voz, ver BackroomsSignal).
    /// Tudo sai da seed do mapa (chance, sala, parede, chegada): nenhuma mensagem de rede além do Warp normal.
    /// </summary>
    [DefaultExecutionOrder(30000)]
    internal class BackroomsPortal : MonoBehaviour
    {
        public static BackroomsPortal Instance;

        private const float HalfW = 0.95f;         // meia largura do vão (porta de verdade: o jogador tem ~2,5 m)
        private const float H = 3.3f;               // altura do vão (nunca menos de 3,2 m)
        private const float CrossZ = 0.12f;         // a travessia acontece a esta distância do vão (antes do corte de perto da câmera)
        private const float Side = 0.55f;           // parede lisa exigida de cada lado do vão
        private const float ArrivalOffset = 0.75f;  // do lado de lá, o plano fica esta distância na frente da parede
        private const float ViewRange = 40f;
        private const int Grid = 10;

        private int checkedSeed = int.MinValue;
        private GameObject root;
        private Transform frame;
        private Vector3 srcPos, dstPos, dstFwd;
        private Quaternion srcRot, dstRot;
        private Renderer surface;
        private Mesh surfaceMesh;
        private Vector3[] surfaceWorld;
        private readonly List<Vector2> uvs = new List<Vector2>();
        private Camera cam;
        private HDAdditionalCameraData hd;
        private Camera copiedFrom;
        private RenderTexture rt;
        private Material imageMat;
        private bool wasInFront;
        private Collider wallCollider;
        private CharacterController ignoring;

        public static void Create(GameObject host)
        {
            if (Instance == null)
            {
                Instance = host.AddComponent<BackroomsPortal>();
            }
        }

        private HDAdditionalCameraData blurCam;
        private float blurUntil;
        private bool blurHadCustom, blurWasMasked, blurWasOn;

        /// <summary>
        /// No quadro da travessia a câmera pula milhares de metros: o motion blur borrava a tela como num movimento
        /// enorme. Fica desligado por um instante e volta como estava.
        /// </summary>
        private void SuppressMotionBlur(Camera c)
        {
            var h = c != null ? c.GetComponent<HDAdditionalCameraData>() : null;
            if (h == null)
            {
                return;
            }
            if (blurCam != h)
            {
                RestoreMotionBlur();
                blurCam = h;
                blurHadCustom = h.customRenderingSettings;
                blurWasMasked = h.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)FrameSettingsField.MotionBlur];
                blurWasOn = h.renderingPathCustomFrameSettings.IsEnabled(FrameSettingsField.MotionBlur);
            }
            h.customRenderingSettings = true;
            h.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)FrameSettingsField.MotionBlur] = true;
            h.renderingPathCustomFrameSettings.SetEnabled(FrameSettingsField.MotionBlur, false);
            blurUntil = Time.time + 0.4f;
        }

        private void RestoreMotionBlur()
        {
            if (blurCam == null)
            {
                return;
            }
            blurCam.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)FrameSettingsField.MotionBlur] = blurWasMasked;
            blurCam.renderingPathCustomFrameSettings.SetEnabled(FrameSettingsField.MotionBlur, blurWasOn);
            blurCam.customRenderingSettings = blurHadCustom;
            blurCam = null;
        }

        private void LateUpdate()
        {
            if (blurCam != null && Time.time > blurUntil)
            {
                RestoreMotionBlur();
            }
            var sor = StartOfRound.Instance;
            var backrooms = BackroomsManager.Instance;
            if (sor == null || backrooms == null || sor.inShipPhase || RoundManager.Instance == null)
            {
                Teardown();
                return;
            }
            if (root == null && checkedSeed != sor.randomMapSeed && RoundManager.Instance.dungeonCompletedGenerating)
            {
                // the Backrooms are only built on days somebody can get there: first see whether this is one
                if (askedSeed != sor.randomMapSeed)
                {
                    askedSeed = sor.randomMapSeed;
                    if (!Today(sor.randomMapSeed))
                    {
                        checkedSeed = askedSeed;
                        return;
                    }
                    backrooms.Want("the yellow room has its passage");
                }
                if (backrooms.IsReady)
                {
                    checkedSeed = sor.randomMapSeed;
                    TrySetup(sor.randomMapSeed, force: false);
                }
            }
            if (root != null)
            {
                Tick();
            }
        }

        // ------------------------------------------------------------------ montagem

        private int askedSeed = int.MinValue;

        /// <summary>The facility has the yellow room and the day's draw gives it the passage: the same answer on every client.</summary>
        private static bool Today(int seed)
        {
            var room = FindYellowRoom(out _);
            if (room == null)
            {
                return false;
            }
            float chance = ModConfig.BackroomsPortalChance.Value;
            bool yes = new System.Random(seed + 0x59524D).NextDouble() < chance;
            if (!yes)
            {
                Plugin.Log.LogInfo($"Yellow room '{room.name}' spawned, no portal today (chance {chance:0.##}).");
            }
            return yes;
        }

        /// <summary>Por que o último TrySetup não montou o portal (para a mensagem do Shift+F1).</summary>
        private string failReason = "";

        private bool TrySetup(int seed, bool force)
        {
            var backrooms = BackroomsManager.Instance;
            if (!backrooms.HasPortalArrival)
            {
                failReason = "No arrival spot in the Backrooms.";
                return false;
            }
            var room = FindYellowRoom(out var floor);
            if (room == null)
            {
                failReason = "No yellow carpet room on this map.";
                return false;
            }
            if (!force && !Today(seed))
            {
                failReason = "No portal today (chance).";
                return false;
            }
            if (!FindWall(room, floor, out var wallPoint, out var normal, out var hit, out float ceiling))
            {
                Plugin.Log.LogWarning($"Yellow room '{room.name}': no flat wall wide enough for the portal.");
                failReason = "Yellow room found, but no wall fits the portal (see log).";
                return false;
            }
            Build(wallPoint, normal, hit, ceiling);
            dstFwd = backrooms.PortalArrivalForward;
            dstPos = backrooms.PortalArrivalWall + dstFwd * ArrivalOffset;
            dstRot = Quaternion.LookRotation(dstFwd);
            Plugin.Log.LogInfo($"Yellow room portal in '{room.name}' at {wallPoint} facing {normal} (ceiling {ceiling:0.0} m){(force ? " [debug]" : "")}.");
            backrooms.HostPrespawnForPortal();
            return true;
        }

        private static bool IsCarpet(Material m)
        {
            if (m == null)
            {
                return false;
            }
            var t = m.HasProperty("_BaseColorMap") ? m.GetTexture("_BaseColorMap") : m.HasProperty("_MainTex") ? m.GetTexture("_MainTex") : null;
            string n = t != null ? t.name : "";
            return n.IndexOf("CarpetTiles", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>A sala da facility com o carpete de placas (a "backrooms" do jogo); a mesma em todos os clientes.</summary>
        private static Tile FindYellowRoom(out Bounds floor)
        {
            floor = default;
            var found = new List<(Tile tile, Bounds b)>();
            foreach (var tile in FindObjectsOfType<Tile>())
            {
                if (BackroomsManager.IsIn(tile.transform.position))
                {
                    continue;
                }
                bool any = false;
                Bounds b = default;
                foreach (var r in tile.GetComponentsInChildren<MeshRenderer>(true))
                {
                    if (r.sharedMaterials.Any(IsCarpet))
                    {
                        if (!any)
                        {
                            b = r.bounds;
                            any = true;
                        }
                        else
                        {
                            b.Encapsulate(r.bounds);
                        }
                    }
                }
                if (any)
                {
                    found.Add((tile, b));
                }
            }
            foreach (var f in found)
            {
                Plugin.Log.LogInfo($"Carpet room candidate: '{f.tile.name}' at {f.tile.transform.position}, floor {f.b.size.x:0.0}x{f.b.size.z:0.0} m.");
            }
            // ordem fixa (a de FindObjectsOfType muda de máquina para máquina)
            var pick = found.OrderBy(f => Mathf.Round(f.tile.transform.position.x)).ThenBy(f => Mathf.Round(f.tile.transform.position.z)).FirstOrDefault();
            floor = pick.b;
            return pick.tile;
        }

        /// <summary>
        /// Parede lisa, sem porta, larga e alta o bastante. Testa vários pontos ao longo de cada parede (não só o meio);
        /// fica com o mais perto do meio da parede mais longe do centro da sala. Escreve no log por que cada parede foi recusada.
        /// </summary>
        private static bool FindWall(Tile tile, Bounds floorBounds, out Vector3 wallPoint, out Vector3 normal, out RaycastHit wallHit, out float ceiling)
        {
            wallPoint = normal = default;
            wallHit = default;
            ceiling = 0f;
            int mask = StartOfRound.Instance.collidersAndRoomMaskAndDefault;
            const QueryTriggerInteraction Q = QueryTriggerInteraction.Ignore;
            // o carpete faz parte da malha da sala inteira (teto incluído): desce de logo abaixo do topo e fica com a
            // superfície mais baixa que encontrar (o chão)
            var top = new Vector3(floorBounds.center.x, floorBounds.max.y - 0.2f, floorBounds.center.z);
            var hits = Physics.RaycastAll(top, Vector3.down, floorBounds.size.y + 2f, mask, Q).Where(x => x.point.y >= floorBounds.min.y - 0.5f).ToArray();
            if (hits.Length == 0)
            {
                Plugin.Log.LogWarning($"Yellow room portal: no floor under the room center (bounds {floorBounds.min.y:0.0}..{floorBounds.max.y:0.0}).");
                return false;
            }
            float floorY = hits.Min(x => x.point.y);
            var c = new Vector3(floorBounds.center.x, floorY, floorBounds.center.z);
            Plugin.Log.LogInfo($"Yellow room portal: floor at {floorY:0.00} (room bounds {floorBounds.min.y:0.0}..{floorBounds.max.y:0.0}, {hits.Length} surfaces below the top).");
            float bestScore = float.MinValue;
            bool ok = false;
            var t = tile.transform;
            var doorways = tile.AllDoorways.Select(d => d.transform.position).ToList();
            foreach (var raw in new[] { t.forward, t.right, -t.forward, -t.right })
            {
                var dir = new Vector3(raw.x, 0f, raw.z).normalized;
                var right = Vector3.Cross(Vector3.up, dir);
                var reasons = new Dictionary<string, int>();
                void No(string why) => reasons[why] = reasons.TryGetValue(why, out var n) ? n + 1 : 1;
                int tried = 0;
                for (float u = -7f; u <= 7.01f; u += 0.5f)
                {
                    var o = c + right * u;
                    if (!Physics.Raycast(o + Vector3.up * 1.4f, dir, out var h, 30f, mask, Q))
                    {
                        continue;
                    }
                    tried++;
                    if (Vector3.Dot(h.normal, -dir) < 0.9f)
                    {
                        No("not facing the room");
                        continue;
                    }
                    float d = h.distance;
                    if (d < 2.5f)
                    {
                        No("too close");
                        continue;
                    }
                    bool flat = true;
                    foreach (float s in new[] { -HalfW - Side, -HalfW, 0f, HalfW, HalfW + Side })
                    {
                        // rodapé e sanca podem sobressair um pouco: as alturas ficam longe deles
                        foreach (float y in new[] { 0.5f, 1.4f, H - 0.1f })
                        {
                            if (!Physics.Raycast(o + right * s + Vector3.up * y, dir, out var h2, d + 1.5f, mask, Q) || Mathf.Abs(h2.distance - d) > 0.15f)
                            {
                                flat = false;
                            }
                        }
                    }
                    if (!flat)
                    {
                        No("not flat/wide");
                        continue;
                    }
                    var foot = new Vector3(h.point.x, c.y, h.point.z);
                    float ceil = Physics.Raycast(foot - dir * 0.3f + Vector3.up * 0.2f, Vector3.up, out var ch, 12f, mask, Q) ? ch.distance + 0.2f : 6f;
                    if (ceil < H + 0.25f)
                    {
                        No($"ceiling {ceil:0.0} m");
                        continue;
                    }
                    if (doorways.Any(p => new Vector2(p.x - foot.x, p.z - foot.z).magnitude < HalfW + Side + 0.8f))
                    {
                        No("doorway nearby");
                        continue;
                    }
                    // parede longe do centro é melhor; no meio dela, melhor ainda
                    float score = d - Mathf.Abs(u) * 0.3f;
                    if (score > bestScore)
                    {
                        bestScore = score;
                        wallPoint = foot;
                        normal = -dir;
                        wallHit = h;
                        ceiling = ceil;
                        ok = true;
                    }
                    reasons["ok"] = reasons.TryGetValue("ok", out var k) ? k + 1 : 1;
                }
                Plugin.Log.LogInfo($"Yellow room portal: wall toward {dir}: {tried} spots, " + (reasons.Count == 0 ? "no wall hit" : string.Join(", ", reasons.Select(r => $"{r.Key} x{r.Value}"))) + ".");
            }
            return ok;
        }

        private static Material WallMaterial(RaycastHit h)
        {
            var mr = h.collider.GetComponent<MeshRenderer>();
            if (mr != null && mr.sharedMaterials.Length > 0)
            {
                var mats = mr.sharedMaterials;
                if (mats.Length > 1 && h.collider is MeshCollider mc && mc.sharedMesh != null && h.triangleIndex >= 0)
                {
                    var mesh = mc.sharedMesh;
                    int index = h.triangleIndex * 3;
                    for (int i = 0; i < mesh.subMeshCount && i < mats.Length; i++)
                    {
                        var sm = mesh.GetSubMesh(i);
                        if (index >= sm.indexStart && index < sm.indexStart + sm.indexCount)
                        {
                            return mats[i];
                        }
                    }
                }
                if (mats[0] != null)
                {
                    return mats[0];
                }
            }
            return MaterialFactory.CreateLit("BowserMod.PortalWall", null, new Color(0.62f, 0.55f, 0.32f), "OPAQUE", 0.5f, false);
        }

        private void Build(Vector3 wallPoint, Vector3 normal, RaycastHit wallHit, float ceiling)
        {
            root = new GameObject("BowserMod.YellowRoomPortal");
            frame = root.transform;
            frame.SetPositionAndRotation(wallPoint, Quaternion.LookRotation(normal));
            srcPos = frame.position;
            srcRot = Quaternion.LookRotation(-normal);
            wasInFront = false;

            // o vão fica rente à parede: a imagem é uma superfície plana colada nela. A parede da sala é uma malha só
            // (com o chão), sem como abrir um buraco: perto do vão o jogador local deixa de colidir com ela, e estas
            // caixas fazem o papel dela em volta do vão (lados, em cima) e do chão na frente.
            wallCollider = wallHit.collider;
            int layer = wallCollider.gameObject.layer;
            Plugin.Log.LogInfo($"Yellow room portal: wall collider '{wallCollider.name}', layer {layer}.");
            AddCollider(new Vector3(-HalfW - 1.25f, 3f, -0.5f), new Vector3(2.5f, 6f, 1f), layer);
            AddCollider(new Vector3(HalfW + 1.25f, 3f, -0.5f), new Vector3(2.5f, 6f, 1f), layer);
            AddCollider(new Vector3(0f, H + 1.5f, -0.5f), new Vector3(HalfW * 2f, 3f, 1f), layer);
            AddCollider(new Vector3(0f, -0.5f, 1f), new Vector3(HalfW * 2f + 5f, 1f, 4f), layer);

            var verts = new List<Vector3>();
            var tris = new List<int>();
            Grid4(verts, tris, new Vector3(-HalfW, 0.003f, 0.003f), new Vector3(HalfW, 0.003f, 0.003f), new Vector3(HalfW, H, 0.003f), new Vector3(-HalfW, H, 0.003f));
            surfaceMesh = new Mesh { name = "BowserMod.PortalSurface" };
            surfaceMesh.MarkDynamic();
            surfaceMesh.SetVertices(verts);
            surfaceMesh.SetTriangles(tris, 0);
            uvs.Clear();
            uvs.AddRange(verts.Select(_ => new Vector2(0.5f, 0.5f)));
            surfaceMesh.SetUVs(0, uvs);
            surfaceMesh.RecalculateNormals();
            surfaceMesh.RecalculateBounds();
            surfaceWorld = verts.Select(v => frame.TransformPoint(v)).ToArray();
            var surfGo = new GameObject("Image");
            surfGo.transform.SetParent(frame, false);
            surfGo.AddComponent<MeshFilter>().sharedMesh = surfaceMesh;
            var mr = surfGo.AddComponent<MeshRenderer>();
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            if (imageMat == null)
            {
                imageMat = MaterialFactory.CreateUnlitOpaque("BowserMod.PortalImage", null);
            }
            mr.sharedMaterial = imageMat;
            surface = mr;
        }

        private void AddCollider(Vector3 center, Vector3 size, int layer)
        {
            var go = new GameObject("Collider");
            go.transform.SetParent(frame, false);
            go.layer = layer;
            var bc = go.AddComponent<BoxCollider>();
            bc.center = center;
            bc.size = size;
        }

        private static void Grid4(List<Vector3> verts, List<int> tris, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            int start = verts.Count;
            for (int j = 0; j <= Grid; j++)
            {
                for (int i = 0; i <= Grid; i++)
                {
                    float u = (float)i / Grid, v = (float)j / Grid;
                    verts.Add(Vector3.Lerp(Vector3.Lerp(a, b, u), Vector3.Lerp(d, c, u), v));
                }
            }
            for (int j = 0; j < Grid; j++)
            {
                for (int i = 0; i < Grid; i++)
                {
                    int p = start + j * (Grid + 1) + i;
                    tris.Add(p);
                    tris.Add(p + Grid + 1);
                    tris.Add(p + 1);
                    tris.Add(p + 1);
                    tris.Add(p + Grid + 1);
                    tris.Add(p + Grid + 2);
                }
            }
        }

        private void Teardown()
        {
            if (root != null)
            {
                Destroy(root);
                root = null;
            }
            if (surfaceMesh != null)
            {
                Destroy(surfaceMesh);
                surfaceMesh = null;
            }
            if (cam != null)
            {
                cam.enabled = false;
            }
            BackroomsManager.PortalViewer = null;
            wasInFront = false;
            SetIgnore(null, false);
        }

        /// <summary>Liga/desliga a colisão do jogador local com a parede da sala (só perto do vão).</summary>
        private void SetIgnore(CharacterController cc, bool on)
        {
            if (ignoring != null && (!on || ignoring != cc))
            {
                if (wallCollider != null)
                {
                    Physics.IgnoreCollision(ignoring, wallCollider, false);
                }
                ignoring = null;
            }
            if (on && cc != null && wallCollider != null && ignoring == null)
            {
                Physics.IgnoreCollision(cc, wallCollider, true);
                ignoring = cc;
            }
        }

        // ------------------------------------------------------------------ a cada quadro

        private Vector3 MapPoint(Vector3 p) => dstPos + dstRot * (Quaternion.Inverse(srcRot) * (p - srcPos));

        private Quaternion MapRot(Quaternion r) => dstRot * Quaternion.Inverse(srcRot) * r;

        private void Tick()
        {
            var local = PlayerWarp.Local;
            var normal = frame.forward;

            // a travessia (só o jogador local; os outros chegam pelo Warp)
            if (local != null && !local.isPlayerDead && !BackroomsManager.IsIn(local.transform.position))
            {
                var probe = local.gameplayCamera != null && local.gameplayCamera.enabled
                    ? local.gameplayCamera.transform.position
                    : local.transform.position + Vector3.up * 1.2f;
                var lp = frame.InverseTransformPoint(probe);
                var body = frame.InverseTransformPoint(local.transform.position);
                SetIgnore(local.thisController, Mathf.Abs(body.x) < HalfW + 1.2f && body.z > -0.6f && body.z < 2.2f);
                bool inFront = lp.z > CrossZ;
                bool inOpening = Mathf.Abs(lp.x) < HalfW && lp.y > -0.5f && lp.y < H + 0.3f;
                if (wasInFront && !inFront && inOpening)
                {
                    wasInFront = false;
                    float yaw = local.transform.eulerAngles.y + (dstRot.eulerAngles.y - srcRot.eulerAngles.y);
                    SetIgnore(null, false);
                    SuppressMotionBlur(ViewCamera(local));
                    BackroomsManager.Instance.EnterThroughPortal(MapPoint(local.transform.position), yaw);
                    if (cam != null)
                    {
                        cam.enabled = false;
                    }
                    return;
                }
                wasInFront = inFront;
            }
            else
            {
                wasInFront = false;
                SetIgnore(null, false);
            }

            var main = ViewCamera(local);
            bool near = PortalQuality.Enabled && main != null && !BackroomsManager.IsIn(main.transform.position)
                && Vector3.Distance(main.transform.position, srcPos) < Mathf.Min(ViewRange, PortalQuality.Range) && Vector3.Dot(main.transform.position - srcPos, normal) > 0f;
            // luzes e pedaços do labirinto em volta da chegada: já ligados antes do vão entrar na tela
            BackroomsManager.PortalViewer = near ? dstPos + dstFwd * 3f : (Vector3?)null;
            bool show = near && GeometryUtility.TestPlanesAABB(GeometryUtility.CalculateFrustumPlanes(main), surface.bounds);
            if (!show)
            {
                if (cam != null)
                {
                    cam.enabled = false;
                }
                return;
            }
            EnsureCamera(main);
            cam.ResetProjectionMatrix();
            cam.fieldOfView = main.fieldOfView;
            cam.aspect = (float)rt.width / rt.height;
            cam.nearClipPlane = main.nearClipPlane;
            cam.farClipPlane = main.farClipPlane;
            cam.transform.SetPositionAndRotation(MapPoint(main.transform.position), MapRot(main.transform.rotation));
            // plano de corte oblíquo no plano da chegada: a parede de trás (e tudo atrás dela) não aparece
            var camSpacePos = cam.worldToCameraMatrix.MultiplyPoint(dstPos);
            var camSpaceNormal = cam.worldToCameraMatrix.MultiplyVector(dstFwd);
            float camSpaceDst = -Vector3.Dot(camSpacePos, camSpaceNormal);
            if (Mathf.Abs(camSpaceDst) > 0.05f)
            {
                cam.projectionMatrix = cam.CalculateObliqueMatrix(new Vector4(camSpaceNormal.x, camSpaceNormal.y, camSpaceNormal.z, camSpaceDst));
            }
            cam.enabled = true;

            // coordenadas de tela de cada vértice do vão, vistas pela câmera de verdade
            var vp = main.projectionMatrix * main.worldToCameraMatrix;
            for (int i = 0; i < surfaceWorld.Length; i++)
            {
                var w = surfaceWorld[i];
                var clip = vp * new Vector4(w.x, w.y, w.z, 1f);
                float cw = Mathf.Max(clip.w, 0.001f);
                uvs[i] = new Vector2(clip.x / cw * 0.5f + 0.5f, clip.y / cw * 0.5f + 0.5f);
            }
            surfaceMesh.SetUVs(0, uvs);
            imageMat.SetColor("_UnlitColor", Color.white * ModConfig.BackroomsPortalBrightness.Value * BackroomsManager.Instance.PortalGain);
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
                var go = new GameObject("BowserMod.PortalCamera");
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
                    // the air of the Backrooms belongs to this camera alone
                    src.volumeLayerMask &= ~(1 << BackroomsManager.PortalVolumes);
                    src.CopyTo(hd);
                }
                hd.volumeLayerMask = 1 << BackroomsManager.PortalVolumes;
                hd.clearColorMode = HDAdditionalCameraData.ClearColorMode.Color;
                hd.backgroundColorHDR = Color.black;
                // a imagem passa de novo pelo pós-processamento da câmera de verdade: aqui ele fica desligado
                // (senão o tom/cor/efeitos sairiam aplicados duas vezes)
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
                rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGBHalf) { name = "BowserMod.PortalView" };
                rt.Create();
                imageMat.SetTexture("_UnlitColorMap", rt);
            }
            cam.targetTexture = rt;
            cam.depth = main.depth - 1f;
        }

        // ------------------------------------------------------------------ teste

        /// <summary>Shift+F1: liga o portal neste mapa (sem a chance) e leva o jogador para a frente dele.</summary>
        public void DebugGoTo(PlayerControllerB p)
        {
            var backrooms = BackroomsManager.Instance;
            if (backrooms == null || !backrooms.IsReady)
            {
                backrooms?.WantAll("debug key");
                HUDManager.Instance.DisplayTip("Portal", "Building the Backrooms, press again in a few seconds.");
                return;
            }
            if (root == null && !TrySetup(StartOfRound.Instance.randomMapSeed, force: true))
            {
                HUDManager.Instance.DisplayTip("Portal", failReason);
                return;
            }
            var pos = srcPos + frame.forward * 4f;
            float yaw = Quaternion.LookRotation(-frame.forward).eulerAngles.y;
            PlayerWarp.WarpLocal(pos, yaw, toArena: false, inside: true);
        }

        private void OnDestroy()
        {
            Teardown();
            if (rt != null)
            {
                rt.Release();
            }
        }

        /// <summary>Malha simples com UV planar por metro (a moldura).</summary>
        private class BoxMesh
        {
            private readonly List<Vector3> v = new List<Vector3>();
            private readonly List<Vector3> n = new List<Vector3>();
            private readonly List<Vector2> uv = new List<Vector2>();
            private readonly List<int> t = new List<int>();
            private const float UvPerMeter = 0.5f;

            public void Face(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal)
            {
                int s = v.Count;
                foreach (var p in new[] { a, b, c, d })
                {
                    v.Add(p);
                    n.Add(normal);
                    var q = Mathf.Abs(normal.x) > 0.5f ? new Vector2(p.z, p.y) : Mathf.Abs(normal.y) > 0.5f ? new Vector2(p.x, p.z) : new Vector2(p.x, p.y);
                    uv.Add(q * UvPerMeter);
                }
                // vira o triângulo para a normal pedida
                var cross = Vector3.Cross(b - a, c - a);
                if (Vector3.Dot(cross, normal) >= 0f)
                {
                    t.AddRange(new[] { s, s + 2, s + 1, s, s + 3, s + 2 });
                }
                else
                {
                    t.AddRange(new[] { s, s + 1, s + 2, s, s + 2, s + 3 });
                }
            }

            public Mesh ToMesh(string name)
            {
                var m = new Mesh { name = name };
                m.SetVertices(v);
                m.SetNormals(n);
                m.SetUVs(0, uv);
                m.SetTriangles(t, 0);
                m.RecalculateTangents();
                m.RecalculateBounds();
                return m;
            }
        }
    }
}

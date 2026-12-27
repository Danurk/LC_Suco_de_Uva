using HarmonyLib;
using GameNetcodeStuff;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace BowserMod.Mario
{
    /// <summary>
    /// Câmera em terceira pessoa do Mario. A câmera do jogador (gameplayCamera) continua na cabeça,
    /// porque o jogo a usa para interagir, para os monstros verem o jogador e para o scan; ela só
    /// para de desenhar, e esta câmera (cópia dela, com a mesma textura de saída) desenha de trás
    /// do Mario, apontando para onde o mouse olha.
    /// </summary>
    internal class MarioCamera : MonoBehaviour
    {
        private const float Distance = 4.2f;
        private const float Height = 0.9f;
        private const float WallMargin = 0.25f;

        public Camera Cam { get; private set; }

        /// <summary>A câmera de terceira pessoa ligada agora (Mario ou Leon local), ou null.</summary>
        public static MarioCamera Active { get; private set; }
        private PlayerControllerB player;
        private Camera original;
        private Camera previousActive;
        private readonly System.Collections.Generic.List<Renderer> hiddenHead = new System.Collections.Generic.List<Renderer>();
        private bool visorWasEnabled;

        private const int LayerHelmetVisor = 7;

        public static MarioCamera Create(PlayerControllerB player)
        {
            var go = new GameObject("BowserMod.MarioCamera");
            var mc = go.AddComponent<MarioCamera>();
            mc.player = player;
            mc.original = player.gameplayCamera;
            mc.Cam = go.AddComponent<Camera>();
            mc.Cam.CopyFrom(mc.original);
            var src = mc.original.GetComponent<HDAdditionalCameraData>();
            var dst = go.AddComponent<HDAdditionalCameraData>();
            if (src != null)
            {
                src.CopyTo(dst);
            }
            mc.original.enabled = false;
            // o capacete (visor) fica preso na câmera da cabeça: em terceira pessoa ele flutuaria lá
            mc.Cam.cullingMask &= ~(1 << LayerHelmetVisor);
            foreach (var r in mc.original.GetComponentsInChildren<Renderer>(true))
            {
                // o boné, ainda na mão ao vestir, cuida da própria visibilidade (religá-lo no fim o mostraria fora de hora)
                if (r.enabled && r.GetComponentInParent<Items.MarioCapItem>() == null)
                {
                    r.enabled = false;
                    mc.hiddenHead.Add(r);
                }
            }
            if (player.visorCamera != null)
            {
                mc.visorWasEnabled = player.visorCamera.enabled;
                player.visorCamera.enabled = false;
            }
            if (StartOfRound.Instance != null)
            {
                mc.previousActive = StartOfRound.Instance.activeCamera;
            }
            Active = mc;
            return mc;
        }

        /// <summary>Atrás do Mario, na direção do olhar do jogador; encurta se tiver parede no caminho.</summary>
        public void Follow(Vector3 marioCenter)
        {
            if (original == null)
            {
                return;
            }
            // o jogo pode religar a câmera (troca de câmera, menus): esta é quem desenha
            if (original.enabled)
            {
                original.enabled = false;
            }
            if (player.visorCamera != null && player.visorCamera.enabled)
            {
                player.visorCamera.enabled = false;
            }
            Cam.targetTexture = original.targetTexture;
            Cam.fieldOfView = original.fieldOfView;
            var rot = original.transform.rotation;
            var target = marioCenter + Vector3.up * Height;
            var back = rot * Vector3.back;
            float dist = Distance;
            if (Physics.SphereCast(target, 0.2f, back, out var hit, Distance, StartOfRound.Instance.collidersAndRoomMaskAndDefault,
                    QueryTriggerInteraction.Ignore))
            {
                dist = Mathf.Max(0.3f, hit.distance - WallMargin);
            }
            transform.SetPositionAndRotation(target + back * dist, rot);
        }

        /// <summary>
        /// Câmera de ombro (o Leon): no ponto pivot + rotation * offset, olhando na direção de rotation;
        /// encurta se tiver parede entre o pivot e esse ponto.
        /// </summary>
        public void FollowShoulder(Vector3 pivot, Quaternion rotation, Vector3 offset)
        {
            if (original == null)
            {
                return;
            }
            if (original.enabled)
            {
                original.enabled = false;
            }
            if (player.visorCamera != null && player.visorCamera.enabled)
            {
                player.visorCamera.enabled = false;
            }
            Cam.targetTexture = original.targetTexture;
            Cam.fieldOfView = original.fieldOfView;
            var desired = pivot + rotation * offset;
            var dir = desired - pivot;
            float dist = dir.magnitude;
            if (dist > 0.001f && Physics.SphereCast(pivot, 0.15f, dir / dist, out var hit, dist, StartOfRound.Instance.collidersAndRoomMaskAndDefault,
                    QueryTriggerInteraction.Ignore))
            {
                desired = pivot + dir / dist * Mathf.Max(0.2f, hit.distance - WallMargin);
            }
            transform.SetPositionAndRotation(desired, rotation);
        }

        /// <summary>Para o scan: as posições dos ícones na tela são calculadas pela câmera do jogador.</summary>
        /// <returns>Se a câmera do jogador foi mesmo movida: só então ela tem de voltar.</returns>
        public static bool PushView(PlayerControllerB p, out Vector3 pos, out Quaternion rot)
        {
            // em coordenadas locais: ida e volta pelo mundo, todo quadro, somava o erro de arredondamento e a câmera ia descendo
            pos = p.gameplayCamera.transform.localPosition;
            rot = p.gameplayCamera.transform.localRotation;
            var mc = MarioPlayer.Local != null ? MarioPlayer.Local.Camera : Leon.LeonPlayer.Local != null ? Leon.LeonPlayer.Local.Camera : null;
            if (mc != null && mc.player == p)
            {
                p.gameplayCamera.transform.SetPositionAndRotation(mc.transform.position, mc.transform.rotation);
                return true;
            }
            return false;
        }

        public static void PopView(PlayerControllerB p, Vector3 pos, Quaternion rot)
        {
            p.gameplayCamera.transform.SetLocalPositionAndRotation(pos, rot);
        }

        public void Restore()
        {
            if (original != null)
            {
                original.enabled = true;
            }
            foreach (var r in hiddenHead)
            {
                if (r != null)
                {
                    r.enabled = true;
                }
            }
            hiddenHead.Clear();
            if (player != null && player.visorCamera != null && visorWasEnabled)
            {
                player.visorCamera.enabled = true;
            }
            if (StartOfRound.Instance != null && previousActive != null && StartOfRound.Instance.activeCamera == null)
            {
                StartOfRound.Instance.activeCamera = previousActive;
            }
            if (Active == this)
            {
                Active = null;
            }
            Destroy(gameObject);
        }

        private void OnDestroy()
        {
            if (Active == this)
            {
                Active = null;
            }
        }
    }

    /// <summary>
    /// O mato do Kidnapper Fox (e outros conjuntos do BatchAllMeshChildren) é desenhado só para a activeCamera, que é
    /// a câmera da cabeça, desligada em terceira pessoa: com o Mario/Leon ninguém via o mato. Desenha na nossa.
    /// </summary>
    [HarmonyPatch(typeof(BatchAllMeshChildren), "RenderBatches")]
    internal static class BatchRenderOnThirdPerson
    {
        private static bool Prefix(BatchAllMeshChildren __instance, bool renderOnHeadmountedCam)
        {
            var mc = MarioCamera.Active;
            if (renderOnHeadmountedCam || mc == null || mc.Cam == null || !mc.Cam.enabled || __instance.mesh == null)
            {
                return true;
            }
            foreach (var batch in __instance.Batches)
            {
                for (int i = 0; i < __instance.mesh.subMeshCount; i++)
                {
                    Graphics.DrawMeshInstanced(__instance.mesh, i, __instance.material, batch, null, ShadowCastingMode.On, true, 24, mc.Cam);
                }
            }
            return false;
        }
    }
}

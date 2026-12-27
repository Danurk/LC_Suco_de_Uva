using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace BowserMod.World
{
    /// <summary>
    /// Custo das câmeras de portal (sala amarela, buraco do Bongo, cano do Bowser): cada uma desenha a cena de novo.
    /// Resolução menor e os efeitos mais caros do HDRP desligados nela; tudo local (PCs mais fracos).
    /// </summary>
    internal static class PortalQuality
    {
        public static bool Enabled => ModConfig.PortalView.Value;

        public static float Range => Mathf.Max(5f, ModConfig.PortalViewRange.Value);

        public static void Size(int screenW, int screenH, out int w, out int h)
        {
            float k = Mathf.Clamp(ModConfig.PortalResolution.Value, 0.25f, 1f);
            w = Mathf.Max(64, Mathf.RoundToInt(screenW * k));
            h = Mathf.Max(64, Mathf.RoundToInt(screenH * k));
        }

        /// <summary>Depois do CopyTo da câmera do jogador: desliga o que pesa e quase não aparece num buraco.</summary>
        public static void Strip(HDAdditionalCameraData hd)
        {
            hd.customRenderingSettings = true;
            foreach (var field in new[]
                     {
                         FrameSettingsField.Volumetrics, FrameSettingsField.ReprojectionForVolumetrics, FrameSettingsField.SSAO,
                         FrameSettingsField.SSR, FrameSettingsField.ContactShadows, FrameSettingsField.ScreenSpaceShadows,
                         FrameSettingsField.SubsurfaceScattering, FrameSettingsField.Refraction, FrameSettingsField.Distortion,
                         FrameSettingsField.LowResTransparent, FrameSettingsField.TransparentsWriteMotionVector,
                     })
            {
                hd.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)field] = true;
                hd.renderingPathCustomFrameSettings.SetEnabled(field, false);
            }
        }
    }
}

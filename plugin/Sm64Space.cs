using UnityEngine;

namespace BowserMod
{
    /// <summary>
    /// Conversão entre as coordenadas do SM64 (unidades do jogo, frames a 30 fps, ângulos s16)
    /// e o mundo do Lethal Company. A lógica da luta roda em unidades do SM64, como no original.
    /// </summary>
    internal static class Sm64Space
    {
        /// <summary>Metros por unidade do SM64 dentro da arena (Bowser fica com ~5 m).</summary>
        public const float Scale = 0.011f;

        /// <summary>Os .glb foram exportados a 0,01 m por unidade.</summary>
        public const float ExportScale = 0.01f;

        public const float ModelScale = Scale / ExportScale;

        /// <summary>Escala do cano dentro da facility (menor que o da arena, para caber nas salas).</summary>
        public const float FacilityPipeScale = 0.0075f / ExportScale;

        public const float FrameRate = 30f;

        /// <summary>
        /// Centro da arena no mundo. Abaixo de y = -100 o jogo trata como "dentro" (áudio, câmera)
        /// e abaixo de -600 mata o jogador, então a arena fica entre os dois e longe da facility.
        /// </summary>
        public static readonly Vector3 ArenaOrigin = new Vector3(2500f, -350f, 2500f);

        /// <summary>Chão da luta atual (muda com a fase; ver StageInfo.FloorY).</summary>
        public static float ArenaFloorY = 307f;
        public const float ArenaRadius = 3072f;

        public static Vector3 ToWorld(Vector3 sm) => ArenaOrigin + new Vector3(-sm.x, sm.y, sm.z) * Scale;

        public static Vector3 ToSm64(Vector3 world)
        {
            var d = (world - ArenaOrigin) / Scale;
            return new Vector3(-d.x, d.y, d.z);
        }

        /// <summary>Velocidade em unidades/frame para metros/segundo.</summary>
        public static float SpeedToWorld(float unitsPerFrame) => unitsPerFrame * Scale * FrameRate;

        // Ângulos: s16 do SM64 (0x10000 = volta). Yaw 0 olha para +Z e sins(yaw) é o X.
        public static float AngleToRadians(int a) => (a & 0xFFFF) / 65536f * Mathf.PI * 2f;

        public static float Sins(int a) => Mathf.Sin(AngleToRadians(a));

        public static float Coss(int a) => Mathf.Cos(AngleToRadians(a));

        public static int Atan2s(float z, float x)
        {
            // atan2s(y, x) do SM64 é atan2(x, y) em convenção matemática
            return (int)(Mathf.Atan2(x, z) / (Mathf.PI * 2f) * 65536f) & 0xFFFF;
        }

        public static int AbsAngleDiff(int a, int b)
        {
            int d = (short)(a - b);
            return d < 0 ? -d : d;
        }

        /// <summary>Yaw do SM64 -> rotação do Unity (o espelho em X inverte o sentido).</summary>
        public static Quaternion YawToWorld(int yaw) => Quaternion.Euler(0f, -(yaw & 0xFFFF) / 65536f * 360f, 0f);

        public static int WorldYawToSm64(float unityYawDegrees) => (int)(-unityYawDegrees / 360f * 65536f) & 0xFFFF;

        public static bool IsInArena(Vector3 world)
        {
            var sm = ToSm64(world);
            return sm.x * sm.x + sm.z * sm.z < 9000f * 9000f && sm.y > -3000f && sm.y < 6000f;
        }
    }
}

namespace BowserMod
{
    internal static class SurfaceTags
    {
        private static string stone;

        /// <summary>Tag de chão de pedra que o jogo conhece (sons de passo); só usa tags que existem.</summary>
        public static string Stone()
        {
            if (stone != null)
            {
                return stone;
            }
            var surfaces = StartOfRound.Instance != null ? StartOfRound.Instance.footstepSurfaces : null;
            if (surfaces != null)
            {
                foreach (var preferred in new[] { "Concrete", "Rock", "Tiles", "Gravel" })
                {
                    foreach (var s in surfaces)
                    {
                        if (s != null && s.surfaceTag == preferred)
                        {
                            return stone = preferred;
                        }
                    }
                }
                if (surfaces.Length > 0 && surfaces[0] != null)
                {
                    return stone = surfaces[0].surfaceTag;
                }
            }
            return "Untagged";
        }
    }
}

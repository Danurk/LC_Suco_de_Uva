using System;
using System.IO;
using System.Runtime.InteropServices;

namespace BowserMod.Mario
{
    /// <summary>
    /// Interface com o libsm64 (https://github.com/libsm64/libsm64): o código do Mario do SM64
    /// como biblioteca. A sm64.dll é compilada por tools/mario/build_libsm64.sh; texturas,
    /// animações e sons saem da ROM US do jogador, carregada em tempo de execução.
    /// Coordenadas e ângulos aqui são os do SM64.
    /// </summary>
    internal static class LibSm64
    {
        private const string Dll = "sm64";

        public const int TextureWidth = 64 * 11;
        public const int TextureHeight = 64;
        public const int GeoMaxTriangles = 1024;

        [StructLayout(LayoutKind.Sequential)]
        public struct Surface
        {
            public short type;
            public short force;
            public ushort terrain;
            public int v0x, v0y, v0z;
            public int v1x, v1y, v1z;
            public int v2x, v2y, v2z;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MarioInputs
        {
            public float camLookX, camLookZ;
            public float stickX, stickY;
            public byte buttonA, buttonB, buttonZ;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct ObjectTransform
        {
            public float posX, posY, posZ;
            public float rotX, rotY, rotZ;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct SurfaceObject
        {
            public ObjectTransform transform;
            public uint surfaceCount;
            public IntPtr surfaces;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MarioState
        {
            public float posX, posY, posZ;
            public float velX, velY, velZ;
            public float faceAngle;
            public float forwardVelocity;
            public short health;
            public uint action;
            public int animID;
            public short animFrame;
            public uint flags;
            public uint particleFlags;
            public short invincTimer;
        }

        /// <summary>Do patch do BowserMod: a pose que o modelo precisa para ser desenhado (bonecos na rede).</summary>
        [StructLayout(LayoutKind.Sequential)]
        public struct MarioPose : Unity.Netcode.INetworkSerializeByMemcpy
        {
            public float posX, posY, posZ;
            public float scaleX, scaleY, scaleZ;
            public short angleX, angleY, angleZ;
            public short animID;
            public short animFrame;
            public short modelState;
            public short torsoX, torsoY, torsoZ;
            public short headX, headY, headZ;
            public sbyte capState;
            public sbyte eyeState;
            public sbyte handState;
            public sbyte wingFlutter;
            public byte punchState;
            public sbyte grabPos;
            public short animYTrans;
            public uint action;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct GeometryBuffers
        {
            public IntPtr position;
            public IntPtr normal;
            public IntPtr color;
            public IntPtr uv;
            public ushort numTrianglesUsed;
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate void DebugPrint([MarshalAs(UnmanagedType.LPStr)] string text);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate void PlaySound(uint soundBits, IntPtr pos);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void sm64_register_debug_print_function(DebugPrint fn);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void sm64_register_play_sound_function(PlaySound fn);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void sm64_global_init(byte[] rom, byte[] outTexture);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void sm64_global_terminate();

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void sm64_audio_init(byte[] rom);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern uint sm64_audio_tick(uint numQueuedSamples, uint numDesiredSamples, short[] audioBuffer);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void sm64_static_surfaces_load(Surface[] surfaces, uint numSurfaces);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern int sm64_mario_create(float x, float y, float z);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void sm64_mario_tick(int marioId, ref MarioInputs inputs, ref MarioState outState, ref GeometryBuffers outBuffers);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void sm64_mario_delete(int marioId);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void sm64_set_mario_action(int marioId, uint action);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void sm64_set_mario_animation(int marioId, int animID);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void sm64_set_mario_anim_frame(int marioId, short animFrame);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void sm64_set_mario_state(int marioId, uint flags);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void sm64_set_mario_position(int marioId, float x, float y, float z);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void sm64_set_mario_angle(int marioId, float x, float y, float z);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void sm64_set_mario_faceangle(int marioId, float y);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void sm64_set_mario_velocity(int marioId, float x, float y, float z);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void sm64_set_mario_forward_velocity(int marioId, float vel);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void sm64_set_mario_invincibility(int marioId, short timer);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void sm64_set_mario_water_level(int marioId, int level);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void sm64_set_mario_health(int marioId, ushort health);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void sm64_mario_take_damage(int marioId, uint damage, uint subtype, float x, float y, float z);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void sm64_mario_heal(int marioId, byte healCounter);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern uint sm64_surface_object_create(ref SurfaceObject surfaceObject);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void sm64_surface_object_move(uint objectId, ref ObjectTransform transform);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void sm64_surface_object_delete(uint objectId);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern float sm64_surface_find_floor_height(float x, float y, float z);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void sm64_play_sound_global(int soundBits);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void sm64_set_sound_volume(float vol);

        /// <summary>Do patch do BowserMod (tools/mario/libsm64-leniency.patch): janelas de tempo mais tolerantes.</summary>
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void sm64_set_leniency(int wallKickFrames, int wallKickTimer, float doubleJumpScale, float tripleJumpSpeed);

        /// <summary>
        /// Do patch do BowserMod: paredes de um lado só, espaço menor para passar rastejando e ficar de pé no
        /// fundo de um "V" de rampas.
        /// </summary>
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void sm64_set_lc_collision(int oneSidedWalls, float crawlClearance, int creaseStand);

        /// <summary>
        /// Do patch do BowserMod (BLJ facilitado): no pulo longo para trás com Z, chão que sobe no sentido do
        /// movimento até stepUp unidades abaixo do Mario conta como aterrissagem. 0 = só o código original.
        /// </summary>
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void sm64_set_lc_blj(float stepUp);

        /// <summary>Do patch do BowserMod: o Mario agarra o Bowser pela cauda (ACT_PICKING_UP_BOWSER), olhando para faceYaw (radianos).</summary>
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void sm64_mario_bowser_grab(int marioId, float faceYaw);

        /// <summary>Antes do tick: velocidade do giro segurando o Bowser (ângulo do SM64 por frame, ±0x1000).</summary>
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void sm64_mario_bowser_spin(int marioId, int angleVel);

        /// <summary>
        /// Depois do tick: 1 = segurando (pos = HOLP, a origem do Bowser nas mãos). Quando acaba, release
        /// 2 = arremessou (B) ou 1 = largou (parado 120 frames, golpe...) e pos = onde soltou.
        /// </summary>
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern int sm64_mario_bowser_state(int marioId, [Out] float[] pos, out int release);

        /// <summary>Do patch do BowserMod: Mario que só é desenhado (outro jogador), sem precisar de chão.</summary>
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern int sm64_mario_create_puppet();

        /// <summary>
        /// Do patch do BowserMod: ataque do Mario num "objeto" em (x, y, z) pela regra do SM64; devolve o tipo
        /// (bits INT_* do interaction.c, 0 = não foi ataque) e já aplica o quique/recuo.
        /// </summary>
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern uint sm64_mario_attack_kind(int marioId, float x, float y, float z, float hitboxHeight);

        /// <summary>
        /// Do patch do BowserMod: Mario numa escada do Lethal (ação ACT_LC_LADDER), chamado a cada tick com
        /// a posição dos pés, a direção e a velocidade de subida (unidades por frame, + sobe). top = 1 sobe
        /// na borda com a animação do SM64: o progresso (0-1) volta em forwardVelocity e a ação termina em ACT_IDLE.
        /// </summary>
        /// <summary>
        /// Do patch do BowserMod: item do Lethal nas mãos do Mario (ações de segurar do SM64, com a animação
        /// de levantar). held = 0 tira sem contar como largado; npc = 1 (pinguim): B põe no chão em vez de arremessar.
        /// </summary>
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void sm64_mario_set_held(int marioId, int held, int npc);

        /// <summary>
        /// 1 = segurando (pos = HOLP, o ponto do objeto nas mãos, em unidades do SM64). 0 = não; se acabou de
        /// largar (release 1: Z, golpe...) ou arremessar (2: B), pos = onde o SM64 soltou o objeto.
        /// </summary>
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern int sm64_mario_held_state(int marioId, [Out] float[] pos, out int release);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void sm64_mario_ladder(int marioId, float x, float y, float z, float faceYaw, float climbSpeed, int top);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void sm64_mario_get_pose(int marioId, out MarioPose pose);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern void sm64_mario_puppet_render(int marioId, ref MarioPose pose, ref GeometryBuffers outBuffers);

        [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr LoadLibrary(string path);

        /// <summary>
        /// Carrega a sm64.dll pelo caminho completo antes da primeira chamada, para os DllImport
        /// por nome acharem o módulo já carregado (a pasta do plugin não está no caminho de busca).
        /// </summary>
        public static bool Preload(string dllPath, out string error)
        {
            error = null;
            if (!File.Exists(dllPath))
            {
                error = "not found: " + dllPath;
                return false;
            }
            if (LoadLibrary(dllPath) == IntPtr.Zero)
            {
                error = "LoadLibrary failed with error " + Marshal.GetLastWin32Error();
                return false;
            }
            return true;
        }
    }
}

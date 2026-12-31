using System;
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

        public static void sm64_register_debug_print_function(DebugPrint fn) => native.sm64_register_debug_print_function(fn);

        public static void sm64_register_play_sound_function(PlaySound fn) => native.sm64_register_play_sound_function(fn);

        public static void sm64_global_init(byte[] rom, byte[] outTexture) => native.sm64_global_init(rom, outTexture);

        public static void sm64_global_terminate() => native.sm64_global_terminate();

        public static void sm64_audio_init(byte[] rom) => native.sm64_audio_init(rom);

        public static uint sm64_audio_tick(uint numQueuedSamples, uint numDesiredSamples, short[] audioBuffer) => native.sm64_audio_tick(numQueuedSamples, numDesiredSamples, audioBuffer);

        public static void sm64_static_surfaces_load(Surface[] surfaces, uint numSurfaces) => native.sm64_static_surfaces_load(surfaces, numSurfaces);

        public static int sm64_mario_create(float x, float y, float z) => native.sm64_mario_create(x, y, z);

        public static void sm64_mario_tick(int marioId, ref MarioInputs inputs, ref MarioState outState, ref GeometryBuffers outBuffers) => native.sm64_mario_tick(marioId, ref inputs, ref outState, ref outBuffers);

        public static void sm64_mario_delete(int marioId) => native.sm64_mario_delete(marioId);

        public static void sm64_set_mario_action(int marioId, uint action) => native.sm64_set_mario_action(marioId, action);

        public static void sm64_set_mario_animation(int marioId, int animID) => native.sm64_set_mario_animation(marioId, animID);

        public static void sm64_set_mario_anim_frame(int marioId, short animFrame) => native.sm64_set_mario_anim_frame(marioId, animFrame);

        public static void sm64_set_mario_state(int marioId, uint flags) => native.sm64_set_mario_state(marioId, flags);

        public static void sm64_set_mario_position(int marioId, float x, float y, float z) => native.sm64_set_mario_position(marioId, x, y, z);

        public static void sm64_set_mario_angle(int marioId, float x, float y, float z) => native.sm64_set_mario_angle(marioId, x, y, z);

        public static void sm64_set_mario_faceangle(int marioId, float y) => native.sm64_set_mario_faceangle(marioId, y);

        public static void sm64_set_mario_velocity(int marioId, float x, float y, float z) => native.sm64_set_mario_velocity(marioId, x, y, z);

        public static void sm64_set_mario_forward_velocity(int marioId, float vel) => native.sm64_set_mario_forward_velocity(marioId, vel);

        public static void sm64_set_mario_invincibility(int marioId, short timer) => native.sm64_set_mario_invincibility(marioId, timer);

        public static void sm64_set_mario_water_level(int marioId, int level) => native.sm64_set_mario_water_level(marioId, level);

        public static void sm64_set_mario_health(int marioId, ushort health) => native.sm64_set_mario_health(marioId, health);

        public static void sm64_mario_take_damage(int marioId, uint damage, uint subtype, float x, float y, float z) => native.sm64_mario_take_damage(marioId, damage, subtype, x, y, z);

        public static void sm64_mario_heal(int marioId, byte healCounter) => native.sm64_mario_heal(marioId, healCounter);

        public static uint sm64_surface_object_create(ref SurfaceObject surfaceObject) => native.sm64_surface_object_create(ref surfaceObject);

        public static void sm64_surface_object_move(uint objectId, ref ObjectTransform transform) => native.sm64_surface_object_move(objectId, ref transform);

        public static void sm64_surface_object_delete(uint objectId) => native.sm64_surface_object_delete(objectId);

        public static float sm64_surface_find_floor_height(float x, float y, float z) => native.sm64_surface_find_floor_height(x, y, z);

        public static void sm64_play_sound_global(int soundBits) => native.sm64_play_sound_global(soundBits);

        public static void sm64_set_sound_volume(float vol) => native.sm64_set_sound_volume(vol);

        /// <summary>Do patch do BowserMod (tools/mario/libsm64-leniency.patch): janelas de tempo mais tolerantes.</summary>
        public static void sm64_set_leniency(int wallKickFrames, int wallKickTimer, float doubleJumpScale, float tripleJumpSpeed) => native.sm64_set_leniency(wallKickFrames, wallKickTimer, doubleJumpScale, tripleJumpSpeed);

        /// <summary>
        /// Do patch do BowserMod: paredes de um lado só, espaço menor para passar rastejando e ficar de pé no
        /// fundo de um "V" de rampas.
        /// </summary>
        public static void sm64_set_lc_collision(int oneSidedWalls, float crawlClearance, int creaseStand) => native.sm64_set_lc_collision(oneSidedWalls, crawlClearance, creaseStand);

        /// <summary>
        /// Do patch do BowserMod (BLJ facilitado): no pulo longo para trás com Z, chão que sobe no sentido do
        /// movimento até stepUp unidades abaixo do Mario conta como aterrissagem. 0 = só o código original.
        /// </summary>
        public static void sm64_set_lc_blj(float stepUp) => native.sm64_set_lc_blj(stepUp);

        /// <summary>Do patch do BowserMod: o Mario agarra o Bowser pela cauda (ACT_PICKING_UP_BOWSER), olhando para faceYaw (radianos).</summary>
        public static void sm64_mario_bowser_grab(int marioId, float faceYaw) => native.sm64_mario_bowser_grab(marioId, faceYaw);

        /// <summary>Antes do tick: velocidade do giro segurando o Bowser (ângulo do SM64 por frame, ±0x1000).</summary>
        public static void sm64_mario_bowser_spin(int marioId, int angleVel) => native.sm64_mario_bowser_spin(marioId, angleVel);

        /// <summary>
        /// Depois do tick: 1 = segurando (pos = HOLP, a origem do Bowser nas mãos). Quando acaba, release
        /// 2 = arremessou (B) ou 1 = largou (parado 120 frames, golpe...) e pos = onde soltou.
        /// </summary>
        public static int sm64_mario_bowser_state(int marioId, float[] pos, out int release) => native.sm64_mario_bowser_state(marioId, pos, out release);

        /// <summary>Do patch do BowserMod: Mario que só é desenhado (outro jogador), sem precisar de chão.</summary>
        public static int sm64_mario_create_puppet() => native.sm64_mario_create_puppet();

        /// <summary>
        /// Do patch do BowserMod: ataque do Mario num "objeto" em (x, y, z) pela regra do SM64; devolve o tipo
        /// (bits INT_* do interaction.c, 0 = não foi ataque) e já aplica o quique/recuo.
        /// </summary>
        public static uint sm64_mario_attack_kind(int marioId, float x, float y, float z, float hitboxHeight) => native.sm64_mario_attack_kind(marioId, x, y, z, hitboxHeight);

        /// <summary>
        /// Do patch do BowserMod: Mario numa escada do Lethal (ação ACT_LC_LADDER), chamado a cada tick com
        /// a posição dos pés, a direção e a velocidade de subida (unidades por frame, + sobe). top = 1 sobe
        /// na borda com a animação do SM64: o progresso (0-1) volta em forwardVelocity e a ação termina em ACT_IDLE.
        /// </summary>
        /// <summary>
        /// Do patch do BowserMod: item do Lethal nas mãos do Mario (ações de segurar do SM64, com a animação
        /// de levantar). held = 0 tira sem contar como largado; npc = 1 (pinguim): B põe no chão em vez de arremessar.
        /// </summary>
        public static void sm64_mario_set_held(int marioId, int held, int npc) => native.sm64_mario_set_held(marioId, held, npc);

        /// <summary>
        /// 1 = segurando (pos = HOLP, o ponto do objeto nas mãos, em unidades do SM64). 0 = não; se acabou de
        /// largar (release 1: Z, golpe...) ou arremessar (2: B), pos = onde o SM64 soltou o objeto.
        /// </summary>
        public static int sm64_mario_held_state(int marioId, float[] pos, out int release) => native.sm64_mario_held_state(marioId, pos, out release);

        public static void sm64_mario_ladder(int marioId, float x, float y, float z, float faceYaw, float climbSpeed, int top) => native.sm64_mario_ladder(marioId, x, y, z, faceYaw, climbSpeed, top);

        public static void sm64_mario_get_pose(int marioId, out MarioPose pose) => native.sm64_mario_get_pose(marioId, out pose);

        public static void sm64_mario_puppet_render(int marioId, ref MarioPose pose, ref GeometryBuffers outBuffers) => native.sm64_mario_puppet_render(marioId, ref pose, ref outBuffers);

        /// <summary>The functions themselves: SucoDeUva.Mario.dll (folder mario-native) brings them. It comes with the package Transformations, together with sm64.dll; the base has no native code.</summary>
        internal abstract class Api
        {
            public abstract void sm64_register_debug_print_function(DebugPrint fn);
            public abstract void sm64_register_play_sound_function(PlaySound fn);
            public abstract void sm64_global_init(byte[] rom, byte[] outTexture);
            public abstract void sm64_global_terminate();
            public abstract void sm64_audio_init(byte[] rom);
            public abstract uint sm64_audio_tick(uint numQueuedSamples, uint numDesiredSamples, short[] audioBuffer);
            public abstract void sm64_static_surfaces_load(Surface[] surfaces, uint numSurfaces);
            public abstract int sm64_mario_create(float x, float y, float z);
            public abstract void sm64_mario_tick(int marioId, ref MarioInputs inputs, ref MarioState outState, ref GeometryBuffers outBuffers);
            public abstract void sm64_mario_delete(int marioId);
            public abstract void sm64_set_mario_action(int marioId, uint action);
            public abstract void sm64_set_mario_animation(int marioId, int animID);
            public abstract void sm64_set_mario_anim_frame(int marioId, short animFrame);
            public abstract void sm64_set_mario_state(int marioId, uint flags);
            public abstract void sm64_set_mario_position(int marioId, float x, float y, float z);
            public abstract void sm64_set_mario_angle(int marioId, float x, float y, float z);
            public abstract void sm64_set_mario_faceangle(int marioId, float y);
            public abstract void sm64_set_mario_velocity(int marioId, float x, float y, float z);
            public abstract void sm64_set_mario_forward_velocity(int marioId, float vel);
            public abstract void sm64_set_mario_invincibility(int marioId, short timer);
            public abstract void sm64_set_mario_water_level(int marioId, int level);
            public abstract void sm64_set_mario_health(int marioId, ushort health);
            public abstract void sm64_mario_take_damage(int marioId, uint damage, uint subtype, float x, float y, float z);
            public abstract void sm64_mario_heal(int marioId, byte healCounter);
            public abstract uint sm64_surface_object_create(ref SurfaceObject surfaceObject);
            public abstract void sm64_surface_object_move(uint objectId, ref ObjectTransform transform);
            public abstract void sm64_surface_object_delete(uint objectId);
            public abstract float sm64_surface_find_floor_height(float x, float y, float z);
            public abstract void sm64_play_sound_global(int soundBits);
            public abstract void sm64_set_sound_volume(float vol);
            public abstract void sm64_set_leniency(int wallKickFrames, int wallKickTimer, float doubleJumpScale, float tripleJumpSpeed);
            public abstract void sm64_set_lc_collision(int oneSidedWalls, float crawlClearance, int creaseStand);
            public abstract void sm64_set_lc_blj(float stepUp);
            public abstract void sm64_mario_bowser_grab(int marioId, float faceYaw);
            public abstract void sm64_mario_bowser_spin(int marioId, int angleVel);
            public abstract int sm64_mario_bowser_state(int marioId, float[] pos, out int release);
            public abstract int sm64_mario_create_puppet();
            public abstract uint sm64_mario_attack_kind(int marioId, float x, float y, float z, float hitboxHeight);
            public abstract void sm64_mario_set_held(int marioId, int held, int npc);
            public abstract int sm64_mario_held_state(int marioId, float[] pos, out int release);
            public abstract void sm64_mario_ladder(int marioId, float x, float y, float z, float faceYaw, float climbSpeed, int top);
            public abstract void sm64_mario_get_pose(int marioId, out MarioPose pose);
            public abstract void sm64_mario_puppet_render(int marioId, ref MarioPose pose, ref GeometryBuffers outBuffers);
        }

        private static Api native;

        public static bool Present => native != null;

        public static void Use(Api api) => native = api;
    }
}

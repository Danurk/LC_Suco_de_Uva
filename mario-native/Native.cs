using System.Runtime.InteropServices;
using BepInEx;
using BowserMod.Mario;
using static BowserMod.Mario.LibSm64;

namespace SucoDeUva.Mario
{
    /// <summary>
    /// The link between the mod and sm64.dll (libsm64 with our changes), kept apart so that only the package with Mario in it has native code.
    /// sm64.dll lies in the same folder as this one, where the runtime looks for it by itself.
    /// </summary>
    [BepInPlugin("sucolabs.sucodeuva.mario", "Suco de Uva: Mario", "1.0.1")]
    [BepInDependency(BowserMod.Plugin.Guid)]
    public sealed class MarioPlugin : BaseUnityPlugin
    {
        private void Awake() => Use(new Native());
    }

    internal sealed class Native : Api
    {
        private const string Dll = "sm64";

        [DllImport(Dll, EntryPoint = "sm64_register_debug_print_function", CallingConvention = CallingConvention.Cdecl)]
        private static extern void _sm64_register_debug_print_function(DebugPrint fn);

        public override void sm64_register_debug_print_function(DebugPrint fn) => _sm64_register_debug_print_function(fn);

        [DllImport(Dll, EntryPoint = "sm64_register_play_sound_function", CallingConvention = CallingConvention.Cdecl)]
        private static extern void _sm64_register_play_sound_function(PlaySound fn);

        public override void sm64_register_play_sound_function(PlaySound fn) => _sm64_register_play_sound_function(fn);

        [DllImport(Dll, EntryPoint = "sm64_global_init", CallingConvention = CallingConvention.Cdecl)]
        private static extern void _sm64_global_init(byte[] rom, byte[] outTexture);

        public override void sm64_global_init(byte[] rom, byte[] outTexture) => _sm64_global_init(rom, outTexture);

        [DllImport(Dll, EntryPoint = "sm64_global_terminate", CallingConvention = CallingConvention.Cdecl)]
        private static extern void _sm64_global_terminate();

        public override void sm64_global_terminate() => _sm64_global_terminate();

        [DllImport(Dll, EntryPoint = "sm64_audio_init", CallingConvention = CallingConvention.Cdecl)]
        private static extern void _sm64_audio_init(byte[] rom);

        public override void sm64_audio_init(byte[] rom) => _sm64_audio_init(rom);

        [DllImport(Dll, EntryPoint = "sm64_audio_tick", CallingConvention = CallingConvention.Cdecl)]
        private static extern uint _sm64_audio_tick(uint numQueuedSamples, uint numDesiredSamples, short[] audioBuffer);

        public override uint sm64_audio_tick(uint numQueuedSamples, uint numDesiredSamples, short[] audioBuffer) => _sm64_audio_tick(numQueuedSamples, numDesiredSamples, audioBuffer);

        [DllImport(Dll, EntryPoint = "sm64_static_surfaces_load", CallingConvention = CallingConvention.Cdecl)]
        private static extern void _sm64_static_surfaces_load(Surface[] surfaces, uint numSurfaces);

        public override void sm64_static_surfaces_load(Surface[] surfaces, uint numSurfaces) => _sm64_static_surfaces_load(surfaces, numSurfaces);

        [DllImport(Dll, EntryPoint = "sm64_mario_create", CallingConvention = CallingConvention.Cdecl)]
        private static extern int _sm64_mario_create(float x, float y, float z);

        public override int sm64_mario_create(float x, float y, float z) => _sm64_mario_create(x, y, z);

        [DllImport(Dll, EntryPoint = "sm64_mario_tick", CallingConvention = CallingConvention.Cdecl)]
        private static extern void _sm64_mario_tick(int marioId, ref MarioInputs inputs, ref MarioState outState, ref GeometryBuffers outBuffers);

        public override void sm64_mario_tick(int marioId, ref MarioInputs inputs, ref MarioState outState, ref GeometryBuffers outBuffers) => _sm64_mario_tick(marioId, ref inputs, ref outState, ref outBuffers);

        [DllImport(Dll, EntryPoint = "sm64_mario_delete", CallingConvention = CallingConvention.Cdecl)]
        private static extern void _sm64_mario_delete(int marioId);

        public override void sm64_mario_delete(int marioId) => _sm64_mario_delete(marioId);

        [DllImport(Dll, EntryPoint = "sm64_set_mario_action", CallingConvention = CallingConvention.Cdecl)]
        private static extern void _sm64_set_mario_action(int marioId, uint action);

        public override void sm64_set_mario_action(int marioId, uint action) => _sm64_set_mario_action(marioId, action);

        [DllImport(Dll, EntryPoint = "sm64_set_mario_animation", CallingConvention = CallingConvention.Cdecl)]
        private static extern void _sm64_set_mario_animation(int marioId, int animID);

        public override void sm64_set_mario_animation(int marioId, int animID) => _sm64_set_mario_animation(marioId, animID);

        [DllImport(Dll, EntryPoint = "sm64_set_mario_anim_frame", CallingConvention = CallingConvention.Cdecl)]
        private static extern void _sm64_set_mario_anim_frame(int marioId, short animFrame);

        public override void sm64_set_mario_anim_frame(int marioId, short animFrame) => _sm64_set_mario_anim_frame(marioId, animFrame);

        [DllImport(Dll, EntryPoint = "sm64_set_mario_state", CallingConvention = CallingConvention.Cdecl)]
        private static extern void _sm64_set_mario_state(int marioId, uint flags);

        public override void sm64_set_mario_state(int marioId, uint flags) => _sm64_set_mario_state(marioId, flags);

        [DllImport(Dll, EntryPoint = "sm64_set_mario_position", CallingConvention = CallingConvention.Cdecl)]
        private static extern void _sm64_set_mario_position(int marioId, float x, float y, float z);

        public override void sm64_set_mario_position(int marioId, float x, float y, float z) => _sm64_set_mario_position(marioId, x, y, z);

        [DllImport(Dll, EntryPoint = "sm64_set_mario_angle", CallingConvention = CallingConvention.Cdecl)]
        private static extern void _sm64_set_mario_angle(int marioId, float x, float y, float z);

        public override void sm64_set_mario_angle(int marioId, float x, float y, float z) => _sm64_set_mario_angle(marioId, x, y, z);

        [DllImport(Dll, EntryPoint = "sm64_set_mario_faceangle", CallingConvention = CallingConvention.Cdecl)]
        private static extern void _sm64_set_mario_faceangle(int marioId, float y);

        public override void sm64_set_mario_faceangle(int marioId, float y) => _sm64_set_mario_faceangle(marioId, y);

        [DllImport(Dll, EntryPoint = "sm64_set_mario_velocity", CallingConvention = CallingConvention.Cdecl)]
        private static extern void _sm64_set_mario_velocity(int marioId, float x, float y, float z);

        public override void sm64_set_mario_velocity(int marioId, float x, float y, float z) => _sm64_set_mario_velocity(marioId, x, y, z);

        [DllImport(Dll, EntryPoint = "sm64_set_mario_forward_velocity", CallingConvention = CallingConvention.Cdecl)]
        private static extern void _sm64_set_mario_forward_velocity(int marioId, float vel);

        public override void sm64_set_mario_forward_velocity(int marioId, float vel) => _sm64_set_mario_forward_velocity(marioId, vel);

        [DllImport(Dll, EntryPoint = "sm64_set_mario_invincibility", CallingConvention = CallingConvention.Cdecl)]
        private static extern void _sm64_set_mario_invincibility(int marioId, short timer);

        public override void sm64_set_mario_invincibility(int marioId, short timer) => _sm64_set_mario_invincibility(marioId, timer);

        [DllImport(Dll, EntryPoint = "sm64_set_mario_water_level", CallingConvention = CallingConvention.Cdecl)]
        private static extern void _sm64_set_mario_water_level(int marioId, int level);

        public override void sm64_set_mario_water_level(int marioId, int level) => _sm64_set_mario_water_level(marioId, level);

        [DllImport(Dll, EntryPoint = "sm64_set_mario_health", CallingConvention = CallingConvention.Cdecl)]
        private static extern void _sm64_set_mario_health(int marioId, ushort health);

        public override void sm64_set_mario_health(int marioId, ushort health) => _sm64_set_mario_health(marioId, health);

        [DllImport(Dll, EntryPoint = "sm64_mario_take_damage", CallingConvention = CallingConvention.Cdecl)]
        private static extern void _sm64_mario_take_damage(int marioId, uint damage, uint subtype, float x, float y, float z);

        public override void sm64_mario_take_damage(int marioId, uint damage, uint subtype, float x, float y, float z) => _sm64_mario_take_damage(marioId, damage, subtype, x, y, z);

        [DllImport(Dll, EntryPoint = "sm64_mario_heal", CallingConvention = CallingConvention.Cdecl)]
        private static extern void _sm64_mario_heal(int marioId, byte healCounter);

        public override void sm64_mario_heal(int marioId, byte healCounter) => _sm64_mario_heal(marioId, healCounter);

        [DllImport(Dll, EntryPoint = "sm64_surface_object_create", CallingConvention = CallingConvention.Cdecl)]
        private static extern uint _sm64_surface_object_create(ref SurfaceObject surfaceObject);

        public override uint sm64_surface_object_create(ref SurfaceObject surfaceObject) => _sm64_surface_object_create(ref surfaceObject);

        [DllImport(Dll, EntryPoint = "sm64_surface_object_move", CallingConvention = CallingConvention.Cdecl)]
        private static extern void _sm64_surface_object_move(uint objectId, ref ObjectTransform transform);

        public override void sm64_surface_object_move(uint objectId, ref ObjectTransform transform) => _sm64_surface_object_move(objectId, ref transform);

        [DllImport(Dll, EntryPoint = "sm64_surface_object_delete", CallingConvention = CallingConvention.Cdecl)]
        private static extern void _sm64_surface_object_delete(uint objectId);

        public override void sm64_surface_object_delete(uint objectId) => _sm64_surface_object_delete(objectId);

        [DllImport(Dll, EntryPoint = "sm64_surface_find_floor_height", CallingConvention = CallingConvention.Cdecl)]
        private static extern float _sm64_surface_find_floor_height(float x, float y, float z);

        public override float sm64_surface_find_floor_height(float x, float y, float z) => _sm64_surface_find_floor_height(x, y, z);

        [DllImport(Dll, EntryPoint = "sm64_play_sound_global", CallingConvention = CallingConvention.Cdecl)]
        private static extern void _sm64_play_sound_global(int soundBits);

        public override void sm64_play_sound_global(int soundBits) => _sm64_play_sound_global(soundBits);

        [DllImport(Dll, EntryPoint = "sm64_set_sound_volume", CallingConvention = CallingConvention.Cdecl)]
        private static extern void _sm64_set_sound_volume(float vol);

        public override void sm64_set_sound_volume(float vol) => _sm64_set_sound_volume(vol);

        [DllImport(Dll, EntryPoint = "sm64_set_leniency", CallingConvention = CallingConvention.Cdecl)]
        private static extern void _sm64_set_leniency(int wallKickFrames, int wallKickTimer, float doubleJumpScale, float tripleJumpSpeed);

        public override void sm64_set_leniency(int wallKickFrames, int wallKickTimer, float doubleJumpScale, float tripleJumpSpeed) => _sm64_set_leniency(wallKickFrames, wallKickTimer, doubleJumpScale, tripleJumpSpeed);

        [DllImport(Dll, EntryPoint = "sm64_set_lc_collision", CallingConvention = CallingConvention.Cdecl)]
        private static extern void _sm64_set_lc_collision(int oneSidedWalls, float crawlClearance, int creaseStand);

        public override void sm64_set_lc_collision(int oneSidedWalls, float crawlClearance, int creaseStand) => _sm64_set_lc_collision(oneSidedWalls, crawlClearance, creaseStand);

        [DllImport(Dll, EntryPoint = "sm64_set_lc_blj", CallingConvention = CallingConvention.Cdecl)]
        private static extern void _sm64_set_lc_blj(float stepUp);

        public override void sm64_set_lc_blj(float stepUp) => _sm64_set_lc_blj(stepUp);

        [DllImport(Dll, EntryPoint = "sm64_mario_bowser_grab", CallingConvention = CallingConvention.Cdecl)]
        private static extern void _sm64_mario_bowser_grab(int marioId, float faceYaw);

        public override void sm64_mario_bowser_grab(int marioId, float faceYaw) => _sm64_mario_bowser_grab(marioId, faceYaw);

        [DllImport(Dll, EntryPoint = "sm64_mario_bowser_spin", CallingConvention = CallingConvention.Cdecl)]
        private static extern void _sm64_mario_bowser_spin(int marioId, int angleVel);

        public override void sm64_mario_bowser_spin(int marioId, int angleVel) => _sm64_mario_bowser_spin(marioId, angleVel);

        [DllImport(Dll, EntryPoint = "sm64_mario_bowser_state", CallingConvention = CallingConvention.Cdecl)]
        private static extern int _sm64_mario_bowser_state(int marioId, [Out] float[] pos, out int release);

        public override int sm64_mario_bowser_state(int marioId, float[] pos, out int release) => _sm64_mario_bowser_state(marioId, pos, out release);

        [DllImport(Dll, EntryPoint = "sm64_mario_create_puppet", CallingConvention = CallingConvention.Cdecl)]
        private static extern int _sm64_mario_create_puppet();

        public override int sm64_mario_create_puppet() => _sm64_mario_create_puppet();

        [DllImport(Dll, EntryPoint = "sm64_mario_attack_kind", CallingConvention = CallingConvention.Cdecl)]
        private static extern uint _sm64_mario_attack_kind(int marioId, float x, float y, float z, float hitboxHeight);

        public override uint sm64_mario_attack_kind(int marioId, float x, float y, float z, float hitboxHeight) => _sm64_mario_attack_kind(marioId, x, y, z, hitboxHeight);

        [DllImport(Dll, EntryPoint = "sm64_mario_set_held", CallingConvention = CallingConvention.Cdecl)]
        private static extern void _sm64_mario_set_held(int marioId, int held, int npc);

        public override void sm64_mario_set_held(int marioId, int held, int npc) => _sm64_mario_set_held(marioId, held, npc);

        [DllImport(Dll, EntryPoint = "sm64_mario_held_state", CallingConvention = CallingConvention.Cdecl)]
        private static extern int _sm64_mario_held_state(int marioId, [Out] float[] pos, out int release);

        public override int sm64_mario_held_state(int marioId, float[] pos, out int release) => _sm64_mario_held_state(marioId, pos, out release);

        [DllImport(Dll, EntryPoint = "sm64_mario_ladder", CallingConvention = CallingConvention.Cdecl)]
        private static extern void _sm64_mario_ladder(int marioId, float x, float y, float z, float faceYaw, float climbSpeed, int top);

        public override void sm64_mario_ladder(int marioId, float x, float y, float z, float faceYaw, float climbSpeed, int top) => _sm64_mario_ladder(marioId, x, y, z, faceYaw, climbSpeed, top);

        [DllImport(Dll, EntryPoint = "sm64_mario_get_pose", CallingConvention = CallingConvention.Cdecl)]
        private static extern void _sm64_mario_get_pose(int marioId, out MarioPose pose);

        public override void sm64_mario_get_pose(int marioId, out MarioPose pose) => _sm64_mario_get_pose(marioId, out pose);

        [DllImport(Dll, EntryPoint = "sm64_mario_puppet_render", CallingConvention = CallingConvention.Cdecl)]
        private static extern void _sm64_mario_puppet_render(int marioId, ref MarioPose pose, ref GeometryBuffers outBuffers);

        public override void sm64_mario_puppet_render(int marioId, ref MarioPose pose, ref GeometryBuffers outBuffers) => _sm64_mario_puppet_render(marioId, ref pose, ref outBuffers);
    }
}

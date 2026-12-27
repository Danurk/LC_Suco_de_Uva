using System.Collections.Generic;
using BowserMod.Assets;
using UnityEngine;

namespace BowserMod.Boss
{
    /// <summary>
    /// Sons do Bowser. Cada cliente toca localmente a partir do que já desenha (animação, frame,
    /// ação), então não precisa de mensagem de rede extra: é o mesmo esquema do SM64, em que os
    /// sons saem da tabela sBowserSoundStates conforme o frame da animação.
    /// </summary>
    internal partial class BowserController
    {
        /// <summary>sBowserSoundStates (bowser.inc.c) + os sons tocados direto pelas ações.</summary>
        private static readonly Dictionary<string, (int frame, string sound)[]> AnimSounds =
            new Dictionary<string, (int, string)[]>
            {
                { "jump_stop", new[] { (0, "bowser_walk") } },
                { "jump_start", new[] { (0, "bowser_roar") } },
                // bowser_act_dance: passos nos frames 24, 42 e 60 (sBowserDanceStepNoises)
                { "dance", new[] { (0, "bowser_roar"), (24, "bowser_walk"), (42, "bowser_walk"), (60, "bowser_walk") } },
                { "slow_gait", new[] { (20, "bowser_walk"), (40, "bowser_walk") } },
                { "look_down_stop_walk", new[] { (20, "bowser_walk") } },
                { "look_up_start_walk", new[] { (20, "bowser_walk"), (40, "bowser_walk") } },
                { "flip_down", new[] { (0, "bowser_tail_pickup") } },
                { "lay_down", new[] { (0, "bowser_defeated") } },
                { "run_start", new[] { (8, "bowser_walk") } },
                { "run", new[] { (8, "bowser_walk"), (17, "bowser_walk") } },
                { "run_stop", new[] { (8, "bowser_walk") } },
                { "flip", new[] { (0, "bowser_tail_pickup") } },
                { "stand_up_from_flip", new[] { (0, "bowser_roar") } },
                { "breath_quick", new[] { (5, "flame_blown") } },
                // bowser_act_spit_fire_into_sky: SOUND_AIR_BOWSER_SPIT_FIRE do frame 25 ao 35
                { "breath_up", new[] { (25, "bowser_fire") } },
                // bowser_act_breath_fire inspira no começo; bhv_bowser_flame_spawn_loop cospe fogo do frame 46 ao 84
                { "breath", new[] { (0, "bowser_inhale"), (45, "bowser_fire") } },
            };

        private const float SoundMinDistance = 6f;
        private const float SoundMaxDistance = 110f;

        private AudioSource voice;
        private int soundAnim = -1;
        private int soundFrame = -1;
        private BowserAct soundAct = BowserAct.Wait;
        private float spinSoundYaw;
        private float spinSoundDegrees;

        /// <summary>Depois do "Defeated" a música da arena fica em silêncio até o Bowser voltar.</summary>
        public bool MusicSilenced { get; private set; }

        public bool IsDefeated => drawAct == BowserAct.Dead;

        private void SetupSounds()
        {
            voice = ModAudio.AddSource(gameObject, SoundMinDistance, SoundMaxDistance);
        }

        private void ResetSounds()
        {
            soundAnim = -1;
            soundFrame = -1;
            soundAct = BowserAct.Wait;
            spinSoundDegrees = 0f;
            MusicSilenced = false;
        }

        private void PlayVoice(string name, float volume = 1f)
        {
            var clip = ModAudio.Clip(name);
            if (clip == null || voice == null)
            {
                return;
            }
            if (voice.outputAudioMixerGroup == null)
            {
                voice.outputAudioMixerGroup = ModAudio.MixerGroup;
            }
            voice.PlayOneShot(clip, volume * ModAudio.SfxVolume);
        }

        private void UpdateSounds(float dt)
        {
            UpdateActSounds();
            UpdateAnimSounds();
            UpdateSpinSound(dt);
        }

        private void UpdateActSounds()
        {
            if (drawAct == soundAct)
            {
                return;
            }
            if (drawAct == BowserAct.Held)
            {
                // bowser_held_update: som de agarrar a cauda; act_picking_up_bowser: "Hrmm"
                PlayVoice("bowser_tail_pickup");
                PlayMarioVoice("mario_hrmm", drawHolder, Vector3.zero);
            }
            else if (drawAct == BowserAct.Teleport)
            {
                PlayVoice("bowser_teleport");
            }
            else if (drawAct == BowserAct.IntroWalk && soundAct == BowserAct.Wait)
            {
                // no original é a "fala" do Bowser na cutscene de entrada
                PlayVoice("bowser_intro_laugh");
            }
            if (drawAct != BowserAct.Dead)
            {
                MusicSilenced = false;
            }
            soundAct = drawAct;
        }

        private void UpdateAnimSounds()
        {
            string anim = AnimName(drawAnim);
            int frame = Mathf.FloorToInt(drawFrame);
            int prevAnim = soundAnim;
            int prevFrame = soundFrame;
            soundAnim = drawAnim;
            soundFrame = frame;
            if (anim == null || drawHidden || !AnimSounds.TryGetValue(anim, out var table))
            {
                return;
            }
            if (drawAnim != prevAnim)
            {
                // a animação começou agora; num cliente o snapshot pode chegar uns frames depois
                PlayFrames(table, frame <= 6 ? 0 : frame, frame);
            }
            else if (frame > prevFrame)
            {
                PlayFrames(table, prevFrame + 1, frame);
            }
            else if (frame < prevFrame && ModAssets.BowserAnims.TryGetValue(anim, out var info) && info.Loop
                     && prevFrame >= info.Frames - 4 && frame <= info.LoopStart + 4)
            {
                // deu a volta no laço da animação (voltas pequenas para trás são do ExtendAnimIfAtEnd)
                PlayFrames(table, prevFrame + 1, info.Frames - 1);
                PlayFrames(table, info.LoopStart, frame);
            }
        }

        private void PlayFrames((int frame, string sound)[] table, int from, int to)
        {
            foreach (var (f, sound) in table)
            {
                if (f >= from && f <= to)
                {
                    PlayVoice(sound);
                }
            }
        }

        /// <summary>act_holding_bowser: um "vuuum" a cada volta completa enquanto gira.</summary>
        private void UpdateSpinSound(float dt)
        {
            bool held = holdingLocal || (drawAct == BowserAct.Held && drawHolder >= 0);
            float yawNow = holdingLocal ? YawDeg(heldYaw) : drawYawDeg;
            if (!held || dt <= 0f)
            {
                spinSoundDegrees = 0f;
                spinSoundYaw = yawNow;
                return;
            }
            float delta = Mathf.Abs(Mathf.DeltaAngle(spinSoundYaw, yawNow));
            spinSoundYaw = yawNow;
            // o SM64 só toca com angleVel >= 0x100 (~42 graus/s)
            if (delta / dt < 42f)
            {
                return;
            }
            spinSoundDegrees += delta;
            if (spinSoundDegrees >= 360f)
            {
                spinSoundDegrees -= 360f;
                PlayVoice("bowser_spin");
            }
        }

        /// <summary>Fala do Mario saindo de quem segura o Bowser (configurável).</summary>
        private static void PlayMarioVoice(string name, int playerIndex, Vector3 fallback)
        {
            if (!ModConfig.MarioVoice.Value)
            {
                return;
            }
            var players = StartOfRound.Instance != null ? StartOfRound.Instance.allPlayerScripts : null;
            var at = fallback;
            // o Mario de verdade (libsm64) já fala sozinho nas ações de segurar e soltar o Bowser
            if (players != null && playerIndex >= 0 && playerIndex < players.Length
                && Mario.MarioPlayer.IsLocalMario(players[playerIndex]))
            {
                return;
            }
            if (players != null && playerIndex >= 0 && playerIndex < players.Length && players[playerIndex] != null)
            {
                at = players[playerIndex].transform.position + Vector3.up * 1.5f;
            }
            else if (fallback == Vector3.zero)
            {
                return;
            }
            ModAudio.PlayAt(name, at, 1f, 4f, 70f);
        }

        /// <summary>Sons dos eventos que o host manda (aterrissagem, derrota, sumiço).</summary>
        private void PlayEventSound(BowserEvent e, Vector3 at, int arg)
        {
            var world = Sm64Space.ToWorld(at);
            switch (e)
            {
                case BowserEvent.Bounce:
                    // bowser_bounce_effects
                    ModAudio.PlayAt("bowser_walk", world, 1f, SoundMinDistance, SoundMaxDistance);
                    break;
                case BowserEvent.Defeated:
                    // fim do diálogo de derrota: explosão e a música some
                    ModAudio.PlayAt("bowser_explode", world, 1f, SoundMinDistance, SoundMaxDistance);
                    MusicSilenced = true;
                    break;
                case BowserEvent.Vanished:
                    // bowser_spawn_collectable: o som da chave aparecendo
                    ModAudio.PlayAt("bowser_key", world, 1f, SoundMinDistance, SoundMaxDistance);
                    break;
                case BowserEvent.Thrown:
                    PlayMarioVoice((arg & 0x100) != 0 ? "mario_so_long_a_bowser" : "mario_here_we_go", arg & 0xFF, world);
                    break;
            }
        }
    }
}

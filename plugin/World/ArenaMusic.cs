using BowserMod.Assets;
using UnityEngine;

namespace BowserMod.World
{
    /// <summary>
    /// Música do Bowser (SEQ_LEVEL_BOSS_KOOPA) para quem está ouvindo de dentro da arena,
    /// inclusive quem está morto assistindo alguém lá. Começa do início a cada entrada, como
    /// ao entrar na fase no SM64.
    /// </summary>
    internal class ArenaMusic : MonoBehaviour
    {
        /// <summary>seq_player_lower_volume(SEQ_PLAYER_LEVEL, 60, 40) quando o Bowser cai derrotado.</summary>
        private const float DefeatedVolume = 0.4f;

        private AudioSource source;
        private string track;
        private float fade;
        private bool playing;

        private void Start()
        {
            source = gameObject.AddComponent<AudioSource>();
            source.loop = true;
            source.playOnAwake = false;
            source.spatialBlend = 0f;
            source.volume = 0f;
        }

        private void Update()
        {
            var bowser = ArenaManager.Instance != null ? ArenaManager.Instance.Bowser : null;
            float target = 0f;
            if (ListenerInArena() && (bowser == null || !bowser.MusicSilenced))
            {
                target = bowser != null && bowser.IsDefeated ? DefeatedVolume : 1f;
            }

            // Bowser 1 e 2: SEQ_LEVEL_BOSS_KOOPA; Bowser 3: SEQ_LEVEL_BOSS_KOOPA_FINAL
            string wanted = ArenaManager.Instance != null ? ArenaManager.Instance.Info.Music : null;
            if (wanted != track)
            {
                track = wanted;
                source.Stop();
                source.clip = ModAudio.Music(track);
                playing = false;
            }
            if (source.clip == null)
            {
                return;
            }
            if (target > 0f && !playing)
            {
                if (source.outputAudioMixerGroup == null)
                {
                    source.outputAudioMixerGroup = ModAudio.MixerGroup;
                }
                source.Stop();
                ModAudio.RestartMusic(track);
                source.timeSamples = 0;
                source.Play();
                playing = true;
                fade = target;
            }
            fade = Mathf.MoveTowards(fade, target, Time.deltaTime * 1.5f);
            if (playing && target <= 0f && fade <= 0f)
            {
                source.Stop();
                playing = false;
            }
            source.volume = fade * ModAudio.MusicVolume;
        }

        private static bool ListenerInArena()
        {
            var listener = StartOfRound.Instance != null ? StartOfRound.Instance.audioListener : null;
            if (listener != null)
            {
                return Sm64Space.IsInArena(listener.transform.position);
            }
            return ArenaManager.LocalPlayerInArena();
        }
    }
}

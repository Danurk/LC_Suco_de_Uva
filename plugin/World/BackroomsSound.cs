using System.Collections.Generic;
using System.Linq;
using BowserMod.Assets;
using UnityEngine;

namespace BowserMod.World
{
    /// <summary>What is heard in the Backrooms: the arrival music, the lamps' hum, and now and then one short sound far off.</summary>
    internal partial class BackroomsManager
    {
        private enum Kind
        {
            Yellow,
            Tiles,
            Concrete,
            Play,
        }

        private const string EnterMusic = "backrooms_enter";
        private const float MusicFadeSeconds = 8f, ExitSoundRange = 80f;

        private AudioSource hum, music, far;
        private float musicStarted, musicLevel, nextEvent, wayCheck, wayNow = 999f;

        private static readonly Dictionary<Kind, string[]> Far = new Dictionary<Kind, string[]>
        {
            [Kind.Yellow] = new[] { "bk_far_door", "bk_far_steps" },
            [Kind.Tiles] = new[] { "bk_drip1", "bk_drip2", "bk_far_splash" },
            [Kind.Concrete] = new[] { "bk_knock1", "bk_knock2", "bk_drip2" },
            [Kind.Play] = new[] { "bk_far_door", "bk_balls2" },
        };

        private static Kind KindOf(Room r)
        {
            string n = r.name;
            bool Is(params string[] names) => names.Any(n.StartsWith);
            return Is("PoolHall", "PoolKnot", "GreenTunnel", "GreenStairs", "StairWater", "Slides") ? Kind.Tiles
                : Is("Balconies", "RailTunnel") ? Kind.Concrete
                : Is("BallPit", "PlayDark", "Tubes", "Funhall", "Nursery") ? Kind.Play : Kind.Yellow;
        }

        private void StartEnterMusic()
        {
            EnsureAudio();
            music.clip = ModAudio.Clip(EnterMusic);
            if (music.clip == null)
            {
                Plugin.Log.LogInfo($"Backrooms: no {EnterMusic}.wav in the audio folder, entering without music.");
                return;
            }
            music.outputAudioMixerGroup = ModAudio.MixerGroup;
            music.time = 0f;
            music.Play();
            musicStarted = Time.time;
            musicLevel = 1f;
        }

        /// <summary>The music plays for whoever fell in and fades away; the hum comes back as it goes.</summary>
        private void UpdateMusic(bool listening)
        {
            if (!music.isPlaying)
            {
                musicLevel = 0f;
                return;
            }
            float end = ModConfig.BackroomsMusicSeconds.Value;
            float faded = 1f - Mathf.InverseLerp(end - MusicFadeSeconds, end, Time.time - musicStarted);
            // out before the end: gone in half a second
            musicLevel = listening ? Mathf.Min(musicLevel, faded) : Mathf.MoveTowards(musicLevel, 0f, Time.deltaTime * 2f);
            music.volume = musicLevel * ModConfig.BackroomsMusicVolume.Value;
            if (musicLevel <= 0f)
            {
                music.Stop();
            }
        }

        private void UpdateAudio(bool listening, Room room)
        {
            if (hum == null && !listening)
            {
                return;
            }
            EnsureAudio();
            UpdateMusic(listening);
            wayCheck -= Time.deltaTime;
            if (listening && wayCheck <= 0f)
            {
                wayCheck = 0.5f;
                wayNow = WayOut(view);
            }
            // a little higher and louder the closer the way out is: it can be followed by ear
            float nearExit = listening ? 1f - Mathf.Clamp01(wayNow / ExitSoundRange) : 0f;
            hum.pitch = Mathf.MoveTowards(hum.pitch, 1f + 0.12f * nearExit, Time.deltaTime * 0.05f);
            // lamps hum where there are lamps of that kind; the pools and the concrete are quieter
            float place = room == null ? 1f : room.kind == Kind.Yellow ? 1f : room.kind == Kind.Play ? 0.6f : 0.35f;
            float target = listening ? Mathf.Min(1f, ModConfig.BackroomsHumVolume.Value * place * (1f + 0.5f * nearExit)) * (1f - musicLevel) : 0f;
            hum.volume = Mathf.MoveTowards(hum.volume, target, Time.deltaTime * (listening ? 0.25f : 1f));
            if (hum.volume > 0f && !hum.isPlaying)
            {
                hum.outputAudioMixerGroup = ModAudio.MixerGroup;
                hum.Play();
            }
            else if (hum.volume <= 0f && hum.isPlaying)
            {
                hum.Stop();
            }
            if (!listening || room == null || Time.time < nextEvent)
            {
                return;
            }
            nextEvent = Time.time + Random.Range(12f, 34f);
            var names = Far[room.kind];
            var clip = ModAudio.Clip(names[Random.Range(0, names.Length)]);
            if (clip == null)
            {
                return;
            }
            float a = Random.Range(0f, Mathf.PI * 2f);
            far.transform.position = view + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * Random.Range(9f, 24f);
            far.outputAudioMixerGroup = ModAudio.MixerGroup;
            far.pitch = Random.Range(0.9f, 1.08f);
            far.PlayOneShot(clip, ModConfig.BackroomsAmbienceVolume.Value * (1f - musicLevel));
        }

        private void EnsureAudio()
        {
            if (hum != null)
            {
                return;
            }
            AudioSource Flat()
            {
                var s = gameObject.AddComponent<AudioSource>();
                s.playOnAwake = false;
                s.spatialBlend = 0f;
                return s;
            }
            hum = Flat();
            hum.loop = true;
            hum.volume = 0f;
            hum.clip = MakeHum();
            music = Flat();
            var go = new GameObject("BowserMod.BackroomsFarSound");
            go.transform.SetParent(transform, false);
            far = ModAudio.AddSource(go, 4f, 42f);
        }

        /// <summary>The ballast of a fluorescent lamp; whole harmonics only, so that the loop of 4 s closes without a seam.</summary>
        private static AudioClip MakeHum()
        {
            const int rate = 44100, seconds = 4;
            var data = new float[rate * seconds];
            for (int i = 0; i < data.Length; i++)
            {
                float t = i / (float)rate * Mathf.PI * 2f, beat = 0.8f + 0.2f * Mathf.Sin(t * 3f / seconds);
                data[i] = beat * (0.30f * Mathf.Sin(t * 120f) + 0.22f * Mathf.Sin(t * 240f) + 0.14f * Mathf.Sin(t * 360f) + 0.08f * Mathf.Sin(t * 480f) + 0.05f * Mathf.Sin(t * 960f));
            }
            var clip = AudioClip.Create("backrooms_hum", data.Length, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}

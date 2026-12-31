using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Audio;

namespace BowserMod.Assets
{
    /// <summary>
    /// Sons e música do SM64, renderizados offline por tools/audio/export_audio.py e lidos
    /// como WAV da pasta assets/audio de cada pacote instalado.
    /// </summary>
    internal static class ModAudio
    {
        public static bool Loaded { get; private set; }

        private static readonly Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>();
        private static readonly Dictionary<string, LoopedMusic> music = new Dictionary<string, LoopedMusic>();
        private static AudioMixerGroup mixerGroup;

        public static void Load()
        {
            if (Loaded)
            {
                return;
            }
            try
            {
                // where the loops of the music are; the sounds of a package that is not installed are simply not there
                string list = Modules.File_("audio", "audio.json");
                if (File.Exists(list))
                {
                    foreach (var p in (JObject)JObject.Parse(File.ReadAllText(list))["music"])
                    {
                        string path = Modules.File_("audio", p.Key + ".wav");
                        if (File.Exists(path))
                        {
                            music[p.Key] = new LoopedMusic(p.Key, path, (int)p.Value["loopStart"], (int)p.Value["loopEnd"]);
                        }
                    }
                }
                foreach (var path in Modules.Folders.Select(f => Path.Combine(f, "audio")).Where(Directory.Exists).SelectMany(f => Directory.GetFiles(f, "*.wav")))
                {
                    string name = Path.GetFileNameWithoutExtension(path);
                    if (clips.ContainsKey(name) || music.ContainsKey(name))
                    {
                        continue;
                    }
                    clips[name] = LoadClip(name, path);
                }
                Loaded = true;
                Plugin.Log.LogInfo($"Audio loaded: {clips.Count} sounds, {music.Count} music tracks.");
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("Failed to load BowserMod audio (the mod still works without sound): " + e);
            }
        }

        public static AudioClip Clip(string name) => clips.TryGetValue(name, out var c) ? c : null;

        internal static IEnumerable<KeyValuePair<string, LoopedMusic>> Tracks => music;

        public static AudioClip Music(string name) => music.TryGetValue(name, out var m) ? m.Clip : null;

        /// <summary>Volta a música para o começo da introdução (antes de dar Play de novo).</summary>
        public static void RestartMusic(string name)
        {
            if (music.TryGetValue(name, out var m))
            {
                m.Restart();
            }
        }

        public static float SfxVolume => Mathf.Clamp(ModConfig.SfxVolume.Value, 0f, 2f);

        public static float MusicVolume => Mathf.Clamp(ModConfig.MusicVolume.Value, 0f, 2f);

        /// <summary>The same for the music of the moons and their interiors, which is to be a little louder than that of the fights.</summary>
        public static float MapMusicVolume => MusicVolume * 1.05f;

        /// <summary>Mesmo grupo de mixer dos sons do mundo do jogo (abafa quando morto, etc.).</summary>
        public static AudioMixerGroup MixerGroup
        {
            get
            {
                if (mixerGroup == null)
                {
                    var p = GameNetworkManager.Instance != null ? GameNetworkManager.Instance.localPlayerController : null;
                    if (p != null && p.movementAudio != null)
                    {
                        mixerGroup = p.movementAudio.outputAudioMixerGroup;
                    }
                }
                return mixerGroup;
            }
        }

        /// <summary>Configura uma fonte 3D que cobre a arena inteira (o Bowser se ouve de qualquer canto).</summary>
        public static AudioSource AddSource(GameObject go, float minDistance, float maxDistance)
        {
            var src = go.AddComponent<AudioSource>();
            src.playOnAwake = false;
            src.spatialBlend = 1f;
            src.rolloffMode = AudioRolloffMode.Linear;
            src.minDistance = minDistance;
            src.maxDistance = maxDistance;
            src.dopplerLevel = 0f;
            src.outputAudioMixerGroup = MixerGroup;
            return src;
        }

        // ------------------------------------------------------------------
        // Sons soltos: fontes reaproveitadas (antes era um GameObject novo por som)
        // ------------------------------------------------------------------

        private const int PoolMax = 32;

        private class Pooled
        {
            public AudioSource Src;
            public float BusyUntil;
        }

        private static readonly List<Pooled> pool = new List<Pooled>();
        private static GameObject poolRoot;

        /// <summary>Uma fonte livre (ou a que termina primeiro, se as 32 estiverem tocando).</summary>
        private static AudioSource Rent(float busySeconds)
        {
            if (poolRoot == null)
            {
                poolRoot = new GameObject("BowserMod.SoundPool");
                UnityEngine.Object.DontDestroyOnLoad(poolRoot);
                pool.Clear();
            }
            Pooled pick = null;
            float now = Time.unscaledTime;
            for (int i = pool.Count - 1; i >= 0; i--)
            {
                var p = pool[i];
                if (p.Src == null)
                {
                    pool.RemoveAt(i);
                    continue;
                }
                if (p.BusyUntil <= now && !p.Src.isPlaying)
                {
                    pick = p;
                    break;
                }
            }
            if (pick == null && pool.Count < PoolMax)
            {
                var go = new GameObject("Sound");
                go.transform.SetParent(poolRoot.transform, false);
                var src = go.AddComponent<AudioSource>();
                src.playOnAwake = false;
                pick = new Pooled { Src = src };
                pool.Add(pick);
            }
            if (pick == null)
            {
                pick = pool[0];
                foreach (var p in pool)
                {
                    if (p.BusyUntil < pick.BusyUntil)
                    {
                        pick = p;
                    }
                }
                pick.Src.Stop();
            }
            pick.BusyUntil = now + busySeconds;
            pick.Src.outputAudioMixerGroup = MixerGroup;
            pick.Src.pitch = 1f;
            pick.Src.loop = false;
            return pick.Src;
        }

        /// <summary>Toca um som solto num ponto do mundo.</summary>
        public static void PlayAt(string name, Vector3 position, float volume = 1f, float minDistance = 5f, float maxDistance = 100f, float delay = 0f)
        {
            var clip = Clip(name);
            if (clip == null)
            {
                return;
            }
            var src = Rent(clip.length + delay + 0.1f);
            src.transform.position = position;
            src.spatialBlend = 1f;
            src.rolloffMode = AudioRolloffMode.Linear;
            src.minDistance = minDistance;
            src.maxDistance = maxDistance;
            src.dopplerLevel = 0f;
            Play(src, clip, volume, delay);
        }

        /// <summary>Toca um som só para o jogador local, sem posição (como os sons de menu do SM64).</summary>
        public static void Play2D(string name, float volume = 1f, float delay = 0f)
        {
            var clip = Clip(name);
            if (clip == null)
            {
                return;
            }
            var src = Rent(clip.length + delay + 0.1f);
            src.spatialBlend = 0f;
            Play(src, clip, volume, delay);
        }

        private static void Play(AudioSource src, AudioClip clip, float volume, float delay)
        {
            src.clip = clip;
            src.volume = volume * SfxVolume;
            if (delay > 0f)
            {
                src.PlayDelayed(delay);
            }
            else
            {
                src.Play();
            }
        }

        /// <summary>WAV PCM 16 bits (o que o export_audio.py grava) para floats intercalados.</summary>
        /// <summary>
        /// Lê o WAV aos pedaços, sempre no mesmo buffer: ler tudo de uma vez deixava centenas de MB de sobra no heap
        /// (o do Mono cresce e não devolve, e cada coleta de lixo fica mais lenta).
        /// </summary>
        private static AudioClip LoadClip(string name, string path)
        {
            using (var file = OpenWav(path, out int channels, out int rate, out long start, out int frames))
            {
                var clip = AudioClip.Create(name, frames, channels, rate, false);
                int step = ChunkSamples / channels;
                for (int done = 0; done < frames; done += step)
                {
                    int count = Math.Min(step, frames - done) * channels;
                    var target = count == ChunkSamples ? chunk : new float[count];
                    ReadSamples(file, start + (long)done * channels * 2, target, 0, count, bytes);
                    clip.SetData(target, done);
                }
                return clip;
            }
        }

        private const int ChunkSamples = 65536;
        private static readonly float[] chunk = new float[ChunkSamples];
        private static readonly byte[] bytes = new byte[ChunkSamples * 2];

        /// <summary>Abre um WAV PCM de 16 bits e acha onde começam as amostras.</summary>
        internal static FileStream OpenWav(string path, out int channels, out int rate, out long start, out int frames)
        {
            var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096);
            try
            {
                var head = new byte[16];
                if (file.Read(head, 0, 12) < 12 || Encoding.ASCII.GetString(head, 0, 4) != "RIFF" || Encoding.ASCII.GetString(head, 8, 4) != "WAVE")
                {
                    throw new InvalidDataException(path + " is not a WAV file");
                }
                channels = 0;
                rate = 0;
                int bits = 0;
                while (file.Read(head, 0, 8) == 8)
                {
                    string id = Encoding.ASCII.GetString(head, 0, 4);
                    int size = BitConverter.ToInt32(head, 4);
                    long body = file.Position;
                    if (id == "fmt ")
                    {
                        file.Read(head, 0, 16);
                        channels = BitConverter.ToInt16(head, 2);
                        rate = BitConverter.ToInt32(head, 4);
                        bits = BitConverter.ToInt16(head, 14);
                    }
                    else if (id == "data")
                    {
                        if (bits != 16 || channels < 1)
                        {
                            throw new InvalidDataException(path + ": only 16-bit PCM is supported");
                        }
                        start = body;
                        frames = (int)(Math.Min(size, file.Length - body) / 2 / channels);
                        return file;
                    }
                    file.Position = body + size + (size & 1);
                }
                throw new InvalidDataException(path + ": WAV has no data");
            }
            catch
            {
                file.Dispose();
                throw;
            }
        }

        /// <summary>Copia amostras do arquivo para o destino; o que não der para ler vira silêncio.</summary>
        internal static void ReadSamples(FileStream file, long at, float[] target, int offset, int count, byte[] buffer)
        {
            file.Position = at;
            int done = 0;
            while (done < count)
            {
                int want = Math.Min(buffer.Length, (count - done) * 2), have = 0;
                while (have < want)
                {
                    int n = file.Read(buffer, have, want - have);
                    if (n <= 0)
                    {
                        break;
                    }
                    have += n;
                }
                int samples = have / 2;
                for (int i = 0; i < samples; i++)
                {
                    target[offset + done + i] = (short)(buffer[i * 2] | buffer[i * 2 + 1] << 8) / 32768f;
                }
                done += samples;
                if (have < want)
                {
                    Array.Clear(target, offset + done, count - done);
                    return;
                }
            }
        }
    }

    /// <summary>
    /// Música com introdução e loop: um AudioClip em streaming que, depois do fim do loop,
    /// volta para o ponto de loop em vez do começo (como o sequenciador do N64 faz).
    /// As amostras vêm do disco conforme tocam: as quatro músicas inteiras ocupavam mais de 100 MB o tempo todo.
    /// </summary>
    internal class LoopedMusic
    {
        public readonly AudioClip Clip;

        private readonly FileStream file;
        private readonly long start;
        private readonly byte[] buffer = new byte[32768];
        private readonly int channels;
        private readonly int loopStart;
        private readonly int loopLength;
        private long cursor;

        public LoopedMusic(string name, string path, int loopStart, int loopEnd)
        {
            file = ModAudio.OpenWav(path, out channels, out int rate, out start, out int frames);
            this.loopStart = Mathf.Clamp(loopStart, 0, frames - 1);
            loopLength = Mathf.Clamp(loopEnd, this.loopStart + 1, frames) - this.loopStart;
            // uma hora de "duração": o loop de verdade é feito no Read
            Clip = AudioClip.Create(name, rate * 3600, channels, rate, true, Read, SetPosition);
        }

        private void Read(float[] data)
        {
            int frames = data.Length / channels, end = loopStart + loopLength;
            try
            {
                lock (file)
                {
                    for (int f = 0; f < frames;)
                    {
                        long c = cursor;
                        int src = c < end ? (int)c : loopStart + (int)((c - loopStart) % loopLength);
                        int run = Math.Min(frames - f, end - src);
                        ModAudio.ReadSamples(file, start + (long)src * channels * 2, data, f * channels, run * channels, buffer);
                        f += run;
                        cursor += run;
                    }
                }
            }
            catch (IOException)
            {
                Array.Clear(data, 0, data.Length);
            }
        }

        private void SetPosition(int position)
        {
            cursor = position;
        }

        public void Restart()
        {
            cursor = 0;
        }

        /// <summary>Teste: amostras a partir de um quadro qualquer (passando pelo loop).</summary>
        internal float[] Peek(long frame, int frames)
        {
            long keep = cursor;
            var data = new float[frames * channels];
            cursor = frame;
            Read(data);
            cursor = keep;
            return data;
        }

        internal int LoopEnd => loopStart + loopLength;
        internal int LoopStart => loopStart;
    }
}

using UnityEngine;

namespace BowserMod.Mario
{
    /// <summary>
    /// Som do libsm64 (vozes, passos, pulos do Mario, gerados da ROM): a cada tick de 30 Hz o
    /// sm64_audio_tick devolve dois blocos estéreo a 32 kHz, que vão para um buffer circular lido no
    /// OnAudioFilterRead (o caminho de menor atraso do Unity), convertido para a taxa da placa de som.
    /// Só o Mario local usa (o som do libsm64 é global, sem posição).
    /// </summary>
    internal class MarioAudio : MonoBehaviour
    {
        private const int Rate = 32000;
        private const int RingFrames = 8192;
        private const int TargetQueued = 1100; // ~34 ms, como o exemplo do libsm64

        private readonly short[] tickBuffer = new short[544 * 2 * 2];
        private readonly float[] ring = new float[RingFrames * 2];
        private readonly object sync = new object();
        private double readPos; // em frames de 32 kHz
        private int writePos;
        private int queued;
        private float volume;
        private int outputRate;

        public static MarioAudio Create(Transform parent)
        {
            var go = new GameObject("BowserMod.MarioAudio");
            go.transform.SetParent(parent, false);
            var a = go.AddComponent<MarioAudio>();
            a.outputRate = AudioSettings.outputSampleRate;
            // uma fonte tocando silêncio é o que faz o Unity chamar o OnAudioFilterRead
            var src = go.AddComponent<AudioSource>();
            src.spatialBlend = 0f;
            src.loop = true;
            src.clip = AudioClip.Create("mario_sm64_carrier", 1024, 2, a.outputRate, false);
            src.outputAudioMixerGroup = Assets.ModAudio.MixerGroup;
            src.Play();
            return a;
        }

        /// <summary>Chamado a cada tick do Mario.</summary>
        public void Tick()
        {
            int q;
            lock (sync)
            {
                q = queued;
            }
            volume = Mathf.Clamp(ModConfig.MarioVolume.Value, 0f, 2f);
            uint n = LibSm64.sm64_audio_tick((uint)q, TargetQueued, tickBuffer);
            int frames = (int)n * 2;
            lock (sync)
            {
                if (queued + frames > RingFrames)
                {
                    return; // atrasado demais: descarta este bloco
                }
                for (int i = 0; i < frames; i++)
                {
                    ring[2 * writePos] = tickBuffer[2 * i] / 32768f;
                    ring[2 * writePos + 1] = tickBuffer[2 * i + 1] / 32768f;
                    writePos = (writePos + 1) % RingFrames;
                }
                queued += frames;
            }
        }

        private void OnAudioFilterRead(float[] data, int channels)
        {
            double step = (double)Rate / outputRate;
            lock (sync)
            {
                for (int i = 0; i + channels - 1 < data.Length; i += channels)
                {
                    float l = 0f, r = 0f;
                    if (queued > 1)
                    {
                        int i0 = (int)readPos % RingFrames;
                        int i1 = (i0 + 1) % RingFrames;
                        float t = (float)(readPos - System.Math.Floor(readPos));
                        l = Mathf.Lerp(ring[2 * i0], ring[2 * i1], t);
                        r = Mathf.Lerp(ring[2 * i0 + 1], ring[2 * i1 + 1], t);
                        double next = readPos + step;
                        int consumed = (int)System.Math.Floor(next) - (int)System.Math.Floor(readPos);
                        queued -= consumed;
                        readPos = next % RingFrames;
                    }
                    data[i] = l * volume;
                    if (channels > 1)
                    {
                        data[i + 1] = r * volume;
                    }
                }
            }
        }
    }
}

using BowserMod.Assets;
using UnityEngine;

namespace BowserMod.Pyre
{
    /// <summary>
    /// The music of the Multitude: an opening, then a tune that goes round until the heart is out of the building. Local to each copy; heard by
    /// whoever is inside, also through the eyes of somebody else.
    /// </summary>
    internal sealed partial class PyMass
    {
        private AudioSource opening, tune;
        private bool sounding;
        private double tuneAt;
        private float loudness;

        private AudioSource Tune(string clip, bool loop)
        {
            var g = new GameObject("Py." + clip);
            g.transform.SetParent(transform, false);
            var s = ModAudio.AddSource(g, 1f, 500f);
            s.spatialBlend = 0f;
            s.reverbZoneMix = 0f;
            s.bypassReverbZones = true;
            s.priority = 8;
            s.clip = hell.Clip(clip);
            s.loop = loop;
            s.volume = 0f;
            return s;
        }

        private void Music(StartOfRound sor, float dt)
        {
            if (opening == null)
            {
                opening = Tune("mt_music_in", false);
                tune = Tune("mt_music", true);
            }
            // (1.6: at the usual music volume of 0.6 the number of the setting is the volume itself)
            float full = Mathf.Clamp01(ModConfig.PyreMultitudeMusic.Value * ModAudio.MapMusicVolume * 1.6f);
            bool on = state != Is.Asleep && state != Is.Cool && state != Is.Cold && full > 0f && tune.clip != null && opening.clip != null && !sor.shipIsLeaving;
            if (!on && !sounding)
            {
                return;
            }
            // quieter while it lies on a heart somebody has dropped, and a little under its own roar
            float to = on && PyHell.ViewInside ? full * (HeartAway ? 0f : state == Is.Rest ? 0.4f : 1f) * (Time.time - roarAt < 3.4f ? 0.72f : 1f) : 0f;
            if (on && !sounding)
            {
                sounding = true;
                loudness = to;
                double at = AudioSettings.dspTime + 0.15;
                tuneAt = at + (double)opening.clip.samples / opening.clip.frequency;
                opening.timeSamples = 0;
                tune.timeSamples = 0;
                opening.PlayScheduled(at);
                tune.PlayScheduled(tuneAt);
            }
            loudness = Mathf.MoveTowards(loudness, to, dt * Mathf.Max(full, 0.1f) / (!on ? 6f : !PyHell.ViewInside ? 2.5f : state == Is.Rest || HeartAway ? 3f : 0.8f));
            opening.volume = tune.volume = loudness;
            if (!on && loudness <= 0.001f)
            {
                sounding = false;
                opening.Stop();
                tune.Stop();
            }
        }

        /// <summary>"off" = how far the tune is from where it should be by the clock of the sound card, in milliseconds.</summary>
        private string MusicDebug()
        {
            if (tune == null || tune.clip == null)
            {
                return "music none";
            }
            double gone = AudioSettings.dspTime - tuneAt, length = (double)tune.clip.samples / tune.clip.frequency, off = gone > 0 ? (tune.timeSamples / (double)tune.clip.frequency - gone % length) * 1000 : 0;
            return $"music {(sounding ? gone < 0 ? "opening" : "round " + ((int)(gone / length) + 1) : "off")} vol {loudness:0.00} at {(gone < 0 ? opening.time : tune.time):0.0}s off {off:0}ms playing {opening.isPlaying}/{tune.isPlaying}";
        }
    }
}

#if !STORE
namespace BowserMod.Pyre
{
    /// <summary>Test tool: writes down what a source really plays, as raw 32-bit floats.</summary>
    internal sealed class PyTape : MonoBehaviour
    {
        private float[] tape;
        private int at, wide = 2;
        private string file;
        private float was;

        public static void Start(AudioSource s, float seconds, string file)
        {
            var t = s.gameObject.AddComponent<PyTape>();
            t.file = file;
            // (the test copies are silent, and what nobody can hear is not even mixed)
            t.was = AudioListener.volume;
            AudioListener.volume = Mathf.Max(t.was, 0.004f);
            t.tape = new float[(int)(seconds * AudioSettings.outputSampleRate) * 2];
        }

        private void OnAudioFilterRead(float[] data, int channels)
        {
            var to = tape;
            if (to == null)
            {
                return;
            }
            wide = channels;
            for (int i = 0; i < data.Length && at < to.Length; i++)
            {
                to[at++] = data[i];
            }
        }

        private void Update()
        {
            if (tape != null && at >= tape.Length)
            {
                var b = new byte[tape.Length * 4];
                System.Buffer.BlockCopy(tape, 0, b, 0, b.Length);
                System.IO.File.WriteAllBytes(file, b);
                Plugin.Log.LogInfo($"tape: {file} {AudioSettings.outputSampleRate} Hz {wide} channels");
                AudioListener.volume = was;
                Destroy(this);
            }
        }
    }
}
#endif

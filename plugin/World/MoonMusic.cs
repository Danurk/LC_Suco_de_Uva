using System.Linq;
using UnityEngine;

namespace BowserMod.World
{
    /// <summary>
    /// Music of a moon: a few tunes of which one belongs to the moment, played once now and then with long rests between. Local to each copy.
    /// </summary>
    public sealed class MoonMusic
    {
        private readonly AudioSource[] tunes;
        private AudioSource last;
        private float wait = 22f;

        public MoonMusic(params AudioSource[] tunes)
        {
            this.tunes = tunes;
            foreach (var s in tunes)
            {
                s.loop = false;
            }
        }

        /// <param name="tune">The one of this moment, or null for none.</param>
        /// <param name="volume">Its level outside.</param>
        /// <param name="place">1 outside, less in the ship, 0 where it is not heard. Going in for a moment does not end the tune.</param>
        public void Tick(AudioSource tune, float volume, float place, float restMin = 75f, float restMax = 150f)
        {
            var sor = StartOfRound.Instance;
            if (tune != null && (tune.clip == null || volume <= 0f || !sor.shipHasLanded || sor.shipIsLeaving))
            {
                tune = null;
            }
            if (tune != null && tune != last)
            {
                last = tune;
                wait = Mathf.Min(wait, Random.Range(15f, 30f));
            }
            if (tune != null && tune.isPlaying)
            {
                wait = Random.Range(restMin, restMax);
            }
            else if (tune != null && place > 0f)
            {
                wait -= Time.deltaTime;
                if (wait <= 0f)
                {
                    tune.time = 0f;
                    tune.volume = 0f;
                    tune.Play();
                }
            }
            foreach (var s in tunes)
            {
                bool on = s == tune;
                // some of them are written to go round: played once they must not stop in the middle of a chord
                float end = on && s.isPlaying ? Mathf.Clamp01((s.clip.length - s.time - 0.2f) / 5f) : 1f;
                float to = on ? volume * place * end : 0f, seconds = place <= 0f ? 1.5f : on ? 3f : 7f;
                s.volume = Mathf.MoveTowards(s.volume, to, Time.deltaTime * Mathf.Max(volume, 0.1f) / seconds);
                if (!on && s.isPlaying && s.volume <= 0.001f)
                {
                    s.Stop();
                }
            }
        }

        public string Debug() => $"music wait {wait:0} " + string.Join(" ", tunes.Select(s => $"{s.name.Split('.').Last()} {(s.clip == null ? "none" : s.isPlaying ? "on" : "off")}/{s.volume:0.000}/{s.time:0}"));
    }
}

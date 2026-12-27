using UnityEngine;

namespace BowserMod.World
{
    /// <summary>
    /// Two tunes of exactly the same length that run side by side: a calm one that comes and goes, and one that takes over while somebody is after you.
    /// The game only fades from one to the other, so the change always falls into the beat. Local to each copy.
    /// </summary>
    public sealed class ChaseMusic
    {
        private readonly AudioSource calm, chase;
        private readonly int block;
        private readonly int[] starts;
        private bool resting = true, was;
        private float left = 22f, hold;

        /// <param name="blocks">Into how many parts the length divides at whose edges both tunes have a first beat.</param>
        /// <param name="starts">The parts at which the chase may begin: those where it is at full strength.</param>
        public ChaseMusic(AudioSource calm, AudioSource chase, int blocks, params int[] starts)
        {
            this.calm = calm;
            this.chase = chase;
            this.starts = starts;
            block = calm.clip != null ? calm.clip.samples / blocks : 0;
            calm.loop = chase.loop = true;
            if (calm.clip != null && chase.clip != null && calm.clip.samples != chase.clip.samples)
            {
                Plugin.Log.LogWarning($"ChaseMusic: {calm.clip.name} has {calm.clip.samples} samples and {chase.clip.name} {chase.clip.samples}: they will not stay together.");
            }
        }

        /// <param name="chased">Somebody is after the listener at this moment.</param>
        /// <param name="place">1 outside, less in the ship, 0 where it is not heard.</param>
        public void Tick(bool chased, float calmVolume, float chaseVolume, float place, float restMin, float restMax)
        {
            var sor = StartOfRound.Instance;
            bool on = calm.clip != null && chase.clip != null && calmVolume > 0f && sor.shipHasLanded && !sor.shipIsLeaving;
            if (on && !(calm.isPlaying && chase.isPlaying))
            {
                double at = AudioSettings.dspTime + 0.2;
                foreach (var s in new[] { calm, chase })
                {
                    s.Stop();
                    s.volume = 0f;
                    s.timeSamples = 0;
                    s.PlayScheduled(at);
                }
            }
            // whoever loses sight of you for a moment does not end it
            hold = on && chased ? 4f : hold - Time.deltaTime;
            bool hot = on && hold > 0f;
            if (hot && !was && chase.volume < 0.01f && block > 0)
            {
                chase.timeSamples = starts[Random.Range(0, starts.Length)] * block + calm.timeSamples % block;
            }
            if (hot)
            {
                // when it is over the calm one comes back at once
                resting = false;
                left = Mathf.Max(left, 60f);
            }
            else if (on && place > 0f && (left -= Time.deltaTime) <= 0f)
            {
                resting = !resting;
                left = resting ? Random.Range(restMin, restMax) : calm.clip.length;
            }
            was = hot;
            Fade(calm, on && !hot && !resting ? calmVolume * place : 0f, calmVolume, place <= 0f ? 1.5f : hot ? 1.2f : resting || !on ? 7f : 5f);
            Fade(chase, hot ? chaseVolume * place : 0f, chaseVolume, place <= 0f ? 1.5f : hot ? 1.2f : 7f);
            if (!on && calm.isPlaying && calm.volume <= 0.001f && chase.volume <= 0.001f)
            {
                calm.Stop();
                chase.Stop();
            }
        }

        private static void Fade(AudioSource s, float to, float full, float seconds) =>
            s.volume = Mathf.MoveTowards(s.volume, Mathf.Clamp01(to), Time.deltaTime * Mathf.Max(full, 0.05f) / seconds);

        /// <summary>"off" = how far the two are from beating together, in milliseconds.</summary>
        public string Debug()
        {
            float off = block == 0 ? 0f : Mathf.Repeat(chase.timeSamples - calm.timeSamples + block * 0.5f, block) - block * 0.5f;
            return $"music {(was ? "CHASE" : resting ? "rest" : "calm")} left {left:0} hold {Mathf.Max(0f, hold):0.0} calm {calm.volume:0.000}/{calm.time:0.0} chase {chase.volume:0.000}/{chase.time:0.0} off {off / 44.1f:0} ms";
        }
    }
}

using UnityEngine;

namespace BowserMod.Company
{
    /// <summary>
    /// Sirene de invasão gerada na hora (nenhum som do jogo soa assim): o "lamento" de sirene eletromecânica que sobe
    /// e desce, com timbre de rotor (fundamental + harmônicos ímpares, um pouco de aspereza), em laço perfeito.
    /// A frequência é fc - fa*cos(2πt/T): a integral num período dá fc*T ciclos inteiros, então a emenda do laço
    /// não estala.
    /// </summary>
    internal static class Siren
    {
        private static AudioClip wail;

        public static AudioClip Wail
        {
            get
            {
                if (wail == null)
                {
                    wail = Make();
                }
                return wail;
            }
        }

        private static AudioClip Make()
        {
            const int rate = 44100;
            const float period = 4f;       // sobe 2 s, desce 2 s
            const float fc = 560f, fa = 300f;   // 260 Hz .. 860 Hz
            int n = Mathf.RoundToInt(rate * period);
            var data = new float[n];
            double phase = 0.0;
            float peak = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)rate;
                float f = fc - fa * Mathf.Cos(2f * Mathf.PI * t / period);
                phase += f / rate;
                float p = (float)(phase - System.Math.Floor(phase)) * 2f * Mathf.PI;
                // rotor: fundamental forte, ímpares caindo (meio quadrado), um leve 2º harmônico para encorpar
                float s = Mathf.Sin(p) + 0.38f * Mathf.Sin(3f * p) + 0.18f * Mathf.Sin(5f * p) + 0.08f * Mathf.Sin(7f * p) + 0.12f * Mathf.Sin(2f * p);
                // satura um pouco (alto-falante de corneta velho)
                s = (float)System.Math.Tanh(s * 1.4f);
                // o volume acompanha a subida (sirene "abre" no agudo)
                float env = 0.75f + 0.25f * (0.5f - 0.5f * Mathf.Cos(2f * Mathf.PI * t / period));
                data[i] = s * env;
                peak = Mathf.Max(peak, Mathf.Abs(data[i]));
            }
            float norm = peak > 0f ? 0.85f / peak : 1f;
            for (int i = 0; i < n; i++)
            {
                data[i] *= norm;
            }
            var clip = AudioClip.Create("BowserMod.IntruderSiren", n, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}

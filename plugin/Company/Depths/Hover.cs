using UnityEngine;

namespace BowserMod.Company
{
    /// <summary>
    /// Movimento lento e só visual (cada cliente anima o seu, nada vai pela rede): objetos flutuando na coluna de
    /// gravidade (sobe e desce, gira, dá a volta no eixo), a espiral do campo girando, a sombra que passa atrás do
    /// vidro do salão da entidade. Tudo devagar e contínuo (nada pisca).
    /// </summary>
    internal class Hover : MonoBehaviour
    {
        /// <summary>Posição de repouso (espaço do pai).</summary>
        public Vector3 Home;
        /// <summary>Sobe e desce: amplitude (m) e período (s).</summary>
        public float BobHeight, BobPeriod = 6f;
        /// <summary>Giro próprio (graus/s) em torno deste eixo.</summary>
        public Vector3 SpinAxis = Vector3.up;
        public float SpinSpeed;
        /// <summary>Volta em torno do eixo vertical que passa por OrbitCenter (graus/s; 0 = sem órbita).</summary>
        public Vector3 OrbitCenter;
        public float OrbitSpeed;
        /// <summary>Vai e volta numa linha (de Home até Home + Sweep), com o período dado (0 = parado).</summary>
        public Vector3 Sweep;
        public float SweepPeriod;
        public float Phase;

        private Quaternion baseRot;

        private void Start()
        {
            baseRot = transform.localRotation;
        }

        private void Update()
        {
            float t = Time.time + Phase;
            var p = Home;
            if (OrbitSpeed != 0f)
            {
                p = OrbitCenter + Quaternion.Euler(0f, t * OrbitSpeed, 0f) * (Home - OrbitCenter);
            }
            if (BobHeight > 0f && BobPeriod > 0.1f)
            {
                p += Vector3.up * (Mathf.Sin(t * Mathf.PI * 2f / BobPeriod) * BobHeight);
            }
            if (SweepPeriod > 0.1f)
            {
                p += Sweep * (0.5f - 0.5f * Mathf.Cos(t * Mathf.PI * 2f / SweepPeriod));
            }
            transform.localPosition = p;
            if (SpinSpeed != 0f)
            {
                transform.localRotation = baseRot * Quaternion.AngleAxis(t * SpinSpeed, SpinAxis);
            }
        }
    }
}

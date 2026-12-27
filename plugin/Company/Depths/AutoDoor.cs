using UnityEngine;

namespace BowserMod.Company
{
    /// <summary>
    /// Porta de correr que abre sozinha quando alguém (vivo) chega perto e fecha quando a pessoa sai: as portas das
    /// salinhas das profundezas (entrevista, enfermagem, quarentena, contenção). Cada cliente decide pela posição de
    /// todos os jogadores (que ele já recebe), então abre igual para todo mundo sem mensagem de rede.
    /// </summary>
    internal class AutoDoor : MonoBehaviour
    {
        public Vector3 Closed, Open;
        /// <summary>Meio do vão da porta, no espaço do pai (a distância é medida até aqui).</summary>
        public Vector3 Center;
        public float Range = 2.6f;
        private float t;
        private bool wasOpen;
        private AudioSource audioSource;
        private AudioClip clip;
        private float nextCheck;
        private bool near;

        private void Start()
        {
            clip = DrillFx.FirstClip("ShipDoorOpenPressurize", "VentOpen1", "DoorUnlock");
            audioSource = DrillFx.Source(transform, transform.position, 14f, false);
        }

        private void Update()
        {
            if (Time.time >= nextCheck)
            {
                nextCheck = Time.time + 0.15f;
                near = false;
                var sor = StartOfRound.Instance;
                var parent = transform.parent;
                if (sor != null && parent != null)
                {
                    var center = parent.TransformPoint(Center);
                    foreach (var p in sor.allPlayerScripts)
                    {
                        if (p != null && p.isPlayerControlled && !p.isPlayerDead && (p.transform.position - center).sqrMagnitude < Range * Range)
                        {
                            near = true;
                            break;
                        }
                    }
                }
            }
            t = Mathf.MoveTowards(t, near ? 1f : 0f, Time.deltaTime / 0.55f);
            transform.localPosition = Vector3.Lerp(Closed, Open, Mathf.SmoothStep(0f, 1f, t));
            if (near != wasOpen)
            {
                wasOpen = near;
                DrillFx.Once(audioSource, clip, 0.45f);
            }
        }
    }
}

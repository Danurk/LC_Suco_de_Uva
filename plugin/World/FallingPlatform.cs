using BowserMod.Assets;
using UnityEngine;

namespace BowserMod.World
{
    /// <summary>
    /// Pedaço da arena do Bowser in the Sky (bhvFallingBowserPlatform). O host decide quando cai
    /// (BowserAI) e avisa; a queda em si é igual em todo cliente: sobe um pouco tremendo por
    /// 22 frames e depois despenca com gravidade -4, sumindo depois de 300 frames.
    /// </summary>
    internal class FallingPlatform : MonoBehaviour
    {
        public int Index; // 1 a 10, como o BPARAM2 do original

        private Collider[] colliders;
        private Vector3 restPosition;
        private bool falling;
        private int timer;
        private float y;
        private float velY;
        private float accumulator;

        public bool Fallen => falling;

        public static FallingPlatform Attach(GameObject piece, int index)
        {
            var body = piece.AddComponent<Rigidbody>();
            body.isKinematic = true;
            var p = piece.AddComponent<FallingPlatform>();
            p.Index = index;
            p.restPosition = piece.transform.position;
            p.colliders = piece.GetComponentsInChildren<Collider>(true);
            return p;
        }

        public bool Owns(Collider col)
        {
            foreach (var c in colliders)
            {
                if (c == col)
                {
                    return true;
                }
            }
            return false;
        }

        public void ResetPiece()
        {
            falling = false;
            timer = 0;
            y = 0f;
            velY = 0f;
            transform.position = restPosition;
            gameObject.SetActive(true);
        }

        public void StartFall()
        {
            if (falling)
            {
                return;
            }
            falling = true;
            timer = 0;
            y = 0f;
            accumulator = 0f;
        }

        private void Update()
        {
            if (!falling)
            {
                return;
            }
            accumulator += Time.deltaTime;
            while (accumulator >= 1f / Sm64Space.FrameRate)
            {
                accumulator -= 1f / Sm64Space.FrameRate;
                Tick();
            }
            transform.position = restPosition + Vector3.up * (y * Sm64Space.Scale);
        }

        private void Tick()
        {
            if (timer == 0 || timer == 22)
            {
                ModAudio.PlayAt("platform_fall", Center, 1f, 10f, 120f);
            }
            if (timer < 22)
            {
                velY = 8f;
                // SHAKE_ENV_FALLING_BITS_PLAT
                if (timer % 8 == 0 && ArenaManager.LocalPlayerInArena())
                {
                    HUDManager.Instance.ShakeCamera(ScreenShakeType.Small);
                }
            }
            else
            {
                velY = Mathf.Max(velY - 4f, -75f);
            }
            y += velY;
            timer++;
            if (timer > 300)
            {
                falling = true;
                gameObject.SetActive(false);
            }
        }

        private Vector3 Center
        {
            get
            {
                var b = new Bounds(transform.position, Vector3.zero);
                foreach (var r in GetComponentsInChildren<Renderer>())
                {
                    b.Encapsulate(r.bounds);
                }
                return b.center;
            }
        }
    }
}

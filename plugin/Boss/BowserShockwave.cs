using BowserMod.Assets;
using BowserMod.World;
using UnityEngine;

namespace BowserMod.Boss
{
    /// <summary>
    /// Onda de choque do Bowser in the Sky (bhv_bowser_shock_wave_loop): dois anéis que crescem
    /// a partir de onde ele pousou. Quem está no chão dentro de um dos anéis toma dano; quem está
    /// no ar passa por cima. Cada cliente testa só o próprio jogador.
    /// </summary>
    internal class BowserShockwave : MonoBehaviour
    {
        /// <summary>sBowserShockwaveHitPoints: os anéis vão de 1,9 a 2,4 e de 4,0 a 4,8 vezes a escala.</summary>
        private static readonly float[] HitPoints = { 1.9f, 2.4f, 4.0f, 4.8f };
        private const int FadeFrames = 70;

        private Vector3 center;
        private GameObject model;
        private Material[] materials;
        private int timer;
        private int opacity = 255;
        private float accumulator;
        private bool hitLocal;

        public static void Spawn(Vector3 smCenter, Transform parent)
        {
            var go = new GameObject("BowserMod.Shockwave");
            go.transform.SetParent(parent, false);
            var w = go.AddComponent<BowserShockwave>();
            w.center = smCenter;
            w.model = ModAssets.ShockWave.Spawn(Sm64Space.ToWorld(smCenter) + Vector3.up * 0.05f, Quaternion.identity, 0.001f, go.transform);
            var renderers = w.model.GetComponentsInChildren<Renderer>();
            w.materials = new Material[0];
            foreach (var r in renderers)
            {
                // cópias para mudar a transparência só desta onda
                var mats = r.materials;
                var all = new Material[w.materials.Length + mats.Length];
                w.materials.CopyTo(all, 0);
                mats.CopyTo(all, w.materials.Length);
                w.materials = all;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
        }

        private void Update()
        {
            accumulator += Time.deltaTime;
            while (accumulator >= 1f / Sm64Space.FrameRate)
            {
                accumulator -= 1f / Sm64Space.FrameRate;
                timer++;
                if (timer % 3 != 0)
                {
                    opacity--;
                }
                if (timer > FadeFrames)
                {
                    opacity -= 5;
                }
                if (opacity <= 0)
                {
                    Destroy(gameObject);
                    return;
                }
                CheckLocalPlayer();
            }
            float scale = timer * 10f;
            model.transform.localScale = Vector3.one * (Sm64Space.ModelScale * Mathf.Max(0.01f, scale));
            foreach (var m in materials)
            {
                if (m.HasProperty("_BaseColor"))
                {
                    var c = m.GetColor("_BaseColor");
                    c.a = opacity / 255f;
                    m.SetColor("_BaseColor", c);
                }
            }
        }

        private void CheckLocalPlayer()
        {
            var p = PlayerWarp.Local;
            if (hitLocal || timer >= FadeFrames || p == null || p.isPlayerDead || !Sm64Space.IsInArena(p.transform.position)
                || !p.thisController.isGrounded)
            {
                return;
            }
            float scale = timer * 10f;
            var ps = Sm64Space.ToSm64(p.transform.position);
            float dist = Vector3.Distance(ps, center);
            bool inner = dist > scale * HitPoints[0] && dist < scale * HitPoints[1];
            bool outer = dist > scale * HitPoints[2] && dist < scale * HitPoints[3];
            if (!inner && !outer)
            {
                return;
            }
            // INT_STATUS_MARIO_SHOCKWAVE: dano e empurrão para fora
            hitLocal = true;
            p.DamagePlayer(ModConfig.ShockwaveDamage.Value, causeOfDeath: CauseOfDeath.Blast);
            var away = Sm64Space.ToWorld(ps) - Sm64Space.ToWorld(center);
            away.y = 0f;
            p.externalForceAutoFade += away.normalized * 10f + Vector3.up * 5f;
            HUDManager.Instance.ShakeCamera(ScreenShakeType.Small);
        }

        private void OnDestroy()
        {
            if (materials != null)
            {
                foreach (var m in materials)
                {
                    Destroy(m);
                }
            }
        }
    }
}

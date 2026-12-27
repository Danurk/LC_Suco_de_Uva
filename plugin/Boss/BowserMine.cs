using BowserMod.Assets;
using BowserMod.World;
using UnityEngine;

namespace BowserMod.Boss
{
    /// <summary>Bomba da borda da arena (bhvBowserBomb). Explode quando o Bowser é arremessado nela.</summary>
    internal class BowserMine : MonoBehaviour
    {
        public int Index;
        public Vector3 SmPosition;
        public bool Exploded { get; private set; }

        private GameObject model;

        public static BowserMine Create(Vector3 smPos, Transform parent, int index)
        {
            var go = new GameObject("BowserMod.Mine" + index);
            go.transform.SetParent(parent, false);
            go.transform.position = Sm64Space.ToWorld(smPos);
            var mine = go.AddComponent<BowserMine>();
            mine.Index = index;
            mine.SmPosition = smPos;
            mine.model = ModAssets.Bomb.Spawn(go.transform.position, Quaternion.identity, Sm64Space.ModelScale, go.transform);
            Billboard.AddTo(mine.model.transform);
            return mine;
        }

        public void ResetMine()
        {
            Exploded = false;
            model.SetActive(true);
        }

        public void Explode()
        {
            if (Exploded)
            {
                return;
            }
            Exploded = true;
            model.SetActive(false);
            ModAudio.PlayAt("bomb_explosion", transform.position, 1f, 8f, 120f);
            SpawnGameExplosionVisual();
            BigFlameEffect.Spawn(transform.position);

            // set_camera_shake_from_point(SHAKE_POS_LARGE): treme mais perto da bomba
            var p = PlayerWarp.Local;
            if (p != null && !p.isPlayerDead)
            {
                float d = Vector3.Distance(p.transform.position, transform.position);
                if (d < 20f)
                {
                    HUDManager.Instance.ShakeCamera(ScreenShakeType.Big);
                }
                else if (d < 45f)
                {
                    HUDManager.Instance.ShakeCamera(ScreenShakeType.Small);
                }
            }
        }

        /// <summary>A explosão visual do jogo (a mesma da mina), sem o som dela e sem dano.</summary>
        private void SpawnGameExplosionVisual()
        {
            var prefab = StartOfRound.Instance != null ? StartOfRound.Instance.explosionPrefab : null;
            if (prefab == null)
            {
                return;
            }
            bool wasActive = prefab.activeSelf;
            prefab.SetActive(false);
            var fx = Instantiate(prefab, transform.position, Quaternion.Euler(-90f, 0f, 0f), transform.parent);
            prefab.SetActive(wasActive);
            foreach (var src in fx.GetComponentsInChildren<AudioSource>(true))
            {
                src.mute = true;
            }
            fx.SetActive(true);
            Destroy(fx, 10f);
        }
    }

    /// <summary>Animação das chamas grandes da explosão (MODEL_BOWSER_FLAMES), como billboard.</summary>
    internal class BigFlameEffect : MonoBehaviour
    {
        private Material material;
        private float time;

        public static void Spawn(Vector3 position)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Destroy(go.GetComponent<Collider>());
            go.name = "BowserMod.BigFlame";
            go.transform.position = position + Vector3.up * 2f;
            go.transform.localScale = Vector3.one * 9f;
            var fx = go.AddComponent<BigFlameEffect>();
            fx.material = MaterialFactory.CreateUnlitTransparent("big_flame", ModAssets.BigFlameFrames[0], new Color(3f, 3f, 3f, 1f), additive: true);
            go.GetComponent<MeshRenderer>().sharedMaterial = fx.material;
        }

        private void Update()
        {
            time += Time.deltaTime;
            int frame = (int)(time * 15f);
            if (frame >= ModAssets.BigFlameFrames.Length)
            {
                Destroy(material);
                Destroy(gameObject);
                return;
            }
            material.SetTexture("_UnlitColorMap", ModAssets.BigFlameFrames[frame]);
            var cam = StartOfRound.Instance != null ? StartOfRound.Instance.activeCamera : Camera.main;
            if (cam != null)
            {
                transform.rotation = Quaternion.LookRotation(cam.transform.forward, cam.transform.up);
            }
        }
    }
}

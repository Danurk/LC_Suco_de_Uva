using UnityEngine;
using UnityEngine.UI;

namespace BowserMod.Company
{
    /// <summary>Tela preta por cima de tudo (a viagem do elevador). Só o jogador local; some sozinha.</summary>
    internal class ScreenFade : MonoBehaviour
    {
        private static ScreenFade instance;
        private Image image;
        private float alpha, target, speed = 1f;

        private static ScreenFade Get()
        {
            if (instance != null)
            {
                return instance;
            }
            var go = new GameObject("BowserMod.ScreenFade");
            DontDestroyOnLoad(go);
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 400;
            instance = go.AddComponent<ScreenFade>();
            var img = new GameObject("Black", typeof(RectTransform)).AddComponent<Image>();
            img.transform.SetParent(go.transform, false);
            var rt = img.rectTransform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            img.color = new Color(0f, 0f, 0f, 0f);
            img.raycastTarget = false;
            instance.image = img;
            return instance;
        }

        /// <summary>Escurece (1) ou clareia (0) em <paramref name="seconds"/>.</summary>
        public static void To(float alpha, float seconds)
        {
            var f = Get();
            f.target = Mathf.Clamp01(alpha);
            f.speed = seconds <= 0.01f ? 1000f : 1f / seconds;
        }

        private void Update()
        {
            alpha = Mathf.MoveTowards(alpha, target, speed * Time.deltaTime);
            image.color = new Color(0f, 0f, 0f, alpha);
            image.enabled = alpha > 0.001f;
        }
    }
}

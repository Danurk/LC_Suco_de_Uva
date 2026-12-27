using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace BowserMod.Leon
{
    /// <summary>
    /// HUD do Leon (só enquanto ele está vestido): o medidor de vida do RE4 com a munição da arma na mão
    /// (Re4Meter, peças e lógica do jogo original) no canto inferior direito, e no centro o aviso da ação
    /// de contexto ("[E] Kick", "[Space] Jump"). A vida do Lethal (0-100) vira a do RE4 (0-1200).
    /// </summary>
    internal class LeonHud : MonoBehaviour
    {
        // a tela do RE4 tem 480 de altura; o canvas usa 1080
        private const float Re4Scale = 1080f / 480f;
        // Punisher: ícone de bala de pistola (dispBulletIconMarkNo, armas 1-6)
        private const int HandgunBulletMark = 0x31;
        // Shotgun: cartucho (armas 7, 8, 0x21)
        private const int ShotgunBulletMark = 0x37;

        public int Health = 100;
        public int Ammo;
        public LeonWeapon Weapon;
        /// <summary>Munição na tela (o RE4 esconde com a faca).</summary>
        public bool ShowAmmo = true;
        /// <summary>Ação de contexto na tela ("[E] Kick", "[Space] Jump"); null esconde.</summary>
        public string Prompt;

        private RectTransform root;
        private Re4Meter meter;
        private TextMeshProUGUI prompt;

        private void Start()
        {
            var canvasGo = new GameObject("BowserMod.LeonHud");
            canvasGo.transform.SetParent(transform, false);
            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 200;
            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 1f;

            // origem da tela do RE4 a 320 da borda direita, no meio da altura: o medidor fica no canto como no jogo
            root = new GameObject("Re4Screen", typeof(RectTransform)).GetComponent<RectTransform>();
            root.SetParent(canvasGo.transform, false);
            root.anchorMin = root.anchorMax = new Vector2(1f, 0.5f);
            root.pivot = new Vector2(0.5f, 0.5f);
            root.sizeDelta = Vector2.zero;
            root.anchoredPosition = new Vector2(-320f * Re4Scale, 0f);
            root.localScale = Vector3.one * Re4Scale;
            meter = Re4Meter.Create(root, HandgunBulletMark, ShotgunBulletMark);

            prompt = new GameObject("Prompt", typeof(RectTransform)).AddComponent<TextMeshProUGUI>();
            prompt.transform.SetParent(canvasGo.transform, false);
            if (HUDManager.Instance != null && HUDManager.Instance.chatText != null)
            {
                prompt.font = HUDManager.Instance.chatText.font;
            }
            prompt.fontSize = 34f;
            prompt.alignment = TextAlignmentOptions.Center;
            prompt.raycastTarget = false;
            var pr = prompt.rectTransform;
            pr.anchorMin = pr.anchorMax = new Vector2(0.5f, 0.35f);
            pr.sizeDelta = new Vector2(600f, 80f);
            pr.anchoredPosition = Vector2.zero;
        }

        private void LateUpdate()
        {
            if (root == null)
            {
                return;
            }
            var leon = LeonPlayer.Local;
            var p = leon != null ? leon.Player : null;
            bool show = p != null && !p.inTerminalMenu && !p.quickMenuManager.isMenuOpen;
            if (root.gameObject.activeSelf != show)
            {
                root.gameObject.SetActive(show);
            }
            prompt.gameObject.SetActive(show && Prompt != null);
            if (Prompt != null && prompt.text != Prompt)
            {
                prompt.text = Prompt;
            }
            if (show && meter != null)
            {
                meter.SetBulletMark(Weapon == LeonWeapon.Shotgun ? ShotgunBulletMark : HandgunBulletMark);
                meter.Update(Mathf.Clamp(Health, 0, 100) * (Re4Meter.StartLife / 100f), Ammo, ShowAmmo);
            }
        }
    }
}

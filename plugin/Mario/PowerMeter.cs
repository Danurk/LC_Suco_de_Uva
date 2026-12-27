using System.IO;
using BowserMod.Assets;
using UnityEngine;

namespace BowserMod.Mario
{
    /// <summary>
    /// O medidor de energia do SM64 (8 fatias) no canto superior direito, com a animação do hud.c:
    /// ao perder vida aparece mais baixo, depois de 1,5 s sobe para o lugar, e some 1,5 s depois de
    /// encher de novo. Coordenadas do N64 (tela de 240 de altura, y para cima) a 30 quadros por segundo.
    /// </summary>
    internal class PowerMeter : MonoBehaviour
    {
        private enum Anim { Hidden, Emphasized, Deemphasizing, Visible, Hiding }

        private static readonly string[] SegmentFiles =
        {
            "one_segment", "two_segments", "three_segments", "four_segments",
            "five_segments", "six_segments", "seven_segments", "full",
        };

        /// <summary>Tamanho em relação ao original (no N64 o medidor ocupa mais de 1/4 da altura da tela).</summary>
        private const float Size = 0.6f;

        private static Texture2D left, right;
        private static Texture2D[] segments;
        private static bool loadFailed;

        /// <summary>Fatias atuais (0-8), atualizadas pelo MarioPlayer.</summary>
        public int Wedges = 8;

        private Anim anim = Anim.Hidden;
        private float y;
        private int visibleTimer;
        private int storedWedges = 8;
        private float accumulator;

        private void Update()
        {
            accumulator += Time.deltaTime;
            int guard = 0;
            while (accumulator >= 1f / 30f && guard++ < 4)
            {
                accumulator -= 1f / 30f;
                Step();
            }
            if (guard >= 4)
            {
                accumulator = 0f;
            }
        }

        /// <summary>render_hud_power_meter + handle_power_meter_actions.</summary>
        private void Step()
        {
            int w = Mathf.Clamp(Wedges, 0, 8);
            if (anim != Anim.Hiding)
            {
                if (w < 8 && storedWedges == 8 && anim == Anim.Hidden)
                {
                    anim = Anim.Emphasized;
                    y = 166f;
                }
                if (w == 8 && storedWedges == 7)
                {
                    visibleTimer = 0;
                }
                if (w == 8 && visibleTimer > 45)
                {
                    anim = Anim.Hiding;
                }
                // vestiu um boné já gasto: mostra direto
                if (w < 8 && anim == Anim.Hidden)
                {
                    anim = Anim.Emphasized;
                    y = 166f;
                }
                storedWedges = w;
            }
            switch (anim)
            {
                case Anim.Hidden:
                    return;
                case Anim.Emphasized:
                    if (visibleTimer == 45)
                    {
                        anim = Anim.Deemphasizing;
                    }
                    break;
                case Anim.Deemphasizing:
                    y += y > 195f ? 1f : y > 190f ? 2f : y > 180f ? 3f : 5f;
                    if (y > 200f)
                    {
                        y = 200f;
                        anim = Anim.Visible;
                    }
                    break;
                case Anim.Hiding:
                    y += 20f;
                    if (y > 300f)
                    {
                        anim = Anim.Hidden;
                        visibleTimer = 0;
                        return;
                    }
                    break;
            }
            visibleTimer++;
        }

        private RectTransform root;
        private UnityEngine.UI.RawImage segment;

        /// <summary>Canvas próprio por cima da HUD do jogo (o jogo não usa IMGUI).</summary>
        private void Start()
        {
            if (!Load())
            {
                return;
            }
            var canvasGo = new GameObject("BowserMod.PowerMeter");
            canvasGo.transform.SetParent(transform, false);
            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 200;
            root = new GameObject("Meter", typeof(RectTransform)).GetComponent<RectTransform>();
            root.SetParent(canvasGo.transform, false);
            root.anchorMin = root.anchorMax = new Vector2(1f, 1f);
            root.pivot = new Vector2(0.5f, 0.5f);
            Image(root, left, new Vector2(-16f, 0f), new Vector2(32f, 64f));
            Image(root, right, new Vector2(16f, 0f), new Vector2(32f, 64f));
            segment = Image(root, segments[7], Vector2.zero, new Vector2(32f, 32f));
            root.gameObject.SetActive(false);
        }

        private static UnityEngine.UI.RawImage Image(RectTransform parent, Texture2D tex, Vector2 pos, Vector2 size)
        {
            var go = new GameObject(tex.name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var img = go.AddComponent<UnityEngine.UI.RawImage>();
            img.texture = tex;
            img.raycastTarget = false;
            img.rectTransform.anchoredPosition = pos;
            img.rectTransform.sizeDelta = size;
            return img;
        }

        private void LateUpdate()
        {
            if (root == null)
            {
                return;
            }
            var p = MarioPlayer.Local != null ? MarioPlayer.Local.Player : null;
            bool show = anim != Anim.Hidden && !(p != null && (p.inTerminalMenu || p.quickMenuManager.isMenuOpen));
            if (root.gameObject.activeSelf != show)
            {
                root.gameObject.SetActive(show);
            }
            if (!show)
            {
                return;
            }
            // unidades do N64 (tela de 240 de altura) em pixels; o canvas overlay usa pixels
            float u = Screen.height / 240f * Size;
            root.localScale = new Vector3(u, u, 1f);
            root.anchoredPosition = new Vector2(-44f * u, -(240f - y) * u);
            int w = Mathf.Clamp(Wedges, 0, 8);
            segment.enabled = w > 0;
            if (w > 0)
            {
                segment.texture = segments[w - 1];
            }
        }

        private static bool Load()
        {
            if (segments != null)
            {
                return true;
            }
            if (loadFailed)
            {
                return false;
            }
            string dir = Path.Combine(ModAssets.Folder, "textures");
            string Png(string n) => Path.Combine(dir, "power_meter_" + n + ".rgba16.png");
            if (!File.Exists(Png("left_side")) || !File.Exists(Png("full")))
            {
                loadFailed = true;
                Plugin.Log.LogWarning("Power meter textures not found; Mario's health won't be shown.");
                return false;
            }
            left = MaterialFactory.LoadPng(Png("left_side"));
            right = MaterialFactory.LoadPng(Png("right_side"));
            var list = new Texture2D[SegmentFiles.Length];
            for (int i = 0; i < list.Length; i++)
            {
                list[i] = MaterialFactory.LoadPng(Png(SegmentFiles[i]));
            }
            segments = list;
            return true;
        }
    }
}

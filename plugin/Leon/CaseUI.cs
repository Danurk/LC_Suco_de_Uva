using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace BowserMod.Leon
{
    /// <summary>
    /// A tela da maleta (Sscrn/ss_pzzl.cpp, só para o Leon local): a maleta 3D do RE4 com os itens deitados
    /// nela (CaseScene), uma peça "na mão" do cursor que segue o mouse (verde onde cabe, vermelha onde não),
    /// girar com o botão direito.
    /// Abre ao pegar um item (com ele na mão do cursor, como no RE4), com a tecla da maleta, ou com um item
    /// segurado (para guardá-lo). Botão esquerdo pega/encaixa, [E] passa o item para a mão do Leon, [G] larga
    /// no chão, a tecla da maleta / Tab fecha (a peça volta para onde estava; um item do chão fica no chão).
    /// Antes de pegar um item do chão vem a tela "Take" do RE4: o modelo girando com o nome; [E] pega (a
    /// maleta abre com ele no cursor), a tecla da maleta / Tab / [G] deixa no chão.
    /// </summary>
    internal class CaseUI : MonoBehaviour
    {
        private static readonly Color PanelColor = new Color(0.04f, 0.05f, 0.04f, 0.96f);

        private enum Origin
        {
            Board,
            Floor,
            Hand,
        }

        private LeonPlayer leon;
        private CaseBoard board;
        private Canvas canvas;
        private RawImage caseView;
        private CaseScene scene;
        private TextMeshProUGUI title;
        private TextMeshProUGUI info;
        private bool dirty = true;

        private GameObject casePanel;
        private GameObject takePanel;
        private RawImage takeView;
        private TextMeshProUGUI takeName;
        private TextMeshProUGUI takeInfo;
        private ItemIcons.StudioSet takeSet;
        private GrabbableObject takeItem;
        // o modelo gira como no RE4 (graus por segundo)
        private const float TakeSpin = 50f;

        private CaseBoard.Piece hand;
        private Origin origin;
        private int originX, originY;
        private bool originRotated;
        private int handX, handY;
        private int openedFrame;
        private CursorLockMode prevLock;
        private bool prevVisible;

        public bool IsOpen { get; private set; }

        public static CaseUI Create(LeonPlayer leon, CaseBoard board)
        {
            var ui = leon.gameObject.AddComponent<CaseUI>();
            ui.leon = leon;
            ui.board = board;
            ui.Build();
            return ui;
        }

        // ------------------------------------------------------------------
        // Abrir e fechar
        // ------------------------------------------------------------------

        /// <summary>Abre vazia (só olhar/arrumar).</summary>
        public void Open()
        {
            Show(true);
            SetTakeMode(false);
        }

        /// <summary>A tela "Take": o item do chão girando, antes de ir para a maleta.</summary>
        public void OpenTake(GrabbableObject item)
        {
            Show(true);
            takeItem = item;
            var info = ItemIcons.Get(item);
            takeView.rectTransform.localRotation = Quaternion.identity;
            try
            {
                if (info.Flat)
                {
                    throw new System.InvalidOperationException("flat icon");
                }
                takeSet = ItemIcons.StudioSet.Build(item, 512, 512, turntable: true);
                takeSet.SetLumen(info.Lumen);
                takeSet.Camera.enabled = true;
                takeView.texture = takeSet.Target;
                takeView.uvRect = new Rect(0f, 0f, 1f, 1f);
            }
            catch (System.Exception e)
            {
                if (!info.Flat)
                {
                    Plugin.Log.LogWarning($"Leon's case: Take view of {item.itemProperties.itemName} failed ({e.Message}); showing the icon.");
                }
                takeSet = null;
                takeView.texture = info.Texture;
                takeView.uvRect = info.Uv;
            }
            var props = item.itemProperties;
            takeName.text = props.itemName.ToUpperInvariant();
            string value = props.isScrap && item.scrapValue > 0 ? $"${item.scrapValue}   " : "";
            takeInfo.text = $"<color=#9a9>{value}{info.W}x{info.H} blocks</color>\n<size=80%>[E] Take   [{ModConfig.LeonCaseKey.Value}] Leave</size>";
            SetTakeMode(true);
        }

        /// <summary>Abre com um item do chão na mão do cursor (pegar, como no RE4).</summary>
        public void OpenWithPickup(GrabbableObject item)
        {
            Show(true);
            SetTakeMode(false);
            TakeIntoHand(item, Origin.Floor);
        }

        /// <summary>Abre com o item que o Leon segura, para guardá-lo.</summary>
        public void OpenWithHeld(GrabbableObject item)
        {
            Show(true);
            SetTakeMode(false);
            TakeIntoHand(item, Origin.Hand);
        }

        public void Close()
        {
            if (!IsOpen)
            {
                return;
            }
            CancelHand();
            SetTakeMode(false);
            Show(false);
        }

        private bool TakeMode => takePanel != null && takePanel.activeSelf;

        private void SetTakeMode(bool on)
        {
            if (!on)
            {
                takeSet?.Destroy();
                takeSet = null;
                takeItem = null;
            }
            takePanel.SetActive(on);
            casePanel.SetActive(!on);
            scene?.SetActive(IsOpen && !on);
        }

        private void Show(bool on)
        {
            if (IsOpen == on)
            {
                return;
            }
            IsOpen = on;
            canvas.gameObject.SetActive(on);
            if (on)
            {
                if (scene == null)
                {
                    scene = CaseScene.Create(board.Width, board.Height);
                    caseView.texture = scene.Target;
                }
                openedFrame = Time.frameCount;
                prevLock = Cursor.lockState;
                prevVisible = Cursor.visible;
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
                dirty = true;
            }
            else
            {
                Cursor.lockState = prevLock == CursorLockMode.None ? CursorLockMode.Locked : prevLock;
                Cursor.visible = prevVisible;
                takeSet?.Destroy();
                takeSet = null;
                scene?.SetActive(false);
            }
        }

        private void TakeIntoHand(GrabbableObject item, Origin from)
        {
            var icon = ItemIcons.Get(item);
            hand = new CaseBoard.Piece { Item = item, W = icon.W, H = icon.H };
            origin = from;
            BuildHandView();
        }

        /// <summary>Desiste da peça na mão: volta para o lugar dela (da maleta) ou fica onde estava (chão, mão do Leon).</summary>
        private void CancelHand()
        {
            if (hand == null)
            {
                return;
            }
            if (origin == Origin.Board)
            {
                hand.X = originX;
                hand.Y = originY;
                hand.Rotated = originRotated;
                board.Pieces.Add(hand);
            }
            hand = null;
            dirty = true;
            BuildHandView();
        }

        // ------------------------------------------------------------------
        // Laço
        // ------------------------------------------------------------------

        private void Update()
        {
            if (!IsOpen)
            {
                return;
            }
            var p = leon.Player;
            if (p == null || p.isPlayerDead || p.inTerminalMenu || p.quickMenuManager.isMenuOpen)
            {
                Close();
                return;
            }
            // o item do chão sumiu (outro pegou, despawn): esquece
            if (hand != null && origin == Origin.Floor && (hand.Item == null || hand.Item.isHeld || hand.Item.isHeldByEnemy))
            {
                hand = null;
                BuildHandView();
            }
            if (Cursor.lockState != CursorLockMode.None)
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
            var mouse = Mouse.current;
            var kb = Keyboard.current;
            if (mouse == null || kb == null)
            {
                return;
            }
            if (TakeMode)
            {
                TakeUpdate(kb);
                return;
            }
            // o mouse na imagem da maleta → raio na cena 3D → célula da grade (y cresce para baixo)
            var rect = caseView.rectTransform.rect;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(caseView.rectTransform, mouse.position.ReadValue(), null, out var local);
            var viewport = new Vector2((local.x - rect.xMin) / rect.width, (local.y - rect.yMin) / rect.height);
            if (!scene.ViewportToCell(viewport, out float mx, out float my))
            {
                mx = my = -100f;
            }
            int hoverX = Mathf.FloorToInt(mx), hoverY = Mathf.FloorToInt(my);
            var hover = hand == null ? board.At(hoverX, hoverY) : null;

            if (hand != null)
            {
                if (mouse.rightButton.wasPressedThisFrame || kb.rKey.wasPressedThisFrame)
                {
                    hand.Rotated = !hand.Rotated;
                    BuildHandView();
                }
                handX = Mathf.RoundToInt(mx - hand.SizeX / 2f);
                handY = Mathf.RoundToInt(my - hand.SizeY / 2f);
                bool fits = board.Fits(handX, handY, hand.SizeX, hand.SizeY);
                scene.SetHand(hand, handX, handY, fits);
                if (mouse.leftButton.wasPressedThisFrame && fits)
                {
                    Place();
                }
            }
            else if (mouse.leftButton.wasPressedThisFrame && hover != null)
            {
                originX = hover.X;
                originY = hover.Y;
                originRotated = hover.Rotated;
                board.Pieces.Remove(hover);
                hand = hover;
                origin = Origin.Board;
                dirty = true;
                BuildHandView();
            }

            var target = hand ?? hover;
            if (kb.eKey.wasPressedThisFrame && target != null && (hand == null || origin == Origin.Board))
            {
                // passa para a mão do Leon
                if (hand != null)
                {
                    hand = null;
                    BuildHandView();
                }
                else
                {
                    board.Pieces.Remove(target);
                }
                dirty = true;
                if (!leon.HoldFromCase(target))
                {
                    if (target == hand || origin == Origin.Board && target.X != originX)
                    {
                        target.X = originX;
                        target.Y = originY;
                        target.Rotated = originRotated;
                    }
                    board.Pieces.Add(target);
                }
                else
                {
                    Show(false);
                }
            }
            else if (kb.gKey.wasPressedThisFrame && target != null)
            {
                if (hand != null && origin != Origin.Board)
                {
                    // largar o que nem entrou: só desiste
                    CancelHand();
                }
                else
                {
                    if (hand != null)
                    {
                        hand = null;
                        BuildHandView();
                    }
                    else
                    {
                        board.Pieces.Remove(target);
                    }
                    dirty = true;
                    leon.DropFromCase(target.Item);
                }
            }
            else if (Time.frameCount > openedFrame && (kb.tabKey.wasPressedThisFrame || CaseKeyPressed(kb)))
            {
                Close();
                return;
            }

            if (dirty)
            {
                dirty = false;
                RebuildPieces();
            }
            UpdateInfo(target);
        }

        public static bool CaseKeyPressed(Keyboard kb)
        {
            var key = ModConfig.LeonCaseKey.Value;
            return kb != null && key != Key.None && kb[key].wasPressedThisFrame;
        }

        private void TakeUpdate(Keyboard kb)
        {
            if (takeItem == null || takeItem.isHeld || takeItem.isHeldByEnemy || takeItem.deactivated)
            {
                Close();
                return;
            }
            if (takeSet != null)
            {
                takeSet.Root.transform.RotateAround(takeSet.Center, takeSet.Up, TakeSpin * Time.unscaledDeltaTime);
            }
            else
            {
                // ícone chapado (sprite): gira como uma moeda
                takeView.rectTransform.Rotate(0f, TakeSpin * Time.unscaledDeltaTime, 0f, Space.Self);
            }
            if (Time.frameCount <= openedFrame)
            {
                return;
            }
            if (kb.eKey.wasPressedThisFrame)
            {
                var item = takeItem;
                SetTakeMode(false);
                TakeIntoHand(item, Origin.Floor);
                dirty = true;
            }
            else if (kb.tabKey.wasPressedThisFrame || kb.gKey.wasPressedThisFrame || CaseKeyPressed(kb))
            {
                Close();
            }
        }

        private void Place()
        {
            var piece = hand;
            piece.X = handX;
            piece.Y = handY;
            hand = null;
            BuildHandView();
            board.Pieces.Add(piece);
            dirty = true;
            switch (origin)
            {
                case Origin.Floor:
                    leon.PickUpIntoCase(piece);
                    // como no RE4: pegou, a maleta fecha
                    Show(false);
                    break;
                case Origin.Hand:
                    LeonCase.SendStash(leon.Player, piece.Item);
                    break;
            }
        }

        private void UpdateInfo(CaseBoard.Piece target)
        {
            string text;
            if (target != null && target.Item != null)
            {
                var props = target.Item.itemProperties;
                string value = props.isScrap && target.Item.scrapValue > 0 ? $"   ${target.Item.scrapValue}" : "";
                text = $"<b>{props.itemName}</b>{value}   <color=#9a9>{target.W}x{target.H}</color>";
            }
            else
            {
                text = $"<color=#9a9>{board.FreeCells()} free blocks</color>";
            }
            string keys = hand != null
                ? (origin == Origin.Board ? $"[LMB] Place   [RMB] Rotate   [E] Hold   [G] Drop   [{ModConfig.LeonCaseKey.Value}] Back" : $"[LMB] Place   [RMB] Rotate   [{ModConfig.LeonCaseKey.Value}] Cancel")
                : $"[LMB] Move   [E] Hold   [G] Drop   [{ModConfig.LeonCaseKey.Value}] Close";
            info.text = text + "\n<size=70%><color=#bbb>" + keys + "</color></size>";
        }

        // ------------------------------------------------------------------
        // Desenho
        // ------------------------------------------------------------------

        private void Build()
        {
            var canvasGo = new GameObject("BowserMod.LeonCase");
            canvasGo.transform.SetParent(transform, false);
            canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 250;
            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 1f;

            var dim = NewImage("Dim", canvasGo.transform, new Color(0f, 0f, 0f, 0.55f));
            Stretch(dim.rectTransform);

            // a imagem da maleta (4:3) e o painel em volta
            const float gw = 1040f, gh = 780f;
            var panel = NewImage("Panel", canvasGo.transform, PanelColor);
            panel.rectTransform.sizeDelta = new Vector2(gw + 48f, gh + 150f);
            dim.color = new Color(0f, 0f, 0f, 0.8f);
            var outline = panel.gameObject.AddComponent<Outline>();
            outline.effectColor = new Color(0.55f, 0.48f, 0.3f, 0.9f);
            outline.effectDistance = new Vector2(3f, -3f);
            casePanel = panel.gameObject;

            title = NewText("Title", panel.transform, 30f, TextAlignmentOptions.TopLeft);
            title.text = "ATTACHÉ CASE";
            title.color = new Color(0.85f, 0.78f, 0.55f);
            var tr = title.rectTransform;
            tr.anchorMin = tr.anchorMax = new Vector2(0f, 1f);
            tr.pivot = new Vector2(0f, 1f);
            tr.anchoredPosition = new Vector2(24f, -14f);
            tr.sizeDelta = new Vector2(gw, 40f);

            // a maleta 3D (CaseScene), 4:3 como a tela do RE4
            caseView = new GameObject("CaseView", typeof(RectTransform)).AddComponent<RawImage>();
            caseView.raycastTarget = false;
            var cv = caseView.rectTransform;
            cv.SetParent(panel.transform, false);
            cv.anchorMin = cv.anchorMax = new Vector2(0.5f, 1f);
            cv.pivot = new Vector2(0.5f, 1f);
            cv.anchoredPosition = new Vector2(0f, -56f);
            cv.sizeDelta = new Vector2(gw, gh);

            info = NewText("Info", panel.transform, 26f, TextAlignmentOptions.TopLeft);
            var ir = info.rectTransform;
            ir.anchorMin = ir.anchorMax = new Vector2(0f, 0f);
            ir.pivot = new Vector2(0f, 0f);
            ir.anchoredPosition = new Vector2(24f, 12f);
            ir.sizeDelta = new Vector2(gw, 76f);
            info.richText = true;

            // tela "Take": o item girando no meio, o nome em cima, valor/tamanho e as teclas embaixo
            var take = NewImage("Take", canvasGo.transform, PanelColor);
            take.rectTransform.sizeDelta = new Vector2(560f, 640f);
            var takeOutline = take.gameObject.AddComponent<Outline>();
            takeOutline.effectColor = new Color(0.55f, 0.48f, 0.3f, 0.9f);
            takeOutline.effectDistance = new Vector2(3f, -3f);
            takePanel = take.gameObject;
            takeName = NewText("Name", take.transform, 34f, TextAlignmentOptions.Top);
            takeName.color = new Color(0.85f, 0.78f, 0.55f);
            var nr = takeName.rectTransform;
            nr.anchorMin = nr.anchorMax = new Vector2(0.5f, 1f);
            nr.pivot = new Vector2(0.5f, 1f);
            nr.anchoredPosition = new Vector2(0f, -16f);
            nr.sizeDelta = new Vector2(520f, 44f);
            takeView = new GameObject("View", typeof(RectTransform)).AddComponent<RawImage>();
            takeView.raycastTarget = false;
            var vr = takeView.rectTransform;
            vr.SetParent(take.transform, false);
            vr.anchorMin = vr.anchorMax = new Vector2(0.5f, 0.5f);
            vr.anchoredPosition = new Vector2(0f, 10f);
            vr.sizeDelta = new Vector2(460f, 460f);
            takeInfo = NewText("Info", take.transform, 28f, TextAlignmentOptions.Bottom);
            takeInfo.richText = true;
            var tir = takeInfo.rectTransform;
            tir.anchorMin = tir.anchorMax = new Vector2(0.5f, 0f);
            tir.pivot = new Vector2(0.5f, 0f);
            tir.anchoredPosition = new Vector2(0f, 14f);
            tir.sizeDelta = new Vector2(520f, 80f);
            takePanel.SetActive(false);

            canvasGo.SetActive(false);
        }

        private void RebuildPieces()
        {
            scene?.Sync(board.Pieces);
        }

        private void BuildHandView()
        {
            if (hand == null)
            {
                scene?.SetHand(null, 0, 0, false);
            }
        }

        private static Image NewImage(string name, Transform parent, Color color)
        {
            var img = new GameObject(name, typeof(RectTransform)).AddComponent<Image>();
            img.transform.SetParent(parent, false);
            img.color = color;
            img.raycastTarget = false;
            return img;
        }

        private static TextMeshProUGUI NewText(string name, Transform parent, float size, TextAlignmentOptions align)
        {
            var t = new GameObject(name, typeof(RectTransform)).AddComponent<TextMeshProUGUI>();
            t.transform.SetParent(parent, false);
            if (HUDManager.Instance != null && HUDManager.Instance.chatText != null)
            {
                t.font = HUDManager.Instance.chatText.font;
            }
            t.fontSize = size;
            t.alignment = align;
            t.raycastTarget = false;
            return t;
        }

        private static void TopLeft(RectTransform rt, float x, float y, float w, float h)
        {
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, -y);
            rt.sizeDelta = new Vector2(w, h);
        }

        private static void Stretch(RectTransform rt, float inset = 0f)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(inset, inset);
            rt.offsetMax = new Vector2(-inset, -inset);
        }

        private void OnDestroy()
        {
            takeSet?.Destroy();
            scene?.Destroy();
            if (IsOpen)
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
        }
    }
}

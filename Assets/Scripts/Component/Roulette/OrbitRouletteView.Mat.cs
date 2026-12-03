using System;
using SpaceCasino.UI;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace SpaceCasino.Casino
{
    public sealed partial class OrbitRouletteView
    {
        const int Columns = 12;
        const int CellWidth = 50;
        const int CellHeight = 92;
        const int NumberHeight = 3 * CellHeight;
        const int BoardWidth = (Columns + 1) * CellWidth;
        const int BoardHeight = 376;
        const int RedIndex = OrbitRouletteRules.PocketCount;
        const int BlackIndex = RedIndex + 1;
        static readonly Color s_GridLine = new(.87f, .82f, .64f, .85f);
        static readonly Color s_Amber = new(1f, .72f, .34f);

        internal RectTransform Mat { get; private set; }
        Canvas m_MatCanvas;
        CanvasGroup m_MatInput;
        GraphicRaycaster m_MatRaycaster;
        RectTransform m_Aim, m_Chip, m_BonusMark;
        TextMeshProUGUI m_ChipAmount;
        readonly Button[] m_Cells = new Button[BlackIndex + 1];
        Button[] m_BetControls;
        bool m_MatFocused;

        void BuildMat()
        {
            var root = new GameObject("OrbitBettingMat", typeof(RectTransform), typeof(Canvas), typeof(CanvasGroup),
                typeof(GraphicRaycaster));
            Mat = (RectTransform)root.transform;
            Mat.SetParent(transform, false);
            Mat.sizeDelta = new Vector2(BoardWidth, BoardHeight);
            // 卓モデルの傾斜に合わせ、文字と枠を布の面より少し上に置く。
            Mat.localPosition = new Vector3(.22f, .3685f, -.012f);
            Mat.localRotation = Quaternion.LookRotation(new Vector3(-.093f, -1f, .026f), new Vector3(0f, .026f, 1f));
            Mat.localScale = Vector3.one * .0006f;
            root.TryGetComponent(out m_MatCanvas);
            m_MatCanvas.renderMode = RenderMode.WorldSpace;
            root.TryGetComponent(out m_MatInput);
            root.TryGetComponent(out m_MatRaycaster);

            m_Cells[0] = MakeCell(BettingDividend._0, "0", 0, 0, CellWidth, NumberHeight, new Color(.08f, .24f, .13f, .8f));
            for (int number = 1; number < OrbitRouletteRules.PocketCount; number++)
            {
                int slot = number - 1;
                m_Cells[number] = MakeCell((BettingDividend)number, number.ToString(), (1 + slot % Columns) * CellWidth,
                    slot / Columns * CellHeight, CellWidth, CellHeight, new Color(.04f, .12f, .09f, .45f));
            }
            const int colorWidth = BoardWidth / 2;
            m_Cells[RedIndex] = MakeCell(BettingDividend.Red, Text(Line.Red), 0, 294, colorWidth - 5, 82,
                new Color(.43f, .15f, .10f, .94f));
            m_Cells[BlackIndex] = MakeCell(BettingDividend.Black, Text(Line.Black), colorWidth + 5, 294, colorWidth - 5, 82,
                new Color(.06f, .07f, .07f, .94f));
            BuildMatMarkers();
            LinkNumberCells();
            SetMatVisible(false);
        }

        Button MakeCell(BettingDividend bet, string caption, int x, int y, int width, int height, Color tint)
        {
            var rect = Box(Mat, "Bet " + bet, x + 1, y + 1, width - 2, height - 2);
            var surface = Surface(rect, tint);
            surface.raycastTarget = true;
            Surface(Box(rect, "Top", 0, 0, width - 2, 2), s_GridLine);
            Surface(Box(rect, "Bottom", 0, height - 4, width - 2, 2), s_GridLine);
            Surface(Box(rect, "Left", 0, 0, 2, height - 2), s_GridLine);
            Surface(Box(rect, "Right", width - 4, 0, 2, height - 2), s_GridLine);
            TextOn(Box(rect, "Number", 0, (height - 58) * .35f, width - 2, 40), caption, 29, TextAlignmentOptions.Center);
            var button = rect.gameObject.AddComponent<OrbitRouletteMatButton>();
            button.targetGraphic = surface;
            button.transition = Selectable.Transition.None;
            button.Aim = AimAt;
            button.ClearAim = ClearAim;
            button.onClick.AddListener(() =>
            {
                if (m_MatRaycaster.isActiveAndEnabled) m_SelectBet(bet);
            });

            return button;
        }

        void BuildMatMarkers()
        {
            m_Aim = Rect(Mat, "Aim");
            for (int i = 0; i < 4; i++)
            {
                bool right = (i & 1) != 0;
                bool top = (i & 2) != 0;
                var corner = Rect(m_Aim, "Corner");
                corner.anchorMin = corner.anchorMax = corner.pivot = new Vector2(right ? 1 : 0, top ? 1 : 0);
                corner.anchoredPosition = new Vector2(right ? -4 : 4, top ? -4 : 4);
                corner.sizeDelta = Vector2.zero;
                Surface(Box(corner, "Horizontal", right ? -12 : 0, top ? 0 : -3, 12, 3), s_Amber);
                Surface(Box(corner, "Vertical", right ? -3 : 0, top ? 0 : -12, 3, 12), s_Amber);
            }
            m_Aim.gameObject.SetActive(false);

            m_Chip = Rect(Mat, "Wager");
            m_Chip.anchorMin = m_Chip.anchorMax = new Vector2(.5f, 0);
            m_Chip.anchoredPosition = new Vector2(0, 25);
            m_Chip.sizeDelta = new Vector2(36, 36);
            var icon = Surface(m_Chip, OasHudTheme.Action);
            icon.sprite = OasGameUiStyle.Icon("poker-chip");
            var amount = Rect(m_Chip, "Amount");
            Stretch(amount);
            m_ChipAmount = TextOn(amount, string.Empty, 16, TextAlignmentOptions.Center);
            m_ChipAmount.fontStyle = FontStyles.Bold;
            m_Chip.gameObject.SetActive(false);

            m_BonusMark = Rect(Mat, "Bonus");
            m_BonusMark.anchorMin = m_BonusMark.anchorMax = Vector2.one;
            m_BonusMark.anchoredPosition = new Vector2(-11, -15);
            m_BonusMark.sizeDelta = new Vector2(16, 24);
            TextOn(m_BonusMark, "*", 27, TextAlignmentOptions.Center).color = s_Amber;
        }

        void MarkBonusPocket() => m_BonusMark.SetParent(m_Cells[m_MarkedPocket].transform, false);

        Button CellFor(BettingDividend bet) => m_Cells[bet == BettingDividend.Red ? RedIndex :
            bet == BettingDividend.Black ? BlackIndex : (int)bet];

        Button BetFocus() => m_BetChoice is BettingDividend bet ? CellFor(bet) : m_Cells[m_MarkedPocket];

        void PlaceChip(BettingDividend? bet, int stake)
        {
            if (bet.HasValue)
            {
                m_Chip.SetParent(CellFor(bet.Value).transform, false);
                m_ChipAmount.text = stake.ToString();
            }
            m_Chip.gameObject.SetActive(bet.HasValue);
        }

        void AimAt(Button cell)
        {
            if (!m_MatRaycaster.isActiveAndEnabled) return;
            m_Aim.SetParent(cell.transform, false);
            Stretch(m_Aim);
            m_Aim.gameObject.SetActive(true);
        }

        void ClearAim(Button cell)
        {
            if (m_Aim.parent == cell.transform) m_Aim.gameObject.SetActive(false);
        }

        void SetMatVisible(bool visible, bool acceptsInput = false)
        {
            m_Aim.gameObject.SetActive(false);
            m_MatInput.interactable = acceptsInput && !m_BetLocked;
            m_MatRaycaster.enabled = acceptsInput && !m_BetLocked;
            Mat.gameObject.SetActive(visible);
        }

        void ToggleMat()
        {
            m_ReturnFocusToSpin = false;
            m_MatFocused = !m_MatFocused;
            m_MatButtonLabel.text = Text(m_MatFocused ? Line.WholeTable : Line.InspectMat);
            SetMatVisible(true, m_MatFocused);
            RefreshBetNavigation();
            m_PageFocus = m_MatFocused && !m_BetLocked ? BetFocus() : m_MatButton;
            Focus(m_PageFocus);
            m_FocusMat(m_MatFocused);
        }

        void LinkNumberCells()
        {
            for (int number = 1; number < OrbitRouletteRules.PocketCount; number++)
            {
                int column = (number - 1) % Columns;
                Link(m_Cells[number], column > 0 ? m_Cells[number - 1] : m_Cells[0],
                    column < Columns - 1 ? m_Cells[number + 1] : null,
                    number > Columns ? m_Cells[number - Columns] : null,
                    number <= 2 * Columns ? m_Cells[number + Columns] : m_Cells[column < Columns / 2 ? RedIndex : BlackIndex]);
            }
            Link(m_Cells[0], null, m_Cells[Columns + 1], null, m_Cells[RedIndex]);
        }

        void RefreshBetNavigation()
        {
            Button entry = m_MatFocused && !m_BetLocked ? BetFocus() : null;
            Button previous = null;
            foreach (Button control in m_BetControls)
            {
                if (!control.interactable) continue;
                Link(control, previous, null, entry, null);
                if (previous != null)
                {
                    Navigation navigation = previous.navigation;
                    navigation.selectOnRight = control;
                    previous.navigation = navigation;
                }
                previous = control;
            }
            Button lower = m_SpinButton.interactable ? m_SpinButton : m_MatButton;
            Link(m_Cells[RedIndex], null, m_Cells[BlackIndex], m_Cells[27], lower);
            Link(m_Cells[BlackIndex], m_Cells[RedIndex], null, m_Cells[34], lower);
        }

        static void Link(Button button, Button left, Button right, Button up, Button down)
        {
            button.navigation = new Navigation
            {
                mode = Navigation.Mode.Explicit, selectOnLeft = left, selectOnRight = right,
                selectOnUp = up, selectOnDown = down
            };
        }
    }

    internal sealed class OrbitRouletteMatButton : Button, IPointerMoveHandler
    {
        internal Action<Button> Aim { get; set; }
        internal Action<Button> ClearAim { get; set; }

        public override void OnSelect(BaseEventData eventData)
        {
            base.OnSelect(eventData);
            Aim?.Invoke(this);
        }

        public override void OnDeselect(BaseEventData eventData)
        {
            base.OnDeselect(eventData);
            ClearAim?.Invoke(this);
        }

        public void OnPointerMove(PointerEventData eventData)
        {
            if (eventData.IsPointerMoving() && eventData.pointerCurrentRaycast.gameObject == gameObject &&
                IsInteractable())
                Select();
        }

        public override void OnPointerExit(PointerEventData eventData)
        {
            base.OnPointerExit(eventData);
            EventSystem system = EventSystem.current;
            if (eventData.IsPointerMoving() && eventData.pointerCurrentRaycast.gameObject != gameObject &&
                system != null && system.currentSelectedGameObject == gameObject)
                system.SetSelectedGameObject(null, eventData);
        }
    }
}

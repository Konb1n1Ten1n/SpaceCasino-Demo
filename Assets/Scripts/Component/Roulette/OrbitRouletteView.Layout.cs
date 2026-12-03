using System;
using SpaceCasino.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SpaceCasino.Casino
{
    public sealed partial class OrbitRouletteView
    {
        const int BetPanelWidth = 706;
        const int BetPanelHeight = 116;

        void Build()
        {
            var root = new GameObject(nameof(OrbitRouletteView), typeof(RectTransform), typeof(Canvas),
                typeof(CanvasScaler), typeof(GraphicRaycaster));
            root.transform.SetParent(transform, false);
            m_Root = (RectTransform)root.transform;
            root.TryGetComponent(out Canvas canvas);
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 320;
            root.TryGetComponent(out CanvasScaler scaler);
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280, 720);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            m_Panel = Rect(m_Root, nameof(m_Panel));
            m_Panel.anchorMin = m_Panel.anchorMax = new Vector2(1, .5f);
            m_Panel.pivot = new Vector2(1, .5f);
            m_Panel.anchoredPosition = new Vector2(-28, 0);
            OasHudTheme.AddSurface(m_Panel.gameObject, OasHudTheme.Panel, 2f).raycastTarget = false;

            m_Bet = FullPage(nameof(m_Bet));
            m_Odds = FullPage(nameof(m_Odds));
            m_Live = FullPage(nameof(m_Live));
            m_Result = FullPage(nameof(m_Result));

            BuildBet();
            BuildOdds();
            BuildLive();
            BuildResult();
        }

        void BuildBet()
        {
            m_BalanceText = Label(m_Bet, 16, 9, 151, 40, 20, string.Empty);
            m_Header = Label(m_Bet, 174, 9, 194, 40, 21, string.Empty);
            m_Header.color = OasHudTheme.Action;
            m_Hint = Label(m_Bet, 392, 9, 297, 40, 18, string.Empty);
            m_MatButton = MakeButton(m_Bet, 16, 56, 130, 43, Text(Line.InspectMat));
            m_MatButtonLabel = m_MatButton.GetComponentInChildren<TextMeshProUGUI>();
            m_MatButton.onClick.AddListener(ToggleMat);
            m_OddsButton = MakeButton(m_Bet, 153, 56, 115, 43, Text(Line.Odds));
            m_OddsButton.onClick.AddListener(ShowOdds);
            const string minusSign = "-";
            const string plusSign = "+";
            m_Minus = MakeButton(m_Bet, 275, 56, 42, 43, minusSign);
            m_Plus = MakeButton(m_Bet, 429, 56, 42, 43, plusSign);
            m_Minus.onClick.AddListener(Decrease);
            m_Plus.onClick.AddListener(Increase);
            m_StakeText = Label(m_Bet, 323, 56, 100, 43, 22, string.Empty, TextAlignmentOptions.Center);
            m_SpinButton = MakeButton(m_Bet, 484, 56, 104, 43, Text(Line.Spin));
            m_SpinButtonLabel = m_SpinButton.GetComponentInChildren<TextMeshProUGUI>();
            m_SpinButton.onClick.AddListener(Spin);
            var leave = MakeButton(m_Bet, 594, 56, 96, 43, Text(Line.Leave));
            leave.onClick.AddListener(Leave);
            m_BetControls = new[] { m_MatButton, m_OddsButton, m_Minus, m_Plus, m_SpinButton, leave };
        }

        void BuildOdds()
        {
            Label(m_Odds, 22, 16, 396, 40, 26, Text(Line.Odds));
            Label(m_Odds, 22, 65, 396, 58, 21, Text(Line.BasicOdds));
            Label(m_Odds, 22, 131, 396, 58, 21, Text(Line.BonusRule));
            Label(m_Odds, 22, 196, 396, 105, 22,
                Text(Line.Low) + Environment.NewLine + Text(Line.Medium) + Environment.NewLine + Text(Line.High));
            m_OddsBack = MakeButton(m_Odds, 22, 316, 396, 42, Text(Line.Back));
            m_OddsBack.onClick.AddListener(BackToBet);
        }

        void BuildLive()
        {
            m_LiveTitle = Label(m_Live, 22, 17, 396, 52, 34, string.Empty);
            m_LiveTitle.color = OasHudTheme.Action;
            m_LiveDetail = Label(m_Live, 22, 74, 396, 40, 24, string.Empty);
            const string trackName = "MeterTrack";
            var rail = Box(m_Live, trackName, 22, 124, 396, 9);
            Surface(rail, OasHudTheme.Card);
            const string fillName = "MeterFill";
            var fill = Rect(rail, fillName);
            Stretch(fill);
            m_BonusMeter = Surface(fill, OasHudTheme.Action);
            m_SkipButton = MakeButton(m_Live, 22, 151, 396, 42, Text(Line.Skip));
            m_SkipButton.onClick.AddListener(Skip);
        }

        void BuildResult()
        {
            m_ResultTitle = Label(m_Result, 22, 16, 396, 52, 35, string.Empty);
            m_ResultDetail = Label(m_Result, 22, 77, 396, 65, 22, string.Empty);
            m_Net = Label(m_Result, 22, 151, 396, 65, 24, string.Empty);
            m_NextButton = MakeButton(m_Result, 22, 223, 243, 40, Text(Line.Next));
            m_ResultLeave = MakeButton(m_Result, 275, 223, 143, 40, Text(Line.Leave));
            m_NextButton.onClick.AddListener(Next);
            m_ResultLeave.onClick.AddListener(Leave);
        }

        void ShowOdds()
        {
            m_ReturnFocusToSpin = false;
            Page(m_Odds, 376, m_OddsBack);
        }
        void BackToBet() => Page(m_Bet, BetPanelHeight, m_OddsButton);
        void Increase() => m_ChangeStake?.Invoke(1);
        void Decrease() => m_ChangeStake?.Invoke(-1);
        void Spin() => m_Spin?.Invoke();
        void Next() => m_Next?.Invoke();
        void Leave() => m_Leave?.Invoke();
        void Skip() => m_Skip?.Invoke();

        RectTransform FullPage(string name)
        {
            var rect = Rect(m_Panel, name);
            Stretch(rect);
            return rect;
        }

        static RectTransform Rect(Transform parent, string name)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.SetParent(parent, false);
            return rect;
        }

        static RectTransform Box(Transform parent, string name, float x, float y, float width, float height)
        {
            var rect = Rect(parent, name);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(width, height);
            return rect;
        }

        static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        static Image Surface(RectTransform rect, Color tint)
        {
            var image = rect.gameObject.AddComponent<Image>();
            image.color = tint;
            image.raycastTarget = false;
            return image;
        }

        TextMeshProUGUI Label(RectTransform parent, int x, int y, int width, int height, int size,
            string text, TextAlignmentOptions align = TextAlignmentOptions.MidlineLeft)
        {
            return TextOn(Box(parent, nameof(Label), x, y, width, height), text, size, align);
        }

        TextMeshProUGUI TextOn(RectTransform rect, string text, int size, TextAlignmentOptions align)
        {
            var label = rect.gameObject.AddComponent<TextMeshProUGUI>();
            label.font = m_Font;
            label.text = text;
            label.fontSize = size;
            label.color = OasHudTheme.Body;
            label.alignment = align;
            label.raycastTarget = false;
            return label;
        }

        Button MakeButton(RectTransform parent, int x, int y, int width, int height, string text)
        {
            var rect = Box(parent, text, x, y, width, height);
            var button = rect.gameObject.AddComponent<Button>();
            var surface = OasHudTheme.AddSurface(rect.gameObject, OasHudTheme.Card, 2f);
            button.targetGraphic = surface;
            button.transition = Selectable.Transition.None;
            var labelRect = Rect(rect, nameof(Label));
            Stretch(labelRect);
            TextOn(labelRect, text, 21, TextAlignmentOptions.Center);
            rect.gameObject.AddComponent<OasSelectableView>().Configure(button, surface);
            return button;
        }
    }
}

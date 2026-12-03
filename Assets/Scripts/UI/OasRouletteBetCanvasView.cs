using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using TextImport;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace SpaceCasino.UI
{
    /// <summary>実卓の賭け先と入力欄を共通Canvasへ表示し、金額処理は既存の卓へ渡す。</summary>
    public sealed class OasRouletteBetCanvasView : MonoBehaviour, IPointerDownHandler
    {
        sealed class Cell { public BetArea Area; public Button Button; public TMP_Text Label; public bool Boundary; }
        sealed class Row { public BetEntryItem Source; public GameObject SourceObject; public RectTransform Root; public Button Button; public TMP_Text Name; public TMP_Text Amount; }
        readonly List<Cell> m_Cells = new List<Cell>();
        readonly Dictionary<BetEntryItem, Row> m_Rows = new Dictionary<BetEntryItem, Row>();
        RouletteCtrl m_Table;
        BetListUI m_List;
        TMP_FontAsset m_Font;
        LocalizationLanguage m_Language;
        bool m_Preview;
        bool m_HasLanguage;
        GameObject m_ClearSource;
        TMP_Text m_Title, m_Help, m_Hover, m_ListTitle, m_Empty;
        TMP_Text m_ClearLabel;
        Button m_Clear;
        RectTransform m_Content;
        ScrollRect m_Scroll;
        BetArea m_Hovered;
        BetEntryItem m_LastFocus;
        Action<Transform> m_Hide;
        Action<GameObject, RectTransform> m_Map;
        public bool IsVisible => !m_Preview && gameObject.activeInHierarchy && m_Table != null && m_Table.IsGameUiBetting;

        public void Bind(RouletteCtrl table, TMP_FontAsset font, LocalizationLanguage language, bool preview,
            Action<Transform> hide, Action<GameObject, RectTransform> map)
        {
            m_Table = table; m_List = table.GameUiBetList; m_Font = font; m_Language = language;
            m_Preview = preview; m_Hide = hide; m_Map = map;
            if (!preview) table.GameUiBetCanvas = this;
            RectTransform panel = Panel(transform, "賭け盤", new Vector2(.5f, 0), new Vector2(-168, 250), new Vector2(960, 650));
            m_Title = Text(panel, "見出し", 30, new Vector2(20, -16), new Vector2(920, 42));
            m_Help = Text(panel, "操作説明", 23, new Vector2(20, -62), new Vector2(920, 38));
            RectTransform board = OasGameUiStyle.Rect(panel, "数字と境目");
            OasGameUiStyle.Place(board, new Vector2(0, 1), new Vector2(20, -112), new Vector2(920, 472));
            BuildBoard(board);
            m_Hover = Text(panel, "選択した賭け先", 23, new Vector2(20, -594), new Vector2(920, 40));
            RectTransform list = Panel(transform, "賭け一覧", new Vector2(.5f, 0), new Vector2(484, 250), new Vector2(304, 650));
            m_ListTitle = Text(list, "見出し", 27, new Vector2(16, -14), new Vector2(272, 38));
            m_Empty = Text(list, "空の一覧", 23, new Vector2(16, -64), new Vector2(272, 80));
            RectTransform viewport = OasGameUiStyle.Rect(list, "一覧領域");
            OasGameUiStyle.Place(viewport, new Vector2(0, 1), new Vector2(12, -64), new Vector2(280, 502));
            viewport.gameObject.AddComponent<Image>().color = Color.clear;
            viewport.gameObject.AddComponent<RectMask2D>();
            m_Content = OasGameUiStyle.Rect(viewport, "内容");
            m_Content.anchorMin = new Vector2(0, 1); m_Content.anchorMax = Vector2.one;
            m_Content.pivot = new Vector2(.5f, 1); m_Content.anchoredPosition = Vector2.zero;
            m_Content.sizeDelta = Vector2.zero;
            var layout = m_Content.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = 6; layout.childControlWidth = true; layout.childControlHeight = true;
            layout.childForceExpandWidth = true; layout.childForceExpandHeight = false;
            m_Content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            m_Scroll = list.gameObject.AddComponent<ScrollRect>();
            m_Scroll.viewport = viewport; m_Scroll.content = m_Content; m_Scroll.horizontal = false;
            m_Scroll.movementType = ScrollRect.MovementType.Clamped;
            RectTransform clear = OasGameUiStyle.Rect(list, "賭けを消す");
            OasGameUiStyle.Place(clear, new Vector2(.5f, 0), new Vector2(0, 14), new Vector2(272, 52));
            m_Clear = Button(clear, false);
            m_ClearLabel = OasGameUiStyle.Text(clear, "Label", "", 24, font);
            OasGameUiStyle.Stretch(m_ClearLabel.rectTransform); m_ClearLabel.alignment = TextAlignmentOptions.Center;
            if (!preview && table.GameUiClearBets != null)
            {
                var relay = clear.gameObject.AddComponent<OasCasinoCommandRelay>();
                relay.Source = table.GameUiClearBets;
                m_ClearSource = relay.Source;
                m_Clear.onClick.AddListener(relay.Click);
                m_Map?.Invoke(relay.Source, clear);
            }
            OasGameUiStyle.ApplyButton(m_Clear);
            if (!preview)
            {
                m_Hide?.Invoke(table.GameUiBetBoard.transform);
                if (table.GameUiBetDisplay != null) m_Hide?.Invoke(table.GameUiBetDisplay.transform);
                if (table.GameUiBetLight != null) m_Hide?.Invoke(table.GameUiBetLight.transform);
                if (m_List != null) m_Hide?.Invoke(m_List.transform);
                if (m_ClearSource != null) m_Hide?.Invoke(m_ClearSource.transform);
            }
            else AddSampleRow();
            SetLanguage(language);
            Refresh();
        }

        static RectTransform Panel(Transform parent, string name, Vector2 anchor, Vector2 position, Vector2 size)
        {
            RectTransform rect = OasGameUiStyle.Rect(parent, name);
            OasGameUiStyle.Place(rect, anchor, position, size);
            Image background = rect.gameObject.AddComponent<Image>();
            background.color = OasHudTheme.Panel;
            OasPixelFrameGraphic.Attach(background);
            return rect;
        }

        TMP_Text Text(Transform parent, string name, float size, Vector2 position, Vector2 dimensions)
        {
            TMP_Text text = OasGameUiStyle.Text(parent, name, "", size, m_Font);
            OasGameUiStyle.Place(text.rectTransform, new Vector2(0, 1), position, dimensions);
            text.textWrappingMode = TextWrappingModes.Normal;
            return text;
        }

        static Button Button(RectTransform rect, bool boundary)
        {
            Image image = rect.gameObject.AddComponent<Image>();
            image.color = boundary ? Color.clear : OasHudTheme.Card;
            Button button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = image; button.transition = Selectable.Transition.None;
            rect.gameObject.AddComponent<OasSelectableView>().Configure(button, image, bare: boundary);
            return button;
        }

        static Bounds LocalBounds(BetArea area, Transform board)
        {
            Bounds bounds = new Bounds(board.InverseTransformPoint(area.transform.position), Vector3.zero);
            if (!area.TryGetComponent(out BoxCollider box)) return bounds;
            for (int x = -1; x <= 1; x += 2)
                for (int y = -1; y <= 1; y += 2)
                    for (int z = -1; z <= 1; z += 2)
                        bounds.Encapsulate(board.InverseTransformPoint(area.transform.TransformPoint(
                            box.center + Vector3.Scale(box.size * .5f, new Vector3(x, y, z)))));
            return bounds;
        }

        void BuildBoard(RectTransform root)
        {
            Transform source = m_Table.GameUiBetBoard.transform;
            BetArea[] areas = source.GetComponentsInChildren<BetArea>(true);
            if (areas.Length == 0) return;
            var bounds = areas.ToDictionary(a => a, a => LocalBounds(a, source));
            Bounds total = bounds[areas[0]];
            foreach (Bounds value in bounds.Values) total.Encapsulate(value);
            foreach (BetArea area in areas.OrderBy(a => IsBoundary(a.Role) ? 1 : 0))
            {
                Bounds value = bounds[area];
                Vector2 center = new Vector2(
                    (total.max.x - value.center.x) / Mathf.Max(.001f, total.size.x) * 920,
                    (value.center.y - total.min.y) / Mathf.Max(.001f, total.size.y) * 472);
                Vector2 size = new Vector2(
                    Mathf.Max(12, value.size.x / Mathf.Max(.001f, total.size.x) * 920 - 3),
                    Mathf.Max(12, value.size.y / Mathf.Max(.001f, total.size.y) * 472 - 3));
                RectTransform rect = OasGameUiStyle.Rect(root, area.Role.ToString());
                OasGameUiStyle.Place(rect, Vector2.zero, center, size);
                rect.pivot = new Vector2(.5f, .5f);
                bool boundary = IsBoundary(area.Role);
                Button button = Button(rect, boundary);
                if (!boundary)
                {
                    // 境目の賭けを透過させたまま、数字マスの輪郭を常に読めるようにする。
                    var outline = rect.gameObject.AddComponent<Outline>();
                    outline.effectColor = new Color(.55f, .65f, .69f, .45f);
                    outline.effectDistance = new Vector2(1, -1);
                    outline.useGraphicAlpha = false;
                }
                TMP_Text label = OasGameUiStyle.Text(rect, "Label", "", 27, m_Font);
                OasGameUiStyle.Stretch(label.rectTransform); label.alignment = TextAlignmentOptions.Center;
                label.enableAutoSizing = true; label.fontSizeMin = 18; label.fontSizeMax = 27;
                label.raycastTarget = false;
                if (!m_Preview)
                {
                    BetArea captured = area;
                    button.onClick.AddListener(() => { if (IsVisible) m_Table.SubmitGameUiBet(captured); });
                    var hover = rect.gameObject.AddComponent<OasRouletteBetHover>();
                    hover.Bind(this, area);
                }
                if (button.TryGetComponent(out OasSelectableView view)) view.Configure(button, button.targetGraphic, bare: boundary);
                m_Cells.Add(new Cell { Area = area, Button = button, Label = label, Boundary = boundary });
            }
        }

        static bool IsBoundary(BettingDividend role)
        {
            string value = role.ToString();
            return value.StartsWith("_", StringComparison.Ordinal) &&
                (value.Skip(1).Count(c => c == '_') > 0 && value.Skip(1).All(c => char.IsDigit(c) || c == '_') ||
                 value.Contains("to"));
        }

        public void SetLanguage(LocalizationLanguage language)
        {
            if (m_HasLanguage && m_Language == language) return;
            m_Language = language;
            if (m_Title == null) return;
            m_HasLanguage = true;
            m_Title.text = Copy("賭ける", "Place bets", "下注", "Ставки", "베팅");
            m_Help.text = Copy("賭け先を選ぶ → 金額を調整 → 準備完了", "Choose a bet → set amount → Ready",
                "选择下注位置 → 调整金额 → 准备就绪", "Выберите ставку → укажите сумму → Готов", "베팅 위치 선택 → 금액 조정 → 준비 완료");
            m_ListTitle.text = Copy("賭け一覧", "Your bets", "下注列表", "Ваши ставки", "베팅 목록");
            m_Empty.text = Copy("まだ賭けていません", "No bets yet", "尚未下注", "Ставок пока нет", "아직 베팅하지 않았습니다");
            m_ClearLabel.text = Copy("すべて消す", "Clear all", "全部清除", "Очистить всё", "모두 지우기");
            foreach (Cell cell in m_Cells)
            {
                bool column = cell.Area.Role == BettingDividend.FirstColumn || cell.Area.Role == BettingDividend.SecondColumn || cell.Area.Role == BettingDividend.ThirdColumn;
                string label = cell.Boundary ? "" : column ? "2:1" : RoleName(cell.Area.Role);
                cell.Label.text = IsRed(cell.Area.Role) ? "<color=#E37164>" + label + "</color>" : label;
            }
        }

        // 盤上の赤は賭け先の識別に使い、操作面の強調色とは分ける。
        static bool IsRed(BettingDividend role) => role == BettingDividend.Red || role is
            BettingDividend._1 or BettingDividend._3 or BettingDividend._5 or BettingDividend._7 or BettingDividend._9 or
            BettingDividend._12 or BettingDividend._14 or BettingDividend._16 or BettingDividend._18 or BettingDividend._19 or
            BettingDividend._21 or BettingDividend._23 or BettingDividend._25 or BettingDividend._27 or BettingDividend._30 or
            BettingDividend._32 or BettingDividend._34 or BettingDividend._36;

        string Copy(string jp, string en, string cn, string ru, string ko) => m_Language switch
        { LocalizationLanguage.EN => en, LocalizationLanguage.CN => cn, LocalizationLanguage.RU => ru, LocalizationLanguage.KO => ko, _ => jp };

        string RoleName(BettingDividend role) => role switch
        {
            BettingDividend.LowNum => "1–18", BettingDividend.HighNum => "19–36",
            BettingDividend.Red => Copy("赤", "Red", "红", "Красное", "빨강"),
            BettingDividend.Black => Copy("黒", "Black", "黑", "Чёрное", "검정"),
            BettingDividend.Even => Copy("偶数", "Even", "偶数", "Чётное", "짝수"),
            BettingDividend.Odd => Copy("奇数", "Odd", "奇数", "Нечётное", "홀수"),
            BettingDividend._1st12 => "1–12", BettingDividend._2nd12 => "13–24", BettingDividend._3rd12 => "25–36",
            BettingDividend.FirstColumn => Copy("1列目", "Column 1", "第1列", "Колонка 1", "1열"),
            BettingDividend.SecondColumn => Copy("2列目", "Column 2", "第2列", "Колонка 2", "2열"),
            BettingDividend.ThirdColumn => Copy("3列目", "Column 3", "第3列", "Колонка 3", "3열"),
            _ => role.ToString().TrimStart('_').Replace("_", "・").Replace("to", "–")
        };

        void AddSampleRow()
        {
            Row row = CreateRow(BettingDividend.Red);
            row.Name.text = RoleName(BettingDividend.Red);
            row.Amount.text = "100";
            m_Clear.interactable = true; m_Empty.gameObject.SetActive(false);
        }

        Row AddRow(BetEntryItem source)
        {
            Row row = CreateRow(source.Role);
            row.Source = source; row.SourceObject = source.gameObject;
            row.Button.onClick.AddListener(() => { if (IsVisible) source.OnClick(); });
            m_Map?.Invoke(row.SourceObject, row.Root);
            return row;
        }

        // 見本も実行時と同じ行を組み立て、金額処理には接続しない。
        Row CreateRow(BettingDividend role)
        {
            RectTransform rect = OasGameUiStyle.Rect(m_Content, "賭け行_" + role);
            rect.gameObject.AddComponent<LayoutElement>().preferredHeight = 72;
            Button button = Button(rect, false);
            TMP_Text name = Text(rect, "賭け先", 23, new Vector2(10, -7), new Vector2(126, 58));
            TMP_Text amount = Text(rect, "金額", 30, new Vector2(138, -7), new Vector2(130, 58));
            name.fontStyle = amount.fontStyle = FontStyles.Bold;
            amount.alignment = TextAlignmentOptions.MidlineRight;
            amount.enableAutoSizing = true; amount.fontSizeMin = 20; amount.fontSizeMax = 30;
            OasGameUiStyle.ApplyButton(button);
            return new Row { Root = rect, Button = button, Name = name, Amount = amount };
        }

        void Refresh()
        {
            if (m_Table == null || m_Title == null) return;
            if (!m_Preview && !IsVisible) return;
            m_Hover.text = m_Hovered != null ? RoleName(m_Hovered.Role) : "";
            foreach (Cell cell in m_Cells)
            {
                cell.Button.interactable = m_Preview || cell.Area != null && cell.Area.gameObject.activeInHierarchy;
                if (cell.Button.TryGetComponent(out OasSelectableView view))
                    view.SetExternalFocus(!m_Preview && m_Table.GameUiFocusedBetArea == cell.Area &&
                        CameraManager.Instance?.UICanvasCtrl != null && CameraManager.Instance.UICanvasCtrl.IsGamepadActive);
            }
            if (m_Preview || m_List == null) return;
            BetEntryItem[] entries = m_List.GetComponentsInChildren<BetEntryItem>(true);
            foreach (var pair in m_Rows.ToArray())
                if (pair.Key == null || !entries.Contains(pair.Key))
                {
                    m_Map?.Invoke(pair.Value.SourceObject, null);
                    Destroy(pair.Value.Root.gameObject); m_Rows.Remove(pair.Key);
                }
            foreach (BetEntryItem entry in entries)
            {
                if (!m_Rows.TryGetValue(entry, out Row row))
                {
                    row = AddRow(entry); m_Rows.Add(entry, row);
                    m_Hide?.Invoke(entry.transform);
                }
                row.Name.text = RoleName(entry.Role);
                row.Amount.text = entry.AmountDisplayText;
                if (row.Button.TryGetComponent(out OasSelectableView view))
                {
                    view.SetExternalFocus(m_List.GetCurrentFocusedItem() == entry);
                    view.Refresh();
                }
            }
            m_Empty.gameObject.SetActive(entries.Length == 0);
            m_Clear.interactable = entries.Length > 0;
            BetEntryItem focused = m_List.GetCurrentFocusedItem();
            if (focused != m_LastFocus && focused != null && m_Rows.TryGetValue(focused, out Row focusRow))
            {
                LayoutRebuilder.ForceRebuildLayoutImmediate(m_Content);
                float height = m_Content.rect.height, visible = m_Scroll.viewport.rect.height;
                float top = -focusRow.Root.anchoredPosition.y;
                m_Scroll.verticalNormalizedPosition = height > visible ? 1 - Mathf.Clamp01(top / (height - visible)) : 1;
            }
            m_LastFocus = focused;
        }

        public void Hover(BetArea area) { m_Hovered = area; }
        public void CommitOutsideClick()
        {
            if (IsVisible && (EventSystem.current == null || !EventSystem.current.IsPointerOverGameObject())) m_List?.ClearFocus();
        }
        public void OnPointerDown(PointerEventData data) { if (IsVisible) m_List?.ClearFocus(); }
        void OnEnable() { Canvas.willRenderCanvases += Refresh; }
        void OnDisable() { Canvas.willRenderCanvases -= Refresh; m_Hovered = null; }
        void OnDestroy()
        {
            if (m_Table != null && m_Table.GameUiBetCanvas == this) m_Table.GameUiBetCanvas = null;
            foreach (Row row in m_Rows.Values) m_Map?.Invoke(row.SourceObject, null);
            if (m_ClearSource != null) m_Map?.Invoke(m_ClearSource, null);
        }
    }

    /// <summary>賭け盤の境目に合わせ、選んでいる組み合わせを表示する。</summary>
    public sealed class OasRouletteBetHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        OasRouletteBetCanvasView m_View; BetArea m_Area;
        public void Bind(OasRouletteBetCanvasView view, BetArea area) { m_View = view; m_Area = area; }
        public void OnPointerEnter(PointerEventData data) { if (m_View != null) m_View.Hover(m_Area); }
        public void OnPointerExit(PointerEventData data) { if (m_View != null) m_View.Hover(null); }
    }
}

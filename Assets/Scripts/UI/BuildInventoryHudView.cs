using System;
using System.Collections.Generic;
using TMPro;
using TextImport;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// 既存Canvasの子へ実行時生成する建築インベントリ表示。
/// 保存データや購入処理は持たず、操作をコールバックでUIcanvasCtrlへ返す。
/// </summary>
public sealed class BuildInventoryHudView : MonoBehaviour
{
    static readonly Color Brown = OasHudTheme.Panel;
    static readonly Color BrownDeep = OasHudTheme.Detail;
    static readonly Color BrownSoft = OasHudTheme.Card;
    static readonly Color Cream = OasHudTheme.Body;
    static readonly Color CreamMuted = OasHudTheme.Muted;
    static readonly Color Orange = OasHudTheme.Action;
    static readonly Color SelectedText = OasHudTheme.SelectedText;
    static readonly Color Disabled = new Color32(112, 91, 74, 210);

    readonly List<BuildInventoryHudRowView> m_Rows = new List<BuildInventoryHudRowView>();
    readonly List<BuildInventoryHudEntry> m_Entries = new List<BuildInventoryHudEntry>();

    [Header("保存済みレイアウト参照")]
    [SerializeField] RectTransform m_BuildPanel;
    [SerializeField] RectTransform m_HeaderRect;
    [SerializeField] CanvasGroup m_BuildCanvasGroup;
    [SerializeField] VerticalLayoutGroup m_PanelLayout;
    [SerializeField] LayoutElement m_HeaderLayout;
    [SerializeField] LayoutElement m_TabsLayout;
    [SerializeField] LayoutElement m_FiltersLayout;
    [SerializeField] RectTransform m_FiltersRect;
    [SerializeField] LayoutElement m_ListLayout;
    [SerializeField] LayoutElement m_DetailLayout;
    [SerializeField] LayoutElement m_FooterLayout;
    [SerializeField] TMP_Text m_Eyebrow;
    [SerializeField] TMP_Text m_Title;
    [SerializeField] TMP_Text m_Subtitle;
    [SerializeField] TMP_Text m_Count;
    [SerializeField] TMP_InputField m_Search;
    [SerializeField] TMP_Dropdown m_Category;
    [SerializeField] TMP_Dropdown m_Rarity;
    [SerializeField] TMP_Text m_CategoryLabel;
    [SerializeField] TMP_Text m_RarityLabel;
    [SerializeField] Button m_UnavailableButton;
    [SerializeField] TMP_Text m_UnavailableLabel;
    [SerializeField] Button m_ClearButton;
    [SerializeField] TMP_Text m_ClearLabel;
    [SerializeField] ScrollRect m_ListScroll;
    [SerializeField] RectTransform m_ListContent;
    [SerializeField] BuildInventoryHudRowView m_RowTemplate;
    [SerializeField] TMP_Text m_EmptyText;
    [SerializeField] Image m_DetailIcon;
    [SerializeField] TMP_Text m_DetailName;
    [SerializeField] TMP_Text m_DetailStars;
    [SerializeField] TMP_Text m_DetailCounts;
    [SerializeField] TMP_Text m_DetailReason;
    [SerializeField] TMP_Text m_DetailDescription;
    [SerializeField] TMP_Text m_DetailSectionLabel;
    [SerializeField] TMP_Text m_CurrentAreaLabel;
    [SerializeField] Button m_ShopTabButton;
    [SerializeField] Button m_BuildTabButton;
    [SerializeField] TMP_Text m_BuildTabLabel;
    [SerializeField] Button m_PlaceButton;
    [SerializeField] TMP_Text m_PlaceLabel;
    [SerializeField] Button m_TerrainButton;
    [SerializeField] TMP_Text m_TerrainLabel;
    [SerializeField] Button m_ShopButton;
    [SerializeField] TMP_Text m_ShopLabel;
    [SerializeField] Button m_CloseButton;
    [SerializeField] TMP_Text m_CloseLabel;

    [SerializeField] RectTransform m_PlacementReasonRoot;
    [SerializeField] TMP_Text m_PlacementReasonText;
    string m_PlacementReason = string.Empty;

    [SerializeField] RectTransform m_ConfirmRoot;
    [SerializeField] RectTransform m_ConfirmPanel;
    [SerializeField] TMP_Text m_ConfirmText;
    [SerializeField] Button m_ConfirmAcceptButton;
    [SerializeField] Button m_ConfirmCancelButton;
    [SerializeField] TMP_Text m_ConfirmAcceptLabel;
    [SerializeField] TMP_Text m_ConfirmCancelLabel;
    GameObject m_ConfirmationOpener;
    Action m_ConfirmationAccepted;
    Action m_ConfirmationCancelled;

    TMP_FontAsset m_Font;
    OasHudThemeRuntime m_Theme;
    LocalizationLanguage m_Language;
    int m_SelectedDataIndex = -1;
    int m_SelectedDisplayIndex = -1;
    bool m_ShowUnavailable;
    bool m_SuppressFilterCallbacks;
    string m_PlacePrompt = string.Empty;
    string m_CancelPrompt = string.Empty;
    bool m_IsIndoor;
    bool m_IsCompactLayout;
    bool m_RuntimeEventsBound;
    float m_AppliedRowHeight = -1f;
    bool m_RuntimeVisible;

    internal event Action<BuildInventoryHudFilter> FiltersChanged;
    internal event Action<int, int> SelectionChanged;
    internal event Action<BuildInventoryHudEntry> PlaceRequested;
    internal event Action TerrainRequested;
    internal event Action ShopRequested;
    internal event Action CloseRequested;

    public bool IsBuildVisible => m_RuntimeVisible;
    public bool IsConfirmationVisible => m_ConfirmRoot != null && m_ConfirmRoot.gameObject.activeSelf;
    public bool IsReady { get; private set; }
    public int SelectedDataIndex => m_SelectedDataIndex;
    public int SelectedDisplayIndex => m_SelectedDisplayIndex;
    public RectTransform BuildPanel => m_BuildPanel;
    public RectTransform ConfirmRoot => m_ConfirmRoot;
    public RectTransform ConfirmPanel => m_ConfirmPanel;
    public RectTransform PlacementReasonRoot => m_PlacementReasonRoot;
    public VerticalLayoutGroup PanelLayout => m_PanelLayout;
    public LayoutElement HeaderLayout => m_HeaderLayout;
    public LayoutElement TabsLayout => m_TabsLayout;
    public LayoutElement FiltersLayout => m_FiltersLayout;
    public LayoutElement ListLayout => m_ListLayout;
    public LayoutElement DetailLayout => m_DetailLayout;
    public LayoutElement FooterLayout => m_FooterLayout;

    internal bool Initialize(OasHudThemeRuntime theme, TMP_FontAsset fallbackFont, LocalizationLanguage language)
    {
        IsReady = false;
        m_Theme = theme;
        m_Font = theme != null && theme.BodyFont != null ? theme.BodyFont : fallbackFont;
        m_Language = language;
        if (!HasSavedUiReferences())
        {
            Debug.LogError("[OAS HUD] BuildInventoryHudViewの保存済み参照が不足しています。OasGameHudAuthoringを実行してください。", this);
            return false;
        }
        BindSavedRuntimeEvents();
        SetBuildVisible(false);
        DismissConfirmation();
        ApplyLanguage(theme, fallbackFont, language);
        IsReady = true;
        return true;
    }

    bool HasSavedUiReferences()
    {
        return m_BuildPanel != null && m_BuildCanvasGroup != null && m_PanelLayout != null &&
               m_HeaderLayout != null && m_TabsLayout != null && m_FiltersLayout != null &&
               m_ListLayout != null && m_DetailLayout != null && m_FooterLayout != null &&
               m_FiltersRect != null && m_ListScroll != null && m_ListContent != null &&
               m_RowTemplate != null && m_Search != null && m_Category != null && m_Rarity != null &&
               m_UnavailableButton != null && m_ClearButton != null &&
               m_DetailIcon != null && m_DetailName != null && m_DetailStars != null &&
               m_DetailCounts != null && m_DetailReason != null && m_DetailDescription != null &&
               m_PlaceButton != null && m_TerrainButton != null && m_ShopButton != null &&
               m_CloseButton != null && m_ConfirmRoot != null && m_ConfirmPanel != null &&
               m_ConfirmText != null && m_ConfirmAcceptButton != null && m_ConfirmCancelButton != null &&
               m_ConfirmAcceptLabel != null && m_ConfirmCancelLabel != null;
    }

    void BindSavedRuntimeEvents()
    {
        if (m_RuntimeEventsBound) return;
        m_RuntimeEventsBound = true;
        BindButton(m_CloseButton, OnCloseClicked);
        BindButton(m_ShopTabButton, OnShopClicked);
        BindButton(m_TerrainButton, OnTerrainClicked);
        BindButton(m_PlaceButton, OnPlace);
        BindButton(m_UnavailableButton, OnToggleUnavailable);
        BindButton(m_ClearButton, ResetFilters);
        BindButton(m_ConfirmCancelButton, OnConfirmCancelClicked);
        BindButton(m_ConfirmAcceptButton, OnConfirmAcceptClicked);
        m_Search.onValueChanged.AddListener(OnFilterValueChanged);
        m_Category.onValueChanged.AddListener(OnFilterIndexChanged);
        m_Rarity.onValueChanged.AddListener(OnFilterIndexChanged);
        m_RowTemplate.gameObject.SetActive(false);
    }

    static void BindButton(Button button, UnityEngine.Events.UnityAction action)
    {
        if (button == null || action == null) return;
        button.onClick.RemoveListener(action);
        button.onClick.AddListener(action);
    }

    void OnCloseClicked() => CloseRequested?.Invoke();
    void OnShopClicked() => ShopRequested?.Invoke();
    void OnTerrainClicked() => TerrainRequested?.Invoke();
    void OnConfirmCancelClicked() => HideConfirmation(false);
    void OnConfirmAcceptClicked() => HideConfirmation(true);
    void OnFilterValueChanged(string _) => NotifyFiltersChanged();
    void OnFilterIndexChanged(int _) => NotifyFiltersChanged();

    internal void ApplyLanguage(OasHudThemeRuntime theme, TMP_FontAsset fallbackFont, LocalizationLanguage language)
    {
        m_Theme = theme;
        m_Font = theme != null && theme.BodyFont != null ? theme.BodyFont : fallbackFont;
        m_Language = language;

        TMP_Text[] texts = GetComponentsInChildren<TMP_Text>(true);
        for (int i = 0; i < texts.Length; i++)
            if (texts[i] != null)
            {
                if (theme != null) theme.ApplyBody(texts[i]);
                else if (m_Font != null) texts[i].font = m_Font;
            }

        if (theme != null)
        {
            theme.ApplyHeading(m_Title);
            theme.ApplyHeading(m_Count);
        }
        ApplyDetachedOverlayLanguage(theme, m_Font);

        if (m_EmptyText != null)
        {
            m_EmptyText.enableAutoSizing = true;
            m_EmptyText.fontSizeMin = 14f;
            m_EmptyText.fontSizeMax = 20f;
        }

        if (m_Title != null) m_Title.text = string.Empty;
        if (m_Eyebrow != null) m_Eyebrow.text = BuildInventoryHudCopy.BuildEyebrow(language);
        if (m_Subtitle != null) m_Subtitle.text = string.Empty;
        if (m_DetailSectionLabel != null) m_DetailSectionLabel.text = string.Empty;
        if (m_CurrentAreaLabel != null) m_CurrentAreaLabel.text = BuildInventoryHudCopy.CurrentArea(language, m_IsIndoor);
        if (m_Search != null && m_Search.placeholder is TMP_Text placeholder)
            placeholder.text = BuildInventoryHudCopy.Search(language);
        if (m_CategoryLabel != null) m_CategoryLabel.text = BuildInventoryHudCopy.CategoryLabel(language);
        if (m_RarityLabel != null) m_RarityLabel.text = BuildInventoryHudCopy.RarityLabel(language);
        RebuildDropdownOptions();
        RefreshStaticLabels();
        RefreshRowsAndDetailText();
        ApplyResponsiveLayout();
    }

    void ApplyDetachedOverlayLanguage(OasHudThemeRuntime theme, TMP_FontAsset fallbackFont)
    {
        ApplyOverlayFont(m_PlacementReasonText, theme, fallbackFont);
        ApplyOverlayFont(m_ConfirmText, theme, fallbackFont);
        ApplyOverlayFont(m_ConfirmAcceptLabel, theme, fallbackFont);
        ApplyOverlayFont(m_ConfirmCancelLabel, theme, fallbackFont);
    }

    static void ApplyOverlayFont(TMP_Text text, OasHudThemeRuntime theme, TMP_FontAsset fallbackFont)
    {
        if (text == null) return;
        if (theme != null) theme.ApplyBody(text);
        else if (fallbackFont != null) text.font = fallbackFont;
    }

    public void SetContext(bool indoor)
    {
        m_IsIndoor = indoor;
        if (m_CurrentAreaLabel != null)
            m_CurrentAreaLabel.text = BuildInventoryHudCopy.CurrentArea(m_Language, indoor);
    }

    public void SetBuildVisible(bool visible)
    {
        if (m_BuildPanel == null) return;
        m_RuntimeVisible = visible;
        m_BuildPanel.gameObject.SetActive(visible);
        if (m_BuildCanvasGroup != null)
        {
            m_BuildCanvasGroup.alpha = visible ? 1f : 0f;
            m_BuildCanvasGroup.interactable = visible;
            m_BuildCanvasGroup.blocksRaycasts = visible;
        }
    }

    public void SetPlacementReason(string reason)
    {
        if (m_PlacementReasonRoot == null || m_PlacementReasonText == null) return;
        string next = reason ?? string.Empty;
        bool visible = !string.IsNullOrEmpty(next);
        if (m_PlacementReason == next && m_PlacementReasonRoot.gameObject.activeSelf == visible)
            return;

        m_PlacementReason = next;
        if (m_PlacementReasonText.text != next)
            m_PlacementReasonText.text = next;
        m_PlacementReasonRoot.gameObject.SetActive(visible);
    }

    internal BuildInventoryHudFilter CurrentFilter => new BuildInventoryHudFilter(
        m_Search != null ? m_Search.text : string.Empty,
        m_Category != null ? m_Category.value : 0,
        m_Rarity != null ? m_Rarity.value : 0,
        m_ShowUnavailable);

    public void ResetFilters()
    {
        m_SuppressFilterCallbacks = true;
        if (m_Search != null) m_Search.SetTextWithoutNotify(string.Empty);
        if (m_Category != null) m_Category.SetValueWithoutNotify(0);
        if (m_Rarity != null) m_Rarity.SetValueWithoutNotify(0);
        m_ShowUnavailable = false;
        m_SuppressFilterCallbacks = false;
        RefreshStaticLabels();
        NotifyFiltersChanged();
    }

    internal void SetEntries(
        IReadOnlyList<BuildInventoryHudEntry> entries,
        int selectedDataIndex,
        int selectedDisplayIndex)
    {
        m_Entries.Clear();
        if (entries != null)
        {
            for (int i = 0; i < entries.Count; i++)
                if (entries[i] != null && entries[i].Data != null) m_Entries.Add(entries[i]);
        }

        EnsureRowCount(m_Entries.Count);
        m_SelectedDisplayIndex = selectedDisplayIndex;
        m_SelectedDataIndex = selectedDisplayIndex >= 0 && selectedDisplayIndex < m_Entries.Count
            ? m_Entries[selectedDisplayIndex].DataIndex
            : selectedDataIndex;

        for (int i = 0; i < m_Rows.Count; i++)
        {
            bool active = i < m_Entries.Count;
            m_Rows[i].gameObject.SetActive(active);
            if (active)
                m_Rows[i].Bind(m_Entries[i], i, i == m_SelectedDisplayIndex, m_Theme, m_Font, m_Language);
        }

        if (m_Count != null)
            m_Count.text = BuildInventoryHudCopy.ResultCount(m_Language, m_Entries.Count);
        if (m_EmptyText != null)
        {
            m_EmptyText.gameObject.SetActive(m_Entries.Count == 0);
            m_EmptyText.text = BuildInventoryHudCopy.Empty(m_Language);
        }

        RefreshDetail();
        LayoutRebuilder.ForceRebuildLayoutImmediate(m_ListContent);
    }

    public void SetInputPrompts(string placePrompt, string cancelPrompt)
    {
        m_PlacePrompt = placePrompt ?? string.Empty;
        m_CancelPrompt = cancelPrompt ?? string.Empty;
        RefreshStaticLabels();
    }

    public bool IsFilterEditing()
    {
        return (m_Search != null && m_Search.isFocused) ||
               (m_Category != null && m_Category.IsExpanded) ||
               (m_Rarity != null && m_Rarity.IsExpanded);
    }

    public bool TryCancelFilterEditing()
    {
        if (m_Category != null && m_Category.IsExpanded)
        {
            m_Category.Hide();
            SelectGameObject(m_Category.gameObject);
            return true;
        }

        if (m_Rarity != null && m_Rarity.IsExpanded)
        {
            m_Rarity.Hide();
            SelectGameObject(m_Rarity.gameObject);
            return true;
        }

        if (m_Search == null || !m_Search.isFocused) return false;
        m_Search.DeactivateInputField();
        SelectGameObject(m_SelectedDisplayIndex >= 0 && m_SelectedDisplayIndex < m_Rows.Count
            ? m_Rows[m_SelectedDisplayIndex].gameObject
            : m_ClearButton.gameObject);
        return true;
    }

    public void AddNavigationTargets(List<GameObject> targets)
    {
        if (targets == null) return;
        if (IsConfirmationVisible)
        {
            AddTarget(targets, m_ConfirmCancelButton);
            AddTarget(targets, m_ConfirmAcceptButton);
            return;
        }

        if (!IsBuildVisible) return;
        AddTarget(targets, m_Search);
        AddTarget(targets, m_Category);
        AddTarget(targets, m_Rarity);
        AddTarget(targets, m_UnavailableButton);
        AddTarget(targets, m_ClearButton);
        for (int i = 0; i < m_Rows.Count; i++)
            if (m_Rows[i].gameObject.activeInHierarchy) AddTarget(targets, m_Rows[i].Button);
        AddTarget(targets, m_PlaceButton);
        AddTarget(targets, m_TerrainButton);
        AddTarget(targets, m_ShopButton);
        AddTarget(targets, m_CloseButton);
    }

    public void RevealSelection(GameObject selected)
    {
        if (!IsBuildVisible || selected == null || m_ListScroll == null ||
            m_ListScroll.viewport == null || m_ListContent == null)
            return;

        BuildInventoryHudRowView row = null;
        for (int i = 0; i < m_Rows.Count; i++)
        {
            if (selected == m_Rows[i].gameObject || selected.transform.IsChildOf(m_Rows[i].transform))
            {
                row = m_Rows[i];
                break;
            }
        }
        if (row == null) return;

        Bounds bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(m_ListScroll.viewport, row.Rect);
        Rect view = m_ListScroll.viewport.rect;
        float shift = bounds.max.y > view.yMax ? view.yMax - bounds.max.y
            : bounds.min.y < view.yMin ? view.yMin - bounds.min.y : 0f;
        if (Mathf.Abs(shift) <= 0.01f) return;

        Vector2 position = m_ListContent.anchoredPosition;
        position.y = Mathf.Clamp(position.y + shift, 0f,
            Mathf.Max(0f, m_ListContent.rect.height - m_ListScroll.viewport.rect.height));
        m_ListContent.anchoredPosition = position;
    }

    public void FocusDefault()
    {
        if (EventSystem.current == null) return;
        GameObject target = m_SelectedDisplayIndex >= 0 && m_SelectedDisplayIndex < m_Rows.Count
            ? m_Rows[m_SelectedDisplayIndex].gameObject
            : m_Search != null ? m_Search.gameObject : m_CloseButton.gameObject;
        EventSystem.current.SetSelectedGameObject(target);
    }

    public bool ShowConfirmation(
        string text,
        string confirmLabel,
        string cancelLabel,
        GameObject opener,
        Action accepted,
        Action cancelled)
    {
        if (!HasSavedConfirmationReferences())
        {
            Debug.LogError("[OAS HUD] 確認窓の保存済み参照が不足しています。OasGameHudAuthoringを実行してください。", this);
            return false;
        }
        m_ConfirmationOpener = opener;
        m_ConfirmationAccepted = accepted;
        m_ConfirmationCancelled = cancelled;
        m_ConfirmText.text = text ?? string.Empty;
        m_ConfirmAcceptLabel.text = confirmLabel ?? BuildInventoryHudCopy.Confirm(m_Language);
        m_ConfirmCancelLabel.text = cancelLabel ?? BuildInventoryHudCopy.Cancel(m_Language);
        ApplyConfirmationBackdrop();
        SetConfirmationBusy(false);
        m_ConfirmRoot.gameObject.SetActive(true);
        m_ConfirmRoot.SetAsLastSibling();
        DroneCameraFilterCtrl.RegisterUiExclusion(m_ConfirmPanel, 9f);
        SelectGameObject(m_ConfirmCancelButton.gameObject);
        return true;
    }

    bool HasSavedConfirmationReferences()
    {
        return m_ConfirmRoot != null && m_ConfirmPanel != null && m_ConfirmText != null &&
               m_ConfirmAcceptButton != null && m_ConfirmCancelButton != null &&
               m_ConfirmAcceptLabel != null && m_ConfirmCancelLabel != null;
    }

    void ApplyConfirmationBackdrop()
    {
        if (m_ConfirmRoot == null || !m_ConfirmRoot.TryGetComponent(out Image backdrop)) return;
        // 暗幕は共通の面・文字色とは分ける。旧Prefabの茶色が水色へ置換されても開く際に復元する。
        backdrop.material = null;
        backdrop.sprite = null;
        backdrop.color = new Color(0f, 0f, 0f, 0.72f);
        backdrop.raycastTarget = true;
    }

    public bool CancelConfirmation()
    {
        if (!IsConfirmationVisible) return false;
        HideConfirmation(false);
        return true;
    }

    public void DismissConfirmation()
    {
        if (IsConfirmationVisible) CloseConfirmation(false);
    }

    public void SetConfirmationBusy(bool busy)
    {
        if (m_ConfirmAcceptButton != null) m_ConfirmAcceptButton.interactable = !busy;
        if (m_ConfirmCancelButton != null) m_ConfirmCancelButton.interactable = !busy;
    }

#if UNITY_EDITOR
    /// <summary>Authoringツールからだけ呼び、固定HierarchyとSerializeField参照を保存する。</summary>
    public void EditorRebuildSavedHierarchy()
    {
        if (Application.isPlaying)
            throw new InvalidOperationException("Play中はOAS HUDを再構築できません。");

        for (int i = transform.childCount - 1; i >= 0; i--)
            DestroyImmediate(transform.GetChild(i).gameObject);
        m_Rows.Clear();
        m_RuntimeEventsBound = false;
        BuildUi();
        ClearAuthoringOnlyListeners();
    }

    public void EditorApplyPreviewLanguage(
        TMP_FontAsset bodyFont, TMP_FontAsset headingFont, LocalizationLanguage language)
    {
        if (Application.isPlaying)
            throw new InvalidOperationException("Play中は建築HUDプレビューを更新できません。");
        ApplyLanguage(null, bodyFont, language);
        ApplyEditorFont(m_Title, headingFont);
        ApplyEditorFont(m_Count, headingFont);
        if (m_Count != null) m_Count.text = BuildInventoryHudCopy.ResultCount(language, 5);
        if (m_EmptyText != null) m_EmptyText.text = BuildInventoryHudCopy.Empty(language);
        if (m_DetailName != null) m_DetailName.text = BuildInventoryHudCopy.SelectedItem(language);
        if (m_DetailStars != null) m_DetailStars.text = BuildInventoryHudCopy.RarityDetail(language, 2);
        if (m_DetailCounts != null) m_DetailCounts.text = BuildInventoryHudCopy.Counts(language, 3, 1);
        if (m_DetailReason != null)
            m_DetailReason.text = BuildInventoryHudCopy.Reason(
                language, BuildInventoryHudUnavailableReason.IndoorOnly);
        if (m_DetailDescription != null) m_DetailDescription.text = BuildInventoryHudCopy.BuildDescription(language);
        if (m_ConfirmText != null)
            m_ConfirmText.text = BuildInventoryHudCopy.PurchaseConfirmation(
                language, BuildInventoryHudCopy.SelectedItem(language), 1, 400, true);
        if (m_ConfirmAcceptLabel != null) m_ConfirmAcceptLabel.text = BuildInventoryHudCopy.Confirm(language);
        if (m_ConfirmCancelLabel != null) m_ConfirmCancelLabel.text = BuildInventoryHudCopy.Cancel(language);
    }

    static void ApplyEditorFont(TMP_Text text, TMP_FontAsset font)
    {
        if (text == null || font == null) return;
        text.font = font;
        text.fontSharedMaterial = font.material;
    }

    void ClearAuthoringOnlyListeners()
    {
        Button[] buttons = GetComponentsInChildren<Button>(true);
        for (int i = 0; i < buttons.Length; i++) buttons[i].onClick.RemoveAllListeners();
        if (m_Search != null) m_Search.onValueChanged.RemoveAllListeners();
        if (m_Category != null) m_Category.onValueChanged.RemoveAllListeners();
        if (m_Rarity != null) m_Rarity.onValueChanged.RemoveAllListeners();
    }
#endif

    void BuildUi()
    {
        RectTransform root = transform as RectTransform;
        root.anchorMin = Vector2.zero;
        root.anchorMax = Vector2.one;
        root.offsetMin = Vector2.zero;
        root.offsetMax = Vector2.zero;

        m_BuildPanel = CreateRect(transform, "BuildInventoryPanel");
        SetAnchors(m_BuildPanel, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        OasHudTheme.AddSurface(m_BuildPanel.gameObject, Brown, 9f, 1f);
        DroneCameraFilterCtrl.RegisterUiExclusion(m_BuildPanel, 9f);
        m_BuildCanvasGroup = m_BuildPanel.gameObject.AddComponent<CanvasGroup>();

        m_PanelLayout = m_BuildPanel.gameObject.AddComponent<VerticalLayoutGroup>();
        m_PanelLayout.padding = new RectOffset(20, 20, 18, 10);
        m_PanelLayout.spacing = 8f;
        m_PanelLayout.childControlWidth = true;
        m_PanelLayout.childControlHeight = true;
        m_PanelLayout.childForceExpandWidth = true;
        m_PanelLayout.childForceExpandHeight = false;

        RectTransform header = CreateLayoutRect(m_BuildPanel, "Header", 104f, out m_HeaderLayout);
        m_HeaderRect = header;
        RectTransform symbol = CreateRect(header, "ServiceSymbol");
        SetAnchors(symbol, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(4f, -50f), new Vector2(50f, -4f));
        OasHudTheme.AddSurface(symbol.gameObject, Orange, 5f);
        OasHudTheme.AddHouseGlyph(symbol, Brown, Orange);
        m_Eyebrow = CreateText(header, "Eyebrow", string.Empty, 10f, TextAlignmentOptions.TopLeft, CreamMuted);
        m_Eyebrow.characterSpacing = 8f;
        SetAnchors(m_Eyebrow.rectTransform, new Vector2(0f, 1f), Vector2.one, new Vector2(68f, -25f), new Vector2(-54f, -4f));
        m_Title = CreateText(header, "Title", string.Empty, 30f, TextAlignmentOptions.TopLeft, new Color32(242, 196, 135, 255));
        m_Title.enableAutoSizing = true;
        m_Title.fontSizeMin = 22f;
        m_Title.fontSizeMax = 30f;
        m_Title.textWrappingMode = TextWrappingModes.NoWrap;
        m_Title.overflowMode = TextOverflowModes.Overflow;
        SetAnchors(m_Title.rectTransform, new Vector2(0f, 1f), Vector2.one, new Vector2(68f, -72f), new Vector2(-54f, -20f));
        m_Subtitle = CreateText(header, "Subtitle", string.Empty, 12f, TextAlignmentOptions.TopLeft, CreamMuted);
        m_Subtitle.textWrappingMode = TextWrappingModes.NoWrap;
        m_Subtitle.overflowMode = TextOverflowModes.Ellipsis;
        SetAnchors(m_Subtitle.rectTransform, new Vector2(0f, 1f), Vector2.one, new Vector2(68f, -102f), new Vector2(-54f, -72f));
        m_CloseButton = CreateButton(header, "Close", out m_CloseLabel, () => CloseRequested?.Invoke());
        SetAnchors(m_CloseButton.transform as RectTransform, Vector2.one, Vector2.one,
            new Vector2(-42f, -36f), new Vector2(-4f, -4f));
        m_CloseLabel.text = "×";
        m_CloseLabel.fontSize = 18f;
        m_CloseLabel.overflowMode = TextOverflowModes.Overflow;

        RectTransform tabs = CreateLayoutRect(m_BuildPanel, "CatalogueTabs", 40f, out m_TabsLayout);
        m_ShopTabButton = CreateButton(tabs, "ShopTab", out TMP_Text shopTabLabel, () => ShopRequested?.Invoke());
        shopTabLabel.text = BuildInventoryHudCopy.ShopTab(m_Language);
        SetAnchors(m_ShopTabButton.transform as RectTransform, Vector2.zero, new Vector2(0.22f, 1f), Vector2.zero, new Vector2(-5f, 0f));
        m_BuildTabButton = CreateButton(tabs, "BuildTab", out m_BuildTabLabel, null);
        m_BuildTabLabel.text = BuildInventoryHudCopy.BuildTab(m_Language);
        SetAnchors(m_BuildTabButton.transform as RectTransform, new Vector2(0.22f, 0f), new Vector2(0.44f, 1f), new Vector2(5f, 0f), Vector2.zero);
        m_BuildTabButton.interactable = false;
        OasHudTheme.ApplyFlatTab(m_ShopTabButton, shopTabLabel, false);
        OasHudTheme.ApplyFlatTab(m_BuildTabButton, m_BuildTabLabel, true);

        RectTransform filters = CreateLayoutRect(m_BuildPanel, "Filters", 82f, out m_FiltersLayout);
        m_FiltersRect = filters;
        m_Search = CreateInputField(filters, "Search");
        SetAnchors(m_Search.transform as RectTransform, new Vector2(0f, 0.48f), new Vector2(0.48f, 1f), Vector2.zero, new Vector2(-5f, 0f));
        m_Category = CreateDropdown(filters, "Category");
        SetAnchors(m_Category.transform as RectTransform, new Vector2(0.48f, 0.48f), new Vector2(0.76f, 1f), new Vector2(5f, 0f), new Vector2(-5f, 0f));
        m_Rarity = CreateDropdown(filters, "Rarity");
        SetAnchors(m_Rarity.transform as RectTransform, new Vector2(0.76f, 0.48f), Vector2.one, new Vector2(5f, 0f), Vector2.zero);
        m_CategoryLabel = CreateText(filters, "CategoryLabel", string.Empty, 10f, TextAlignmentOptions.TopLeft, CreamMuted);
        m_RarityLabel = CreateText(filters, "RarityLabel", string.Empty, 10f, TextAlignmentOptions.TopLeft, CreamMuted);
        m_CategoryLabel.textWrappingMode = TextWrappingModes.NoWrap;
        m_RarityLabel.textWrappingMode = TextWrappingModes.NoWrap;
        m_CategoryLabel.overflowMode = TextOverflowModes.Overflow;
        m_RarityLabel.overflowMode = TextOverflowModes.Overflow;
        m_Count = CreateText(filters, "Count", string.Empty, 12f, TextAlignmentOptions.MidlineLeft, Cream);
        SetAnchors(m_Count.rectTransform, Vector2.zero, new Vector2(0.28f, 0.38f), new Vector2(2f, 0f), Vector2.zero);
        m_UnavailableButton = CreateButton(filters, "Unavailable", out m_UnavailableLabel, OnToggleUnavailable);
        SetAnchors(m_UnavailableButton.transform as RectTransform, new Vector2(0.38f, 0f), new Vector2(0.7f, 0.38f), Vector2.zero, new Vector2(-5f, 0f));
        m_ClearButton = CreateButton(filters, "Clear", out m_ClearLabel, ResetFilters);
        SetAnchors(m_ClearButton.transform as RectTransform, new Vector2(0.7f, 0f), new Vector2(1f, 0.38f), new Vector2(5f, 0f), Vector2.zero);
        m_UnavailableLabel.fontSize = 13f;
        m_ClearLabel.fontSize = 13f;
        m_UnavailableLabel.overflowMode = TextOverflowModes.Overflow;
        m_ClearLabel.overflowMode = TextOverflowModes.Overflow;

        ApplySavedFilterGeometry();

        m_Search.onValueChanged.AddListener(_ => NotifyFiltersChanged());
        m_Category.onValueChanged.AddListener(_ => NotifyFiltersChanged());
        m_Rarity.onValueChanged.AddListener(_ => NotifyFiltersChanged());

        RectTransform listPane = CreateRect(m_BuildPanel, "ListPane");
        m_ListLayout = listPane.gameObject.AddComponent<LayoutElement>();
        m_ListLayout.flexibleHeight = 1f;
        m_ListLayout.minHeight = 108f;
        OasHudTheme.AddSurface(listPane.gameObject, BrownDeep, 6f);
        m_ListScroll = CreateScrollRect(listPane, out m_ListContent);
        var rowTemplateObject = new GameObject("InventoryRowTemplate", typeof(RectTransform));
        rowTemplateObject.transform.SetParent(m_ListContent, false);
        m_RowTemplate = rowTemplateObject.AddComponent<BuildInventoryHudRowView>();
        m_RowTemplate.EditorBuildSavedHierarchy(this, 0);
        m_RowTemplate.gameObject.SetActive(false);
        m_EmptyText = CreateText(listPane, "Empty", string.Empty, 20f, TextAlignmentOptions.Center, CreamMuted);
        m_EmptyText.textWrappingMode = TextWrappingModes.Normal;
        SetAnchors(m_EmptyText.rectTransform, new Vector2(0.08f, 0.2f), new Vector2(0.92f, 0.8f), Vector2.zero, Vector2.zero);

        RectTransform detail = CreateLayoutRect(m_BuildPanel, "DetailPane", 168f, out m_DetailLayout);
        OasHudTheme.AddSurface(detail.gameObject, BrownDeep, 0f, 1f);

        m_DetailSectionLabel = CreateText(detail, "SectionLabel", string.Empty, 10f, TextAlignmentOptions.TopLeft, CreamMuted);
        SetAnchors(m_DetailSectionLabel.rectTransform, new Vector2(0f, 1f), Vector2.one,
            new Vector2(112f, -22f), new Vector2(-12f, -3f));

        m_DetailIcon = CreateImage(detail, "Icon", Color.white);
        SetAnchors(m_DetailIcon.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(12f, -111f), new Vector2(100f, -23f));
        m_DetailIcon.preserveAspect = true;
        m_DetailName = CreateText(detail, "Name", string.Empty, 17f, TextAlignmentOptions.TopLeft, Cream);
        m_DetailName.textWrappingMode = TextWrappingModes.Normal;
        SetAnchors(m_DetailName.rectTransform, new Vector2(0f, 1f), Vector2.one, new Vector2(112f, -51f), new Vector2(-12f, -22f));
        m_DetailStars = CreateText(detail, "Stars", string.Empty, 11f, TextAlignmentOptions.TopLeft, Orange);
        SetAnchors(m_DetailStars.rectTransform, new Vector2(0f, 1f), Vector2.one, new Vector2(112f, -77f), new Vector2(-12f, -51f));
        m_DetailCounts = CreateText(detail, "Counts", string.Empty, 16f, TextAlignmentOptions.TopLeft, Cream);
        SetAnchors(m_DetailCounts.rectTransform, new Vector2(0f, 0f), new Vector2(0.46f, 0f), new Vector2(112f, 8f), new Vector2(0f, 34f));
        m_DetailReason = CreateText(detail, "Reason", string.Empty, 13f, TextAlignmentOptions.TopLeft, Orange);
        m_DetailReason.textWrappingMode = TextWrappingModes.Normal;
        SetAnchors(m_DetailReason.rectTransform, new Vector2(0.46f, 0f), new Vector2(1f, 0f), Vector2.zero, new Vector2(-12f, 34f));

        RectTransform descriptionViewport = CreateRect(detail, "DescriptionViewport");
        SetAnchors(descriptionViewport, new Vector2(0f, 0f), Vector2.one, new Vector2(112f, 38f), new Vector2(-12f, -79f));
        Image descriptionMaskImage = descriptionViewport.gameObject.AddComponent<Image>();
        descriptionMaskImage.color = Color.white;
        descriptionViewport.gameObject.AddComponent<Mask>().showMaskGraphic = false;
        ScrollRect descriptionScroll = descriptionViewport.gameObject.AddComponent<ScrollRect>();
        descriptionScroll.horizontal = false;
        descriptionScroll.vertical = true;
        descriptionScroll.movementType = ScrollRect.MovementType.Clamped;
        RectTransform descriptionContent = CreateRect(descriptionViewport, "Content");
        descriptionContent.anchorMin = new Vector2(0f, 1f);
        descriptionContent.anchorMax = Vector2.one;
        descriptionContent.pivot = new Vector2(0.5f, 1f);
        descriptionContent.anchoredPosition = Vector2.zero;
        descriptionContent.sizeDelta = Vector2.zero;
        VerticalLayoutGroup descriptionLayout = descriptionContent.gameObject.AddComponent<VerticalLayoutGroup>();
        descriptionLayout.childControlWidth = true;
        descriptionLayout.childControlHeight = true;
        descriptionLayout.childForceExpandWidth = true;
        descriptionLayout.childForceExpandHeight = false;
        ContentSizeFitter descriptionFitter = descriptionContent.gameObject.AddComponent<ContentSizeFitter>();
        descriptionFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        m_DetailDescription = CreateText(descriptionContent, "Description", string.Empty, 13f, TextAlignmentOptions.TopLeft, Cream);
        m_DetailDescription.textWrappingMode = TextWrappingModes.Normal;
        m_DetailDescription.overflowMode = TextOverflowModes.Overflow;
        descriptionScroll.viewport = descriptionViewport;
        descriptionScroll.content = descriptionContent;

        RectTransform footer = CreateLayoutRect(m_BuildPanel, "Checkout", 64f, out m_FooterLayout);
        OasHudTheme.AddSurface(footer.gameObject, BrownSoft, 0f, 1f);
        m_TerrainButton = CreateButton(footer, "Terrain", out m_TerrainLabel, () => TerrainRequested?.Invoke());
        SetAnchors(m_TerrainButton.transform as RectTransform, new Vector2(0f, 0.1f), new Vector2(0.2f, 0.9f), new Vector2(8f, 0f), new Vector2(-4f, 0f));
        m_CurrentAreaLabel = CreateText(footer, "CurrentArea", string.Empty, 13f, TextAlignmentOptions.MidlineLeft, CreamMuted);
        SetAnchors(m_CurrentAreaLabel.rectTransform, new Vector2(0.23f, 0f), new Vector2(0.62f, 1f), Vector2.zero, Vector2.zero);
        m_PlaceButton = CreateButton(footer, "Place", out m_PlaceLabel, OnPlace);
        SetAnchors(m_PlaceButton.transform as RectTransform, new Vector2(0.7f, 0.1f), new Vector2(1f, 0.9f), new Vector2(4f, 0f), new Vector2(-8f, 0f));
        RestylePrimary(m_PlaceButton);
        m_ShopButton = m_ShopTabButton;
        m_ShopLabel = shopTabLabel;

        BuildPlacementReasonUi();
        BuildConfirmationUi();
        ApplyResponsiveLayout();
        m_BuildPanel.gameObject.SetActive(false);
    }

    public bool IsAnyDropdownExpanded() =>
        (m_Category != null && m_Category.IsExpanded) ||
        (m_Rarity != null && m_Rarity.IsExpanded);

    public void SetConfirmationPreview(bool visible)
    {
        if (Application.isPlaying || m_ConfirmRoot == null) return;
        if (visible) ApplyConfirmationBackdrop();
        m_ConfirmRoot.gameObject.SetActive(visible);
    }

    void OnRectTransformDimensionsChange()
    {
        if (m_BuildPanel != null) ApplyResponsiveLayout();
    }

    void OnDestroy()
    {
        DroneCameraFilterCtrl.UnregisterUiExclusion(m_BuildPanel);
        DroneCameraFilterCtrl.UnregisterUiExclusion(m_ConfirmPanel);
    }

    internal void RefreshResponsiveLayout()
    {
        ApplyResponsiveLayout();
    }

    public void SetCompactLayout(bool compact)
    {
        bool changed = m_IsCompactLayout != compact;
        m_IsCompactLayout = compact;
        if (m_BuildPanel != null)
            LayoutRebuilder.ForceRebuildLayoutImmediate(m_BuildPanel);
        ApplySavedFilterGeometry();
        if (changed) RefreshDetail();
    }

    public void ApplyRowHeight(float height)
    {
        if (height <= 0f || Mathf.Approximately(m_AppliedRowHeight, height)) return;
        m_AppliedRowHeight = height;
        for (int i = 0; i < m_Rows.Count; i++) m_Rows[i].SetRowHeight(height);
    }

    void ApplyResponsiveLayout()
    {
        ApplySavedFilterGeometry();
        UseSavedLayout();
    }

    void ApplySavedFilterGeometry()
    {
        if (m_FiltersRect == null || m_Search == null || m_Category == null || m_Rarity == null ||
            m_CategoryLabel == null || m_RarityLabel == null || m_Count == null ||
            m_UnavailableButton == null || m_ClearButton == null)
            return;
        float height = Mathf.Max(70f, m_FiltersRect.rect.height);
        float labelHeight = 14f;
        float controlHeight = Mathf.Max(34f, height - 36f);
        float bottomTop = labelHeight + controlHeight + 2f;
        float bottomHeight = Mathf.Max(18f, height - bottomTop);

        SetAnchors(m_Search.transform as RectTransform, Vector2.up, Vector2.up,
            new Vector2(0f, -labelHeight - controlHeight),
            new Vector2(m_FiltersRect.rect.width * 0.48f - 5f, -labelHeight));
        SetAnchors(m_Category.transform as RectTransform, Vector2.up, Vector2.up,
            new Vector2(m_FiltersRect.rect.width * 0.48f + 5f, -labelHeight - controlHeight),
            new Vector2(m_FiltersRect.rect.width * 0.76f - 5f, -labelHeight));
        SetAnchors(m_Rarity.transform as RectTransform, Vector2.up, Vector2.up,
            new Vector2(m_FiltersRect.rect.width * 0.76f + 5f, -labelHeight - controlHeight),
            new Vector2(m_FiltersRect.rect.width, -labelHeight));
        SetAnchors(m_CategoryLabel.rectTransform, Vector2.up, Vector2.up,
            new Vector2(m_FiltersRect.rect.width * 0.48f + 7f, -labelHeight),
            new Vector2(m_FiltersRect.rect.width * 0.76f - 7f, 0f));
        SetAnchors(m_RarityLabel.rectTransform, Vector2.up, Vector2.up,
            new Vector2(m_FiltersRect.rect.width * 0.76f + 7f, -labelHeight),
            new Vector2(m_FiltersRect.rect.width - 7f, 0f));
        SetAnchors(m_Count.rectTransform, Vector2.up, Vector2.up,
            new Vector2(2f, -bottomTop - bottomHeight),
            new Vector2(m_FiltersRect.rect.width * 0.28f, -bottomTop));
        SetAnchors(m_UnavailableButton.transform as RectTransform, Vector2.up, Vector2.up,
            new Vector2(m_FiltersRect.rect.width * 0.3f, -bottomTop - bottomHeight),
            new Vector2(m_FiltersRect.rect.width * 0.68f - 5f, -bottomTop));
        SetAnchors(m_ClearButton.transform as RectTransform, Vector2.up, Vector2.up,
            new Vector2(m_FiltersRect.rect.width * 0.68f + 5f, -bottomTop - bottomHeight),
            new Vector2(m_FiltersRect.rect.width, -bottomTop));
    }

    public void SetBuildLogicalVisible(bool visible)
    {
        m_RuntimeVisible = visible;
    }

    bool UseSavedLayout()
    {
        if (m_BuildPanel != null) LayoutRebuilder.MarkLayoutForRebuild(m_BuildPanel);
        return true;
    }

    void BuildPlacementReasonUi()
    {
        m_PlacementReasonRoot = CreateRect(transform, "BuildPlacementReason");
        m_PlacementReasonRoot.anchorMin = m_PlacementReasonRoot.anchorMax = new Vector2(0.5f, 0f);
        m_PlacementReasonRoot.pivot = new Vector2(0.5f, 0.5f);
        m_PlacementReasonRoot.anchoredPosition = new Vector2(0f, 302f);
        m_PlacementReasonRoot.sizeDelta = new Vector2(720f, 52f);

        OasRoundedGraphic background = OasHudTheme.AddSurface(m_PlacementReasonRoot.gameObject, BrownDeep, 6f, 1f);
        background.raycastTarget = false;

        m_PlacementReasonText = CreateText(
            m_PlacementReasonRoot, "Reason", string.Empty, 20f,
            TextAlignmentOptions.Center, Orange);
        m_PlacementReasonText.enableAutoSizing = true;
        m_PlacementReasonText.fontSizeMin = 14f;
        m_PlacementReasonText.fontSizeMax = 20f;
        m_PlacementReasonText.textWrappingMode = TextWrappingModes.Normal;
        m_PlacementReasonText.overflowMode = TextOverflowModes.Overflow;
        SetAnchors(m_PlacementReasonText.rectTransform, Vector2.zero, Vector2.one,
            new Vector2(14f, 5f), new Vector2(-14f, -5f));
        m_PlacementReasonRoot.gameObject.SetActive(false);
    }

    void BuildConfirmationUi()
    {
        m_ConfirmRoot = CreateRect(transform, "InventoryHudConfirmation");
        SetAnchors(m_ConfirmRoot, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        Image blocker = m_ConfirmRoot.gameObject.AddComponent<Image>();
        blocker.color = new Color(0f, 0f, 0f, 0.72f);
        blocker.raycastTarget = true;

        RectTransform panel = CreateRect(m_ConfirmRoot, "Panel");
        m_ConfirmPanel = panel;
        panel.anchorMin = panel.anchorMax = new Vector2(0.5f, 0.5f);
        panel.pivot = new Vector2(0.5f, 0.5f);
        panel.sizeDelta = new Vector2(650f, 330f);
        OasHudTheme.AddSurface(panel.gameObject, Brown, 9f, 1f);

        m_ConfirmText = CreateText(panel, "Message", string.Empty, 24f, TextAlignmentOptions.Center, Cream);
        m_ConfirmText.textWrappingMode = TextWrappingModes.Normal;
        SetAnchors(m_ConfirmText.rectTransform, new Vector2(0.08f, 0.33f), new Vector2(0.92f, 0.9f), Vector2.zero, Vector2.zero);
        m_ConfirmCancelButton = CreateButton(panel, "Cancel", out m_ConfirmCancelLabel, () => HideConfirmation(false));
        SetAnchors(m_ConfirmCancelButton.transform as RectTransform, new Vector2(0.08f, 0.08f), new Vector2(0.47f, 0.28f), Vector2.zero, Vector2.zero);
        m_ConfirmAcceptButton = CreateButton(panel, "Confirm", out m_ConfirmAcceptLabel, () => HideConfirmation(true));
        SetAnchors(m_ConfirmAcceptButton.transform as RectTransform, new Vector2(0.53f, 0.08f), new Vector2(0.92f, 0.28f), Vector2.zero, Vector2.zero);
        RestylePrimary(m_ConfirmAcceptButton);
        m_ConfirmRoot.gameObject.SetActive(false);
    }

    void RebuildDropdownOptions()
    {
        if (m_Category == null || m_Rarity == null) return;
        int categoryValue = m_Category.value;
        int rarityValue = m_Rarity.value;
        m_SuppressFilterCallbacks = true;
        m_Category.ClearOptions();
        m_Category.AddOptions(new List<string>
        {
            BuildInventoryHudCopy.CategoryAll(m_Language),
            BuildInventoryHudCopy.Category(m_Language, GreenCategory.Furniture),
            BuildInventoryHudCopy.Category(m_Language, GreenCategory.Vegetation),
            BuildInventoryHudCopy.Category(m_Language, GreenCategory.Natural),
            BuildInventoryHudCopy.Category(m_Language, GreenCategory.Structure),
        });
        m_Rarity.ClearOptions();
        m_Rarity.AddOptions(new List<string>
        {
            BuildInventoryHudCopy.RarityAll(m_Language),
            BuildInventoryHudCopy.RarityFilter(m_Language, 1),
            BuildInventoryHudCopy.RarityFilter(m_Language, 2),
            BuildInventoryHudCopy.RarityFilter(m_Language, 3),
        });
        m_Category.SetValueWithoutNotify(Mathf.Clamp(categoryValue, 0, 4));
        m_Rarity.SetValueWithoutNotify(Mathf.Clamp(rarityValue, 0, 3));
        m_Category.RefreshShownValue();
        m_Rarity.RefreshShownValue();
        m_SuppressFilterCallbacks = false;
    }

    void RefreshStaticLabels()
    {
        if (m_UnavailableLabel != null)
            m_UnavailableLabel.text = BuildInventoryHudCopy.ShowUnavailable(m_Language, m_ShowUnavailable);
        if (m_ClearLabel != null) m_ClearLabel.text = BuildInventoryHudCopy.ClearFilters(m_Language);
        if (m_TerrainLabel != null) m_TerrainLabel.text = BuildInventoryHudCopy.Terrain(m_Language);
        if (m_ShopLabel != null) m_ShopLabel.text = BuildInventoryHudCopy.ShopTab(m_Language);
        if (m_BuildTabLabel != null) m_BuildTabLabel.text = BuildInventoryHudCopy.BuildTab(m_Language);
        if (m_CloseLabel != null) m_CloseLabel.text = "×";
        if (m_CurrentAreaLabel != null)
            m_CurrentAreaLabel.text = BuildInventoryHudCopy.CurrentArea(m_Language, m_IsIndoor);
        if (m_PlaceLabel != null)
            m_PlaceLabel.text = JoinPrompt(m_PlacePrompt, BuildInventoryHudCopy.Place(m_Language));
    }

    void RefreshRowsAndDetailText()
    {
        for (int i = 0; i < m_Rows.Count && i < m_Entries.Count; i++)
            if (m_Rows[i].gameObject.activeSelf)
                m_Rows[i].Bind(m_Entries[i], i, i == m_SelectedDisplayIndex, m_Theme, m_Font, m_Language);
        if (m_Count != null) m_Count.text = BuildInventoryHudCopy.ResultCount(m_Language, m_Entries.Count);
        if (m_EmptyText != null) m_EmptyText.text = BuildInventoryHudCopy.Empty(m_Language);
        RefreshDetail();
    }

    void EnsureRowCount(int count)
    {
        if (m_RowTemplate == null) return;
        while (m_Rows.Count < count)
        {
            BuildInventoryHudRowView row = Instantiate(m_RowTemplate, m_ListContent);
            row.name = $"InventoryRow_{m_Rows.Count}";
            row.gameObject.SetActive(true);
            row.BindOwner(this, m_Rows.Count);
            if (m_AppliedRowHeight > 0f) row.SetRowHeight(m_AppliedRowHeight);
            m_Rows.Add(row);
        }
    }

    internal void OnRowClicked(int displayIndex)
    {
        if (displayIndex < 0 || displayIndex >= m_Entries.Count) return;
        m_SelectedDisplayIndex = displayIndex;
        m_SelectedDataIndex = m_Entries[displayIndex].DataIndex;
        for (int i = 0; i < m_Rows.Count; i++)
            if (m_Rows[i].gameObject.activeSelf) m_Rows[i].SetSelected(i == displayIndex);
        RefreshDetail();
        SelectionChanged?.Invoke(m_SelectedDataIndex, displayIndex);
    }

    internal void OnRowFocused(BuildInventoryHudRowView row)
    {
        if (row == null) return;
        OnRowClicked(row.DisplayIndex);
        RevealSelection(row.gameObject);
    }

    void RefreshDetail()
    {
        BuildInventoryHudEntry entry = m_SelectedDisplayIndex >= 0 && m_SelectedDisplayIndex < m_Entries.Count
            ? m_Entries[m_SelectedDisplayIndex]
            : null;

        if (entry?.Data == null)
        {
            m_DetailIcon.sprite = null;
            m_DetailIcon.enabled = false;
            m_DetailName.text = string.Empty;
            m_DetailStars.text = string.Empty;
            m_DetailCounts.text = string.Empty;
            m_DetailReason.text = string.Empty;
            m_DetailDescription.text = string.Empty;
            m_PlaceButton.interactable = false;
            return;
        }

        BuildObjectData data = entry.Data;
        m_DetailIcon.sprite = data.BuildObjIcon;
        m_DetailIcon.enabled = data.BuildObjIcon != null;
        m_DetailName.text = data.BuildObjNameText != null
            ? data.BuildObjNameText.GetText(m_Language)
            : data.name;
        m_DetailStars.text = BuildInventoryHudModel.Stars(data.Rarity) + "　" +
                             BuildInventoryHudCopy.RarityDetail(m_Language, data.Rarity);
        m_DetailCounts.text = BuildInventoryHudCopy.Counts(
            m_Language, entry.UnplacedCount, entry.PlacedCount, m_IsCompactLayout);
        m_DetailReason.text = BuildInventoryHudCopy.Reason(m_Language, entry.UnavailableReason);
        m_DetailDescription.text = data.BuildObjDescriptionText != null
            ? data.BuildObjDescriptionText.GetText(m_Language)
            : string.Empty;
        m_PlaceButton.interactable = entry.CanPlace;
    }

    void OnPlace()
    {
        if (m_SelectedDisplayIndex < 0 || m_SelectedDisplayIndex >= m_Entries.Count) return;
        BuildInventoryHudEntry entry = m_Entries[m_SelectedDisplayIndex];
        if (entry.CanPlace) PlaceRequested?.Invoke(entry);
    }

    void OnToggleUnavailable()
    {
        m_ShowUnavailable = !m_ShowUnavailable;
        RefreshStaticLabels();
        NotifyFiltersChanged();
    }

    void NotifyFiltersChanged()
    {
        if (!m_SuppressFilterCallbacks) FiltersChanged?.Invoke(CurrentFilter);
    }

    void HideConfirmation(bool accept)
    {
        if (!IsConfirmationVisible) return;
        if (accept)
        {
            m_ConfirmationAccepted?.Invoke();
            return;
        }

        CloseConfirmation(true);
    }

    void CloseConfirmation(bool invokeCancelled)
    {
        if (!IsConfirmationVisible) return;
        DroneCameraFilterCtrl.UnregisterUiExclusion(m_ConfirmPanel);
        m_ConfirmRoot.gameObject.SetActive(false);
        Action callback = invokeCancelled ? m_ConfirmationCancelled : null;
        m_ConfirmationAccepted = null;
        m_ConfirmationCancelled = null;
        callback?.Invoke();

        if (EventSystem.current != null && m_ConfirmationOpener != null && m_ConfirmationOpener.activeInHierarchy)
            EventSystem.current.SetSelectedGameObject(m_ConfirmationOpener);
        m_ConfirmationOpener = null;
    }

    static string JoinPrompt(string prompt, string label) =>
        string.IsNullOrEmpty(prompt) ? label : $"{prompt}  {label}";

    static void SelectGameObject(GameObject target)
    {
        if (EventSystem.current != null && target != null && target.activeInHierarchy)
            EventSystem.current.SetSelectedGameObject(target);
    }

    static void AddTarget(List<GameObject> targets, Selectable selectable)
    {
        if (selectable == null || !selectable.gameObject.activeInHierarchy || !selectable.interactable) return;
        if (!targets.Contains(selectable.gameObject)) targets.Add(selectable.gameObject);
    }

    RectTransform CreateLayoutRect(Transform parent, string name, float preferredHeight)
    {
        return CreateLayoutRect(parent, name, preferredHeight, out _);
    }

    RectTransform CreateLayoutRect(Transform parent, string name, float preferredHeight, out LayoutElement layout)
    {
        RectTransform rect = CreateRect(parent, name);
        layout = rect.gameObject.AddComponent<LayoutElement>();
        layout.preferredHeight = preferredHeight;
        layout.minHeight = preferredHeight;
        return rect;
    }

    RectTransform CreateRect(Transform parent, string name)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return (RectTransform)go.transform;
    }

    TMP_Text CreateText(Transform parent, string name, string value, float size, TextAlignmentOptions alignment, Color color)
    {
        RectTransform rect = CreateRect(parent, name);
        TextMeshProUGUI text = rect.gameObject.AddComponent<TextMeshProUGUI>();
        text.text = value;
        text.fontSize = size;
        text.alignment = alignment;
        text.color = color;
        text.raycastTarget = false;
        text.enableAutoSizing = false;
        text.overflowMode = TextOverflowModes.Ellipsis;
        if (m_Theme != null) m_Theme.ApplyBody(text);
        else if (m_Font != null) text.font = m_Font;
        return text;
    }

    static Image CreateImage(Transform parent, string name, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        Image image = go.AddComponent<Image>();
        image.color = color;
        return image;
    }

    Button CreateButton(Transform parent, string name, out TMP_Text label, UnityEngine.Events.UnityAction clicked)
    {
        RectTransform rect = CreateRect(parent, name);
        OasRoundedGraphic image = OasHudTheme.AddSurface(rect.gameObject, BrownSoft, 6f, 1f);
        Button button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        ColorBlock colors = button.colors;
        colors.normalColor = BrownSoft;
        colors.highlightedColor = new Color32(88, 63, 43, 255);
        colors.selectedColor = new Color32(96, 68, 45, 255);
        colors.pressedColor = Orange;
        colors.disabledColor = Disabled;
        button.colors = colors;
        if (clicked != null) button.onClick.AddListener(clicked);
        label = CreateText(rect, "Label", string.Empty, 18f, TextAlignmentOptions.Center, Cream);
        SetAnchors(label.rectTransform, Vector2.zero, Vector2.one, new Vector2(8f, 4f), new Vector2(-8f, -4f));
        if (m_Theme != null) m_Theme.ApplyButton(button, false);
        return button;
    }

    void RestylePrimary(Button button)
    {
        if (button == null) return;
        if (button.targetGraphic != null) button.targetGraphic.color = Orange;
        ColorBlock colors = button.colors;
        colors.normalColor = Orange;
        colors.highlightedColor = new Color32(255, 165, 94, 255);
        colors.selectedColor = new Color32(255, 177, 105, 255);
        colors.pressedColor = new Color32(192, 91, 34, 255);
        button.colors = colors;
        if (m_Theme != null) m_Theme.ApplyButton(button, true);
        foreach (TMP_Text label in button.GetComponentsInChildren<TMP_Text>(true))
            if (label != null) label.color = SelectedText;
    }

    TMP_InputField CreateInputField(Transform parent, string name)
    {
        RectTransform root = CreateRect(parent, name);
        Image background = root.gameObject.AddComponent<Image>();
        background.color = BrownDeep;
        TMP_InputField field = root.gameObject.AddComponent<TMP_InputField>();
        RectTransform viewport = CreateRect(root, "Text Area");
        SetAnchors(viewport, Vector2.zero, Vector2.one, new Vector2(12f, 2f), new Vector2(-12f, -2f));
        Image viewportImage = viewport.gameObject.AddComponent<Image>();
        viewportImage.color = Color.white;
        viewport.gameObject.AddComponent<Mask>().showMaskGraphic = false;
        TMP_Text placeholder = CreateText(viewport, "Placeholder", string.Empty, 15f, TextAlignmentOptions.MidlineLeft, CreamMuted);
        placeholder.enableAutoSizing = true;
        placeholder.fontSizeMin = 12f;
        placeholder.fontSizeMax = 15f;
        placeholder.textWrappingMode = TextWrappingModes.NoWrap;
        placeholder.overflowMode = TextOverflowModes.Ellipsis;
        SetAnchors(placeholder.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        TMP_Text inputText = CreateText(viewport, "Text", string.Empty, 15f, TextAlignmentOptions.MidlineLeft, Cream);
        inputText.enableAutoSizing = true;
        inputText.fontSizeMin = 12f;
        inputText.fontSizeMax = 15f;
        inputText.textWrappingMode = TextWrappingModes.NoWrap;
        inputText.overflowMode = TextOverflowModes.Ellipsis;
        SetAnchors(inputText.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        field.textViewport = viewport;
        field.textComponent = inputText;
        field.placeholder = placeholder;
        field.lineType = TMP_InputField.LineType.SingleLine;
        field.richText = false;
        field.targetGraphic = OasHudTheme.AddSurface(root.gameObject, BrownDeep, 6f, 1f);
        return field;
    }

    TMP_Dropdown CreateDropdown(Transform parent, string name)
    {
        RectTransform root = CreateRect(parent, name);
        Image background = root.gameObject.AddComponent<Image>();
        background.color = BrownDeep;
        TMP_Dropdown dropdown = root.gameObject.AddComponent<TMP_Dropdown>();
        dropdown.targetGraphic = OasHudTheme.AddSurface(root.gameObject, BrownDeep, 6f, 1f);

        TMP_Text caption = CreateText(root, "Label", string.Empty, 15f, TextAlignmentOptions.MidlineLeft, Cream);
        caption.enableAutoSizing = true;
        caption.fontSizeMin = 11f;
        caption.fontSizeMax = 15f;
        caption.textWrappingMode = TextWrappingModes.NoWrap;
        caption.overflowMode = TextOverflowModes.Ellipsis;
        SetAnchors(caption.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 0f), new Vector2(-34f, 0f));
        TMP_Text arrow = CreateText(root, "Arrow", "▼", 16f, TextAlignmentOptions.Center, Orange);
        SetAnchors(arrow.rectTransform, new Vector2(1f, 0f), Vector2.one, new Vector2(-32f, 0f), Vector2.zero);

        RectTransform template = CreateRect(root, "Template");
        template.anchorMin = new Vector2(0f, 0f);
        template.anchorMax = new Vector2(1f, 0f);
        template.pivot = new Vector2(0.5f, 1f);
        template.anchoredPosition = new Vector2(0f, -2f);
        template.sizeDelta = new Vector2(0f, 190f);
        Image templateImage = template.gameObject.AddComponent<Image>();
        templateImage.color = BrownDeep;
        ScrollRect scroll = template.gameObject.AddComponent<ScrollRect>();
        scroll.horizontal = false;
        scroll.movementType = ScrollRect.MovementType.Clamped;

        RectTransform viewport = CreateRect(template, "Viewport");
        SetAnchors(viewport, Vector2.zero, Vector2.one, new Vector2(2f, 2f), new Vector2(-2f, -2f));
        Image viewportImage = viewport.gameObject.AddComponent<Image>();
        viewportImage.color = Color.white;
        viewport.gameObject.AddComponent<Mask>().showMaskGraphic = false;
        RectTransform content = CreateRect(viewport, "Content");
        content.anchorMin = new Vector2(0f, 1f);
        content.anchorMax = Vector2.one;
        content.pivot = new Vector2(0.5f, 1f);
        content.anchoredPosition = Vector2.zero;
        content.sizeDelta = Vector2.zero;
        VerticalLayoutGroup listLayout = content.gameObject.AddComponent<VerticalLayoutGroup>();
        listLayout.childControlWidth = true;
        listLayout.childControlHeight = false;
        listLayout.childForceExpandWidth = true;
        listLayout.spacing = 2f;
        ContentSizeFitter fitter = content.gameObject.AddComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        RectTransform item = CreateRect(content, "Item");
        item.sizeDelta = new Vector2(0f, 42f);
        LayoutElement itemLayout = item.gameObject.AddComponent<LayoutElement>();
        itemLayout.preferredHeight = 42f;
        Image itemBackground = item.gameObject.AddComponent<Image>();
        itemBackground.color = BrownSoft;
        Toggle toggle = item.gameObject.AddComponent<Toggle>();
        toggle.targetGraphic = itemBackground;
        TMP_Text itemLabel = CreateText(item, "Item Label", string.Empty, 17f, TextAlignmentOptions.MidlineLeft, Cream);
        SetAnchors(itemLabel.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 2f), new Vector2(-8f, -2f));
        Image checkmark = CreateImage(item, "Item Checkmark", Orange);
        SetAnchors(checkmark.rectTransform, new Vector2(0f, 0.2f), new Vector2(0f, 0.8f), new Vector2(3f, 0f), new Vector2(7f, 0f));
        toggle.graphic = checkmark;

        scroll.viewport = viewport;
        scroll.content = content;
        dropdown.template = template;
        dropdown.captionText = caption;
        dropdown.itemText = itemLabel;
        template.gameObject.SetActive(false);
        return dropdown;
    }

    ScrollRect CreateScrollRect(RectTransform parent, out RectTransform content)
    {
        RectTransform viewport = CreateRect(parent, "Viewport");
        SetAnchors(viewport, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        Image maskImage = viewport.gameObject.AddComponent<Image>();
        maskImage.color = Color.white;
        viewport.gameObject.AddComponent<Mask>().showMaskGraphic = false;
        ScrollRect scroll = parent.gameObject.AddComponent<ScrollRect>();
        scroll.horizontal = false;
        scroll.vertical = true;
        scroll.scrollSensitivity = 34f;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        content = CreateRect(viewport, "Content");
        content.anchorMin = new Vector2(0f, 1f);
        content.anchorMax = Vector2.one;
        content.pivot = new Vector2(0.5f, 1f);
        content.anchoredPosition = Vector2.zero;
        content.sizeDelta = Vector2.zero;
        VerticalLayoutGroup layout = content.gameObject.AddComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(0, 0, 4, 4);
        layout.spacing = 6f;
        layout.childControlWidth = true;
        layout.childControlHeight = false;
        layout.childForceExpandWidth = true;
        ContentSizeFitter fitter = content.gameObject.AddComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        scroll.viewport = viewport;
        scroll.content = content;
        return scroll;
    }

    static void SetAnchors(RectTransform rect, Vector2 min, Vector2 max, Vector2 offsetMin, Vector2 offsetMax)
    {
        rect.anchorMin = min;
        rect.anchorMax = max;
        rect.offsetMin = offsetMin;
        rect.offsetMax = offsetMax;
    }

    static void AddOutline(RectTransform target, Color color, float distance)
    {
        if (!target.TryGetComponent(out Graphic graphic)) return;
        Outline outline = target.gameObject.AddComponent<Outline>();
        outline.effectColor = color;
        outline.effectDistance = new Vector2(distance, -distance);
        outline.useGraphicAlpha = true;
    }
}

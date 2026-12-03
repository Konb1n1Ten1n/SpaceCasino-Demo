using System.Collections.Generic;
using System;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using TextImport;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>同じショップ／スタッフUIを、メニューページと左パネルで組み替える。</summary>
public sealed class SideHudPanelLayout : MonoBehaviour
{
    [Serializable]
    public sealed class SavedShopLayoutProfile
    {
        [Min(0f), Tooltip("ページ左右の余白。共通layout managerからcompact状態だけを受け、この値で配置する")]
        public float HorizontalPadding = 21f;
        [Min(0f), Tooltip("見出し領域の高さ。レイアウト駆動")]
        public float HeaderHeight = 104f;
        [Min(0f), Tooltip("更新案内の上端位置。レイアウト駆動")]
        public float RefreshTop = 108f;
        [Min(0f), Tooltip("更新案内の高さ。レイアウト駆動")]
        public float RefreshHeight = 23f;
        [Min(0f), Tooltip("更新案内を展開したときの高さ。一覧の残り高さから確保するレイアウト値")]
        public float RefreshExpandedHeight = 72f;
        [Min(0f), Tooltip("検索・絞り込み領域の上端位置。レイアウト駆動")]
        public float FiltersTop = 136f;
        [Min(0f), Tooltip("検索・絞り込み領域の高さ。レイアウト駆動")]
        public float FiltersHeight = 82f;
        [Min(0f), Tooltip("一覧の上端位置。レイアウト駆動")]
        public float ListTop = 225f;
        [Min(0f), Tooltip("詳細・checkout領域の高さ。レイアウト駆動")]
        public float DetailsHeight = 242f;
        [Min(0f), Tooltip("詳細・checkout領域の下余白。レイアウト駆動")]
        public float DetailsBottom = 32f;
        [Min(0f), Tooltip("詳細内の商品情報領域高さ。レイアウト駆動")]
        public float DetailContentHeight = 165f;
        [Min(1f), Tooltip("可変Shop行の高さ。レイアウト駆動")]
        public float ListRowHeight = 94f;
        [Min(0f), Tooltip("可変Shop行同士の間隔。レイアウト駆動")]
        public float ListRowSpacing = 8f;
        [Min(0f), Tooltip("可変Shop行の商品アイコン寸法。レイアウト駆動")]
        public float ListIconSize = 68f;
        [Min(0f), Tooltip("可変Shop行の名称・レア度開始位置。レイアウト駆動")]
        public float ListTextX = 110f;
        [Min(0f), Tooltip("可変Shop行の在庫表示下位置。レイアウト駆動")]
        public float ListStockY = 54f;
        [Min(0f), Tooltip("商品行右列の幅。価格・売切・在庫の共通レイアウト値")]
        public float ListStatusWidth = 104f;
        [Min(0f), Tooltip("商品行上端から価格領域までの位置。レイアウト駆動")]
        public float ListPriceTop = 6f;
        [Min(0f), Tooltip("商品行の価格領域高さ。レイアウト駆動")]
        public float ListPriceHeight = 22f;
        [Min(0f), Tooltip("商品行上端から売切状態領域までの位置。レイアウト駆動")]
        public float ListSoldOutTop = 29f;
        [Min(0f), Tooltip("商品行の売切状態領域高さ。レイアウト駆動")]
        public float ListSoldOutHeight = 20f;
        [Min(0f), Tooltip("商品行の在庫領域高さ。EN/RUの2行表示を含むレイアウト値")]
        public float ListStockHeight = 32f;
    }

    public bool Mining;
    public RectTransform PageRoot;
    public RectTransform Panel;
    public RectTransform List;
    public RectTransform ListContent;
    public RectTransform Details;
    public ScrollRect ListScroll;
    public ScrollRect DetailScroll;
    public GameObject CloseButton;
    public bool IsSide { get; private set; }
    public Vector2 OpenPosition => m_OpenPosition;
    public Vector2 ClosedPosition => m_ClosedPosition;

    Transform m_MenuParent;
    int m_MenuSibling;
    float m_ListWidth;
    bool m_UpdatingText;
    float m_MenuScrollSensitivity;
    Vector2 m_OpenPosition = new Vector2(76f, 0f);
    Vector2 m_ClosedPosition = new Vector2(-1000f, 0f);
    Vector3 m_MenuPanelScale = Vector3.one;
    RectTransform m_SideHost;
    bool m_CompactShopLayout;
    float m_ShopListWidth;
    LayoutGroup m_ListLayout;
    bool m_MenuListLayoutEnabled;
    readonly List<RectTransform> m_ListRows = new List<RectTransform>();
    readonly Dictionary<RectTransform, RectState> m_Rects = new Dictionary<RectTransform, RectState>();
    readonly Dictionary<TMP_Text, TextState> m_Texts = new Dictionary<TMP_Text, TextState>();
    readonly Dictionary<LayoutElement, float> m_RowHeights = new Dictionary<LayoutElement, float>();

    [Header("保存済みショップUI")]
    [SerializeField] RectTransform m_ShopFilterRoot;
    [SerializeField] TMP_InputField m_ShopSearch;
    [SerializeField] TMP_Dropdown m_ShopCategory;
    [SerializeField] TMP_Dropdown m_ShopRarity;
    [SerializeField] Button m_ShopClearButton;
    [SerializeField] TMP_Text m_ShopClearLabel;
    [SerializeField] TMP_Text m_ShopCountLabel;
    [SerializeField] TMP_Text m_ShopEmptyLabel;
    [SerializeField] TMP_Text m_ShopCategoryLabel;
    [SerializeField] TMP_Text m_ShopRarityLabel;
    Action m_ShopFilterChanged;
    bool m_SuppressShopFilterChanged;
    LocalizationLanguage m_ShopFilterLanguage;
    GameObject m_ShopPaneTitle;
    bool m_ShopPaneTitleWasActive;
    OasHudThemeRuntime m_Theme;
    [SerializeField] RectTransform m_ShopHeaderRoot;
    [SerializeField] TMP_Text m_ShopEyebrow;
    [SerializeField] TMP_Text m_ShopHeading;
    [SerializeField] TMP_Text m_ShopDescription;
    [SerializeField] RectTransform m_ShopTabsRoot;
    [SerializeField] Button m_ShopTabButton;
    [SerializeField] TMP_Text m_ShopTabLabel;
    [SerializeField] Button m_BuildTabButton;
    [SerializeField] TMP_Text m_BuildTabLabel;
    [SerializeField] TMP_Text m_ShopRefreshText;
    [SerializeField] TMP_Text m_ShopRefreshSource;
    [SerializeField] Button m_ShopRefreshFoldButton;
    [SerializeField] TMP_Text m_ShopRefreshFoldLabel;
    [SerializeField] RectTransform m_ShopCheckoutRoot;
    [SerializeField] TMP_Text m_ShopQuantityLabel;
    [SerializeField] TMP_Text m_ShopTotalLabel;
    [SerializeField, Tooltip("商品行Templateを配置する保存済み一覧LayoutGroup。実行時には生成しない")]
    VerticalLayoutGroup m_ShopRowsLayout;
    [SerializeField, Tooltip("商品行数に合わせて一覧Contentの高さを決める保存済みFitter")]
    ContentSizeFitter m_ShopRowsFitter;
    [SerializeField, Tooltip("Editorで保存した商品行Template。実行時はShopManagerのSlotCount分だけ複製し、Template自身は表示しない")]
    ShopIconCtrl m_ShopRowTemplate;
    [Header("保存済みショップ配置")]
    [SerializeField] SavedShopLayoutProfile m_NormalShopLayout = new SavedShopLayoutProfile();
    [SerializeField] SavedShopLayoutProfile m_CompactShopLayoutProfile = new SavedShopLayoutProfile
    {
        HorizontalPadding = 17f,
        HeaderHeight = 82f,
        RefreshTop = 86f,
        RefreshHeight = 23f,
        RefreshExpandedHeight = 64f,
        FiltersTop = 114f,
        FiltersHeight = 70f,
        ListTop = 191f,
        DetailsHeight = 195f,
        DetailsBottom = 27f,
        DetailContentHeight = 134f,
        ListRowHeight = 72f,
        ListRowSpacing = 8f,
        ListIconSize = 50f,
        ListTextX = 92f,
        ListStockY = 40f,
        ListStatusWidth = 104f,
        ListPriceTop = 4f,
        ListPriceHeight = 18f,
        ListSoldOutTop = 22f,
        ListSoldOutHeight = 17f,
        ListStockHeight = 30f,
    };
    bool m_ShopRefreshExpanded;
    Action m_ShopBuildTabRequested;
    Action m_ShopRefreshFoldChanged;
    readonly List<ShopIconCtrl> m_RuntimeShopRows = new List<ShopIconCtrl>();
    bool m_MissingShopRowTemplateLogged;
    const string RuntimeShopRowPrefix = "ShopRow_";

    internal BuildInventoryHudFilter ShopFilter => new BuildInventoryHudFilter(
        m_ShopSearch != null ? m_ShopSearch.text : string.Empty,
        m_ShopCategory != null ? m_ShopCategory.value : 0,
        m_ShopRarity != null ? m_ShopRarity.value : 0,
        true);
    internal bool IsShopRefreshExpanded => m_ShopRefreshExpanded;

    public bool IsShopFilterEditing => !Mining &&
        ((m_ShopSearch != null && m_ShopSearch.isFocused) ||
         (m_ShopCategory != null && m_ShopCategory.IsExpanded) ||
         (m_ShopRarity != null && m_ShopRarity.IsExpanded));

    public bool IsAnyShopDropdownExpanded => !Mining &&
        ((m_ShopCategory != null && m_ShopCategory.IsExpanded) ||
         (m_ShopRarity != null && m_ShopRarity.IsExpanded));

    public RectTransform ShopPageRoot => PageRoot;

    internal IReadOnlyList<ShopIconCtrl> RuntimeShopRows => m_RuntimeShopRows;

    internal IReadOnlyList<ShopIconCtrl> EnsureRuntimeShopRows(int count)
    {
        if (Mining) return m_RuntimeShopRows;
        count = Mathf.Max(0, count);
        CacheRuntimeShopRows();
        if (m_ShopRowTemplate == null || ListContent == null)
        {
            if (!m_MissingShopRowTemplateLogged)
            {
                Debug.LogError("[OAS HUD] ShopRowTemplate参照がありません。OasGameHudAuthoringで再構築してください。", this);
                m_MissingShopRowTemplateLogged = true;
            }
            return m_RuntimeShopRows;
        }

        m_MissingShopRowTemplateLogged = false;
        m_ShopRowTemplate.gameObject.SetActive(false);
        while (m_RuntimeShopRows.Count < count)
        {
            ShopIconCtrl row = Instantiate(m_ShopRowTemplate, ListContent, false);
            row.name = $"{RuntimeShopRowPrefix}{m_RuntimeShopRows.Count:000}";
            row.BindRuntimeInteraction();
            m_RuntimeShopRows.Add(row);
        }

        for (int i = 0; i < m_RuntimeShopRows.Count; i++)
        {
            ShopIconCtrl row = m_RuntimeShopRows[i];
            if (row == null) continue;
            bool active = i < count;
            row.SetSlotIndex(active ? i : -1);
            row.gameObject.SetActive(active);
        }
        return m_RuntimeShopRows;
    }

    void CacheRuntimeShopRows()
    {
        for (int i = m_RuntimeShopRows.Count - 1; i >= 0; i--)
            if (m_RuntimeShopRows[i] == null) m_RuntimeShopRows.RemoveAt(i);
        if (m_RuntimeShopRows.Count > 0 || ListContent == null) return;

        ShopIconCtrl[] rows = ListContent.GetComponentsInChildren<ShopIconCtrl>(true);
        for (int i = 0; i < rows.Length; i++)
        {
            ShopIconCtrl row = rows[i];
            if (row == null || row == m_ShopRowTemplate ||
                !row.name.StartsWith(RuntimeShopRowPrefix, StringComparison.Ordinal))
                continue;
            row.BindRuntimeInteraction();
            m_RuntimeShopRows.Add(row);
        }
        m_RuntimeShopRows.Sort((left, right) => left.transform.GetSiblingIndex().CompareTo(right.transform.GetSiblingIndex()));
    }

    void Awake()
    {
        if (Mining || Panel == null) return;
        if (m_ShopHeaderRoot != null) return;
        var phase = Panel.Find("ShopList_Phase1");
        if (phase == null) return;
        // 全画面表示でも更新案内に専用の行を確保する。左パネル化の復元元にもなる。
        SetBox(phase, "NextRefreshTimeText", Vector2.up, Vector2.up, 36f, -76f, Panel.rect.width - 72f, 94f);
        if (phase.Find("NextRefreshTimeText").TryGetComponent<TMP_Text>(out var text))
        {
            Wrap(text, 21f);
            text.alignment = TextAlignmentOptions.TopLeft;
        }
        SetBox(phase, "HeaderLine", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), 0f, -178f, Panel.rect.width - 72f, 2f);
        List.anchoredPosition = new Vector2(List.anchoredPosition.x, -194f);
        Details.anchoredPosition = new Vector2(Details.anchoredPosition.x, -194f);
        List.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 562f);
        Details.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 562f);
    }

    struct RectState
    {
        public Vector2 Min, Max, Pivot, Size, Position;
        public RectState(RectTransform r) { Min = r.anchorMin; Max = r.anchorMax; Pivot = r.pivot; Size = r.sizeDelta; Position = r.anchoredPosition; }
        public void Apply(RectTransform r) { r.anchorMin = Min; r.anchorMax = Max; r.pivot = Pivot; r.sizeDelta = Size; r.anchoredPosition = Position; }
    }
    struct TextState
    {
        public float FontSize;
        public bool AutoSize;
        public TextWrappingModes Wrapping;
        public TextOverflowModes Overflow;
        public TextState(TMP_Text t) { FontSize = t.fontSize; AutoSize = t.enableAutoSizing; Wrapping = t.textWrappingMode; Overflow = t.overflowMode; }
        public void Apply(TMP_Text t) { t.fontSize = FontSize; t.enableAutoSizing = AutoSize; t.textWrappingMode = Wrapping; t.overflowMode = Overflow; }
    }

    void CaptureNewChildren()
    {
        foreach (var r in Panel.GetComponentsInChildren<RectTransform>(true))
            if (!m_Rects.ContainsKey(r)) m_Rects.Add(r, new RectState(r));
        foreach (var t in Panel.GetComponentsInChildren<TMP_Text>(true))
            if (!m_Texts.ContainsKey(t)) m_Texts.Add(t, new TextState(t));
    }

    public void Configure(bool side, RectTransform host)
    {
        // 同じ表示モードの再要求では、開きかけのアニメーションを中断しない。
        if (IsSide == side) return;
        Panel.DOKill();
        if (!side) { RestoreMenu(); return; }
        m_MenuParent = PageRoot.parent;
        m_MenuSibling = PageRoot.GetSiblingIndex();
        m_MenuPanelScale = Panel.localScale;
        m_Rects.Clear(); m_Texts.Clear(); m_RowHeights.Clear();
        CaptureNewChildren();
        // 元の一覧レイアウトはRowsコンテナも一行として高さ0にしてしまう。
        if (!Mining && List.TryGetComponent<LayoutGroup>(out m_ListLayout))
        {
            m_MenuListLayoutEnabled = m_ListLayout.enabled;
            m_ListLayout.enabled = false;
        }
        ListContent.anchorMin = Vector2.up;
        ListContent.anchorMax = Vector2.one;
        ListContent.pivot = new Vector2(0.5f, 1f);
        ListContent.anchoredPosition = Vector2.zero;
        ListContent.sizeDelta = new Vector2(0f, ListContent.sizeDelta.y);
        m_MenuScrollSensitivity = ListScroll.scrollSensitivity;
        ListScroll.scrollSensitivity = 32f;
        ListScroll.StopMovement();
        PageRoot.SetParent(host, false);
        m_SideHost = host;
        IsSide = true;
        if (!Mining)
        {
            ConfigureMockBShop(host);
            if (CloseButton != null) CloseButton.SetActive(false);
            RefreshRows();
            ListScroll.verticalNormalizedPosition = 1f;
            if (DetailScroll != null) DetailScroll.verticalNormalizedPosition = 1f;
            return;
        }
        float width = Mathf.Min(1040f, host.rect.width * 0.54f - 76f);
        m_OpenPosition = new Vector2(76f, 0f);
        m_ClosedPosition = new Vector2(-width - 4f, 0f);
        Box(Panel, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), 76f, 0f, width, 800f);
        m_ListWidth = (width - 60f) * 0.48f;
        float detailWidth = width - 60f - m_ListWidth;
        Box(List, Vector2.up, Vector2.up, 20f, -122f, m_ListWidth, 650f);
        Box(Details, Vector2.one, Vector2.one, -20f, -122f, detailWidth, 650f);
        var phase = Panel.Find(Mining ? "MiningList_Phase1" : "ShopList_Phase1");
        SetBox(phase, "ListTitle", Vector2.up, Vector2.up, 20f, -18f, width - 92f, 42f);
        var line = phase.Find("HeaderLine") as RectTransform;
        if (line != null) line.anchoredPosition = new Vector2(0f, -110f);
        if (Mining)
        {
            SetBox(phase, "Buffs", Vector2.up, Vector2.up, 20f, -68f, width - 40f, 36f);
            SetBox(phase, "Buffs/SpeedUp", Vector2.up, Vector2.up, 0f, 0f, (width - 52f) * 0.5f, 36f);
            SetBox(phase, "Buffs/AutomaticMining", Vector2.one, Vector2.one, 0f, 0f, (width - 52f) * 0.5f, 36f);
        }
        else
        {
            Transform paneTitle = Details.Find("PaneTitle");
            if (paneTitle != null)
            {
                m_ShopPaneTitle = paneTitle.gameObject;
                m_ShopPaneTitleWasActive = m_ShopPaneTitle.activeSelf;
                m_ShopPaneTitle.SetActive(false);
            }
            SetBox(phase, "ChipsHeldText", Vector2.up, Vector2.up, 20f, -72f, m_ListWidth, 30f);
            SetBox(phase, "NextRefreshTimeText", Vector2.up, Vector2.up, 20f, -112f, width - 40f, 116f);
            SetBox(phase, "HeaderLine", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), 0f, -236f, width - 40f, 2f);
            Box(List, Vector2.up, Vector2.up, 20f, -330f, m_ListWidth, 460f);
            Box(Details, Vector2.one, Vector2.one, -20f, -330f, detailWidth, 460f);
            if (Details.Find("ElementRange") is RectTransform elementRange)
                Anchors(elementRange, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            SetBox(Details, "ElementRange/Title", Vector2.up, Vector2.up, 16f, -8f, detailWidth - 32f, 42f);
            SetBox(Details, "ElementRange/InventoryHudRarity", Vector2.up, Vector2.up, 16f, -50f, detailWidth - 32f, 28f);
            SetBox(Details, "ElementRange/Scroll View", Vector2.up, Vector2.up, 16f, -84f, detailWidth - 32f, 154f);
            SetBox(Details, "ElementRange/Description", Vector2.up, Vector2.up, 16f, -248f, detailWidth - 32f, 32f);
            SetBox(Details, "ElementRange/QuantityControls", Vector2.up, Vector2.up, 16f, -286f, detailWidth - 32f, 38f);
            SetBox(Details, "ElementRange/StockInfoText", Vector2.up, Vector2.up, 16f, -330f, detailWidth - 32f, 28f);
            SetBox(Details, "ElementRange/InventoryHudPurchaseStatus", Vector2.up, Vector2.up, 16f, -364f, detailWidth - 32f, 28f);
            SetBox(Details, "ElementRange/Purchase", new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), 0f, 8f, detailWidth - 32f, 52f);
            var title = Details.Find("ElementRange/Title");
            if (title != null) foreach(var text in title.GetComponentsInChildren<TMP_Text>(true)) Wrap(text, 22f);
            if (DetailScroll != null)
            {
                // 元の固定幅を解除し、説明文を左パネルの表示幅で折り返す。
                var content = DetailScroll.content;
                content.anchorMin = Vector2.up;
                content.anchorMax = Vector2.one;
                content.pivot = new Vector2(0.5f, 1f);
                content.anchoredPosition = Vector2.zero;
                content.sizeDelta = new Vector2(0f, content.sizeDelta.y);
                LayoutRebuilder.ForceRebuildLayoutImmediate(content);
            }

            if (m_ShopFilterRoot != null)
            {
                Box(m_ShopFilterRoot, Vector2.up, Vector2.up, 20f, -246f, width - 40f, 82f);
                m_ShopFilterRoot.gameObject.SetActive(true);
            }

            ApplyShopBPalette();
        }
        CloseButton.SetActive(true);
        RefreshRows();
        TMPro_EventManager.TEXT_CHANGED_EVENT.Add(OnTextChanged);
        ReflowMiningDetails();
        ListScroll.verticalNormalizedPosition = 1f;
        if (DetailScroll != null) DetailScroll.verticalNormalizedPosition = 1f;
    }

    void ConfigureMockBShop(RectTransform host)
    {
        UseSavedShopLayout(host);
    }

    bool UseSavedShopLayout(RectTransform host)
    {
        if (Application.isPlaying && (m_ShopHeaderRoot == null || m_ShopFilterRoot == null ||
            m_ShopSearch == null || m_ShopCategory == null || m_ShopRarity == null ||
            m_ShopRefreshText == null || m_ShopRefreshFoldButton == null ||
            m_ShopRefreshFoldLabel == null || m_ShopRefreshSource == null))
        {
            Debug.LogError(
                "[OAS HUD] Shopの保存済み参照（Header/Filter/RefreshText/RefreshFold/RefreshSource）が不足しています。" +
                "OasGameHudAuthoringを実行してください。", this);
            return true;
        }

        m_SideHost = host;
        if (Panel != null)
        {
            m_OpenPosition = Panel.anchoredPosition;
            m_ClosedPosition = new Vector2(-Mathf.Max(4f, Panel.rect.width + 4f), m_OpenPosition.y);
            Panel.localScale = Vector3.one;
            DroneCameraFilterCtrl.RegisterUiExclusion(Panel, 9f);
        }
        BindSavedShopEvents();
        if (m_ShopFilterRoot != null) m_ShopFilterRoot.gameObject.SetActive(true);
        if (m_ShopRefreshText != null) m_ShopRefreshText.gameObject.SetActive(true);
        if (m_ShopRefreshFoldButton != null) m_ShopRefreshFoldButton.gameObject.SetActive(true);
        if (m_ShopRefreshSource != null) m_ShopRefreshSource.enabled = false;
        if (m_ShopCheckoutRoot != null) m_ShopCheckoutRoot.gameObject.SetActive(true);
        if (m_ShopTabsRoot != null) m_ShopTabsRoot.gameObject.SetActive(false);
        if (m_ShopPaneTitle == null && Details != null)
        {
            Transform paneTitle = Details.Find("PaneTitle");
            if (paneTitle != null)
            {
                m_ShopPaneTitle = paneTitle.gameObject;
                m_ShopPaneTitleWasActive = m_ShopPaneTitle.activeSelf;
                m_ShopPaneTitle.SetActive(false);
            }
        }
        return true;
    }

    void BindSavedShopEvents()
    {
        if (Mining) return;
        TMPro_EventManager.TEXT_CHANGED_EVENT.Remove(OnShopMessageChanged);
        TMPro_EventManager.TEXT_CHANGED_EVENT.Add(OnShopMessageChanged);
        if (m_BuildTabButton != null)
        {
            m_BuildTabButton.onClick.RemoveListener(OnSavedBuildTabClicked);
            m_BuildTabButton.onClick.AddListener(OnSavedBuildTabClicked);
        }
        if (m_ShopRefreshFoldButton != null)
        {
            m_ShopRefreshFoldButton.onClick.RemoveListener(ToggleShopRefreshFold);
            m_ShopRefreshFoldButton.onClick.AddListener(ToggleShopRefreshFold);
        }
        if (m_ShopClearButton != null)
        {
            m_ShopClearButton.onClick.RemoveListener(ClearShopFilters);
            m_ShopClearButton.onClick.AddListener(ClearShopFilters);
        }
        if (m_ShopSearch != null)
        {
            m_ShopSearch.onValueChanged.RemoveListener(OnSavedShopSearchChanged);
            m_ShopSearch.onValueChanged.AddListener(OnSavedShopSearchChanged);
        }
        if (m_ShopCategory != null)
        {
            m_ShopCategory.onValueChanged.RemoveListener(OnSavedShopFilterChanged);
            m_ShopCategory.onValueChanged.AddListener(OnSavedShopFilterChanged);
        }
        if (m_ShopRarity != null)
        {
            m_ShopRarity.onValueChanged.RemoveListener(OnSavedShopFilterChanged);
            m_ShopRarity.onValueChanged.AddListener(OnSavedShopFilterChanged);
        }
    }

    void OnSavedBuildTabClicked() => m_ShopBuildTabRequested?.Invoke();
    void OnSavedShopSearchChanged(string _) => NotifyShopFilterChanged();
    void OnSavedShopFilterChanged(int _) => NotifyShopFilterChanged();

    void OnRectTransformDimensionsChange()
    {
    }

    internal void RefreshMockBResponsiveLayoutIfNeeded()
    {
    }

    internal void RefreshMockBLayout()
    {
        if (!IsSide || Mining) return;
        RefreshRows();
    }

    public void ApplySavedViewportLayout(bool compact)
    {
        if (Mining || Panel == null || m_ShopHeaderRoot == null) return;
        m_CompactShopLayout = compact;
        SavedShopLayoutProfile profile = compact ? m_CompactShopLayoutProfile : m_NormalShopLayout;
        if (PageRoot != null)
            Anchors(PageRoot, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        Anchors(Panel, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        Panel.localScale = Vector3.one;
        float width = Mathf.Max(0f, Panel.rect.width);
        float height = Mathf.Max(0f, Panel.rect.height);
        float innerWidth = Mathf.Max(0f, width - profile.HorizontalPadding * 2f);
        m_ShopEmptyExpanded = m_ShopEmptyLabel != null && !string.IsNullOrEmpty(m_ShopEmptyLabel.text);
        TMP_Text purchaseStatus = GetShopPurchaseStatus();
        m_ShopStatusExpanded = purchaseStatus != null && purchaseStatus.text.Contains("\n");
        ConfigureShopMessageText(purchaseStatus, 14f);
        float headerHeight = Mathf.Min(profile.HeaderHeight, 38f);
        float headerHeightDelta = profile.HeaderHeight - headerHeight;
        float resultHeight = Mathf.Max(18f, profile.FiltersHeight - 22f - Mathf.Max(32f, profile.FiltersHeight - 48f) - 2f);
        float filterHeightDelta = m_ShopEmptyExpanded ? Mathf.Max(0f, 48f - resultHeight) : 0f;
        float detailsHeight = m_ShopStatusExpanded
            ? Mathf.Max(profile.DetailsHeight, profile.DetailContentHeight + 108f) : profile.DetailsHeight;
        m_ShopListWidth = innerWidth;
        m_ListWidth = innerWidth;

        Box(m_ShopHeaderRoot, Vector2.up, Vector2.up, profile.HorizontalPadding, -8f,
            innerWidth, headerHeight);
        ApplySavedHeaderGeometry(profile);
        float refreshHeight = m_ShopRefreshExpanded
            ? Mathf.Max(profile.RefreshHeight, profile.RefreshExpandedHeight)
            : profile.RefreshHeight;
        float refreshHeightDelta = Mathf.Max(0f, refreshHeight - profile.RefreshHeight);
        const float refreshFoldWidth = 30f;
        if (m_ShopRefreshText != null)
            Box(m_ShopRefreshText.rectTransform, Vector2.up, Vector2.up,
                profile.HorizontalPadding + 4f, -profile.RefreshTop + headerHeightDelta,
                Mathf.Max(0f, innerWidth - refreshFoldWidth - 12f), refreshHeight);
        if (m_ShopRefreshFoldButton != null)
            Box(m_ShopRefreshFoldButton.transform as RectTransform, Vector2.up, Vector2.up,
                profile.HorizontalPadding + innerWidth - refreshFoldWidth, -profile.RefreshTop + headerHeightDelta,
                refreshFoldWidth, Mathf.Min(28f, refreshHeight));
        if (m_ShopFilterRoot != null)
            Box(m_ShopFilterRoot, Vector2.up, Vector2.up, profile.HorizontalPadding,
                -profile.FiltersTop - refreshHeightDelta + headerHeightDelta, innerWidth, profile.FiltersHeight + filterHeightDelta);
        ApplySavedFilterGeometry(profile, innerWidth);

        float listTop = profile.ListTop + refreshHeightDelta + filterHeightDelta - headerHeightDelta;
        float listHeight = Mathf.Max(0f,
            height - listTop - detailsHeight - profile.DetailsBottom - 8f);
        Box(List, Vector2.up, Vector2.up, profile.HorizontalPadding, -listTop,
            innerWidth, listHeight);
        Box(Details, Vector2.zero, Vector2.zero, profile.HorizontalPadding, profile.DetailsBottom,
            innerWidth, detailsHeight);
        ApplySavedDetailGeometry(profile, innerWidth);
        if (IsSide) RefreshRows();
    }

    void ApplySavedHeaderGeometry(SavedShopLayoutProfile profile)
    {
        if (m_ShopHeaderRoot.Find("ServiceSymbol") is RectTransform symbol)
            Anchors(symbol, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(4f, -34f), new Vector2(36f, -2f));
        float headerHeight = Mathf.Max(72f, profile.HeaderHeight);
        float titleBottom = Mathf.Max(60f, headerHeight - 32f);
        if (m_ShopEyebrow != null)
            Anchors(m_ShopEyebrow.rectTransform, new Vector2(0f, 1f), Vector2.one,
                new Vector2(64f, -18f), new Vector2(-48f, -2f));
        if (m_ShopHeading != null)
            Anchors(m_ShopHeading.rectTransform, new Vector2(0f, 1f), Vector2.one,
                new Vector2(64f, -titleBottom), new Vector2(-48f, -18f));
        if (m_ShopDescription != null)
            Anchors(m_ShopDescription.rectTransform, new Vector2(0f, 1f), Vector2.one,
                new Vector2(64f, -headerHeight), new Vector2(-48f, -titleBottom));
    }

    void ApplySavedFilterGeometry(SavedShopLayoutProfile profile, float width)
    {
        if (m_ShopFilterRoot == null) return;
        float labelHeight = 22f;
        float controlHeight = Mathf.Max(32f, profile.FiltersHeight - 48f);
        float resultTop = labelHeight + controlHeight + 2f;
        float resultHeight = Mathf.Max(m_ShopEmptyExpanded ? 48f : 18f, profile.FiltersHeight - resultTop);
        float searchX = 0f;
        float categoryX = width * 0.39f;
        float rarityX = width * 0.64f;
        float clearX = width * 0.84f;

        if (m_ShopSearch != null)
            Box(m_ShopSearch.transform as RectTransform, Vector2.up, Vector2.up,
                searchX, -labelHeight, Mathf.Max(0f, categoryX - 5f), controlHeight);
        if (m_ShopCategory != null)
            Box(m_ShopCategory.transform as RectTransform, Vector2.up, Vector2.up,
                categoryX + 5f, -labelHeight, Mathf.Max(0f, rarityX - categoryX - 10f), controlHeight);
        if (m_ShopRarity != null)
            Box(m_ShopRarity.transform as RectTransform, Vector2.up, Vector2.up,
                rarityX + 5f, -labelHeight, Mathf.Max(0f, clearX - rarityX - 10f), controlHeight);
        if (m_ShopClearButton != null)
            Box(m_ShopClearButton.transform as RectTransform, Vector2.up, Vector2.up,
                clearX + 5f, -labelHeight, Mathf.Max(0f, width - clearX - 5f), controlHeight);
        if (m_ShopCategoryLabel != null)
            Box(m_ShopCategoryLabel.rectTransform, Vector2.up, Vector2.up,
                categoryX + 7f, 0f, Mathf.Max(0f, rarityX - categoryX - 14f), labelHeight);
        if (m_ShopRarityLabel != null)
            Box(m_ShopRarityLabel.rectTransform, Vector2.up, Vector2.up,
                rarityX + 7f, 0f, Mathf.Max(0f, clearX - rarityX - 14f), labelHeight);
        if (m_ShopCountLabel != null)
            Box(m_ShopCountLabel.rectTransform, Vector2.up, Vector2.up,
                4f, -resultTop, width * 0.3f - 4f, resultHeight);
        if (m_ShopEmptyLabel != null)
            Box(m_ShopEmptyLabel.rectTransform, Vector2.up, Vector2.up,
                width * 0.3f, -resultTop, width * 0.7f, resultHeight);
    }

    void ApplySavedDetailGeometry(SavedShopLayoutProfile profile, float width)
    {
        float detailHeight = profile.DetailContentHeight;
        if (m_ShopCheckoutRoot != null)
            Box(m_ShopCheckoutRoot, Vector2.up, Vector2.up, 0f, -detailHeight,
                width, Mathf.Max(m_ShopStatusExpanded ? 108f : 0f, profile.DetailsHeight - detailHeight));
        if (Details.Find("ElementRange") is RectTransform range)
            Anchors(range, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        float iconWidth = m_CompactShopLayout ? 70f : 90f;
        float iconHeight = m_CompactShopLayout ? 82f : 104f;
        float textX = m_CompactShopLayout ? 94f : 116f;
        SetBox(Details, "InventoryHudDetailIcon", Vector2.up, Vector2.up, 12f, -24f, iconWidth, iconHeight);
        SetBox(Details, "InventoryHudSelectedLabel", Vector2.up, Vector2.up,
            textX, -8f, width - textX - 12f, 18f);
        SetBox(Details, "ElementRange/Title", Vector2.up, Vector2.up,
            textX, -27f, width - textX - 12f, 36f);
        SetBox(Details, "InventoryHudRarity", Vector2.up, Vector2.up,
            textX, -61f, width - textX - 12f, 24f);
        SetBox(Details, "ElementRange/Scroll View", Vector2.up, Vector2.up,
            textX, -87f, width - textX - 12f, Mathf.Max(38f, detailHeight - 94f));

        float gap = m_CompactShopLayout ? 8f : 12f;
        float quantityX = gap;
        float quantityWidth = m_CompactShopLayout ? 132f : 160f;
        float purchaseWidth = m_CompactShopLayout ? 154f : 166f;
        float purchaseX = width - purchaseWidth - gap;
        float infoX = quantityX + quantityWidth + gap;
        float availableMiddle = Mathf.Max(0f, purchaseX - gap - infoX);
        float infoWidth = availableMiddle * 0.58f;
        float totalX = infoX + infoWidth + gap;
        float totalWidth = Mathf.Max(0f, purchaseX - gap - totalX);
        SetBox(Details, "InventoryHudQuantityLabel", Vector2.up, Vector2.up,
            quantityX, -detailHeight - 2f, quantityWidth, 20f);
        SetBox(Details, "ElementRange/QuantityControls", Vector2.up, Vector2.up,
            quantityX, -detailHeight - 24f, quantityWidth, 36f);
        SetBox(Details, "ElementRange/StockInfoText", Vector2.up, Vector2.up,
            infoX, -detailHeight - 2f, infoWidth, 28f);
        SetBox(Details, "InventoryHudPurchaseStatus", Vector2.up, Vector2.up,
            m_ShopStatusExpanded ? gap : infoX,
            -detailHeight - (m_ShopStatusExpanded ? 64f : 32f),
            m_ShopStatusExpanded ? width - gap * 2f : infoWidth,
            m_ShopStatusExpanded ? 40f : 25f);
        SetBox(Details, "InventoryHudTotalLabel", Vector2.up, Vector2.up,
            totalX, -detailHeight - 2f, totalWidth, 20f);
        SetBox(Details, "ElementRange/Description", Vector2.up, Vector2.up,
            totalX, -detailHeight - 22f, totalWidth, 42f);
        Transform price = Details.Find("ElementRange/Description/PriceText (TMP)");
        if (price is RectTransform priceRect)
            Anchors(priceRect, Vector2.zero, Vector2.one, new Vector2(2f, 2f), new Vector2(-2f, -2f));
        SetBox(Details, "ElementRange/Purchase", Vector2.up, Vector2.up,
            purchaseX, -detailHeight - (m_CompactShopLayout ? 7f : 8f),
            purchaseWidth, m_CompactShopLayout ? 48f : 52f);
        if (Details.Find("ElementRange/Purchase/PurchaseButton") is RectTransform purchaseButton)
            Anchors(purchaseButton, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        Transform quantity = Details.Find("ElementRange/QuantityControls");
        if (quantity != null)
        {
            SetBox(quantity, "DecreaseQuantityButton", new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                0f, 0f, 36f, 34f);
            SetBox(quantity, "QuantityText", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                0f, 0f, Mathf.Max(28f, quantityWidth - 76f), 34f);
            SetBox(quantity, "IncreaseQuantityButton", new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
                0f, 0f, 36f, 34f);
        }
    }

    void EnsureMockBShopChrome()
    {
        if (m_ShopHeaderRoot == null)
        {
            m_ShopHeaderRoot = NewRect(Panel, "OasShopHeader");
            RectTransform symbol = NewRect(m_ShopHeaderRoot, "ServiceSymbol");
            OasHudTheme.AddSurface(symbol.gameObject, OasHudTheme.Action, 5f);
            Anchors(symbol, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, -46f), new Vector2(46f, 0f));
            OasHudTheme.AddShopBagGlyph(symbol, OasHudTheme.Panel);

            m_ShopEyebrow = CreateFilterText(m_ShopHeaderRoot, "Eyebrow", m_Theme?.BodyFont, 10f, TextAlignmentOptions.TopLeft);
            m_ShopEyebrow.characterSpacing = 8f;
            m_ShopEyebrow.color = OasHudTheme.Muted;
            Anchors(m_ShopEyebrow.rectTransform, new Vector2(0f, 1f), Vector2.one, new Vector2(64f, -22f), new Vector2(-48f, 0f));
            m_ShopHeading = CreateFilterText(m_ShopHeaderRoot, "Heading", m_Theme?.HeadingFont, 30f, TextAlignmentOptions.TopLeft);
            m_ShopHeading.color = OasHudTheme.Body;
            Anchors(m_ShopHeading.rectTransform, new Vector2(0f, 1f), Vector2.one, new Vector2(64f, -60f), new Vector2(-48f, -22f));
            m_ShopDescription = CreateFilterText(m_ShopHeaderRoot, "Description", m_Theme?.BodyFont, 12f, TextAlignmentOptions.TopLeft);
            m_ShopDescription.color = OasHudTheme.Muted;
            Anchors(m_ShopDescription.rectTransform, new Vector2(0f, 1f), Vector2.one, new Vector2(64f, -88f), new Vector2(-48f, -61f));

            m_ShopTabsRoot = NewRect(Panel, "OasShopTabs");
            m_ShopTabButton = CreateFilterButton(m_ShopTabsRoot, "ShopTab", m_Theme?.BodyFont, out m_ShopTabLabel);
            Anchors(m_ShopTabButton.transform as RectTransform, Vector2.zero, new Vector2(0.22f, 1f), Vector2.zero, new Vector2(-5f, 0f));
            m_ShopTabButton.interactable = false;
            m_BuildTabButton = CreateFilterButton(m_ShopTabsRoot, "BuildTab", m_Theme?.BodyFont, out m_BuildTabLabel);
            Anchors(m_BuildTabButton.transform as RectTransform, new Vector2(0.22f, 0f), new Vector2(0.44f, 1f), new Vector2(5f, 0f), Vector2.zero);
            m_BuildTabButton.onClick.AddListener(() => m_ShopBuildTabRequested?.Invoke());
            OasHudTheme.ApplyFlatTab(m_ShopTabButton, m_ShopTabLabel, true);
            OasHudTheme.ApplyFlatTab(m_BuildTabButton, m_BuildTabLabel, false);
        }
        if (m_ShopEyebrow != null) m_ShopEyebrow.text = BuildInventoryHudCopy.ShopEyebrow(m_ShopFilterLanguage);
        if (m_ShopHeading != null)
        {
            m_ShopHeading.text = string.Empty;
            m_ShopHeading.enableAutoSizing = true;
            m_ShopHeading.fontSizeMin = 22f;
            m_ShopHeading.fontSizeMax = 30f;
            m_ShopHeading.textWrappingMode = TextWrappingModes.NoWrap;
            m_ShopHeading.overflowMode = TextOverflowModes.Overflow;
            Anchors(m_ShopHeading.rectTransform, new Vector2(0f, 1f), Vector2.one,
                new Vector2(64f, -72f), new Vector2(-48f, -20f));
        }
        if (m_ShopDescription != null)
        {
            m_ShopDescription.text = string.Empty;
            m_ShopDescription.textWrappingMode = TextWrappingModes.NoWrap;
            m_ShopDescription.overflowMode = TextOverflowModes.Ellipsis;
            Anchors(m_ShopDescription.rectTransform, new Vector2(0f, 1f), Vector2.one,
                new Vector2(64f, -100f), new Vector2(-48f, -72f));
        }
        if (m_ShopTabLabel != null) m_ShopTabLabel.text = BuildInventoryHudCopy.ShopTab(m_ShopFilterLanguage);
        if (m_BuildTabLabel != null) m_BuildTabLabel.text = BuildInventoryHudCopy.BuildTab(m_ShopFilterLanguage);
        m_Theme?.ApplyHeading(m_ShopHeading);
        OasHudTheme.ApplyFlatTab(m_ShopTabButton, m_ShopTabLabel, true);
        OasHudTheme.ApplyFlatTab(m_BuildTabButton, m_BuildTabLabel, false);
        if (m_ShopCheckoutRoot == null)
        {
            m_ShopCheckoutRoot = NewRect(Details, "OasShopCheckout");
            m_ShopCheckoutRoot.gameObject.layer = Details.gameObject.layer;
            m_ShopCheckoutRoot.SetSiblingIndex(Mathf.Min(1, Details.childCount - 1));
            OasHudTheme.AddSurface(m_ShopCheckoutRoot.gameObject, OasHudTheme.Card, 0f, 1f);
        }
        if (m_ShopQuantityLabel == null)
        {
            m_ShopQuantityLabel = CreateFilterText(Details, "InventoryHudQuantityLabel", m_Theme?.BodyFont,
                10f, TextAlignmentOptions.TopLeft);
            m_ShopQuantityLabel.color = OasHudTheme.Muted;
            m_ShopQuantityLabel.textWrappingMode = TextWrappingModes.NoWrap;
            m_ShopQuantityLabel.overflowMode = TextOverflowModes.Overflow;
        }
        if (m_ShopTotalLabel == null)
        {
            m_ShopTotalLabel = CreateFilterText(Details, "InventoryHudTotalLabel", m_Theme?.BodyFont,
                10f, TextAlignmentOptions.TopLeft);
            m_ShopTotalLabel.color = OasHudTheme.Muted;
            m_ShopTotalLabel.textWrappingMode = TextWrappingModes.NoWrap;
            m_ShopTotalLabel.overflowMode = TextOverflowModes.Overflow;
        }
        m_ShopQuantityLabel.text = BuildInventoryHudCopy.QuantityLabel(m_ShopFilterLanguage);
        m_ShopTotalLabel.text = BuildInventoryHudCopy.TotalLabel(m_ShopFilterLanguage);
        m_ShopCheckoutRoot.gameObject.SetActive(true);
    }

    void ToggleShopRefreshFold()
    {
        if (!IsSide || Mining) return;
        m_ShopRefreshExpanded = !m_ShopRefreshExpanded;
        if (m_ShopRefreshText == null) return;
        m_ShopRefreshText.maxVisibleLines = m_ShopRefreshExpanded ? 4 : 1;
        m_ShopRefreshText.overflowMode = m_ShopRefreshExpanded
            ? TextOverflowModes.Overflow
            : TextOverflowModes.Ellipsis;
        if (m_ShopRefreshFoldLabel != null)
            m_ShopRefreshFoldLabel.text = m_ShopRefreshExpanded ? "▲" : "▼";
        ApplySavedViewportLayout(m_CompactShopLayout);
        m_ShopRefreshFoldChanged?.Invoke();
    }

    internal void SetShopRefreshText(string value)
    {
        if (m_ShopRefreshText != null) m_ShopRefreshText.text = value ?? string.Empty;
    }

    public void SetShopBuildTabHandler(Action handler)
    {
        m_ShopBuildTabRequested = handler;
    }

    public void SetShopRefreshFoldChangedHandler(Action handler)
    {
        m_ShopRefreshFoldChanged = handler;
    }

    public void RefreshRows()
    {
        if (!IsSide) return;
        float scrollY = ListContent.anchoredPosition.y;
        m_ListRows.Clear();
        CaptureNewChildren();
        if (Mining)
        {
            foreach (var row in ListContent.GetComponentsInChildren<MineStatusCtrl>(true))
            {
                if (!row.gameObject.activeSelf) continue;
                var root = row.transform as RectTransform;
                m_ListRows.Add(root);
                root.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, m_ListWidth);
                root.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 112f);
                if (row.TryGetComponent<LayoutElement>(out var element))
                {
                    if (!m_RowHeights.ContainsKey(element)) m_RowHeights[element] = element.preferredHeight;
                    element.preferredHeight = 112f;
                }
                SetBox(root, "FaceIcon", Vector2.up, new Vector2(0f, 1f), 12f, -10f, 34f, 34f);
                SetBox(root, "Marker", Vector2.up, new Vector2(0f, 1f), 52f, -20f, 12f, 12f);
                SetBox(root, "NameText", Vector2.up, Vector2.up, 72f, -6f, m_ListWidth - 88f, 46f);
                SetBox(root, "GetChipText", Vector2.up, Vector2.up, 12f, -55f, m_ListWidth * 0.53f, 23f);
                SetBox(root, "GetChipNum", Vector2.one, Vector2.one, -16f, -55f, m_ListWidth * 0.4f, 23f);
                SetBox(root, "DurationText", Vector2.up, Vector2.up, 12f, -82f, m_ListWidth * 0.53f, 23f);
                SetBox(root, "DurationTime", Vector2.one, Vector2.one, -56f, -82f, m_ListWidth * 0.3f, 23f);
                SetBox(root, "Indicator", Vector2.one, Vector2.one, -8f, -78f, 28f, 28f);
                WrapChild(root, "NameText", 20f);
            }
            LayoutRebuilder.ForceRebuildLayoutImmediate(ListContent);
        }
        else
        {
            SavedShopLayoutProfile profile = m_CompactShopLayout ? m_CompactShopLayoutProfile : m_NormalShopLayout;
            float rowHeight = Mathf.Max(112f, profile.ListRowHeight);
            if (m_ShopRowsLayout != null)
            {
                m_ShopRowsLayout.enabled = true;
                m_ShopRowsLayout.spacing = profile.ListRowSpacing;
            }
            CacheRuntimeShopRows();
            foreach (ShopIconCtrl row in m_RuntimeShopRows)
            {
                if (row == null || !row.gameObject.activeSelf) continue;
                var root = row.transform as RectTransform;
                m_ListRows.Add(root);
                if (root.TryGetComponent(out Button rowButton)) rowButton.transition = Selectable.Transition.None;
                row.ApplySavedRowHeight(rowHeight);
                ApplySavedShopRowGeometry(row, profile);
            }
            if (m_ShopRowsLayout != null)
                LayoutRebuilder.ForceRebuildLayoutImmediate(ListContent);
        }
        // EventTriggerは未登録の種類のイベントも親への伝播を止める。
        EventTrigger[] triggers = Mining
            ? ListContent.GetComponentsInChildren<EventTrigger>(true)
            : GetActiveShopRowTriggers();
        foreach (EventTrigger trigger in triggers)
        {
            if (!trigger.TryGetComponent<SideHudScrollRelay>(out var relay))
                relay = trigger.gameObject.AddComponent<SideHudScrollRelay>();
            relay.Bind(this, ListScroll);
        }
        SetListScrollY(scrollY);
    }

    void ApplySavedShopRowGeometry(ShopIconCtrl row, SavedShopLayoutProfile profile)
    {
        if (row == null || !(row.transform is RectTransform root)) return;
        float rowHeight = Mathf.Max(112f, profile.ListRowHeight);
        SetBox(root, "SelectionBar", Vector2.up, Vector2.up, 0f, 0f, 5f, rowHeight);
        float iconSize = profile.ListIconSize;
        SetBox(root, "Icon", Vector2.up, Vector2.up, 16f,
            -(rowHeight - iconSize) * 0.5f, iconSize, iconSize);
        float nameX = profile.ListTextX;
        SetBox(root, "Marker", Vector2.up, Vector2.up,
            Mathf.Max(0f, nameX - 12f), -20f, 10f, 10f);
        SetBox(root, "NameText", Vector2.up, Vector2.up,
            nameX, -10f, Mathf.Max(0f, m_ListWidth - nameX - Mathf.Max(144f, profile.ListStatusWidth) - 50f), 33f);
        float rarityY = -Mathf.Max(44f, rowHeight - 44f);
        SetBox(root, "RarityBadge", Vector2.up, Vector2.up, nameX, rarityY, 70f, 22f);
        SetBox(root, "RarityStars", Vector2.up, Vector2.up, nameX + 7f, rarityY, 58f, 22f);
        float statusWidth = profile.ListStatusWidth;
        SetBox(root, "PriceText", Vector2.one, Vector2.one,
            -38f, -profile.ListPriceTop, statusWidth, profile.ListPriceHeight);
        SetBox(root, "SoldOutMark", Vector2.one, Vector2.one,
            -38f, -profile.ListSoldOutTop, statusWidth, profile.ListSoldOutHeight);
        SetBox(root, "StockText", Vector2.one, Vector2.one,
            -38f, -profile.ListStockY, statusWidth, profile.ListStockHeight);
        ShopIconCtrl.ApplyReadableRowGeometry(root);
    }

    public bool TryMoveListSelection(GameObject selected, float direction, out GameObject next)
    {
        next = null;
        if (!IsSide || selected == null) return false;
        int index = m_ListRows.FindIndex(r => r != null && (selected.transform == r || selected.transform.IsChildOf(r)));
        if (index < 0) return false;
        int step = direction > 0f ? -1 : 1;
        for (int i = index + step; i >= 0 && i < m_ListRows.Count; i += step)
        {
            var row = m_ListRows[i];
            if (row == null || !row.gameObject.activeInHierarchy) continue;
            next = row.gameObject;
            return true;
        }
        return false;
    }

    public void RevealListSelection(GameObject selected)
    {
        if (!IsSide || selected == null) return;
        var row = m_ListRows.Find(r => r != null && (selected.transform == r || selected.transform.IsChildOf(r)));
        if (row == null) return;
        var bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(ListScroll.viewport, row);
        var view = ListScroll.viewport.rect;
        float shift = bounds.max.y > view.yMax ? view.yMax - bounds.max.y
            : bounds.min.y < view.yMin ? view.yMin - bounds.min.y : 0f;
        if (Mathf.Abs(shift) > .01f) SetListScrollY(ListContent.anchoredPosition.y + shift);
    }

    void SetListScrollY(float y)
    {
        ListScroll.StopMovement();
        var position = ListContent.anchoredPosition;
        position.y = Mathf.Clamp(y, 0f, Mathf.Max(0f, ListContent.rect.height - ListScroll.viewport.rect.height));
        ListContent.anchoredPosition = position;
    }

    void OnTextChanged(UnityEngine.Object changed)
    {
        if (IsSide && Mining && changed is TMP_Text text && text.transform.IsChildOf(Details)) ReflowMiningDetails();
    }

    bool m_ShopEmptyExpanded;
    bool m_ShopStatusExpanded;
    bool m_ShopMessageLayoutPending;

    TMP_Text GetShopPurchaseStatus()
    {
        Transform status = Details != null ? Details.Find("InventoryHudPurchaseStatus") : null;
        return status != null && status.TryGetComponent(out TMP_Text text) ? text : null;
    }

    void OnShopMessageChanged(UnityEngine.Object changed)
    {
        if (Mining || m_ShopHeaderRoot == null || !(changed is TMP_Text text)) return;
        bool emptyChanged = text == m_ShopEmptyLabel && m_ShopEmptyExpanded != !string.IsNullOrEmpty(text.text);
        bool statusChanged = text == GetShopPurchaseStatus() && m_ShopStatusExpanded != text.text.Contains("\n");
        if ((!emptyChanged && !statusChanged) || m_ShopMessageLayoutPending) return;
        m_ShopMessageLayoutPending = true;
#if UNITY_EDITOR
        if (!Application.isPlaying)
        {
            UnityEditor.EditorApplication.delayCall += ApplyQueuedShopMessageLayout;
            return;
        }
#endif
        ApplyQueuedShopMessageLayoutAsync().Forget();
    }

    async UniTaskVoid ApplyQueuedShopMessageLayoutAsync()
    {
        try
        {
            // TMPのGraphic再構築が終わった次のフレームで通知欄を配置する。
            await UniTask.NextFrame(cancellationToken: this.GetCancellationTokenOnDestroy());
            ApplyQueuedShopMessageLayout();
        }
        catch (OperationCanceledException) { m_ShopMessageLayoutPending = false; }
    }

    void ApplyQueuedShopMessageLayout()
    {
        m_ShopMessageLayoutPending = false;
        if (this != null && isActiveAndEnabled) ApplySavedViewportLayout(m_CompactShopLayout);
    }

    void ReflowMiningDetails()
    {
        if (!Mining || DetailScroll == null || m_UpdatingText) return;
        m_UpdatingText = true;
        // フォントごとのアセンダー差で先頭行がマスクに掛からない余白。
        float y = 24f;
        foreach (var text in DetailScroll.content.GetComponentsInChildren<TMP_Text>(true))
        {
            Wrap(text, text.name == "NameText" ? 24f : 19f);
            float height = Mathf.Max(36f, text.GetPreferredValues(text.text, Details.rect.width - 56f, 0f).y + 8f);
            Box(text.rectTransform, Vector2.up, Vector2.up, 0f, -y, Details.rect.width - 56f, height);
            y += height + 18f;
        }
        DetailScroll.content.sizeDelta = new Vector2(0f, y);
        m_UpdatingText = false;
    }

    public void RestoreMenu()
    {
        if (!IsSide) return;
        DroneCameraFilterCtrl.UnregisterUiExclusion(Panel);
        IsSide = false;
        ListScroll.StopMovement();
        ListScroll.scrollSensitivity = m_MenuScrollSensitivity;
        m_ListRows.Clear();
        TMPro_EventManager.TEXT_CHANGED_EVENT.Remove(OnTextChanged);
        PageRoot.SetParent(m_MenuParent, false);
        Panel.localScale = m_MenuPanelScale;
        m_SideHost = null;
        PageRoot.SetSiblingIndex(m_MenuSibling);
        foreach (var entry in m_Rects) if (entry.Key != null) entry.Value.Apply(entry.Key);
        foreach (var entry in m_Texts) if (entry.Key != null) entry.Value.Apply(entry.Key);
        foreach (var entry in m_RowHeights) if (entry.Key != null) entry.Key.preferredHeight = entry.Value;
        if (m_ListLayout != null) m_ListLayout.enabled = m_MenuListLayoutEnabled;
        if (m_ShopFilterRoot != null) m_ShopFilterRoot.gameObject.SetActive(false);
        if (m_ShopRefreshText != null) m_ShopRefreshText.gameObject.SetActive(false);
        if (m_ShopRefreshFoldButton != null) m_ShopRefreshFoldButton.gameObject.SetActive(false);
        if (m_ShopCheckoutRoot != null) m_ShopCheckoutRoot.gameObject.SetActive(false);
        if (m_ShopRefreshSource != null) m_ShopRefreshSource.enabled = true;
        if (m_ShopPaneTitle != null)
        {
            m_ShopPaneTitle.SetActive(m_ShopPaneTitleWasActive);
            m_ShopPaneTitle = null;
        }
        CloseButton.SetActive(false);
        m_Rects.Clear(); m_Texts.Clear(); m_RowHeights.Clear();
    }

    EventTrigger[] GetActiveShopRowTriggers()
    {
        var triggers = new List<EventTrigger>();
        for (int i = 0; i < m_RuntimeShopRows.Count; i++)
        {
            ShopIconCtrl row = m_RuntimeShopRows[i];
            if (row == null || !row.gameObject.activeSelf) continue;
            EventTrigger[] rowTriggers = row.GetComponentsInChildren<EventTrigger>(true);
            for (int j = 0; j < rowTriggers.Length; j++)
                if (rowTriggers[j] != null) triggers.Add(rowTriggers[j]);
        }
        return triggers.ToArray();
    }

    static void WrapChild(Transform root, string name, float size)
    {
        var child = root.Find(name);
        if (child != null && child.TryGetComponent<TMP_Text>(out var text)) Wrap(text, size);
    }
    static void Wrap(TMP_Text text, float size)
    {
        text.enableAutoSizing = false;
        text.fontSize = size;
        text.textWrappingMode = TextWrappingModes.Normal;
        text.overflowMode = TextOverflowModes.Overflow;
    }
    static void SetBox(Transform root, string path, Vector2 anchor, Vector2 pivot, float x, float y, float w, float h)
    {
        if (root.Find(path) is RectTransform rect) Box(rect, anchor, pivot, x, y, w, h);
    }
    static void Box(RectTransform r, Vector2 anchor, Vector2 pivot, float x, float y, float w, float h)
    {
        r.anchorMin = r.anchorMax = anchor;
        r.pivot = pivot;
        r.anchoredPosition = new Vector2(x, y);
        r.sizeDelta = new Vector2(w, h);
    }

    internal void EnsureShopFilterUi(OasHudThemeRuntime theme, TMP_FontAsset font, LocalizationLanguage language)
    {
        if (Mining || Panel == null) return;
        m_Theme = theme;
        m_ShopFilterLanguage = language;
        bool created = false;
        if (m_ShopFilterRoot == null)
        {
            if (Application.isPlaying)
            {
                Debug.LogError("[OAS HUD] ShopフィルターTemplateが未保存です。OasGameHudAuthoringを実行してください。", this);
                return;
            }
            created = true;
            m_ShopFilterRoot = NewRect(Panel, "ShopInventoryFilters");
            OasHudTheme.AddSurface(m_ShopFilterRoot.gameObject, OasHudTheme.Panel, 6f);

            m_ShopSearch = CreateSearchField(m_ShopFilterRoot, font);
            Anchors(m_ShopSearch.transform as RectTransform, new Vector2(0f, 0.5f), new Vector2(0.39f, 1f), Vector2.zero, new Vector2(-5f, 0f));
            m_ShopCategory = CreateDropdown(m_ShopFilterRoot, "Category", font);
            Anchors(m_ShopCategory.transform as RectTransform, new Vector2(0.39f, 0.5f), new Vector2(0.64f, 1f), new Vector2(5f, 0f), new Vector2(-5f, 0f));
            m_ShopRarity = CreateDropdown(m_ShopFilterRoot, "Rarity", font);
            Anchors(m_ShopRarity.transform as RectTransform, new Vector2(0.64f, 0.5f), new Vector2(0.84f, 1f), new Vector2(5f, 0f), new Vector2(-5f, 0f));
            m_ShopClearButton = CreateFilterButton(m_ShopFilterRoot, "Clear", font, out m_ShopClearLabel);
            Anchors(m_ShopClearButton.transform as RectTransform, new Vector2(0.84f, 0.5f), Vector2.one, new Vector2(5f, 0f), Vector2.zero);
            m_ShopCountLabel = CreateFilterText(m_ShopFilterRoot, "Count", font, 17f, TextAlignmentOptions.MidlineLeft);
            Anchors(m_ShopCountLabel.rectTransform, new Vector2(0f, 0f), new Vector2(0.3f, 0.44f), new Vector2(4f, 0f), Vector2.zero);
            m_ShopEmptyLabel = CreateFilterText(m_ShopFilterRoot, "Empty", font, 15f, TextAlignmentOptions.MidlineLeft);
            m_ShopEmptyLabel.color = new Color32(218, 101, 85, 255);
            Anchors(m_ShopEmptyLabel.rectTransform, new Vector2(0.3f, 0f), new Vector2(1f, 0.44f), Vector2.zero, Vector2.zero);
            m_ShopCategoryLabel = CreateFilterText(m_ShopFilterRoot, "CategoryLabel", font, 10f, TextAlignmentOptions.TopLeft);
            m_ShopRarityLabel = CreateFilterText(m_ShopFilterRoot, "RarityLabel", font, 10f, TextAlignmentOptions.TopLeft);
            m_ShopCategoryLabel.color = OasHudTheme.Muted;
            m_ShopRarityLabel.color = OasHudTheme.Muted;
            ConfigureCompactText(m_ShopCategoryLabel, 10f, 9f);
            ConfigureCompactText(m_ShopRarityLabel, 10f, 9f);

            m_ShopSearch.onValueChanged.AddListener(_ => NotifyShopFilterChanged());
            m_ShopCategory.onValueChanged.AddListener(_ => NotifyShopFilterChanged());
            m_ShopRarity.onValueChanged.AddListener(_ => NotifyShopFilterChanged());
            m_ShopClearButton.onClick.AddListener(ClearShopFilters);
        }

        if (created)
        {
            if (m_ShopSearch != null)
                m_ShopSearch.targetGraphic = OasHudTheme.AddSurface(m_ShopSearch.gameObject, OasHudTheme.Detail, 6f, 1f);
            if (m_ShopCategory != null)
                m_ShopCategory.targetGraphic = OasHudTheme.AddSurface(m_ShopCategory.gameObject, OasHudTheme.Detail, 6f, 1f);
            if (m_ShopRarity != null)
                m_ShopRarity.targetGraphic = OasHudTheme.AddSurface(m_ShopRarity.gameObject, OasHudTheme.Detail, 6f, 1f);
        }

        ApplyShopFilterLanguage(font, language);
        if (IsSide)
        {
            m_ShopFilterRoot.gameObject.SetActive(true);
        }
    }

#if UNITY_EDITOR
    public void EditorApplySavedShopTextStyle()
    {
        if (Application.isPlaying || Mining || m_ShopFilterRoot == null || Details == null) return;
        // 保存済み画面と同じ制御文字のサイズ・折返しを複製に適用する。
        PrepareSavedShopFilterText();
        ConfigureShopMessageText(m_ShopEmptyLabel, 15f);
        foreach (TMP_Text label in m_ShopFilterRoot.GetComponentsInChildren<TMP_Text>(true))
            if (label.name == "CategoryLabel" || label.name == "RarityLabel")
                ConfigureSavedControlText(label, 10f, 8f);
    }

    internal void EditorApplyPreviewLanguage(OasHudThemeRuntime theme, TMP_FontAsset font,
        LocalizationLanguage language)
    {
        if (Application.isPlaying || Mining || m_ShopFilterRoot == null ||
            m_ShopSearch == null || m_ShopCategory == null || m_ShopRarity == null ||
            m_ShopClearLabel == null) return;
        m_Theme = theme;
        if (PageRoot != null)
            foreach (TMP_Text text in PageRoot.GetComponentsInChildren<TMP_Text>(true))
            {
                if (theme != null) theme.ApplyBody(text);
                else if (font != null) text.font = font;
            }
        ApplyShopFilterLanguage(font, language);
        ApplyShopBPalette();
        SetShopFilterResult(0, true);
    }

    public void EditorAdoptShopRowTemplate(ShopIconCtrl template)
    {
        if (Application.isPlaying)
            throw new InvalidOperationException("Play中はShopRowTemplateを変更できません。");
        m_ShopRowTemplate = template;
        m_RuntimeShopRows.Clear();
        if (m_ShopRowTemplate == null) return;
        m_ShopRowTemplate.name = "ShopRowTemplate";
        m_ShopRowTemplate.EditorPrepareAsTemplate();
        m_ShopRowTemplate.gameObject.SetActive(false);
    }

    public void EditorBuildSavedShopPresentation(TMP_FontAsset font, LocalizationLanguage language)
    {
        if (Application.isPlaying)
            throw new InvalidOperationException("Play中はShop HUDを再構築できません。");
        if (Mining || Panel == null) return;
        EnsureMockBShopChrome();
        EnsureSavedShopRefreshPresentation(font);
        EnsureShopFilterUi(null, font, language);
        PrepareSavedShopFilterText();
        EnsureSavedShopRowsLayout();
        Transform phase = Panel.Find("ShopList_Phase1");
        if (phase != null)
        {
            SetEditorChildActive(phase, "ListTitle", false);
            SetEditorChildActive(phase, "ChipsHeldText", false);
            SetEditorChildActive(phase, "HeaderLine", false);
            Transform refresh = phase.Find("NextRefreshTimeText");
            if (refresh != null && refresh.TryGetComponent(out TMP_Text refreshText))
            {
                m_ShopRefreshSource = refreshText;
                m_ShopRefreshSource.enabled = false;
                if (m_ShopRefreshText != null) m_ShopRefreshText.text = refreshText.text;
            }
        }
        Transform paneTitle = Details != null ? Details.Find("PaneTitle") : null;
        if (paneTitle != null) paneTitle.gameObject.SetActive(false);
        if (ListContent != null)
        {
            if (m_ShopRowTemplate == null)
                throw new InvalidOperationException("ShopRowTemplateが未設定です。Authoringの行移行処理を確認してください。");
            m_ShopRowTemplate.EditorBuildSavedPresentation();
            m_ShopRowTemplate.ApplySavedRowHeight(m_NormalShopLayout.ListRowHeight);
            m_ShopRowTemplate.ApplyInventoryHudFont(font);
            m_ShopRowTemplate.gameObject.SetActive(false);
            LayoutRebuilder.ForceRebuildLayoutImmediate(ListContent);
        }
        EnsureShopListViewportMask();
        DisableLegacyShopDecorations();
        ApplySavedViewportLayout(false);
        ApplySavedShopRowGeometry(m_ShopRowTemplate, m_NormalShopLayout);
        ApplyShopBPalette();
        BakeSavedShopButtons();
        if (m_ShopTabsRoot != null) m_ShopTabsRoot.gameObject.SetActive(false);
        if (CloseButton != null) CloseButton.SetActive(false);
        BindSavedShopEvents();
        Button[] buttons = Panel.GetComponentsInChildren<Button>(true);
        for (int i = 0; i < buttons.Length; i++)
        {
            if (buttons[i] == m_BuildTabButton || buttons[i] == m_ShopClearButton || buttons[i] == m_ShopRefreshFoldButton)
                buttons[i].onClick.RemoveAllListeners();
        }
        if (m_ShopSearch != null) m_ShopSearch.onValueChanged.RemoveAllListeners();
        if (m_ShopCategory != null) m_ShopCategory.onValueChanged.RemoveAllListeners();
        if (m_ShopRarity != null) m_ShopRarity.onValueChanged.RemoveAllListeners();
    }

    void EnsureSavedShopRowsLayout()
    {
        if (ListContent == null) return;
        LayoutGroup[] layouts = ListContent.GetComponents<LayoutGroup>();
        for (int i = 0; i < layouts.Length; i++)
            if (layouts[i] != null && layouts[i] != m_ShopRowsLayout)
                layouts[i].enabled = false;
        if (m_ShopRowsLayout == null && !ListContent.TryGetComponent(out m_ShopRowsLayout))
            m_ShopRowsLayout = ListContent.gameObject.AddComponent<VerticalLayoutGroup>();
        m_ShopRowsLayout.enabled = true;
        m_ShopRowsLayout.padding = new RectOffset(0, 0, 0, 0);
        m_ShopRowsLayout.spacing = m_NormalShopLayout.ListRowSpacing;
        m_ShopRowsLayout.childAlignment = TextAnchor.UpperLeft;
        m_ShopRowsLayout.childControlWidth = true;
        m_ShopRowsLayout.childControlHeight = true;
        m_ShopRowsLayout.childForceExpandWidth = true;
        m_ShopRowsLayout.childForceExpandHeight = false;
        if (m_ShopRowsFitter == null && !ListContent.TryGetComponent(out m_ShopRowsFitter))
            m_ShopRowsFitter = ListContent.gameObject.AddComponent<ContentSizeFitter>();
        m_ShopRowsFitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
        m_ShopRowsFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
    }

    void EnsureSavedShopRefreshPresentation(TMP_FontAsset font)
    {
        if (m_ShopRefreshText == null)
        {
            Transform existing = Panel.Find("OasShopRefreshText");
            if (existing != null) existing.TryGetComponent(out m_ShopRefreshText);
        }
        if (m_ShopRefreshText == null)
            m_ShopRefreshText = CreateFilterText(
                Panel, "OasShopRefreshText", font, 12f, TextAlignmentOptions.TopLeft);
        if (font != null) m_ShopRefreshText.font = font;
        m_ShopRefreshText.color = OasHudTheme.Muted;
        m_ShopRefreshText.enableAutoSizing = true;
        m_ShopRefreshText.fontSizeMin = 10f;
        m_ShopRefreshText.fontSizeMax = 12f;
        m_ShopRefreshText.textWrappingMode = TextWrappingModes.Normal;
        m_ShopRefreshText.overflowMode = TextOverflowModes.Ellipsis;
        m_ShopRefreshText.maxVisibleLines = 1;
        m_ShopRefreshText.raycastTarget = false;
        m_ShopRefreshText.gameObject.SetActive(true);

        if (m_ShopRefreshFoldButton == null)
        {
            Transform existing = Panel.Find("OasShopRefreshFold");
            if (existing != null)
            {
                existing.TryGetComponent(out m_ShopRefreshFoldButton);
                Transform label = existing.Find("Label");
                if (label != null) label.TryGetComponent(out m_ShopRefreshFoldLabel);
            }
        }
        if (m_ShopRefreshFoldButton == null)
            m_ShopRefreshFoldButton = CreateFilterButton(
                Panel, "OasShopRefreshFold", font, out m_ShopRefreshFoldLabel);
        if (m_ShopRefreshFoldLabel == null)
        {
            Transform label = m_ShopRefreshFoldButton.transform.Find("Label");
            if (label != null) label.TryGetComponent(out m_ShopRefreshFoldLabel);
        }
        if (m_ShopRefreshFoldLabel != null)
        {
            if (font != null) m_ShopRefreshFoldLabel.font = font;
            m_ShopRefreshFoldLabel.text = "▼";
            m_ShopRefreshFoldLabel.fontSize = 11f;
            m_ShopRefreshFoldLabel.color = OasHudTheme.Body;
        }
        m_ShopRefreshFoldButton.gameObject.SetActive(true);
    }

    void PrepareSavedShopFilterText()
    {
        if (m_ShopSearch != null && m_ShopSearch.textViewport != null)
        {
            Anchors(m_ShopSearch.textViewport, Vector2.zero, Vector2.one,
                new Vector2(10f, 2f), new Vector2(-10f, -2f));
            ConfigureSavedControlText(m_ShopSearch.textComponent, 15f, 12f);
            if (m_ShopSearch.placeholder is TMP_Text placeholder)
                ConfigureSavedControlText(placeholder, 15f, 12f);
        }
        ConfigureSavedControlText(m_ShopCategory != null ? m_ShopCategory.captionText : null, 15f, 11f);
        ConfigureSavedControlText(m_ShopRarity != null ? m_ShopRarity.captionText : null, 15f, 11f);
        ConfigureSavedControlText(m_ShopClearLabel, 14f, 10f);
        ConfigureSavedControlText(m_ShopCountLabel, 16f, 12f);
        ConfigureSavedControlText(m_ShopEmptyLabel, 15f, 11f);
        if (m_ShopCountLabel != null)
        {
            m_ShopCountLabel.alignment = TextAlignmentOptions.MidlineLeft;
            m_ShopCountLabel.overflowMode = TextOverflowModes.Overflow;
        }
    }

    void BakeSavedShopButtons()
    {
        BakeSavedShopButton("ElementRange/Purchase/PurchaseButton", true);
        BakeSavedShopButton("ElementRange/QuantityControls/DecreaseQuantityButton", false);
        BakeSavedShopButton("ElementRange/QuantityControls/IncreaseQuantityButton", false);
    }

    void BakeSavedShopButton(string path, bool primary)
    {
        Transform child = Details != null ? Details.Find(path) : null;
        if (child == null || !child.TryGetComponent(out Button button)) return;
        OasRoundedGraphic surface = OasHudTheme.AddSurface(
            button.gameObject,
            primary ? OasHudTheme.Action : OasHudTheme.Card,
            primary ? 5f : 6f,
            primary ? 0f : 1f);
        button.targetGraphic = surface;
        ColorBlock colors = button.colors;
        colors.normalColor = Color.white;
        colors.highlightedColor = Color.white;
        colors.selectedColor = Color.white;
        colors.pressedColor = primary
            ? new Color(0.78f, 0.68f, 0.62f, 1f)
            : new Color(0.82f, 0.72f, 0.64f, 1f);
        colors.disabledColor = new Color(0.5f, 0.5f, 0.5f, 0.72f);
        colors.colorMultiplier = 1f;
        button.colors = colors;
        foreach (TMP_Text label in child.GetComponentsInChildren<TMP_Text>(true))
            label.color = primary ? OasHudTheme.SelectedText : OasHudTheme.Body;
    }

    static void ConfigureSavedControlText(TMP_Text text, float maxSize, float minSize)
    {
        if (text == null) return;
        text.enableAutoSizing = true;
        text.fontSizeMin = minSize;
        text.fontSizeMax = maxSize;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.overflowMode = TextOverflowModes.Ellipsis;
    }

    static void SetEditorChildActive(Transform root, string path, bool active)
    {
        Transform child = root != null ? root.Find(path) : null;
        if (child != null) child.gameObject.SetActive(active);
    }
#endif

    public void ApplyShopFilterLanguage(TMP_FontAsset font, LocalizationLanguage language)
    {
        if (Mining || m_ShopFilterRoot == null) return;
        m_ShopFilterLanguage = language;
        foreach (TMP_Text text in m_ShopFilterRoot.GetComponentsInChildren<TMP_Text>(true))
        {
            if (m_Theme != null) m_Theme.ApplyBody(text);
            else if (font != null) text.font = font;
        }
        if (m_ShopRefreshText != null)
        {
            if (m_Theme != null) m_Theme.ApplyBody(m_ShopRefreshText);
            else if (font != null) m_ShopRefreshText.font = font;
        }
        if (m_ShopRefreshFoldLabel != null)
        {
            if (m_Theme != null) m_Theme.ApplyBody(m_ShopRefreshFoldLabel);
            else if (font != null) m_ShopRefreshFoldLabel.font = font;
        }

        if (m_ShopEyebrow != null) m_ShopEyebrow.text = BuildInventoryHudCopy.ShopEyebrow(language);
        if (m_ShopHeading != null) m_ShopHeading.text = string.Empty;
        if (m_ShopDescription != null) m_ShopDescription.text = string.Empty;
        ConfigureShopMessageText(m_ShopEmptyLabel, 15f);
        if (m_ShopTabLabel != null) m_ShopTabLabel.text = BuildInventoryHudCopy.ShopTab(language);
        if (m_BuildTabLabel != null) m_BuildTabLabel.text = BuildInventoryHudCopy.BuildTab(language);
        if (m_ShopCategoryLabel != null) m_ShopCategoryLabel.text = BuildInventoryHudCopy.CategoryLabel(language);
        if (m_ShopRarityLabel != null) m_ShopRarityLabel.text = BuildInventoryHudCopy.RarityLabel(language);
        if (m_ShopQuantityLabel != null) m_ShopQuantityLabel.text = BuildInventoryHudCopy.QuantityLabel(language);
        if (m_ShopTotalLabel != null) m_ShopTotalLabel.text = BuildInventoryHudCopy.TotalLabel(language);
        m_Theme?.ApplyHeading(m_ShopHeading);

        if (m_ShopSearch.placeholder is TMP_Text placeholder)
            placeholder.text = BuildInventoryHudCopy.Search(language);
        int category = m_ShopCategory.value;
        int rarity = m_ShopRarity.value;
        m_SuppressShopFilterChanged = true;
        m_ShopCategory.ClearOptions();
        m_ShopCategory.AddOptions(new List<string>
        {
            BuildInventoryHudCopy.CategoryAll(language),
            BuildInventoryHudCopy.Category(language, GreenCategory.Furniture),
            BuildInventoryHudCopy.Category(language, GreenCategory.Vegetation),
            BuildInventoryHudCopy.Category(language, GreenCategory.Natural),
            BuildInventoryHudCopy.Category(language, GreenCategory.Structure),
        });
        m_ShopRarity.ClearOptions();
        m_ShopRarity.AddOptions(new List<string>
        {
            BuildInventoryHudCopy.RarityAll(language),
            BuildInventoryHudCopy.RarityFilter(language, 1),
            BuildInventoryHudCopy.RarityFilter(language, 2),
            BuildInventoryHudCopy.RarityFilter(language, 3),
        });
        m_ShopCategory.SetValueWithoutNotify(Mathf.Clamp(category, 0, 4));
        m_ShopRarity.SetValueWithoutNotify(Mathf.Clamp(rarity, 0, 3));
        m_ShopCategory.RefreshShownValue();
        m_ShopRarity.RefreshShownValue();
        m_ShopClearLabel.text = BuildInventoryHudCopy.ClearFilters(language);
        m_SuppressShopFilterChanged = false;
    }

    public void SetShopFilterChangedHandler(Action handler)
    {
        m_ShopFilterChanged = handler;
    }

    public void SetShopFilterResult(int count, bool empty)
    {
        if (m_ShopCountLabel != null)
            m_ShopCountLabel.text = BuildInventoryHudCopy.ShopResultCount(m_ShopFilterLanguage, count);
        if (m_ShopEmptyLabel != null)
            m_ShopEmptyLabel.text = empty ? BuildInventoryHudCopy.ShopEmpty(m_ShopFilterLanguage) : string.Empty;
        ApplySavedViewportLayout(m_CompactShopLayout);
    }

    public bool TryCancelShopFilterEditing()
    {
        if (Mining) return false;
        if (m_ShopCategory != null && m_ShopCategory.IsExpanded)
        {
            m_ShopCategory.Hide();
            Select(m_ShopCategory.gameObject);
            return true;
        }
        if (m_ShopRarity != null && m_ShopRarity.IsExpanded)
        {
            m_ShopRarity.Hide();
            Select(m_ShopRarity.gameObject);
            return true;
        }
        if (m_ShopSearch == null || !m_ShopSearch.isFocused) return false;
        m_ShopSearch.DeactivateInputField();
        Select(m_ShopClearButton.gameObject);
        return true;
    }

    void ClearShopFilters()
    {
        m_SuppressShopFilterChanged = true;
        m_ShopSearch.SetTextWithoutNotify(string.Empty);
        m_ShopCategory.SetValueWithoutNotify(0);
        m_ShopRarity.SetValueWithoutNotify(0);
        m_SuppressShopFilterChanged = false;
        NotifyShopFilterChanged();
    }

    void NotifyShopFilterChanged()
    {
        if (!m_SuppressShopFilterChanged) m_ShopFilterChanged?.Invoke();
    }

    void ApplyShopBPalette()
    {
        if (Mining || Panel == null) return;
        foreach (TMP_Text text in Panel.GetComponentsInChildren<TMP_Text>(true))
        {
            if (text == null) continue;
            bool heading = text == m_ShopHeading || text.name.Contains("Price");
            if (heading) m_Theme?.ApplyHeading(text);
            else m_Theme?.ApplyBody(text);
            if (text == m_ShopHeading) text.color = OasHudTheme.Body;
            else if (text == m_ShopEyebrow || text == m_ShopDescription || text == m_ShopRefreshText)
                text.color = OasHudTheme.Muted;
        }
        SpaceCasino.UI.OasGameUiStyle.Apply(Panel);
        SpaceCasino.UI.OasPixelFrameGraphic.AddHeaderPattern(m_ShopHeaderRoot);
        StyleShopDetails();
        if (m_ShopFilterRoot != null)
            foreach (TMP_Text text in m_ShopFilterRoot.GetComponentsInChildren<TMP_Text>(true))
            {
                bool caption = text == m_ShopCategoryLabel || text == m_ShopRarityLabel;
                ConfigureCompactText(text, caption ? 16f : 22f, caption ? 14f : 18f);
                if (caption) text.color = OasHudTheme.Muted;
            }
        ConfigureShopMessageText(m_ShopEmptyLabel, 15f);
    }

    void StyleShopDetails()
    {
        SetShopTextStyle("ElementRange/Title/Text (TMP)", 22f, false, OasHudTheme.Body);
        SetShopTextStyle("ElementRange/Scroll View/Viewport/Content/Text (TMP)", 18f, false, OasHudTheme.Body);
        SetShopTextStyle("ElementRange/Description/PriceText (TMP)", 24f, true, OasHudTheme.Body);
        SetShopTextStyle("InventoryHudSelectedLabel", 16f, false, OasHudTheme.Muted);
        SetShopTextStyle("InventoryHudRarity", 16f, false, OasHudTheme.Action);
        SetShopTextStyle("InventoryHudPurchaseStatus", 18f, false, OasHudTheme.Muted);
        ConfigureCompactText(m_ShopQuantityLabel, 16f, 14f);
        ConfigureCompactText(m_ShopTotalLabel, 16f, 14f);
        if (m_ShopQuantityLabel != null) m_ShopQuantityLabel.color = OasHudTheme.Muted;
        if (m_ShopTotalLabel != null) m_ShopTotalLabel.color = OasHudTheme.Muted;
        if (Details.Find("ElementRange/Purchase/PurchaseButton") is Transform purchase &&
            purchase.TryGetComponent(out Button purchaseButton))
        {
            m_Theme?.ApplyButton(purchaseButton, true);
            foreach (TMP_Text label in purchase.GetComponentsInChildren<TMP_Text>(true))
            {
                m_Theme?.ApplyBody(label);
                label.fontSize = 22f;
                label.color = OasHudTheme.Body;
                label.enableAutoSizing = true;
                label.fontSizeMin = 18f;
                label.fontSizeMax = 22f;
                label.textWrappingMode = TextWrappingModes.NoWrap;
                label.overflowMode = TextOverflowModes.Overflow;
            }
            if (purchaseButton.TryGetComponent(out SpaceCasino.UI.OasSelectableView view)) view.Refresh();
        }
        ApplyShopSecondaryButton("ElementRange/QuantityControls/DecreaseQuantityButton");
        ApplyShopSecondaryButton("ElementRange/QuantityControls/IncreaseQuantityButton");
        SetShopTextStyle("ElementRange/QuantityControls/QuantityText", 22f, true, OasHudTheme.Body);
        SetShopTextStyle("ElementRange/StockInfoText", 18f, false, OasHudTheme.Muted);
        SetShopTextAlignment("ElementRange/Title/Text (TMP)", TextAlignmentOptions.MidlineLeft);
        SetShopTextAlignment("ElementRange/Scroll View/Viewport/Content/Text (TMP)", TextAlignmentOptions.TopLeft);
        SetShopTextAlignment("ElementRange/Description/PriceText (TMP)", TextAlignmentOptions.MidlineRight);
        DisableGraphicAtPath(Details, "ElementRange/Scroll View");
        DisableGraphicAtPath(Details, "ElementRange/Purchase/PurchaseButton/Frame");
        DisableGraphicAtPath(Details, "ElementRange/QuantityControls/DecreaseQuantityButton/Frame");
        DisableGraphicAtPath(Details, "ElementRange/QuantityControls/IncreaseQuantityButton/Frame");
    }

    void ApplyShopSecondaryButton(string path)
    {
        Transform child = Details.Find(path);
        if (child == null || !child.TryGetComponent(out Button button)) return;
        m_Theme?.ApplyButton(button, false);
        foreach (TMP_Text label in child.GetComponentsInChildren<TMP_Text>(true))
        {
            m_Theme?.ApplyBody(label);
            label.fontSize = 14f;
            label.color = OasHudTheme.Body;
        }
    }

    void SetShopTextStyle(string path, float size, bool heading, Color color)
    {
        Transform child = Details.Find(path);
        if (child == null || !child.TryGetComponent(out TMP_Text text)) return;
        if (heading) m_Theme?.ApplyHeading(text); else m_Theme?.ApplyBody(text);
        text.enableAutoSizing = false;
        text.fontSize = size;
        text.color = color;
        text.overflowMode = TextOverflowModes.Ellipsis;
        if (path == "InventoryHudPurchaseStatus") ConfigureShopMessageText(text, 14f);
    }

    // 改行した通知の理由と操作案内を両方表示する。
    static void ConfigureShopMessageText(TMP_Text text, float maxSize)
    {
        if (text == null) return;
        text.enableAutoSizing = true;
        text.fontSizeMin = 11f;
        text.fontSizeMax = maxSize;
        text.textWrappingMode = TextWrappingModes.Normal;
        text.overflowMode = TextOverflowModes.Ellipsis;
    }

    void SetShopTextAlignment(string path, TextAlignmentOptions alignment)
    {
        Transform child = Details.Find(path);
        if (child != null && child.TryGetComponent(out TMP_Text text)) text.alignment = alignment;
    }

    static void ConfigureCompactText(TMP_Text text, float maxSize, float minSize)
    {
        if (text == null) return;
        text.enableAutoSizing = true;
        text.fontSizeMin = minSize;
        text.fontSizeMax = maxSize;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.overflowMode = TextOverflowModes.Overflow;
    }

    void EnsureShopListViewportMask()
    {
        if (List == null || ListScroll == null) return;
        if (List.TryGetComponent(out Image maskImage))
        {
            maskImage.enabled = true;
            maskImage.sprite = null;
            maskImage.type = Image.Type.Simple;
            maskImage.color = Color.white;
            maskImage.raycastTarget = true;
        }
        if (!List.TryGetComponent(out Mask mask)) mask = List.gameObject.AddComponent<Mask>();
        mask.enabled = true;
        mask.showMaskGraphic = false;
        if (List.TryGetComponent(out RectMask2D rectMask)) rectMask.enabled = false;
        ListScroll.viewport = List;
        ListScroll.content = ListContent;
    }

    void DisableLegacyShopDecorations()
    {
        if (Panel == null) return;
        foreach (Graphic graphic in Panel.GetComponentsInChildren<Graphic>(true))
        {
            if (graphic == null || graphic is TMP_Text || graphic is OasRoundedGraphic || graphic == m_ShopHudMaskGraphic)
                continue;
            string objectName = graphic.name;
            if (objectName.Equals("PanelFrame", StringComparison.OrdinalIgnoreCase) ||
                objectName.Equals("ScanLines", StringComparison.OrdinalIgnoreCase) ||
                objectName.Equals("GrimeVignette", StringComparison.OrdinalIgnoreCase) ||
                objectName.Equals("TitleSep", StringComparison.OrdinalIgnoreCase) ||
                objectName.Equals("Frame", StringComparison.OrdinalIgnoreCase))
                graphic.enabled = false;
        }
    }

    Graphic m_ShopHudMaskGraphic => List != null && List.TryGetComponent(out Image image) ? image : null;

    static void DisableGraphicAtPath(Transform root, string path)
    {
        Transform child = root != null ? root.Find(path) : null;
        if (child != null && child.TryGetComponent(out Graphic graphic)) graphic.enabled = false;
    }

    static RectTransform NewRect(Transform parent, string name)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return (RectTransform)go.transform;
    }

    static TMP_Text CreateFilterText(Transform parent, string name, TMP_FontAsset font, float size, TextAlignmentOptions alignment)
    {
        RectTransform rect = NewRect(parent, name);
        TextMeshProUGUI text = rect.gameObject.AddComponent<TextMeshProUGUI>();
        text.fontSize = size;
        text.alignment = alignment;
        text.color = new Color32(243, 230, 206, 255);
        text.raycastTarget = false;
        text.overflowMode = TextOverflowModes.Ellipsis;
        if (font != null) text.font = font;
        return text;
    }

    static TMP_InputField CreateSearchField(Transform parent, TMP_FontAsset font)
    {
        RectTransform root = NewRect(parent, "Search");
        Image image = root.gameObject.AddComponent<Image>();
        image.color = new Color32(19, 13, 9, 255);
        TMP_InputField field = root.gameObject.AddComponent<TMP_InputField>();
        RectTransform viewport = NewRect(root, "Text Area");
        Anchors(viewport, Vector2.zero, Vector2.one, new Vector2(10f, 4f), new Vector2(-10f, -4f));
        Image viewportImage = viewport.gameObject.AddComponent<Image>();
        viewportImage.color = Color.white;
        viewport.gameObject.AddComponent<Mask>().showMaskGraphic = false;
        TMP_Text placeholder = CreateFilterText(viewport, "Placeholder", font, 16f, TextAlignmentOptions.MidlineLeft);
        placeholder.color = new Color32(205, 189, 164, 210);
        Anchors(placeholder.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        TMP_Text value = CreateFilterText(viewport, "Text", font, 16f, TextAlignmentOptions.MidlineLeft);
        Anchors(value.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        field.textViewport = viewport;
        field.placeholder = placeholder;
        field.textComponent = value;
        field.lineType = TMP_InputField.LineType.SingleLine;
        field.targetGraphic = image;
        return field;
    }

    static TMP_Dropdown CreateDropdown(Transform parent, string name, TMP_FontAsset font)
    {
        RectTransform root = NewRect(parent, name);
        Image image = root.gameObject.AddComponent<Image>();
        image.color = new Color32(19, 13, 9, 255);
        TMP_Dropdown dropdown = root.gameObject.AddComponent<TMP_Dropdown>();
        dropdown.targetGraphic = image;
        TMP_Text caption = CreateFilterText(root, "Label", font, 15f, TextAlignmentOptions.MidlineLeft);
        Anchors(caption.rectTransform, Vector2.zero, Vector2.one, new Vector2(8f, 2f), new Vector2(-22f, -2f));
        TMP_Text arrow = CreateFilterText(root, "Arrow", font, 14f, TextAlignmentOptions.Center);
        arrow.text = "▼";
        arrow.color = new Color32(237, 137, 63, 255);
        Anchors(arrow.rectTransform, new Vector2(1f, 0f), Vector2.one, new Vector2(-22f, 0f), Vector2.zero);
        RectTransform template = NewRect(root, "Template");
        template.anchorMin = new Vector2(0f, 0f); template.anchorMax = new Vector2(1f, 0f);
        template.pivot = new Vector2(0.5f, 1f); template.anchoredPosition = new Vector2(0f, -2f);
        template.sizeDelta = new Vector2(0f, 180f);
        Image templateImage = template.gameObject.AddComponent<Image>();
        templateImage.color = new Color32(19, 13, 9, 255);
        ScrollRect scroll = template.gameObject.AddComponent<ScrollRect>();
        scroll.horizontal = false;
        RectTransform viewport = NewRect(template, "Viewport");
        Anchors(viewport, Vector2.zero, Vector2.one, new Vector2(2f, 2f), new Vector2(-2f, -2f));
        Image viewportImage = viewport.gameObject.AddComponent<Image>();
        viewportImage.color = Color.white;
        viewport.gameObject.AddComponent<Mask>().showMaskGraphic = false;
        RectTransform content = NewRect(viewport, "Content");
        content.anchorMin = new Vector2(0f, 1f); content.anchorMax = Vector2.one;
        content.pivot = new Vector2(0.5f, 1f); content.sizeDelta = Vector2.zero;
        VerticalLayoutGroup layout = content.gameObject.AddComponent<VerticalLayoutGroup>();
        layout.childControlHeight = false; layout.childControlWidth = true; layout.childForceExpandWidth = true;
        ContentSizeFitter fitter = content.gameObject.AddComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        RectTransform item = NewRect(content, "Item");
        item.sizeDelta = new Vector2(0f, 40f);
        item.gameObject.AddComponent<LayoutElement>().preferredHeight = 40f;
        Image itemBackground = item.gameObject.AddComponent<Image>();
        itemBackground.color = new Color32(58, 42, 31, 255);
        Toggle toggle = item.gameObject.AddComponent<Toggle>();
        toggle.targetGraphic = itemBackground;
        TMP_Text itemLabel = CreateFilterText(item, "Item Label", font, 15f, TextAlignmentOptions.MidlineLeft);
        Anchors(itemLabel.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-6f, -2f));
        Image check = new GameObject("Item Checkmark", typeof(RectTransform)).AddComponent<Image>();
        check.transform.SetParent(item, false); check.color = new Color32(237, 137, 63, 255);
        Anchors(check.rectTransform, new Vector2(0f, 0.2f), new Vector2(0f, 0.8f), new Vector2(2f, 0f), new Vector2(6f, 0f));
        toggle.graphic = check;
        scroll.viewport = viewport; scroll.content = content;
        dropdown.template = template; dropdown.captionText = caption; dropdown.itemText = itemLabel;
        template.gameObject.SetActive(false);
        return dropdown;
    }

    static Button CreateFilterButton(Transform parent, string name, TMP_FontAsset font, out TMP_Text label)
    {
        RectTransform root = NewRect(parent, name);
        Image image = root.gameObject.AddComponent<Image>();
        image.color = new Color32(58, 42, 31, 255);
        Button button = root.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        label = CreateFilterText(root, "Label", font, 15f, TextAlignmentOptions.Center);
        label.enableAutoSizing = true;
        label.fontSizeMin = 10f;
        label.fontSizeMax = 15f;
        label.textWrappingMode = TextWrappingModes.Normal;
        label.overflowMode = TextOverflowModes.Overflow;
        Anchors(label.rectTransform, Vector2.zero, Vector2.one, new Vector2(4f, 2f), new Vector2(-4f, -2f));
        return button;
    }

    static void Anchors(RectTransform rect, Vector2 min, Vector2 max, Vector2 offsetMin, Vector2 offsetMax)
    {
        rect.anchorMin = min; rect.anchorMax = max; rect.offsetMin = offsetMin; rect.offsetMax = offsetMax;
    }

    static void Select(GameObject target)
    {
        if (EventSystem.current != null && target != null && target.activeInHierarchy)
            EventSystem.current.SetSelectedGameObject(target);
    }
    void OnDestroy()
    {
        DroneCameraFilterCtrl.UnregisterUiExclusion(Panel);
        TMPro_EventManager.TEXT_CHANGED_EVENT.Remove(OnTextChanged);
        TMPro_EventManager.TEXT_CHANGED_EVENT.Remove(OnShopMessageChanged);
#if UNITY_EDITOR
        UnityEditor.EditorApplication.delayCall -= ApplyQueuedShopMessageLayout;
#endif
    }
}

using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public class ShopIconCtrl : MonoBehaviour
{
    [SerializeField] Image m_IconImg;
    [SerializeField] Image m_FilterImg;
    [SerializeField] Image m_CenterBackImg;
    [SerializeField] BuildObjectData m_BOD;
    [SerializeField] TMPro.TextMeshProUGUI m_StockText;
    [SerializeField] TextImport.CasinoTextTableSO m_CasinoTextTable;
    [SerializeField, ReadOnly] bool m_OnSold;
    [SerializeField, ReadOnly] int m_SlotIndex = -1;
    string m_OriginalSoldOutText;

    [Header("在庫数変化フラッシュ演出")]
    [Tooltip("在庫数が変化した瞬間に残数テキストを一瞬光らせる時間（秒）")]
    [SerializeField] float m_StockFlashDuration = 0.35f;

    [Tooltip("フラッシュ時に膨らませる最大スケール")]
    [SerializeField] float m_StockFlashScale = 1.25f;

    // 旧Prefabの保存値を保持する。現在の演出では選択色を変えず、拡縮だけを使う。
    [SerializeField, HideInInspector] Color m_StockFlashColor = new Color(1f, 0.706f, 0.369f, 1f);

    Sequence m_StockFlashSeq;

    [Header("台帳行表示（行形式で使う場合のみ設定）")]
    [Tooltip("商品名テキスト")]
    [SerializeField] TMPro.TextMeshProUGUI m_NameText;

    [Tooltip("価格テキスト")]
    [SerializeField] TMPro.TextMeshProUGUI m_PriceText;

    [Tooltip("レアリティを示す帯 Image（色のみ差し替える）")]
    [SerializeField] Image m_RarityBar;

    [Tooltip("行の見た目制御。未設定なら見た目制御は行わない")]
    [SerializeField] RetroLedgerRow m_Row;

    [Header("保存済み商品行表示")]
    [SerializeField] TextMeshProUGUI m_RarityStarsText;
    [SerializeField] OasRoundedGraphic m_RarityBadge;
    [SerializeField] Image m_SelectionBar;
    [SerializeField] Image m_RowBackground;
    [SerializeField] OasRoundedGraphic m_OasRowBackground;
    [SerializeField, Tooltip("一覧LayoutGroupが使う保存済み行高。実行時には生成しない")]
    LayoutElement m_SavedRowLayout;
    [SerializeField, Tooltip("Authoringで保存済み表示へ変換済みか")]
    bool m_UseSavedPresentation;

    [Header("商品行の状態色（Inspector値を使用）")]
    [SerializeField] Color m_SelectionBarColor = new Color32(237, 137, 63, 255);
    [SerializeField] Color m_NormalRowColor = new Color32(48, 37, 30, 255);
    [SerializeField] Color m_SelectedRowColor = new Color32(241, 214, 167, 255);
    [SerializeField] Color m_NormalNameColor = new Color32(243, 230, 206, 255);
    [SerializeField] Color m_NormalPriceColor = new Color32(243, 230, 206, 255);
    [SerializeField] Color m_NormalStockColor = new Color32(192, 175, 150, 255);
    [SerializeField] Color m_SelectedTextColor = new Color32(36, 27, 22, 255);
    [SerializeField] Color m_RarityBadgeBaseColor = new Color32(241, 214, 167, 255);
    [SerializeField, Range(0f, 1f)] float m_RarityBadgeColorBlend = 0.28f;

    public int SlotIndex => m_SlotIndex;
    public bool OnSold => m_OnSold;

    internal void BindRuntimeInteraction()
    {
        EventTrigger[] triggers = GetComponents<EventTrigger>();
        for (int i = 0; i < triggers.Length; i++)
            triggers[i].enabled = i == 0;
    }

    public void ApplyInventoryHudFont(TMP_FontAsset font)
    {
        if (font == null) return;
        if (m_NameText != null) m_NameText.font = font;
        if (m_PriceText != null) m_PriceText.font = font;
        if (m_StockText != null) m_StockText.font = font;
        if (m_RarityStarsText != null) m_RarityStarsText.font = font;
    }

    internal void ApplyInventoryHudTheme(OasHudThemeRuntime theme, TMP_FontAsset fallbackFont)
    {
        m_SelectionBarColor = OasHudTheme.Action;
        m_NormalRowColor = OasHudTheme.Card;
        m_SelectedRowColor = OasHudTheme.Selected;
        m_NormalNameColor = m_NormalPriceColor = OasHudTheme.Body;
        m_NormalStockColor = OasHudTheme.Muted;
        m_SelectedTextColor = OasHudTheme.SelectedText;
        m_RarityBadgeBaseColor = OasHudTheme.Selected;
        SpaceCasino.UI.OasPixelFrameGraphic.Attach(m_OasRowBackground != null ? m_OasRowBackground : m_RowBackground);
        ApplyInventoryHudFont(theme != null && theme.BodyFont != null ? theme.BodyFont : fallbackFont);
        if (theme == null) return;
        theme.ApplyBody(m_NameText);
        theme.ApplyHeading(m_PriceText);
        theme.ApplyBody(m_StockText);
        theme.ApplyBody(m_RarityStarsText);
        ApplyReadableStatusText(m_PriceText, 30f, 24f);
        ApplyReadableStatusText(m_StockText, 24f, 18f);
        if (m_Row != null)
        {
            m_Row.BindSavedOasPresentation();
        }
        else
        {
            if (TryGetComponent(out Button button)) button.targetGraphic = m_OasRowBackground;
        }
    }

    static void ApplyReadableStatusText(TMP_Text text, float maximum, float minimum)
    {
        if (text == null) return;
        text.fontSize = maximum;
        text.enableAutoSizing = true;
        text.fontSizeMin = minimum;
        text.fontSizeMax = maximum;
    }

    /// <summary>実行時と停止中の見本で、価格と在庫の文字を収める同じ領域を使う。</summary>
    public static void ApplyReadableRowGeometry(RectTransform root)
    {
        if (root == null) return;
        root.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, Mathf.Max(112f, root.rect.height));
        if (root.TryGetComponent(out LayoutElement layout)) layout.preferredHeight = Mathf.Max(112f, layout.preferredHeight);
        SetStatus("PriceText", 40f, -4f, 30f, 24f);
        SetStatus("StockText", 52f, -52f, 24f, 18f);
        if (root.Find("SoldOutMark") is RectTransform soldOut && root.Find("NameText") is RectTransform name)
        {
            // 売切表示は商品名の下に置き、右側の価格・在庫とは別の列に収める。
            soldOut.anchorMin = soldOut.anchorMax = soldOut.pivot = Vector2.up;
            soldOut.anchoredPosition = new Vector2(name.anchoredPosition.x, -44f);
            soldOut.sizeDelta = new Vector2(Mathf.Max(96f, name.rect.width), 22f);
            if (soldOut.TryGetComponent(out TMP_Text mark)) ApplyReadableStatusText(mark, 20f, 16f);
        }
        void SetStatus(string name, float height, float top, float maximum, float minimum)
        {
            if (root.Find(name) is not RectTransform rect) return;
            rect.sizeDelta = new Vector2(Mathf.Max(144f, rect.sizeDelta.x), height);
            rect.anchoredPosition = new Vector2(rect.anchoredPosition.x, top);
            if (rect.TryGetComponent(out TMP_Text text))
            {
                ApplyReadableStatusText(text, maximum, minimum);
                text.overflowMode = TextOverflowModes.Ellipsis;
            }
        }
    }

    public void SelectIcon()
    {
        if (m_BOD == null)
            return;

        CameraManager.Instance.UICanvasCtrl.GetTargetBOD(this);
        CameraManager.Instance.UICanvasCtrl.SelectShopItem();
    }

    public void SelectIconFromPointer(BaseEventData _)
    {
        SelectIcon();
    }

    public void SetSlotIndex(int index)
    {
        m_SlotIndex = index;
    }

    /// <summary>現地店の在庫欄は無制限/依頼による解禁を表示する。</summary>
    public void SetLocalShopAvailability(string text)
    {
        if (m_StockText != null) m_StockText.text = text;
        var mark = transform.Find("SoldOutMark");
        if (mark != null && mark.TryGetComponent<TMP_Text>(out var label))
        { m_OriginalSoldOutText ??= label.text; label.text = text; }
    }

    public void SetBOD(BuildObjectData bod)
    {
        var mark = transform.Find("SoldOutMark");
        if (m_OriginalSoldOutText != null && mark != null && mark.TryGetComponent<TMP_Text>(out var label))
            label.text = m_OriginalSoldOutText;
        m_BOD = bod;
        SetIconImage();
        ApplyRowContents();
    }

    /// <summary>台帳行の商品名・価格・レアリティ帯を現在の BOD から更新する。</summary>
    void ApplyRowContents()
    {
        bool hasData = m_BOD != null;

        if (m_NameText != null)
        {
            var lang = CameraManager.Instance.UICanvasCtrl.CurrentLanguage;
            m_NameText.text = hasData && m_BOD.BuildObjNameText != null
                ? m_BOD.BuildObjNameText.GetText(lang)
                : string.Empty;
        }

        if (m_PriceText != null)
            m_PriceText.text = hasData ? m_BOD.Price.ToString() : string.Empty;

        if (m_RarityBar != null)
        {
            m_RarityBar.enabled = hasData && !m_UseSavedPresentation;
            if (hasData && !m_UseSavedPresentation)
            {
                Color c = CameraManager.Instance.UICanvasCtrl.GetShopIconCenterColor(m_BOD.Rarity);
                m_RarityBar.color = new Color(c.r, c.g, c.b, m_RarityBar.color.a);
            }
        }

        if (m_RarityStarsText != null)
        {
            m_RarityStarsText.gameObject.SetActive(hasData);
            m_RarityStarsText.text = hasData ? BuildInventoryHudModel.Stars(m_BOD.Rarity) : string.Empty;
        }
        if (m_RarityBadge != null)
        {
            m_RarityBadge.gameObject.SetActive(hasData);
            if (hasData)
            {
                Color rarity = CameraManager.Instance.UICanvasCtrl.GetShopIconCenterColor(m_BOD.Rarity);
                m_RarityBadge.color = Color.Lerp(m_RarityBadgeBaseColor, rarity, m_RarityBadgeColorBlend);
            }
        }

        // 空スロットは非活性、売切は売切表現（売切の反映は FilterIconImage / ResetSoldState 側で行う）
        if (m_Row != null)
            m_Row.SetState(hasData, hasData && m_OnSold);
    }

    /// <summary>この行が選択中かどうかを見た目に反映する。</summary>
    public void SetRowSelected(bool selected)
    {
        if (m_Row != null)
            m_Row.SetSelected(selected);

        if (m_SelectionBar != null)
        {
            Color selection = m_SelectionBarColor;
            selection.a = selected ? m_SelectionBarColor.a : 0f;
            m_SelectionBar.color = selection;
        }
        if (m_Row == null && (m_OasRowBackground != null || m_RowBackground != null))
        {
            Graphic background = m_OasRowBackground != null ? m_OasRowBackground : m_RowBackground;
            background.color = selected
                ? m_SelectedRowColor
                : m_NormalRowColor;
        }
        if (m_Row == null && m_NameText != null)
            m_NameText.color = selected
                ? m_SelectedTextColor
                : m_NormalNameColor;
        if (m_Row == null && m_PriceText != null)
            m_PriceText.color = selected ? m_SelectedTextColor : m_NormalPriceColor;
        if (m_Row == null && m_StockText != null)
            m_StockText.color = selected ? m_SelectedTextColor : m_NormalStockColor;
        if (m_RarityBadge != null && m_RarityStarsText != null)
            m_RarityStarsText.color = OasHudTheme.SelectedText;
    }

    internal void ApplySavedRowHeight(float height)
    {
        if (m_SavedRowLayout == null || height <= 0f) return;
        m_SavedRowLayout.minHeight = height;
        m_SavedRowLayout.preferredHeight = height;
        m_SavedRowLayout.flexibleHeight = 0f;
    }

    /// <summary>保存する星表示と選択帯をEditorで一度だけ構築する。</summary>
#if UNITY_EDITOR
    public int EditorReferenceScore =>
        CountReference(m_IconImg) + CountReference(m_FilterImg) + CountReference(m_CenterBackImg) +
        CountReference(m_StockText) + CountReference(m_CasinoTextTable) + CountReference(m_NameText) +
        CountReference(m_PriceText) + CountReference(m_RarityBar) + CountReference(m_Row) +
        CountReference(m_RarityStarsText) + CountReference(m_RarityBadge) + CountReference(m_SelectionBar) +
        CountReference(m_RowBackground) + CountReference(m_OasRowBackground) + CountReference(m_SavedRowLayout);

    static int CountReference(Object value) => value != null ? 1 : 0;

    public void EditorMergeMissingReferencesFrom(ShopIconCtrl source)
    {
        if (source == null || source == this) return;
        if (m_IconImg == null) m_IconImg = source.m_IconImg;
        if (m_FilterImg == null) m_FilterImg = source.m_FilterImg;
        if (m_CenterBackImg == null) m_CenterBackImg = source.m_CenterBackImg;
        if (m_StockText == null) m_StockText = source.m_StockText;
        if (m_CasinoTextTable == null) m_CasinoTextTable = source.m_CasinoTextTable;
        if (m_NameText == null) m_NameText = source.m_NameText;
        if (m_PriceText == null) m_PriceText = source.m_PriceText;
        if (m_RarityBar == null) m_RarityBar = source.m_RarityBar;
        if (m_Row == null) m_Row = source.m_Row;
        if (m_RarityStarsText == null) m_RarityStarsText = source.m_RarityStarsText;
        if (m_RarityBadge == null) m_RarityBadge = source.m_RarityBadge;
        if (m_SelectionBar == null) m_SelectionBar = source.m_SelectionBar;
        if (m_RowBackground == null) m_RowBackground = source.m_RowBackground;
        if (m_OasRowBackground == null) m_OasRowBackground = source.m_OasRowBackground;
        if (m_SavedRowLayout == null) m_SavedRowLayout = source.m_SavedRowLayout;
        if (!m_UseSavedPresentation) m_UseSavedPresentation = source.m_UseSavedPresentation;
    }

    public void EditorResolveSavedReferences()
    {
        if (m_IconImg == null) m_IconImg = FindChildComponent<Image>("Icon");
        if (m_FilterImg == null) m_FilterImg = FindChildComponent<Image>("CenterFilter");
        if (m_CenterBackImg == null) m_CenterBackImg = FindChildComponent<Image>("Center");
        if (m_NameText == null) m_NameText = FindChildComponent<TextMeshProUGUI>("NameText");
        if (m_PriceText == null) m_PriceText = FindChildComponent<TextMeshProUGUI>("PriceText");
        if (m_StockText == null) m_StockText = FindChildComponent<TextMeshProUGUI>("StockText");
        if (m_RarityBar == null) m_RarityBar = FindChildComponent<Image>("RarityBar");
        if (m_RarityStarsText == null) m_RarityStarsText = FindChildComponent<TextMeshProUGUI>("RarityStars");
        if (m_RarityBadge == null) m_RarityBadge = FindChildComponent<OasRoundedGraphic>("RarityBadge");
        if (m_SelectionBar == null) m_SelectionBar = FindChildComponent<Image>("SelectionBar");
        if (m_Row == null) TryGetComponent(out m_Row);
        if (m_RowBackground == null) TryGetComponent(out m_RowBackground);
        if (m_OasRowBackground == null) TryGetComponent(out m_OasRowBackground);
        if (m_SavedRowLayout == null) TryGetComponent(out m_SavedRowLayout);
    }

    public bool EditorHasRequiredRowReferences(out string missing)
    {
        var names = new System.Collections.Generic.List<string>();
        if (m_IconImg == null) names.Add(nameof(m_IconImg));
        if (m_FilterImg == null) names.Add(nameof(m_FilterImg));
        if (m_CenterBackImg == null) names.Add(nameof(m_CenterBackImg));
        if (m_CasinoTextTable == null) names.Add(nameof(m_CasinoTextTable));
        if (m_NameText == null) names.Add(nameof(m_NameText));
        if (m_PriceText == null) names.Add(nameof(m_PriceText));
        if (m_StockText == null) names.Add(nameof(m_StockText));
        if (m_RarityBar == null) names.Add(nameof(m_RarityBar));
        if (m_Row == null) names.Add(nameof(m_Row));
        missing = string.Join(", ", names);
        return names.Count == 0;
    }

    T FindChildComponent<T>(string objectName) where T : Component
    {
        T[] candidates = GetComponentsInChildren<T>(true);
        for (int i = 0; i < candidates.Length; i++)
            if (candidates[i] != null && candidates[i].name == objectName) return candidates[i];
        return null;
    }

    public void EditorPrepareAsTemplate()
    {
        EditorResolveSavedReferences();
        m_BOD = null;
        m_SlotIndex = -1;
        m_OnSold = false;
        if (m_IconImg != null)
        {
            m_IconImg.sprite = null;
            Color iconColor = m_IconImg.color;
            iconColor.a = 0f;
            m_IconImg.color = iconColor;
            m_IconImg.raycastTarget = false;
        }
        if (m_FilterImg != null) m_FilterImg.gameObject.SetActive(false);
        if (m_NameText != null) m_NameText.text = string.Empty;
        if (m_PriceText != null) m_PriceText.text = string.Empty;
        if (m_StockText != null) m_StockText.text = string.Empty;
        if (m_RarityStarsText != null) m_RarityStarsText.text = string.Empty;
    }

    public void EditorBuildSavedPresentation()
    {
        if (Application.isPlaying)
            throw new System.InvalidOperationException("Play中はショップ商品行を構築できません。");
        EnsureInventoryHudDecorations();
        if (m_SavedRowLayout == null && !TryGetComponent(out m_SavedRowLayout))
            m_SavedRowLayout = gameObject.AddComponent<LayoutElement>();
        m_SavedRowLayout.flexibleHeight = 0f;
        m_UseSavedPresentation = true;
        if (m_RarityBar != null) m_RarityBar.enabled = false;
        if (m_CenterBackImg != null)
        {
            m_CenterBackImg.enabled = false;
            m_CenterBackImg.raycastTarget = false;
        }
        ConfigureSavedStatusText(m_PriceText, false, 11f);
        ConfigureSavedStatusText(m_StockText, true, 9f);
        Transform soldOut = transform.Find("SoldOutMark");
        if (soldOut != null)
            foreach (TMP_Text label in soldOut.GetComponentsInChildren<TMP_Text>(true))
                ConfigureSavedStatusText(label, false, 9f);
        if (m_Row != null)
        {
            m_Row.EditorBuildSavedPresentation();
        }
        else
        {
            m_OasRowBackground = OasHudTheme.AddSurface(gameObject, m_NormalRowColor, 5f, 1f);
            if (m_RowBackground != null) m_RowBackground.enabled = false;
            if (TryGetComponent(out Button button)) button.targetGraphic = m_OasRowBackground;
        }
    }

    static void ConfigureSavedStatusText(TMP_Text text, bool allowTwoLines, float minimumSize)
    {
        if (text == null) return;
        text.alignment = TextAlignmentOptions.MidlineRight;
        text.enableAutoSizing = true;
        text.fontSizeMin = minimumSize;
        text.fontSizeMax = Mathf.Max(minimumSize, text.fontSize);
        text.textWrappingMode = allowTwoLines ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
        text.maxVisibleLines = allowTwoLines ? 2 : 1;
        text.overflowMode = TextOverflowModes.Ellipsis;
    }

    void EnsureInventoryHudDecorations()
    {
        // RetroLedgerRow配線済みの行は、背景・本文色・hover・売切を既存側だけで管理する。
        if (m_Row == null && m_RowBackground == null)
        {
            if (!TryGetComponent(out m_RowBackground))
                m_RowBackground = gameObject.AddComponent<Image>();
            m_RowBackground.color = new Color32(52, 39, 31, 245);
        }

        Transform stars = transform.Find("RarityStars");
        if (stars == null)
        {
            var starsGo = new GameObject("RarityStars", typeof(RectTransform));
            starsGo.transform.SetParent(transform, false);
            m_RarityStarsText = starsGo.AddComponent<TextMeshProUGUI>();
            m_RarityStarsText.fontSize = 11f;
            m_RarityStarsText.alignment = TextAlignmentOptions.MidlineLeft;
            m_RarityStarsText.raycastTarget = false;
            m_RarityStarsText.color = new Color32(237, 137, 63, 255);
            if (m_NameText != null) m_RarityStarsText.font = m_NameText.font;
        }
        else if (m_RarityStarsText == null)
        {
            stars.TryGetComponent(out m_RarityStarsText);
        }

        Transform badge = transform.Find("RarityBadge");
        if (badge == null)
        {
            var badgeObject = new GameObject("RarityBadge", typeof(RectTransform), typeof(CanvasRenderer));
            badgeObject.transform.SetParent(transform, false);
            badgeObject.transform.SetAsFirstSibling();
            m_RarityBadge = OasHudTheme.AddSurface(badgeObject, OasHudTheme.Selected, 3f);
            m_RarityBadge.raycastTarget = false;
        }
        else if (m_RarityBadge == null)
        {
            badge.TryGetComponent(out m_RarityBadge);
        }

        Transform selection = transform.Find("SelectionBar");
        if (selection == null)
        {
            var selectionGo = new GameObject("SelectionBar", typeof(RectTransform));
            selectionGo.transform.SetParent(transform, false);
            selectionGo.transform.SetAsFirstSibling();
            m_SelectionBar = selectionGo.AddComponent<Image>();
            m_SelectionBar.raycastTarget = false;
            m_SelectionBar.color = new Color32(237, 137, 63, 0);
        }
        else if (m_SelectionBar == null)
        {
            selection.TryGetComponent(out m_SelectionBar);
        }
    }
#endif

    public void SetStock(int remaining, int max, bool animate = false)
    {
        if (m_StockText == null)
            return;

        if (max <= 0)
        {
            m_StockText.text = string.Empty;
            return;
        }

        var lang = CameraManager.Instance.UICanvasCtrl.CurrentLanguage;
        string format = m_CasinoTextTable?.ShopStockInfoFormat != null
            ? m_CasinoTextTable.ShopStockInfoFormat.GetText(lang)
            : "残り {0} / {1}";
        m_StockText.text = string.Format(string.IsNullOrEmpty(format) ? "残り {0} / {1}" : format, remaining, max);

        if (animate)
            FlashStock();
    }

    /// <summary>在庫数が変化した瞬間に残数テキストを拡縮する。色は現在の行状態に任せる。</summary>
    void FlashStock()
    {
        if (m_StockText == null)
            return;

        RectTransform rt = m_StockText.rectTransform;

        // 進行中の演出を止め、基準状態へ戻してから開始（多重発火でも破綻させない）。
        if (m_StockFlashSeq != null && m_StockFlashSeq.IsActive())
            m_StockFlashSeq.Kill();
        rt.localScale = Vector3.one;

        float up = Mathf.Max(0.01f, m_StockFlashDuration * 0.3f);
        float down = Mathf.Max(0.01f, m_StockFlashDuration * 0.7f);

        m_StockFlashSeq = DOTween.Sequence();
        m_StockFlashSeq.Append(rt.DOScale(m_StockFlashScale, up));
        m_StockFlashSeq.Append(rt.DOScale(1f, down));
        m_StockFlashSeq.SetLink(gameObject);
        m_StockFlashSeq.OnKill(() => m_StockFlashSeq = null);
    }

    public void ResetSoldState()
    {
        m_OnSold = false;
        if (m_FilterImg != null)
            m_FilterImg.gameObject.SetActive(false);
        if (m_Row != null)
            m_Row.SetState(m_BOD != null, false);
    }

    public void FilterIconImage()
    {
        if (m_FilterImg != null)
            m_FilterImg.gameObject.SetActive(!m_UseSavedPresentation);
        //m_IconImg.raycastTarget = false;
        m_OnSold = true;
        if (m_Row != null)
            m_Row.SetState(m_BOD != null, true);
    }

    public void SetIconImage()
    {
        if (m_IconImg == null)
            return;

        if (m_BOD == null)
        {
            m_IconImg.sprite = null;
            m_IconImg.color = new Color(m_IconImg.color.r, m_IconImg.color.g, m_IconImg.color.b, 0f);
            m_IconImg.raycastTarget = false;
            return;
        }

        Color c = CameraManager.Instance.UICanvasCtrl.GetShopIconCenterColor(m_BOD.Rarity);
        if (m_CenterBackImg != null)
            m_CenterBackImg.color = new Color(c.r, c.g, c.b, m_CenterBackImg.color.a);
        m_IconImg.sprite = m_BOD.BuildObjIcon;
        m_IconImg.color = new Color(m_IconImg.color.r, m_IconImg.color.g, m_IconImg.color.b, 1);
        m_IconImg.raycastTarget = m_IconImg.sprite != null;
    }

    public void GetImageComponent()
    {
        if (!this.TryGetComponent<Image>(out m_IconImg))
        {
            Debug.Log("Imageコンポーネント がありません");
        }
    }

    public BuildObjectData ReturnBOD() => m_BOD;
}

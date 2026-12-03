using TextImport;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>Editorで作成した建築一覧行Templateを実行時に複製して使う。</summary>
[DisallowMultipleComponent]
public sealed class BuildInventoryHudRowView : MonoBehaviour, ISelectHandler
{
    static readonly Color Orange = OasHudTheme.Action;

    [Header("保存済み行参照")]
    [SerializeField] Graphic m_Background;
    [SerializeField] Image m_Icon;
    [SerializeField] Image m_SelectionBar;
    [SerializeField] Image m_RarityBadge;
    [SerializeField] TMP_Text m_ItemNameText;
    [SerializeField] TMP_Text m_Stars;
    [SerializeField] TMP_Text m_Count;
    [SerializeField] TMP_Text m_Reason;
    [SerializeField] LayoutElement m_Layout;
    [SerializeField] Button m_Button;

    [Header("選択状態（通常色は保存済みGraphic/TMPから取得）")]
    [SerializeField, Tooltip("選択行の背景色。状態色としてのみ実行時に適用する")]
    Color m_SelectedBackgroundColor = new Color32(255, 216, 168, 255);
    [SerializeField, Tooltip("選択行の名称・個数文字色")]
    Color m_SelectedTextColor = new Color32(55, 35, 27, 255);
    [SerializeField, Tooltip("選択行のレア度文字色")]
    Color m_SelectedStarsColor = new Color32(112, 77, 29, 255);
    [SerializeField, Tooltip("選択行の利用不可理由文字色")]
    Color m_SelectedReasonColor = new Color32(132, 62, 43, 255);
    [SerializeField, Range(0f, 1f), Tooltip("通常行のレア度バッジ不透明度")]
    float m_NormalRarityAlpha = 0.3f;
    [SerializeField, Range(0f, 1f), Tooltip("選択行のレア度バッジ不透明度")]
    float m_SelectedRarityAlpha = 0.44f;

    BuildInventoryHudView m_Owner;
    int m_DisplayIndex;
    bool m_NormalColorsCaptured;
    Color m_NormalBackgroundColor;
    Color m_NormalNameColor;
    Color m_NormalCountColor;
    Color m_NormalStarsColor;
    Color m_NormalReasonColor;

    public Button Button => m_Button;
    public RectTransform Rect => transform as RectTransform;
    public int DisplayIndex => m_DisplayIndex;

    public void BindOwner(BuildInventoryHudView owner, int initialIndex)
    {
        m_Owner = owner;
        m_DisplayIndex = initialIndex;
        CaptureNormalColors();
        if (m_Button != null)
        {
            m_Button.onClick.RemoveListener(OnClicked);
            m_Button.onClick.AddListener(OnClicked);
        }
    }

    void OnClicked()
    {
        m_Owner?.OnRowClicked(m_DisplayIndex);
    }

    internal void Bind(BuildInventoryHudEntry entry, int displayIndex, bool selected,
        OasHudThemeRuntime theme, TMP_FontAsset font, LocalizationLanguage language)
    {
        if (entry?.Data == null) return;
        m_DisplayIndex = displayIndex;
        BuildObjectData data = entry.Data;
        m_Icon.sprite = data.BuildObjIcon;
        m_Icon.enabled = data.BuildObjIcon != null;
        m_ItemNameText.text = data.BuildObjNameText != null ? data.BuildObjNameText.GetText(language) : data.name;
        m_Stars.text = BuildInventoryHudModel.Stars(data.Rarity);
        m_Count.text = $"×{entry.UnplacedCount}";
        m_Reason.text = BuildInventoryHudCopy.Reason(language, entry.UnavailableReason);
        if (font != null)
        {
            m_ItemNameText.font = font;
            m_Stars.font = font;
            m_Count.font = font;
            m_Reason.font = font;
        }
        if (theme != null)
        {
            theme.ApplyBody(m_ItemNameText);
            theme.ApplyBody(m_Stars);
            theme.ApplyHeading(m_Count);
            theme.ApplyBody(m_Reason);
        }
        Color rarityColor = CameraManager.Instance?.UICanvasCtrl != null
            ? CameraManager.Instance.UICanvasCtrl.GetShopIconCenterColor(data.Rarity)
            : Orange;
        m_RarityBadge.color = new Color(rarityColor.r, rarityColor.g, rarityColor.b,
            selected ? m_SelectedRarityAlpha : m_NormalRarityAlpha);
        m_Button.interactable = true;
        SetSelected(selected);
    }

    public void SetSelected(bool selected)
    {
        CaptureNormalColors();
        if (m_Background != null)
        {
            m_Background.color = selected ? OasHudTheme.Selected : OasHudTheme.Card;
            SpaceCasino.UI.OasPixelFrameGraphic.Attach(m_Background);
        }
        if (m_SelectionBar != null) { m_SelectionBar.enabled = selected; m_SelectionBar.color = OasHudTheme.Action; }
        if (m_ItemNameText != null) m_ItemNameText.color = selected ? OasHudTheme.SelectedText : OasHudTheme.Body;
        if (m_Count != null) m_Count.color = selected ? OasHudTheme.SelectedText : OasHudTheme.Body;
        if (m_Stars != null) m_Stars.color = selected ? m_SelectedStarsColor : m_NormalStarsColor;
        if (m_Reason != null) m_Reason.color = selected ? m_SelectedReasonColor : m_NormalReasonColor;
        if (m_RarityBadge != null)
        {
            Color rarity = m_RarityBadge.color;
            rarity.a = selected ? m_SelectedRarityAlpha : m_NormalRarityAlpha;
            m_RarityBadge.color = rarity;
        }
    }

    public void SetRowHeight(float height)
    {
        if (height <= 0f) return;
        if (Rect != null) Rect.sizeDelta = new Vector2(0f, height);
        if (m_Layout != null)
        {
            m_Layout.preferredHeight = height;
            m_Layout.minHeight = height;
        }
    }

    void CaptureNormalColors()
    {
        if (m_NormalColorsCaptured) return;
        m_NormalColorsCaptured = true;
        if (m_Background != null) m_NormalBackgroundColor = m_Background.color;
        if (m_ItemNameText != null) m_NormalNameColor = m_ItemNameText.color;
        if (m_Count != null) m_NormalCountColor = m_Count.color;
        if (m_Stars != null) m_NormalStarsColor = m_Stars.color;
        if (m_Reason != null) m_NormalReasonColor = m_Reason.color;
    }

    public void OnSelect(BaseEventData eventData)
    {
        m_Owner?.OnRowFocused(this);
    }

    public void EditorBuildSavedHierarchy(BuildInventoryHudView owner, int initialIndex)
    {
        m_Owner = owner;
        m_DisplayIndex = initialIndex;
        Rect.sizeDelta = new Vector2(0f, 94f);
        m_Layout = gameObject.AddComponent<LayoutElement>();
        m_Layout.preferredHeight = 94f;
        m_Layout.minHeight = 94f;
        m_Background = OasHudTheme.AddSurface(gameObject, OasHudTheme.Card, 6f);
        m_Button = gameObject.AddComponent<Button>();
        m_Button.targetGraphic = m_Background;
        m_Button.transition = Selectable.Transition.None;

        m_SelectionBar = CreateImage(transform, "SelectionBar", Orange);
        SetAnchors(m_SelectionBar.rectTransform, Vector2.zero, new Vector2(0f, 1f), Vector2.zero, new Vector2(6f, 0f));
        m_Icon = CreateImage(transform, "Icon", Color.white);
        SetAnchors(m_Icon.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(14f, 10f), new Vector2(76f, -10f));
        m_Icon.preserveAspect = true;
        m_ItemNameText = CreateText(transform, "Name", 17f, TextAlignmentOptions.TopLeft, OasHudTheme.Body);
        m_ItemNameText.textWrappingMode = TextWrappingModes.Normal;
        SetAnchors(m_ItemNameText.rectTransform, new Vector2(0f, 0.42f), Vector2.one, new Vector2(88f, 0f), new Vector2(-120f, -6f));
        m_Stars = CreateText(transform, "Stars", 11f, TextAlignmentOptions.MidlineLeft, Orange);
        SetAnchors(m_Stars.rectTransform, Vector2.zero, Vector2.zero, new Vector2(94f, 7f), new Vector2(158f, 34f));
        m_Count = CreateText(transform, "Count", 16f, TextAlignmentOptions.MidlineRight, OasHudTheme.Body);
        SetAnchors(m_Count.rectTransform, new Vector2(0.7f, 0.42f), Vector2.one, Vector2.zero, new Vector2(-12f, -2f));
        m_Reason = CreateText(transform, "Reason", 13f, TextAlignmentOptions.MidlineRight, Orange);
        SetAnchors(m_Reason.rectTransform, new Vector2(0.52f, 0f), new Vector2(1f, 0.45f), Vector2.zero, new Vector2(-12f, 4f));
        m_RarityBadge = CreateImage(transform, "RarityBadge", Orange);
        SetAnchors(m_RarityBadge.rectTransform, Vector2.zero, Vector2.zero, new Vector2(88f, 7f), new Vector2(158f, 32f));
        m_RarityBadge.transform.SetSiblingIndex(m_Stars.transform.GetSiblingIndex());
        m_NormalColorsCaptured = false;
        CaptureNormalColors();
    }

    static Image CreateImage(Transform parent, string name, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        Image image = go.AddComponent<Image>();
        image.color = color;
        return image;
    }

    static TMP_Text CreateText(Transform parent, string name, float size, TextAlignmentOptions alignment, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        TextMeshProUGUI text = go.AddComponent<TextMeshProUGUI>();
        text.fontSize = size;
        text.alignment = alignment;
        text.color = color;
        text.raycastTarget = false;
        text.overflowMode = TextOverflowModes.Ellipsis;
        return text;
    }

    static void SetAnchors(RectTransform rect, Vector2 min, Vector2 max, Vector2 offsetMin, Vector2 offsetMax)
    {
        rect.anchorMin = min;
        rect.anchorMax = max;
        rect.offsetMin = offsetMin;
        rect.offsetMax = offsetMax;
    }
}

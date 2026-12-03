using UnityEngine;
using UnityEngine.EventSystems;
using TMPro;
using UnityEngine.UI;
using SpaceCasino.UI.Distortion;

/// <summary>左HUDのクリックと決定入力を開閉入口へ渡す。</summary>
public sealed class SideHudTab : MonoBehaviour, IPointerExitHandler, IPointerClickHandler, ISubmitHandler
{
    public UIcanvasCtrl Owner;
    public bool Mining;
    public bool Multiplayer;
    public Button Button;
    [Header("保存済みモックB参照")]
    [SerializeField] TMP_Text m_Title;
    [SerializeField] TMP_Text m_Subtitle;
    [SerializeField] Image m_StatusDot;
    [SerializeField] RectTransform m_ServiceGlyphRoot;
    OasHudThemeRuntime m_Theme;

    internal void ApplyMockBPresentation(OasHudThemeRuntime theme, string title, string subtitle,
        Vector2 anchoredPosition, Vector2 size)
    {
        if (Button == null) return;
        m_Theme = theme;
        RectTransform rect = Button.transform as RectTransform;
        DroneCameraFilterCtrl.RegisterUiExclusion(rect, 6f);
        if (m_Title != null)
        {
            m_Title.gameObject.SetActive(true);
            m_Title.text = title;
            theme?.ApplyBody(m_Title);
        }

        theme?.ApplyBody(m_Subtitle);
        if (m_Subtitle != null)
        {
            m_Subtitle.gameObject.SetActive(true);
            m_Subtitle.text = subtitle ?? string.Empty;
        }
    }

    public void SetMockBSubtitle(string value)
    {
        if (m_Subtitle != null) m_Subtitle.text = value ?? string.Empty;
    }

    internal void SetMockBContent(OasHudThemeRuntime theme, string title, string subtitle)
    {
        m_Theme = theme;
        if (m_Title != null)
        {
            theme?.ApplyBody(m_Title);
            m_Title.text = title ?? string.Empty;
        }
        if (m_Subtitle != null)
        {
            theme?.ApplyBody(m_Subtitle);
            m_Subtitle.text = subtitle ?? string.Empty;
        }
    }

    internal void SetFilterExclusionEnabled(bool enabled)
    {
        RectTransform rect = Button != null ? Button.transform as RectTransform : null;
        if (enabled) DroneCameraFilterCtrl.RegisterUiExclusion(rect, 6f);
        else DroneCameraFilterCtrl.UnregisterUiExclusion(rect);
    }

    public void SetAvailable(bool available)
    {
        if (Button != null) Button.interactable = available;
        if (m_Title != null)
        {
            m_Theme?.ApplyBody(m_Title);
        }
        if (m_Subtitle != null)
        {
            m_Theme?.ApplyBody(m_Subtitle);
        }
    }

    public void OnPointerExit(PointerEventData eventData) => Owner?.CancelSideHudHover();
    public void OnPointerClick(PointerEventData eventData)
    {
        if (eventData.button != PointerEventData.InputButton.Left) return;
        if (Multiplayer) Owner?.OpenMultiplayerHudDialog();
        else Owner?.OpenSideHudTab(Mining);
    }
    public void OnSubmit(BaseEventData eventData)
    {
        if (Multiplayer) Owner?.OpenMultiplayerHudDialog();
    }
    void OnDisable() => Owner?.CancelSideHudHover();

#if UNITY_EDITOR
    public void EditorEnsureSavedPresentation(
        UIcanvasCtrl owner, Vector2 anchoredPosition, Vector2 size, string title, string subtitle)
    {
        if (Application.isPlaying)
            throw new System.InvalidOperationException("Play中はサービスカードを再構築できません。");
        Owner = owner;
        if (Button == null && !TryGetComponent(out Button)) return;
        RectTransform rect = Button.transform as RectTransform;
        rect.anchorMin = rect.anchorMax = Vector2.zero;
        rect.pivot = Vector2.zero;
        rect.anchoredPosition = anchoredPosition;
        rect.sizeDelta = size;
        rect.localRotation = Quaternion.identity;
        rect.localScale = Vector3.one;
        OasRoundedGraphic surface = OasHudTheme.AddSurface(Button.gameObject, OasHudTheme.Card, 6f, 1f);
        Button.targetGraphic = surface;
        Button.transition = Selectable.Transition.ColorTint;
        if (m_Title == null)
        {
            var titleObject = new GameObject("OasServiceTitle", typeof(RectTransform));
            titleObject.transform.SetParent(Button.transform, false);
            m_Title = titleObject.AddComponent<TextMeshProUGUI>();
            m_Title.raycastTarget = false;
            m_Title.fontSize = 17f;
            m_Title.color = OasHudTheme.Body;
            m_Title.alignment = TextAlignmentOptions.TopLeft;
            m_Title.textWrappingMode = TextWrappingModes.NoWrap;
            m_Title.overflowMode = TextOverflowModes.Ellipsis;
            SetAnchors(m_Title.rectTransform, Vector2.zero, Vector2.one,
                new Vector2(38f, 30f), new Vector2(-28f, -8f));
        }
        m_Title.gameObject.SetActive(true);
        m_Title.rectTransform.localRotation = Quaternion.identity;
        m_Title.rectTransform.localScale = Vector3.one;
        m_Title.alignment = TextAlignmentOptions.TopLeft;
        m_Title.textWrappingMode = TextWrappingModes.NoWrap;
        m_Title.overflowMode = TextOverflowModes.Ellipsis;
        m_Title.text = title ?? string.Empty;
        SetAnchors(m_Title.rectTransform, Vector2.zero, Vector2.one,
            new Vector2(38f, 30f), new Vector2(-28f, -8f));
        if (m_Subtitle == null)
        {
            var subtitleObject = new GameObject("OasServiceStatus", typeof(RectTransform));
            subtitleObject.transform.SetParent(Button.transform, false);
            m_Subtitle = subtitleObject.AddComponent<TextMeshProUGUI>();
            m_Subtitle.raycastTarget = false;
            m_Subtitle.fontSize = 13f;
            m_Subtitle.color = OasHudTheme.Muted;
            m_Subtitle.alignment = TextAlignmentOptions.BottomLeft;
            m_Subtitle.textWrappingMode = TextWrappingModes.NoWrap;
            m_Subtitle.overflowMode = TextOverflowModes.Ellipsis;
            SetAnchors(m_Subtitle.rectTransform, Vector2.zero, Vector2.one,
                new Vector2(38f, 7f), new Vector2(-28f, -33f));
        }
        m_Subtitle.gameObject.SetActive(true);
        m_Subtitle.rectTransform.localRotation = Quaternion.identity;
        m_Subtitle.rectTransform.localScale = Vector3.one;
        m_Subtitle.alignment = TextAlignmentOptions.BottomLeft;
        m_Subtitle.textWrappingMode = TextWrappingModes.NoWrap;
        m_Subtitle.overflowMode = TextOverflowModes.Ellipsis;
        m_Subtitle.text = subtitle ?? string.Empty;
        SetAnchors(m_Subtitle.rectTransform, Vector2.zero, Vector2.one,
            new Vector2(38f, 7f), new Vector2(-28f, -33f));
        if (m_StatusDot == null)
        {
            var dotObject = new GameObject("OasServiceStatusDot", typeof(RectTransform));
            dotObject.transform.SetParent(Button.transform, false);
            m_StatusDot = dotObject.AddComponent<Image>();
            m_StatusDot.raycastTarget = false;
            m_StatusDot.color = OasHudTheme.Positive;
            SetAnchors(m_StatusDot.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
                new Vector2(-24f, -6f), new Vector2(-12f, 6f));
        }
        m_StatusDot.gameObject.SetActive(true);
        m_StatusDot.color = OasHudTheme.Positive;

        string glyphName = Multiplayer ? "OasMultiplayerGlyph" : Mining ? "OasHouseGlyph" : "OasShopBagGlyph";
        if (Button.transform.Find(glyphName) == null)
        {
            if (Multiplayer) OasHudTheme.AddMultiplayerGlyph(Button.transform, OasHudTheme.Action);
            else if (Mining) OasHudTheme.AddHouseGlyph(Button.transform, OasHudTheme.Action, OasHudTheme.Card);
            else OasHudTheme.AddShopBagGlyph(Button.transform, OasHudTheme.Action);
        }
        m_ServiceGlyphRoot = Button.transform.Find(glyphName) as RectTransform;
        if (m_ServiceGlyphRoot != null)
        {
            m_ServiceGlyphRoot.anchorMin = m_ServiceGlyphRoot.anchorMax = new Vector2(0f, 0.5f);
            m_ServiceGlyphRoot.pivot = new Vector2(0.5f, 0.5f);
            m_ServiceGlyphRoot.anchoredPosition = new Vector2(20f, 0f);
            m_ServiceGlyphRoot.sizeDelta = new Vector2(32f, 32f);
        }

        foreach (TMP_Text text in Button.GetComponentsInChildren<TMP_Text>(true))
        {
            if (text == null || text == m_Title || text == m_Subtitle) continue;
            if (text.TryGetComponent(out MultilingualText legacyText))
            {
                Owner?.MultilingualTextList.Remove(legacyText);
                legacyText.enabled = false;
            }
            text.gameObject.SetActive(false);
        }
        foreach (Graphic graphic in Button.GetComponentsInChildren<Graphic>(true))
        {
            if (graphic == null || graphic == surface || graphic == m_Title ||
                graphic == m_Subtitle || graphic == m_StatusDot ||
                (m_ServiceGlyphRoot != null && graphic.transform.IsChildOf(m_ServiceGlyphRoot)))
                continue;
            graphic.enabled = false;
        }
        foreach (UiDistortionTarget target in Button.GetComponentsInChildren<UiDistortionTarget>(true))
            target.enabled = false;
        foreach (RetroGrimeFlicker flicker in Button.GetComponentsInChildren<RetroGrimeFlicker>(true))
            flicker.enabled = false;
    }
#endif

    static void SetAnchors(RectTransform rect, Vector2 min, Vector2 max, Vector2 offsetMin, Vector2 offsetMax)
    {
        rect.anchorMin = min;
        rect.anchorMax = max;
        rect.offsetMin = offsetMin;
        rect.offsetMax = offsetMax;
    }
}

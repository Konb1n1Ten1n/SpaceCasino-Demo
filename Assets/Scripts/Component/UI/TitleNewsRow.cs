using System;
using SpaceCasino.Notice;
using TextImport;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// タイトル右下ニュースパネルの見出し1行。
///
/// <see cref="TitleNoticePanel"/> が雛形（非アクティブの1行）を複製して使うため、
/// このコンポーネントは自分の見た目と押下だけを受け持ち、記事の並びは持たない。
///
/// 反転表現は <see cref="RetroMenuRow"/> と同じクリーム反転にそろえてあるが、
/// あちらは行内の全テキストを一括で塗るため NEW バッジの色まで奪われる。
/// ここでは色を持つ対象を分けたいので、共用せず自前で持つ。
/// </summary>
public class TitleNewsRow : MonoBehaviour, ISelectHandler, IDeselectHandler, IPointerEnterHandler, IPointerExitHandler
{
    [SerializeField, Tooltip("行のボタン")]
    Button m_Button;

    [SerializeField, Tooltip("行の背景 Image")]
    Image m_Background;

    [SerializeField, Tooltip("配信日の TMP")]
    TMP_Text m_DateText;

    [SerializeField, Tooltip("見出しの TMP")]
    TMP_Text m_TitleText;

    [SerializeField, Tooltip("未読バッジ（NEW）の親。既読なら非表示にする")]
    GameObject m_NewBadge;

    [SerializeField, Tooltip("未読バッジの TMP")]
    TMP_Text m_NewBadgeText;

    [Header("通常時")]
    [SerializeField] Color m_NormalBgColor = new Color(0.12f, 0.085f, 0.04f, 0.55f);
    [SerializeField] Color m_NormalTextColor = new Color(1f, 0.706f, 0.369f);

    [Header("選択・ホバー時（クリーム反転）")]
    [SerializeField] Color m_ActiveBgColor = new Color(0.929f, 0.890f, 0.800f, 0.96f);
    [SerializeField] Color m_ActiveTextColor = new Color(0.227f, 0.169f, 0.110f);

    [Header("未読バッジ")]
    [SerializeField] Color m_NewBadgeNormalColor = new Color(0.906f, 0.408f, 0.122f);
    [SerializeField] Color m_NewBadgeActiveColor = new Color(0.549f, 0.196f, 0.035f);

    bool m_IsSelected;
    bool m_IsHovered;

    /// <summary>この行が表している記事。未設定なら null。</summary>
    public GameNewsEntry Entry { get; private set; }

    /// <summary>ゲームパッドのナビゲーション対象として渡すボタン。</summary>
    public Button Button => m_Button;

    Action<GameNewsEntry> m_OnClicked;

    void Awake()
    {
        if (m_Button != null)
            m_Button.onClick.AddListener(HandleClick);
    }

    void OnDestroy()
    {
        if (m_Button != null)
            m_Button.onClick.RemoveListener(HandleClick);
    }

    void OnDisable()
    {
        // 非表示のあいだにポインタが外れても OnPointerExit は来ないため、ここで落とす。
        // 残しておくと、次に出したときクリーム反転のまま並ぶ。
        m_IsSelected = false;
        m_IsHovered = false;
    }

    /// <summary>
    /// 記事を流し込む。フォントは言語に合わせて差し替える
    /// （DotGothic16 はキリル文字・ハングル・簡体字を持たないため）。
    /// </summary>
    public void Bind(
        GameNewsEntry entry,
        LocalizationLanguage language,
        FontSettingsSO fontSettings,
        Action<GameNewsEntry> onClicked)
    {
        Entry = entry;
        m_OnClicked = onClicked;

        if (entry == null)
        {
            gameObject.SetActive(false);
            return;
        }

        TMP_FontAsset font = fontSettings != null ? fontSettings.GetFont(language) : null;

        SetText(m_DateText, entry.Date, font);
        SetText(m_TitleText, entry.GetTitle(language), font);
        SetText(m_NewBadgeText, GameNewsUiText.NewBadge, font);

        RefreshReadState();
        Apply();
    }

    /// <summary>既読バッジだけを現在の状態に合わせ直す。</summary>
    public void RefreshReadState()
    {
        if (m_NewBadge == null) return;

        bool unread = Entry != null && !GameNewsReadState.IsRead(Entry.Id);
        m_NewBadge.SetActive(unread);
    }

    public void OnSelect(BaseEventData eventData) { m_IsSelected = true; Apply(); }
    public void OnDeselect(BaseEventData eventData) { m_IsSelected = false; Apply(); }
    public void OnPointerEnter(PointerEventData eventData) { m_IsHovered = true; Apply(); }
    public void OnPointerExit(PointerEventData eventData) { m_IsHovered = false; Apply(); }

    void HandleClick()
    {
        if (Entry == null) return;

        m_OnClicked?.Invoke(Entry);
    }

    void Apply()
    {
        bool active = m_IsSelected || m_IsHovered;

        if (m_Background != null)
            m_Background.color = active ? m_ActiveBgColor : m_NormalBgColor;

        Color textColor = active ? m_ActiveTextColor : m_NormalTextColor;
        if (m_DateText != null) m_DateText.color = textColor;
        if (m_TitleText != null) m_TitleText.color = textColor;

        if (m_NewBadgeText != null)
            m_NewBadgeText.color = active ? m_NewBadgeActiveColor : m_NewBadgeNormalColor;
    }

    static void SetText(TMP_Text target, string value, TMP_FontAsset font)
    {
        if (target == null) return;

        target.text = value ?? string.Empty;
        if (font != null) target.font = font;
    }
}

using Cysharp.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// レトロUI台帳行（ショップ商品行）の選択/ホバー反転表現。
/// Button の Transition は None にし、行の見た目は本コンポーネントが一元管理する。
/// 選択状態は EventSystem のイベントではなく ShopIconCtrl から明示的に設定される。
/// </summary>
public class RetroLedgerRow : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, ISelectHandler, IDeselectHandler
{
    [Tooltip("行の背景 Image")]
    [SerializeField] Image m_Background;

    [Tooltip("選択中のみ表示する ▸ マーカー")]
    [SerializeField] GameObject m_Marker;

    [Tooltip("行内の全テキスト（商品名・価格・残数など）")]
    [SerializeField] TMP_Text[] m_Texts;

    [Tooltip("売切時に表示する取り消し線・SOLD OUT 表記などのルート（任意）")]
    [SerializeField] GameObject m_SoldOutMark;

    [Header("通常時")]
    [SerializeField] Color m_NormalBgColor = new Color(0.12f, 0.085f, 0.04f, 0.55f);
    [SerializeField] Color m_NormalTextColor = new Color(1f, 0.706f, 0.369f);

    [Header("選択・ホバー時（クリーム反転）")]
    [SerializeField] Color m_ActiveBgColor = new Color(0.847f, 0.788f, 0.659f, 0.98f);
    [SerializeField] Color m_ActiveTextColor = new Color(0.071f, 0.047f, 0.024f);

    [Header("売切・空スロット時")]
    [SerializeField] Color m_DisabledBgColor = new Color(0.09f, 0.06f, 0.03f, 0.35f);
    [SerializeField] Color m_DisabledTextColor = new Color(0.788f, 0.561f, 0.333f, 0.45f);

    bool m_IsSelected;
    bool m_IsHovered;
    bool m_IsEnabled = true;
    bool m_IsSoldOut;
    [SerializeField, Tooltip("PrefabまたはSceneに保存した商品行の角丸背景")]
    OasRoundedGraphic m_OasBackground;
    [SerializeField, HideInInspector] bool m_SavedPaletteInitialized;

    internal void BindSavedOasPresentation()
    {
        if (TryGetComponent(out Button button)) button.targetGraphic = m_OasBackground;
        ApplyGameUiStyle();
    }

    /// <summary>商品・スタッフの選択が変わっても共通配色を保つ。</summary>
    public void ApplyGameUiStyle()
    {
        if (TryGetComponent(out Button button)) button.transition = Selectable.Transition.None;
        m_NormalBgColor = OasHudTheme.Card;
        m_NormalTextColor = OasHudTheme.Body;
        m_ActiveBgColor = OasHudTheme.Selected;
        m_ActiveTextColor = OasHudTheme.SelectedText;
        m_DisabledBgColor = OasHudTheme.Detail;
        m_DisabledTextColor = OasHudTheme.Muted;
        if (m_OasBackground != null)
        {
            m_OasBackground.Radius = 2f;
            m_OasBackground.BorderWidth = 0f;
        }
        Apply();
    }

#if UNITY_EDITOR
    public void EditorBuildSavedPresentation()
    {
        if (Application.isPlaying)
            throw new System.InvalidOperationException("Play中はショップ商品行を構築できません。");
        if (!m_SavedPaletteInitialized)
        {
            m_NormalBgColor = OasHudTheme.Card;
            m_NormalTextColor = OasHudTheme.Body;
            m_ActiveBgColor = OasHudTheme.Selected;
            m_ActiveTextColor = OasHudTheme.SelectedText;
            m_DisabledBgColor = new Color32(27, 21, 17, 190);
            m_DisabledTextColor = new Color32(192, 175, 150, 130);
            m_SavedPaletteInitialized = true;
        }
        if (m_Background == null) TryGetComponent(out m_Background);
        if (m_Texts == null || m_Texts.Length == 0)
            m_Texts = GetComponentsInChildren<TMP_Text>(true);
        m_OasBackground = OasHudTheme.AddSurface(gameObject, m_NormalBgColor, 5f, 1f);
        if (m_Background != null) m_Background.enabled = false;
        Transform flame = transform.Find("Flame");
        if (flame != null && flame.TryGetComponent(out Graphic flameGraphic)) flameGraphic.enabled = false;
        if (TryGetComponent(out Button button)) button.targetGraphic = m_OasBackground;
        ApplyGameUiStyle();
    }
#endif

    void OnEnable()
    {
        m_IsHovered = false;
        ApplyGameUiStyle();
        // ApplyShopStateToUI の反映がこの後に走る場合に備え、1フレーム後にも反映する
        ApplyDeferredAsync().Forget();
    }

    async UniTaskVoid ApplyDeferredAsync()
    {
        Apply();
        await UniTask.Yield(this.GetCancellationTokenOnDestroy());
        if (this != null && isActiveAndEnabled)
            Apply();
    }

    /// <summary>この行が選択中かどうかを設定する（ShopIconCtrl から呼ばれる）。</summary>
    public void SetSelected(bool selected)
    {
        m_IsSelected = selected;
        Apply();
    }

    /// <summary>行の有効・売切状態を設定する（ShopIconCtrl から呼ばれる）。</summary>
    public void SetState(bool enabled, bool soldOut)
    {
        m_IsEnabled = enabled;
        m_IsSoldOut = soldOut;
        Apply();
    }

    public void OnPointerEnter(PointerEventData eventData) { m_IsHovered = true; Apply(); }
    public void OnPointerExit(PointerEventData eventData) { m_IsHovered = false; Apply(); }
    public void OnSelect(BaseEventData eventData) { m_IsHovered = true; Apply(); }
    public void OnDeselect(BaseEventData eventData) { m_IsHovered = false; Apply(); }

    void Apply()
    {
        bool usable = m_IsEnabled && !m_IsSoldOut;
        bool active = usable && (m_IsSelected || m_IsHovered);

        Color bg = !usable ? m_DisabledBgColor : (active ? m_ActiveBgColor : m_NormalBgColor);
        Color text = !usable ? m_DisabledTextColor : (active ? m_ActiveTextColor : m_NormalTextColor);

        if (m_OasBackground != null) m_OasBackground.color = bg;
        else if (m_Background != null) m_Background.color = bg;

        if (m_Texts != null)
        {
            foreach (TMP_Text t in m_Texts)
            {
                if (t != null)
                    t.color = t.name == "RarityStars" && transform.Find("RarityBadge") != null
                        ? OasHudTheme.SelectedText : text;
            }
        }

        if (m_Marker != null)
            m_Marker.SetActive(active);

        if (m_SoldOutMark != null)
            m_SoldOutMark.SetActive(m_IsSoldOut);
    }
}

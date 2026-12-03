using Cysharp.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// レトロUIメニュー行の選択/ホバー反転表現（クリーム反転＋▸マーカー）。
/// Button の Transition は None にし、行の見た目は本コンポーネントが一元管理する。
/// </summary>
public class RetroMenuRow : MonoBehaviour, ISelectHandler, IDeselectHandler, IPointerEnterHandler, IPointerExitHandler
{
    [Tooltip("行の Button（interactable の参照元）")]
    [SerializeField] Selectable m_Selectable;

    [Tooltip("行の背景 Image")]
    [SerializeField] Image m_Background;

    [Tooltip("選択中のみ表示する ▸ マーカー")]
    [SerializeField] GameObject m_Marker;

    [Tooltip("行内の全テキスト（連番・日本語ラベル・英字サブラベル）")]
    [SerializeField] TMP_Text[] m_Texts;

    [Header("通常時")]
    [SerializeField] Color m_NormalBgColor = new Color(0.12f, 0.085f, 0.04f, 0.88f);
    [SerializeField] Color m_NormalTextColor = new Color(1f, 0.706f, 0.369f);

    [Header("選択・ホバー時（クリーム反転）")]
    [SerializeField] Color m_ActiveBgColor = new Color(0.929f, 0.890f, 0.800f, 0.96f);
    [SerializeField] Color m_ActiveTextColor = new Color(0.227f, 0.169f, 0.110f);

    [Header("非活性時")]
    [SerializeField] Color m_DisabledBgColor = new Color(0.09f, 0.06f, 0.03f, 0.45f);
    [SerializeField] Color m_DisabledTextColor = new Color(0.788f, 0.561f, 0.333f, 0.5f);

    bool m_IsSelected;
    bool m_IsHovered;

    /// <summary>保存済みの旧配色を、実行時と停止中の両方で新しい配色へ揃える。</summary>
    public void ApplyGameUiStyle()
    {
        m_NormalBgColor = OasHudTheme.Card;
        m_NormalTextColor = OasHudTheme.Body;
        m_ActiveBgColor = OasHudTheme.Selected;
        m_ActiveTextColor = OasHudTheme.SelectedText;
        m_DisabledBgColor = OasHudTheme.Detail;
        m_DisabledTextColor = OasHudTheme.Muted;
        Apply();
    }

    void OnEnable()
    {
        m_IsSelected = EventSystem.current != null &&
            EventSystem.current.currentSelectedGameObject == gameObject;
        m_IsHovered = false;

        // ShowGameMenu 側の interactable 設定はホーム表示より後に走るため、
        // 1フレーム遅らせてもう一度反映する
        ApplyDeferredAsync().Forget();
    }

    async UniTaskVoid ApplyDeferredAsync()
    {
        Apply();
        await UniTask.Yield(this.GetCancellationTokenOnDestroy());
        if (this != null && isActiveAndEnabled)
            Apply();
    }

    public void OnSelect(BaseEventData eventData) { m_IsSelected = true; Apply(); }
    public void OnDeselect(BaseEventData eventData) { m_IsSelected = false; Apply(); }
    public void OnPointerEnter(PointerEventData eventData) { m_IsHovered = true; Apply(); }
    public void OnPointerExit(PointerEventData eventData) { m_IsHovered = false; Apply(); }

    void Apply()
    {
        bool interactable = m_Selectable == null || m_Selectable.interactable;
        bool active = interactable && (m_IsSelected || m_IsHovered);

        Color bg = !interactable ? m_DisabledBgColor : (active ? m_ActiveBgColor : m_NormalBgColor);
        Color text = !interactable ? m_DisabledTextColor : (active ? m_ActiveTextColor : m_NormalTextColor);

        if (m_Background != null)
            m_Background.color = bg;

        if (m_Texts != null)
        {
            foreach (TMP_Text t in m_Texts)
            {
                if (t != null)
                    t.color = text;
            }
        }

        if (m_Marker != null)
            m_Marker.SetActive(active);
    }
}

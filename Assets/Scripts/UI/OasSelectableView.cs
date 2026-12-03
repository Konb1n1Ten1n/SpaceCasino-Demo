using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace SpaceCasino.UI
{
    /// <summary>操作可能・選択中・使用不可を、文字と面の反転で示す。</summary>
    [DisallowMultipleComponent]
    public sealed class OasSelectableView : MonoBehaviour, ISelectHandler, IDeselectHandler,
        IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler, ISubmitHandler
    {
        Selectable m_Control;
        Graphic m_Surface;
        TMP_Text[] m_Labels;
        Image[] m_Icons;
        bool m_Hover;
        bool m_Selected;
        bool m_ExternalFocus;
        bool m_Bare;
        bool m_Primary;
        bool m_PageSelected;
        bool m_LastInteractable;
        bool m_Pressed;
        Tween m_PressTween;
        public bool IsPrimary => m_Primary;

        public void Configure(Selectable control, Graphic surface, bool bare = false, bool primary = false)
        {
            m_Control = control;
            m_Surface = surface;
            // 入力欄とDropdownでは、展開した一覧の項目まで一緒に反転させない。
            m_Labels = control is TMP_InputField input ? new[] { input.textComponent, input.placeholder as TMP_Text } :
                control is TMP_Dropdown dropdown ? new[] { dropdown.captionText,
                    transform.Find("Arrow") is Transform arrow && arrow.TryGetComponent(out TMP_Text arrowText) ? arrowText : null }
                    : GetComponentsInChildren<TMP_Text>(true);
            m_Icons = GetComponentsInChildren<Image>(true);
            m_Bare = bare;
            m_Primary = primary;
            // ColorTintから引き継いだ減光と色Tweenを解除して、面の色をこのViewへ一本化する。
            if (surface != null) surface.CrossFadeColor(Color.white, 0f, true, true);
            OasPixelFrameGraphic.Attach(surface, !bare);
            Refresh();
        }

        public void Refresh()
        {
            bool enabled = m_PageSelected || m_Control == null || m_Control.IsInteractable();
            m_LastInteractable = enabled;
            bool focus = enabled && (m_PageSelected || m_Hover || m_Selected || m_ExternalFocus);
            var palette = OasHudTheme.For(transform);
            if (m_Surface != null)
                m_Surface.color = !enabled ? palette.Detail : m_Pressed ? palette.Pressed : m_PageSelected ? palette.Body : focus ? palette.Selected :
                    m_Primary && OasHudTheme.IsCabinet(transform) ? palette.Action : m_Bare ? Color.clear : palette.Card;
            if (m_Labels == null) return;
            foreach (TMP_Text label in m_Labels)
                if (label != null) label.color = !enabled ? palette.Muted :
                    focus || m_Pressed || m_Primary && OasHudTheme.IsCabinet(transform) ? palette.SelectedText :
                    m_Control is TMP_InputField input && label == input.placeholder ? palette.Muted : palette.Body;
            if (m_Icons != null)
                foreach (Image icon in m_Icons)
                    if (icon != null && (icon.name == "OasIcon" ||
                        m_Control is TMP_Dropdown && icon.name == "Arrow" && icon.transform.parent == transform)) icon.color = !enabled ? palette.Muted :
                        focus || m_Pressed || m_Primary && OasHudTheme.IsCabinet(transform) ? palette.SelectedText : palette.Body;
        }
        public void SetExternalFocus(bool selected)
        {
            if (m_ExternalFocus == selected) return;
            m_ExternalFocus = selected;
            Refresh();
        }

        /// <summary>選択済みタブはクリック不能でも現在のページとして反転表示する。</summary>
        public void SetPageSelected(bool selected)
        {
            m_PageSelected = selected;
            Refresh();
        }

        // 操作可否の変更を描画時に反映し、非表示画面のUpdateは増やさない。
        void BeforeRender()
        {
            bool available = m_PageSelected || m_Control == null || m_Control.IsInteractable();
            if (available != m_LastInteractable) Refresh();
        }

        void OnEnable()
        {
            // TMPが複製する選択肢には実行時参照が引き継がれないため、そのToggleで結び直す。
            if (m_Control == null && TryGetComponent(out Toggle option)) Configure(option, option.targetGraphic);
            Canvas.willRenderCanvases += BeforeRender;
            m_Hover = false;
            m_Pressed = false;
            m_Selected = EventSystem.current != null && EventSystem.current.currentSelectedGameObject == gameObject;
            Refresh();
        }
        void OnDisable() { Canvas.willRenderCanvases -= BeforeRender; m_PressTween?.Kill(); m_Pressed = false; }
        public void OnSelect(BaseEventData data) { m_Selected = true; Refresh(); }
        public void OnDeselect(BaseEventData data) { m_Selected = false; Refresh(); }
        public void OnPointerEnter(PointerEventData data) { m_Hover = true; Refresh(); }
        public void OnPointerExit(PointerEventData data) { m_Hover = false; Refresh(); }
        public void OnPointerDown(PointerEventData data)
        {
            if (data.button != PointerEventData.InputButton.Left) return;
            m_Pressed = m_Control == null || m_Control.IsInteractable();
            Refresh();
        }
        public void OnPointerUp(PointerEventData data) { m_Pressed = false; Refresh(); }
        public void OnSubmit(BaseEventData data)
        {
            if (m_Control != null && !m_Control.IsInteractable()) return;
            m_PressTween?.Kill();
            m_Pressed = true;
            Refresh();
            m_PressTween = DOVirtual.DelayedCall(.1f, () => { m_Pressed = false; Refresh(); }, true).SetLink(gameObject);
        }
    }
}

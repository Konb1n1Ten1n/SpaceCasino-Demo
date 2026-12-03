using DG.Tweening;
using UnityEngine;

namespace SpaceCasino.UI
{
    /// <summary>カジノの表示領域を短くフェード・移動させ、非表示開始時に入力を止める。</summary>
    [DisallowMultipleComponent]
    public sealed class CasinoPanelMotion : MonoBehaviour
    {
        RectTransform m_Rect;
        CanvasGroup m_Group;
        Vector2 m_Rest;
        Sequence m_Transition;
        bool m_Initialized, m_TargetVisible, m_ChangingActive, m_Automatic;
        public bool TargetVisible => m_Initialized && m_TargetVisible;

        public static CasinoPanelMotion Attach(RectTransform rect, bool automatic = false)
        {
            if (!rect.TryGetComponent(out CasinoPanelMotion motion)) motion = rect.gameObject.AddComponent<CasinoPanelMotion>();
            motion.Initialize();
            motion.m_Automatic = automatic;
            return motion;
        }

        void Initialize()
        {
            if (m_Rect != null) return;
            TryGetComponent(out m_Rect);
            if (!TryGetComponent(out m_Group)) m_Group = gameObject.AddComponent<CanvasGroup>();
            m_Rest = m_Rect.anchoredPosition;
        }

        public void SetVisible(bool visible, bool instant = false)
        {
            Initialize();
            if (m_Initialized && m_TargetVisible == visible && !instant) return;
            if (!m_Initialized && !visible) instant = true;
            bool wasVisible = m_Initialized && m_TargetVisible;
            bool wasActive = gameObject.activeSelf;
            m_Initialized = true;
            m_TargetVisible = visible;
            m_Transition?.Kill(); m_Transition = null;
            m_Group.interactable = m_Group.blocksRaycasts = visible;
            if (instant || !Application.isPlaying)
            {
                m_Group.alpha = visible ? 1 : 0;
                m_Rect.anchoredPosition = m_Rest;
                SetActive(visible);
                return;
            }
            if (visible)
            {
                SetActive(true);
                if (!wasVisible && (!wasActive || m_Group.alpha >= .99f))
                {
                    m_Group.alpha = 0;
                    m_Rect.anchoredPosition = m_Rest + Vector2.down * 18;
                }
            }
            else if (!gameObject.activeSelf) return;
            m_Transition = DOTween.Sequence().SetUpdate(true).SetLink(gameObject, LinkBehaviour.KillOnDisable);
            m_Transition.Append(m_Group.DOFade(visible ? 1 : 0, visible ? .18f : .14f));
            m_Transition.Join(m_Rect.DOAnchorPos(visible ? m_Rest : m_Rest + Vector2.down * 12,
                visible ? .18f : .14f).SetEase(Ease.OutQuad));
            if (!visible) m_Transition.OnComplete(() => SetActive(false));
        }

        public void SetRestPosition(Vector2 position)
        {
            Initialize();
            if ((m_Rest - position).sqrMagnitude < .01f) return;
            m_Transition?.Kill(); m_Transition = null;
            m_Rest = position;
            m_Rect.anchoredPosition = position;
            if (m_Initialized)
            {
                m_Group.alpha = m_TargetVisible ? 1 : 0;
                SetActive(m_TargetVisible);
            }
        }

        void SetActive(bool active)
        {
            m_ChangingActive = true;
            gameObject.SetActive(active);
            m_ChangingActive = false;
        }

        void OnEnable()
        {
            if (m_Automatic && !m_ChangingActive) { m_Initialized = false; SetVisible(true); }
            else if (m_Initialized && !m_ChangingActive)
            {
                m_Group.alpha = m_TargetVisible ? 1 : 0;
                if (!m_TargetVisible) SetActive(false);
            }
        }
        void OnDisable()
        {
            m_Transition?.Kill(); m_Transition = null;
            if (m_Rect != null) m_Rect.anchoredPosition = m_Rest;
            // 親が畳まれた場合は、子の「開いていた」状態を保持する。
            if (!m_ChangingActive && !gameObject.activeSelf) m_Initialized = false;
        }
        void OnDestroy() { m_Transition?.Kill(); }
    }
}

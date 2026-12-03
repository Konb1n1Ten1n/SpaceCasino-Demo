using DG.Tweening;
using TMPro;
using UnityEngine;

namespace SpaceCasino.UI
{
    /// <summary>表示枠に収まらない文字だけを、一定速度で左へ流す。</summary>
    [DisallowMultipleComponent]
    public sealed class InventoryHudMarquee : MonoBehaviour
    {
        const float ScrollSpeed = 40f;
        const float LeadingPause = 1f;
        const float WidthTolerance = 0.5f;

        [SerializeField] TMP_Text m_Text;
        [SerializeField] RectTransform m_Viewport;
        Sequence m_Scroll;
        bool m_RefreshQueued;
        bool m_Refreshing;
        bool m_Visible = true;

        public bool IsOverflowing { get; private set; }
        public float FirstCycleDuration { get; private set; }

        void OnEnable() => RefreshLayout();

        void OnDisable()
        {
            Canvas.willRenderCanvases -= ApplyQueuedLayout;
            m_RefreshQueued = false;
            StopScroll();
        }

        void OnDestroy()
        {
            // PrefabのプレビューScene終了時はOnDisableが来ないこともある。
            Canvas.willRenderCanvases -= ApplyQueuedLayout;
            m_RefreshQueued = false;
            StopScroll();
        }

        void OnRectTransformDimensionsChange()
        {
            if (!m_Refreshing) RefreshLayout();
        }

        public void SetContent(string value)
        {
            if (m_Text == null) return;
            // 翻訳原本は変えず、この表示だけを一行にする。
            m_Text.text = (value ?? string.Empty).Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ');
            RefreshLayout();
        }

        public void RefreshLayout()
        {
            StopScroll();
            if (this == null || !isActiveAndEnabled || !m_Visible || m_RefreshQueued) return;
            m_RefreshQueued = true;
            // 親のLayoutGroupが寸法を確定した後に計測する。
            Canvas.willRenderCanvases += ApplyQueuedLayout;
        }

        void ApplyQueuedLayout()
        {
            Canvas.willRenderCanvases -= ApplyQueuedLayout;
            m_RefreshQueued = false;
            if (this == null || !isActiveAndEnabled || !m_Visible || m_Text == null || m_Viewport == null) return;
            m_Refreshing = true;
            try
            {
                StopScroll();
                m_Text.enableAutoSizing = false;
                m_Text.textWrappingMode = TextWrappingModes.NoWrap;
                m_Text.overflowMode = TextOverflowModes.Overflow;
                float visibleWidth = Mathf.Max(0f, m_Viewport.rect.width);
                float textWidth = string.IsNullOrEmpty(m_Text.text) ? 0f
                    : m_Text.GetPreferredValues(m_Text.text, Mathf.Infinity, Mathf.Infinity).x;
                IsOverflowing = visibleWidth > 0f && textWidth > visibleWidth + WidthTolerance;
                FirstCycleDuration = IsOverflowing
                    ? LeadingPause + (textWidth + visibleWidth) / ScrollSpeed
                    : 0f;
                RectTransform rect = m_Text.rectTransform;
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = new Vector2(0f, 1f);
                rect.pivot = new Vector2(0f, 0.5f);
                rect.anchoredPosition = Vector2.zero;
                rect.sizeDelta = new Vector2(IsOverflowing ? textWidth + 1f : visibleWidth, 0f);
                m_Text.horizontalAlignment = IsOverflowing
                    ? HorizontalAlignmentOptions.Left : HorizontalAlignmentOptions.Center;
                if (!Application.isPlaying || !IsOverflowing) return;

                float travelWidth = rect.rect.width;
                m_Scroll = DOTween.Sequence().SetUpdate(true).SetLink(gameObject);
                m_Scroll.AppendInterval(LeadingPause);
                m_Scroll.Append(rect.DOAnchorPosX(-travelWidth, travelWidth / ScrollSpeed).SetEase(Ease.Linear));
                // 完全に隠れた位置で折り返すため、画面内では文字が飛ばない。
                m_Scroll.AppendCallback(() => rect.anchoredPosition = new Vector2(visibleWidth, 0f));
                m_Scroll.Append(rect.DOAnchorPosX(0f, visibleWidth / ScrollSpeed)
                    .From(new Vector2(visibleWidth, 0f), false).SetEase(Ease.Linear));
                m_Scroll.SetLoops(-1, LoopType.Restart);
            }
            finally
            {
                m_Refreshing = false;
            }
        }

        void StopScroll()
        {
            m_Scroll?.Kill(false);
            m_Scroll = null;
            if (m_Text != null) m_Text.rectTransform.anchoredPosition = Vector2.zero;
        }

        public void SetVisible(bool visible)
        {
            m_Visible = visible;
            RefreshLayout();
        }

#if UNITY_EDITOR
        public void EditorConfigure(TMP_Text text, RectTransform viewport)
        {
            m_Text = text;
            m_Viewport = viewport;
            RefreshLayout();
        }
#endif
    }
}

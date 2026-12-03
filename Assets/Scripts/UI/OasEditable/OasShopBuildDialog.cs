using System;
using DG.Tweening;
using TextImport;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace SpaceCasino.UI.OasEditable
{
    public enum OasCataloguePage
    {
        Shop,
        Build,
    }

    public enum OasHudPreviewMode
    {
        Hud,
        Shop,
        Build,
        Confirm,
    }

    /// <summary>Shop/Buildの共通外枠と横スライドだけを担当する表示コンポーネント。</summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class OasShopBuildDialog : MonoBehaviour
    {
        [Header("固定外枠")]
        [SerializeField, Tooltip("固定外枠。Inspectorで角丸・色・余白を編集する")]
        RectTransform m_Outer;

        [SerializeField, Tooltip("ページだけを切り抜くViewport")]
        RectTransform m_PageViewport;

        [SerializeField, Tooltip("Shop/Buildページを横並びに保持するStrip")]
        RectTransform m_PageStrip;

        [SerializeField] RectTransform m_ShopPage;
        [SerializeField] RectTransform m_BuildPage;
        [SerializeField] CanvasGroup m_ShopPageGroup;
        [SerializeField] CanvasGroup m_BuildPageGroup;
        [SerializeField] Button m_ShopTab;
        [SerializeField] Button m_BuildTab;
        [SerializeField] Button m_CloseButton;
        [SerializeField] TMP_Text m_ShopTabLabel;
        [SerializeField] TMP_Text m_BuildTabLabel;
        [SerializeField, Tooltip("選択中タブ面の色")]
        Color m_SelectedTabColor = new Color32(241, 214, 167, 255);
        [SerializeField, Tooltip("非選択タブ面の色")]
        Color m_IdleTabColor = new Color32(48, 37, 30, 255);
        [SerializeField, Tooltip("選択中タブ文字色")]
        Color m_SelectedTabTextColor = new Color32(36, 27, 22, 255);
        [SerializeField, Tooltip("非選択タブ文字色")]
        Color m_IdleTabTextColor = new Color32(243, 230, 206, 255);

        [Header("遷移")]
        [SerializeField, Min(0f), Tooltip("ページ横スライド秒数")]
        float m_SlideDuration = 0.22f;

        [SerializeField, Tooltip("ページ横スライドのEase")]
        Ease m_SlideEase = Ease.OutCubic;

        [Header("Edit Modeプレビュー")]
        [SerializeField, Tooltip("Play前にHierarchyで確認する表示。Play初期状態には使わない")]
        OasHudPreviewMode m_PreviewMode;

        Tween m_PageTween;
        bool m_RuntimeBound;
        bool m_ConfirmationActive;
        bool m_BuildAllowed = true;
        OasCataloguePage m_RequestedPage;
        Vector2 m_LastViewportSize = new Vector2(-1f, -1f);
#if UNITY_EDITOR
        bool m_EditorPreviewQueued;
        public event Action EditorPreviewChanged;
#endif

        public event Action<OasCataloguePage> PageRequested;
        public event Action CloseRequested;

        public RectTransform Outer => m_Outer;
        public RectTransform ShopPageHost => m_ShopPage;
        public RectTransform BuildPageHost => m_BuildPage;
        public bool IsTransitioning => m_PageTween != null && m_PageTween.IsActive() && m_PageTween.IsPlaying();
        public OasCataloguePage RequestedPage => m_RequestedPage;
        public OasHudPreviewMode PreviewMode => m_PreviewMode;

        void OnEnable()
        {
            if (!Application.isPlaying) QueueEditorPreview();
        }

        void OnDisable()
        {
            m_PageTween?.Kill();
            m_PageTween = null;
#if UNITY_EDITOR
            UnityEditor.EditorApplication.delayCall -= ApplyQueuedEditorPreview;
            m_EditorPreviewQueued = false;
#endif
        }

        void OnValidate()
        {
            if (!Application.isPlaying) QueueEditorPreview();
        }

        void QueueEditorPreview()
        {
#if UNITY_EDITOR
            if (Application.isPlaying || m_EditorPreviewQueued) return;
            m_EditorPreviewQueued = true;
            UnityEditor.EditorApplication.delayCall += ApplyQueuedEditorPreview;
#endif
        }

#if UNITY_EDITOR
        void ApplyQueuedEditorPreview()
        {
            UnityEditor.EditorApplication.delayCall -= ApplyQueuedEditorPreview;
            m_EditorPreviewQueued = false;
            // Hudプレビューで外枠自身が非表示でも、Inspectorから次のページを開ける。
            if (this == null || Application.isPlaying || !enabled) return;
            Canvas.ForceUpdateCanvases();
            ApplyEditorPreview();
            Canvas.ForceUpdateCanvases();
        }
#endif

        public void BindRuntime()
        {
            if (m_RuntimeBound) return;
            m_RuntimeBound = true;
            if (m_ShopTab != null) m_ShopTab.onClick.AddListener(RequestShop);
            if (m_BuildTab != null) m_BuildTab.onClick.AddListener(RequestBuild);
            if (m_CloseButton != null) m_CloseButton.onClick.AddListener(RequestClose);
            SetConfirmationActive(false);
            SnapToPage(m_RequestedPage);
            SetVisible(false);
        }

        public void SetVisible(bool visible)
        {
            if (m_Outer != null) m_Outer.gameObject.SetActive(visible);
        }

        internal void ApplyLanguage(OasHudThemeRuntime theme, TMP_FontAsset fallbackFont,
            LocalizationLanguage language)
        {
            if (m_ShopTabLabel != null)
            {
                m_ShopTabLabel.text = BuildInventoryHudCopy.ShopTab(language);
                if (theme != null) theme.ApplyBody(m_ShopTabLabel);
                else if (fallbackFont != null) m_ShopTabLabel.font = fallbackFont;
            }
            if (m_BuildTabLabel != null)
            {
                m_BuildTabLabel.text = BuildInventoryHudCopy.BuildTab(language);
                if (theme != null) theme.ApplyBody(m_BuildTabLabel);
                else if (fallbackFont != null) m_BuildTabLabel.font = fallbackFont;
            }
        }

        public void RequestPage(OasCataloguePage page, bool animate = true)
        {
            if (page == OasCataloguePage.Build && !m_BuildAllowed) return;
            m_RequestedPage = page;
            ApplyTabVisuals();
            if (!Application.isPlaying || !animate || m_PageStrip == null || m_PageViewport == null)
            {
                SnapToPage(page);
                return;
            }

            m_PageTween?.Kill();
            SetPageInteraction(false, false);
            if (!m_ConfirmationActive)
            {
                if (m_ShopTab != null) m_ShopTab.interactable = true;
                if (m_BuildTab != null) m_BuildTab.interactable = m_BuildAllowed;
            }
            float width = Mathf.Max(0f, m_PageViewport.rect.width);
            float targetX = page == OasCataloguePage.Shop ? 0f : -width;
            m_PageTween = m_PageStrip.DOAnchorPosX(targetX, m_SlideDuration)
                .SetEase(m_SlideEase)
                .SetUpdate(true)
                .SetLink(gameObject)
                .OnComplete(() =>
                {
                    m_PageTween = null;
                    ApplyRequestedPageState();
                });
        }

        public void SnapAfterResize()
        {
            Vector2 size = m_PageViewport != null ? m_PageViewport.rect.size : Vector2.zero;
            if ((size - m_LastViewportSize).sqrMagnitude <= 0.0001f) return;
            m_PageTween?.Kill();
            m_PageTween = null;
            SnapToPage(m_RequestedPage);
        }

        public void SetConfirmationActive(bool active)
        {
            m_ConfirmationActive = active;
            if (m_ShopTab != null) m_ShopTab.interactable = !active;
            if (m_BuildTab != null) m_BuildTab.interactable = !active && m_BuildAllowed;
            if (active) SetPageInteraction(false, false);
            else ApplyRequestedPageState();
        }

        public void SetBuildAllowed(bool allowed)
        {
            m_BuildAllowed = allowed;
            if (m_BuildTab != null) m_BuildTab.gameObject.SetActive(allowed);
            if (!allowed && m_RequestedPage == OasCataloguePage.Build)
            {
                // 残っているページとスライドもショップへ退避する。
                m_PageTween?.Kill();
                m_PageTween = null;
                SnapToPage(OasCataloguePage.Shop);
            }
            ApplyRequestedPageState();
        }

        /// <summary>旧Prefabに保存されたタブ色も、新しい共通配色へ揃える。</summary>
        public void ApplyGameUiStyle()
        {
            m_SelectedTabColor = OasHudTheme.Body;
            m_IdleTabColor = OasHudTheme.Card;
            m_SelectedTabTextColor = OasHudTheme.SelectedText;
            m_IdleTabTextColor = OasHudTheme.Body;
            SpaceCasino.UI.OasGameUiStyle.Apply(m_Outer);
            ApplyRequestedPageState();
        }

        public bool ContainsVisiblePageTarget(GameObject target)
        {
            if (target == null) return false;
            if (m_Outer != null &&
                (target.transform == m_Outer || target.transform.IsChildOf(m_Outer)))
            {
                return true;
            }
            RectTransform page = m_RequestedPage == OasCataloguePage.Shop ? m_ShopPage : m_BuildPage;
            return page != null && (target.transform == page || target.transform.IsChildOf(page));
        }

        public void SetPreviewMode(OasHudPreviewMode preview)
        {
            m_PreviewMode = preview;
            if (!Application.isPlaying) ApplyEditorPreview();
        }

        void RequestShop()
        {
            if (m_ConfirmationActive) return;
            PageRequested?.Invoke(OasCataloguePage.Shop);
        }

        void RequestBuild()
        {
            if (m_ConfirmationActive) return;
            PageRequested?.Invoke(OasCataloguePage.Build);
        }

        void RequestClose()
        {
            CloseRequested?.Invoke();
        }

        void SnapToPage(OasCataloguePage page)
        {
            m_RequestedPage = page;
            if (m_PageStrip != null && m_PageViewport != null)
            {
                float width = Mathf.Max(0f, m_PageViewport.rect.width);
                m_LastViewportSize = m_PageViewport.rect.size;
                Vector2 position = m_PageStrip.anchoredPosition;
                position.x = page == OasCataloguePage.Shop ? 0f : -width;
                m_PageStrip.anchoredPosition = position;
                if (m_ShopPage != null)
                {
                    m_ShopPage.anchorMin = m_ShopPage.anchorMax = Vector2.zero;
                    m_ShopPage.pivot = Vector2.zero;
                    m_ShopPage.anchoredPosition = Vector2.zero;
                    m_ShopPage.sizeDelta = m_PageViewport.rect.size;
                }
                if (m_BuildPage != null)
                {
                    m_BuildPage.anchorMin = m_BuildPage.anchorMax = Vector2.zero;
                    m_BuildPage.pivot = Vector2.zero;
                    m_BuildPage.anchoredPosition = new Vector2(width, 0f);
                    m_BuildPage.sizeDelta = m_PageViewport.rect.size;
                }
                m_PageStrip.sizeDelta = new Vector2(width * 2f, m_PageViewport.rect.height);
            }
            ApplyRequestedPageState();
        }

        void ApplyRequestedPageState()
        {
            if (m_ConfirmationActive)
            {
                SetPageInteraction(false, false);
                return;
            }
            bool shop = m_RequestedPage == OasCataloguePage.Shop;
            SetPageInteraction(shop, !shop && m_BuildAllowed);
            if (m_ShopTab != null) m_ShopTab.interactable = !shop;
            if (m_BuildTab != null) m_BuildTab.interactable = shop && m_BuildAllowed;
            ApplyTabVisuals();
        }

        void ApplyTabVisuals()
        {
            bool shopSelected = m_RequestedPage == OasCataloguePage.Shop;
            SetTabVisual(m_ShopTab, m_ShopTabLabel, shopSelected);
            SetTabVisual(m_BuildTab, m_BuildTabLabel, !shopSelected);
        }

        void SetTabVisual(Button button, TMP_Text label, bool selected)
        {
            // クリック不能な現在のタブも、共通の選択状態として描画する。
            if (button != null && button.TryGetComponent(out SpaceCasino.UI.OasSelectableView view))
            {
                view.SetPageSelected(selected);
                return;
            }
            if (button != null && button.targetGraphic != null)
                button.targetGraphic.color = selected ? m_SelectedTabColor : m_IdleTabColor;
            if (label != null)
                label.color = selected ? m_SelectedTabTextColor : m_IdleTabTextColor;
        }

        void SetPageInteraction(bool shop, bool build)
        {
            SetGroup(m_ShopPageGroup, shop);
            SetGroup(m_BuildPageGroup, build);
        }

        static void SetGroup(CanvasGroup group, bool active)
        {
            if (group == null) return;
            group.interactable = active;
            group.blocksRaycasts = active;
        }

        void ApplyEditorPreview()
        {
            if (Application.isPlaying) return;
            bool dialogueVisible = m_PreviewMode != OasHudPreviewMode.Hud;
            if (m_Outer != null) m_Outer.gameObject.SetActive(dialogueVisible);
            OasCataloguePage page = m_PreviewMode == OasHudPreviewMode.Shop
                ? OasCataloguePage.Shop
                : OasCataloguePage.Build;
            SnapToPage(page);
            SetConfirmationActive(m_PreviewMode == OasHudPreviewMode.Confirm);
#if UNITY_EDITOR
            EditorPreviewChanged?.Invoke();
#endif
        }

#if UNITY_EDITOR
        public void EditorAssign(
            RectTransform outer,
            RectTransform viewport,
            RectTransform strip,
            RectTransform shopPage,
            RectTransform buildPage,
            CanvasGroup shopPageGroup,
            CanvasGroup buildPageGroup,
            Button shopTab,
            Button buildTab,
            Button closeButton,
            TMP_Text shopTabLabel,
            TMP_Text buildTabLabel)
        {
            m_Outer = outer;
            m_PageViewport = viewport;
            m_PageStrip = strip;
            m_ShopPage = shopPage;
            m_BuildPage = buildPage;
            m_ShopPageGroup = shopPageGroup;
            m_BuildPageGroup = buildPageGroup;
            m_ShopTab = shopTab;
            m_BuildTab = buildTab;
            m_CloseButton = closeButton;
            m_ShopTabLabel = shopTabLabel;
            m_BuildTabLabel = buildTabLabel;
            ApplyEditorPreview();
        }
#endif
    }
}

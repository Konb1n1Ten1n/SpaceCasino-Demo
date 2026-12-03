using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace SpaceCasino.UI.OasEditable
{
    /// <summary>OAS HUD全体の解像度対応を一箇所で管理する。</summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class OasResponsiveLayoutManager : MonoBehaviour
    {
        [Serializable]
        public sealed class DensityProfile
        {
            [Min(0f), Tooltip("画面左端からShop/Build外枠までの余白。レイアウト管理対象")]
            public float DialogueLeft = 32f;

            [Min(0f), Tooltip("画面上端からShop/Build外枠までの余白。レイアウト管理対象")]
            public float DialogueTop = 83f;

            [Min(0f), Tooltip("画面下端とShop/Build外枠の余白。レイアウト管理対象")]
            public float DialogueBottom = 36f;

            [Min(0f), Tooltip("Shop/Build外枠の幅。レイアウト管理対象")]
            public float DialogueWidth = 810f;

            [Min(0f), Tooltip("下部HUD同士の最小間隔。レイアウト管理対象")]
            public float BottomGap = 16f;

            [Min(0f), Tooltip("アイテムスライダーの最大幅。レイアウト管理対象")]
            public float SliderMaxWidth = 480f;

            [Min(0f), Tooltip("アイテムスライダーの高さ。レイアウト管理対象")]
            public float SliderHeight = 170f;

            [Tooltip("アイテムスライダーの自動中央位置からの横オフセット。レイアウト管理対象")]
            public float SliderHorizontalOffset = 0f;

            [Tooltip("アイテムスライダーのY位置。レイアウト管理対象")]
            public float SliderVerticalPosition = 114f;

            [Tooltip("一覧の上下密度。対象LayoutElementへInspector値として適用する")]
            public float ListRowHeight = 94f;

            [Min(0f), Tooltip("Build見出し領域の高さ。レイアウト管理対象")]
            public float BuildHeaderHeight = 104f;
            [Min(0f), Tooltip("Buildローカルタブ領域の高さ。共通タブ使用時は非表示")]
            public float BuildTabsHeight = 40f;
            [Min(0f), Tooltip("Build検索・絞り込み領域の高さ。レイアウト管理対象")]
            public float BuildFiltersHeight = 82f;
            [Min(0f), Tooltip("Build一覧領域が確保する最小高さ。残りは一覧へ割り当てる")]
            public float BuildListMinHeight = 108f;
            [Min(0f), Tooltip("Build詳細領域の高さ。レイアウト管理対象")]
            public float BuildDetailHeight = 168f;
            [Min(0f), Tooltip("Build操作領域の高さ。レイアウト管理対象")]
            public float BuildFooterHeight = 64f;
            [Min(0f), Tooltip("Build各領域間の間隔。レイアウト管理対象")]
            public float BuildSectionSpacing = 8f;

            [Min(0), Tooltip("ダイアログ左内側余白。対象VerticalLayoutGroupへ適用する")]
            public int DialoguePaddingLeft = 21;
            [Min(0), Tooltip("ダイアログ右内側余白。対象VerticalLayoutGroupへ適用する")]
            public int DialoguePaddingRight = 31;
            [Min(0), Tooltip("ダイアログ上内側余白。対象VerticalLayoutGroupへ適用する")]
            public int DialoguePaddingTop = 18;
            [Min(0), Tooltip("ダイアログ下内側余白。対象VerticalLayoutGroupへ適用する")]
            public int DialoguePaddingBottom = 32;

            [Tooltip("通常時の残高HUD anchor。レイアウト管理対象")]
            public Vector2 BalanceNormalAnchor = new Vector2(0f, 1f);
            [Tooltip("通常時の残高HUD pivot。レイアウト管理対象")]
            public Vector2 BalanceNormalPivot = new Vector2(0f, 1f);
            [Tooltip("通常時の残高HUD位置。レイアウト管理対象")]
            public Vector2 BalanceNormalPosition = new Vector2(36f, -36f);
            [Tooltip("Shop/Build表示時の残高HUD anchor。レイアウト管理対象")]
            public Vector2 BalancePanelAnchor = new Vector2(1f, 1f);
            [Tooltip("Shop/Build表示時の残高HUD pivot。レイアウト管理対象")]
            public Vector2 BalancePanelPivot = new Vector2(1f, 1f);
            [Tooltip("Shop/Build表示時の残高HUD位置。レイアウト管理対象")]
            public Vector2 BalancePanelPosition = new Vector2(-36f, -36f);
        }

        [Header("共通基準")]
        [SerializeField, Tooltip("CanvasScaler相殺と高解像度倍率を一度だけ適用する共通root")]
        RectTransform m_CommonScaleRoot;

        [SerializeField, Tooltip("Shop/Build共通外枠。位置と寸法はこの管理コンポーネントが駆動する")]
        RectTransform m_ShopBuildOuter;

        [SerializeField, Tooltip("下部左のサービスカード領域。実占有幅だけを読む")]
        RectTransform m_BottomLeft;

        [SerializeField, Tooltip("下部中央の5枠スライダー。位置と寸法はこの管理コンポーネントが駆動する")]
        RectTransform m_BottomSlider;

        [SerializeField, Tooltip("下部右のミニマップ領域。実占有幅だけを読む")]
        RectTransform m_BottomRight;

        [SerializeField, Tooltip("通常時とShop/Build表示時の位置を共通profileで切り替える残高HUD")]
        RectTransform m_BalanceRoot;

        [SerializeField, Tooltip("Buildページの余白と領域間隔を駆動するレイアウト")]
        VerticalLayoutGroup m_DialogueLayout;
        [SerializeField] LayoutElement m_BuildHeaderLayout;
        [SerializeField] LayoutElement m_BuildTabsLayout;
        [SerializeField] LayoutElement m_BuildFiltersLayout;
        [SerializeField] LayoutElement m_BuildListLayout;
        [SerializeField] LayoutElement m_BuildDetailLayout;
        [SerializeField] LayoutElement m_BuildFooterLayout;

        [Header("判定")]
        [SerializeField, Min(1280f)] float m_CompactWidth = 1500f;
        [SerializeField, Min(720f)] float m_CompactHeight = 850f;
        [SerializeField] DensityProfile m_Normal = new DensityProfile();
        [SerializeField] DensityProfile m_Compact = new DensityProfile
        {
            DialogueLeft = 24f,
            DialogueTop = 67f,
            DialogueBottom = 22f,
            DialogueWidth = 642f,
            BottomGap = 16f,
            SliderMaxWidth = 480f,
            SliderHeight = 170f,
            SliderHorizontalOffset = 0f,
            SliderVerticalPosition = 114f,
            ListRowHeight = 72f,
            BuildHeaderHeight = 104f,
            BuildTabsHeight = 40f,
            BuildFiltersHeight = 70f,
            BuildListMinHeight = 80f,
            BuildDetailHeight = 140f,
            BuildFooterHeight = 58f,
            BuildSectionSpacing = 8f,
            DialoguePaddingLeft = 17,
            DialoguePaddingRight = 27,
            DialoguePaddingTop = 12,
            DialoguePaddingBottom = 27,
        };

        bool m_LayoutQueued = true;
        bool m_Applying;
        bool m_PanelOpen;
        [SerializeField, HideInInspector] bool m_GameUiBalanceMigrated;
        Vector2Int m_LastPixelSize;

        public event Action LayoutApplied;
        public bool IsCompact { get; private set; }
        public float CurrentListRowHeight { get; private set; }

        public RectTransform CommonScaleRoot => m_CommonScaleRoot;
        public RectTransform ShopBuildOuter => m_ShopBuildOuter;

        void OnEnable()
        {
            Canvas.willRenderCanvases += OnWillRenderCanvases;
            RequestLayout();
        }

        void OnDisable()
        {
            Canvas.willRenderCanvases -= OnWillRenderCanvases;
        }

        void OnRectTransformDimensionsChange()
        {
            if (!m_Applying) RequestLayout();
        }

        void OnValidate()
        {
            RequestLayout();
        }

        void OnWillRenderCanvases()
        {
#if UNITY_EDITOR
            if (!Application.isPlaying && m_EditorAutomaticLayoutPaused) return;
#endif
            // Scale With Screen Sizeでは同アスペクトの解像度変更時に子Rectが同じでも
            // pixelRect/scaleFactorだけ変わるため、Canvas callbackで実ピクセル差分も拾う。
            if (!m_LayoutQueued && HasPixelSizeChanged()) m_LayoutQueued = true;
            if (!m_LayoutQueued) return;
            ApplyLayoutNow();
        }

        public void RequestLayout()
        {
            m_LayoutQueued = true;
        }

        /// <summary>Editorプレビューとresize snapから明示的に即時反映する。</summary>
        public void ApplyLayoutNow()
        {
#if UNITY_EDITOR
            if (!Application.isPlaying && m_EditorAutomaticLayoutPaused) return;
#endif
            if (m_Applying || m_CommonScaleRoot == null) return;
            m_Applying = true;
            m_LayoutQueued = false;
            try
            {
                Canvas canvas = FindRootCanvas();
                RectTransform canvasRect = canvas != null ? canvas.transform as RectTransform : null;
                Vector2 pixelSize = ResolvePixelSize(canvas);
                Vector2Int rounded = new Vector2Int(Mathf.RoundToInt(pixelSize.x), Mathf.RoundToInt(pixelSize.y));
                m_LastPixelSize = rounded;

                float unitsPerPixel = canvasRect != null && pixelSize.x > 0f
                    ? canvasRect.rect.width / pixelSize.x
                    : canvas != null && canvas.scaleFactor > 0.001f ? 1f / canvas.scaleFactor : 1f;
                float highResolutionScale = Mathf.Max(1f,
                    Mathf.Min(pixelSize.x / 1920f, pixelSize.y / 1080f));
                float commonScale = unitsPerPixel * highResolutionScale;
                float logicalWidth = pixelSize.x / Mathf.Max(0.001f, highResolutionScale);
                float logicalHeight = pixelSize.y / Mathf.Max(0.001f, highResolutionScale);
                m_CommonScaleRoot.anchorMin = m_CommonScaleRoot.anchorMax = new Vector2(0.5f, 0.5f);
                m_CommonScaleRoot.pivot = new Vector2(0.5f, 0.5f);
                m_CommonScaleRoot.anchoredPosition = Vector2.zero;
                m_CommonScaleRoot.sizeDelta = new Vector2(logicalWidth, logicalHeight);
                m_CommonScaleRoot.localScale = Vector3.one * commonScale;
                IsCompact = pixelSize.x <= m_CompactWidth || pixelSize.y <= m_CompactHeight;
                DensityProfile profile = IsCompact ? m_Compact : m_Normal;
                CurrentListRowHeight = profile.ListRowHeight;

                ApplyDialogue(profile, logicalWidth, logicalHeight);
                ApplyBottomHud(profile, logicalWidth);
                ApplyBalance(profile);
                ApplyDensity(profile);
                NormalizeChildScales();
                LayoutApplied?.Invoke();
            }
            finally
            {
                m_Applying = false;
            }
        }

        void ApplyDialogue(DensityProfile profile, float logicalWidth, float logicalHeight)
        {
            if (m_ShopBuildOuter == null) return;
            float width = Mathf.Min(profile.DialogueWidth,
                Mathf.Max(0f, logicalWidth - profile.DialogueLeft - 20f));
            float height = Mathf.Max(0f, logicalHeight - profile.DialogueTop - profile.DialogueBottom);
            m_ShopBuildOuter.anchorMin = m_ShopBuildOuter.anchorMax = new Vector2(0f, 1f);
            m_ShopBuildOuter.pivot = new Vector2(0f, 1f);
            m_ShopBuildOuter.anchoredPosition = new Vector2(profile.DialogueLeft, -profile.DialogueTop);
            m_ShopBuildOuter.sizeDelta = new Vector2(width, height);
        }

        void ApplyBottomHud(DensityProfile profile, float logicalWidth)
        {
            if (m_BottomSlider == null) return;
            float availableWidth = ResolveSliderAvailableWidth(profile, logicalWidth);
            float width = Mathf.Min(profile.SliderMaxWidth, availableWidth);
            m_BottomSlider.sizeDelta = new Vector2(width, profile.SliderHeight);
            Vector2 position = m_BottomSlider.anchoredPosition;
            position.x = ResolveSliderAutomaticX(profile, logicalWidth) + profile.SliderHorizontalOffset;
            position.y = profile.SliderVerticalPosition;
            m_BottomSlider.anchoredPosition = position;
        }

        float ResolveSliderAutomaticX(DensityProfile profile, float logicalWidth)
        {
            float leftEdge = ResolveOccupiedEdge(m_BottomLeft, true);
            float rightEdge = ResolveOccupiedEdge(m_BottomRight, false);
            if (m_BottomLeft == null) leftEdge = 0f;
            if (m_BottomRight == null) rightEdge = logicalWidth;
            float availableLeft = leftEdge + profile.BottomGap;
            float availableRight = rightEdge - profile.BottomGap;
            return (availableLeft + availableRight) * 0.5f - logicalWidth * 0.5f;
        }

        float ResolveSliderAvailableWidth(DensityProfile profile, float logicalWidth)
        {
            float leftEdge = m_BottomLeft != null ? ResolveOccupiedEdge(m_BottomLeft, true) : 0f;
            float rightEdge = m_BottomRight != null
                ? ResolveOccupiedEdge(m_BottomRight, false)
                : logicalWidth;
            return Mathf.Max(0f, rightEdge - profile.BottomGap - (leftEdge + profile.BottomGap));
        }

        void ApplyDensity(DensityProfile profile)
        {
            if (m_DialogueLayout != null)
            {
                m_DialogueLayout.padding = new RectOffset(
                    profile.DialoguePaddingLeft, profile.DialoguePaddingRight,
                    profile.DialoguePaddingTop, profile.DialoguePaddingBottom);
                m_DialogueLayout.spacing = profile.BuildSectionSpacing;
            }
            ApplyFixedHeight(m_BuildHeaderLayout, profile.BuildHeaderHeight);
            ApplyFixedHeight(m_BuildTabsLayout, profile.BuildTabsHeight);
            ApplyFixedHeight(m_BuildFiltersLayout, profile.BuildFiltersHeight);
            if (m_BuildListLayout != null)
            {
                m_BuildListLayout.minHeight = profile.BuildListMinHeight;
                m_BuildListLayout.preferredHeight = -1f;
                m_BuildListLayout.flexibleHeight = 1f;
            }
            ApplyFixedHeight(FindBuildRowLayout(), profile.ListRowHeight);
            ApplyFixedHeight(m_BuildDetailLayout, profile.BuildDetailHeight);
            ApplyFixedHeight(m_BuildFooterLayout, profile.BuildFooterHeight);
        }

        static void ApplyFixedHeight(LayoutElement element, float height)
        {
            if (element == null) return;
            element.minHeight = height;
            element.preferredHeight = height;
            element.flexibleHeight = 0f;
        }

        void ApplyBalance(DensityProfile profile)
        {
            if (m_BalanceRoot == null) return;
            Vector2 anchor = m_PanelOpen ? profile.BalancePanelAnchor : profile.BalanceNormalAnchor;
            m_BalanceRoot.anchorMin = m_BalanceRoot.anchorMax = anchor;
            m_BalanceRoot.pivot = m_PanelOpen ? profile.BalancePanelPivot : profile.BalanceNormalPivot;
            m_BalanceRoot.anchoredPosition = m_PanelOpen ? profile.BalancePanelPosition : profile.BalanceNormalPosition;
        }

        /// <summary>新しい残高位置を一度だけprofileへ設定し、その後のInspector編集を保持する。</summary>
        public void ApplyGameUiBalanceDefaults()
        {
            if (m_GameUiBalanceMigrated) return;
            foreach (DensityProfile profile in new[] { m_Normal, m_Compact })
            {
                profile.BalanceNormalAnchor = profile.BalanceNormalPivot = Vector2.one;
                profile.BalancePanelAnchor = profile.BalancePanelPivot = Vector2.one;
                profile.BalanceNormalPosition = profile.BalancePanelPosition = new Vector2(-32f, -28f);
            }
            m_GameUiBalanceMigrated = true;
            ApplyLayoutNow();
        }

        public void SetPanelOpen(bool panelOpen)
        {
            if (m_PanelOpen == panelOpen) return;
            m_PanelOpen = panelOpen;
            RequestLayout();
        }

        LayoutElement FindBuildRowLayout()
        {
            if (m_BuildListLayout == null) return null;
            return FindBuildRowLayout(m_BuildListLayout.transform);
        }

        static LayoutElement FindBuildRowLayout(Transform root)
        {
            for (int i = 0; i < root.childCount; i++)
            {
                Transform child = root.GetChild(i);
                if (child.TryGetComponent(out BuildInventoryHudRowView _) &&
                    child.TryGetComponent(out LayoutElement rowLayout))
                    return rowLayout;
                LayoutElement nested = FindBuildRowLayout(child);
                if (nested != null) return nested;
            }
            return null;
        }

        float ResolveOccupiedEdge(RectTransform rect, bool right)
        {
            if (rect == null || m_CommonScaleRoot == null) return 0f;
            var corners = new Vector3[4];
            rect.GetWorldCorners(corners);
            float edge = right ? float.NegativeInfinity : float.PositiveInfinity;
            for (int i = 0; i < corners.Length; i++)
            {
                float x = m_CommonScaleRoot.InverseTransformPoint(corners[i]).x;
                edge = right ? Mathf.Max(edge, x) : Mathf.Min(edge, x);
            }
            return edge + m_CommonScaleRoot.rect.width * 0.5f;
        }

        void NormalizeChildScales()
        {
            for (int i = 0; i < m_CommonScaleRoot.childCount; i++)
            {
                Transform child = m_CommonScaleRoot.GetChild(i);
                if (child != null) child.localScale = Vector3.one;
            }
        }

        Canvas FindRootCanvas()
        {
            Transform current = transform;
            while (current != null)
            {
                if (current.TryGetComponent(out Canvas canvas))
                    return canvas.rootCanvas != null ? canvas.rootCanvas : canvas;
                current = current.parent;
            }
            return null;
        }

        static Vector2 ResolvePixelSize(Canvas canvas)
        {
            if (canvas != null && canvas.pixelRect.width > 1f && canvas.pixelRect.height > 1f)
                return canvas.pixelRect.size;
            return new Vector2(Mathf.Max(1f, Screen.width), Mathf.Max(1f, Screen.height));
        }

        public bool HasPixelSizeChanged()
        {
            Canvas canvas = FindRootCanvas();
            Vector2 size = ResolvePixelSize(canvas);
            return m_LastPixelSize != new Vector2Int(Mathf.RoundToInt(size.x), Mathf.RoundToInt(size.y));
        }

#if UNITY_EDITOR
        [NonSerialized] bool m_EditorAutomaticLayoutPaused;
        [NonSerialized] EditorDensityProfile m_EditorPausedProfile;

        public bool EditorAutomaticLayoutPaused => m_EditorAutomaticLayoutPaused;

        /// <summary>確認待ちの編集値と取り込み先profileを、解像度の自動再適用から保護する。</summary>
        public void EditorPauseAutomaticLayout()
        {
            if (m_EditorAutomaticLayoutPaused) return;
            m_EditorPausedProfile = EditorActiveProfile;
            m_EditorAutomaticLayoutPaused = true;
        }

        /// <summary>中止時は現在のRectを保ち、確定時は現在解像度の自動適用を再開する。</summary>
        public void EditorResumeAutomaticLayout(bool preserveCurrentRects)
        {
            if (!m_EditorAutomaticLayoutPaused) return;
            m_EditorAutomaticLayoutPaused = false;
            if (!preserveCurrentRects)
            {
                RequestLayout();
                ApplyLayoutNow();
                return;
            }
            m_LayoutQueued = false;
            Vector2 pixelSize = ResolvePixelSize(FindRootCanvas());
            m_LastPixelSize = new Vector2Int(Mathf.RoundToInt(pixelSize.x), Mathf.RoundToInt(pixelSize.y));
        }

        public enum EditorDensityProfile
        {
            Normal,
            Compact,
        }

        const float EditorComparisonTolerance = 0.05f;

        public EditorDensityProfile EditorActiveProfile
        {
            get
            {
                if (m_EditorAutomaticLayoutPaused) return m_EditorPausedProfile;
                Canvas canvas = FindRootCanvas();
                Vector2 pixelSize = ResolvePixelSize(canvas);
                return pixelSize.x <= m_CompactWidth || pixelSize.y <= m_CompactHeight
                    ? EditorDensityProfile.Compact
                    : EditorDensityProfile.Normal;
            }
        }

        public string EditorActiveProfileName => EditorActiveProfile == EditorDensityProfile.Compact
            ? "Compact"
            : "Normal";

        public bool EditorPanelOpen => m_PanelOpen;

        public DensityProfile EditorGetProfile(EditorDensityProfile profile)
        {
            return profile == EditorDensityProfile.Compact ? m_Compact : m_Normal;
        }

        /// <summary>現在の編集値を指定profileへ取り込み、そのprofileを即時再適用する。</summary>
        public void EditorCaptureCurrentLayout(EditorDensityProfile profileKind)
        {
            DensityProfile profile = EditorGetProfile(profileKind);
            if (profile == null || m_CommonScaleRoot == null) return;

            float logicalWidth = m_CommonScaleRoot.rect.width;
            if (m_BottomSlider != null)
            {
                float currentWidth = m_BottomSlider.rect.width;
                float availableWidth = ResolveSliderAvailableWidth(profile, logicalWidth);
                float expectedWidth = Mathf.Min(profile.SliderMaxWidth, availableWidth);
                bool matchesAutomaticClamp = availableWidth < profile.SliderMaxWidth &&
                                             Mathf.Abs(currentWidth - expectedWidth) <= EditorComparisonTolerance;
                if (!matchesAutomaticClamp) profile.SliderMaxWidth = currentWidth;
                profile.SliderHeight = m_BottomSlider.rect.height;
                profile.SliderHorizontalOffset = m_BottomSlider.anchoredPosition.x -
                                                 ResolveSliderAutomaticX(profile, logicalWidth);
                profile.SliderVerticalPosition = m_BottomSlider.anchoredPosition.y;
            }

            if (m_ShopBuildOuter != null && TryResolveRectMargins(
                    m_ShopBuildOuter, out float left, out float top, out float bottom, out float width))
            {
                float availableWidth = Mathf.Max(0f, logicalWidth - left - 20f);
                float expectedWidth = Mathf.Min(profile.DialogueWidth, availableWidth);
                bool matchesAutomaticClamp = availableWidth < profile.DialogueWidth &&
                                             Mathf.Abs(width - expectedWidth) <= EditorComparisonTolerance;
                profile.DialogueLeft = left;
                profile.DialogueTop = top;
                profile.DialogueBottom = bottom;
                if (!matchesAutomaticClamp) profile.DialogueWidth = width;
            }

            if (m_BalanceRoot != null)
            {
                if (m_PanelOpen)
                {
                    profile.BalancePanelAnchor = m_BalanceRoot.anchorMin;
                    profile.BalancePanelPivot = m_BalanceRoot.pivot;
                    profile.BalancePanelPosition = m_BalanceRoot.anchoredPosition;
                }
                else
                {
                    profile.BalanceNormalAnchor = m_BalanceRoot.anchorMin;
                    profile.BalanceNormalPivot = m_BalanceRoot.pivot;
                    profile.BalanceNormalPosition = m_BalanceRoot.anchoredPosition;
                }
            }

            if (m_DialogueLayout != null)
            {
                profile.DialoguePaddingLeft = m_DialogueLayout.padding.left;
                profile.DialoguePaddingRight = m_DialogueLayout.padding.right;
                profile.DialoguePaddingTop = m_DialogueLayout.padding.top;
                profile.DialoguePaddingBottom = m_DialogueLayout.padding.bottom;
                profile.BuildSectionSpacing = m_DialogueLayout.spacing;
            }

            profile.BuildHeaderHeight = ResolveLayoutHeight(m_BuildHeaderLayout, profile.BuildHeaderHeight);
            profile.BuildTabsHeight = ResolveLayoutHeight(m_BuildTabsLayout, profile.BuildTabsHeight);
            profile.BuildFiltersHeight = ResolveLayoutHeight(m_BuildFiltersLayout, profile.BuildFiltersHeight);
            if (m_BuildListLayout != null) profile.BuildListMinHeight = m_BuildListLayout.minHeight;
            profile.BuildDetailHeight = ResolveLayoutHeight(m_BuildDetailLayout, profile.BuildDetailHeight);
            profile.BuildFooterHeight = ResolveLayoutHeight(m_BuildFooterLayout, profile.BuildFooterHeight);
            profile.ListRowHeight = ResolveLayoutHeight(FindBuildRowLayout(), profile.ListRowHeight);

            EditorApplyProfileNow(profileKind);
        }

        /// <summary>解像度判定を変えず、指定profileだけを現在の論理領域へ再適用する。</summary>
        public void EditorApplyProfileNow(EditorDensityProfile profileKind)
        {
            if (m_Applying || m_CommonScaleRoot == null) return;
            DensityProfile profile = EditorGetProfile(profileKind);
            if (profile == null) return;
            m_Applying = true;
            m_LayoutQueued = false;
            try
            {
                IsCompact = profileKind == EditorDensityProfile.Compact;
                CurrentListRowHeight = profile.ListRowHeight;
                ApplyDialogue(profile, m_CommonScaleRoot.rect.width, m_CommonScaleRoot.rect.height);
                ApplyBottomHud(profile, m_CommonScaleRoot.rect.width);
                ApplyBalance(profile);
                ApplyDensity(profile);
                NormalizeChildScales();
                LayoutApplied?.Invoke();
            }
            finally
            {
                m_Applying = false;
            }
        }

        /// <summary>指定profileを再適用し、未取り込みのEdit値を破棄する。</summary>
        public void EditorDiscardCurrentLayoutChanges(EditorDensityProfile profileKind)
        {
            EditorApplyProfileNow(profileKind);
        }

        /// <summary>現在解像度のactive profileを再適用し、未取り込みのEdit値を破棄する。</summary>
        public void EditorDiscardCurrentLayoutChanges()
        {
            EditorDiscardCurrentLayoutChanges(EditorActiveProfile);
        }

        /// <summary>現在値を変更せず、指定profileに未取り込みの編集があるかを調べる。</summary>
        public bool EditorTryGetUnappliedChanges(EditorDensityProfile profileKind, out string summary)
        {
            var changes = new List<string>();
            DensityProfile profile = EditorGetProfile(profileKind);
            if (profile == null || m_CommonScaleRoot == null)
            {
                summary = string.Empty;
                return false;
            }

            float logicalWidth = m_CommonScaleRoot.rect.width;
            float logicalHeight = m_CommonScaleRoot.rect.height;
            if (m_BottomSlider != null)
            {
                float availableWidth = ResolveSliderAvailableWidth(profile, logicalWidth);
                float expectedWidth = Mathf.Min(profile.SliderMaxWidth, availableWidth);
                float expectedX = ResolveSliderAutomaticX(profile, logicalWidth) + profile.SliderHorizontalOffset;
                AddDifference(changes, "ItemSliderの幅", m_BottomSlider.rect.width, expectedWidth);
                AddDifference(changes, "ItemSliderの高さ", m_BottomSlider.rect.height, profile.SliderHeight);
                AddDifference(changes, "ItemSliderのX位置", m_BottomSlider.anchoredPosition.x, expectedX);
                AddDifference(changes, "ItemSliderのY位置", m_BottomSlider.anchoredPosition.y,
                    profile.SliderVerticalPosition);
            }

            if (m_ShopBuildOuter != null && TryResolveRectMargins(
                    m_ShopBuildOuter, out float left, out float top, out float bottom, out float width))
            {
                float expectedWidth = Mathf.Min(profile.DialogueWidth,
                    Mathf.Max(0f, logicalWidth - profile.DialogueLeft - 20f));
                float expectedBottom = logicalHeight - profile.DialogueTop -
                                       Mathf.Max(0f, logicalHeight - profile.DialogueTop - profile.DialogueBottom);
                AddDifference(changes, "ShopBuildOuterの左余白", left, profile.DialogueLeft);
                AddDifference(changes, "ShopBuildOuterの上余白", top, profile.DialogueTop);
                AddDifference(changes, "ShopBuildOuterの下余白", bottom, expectedBottom);
                AddDifference(changes, "ShopBuildOuterの幅", width, expectedWidth);
            }

            if (m_BalanceRoot != null)
            {
                Vector2 expectedAnchor = m_PanelOpen ? profile.BalancePanelAnchor : profile.BalanceNormalAnchor;
                Vector2 expectedPivot = m_PanelOpen ? profile.BalancePanelPivot : profile.BalanceNormalPivot;
                Vector2 expectedPosition = m_PanelOpen
                    ? profile.BalancePanelPosition
                    : profile.BalanceNormalPosition;
                string state = m_PanelOpen ? "パネル時" : "通常時";
                AddDifference(changes, $"BalanceRoot（{state}）のanchor", m_BalanceRoot.anchorMin, expectedAnchor);
                AddDifference(changes, $"BalanceRoot（{state}）のpivot", m_BalanceRoot.pivot, expectedPivot);
                AddDifference(changes, $"BalanceRoot（{state}）の位置", m_BalanceRoot.anchoredPosition,
                    expectedPosition);
            }

            if (m_DialogueLayout != null)
            {
                AddDifference(changes, "DialogueLayoutの左padding", m_DialogueLayout.padding.left,
                    profile.DialoguePaddingLeft);
                AddDifference(changes, "DialogueLayoutの右padding", m_DialogueLayout.padding.right,
                    profile.DialoguePaddingRight);
                AddDifference(changes, "DialogueLayoutの上padding", m_DialogueLayout.padding.top,
                    profile.DialoguePaddingTop);
                AddDifference(changes, "DialogueLayoutの下padding", m_DialogueLayout.padding.bottom,
                    profile.DialoguePaddingBottom);
                AddDifference(changes, "DialogueLayoutのspacing", m_DialogueLayout.spacing,
                    profile.BuildSectionSpacing);
            }

            AddLayoutDifference(changes, "Build見出しの高さ", m_BuildHeaderLayout, profile.BuildHeaderHeight);
            AddLayoutDifference(changes, "Buildタブの高さ", m_BuildTabsLayout, profile.BuildTabsHeight);
            AddLayoutDifference(changes, "Build絞り込みの高さ", m_BuildFiltersLayout, profile.BuildFiltersHeight);
            if (m_BuildListLayout != null)
                AddDifference(changes, "Build一覧の最小高さ", m_BuildListLayout.minHeight,
                    profile.BuildListMinHeight);
            AddLayoutDifference(changes, "Build詳細の高さ", m_BuildDetailLayout, profile.BuildDetailHeight);
            AddLayoutDifference(changes, "Build操作の高さ", m_BuildFooterLayout, profile.BuildFooterHeight);
            AddLayoutDifference(changes, "Build一覧の行高", FindBuildRowLayout(), profile.ListRowHeight);

            summary = changes.Count == 0
                ? string.Empty
                : "現在のRect/Layout値に未反映の変更があります:\n・" + string.Join("\n・", changes);
            return changes.Count > 0;
        }

        public bool EditorTryGetUnappliedChanges(out string summary)
        {
            return EditorTryGetUnappliedChanges(EditorActiveProfile, out summary);
        }

        public UnityEngine.Object[] EditorGetCaptureTargets()
        {
            var targets = new List<UnityEngine.Object>();
            AddTarget(targets, this);
            AddTarget(targets, m_ShopBuildOuter);
            AddTarget(targets, m_BottomSlider);
            AddTarget(targets, m_BalanceRoot);
            AddTarget(targets, m_DialogueLayout);
            AddTarget(targets, m_BuildHeaderLayout);
            AddTarget(targets, m_BuildTabsLayout);
            AddTarget(targets, m_BuildFiltersLayout);
            AddTarget(targets, m_BuildListLayout);
            AddTarget(targets, m_BuildDetailLayout);
            AddTarget(targets, m_BuildFooterLayout);
            AddTarget(targets, FindBuildRowLayout());
            if (m_CommonScaleRoot != null)
            {
                for (int i = 0; i < m_CommonScaleRoot.childCount; i++)
                {
                    Transform child = m_CommonScaleRoot.GetChild(i);
                    AddTarget(targets, child);
                }
            }
            return targets.ToArray();
        }

        static void AddTarget(List<UnityEngine.Object> targets, UnityEngine.Object target)
        {
            if (target != null && !targets.Contains(target)) targets.Add(target);
        }

        bool TryResolveRectMargins(RectTransform rect, out float left, out float top,
            out float bottom, out float width)
        {
            left = top = bottom = width = 0f;
            if (rect == null || m_CommonScaleRoot == null) return false;
            var corners = new Vector3[4];
            rect.GetWorldCorners(corners);
            float minX = float.PositiveInfinity;
            float maxX = float.NegativeInfinity;
            float minY = float.PositiveInfinity;
            float maxY = float.NegativeInfinity;
            for (int i = 0; i < corners.Length; i++)
            {
                Vector3 local = m_CommonScaleRoot.InverseTransformPoint(corners[i]);
                minX = Mathf.Min(minX, local.x);
                maxX = Mathf.Max(maxX, local.x);
                minY = Mathf.Min(minY, local.y);
                maxY = Mathf.Max(maxY, local.y);
            }
            Rect commonRect = m_CommonScaleRoot.rect;
            left = minX - commonRect.xMin;
            top = commonRect.yMax - maxY;
            bottom = minY - commonRect.yMin;
            width = maxX - minX;
            return true;
        }

        static float ResolveLayoutHeight(LayoutElement layout, float fallback)
        {
            if (layout == null) return fallback;
            return layout.preferredHeight >= 0f ? layout.preferredHeight : layout.minHeight;
        }

        static void AddLayoutDifference(List<string> changes, string label,
            LayoutElement layout, float expected)
        {
            if (layout == null) return;
            AddDifference(changes, label, ResolveLayoutHeight(layout, expected), expected);
        }

        static void AddDifference(List<string> changes, string label, float actual, float expected)
        {
            if (Mathf.Abs(actual - expected) <= EditorComparisonTolerance) return;
            changes.Add($"{label}（現在 {actual:0.##} / プロファイル {expected:0.##}）");
        }

        static void AddDifference(List<string> changes, string label, int actual, int expected)
        {
            if (actual == expected) return;
            changes.Add($"{label}（現在 {actual} / プロファイル {expected}）");
        }

        static void AddDifference(List<string> changes, string label, Vector2 actual, Vector2 expected)
        {
            if ((actual - expected).sqrMagnitude <= EditorComparisonTolerance * EditorComparisonTolerance) return;
            changes.Add($"{label}（現在 {actual} / プロファイル {expected}）");
        }

        public void EditorAssign(
            RectTransform commonScaleRoot,
            RectTransform shopBuildOuter,
            RectTransform bottomLeft,
            RectTransform bottomSlider,
            RectTransform bottomRight,
            RectTransform balanceRoot,
            VerticalLayoutGroup dialogueLayout,
            LayoutElement buildHeaderLayout,
            LayoutElement buildTabsLayout,
            LayoutElement buildFiltersLayout,
            LayoutElement buildListLayout,
            LayoutElement buildDetailLayout,
            LayoutElement buildFooterLayout)
        {
            m_CommonScaleRoot = commonScaleRoot;
            m_ShopBuildOuter = shopBuildOuter;
            m_BottomLeft = bottomLeft;
            m_BottomSlider = bottomSlider;
            m_BottomRight = bottomRight;
            m_BalanceRoot = balanceRoot;
            m_DialogueLayout = dialogueLayout;
            m_BuildHeaderLayout = buildHeaderLayout;
            m_BuildTabsLayout = buildTabsLayout;
            m_BuildFiltersLayout = buildFiltersLayout;
            m_BuildListLayout = buildListLayout;
            m_BuildDetailLayout = buildDetailLayout;
            m_BuildFooterLayout = buildFooterLayout;
            RequestLayout();
        }
#endif
    }

#if UNITY_EDITOR
    public enum OasPlayGuardChoice
    {
        Capture,
        DiscardAndContinue,
        Cancel,
    }

    public enum OasPlayGuardDecision
    {
        Continue,
        CaptureAndStop,
        DiscardAndRestart,
        Stop,
    }

    /// <summary>ダイアログ表示に依存しないPlay開始判定。</summary>
    public static class OasResponsiveLayoutPlayGuardLogic
    {
        public static OasPlayGuardDecision Decide(
            bool hasUnappliedChanges,
            bool skipOnce,
            OasPlayGuardChoice choice)
        {
            if (skipOnce || !hasUnappliedChanges) return OasPlayGuardDecision.Continue;
            switch (choice)
            {
                case OasPlayGuardChoice.Capture:
                    return OasPlayGuardDecision.CaptureAndStop;
                case OasPlayGuardChoice.DiscardAndContinue:
                    return OasPlayGuardDecision.DiscardAndRestart;
                default:
                    return OasPlayGuardDecision.Stop;
            }
        }
    }
#endif
}

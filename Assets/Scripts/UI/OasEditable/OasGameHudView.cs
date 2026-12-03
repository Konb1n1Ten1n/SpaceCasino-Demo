using SpaceCasino.UI.Minimap;
using SpaceCasino.UI;
using TextImport;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SpaceCasino.UI.OasEditable
{
    /// <summary>Prefabへ保存したOASゲームHUD参照を一括してUIcanvasCtrlへ渡す。</summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class OasGameHudView : MonoBehaviour
    {
        [Header("共通")]
        [SerializeField] CanvasGroup m_HudCanvasGroup;
        [SerializeField] OasResponsiveLayoutManager m_LayoutManager;
        [SerializeField] OasShopBuildDialog m_ShopBuildDialog;

        [Header("上部HUD")]
        [SerializeField] RectTransform m_LocationRoot;
        [SerializeField] TMP_Text m_LocationText;
        [SerializeField] TMP_Text m_LocationOasText;
        [SerializeField] Button m_MenuButton;
        [SerializeField] Button m_PhotoButton;
        [SerializeField] Button m_CameraButton;
        [SerializeField] TMP_Text m_MenuLabel;
        [SerializeField] TMP_Text m_PhotoLabel;
        [SerializeField] TMP_Text m_CameraLabel;
        [SerializeField] TMP_Text m_BalanceCaption;
        [SerializeField] TMP_Text m_BalanceCurrency;

        [Header("保存済みページ")]
        [SerializeField] BuildInventoryHudView m_BuildInventory;
        [SerializeField] SideHudPanelLayout m_ShopLayout;
        [SerializeField] ItemSliderCtrl m_ItemSlider;
        [SerializeField] MinimapHud m_Minimap;
        [SerializeField] RectTransform m_ServiceCardsRoot;
        [SerializeField] InteractionPromptGuideView m_InteractionPromptGuide;
        [SerializeField, Tooltip("Edit ModeのHUDプレビューでだけ表示する固定HUD root群")]
        GameObject[] m_EditorPreviewHudRoots = System.Array.Empty<GameObject>();
        [SerializeField, Tooltip("Play開始時は状態更新まで非表示にする配布・移動・通知root群")]
        GameObject[] m_RuntimeConditionalHudRoots = System.Array.Empty<GameObject>();
        [Header("Edit Modeプレビュー")]
        [SerializeField, Tooltip("Play Modeで操作案内を展開した状態を表示する")]
        bool m_EditorPreviewControlsExpanded;
        [SerializeField, Tooltip("話しかける対象がある状態をサンプルで表示する")]
        bool m_EditorPreviewHasTarget;
        [SerializeField, Tooltip("到着直後の現在地表示をプレビューする")]
        bool m_EditorPreviewShowLocation;
        [SerializeField, Tooltip("残高が変わった直後の表示をプレビューする。Shop/Buildでは常に表示する")]
        bool m_EditorPreviewShowBalance;
        [SerializeField, Tooltip("所持品スライダーを開いた状態をプレビューする")]
        bool m_EditorPreviewShowInventory;
        [SerializeField, Tooltip("地図を開いた状態をプレビューする")]
        bool m_EditorPreviewShowMinimap;
        [SerializeField, Tooltip("配布や移動など、利用条件を満たした状態で確認する追加HUD root")]
        GameObject[] m_EditorPreviewConditionalHudRoots = System.Array.Empty<GameObject>();
        bool m_RuntimeBound;
#if UNITY_EDITOR
        bool m_EditorPreviewQueued;
        OasShopBuildDialog m_EditorPreviewSource;
        InteractionPromptGuideView m_EditorPreviewGuideSource;
        OasHudThemeRuntime m_EditorPreviewTheme;
#endif

        public CanvasGroup HudCanvasGroup => m_HudCanvasGroup;
        public OasResponsiveLayoutManager LayoutManager => m_LayoutManager;
        public OasShopBuildDialog ShopBuildDialog => m_ShopBuildDialog;
        public RectTransform LocationRoot => m_LocationRoot;
        public TMP_Text LocationText => m_LocationText;
        public TMP_Text LocationOasText => m_LocationOasText;
        public Button MenuButton => m_MenuButton;
        public Button PhotoButton => m_PhotoButton;
        public Button CameraButton => m_CameraButton;
        public TMP_Text MenuLabel => m_MenuLabel;
        public TMP_Text PhotoLabel => m_PhotoLabel;
        public TMP_Text CameraLabel => m_CameraLabel;
        public TMP_Text BalanceCaption => m_BalanceCaption;
        public TMP_Text BalanceCurrency => m_BalanceCurrency;
        public BuildInventoryHudView BuildInventory => m_BuildInventory;
        public SideHudPanelLayout ShopLayout => m_ShopLayout;
        public ItemSliderCtrl ItemSlider => m_ItemSlider;
        public MinimapHud Minimap => m_Minimap;
        public RectTransform ServiceCardsRoot => m_ServiceCardsRoot;
        public InteractionPromptGuideView InteractionPromptGuide => m_InteractionPromptGuide;

        void OnEnable()
        {
            SubscribeLayout();
            if (!Application.isPlaying)
            {
#if UNITY_EDITOR
                SubscribeEditorPreview();
#endif
                QueueEditorPreview();
            }
        }

        void OnValidate()
        {
            if (!Application.isPlaying)
            {
#if UNITY_EDITOR
                SubscribeEditorPreview();
#endif
                QueueEditorPreview();
            }
        }

        void SubscribeLayout()
        {
            if (m_LayoutManager == null) return;
            m_LayoutManager.LayoutApplied -= OnLayoutApplied;
            m_LayoutManager.LayoutApplied += OnLayoutApplied;
        }

        public void BindRuntime(UIcanvasCtrl owner)
        {
            if (owner == null) return;
            if (m_RuntimeBound) return;
#if UNITY_EDITOR
            DisposeEditorPreviewTheme();
#endif
            m_RuntimeBound = true;
            SetRuntimeHudRootsActive();
            RectTransform balanceRoot = FindBalanceRoot();
            if (balanceRoot != null)
                SetBalanceVisualsVisible(balanceRoot, true);
            SetObjectsActive(m_RuntimeConditionalHudRoots, false);
            if (m_ShopLayout != null && m_ShopLayout.PageRoot != null)
                m_ShopLayout.PageRoot.gameObject.SetActive(true);
            m_ShopBuildDialog?.BindRuntime();
            SubscribeLayout();
            m_LayoutManager?.RequestLayout();
        }

        void OnDisable()
        {
            if (m_LayoutManager != null) m_LayoutManager.LayoutApplied -= OnLayoutApplied;
            m_RuntimeBound = false;
#if UNITY_EDITOR
            DisposeEditorPreviewTheme();
            if (m_EditorPreviewSource != null)
                m_EditorPreviewSource.EditorPreviewChanged -= QueueEditorPreview;
            m_EditorPreviewSource = null;
            if (m_EditorPreviewGuideSource != null)
                m_EditorPreviewGuideSource.EditorPreviewChanged -= QueueEditorPreview;
            m_EditorPreviewGuideSource = null;
            UnityEditor.EditorApplication.delayCall -= ApplyQueuedEditorPreview;
            m_EditorPreviewQueued = false;
#endif
        }

        void OnLayoutApplied()
        {
            m_ShopBuildDialog?.SnapAfterResize();
            m_ItemSlider?.ApplyResponsiveSlotLayout();
            m_BuildInventory?.SetCompactLayout(m_LayoutManager != null && m_LayoutManager.IsCompact);
            if (m_LayoutManager != null)
                m_BuildInventory?.ApplyRowHeight(m_LayoutManager.CurrentListRowHeight);
            m_ShopLayout?.ApplySavedViewportLayout(m_LayoutManager != null && m_LayoutManager.IsCompact);
            if (m_BuildInventory?.BuildPanel != null)
                LayoutRebuilder.ForceRebuildLayoutImmediate(m_BuildInventory.BuildPanel);
        }

        public void ApplyEditorPreview()
        {
            if (Application.isPlaying || m_ShopBuildDialog == null || !gameObject.scene.IsValid()) return;
            OasHudPreviewMode mode = m_ShopBuildDialog.PreviewMode;
            bool hudOnly = mode == OasHudPreviewMode.Hud;
            SetObjectsActive(m_EditorPreviewHudRoots, hudOnly);
            SetObjectsActive(m_RuntimeConditionalHudRoots, false);
            SetObjectsActive(m_EditorPreviewConditionalHudRoots, hudOnly);
            if (m_MenuButton != null) m_MenuButton.gameObject.SetActive(false);
            if (m_LocationRoot != null)
                m_LocationRoot.gameObject.SetActive(hudOnly);
            if (m_ServiceCardsRoot != null)
                m_ServiceCardsRoot.gameObject.SetActive(false);
            if (m_ItemSlider != null)
                m_ItemSlider.gameObject.SetActive(hudOnly && m_EditorPreviewShowInventory);
            if (m_Minimap != null)
                m_Minimap.gameObject.SetActive(hudOnly && m_EditorPreviewShowMinimap);
            RectTransform balanceRoot = FindBalanceRoot();
            if (balanceRoot != null)
            {
                balanceRoot.gameObject.SetActive(true);
                SetBalanceVisualsVisible(balanceRoot, true);
            }
            if (m_PhotoButton != null)
                m_PhotoButton.gameObject.SetActive(hudOnly && m_EditorPreviewControlsExpanded);
            if (m_CameraButton != null)
                m_CameraButton.gameObject.SetActive(hudOnly && m_EditorPreviewControlsExpanded);
#if UNITY_EDITOR
            ApplyEditorPreviewLanguage();
            Transform toolbelt = m_LayoutManager?.CommonScaleRoot?.Find("OasGameToolbelt");
            if (toolbelt != null) toolbelt.gameObject.SetActive(hudOnly);
            m_InteractionPromptGuide?.SetEditorPreviewState(
                hudOnly, m_EditorPreviewControlsExpanded, m_EditorPreviewHasTarget);
#endif
            m_BuildInventory?.SetBuildVisible(mode == OasHudPreviewMode.Build || mode == OasHudPreviewMode.Confirm);
            m_BuildInventory?.SetConfirmationPreview(mode == OasHudPreviewMode.Confirm);
            if (m_LayoutManager != null)
            {
                m_LayoutManager.SetPanelOpen(!hudOnly);
                m_LayoutManager.ApplyLayoutNow();
            }
            else OnLayoutApplied();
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
        void SubscribeEditorPreview()
        {
            if (m_EditorPreviewSource != m_ShopBuildDialog)
            {
                if (m_EditorPreviewSource != null)
                    m_EditorPreviewSource.EditorPreviewChanged -= QueueEditorPreview;
                m_EditorPreviewSource = m_ShopBuildDialog;
                if (m_EditorPreviewSource != null)
                    m_EditorPreviewSource.EditorPreviewChanged += QueueEditorPreview;
            }
            if (m_EditorPreviewGuideSource != m_InteractionPromptGuide)
            {
                if (m_EditorPreviewGuideSource != null)
                    m_EditorPreviewGuideSource.EditorPreviewChanged -= QueueEditorPreview;
                m_EditorPreviewGuideSource = m_InteractionPromptGuide;
                if (m_EditorPreviewGuideSource != null)
                    m_EditorPreviewGuideSource.EditorPreviewChanged += QueueEditorPreview;
            }
        }

        void ApplyEditorPreviewLanguage()
        {
            LocalizationLanguage language = m_InteractionPromptGuide != null
                ? m_InteractionPromptGuide.EditorPreviewLanguage : LocalizationLanguage.JP;
            OasHudThemeAssets assets = Resources.Load<OasHudThemeAssets>("UI/OasHudTheme");
            if (m_EditorPreviewTheme == null)
                m_EditorPreviewTheme = OasHudTheme.Create(assets, null, language);
            else if (m_EditorPreviewTheme.Language != language)
                m_EditorPreviewTheme.SetLanguage(language);
            TMP_FontAsset body = m_EditorPreviewTheme.BodyFont;
            TMP_FontAsset heading = m_EditorPreviewTheme.HeadingFont;
            m_ShopBuildDialog?.ApplyLanguage(m_EditorPreviewTheme, body, language);
            m_ShopLayout?.EditorApplyPreviewLanguage(m_EditorPreviewTheme, body, language);
            m_EditorPreviewTheme.ApplyBody(m_BalanceCaption);
            m_EditorPreviewTheme.ApplyHeading(m_BalanceCurrency);
            RectTransform balanceRoot = FindBalanceRoot();
            if (balanceRoot != null)
            {
                foreach (TMP_Text text in balanceRoot.GetComponentsInChildren<TMP_Text>(true))
                {
                    if (!text.enabled || text == m_BalanceCaption || text == m_BalanceCurrency ||
                        (m_InteractionPromptGuide != null && text.transform.IsChildOf(m_InteractionPromptGuide.transform)))
                        continue;
                    m_EditorPreviewTheme.ApplyHeading(text);
                }
            }
            if (m_BuildInventory != null)
            {
                m_BuildInventory.EditorApplyPreviewLanguage(body, heading, language);
                m_BuildInventory.ApplyLanguage(m_EditorPreviewTheme, body, language);
                // 保存データを読まず、所持品なしの実UI状態でレイアウトを確認する。
                m_BuildInventory.SetEntries(System.Array.Empty<BuildInventoryHudEntry>(), -1, -1);
                if (m_InteractionPromptGuide != null)
                {
                    InputPromptDeviceStyle device = m_InteractionPromptGuide.EditorPreviewDevice;
                    bool keyboard = device == InputPromptDeviceStyle.KeyboardMouse;
                    string Glyph(string path) => m_InteractionPromptGuide.IconSet?.GetGlyphTag(path, device, false) ?? path;
                    m_BuildInventory.SetInputPrompts(
                        Glyph(keyboard ? "<Keyboard>/enter" : "<Gamepad>/buttonSouth"),
                        Glyph(keyboard ? "<Keyboard>/escape" : "<Gamepad>/buttonEast"));
                }
            }
        }

        void DisposeEditorPreviewTheme()
        {
            m_EditorPreviewTheme?.Dispose();
            m_EditorPreviewTheme = null;
        }

        void ApplyQueuedEditorPreview()
        {
            UnityEditor.EditorApplication.delayCall -= ApplyQueuedEditorPreview;
            m_EditorPreviewQueued = false;
            if (this == null || Application.isPlaying || !isActiveAndEnabled) return;
            SubscribeEditorPreview();
            SubscribeLayout();
            Canvas.ForceUpdateCanvases();
            ApplyEditorPreview();
            Canvas.ForceUpdateCanvases();
        }
#endif

        RectTransform FindBalanceRoot()
        {
            if (m_BalanceCaption == null || m_EditorPreviewHudRoots == null) return null;
            foreach (GameObject root in m_EditorPreviewHudRoots)
                if (root != null && m_BalanceCaption.transform.IsChildOf(root.transform))
                    return root.transform as RectTransform;
            return null;
        }

        static void SetBalanceVisualsVisible(RectTransform root, bool visible)
        {
            // Prefab内の階層を動かさず、操作案内を残して残高の見た目だけを切り替える。
            for (int i = 0; i < root.childCount; i++)
            {
                Transform child = root.GetChild(i);
                if (child.TryGetComponent<InteractionPromptGuideView>(out _)) continue;
                // 旧装飾の非表示を保ち、現行の有効なGraphicだけを復帰対象にする。
                if (child.name == "ContextBalanceVisuals" ||
                    (child.TryGetComponent<Graphic>(out var graphic) && graphic.enabled))
                    child.gameObject.SetActive(visible);
            }
        }

        internal static RectTransform EnsureBalanceVisuals(RectTransform root)
        {
            RectTransform visualRect = root.Find("ContextBalanceVisuals") as RectTransform;
            if (visualRect == null)
            {
                var visuals = new GameObject("ContextBalanceVisuals", typeof(RectTransform));
                visualRect = (RectTransform)visuals.transform;
                visualRect.SetParent(root, false);
                visualRect.anchorMin = Vector2.zero;
                visualRect.anchorMax = Vector2.one;
                visualRect.pivot = root.pivot;
                visualRect.offsetMin = Vector2.zero;
                visualRect.offsetMax = Vector2.zero;
            }
            // 操作案内を残し、残高カードだけを実行時と同じ単位で表示する。
            for (int i = 0; i < root.childCount;)
            {
                Transform child = root.GetChild(i);
                if (child == visualRect || child.TryGetComponent<InteractionPromptGuideView>(out _))
                {
                    i++;
                    continue;
                }
                child.SetParent(visualRect, false);
                // 移動が拒否された場合も同じ子を無限に処理しない。
                if (child.parent == root) i++;
            }
            return visualRect;
        }

        static void SetObjectsActive(GameObject[] objects, bool active)
        {
            if (objects == null) return;
            for (int i = 0; i < objects.Length; i++)
                if (objects[i] != null) objects[i].SetActive(active);
        }

        void SetRuntimeHudRootsActive()
        {
            if (m_EditorPreviewHudRoots == null) return;
            for (int i = 0; i < m_EditorPreviewHudRoots.Length; i++)
            {
                GameObject root = m_EditorPreviewHudRoots[i];
                if (root == null || IsRuntimeConditionalRoot(root)) continue;
                root.SetActive(true);
            }
        }

        bool IsRuntimeConditionalRoot(GameObject root)
        {
            if (m_RuntimeConditionalHudRoots == null) return false;
            for (int i = 0; i < m_RuntimeConditionalHudRoots.Length; i++)
                if (m_RuntimeConditionalHudRoots[i] == root) return true;
            return false;
        }

#if UNITY_EDITOR
        public void EditorAssign(
            CanvasGroup hudCanvasGroup,
            OasResponsiveLayoutManager layoutManager,
            OasShopBuildDialog shopBuildDialog,
            RectTransform locationRoot,
            TMP_Text locationText,
            TMP_Text locationOasText,
            Button menuButton,
            Button photoButton,
            Button cameraButton,
            TMP_Text menuLabel,
            TMP_Text photoLabel,
            TMP_Text cameraLabel,
            BuildInventoryHudView buildInventory,
            SideHudPanelLayout shopLayout,
            ItemSliderCtrl itemSlider,
            MinimapHud minimap,
            RectTransform serviceCardsRoot)
        {
            m_HudCanvasGroup = hudCanvasGroup;
            m_LayoutManager = layoutManager;
            m_ShopBuildDialog = shopBuildDialog;
            m_LocationRoot = locationRoot;
            m_LocationText = locationText;
            m_LocationOasText = locationOasText;
            m_MenuButton = menuButton;
            m_PhotoButton = photoButton;
            m_CameraButton = cameraButton;
            m_MenuLabel = menuLabel;
            m_PhotoLabel = photoLabel;
            m_CameraLabel = cameraLabel;
            m_BuildInventory = buildInventory;
            m_ShopLayout = shopLayout;
            m_ItemSlider = itemSlider;
            m_Minimap = minimap;
            m_ServiceCardsRoot = serviceCardsRoot;
            ApplyEditorPreview();
        }

        public void EditorAssignBalanceLabels(TMP_Text caption, TMP_Text currency)
        {
            m_BalanceCaption = caption;
            m_BalanceCurrency = currency;
        }

        public void EditorAssignInteractionPromptGuide(InteractionPromptGuideView guide)
        {
            m_InteractionPromptGuide = guide;
            ApplyEditorPreview();
        }

        public void EditorAssignPreviewRoots(GameObject[] hudRoots, GameObject[] conditionalRoots)
        {
            m_EditorPreviewHudRoots = hudRoots ?? System.Array.Empty<GameObject>();
            m_RuntimeConditionalHudRoots = conditionalRoots ?? System.Array.Empty<GameObject>();
            ApplyEditorPreview();
        }
#endif
    }
}

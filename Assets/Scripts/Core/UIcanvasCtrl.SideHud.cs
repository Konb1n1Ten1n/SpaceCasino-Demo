using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public partial class UIcanvasCtrl
{
    [Header("ショップ・スタッフルームの左HUD")]
    [SerializeField] CanvasGroup m_SideHudGroup;
    [SerializeField] RectTransform m_SideHudPanelHost;
    [SerializeField, Tooltip("ショップ専用のOAS横スライドpage host。スタッフルームは従来hostを使う")]
    RectTransform m_ShopHudPanelHost;
    [SerializeField] SideHudTab m_ShopHudTab;
    [SerializeField] SideHudTab m_MiningHudTab;
    [SerializeField] SideHudPanelLayout m_ShopSideLayout;
    [SerializeField] SideHudPanelLayout m_MiningSideLayout;

    CancellationTokenSource m_SideHudLifetime;
    int m_ServiceOpenedFrame = -1;
    bool m_ServiceWaitForNeutral;

    public bool IsSideHudPanelOpen =>
        (m_IsShowShopDialogue && m_ShopSideLayout != null && m_ShopSideLayout.IsSide) ||
        (m_IsShowMiningDialogue && m_MiningSideLayout != null && m_MiningSideLayout.IsSide) ||
        m_IsSessionHudDialogOpen;

    bool CanUseServiceDialogue(bool mining, bool fromMenu)
    {
        if (!isActiveAndEnabled || StartScene.IsAnimation ||
            onBuildMode || m_TerrainActive || IsCasinoPlaying || IsCinematicInputBlocked ||
            m_IsMovingToPlanet || m_IsNpcTalking || m_IsSaveSlotSelectOpen ||
            IsContextMenuVisible || m_IsFeedbackVisible || m_IsGiftPanelOpen ||
            m_IsHouseConfirmOpen || SpaceCasino.House.HouseMiniGameHost.IsAnyPlaying ||
            PaintableCanvas.IsAnyPainting || IsSettingOrLanguageDialogueActive()) return false;
        if (StartScene.StartDialogue != null && StartScene.StartDialogue.gameObject.activeInHierarchy)
            return false;
        if (mining && (!IsAtHomePlanet || SpaceCasino.Network.MultiplayerSession.IsGuest)) return false;
        return fromMenu || (!m_IsGameMenuVisible && !m_IsGlobalUiHidden);
    }

    public bool CanUseSideHudTab(bool mining) => CanUseServiceDialogue(mining, false);

    public bool CanUseMultiplayerHudTab()
    {
        if (!SpaceCasino.Network.MultiplayerSession.IsActive || !isActiveAndEnabled ||
            StartScene.IsAnimation || onBuildMode || m_TerrainActive || IsCasinoPlaying ||
            IsCinematicInputBlocked || m_IsMovingToPlanet || m_IsNpcTalking ||
            m_IsSaveSlotSelectOpen || IsContextMenuVisible || m_IsFeedbackVisible ||
            m_IsGiftPanelOpen || m_IsHouseConfirmOpen ||
            SpaceCasino.House.HouseMiniGameHost.IsAnyPlaying || PaintableCanvas.IsAnyPainting ||
            IsSettingOrLanguageDialogueActive() || m_IsGameMenuVisible || m_IsGlobalUiHidden ||
            m_IsTravelConfirmVisible || m_IsSessionCloseConfirmVisible)
        {
            return false;
        }

        if (StartScene.StartDialogue != null && StartScene.StartDialogue.gameObject.activeInHierarchy)
            return false;
        return true;
    }

    void StartSideHudLifetime()
    {
        if (m_SideHudGroup == null || !isActiveAndEnabled) return;
        m_SideHudLifetime?.Cancel();
        m_SideHudLifetime?.Dispose();
        m_SideHudLifetime = new CancellationTokenSource();
        WatchSideHudVisibilityAsync(m_SideHudLifetime.Token).Forget();
    }

    int SideHudAvailability => (CanUseSideHudTab(false) ? 1 : 0) | (CanUseSideHudTab(true) ? 2 : 0);
    bool MultiplayerHudAvailability => CanUseMultiplayerHudTab();

    async UniTaskVoid WatchSideHudVisibilityAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                int state = SideHudAvailability;
                bool multiplayerVisible = MultiplayerHudAvailability;
                bool panelOpen = IsSideHudPanelOpen || IsBuildInventoryHudVisible;
                bool expanded = m_ContextHudControlsExpanded;
                bool tutorialShop = TutorialShopHudRequested;
                bool shopVisible = (state & 1) != 0 && (expanded || tutorialShop) && !panelOpen;
                bool visible = panelOpen || (state != 0 && expanded) || shopVisible;
                bool tabsVisible = state != 0 && expanded && !panelOpen;
                m_SideHudGroup.alpha = visible ? 1f : 0f;
                m_SideHudGroup.interactable = visible;
                m_SideHudGroup.blocksRaycasts = visible;
                if (m_ShopHudTab?.Button != null) m_ShopHudTab.Button.gameObject.SetActive(shopVisible);
                if (m_MiningHudTab?.Button != null) m_MiningHudTab.Button.gameObject.SetActive(tabsVisible);
                m_ShopHudTab?.SetAvailable((state & 1) != 0);
                m_MiningHudTab?.SetAvailable((state & 2) != 0);
                if (state == 0) CloseHomeServiceHudImmediately();
                SetMultiplayerTabVisible(multiplayerVisible && expanded);
                if (!multiplayerVisible) CloseMultiplayerHudDialogImmediately();
                await UniTask.WaitUntil(
                    () => SideHudAvailability != state || MultiplayerHudAvailability != multiplayerVisible ||
                          (IsSideHudPanelOpen || IsBuildInventoryHudVisible) != panelOpen ||
                          m_ContextHudControlsExpanded != expanded || TutorialShopHudRequested != tutorialShop,
                    cancellationToken: ct);
            }
        }
        catch (OperationCanceledException) { }
    }

    public void BeginMultiplayerHudHover()
    {
        // 旧呼び出し元との互換性だけを残す。ダイアログはクリックと決定入力で開く。
    }

    void SetMultiplayerTabVisible(bool visible)
    {
        if (m_MultiplayerHudGroup == null) return;
        m_MultiplayerHudGroup.alpha = visible ? 1f : 0f;
        m_MultiplayerHudGroup.interactable = visible;
        m_MultiplayerHudGroup.blocksRaycasts = visible;
        m_MultiplayerHudTab?.SetAvailable(visible);
    }

    public void CancelSideHudHover()
    {
        // ホバー起動の待機処理は廃止済み。
    }

    public void OpenSideHudTab(bool mining)
    {
        CancelSideHudHover();
        if (!CanUseSideHudTab(mining)) return;
        DismissStartupStory();
        if (mining) EnterMiningDialogue().Forget();
        else EnterShopDIalogue().Forget();
    }

    bool PrepareServiceDialogue(bool mining)
    {
        bool fromMenu = m_IsGameMenuVisible;
        if (!CanUseServiceDialogue(mining, fromMenu)) return false;
        CancelSideHudHover();
        var layout = mining ? m_MiningSideLayout : m_ShopSideLayout;
        RectTransform host = mining ? m_SideHudPanelHost : m_ShopHudPanelHost;
        bool canUseSidePanel = layout != null && host != null;
        if (!fromMenu && !canUseSidePanel) return false;
        ForceHideBuildDialogue();
        CloseMultiplayerHudDialogImmediately();
        if (mining) ForceHideShopDialogue(); else ForceHideMiningDialogue();
        if (fromMenu)
        {
            if (canUseSidePanel) HideGameMenu(true, false);
            else SetGameMenuHomeVisible(false);
        }
        layout?.Configure(canUseSidePanel, host);
        if (canUseSidePanel) SetInventorySliderPanelSuppressed(true);
        m_ServiceOpenedFrame = Time.frameCount;
        m_ServiceWaitForNeutral = IsGamepadActive;
        return true;
    }

    bool ConsumeServiceOpeningInput()
    {
        if (Time.frameCount == m_ServiceOpenedFrame) return true;
        if (!m_ServiceWaitForNeutral) return false;
        if (!IsGamepadActive || ReadUiNavigationRaw(m_UiNavigateAction, true).sqrMagnitude < 0.01f)
            m_ServiceWaitForNeutral = false;
        return true;
    }

    Vector2 ServicePosition(bool mining, bool opened)
    {
        var layout = mining ? m_MiningSideLayout : m_ShopSideLayout;
        if (layout != null && layout.IsSide) return opened ? layout.OpenPosition : layout.ClosedPosition;
        if (mining) return opened ? m_MiningGroup.MiningDialogueTargetPosition : m_MiningGroup.MiningDialogueStartPosition;
        return opened ? m_ShopGroup.ShopDialogueTargetPosition : m_ShopGroup.ShopDialogueStartPosition;
    }

    void UpdateServiceTutorialSuppression()
    {
        m_TutorialQuestCtrl?.SetSuppressedByMenu(m_IsGameMenuVisible);
    }

    void AnimateServiceDialogueClosed(bool mining)
    {
        var panel = mining ? m_MiningGroup.MiningDialogueParent : m_ShopGroup.ShopDialogueParent;
        var layout = mining ? m_MiningSideLayout : m_ShopSideLayout;
        if (panel == null) return;
        panel.DOKill();
        panel.DOAnchorPos(ServicePosition(mining, false), mining ? m_MiningGroup.MiningDialogueOpenDelay : m_ShopGroup.ShopDialogueOpenDelay)
            .SetEase(Ease.OutQuad).SetLink(panel.gameObject)
            .OnComplete(() =>
            {
                SetDialogueRectMasksEnabled(panel, false);
                layout?.RestoreMenu();
            });
    }

    public void CloseSideHudPanel()
    {
        CancelSideHudHover();
        if (IsSideHudPanelOpen) TryCloseGameplayMenuUiWithAnimation();
    }

    void CloseSideHudImmediately()
    {
        CancelSideHudHover();
        CloseMultiplayerHudDialogImmediately();
        CloseHomeServiceHudImmediately();
    }

    void CloseHomeServiceHudImmediately()
    {
        bool hadSidePanel = (m_ShopSideLayout != null && m_ShopSideLayout.IsSide) ||
                            (m_MiningSideLayout != null && m_MiningSideLayout.IsSide);
        if (m_ShopSideLayout != null && m_ShopSideLayout.IsSide)
        {
            CloseShopDialogue(false);
            m_ShopGroup.ShopDialogueParent.DOKill();
            SetDialogueRectMasksEnabled(m_ShopGroup.ShopDialogueParent, false);
            m_ShopSideLayout.RestoreMenu();
            m_ShopGroup.ShopDialogueParent.anchoredPosition = m_ShopGroup.ShopDialogueStartPosition;
        }
        if (m_MiningSideLayout != null && m_MiningSideLayout.IsSide)
        {
            CloseMiningDialogue(false);
            m_MiningGroup.MiningDialogueParent.DOKill();
            SetDialogueRectMasksEnabled(m_MiningGroup.MiningDialogueParent, false);
            m_MiningSideLayout.RestoreMenu();
            m_MiningGroup.MiningDialogueParent.anchoredPosition = m_MiningGroup.MiningDialogueStartPosition;
        }
        UpdateServiceTutorialSuppression();
        if (hadSidePanel) RefreshGameplayMenuUiInputLock();
    }

    void StopSideHudLifetime()
    {
        m_SideHudLifetime?.Cancel();
        m_SideHudLifetime?.Dispose();
        m_SideHudLifetime = null;
        CloseSideHudImmediately();
    }

    void ScrollSideHudDetails()
    {
        if (!IsGamepadActive || !IsSideHudPanelOpen) return;
        if (m_IsSessionHudDialogOpen)
        {
            ScrollSideHudRect(m_SessionMemberScroll);
            return;
        }
        var layout = m_IsShowShopDialogue ? m_ShopSideLayout : m_MiningSideLayout;
        if (layout == null) return;
        ScrollSideHudRect(layout.DetailScroll);
    }

    void ScrollSideHudRect(ScrollRect scroll)
    {
        if (scroll == null || scroll.content == null || scroll.viewport == null) return;
        float overflow = scroll.content.rect.height - scroll.viewport.rect.height;
        if (overflow <= 0) return;
        float input = ReadUiNavigationRaw(m_UiSecondaryNavigateAction, false).y;
        scroll.verticalNormalizedPosition = Mathf.Clamp01(scroll.verticalNormalizedPosition + input * 450f * Time.unscaledDeltaTime / overflow);
    }
}

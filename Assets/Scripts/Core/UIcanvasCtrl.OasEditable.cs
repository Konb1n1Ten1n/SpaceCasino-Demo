using SpaceCasino.UI.OasEditable;
using Cysharp.Threading.Tasks;
using UnityEngine;

public partial class UIcanvasCtrl
{
    [Header("保存済みOASゲームHUD")]
    [SerializeField, Tooltip("Assets/Prefabs/UI/OasGameHud.prefabのScene instance。実行時生成fallbackは行わない")]
    OasGameHudView m_OasGameHudView;

    OasResponsiveLayoutManager m_OasResponsiveLayout;
    OasShopBuildDialog m_OasShopBuildDialog;
    bool m_OasEditableHudWarned;

    void BindOasEditableHud()
    {
        if (m_OasGameHudView == null)
        {
            if (!m_OasEditableHudWarned)
            {
                m_OasEditableHudWarned = true;
                Debug.LogError("[OAS HUD] OasGameHudViewが未割当です。OasGameHudAuthoringでScene instanceを構築してください。", this);
            }
            return;
        }

        m_OasGameHudView.BindRuntime(this);
        m_OasResponsiveLayout = m_OasGameHudView.LayoutManager;
        m_OasShopBuildDialog = m_OasGameHudView.ShopBuildDialog;
        BindInteractionPromptGuide(m_OasGameHudView.InteractionPromptGuide);
        m_MockBHudRoot = m_OasGameHudView.gameObject;
        m_MockBHudCanvasGroup = m_OasGameHudView.HudCanvasGroup;
        m_MockBLocationRoot = m_OasGameHudView.LocationRoot;
        m_MockBLocationText = m_OasGameHudView.LocationText;
        m_MockBLocationOasText = m_OasGameHudView.LocationOasText;
        m_MockBMenuButton = m_OasGameHudView.MenuButton;
        m_MockBPhotoButton = m_OasGameHudView.PhotoButton;
        m_MockBCameraButton = m_OasGameHudView.CameraButton;
        m_MockBMenuLabel = m_OasGameHudView.MenuLabel;
        m_MockBPhotoLabel = m_OasGameHudView.PhotoLabel;
        m_MockBCameraLabel = m_OasGameHudView.CameraLabel;
        m_MockBBalanceCaption = m_OasGameHudView.BalanceCaption;
        m_MockBBalanceCurrency = m_OasGameHudView.BalanceCurrency;
        m_InventoryHudView = m_OasGameHudView.BuildInventory;
        if (m_OasGameHudView.ItemSlider != null) m_ItemSliderCtrl = m_OasGameHudView.ItemSlider;

        BindOasButton(m_MockBMenuButton, OnClickGameMenuButton);
        BindOasButton(m_MockBPhotoButton, CaptureGameScreenshot);
        BindOasButton(m_MockBCameraButton, SwitchToCamera_Event);

        if (m_OasShopBuildDialog != null)
        {
            m_OasShopBuildDialog.PageRequested -= OnOasCataloguePageRequested;
            m_OasShopBuildDialog.PageRequested += OnOasCataloguePageRequested;
            m_OasShopBuildDialog.CloseRequested -= OnOasCatalogueCloseRequested;
            m_OasShopBuildDialog.CloseRequested += OnOasCatalogueCloseRequested;
        }
    }

    static void BindOasButton(UnityEngine.UI.Button button, UnityEngine.Events.UnityAction action)
    {
        if (button == null || action == null) return;
        button.onClick.RemoveListener(action);
        button.onClick.AddListener(action);
    }

    void OnOasCataloguePageRequested(OasCataloguePage page)
    {
        // 店のタブ経由でも、現在の惑星の建築禁止を迂回させない。
        if (page == OasCataloguePage.Build && IsBuildModeBlocked) return;
        if (m_ShopPurchaseConfirmOpen || m_InventoryHudView?.IsConfirmationVisible == true)
            return;

        if (page == OasCataloguePage.Shop)
        {
            if (m_IsShowShopDialogue) return;
            if (!m_IsShowBuildDialogue)
            {
                EnterShopDIalogue().Forget();
                return;
            }
            SwitchOasBuildToShop();
            return;
        }

        if (m_IsShowBuildDialogue) return;
        if (!m_IsShowShopDialogue)
        {
            EnterBuildDialogue_Event();
            return;
        }
        SwitchOasShopToBuild();
    }

    void SwitchOasBuildToShop()
    {
        m_BuildDialogueCts?.Cancel();
        m_IsShowBuildDialogue = false;
        m_InventoryHudView?.SetBuildLogicalVisible(false);

        if (m_ShopSideLayout != null && m_OasShopBuildDialog?.ShopPageHost != null)
            m_ShopSideLayout.Configure(true, m_OasShopBuildDialog.ShopPageHost);

        m_IsShowShopDialogue = true;
        m_OasShopBuildDialog?.SetVisible(true);
        InitializeShopPurchaseDestination();
        ApplyShopStateToUI();
        StartShopRefreshDisplay();
        UpdateShopPurchaseShortcutPresentation();
        m_OasShopBuildDialog?.RequestPage(OasCataloguePage.Shop);
        InvalidateNavigationTargetCache();
        RefreshGameplayMenuUiInputLock();
    }

    void SwitchOasShopToBuild()
    {
        if (IsBuildModeBlocked) return;
        StopShopRefreshDisplay();
        RestoreShopPurchaseShortcutPresentation();
        m_IsShowShopDialogue = false;
        m_IsShowBuildDialogue = true;
        m_OasShopBuildDialog?.SetVisible(true);
        ShowBuildInventoryHud();
        m_OasShopBuildDialog?.RequestPage(OasCataloguePage.Build);
        InvalidateNavigationTargetCache();
        RefreshGameplayMenuUiInputLock();
    }

    void OnOasCatalogueCloseRequested()
    {
        if (m_InventoryHudView?.IsConfirmationVisible == true)
        {
            TryCancelInventoryHudConfirmation();
            return;
        }
        if (m_IsShowShopDialogue) CloseShopDialogue();
        else if (m_IsShowBuildDialogue) CloseBuildDialogue();
    }

    void SetOasConfirmationActive(bool active)
    {
        m_OasShopBuildDialog?.SetConfirmationActive(active);
    }

    void RequestOasLayout()
    {
        m_OasResponsiveLayout?.RequestLayout();
    }

    void ShowOasCataloguePage(bool shop, bool animate)
    {
        if (m_OasShopBuildDialog == null) return;
        m_OasShopBuildDialog.SetBuildAllowed(!IsBuildModeBlocked);
        m_OasShopBuildDialog.SetVisible(true);
        m_OasShopBuildDialog.RequestPage(
            shop ? OasCataloguePage.Shop : OasCataloguePage.Build,
            animate);
    }
}

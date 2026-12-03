using SpaceCasino.UI;
using SpaceCasino.UI.OasEditable;
using TextImport;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

public partial class UIcanvasCtrl
{
    const float ContextLocationSeconds = 3f;
    const float ContextBalanceSeconds = 4f;

    Button m_ContextControlsButton;
    Button m_ContextMapButton;
    RectTransform m_ContextBalanceVisualRoot;
    Graphic m_ContextBalanceRootGraphic;
    bool m_ContextBalanceRootGraphicInitiallyEnabled;
    bool m_ContextHudControlsExpanded;
    bool m_ContextHudMapRequested;
    bool m_ContextHudArrivalPending;
    string m_ContextHudLastLocation;
    float m_ContextHudLocationUntil;
    float m_ContextHudBalanceUntil;

    internal bool CanOpenExplorationItemSlider =>
        CanShowMockBTopHud() && !onBuildMode && !m_TerrainActive &&
        !IsInventoryHudInputBlocked && !IsSideHudPanelOpen &&
        !IsCameraControlBlockedByUi && !IsContextMenuVisible &&
        !m_IsRadialMenuVisible;

    public bool IsContextMapRequested => m_ContextHudMapRequested &&
        CanShowMockBTopHud() && !onBuildMode && !m_TerrainActive;

    void UpdateContextHud()
    {
        bool inPlay = SaveManager.Instance?.IsPlaySessionActive == true && !IsTitleScreenActive;
        if (!inPlay)
        {
            m_ContextHudLastLocation = null;
            m_ContextHudArrivalPending = false;
            CloseContextHudOverlays();
        }
        else if (m_IsMovingToPlanet)
        {
            m_ContextHudArrivalPending = true;
            CloseContextHudOverlays();
        }
        else
        {
            if (!CanShowMockBTopHud() || IsCinematicInputBlocked || onBuildMode || m_TerrainActive ||
                IsBuildInventoryHudVisible || IsSideHudPanelOpen)
                CloseContextHudOverlays();
            string location = ResolveMockBLocationText();
            if (m_ContextHudArrivalPending || m_ContextHudLastLocation != location)
            {
                m_ContextHudLastLocation = location;
                m_ContextHudLocationUntil = Time.unscaledTime + ContextLocationSeconds;
                m_ContextHudArrivalPending = false;
            }
        }

        ApplyContextHudVisibility();
    }

    void ApplyContextHudVisibility()
    {
        bool topHudVisible = CanShowMockBTopHud();
        RefreshGameToolbelt(topHudVisible);
        SetContextObjectActive(m_MockBLocationRoot != null ? m_MockBLocationRoot.gameObject : null,
            topHudVisible);
        SetContextObjectActive(m_MockBMenuButton != null ? m_MockBMenuButton.gameObject : null, false);
        bool extraActions = topHudVisible && m_ContextHudControlsExpanded;
        SetContextObjectActive(m_MockBPhotoButton != null ? m_MockBPhotoButton.gameObject : null, extraActions);
        SetContextObjectActive(m_MockBCameraButton != null ? m_MockBCameraButton.gameObject : null, extraActions);

        // カジノ卓の所持チップは、通常HUDが退避していても判断材料として残す。
        bool balanceVisible = IsCasinoPlaying || topHudVisible ||
            (topHudVisible && !IsCinematicInputBlocked &&
             (Time.unscaledTime < m_ContextHudBalanceUntil ||
                               m_IsShowShopDialogue || m_IsShowMiningDialogue ||
                               IsSideHudPanelOpen || IsBuildInventoryHudVisible || onBuildMode));
        SetContextBalanceVisible(balanceVisible);
    }

    void SetContextBalanceVisible(bool visible)
    {
        if (m_ChipsHudCanvasGroup == null ||
            !(m_ChipsHudCanvasGroup.transform is RectTransform root)) return;

        if (m_ContextBalanceVisualRoot == null || m_ContextBalanceVisualRoot.parent != root)
        {
            m_ContextBalanceVisualRoot = OasGameHudView.EnsureBalanceVisuals(root);
            root.TryGetComponent(out m_ContextBalanceRootGraphic);
            m_ContextBalanceRootGraphicInitiallyEnabled = m_ContextBalanceRootGraphic != null &&
                                                          m_ContextBalanceRootGraphic.enabled;
        }

        if (!root.gameObject.activeSelf) root.gameObject.SetActive(true);
        if (m_ContextBalanceRootGraphic != null)
            m_ContextBalanceRootGraphic.enabled = visible && m_ContextBalanceRootGraphicInitiallyEnabled;
        SetContextObjectActive(m_ContextBalanceVisualRoot.gameObject, visible);
        if (visible) DroneCameraFilterCtrl.RegisterUiExclusion(root, 3f);
        else DroneCameraFilterCtrl.UnregisterUiExclusion(root);
    }

    static void SetContextObjectActive(GameObject target, bool active)
    {
        if (target != null && target.activeSelf != active) target.SetActive(active);
    }

    void NotifyContextHudChipChanged()
    {
        m_ContextHudBalanceUntil = Time.unscaledTime + ContextBalanceSeconds;
        ApplyContextHudVisibility();
    }

    void CloseContextHudOverlays()
    {
        if (!m_ContextHudControlsExpanded && !m_ContextHudMapRequested) return;
        m_ContextHudControlsExpanded = false;
        m_ContextHudMapRequested = false;
        InvalidateInteractionPromptGuide();
    }

    bool HandleContextHudPriorityInput()
    {
        if ((m_ContextHudControlsExpanded || m_ContextHudMapRequested) &&
            m_CancelAction?.WasPressedThisFrame() == true)
        {
            CloseContextHudOverlays();
            return true;
        }

        if (Keyboard.current?.mKey.wasPressedThisFrame != true ||
            !CanShowMockBTopHud() || onBuildMode || m_TerrainActive ||
            IsCameraControlBlockedByUi ||
            SaveManager.Instance?.GetSettings()?.MinimapVisible == false)
            return false;

        m_ContextHudControlsExpanded = false;
        m_ContextHudMapRequested = !m_ContextHudMapRequested;
        InvalidateInteractionPromptGuide();
        return true;
    }

    void EnsureContextHudMenuButtons()
    {
        if (m_GameMenu?.HomeGroup == null || m_GameMenu.SettingButton == null) return;
        if (m_ContextControlsButton == null)
        {
            m_ContextControlsButton = CreateTutorialMenuButton("OAS_Controls", 800f);
            ((RectTransform)m_ContextControlsButton.transform).sizeDelta = new Vector2(200f, 58f);
            m_ContextControlsButton.onClick.AddListener(() =>
            {
                if (IsMultiplayerConnectionTransitionBusy) return;
                HideGameMenu(true);
                m_ContextHudMapRequested = false;
                m_ContextHudControlsExpanded = true;
                InvalidateInteractionPromptGuide();
            });
        }
        if (m_ContextMapButton == null)
        {
            m_ContextMapButton = CreateTutorialMenuButton("OAS_Map", 535f);
            ((RectTransform)m_ContextMapButton.transform).sizeDelta = new Vector2(200f, 58f);
            m_ContextMapButton.onClick.AddListener(() =>
            {
                if (IsMultiplayerConnectionTransitionBusy ||
                    SaveManager.Instance?.GetSettings()?.MinimapVisible == false) return;
                HideGameMenu(true);
                m_ContextHudControlsExpanded = false;
                m_ContextHudMapRequested = true;
                InvalidateInteractionPromptGuide();
            });
        }
        m_ContextControlsButton.interactable = HasSavedInteractionPromptGuide;
        m_ContextMapButton.interactable = SaveManager.Instance?.GetSettings()?.MinimapVisible != false;
        SetTutorialButtonLabel(m_ContextControlsButton, ContextControlsLabel(m_CurrentLanguage));
        SetTutorialButtonLabel(m_ContextMapButton, ContextMapLabel(m_CurrentLanguage));
    }

    static string ContextControlsLabel(LocalizationLanguage language) => language switch
    {
        LocalizationLanguage.EN => "CONTROLS",
        LocalizationLanguage.CN => "操作说明",
        LocalizationLanguage.RU => "УПРАВЛЕНИЕ",
        LocalizationLanguage.KO => "조작 안내",
        _ => "操作一覧",
    };

    static string ContextMapLabel(LocalizationLanguage language) => language switch
    {
        LocalizationLanguage.EN => "MAP",
        LocalizationLanguage.CN => "地图",
        LocalizationLanguage.RU => "КАРТА",
        LocalizationLanguage.KO => "지도",
        _ => "地図",
    };
}

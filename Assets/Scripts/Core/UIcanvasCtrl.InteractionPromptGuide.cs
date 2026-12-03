using SpaceCasino.UI;
using TextImport;
using UnityEngine;
using UnityEngine.InputSystem;

public partial class UIcanvasCtrl
{
    InteractionPromptGuideView m_InteractionPromptGuideView;
    string m_InteractionGuideContextLabel;
    GameObject m_InteractionGuideContextTarget;
    InputAction m_InteractionGuideContextAction;
    string m_InteractionGuideSelectionName;
    GameObject m_InteractionGuideSelectionTarget;
    bool m_InteractionGuideDirty = true;
    bool m_InteractionGuideWasVisible;
    bool m_InteractionGuideLastCameraControl;
    LocalizationLanguage m_InteractionGuideLastLanguage;
    InputPromptDeviceStyle m_InteractionGuideLastStyle;
    int m_InteractionGuideBindingFingerprint;

    string m_InteractionGuideContextKeys;
    string m_InteractionGuideSelectionKeys;
    string m_InteractionGuideAscentKeys;
    string m_InteractionGuideDescentKeys;
    string m_InteractionGuideCursorKeys;
    string m_InteractionGuideRadialKeys;
    string m_InteractionGuideMenuKeys;
    string m_InteractionGuideSystemMenuKeys;

    bool HasSavedInteractionPromptGuide =>
        m_InteractionPromptGuideView != null && m_InteractionPromptGuideView.IsRuntimeReady;

    public bool IsInteractionPromptContextVisible =>
        HasSavedInteractionPromptGuide
            ? !string.IsNullOrEmpty(m_InteractionGuideContextLabel) && IsInteractionGuideContextUsable()
            : m_InteractionPromptRoot != null
                ? m_InteractionPromptRoot.activeSelf
                : InteractionPrompt != null && InteractionPrompt.gameObject.activeSelf;

    bool IsInteractionGuideContextUsable()
    {
        if (!m_OnCasinoScene && !IsCasinoPlazaModeActive) return true;
        return CameraManager.Instance?.Casino_MainCameraCtrl?.IsCameraControlEnabled == true;
    }

    void BindInteractionPromptGuide(InteractionPromptGuideView view)
    {
        m_InteractionPromptGuideView = view;
        m_InteractionGuideDirty = true;
        RefreshInteractionPromptGuide();
    }

    void SetInteractionPromptGuideContext(string label, GameObject target, InputAction action)
    {
        if (!HasSavedInteractionPromptGuide) return;
        if (m_InteractionGuideContextLabel == label &&
            m_InteractionGuideContextTarget == target &&
            m_InteractionGuideContextAction == action) return;
        m_InteractionGuideContextLabel = label;
        m_InteractionGuideContextTarget = target;
        m_InteractionGuideContextAction = action;
        m_InteractionGuideDirty = true;
        RefreshInteractionPromptGuide();
    }

    void ClearInteractionPromptGuideContext()
    {
        if (string.IsNullOrEmpty(m_InteractionGuideContextLabel) &&
            m_InteractionGuideContextTarget == null &&
            m_InteractionGuideContextAction == null) return;
        m_InteractionGuideContextLabel = string.Empty;
        m_InteractionGuideContextTarget = null;
        m_InteractionGuideContextAction = null;
        m_InteractionGuideDirty = true;
        RefreshInteractionPromptGuide();
    }

    void RefreshInteractionPromptGuide()
    {
        if (!HasSavedInteractionPromptGuide) return;

        bool useCasinoCamera = m_OnCasinoScene || IsCasinoPlazaModeActive;
        Casino_CameraMoveCtrl casinoCamera = CameraManager.Instance?.Casino_MainCameraCtrl;
        bool hasCamera = useCasinoCamera
            ? casinoCamera != null && casinoCamera.isActiveAndEnabled
            : m_Home_CameraMoveCtrl != null && m_Home_CameraMoveCtrl.isActiveAndEnabled;
        bool cameraControlEnabled = useCasinoCamera
            ? casinoCamera != null && casinoCamera.IsCameraControlEnabled
            : m_Home_CameraMoveCtrl != null && m_Home_CameraMoveCtrl.IsCameraControlEnabled;

        bool visible = hasCamera &&
                       !IsTitleScreenActive &&
                       !StartScene.IsAnimation &&
                       !IsCinematicInputBlocked &&
                       !IsCasinoPlazaModeActive &&
                       !(useCasinoCamera && casinoCamera != null && casinoCamera.InteractionFixedCamera) &&
                       !m_IsNpcTalking &&
                       !IsCameraControlBlockedByUi &&
                       !onBuildMode &&
                       !m_IsMovingExistingObject &&
                       !onOverviewMode &&
                       !IsCasinoPlaying &&
                       !m_IsRadialMenuVisible &&
                       !PaintableCanvas.IsAnyPainting &&
                       !SpaceCasino.House.HouseMiniGameHost.IsAnyPlaying;

        if (!visible)
        {
            // PrefabのEdit ModeプレビューがactiveのままPlayへ入っても、初回bindで必ず閉じる。
            m_InteractionGuideWasVisible = false;
            m_InteractionPromptGuideView.Hide();
            return;
        }

        ResolveInteractionGuideSelection(useCasinoCamera);

        InputDevice promptDevice = ResolveInteractionPromptDevice();
        InputPromptDeviceStyle style = InputPromptBindingResolver.DetectDeviceStyle(promptDevice);
        InputAction interactAction = m_InteractionGuideContextAction ??
                                     (useCasinoCamera ? casinoCamera?.CameraClickAction : m_InteractAction);
        InputAction selectAction = m_ContextMenuAction;
        bool altitudeControlAvailable = !useCasinoCamera &&
                                        m_Home_CameraMoveCtrl != null &&
                                        m_Home_CameraMoveCtrl.IsAltitudeControlAvailable;
        InputAction zoomOutAction = altitudeControlAvailable ? GetZoomOutAction() : null;
        InputAction zoomInAction = altitudeControlAvailable ? GetZoomInAction() : null;
        InputAction cameraClickAction = useCasinoCamera
            ? casinoCamera?.CameraClickAction
            : m_Home_CameraMoveCtrl?.CameraClickAction;
        InputAction cursorAction = cameraControlEnabled ? GetDisableCameraAction() :
            Cursor.visible ? cameraClickAction : null;
        InputAction radialAction = style == InputPromptDeviceStyle.KeyboardMouse
            ? m_RadialMenuKeyboardMouseAction
            : GetDisableCameraAction();
        InputAction menuAction = m_GameplayMenuAction;
        InputAction systemMenuAction = m_ContextHudControlsExpanded || CanDisplayInGameSettingMenu()
            ? Fixed?.SettingSet?.ShowSettingAction
            : null;

        int bindingFingerprint = CombineInteractionGuideFingerprints(style,
            interactAction, selectAction, zoomOutAction, zoomInAction, cursorAction, radialAction, menuAction,
            systemMenuAction);
        bool presentationChanged = m_InteractionGuideDirty ||
                                   !m_InteractionGuideWasVisible ||
                                   m_InteractionGuideLastCameraControl != cameraControlEnabled ||
                                   m_InteractionGuideLastLanguage != m_CurrentLanguage ||
                                   m_InteractionGuideLastStyle != style ||
                                   m_InteractionGuideBindingFingerprint != bindingFingerprint;
        if (!presentationChanged) return;

        InputPromptIconSetSO iconSet = m_InteractionPromptGuideView.IconSet ?? m_InputPromptIconSet;
        m_InteractionGuideContextKeys = InputPromptBindingResolver.Resolve(
            interactAction, style, iconSet, activeDevice: promptDevice);
        m_InteractionGuideSelectionKeys = InputPromptBindingResolver.Resolve(
            selectAction, style, iconSet, activeDevice: promptDevice);
        m_InteractionGuideAscentKeys = cameraControlEnabled && altitudeControlAvailable
            ? InputPromptBindingResolver.Resolve(zoomOutAction, style, iconSet, activeDevice: promptDevice)
            : string.Empty;
        m_InteractionGuideDescentKeys = cameraControlEnabled && altitudeControlAvailable
            ? InputPromptBindingResolver.Resolve(zoomInAction, style, iconSet, activeDevice: promptDevice)
            : string.Empty;
        m_InteractionGuideCursorKeys = style == InputPromptDeviceStyle.KeyboardMouse
            ? InputPromptBindingResolver.Resolve(cursorAction, style, iconSet, activeDevice: promptDevice)
            : string.Empty;
        m_InteractionGuideRadialKeys = InputPromptBindingResolver.Resolve(
            radialAction, style, iconSet, activeDevice: promptDevice);
        m_InteractionGuideMenuKeys = InputPromptBindingResolver.Resolve(
            menuAction, style, iconSet, activeDevice: promptDevice);
        m_InteractionGuideSystemMenuKeys = InputPromptBindingResolver.Resolve(
            systemMenuAction, style, iconSet, activeDevice: promptDevice);

        m_InteractionPromptGuideView.Apply(new InteractionPromptGuidePresentation
        {
            Visible = true,
            Language = m_CurrentLanguage,
            ContextKeys = m_InteractionGuideContextKeys,
            ContextLabel = IsInteractionGuideContextUsable()
                ? m_InteractionGuideContextLabel
                : string.Empty,
            SelectionKeys = m_InteractionGuideSelectionKeys,
            SelectionTargetName = m_InteractionGuideSelectionName,
            AscentKeys = m_InteractionGuideAscentKeys,
            DescentKeys = m_InteractionGuideDescentKeys,
            CursorKeys = m_InteractionGuideCursorKeys,
            CameraControlEnabled = cameraControlEnabled,
            RadialKeys = m_InteractionGuideRadialKeys,
            MenuKeys = m_InteractionGuideMenuKeys,
            SystemMenuKeys = m_InteractionGuideSystemMenuKeys,
            Expanded = m_ContextHudControlsExpanded,
        });

        m_InteractionGuideDirty = false;
        m_InteractionGuideWasVisible = true;
        m_InteractionGuideLastCameraControl = cameraControlEnabled;
        m_InteractionGuideLastLanguage = m_CurrentLanguage;
        m_InteractionGuideLastStyle = style;
        m_InteractionGuideBindingFingerprint = bindingFingerprint;
    }

    void ResolveInteractionGuideSelection(bool useCasinoCamera)
    {
        GameObject target = null;
        string displayName = string.Empty;

        if (!useCasinoCamera && m_IsContextMenuEnabled && !ShouldBlockBuildContextMenuInput() && m_MainCamera != null)
        {
            bool useCursorPosition = Cursor.visible && m_LastUiInputUsesPointer;
            Vector2 screenPosition = ReadWorldInteractionScreenPosition();
            if (!useCursorPosition || !IsPointerOverUi(screenPosition))
            {
                Ray ray = m_MainCamera.ScreenPointToRay(screenPosition);
                if (TryFindBuildObjectUnderRayByJudgeBox(ray, out GameObject selected, out PlacedObjectMarker marker) &&
                    marker != null &&
                    (string.IsNullOrEmpty(m_InteractionGuideContextLabel) ||
                     (m_InteractionGuideContextTarget != null &&
                      IsSameInteractionGuideTarget(selected, m_InteractionGuideContextTarget))))
                {
                    target = selected;
                    BuildObjectData data = SaveManager.Instance?.GetBuildDataByDataIndex(marker.DataIndex);
                    displayName = data?.BuildObjNameText?.GetText(m_CurrentLanguage);
                    if (string.IsNullOrEmpty(displayName)) displayName = selected.name;
                }
            }
        }

        if (target == m_InteractionGuideSelectionTarget && displayName == m_InteractionGuideSelectionName) return;
        m_InteractionGuideSelectionTarget = target;
        m_InteractionGuideSelectionName = displayName;
        m_InteractionGuideDirty = true;
    }

    InputPromptDeviceStyle ResolveInteractionPromptDeviceStyle()
    {
        return InputPromptBindingResolver.DetectDeviceStyle(ResolveInteractionPromptDevice());
    }

    InputDevice ResolveInteractionPromptDevice()
    {
        if (IsKeyboardMouseActive || !IsGamepadActive)
        {
            if (m_LastInputDevice is Keyboard || m_LastInputDevice is Mouse || m_LastInputDevice is Pointer)
                return m_LastInputDevice;
            return Keyboard.current ?? (InputDevice)Mouse.current;
        }

        if (m_LastInputDevice != null && m_LastInputDevice.added)
            return m_LastInputDevice;

        // 使用中だったパッドが切断された場合は、接続済みの別パッドへ即座に表示を移す。
        // 代替が無ければ、切断済みデバイスの機種表示を残さずKBMへ戻す。
        for (int i = InputSystem.devices.Count - 1; i >= 0; i--)
        {
            InputDevice device = InputSystem.devices[i];
            if (device.added && IsGameControllerLikeDevice(device))
                return device;
        }

        return Keyboard.current ?? (InputDevice)Mouse.current;
    }

    void InvalidateInteractionPromptGuide()
    {
        m_InteractionGuideDirty = true;
    }

    static bool IsSameInteractionGuideTarget(GameObject first, GameObject second)
    {
        if (first == null || second == null) return false;
        return first == second ||
               first.transform.IsChildOf(second.transform) ||
               second.transform.IsChildOf(first.transform);
    }

    static int CombineInteractionGuideFingerprints(
        InputPromptDeviceStyle style,
        InputAction first,
        InputAction second,
        InputAction third,
        InputAction fourth,
        InputAction fifth,
        InputAction sixth,
        InputAction seventh,
        InputAction eighth)
    {
        unchecked
        {
            int hash = 17;
            hash = hash * 31 + InputPromptBindingResolver.ComputeFingerprint(first, style);
            hash = hash * 31 + InputPromptBindingResolver.ComputeFingerprint(second, style);
            hash = hash * 31 + InputPromptBindingResolver.ComputeFingerprint(third, style);
            hash = hash * 31 + InputPromptBindingResolver.ComputeFingerprint(fourth, style);
            hash = hash * 31 + InputPromptBindingResolver.ComputeFingerprint(fifth, style);
            hash = hash * 31 + InputPromptBindingResolver.ComputeFingerprint(sixth, style);
            hash = hash * 31 + InputPromptBindingResolver.ComputeFingerprint(seventh, style);
            hash = hash * 31 + InputPromptBindingResolver.ComputeFingerprint(eighth, style);
            return hash;
        }
    }
}

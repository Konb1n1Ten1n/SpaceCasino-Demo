using Cysharp.Threading.Tasks;
using DG.Tweening;
using System;
using System.Collections.Generic;
using System.Threading;
using SpaceCasino.UI;
using TextImport;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Sequence = DG.Tweening.Sequence;

public partial class UIcanvasCtrl : MonoBehaviour
{
    enum KeyboardMouseRadialOwner
    {
        None,
        Home,
        Casino
    }

    InputAction m_UiTabAction;
    InputAction m_GameplayMenuAction;
    InputAction m_RadialMenuKeyboardMouseAction;
    KeyboardMouseRadialOwner m_KeyboardMouseRadialOwner;
    bool m_RestoreSettingActionAfterRadialCancel;
    InputDevice m_LastPointerInteractionDevice;
    Vector2 m_LastPointerInteractionPosition;
    int m_LastPointerInteractionFrame = -1;

    KeyBindingController EnsureKeyBindingController()
    {
        EnsureTerrainKeyBindingSettings();
        if (m_KeyBindingCts == null)
            m_KeyBindingCts = new CancellationTokenSource();

        if (m_KeyBindingCtrl == null)
            m_KeyBindingCtrl = new KeyBindingController(
                this,
                StartScene,
                Fixed != null ? Fixed.SettingSet : null,
                m_KeyBindingCts.Token,
                m_KeyBindingConflictColor,
                m_KeyBindingDefaultColor);

        return m_KeyBindingCtrl;
    }

    void HandleGlobalHotkeys()
    {
        // カジノゲーム中は UI 表示切り替え(F11) を無効化する（HUD を強制非表示のまま維持する）。
        // スクリーンショットはゲーム中も撮れるよう従来どおり有効にする。
        if (!IsCasinoPlaying &&
            m_ToggleUiVisibilityAction != null && m_ToggleUiVisibilityAction.WasPressedThisFrame())
            ToggleGlobalUiVisibility();

        if (m_ScreenshotAction != null && m_ScreenshotAction.WasPressedThisFrame())
            CaptureGameScreenshot();

        // フィードバック送信ウィンドウ（既定 F8）。
        // 本文入力中も閉じられるよう、開いている間もキーを受け付ける。
        if (m_FeedbackAction != null && m_FeedbackAction.WasPressedThisFrame())
            ToggleFeedbackDialogFromHotkey();

        if (m_GameplayMenuAction != null && m_GameplayMenuAction.WasPressedThisFrame())
            ToggleGameplayMenuFromHotkey();

        RefreshHudGameplayMenuKeyText();
    }

    void RefreshHudGameplayMenuKeyText()
    {
        if (m_HudGameplayMenuKeyText == null || m_GameplayMenuAction == null ||
            m_GameplayMenuAction.bindings.Count == 0) return;

        string path = m_GameplayMenuAction.bindings[0].effectivePath;
        string display = string.IsNullOrEmpty(path) ? string.Empty :
            InputControlPath.ToHumanReadableString(path, InputControlPath.HumanReadableStringOptions.OmitDevice);
        if (display?.Length == 1) display = display.ToUpperInvariant();
        if (m_HudGameplayMenuKeyText.text != display)
            m_HudGameplayMenuKeyText.text = display;
    }

    /// <summary>
    /// 演出（惑星間移動・タイトル↔惑星の遷移）の間、プレイヤー操作を全面的に止める。
    /// ・Update() 側の入力処理は IsCinematicInputBlocked で丸ごと飛ばす
    /// ・UIのクリック／ゲームパッドのUI操作は EventSystem を止めて塞ぐ
    ///
    /// ⚠️ 必ず try/finally の finally で <see cref="EndCinematicInputBlock"/> と対にすること。
    ///    演出が例外で中断したときにブロックが残ると、操作不能のまま復帰できなくなる。
    /// </summary>
    void BeginCinematicInputBlock()
    {
        m_CinematicInputBlockDepth++;
        if (m_CinematicInputBlockDepth > 1) return;   // 入れ子の内側では何もしない

        // 対象判定が停止する前に、遷移前の案内と照準アイコンを解除する。
        HideInteractionPrompt();

        // ⚠️ enabled = false にすると Unity は EventSystem.current を null にする。
        //    解除時に current から引き直すと対象を見失うため、ここで掴んだインスタンスを保持しておく。
        EventSystem eventSystem = EventSystem.current;
        m_CinematicBlockDisabledEventSystem = null;
        if (eventSystem != null && eventSystem.enabled)
        {
            // 選択状態を残したまま止めるとホバーが焼き付くため、先に選択を外す
            eventSystem.SetSelectedGameObject(null);
            eventSystem.enabled = false;
            m_CinematicBlockDisabledEventSystem = eventSystem;
        }
        ClearNavigationHover();
    }

    /// <summary>
    /// <see cref="BeginCinematicInputBlock"/> の対。入れ子がすべて解けたときだけ実際に解除する。
    /// </summary>
    void EndCinematicInputBlock()
    {
        if (m_CinematicInputBlockDepth <= 0) return;

        m_CinematicInputBlockDepth--;
        if (m_CinematicInputBlockDepth > 0) return;

        // Begin で無効化した当のインスタンスへ戻す（EventSystem.current は null になっているため使えない）。
        // シーン再ロードを伴う遷移で破棄されていた場合は Unity の null 比較で弾かれ、何もしない。
        EventSystem eventSystem = m_CinematicBlockDisabledEventSystem;
        m_CinematicBlockDisabledEventSystem = null;
        if (eventSystem != null)
        {
            eventSystem.enabled = true;
            eventSystem.SetSelectedGameObject(null);
        }
        ClearNavigationHover();
    }

    void InitializeGlobalHotkeyActions()
    {
        if (m_ToggleUiVisibilityAction == null)
            m_ToggleUiVisibilityAction = CreateOptionalModifierKeyboardAction("Toggle UI Visibility", m_ToggleUiVisibilityKey, "<Gamepad>/select");

        if (m_ScreenshotAction == null)
            m_ScreenshotAction = CreateOptionalModifierKeyboardAction("Screenshot", m_ScreenshotKey, "<Gamepad>/rightStickPress");

        if (m_FeedbackAction == null)
            m_FeedbackAction = CreateOptionalModifierKeyboardAction("Feedback", m_FeedbackKey);
    }

    InputAction CreateKeyboardAction(string actionName, Key key, string gamepadBindingPath = null)
    {
        string bindingPath = GetKeyboardBindingPath(key);
        if (string.IsNullOrEmpty(bindingPath))
            return null;

        InputAction action = new InputAction(actionName, InputActionType.Button);
        action.AddBinding(bindingPath);
        if (!string.IsNullOrEmpty(gamepadBindingPath))
            action.AddBinding(gamepadBindingPath);
        action.Enable();
        return action;
    }

    /// <summary>
    /// Inspectorで設定されたキーを OptionalModifier コンポジットとして構築する。
    /// </summary>
    InputAction CreateOptionalModifierKeyboardAction(string actionName, Key key, string gamepadBindingPath = null)
    {
        string bindingPath = GetKeyboardBindingPath(key);
        if (string.IsNullOrEmpty(bindingPath))
            return null;

        InputAction action = new InputAction(actionName, InputActionType.Button);
        if (!string.IsNullOrEmpty(gamepadBindingPath))
            action.AddBinding(gamepadBindingPath);
        action.AddCompositeBinding("OptionalModifier")
            .With("Modifier", "")
            .With("Binding", bindingPath);
        action.Enable();
        return action;
    }

    void InitializeUiInputActions()
    {
        if (m_UiPointAction == null)
            m_UiPointAction = CreateValueAction("UI Point", "<Mouse>/position");

        if (m_UiNavigateAction == null)
        {
            m_UiNavigateAction = new InputAction("UI Navigate", InputActionType.Value);
            m_UiNavigateAction.expectedControlType = "Vector2";
            m_UiNavigateAction.AddCompositeBinding("2DVector")
                .With("Up", "<Keyboard>/upArrow")
                .With("Down", "<Keyboard>/downArrow")
                .With("Left", "<Keyboard>/leftArrow")
                .With("Right", "<Keyboard>/rightArrow");
            m_UiNavigateAction.AddBinding("<Gamepad>/leftStick");
            m_UiNavigateAction.AddBinding("<Gamepad>/dpad");
            m_UiNavigateAction.AddBinding("<Joystick>/stick");
            m_UiNavigateAction.AddBinding("<Joystick>/{Hatswitch}");

            m_UiNavigateAction.AddBinding("<Gamepad>/{Primary2DMotion}");
            m_UiNavigateAction.AddBinding("<Joystick>/{Primary2DMotion}");
            m_UiNavigateAction.AddBinding("<Gamepad>/{Hatswitch}");

            RegisterUiInputDeviceTracking(m_UiNavigateAction);
            m_UiNavigateAction.Enable();
        }

        if (m_UiSecondaryNavigateAction == null)
        {
            m_UiSecondaryNavigateAction = new InputAction("UI Secondary Navigate", InputActionType.Value);
            m_UiSecondaryNavigateAction.expectedControlType = "Vector2";
            m_UiSecondaryNavigateAction.AddCompositeBinding("2DVector")
                .With("Up", "<Keyboard>/w")
                .With("Down", "<Keyboard>/s")
                .With("Left", "<Keyboard>/a")
                .With("Right", "<Keyboard>/d");
            m_UiSecondaryNavigateAction.AddBinding("<Gamepad>/rightStick");
            m_UiSecondaryNavigateAction.AddBinding("<Joystick>/{Hatswitch}");

            m_UiSecondaryNavigateAction.AddBinding("<Gamepad>/{Secondary2DMotion}");
            m_UiSecondaryNavigateAction.AddBinding("<Joystick>/{Secondary2DMotion}");

            RegisterUiInputDeviceTracking(m_UiSecondaryNavigateAction);
            m_UiSecondaryNavigateAction.Enable();
        }

        if (m_UiTabAction == null)
            m_UiTabAction = CreateButtonAction("UI Tab", "<Keyboard>/tab");

        if (m_GameplayMenuAction == null)
            m_GameplayMenuAction = CreateButtonAction("Gameplay Menu", "<Keyboard>/tab");

        if (m_RadialMenuKeyboardMouseAction == null)
        {
            m_RadialMenuKeyboardMouseAction = CreateButtonAction(
                "Radial Menu Keyboard Mouse", "<Keyboard>/r");
            m_RadialMenuKeyboardMouseAction.started += OnKeyboardMouseRadialMenuStarted;
            m_RadialMenuKeyboardMouseAction.canceled += OnKeyboardMouseRadialMenuCanceled;
        }

        if (m_InteractAction == null)
            m_InteractAction = CreateButtonAction("Interact / Confirm", "<Mouse>/leftButton", "<Keyboard>/enter", "<Keyboard>/numpadEnter", "<Gamepad>/buttonSouth", "<Joystick>/trigger", "<Joystick>/button1", "*/{Submit}", "*/{PrimaryAction}");

        if (m_CancelAction == null)
            m_CancelAction = CreateButtonAction("Cancel", "<Keyboard>/escape", "<Gamepad>/buttonEast", "<Gamepad>/start", "<Joystick>/button2", "*/{Cancel}", "*/{Back}");

        if (m_BuildRotateClockwiseAction == null)
            m_BuildRotateClockwiseAction = CreateOptionalModifierButtonAction("Build Rotate Clockwise", "<Gamepad>/rightShoulder", "<Keyboard>/e");

        if (m_BuildRotateCounterClockwiseAction == null)
            m_BuildRotateCounterClockwiseAction = CreateOptionalModifierButtonAction("Build Rotate Counter Clockwise", "<Gamepad>/leftShoulder", "<Keyboard>/q");

        if (m_BuildCameraRotateAction == null)
            m_BuildCameraRotateAction = CreateButtonAction("Build Camera Rotate", "<Mouse>/rightButton", "<Gamepad>/rightTrigger");

        if (m_BuildCameraLookAction == null)
        {
            m_BuildCameraLookAction = new InputAction("Build Camera Look", InputActionType.PassThrough);
            m_BuildCameraLookAction.expectedControlType = "Vector2";
            m_BuildCameraLookAction.AddBinding("<Mouse>/delta");
            m_BuildCameraLookAction.AddBinding("<Gamepad>/rightStick")
                .WithProcessor("scaleVector2(x=12,y=12)");
            RegisterUiInputDeviceTracking(m_BuildCameraLookAction);
            m_BuildCameraLookAction.Enable();
        }

        if (m_BuildAnchorSnapAction == null)
            m_BuildAnchorSnapAction = CreateOptionalModifierButtonAction("Build Anchor Snap", "<Gamepad>/leftTrigger", "<Keyboard>/leftShift");

        if (m_ContextMenuAction == null)
            m_ContextMenuAction = CreateButtonAction("Context Menu", "<Mouse>/rightButton", "<Gamepad>/buttonWest", "<Joystick>/button3", "*/{SecondaryAction}");

        if (m_OpenTerrainAction == null)
            m_OpenTerrainAction = CreateOptionalModifierButtonAction("Open Terrain Editing", null, "<Keyboard>/t");

        RefreshRuntimeControllerBindings();
    }

    InputAction CreateButtonAction(string actionName, params string[] bindingPaths)
    {
        InputAction action = new InputAction(actionName, InputActionType.Button);
        AddBindings(action, bindingPaths);
        RegisterUiInputDeviceTracking(action);
        action.Enable();
        return action;
    }

    /// <summary>
    /// キーボード側を OptionalModifier コンポジットで構築するボタンアクションを作成する。
    /// </summary>
    InputAction CreateOptionalModifierButtonAction(string actionName, string gamepadBindingPath, string keyboardBindingPath)
    {
        InputAction action = new InputAction(actionName, InputActionType.Button);
        if (!string.IsNullOrEmpty(gamepadBindingPath))
            action.AddBinding(gamepadBindingPath);
        action.AddCompositeBinding("OptionalModifier")
            .With("Modifier", "")
            .With("Binding", keyboardBindingPath);
        RegisterUiInputDeviceTracking(action);
        action.Enable();
        return action;
    }

    InputAction CreateValueAction(string actionName, params string[] bindingPaths)
    {
        InputAction action = new InputAction(actionName, InputActionType.Value);
        AddBindings(action, bindingPaths);
        RegisterUiInputDeviceTracking(action);
        action.Enable();
        return action;
    }

    void AddBindings(InputAction action, params string[] bindingPaths)
    {
        if (action == null || bindingPaths == null)
            return;

        for (int i = 0; i < bindingPaths.Length; i++)
        {
            if (!string.IsNullOrEmpty(bindingPaths[i]))
                action.AddBinding(bindingPaths[i]);
        }
    }

    void RefreshRuntimeControllerBindings()
    {
        if (!m_RuntimeControllerBindingRefreshQueued)
            return;

        m_RuntimeControllerBindingRefreshQueued = false;

        AddRuntimeVectorBindings(m_UiNavigateAction, true);
        AddRuntimeVectorBindings(m_UiSecondaryNavigateAction, false);
        AddRuntimeButtonBindings(m_InteractAction, ControllerButtonRole.Submit);
        AddRuntimeButtonBindings(m_CancelAction, ControllerButtonRole.Cancel);
        AddRuntimeButtonBindings(m_ContextMenuAction, ControllerButtonRole.West);
        AddRuntimeButtonBindings(m_BuildRotateClockwiseAction, ControllerButtonRole.RightShoulder);
        AddRuntimeButtonBindings(m_BuildRotateCounterClockwiseAction, ControllerButtonRole.LeftShoulder);
        AddRuntimeButtonBindings(m_BuildCameraRotateAction, ControllerButtonRole.RightTrigger);
        AddRuntimeButtonBindings(m_BuildAnchorSnapAction, ControllerButtonRole.LeftTrigger);
    }

    void AddRuntimeVectorBindings(InputAction action, bool primary)
    {
        if (action == null)
            return;

        AddRuntimeBindingIfMissing(action, primary ? "<Gamepad>/{Primary2DMotion}" : "<Gamepad>/{Secondary2DMotion}");
        AddRuntimeBindingIfMissing(action, primary ? "<Joystick>/{Primary2DMotion}" : "<Joystick>/{Secondary2DMotion}");
        if (primary)
        {
            AddRuntimeBindingIfMissing(action, "<Gamepad>/{Hatswitch}");
            AddRuntimeBindingIfMissing(action, "<Joystick>/{Hatswitch}");
        }

        for (int i = 0; i < InputSystem.devices.Count; i++)
        {
            InputDevice device = InputSystem.devices[i];
            if (!IsGameControllerLikeDevice(device))
                continue;

            for (int j = 0; j < device.allControls.Count; j++)
            {
                InputControl control = device.allControls[j];
                if (control == null || control.valueType != typeof(Vector2))
                    continue;

                bool matchesPrimary = HasControlUsage(control, "Primary2DMotion") ||
                                      HasControlUsage(control, "Hatswitch") ||
                                      IsNamedLike(control, "stick", "dpad", "hatswitch", "hat");
                bool matchesSecondary = HasControlUsage(control, "Secondary2DMotion") ||
                                        IsNamedLike(control, "rightStick", "right stick", "secondaryStick");

                if ((primary && matchesPrimary) || (!primary && matchesSecondary))
                    AddRuntimeBindingIfMissing(action, control.path);
            }
        }
    }

    void AddRuntimeButtonBindings(InputAction action, ControllerButtonRole role)
    {
        if (action == null)
            return;

        for (int i = 0; i < InputSystem.devices.Count; i++)
        {
            InputDevice device = InputSystem.devices[i];
            if (!IsGameControllerLikeDevice(device))
                continue;

            for (int j = 0; j < device.allControls.Count; j++)
            {
                if (device.allControls[j] is ButtonControl button && IsControllerButtonForRole(button, role))
                    AddRuntimeBindingIfMissing(action, button.path);
            }
        }
    }

    void AddRuntimeBindingIfMissing(InputAction action, string bindingPath)
    {
        if (action == null || string.IsNullOrEmpty(bindingPath))
            return;

        string key = $"{action.id}:{bindingPath}";
        if (m_RuntimeControllerBindingKeys.Contains(key) || HasBindingPath(action, bindingPath))
            return;

        bool wasEnabled = action.enabled;
        if (wasEnabled)
            action.Disable();

        action.AddBinding(bindingPath);
        m_RuntimeControllerBindingKeys.Add(key);

        if (wasEnabled)
            action.Enable();
    }

    bool HasBindingPath(InputAction action, string bindingPath)
    {
        if (action == null || string.IsNullOrEmpty(bindingPath))
            return false;

        for (int i = 0; i < action.bindings.Count; i++)
        {
            InputBinding binding = action.bindings[i];
            if (string.Equals(binding.path, bindingPath, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(binding.effectivePath, bindingPath, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    void RegisterUiInputDeviceTracking(InputAction action)
    {
        if (action == null) return;
        action.started += OnUiInputActionStartedOrPerformed;
        action.performed += OnUiInputActionStartedOrPerformed;
    }

    void UnregisterUiInputDeviceTracking(InputAction action)
    {
        if (action == null) return;
        action.started -= OnUiInputActionStartedOrPerformed;
        action.performed -= OnUiInputActionStartedOrPerformed;
    }

    void OnUiInputActionStartedOrPerformed(InputAction.CallbackContext context)
    {
        if (context.action == m_InteractAction &&
            context.control?.device is UnityEngine.InputSystem.Pointer pointer)
        {
            // Interactを起こしたPointer自身の座標を保持する。
            // Point actionは複数Pointerのうち別デバイスの値を返すことがあるため、
            // 同一入力のoutside判定とUGUI clickで同じ位置を使う。
            m_LastPointerInteractionDevice = pointer;
            m_LastPointerInteractionPosition = pointer.position.ReadValue();
            m_LastPointerInteractionFrame = Time.frameCount;
        }

        UpdateActiveInputDevice(context.control?.device);
    }

    void RegisterInputDeviceDetection()
    {
        if (m_InputDeviceDetectionRegistered)
            return;

        InputSystem.onActionChange += OnInputActionChange;
        InputSystem.onAfterUpdate += DismissStartupStoryForInput;
        InputSystem.onDeviceChange += OnInputDeviceChange;
        m_InputDeviceDetectionRegistered = true;
    }

    void UnregisterInputDeviceDetection()
    {
        if (!m_InputDeviceDetectionRegistered)
            return;

        InputSystem.onActionChange -= OnInputActionChange;
        InputSystem.onAfterUpdate -= DismissStartupStoryForInput;
        InputSystem.onDeviceChange -= OnInputDeviceChange;
        m_InputDeviceDetectionRegistered = false;
    }

    void OnInputActionChange(object actionObject, InputActionChange change)
    {
        if (change != InputActionChange.ActionStarted &&
            change != InputActionChange.ActionPerformed)
            return;

        InputAction action = actionObject as InputAction;
        UpdateActiveInputDevice(action?.activeControl?.device);
    }

    void OnInputDeviceChange(InputDevice device, InputDeviceChange change)
    {
        InvalidateInteractionPromptGuide();
        if (!IsGameControllerLikeDevice(device))
            return;

        switch (change)
        {
            case InputDeviceChange.Added:
            case InputDeviceChange.Reconnected:
            case InputDeviceChange.ConfigurationChanged:
            case InputDeviceChange.UsageChanged:
                m_RuntimeControllerBindingRefreshQueued = true;
                m_ControllerButtonCacheDirty = true;
                break;
            case InputDeviceChange.Removed:
            case InputDeviceChange.Disconnected:
                // 切断されたデバイスのButtonControl残留参照を破棄するため再構築する
                m_ControllerButtonCacheDirty = true;
                if (m_TerrainActive && IsGamepadActive && device == m_LastInputDevice)
                {
                    CloseTerrainEditing();
                    UpdateActiveInputDevice(Keyboard.current ?? (InputDevice)Mouse.current);
                }
                break;
        }
    }

    void PollActiveInputDevice()
    {
        RestoreSettingActionAfterRadialCancelIfReady();

        bool hasKeyboardMouseInput = TryGetKeyboardMouseInputThisFrame(out InputDevice keyboardMouseDevice);
        bool hasGamepadInput = TryGetGamepadInputThisFrame(out InputDevice gamepadDevice);

        if (hasKeyboardMouseInput && hasGamepadInput)
        {
            UpdateActiveInputDevice(GetLatestUpdatedDevice(keyboardMouseDevice, gamepadDevice));
            return;
        }

        if (hasKeyboardMouseInput)
        {
            UpdateActiveInputDevice(keyboardMouseDevice);
            return;
        }

        if (hasGamepadInput)
            UpdateActiveInputDevice(gamepadDevice);
    }

    InputDevice GetLatestUpdatedDevice(InputDevice first, InputDevice second)
    {
        if (first == null)
            return second;
        if (second == null)
            return first;

        return second.lastUpdateTime >= first.lastUpdateTime ? second : first;
    }

    bool TryGetKeyboardMouseInputThisFrame(out InputDevice device)
    {
        device = null;

        Keyboard keyboard = Keyboard.current;
        if (keyboard != null && keyboard.anyKey.wasPressedThisFrame)
        {
            device = keyboard;
            return true;
        }

        Mouse mouse = Mouse.current;
        if (mouse == null)
            return false;

        if (mouse.leftButton.wasPressedThisFrame ||
            mouse.rightButton.wasPressedThisFrame ||
            mouse.middleButton.wasPressedThisFrame ||
            mouse.forwardButton.wasPressedThisFrame ||
            mouse.backButton.wasPressedThisFrame ||
            mouse.delta.ReadValue().sqrMagnitude > INPUT_SWITCH_MOUSE_DELTA_THRESHOLD * INPUT_SWITCH_MOUSE_DELTA_THRESHOLD ||
            mouse.scroll.ReadValue().sqrMagnitude > INPUT_SWITCH_MOUSE_DELTA_THRESHOLD * INPUT_SWITCH_MOUSE_DELTA_THRESHOLD)
        {
            device = mouse;
            return true;
        }

        return false;
    }

    bool TryGetGamepadInputThisFrame(out InputDevice device)
    {
        device = null;

        for (int i = 0; i < Gamepad.all.Count; i++)
        {
            Gamepad gamepad = Gamepad.all[i];
            if (gamepad == null)
                continue;

            if (WasAnyGamepadButtonPressedThisFrame(gamepad) || IsGamepadAxisActuated(gamepad))
            {
                device = gamepad;
                return true;
            }
        }

        for (int i = 0; i < Joystick.all.Count; i++)
        {
            Joystick joystick = Joystick.all[i];
            if (joystick == null)
                continue;

            if (WasAnyJoystickButtonPressedThisFrame(joystick) || IsJoystickAxisActuated(joystick))
            {
                device = joystick;
                return true;
            }
        }

        return false;
    }

    bool WasAnyGamepadButtonPressedThisFrame(Gamepad gamepad)
    {
        if (gamepad == null)
            return false;

        for (int i = 0; i < gamepad.allControls.Count; i++)
        {
            if (gamepad.allControls[i] is ButtonControl button && button.wasPressedThisFrame)
                return true;
        }

        return false;
    }

    bool IsGamepadAxisActuated(Gamepad gamepad)
    {
        if (gamepad == null)
            return false;

        float thresholdSqr = INPUT_SWITCH_AXIS_THRESHOLD * INPUT_SWITCH_AXIS_THRESHOLD;
        return gamepad.leftStick.ReadValue().sqrMagnitude > thresholdSqr ||
               gamepad.rightStick.ReadValue().sqrMagnitude > thresholdSqr ||
               gamepad.dpad.ReadValue().sqrMagnitude > thresholdSqr ||
               gamepad.leftTrigger.ReadValue() > INPUT_SWITCH_AXIS_THRESHOLD ||
               gamepad.rightTrigger.ReadValue() > INPUT_SWITCH_AXIS_THRESHOLD;
    }

    bool WasAnyJoystickButtonPressedThisFrame(Joystick joystick)
    {
        if (joystick == null)
            return false;

        for (int i = 0; i < joystick.allControls.Count; i++)
        {
            if (joystick.allControls[i] is ButtonControl button && button.wasPressedThisFrame)
                return true;
        }

        return false;
    }

    bool IsJoystickAxisActuated(Joystick joystick)
    {
        if (joystick == null)
            return false;

        float thresholdSqr = INPUT_SWITCH_AXIS_THRESHOLD * INPUT_SWITCH_AXIS_THRESHOLD;
        if (joystick.stick != null && joystick.stick.ReadValue().sqrMagnitude > thresholdSqr)
            return true;
        if (joystick.hatswitch != null && joystick.hatswitch.ReadValue().sqrMagnitude > thresholdSqr)
            return true;
        if (joystick.twist != null && Mathf.Abs(joystick.twist.ReadValue()) > INPUT_SWITCH_AXIS_THRESHOLD)
            return true;
        if (joystick.trigger != null && joystick.trigger.ReadValue() > INPUT_SWITCH_AXIS_THRESHOLD)
            return true;

        return false;
    }

    Vector2 ReadUiNavigationRaw(InputAction action, bool primary)
    {
        Vector2 value = action != null ? action.ReadValue<Vector2>() : Vector2.zero;
        if (value.sqrMagnitude > 0.000001f)
            return value;

        return ReadControllerVectorFallback(primary);
    }

    Vector2 ReadControllerVectorFallback(bool primary)
    {
        for (int i = 0; i < Gamepad.all.Count; i++)
        {
            Gamepad gamepad = Gamepad.all[i];
            if (gamepad == null)
                continue;

            Vector2 value = primary ? gamepad.leftStick.ReadValue() : gamepad.rightStick.ReadValue();
            if (value.sqrMagnitude > 0.000001f)
                return value;

            if (primary)
            {
                value = gamepad.dpad.ReadValue();
                if (value.sqrMagnitude > 0.000001f)
                    return value;
            }
        }

        for (int i = 0; i < Joystick.all.Count; i++)
        {
            Joystick joystick = Joystick.all[i];
            if (joystick == null)
                continue;

            Vector2 value = primary
                ? ReadPrimaryJoystickVector(joystick)
                : ReadSecondaryJoystickVector(joystick);
            if (value.sqrMagnitude > 0.000001f)
                return value;
        }

        for (int i = 0; i < InputSystem.devices.Count; i++)
        {
            InputDevice device = InputSystem.devices[i];
            if (!IsGameControllerLikeDevice(device))
                continue;

            Vector2 value = ReadVectorByUsage(device, primary ? "Primary2DMotion" : "Secondary2DMotion");
            if (value.sqrMagnitude > 0.000001f)
                return value;

            if (primary)
            {
                value = ReadVectorByUsage(device, "Hatswitch");
                if (value.sqrMagnitude > 0.000001f)
                    return value;
            }
        }

        return Vector2.zero;
    }

    Vector2 ReadPrimaryJoystickVector(Joystick joystick)
    {
        if (joystick == null)
            return Vector2.zero;

        if (joystick.stick != null)
        {
            Vector2 value = joystick.stick.ReadValue();
            if (value.sqrMagnitude > 0.000001f)
                return value;
        }

        if (joystick.hatswitch != null)
        {
            Vector2 value = joystick.hatswitch.ReadValue();
            if (value.sqrMagnitude > 0.000001f)
                return value;
        }

        return ReadAxisPair(joystick, "x", "y");
    }

    Vector2 ReadSecondaryJoystickVector(Joystick joystick)
    {
        if (joystick == null)
            return Vector2.zero;

        Vector2 value = ReadAxisPair(joystick, "z", "rz");
        if (value.sqrMagnitude > 0.000001f)
            return value;

        value = ReadAxisPair(joystick, "rx", "ry");
        if (value.sqrMagnitude > 0.000001f)
            return value;

        value = ReadAxisPair(joystick, "axis2", "axis5");
        if (value.sqrMagnitude > 0.000001f)
            return value;

        return Vector2.zero;
    }

    Vector2 ReadAxisPair(InputDevice device, string xAxisName, string yAxisName)
    {
        if (device == null)
            return Vector2.zero;

        AxisControl xAxis = device.TryGetChildControl<AxisControl>(xAxisName);
        AxisControl yAxis = device.TryGetChildControl<AxisControl>(yAxisName);
        if (xAxis == null || yAxis == null)
            return Vector2.zero;

        return new Vector2(xAxis.ReadValue(), yAxis.ReadValue());
    }

    Vector2 ReadVectorByUsage(InputDevice device, string usage)
    {
        if (device == null || string.IsNullOrEmpty(usage))
            return Vector2.zero;

        for (int i = 0; i < device.allControls.Count; i++)
        {
            InputControl control = device.allControls[i];
            if (control == null || control.valueType != typeof(Vector2) || !HasControlUsage(control, usage))
                continue;

            if (control is Vector2Control vectorControl)
                return vectorControl.ReadValue();
        }

        return Vector2.zero;
    }

    // ControllerButtonRole ごとの ButtonControl キャッシュ。
    // 毎フレーム全デバイス×全コントロールを文字列比較で走査すると約2ms/フレームかかるため、
    // デバイス構成が変わったとき（OnInputDeviceChange）だけ再構築する。
    // 配列インデックスは (int)ControllerButtonRole に対応する。
    List<ButtonControl>[] m_ControllerButtonsByRole;

    bool m_ControllerButtonCacheDirty = true;

    static readonly ControllerButtonRole[] s_AllControllerButtonRoles =
    {
        ControllerButtonRole.Submit,
        ControllerButtonRole.Cancel,
        ControllerButtonRole.West,
        ControllerButtonRole.North,
        ControllerButtonRole.LeftTrigger,
        ControllerButtonRole.RightTrigger,
        ControllerButtonRole.LeftShoulder,
        ControllerButtonRole.RightShoulder
    };

    void RebuildControllerButtonCacheIfNeeded()
    {
        if (!m_ControllerButtonCacheDirty && m_ControllerButtonsByRole != null)
            return;

        m_ControllerButtonCacheDirty = false;

        if (m_ControllerButtonsByRole == null)
        {
            m_ControllerButtonsByRole = new List<ButtonControl>[s_AllControllerButtonRoles.Length];
            for (int i = 0; i < m_ControllerButtonsByRole.Length; i++)
                m_ControllerButtonsByRole[i] = new List<ButtonControl>();
        }
        else
        {
            for (int i = 0; i < m_ControllerButtonsByRole.Length; i++)
                m_ControllerButtonsByRole[i].Clear();
        }

        for (int i = 0; i < InputSystem.devices.Count; i++)
        {
            InputDevice device = InputSystem.devices[i];
            if (!IsGameControllerLikeDevice(device))
                continue;

            for (int j = 0; j < device.allControls.Count; j++)
            {
                if (!(device.allControls[j] is ButtonControl button))
                    continue;

                for (int r = 0; r < s_AllControllerButtonRoles.Length; r++)
                {
                    // 判定ロジックは従来と同一（IsControllerButtonForRole）。
                    // 実行回数がデバイス変更時の1回だけになる点のみが変わる
                    if (IsControllerButtonForRole(button, s_AllControllerButtonRoles[r]))
                        m_ControllerButtonsByRole[(int)s_AllControllerButtonRoles[r]].Add(button);
                }
            }
        }
    }

    bool WasControllerButtonPressedThisFrame(ControllerButtonRole role)
    {
        return IsControllerButtonPressedForRole(role, true);
    }

    bool WasControllerButtonReleasedThisFrame(ControllerButtonRole role)
    {
        RebuildControllerButtonCacheIfNeeded();

        List<ButtonControl> buttons = m_ControllerButtonsByRole[(int)role];
        for (int i = 0; i < buttons.Count; i++)
        {
            ButtonControl button = buttons[i];
            if (button == null || !button.device.added)
                continue;

            if (button.wasReleasedThisFrame)
                return true;
        }

        return false;
    }

    bool IsControllerButtonPressed(ControllerButtonRole role)
    {
        return IsControllerButtonPressedForRole(role, false);
    }

    bool IsControllerButtonPressedForRole(ControllerButtonRole role, bool thisFrameOnly)
    {
        RebuildControllerButtonCacheIfNeeded();

        List<ButtonControl> buttons = m_ControllerButtonsByRole[(int)role];
        for (int i = 0; i < buttons.Count; i++)
        {
            ButtonControl button = buttons[i];
            // デバイス切断直後の残留参照を安全にスキップする
            if (button == null || !button.device.added)
                continue;

            if (thisFrameOnly ? button.wasPressedThisFrame : button.isPressed)
                return true;
        }

        return false;
    }

    bool IsControllerButtonForRole(ButtonControl button, ControllerButtonRole role)
    {
        if (button == null)
            return false;

        switch (role)
        {
            case ControllerButtonRole.Submit:
                return HasControlUsage(button, "Submit") ||
                       HasControlUsage(button, "PrimaryAction") ||
                       IsNamedLike(button, "buttonSouth", "a", "cross", "button1");
            case ControllerButtonRole.Cancel:
                return HasControlUsage(button, "Cancel") ||
                       HasControlUsage(button, "Back") ||
                       IsNamedLike(button, "buttonEast", "b", "circle", "start", "startButton", "button2");
            case ControllerButtonRole.West:
                return HasControlUsage(button, "SecondaryAction") ||
                       IsNamedLike(button, "buttonWest", "x", "square", "button3");
            case ControllerButtonRole.North:
                return IsNamedLike(button, "buttonNorth", "y", "triangle", "button4");
            case ControllerButtonRole.LeftTrigger:
                return HasControlUsage(button, "SecondaryTrigger") ||
                       IsNamedLike(button, "leftTrigger", "leftShoulder", "button5", "button7");
            case ControllerButtonRole.RightTrigger:
                return HasControlUsage(button, "PrimaryTrigger") ||
                       IsNamedLike(button, "rightTrigger", "rightShoulder", "trigger", "button6", "button8");
            case ControllerButtonRole.LeftShoulder:
                return IsNamedLike(button, "leftShoulder", "leftTrigger", "button5", "button7");
            case ControllerButtonRole.RightShoulder:
                return IsNamedLike(button, "rightShoulder", "rightTrigger", "button6", "button8");
            default:
                return false;
        }
    }

    bool IsGameControllerLikeDevice(InputDevice device)
    {
        if (device == null)
            return false;
        if (device is Gamepad || device is Joystick)
            return true;

        return HasDeviceUsage(device, "Gamepad") || HasDeviceUsage(device, "Joystick");
    }

    bool HasDeviceUsage(InputDevice device, string usage)
    {
        if (device == null || string.IsNullOrEmpty(usage))
            return false;

        for (int i = 0; i < device.usages.Count; i++)
        {
            if (string.Equals(device.usages[i].ToString(), usage, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    bool HasControlUsage(InputControl control, string usage)
    {
        if (control == null || string.IsNullOrEmpty(usage))
            return false;

        for (int i = 0; i < control.usages.Count; i++)
        {
            if (string.Equals(control.usages[i].ToString(), usage, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    bool IsNamedLike(InputControl control, params string[] names)
    {
        if (control == null || names == null)
            return false;

        string name = control.name ?? string.Empty;
        string displayName = control.displayName ?? string.Empty;
        string shortDisplayName = control.shortDisplayName ?? string.Empty;
        string path = control.path ?? string.Empty;

        for (int i = 0; i < names.Length; i++)
        {
            string expected = names[i];
            if (string.IsNullOrEmpty(expected))
                continue;

            if (string.Equals(name, expected, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(displayName, expected, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(shortDisplayName, expected, StringComparison.OrdinalIgnoreCase) ||
                (expected.Length > 2 && path.IndexOf(expected, StringComparison.OrdinalIgnoreCase) >= 0))
                return true;
        }

        return false;
    }

    public bool WasAnyUserInputPressedThisFrame()
    {
        bool hasKeyboardMouseInput = TryGetKeyboardMouseInputThisFrame(out InputDevice keyboardMouseDevice);
        bool hasGamepadInput = TryGetGamepadInputThisFrame(out InputDevice gamepadDevice);

        if (hasKeyboardMouseInput && hasGamepadInput)
        {
            UpdateActiveInputDevice(GetLatestUpdatedDevice(keyboardMouseDevice, gamepadDevice));
            return true;
        }

        if (hasKeyboardMouseInput)
        {
            UpdateActiveInputDevice(keyboardMouseDevice);
            return true;
        }

        if (hasGamepadInput)
        {
            UpdateActiveInputDevice(gamepadDevice);
            return true;
        }

        return false;
    }

    void UpdateActiveInputDevice(InputDevice device)
    {
        bool promptDeviceChanged = m_LastInputDevice != device;
        InputPromptDeviceStyle previousPromptStyle = ResolveInteractionPromptDeviceStyle();
        InputDeviceGroup nextGroup = GetInputDeviceGroup(device);
        if (nextGroup == InputDeviceGroup.Unknown)
            return;

        bool deviceGroupChanged = m_ActiveInputDeviceGroup != nextGroup;

        m_LastInputDevice = device;
        m_ActiveInputDeviceGroup = nextGroup;
        if (promptDeviceChanged || previousPromptStyle != ResolveInteractionPromptDeviceStyle())
            InvalidateInteractionPromptGuide();

        if (deviceGroupChanged)
        {
            // 入力元が変わったフレームに旧デバイスのsubmit演出を完了させない。
            m_GamepadAnimatedSubmitTarget = null;
            ResetUiNavigationRepeatState();
        }

        // 入力コールバック中は案内表示だけ更新する。キャンセルActionの再作成は
        // 現在処理中のCallbackContextを無効化するため、バインド変更時にだけ行う。
        if (deviceGroupChanged && m_TutorialQuestCtrl != null)
            m_TutorialQuestCtrl.RefreshLocalizedTexts();

        bool inputUsesPointer = device is Mouse || device is UnityEngine.InputSystem.Pointer;
        if (nextGroup == InputDeviceGroup.KeyboardMouse)
        {
            if (inputUsesPointer)
            {
                // ポインタ操作へ切り替わった瞬間のみハイライトを非表示にする。
                // マウス移動イベントは毎フレーム大量に発生するため、既にポインタ操作中の
                // 再実行は省略する（プロファイルで HideSettingRegionHighlight が
                // 毎フレーム約105回実行されていた）
                if (!m_LastUiInputUsesPointer)
                {
                    ClearNavigationHover();
                    HideControllerNavigationHighlights();
                }

                m_LastUiInputUsesPointer = true;
            }
            else
            {
                m_LastUiInputUsesPointer = false;
            }
        }
        else if (nextGroup == InputDeviceGroup.Gamepad)
        {
            m_LastUiInputUsesPointer = false;
        }

        ApplyActiveInputDevicePresentation();

        // 開いたときと異なる入力元へ切り替わった場合だけリングメニューを閉じる。
        if (deviceGroupChanged)
            CancelActiveRadialMenuForDeviceSwitch(nextGroup);
    }

    InputDeviceGroup GetInputDeviceGroup(InputDevice device)
    {
        if (device == null)
            return InputDeviceGroup.Unknown;

        if (device is Gamepad || device is Joystick)
            return InputDeviceGroup.Gamepad;

        if (device is Keyboard || device is Mouse || device is UnityEngine.InputSystem.Pointer)
            return InputDeviceGroup.KeyboardMouse;

        return InputDeviceGroup.Unknown;
    }

    bool ShouldShowControllerNavigationHighlights()
    {
        return m_ActiveInputDeviceGroup == InputDeviceGroup.Gamepad ||
               m_ActiveInputDeviceGroup == InputDeviceGroup.KeyboardMouse;
    }

    void ApplyActiveInputDevicePresentation()
    {
        RefreshInventoryHudInputPrompts();
        // デバイスが切り替わったフレームでキャンセルUI/インタラクトプロンプトのキー表記を更新する
        if (m_LastPresentedInputDeviceGroup != m_ActiveInputDeviceGroup)
        {
            UpdateCancelPromptKeyLabel();
            UpdateInteractionPromptKeyLabel();
        }

        if (m_ActiveInputDeviceGroup == InputDeviceGroup.Gamepad)
        {
            if (m_LastPresentedInputDeviceGroup != InputDeviceGroup.Gamepad ||
                IsSettingOrLanguageDialogueActive())
            {
                ClearPointerHoverUnderCursorForGamepad();
            }

            Cursor.visible = false;
            m_LastPresentedInputDeviceGroup = m_ActiveInputDeviceGroup;
            return;
        }

        if (m_ActiveInputDeviceGroup == InputDeviceGroup.KeyboardMouse)
        {
            // ポインタ操作中の常時非表示は UpdateActiveInputDevice 側の遷移時処理で
            // 担保されるため、ここでは表示グループが切り替わったフレームのみ実行する
            if (m_LastUiInputUsesPointer &&
                m_LastPresentedInputDeviceGroup != InputDeviceGroup.KeyboardMouse)
                HideControllerNavigationHighlights();

            if (!m_IsBuildRightClickRotating && Cursor.lockState != CursorLockMode.Locked)
                Cursor.visible = true;
        }

        m_LastPresentedInputDeviceGroup = m_ActiveInputDeviceGroup;
    }

    bool IsSettingOrLanguageDialogueActive()
    {
        return (StartScene.SettingDialogue != null && StartScene.SettingDialogue.gameObject.activeInHierarchy) ||
               (StartScene.LanguageDialogue != null && StartScene.LanguageDialogue.gameObject.activeInHierarchy) ||
               (Fixed.SettingSet?.MenuParentGroup != null && Fixed.SettingSet.MenuParentGroup.gameObject.activeInHierarchy);
    }

    // ClearPointerHoverUnderCursorForGamepad 用の再利用バッファ（毎回の生成によるGCを避ける）
    static readonly List<RaycastResult> s_PointerClearRaycastResults = new List<RaycastResult>();
    static readonly HashSet<GameObject> s_PointerClearExitedTargets = new HashSet<GameObject>();

    void ClearPointerHoverUnderCursorForGamepad()
    {
        EventSystem eventSystem = EventSystem.current;
        if (eventSystem == null || !TryReadPointerScreenPosition(out Vector2 pointerPosition))
            return;

        PointerEventData pointerData = new PointerEventData(eventSystem)
        {
            position = pointerPosition,
            button = PointerEventData.InputButton.Left
        };
        List<RaycastResult> results = s_PointerClearRaycastResults;
        results.Clear();
        eventSystem.RaycastAll(pointerData, results);
        if (results.Count <= 0)
            return;

        HashSet<GameObject> exitedTargets = s_PointerClearExitedTargets;
        exitedTargets.Clear();
        for (int i = 0; i < results.Count; i++)
        {
            GameObject handler = ExecuteEvents.GetEventHandler<IPointerExitHandler>(results[i].gameObject);
            if (handler == null || !handler.activeInHierarchy || !exitedTargets.Add(handler))
                continue;

            PointerEventData exitData = new PointerEventData(eventSystem)
            {
                pointerEnter = handler,
                pointerPress = handler,
                rawPointerPress = handler,
                button = PointerEventData.InputButton.Left,
                position = pointerPosition,
                pointerCurrentRaycast = results[i]
            };
            ExecuteEvents.Execute(handler, exitData, ExecuteEvents.pointerExitHandler);
        }
    }

    void HideControllerNavigationHighlights()
    {
        HideSettingRegionHighlights();
        HideLanguageHighlights();
    }

    void CancelActiveRadialMenuForDeviceSwitch(InputDeviceGroup nextGroup)
    {
        bool hasActiveOwner = false;
        bool switchedToKeyboardMouse = nextGroup == InputDeviceGroup.KeyboardMouse;

        if (m_Home_CameraMoveCtrl != null && m_Home_CameraMoveCtrl.IsRadialMenuHoldActive)
        {
            hasActiveOwner = true;
            if (m_Home_CameraMoveCtrl.IsRadialMenuKeyboardMouseInput != switchedToKeyboardMouse)
                m_Home_CameraMoveCtrl.CancelRadialMenuHold();
        }

        Casino_CameraMoveCtrl casinoCamera = CameraManager.Instance?.Casino_MainCameraCtrl;
        if (casinoCamera != null && casinoCamera.IsRadialMenuHoldActive)
        {
            hasActiveOwner = true;
            if (casinoCamera.IsRadialMenuKeyboardMouseInput != switchedToKeyboardMouse)
                casinoCamera.CancelRadialMenuHold();
        }

        if (!hasActiveOwner && m_IsRadialMenuVisible)
            EndRadialMenu(false);
    }

    void OnKeyboardMouseRadialMenuStarted(InputAction.CallbackContext context)
    {
        if (context.control?.device is not Keyboard &&
            context.control?.device is not Mouse &&
            context.control?.device is not UnityEngine.InputSystem.Pointer)
            return;

        if (m_IsGameMenuVisible || IsAnyNavigableUiVisible())
            return;

        if (m_KeyboardMouseRadialOwner != KeyboardMouseRadialOwner.None)
            return;

        Casino_CameraMoveCtrl casinoCamera = CameraManager.Instance?.Casino_MainCameraCtrl;
        bool shouldUseCasinoCamera = m_OnCasinoScene || IsCasinoPlazaModeActive;
        if (shouldUseCasinoCamera)
        {
            if (casinoCamera != null && casinoCamera.BeginKeyboardMouseRadialMenu())
            {
                m_KeyboardMouseRadialOwner = KeyboardMouseRadialOwner.Casino;
                SetInGameSettingActionEnabled(false);
            }
            return;
        }

        if (m_Home_CameraMoveCtrl != null && m_Home_CameraMoveCtrl.BeginKeyboardMouseRadialMenu())
        {
            m_KeyboardMouseRadialOwner = KeyboardMouseRadialOwner.Home;
            SetInGameSettingActionEnabled(false);
        }
    }

    void OnKeyboardMouseRadialMenuCanceled(InputAction.CallbackContext context)
    {
        KeyboardMouseRadialOwner owner = m_KeyboardMouseRadialOwner;
        m_KeyboardMouseRadialOwner = KeyboardMouseRadialOwner.None;
        if (owner == KeyboardMouseRadialOwner.None)
        {
            RestoreSettingActionAfterRadialCancelIfReady();
            return;
        }

        switch (owner)
        {
            case KeyboardMouseRadialOwner.Home:
                m_Home_CameraMoveCtrl?.CompleteKeyboardMouseRadialMenu();
                break;
            case KeyboardMouseRadialOwner.Casino:
                CameraManager.Instance?.Casino_MainCameraCtrl?.CompleteKeyboardMouseRadialMenu();
                break;
        }

        m_RestoreSettingActionAfterRadialCancel = false;
        SetInGameSettingActionEnabled(ShouldEnableInGameSettingAction());
    }

    public void NotifyKeyboardMouseRadialMenuCanceled()
    {
        m_KeyboardMouseRadialOwner = KeyboardMouseRadialOwner.None;
        m_RestoreSettingActionAfterRadialCancel = true;
        RestoreSettingActionAfterRadialCancelIfReady();
    }

    void RestoreSettingActionAfterRadialCancelIfReady()
    {
        if (!m_RestoreSettingActionAfterRadialCancel)
            return;
        if (m_KeyboardMouseRadialOwner != KeyboardMouseRadialOwner.None)
            return;
        if (Keyboard.current != null && Keyboard.current.escapeKey.isPressed)
            return;

        m_RestoreSettingActionAfterRadialCancel = false;
        SetInGameSettingActionEnabled(ShouldEnableInGameSettingAction());
    }

    bool WasInteractPressedThisFrame()
    {
        if (ShouldBlockPlayCardBettingRoundTriggerSubmitThisFrame())
            return false;

        bool pressed = m_InteractAction != null && m_InteractAction.WasPressedThisFrame();
        if (pressed && m_IsNpcTalking && WasActionTriggeredByPointer(m_InteractAction) &&
            m_NpcDialogueGroup?.Layout != null && m_NpcDialogueGroup.Layout.ContainsPointer(ReadUiScreenPosition()))
            pressed = false;
        return pressed || WasControllerButtonPressedThisFrame(ControllerButtonRole.Submit);
    }

    bool WasCancelPressedThisFrame()
    {
        if (m_SystemMenuInputHandledFrame == Time.frameCount)
            return false;

        if (IsPlayCardPokerBettingShortcutPressedThisFrame())
            return false;

        return (m_CancelAction != null && m_CancelAction.WasPressedThisFrame()) || WasControllerButtonPressedThisFrame(ControllerButtonRole.Cancel);
    }

    bool WasBuildRotateClockwisePressedThisFrame() => (m_BuildRotateClockwiseAction != null && m_BuildRotateClockwiseAction.WasPressedThisFrame()) || WasControllerButtonPressedThisFrame(ControllerButtonRole.RightShoulder);

    bool WasBuildRotateCounterClockwisePressedThisFrame() => (m_BuildRotateCounterClockwiseAction != null && m_BuildRotateCounterClockwiseAction.WasPressedThisFrame()) || WasControllerButtonPressedThisFrame(ControllerButtonRole.LeftShoulder);

    bool IsBuildCameraRotatePressed() => (m_BuildCameraRotateAction != null && m_BuildCameraRotateAction.IsPressed()) || IsControllerButtonPressed(ControllerButtonRole.RightTrigger);

    bool IsBuildAnchorSnapPressed() => (m_BuildAnchorSnapAction != null && m_BuildAnchorSnapAction.IsPressed()) || IsControllerButtonPressed(ControllerButtonRole.LeftTrigger);

    bool WasContextMenuPressedThisFrame() => (m_ContextMenuAction != null && m_ContextMenuAction.WasPressedThisFrame()) || WasControllerButtonPressedThisFrame(ControllerButtonRole.West);

    Vector2 ReadBuildCameraLookInput() => m_BuildCameraLookAction != null ? m_BuildCameraLookAction.ReadValue<Vector2>() : Vector2.zero;

    bool WasPointerInteractPressedThisFrame()
    {
        return m_InteractAction != null &&
               m_InteractAction.WasPressedThisFrame() &&
               WasActionTriggeredByPointer(m_InteractAction);
    }

    bool WasNavigationInteractPressedThisFrame()
    {
        if (ShouldBlockPlayCardBettingRoundTriggerSubmitThisFrame())
            return false;

        if (IsPlayCardPokerBettingShortcutPressedThisFrame())
            return false;

        if (IsPlayCardBetAmountInputVisible() && WasCasinoBetAdjustmentModifierPressedThisFrame())
            return false;

        bool actionPressed = m_InteractAction != null && m_InteractAction.WasPressedThisFrame();
        bool controllerFallbackPressed = WasControllerButtonPressedThisFrame(ControllerButtonRole.Submit);
        if (!actionPressed && !controllerFallbackPressed)
            return false;

        if (actionPressed && !controllerFallbackPressed && WasActionTriggeredByPointer(m_InteractAction))
            return false;

        m_LastUiInputUsesPointer = false;
        return true;
    }

    bool WasNavigationInteractReleasedThisFrame()
    {
        bool actionReleased = m_InteractAction != null && m_InteractAction.WasReleasedThisFrame();
        bool controllerFallbackReleased = WasControllerButtonReleasedThisFrame(ControllerButtonRole.Submit);
        if (!actionReleased && !controllerFallbackReleased)
            return false;

        if (actionReleased && !controllerFallbackReleased && WasActionTriggeredByPointer(m_InteractAction))
            return false;

        return true;
    }

    bool WasActionTriggeredByPointer(InputAction action)
    {
        InputDevice device = action?.activeControl?.device;
        return device is Mouse || device is UnityEngine.InputSystem.Pointer;
    }

    public bool WasInteractInputPressedThisFrame() => WasInteractPressedThisFrame();

    internal InputAction TableInteractAction => m_InteractAction;

    internal bool WasTableInteractPressedThisFrame()
    {
        if (m_InteractAction == null || !m_InteractAction.enabled) return false;

        foreach (InputControl control in m_InteractAction.controls)
        {
            if (control is not ButtonControl button || !button.device.enabled || !button.wasPressedThisFrame)
                continue;
            if (button.device is Mouse mouse)
            {
                if (mouse == Mouse.current && !IsPointerOverUi(mouse.position.ReadValue())) return true;
            }
            else if (button.device is Keyboard or Gamepad or Joystick)
            {
                return true;
            }
        }
        return false;
    }

    public bool WasCancelInputPressedThisFrame() => WasCancelPressedThisFrame();

    public Vector2 GetUiScreenPosition() => ReadUiScreenPosition();

    public Vector2 GetWorldInteractionScreenPosition() => ReadWorldInteractionScreenPosition();

    internal Vector2 GetTableInteractionScreenPosition() =>
        Cursor.visible && Cursor.lockState != CursorLockMode.Locked && !IsGamepadActive && Mouse.current != null
            ? Mouse.current.position.ReadValue()
            : GetScreenCenter();

    bool TryReadPointerScreenPosition(out Vector2 screenPosition)
    {
        screenPosition = Vector2.zero;

        if (m_LastPointerInteractionFrame == Time.frameCount &&
            m_LastPointerInteractionDevice != null &&
            m_LastPointerInteractionDevice.added)
        {
            screenPosition = m_LastPointerInteractionPosition;
            return true;
        }

        if (m_InteractAction?.activeControl?.device is UnityEngine.InputSystem.Pointer activePointer)
        {
            screenPosition = activePointer.position.ReadValue();
            return true;
        }

        if (m_LastInputDevice is UnityEngine.InputSystem.Pointer lastPointer && lastPointer.added)
        {
            screenPosition = lastPointer.position.ReadValue();
            return true;
        }

        if (m_UiPointAction == null || m_UiPointAction.controls.Count == 0)
            return false;

        screenPosition = m_UiPointAction.ReadValue<Vector2>();
        return true;
    }

    Vector2 ReadUiScreenPosition()
    {
        return TryReadPointerScreenPosition(out Vector2 screenPosition)
            ? screenPosition
            : GetScreenCenter();
    }

    Vector2 ReadWorldInteractionScreenPosition()
    {
        // カメラ操作中はマウス由来の直前座標が残っていても、実操作と同じ画面中央からRaycastする。
        // ゲームパッドもカーソル座標を持たないため同じ扱い。
        if (Cursor.lockState == CursorLockMode.Locked || IsGamepadActive || !m_LastUiInputUsesPointer)
            return GetScreenCenter();

        return ReadUiScreenPosition();
    }

    Vector2 GetScreenCenter()
    {
        return new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
    }

    string GetKeyboardBindingPath(Key key)
    {
        if (key == Key.None)
            return null;

        string keyName = key.ToString();
        if (string.IsNullOrEmpty(keyName))
            return null;

        return $"<Keyboard>/{char.ToLowerInvariant(keyName[0])}{keyName.Substring(1)}";
    }

    void DisposeGlobalHotkeyActions()
    {
        if (m_ToggleUiVisibilityAction != null)
        {
            m_ToggleUiVisibilityAction.Disable();
            m_ToggleUiVisibilityAction.Dispose();
            m_ToggleUiVisibilityAction = null;
        }

        if (m_ScreenshotAction != null)
        {
            m_ScreenshotAction.Disable();
            m_ScreenshotAction.Dispose();
            m_ScreenshotAction = null;
        }

        if (m_FeedbackAction != null)
        {
            m_FeedbackAction.Disable();
            m_FeedbackAction.Dispose();
            m_FeedbackAction = null;
        }
    }

    void DisposeUiInputActions()
    {
        if (m_RadialMenuKeyboardMouseAction != null)
        {
            m_RadialMenuKeyboardMouseAction.started -= OnKeyboardMouseRadialMenuStarted;
            m_RadialMenuKeyboardMouseAction.canceled -= OnKeyboardMouseRadialMenuCanceled;
        }

        CancelKeyboardMouseRadialMenuOwner();
        DisposeUiInputAction(ref m_UiPointAction);
        DisposeUiInputAction(ref m_UiNavigateAction);
        DisposeUiInputAction(ref m_UiSecondaryNavigateAction);
        DisposeUiInputAction(ref m_UiTabAction);
        DisposeUiInputAction(ref m_GameplayMenuAction);
        DisposeUiInputAction(ref m_RadialMenuKeyboardMouseAction);
        DisposeUiInputAction(ref m_InteractAction);
        DisposeUiInputAction(ref m_CancelAction);
        DisposeUiInputAction(ref m_BuildRotateClockwiseAction);
        DisposeUiInputAction(ref m_BuildRotateCounterClockwiseAction);
        DisposeUiInputAction(ref m_BuildCameraRotateAction);
        DisposeUiInputAction(ref m_BuildCameraLookAction);
        DisposeUiInputAction(ref m_BuildAnchorSnapAction);
        DisposeUiInputAction(ref m_ContextMenuAction);
        DisposeUiInputAction(ref m_OpenTerrainAction);
    }

    void CancelKeyboardMouseRadialMenuOwner()
    {
        KeyboardMouseRadialOwner owner = m_KeyboardMouseRadialOwner;
        m_KeyboardMouseRadialOwner = KeyboardMouseRadialOwner.None;

        if (owner == KeyboardMouseRadialOwner.Home)
            m_Home_CameraMoveCtrl?.CancelRadialMenuHold();
        else if (owner == KeyboardMouseRadialOwner.Casino)
            CameraManager.Instance?.Casino_MainCameraCtrl?.CancelRadialMenuHold();

        m_RestoreSettingActionAfterRadialCancel = false;
    }

    void DisposeUiInputAction(ref InputAction action)
    {
        if (action == null) return;
        UnregisterUiInputDeviceTracking(action);
        action.Disable();
        action.Dispose();
        action = null;
    }

    public void ApplySavedKeyBindingOverrides(string overridesJson)
    {
        EnsureKeyBindingController().ApplySaved(overridesJson);
    }

    InputAction IKeyBindingActionProvider.ResolveBuiltInAction(BuiltInKeyBindingAction actionType)
        => ResolveBuiltInKeyBindingAction(actionType);

    string IKeyBindingActionProvider.GetLocalizedText(string fallback)
    {
        if (fallback == "入力待ち...")
            return GetLocalizedCasinoText(m_CasinoTextTable?.KeyBindingWaitingLabel, fallback);

        return fallback;
    }

    Key IKeyBindingActionProvider.FallbackToggleUiVisibilityKey => m_ToggleUiVisibilityKey;

    Key IKeyBindingActionProvider.FallbackScreenshotKey => m_ScreenshotKey;

    InputAction ResolveBuiltInKeyBindingAction(BuiltInKeyBindingAction actionType)
    {
        switch (actionType)
        {
            case BuiltInKeyBindingAction.DisableCamera:
                return GetDisableCameraAction();
            case BuiltInKeyBindingAction.ToggleUiVisibility:
                InitializeGlobalHotkeyActions();
                return m_ToggleUiVisibilityAction;
            case BuiltInKeyBindingAction.Screenshot:
                InitializeGlobalHotkeyActions();
                return m_ScreenshotAction;
            case BuiltInKeyBindingAction.Dash:
                return GetDashAction();
            case BuiltInKeyBindingAction.ZoomIn:
                return GetZoomInAction();
            case BuiltInKeyBindingAction.ZoomOut:
                return GetZoomOutAction();
            case BuiltInKeyBindingAction.MoveUp:
            case BuiltInKeyBindingAction.MoveDown:
            case BuiltInKeyBindingAction.MoveLeft:
            case BuiltInKeyBindingAction.MoveRight:
                return GetMoveAction();
            case BuiltInKeyBindingAction.ItemSliderNext:
                return m_ItemSliderCtrl != null ? m_ItemSliderCtrl.NextItemAction : null;
            case BuiltInKeyBindingAction.ItemSliderPrevious:
                return m_ItemSliderCtrl != null ? m_ItemSliderCtrl.PrevItemAction : null;
            case BuiltInKeyBindingAction.ItemSliderUse:
                return m_ItemSliderCtrl != null ? m_ItemSliderCtrl.UseItemAction : null;
            case BuiltInKeyBindingAction.ItemSliderBulkUse:
                return m_ItemSliderCtrl != null ? m_ItemSliderCtrl.BulkUseAction : null;
            case BuiltInKeyBindingAction.Interact:
                InitializeUiInputActions();
                return m_InteractAction;
            case BuiltInKeyBindingAction.Cancel:
                InitializeUiInputActions();
                return m_CancelAction;
            case BuiltInKeyBindingAction.BuildRotateClockwise:
                InitializeUiInputActions();
                return m_BuildRotateClockwiseAction;
            case BuiltInKeyBindingAction.BuildRotateCounterClockwise:
                InitializeUiInputActions();
                return m_BuildRotateCounterClockwiseAction;
            case BuiltInKeyBindingAction.BuildCameraRotate:
                InitializeUiInputActions();
                return m_BuildCameraRotateAction;
            case BuiltInKeyBindingAction.BuildAnchorSnap:
                InitializeUiInputActions();
                return m_BuildAnchorSnapAction;
            case BuiltInKeyBindingAction.ContextMenu:
                InitializeUiInputActions();
                return m_ContextMenuAction;
            case BuiltInKeyBindingAction.OpenTerrainEditing:
                InitializeUiInputActions();
                return m_OpenTerrainAction;
            case BuiltInKeyBindingAction.RadialMenuKeyboardMouse:
                InitializeUiInputActions();
                return m_RadialMenuKeyboardMouseAction;
            case BuiltInKeyBindingAction.GameplayMenu:
                InitializeUiInputActions();
                return m_GameplayMenuAction;
            case BuiltInKeyBindingAction.SystemMenu:
                return Fixed?.SettingSet?.ShowSettingAction;
            default:
                return null;
        }
    }

    InputAction GetDisableCameraAction()
    {
        if (m_OnCasinoScene && CameraManager.Instance?.Casino_MainCameraCtrl != null)
            return CameraManager.Instance.Casino_MainCameraCtrl.DisableCameraAction;

        if (m_Home_CameraMoveCtrl != null)
            return m_Home_CameraMoveCtrl.DisableCameraAction;

        if (CameraManager.Instance?.Casino_MainCameraCtrl != null)
            return CameraManager.Instance.Casino_MainCameraCtrl.DisableCameraAction;

        return null;
    }

    InputAction GetDashAction()
    {
        if (m_OnCasinoScene && CameraManager.Instance?.Casino_MainCameraCtrl != null)
            return CameraManager.Instance.Casino_MainCameraCtrl.DashAction;

        if (m_Home_CameraMoveCtrl != null)
            return m_Home_CameraMoveCtrl.DashAction;

        if (CameraManager.Instance?.Casino_MainCameraCtrl != null)
            return CameraManager.Instance.Casino_MainCameraCtrl.DashAction;

        return null;
    }

    InputAction GetMoveAction()
    {
        if (m_OnCasinoScene && CameraManager.Instance?.Casino_MainCameraCtrl != null)
            return CameraManager.Instance.Casino_MainCameraCtrl.MoveAction;

        if (m_Home_CameraMoveCtrl != null)
            return m_Home_CameraMoveCtrl.MoveAction;

        if (CameraManager.Instance?.Casino_MainCameraCtrl != null)
            return CameraManager.Instance.Casino_MainCameraCtrl.MoveAction;

        return null;
    }

    InputAction GetZoomInAction()
    {
        if (m_OnCasinoScene && CameraManager.Instance?.Casino_MainCameraCtrl != null)
            return CameraManager.Instance.Casino_MainCameraCtrl.ZoomInAction;

        if (m_Home_CameraMoveCtrl != null)
            return m_Home_CameraMoveCtrl.ZoomInAction;

        if (CameraManager.Instance?.Casino_MainCameraCtrl != null)
            return CameraManager.Instance.Casino_MainCameraCtrl.ZoomInAction;

        return null;
    }

    InputAction GetZoomOutAction()
    {
        if (m_OnCasinoScene && CameraManager.Instance?.Casino_MainCameraCtrl != null)
            return CameraManager.Instance.Casino_MainCameraCtrl.ZoomOutAction;

        if (m_Home_CameraMoveCtrl != null)
            return m_Home_CameraMoveCtrl.ZoomOutAction;

        if (CameraManager.Instance?.Casino_MainCameraCtrl != null)
            return CameraManager.Instance.Casino_MainCameraCtrl.ZoomOutAction;

        return null;
    }
}

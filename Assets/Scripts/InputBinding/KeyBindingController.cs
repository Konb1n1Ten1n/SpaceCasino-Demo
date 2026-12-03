using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.Utilities;
using UnityEngine.UI;

using BuiltInKeyBindingAction = UIcanvasCtrl.BuiltInKeyBindingAction;
using KeyBindingUIItem = UIcanvasCtrl.KeyBindingUIItem;
using SettingUI = UIcanvasCtrl.FixedUI.SettingUI;
using StartSceneUI = UIcanvasCtrl.StartSceneUI;

public class KeyBindingController
{
    readonly IKeyBindingActionProvider m_Provider;
    readonly StartSceneUI m_StartScene;
    readonly SettingUI m_InGameSetting;
    readonly CancellationToken m_CancellationToken;
    readonly Color m_ConflictColor;
    readonly Color m_DefaultBackgroundColor;

    string m_PreviousKeyBindingOverridesJson = string.Empty;
    List<KeyBindingRuntimeTarget> m_CachedTargets;
    InputActionRebindingExtensions.RebindingOperation m_KeyBindingOperation;
    CancellationTokenSource m_ComboRebindCancellationSource;
    KeyBindingUIItem m_RebindingItem;
    BuiltInKeyBindingAction m_RebindingFallbackAction;

    string WaitingKeyBindText =>
        m_Provider?.GetLocalizedText("入力待ち...") ?? "入力待ち...";

    static readonly (BuiltInKeyBindingAction action, int bindingIndex)[] k_BuiltInTargetDefs =
    {
        (BuiltInKeyBindingAction.DisableCamera, 0),
        (BuiltInKeyBindingAction.ToggleUiVisibility, 0),
        (BuiltInKeyBindingAction.Screenshot, 0),
        (BuiltInKeyBindingAction.Dash, 0),
        (BuiltInKeyBindingAction.ZoomIn, 0),
        (BuiltInKeyBindingAction.ZoomOut, 0),
        (BuiltInKeyBindingAction.Interact, 0),
        (BuiltInKeyBindingAction.Cancel, 0),
        (BuiltInKeyBindingAction.BuildRotateClockwise, 0),
        (BuiltInKeyBindingAction.BuildRotateCounterClockwise, 0),
        (BuiltInKeyBindingAction.BuildCameraRotate, 0),
        (BuiltInKeyBindingAction.BuildAnchorSnap, 0),
        (BuiltInKeyBindingAction.ContextMenu, 0),
        (BuiltInKeyBindingAction.OpenTerrainEditing, 2),
        (BuiltInKeyBindingAction.ItemSliderNext, 3),
        (BuiltInKeyBindingAction.ItemSliderPrevious, 3),
        (BuiltInKeyBindingAction.ItemSliderUse, 3),
        (BuiltInKeyBindingAction.ItemSliderBulkUse, 3),
        (BuiltInKeyBindingAction.RadialMenuKeyboardMouse, 0),
        (BuiltInKeyBindingAction.GameplayMenu, 0),
        (BuiltInKeyBindingAction.SystemMenu, 0),
    };

    static readonly (BuiltInKeyBindingAction action, int bindingIndex)[] k_MoveTargetDefs =
    {
        (BuiltInKeyBindingAction.MoveUp, 1),
        (BuiltInKeyBindingAction.MoveDown, 2),
        (BuiltInKeyBindingAction.MoveLeft, 3),
        (BuiltInKeyBindingAction.MoveRight, 4),
    };

    // 同時に有効にならない操作同士は、既定キーが同じでも重複警告の対象外にする
    static readonly HashSet<(BuiltInKeyBindingAction, BuiltInKeyBindingAction)> k_ConflictExemptPairs =
        new HashSet<(BuiltInKeyBindingAction, BuiltInKeyBindingAction)>
    {
        (BuiltInKeyBindingAction.BuildRotateClockwise, BuiltInKeyBindingAction.ItemSliderNext),
        (BuiltInKeyBindingAction.ItemSliderNext, BuiltInKeyBindingAction.BuildRotateClockwise),
        (BuiltInKeyBindingAction.BuildRotateCounterClockwise, BuiltInKeyBindingAction.ItemSliderPrevious),
        (BuiltInKeyBindingAction.ItemSliderPrevious, BuiltInKeyBindingAction.BuildRotateCounterClockwise),
        // ゲームパッドの右/左ショルダーボタンは、建築中の回転操作とアイテムスライダーの使用操作で共有される
        (BuiltInKeyBindingAction.BuildRotateClockwise, BuiltInKeyBindingAction.ItemSliderUse),
        (BuiltInKeyBindingAction.ItemSliderUse, BuiltInKeyBindingAction.BuildRotateClockwise),
        (BuiltInKeyBindingAction.BuildRotateCounterClockwise, BuiltInKeyBindingAction.ItemSliderBulkUse),
        (BuiltInKeyBindingAction.ItemSliderBulkUse, BuiltInKeyBindingAction.BuildRotateCounterClockwise),
        // 通常時はシステムメニュー、モーダル表示中は戻る操作として同じESCを使う。
        (BuiltInKeyBindingAction.SystemMenu, BuiltInKeyBindingAction.Cancel),
        (BuiltInKeyBindingAction.Cancel, BuiltInKeyBindingAction.SystemMenu),
    };

    public bool IsOperationActive => m_RebindingItem != null || m_KeyBindingOperation != null;

    public KeyBindingController(
        IKeyBindingActionProvider provider,
        StartSceneUI startScene,
        SettingUI inGameSetting,
        CancellationToken cancellationToken = default,
        Color conflictColor = default,
        Color defaultBackgroundColor = default)
    {
        m_Provider = provider;
        m_StartScene = startScene;
        m_InGameSetting = inGameSetting;
        m_CancellationToken = cancellationToken;
        m_ConflictColor = conflictColor == default ? Color.red : conflictColor;
        m_DefaultBackgroundColor = defaultBackgroundColor == default ? Color.white : defaultBackgroundColor;
    }

    public void InitializeStartKeyBindingSettings()
    {
        if (m_StartScene == null)
            return;

        RegisterKeyBindingItem(m_StartScene.DisableCameraBinding, BuiltInKeyBindingAction.DisableCamera);
        RegisterKeyBindingItem(m_StartScene.ToggleUiVisibilityBinding, BuiltInKeyBindingAction.ToggleUiVisibility);
        RegisterKeyBindingItem(m_StartScene.DashBinding, BuiltInKeyBindingAction.Dash);
        RegisterKeyBindingGroups(
            m_StartScene.CommonKeyBindings,
            m_StartScene.KbmKeyBindings,
            m_StartScene.GamepadKeyBindings,
            m_StartScene.AdditionalKeyBindings);
        RefreshStartKeyBindingTexts();
    }

    public void InitializeInGameKeyBindingSettings()
    {
        if (m_InGameSetting == null)
            return;

        RegisterKeyBindingItem(m_InGameSetting.DisableCameraBinding, BuiltInKeyBindingAction.DisableCamera);
        RegisterKeyBindingItem(m_InGameSetting.ToggleUiVisibilityBinding, BuiltInKeyBindingAction.ToggleUiVisibility);
        RegisterKeyBindingItem(m_InGameSetting.DashBinding, BuiltInKeyBindingAction.Dash);
        RegisterKeyBindingGroups(
            m_InGameSetting.CommonKeyBindings,
            m_InGameSetting.KbmKeyBindings,
            m_InGameSetting.GamepadKeyBindings,
            m_InGameSetting.AdditionalKeyBindings);
        RefreshInGameKeyBindingTexts();
    }

    public void ApplySaved(string overridesJson)
    {
        ApplyKeyBindingOverridesJson(overridesJson);
        RefreshAllKeyBindingTexts();
    }

    /// <summary>
    /// 全てのキーバインドをデフォルト（オーバーライドなし）に戻す。
    /// </summary>
    public void ResetToDefault()
    {
        ApplyKeyBindingOverridesJson(string.Empty);
        RefreshAllKeyBindingTexts();
    }

    public void WriteToSettings()
    {
        SettingsData settingsData = SaveManager.Instance?.GetSettings();
        if (settingsData == null)
            return;

        settingsData.KeyBindingOverridesJson = SerializeCurrentKeyBindingOverrides();
        TakeSnapshot();
    }

    public void TakeSnapshot()
    {
        m_PreviousKeyBindingOverridesJson = SerializeCurrentKeyBindingOverrides();
    }

    public void RestoreSnapshot()
    {
        CancelOperation();
        ApplyKeyBindingOverridesJson(m_PreviousKeyBindingOverridesJson);
        RefreshAllKeyBindingTexts();
    }

    public void CancelOperation()
    {
        if (m_RebindingItem != null)
        {
            RestoreRebindingItemUi(m_RebindingItem, m_RebindingFallbackAction);
            m_RebindingItem = null;
        }

        CancelKeyBindingOperation();
    }

    public void InvalidateTargetCache()
    {
        m_CachedTargets = null;
    }

    public void RemoveStartKeyBindingListeners()
    {
        if (m_StartScene == null)
            return;

        RemoveKeyBindingListeners(m_StartScene.DisableCameraBinding);
        RemoveKeyBindingListeners(m_StartScene.ToggleUiVisibilityBinding);
        RemoveKeyBindingListeners(m_StartScene.DashBinding);
        RemoveKeyBindingGroupListeners(
            m_StartScene.CommonKeyBindings,
            m_StartScene.KbmKeyBindings,
            m_StartScene.GamepadKeyBindings,
            m_StartScene.AdditionalKeyBindings);
    }

    public void RemoveInGameKeyBindingListeners()
    {
        if (m_InGameSetting == null)
            return;

        RemoveKeyBindingListeners(m_InGameSetting.DisableCameraBinding);
        RemoveKeyBindingListeners(m_InGameSetting.ToggleUiVisibilityBinding);
        RemoveKeyBindingListeners(m_InGameSetting.DashBinding);
        RemoveKeyBindingGroupListeners(
            m_InGameSetting.CommonKeyBindings,
            m_InGameSetting.KbmKeyBindings,
            m_InGameSetting.GamepadKeyBindings,
            m_InGameSetting.AdditionalKeyBindings);
    }

    void RegisterKeyBindingGroups(
        KeyBindingUIItem[] commonBindings,
        KeyBindingUIItem[] kbmBindings,
        KeyBindingUIItem[] gamepadBindings,
        KeyBindingUIItem[] legacyBindings)
    {
        RegisterKeyBindingItems(commonBindings);
        RegisterKeyBindingItems(kbmBindings);
        RegisterKeyBindingItems(gamepadBindings);
        RegisterKeyBindingItems(legacyBindings);
    }

    void RegisterKeyBindingItems(KeyBindingUIItem[] keyBindings)
    {
        if (keyBindings == null)
            return;

        for (int i = 0; i < keyBindings.Length; i++)
            RegisterKeyBindingItem(keyBindings[i], BuiltInKeyBindingAction.None);
    }

    void RegisterKeyBindingItem(KeyBindingUIItem item, BuiltInKeyBindingAction fallbackAction)
    {
        if (item?.ChangeButton == null)
            return;

        BuiltInKeyBindingAction actionType = GetKeyBindingActionType(item, fallbackAction);
        bool canRebind = ResolveKeyBindingAction(item, actionType) != null;

        item.ChangeButton.onClick.RemoveAllListeners();
        item.ChangeButton.interactable = canRebind;
        if (canRebind)
            item.ChangeButton.onClick.AddListener(() => RebindKeyAsync(item, fallbackAction).Forget());
    }

    void RefreshStartKeyBindingTexts()
    {
        if (m_StartScene == null)
            return;

        RefreshKeyBindingText(m_StartScene.DisableCameraBinding, BuiltInKeyBindingAction.DisableCamera);
        RefreshKeyBindingText(m_StartScene.ToggleUiVisibilityBinding, BuiltInKeyBindingAction.ToggleUiVisibility);
        RefreshKeyBindingText(m_StartScene.DashBinding, BuiltInKeyBindingAction.Dash);
        RefreshKeyBindingItemTexts(m_StartScene.CommonKeyBindings);
        RefreshKeyBindingItemTexts(m_StartScene.KbmKeyBindings);
        RefreshKeyBindingItemTexts(m_StartScene.GamepadKeyBindings);
        RefreshKeyBindingItemTexts(m_StartScene.AdditionalKeyBindings);
    }

    void RefreshInGameKeyBindingTexts()
    {
        if (m_InGameSetting == null)
            return;

        RefreshKeyBindingText(m_InGameSetting.DisableCameraBinding, BuiltInKeyBindingAction.DisableCamera);
        RefreshKeyBindingText(m_InGameSetting.ToggleUiVisibilityBinding, BuiltInKeyBindingAction.ToggleUiVisibility);
        RefreshKeyBindingText(m_InGameSetting.DashBinding, BuiltInKeyBindingAction.Dash);
        RefreshKeyBindingItemTexts(m_InGameSetting.CommonKeyBindings);
        RefreshKeyBindingItemTexts(m_InGameSetting.KbmKeyBindings);
        RefreshKeyBindingItemTexts(m_InGameSetting.GamepadKeyBindings);
        RefreshKeyBindingItemTexts(m_InGameSetting.AdditionalKeyBindings);
    }

    void RefreshKeyBindingItemTexts(KeyBindingUIItem[] items)
    {
        if (items == null)
            return;

        for (int i = 0; i < items.Length; i++)
            RefreshKeyBindingText(items[i], BuiltInKeyBindingAction.None);
    }

    void RemoveKeyBindingListeners(KeyBindingUIItem item)
    {
        if (item?.ChangeButton != null)
            item.ChangeButton.onClick.RemoveAllListeners();
    }

    void RemoveKeyBindingListeners(KeyBindingUIItem[] keyBindings)
    {
        if (keyBindings == null)
            return;

        for (int i = 0; i < keyBindings.Length; i++)
            RemoveKeyBindingListeners(keyBindings[i]);
    }

    void RemoveKeyBindingGroupListeners(
        KeyBindingUIItem[] commonBindings,
        KeyBindingUIItem[] kbmBindings,
        KeyBindingUIItem[] gamepadBindings,
        KeyBindingUIItem[] legacyBindings)
    {
        RemoveKeyBindingListeners(commonBindings);
        RemoveKeyBindingListeners(kbmBindings);
        RemoveKeyBindingListeners(gamepadBindings);
        RemoveKeyBindingListeners(legacyBindings);
    }

    void RefreshKeyBindingText(KeyBindingUIItem item, BuiltInKeyBindingAction fallbackAction)
    {
        if (item?.CurrentKeyText == null)
            return;

        BuiltInKeyBindingAction actionType = GetKeyBindingActionType(item, fallbackAction);
        string displayText = GetKeyBindingDisplayText(item, actionType);
        item.CurrentKeyText.text = displayText;
    }

    string GetKeyBindingDisplayText(KeyBindingUIItem item, BuiltInKeyBindingAction actionType)
    {
        InputAction action = ResolveKeyBindingAction(item, actionType);
        int bindingIndex = ResolveBindingIndex(action, item, actionType);
        if (action != null && bindingIndex >= 0)
        {
            string bindingPath = action.bindings[bindingIndex].effectivePath;
            if (string.IsNullOrEmpty(bindingPath))
                bindingPath = action.bindings[bindingIndex].path;
            bindingPath = TryNormalizeDirectionalMoveBindingPath(bindingPath, actionType) ?? bindingPath;

            string displayText = GetHumanReadableBindingPath(bindingPath);
            if (!string.IsNullOrEmpty(displayText))
                return ApplyCompositeModifierDisplayPrefix(action, bindingIndex, displayText);
        }

        if (item != null && !string.IsNullOrEmpty(item.FallbackBindingPath))
        {
            string displayText = GetHumanReadableBindingPath(item.FallbackBindingPath);
            if (!string.IsNullOrEmpty(displayText))
                return displayText;
        }

        Key fallbackKey = item != null && item.FallbackKeyboardKey != Key.None
            ? item.FallbackKeyboardKey
            : GetBuiltInFallbackKey(actionType);

        return fallbackKey != Key.None ? GetKeyDisplayName(fallbackKey) : "-";
    }

    /// <summary>
    /// Modifier パートが実際にバインドされている場合だけ、表示を「Modifier + キー」にする。
    /// </summary>
    string ApplyCompositeModifierDisplayPrefix(InputAction action, int bindingIndex, string displayText)
    {
        string modifierPath = GetCompositeModifierPath(action, bindingIndex);
        if (string.IsNullOrEmpty(modifierPath))
            return displayText;

        string modifierDisplayText = GetHumanReadableBindingPath(modifierPath);
        return string.IsNullOrEmpty(modifierDisplayText) ? displayText : $"{modifierDisplayText} + {displayText}";
    }

    string GetHumanReadableBindingPath(string bindingPath)
    {
        if (string.IsNullOrEmpty(bindingPath))
            return null;

        string displayText = InputControlPath.ToHumanReadableString(
            bindingPath,
            InputControlPath.HumanReadableStringOptions.OmitDevice);

        return string.IsNullOrWhiteSpace(displayText) ? bindingPath : displayText;
    }

    string GetKeyDisplayName(Key key)
    {
        switch (key)
        {
            case Key.Space:
                return "Space";
            case Key.Escape:
                return "Escape";
            case Key.LeftShift:
                return "Left Shift";
            case Key.RightShift:
                return "Right Shift";
            case Key.LeftCtrl:
                return "Left Ctrl";
            case Key.RightCtrl:
                return "Right Ctrl";
            case Key.LeftAlt:
                return "Left Alt";
            case Key.RightAlt:
                return "Right Alt";
            default:
                return key.ToString();
        }
    }

    BuiltInKeyBindingAction GetKeyBindingActionType(KeyBindingUIItem item, BuiltInKeyBindingAction fallbackAction)
    {
        if (item != null && item.BuiltInAction != BuiltInKeyBindingAction.None)
            return item.BuiltInAction;

        return fallbackAction;
    }

    InputAction ResolveKeyBindingAction(KeyBindingUIItem item, BuiltInKeyBindingAction actionType)
    {
        if (item?.ActionReference != null && item.ActionReference.action != null)
            return item.ActionReference.action;

        if (actionType != BuiltInKeyBindingAction.None)
            return m_Provider.ResolveBuiltInAction(actionType);

        if (item?.Action != null && item.Action.bindings.Count > 0)
            return item.Action;

        return null;
    }

    int ResolveBindingIndex(InputAction action, KeyBindingUIItem item, BuiltInKeyBindingAction actionType)
    {
        if (action == null || action.bindings.Count == 0)
            return -1;

        if (IsMoveKeyBindingAction(actionType))
        {
            int moveBindingIndex = ResolveMoveBindingIndex(action, item, actionType);
            if (moveBindingIndex >= 0)
                return moveBindingIndex;
        }

        int defaultBuiltInBindingIndex = ResolveDefaultBuiltInBindingIndex(action, item, actionType);
        if (defaultBuiltInBindingIndex >= 0)
            return defaultBuiltInBindingIndex;

        if (item != null && item.BindingIndex >= 0 && item.BindingIndex < action.bindings.Count)
        {
            InputBinding targetBinding = action.bindings[item.BindingIndex];
            if (!targetBinding.isComposite)
                return item.BindingIndex;
        }

        for (int i = 0; i < action.bindings.Count; i++)
        {
            if (!action.bindings[i].isComposite)
                return i;
        }

        return 0;
    }

    int ResolveDefaultBuiltInBindingIndex(InputAction action, KeyBindingUIItem item, BuiltInKeyBindingAction actionType)
    {
        if (!IsItemSliderKeyBindingAction(actionType))
            return -1;

        if (item != null && item.BindingIndex >= 0 && item.BindingIndex < action.bindings.Count && !action.bindings[item.BindingIndex].isComposite)
            return item.BindingIndex;

        if (item != null &&
            !string.IsNullOrEmpty(item.FallbackBindingPath) &&
            item.FallbackBindingPath.IndexOf("Gamepad", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            return action.bindings.Count > 0 && !action.bindings[0].isComposite ? 0 : -1;
        }

        int preferredIndex = GetDefaultItemSliderKeyboardBindingIndex(actionType);
        if (preferredIndex >= 0 && preferredIndex < action.bindings.Count && !action.bindings[preferredIndex].isComposite)
            return preferredIndex;

        return -1;
    }

    bool IsItemSliderKeyBindingAction(BuiltInKeyBindingAction actionType)
    {
        return actionType == BuiltInKeyBindingAction.ItemSliderNext ||
               actionType == BuiltInKeyBindingAction.ItemSliderPrevious ||
               actionType == BuiltInKeyBindingAction.ItemSliderUse ||
               actionType == BuiltInKeyBindingAction.ItemSliderBulkUse;
    }

    int GetDefaultItemSliderKeyboardBindingIndex(BuiltInKeyBindingAction actionType)
    {
        switch (actionType)
        {
            case BuiltInKeyBindingAction.ItemSliderNext:
            case BuiltInKeyBindingAction.ItemSliderPrevious:
            case BuiltInKeyBindingAction.ItemSliderUse:
            case BuiltInKeyBindingAction.ItemSliderBulkUse:
                return 3;
            default:
                return -1;
        }
    }

    bool IsMoveKeyBindingAction(BuiltInKeyBindingAction actionType)
    {
        return actionType == BuiltInKeyBindingAction.MoveUp ||
               actionType == BuiltInKeyBindingAction.MoveDown ||
               actionType == BuiltInKeyBindingAction.MoveLeft ||
               actionType == BuiltInKeyBindingAction.MoveRight;
    }

    int ResolveMoveBindingIndex(InputAction action, KeyBindingUIItem item, BuiltInKeyBindingAction actionType)
    {
        string partName = GetMoveCompositePartName(actionType);
        if (string.IsNullOrEmpty(partName))
            return -1;

        if (item != null && item.BindingIndex >= 0 && item.BindingIndex < action.bindings.Count)
        {
            InputBinding targetBinding = action.bindings[item.BindingIndex];
            if (targetBinding.isPartOfComposite && string.Equals(targetBinding.name, partName, StringComparison.OrdinalIgnoreCase))
                return item.BindingIndex;
        }

        bool preferGamepad = item != null &&
            !string.IsNullOrEmpty(item.FallbackBindingPath) &&
            item.FallbackBindingPath.IndexOf("Gamepad", StringComparison.OrdinalIgnoreCase) >= 0;

        if (preferGamepad)
        {
            int gamepadIndex = FindBindingIndexByPath(action, GetGamepadMoveBindingPath(actionType));
            if (gamepadIndex >= 0)
                return gamepadIndex;
        }

        for (int i = 0; i < action.bindings.Count; i++)
        {
            InputBinding binding = action.bindings[i];
            if (binding.isPartOfComposite && string.Equals(binding.name, partName, StringComparison.OrdinalIgnoreCase))
                return i;
        }

        return -1;
    }

    string GetGamepadMoveBindingPath(BuiltInKeyBindingAction actionType)
    {
        switch (actionType)
        {
            case BuiltInKeyBindingAction.MoveUp:
                return "<Gamepad>/leftStick/up";
            case BuiltInKeyBindingAction.MoveDown:
                return "<Gamepad>/leftStick/down";
            case BuiltInKeyBindingAction.MoveLeft:
                return "<Gamepad>/leftStick/left";
            case BuiltInKeyBindingAction.MoveRight:
                return "<Gamepad>/leftStick/right";
            default:
                return null;
        }
    }

    int FindBindingIndexByPath(InputAction action, string bindingPath)
    {
        if (action == null || string.IsNullOrEmpty(bindingPath))
            return -1;

        for (int i = 0; i < action.bindings.Count; i++)
        {
            InputBinding binding = action.bindings[i];
            if (string.Equals(binding.effectivePath, bindingPath, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(binding.path, bindingPath, StringComparison.OrdinalIgnoreCase))
                return i;
        }

        return -1;
    }

    string GetMoveCompositePartName(BuiltInKeyBindingAction actionType)
    {
        switch (actionType)
        {
            case BuiltInKeyBindingAction.MoveUp:
                return "Up";
            case BuiltInKeyBindingAction.MoveDown:
                return "Down";
            case BuiltInKeyBindingAction.MoveLeft:
                return "Left";
            case BuiltInKeyBindingAction.MoveRight:
                return "Right";
            default:
                return null;
        }
    }

    Key GetBuiltInFallbackKey(BuiltInKeyBindingAction actionType)
    {
        switch (actionType)
        {
            case BuiltInKeyBindingAction.DisableCamera:
                return Key.Space;
            case BuiltInKeyBindingAction.ToggleUiVisibility:
                return m_Provider.FallbackToggleUiVisibilityKey;
            case BuiltInKeyBindingAction.Screenshot:
                return m_Provider.FallbackScreenshotKey;
            case BuiltInKeyBindingAction.Dash:
                return Key.LeftShift;
            case BuiltInKeyBindingAction.Cancel:
            case BuiltInKeyBindingAction.SystemMenu:
                return Key.Escape;
            case BuiltInKeyBindingAction.GameplayMenu:
                return Key.Tab;
            case BuiltInKeyBindingAction.RadialMenuKeyboardMouse:
                return Key.R;
            case BuiltInKeyBindingAction.BuildRotateClockwise:
                return Key.E;
            case BuiltInKeyBindingAction.BuildRotateCounterClockwise:
                return Key.Q;
            case BuiltInKeyBindingAction.BuildAnchorSnap:
                return Key.LeftShift;
            case BuiltInKeyBindingAction.ItemSliderNext:
                return Key.E;
            case BuiltInKeyBindingAction.ItemSliderPrevious:
                return Key.Q;
            case BuiltInKeyBindingAction.ItemSliderUse:
            case BuiltInKeyBindingAction.ItemSliderBulkUse:
                return Key.F;
            default:
                return Key.None;
        }
    }

    async UniTask RebindKeyAsync(KeyBindingUIItem item, BuiltInKeyBindingAction fallbackAction)
    {
        if (item == null || m_RebindingItem != null)
            return;

        BuiltInKeyBindingAction actionType = GetKeyBindingActionType(item, fallbackAction);
        InputAction action = ResolveKeyBindingAction(item, actionType);
        int bindingIndex = ResolveBindingIndex(action, item, actionType);
        if (action == null || bindingIndex < 0)
        {
            RefreshKeyBindingText(item, fallbackAction);
            return;
        }

        int modifierPartIndex = FindCompositeSiblingPartIndex(action, bindingIndex, "Modifier");
        if (modifierPartIndex >= 0)
        {
            await RebindComboKeyAsync(item, fallbackAction, action, bindingIndex, modifierPartIndex);
            return;
        }

        m_RebindingItem = item;
        m_RebindingFallbackAction = fallbackAction;

        bool wasEnabled = action.enabled;
        if (wasEnabled)
            action.Disable();

        if (item.ChangeButton != null)
            item.ChangeButton.interactable = false;
        if (item.CurrentKeyText != null)
            item.CurrentKeyText.text = WaitingKeyBindText;

        InputBinding previousBinding = action.bindings[bindingIndex];
        bool previousHasOverride = previousBinding.hasOverrides;
        string previousOverridePath = previousBinding.overridePath;

        UniTaskCompletionSource<bool> completion = new UniTaskCompletionSource<bool>();
        var operation = action.PerformInteractiveRebinding(bindingIndex)
            .WithControlsExcluding("<Mouse>/position")
            .WithControlsExcluding("<Mouse>/delta")
            .WithCancelingThrough("<Keyboard>/escape")
            .OnCancel(_ => completion.TrySetResult(false))
            .OnComplete(rebindingOperation =>
            {
                InputBinding targetBinding = action.bindings[bindingIndex];
                string currentPath = targetBinding.overridePath ?? targetBinding.path;
                string partName = targetBinding.name?.ToLowerInvariant();

                if (!string.IsNullOrEmpty(currentPath) &&
                   (partName == "up" || partName == "down" || partName == "left" || partName == "right"))
                {
                    if (currentPath.EndsWith("/y", StringComparison.OrdinalIgnoreCase) ||
                        currentPath.EndsWith("/x", StringComparison.OrdinalIgnoreCase))
                    {
                        string newPath = currentPath.Substring(0, currentPath.Length - 2) + "/" + partName;
                        action.ApplyBindingOverride(bindingIndex, newPath);
                    }
                    else if (currentPath.EndsWith("/up", StringComparison.OrdinalIgnoreCase) ||
                             currentPath.EndsWith("/down", StringComparison.OrdinalIgnoreCase) ||
                             currentPath.EndsWith("/left", StringComparison.OrdinalIgnoreCase) ||
                             currentPath.EndsWith("/right", StringComparison.OrdinalIgnoreCase))
                    {
                        int lastSlash = currentPath.LastIndexOf('/');
                        if (lastSlash >= 0)
                        {
                            string newPath = currentPath.Substring(0, lastSlash) + "/" + partName;
                            action.ApplyBindingOverride(bindingIndex, newPath);
                        }
                    }
                    else
                    {
                        NormalizeMoveBindingOverride(action, bindingIndex, actionType, rebindingOperation.selectedControl);
                    }
                }
                else
                {
                    NormalizeMoveBindingOverride(action, bindingIndex, actionType, rebindingOperation.selectedControl);
                }

                // 他の非除外アクションと同じキーになっていた場合は、直前の設定へ戻す
                if (HasConflictAfterRebind(item, actionType))
                {
                    if (previousHasOverride)
                        action.ApplyBindingOverride(bindingIndex, previousOverridePath);
                    else
                        action.RemoveBindingOverride(bindingIndex);
                }

                completion.TrySetResult(true);
            });

        m_KeyBindingOperation = operation;
        operation.Start();

        try
        {
            await completion.Task.AttachExternalCancellation(m_CancellationToken);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (m_KeyBindingOperation == operation)
            {
                m_KeyBindingOperation = null;
                operation.Dispose();
            }

            try
            {
                if (wasEnabled && action != null)
                    action.Enable();
            }
            catch (ObjectDisposedException)
            {
            }

            RestoreRebindingItemUi(item, fallbackAction);
            m_RebindingItem = null;
        }
    }

    async UniTask RebindComboKeyAsync(KeyBindingUIItem item, BuiltInKeyBindingAction fallbackAction, InputAction action, int bindingIndex, int modifierPartIndex)
    {
        m_RebindingItem = item;
        m_RebindingFallbackAction = fallbackAction;

        bool wasEnabled = action.enabled;
        if (wasEnabled)
            action.Disable();

        if (item.ChangeButton != null)
            item.ChangeButton.interactable = false;
        if (item.CurrentKeyText != null)
            item.CurrentKeyText.text = WaitingKeyBindText;

        InputBinding previousMainBinding = action.bindings[bindingIndex];
        bool previousMainHasOverride = previousMainBinding.hasOverrides;
        string previousMainOverridePath = previousMainBinding.overridePath;

        InputBinding previousModifierBinding = action.bindings[modifierPartIndex];
        bool previousModifierHasOverride = previousModifierBinding.hasOverrides;
        string previousModifierOverridePath = previousModifierBinding.overridePath;

        var comboCancellationSource = CancellationTokenSource.CreateLinkedTokenSource(m_CancellationToken);
        m_ComboRebindCancellationSource = comboCancellationSource;

        try
        {
            KeyComboCaptureResult result = await CaptureComboKeyPressAsync(comboCancellationSource.Token);
            if (!result.Canceled)
            {
                action.ApplyBindingOverride(bindingIndex, result.MainPath);
                action.ApplyBindingOverride(modifierPartIndex, result.ModifierPath ?? string.Empty);

                // 他の非除外アクションと同じキーになっていた場合は、直前の設定へ戻す
                BuiltInKeyBindingAction actionType = GetKeyBindingActionType(item, fallbackAction);
                if (HasConflictAfterRebind(item, actionType))
                {
                    RestoreComboOverride(action, bindingIndex, previousMainHasOverride, previousMainOverridePath);
                    RestoreComboOverride(action, modifierPartIndex, previousModifierHasOverride, previousModifierOverridePath);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (m_ComboRebindCancellationSource == comboCancellationSource)
                m_ComboRebindCancellationSource = null;
            comboCancellationSource.Dispose();

            try
            {
                if (wasEnabled && action != null)
                    action.Enable();
            }
            catch (ObjectDisposedException)
            {
            }

            RestoreRebindingItemUi(item, fallbackAction);
            if (m_RebindingItem == item)
                m_RebindingItem = null;
        }
    }

    void RestoreComboOverride(InputAction action, int bindingIndex, bool hadOverride, string overridePath)
    {
        if (hadOverride)
            action.ApplyBindingOverride(bindingIndex, overridePath);
        else
            action.RemoveBindingOverride(bindingIndex);
    }

    struct KeyComboCaptureResult
    {
        public bool Canceled;
        public string MainPath;
        public string ModifierPath;
    }

    /// <summary>
    /// キーボード入力をポーリングし、単一キーまたは修飾キーとメインキーの同時押しを検出する。
    /// </summary>
    async UniTask<KeyComboCaptureResult> CaptureComboKeyPressAsync(CancellationToken cancellationToken)
    {
        Keyboard keyboard = Keyboard.current;
        if (keyboard == null)
            return new KeyComboCaptureResult { Canceled = true };

        KeyControl heldModifier = null;

        while (true)
        {
            await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);

            if (keyboard.escapeKey.wasPressedThisFrame)
                return new KeyComboCaptureResult { Canceled = true };

            if (heldModifier != null && !heldModifier.isPressed)
            {
                return new KeyComboCaptureResult
                {
                    Canceled = false,
                    MainPath = $"<Keyboard>/{heldModifier.name}",
                    ModifierPath = null
                };
            }

            ReadOnlyArray<KeyControl> allKeys = keyboard.allKeys;
            for (int i = 0; i < allKeys.Count; i++)
            {
                KeyControl key = allKeys[i];
                if (!key.wasPressedThisFrame || key == keyboard.escapeKey)
                    continue;

                if (heldModifier == null && IsModifierKey(key.keyCode))
                {
                    heldModifier = key;
                    continue;
                }

                if (heldModifier != null && key != heldModifier)
                {
                    return new KeyComboCaptureResult
                    {
                        Canceled = false,
                        MainPath = $"<Keyboard>/{key.name}",
                        ModifierPath = $"<Keyboard>/{heldModifier.name}"
                    };
                }

                if (heldModifier == null)
                {
                    return new KeyComboCaptureResult
                    {
                        Canceled = false,
                        MainPath = $"<Keyboard>/{key.name}",
                        ModifierPath = null
                    };
                }
            }
        }
    }

    bool IsModifierKey(Key key)
    {
        return key == Key.LeftShift || key == Key.RightShift ||
               key == Key.LeftCtrl || key == Key.RightCtrl ||
               key == Key.LeftAlt || key == Key.RightAlt;
    }

    void RestoreRebindingItemUi(KeyBindingUIItem item, BuiltInKeyBindingAction fallbackAction)
    {
        if (item == null)
            return;

        if (item.ChangeButton != null)
            item.ChangeButton.interactable = true;

        RefreshKeyBindingText(item, fallbackAction);
        RefreshAllConflictHighlights();
    }

    bool HasConflictAfterRebind(KeyBindingUIItem item, BuiltInKeyBindingAction actionType)
    {
        InputAction action = ResolveKeyBindingAction(item, actionType);
        int bindingIndex = ResolveBindingIndex(action, item, actionType);
        if (action == null || bindingIndex < 0 || bindingIndex >= action.bindings.Count)
            return false;

        string path = GetComparableBindingPath(action, bindingIndex, actionType);
        if (string.IsNullOrEmpty(path))
            return false;

        List<KeyBindingUIItem> allItems = new List<KeyBindingUIItem>();
        allItems.AddRange(CollectKeyBindingUIItems(m_StartScene));
        allItems.AddRange(CollectKeyBindingUIItems(m_InGameSetting));

        for (int i = 0; i < allItems.Count; i++)
        {
            KeyBindingUIItem other = allItems[i];
            if (other == item) continue;

            BuiltInKeyBindingAction otherActionType = GetKeyBindingActionType(other, BuiltInKeyBindingAction.None);
            InputAction otherAction = ResolveKeyBindingAction(other, otherActionType);
            int otherBindingIndex = ResolveBindingIndex(otherAction, other, otherActionType);
            if (otherAction == null || otherBindingIndex < 0 || otherBindingIndex >= otherAction.bindings.Count) continue;
            if (IsSameBindingTarget(action, bindingIndex, otherAction, otherBindingIndex)) continue;
            if (IsConflictExempt(actionType, otherActionType)) continue;

            string otherPath = GetComparableBindingPath(otherAction, otherBindingIndex, otherActionType);
            if (string.Equals(path, otherPath, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    void CancelKeyBindingOperation()
    {
        m_ComboRebindCancellationSource?.Cancel();

        var operation = m_KeyBindingOperation;
        if (operation == null)
            return;

        m_KeyBindingOperation = null;
        operation.Cancel();
        operation.Dispose();
    }

    void NormalizeMoveBindingOverride(InputAction action, int bindingIndex, BuiltInKeyBindingAction actionType, InputControl selectedControl)
    {
        if (action == null || bindingIndex < 0 || bindingIndex >= action.bindings.Count)
            return;
        if (!IsMoveKeyBindingAction(actionType))
            return;

        string normalizedPath = TryGetDirectionalMoveBindingPath(selectedControl, actionType);
        if (string.IsNullOrEmpty(normalizedPath))
            normalizedPath = TryNormalizeDirectionalMoveBindingPath(action.bindings[bindingIndex].effectivePath, actionType);
        if (string.IsNullOrEmpty(normalizedPath))
            return;

        action.ApplyBindingOverride(bindingIndex, normalizedPath);
    }

    string TryGetDirectionalMoveBindingPath(InputControl selectedControl, BuiltInKeyBindingAction actionType)
    {
        if (selectedControl == null)
            return null;

        if (selectedControl is StickControl stick)
        {
            Vector2 value = stick.ReadValue();
            string stickName = GetStickControlName(stick);
            return BuildDirectionalMoveBindingPath(stickName, GetMoveDirectionFromVector(value, actionType));
        }

        if (selectedControl is DpadControl dpad)
        {
            return BuildDirectionalMoveBindingPath("dpad", GetMoveDirectionFromVector(dpad.ReadValue(), actionType));
        }

        if (selectedControl is AxisControl axis)
        {
            string path = TryNormalizeDirectionalMoveBindingPath(axis.path, actionType, axis.ReadValue());
            if (!string.IsNullOrEmpty(path))
                return path;
        }

        return TryNormalizeDirectionalMoveBindingPath(selectedControl.path, actionType);
    }

    string TryNormalizeDirectionalMoveBindingPath(string bindingPath, BuiltInKeyBindingAction actionType, float axisValue = 0f)
    {
        if (!IsMoveKeyBindingAction(actionType))
            return null;
        if (string.IsNullOrEmpty(bindingPath))
            return null;

        string normalizedPath = bindingPath.Replace('\\', '/');
        string stickName = null;
        string axisName = null;

        if (normalizedPath.IndexOf("leftStick", StringComparison.OrdinalIgnoreCase) >= 0)
            stickName = "leftStick";
        else if (normalizedPath.IndexOf("rightStick", StringComparison.OrdinalIgnoreCase) >= 0)
            stickName = "rightStick";
        else if (normalizedPath.IndexOf("dpad", StringComparison.OrdinalIgnoreCase) >= 0)
            stickName = "dpad";

        if (normalizedPath.EndsWith("/x", StringComparison.OrdinalIgnoreCase))
            axisName = "x";
        else if (normalizedPath.EndsWith("/y", StringComparison.OrdinalIgnoreCase))
            axisName = "y";

        if (string.IsNullOrEmpty(stickName))
            return null;

        string direction = GetExplicitMoveDirection(normalizedPath);
        if (string.IsNullOrEmpty(direction) && !string.IsNullOrEmpty(axisName))
            direction = GetMoveDirectionFromAxis(axisName, axisValue, actionType);

        return BuildDirectionalMoveBindingPath(stickName, direction);
    }

    string GetStickControlName(StickControl stick)
    {
        string path = stick?.path;
        if (!string.IsNullOrEmpty(path) && path.IndexOf("rightStick", StringComparison.OrdinalIgnoreCase) >= 0)
            return "rightStick";

        return "leftStick";
    }

    string GetExplicitMoveDirection(string bindingPath)
    {
        if (bindingPath.EndsWith("/up", StringComparison.OrdinalIgnoreCase))
            return "up";
        if (bindingPath.EndsWith("/down", StringComparison.OrdinalIgnoreCase))
            return "down";
        if (bindingPath.EndsWith("/left", StringComparison.OrdinalIgnoreCase))
            return "left";
        if (bindingPath.EndsWith("/right", StringComparison.OrdinalIgnoreCase))
            return "right";

        return null;
    }

    string GetMoveDirectionFromVector(Vector2 value, BuiltInKeyBindingAction fallbackActionType)
    {
        if (Mathf.Abs(value.x) > Mathf.Abs(value.y))
            return value.x < 0f ? "left" : "right";
        if (Mathf.Abs(value.y) > 0f)
            return value.y < 0f ? "down" : "up";

        return GetFallbackMoveDirection(fallbackActionType);
    }

    string GetMoveDirectionFromAxis(string axisName, float axisValue, BuiltInKeyBindingAction fallbackActionType)
    {
        if (string.Equals(axisName, "x", StringComparison.OrdinalIgnoreCase))
        {
            if (Mathf.Abs(axisValue) > Mathf.Epsilon)
                return axisValue < 0f ? "left" : "right";

            return fallbackActionType == BuiltInKeyBindingAction.MoveLeft ? "left" : "right";
        }

        if (string.Equals(axisName, "y", StringComparison.OrdinalIgnoreCase))
        {
            if (Mathf.Abs(axisValue) > Mathf.Epsilon)
                return axisValue < 0f ? "down" : "up";

            return fallbackActionType == BuiltInKeyBindingAction.MoveDown ? "down" : "up";
        }

        return GetFallbackMoveDirection(fallbackActionType);
    }

    string GetFallbackMoveDirection(BuiltInKeyBindingAction actionType)
    {
        switch (actionType)
        {
            case BuiltInKeyBindingAction.MoveUp:
                return "up";
            case BuiltInKeyBindingAction.MoveDown:
                return "down";
            case BuiltInKeyBindingAction.MoveLeft:
                return "left";
            case BuiltInKeyBindingAction.MoveRight:
                return "right";
            default:
                return null;
        }
    }

    string BuildDirectionalMoveBindingPath(string stickName, string direction)
    {
        if (string.IsNullOrEmpty(stickName) || string.IsNullOrEmpty(direction))
            return null;

        return $"<Gamepad>/{stickName}/{direction}";
    }

    string SerializeCurrentKeyBindingOverrides()
    {
        KeyBindingOverrideCollection collection = new KeyBindingOverrideCollection();
        List<KeyBindingRuntimeTarget> targets = CollectKeyBindingTargets();

        for (int i = 0; i < targets.Count; i++)
        {
            KeyBindingRuntimeTarget target = targets[i];
            if (!IsValidKeyBindingTarget(target))
                continue;

            InputBinding binding = target.Action.bindings[target.BindingIndex];
            collection.Bindings.Add(new KeyBindingOverrideEntry
            {
                ActionKey = target.ActionKey,
                BindingIndex = target.BindingIndex,
                HasOverride = binding.overridePath != null,
                OverridePath = binding.overridePath ?? string.Empty
            });
        }

        return JsonUtility.ToJson(collection);
    }

    void ApplyKeyBindingOverridesJson(string overridesJson)
    {
        List<KeyBindingRuntimeTarget> targets = CollectKeyBindingTargets();
        if (targets.Count == 0)
            return;

        KeyBindingOverrideCollection collection = null;
        if (!string.IsNullOrWhiteSpace(overridesJson))
        {
            try
            {
                collection = JsonUtility.FromJson<KeyBindingOverrideCollection>(overridesJson);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[KeyBinding] Failed to load binding overrides: {e.Message}");
                return;
            }
        }

        Dictionary<string, KeyBindingRuntimeTarget> targetLookup = new Dictionary<string, KeyBindingRuntimeTarget>();
        for (int i = 0; i < targets.Count; i++)
        {
            KeyBindingRuntimeTarget target = targets[i];
            if (!IsValidKeyBindingTarget(target))
                continue;

            string key = GetKeyBindingTargetLookupKey(target.ActionKey, target.BindingIndex);
            if (!targetLookup.ContainsKey(key))
                targetLookup.Add(key, target);

            SetBindingOverride(target, false, string.Empty);
        }

        if (collection?.Bindings == null)
            return;

        bool legacyBindings = !collection.Bindings.Exists(entry =>
            entry != null && entry.ActionKey == "BuiltIn:GameplayMenu");

        for (int i = 0; i < collection.Bindings.Count; i++)
        {
            KeyBindingOverrideEntry entry = collection.Bindings[i];
            if (entry == null || string.IsNullOrEmpty(entry.ActionKey))
                continue;

            string key = GetKeyBindingTargetLookupKey(entry.ActionKey, entry.BindingIndex);
            if (!targetLookup.TryGetValue(key, out KeyBindingRuntimeTarget target))
                continue;

            // 旧設定でTabを明示指定した操作だけ、新しいメニューの既定Tabと競合しないよう戻す。
            if (legacyBindings && entry.HasOverride &&
                string.Equals(entry.OverridePath, "<Keyboard>/tab", StringComparison.OrdinalIgnoreCase))
                continue;

            string overridePath = NormalizeSavedKeyBindingOverride(entry.ActionKey, entry.OverridePath);
            SetBindingOverride(target, entry.HasOverride, overridePath);
        }
    }

    string NormalizeSavedKeyBindingOverride(string actionKey, string overridePath)
    {
        if (string.IsNullOrEmpty(overridePath))
            return overridePath;

        if (!TryGetBuiltInKeyBindingAction(actionKey, out BuiltInKeyBindingAction actionType))
            return overridePath;
        if (!IsMoveKeyBindingAction(actionType))
            return overridePath;

        return TryNormalizeDirectionalMoveBindingPath(overridePath, actionType) ?? overridePath;
    }

    bool TryGetBuiltInKeyBindingAction(string actionKey, out BuiltInKeyBindingAction actionType)
    {
        actionType = BuiltInKeyBindingAction.None;
        const string prefix = "BuiltIn:";
        if (string.IsNullOrEmpty(actionKey) ||
            !actionKey.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            return false;

        string actionName = actionKey.Substring(prefix.Length);
        return Enum.TryParse(actionName, out actionType);
    }

    List<KeyBindingRuntimeTarget> CollectKeyBindingTargets()
    {
        if (m_CachedTargets != null)
            return m_CachedTargets;

        List<KeyBindingRuntimeTarget> targets = new List<KeyBindingRuntimeTarget>();
        HashSet<string> registeredKeys = new HashSet<string>();

        for (int i = 0; i < k_BuiltInTargetDefs.Length; i++)
        {
            var (actionType, bindingIndex) = k_BuiltInTargetDefs[i];
            AddKeyBindingTarget(targets, registeredKeys, actionType,
                m_Provider.ResolveBuiltInAction(actionType), bindingIndex);
        }

        InputAction moveAction = m_Provider.ResolveBuiltInAction(BuiltInKeyBindingAction.MoveUp);
        for (int i = 0; i < k_MoveTargetDefs.Length; i++)
        {
            var (actionType, bindingIndex) = k_MoveTargetDefs[i];
            AddKeyBindingTarget(targets, registeredKeys, actionType, moveAction, bindingIndex);
        }

        if (m_StartScene != null)
        {
            AddKeyBindingTarget(targets, registeredKeys, m_StartScene.DisableCameraBinding, BuiltInKeyBindingAction.DisableCamera);
            AddKeyBindingTarget(targets, registeredKeys, m_StartScene.ToggleUiVisibilityBinding, BuiltInKeyBindingAction.ToggleUiVisibility);
            AddKeyBindingTarget(targets, registeredKeys, m_StartScene.DashBinding, BuiltInKeyBindingAction.Dash);
            AddKeyBindingGroupTargets(
                targets,
                registeredKeys,
                m_StartScene.CommonKeyBindings,
                m_StartScene.KbmKeyBindings,
                m_StartScene.GamepadKeyBindings,
                m_StartScene.AdditionalKeyBindings);
        }

        if (m_InGameSetting != null)
        {
            AddKeyBindingTarget(targets, registeredKeys, m_InGameSetting.DisableCameraBinding, BuiltInKeyBindingAction.DisableCamera);
            AddKeyBindingTarget(targets, registeredKeys, m_InGameSetting.ToggleUiVisibilityBinding, BuiltInKeyBindingAction.ToggleUiVisibility);
            AddKeyBindingTarget(targets, registeredKeys, m_InGameSetting.DashBinding, BuiltInKeyBindingAction.Dash);
            AddKeyBindingGroupTargets(
                targets,
                registeredKeys,
                m_InGameSetting.CommonKeyBindings,
                m_InGameSetting.KbmKeyBindings,
                m_InGameSetting.GamepadKeyBindings,
                m_InGameSetting.AdditionalKeyBindings);
        }

        m_CachedTargets = targets;
        return m_CachedTargets;
    }

    void AddKeyBindingTargets(List<KeyBindingRuntimeTarget> targets, HashSet<string> registeredKeys, KeyBindingUIItem[] items)
    {
        if (items == null)
            return;

        for (int i = 0; i < items.Length; i++)
            AddKeyBindingTarget(targets, registeredKeys, items[i], BuiltInKeyBindingAction.None);
    }

    void AddKeyBindingGroupTargets(
        List<KeyBindingRuntimeTarget> targets,
        HashSet<string> registeredKeys,
        KeyBindingUIItem[] commonBindings,
        KeyBindingUIItem[] kbmBindings,
        KeyBindingUIItem[] gamepadBindings,
        KeyBindingUIItem[] legacyBindings)
    {
        AddKeyBindingTargets(targets, registeredKeys, commonBindings);
        AddKeyBindingTargets(targets, registeredKeys, kbmBindings);
        AddKeyBindingTargets(targets, registeredKeys, gamepadBindings);
        AddKeyBindingTargets(targets, registeredKeys, legacyBindings);
    }

    void AddKeyBindingTarget(List<KeyBindingRuntimeTarget> targets, HashSet<string> registeredKeys, BuiltInKeyBindingAction actionType, InputAction action, int bindingIndex)
    {
        if (actionType == BuiltInKeyBindingAction.None || action == null)
            return;

        AddKeyBindingTarget(targets, registeredKeys, $"BuiltIn:{actionType}", action, bindingIndex);
    }

    void AddKeyBindingTarget(List<KeyBindingRuntimeTarget> targets, HashSet<string> registeredKeys, KeyBindingUIItem item, BuiltInKeyBindingAction fallbackAction)
    {
        if (item == null)
            return;

        BuiltInKeyBindingAction actionType = GetKeyBindingActionType(item, fallbackAction);
        InputAction action = ResolveKeyBindingAction(item, actionType);
        int bindingIndex = ResolveBindingIndex(action, item, actionType);
        string actionKey = GetKeyBindingActionKey(item, action, actionType);

        AddKeyBindingTarget(targets, registeredKeys, actionKey, action, bindingIndex);

        // OptionalModifier などの Modifier パートも保存/復元対象に含める。
        int modifierPartIndex = FindCompositeSiblingPartIndex(action, bindingIndex, "Modifier");
        if (modifierPartIndex >= 0 && !string.IsNullOrEmpty(actionKey))
            AddKeyBindingTarget(targets, registeredKeys, $"{actionKey}#Modifier", action, modifierPartIndex);
    }

    void AddKeyBindingTarget(List<KeyBindingRuntimeTarget> targets, HashSet<string> registeredKeys, string actionKey, InputAction action, int bindingIndex)
    {
        if (string.IsNullOrEmpty(actionKey) || action == null || bindingIndex < 0 || bindingIndex >= action.bindings.Count)
            return;

        string lookupKey = GetKeyBindingTargetLookupKey(actionKey, bindingIndex);
        if (!registeredKeys.Add(lookupKey))
            return;

        targets.Add(new KeyBindingRuntimeTarget
        {
            ActionKey = actionKey,
            Action = action,
            BindingIndex = bindingIndex
        });
    }

    string GetKeyBindingActionKey(KeyBindingUIItem item, InputAction action, BuiltInKeyBindingAction actionType)
    {
        if (actionType != BuiltInKeyBindingAction.None)
            return $"BuiltIn:{actionType}";

        if (item?.ActionReference != null && action != null && action.id != Guid.Empty)
            return $"ActionId:{action.id}";

        if (item?.Action != null && action != null && action.id != Guid.Empty)
            return $"ActionId:{action.id}";

        if (item != null && !string.IsNullOrEmpty(item.ActionLabel))
            return $"Label:{item.ActionLabel}";

        return action != null && !string.IsNullOrEmpty(action.name)
            ? $"Action:{action.name}"
            : null;
    }

    string GetKeyBindingTargetLookupKey(string actionKey, int bindingIndex)
    {
        return $"{actionKey}:{bindingIndex}";
    }

    bool IsValidKeyBindingTarget(KeyBindingRuntimeTarget target)
    {
        return target?.Action != null &&
               target.BindingIndex >= 0 &&
               target.BindingIndex < target.Action.bindings.Count;
    }

    void SetBindingOverride(KeyBindingRuntimeTarget target, bool hasOverride, string overridePath)
    {
        if (!IsValidKeyBindingTarget(target))
            return;

        bool wasEnabled = target.Action.enabled;
        if (wasEnabled)
            target.Action.Disable();

        if (hasOverride)
            target.Action.ApplyBindingOverride(target.BindingIndex, overridePath ?? string.Empty);
        else
            target.Action.RemoveBindingOverride(target.BindingIndex);

        if (wasEnabled)
            target.Action.Enable();
    }

    void RefreshAllKeyBindingTexts()
    {
        RefreshStartKeyBindingTexts();
        RefreshInGameKeyBindingTexts();
        RefreshAllConflictHighlights();
    }

    void RefreshAllConflictHighlights()
    {
        ApplyConflictHighlights(CollectKeyBindingUIItems(m_StartScene));
        ApplyConflictHighlights(CollectKeyBindingUIItems(m_InGameSetting));
    }

    List<KeyBindingUIItem> CollectKeyBindingUIItems(StartSceneUI ui)
    {
        var items = new List<KeyBindingUIItem>();
        if (ui == null) return items;

        AddItem(items, ui.DisableCameraBinding);
        AddItem(items, ui.ToggleUiVisibilityBinding);
        AddItem(items, ui.DashBinding);
        AddItems(items, ui.CommonKeyBindings);
        AddItems(items, ui.KbmKeyBindings);
        AddItems(items, ui.GamepadKeyBindings);
        AddItems(items, ui.AdditionalKeyBindings);
        return items;
    }

    List<KeyBindingUIItem> CollectKeyBindingUIItems(SettingUI ui)
    {
        var items = new List<KeyBindingUIItem>();
        if (ui == null) return items;

        AddItem(items, ui.DisableCameraBinding);
        AddItem(items, ui.ToggleUiVisibilityBinding);
        AddItem(items, ui.DashBinding);
        AddItems(items, ui.CommonKeyBindings);
        AddItems(items, ui.KbmKeyBindings);
        AddItems(items, ui.GamepadKeyBindings);
        AddItems(items, ui.AdditionalKeyBindings);
        return items;
    }

    static void AddItem(List<KeyBindingUIItem> items, KeyBindingUIItem item)
    {
        if (item != null)
            items.Add(item);
    }

    static void AddItems(List<KeyBindingUIItem> items, KeyBindingUIItem[] group)
    {
        if (group == null) return;

        for (int i = 0; i < group.Length; i++)
            if (group[i] != null)
                items.Add(group[i]);
    }

    void ApplyConflictHighlights(List<KeyBindingUIItem> items)
    {
        var resolved = new List<(KeyBindingUIItem item, BuiltInKeyBindingAction actionType, InputAction action, int bindingIndex, string path)>();
        for (int i = 0; i < items.Count; i++)
        {
            KeyBindingUIItem item = items[i];
            BuiltInKeyBindingAction actionType = GetKeyBindingActionType(item, BuiltInKeyBindingAction.None);
            InputAction action = ResolveKeyBindingAction(item, actionType);
            int bindingIndex = ResolveBindingIndex(action, item, actionType);
            string path = GetComparableBindingPath(action, bindingIndex, actionType);

            resolved.Add((item, actionType, action, bindingIndex, path));
        }

        for (int i = 0; i < resolved.Count; i++)
        {
            if (resolved[i].item?.BackgroundImage == null)
                continue;

            bool conflict = false;
            if (!string.IsNullOrEmpty(resolved[i].path))
            {
                for (int j = 0; j < resolved.Count; j++)
                {
                    if (i == j) continue;
                    if (string.IsNullOrEmpty(resolved[j].path)) continue;
                    if (!string.Equals(resolved[i].path, resolved[j].path, StringComparison.OrdinalIgnoreCase)) continue;
                    if (IsSameBindingTarget(resolved[i].action, resolved[i].bindingIndex, resolved[j].action, resolved[j].bindingIndex)) continue;
                    if (IsConflictExempt(resolved[i].actionType, resolved[j].actionType)) continue;

                    conflict = true;
                    break;
                }
            }

            resolved[i].item.BackgroundImage.color = conflict ? m_ConflictColor : m_DefaultBackgroundColor;
        }
    }

    string GetComparableBindingPath(InputAction action, int bindingIndex, BuiltInKeyBindingAction actionType)
    {
        if (action == null || bindingIndex < 0 || bindingIndex >= action.bindings.Count)
            return null;

        string path = action.bindings[bindingIndex].effectivePath;
        if (string.IsNullOrEmpty(path))
            path = action.bindings[bindingIndex].path;

        path = TryNormalizeDirectionalMoveBindingPath(path, actionType) ?? path;
        if (string.IsNullOrEmpty(path))
            return null;

        // ButtonWithOneModifier などのコンポジットの一部は、Modifier も含めた形で比較する
        string modifierPath = GetCompositeModifierPath(action, bindingIndex);
        if (!string.IsNullOrEmpty(modifierPath))
            path = $"{modifierPath}+{path}";

        return path;
    }

    int FindCompositeSiblingPartIndex(InputAction action, int bindingIndex, string partName)
    {
        if (action == null || bindingIndex < 0 || bindingIndex >= action.bindings.Count)
            return -1;
        if (!action.bindings[bindingIndex].isPartOfComposite)
            return -1;

        int compositeHeaderIndex = -1;
        for (int i = bindingIndex - 1; i >= 0; i--)
        {
            if (action.bindings[i].isComposite)
            {
                compositeHeaderIndex = i;
                break;
            }
            if (!action.bindings[i].isPartOfComposite)
                break;
        }
        if (compositeHeaderIndex < 0)
            return -1;

        for (int i = compositeHeaderIndex + 1; i < action.bindings.Count; i++)
        {
            InputBinding partBinding = action.bindings[i];
            if (!partBinding.isPartOfComposite)
                break;
            if (i == bindingIndex)
                continue;
            if (string.Equals(partBinding.name, partName, StringComparison.OrdinalIgnoreCase))
                return i;
        }

        return -1;
    }

    string GetCompositeModifierPath(InputAction action, int bindingIndex)
    {
        int modifierIndex = FindCompositeSiblingPartIndex(action, bindingIndex, "Modifier");
        if (modifierIndex < 0)
            return null;

        InputBinding partBinding = action.bindings[modifierIndex];
        string modifierPath = partBinding.hasOverrides ? partBinding.overridePath : partBinding.effectivePath;
        if (modifierPath == null)
            modifierPath = partBinding.path;
        return modifierPath;
    }

    bool IsSameBindingTarget(InputAction action, int bindingIndex, InputAction otherAction, int otherBindingIndex)
    {
        return action == otherAction && bindingIndex == otherBindingIndex;
    }

    bool IsConflictExempt(BuiltInKeyBindingAction a, BuiltInKeyBindingAction b)
    {
        return k_ConflictExemptPairs.Contains((a, b));
    }

    [Serializable]
    class KeyBindingOverrideCollection
    {
        public List<KeyBindingOverrideEntry> Bindings = new List<KeyBindingOverrideEntry>();
    }

    [Serializable]
    class KeyBindingOverrideEntry
    {
        public string ActionKey;
        public int BindingIndex;
        public bool HasOverride;
        public string OverridePath;
    }

    class KeyBindingRuntimeTarget
    {
        public string ActionKey;
        public InputAction Action;
        public int BindingIndex;
    }
}

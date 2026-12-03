using System;
using SpaceCasino.UI;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>操作ガイドのbinding解決を、実デバイス入力なしで短く検証する。</summary>
public static class InputPromptBindingResolverValidation
{
    [MenuItem("Tools/Input Prompts/Binding 解決を検証")]
    static void Validate()
    {
        InputDevice keyboard = null;
        InputDevice gamepad = null;
        try
        {
            keyboard = InputSystem.AddDevice<Keyboard>();
            gamepad = InputSystem.AddDevice<Gamepad>();
            AssertEqual(InputPromptDeviceStyle.KeyboardMouse,
                InputPromptBindingResolver.DetectDeviceStyle(keyboard), "仮想Keyboardの機種判定");
            AssertEqual(InputPromptDeviceStyle.GenericGamepad,
                InputPromptBindingResolver.DetectDeviceStyle(gamepad), "仮想Gamepadの機種判定");

            ValidateOverrideAndAlternatives();
            ValidateCompositeRelease();
            ValidateDeviceFamilies(gamepad);
            Debug.Log("[InputPromptBindingResolverValidation] binding解決の検証に成功しました。");
        }
        finally
        {
            if (keyboard != null && keyboard.added) InputSystem.RemoveDevice(keyboard);
            if (gamepad != null && gamepad.added) InputSystem.RemoveDevice(gamepad);
        }
    }

    static void ValidateOverrideAndAlternatives()
    {
        using var action = new InputAction("検証:代替と上書き", InputActionType.Button);
        action.AddBinding("<Keyboard>/space");
        action.AddBinding("<Keyboard>/enter");

        int disabledFingerprint = InputPromptBindingResolver.ComputeFingerprint(
            action, InputPromptDeviceStyle.KeyboardMouse);
        Assert(string.IsNullOrEmpty(InputPromptBindingResolver.Resolve(
                action, InputPromptDeviceStyle.KeyboardMouse, null)),
            "無効なInputActionのキー表示が残っています。");

        action.Enable();
        int enabledFingerprint = InputPromptBindingResolver.ComputeFingerprint(
            action, InputPromptDeviceStyle.KeyboardMouse);
        Assert(disabledFingerprint != enabledFingerprint,
            "InputActionの有効状態がfingerprintへ反映されていません。");

        string defaults = InputPromptBindingResolver.Resolve(
            action, InputPromptDeviceStyle.KeyboardMouse, null);
        Assert(defaults.Contains(" / "), "既定の複数bindingが / で併記されていません。");

        action.ApplyBindingOverride(0, "<Keyboard>/backspace");
        string rebound = InputPromptBindingResolver.Resolve(
            action, InputPromptDeviceStyle.KeyboardMouse, null);
        Assert(rebound.Contains("Backspace") && !rebound.Contains("Space"),
            "リバインド後のeffectivePathが表示へ反映されていません。");

        action.ApplyBindingOverride(0, string.Empty);
        string released = InputPromptBindingResolver.Resolve(
            action, InputPromptDeviceStyle.KeyboardMouse, null);
        Assert(!released.Contains("Space") && released.Contains("Enter"),
            "解除済みoverridePathが元のpathへ戻っています。");

        action.RemoveBindingOverride(0);
        string restored = InputPromptBindingResolver.Resolve(
            action, InputPromptDeviceStyle.KeyboardMouse, null);
        Assert(restored.Contains("Space"), "override解除後に既定bindingへ復元されません。");
    }

    static void ValidateCompositeRelease()
    {
        InputSystem.RegisterBindingComposite<OptionalModifierComposite>("OptionalModifier");
        using var action = new InputAction("検証:複合", InputActionType.Button);
        action.AddCompositeBinding("OptionalModifier")
            .With("Modifier", "<Keyboard>/leftCtrl")
            .With("Binding", "<Keyboard>/k");
        action.Enable();

        string combined = InputPromptBindingResolver.Resolve(
            action, InputPromptDeviceStyle.KeyboardMouse, null);
        Assert(combined.Contains(" + "), "Modifierと本体が + で結合されていません。");

        action.ApplyBindingOverride(1, string.Empty);
        string modifierReleased = InputPromptBindingResolver.Resolve(
            action, InputPromptDeviceStyle.KeyboardMouse, null);
        Assert(!modifierReleased.Contains(" + ") && !string.IsNullOrEmpty(modifierReleased),
            "Modifier解除後に本体だけの表示へ切り替わりません。");

        action.ApplyBindingOverride(2, string.Empty);
        Assert(string.IsNullOrEmpty(InputPromptBindingResolver.Resolve(
                action, InputPromptDeviceStyle.KeyboardMouse, null)),
            "複合binding本体の解除後もキー表示が残っています。");
    }

    static void ValidateDeviceFamilies(InputDevice virtualGamepad)
    {
        using var action = new InputAction("検証:機種別", InputActionType.Button);
        action.AddBinding("<Gamepad>/buttonSouth");
        action.AddBinding("<DualShockGamepad>/buttonNorth");
        action.AddBinding("<XInputController>/buttonEast");
        action.AddBinding("<SwitchProControllerHID>/buttonWest");
        action.Enable();

        AssertEqual("A / B", InputPromptBindingResolver.Resolve(
            action, InputPromptDeviceStyle.Xbox, null), "Xbox機種別binding");
        AssertEqual("× / △", InputPromptBindingResolver.Resolve(
            action, InputPromptDeviceStyle.PlayStation, null), "PlayStation機種別binding");
        AssertEqual("B / Y", InputPromptBindingResolver.Resolve(
            action, InputPromptDeviceStyle.Switch, null), "Switch機種別binding");
        AssertEqual("South", InputPromptBindingResolver.Resolve(
            action, InputPromptDeviceStyle.GenericGamepad, null), "不明Gamepadの共通binding");

        using var layoutAction = new InputAction("検証:実デバイスlayout", InputActionType.Button);
        layoutAction.AddBinding("<Gamepad>/buttonSouth");
        layoutAction.AddBinding("<Joystick>/button1");
        layoutAction.Enable();
        AssertEqual("South", InputPromptBindingResolver.Resolve(
            layoutAction, InputPromptDeviceStyle.GenericGamepad, null, activeDevice: virtualGamepad),
            "実デバイスlayoutと異なるbindingの除外");
    }

    static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    static void AssertEqual<T>(T expected, T actual, string subject)
    {
        if (!Equals(expected, actual))
            throw new InvalidOperationException($"{subject}: expected={expected}, actual={actual}");
    }
}

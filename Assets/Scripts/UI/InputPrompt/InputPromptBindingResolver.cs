using System;
using System.Collections.Generic;
using UnityEngine.InputSystem;

namespace SpaceCasino.UI
{
    public enum InputPromptDeviceStyle
    {
        KeyboardMouse,
        Xbox,
        PlayStation,
        Switch,
        GenericGamepad
    }

    /// <summary>実行中の InputAction から操作案内用のキー列を組み立てる。</summary>
    public static class InputPromptBindingResolver
    {
        public static InputPromptDeviceStyle DetectDeviceStyle(InputDevice device)
        {
            if (device is Keyboard || device is Mouse || device is Pointer)
                return InputPromptDeviceStyle.KeyboardMouse;

            string layout = device?.layout ?? string.Empty;
            string product = device?.description.product ?? string.Empty;
            string combined = (layout + " " + product).ToLowerInvariant();

            if (IsBasedOn(layout, "DualShockGamepad") ||
                combined.Contains("dualshock") || combined.Contains("dualsense") ||
                combined.Contains("playstation"))
            {
                return InputPromptDeviceStyle.PlayStation;
            }

            if (IsBasedOn(layout, "SwitchProControllerHID") ||
                combined.Contains("switch") || combined.Contains("joy-con") || combined.Contains("joycon"))
            {
                return InputPromptDeviceStyle.Switch;
            }

            if (IsBasedOn(layout, "XInputController") ||
                combined.Contains("xinput") || combined.Contains("xbox"))
            {
                return InputPromptDeviceStyle.Xbox;
            }

            return InputPromptDeviceStyle.GenericGamepad;
        }

        public static string Resolve(
            InputAction action,
            InputPromptDeviceStyle style,
            InputPromptIconSetSO iconSet,
            bool inline = false,
            string compositePart = null,
            InputDevice activeDevice = null)
        {
            if (action == null || !action.enabled) return string.Empty;

            var alternatives = new List<string>();
            var dedupe = new HashSet<string>(StringComparer.Ordinal);
            var bindings = action.bindings;

            for (int i = 0; i < bindings.Count; i++)
            {
                InputBinding binding = bindings[i];
                if (binding.isComposite)
                {
                    int end = i + 1;
                    while (end < bindings.Count && bindings[end].isPartOfComposite) end++;
                    string composite = ResolveComposite(
                        action, i + 1, end, style, iconSet, inline, compositePart, activeDevice);
                    AddAlternative(alternatives, dedupe, composite);
                    i = end - 1;
                    continue;
                }

                if (binding.isPartOfComposite) continue;
                string path = GetEffectivePath(binding);
                if (activeDevice != null && !string.IsNullOrEmpty(path) && path[0] != '<')
                {
                    foreach (InputControl control in action.controls)
                    {
                        bool sameDevice = style == InputPromptDeviceStyle.KeyboardMouse
                            ? control.device is Keyboard or Mouse
                            : control.device == activeDevice;
                        if (!sameDevice || !control.device.enabled || !InputControlPath.Matches(path, control)) continue;

                        string controlPath = control.path.Substring(control.device.path.Length);
                        string layout = control.device is Keyboard ? "Keyboard" :
                            control.device is Mouse ? "Mouse" :
                            control.device is Gamepad ? "Gamepad" : control.device.layout;
                        AddAlternative(alternatives, dedupe,
                            ResolvePath("<" + layout + ">" + controlPath, style, iconSet, inline));
                    }
                    continue;
                }

                AddAlternative(alternatives, dedupe,
                    ResolveBinding(action, binding, style, iconSet, inline, activeDevice));
            }

            return string.Join(" / ", alternatives);
        }

        public static int ComputeFingerprint(InputAction action, InputPromptDeviceStyle style)
        {
            unchecked
            {
                int hash = (int)style + 17;
                if (action == null) return hash;
                hash = hash * 31 + (action.enabled ? 1 : 0);
                for (int i = 0; i < action.bindings.Count; i++)
                {
                    InputBinding binding = action.bindings[i];
                    hash = hash * 31 + (binding.name?.GetHashCode() ?? 0);
                    hash = hash * 31 + (GetEffectivePath(binding)?.GetHashCode() ?? 0);
                    hash = hash * 31 + (binding.isComposite ? 1 : 0);
                    hash = hash * 31 + (binding.isPartOfComposite ? 1 : 0);
                }
                return hash;
            }
        }

        static string ResolveComposite(
            InputAction action,
            int start,
            int end,
            InputPromptDeviceStyle style,
            InputPromptIconSetSO iconSet,
            bool inline,
            string requestedPart,
            InputDevice activeDevice)
        {
            var bindings = action.bindings;
            if (!string.IsNullOrEmpty(requestedPart))
            {
                for (int i = start; i < end; i++)
                {
                    if (string.Equals(bindings[i].name, requestedPart, StringComparison.OrdinalIgnoreCase))
                        return ResolveBinding(action, bindings[i], style, iconSet, inline, activeDevice);
                }
                return string.Empty;
            }

            string modifier = string.Empty;
            string main = string.Empty;
            for (int i = start; i < end; i++)
            {
                InputBinding part = bindings[i];
                if (string.Equals(part.name, "Modifier", StringComparison.OrdinalIgnoreCase))
                    modifier = ResolveBinding(action, part, style, iconSet, inline, activeDevice);
                else if (string.Equals(part.name, "Binding", StringComparison.OrdinalIgnoreCase))
                    main = ResolveBinding(action, part, style, iconSet, inline, activeDevice);
            }

            if (string.IsNullOrEmpty(main)) return string.Empty;
            return string.IsNullOrEmpty(modifier) ? main : modifier + " + " + main;
        }

        static string ResolveBinding(
            InputAction action,
            InputBinding binding,
            InputPromptDeviceStyle style,
            InputPromptIconSetSO iconSet,
            bool inline,
            InputDevice activeDevice)
        {
            string path = GetEffectivePath(binding);
            if (string.IsNullOrEmpty(path) || !MatchesStyle(path, style, activeDevice)) return string.Empty;
            if (activeDevice != null && !HasResolvedControl(action, path, style, activeDevice))
                return string.Empty;

            return ResolvePath(path, style, iconSet, inline);
        }

        static bool HasResolvedControl(InputAction action, string path, InputPromptDeviceStyle style, InputDevice activeDevice)
        {
            foreach (InputControl control in action.controls)
            {
                bool sameDevice = style == InputPromptDeviceStyle.KeyboardMouse
                    ? control.device is Keyboard or Mouse
                    : control.device == activeDevice;
                if (sameDevice && control.device.enabled && InputControlPath.Matches(path, control)) return true;
            }
            return false;
        }

        static string ResolvePath(string path, InputPromptDeviceStyle style, InputPromptIconSetSO iconSet, bool inline)
        {
            string glyph = iconSet != null ? iconSet.GetGlyphTag(path, style, inline) : string.Empty;
            return !string.IsNullOrEmpty(glyph) ? glyph : ToShortLabel(path, style);
        }

        static string GetEffectivePath(InputBinding binding)
        {
            // overridePath が空文字なら「解除済み」。元の path へ戻して表示してはいけない。
            return binding.overridePath != null ? binding.overridePath : binding.path;
        }

        static bool MatchesStyle(string path, InputPromptDeviceStyle style, InputDevice activeDevice)
        {
            if (path.Length == 0 || path[0] != '<') return false;
            int end = path.IndexOf('>');
            if (end <= 1) return false;
            string layout = path.Substring(1, end - 1);

            if (style == InputPromptDeviceStyle.KeyboardMouse)
                return IsBasedOn(layout, "Keyboard") || IsBasedOn(layout, "Mouse");

            if (string.Equals(layout, "Joystick", StringComparison.OrdinalIgnoreCase))
                return style == InputPromptDeviceStyle.GenericGamepad &&
                       DeviceMatchesLayout(activeDevice, layout);

            // <Gamepad> は全機種共通。一方、具体的な機種レイアウトは同じ機種の表示だけへ含める。
            // ここを Gamepad 派生だけで判定すると、Xbox 操作中にも DualShock 専用 binding が混ざる。
            if (string.Equals(layout, "Gamepad", StringComparison.OrdinalIgnoreCase))
                return DeviceMatchesLayout(activeDevice, layout);

            InputPromptDeviceStyle bindingStyle = DetectBindingStyle(layout);
            if (bindingStyle != InputPromptDeviceStyle.GenericGamepad)
                return bindingStyle == style && DeviceMatchesLayout(activeDevice, layout);

            return IsBasedOn(layout, "Gamepad") &&
                   style == InputPromptDeviceStyle.GenericGamepad &&
                   DeviceMatchesLayout(activeDevice, layout);
        }

        static bool DeviceMatchesLayout(InputDevice device, string bindingLayout)
        {
            if (device == null || !device.added) return true;
            return IsBasedOn(device.layout, bindingLayout);
        }

        static InputPromptDeviceStyle DetectBindingStyle(string layout)
        {
            string lower = layout.ToLowerInvariant();
            if (IsBasedOn(layout, "DualShockGamepad") ||
                lower.Contains("dualshock") || lower.Contains("dualsense") || lower.Contains("playstation"))
            {
                return InputPromptDeviceStyle.PlayStation;
            }

            if (IsBasedOn(layout, "SwitchProControllerHID") ||
                lower.Contains("switch") || lower.Contains("joycon") || lower.Contains("joy-con"))
            {
                return InputPromptDeviceStyle.Switch;
            }

            if (IsBasedOn(layout, "XInputController") || lower.Contains("xinput") || lower.Contains("xbox"))
                return InputPromptDeviceStyle.Xbox;

            return InputPromptDeviceStyle.GenericGamepad;
        }

        static string ToShortLabel(string path, InputPromptDeviceStyle style)
        {
            string control = GetControlName(path).ToLowerInvariant();
            switch (control)
            {
                case "buttonsouth": return style switch
                {
                    InputPromptDeviceStyle.PlayStation => "×",
                    InputPromptDeviceStyle.Switch => "B",
                    InputPromptDeviceStyle.Xbox => "A",
                    _ => "South"
                };
                case "buttoneast": return style switch
                {
                    InputPromptDeviceStyle.PlayStation => "○",
                    InputPromptDeviceStyle.Switch => "A",
                    InputPromptDeviceStyle.Xbox => "B",
                    _ => "East"
                };
                case "buttonwest": return style switch
                {
                    InputPromptDeviceStyle.PlayStation => "□",
                    InputPromptDeviceStyle.Switch => "Y",
                    InputPromptDeviceStyle.Xbox => "X",
                    _ => "West"
                };
                case "buttonnorth": return style switch
                {
                    InputPromptDeviceStyle.PlayStation => "△",
                    InputPromptDeviceStyle.Switch => "X",
                    InputPromptDeviceStyle.Xbox => "Y",
                    _ => "North"
                };
                case "lefttrigger": return style switch
                {
                    InputPromptDeviceStyle.PlayStation => "L2",
                    InputPromptDeviceStyle.Switch => "ZL",
                    _ => "LT"
                };
                case "righttrigger": return style switch
                {
                    InputPromptDeviceStyle.PlayStation => "R2",
                    InputPromptDeviceStyle.Switch => "ZR",
                    _ => "RT"
                };
                case "leftshoulder": return style == InputPromptDeviceStyle.PlayStation ? "L1" : "L";
                case "rightshoulder": return style == InputPromptDeviceStyle.PlayStation ? "R1" : "R";
                case "start": return style == InputPromptDeviceStyle.Switch ? "+" : "Menu";
                case "select": return style == InputPromptDeviceStyle.Switch ? "−" : "View";
                case "leftbutton": return "LMB";
                case "rightbutton": return "RMB";
                case "middlebutton": return "MMB";
                case "scroll/up": return "Wheel↑";
                case "scroll/down": return "Wheel↓";
            }

            string display = InputControlPath.ToHumanReadableString(
                path, InputControlPath.HumanReadableStringOptions.OmitDevice);
            if (string.Equals(display, "Escape", StringComparison.OrdinalIgnoreCase)) return "ESC";
            if (string.Equals(display, "Left Button", StringComparison.OrdinalIgnoreCase)) return "LMB";
            if (string.Equals(display, "Right Button", StringComparison.OrdinalIgnoreCase)) return "RMB";
            return display;
        }

        static string GetControlName(string path)
        {
            int end = path.IndexOf('>');
            return end >= 0 ? path.Substring(end + 1).TrimStart('/') : path;
        }

        static void AddAlternative(List<string> values, HashSet<string> dedupe, string value)
        {
            if (!string.IsNullOrEmpty(value) && dedupe.Add(value)) values.Add(value);
        }

        static bool IsBasedOn(string layout, string baseLayout)
        {
            if (string.Equals(layout, baseLayout, StringComparison.OrdinalIgnoreCase)) return true;
            return !string.IsNullOrEmpty(layout) &&
                   InputSystem.IsFirstLayoutBasedOnSecond(layout, baseLayout);
        }
    }
}

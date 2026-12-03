using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SpaceCasino.UI
{
    /// <summary>既存の画面と操作を保ち、全画面で共有する表示だけを揃える。</summary>
    public static class OasGameUiStyle
    {
        static readonly Dictionary<string, Sprite> s_Icons = new Dictionary<string, Sprite>();

        public static Sprite Icon(string key)
        {
            if (!s_Icons.TryGetValue(key, out Sprite sprite) || sprite == null)
            {
                sprite = Resources.Load<Sprite>("UI/Icons/" + key);
                if (sprite != null) s_Icons[key] = sprite;
            }
            return sprite;
        }

        public static void Apply(Transform root, TMP_FontAsset font = null, bool commands = false)
        {
            if (root == null) return;
            foreach (PaintCanvasUI palette in root.GetComponentsInChildren<PaintCanvasUI>(true))
                palette.PreservePaletteColors();
            foreach (TMP_Text text in root.GetComponentsInChildren<TMP_Text>(true))
            {
                if (IsArtwork(text.transform)) continue;
                string content = text.text ?? string.Empty;
                if (font != null) { text.font = font; text.fontSharedMaterial = font.material; }
                if (text.GetComponentInParent<OasRadialMenuView>() == null)
                    text.color = IsKeycapText(text.transform) || text.name == "RarityStars" && text.transform.parent?.Find("RarityBadge") != null
                        ? OasHudTheme.For(text.transform).SelectedText : OasHudTheme.For(text.transform).Body;
                // 画面名を英語の小見出しで重ねる装飾は出さない。
                if (text.name == "Eyebrow" || text.name == "EnglishLabel" || text.name == "SubLabel" ||
                    text.name == "HeaderText" && text.transform.parent?.name == "TitleHeader" ||
                    text.name == "Title" && text.transform.parent?.name == "PaletteRoot" ||
                    text.name == "PaneTitle" || text.name == "MetClock" ||
                    content.StartsWith("SPACE CASINO OS", StringComparison.Ordinal) ||
                    content.StartsWith("TELEMETRY", StringComparison.Ordinal) ||
                    content == "ORBITAL SCAN" || content == "SCANNED" || content == "SESSION")
                    text.enabled = false;
            }
            foreach (Image image in root.GetComponentsInChildren<Image>(true))
            {
                if (IsArtwork(image.transform)) continue;
                string name = image.name;
                if (IsDecoration(image.transform) || image.transform.parent?.name == "Frame") { image.enabled = false; continue; }
                if (name == "BlurBack" || name == "PlanetWire") { image.enabled = false; continue; }
                // 商品・NPC・盤面の絵や状態色は素材のまま使う。
                bool languageScroll = name == "Scroll View" && IsWithin(image.transform, "LanguageDialogue");
                bool toolTile = image.transform.parent?.name == "OasGameToolbelt" && name.StartsWith("Tool", StringComparison.Ordinal);
                if (image.sprite != null && !IsSurface(name) && !languageScroll && !toolTile) continue;
                if (image.color.a < .01f) continue;
                if (name == "OutBack" && IsWithin(image.transform, "TalkParent"))
                { image.material = null; image.color = new Color(0f, 0f, 0f, .48f); }
                else if (name.IndexOf("Dim", StringComparison.OrdinalIgnoreCase) >= 0)
                    image.color = new Color(0f, 0f, 0f, .88f);
                else if (name == "Tint") image.color = new Color(0f, 0f, 0f, .82f);
                else if (IsSurface(name) || languageScroll || toolTile)
                {
                    image.material = null; image.sprite = null; image.color = OasHudTheme.For(image.transform).Panel;
                    OasPixelFrameGraphic.Attach(image);
                }
                else if (image.color.r > image.color.b * 1.25f)
                    image.color = OasHudTheme.For(image.transform).Muted;
            }
            foreach (OasRoundedGraphic surface in root.GetComponentsInChildren<OasRoundedGraphic>(true))
            {
                if (IsArtwork(surface.transform) || surface.name == "RarityBadge") continue;
                surface.color = surface.name == "OasHudSurface" ? OasHudTheme.For(surface.transform).Card : OasHudTheme.For(surface.transform).Panel;
                surface.Radius = 2f;
                surface.BorderWidth = 0f;
                OasPixelFrameGraphic.Attach(surface);
            }
            foreach (RetroMenuRow row in root.GetComponentsInChildren<RetroMenuRow>(true))
            {
                row.ApplyGameUiStyle();
                if (row.TryGetComponent(out Image background)) OasPixelFrameGraphic.Attach(background);
            }
            foreach (RetroLedgerRow row in root.GetComponentsInChildren<RetroLedgerRow>(true)) row.ApplyGameUiStyle();
            foreach (Button button in root.GetComponentsInChildren<Button>(true)) ApplyButton(button, commands);
            foreach (Button button in root.GetComponentsInChildren<Button>(true))
                if (button.name == "RollConfirm" && button.transform.parent?.name == "Chinchiro_UI")
                {
                    Place((RectTransform)button.transform, new Vector2(.5f, 0f), new Vector2(0f, 70f), new Vector2(304f, 80f));
                    foreach (TMP_Text label in button.GetComponentsInChildren<TMP_Text>(true))
                    {
                        Stretch(label.rectTransform);
                        label.rectTransform.localScale = Vector3.one;
                        label.margin = new Vector4(16f, 8f, 16f, 8f);
                        label.fontSize = label.fontSizeMax = 26f;
                        label.fontSizeMin = 20f;
                        label.enableAutoSizing = true;
                    }
                }
            foreach (Image panel in root.GetComponentsInChildren<Image>(true))
                if (panel.transform.parent?.name == "Chinchiro_UI")
                {
                    if (panel.name == "ChinchiroRollTurnBackground" || panel.name == "RerollNotice")
                    {
                        Place(panel.rectTransform, new Vector2(.5f, 0f), new Vector2(0f, 220f), new Vector2(620f, 104f));
                        panel.color = OasHudTheme.For(root).Panel;
                        foreach (TMP_Text label in panel.GetComponentsInChildren<TMP_Text>(true))
                        {
                            Stretch(label.rectTransform);
                            label.rectTransform.localScale = Vector3.one;
                            label.margin = new Vector4(18f, 12f, 18f, 12f);
                            label.fontSize = label.fontSizeMax = 27f;
                            label.fontSizeMin = 22f;
                            label.enableAutoSizing = true;
                        }
                    }
                    else if (panel.name == "ChinchiroHandList")
                    {
                        PlaceChinchiroHandList(panel.rectTransform, false);
                        foreach (TMP_Text label in panel.GetComponentsInChildren<TMP_Text>(true))
                        {
                            Stretch(label.rectTransform);
                            label.margin = new Vector4(18f, 12f, 18f, 12f);
                            label.fontSize = label.fontSizeMax = 24f;
                            label.fontSizeMin = 20f;
                            label.enableAutoSizing = true;
                        }
                    }
                    else if (panel.name == "Result")
                    {
                        panel.color = OasHudTheme.For(root).Panel;
                        Place(panel.rectTransform, new Vector2(.5f, .5f), new Vector2(0f, 76f), new Vector2(740f, 346f));
                        foreach (TMP_Text label in panel.GetComponentsInChildren<TMP_Text>(true))
                        {
                            Stretch(label.rectTransform);
                            label.rectTransform.localScale = Vector3.one;
                            label.fontSize = label.fontSizeMax = 36f;
                            label.fontSizeMin = 24f;
                            label.enableAutoSizing = true;
                            label.alignment = TextAlignmentOptions.TopLeft;
                        }
                    }
                }
            foreach (Graphic graphic in root.GetComponentsInChildren<Graphic>(true))
                if (!IsArtwork(graphic.transform) && graphic is not TMP_Text &&
                    (IsDecoration(graphic.transform) || graphic.transform.parent?.name == "TitleHeader"))
                    graphic.enabled = false;
            foreach (RetroGrimeFlicker flicker in root.GetComponentsInChildren<RetroGrimeFlicker>(true)) flicker.enabled = false;
            foreach (RetroChannelNoise noise in root.GetComponentsInChildren<RetroChannelNoise>(true)) noise.enabled = false;
            foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
            {
                if (child.name == "OasShopHeader" && child is RectTransform header &&
                    !IsArtwork(child) && !OasHudTheme.IsCabinet(child)) OasPixelFrameGraphic.AddHeaderPattern(header);
                if (child.name == "SettingDialogue" || child.name == "SettingDailogue" || child.name == "PaletteRoot") ApplySettingsChrome(child);
            }
            foreach (TMP_Dropdown dropdown in root.GetComponentsInChildren<TMP_Dropdown>(true))
            {
                ApplyControlSurface(dropdown.targetGraphic);
                if (dropdown.captionText != null) dropdown.captionText.color = OasHudTheme.For(dropdown.transform).Body;
                ApplyControlColors(dropdown);
                // 展開先も共通面に揃え、淡い旧装飾色に白文字が重なるのを防ぐ。
                if (dropdown.template != null && !OasHudTheme.IsCabinet(dropdown.transform))
                {
                    var palette = OasHudTheme.For(dropdown.transform);
                    if (dropdown.template.TryGetComponent(out Graphic listSurface))
                    {
                        ApplyControlSurface(listSurface);
                        listSurface.color = palette.Panel;
                    }
                    foreach (Toggle option in dropdown.template.GetComponentsInChildren<Toggle>(true))
                    {
                        ApplyControlSurface(option.targetGraphic);
                        option.transition = Selectable.Transition.None;
                        if (!option.TryGetComponent(out OasSelectableView optionView))
                            optionView = option.gameObject.AddComponent<OasSelectableView>();
                        optionView.Configure(option, option.targetGraphic);
                        if (option.graphic != null) option.graphic.color = palette.Action;
                    }
                }
            }
            foreach (TMP_InputField field in root.GetComponentsInChildren<TMP_InputField>(true))
            {
                ApplyControlSurface(field.targetGraphic);
                if (field.textComponent != null) field.textComponent.color = OasHudTheme.For(field.transform).Body;
                if (field.placeholder != null) field.placeholder.color = OasHudTheme.For(field.transform).Muted;
                ApplyControlColors(field);
            }
        }

        /// <summary>設定は装飾用の英語見出しと枠を外し、実際の操作部を無彩色に揃える。</summary>
        public static void ApplySettingsChrome(Transform root)
        {
            if (root == null) return;
            if (root.TryGetComponent(out Graphic background))
            { background.material = null; background.color = OasHudTheme.For(root).Panel; OasPixelFrameGraphic.Attach(background); }
            foreach (Outline outline in root.GetComponentsInChildren<Outline>(true)) outline.enabled = false;
            foreach (Graphic graphic in root.GetComponentsInChildren<Graphic>(true))
                if (graphic.name == "PaneTitle" || graphic.name == "PanelFrame" ||
                    graphic.name == "SystemPanelBorder" || graphic.name == "ScanLines") graphic.enabled = false;
            foreach (Slider slider in root.GetComponentsInChildren<Slider>(true))
            {
                slider.transition = Selectable.Transition.None;
                if (slider.fillRect != null && slider.fillRect.TryGetComponent(out Graphic fill))
                { fill.material = null; fill.color = OasHudTheme.For(root).Action; }
                if (slider.handleRect != null && slider.handleRect.TryGetComponent(out Graphic handle))
                { handle.material = null; handle.color = OasHudTheme.For(root).Selected; }
            }
            foreach (Toggle toggle in root.GetComponentsInChildren<Toggle>(true))
            {
                toggle.transition = Selectable.Transition.None;
                if (toggle.graphic != null) { toggle.graphic.material = null; toggle.graphic.color = OasHudTheme.For(root).Action; }
                if (toggle.targetGraphic != null && toggle.targetGraphic != toggle.graphic)
                { toggle.targetGraphic.material = null; toggle.targetGraphic.color = OasHudTheme.For(root).Card; }
            }
        }

        static void ApplyControlSurface(Graphic surface)
        {
            if (surface == null || IsArtwork(surface.transform)) return;
            surface.material = null; surface.color = OasHudTheme.For(surface.transform).Card;
            OasPixelFrameGraphic.Attach(surface);
        }

        static void ApplyControlColors(Selectable control)
        {
            control.transition = Selectable.Transition.None;
            if (!control.TryGetComponent(out OasSelectableView view))
                view = control.gameObject.AddComponent<OasSelectableView>();
            view.Configure(control, control.targetGraphic);
        }

        public static void ApplyButton(Button button, bool bare = false)
        {
            if (button == null || IsArtwork(button.transform) || button.TryGetComponent(out RetroMenuRow _) ||
                button.TryGetComponent(out RetroLedgerRow _)) return;
            // 会話の背面をクリックして閉じる全面ボタンは、操作面として塗りつぶさない。
            if (button.name == "OutBack" && IsWithin(button.transform, "TalkParent"))
            {
                button.transition = Selectable.Transition.None;
                if (button.TryGetComponent(out OasSelectableView dismissView)) dismissView.enabled = false;
                if (button.targetGraphic != null) { button.targetGraphic.material = null; button.targetGraphic.color = Color.clear; }
                return;
            }
            if (button.TryGetComponent(out SaveSlotRowView _))
            {
                OasPixelFrameGraphic.Attach(button.targetGraphic, !bare);
                RetroUiFactory.RestyleButton(button, bare ? Color.clear : OasHudTheme.For(button.transform).Card,
                    OasHudTheme.For(button.transform).Selected, OasHudTheme.For(button.transform).Detail, OasHudTheme.For(button.transform).Body,
                    OasHudTheme.For(button.transform).SelectedText, OasHudTheme.For(button.transform).Muted, Color.clear);
                return;
            }
            // 既存の専用面が親Imageを覆うボタンは、見えている面へ選択色を適用する。
            Transform ownedSurface = button.transform.Find("OasHudSurface");
            Graphic graphic = ownedSurface != null && ownedSurface.TryGetComponent(out Graphic ownedGraphic)
                ? ownedGraphic : button.targetGraphic;
            if (graphic == null && button.TryGetComponent(out Image image)) graphic = image;
            if (graphic == null) graphic = button.gameObject.AddComponent<Image>();
            ApplyControlSurface(graphic);
            button.targetGraphic = graphic;
            button.transition = Selectable.Transition.None;
            if (!button.TryGetComponent(out OasSelectableView view)) view = button.gameObject.AddComponent<OasSelectableView>();
            view.Configure(button, graphic, bare, view.IsPrimary);
        }

        public static void ReplaceIcon(Transform parent, string key, Vector2 position, float size)
        {
            if (parent == null) return;
            Sprite sprite = Icon(key);
            if (sprite == null) return;
            RectTransform rect = Rect(parent, "OasIcon");
            Place(rect, new Vector2(.5f, .5f), position, new Vector2(size, size));
            if (!rect.TryGetComponent(out Image image)) image = rect.gameObject.AddComponent<Image>();
            image.sprite = sprite;
            image.color = OasHudTheme.For(parent).Body;
            image.preserveAspect = true;
            image.raycastTarget = false;
        }

        public static RectTransform Rect(Transform parent, string name)
        {
            Transform child = parent != null ? parent.Find(name) : null;
            if (child is RectTransform existing) return existing;
            var go = new GameObject(name, typeof(RectTransform));
            if (parent != null) { go.layer = parent.gameObject.layer; go.transform.SetParent(parent, false); }
            return (RectTransform)go.transform;
        }

        public static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        public static void MatchScreenRoot(RectTransform rect)
        {
            Canvas canvas = rect.GetComponentInParent<Canvas>();
            if (canvas == null || canvas.transform is not RectTransform canvasRect) return;
            Vector2 pixels = canvas.rootCanvas.pixelRect.size;
            if (pixels.x < 1 || pixels.y < 1) return;
            float high = Mathf.Max(1f, Mathf.Min(pixels.x / 1920f, pixels.y / 1080f));
            float scale = canvasRect.rect.width / pixels.x * high;
            Place(rect, new Vector2(.5f, .5f), Vector2.zero, pixels / high);
            rect.localScale = Vector3.one * scale;
        }

        internal static void PlaceChinchiroHandList(RectTransform rect, bool rulesVisible)
        {
            var position = new Vector2(rulesVisible ? 36f : -36f, -140f);
            Place(rect, new Vector2(rulesVisible ? 0f : 1f, 1f), position, new Vector2(320f, 280f));
            if (rect.TryGetComponent(out CasinoPanelMotion motion))
                motion.SetRestPosition(position);
        }

        public static void Place(RectTransform rect, Vector2 anchor, Vector2 position, Vector2 size)
        {
            rect.anchorMin = rect.anchorMax = anchor;
            rect.pivot = anchor;
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
            rect.localScale = Vector3.one;
            rect.localRotation = Quaternion.identity;
        }

        public static TMP_Text Text(Transform parent, string name, string value, float size, TMP_FontAsset font)
        {
            RectTransform rect = Rect(parent, name);
            if (!rect.TryGetComponent(out TextMeshProUGUI text)) text = rect.gameObject.AddComponent<TextMeshProUGUI>();
            if (font != null) { text.font = font; text.fontSharedMaterial = font.material; }
            text.text = value; text.fontSize = size; text.color = OasHudTheme.For(parent).Body;
            text.raycastTarget = false; text.alignment = TextAlignmentOptions.MidlineLeft;
            return text;
        }

        static bool IsKeycapText(Transform text) => text.parent != null &&
            (text.parent.name == "KeyCap" || text.parent.name == "Keycap" ||
             text.parent.name == "Image" && (IsWithin(text, "CancelUI") || IsWithin(text, "KeyBind")));

        static bool IsSurface(string name) => name == "Panel" || name == "Background" || name == "BackGround" ||
            name == "Seat0" || name == "Seat1" ||
            name == "ChinchiroHandList" || name == "ChinchiroRoleListTab" ||
            name == "ConsentGroup" || name == "LanguageDialogue" ||
            name == "Back" || name == "Window" || name == "ScannedPaper" || name == "DetailGroup" ||
            name == "ProductDetails" || name.EndsWith("Dialogue", StringComparison.Ordinal) ||
            name.EndsWith("Dailogue", StringComparison.Ordinal) || name.EndsWith("Panel", StringComparison.Ordinal) ||
            name.EndsWith("Background", StringComparison.Ordinal);

        static bool IsArtwork(Transform transform)
        {
            for (Transform parent = transform; parent != null; parent = parent.parent)
                if (parent.name == "RarityBadge" || parent.TryGetComponent(out OasPreserveArtwork _)) return true;
            return false;
        }

        static bool IsDecoration(Transform element)
        {
            string name = element.name;
            if (name == "PanelFrame" || name == "ScanLines") return true;
            if (name == "Line" || name == "Separator")
                for (Transform parent = element.parent; parent != null; parent = parent.parent)
                    if (parent.name == "GameMenuGroup" || parent.name == "ConsentGroup") return true;
            return IsDecorationName(name);
        }

        static bool IsDecorationName(string name) => name == "Frame" || name == "AccentLine" || name == "TitleLine" ||
            name == "Divider" || name == "Scanline" || name == "Noise" || name == "BackgroundNoise" ||
            name == "OasLocationLine" || name == "Rule" || name == "RuleLine" || name == "ScoreRule" || name == "HeaderLine";

        static bool IsWithin(Transform child, string name)
        {
            for (Transform parent = child.parent; parent != null; parent = parent.parent)
                if (parent.name == name) return true;
            return false;
        }
    }
}

using System;
using TMPro;
using TextImport;
using UnityEngine;
using UnityEngine.UI;

/// <summary>配置を保った18案の濃紺・水色・白を共通UIへ適用する。</summary>
public static class OasHudTheme
{
    public static readonly Color Panel = new Color32(21, 36, 49, 250);
    public static readonly Color Card = new Color32(29, 48, 65, 255);
    public static readonly Color Detail = new Color32(16, 29, 43, 255);
    public static readonly Color Body = new Color32(244, 245, 242, 255);
    public static readonly Color Muted = new Color32(170, 191, 208, 255);
    public static readonly Color Line = new Color32(134, 188, 233, 255);
    public static readonly Color Action = new Color32(134, 188, 233, 255);
    public static readonly Color Selected = new Color32(185, 220, 250, 255);
    public static readonly Color SelectedText = new Color32(16, 29, 43, 255);
    public static readonly Color Pressed = new Color32(134, 188, 233, 255);
    public static readonly Color Positive = new Color32(122, 199, 157, 255);
    public static readonly Color Negative = new Color32(239, 161, 139, 255);

    // 筐体に映る独立したゲーム画面は、今回の共通UI変更前の配色を維持する。
    public static bool IsCabinet(Transform context) => context != null &&
        context.GetComponentInParent<SpaceCasino.House.HouseMiniGameScreenCanvas>(true) != null;

    public readonly struct Palette
    {
        public readonly Color Panel, Card, Detail, Body, Muted, Line, Action, Selected, SelectedText, Pressed;
        public Palette(bool cabinet)
        {
            Panel = cabinet ? new Color32(29, 33, 39, 250) : OasHudTheme.Panel;
            Card = cabinet ? new Color32(40, 45, 52, 255) : OasHudTheme.Card;
            Detail = cabinet ? new Color32(21, 25, 31, 255) : OasHudTheme.Detail;
            Body = cabinet ? new Color32(242, 242, 238, 255) : OasHudTheme.Body;
            Muted = cabinet ? new Color32(187, 194, 201, 255) : OasHudTheme.Muted;
            Line = cabinet ? new Color32(77, 85, 94, 255) : OasHudTheme.Line;
            Action = cabinet ? Body : OasHudTheme.Action;
            Selected = cabinet ? Body : OasHudTheme.Selected;
            SelectedText = cabinet ? new Color32(29, 33, 39, 255) : OasHudTheme.SelectedText;
            Pressed = cabinet ? Selected : OasHudTheme.Pressed;
        }
    }
    public static Palette For(Transform context) => new Palette(IsCabinet(context));

    internal static OasHudThemeRuntime Create(OasHudThemeAssets assets, FontSettingsSO fallback, LocalizationLanguage language)
    {
        return new OasHudThemeRuntime(assets, fallback, language);
    }

    /// <summary>
    /// 画面ピクセルを現在の Canvas 座標へ換算する倍率を返す。
    /// Scale With Screen Size でも、モックのピクセル寸法をそのまま保つために使う。
    /// </summary>
    public static float ResolveUnitsPerPixel(Transform context, out Vector2 pixelSize)
    {
        pixelSize = new Vector2(Screen.width, Screen.height);
        Canvas canvas = null;
        for (Transform current = context; current != null; current = current.parent)
        {
            if (!current.TryGetComponent(out canvas)) continue;
            canvas = canvas.rootCanvas != null ? canvas.rootCanvas : canvas;
            break;
        }

        RectTransform canvasRect = canvas != null ? canvas.transform as RectTransform : null;
        if ((pixelSize.x <= 1f || pixelSize.y <= 1f) && canvas != null)
        {
            Rect pixels = canvas.pixelRect;
            if (pixels.width > 1f && pixels.height > 1f)
                pixelSize = pixels.size;
        }

        pixelSize.x = Mathf.Max(1f, pixelSize.x);
        pixelSize.y = Mathf.Max(1f, pixelSize.y);

        if (canvasRect != null && pixelSize.x > 1f && canvasRect.rect.width > 1f)
            return canvasRect.rect.width / pixelSize.x;
        if (canvas != null && canvas.scaleFactor > 0.001f)
            return 1f / canvas.scaleFactor;
        return 1f;
    }

    public static OasRoundedGraphic AddSurface(GameObject target, Color fill, float radius, float borderWidth = 0f)
    {
        OasRoundedGraphic graphic = null;
        Transform surfaceTransform = target.transform;
        if (target.TryGetComponent(out OasRoundedGraphic existingRounded))
        {
            graphic = existingRounded;
        }
        else
        {
            if (target.TryGetComponent(out Graphic legacyGraphic)) legacyGraphic.enabled = false;
            surfaceTransform = target.transform.Find("OasHudSurface");
            if (surfaceTransform == null)
            {
                var surfaceObject = new GameObject("OasHudSurface", typeof(RectTransform), typeof(CanvasRenderer));
                surfaceObject.transform.SetParent(target.transform, false);
                surfaceObject.transform.SetAsFirstSibling();
                RectTransform surfaceRect = (RectTransform)surfaceObject.transform;
                surfaceRect.anchorMin = Vector2.zero;
                surfaceRect.anchorMax = Vector2.one;
                surfaceRect.offsetMin = Vector2.zero;
                surfaceRect.offsetMax = Vector2.zero;
                surfaceTransform = surfaceObject.transform;
            }
            if (!surfaceTransform.TryGetComponent(out CanvasRenderer _))
                surfaceTransform.gameObject.AddComponent<CanvasRenderer>();
            if (!surfaceTransform.TryGetComponent(out graphic))
                graphic = surfaceTransform.gameObject.AddComponent<OasRoundedGraphic>();
        }
        LayoutElement layout = surfaceTransform.TryGetComponent(out LayoutElement existingLayout)
            ? existingLayout
            : surfaceTransform.gameObject.AddComponent<LayoutElement>();
        layout.ignoreLayout = true;
        graphic.color = fill;
        graphic.Radius = radius;
        graphic.BorderWidth = borderWidth;
        graphic.BorderColor = Line;
        graphic.raycastTarget = true;
        SpaceCasino.UI.OasPixelFrameGraphic.Attach(graphic);
        return graphic;
    }

    public static void AddShopBagGlyph(Transform parent, Color color)
    {
        if (parent == null || parent.Find("OasShopBagGlyph") != null) return;
        RectTransform root = CreateGlyphRoot(parent, "OasShopBagGlyph");
        CreateGlyphPart(root, "Bag", color, new Vector2(21f, 17f), new Vector2(0f, -3f));
        CreateGlyphPart(root, "HandleLeft", color, new Vector2(2f, 7f), new Vector2(-6f, 7f));
        CreateGlyphPart(root, "HandleRight", color, new Vector2(2f, 7f), new Vector2(6f, 7f));
        CreateGlyphPart(root, "HandleTop", color, new Vector2(14f, 2f), new Vector2(0f, 10f));
    }

    public static void AddHouseGlyph(Transform parent, Color color, Color cutout)
    {
        if (parent == null || parent.Find("OasHouseGlyph") != null) return;
        RectTransform root = CreateGlyphRoot(parent, "OasHouseGlyph");
        CreateGlyphPart(root, "House", color, new Vector2(18f, 14f), new Vector2(0f, -4f));
        CreateGlyphPart(root, "RoofLeft", color, new Vector2(15f, 3f), new Vector2(-5f, 4f), 38f);
        CreateGlyphPart(root, "RoofRight", color, new Vector2(15f, 3f), new Vector2(5f, 4f), -38f);
        CreateGlyphPart(root, "Door", cutout, new Vector2(5f, 9f), new Vector2(0f, -6f));
    }

    public static void AddMultiplayerGlyph(Transform parent, Color color)
    {
        if (parent == null || parent.Find("OasMultiplayerGlyph") != null) return;
        RectTransform root = CreateGlyphRoot(parent, "OasMultiplayerGlyph");
        CreateGlyphPart(root, "PlayerLeft", color, new Vector2(7f, 7f), new Vector2(-7f, 7f));
        CreateGlyphPart(root, "PlayerRight", color, new Vector2(7f, 7f), new Vector2(7f, 7f));
        CreateGlyphPart(root, "GroupLeft", color, new Vector2(11f, 10f), new Vector2(-7f, -5f));
        CreateGlyphPart(root, "GroupRight", color, new Vector2(11f, 10f), new Vector2(7f, -5f));
    }

    public static void AddCameraGlyph(Transform parent, bool multiple)
    {
        string rootName = multiple ? "OasCameraSwitchGlyph" : "OasPhotoGlyph";
        if (parent == null || parent.Find(rootName) != null) return;
        RectTransform root = CreateGlyphRoot(parent, rootName);
        if (multiple)
        {
            AddCameraBody(root, "BackCamera", new Vector2(-4f, 3f), Muted, 0.82f);
            AddCameraBody(root, "FrontCamera", new Vector2(4f, -3f), Action, 0.82f);
            return;
        }
        AddCameraBody(root, "Camera", Vector2.zero, Action, 1f);
    }

    internal static void ApplyFlatTab(Button button, TMP_Text label, bool selected)
    {
        if (button == null) return;
        button.transition = Selectable.Transition.None;
        if (button.targetGraphic is OasRoundedGraphic rounded)
        {
            rounded.color = Color.white;
            rounded.BorderWidth = 0f;
        }
        else if (button.targetGraphic != null)
        {
            button.targetGraphic.color = Color.white;
        }

        if (label != null)
        {
            label.color = selected ? SelectedText : Body;
            label.alignment = TextAlignmentOptions.MidlineLeft;
            label.enableAutoSizing = true;
            label.fontSizeMin = 10f;
            label.fontSizeMax = 16f;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Overflow;
        }

        Transform underlineTransform = button.transform.Find("OasTabUnderline");
        Image underline = null;
        if (underlineTransform == null)
        {
            var underlineObject = new GameObject("OasTabUnderline", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            underlineObject.layer = button.gameObject.layer;
            underlineObject.transform.SetParent(button.transform, false);
            underlineTransform = underlineObject.transform;
        }
        underlineTransform.TryGetComponent(out underline);
        if (underline == null) return;
        underline.color = Action;
        underline.raycastTarget = false;
        RectTransform underlineRect = underline.rectTransform;
        underlineRect.anchorMin = Vector2.zero;
        underlineRect.anchorMax = new Vector2(1f, 0f);
        underlineRect.offsetMin = Vector2.zero;
        underlineRect.offsetMax = new Vector2(0f, 2f);
        underline.enabled = selected;
        button.transition = Selectable.Transition.None;
        if (!button.TryGetComponent(out SpaceCasino.UI.OasSelectableView view))
            view = button.gameObject.AddComponent<SpaceCasino.UI.OasSelectableView>();
        view.Configure(button, button.targetGraphic);
        view.SetPageSelected(selected);
    }

    static void AddCameraBody(Transform parent, string name, Vector2 position, Color color, float scale)
    {
        RectTransform body = CreateGlyphPart(parent, name, color, new Vector2(24f, 16f) * scale, position);
        CreateGlyphPart(body, "Top", color, new Vector2(8f, 4f) * scale,
            new Vector2(-5f, 10f) * scale);
        CreateGlyphPart(body, "Lens", Panel, new Vector2(8f, 8f) * scale, Vector2.zero);
        CreateGlyphPart(body, "LensCore", color, new Vector2(3f, 3f) * scale, Vector2.zero);
    }

    static RectTransform CreateGlyphRoot(Transform parent, string name)
    {
        var rootObject = new GameObject(name, typeof(RectTransform));
        rootObject.layer = parent.gameObject.layer;
        rootObject.transform.SetParent(parent, false);
        RectTransform root = (RectTransform)rootObject.transform;
        root.anchorMin = Vector2.zero;
        root.anchorMax = Vector2.one;
        root.offsetMin = Vector2.zero;
        root.offsetMax = Vector2.zero;
        return root;
    }

    static RectTransform CreateGlyphPart(Transform parent, string name, Color color,
        Vector2 size, Vector2 position, float rotation = 0f)
    {
        var partObject = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        partObject.layer = parent.gameObject.layer;
        partObject.transform.SetParent(parent, false);
        RectTransform rect = (RectTransform)partObject.transform;
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = size;
        rect.anchoredPosition = position;
        rect.localRotation = Quaternion.Euler(0f, 0f, rotation);
        if (partObject.TryGetComponent(out Image image))
        {
            image.color = color;
            image.raycastTarget = false;
        }
        return rect;
    }
}

/// <summary>言語別フォントと複製材質の生命周期を管理する。</summary>
internal sealed class OasHudThemeRuntime : IDisposable
{
    readonly OasHudThemeAssets m_Assets;
    readonly FontSettingsSO m_Fallback;
    Material m_BodyMaterial;
    Material m_HeadingMaterial;

    public TMP_FontAsset BodyFont { get; private set; }
    public TMP_FontAsset HeadingFont { get; private set; }
    public LocalizationLanguage Language { get; private set; }

    public OasHudThemeRuntime(OasHudThemeAssets assets, FontSettingsSO fallback, LocalizationLanguage language)
    {
        m_Assets = assets;
        m_Fallback = fallback;
        SetLanguage(language);
    }

    public void SetLanguage(LocalizationLanguage language)
    {
        Language = language;
        FontSettingsSO bodySettings = m_Assets != null && m_Assets.BodyFontSettings != null
            ? m_Assets.BodyFontSettings
            : m_Fallback;
        FontSettingsSO headingSettings = m_Assets != null && m_Assets.HeadingFontSettings != null
            ? m_Assets.HeadingFontSettings
            : bodySettings;
        BodyFont = bodySettings != null ? bodySettings.GetFont(language) : null;
        HeadingFont = BodyFont != null ? BodyFont : headingSettings != null ? headingSettings.GetFont(language) : null;

        DestroyMaterial(ref m_BodyMaterial);
        DestroyMaterial(ref m_HeadingMaterial);
        m_BodyMaterial = CreateCleanMaterial(BodyFont);
        m_HeadingMaterial = CreateCleanMaterial(HeadingFont);
    }

    public void ApplyBody(TMP_Text text)
    {
        Apply(text, BodyFont, m_BodyMaterial);
    }

    public void ApplyHeading(TMP_Text text)
    {
        Apply(text, HeadingFont != null ? HeadingFont : BodyFont,
            m_HeadingMaterial != null ? m_HeadingMaterial : m_BodyMaterial);
    }

    public void ApplyButton(Button button, bool primary)
    {
        if (button == null) return;
        if (button.TryGetComponent(out Image legacyImage)) legacyImage.enabled = false;
        OasRoundedGraphic surface = OasHudTheme.AddSurface(
            button.gameObject,
            primary ? OasHudTheme.Action : OasHudTheme.Card,
            2f, 0f);
        button.targetGraphic = surface;
        ColorBlock colors = button.colors;
        colors.normalColor = Color.white;
        colors.highlightedColor = Color.white;
        colors.selectedColor = Color.white;
        colors.pressedColor = primary
            ? new Color(0.78f, 0.68f, 0.62f, 1f)
            : new Color(0.82f, 0.72f, 0.64f, 1f);
        colors.disabledColor = new Color(0.5f, 0.5f, 0.5f, 0.72f);
        colors.colorMultiplier = 1f;
        button.colors = colors;
        button.transition = Selectable.Transition.None;
        if (!button.TryGetComponent(out SpaceCasino.UI.OasSelectableView view))
            view = button.gameObject.AddComponent<SpaceCasino.UI.OasSelectableView>();
        view.Configure(button, surface, false, primary);
    }

    public void Dispose()
    {
        DestroyMaterial(ref m_BodyMaterial);
        DestroyMaterial(ref m_HeadingMaterial);
        BodyFont = null;
        HeadingFont = null;
    }

    static void Apply(TMP_Text text, TMP_FontAsset font, Material material)
    {
        if (text == null) return;
        if (font != null) text.font = font;
        if (material != null) text.fontSharedMaterial = material;
    }

    static Material CreateCleanMaterial(TMP_FontAsset font)
    {
        if (font == null || font.material == null) return null;
        var material = new Material(font.material)
        {
            name = $"{font.name} OAS HUD (Instance)",
            hideFlags = HideFlags.HideAndDontSave,
        };
        SetIfPresent(material, "_OutlineWidth", 0f);
        SetIfPresent(material, "_FaceDilate", 0f);
        SetIfPresent(material, "_GlowPower", 0f);
        SetIfPresent(material, "_UnderlayDilate", 0f);
        SetIfPresent(material, "_UnderlaySoftness", 0f);
        material.DisableKeyword("OUTLINE_ON");
        material.DisableKeyword("GLOW_ON");
        material.DisableKeyword("UNDERLAY_ON");
        material.DisableKeyword("UNDERLAY_INNER");
        return material;
    }

    static void SetIfPresent(Material material, string property, float value)
    {
        if (material.HasProperty(property)) material.SetFloat(property, value);
    }

    static void DestroyMaterial(ref Material material)
    {
        if (material == null) return;
        if (Application.isPlaying) UnityEngine.Object.Destroy(material);
        else UnityEngine.Object.DestroyImmediate(material);
        material = null;
    }
}

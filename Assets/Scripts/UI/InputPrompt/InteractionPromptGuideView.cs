using System;
using TextImport;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SpaceCasino.UI
{
    public struct InteractionPromptGuidePresentation
    {
        public bool Visible;
        public LocalizationLanguage Language;
        public string ContextKeys;
        public string ContextLabel;
        public string SelectionKeys;
        public string SelectionTargetName;
        public string AscentKeys;
        public string DescentKeys;
        public string CursorKeys;
        public bool CameraControlEnabled;
        public string RadialKeys;
        public string MenuKeys;
        public string SystemMenuKeys;
        public bool Expanded;
    }

    /// <summary>保存済みUGUI参照だけを更新する常設操作ガイド。</summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class InteractionPromptGuideView : MonoBehaviour
    {
        [Serializable]
        public sealed class FontMaterialPresetReferences
        {
            [SerializeField] Material m_Japanese;
            [SerializeField] Material m_English;
            [SerializeField] Material m_Chinese;
            [SerializeField] Material m_Russian;
            [SerializeField] Material m_Korean;

            public Material Get(LocalizationLanguage language)
            {
                return language switch
                {
                    LocalizationLanguage.EN => m_English,
                    LocalizationLanguage.CN => m_Chinese,
                    LocalizationLanguage.RU => m_Russian,
                    LocalizationLanguage.KO => m_Korean,
                    _ => m_Japanese,
                };
            }

#if UNITY_EDITOR
            public void EditorAssign(
                Material japanese,
                Material english,
                Material chinese,
                Material russian,
                Material korean)
            {
                m_Japanese = japanese;
                m_English = english;
                m_Chinese = chinese;
                m_Russian = russian;
                m_Korean = korean;
            }
#endif
        }

        [Serializable]
        public sealed class RowReference
        {
            [SerializeField] GameObject m_Root;
            [SerializeField] TMP_Text m_Keys;
            [SerializeField] TMP_Text m_Label;
            float m_OriginalKeyFontSize;
            bool m_HasOriginalKeyFontSize;

            public bool IsAssigned => m_Root != null && m_Keys != null && m_Label != null;

            public void Apply(
                bool visible,
                string keys,
                string label,
                TMP_FontAsset font,
                Material fontMaterial)
            {
                if (m_Root == null) return;
                if (m_Root.activeSelf != visible) m_Root.SetActive(visible);
                if (!visible) return;

                if (Application.isPlaying && !m_HasOriginalKeyFontSize && m_Keys != null)
                {
                    m_OriginalKeyFontSize = m_Keys.fontSize;
                    m_HasOriginalKeyFontSize = true;
                }
                if (Application.isPlaying && m_Keys != null && m_HasOriginalKeyFontSize)
                {
                    // キーが3つ以上並ぶときも、操作名の前に余白を残す。
                    bool isGlyph = keys?.IndexOf("<sprite", StringComparison.OrdinalIgnoreCase) >= 0;
                    int separator = keys?.IndexOf(" / ", StringComparison.Ordinal) ?? -1;
                    bool hasManyKeys = separator >= 0 && keys.IndexOf(" / ", separator + 3, StringComparison.Ordinal) >= 0;
                    m_Keys.fontSize = !isGlyph ? Mathf.Min(m_OriginalKeyFontSize, 20f)
                        : hasManyKeys ? Mathf.Min(m_OriginalKeyFontSize, 24f)
                        : m_OriginalKeyFontSize;
                }
                SetText(m_Keys, keys, font, fontMaterial);
                SetText(m_Label, label, font, fontMaterial);
            }

            static void SetText(TMP_Text target, string value, TMP_FontAsset font, Material fontMaterial)
            {
                if (target == null) return;
                value ??= string.Empty;
                if (target.text != value) target.text = value;
                if (font != null && target.font != font) target.font = font;
                target.color = OasHudTheme.Body;

                // フォント設定後に専用プリセットを当てる。言語切替で同じフォントを使う場合も
                // 前言語のプリセットを残さず、TMPのフォールバック材質生成元も正しく保つ。
                Material resolvedMaterial = fontMaterial != null
                    ? fontMaterial
                    : font != null ? font.material : null;
                if (resolvedMaterial != null && target.fontSharedMaterial != resolvedMaterial)
                    target.fontSharedMaterial = resolvedMaterial;
            }
        }

        [Serializable]
        public sealed class AltitudeRowReference
        {
            [SerializeField] GameObject m_Root;
            [SerializeField] RowReference m_Ascent;
            [SerializeField] RowReference m_Descent;

            public bool IsAssigned => m_Root != null && m_Ascent?.IsAssigned == true && m_Descent?.IsAssigned == true;

            public void Apply(
                bool visible,
                string ascentKeys,
                string ascentLabel,
                string descentKeys,
                string descentLabel,
                TMP_FontAsset font,
                Material fontMaterial)
            {
                if (m_Root == null) return;
                if (m_Root.activeSelf != visible) m_Root.SetActive(visible);
                if (!visible) return;
                m_Ascent?.Apply(!string.IsNullOrEmpty(ascentKeys), ascentKeys, ascentLabel, font, fontMaterial);
                m_Descent?.Apply(!string.IsNullOrEmpty(descentKeys), descentKeys, descentLabel, font, fontMaterial);
            }
        }

        [Header("保存済み参照")]
        [SerializeField] CanvasGroup m_RootCanvasGroup;
        [SerializeField, Tooltip("狭い画面でのみ等比縮小する専用の中間RectTransform。pivotは上端に設定する")]
        RectTransform m_AutoFitRoot;
        [SerializeField, Tooltip("背景・レイアウト・全行をまとめたデザインroot。scaleを自動変更しない")]
        RectTransform m_VisualRoot;
        [SerializeField, Tooltip("狭い画面で重なりを避ける下側HUD（HomeServiceCards）")]
        RectTransform m_BottomBoundary;
        [SerializeField, Min(0f)] float m_BoundaryGap = 12f;
        [SerializeField] RowReference m_ContextRow;
        [SerializeField] RowReference m_SelectionRow;
        [SerializeField] AltitudeRowReference m_AltitudeRow;
        [SerializeField] RowReference m_CursorRow;
        [SerializeField] RowReference m_RadialRow;
        [SerializeField] RowReference m_MenuRow;
        [SerializeField] RowReference m_SystemMenuRow;

        [Header("入力アイコン")]
        [SerializeField] InputPromptIconSetSO m_InputPromptIconSet;

        [Header("多言語")]
        [SerializeField] FontSettingsSO m_FontSettings;
        [SerializeField, Tooltip("このガイドだけに使う言語別TMPマテリアルプリセット。共有フォントのマテリアルは変更しない")]
        FontMaterialPresetReferences m_FontMaterialPresets = new FontMaterialPresetReferences();
        [SerializeField] TextDataSO m_SelectionFormat;
        [SerializeField] TextDataSO m_AscentLabel;
        [SerializeField] TextDataSO m_DescentLabel;
        [SerializeField] TextDataSO m_ShowCursorLabel;
        [SerializeField] TextDataSO m_CameraLookLabel;
        [SerializeField] TextDataSO m_ShowRadialLabel;
        [SerializeField] TextDataSO m_ShowMenuLabel;
        [SerializeField] TextDataSO m_ShowSystemMenuLabel;
        [SerializeField] TextDataSO m_TableSeatFormat;

        readonly Vector3[] m_VisualCorners = new Vector3[4];
        readonly Vector3[] m_BoundaryCorners = new Vector3[4];
        DrivenRectTransformTracker m_AutoFitTracker;
        Image m_ContextBackdrop;

#if UNITY_EDITOR
        [Header("Edit Modeプレビュー")]
        [SerializeField] InputPromptDeviceStyle m_EditorPreviewDevice = InputPromptDeviceStyle.KeyboardMouse;
        [SerializeField] LocalizationLanguage m_EditorPreviewLanguage = LocalizationLanguage.JP;
        [SerializeField] bool m_EditorPreviewHasTarget = true;
        [SerializeField] bool m_EditorPreviewCameraControl = true;
        [SerializeField, Tooltip("操作案内を展開した状態をプレビューする")]
        bool m_EditorPreviewControlsExpanded;
        bool m_EditorPreviewVisible = true;
#endif

        public bool IsRuntimeReady =>
            m_RootCanvasGroup != null &&
            m_AutoFitRoot != null &&
            m_VisualRoot != null &&
            m_ContextRow?.IsAssigned == true &&
            m_SelectionRow?.IsAssigned == true &&
            m_AltitudeRow?.IsAssigned == true &&
            m_CursorRow?.IsAssigned == true &&
            m_RadialRow?.IsAssigned == true &&
            m_MenuRow?.IsAssigned == true &&
            m_SystemMenuRow?.IsAssigned == true;

        public InputPromptIconSetSO IconSet => m_InputPromptIconSet;

        void OnEnable()
        {
            ConfigureAutoFitDriver();
            Canvas.willRenderCanvases -= FitVisualsToAvailableHeight;
            Canvas.willRenderCanvases += FitVisualsToAvailableHeight;
#if UNITY_EDITOR
            if (!Application.isPlaying) ApplyEditorPreview();
#endif
        }

        void OnDisable()
        {
            Canvas.willRenderCanvases -= FitVisualsToAvailableHeight;
            global::DroneCameraFilterCtrl.UnregisterUiExclusion(m_VisualRoot);
            m_AutoFitTracker.Clear();
            ApplyAutoFitScale(1f);
        }

        void ConfigureAutoFitDriver()
        {
            m_AutoFitTracker.Clear();
            if (m_AutoFitRoot != null)
            {
                m_AutoFitTracker.Add(this, m_AutoFitRoot, DrivenTransformProperties.Scale);
                // Driven解除中にPrefabへ(0,0,0)が保存されても、描画前に専用rootを正規化する。
                ApplyAutoFitScale(1f);
            }
        }

        void FitVisualsToAvailableHeight()
        {
            if (m_AutoFitRoot == null || m_VisualRoot == null || !gameObject.activeInHierarchy) return;
            if (m_BottomBoundary == null || !m_BottomBoundary.gameObject.activeInHierarchy)
            {
                ApplyAutoFitScale(1f);
                return;
            }

            m_VisualRoot.GetWorldCorners(m_VisualCorners);
            m_BottomBoundary.GetWorldCorners(m_BoundaryCorners);

            // Visuals自身のデザインscaleを含めた高さを、AutoFit倍率1のワールド高へ戻す。
            float currentScale = Mathf.Max(0.0001f, Mathf.Abs(m_AutoFitRoot.localScale.y));
            float unscaledHeight = Mathf.Abs(m_VisualCorners[1].y - m_VisualCorners[0].y) / currentScale;
            if (unscaledHeight <= 0.01f)
            {
                ApplyAutoFitScale(1f);
                return;
            }

            float canvasScale = m_RootCanvasGroup != null && m_RootCanvasGroup.transform.lossyScale.y != 0f
                ? Mathf.Abs(m_RootCanvasGroup.transform.lossyScale.y)
                : 1f;
            float availableHeight = m_VisualCorners[1].y - m_BoundaryCorners[1].y - m_BoundaryGap * canvasScale;
            float targetScale = Mathf.Clamp01(availableHeight / unscaledHeight);
            ApplyAutoFitScale(targetScale);
        }

        void ApplyAutoFitScale(float scale)
        {
            if (m_AutoFitRoot == null) return;
            Vector3 current = m_AutoFitRoot.localScale;
            if (Mathf.Abs(current.x - scale) < 0.001f &&
                Mathf.Abs(current.y - scale) < 0.001f &&
                Mathf.Abs(current.z - 1f) < 0.001f)
                return;
            m_AutoFitRoot.localScale = new Vector3(scale, scale, 1f);
        }

        public void Apply(InteractionPromptGuidePresentation presentation)
        {
            if (!presentation.Visible)
            {
                Hide();
                return;
            }

            if (!gameObject.activeSelf) gameObject.SetActive(true);
            if (m_ContextBackdrop == null && m_VisualRoot != null)
                m_VisualRoot.TryGetComponent(out m_ContextBackdrop);
            if (m_ContextBackdrop != null)
            {
                m_ContextBackdrop.enabled = true;
                m_ContextBackdrop.material = null;
                m_ContextBackdrop.color = OasHudTheme.Panel;
            }
            if (Application.isPlaying)
            {
                global::DroneCameraFilterCtrl.RegisterUiExclusion(m_VisualRoot, 3f);
            }
            TMP_FontAsset font = m_FontSettings != null
                ? m_FontSettings.GetFont(presentation.Language)
                : null;
            Material fontMaterial = m_FontMaterialPresets?.Get(presentation.Language);

            bool hasContext = !string.IsNullOrEmpty(presentation.ContextLabel) &&
                              !string.IsNullOrEmpty(presentation.ContextKeys);
            bool hasSelection = !string.IsNullOrEmpty(presentation.SelectionTargetName) &&
                                !string.IsNullOrEmpty(presentation.SelectionKeys);
            bool hasAltitude = !string.IsNullOrEmpty(presentation.AscentKeys) ||
                               !string.IsNullOrEmpty(presentation.DescentKeys);

            m_ContextRow?.Apply(hasContext, presentation.ContextKeys, presentation.ContextLabel, font, fontMaterial);
            m_SelectionRow?.Apply(presentation.Expanded && hasSelection, presentation.SelectionKeys,
                Format(m_SelectionFormat, presentation.Language, "選択 {0}", presentation.SelectionTargetName),
                font, fontMaterial);
            m_AltitudeRow?.Apply(presentation.Expanded && hasAltitude,
                presentation.AscentKeys, Localize(m_AscentLabel, presentation.Language, "上昇"),
                presentation.DescentKeys, Localize(m_DescentLabel, presentation.Language, "下降"),
                font, fontMaterial);
            m_CursorRow?.Apply(!string.IsNullOrEmpty(presentation.CursorKeys), presentation.CursorKeys,
                presentation.CameraControlEnabled
                    ? Localize(m_ShowCursorLabel, presentation.Language, "カーソルを表示")
                    : Localize(m_CameraLookLabel, presentation.Language, "カメラの向きを変える"),
                font, fontMaterial);
            m_RadialRow?.Apply((presentation.Expanded || !hasContext) && !string.IsNullOrEmpty(presentation.RadialKeys), presentation.RadialKeys,
                Localize(m_ShowRadialLabel, presentation.Language, "ラジアルメニューを表示（長押し）"),
                font, fontMaterial);
            m_MenuRow?.Apply(!string.IsNullOrEmpty(presentation.MenuKeys), presentation.MenuKeys,
                Localize(m_ShowMenuLabel, presentation.Language, "ゲーム内メニュー"), font, fontMaterial);
            m_SystemMenuRow?.Apply(!string.IsNullOrEmpty(presentation.SystemMenuKeys), presentation.SystemMenuKeys,
                presentation.Expanded
                    ? ExpandedCloseLabel(presentation.Language)
                    : Localize(m_ShowSystemMenuLabel, presentation.Language, "システムメニュー"), font, fontMaterial);
        }

        internal string GetTableSeatFormat(LocalizationLanguage language) =>
            Localize(m_TableSeatFormat, language, "着席する {0}");

        static string ExpandedCloseLabel(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "Close controls",
            LocalizationLanguage.CN => "关闭操作说明",
            LocalizationLanguage.RU => "Закрыть управление",
            LocalizationLanguage.KO => "조작 안내 닫기",
            _ => "操作一覧を閉じる",
        };

        public void Hide()
        {
            global::DroneCameraFilterCtrl.UnregisterUiExclusion(m_VisualRoot);
            if (gameObject.activeSelf) gameObject.SetActive(false);
        }

        static string Localize(TextDataSO data, LocalizationLanguage language, string fallback)
        {
            if (data == null) return fallback;
            string value = data.GetText(language);
            return string.IsNullOrEmpty(value) ? fallback : value;
        }

        static string Format(TextDataSO data, LocalizationLanguage language, string fallback, string value)
        {
            string format = Localize(data, language, fallback);
            try
            {
                return format.Contains("{0}") ? string.Format(format, value) : value;
            }
            catch (FormatException)
            {
                return value;
            }
        }

#if UNITY_EDITOR
        public event System.Action EditorPreviewChanged;
        public LocalizationLanguage EditorPreviewLanguage => m_EditorPreviewLanguage;
        public InputPromptDeviceStyle EditorPreviewDevice => m_EditorPreviewDevice;

        void OnValidate()
        {
            if (isActiveAndEnabled) ConfigureAutoFitDriver();
            if (!Application.isPlaying)
            {
                ApplyEditorPreview();
                EditorPreviewChanged?.Invoke();
            }
        }

        public void SetEditorPreviewVisible(bool visible)
        {
            m_EditorPreviewVisible = visible;
            ApplyEditorPreview();
        }

        public void SetEditorPreviewState(bool visible, bool controlsExpanded, bool hasTarget)
        {
            m_EditorPreviewVisible = visible;
            m_EditorPreviewControlsExpanded = controlsExpanded;
            m_EditorPreviewHasTarget = hasTarget;
            ApplyEditorPreview();
        }

        public void EditorAssignGuideStyle(
            InputPromptIconSetSO iconSet,
            Material japanese,
            Material english,
            Material chinese,
            Material russian,
            Material korean)
        {
            m_InputPromptIconSet = iconSet;
            m_FontMaterialPresets ??= new FontMaterialPresetReferences();
            m_FontMaterialPresets.EditorAssign(japanese, english, chinese, russian, korean);
            ApplyEditorPreview();
        }

        public void ApplyEditorPreview()
        {
            if (Application.isPlaying) return;
            if (!m_EditorPreviewVisible)
            {
                Hide();
                return;
            }

            string interactPath = m_EditorPreviewDevice == InputPromptDeviceStyle.KeyboardMouse
                ? "<Mouse>/leftButton" : "<Gamepad>/buttonSouth";
            string selectPath = m_EditorPreviewDevice == InputPromptDeviceStyle.KeyboardMouse
                ? "<Mouse>/rightButton" : "<Gamepad>/buttonWest";
            string ascentPath = m_EditorPreviewDevice == InputPromptDeviceStyle.KeyboardMouse
                ? "<Mouse>/scroll/down" : "<Gamepad>/dpad/down";
            string descentPath = m_EditorPreviewDevice == InputPromptDeviceStyle.KeyboardMouse
                ? "<Mouse>/scroll/up" : "<Gamepad>/dpad/up";
            string radialPath = m_EditorPreviewDevice == InputPromptDeviceStyle.KeyboardMouse
                ? "<Keyboard>/r" : "<Gamepad>/leftTrigger";
            bool keyboardMouse = m_EditorPreviewDevice == InputPromptDeviceStyle.KeyboardMouse;
            string systemMenuPath = keyboardMouse ? "<Keyboard>/escape" : "<Gamepad>/start";

            string Glyph(string path) =>
                m_InputPromptIconSet?.GetGlyphTag(path, m_EditorPreviewDevice, false) ?? path;

            Apply(new InteractionPromptGuidePresentation
            {
                Visible = true,
                Language = m_EditorPreviewLanguage,
                ContextKeys = m_EditorPreviewHasTarget ? Glyph(interactPath) : string.Empty,
                ContextLabel = m_EditorPreviewHasTarget ? PreviewContextLabel(m_EditorPreviewLanguage) : string.Empty,
                SelectionKeys = m_EditorPreviewHasTarget ? Glyph(selectPath) : string.Empty,
                SelectionTargetName = m_EditorPreviewHasTarget ? PreviewTargetName(m_EditorPreviewLanguage) : string.Empty,
                AscentKeys = Glyph(ascentPath),
                DescentKeys = Glyph(descentPath),
                CursorKeys = m_EditorPreviewDevice == InputPromptDeviceStyle.KeyboardMouse
                    ? Glyph(m_EditorPreviewCameraControl ? "<Keyboard>/space" : "<Mouse>/leftButton")
                    : string.Empty,
                CameraControlEnabled = m_EditorPreviewCameraControl,
                RadialKeys = Glyph(radialPath),
                MenuKeys = keyboardMouse ? Glyph("<Keyboard>/tab") : string.Empty,
                SystemMenuKeys = Glyph(systemMenuPath),
                Expanded = m_EditorPreviewControlsExpanded,
            });
        }

        static string PreviewContextLabel(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "Talk to Sample",
            LocalizationLanguage.CN => "与示例交谈",
            LocalizationLanguage.RU => "Поговорить с примером",
            LocalizationLanguage.KO => "샘플에게 말 걸기",
            _ => "話す サンプル",
        };

        static string PreviewTargetName(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "Sample building",
            LocalizationLanguage.CN => "示例建筑",
            LocalizationLanguage.RU => "Пример здания",
            LocalizationLanguage.KO => "샘플 건축물",
            _ => "サンプル建築物",
        };
#endif
    }
}

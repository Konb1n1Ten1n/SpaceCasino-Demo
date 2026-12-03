using Cysharp.Threading.Tasks;
using DG.Tweening;
using System;
using System.Collections.Generic;
using System.Threading;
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
    public void SettingTab(int settingTabIndex)
    {
        if (StartScene.IsAnimation) return;
        if (StartScene.SettingTabTargetIndex == settingTabIndex) return;

        // タブ背景のX軸位置をアニメーション
        RectTransform buttonRect = StartScene.SettingTabButton[settingTabIndex].GetComponent<RectTransform>();
        RectTransform bgRect = StartScene.StartSceneTabBackground != null ? StartScene.StartSceneTabBackground.rectTransform : null;
        if (buttonRect != null && bgRect != null)
        {
            // レイアウト（GridLayoutGroup）はフレーム末に確定するため、
            // 開いた直後は古い座標が残っている。ワールド座標を読む前に確定させる。
            EnsureSettingTabLayout(buttonRect);

            // Canvas上のカメラを取得
            // Canvas上のカメラを取得
            Canvas canvas = bgRect.GetComponentInParent<Canvas>();
            Camera cam = canvas != null && canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : m_UICamera;

            // ボタンの中央位置（スクリーン座標）を取得
            // ボタンの中央位置（スクリーン座標）を取得
            Vector3[] corners = new Vector3[4];
            buttonRect.GetWorldCorners(corners);
            Vector2 screenPos = RectTransformUtility.WorldToScreenPoint(cam, (corners[0] + corners[2]) / 2f);

            // 背景の親のローカル座標に変換
            RectTransform bgParent = bgRect.parent as RectTransform;
            if (bgParent != null)
            {
                Vector2 localPos;
                if (RectTransformUtility.ScreenPointToLocalPointInRectangle(bgParent, screenPos, cam, out localPos))
                {
                    // 縦タブリストに対応するため両軸アニメーション
                    bgRect.DOAnchorPos(localPos, StartScene.TabMoveXDuration)
                        .SetEase(Ease.OutQuad);
                }
            }
        }

        if (StartScene.SettingTabTargetIndex != -1)
        {
            StartScene.SettingTabButton[StartScene.SettingTabTargetIndex].interactable = true;
            StartScene.SettingElementGroup[StartScene.SettingTabTargetIndex].gameObject.SetActive(false);
        }

        StartScene.SettingTabButton[settingTabIndex].interactable = false;
        StartScene.SettingElementGroup[settingTabIndex].gameObject.SetActive(true);

        StartScene.SettingTabTargetIndex = settingTabIndex;
        UpdateGameSettingTabPresentation(StartScene.SettingTabButton, settingTabIndex, StartScene.StartSceneTabBackground);
        InvalidateNavigationTargetCache();
    }

    public void SettingTabNoAnimation(int settingTabIndex)
    {
        if (StartScene.SettingTabTargetIndex == settingTabIndex) return;

        // タブ背景のX軸位置を即座に設定（アニメーション無し）
        RectTransform buttonRect = StartScene.SettingTabButton[settingTabIndex].GetComponent<RectTransform>();
        RectTransform bgRect = StartScene.StartSceneTabBackground != null ? StartScene.StartSceneTabBackground.rectTransform : null;
        if (buttonRect != null && bgRect != null)
        {
            // 開いた直後はレイアウトが未確定のため、ワールド座標を読む前に確定させる
            EnsureSettingTabLayout(buttonRect);

            // Canvas上のカメラを取得
            Canvas canvas = bgRect.GetComponentInParent<Canvas>();
            Camera cam = canvas != null && canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : m_UICamera;

            // ボタンの中央位置（スクリーン座標）を取得
            Vector3[] corners = new Vector3[4];
            buttonRect.GetWorldCorners(corners);
            Vector2 screenPos = RectTransformUtility.WorldToScreenPoint(cam, (corners[0] + corners[2]) / 2f);

            // 背景の親のローカル座標に変換
            RectTransform bgParent = bgRect.parent as RectTransform;
            if (bgParent != null)
            {
                Vector2 localPos;
                if (RectTransformUtility.ScreenPointToLocalPointInRectangle(bgParent, screenPos, cam, out localPos))
                {
                    // 縦タブリストに対応するため両軸を即座に設定
                    bgRect.anchoredPosition = localPos;
                }
            }
        }

        for (int i = 0; i < StartScene.SettingTabButton.Length; i++)
        {
            if (i != 0)
            {
                StartScene.SettingTabButton[i].interactable = true;
                StartScene.SettingElementGroup[i].gameObject.SetActive(false);
            }
        }

        if (StartScene.SettingTabTargetIndex != -1)
        {
            StartScene.SettingTabButton[StartScene.SettingTabTargetIndex].interactable = true;
            StartScene.SettingElementGroup[StartScene.SettingTabTargetIndex].gameObject.SetActive(false);
        }

        StartScene.SettingTabButton[settingTabIndex].interactable = false;
        StartScene.SettingElementGroup[settingTabIndex].gameObject.SetActive(true);

        StartScene.SettingTabTargetIndex = settingTabIndex;
        UpdateGameSettingTabPresentation(StartScene.SettingTabButton, settingTabIndex, StartScene.StartSceneTabBackground);
        InvalidateNavigationTargetCache();
    }

    /// <summary>
    /// タブボタンのUnity標準ナビゲーション（十字キーでの自動移動）を無効化する関数
    /// </summary>
    /// <param name="tabs"></param>
    void ConfigureSettingNavigationChrome(SettingNavigationContext context)
    {
        if (context == null)
            return;

        DisableSelectableNavigation(context.TabButtons);
        DisableSelectableNavigation(context.CloseButton);
        DisableSelectableNavigation(context.ApplyButton);
        DisableSelectableNavigation(context.BackStartDisplayButton);
        if (context.FooterContainer != null)
            DisableSelectableNavigation(context.FooterContainer.GetComponentsInChildren<Selectable>(true));
    }

    void DisableTabNavigation(Button[] tabs)
    {
        DisableSelectableNavigation(tabs);
    }

    void DisableSelectableNavigation(Selectable[] selectables)
    {
        if (selectables == null)
            return;

        for (int i = 0; i < selectables.Length; i++)
            DisableSelectableNavigation(selectables[i]);
    }

    void DisableSelectableNavigation(Selectable selectable)
    {
        if (selectable == null)
            return;

        Navigation nav = selectable.navigation;
        nav.mode = Navigation.Mode.None;
        selectable.navigation = nav;
    }

    /// <summary>
    /// 設定ドロップダウンとスライダーの初期化
    /// </summary>
    void InitializeSettingDropdowns()
    {
        ApplySettingDropdownsInit(false);
    }

    /// <summary>
    /// 解像度ドロップダウンの初期化
    /// </summary>
    void InitializeResolutionDropdown()
    {
        Resolution[] allResolutions = Screen.resolutions;
        System.Collections.Generic.List<Resolution> resolutions16x9 = new System.Collections.Generic.List<Resolution>();
        System.Collections.Generic.HashSet<string> addedResolutions = new System.Collections.Generic.HashSet<string>();

        // 16:9の解像度をフィルタリング（重複を除外）
        foreach (Resolution res in allResolutions)
        {
            float aspect = (float)res.width / (float)res.height;
            if (Mathf.Abs(aspect - 16f / 9f) < 0.01f)
            {
                string resKey = $"{res.width}x{res.height}";
                if (!addedResolutions.Contains(resKey))
                {
                    resolutions16x9.Add(res);
                    addedResolutions.Add(resKey);
                }
            }
        }

        m_SupportedResolutions = resolutions16x9.ToArray();

        // ドロップダウンのオプションを作成
        StartScene.Resolution.ClearOptions();
        System.Collections.Generic.List<string> options = new System.Collections.Generic.List<string>();
        int currentResolutionIndex = 0;

        for (int i = 0; i < m_SupportedResolutions.Length; i++)
        {
            options.Add($"{m_SupportedResolutions[i].width} x {m_SupportedResolutions[i].height}");

            // 現在の解像度を検索
            if (m_SupportedResolutions[i].width == Screen.width && 
                m_SupportedResolutions[i].height == Screen.height)
            {
                currentResolutionIndex = i;
            }
        }

        StartScene.Resolution.AddOptions(options);
        StartScene.Resolution.value = currentResolutionIndex;
        StartScene.Resolution.RefreshShownValue();

        m_PreviousResolutionIndex = currentResolutionIndex;
    }

    /// <summary>
    /// スクリーンモードドロップダウンの初期化
    /// </summary>
    void InitializeScreenModeDropdown()
    {
        StartScene.ScreenMode.ClearOptions();
        var options = GetScreenModeOptions(m_CurrentLanguage);
        StartScene.ScreenMode.AddOptions(options);

        // 現在のスクリーンモードを取得
        int currentModeIndex = 0;
        switch (Screen.fullScreenMode)
        {
            case FullScreenMode.ExclusiveFullScreen:
                currentModeIndex = 0;
                break;
            case FullScreenMode.FullScreenWindow:
                currentModeIndex = 1;
                break;
            case FullScreenMode.Windowed:
                currentModeIndex = 2;
                break;
        }

        StartScene.ScreenMode.value = currentModeIndex;
        StartScene.ScreenMode.RefreshShownValue();

        m_PreviousScreenMode = Screen.fullScreenMode;
    }

    /// <summary>
    /// フレームレートスライダーの初期化
    /// </summary>
    void InitializeFramerateSlider()
    {
        // ゲームパッドの上下ナビゲーションがスライダーではなく隣の数値入力欄に
        // フォーカスしてしまい調整できなくなる不具合を防ぐため、ナビゲーション対象から除外する
        DisableSelectableNavigation(StartScene.FramerateValue);

        StartScene.Framerate.minValue = MIN_FRAMERATE;
        StartScene.Framerate.maxValue = MAX_FRAMERATE;
        StartScene.Framerate.wholeNumbers = true;

        // 現在のフレームレートを取得（-1の場合は300をデフォルトとする）
        int currentFramerate = Application.targetFrameRate > 0 ? Application.targetFrameRate : 300;
        currentFramerate = Mathf.Clamp(currentFramerate, MIN_FRAMERATE, MAX_FRAMERATE);

        StartScene.Framerate.value = currentFramerate;
        StartScene.FramerateValue.text = currentFramerate.ToString();

        m_PreviousFramerate = currentFramerate;
    }

    /// <summary>
    /// 解像度ドロップダウンが変更されたときの処理
    /// </summary>
    public void ResolutionDropdown()
    {
        // ドロップダウンの値が変更されただけでは適用しない（Applyボタンで適用）
    }

    /// <summary>
    /// スクリーンモードドロップダウンが変更されたときの処理
    /// </summary>
    public void ScreenModeDropdown()
    {
        // ドロップダウンの値が変更されただけでは適用しない（Applyボタンで適用）
    }

    /// <summary>
    /// フレームレートスライダーが変更されたときの処理
    /// </summary>
    void OnFramerateSliderChanged(float value)
    {
        int framerate = Mathf.RoundToInt(value);
        framerate = Mathf.Clamp(framerate, MIN_FRAMERATE, MAX_FRAMERATE);
        StartScene.FramerateValue.text = framerate.ToString();
        AudioManager.Instance?.PlayGaugeAdjustSE();
    }

    /// <summary>
    /// フレームレート入力フィールドが変更されたときの処理
    /// </summary>
    void OnFramerateInputChanged(string input)
    {
        if (int.TryParse(input, out int framerate))
        {
            framerate = Mathf.Clamp(framerate, MIN_FRAMERATE, MAX_FRAMERATE);
            StartScene.Framerate.value = framerate;
            StartScene.FramerateValue.text = framerate.ToString();
        }
        else
        {
            // 無効な入力の場合、スライダーの値に戻す
            int currentFramerate = Mathf.RoundToInt(StartScene.Framerate.value);
            StartScene.FramerateValue.text = currentFramerate.ToString();
        }
    }

    /// <summary>
    /// 設定を適用
    /// </summary>
    public void ApplySettings()
    {
        if (StartScene.IsAnimation) return;
        if (StartScene.Resolution == null || StartScene.ScreenMode == null || StartScene.Framerate == null)
            return;

        try
        {
            ApplyDisplayAndSaveSettings(
                StartScene.Resolution, StartScene.ScreenMode, StartScene.Framerate, StartScene.VSync,
                StartScene.BackgroundFpsToggle, StartScene.RenderScale, StartScene.ShadowQuality, StartScene.EffectQuality,
                StartScene.MinimapToggle);
        }
        catch (System.Exception e)
        {
            Debug.LogError($"設定の適用に失敗しました: {e.Message}");
            RevertDisplaySettingsAfterApplyFailure();
        }

        HideDialogue(StartDialogueIndex.Setting).Forget();
    }

    /// <summary>
    /// タイトル／インゲーム共通の表示設定適用処理。
    /// 解像度・スクリーンモード・フレームレート・VSyncを即時適用し、
    /// 表示品質・画面設定を SettingsData へ書き込んでから GameConfig を保存する。
    /// 音量・感度・FOV等は各ハンドラ側で即時反映済みのため、ここでは扱わない。
    /// </summary>
    void ApplyDisplayAndSaveSettings(
        TMP_Dropdown resolution, TMP_Dropdown screenMode, Slider framerate, Toggle vSync,
        Toggle backgroundFpsToggle, Slider renderScale, TMP_Dropdown shadowQuality, TMP_Dropdown effectQuality,
        Toggle minimapToggle)
    {
        // 失敗時リバート用に前の設定を保存
        m_PreviousResolutionIndex = GetCurrentResolutionIndex();
        m_PreviousScreenMode = Screen.fullScreenMode;
        m_PreviousFramerate = Application.targetFrameRate;

        // 解像度とスクリーンモードを適用
        int resolutionIndex = resolution.value;
        if (resolutionIndex >= 0 && resolutionIndex < m_SupportedResolutions.Length)
        {
            Resolution selectedResolution = m_SupportedResolutions[resolutionIndex];
            FullScreenMode selectedMode = GetFullScreenModeFromDropdown(screenMode.value);

            // ユーザーが設定したフレームレートを使用
            int targetFramerate = Mathf.RoundToInt(framerate.value);
            Application.targetFrameRate = targetFramerate;

            Screen.SetResolution(selectedResolution.width, selectedResolution.height, selectedMode);
        }

        // VSyncを適用
        if (vSync != null)
            QualitySettings.vSyncCount = vSync.isOn ? 1 : 0;

        // 表示設定をSettingsDataへ明示的に書き込む
        // （SaveConfigAsyncはこれらランタイム値を捕捉しないため、ここが唯一の書き込み点）
        var settingsData = SaveManager.Instance?.GetSettings();
        if (settingsData != null)
        {
            if (vSync != null)
                settingsData.VSync = vSync.isOn;
            settingsData.TargetFrameRate = Mathf.RoundToInt(framerate.value);
            if (backgroundFpsToggle != null)
                settingsData.BackgroundFpsReduction = backgroundFpsToggle.isOn;

            // ミニマップHUDの表示可否。MinimapHud が毎更新でこの値を読むので、書くだけで反映される
            if (minimapToggle != null)
                settingsData.MinimapVisible = minimapToggle.isOn;

            // 描画品質を書き込み、Apply時のみ即時適用する（VSyncと同方式・リバート不要）
            if (renderScale != null)
                settingsData.RenderScalePercent = Mathf.RoundToInt(renderScale.value);
            if (shadowQuality != null)
                settingsData.ShadowQuality = shadowQuality.value;
            if (effectQuality != null)
                settingsData.EffectQuality = effectQuality.value;
            GraphicsQualityApplier.ApplyAll(settingsData);

            // 画面モード・解像度を書き込む（起動時に SaveManager.ApplySavedScreenSettings が復元する）
            settingsData.ScreenMode = screenMode.value;
            if (resolutionIndex >= 0 && resolutionIndex < m_SupportedResolutions.Length)
            {
                settingsData.ScreenWidth = m_SupportedResolutions[resolutionIndex].width;
                settingsData.ScreenHeight = m_SupportedResolutions[resolutionIndex].height;
            }
        }
        EnsureKeyBindingController().WriteToSettings();

        // 設定をGameConfigに保存（全書き込みは SaveManager 内で直列化される）
        if (SaveManager.Instance != null)
            SaveManager.Instance.SaveConfigAsync().Forget();
    }

    /// <summary>
    /// 表示設定の適用に失敗したとき、直前の解像度・スクリーンモード・フレームレートへ戻す。
    /// </summary>
    void RevertDisplaySettingsAfterApplyFailure()
    {
        if (m_PreviousResolutionIndex >= 0 && m_PreviousResolutionIndex < m_SupportedResolutions.Length)
        {
            Resolution prevResolution = m_SupportedResolutions[m_PreviousResolutionIndex];
            Screen.SetResolution(prevResolution.width, prevResolution.height, m_PreviousScreenMode);
            Application.targetFrameRate = m_PreviousFramerate;
        }
    }

    /// <summary>
    /// タイトル画面設定をリバートして閉じる
    /// </summary>
    public void CloseSettings()
    {
        AudioManager.Instance?.PlaySE(SeType.Cancel);

        // 音量（Master/BGM/SE）は即時反映・即時保存に変更したため、キャンセルでもリバートしない

        // マウス感度をリバート
        if (CameraManager.Instance != null)
        {
            CameraManager.Instance.MouseSensitivity = m_PreviousMouseSensitivity;
            CameraManager.Instance.GamepadLookSensitivity = m_PreviousGamepadSensitivity;
            if (CameraManager.Instance.FOVFitter != null)
                CameraManager.Instance.FOVFitter.fieldOfViewDegree = m_PreviousFov;
            CameraManager.Instance.NotifyChanged();
        }

        // VSyncはApply時のみ適用されるようになったため、リバート不要
        EnsureKeyBindingController().RestoreSnapshot();

        HideDialogue(StartDialogueIndex.Setting).Forget();
    }

    /// <summary>
    /// 現在の解像度のインデックスを取得
    /// </summary>
    int GetCurrentResolutionIndex()
    {
        for (int i = 0; i < m_SupportedResolutions.Length; i++)
        {
            if (m_SupportedResolutions[i].width == Screen.width && 
                m_SupportedResolutions[i].height == Screen.height)
            {
                return i;
            }
        }
        return 0;
    }

    /// <summary>
    /// ドロップダウンの値からFullScreenModeを取得
    /// </summary>
    FullScreenMode GetFullScreenModeFromDropdown(int index)
    {
        switch (index)
        {
            case 0: return FullScreenMode.ExclusiveFullScreen;
            case 1: return FullScreenMode.FullScreenWindow;
            case 2: return FullScreenMode.Windowed;
            default: return FullScreenMode.FullScreenWindow;
        }
    }

    void RemoveStartSettingListeners()
    {
        if (StartScene.Resolution != null) StartScene.Resolution.onValueChanged.RemoveAllListeners();
        if (StartScene.ScreenMode != null) StartScene.ScreenMode.onValueChanged.RemoveAllListeners();
        if (StartScene.Framerate != null) StartScene.Framerate.onValueChanged.RemoveAllListeners();
        if (StartScene.FramerateValue != null) StartScene.FramerateValue.onEndEdit.RemoveAllListeners();
        if (StartScene.VSync != null) StartScene.VSync.onValueChanged.RemoveAllListeners();
        if (StartScene.BackgroundFpsToggle != null) StartScene.BackgroundFpsToggle.onValueChanged.RemoveAllListeners();
        if (StartScene.MinimapToggle != null) StartScene.MinimapToggle.onValueChanged.RemoveAllListeners();
        if (StartScene.RenderScale != null) StartScene.RenderScale.onValueChanged.RemoveAllListeners();
        if (StartScene.RenderScaleValue != null) StartScene.RenderScaleValue.onEndEdit.RemoveAllListeners();
        if (StartScene.MasterVolume != null) StartScene.MasterVolume.onValueChanged.RemoveAllListeners();
        if (StartScene.MasterVolumeValue != null) StartScene.MasterVolumeValue.onEndEdit.RemoveAllListeners();
        if (StartScene.BgmVolume != null) StartScene.BgmVolume.onValueChanged.RemoveAllListeners();
        if (StartScene.BgmVolumeValue != null) StartScene.BgmVolumeValue.onEndEdit.RemoveAllListeners();
        if (StartScene.SeVolume != null) StartScene.SeVolume.onValueChanged.RemoveAllListeners();
        if (StartScene.SeVolumeValue != null) StartScene.SeVolumeValue.onEndEdit.RemoveAllListeners();
        if (StartScene.MouseSensitivity != null) StartScene.MouseSensitivity.onValueChanged.RemoveAllListeners();
        if (StartScene.MouseSensitivityValue != null) StartScene.MouseSensitivityValue.onEndEdit.RemoveAllListeners();
        if (StartScene.GamepadSensitivity != null) StartScene.GamepadSensitivity.onValueChanged.RemoveAllListeners();
        if (StartScene.GamepadSensitivityValue != null) StartScene.GamepadSensitivityValue.onEndEdit.RemoveAllListeners();
        if (StartScene.Fov != null) StartScene.Fov.onValueChanged.RemoveAllListeners();
        if (StartScene.FovValue != null) StartScene.FovValue.onEndEdit.RemoveAllListeners();
        EnsureKeyBindingController().RemoveStartKeyBindingListeners();
    }

    void EnsureStartControlSettingTab()
    {
        EnsureSettingTabEntry(
            StartScene.ControlSettingTabButton,
            StartScene.ControlSettingElementGroup,
            ref StartScene.SettingTabButton,
            ref StartScene.SettingElementGroup);

        if (m_StartControlTabListenerRegistered || StartScene.ControlSettingTabButton == null)
            return;

        StartScene.ControlSettingTabButton.onClick.AddListener(() =>
        {
            int tabIndex = IndexOfSettingTab(StartScene.SettingTabButton, StartScene.ControlSettingTabButton);
            if (tabIndex >= 0)
                SettingTab(tabIndex);
        });
        m_StartControlTabListenerRegistered = true;
    }

    void EnsureInGameControlSettingTab()
    {
        var setting = Fixed.SettingSet;
        EnsureSettingTabEntry(
            setting.ControlSettingTabButton,
            setting.ControlSettingElementGroup,
            ref setting.SettingTabButton,
            ref setting.SettingElementGroup);

        if (m_InGameControlTabListenerRegistered || setting.ControlSettingTabButton == null)
            return;

        setting.ControlSettingTabButton.onClick.AddListener(() =>
        {
            int tabIndex = IndexOfSettingTab(setting.SettingTabButton, setting.ControlSettingTabButton);
            if (tabIndex >= 0)
                InGame_SettingTab(tabIndex);
        });
        m_InGameControlTabListenerRegistered = true;
    }

    void EnsureSettingTabEntry(Button tabButton, RectTransform elementGroup, ref Button[] tabButtons, ref RectTransform[] elementGroups)
    {
        if (tabButton == null || elementGroup == null)
            return;

        if (HasSettingTabPair(tabButtons, elementGroups, tabButton, elementGroup))
            return;

        tabButtons = AppendSettingTabButton(tabButtons, tabButton);
        elementGroups = AppendSettingElementGroup(elementGroups, elementGroup);
    }

    bool HasSettingTabPair(Button[] tabButtons, RectTransform[] elementGroups, Button tabButton, RectTransform elementGroup)
    {
        if (tabButtons == null || elementGroups == null)
            return false;

        int count = Mathf.Min(tabButtons.Length, elementGroups.Length);
        for (int i = 0; i < count; i++)
        {
            if (tabButtons[i] == tabButton && elementGroups[i] == elementGroup)
                return true;
        }

        return false;
    }

    int IndexOfSettingTab(Button[] tabButtons, Button tabButton)
    {
        if (tabButtons == null || tabButton == null)
            return -1;

        for (int i = 0; i < tabButtons.Length; i++)
        {
            if (tabButtons[i] == tabButton)
                return i;
        }

        return -1;
    }

    Button[] AppendSettingTabButton(Button[] source, Button value)
    {
        int oldLength = source != null ? source.Length : 0;
        Button[] result = new Button[oldLength + 1];
        for (int i = 0; i < oldLength; i++)
            result[i] = source[i];
        result[oldLength] = value;
        return result;
    }

    RectTransform[] AppendSettingElementGroup(RectTransform[] source, RectTransform value)
    {
        int oldLength = source != null ? source.Length : 0;
        RectTransform[] result = new RectTransform[oldLength + 1];
        for (int i = 0; i < oldLength; i++)
            result[i] = source[i];
        result[oldLength] = value;
        return result;
    }

    public void InGame_SettingTab(int settingTabIndex)
    {
        var setting = Fixed.SettingSet;
        if (setting.IsAnimation) return;
        if (setting.SettingTabTargetIndex == settingTabIndex) return;

        // タブ背景のX軸位置をアニメーション
        RectTransform buttonRect = setting.SettingTabButton[settingTabIndex].transform as RectTransform;
        RectTransform bgRect = setting.StartSceneTabBackground != null ? setting.StartSceneTabBackground.rectTransform : null;
        if (buttonRect != null && bgRect != null)
        {
            // 開いた直後はレイアウトが未確定のため、ワールド座標を読む前に確定させる
            EnsureSettingTabLayout(buttonRect);

            // ボタンの中央位置（スクリーン座標）を取得
            Vector3[] corners = new Vector3[4];
            buttonRect.GetWorldCorners(corners);
            Vector2 screenPos = RectTransformUtility.WorldToScreenPoint(m_UICamera, (corners[0] + corners[2]) / 2f);

            // 背景の親のローカル座標に変換
            RectTransform bgParent = bgRect.parent as RectTransform;
            if (bgParent != null)
            {
                Vector2 localPos;
                if (RectTransformUtility.ScreenPointToLocalPointInRectangle(bgParent, screenPos, m_UICamera, out localPos))
                {
                    // 縦タブリストに対応するため両軸アニメーション
                    bgRect.DOAnchorPos(localPos, setting.TabMoveXDuration)
                        .SetEase(Ease.OutQuad);
                }
            }
        }

        if (setting.SettingTabTargetIndex != -1)
        {
            setting.SettingTabButton[setting.SettingTabTargetIndex].interactable = true;
            setting.SettingElementGroup[setting.SettingTabTargetIndex].gameObject.SetActive(false);
        }

        setting.SettingTabButton[settingTabIndex].interactable = false;
        setting.SettingElementGroup[settingTabIndex].gameObject.SetActive(true);

        setting.SettingTabTargetIndex = settingTabIndex;
        UpdateGameSettingTabPresentation(setting.SettingTabButton, settingTabIndex, setting.StartSceneTabBackground);
        InvalidateNavigationTargetCache();
    }

    public void InGame_SettingTabNoAnimation(int settingTabIndex)
    {
        var setting = Fixed.SettingSet;
        if (setting.SettingTabTargetIndex == settingTabIndex) return;

        // タブ背景のX軸位置を即座に設定（アニメーション無し！E
        RectTransform buttonRect = setting.SettingTabButton[settingTabIndex].transform as RectTransform;
        RectTransform bgRect = setting.StartSceneTabBackground != null ? setting.StartSceneTabBackground.rectTransform : null;
        if (buttonRect != null && bgRect != null)
        {
            // 設定を開いた直後はこのメソッドが表示と同じフレームで呼ばれ、
            // GridLayoutGroup のレイアウトがまだ確定していない（旧座標のまま）。
            // ワールド座標を読む前に確定させる。
            EnsureSettingTabLayout(buttonRect);

            // ボタンの中央位置（スクリーン座標）を取得
            Vector3[] corners = new Vector3[4];
            buttonRect.GetWorldCorners(corners);
            Vector2 screenPos = RectTransformUtility.WorldToScreenPoint(m_UICamera, (corners[0] + corners[2]) / 2f);

            // 背景の親のローカル座標に変換
            RectTransform bgParent = bgRect.parent as RectTransform;
            if (bgParent != null)
            {
                Vector2 localPos;
                if (RectTransformUtility.ScreenPointToLocalPointInRectangle(bgParent, screenPos, m_UICamera, out localPos))
                {
                    // 縦タブリストに対応するため両軸を即座に設定
                    bgRect.anchoredPosition = localPos;
                }
            }
        }

        for (int i = 0; i < setting.SettingTabButton.Length; i++)
        {
            if (i != 0)
            {
                setting.SettingTabButton[i].interactable = true;
                setting.SettingElementGroup[i].gameObject.SetActive(false);
            }
        }

        if (setting.SettingTabTargetIndex != -1)
        {
            setting.SettingTabButton[setting.SettingTabTargetIndex].interactable = true;
            setting.SettingElementGroup[setting.SettingTabTargetIndex].gameObject.SetActive(false);
        }

        setting.SettingTabButton[settingTabIndex].interactable = false;
        setting.SettingElementGroup[settingTabIndex].gameObject.SetActive(true);

        setting.SettingTabTargetIndex = settingTabIndex;
        UpdateGameSettingTabPresentation(setting.SettingTabButton, settingTabIndex, setting.StartSceneTabBackground);
        InvalidateNavigationTargetCache();
    }

    /// <summary>
    /// タブ選択バーの移動先をワールド座標から算出する前に、タブのレイアウトを確定させる。
    /// GridLayoutGroup はフレーム末にレイアウトするため、設定を開いた直後は
    /// タブボタンが旧座標のままで、そのまま読むとバーが誤った位置へ飛ぶ。
    /// </summary>
    void EnsureSettingTabLayout(RectTransform tabButtonRect)
    {
        if (tabButtonRect == null)
            return;

        // タブを並べているコンテナ（GridLayoutGroup を持つ親）を確定対象にする
        RectTransform tabsRoot = tabButtonRect.parent as RectTransform;
        if (tabsRoot == null)
            return;

        LayoutRebuilder.ForceRebuildLayoutImmediate(tabsRoot);
    }

    async UniTaskVoid SettingDialogue(InputAction.CallbackContext context)
    {
        if (this == null) return;

        // ⚠️ 演出（惑星間移動・タイトル↔惑星の遷移・緑化カットシーン）中は ESC を握り潰す。
        //    ESC は InputAction のコールバックで直接来るため、Update() 側のゲートでは止まらない。
        if (IsCinematicInputBlocked) return;

        // フィードバックUIが開いていれば、それだけを閉じて他の ESC 処理へ進ませない。
        // 送信中は誤って消えないよう、閉じずに true を返して握り潰す。
        if (TryCloseFeedbackDialog())
        {
            m_SystemMenuInputHandledFrame = Time.frameCount;
            return;
        }

        // 故郷の会話・案内は、システムメニューより先に閉じる。
        if (m_RabbitModal != null)
        {
            m_SystemMenuInputHandledFrame = Time.frameCount;
            CloseRabbitModal();
            RestoreGameplayCameraControlAfterModalUiClosed();
            return;
        }

        // 家のミニゲーム中は ESC でミニゲームを閉じる。
        // ⚠️ 全画面メニュー・設定より前に置くこと。あちらを開かせると、ミニゲームの暗幕の上に
        //    メニューが乗り、閉じたときにカメラ操作だけ先に戻る。
        if (SpaceCasino.House.HouseMiniGameHost.IsAnyPlaying)
        {
            SpaceCasino.House.HouseMiniGameHost.RequestExit();
            m_SystemMenuInputHandledFrame = Time.frameCount;
            return;
        }

        // The build context menu is modal.  Its submit/cancel buttons must not
        // also reach the global in-game settings action.
        if (IsContextMenuVisible) return;
        if (m_GameplayMenuClosedFrame == Time.frameCount)
            return;
        if (TryCloseGameplayMenuUiWithAnimation())
        {
            m_SystemMenuInputHandledFrame = Time.frameCount;
            return;
        }
        // InputAction のコールバックは Update より先に来るため、操作一覧と地図をここで閉じる。
        if (m_ContextHudControlsExpanded || m_ContextHudMapRequested)
        {
            CloseContextHudOverlays();
            m_SystemMenuInputHandledFrame = Time.frameCount;
            return;
        }
        if (Fixed.SettingSet?.MenuParentGroup == null) return;
        if (!CanDisplayInGameSettingMenu()) return;
        if (EnsureKeyBindingController().IsOperationActive)
        {
            EnsureKeyBindingController().CancelOperation();
            m_SystemMenuInputHandledFrame = Time.frameCount;
            return;
        }

        // 建築配置中はESCをキャンセルに使うため設定を開かない
        if (onBuildMode) return;

        // カジノゲームプレイ中は設定を開かない・閉じない
        if (IsCasinoPlaying) return;

        var settingMenuGroup = Fixed.SettingSet.MenuParentGroup;
        bool menuIsVisible =
            settingMenuGroup.gameObject.activeInHierarchy &&
            settingMenuGroup.alpha > 0f;

        if (menuIsVisible && m_SettingDetailExitFrame == Time.frameCount)
        {
            m_SystemMenuInputHandledFrame = Time.frameCount;
            return;
        }

        if (menuIsVisible && TryExitFixedSettingDetailFromMenuToggle())
        {
            m_SystemMenuInputHandledFrame = Time.frameCount;
            return;
        }

        // 設定画面が開いていれば閉じる（メニューから開いた場合は階層型動線でホームへ戻る）
        if (menuIsVisible)
        {
            m_SystemMenuInputHandledFrame = Time.frameCount;
            SetInGameSettingMenuVisible(false);
            RestoreGameplayCameraControlAfterModalUiClosed();

            if (m_OnCasinoScene)
            {
                CameraManager.Instance.Casino_MainCameraCtrl.EnableCameraControl();
            }

            // 全画面メニューが開いたままならホームへ戻す（メニュー非表示時は何もしない）
            ShowGameMenuHomeAfterPageClosed();
            return;
        }

        // 接続処理中でも、既に開いている設定を閉じる操作は上で許可する。
        // 新しくメニューや設定を開く側だけを止め、戻れない画面を作らない。
        if (IsMultiplayerConnectionTransitionBusy) return;

        // 共通シーン上の両惑星では小型システムメニューをトグルする。
        if (HasSystemMenuUi)
        {
            // 出発確認窓・セッション終了確認窓が開いていれば、まず確認窓だけを閉じる（階層型動線）
            if (TryCloseTravelConfirm())
            {
                m_SystemMenuInputHandledFrame = Time.frameCount;
                return;
            }
            if (TryCloseSessionCloseConfirm())
            {
                m_SystemMenuInputHandledFrame = Time.frameCount;
                return;
            }

            m_SystemMenuInputHandledFrame = Time.frameCount;
            if (m_IsGameMenuVisible)
                HideGameMenu();
            else
                ShowSystemMenu();
            return;
        }

        // メニュー未配線の旧シーンでは設定画面を直接開く。
        m_SystemMenuInputHandledFrame = Time.frameCount;
        await OpenInGameSettingDialogueAsync();
    }

    /// <summary>
    /// インゲーム設定画面を開く。旧 SettingDialogue の「開く」側の処理を抽出したもので、
    /// 全画面メニューの「設定」項目と、メニュー未配線シーンの ESC 直行フォールバックから呼ばれる。
    /// </summary>
    async UniTask OpenInGameSettingDialogueAsync()
    {
        if (Fixed.SettingSet?.MenuParentGroup == null) return;

        var settingMenuGroup = Fixed.SettingSet.MenuParentGroup;

        EnsureKeyBindingController().InitializeInGameKeyBindingSettings();
        SnapshotCurrentSettings();
        RestoreGlobalUiSnapshotsFor(settingMenuGroup.transform);
        m_InGameSettingMenuOpenedFrame = Time.frameCount;
        m_SuppressSettingRegionHighlightUntilNavigation = true;

        SetInGameSettingMenuVisible(true);

        // タブ選択（＝バー位置の算出）は必ず「表示後」に行う。
        // 非アクティブのままではレイアウトが確定できず、タブの旧座標からバー位置を計算してしまう。
        // 毎回タブ0から開くため、TargetIndex を -1 に戻してから呼ぶ（早期 return 回避）。
        Fixed.SettingSet.SettingTabTargetIndex = -1;
        InGame_SettingTabNoAnimation(0);

        // 開いた直後は無選択にする（自動選択すると触っていないタブがホバー風に光るため）
        ClearNavigationSelectionForFreshOpen(EventSystem.current);

        if (m_OnCasinoScene)
        {
            await UniTask.WaitUntil(() => CameraManager.Instance.Casino_MainCameraCtrl != null);

            CameraManager.Instance.Casino_MainCameraCtrl.DisableCameraControl();
        }
    }

    bool CanDisplayInGameSettingMenu()
    {
        if (m_OnCasinoScene || m_NotDisplayStartMenu)
            return true;

        return m_HomeSceneParentCanvasGroup == null ||
               m_HomeSceneParentCanvasGroup.gameObject.activeInHierarchy;
    }

    bool ShouldEnableInGameSettingAction()
    {
        return CanDisplayInGameSettingMenu();
    }

    void SetInGameSettingActionEnabled(bool enabled)
    {
        var action = Fixed.SettingSet?.ShowSettingAction;
        if (action == null)
            return;

        if (enabled)
            action.Enable();
        else
            action.Disable();
    }

    void SetInGameSettingMenuVisible(bool visible)
    {
        var menuGroup = Fixed.SettingSet?.MenuParentGroup;
        if (menuGroup == null)
            return;

        DOTween.Kill(menuGroup, false);

        if (visible)
            menuGroup.gameObject.SetActive(true);

        menuGroup.alpha = visible ? 1f : 0f;
        menuGroup.interactable = visible;
        menuGroup.blocksRaycasts = visible;

        if (!visible)
            menuGroup.gameObject.SetActive(false);

        // 設定メニュー表示中は、常時オンのドローンカメラフィルター（ビネット/走査線オーバーレイ）を
        // 一時的に切り、ブラー背景に演出が重なって暗く/チラついて見えるのを防ぐ。閉じたら元へ戻す。
        DroneCameraFilterCtrl.Instance?.SetSuppressed(visible, 0.15f);

        // 設定画面の背後にミニマップが残らないようにする（全画面メニュー未配線のシーンでも効かせる）
        UpdateMinimapUiSuppression();

        InvalidateNavigationTargetCache();
    }

    void RestoreGlobalUiSnapshotsFor(Transform target)
    {
        if (!m_IsGlobalUiHidden || target == null)
            return;

        for (int i = m_GlobalUiSnapshots.Count - 1; i >= 0; i--)
        {
            CanvasGroupSnapshot snapshot = m_GlobalUiSnapshots[i];
            CanvasGroup group = snapshot.Group;
            if (group == null)
            {
                m_GlobalUiSnapshots.RemoveAt(i);
                continue;
            }

            Transform groupTransform = group.transform;
            if (groupTransform != target &&
                !groupTransform.IsChildOf(target) &&
                !target.IsChildOf(groupTransform))
            {
                continue;
            }

            group.alpha = snapshot.Alpha;
            group.interactable = snapshot.Interactable;
            group.blocksRaycasts = snapshot.BlocksRaycasts;
            m_GlobalUiSnapshots.RemoveAt(i);
        }

        m_IsGlobalUiHidden = m_GlobalUiSnapshots.Count > 0;
    }

    /// <summary>
    /// 設定ドロップダウンとスライダーの初期化
    /// </summary>
    async UniTaskVoid InGame_InitializeSettingDropdowns()
    {
        ApplySettingDropdownsInit(true);
    }

    void ApplySettingDropdownsInit(bool isInGame)
    {
        FixedUI.SettingUI inGameSetting = isInGame ? Fixed.SettingSet : null;

        TMP_Dropdown resolution = isInGame ? inGameSetting.Resolution : StartScene.Resolution;
        TMP_Dropdown screenMode = isInGame ? inGameSetting.ScreenMode : StartScene.ScreenMode;
        Slider framerate = isInGame ? inGameSetting.Framerate : StartScene.Framerate;
        TMP_InputField framerateValue = isInGame ? inGameSetting.FramerateValue : StartScene.FramerateValue;
        Toggle vSync = isInGame ? inGameSetting.VSync : StartScene.VSync;
        Toggle backgroundFpsToggle = isInGame ? inGameSetting.BackgroundFpsToggle : StartScene.BackgroundFpsToggle;
        Toggle minimapToggle = isInGame ? inGameSetting.MinimapToggle : StartScene.MinimapToggle;
        Slider renderScale = isInGame ? inGameSetting.RenderScale : StartScene.RenderScale;
        TMP_InputField renderScaleValue = isInGame ? inGameSetting.RenderScaleValue : StartScene.RenderScaleValue;
        TMP_Dropdown shadowQuality = isInGame ? inGameSetting.ShadowQuality : StartScene.ShadowQuality;
        TMP_Dropdown effectQuality = isInGame ? inGameSetting.EffectQuality : StartScene.EffectQuality;
        Slider masterVolume = isInGame ? inGameSetting.MasterVolume : StartScene.MasterVolume;
        TMP_InputField masterVolumeValue = isInGame ? inGameSetting.MasterVolumeValue : StartScene.MasterVolumeValue;
        Slider bgmVolume = isInGame ? inGameSetting.BgmVolume : StartScene.BgmVolume;
        TMP_InputField bgmVolumeValue = isInGame ? inGameSetting.BgmVolumeValue : StartScene.BgmVolumeValue;
        if (bgmVolume == null)
            Debug.LogWarning($"[Settings] BgmVolume スライダーが未アサインです（isInGame={isInGame}）。Inspector の SettingUI/StartSceneUI 設定を確認してください。");
        if (AudioManager.Instance != null && AudioManager.Instance.IsBgmSourceMissing)
            Debug.LogWarning("[Settings] AudioManager.m_BgmSource が未アサインです。BGM音量調整が反映されません。");
        Slider seVolume = isInGame ? inGameSetting.SeVolume : StartScene.SeVolume;
        TMP_InputField seVolumeValue = isInGame ? inGameSetting.SeVolumeValue : StartScene.SeVolumeValue;
        Slider mouseSensitivity = isInGame ? inGameSetting.MouseSensitivity : StartScene.MouseSensitivity;
        TMP_InputField mouseSensitivityValue = isInGame ? inGameSetting.MouseSensitivityValue : StartScene.MouseSensitivityValue;
        Slider gamepadSensitivity = isInGame ? inGameSetting.GamepadSensitivity : StartScene.GamepadSensitivity;
        TMP_InputField gamepadSensitivityValue = isInGame ? inGameSetting.GamepadSensitivityValue : StartScene.GamepadSensitivityValue;
        Slider fov = isInGame ? inGameSetting.Fov : StartScene.Fov;
        TMP_InputField fovValue = isInGame ? inGameSetting.FovValue : StartScene.FovValue;

        if (isInGame)
        {
            EnsureInGameControlSettingTab();
            DisableTabNavigation(inGameSetting.SettingTabButton);
            DisableSelectableNavigation(inGameSetting.CloseButton);
            DisableSelectableNavigation(inGameSetting.ApplyButton);
            DisableSelectableNavigation(inGameSetting.BackStartDisplayButton);
        }
        else
        {
            EnsureKeyBindingController().TakeSnapshot();
            EnsureStartControlSettingTab();
            DisableTabNavigation(StartScene.SettingTabButton);
            DisableSelectableNavigation(StartScene.CloseButton);
            DisableSelectableNavigation(StartScene.ApplyButton);
        }

        if (resolution == null || screenMode == null || framerate == null || framerateValue == null)
        {
            if (isInGame)
                EnsureKeyBindingController().InitializeInGameKeyBindingSettings();
            else
                EnsureKeyBindingController().InitializeStartKeyBindingSettings();
            return;
        }

        if (isInGame)
        {
            EnsureInGameSettingAction(inGameSetting);
            RemoveInGameSettingListeners();
            InGame_InitializeResolutionDropdown();
            InGame_InitializeScreenModeDropdown();
            InGame_InitializeFramerateSlider();
            EnsureKeyBindingController().InitializeInGameKeyBindingSettings();
        }
        else
        {
            RemoveStartSettingListeners();
            InitializeResolutionDropdown();
            InitializeScreenModeDropdown();
            InitializeFramerateSlider();
            EnsureKeyBindingController().InitializeStartKeyBindingSettings();
        }

        InitializeVSyncToggle(vSync);
        InitializeBackgroundFpsToggle(backgroundFpsToggle);
        InitializeMinimapToggle(minimapToggle);
        InitializeRenderScaleSlider(renderScale, renderScaleValue);
        InitializeShadowQualityDropdown(shadowQuality);
        InitializeEffectQualityDropdown(effectQuality);
        InitializeVolumeSliders(
            masterVolume, masterVolumeValue,
            bgmVolume, bgmVolumeValue,
            seVolume, seVolumeValue);
        InitializeSensitivitySlider(mouseSensitivity, mouseSensitivityValue);
        InitializeGamepadSensitivitySlider(gamepadSensitivity, gamepadSensitivityValue);
        InitializeFovSlider(fov, fovValue);

        if (isInGame)
        {
            resolution.onValueChanged.AddListener(delegate { InGame_ResolutionDropdown(); });
            screenMode.onValueChanged.AddListener(delegate { InGame_ScreenModeDropdown(); });
            framerate.onValueChanged.AddListener(InGame_OnFramerateSliderChanged);
            framerateValue.onEndEdit.AddListener(InGame_OnFramerateInputChanged);
        }
        else
        {
            resolution.onValueChanged.AddListener(delegate { ResolutionDropdown(); });
            screenMode.onValueChanged.AddListener(delegate { ScreenModeDropdown(); });
            framerate.onValueChanged.AddListener(OnFramerateSliderChanged);
            framerateValue.onEndEdit.AddListener(OnFramerateInputChanged);
        }

        if (vSync != null)
            vSync.onValueChanged.AddListener(OnVSyncChanged);

        if (backgroundFpsToggle != null)
            backgroundFpsToggle.onValueChanged.AddListener(OnBackgroundFpsToggleChanged);

        if (minimapToggle != null)
            minimapToggle.onValueChanged.AddListener(OnMinimapToggleChanged);

        if (renderScale != null)
            renderScale.onValueChanged.AddListener(v => OnRenderScaleSliderChanged(v, renderScaleValue));
        if (renderScaleValue != null)
            renderScaleValue.onEndEdit.AddListener(s => OnRenderScaleInputChanged(s, renderScale, renderScaleValue));

        if (masterVolume != null)
            masterVolume.onValueChanged.AddListener(v => OnMasterVolumeSliderChanged(v, masterVolumeValue));
        if (masterVolumeValue != null)
            masterVolumeValue.onEndEdit.AddListener(s => OnMasterVolumeInputChanged(s, masterVolume));

        if (bgmVolume != null)
            bgmVolume.onValueChanged.AddListener(v => OnBgmVolumeSliderChanged(v, bgmVolumeValue));
        if (bgmVolumeValue != null)
            bgmVolumeValue.onEndEdit.AddListener(s => OnBgmVolumeInputChanged(s, bgmVolume));

        if (seVolume != null)
            seVolume.onValueChanged.AddListener(v => OnSeVolumeSliderChanged(v, seVolumeValue));
        if (seVolumeValue != null)
            seVolumeValue.onEndEdit.AddListener(s => OnSeVolumeInputChanged(s, seVolume));

        if (mouseSensitivity != null)
            mouseSensitivity.onValueChanged.AddListener(v => OnSensitivitySliderChanged(v, mouseSensitivityValue));
        if (mouseSensitivityValue != null)
            mouseSensitivityValue.onEndEdit.AddListener(s => OnSensitivityInputChanged(s, mouseSensitivity));
        if (gamepadSensitivity != null)
            gamepadSensitivity.onValueChanged.AddListener(v => OnGamepadSensitivitySliderChanged(v, gamepadSensitivityValue));
        if (gamepadSensitivityValue != null)
            gamepadSensitivityValue.onEndEdit.AddListener(s => OnGamepadSensitivityInputChanged(s, gamepadSensitivity, gamepadSensitivityValue));

        if (fov != null)
            fov.onValueChanged.AddListener(v => OnFovSliderChanged(v, fovValue));
        if (fovValue != null)
            fovValue.onEndEdit.AddListener(s => OnFovInputChanged(s, fov));

        SnapshotCurrentSettings();
    }

    void EnsureInGameSettingAction(FixedUI.SettingUI setting)
    {
        if (setting == null) return;
        if (setting.ShowSettingAction != null)
        {
            if (setting.ShowSettingAction.bindings.Count > 0) return;

            // シーンに残る旧InputActionは割り当てが空。設定項目の登録前に作り直す。
            if (m_SettingDialoguePerformedHandler != null)
                setting.ShowSettingAction.performed -= m_SettingDialoguePerformedHandler;
            setting.ShowSettingAction.Disable();
            setting.ShowSettingAction.Dispose();
        }

        m_SettingDialoguePerformedHandler ??= context => SettingDialogue(context).Forget();
        setting.ShowSettingAction = new InputAction("System Menu", InputActionType.Button);
        setting.ShowSettingAction.AddBinding("<Keyboard>/escape");
        setting.ShowSettingAction.AddBinding("<Gamepad>/buttonEast");
        setting.ShowSettingAction.AddBinding("<Gamepad>/start");
        setting.ShowSettingAction.AddBinding("<Joystick>/button2");
        setting.ShowSettingAction.AddBinding("*/{Cancel}");
        setting.ShowSettingAction.AddBinding("*/{Back}");
        setting.ShowSettingAction.performed += m_SettingDialoguePerformedHandler;
        m_KeyBindingCtrl?.InvalidateTargetCache();
    }

    void DisposeInGameSettingAction()
    {
        var action = Fixed?.SettingSet?.ShowSettingAction;
        if (action == null) return;
        if (m_SettingDialoguePerformedHandler != null)
            action.performed -= m_SettingDialoguePerformedHandler;
        action.Disable();
        action.Dispose();
        Fixed.SettingSet.ShowSettingAction = null;
        m_KeyBindingCtrl?.InvalidateTargetCache();
    }

    /// <summary>
    /// 解像度ドロップダウンの初期化
    /// </summary>
    void InGame_InitializeResolutionDropdown()
    {
        var setting = Fixed.SettingSet;
        Resolution[] allResolutions = Screen.resolutions;
        System.Collections.Generic.List<Resolution> resolutions16x9 = new System.Collections.Generic.List<Resolution>();
        System.Collections.Generic.HashSet<string> addedResolutions = new System.Collections.Generic.HashSet<string>();

        // 16:9の解像度をフィルタリング（重複を除外）
        foreach (Resolution res in allResolutions)
        {
            float aspect = (float)res.width / (float)res.height;
            if (Mathf.Abs(aspect - 16f / 9f) < 0.01f)
            {
                string resKey = $"{res.width}x{res.height}";
                if (!addedResolutions.Contains(resKey))
                {
                    resolutions16x9.Add(res);
                    addedResolutions.Add(resKey);
                }
            }
        }

        m_SupportedResolutions = resolutions16x9.ToArray();

        // ドロップダウンのオプションを作成
        setting.Resolution.ClearOptions();
        System.Collections.Generic.List<string> options = new System.Collections.Generic.List<string>();
        int currentResolutionIndex = 0;

        for (int i = 0; i < m_SupportedResolutions.Length; i++)
        {
            options.Add($"{m_SupportedResolutions[i].width} x {m_SupportedResolutions[i].height}");

            // 現在の解像度を検索
            if (m_SupportedResolutions[i].width == Screen.width &&
                m_SupportedResolutions[i].height == Screen.height)
            {
                currentResolutionIndex = i;
            }
        }

        setting.Resolution.AddOptions(options);
        setting.Resolution.value = currentResolutionIndex;
        setting.Resolution.RefreshShownValue();

        m_PreviousResolutionIndex = currentResolutionIndex;
    }

    /// <summary>
    /// スクリーンモードドロップダウンの初期化
    /// </summary>
    void InGame_InitializeScreenModeDropdown()
    {
        var setting = Fixed.SettingSet;
        setting.ScreenMode.ClearOptions();
        var options = GetScreenModeOptions(m_CurrentLanguage);
        setting.ScreenMode.AddOptions(options);

        // 現在のスクリーンモードを取得
        int currentModeIndex = 0;
        switch (Screen.fullScreenMode)
        {
            case FullScreenMode.ExclusiveFullScreen:
                currentModeIndex = 0;
                break;
            case FullScreenMode.FullScreenWindow:
                currentModeIndex = 1;
                break;
            case FullScreenMode.Windowed:
                currentModeIndex = 2;
                break;
        }

        setting.ScreenMode.value = currentModeIndex;
        setting.ScreenMode.RefreshShownValue();

        m_PreviousScreenMode = Screen.fullScreenMode;
    }

    /// <summary>
    /// フレームレートスライダーの初期化
    /// </summary>
    void InGame_InitializeFramerateSlider()
    {
        var setting = Fixed.SettingSet;

        // ゲームパッドの上下ナビゲーションがスライダーではなく隣の数値入力欄に
        // フォーカスしてしまい調整できなくなる不具合を防ぐため、ナビゲーション対象から除外する
        DisableSelectableNavigation(setting.FramerateValue);

        setting.Framerate.minValue = MIN_FRAMERATE;
        setting.Framerate.maxValue = MAX_FRAMERATE;
        setting.Framerate.wholeNumbers = true;

        // 現在のフレームレートを取得（-1の場合は300をデフォルトとする）
        int currentFramerate = Application.targetFrameRate > 0 ? Application.targetFrameRate : 300;
        currentFramerate = Mathf.Clamp(currentFramerate, MIN_FRAMERATE, MAX_FRAMERATE);

        setting.Framerate.value = currentFramerate;
        setting.FramerateValue.text = currentFramerate.ToString();

        m_PreviousFramerate = currentFramerate;
    }

    /// <summary>
    /// 解像度ドロップダウンが変更されたときの処理
    /// </summary>
    public void InGame_ResolutionDropdown()
    {
        // ドロップダウンの値が変更されただけでは適用しない（Applyボタンで適用）
    }

    /// <summary>
    /// スクリーンモードドロップダウンが変更されたときの処理
    /// </summary>
    public void InGame_ScreenModeDropdown()
    {
        // ドロップダウンの値が変更されただけでは適用しない（Applyボタンで適用）
    }

    /// <summary>
    /// フレームレートスライダーが変更されたときの処理
    /// </summary>
    void InGame_OnFramerateSliderChanged(float value)
    {
        int framerate = Mathf.RoundToInt(value);
        framerate = Mathf.Clamp(framerate, MIN_FRAMERATE, MAX_FRAMERATE);
        Fixed.SettingSet.FramerateValue.text = framerate.ToString();
        AudioManager.Instance?.PlayGaugeAdjustSE();
    }

    /// <summary>
    /// フレームレート入力フィールドが変更されたときの処理
    /// </summary>
    void InGame_OnFramerateInputChanged(string input)
    {
        var setting = Fixed.SettingSet;
        if (int.TryParse(input, out int framerate))
        {
            framerate = Mathf.Clamp(framerate, MIN_FRAMERATE, MAX_FRAMERATE);
            setting.Framerate.value = framerate;
            setting.FramerateValue.text = framerate.ToString();
        }
        else
        {
            // 無効な入力の場合、スライダーの値に戻す
            int currentFramerate = Mathf.RoundToInt(StartScene.Framerate.value);
            setting.FramerateValue.text = currentFramerate.ToString();
        }
    }

    /// <summary>
    /// 設定を適用
    /// </summary>
    public void InGame_ApplySettings()
    {
        var setting = Fixed.SettingSet;
        if (setting.IsAnimation) return;
        if (setting.Resolution == null || setting.ScreenMode == null || setting.Framerate == null)
            return;

        try
        {
            ApplyDisplayAndSaveSettings(
                setting.Resolution, setting.ScreenMode, setting.Framerate, setting.VSync,
                setting.BackgroundFpsToggle, setting.RenderScale, setting.ShadowQuality, setting.EffectQuality,
                setting.MinimapToggle);
        }
        catch (System.Exception e)
        {
            Debug.LogError($"設定の適用に失敗しました: {e.Message}");
            RevertDisplaySettingsAfterApplyFailure();
        }

        SetInGameSettingMenuVisible(false);
        RestoreGameplayCameraControlAfterModalUiClosed();

        // 階層型動線：メニューから開いた設定を適用で閉じたらホームへ戻す
        ShowGameMenuHomeAfterPageClosed();
    }

    public void OnClickResetKeyBindings()
    {
        m_KeyBindingCtrl?.ResetToDefault();
        m_KeyBindingCtrl?.WriteToSettings();
        AudioManager.Instance?.PlayGaugeAdjustSE();
    }

    /// <summary>
    /// メインメニューに戻る
    /// </summary>
    public void InGame_ReturnToTitle()
    {
        InGame_ReturnToTitleAsync().Forget();
    }

    async UniTaskVoid InGame_ReturnToTitleAsync()
    {
        if (IsMultiplayerConnectionTransitionBusy) return;

        // カジノ卓のプレイ中は惑星の停止・カメラ奪取が競合するため戻さない
        // （メニュー自体がプレイ中は開けない想定だが、保険としてガードする）
        if (m_IsCasinoPlaying)
        {
            Debug.LogWarning("[InGame_ReturnToTitle] カジノゲームのプレイ中はタイトルへ戻れません。");
            return;
        }

        // 惑星間移動・多重押下と競合させない（復帰完了まで移動ボタンと降下も抑止される）
        if (m_IsMovingToPlanet) return;

        // ⚠️ マルチプレイ中はタイトルへ戻る前にセッションを畳むこと。
        //    畳まずに戻ると、ホストはロビーを開いたまま・ゲストはホスト惑星に居たままになり、
        //    タイトルへ戻ったのは本人の画面だけという状態が残る。
        if (SpaceCasino.Network.MultiplayerSession.IsGuest)
        {
            // ゲストの惑星にはホストの地形と配置物が展開されているため、上昇演出では自分の世界へ戻せない。
            // シーン再ロードで自分のセーブから作り直す（セッションHUDの退出ボタンと同じ経路）。
            LeaveSessionAsGuestAndReturnToTitle().Forget();
            return;
        }

        if (SpaceCasino.Network.MultiplayerSession.IsHost)
        {
            // ホストが戻ると参加者全員が切断されるため確認を挟む。
            // 承諾されたら ConfirmHostSessionCloseAndReturnToTitle が続きを進める。
            RequestHostSessionCloseConfirm();
            return;
        }

        await ReturnToTitleCoreAsync();
    }

    /// <summary>
    /// タイトルへ戻る本体（保存 → 上昇演出 → タイトルUI）。
    /// マルチプレイのセッション終了はこれを呼ぶ前に済ませておくこと。
    /// </summary>
    /// <param name="alreadySaved">
    /// 呼び出し側が既に <see cref="TrySaveBeforeTransitionAsync"/> を通している場合は true。
    /// （ホストのセッション終了は「保存 → セッションを閉じる → ここ」の順で進むため）
    /// </param>
    /// <param name="alreadyBlockedInput">
    /// 呼び出し側が既に <c>m_IsMovingToPlanet</c> と入力ブロックを取っている場合は true。
    /// 解除（末尾の finally）はこちらが受け持つ。
    /// </param>
    async UniTask ReturnToTitleCoreAsync(bool alreadySaved = false, bool alreadyBlockedInput = false)
    {
        ForceExitVisitHouse();
        CloseRabbitModal();
        // 勧誘の確定前に惑星を停止しない。演出完了か破棄を待ってから保存する。
        await UniTask.WaitUntil(() => !SpaceCasino.RabbitHomeworld.RabbitHomeworldController.AnyRecruiting,
            cancellationToken: this.GetCancellationTokenOnDestroy());
        if (!alreadyBlockedInput)
        {
            // 惑星間移動・多重押下と競合させない（復帰完了まで移動ボタンと降下も抑止される）
            if (m_IsMovingToPlanet) return;
            m_IsMovingToPlanet = true;

            // 復帰の最初から最後まで、メニュー開閉を含むプレイヤー操作を全面的に止める
            BeginCinematicInputBlock();
        }

        try
        {
            // 家の屋内にいるなら、まず屋外へ戻す。
            // ⚠️ 惑星間移動（OnClickMovementDialogueButton）と違ってここは「拒否」してはいけない。
            //    タイトルへ戻れなくなるより、黙って屋外へ引き戻すほうがまし。
            //    引き戻さずに進めると、屋内フラグが立ったまま上昇演出に入り、以後どの惑星でも
            //    カメラのズーム範囲が屋内サイズ（惑星半径＋5〜13m）に固定される。
            // ⚠️ サムネイル撮影（CaptureSlotThumbnailAsync）より前に行うこと。あとに回すと
            //    スロット一覧に部屋の中の絵が並ぶ。
            HouseInteriorCtrl.Current?.ForceExitOutdoor();

            // ⚠️ 進行の確定は「何も壊す前」に済ませること。保存に失敗して中断したとき、
            //    UI・入力・静的フラグを畳んだあとだと元に戻せない
            //    （入力アクションはタイトルでもキー設定に使うため、ここでは破棄せず無効化する）。
            // （入力ブロックの解除と m_IsMovingToPlanet の復帰は末尾の finally が行う）
#if SPACECASINO_DEBUG
            // 表示指定中に通常建築で到達した分も、遷移前の保存へ含める。
            if (SpaceCasino.PlanetEnvironment.HomePlanet.HomePlanetTerrainApplier.ResetGrowthDebugOverrides(true))
                alreadySaved = false;
#endif
            if (!alreadySaved && !await TrySaveBeforeTransitionAsync()) return;

            // スロット選択画面に出すサムネイルをここで撮る。
            // ⚠️ 上昇演出（AscendToTitleAsync）より前で撮ること。上昇を始めてしまうと
            //    惑星が遠ざかり、一覧に「点にしか見えない惑星」が並ぶ。
            //    撮影中の HUD 非表示は SaveThumbnailCapture 側が行う。
            await CaptureSlotThumbnailAsync();

            // タイトルへ戻るのでプレイ時間の計測区間を閉じる
            SaveManager.Instance?.SetPlaySessionActive(false);

            // お絵描き中にメニューからタイトルへ戻ると ExitPaintMode を通らず、
            // カメラ操作の凍結・パレットの残留・レティクルの非表示が残ったまま復帰してしまう。
            // シーンを再ロードしない運用のため自然には解消しないので、ここで明示的に閉じる。
            // カメラとカーソルの復元はタイトル遷移側が管理するため、直後の HideGameMenu と同じく
            // 復元は行わせない（復元させると上昇演出の間だけカーソルがロック・非表示になる）。
            PaintableCanvas.ExitActivePaintMode(false);

            // 家のミニゲームも同じ理由で明示的に畳む（開いたままだと全画面 UI と
            // カメラ操作の凍結がタイトル画面に残る）。カメラとカーソルの復元は
            // 遷移側が管理するので、ここでは行わせない。
            SpaceCasino.House.HouseMiniGameHost.CloseActive(false);

            // タイトルへ戻るため、通知抑制を再び有効にする
            IsTitleScreenActive = true;

            // ⚠️ 先にゲーム内の黒帯を畳むこと。畳まないと、上昇演出とタイトル画面の上に
            //    ゲーム内レイアウト（画面下端）の黒帯が最長9秒残る。
            //    「降り立つ」「ゲスト参加」には同じ後始末があるのに、この経路だけ抜けていた。
            HideStoryBubbleForTitleEnter();

            // 物語の吹き出し（タイトルへ戻った）。訪問ごとに1本出す2つ目の経路。
            SpaceCasino.Story.StoryDirector.Notify(SpaceCasino.Story.StoryTriggerId.TitleShown);

            ApplyBuildObjectViewProfile();

            // タイトルへ戻るため全画面メニューごと即時クローズする
            // （カメラ復元はタイトル遷移側が管理するため restoreCameraControl=false）
            HideGameMenu(true, false);

            // 設定メニューを即座に非表示・入力無効化
            SetInGameSettingMenuVisible(false);
            SetInGameSettingActionEnabled(false);

            // HomeSceneParentを即座に非表示
            m_HomeSceneParentCanvasGroup.gameObject.SetActive(false);

            onOverviewMode = true;

            // タイトルBGMへ切り替える（PlayBgm内蔵のクロスフェードが上昇演出と重なる）
            AudioManager.Instance?.PlayBgm(m_TitleScreenBgmType);

            // カジノ惑星に居るならホーム惑星へ戻す。
            // ⚠️ この分岐が無いと、SetActive(false) されたホーム惑星をタイトルで周回することになり、
            //    滞在フラグ・HUD退避・カメラのターゲットもカジノ惑星のまま残る。
            if (!IsAtHomePlanet)
            {
                await ReturnToHomePlanetForTitleAsync();
            }

            // 周回軌道まで上昇する（降下演出の対。終点は周回円の上にぴたりと乗る）
            await AscendToTitleAsync();

            // 次回の「降り立つ」が着地完了を待てるようにフラグを戻す。
            // ⚠️ 戻さないと WaitForTitleLandingTouchdownAsync が即座に抜け、着地前にHUDが出る。
            m_HasTitleLandingTouchdown = false;

            // 降り立ち時に DisableTitleUiRendering で無効化した TitleCanvas と
            // Title UI Camera を再有効化する（シーン再ロードを伴わない復帰導線のため必須）
            EnableTitleUiRendering();

            // 前回ホバー時の拡大・テキスト背景がフェード中に残らないよう、表示前にボタン状態を初期化する
            ResetStartButtonVisualStates();

            // フェードイン準備: 表示前にアルファを0へ落としてから親CanvasGroupを再アクティブ化する
            StartScene.StartSceneParentCanvasGroup.alpha = 0f;
            StartScene.TitleLogo.alpha = 0f;
            StartScene.StartSceneParentCanvasGroup.gameObject.SetActive(true);

            // タイトルロゴとスタートUIをフェードインさせる（起動時 InstanceStartButton と同じ0.5秒尺）
            Tween titleParentFadeTw = DOTween.To(
                () => StartScene.StartSceneParentCanvasGroup.alpha,
                x => StartScene.StartSceneParentCanvasGroup.alpha = x,
                1.0f, 0.5f);
            Tween titleLogoFadeTw = DOTween.To(
                () => StartScene.TitleLogo.alpha,
                x => StartScene.TitleLogo.alpha = x,
                1.0f, 0.5f);

            try
            {
                await UniTask.WhenAll(
                    titleParentFadeTw.ToUniTask(),
                    titleLogoFadeTw.ToUniTask()
                );
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[InGame_ReturnToTitle] タイトルUIフェードイン中断: {e.Message}");
                StartScene.StartSceneParentCanvasGroup.alpha = 1f;
                StartScene.TitleLogo.alpha = 1f;
            }

            // 周回再開
            m_Home_CameraMoveCtrl.RestartOrbit();

            // タイトルダイアログを表示（IsAnimationをfalseに戻す）
            ShowStartDialogueDirect().Forget();
        }
        finally
        {
            EndCinematicInputBlock();
            m_IsMovingToPlanet = false;
            RefreshMockBHudPresentation();
        }
    }

    /// <summary>
    /// インゲーム設定をリバートして閉じる
    /// </summary>
    public void InGame_CloseSettings()
    {
        // 音量（Master/BGM/SE）は即時反映・即時保存に変更したため、キャンセルでもリバートしない

        // マウス感度をリバート
        if (CameraManager.Instance != null)
        {
            CameraManager.Instance.MouseSensitivity = m_PreviousMouseSensitivity;
            CameraManager.Instance.GamepadLookSensitivity = m_PreviousGamepadSensitivity;
            if (CameraManager.Instance.FOVFitter != null)
                CameraManager.Instance.FOVFitter.fieldOfViewDegree = m_PreviousFov;
            CameraManager.Instance.NotifyChanged();
        }

        // VSyncはApply時のみ適用されるようになったため、リバート不要
        EnsureKeyBindingController().RestoreSnapshot();
        SetInGameSettingMenuVisible(false);
        RestoreGameplayCameraControlAfterModalUiClosed();

        // 階層型動線：メニューから開いた設定を閉じるボタンで閉じたらホームへ戻す
        ShowGameMenuHomeAfterPageClosed();
    }

    /// <summary>
    /// 設定画面を開いた時点の値を記録する（Close時リバート用）
    /// </summary>
    void SnapshotCurrentSettings()
    {
        // 音量（Master/BGM/SE）は即時反映・即時保存に変更したため、スナップショット対象外
        // （キャンセルでもリバートしない）。

        if (CameraManager.Instance != null)
        {
            m_PreviousMouseSensitivity = CameraManager.Instance.MouseSensitivity;
            m_PreviousGamepadSensitivity = CameraManager.Instance.GamepadLookSensitivity;
            m_PreviousFov = CameraManager.Instance.FOVFitter != null
                ? Mathf.RoundToInt(CameraManager.Instance.FOVFitter.fieldOfViewDegree)
                : 90;
        }

        EnsureKeyBindingController().TakeSnapshot();
    }

    /// <summary>
    /// VSyncトグルの初期化
    /// </summary>
    void InitializeVSyncToggle(Toggle toggle)
    {
        if (toggle == null) return;
        toggle.isOn = QualitySettings.vSyncCount > 0;
    }

    /// <summary>
    /// バックグラウンドFPS低減トグルの初期化
    /// </summary>
    void InitializeBackgroundFpsToggle(Toggle toggle)
    {
        if (toggle == null) return;
        bool value = SaveManager.Instance?.GetSettings()?.BackgroundFpsReduction ?? false;
        toggle.isOn = value;
    }

    /// <summary>
    /// バックグラウンドFPS低減トグルが変更されたとき（即時反映はしない。Applyボタンで保存）
    /// </summary>
    void OnBackgroundFpsToggleChanged(bool isOn)
    {
        AudioManager.Instance.PlaySE(SeType.SettingToggle);
        // 値はApplySettings時にGetSettings()経由で保存する
    }

    /// <summary>
    /// ミニマップ表示トグルの初期化
    /// </summary>
    void InitializeMinimapToggle(Toggle toggle)
    {
        if (toggle == null) return;
        toggle.isOn = SaveManager.Instance?.GetSettings()?.MinimapVisible ?? true;
    }

    /// <summary>
    /// ミニマップ表示トグルが変更されたとき（即時反映はしない。Applyボタンで保存）
    /// </summary>
    void OnMinimapToggleChanged(bool isOn)
    {
        AudioManager.Instance.PlaySE(SeType.SettingToggle);
        // 値はApplySettings時にGetSettings()経由で保存する
    }

    /// <summary>
    /// ウィンドウフォーカスが変化したとき、BackgroundFpsReductionが有効なら1FPSに制限する
    /// </summary>
    void OnApplicationFocus(bool hasFocus)
    {
        var settings = SaveManager.Instance?.GetSettings();
        if (settings == null || !settings.BackgroundFpsReduction) return;

        if (hasFocus)
            Application.targetFrameRate = settings.TargetFrameRate > 0 ? settings.TargetFrameRate : 300;
        else
            Application.targetFrameRate = 1;
    }

    /// <summary>
    /// 音量スライダー・InputFieldの初期化
    /// </summary>
    void InitializeVolumeSliders(
        Slider masterSlider, TMP_InputField masterInput,
        Slider bgmSlider, TMP_InputField bgmInput,
        Slider seSlider, TMP_InputField seInput)
    {
        // ゲームパッドの上下ナビゲーションがスライダーではなく隣の数値入力欄に
        // フォーカスしてしまい調整できなくなる不具合を防ぐため、ナビゲーション対象から除外する
        DisableSelectableNavigation(masterInput);
        DisableSelectableNavigation(bgmInput);
        DisableSelectableNavigation(seInput);

        float master = AudioManager.Instance != null ? AudioManager.Instance.MasterVolume : 1f;
        float bgm = AudioManager.Instance != null ? AudioManager.Instance.BgmVolume : 1f;
        float se = AudioManager.Instance != null ? AudioManager.Instance.SeVolume : 1f;

        if (masterSlider != null) { masterSlider.minValue = 0f; masterSlider.maxValue = 1f; masterSlider.value = master; }
        if (masterInput != null) masterInput.text = Mathf.RoundToInt(master * 100).ToString();
        if (bgmSlider != null) { bgmSlider.minValue = 0f; bgmSlider.maxValue = 1f; bgmSlider.value = bgm; }
        if (bgmInput != null) bgmInput.text = Mathf.RoundToInt(bgm * 100).ToString();
        if (seSlider != null) { seSlider.minValue = 0f; seSlider.maxValue = 1f; seSlider.value = se; }
        if (seInput != null) seInput.text = Mathf.RoundToInt(se * 100).ToString();
    }

    /// <summary>
    /// マウス感度スライダー・InputFieldの初期化
    /// </summary>
    void InitializeSensitivitySlider(Slider slider, TMP_InputField input)
    {
        // ゲームパッドの上下ナビゲーションがスライダーではなく隣の数値入力欄に
        // フォーカスしてしまい調整できなくなる不具合を防ぐため、ナビゲーション対象から除外する
        DisableSelectableNavigation(input);

        float value = CameraManager.Instance != null ? CameraManager.Instance.MouseSensitivity : 1f;
        value = Mathf.Clamp(value, MIN_SENSITIVITY, MAX_SENSITIVITY);
        if (slider != null)
        {
            slider.minValue = MIN_SENSITIVITY;
            slider.maxValue = MAX_SENSITIVITY;
            slider.value = value;
        }
        if (input != null) input.text = value.ToString("F2");
    }

    void InitializeGamepadSensitivitySlider(Slider slider, TMP_InputField input)
    {
        // ゲームパッドの上下ナビゲーションがスライダーではなく隣の数値入力欄に
        // フォーカスしてしまい調整できなくなる不具合を防ぐため、ナビゲーション対象から除外する
        DisableSelectableNavigation(input);

        float value = CameraManager.Instance != null ? CameraManager.Instance.GamepadLookSensitivity : 1f;
        value = Mathf.Clamp(value, MIN_SENSITIVITY, MAX_SENSITIVITY);
        if (slider != null)
        {
            slider.minValue = MIN_SENSITIVITY;
            slider.maxValue = MAX_SENSITIVITY;
            slider.value = value;
        }
        if (input != null) input.text = value.ToString("F2");
    }

    /// <summary>
    /// FOVスライダー・InputFieldの初期化
    /// </summary>
    void InitializeFovSlider(Slider slider, TMP_InputField input)
    {
        // ゲームパッドの上下ナビゲーションがスライダーではなく隣の数値入力欄に
        // フォーカスしてしまい調整できなくなる不具合を防ぐため、ナビゲーション対象から除外する
        DisableSelectableNavigation(input);

        int value = CameraManager.Instance?.FOVFitter != null
            ? Mathf.RoundToInt(CameraManager.Instance.FOVFitter.fieldOfViewDegree)
            : 90;
        value = Mathf.Clamp(value, MIN_FOV, MAX_FOV);
        if (slider != null)
        {
            slider.minValue = MIN_FOV;
            slider.maxValue = MAX_FOV;
            slider.wholeNumbers = true;
            slider.value = value;
        }
        if (input != null) input.text = value.ToString();
    }

    void OnVSyncChanged(bool isOn)
    {
        AudioManager.Instance.PlaySE(SeType.SettingToggle);
        // 解像度・スクリーンモード・フレームレートと同様、Applyボタンでのみ適用する
        // （即時適用するとキャンセル時のリバートと組み合わさって設定が無言で巻き戻るため）
    }

    // 音量即時保存のデバウンス用。スライダーは1ドラッグで多数の onValueChanged を発火するため、
    // 最後の変更から一定時間後に1回だけ config へ書き込む（ディスク書き込みの多重発行を防ぐ）。
    const float VOLUME_SAVE_DEBOUNCE_SECONDS = 0.35f;
    CancellationTokenSource m_VolumeSaveDebounceCts;

    /// <summary>
    /// 音量変更を即時反映済みの状態で、デバウンスして config へ保存要求する（Apply非依存）。
    /// </summary>
    void RequestImmediateVolumeSave()
    {
        m_VolumeSaveDebounceCts?.Cancel();
        m_VolumeSaveDebounceCts?.Dispose();
        m_VolumeSaveDebounceCts = new CancellationTokenSource();
        DebouncedVolumeSaveAsync(m_VolumeSaveDebounceCts.Token).Forget();
    }

    async UniTaskVoid DebouncedVolumeSaveAsync(CancellationToken token)
    {
        try
        {
            await UniTask.Delay(
                TimeSpan.FromSeconds(VOLUME_SAVE_DEBOUNCE_SECONDS),
                ignoreTimeScale: true,
                cancellationToken: token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        // 音量のみを収集して直列保存（マウス感度・FOV等の未Applyライブ値は巻き込まない）
        SaveManager.Instance?.SaveVolumeConfigAsync().Forget();
    }

    void OnMasterVolumeSliderChanged(float value, TMP_InputField input)
    {
        AudioManager.Instance?.SetMasterVolume(value);
        AudioManager.Instance?.PlayGaugeAdjustSE();
        if (input != null) input.text = Mathf.RoundToInt(value * 100).ToString();
        RequestImmediateVolumeSave();
    }

    void OnMasterVolumeInputChanged(string text, Slider slider)
    {
        if (int.TryParse(text, out int intVal))
        {
            float value = Mathf.Clamp01(intVal / 100f);
            AudioManager.Instance?.SetMasterVolume(value);
            if (slider != null) slider.value = value;
            RequestImmediateVolumeSave();
        }
        else if (slider != null)
        {
            if (AudioManager.Instance != null)
            {
                var field = slider.gameObject.GetComponentInParent<TMP_InputField>();
                if (field != null) field.text = Mathf.RoundToInt(AudioManager.Instance.MasterVolume * 100).ToString();
            }
        }
    }

    void OnBgmVolumeSliderChanged(float value, TMP_InputField input)
    {
        AudioManager.Instance?.SetBgmVolume(value);
        AudioManager.Instance?.PlayGaugeAdjustSE();
        if (input != null) input.text = Mathf.RoundToInt(value * 100).ToString();
        RequestImmediateVolumeSave();
    }

    void OnBgmVolumeInputChanged(string text, Slider slider)
    {
        if (int.TryParse(text, out int intVal))
        {
            float value = Mathf.Clamp01(intVal / 100f);
            AudioManager.Instance?.SetBgmVolume(value);
            if (slider != null) slider.value = value;
            RequestImmediateVolumeSave();
        }
        else if (slider != null)
        {
            if (AudioManager.Instance != null)
            {
                var field = slider.gameObject.GetComponentInParent<TMP_InputField>();
                if (field != null) field.text = Mathf.RoundToInt(AudioManager.Instance.BgmVolume * 100).ToString();
            }
        }
    }

    void OnSeVolumeSliderChanged(float value, TMP_InputField input)
    {
        AudioManager.Instance?.SetSeVolume(value);
        AudioManager.Instance?.PlayGaugeAdjustSE();
        if (input != null) input.text = Mathf.RoundToInt(value * 100).ToString();
        RequestImmediateVolumeSave();
    }

    void OnSeVolumeInputChanged(string text, Slider slider)
    {
        if (int.TryParse(text, out int intVal))
        {
            float value = Mathf.Clamp01(intVal / 100f);
            AudioManager.Instance?.SetSeVolume(value);
            if (slider != null) slider.value = value;
            RequestImmediateVolumeSave();
        }
        else if (slider != null)
        {
            if (AudioManager.Instance != null)
            {
                var field = slider.gameObject.GetComponentInParent<TMP_InputField>();
                if (field != null) field.text = Mathf.RoundToInt(AudioManager.Instance.SeVolume * 100).ToString();
            }
        }
    }

    void OnSensitivitySliderChanged(float value, TMP_InputField input)
    {
        value = Mathf.Clamp(value, MIN_SENSITIVITY, MAX_SENSITIVITY);
        if (CameraManager.Instance != null)
        {
            CameraManager.Instance.MouseSensitivity = value;
            CameraManager.Instance.NotifyChanged();
        }
        AudioManager.Instance?.PlayGaugeAdjustSE();
        if (input != null) input.text = value.ToString("F2");
    }

    void OnSensitivityInputChanged(string text, Slider slider)
    {
        if (float.TryParse(text, out float value))
        {
            value = Mathf.Clamp(value, MIN_SENSITIVITY, MAX_SENSITIVITY);
            if (CameraManager.Instance != null)
            {
                CameraManager.Instance.MouseSensitivity = value;
                CameraManager.Instance.NotifyChanged();
            }
            if (slider != null) slider.value = value;
            if (slider != null) slider.gameObject.GetComponentInParent<TMP_InputField>()?.SetTextWithoutNotify(value.ToString("F2"));
        }
        else if (slider != null)
        {
            float current = CameraManager.Instance != null ? CameraManager.Instance.MouseSensitivity : slider.value;
            slider.gameObject.GetComponentInParent<TMP_InputField>()?.SetTextWithoutNotify(current.ToString("F2"));
        }
    }

    void OnGamepadSensitivitySliderChanged(float value, TMP_InputField input)
    {
        value = Mathf.Clamp(value, MIN_SENSITIVITY, MAX_SENSITIVITY);
        if (CameraManager.Instance != null)
        {
            CameraManager.Instance.GamepadLookSensitivity = value;
            CameraManager.Instance.NotifyChanged();
        }
        AudioManager.Instance?.PlayGaugeAdjustSE();
        if (input != null) input.text = value.ToString("F2");
    }

    void OnGamepadSensitivityInputChanged(string text, Slider slider, TMP_InputField input)
    {
        if (float.TryParse(text, out float value))
        {
            value = Mathf.Clamp(value, MIN_SENSITIVITY, MAX_SENSITIVITY);
            if (CameraManager.Instance != null)
            {
                CameraManager.Instance.GamepadLookSensitivity = value;
                CameraManager.Instance.NotifyChanged();
            }
            if (slider != null) slider.value = value;
            if (input != null) input.SetTextWithoutNotify(value.ToString("F2"));
        }
        else
        {
            float current = CameraManager.Instance != null ? CameraManager.Instance.GamepadLookSensitivity : slider != null ? slider.value : 1f;
            if (input != null) input.SetTextWithoutNotify(current.ToString("F2"));
        }
    }

    void OnFovSliderChanged(float value, TMP_InputField input)
    {
        int fov = Mathf.Clamp(Mathf.RoundToInt(value), MIN_FOV, MAX_FOV);
        if (CameraManager.Instance?.FOVFitter != null)
            CameraManager.Instance.FOVFitter.fieldOfViewDegree = fov;
        AudioManager.Instance?.PlayGaugeAdjustSE();
        if (input != null) input.text = fov.ToString();
    }

    void OnFovInputChanged(string text, Slider slider)
    {
        if (int.TryParse(text, out int fov))
        {
            fov = Mathf.Clamp(fov, MIN_FOV, MAX_FOV);
            if (CameraManager.Instance?.FOVFitter != null)
                CameraManager.Instance.FOVFitter.fieldOfViewDegree = fov;
            if (slider != null) slider.value = fov;
        }
        else if (slider != null)
        {
            int current = CameraManager.Instance?.FOVFitter != null
                ? Mathf.RoundToInt(CameraManager.Instance.FOVFitter.fieldOfViewDegree)
                : Mathf.RoundToInt(slider.value);
            slider.gameObject.GetComponentInParent<TMP_InputField>()?.SetTextWithoutNotify(current.ToString());
        }
    }

    static readonly string[] k_LanguageNames = { "日本語", "English", "中文", "Русский", "한국어" };

    /// <summary>
    /// OS のシステム言語を LocalizationLanguage にマッピングする（未対応言語は EN）
    /// </summary>
    static LocalizationLanguage GetSystemDefaultLanguage()
    {
        switch (Application.systemLanguage)
        {
            case SystemLanguage.Japanese:
                return LocalizationLanguage.JP;
            case SystemLanguage.Chinese:
            case SystemLanguage.ChineseSimplified:
            case SystemLanguage.ChineseTraditional:
                return LocalizationLanguage.CN;
            case SystemLanguage.Russian:
                return LocalizationLanguage.RU;
            case SystemLanguage.Korean:
                return LocalizationLanguage.KO;
            default:
                return LocalizationLanguage.EN;
        }
    }

    /// <summary>
    /// 言語選択ScrollRectのボタンを生成する
    /// </summary>
    void InitializeLanguageScrollRect()
    {
        if (StartScene.LanguageScrollRect == null || StartScene.LanguageButtonPrefab == null) return;

        RectTransform content = StartScene.LanguageScrollRect.content;
        if (content == null) return;

        // 既存の子を削除
        foreach (Transform child in content)
            Destroy(child.gameObject);

        int langCount = System.Enum.GetValues(typeof(LocalizationLanguage)).Length;
        for (int i = 0; i < langCount; i++)
        {
            int index = i;
            RectTransform btn = Instantiate(StartScene.LanguageButtonPrefab, content);
            // Image.material はマテリアル未設定でも既定UIマテリアルを返すため null 判定では弾けない。
            // グロー用プロパティを持つ旧デザインのときだけ複製する。
            if (btn.TryGetComponent<Image>(out Image buttonImage) &&
                buttonImage.material != null &&
                buttonImage.material.HasProperty("_BaseColor"))
            {
                Material mat = Instantiate(buttonImage.material);
                Color baseColor = mat.GetColor("_BaseColor");
                baseColor.a = 0f;
                mat.SetColor("_BaseColor", baseColor);
                buttonImage.material = mat;
            }

            TextMeshProUGUI label = btn.GetComponentInChildren<TextMeshProUGUI>();
            if (label != null)
            {
                label.text = index < k_LanguageNames.Length ? k_LanguageNames[index] : ((LocalizationLanguage)index).ToString();
                if (m_FontSettings != null)
                    label.font = m_FontSettings.GetFont((LocalizationLanguage)index);
            }

            btn.TryGetComponent<EventTrigger>(out var evt);

            EventTrigger.Entry enterEntry = evt.triggers.Find(x => x.eventID == EventTriggerType.PointerEnter);
            enterEntry.callback.AddListener(EnterStartButton);
            enterEntry.callback.AddListener((data) =>
            {
                ApplyLanguageNavigationHighlight(btn.gameObject, true);
                SE_EnterExit(data);
            });
            EventTrigger.Entry exitEntry = evt.triggers.Find(x => x.eventID == EventTriggerType.PointerExit);
            exitEntry.callback.AddListener(ExitStartButton);
            exitEntry.callback.AddListener((_) => ApplyLanguageNavigationHighlight(btn.gameObject, false));
            EventTrigger.Entry clickEntry = evt.triggers.Find(x => x.eventID == EventTriggerType.PointerClick);
            clickEntry.callback.AddListener((data) => { OnLanguageSelected(index); });
            clickEntry.callback.AddListener(SE_Click);
        }
    }

    /// <summary>
    /// 言語ボタンが押されたとき：リアルタイム反映＆即時保存
    /// </summary>
    public void OnLanguageSelected(int index)
    {
        LocalizationLanguage lang = (LocalizationLanguage)index;
        m_CurrentLanguage = lang;
        ApplyLanguage(lang);

        // 即時保存
        if (SaveManager.Instance != null)
        {
            SettingsData settings = SaveManager.Instance.GetSettings();
            if (settings != null)
            {
                settings.Language = index;
                SaveManager.Instance.SaveConfigAsync().Forget();
            }
        }
    }

    /// <summary>
    /// 言語設定ダイアログのCloseボタン：閉じるだけ（言語は選択時に即時確定・保存済み）
    /// </summary>
    public void Language_CloseSettings()
    {
        Language_CloseSettingsAsync().Forget();
    }

    async UniTaskVoid Language_CloseSettingsAsync()
    {
        if (StartScene.IsAnimation) return;
        StartScene.IsAnimation = true;

        if (StartScene.LanguageDialogue != null)
        {
            await StartScene.LanguageDialogue.DOFade(0f, StartScene.HideDelay).ToUniTask();
            StartScene.LanguageDialogue.gameObject.SetActive(false);
        }

        SetTitleNewsMenuActive(true);   // 開くときと対で戻す（ShowStartDialogueDirect 任せにしない）

        StartScene.IsAnimation = false;

        ShowStartDialogueDirect().Forget();
    }

    /// <summary>
    /// 言語設定ダイアログを開く（スナップショットを取得）
    /// </summary>
    public void Language_ShowSettings()
    {
        Language_ShowSettingsAsync().Forget();
    }

    async UniTaskVoid Language_ShowSettingsAsync()
    {
        if (StartScene.IsAnimation) return;
        StartScene.IsAnimation = true;

        // ⚠️ 言語ダイアログは ShowDialogue() を通らない別導線なので、ここで明示的に落とす。
        //    忘れると設定・友達と違い、言語画面の上から右下のニュースを開けてしまう。
        SetTitleNewsMenuActive(false);

        // StartDialogue をフェードアウト
        if (StartScene.StartDialogue != null && StartScene.StartDialogue.gameObject.activeSelf)
        {
            await StartScene.StartDialogue.DOFade(0f, StartScene.HideDelay).ToUniTask();
            StartScene.StartDialogue.gameObject.SetActive(false);
        }

        // LanguageDialogue をフェードイン
        if (StartScene.LanguageDialogue != null)
        {
            StartScene.LanguageDialogue.alpha = 0f;
            StartScene.LanguageDialogue.gameObject.SetActive(true);
            InitializeLanguageDialogueNavigationSelection();
            await StartScene.LanguageDialogue.DOFade(1f, StartScene.ShowDelay).ToUniTask();
            InitializeLanguageDialogueNavigationSelection();
        }

        StartScene.IsAnimation = false;
    }

    /// <summary>
    /// 全てのMultilingualTextに言語を適用する
    /// </summary>
    void ApplyLanguage(LocalizationLanguage lang)
    {
        for (int i = 0; i < MultilingualTextList.Count; i++)
        {
            // 手動登録したテキストが削除されるとリストに null 穴が残るため、null 要素はスキップする
            if (MultilingualTextList[i] == null) continue;
            MultilingualTextList[i].SetText(lang, m_FontSettings);
        }

        // カジノボタンのラベルは MultilingualText を外しコード管理しているため、ここで滞在状態に応じて再適用する
        UpdateCasinoButtonLabel(lang);
        OnRabbitWorldUiChanged();

        // 招待ボタンと状況欄はコード管理なので、表示中の状態を新しい言語で入れ直す
        UpdateGameMenuInviteTexts(lang);

        // フィードバックのカテゴリ名はドロップダウンへコード生成しているため、ここで作り直す
        UpdateFeedbackLocalizedTexts(lang);

        // チンチロの出目一覧・リザルト・ダイス開示・手番もコード生成なので作り直す。
        // ラウンドの途中で言語を変えても前の言語のまま残らないようにするため
        RefreshChinchiroLocalizedTexts();

        // ショップの所持チップ表示もコード生成なので作り直す
        // （ダイアログを開いたまま言語を変えても前の言語のまま残らないようにする）
        RefreshShopChipsHeldText();

        // チュートリアルの目標行も複製で作っており MultilingualText の管理下に無いので作り直す
        if (m_TutorialQuestCtrl != null)
            m_TutorialQuestCtrl.RefreshLocalizedTexts();

        // タイトルのニュース見出しも雛形の複製なので同様に作り直す
        if (m_TitleNoticePanel != null)
            m_TitleNoticePanel.RefreshLanguage();

        // 物語の吹き出しもコード生成なので作り直す。
        // ⚠️ ApplyLocalizedFont を呼ぶだけでは足りない。あれは呼んだ瞬間の言語を当てるだけで、
        //    設定画面での言語切替に追従しない（韓国語だけ明朝に落ちる穴と同じ形）。
        //    この列に自分を並べることだけが、文言と書体の両方を同時に塞ぐ。
        RefreshStoryBubbleLanguage();

        // 参加者名以外のタグ・現在地・接続中表示は動的文言なので、言語変更時に作り直す。
        if (SpaceCasino.Network.MultiplayerSession.IsActive)
            RefreshSessionMemberList();

        // Discordのリッチプレゼンスもプレイヤーの言語に合わせる
        // （Discord側から言語を取得する手段が無いため、ゲーム内の言語設定に追従させている）
        if (DiscordRpcManager.Instance != null)
            DiscordRpcManager.Instance.ApplyLanguage(lang);

        // 常設操作ガイドは動的文言と機種別キー表示を持つため、言語切替時に再評価する。
        InvalidateInteractionPromptGuide();

        var font = m_FontSettings?.GetFont(lang);
        if (font == null) return;
        var phaseFont = m_PhaseFontSettings?.GetFont(lang);
        if (phaseFont == null) return;

        if (Fixed.TooltipTMP != null) Fixed.TooltipTMP.font = phaseFont;
        if (PlayCard.PokerPhaseTMP != null) PlayCard.PokerPhaseTMP.font = phaseFont;
        if (PlayCard.PokerPhaseTMP != null) PlayCard.PokerNextPhaseTMP.font = phaseFont;

        // スクリーンモードドロップダウンの多言語更新
        var options = GetScreenModeOptions(lang);
        if (StartScene?.ScreenMode != null)
        {
            int savedIndex = StartScene.ScreenMode.value;
            StartScene.ScreenMode.ClearOptions();
            StartScene.ScreenMode.AddOptions(options);
            StartScene.ScreenMode.value = savedIndex;
            StartScene.ScreenMode.RefreshShownValue();
            // ドロップダウン内の TMP テキストにフォントを適用
            foreach (var item in StartScene.ScreenMode.GetComponentsInChildren<TextMeshProUGUI>(true))
            {
                item.font = font;
            }
        }
        if (Fixed?.SettingSet?.ScreenMode != null)
        {
            int savedIndex = Fixed.SettingSet.ScreenMode.value;
            Fixed.SettingSet.ScreenMode.ClearOptions();
            Fixed.SettingSet.ScreenMode.AddOptions(options);
            Fixed.SettingSet.ScreenMode.value = savedIndex;
            Fixed.SettingSet.ScreenMode.RefreshShownValue();
            foreach (var item in Fixed.SettingSet.ScreenMode.GetComponentsInChildren<TextMeshProUGUI>(true))
            {
                item.font = font;
            }
        }

        // 描画品質ドロップダウンの多言語更新
        var shadowOptions = GetShadowQualityOptions(lang);
        var effectOptions = GetEffectQualityOptions(lang);
        RelocalizeQualityDropdown(StartScene?.ShadowQuality, shadowOptions, font);
        RelocalizeQualityDropdown(Fixed?.SettingSet?.ShadowQuality, shadowOptions, font);
        RelocalizeQualityDropdown(StartScene?.EffectQuality, effectOptions, font);
        RelocalizeQualityDropdown(Fixed?.SettingSet?.EffectQuality, effectOptions, font);

        // カジノシーンでのみ ShowDownUI にフォントを適用
        if (m_OnCasinoScene)
        {
            var showDown = CameraManager.Instance?.ModelUICameraCtrl?.PlayCard?.ShowDown;
            if (showDown != null)
            {
                showDown.UpTo2People?.ApplyFont(font);
                showDown.From3People?.ApplyFont(font);
                if (showDown.isWinTMP != null) showDown.isWinTMP.font = font;
            }
        }
        ApplyGameUiRedesign();
    }

    /// <summary>
    /// Steamのプレイ地域に応じてタイトルロゴを差し替える（日本＝SpaceCasino / それ以外＝PlanetOrbit）。
    /// 地域は起動中一定のため、Steam初期化後に1回だけ呼ぶ。
    /// </summary>
    void ApplyTitleLogoByRegion()
    {
        if (m_TitleLogoImage == null) return;

        // GetIPCountry()=="JP" のときのみ日本ロゴ。非日本・Steam未初期化・取得不可は全て海外ロゴ。
        bool isJapan = SpaceCasino.Network.SteamBootstrap.IsPlayRegionJapan();
        var titleSprite = isJapan ? m_TitleLogoSpriteJP : m_TitleLogoSpriteNonJP;
        if (titleSprite != null)
            m_TitleLogoImage.sprite = titleSprite;
    }

    /// <summary>
    /// 品質ドロップダウンの選択肢を現在の言語で再構築し、フォントを適用する
    /// </summary>
    void RelocalizeQualityDropdown(TMP_Dropdown dropdown, List<string> options, TMPro.TMP_FontAsset font)
    {
        if (dropdown == null) return;

        int savedIndex = dropdown.value;
        dropdown.ClearOptions();
        dropdown.AddOptions(options);
        dropdown.value = savedIndex;
        dropdown.RefreshShownValue();
        foreach (var item in dropdown.GetComponentsInChildren<TextMeshProUGUI>(true))
        {
            item.font = font;
        }
    }

    /// <summary>
    /// 現在の言語に対応したスクリーンモード選択肢リストを返す
    /// </summary>
    List<string> GetScreenModeOptions(LocalizationLanguage lang)
    {
        string fullScreen       = m_ScreenModeLabel_FullScreen?.GetText(lang);
        string fullScreenWindow = m_ScreenModeLabel_FullScreenWindow?.GetText(lang);
        string windowed         = m_ScreenModeLabel_Windowed?.GetText(lang);

        // SOが未設定の場合は日本語フォールバック
        if (string.IsNullOrEmpty(fullScreen))       fullScreen       = "フルスクリーン";
        if (string.IsNullOrEmpty(fullScreenWindow)) fullScreenWindow = "フルスクリーンウィンドウ";
        if (string.IsNullOrEmpty(windowed))         windowed         = "ウィンドウ";

        return new List<string> { fullScreen, fullScreenWindow, windowed };
    }

    /// <summary>
    /// レンダースケールスライダーの初期化
    /// </summary>
    void InitializeRenderScaleSlider(Slider slider, TMP_InputField valueField)
    {
        if (slider == null || valueField == null) return;

        // ゲームパッドの上下ナビゲーションが数値入力欄にフォーカスしてしまう
        // 不具合を防ぐため、ナビゲーション対象から除外する（Framerateスライダーと同方式）
        DisableSelectableNavigation(valueField);

        slider.minValue = MIN_RENDER_SCALE_PERCENT;
        slider.maxValue = MAX_RENDER_SCALE_PERCENT;
        slider.wholeNumbers = true;

        var settingsData = SaveManager.Instance?.GetSettings();
        int percent = Mathf.Clamp(
            settingsData?.RenderScalePercent ?? MAX_RENDER_SCALE_PERCENT,
            MIN_RENDER_SCALE_PERCENT, MAX_RENDER_SCALE_PERCENT);

        slider.value = percent;
        valueField.text = percent.ToString();
    }

    /// <summary>
    /// レンダースケールスライダーが変更されたときの処理
    /// </summary>
    void OnRenderScaleSliderChanged(float value, TMP_InputField valueField)
    {
        int percent = Mathf.Clamp(Mathf.RoundToInt(value), MIN_RENDER_SCALE_PERCENT, MAX_RENDER_SCALE_PERCENT);
        if (valueField != null)
            valueField.text = percent.ToString();
        AudioManager.Instance?.PlayGaugeAdjustSE();
    }

    /// <summary>
    /// レンダースケール入力フィールドが変更されたときの処理
    /// </summary>
    void OnRenderScaleInputChanged(string input, Slider slider, TMP_InputField valueField)
    {
        if (slider == null || valueField == null) return;

        if (int.TryParse(input, out int percent))
        {
            percent = Mathf.Clamp(percent, MIN_RENDER_SCALE_PERCENT, MAX_RENDER_SCALE_PERCENT);
            slider.value = percent;
            valueField.text = percent.ToString();
        }
        else
        {
            // 無効な入力の場合、スライダーの値に戻す
            valueField.text = Mathf.RoundToInt(slider.value).ToString();
        }
    }

    /// <summary>
    /// 影品質ドロップダウンの初期化
    /// </summary>
    void InitializeShadowQualityDropdown(TMP_Dropdown dropdown)
    {
        if (dropdown == null) return;

        dropdown.ClearOptions();
        dropdown.AddOptions(GetShadowQualityOptions(m_CurrentLanguage));

        var settingsData = SaveManager.Instance?.GetSettings();
        dropdown.value = Mathf.Clamp(settingsData?.ShadowQuality ?? 0, 0, 3);
        dropdown.RefreshShownValue();
    }

    /// <summary>
    /// エフェクト品質ドロップダウンの初期化
    /// </summary>
    void InitializeEffectQualityDropdown(TMP_Dropdown dropdown)
    {
        if (dropdown == null) return;

        dropdown.ClearOptions();
        dropdown.AddOptions(GetEffectQualityOptions(m_CurrentLanguage));

        var settingsData = SaveManager.Instance?.GetSettings();
        dropdown.value = Mathf.Clamp(settingsData?.EffectQuality ?? 0, 0, 2);
        dropdown.RefreshShownValue();
    }

    /// <summary>
    /// 現在の言語に対応した影品質の選択肢リストを返す（高/中/低/オフ）
    /// </summary>
    List<string> GetShadowQualityOptions(LocalizationLanguage lang)
    {
        string high   = m_QualityLabel_High?.GetText(lang);
        string middle = m_QualityLabel_Middle?.GetText(lang);
        string low    = m_QualityLabel_Low?.GetText(lang);
        string off    = m_QualityLabel_Off?.GetText(lang);

        // SOが未設定の場合は日本語フォールバック
        if (string.IsNullOrEmpty(high))   high   = "高";
        if (string.IsNullOrEmpty(middle)) middle = "中";
        if (string.IsNullOrEmpty(low))    low    = "低";
        if (string.IsNullOrEmpty(off))    off    = "オフ";

        return new List<string> { high, middle, low, off };
    }

    /// <summary>
    /// 現在の言語に対応したエフェクト品質の選択肢リストを返す（高/低/オフ）
    /// </summary>
    List<string> GetEffectQualityOptions(LocalizationLanguage lang)
    {
        string high = m_QualityLabel_High?.GetText(lang);
        string low  = m_QualityLabel_Low?.GetText(lang);
        string off  = m_QualityLabel_Off?.GetText(lang);

        if (string.IsNullOrEmpty(high)) high = "高";
        if (string.IsNullOrEmpty(low))  low  = "低";
        if (string.IsNullOrEmpty(off))  off  = "オフ";

        return new List<string> { high, low, off };
    }

    void RemoveInGameSettingListeners()
    {
        var setting = Fixed.SettingSet;
        if (setting.Resolution != null) setting.Resolution.onValueChanged.RemoveAllListeners();
        if (setting.ScreenMode != null) setting.ScreenMode.onValueChanged.RemoveAllListeners();
        if (setting.Framerate != null) setting.Framerate.onValueChanged.RemoveAllListeners();
        if (setting.FramerateValue != null) setting.FramerateValue.onEndEdit.RemoveAllListeners();
        if (setting.VSync != null) setting.VSync.onValueChanged.RemoveAllListeners();
        if (setting.BackgroundFpsToggle != null) setting.BackgroundFpsToggle.onValueChanged.RemoveAllListeners();
        if (setting.MinimapToggle != null) setting.MinimapToggle.onValueChanged.RemoveAllListeners();
        if (setting.RenderScale != null) setting.RenderScale.onValueChanged.RemoveAllListeners();
        if (setting.RenderScaleValue != null) setting.RenderScaleValue.onEndEdit.RemoveAllListeners();
        if (setting.MasterVolume != null) setting.MasterVolume.onValueChanged.RemoveAllListeners();
        if (setting.MasterVolumeValue != null) setting.MasterVolumeValue.onEndEdit.RemoveAllListeners();
        if (setting.BgmVolume != null) setting.BgmVolume.onValueChanged.RemoveAllListeners();
        if (setting.BgmVolumeValue != null) setting.BgmVolumeValue.onEndEdit.RemoveAllListeners();
        if (setting.SeVolume != null) setting.SeVolume.onValueChanged.RemoveAllListeners();
        if (setting.SeVolumeValue != null) setting.SeVolumeValue.onEndEdit.RemoveAllListeners();
        if (setting.MouseSensitivity != null) setting.MouseSensitivity.onValueChanged.RemoveAllListeners();
        if (setting.MouseSensitivityValue != null) setting.MouseSensitivityValue.onEndEdit.RemoveAllListeners();
        if (setting.GamepadSensitivity != null) setting.GamepadSensitivity.onValueChanged.RemoveAllListeners();
        if (setting.GamepadSensitivityValue != null) setting.GamepadSensitivityValue.onEndEdit.RemoveAllListeners();
        if (setting.Fov != null) setting.Fov.onValueChanged.RemoveAllListeners();
        if (setting.FovValue != null) setting.FovValue.onEndEdit.RemoveAllListeners();
        EnsureKeyBindingController().RemoveInGameKeyBindingListeners();
    }
}

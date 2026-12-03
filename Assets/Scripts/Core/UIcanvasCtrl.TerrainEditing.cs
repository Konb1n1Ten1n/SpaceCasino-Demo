using System;
using System.Collections.Generic;
using System.Globalization;
using Cysharp.Threading.Tasks;
using SpaceCasino.PlanetEnvironment.HomePlanet;
using SpaceCasino.UI;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public partial class UIcanvasCtrl
{
    Button m_TerrainMenuButton;
    RectTransform m_TerrainPanel;
    TMP_Text m_TerrainStatus;
    TMP_Text m_TerrainRadiusText;
    TMP_Text m_TerrainHint;
    Button m_TerrainSampleButton, m_TerrainCloseButton;
    Selectable[] m_TerrainControls;
    Image m_TerrainSelectionFrame;
    EventSystem m_TerrainEventSystem;
    int m_TerrainControlIndex;
    Vector2 m_TerrainNavigationDirection;
    float m_TerrainNextNavigationTime;
    bool m_TerrainWaitForInputRelease;
    bool m_TerrainUsingGamepad;
    Image m_TerrainCostBubble;
    TMP_Text m_TerrainCostHint;
    TMP_InputField m_TerrainHeightInput;
    Slider m_TerrainHeightSlider;
    Slider m_TerrainRadiusSlider;
    HomePlanetTerrainApplier m_TerrainApplier;
    TerrainFlattenQuote m_TerrainQuote;
    bool m_TerrainActive;
    bool m_TerrainPickingHeight;
    bool m_TerrainControlsFocused;
    bool m_TerrainApplying;
    bool m_TerrainCloseRequested;
    bool m_TerrainPreviousNavigationEvents;
    float m_TerrainErrorUntil;
    int m_TerrainOpenedFrame;
    Vector3 m_TerrainLastDirection;
    float m_TerrainLastHeight = -1f, m_TerrainLastRadius = -1f;
    GameObject m_TerrainPreviewObject;
    Mesh m_TerrainPreviewMesh;
    Material m_TerrainPreviewMaterial;
    LineRenderer m_TerrainBrushRing;
    public bool IsTerrainEditing => m_TerrainActive;

    UnityEngine.InputSystem.InputAction m_OpenTerrainAction;

    void HandleTerrainEditingShortcut()
    {
        if (m_OpenTerrainAction == null || !m_OpenTerrainAction.WasPressedThisFrame() ||
            m_TerrainActive || onBuildMode || IsTitleScreenActive || onOverviewMode ||
            IsCameraControlBlockedByUi || IsNpcDialogueActive || StartScene.IsAnimation ||
            PaintableCanvas.IsAnyPainting || m_KeyBindingCtrl?.IsOperationActive == true) return;
        var selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
        if (selected != null && selected.TryGetComponent<TMP_InputField>(out var input) && input.isFocused) return;
        OpenTerrainEditing();
    }

    void EnsureTerrainKeyBindingSettings()
    {
        if (StartScene != null) EnsureTerrainKeyBindingRow(ref StartScene.KbmKeyBindings);
        if (Fixed?.SettingSet != null) EnsureTerrainKeyBindingRow(ref Fixed.SettingSet.KbmKeyBindings);
    }

    void EnsureTerrainKeyBindingRow(ref KeyBindingUIItem[] bindings)
    {
        if (bindings == null) return;
        foreach (var existing in bindings)
            if (existing != null && existing.BuiltInAction == BuiltInKeyBindingAction.OpenTerrainEditing)
            {
                RefreshTerrainBindingLabel(existing);
                return;
            }
        KeyBindingUIItem template = null;
        foreach (var item in bindings)
            if (item?.ChangeButton != null) { template = item; break; }
        if (template == null) return;

        // 既存の操作設定行を複製し、両方の設定画面のレイアウト・キー変更処理を共有する。
        Transform source = template.ChangeButton.transform.parent;
        Transform row = Instantiate(source, source.parent);
        row.name = "Item_TerrainEditing";
        row.GetChild(template.ChangeButton.transform.GetSiblingIndex()).TryGetComponent<Button>(out var button);
        var keyTexts = button.GetComponentsInChildren<TextMeshProUGUI>(true);
        button.TryGetComponent<Image>(out var background);
        var binding = new KeyBindingUIItem
        {
            BuiltInAction = BuiltInKeyBindingAction.OpenTerrainEditing,
            BindingIndex = 2, FallbackKeyboardKey = UnityEngine.InputSystem.Key.T,
            ChangeButton = button, CurrentKeyText = keyTexts.Length > 0 ? keyTexts[0] : null, BackgroundImage = background
        };
        RefreshTerrainBindingLabel(binding);
        System.Array.Resize(ref bindings, bindings.Length + 1);
        bindings[bindings.Length - 1] = binding;
        row.gameObject.SetActive(true);
        m_KeyBindingCtrl?.InvalidateTargetCache();
    }

    void RefreshTerrainBindingLabel(KeyBindingUIItem binding)
    {
        binding.ActionLabel = TerrainText("整地モード", "Terrain editing", "地形编辑", "Редактирование рельефа", "지형 편집");
        if (binding.ChangeButton == null) return;
        TMP_FontAsset font = m_FontSettings?.GetFont(m_CurrentLanguage);
        foreach (var text in binding.ChangeButton.transform.parent.GetComponentsInChildren<TextMeshProUGUI>(true))
        {
            if (text.transform.IsChildOf(binding.ChangeButton.transform)) continue;
            // 複製した行は MultilingualTextList に含まれないため、現在の言語のフォントも反映する。
            if (font != null) text.font = font;
            text.text = binding.ActionLabel;
        }
    }

    string TerrainText(string jp, string en, string cn, string ru, string ko)
    {
        return m_CurrentLanguage switch
        {
            TextImport.LocalizationLanguage.EN => en, TextImport.LocalizationLanguage.CN => cn,
            TextImport.LocalizationLanguage.RU => ru, TextImport.LocalizationLanguage.KO => ko, _ => jp
        };
    }

    void EnsureTerrainMenuButton()
    {
        if (m_TerrainMenuButton != null || m_BuildGroup.DetailPlaceButton == null) return;
        var existing = (RectTransform)m_BuildGroup.DetailPlaceButton.transform;
        Vector2 oldSize = existing.sizeDelta;
        existing.sizeDelta = new Vector2(oldSize.x * 0.48f, oldSize.y);
        existing.anchoredPosition = new Vector2(-oldSize.x * 0.26f, existing.anchoredPosition.y);
        m_TerrainMenuButton = RetroUiFactory.CreateButton(existing.parent, "TerrainFlattenButton",
            TerrainText("整地", "Level terrain", "平整地形", "Выровнять", "지형 평탄화"), 19f,
            m_FontSettings?.GetFont(m_CurrentLanguage), OpenTerrainEditing);
        RectTransform rect = (RectTransform)m_TerrainMenuButton.transform;
        rect.anchorMin = existing.anchorMin; rect.anchorMax = existing.anchorMax; rect.pivot = existing.pivot;
        rect.sizeDelta = existing.sizeDelta;
        rect.anchoredPosition = new Vector2(oldSize.x * 0.26f, existing.anchoredPosition.y);
    }

    public void OpenTerrainEditing()
    {
        if (m_TerrainActive || onBuildMode || IsBuildModeBlocked || IsInsideHouse || IsCinematicInputBlocked ||
            SpaceCasino.Network.MultiplayerSession.IsGuest || ActivePlanetTransform == null) return;
        if (!ActivePlanetTransform.TryGetComponent(out m_TerrainApplier) || m_TerrainApplier.TerrainDeformation == null) return;
        CloseBuildDialogue();
        EnsureTerrainPanel();
        m_TerrainActive = true; m_TerrainPickingHeight = false; m_TerrainControlsFocused = false;
        m_TerrainCloseRequested = false; m_TerrainErrorUntil = 0f;
        m_TerrainEventSystem = EventSystem.current;
        m_TerrainPreviousNavigationEvents = m_TerrainEventSystem != null && m_TerrainEventSystem.sendNavigationEvents;
        if (m_TerrainEventSystem != null) m_TerrainEventSystem.sendNavigationEvents = false;
        m_TerrainUsingGamepad = IsGamepadActive;
        m_TerrainControlIndex = 0;
        ArmTerrainInputRelease();
        m_TerrainQuote = null; m_TerrainOpenedFrame = Time.frameCount;
        m_TerrainPanel.gameObject.SetActive(true);
        onBuildMode = true;
        if (m_Home_CameraMoveCtrl != null)
        {
            m_Home_CameraMoveCtrl.BuildModeActive = true;
            m_Home_CameraMoveCtrl.DisableCameraControlForGameplayUi(!IsGamepadActive);
        }
        Cursor.lockState = CursorLockMode.None; Cursor.visible = true;
        if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
        m_TerrainHeightSlider.SetValueWithoutNotify(30f);
        m_TerrainRadiusSlider.SetValueWithoutNotify(5f);
        RefreshTerrainValues();
        RefreshTerrainInputHint();
    }

    void EnsureTerrainPanel()
    {
        if (m_TerrainPanel != null) return;
        TMP_FontAsset font = m_FontSettings?.GetFont(m_CurrentLanguage);
        Image image = RetroUiFactory.CreateImage(HomeSceneParent != null ? HomeSceneParent : transform,
            "TerrainFlattenPanel", OasHudTheme.Panel, true);
        m_TerrainPanel = image.rectTransform;
        m_TerrainPanel.anchorMin = m_TerrainPanel.anchorMax = new Vector2(1f, 0.5f);
        m_TerrainPanel.pivot = new Vector2(1f, 0.5f);
        m_TerrainPanel.sizeDelta = new Vector2(360f, 470f);
        m_TerrainPanel.anchoredPosition = new Vector2(-24f, 30f);
        RetroUiFactory.AddFrame(m_TerrainPanel);
        TerrainLabel("Title", TerrainText("地形を整える", "LEVEL TERRAIN", "平整地形", "ВЫРОВНЯТЬ РЕЛЬЕФ", "지형 평탄화"), 23f, 20f, 324f, 40f);
        TerrainLabel("HeightLabel", TerrainText("高さ（m）", "Height (m)", "高度（m）", "Высота (м)", "높이 (m)"), 19f, 70f, 205f, 30f);
        // スライダーの1段階を0.1mにし、パッドの左右操作も同じ刻みに揃える。
        m_TerrainHeightSlider = TerrainSlider("Height", 0f, 60f, 113f, value => RefreshTerrainValues());
        m_TerrainHeightSlider.wholeNumbers = true;
        var inputImage = RetroUiFactory.CreateImage(m_TerrainPanel, "HeightInput", RetroUiFactory.PanelBg, true);
        inputImage.gameObject.SetActive(false);
        TerrainRect(inputImage.rectTransform, 239f, 69f, 96f, 34f);
        m_TerrainHeightInput = inputImage.gameObject.AddComponent<TMP_InputField>();
        TMP_Text inputText = RetroUiFactory.CreateText(inputImage.transform, "Value", "3.0", 20f, TextAlignmentOptions.Center, font);
        RetroUiFactory.Stretch(inputText.rectTransform);
        m_TerrainHeightInput.textComponent = inputText;
        m_TerrainHeightInput.textViewport = inputText.rectTransform;
        m_TerrainHeightInput.contentType = TMP_InputField.ContentType.DecimalNumber;
        m_TerrainHeightInput.characterLimit = 5;
        m_TerrainHeightInput.onEndEdit.AddListener(value =>
        {
            if (float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float height) && !float.IsNaN(height) && !float.IsInfinity(height))
                m_TerrainHeightSlider.SetValueWithoutNotify(Mathf.Clamp(height, 0f, 6f) * 10f);
            RefreshTerrainValues();
        });
        inputImage.gameObject.SetActive(true);
        m_TerrainSampleButton = RetroUiFactory.CreateButton(m_TerrainPanel, "SampleTerrainHeight",
            TerrainText("地面から高さを取得", "Pick height from ground", "获取地面高度", "Взять высоту с земли", "지면에서 높이 가져오기"), 18f, font,
            BeginTerrainHeightPicking);
        TerrainRect((RectTransform)m_TerrainSampleButton.transform, 24f, 150f, 312f, 38f);
        m_TerrainRadiusText = TerrainLabel("RadiusLabel", "", 19f, 201f, 312f, 30f);
        m_TerrainRadiusSlider = TerrainSlider("Radius", 2f, 10f, 240f, value => RefreshTerrainValues());
        m_TerrainStatus = TerrainLabel("Quote", "", 18f, 278f, 312f, 66f);
        m_TerrainCloseButton = RetroUiFactory.CreateButton(m_TerrainPanel, "CloseTerrainEditing",
            TerrainText("閉じる", "Close", "关闭", "Закрыть", "닫기"), 18f, font, CloseTerrainEditing);
        TerrainRect((RectTransform)m_TerrainCloseButton.transform, 24f, 360f, 100f, 34f);
        m_TerrainHint = TerrainLabel("Hint", "", 14f, 406f, 312f, 58f);
        m_TerrainControls = new Selectable[] { m_TerrainHeightSlider, m_TerrainSampleButton, m_TerrainRadiusSlider, m_TerrainCloseButton };
        // 整地専用の入力処理が選択と決定を一括で扱い、標準ナビゲーションとは二重実行しない。
        foreach (var control in m_TerrainControls) control.navigation = new Navigation { mode = Navigation.Mode.None };
        m_TerrainHeightInput.navigation = new Navigation { mode = Navigation.Mode.None };
        m_TerrainSelectionFrame = RetroUiFactory.CreateImage(m_TerrainPanel, "TerrainSelection", Color.clear, false);
        RetroUiFactory.AddFrame(m_TerrainSelectionFrame.rectTransform, 2f, RetroUiFactory.TextNormal);
        m_TerrainSelectionFrame.gameObject.SetActive(false);
        m_TerrainCostBubble = RetroUiFactory.CreateImage(m_TerrainPanel.parent, "TerrainCostHint", RetroUiFactory.PanelBg, false);
        m_TerrainCostBubble.rectTransform.anchorMin = m_TerrainCostBubble.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
        m_TerrainCostBubble.rectTransform.sizeDelta = new Vector2(230f, 38f);
        RetroUiFactory.AddFrame(m_TerrainCostBubble.rectTransform);
        m_TerrainCostHint = RetroUiFactory.CreateText(m_TerrainCostBubble.transform, "Cost", "", 21f, TextAlignmentOptions.Center, font);
        m_TerrainCostHint.raycastTarget = false;
        RetroUiFactory.Stretch(m_TerrainCostHint.rectTransform);
        m_TerrainCostBubble.gameObject.SetActive(false);
    }

    TMP_Text TerrainLabel(string name, string text, float size, float top, float width, float height, float left = 24f)
    {
        var label = RetroUiFactory.CreateText(m_TerrainPanel, name, text, size, TextAlignmentOptions.MidlineLeft, m_FontSettings?.GetFont(m_CurrentLanguage));
        TerrainRect(label.rectTransform, left, top, width, height);
        label.textWrappingMode = TextWrappingModes.Normal;
        return label;
    }

    static void TerrainRect(RectTransform rect, float left, float top, float width, float height)
    {
        rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f); rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = new Vector2(left, -top); rect.sizeDelta = new Vector2(width, height);
    }

    Slider TerrainSlider(string name, float min, float max, float top, UnityEngine.Events.UnityAction<float> changed)
    {
        var root = new GameObject(name + "Slider", typeof(RectTransform)); root.transform.SetParent(m_TerrainPanel, false);
        TerrainRect((RectTransform)root.transform, 28f, top, 304f, 25f);
        Image background = RetroUiFactory.CreateImage(root.transform, "Track", RetroUiFactory.PanelBg, true);
        RetroUiFactory.Stretch(background.rectTransform); RetroUiFactory.AddFrame(background.rectTransform, 1f);
        Image handle = RetroUiFactory.CreateImage(root.transform, "Handle", RetroUiFactory.TextNormal, true);
        handle.rectTransform.sizeDelta = new Vector2(16f, 25f);
        Slider slider = root.AddComponent<Slider>(); slider.minValue = min; slider.maxValue = max;
        slider.handleRect = handle.rectTransform; slider.targetGraphic = handle;
        slider.direction = Slider.Direction.LeftToRight;
        slider.onValueChanged.AddListener(changed);
        return slider;
    }

    void RefreshTerrainValues()
    {
        if (m_TerrainHeightSlider == null) return;
        float height = m_TerrainHeightSlider.value * 0.1f;
        m_TerrainHeightInput?.SetTextWithoutNotify(height.ToString("F1", CultureInfo.InvariantCulture));
        if (m_TerrainRadiusText != null && m_TerrainRadiusSlider != null)
            m_TerrainRadiusText.text = TerrainText("ブラシ半径", "Brush radius", "笔刷半径", "Радиус кисти", "브러시 반경") + $"  {m_TerrainRadiusSlider.value:F1} m";
        m_TerrainQuote = null;
    }

    void SetTerrainControlsFocused(bool focused)
    {
        m_TerrainControlsFocused = focused;
        ArmTerrainInputRelease();
        if (focused) m_TerrainHeightInput.DeactivateInputField();
        SelectTerrainControl();
        RefreshTerrainInputHint();
    }

    void ArmTerrainInputRelease()
    {
        m_TerrainWaitForInputRelease = true;
        m_TerrainOpenedFrame = Time.frameCount;
        m_TerrainNavigationDirection = Vector2.zero;
        m_TerrainNextNavigationTime = 0f;
        m_TerrainQuote = null;
    }

    void SelectTerrainControl()
    {
        if (m_TerrainEventSystem != null)
            m_TerrainEventSystem.SetSelectedGameObject(m_TerrainControlsFocused ? m_TerrainControls[m_TerrainControlIndex].gameObject : null);
        if (m_TerrainSelectionFrame == null) return;
        m_TerrainSelectionFrame.gameObject.SetActive(m_TerrainControlsFocused);
        if (!m_TerrainControlsFocused) return;
        var target = (RectTransform)m_TerrainControls[m_TerrainControlIndex].transform;
        var frame = m_TerrainSelectionFrame.rectTransform;
        frame.anchorMin = target.anchorMin; frame.anchorMax = target.anchorMax; frame.pivot = target.pivot;
        frame.anchoredPosition = target.anchoredPosition + new Vector2(-4f, 4f);
        frame.sizeDelta = target.sizeDelta + Vector2.one * 8f;
        RefreshTerrainInputHint();
    }

    void BeginTerrainHeightPicking()
    {
        if (m_TerrainApplying || m_TerrainApplier == null || m_TerrainApplier.IsTerrainEditingBusy) return;
        m_TerrainPickingHeight = true;
        SetTerrainControlsFocused(false);
    }

    void HandleTerrainControlsInput()
    {
        Vector2 direction = DigitalizeNavigationInput(ReadUiNavigationRaw(m_UiNavigateAction, true));
        if (direction == Vector2.zero)
        {
            m_TerrainNavigationDirection = Vector2.zero;
            m_TerrainNextNavigationTime = 0f;
        }
        else if (direction != m_TerrainNavigationDirection || Time.unscaledTime >= m_TerrainNextNavigationTime)
        {
            bool first = direction != m_TerrainNavigationDirection;
            m_TerrainNavigationDirection = direction;
            m_TerrainNextNavigationTime = Time.unscaledTime + (first ? m_UiNavigationRepeatDelay : m_UiNavigationRepeatInterval);
            if (direction.y != 0f)
            {
                m_TerrainControlIndex = Mathf.Clamp(m_TerrainControlIndex - (int)direction.y, 0, m_TerrainControls.Length - 1);
                SelectTerrainControl();
            }
            else if (m_TerrainControlIndex == 0) m_TerrainHeightSlider.value += direction.x;
            else if (m_TerrainControlIndex == 2)
                m_TerrainRadiusSlider.value = Mathf.Round(m_TerrainRadiusSlider.value * 10f + direction.x) * 0.1f;
        }
        if (!WasInteractPressedThisFrame()) return;
        if (m_TerrainControlIndex == 1) BeginTerrainHeightPicking();
        else if (m_TerrainControlIndex == 3) CloseTerrainEditing();
    }

    void RefreshTerrainInputHint()
    {
        if (m_TerrainHint == null) return;
        if (!IsGamepadActive)
            m_TerrainHint.text = m_TerrainPickingHeight
                ? TerrainText("クリック: 高さ取得 / Esc: 終了", "Click: pick height / Esc: close", "点击：获取高度 / Esc：退出", "Щелчок: высота / Esc: выход", "클릭: 높이 가져오기 / Esc: 종료")
                : TerrainText("クリック: 適用 / 右ドラッグ: 視点\nWASD: 移動 / Esc: 終了", "Click: apply / Right drag: look\nWASD: move / Esc: close", "点击：应用 / 右键拖动：视角\nWASD：移动 / Esc：退出", "Щелчок: применить / ПКМ: обзор\nWASD: движение / Esc: выход", "클릭: 적용 / 우클릭 드래그: 시점\nWASD: 이동 / Esc: 종료");
        else if (m_TerrainControlsFocused)
            m_TerrainHint.text = m_TerrainControlIndex == 0 || m_TerrainControlIndex == 2
                ? TerrainText("上下: 選択 / 左右: 調整（0.1m）\nX/□・B/○: 整地へ", "Up/down: select / Left/right: 0.1m\nX/□, B/○: back to terrain", "上下：选择 / 左右：调整（0.1m）\nX/□、B/○：返回", "↑↓: выбор / ←→: шаг 0.1 м\nX/□, B/○: рельеф", "상하: 선택 / 좌우: 조정 (0.1m)\nX/□, B/○: 돌아가기")
                : TerrainText("上下: 選択 / A/×: 決定\nX/□・B/○: 整地へ", "Up/down: select / A/×: confirm\nX/□, B/○: back to terrain", "上下：选择 / A/×：确定\nX/□、B/○：返回", "↑↓: выбор / A/×: OK\nX/□, B/○: рельеф", "상하: 선택 / A/×: 확인\nX/□, B/○: 돌아가기");
        else if (m_TerrainPickingHeight)
            m_TerrainHint.text = TerrainText("A/×: 高さ取得 / B/○: 取得取消\n左スティック: 移動 / 右: 視点", "A/×: pick height / B/○: cancel pick\nLeft stick: move / Right: look", "A/×：获取高度 / B/○：取消\n左摇杆：移动 / 右摇杆：视角", "A/×: высота / B/○: отмена\nЛ. стик: движение / П.: обзор", "A/×: 높이 가져오기 / B/○: 취소\n왼쪽 스틱: 이동 / 오른쪽: 시점");
        else
            m_TerrainHint.text = TerrainText("A/×: 適用 / X/□: 設定 / B/○: 終了\n左スティック: 移動 / 右: 視点", "A/×: apply / X/□: settings / B/○: close\nLeft stick: move / Right: look", "A/×：应用 / X/□：设置 / B/○：退出\n左摇杆：移动 / 右摇杆：视角", "A/×: правка / X/□: настройки / B/○: выход\nЛ. стик: движение / П.: обзор", "A/×: 적용 / X/□: 설정 / B/○: 종료\n왼쪽 스틱: 이동 / 오른쪽: 시점");
    }

    bool HandleTerrainEditingInput()
    {
        if (!m_TerrainActive) return false;
        if (m_TerrainEventSystem != null) m_TerrainEventSystem.sendNavigationEvents = false;
        if (m_TerrainUsingGamepad != IsGamepadActive)
        {
            m_TerrainUsingGamepad = IsGamepadActive;
            SetTerrainControlsFocused(false);
            m_TerrainHeightInput.DeactivateInputField();
        }
        bool rotate = !IsGamepadActive && !IsCameraControlBlockedByUi && IsBuildCameraRotatePressed();
        if (m_IsBuildRightClickRotating != rotate)
        {
            m_IsBuildRightClickRotating = rotate;
            Cursor.lockState = rotate ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !rotate && !IsGamepadActive;
        }
        if (m_TerrainCostBubble != null && (m_TerrainApplying || m_TerrainControlsFocused || m_TerrainPickingHeight ||
            (m_TerrainHeightInput != null && m_TerrainHeightInput.isFocused) ||
            (!IsGamepadActive && (IsBuildCameraRotatePressed() ||
                (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())))))
            m_TerrainCostBubble.gameObject.SetActive(false);
        if (m_TerrainApplier == null || IsBuildModeBlocked || IsInsideHouse || SpaceCasino.Network.MultiplayerSession.IsGuest)
        { CloseTerrainEditing(); return true; }
        if (Time.frameCount == m_TerrainOpenedFrame) return true;
        if (WasCancelPressedThisFrame())
        {
            if (m_TerrainControlsFocused && IsGamepadActive) SetTerrainControlsFocused(false);
            else if (m_TerrainPickingHeight && IsGamepadActive)
            {
                m_TerrainPickingHeight = false;
                ArmTerrainInputRelease();
                RefreshTerrainInputHint();
            }
            else CloseTerrainEditing();
            return true;
        }
        if (m_TerrainApplying || m_TerrainApplier.IsTerrainEditingBusy)
        { m_TerrainStatus.text = TerrainText("整地を反映しています…", "Applying terrain…", "正在应用…", "Обновление рельефа…", "지형 적용 중…"); return true; }
        if (m_TerrainWaitForInputRelease)
        {
            // モード遷移に使った入力は一度離すまで次の操作へ引き継がない。
            if ((m_InteractAction != null && m_InteractAction.IsPressed()) || IsControllerButtonPressed(ControllerButtonRole.Submit) ||
                (IsGamepadActive && IsControllerButtonPressed(ControllerButtonRole.West)) ||
                (m_TerrainControlsFocused && DigitalizeNavigationInput(ReadUiNavigationRaw(m_UiNavigateAction, true)) != Vector2.zero)) return true;
            m_TerrainWaitForInputRelease = false;
        }
        if (IsGamepadActive && WasContextMenuPressedThisFrame())
        { SetTerrainControlsFocused(!m_TerrainControlsFocused); return true; }
        if (m_TerrainControlsFocused)
        {
            m_TerrainStatus.text = TerrainText("設定中 — 整地は行いません", "Settings — terrain is unchanged", "设置中 — 不会修改地形", "Настройки — рельеф не изменяется", "설정 중 — 지형은 변경되지 않습니다");
            m_TerrainStatus.color = RetroUiFactory.TextNormal;
            HandleTerrainControlsInput(); return true;
        }
        if (m_TerrainHeightInput != null && m_TerrainHeightInput.isFocused) return true;
        if (rotate)
        {
            m_Home_CameraMoveCtrl?.ApplyBuildModeMouseRotation(ReadBuildCameraLookInput());
            return true;
        }
        Vector2 screen = IsGamepadActive ? GetScreenCenter() : ReadUiScreenPosition();
        if (!IsGamepadActive && EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) return true;
        if (m_MainCamera == null || !m_TerrainApplier.RaycastTerrain(m_MainCamera.ScreenPointToRay(screen), out RaycastHit hit))
        {
            if (m_TerrainPreviewObject != null) m_TerrainPreviewObject.SetActive(false);
            if (m_TerrainCostBubble != null) m_TerrainCostBubble.gameObject.SetActive(false);
            m_TerrainStatus.text = TerrainText("地面を指してください", "Point at the ground", "请指向地面", "Наведите на землю", "지면을 가리키세요");
            m_TerrainQuote = null; return true;
        }
        bool apply = WasInteractPressedThisFrame();
        if (m_TerrainPickingHeight)
        {
            m_TerrainStatus.text = TerrainText("取得する地面を選んでください", "Choose ground to sample", "请选择要获取高度的地面", "Выберите участок земли", "높이를 가져올 지면을 선택하세요");
            if (apply)
            {
                m_TerrainHeightSlider.SetValueWithoutNotify(Mathf.Clamp(m_TerrainApplier.transform.InverseTransformPoint(hit.point).magnitude - m_TerrainApplier.TerrainDeformation.BaseRadius, 0f, 6f) * 10f);
                m_TerrainPickingHeight = false; RefreshTerrainValues();
                ArmTerrainInputRelease(); RefreshTerrainInputHint();
            }
            return true;
        }
        Vector3 direction = m_TerrainApplier.transform.InverseTransformPoint(hit.point).normalized;
        float height = m_TerrainHeightSlider.value * 0.1f, radius = m_TerrainRadiusSlider.value;
        bool hadQuote = m_TerrainQuote != null;
        bool stale = hadQuote && m_TerrainQuote.Revision != m_TerrainApplier.TerrainRevision;
        bool refresh = !hadQuote || stale || !m_TerrainQuote.IsValid ||
            Vector3.Angle(direction, m_TerrainLastDirection) > 0.025f || height != m_TerrainLastHeight || radius != m_TerrainLastRadius;
        if (refresh)
        {
            m_TerrainQuote = m_TerrainApplier.QuoteFlatten(hit.point, radius, height);
            m_TerrainLastDirection = direction; m_TerrainLastHeight = height; m_TerrainLastRadius = radius;
            UpdateTerrainPreview();
        }
        int balance = SaveManager.Instance != null ? SaveManager.Instance.TerrainChipBalance : 0;
        m_TerrainStatus.text = !m_TerrainQuote.IsValid ? m_TerrainQuote.Error :
            string.Format(TerrainText("今回 {0:N0} チップ / 所持 {1:N0}\n変更する土の量 {2:F1} m³", "Cost {0:N0} / Balance {1:N0}\nEarth moved {2:F1} m³", "费用 {0:N0} / 持有 {1:N0}\n土方量 {2:F1} m³", "Цена {0:N0} / Баланс {1:N0}\nОбъём {2:F1} м³", "비용 {0:N0} / 보유 {1:N0}\n토량 {2:F1} m³"), m_TerrainQuote.Cost, balance, m_TerrainQuote.Volume);
        m_TerrainStatus.color = !m_TerrainQuote.IsValid || balance < m_TerrainQuote.Cost ? new Color(1f, 0.35f, 0.25f) : RetroUiFactory.TextNormal;
        if (m_TerrainQuote.IsValid) ShowTerrainCostAtGround(screen);
        else if (m_TerrainCostBubble != null) m_TerrainCostBubble.gameObject.SetActive(false);
        if (Time.unscaledTime < m_TerrainErrorUntil) m_TerrainStatus.text = m_TerrainApplier.TerrainEditingError;
        if (apply && hadQuote && m_TerrainQuote.IsValid && !stale) ApplyTerrainFromUiAsync().Forget();
        return true;
    }

    void ShowTerrainCostAtGround(Vector2 screen)
    {
        if (m_TerrainCostBubble == null || !(m_TerrainCostBubble.transform.parent is RectTransform parent)) return;
        Canvas canvas = null;
        for (Transform current = parent; current != null; current = current.parent)
            if (current.TryGetComponent(out canvas)) break;
        Camera camera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, screen + Vector2.up * 30f, camera, out Vector2 local)) return;
        Vector2 half = m_TerrainCostBubble.rectTransform.sizeDelta * 0.5f;
        local.x = Mathf.Clamp(local.x, parent.rect.xMin + half.x, parent.rect.xMax - half.x);
        local.y = Mathf.Clamp(local.y, parent.rect.yMin + half.y, parent.rect.yMax - half.y);
        m_TerrainCostBubble.rectTransform.localPosition = new Vector3(local.x, local.y, 0f);
        m_TerrainCostHint.text = string.Format(TerrainText("{0:N0} チップ", "{0:N0} chips", "{0:N0} 筹码", "{0:N0} фишек", "{0:N0} 칩"), m_TerrainQuote.Cost);
        m_TerrainCostHint.color = m_TerrainStatus.color;
        m_TerrainCostBubble.gameObject.SetActive(true);
    }

    async UniTaskVoid ApplyTerrainFromUiAsync()
    {
        if (m_TerrainApplying || m_TerrainQuote == null) return;
        m_TerrainApplying = true;
        if (m_TerrainSampleButton != null) m_TerrainSampleButton.interactable = false;
        try
        {
            bool ok = await m_TerrainApplier.ApplyFlattenAsync(m_TerrainQuote, this.GetCancellationTokenOnDestroy());
            ApplyChipsHeldUI();
            if (!ok && m_TerrainStatus != null)
            { m_TerrainStatus.text = m_TerrainApplier.TerrainEditingError; m_TerrainErrorUntil = Time.unscaledTime + 3f; }
        }
        catch (OperationCanceledException) { }
        finally
        {
            m_TerrainApplying = false; m_TerrainQuote = null;
            if (m_TerrainSampleButton != null) m_TerrainSampleButton.interactable = true;
            ArmTerrainInputRelease();
            if (m_TerrainCloseRequested) CloseTerrainEditing();
        }
    }

    void UpdateTerrainPreview()
    {
        if (m_TerrainQuote == null || m_TerrainQuote.Radii == null) return;
        if (m_TerrainPreviewObject == null)
        {
            m_TerrainPreviewObject = new GameObject("TerrainFlattenPreview", typeof(MeshFilter), typeof(MeshRenderer));
            m_TerrainPreviewObject.hideFlags = HideFlags.DontSave;
            m_TerrainPreviewObject.layer = 2;
            m_TerrainPreviewObject.transform.SetParent(m_TerrainApplier.transform, false);
            m_TerrainPreviewMesh = new Mesh { name = "整地プレビュー", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            m_TerrainPreviewMaterial = new Material(Resources.Load<Shader>("TerrainFlattenPreview"));
            if (m_TerrainPreviewObject.TryGetComponent<MeshFilter>(out var filter)) filter.sharedMesh = m_TerrainPreviewMesh;
            if (m_TerrainPreviewObject.TryGetComponent<MeshRenderer>(out var renderer)) { renderer.sharedMaterial = m_TerrainPreviewMaterial; renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; }
            var ring = new GameObject("BrushBoundary"); ring.transform.SetParent(m_TerrainPreviewObject.transform, false);
            m_TerrainBrushRing = ring.AddComponent<LineRenderer>();
            m_TerrainBrushRing.sharedMaterial = m_TerrainPreviewMaterial; m_TerrainBrushRing.useWorldSpace = false;
            m_TerrainBrushRing.loop = true; m_TerrainBrushRing.positionCount = 96; m_TerrainBrushRing.widthMultiplier = 0.06f;
        }
        m_TerrainPreviewObject.SetActive(true);
        var model = m_TerrainApplier.TerrainDeformation;
        var vertices = new List<Vector3>(); var triangles = new List<int>();
        var changed = new HashSet<int>(m_TerrainQuote.Changed);
        int res = model.Resolution;
        for (int face = 0; face < 6; face++)
        for (int y = 0; y < res - 1; y++)
        for (int x = 0; x < res - 1; x++)
        {
            int a = face * res * res + y * res + x, b = a + 1, c = a + res, d = c + 1;
            if (!changed.Contains(a) && !changed.Contains(b) && !changed.Contains(c) && !changed.Contains(d)) continue;
            int start = vertices.Count;
            vertices.Add(model.Vertex(a, m_TerrainQuote)); vertices.Add(model.Vertex(b, m_TerrainQuote));
            vertices.Add(model.Vertex(c, m_TerrainQuote)); vertices.Add(model.Vertex(d, m_TerrainQuote));
            triangles.AddRange(new[] { start, start + 1, start + 2, start + 1, start + 3, start + 2 });
        }
        m_TerrainPreviewMesh.Clear(); m_TerrainPreviewMesh.SetVertices(vertices); m_TerrainPreviewMesh.SetTriangles(triangles, 0);
        m_TerrainPreviewMaterial.color = m_TerrainQuote.IsValid ? new Color(0.35f, 1f, 0.65f, 0.25f) : new Color(1f, 0.25f, 0.15f, 0.3f);
        Vector3 normal = m_TerrainQuote.LocalDirection;
        Vector3 tangent = Vector3.Cross(normal, Mathf.Abs(normal.y) > 0.9f ? Vector3.right : Vector3.up).normalized;
        Vector3 bitangent = Vector3.Cross(normal, tangent);
        float angle = m_TerrainQuote.BrushRadius / model.BaseRadius;
        for (int i = 0; i < 96; i++)
        {
            float phase = i * Mathf.PI * 2f / 96f;
            Vector3 d = normal * Mathf.Cos(angle) + (tangent * Mathf.Cos(phase) + bitangent * Mathf.Sin(phase)) * Mathf.Sin(angle);
            m_TerrainBrushRing.SetPosition(i, d * (model.SampleRadius(d) + 0.05f));
        }
    }

    public void CloseTerrainEditing()
    {
        if (!m_TerrainActive) return;
        if (m_TerrainApplying) { m_TerrainCloseRequested = true; return; }
        m_TerrainActive = false; m_TerrainPickingHeight = false; m_TerrainQuote = null;
        if (m_TerrainPanel != null) m_TerrainPanel.gameObject.SetActive(false);
        if (m_TerrainCostBubble != null) m_TerrainCostBubble.gameObject.SetActive(false);
        if (m_TerrainPreviewObject != null) m_TerrainPreviewObject.SetActive(false);
        SetTerrainControlsFocused(false);
        if (m_TerrainEventSystem != null) m_TerrainEventSystem.sendNavigationEvents = m_TerrainPreviousNavigationEvents;
        m_TerrainEventSystem = null;
        onBuildMode = false;
        m_IsBuildRightClickRotating = false;
        if (m_Home_CameraMoveCtrl != null) m_Home_CameraMoveCtrl.BuildModeActive = false;
        Cursor.lockState = CursorLockMode.None; Cursor.visible = true;
    }

    void DisposeTerrainEditingUi()
    {
        CloseTerrainEditing();
        if (m_TerrainPreviewObject != null) Destroy(m_TerrainPreviewObject);
        if (m_TerrainPreviewMesh != null) Destroy(m_TerrainPreviewMesh);
        if (m_TerrainPreviewMaterial != null) Destroy(m_TerrainPreviewMaterial);
        if (m_TerrainCostBubble != null) Destroy(m_TerrainCostBubble.gameObject);
    }
}

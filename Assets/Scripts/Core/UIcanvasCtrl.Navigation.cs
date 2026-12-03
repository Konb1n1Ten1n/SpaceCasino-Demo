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
    void HandleUiNavigationInput()
    {
        // サービス画面は独自ナビで決定するため、標準Submitとの二重実行を防ぐ。
        if (m_IsShowShopDialogue || m_IsShowMiningDialogue || m_IsSessionHudDialogOpen ||
            IsBuildInventoryHudVisible || IsInventoryHudModalOpen)
            UpdateSettingNativeNavigationSuppression(EventSystem.current, true);
        if (ConsumeServiceOpeningInput()) return;
        if (HasCasinoRoundResult && WasNavigationInteractPressedThisFrame() && ConsumeCasinoResultCommand())
        {
            ResetUiNavigationRepeatState();
            m_GamepadAnimatedSubmitTarget = null;
            return;
        }
        HandleMultiplayerHudPointerDismiss();
        ScrollSideHudDetails();
        EventSystem eventSystem = EventSystem.current;
        if (onBuildMode)
        {
            // Build placement owns A/Submit for confirming the world position and B/Cancel for cancellation.
            // Keep the visible CancelPanel available to the mouse, but never leave it gamepad-selected.
            ResetUiNavigationRepeatState();
            m_GamepadAnimatedSubmitTarget = null;
            ClearNavigationHover();
            if (eventSystem != null && eventSystem.currentSelectedGameObject != null)
                eventSystem.SetSelectedGameObject(null);

            return;
        }

        if (m_ChinchiroGamepadShortcutConsumedThisFrame)
        {
            ResetUiNavigationRepeatState();
            return;
        }

        // 設定画面のドロップダウン（解像度・スクリーンモード）展開中は、独自ナビゲーション処理を止めて
        // Unity標準のEventSystemナビゲーションに委譲する。TMP_Dropdownは展開時に項目Toggle同士へ
        // 自動でExplicitナビゲーションを設定済みのため、sendNavigationEventsを有効に戻すだけで
        // ネイティブの上下移動・決定・キャンセルがそのまま機能する。
        if (IsAnySettingDropdownExpanded())
        {
            ResetUiNavigationRepeatState();
            if (eventSystem != null)
                eventSystem.sendNavigationEvents = true;
            // 展開中の選択項目に SettingItemHighlight を追従表示する（Unity標準ナビゲーションが
            // 選択している項目を毎フレーム追いかける）
            FollowSettingDropdownItemHighlight(eventSystem);
            m_SettingDropdownItemHighlightActive = true;
            return;
        }

        // カタログ内のdropdownはTMP標準ナビゲーションへ委譲する。
        // 独自Build/Shopナビゲーションを同時に通すと、上下1回が2行分進む。
        if (IsInventoryHudDropdownExpanded)
        {
            ResetUiNavigationRepeatState();
            if (eventSystem != null)
                eventSystem.sendNavigationEvents = true;
            return;
        }

        if (m_SettingDropdownItemHighlightActive)
        {
            // ドロップダウンが閉じたので、項目追従用の一時的な最前面表示を解除して通常表示に戻す
            EndSettingDropdownItemHighlight();
            m_SettingDropdownItemHighlightActive = false;
        }

        SettingNavigationContext settingContext = null;
        LanguageNavigationContext languageContext = null;
        bool settingNavigationActive = eventSystem != null && TryGetActiveSettingNavigationContext(out settingContext);
        bool languageNavigationActive = eventSystem != null && TryGetActiveLanguageNavigationContext(out languageContext);
        UpdateSettingNativeNavigationSuppression(eventSystem,
            settingNavigationActive || languageNavigationActive ||
            m_RabbitModal != null && m_RabbitModal.gameObject.activeInHierarchy || m_IsShowShopDialogue ||
            m_IsShowMiningDialogue || m_IsSessionHudDialogOpen ||
            IsBuildInventoryHudVisible || IsInventoryHudModalOpen ||
            (m_IsGameMenuVisible && !IsGameplayMenuUiActive));

        if (!CanProcessUiNavigation())
        {
            ResetUiNavigationRepeatState();
            ResetSettingNavigationState();
            ResetLanguageNavigationState();
            ClearNavigationHover();
            m_GamepadAnimatedSubmitTarget = null;
            m_WaitForStartMenuNavigationRelease = false;
            return;
        }

        if (eventSystem == null)
            return;

        // キーボードで矢印キー/WASDが実際に押されているフレームのみ、ゲームパッドと同様に
        // デフォルト選択を割り当てる。マウスのみで操作している間は選択状態を作らない。
        bool keyboardNavigationRequested = !IsGamepadActive &&
            (ReadUiNavigationRaw(m_UiNavigateAction, true) != Vector2.zero ||
             ReadUiNavigationRaw(m_UiSecondaryNavigateAction, false) != Vector2.zero);

        // 実際にゲームパッド/キーボードのナビゲーション入力があったフレームだけ、
        // 設定画面ハイライトの抑制を解除する。
        if (IsGamepadActive || keyboardNavigationRequested)
            m_SuppressSettingRegionHighlightUntilNavigation = false;

        if ((IsGamepadActive || keyboardNavigationRequested) && !settingNavigationActive && !languageNavigationActive)
        {
            bool assignedDefaultSelection = EnsureDefaultNavigationSelectionForActiveScope(eventSystem);
            if (assignedDefaultSelection && IsStartSceneMenuNavigationActive())
                m_WaitForStartMenuNavigationRelease = true;
        }
        else if (!IsStartSceneMenuNavigationActive())
        {
            m_WaitForStartMenuNavigationRelease = false;
        }

        if (settingNavigationActive)
        {
            ResetLanguageNavigationState();
            EnsureSettingNavigationState(settingContext);
            HandleSettingRightStickScroll(settingContext);
        }
        else if (languageNavigationActive)
        {
            ResetSettingNavigationState();
            EnsureLanguageNavigationState(languageContext);
            HandleLanguageRightStickScroll(languageContext, eventSystem);
        }
        else
        {
            ResetSettingNavigationState();
            ResetLanguageNavigationState();
            ScrollDialogueAndQuestDetails();
        }

        if (TryCompleteGamepadAnimatedSubmit(eventSystem))
        {
            RememberCurrentSelection(eventSystem);
            return;
        }

        if (TryHandleUiTabNavigation(eventSystem))
        {
            RememberCurrentSelection(eventSystem);
            return;
        }

        if (TryHandlePlayCardRuleDecisionShortcut(eventSystem) || TryHandlePlayCardBetDecisionShortcut(eventSystem) || TryHandleShopPurchaseShortcut())
        {
            RememberCurrentSelection(eventSystem);
            return;
        }

        Vector2 primaryRaw = ReadUiNavigationRaw(m_UiNavigateAction, true);
        Vector2 primaryDirection = DigitalizeNavigationInput(primaryRaw);
        bool useSecondaryNavigation = false;
        Vector2 direction = primaryDirection;

        if (m_WaitForStartMenuNavigationRelease && IsStartSceneMenuNavigationActive())
        {
            if (direction == Vector2.zero)
                m_WaitForStartMenuNavigationRelease = false;
            else
            {
                RememberCurrentSelection(eventSystem);
                return;
            }
        }

        if (direction == Vector2.zero)
        {
            m_LastUiNavigationDirection = Vector2.zero;
            m_LastUiNavigationWasSecondary = false;

            if (WasNavigationInteractPressedThisFrame())
                HandleNavigationInteractPressed(eventSystem);

            if (WasControllerButtonPressedThisFrame(ControllerButtonRole.West))
                TryShowSelectedMiningDetail(eventSystem);

            if (WasCancelPressedThisFrame())
                TriggerSelectedCancel(eventSystem);

            RememberCurrentSelection(eventSystem);
            return;
        }

        if (direction != m_LastUiNavigationDirection || useSecondaryNavigation != m_LastUiNavigationWasSecondary)
        {
            m_NextUiNavigationTime = 0f;
            m_LastUiNavigationDirection = direction;
            m_LastUiNavigationWasSecondary = useSecondaryNavigation;
        }

        if (Time.unscaledTime < m_NextUiNavigationTime)
        {
            if (WasNavigationInteractPressedThisFrame())
                HandleNavigationInteractPressed(eventSystem);

            if (WasControllerButtonPressedThisFrame(ControllerButtonRole.West))
                TryShowSelectedMiningDetail(eventSystem);

            if (WasCancelPressedThisFrame())
                TriggerSelectedCancel(eventSystem);

            RememberCurrentSelection(eventSystem);
            return;
        }

        bool adjustedPlayCardNpcCount = TryAdjustPlayCardRuleNpcCountWithController(direction, eventSystem);
        bool adjustedPlayCardBetAmount = false;
        if (adjustedPlayCardNpcCount)
        {
            m_LastUiInputUsesPointer = false;
            m_NextUiNavigationTime = Time.unscaledTime + (m_NextUiNavigationTime <= 0f ? m_UiNavigationRepeatDelay : m_UiNavigationRepeatInterval);
        }
        else if (TryAdjustPlayCardBetAmountWithController(direction))
        {
            adjustedPlayCardBetAmount = true;
            m_LastUiInputUsesPointer = false;
            m_NextUiNavigationTime = Time.unscaledTime + (m_NextUiNavigationTime <= 0f ? m_UiNavigationRepeatDelay : m_UiNavigationRepeatInterval);
        }
        else if (TryMoveUiSelection(direction, eventSystem, useSecondaryNavigation))
        {
            m_LastUiInputUsesPointer = false;
            m_NextUiNavigationTime = Time.unscaledTime + (m_NextUiNavigationTime <= 0f ? m_UiNavigationRepeatDelay : m_UiNavigationRepeatInterval);
        }

        if (!adjustedPlayCardNpcCount && !adjustedPlayCardBetAmount && WasNavigationInteractPressedThisFrame())
            HandleNavigationInteractPressed(eventSystem);

        if (WasControllerButtonPressedThisFrame(ControllerButtonRole.West))
            TryShowSelectedMiningDetail(eventSystem);

        if (WasCancelPressedThisFrame())
            TriggerSelectedCancel(eventSystem);

        RememberCurrentSelection(eventSystem);
    }

    bool TryAdjustPlayCardBetAmountWithController(Vector2 direction)
    {
        if (!IsCasinoPlaying || !IsGamepadActive)
            return false;

        if (direction == Vector2.zero ||
            Mathf.Abs(direction.x) < Mathf.Abs(direction.y) ||
            Mathf.Abs(direction.x) < UI_NAVIGATE_MIN_COMPONENT)
        {
            return false;
        }

        if (!TryGetVisiblePlayCardBetAmountInput(out var shared))
        {
            return false;
        }

        string rawText = shared.NumFieldPanel.TMP.text;
        int current = 0;
        int.TryParse(string.IsNullOrWhiteSpace(rawText) ? "0" : rawText.Replace(",", ""), out current);

        int max = GetCasinoBetAmountUpperLimit();
        int step = GetCasinoBetAmountAdjustmentStep();
        int delta = direction.x > 0f ? step : -step;
        int next = Mathf.Clamp(current + delta, 1, max);

        shared.NumFieldPanel.TMP.text = next.ToString();
        return true;
    }

    /// <summary>
    /// ゲームパッドでベット額を増減するときの上限。
    /// チンチロは所持チップの5分の1などの上限があり、所持全額まで入力できてしまうと
    /// 画面に出ている額と実際に確定する額が食い違う（決定時に黙って切り詰められる）。
    /// チンチロのベット中はその上限を使い、それ以外は従来どおり所持チップを上限にする。
    /// </summary>
    int GetCasinoBetAmountUpperLimit()
    {
        if (m_ChinchiroBetLimitDisplay == ChinchiroBetLimitDisplay.Amount &&
            m_ChinchiroBetLimitAmount > 0 &&
            Chinchiro?.Root != null && Chinchiro.Root.activeInHierarchy)
        {
            return m_ChinchiroBetLimitAmount;
        }

        return m_PlayerData != null ? Mathf.Max(1, m_PlayerData.StarChip) : int.MaxValue;
    }

    bool TryHandleUiTabNavigation(EventSystem eventSystem)
    {
        if (IsGamepadActive || m_UiTabAction == null || !m_UiTabAction.WasPressedThisFrame())
            return false;

        if (IsGameplayMenuHomeVisible &&
            m_GameplayMenuAction != null && m_GameplayMenuAction.WasPressedThisFrame())
            return false;

        List<GameObject> targets = BuildActiveNavigationTargets();
        if (targets.Count == 0)
            return false;

        bool shiftHeld = Keyboard.current != null &&
            (Keyboard.current.leftShiftKey.isPressed || Keyboard.current.rightShiftKey.isPressed);
        int step = shiftHeld ? -1 : 1;

        GameObject current = eventSystem.currentSelectedGameObject;
        int currentIndex = targets.IndexOf(current);
        int nextIndex = currentIndex < 0 ? 0 : (currentIndex + step + targets.Count) % targets.Count;

        SetNavigationSelectedGameObject(eventSystem, targets[nextIndex]);
        return true;
    }

    bool TryAdjustPlayCardRuleNpcCountWithController(Vector2 direction, EventSystem eventSystem)
    {
        if (!IsCasinoPlaying || !IsGamepadActive)
            return false;

        if (direction == Vector2.zero ||
            Mathf.Abs(direction.x) < Mathf.Abs(direction.y) ||
            Mathf.Abs(direction.x) < UI_NAVIGATE_MIN_COMPONENT)
        {
            return false;
        }

        ModelUICameraCtrl model = CameraManager.Instance != null ? CameraManager.Instance.ModelUICameraCtrl : null;
        if (model == null || model.PlayCard == null || !IsRendererGroupVisible(model.PlayCard.RuleGroup))
            return false;

        GameObject npcTarget = GetPlayCardRuleNpcCountTarget(model);
        if (npcTarget == null || eventSystem != null && eventSystem.currentSelectedGameObject != null &&
            eventSystem.currentSelectedGameObject != npcTarget)
            return false;

        model.NPCCountAdjustment(direction.x > 0f);
        if (eventSystem != null && eventSystem.currentSelectedGameObject == null)
            SetNavigationSelectedGameObject(eventSystem, npcTarget);
        return true;
    }

    bool IsPlayCardBetAmountInputVisible()
    {
        return TryGetVisiblePlayCardBetAmountInput(out _);
    }

    bool TryGetVisiblePlayCardBetAmountInput(out ModelUICameraCtrl.PlayCardUI.SharedGameUI shared)
    {
        shared = CameraManager.Instance?.ModelUICameraCtrl?.PlayCard?.SharedUI;
        return shared != null &&
               shared.NumFieldPanel != null &&
               shared.NumFieldPanel.TMP != null &&
               IsRendererGroupVisible(shared.InputNumGroup);
    }

    int GetCasinoBetAmountAdjustmentStep()
    {
        Gamepad pad = Gamepad.current;
        if (pad == null)
            return 1;

        if (pad.leftTrigger.ReadValue() > 0.5f)
            return 10000;
        if (pad.leftShoulder.isPressed)
            return 1000;
        if (pad.rightTrigger.ReadValue() > 0.5f)
            return 100;
        if (pad.rightShoulder.isPressed)
            return 10;

        return 1;
    }

    bool WasCasinoBetAdjustmentModifierPressedThisFrame()
    {
        Gamepad pad = Gamepad.current;
        if (pad == null)
            return false;

        if (pad.buttonSouth.wasPressedThisFrame)
            return false;

        return pad.rightShoulder.wasPressedThisFrame ||
               pad.rightTrigger.wasPressedThisFrame ||
               pad.leftShoulder.wasPressedThisFrame ||
               pad.leftTrigger.wasPressedThisFrame;
    }

    bool ShouldBlockPlayCardBettingRoundTriggerSubmitThisFrame()
    {
        if (!IsPlayCardPokerBettingRoundActive())
            return false;

        return WasExactGamepadButtonPressedThisFrame(ControllerButtonRole.RightTrigger) ||
               WasExactGamepadButtonPressedThisFrame(ControllerButtonRole.LeftTrigger);
    }

    bool IsPlayCardPokerBettingRoundActive()
    {
        if (!IsCasinoPlaying || !IsGamepadActive || IsPlayCardBetAmountInputVisible())
            return false;

        ModelUICameraCtrl.PlayCardUI.Porker poker = CameraManager.Instance?.ModelUICameraCtrl?.PlayCard?.PokerGroup;
        return poker != null && IsRendererGroupVisible(poker.BettingRoundGroup);
    }

    bool IsPlayCardPokerBettingShortcutPressedThisFrame()
    {
        if (!IsPlayCardPokerBettingRoundActive())
            return false;

        ModelUICameraCtrl.PlayCardUI.Porker poker = CameraManager.Instance?.ModelUICameraCtrl?.PlayCard?.PokerGroup;
        if (poker == null)
            return false;

        return (IsPokerActionPanelAvailable(poker.FoldPanel) && WasExactGamepadButtonPressedThisFrame(ControllerButtonRole.Cancel)) ||
               (IsPokerActionPanelAvailable(poker.CheckPanel) && WasExactGamepadButtonPressedThisFrame(ControllerButtonRole.Submit)) ||
               (IsPokerActionPanelAvailable(poker.BetPanel) && WasExactGamepadButtonPressedThisFrame(ControllerButtonRole.RightShoulder)) ||
               (IsPokerActionPanelAvailable(poker.CallPanel) && WasExactGamepadButtonPressedThisFrame(ControllerButtonRole.West)) ||
               (IsPokerActionPanelAvailable(poker.RaisePanel) && WasExactGamepadButtonPressedThisFrame(ControllerButtonRole.North));
    }

    bool IsPokerActionPanelAvailable(GameObject panel)
    {
        if (panel == null || !panel.activeInHierarchy)
            return false;

        Selectable selectable = panel.GetComponentInChildren<Selectable>(true);
        return selectable == null || selectable.IsInteractable();
    }

    bool WasExactGamepadButtonPressedThisFrame(ControllerButtonRole role)
    {
        Gamepad pad = Gamepad.current;

        switch (role)
        {
            case ControllerButtonRole.Submit:
                return (pad != null && pad.buttonSouth.wasPressedThisFrame) ||
                       WasExactControllerButtonPressedThisFrame(role);
            case ControllerButtonRole.Cancel:
                return (pad != null && pad.buttonEast.wasPressedThisFrame) ||
                       WasExactControllerButtonPressedThisFrame(role);
            case ControllerButtonRole.West:
                return (pad != null && pad.buttonWest.wasPressedThisFrame) ||
                       WasExactControllerButtonPressedThisFrame(role);
            case ControllerButtonRole.North:
                return (pad != null && pad.buttonNorth.wasPressedThisFrame) ||
                       WasExactControllerButtonPressedThisFrame(role);
            case ControllerButtonRole.RightShoulder:
                return (pad != null && pad.rightShoulder.wasPressedThisFrame) ||
                       WasExactControllerButtonPressedThisFrame(role);
            case ControllerButtonRole.RightTrigger:
                return (pad != null && pad.rightTrigger.wasPressedThisFrame) ||
                       WasExactControllerButtonPressedThisFrame(role);
            case ControllerButtonRole.LeftTrigger:
                return (pad != null && pad.leftTrigger.wasPressedThisFrame) ||
                       WasExactControllerButtonPressedThisFrame(role);
            default:
                return false;
        }
    }

    bool WasExactControllerButtonPressedThisFrame(ControllerButtonRole role)
    {
        for (int i = 0; i < InputSystem.devices.Count; i++)
        {
            InputDevice device = InputSystem.devices[i];
            if (!IsGameControllerLikeDevice(device) || device is Gamepad)
                continue;

            for (int j = 0; j < device.allControls.Count; j++)
            {
                if (device.allControls[j] is ButtonControl button &&
                    button.wasPressedThisFrame &&
                    IsExactControllerButtonForPlayCardShortcut(button, role))
                {
                    return true;
                }
            }
        }

        return false;
    }

    bool IsExactControllerButtonForPlayCardShortcut(ButtonControl button, ControllerButtonRole role)
    {
        switch (role)
        {
            case ControllerButtonRole.Submit:
                return HasControlUsage(button, "Submit") ||
                       HasControlUsage(button, "PrimaryAction") ||
                       IsNamedLike(button, "buttonSouth", "a", "cross", "button0", "button1");
            case ControllerButtonRole.Cancel:
                return HasControlUsage(button, "Cancel") ||
                       HasControlUsage(button, "Back") ||
                       IsNamedLike(button, "buttonEast", "b", "circle", "button1", "button2");
            case ControllerButtonRole.West:
                return HasControlUsage(button, "SecondaryAction") ||
                       IsNamedLike(button, "buttonWest", "x", "square", "button2", "button3");
            case ControllerButtonRole.North:
                return IsNamedLike(button, "buttonNorth", "y", "triangle", "button3", "button4");
            case ControllerButtonRole.RightShoulder:
                return IsNamedLike(button, "rightShoulder", "right shoulder", "right bumper", "rb", "r1", "button5", "button6");
            case ControllerButtonRole.RightTrigger:
                return HasControlUsage(button, "PrimaryTrigger") ||
                       IsNamedLike(button, "rightTrigger", "right trigger", "rt", "r2", "button7", "button8");
            case ControllerButtonRole.LeftTrigger:
                return HasControlUsage(button, "SecondaryTrigger") ||
                       IsNamedLike(button, "leftTrigger", "left trigger", "lt", "l2", "button6", "button7");
            default:
                return false;
        }
    }

    void HandleSettingRightStickScroll(SettingNavigationContext context)
    {
        if (context == null)
            return;

        Vector2 raw = ReadControllerVectorFallback(false);
        if (raw.sqrMagnitude < m_UiNavigationDeadzone * m_UiNavigationDeadzone)
        {
            m_SettingRightStickScrollActive = false;
            return;
        }

        ScrollRect scrollRect = FindSettingScrollRect(context);
        if (scrollRect == null || !scrollRect.gameObject.activeInHierarchy)
        {
            m_SettingRightStickScrollActive = false;
            return;
        }

        float delta = m_SettingRightStickScrollSpeed * Time.unscaledDeltaTime;
        bool hasScrollInput = false;

        if (scrollRect.vertical && Mathf.Abs(raw.y) >= UI_NAVIGATE_MIN_COMPONENT)
        {
            hasScrollInput = true;
            float next = Mathf.Clamp01(scrollRect.verticalNormalizedPosition + raw.y * delta);
            if (!Mathf.Approximately(next, scrollRect.verticalNormalizedPosition))
                scrollRect.verticalNormalizedPosition = next;
        }

        if (scrollRect.horizontal && Mathf.Abs(raw.x) >= UI_NAVIGATE_MIN_COMPONENT)
        {
            hasScrollInput = true;
            float next = Mathf.Clamp01(scrollRect.horizontalNormalizedPosition + raw.x * delta);
            if (!Mathf.Approximately(next, scrollRect.horizontalNormalizedPosition))
                scrollRect.horizontalNormalizedPosition = next;
        }

        if (!hasScrollInput)
            return;

        m_SettingRightStickScrollActive = true;
        m_SettingAutoScrollTween?.Kill();
        m_SettingAutoScrollTween = null;
        HideSettingRegionHighlight(context.ItemHighlight);
        scrollRect.velocity = Vector2.zero;
    }

    bool IsScrollRectTarget(ScrollRect scrollRect, GameObject target)
    {
        if (scrollRect == null || target == null)
            return false;

        Transform content = scrollRect.content != null ? scrollRect.content : scrollRect.transform;
        return IsSameOrChild(target.transform, content);
    }

    GameObject FindBestVisibleScrollTarget(List<GameObject> targets, ScrollRect scrollRect)
    {
        return FindBestScrollTarget(targets, scrollRect, false);
    }

    GameObject FindBestFullyVisibleScrollTarget(List<GameObject> targets, ScrollRect scrollRect)
    {
        return FindBestScrollTarget(targets, scrollRect, true);
    }

    GameObject FindBestScrollTarget(List<GameObject> targets, ScrollRect scrollRect, bool requireFullyVisible)
    {
        if (targets == null || scrollRect == null)
            return null;

        RectTransform viewport = scrollRect.viewport != null ? scrollRect.viewport : scrollRect.transform as RectTransform;
        if (viewport == null)
            return null;

        Rect viewportRect = viewport.rect;
        Vector2 viewportCenter = viewportRect.center;
        GameObject best = null;
        float bestDistance = float.MaxValue;

        for (int i = 0; i < targets.Count; i++)
        {
            GameObject target = targets[i];
            RectTransform rect = target != null ? target.transform as RectTransform : null;
            if (rect == null || !target.activeInHierarchy || !IsScrollRectTarget(scrollRect, target))
                continue;

            if (!TryGetRectBoundsInSpace(rect, viewport, out Rect localBounds))
                continue;

            if (requireFullyVisible)
            {
                if (!IsRectFullyInside(localBounds, viewportRect))
                    continue;
            }
            else if (!localBounds.Overlaps(viewportRect))
            {
                continue;
            }

            float distance = (localBounds.center - viewportCenter).sqrMagnitude;
            if (distance < bestDistance)
            {
                best = target;
                bestDistance = distance;
            }
        }

        return best;
    }

    bool IsScrollTargetVisible(GameObject target, ScrollRect scrollRect)
    {
        RectTransform rect = target != null ? target.transform as RectTransform : null;
        RectTransform viewport = scrollRect != null
            ? (scrollRect.viewport != null ? scrollRect.viewport : scrollRect.transform as RectTransform)
            : null;

        return rect != null &&
               viewport != null &&
               TryGetRectBoundsInSpace(rect, viewport, out Rect localBounds) &&
               localBounds.Overlaps(viewport.rect);
    }

    bool IsScrollTargetFullyVisible(GameObject target, ScrollRect scrollRect)
    {
        RectTransform rect = target != null ? target.transform as RectTransform : null;
        RectTransform viewport = scrollRect != null
            ? (scrollRect.viewport != null ? scrollRect.viewport : scrollRect.transform as RectTransform)
            : null;

        return rect != null &&
               viewport != null &&
               TryGetRectBoundsInSpace(rect, viewport, out Rect localBounds) &&
               IsRectFullyInside(localBounds, viewport.rect);
    }

    bool IsRectFullyInside(Rect inner, Rect outer)
    {
        const float EPSILON = 0.5f;
        return inner.xMin >= outer.xMin - EPSILON &&
               inner.xMax <= outer.xMax + EPSILON &&
               inner.yMin >= outer.yMin - EPSILON &&
               inner.yMax <= outer.yMax + EPSILON;
    }

    bool TryGetRectBoundsInSpace(RectTransform rect, RectTransform space, out Rect bounds)
    {
        bounds = new Rect();
        if (rect == null || space == null)
            return false;

        Vector3[] corners = new Vector3[4];
        rect.GetWorldCorners(corners);

        Vector2 min = new Vector2(float.MaxValue, float.MaxValue);
        Vector2 max = new Vector2(float.MinValue, float.MinValue);
        for (int i = 0; i < corners.Length; i++)
        {
            Vector2 local = space.InverseTransformPoint(corners[i]);
            min = Vector2.Min(min, local);
            max = Vector2.Max(max, local);
        }

        bounds = Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        return true;
    }

    ScrollRect FindSettingScrollRect(SettingNavigationContext context)
    {
        if (context == null)
            return null;

        GameObject selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
        if (selected != null && IsSettingNavigationObjectInScope(context, selected))
        {
            ScrollRect selectedScroll = selected.GetComponentInParent<ScrollRect>();
            if (IsUsableScrollRect(selectedScroll))
                return selectedScroll;
        }

        RectTransform regionRoot = GetSettingRegionRect(context, m_SelectedSettingRegion);
        ScrollRect regionScroll = FindUsableScrollRect(regionRoot);
        if (regionScroll != null)
            return regionScroll;

        RectTransform contentRoot = GetActiveSettingElementGroup(context);
        ScrollRect contentScroll = FindUsableScrollRect(contentRoot);
        if (contentScroll != null)
            return contentScroll;

        return FindUsableScrollRect(context.Root);
    }

    ScrollRect FindUsableScrollRect(Transform root)
    {
        if (root == null)
            return null;

        ScrollRect ownScroll = root.GetComponent<ScrollRect>();
        if (IsUsableScrollRect(ownScroll))
            return ownScroll;

        ScrollRect parentScroll = root.GetComponentInParent<ScrollRect>();
        if (IsUsableScrollRect(parentScroll))
            return parentScroll;

        ScrollRect[] childScrolls = root.GetComponentsInChildren<ScrollRect>(false);
        for (int i = 0; i < childScrolls.Length; i++)
        {
            if (IsUsableScrollRect(childScrolls[i]))
                return childScrolls[i];
        }

        return null;
    }

    bool IsUsableScrollRect(ScrollRect scrollRect)
    {
        return scrollRect != null &&
               scrollRect.gameObject.activeInHierarchy &&
               scrollRect.content != null &&
               (scrollRect.vertical || scrollRect.horizontal);
    }

    bool CanProcessUiNavigation()
    {
        if (m_UiNavigateAction == null)
            return false;

        // ⚠️ スロット選択画面が開いているあいだは独自ナビゲーションを止めること。
        //    「惑星へ降り立つ」のボタンは GameStartButton しか呼ばず背後の StartDialogue を
        //    畳まない（「友達と降り立つ」も畳み終わるまでは同じ状態が続く）。
        //    譲らないと BuildActiveNavigationTargets がタイトルの5ボタンを返し、
        //    EnsureDefaultNavigationSelectionForActiveScope がモーダルの後ろへ
        //    フォーカスを移してしまう（ゲームパッド接続中は毎フレーム奪われる）。
        //    画面内の移動は SaveSlotSelectCtrl.ApplyExplicitNavigation が張った
        //    明示ナビゲーションと EventSystem のネイティブナビゲーションが担う。
        if (m_IsSaveSlotSelectOpen)
            return false;

        if (m_IsMovingToPlanet)
            return false;

        if (m_IsRadialMenuVisible)
            return false;

        if (m_Home_CameraMoveCtrl != null && m_Home_CameraMoveCtrl.IsRadialMenuHoldActive)
            return false;

        Casino_CameraMoveCtrl casinoCamera = CameraManager.Instance?.Casino_MainCameraCtrl;
        if (casinoCamera != null && casinoCamera.IsRadialMenuHoldActive)
            return false;

        if (IsRouletteHybridNavigationExclusive())
            return false;

        return IsAnyNavigableUiVisible() || m_RabbitModal != null && m_RabbitModal.gameObject.activeInHierarchy;
    }

    bool IsRouletteHybridNavigationExclusive()
    {
        return RouletteCtrl.ActiveInstance != null &&
               RouletteCtrl.ActiveInstance.IsBetPhaseHybridNavigationActive;
    }

    void UpdateSettingNativeNavigationSuppression(EventSystem eventSystem, bool suppress)
    {
        if (!suppress)
        {
            RestoreSettingNativeNavigationSuppression();
            return;
        }

        if (eventSystem == null)
            return;

        if (m_SettingNavigationEventsSuppressed && m_SettingSuppressedEventSystem == eventSystem)
        {
            eventSystem.sendNavigationEvents = false;
            return;
        }

        RestoreSettingNativeNavigationSuppression();
        m_SettingSuppressedEventSystem = eventSystem;
        m_PreviousSendNavigationEvents = eventSystem.sendNavigationEvents;
        eventSystem.sendNavigationEvents = false;
        m_SettingNavigationEventsSuppressed = true;
    }

    void RestoreSettingNativeNavigationSuppression()
    {
        if (!m_SettingNavigationEventsSuppressed)
            return;

        if (m_SettingSuppressedEventSystem != null)
            m_SettingSuppressedEventSystem.sendNavigationEvents = m_PreviousSendNavigationEvents;

        m_SettingSuppressedEventSystem = null;
        m_SettingNavigationEventsSuppressed = false;
    }

    /// <summary>
    /// 設定画面の解像度・スクリーンモードのドロップダウン（タイトル画面側・インゲーム側の両方）が
    /// 展開中（TMP_Dropdown.IsExpanded）かどうかを判定する。
    /// </summary>
    bool IsAnySettingDropdownExpanded()
    {
        if (StartScene.Resolution != null && StartScene.Resolution.IsExpanded)
            return true;
        if (StartScene.ScreenMode != null && StartScene.ScreenMode.IsExpanded)
            return true;
        if (Fixed.SettingSet?.Resolution != null && Fixed.SettingSet.Resolution.IsExpanded)
            return true;
        if (Fixed.SettingSet?.ScreenMode != null && Fixed.SettingSet.ScreenMode.IsExpanded)
            return true;

        return false;
    }

    /// <summary>
    /// ドロップダウン展開中、Unity標準ナビゲーションが選択している項目に
    /// SettingItemHighlight を追従表示する。ドロップダウンのリストは閉じる際に破棄されるため、
    /// 共有の SettingItemHighlight を再ペアレントせず、その複製をリストの Content 配下に生成する。
    /// これによりマスク（Viewport のステンシル Mask）でクリップされ、項目テキストの背面に描画され、
    /// リストと一緒に破棄される（道連れ破棄の心配がない）。選択項目がビューポート外なら
    /// ScrollRect を即時スクロールして常にハイライトが見えるようにする。
    /// </summary>
    void FollowSettingDropdownItemHighlight(EventSystem eventSystem)
    {
        if (eventSystem == null)
            return;
        if (!TryGetActiveSettingNavigationContext(out SettingNavigationContext context) || context.ItemHighlight == null)
        {
            DestroySettingDropdownHighlightClone();
            return;
        }
        if (!ShouldShowControllerNavigationHighlights())
        {
            DestroySettingDropdownHighlightClone();
            return;
        }

        GameObject selected = eventSystem.currentSelectedGameObject;
        // 対象はドロップダウンの項目（Toggle）のみ。閉じるフェード中は選択がドロップダウン本体へ
        // 戻る（Toggleでない）ため、その間は複製を維持したまま何もしない。
        if (selected == null || !selected.TryGetComponent<Toggle>(out _))
            return;

        RectTransform itemRect = selected.transform as RectTransform;
        RectTransform content = itemRect != null ? itemRect.parent as RectTransform : null;
        if (itemRect == null || content == null)
            return;

        RectTransform clone = EnsureSettingDropdownHighlightClone(context.ItemHighlight, content);
        if (clone == null)
            return;

        // 選択項目がビューポート外なら、ドロップダウンの ScrollRect を即時スクロールして常に可視にする
        ScrollRect scrollRect = selected.GetComponentInParent<ScrollRect>();
        if (scrollRect != null && scrollRect.content != null &&
            TryGetContentAnchoredPositionToReveal(scrollRect, itemRect, out Vector2 revealPos))
        {
            scrollRect.StopMovement();
            scrollRect.content.anchoredPosition = revealPos;
        }

        // 選択項目に複製を即時オーバーレイ（同じ Content 配下なのでローカル値をそのままコピー）
        clone.anchorMin = itemRect.anchorMin;
        clone.anchorMax = itemRect.anchorMax;
        clone.pivot = itemRect.pivot;
        clone.anchoredPosition = itemRect.anchoredPosition;
        clone.sizeDelta = itemRect.sizeDelta;
        if (!clone.gameObject.activeSelf)
            clone.gameObject.SetActive(true);
    }

    /// <summary>
    /// ドロップダウン展開中の項目追従用に、SettingItemHighlight の複製をリストの Content 配下へ生成する。
    /// 既存の複製が同じ Content 配下に有効なら使い回す。別リスト由来の残骸は破棄して作り直す。
    /// </summary>
    RectTransform EnsureSettingDropdownHighlightClone(RectTransform source, RectTransform content)
    {
        if (source == null || content == null)
            return null;

        // 既存の複製が有効で、同じ Content 配下ならそのまま使う
        if (m_SettingDropdownHighlightClone != null && m_SettingDropdownHighlightClone.parent == content)
            return m_SettingDropdownHighlightClone;

        DestroySettingDropdownHighlightClone();

        GameObject cloneObj = Instantiate(source.gameObject, content, false);
        cloneObj.name = "SettingDropdownItemHighlight(Clone)";
        RectTransform clone = cloneObj.transform as RectTransform;
        if (clone == null)
        {
            Destroy(cloneObj);
            return null;
        }

        clone.localScale = Vector3.one;
        clone.localRotation = Quaternion.identity;
        // 項目テキスト・チェックマークの背面に描画する
        clone.SetAsFirstSibling();

        // ネスト Canvas はステンシル Mask のクリップを壊すため除去する
        if (clone.TryGetComponent<Canvas>(out Canvas nestedCanvas))
            Destroy(nestedCanvas);
        if (clone.TryGetComponent<GraphicRaycaster>(out GraphicRaycaster raycaster))
            Destroy(raycaster);

        // 項目のクリックを奪わないようレイキャストを無効化する
        Graphic[] graphics = clone.GetComponentsInChildren<Graphic>(true);
        for (int i = 0; i < graphics.Length; i++)
            graphics[i].raycastTarget = false;

        clone.gameObject.SetActive(true);
        m_SettingDropdownHighlightClone = clone;
        return clone;
    }

    /// <summary>
    /// ドロップダウン項目追従用に生成した複製ハイライトを破棄する。
    /// リストと一緒に既に破棄済み（Unity的にnull）の場合は参照をクリアするだけ。
    /// </summary>
    void DestroySettingDropdownHighlightClone()
    {
        if (m_SettingDropdownHighlightClone != null)
            Destroy(m_SettingDropdownHighlightClone.gameObject);
        m_SettingDropdownHighlightClone = null;
    }

    /// <summary>
    /// ドロップダウンが閉じた際に、項目追従用の複製ハイライトを後始末する。
    /// </summary>
    void EndSettingDropdownItemHighlight()
    {
        DestroySettingDropdownHighlightClone();
    }

    bool IsAnyNavigableUiVisible()
    {
        if (IsInventoryHudModalOpen || IsBuildInventoryHudVisible)
            return true;
        if (StartScene.StartDialogue != null && StartScene.StartDialogue.gameObject.activeInHierarchy)
            return true;
        if (StartScene.SettingDialogue != null && StartScene.SettingDialogue.gameObject.activeInHierarchy)
            return true;
        if (StartScene.LanguageDialogue != null && StartScene.LanguageDialogue.gameObject.activeInHierarchy)
            return true;
        if (Fixed.SettingSet?.MenuParentGroup != null && Fixed.SettingSet.MenuParentGroup.gameObject.activeInHierarchy)
            return true;
        if (m_IsGameMenuVisible && HasGameMenuUi && m_GameMenu.MenuRootGroup.gameObject.activeInHierarchy)
            return true;
        if (m_IsTravelConfirmVisible && m_GameMenu.TravelConfirmGroup != null &&
            m_GameMenu.TravelConfirmGroup.gameObject.activeInHierarchy)
            return true;
        if (m_IsSessionCloseConfirmVisible && m_GameMenu.SessionCloseConfirmGroup != null &&
            m_GameMenu.SessionCloseConfirmGroup.gameObject.activeInHierarchy)
            return true;
        if (m_IsNpcTalking && m_NpcDialogueGroup.DialogueParent != null && m_NpcDialogueGroup.DialogueParent.gameObject.activeInHierarchy)
            return true;
        if (IsContextMenuVisible && m_BuildContextMenu != null && m_BuildContextMenu.gameObject.activeInHierarchy)
            return true;
        if (m_IsShowBuildDialogue && m_BuildGroup.BuildDialogueParent != null && m_BuildGroup.BuildDialogueParent.gameObject.activeInHierarchy)
            return true;
        if (m_IsShowMiningDialogue && m_MiningGroup.MiningDialogueParent != null && m_MiningGroup.MiningDialogueParent.gameObject.activeInHierarchy)
            return true;
        if (m_IsShowShopDialogue && m_ShopGroup.ShopDialogueParent != null && m_ShopGroup.ShopDialogueParent.gameObject.activeInHierarchy)
            return true;
        if (m_IsSessionHudDialogOpen && m_MultiplayerDialogPanel != null &&
            m_MultiplayerDialogPanel.gameObject.activeInHierarchy)
            return true;
        if (IsCasinoPlaying && HasActiveCasinoNavigationTargets())
            return true;
        if (IsFixedCancelSetVisible())
            return true;
        return false;
    }

    Vector2 DigitalizeNavigationInput(Vector2 raw)
    {
        if (raw.sqrMagnitude < m_UiNavigationDeadzone * m_UiNavigationDeadzone)
            return Vector2.zero;

        if (Mathf.Abs(raw.x) >= Mathf.Abs(raw.y))
            return Mathf.Abs(raw.x) < UI_NAVIGATE_MIN_COMPONENT ? Vector2.zero : new Vector2(Mathf.Sign(raw.x), 0f);

        return Mathf.Abs(raw.y) < UI_NAVIGATE_MIN_COMPONENT ? Vector2.zero : new Vector2(0f, Mathf.Sign(raw.y));
    }

    bool TryMoveUiSelection(Vector2 direction, EventSystem eventSystem, bool secondaryNavigation)
    {
        if (eventSystem == null)
            return false;

        var sideLayout = m_IsShowShopDialogue ? m_ShopSideLayout : m_IsShowMiningDialogue ? m_MiningSideLayout : null;
        if (sideLayout != null && Mathf.Abs(direction.y) > Mathf.Abs(direction.x) &&
            sideLayout.TryMoveListSelection(eventSystem.currentSelectedGameObject, direction.y, out var nextRow))
        {
            SetNavigationSelectedGameObject(eventSystem, nextRow);
            RememberCurrentSelection(eventSystem);
            return true;
        }

        if (TryGetActiveSettingNavigationContext(out _))
            return TryMoveSettingSelection(direction, secondaryNavigation, eventSystem);

        // レトロ設定レイアウト：スライダー選択中の左右入力は選択移動ではなく値調整にする
        if (GetActiveRetroSettingsRoot() != null &&
            Mathf.Abs(direction.x) > 0f &&
            TryAdjustRetroSettingsSlider(eventSystem, direction.x))
        {
            return true;
        }

        if (TryGetActiveLanguageNavigationContext(out _))
            return TryMoveLanguageSelection(direction, eventSystem);

        if (IsContextMenuVisible)
            return TryMoveContextMenuSelection(direction, eventSystem);

        List<GameObject> targets = BuildActiveNavigationTargets();
        if (targets.Count == 0)
            return false;

        GameObject currentObject = eventSystem.currentSelectedGameObject;
        if (!IsNavigationTargetInList(currentObject, targets))
        {
            RestoreLastSelectionForActiveScope(eventSystem);
            currentObject = eventSystem.currentSelectedGameObject;
        }

        if (!IsNavigationTargetInList(currentObject, targets))
            currentObject = targets[0];

        if (currentObject == null)
            return false;

        GameObject next = FindNavigationTargetInDirection(currentObject, direction, targets);
        if (next == null)
            next = currentObject;

        if (next == null || !next.activeInHierarchy)
            return false;

        SetNavigationSelectedGameObject(eventSystem, next);
        RememberCurrentSelection(eventSystem);
        return true;
    }

    Selectable FindSelectableInDirection(Selectable current, Vector2 direction)
    {
        if (current == null)
            return null;

        if (direction.x > 0f)
            return current.FindSelectableOnRight();
        if (direction.x < 0f)
            return current.FindSelectableOnLeft();
        if (direction.y > 0f)
            return current.FindSelectableOnUp();
        if (direction.y < 0f)
            return current.FindSelectableOnDown();

        return null;
    }

    GameObject FindFirstNavigationTargetInActiveScope()
    {
        List<GameObject> targets = BuildActiveNavigationTargets();
        if (targets.Count > 0)
            return targets[0];

        return null;
    }

    List<GameObject> BuildActiveNavigationTargets()
    {
        if (!m_NavigationTargetsDirty && !IsCasinoPlaying)
            return m_CachedNavigationTargets;

        List<GameObject> targets = m_CachedNavigationTargets;
        targets.Clear();

        // ⚠️ ニュースの詳細ウィンドウは全ての判定より前に置くこと。
        //    これはタイトル画面の最前面に出るモーダルで、設定・言語のスコープより後ろに置くと、
        //    前面の窓を見ているのに背後の画面へ入力が流れる。
        if (IsTitleNewsDetailVisible)
        {
            AddTitleNewsDetailNavigationTargets(targets);
            if (targets.Count > 0)
                return CompleteNavigationTargetCache();
        }

        if (AddInventoryHudPriorityNavigationTargets(targets))
            return CompleteNavigationTargetCache();

        if (TryGetActiveSettingNavigationContext(out SettingNavigationContext settingContext))
        {
            AddSettingNavigationTargets(settingContext, targets);
            return CompleteNavigationTargetCache();
        }

        // レトロ設定レイアウト：設定画面（インゲーム／タイトル共通）は汎用空間ナビで扱う
        if (GetActiveRetroSettingsRoot() != null)
        {
            AddRetroSettingsNavigationTargets(targets);
            if (targets.Count > 0)
                return CompleteNavigationTargetCache();
        }

        // 出発確認窓・セッション終了確認窓はメニューホームの上に重なるモーダルのため最優先
        if (m_IsTravelConfirmVisible)
        {
            AddTravelConfirmNavigationTargets(targets);
            if (targets.Count > 0)
                return CompleteNavigationTargetCache();
        }

        if (m_IsSessionCloseConfirmVisible)
        {
            AddSessionCloseConfirmNavigationTargets(targets);
            if (targets.Count > 0)
                return CompleteNavigationTargetCache();
        }

        // ページ（ショップ/労働部屋）表示中は、既存のショップ／採掘スコープへ譲る
        if (m_IsGameMenuVisible && !IsGameplayMenuUiActive)
        {
            AddGameMenuNavigationTargets(targets);
            if (targets.Count > 0)
                return CompleteNavigationTargetCache();
        }

        if (m_IsNpcTalking)
        {
            if (m_RabbitModal != null)
            {
                foreach (var button in m_RabbitModal.Buttons)
                    if (button != null && button.gameObject.activeInHierarchy && button.interactable) targets.Add(button.gameObject);
                return CompleteNavigationTargetCache();
            }
            AddNpcDialogueNavigationTargets(targets);
            if (targets.Count > 0)
                return CompleteNavigationTargetCache();
        }

        if (IsContextMenuVisible)
        {
            AddContextMenuNavigationTargets(targets);
            if (targets.Count > 0)
                return CompleteNavigationTargetCache();
        }

        if (m_IsShowBuildDialogue)
        {
            AddBuildDialogueNavigationTargets(targets);
            if (targets.Count > 0)
                return CompleteNavigationTargetCache();
        }

        if (m_IsShowMiningDialogue)
        {
            AddMiningDialogueNavigationTargets(targets);
            if (targets.Count > 0)
                return CompleteNavigationTargetCache();
        }

        if (m_IsShowShopDialogue)
        {
            AddShopDialogueNavigationTargets(targets);
            if (targets.Count > 0)
                return CompleteNavigationTargetCache();
        }

        if (m_IsSessionHudDialogOpen && m_MultiplayerDialogPanel != null)
        {
            AddSelectableTargets(m_MultiplayerDialogPanel, targets);
            AddEventTriggerTargets(m_MultiplayerDialogPanel, targets);
            if (targets.Count > 0)
                return CompleteNavigationTargetCache();
        }

        if (StartScene.StartDialogue != null && StartScene.StartDialogue.gameObject.activeInHierarchy)
        {
            if (StartScene.Buttons != null)
            {
                for (int i = 0; i < StartScene.Buttons.Length; i++)
                {
                    GameObject target = null;
                    if (StartScene.Buttons[i] != null)
                    {
                        if (StartScene.Buttons[i].EvtTrigger != null)
                            target = StartScene.Buttons[i].EvtTrigger.gameObject;
                        else if (StartScene.Buttons[i].Img != null)
                            target = StartScene.Buttons[i].Img.gameObject;
                    }
                    AddUniqueNavigationTarget(targets, target, true);
                }
            }

            // タイトルの5項目の後ろに、右下のニュース見出しと「すべて既読」を足す
            AddTitleNewsNavigationTargets(targets);
            return CompleteNavigationTargetCache();
        }

        if (StartScene.LanguageDialogue != null && StartScene.LanguageDialogue.gameObject.activeInHierarchy)
        {
            if (StartScene.LanguageScrollRect != null && StartScene.LanguageScrollRect.content != null)
                AddEventTriggerTargets(StartScene.LanguageScrollRect.content, targets);
            AddButtonTarget(targets, StartScene.LanguageCloseButton, false);
            return CompleteNavigationTargetCache();
        }

        if (IsCasinoPlaying)
        {
            AddCasinoNavigationTargets(targets);
            if (targets.Count > 0)
                return CompleteNavigationTargetCache();
        }

        AddMockBHudNavigationTargets(targets);
        AddFixedCancelNavigationTarget(targets);
        if (targets.Count > 0)
            return CompleteNavigationTargetCache();

        Transform scopeRoot = GetActiveNavigationScopeRoot();
        if (scopeRoot != null)
        {
            AddSelectableTargets(scopeRoot, targets);
            AddEventTriggerTargets(scopeRoot, targets);
        }

        return CompleteNavigationTargetCache();
    }

    List<GameObject> CompleteNavigationTargetCache()
    {
        m_NavigationTargetsDirty = false;
        return m_CachedNavigationTargets;
    }

    void InvalidateNavigationTargetCache()
    {
        m_NavigationTargetsDirty = true;
    }

    bool HasActiveCasinoNavigationTargets()
    {
        if (!IsCasinoPlaying)
            return false;

        var targets = new List<GameObject>();
        AddCasinoNavigationTargets(targets);
        return targets.Count > 0;
    }

    void AddNpcDialogueNavigationTargets(List<GameObject> targets)
    {
        if (m_NpcDialogueGroup.DialogueParent == null || !m_NpcDialogueGroup.DialogueParent.gameObject.activeInHierarchy)
            return;

        if (m_IsWaitingChoiceInput)
        {
            if (m_NpcDialogueGroup.ChoiceButtons == null)
                return;

            for (int i = 0; i < m_NpcDialogueGroup.ChoiceButtons.Length; i++)
                AddButtonTarget(targets, m_NpcDialogueGroup.ChoiceButtons[i], false);
            return;
        }

        AddButtonTarget(targets, m_NpcDialogueGroup.NextButton, false);
    }

    void AddContextMenuNavigationTargets(List<GameObject> targets)
    {
        if (m_BuildContextMenu == null || !m_BuildContextMenu.gameObject.activeInHierarchy)
            return;

        // This menu is driven by TryMoveContextMenuSelection.  Leaving the
        // buttons on Automatic navigation makes EventSystem move once and this
        // controller move a second time for a single stick/D-pad input.
        ConfigureContextMenuManualNavigation();
        AddButtonTarget(targets, m_ContextMoveButton, false);
        AddButtonTarget(targets, m_ContextCollectButton, false);
        AddButtonTarget(targets, m_ContextDeleteButton, false);
    }

    List<GameObject> GetContextMenuNavigationTargets()
    {
        var targets = new List<GameObject>(3);
        AddContextMenuNavigationTargets(targets);
        return targets;
    }

    void ConfigureContextMenuManualNavigation()
    {
        DisableSelectableNavigation(m_ContextMoveButton);
        DisableSelectableNavigation(m_ContextCollectButton);
        DisableSelectableNavigation(m_ContextDeleteButton);
    }

    bool TryMoveContextMenuSelection(Vector2 direction, EventSystem eventSystem)
    {
        if (eventSystem == null)
            return false;

        List<GameObject> targets = GetContextMenuNavigationTargets();
        if (targets.Count == 0)
            return false;

        GameObject current = eventSystem.currentSelectedGameObject;
        int currentIndex = targets.IndexOf(current);
        if (currentIndex < 0)
        {
            SetNavigationSelectedGameObject(eventSystem, targets[0]);
            RememberCurrentSelection(eventSystem);
            return true;
        }

        if (Mathf.Abs(direction.y) < UI_NAVIGATE_MIN_COMPONENT)
            return true;

        int nextIndex = Mathf.Clamp(currentIndex + (direction.y > 0f ? -1 : 1), 0, targets.Count - 1);
        if (nextIndex != currentIndex)
            SetNavigationSelectedGameObject(eventSystem, targets[nextIndex]);

        RememberCurrentSelection(eventSystem);
        return true;
    }

    void FocusContextMenuDefaultTarget()
    {
        if (!IsGamepadActive || EventSystem.current == null)
            return;

        List<GameObject> targets = GetContextMenuNavigationTargets();
        if (targets.Count == 0)
            return;

        SetNavigationSelectedGameObject(EventSystem.current, targets[0]);
        RememberCurrentSelection(EventSystem.current);
    }

    void ClearContextMenuNavigationSelection()
    {
        EventSystem eventSystem = EventSystem.current;
        if (eventSystem == null || m_BuildContextMenu == null)
            return;

        GameObject selected = eventSystem.currentSelectedGameObject;
        if (selected == null || !IsSameOrChild(selected.transform, m_BuildContextMenu))
            return;

        ClearNavigationHover();
        eventSystem.SetSelectedGameObject(null);
    }

    void AddBuildDialogueNavigationTargets(List<GameObject> targets)
    {
        if (m_BuildGroup.BuildDialogueParent == null || !m_BuildGroup.BuildDialogueParent.gameObject.activeInHierarchy)
            return;

        if (m_BuildIcons != null)
        {
            for (int i = 0; i < m_BuildIcons.Length; i++)
            {
                BuildIconCtrl icon = m_BuildIcons[i];
                if (icon == null || icon.GetBuildObjectData() == null)
                    continue;

                AddUniqueNavigationTarget(targets, icon.gameObject, true);
            }
        }

        AddButtonTarget(targets, m_BuildGroup.UpButton, false);
        AddButtonTarget(targets, m_BuildGroup.DownButton, false);
        AddButtonTarget(targets, m_BuildGroup.InventorySortButton, false);
        AddButtonTarget(targets, m_TerrainMenuButton, false);
    }

    void AddMiningDialogueNavigationTargets(List<GameObject> targets)
    {
        if (m_MiningGroup.MiningDialogueParent == null || !m_MiningGroup.MiningDialogueParent.gameObject.activeInHierarchy)
            return;

        if (m_MineStatusList != null)
        {
            for (int i = 0; i < m_MineStatusList.Count; i++)
            {
                MineStatusCtrl ctrl = m_MineStatusList[i];
                if (ctrl == null)
                    continue;

                AddUniqueNavigationTarget(targets, ctrl.gameObject, true);
                AddSelectableTargets(ctrl.transform, targets);
            }
        }

        AddMiningUpgradeButtonTargets(targets);
        AddSelectableTargets(m_MiningGroup.MiningDialogueParent, targets);
    }

    void AddMiningUpgradeButtonTargets(List<GameObject> targets)
    {
        AddButtonTarget(targets, FindButtonForText(m_MiningGroup.BuySpeedUpTMP), false);
        AddButtonTarget(targets, FindButtonForText(m_MiningGroup.BuyAutomaticTMP), false);
    }

    Button FindButtonForText(TextMeshProUGUI label)
    {
        return label != null ? label.GetComponentInParent<Button>(true) : null;
    }

    void AddShopDialogueNavigationTargets(List<GameObject> targets)
    {
        if (m_ShopGroup.ShopDialogueParent == null || !m_ShopGroup.ShopDialogueParent.gameObject.activeInHierarchy)
            return;

        IReadOnlyList<ShopIconCtrl> shopIcons = m_ShopSideLayout != null
            ? m_ShopSideLayout.RuntimeShopRows
            : System.Array.Empty<ShopIconCtrl>();
        for (int i = 0; i < shopIcons.Count; i++)
        {
            ShopIconCtrl icon = shopIcons[i];
            if (icon == null || !icon.gameObject.activeInHierarchy || icon.ReturnBOD() == null)
                continue;

            AddUniqueNavigationTarget(targets, icon.gameObject, true);
        }

        AddSelectableTargets(m_ShopGroup.ShopDialogueParent, targets);

        if (IsGamepadActive)
        {
            ResolveShopPurchaseButtonReferences();
            if (m_ShopGroup.PurchaseButton != null)
                targets.RemoveAll(target => target == m_ShopGroup.PurchaseButton.gameObject);
        }
    }

    bool TryHandleShopPurchaseShortcut()
    {
        if (Time.frameCount == m_ServiceOpenedFrame) return false;
        if (!IsGamepadActive || !m_IsShowShopDialogue ||
            m_ShopGroup.ProductDetailsParent == null ||
            !m_ShopGroup.ProductDetailsParent.gameObject.activeInHierarchy)
        {
            return false;
        }

        if (!WasExactGamepadButtonPressedThisFrame(ControllerButtonRole.RightTrigger) &&
            !WasExactGamepadButtonPressedThisFrame(ControllerButtonRole.LeftTrigger))
        {
            return false;
        }

        ResolveShopPurchaseButtonReferences();
        if (m_ShopGroup.PurchaseButton != null && !m_ShopGroup.PurchaseButton.IsInteractable())
            return true;

        SelectBuyButton();
        return true;
    }

    bool TryHandlePlayCardRuleDecisionShortcut(EventSystem eventSystem)
    {
        if (!IsGamepadActive || !TryGetPlayCardRuleDecisionTarget(out GameObject target))
            return false;

        if (!WasExactGamepadButtonPressedThisFrame(ControllerButtonRole.RightTrigger) &&
            !WasExactGamepadButtonPressedThisFrame(ControllerButtonRole.LeftTrigger))
        {
            return false;
        }

        GameObject previous = eventSystem != null ? eventSystem.currentSelectedGameObject : null;
        SetNavigationSelectedGameObject(eventSystem, target);
        bool submitted = TriggerSelectedSubmit(eventSystem);
        if (!submitted && previous != null && previous.activeInHierarchy)
            SetNavigationSelectedGameObject(eventSystem, previous);

        return submitted;
    }

    /// <summary>
    /// ベット額入力画面で、上下ナビゲーションを経由せず A=決定・B=キャンセル を直接実行する。
    /// </summary>
    bool TryHandlePlayCardBetDecisionShortcut(EventSystem eventSystem)
    {
        if (!IsGamepadActive || !TryGetVisiblePlayCardBetAmountInput(out var shared))
            return false;

        bool wantsDecision = WasNavigationInteractPressedThisFrame();
        bool wantsCancel = !wantsDecision && WasCancelPressedThisFrame();
        if (!wantsDecision && !wantsCancel)
            return false;

        GameObject target = wantsDecision ? shared.DecisionButton : shared.BetCancelButton;
        if (target == null || !target.activeInHierarchy)
            return false;

        GameObject previous = eventSystem != null ? eventSystem.currentSelectedGameObject : null;
        SetNavigationSelectedGameObject(eventSystem, target);
        bool submitted = TriggerSelectedSubmit(eventSystem);
        if (!submitted && previous != null && previous.activeInHierarchy)
            SetNavigationSelectedGameObject(eventSystem, previous);

        return submitted;
    }

    bool TryGetPlayCardRuleDecisionTarget(out GameObject target)
    {
        target = null;
        if (!IsCasinoPlaying)
            return false;

        ModelUICameraCtrl.PlayCardUI playCard = CameraManager.Instance?.ModelUICameraCtrl?.PlayCard;
        if (playCard == null || !IsRendererGroupVisible(playCard.RuleGroup) ||
            playCard.RuleDecision == null || !playCard.RuleDecision.activeInHierarchy)
        {
            return false;
        }

        target = playCard.RuleDecision;
        return true;
    }

    void AddCasinoNavigationTargets(List<GameObject> targets)
    {
        if (HasCasinoRoundResult && m_RoundResult.Game != SpaceCasino.Casino.Result.CasinoGameKind.Slot)
        {
            AddButtonTarget(targets, m_RoundResultView.ReplayButton, false);
            AddButtonTarget(targets, m_RoundResultView.LeaveButton, false);
            if (targets.Count > 0) return;
        }
        // 待機ロビーは他のカジノUIより先に見る。ここが空だとゲームパッドでは
        // 「今すぐ開始」「準備完了」を選択できず、カーソルも出ないため卓が始められない
        AddTableLobbyTargets(targets);
        if (targets.Count > 0)
            return;

        ModelUICameraCtrl model = CameraManager.Instance != null ? CameraManager.Instance.ModelUICameraCtrl : null;
        if (model != null)
        {
            AddCasinoInputTargets(model, targets);
            if (targets.Count > 0)
                return;
        }

        AddCasinoChinchiroTargets(targets);
        if (targets.Count > 0)
            return;

        if (model == null)
        {
            AddFixedCasinoCancelTarget(targets);
            return;
        }

        AddCasinoEndNextTargets(model, targets);
        if (targets.Count > 0)
            return;

        AddCasinoRuleTargets(model, targets);
        if (targets.Count > 0)
            return;

        AddCasinoFirstMenuTargets(model, targets);
        if (targets.Count > 0)
            return;

        AddCasinoPokerTargets(model, targets);
        if (targets.Count > 0)
            return;

        AddCasinoBaccaratTargets(model, targets);
        if (targets.Count > 0)
            return;

        AddCasinoBlackjackTargets(model, targets);
        if (targets.Count > 0)
            return;

        AddCasinoSlotTargets(model, targets);
        if (targets.Count > 0)
            return;

        AddCasinoRouletteTargets(model, targets);
        AddFixedCasinoCancelTarget(targets);
    }

    /// <summary>
    /// マルチプレイ卓の待機ロビーのボタンをゲームパッドの選択対象に加える。
    /// 表示中のボタン（オーナーなら開始、非オーナーなら準備完了）だけを対象にする。
    /// </summary>
    void AddTableLobbyTargets(List<GameObject> targets)
    {
        if (m_TableLobbyGroup == null || !m_TableLobbyGroup.gameObject.activeInHierarchy ||
            m_TableLobbyGroup.alpha <= 0.01f)
            return;

        if (m_TableLobbyStartButton != null && m_TableLobbyStartButton.gameObject.activeInHierarchy &&
            m_TableLobbyStartButton.interactable)
            targets.Add(m_TableLobbyStartButton.gameObject);

        if (m_TableLobbyReadyButton != null && m_TableLobbyReadyButton.gameObject.activeInHierarchy &&
            m_TableLobbyReadyButton.interactable)
            targets.Add(m_TableLobbyReadyButton.gameObject);
    }

    void AddCasinoInputTargets(ModelUICameraCtrl model, List<GameObject> targets)
    {
        var shared = model.PlayCard?.SharedUI;
        if (shared == null || !IsRendererGroupVisible(shared.InputNumGroup))
            return;

        if (!IsGamepadActive)
        {
            AddSelectableTargets(shared.InputNumParent, targets);
            AddEventTriggerTargets(shared.InputNumParent, targets);
        }
        AddCasinoEventTarget(targets, shared.DecisionButton);
        AddCasinoEventTarget(targets, shared.BetCancelButton);
        SortNavigationTargetsTopToBottom(targets);
    }

    void AddCasinoChinchiroTargets(List<GameObject> targets)
    {
        if (Chinchiro?.Root == null || !Chinchiro.Root.activeInHierarchy)
            return;

        if (Chinchiro.RollConfirmPanel != null && Chinchiro.RollConfirmPanel.activeInHierarchy)
        {
            AddButtonTarget(targets, Chinchiro.RollConfirmButton, false);
            return;
        }

        if (IsRendererGroupVisible(Chinchiro.EndNextParent))
        {
            AddCasinoEventTarget(targets, Chinchiro.ReplayTrigger != null ? Chinchiro.ReplayTrigger.gameObject : null);
            AddCasinoEventTarget(targets, Chinchiro.ExitTrigger != null ? Chinchiro.ExitTrigger.gameObject : null);
            SortNavigationTargetsLeftToRight(targets);
        }
    }

    void AddCasinoEndNextTargets(ModelUICameraCtrl model, List<GameObject> targets)
    {
        var shared = model.PlayCard?.SharedUI;
        if (shared == null || !IsRendererGroupVisible(shared.EndNextParent))
            return;

        AddCasinoEventTarget(targets, shared.NextGamePanel);
        AddCasinoEventTarget(targets, shared.EndGamePanel);
        SortNavigationTargetsLeftToRight(targets);
    }

    void AddCasinoRuleTargets(ModelUICameraCtrl model, List<GameObject> targets)
    {
        var playCard = model.PlayCard;
        if (playCard == null || !IsRendererGroupVisible(playCard.RuleGroup))
            return;

        AddUniqueNavigationTarget(targets, GetPlayCardRuleNpcCountTarget(model), true);
        AddCasinoEventTarget(targets, playCard.RuleDecision);
        AddUniqueNavigationTarget(targets, m_GameCasinoView?.RuleToggleTarget, true);
    }

    void AddCasinoFirstMenuTargets(ModelUICameraCtrl model, List<GameObject> targets)
    {
        var first = model.PlayCard?.PlayingCard_FirstMenuGroup;
        if (first == null || !IsRendererGroupVisible(first.FirstMenuGroup))
            return;

        AddCasinoEventTarget(targets, first.PorkerPanelSet);
        AddCasinoEventTarget(targets, first.BaccaratPanelSet);
        AddCasinoEventTarget(targets, first.BlackjackPanelSet);
        SortNavigationTargetsTopToBottom(targets);
    }

    void AddCasinoPokerTargets(ModelUICameraCtrl model, List<GameObject> targets)
    {
        var poker = model.PlayCard?.PokerGroup;
        if (poker == null || !IsRendererGroupVisible(poker.BettingRoundGroup))
            return;

        AddCasinoEventTarget(targets, poker.FoldPanel);
        AddCasinoEventTarget(targets, poker.CheckPanel);
        AddCasinoEventTarget(targets, poker.BetPanel);
        AddCasinoEventTarget(targets, poker.CallPanel);
        AddCasinoEventTarget(targets, poker.RaisePanel);
        SortNavigationTargetsTopToBottom(targets);
    }

    void AddCasinoBaccaratTargets(ModelUICameraCtrl model, List<GameObject> targets)
    {
        var baccarat = model.PlayCard?.BaccaratGroup;
        if (baccarat == null || !IsRendererGroupVisible(baccarat.BettingAreaParentGroup))
            return;

        AddCasinoEventTarget(targets, baccarat.BettingPlayer);
        AddCasinoEventTarget(targets, baccarat.BettingBanker);
        AddCasinoEventTarget(targets, baccarat.BettingTie);
        AddCasinoEventTarget(targets, baccarat.PlayerPair);
        AddCasinoEventTarget(targets, baccarat.BakerPair);
        AddCasinoEventTarget(targets, baccarat.BetConfirmObj);
    }

    void AddCasinoBlackjackTargets(ModelUICameraCtrl model, List<GameObject> targets)
    {
        var blackjack = model.PlayCard?.BlackjackGroup;
        if (blackjack == null)
            return;

        if (IsRendererGroupVisible(blackjack.InsuranceGroup))
        {
            AddCasinoEventTarget(targets, blackjack.InsuranceYes != null ? blackjack.InsuranceYes.gameObject : null);
            AddCasinoEventTarget(targets, blackjack.InsuranceNo != null ? blackjack.InsuranceNo.gameObject : null);
            SortNavigationTargetsLeftToRight(targets);
            return;
        }

        if (!IsRendererGroupVisible(blackjack.ActionButtonGroup))
            return;

        AddCasinoEventTarget(targets, blackjack.HitPanel);
        AddCasinoEventTarget(targets, blackjack.StandPanel);
        AddCasinoEventTarget(targets, blackjack.DoublePanel);
        AddCasinoEventTarget(targets, blackjack.SplitPanel);
        AddCasinoEventTarget(targets, blackjack.SurrenderPanel);
        SortNavigationTargetsTopToBottom(targets);
    }

    void AddCasinoSlotTargets(ModelUICameraCtrl model, List<GameObject> targets)
    {
        bool slotResult = HasCasinoRoundResult && m_RoundResult.Game == SpaceCasino.Casino.Result.CasinoGameKind.Slot;
        var slot = model.Slot;
        if (slot == null || slot.SlotRoot == null || !slot.SlotRoot.gameObject.activeInHierarchy)
            return;

        if (CanCasinoSlotBet && IsRendererGroupVisible(slot.BetButtonGroup) && slot.BetButtons != null)
        {
            for (int i = 0; i < slot.BetButtons.Length; i++)
            {
                if (!IsSlotBetButtonSelectable(i, slot.BetButtons[i]))
                    continue;

                EventTrigger trigger = slot.BetButtons[i] != null ? slot.BetButtons[i].Et : null;
                AddCasinoEventTarget(targets, trigger != null ? trigger.gameObject : null);
            }
            SortNavigationTargetsLeftToRight(targets);
            if (slotResult) AddButtonTarget(targets, m_RoundResultView.LeaveButton, false);
            return;
        }

        if (slotResult)
        {
            AddButtonTarget(targets, m_RoundResultView.LeaveButton, false);
            return;
        }

        if (slot.StopReelKeyUIParent != null && slot.StopReelKeyUIParent.gameObject.activeInHierarchy)
        {
            if (IsGamepadActive)
                return;

            AddEventTriggerTargets(slot.StopReelKeyUIParent, targets);
            SortNavigationTargetsLeftToRight(targets);
        }
    }

    bool IsSlotBetButtonSelectable(int index, ModelUICameraCtrl.SlotUI.PanelSet betButton)
    {
        if (betButton == null || betButton.Et == null || !betButton.Et.gameObject.activeInHierarchy)
            return false;

        if (m_PlayerData != null &&
            index >= 0 &&
            index < ModelUICameraCtrl.SlotUI.BetPercentages.Length)
        {
            return Mathf.FloorToInt(m_PlayerData.StarChip * ModelUICameraCtrl.SlotUI.BetPercentages[index]) > 0;
        }

        if (betButton.TMP != null &&
            int.TryParse(betButton.TMP.text.Replace(",", ""), out int displayedBet))
        {
            return displayedBet > 0;
        }

        return true;
    }

    void AddCasinoRouletteTargets(ModelUICameraCtrl model, List<GameObject> targets)
    {
        var roulette = model.Roulette;
        if (roulette == null || roulette.RouletteGroup == null || !roulette.RouletteGroup.activeInHierarchy)
            return;

        if (IsRendererGroupVisible(roulette.Bet))
            AddCasinoEventTarget(targets, roulette.BetET != null ? roulette.BetET.gameObject : null);
        if (IsRendererGroupVisible(roulette.Ready))
            AddCasinoEventTarget(targets, roulette.ReadyET != null ? roulette.ReadyET.gameObject : null);
        if (IsRendererGroupVisible(roulette.StartRoulette))
            AddCasinoEventTarget(targets, roulette.StartRouletteET != null ? roulette.StartRouletteET.gameObject : null);

        SortNavigationTargetsLeftToRight(targets);
    }

    void AddFixedCasinoCancelTarget(List<GameObject> targets)
    {
        AddFixedCancelNavigationTarget(targets);
    }

    void AddFixedCancelNavigationTarget(List<GameObject> targets)
    {
        if (!IsFixedCancelSetVisible())
            return;

        AddCasinoEventTarget(targets, Fixed.CancelSet.Trigger.gameObject);
    }

    bool IsFixedCancelSetVisible()
    {
        return Fixed.CancelSet?.Group != null &&
               Fixed.CancelSet.Group.gameObject.activeInHierarchy &&
               Fixed.CancelSet.Trigger != null &&
               Fixed.CancelSet.Trigger.gameObject.activeInHierarchy;
    }

    void AddCasinoEventTarget(List<GameObject> targets, GameObject target)
    {
        if (target == null || !target.activeInHierarchy)
            return;

        if (target.GetComponent<EventTrigger>() == null && target.GetComponent<Button>() == null)
            return;

        AddUniqueNavigationTarget(targets, target, true);
    }

    bool IsRendererGroupVisible(RendererGroupAlpha group)
    {
        return group != null && group.gameObject.activeInHierarchy && group.Alpha > 0.01f;
    }

    void AddSettingNavigationTargets(SettingNavigationContext context, List<GameObject> targets)
    {
        if (context == null)
            return;

        if (context.TabButtons != null)
        {
            for (int i = 0; i < context.TabButtons.Length; i++)
                AddButtonTarget(targets, context.TabButtons[i], true);
        }

        RectTransform contentRoot = GetActiveSettingElementGroup(context);
        if (contentRoot != null)
            AddSelectableTargets(contentRoot, targets);

        AddSettingFooterTargets(context, targets);
    }

    void AddSettingFooterTargets(SettingNavigationContext context, List<GameObject> targets)
    {
        if (context == null)
            return;

        if (context.FooterContainer != null && context.FooterContainer.gameObject.activeInHierarchy)
        {
            AddSelectableTargets(context.FooterContainer, targets, true);
        }

        if (context.CloseButton != null && IsSettingNavigationObjectInScope(context, context.CloseButton.gameObject))
            AddButtonTarget(targets, context.CloseButton, true);
        
        if (context.ApplyButton != null && IsSettingNavigationObjectInScope(context, context.ApplyButton.gameObject))
            AddButtonTarget(targets, context.ApplyButton, true);

        if (context.BackStartDisplayButton != null && IsSettingNavigationObjectInScope(context, context.BackStartDisplayButton.gameObject))
            AddButtonTarget(targets, context.BackStartDisplayButton, true);
    }

    void AddSelectableTargets(Transform root, List<GameObject> targets, bool allowDisabled = false)
    {
        if (root == null)
            return;

        Selectable[] selectables = root.GetComponentsInChildren<Selectable>(false);
        for (int i = 0; i < selectables.Length; i++)
        {
            Selectable selectable = selectables[i];
            if (selectable == null || !selectable.gameObject.activeInHierarchy)
                continue;
            if (!allowDisabled && !selectable.IsInteractable() && !IsActiveSettingTab(selectable.gameObject))
                continue;

            AddUniqueNavigationTarget(targets, selectable.gameObject, true);
        }
    }

    void AddEventTriggerTargets(Transform root, List<GameObject> targets)
    {
        if (root == null)
            return;

        EventTrigger[] triggers = root.GetComponentsInChildren<EventTrigger>(false);
        for (int i = 0; i < triggers.Length; i++)
        {
            EventTrigger trigger = triggers[i];
            if (trigger == null || !trigger.gameObject.activeInHierarchy)
                continue;

            AddUniqueNavigationTarget(targets, trigger.gameObject, true);
        }
    }

    void AddButtonTarget(List<GameObject> targets, Button button, bool allowDisabled)
    {
        if (button == null || !button.gameObject.activeInHierarchy)
            return;
        if (!allowDisabled && !button.interactable)
            return;

        AddUniqueNavigationTarget(targets, button.gameObject, true);
    }

    void AddUniqueNavigationTarget(List<GameObject> targets, GameObject target, bool requireActive)
    {
        if (target == null)
            return;
        if (requireActive && !target.activeInHierarchy)
            return;
        if (IsGameplayMenuContainerNavigationTarget(target))
            return;
        if (!targets.Contains(target))
            targets.Add(target);
    }

    bool IsNavigationTargetInList(GameObject target, List<GameObject> targets)
    {
        return target != null && targets != null && targets.Contains(target);
    }

    GameObject FindNavigationTargetInDirection(GameObject current, Vector2 direction, List<GameObject> targets)
    {
        if (current == null || targets == null || targets.Count == 0)
            return null;

        if (TryFindPlayCardFirstMenuTargetInDirection(current, direction, targets, out GameObject firstMenuTarget))
            return firstMenuTarget;

        if (!IsGameplayMenuUiTarget(current))
        {
            Selectable currentSelectable = current.GetComponent<Selectable>();
            if (currentSelectable != null)
            {
                Selectable selectableNext = FindSelectableInDirection(currentSelectable, direction);
                if (selectableNext != null && selectableNext.gameObject.activeInHierarchy && targets.Contains(selectableNext.gameObject))
                    return selectableNext.gameObject;
            }
        }

        if (!TryGetNavigationTargetCenter(current, out Vector2 currentCenter))
            return null;

        GameObject best = null;
        float bestScore = float.MaxValue;
        Vector2 normalizedDirection = direction.normalized;

        for (int i = 0; i < targets.Count; i++)
        {
            GameObject candidate = targets[i];
            if (candidate == null || candidate == current || !candidate.activeInHierarchy)
                continue;
            if (!TryGetNavigationTargetCenter(candidate, out Vector2 candidateCenter))
                continue;

            Vector2 delta = candidateCenter - currentCenter;
            float forward = Vector2.Dot(delta, normalizedDirection);
            if (forward <= 0.01f)
                continue;

            float perpendicular = Mathf.Abs(delta.x * normalizedDirection.y - delta.y * normalizedDirection.x);
            float score = perpendicular * 4f + forward;
            if (score < bestScore)
            {
                bestScore = score;
                best = candidate;
            }
        }

        return best;
    }

    bool TryGetNavigationTargetCenter(GameObject target, out Vector2 center)
    {
        center = Vector2.zero;
        if (target == null)
            return false;

        if (TryGetGameCasinoRect(target, out RectTransform migrated))
        {
            Canvas canvas = migrated.GetComponentInParent<Canvas>();
            center = RectTransformUtility.WorldToScreenPoint(canvas != null ? canvas.worldCamera : null, migrated.position);
            return true;
        }
        RectTransform rect = target.transform as RectTransform;
        if (rect != null)
        {
            center = GetNavigationTargetScreenPosition(target);
            return true;
        }

        Camera cam = GetNavigationProjectionCamera(target);
        if (cam == null)
            return false;

        Vector3 screen = cam.WorldToScreenPoint(target.transform.position);
        if (screen.z < 0f)
            return false;

        center = new Vector2(screen.x, screen.y);
        return true;
    }

    Camera GetNavigationProjectionCamera(GameObject target)
    {
        ModelUICameraCtrl model = CameraManager.Instance != null ? CameraManager.Instance.ModelUICameraCtrl : null;
        if (target != null && model != null && target.transform.IsChildOf(model.transform) && model.ModelCamera != null)
            return model.ModelCamera;

        return m_MainCamera != null ? m_MainCamera : Camera.main;
    }

    bool TryFindPlayCardFirstMenuTargetInDirection(GameObject current, Vector2 direction, List<GameObject> targets, out GameObject next)
    {
        next = null;
        ModelUICameraCtrl.PlayCardUI.PlayingCard_FirstMenu first = CameraManager.Instance?.ModelUICameraCtrl?.PlayCard?.PlayingCard_FirstMenuGroup;
        if (first == null || !IsRendererGroupVisible(first.FirstMenuGroup) || direction == Vector2.zero)
            return false;

        List<GameObject> firstTargets = new List<GameObject>();
        AddFirstMenuTargetIfPresent(firstTargets, targets, first.PorkerPanelSet);
        AddFirstMenuTargetIfPresent(firstTargets, targets, first.BaccaratPanelSet);
        AddFirstMenuTargetIfPresent(firstTargets, targets, first.BlackjackPanelSet);

        if (!firstTargets.Contains(current) || firstTargets.Count <= 1)
            return false;

        float minX = float.MaxValue;
        float maxX = float.MinValue;
        float minY = float.MaxValue;
        float maxY = float.MinValue;
        for (int i = 0; i < firstTargets.Count; i++)
        {
            if (!TryGetNavigationTargetCenter(firstTargets[i], out Vector2 center))
                continue;

            minX = Mathf.Min(minX, center.x);
            maxX = Mathf.Max(maxX, center.x);
            minY = Mathf.Min(minY, center.y);
            maxY = Mathf.Max(maxY, center.y);
        }

        bool horizontalLayout = maxX - minX > maxY - minY;
        if (horizontalLayout)
        {
            firstTargets.Sort((a, b) => GetNavigationTargetX(a).CompareTo(GetNavigationTargetX(b)));
            if (Mathf.Abs(direction.x) < UI_NAVIGATE_MIN_COMPONENT)
            {
                next = current;
                return true;
            }
        }
        else
        {
            SortNavigationTargetsTopToBottom(firstTargets);
            if (Mathf.Abs(direction.y) < UI_NAVIGATE_MIN_COMPONENT)
            {
                next = current;
                return true;
            }
        }

        int currentIndex = firstTargets.IndexOf(current);
        int delta = horizontalLayout
            ? (direction.x > 0f ? 1 : -1)
            : (direction.y < 0f ? 1 : -1);
        int nextIndex = Mathf.Clamp(currentIndex + delta, 0, firstTargets.Count - 1);
        next = firstTargets[nextIndex];
        return true;
    }

    void AddFirstMenuTargetIfPresent(List<GameObject> firstTargets, List<GameObject> activeTargets, GameObject target)
    {
        if (target != null && activeTargets.Contains(target) && !firstTargets.Contains(target))
            firstTargets.Add(target);
    }

    float GetNavigationTargetX(GameObject target)
    {
        return TryGetNavigationTargetCenter(target, out Vector2 center) ? center.x : 0f;
    }

    bool HandleNavigationInteractPressed(EventSystem eventSystem)
    {
        if (TryBeginGamepadAnimatedSubmit(eventSystem))
            return true;

        return TryTriggerSelectedNavigationSubmit(eventSystem);
    }

    bool TryBeginGamepadAnimatedSubmit(EventSystem eventSystem)
    {
        if (!IsGamepadActive || eventSystem?.currentSelectedGameObject == null)
            return false;

        GameObject selected = eventSystem.currentSelectedGameObject;
        if (!IsPlayCardInputPanelTarget(selected))
            return false;

        m_GamepadAnimatedSubmitTarget = selected;
        m_LastUiInputUsesPointer = false;
        m_UiNavigationSubmittedThisFrame = true;

        PointerEventData pointerData = CreateNavigationPointerEventData(eventSystem, selected);
        bool downExecuted = ExecuteEvents.Execute(selected, pointerData, ExecuteEvents.pointerDownHandler);
        if (!downExecuted)
            CameraManager.Instance?.ModelUICameraCtrl?.ButtonClickDownAnimation(pointerData);

        return true;
    }

    bool TryCompleteGamepadAnimatedSubmit(EventSystem eventSystem)
    {
        if (m_GamepadAnimatedSubmitTarget == null)
            return false;

        if (!WasNavigationInteractReleasedThisFrame())
            return false;

        GameObject target = m_GamepadAnimatedSubmitTarget;
        m_GamepadAnimatedSubmitTarget = null;

        if (target == null || !target.activeInHierarchy || eventSystem == null)
            return true;

        PointerEventData pointerData = CreateNavigationPointerEventData(eventSystem, target);
        bool upExecuted = ExecuteEvents.Execute(target, pointerData, ExecuteEvents.pointerUpHandler);
        if (!upExecuted)
            CameraManager.Instance?.ModelUICameraCtrl?.ButtonClickUpAnimation(pointerData);

        bool submitted = ExecuteEvents.Execute(target, pointerData, ExecuteEvents.pointerClickHandler);
        if (!submitted)
            submitted = ExecuteEvents.Execute(target, new BaseEventData(eventSystem), ExecuteEvents.submitHandler);

        if (submitted)
        {
            m_UiNavigationSubmittedThisFrame = true;
            HandlePostNavigationSubmit(eventSystem, target);
        }

        return true;
    }

    bool IsPlayCardInputPanelTarget(GameObject target)
    {
        if (target == null || !TryGetVisiblePlayCardBetAmountInput(out var shared))
            return false;

        if (shared.InputNumParent != null && IsSameOrChild(target.transform, shared.InputNumParent))
            return true;

        return target == shared.DecisionButton || target == shared.BetCancelButton;
    }

    bool TryTriggerSelectedNavigationSubmit(EventSystem eventSystem)
    {
        if (TryGetActiveSettingNavigationContext(out SettingNavigationContext settingContext))
        {
            EnsureSettingNavigationState(settingContext);

            if (!m_SettingDetailNavigationActive)
                return EnterSelectedSettingRegionDetail(settingContext, eventSystem);

            GameObject settingSelected = eventSystem != null ? eventSystem.currentSelectedGameObject : null;
            if (GetSettingNavigationRegion(settingContext, settingSelected) != m_SelectedSettingRegion)
                return EnterSelectedSettingRegionDetail(settingContext, eventSystem);
        }

        if (TryGetActiveLanguageNavigationContext(out LanguageNavigationContext languageContext))
        {
            EnsureLanguageNavigationState(languageContext);

            if (!m_LanguageDetailNavigationActive)
            {
                if (m_SelectedLanguageRegion == LanguageNavigationRegion.Close)
                {
                    GameObject closeTarget = GetLanguageRegionAnchorTarget(languageContext, LanguageNavigationRegion.Close);
                    if (closeTarget != null && eventSystem != null)
                    {
                        SetNavigationSelectedGameObject(eventSystem, closeTarget);
                        return TriggerSelectedSubmit(eventSystem);
                    }
                }

                return EnterSelectedLanguageRegionDetail(languageContext, eventSystem);
            }

            GameObject languageSelected = eventSystem != null ? eventSystem.currentSelectedGameObject : null;
            if (GetLanguageNavigationRegion(languageContext, languageSelected) != m_SelectedLanguageRegion)
                return EnterSelectedLanguageRegionDetail(languageContext, eventSystem);
        }

        if (eventSystem?.currentSelectedGameObject == null)
            return false;

        List<GameObject> targets = BuildActiveNavigationTargets();
        if (!IsNavigationTargetInList(eventSystem.currentSelectedGameObject, targets))
            return false;

        return TriggerSelectedSubmit(eventSystem);
    }

    bool TriggerSelectedSubmit(EventSystem eventSystem)
    {
        if (eventSystem?.currentSelectedGameObject == null)
        {
            Debug.LogWarning("eventSystem.currentSelectedGameObject is null");
            return false;
        }
        Debug.Log("TriggerSelectedSubmit");

        GameObject selected = eventSystem.currentSelectedGameObject;

        // 1. カスタムナビゲーション処理（既存のまま）
        bool submitted = TryTriggerCustomNavigationSubmit(eventSystem, selected);
        if (submitted)
        {
            m_UiNavigationSubmittedThisFrame = true;
            HandlePostNavigationSubmit(eventSystem, selected);
            return true;
        }

        // 2. 標準のSubmit（決定）イベントを発火
        BaseEventData baseEventData = new BaseEventData(eventSystem);
        bool useSelectableSubmit = selected.GetComponent<Selectable>() != null;
        bool submitExecuted = useSelectableSubmit && ExecuteEvents.Execute(selected, baseEventData, ExecuteEvents.submitHandler);

        // 3. マウスクリックの一連の動作（Down → Up → Click）をシミュレート
        // ※元のコードにあった CreateNavigationPointerEventData を利用します
        bool clickExecuted = false;
        if (!useSelectableSubmit || !submitExecuted)
        {
            PointerEventData pointerData = CreateNavigationPointerEventData(eventSystem, selected);

        // 見た目の変化（ボタンが凹むなど）も発火させるためにDownとUpも送ります
            ExecuteEvents.Execute(selected, pointerData, ExecuteEvents.pointerDownHandler);
            ExecuteEvents.Execute(selected, pointerData, ExecuteEvents.pointerUpHandler);

        // 本命のクリックイベントを発火
            clickExecuted = ExecuteEvents.Execute(selected, pointerData, ExecuteEvents.pointerClickHandler);
        }

        // SubmitかClickのどちらかが実行されれば成功とみなす
        submitted = submitExecuted || clickExecuted;

        if (submitted)
        {
            m_UiNavigationSubmittedThisFrame = true;
            HandlePostNavigationSubmit(eventSystem, selected);
        }

        return submitted;
    }

    void HandlePostNavigationSubmit(EventSystem eventSystem, GameObject submittedObject)
    {
        ResetUiNavigationRepeatState();

        if (eventSystem == null)
            return;

        if (TryGetActiveSettingNavigationContext(out SettingNavigationContext context))
        {
            SettingNavigationRegion submittedRegion = GetSettingNavigationRegion(context, submittedObject);
            if (submittedRegion != SettingNavigationRegion.None)
            {
                m_SettingNavigationRootId = GetSettingNavigationRootId(context);
                m_SelectedSettingRegion = submittedRegion;
                m_SettingDetailNavigationActive = true;
            }

            if (submittedRegion == SettingNavigationRegion.Tabs)
            {
                GameObject activeTab = GetActiveSettingTabButton(context);
                if (activeTab != null)
                    SetNavigationSelectedGameObject(eventSystem, activeTab);
            }
        }

        RememberCurrentSelection(eventSystem);
    }

    void ResetUiNavigationRepeatState()
    {
        m_LastUiNavigationDirection = Vector2.zero;
        m_LastUiNavigationWasSecondary = false;
        m_NextUiNavigationTime = 0f;
    }

    bool TryTriggerCustomNavigationSubmit(EventSystem eventSystem, GameObject selected)
    {
        if (selected == null)
            return false;

        if (TryTriggerSettingNavigationSubmit(eventSystem, selected))
            return true;

        BuildIconCtrl buildIcon = selected.GetComponentInParent<BuildIconCtrl>();
        if (buildIcon != null && buildIcon.gameObject.activeInHierarchy && buildIcon.GetBuildObjectData() != null)
        {
            OnIconSelected(buildIcon);
            return true;
        }

        ShopIconCtrl shopIcon = selected.GetComponentInParent<ShopIconCtrl>();
        if (shopIcon != null && shopIcon.gameObject.activeInHierarchy && shopIcon.ReturnBOD() != null)
        {
            shopIcon.SelectIcon();
            return true;
        }

        return false;
    }

    bool TryShowSelectedMiningDetail(EventSystem eventSystem)
    {
        if (!m_IsShowMiningDialogue || eventSystem?.currentSelectedGameObject == null)
            return false;

        MineStatusCtrl mineStatus = eventSystem.currentSelectedGameObject.GetComponentInParent<MineStatusCtrl>();
        if (mineStatus == null || !mineStatus.gameObject.activeInHierarchy)
            return false;

        ShowMiningDetail(mineStatus);
        return true;
    }

    bool TryTriggerSettingNavigationSubmit(EventSystem eventSystem, GameObject selected)
    {
        if (selected == null || !TryGetActiveSettingNavigationContext(out SettingNavigationContext context))
            return false;

        int tabIndex = GetSelectedSettingTabIndex(context, selected);
        if (tabIndex >= 0)
            return TryInvokeSettingButtonClick(eventSystem, context.TabButtons[tabIndex], selected);

        if (IsButtonNavigationTarget(context.ApplyButton, selected))
            return TryInvokeSettingButtonClick(eventSystem, context.ApplyButton, selected);

        if (IsButtonNavigationTarget(context.CloseButton, selected))
            return TryInvokeSettingButtonClick(eventSystem, context.CloseButton, selected);

        if (IsButtonNavigationTarget(context.BackStartDisplayButton, selected))
            return TryInvokeSettingButtonClick(eventSystem, context.BackStartDisplayButton, selected);

        return false;
    }

    bool IsButtonNavigationTarget(Button button, GameObject selected)
    {
        return button != null &&
               selected != null &&
               button.gameObject.activeInHierarchy &&
               IsSameOrChild(selected.transform, button.transform);
    }

    bool TryInvokeSettingButtonClick(EventSystem eventSystem, Button button, GameObject selected)
    {
        if (!IsButtonNavigationTarget(button, selected))
            return false;

        if (!button.IsInteractable())
            return true;

        if (eventSystem == null)
        {
            button.onClick.Invoke();
            return true;
        }

        GameObject buttonObject = button.gameObject;
        PointerEventData pointerData = CreateNavigationPointerEventData(eventSystem, buttonObject);
        ExecuteEvents.Execute(buttonObject, pointerData, ExecuteEvents.pointerDownHandler);
        ExecuteEvents.Execute(buttonObject, pointerData, ExecuteEvents.pointerUpHandler);
        ExecuteEvents.Execute(buttonObject, pointerData, ExecuteEvents.pointerClickHandler);
        return true;
    }

    void TriggerSelectedCancel(EventSystem eventSystem)
    {
        if (m_SettingDetailExitFrame == Time.frameCount)
            return;

        if (TryExitSettingRegionDetail(eventSystem))
        {
            AudioManager.Instance.PlaySE(SeType.Cancel);
            return;
        }

        if (TryExitLanguageRegionDetail(eventSystem))
        {
            AudioManager.Instance.PlaySE(SeType.Cancel);
            return;
        }

        bool startSettingActive =
            StartScene.SettingDialogue != null &&
            StartScene.SettingDialogue.gameObject.activeInHierarchy;
        bool contextMenuActive = IsContextMenuVisible;
        bool suppressCancelSe = m_GameplayMenuClosedFrame == Time.frameCount;
        if (TryTriggerActiveNavigationCancel())
        {
            if (!startSettingActive && !contextMenuActive && !suppressCancelSe)
                AudioManager.Instance.PlaySE(SeType.Cancel);
            return;
        }

        if (eventSystem?.currentSelectedGameObject == null)
            return;

        ExecuteEvents.Execute(eventSystem.currentSelectedGameObject, new BaseEventData(eventSystem), ExecuteEvents.cancelHandler);
        AudioManager.Instance.PlaySE(SeType.Cancel);
    }

    bool TryExitSettingRegionDetail(EventSystem eventSystem)
    {
        if (!TryGetActiveSettingNavigationContext(out SettingNavigationContext context) || !m_SettingDetailNavigationActive)
            return false;

        return ExitSettingRegionDetail(context, eventSystem);
    }

    bool TryExitFixedSettingDetailFromMenuToggle()
    {
        var menuGroup = Fixed.SettingSet?.MenuParentGroup;
        if (menuGroup == null ||
            !menuGroup.gameObject.activeInHierarchy ||
            menuGroup.alpha <= 0f)
        {
            return false;
        }

        if (!TryGetActiveSettingNavigationContext(out SettingNavigationContext context) || !context.IsInGame)
            return false;

        bool itemHighlightActive = context.ItemHighlight != null && context.ItemHighlight.gameObject.activeInHierarchy;
        if (!m_SettingDetailNavigationActive && !itemHighlightActive)
            return false;

        return ExitSettingRegionDetail(context, EventSystem.current);
    }

    bool ExitSettingRegionDetail(SettingNavigationContext context, EventSystem eventSystem)
    {
        if (context == null)
            return false;

        EnsureSettingNavigationState(context);

        GameObject selected = eventSystem != null ? eventSystem.currentSelectedGameObject : null;
        SettingNavigationRegion selectedRegion = GetSettingNavigationRegion(context, selected);
        if (selectedRegion != SettingNavigationRegion.None)
            m_SelectedSettingRegion = selectedRegion;

        if (m_SelectedSettingRegion == SettingNavigationRegion.None)
            m_SelectedSettingRegion = SettingNavigationRegion.Tabs;

        m_SettingDetailNavigationActive = false;
        m_SettingDetailExitFrame = Time.frameCount;
        ResetUiNavigationRepeatState();
        UpdateSettingRegionHighlight(context, m_SelectedSettingRegion);
        HideSettingRegionHighlight(context.ItemHighlight);
        return true;
    }

    bool TryExitLanguageRegionDetail(EventSystem eventSystem)
    {
        if (!TryGetActiveLanguageNavigationContext(out LanguageNavigationContext context) || !m_LanguageDetailNavigationActive)
            return false;

        EnsureLanguageNavigationState(context);

        GameObject selected = eventSystem != null ? eventSystem.currentSelectedGameObject : null;
        LanguageNavigationRegion selectedRegion = GetLanguageNavigationRegion(context, selected);
        if (selectedRegion != LanguageNavigationRegion.None)
            m_SelectedLanguageRegion = selectedRegion;

        m_LanguageDetailNavigationActive = false;
        ResetUiNavigationRepeatState();
        SetLanguageRegionSelection(context, m_SelectedLanguageRegion, eventSystem, false);
        return true;
    }

    bool TryTriggerActiveNavigationCancel()
    {
        if (m_GameplayMenuClosedFrame == Time.frameCount)
            return true;

        if (HandleInventoryHudPriorityCancel())
            return true;

        if (TryCloseGameplayMenuUiWithAnimation())
            return true;

        // ニュースの詳細ウィンドウはタイトルメニューの上に重なるので、まずこれだけを閉じる
        if (TryCloseTitleNewsDetail())
            return true;

        if (StartScene.LanguageDialogue != null && StartScene.LanguageDialogue.gameObject.activeInHierarchy)
        {
            Language_CloseSettings();
            return true;
        }

        if (StartScene.SettingDialogue != null && StartScene.SettingDialogue.gameObject.activeInHierarchy)
        {
            CloseSettings();
            return true;
        }

        if (Fixed.SettingSet?.MenuParentGroup != null && Fixed.SettingSet.MenuParentGroup.gameObject.activeInHierarchy)
        {
            if (m_InGameSettingMenuOpenedFrame == Time.frameCount ||
                m_SettingDetailExitFrame == Time.frameCount)
            {
                return true;
            }

            InGame_CloseSettings();
            return true;
        }

        if (TryCloseQuestJournal())
            return true;

        if (m_IsGameMenuVisible &&
            ((m_GameMenu.HomeGroup != null && m_GameMenu.HomeGroup.gameObject.activeSelf) ||
             (m_GameMenu.SystemHomeGroup != null && m_GameMenu.SystemHomeGroup.gameObject.activeSelf)))
        {
            HideGameMenu();
            return true;
        }

        if (m_IsNpcTalking)
        {
            if (m_RabbitModal != null) { CloseRabbitModal(); return true; }
            EndNpcDialogue();
            return true;
        }

        if (IsContextMenuVisible)
        {
            HideContextMenuAnimated();
            return true;
        }

        if (IsCasinoPlaying && TryTriggerCasinoCancel())
            return true;

        if (TryTriggerFixedCancel())
            return true;

        return false;
    }

    bool TryTriggerFixedCancel()
    {
        if (!IsFixedCancelSetVisible())
            return false;

        EventSystem eventSystem = EventSystem.current;
        GameObject cancelTarget = Fixed.CancelSet.Trigger.gameObject;
        PointerEventData pointerData = CreateNavigationPointerEventData(eventSystem, cancelTarget);

        // ExecuteEventsを使った安全なイベント発火に置き換え
        ExecuteEvents.Execute(cancelTarget, pointerData, ExecuteEvents.pointerDownHandler);
        ExecuteEvents.Execute(cancelTarget, pointerData, ExecuteEvents.pointerUpHandler);
        return ExecuteEvents.Execute(cancelTarget, pointerData, ExecuteEvents.pointerClickHandler);
    }

    bool TryTriggerCasinoCancel()
    {
        EventSystem eventSystem = EventSystem.current;
        GameObject cancelTarget = GetActiveCasinoCancelTarget();
        if (cancelTarget == null)
            return false;

        PointerEventData pointerData = CreateNavigationPointerEventData(eventSystem, cancelTarget);

        // ExecuteEventsを使った安全なイベント発火に置き換え
        ExecuteEvents.Execute(cancelTarget, pointerData, ExecuteEvents.pointerDownHandler);
        ExecuteEvents.Execute(cancelTarget, pointerData, ExecuteEvents.pointerUpHandler);
        return ExecuteEvents.Execute(cancelTarget, pointerData, ExecuteEvents.pointerClickHandler);
    }

    GameObject GetActiveCasinoCancelTarget()
    {
        ModelUICameraCtrl model = CameraManager.Instance != null ? CameraManager.Instance.ModelUICameraCtrl : null;
        var shared = model != null ? model.PlayCard?.SharedUI : null;
        if (Chinchiro?.Root != null &&
            Chinchiro.Root.activeInHierarchy &&
            IsFixedCancelSetVisible())
        {
            return Fixed.CancelSet.Trigger.gameObject;
        }

        if (shared != null && IsRendererGroupVisible(shared.InputNumGroup) && shared.BetCancelButton != null && shared.BetCancelButton.activeInHierarchy)
            return shared.BetCancelButton;

        if (Fixed.CancelSet?.Group != null &&
            Fixed.CancelSet.Group.gameObject.activeInHierarchy &&
            Fixed.CancelSet.Trigger != null &&
            Fixed.CancelSet.Trigger.gameObject.activeInHierarchy)
            return Fixed.CancelSet.Trigger.gameObject;

        return null;
    }

    void RememberCurrentSelection(EventSystem eventSystem)
    {
        if (eventSystem?.currentSelectedGameObject == null)
            return;

        Transform scopeRoot = GetActiveNavigationScopeRoot();
        if (scopeRoot == null)
            return;

        m_LastSelectedByScope[scopeRoot.GetInstanceID()] = eventSystem.currentSelectedGameObject;
    }

    void RestoreLastSelectionForActiveScope(EventSystem eventSystem)
    {
        if (eventSystem == null)
            return;

        Transform scopeRoot = GetActiveNavigationScopeRoot();
        if (scopeRoot == null)
            return;

        List<GameObject> targets = BuildActiveNavigationTargets();
        if (m_LastSelectedByScope.TryGetValue(scopeRoot.GetInstanceID(), out GameObject selected) &&
            selected != null &&
            selected.activeInHierarchy &&
            IsNavigationTargetInList(selected, targets))
        {
            SetNavigationSelectedGameObject(eventSystem, selected);
            return;
        }

        GameObject firstTarget = FindFirstNavigationTargetInActiveScope();
        if (firstTarget != null)
            SetNavigationSelectedGameObject(eventSystem, firstTarget);
    }

    bool EnsureDefaultNavigationSelectionForActiveScope(EventSystem eventSystem)
    {
        if (eventSystem == null)
            return false;

        List<GameObject> targets = BuildActiveNavigationTargets();
        if (targets.Count == 0)
            return false;

        GameObject current = eventSystem.currentSelectedGameObject;
        if (IsNavigationTargetInList(current, targets))
            return false;

        GameObject preferred = GetPreferredDefaultNavigationTarget(targets);
        if (preferred == null)
            preferred = GetLastSelectedInActiveScope(targets);
        if (preferred == null)
            preferred = targets[0];

        SetNavigationSelectedGameObject(eventSystem, preferred);
        RememberCurrentSelection(eventSystem);
        return true;
    }

    /// <summary>
    /// 現在のナビゲーションスコープで直前に選択されていたターゲットを返す
    /// （存在しない・非表示・対象外の場合は null）。
    /// </summary>
    GameObject GetLastSelectedInActiveScope(List<GameObject> targets)
    {
        Transform scopeRoot = GetActiveNavigationScopeRoot();
        if (scopeRoot == null)
            return null;

        if (m_LastSelectedByScope.TryGetValue(scopeRoot.GetInstanceID(), out GameObject selected) &&
            selected != null &&
            selected.activeInHierarchy &&
            IsNavigationTargetInList(selected, targets))
        {
            return selected;
        }
        return null;
    }

    bool IsStartSceneMenuNavigationActive()
    {
        return StartScene.StartDialogue != null && StartScene.StartDialogue.gameObject.activeInHierarchy;
    }

    GameObject GetPreferredDefaultNavigationTarget(List<GameObject> targets)
    {
        // 初期選択だけ案内先を優先し、プレイヤーが動かしたフォーカスは奪わない。
        if (SpaceCasino.UI.TutorialFlow.Guiding && !TutorialOverlayBlocked
            && GetLastSelectedInActiveScope(targets) == null)
        {
            var tutorialTarget = GetTutorialUiTarget(SpaceCasino.UI.TutorialFlow.Current);
            if (tutorialTarget != null && IsNavigationTargetInList(tutorialTarget.gameObject, targets))
                return tutorialTarget.gameObject;
        }
        if (!IsCasinoPlaying || targets == null || targets.Count == 0)
            return null;

        ModelUICameraCtrl model = CameraManager.Instance != null ? CameraManager.Instance.ModelUICameraCtrl : null;

        if (TryGetVisiblePlayCardBetAmountInput(out var shared))
        {
            GameObject inputDefault = GetPlayCardInputDefaultTarget(shared, targets);
            if (inputDefault != null)
                return inputDefault;
        }

        GameObject chinchiroDefault = GetChinchiroDefaultTarget(targets);
        if (chinchiroDefault != null)
            return chinchiroDefault;

        if (model?.PlayCard == null)
            return null;

        if (IsRendererGroupVisible(model.PlayCard.RuleGroup))
        {
            GameObject npcTarget = GetPlayCardRuleNpcCountTarget(model);
            if (IsNavigationTargetInList(npcTarget, targets))
                return npcTarget;
        }

        return null;
    }

    GameObject GetChinchiroDefaultTarget(List<GameObject> targets)
    {
        if (Chinchiro?.Root == null || !Chinchiro.Root.activeInHierarchy || targets == null)
            return null;

        GameObject rollConfirm = Chinchiro.RollConfirmButton != null ? Chinchiro.RollConfirmButton.gameObject : null;
        if (Chinchiro.RollConfirmPanel != null &&
            Chinchiro.RollConfirmPanel.activeInHierarchy &&
            IsNavigationTargetInList(rollConfirm, targets))
        {
            return rollConfirm;
        }

        GameObject replay = Chinchiro.ReplayTrigger != null ? Chinchiro.ReplayTrigger.gameObject : null;
        if (IsRendererGroupVisible(Chinchiro.EndNextParent) && IsNavigationTargetInList(replay, targets))
            return replay;

        GameObject exit = Chinchiro.ExitTrigger != null ? Chinchiro.ExitTrigger.gameObject : null;
        if (IsRendererGroupVisible(Chinchiro.EndNextParent) && IsNavigationTargetInList(exit, targets))
            return exit;

        return null;
    }

    GameObject GetPlayCardRuleNpcCountTarget(ModelUICameraCtrl model)
    {
        TextMeshPro npcText = model?.PlayCard?.NPCCountFieldText;
        return npcText != null && npcText.gameObject.activeInHierarchy ? npcText.gameObject : null;
    }

    GameObject GetPlayCardInputDefaultTarget(ModelUICameraCtrl.PlayCardUI.SharedGameUI shared, List<GameObject> targets)
    {
        if (shared == null || targets == null)
            return null;

        GameObject five = FindNavigationTargetByTextOrName(targets, "5");
        if (five != null)
            return five;

        if (shared.DecisionButton != null && IsNavigationTargetInList(shared.DecisionButton, targets))
            return shared.DecisionButton;

        return targets.Count > 0 ? targets[0] : null;
    }

    GameObject FindNavigationTargetByTextOrName(List<GameObject> targets, string value)
    {
        if (targets == null || string.IsNullOrEmpty(value))
            return null;

        for (int i = 0; i < targets.Count; i++)
        {
            GameObject target = targets[i];
            if (target == null)
                continue;

            if (target.name.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0)
                return target;

            TMP_Text tmp = target.GetComponentInChildren<TMP_Text>(true);
            if (tmp != null && string.Equals(tmp.text?.Trim(), value, StringComparison.OrdinalIgnoreCase))
                return target;

            Text text = target.GetComponentInChildren<Text>(true);
            if (text != null && string.Equals(text.text?.Trim(), value, StringComparison.OrdinalIgnoreCase))
                return target;
        }

        return null;
    }

    public void FocusPlayCardRuleDefaultTarget()
    {
        if (!IsCasinoPlaying || !IsGamepadActive || EventSystem.current == null)
            return;

        ModelUICameraCtrl model = CameraManager.Instance != null ? CameraManager.Instance.ModelUICameraCtrl : null;
        GameObject target = GetPlayCardRuleNpcCountTarget(model);
        if (target != null)
            SetNavigationSelectedGameObject(EventSystem.current, target);
    }

    public void FocusPlayCardInputDefaultTarget()
    {
        if (!IsCasinoPlaying || !IsGamepadActive || EventSystem.current == null)
            return;

        List<GameObject> targets = BuildActiveNavigationTargets();
        if (!TryGetVisiblePlayCardBetAmountInput(out var shared))
            return;

        GameObject target = GetPlayCardInputDefaultTarget(shared, targets);
        if (target != null)
            SetNavigationSelectedGameObject(EventSystem.current, target);
    }

    void FocusChinchiroDefaultTarget()
    {
        if (!IsCasinoPlaying || !IsGamepadActive || EventSystem.current == null)
            return;

        List<GameObject> targets = BuildActiveNavigationTargets();
        GameObject target = GetChinchiroDefaultTarget(targets);
        if (target != null)
            SetNavigationSelectedGameObject(EventSystem.current, target);
    }

    void EnsureSettingNavigationState(SettingNavigationContext context)
    {
        int rootId = GetSettingNavigationRootId(context);
        if (rootId == 0)
            return;

        if (m_SettingNavigationRootId == rootId && m_SelectedSettingRegion != SettingNavigationRegion.None)
            return;

        m_SettingNavigationRootId = rootId;
        m_SelectedSettingRegion = SettingNavigationRegion.Tabs;
        m_SettingDetailNavigationActive = false;
        UpdateSettingRegionHighlight(context, m_SelectedSettingRegion);
        HideSettingRegionHighlight(context.ItemHighlight);
    }

    void ResetSettingNavigationState()
    {
        m_SettingNavigationRootId = 0;
        m_SelectedSettingRegion = SettingNavigationRegion.None;
        m_SettingDetailNavigationActive = false;
        m_SettingRightStickScrollActive = false;
        m_SettingAutoScrollTween?.Kill();
        m_SettingAutoScrollTween = null;
    }

    int GetSettingNavigationRootId(SettingNavigationContext context)
    {
        return context?.Root != null ? context.Root.GetInstanceID() : 0;
    }

    void SetSettingRegionSelection(SettingNavigationContext context, SettingNavigationRegion region, EventSystem eventSystem, bool resetRepeat = true)
    {
        if (context == null || region == SettingNavigationRegion.None)
            return;

        m_SettingNavigationRootId = GetSettingNavigationRootId(context);
        m_SelectedSettingRegion = region;
        m_SettingDetailNavigationActive = false;
        if (resetRepeat)
            ResetUiNavigationRepeatState();
        UpdateSettingRegionHighlight(context, region);
        HideSettingRegionHighlight(context.ItemHighlight);
    }

    RectTransform GetSettingRegionRect(SettingNavigationContext context, SettingNavigationRegion region)
    {
        if (context == null)
            return null;

        switch (region)
        {
            case SettingNavigationRegion.Tabs:
                return GetCommonParentRect(context.TabButtons);
            case SettingNavigationRegion.Content:
                return GetActiveSettingElementGroup(context);
            case SettingNavigationRegion.Footer:
                if (context.FooterContainer != null)
                    return context.FooterContainer;
                return GetCommonParentRect(context.CloseButton, context.ApplyButton, context.BackStartDisplayButton);
        }

        return null;
    }

    bool EnterSelectedSettingRegionDetail(SettingNavigationContext context, EventSystem eventSystem)
    {
        if (context == null || eventSystem == null)
            return false;

        EnsureSettingNavigationState(context);
        GameObject target = GetSettingRegionDetailTarget(context, m_SelectedSettingRegion, eventSystem.currentSelectedGameObject);
        if (target == null)
        {
            UpdateSettingRegionHighlight(context, m_SelectedSettingRegion);
            HideSettingRegionHighlight(context.ItemHighlight);
            return false;
        }

        m_SettingDetailNavigationActive = true;
        ResetUiNavigationRepeatState();
        SetNavigationSelectedGameObject(eventSystem, target);
        if (m_SelectedSettingRegion == SettingNavigationRegion.Content)
            UpdateSettingItemHighlight(context, target, true);
        RememberCurrentSelection(eventSystem);
        return true;
    }

    GameObject GetSettingRegionDetailTarget(SettingNavigationContext context, SettingNavigationRegion region, GameObject current)
    {
        if (context == null)
            return null;

        if (region != SettingNavigationRegion.Content && GetSettingNavigationRegion(context, current) == region)
            return current;

        switch (region)
        {
            case SettingNavigationRegion.Tabs:
                return GetActiveSettingTabButton(context);
            case SettingNavigationRegion.Content:
                List<GameObject> contentTargets = GetSettingContentTargets(context);
                ScrollRect scrollRect = FindSettingScrollRect(context);

                if (GetSettingNavigationRegion(context, current) == SettingNavigationRegion.Content)
                {
                    if (scrollRect == null || IsScrollTargetFullyVisible(current, scrollRect))
                        return current;
                }

                GameObject fullyVisible = FindBestFullyVisibleScrollTarget(contentTargets, scrollRect);
                if (fullyVisible != null)
                    return fullyVisible;

                GameObject visible = FindBestVisibleScrollTarget(contentTargets, scrollRect);
                if (visible != null)
                    return visible;

                return contentTargets.Count > 0 ? contentTargets[0] : null;
            case SettingNavigationRegion.Footer:
                List<GameObject> footerTargets = GetSettingFooterTargets(context);
                return footerTargets.Count > 0 ? footerTargets[0] : null;
        }

        return null;
    }

    bool TryMoveSettingSelection(Vector2 direction, bool secondaryNavigation, EventSystem eventSystem)
    {
        if (!TryGetActiveSettingNavigationContext(out SettingNavigationContext context))
            return false;

        EnsureSettingNavigationState(context);
        if (!m_SettingDetailNavigationActive)
            return TryMoveSettingRegionSelection(context, direction, eventSystem);

        GameObject current = eventSystem != null ? eventSystem.currentSelectedGameObject : null;
        SettingNavigationRegion region = GetSettingNavigationRegion(context, current);

        if (region == SettingNavigationRegion.None)
            return EnterSelectedSettingRegionDetail(context, eventSystem);

        if (region != m_SelectedSettingRegion)
            return EnterSelectedSettingRegionDetail(context, eventSystem);

        if (m_SelectedSettingRegion == SettingNavigationRegion.Tabs || m_SelectedSettingRegion == SettingNavigationRegion.Footer)
        {
            if (direction.x != 0f)
                return MoveSettingRowHorizontal(context, m_SelectedSettingRegion, direction.x, eventSystem);

            return true;
        }

        if (m_SelectedSettingRegion == SettingNavigationRegion.Content && current != null)
            return SendSettingContentMove(context, current, direction, eventSystem);

        return false;
    }

    bool TryMoveSettingRegionSelection(SettingNavigationContext context, Vector2 direction, EventSystem eventSystem)
    {
        if (context == null)
            return false;

        if (direction.y > 0f)
        {
            SettingNavigationRegion nextRegion = GetAdjacentSettingRegion(m_SelectedSettingRegion, -1);
            if (nextRegion != m_SelectedSettingRegion)
                SetSettingRegionSelection(context, nextRegion, eventSystem, false);
            return true;
        }

        if (direction.y < 0f)
        {
            SettingNavigationRegion nextRegion = GetAdjacentSettingRegion(m_SelectedSettingRegion, 1);
            if (nextRegion != m_SelectedSettingRegion)
                SetSettingRegionSelection(context, nextRegion, eventSystem, false);
            return true;
        }

        return true;
    }

    SettingNavigationRegion GetAdjacentSettingRegion(SettingNavigationRegion region, int step)
    {
        int index = GetSettingRegionOrderIndex(region);
        if (index < 0)
            index = 0;

        index = Mathf.Clamp(index + step, 0, 2);
        switch (index)
        {
            case 0:
                return SettingNavigationRegion.Tabs;
            case 1:
                return SettingNavigationRegion.Content;
            default:
                return SettingNavigationRegion.Footer;
        }
    }

    int GetSettingRegionOrderIndex(SettingNavigationRegion region)
    {
        switch (region)
        {
            case SettingNavigationRegion.Tabs:
                return 0;
            case SettingNavigationRegion.Content:
                return 1;
            case SettingNavigationRegion.Footer:
                return 2;
            default:
                return -1;
        }
    }

    bool TryGetActiveLanguageNavigationContext(out LanguageNavigationContext context)
    {
        context = null;

        if (StartScene.LanguageDialogue == null || !StartScene.LanguageDialogue.gameObject.activeInHierarchy)
            return false;

        Transform root = StartScene.LanguageDialogue.transform;
        ResolveLanguageNavigationReferences(root);
        context = new LanguageNavigationContext
        {
            Root = root,
            ScrollRect = StartScene.LanguageScrollRect,
            CloseButton = StartScene.LanguageCloseButton,
            RegionHighlight = StartScene.LanguageRegionHighlight
        };

        DisableSelectableNavigation(context.CloseButton);
        return true;
    }

    void ResolveLanguageNavigationReferences(Transform root)
    {
        if (root == null)
            return;

        if (StartScene.LanguageScrollRect == null)
        {
            RectTransform scrollRect = FindSettingChildRect(root, LANGUAGE_SCROLL_VIEW_NAME);
            if (scrollRect != null)
                StartScene.LanguageScrollRect = scrollRect.GetComponent<ScrollRect>();
        }

        if (StartScene.LanguageCloseButton == null)
        {
            RectTransform closeRect = FindSettingChildRect(root, LANGUAGE_CLOSE_BUTTON_NAME);
            if (closeRect != null)
                StartScene.LanguageCloseButton = closeRect.GetComponent<Button>();
        }

        StartScene.LanguageRegionHighlight = ResolveSettingChildRect(StartScene.LanguageRegionHighlight, root, LANGUAGE_REGION_HIGHLIGHT_NAME);
        StartScene.LanguageItemHighlight = ResolveSettingChildRect(StartScene.LanguageItemHighlight, root, LANGUAGE_ITEM_HIGHLIGHT_NAME);
        ConfigureNavigationHighlight(StartScene.LanguageRegionHighlight);
        ConfigureNavigationHighlight(StartScene.LanguageItemHighlight);
        HideSettingRegionHighlight(StartScene.LanguageItemHighlight);
    }

    void InitializeLanguageDialogueNavigationSelection()
    {
        if (StartScene.LanguageDialogue == null || !StartScene.LanguageDialogue.gameObject.activeInHierarchy)
            return;

        ResetLanguageNavigationState();
        ResolveLanguageNavigationReferences(StartScene.LanguageDialogue.transform);
        ResetLanguageScrollItemHighlights();

        if (EventSystem.current != null && TryGetActiveLanguageNavigationContext(out LanguageNavigationContext context))
            EnsureLanguageNavigationState(context);
    }

    void EnsureLanguageNavigationState(LanguageNavigationContext context)
    {
        int rootId = GetLanguageNavigationRootId(context);
        if (rootId == 0)
            return;

        if (m_LanguageNavigationRootId == rootId && m_SelectedLanguageRegion != LanguageNavigationRegion.None)
            return;

        m_LanguageNavigationRootId = rootId;
        m_SelectedLanguageRegion = LanguageNavigationRegion.Scroll;
        m_LanguageDetailNavigationActive = false;
        ResetLanguageScrollItemHighlights();
        SetLanguageRegionSelection(context, m_SelectedLanguageRegion, EventSystem.current, false);
    }

    void ResetLanguageNavigationState()
    {
        m_LanguageNavigationRootId = 0;
        m_SelectedLanguageRegion = LanguageNavigationRegion.None;
        m_LanguageDetailNavigationActive = false;
        HideLanguageHighlights();
    }

    void ResetLanguageScrollItemHighlights()
    {
        if (StartScene.LanguageScrollRect == null || StartScene.LanguageScrollRect.content == null)
            return;

        EventTrigger[] triggers = StartScene.LanguageScrollRect.content.GetComponentsInChildren<EventTrigger>(false);
        for (int i = 0; i < triggers.Length; i++)
        {
            if (triggers[i] != null)
                ApplyLanguageNavigationHighlight(triggers[i].gameObject, false, true);
        }
    }

    void ClearLanguageScrollNavigationHover(LanguageNavigationContext context, EventSystem eventSystem)
    {
        if (m_NavigationHoveredObject == null || context?.ScrollRect == null || context.ScrollRect.content == null)
            return;
        if (!IsSameOrChild(m_NavigationHoveredObject.transform, context.ScrollRect.content))
            return;

        if (m_NavigationHoveredObjectHasPointerHover && eventSystem != null)
            ExecuteEvents.Execute(m_NavigationHoveredObject, CreateNavigationPointerEventData(eventSystem, m_NavigationHoveredObject), ExecuteEvents.pointerExitHandler);

        ApplyLanguageNavigationHighlight(m_NavigationHoveredObject, false, true);
        m_NavigationHoveredObject = null;
        m_NavigationHoveredObjectHasPointerHover = false;
    }

    int GetLanguageNavigationRootId(LanguageNavigationContext context)
    {
        return context?.Root != null ? context.Root.GetInstanceID() : 0;
    }

    void SetLanguageRegionSelection(LanguageNavigationContext context, LanguageNavigationRegion region, EventSystem eventSystem, bool resetRepeat = true)
    {
        if (context == null || region == LanguageNavigationRegion.None)
            return;

        m_LanguageNavigationRootId = GetLanguageNavigationRootId(context);
        m_SelectedLanguageRegion = region;
        m_LanguageDetailNavigationActive = false;
        if (resetRepeat)
            ResetUiNavigationRepeatState();

        UpdateLanguageRegionHighlight(context, region);
        HideSettingRegionHighlight(StartScene.LanguageItemHighlight);

        GameObject target = GetLanguageRegionAnchorTarget(context, region);
        if (target != null && eventSystem != null)
            SetNavigationSelectedGameObject(eventSystem, target);
    }

    GameObject GetLanguageRegionAnchorTarget(LanguageNavigationContext context, LanguageNavigationRegion region)
    {
        if (context == null)
            return null;

        switch (region)
        {
            case LanguageNavigationRegion.Scroll:
                return context.ScrollRect != null ? context.ScrollRect.gameObject : null;
            case LanguageNavigationRegion.Close:
                return context.CloseButton != null ? context.CloseButton.gameObject : null;
            default:
                return null;
        }
    }

    bool TryMoveLanguageSelection(Vector2 direction, EventSystem eventSystem)
    {
        if (!TryGetActiveLanguageNavigationContext(out LanguageNavigationContext context))
            return false;

        EnsureLanguageNavigationState(context);
        if (!m_LanguageDetailNavigationActive)
            return TryMoveLanguageRegionSelection(context, direction, eventSystem);

        GameObject current = eventSystem != null ? eventSystem.currentSelectedGameObject : null;
        LanguageNavigationRegion region = GetLanguageNavigationRegion(context, current);
        if (region == LanguageNavigationRegion.None || region != m_SelectedLanguageRegion)
            return EnterSelectedLanguageRegionDetail(context, eventSystem);

        if (m_SelectedLanguageRegion == LanguageNavigationRegion.Scroll)
            return MoveLanguageScrollSelection(context, direction, eventSystem);

        return true;
    }

    bool TryMoveLanguageRegionSelection(LanguageNavigationContext context, Vector2 direction, EventSystem eventSystem)
    {
        if (context == null)
            return false;

        if (direction.y > 0f)
        {
            if (m_SelectedLanguageRegion != LanguageNavigationRegion.Scroll)
                SetLanguageRegionSelection(context, LanguageNavigationRegion.Scroll, eventSystem, false);
            return true;
        }

        if (direction.y < 0f)
        {
            if (m_SelectedLanguageRegion != LanguageNavigationRegion.Close)
                SetLanguageRegionSelection(context, LanguageNavigationRegion.Close, eventSystem, false);
            return true;
        }

        return true;
    }

    bool EnterSelectedLanguageRegionDetail(LanguageNavigationContext context, EventSystem eventSystem)
    {
        if (context == null || eventSystem == null)
            return false;

        EnsureLanguageNavigationState(context);
        GameObject target = GetLanguageRegionDetailTarget(context, m_SelectedLanguageRegion, eventSystem.currentSelectedGameObject);
        if (target == null)
            return false;

        m_LanguageDetailNavigationActive = true;
        ResetUiNavigationRepeatState();
        SetNavigationSelectedGameObject(eventSystem, target);
        UpdateLanguageRegionHighlight(context, m_SelectedLanguageRegion);
        RememberCurrentSelection(eventSystem);
        return true;
    }

    GameObject GetLanguageRegionDetailTarget(LanguageNavigationContext context, LanguageNavigationRegion region, GameObject current)
    {
        if (context == null)
            return null;

        LanguageNavigationRegion currentRegion = GetLanguageNavigationRegion(context, current);
        if (region == LanguageNavigationRegion.Close && currentRegion == region)
            return current;

        if (region == LanguageNavigationRegion.Scroll &&
            currentRegion == region &&
            context.ScrollRect != null &&
            context.ScrollRect.content != null &&
            current != null &&
            IsSameOrChild(current.transform, context.ScrollRect.content))
        {
            return current;
        }

        switch (region)
        {
            case LanguageNavigationRegion.Scroll:
                GameObject visible = FindBestVisibleScrollTarget(GetLanguageScrollTargets(context), context.ScrollRect);
                if (visible != null)
                    return visible;

                List<GameObject> targets = GetLanguageScrollTargets(context);
                return targets.Count > 0 ? targets[0] : null;
            case LanguageNavigationRegion.Close:
                return context.CloseButton != null ? context.CloseButton.gameObject : null;
        }

        return null;
    }

    LanguageNavigationRegion GetLanguageNavigationRegion(LanguageNavigationContext context, GameObject selected)
    {
        if (context == null || selected == null)
            return LanguageNavigationRegion.None;

        if (context.CloseButton != null && IsSameOrChild(selected.transform, context.CloseButton.transform))
            return LanguageNavigationRegion.Close;

        if (context.ScrollRect != null &&
            (IsSameOrChild(selected.transform, context.ScrollRect.transform) ||
             (context.ScrollRect.content != null && IsSameOrChild(selected.transform, context.ScrollRect.content))))
        {
            return LanguageNavigationRegion.Scroll;
        }

        return LanguageNavigationRegion.None;
    }

    bool MoveLanguageScrollSelection(LanguageNavigationContext context, Vector2 direction, EventSystem eventSystem)
    {
        if (context == null || eventSystem == null)
            return false;

        List<GameObject> targets = GetLanguageScrollTargets(context);
        if (targets.Count == 0)
            return false;

        GameObject current = eventSystem.currentSelectedGameObject;
        int currentIndex = targets.IndexOf(current);
        if (currentIndex < 0)
            currentIndex = direction.y > 0f ? targets.Count : -1;

        int nextIndex = currentIndex;
        if (direction.y > 0f)
            nextIndex--;
        else if (direction.y < 0f)
            nextIndex++;
        else if (direction.x != 0f)
        {
            int fallbackIndex = Mathf.Clamp(currentIndex, 0, targets.Count - 1);
            GameObject directional = FindNavigationTargetInDirection(current != null ? current : targets[fallbackIndex], direction, targets);
            if (directional != null)
                nextIndex = targets.IndexOf(directional);
        }

        nextIndex = Mathf.Clamp(nextIndex, 0, targets.Count - 1);
        SetNavigationSelectedGameObject(eventSystem, targets[nextIndex]);
        return true;
    }

    List<GameObject> GetLanguageScrollTargets(LanguageNavigationContext context)
    {
        var targets = new List<GameObject>();
        if (context?.ScrollRect == null || context.ScrollRect.content == null)
            return targets;

        AddEventTriggerTargets(context.ScrollRect.content, targets);
        AddSelectableTargets(context.ScrollRect.content, targets);
        SortNavigationTargetsTopToBottom(targets);
        return targets;
    }

    void HandleLanguageRightStickScroll(LanguageNavigationContext context, EventSystem eventSystem)
    {
        if (context?.ScrollRect == null)
            return;

        Vector2 raw = ReadControllerVectorFallback(false);
        if (raw.sqrMagnitude < m_UiNavigationDeadzone * m_UiNavigationDeadzone)
            return;

        ScrollRect scrollRect = context.ScrollRect;
        float delta = m_SettingRightStickScrollSpeed * Time.unscaledDeltaTime;
        bool hasScrollInput = false;

        if (scrollRect.vertical && Mathf.Abs(raw.y) >= UI_NAVIGATE_MIN_COMPONENT)
        {
            hasScrollInput = true;
            float next = Mathf.Clamp01(scrollRect.verticalNormalizedPosition + raw.y * delta);
            if (!Mathf.Approximately(next, scrollRect.verticalNormalizedPosition))
                scrollRect.verticalNormalizedPosition = next;
        }

        if (scrollRect.horizontal && Mathf.Abs(raw.x) >= UI_NAVIGATE_MIN_COMPONENT)
        {
            hasScrollInput = true;
            float next = Mathf.Clamp01(scrollRect.horizontalNormalizedPosition + raw.x * delta);
            if (!Mathf.Approximately(next, scrollRect.horizontalNormalizedPosition))
                scrollRect.horizontalNormalizedPosition = next;
        }

        if (!hasScrollInput)
            return;

        ClearLanguageScrollNavigationHover(context, eventSystem);
        ResetLanguageScrollItemHighlights();
        scrollRect.velocity = Vector2.zero;
    }

    bool SendSettingContentMove(SettingNavigationContext context, GameObject current, Vector2 direction, EventSystem eventSystem)
    {
        if (context == null || current == null || eventSystem == null)
            return false;

        AxisEventData axisData = new AxisEventData(eventSystem);
        axisData.moveVector = direction;
        axisData.moveDir = GetMoveDirection(direction);

        GameObject before = eventSystem.currentSelectedGameObject != null ? eventSystem.currentSelectedGameObject : current;
        ExecuteEvents.Execute(current, axisData, ExecuteEvents.moveHandler);

        GameObject after = eventSystem.currentSelectedGameObject;
        if (after != null && after != before)
        {
            if (GetSettingNavigationRegion(context, after) == SettingNavigationRegion.Content)
            {
                SetNavigationSelectedGameObject(eventSystem, after);
                EnsureSettingContentSelectionVisible(context, after);
            }
            else
            {
                SetNavigationSelectedGameObject(eventSystem, before);
            }
        }

        return true;
    }

    void EnsureSettingContentSelectionVisible(SettingNavigationContext context, GameObject target)
    {
        if (context == null || target == null || GetSettingNavigationRegion(context, target) != SettingNavigationRegion.Content)
            return;

        ScrollRect scrollRect = FindSettingScrollRect(context);
        if (scrollRect == null || !IsScrollRectTarget(scrollRect, target))
        {
            UpdateSettingItemHighlight(context, target, true);
            return;
        }

        if (IsScrollTargetFullyVisible(target, scrollRect))
        {
            UpdateSettingItemHighlight(context, target, true);
            return;
        }

        SmoothScrollToRevealSettingTarget(context, scrollRect, target);
    }

    void SmoothScrollToRevealSettingTarget(SettingNavigationContext context, ScrollRect scrollRect, GameObject target)
    {
        RectTransform targetRect = target != null ? target.transform as RectTransform : null;
        if (context == null || scrollRect == null || targetRect == null || scrollRect.content == null)
            return;

        if (!TryGetContentAnchoredPositionToReveal(scrollRect, targetRect, out Vector2 targetPosition))
        {
            UpdateSettingItemHighlight(context, target, true);
            return;
        }

        m_SettingRightStickScrollActive = false;
        m_SettingAutoScrollTween?.Kill();
        scrollRect.velocity = Vector2.zero;

        RectTransform content = scrollRect.content;
        m_SettingAutoScrollTween = DOTween.To(
                () => content.anchoredPosition,
                value =>
                {
                    content.anchoredPosition = value;
                    scrollRect.velocity = Vector2.zero;
                    UpdateSettingItemHighlight(context, target, true);
                },
                targetPosition,
                0.18f)
            .SetEase(Ease.OutCubic)
            .SetUpdate(true)
            .OnComplete(() =>
            {
                scrollRect.velocity = Vector2.zero;
                UpdateSettingItemHighlight(context, target, true);
            });
    }

    bool TryGetContentAnchoredPositionToReveal(ScrollRect scrollRect, RectTransform target, out Vector2 targetPosition)
    {
        targetPosition = Vector2.zero;
        RectTransform viewport = scrollRect != null
            ? (scrollRect.viewport != null ? scrollRect.viewport : scrollRect.transform as RectTransform)
            : null;
        RectTransform content = scrollRect != null ? scrollRect.content : null;

        if (viewport == null || content == null || target == null)
            return false;

        if (!TryGetRectBoundsInSpace(target, viewport, out Rect targetBounds))
            return false;

        Rect viewportRect = viewport.rect;
        Vector2 viewportDelta = Vector2.zero;

        if (scrollRect.vertical)
        {
            if (targetBounds.yMax > viewportRect.yMax)
                viewportDelta.y = viewportRect.yMax - targetBounds.yMax;
            else if (targetBounds.yMin < viewportRect.yMin)
                viewportDelta.y = viewportRect.yMin - targetBounds.yMin;
        }

        if (scrollRect.horizontal)
        {
            if (targetBounds.xMin < viewportRect.xMin)
                viewportDelta.x = viewportRect.xMin - targetBounds.xMin;
            else if (targetBounds.xMax > viewportRect.xMax)
                viewportDelta.x = viewportRect.xMax - targetBounds.xMax;
        }

        if (viewportDelta.sqrMagnitude <= 0.0001f)
            return false;

        RectTransform contentParent = content.parent as RectTransform;
        if (contentParent != null)
        {
            Vector3 worldStart = viewport.TransformPoint(Vector3.zero);
            Vector3 worldEnd = viewport.TransformPoint(new Vector3(viewportDelta.x, viewportDelta.y, 0f));
            Vector2 parentDelta = (Vector2)contentParent.InverseTransformPoint(worldEnd) - (Vector2)contentParent.InverseTransformPoint(worldStart);
            targetPosition = content.anchoredPosition + parentDelta;
        }
        else
        {
            targetPosition = content.anchoredPosition + viewportDelta;
        }

        return true;
    }

    MoveDirection GetMoveDirection(Vector2 direction)
    {
        if (Mathf.Abs(direction.x) > Mathf.Abs(direction.y))
            return direction.x > 0f ? MoveDirection.Right : MoveDirection.Left;

        return direction.y > 0f ? MoveDirection.Up : MoveDirection.Down;
    }

    bool TryGetActiveSettingNavigationContext(out SettingNavigationContext context)
    {
        context = null;

        // 設定画面はレトロ設定レイアウトの空間ナビを使う。
        return false;
    }

    void ResolveSettingNavigationReferences(
        Transform root,
        ref RectTransform footerContainer,
        ref RectTransform regionHighlight,
        ref RectTransform itemHighlight)
    {
        footerContainer = ResolveSettingChildRect(footerContainer, root, SETTING_FOOTER_CONTAINER_NAME, SETTING_FOOTER_CONTAINER_ALT_NAME);
        regionHighlight = ResolveSettingChildRect(regionHighlight, root, SETTING_REGION_HIGHLIGHT_NAME);
        itemHighlight = ResolveSettingChildRect(itemHighlight, root, SETTING_ITEM_HIGHLIGHT_NAME);
        ConfigureNavigationHighlight(regionHighlight);
        ConfigureNavigationHighlight(itemHighlight);
    }

    RectTransform ResolveSettingChildRect(RectTransform inspectorValue, Transform root, params string[] childNames)
    {
        if (inspectorValue != null)
            return inspectorValue;

        if (childNames == null)
            return null;

        for (int i = 0; i < childNames.Length; i++)
        {
            RectTransform rect = FindSettingChildRect(root, childNames[i]);
            if (rect != null)
                return rect;
        }

        return null;
    }

    Button ResolveSettingChildButton(Button inspectorValue, Transform root, string childName)
    {
        if (inspectorValue != null)
            return inspectorValue;

        RectTransform rect = FindSettingChildRect(root, childName);
        if (rect == null)
            return null;

        Button button = rect.GetComponent<Button>();
        return button != null ? button : rect.GetComponentInChildren<Button>(true);
    }

    void ConfigureNavigationHighlight(RectTransform highlight)
    {
        if (highlight == null)
            return;

        Graphic[] graphics = highlight.GetComponentsInChildren<Graphic>(true);
        for (int i = 0; i < graphics.Length; i++)
        {
            if (graphics[i] != null)
                graphics[i].raycastTarget = false;
        }
    }

    RectTransform FindSettingChildRect(Transform root, string childName)
    {
        if (root == null || string.IsNullOrEmpty(childName))
            return null;

        RectTransform[] rects = root.GetComponentsInChildren<RectTransform>(true);
        for (int i = 0; i < rects.Length; i++)
        {
            if (rects[i] != null && rects[i].name == childName)
                return rects[i];
        }

        return null;
    }

    bool IsSettingNavigationObjectInScope(SettingNavigationContext context, GameObject target)
    {
        return context?.Root != null &&
               target != null &&
               IsSameOrChild(target.transform, context.Root);
    }

    SettingNavigationRegion GetSettingNavigationRegion(SettingNavigationContext context, GameObject selected)
    {
        if (context == null || selected == null)
            return SettingNavigationRegion.None;

        if (context.TabButtons != null)
        {
            for (int i = 0; i < context.TabButtons.Length; i++)
            {
                if (context.TabButtons[i] != null && IsSameOrChild(selected.transform, context.TabButtons[i].transform))
                    return SettingNavigationRegion.Tabs;
            }
        }

        if ((context.ApplyButton != null && IsSameOrChild(selected.transform, context.ApplyButton.transform)) ||
            (context.CloseButton != null && IsSameOrChild(selected.transform, context.CloseButton.transform)) ||
            (context.BackStartDisplayButton != null && IsSameOrChild(selected.transform, context.BackStartDisplayButton.transform)))
            return SettingNavigationRegion.Footer;

        if (context.FooterContainer != null && IsSameOrChild(selected.transform, context.FooterContainer))
            return SettingNavigationRegion.Footer;

        RectTransform content = GetActiveSettingElementGroup(context);
        if (content != null && IsSameOrChild(selected.transform, content))
            return SettingNavigationRegion.Content;

        return SettingNavigationRegion.None;
    }

    bool MoveSettingContentVertical(SettingNavigationContext context, float yDirection, EventSystem eventSystem)
    {
        if (context == null || eventSystem == null)
            return false;

        List<GameObject> contentTargets = GetSettingContentTargets(context);
        if (contentTargets.Count == 0)
            return false;

        GameObject current = eventSystem.currentSelectedGameObject;
        int currentIndex = contentTargets.IndexOf(current);
        if (currentIndex < 0)
            currentIndex = yDirection > 0f ? contentTargets.Count : -1;

        int nextIndex = currentIndex + (yDirection > 0f ? -1 : 1);

        // 左スティックは区間を跨がないため、リストの端に達したらそこで止める
        if (nextIndex < 0)
            nextIndex = 0;
        if (nextIndex >= contentTargets.Count)
            nextIndex = contentTargets.Count - 1;

        if (nextIndex == currentIndex && current != null)
            return true; // 既に端にいて移動しなかった場合でも入力を消費する

        SetNavigationSelectedGameObject(eventSystem, contentTargets[nextIndex]);
        EnsureSettingContentSelectionVisible(context, contentTargets[nextIndex]);
        return true;
    }

    bool MoveSettingRowHorizontal(SettingNavigationContext context, SettingNavigationRegion region, float xDirection, EventSystem eventSystem)
    {
        if (context == null || eventSystem == null)
            return false;

        if (region == SettingNavigationRegion.Tabs)
        {
            if (context.TabButtons == null || context.TabButtons.Length == 0)
                return false;

            int currentIndex = GetSelectedSettingTabIndex(context, eventSystem.currentSelectedGameObject);
            if (currentIndex < 0)
                currentIndex = Mathf.Clamp(context.TabIndex, 0, context.TabButtons.Length - 1);

            int nextIndex = Mathf.Clamp(currentIndex + (xDirection > 0f ? 1 : -1), 0, context.TabButtons.Length - 1);
            if (nextIndex == currentIndex)
                return true;

            // ★ ここにあった SettingTab(nextIndex) の即時切り替え処理を削除しました。
            // これにより、フォーカスだけが移動し、Aボタンを押した時のみ中身が切り替わります。

            if (context.TabButtons[nextIndex] != null)
                SetNavigationSelectedGameObject(eventSystem, context.TabButtons[nextIndex].gameObject);
            return true;
        }

        if (region == SettingNavigationRegion.Footer)
        {
            List<GameObject> footerTargets = GetSettingFooterTargets(context);
            if (footerTargets.Count == 0)
                return false;

            int currentIndex = footerTargets.IndexOf(eventSystem.currentSelectedGameObject);
            if (currentIndex < 0)
                currentIndex = 0;

            int nextIndex = Mathf.Clamp(currentIndex + (xDirection > 0f ? 1 : -1), 0, footerTargets.Count - 1);
            SetNavigationSelectedGameObject(eventSystem, footerTargets[nextIndex]);
            return true;
        }

        return false;
    }

    List<GameObject> GetSettingContentTargets(SettingNavigationContext context)
    {
        var targets = new List<GameObject>();
        RectTransform contentRoot = GetActiveSettingElementGroup(context);
        if (contentRoot == null)
            return targets;

        AddSelectableTargets(contentRoot, targets);
        // スライダー横の値表示用 TMP_InputField（Navigation.Mode=None を設定済み）は
        // ゲームパッドのフォーカス対象から除外し、決定・上下移動時にスライダー本体だけへ
        // フォーカスが乗るようにする（InputField に乗るとスティックで値調整できないため）
        RemoveNavigationDisabledTargets(targets);
        SortNavigationTargetsTopToBottom(targets);
        return targets;
    }

    /// <summary>
    /// ナビゲーションが無効化された（Navigation.Mode=None）Selectable を
    /// ゲームパッドのフォーカス対象リストから除外する。設定コンテンツの値表示用
    /// TMP_InputField を除外し、スライダー本体だけをフォーカスさせる用途で使う。
    /// </summary>
    void RemoveNavigationDisabledTargets(List<GameObject> targets)
    {
        if (targets == null)
            return;

        for (int i = targets.Count - 1; i >= 0; i--)
        {
            GameObject target = targets[i];
            if (target != null &&
                target.TryGetComponent<Selectable>(out Selectable selectable) &&
                selectable.navigation.mode == Navigation.Mode.None)
            {
                targets.RemoveAt(i);
            }
        }
    }

    List<GameObject> GetSettingFooterTargets(SettingNavigationContext context)
    {
        var targets = new List<GameObject>();
        AddSettingFooterTargets(context, targets);
        SortNavigationTargetsLeftToRight(targets);
        return targets;
    }

    RectTransform GetActiveSettingElementGroup(SettingNavigationContext context)
    {
        if (context == null || context.ElementGroups == null || context.ElementGroups.Length == 0)
            return null;

        int index = context.TabIndex;
        if (index < 0 || index >= context.ElementGroups.Length)
        {
            for (int i = 0; i < context.ElementGroups.Length; i++)
            {
                if (context.ElementGroups[i] != null && context.ElementGroups[i].gameObject.activeInHierarchy)
                    return context.ElementGroups[i];
            }
            index = 0;
        }

        return context.ElementGroups[Mathf.Clamp(index, 0, context.ElementGroups.Length - 1)];
    }

    GameObject GetActiveSettingTabButton(SettingNavigationContext context)
    {
        if (context == null || context.TabButtons == null || context.TabButtons.Length == 0)
            return null;

        int index = Mathf.Clamp(context.TabIndex, 0, context.TabButtons.Length - 1);
        Button tab = context.TabButtons[index];
        return tab != null && tab.gameObject.activeInHierarchy ? tab.gameObject : null;
    }

    int GetSelectedSettingTabIndex(SettingNavigationContext context, GameObject selected)
    {
        if (context == null || context.TabButtons == null || selected == null)
            return -1;

        for (int i = 0; i < context.TabButtons.Length; i++)
        {
            if (context.TabButtons[i] != null && IsSameOrChild(selected.transform, context.TabButtons[i].transform))
                return i;
        }

        return -1;
    }

    bool IsActiveSettingTab(GameObject target)
    {
        if (target == null || !TryGetActiveSettingNavigationContext(out SettingNavigationContext context))
            return false;

        GameObject activeTab = GetActiveSettingTabButton(context);
        return activeTab != null && (target == activeTab || IsSameOrChild(target.transform, activeTab.transform));
    }

    void SortNavigationTargetsTopToBottom(List<GameObject> targets)
    {
        targets.Sort((a, b) =>
        {
            TryGetNavigationTargetCenter(a, out Vector2 aCenter);
            TryGetNavigationTargetCenter(b, out Vector2 bCenter);
            int y = bCenter.y.CompareTo(aCenter.y);
            return y != 0 ? y : aCenter.x.CompareTo(bCenter.x);
        });
    }

    void SortNavigationTargetsLeftToRight(List<GameObject> targets)
    {
        targets.Sort((a, b) =>
        {
            TryGetNavigationTargetCenter(a, out Vector2 aCenter);
            TryGetNavigationTargetCenter(b, out Vector2 bCenter);
            int x = aCenter.x.CompareTo(bCenter.x);
            return x != 0 ? x : bCenter.y.CompareTo(aCenter.y);
        });
    }

    bool IsSameOrChild(Transform child, Transform parent)
    {
        return child != null && parent != null && (child == parent || child.IsChildOf(parent));
    }

    void SetNavigationSelectedGameObject(EventSystem eventSystem, GameObject selected)
    {
        if (eventSystem == null || selected == null)
            return;

        GameObject previous = eventSystem.currentSelectedGameObject;
        if (previous != selected)
            eventSystem.SetSelectedGameObject(selected);

        m_LastUiInputUsesPointer = false;
        UpdateNavigationHover(selected);
        RevealInventoryHudSelection(selected);
        m_ShopSideLayout?.RevealListSelection(selected);
        m_MiningSideLayout?.RevealListSelection(selected);
    }

    void UpdateSettingRegionHighlight(GameObject selected)
    {
        if (m_SuppressSettingRegionHighlightUntilNavigation)
        {
            HideSettingRegionHighlights();
            return;
        }

        if (!ShouldShowControllerNavigationHighlights())
        {
            HideSettingRegionHighlights();
            return;
        }

        if (!TryGetActiveSettingNavigationContext(out SettingNavigationContext context))
        {
            HideSettingRegionHighlights();
            return;
        }

        EnsureSettingNavigationState(context);
        SettingNavigationRegion selectedRegion = GetSettingNavigationRegion(context, selected);

        if (m_SettingDetailNavigationActive &&
            selectedRegion != SettingNavigationRegion.None &&
            selectedRegion != m_SelectedSettingRegion)
        {
            m_SelectedSettingRegion = selectedRegion;
        }

        if (m_SelectedSettingRegion == SettingNavigationRegion.None)
        {
            HideSettingHighlights(context);
            return;
        }

        UpdateSettingRegionHighlight(context, m_SelectedSettingRegion);

        if (m_SettingRightStickScrollActive)
            HideSettingRegionHighlight(context.ItemHighlight);
        else if (m_SettingDetailNavigationActive && selected != null && GetSettingNavigationRegion(context, selected) == m_SelectedSettingRegion)
            UpdateSettingItemHighlight(context, selected);
        else
            HideSettingRegionHighlight(context.ItemHighlight);
    }

    void UpdateSettingRegionHighlight(SettingNavigationContext context, SettingNavigationRegion region)
    {
        if (!ShouldShowControllerNavigationHighlights())
        {
            HideSettingHighlights(context);
            return;
        }

        RectTransform highlight = context?.RegionHighlight;
        if (highlight == null)
            return;

        if (!TryGetSettingRegionHighlightBounds(context, region, highlight, out Vector3 targetCenter, out Vector2 targetSize))
        {
            highlight.gameObject.SetActive(false);
            return;
        }

        targetSize = GetAdjustedSettingHighlightSize(targetSize, context.RegionHighlightSizeOffset);
        highlight.gameObject.SetActive(true);
        highlight.DOKill();
        highlight.DOMove(targetCenter, 0.25f).SetEase(Ease.OutCubic);
        highlight.DOSizeDelta(targetSize, 0.25f).SetEase(Ease.OutCubic);
    }

    void UpdateLanguageRegionHighlight(GameObject selected)
    {
        if (!ShouldShowControllerNavigationHighlights())
        {
            HideLanguageHighlights();
            return;
        }

        if (!TryGetActiveLanguageNavigationContext(out LanguageNavigationContext context))
        {
            HideLanguageHighlights();
            return;
        }

        EnsureLanguageNavigationState(context);
        LanguageNavigationRegion selectedRegion = GetLanguageNavigationRegion(context, selected);

        if (m_LanguageDetailNavigationActive &&
            selectedRegion != LanguageNavigationRegion.None &&
            selectedRegion != m_SelectedLanguageRegion)
        {
            m_SelectedLanguageRegion = selectedRegion;
        }

        if (m_SelectedLanguageRegion == LanguageNavigationRegion.None)
        {
            HideLanguageHighlights(context);
            return;
        }

        UpdateLanguageRegionHighlight(context, m_SelectedLanguageRegion);
    }

    void UpdateLanguageRegionHighlight(LanguageNavigationContext context, LanguageNavigationRegion region)
    {
        if (!ShouldShowControllerNavigationHighlights())
        {
            HideLanguageHighlights(context);
            return;
        }

        RectTransform highlight = context?.RegionHighlight;
        if (highlight == null)
            return;

        RectTransform target = GetLanguageRegionRect(context, region);
        if (!TryGetRectTransformBounds(target, highlight, out Vector3 targetCenter, out Vector2 targetSize))
        {
            highlight.gameObject.SetActive(false);
            return;
        }

        highlight.gameObject.SetActive(true);
        highlight.DOKill();
        highlight.DOMove(targetCenter, 0.25f).SetEase(Ease.OutCubic);
        highlight.DOSizeDelta(targetSize, 0.25f).SetEase(Ease.OutCubic);
    }

    RectTransform GetLanguageRegionRect(LanguageNavigationContext context, LanguageNavigationRegion region)
    {
        if (context == null)
            return null;

        switch (region)
        {
            case LanguageNavigationRegion.Scroll:
                return context.ScrollRect != null ? context.ScrollRect.transform as RectTransform : null;
            case LanguageNavigationRegion.Close:
                return context.CloseButton != null ? context.CloseButton.transform as RectTransform : null;
            default:
                return null;
        }
    }

    void UpdateSettingItemHighlight(SettingNavigationContext context, GameObject selected, bool immediate = false)
    {
        RectTransform highlight = context?.ItemHighlight;
        RectTransform selectedRect = selected != null ? selected.transform as RectTransform : null;
        if (highlight == null)
            return;

        if (!ShouldShowControllerNavigationHighlights())
        {
            HideSettingRegionHighlight(highlight);
            return;
        }

        if (selectedRect == null)
        {
            RestoreItemHighlightParent(highlight);
            highlight.gameObject.SetActive(false);
            return;
        }

        ApplyItemHighlightMaskParent(highlight, selectedRect);

        if (!TryGetRectTransformBounds(selectedRect, highlight, out Vector3 targetCenter, out Vector2 targetSize))
        {
            RestoreItemHighlightParent(highlight);
            highlight.gameObject.SetActive(false);
            return;
        }

        targetSize = GetAdjustedSettingHighlightSize(targetSize, context.ItemHighlightSizeOffset);
        highlight.gameObject.SetActive(true);
        highlight.DOKill();
        if (immediate)
        {
            highlight.position = targetCenter;
            highlight.sizeDelta = targetSize;
            return;
        }

        highlight.DOMove(targetCenter, 0.12f).SetEase(Ease.OutCubic);
        highlight.DOSizeDelta(targetSize, 0.12f).SetEase(Ease.OutCubic);
    }

    Vector2 GetAdjustedSettingHighlightSize(Vector2 measuredSize, Vector2 offset)
    {
        return new Vector2(
            Mathf.Max(1f, measuredSize.x + offset.x),
            Mathf.Max(1f, measuredSize.y + offset.y));
    }

    void ApplyItemHighlightMaskParent(RectTransform highlight, RectTransform selectedRect)
    {
        if (highlight == null || selectedRect == null)
            return;

        RectMask2D mask = selectedRect.GetComponentInParent<RectMask2D>();
        RectTransform maskRect = mask != null ? mask.transform as RectTransform : null;
        if (maskRect == null)
        {
            RestoreItemHighlightParent(highlight);
            return;
        }

        RememberItemHighlightOriginalParent(highlight);
        if (highlight.parent != maskRect)
        {
            highlight.SetParent(maskRect, true);
            highlight.SetAsLastSibling();
        }
    }

    void RememberItemHighlightOriginalParent(RectTransform highlight)
    {
        if (highlight == null || m_ItemHighlightOriginalParents.ContainsKey(highlight))
            return;

        m_ItemHighlightOriginalParents[highlight] = highlight.parent as RectTransform;
        m_ItemHighlightOriginalSiblingIndexes[highlight] = highlight.GetSiblingIndex();
    }

    void RestoreItemHighlightParent(RectTransform highlight)
    {
        if (highlight == null || !m_ItemHighlightOriginalParents.TryGetValue(highlight, out RectTransform originalParent))
            return;

        if (highlight.parent != originalParent)
            highlight.SetParent(originalParent, true);

        if (m_ItemHighlightOriginalSiblingIndexes.TryGetValue(highlight, out int siblingIndex) && originalParent != null)
            highlight.SetSiblingIndex(Mathf.Clamp(siblingIndex, 0, originalParent.childCount - 1));

        m_ItemHighlightOriginalParents.Remove(highlight);
        m_ItemHighlightOriginalSiblingIndexes.Remove(highlight);
    }

    bool TryGetSettingRegionHighlightBounds(SettingNavigationContext context, SettingNavigationRegion region, RectTransform highlight, out Vector3 center, out Vector2 size)
    {
        center = Vector3.zero;
        size = Vector2.zero;

        if (context == null || highlight == null)
            return false;

        switch (region)
        {
            case SettingNavigationRegion.Tabs:
                return TryGetRectTransformBounds(GetCommonParentRect(context.TabButtons), highlight, out center, out size);
            case SettingNavigationRegion.Content:
                if (TryGetRectTransformBounds(GetActiveSettingElementGroup(context), highlight, out center, out size) &&
                    !IsHighlightBoundsSameAsRoot(context, highlight, size))
                    return true;

                return TryGetGameObjectBounds(GetSettingContentTargets(context), highlight, out center, out size);
            case SettingNavigationRegion.Footer:
                return TryGetGameObjectBounds(GetSettingFooterTargets(context), highlight, out center, out size);
        }

        return false;
    }

    bool TryGetRectTransformBounds(RectTransform rect, RectTransform highlight, out Vector3 center, out Vector2 size)
    {
        center = Vector3.zero;
        size = Vector2.zero;

        if (rect == null)
            return false;

        Vector3[] corners = new Vector3[4];
        rect.GetWorldCorners(corners);
        center = (corners[0] + corners[2]) * 0.5f;
        size = GetHighlightLocalSize(highlight, corners);
        return true;
    }

    bool TryGetGameObjectBounds(List<GameObject> targets, RectTransform highlight, out Vector3 center, out Vector2 size)
    {
        center = Vector3.zero;
        size = Vector2.zero;

        if (targets == null || targets.Count == 0 || highlight == null)
            return false;

        RectTransform highlightParent = highlight.parent as RectTransform;
        Vector2 min = new Vector2(float.MaxValue, float.MaxValue);
        Vector2 max = new Vector2(float.MinValue, float.MinValue);
        Vector3 worldMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        Vector3 worldMax = new Vector3(float.MinValue, float.MinValue, float.MinValue);
        bool found = false;

        for (int i = 0; i < targets.Count; i++)
        {
            if (targets[i] == null || !targets[i].activeInHierarchy)
                continue;

            RectTransform rect = targets[i].transform as RectTransform;
            if (rect == null)
                continue;

            Vector3[] corners = new Vector3[4];
            rect.GetWorldCorners(corners);
            for (int j = 0; j < corners.Length; j++)
            {
                worldMin = Vector3.Min(worldMin, corners[j]);
                worldMax = Vector3.Max(worldMax, corners[j]);

                Vector2 localPoint = highlightParent != null
                    ? (Vector2)highlightParent.InverseTransformPoint(corners[j])
                    : new Vector2(corners[j].x, corners[j].y);
                min = Vector2.Min(min, localPoint);
                max = Vector2.Max(max, localPoint);
            }

            found = true;
        }

        if (!found)
            return false;

        center = (worldMin + worldMax) * 0.5f;
        size = max - min;
        return true;
    }

    bool IsHighlightBoundsSameAsRoot(SettingNavigationContext context, RectTransform highlight, Vector2 size)
    {
        if (context?.Root == null || highlight == null)
            return false;

        RectTransform rootRect = context.Root as RectTransform;
        if (rootRect == null)
            return false;

        if (!TryGetRectTransformBounds(rootRect, highlight, out _, out Vector2 rootSize))
            return false;

        const float SIZE_EPSILON = 1f;
        return Mathf.Abs(rootSize.x - size.x) <= SIZE_EPSILON &&
               Mathf.Abs(rootSize.y - size.y) <= SIZE_EPSILON;
    }

    Vector2 GetHighlightLocalSize(RectTransform highlight, Vector3[] worldCorners)
    {
        if (highlight == null || worldCorners == null || worldCorners.Length == 0)
            return Vector2.zero;

        RectTransform highlightParent = highlight.parent as RectTransform;
        Vector2 min = new Vector2(float.MaxValue, float.MaxValue);
        Vector2 max = new Vector2(float.MinValue, float.MinValue);

        for (int i = 0; i < worldCorners.Length; i++)
        {
            Vector2 localPoint = highlightParent != null
                ? (Vector2)highlightParent.InverseTransformPoint(worldCorners[i])
                : new Vector2(worldCorners[i].x, worldCorners[i].y);
            min = Vector2.Min(min, localPoint);
            max = Vector2.Max(max, localPoint);
        }

        return max - min;
    }

    RectTransform GetCommonParentRect(params Selectable[] selectables)
    {
        if (selectables == null)
            return null;

        for (int i = 0; i < selectables.Length; i++)
        {
            Selectable selectable = selectables[i];
            if (selectable == null || !selectable.gameObject.activeInHierarchy)
                continue;

            RectTransform parentRect = GetParentRect(selectable.transform as RectTransform);
            if (parentRect != null)
                return parentRect;
        }

        return null;
    }

    RectTransform GetParentRect(RectTransform rect)
    {
        if (rect == null)
            return null;

        RectTransform parentRect = rect.parent as RectTransform;
        return parentRect != null ? parentRect : rect;
    }

    void HideSettingRegionHighlights()
    {
        HideSettingRegionHighlight(StartScene.SettingRegionHighlight);
        HideSettingRegionHighlight(StartScene.SettingItemHighlight);
        HideSettingRegionHighlight(Fixed.SettingSet?.SettingRegionHighlight);
        HideSettingRegionHighlight(Fixed.SettingSet?.SettingItemHighlight);
    }

    void HideSettingHighlights(SettingNavigationContext context)
    {
        if (context == null)
        {
            HideSettingRegionHighlights();
            return;
        }

        HideSettingRegionHighlight(context.RegionHighlight);
        HideSettingRegionHighlight(context.ItemHighlight);
    }

    void HideLanguageHighlights()
    {
        HideSettingRegionHighlight(StartScene.LanguageRegionHighlight);
        HideSettingRegionHighlight(StartScene.LanguageItemHighlight);
    }

    void HideLanguageHighlights(LanguageNavigationContext context)
    {
        if (context == null)
        {
            HideLanguageHighlights();
            return;
        }

        HideSettingRegionHighlight(context.RegionHighlight);
        HideSettingRegionHighlight(StartScene.LanguageItemHighlight);
    }

    void HideSettingRegionHighlight(RectTransform highlight)
    {
        if (highlight == null)
            return;

        highlight.DOKill();
        RestoreItemHighlightParent(highlight);
        highlight.gameObject.SetActive(false);
    }

    void UpdateNavigationHover(GameObject selected)
    {
        EventSystem eventSystem = EventSystem.current;

        if (m_NavigationHoveredObject != null && m_NavigationHoveredObject != selected)
        {
            // [修正] カーソルが外れた時のイベントを発火
            if (m_NavigationHoveredObjectHasPointerHover)
                ExecuteEvents.Execute(m_NavigationHoveredObject, CreateNavigationPointerEventData(eventSystem, m_NavigationHoveredObject), ExecuteEvents.pointerExitHandler);

            ApplyCasinoNavigationHighlight(m_NavigationHoveredObject, false);
            ApplyHomeNavigationHighlight(m_NavigationHoveredObject, false);
            m_NavigationHoveredObjectHasPointerHover = false;
        }

        if (selected != null && m_NavigationHoveredObject != selected)
        {
            // [修正] カーソルが乗った時のイベントを発火
            m_NavigationHoveredObjectHasPointerHover = ShouldSendNavigationPointerHover(selected);
            if (m_NavigationHoveredObjectHasPointerHover)
                ExecuteEvents.Execute(selected, CreateNavigationPointerEventData(eventSystem, selected), ExecuteEvents.pointerEnterHandler);

            ApplyCasinoNavigationHighlight(selected, true);
            ApplyHomeNavigationHighlight(selected, true);
        }

        m_NavigationHoveredObject = selected;

        UpdateSettingRegionHighlight(selected);
        UpdateLanguageRegionHighlight(selected);
    }

    void ClearNavigationHover()
    {
        if (m_NavigationHoveredObject == null)
            return;

        EventSystem eventSystem = EventSystem.current;

        // [修正] カーソルが外れた時のイベントを発火
        if (m_NavigationHoveredObjectHasPointerHover)
            ExecuteEvents.Execute(m_NavigationHoveredObject, CreateNavigationPointerEventData(eventSystem, m_NavigationHoveredObject), ExecuteEvents.pointerExitHandler);

        ApplyCasinoNavigationHighlight(m_NavigationHoveredObject, false);
        ApplyHomeNavigationHighlight(m_NavigationHoveredObject, false);
        m_NavigationHoveredObject = null;
        m_NavigationHoveredObjectHasPointerHover = false;

        UpdateSettingRegionHighlight(null);
        UpdateLanguageRegionHighlight(null);
    }

    bool ShouldSendNavigationPointerHover(GameObject selected)
    {
        if (selected == null)
            return false;

        if (TryGetActiveSettingNavigationContext(out SettingNavigationContext context) &&
            GetSettingNavigationRegion(context, selected) != SettingNavigationRegion.None)
        {
            return false;
        }

        if (IsGameplayMenuUiTarget(selected))
            return false;

        return true;
    }

    PointerEventData CreateNavigationPointerEventData(EventSystem eventSystem, GameObject target)
    {
        PointerEventData pointerData = new PointerEventData(eventSystem);
        pointerData.pointerEnter = target;
        pointerData.pointerPress = target;
        pointerData.rawPointerPress = target;
        pointerData.button = PointerEventData.InputButton.Left;
        pointerData.position = GetNavigationTargetScreenPosition(target);
        pointerData.pointerCurrentRaycast = new RaycastResult { gameObject = target };
        return pointerData;
    }

    Vector2 GetNavigationTargetScreenPosition(GameObject target)
    {
        if (target == null)
            return GetScreenCenter();

        RectTransform rect = TryGetGameCasinoRect(target, out RectTransform migrated) ? migrated : target.transform as RectTransform;
        if (rect != null)
        {
            Canvas canvas = rect.GetComponentInParent<Canvas>();
            Camera cam = canvas != null && canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : m_UICamera;
            return RectTransformUtility.WorldToScreenPoint(cam, rect.position);
        }

        Camera cam3d = GetNavigationProjectionCamera(target);
        return cam3d != null ? (Vector2)cam3d.WorldToScreenPoint(target.transform.position) : GetScreenCenter();
    }

    void ApplyLanguageNavigationHighlight(GameObject target, bool selected, bool immediate = false)
    {
        if (target == null || StartScene.LanguageScrollRect == null || StartScene.LanguageScrollRect.content == null)
            return;
        if (!target.transform.IsChildOf(StartScene.LanguageScrollRect.content))
            return;

        // レトロ行の反転表現は RetroMenuRow が担当するため、拡大は行わない
        RectTransform rect = target.transform as RectTransform;
        if (!m_UseRetroTitleRows && rect != null)
        {
            DOTween.Kill(rect);
            if (immediate)
                rect.localScale = selected ? Vector3.one * m_StartButtonHoverScale : Vector3.one;
            else
                rect.DOScale(selected ? Vector3.one * m_StartButtonHoverScale : Vector3.one, m_StartButtonAnimationDuration)
                    .SetEase(Ease.OutQuad);
        }

        Image image = target.GetComponent<Image>();
        Material mat = image != null ? image.material : null;
        if (mat == null || !mat.HasProperty("_BaseColor"))
            return;

        DOTween.Kill(mat);
        if (immediate)
        {
            Color baseColor = mat.GetColor("_BaseColor");
            baseColor.a = selected ? 1f : 0f;
            mat.SetColor("_BaseColor", baseColor);
            return;
        }

        DOTween.To(
            () => mat.GetColor("_BaseColor").a,
            x =>
            {
                Color baseColor = mat.GetColor("_BaseColor");
                baseColor.a = x;
                mat.SetColor("_BaseColor", baseColor);
            },
            selected ? 1f : 0f,
            m_StartButtonAnimationDuration
        ).SetEase(Ease.OutQuad).SetTarget(mat);
    }

    void ApplyCasinoNavigationHighlight(GameObject target, bool selected)
    {
        if (!IsCasinoPlaying || target == null)
            return;
        if (!IsLikelyCasinoNavigationTarget(target))
            return;

        Transform visual = GetCasinoNavigationHighlightTransform(target);
        if (visual == null)
            return;

        if (IsGamepadActive && IsPlayCardPokerBettingActionTarget(target))
        {
            RestoreCasinoNavigationHighlightScale(visual);
            return;
        }

        if (selected)
        {
            if (!m_CasinoNavigationHighlightScales.ContainsKey(visual))
                m_CasinoNavigationHighlightScales[visual] = visual.localScale;

            KillCasinoNavigationHighlightTween(visual);
            m_CasinoNavigationHighlightTweens[visual] = visual.DOScale(m_CasinoNavigationHighlightScales[visual] * 1.06f, m_StartButtonAnimationDuration)
                .SetEase(Ease.OutQuad);
            return;
        }

        if (m_CasinoNavigationHighlightScales.TryGetValue(visual, out Vector3 originalScale))
        {
            KillCasinoNavigationHighlightTween(visual);
            m_CasinoNavigationHighlightTweens[visual] = visual.DOScale(originalScale, m_StartButtonAnimationDuration)
                .SetEase(Ease.OutQuad)
                .OnComplete(() => m_CasinoNavigationHighlightTweens.Remove(visual));
            m_CasinoNavigationHighlightScales.Remove(visual);
        }
    }

    void RestoreCasinoNavigationHighlightScale(Transform visual)
    {
        if (visual == null || !m_CasinoNavigationHighlightScales.TryGetValue(visual, out Vector3 originalScale))
            return;

        KillCasinoNavigationHighlightTween(visual);
        visual.localScale = originalScale;
        m_CasinoNavigationHighlightScales.Remove(visual);
    }

    bool IsPlayCardPokerBettingActionTarget(GameObject target)
    {
        if (target == null)
            return false;

        ModelUICameraCtrl.PlayCardUI.Porker poker = CameraManager.Instance?.ModelUICameraCtrl?.PlayCard?.PokerGroup;
        if (poker == null || !IsRendererGroupVisible(poker.BettingRoundGroup))
            return false;

        return IsSameOrChild(target.transform, poker.FoldPanel?.transform) ||
               IsSameOrChild(target.transform, poker.CheckPanel?.transform) ||
               IsSameOrChild(target.transform, poker.BetPanel?.transform) ||
               IsSameOrChild(target.transform, poker.CallPanel?.transform) ||
               IsSameOrChild(target.transform, poker.RaisePanel?.transform);
    }

    bool IsPlayCardBlackjackActionTarget(GameObject target)
    {
        if (target == null)
            return false;

        ModelUICameraCtrl.PlayCardUI.Blackjack blackjack = CameraManager.Instance?.ModelUICameraCtrl?.PlayCard?.BlackjackGroup;
        if (blackjack == null || !IsRendererGroupVisible(blackjack.ActionButtonGroup))
            return false;

        return IsSameOrChild(target.transform, blackjack.HitPanel?.transform) ||
               IsSameOrChild(target.transform, blackjack.StandPanel?.transform) ||
               IsSameOrChild(target.transform, blackjack.DoublePanel?.transform) ||
               IsSameOrChild(target.transform, blackjack.SplitPanel?.transform) ||
               IsSameOrChild(target.transform, blackjack.SurrenderPanel?.transform);
    }

    bool TryGetBlackjackActionGroupScreenRect(out Rect screenRect)
    {
        screenRect = default;
        ModelUICameraCtrl.PlayCardUI.Blackjack blackjack = CameraManager.Instance?.ModelUICameraCtrl?.PlayCard?.BlackjackGroup;
        if (blackjack?.ActionButtonGroup == null)
            return false;

        return TryGetScreenRectForObject(blackjack.ActionButtonGroup.gameObject, out screenRect);
    }

    Transform GetCasinoNavigationHighlightTransform(GameObject target)
    {
        if (target == null)
            return null;

        ModelUICameraCtrl model = CameraManager.Instance != null ? CameraManager.Instance.ModelUICameraCtrl : null;
        if (model != null && target.transform.IsChildOf(model.transform) && target.transform.childCount > 0)
            return target.transform.GetChild(0);

        return target.transform;
    }

    void KillCasinoNavigationHighlightTween(Transform visual)
    {
        if (visual == null)
            return;

        if (m_CasinoNavigationHighlightTweens.TryGetValue(visual, out Tween tween))
        {
            tween?.Kill();
            m_CasinoNavigationHighlightTweens.Remove(visual);
        }
    }

    bool IsLikelyCasinoNavigationTarget(GameObject target)
    {
        if (target == null)
            return false;

        ModelUICameraCtrl model = CameraManager.Instance != null ? CameraManager.Instance.ModelUICameraCtrl : null;
        if (model == null)
            return false;

        return target.transform.IsChildOf(model.transform) ||
               (Fixed.CancelSet?.Group != null && target.transform.IsChildOf(Fixed.CancelSet.Group.transform));
    }

    void ApplyHomeNavigationHighlight(GameObject target, bool selected)
    {
        if (IsCasinoPlaying)
            return;

        if (target == null || !IsLikelyHomeNavigationTarget(target))
            return;

        Transform visual = GetHomeNavigationHighlightTransform(target);
        if (visual == null)
            return;

        if (selected)
        {
            if (!m_HomeNavigationHighlightScales.ContainsKey(visual))
                m_HomeNavigationHighlightScales[visual] = visual.localScale;

            KillHomeNavigationHighlightTween(visual);
            m_HomeNavigationHighlightTweens[visual] = visual.DOScale(m_HomeNavigationHighlightScales[visual] * 1.04f, m_StartButtonAnimationDuration)
                .SetEase(Ease.OutQuad);
            return;
        }

        if (m_HomeNavigationHighlightScales.TryGetValue(visual, out Vector3 originalScale))
        {
            KillHomeNavigationHighlightTween(visual);
            m_HomeNavigationHighlightTweens[visual] = visual.DOScale(originalScale, m_StartButtonAnimationDuration)
                .SetEase(Ease.OutQuad)
                .OnComplete(() =>
                {
                    m_HomeNavigationHighlightTweens.Remove(visual);
                    m_HomeNavigationHighlightScales.Remove(visual);
                });
        }
    }

    Transform GetHomeNavigationHighlightTransform(GameObject target)
    {
        BuildIconCtrl buildIcon = target.GetComponentInParent<BuildIconCtrl>();
        if (buildIcon != null)
            return buildIcon.transform;

        ShopIconCtrl shopIcon = target.GetComponentInParent<ShopIconCtrl>();
        if (shopIcon != null)
            return shopIcon.transform;

        MineStatusCtrl mineStatus = target.GetComponentInParent<MineStatusCtrl>();
        if (mineStatus != null)
            return mineStatus.transform;

        if (IsGameplayMenuUiTarget(target))
        {
            Selectable selectable = target.GetComponentInParent<Selectable>();
            if (selectable != null &&
                selectable.transform != m_BuildGroup.BuildDialogueParent &&
                selectable.transform != m_MiningGroup.MiningDialogueParent &&
                selectable.transform != m_ShopGroup.ShopDialogueParent)
            {
                return selectable.transform;
            }

            return null;
        }

        return target.transform;
    }

    void KillHomeNavigationHighlightTween(Transform visual)
    {
        if (visual == null)
            return;

        if (m_HomeNavigationHighlightTweens.TryGetValue(visual, out Tween tween))
        {
            tween?.Kill();
            m_HomeNavigationHighlightTweens.Remove(visual);
        }
    }

    bool IsLikelyHomeNavigationTarget(GameObject target)
    {
        if (target == null)
            return false;

        Transform transform = target.transform;
        return IsSameOrChild(transform, m_NpcDialogueGroup.DialogueParent) ||
               IsSameOrChild(transform, m_BuildContextMenu) ||
               IsSameOrChild(transform, m_BuildGroup.BuildDialogueParent) ||
               IsSameOrChild(transform, m_MiningGroup.MiningDialogueParent) ||
               IsSameOrChild(transform, m_ShopGroup.ShopDialogueParent) ||
               (Fixed.CancelSet?.Group != null && IsSameOrChild(transform, Fixed.CancelSet.Group.transform));
    }

    bool IsGameplayMenuUiTarget(GameObject target)
    {
        if (target == null)
            return false;

        Transform transform = target.transform;
        return IsSameOrChild(transform, m_BuildGroup.BuildDialogueParent) ||
               IsSameOrChild(transform, m_MiningGroup.MiningDialogueParent) ||
               IsSameOrChild(transform, m_ShopGroup.ShopDialogueParent);
    }

    bool IsGameplayMenuContainerNavigationTarget(GameObject target)
    {
        if (target == null)
            return false;
        if (!IsGameplayMenuUiTarget(target))
            return false;

        Transform transform = target.transform;
        if (transform == m_BuildGroup.BuildModeRoot ||
            transform == m_BuildGroup.BuildDialogueParent ||
            transform == m_MiningGroup.MiningDialogueRoot ||
            transform == m_MiningGroup.MiningDialogueParent ||
            transform == m_ShopGroup.ShopDialogueRoot ||
            transform == m_ShopGroup.ShopDialogueParent)
        {
            return true;
        }

        return target.GetComponent<ScrollRect>() != null ||
               target.GetComponent<ScrollRectForwarder>() != null;
    }

    Transform GetActiveNavigationScopeRoot()
    {
        if (IsInventoryHudModalOpen && m_InventoryHudView?.ConfirmRoot != null &&
            m_InventoryHudView.ConfirmRoot.gameObject.activeInHierarchy)
            return m_InventoryHudView.ConfirmRoot;
        if (IsBuildInventoryHudVisible && m_InventoryHudView?.BuildPanel != null &&
            m_InventoryHudView.BuildPanel.gameObject.activeInHierarchy)
            return m_InventoryHudView.BuildPanel;
        if (Fixed.SettingSet?.MenuParentGroup != null && Fixed.SettingSet.MenuParentGroup.gameObject.activeInHierarchy)
            return Fixed.SettingSet.MenuParentGroup.transform;
        if (m_QuestJournalView != null && m_QuestJournalView.gameObject.activeInHierarchy)
            return m_QuestJournalView.transform;
        if (m_RabbitModal != null && m_RabbitModal.gameObject.activeInHierarchy)
            return m_RabbitModal.transform;
        if (m_IsNpcTalking && m_NpcDialogueGroup.DialogueParent != null && m_NpcDialogueGroup.DialogueParent.gameObject.activeInHierarchy)
            return m_NpcDialogueGroup.DialogueParent;
        if (IsContextMenuVisible && m_BuildContextMenu != null && m_BuildContextMenu.gameObject.activeInHierarchy)
            return m_BuildContextMenu;
        if (m_IsShowBuildDialogue && m_BuildGroup.BuildDialogueParent != null && m_BuildGroup.BuildDialogueParent.gameObject.activeInHierarchy)
            return m_BuildGroup.BuildDialogueParent;
        if (m_IsShowMiningDialogue && m_MiningGroup.MiningDialogueParent != null && m_MiningGroup.MiningDialogueParent.gameObject.activeInHierarchy)
            return m_MiningGroup.MiningDialogueParent;
        if (m_IsShowShopDialogue && m_ShopGroup.ShopDialogueParent != null && m_ShopGroup.ShopDialogueParent.gameObject.activeInHierarchy)
            return m_ShopGroup.ShopDialogueParent;
        if (m_IsSessionHudDialogOpen && m_MultiplayerDialogPanel != null &&
            m_MultiplayerDialogPanel.gameObject.activeInHierarchy)
            return m_MultiplayerDialogPanel;
        if (StartScene.SettingDialogue != null && StartScene.SettingDialogue.gameObject.activeInHierarchy)
            return StartScene.SettingDialogue.transform;
        if (StartScene.LanguageDialogue != null && StartScene.LanguageDialogue.gameObject.activeInHierarchy)
            return StartScene.LanguageDialogue.transform;
        if (StartScene.StartDialogue != null && StartScene.StartDialogue.gameObject.activeInHierarchy)
            return StartScene.StartDialogue.transform;
        if (IsCasinoPlaying && CameraManager.Instance?.ModelUICameraCtrl != null)
            return CameraManager.Instance.ModelUICameraCtrl.transform;
        if (IsFixedCancelSetVisible())
            return Fixed.CancelSet.Group.transform;
        return null;
    }
}

using SpaceCasino.UI;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

public partial class UIcanvasCtrl
{
    Button m_TutorialPauseButton;
    Button m_TutorialHelpButton;
    readonly Vector3[] m_TutorialUiCorners = new Vector3[4];

    internal bool IsTutorialRadialVisible => m_IsRadialMenuVisible;

    public bool TutorialOverlayBlocked => IsTitleScreenActive || IsCinematicInputBlocked
        || IsNpcDialogueActive || (m_IsGlobalUiHidden && !IsCasinoPlaying)
        || (m_StoryBubblePanel != null && m_StoryBubblePanel.IsShowing) || StartScene.IsAnimation
        || m_ContextHudControlsExpanded;

    public InputAction TutorialCancelSource => ResolveBuiltInKeyBindingAction(BuiltInKeyBindingAction.Cancel);
    public InputAction CreateTutorialCancelAction() => TutorialCancelSource?.Clone();
    public Vector3 TutorialPlayerPosition => Camera.main != null ? Camera.main.transform.position : Vector3.zero;
    public bool TutorialInteractionAvailable => m_InteractionPromptRoot != null && m_InteractionPromptRoot.activeInHierarchy;
    public bool TutorialPurchaseConfirmationVisible => m_ShopPurchaseConfirmOpen
        && m_InventoryHudView?.IsConfirmationVisible == true;

    public float GetTutorialTopInset(RectTransform overlayCanvas)
    {
        return TryGetTutorialRect(m_OasGameHudView?.LocationRoot, overlayCanvas, out Rect bounds)
            ? Mathf.Max(80, overlayCanvas.rect.yMax - bounds.yMin + 20) : 80;
    }

    public bool TryGetTutorialConfirmationRect(RectTransform overlayCanvas, out Rect bounds)
    {
        bounds = default;
        return TutorialPurchaseConfirmationVisible
            && TryGetTutorialRect(m_InventoryHudView?.ConfirmPanel, overlayCanvas, out bounds);
    }

    bool TryGetTutorialRect(RectTransform source, RectTransform overlayCanvas, out Rect bounds)
    {
        bounds = default;
        if (source == null || overlayCanvas == null || !source.gameObject.activeInHierarchy) return false;
        Canvas sourceCanvas = source.GetComponentInParent<Canvas>();
        if (sourceCanvas == null) return false;
        Camera camera = sourceCanvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : sourceCanvas.worldCamera;
        source.GetWorldCorners(m_TutorialUiCorners);
        Vector2 min = new Vector2(float.MaxValue, float.MaxValue);
        Vector2 max = new Vector2(float.MinValue, float.MinValue);
        foreach (Vector3 corner in m_TutorialUiCorners)
        {
            Vector2 screen = RectTransformUtility.WorldToScreenPoint(camera, corner);
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(overlayCanvas, screen, null, out Vector2 local)) return false;
            min = Vector2.Min(min, local);
            max = Vector2.Max(max, local);
        }
        bounds = Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        return true;
    }

    public bool TryGetTutorialSurfaceDirection(Vector3 destination, out Vector3 directionPoint)
    {
        directionPoint = destination;
        if (!m_IsAtCasinoPlanet || m_CasinoPlanetCtrl == null) return false;
        Vector3 from = TutorialPlayerPosition - m_CasinoPlanetCtrl.transform.position;
        Vector3 to = destination - m_CasinoPlanetCtrl.transform.position;
        if (Vector3.Dot(from.normalized, to.normalized) >= 0) return false;
        // 惑星の裏側を透視した目印にせず、現在地の地表に沿って進む方向を示す。
        Vector3 tangent = Vector3.ProjectOnPlane(to, from.normalized);
        if (tangent.sqrMagnitude < .01f) tangent = Camera.main.transform.right;
        directionPoint = TutorialPlayerPosition + tangent.normalized * 20;
        return true;
    }

    public string GetTutorialTravelDirection(Vector3 destination)
    {
        if (!m_IsAtCasinoPlanet || m_CasinoPlanetCtrl == null || Camera.main == null) return string.Empty;
        Vector3 up = (TutorialPlayerPosition - m_CasinoPlanetCtrl.transform.position).normalized;
        Vector3 forward = Vector3.ProjectOnPlane(Camera.main.transform.forward, up);
        if (forward.sqrMagnitude < .01f) forward = Vector3.ProjectOnPlane(Camera.main.transform.up, up);
        Vector3 toward = Vector3.ProjectOnPlane(destination - TutorialPlayerPosition, up);
        float turn = Vector3.SignedAngle(forward, toward, up);
        return TutorialText.TravelDirection(CurrentLanguage, Mathf.Abs(turn) < 25 ? 0 : Mathf.Abs(turn) > 150 ? 3 : turn < 0 ? 1 : 2);
    }

    public bool IsTutorialServiceQuest(TutorialQuestId id) => id == TutorialQuestId.BuyBuildObject
        || id == TutorialQuestId.ReadStaffRecord || id == TutorialQuestId.EarnIncome
        || (id == TutorialQuestId.BuildAfterReturn && TutorialFlow.Progress?.PurchasedAfterReturn != true);

    // 購入案内だけ左のショップを出す。他のタブや操作禁止状態は通常の条件を守る。
    bool TutorialShopHudRequested => TutorialFlow.Guiding && !TutorialFlow.AllDone
        && (TutorialFlow.Current == TutorialQuestId.BuyBuildObject
            || (TutorialFlow.Current == TutorialQuestId.BuildAfterReturn
                && TutorialFlow.Progress?.PurchasedAfterReturn != true));

    public string GetTutorialServiceHint(TutorialQuestId id)
    {
        if (TutorialPurchaseConfirmationVisible) return TutorialText.ConfirmPurchaseHint(CurrentLanguage);
        if (!IsGameMenuVisible && m_IsShowBuildDialogue
            && (id == TutorialQuestId.Build || id == TutorialQuestId.BuildAfterReturn))
            return TutorialText.BuildPlacementHint(CurrentLanguage);
        if (!IsTutorialServiceQuest(id) || IsGameMenuVisible) return null;
        bool mining = id == TutorialQuestId.ReadStaffRecord || id == TutorialQuestId.EarnIncome;
        bool open = mining ? m_IsShowMiningDialogue : m_IsShowShopDialogue;
        return open ? (!mining ? TutorialText.ShopPurchaseHint(CurrentLanguage, IsGamepadActive)
                : TutorialText.ServiceListHint(CurrentLanguage, IsGamepadActive))
            : TutorialText.OpenServiceHud(CurrentLanguage, mining, IsGamepadActive);
    }

    public RectTransform GetTutorialUiTarget(TutorialQuestId id)
    {
        if (TutorialOverlayBlocked || TutorialPurchaseConfirmationVisible) return null;
        if (id == TutorialQuestId.BuildAfterReturn && TutorialFlow.Progress?.PurchasedAfterReturn == true) return null;
        if (!IsGameMenuVisible)
        {
            if (!IsTutorialServiceQuest(id)) return null;
            bool mining = id == TutorialQuestId.ReadStaffRecord || id == TutorialQuestId.EarnIncome;
            if (!(mining ? m_IsShowMiningDialogue : m_IsShowShopDialogue))
                return CanUseSideHudTab(mining)
                    ? TutorialButtonRect(m_GameToolButtons.Count > (mining ? 1 : 0)
                        ? m_GameToolButtons[mining ? 1 : 0] : (mining ? m_MiningHudTab : m_ShopHudTab)?.Button) : null;
        }
        if (m_IsTravelConfirmVisible)
            return id == TutorialQuestId.EnterCasino || id == TutorialQuestId.ReturnHome
                ? TutorialButtonRect(m_GameMenu.TravelConfirmButton) : null;
        if (IsGameMenuVisible && m_GameMenu.HomeGroup != null && m_GameMenu.HomeGroup.gameObject.activeInHierarchy && m_GameMenu.HomeGroup.alpha > .9f)
        {
            var button = id switch
            {
                TutorialQuestId.BuyBuildObject => m_GameMenu.ShopButton,
                TutorialQuestId.BuildAfterReturn when TutorialFlow.Progress?.PurchasedAfterReturn != true => m_GameMenu.ShopButton,
                TutorialQuestId.ReadStaffRecord or TutorialQuestId.EarnIncome => m_GameMenu.MiningButton,
                TutorialQuestId.EnterCasino or TutorialQuestId.ReturnHome => m_GameMenu.CasinoButton,
                _ => null
            };
            return TutorialButtonRect(button);
        }
        if ((id == TutorialQuestId.BuyBuildObject || id == TutorialQuestId.BuildAfterReturn)
            && m_IsShowShopDialogue && m_ShopGroup.ShopDialogueParent != null && m_ShopGroup.ShopDialogueParent.gameObject.activeInHierarchy)
        {
            if (m_ShopGroup.TargetShopIconCtrl != null && !m_ShopGroup.TargetShopIconCtrl.OnSold
                && TutorialButtonRect(m_ShopGroup.PurchaseButton) != null)
                return (RectTransform)m_ShopGroup.PurchaseButton.transform;
            foreach (var row in m_ShopGroup.ShopDialogueParent.GetComponentsInChildren<ShopIconCtrl>(false))
                if (!row.OnSold && row.ReturnBOD() != null && (id == TutorialQuestId.BuyBuildObject
                    ? TutorialFlow.IsStarter(row.ReturnBOD()) : row.ReturnBOD().Price == ShopManager.Instance.MinimumPrice))
                    return (RectTransform)row.transform;
        }
        if (m_IsShowMiningDialogue && (id == TutorialQuestId.ReadStaffRecord || id == TutorialQuestId.EarnIncome))
            foreach (var row in m_MineStatusList)
                if (row != null && (string.IsNullOrEmpty(TutorialFlow.Progress?.FirstStaffId)
                    || row.NpcId == TutorialFlow.Progress.FirstStaffId) && row.gameObject.activeInHierarchy)
                    return (RectTransform)row.transform;
        return null;
    }

    static RectTransform TutorialButtonRect(Button button) => button != null && button.gameObject.activeInHierarchy
        && button.IsInteractable() ? (RectTransform)button.transform : null;

    public string GetTutorialTargetCaption(RectTransform target)
    {
        var lang = CurrentLanguage;
        if (target.TryGetComponent<ShopIconCtrl>(out var shop))
            return TutorialText.SelectItem(lang) + "\n" + shop.ReturnBOD()?.BuildObjNameText?.GetText(lang);
        if (target.TryGetComponent<MineStatusCtrl>(out _)) return TutorialText.OpenRecord(lang);
        if (target == m_GameMenu.ShopButton?.transform || target == m_ShopHudTab?.Button?.transform
            || m_GameToolButtons.Count > 0 && target == m_GameToolButtons[0]?.transform) return TutorialText.OpenShop(lang);
        if (target == m_GameMenu.MiningButton?.transform || target == m_MiningHudTab?.Button?.transform
            || m_GameToolButtons.Count > 1 && target == m_GameToolButtons[1]?.transform) return TutorialText.OpenStaffRoom(lang);
        if (target == m_GameMenu.CasinoButton?.transform)
            return m_IsAtCasinoPlanet ? TutorialText.GoHome(lang) : TutorialText.GoCasino(lang);
        if (target == m_GameMenu.TravelConfirmButton?.transform) return TutorialText.Depart(lang);
        return TutorialText.Purchase(lang);
    }

    void EnsureTutorialMenu()
    {
        if (m_GameMenu?.HomeGroup == null || m_GameMenu.SettingButton == null) return;
        if (m_TutorialPauseButton == null)
        {
            m_TutorialPauseButton = CreateTutorialMenuButton("OAS_Pause", -220);
            m_TutorialHelpButton = CreateTutorialMenuButton("OAS_Help", 220);
            m_TutorialPauseButton.onClick.AddListener(() =>
            {
                if (IsMultiplayerConnectionTransitionBusy) return;
                var save = SaveManager.Instance;
                if (save?.TutorialProgress == null) return;
                bool paused = !save.TutorialProgress.Paused;
                if (paused) m_TutorialQuestCtrl?.CloseDetails();
                save.SetTutorialPaused(paused);
                EnsureTutorialMenu();
            });
            m_TutorialHelpButton.onClick.AddListener(() =>
            {
                if (IsMultiplayerConnectionTransitionBusy) return;
                m_TutorialQuestCtrl?.ToggleDetails();
                HideGameMenu();
            });
        }
        bool show = SaveManager.Instance?.IsTutorialEnabled == true && TutorialFlow.Progress != null
            && !TutorialFlow.AllDone;
        m_TutorialPauseButton.gameObject.SetActive(show);
        m_TutorialHelpButton.gameObject.SetActive(show);
        SetTutorialButtonLabel(m_TutorialPauseButton, TutorialText.Pause(m_CurrentLanguage, TutorialFlow.Progress?.Paused == true));
        SetTutorialButtonLabel(m_TutorialHelpButton, TutorialText.Help(m_CurrentLanguage));
    }

    Button CreateTutorialMenuButton(string name, float x, float y = 160f)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(m_GameMenu.HomeGroup.transform, false);
        go.TryGetComponent<Button>(out var button);
        go.TryGetComponent<Image>(out var background);
        background.color = new Color(.12f, .085f, .04f, .96f);
        button.targetGraphic = background;
        button.colors = m_GameMenu.SettingButton.colors;
        var rect = (RectTransform)button.transform;
        rect.anchorMin = rect.anchorMax = new Vector2(.357f, 0);
        rect.pivot = new Vector2(.5f, 0);
        rect.anchoredPosition = new Vector2(x, y);
        rect.sizeDelta = new Vector2(420, 58);
        var textObject = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
        textObject.transform.SetParent(rect, false);
        textObject.TryGetComponent<TextMeshProUGUI>(out var label);
        label.rectTransform.anchorMin = Vector2.zero;
        label.rectTransform.anchorMax = Vector2.one;
        label.rectTransform.offsetMin = new Vector2(12, 4);
        label.rectTransform.offsetMax = new Vector2(-12, -4);
        label.color = new Color(1f, .706f, .369f);
        label.alignment = TextAlignmentOptions.Center;
        label.raycastTarget = false;
        return button;
    }

    void SetTutorialButtonLabel(Button button, string value)
    {
        var label = button.GetComponentInChildren<TMP_Text>(true);
        if (label == null) return;
        label.text = value;
        label.enableAutoSizing = true;
        label.fontSizeMin = 14;
        label.fontSizeMax = 28;
        ApplyLocalizedFont(label);
    }
}

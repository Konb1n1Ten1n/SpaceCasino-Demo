using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using SpaceCasino.UI;
using SpaceCasino.UI.OasEditable;
using TextImport;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public partial class UIcanvasCtrl
{
    OasRadialMenuView m_GameRadialView;
    RectTransform m_GameToolbelt;
    readonly List<Button> m_GameToolButtons = new List<Button>();
    OasCasinoCanvasView m_GameCasinoView;
    bool m_GameCasinoBindingPending;
    readonly List<Action<OasCasinoCanvasView>> m_PendingGameCasinoBindings = new List<Action<OasCasinoCanvasView>>();

    public TMP_FontAsset GameUiFont => m_FontSettings != null ? m_FontSettings.GetFont(m_CurrentLanguage) : null;
    public string GameUiChipBalance => m_PlayerData != null ? m_PlayerData.StarChip.ToString("N0") : "—";

    internal RectTransform GamePokerHandRoot
    {
        get { InitializeGameCasinoCanvas(); return m_GameCasinoView != null ? m_GameCasinoView.PokerHandRoot : null; }
    }

    /// <summary>実行中の共通UIを揃える。停止中は表示専用コピーへスタイルを適用する。</summary>
    public void ApplyGameUiRedesign()
    {
        if (!Application.isPlaying) return;
        OasGameUiStyle.Apply(transform, GameUiFont);
        UpdateChinchiroHandListLayout(IsChinchiroRoleListVisible);
        if (StartScene?.StartSceneParent != null) OasGameUiStyle.Apply(StartScene.StartSceneParent, GameUiFont);
        if (StartScene?.TitleLogo != null) OasGameUiStyle.Apply(StartScene.TitleLogo.transform, GameUiFont);
        if (m_GameMenu?.BackgroundNoise != null)
            foreach (Graphic graphic in m_GameMenu.BackgroundNoise.GetComponentsInChildren<Graphic>(true)) graphic.enabled = false;
        if (m_GameMenu?.FlashOverlay != null) m_GameMenu.FlashOverlay.enabled = false;
        EnsureGameToolbelt();
        m_OasShopBuildDialog?.ApplyGameUiStyle();
        ApplyGameSettingsTypography();
        InitializeGameCasinoCanvas();
    }

    void EnsureGameToolbelt()
    {
        OasGameHudView hud = m_OasGameHudView;
        if (hud == null) hud = GetComponentInChildren<OasGameHudView>(true);
        var layout = m_OasResponsiveLayout != null ? m_OasResponsiveLayout : hud?.LayoutManager;
        if (hud == null) return;
        Transform host = layout != null && layout.CommonScaleRoot != null
            ? layout.CommonScaleRoot : hud.transform;
        m_GameToolbelt = OasGameUiStyle.Rect(host, "OasGameToolbelt");
        OasGameUiStyle.Place(m_GameToolbelt, Vector2.zero, new Vector2(36f, 94f), new Vector2(510f, 118f));
        string[] icons = { "storefront", "alien", "hammer", "planet" };
        string[] labels = GameToolLabels();
        UnityEngine.Events.UnityAction[] actions = {
            () => OpenSideHudTab(false), () => OpenSideHudTab(true),
            EnterBuildDialogue_Event, () => OnClickMovementDialogueButton_Event(!m_IsAtCasinoPlanet) };
        m_GameToolButtons.Clear();
        for (int i = 0; i < labels.Length; i++)
        {
            RectTransform rect = OasGameUiStyle.Rect(m_GameToolbelt, "Tool" + i);
            OasGameUiStyle.Place(rect, Vector2.zero, new Vector2(i * 130f, 0f), new Vector2(118f, 112f));
            if (!rect.TryGetComponent(out Image surface)) surface = rect.gameObject.AddComponent<Image>();
            if (!rect.TryGetComponent(out Button button)) button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = surface;
            button.onClick.RemoveAllListeners();
            button.onClick.AddListener(actions[i]);
            OasGameUiStyle.ReplaceIcon(rect, icons[i], new Vector2(0f, 22f), 37f);
            TMP_Text label = OasGameUiStyle.Text(rect, "Label", labels[i], 21f, GameUiFont);
            OasGameUiStyle.Place(label.rectTransform, new Vector2(.5f, 0f), new Vector2(0f, 5f), new Vector2(118f, 36f));
            label.alignment = TextAlignmentOptions.Center;
            OasGameUiStyle.ApplyButton(button);
            m_GameToolButtons.Add(button);
        }
    }

    string[] GameToolLabels() => m_CurrentLanguage switch
    {
        LocalizationLanguage.EN => new[] { "Shop", "Staff", "Build", "Travel" },
        LocalizationLanguage.CN => new[] { "商店", "员工", "建造", "星球移动" },
        LocalizationLanguage.RU => new[] { "Магазин", "Персонал", "Строить", "Перелёт" },
        LocalizationLanguage.KO => new[] { "상점", "직원", "건축", "행성 이동" },
        _ => new[] { "ショップ", "スタッフ", "建築", "惑星移動" },
    };

    void RefreshGameToolbelt(bool visible)
    {
        if (m_GameToolbelt == null) return;
        bool show = visible && !m_IsShowShopDialogue && !m_IsShowMiningDialogue && !IsBuildInventoryHudVisible && !onBuildMode;
        bool changed = m_GameToolbelt.gameObject.activeSelf != show;
        if (changed) m_GameToolbelt.gameObject.SetActive(show);
        bool host = !SpaceCasino.Network.MultiplayerSession.IsGuest;
        bool rabbit = m_CurrentPlanetId == SpaceCasino.RabbitHomeworld.GamePlanetId.RabbitHomeworld;
        int visibleIndex = 0;
        for (int i = 0; i < m_GameToolButtons.Count; i++)
        {
            Button button = m_GameToolButtons[i];
            bool displayed = IsAtSnagonPlanet || rabbit ? i == 0 || i == 3 : true;
            if (button.gameObject.activeSelf != displayed) { button.gameObject.SetActive(displayed); changed = true; }
            var rect = (RectTransform)button.transform;
            var position = rect.anchoredPosition; position.x = visibleIndex * 130f; rect.anchoredPosition = position;
            if (displayed) visibleIndex++;
            bool available = !IsMultiplayerConnectionTransitionBusy &&
                (i == 0 ? CanUseSideHudTab(false) :
                    IsAtSnagonPlanet || rabbit ? displayed : (host || i == 3) && (i == 3 || !m_IsAtCasinoPlanet));
            if (button.interactable == available) continue;
            button.interactable = available;
            changed = true;
            if (button.TryGetComponent(out OasSelectableView view)) view.Refresh();
        }
        if (m_OasGameHudView?.ServiceCardsRoot != null) m_OasGameHudView.ServiceCardsRoot.gameObject.SetActive(false);
        if (changed) InvalidateNavigationTargetCache();
    }

    void InitializeGameCasinoCanvas()
    {
        if (!Application.isPlaying || m_GameCasinoView != null || m_GameCasinoBindingPending) return;
        ModelUICameraCtrl model = CameraManager.Instance != null ? CameraManager.Instance.ModelUICameraCtrl : null;
        if (model == null)
        {
            m_GameCasinoBindingPending = true;
            BindGameCasinoWhenReadyAsync().Forget();
            return;
        }
        // 探索HUDは着席でinactiveになるため、カジノUIは共通Canvas直下に置く。
        Transform host = transform;
        RectTransform root = OasGameUiStyle.Rect(host, "OasCasinoCanvas");
        OasGameUiStyle.Stretch(root);
        m_GameCasinoView = root.gameObject.AddComponent<OasCasinoCanvasView>();
        m_GameCasinoView.Bind(this, model, GameUiFont);
        foreach (var bind in m_PendingGameCasinoBindings) bind(m_GameCasinoView);
        m_PendingGameCasinoBindings.Clear();
    }

    async UniTaskVoid BindGameCasinoWhenReadyAsync()
    {
        try
        {
            // ModelUICameraCtrlのStartによる登録を待ち、起動順に依存させない。
            await UniTask.WaitUntil(() => CameraManager.Instance != null &&
                CameraManager.Instance.ModelUICameraCtrl != null,
                cancellationToken: this.GetCancellationTokenOnDestroy());
            m_GameCasinoBindingPending = false;
            InitializeGameCasinoCanvas();
        }
        catch (OperationCanceledException) { }
        finally { m_GameCasinoBindingPending = false; }
    }

    bool TryGetGameCasinoRect(GameObject source, out RectTransform rect)
    {
        rect = null;
        return m_GameCasinoView != null && m_GameCasinoView.TryGetRect(source, out rect);
    }

    /// <summary>着席した実卓の手札表示を、計算元の文字を保ったまま共通Canvasへ移す。</summary>
    public void BindGameCardHandPresentation(RendererGroupAlpha dealer, RendererGroupAlpha player,
        RendererGroupAlpha second)
    {
        ApplyOrQueueGameCasinoBinding(view => view.BindCardHandPresentation(dealer, player, second));
    }

    public void BindGamePokerPlayerPresentation(GameObject display, RenderTexture portrait, int index)
    {
        ApplyOrQueueGameCasinoBinding(view => view.BindPokerPlayerPresentation(display, portrait, index));
    }

    public void BindGameRoulettePresentation(RouletteCtrl table)
    {
        ApplyOrQueueGameCasinoBinding(view => view.BindRoulettePresentation(table));
    }

    void ApplyOrQueueGameCasinoBinding(Action<OasCasinoCanvasView> bind)
    {
        InitializeGameCasinoCanvas();
        if (m_GameCasinoView != null) bind(m_GameCasinoView);
        else m_PendingGameCasinoBindings.Add(bind);
    }

    void ApplyGameSettingsTypography()
    {
        ApplySettingRoot(StartScene?.SettingDialogue != null ? StartScene.SettingDialogue.transform : null);
        ApplySettingRoot(Fixed?.SettingSet?.MenuParentGroup != null ? Fixed.SettingSet.MenuParentGroup.transform : null);
    }

    static void ApplySettingRoot(Transform root)
    {
        if (root == null) return;
        OasGameUiStyle.ApplySettingsChrome(root);
        foreach (TMP_Text text in root.GetComponentsInChildren<TMP_Text>(true))
        {
            if (text.name == "CurrentKeyText" || text.transform.parent.name.IndexOf("CurrentKeyTextButton", StringComparison.Ordinal) >= 0)
            {
                text.enableAutoSizing = true; text.fontSizeMin = 15f; text.fontSizeMax = 24f;
                text.textWrappingMode = TextWrappingModes.NoWrap; text.overflowMode = TextOverflowModes.Ellipsis;
            }
        }
    }

    static void UpdateGameSettingTabPresentation(Button[] buttons, int selected, Image legacyMarker)
    {
        if (legacyMarker != null)
            foreach (Graphic graphic in legacyMarker.GetComponentsInChildren<Graphic>(true)) graphic.enabled = false;
        if (buttons == null) return;
        for (int i = 0; i < buttons.Length; i++)
            if (buttons[i] != null && buttons[i].TryGetComponent(out OasSelectableView view))
                view.SetPageSelected(i == selected);
    }

    void BuildGameRadialView()
    {
        if (m_RadialMenuRoot == null) return;
        if (!m_RadialMenuRoot.TryGetComponent(out m_GameRadialView))
            m_GameRadialView = m_RadialMenuRoot.gameObject.AddComponent<OasRadialMenuView>();
        var labels = new List<string>(); var descriptions = new List<string>(); var icons = new List<string>();
        foreach (RadialMenuItem item in m_RadialMenuItems)
        {
            if (!IsRadialMenuItemVisible(item)) continue;
            string key = item.Root.name;
            int kind = item.MultiplayerOnly ? 5 : key.IndexOf("Mining", StringComparison.OrdinalIgnoreCase) >= 0 ? 1 :
                key.IndexOf("Camera", StringComparison.OrdinalIgnoreCase) >= 0 ? 4 :
                key.IndexOf("Inventory", StringComparison.OrdinalIgnoreCase) >= 0 ? 2 :
                key.IndexOf("Shop", StringComparison.OrdinalIgnoreCase) >= 0 ? 0 : 3;
            string[] tools = GameToolLabels();
            string cameraLabel = m_CurrentLanguage switch
            {
                LocalizationLanguage.EN => "Camera", LocalizationLanguage.CN => "视角",
                LocalizationLanguage.RU => "Камера", LocalizationLanguage.KO => "카메라", _ => "カメラ"
            };
            labels.Add(kind < 4 ? tools[kind] : kind == 4 ? cameraLabel : GetRadialMenuDisplayLabel(item));
            descriptions.Add(GameRadialPurpose(kind));
            icons.Add(new[] { "storefront", "alien", "hammer", "planet", "camera", "game-controller" }[kind]);
            // 入力の項目・イベントは残し、旧ラベルと装飾だけを無表示にする。
            foreach (Graphic graphic in item.Root.GetComponentsInChildren<Graphic>(true)) graphic.enabled = false;
        }
        m_GameRadialView.Build(labels.ToArray(), descriptions.ToArray(), icons.ToArray(), GameUiFont,
            OasGameUiText.RadialHints(m_CurrentLanguage), m_CurrentLanguage);
    }

    string GameRadialPurpose(int kind)
    {
        if ((m_IsAtCasinoPlanet || IsAtSnagonPlanet) && (kind == 1 || kind == 2 || kind == 4))
            return m_CurrentLanguage switch
            {
                LocalizationLanguage.EN => "Available on your home planet", LocalizationLanguage.CN => "可在母星使用",
                LocalizationLanguage.RU => "Доступно на родной планете", LocalizationLanguage.KO => "홈 행성에서 이용할 수 있습니다", _ => "ホーム惑星で利用できます"
            };
        return OasGameUiText.RadialPurpose(m_CurrentLanguage, kind);
    }

    void UpdateGameRadialSelection(int index)
    {
        if (m_GameRadialView == null) return;
        int visible = -1; int count = 0;
        for (int i = 0; i < m_RadialMenuItems.Count; i++)
        {
            if (!IsRadialMenuItemVisible(m_RadialMenuItems[i])) continue;
            if (i == index) visible = count;
            count++;
        }
        bool available = index < 0 || index < m_RadialMenuItems.Count && IsRadialMenuItemEnabled(m_RadialMenuItems[index]);
        RadialMenuItem selected = index >= 0 && index < m_RadialMenuItems.Count ? m_RadialMenuItems[index] : null;
        string key = selected?.Root != null ? selected.Root.name : string.Empty;
        bool homeOnly = selected != null && (IsSwitchCameraRadialMenuItem(selected) ||
            key.IndexOf("Mining", StringComparison.OrdinalIgnoreCase) >= 0 ||
            key.IndexOf("Inventory", StringComparison.OrdinalIgnoreCase) >= 0);
        string reason = !available && homeOnly && (m_IsAtCasinoPlanet || IsAtSnagonPlanet) &&
            !SpaceCasino.Network.MultiplayerSession.IsGuest ? GameRadialPurpose(1) : null;
        m_GameRadialView.Select(visible, available, reason);
    }
}

using System;
using SpaceCasino.UI;
using TextImport;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public partial class UIcanvasCtrl
{
    [Header("モックB HUDテーマ")]
    [Tooltip("本文と見出しのFontSettings参照。未設定時はResources/UI/OasHudThemeから読み込む")]
    [SerializeField] OasHudThemeAssets m_OasHudThemeAssets;

    OasHudThemeRuntime m_OasHudThemeRuntime;
    GameObject m_MockBHudRoot;
    CanvasGroup m_MockBHudCanvasGroup;
    RectTransform m_MockBLocationRoot;
    TMP_Text m_MockBLocationText;
    TMP_Text m_MockBLocationOasText;
    Button m_MockBMenuButton;
    Button m_MockBPhotoButton;
    Button m_MockBCameraButton;
    TMP_Text m_MockBMenuLabel;
    TMP_Text m_MockBPhotoLabel;
    TMP_Text m_MockBCameraLabel;
    TMP_Text m_MockBBalanceCaption;
    TMP_Text m_MockBBalanceCurrency;
    bool m_MockBThemeMissingWarned;

    void EnsureMockBHudTheme()
    {
        if (m_OasHudThemeAssets == null)
            m_OasHudThemeAssets = Resources.Load<OasHudThemeAssets>("UI/OasHudTheme");
        if (m_OasHudThemeAssets == null && !m_MockBThemeMissingWarned)
        {
            m_MockBThemeMissingWarned = true;
            Debug.LogWarning("[OAS HUD] Resources/UI/OasHudTheme が見つからないため、本文フォントを代替使用します。", this);
        }

        if (m_OasHudThemeRuntime == null)
            m_OasHudThemeRuntime = OasHudTheme.Create(m_OasHudThemeAssets, m_FontSettings, m_CurrentLanguage);
        else if (m_OasHudThemeRuntime.Language != m_CurrentLanguage)
            m_OasHudThemeRuntime.SetLanguage(m_CurrentLanguage);
    }

    void InitializeMockBHud()
    {
        if (HomeSceneParent == null) return;
        BindOasEditableHud();
        if (m_OasGameHudView == null || m_MockBHudRoot == null) return;
        EnsureMockBHudTheme();
        ApplyMockBStaticHudTheme();
        ApplyMockBResponsiveLayout();
        ApplyGameUiRedesign();
        RefreshMockBHudPresentation();
    }

    void StartMockBHudLifetime()
    {
        StopMockBHudLifetime();
        if (!isActiveAndEnabled) return;
        InitializeMockBHud();
        RefreshMockBHudPresentation();
        UpdateContextHud();
    }

    void StopMockBHudLifetime()
    {
        CloseContextHudOverlays();
        if (m_MockBHudRoot != null) m_MockBHudRoot.SetActive(false);
        SetMockBExternalFilterExclusions(false);
    }

    void DisposeMockBHud()
    {
        StopMockBHudLifetime();
        m_OasHudThemeRuntime?.Dispose();
        m_OasHudThemeRuntime = null;
        m_MockBHudRoot = null;
        m_MockBHudCanvasGroup = null;
    }

    void RefreshMockBHudLanguage()
    {
        EnsureMockBHudTheme();
        ApplyMockBStaticHudTheme();
        ApplyMockBResponsiveLayout();
        RefreshMockBHudPresentation();
        ApplyMockBGiftPresentation();
        ApplyMockBPlanetTravelPresentation();
    }

    void RefreshMockBHudPresentation()
    {
        if (m_MockBHudRoot == null) return;
        bool baseVisible = CanShowMockBTopHud();
        if (m_MockBHudRoot.activeSelf != baseVisible) m_MockBHudRoot.SetActive(baseVisible);
        SetMockBExternalFilterExclusions(baseVisible);
        if (!baseVisible) { RefreshGameToolbelt(false); return; }

        bool panelOpen = IsSideHudPanelOpen || IsBuildInventoryHudVisible;
        RequestOasLayout();
        ApplyMockBBalanceLayout(panelOpen);
        if (m_MockBPhotoButton != null) m_MockBPhotoButton.gameObject.SetActive(!panelOpen && m_ContextHudControlsExpanded);
        if (m_MockBCameraButton != null) m_MockBCameraButton.gameObject.SetActive(!panelOpen && m_ContextHudControlsExpanded);
        if (m_MockBMenuButton != null) m_MockBMenuButton.interactable = !panelOpen;
        if (m_GiftHudRoot != null)
        {
            if (panelOpen) m_GiftHudRoot.SetActive(false);
            else RefreshGiftHudIcon();
        }
        if (m_MockBLocationText != null) m_MockBLocationText.text = ResolveMockBLocationText();
        RefreshMockBServiceCards();
        ApplyContextHudVisibility();
        RefreshGameToolbelt(baseVisible);
        RefreshRabbitVisitHud();
    }

    void SetMockBExternalFilterExclusions(bool enabled)
    {
        RectTransform balance = m_ChipsHudCanvasGroup != null
            ? m_ChipsHudCanvasGroup.transform as RectTransform
            : null;
        RectTransform gift = m_GiftHudButton != null ? m_GiftHudButton.transform as RectTransform : null;
        RectTransform travel = m_PlanetTravelHudButton != null ? m_PlanetTravelHudButton.transform as RectTransform : null;
        RectTransform notification = Fixed?.NpcSpawnNotificationCG != null
            ? Fixed.NpcSpawnNotificationCG.transform as RectTransform
            : null;
        RectTransform commonNotification = Fixed?.NotificationText != null
            ? Fixed.NotificationText.rectTransform
            : null;
        if (enabled)
        {
            DroneCameraFilterCtrl.RegisterUiExclusion(gift, 3f);
            DroneCameraFilterCtrl.RegisterUiExclusion(travel, 6f);
            DroneCameraFilterCtrl.RegisterUiExclusion(notification, 2f);
            DroneCameraFilterCtrl.RegisterUiExclusion(commonNotification, 2f);
        }
        else
        {
            DroneCameraFilterCtrl.UnregisterUiExclusion(balance);
            DroneCameraFilterCtrl.UnregisterUiExclusion(gift);
            DroneCameraFilterCtrl.UnregisterUiExclusion(travel);
            DroneCameraFilterCtrl.UnregisterUiExclusion(notification);
            DroneCameraFilterCtrl.UnregisterUiExclusion(commonNotification);
        }
        m_ShopHudTab?.SetFilterExclusionEnabled(enabled);
        m_MiningHudTab?.SetFilterExclusionEnabled(enabled);
        m_MultiplayerHudTab?.SetFilterExclusionEnabled(enabled);
    }

    bool CanShowMockBTopHud()
    {
        if (!isActiveAndEnabled || m_IsGlobalUiHidden || IsTitleScreenActive || StartScene.IsAnimation)
            return false;
        // タイトルから参加したゲストは自身のフルセーブを開始しないが、移動・買い物のHUDは必要。
        if (SaveManager.Instance == null || (!SaveManager.Instance.IsPlaySessionActive &&
            !SpaceCasino.Network.MultiplayerSession.IsGuest))
            return false;
        if (m_IsMovingToPlanet || IsCasinoPlaying || m_IsGameMenuVisible || m_IsNpcTalking ||
            m_IsSaveSlotSelectOpen || m_IsFeedbackVisible || m_IsGiftPanelOpen || m_IsHouseConfirmOpen ||
            SpaceCasino.House.HouseMiniGameHost.IsAnyPlaying || PaintableCanvas.IsAnyPainting ||
            IsSettingOrLanguageDialogueActive())
            return false;
        return true;
    }

    void ApplyMockBResponsiveLayout()
    {
        if (m_MockBHudRoot == null) return;
        RequestOasLayout();
    }

    void ApplyMockBStaticHudTheme()
    {
        if (m_OasHudThemeRuntime == null) return;
        m_OasHudThemeRuntime.ApplyBody(m_MockBLocationOasText);
        m_OasHudThemeRuntime.ApplyBody(m_MockBLocationText);
        m_OasHudThemeRuntime.ApplyBody(m_MockBMenuLabel);
        m_OasHudThemeRuntime.ApplyBody(m_MockBPhotoLabel);
        m_OasHudThemeRuntime.ApplyBody(m_MockBCameraLabel);
        m_OasHudThemeRuntime.ApplyHeading(m_ChipsHeldTMP);
        EnsureMockBBalanceLabels();
        m_OasHudThemeRuntime.ApplyBody(m_MockBBalanceCaption);
        m_OasHudThemeRuntime.ApplyHeading(m_MockBBalanceCurrency);
        ApplyMockBNotificationPresentation();
    }

    void EnsureMockBBalanceLabels()
    {
        if (m_ChipsHudCanvasGroup == null) return;
        RectTransform root = m_ChipsHudCanvasGroup.transform as RectTransform;
        if (root == null) return;
        if (m_MockBBalanceCaption != null) m_MockBBalanceCaption.text = ResolveMockBBalanceCaption();
    }

    void ApplyMockBBalanceLayout(bool panelOpen)
    {
        m_OasResponsiveLayout?.SetPanelOpen(panelOpen);
    }

    void RefreshMockBServiceCards()
    {
        m_ShopHudTab?.SetMockBContent(
            m_OasHudThemeRuntime, ResolveMockBShopTitle(), ResolveMockBShopStatus());
        m_MiningHudTab?.SetMockBContent(
            m_OasHudThemeRuntime, ResolveMockBStaffTitle(), ResolveMockBStaffStatus());
        m_MultiplayerHudTab?.SetMockBContent(
            m_OasHudThemeRuntime, ResolveMockBMultiplayerTitle(), ResolveMockBMultiplayerStatus());
    }

    string ResolveMockBShopStatus()
    {
        if (m_CurrentPlanetId == SpaceCasino.RabbitHomeworld.GamePlanetId.RabbitHomeworld)
            return RabbitText("unlimited_stock");
        if (ShopManager.Instance == null) return ResolveMockBPendingText();
        if (SpaceCasino.Network.MultiplayerSession.IsGuest) return ResolveMockBHostClockText();
        DateTime next = ShopManager.Instance.GetNextRefreshTime();
        TimeSpan remain = TimeSpan.FromSeconds(Math.Max(0d, Math.Ceiling((next - DateTime.Now).TotalSeconds)));
        string time = $"{(int)remain.TotalHours:00}:{remain.Minutes:00}:{remain.Seconds:00}";
        return m_CurrentLanguage switch
        {
            LocalizationLanguage.EN => $"NEXT RESTOCK  {time}",
            LocalizationLanguage.CN => $"下次更新  {time}",
            LocalizationLanguage.RU => $"ДО ОБНОВЛЕНИЯ  {time}",
            LocalizationLanguage.KO => $"다음 갱신  {time}",
            _ => $"次回更新  {time}",
        };
    }

    string ResolveMockBStaffStatus()
    {
        int active = 0;
        var registry = SpaceCasino.NPC.NpcDataRegistry.Instance;
        if (registry != null)
        {
            foreach (var entry in registry.GetAllData())
                if (entry.Value != null && entry.Value.IsMining) active++;
        }
        return m_CurrentLanguage switch
        {
            LocalizationLanguage.EN => $"{active} ACTIVE STAFF",
            LocalizationLanguage.CN => $"{active} 名员工工作中",
            LocalizationLanguage.RU => $"РАБОТАЮТ: {active}",
            LocalizationLanguage.KO => $"직원 {active}명 근무 중",
            _ => $"{active}名がシフト中",
        };
    }

    string ResolveMockBLocationText()
    {
        if (IsAtSnagonPlanet) return SnagonPlanetText;
        if (m_CurrentPlanetId == SpaceCasino.RabbitHomeworld.GamePlanetId.RabbitHomeworld)
            return RabbitText("rabbit");
        if (m_IsAtCasinoPlanet)
            return m_CurrentLanguage switch
            {
                LocalizationLanguage.EN => "CASINO PLANET",
                LocalizationLanguage.CN => "赌场星球",
                LocalizationLanguage.RU => "ПЛАНЕТА-КАЗИНО",
                LocalizationLanguage.KO => "카지노 행성",
                _ => "カジノ惑星",
            };
        if (IsInsideHouse)
            return m_CurrentLanguage switch
            {
                LocalizationLanguage.EN => "HOME INTERIOR",
                LocalizationLanguage.CN => "住宅内部",
                LocalizationLanguage.RU => "ВНУТРИ ДОМА",
                LocalizationLanguage.KO => "하우스 내부",
                _ => "ホーム邸宅・屋内",
            };
        return m_CurrentLanguage switch
        {
            LocalizationLanguage.EN => "HOME PLANET",
            LocalizationLanguage.CN => "家园星球",
            LocalizationLanguage.RU => "ДОМАШНЯЯ ПЛАНЕТА",
            LocalizationLanguage.KO => "홈 행성",
            _ => "ホーム惑星",
        };
    }

    string ResolveMockBShopTitle() => m_CurrentLanguage switch
    {
        LocalizationLanguage.EN => "SHOP SHUTTLE",
        LocalizationLanguage.CN => "商店班车",
        LocalizationLanguage.RU => "МАГАЗИН-ШАТТЛ",
        LocalizationLanguage.KO => "상점 셔틀",
        _ => "ショップ便",
    };

    string ResolveMockBStaffTitle() => m_CurrentLanguage switch
    {
        LocalizationLanguage.EN => "STAFF ROOM",
        LocalizationLanguage.CN => "员工室",
        LocalizationLanguage.RU => "КОМНАТА ПЕРСОНАЛА",
        LocalizationLanguage.KO => "스태프 룸",
        _ => "スタッフルーム",
    };

    string ResolveMockBMultiplayerTitle() => m_CurrentLanguage switch
    {
        LocalizationLanguage.EN => "MULTIPLAYER",
        LocalizationLanguage.CN => "多人游戏",
        LocalizationLanguage.RU => "СЕТЕВАЯ ИГРА",
        LocalizationLanguage.KO => "멀티플레이",
        _ => "マルチプレイ",
    };

    string ResolveMockBMultiplayerStatus() => m_CurrentLanguage switch
    {
        LocalizationLanguage.EN => "VIEW SESSION MEMBERS",
        LocalizationLanguage.CN => "查看会话成员",
        LocalizationLanguage.RU => "УЧАСТНИКИ СЕССИИ",
        LocalizationLanguage.KO => "세션 참가자 보기",
        _ => "参加者一覧を開く",
    };

    string ResolveMockBBalanceCaption() => m_CurrentLanguage switch
    {
        LocalizationLanguage.EN => "BALANCE",
        LocalizationLanguage.CN => "持有筹码",
        LocalizationLanguage.RU => "БАЛАНС",
        LocalizationLanguage.KO => "보유 칩",
        _ => "所持チップ",
    };

    string ResolveMockBPendingText() => m_CurrentLanguage switch
    {
        LocalizationLanguage.EN => "RESTOCK SCHEDULE PENDING",
        LocalizationLanguage.CN => "正在读取更新时间",
        LocalizationLanguage.RU => "РАСПИСАНИЕ ЗАГРУЖАЕТСЯ",
        LocalizationLanguage.KO => "갱신 일정 확인 중",
        _ => "更新予定を確認中",
    };

    string ResolveMockBHostClockText() => m_CurrentLanguage switch
    {
        LocalizationLanguage.EN => "FOLLOWS HOST CLOCK",
        LocalizationLanguage.CN => "按房主时间更新",
        LocalizationLanguage.RU => "ПО ВРЕМЕНИ ХОСТА",
        LocalizationLanguage.KO => "호스트 시간 기준",
        _ => "ホスト時刻で更新",
    };

    void ApplyMockBNotificationPresentation()
    {
        if (Fixed == null || m_OasHudThemeRuntime == null) return;
        if (Fixed.NotificationText != null)
        {
            m_OasHudThemeRuntime.ApplyBody(Fixed.NotificationText);
        }
        if (Fixed.NpcSpawnNotificationCG != null)
        {
            m_OasHudThemeRuntime.ApplyBody(Fixed.NpcSpawnNotificationText);
        }
    }

    void ApplyMockBGiftPresentation()
    {
        if (m_GiftHudButton == null) return;
        EnsureMockBHudTheme();
        foreach (TMP_Text text in m_GiftHudButton.GetComponentsInChildren<TMP_Text>(true))
        {
            m_OasHudThemeRuntime?.ApplyBody(text);
        }
    }

    void ApplyMockBPlanetTravelPresentation()
    {
        if (m_PlanetTravelHudButton == null) return;
        EnsureMockBHudTheme();
        m_OasHudThemeRuntime?.ApplyBody(m_PlanetTravelHudLabel);
    }

    void AddMockBHudNavigationTargets(System.Collections.Generic.List<GameObject> targets)
    {
        if (targets == null || m_MockBHudRoot == null || !m_MockBHudRoot.activeInHierarchy) return;
        foreach (var button in m_GameToolButtons) AddButtonTarget(targets, button, false);
        AddButtonTarget(targets, m_ShopHudTab?.Button, false);
        AddButtonTarget(targets, m_MiningHudTab?.Button, false);
        AddButtonTarget(targets, m_MultiplayerHudTab?.Button, false);
        AddButtonTarget(targets, m_PlanetTravelHudButton, false);
        AddButtonTarget(targets, m_GiftHudButton, false);
        AddButtonTarget(targets, m_MockBPhotoButton, false);
        AddButtonTarget(targets, m_MockBCameraButton, false);
        AddButtonTarget(targets, m_MockBMenuButton, false);
    }

    void SetMockBHudImmediateVisibility(bool visible)
    {
        if (m_MockBHudRoot == null) return;
        if (!visible)
        {
            m_MockBHudRoot.SetActive(false);
            if (m_GiftHudRoot != null) m_GiftHudRoot.SetActive(false);
            return;
        }
        RefreshMockBHudPresentation();
        RefreshGiftHudIcon();
    }

}

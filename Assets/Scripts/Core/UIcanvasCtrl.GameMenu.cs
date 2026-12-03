using Cysharp.Threading.Tasks;
using DG.Tweening;
using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using SpaceCasino.RabbitHomeworld;

public partial class UIcanvasCtrl : MonoBehaviour
{
    [Serializable]
    public class GameMenuUI
    {
        [Tooltip("全画面メニューのルート CanvasGroup（初期状態は非アクティブ・alpha 0）")]
        public CanvasGroup MenuRootGroup;

        [Tooltip("ショップを開くボタン")]
        public Button ShopButton;

        [Tooltip("労働部屋を開くボタン")]
        public Button MiningButton;

        [Tooltip("カジノへ行くボタン（カジノ惑星滞在中は帰還として機能する）")]
        public Button CasinoButton;

        [Tooltip("カジノへ行く/惑星に戻るボタンのラベル TMP（滞在状態で文言が入れ替わる）")]
        public TMP_Text CasinoButtonLabel;

        [Tooltip("カジノボタン文言：ホーム惑星滞在時（例: カジノへ行く。既存 MovePlanet_Name を割り当てる）")]
        public TextImport.TextDataSO CasinoButtonGoText;

        [Tooltip("カジノボタン文言：カジノ惑星滞在時（例: 惑星に戻る。新規 MovePlanet_ReturnHome_Name を割り当てる）")]
        public TextImport.TextDataSO CasinoButtonReturnText;

        [Tooltip("設定を開くボタン")]
        public Button SettingButton;

        [Tooltip("ご意見を送る（フィードバック送信）ボタン。未設定のシーンでは何も起きない")]
        public Button FeedbackButton;

        [Header("フレンド招待")]
        [Tooltip("現在のロビーへ招待、またはソロからフレンド限定ロビーを作成するボタン")]
        public Button InviteButton;

        [Tooltip("フレンド招待ボタンのラベル TMP")]
        public TMP_Text InviteButtonLabel;

        [Tooltip("フレンド招待の処理状態・失敗理由を表示する TMP")]
        public TMP_Text InviteStatusText;

        public TextImport.TextDataSO InviteButtonText;
        public TextImport.TextDataSO InviteStatusConnectedText;
        public TextImport.TextDataSO InviteStatusSavingText;
        public TextImport.TextDataSO InviteStatusCreatingText;
        public TextImport.TextDataSO InviteStatusBusyText;
        public TextImport.TextDataSO InviteStatusSteamUnavailableText;
        public TextImport.TextDataSO InviteStatusSaveFailedText;
        public TextImport.TextDataSO InviteStatusSaveBlockedText;
        public TextImport.TextDataSO InviteStatusVersionBlockedText;
        public TextImport.TextDataSO InviteStatusLobbyFailedText;
        public TextImport.TextDataSO InviteStatusLobbyTimeoutText;

        [Tooltip("メニューホーム（4項目ボタンの親）。ページ表示中は非表示にする")]
        public CanvasGroup HomeGroup;

        [Tooltip("ESCで表示する小型システムメニューのルート")]
        public CanvasGroup SystemHomeGroup;

        [Tooltip("システムメニューの「ゲームに戻る」ボタン")]
        public Button ResumeButton;

        [Tooltip("全面メニュー専用の背景ノイズ")]
        public GameObject BackgroundNoise;

        [Tooltip("CRT電源ON演出の輝度フラッシュ用の全画面Image（未設定なら発光なしでスケール演出のみ）")]
        public Image FlashOverlay;

        [Tooltip("CRT電源ON演出（横一線→展開）の秒数")]
        [Min(0.05f)] public float CrtOpenDuration = 0.3f;

        [Tooltip("CRT電源OFF演出（縦潰れ→消灯）の秒数")]
        [Min(0.05f)] public float CrtCloseDuration = 0.22f;

        [Tooltip("テレメトリ: 所持チップ表示（任意・HUDの表示文字列をミラーする）")]
        public TMP_Text TelemetryChipsText;

        [Tooltip("テレメトリ: 住人数表示（任意）")]
        public TMP_Text TelemetryNpcCountText;

        [Tooltip("テレメトリ: 建築物数表示（任意）")]
        public TMP_Text TelemetryBuildCountText;

        [Tooltip("ページ切替時のCRTチャンネルノイズ演出（任意・未設定なら演出なし）")]
        public RetroChannelNoise ChannelNoise;

        [Header("アップデート通知")]
        [Tooltip("アップデートがあるときだけ表示する行のルート（任意・未設定ならメニューには出さない）")]
        public GameObject UpdateNoticeRow;

        [Tooltip("アップデート通知行のラベル TMP")]
        public TMP_Text UpdateNoticeText;

        [Header("出発確認窓（フライトプラン）")]
        [Tooltip("確認窓のルート CanvasGroup（初期状態は非アクティブ）。未設定なら確認せず即移動する")]
        public CanvasGroup TravelConfirmGroup;

        [Tooltip("行き先表示 TMP（例: CASINO PLANET）")]
        public TMP_Text TravelDestinationText;

        [Tooltip("現在地表示 TMP（例: HOME-01）")]
        public TMP_Text TravelOriginText;

        [Tooltip("携行チップ表示 TMP（飾り情報）")]
        public TMP_Text TravelChipsText;

        [Tooltip("出発ボタン")]
        public Button TravelConfirmButton;

        [Tooltip("中止ボタン")]
        public Button TravelCancelButton;

        [Tooltip("行き先名：ホーム惑星（多言語 TextDataSO・未設定なら英字既定値）")]
        public TextImport.TextDataSO HomePlanetNameText;

        [Tooltip("行き先名：カジノ惑星（多言語 TextDataSO・未設定なら英字既定値）")]
        public TextImport.TextDataSO CasinoPlanetNameText;

        [Header("セッション終了確認窓（ホストがタイトルへ戻るとき）")]
        [Tooltip("確認窓のルート CanvasGroup（初期状態は非アクティブ）。未設定なら確認せず即セッション終了する")]
        public CanvasGroup SessionCloseConfirmGroup;

        [Tooltip("確認文言の TMP。文言は CasinoTextTableSO から実行時に流し込む")]
        public TMP_Text SessionCloseMessageText;

        [Tooltip("終了ボタン")]
        public Button SessionCloseConfirmButton;

        [Tooltip("中止ボタン")]
        public Button SessionCloseCancelButton;

        [Tooltip("終了ボタンのラベル TMP（任意）")]
        public TMP_Text SessionCloseConfirmLabel;

        [Tooltip("中止ボタンのラベル TMP（任意）")]
        public TMP_Text SessionCloseCancelLabel;
    }

    [Header("全画面メニュー")]
    [Tooltip("全画面メニューの UI 参照セット。未設定のシーン（CasinoScene）では従来どおり ESC で設定画面を直接開く")]
    [SerializeField] GameMenuUI m_GameMenu = new GameMenuUI();

    bool m_IsGameMenuVisible;

    enum GameMenuKind { None, Gameplay, System }
    GameMenuKind m_ActiveGameMenuKind;
    int m_SystemMenuInputHandledFrame = -1;

    bool m_IsTravelConfirmVisible;

    bool m_IsSessionCloseConfirmVisible;

    enum GameMenuInviteStatus
    {
        None,
        Connected,
        Saving,
        Creating,
        Busy,
        SteamUnavailable,
        SaveFailed,
        SaveBlocked,
        VersionBlocked,
        LobbyFailed,
        LobbyTimeout
    }

    GameMenuInviteStatus m_GameMenuInviteStatus;
    bool m_IsGameMenuHostStarting;

    /// <summary>全画面メニューが表示中かどうか（カメラ入力ゲート・ナビゲーションから参照）。</summary>
    public bool IsGameMenuVisible => m_IsGameMenuVisible;

    public bool IsSystemMenuVisible => m_IsGameMenuVisible && m_ActiveGameMenuKind == GameMenuKind.System;

    /// <summary>出発確認窓が表示中かどうか（ナビゲーションから参照）。</summary>
    public bool IsTravelConfirmVisible => m_IsTravelConfirmVisible;

    /// <summary>セッション終了確認窓が表示中かどうか（ナビゲーションから参照）。</summary>
    public bool IsSessionCloseConfirmVisible => m_IsSessionCloseConfirmVisible;

    /// <summary>このシーンに全画面メニューUIが配線されているかどうか。</summary>
    bool HasGameMenuUi => m_GameMenu != null && m_GameMenu.MenuRootGroup != null;

    bool HasSystemMenuUi => HasGameMenuUi && m_GameMenu.SystemHomeGroup != null;

    bool IsGameplayMenuHomeVisible => m_IsGameMenuVisible &&
        m_ActiveGameMenuKind == GameMenuKind.Gameplay &&
        !m_IsTravelConfirmVisible && !m_IsSessionCloseConfirmVisible &&
        m_GameMenu.HomeGroup != null && m_GameMenu.HomeGroup.gameObject.activeSelf;

    void ShowSystemMenu() => ShowGameMenu(GameMenuKind.System);

    /// <summary>全画面メニューを開く。項目の活性状態は開くたびに現在の状況から決め直す。</summary>
    void ShowGameMenu() => ShowGameMenu(GameMenuKind.Gameplay);

    void ShowGameMenu(GameMenuKind kind)
    {
        if (!HasGameMenuUi || m_IsGameMenuVisible ||
            (kind == GameMenuKind.System && !HasSystemMenuUi)) return;

        CloseContextHudOverlays();
        m_IsGameMenuVisible = true;
        m_ActiveGameMenuKind = kind;
        SetMockBHudImmediateVisibility(false);

        // 盤面がメニューの背後に残らないようミニマップを隠す。
        // 途中の演出で例外が出ても取り残されないよう、状態を書き換えた直後に通知する
        UpdateMinimapUiSuppression();

        // チュートリアルのクエストリストは画面左中央でメニューのボタン列と重なるため退避させる
        if (m_TutorialQuestCtrl != null)
            m_TutorialQuestCtrl.SetSuppressedByMenu(true);

        CanvasGroup group = m_GameMenu.MenuRootGroup;
        RectTransform groupRect = group.transform as RectTransform;
        DOTween.Kill(group, false);
        groupRect.DOKill();
        group.gameObject.SetActive(true);
        group.alpha = 1f;
        group.interactable = true;
        group.blocksRaycasts = true;

        if (m_GameMenu.BackgroundNoise != null)
            m_GameMenu.BackgroundNoise.SetActive(kind == GameMenuKind.Gameplay);

        // 短いフェードで開き、画面の座標は動かさない。
        groupRect.localScale = Vector3.one;
        group.alpha = 0f;
        group.DOFade(1f, .16f).SetUpdate(true).SetLink(group.gameObject);

        // 開くときは選択したメニューのホームから始める。
        RefreshQuestJournal();
        SetGameMenuHomeVisible(true);
        if (kind == GameMenuKind.Gameplay) UpdateGameMenuTelemetry();

        // 項目の活性状態（既存仕様のミラー）
        // ・ショップは全惑星共通。労働部屋はホーム惑星でソロまたはホストが利用できる。
        // ・カジノへ行くは NPC 会話中・移動中は非活性
        //   マルチプレイセッション中は「1シーン運用（カメラ飛行）」でのみ移動できるため、
        //   その構成のときに限り活性化する（OnClickMovementDialogueButton 冒頭ガードと同じ条件）。
        if (m_GameMenu.ShopButton != null)
            m_GameMenu.ShopButton.interactable = CanUseServiceDialogue(false, true);
        if (m_GameMenu.MiningButton != null)
            m_GameMenu.MiningButton.interactable =
                IsAtHomePlanet && !SpaceCasino.Network.MultiplayerSession.IsGuest;
        if (m_GameMenu.CasinoButton != null)
            m_GameMenu.CasinoButton.interactable =
                !m_IsNpcTalking &&
                !m_IsMovingToPlanet &&
                // 家の屋内からは出発できない（OnClickMovementDialogueButton 冒頭ガードと同じ条件）。
                // 押せるのに何も起きない死にボタンにしないため、ここでも落とす。
                !IsInsideHouse &&
                !PaintableCanvas.IsAnyPainting &&
                (!SpaceCasino.Network.MultiplayerSession.IsActive ||
                 (m_UseSingleScenePlanetTravel && m_CasinoPlanetCtrl != null));

        // フィードバックは送信先が設定されているときだけ押せるようにする
        if (m_GameMenu.FeedbackButton != null)
            m_GameMenu.FeedbackButton.interactable =
                HasFeedbackUi && SpaceCasino.Feedback.FeedbackConfigSO.Load()?.IsConfigured == true;

        UpdateGameMenuInviteAvailability();
        UpdateGameMenuInviteTexts(m_CurrentLanguage);

        // アップデート通知の行は開くたびに現在の配信状況から作り直す
        if (kind == GameMenuKind.Gameplay) UpdateGameMenuNoticeRow();

        // カジノ惑星滞在中は「惑星に戻る」、ホーム惑星では「カジノへ行く」を表示する
        UpdateCasinoButtonLabel(m_CurrentLanguage);

        SE_InGameDialogueEnter();
        ClearNavigationSelectionForFreshOpen(EventSystem.current);
    }

    /// <summary>
    /// 全画面メニューを閉じる。
    /// メニュー項目から別のモーダルUI（ショップ等）へ遷移する場合は
    /// restoreCameraControl=false で呼び、カメラ制御の復元を遷移先に任せる。
    /// </summary>
    void HideGameMenu(bool immediate = false, bool restoreCameraControl = true)
    {
        if (!HasGameMenuUi || !m_IsGameMenuVisible) return;

        bool wasSystemMenu = m_ActiveGameMenuKind == GameMenuKind.System;
        m_IsGameMenuVisible = false;

        // ⚠️ 早期 return より前ではなくここで戻すこと。上のガードは
        //    「メニューが開いていない」ときに抜けるだけなので、退避の解除漏れは起きない。
        if (m_TutorialQuestCtrl != null)
            m_TutorialQuestCtrl.SetSuppressedByMenu(false);

        // ページ表示中に閉じられた場合はページも畳み、次回オープンをホームから始める。
        // m_IsGameMenuVisible を false にした後に呼ぶこと
        // （Close 系末尾の ShowGameMenuHomeAfterPageClosed を空振りさせるため）。
        ForceHideShopDialogue();
        ForceHideMiningDialogue();
        HideQuestJournal(false);
        HideTravelConfirm();
        HideSessionCloseConfirm();
        SetGameMenuHomeVisible(true);

        CanvasGroup group = m_GameMenu.MenuRootGroup;
        RectTransform groupRect = group.transform as RectTransform;
        DOTween.Kill(group, false);
        groupRect.DOKill();
        group.interactable = false;
        group.blocksRaycasts = false;

        // ミニマップは「メニューが消え切ってから」戻す。閉じ始めた時点で戻すと、
        // 縮んでいる最中のメニューと盤面が重なって見えるため、消灯の完了に合わせる。
        // ⚠️ 隠す側と違って解除は遅らせてよいが、演出の途中で例外が出るとここへ到達しない。
        //    その場合でも、次にメニューを開閉するか HUD が有効になり直した時点の
        //    再同期（MinimapHud.OnEnable）で戻る。
        if (immediate)
        {
            groupRect.localScale = Vector3.one;
            group.alpha = 0f;
            group.gameObject.SetActive(false);
            UpdateMinimapUiSuppression();
            SetMockBHudImmediateVisibility(true);
        }
        else if (wasSystemMenu)
        {
            group.DOFade(0f, 0.16f).SetUpdate(true).SetLink(group.gameObject)
                .OnComplete(() =>
                {
                    if (m_IsGameMenuVisible) return;
                    group.gameObject.SetActive(false);
                    UpdateMinimapUiSuppression();
                    SetMockBHudImmediateVisibility(true);
                });
        }
        else
        {
            // 非表示完了と中断の両方でHUDを再同期する。
            Sequence crtOff = DOTween.Sequence().SetLink(group.gameObject);
            crtOff.SetUpdate(true);
            crtOff.Append(group.DOFade(0f, .14f));
            crtOff.OnComplete(() =>
            {
                group.alpha = 0f;
                group.gameObject.SetActive(false);
                groupRect.localScale = Vector3.one;
                UpdateMinimapUiSuppression();
                SetMockBHudImmediateVisibility(true);
            });

            // ⚠️ OnComplete だけに任せない。演出の途中で Tween が Kill されると
            //    （メニューの開き直し、メニューUIの破棄）OnComplete は呼ばれず、
            //    ミニマップが隠れたまま取り残される。OnKill は完了・中断のどちらでも呼ばれる。
            //    通知は現在の UI 状態を配るだけなので、二重に呼んでも害はない
            //    （開き直しの場合は既に m_IsGameMenuVisible が true に戻っており、隠したままが正しい）。
            crtOff.OnKill(() =>
            {
                UpdateMinimapUiSuppression();
                if (!m_IsGameMenuVisible) SetMockBHudImmediateVisibility(true);
            });
        }

        InvalidateNavigationTargetCache();

        if (restoreCameraControl)
            RestoreGameplayCameraControlAfterModalUiClosed();

        m_ActiveGameMenuKind = GameMenuKind.None;
    }

    /// <summary>メニュー項目「ショップ」。メニューは開いたまま、中央ページとして表示する。</summary>
    public void OnGameMenuShopButton()
    {
        if (!IsGameplayMenuHomeVisible || IsMultiplayerConnectionTransitionBusy) return;
        if (!CanUseServiceDialogue(false, true)) return;
        SetGameMenuHomeVisible(false);
        m_GameMenu.ChannelNoise?.Play();
        EnterShopDIalogue().Forget();
    }

    /// <summary>メニュー項目「労働部屋」。メニューは開いたまま、中央ページとして表示する。</summary>
    public void OnGameMenuMiningButton()
    {
        if (!IsGameplayMenuHomeVisible || IsMultiplayerConnectionTransitionBusy) return;
        if (!CanUseServiceDialogue(true, true)) return;
        SetGameMenuHomeVisible(false);
        m_GameMenu.ChannelNoise?.Play();
        EnterMiningDialogue().Forget();
    }

    /// <summary>
    /// メニュー項目「カジノへ行く」。即移動せず、出発確認窓（フライトプラン）を開く。
    /// 確認窓が未配線のシーンでは従来どおり即移動する。
    /// </summary>
    public void OnGameMenuCasinoButton()
    {
        if (!IsGameplayMenuHomeVisible || IsMultiplayerConnectionTransitionBusy) return;
        HideGameMenu(true, false);
        OpenPlanetDestinationSelector();
    }

    /// <summary>惑星上メニューの「友達を誘う」。接続済みなら現在ロビー、ソロなら保存後に新規ロビーを使う。</summary>
    public void OnGameMenuInviteButton()
    {
        if (!m_IsGameMenuVisible || m_ActiveGameMenuKind != GameMenuKind.System || m_IsGameMenuHostStarting) return;

        var lobbyService = SpaceCasino.Network.SteamLobbyService.Instance;
        if (SpaceCasino.Network.MultiplayerSession.IsActive)
        {
            if (lobbyService != null && lobbyService.CurrentLobbyId != Steamworks.CSteamID.Nil)
            {
                SetGameMenuInviteStatus(GameMenuInviteStatus.Connected);
                lobbyService.OpenInviteDialog();
            }
            else
            {
                SetGameMenuInviteStatus(GameMenuInviteStatus.Busy);
            }
            return;
        }

        if (!CanStartHostFromGameMenu(out GameMenuInviteStatus unavailableStatus))
        {
            SetGameMenuInviteStatus(unavailableStatus);
            UpdateGameMenuInviteAvailability();
            return;
        }

        StartHostFromGameMenuAsync().Forget();
    }

    async UniTaskVoid StartHostFromGameMenuAsync()
    {
        if (m_IsGameMenuHostStarting) return;
        m_IsGameMenuHostStarting = true;
        UpdateGameMenuInviteAvailability();

        try
        {
            SetGameMenuInviteStatus(GameMenuInviteStatus.Saving);
            SaveManager saveManager = SaveManager.Instance;
            if (saveManager == null)
            {
                SetGameMenuInviteStatus(GameMenuInviteStatus.SaveFailed);
                return;
            }
            if (saveManager.IsSlotWriteBlocked)
            {
                SetGameMenuInviteStatus(GameMenuInviteStatus.SaveBlocked);
                return;
            }
            if (!await saveManager.SaveImmediateAsync())
            {
                SetGameMenuInviteStatus(GameMenuInviteStatus.SaveFailed);
                return;
            }
            await saveManager.WaitForPendingConfigSaveAsync();

            // 保存待ちの間に移動・参加要求・別画面が始まっていないかを作成直前に見直す。
            if (!CanStartHostFromGameMenu(out GameMenuInviteStatus unavailableStatus))
            {
                SetGameMenuInviteStatus(unavailableStatus);
                return;
            }

            SetGameMenuInviteStatus(GameMenuInviteStatus.Creating);
            bool created = await CreateFriendLobbyAsync(_ =>
                SetGameMenuInviteStatus(GameMenuInviteStatus.Creating));
            if (!created)
            {
                SetGameMenuInviteStatus(
                    SpaceCasino.Network.MultiplayerVersionGate.EvaluateHost() != null
                        ? GameMenuInviteStatus.VersionBlocked
                        : ResolveGameMenuHostFailureStatus());
                return;
            }

            SetGameMenuInviteStatus(GameMenuInviteStatus.Connected);
            ShowSessionHud(isHost: true);

            // 現在地・カメラ・建築物を維持したまま、メニューだけ閉じて招待を開く。
            HideGameMenu(true);
            SpaceCasino.Network.SteamLobbyService.Instance?.OpenInviteDialog();
        }
        catch (OperationCanceledException)
        {
            // シーン破棄。何もしない
        }
        finally
        {
            m_IsGameMenuHostStarting = false;
            if (this != null)
            {
                UpdateGameMenuInviteAvailability();
                SpaceCasino.Network.SteamLobbyService.Instance?.TryConsumePendingLobby();
            }
        }
    }

    bool CanStartHostFromGameMenu(out GameMenuInviteStatus unavailableStatus)
    {
        unavailableStatus = GameMenuInviteStatus.Busy;

        if (!SpaceCasino.Network.SteamBootstrap.Initialized ||
            SpaceCasino.Network.SteamLobbyService.Instance == null)
        {
            unavailableStatus = GameMenuInviteStatus.SteamUnavailable;
            return false;
        }

        if (SpaceCasino.Network.MultiplayerVersionGate.IsHostBlocked)
        {
            unavailableStatus = GameMenuInviteStatus.VersionBlocked;
            return false;
        }

        bool landed = StartSceneManager.Instance != null && StartSceneManager.Instance.LandingOnMyPlanet;
        if (!landed || m_OnCasinoScene || IsInsideHouse || m_IsCasinoPlaying || onBuildMode ||
            m_IsMovingExistingObject || m_IsMovingToPlanet || m_IsNpcTalking ||
            PaintableCanvas.IsAnyPainting || IsCinematicInputBlocked || IsContextMenuVisible ||
            IsGameplayMenuUiActive || m_IsTravelConfirmVisible || m_IsSessionCloseConfirmVisible ||
            SpaceCasino.House.HouseMiniGameHost.IsAnyPlaying ||
            SpaceCasino.Network.SteamBootstrap.PendingConnectLobbyId != 0 ||
            SpaceCasino.Network.SteamLobbyService.Instance.IsHostCreationPending)
        {
            return false;
        }

        unavailableStatus = GameMenuInviteStatus.None;
        return true;
    }

    GameMenuInviteStatus ResolveGameMenuHostFailureStatus()
    {
        var service = SpaceCasino.Network.SteamLobbyService.Instance;
        if (service == null) return GameMenuInviteStatus.SteamUnavailable;

        return service.LastHostFailure switch
        {
            SpaceCasino.Network.HostSessionFailure.SteamUnavailable => GameMenuInviteStatus.SteamUnavailable,
            SpaceCasino.Network.HostSessionFailure.VersionBlocked => GameMenuInviteStatus.VersionBlocked,
            SpaceCasino.Network.HostSessionFailure.Timeout => GameMenuInviteStatus.LobbyTimeout,
            SpaceCasino.Network.HostSessionFailure.Busy => GameMenuInviteStatus.Busy,
            _ => GameMenuInviteStatus.LobbyFailed
        };
    }

    void UpdateGameMenuInviteAvailability()
    {
        if (m_GameMenu?.InviteButton == null) return;

        bool connectedLobby = SpaceCasino.Network.MultiplayerSession.IsActive &&
            SpaceCasino.Network.SteamLobbyService.Instance != null &&
            SpaceCasino.Network.SteamLobbyService.Instance.CurrentLobbyId != Steamworks.CSteamID.Nil;
        bool canCreate = CanStartHostFromGameMenu(out GameMenuInviteStatus unavailableStatus);

        m_GameMenu.InviteButton.interactable = !m_IsGameMenuHostStarting && (connectedLobby || canCreate);

        if (connectedLobby)
            m_GameMenuInviteStatus = GameMenuInviteStatus.Connected;
        else if (!canCreate && m_GameMenuInviteStatus == GameMenuInviteStatus.None)
            m_GameMenuInviteStatus = unavailableStatus;
    }

    void SetGameMenuInviteStatus(GameMenuInviteStatus status)
    {
        m_GameMenuInviteStatus = status;
        UpdateGameMenuInviteTexts(m_CurrentLanguage);
    }

    void UpdateGameMenuInviteTexts(TextImport.LocalizationLanguage language)
    {
        if (m_GameMenu == null) return;

        if (m_GameMenu.InviteButtonLabel != null)
        {
            m_GameMenu.InviteButtonLabel.text = ResolveGameMenuInviteText(
                m_GameMenu.InviteButtonText, "友達を誘う", language);
            TMP_FontAsset font = m_FontSettings?.GetFont(language);
            if (font != null) m_GameMenu.InviteButtonLabel.font = font;
        }

        if (m_GameMenu.InviteStatusText == null) return;

        (TextImport.TextDataSO data, string fallback) = m_GameMenuInviteStatus switch
        {
            GameMenuInviteStatus.Connected => (m_GameMenu.InviteStatusConnectedText, "現在のロビーへ招待します"),
            GameMenuInviteStatus.Saving => (m_GameMenu.InviteStatusSavingText, "現在のスロットを保存中..."),
            GameMenuInviteStatus.Creating => (m_GameMenu.InviteStatusCreatingText, "フレンド限定ロビーを作成中..."),
            GameMenuInviteStatus.Busy => (m_GameMenu.InviteStatusBusyText, "現在の状態ではロビーを開始できません"),
            GameMenuInviteStatus.SteamUnavailable => (m_GameMenu.InviteStatusSteamUnavailableText, "Steamに接続できません"),
            GameMenuInviteStatus.SaveFailed => (m_GameMenu.InviteStatusSaveFailedText, "セーブに失敗したため、ソロプレイを続けます"),
            GameMenuInviteStatus.SaveBlocked => (m_GameMenu.InviteStatusSaveBlockedText, "このスロットは保存を停止しているため開始できません"),
            GameMenuInviteStatus.VersionBlocked => (m_GameMenu.InviteStatusVersionBlockedText, "ゲームを更新してからもう一度お試しください"),
            GameMenuInviteStatus.LobbyTimeout => (m_GameMenu.InviteStatusLobbyTimeoutText, "ロビー作成がタイムアウトしました。ソロプレイを続けます"),
            GameMenuInviteStatus.LobbyFailed => (m_GameMenu.InviteStatusLobbyFailedText, "ロビーを作成できませんでした。ソロプレイを続けます"),
            _ => (null, string.Empty)
        };

        m_GameMenu.InviteStatusText.text = ResolveGameMenuInviteText(data, fallback, language);
        TMP_FontAsset statusFont = m_FontSettings?.GetFont(language);
        if (statusFont != null) m_GameMenu.InviteStatusText.font = statusFont;
    }

    static string ResolveGameMenuInviteText(
        TextImport.TextDataSO data, string fallback, TextImport.LocalizationLanguage language)
    {
        string localized = data != null ? data.GetText(language) : null;
        return string.IsNullOrWhiteSpace(localized) ? fallback : localized;
    }

    /// <summary>出発確認窓を開く。メニューホームは背後に残したまま重ねて表示する。</summary>
    void ShowTravelConfirm()
    {
        if (m_GameMenu.TravelConfirmGroup == null || m_IsTravelConfirmVisible) return;

        m_IsTravelConfirmVisible = true;

        // 背後のホームは操作させない（見た目は残す）
        if (m_GameMenu.HomeGroup != null)
        {
            m_GameMenu.HomeGroup.interactable = false;
            m_GameMenu.HomeGroup.blocksRaycasts = false;
        }

        CanvasGroup group = m_GameMenu.TravelConfirmGroup;
        group.gameObject.SetActive(true);
        group.alpha = 1f;
        group.interactable = true;
        group.blocksRaycasts = true;

        UpdateTravelConfirmTexts();
        SE_InGameDialogueEnter();
        ClearNavigationSelectionForFreshOpen(EventSystem.current);
    }

    /// <summary>出発確認窓を閉じ、メニューホームの操作を戻す。</summary>
    void HideTravelConfirm()
    {
        if (!m_IsTravelConfirmVisible) return;

        m_IsTravelConfirmVisible = false;

        if (m_GameMenu.TravelConfirmGroup != null)
        {
            m_GameMenu.TravelConfirmGroup.alpha = 0f;
            m_GameMenu.TravelConfirmGroup.interactable = false;
            m_GameMenu.TravelConfirmGroup.blocksRaycasts = false;
            m_GameMenu.TravelConfirmGroup.gameObject.SetActive(false);
        }

        // メニューが開いたままの場合のみホームの操作を戻す
        if (m_IsGameMenuVisible && m_GameMenu.HomeGroup != null && m_GameMenu.HomeGroup.gameObject.activeSelf)
        {
            m_GameMenu.HomeGroup.interactable = true;
            m_GameMenu.HomeGroup.blocksRaycasts = true;
        }

        InvalidateNavigationTargetCache();
    }

    /// <summary>確認窓のフライトプラン表記（現在地・行き先・携行チップ）を現在の状況から更新する。</summary>
    void UpdateTravelConfirmTexts()
    {
        string homeName = m_GameMenu.HomePlanetNameText != null
            ? m_GameMenu.HomePlanetNameText.GetText(m_CurrentLanguage)
            : "HOME-01";
        string casinoName = m_GameMenu.CasinoPlanetNameText != null
            ? m_GameMenu.CasinoPlanetNameText.GetText(m_CurrentLanguage)
            : "CASINO PLANET";

        // 行き先は滞在状態で入れ替わる（往路＝カジノ／復路＝ホーム）
        bool toCasino = !m_IsAtCasinoPlanet;

        if (m_GameMenu.TravelOriginText != null)
            m_GameMenu.TravelOriginText.text = IsAtSnagonPlanet ? SnagonPlanetText : toCasino ? homeName : casinoName;
        if (m_GameMenu.TravelDestinationText != null)
            m_GameMenu.TravelDestinationText.text = IsAtSnagonPlanet ? RabbitText("destinations") : toCasino ? casinoName : homeName;
        if (m_GameMenu.TravelChipsText != null && m_ChipsHeldTMP != null)
            m_GameMenu.TravelChipsText.text = m_ChipsHeldTMP.text;
    }

    /// <summary>
    /// カジノボタンのラベル文言を、現在の滞在状態（m_IsAtCasinoPlanet）と言語から更新する。
    /// ・ホーム惑星滞在時: 「カジノへ行く」（CasinoButtonGoText）
    /// ・カジノ惑星滞在時: 「惑星に戻る」（CasinoButtonReturnText）
    /// Label から MultilingualText を外しコードで一元管理するため、
    /// ApplyLanguage 末尾・メニュー展開時・惑星到着時の3箇所から呼び出す。
    /// </summary>
    void UpdateCasinoButtonLabel(TextImport.LocalizationLanguage lang)
    {
        EnsureTutorialMenu();
        EnsureContextHudMenuButtons();
        if (m_GameMenu == null || m_GameMenu.CasinoButtonLabel == null) return;

        TextImport.TextDataSO data = m_IsAtCasinoPlanet
            ? m_GameMenu.CasinoButtonReturnText
            : m_GameMenu.CasinoButtonGoText;
        if (data == null) return;

        m_GameMenu.CasinoButtonLabel.text = RabbitHomeworldController.Instance != null ? RabbitText("destinations") : data.GetText(lang);

        // フォントは全体設定（m_FontSettings）に従う。撤去した MultilingualText のフォント適用分をここで補う。
        var font = m_FontSettings?.GetFont(lang);
        if (font != null)
            m_GameMenu.CasinoButtonLabel.font = font;
    }

    /// <summary>確認窓「出発」。Inspector の Button.onClick から配線する。</summary>
    public void OnTravelConfirmButton()
    {
        if (!m_IsTravelConfirmVisible) return;

        HideTravelConfirm();
        HideGameMenu(true, false);
        OpenPlanetDestinationSelector();
    }

    /// <summary>確認窓「中止」。Inspector の Button.onClick から配線する。</summary>
    public void OnTravelCancelButton()
    {
        if (!m_IsTravelConfirmVisible) return;

        HideTravelConfirm();
        ClearNavigationSelectionForFreshOpen(EventSystem.current);
    }

    // ---------------- セッション終了確認窓（ホストがタイトルへ戻るとき） ----------------

    /// <summary>
    /// セッション終了確認窓を開く。出発確認窓と同じく、メニューホームは背後に残したまま重ねる。
    /// 未配線なら false を返す（呼び出し側は確認なしで進める）。
    /// </summary>
    bool ShowSessionCloseConfirm()
    {
        if (m_GameMenu == null || m_GameMenu.SessionCloseConfirmGroup == null) return false;
        if (m_IsSessionCloseConfirmVisible) return true;

        m_IsSessionCloseConfirmVisible = true;

        // 背後のホームは操作させない（見た目は残す）
        if (m_GameMenu.HomeGroup != null)
        {
            m_GameMenu.HomeGroup.interactable = false;
            m_GameMenu.HomeGroup.blocksRaycasts = false;
        }

        CanvasGroup group = m_GameMenu.SessionCloseConfirmGroup;
        group.gameObject.SetActive(true);
        group.alpha = 1f;
        group.interactable = true;
        group.blocksRaycasts = true;

        UpdateSessionCloseConfirmTexts();
        SE_InGameDialogueEnter();
        ClearNavigationSelectionForFreshOpen(EventSystem.current);
        return true;
    }

    /// <summary>セッション終了確認窓を閉じ、メニューホームの操作を戻す。</summary>
    void HideSessionCloseConfirm()
    {
        if (!m_IsSessionCloseConfirmVisible) return;

        m_IsSessionCloseConfirmVisible = false;

        if (m_GameMenu.SessionCloseConfirmGroup != null)
        {
            m_GameMenu.SessionCloseConfirmGroup.alpha = 0f;
            m_GameMenu.SessionCloseConfirmGroup.interactable = false;
            m_GameMenu.SessionCloseConfirmGroup.blocksRaycasts = false;
            m_GameMenu.SessionCloseConfirmGroup.gameObject.SetActive(false);
        }

        // メニューが開いたままの場合のみホームの操作を戻す
        if (m_IsGameMenuVisible && m_GameMenu.HomeGroup != null && m_GameMenu.HomeGroup.gameObject.activeSelf)
        {
            m_GameMenu.HomeGroup.interactable = true;
            m_GameMenu.HomeGroup.blocksRaycasts = true;
        }

        InvalidateNavigationTargetCache();
    }

    /// <summary>
    /// ESC 押下時、セッション終了確認窓が開いていればそれだけを閉じる。
    /// 閉じた場合は true を返し、呼び出し側はメニュー自体の開閉を行わない。
    /// </summary>
    public bool TryCloseSessionCloseConfirm()
    {
        if (!m_IsSessionCloseConfirmVisible) return false;

        HideSessionCloseConfirm();
        ClearNavigationSelectionForFreshOpen(EventSystem.current);
        return true;
    }

    /// <summary>セッション終了確認窓のゲームパッドナビゲーション対象（終了・中止）を収集する。</summary>
    void AddSessionCloseConfirmNavigationTargets(List<GameObject> targets)
    {
        AddButtonTarget(targets, m_GameMenu.SessionCloseConfirmButton, false);
        AddButtonTarget(targets, m_GameMenu.SessionCloseCancelButton, false);
    }

    /// <summary>確認窓「終了する」。Inspector の Button.onClick から配線する。</summary>
    public void OnSessionCloseConfirmButton()
    {
        if (!m_IsSessionCloseConfirmVisible) return;

        HideSessionCloseConfirm();
        ConfirmHostSessionCloseAndReturnToTitle();
    }

    /// <summary>確認窓「中止」。Inspector の Button.onClick から配線する。</summary>
    public void OnSessionCloseCancelButton()
    {
        if (!m_IsSessionCloseConfirmVisible) return;

        HideSessionCloseConfirm();
        ClearNavigationSelectionForFreshOpen(EventSystem.current);
    }

    /// <summary>メニュー項目「設定」。メニューは開いたまま、設定画面をページとして表示する。</summary>
    public void OnGameMenuSettingButton()
    {
        if (!m_IsGameMenuVisible || m_ActiveGameMenuKind != GameMenuKind.System ||
            IsMultiplayerConnectionTransitionBusy) return;
        SetGameMenuHomeVisible(false);
        OpenInGameSettingDialogueAsync().Forget();
    }

    public void OnSystemMenuResumeButton()
    {
        if (m_IsGameMenuVisible && m_ActiveGameMenuKind == GameMenuKind.System)
            HideGameMenu();
    }

    /// <summary>メニューホーム（4項目ボタン群）の表示を切り替える。メニュー自体の暗幕は維持する。</summary>
    void SetGameMenuHomeVisible(bool visible)
    {
        if (m_GameMenu == null) return;
        SetHomeGroupVisible(m_GameMenu.HomeGroup, visible && m_ActiveGameMenuKind == GameMenuKind.Gameplay);
        SetHomeGroupVisible(m_GameMenu.SystemHomeGroup, visible && m_ActiveGameMenuKind == GameMenuKind.System);
    }

    static void SetHomeGroupVisible(CanvasGroup home, bool visible)
    {
        if (home == null) return;
        home.gameObject.SetActive(visible);
        home.alpha = visible ? 1f : 0f;
        home.interactable = visible;
        home.blocksRaycasts = visible;
    }

    /// <summary>
    /// ページ（ショップ/労働部屋）が閉じたときにメニューホームへ戻す（階層型動線）。
    /// CloseShopDialogue / CloseMiningDialogue の末尾から呼ばれる。
    /// メニューごと閉じる HideGameMenu 経由ではフラグが先に false になるため何もしない。
    /// </summary>
    void ShowGameMenuHomeAfterPageClosed()
    {
        if (!m_IsGameMenuVisible) return;

        SetGameMenuHomeVisible(true);
        if (m_ActiveGameMenuKind == GameMenuKind.Gameplay)
            m_GameMenu.ChannelNoise?.Play();
        ClearNavigationSelectionForFreshOpen(EventSystem.current);
    }

    /// <summary>
    /// メニューホームのテレメトリ表示（所持チップ／住人／建築物）を更新する。
    /// 参照が未配線の項目は何もしない（演出用の任意機能）。
    /// </summary>
    void UpdateGameMenuTelemetry()
    {
        if (m_GameMenu.TelemetryChipsText != null && m_ChipsHeldTMP != null)
            m_GameMenu.TelemetryChipsText.text = m_ChipsHeldTMP.text;

        if (m_GameMenu.TelemetryNpcCountText != null)
        {
            var registry = SpaceCasino.NPC.NpcDataRegistry.Instance;
            m_GameMenu.TelemetryNpcCountText.text =
                registry != null ? registry.GetAllData().Count.ToString("00") : "--";
        }

        if (m_GameMenu.TelemetryBuildCountText != null)
        {
            int count = UnityEngine.Object.FindObjectsByType<PlacedObjectMarker>(FindObjectsSortMode.None).Length;
            m_GameMenu.TelemetryBuildCountText.text = count.ToString("00");
        }
    }

    /// <summary>
    /// 常時HUDの右上メニューボタンから呼ばれるトグル。Inspector の Button.onClick から配線する。
    /// ESC（ShowSettingAction）経由のガードと整合する条件のみ通す。
    /// </summary>
    public void OnClickGameMenuButton()
    {
        if (!HasGameMenuUi) return;
        if (m_IsFeedbackVisible) return;
        if (IsMultiplayerConnectionTransitionBusy) return;

        if (TryCloseTravelConfirm())
            return;
        if (TryCloseSessionCloseConfirm())
            return;

        if (m_IsGameMenuVisible)
        {
            if (m_ActiveGameMenuKind == GameMenuKind.Gameplay)
                HideGameMenu();
            return;
        }

        if (onBuildMode || IsCasinoPlaying || IsContextMenuVisible ||
            IsGameplayMenuUiActive || IsCinematicInputBlocked ||
            StartScene.IsAnimation)
            return;
        if (IsSettingOrLanguageDialogueActive()) return;

        ShowGameMenu();
    }

    void ToggleGameplayMenuFromHotkey()
    {
        if (m_IsFeedbackVisible) return;

        if (IsGameplayMenuHomeVisible ||
            m_IsGameMenuVisible && m_QuestJournalView != null && m_QuestJournalView.gameObject.activeInHierarchy)
        {
            HideGameMenu();
            return;
        }

        // 子画面ではTabを従来の項目移動に譲る。
        if (m_IsGameMenuVisible || IsAnyNavigableUiVisible()) return;
        OnClickGameMenuButton();
    }

    /// <summary>
    /// ESC 押下時、確認窓が開いていれば確認窓だけを閉じる。
    /// 閉じた場合は true を返し、呼び出し側はメニュー自体の開閉を行わない。
    /// </summary>
    public bool TryCloseTravelConfirm()
    {
        if (TryCloseQuestJournal()) return true;
        if (!m_IsTravelConfirmVisible) return false;

        HideTravelConfirm();
        ClearNavigationSelectionForFreshOpen(EventSystem.current);
        return true;
    }

    /// <summary>出発確認窓のゲームパッドナビゲーション対象（出発・中止）を収集する。</summary>
    void AddTravelConfirmNavigationTargets(List<GameObject> targets)
    {
        AddButtonTarget(targets, m_GameMenu.TravelConfirmButton, false);
        AddButtonTarget(targets, m_GameMenu.TravelCancelButton, false);
    }

    /// <summary>全画面メニュー表示中のゲームパッドナビゲーション対象（5項目）を収集する。</summary>
    void AddGameMenuNavigationTargets(List<GameObject> targets)
    {
        if (!HasGameMenuUi) return;

        if (m_QuestJournalView != null && m_QuestJournalView.gameObject.activeInHierarchy)
        {
            AddButtonTarget(targets, m_QuestJournalView.BackButton, false);
            return;
        }

        if (m_ActiveGameMenuKind == GameMenuKind.System)
        {
            AddButtonTarget(targets, m_GameMenu.ResumeButton, false);
            AddButtonTarget(targets, m_GameMenu.SettingButton, false);
            AddButtonTarget(targets, m_GameMenu.FeedbackButton, false);
            AddButtonTarget(targets, m_GameMenu.InviteButton, false);
            return;
        }

        AddButtonTarget(targets, m_GameMenu.ShopButton, false);
        AddButtonTarget(targets, m_GameMenu.MiningButton, false);
        AddButtonTarget(targets, m_QuestMenuButton, false);
        AddButtonTarget(targets, m_GameMenu.CasinoButton, false);
        AddButtonTarget(targets, m_TutorialPauseButton, false);
        AddButtonTarget(targets, m_TutorialHelpButton, false);
        AddButtonTarget(targets, m_ContextMapButton, false);
        AddButtonTarget(targets, m_ContextControlsButton, false);
    }
}

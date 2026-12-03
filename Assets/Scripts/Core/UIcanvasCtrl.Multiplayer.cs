using Cysharp.Threading.Tasks;
using DG.Tweening;
using Mirror;
using SpaceCasino.Network;
using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using Steamworks;
using TextImport;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public partial class UIcanvasCtrl : MonoBehaviour
{
    [Header("マルチプレイ（友達と遊ぶ）")]
    [SerializeField, Tooltip("セッション中HUD（メンバーリスト・招待・退出）のルート")]
    CanvasGroup m_SessionHudCanvasGroup;
    [SerializeField] TMP_Text m_SessionMemberListText;
    [SerializeField, Tooltip("左HUDのマルチプレイタブを含むルート")]
    CanvasGroup m_MultiplayerHudGroup;
    [SerializeField] SideHudTab m_MultiplayerHudTab;
    [SerializeField, Tooltip("マルチプレイダイアログ全体")]
    CanvasGroup m_MultiplayerDialogGroup;
    [SerializeField, Tooltip("左からスライドするマルチプレイパネル")]
    RectTransform m_MultiplayerDialogPanel;
    [SerializeField, Tooltip("参加者一覧の8行")]
    MultiplayerMemberRow[] m_SessionMemberRows;
    [SerializeField] ScrollRect m_SessionMemberScroll;
    [SerializeField] Button m_SessionInviteButton;
    [SerializeField] Button m_SessionLeaveButton;
    [SerializeField, Tooltip("ホスト切断ダイアログのルート")]
    CanvasGroup m_SessionDisconnectDialogue;
    [SerializeField] TMP_Text m_SessionDisconnectText;
    [SerializeField, Tooltip("メンバーの惑星へ移動する追従ボタン（別惑星のメンバーが居るときのみ表示）")]
    Button m_SessionFollowButton;
    [SerializeField, Tooltip("ゲスト滞在中に非表示・操作不可にするHUD群（建築/ショップ/採掘/移動ボタン等）")]
    CanvasGroup[] m_GuestSessionHideTargets;
    [SerializeField, Tooltip("ソロ中の招待受諾確認ダイアログのルート")]
    CanvasGroup m_JoinConfirmDialogue;
    [SerializeField, Tooltip("セッション通知トースト（着席拒否・NPC代行等）のルート")]
    CanvasGroup m_SessionNoticeGroup;
    [SerializeField] TMP_Text m_SessionNoticeText;
    [SerializeField, Tooltip("着席拒否の通知文言（TableSeatOccupied）")]
    TextDataSO m_TableSeatOccupiedText;
    [SerializeField, Tooltip("セーブ失敗の通知文言。未割り当てでも日本語の既定文が出る")]
    TextDataSO m_SaveFailedNoticeText;
    [SerializeField, Tooltip("セーブが読めず保存を止めているときの通知文言。未割り当てでも日本語の既定文が出る")]
    TextDataSO m_SaveBlockedNoticeText;

    [Header("マルチプレイHUD文言")]
    [SerializeField] TextDataSO m_MultiplayerYouTagText;
    [SerializeField] TextDataSO m_MultiplayerHostTagText;
    [SerializeField] TextDataSO m_MultiplayerConnectingText;
    [SerializeField] TextDataSO m_MultiplayerHomePlanetText;
    [SerializeField] TextDataSO m_MultiplayerCasinoPlanetText;
    [SerializeField] TextDataSO m_MultiplayerHouseInteriorText;

    [Header("待機ロビー（マルチプレイ卓）")]
    [SerializeField, Tooltip("待機ロビーのルート CanvasGroup")]
    CanvasGroup m_TableLobbyGroup;
    [SerializeField, Tooltip("ロビー見出し（TableLobbyTitle）")]
    TMP_Text m_TableLobbyTitleText;
    [SerializeField, Tooltip("メンバー行（席0〜3の順。空席は非表示）")]
    GameObject[] m_TableLobbyMemberRows;
    [SerializeField, Tooltip("各行のプレイヤー名")]
    TMP_Text[] m_TableLobbyMemberNameTexts;
    [SerializeField, Tooltip("各行の準備状態表示")]
    TMP_Text[] m_TableLobbyMemberStatusTexts;
    [SerializeField, Tooltip("卓オーナー用『今すぐ開始』ボタン")]
    Button m_TableLobbyStartButton;
    [SerializeField, Tooltip("非オーナー用『準備完了/解除』トグルボタン")]
    Button m_TableLobbyReadyButton;
    [SerializeField, Tooltip("準備トグルボタンのラベル")]
    TMP_Text m_TableLobbyReadyButtonLabel;

    [Header("待機ロビー文言")]
    [SerializeField] TextDataSO m_TableLobbyStatusReadyText;
    [SerializeField] TextDataSO m_TableLobbyStatusWaitingText;
    [SerializeField] TextDataSO m_TableLobbyOwnerTagText;
    [SerializeField] TextDataSO m_TableLobbyReadyText;
    [SerializeField] TextDataSO m_TableLobbyUnreadyText;

    CasinoTableSession m_ActiveLobbySession;

    [SerializeField, Tooltip("切断NPC代行の通知文言（TableSeatAbandonedNpc。{0}=退出者名）")]
    TextDataSO m_TableSeatAbandonedText;
    [SerializeField] TMP_Text m_JoinConfirmText;

    CancellationTokenSource m_SessionNoticeCts;

    /// <summary>ネットワーク卓のインタラクトが着席拒否で不成立になったとき発火する（軌道カメラの開始待ち中断用）</summary>
    public event Action OnCasinoInteractDeclined;

    // 確認待ちの参加先ロビーID（0=なし）
    ulong m_PendingJoinLobbyId;

    internal bool IsInGameJoinConfirmationOpen =>
        m_JoinConfirmDialogue != null && m_JoinConfirmDialogue.gameObject.activeInHierarchy;

    bool m_IsJoiningFromInGame;
    int m_InGameJoinRequestGeneration;

    BuildObjectInventory m_GuestOwnInventoryBackup;
    BuildObjectInventory m_GuestHostFrame;
    ulong m_GuestActiveHostSteamId;

    bool m_MultiplayerHooksInitialized;

    /// <summary>保存・バージョン確認・ロビー作成・参加予約のいずれかが進行中か。</summary>
    bool IsMultiplayerConnectionTransitionBusy =>
        m_IsFriendHostStarting || m_IsGameMenuHostStarting ||
        m_IsTitleJoinSelectionActive || m_IsJoiningFromInGame ||
        (SteamLobbyService.Instance != null && SteamLobbyService.Instance.IsJoinOperationPending);

    /// <summary>Start() から呼ばれる。セッションイベントの購読を行う。</summary>
    void InitializeMultiplayerSessionHooks()
    {
        if (m_MultiplayerHooksInitialized) return;
        m_MultiplayerHooksInitialized = true;

        MultiplayerSession.OnGuestConnected += OnGuestSessionConnected;
        MultiplayerSession.OnGuestJoinStarted += OnGuestJoinStarted;
        MultiplayerSession.OnSessionEnded += OnMultiplayerSessionEnded;
        NetworkPlayerAvatar.OnAnyRosterChanged += RefreshSessionMemberList;

        foreach (CasinoTableSession table in FindObjectsByType<CasinoTableSession>(
            FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            table.OnSeatAbandoned += OnTableSeatAbandoned;
        }

        if (SteamLobbyService.Instance != null)
        {
            SteamLobbyService.Instance.OnLobbyMembersChanged += RefreshSessionMemberList;
            SteamLobbyService.Instance.OnJoinFailed += OnLobbyJoinFailed;
            SteamLobbyService.Instance.OnInGameJoinRequested += OnInGameJoinRequested;
            SteamLobbyService.Instance.OnTitleJoinRequested += OnTitleJoinRequested;
            SteamLobbyService.Instance.TryConsumePendingLobby();
        }
    }

    /// <summary>
    /// 静的イベントの購読解除。シーン再ロードで破棄された旧インスタンスへの
    /// 配送を防ぐため必ず呼ぶこと（既存のOnDestroyがあればそこから呼ぶ）。
    /// </summary>
    void ReleaseMultiplayerSessionHooks()
    {
        if (!m_MultiplayerHooksInitialized) return;
        m_MultiplayerHooksInitialized = false;

        MultiplayerSession.OnGuestConnected -= OnGuestSessionConnected;
        MultiplayerSession.OnGuestJoinStarted -= OnGuestJoinStarted;
        MultiplayerSession.OnSessionEnded -= OnMultiplayerSessionEnded;
        NetworkPlayerAvatar.OnAnyRosterChanged -= RefreshSessionMemberList;

        foreach (CasinoTableSession table in FindObjectsByType<CasinoTableSession>(
            FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            table.OnSeatAbandoned -= OnTableSeatAbandoned;
        }

        if (SteamLobbyService.Instance != null)
        {
            SteamLobbyService.Instance.OnLobbyMembersChanged -= RefreshSessionMemberList;
            SteamLobbyService.Instance.OnJoinFailed -= OnLobbyJoinFailed;
            SteamLobbyService.Instance.OnInGameJoinRequested -= OnInGameJoinRequested;
            SteamLobbyService.Instance.OnTitleJoinRequested -= OnTitleJoinRequested;
        }
    }

    // ---------------- タイトル「友達と遊ぶ」ダイアログ ----------------

    /// <summary>「招待する」ボタン: 自分がホストになって惑星へ降り、Steam招待を開く</summary>
    public void OnClickFriendInvite()
    {
        FriendHostStartAsync().Forget();
    }

    /// <summary>ホスト開始処理が走っている最中か。</summary>
    bool m_IsFriendHostStarting;

    async UniTaskVoid FriendHostStartAsync()
    {
        if (StartScene.IsAnimation) return;
        if (m_IsFriendHostStarting) return;
        if (m_IsTitleJoinSelectionActive || SteamBootstrap.PendingConnectLobbyId != 0)
        {
            SteamLobbyService.Instance?.TryConsumePendingLobby();
            return;
        }
        if (!SteamBootstrap.Initialized || SteamLobbyService.Instance == null)
        {
            SetFriendStatusText("Steamに接続できません。Steamクライアントを起動してください");
            return;
        }

        m_IsFriendHostStarting = true;
        try
        {
            bool created = await CreateFriendLobbyAsync(SetFriendStatusText);
            if (!created) return;

            ClearPreparedFriendSaveSlot();

            // ダイアログを直接閉じて、選択済みスロットから通常の着地フローへ進む。
            StartScene.FriendDialogue.alpha = 0f;
            StartScene.FriendDialogue.gameObject.SetActive(false);
            BeginLandingImmediately();

            ShowSessionHud(isHost: true);

            await UniTask.WaitUntil(() => !StartScene.IsAnimation,
                cancellationToken: this.GetCancellationTokenOnDestroy());
            SteamLobbyService.Instance.OpenInviteDialog();
        }
        finally
        {
            m_IsFriendHostStarting = false;
            SteamLobbyService.Instance?.TryConsumePendingLobby();
        }
    }

    /// <summary>タイトルと惑星メニューで共有するロビー作成本体。</summary>
    async UniTask<bool> CreateFriendLobbyAsync(Action<string> setStatus)
    {
        // ⚠️ 判定の前に配信の取得完了を待つこと。待たずに判定すると、起動直後に押した人だけ
        //    「最新が不明」＝従来動作になり、古いビルドでもホストを立てられてしまう。
        //    取得は最長でもタイムアウト（8秒）で必ず終わる。
        if (!SpaceCasino.Notice.GameNoticeService.IsLatestKnown)
        {
            setStatus?.Invoke("ゲームバージョンを確認中...");
            await SpaceCasino.Notice.GameNoticeService.WaitForFetchAsync()
                .AttachExternalCancellation(this.GetCancellationTokenOnDestroy());
        }

        // 古いバージョンではホストを立てさせない（最新版が不明なあいだは従来どおり通す）
        string hostRefusal = MultiplayerVersionGate.EvaluateHost();
        if (hostRefusal != null)
        {
            setStatus?.Invoke(hostRefusal);
            return false;
        }

        setStatus?.Invoke("ロビーを作成中...");
        bool created = await SteamLobbyService.Instance.HostSessionAsync();
        if (!created)
        {
            setStatus?.Invoke(GetHostFailureFallback(SteamLobbyService.Instance.LastHostFailure));
            return false;
        }
        return true;
    }

    static string GetHostFailureFallback(HostSessionFailure failure)
    {
        return failure switch
        {
            HostSessionFailure.SteamUnavailable => "Steamに接続できません。Steamクライアントを起動してください",
            HostSessionFailure.Busy => "ほかの接続処理が進行中です",
            HostSessionFailure.VersionBlocked => MultiplayerVersionGate.MSG_SELF_OUTDATED,
            HostSessionFailure.Timeout => "ロビーの作成がタイムアウトしました",
            _ => "ロビーの作成に失敗しました"
        };
    }

    /// <summary>「参加する」ボタン: 招待待機状態にする（招待受諾で自動参加する）</summary>
    public void OnClickFriendJoin()
    {
        if (m_IsFriendHostStarting || m_IsTitleJoinSelectionActive) return;
        if (!SteamBootstrap.Initialized)
        {
            SetFriendStatusText("Steamに接続できません。Steamクライアントを起動してください");
            return;
        }

        // 自分が古いことは招待を待つまでもなく分かるので、待たせる前に伝える
        if (SpaceCasino.Notice.GameNoticeService.IsUpdateAvailable)
        {
            SetFriendStatusText(MultiplayerVersionGate.MSG_SELF_OUTDATED);
            return;
        }

        SetFriendStatusText("フレンドの招待を待っています...\nSteamオーバーレイ（Shift+Tab）から招待を受けると自動で参加します");
    }

    /// <summary>タイトル画面で参加要求を処理している最中か。複数 callback による二重選択を防ぐ。</summary>
    bool m_IsTitleJoinSelectionActive;

    void OnTitleJoinRequested(ulong lobbyId)
    {
        if (m_IsTitleJoinSelectionActive || m_IsFriendHostStarting) return;
        JoinFromTitleWithSlotSelectAsync(lobbyId).Forget();
    }

    /// <summary>
    /// 起動引数・Steam招待・フレンドリストJoinを、セーブ選択とロード完了の後に参加へ進める。
    /// </summary>
    async UniTaskVoid JoinFromTitleWithSlotSelectAsync(ulong requestedLobbyId)
    {
        m_IsTitleJoinSelectionActive = true;
        try
        {
            CancellationToken token = this.GetCancellationTokenOnDestroy();

            // 起動招待は UI 構築より先に届く。黒画面とタイトル演出が終わるまで予約を保持する。
            await UniTask.WaitWhile(() => IsBootBlackScreenActive, cancellationToken: token);
            await UniTask.WaitWhile(() => StartScene.IsAnimation, cancellationToken: token);
            await UniTask.WaitWhile(() =>
                    (StartScene.SettingDialogue != null && StartScene.SettingDialogue.gameObject.activeSelf) ||
                    (StartScene.LanguageDialogue != null && StartScene.LanguageDialogue.gameObject.activeSelf),
                cancellationToken: token);
            await UniTask.WaitWhile(() => m_IsSaveSlotSelectOpen, cancellationToken: token);
            // 招待が既存のソロ用スロット選択中に届き、その選択から着地が始まった場合。
            // 選択画面を重ねず、着地完了後に通常のインゲーム参加確認へ引き継ぐ。
            await UniTask.WaitWhile(() => StartScene.IsAnimation, cancellationToken: token);

            if (SteamBootstrap.PendingConnectLobbyId != requestedLobbyId || MultiplayerSession.IsActive)
                return;
            if (StartSceneManager.Instance != null && StartSceneManager.Instance.LandingOnMyPlanet)
            {
                OnInGameJoinRequested(requestedLobbyId);
                return;
            }

            int slot = ClaimPreparedFriendSaveSlot(requestedLobbyId);
            if (slot <= 0)
                slot = SteamBootstrap.PendingConnectSaveSlot;
            if (slot <= 0)
                slot = await SelectSaveSlotAsync();

            // 選択中に別の招待へ置き換わった場合、古いロビーを予約し直してはいけない。
            if (SteamBootstrap.PendingConnectLobbyId != requestedLobbyId)
                return;

            if (slot <= 0)
            {
                ClearPreparedFriendSaveSlot();
                SteamLobbyService.Instance?.CancelPendingJoin();
                return;
            }

            // ロビーと使用スロットを同じ予約へ結び付ける。再ロード先でもこの組を照合する。
            SteamBootstrap.SetPendingLobby(requestedLobbyId, slot);

            if (NeedsReloadForSlot(slot))
            {
                ReloadSceneForSlot(slot, autoLanding: false, openFriendDialogue: false);
                return;
            }

            ClearPreparedFriendSaveSlot();
            SteamLobbyService.Instance?.JoinPendingLobbyAfterSlotReady(slot);
        }
        catch (OperationCanceledException)
        {
            // シーン再ロード。予約は次の UIcanvasCtrl が引き継ぐ。
        }
        finally
        {
            m_IsTitleJoinSelectionActive = false;

            // 処理中に別ロビーの要求へ置き換わった場合は、残った予約を新しい処理へ渡す。
            if (this != null && SteamBootstrap.PendingConnectLobbyId != 0 &&
                SteamBootstrap.PendingConnectLobbyId != requestedLobbyId)
            {
                SteamLobbyService.Instance?.TryConsumePendingLobby();
            }
        }
    }

    void OnLobbyJoinFailed(string reason)
    {
        SetFriendStatusText(reason);
        ShowJoinFailureNoticeAsync(reason).Forget();
    }

    /// <summary>参加失敗の理由を見えるところへ出す（多重起動防止）。</summary>
    bool m_IsShowingJoinFailureNotice;

    /// <summary>
    /// 参加できなかった理由を、友達ダイアログが出ていない経路でも見えるようにする。
    ///
    /// ⚠️ FriendStatusText は友達ダイアログの中にある。フレンドリストから直接参加した場合、
    ///    タイトルではダイアログが閉じたままなので、文字を入れても誰の目にも触れない。
    /// </summary>
    async UniTaskVoid ShowJoinFailureNoticeAsync(string reason)
    {
        if (m_IsShowingJoinFailureNotice) return;
        m_IsShowingJoinFailureNotice = true;

        try
        {
            CancellationToken token = this.GetCancellationTokenOnDestroy();

            // ソロ滞在中に招待を受諾した場合。タイトルUIは出ていないのでHUDのトーストで伝える
            if (StartSceneManager.Instance != null && StartSceneManager.Instance.LandingOnMyPlanet)
            {
                await ShowNotificationAsync(reason, JOIN_FAILURE_NOTICE_SECONDS, token);
                return;
            }

            if (StartScene?.FriendDialogue == null) return;
            if (StartScene.FriendDialogue.gameObject.activeSelf) return;   // 既に見えている

            // 他のダイアログを開いている最中に割り込まない（設定・言語・スロット選択）
            if (m_IsSaveSlotSelectOpen) return;
            if (StartScene.SettingDialogue != null && StartScene.SettingDialogue.gameObject.activeSelf) return;
            if (StartScene.LanguageDialogue != null && StartScene.LanguageDialogue.gameObject.activeSelf) return;
            if (StartScene.StartDialogue == null || !StartScene.StartDialogue.gameObject.activeSelf) return;

            try
            {
                await UniTask.WaitWhile(() => StartScene.IsAnimation, cancellationToken: token)
                    .Timeout(TimeSpan.FromSeconds(JOIN_FAILURE_NOTICE_SECONDS));
            }
            catch (TimeoutException)
            {
                return;   // 何かの演出中。無理に割り込まない
            }

            await SwitchFromStartToFriendDialogueAsync(token);
        }
        catch (OperationCanceledException)
        {
            // シーン破棄。何もしない
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[UIcanvasCtrl] 参加失敗の通知に失敗しました: {e.Message}");
        }
        finally
        {
            m_IsShowingJoinFailureNotice = false;
        }
    }

    /// <summary>参加失敗トーストの表示秒数、およびタイトルの演出待ちの上限秒数。</summary>
    const float JOIN_FAILURE_NOTICE_SECONDS = 6f;

    void SetFriendStatusText(string text)
    {
        if (StartScene.FriendStatusText != null)
            StartScene.FriendStatusText.text = text;
    }

    // ---------------- ゲスト着地 ----------------

    void OnGuestSessionConnected()
    {
        GuestLandingAsync().Forget();
    }

    /// <summary>
    /// ゲストとしてホスト惑星へ降り立つ演出。GameStartButtonAsyncの簡略版で、
    /// ホスト惑星専用インベントリを初期化し、常設HUDを表示する。
    /// </summary>
    /// <summary>ゲスト着地演出が動作中か。二重起動だけを防ぐ。</summary>
    bool m_IsGuestLandingActive;

    async UniTaskVoid GuestLandingAsync()
    {
        // ⚠️ ここで StartScene.IsAnimation を見てはならない。
        //    ローディング演出（GuestJoinLoadingAsync）が接続より前にそれを立てるため、
        //    「立っていたら return」にすると着地が一度も走らず、
        //    HUD もタイトルも無い画面で操作不能になる。二重起動は専用フラグで防ぐ。
        if (m_IsGuestLandingActive) return;
        m_IsGuestLandingActive = true;
        StartScene.IsAnimation = true;

        // ⚠️ NPCの停止は地形の作り直しより前に行うこと。
        //    作り直しで足元のメッシュと経路探索グラフが丸ごと入れ替わるため、
        //    その間NPCを生かしておくと旧地形基準の経路のまま歩き続ける。
        NpcSpawnManager.Instance?.SuspendSpawning();

        // ホストとの同期（地形＋建築物）が終わるまで待つ。
        // 画面はローディング演出（GuestJoinLoadingAsync）が覆っている。
        if (!await WaitForGuestJoinCompletedAsync())
        {
            // 参加を打ち切った。切断ダイアログ側がタイトルへ戻す。
            StartScene.IsAnimation = false;
            m_IsGuestLandingActive = false;
            return;
        }

        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;

        // 覆いが解けるまで待ってからHUDを出す（ローディング演出が後始末も行う）
        try
        {
            await UniTask.WaitUntil(
                () => !m_IsGuestJoinLoadingActive,
                cancellationToken: this.GetCancellationTokenOnDestroy())
                .Timeout(TimeSpan.FromSeconds(GUEST_JOIN_OVERLAY_WAIT_TIMEOUT_SECONDS));
        }
        catch (TimeoutException)
        {
            Debug.LogWarning("[GuestLanding] ローディング演出の終了を待てませんでした。そのまま進みます。");
        }

        // ローディング演出が動かなかった場合に備え、タイトルは必ず畳んでおく
        HideTitleUiForGuestJoin();

        // ⚠️ タイトル判定はここで必ず降ろすこと。降ろすのは「スタート押下」（GameStartButtonAsync）
        //    だけで、ゲスト参加はそこを通らない。立てたままだと、ゲストは
        //    ShouldBlockBuildContextMenuInput() に弾かれて建築物の右クリックメニューを
        //    一度も開けない。あわせてイベント通知（ショップ更新・NPC出現・採掘完了）が
        //    セッション中ずっと抑制され、砂嵐も止まり、建築物の LOD 距離もタイトル用のまま残る。
        // ⚠️ ここで ApplyBuildObjectViewProfile() を呼ばないこと。この時点ではまだ
        //    タイトル周回軌道の上に居り（onOverviewMode は true）、呼ぶと目の前で
        //    Title から Overview へ切り替わって小物の精細度が落ちる。降下の開始で
        //    onOverviewMode が false になれば setter が自動で計算し直す。
        //    ソロ側（GameStartButtonAsync）も同じ理由で呼んでいない。
        IsTitleScreenActive = false;

        // ソロの降り立ち（GameStartButtonAsync）と同じく、タイトルの吹き出しを畳んでから降りる
        HideStoryBubbleForTitleExit();

        StartSceneManager.Instance.LandingOnMyPlanet = true;
        AudioManager.Instance?.PlayBgm(m_SceneBgmType);

        m_HomeSceneParentCanvasGroup.alpha = 0.0f;
        m_HomeSceneParentCanvasGroup.gameObject.SetActive(true);

        try
        {
            DOTween.Kill(m_HomeSceneParentCanvasGroup);
            await DOTween.To(
                () => m_HomeSceneParentCanvasGroup.alpha,
                x => m_HomeSceneParentCanvasGroup.alpha = x,
                1.0f, 1.0f
            ).ToUniTask();
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[GuestLanding] フェードイン中断: {e.Message}");
            m_HomeSceneParentCanvasGroup.alpha = 1.0f;
        }

        // ゲストも常設HUDを表示し、建築インベントリだけをホスト惑星専用枠へ切り替える
        ApplyGuestSessionUiRestrictions();
        InitializeGuestSessionInventory();
        ShowSessionHud(isHost: false);

        // ホストと同様に建築アイテムスライダーを入力待ちで準備する。
        // InitializeGuestSessionInventory() で BOInventory をホスト惑星専用枠へ切り替えた後に
        // 準備すること（切替前だと自分側の枠を読んでしまう）。空枠でも操作時に空スライダーを開ける。
        m_ItemSliderCtrl?.PrepareSlider();

        InGame_InitializeSettingDropdowns().Forget();
        SetInGameSettingActionEnabled(true);
        StartScene.IsAnimation = false;
        m_IsGuestLandingActive = false;
        RefreshMockBHudPresentation();
        if (!onOverviewMode)
            EnableHomeGameplayCameraControl();
        Debug.Log("[GuestLanding] ゲスト着地完了");
    }

    /// <summary>ゲスト着地演出の前に同期の完了を待つ上限秒数。</summary>
    const float GUEST_JOIN_WAIT_TIMEOUT_SECONDS = 120f;

    /// <summary>ローディング演出の後始末（フラッシュアウト）を待つ上限秒数。</summary>
    const float GUEST_JOIN_OVERLAY_WAIT_TIMEOUT_SECONDS = 10f;

    /// <summary>
    /// ゲストの同期（地形＋建築物）が終わるのを待つ。
    /// 参加を打ち切った（＝着地してはいけない）場合だけ false を返す。
    /// </summary>
    async UniTask<bool> WaitForGuestJoinCompletedAsync()
    {
        // ⚠️ 経過時間は realtimeSinceStartup で測ること。
        //    unscaledDeltaTime の積算だと、重いフレームがあるだけで期限を使い切ってしまう。
        float deadline = Time.realtimeSinceStartup + GUEST_JOIN_WAIT_TIMEOUT_SECONDS;
        PlanetNetworkSync planetSync = null;
        bool sawLoadingOverlay = m_IsGuestJoinLoadingActive;

        while (Time.realtimeSinceStartup < deadline)
        {
            // 切断済み（PlanetNetworkSync 側が参加を打ち切った場合を含む）
            if (!MultiplayerSession.IsGuest) return false;

            // 接続直後はまだスポーンしていないことがあるので、見つかるまで探し続ける
            if (planetSync == null) planetSync = PlanetNetworkSync.FindInScene();
            if (planetSync != null && planetSync.HasGuestTerrainFailed) return false;

            if (MultiplayerSession.JoinPhase == GuestJoinPhase.Completed) return true;

            // ⚠️ ローディング演出が先に諦めて覆いを解いた場合は、こちらも進むこと。
            //    待ち続けると、タイトルを畳んだ・HUD も無い空白画面のまま止まる。
            sawLoadingOverlay |= m_IsGuestJoinLoadingActive;
            if (sawLoadingOverlay && !m_IsGuestJoinLoadingActive)
            {
                Debug.LogWarning("[GuestLanding] 同期の完了前にローディング演出が終わりました。着地へ進みます。");
                return true;
            }

            await UniTask.Yield(this.GetCancellationTokenOnDestroy());
        }

        // 待てなかった場合でも着地は続ける（配置物が揃っていない可能性は残る）
        Debug.LogWarning("[GuestLanding] ホストとの同期を待てませんでした。そのまま着地します。");
        return true;
    }

    // ---------------- ゲスト参加ローディング（ワープ演出の保持を同期完了まで延ばす） ----------------

    /// <summary>ローディング演出が動作中か。着地演出はこれが下りるのを待つ。</summary>
    bool m_IsGuestJoinLoadingActive;

    /// <summary>ランタイム生成した進捗表示。ワープオーバーレイの子として作る。</summary>
    TMP_Text m_RuntimeGuestJoinLoadingText;

    void OnGuestJoinStarted()
    {
        GuestJoinLoadingAsync().Forget();
    }

    /// <summary>
    /// ゲスト参加中のローディング演出。
    /// 惑星間ワープと同じ「加速→フラッシュ」で画面を覆い、
    /// <b>同期が完了するまで覆ったまま</b>保持して、右下に工程名と進捗を出す。
    /// </summary>
    async UniTaskVoid GuestJoinLoadingAsync()
    {
        if (m_IsGuestJoinLoadingActive) return;
        m_IsGuestJoinLoadingActive = true;

        // タイトルの操作を止める（この間に「はじめる」を押させない）
        StartScene.IsAnimation = true;

        AudioSource warpSeSource = null;

        // 惑星間ワープの演出中に参加した場合は、そのオーバーレイをそのまま使う。
        // 作り直すと相手の演出のマテリアルを破棄してしまう。
        bool createdOverlay = m_RuntimeWarpOverlayCanvasObject == null;

        try
        {
            if (createdOverlay)
            {
                CreateRuntimeWarpOverlay();
                PlayerDroneSignals.SetThruster(true);
                warpSeSource = AudioManager.Instance?.PlaySE(SeType.PlanetWarp, ignoreLimit: true);
                await PlayWarpCoverAsync();
            }

            // 覆われてから進捗表示を出す（加速中の生画面に白文字が乗らないようにする）
            CreateGuestJoinLoadingText();

            // 画面が覆われている間にタイトルUIを畳む（切り替わりが見えない）
            HideTitleUiForGuestJoin();

            // 保持: 同期が終わるまで進捗を出し続ける
            float deadline = Time.realtimeSinceStartup + GUEST_JOIN_WAIT_TIMEOUT_SECONDS;
            while (Time.realtimeSinceStartup < deadline)
            {
                if (!MultiplayerSession.IsGuest) break; // 参加中止・切断
                UpdateGuestJoinLoadingText();
                if (MultiplayerSession.JoinPhase == GuestJoinPhase.Completed) break;

                await UniTask.Yield(this.GetCancellationTokenOnDestroy());
            }

            if (createdOverlay) await PlayWarpUncoverAsync();
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[GuestJoinLoading] ローディング演出が中断されました: {e.Message}");
        }
        finally
        {
            PlayerDroneSignals.SetThruster(false);
            AudioManager.Instance?.FadeOutAndStopSE(warpSeSource, m_WarpDecelDuration);
            DestroyGuestJoinLoadingText();

            // 自分が作ったオーバーレイだけ片付ける（惑星間ワープ中に参加した場合、
            // そちらのオーバーレイを横取りして壊さないため）。
            if (createdOverlay) CleanupWarpOverlayResources();
            m_IsGuestJoinLoadingActive = false;

            // ⚠️ 着地演出が走らないまま終わった場合（参加中止・切断）は、ここで操作を戻す。
            //    立てっぱなしにするとタイトルが操作不能のまま固まる。
            if (!MultiplayerSession.IsGuest) StartScene.IsAnimation = false;
        }
    }

    /// <summary>ワープ演出の加速→フラッシュイン（画面を覆うところまで）。</summary>
    async UniTask PlayWarpCoverAsync()
    {
        if (m_RuntimeWarpOverlayMat == null) return;

        await DOTween.To(
            () => m_RuntimeWarpOverlayMat.GetFloat("_Intensity"),
            x => m_RuntimeWarpOverlayMat.SetFloat("_Intensity", x),
            1f, m_WarpAccelDuration
        ).SetEase(Ease.InQuad).SetLink(m_RuntimeWarpOverlayCanvasObject).ToUniTask();

        await DOTween.To(
            () => m_RuntimeWarpOverlayMat.GetFloat("_Flash"),
            x => m_RuntimeWarpOverlayMat.SetFloat("_Flash", x),
            1f, m_WarpFlashInDuration
        ).SetEase(Ease.InQuad).SetLink(m_RuntimeWarpOverlayCanvasObject).ToUniTask();
    }

    /// <summary>ワープ演出のフラッシュアウト＋ストリーク減衰（覆いを解くところ）。</summary>
    async UniTask PlayWarpUncoverAsync()
    {
        if (m_RuntimeWarpOverlayMat == null) return;

        // 進捗表示は覆いが解ける前に消す
        DestroyGuestJoinLoadingText();

        Tween flashOutTw = DOTween.To(
            () => m_RuntimeWarpOverlayMat.GetFloat("_Flash"),
            x => m_RuntimeWarpOverlayMat.SetFloat("_Flash", x),
            0f, m_WarpDecelDuration * 0.6f
        ).SetEase(Ease.OutQuad).SetLink(m_RuntimeWarpOverlayCanvasObject);

        Tween streakOutTw = DOTween.To(
            () => m_RuntimeWarpOverlayMat.GetFloat("_Intensity"),
            x => m_RuntimeWarpOverlayMat.SetFloat("_Intensity", x),
            0f, m_WarpDecelDuration
        ).SetEase(Ease.OutQuad).SetLink(m_RuntimeWarpOverlayCanvasObject);

        await UniTask.WhenAll(flashOutTw.ToUniTask(), streakOutTw.ToUniTask());
    }

    /// <summary>覆われている間にタイトルUIを畳む。</summary>
    void HideTitleUiForGuestJoin()
    {
        if (StartScene.TitleLogo != null) StartScene.TitleLogo.alpha = 0f;

        if (StartScene.FriendDialogue != null)
            StartScene.FriendDialogue.gameObject.SetActive(false);

        if (StartScene.StartSceneParentCanvasGroup != null)
        {
            StartScene.StartSceneParentCanvasGroup.alpha = 0f;
            StartScene.StartSceneParentCanvasGroup.gameObject.SetActive(false);
        }

        DisableTitleUiRendering();
    }

    /// <summary>進捗表示（右下）をワープオーバーレイの子として作る。</summary>
    void CreateGuestJoinLoadingText()
    {
        DestroyGuestJoinLoadingText();
        if (m_RuntimeWarpOverlayCanvasObject == null) return;

        GameObject textObject = new GameObject(
            "GuestJoinLoadingText", typeof(RectTransform), typeof(CanvasRenderer));
        textObject.transform.SetParent(m_RuntimeWarpOverlayCanvasObject.transform, false);

        m_RuntimeGuestJoinLoadingText = textObject.AddComponent<TextMeshProUGUI>();
        m_RuntimeGuestJoinLoadingText.fontSize = 34f;
        m_RuntimeGuestJoinLoadingText.alignment = TextAlignmentOptions.BottomRight;

        // ⚠️ 白にしてはいけない。保持中の画面はフラッシュでほぼ白一色になるため、
        //    白文字だと何も読めない。暗色＋薄い縁取りでどちらの背景でも読ませる。
        m_RuntimeGuestJoinLoadingText.color = new Color(0.06f, 0.09f, 0.16f, 1f);
        m_RuntimeGuestJoinLoadingText.outlineColor = new Color32(255, 255, 255, 160);
        m_RuntimeGuestJoinLoadingText.outlineWidth = 0.15f;
        m_RuntimeGuestJoinLoadingText.raycastTarget = false;
        m_RuntimeGuestJoinLoadingText.richText = true;

        // 言語ごとのフォントはプロジェクトの既定機構から取る（豆腐を防ぐ）
        TMP_FontAsset languageFont = ResolveGuestJoinLoadingFont();
        if (languageFont != null) m_RuntimeGuestJoinLoadingText.font = languageFont;

        if (textObject.TryGetComponent<RectTransform>(out var rectTransform))
        {
            // 右下（1920x1080 基準の余白）
            rectTransform.anchorMin = new Vector2(1f, 0f);
            rectTransform.anchorMax = new Vector2(1f, 0f);
            rectTransform.pivot = new Vector2(1f, 0f);
            rectTransform.anchoredPosition = new Vector2(-72f, 56f);
            rectTransform.sizeDelta = new Vector2(760f, 120f);
            rectTransform.localScale = Vector3.one;
        }

        UpdateGuestJoinLoadingText();
    }

    /// <summary>
    /// 進捗表示に使うフォントを解決する。
    /// ⚠️ TMP 既定フォント（Liberation Sans）のままだと JP/CN/RU/KO が豆腐になる。
    ///    プロジェクト共通の言語別フォント設定を最優先で使う。
    /// </summary>
    TMP_FontAsset ResolveGuestJoinLoadingFont()
    {
        TMP_FontAsset font = m_FontSettings?.GetFont(m_CurrentLanguage);
        if (font != null) return font;

        if (m_SessionDisconnectText != null && m_SessionDisconnectText.font != null)
            return m_SessionDisconnectText.font;

        return m_SessionMemberListText != null ? m_SessionMemberListText.font : null;
    }

    void DestroyGuestJoinLoadingText()
    {
        if (m_RuntimeGuestJoinLoadingText == null) return;

        Destroy(m_RuntimeGuestJoinLoadingText.gameObject);
        m_RuntimeGuestJoinLoadingText = null;
    }

    /// <summary>「Now Loading 42%」＋工程名を書き換える。</summary>
    void UpdateGuestJoinLoadingText()
    {
        if (m_RuntimeGuestJoinLoadingText == null) return;

        int percent = Mathf.Clamp(Mathf.RoundToInt(MultiplayerSession.JoinProgress * 100f), 0, 100);
        string headingFormat = ResolveTableText(
            m_CasinoTextTable?.MpLoadingHeadingFormat, "Now Loading {0}%");
        string heading;
        try
        {
            heading = string.Format(headingFormat, percent);
        }
        catch (FormatException)
        {
            // 翻訳側の書式が壊れていても表示は続ける
            heading = $"Now Loading {percent}%";
        }

        m_RuntimeGuestJoinLoadingText.text = $"{ResolveGuestJoinPhaseText()}\n{heading}";
    }

    /// <summary>いまの工程名（表示言語）。</summary>
    string ResolveGuestJoinPhaseText()
    {
        switch (MultiplayerSession.JoinPhase)
        {
            case GuestJoinPhase.ReceiveHostInfo:
                return ResolveTableText(m_CasinoTextTable?.MpLoadingReceiveHostInfoText, "ホスト情報の受信");
            case GuestJoinPhase.GenerateTerrain:
                return ResolveTableText(m_CasinoTextTable?.MpLoadingGenerateTerrainText, "地形の生成");
            case GuestJoinPhase.ApplyTerrain:
                return ResolveTableText(m_CasinoTextTable?.MpLoadingApplyTerrainText, "地形の適用");
            case GuestJoinPhase.ReceiveObjects:
            case GuestJoinPhase.Completed:
                return ResolveTableText(m_CasinoTextTable?.MpLoadingReceiveObjectsText, "建築物の受信");
            default:
                return ResolveTableText(m_CasinoTextTable?.MpLoadingPrepareText, "参加の準備");
        }
    }

    void ApplyGuestSessionUiRestrictions()
    {
        // 常設HUD（チップ・カメラ切替・移動ボタン・通知・インベントリ等）はゲストにも表示する。
        // 既存配置物のコンテキストメニューもゲストへ開放する（移動＝全部可、回収＝自分が置いた物のみ、
        // 破壊＝不可）。項目ごとの活殺は ApplyContextMenuButtonPermissions() が表示のたびに決める。
        m_IsContextMenuEnabled = true;
    }

    void InitializeGuestSessionInventory()
    {
        if (!MultiplayerSession.IsGuest || SaveManager.Instance == null) return;

        m_GuestActiveHostSteamId = ResolveHostSteamId();
        m_GuestHostFrame = SaveManager.Instance.LoadGuestHostFrame(m_GuestActiveHostSteamId);
        m_GuestOwnInventoryBackup = BOInventory;
        BOInventory = m_GuestHostFrame;
        RefreshInventory();
    }

    void FinalizeGuestSessionInventory()
    {
        // ⚠️ 保存より必ず先に呼ぶこと。回収の応答待ちで押さえたままのスロットを保存すると、
        //    ホストの惑星に実体が残っているのに手元にもアイテムが残る（複製）。
        ReleaseAllPendingCollectReservations();

        if (m_GuestHostFrame != null && SaveManager.Instance != null)
            SaveManager.Instance.SaveGuestHostFrame(m_GuestActiveHostSteamId, m_GuestHostFrame);

        if (m_GuestOwnInventoryBackup != null)
        {
            BOInventory = m_GuestOwnInventoryBackup;
            m_GuestOwnInventoryBackup = null;
        }

        m_GuestHostFrame = null;
    }

    ulong ResolveHostSteamId()
    {
        SteamLobbyService lobbyService = SteamLobbyService.Instance;
        if (lobbyService != null && lobbyService.CurrentLobbyId != CSteamID.Nil)
        {
            string hostAddress = SteamMatchmaking.GetLobbyData(
                lobbyService.CurrentLobbyId,
                SteamLobbyService.LOBBY_DATA_HOST_ADDRESS);
            if (ulong.TryParse(hostAddress, out ulong hostSteamId) && hostSteamId != 0)
                return hostSteamId;
        }

        return MultiplayerSession.LobbyId;
    }

    public void FinalizeGuestSessionInventoryPublic() => FinalizeGuestSessionInventory();

    // ---------------- セッションHUD ----------------

    bool m_IsSessionHudDialogOpen;
    int m_MultiplayerDialogTransitionVersion;

    public bool IsMultiplayerDialogOpen => m_IsSessionHudDialogOpen;

#if DEVELOPMENT_BUILD && MP_HUD_VALIDATION
    public MultiplayerMemberRow[] GetMultiplayerValidationRows() => m_SessionMemberRows;
#endif

    void ShowSessionHud(bool isHost)
    {
        EnsureAllPlanetsActiveForMultiplayer();

        // 右上の常設HUDは廃止し、セッション中だけ左タブを出す。
        // 配線前のシーンでは既存HUDを残し、操作不能なセッションを作らない。
        if (m_MultiplayerHudGroup != null)
        {
            m_MultiplayerHudGroup.gameObject.SetActive(true);
            SetMultiplayerTabVisible(CanUseMultiplayerHudTab());
            CloseMultiplayerHudDialogImmediately();
        }
        else if (m_SessionHudCanvasGroup != null)
        {
            m_SessionHudCanvasGroup.gameObject.SetActive(true);
            m_SessionHudCanvasGroup.alpha = 1f;
            m_SessionHudCanvasGroup.interactable = true;
            m_SessionHudCanvasGroup.blocksRaycasts = true;
        }

        if (m_SessionInviteButton != null)
            m_SessionInviteButton.gameObject.SetActive(
                SteamLobbyService.Instance != null &&
                SteamLobbyService.Instance.CurrentLobbyId != CSteamID.Nil);

        RefreshSessionMemberList();
    }

    void HideSessionHud()
    {
        CloseMultiplayerHudDialogImmediately();
        if (m_MultiplayerHudGroup != null)
        {
            SetMultiplayerTabVisible(false);
            m_MultiplayerHudGroup.gameObject.SetActive(false);
        }

        if (m_SessionHudCanvasGroup != null)
        {
            m_SessionHudCanvasGroup.alpha = 0f;
            m_SessionHudCanvasGroup.interactable = false;
            m_SessionHudCanvasGroup.blocksRaycasts = false;
            m_SessionHudCanvasGroup.gameObject.SetActive(false);
        }
    }

    public void OpenMultiplayerHudDialogFromRadial() => OpenMultiplayerHudDialog();

    public void OpenMultiplayerHudDialog()
    {
        CancelSideHudHover();
        if (!CanUseMultiplayerHudTab() || m_MultiplayerDialogGroup == null ||
            m_MultiplayerDialogPanel == null) return;
        if (m_IsSessionHudDialogOpen) return;

        DismissStartupStory();
        ForceHideBuildDialogue();
        ForceHideMiningDialogue();
        ForceHideShopDialogue();

        m_MultiplayerDialogTransitionVersion++;
        m_IsSessionHudDialogOpen = true;
        m_ServiceOpenedFrame = Time.frameCount;
        m_ServiceWaitForNeutral = IsGamepadActive;
        // 後から生成されたHUDに参加者一覧の追従・退出ボタンを覆われないよう、同じCanvas内で手前へ出す。
        m_MultiplayerDialogGroup.transform.SetAsLastSibling();
        m_MultiplayerDialogGroup.gameObject.SetActive(true);
        m_MultiplayerDialogGroup.alpha = 1f;
        m_MultiplayerDialogGroup.interactable = true;
        m_MultiplayerDialogGroup.blocksRaycasts = true;
        if (m_SessionHudCanvasGroup != null)
        {
            m_SessionHudCanvasGroup.gameObject.SetActive(true);
            m_SessionHudCanvasGroup.alpha = 1f;
            m_SessionHudCanvasGroup.interactable = true;
            m_SessionHudCanvasGroup.blocksRaycasts = true;
        }

        m_MultiplayerDialogPanel.DOKill();
        m_MultiplayerDialogPanel.anchoredPosition = MultiplayerPanelPosition(false);
        m_MultiplayerDialogPanel.DOAnchorPos(MultiplayerPanelPosition(true), m_ShopGroup.ShopDialogueOpenDelay)
            .SetEase(Ease.OutQuad).SetLink(m_MultiplayerDialogPanel.gameObject);
        RefreshSessionMemberList();
        InvalidateNavigationTargetCache();
        OnGameplayMenuUiOpened(m_MultiplayerDialogPanel);
    }

    public void CloseMultiplayerHudDialog()
    {
        CloseMultiplayerHudDialog(true);
    }

    void CloseMultiplayerHudDialog(bool animated)
    {
        if (!m_IsSessionHudDialogOpen &&
            (m_MultiplayerDialogGroup == null || !m_MultiplayerDialogGroup.gameObject.activeSelf)) return;

        int transitionVersion = ++m_MultiplayerDialogTransitionVersion;
        m_IsSessionHudDialogOpen = false;
        ClearNavigationHover();
        if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
        if (m_MultiplayerDialogPanel != null)
        {
            m_MultiplayerDialogPanel.DOKill();
            if (animated && m_MultiplayerDialogPanel.gameObject.activeInHierarchy)
            {
                m_MultiplayerDialogPanel.DOAnchorPos(MultiplayerPanelPosition(false), m_ShopGroup.ShopDialogueOpenDelay)
                    .SetEase(Ease.OutQuad).SetLink(m_MultiplayerDialogPanel.gameObject)
                    .OnComplete(() => DeactivateMultiplayerDialog(transitionVersion));
            }
            else
            {
                m_MultiplayerDialogPanel.anchoredPosition = MultiplayerPanelPosition(false);
                DeactivateMultiplayerDialog(transitionVersion);
            }
        }
        else
        {
            DeactivateMultiplayerDialog(transitionVersion);
        }

        m_GameplayMenuClosedFrame = Time.frameCount;
        InvalidateNavigationTargetCache();
        RefreshGameplayMenuUiInputLock();
    }

    void CloseMultiplayerHudDialogImmediately() => CloseMultiplayerHudDialog(false);

    void HandleMultiplayerHudPointerDismiss()
    {
        if (!m_IsSessionHudDialogOpen || Time.frameCount == m_ServiceOpenedFrame)
            return;

        if (WasPointerPressedOutsideDialogue(m_MultiplayerDialogPanel))
            CloseMultiplayerHudDialog(true);
    }

    void DeactivateMultiplayerDialog(int transitionVersion)
    {
        if (transitionVersion != m_MultiplayerDialogTransitionVersion || m_IsSessionHudDialogOpen)
            return;

        if (m_MultiplayerDialogGroup != null)
        {
            m_MultiplayerDialogGroup.alpha = 0f;
            m_MultiplayerDialogGroup.interactable = false;
            m_MultiplayerDialogGroup.blocksRaycasts = false;
            m_MultiplayerDialogGroup.gameObject.SetActive(false);
        }
        if (m_SessionHudCanvasGroup != null)
        {
            m_SessionHudCanvasGroup.alpha = 0f;
            m_SessionHudCanvasGroup.interactable = false;
            m_SessionHudCanvasGroup.blocksRaycasts = false;
            m_SessionHudCanvasGroup.gameObject.SetActive(false);
        }
    }

    Vector2 MultiplayerPanelPosition(bool opened)
    {
        float width = m_MultiplayerDialogPanel != null ? m_MultiplayerDialogPanel.rect.width : 580f;
        return opened ? new Vector2(76f, 0f) : new Vector2(-width - 4f, 0f);
    }

    // ---------------- ローカルマルチプレイテスト（PC一台） ----------------

    /// <summary>
    /// ローカルテスト用の自動セッション開始。
    /// エディタ=ホスト（StartHost＋通常着地）、ビルド(-localnet)=ゲスト（127.0.0.1へStartClient）。
    /// 自分のセーブロード完了とタイトル演出終了を待ってから開始し、1プロセス1回のみ実行する。
    /// </summary>
    async UniTaskVoid AutoStartLocalTestSessionAsync()
    {
        if (!LocalNetConfig.IsLocalMode) return;
        if (m_OnCasinoScene) return;                       // カジノシーンでは開始しない
        if (!LocalNetConfig.TryConsumeAutoStart()) return; // 再ロード時の再接続ループ防止

        // 自分のセーブロード完了とタイトル演出終了を待つ（ConsumePendingLobbyAsyncと同じ待機条件）
        await UniTask.WaitUntil(() =>
            SaveManager.Instance != null &&
            SaveManager.Instance.IsLoadCompleted &&
            SaveManager.Instance.GetPlanetCtrl() != null &&
            !StartScene.IsAnimation,
            cancellationToken: this.GetCancellationTokenOnDestroy());

        if (LocalNetConfig.IsLocalHost)
            StartLocalTestHost();
        else
            StartLocalTestGuest();
    }

    void StartLocalTestHost()
    {
        MultiplayerSession.BeginHost(LocalNetConfig.LocalHostSteamId);
        NetworkManager.singleton.StartHost();

        // タイトル/フレンドダイアログを閉じて通常の着地フローで惑星へ降りる。
        // ⚠️ GameStartButton() ではなく BeginLandingImmediately() を呼ぶこと。
        //    前者はセーブスロット選択画面を開くので、ローカルMPの自動テストが
        //    人の入力待ちで止まる（スロットは起動時に読んだものをそのまま使う）。
        if (StartScene.FriendDialogue != null)
        {
            StartScene.FriendDialogue.alpha = 0f;
            StartScene.FriendDialogue.gameObject.SetActive(false);
        }
        BeginLandingImmediately();
        ShowSessionHud(isHost: true);
        Debug.Log("[LocalNetTest] ローカルホスト開始（KCPホスト＋着地）");
    }

    void StartLocalTestGuest()
    {
        // LobbyIdにホスト合成IDを渡す → ResolveHostSteamId がホスト専用枠を正しく引ける
        MultiplayerSession.BeginGuest(LocalNetConfig.LocalHostSteamId);

        // ゲスト化直後に自分の惑星のローカル配置物を消す（OnLobbyEnterと同じ順序保証）
        SaveManager.Instance?.GetPlanetCtrl()?.ClearLocalPlacedObjects();

        // 家の屋内にいるなら屋外へ引き戻す（OnLobbyEnter と同じ理由・同じ位置）。
        // この経路は着地直後に自動発火するので実際には屋内に居られないが、
        // 「BeginGuest の直後に必ず引き戻す」という規則をゲスト化の全経路でそろえておく。
        ForceExitVisitHouse();
        HouseInteriorCtrl.Current?.ForceExitOutdoor();

        // ローカルテストはロビーが無いためシードを先に受け取れない。
        // 接続後に SyncVar で受け取る従来経路になるが、ローディング表示は同じものを出す。
        MultiplayerSession.BeginGuestJoinProgress();

        NetworkManager.singleton.networkAddress = "127.0.0.1";
        NetworkManager.singleton.StartClient();
        Debug.Log("[LocalNetTest] ローカルゲスト接続開始 → 127.0.0.1（着地はOnClientConnectで実行）");
    }

    void RefreshSessionMemberList()
    {
        // SteamIDを唯一の結合キーとして、同期済みアバターをロビー一覧へ対応付ける。
        var avatarBySteamId = new Dictionary<ulong, NetworkPlayerAvatar>();
        foreach (NetworkPlayerAvatar avatar in FindObjectsByType<NetworkPlayerAvatar>(FindObjectsSortMode.None))
        {
            if (avatar.IsRosterActive && avatar.SteamId != 0)
                avatarBySteamId[avatar.SteamId] = avatar;
        }

        List<(string name, ulong steamId)> members;
        if (LocalNetConfig.IsLocalMode)
        {
            // ローカル: ロビーが無いため、シーン上のアバターから合成名でメンバーリストを組む
            members = new List<(string, ulong)>();
            foreach (var kv in avatarBySteamId)
                members.Add((LocalNetConfig.GetLocalDisplayName(kv.Key), kv.Key));
        }
        else if (SteamLobbyService.Instance != null)
        {
            members = SteamLobbyService.Instance.GetMemberEntries();
        }
        else
        {
            members = new List<(string, ulong)>();
        }

        bool anyOnOtherPlanet = false;
        var localPlanet = NetworkPlayerAvatar.LocalAvatar != null
            ? ResolveAvatarPlanet(NetworkPlayerAvatar.LocalAvatar) : SpaceCasino.RabbitHomeworld.GamePlanetId.Home;
        ulong localSteamId = NetworkPlayerAvatar.LocalAvatar != null
            ? NetworkPlayerAvatar.LocalAvatar.SteamId : 0;
        ulong hostSteamId = ResolveHostSteamId();
        TMP_FontAsset font = m_FontSettings != null ? m_FontSettings.GetFont(m_CurrentLanguage) : null;

        var sb = new StringBuilder();
        for (int i = 0; i < members.Count; i++)
        {
            ulong steamId = members[i].steamId;
            avatarBySteamId.TryGetValue(steamId, out NetworkPlayerAvatar avatar);
            bool colorReady = avatar != null && MultiplayerPlayerPalette.IsAssigned(avatar.ColorIndex);
            Color color = colorReady ? avatar.PlayerColor : MultiplayerPlayerPalette.NeutralColor;
            string tags = BuildSessionMemberTags(steamId, localSteamId, hostSteamId);
            string location = colorReady
                ? GetLocationText(avatar.Location)
                : ResolveSessionText(m_MultiplayerConnectingText, "接続中");
            string displayName = string.IsNullOrWhiteSpace(members[i].name)
                ? ResolveSessionDisplayName(steamId)
                : members[i].name;

            if (m_SessionMemberRows != null && i < m_SessionMemberRows.Length &&
                m_SessionMemberRows[i] != null)
            {
                m_SessionMemberRows[i].SetData(steamId, displayName, tags, location, color, font);
            }

            if (i > 0) sb.AppendLine();
            sb.Append("<color=#").Append(ColorUtility.ToHtmlStringRGB(color)).Append(">■</color> ")
                .Append(EscapeTmpRichText(displayName));
            if (!string.IsNullOrEmpty(tags)) sb.Append(' ').Append(tags);
            sb.Append("  ").Append(location);

            if (avatar != null)
            {
                // ⚠️ 追従ボタンは「別の惑星にいる人がいるか」で出す。家の屋内は同じ
                //    ホーム惑星の一部なので、ここでは屋外と同じ扱いにする
                //    （追従＝惑星間ワープなので、家の中へは連れて行けない）。
                if (ResolveAvatarPlanet(avatar) != localPlanet)
                    anyOnOtherPlanet = true;
            }
        }

        if (m_SessionMemberRows != null)
        {
            for (int i = members.Count; i < m_SessionMemberRows.Length; i++)
            {
                if (m_SessionMemberRows[i] != null)
                    m_SessionMemberRows[i].Root?.SetActive(false);
            }
        }
        if (m_SessionMemberListText != null) m_SessionMemberListText.text = sb.ToString();
        if (m_SessionMemberScroll != null && m_SessionMemberScroll.content != null)
            LayoutRebuilder.ForceRebuildLayoutImmediate(m_SessionMemberScroll.content);

        // 別惑星のメンバーが居るときだけ追従ボタンを表示する
        if (m_SessionFollowButton != null)
            m_SessionFollowButton.gameObject.SetActive(anyOnOtherPlanet);
    }

    /// <summary>
    /// メンバーリストに出す滞在場所。
    /// </summary>
    string GetLocationText(PlayerLocation location)
    {
        switch (location)
        {
            case PlayerLocation.SnagonHomeworld:
                return SnagonPlanetText;
            case PlayerLocation.RabbitHomeworld:
                return RabbitText("rabbit");
            case PlayerLocation.CasinoPlanet:
                return ResolveSessionText(m_MultiplayerCasinoPlanetText, "カジノ惑星");
            case PlayerLocation.HouseInterior:
            case PlayerLocation.VisitHouseInterior:
                return ResolveSessionText(m_MultiplayerHouseInteriorText, "屋内");
            default:
                return ResolveSessionText(m_MultiplayerHomePlanetText, "ホーム惑星");
        }
    }

    string BuildSessionMemberTags(ulong steamId, ulong localSteamId, ulong hostSteamId)
    {
        var tags = new StringBuilder();
        if (steamId != 0 && steamId == localSteamId)
            tags.Append('[').Append(ResolveSessionText(m_MultiplayerYouTagText, "自分")).Append(']');
        if (steamId != 0 && steamId == hostSteamId)
        {
            if (tags.Length > 0) tags.Append(' ');
            tags.Append('[').Append(ResolveSessionText(m_MultiplayerHostTagText, "ホスト")).Append(']');
        }
        return tags.ToString();
    }

    string ResolveSessionDisplayName(ulong steamId)
    {
        if (LocalNetConfig.IsLocalMode) return LocalNetConfig.GetLocalDisplayName(steamId);
        return steamId == 0 ? "Player" : $"Player {steamId}";
    }

    static string EscapeTmpRichText(string value)
    {
        return string.IsNullOrEmpty(value)
            ? string.Empty
            : value.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
    }

    string ResolveSessionText(TextDataSO data, string fallback)
    {
        if (data == null) return fallback;
        string text = data.GetText(m_CurrentLanguage);
        return string.IsNullOrEmpty(text) ? fallback : text;
    }

    /// <summary>セッションHUDの「招待」ボタン（ホスト/ゲストとも現在ロビーへ招待する）</summary>
    public void OnClickSessionInvite()
    {
        SteamLobbyService.Instance?.OpenInviteDialog();
    }

    /// <summary>セッションHUDの「メンバーの惑星へ飛ぶ」ボタン。既存のワープ移動で反対側の惑星へ移動する</summary>
    public void OnClickSessionFollow()
    {
        CloseMultiplayerHudDialog(false);
        var local = NetworkPlayerAvatar.LocalAvatar;
        foreach (var avatar in FindObjectsByType<NetworkPlayerAvatar>(FindObjectsSortMode.None))
        {
            if (avatar == local || !avatar.IsRosterActive) continue;
            var target = ResolveAvatarPlanet(avatar);
            if (target != m_CurrentPlanetId) { OnClickMovementDialogueButton(target).Forget(); return; }
        }
    }

    static SpaceCasino.RabbitHomeworld.GamePlanetId ResolveAvatarPlanet(NetworkPlayerAvatar avatar)
    {
        if (avatar.Location == PlayerLocation.VisitHouseInterior)
            return SpaceCasino.VisitHouses.VisitHouseCatalog.Load()?.Find(avatar.VisitHouseKey)?.Planet ?? SpaceCasino.RabbitHomeworld.GamePlanetId.Home;
        return avatar.Location == PlayerLocation.SnagonHomeworld ? SpaceCasino.RabbitHomeworld.GamePlanetId.SnagonHomeworld :
            avatar.Location == PlayerLocation.RabbitHomeworld ? SpaceCasino.RabbitHomeworld.GamePlanetId.RabbitHomeworld :
            avatar.Location == PlayerLocation.CasinoPlanet ? SpaceCasino.RabbitHomeworld.GamePlanetId.Casino : SpaceCasino.RabbitHomeworld.GamePlanetId.Home;
    }

    /// <summary>セッションHUDの「退出」ボタン</summary>
    public void OnClickSessionLeave()
    {
        // ⚠️ 役割の判定は EndSession より前に行うこと。EndSession が MultiplayerSession.End() を
        //    呼ぶため、後から見ると必ず None になる。
        if (MultiplayerSession.IsGuest)
        {
            // ゲストは自分の惑星状態へ戻すためタイトル（シーン再ロード）へ
            LeaveSessionAsGuestAndReturnToTitle().Forget();
            return;
        }

        // ⚠️ 家のミニゲームを先に畳むこと。ホスト自身の終了は MultiplayerSession.End() を
        //    直接呼ぶ経路で、OnSessionEnded が発火しない。畳まないと、そこだけを購読している
        //    ミニゲーム側に終了が届かず、全画面 UI とカメラ操作の凍結が残る。
        // ⚠️ こちらは「そのまま惑星に居続ける」経路なので、カメラとカーソルは戻させる（既定の true）。
        //    タイトルへ戻る経路（ConfirmHostSessionCloseAndReturnToTitleAsync）では畳まないこと。
        //    あちらは ReturnToTitleCoreAsync の CloseActive(false) が受け持っており、
        //    先に閉じてしまうとその呼び出しが空振りして上昇演出の最中にカーソルが戻る。
        SpaceCasino.House.HouseMiniGameHost.CloseActive();

        // ホストはそのままソロ継続。惑星の軽量化ルールをソロ用へ戻す
        EndHostSessionAndRestoreSolo();
    }

    // ---------------- タイトルへ戻るときのセッション終了 ----------------

    /// <summary>
    /// ホストのセッションを終了し、惑星の軽量化ルールをソロ用へ戻す。
    /// StopHost により参加中のゲストは全員切断される。
    /// </summary>
    void EndHostSessionAndRestoreSolo()
    {
        ClearPreparedFriendSaveSlot();
        SetGameMenuInviteStatus(GameMenuInviteStatus.None);
        SteamLobbyService.Instance?.EndSession();
        HideSessionHud();
        RestorePlanetSuspendAfterSession();
    }

    /// <summary>応答待ちの建築要求が片付くのを待つ上限秒数（ゲストの自発的な退出だけで使う）。</summary>
    const float GUEST_LEAVE_PENDING_REQUEST_WAIT_SECONDS = 3f;

    /// <summary>ゲストの退出処理が走っている最中か。応答待ちの間の二度押しを防ぐ。</summary>
    bool m_IsLeavingSessionAsGuest;

    /// <summary>
    /// ゲストがセッションから退出してタイトルへ戻る。
    /// ホストの地形と配置物が展開されたままでは自分の世界に戻せないため、シーンを再ロードする。
    /// </summary>
    async UniTaskVoid LeaveSessionAsGuestAndReturnToTitle()
    {
        // ⚠️ 応答を待つ間に退出ボタンをもう一度押せてしまう。二重に走らせると EndSession が
        //    2回呼ばれ、2回目は MultiplayerSession.End() 済みで役割判定が None になるため、
        //    専用枠とチップの書き戻しを丸ごと飛ばしたままタイトルへ進む。
        if (m_IsLeavingSessionAsGuest) return;
        m_IsLeavingSessionAsGuest = true;

        try
        {
            // ⚠️ 退出処理の先頭で屋外へ戻すこと。OnMultiplayerSessionEnded と同じ理由で、
            //    屋内フラグを立てたままシーン再ロードへ進むと、ホストの部屋を映したまま暗転する。
            ForceExitVisitHouse();
            HouseInteriorCtrl.Current?.ForceExitOutdoor();

            // ⚠️ 切断より前に、応答待ちの建築要求を決着させること。EndSession は StopClient まで
            //    進むため、先に切ってしまうとホストの答えは二度と届かない。そうなると
            //    ホストが実行済みの要求まで「結果不明」で畳むことになり、設置は手持ちが1個消え、
            //    回収は取り戻せなくなる。まだ繋がっているうちに待てば取りこぼしが無くなる。
            //    上限を超えたら諦めて進む（PlanetNetworkSync 側が警告を残す）。
            await PlanetNetworkSync.WaitForPendingGuestRequestsAsync(
                GUEST_LEAVE_PENDING_REQUEST_WAIT_SECONDS);

            // 待っている間にシーンごと畳まれている場合がある（ホスト側の切断など）
            if (this == null) return;

            SteamLobbyService.Instance?.EndSession();
            HideSessionHud();
            ReturnToTitleFromSession();
        }
        finally
        {
            m_IsLeavingSessionAsGuest = false;
        }
    }

    /// <summary>
    /// ホストがタイトルへ戻る前の確認窓を出す。
    /// 確認窓が未配線のシーンでは確認なしでそのまま終了する（進行不能にはしない）。
    /// </summary>
    void RequestHostSessionCloseConfirm()
    {
        if (ShowSessionCloseConfirm()) return;

        Debug.LogWarning(
            "[UIcanvasCtrl] セッション終了確認窓が未配線のため、確認なしでセッションを終了します。");
        ConfirmHostSessionCloseAndReturnToTitle();
    }

    /// <summary>
    /// ホストが確認窓で「終了する」を選んだあとの本処理。
    /// </summary>
    void ConfirmHostSessionCloseAndReturnToTitle()
    {
        ConfirmHostSessionCloseAndReturnToTitleAsync().Forget();
    }

    public bool IsClosingHostSession { get; private set; }

    async UniTaskVoid ConfirmHostSessionCloseAndReturnToTitleAsync()
    {
        // ⚠️ 多重押下・惑星間移動との排他はここで取ること。保存の待ちのあいだメニューは
        //    操作可能に戻っているため、取らずに進むと「カジノへ移動」と同時進行になり、
        //    セッションだけ閉じてホストはカジノ惑星へ飛ぶ、という状態になりうる。
        if (m_IsMovingToPlanet) return;
        m_IsMovingToPlanet = true;
        BeginCinematicInputBlock();

        bool handedOver = false;
        IsClosingHostSession = true;
        try
        {
            CloseRabbitModal();
            await UniTask.WaitUntil(() => !SpaceCasino.RabbitHomeworld.RabbitHomeworldController.AnyRecruiting,
                cancellationToken: this.GetCancellationTokenOnDestroy());
            // ⚠️ セーブへ書き戻すより前に、精算されないまま控えているベットを返すこと。
            RouletteCtrl.RefundAllPendingNetworkBets();

            // ⚠️ 進行の確定は「何も壊す前」に済ませること。ここで保存に失敗すると復帰を中断するが、
            //    先にセッションを閉じてしまうと「ゲストだけ全員切断されて自分は惑星に残る」という
            //    誰も望まない状態になる。
            if (!await TrySaveBeforeTransitionAsync()) return;

            // ⚠️ 家のミニゲームは、セッションを閉じる<b>前</b>にここで畳むこと。
            //    EndHostSessionAndRestoreSolo は StopHost を同期的に呼び、
            //    OnStopHost はこのあとの ReturnToTitleCoreAsync より先に走る。
            //    ここで畳まないと、あちらに置いた「最後の砦」が正規経路で毎回発火し、
            //    「経路側で畳まれていません」という誤った警告がフィードバックのログに載る。
            // ⚠️ 復元はさせない（false）。カメラとカーソルは上昇演出側が管理する。
            SpaceCasino.House.HouseMiniGameHost.CloseActive(false);

            // ⚠️ 上昇演出より先にセッションを閉じること。演出の数秒のあいだ、
            //    ゲストをホスト惑星に取り残さないため。
            EndHostSessionAndRestoreSolo();

            // 以降の解除は ReturnToTitleCoreAsync 側の finally が受け持つ
            handedOver = true;
            await ReturnToTitleCoreAsync(alreadySaved: true, alreadyBlockedInput: true);
        }
        finally
        {
            IsClosingHostSession = false;
            // 中断した場合だけここで戻す（引き継いだ後に戻すと二重解除になる）
            if (!handedOver)
            {
                EndCinematicInputBlock();
                m_IsMovingToPlanet = false;
                RefreshMockBHudPresentation();
            }
        }
    }

    /// <summary>セッション終了確認窓の文言を現在の表示言語で入れ直す。</summary>
    void UpdateSessionCloseConfirmTexts()
    {
        if (m_GameMenu == null) return;

        if (m_GameMenu.SessionCloseMessageText != null)
            m_GameMenu.SessionCloseMessageText.text = ResolveTableText(
                m_CasinoTextTable?.MpHostSessionCloseConfirmText,
                "セッションを終了してタイトルに戻ります。\n参加中のプレイヤーは全員切断されます。");

        if (m_GameMenu.SessionCloseConfirmLabel != null)
            m_GameMenu.SessionCloseConfirmLabel.text = ResolveTableText(
                m_CasinoTextTable?.MpHostSessionCloseOkText, "終了する");

        if (m_GameMenu.SessionCloseCancelLabel != null)
            m_GameMenu.SessionCloseCancelLabel.text = ResolveTableText(
                m_CasinoTextTable?.MpHostSessionCloseCancelText, "中止");
    }

    // ---------------- 切断処理 ----------------

    void OnMultiplayerSessionEnded(MultiplayerDisconnectReason reason, bool wasGuest)
    {
        ClearPreparedFriendSaveSlot();
        SetGameMenuInviteStatus(GameMenuInviteStatus.None);

        if (!wasGuest)
        {
            // ⚠️ ホストは引き戻さない。屋内は元から自分のものなので、セッションが終わっても
            //    部屋の中身は変わらない。ここで引き戻すと、ゲストが抜けただけで
            //    ホストが勝手に家から出されることになる。
            HideSessionHud();
            RestorePlanetSuspendAfterSession();
            return;
        }

        // ⚠️ ゲストは切断ダイアログより先に屋外へ戻すこと。屋内にはホストの家具が
        //    同期されており、そのまま留まるとホストの部屋を見続けることになる。
        //    屋内フラグを立てたまま先へ進めると、カメラのズーム範囲が屋内サイズのまま
        //    固定される（ForceExitOutdoor のコメントを参照）。
        ForceExitVisitHouse();
        HouseInteriorCtrl.Current?.ForceExitOutdoor();

        ShowDisconnectDialog(ResolveDisconnectReasonText(reason));
    }

    /// <summary>
    /// 切断理由コードを表示言語の文言へ変換する。
    /// テキストが未設定のときだけ日本語へフォールバックする（未配線でも原因は伝える）。
    /// </summary>
    string ResolveDisconnectReasonText(MultiplayerDisconnectReason reason)
    {
        switch (reason)
        {
            case MultiplayerDisconnectReason.HostPlanetInfoTimeout:
                return ResolveTableText(m_CasinoTextTable?.MpDisconnectHostPlanetInfoText,
                    "ホストの惑星情報を受信できませんでした");
            case MultiplayerDisconnectReason.JoinPrepareTimeout:
                return ResolveTableText(m_CasinoTextTable?.MpDisconnectJoinPrepareText,
                    "参加の準備が終わりませんでした");
            case MultiplayerDisconnectReason.TerrainRegenerateFailed:
                return ResolveTableText(m_CasinoTextTable?.MpDisconnectTerrainFailedText,
                    "ホストの惑星の地形を再現できませんでした");
            default:
                return ResolveTableText(m_CasinoTextTable?.MpDisconnectHostText,
                    "ホストとの接続が切断されました");
        }
    }

    /// <summary>テキストデータから現在の言語の文言を取る。取れなければ fallback を返す。</summary>
    string ResolveTableText(TextDataSO textData, string fallback)
    {
        if (textData == null) return fallback;

        string text = textData.GetText(m_CurrentLanguage);
        return string.IsNullOrEmpty(text) ? fallback : text;
    }

    void ShowDisconnectDialog(string reason)
    {
        HideSessionHud();

        if (m_SessionDisconnectDialogue == null)
        {
            // ダイアログ未配線でも進行不能にはしない
            ReturnToTitleFromSession();
            return;
        }

        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;

        if (m_SessionDisconnectText != null)
            m_SessionDisconnectText.text = reason;

        m_SessionDisconnectDialogue.gameObject.SetActive(true);
        m_SessionDisconnectDialogue.alpha = 1f;
        m_SessionDisconnectDialogue.interactable = true;
        m_SessionDisconnectDialogue.blocksRaycasts = true;
    }

    /// <summary>切断ダイアログの「OK」ボタン</summary>
    public void OnClickDisconnectDialogOk()
    {
        ReturnToTitleFromSession();
    }

    /// <summary>
    /// HomeSceneを再ロードしてタイトルへ戻る。
    /// ゲスト滞在中の惑星にはホストの配置物が展開されているため、
    /// シーン再ロード → SetInit → LoadAsync で自分のセーブから復元し直す。
    /// </summary>
    void ReturnToTitleFromSession()
    {
        if (StartSceneManager.Instance != null)
        {
            StartSceneManager.Instance.LandingOnMyPlanet = false;
            StartSceneManager.Instance.ReturnedFromCasino = false;
        }

        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;

        ReleaseMultiplayerSessionHooks();
        KillSceneScopedUiTweens();
        SceneManager.LoadScene(HOME_SCENE_NAME);
    }

    // ---------------- 惑星アクティブ状態管理（マルチプレイ中は両惑星常時アクティブ） ----------------

    /// <summary>
    /// セッション開始/参加時に呼ぶ。カジノ惑星が起動時軽量化で止まっていても、
    /// メンバーの滞在先になり得るため両惑星を完全稼働へ戻す。
    /// ⚠️ 遠景モードで止まっている惑星はルートがアクティブなので、activeSelf では止まっていると判定できない。
    ///    IsPlanetFullyActive で見ないと、相手アバターが「挙動の止まった惑星」の上に立つことになる。
    /// </summary>
    void EnsureAllPlanetsActiveForMultiplayer()
    {
        PlanetCtrl homePlanet = SaveManager.Instance != null ? SaveManager.Instance.GetPlanetCtrl() : null;
        if (homePlanet != null && !IsPlanetFullyActive(homePlanet))
            ResumePlanet(homePlanet, isCasino: false);

        if (m_CasinoPlanetCtrl != null && !IsPlanetFullyActive(m_CasinoPlanetCtrl))
            ResumePlanet(m_CasinoPlanetCtrl, isCasino: true);
        ResumePlanetDestination(SpaceCasino.RabbitHomeworld.GamePlanetId.RabbitHomeworld);
        ResumePlanetDestination(SpaceCasino.RabbitHomeworld.GamePlanetId.SnagonHomeworld);

        // ⚠️ ここでカジノ惑星の経路グラフ（RequestCasinoPlanetPathGraph）を作ってはいけない。
        //    ここはホスト開始（タイトル周回中）・ゲスト着地（フェードイン後）の画面が見えている瞬間で、
        //    数秒級の同期構築がそのままフリーズになる。グラフはホストが最初にカジノ惑星へワープした
        //    「画面が覆われた瞬間」に作られ、待っている装飾モブのスポナーはその時点で湧き始める。
        //    それまでにゲストがカジノ惑星へ行くと装飾モブが居ないが、それは許容する。
    }

    /// <summary>
    /// セッション終了時に呼ぶ。ソロプレイの軽量化ルールへ戻す
    /// （自分が滞在していない側の惑星を Suspend する）。
    /// </summary>
    void RestorePlanetSuspendAfterSession()
    {
        if (!m_SuspendDepartedPlanet) return;

        PlanetCtrl homePlanet = SaveManager.Instance != null ? SaveManager.Instance.GetPlanetCtrl() : null;
        foreach (SpaceCasino.RabbitHomeworld.GamePlanetId id in new[] { SpaceCasino.RabbitHomeworld.GamePlanetId.Home,
            SpaceCasino.RabbitHomeworld.GamePlanetId.Casino, SpaceCasino.RabbitHomeworld.GamePlanetId.RabbitHomeworld,
            SpaceCasino.RabbitHomeworld.GamePlanetId.SnagonHomeworld })
            if (id != m_CurrentPlanetId) SuspendPlanetDestination(id);
    }

    // ---------------- ソロプレイ中の招待受諾（途中参加） ----------------

    void OnInGameJoinRequested(ulong lobbyId)
    {
        // カジノゲームのプレイ中は参加させない（卓の状態を破棄できないため）
        if (m_IsCasinoPlaying || MultiplayerSession.IsActive || m_JoinConfirmDialogue == null ||
            m_IsGameMenuHostStarting) return;

#if SPACECASINO_DEBUG
        m_StoryDirector?.CancelEndingPreview();
#endif
        if (IsCinematicInputBlocked || IsCasinoPlazaModeActive)
        {
            ShowDeferredInGameJoinConfirmationAsync(lobbyId).Forget();
            return;
        }

        if (m_PendingJoinLobbyId != lobbyId)
            m_InGameJoinRequestGeneration++;
        m_PendingJoinLobbyId = lobbyId;

        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;

        m_JoinConfirmDialogue.gameObject.SetActive(true);
        m_JoinConfirmDialogue.alpha = 1f;
        m_JoinConfirmDialogue.interactable = true;
        m_JoinConfirmDialogue.blocksRaycasts = true;
    }

    async UniTask ShowDeferredInGameJoinConfirmationAsync(ulong lobbyId)
    {
        bool canceled = await UniTask.WaitWhile(
            () => SteamBootstrap.PendingConnectLobbyId == lobbyId &&
                !MultiplayerSession.IsActive && (IsCinematicInputBlocked || IsCasinoPlazaModeActive),
            cancellationToken: this.GetCancellationTokenOnDestroy()).SuppressCancellationThrow();
        if (canceled || SteamBootstrap.PendingConnectLobbyId != lobbyId || MultiplayerSession.IsActive)
            return;
        if (IsInGameJoinConfirmationOpen && m_PendingJoinLobbyId == lobbyId)
            return;

        if (IsTitleScreenActive)
            OnTitleJoinRequested(lobbyId);
        else
            OnInGameJoinRequested(lobbyId);
    }

    /// <summary>参加確認ダイアログの「参加する」ボタン</summary>
    public void OnClickJoinConfirmOk()
    {
        if (m_IsJoiningFromInGame) return;
        JoinFromInGameAsync().Forget();
    }

    /// <summary>参加確認ダイアログの「やめる」ボタン</summary>
    public void OnClickJoinConfirmCancel()
    {
        HideJoinConfirmDialog();
        m_PendingJoinLobbyId = 0;
        m_InGameJoinRequestGeneration++;
        SteamLobbyService.Instance?.CancelPendingJoin();
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
    }

    void HideJoinConfirmDialog()
    {
        if (m_JoinConfirmDialogue == null) return;
        m_JoinConfirmDialogue.alpha = 0f;
        m_JoinConfirmDialogue.interactable = false;
        m_JoinConfirmDialogue.blocksRaycasts = false;
        m_JoinConfirmDialogue.gameObject.SetActive(false);
    }

    /// <summary>
    /// ソロ→セッション参加。自分のセーブを確定してからHomeSceneを再ロードし、
    /// 参加予約ID（+connect_lobby と同じ経路）で自動参加させる。
    /// </summary>
    async UniTaskVoid JoinFromInGameAsync()
    {
        if (m_IsJoiningFromInGame) return;
        ulong lobbyId = m_PendingJoinLobbyId;
        if (lobbyId == 0) return;
        int requestGeneration = m_InGameJoinRequestGeneration;

        m_IsJoiningFromInGame = true;
        try
        {
            // 読めないスロットへゲストの持ち帰り分を書き戻せないため、この経路では
            // 通常の画面遷移と違って書き込み抑止中も参加させない。
            if (SaveManager.Instance != null && SaveManager.Instance.IsSlotWriteBlocked)
            {
                ShowSaveFailedNotice();
                return;
            }

            // 自分の世界を保存してから離脱する。
            if (!await TrySaveBeforeTransitionAsync()) return;

            // 保存待ちのあいだにキャンセルされた、または別の招待へ置き換わった場合は
            // 捕捉済みの古いロビーを予約し直さない。
            if (requestGeneration != m_InGameJoinRequestGeneration ||
                m_PendingJoinLobbyId != lobbyId ||
                SteamBootstrap.PendingConnectLobbyId != lobbyId)
                return;

            int currentSlot = GetLoadedSaveSlot();
            if (currentSlot <= 0)
            {
                ShowSaveFailedNotice();
                return;
            }

            m_PendingJoinLobbyId = 0;
            HideJoinConfirmDialog();

        // ⚠️ ここで家の屋内から引き戻す必要はない。この経路は直下でシーンを再ロードするので、
        //    屋内フラグを持つ 3 つ（HouseInteriorCtrl / Home_CameraMoveCtrl / UIcanvasCtrl）は
        //    どれも作り直される。引き戻しは「実際にゲスト化する瞬間」＝
        //    SteamLobbyService.OnLobbyEnter の MultiplayerSession.BeginGuest 直後に置いてある。

            // ロビーIDと現在スロットを組で予約し、再ロード後のロード完了時に一度だけ消費する。
            SteamBootstrap.SetPendingLobby(lobbyId, currentSlot);

            if (StartSceneManager.Instance != null)
            {
                StartSceneManager.Instance.PendingSaveSlot = currentSlot;
                StartSceneManager.Instance.PendingAutoLanding = false;
                StartSceneManager.Instance.PendingOpenFriendDialogue = false;
                StartSceneManager.Instance.LandingOnMyPlanet = false;
                StartSceneManager.Instance.ReturnedFromCasino = false;
            }

            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            ReleaseMultiplayerSessionHooks();
            KillSceneScopedUiTweens();
            SceneManager.LoadScene(HOME_SCENE_NAME);
        }
        finally
        {
            m_IsJoiningFromInGame = false;
        }
    }

    // ---------------- セッション通知トースト ----------------

    /// <summary>指定卓の待機ロビーを表示し、席状態の変化に追従する。</summary>
    public void ShowTableLobby(CasinoTableSession session)
    {
        if (m_TableLobbyGroup == null || session == null) return;

        // 前回のロビーが閉じられずに残っている場合の二重購読を防ぐ。
        // 購読解除は HideTableLobby にしか無いため、閉じ忘れた経路があると
        // 入退室のたびに RefreshTableLobby が1本ずつ増え続ける
        if (m_ActiveLobbySession != null)
            m_ActiveLobbySession.OnSeatsChanged -= RefreshTableLobby;

        m_ActiveLobbySession = session;
        session.OnSeatsChanged -= RefreshTableLobby;
        session.OnSeatsChanged += RefreshTableLobby;

        // ボタン配線（重複防止のため一旦除去してから登録）
        if (m_TableLobbyStartButton != null)
        {
            m_TableLobbyStartButton.onClick.RemoveListener(OnTableLobbyStartClicked);
            m_TableLobbyStartButton.onClick.AddListener(OnTableLobbyStartClicked);
        }
        if (m_TableLobbyReadyButton != null)
        {
            m_TableLobbyReadyButton.onClick.RemoveListener(OnTableLobbyReadyClicked);
            m_TableLobbyReadyButton.onClick.AddListener(OnTableLobbyReadyClicked);
        }

        m_TableLobbyGroup.gameObject.SetActive(true);
        m_TableLobbyGroup.alpha = 1f;
        m_TableLobbyGroup.blocksRaycasts = true;
        m_TableLobbyGroup.interactable = true;

        RefreshTableLobby();
    }

    /// <summary>待機ロビーを閉じる。</summary>
    public void HideTableLobby()
    {
        if (m_ActiveLobbySession != null)
            m_ActiveLobbySession.OnSeatsChanged -= RefreshTableLobby;
        m_ActiveLobbySession = null;

        if (m_TableLobbyStartButton != null)
            m_TableLobbyStartButton.onClick.RemoveListener(OnTableLobbyStartClicked);
        if (m_TableLobbyReadyButton != null)
            m_TableLobbyReadyButton.onClick.RemoveListener(OnTableLobbyReadyClicked);

        if (m_TableLobbyGroup != null)
        {
            m_TableLobbyGroup.alpha = 0f;
            m_TableLobbyGroup.blocksRaycasts = false;
            m_TableLobbyGroup.interactable = false;
            m_TableLobbyGroup.gameObject.SetActive(false);
        }
    }

    /// <summary>席一覧・準備状態・ボタン表示/活性を再構築する（OnSeatsChangedで毎回呼ばれる）。</summary>
    void RefreshTableLobby()
    {
        CasinoTableSession session = m_ActiveLobbySession;
        if (session == null || m_TableLobbyGroup == null) return;

        var lang = CurrentLanguage;
        int seatCount = session.SeatCount;

        for (int i = 0; i < m_TableLobbyMemberRows.Length; i++)
        {
            bool within = i < seatCount;
            TableSeatState seat = within ? session.GetSeat(i) : default;
            bool occupied = within && seat.Occupant == TableSeatOccupant.LocalOrRemotePlayer;

            if (m_TableLobbyMemberRows[i] != null)
                m_TableLobbyMemberRows[i].SetActive(occupied);
            if (!occupied) continue;

            if (m_TableLobbyMemberNameTexts != null && i < m_TableLobbyMemberNameTexts.Length &&
                m_TableLobbyMemberNameTexts[i] != null)
                m_TableLobbyMemberNameTexts[i].text = seat.DisplayName;

            if (m_TableLobbyMemberStatusTexts != null && i < m_TableLobbyMemberStatusTexts.Length &&
                m_TableLobbyMemberStatusTexts[i] != null)
            {
                // オーナーは席0固定ではなく「最も若い着席者」。席0が抜けると繰り上がるため、
                // ここを席0固定にすると新オーナーの行が永久に「待機中」表示のままになる
                string status = (i == session.OwnerSeatIndex)
                    ? m_TableLobbyOwnerTagText.GetText(lang)
                    : (seat.Ready ? m_TableLobbyStatusReadyText.GetText(lang)
                                  : m_TableLobbyStatusWaitingText.GetText(lang));
                m_TableLobbyMemberStatusTexts[i].text = status;
            }
        }

        bool isOwner = session.IsLocalSeatOwner;
        // オーナーには開始ボタン（全員準備完了で活性）、非オーナーには準備トグル
        if (m_TableLobbyStartButton != null)
        {
            m_TableLobbyStartButton.gameObject.SetActive(isOwner);
            m_TableLobbyStartButton.interactable = isOwner && session.AllOtherSeatedReady;
        }
        if (m_TableLobbyReadyButton != null)
            m_TableLobbyReadyButton.gameObject.SetActive(!isOwner && session.LocalSeatIndex >= 0);

        if (!isOwner && m_TableLobbyReadyButtonLabel != null && session.LocalSeatIndex >= 0)
        {
            bool myReady = session.GetSeat(session.LocalSeatIndex).Ready;
            m_TableLobbyReadyButtonLabel.text = myReady
                ? m_TableLobbyUnreadyText.GetText(lang)
                : m_TableLobbyReadyText.GetText(lang);
        }
    }

    void OnTableLobbyStartClicked()
    {
        if (m_ActiveLobbySession != null && m_ActiveLobbySession.IsLocalSeatOwner)
            m_ActiveLobbySession.CmdStartRoundNow();
    }

    void OnTableLobbyReadyClicked()
    {
        CasinoTableSession session = m_ActiveLobbySession;
        if (session == null) return;
        int seat = session.LocalSeatIndex;
        if (seat < 0) return;
        bool myReady = session.GetSeat(seat).Ready;
        session.CmdSetSeatReady(!myReady);
    }

    /// <summary>
    /// 着席拒否の通知を表示する（各ゲームの着席失敗時に呼ばれる）。
    /// ⚠️ 理由ごとに文言を出し分けること。全部「この卓は使用中です」で返すと、
    ///    他卓が使用中なのか・満席なのか・ラウンド中なのかが分からず、
    ///    プレイヤーは「待てば入れるのか、諦めるべきなのか」を判断できない。
    /// </summary>
    public void ShowTableSeatClaimFailedNotice(TableSeatClaimResult result) =>
        ShowTableSeatClaimFailedNotice(ResolveSeatClaimFailedText(result));

    internal void ShowTableSeatClaimFailedNotice(string message)
    {
        ShowSessionNotice(message);
        OnCasinoInteractDeclined?.Invoke();
    }

    /// <summary>着席を断られた理由に対応する表示言語の文言を返す。</summary>
    string ResolveSeatClaimFailedText(TableSeatClaimResult result)
    {
        switch (result)
        {
            case TableSeatClaimResult.OtherTableActive:
                return ResolveTableText(m_CasinoTextTable?.MpSeatOtherTableActiveText,
                    "他の卓が使用中です。そちらが終わるまでお待ちください");

            case TableSeatClaimResult.RoundInProgress:
                return ResolveTableText(m_CasinoTextTable?.MpSeatRoundInProgressText,
                    "この卓はラウンド進行中です。次のラウンドからご参加ください");

            case TableSeatClaimResult.BetsClosed:
                return ResolveTableText(m_CasinoTextTable?.MpSeatBetsClosedText,
                    "この卓はベットが締め切られています。次のラウンドからご参加ください");

            case TableSeatClaimResult.TableFull:
                return ResolveTableText(m_CasinoTextTable?.MpSeatTableFullText,
                    "この卓は満席です");

            case TableSeatClaimResult.HostNotSeated:
                return ResolveTableText(m_CasinoTextTable?.MpSeatHostNotSeatedText,
                    "ホストがこの卓に着くまで始められません");

            default:
                // 応答が返らなかった場合など。既存の汎用文言をそのまま使う
                return ResolveTableText(m_TableSeatOccupiedText, "この卓は使用中です");
        }
    }

    /// <summary>ローカライズ済み文言をトースト表示する（3秒でフェードアウト。連続呼び出しは上書き）</summary>
    void ShowSessionNotice(TextDataSO textData, params object[] formatArgs)
    {
        if (textData == null) return;

        string format = textData.GetText(CurrentLanguage);
        ShowSessionNotice(formatArgs != null && formatArgs.Length > 0
            ? string.Format(format, formatArgs)
            : format);
    }

    /// <summary>解決済みの文字列をトースト表示する（文言SOを持たない通知用）</summary>
    void ShowSessionNotice(string message)
    {
        if (string.IsNullOrEmpty(message)) return;

        if (m_SessionNoticeGroup == null || m_SessionNoticeText == null)
        {
            // ⚠️ 黙って捨てない。トーストの参照が未割り当てのシーンでは
            //    「知らせたはずの失敗が誰にも届かない」ことになるため、最低でもログに残す
            Debug.LogError($"[UIcanvasCtrl] 通知トーストの参照が未割り当てのため表示できません: {message}");
            return;
        }

        m_SessionNoticeCts?.Cancel();
        m_SessionNoticeCts?.Dispose();
        m_SessionNoticeCts = CancellationTokenSource.CreateLinkedTokenSource(
            this.GetCancellationTokenOnDestroy());
        ShowSessionNoticeAsync(message, m_SessionNoticeCts.Token).Forget();
    }

    async UniTaskVoid ShowSessionNoticeAsync(string message, CancellationToken token)
    {
        m_SessionNoticeText.text = message;

        // ⚠️ フォントもここで当てること。この通知はコードで文言を差し込む動的テキストなので
        //    MultilingualText の対象にできず、シーンで焼いた日本語フォントのまま残る。
        ApplyLocalizedFont(m_SessionNoticeText);

        m_SessionNoticeGroup.gameObject.SetActive(true);
        DOTween.Kill(m_SessionNoticeGroup);
        m_SessionNoticeGroup.alpha = 1f;

        try
        {
            await UniTask.Delay(TimeSpan.FromSeconds(3.0), cancellationToken: token);
            await m_SessionNoticeGroup.DOFade(0f, 0.4f).ToUniTask(cancellationToken: token);
        }
        catch (OperationCanceledException)
        {
            return; // 上書き表示または破棄
        }

        m_SessionNoticeGroup.gameObject.SetActive(false);
    }

    // ---------------- セーブ確定の共通処理 ----------------

    /// <summary>
    /// 遷移の前にセーブを確定させる。失敗したらプレイヤーへ知らせて false を返す。
    /// ⚠️ シーンを再ロードする経路・ゲスト化する経路は必ずこれを通し、false なら進まないこと。
    ///    失敗を無視して進むと、直後の再ロードや ClearLocalPlacedObjects でその分の進行が消える。
    /// </summary>
    async UniTask<bool> TrySaveBeforeTransitionAsync()
    {
        if (SaveManager.Instance == null) return true;

        // 読めないセーブを掴んで保存を止めている場合は、保存できないことが正常な状態なので遷移は通す。
        // ⚠️ ここで false を返して止めると、カジノ移動も惑星間移動も「タイトルに戻る」も全部塞がり、
        //    プレイヤーはセーブされない世界から出られなくなる（ゲーム内に復旧手段は無い）。
        //    そもそもディスクの内容を読み込めていないので、ここで失われる進行も無い。
        if (SaveManager.Instance.IsSlotWriteBlocked)
        {
            ShowSaveFailedNotice();
            return true;
        }

        bool saved = await SaveManager.Instance.SaveImmediateAsync();
        if (!saved)
        {
            ShowSaveFailedNotice();
            return false;
        }

        // 設定パネルの「適用」が Forget されたまま遷移すると、遷移先シーンの Config 再読込みと
        // 競合して音量設定等が巻き戻ることがあるため待機する
        await SaveManager.Instance.WaitForPendingConfigSaveAsync();
        return true;
    }

    /// <summary>セーブ失敗をプレイヤーへ知らせる。</summary>
    void ShowSaveFailedNotice()
    {
        // 読めないセーブを掴んでいて書き込みを止めている場合は、原因が容量ではないので別の文言にする。
        // ⚠️ ここを共通文言のままにすると、破損や版の食い違いが原因なのに
        //    「空き容量を確認してください」と案内することになり、プレイヤーを見当違いの対処へ誘導する。
        if (SaveManager.Instance != null && SaveManager.Instance.IsSlotWriteBlocked)
        {
            ShowSessionNotice(m_SaveBlockedNoticeText != null
                ? m_SaveBlockedNoticeText.GetText(CurrentLanguage)
                : "セーブデータを読み込めなかったため、上書きを防ぐ目的で保存を停止しています。" +
                  "ゲームを再起動してください。");
            return;
        }

        // ⚠️ 文言SOが未割り当てでも必ず何か出すこと。ここで黙ると
        //    「ボタンを押したのに何も起きない」になり、失敗が誰にも伝わらない
        string message = m_SaveFailedNoticeText != null
            ? m_SaveFailedNoticeText.GetText(CurrentLanguage)
            : "セーブに失敗しました。ストレージの空き容量を確認してください。";
        ShowSessionNotice(message);
    }

    // ---------------- NPC代行通知の購読 ----------------

    void OnTableSeatAbandoned(int seatIndex, string displayName)
    {
        ShowSessionNotice(m_TableSeatAbandonedText, string.IsNullOrEmpty(displayName) ? "Player" : displayName);
    }

}

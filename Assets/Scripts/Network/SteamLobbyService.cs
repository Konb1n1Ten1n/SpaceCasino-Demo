using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Mirror;
using Steamworks;
using UnityEngine;

namespace SpaceCasino.Network
{
    public enum HostSessionFailure
    {
        None,
        SteamUnavailable,
        Busy,
        VersionBlocked,
        Timeout,
        LobbyCreationFailed
    }

    /// <summary>
    /// Steamロビーの作成・招待・参加とMirror接続の橋渡しを行う。
    /// SpaceCasinoNetworkManagerと同じGameObject（NetworkRoot）に配置する。
    /// </summary>
    public class SteamLobbyService : MonoBehaviour
    {
        public static SteamLobbyService Instance { get; private set; }

        // ロビーメタデータキー
        public const string LOBBY_DATA_HOST_ADDRESS = "HostAddress";
        public const string LOBBY_DATA_GAME_KEY = "SpaceCasinoSession";
        public const string LOBBY_DATA_VERSION = "GameVersion";

        /// <summary>
        /// ホストのホーム惑星の地形シード。
        /// ⚠️ Mirror 接続より前にゲストへ渡すためにロビーへ書く。
        ///    接続後（SyncVar）に受け取ると、地形の作り直しが接続中の数秒フリーズになり、
        ///    ホスト側から見ると無反応な時間になってトランスポートのタイムアウトと同居する。
        /// </summary>
        public const string LOBBY_DATA_PLANET_SEED = "PlanetSeed";

        [SerializeField, Min(2), Tooltip("ホストを含む最大人数")]
        int m_MaxLobbyMembers = 8;

        CallResult<LobbyCreated_t> m_LobbyCreatedCallResult;
        Callback<GameLobbyJoinRequested_t> m_GameLobbyJoinRequested;
        Callback<GameRichPresenceJoinRequested_t> m_RichPresenceJoinRequested;
        Callback<LobbyEnter_t> m_LobbyEnter;
        Callback<LobbyChatUpdate_t> m_LobbyChatUpdate;
        CallResult<LobbyEnter_t> m_LobbyEnterCallResult;

        UniTaskCompletionSource<bool> m_HostLobbyTcs;

        bool m_IsHostCreationPending;

        bool m_IsPreparingJoinRequest;

        /// <summary>直前のロビー作成失敗理由。UI が現在の言語の文言へ変換する。</summary>
        public HostSessionFailure LastHostFailure { get; private set; }

        public bool IsHostCreationPending => m_IsHostCreationPending;

        /// <summary>参加準備待ちから LobbyEnter 完了/タイムアウトまでの全区間。</summary>
        public bool IsJoinOperationPending => m_IsPreparingJoinRequest || m_IsJoinRequestInFlight;

        public CSteamID CurrentLobbyId { get; private set; } = CSteamID.Nil;

        /// <summary>ロビーメンバーの入退室があったときに発火する（セッションHUDのメンバーリスト更新用）</summary>
        public event Action OnLobbyMembersChanged;

        /// <summary>参加に失敗したときに理由付きで発火する（タイトルUIの状態表示用）</summary>
        public event Action<string> OnJoinFailed;

        /// <summary>ソロプレイ中に参加要求を受けたときに発火する（UI側が確認ダイアログを出す）</summary>
        public event Action<ulong> OnInGameJoinRequested;

        /// <summary>タイトルでセーブスロットを選んでから参加すべき要求が届いたときに発火する。</summary>
        public event Action<ulong> OnTitleJoinRequested;

        void Awake()
        {
            // 重複GameObjectはNetworkManager側のシングルトン処理で破棄されるため、ここでは上書きしない
            if (Instance != null && Instance != this) return;
            Instance = this;
        }

        void Start()
        {
            if (!SteamBootstrap.Initialized) return;

            m_GameLobbyJoinRequested = Callback<GameLobbyJoinRequested_t>.Create(OnGameLobbyJoinRequested);
            m_RichPresenceJoinRequested = Callback<GameRichPresenceJoinRequested_t>.Create(OnRichPresenceJoinRequested);
            m_LobbyEnter = Callback<LobbyEnter_t>.Create(OnLobbyEnter);
            m_LobbyChatUpdate = Callback<LobbyChatUpdate_t>.Create(OnLobbyChatUpdate);
            m_CallbacksRegistered = true;

            TryConsumePendingLobby();
        }

        /// <summary>Steamのコールバックを登録済みか。参加予約の消化はこれが立ってから行う。</summary>
        bool m_CallbacksRegistered;

        /// <summary>選択済みスロットから Steam の JoinLobby を投げ、結果を待っている最中か。</summary>
        bool m_IsJoinRequestInFlight;

        /// <summary>現在の JoinLobby 呼び出しに対応するロビー。別ロビーの遅い callback を拒否する。</summary>
        ulong m_ExpectedJoinLobbyId;

        /// <summary>現在の JoinLobby 呼び出しで固定したローカルセーブスロット。</summary>
        int m_ExpectedJoinSaveSlot;

        /// <summary>待機中の参加処理を無効化する世代。キャンセルや別招待で増やす。</summary>
        int m_JoinRequestGeneration;

        /// <summary>
        /// 参加予約があれば、現在の UI にスロット選択を依頼する。
        /// UI がまだ無い起動直後は予約を残し、SetInit からの再呼び出しで届ける。
        /// </summary>
        public void TryConsumePendingLobby()
        {
            if (!SteamBootstrap.Initialized) return;
            if (SteamBootstrap.PendingConnectLobbyId == 0) return;
            if (MultiplayerSession.IsActive || m_IsHostCreationPending || IsJoinOperationPending) return;

            if (StartSceneManager.Instance != null && StartSceneManager.Instance.LandingOnMyPlanet)
                OnInGameJoinRequested?.Invoke(SteamBootstrap.PendingConnectLobbyId);
            else
                OnTitleJoinRequested?.Invoke(SteamBootstrap.PendingConnectLobbyId);
        }

        /// <summary>
        /// 選択したスロットのロード完了後、予約ロビーへ一度だけ参加する。
        /// </summary>
        public void JoinPendingLobbyAfterSlotReady(int loadedSlot)
        {
            if (IsJoinOperationPending || MultiplayerSession.IsActive || m_IsHostCreationPending) return;

            int generation = ++m_JoinRequestGeneration;
            m_IsPreparingJoinRequest = true;
            JoinPendingLobbyAfterSlotReadyAsync(loadedSlot, generation).Forget();
        }

        async UniTaskVoid JoinPendingLobbyAfterSlotReadyAsync(int loadedSlot, int generation)
        {
            try
            {
                await UniTask.WaitUntil(() =>
                        m_CallbacksRegistered &&
                        SaveManager.Instance != null &&
                        SaveManager.Instance.IsLoadCompleted &&
                        SaveManager.Instance.GetPlanetCtrl() != null,
                        cancellationToken: this.GetCancellationTokenOnDestroy())
                    .Timeout(TimeSpan.FromSeconds(JOIN_PREPARE_TIMEOUT_SECONDS));

                await SpaceCasino.Notice.GameNoticeService.WaitForFetchAsync()
                    .AttachExternalCancellation(this.GetCancellationTokenOnDestroy());

                if (generation != m_JoinRequestGeneration || MultiplayerSession.IsActive || m_IsHostCreationPending)
                    return;
                if (!SteamBootstrap.TryConsumePendingLobby(loadedSlot, out ulong lobbyId))
                    return;

                m_IsPreparingJoinRequest = false;
                m_IsJoinRequestInFlight = true;
                m_ExpectedJoinLobbyId = lobbyId;
                m_ExpectedJoinSaveSlot = loadedSlot;
                SteamAPICall_t call = SteamMatchmaking.JoinLobby(new CSteamID(lobbyId));
                m_LobbyEnterCallResult = CallResult<LobbyEnter_t>.Create(OnLobbyEnterCallResult);
                m_LobbyEnterCallResult.Set(call);
                WaitForJoinLobbyTimeoutAsync(lobbyId, generation).Forget();
            }
            catch (OperationCanceledException)
            {
                // GameObject の破棄によるキャンセルは正常終了として扱う。
            }
            catch (TimeoutException)
            {
                if (generation == m_JoinRequestGeneration)
                {
                    SteamBootstrap.ClearPendingLobby();
                    m_IsPreparingJoinRequest = false;
                    OnJoinFailed?.Invoke("ロビーへの参加準備がタイムアウトしました");
                }
            }
            finally
            {
                // 古い処理の finally で、新しい世代の準備ラッチを解除してはいけない。
                if (generation == m_JoinRequestGeneration && !m_IsJoinRequestInFlight)
                    m_IsPreparingJoinRequest = false;
            }
        }

        /// <summary>スロット選択の中止・タイトル復帰・競合処理から参加予約を破棄する。</summary>
        public void CancelPendingJoin()
        {
            m_JoinRequestGeneration++;
            SteamBootstrap.ClearPendingLobby();
            m_IsPreparingJoinRequest = false;

            if (m_ExpectedJoinLobbyId != 0 && SteamBootstrap.Initialized)
                SteamMatchmaking.LeaveLobby(new CSteamID(m_ExpectedJoinLobbyId));

            m_LobbyEnterCallResult?.Cancel();
            m_LobbyEnterCallResult = null;
            m_ExpectedJoinLobbyId = 0;
            m_ExpectedJoinSaveSlot = 0;
            m_IsJoinRequestInFlight = false;
        }

        const float JOIN_LOBBY_TIMEOUT_SECONDS = 30f;
        const float JOIN_PREPARE_TIMEOUT_SECONDS = 60f;

        async UniTaskVoid WaitForJoinLobbyTimeoutAsync(ulong lobbyId, int generation)
        {
            try
            {
                await UniTask.Delay(
                    TimeSpan.FromSeconds(JOIN_LOBBY_TIMEOUT_SECONDS),
                    ignoreTimeScale: true,
                    cancellationToken: this.GetCancellationTokenOnDestroy());

                if (!m_IsJoinRequestInFlight || generation != m_JoinRequestGeneration ||
                    m_ExpectedJoinLobbyId != lobbyId)
                    return;

                ClearJoinRequestWaitState();
                SteamMatchmaking.LeaveLobby(new CSteamID(lobbyId));
                OnJoinFailed?.Invoke("ロビーへの参加がタイムアウトしました");
            }
            catch (OperationCanceledException)
            {
                // GameObject の破棄によるキャンセルは正常終了として扱う。
            }
        }

        void OnLobbyEnterCallResult(LobbyEnter_t param, bool ioFailure)
        {
            if (ioFailure)
            {
                if (m_IsJoinRequestInFlight)
                {
                    ClearJoinRequestWaitState();
                    OnJoinFailed?.Invoke("ロビーに参加できませんでした");
                }
                return;
            }

            OnLobbyEnter(param);
        }

        // ---------------- ホスト ----------------

        /// <summary>ロビー作成 callback を待つ上限秒数。</summary>
        const float HOST_LOBBY_CREATE_TIMEOUT_SECONDS = 30f;

        /// <summary>フレンド限定ロビーを作成し、成功したらMirrorホストを開始する。</summary>
        public async UniTask<bool> HostSessionAsync()
        {
            LastHostFailure = HostSessionFailure.None;
            if (!SteamBootstrap.Initialized)
            {
                LastHostFailure = HostSessionFailure.SteamUnavailable;
                return false;
            }
            if (MultiplayerSession.IsActive || m_IsHostCreationPending ||
                IsJoinOperationPending || SteamBootstrap.PendingConnectLobbyId != 0)
            {
                LastHostFailure = HostSessionFailure.Busy;
                return false;
            }

            // 古いバージョンでホストを立てると、最新のゲストが全員弾かれるだけの部屋になる。
            // 呼び出し側（UI）でも同じ判定をして理由を表示しているので、ここは最後の砦。
            if (MultiplayerVersionGate.IsHostBlocked)
            {
                Debug.LogWarning(
                    $"[SteamLobbyService] ゲームバージョンが古いためホストを開始しません" +
                    $"（自分={Application.version}）。");
                LastHostFailure = HostSessionFailure.VersionBlocked;
                return false;
            }

            m_HostLobbyTcs = new UniTaskCompletionSource<bool>();
            m_IsHostCreationPending = true;
            // セキュリティ: フレンド限定ロビー（非フレンドは参加不可）
            SteamAPICall_t call = SteamMatchmaking.CreateLobby(
                ELobbyType.k_ELobbyTypeFriendsOnly, m_MaxLobbyMembers);
            m_LobbyCreatedCallResult = CallResult<LobbyCreated_t>.Create(OnLobbyCreated);
            m_LobbyCreatedCallResult.Set(call);

            try
            {
                return await m_HostLobbyTcs.Task
                    .Timeout(TimeSpan.FromSeconds(HOST_LOBBY_CREATE_TIMEOUT_SECONDS));
            }
            catch (TimeoutException)
            {
                // CallResult を呼び出し単位で破棄する。遅れて届く LobbyEnter も
                // m_ExpectedJoinLobbyId が無いので OnLobbyEnter 側が退出させる。
                m_IsHostCreationPending = false;
                LastHostFailure = HostSessionFailure.Timeout;
                m_LobbyCreatedCallResult?.Cancel();
                m_LobbyCreatedCallResult = null;
                m_HostLobbyTcs?.TrySetResult(false);
                Debug.LogWarning("[SteamLobbyService] ロビー作成がタイムアウトしました。");
                return false;
            }
        }

        void OnLobbyCreated(LobbyCreated_t param, bool ioFailure)
        {
            if (!m_IsHostCreationPending)
            {
                if (!ioFailure && param.m_eResult == EResult.k_EResultOK)
                    SteamMatchmaking.LeaveLobby(new CSteamID(param.m_ulSteamIDLobby));
                return;
            }

            m_IsHostCreationPending = false;
            m_LobbyCreatedCallResult = null;

            if (ioFailure || param.m_eResult != EResult.k_EResultOK)
            {
                LastHostFailure = HostSessionFailure.LobbyCreationFailed;
                Debug.LogWarning(
                    $"[SteamLobbyService] ロビー作成失敗: {param.m_eResult} (IO失敗={ioFailure})");
                m_HostLobbyTcs?.TrySetResult(false);
                return;
            }

            CurrentLobbyId = new CSteamID(param.m_ulSteamIDLobby);

            // ゲストが接続先に使うホストSteamID64と、同一ゲーム識別・バージョンを書き込む
            SteamMatchmaking.SetLobbyData(CurrentLobbyId, LOBBY_DATA_HOST_ADDRESS, SteamUser.GetSteamID().ToString());
            SteamMatchmaking.SetLobbyData(CurrentLobbyId, LOBBY_DATA_GAME_KEY, "1");
            SteamMatchmaking.SetLobbyData(CurrentLobbyId, LOBBY_DATA_VERSION, MultiplayerVersionGate.LobbyVersion);

            // 地形シードは接続前にゲストへ渡す（下の PublishPlanetSeedAsync 参照）
            PublishPlanetSeedAsync(this.GetCancellationTokenOnDestroy()).Forget();

            MultiplayerSession.BeginHost(param.m_ulSteamIDLobby);
            NetworkManager.singleton.StartHost();
            SetJoinableRichPresence(param.m_ulSteamIDLobby);

            m_HostLobbyTcs?.TrySetResult(true);
        }

        /// <summary>
        /// ホストの地形シードをロビーメタデータへ書き込む。
        /// セーブのロードがまだならシードが確定するまで待つ（ロビー作成はタイトルからなので通常は即座）。
        /// </summary>
        async UniTaskVoid PublishPlanetSeedAsync(System.Threading.CancellationToken cancellationToken)
        {
            try
            {
                // ⚠️ 待つ前にロビーIDを退避すること。待機中に再ホスト・別ロビー参加が起きると、
                //    CurrentLobbyId は別のロビーを指しており、そちらへ書き込んでしまう。
                CSteamID targetLobbyId = CurrentLobbyId;
                float deadline = Time.realtimeSinceStartup + PLANET_SEED_PUBLISH_TIMEOUT_SECONDS;
                while (SaveManager.Instance == null || !SaveManager.Instance.IsPlanetSeedReady)
                {
                    if (Time.realtimeSinceStartup >= deadline)
                    {
                        Debug.LogWarning(
                            "[SteamLobbyService] 地形シードが確定しないためロビーへ公開できませんでした。" +
                            "ゲストは接続後にシードを受け取ります（参加時に数秒フリーズします）。");
                        return;
                    }

                    await UniTask.Yield(cancellationToken);
                }

                if (targetLobbyId == CSteamID.Nil || targetLobbyId != CurrentLobbyId) return;

                SteamMatchmaking.SetLobbyData(
                    targetLobbyId, LOBBY_DATA_PLANET_SEED, SaveManager.Instance.PlanetSeed.ToString());
                Debug.Log(
                    $"[SteamLobbyService] 地形シードをロビーへ公開: 0x{SaveManager.Instance.PlanetSeed:X8}");
            }
            catch (OperationCanceledException)
            {
                // GameObject の破棄によるキャンセルは正常終了として扱う。
            }
        }

        /// <summary>ロビーへ地形シードを公開するまでの上限秒数。</summary>
        const float PLANET_SEED_PUBLISH_TIMEOUT_SECONDS = 30f;

        /// <summary>現在のロビーを指定して Steam オーバーレイの招待ダイアログを開く。</summary>
        public void OpenInviteDialog()
        {
            if (CurrentLobbyId == CSteamID.Nil) return;
            SteamFriends.ActivateGameOverlayInviteDialog(CurrentLobbyId);
        }

        // ---------------- ゲスト ----------------

        void OnGameLobbyJoinRequested(GameLobbyJoinRequested_t param)
        {
            HandleJoinRequest(param.m_steamIDLobby.m_SteamID);
        }

        void OnRichPresenceJoinRequested(GameRichPresenceJoinRequested_t param)
        {
            // "+connect_lobby <id>" 形式からロビーIDを取り出して招待受諾と同じ経路へ流す
            string connect = param.m_rgchConnect;
            if (string.IsNullOrEmpty(connect)) return;

            string[] parts = connect.Split(' ');
            if (parts.Length >= 2 && ulong.TryParse(parts[parts.Length - 1], out ulong lobbyId))
                HandleJoinRequest(lobbyId);
        }

        /// <summary>招待受諾・フレンドリストJoinの共通入口</summary>
        void HandleJoinRequest(ulong lobbyId)
        {
            if (!SteamBootstrap.Initialized || MultiplayerSession.IsActive || IsJoinOperationPending)
                return;
            if (m_IsHostCreationPending)
            {
                OnJoinFailed?.Invoke("ロビーを作成中のため、参加要求を受け付けられませんでした");
                return;
            }

            // 同じ招待が複数 callback で届いても、選択済みスロットは維持する。
            // 別ロビーなら新しい要求へ置き換え、古い待機処理は世代で失効させる。
            if (SteamBootstrap.PendingConnectLobbyId != lobbyId)
                m_JoinRequestGeneration++;

            // Friend ダイアログで先に選んだ汎用スロットは最初の招待へ結び付ける。
            // 既に別ロビーへ結び付いている場合はここで破棄し、次の UI で選び直させる。
            StartSceneManager manager = StartSceneManager.Instance;
            if (manager != null && !manager.LandingOnMyPlanet)
                manager.TryClaimPreparedFriendSaveSlot(lobbyId, out _);

            SteamBootstrap.SetPendingLobby(lobbyId);

            if (manager != null && manager.LandingOnMyPlanet)
                OnInGameJoinRequested?.Invoke(lobbyId);
            else
                OnTitleJoinRequested?.Invoke(lobbyId);
        }

        void OnLobbyEnter(LobbyEnter_t param)
        {
            // ホスト自身の LobbyEnter（作成直後に必ず届く）は、採用したロビーだけ受け入れる。
            // タイムアウトした古い CreateLobby の入室が再試行成功後に遅れて届く場合がある。
            if (MultiplayerSession.IsHost)
            {
                if (CurrentLobbyId.m_SteamID != param.m_ulSteamIDLobby)
                    SteamMatchmaking.LeaveLobby(new CSteamID(param.m_ulSteamIDLobby));
                return;
            }

            CSteamID lobbyId = new CSteamID(param.m_ulSteamIDLobby);

            // Callback<T> と CallResult<T> の両方から同じ成功が配送されることがある。
            // すでに採用済みの現在ロビーなら何もせず、別ロビーだけ退出する。
            if (MultiplayerSession.IsGuest)
            {
                if (CurrentLobbyId != lobbyId)
                    SteamMatchmaking.LeaveLobby(lobbyId);
                else
                    Debug.LogWarning("[SteamLobbyService] 現在ロビーの重複した入室通知を無視します。");
                return;
            }

            // タイムアウトしたロビー作成や、キャンセル済み・置換済みの JoinLobby から
            // 遅れて callback が届いても勝手にホスト化/ゲスト化させない。
            if (!m_IsJoinRequestInFlight || m_ExpectedJoinLobbyId != param.m_ulSteamIDLobby)
            {
                SteamMatchmaking.LeaveLobby(lobbyId);
                Debug.LogWarning(
                    $"[SteamLobbyService] 対応する参加要求がないロビー入室を破棄しました: {param.m_ulSteamIDLobby}");
                return;
            }

            if (param.m_EChatRoomEnterResponse != (uint)EChatRoomEnterResponse.k_EChatRoomEnterResponseSuccess)
            {
                ClearJoinRequestWaitState();
                OnJoinFailed?.Invoke("ロビーに参加できませんでした");
                return;
            }

            SaveManager saveManager = SaveManager.Instance;
            if (saveManager == null || !saveManager.IsLoadCompleted ||
                saveManager.IsTitleShowcaseSession || saveManager.IsCurrentSlotDeleted ||
                saveManager.GetCurrentSlot() != m_ExpectedJoinSaveSlot)
            {
                SteamMatchmaking.LeaveLobby(lobbyId);
                ClearJoinRequestWaitState();
                OnJoinFailed?.Invoke("選択したセーブスロットの読み込み状態が変わったため参加を中止しました");
                return;
            }

            ClearJoinRequestWaitState();

            // セキュリティ/整合性: 同一ゲームのロビーのみ許可（Spacewar 480同居対策を含む）
            if (SteamMatchmaking.GetLobbyData(lobbyId, LOBBY_DATA_GAME_KEY) != "1")
            {
                SteamMatchmaking.LeaveLobby(lobbyId);
                OnJoinFailed?.Invoke("参加先が SpaceCasino のセッションではありません");
                return;
            }

            // バージョン判定。どちらが古いのかまで見て文言を出し分ける
            // （ホストのバージョンはロビーへ入らないと読めないため、ここで判定して即退出する）。
            string versionRefusal = MultiplayerVersionGate.EvaluateJoin(
                SteamMatchmaking.GetLobbyData(lobbyId, LOBBY_DATA_VERSION));
            if (versionRefusal != null)
            {
                SteamMatchmaking.LeaveLobby(lobbyId);
                OnJoinFailed?.Invoke(versionRefusal);
                return;
            }

            string hostAddress = SteamMatchmaking.GetLobbyData(lobbyId, LOBBY_DATA_HOST_ADDRESS);
            if (string.IsNullOrEmpty(hostAddress))
            {
                SteamMatchmaking.LeaveLobby(lobbyId);
                OnJoinFailed?.Invoke("ホスト情報を取得できませんでした");
                return;
            }

            CurrentLobbyId = lobbyId;
            MultiplayerSession.BeginGuest(param.m_ulSteamIDLobby);

            // ゲスト化した瞬間に、自分の惑星のローカル配置物を全消去する。
            // 以降はホストのスナップショットのみを正とするため、StartClient より前に同期的に消す
            // （空になった惑星にホストのスナップショットが乗るため、ホストの配置物を誤って消すレースが起きない）。
            SaveManager.Instance?.GetPlanetCtrl()?.ClearLocalPlacedObjects();

            // 同じくゲスト化した瞬間に、家の屋内にいるなら屋外へ引き戻す。
            //
            // ⚠️ 屋内フラグを立てたままセッションを始めないこと。屋内はワールド上の約2万m先に
            //    常設した別の惑星で、アバターの座標はカメラリグをそのまま送る
            //    （NetworkPlayerAvatar.LateUpdate）ため、相手の画面では惑星の外へ飛んで見える。
            //    自分のカメラのズーム範囲も屋内用（惑星半径＋5〜13m）のまま固定される。
            //
            // ⚠️ 判定を「参加要求を受け取った瞬間」に置かないこと。HandleJoinRequest の
            //    CanJoinNow はタイトルかどうかを見るが、そこから JoinLobby を経てこの
            //    コールバックが届くまでの時間はこちらでは制御できず、そのあいだに
            //    プレイヤーは着地して家に入れる。実際にゲスト化するここで見るのが唯一確実。
            //
            // ⚠️ ホスト側（OnLobbyCreated の BeginHost）には要らない。ホスト開始は
            //    FriendHostStartCoreAsync / StartLocalTestHost のいずれも着地より前に走るため、
            //    その時点で家の屋内には居られない。
            HouseInteriorCtrl.Current?.ForceExitOutdoor();

            SetJoinableRichPresence(param.m_ulSteamIDLobby);

            // ロビーに載っているホストの地形シード。0 なら旧ホストなどで未公開。
            uint lobbyPlanetSeed = 0u;
            string seedText = SteamMatchmaking.GetLobbyData(lobbyId, LOBBY_DATA_PLANET_SEED);
            if (!string.IsNullOrEmpty(seedText)) uint.TryParse(seedText, out lobbyPlanetSeed);

            NetworkManager.singleton.networkAddress = hostAddress;
            MultiplayerSession.BeginGuestJoinProgress();
            JoinAsGuestAsync(lobbyPlanetSeed, this.GetCancellationTokenOnDestroy()).Forget();
        }

        void ClearJoinRequestWaitState()
        {
            m_LobbyEnterCallResult?.Cancel();
            m_LobbyEnterCallResult = null;
            m_IsJoinRequestInFlight = false;
            m_ExpectedJoinLobbyId = 0;
            m_ExpectedJoinSaveSlot = 0;
        }

        /// <summary>
        /// ゲストとして接続する。ロビーから地形シードを受け取れていれば、
        /// <b>接続する前に</b> ホストの地形を作っておく。
        /// ⚠️ 接続後に作ると、生成のあいだクライアントがパケットを処理できず、
        ///    ホストからは無反応に見えてトランスポートのタイムアウトに掛かりうる。
        /// </summary>
        async UniTaskVoid JoinAsGuestAsync(
            uint lobbyPlanetSeed, System.Threading.CancellationToken cancellationToken)
        {
            try
            {
                if (lobbyPlanetSeed != 0u)
                {
                    // ⚠️ 自分側の準備待ちを先に済ませてから ReceiveHostInfo を報告すること。
                    //    進捗は巻き戻さない仕様なので、先に ReceiveHostInfo を出すと
                    //    準備待ち（最大45秒）のあいだ「ホスト情報の受信 25%」で固まって見える。
                    if (!await WaitForSelfReadyAsync(cancellationToken))
                    {
                        AbortGuestJoinBeforeConnect(MultiplayerDisconnectReason.JoinPrepareTimeout);
                        return;
                    }

                    MultiplayerSession.ReportGuestJoinProgress(GuestJoinPhase.ReceiveHostInfo, 1f);

                    if (!await PrepareHostTerrainBeforeConnectAsync(lobbyPlanetSeed, cancellationToken))
                    {
                        AbortGuestJoinBeforeConnect(MultiplayerDisconnectReason.TerrainRegenerateFailed);
                        return;
                    }
                }
                else
                {
                    // 旧ホスト／シード未公開。従来どおり接続後に SyncVar で受け取る。
                    Debug.LogWarning(
                        "[SteamLobbyService] ロビーに地形シードがないため、接続後に受け取ります" +
                        "（参加時に数秒フリーズします）。");
                }

                if (!MultiplayerSession.IsGuest) return; // 待っている間に中止された

                NetworkManager.singleton.StartClient();
            }
            catch (OperationCanceledException)
            {
                // ⚠️ 「正常終了」で済ませてはいけない。参加時に自分の配置物を消してあるので、
                //    ゲストのまま放置するとセーブ抑止が外れた瞬間に空の惑星が保存されうる。
                if (MultiplayerSession.IsGuest)
                {
                    SaveManager.Instance?.RestoreLocalPlacedObjectsFromSave();
                    MultiplayerSession.End();
                }
            }
            catch (Exception exception)
            {
                Debug.LogError($"[SteamLobbyService] ゲスト参加処理で例外が発生しました: {exception}");
                AbortGuestJoinBeforeConnect(MultiplayerDisconnectReason.TerrainRegenerateFailed);
            }
        }

        /// <summary>
        /// 自分側の参加準備（セーブのロード・惑星の解決）が終わるのを待つ。
        /// タイトル表示中＝ブート処理中にも招待を受諾できるため、ここで待つ必要がある。
        /// </summary>
        async UniTask<bool> WaitForSelfReadyAsync(System.Threading.CancellationToken cancellationToken)
        {
            float startTime = Time.realtimeSinceStartup;
            float deadline = startTime + GUEST_SELF_READY_TIMEOUT_SECONDS;

            while (SaveManager.Instance == null ||
                   !SaveManager.Instance.IsLoadCompleted ||
                   SaveManager.Instance.GetPlanetCtrl() == null)
            {
                if (Time.realtimeSinceStartup >= deadline)
                {
                    Debug.LogError("[SteamLobbyService] 自分側の参加準備が終わりませんでした。");
                    return false;
                }

                // 実際の作業量は測れないので、待ち時間の経過を目安として出す。
                MultiplayerSession.ReportGuestJoinProgress(
                    GuestJoinPhase.Prepare,
                    Mathf.Clamp01((Time.realtimeSinceStartup - startTime) / GUEST_SELF_READY_TIMEOUT_SECONDS));
                await UniTask.Yield(cancellationToken);
            }

            MultiplayerSession.ReportGuestJoinProgress(GuestJoinPhase.Prepare, 1f);
            return true;
        }

        /// <summary>
        /// 接続前にホストの地形を再現する。自分側の準備は済んでいる前提。
        /// </summary>
        async UniTask<bool> PrepareHostTerrainBeforeConnectAsync(
            uint hostSeed, System.Threading.CancellationToken cancellationToken)
        {
            PlanetCtrl planet = SaveManager.Instance != null ? SaveManager.Instance.GetPlanetCtrl() : null;
            if (planet == null)
            {
                Debug.LogError("[SteamLobbyService] 惑星が見つかりません。");
                return false;
            }
            if (!planet.TryGetComponent(
                    out SpaceCasino.PlanetEnvironment.HomePlanet.HomePlanetTerrainApplier applier))
            {
                Debug.LogError("[SteamLobbyService] 地形適用コンポーネントが見つかりません。");
                return false;
            }

            return await applier.RegenerateWithHostSeedAsync(hostSeed, cancellationToken);
        }

        /// <summary>接続前の段階で参加を中止する（Mirror はまだ started していない）。</summary>
        void AbortGuestJoinBeforeConnect(MultiplayerDisconnectReason reason)
        {
            Debug.LogError($"[SteamLobbyService] 接続前にゲスト参加を中止します: {reason}");

            LeaveLobby();

            // 参加時に消した自分の配置物を戻してからセッションを終わらせる
            // （空の惑星のままゲスト判定が外れると、自動保存で建築物が消える）。
            SaveManager.Instance?.RestoreLocalPlacedObjectsFromSave();
            MultiplayerSession.NotifyDisconnected(reason);
        }

        /// <summary>ゲストが「自分側の準備」を待つ上限秒数。</summary>
        const float GUEST_SELF_READY_TIMEOUT_SECONDS = 45f;

        void OnLobbyChatUpdate(LobbyChatUpdate_t param)
        {
            OnLobbyMembersChanged?.Invoke();
        }

        // ---------------- 共通 ----------------

        /// <summary>指定SteamIDが現在のロビーのメンバーかどうか（サーバー側の接続検証用）。</summary>
        public bool IsLobbyMember(ulong steamId)
        {
            if (CurrentLobbyId == CSteamID.Nil) return false;

            int count = SteamMatchmaking.GetNumLobbyMembers(CurrentLobbyId);
            for (int i = 0; i < count; i++)
            {
                if (SteamMatchmaking.GetLobbyMemberByIndex(CurrentLobbyId, i).m_SteamID == steamId)
                    return true;
            }
            return false;
        }

        /// <summary>現在のロビーメンバーの表示名一覧を返す（セッションHUD用）。</summary>
        public List<string> GetMemberNames()
        {
            var names = new List<string>();
            if (CurrentLobbyId == CSteamID.Nil) return names;

            int count = SteamMatchmaking.GetNumLobbyMembers(CurrentLobbyId);
            for (int i = 0; i < count; i++)
            {
                CSteamID member = SteamMatchmaking.GetLobbyMemberByIndex(CurrentLobbyId, i);
                SteamFriends.RequestUserInformation(member, true);
                names.Add(SteamFriends.GetFriendPersonaName(member));
            }
            return names;
        }

        /// <summary>現在のロビーメンバーの (表示名, SteamID64) 一覧を返す（セッションHUD用）。</summary>
        public List<(string name, ulong steamId)> GetMemberEntries()
        {
            var entries = new List<(string, ulong)>();
            if (CurrentLobbyId == CSteamID.Nil) return entries;

            int count = SteamMatchmaking.GetNumLobbyMembers(CurrentLobbyId);
            for (int i = 0; i < count; i++)
            {
                CSteamID member = SteamMatchmaking.GetLobbyMemberByIndex(CurrentLobbyId, i);
                SteamFriends.RequestUserInformation(member, true);
                entries.Add((SteamFriends.GetFriendPersonaName(member), member.m_SteamID));
            }
            return entries;
        }

        /// <summary>セッションを終了する（ホスト: 全員切断 / ゲスト: 退出）。</summary>
        public void EndSession()
        {
            CancelPendingJoin();

            // ⚠️ チップの書き戻しより前に、精算されないまま控えているベットを返すこと。
            //    ルーレットは「全員のベット確定→卓オーナーの開始」まで時間無制限で待つため、
            //    そこで終了されるとスピンが走らず、控えたチップが宙に浮いたまま保存される。
            RouletteCtrl.RefundAllPendingNetworkBets();

            if (MultiplayerSession.IsHost)
            {
                NetworkManager.singleton.StopHost();
            }
            else if (MultiplayerSession.IsGuest)
            {
                // 退出前にホスト惑星専用枠を保存し、持ち帰り枠とチップを自分のセーブへ書き戻す
                CameraManager.Instance?.UICanvasCtrl?.FinalizeGuestSessionInventoryPublic();
                SaveManager.Instance?.SaveGuestChipsImmediate();
                NetworkManager.singleton.StopClient();
            }

            LeaveLobby();
            MultiplayerSession.End();
        }

        public void LeaveLobby()
        {
            if (CurrentLobbyId != CSteamID.Nil)
            {
                SteamMatchmaking.LeaveLobby(CurrentLobbyId);
                CurrentLobbyId = CSteamID.Nil;
            }
            ClearJoinableRichPresence();
        }

        /// <summary>フレンドリストに「ゲームに参加」を出すためのRich Presence設定</summary>
        void SetJoinableRichPresence(ulong lobbyId)
        {
            if (!SteamBootstrap.Initialized) return;
            SteamFriends.SetRichPresence("connect", $"+connect_lobby {lobbyId}");
        }

        void ClearJoinableRichPresence()
        {
            if (!SteamBootstrap.Initialized) return;
            SteamFriends.SetRichPresence("connect", string.Empty);
        }

        void OnApplicationQuit()
        {
            m_LobbyCreatedCallResult?.Cancel();
            LeaveLobby();
        }
    }
}

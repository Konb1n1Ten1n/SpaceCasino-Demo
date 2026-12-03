using System;
using Steamworks;
using UnityEngine;

namespace SpaceCasino.Network
{
    /// <summary>
    /// Steamworks APIの初期化・コールバックポンプ・終了処理を担う常駐シングルトン。
    /// HomeSceneに専用GameObjectとして配置する（GameManager基底によりDontDestroyOnLoad）。
    /// </summary>
    public class SteamBootstrap : GameManager<SteamBootstrap>
    {
        // 開発時のローカル2台テストは LocalNetConfig.IsLocalMode（-localnet）でSteam初期化ごとスキップする。
        // Spacewar(480)に戻す場合はこの定数と steam_appid.txt の両方を合わせて変更すること。
        // AppIDの切り替えは「Tools/SpaceCasino/Build Mode」メニューで行うと steam_appid.txt も同時に更新される。
        //
        // 3つのSteamアプリを1つのコードベースから作り分ける。判定順はこの通りでなければならない：
        //   PLAYTEST_BUILD … プレイテスト版（制限つき・招待制。今後も継続運用する）
        //   DEMO_BUILD     … 体験版（制限つき・一般公開）
        //   （どちらも無し） … 製品版
        // 制限そのものは DemoBuild.IsDemo が両デファインを見て有効化する（DemoBuild.cs 参照）。
#if PLAYTEST_BUILD
        // プレイテスト版App ID。
        public const uint APP_ID = 4800200u;
#elif DEMO_BUILD
        // 体験版App ID。
        public const uint APP_ID = 4966680u;
#else
        // 製品版App ID。
        public const uint APP_ID = 4739070u;
#endif

        public static bool Initialized { get; private set; }

        /// <summary>
        /// Steamのプレイ地域（IP接続地域）が日本かどうかを返す。
        /// Steam未初期化・地域取得不可（空文字）の場合は false（海外扱い）。
        /// </summary>
        public static bool IsPlayRegionJapan()
        {
            if (!Initialized) return false;
            // GetIPCountry() は接続中IPの2文字ISO国コード（例: "JP"）。取得不可時は空文字。
            string country = SteamUtils.GetIPCountry();
            return string.Equals(country, "JP", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Steam招待からのゲーム起動時（+connect_lobby <id>）に保持される参加予約ロビーID</summary>
        public static ulong PendingConnectLobbyId { get; private set; }

        /// <summary>
        /// 参加予約に対応するセーブスロット。0 はまだタイトルで選ばれていない状態。
        /// ロビーIDと別々に更新すると別の招待へ誤ったスロットを適用しうるため、
        /// <see cref="SetPendingLobby"/> と <see cref="TryConsumePendingLobby"/> だけで扱う。
        /// </summary>
        public static int PendingConnectSaveSlot { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStaticState()
        {
            // Enter Play Mode Options で Domain Reload を無効にしていても、前回の予約を持ち越さない。
            Initialized = false;
            ClearPendingLobby();
        }

        protected override void Awake()
        {
            base.Awake();
            if (Instance != this) return; // 重複インスタンスは基底が破棄済み

#if !PORTFOLIO_DEMO

            // ローカルマルチプレイテスト中はSteamを初期化しない。
            // （同一PC2インスタンスのSteam競合回避／-localnet引数がSteam再起動で失われるのを防ぐ）
            if (LocalNetConfig.IsLocalMode)
            {
                Initialized = false;
                Debug.Log("[SteamBootstrap] ローカルテストモード: Steam初期化をスキップ");
                return;
            }

            try
            {
#if !UNITY_EDITOR
                // Steamクライアント外から直接exeを起動された場合はSteam経由で再起動する
                if (SteamAPI.RestartAppIfNecessary(new AppId_t(APP_ID)))
                {
                    Application.Quit();
                    return;
                }
#endif
                Initialized = SteamAPI.Init();
            }
            catch (DllNotFoundException e)
            {
                Debug.LogError($"[SteamBootstrap] Steamworksネイティブライブラリが見つかりません: {e.Message}");
                Initialized = false;
            }

            if (!Initialized)
            {
                Debug.LogError("[SteamBootstrap] SteamAPI.Init()に失敗しました。Steamクライアントの起動とsteam_appid.txtを確認してください。");
                return;
            }

            // Steam Datagram Relay（SDR）の事前ウォームアップ（P2PをValve中継網経由にする）
            SteamNetworkingUtils.InitRelayNetworkAccess();

            // 使用中のSteamworks.NETにはSetGlobalConfigValueInt32がないため、
            // FizzySteamworksのNextGen SteamNetworking（常時SDR中継）を使用する

            ParseConnectLobbyArgument();
#endif
        }

        // SteamworksのコールバックはRunCallbacksを毎フレーム呼ばないと配送されないため、
        // プロジェクト規約（Update回避）の例外としてUpdateを使用する
        void Update()
        {
            if (Initialized)
            {
                SteamAPI.RunCallbacks();
            }
        }

        void ParseConnectLobbyArgument()
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], "+connect_lobby", StringComparison.OrdinalIgnoreCase) &&
                    ulong.TryParse(args[i + 1], out ulong lobbyId))
                {
                    SetPendingLobby(lobbyId);
                    Debug.Log($"[SteamBootstrap] 起動引数からロビー参加予約: {lobbyId}");
                }
            }
        }

        public static void ClearPendingLobby()
        {
            PendingConnectLobbyId = 0;
            PendingConnectSaveSlot = 0;
        }

        /// <summary>
        /// インゲーム招待受諾用: シーン再ロード後に自動参加させるロビーIDを予約する。
        /// （起動引数 +connect_lobby と同じ経路 ConsumePendingLobbyAsync が消化する）
        /// </summary>
        public static void SetPendingLobby(ulong lobbyId, int saveSlot = 0)
        {
            // 同じ招待が GameLobbyJoinRequested と RichPresence の両方から届いた場合、
            // 先に選び終えたスロットを 0 へ戻さない。
            if (PendingConnectLobbyId == lobbyId && saveSlot <= 0)
                return;

            PendingConnectLobbyId = lobbyId;
            PendingConnectSaveSlot = Mathf.Max(0, saveSlot);
        }

        /// <summary>
        /// 予約ロビーと選択済みスロットを一度だけ取り出す。
        /// 別スロットのロード完了通知では消費しない。
        /// </summary>
        public static bool TryConsumePendingLobby(int loadedSlot, out ulong lobbyId)
        {
            lobbyId = 0;
            if (PendingConnectLobbyId == 0 || loadedSlot <= 0 || PendingConnectSaveSlot != loadedSlot)
                return false;

            lobbyId = PendingConnectLobbyId;
            ClearPendingLobby();
            return true;
        }

        protected override void OnApplicationQuit()
        {
            base.OnApplicationQuit();
            if (Initialized)
            {
                SteamAPI.Shutdown();
                Initialized = false;
            }
        }
    }
}

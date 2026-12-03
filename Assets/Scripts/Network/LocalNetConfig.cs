using UnityEngine;

namespace SpaceCasino.Network
{
    /// <summary>
    /// PC一台でのマルチプレイテスト用の中央設定。
    /// エディタ=ホスト / ビルド(-localnet)=ゲストとして、KCP(127.0.0.1)で接続する。
    /// 本番のSteam経路には一切影響しない（モード無効時は全プロパティがfalse/空）。
    /// </summary>
    public static class LocalNetConfig
    {
        /// <summary>エディタでローカルホストを有効化するEditorPrefsキー（メニューと共有）</summary>
        public const string EditorPrefKey = "LocalMpTest_Enabled";

        /// <summary>ビルドでローカルゲストを有効化する起動引数</summary>
        public const string LaunchArg = "-localnet";

        // 合成SteamID（Steam未初期化時に各アバター/セーブ枠を識別するための固定値）
        public const ulong DefaultHostSteamId = 76561190000000001UL;
        public const ulong DefaultGuestSteamId = 76561190000000002UL;
        public static ulong LocalHostSteamId { get; private set; } = DefaultHostSteamId;
        public static ulong LocalGuestSteamId { get; private set; } = DefaultGuestSteamId;
        public static ushort Port { get; private set; } = 7777;
        public static bool IsIsolatedTest { get; private set; }
        public static string SessionToken { get; private set; } = string.Empty;

        public static bool IsLocalMode { get; private set; }
        public static MultiplayerRole LocalRole { get; private set; } = MultiplayerRole.None;

        public static bool IsLocalHost => IsLocalMode && LocalRole == MultiplayerRole.Host;
        public static bool IsLocalGuest => IsLocalMode && LocalRole == MultiplayerRole.Guest;

        /// <summary>ゲストインスタンスのセーブを隔離するサブフォルダ名（ホストは空＝通常パス）</summary>
        public static string SavePathSegment => IsLocalGuest ? "LocalGuest" : string.Empty;

        static bool s_autoStartConsumed;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Initialize()
        {
            // ドメインリロード無効（Enter Play Mode Options）だと static は Play 跨ぎで
            // 初期化子へ戻らないため、毎 Play の入場時にここで明示的にリセットする。
            // これにより (a) 自動開始ワンショットが再武装され再接続できる、
            // (b) トグルOFFが確実に反映される、(c) 前セッションのRole残留が消える。
            IsLocalMode = false;
            LocalRole = MultiplayerRole.None;
            s_autoStartConsumed = false;
            LocalHostSteamId = DefaultHostSteamId;
            LocalGuestSteamId = DefaultGuestSteamId;
            Port = 7777;
            IsIsolatedTest = false;
            SessionToken = string.Empty;
            MultiplayerSession.End();

#if !PORTFOLIO_DEMO

#if UNITY_EDITOR
            // エディタ: メニュートグル（EditorPrefs）でローカルホストを有効化する
            if (UnityEditor.EditorPrefs.GetBool(EditorPrefKey, false))
            {
                IsLocalMode = true;
                LocalRole = MultiplayerRole.Host;
            }
#else
            // ビルド: -localnet 引数 かつ 下のどちらかのときだけローカルゲストになる。
            //   ・Development Build（従来どおり）
            //   ・プレイテスト版（PLAYTEST_BUILD）＝招待制の開発検証用ビルド
            // 誤出荷対策は「ビルド構成」と「起動引数」の二段構えのまま。緩めたのは前者だけで、
            // 製品版・体験版は従来どおり Development Build のときしか通らない。
            // -localnet が無ければどのビルドでも無効で、Steam 経路にも一切影響しない。
            // プレイテスト版を通すのは、IL2CPP 化後は Development Build へ切り替えるだけで
            // フルビルド（実測4時間32分）になり、増分ビルド（同4分21秒）で検証できなくなるため。
#if PLAYTEST_BUILD
            bool localNetAllowed = true;
#else
            bool localNetAllowed = Debug.isDebugBuild;
#endif
            if (localNetAllowed && HasLaunchArg())
            {
                IsLocalMode = true;
                LocalRole = MultiplayerRole.Guest;
            }
#endif
            if (HasLaunchArg())
            {
#if UNITY_EDITOR || PLAYTEST_BUILD
                bool allowExplicit = true;
#else
                bool allowExplicit = Debug.isDebugBuild;
#endif
                if (allowExplicit)
                {
                    string[] args = System.Environment.GetCommandLineArgs();
                    if (System.Array.IndexOf(args, "-localnet-role") >= 0)
                    {
                        var options = LocalTestLaunchOptions.Parse(args);
                        SaveSystemConfig.ResolveExplicitTestRoot(args, Application.persistentDataPath);
                        IsLocalMode = true;
                        IsIsolatedTest = true;
                        LocalRole = options.IsHost ? MultiplayerRole.Host : MultiplayerRole.Guest;
                        LocalHostSteamId = options.HostId;
                        LocalGuestSteamId = options.ClientId;
                        Port = options.Port;
                        SessionToken = options.Token;
                    }
                }
            }
            if (IsLocalMode)
                Debug.Log($"[LocalNetConfig] ローカルマルチプレイテスト有効: role={LocalRole}");
#endif
        }

        static bool HasLaunchArg()
        {
            string[] args = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], LaunchArg, System.StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        /// <summary>自動セッション開始を1プロセス1回だけ許可する（シーン再ロード時の再接続ループ防止）。</summary>
        public static bool TryConsumeAutoStart()
        {
            if (s_autoStartConsumed) return false;
            s_autoStartConsumed = true;
            return true;
        }

        /// <summary>合成SteamIDに対応する表示名（ネームプレート・メンバーリスト用）。</summary>
        public static string GetLocalDisplayName(ulong steamId)
        {
            return steamId == LocalHostSteamId ? "ホスト(ローカル)" : "ゲスト(ローカル)";
        }
    }

    /// <summary>明示した検証起動だけで使う設定。重複・不足は通常保存先へのフォールバックをせず拒否する。</summary>
    public sealed class LocalTestLaunchOptions
    {
        public bool IsHost { get; private set; }
        public ushort Port { get; private set; }
        public ulong HostId { get; private set; }
        public ulong ClientId { get; private set; }
        public string Token { get; private set; }

        public static LocalTestLaunchOptions Parse(string[] args)
        {
            if (args == null) throw new System.ArgumentNullException(nameof(args));
            string Read(string name)
            {
                string value = null;
                for (int i = 0; i < args.Length; i++)
                {
                    if (args[i] != name) continue;
                    if (value != null || i + 1 >= args.Length || args[i + 1].StartsWith("-", System.StringComparison.Ordinal))
                        throw new System.ArgumentException("検証起動の引数が重複しているか、値がありません: " + name);
                    value = args[++i];
                }
                return value ?? throw new System.ArgumentException("検証起動の引数がありません: " + name);
            }
            string role = Read("-localnet-role");
            if (role != "host" && role != "client") throw new System.ArgumentException("検証役割はhost/clientです。");
            if (!ushort.TryParse(Read("-localnet-port"), out ushort port) || port < 1024)
                throw new System.ArgumentException("検証ポートは1024から65535です。");
            if (!ulong.TryParse(Read("-localnet-host-id"), out ulong host) || host == 0 ||
                !ulong.TryParse(Read("-localnet-client-id"), out ulong client) || client == 0 || client == host)
                throw new System.ArgumentException("ホストとクライアントには異なる非ゼロIDが必要です。");
            string token = Read("-localnet-session");
            if (token.Length < 16 || token.Length > 128) throw new System.ArgumentException("検証グループの識別子が不正です。");
            return new LocalTestLaunchOptions { IsHost = role == "host", Port = port, HostId = host, ClientId = client, Token = token };
        }
    }
}

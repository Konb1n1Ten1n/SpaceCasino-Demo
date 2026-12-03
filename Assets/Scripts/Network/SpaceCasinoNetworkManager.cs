using Mirror;
using System.Collections.Generic;
using UnityEngine;

namespace SpaceCasino.Network
{
    /// <summary>
    /// SpaceCasino用のMirror NetworkManager。
    /// オンライン/オフラインシーンは使用しない（全員がHomeSceneに滞在している前提で接続する）。
    /// </summary>
    public class SpaceCasinoNetworkManager : NetworkManager
    {
        // 惑星配置・NPC・ショップのスナップショット参照はここには持たない。
        // 各同期オブジェクトが自分の OnStartClient から pull 要求する方式に変更したため
        // NetworkManager からの参照（旧 m_PlanetSync / m_NpcSync / m_ShopSync）は不要になった。

        public override void Awake()
        {
#if PORTFOLIO_DEMO
            if (!TryGetComponent<kcp2k.KcpTransport>(out var portfolioTransport))
                portfolioTransport = gameObject.AddComponent<kcp2k.KcpTransport>();
            transport = portfolioTransport;
#endif
            base.Awake();

            // ローカルテスト時はSteam(FizzySteamworks)ではなくKCP(127.0.0.1)を使う。
            // Inspectorのtransport(FizzySteamworks)はそのまま残し、実行時のみ差し替える。
            if (LocalNetConfig.IsLocalMode)
            {
                if (!TryGetComponent<kcp2k.KcpTransport>(out var kcp))
                    kcp = gameObject.AddComponent<kcp2k.KcpTransport>();
                kcp.enabled = true;
                kcp.Port = LocalNetConfig.Port;
                if (LocalNetConfig.IsIsolatedTest)
                {
                    if (!TryGetComponent<LocalTestAuthenticator>(out var localAuth))
                        localAuth = gameObject.AddComponent<LocalTestAuthenticator>();
                    authenticator = localAuth;
                }

                // FizzySteamworks等の他トランスポートを無効化する。
                // 有効なまま残すとSteam未初期化で毎フレーム
                // 「Cannot Invoke client when AutomaticallyInvokeEvents has been set」を吐き、
                // クライアントのメッセージ処理（シーンオブジェクトのスポーン/RPC受信）を妨げる。
                foreach (Transport t in GetComponents<Transport>())
                {
                    if (t != kcp) t.enabled = false;
                }

                transport = kcp;
                Transport.active = kcp;
                networkAddress = "127.0.0.1";
                Debug.Log($"[SpaceCasinoNetworkManager] ローカルテスト: KCP(127.0.0.1:{LocalNetConfig.Port})へ切替（他トランスポート無効化）");
            }
        }

        public override void OnServerConnect(NetworkConnectionToClient conn)
        {
            // ホスト自身のローカル接続は検証不要
            if (conn is LocalConnectionToClient)
            {
                base.OnServerConnect(conn);
                return;
            }

            // ローカルテスト: SteamIDロビー検証をスキップ（KCP経由の127.0.0.1接続を許可）
            if (LocalNetConfig.IsLocalMode)
            {
                base.OnServerConnect(conn);
                return;
            }

            // セキュリティ: ロビーメンバー以外のSteamIDからの接続は拒否する
            if (!ulong.TryParse(conn.address, out ulong steamId) ||
                SteamLobbyService.Instance == null ||
                !SteamLobbyService.Instance.IsLobbyMember(steamId))
            {
                Debug.LogWarning($"[SpaceCasinoNetworkManager] ロビー外からの接続を拒否: {conn.address}");
                conn.Disconnect();
                return;
            }

            base.OnServerConnect(conn);
        }

        public override void OnServerAddPlayer(NetworkConnectionToClient conn)
        {
            base.OnServerAddPlayer(conn);

            // アバターへ認証済みSteamIDを設定する（クライアント申告値ではなくトランスポート由来の値を使う）
            if (conn.identity != null &&
                conn.identity.TryGetComponent<NetworkPlayerAvatar>(out var avatar))
            {
                // ローカルテストの合成ID・ホスト自身・実Steam接続を一元解決する
                ulong steamId = NetworkSteamId.OfConnection(conn);
                avatar.ServerSetSteamId(steamId);
                avatar.ServerSetColorIndex(FindAvailablePlayerColorIndex(avatar));
            }
        }

        [Server]
        static sbyte FindAvailablePlayerColorIndex(NetworkPlayerAvatar joiningAvatar)
        {
            var used = new List<int>(MultiplayerPlayerPalette.Capacity);
            foreach (NetworkPlayerAvatar avatar in FindObjectsByType<NetworkPlayerAvatar>(FindObjectsSortMode.None))
            {
                if (avatar == null || avatar == joiningAvatar) continue;
                if (MultiplayerPlayerPalette.IsAssigned(avatar.ColorIndex))
                    used.Add(avatar.ColorIndex);
            }

            sbyte index = MultiplayerPlayerPalette.FindFirstAvailable(used);
            if (index == MultiplayerPlayerPalette.Unassigned)
                Debug.LogWarning("[SpaceCasinoNetworkManager] 参加者色の空きがありません。中立色で表示します。");
            return index;
        }

        // 注: 惑星配置・NPC・ショップのスナップショットは、OnServerReady でのサーバー push を廃止し、
        // 各同期オブジェクト（PlanetNetworkSync / NpcNetworkSync / ShopNetworkSync）の OnStartClient から
        // CmdRequestSnapshot でゲストが pull 要求する方式に変更した。
        // OnServerReady 直後のサーバー push（TargetRpc）はシーンオブジェクトの spawn 直後という
        // タイミングで受信側に届かないことがあるため（Mirror既知の挙動）使用しない。

        public override void OnServerDisconnect(NetworkConnectionToClient conn)
        {
            SpaceCasino.Feedback.FeedbackLogBuffer.AddBreadcrumb(
                $"[NET] ゲストが切断された connId={conn?.connectionId}");

            // 切断者が着席していた全卓へ通知する（ラウンド中ならNPC引き継ぎ）
            ulong steamId = NetworkSteamId.OfConnection(conn);

            if (steamId != 0)
            {
                foreach (CasinoTableSession table in FindObjectsByType<CasinoTableSession>(
                    FindObjectsInactive.Include, FindObjectsSortMode.None))
                {
                    table.ServerHandleClientDisconnect(steamId);
                }

                // 掴んだまま落ちた建築物を解放する（放置すると当たり判定が消えたまま残る）。
                // ⚠️ 屋外と屋内の両方を回すこと。片方だけだと、家の中で掴んだまま落ちた
                //    家具が当たり判定を切られたまま残る。
                PlanetNetworkSync.ServerReleaseGrabsBySteamIdOnAll(steamId);
                PlanetNetworkSync.ServerReleaseCasinoSoloSeatsOnAll(steamId);

                // 家のミニゲームからも降ろす。放置すると、落ちた人のコマンドを
                // 待ち続けるセッションが残り、残った人が誰も進めなくなる。
                HouseMiniGameNetworkSync.ServerHandleClientDisconnect(steamId);
            }

            base.OnServerDisconnect(conn);
        }

        public override void OnClientConnect()
        {
            base.OnClientConnect();
            SpaceCasino.Feedback.FeedbackLogBuffer.AddBreadcrumb("[NET] ホストへの接続が確立した");

            // ゲストの接続確立 → タイトルUI側がゲスト着地演出を開始する
            if (MultiplayerSession.IsGuest)
                MultiplayerSession.NotifyGuestConnected();
        }

        public override void OnClientDisconnect()
        {
            SpaceCasino.Feedback.FeedbackLogBuffer.AddBreadcrumb(
                $"[NET] ホストとの接続が切れた ゲスト={MultiplayerSession.IsGuest} " +
                $"申告理由={MultiplayerSession.PendingDisconnectReason?.ToString() ?? "なし"}");

            base.OnClientDisconnect();

            // ゲスト: ホスト切断（またはStartClient失敗）→ ダイアログ表示してタイトルへ戻す
            if (MultiplayerSession.IsGuest)
            {
                // 自分から参加を打ち切った場合は、その理由をそのまま出す（回線切断とは限らないため）。
                // 読んだ時点で消す。持ち越すと次のセッションの切断ダイアログに古い理由が出る。
                MultiplayerDisconnectReason reason =
                    MultiplayerSession.PendingDisconnectReason ?? MultiplayerDisconnectReason.HostDisconnected;
                MultiplayerSession.PendingDisconnectReason = null;

                // ⚠️ チップの書き戻しより前に、精算されないまま控えているベットを返すこと。
                //    ルーレットはスピン開始まで時間無制限で待つため、その間にホストが
                //    セッションを閉じると精算されず、控えた分がそのまま失われる。
                RouletteCtrl.RefundAllPendingNetworkBets();

                // IsGuest が落ちる前に専用枠・持ち帰り枠・チップを自分のセーブへ書き戻す
                CameraManager.Instance?.UICanvasCtrl?.FinalizeGuestSessionInventoryPublic();
                SaveManager.Instance?.SaveGuestChipsImmediate();
                SteamLobbyService.Instance?.LeaveLobby();

                // 参加時に消した自分の惑星の配置物と、家の屋内を自セーブから復元する（空惑星防止）。
                // ⚠️ ローカルテストに限らず常に必要。切断でゲスト判定が外れた瞬間から
                //    SaveManager のゲスト抑止（MarkDirty / SaveAsync）が解けるため、
                //    ホストの内容を載せたまま放置するとダイアログを開いている間の自動保存で
                //    自分の建築物が消え、屋内はホストの家具で上書きされる。
                // ⚠️ NotifyDisconnected より前に置くこと。あちらは同期で MultiplayerSession.End()
                //    と OnSessionEnded を走らせるため、後ろに置くと「ゲスト判定は外れたのに
                //    惑星はまだホストの内容」という瞬間ができる。いまは購読者が保存を起こさない
                //    ので実害が出ていないだけで、購読が1つ増えたら壊れる。
                //    他の3つの呼び出し箇所（SteamLobbyService 2件・PlanetNetworkSync 1件）も
                //    「復元してから切断確定」の順で揃えてある。
                //
                // ⚠️ ここで例外を素通しさせないこと。判断基準は「例外が飛んだとき、どちらの半端な
                //    状態がましか」。素通しすると NotifyDisconnected へ到達せず、
                //    MultiplayerSession.IsGuest が true のまま固まる。そうなると SaveManager の
                //    ゲスト抑止（MarkDirty / SaveAsync）が二度と解けず、切断ダイアログも出ないまま
                //    以後の進行が一切ディスクへ書かれない。
                //    「惑星の中身がホストのまま」より「セーブが永久に止まる」ほうが桁違いに悪い。
                //
                // ⚠️ RestoreLocalPlacedObjectsFromSave は屋外・屋内それぞれを自前の try で
                //    囲んでいるので、この catch は通常経路では走らない。あちら側に囲われていない
                //    処理が足された日に備えた最後の砦として残してあるだけで、消してよい重複ではない。
                try
                {
                    SaveManager.Instance?.RestoreLocalPlacedObjectsFromSave();
                }
                catch (System.Exception exception)
                {
                    Debug.LogError(
                        $"[SpaceCasinoNetworkManager] 切断時の自セーブ復元で例外が発生しました: {exception}");
                }

                // ⚠️ 復元が失敗しても必ず通すこと（上の理由）。
                MultiplayerSession.NotifyDisconnected(reason);
            }
        }

        public override void OnStopHost()
        {
            base.OnStopHost();
            SpaceCasino.Feedback.FeedbackLogBuffer.AddBreadcrumb("[NET] ホストを終了した");
            SteamLobbyService.Instance?.LeaveLobby();

            // 家のミニゲームを畳むのは、経路を知っている側の仕事である。
            //   ・そのままソロで続ける   … UIcanvasCtrl.OnClickSessionLeave が CloseActive()
            //   ・タイトルへ戻る         … ReturnToTitleCoreAsync が CloseActive(false)
            // ⚠️ ここで一律に CloseActive()（＝カメラとカーソルを戻す）を呼ばないこと。
            //    OnStopHost はタイトルへ戻る経路でも上昇演出より<b>前</b>に走るため、
            //    先に畳むと ReturnToTitleCoreAsync 側の CloseActive(false) が空振りし、
            //    演出の最中にカーソルとカメラ操作が戻ってしまう。
            //
            // ⚠️ ただし最後の砦は残す。上の 2 経路は現状 StopHost() の呼び出し元をすべて
            //    覆っているが、将来 EndSession() を通らない StopHost() が足されたときに
            //    全画面 UI が残ったままになるのを防ぐ。復元は行わせない（false）。
            if (SpaceCasino.House.HouseMiniGameHost.IsAnyPlaying)
            {
                Debug.LogWarning(
                    "[SpaceCasinoNetworkManager] ミニゲームが開いたままホストが終了しました。" +
                    "経路側で畳まれていません（OnStopHost の最後の砦で畳みます）。");
                SpaceCasino.House.HouseMiniGameHost.CloseActive(false);
            }

            if (MultiplayerSession.IsHost)
                MultiplayerSession.End();
        }

        // ---------------- 切断の診断 ----------------
        //
        // ⚠️ Mirror は Command / RPC ハンドラ内で例外が出ると、その接続を切る
        //    （NetworkClient.exceptionsDisconnect / NetworkManager.exceptionsDisconnect が
        //     どちらも既定 true）。切断そのものは Mirror が Debug.LogError で残すので
        //    FeedbackLogBuffer のエラー枠に入るが、それだけでは
        //    「回線が落ちたのか、こちらのコードが投げたのか」が区別できない。
        //    トランスポート層の理由と接続・切断の並びをここで足跡として残し、
        //    F8 のフィードバック送信に同梱する。

        public override void OnServerError(NetworkConnectionToClient conn, TransportError error, string reason)
        {
            base.OnServerError(conn, error, reason);

            // SteamID そのものは足跡に残さない（送信されるため）。接続 ID だけで足りる。
            string message = $"[NET] サーバー側トランスポートエラー connId={conn?.connectionId} 種別={error} 理由={reason}";
            Debug.LogWarning(message);
            SpaceCasino.Feedback.FeedbackLogBuffer.AddBreadcrumb(message);
        }

        public override void OnClientError(TransportError error, string reason)
        {
            base.OnClientError(error, reason);

            string message = $"[NET] クライアント側トランスポートエラー 種別={error} 理由={reason}";
            Debug.LogWarning(message);
            SpaceCasino.Feedback.FeedbackLogBuffer.AddBreadcrumb(message);
        }

        public override void OnServerTransportException(NetworkConnectionToClient conn, System.Exception exception)
        {
            base.OnServerTransportException(conn, exception);

            string message = $"[NET] サーバー側トランスポート例外 connId={conn?.connectionId} : {exception}";
            Debug.LogWarning(message);
            SpaceCasino.Feedback.FeedbackLogBuffer.AddBreadcrumb(message);
        }

        public override void OnClientTransportException(System.Exception exception)
        {
            base.OnClientTransportException(exception);

            string message = $"[NET] クライアント側トランスポート例外 : {exception}";
            Debug.LogWarning(message);
            SpaceCasino.Feedback.FeedbackLogBuffer.AddBreadcrumb(message);
        }
    }
}

using Mirror;
using SpaceCasino.House;
using UnityEngine;

namespace SpaceCasino.Network
{
    /// <summary>
    /// 家のミニゲームをゲスト⇔ホスト間で同期する。
    ///
    /// 進行の権威は<b>ホスト</b>にある。ゲストは「参加したい／開始したい／このコマンドを出したい」
    /// を送るだけで、盤面は一切計算しない。ホストは毎回<b>状態をまるごと</b>配り、
    /// 各クライアントはそれを描くだけになる。
    ///
    /// ⚠️ 差分を送らないのは意図した設計である。ルーレットで踏んだ「途中の通知が 1 つ抜けると
    ///    卓が永久に終わらない」を最初から避けるため、最後の 1 通で必ず正しい画面になるようにする。
    ///
    /// ⚠️ 卓（<see cref="CasinoTableSession"/>）の仕組みには乗せていない。あちらは着席枠を持つ
    ///    カジノゲーム専用で、席の概念を持たないミニゲームには合わないため、
    ///    軽量な専用セッションとして新設した（2026-08-31 のヒアリングでの決定）。
    ///
    /// HomeScene の <see cref="PlanetNetworkSync"/> と同じ GameObject（NetworkIdentity 付き）に付ける。
    /// </summary>
    public class HouseMiniGameNetworkSync : NetworkBehaviour
    {
        public static HouseMiniGameNetworkSync Instance { get; private set; }

        /// <summary>ネットワークセッション中か（未接続のソロなら false）。</summary>
        public static bool Active => Instance != null && NetworkClient.active;

        void Awake()
        {
            Instance = this;
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        // ================= クライアント → サーバー =================

        public void SubmitJoin(string terminalId, string displayName) => CmdJoin(terminalId, displayName);

        public void SubmitLeave(string terminalId) => CmdLeave(terminalId);

        public void SubmitStart(string terminalId) => CmdStart(terminalId);

        public void SubmitCommand(string terminalId, int command, int target)
            => CmdCommand(terminalId, command, target);

        public void SubmitPlayAgain(string terminalId) => CmdPlayAgain(terminalId);

        /// <summary>あとから画面を開いた人が、いまの状態を送り直してもらう。</summary>
        public void RequestState(string terminalId) => CmdRequestState(terminalId);

        [Command(requiresAuthority = false)]
        void CmdJoin(string terminalId, string displayName, NetworkConnectionToClient sender = null)
        {
            if (!TryResolve(terminalId, out HouseMiniGameBase game)) return;
            if (game.ServerHandleJoin(NetworkSteamId.OfConnection(sender), displayName)) return;

            ServerAnswerRejection(game, sender);
        }

        [Command(requiresAuthority = false)]
        void CmdLeave(string terminalId, NetworkConnectionToClient sender = null)
        {
            // 離脱だけは返事が要らない。送り主はもう画面を畳んでいる。
            if (!TryResolve(terminalId, out HouseMiniGameBase game)) return;
            game.ServerHandleLeave(NetworkSteamId.OfConnection(sender));
        }

        [Command(requiresAuthority = false)]
        void CmdStart(string terminalId, NetworkConnectionToClient sender = null)
        {
            if (!TryResolve(terminalId, out HouseMiniGameBase game)) return;
            if (game.ServerHandleStart(NetworkSteamId.OfConnection(sender))) return;

            ServerAnswerRejection(game, sender);
        }

        [Command(requiresAuthority = false)]
        void CmdCommand(string terminalId, int command, int target, NetworkConnectionToClient sender = null)
        {
            if (!TryResolve(terminalId, out HouseMiniGameBase game)) return;
            if (game.ServerHandleCommand(NetworkSteamId.OfConnection(sender), command, target)) return;

            ServerAnswerRejection(game, sender);
        }

        [Command(requiresAuthority = false)]
        void CmdPlayAgain(string terminalId, NetworkConnectionToClient sender = null)
        {
            if (!TryResolve(terminalId, out HouseMiniGameBase game)) return;
            if (game.ServerHandlePlayAgain(NetworkSteamId.OfConnection(sender))) return;

            ServerAnswerRejection(game, sender);
        }

        [Command(requiresAuthority = false)]
        void CmdRequestState(string terminalId, NetworkConnectionToClient sender = null)
        {
            if (!TryResolve(terminalId, out HouseMiniGameBase game)) return;
            if (sender == null) return;

            game.ServerSendStateTo(sender.connectionId);
        }

        /// <summary>
        /// 受理しなかった要求の送り主にだけ、いまの状態を送り直す。
        ///
        /// ⚠️ 全員へ配らないこと。要求は Command なので UI を通さず叩ける。受理しなかった
        ///    ものまで配ると、1 人が無効な値を連打するだけで全員分のフル配信を好きなだけ
        ///    起こせる。
        /// ⚠️ かといって黙って捨てないこと。送り主は「送った瞬間にボタンを落として返事を
        ///    待つ」ので、何も返らないとその人だけ選び直せなくなる。
        /// ⚠️ <paramref name="sender"/> が null なら何もしないこと。connectionId の 0 は
        ///    Mirror が<b>ホスト自身のローカル接続</b>に予約している値なので、「送り主が
        ///    分からないから 0」と書くと、何も要求していないホストの画面へ訂正だけが届く。
        ///    現行の Mirror では Command の sender は常に非 null（<c>NetworkServer</c> が
        ///    生存中の接続を渡す）で、権威側は Cmd を経由せず直接呼ぶため、ここは保険である。
        /// ⚠️ これは送り主を待たせないための短絡であって、唯一の受け皿ではない。
        ///    盤面が無い・筐体が登録簿から消えている経路では何も返らない。最後に頼るのは
        ///    クライアント側の見張り（銀河開拓記なら <c>GalaxyPioneerUI.WatchSubmitAsync</c>）。
        /// </summary>
        static void ServerAnswerRejection(HouseMiniGameBase game, NetworkConnectionToClient sender)
        {
            if (game == null || sender == null) return;

            game.ServerSendStateTo(sender.connectionId);
        }

        // ================= サーバー → クライアント（銀河開拓記） =================
        //
        // ⚠️ 状態の型はゲームごとに違うので、この配信だけはゲーム別に生やす。
        //    参加・離脱・開始・コマンドは中身を持たないので上の 1 組で共通に扱える。

        /// <summary>全員へ配る。</summary>
        [Server]
        public void BroadcastGalaxyPioneerState(string terminalId, GalaxyPioneerState state)
        {
            RpcGalaxyPioneerState(terminalId, state);
        }

        /// <summary>その 1 人へ送り直す（あとから画面を開いた人向け）。</summary>
        [Server]
        public void SendGalaxyPioneerStateTo(int connectionId, string terminalId, GalaxyPioneerState state)
        {
            if (!NetworkServer.connections.TryGetValue(connectionId, out NetworkConnectionToClient conn)) return;
            if (conn == null) return;

            TargetGalaxyPioneerState(conn, terminalId, state);
        }

        [ClientRpc]
        void RpcGalaxyPioneerState(string terminalId, GalaxyPioneerState state)
        {
            ApplyGalaxyPioneerState(terminalId, state);
        }

        [TargetRpc]
        void TargetGalaxyPioneerState(
            NetworkConnectionToClient target, string terminalId, GalaxyPioneerState state)
        {
            ApplyGalaxyPioneerState(terminalId, state);
        }

        static void ApplyGalaxyPioneerState(string terminalId, GalaxyPioneerState state)
        {
            if (!TryResolve(terminalId, out HouseMiniGameBase game)) return;
            if (game is GalaxyPioneerGame pioneer) pioneer.ApplyRemoteState(state);
        }

        // ================= デュエルクラウン（送信先ごとに手札を秘匿） =================

        public void SubmitDuelCrownAction(string terminalId, int revision, DuelCrownAction action, int target)
            => CmdDuelCrownAction(terminalId, revision, action, target);

        [Command(requiresAuthority = false)]
        void CmdDuelCrownAction(string terminalId, int revision, DuelCrownAction action, int target,
            NetworkConnectionToClient sender = null)
        {
            if (sender == null || !TryResolve(terminalId, out HouseMiniGameBase game)) return;
            if (game is not DuelCrownGame duel) return;
            if (!duel.ServerHandleAction(NetworkSteamId.OfConnection(sender), revision, action, target))
                ServerAnswerRejection(game, sender);
        }

        [Server]
        public void SendDuelCrownStateTo(int connectionId, string terminalId, DuelCrownState state)
        {
            if (!NetworkServer.connections.TryGetValue(connectionId, out NetworkConnectionToClient conn)
                || conn == null) return;
            TargetDuelCrownState(conn, terminalId, state);
        }

        [TargetRpc]
        void TargetDuelCrownState(NetworkConnectionToClient target, string terminalId, DuelCrownState state)
        {
            if (TryResolve(terminalId, out HouseMiniGameBase game) && game is DuelCrownGame duel)
                duel.ApplyRemoteState(state);
        }

        // ================= 切断 =================

        /// <summary>
        /// 接続が切れた人を、全部の筐体から降ろす。
        /// <see cref="SpaceCasinoNetworkManager.OnServerDisconnect"/> から呼ぶ。
        ///
        /// ⚠️ 同期役（<see cref="Instance"/>）が居なくても回すこと。筐体側の状態は
        ///    同期役とは別に生きており、ここを飛ばすと「落ちた人のコマンドを待ち続ける」
        ///    セッションが残る。
        /// </summary>
        public static void ServerHandleClientDisconnect(ulong steamId)
        {
            if (steamId == 0) return;

            foreach (HouseMiniGameBase game in HouseMiniGameBase.SnapshotRegistered())
            {
                if (game == null) continue;

                try
                {
                    game.ServerHandleDisconnect(steamId);
                }
                catch (System.Exception e)
                {
                    // 1 台で落ちても残りの筐体の後始末は続ける
                    Debug.LogError($"[HouseMiniGameNetworkSync] 切断処理で例外: {e}", game);
                }
            }
        }

        static bool TryResolve(string terminalId, out HouseMiniGameBase game)
        {
            return HouseMiniGameBase.TryResolve(terminalId, out game);
        }
    }
}

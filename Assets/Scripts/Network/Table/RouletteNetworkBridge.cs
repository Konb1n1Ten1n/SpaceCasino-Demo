using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace SpaceCasino.Network
{
    /// <summary>ルーレットの決定種別</summary>
    public enum RouletteDecisionType
    {
        SpinStarted = 1,    // seat=-1: payload空（卓オーナーの開始でホイールが回り始めた）
        BetConfirmed = 2,   // seat=席: payload空
        SpinResult = 3,     // seat=-1: [当選ポケット番号]
        RoundEnd = 4,       // seat=-1: payload空
        NextBetPhase = 5,   // seat=-1: payload空（結果表示を切り上げて次のベットへ進む合図）
    }

    /// <summary>
    /// RouletteCtrl と CasinoTableSession の橋渡し。
    /// ベット内容は同期せず、締め切り・確定合図・当選番号だけを同期する。
    /// </summary>
    public class RouletteNetworkBridge : MonoBehaviour
    {
        public const int WheelStreamId = 2;

        /// <summary>
        /// ホイールとボールの配信間隔（秒）。0.02 = 50Hz。
        /// ⚠️ 卓の既定値（20Hz）ではボールがポケットへ落ちる瞬間の細かい跳ねが飛ぶ。
        ///    送るのは2オブジェクト分の姿勢を数秒間だけなので、帯域は問題にならない。
        /// </summary>
        const float WHEEL_STREAM_SEND_INTERVAL = 0.02f;

        [SerializeField] CasinoTableSession m_Session;
        [SerializeField] RouletteCtrl m_Roulette;

        public CasinoTableSession Session => m_Session;
        public bool IsNetworkRound => m_Session != null && m_Session.IsNetworkTable && m_Session.RoundInProgress;
        public bool IsNetworkTable => m_Session != null && m_Session.IsNetworkTable;
        public int LocalSeatIndex => m_Session != null ? m_Session.LocalSeatIndex : -1;

        /// <summary>ローカルプレイヤーが卓オーナー（スピン開始の権利を持つ席）か。</summary>
        public bool IsLocalSeatOwner => m_Session != null && m_Session.IsLocalSeatOwner;

        /// <summary>着席者全員がベットを確定したか。</summary>
        public bool AllSeatedBetConfirmed => m_Session != null && m_Session.AllSeatedBetConfirmed;

        /// <summary>[卓オーナー] スピン開始をホストへ要求する。</summary>
        public void RequestOwnerSpin()
        {
            if (m_Session == null) return;
            m_Session.CmdRequestOwnerAction();
        }

        void Awake()
        {
            if (m_Session == null) TryGetComponent(out m_Session);
            if (m_Roulette == null) TryGetComponent(out m_Roulette);
        }

        /// <summary>着席を要求し、ホストの可否判定が返るまで待つ。断られた場合は理由が返る。</summary>
        public UniTask<TableSeatClaimResult> TryClaimSeatAsync(CancellationToken token)
        {
            if (m_Session == null)
                return UniTask.FromResult(TableSeatClaimResult.Unavailable);

            return m_Session.RequestSeatAsync(token);
        }

        public void LeaveSeat()
        {
            if (m_Session != null && m_Session.LocalSeatIndex >= 0)
                m_Session.CmdLeaveSeat();
        }

        // ================= 決定の発行・消費 =================

        public void PublishSpinStarted() =>
            m_Session.PublishDecision(-1, (int)RouletteDecisionType.SpinStarted, Array.Empty<long>());

        public UniTask<long[]> ConsumeSpinStartedAsync(CancellationToken token) =>
            m_Session.ConsumeDecisionAsync(-1, (int)RouletteDecisionType.SpinStarted, token);

        public void PublishBetConfirmed(int seat) =>
            m_Session.PublishDecision(seat, (int)RouletteDecisionType.BetConfirmed, Array.Empty<long>());

        public UniTask<long[]> ConsumeBetConfirmedAsync(int seat, CancellationToken token) =>
            m_Session.ConsumeDecisionAsync(seat, (int)RouletteDecisionType.BetConfirmed, token);

        public void PublishSpinResult(int pocketNumber) =>
            m_Session.PublishDecision(-1, (int)RouletteDecisionType.SpinResult,
                new long[] { pocketNumber });

        public async UniTask<int> ConsumeSpinResultAsync(CancellationToken token)
        {
            long[] payload = await m_Session.ConsumeDecisionAsync(
                -1, (int)RouletteDecisionType.SpinResult, token);
            return payload.Length > 0 ? (int)payload[0] : -1;
        }

        public void PublishRoundEnd() =>
            m_Session.PublishDecision(-1, (int)RouletteDecisionType.RoundEnd, Array.Empty<long>());

        public UniTask<long[]> ConsumeRoundEndAsync(CancellationToken token) =>
            m_Session.ConsumeDecisionAsync(-1, (int)RouletteDecisionType.RoundEnd, token);

        /// <summary>
        /// 次のベットフェーズへ進む合図を配る。
        /// ⚠️ RoundEnd より後に配ること。受け手は「NextBetPhase を待つ → RoundEnd を消費する」の
        ///    順で進むので、逆にすると精算側が RoundEnd を取り逃す。両者はキューが別（種別が違う）
        ///    なので発行順と消費順が食い違っていても成立している、という前提の上に乗っている。
        /// </summary>
        public void PublishNextBetPhase()
        {
            if (m_Session == null) return;
            m_Session.PublishDecision(-1, (int)RouletteDecisionType.NextBetPhase, Array.Empty<long>());
        }

        /// <summary>次のベットフェーズへ進む合図が既に届いていれば取り出す（待たない）。</summary>
        public bool TryConsumeNextBetPhase() =>
            m_Session != null &&
            m_Session.TryConsumeDecision(-1, (int)RouletteDecisionType.NextBetPhase, out _);

        /// <summary>[卓オーナー] 次のベットフェーズへ進めたいことをホストへ要求する。</summary>
        public void RequestOwnerNextPhase()
        {
            if (m_Session == null) return;
            m_Session.CmdRequestOwnerNextPhase();
        }

        // ================= 入力 =================

        /// <summary>自席の入力をホストへ提出する。</summary>
        public void SubmitMyInput(RouletteDecisionType type, long[] payload)
        {
            int seat = LocalSeatIndex;
            if (seat < 0 || m_Session == null)
                return;

            if (Mirror.NetworkServer.active)
                m_Session.PublishDecision(seat, (int)type, payload);
            else
                m_Session.CmdSubmitInput(seat, (int)type, payload);
        }

        /// <summary>[ホスト] リモート席の入力を待つ。nullは切断またはタイムアウト。</summary>
        public UniTask<long[]> ServerAwaitRemoteAsync(
            int seat,
            RouletteDecisionType type,
            CancellationToken token) =>
            m_Session.ServerAwaitRemoteInputAsync(seat, (int)type, token);

        // ================= ホイール＋ボールストリーム =================

        public void ServerBeginWheelStream(Transform wheel, Transform ball)
        {
            if (m_Session == null || wheel == null || ball == null)
                return;

            m_Session.ServerBeginTransformStream(
                WheelStreamId, new[] { wheel, ball }, WHEEL_STREAM_SEND_INTERVAL);
        }

        public void ServerEndWheelStream()
        {
            if (m_Session != null)
                m_Session.ServerEndTransformStream(WheelStreamId);
        }
    }
}

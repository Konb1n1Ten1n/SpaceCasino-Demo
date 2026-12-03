using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace SpaceCasino.Network
{
    /// <summary>チンチロの決定種別（CasinoTableSessionのDecisionTypeに載せる値）</summary>
    public enum ChinchiroDecisionType
    {
        RoundSetup = 1,   // seat=-1: [席アンカー割り(4), NPCデータindex(3), 傍観者seed, 参加席の占有種別(4)]
        ChipReport = 2,   // seat=席: [チップ残高]
        DealerSelect = 3, // seat=-1: [親のslot index]
        Bet = 4,          // seat=席: [ベット額]
        DiceResult = 5,   // seat=席: [attempt, d1, d2, d3]
        ReplayVote = 6,   // seat=席: [1=再戦 / 0=終了]
        RollStart = 7,    // seat=席: payload空（ロール開始要求）
    }

    /// <summary>
    /// ChinchiroCtrl と CasinoTableSession の橋渡し。
    /// ChinchiroCtrl 側は本クラスの薄いAPIだけを呼び、Mirror APIへ直接触れない。
    /// </summary>
    public class ChinchiroNetworkBridge : MonoBehaviour
    {
        public const int DiceStreamId = 1;

        [SerializeField] CasinoTableSession m_Session;
        [SerializeField] ChinchiroCtrl m_Chinchiro;
        [SerializeField] ChinchiroView m_View;

        public CasinoTableSession Session => m_Session;
        public bool RunsLocalAuthority => Mirror.NetworkServer.active && m_Session != null && !m_Session.DetachedAuthorityEnabled;

        /// <summary>この卓がネットワーク卓として進行中か（ソロ時は常にfalse）</summary>
        public bool IsNetworkRound => m_Session != null && m_Session.IsNetworkTable && m_Session.RoundInProgress;

        /// <summary>ネットワーク対応卓として振る舞うべきか（着席前の判定に使う）</summary>
        public bool IsNetworkTable => m_Session != null && m_Session.IsNetworkTable;

        /// <summary>ローカルプレイヤーの席（slot）index。未着席は -1</summary>
        public int LocalSeatIndex => m_Session != null ? m_Session.LocalSeatIndex : -1;

        void Awake()
        {
            if (m_Session == null) TryGetComponent(out m_Session);
            if (m_Chinchiro == null) TryGetComponent(out m_Chinchiro);
            if (m_Session != null && m_Chinchiro != null)
                m_Session.RegisterDetachedAuthority(m_Chinchiro.RunDetachedChinchiroAuthorityAsync);
        }

        void Start()
        {
            ResumeClientStream();
        }

        /// <summary>
        /// [ゲスト] ストリームの適用を一時停止する。
        /// ゲスト自身がローカル演出（初期演出・再戦準備）でBowlとダイスを動かしている間に
        /// ホストのフレームを適用すると、同じTransformへ2系統が毎フレーム書き込み合って
        /// 丼がワープと巻き戻しを繰り返す。演出の前後で必ず対で呼ぶこと。
        /// </summary>
        public void SuspendClientStream()
        {
            if (m_Session != null)
                m_Session.RegisterClientStreamTargets(DiceStreamId, null);
        }

        /// <summary>[ゲスト] ストリームの適用先を登録する（ホスト側では isServer のため無視される）</summary>
        public void ResumeClientStream()
        {
            if (m_Session != null && m_View != null && m_View.NetworkStreamTransforms != null)
                m_Session.RegisterClientStreamTargets(DiceStreamId, m_View.NetworkStreamTransforms);
        }

        // ================= 着席～ラウンド開始 =================

        /// <summary>
        /// インタラクト時に呼ぶ。着席を要求し、ホストの可否判定が返るまで待つ。
        /// 満席・他卓アクティブ等で席が取れなかった場合は、その理由が返る。
        /// </summary>
        public UniTask<TableSeatClaimResult> TryClaimSeatAsync(CancellationToken token)
        {
            if (m_Session == null)
                return UniTask.FromResult(TableSeatClaimResult.Unavailable);

            return m_Session.RequestSeatAsync(token);
        }

        public void LeaveSeat()
        {
            if (m_Session != null) m_Session.InvalidateDetachedInputRequests();
            if (m_Session != null && m_Session.LocalSeatIndex >= 0)
                m_Session.CmdLeaveSeat();
        }

        /// <summary>[ホスト専用] 卓オーナーが「今すぐ開始」を押す（GameStarted）まで待ってラウンドを開始する。</summary>
        public async UniTask ServerWaitLobbyStartAsync(CancellationToken token)
        {
            await UniTask.WaitUntil(() => m_Session.GameStarted, cancellationToken: token);
            if (!m_Session.RoundInProgress)
                m_Session.ServerBeginRound();
        }

        // ================= 決定の発行・消費（型付きラッパ） =================

        public void PublishRoundSetup(long[] payload) =>
            m_Session.PublishDecision(-1, (int)ChinchiroDecisionType.RoundSetup, payload);

        public UniTask<long[]> ConsumeRoundSetupAsync(CancellationToken token) =>
            m_Session.ConsumeDecisionAsync(-1, (int)ChinchiroDecisionType.RoundSetup, token);

        public void PublishDealer(int dealerSlot) =>
            m_Session.PublishDecision(-1, (int)ChinchiroDecisionType.DealerSelect, new long[] { dealerSlot });

        public async UniTask<int> ConsumeDealerAsync(CancellationToken token) =>
            (int)(await m_Session.ConsumeDecisionAsync(-1, (int)ChinchiroDecisionType.DealerSelect, token))[0];

        public void PublishChipReport(int seat, long chips) =>
            m_Session.PublishDecision(seat, (int)ChinchiroDecisionType.ChipReport, new[] { chips });

        public async UniTask<long> ConsumeChipReportAsync(int seat, CancellationToken token) =>
            (await m_Session.ConsumeDecisionAsync(seat, (int)ChinchiroDecisionType.ChipReport, token))[0];

        public void PublishBet(int seat, int bet) =>
            m_Session.PublishDecision(seat, (int)ChinchiroDecisionType.Bet, new long[] { bet });

        public async UniTask<int> ConsumeBetAsync(int seat, CancellationToken token) =>
            (int)(await m_Session.ConsumeDecisionAsync(seat, (int)ChinchiroDecisionType.Bet, token))[0];

        public void PublishDice(int seat, int attempt, int[] dice) =>
            m_Session.PublishDecision(seat, (int)ChinchiroDecisionType.DiceResult,
                new long[] { attempt, dice[0], dice[1], dice[2] });

        public async UniTask<int[]> ConsumeDiceAsync(int seat, CancellationToken token)
        {
            long[] payload = await m_Session.ConsumeDecisionAsync(seat, (int)ChinchiroDecisionType.DiceResult, token);
            return new[] { (int)payload[1], (int)payload[2], (int)payload[3] };
        }

        public void PublishReplayVote(int seat, bool replay) =>
            m_Session.PublishDecision(seat, (int)ChinchiroDecisionType.ReplayVote, new long[] { replay ? 1 : 0 });

        public async UniTask<bool> ConsumeReplayVoteAsync(int seat, CancellationToken token) =>
            (await m_Session.ConsumeDecisionAsync(seat, (int)ChinchiroDecisionType.ReplayVote, token))[0] == 1;

        // ================= 入力（自席の入力をホストへ届ける） =================

        /// <summary>自席の入力値を提出する。ホスト自身なら直接Publish、ゲストならCommand送信</summary>
        public void SubmitMyInput(ChinchiroDecisionType type, long[] payload)
        {
            int seat = LocalSeatIndex;
            if (seat < 0) return;

            if (m_Session.DetachedAuthorityEnabled)
                m_Session.SubmitDetachedInput(seat, (int)type, payload);
            else if (RunsLocalAuthority)
                m_Session.PublishDecision(seat, (int)type, payload);
            else
                m_Session.CmdSubmitInput(seat, (int)type, payload);
        }

        public void PrepareMyInput(ChinchiroDecisionType type)
        {
            if (m_Session != null && m_Session.DetachedAuthorityEnabled && LocalSeatIndex >= 0)
                m_Session.PrepareDetachedInput(LocalSeatIndex, (int)type);
        }

        /// <summary>[ホスト専用] リモート席の入力を待つ。null＝切断/タイムアウト（呼び出し側がNPC代行）</summary>
        public UniTask<long[]> ServerAwaitRemoteAsync(int seat, ChinchiroDecisionType type, CancellationToken token) =>
            m_Session.ServerAwaitRemoteInputAsync(seat, (int)type, token);

        // ================= ダイスストリーム =================

        public void ServerBeginDiceStream()
        {
            if (m_View != null && m_View.NetworkStreamTransforms != null)
                m_Session.ServerBeginTransformStream(DiceStreamId, m_View.NetworkStreamTransforms);
        }

        public void ServerEndDiceStream() => m_Session.ServerEndTransformStream(DiceStreamId);
    }
}

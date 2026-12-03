using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Mirror;
using UnityEngine;

namespace SpaceCasino.Network
{
    /// <summary>プレイカードの決定種別</summary>
    public enum PlayCardDecisionType
    {
        GameSelect = 1,
        RoundSetup = 2,
        ChipReport = 3,
        DeckOrder = 4,
        PokerAction = 5,
        BaccaratBet = 6,
        BlackjackAction = 7,
        ReplayVote = 8,
    }

    /// <summary>
    /// PlayCardCtrl と CasinoTableSession の橋渡し。
    /// ゲーム側は本クラスの型付きAPIだけを使用して決定値を同期する。
    /// </summary>
    public class PlayCardNetworkBridge : MonoBehaviour
    {
        [SerializeField] CasinoTableSession m_Session;
        [SerializeField] PlayCardCtrl m_PlayCard;

        public CasinoTableSession Session => m_Session;
        public bool IsNetworkRound => m_Session != null && m_Session.IsNetworkTable && m_Session.RoundInProgress;
        public bool IsNetworkTable => m_Session != null && m_Session.IsNetworkTable;
        public bool RunsLocalAuthority => NetworkServer.active && m_Session != null && !m_Session.DetachedAuthorityEnabled;
        public int LocalSeatIndex => m_Session != null ? m_Session.LocalSeatIndex : -1;
        // ゲーム種別・NPC数はNetworkIdentityを持つCasinoTableSession側のSyncVarを参照する
        public PlayCardCtrl.PlayCardType SelectedGameType =>
            m_Session != null ? (PlayCardCtrl.PlayCardType)m_Session.SubGameType : PlayCardCtrl.PlayCardType.FirstMenu;
        public int SelectedNpcCount => m_Session != null ? m_Session.SubGameParam : 0;
        public bool IsBlackjackSelected => SelectedGameType == PlayCardCtrl.PlayCardType.Blackjack;

        void Awake()
        {
            if (m_Session == null) TryGetComponent(out m_Session);
            if (m_PlayCard == null) TryGetComponent(out m_PlayCard);
            if (m_Session != null && m_PlayCard != null)
                m_Session.RegisterDetachedAuthority(m_PlayCard.RunDetachedCardAuthorityAsync);
            if (m_Session != null)
                m_Session.OnSubGameSubmittedServer += OnServerSubGameSubmitted;
        }

        void OnDestroy()
        {
            if (m_Session != null)
                m_Session.OnSubGameSubmittedServer -= OnServerSubGameSubmitted;
        }

        // ゲスト卓オーナーの選択提出をサーバーが受理したとき、ホスト側で決定配信＋ラウンド開始を行う
        void OnServerSubGameSubmitted(int gameType, int npcCount)
        {
            ServerAfterGameSelect((PlayCardCtrl.PlayCardType)gameType, npcCount);
        }

        /// <summary>着席を要求し、ホストの可否判定が返るまで待つ。断られた場合は理由が返る。</summary>
        public async UniTask<TableSeatClaimResult> TryClaimSeatAsync(CancellationToken token)
        {
            if (m_Session == null) return TableSeatClaimResult.Unavailable;

            // ⚠️ ブラックジャックが選ばれている卓へは途中参加できない。
            //    ここで RoundInProgress を返してはいけない。あの文言は
            //    「次のラウンドからご参加ください」と案内するが、ブラックジャック卓は
            //    ラウンド単位ではなく卓が閉じるまで開かないため、実行しても通らない
            //    行動を指示することになる。汎用の「使用中」で返す。
            if (IsBlackjackSelected) return TableSeatClaimResult.Unavailable;

            TableSeatClaimResult result = await m_Session.RequestSeatAsync(token);
            if (result != TableSeatClaimResult.Seated) return result;

            // ⚠️ 要求の往復中に卓オーナーがブラックジャックを選んでいることがある。
            //    席が取れた後にもう一度見て、取れていたら必ず席を返すこと。返さないと
            //    遊べない卓に自分の席だけが残り、「同時にアクティブな卓は1卓」の制約で
            //    以降どの卓にも着席できなくなる。
            if (IsBlackjackSelected)
            {
                LeaveSeat();
                return TableSeatClaimResult.Unavailable;
            }

            return TableSeatClaimResult.Seated;
        }

        public void LeaveSeat()
        {
            if (m_Session != null) m_Session.InvalidateDetachedInputRequests();
            if (m_Session != null && m_Session.LocalSeatIndex >= 0)
                m_Session.CmdLeaveSeat();
        }

        /// <summary>
        /// 卓オーナーのゲーム選択を提出する。ホスト以外が卓オーナーでもSession経由のCommandで受け付ける。
        /// </summary>
        public void SubmitGameSelect(PlayCardCtrl.PlayCardType gameType, int npcCount)
        {
            if (m_Session == null) return;

            if (NetworkServer.active)
            {
                m_Session.ServerSetSubGame((int)gameType, npcCount);
                ServerAfterGameSelect(gameType, npcCount);
            }
            else
            {
                // ゲスト卓オーナー: SessionのCommand経由で提出（サーバー側でOnSubGameSubmittedServerが発火）
                m_Session.CmdSubmitSubGame((int)gameType, npcCount);
            }
        }

        // [ホスト] ゲーム選択確定後: 決定を全員へ配信し、即ラウンドを開始する
        void ServerAfterGameSelect(PlayCardCtrl.PlayCardType gameType, int npcCount)
        {
            if (!NetworkServer.active || m_Session == null) return;

            // ⚠️ ホスト自身がこの卓に着席していないと、進行を回す PlayCardCtrl のフローが
            //    どこにも走っていない（PlayCard の進行はローカルのインタラクトから始まる）。
            //    ここでラウンドを立てると、ゲストは RoundSetup を永久に待たされ、卓は
            //    RoundInProgress を抱えたまま塞がる。さらに待ちきれず離席されると席が
            //    NpcTakenOver で埋まり、その卓は二度と使えなくなる。
            //    着席の時点で断っている（CasinoTableSession.ServerTryTakeSeat）ので通常は
            //    ここへ来ないが、ラウンド開始は取り返しがつかないので最後の砦として残す。
            if (!m_Session.DetachedAuthorityEnabled && m_Session.LocalSeatIndex < 0)
            {
                Debug.LogWarning(
                    "[PlayCardNetworkBridge] ホストが着席していない卓のゲーム選択は受理しません（進行を回せないため）");
                m_Session.ServerSetSubGame((int)PlayCardCtrl.PlayCardType.FirstMenu, 0);
                return;
            }

            if (!m_Session.RoundInProgress)
                m_Session.ServerBeginRound();
            m_Session.PublishDecision(-1, (int)PlayCardDecisionType.GameSelect,
                new long[] { (long)gameType, npcCount });
        }

        public UniTask<long[]> ConsumeGameSelectAsync(CancellationToken token) =>
            m_Session.ConsumeDecisionAsync(-1, (int)PlayCardDecisionType.GameSelect, token);

        /// <summary>[ホスト] 卓の終了時にゲーム選択とブラックジャックロックを解除する。</summary>
        public void ServerClearGameSelection()
        {
            if (m_Session != null && NetworkServer.active)
                m_Session.ServerSetSubGame((int)PlayCardCtrl.PlayCardType.FirstMenu, 0);
        }

        public void PublishRoundSetup(long[] payload) =>
            m_Session.PublishDecision(-1, (int)PlayCardDecisionType.RoundSetup, payload);

        public UniTask<long[]> ConsumeRoundSetupAsync(CancellationToken token) =>
            m_Session.ConsumeDecisionAsync(-1, (int)PlayCardDecisionType.RoundSetup, token);

        public void PublishChipReport(int seat, long chips) =>
            m_Session.PublishDecision(seat, (int)PlayCardDecisionType.ChipReport, new[] { chips });

        public async UniTask<long> ConsumeChipReportAsync(int seat, CancellationToken token) =>
            (await m_Session.ConsumeDecisionAsync(seat, (int)PlayCardDecisionType.ChipReport, token))[0];

        public void PublishPokerAction(int seat, long[] payload) =>
            m_Session.PublishDecision(seat, (int)PlayCardDecisionType.PokerAction, payload);

        public UniTask<long[]> ConsumePokerActionAsync(int seat, CancellationToken token) =>
            m_Session.ConsumeDecisionAsync(seat, (int)PlayCardDecisionType.PokerAction, token);

        public void PublishBaccaratBet(int seat, long[] payload) =>
            m_Session.PublishDecision(seat, (int)PlayCardDecisionType.BaccaratBet, payload);

        public UniTask<long[]> ConsumeBaccaratBetAsync(int seat, CancellationToken token) =>
            m_Session.ConsumeDecisionAsync(seat, (int)PlayCardDecisionType.BaccaratBet, token);

        public void PublishBlackjackAction(int seat, long[] payload) =>
            m_Session.PublishDecision(seat, (int)PlayCardDecisionType.BlackjackAction, payload);

        public UniTask<long[]> ConsumeBlackjackActionAsync(int seat, CancellationToken token) =>
            m_Session.ConsumeDecisionAsync(seat, (int)PlayCardDecisionType.BlackjackAction, token);

        public void PublishReplayVote(int seat, bool replay) =>
            m_Session.PublishDecision(seat, (int)PlayCardDecisionType.ReplayVote, new long[] { replay ? 1 : 0 });

        public async UniTask<bool> ConsumeReplayVoteAsync(int seat, CancellationToken token) =>
            (await m_Session.ConsumeDecisionAsync(seat, (int)PlayCardDecisionType.ReplayVote, token))[0] == 1;

        /// <summary>自席の入力をホストへ提出する。</summary>
        public void SubmitMyInput(PlayCardDecisionType type, long[] payload)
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

        public void PrepareMyInput(PlayCardDecisionType type)
        {
            if (m_Session != null && m_Session.DetachedAuthorityEnabled && LocalSeatIndex >= 0)
                m_Session.PrepareDetachedInput(LocalSeatIndex, (int)type);
        }

        /// <summary>[ホスト] リモート席の入力を待つ。nullは切断またはタイムアウト。</summary>
        public UniTask<long[]> ServerAwaitRemoteAsync(int seat, PlayCardDecisionType type, CancellationToken token) =>
            m_Session.ServerAwaitRemoteInputAsync(seat, (int)type, token);

        /// <summary>[ホスト] 山札の並びを生成して配信する。</summary>
        public void ServerPublishDeckOrder(int cardCount)
        {
            var order = new long[cardCount];
            for (int i = 0; i < cardCount; i++) order[i] = i;
            for (int i = cardCount - 1; i > 0; i--)
            {
                int j = UnityEngine.Random.Range(0, i + 1);
                (order[i], order[j]) = (order[j], order[i]);
            }
            m_Session.PublishDecision(-1, (int)PlayCardDecisionType.DeckOrder, order);
        }

        public async UniTask<int[]> ConsumeDeckOrderAsync(CancellationToken token)
        {
            long[] payload = await m_Session.ConsumeDecisionAsync(
                -1, (int)PlayCardDecisionType.DeckOrder, token);
            var order = new int[payload.Length];
            for (int i = 0; i < payload.Length; i++) order[i] = (int)payload[i];
            return order;
        }
    }
}

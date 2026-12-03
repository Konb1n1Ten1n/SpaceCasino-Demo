using System;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using SpaceCasino.Network;
using UnityEngine;

public sealed partial class ChinchiroCtrl
{
    /// <summary>画面とローカル残高を操作せず、各卓の物理と決定をサーバーで進める。</summary>
    public async UniTask RunDetachedChinchiroAuthorityAsync(CancellationToken token)
    {
        var session = m_NetworkBridge.Session;
        session.ServerBeginRound();
        bool replay;
        try
        {
            do
            {
                m_NetworkBridge.ServerBeginDiceStream();
                await m_View.PrepareNextRoundAsync(token);
                await m_View.PlayOpeningDiceSequenceAsync(token);
                m_NetworkBridge.ServerEndDiceStream();

                var inputs = new CasinoAuthorityInputs(session);
                int[] seats = Enumerable.Range(0, GetFrontRowSeatCount()).ToArray();
                for (int i = seats.Length - 1; i > 0; i--)
                {
                    int other = UnityEngine.Random.Range(0, i + 1);
                    (seats[i], seats[other]) = (seats[other], seats[i]);
                }
                var npcs = new NPCCharaSO[NpcCount];
                var setup = new long[ParticipantCount * 2 + NpcCount + 1];
                for (int i = 0; i < ParticipantCount; i++) setup[i] = seats[i];
                for (int i = 0; i < NpcCount; i++)
                {
                    npcs[i] = GetRandomNpcData();
                    setup[ParticipantCount + i] = FindNpcDataIndex(npcs[i]);
                }
                setup[ParticipantCount + NpcCount] = UnityEngine.Random.Range(0, int.MaxValue);
                for (int i = 0; i < ParticipantCount; i++)
                    setup[ParticipantCount + NpcCount + 1 + i] = (long)session.GetSeat(i).Occupant;
                var reports = inputs.OpenAll((int)ChinchiroDecisionType.ChipReport, token);
                m_NetworkBridge.PublishRoundSetup(setup);
                await inputs.ReadChipsAsync(reports, (int)ChinchiroDecisionType.ChipReport);
                int npc = 0;
                var strengths = new NpcStrength[ParticipantCount];
                for (int i = 0; i < ParticipantCount; i++)
                {
                    if (inputs.Players[i]) continue;
                    var data = npcs[npc++];
                    inputs.Chips[i] = data != null ? data.InitialChips : 1000;
                    strengths[i] = data != null ? data.Strength : NpcStrength.Normal;
                }
                int dealer = UnityEngine.Random.Range(0, ParticipantCount);
                m_NetworkBridge.PublishDealer(dealer);
                int[] bets = new int[ParticipantCount];
                int exposure = 0;
                int[] children = Enumerable.Range(0, ParticipantCount).Where(i => i != dealer).ToArray();
                for (int order = 0; order < children.Length; order++)
                {
                    int child = children[order];
                    int share = inputs.Players.Count(value => value) >= 2
                        ? Mathf.Max(1, children.Skip(order).Count(i => inputs.Chips[i] >= MaximumMultiplier)) : 1;
                    int max = Mathf.Min(inputs.Chips[child] / MaximumMultiplier,
                        Mathf.Max(0, (inputs.Chips[dealer] - exposure) / share / MaximumMultiplier));
                    if (max <= 0) continue;
                    long[] input = inputs.Players[child]
                        ? await m_NetworkBridge.ServerAwaitRemoteAsync(child, ChinchiroDecisionType.Bet, token) : null;
                    int bet = input != null && input.Length == 1
                        ? (int)Math.Min(Math.Max(input[0], 0), max) : ComputeNpcBet(strengths[child], max);
                    bets[child] = bet;
                    exposure += bet * MaximumMultiplier;
                    m_NetworkBridge.PublishBet(child, bet);
                }
                var dealerHand = await RollDetachedSeatAsync(inputs, dealer, token);
                if (!dealerHand.IsDealerImmediate)
                    foreach (int child in children)
                        if (bets[child] > 0) await RollDetachedSeatAsync(inputs, child, token);
                replay = await inputs.ReadReplayAsync((int)ChinchiroDecisionType.ReplayVote, token);
                session.ServerClearTakenOverSeats();
            } while (replay && session.HasAnySeatedPlayer);
        }
        finally
        {
            m_NetworkBridge.ServerEndDiceStream();
            m_View.ResetDicePresentation();
        }
    }

    async UniTask<ChinchiroHand> RollDetachedSeatAsync(CasinoAuthorityInputs inputs, int seat, CancellationToken token)
    {
        ChinchiroHand hand = default;
        for (int attempt = 1; attempt <= MaximumRollAttempts; attempt++)
        {
            if (inputs.Players[seat])
                await m_NetworkBridge.ServerAwaitRemoteAsync(seat, ChinchiroDecisionType.RollStart, token);
            else
                await UniTask.Delay(TimeSpan.FromSeconds(Mathf.Max(m_NpcThinkSeconds, m_NpcControlWindowSeconds)), cancellationToken: token);
            m_NetworkBridge.ServerBeginDiceStream();
            int[] dice;
            try { dice = await m_View.PlayDiceRollAsync(seat, attempt, token); }
            finally { m_NetworkBridge.ServerEndDiceStream(); }
            if (dice.Length != 3) dice = RollDice();
            m_NetworkBridge.PublishDice(seat, attempt, dice);
            hand = ChinchiroHandEvaluator.Evaluate(dice);
            // 結果カメラが表示中のダイスを、次の席の物理処理で動かさない。
            await UniTask.Delay(TimeSpan.FromSeconds(m_ResultCameraPerDiceDisplaySeconds * 3f + m_ResultCameraDuration * 4f),
                cancellationToken: token);
            if (hand.IsResolved) break;
        }
        return hand;
    }
}

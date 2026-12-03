using System;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using SpaceCasino.Network;
using UnityEngine;

public partial class PlayCardCtrl
{
    bool m_LocalTableInteractionActive;
    CancellationTokenSource m_LocalCardFlowCts;
    CancellationToken m_LocalCardFlowToken;
    CancellationToken m_LocalCardInputToken;
    string m_NetworkInputPhase;

    CancellationToken CardInputToken => m_LocalCardInputToken.CanBeCanceled ? m_LocalCardInputToken : TutorialCardToken;
    UniTask CardInputAwait(UniTask task) => task.AttachExternalCancellation(CardInputToken);
    UniTask<T> CardInputAwait<T>(UniTask<T> task) => task.AttachExternalCancellation(CardInputToken);
    UniTask CardInputAwait(System.Threading.Tasks.Task task) => task.AsUniTask().AttachExternalCancellation(CardInputToken);
    UniTask<T> CardInputAwait<T>(System.Threading.Tasks.Task<T> task) => task.AsUniTask().AttachExternalCancellation(CardInputToken);

    async UniTask CollectDetachedCardInputAsync<T>(SpaceCasino.Network.PlayCardDecisionType type,
        Func<UniTask<T>> collect, Func<T, long[]> encode, CancellationToken token)
    {
        try
        {
            await m_NetworkBridge.Session.CollectDetachedLocalInputAsync(m_NetworkBridge.LocalSeatIndex,
                (int)type, (int)type, async inputToken =>
                {
                    m_LocalCardInputToken = inputToken;
                    return await collect();
                }, encode, token);
        }
        finally
        {
            m_LocalCardInputToken = default;
            ClearLocalCardInputHandlers();
            StopTextInputCapture();
            var ui = CameraManager.Instance?.ModelUICameraCtrl?.PlayCard;
            if (ui != null)
            {
                ui.SharedUI.InputNumParent.gameObject.SetActive(false);
                RestorePokerBettingShortcutLabels(ui.PokerGroup);
                var baccarat = ui.BaccaratGroup;
                foreach (var button in new[] { baccarat.BettingPlayer.gameObject, baccarat.BettingBanker.gameObject,
                    baccarat.BettingTie.gameObject, baccarat.PlayerPair.gameObject, baccarat.BakerPair.gameObject,
                    baccarat.BetConfirmObj != null ? baccarat.BetConfirmObj.gameObject : null })
                    if (button != null) ClearButtonAction(button, UnityEngine.EventSystems.EventTriggerType.PointerClick);
            }
        }
    }

    UnityEngine.Events.UnityAction<UnityEngine.EventSystems.BaseEventData> LocalCardAction(
        Func<UnityEngine.EventSystems.BaseEventData, UniTask> action) =>
        data => RunLocalCardActionAsync(action, data).Forget();

    async UniTask RunLocalCardActionAsync(Func<UnityEngine.EventSystems.BaseEventData, UniTask> action,
        UnityEngine.EventSystems.BaseEventData data)
    {
        var token = CardInputToken;
        if (token.IsCancellationRequested) return;
        try { await action(data); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    void BeginLocalCardFlow()
    {
        m_LocalCardFlowCts?.Cancel();
        m_LocalCardFlowCts?.Dispose();
        m_LocalCardFlowCts = CancellationTokenSource.CreateLinkedTokenSource(destroyCancellationToken);
        m_LocalCardFlowToken = m_LocalCardFlowCts.Token;
    }

    void ClearLocalCardInputHandlers()
    {
        var ui = CameraManager.Instance?.ModelUICameraCtrl?.PlayCard;
        if (ui == null) return;
        var menu = ui.PlayingCard_FirstMenuGroup;
        ClearButtonAction(menu.PorkerPanelSet.gameObject);
        ClearButtonAction(menu.BaccaratPanelSet.gameObject);
        ClearButtonAction(menu.BlackjackPanelSet.gameObject);
        foreach (var panel in new[] { ui.PokerGroup.FoldPanel, ui.PokerGroup.CheckPanel,
            ui.PokerGroup.BetPanel, ui.PokerGroup.CallPanel, ui.PokerGroup.RaisePanel, ui.SharedUI.DecisionButton })
            ClearButtonAction(panel, UnityEngine.EventSystems.EventTriggerType.PointerClick);
    }
    /// <summary>共有UIやローカル残高に触れず、卓の決定だけをサーバーで生成する。</summary>
    public async UniTask RunDetachedCardAuthorityAsync(CancellationToken token)
    {
        var session = m_NetworkBridge.Session;
        await UniTask.WaitUntil(() => session.SubGameType != (int)PlayCardType.FirstMenu, cancellationToken: token);
        if (session.SubGameType == (int)PlayCardType.Blackjack)
        {
            await UniTask.WaitUntil(() => !session.HasAnySeatedPlayer, cancellationToken: token);
            return;
        }

        bool replay;
        do
        {
            var inputs = new CasinoAuthorityInputs(session);
            var slots = new PlayerSlot[session.SeatCount];
            var setup = new long[1 + slots.Length * 3];
            setup[0] = slots.Length;
            for (int i = 0; i < slots.Length; i++)
            {
                var strength = inputs.Players[i] ? NpcStrength.Normal : (NpcStrength)UnityEngine.Random.Range(0, 5);
                slots[i] = new PlayerSlot { chips = 1000, npcInitialChips = 1000, npcStrength = strength };
                setup[1 + i] = (long)session.GetSeat(i).Occupant;
                setup[1 + slots.Length + i] = (long)strength;
                setup[1 + slots.Length * 2 + i] = i;
            }
            var chipReports = inputs.OpenAll((int)PlayCardDecisionType.ChipReport, token);
            m_NetworkBridge.PublishRoundSetup(setup);
            await inputs.ReadChipsAsync(chipReports, (int)PlayCardDecisionType.ChipReport);
            for (int i = 0; i < slots.Length; i++)
                if (inputs.Players[i]) slots[i].chips = inputs.Chips[i];

            int cards = m_CardPrefabs.Count(p => p != null && p.name.IndexOf("Joker", StringComparison.OrdinalIgnoreCase) < 0);
            m_NetworkBridge.ServerPublishDeckOrder(cards);
            if (session.SubGameType == (int)PlayCardType.Poker)
                await RunDetachedPokerBetsAsync(inputs, slots, token);
            else
                await RunDetachedBaccaratBetsAsync(inputs, slots, token);

            replay = await inputs.ReadReplayAsync((int)PlayCardDecisionType.ReplayVote, token);
            session.ServerClearTakenOverSeats();
        } while (replay && session.HasAnySeatedPlayer);
    }

    async UniTask RunDetachedPokerBetsAsync(CasinoAuthorityInputs inputs, PlayerSlot[] slots, CancellationToken token)
    {
        bool[] folded = new bool[slots.Length];
        for (int street = 0; street < 4; street++)
        {
            int currentBet = 0;
            int[] bets = new int[slots.Length];
            bool[] acted = new bool[slots.Length];
            if (street == 0 && slots.Length >= 2)
            {
                bets[0] = Mathf.Clamp(m_SmallBlindAmount, 0, slots[0].chips);
                bets[1] = Mathf.Clamp(m_BigBlindAmount, 0, slots[1].chips);
                slots[0].chips -= bets[0];
                slots[1].chips -= bets[1];
                currentBet = bets[1];
            }
            for (int i = 0; i < slots.Length; i++)
                acted[i] = !folded[i] && slots[i].chips <= 0;
            while (true)
            {
                bool done = true;
                for (int i = 0; i < slots.Length; i++)
                {
                    if (folded[i] || (acted[i] && (slots[i].chips <= 0 || bets[i] == currentBet))) continue;
                    done = false;
                    acted[i] = true;
                    long[] action = inputs.Players[i]
                        ? await m_NetworkBridge.ServerAwaitRemoteAsync(i, PlayCardDecisionType.PokerAction, token)
                        : null;
                    if (action == null || action.Length != 2 || action[0] < 0 || action[0] > (int)BettingAction.Raise)
                        action = BuildNpcPokerActionPayload(slots[i], currentBet == 0);
                    var kind = (BettingAction)action[0];
                    int amount = (int)Math.Min(Math.Max(action[1], 0), int.MaxValue);
                    if (kind == BettingAction.Raise)
                        amount = (int)Math.Min(amount, (long)int.MaxValue - currentBet + bets[i]);
                    m_NetworkBridge.PublishPokerAction(i, new long[] { (long)kind, amount });
                    switch (kind)
                    {
                        case BettingAction.Fold:
                            folded[i] = true;
                            if (folded.Count(value => !value) == 1) return;
                            break;
                        case BettingAction.Bet:
                            if (slots[i].chips <= 0) break;
                            bets[i] = Mathf.Clamp(amount, 1, slots[i].chips);
                            slots[i].chips -= bets[i];
                            currentBet = bets[i];
                            for (int j = 0; j < acted.Length; j++) if (j != i) acted[j] = false;
                            break;
                        case BettingAction.Call:
                            int call = Mathf.Min(currentBet - bets[i], slots[i].chips);
                            slots[i].chips -= call;
                            bets[i] += call;
                            break;
                        case BettingAction.Raise:
                            if (slots[i].chips <= 0) break;
                            int total = (int)Math.Min((long)currentBet - bets[i] + Math.Max(1, amount), slots[i].chips);
                            slots[i].chips -= total;
                            bets[i] += total;
                            currentBet = bets[i];
                            for (int j = 0; j < acted.Length; j++) if (j != i) acted[j] = false;
                            break;
                    }
                }
                if (done) break;
            }
            if (folded.Count(value => !value) <= 1) break;
        }
    }

    async UniTask RunDetachedBaccaratBetsAsync(CasinoAuthorityInputs inputs, PlayerSlot[] slots, CancellationToken token)
    {
        for (int i = 0; i < slots.Length; i++)
        {
            long[] bet = inputs.Players[i]
                ? await m_NetworkBridge.ServerAwaitRemoteAsync(i, PlayCardDecisionType.BaccaratBet, token)
                : null;
            if (bet == null) bet = CreateNpcBaccaratBetPayload(slots[i]);
            int remaining = slots[i].chips;
            var accepted = new long[5];
            for (int j = 0; j < accepted.Length; j++)
                accepted[j] = ReadBaccaratBet(bet, j, ref remaining);
            m_NetworkBridge.PublishBaccaratBet(i, accepted);
        }
    }
}

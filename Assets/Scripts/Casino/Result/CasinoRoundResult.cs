using TextImport;

namespace SpaceCasino.Casino.Result
{
    public enum CasinoGameKind { Roulette, Slot, Chinchiro, Poker, Baccarat, Blackjack }
    public enum CasinoResultReason { RoulettePocket, SlotLines, ChinchiroHands, PokerFold, PokerShowdown, BaccaratTotals, BlackjackTotals, BlackjackSplit, BlackjackSurrender }
    [System.Flags]
    public enum BaccaratWinningBet { None = 0, Player = 1, Banker = 2, Tie = 4, PlayerPair = 8, BankerPair = 16 }

    /// <summary>精算済みの値だけを保持する表示用スナップショット。チップの加減算は行わない。</summary>
    public readonly struct CasinoRoundResult
    {
        public readonly CasinoGameKind Game;
        public readonly CasinoResultOutcome Outcome;
        public readonly long NetDelta;
        public readonly long BalanceAfter;
        public readonly long Wagered;
        public readonly long Returned;
        public readonly CasinoResultReason Reason;
        public readonly int PrimaryValue;
        public readonly int SecondaryValue;
        public readonly ChinchiroHand DealerHand;
        public readonly ChinchiroHand LocalHand;
        public readonly bool LocalRolled;
        public readonly bool LocalIsDealer;
        public readonly bool BetForfeited;
        public readonly BaccaratWinningBet WinningBaccaratBets;
        public readonly BaccaratWinningBet PushedBaccaratBets;
        public readonly BaccaratWinningBet LosingBaccaratBets;

        public CasinoRoundResult(CasinoGameKind game, CasinoResultOutcome outcome, long netDelta,
            long balanceAfter, long wagered, long returned, CasinoResultReason reason,
            int primaryValue = 0, int secondaryValue = 0, ChinchiroHand dealerHand = default,
            ChinchiroHand localHand = default, bool localRolled = true, bool localIsDealer = false,
            bool betForfeited = false, BaccaratWinningBet winningBaccaratBets = BaccaratWinningBet.None,
            BaccaratWinningBet pushedBaccaratBets = BaccaratWinningBet.None,
            BaccaratWinningBet losingBaccaratBets = BaccaratWinningBet.None)
        {
            Game = game; Outcome = outcome; NetDelta = netDelta; BalanceAfter = balanceAfter;
            Wagered = wagered; Returned = returned; Reason = reason;
            PrimaryValue = primaryValue; SecondaryValue = secondaryValue;
            DealerHand = dealerHand; LocalHand = localHand; LocalRolled = localRolled;
            LocalIsDealer = localIsDealer; BetForfeited = betForfeited;
            WinningBaccaratBets = winningBaccaratBets;
            PushedBaccaratBets = pushedBaccaratBets;
            LosingBaccaratBets = losingBaccaratBets;
        }

        public static CasinoRoundResult FromSettlement(CasinoGameKind game, CasinoResultOutcome outcome,
            long wagered, long returned, long balanceAfter, CasinoResultReason reason,
            int primaryValue = 0, int secondaryValue = 0)
            => new CasinoRoundResult(game, outcome, returned - wagered, balanceAfter, wagered, returned,
                reason, primaryValue, secondaryValue);

        public string SignedDelta => (NetDelta > 0 ? "+" : NetDelta < 0 ? "−" : "±") + System.Math.Abs(NetDelta).ToString("N0") + " SC";

        public string Headline(LocalizationLanguage language)
        {
            bool chance = Game == CasinoGameKind.Roulette || Game == CasinoGameKind.Slot || Game == CasinoGameKind.Baccarat;
            return Outcome switch
            {
                CasinoResultOutcome.Win => chance ? Copy(language, "当たり", "HIT", "中奖", "ВЫИГРЫШ", "당첨") : Copy(language, "勝利", "WIN", "胜利", "ПОБЕДА", "승리"),
                CasinoResultOutcome.Lose => chance ? Copy(language, "はずれ", "MISS", "未中奖", "НЕ ПОВЕЗЛО", "미당첨") : Copy(language, "敗北", "LOSE", "失败", "ПОРАЖЕНИЕ", "패배"),
                _ => Copy(language, "引き分け", "DRAW", "平局", "НИЧЬЯ", "무승부")
            };
        }

        public static string Copy(LocalizationLanguage language, string jp, string en, string cn, string ru, string ko)
            => language switch { LocalizationLanguage.EN => en, LocalizationLanguage.CN => cn,
                LocalizationLanguage.RU => ru, LocalizationLanguage.KO => ko, _ => jp };
    }
}

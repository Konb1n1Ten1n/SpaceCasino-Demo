namespace SpaceCasino.Casino
{
    public static class OrbitRouletteRules
    {
        public const int MinimumStake = 2;
        public const int MaximumStake = 20;
        public const int PocketCount = 37;
        public const int LowBonusChance = 60;
        public const int MiddleBonusChance = 30;
        public const int HighBonusChance = 10;

        public static bool IsColorBet(BettingDividend bet) =>
            bet is BettingDividend.Red or BettingDividend.Black;

        public static bool IsAvailable(BettingDividend bet) =>
            (int)bet is >= 0 and < PocketCount || IsColorBet(bet);

        public static bool Covers(BettingDividend bet, int pocket) =>
            IsAvailable(bet) && pocket is >= 0 and < PocketCount &&
            RouletteCtrl.IsBetWin((BettingDividend)pocket, bet);

        public static bool CanSpin(BettingDividend bet, int stake, int balance) =>
            IsAvailable(bet) && stake is >= MinimumStake and <= MaximumStake && stake <= balance;

        public static int PayoutMultiplier(BettingDividend bet) => IsColorBet(bet) ? 2 : 36;

        public static (int low, int middle, int high) BonusAmounts(int stake) => (stake / 2, stake, stake * 3);

        public static bool TryResolveStake(ref int reserved, int balance, int grossPayout, out int settledBalance)
        {
            settledBalance = balance;
            int stake = reserved;
            reserved = 0;
            if (stake < MinimumStake || stake > balance) return false;
            settledBalance = (int)System.Math.Min(int.MaxValue, (long)balance - stake + grossPayout);
            return true;
        }

        public static (int payout, int bonus, bool highest) Settle(
            BettingDividend bet, int stake, int pocket, int bonusPocket, int bonusRoll)
        {
            if (!Covers(bet, pocket)) return default;
            int payout = stake * PayoutMultiplier(bet);
            if (pocket != bonusPocket || bonusPocket is < 1 or >= PocketCount) return (payout, 0, false);

            var (low, middle, high) = BonusAmounts(stake);
            if (bonusRoll < LowBonusChance) return (payout, low, false);
            if (bonusRoll < LowBonusChance + MiddleBonusChance) return (payout, middle, false);
            return (payout, high, true);
        }
    }
}

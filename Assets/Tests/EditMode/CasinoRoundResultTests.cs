using NUnit.Framework;
using SpaceCasino.Casino.Result;
using TextImport;

public sealed class CasinoRoundResultTests
{
    [TestCase(1000, 200, -800)]
    [TestCase(100, 200, 100)]
    [TestCase(100, 100, 0)]
    [TestCase(100, 0, -100)]
    public void WinningPocketKeepsOutcomeIndependentOfNet(long wagered, long returned, long expected)
    {
        var result = CasinoRoundResult.FromSettlement(CasinoGameKind.Roulette, CasinoResultOutcome.Win,
            wagered, returned, 1234, CasinoResultReason.RoulettePocket, 12);
        Assert.That(result.NetDelta, Is.EqualTo(expected));
        Assert.That(result.Outcome, Is.EqualTo(CasinoResultOutcome.Win));
        Assert.That(result.Headline(LocalizationLanguage.JP), Is.EqualTo("当たり"));
        Assert.That(result.BalanceAfter, Is.EqualTo(1234));
    }

    [Test]
    public void ForfeitedBetStaysDrawWithNegativeNet()
    {
        var result = new CasinoRoundResult(CasinoGameKind.Chinchiro, CasinoResultOutcome.Draw,
            -100, 900, 100, 0, CasinoResultReason.ChinchiroHands, betForfeited: true);
        Assert.That(result.Headline(LocalizationLanguage.JP), Is.EqualTo("引き分け"));
        Assert.That(result.SignedDelta, Does.StartWith("−100"));
        Assert.That(result.BetForfeited, Is.True);
    }

    [Test]
    public void InsuranceAndSplitUseWholeRoundSettlement()
    {
        // 本賭け100・スプリット100・保険50、手札返却100・保険返却150。
        var result = CasinoRoundResult.FromSettlement(CasinoGameKind.Blackjack, CasinoResultOutcome.Draw,
            250, 250, 1000, CasinoResultReason.BlackjackSplit, 18, 22);
        Assert.That(result.NetDelta, Is.Zero);
        Assert.That(result.SignedDelta, Does.StartWith("±0"));
    }

    [Test]
    public void PokerBlindSnapshotIncludesFoldLoss()
    {
        const long chipsBeforeBlinds = 1000;
        const long chipsAfterFold = 980;
        var result = new CasinoRoundResult(CasinoGameKind.Poker, CasinoResultOutcome.Lose,
            chipsAfterFold - chipsBeforeBlinds, chipsAfterFold, 20, 0, CasinoResultReason.PokerFold);
        Assert.That(result.NetDelta, Is.EqualTo(-20));
    }

    [Test]
    public void EveryLanguageHasOutcomeLabels()
    {
        foreach (LocalizationLanguage language in System.Enum.GetValues(typeof(LocalizationLanguage)))
        foreach (CasinoResultOutcome outcome in System.Enum.GetValues(typeof(CasinoResultOutcome)))
            Assert.That(new CasinoRoundResult(CasinoGameKind.Slot, outcome, 0, 0, 0, 0,
                CasinoResultReason.SlotLines).Headline(language), Is.Not.Empty);
    }
}

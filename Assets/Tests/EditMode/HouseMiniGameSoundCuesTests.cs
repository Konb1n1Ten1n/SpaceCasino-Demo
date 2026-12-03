using NUnit.Framework;
using SpaceCasino.House;

public sealed class HouseMiniGameSoundCuesTests
{
    [Test]
    public void 決闘の初回表示と同じ結果の再描画では鳴らさない()
    {
        var cues = new DuelCrownSoundCues();
        var state = new DuelCrownState { Phase = DuelCrownPhase.Reveal, Revision = 4, Viewer = 0, RoundWinner = 0 };
        Assert.IsEmpty(cues.Advance(state));
        Assert.IsEmpty(cues.Advance(state));
        state.Phase = DuelCrownPhase.Selecting; state.Revision++;
        CollectionAssert.AreEqual(new[] { SeType.PlayCardBlackjackDealCard }, cues.Advance(state));
        Assert.IsEmpty(cues.Advance(state));
        state.Phase = DuelCrownPhase.Result; state.Revision++; state.Winner = 0;
        CollectionAssert.AreEqual(new[] { SeType.PlayCardBlackjackHoleCardReveal, SeType.ArcadeVictory }, cues.Advance(state));
        Assert.IsEmpty(cues.Advance(state));
    }

    [TestCase(0, 1, SeType.ArcadeRoundLose)]
    [TestCase(1, 1, SeType.ArcadeRoundWin)]
    [TestCase(-1, 1, SeType.ArcadeDraw)]
    [TestCase(0, -1, SeType.ArcadeDraw)]
    public void 決闘の勝敗音は閲覧者の席に合わせる(int viewer, int winner, SeType expected)
    {
        var cues = new DuelCrownSoundCues();
        cues.Advance(new DuelCrownState { Phase = DuelCrownPhase.Selecting });
        CollectionAssert.AreEqual(new[] { SeType.PlayCardBlackjackHoleCardReveal, expected },
            cues.Advance(new DuelCrownState { Phase = DuelCrownPhase.Reveal, Revision = 1, Viewer = viewer, RoundWinner = winner }));
    }

    [Test]
    public void 不戦敗ではカード公開音を鳴らさない()
    {
        var cues = new DuelCrownSoundCues();
        cues.Advance(new DuelCrownState { Phase = DuelCrownPhase.Selecting });
        CollectionAssert.AreEqual(new[] { SeType.ArcadeDefeat }, cues.Advance(
            new DuelCrownState { Phase = DuelCrownPhase.Result, Revision = 1, Viewer = 0, Winner = 1, Forfeit = true }));
    }

    private static PioneerLogEntry Log(PioneerLogCode code, int amount = 10) => new() { Code = (int)code, Amount = amount };

    [Test]
    public void 開拓の対象選択や通信待ちの再描画では戦闘音を重ねない()
    {
        var cues = new GalaxyPioneerSoundCues();
        var state = new GalaxyPioneerState { Phase = (int)PioneerPhase.Battle, Floor = 1, Turn = 1,
            Log = new[] { Log(PioneerLogCode.FloorEnter) } };
        Assert.IsEmpty(cues.Advance(state));
        Assert.IsEmpty(cues.Advance(state));
        state.Turn = 2;
        state.Log = new[] { Log(PioneerLogCode.FloorEnter), Log(PioneerLogCode.MemberAttack), Log(PioneerLogCode.EnemyAttack) };
        CollectionAssert.AreEqual(new[] { SeType.ArcadeAttack, SeType.ArcadeDamage }, cues.Advance(state));
        Assert.IsEmpty(cues.Advance(state));
        state.MemberCommands = new[] { (int)PioneerCommand.Guard };
        Assert.IsEmpty(cues.Advance(state));
    }

    [Test]
    public void 開拓の前のターンの回復ログを新しい攻撃音へ混ぜない()
    {
        var cues = new GalaxyPioneerSoundCues();
        var state = new GalaxyPioneerState { Phase = (int)PioneerPhase.Battle, Floor = 1, Turn = 1,
            Log = new[] { Log(PioneerLogCode.MemberRest), Log(PioneerLogCode.EnemyAttack) } };
        cues.Advance(state);
        state.Turn++;
        state.Log = new[] { Log(PioneerLogCode.MemberRest), Log(PioneerLogCode.EnemyAttack), Log(PioneerLogCode.MemberSkill) };
        CollectionAssert.AreEqual(new[] { SeType.ArcadeSkill }, cues.Advance(state));
    }

    [Test]
    public void 同一内容の戦闘ログでもターンが進めば鳴らす()
    {
        var cues = new GalaxyPioneerSoundCues();
        var state = new GalaxyPioneerState { Phase = (int)PioneerPhase.Battle, Floor = 1, Turn = 1,
            Log = new[] { Log(PioneerLogCode.MemberGuard), Log(PioneerLogCode.EnemyAttack) } };
        cues.Advance(state);
        state.Turn++;
        CollectionAssert.AreEqual(new[] { SeType.ArcadeGuard, SeType.ArcadeDamage }, cues.Advance(state));
    }

    [Test]
    public void 強化の確定と帰還は一度ずつ鳴らし再募集は静かに戻る()
    {
        var cues = new GalaxyPioneerSoundCues();
        var state = new GalaxyPioneerState { Phase = (int)PioneerPhase.Upgrading, Floor = 1,
            MemberUpgradeStacks = new[] { 0 } };
        cues.Advance(state);
        state.MemberUpgradeStacks = new[] { 1 };
        CollectionAssert.AreEqual(new[] { SeType.ArcadeUpgrade }, cues.Advance(state));
        Assert.IsEmpty(cues.Advance(state));
        state.Phase = (int)PioneerPhase.Result; state.Cleared = true;
        CollectionAssert.AreEqual(new[] { SeType.ArcadeVictory }, cues.Advance(state));
        Assert.IsEmpty(cues.Advance(state));
        state.Phase = (int)PioneerPhase.Recruiting;
        Assert.IsEmpty(cues.Advance(state));
        state.Phase = (int)PioneerPhase.Battle;
        CollectionAssert.AreEqual(new[] { SeType.ArcadeStart }, cues.Advance(state));
    }
}

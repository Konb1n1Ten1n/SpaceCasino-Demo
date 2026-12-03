using System.Linq;
using NUnit.Framework;
using SpaceCasino.Casino;
using SpaceCasino.Network;
using SpaceCasino.Notice;
using UnityEditor.SceneManagement;
using UnityEngine;

public sealed class OrbitRouletteRulesTests
{
    [Test]
    public void LobbyVersionDistinguishesTheOldAndNewMultiplayerProtocol()
    {
        Assert.That(MultiplayerVersionGate.EvaluateJoin(Application.version),
            Is.EqualTo(MultiplayerVersionGate.MSG_VERSION_MISMATCH));
        Assert.That(GameNoticeService.CompareVersion(MultiplayerVersionGate.LobbyVersion, Application.version),
            Is.Not.Zero);
    }

    [Test]
    public void HomeSceneOrbitTablesUseDedicatedNetworkSessions()
    {
        var scene = EditorSceneManager.OpenPreviewScene("Assets/Scenes/HomeScene.unity");
        try
        {
            var roots = scene.GetRootGameObjects();
            var tables = roots.SelectMany(root => root.GetComponentsInChildren<OrbitRouletteTable>(true)).ToArray();
            var sessions = tables.Select(table => table.NetworkSession).ToArray();
            Assert.That(tables.Length, Is.EqualTo(4));
            Assert.That(sessions.All(session => session != null &&
                session.TryGetComponent<PlanetNetworkSync>(out _)), Is.True);
            Assert.That(sessions.Distinct().Count(), Is.EqualTo(tables.Length));

            var otherSessions = roots.SelectMany(root => root.GetComponentsInChildren<RouletteNetworkBridge>(true))
                .Select(bridge => bridge.Session)
                .Concat(roots.SelectMany(root => root.GetComponentsInChildren<ChinchiroNetworkBridge>(true))
                    .Select(bridge => bridge.Session))
                .Concat(roots.SelectMany(root => root.GetComponentsInChildren<PlayCardNetworkBridge>(true))
                    .Select(bridge => bridge.Session));
            Assert.That(sessions.Intersect(otherSessions), Is.Empty);
        }
        finally { EditorSceneManager.ClosePreviewScene(scene); }
    }

    [TestCase(BettingDividend.Black, 17, 2, true)]
    [TestCase(BettingDividend.Red, 1, 2, true)]
    [TestCase(BettingDividend.Red, 0, 2, false)]
    [TestCase(BettingDividend.Black, 0, 2, false)]
    [TestCase((BettingDividend)0, 0, 36, true)]
    public void BasicPayoutIncludesStake(BettingDividend bet, int pocket, int multiplier, bool hit)
    {
        var result = OrbitRouletteRules.Settle(bet, 2, pocket, 32, 99);
        Assert.That(result.payout, Is.EqualTo(hit ? multiplier * 2 : 0));
        Assert.That(result.bonus, Is.Zero);
    }

    [TestCase(0, 1, false)]
    [TestCase(59, 1, false)]
    [TestCase(60, 3, false)]
    [TestCase(89, 3, false)]
    [TestCase(90, 9, true)]
    [TestCase(99, 9, true)]
    public void BonusThresholdsRoundDownAndLeaveRegularPayoutIntact(int roll, int extra, bool highest)
    {
        var result = OrbitRouletteRules.Settle(BettingDividend.Black, 3, 17, 17, roll);
        Assert.That(result.payout, Is.EqualTo(6));
        Assert.That(result.bonus, Is.EqualTo(extra));
        Assert.That(result.highest, Is.EqualTo(highest));
    }

    [Test]
    public void SpecialPocketDoesNotPayAnUncoveredBet()
    {
        Assert.That(OrbitRouletteRules.Settle(BettingDividend.Red, 2, 17, 17, 99), Is.EqualTo((0, 0, false)));
        Assert.That(OrbitRouletteRules.Settle((BettingDividend)0, 2, 0, 0, 99), Is.EqualTo((72, 0, false)));
        Assert.That(OrbitRouletteRules.Settle((BettingDividend)17, 2, 17, 17, 99), Is.EqualTo((72, 6, true)));
    }

    [TestCase(1, 20, false)]
    [TestCase(2, 1, false)]
    [TestCase(2, 2, true)]
    [TestCase(20, 20, true)]
    [TestCase(21, 30, false)]
    public void OnlyValidStakesCanStart(int stake, int balance, bool allowed)
    {
        Assert.That(OrbitRouletteRules.CanSpin(BettingDividend.Black, stake, balance), Is.EqualTo(allowed));
        Assert.That(OrbitRouletteRules.CanSpin(BettingDividend.Even, stake, balance), Is.False);
    }

    [TestCase(100, 0, 98)]
    [TestCase(100, 78, 176)]
    [TestCase(int.MaxValue, 78, int.MaxValue)]
    public void ReservedStakeSettlesOnlyOnce(int balance, int grossPayout, int expected)
    {
        int reserved = 2;
        Assert.That(OrbitRouletteRules.TryResolveStake(ref reserved, balance, grossPayout, out int result), Is.True);
        Assert.That(result, Is.EqualTo(expected));
        Assert.That(OrbitRouletteRules.TryResolveStake(ref reserved, result, grossPayout, out int repeated), Is.False);
        Assert.That(repeated, Is.EqualTo(expected));
    }

    [TestCase(0, 100)]
    [TestCase(2, 1)]
    public void CancelledOrUnaffordableStakeDoesNotChangeBalance(int reserved, int balance)
    {
        Assert.That(OrbitRouletteRules.TryResolveStake(ref reserved, balance, 78, out int result), Is.False);
        Assert.That(reserved, Is.Zero);
        Assert.That(result, Is.EqualTo(balance));
    }
}

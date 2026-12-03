using System;
using System.Linq;
using System.Reflection;
using Mirror;
using NUnit.Framework;
using SpaceCasino.House;

public sealed class DuelCrownBattleTests
{
    private static DuelCrownBattle Start(int seed = 42, bool hidden = false)
    {
        var b = new DuelCrownBattle(seed);
        Assert.IsTrue(b.Join(101, "Alice"));
        Assert.IsTrue(b.Join(202, "Bob"));
        if (hidden) Assert.IsTrue(b.Submit(101, b.Revision, DuelCrownAction.ToggleOpen));
        Assert.IsTrue(b.Submit(101, b.Revision, DuelCrownAction.Ready));
        Assert.IsTrue(b.Submit(202, b.Revision, DuelCrownAction.Ready));
        Assert.AreEqual(DuelCrownPhase.Selecting, b.Phase);
        return b;
    }

    private static object Seat(DuelCrownBattle b, int p)
        => ((Array)typeof(DuelCrownBattle).GetField("m_Seats", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(b)).GetValue(p);

    private static void Set(DuelCrownBattle b, int p, string field, object value)
    {
        object seat = Seat(b, p);
        seat.GetType().GetField(field).SetValue(seat, value);
    }

    private static void Hand(DuelCrownBattle b, int p, params int[] cards)
    {
        object seat = Seat(b, p);
        Array.Copy(cards, (int[])seat.GetType().GetField("Hand").GetValue(seat), 3);
    }

    private static void Play(DuelCrownBattle b, int a = 0, int c = 0)
    {
        int revision = b.Revision;
        Assert.IsTrue(b.Submit(101, revision, DuelCrownAction.Play, a));
        Assert.IsTrue(b.Submit(202, revision, DuelCrownAction.Play, c));
    }

    private static void Continue(DuelCrownBattle b)
    {
        int revision = b.Revision;
        Assert.IsTrue(b.Submit(101, revision, DuelCrownAction.Continue));
        Assert.IsTrue(b.Submit(202, revision, DuelCrownAction.Continue));
    }

    [TestCase(1, 10, 0, 1, 0)]
    [TestCase(1, 11, 0, 1, 0)]
    [TestCase(10, 1, 1, 0, 1)]
    [TestCase(11, 10, -1, 0, 0)]
    [TestCase(10, 10, -1, 0, 0)]
    [TestCase(2, 7, 0, 1, 0)]
    [TestCase(2, 8, 0, 1, 0)]
    [TestCase(2, 9, 0, 1, 0)]
    [TestCase(4, 3, 0, 2, 0)]
    [TestCase(5, 9, 0, 1, 0)]
    [TestCase(5, 3, 1, 0, 1)]
    [TestCase(5, 5, -1, 0, 0)]
    public void 特殊効果と点数(int a, int c, int winner, int scoreA, int scoreB)
    {
        var b = Start();
        Hand(b, 0, a, 6, 7); Hand(b, 1, c, 6, 7);
        Play(b);
        DuelCrownState s = b.BuildState(101);
        Assert.AreEqual(winner, s.RoundWinner);
        CollectionAssert.AreEqual(new[] { scoreA, scoreB }, s.Scores);
    }

    [Test]
    public void 女王同士は両方の点数を減らす()
    {
        var b = Start();
        Hand(b, 0, 11, 2, 3); Hand(b, 1, 11, 2, 3);
        Set(b, 0, "Score", 3); Set(b, 1, "Score", 2);
        Play(b);
        CollectionAssert.AreEqual(new[] { 2, 1 }, b.BuildState(101).Scores);
    }

    [Test]
    public void 商人の勝利は5点で上限となり即終了()
    {
        var b = Start();
        Hand(b, 0, 4, 1, 2); Hand(b, 1, 3, 1, 2); Set(b, 0, "Score", 4);
        Play(b);
        Assert.AreEqual(DuelCrownPhase.Result, b.Phase);
        Assert.AreEqual(5, b.BuildState(101).Scores[0]);
        Assert.AreEqual(0, b.BuildState(101).Winner);
    }

    [Test]
    public void 医師は次の一手だけ賢者は残した回数だけ育つ()
    {
        var b = Start();
        Hand(b, 0, 3, 6, 1); Hand(b, 1, 4, 2, 7);
        Play(b); Continue(b);
        var s = b.BuildState(101);
        Assert.AreEqual(9, s.Powers[1]);
        Assert.AreEqual(3, s.Powers[2]);
        Play(b, 2, 1); Continue(b);
        s = b.BuildState(101);
        Assert.AreEqual(8, s.Powers[1]);
    }

    [Test]
    public void 魔女は補正後の数値を交換し平民の特殊勝利は数値を無視()
    {
        var b = Start();
        Hand(b, 0, 5, 1, 2); Hand(b, 1, 7, 1, 2); Set(b, 0, "Doctor", true);
        Play(b);
        Assert.AreEqual(-1, b.BuildState(101).RoundWinner);
        b = Start();
        Hand(b, 0, 2, 1, 3); Hand(b, 1, 7, 1, 3); Set(b, 1, "Doctor", true);
        Play(b);
        Assert.AreEqual(0, b.BuildState(101).RoundWinner);
    }

    [Test]
    public void 非公開の相手と観戦者へ手札や選択を送らない()
    {
        var b = Start(hidden: true);
        DuelCrownState alice = b.BuildState(101), bob = b.BuildState(202), watch = b.BuildState(303);
        Assert.IsTrue(alice.Hands.Take(3).All(c => c > 0));
        Assert.IsTrue(alice.Hands.Skip(3).All(c => c == -1));
        Assert.IsTrue(bob.Hands.Take(3).All(c => c == -1));
        Assert.IsTrue(watch.Hands.All(c => c == -1));
        Assert.IsTrue(watch.Powers.All(c => c == -1));
        b.Submit(101, b.Revision, DuelCrownAction.Play, 1);
        CollectionAssert.AreEqual(bob.Hands, b.BuildState(202).Hands);
        CollectionAssert.AreEqual(watch.LastCards, b.BuildState(303).LastCards);
    }

    [Test]
    public void 教皇はドロー前の手札だけを指定し次の一手を強制する()
    {
        var b = Start(hidden: true);
        Hand(b, 0, 9, 1, 3); Hand(b, 1, 8, 2, 4);
        Play(b); Continue(b);
        var a = b.BuildState(101); var c = b.BuildState(202);
        Assert.AreEqual(2, a.OptionKind);
        CollectionAssert.AreEqual(new[] { 1, 2 }, a.ChoiceIndexes);
        CollectionAssert.AreEqual(new[] { -1, -1 }, a.ChoiceCards);
        Assert.AreEqual(1, c.OptionKind);
        int drawn = c.ChoiceCards[2];
        Assert.IsFalse(b.Submit(101, b.Revision, DuelCrownAction.Choose, 0));
        int rev = b.Revision;
        Assert.IsTrue(b.Submit(101, rev, DuelCrownAction.Choose, 1));
        Assert.IsTrue(b.Submit(202, rev, DuelCrownAction.Choose, 2));
        c = b.BuildState(202);
        Assert.AreEqual(drawn, c.Hands[3]);
        Assert.AreEqual(1, c.Forced[1]);
        Assert.IsFalse(b.Submit(202, b.Revision, DuelCrownAction.Play, 0));
        Assert.IsTrue(b.Submit(202, b.Revision, DuelCrownAction.Play, 1));
    }

    [Test]
    public void 両方の教皇は互いを指定して次の手番も進行できる()
    {
        var b = Start();
        Hand(b, 0, 9, 1, 2); Hand(b, 1, 9, 3, 4);
        Play(b); Continue(b);
        int rev = b.Revision;
        Assert.IsTrue(b.Submit(101, rev, DuelCrownAction.Choose, 2));
        Assert.IsTrue(b.Submit(202, rev, DuelCrownAction.Choose, 1));
        CollectionAssert.AreEqual(new[] { 1, 2 }, b.BuildState(101).Forced);
        Play(b, 1, 2);
        Assert.AreEqual(DuelCrownPhase.Reveal, b.Phase);
    }

    [Test]
    public void 第三者と不正値と遅延と連打を拒否して同時入力は受理する()
    {
        var b = Start(); int rev = b.Revision;
        Assert.IsFalse(b.Submit(303, rev, DuelCrownAction.Play, 0));
        Assert.IsFalse(b.Submit(101, rev, DuelCrownAction.Play, -1));
        Assert.IsFalse(b.Submit(101, rev, DuelCrownAction.Play, 3));
        Assert.IsTrue(b.Submit(101, rev, DuelCrownAction.Play, 0));
        Assert.IsFalse(b.Submit(101, rev, DuelCrownAction.Play, 1));
        Assert.IsTrue(b.Submit(202, rev, DuelCrownAction.Play, 0));
        Assert.IsFalse(b.Submit(202, rev, DuelCrownAction.Continue));
    }

    [Test]
    public void 退出で決着し残った人は再戦を募集できる()
    {
        var b = Start();
        Assert.IsTrue(b.Leave(101));
        Assert.AreEqual(DuelCrownPhase.Result, b.Phase);
        Assert.AreEqual(1, b.BuildState(202).Winner);
        Assert.IsTrue(b.BuildState(202).Forfeit);
        Assert.IsFalse(b.Submit(101, b.Revision, DuelCrownAction.Rematch));
        Assert.IsTrue(b.Submit(202, b.Revision, DuelCrownAction.Rematch));
        Assert.IsTrue(b.Join(303, "Carol"));
        Assert.IsFalse(b.BuildState(202).Ready.Any(r => r));
    }

    [Test]
    public void 公開と非公開の各100試合が最大11手で決着する()
    {
        for (int seed = 0; seed < 200; seed++)
        {
            var b = Start(seed, seed % 2 == 0);
            var random = new Random(seed + 1);
            for (int step = 0; step < 100 && b.Phase != DuelCrownPhase.Result; step++)
            {
                foreach (ulong id in new ulong[] { 101, 202 })
                {
                    DuelCrownState s = b.BuildState(id);
                    if (s.Ready[s.Viewer] || s.Phase == DuelCrownPhase.Result) continue;
                    if (s.Phase == DuelCrownPhase.Selecting)
                    {
                        int[] options = Enumerable.Range(0, 3).Where(i => s.Hands[s.Viewer * 3 + i] > 0
                            && (s.Forced[s.Viewer] < 0 || s.Forced[s.Viewer] == i)).ToArray();
                        Assert.IsNotEmpty(options);
                        Assert.IsTrue(b.Submit(id, s.Revision, DuelCrownAction.Play, options[random.Next(options.Length)]));
                    }
                    else if (s.Phase == DuelCrownPhase.Reveal)
                        Assert.IsTrue(b.Submit(id, s.Revision, DuelCrownAction.Continue));
                    else if (s.Phase == DuelCrownPhase.Options)
                    {
                        Assert.IsNotEmpty(s.ChoiceIndexes);
                        Assert.IsTrue(b.Submit(id, s.Revision, DuelCrownAction.Choose, s.ChoiceIndexes[random.Next(s.ChoiceIndexes.Length)]));
                    }
                }
            }
            Assert.AreEqual(DuelCrownPhase.Result, b.Phase, "seed=" + seed);
            Assert.LessOrEqual(b.Round, 11);
            Assert.IsTrue(b.BuildState(101).Scores.All(score => score >= 0 && score <= 5));
        }
    }

    [TestCase(8)]
    [TestCase(9)]
    public void CPUだけの効果選択は追加の人間入力なしで次の手へ進む(int card)
    {
        var b = new DuelCrownBattle(42);
        b.Join(0, "Player"); b.AddCpu();
        b.Submit(0, b.Revision, DuelCrownAction.Ready);
        Hand(b, 0, 2, 3, 4); Hand(b, 1, card, 1, 5);
        Set(b, 1, "Forced", 0);
        Assert.IsTrue(b.Submit(0, b.Revision, DuelCrownAction.Play, 0));
        b.AdvanceCpu();
        Assert.AreEqual(DuelCrownPhase.Reveal, b.Phase);
        Assert.IsTrue(b.Submit(0, b.Revision, DuelCrownAction.Continue));
        b.AdvanceCpu();
        Assert.AreEqual(DuelCrownPhase.Selecting, b.Phase);
        Assert.AreEqual(2, b.Round);
        Assert.IsFalse(b.BuildState(0).Ready[0]);
    }

    [Test]
    public void CPU対戦が公開非公開とも選択待ちで固まらず終了する()
    {
        for (int seed = 0; seed < 100; seed++)
        {
            var b = new DuelCrownBattle(seed);
            b.Join(0, "Player"); b.AddCpu();
            if (seed % 2 == 0) b.Submit(0, b.Revision, DuelCrownAction.ToggleOpen);
            b.Submit(0, b.Revision, DuelCrownAction.Ready);
            b.AdvanceCpu();
            for (int step = 0; step < 100 && b.Phase != DuelCrownPhase.Result; step++)
            {
                var s = b.BuildState(0);
                if (s.Phase == DuelCrownPhase.Result) break;
                // 実UIと同じく、人間の操作後に一度だけCPUを進める。入力不能な待機は失敗にする。
                Assert.IsFalse(s.Ready[0], "人間が操作できない待機状態: seed=" + seed);
                if (s.Phase == DuelCrownPhase.Selecting)
                {
                    int choice = s.Forced[0] >= 0 ? s.Forced[0]
                        : Enumerable.Range(0, 3).First(i => s.Hands[i] > 0);
                    Assert.IsTrue(b.Submit(0, s.Revision, DuelCrownAction.Play, choice));
                }
                else if (s.Phase == DuelCrownPhase.Reveal)
                    Assert.IsTrue(b.Submit(0, s.Revision, DuelCrownAction.Continue));
                else if (s.Phase == DuelCrownPhase.Options)
                    Assert.IsTrue(b.Submit(0, s.Revision, DuelCrownAction.Choose, s.ChoiceIndexes[0]));
                b.AdvanceCpu();
            }
            Assert.AreEqual(DuelCrownPhase.Result, b.Phase, "seed=" + seed);
        }
    }

    [Test]
    public void 非公開の送信データをMirrorで往復しても全フィールドが一致する()
    {
        var b = Start(hidden: true);
        Hand(b, 0, 9, 1, 2); Hand(b, 1, 8, 3, 4);
        Play(b); Continue(b);
        foreach (ulong id in new ulong[] { 101, 202, 303 })
        {
            DuelCrownState expected = b.BuildState(id);
            using NetworkWriterPooled writer = NetworkWriterPool.Get();
            writer.Write(expected);
            using NetworkReaderPooled reader = NetworkReaderPool.Get(writer.ToArray());
            DuelCrownState actual = reader.Read<DuelCrownState>();
            Assert.AreEqual(0, reader.Remaining);
            foreach (FieldInfo field in typeof(DuelCrownState).GetFields())
            {
                object a = field.GetValue(expected), c = field.GetValue(actual);
                if (a is Array aa) CollectionAssert.AreEqual(aa, (Array)c, field.Name);
                else Assert.AreEqual(a, c, field.Name);
            }
        }
    }
}

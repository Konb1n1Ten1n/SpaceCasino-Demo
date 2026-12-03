using System.Collections.Generic;
using NUnit.Framework;
using SpaceCasino.NPC;
using TextImport;
using UnityEngine;

/// <summary>
/// 宇宙人の声のプール（C9 の基盤）の契約テスト。
///
/// 実機で確かめにくい3点を押さえる:
///   1. キー → プール名の分解（取り込みツールとランタイムがここで一致していないと索引が壊れる）
///   2. 直近履歴を避けた乱択（同じ本が続けて出ない・全部の本が出る）
///   3. 「プールが無い」を空文字にしない（Pairuca の S4・同席者の S3）
/// </summary>
public sealed class NpcLinePoolTests
{
    readonly List<Object> _created = new List<Object>();

    [TearDown]
    public void TearDown()
    {
        foreach (Object obj in _created)
        {
            if (obj != null) Object.DestroyImmediate(obj);
        }
        _created.Clear();
    }

    // ================================================================== //
    // キー → プール名
    // ================================================================== //

    [TestCase("NPC_MINE_RABBIT_S1_01", "NPC_MINE_RABBIT_S1")]
    [TestCase("NPC_MINE_SNAGON_S4_30", "NPC_MINE_SNAGON_S4")]
    [TestCase("NPC_TABLE_PAIRUCA_CARD_S2_15", "NPC_TABLE_PAIRUCA_CARD_S2")]
    [TestCase("NPC_TABLE_SEAT_ALIEN_S12_07", "NPC_TABLE_SEAT_ALIEN_S12")]
    [TestCase("NPC_CRIME_40", "NPC_CRIME")]
    public void ResolvePoolId_連番を落とす(string key, string expected)
    {
        Assert.AreEqual(expected, NpcLineTableSO.ResolvePoolId(key));
    }

    [TestCase("NPC_TALK_CHOICE_YES")]
    [TestCase("NPC_TABLE_SEAT_RABBIT_S12")]
    public void ResolvePoolId_連番が無ければそのまま(string key)
    {
        Assert.AreEqual(key, NpcLineTableSO.ResolvePoolId(key));
    }

    // ================================================================== //
    // 抽選
    // ================================================================== //

    [Test]
    public void TryDrawKey_全部の本がいつかは出る()
    {
        NpcLineTableSO table = BuildTable("NPC_MINE_RABBIT_S1", 6);

        var seen = new HashSet<string>();
        for (int i = 0; i < 400; i++)
        {
            Assert.IsTrue(table.TryDrawKey("NPC_MINE_RABBIT_S1", out string key));
            seen.Add(key);
        }

        Assert.AreEqual(6, seen.Count, "6本すべてが引かれること");
    }

    [Test]
    public void TryDrawKey_直近に出した本は続けて出ない()
    {
        NpcLineTableSO table = BuildTable("NPC_MINE_RABBIT_S1", 6);

        string previous = null;
        for (int i = 0; i < 400; i++)
        {
            Assert.IsTrue(table.TryDrawKey("NPC_MINE_RABBIT_S1", out string key));
            Assert.AreNotEqual(previous, key, "直前と同じ本が続けて出た");
            previous = key;
        }
    }

    [Test]
    public void TryDrawKey_1本しかないプールでも引ける()
    {
        NpcLineTableSO table = BuildTable("NPC_TALK_CHOICE_YES", 1);

        for (int i = 0; i < 10; i++)
            Assert.IsTrue(table.TryDrawKey("NPC_TALK_CHOICE_YES", out _), "履歴で自分自身を締め出さないこと");
    }

    [Test]
    public void TryDrawKey_無いプールは偽を返す()
    {
        NpcLineTableSO table = BuildTable("NPC_MINE_RABBIT_S1", 3);

        Assert.IsFalse(table.TryDrawKey("NPC_TABLE_PAIRUCA_CARD_S4", out string key));
        Assert.IsNull(key);
        Assert.IsFalse(table.TryDrawKey(string.Empty, out _));
    }

    [Test]
    public void TryDrawText_訳文の器が無い行は引かない()
    {
        var table = ScriptableObject.CreateInstance<NpcLineTableSO>();
        _created.Add(table);

        table.Entries.Add(new NpcLineEntry
        {
            Key = "NPC_MINE_RABBIT_S1_01",
            PoolId = "NPC_MINE_RABBIT_S1",
            Text = null,
        });
        table.RebuildIndex();

        Assert.IsFalse(table.TryDrawText("NPC_MINE_RABBIT_S1", LocalizationLanguage.JP, out string text));
        Assert.IsNull(text);
    }

    [Test]
    public void GetText_訳が空なら日本語へ落ちる()
    {
        NpcLineTableSO table = BuildTable("NPC_MINE_RABBIT_S1", 1);

        Assert.AreEqual("本文 NPC_MINE_RABBIT_S1_01",
            table.GetText("NPC_MINE_RABBIT_S1_01", LocalizationLanguage.RU));
    }

    // ================================================================== //
    // プール名の規則（原稿 §9-2 / §9-3）
    // ================================================================== //

    [Test]
    public void PairucaCardPoolId_S4は空()
    {
        Assert.AreEqual("NPC_TABLE_PAIRUCA_CARD_S1", NpcLines.PairucaCardPoolId(1));
        Assert.AreEqual("NPC_TABLE_PAIRUCA_CARD_S3", NpcLines.PairucaCardPoolId(3));
        Assert.IsEmpty(NpcLines.PairucaCardPoolId(4), "クリア後の Pairuca は黙る");
    }

    [Test]
    public void SeatPoolId_S1とS2は共通でS3は空()
    {
        Assert.AreEqual("NPC_TABLE_SEAT_RABBIT_S12", NpcLines.SeatPoolId(NpcLineSpecies.Rabbit, 1));
        Assert.AreEqual("NPC_TABLE_SEAT_RABBIT_S12", NpcLines.SeatPoolId(NpcLineSpecies.Rabbit, 2));
        Assert.IsEmpty(NpcLines.SeatPoolId(NpcLineSpecies.Rabbit, 3), "S3 の同席者は吹き出しを出さない");
        Assert.AreEqual("NPC_TABLE_SEAT_ALIEN_S4", NpcLines.SeatPoolId(NpcLineSpecies.Alien, 4));
    }

    [Test]
    public void MiningPoolId_段階ごとに別のプール()
    {
        Assert.AreEqual("NPC_MINE_SNAGON_S2", NpcLines.MiningPoolId(NpcLineSpecies.Snagon, 2));
        Assert.AreEqual("NPC_MINE_RABBIT_S4", NpcLines.MiningPoolId(NpcLineSpecies.Rabbit, 4));
    }

    [Test]
    public void TryDraw_索引が無いときは偽()
    {
        NpcLines.SetTable(null);
        Assert.IsFalse(NpcLines.TryDraw("NPC_MINE_RABBIT_S1", LocalizationLanguage.JP, out string text));
        Assert.IsNull(text);
    }

    // ================================================================== //
    // NPC会話本文の均等改行
    // ================================================================== //

    [Test]
    public void BalanceTwoLines_短文と作者指定改行は維持する()
    {
        Assert.AreEqual("短い台詞", Balance("短い台詞", 10f));
        Assert.AreEqual("作者指定\nの改行", Balance("作者指定\nの改行", 2f));
    }

    [TestCase("alpha beta gamma delta", 11f)]
    [TestCase("один два три четыре", 10f)]
    [TestCase("하나 둘 셋 넷 다섯", 6f)]
    public void BalanceTwoLines_空白区切り言語は単語途中で切らない(string source, float width)
    {
        string result = Balance(source, width);
        StringAssert.Contains("\n", result);
        Assert.AreEqual(source, result.Replace("\n", " "));
    }

    [Test]
    public void BalanceTwoLines_CJKは禁則文字を不自然な側へ残さない()
    {
        string result = Balance("これは（長い文章）です。", 7f);
        string[] lines = result.Split('\n');
        Assert.AreEqual(2, lines.Length);
        Assert.IsFalse("（「『【".Contains(lines[0][lines[0].Length - 1]));
        Assert.IsFalse("、。！？）」』】".Contains(lines[1][0]));
    }

    [Test]
    public void BalanceTwoLines_合法境界が無い単語と各行の幅不足は原文へ戻す()
    {
        Assert.AreEqual("abcdefghijk", Balance("abcdefghijk", 4f));
        Assert.AreEqual("alpha beta", Balance("alpha beta", 4f));
        Assert.AreEqual("aaaa bbbb cccc dddd", Balance("aaaa bbbb cccc dddd", 6f));
    }

    [Test]
    public void BalanceTwoLines_改行禁止空白とリッチテキストは原文を維持する()
    {
        Assert.AreEqual("alpha\u00a0beta", Balance("alpha\u00a0beta", 5f));
        Assert.AreEqual("漢字\u00a0かな", Balance("漢字\u00a0かな", 3f));
        Assert.AreEqual("漢字 \u00a0かな", Balance("漢字 \u00a0かな", 4f));
        Assert.AreEqual("alpha <color=red>beta gamma</color>",
            Balance("alpha <color=red>beta gamma</color>", 10f));
    }

    [Test]
    public void BalanceTwoLines_描画幅差が最小の候補を選ぶ()
    {
        Assert.AreEqual("a bb\ncccc", Balance("a bb cccc", 5f));
    }

    [Test]
    public void BalanceWrappedLines_既存改行を見直して最少行数で均等化する()
    {
        string result = BalanceWrapped("alpha beta\ngamma delta epsilon", 11f);
        string[] lines = result.Split('\n');

        Assert.AreEqual(3, lines.Length);
        Assert.AreEqual("alpha beta gamma delta epsilon", result.Replace("\n", " "));
        Assert.IsTrue(System.Array.TrueForAll(lines, line => line.Length <= 11));
        Assert.LessOrEqual(MaxLineLength(lines) - MinLineLength(lines), 4);
    }

    [Test]
    public void BalanceWrappedLines_一行に収まるチュートリアル文はソフト改行を除く()
    {
        Assert.AreEqual("Open the menu", BalanceWrapped("Open the\nmenu", 20f));
        Assert.AreEqual("星を飾りましょう", BalanceWrapped("星を飾り\nましょう", 20f));
    }

    [Test]
    public void BalanceWrappedLines_リッチテキストと合法境界なしは原文を維持する()
    {
        Assert.AreEqual("<b>alpha beta</b>", BalanceWrapped("<b>alpha beta</b>", 5f));
        Assert.AreEqual("abcdefghijk", BalanceWrapped("abcdefghijk", 4f));
        Assert.AreEqual("abcdefgh ijk", BalanceWrapped("abcdefgh\nijk", 4f));
    }

    [Test]
    public void BalanceWrappedLines_段落間の空行は維持する()
    {
        Assert.AreEqual("alpha\nbeta\n\ngamma\ndelta", BalanceWrapped("alpha beta\n\ngamma delta", 6f));
    }

    // ================================================================== //
    // 勧誘台本の乱択
    // ================================================================== //

    [Test]
    public void GetStartEntry_S1からS3は共通プールでS4は専用()
    {
        NpcDialogueDataSO dialogue = BuildDialogue();

        var common = new HashSet<string>();
        for (int stage = 1; stage <= 3; stage++)
        {
            for (int i = 0; i < 200; i++)
                common.Add(dialogue.GetStartEntry(stage).LineId);
        }

        CollectionAssert.AreEquivalent(
            new[] { "rabbit_firsttalk1", "NPC_TALK_RABBIT_B_01" }, common,
            "S1〜S3 は S4 用の台本を引かないこと");

        for (int i = 0; i < 50; i++)
            Assert.AreEqual("NPC_TALK_RABBIT_S4_01", dialogue.GetStartEntry(4).LineId);
    }

    [Test]
    public void GetStartEntry_台本が1本しか無いときは段階に関わらずそれを返す()
    {
        var dialogue = ScriptableObject.CreateInstance<NpcDialogueDataSO>();
        _created.Add(dialogue);
        dialogue.NpcId = "npcid_rabbit";
        AddScript(dialogue, "rabbit_firsttalk");
        dialogue.BuildLookup();

        for (int stage = 1; stage <= 4; stage++)
            Assert.AreEqual("rabbit_firsttalk1", dialogue.GetStartEntry(stage).LineId);
    }

    // ================================================================== //
    // 勧誘台本の未読進捗
    // ================================================================== //

    [TestCase("daileon")]
    [TestCase("icecargot")]
    [TestCase("pandango")]
    [TestCase("candyarmadillo")]
    [TestCase("bagghost")]
    public void 拡充会話SO_250台本と両分岐と5言語が揃う(string species)
    {
        NpcDialogueDataSO dialogue = LoadExpandedDialogue(species);
        Assert.AreEqual("npcid_" + species, dialogue.NpcId);
        Assert.AreEqual(1500, dialogue.Entries.Count);
        var ids = new HashSet<string>();
        foreach (NpcDialogueEntry entry in dialogue.Entries)
        {
            Assert.IsNotNull(entry);
            Assert.IsTrue(ids.Add(entry.LineId), "重複キー: " + entry.LineId);
            StringAssert.StartsWith("NPC_TALK_" + species.ToUpperInvariant() + "_", entry.LineId);
            AssertDialogueTranslations(entry.LineId, entry.JP, entry.EN, entry.CN, entry.RU, entry.KO);
            Assert.LessOrEqual(entry.JP.Replace("\r", "").Replace("\n", "").Length, 48, entry.LineId);
            Assert.LessOrEqual(entry.JP.Split('\n').Length, 2, entry.LineId);
        }

        foreach (int stage in new[] { 1, 4 })
        {
            IReadOnlyList<NpcDialogueEntry> starts = dialogue.GetStartEntries(stage);
            Assert.AreEqual(125, starts.Count, "段階 " + stage);
            var themes = new Dictionary<string, int>();
            foreach (NpcDialogueEntry start in starts)
            {
                StringAssert.EndsWith("_01", start.LineId);
                StringAssert.Contains(stage == 4 ? "_S4_" : "_PRE_", start.LineId);
                string[] keyParts = start.LineId.Split('_');
                Assert.That(int.Parse(keyParts[5]), Is.InRange(1, 25), start.LineId);
                string theme = keyParts[4];
                themes.TryGetValue(theme, out int count);
                themes[theme] = count + 1;
                string prefix = start.LineId.Substring(0, start.LineId.Length - 2);
                bool hasChief = false;
                for (int index = 1; index <= 6; index++)
                {
                    string key = prefix + index.ToString("00") + (index == 5 ? "_[CAPTURE]" : "");
                    NpcDialogueEntry entry = dialogue.GetEntry(key);
                    Assert.IsNotNull(entry, "分岐先が無い: " + key);
                    hasChief |= entry.JP.Contains("村長さん");
                    if (index < 4)
                    {
                        Assert.AreEqual(NpcDialogueType.Dialogue, entry.Type, key);
                        Assert.AreEqual(prefix + (index + 1).ToString("00"), entry.NextId, key);
                        Assert.IsEmpty(entry.Choices, key);
                    }
                    else if (index == 4)
                    {
                        Assert.AreEqual(NpcDialogueType.Choice, entry.Type, key);
                        Assert.IsTrue(string.IsNullOrEmpty(entry.NextId), key);
                        Assert.AreEqual(2, entry.Choices.Count, key);
                        Assert.AreEqual(prefix + "05_[CAPTURE]", entry.Choices[0].NextId, key);
                        Assert.AreEqual(prefix + "06", entry.Choices[1].NextId, key);
                        foreach (NpcDialogueChoice choice in entry.Choices)
                            AssertDialogueTranslations(key, choice.JP, choice.EN, choice.CN, choice.RU, choice.KO);
                    }
                    else
                    {
                        Assert.AreEqual(NpcDialogueType.End, entry.Type, key);
                        Assert.IsTrue(string.IsNullOrEmpty(entry.NextId), key);
                        Assert.IsEmpty(entry.Choices, key);
                    }
                }
                Assert.AreEqual(stage != 4, hasChief, prefix + " の役職呼び");
            }
            string[] expectedThemes = stage == 4
                ? new[] { "FREE", "NAME", "WORK", "TRAVEL", "LIFE" }
                : new[] { "ARR", "HOME", "SKILL", "SIGHT", "HOPE" };
            CollectionAssert.AreEquivalent(expectedThemes, themes.Keys);
            foreach (int count in themes.Values) Assert.AreEqual(25, count);
        }
    }

    [TestCase("daileon")]
    [TestCase("icecargot")]
    [TestCase("pandango")]
    [TestCase("candyarmadillo")]
    [TestCase("bagghost")]
    public void 拡充会話SO_実データの未読一巡と段階種族スロット分離(string species)
    {
        NpcDialogueDataSO dialogue = LoadExpandedDialogue(species);
        NpcDialogueDataSO other = Resources.Load<NpcDialogueDataSO>("NpcDialogue/npcid_rabbitDialogue");
        Assert.IsNotNull(other);
        var store = new TestProgressStore();
        var progress = new NpcDialogueProgress(store, _ => 0);
        NpcDialogueEntry stage4 = progress.SelectStart(dialogue, 4);
        progress.MarkShown(dialogue, 4, stage4.LineId);
        NpcDialogueEntry otherFirst = progress.SelectStart(other, 1);
        progress.MarkShown(other, 1, otherFirst.LineId);
        var seen = new HashSet<string>();
        string first = null;
        string last = null;
        for (int i = 0; i < 125; i++)
        {
            int stage = i % 3 + 1;
            NpcDialogueEntry entry = progress.SelectStart(dialogue, stage);
            Assert.IsTrue(seen.Add(entry.LineId), $"{species} の {i + 1}本目で重複");
            if (first == null) first = entry.LineId;
            last = entry.LineId;
            progress.MarkShown(dialogue, stage, entry.LineId);
        }
        NpcDialogueEntry recycled = progress.SelectStart(dialogue, 1);
        Assert.IsTrue(seen.Contains(recycled.LineId));
        Assert.AreNotEqual(last, recycled.LineId);
        progress.MarkShown(dialogue, 1, recycled.LineId);
        StringAssert.Contains(stage4.LineId, store.ReadShownStartIds());
        StringAssert.Contains(otherFirst.LineId, store.ReadShownStartIds());
        Assert.AreNotEqual(stage4.LineId, progress.SelectStart(dialogue, 4).LineId);
        Assert.AreNotEqual(otherFirst.LineId, progress.SelectStart(other, 1).LineId);
        store.CurrentSlot = 2;
        Assert.AreEqual(first, progress.SelectStart(dialogue, 1).LineId);
        store.CurrentSlot = 1;
        var reloaded = new NpcDialogueProgress(store, _ => 0);
        Assert.AreNotEqual(recycled.LineId, reloaded.SelectStart(dialogue, 1).LineId);
    }

    static NpcDialogueDataSO LoadExpandedDialogue(string species)
    {
        NpcDialogueDataSO dialogue = Resources.Load<NpcDialogueDataSO>("NpcDialogue/npcid_" + species + "Dialogue");
        Assert.IsNotNull(dialogue, species);
        dialogue.BuildLookup();
        return dialogue;
    }

    static void AssertDialogueTranslations(string key, params string[] texts)
    {
        string[] languages = { "JP", "EN", "CN", "RU", "KO" };
        for (int i = 0; i < languages.Length; i++)
            Assert.IsFalse(string.IsNullOrWhiteSpace(texts[i]), key + " の " + languages[i] + " が空");
    }

    [Test]
    public void NpcDialogueProgress_125本を表示するまで同じ通常期プールで重複しない()
    {
        NpcDialogueDataSO dialogue = BuildNumberedDialogue(125, 0);
        var store = new TestProgressStore();
        var progress = new NpcDialogueProgress(store, _ => 0);
        var seen = new HashSet<string>();

        for (int i = 0; i < 125; i++)
        {
            NpcDialogueEntry entry = progress.SelectStart(dialogue, 1);
            Assert.IsTrue(seen.Add(entry.LineId), $"{i + 1}本目で重複した: {entry.LineId}");
            progress.MarkShown(dialogue, 1, entry.LineId);
        }

        Assert.AreEqual(125, seen.Count);
    }

    [Test]
    public void NpcDialogueProgress_候補を決めただけでは既読にしない()
    {
        NpcDialogueDataSO dialogue = BuildNumberedDialogue(2, 0);
        var progress = new NpcDialogueProgress(new TestProgressStore(), _ => 0);

        NpcDialogueEntry firstSelection = progress.SelectStart(dialogue, 1);
        NpcDialogueEntry secondSelection = progress.SelectStart(dialogue, 1);

        Assert.AreEqual(firstSelection.LineId, secondSelection.LineId);
    }

    [Test]
    public void NpcDialogueProgress_126本目は対象プールだけ再循環して直前を避ける()
    {
        NpcDialogueDataSO dialogue = BuildNumberedDialogue(125, 2);
        var store = new TestProgressStore();
        var progress = new NpcDialogueProgress(store, _ => 0);

        NpcDialogueEntry stage4 = progress.SelectStart(dialogue, 4);
        progress.MarkShown(dialogue, 4, stage4.LineId);

        string previous = null;
        for (int i = 0; i < 125; i++)
        {
            NpcDialogueEntry entry = progress.SelectStart(dialogue, 1);
            progress.MarkShown(dialogue, 1, entry.LineId);
            previous = entry.LineId;
        }

        NpcDialogueEntry recycled = progress.SelectStart(dialogue, 1);
        Assert.AreNotEqual(previous, recycled.LineId, "再循環直後に直前と同じ台本を選ばないこと");
        progress.MarkShown(dialogue, 1, recycled.LineId);

        StringAssert.Contains(stage4.LineId, store.ReadShownStartIds(), "S4の既読状態は消さないこと");
    }

    [Test]
    public void NpcDialogueProgress_S1からS3は同じ通常期プールを共有する()
    {
        NpcDialogueDataSO dialogue = BuildNumberedDialogue(3, 0);
        var progress = new NpcDialogueProgress(new TestProgressStore(), _ => 0);
        var seen = new HashSet<string>();

        for (int stage = 1; stage <= 3; stage++)
        {
            NpcDialogueEntry entry = progress.SelectStart(dialogue, stage);
            Assert.IsTrue(seen.Add(entry.LineId));
            progress.MarkShown(dialogue, stage, entry.LineId);
        }

        Assert.AreEqual(3, seen.Count);
    }

    [Test]
    public void NpcDialogueProgress_S4は通常期から分離される()
    {
        NpcDialogueDataSO dialogue = BuildNumberedDialogue(2, 2);
        var progress = new NpcDialogueProgress(new TestProgressStore(), _ => 0);

        NpcDialogueEntry preFirst = progress.SelectStart(dialogue, 1);
        progress.MarkShown(dialogue, 1, preFirst.LineId);
        NpcDialogueEntry stage4First = progress.SelectStart(dialogue, 4);
        progress.MarkShown(dialogue, 4, stage4First.LineId);

        NpcDialogueEntry preSecond = progress.SelectStart(dialogue, 3);
        NpcDialogueEntry stage4Second = progress.SelectStart(dialogue, 4);

        Assert.AreNotEqual(preFirst.LineId, preSecond.LineId);
        Assert.AreNotEqual(stage4First.LineId, stage4Second.LineId);
    }

    [Test]
    public void NpcDialogueProgress_種族ごとに通常期プールを分離する()
    {
        NpcDialogueDataSO rabbit = BuildNumberedDialogue(2, 0, "RABBIT", "npcid_rabbit");
        NpcDialogueDataSO snagon = BuildNumberedDialogue(2, 0, "SNAGON", "npcid_snagon");
        var progress = new NpcDialogueProgress(new TestProgressStore(), _ => 0);

        NpcDialogueEntry rabbitFirst = progress.SelectStart(rabbit, 1);
        progress.MarkShown(rabbit, 1, rabbitFirst.LineId);
        NpcDialogueEntry snagonFirst = progress.SelectStart(snagon, 1);
        progress.MarkShown(snagon, 1, snagonFirst.LineId);

        Assert.AreNotEqual(rabbitFirst.LineId, progress.SelectStart(rabbit, 1).LineId);
        Assert.AreNotEqual(snagonFirst.LineId, progress.SelectStart(snagon, 1).LineId);
    }

    [Test]
    public void NpcDialogueProgress_作り直しても保存済み既読の続きから選ぶ()
    {
        NpcDialogueDataSO dialogue = BuildNumberedDialogue(3, 0);
        var store = new TestProgressStore();
        var firstProgress = new NpcDialogueProgress(store, _ => 0);

        NpcDialogueEntry first = firstProgress.SelectStart(dialogue, 1);
        firstProgress.MarkShown(dialogue, 1, first.LineId);

        var reloaded = new NpcDialogueProgress(store, _ => 0);
        NpcDialogueEntry second = reloaded.SelectStart(dialogue, 1);
        Assert.AreNotEqual(first.LineId, second.LineId);
    }

    [Test]
    public void NpcDialogueProgress_セーブスロット間で既読を共有しない()
    {
        NpcDialogueDataSO dialogue = BuildNumberedDialogue(3, 0);
        var store = new TestProgressStore();
        var progress = new NpcDialogueProgress(store, _ => 0);

        NpcDialogueEntry slot1First = progress.SelectStart(dialogue, 1);
        progress.MarkShown(dialogue, 1, slot1First.LineId);

        store.CurrentSlot = 2;
        NpcDialogueEntry slot2First = progress.SelectStart(dialogue, 1);
        Assert.AreEqual(slot1First.LineId, slot2First.LineId);
        progress.MarkShown(dialogue, 1, slot2First.LineId);

        store.CurrentSlot = 1;
        NpcDialogueEntry slot1Second = progress.SelectStart(dialogue, 1);
        Assert.AreNotEqual(slot1First.LineId, slot1Second.LineId);
    }

    [Test]
    public void NpcDialogueProgress_旧セーブ相当の空文字列から開始できる()
    {
        NpcDialogueDataSO dialogue = BuildNumberedDialogue(2, 0);
        var store = new TestProgressStore();
        store.SetSaved(1, string.Empty);
        var progress = new NpcDialogueProgress(store, _ => 0);

        NpcDialogueEntry entry = progress.SelectStart(dialogue, 1);
        Assert.IsNotNull(entry);
        progress.MarkShown(dialogue, 1, entry.LineId);
        Assert.AreEqual(entry.LineId, store.ReadShownStartIds());
    }

    [Test]
    public void NpcDialogueProgress_書き込み不能時はセッション内だけで重複を避ける()
    {
        NpcDialogueDataSO dialogue = BuildNumberedDialogue(3, 0);
        var store = new TestProgressStore { CanPersist = false };
        var progress = new NpcDialogueProgress(store, _ => 0);

        NpcDialogueEntry first = progress.SelectStart(dialogue, 1);
        progress.MarkShown(dialogue, 1, first.LineId);
        NpcDialogueEntry second = progress.SelectStart(dialogue, 1);

        Assert.AreNotEqual(first.LineId, second.LineId);
        Assert.AreEqual(0, store.WriteCount, "書き込み不能時は永続ストアを変更しないこと");

        var nextSession = new NpcDialogueProgress(store, _ => 0);
        Assert.AreEqual(first.LineId, nextSession.SelectStart(dialogue, 1).LineId,
            "新しいセッションへメモリ既読を持ち越さないこと");
    }

    [Test]
    public void NpcDialogueProgress_非永続から永続を経て再び非永続になるとセッション既読を捨てる()
    {
        NpcDialogueDataSO dialogue = BuildNumberedDialogue(3, 0);
        var store = new TestProgressStore { CanPersist = false };
        var progress = new NpcDialogueProgress(store, _ => 0);

        NpcDialogueEntry sessionOnlyFirst = progress.SelectStart(dialogue, 1);
        progress.MarkShown(dialogue, 1, sessionOnlyFirst.LineId);

        store.SetSaved(store.CurrentSlot, sessionOnlyFirst.LineId);
        store.CanPersist = true;
        Assert.AreNotEqual(sessionOnlyFirst.LineId, progress.SelectStart(dialogue, 1).LineId,
            "永続状態ではストアの既読を読み込むこと");

        store.CanPersist = false;
        Assert.AreEqual(sessionOnlyFirst.LineId, progress.SelectStart(dialogue, 1).LineId,
            "永続状態を経た後は以前のセッション限定既読を復活させないこと");
    }

    // ================================================================== //
    // 治具
    // ================================================================== //

    NpcLineTableSO BuildTable(string poolId, int count)
    {
        var table = ScriptableObject.CreateInstance<NpcLineTableSO>();
        _created.Add(table);

        for (int i = 1; i <= count; i++)
        {
            string key = $"{poolId}_{i:00}";
            var text = ScriptableObject.CreateInstance<TextDataSO>();
            _created.Add(text);
            text.key = key;
            text.translations = new List<TranslationData>
            {
                new TranslationData { language = LocalizationLanguage.JP, text = $"本文 {key}" },
            };

            table.Entries.Add(new NpcLineEntry { Key = key, PoolId = poolId, Text = text });
        }

        table.RebuildIndex();
        return table;
    }

    NpcDialogueDataSO BuildDialogue()
    {
        var dialogue = ScriptableObject.CreateInstance<NpcDialogueDataSO>();
        _created.Add(dialogue);
        dialogue.NpcId = "npcid_rabbit";

        AddScript(dialogue, "rabbit_firsttalk");
        AddScript(dialogue, "NPC_TALK_RABBIT_B_0");
        AddScript(dialogue, "NPC_TALK_RABBIT_S4_0");

        dialogue.BuildLookup();
        return dialogue;
    }

    NpcDialogueDataSO BuildNumberedDialogue(
        int preCount, int stage4Count, string species = "RABBIT", string npcId = "npcid_rabbit")
    {
        var dialogue = ScriptableObject.CreateInstance<NpcDialogueDataSO>();
        _created.Add(dialogue);
        dialogue.NpcId = npcId;

        string[] preThemes = { "ARR", "HOME", "SKILL", "SIGHT", "HOPE" };
        string[] stage4Themes = { "FREE", "NAME", "WORK", "TRAVEL", "LIFE" };

        for (int i = 0; i < preCount; i++)
            AddNumberedScript(dialogue,
                $"NPC_TALK_{species}_PRE_{preThemes[i / 25]}_{i % 25 + 1:000}");
        for (int i = 0; i < stage4Count; i++)
            AddNumberedScript(dialogue,
                $"NPC_TALK_{species}_S4_{stage4Themes[i / 25]}_{i % 25 + 1:000}");

        dialogue.BuildLookup();
        return dialogue;
    }

    /// <summary>原稿 §5 の 6 行固定形を作る（01→02→03→04 選択→05 捕獲／06 保留）。</summary>
    static void AddScript(NpcDialogueDataSO dialogue, string prefix)
    {
        for (int i = 1; i <= 6; i++)
        {
            string lineId = i == 5 ? $"{prefix}{i}_[CAPTURE]" : $"{prefix}{i}";
            var entry = new NpcDialogueEntry { LineId = lineId, JP = lineId };

            if (i < 4)
            {
                entry.Type = NpcDialogueType.Dialogue;
                entry.NextId = $"{prefix}{i + 1}";
            }
            else if (i == 4)
            {
                entry.Type = NpcDialogueType.Choice;
                entry.Choices.Add(new NpcDialogueChoice { JP = "いいよ！", NextId = $"{prefix}5_[CAPTURE]" });
                entry.Choices.Add(new NpcDialogueChoice { JP = "少し考えさせて", NextId = $"{prefix}6" });
            }
            else
            {
                entry.Type = NpcDialogueType.End;
            }

            dialogue.Entries.Add(entry);
        }
    }

    static void AddNumberedScript(NpcDialogueDataSO dialogue, string scriptId)
    {
        for (int i = 1; i <= 6; i++)
        {
            string baseId = $"{scriptId}_{i:00}";
            string lineId = i == 5 ? baseId + "_[CAPTURE]" : baseId;
            var entry = new NpcDialogueEntry { LineId = lineId, JP = lineId };

            if (i < 4)
            {
                entry.Type = NpcDialogueType.Dialogue;
                entry.NextId = $"{scriptId}_{i + 1:00}";
            }
            else if (i == 4)
            {
                entry.Type = NpcDialogueType.Choice;
                entry.Choices.Add(new NpcDialogueChoice
                    { JP = "いいよ！", NextId = $"{scriptId}_05_[CAPTURE]" });
                entry.Choices.Add(new NpcDialogueChoice
                    { JP = "少し考えさせて", NextId = $"{scriptId}_06" });
            }
            else
            {
                entry.Type = NpcDialogueType.End;
            }

            dialogue.Entries.Add(entry);
        }
    }

    static string Balance(string text, float width) =>
        NpcDialogueLineBreaker.BalanceTwoLines(text, width, value => value.Length);

    static string BalanceWrapped(string text, float width) =>
        NpcDialogueLineBreaker.BalanceWrappedLines(text, width, value => value.Length);

    static int MaxLineLength(string[] lines)
    {
        int maximum = 0;
        foreach (string line in lines) maximum = System.Math.Max(maximum, line.Length);
        return maximum;
    }

    static int MinLineLength(string[] lines)
    {
        int minimum = int.MaxValue;
        foreach (string line in lines) minimum = System.Math.Min(minimum, line.Length);
        return minimum;
    }

    sealed class TestProgressStore : INpcDialogueProgressStore
    {
        readonly Dictionary<int, string> _saved = new Dictionary<int, string>();

        public int CurrentSlot { get; set; } = 1;
        public bool CanPersist { get; set; } = true;
        public int WriteCount { get; private set; }

        public string ReadShownStartIds() =>
            _saved.TryGetValue(CurrentSlot, out string value) ? value : string.Empty;

        public void WriteShownStartIds(string shownStartIds)
        {
            WriteCount++;
            _saved[CurrentSlot] = shownStartIds ?? string.Empty;
        }

        public void SetSaved(int slot, string shownStartIds)
        {
            _saved[slot] = shownStartIds ?? string.Empty;
        }
    }
}

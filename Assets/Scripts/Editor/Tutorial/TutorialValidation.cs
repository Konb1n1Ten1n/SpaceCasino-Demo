using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using MessagePack;
using SpaceCasino.NPC;
using SpaceCasino.UI;
using UnityEditor;
using UnityEngine;

namespace SpaceCasino.Editor
{
    // 専用のbatchmodeゲートだけで実行する。ユーザーのセーブ・シーンには触れない。
    public static class TutorialValidation
    {
        static int _checks;
        static SaveManager _save;
        static CharaSO _wallet;
        const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        [InitializeOnLoadMethod]
        static void RunWhenRequested()
        {
            if (!Application.isBatchMode || Environment.GetEnvironmentVariable("SPACE_CASINO_TUTORIAL_VALIDATE") != "1") return;
            try { Run(); Debug.Log($"[TutorialValidation] PASS checks={_checks}"); }
            catch (Exception ex) { Debug.LogError("[TutorialValidation] FAIL " + ex); EditorApplication.Exit(1); }
        }

        static void Run()
        {
            Require(SaveManager.Instance == null, "空のゲートシーン");
            _save = new GameObject("TutorialTestSave").AddComponent<SaveManager>();
            _wallet = ScriptableObject.CreateInstance<CharaSO>();
            Set(_save, "_characterData", _wallet);
            // 書き込み入口を通してもファイル処理の前で止める。CanTrackTutorialの条件は維持する。
            Set(_save, "_isQuitting", true);
            typeof(SaveManager).GetProperty("IsLoadCompleted", Flags).SetValue(_save, true);
            Transactions();
            FileRoundTrips();
            CardRules();
            SlotRules();
            DiceAndRouletteRules();
            Mining();
            Texts();
            TutorialCasino.ResetSession();
        }

        static void Reset(int balance = 100)
        {
            TutorialCasino.ResetSession();
            SpaceCasino.Network.MultiplayerSession.End();
            Set(_save, "_currentSaveData", new SaveData { TutorialEnabled = true, TutorialProgress = new TutorialProgressData(), StarChip = balance });
            _wallet.StarChip = balance;
        }

        static SaveData Snapshot()
        {
            Call(_save, "WriteRuntimeStateToCurrentSaveData");
            return MessagePackSerializer.Deserialize<SaveData>(MessagePackSerializer.Serialize((SaveData)Get(_save, "_currentSaveData")));
        }

        static void Restore(SaveData data)
        {
            Set(_save, "_currentSaveData", data);
            _wallet.StarChip = data.StarChip;
            Call(_save, "RestoreTutorialProgress", false);
        }

        static void Transactions()
        {
            var owner = new GameObject("TutorialTestOwner");
            Reset(0);
            Require(TutorialCasino.Begin(owner, _wallet, TutorialCasinoGame.Slot, () => TutorialCasino.Cancel(owner)), "初回対戦開始");
            Require(_wallet.StarChip == 100 && TutorialFlow.Progress.CasinoSupported, "不足資金支援");
            _wallet.StarChip -= 20;
            TutorialCasino.Paid(owner, 20);
            var pending = Snapshot();
            Require(pending.StarChip == 80 && pending.TutorialProgress.PendingCasinoRefund == 20, "控除と未精算額の同時保存");
            Restore(pending);
            Require(_wallet.StarChip == 100, "再起動で未精算分を返金");
            Call(_save, "RestoreTutorialProgress", false);
            Require(_wallet.StarChip == 100 && !TutorialFlow.Progress.WelcomeWinUsed, "返金一回・勝利未使用");
            Require(TutorialCasino.Begin(owner, _wallet, TutorialCasinoGame.Slot, () => TutorialCasino.Cancel(owner)), "中断後再挑戦");
            _wallet.StarChip -= 10;
            TutorialCasino.Paid(owner, 10);
            _wallet.StarChip += 20;
            TutorialCasino.Settled(owner, true);
            var settled = Snapshot();
            Restore(settled);
            Require(_wallet.StarChip == 110 && TutorialFlow.Done(TutorialQuestId.WinCasino), "精算後の配当と達成を復元");
            Require(!TutorialCasino.Begin(owner, _wallet, TutorialCasinoGame.Roulette, null), "二戦目は専用制御なし");
            Reset();
            TutorialCasino.Begin(owner, _wallet, TutorialCasinoGame.Poker, () => TutorialCasino.Cancel(owner));
            TutorialCasino.SyncTableBalance(owner, 90);
            _wallet.StarChip += 17;
            TutorialCasino.SyncTableBalance(owner, 120);
            TutorialCasino.Settled(owner, true);
            Require(_wallet.StarChip == 137, "卓外の採掘入金を保持");
            Reset();
            TutorialCasino.Begin(owner, _wallet, TutorialCasinoGame.Slot, () => TutorialCasino.Cancel(owner));
            _wallet.StarChip -= 10;
            TutorialCasino.Paid(owner, 10);
            SpaceCasino.Network.MultiplayerSession.BeginHost(1);
            Require(_wallet.StarChip == 100 && !TutorialCasino.Available, "マルチ参加で返金・制御中断");
            SpaceCasino.Network.MultiplayerSession.End();
            Require(TutorialCasino.Available, "ソロ復帰で再開");
            Set(_save, "_currentSaveData", new SaveData { TutorialEnabled = true, TutorialCompletedMask = 15 });
            Call(_save, "RestoreTutorialProgress", false);
            Require(_save.TutorialCompletedMask == 15 && _save.TutorialProgress != null, "旧目標ビットを維持");
            Set(_save, "_currentSaveData", new SaveData());
            Call(_save, "RestoreTutorialProgress", false);
            Require(_save.TutorialProgress == null && !TutorialFlow.Tracking, "既存セーブに強制開始しない");
        }

        static void FileRoundTrips()
        {
            // 製品と同じ暗号化・アトミック書き込みを、一意な一時フォルダで検証する。
            string directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "SpaceCasino-Tutorial-IO-" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(directory);
            string path = System.IO.Path.Combine(directory, "transaction.dat");
            SaveData RoundTrip()
            {
                byte[] bytes = SaveEncryption.CompressEncryptSign(MessagePackSerializer.Serialize(Snapshot()));
                var context = System.Threading.SynchronizationContext.Current;
                byte[] read;
                try
                {
                    // Editorの同期コンテキストで非同期I/Oの完了待ちをデッドロックさせない。
                    System.Threading.SynchronizationContext.SetSynchronizationContext(null);
                    new LocalFileStorage().WriteAsync(path, bytes).GetAwaiter().GetResult();
                    read = new LocalFileStorage().ReadAsync(path).GetAwaiter().GetResult();
                }
                finally { System.Threading.SynchronizationContext.SetSynchronizationContext(context); }
                return MessagePackSerializer.Deserialize<SaveData>(SaveEncryption.VerifyDecryptDecompress(read));
            }
            var owner = new GameObject("TutorialFileTestOwner");
            Reset(0);
            TutorialCasino.Begin(owner, _wallet, TutorialCasinoGame.Blackjack, () => TutorialCasino.Cancel(owner));
            Restore(RoundTrip());
            Require(_wallet.StarChip == 100 && TutorialFlow.Progress.CasinoSupported, "支援直後の実ファイル復元");
            TutorialCasino.Fund(_wallet);
            Require(_wallet.StarChip == 100, "支援を再支給しない");
            TutorialCasino.Begin(owner, _wallet, TutorialCasinoGame.Blackjack, () => TutorialCasino.Cancel(owner));
            _wallet.StarChip -= 10;
            TutorialCasino.Paid(owner, 10);
            Restore(RoundTrip());
            Require(_wallet.StarChip == 100 && TutorialFlow.Progress.PendingCasinoRefund == 0, "控除後の実ファイル復元で一回返金");
            Restore(RoundTrip());
            Require(_wallet.StarChip == 100 && !TutorialFlow.Progress.WelcomeWinUsed, "返金後の再保存・復元で重複なし");
            TutorialCasino.Begin(owner, _wallet, TutorialCasinoGame.Blackjack, () => TutorialCasino.Cancel(owner));
            _wallet.StarChip -= 10;
            TutorialCasino.Paid(owner, 10);
            _wallet.StarChip += 20;
            TutorialCasino.Settled(owner, true);
            Restore(RoundTrip());
            Restore(RoundTrip());
            Require(_wallet.StarChip == 110 && TutorialFlow.Progress.WelcomeWinUsed && TutorialFlow.Progress.PendingCasinoRefund == 0,
                "精算直後の実ファイルを二回復元しても再配当なし");
            Require(!System.IO.File.Exists(path + ".tmp"), "アトミック書き込みの一時ファイルを解消");
            Debug.Log("[TutorialValidation] 実ファイル検証: " + path);
        }

        static void CardRules()
        {
            var ctrl = new GameObject("TutorialTestCards").AddComponent<PlayCardCtrl>();
            Set(ctrl, "m_CharaSO", _wallet);
            foreach (var game in new[] { TutorialCasinoGame.Poker, TutorialCasinoGame.Baccarat, TutorialCasinoGame.Blackjack })
            {
                int cases = game == TutorialCasinoGame.Poker ? 4 : 1;
                for (int seat = 0; seat < cases; seat++)
                {
                    Reset();
                    var slots = new List<PlayerSlot>();
                    for (int i = 0; i < 4; i++) slots.Add(new PlayerSlot { isLocalPlayer = i == seat, isNPC = i != seat, chips = 1000 });
                    Set(ctrl, "m_PlayerSlots", slots);
                    var deck = new List<GameObject>();
                    for (int suit = 0; suit < 4; suit++)
                        for (int rank = 1; rank <= 13; rank++)
                        {
                            var card = new GameObject("Card");
                            var data = card.AddComponent<CardData>();
                            data.suit = (Suit)suit; data.rank = (Rank)rank;
                            deck.Add(card);
                        }
                    Set(ctrl, "m_SpawnCards", deck.ToArray());
                    TutorialCasino.Begin(ctrl, _wallet, game, null);
                    Call(ctrl, "PrepareTutorialDeck");
                    var dealt = (GameObject[])Get(ctrl, "m_SpawnCards");
                    Require(dealt.Distinct().Count() == 52, game + "配札の重複なし");
                    if (game == TutorialCasinoGame.Poker)
                    {
                        var board = dealt.Skip(8).Take(5).Select(CardData.GetOrCreate).ToList();
                        var local = Call(ctrl, "EvaluateBestHand", dealt.Skip(seat * 2).Take(2).Select(CardData.GetOrCreate).ToList(), board);
                        for (int i = 0; i < 4; i++)
                        {
                            if (i == seat) continue;
                            var other = Call(ctrl, "EvaluateBestHand", dealt.Skip(i * 2).Take(2).Select(CardData.GetOrCreate).ToList(), board);
                            Require((int)Call(ctrl, "CompareHands", local, other) > 0, "ポーカー通常判定で単独勝者");
                        }
                    }
                    else if (game == TutorialCasinoGame.Baccarat)
                    {
                        int player = (int)Call(ctrl, "CalculateBaccaratHandTotal", new List<GameObject> { dealt[0], dealt[2] });
                        int banker = (int)Call(ctrl, "CalculateBaccaratHandTotal", new List<GameObject> { dealt[1], dealt[3] });
                        Require(player == 9 && (int)Call(ctrl, "DetermineBaccaratWinner", player, banker) == 1, "バカラPlayerナチュラル9");
                    }
                    else
                    {
                        var hand = new List<GameObject> { dealt[0], dealt[2] };
                        Require((int)Call(ctrl, "CalculateBlackjackHandValue", hand) == 13, "ブラックジャック初期13");
                        hand.Add(dealt[4]);
                        Require((int)Call(ctrl, "CalculateBlackjackHandValue", hand) == 20, "Hitで20");
                        Require((int)Call(ctrl, "CalculateBlackjackHandValue", new List<GameObject> { dealt[1], dealt[3] }) == 17, "ディーラー17");
                    }
                }
            }
        }

        static void SlotRules()
        {
            Reset();
            var ctrl = new GameObject("TutorialTestSlot").AddComponent<SlotCtrl>();
            var paying = ScriptableObject.CreateInstance<ReelIconData>();
            Set(paying, "m_IconID", ReelIconID.Cherry); Set(paying, "m_Multiplier", 2f);
            var absent = ScriptableObject.CreateInstance<ReelIconData>();
            Set(absent, "m_IconID", ReelIconID.Seven); Set(absent, "m_Multiplier", 10f);
            var parents = new Transform[3]; var icons = new ReelIcon[3][];
            for (int r = 0; r < 3; r++)
            {
                parents[r] = new GameObject("Reel").transform;
                icons[r] = new ReelIcon[r == 0 ? 1 : 2];
                for (int i = 0; i < icons[r].Length; i++)
                {
                    var go = new GameObject("Icon"); go.transform.SetParent(parents[r]);
                    icons[r][i] = go.AddComponent<ReelIcon>(); icons[r][i].SetIconData(i == 0 ? paying : absent);
                }
            }
            Set(ctrl, "m_ReelParents", parents); Set(ctrl, "m_ReelIcons", icons); Set(ctrl, "m_CurrentBetAmount", 10);
            TutorialCasino.Begin(ctrl, _wallet, TutorialCasinoGame.Slot, null);
            Require((bool)Call(ctrl, "SelectTutorialIcon"), "Seven不在でも共通の配当図柄を選択");
            for (int r = 0; r < 3; r++) Require((int)Call(ctrl, "ResolveStopIconNumber", r) == 0, "実在図柄の停止位置");
            Require(Mathf.FloorToInt(paying.Multiplier * 10) - 10 > 0, "スロット通常倍率で純利益");
        }

        static void DiceAndRouletteRules()
        {
            var dealer = ChinchiroHandEvaluator.Evaluate(new[] { 2, 2, 3 });
            var player = ChinchiroHandEvaluator.Evaluate(new[] { 4, 4, 6 });
            Require(ChinchiroHandEvaluator.Compare(dealer, player) == ChinchiroOutcome.ChildWin, "通常の目で子が勝利");
            Reset();
            var diceCtrl = new GameObject("TutorialTestDice").AddComponent<ChinchiroCtrl>();
            Set(diceCtrl, "m_PlayerData", _wallet);
            Call(diceCtrl, "InitializePlayers");
            TutorialCasino.Begin(diceCtrl, _wallet, TutorialCasinoGame.Chinchiro, null);
            var seats = (System.Collections.IList)Get(diceCtrl, "m_PlayerSlots");
            Set(seats[0], "chips", 120);
            _wallet.StarChip += 17;
            Call(diceCtrl, "SyncLocalPlayerChips");
            TutorialCasino.Settled(diceCtrl, true);
            Call(diceCtrl, "SyncLocalPlayerChipsAsync", false);
            Require(_wallet.StarChip == 137, "チンチロ精算後のUI更新で採掘17を失わない");
            var diceView = new GameObject("TutorialTestDiceView").AddComponent<ChinchiroView>();
            Set(diceCtrl, "m_View", diceView);
            diceView.TutorialDice = new[] { 4, 4, 6 };
            diceCtrl.CancelGame();
            Require(typeof(ChinchiroView).GetProperty("TutorialDice", Flags).GetValue(diceView) == null, "中断で次戦用の出目が残らない");
            var roulette = new GameObject("TutorialTestRoulette").AddComponent<RouletteCtrl>();
            Require((bool)Call(roulette, "IsBetWin", (BettingDividend)1, BettingDividend.Red), "赤ポケット1の通常勝利判定");
            Require((int)Call(roulette, "CalculateWinChips", BettingDividend.Red, 10) == 10, "ルーレット純利益10");
        }

        static void Mining()
        {
            Reset();
            typeof(UIcanvasCtrl).GetProperty("IsTitleScreenActive", BindingFlags.Static | BindingFlags.Public).SetValue(null, true);
            var runtime = new NpcRuntimeData("npcid_rabbit") { CaptureCount = 1, MiningChip = 40, MiningDurationSec = 100,
                LifespanSec = 3600, TutorialMiningSeconds = 15, MiningStartTimestampUtc = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 250 };
            var row = new GameObject("TutorialTestMining").AddComponent<MineStatusCtrl>();
            Set(row, "_runtimeData", runtime); Set(row, "_playerData", _wallet);
            Set(row, "_miningSite", ScriptableObject.CreateInstance<MiningSiteSO>());
            Call(row, "RestoreMiningProgress");
            Require(_wallet.StarChip == 220 && runtime.TotalWorkedSec == 215, "オフラインは15秒一回と通常100秒二回");
            Require(runtime.TutorialMiningSeconds == 0 && (float)Call(row, "GetEffectiveDuration") == 100, "二回目以降は通常時間");
            Require(TutorialFlow.Done(TutorialQuestId.EarnIncome), "初収入記録");
            row.PrepareForDestroy();
        }

        static void Texts()
        {
            foreach (TextImport.LocalizationLanguage language in Enum.GetValues(typeof(TextImport.LocalizationLanguage)))
            {
                foreach (var id in TutorialFlow.Order) Require(!string.IsNullOrWhiteSpace(TutorialText.Objective(id, language)), "目標5言語");
                foreach (TutorialCasinoGame game in Enum.GetValues(typeof(TutorialCasinoGame)))
                    if (game != TutorialCasinoGame.None) Require(!string.IsNullOrWhiteSpace(TutorialText.Game(game, language)), "ゲーム案内5言語");
            }
        }

        static object Get(object obj, string name) => obj.GetType().GetField(name, Flags).GetValue(obj);
        static void Set(object obj, string name, object value) => obj.GetType().GetField(name, Flags).SetValue(obj, value);
        static object Call(object obj, string name, params object[] args) => obj.GetType().GetMethod(name, Flags).Invoke(obj, args);
        static void Require(bool valid, string message)
        {
            if (!valid) throw new InvalidOperationException(message);
            _checks++;
        }
    }
}

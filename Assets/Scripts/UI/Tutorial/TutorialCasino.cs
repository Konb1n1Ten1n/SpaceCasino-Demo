using System;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace SpaceCasino.UI
{
    public enum TutorialCasinoGame { None, Slot, Roulette, Chinchiro, Poker, Baccarat, Blackjack }

    /// <summary>初回対戦だけの取引。通常対戦とネットワーク対戦には介入しない。</summary>
    public static class TutorialCasino
    {
        static UnityEngine.Object _owner;
        static CharaSO _wallet;
        static Action _cancel;
        static int _lastTableBalance;
        public static TutorialCasinoGame Game { get; private set; }
        public static bool Active => _owner != null && Game != TutorialCasinoGame.None;
        public static bool Owns(UnityEngine.Object owner) => Active && _owner == owner;
        public static bool Available => TutorialFlow.Guiding && !TutorialFlow.Progress.WelcomeWinUsed;

        public static void Fund(CharaSO wallet)
        {
            if (!Available || wallet == null || wallet.StarChip >= 100 || TutorialFlow.Progress.CasinoSupported) return;
            wallet.StarChip = 100;
            TutorialFlow.Progress.CasinoSupported = true;
            SaveManager.Instance.MarkDirty();
            UnityEngine.Object.FindFirstObjectByType<UIcanvasCtrl>()?.ApplyChipsHeldUI();
        }

        public static bool Begin(UnityEngine.Object owner, CharaSO wallet, TutorialCasinoGame game, Action cancel)
        {
            if (Owns(owner) && Game == game) return true;
            if (Owns(owner)) Cancel(owner);
            if (!Available || Active || wallet == null) return false;
            var data = TutorialFlow.Progress;
            Fund(wallet);
            if (wallet.StarChip < 10) return false;
            _owner = owner;
            _wallet = wallet;
            _cancel = cancel;
            _lastTableBalance = wallet.StarChip;
            Game = game;
            data.CasinoGame = (int)game;
            data.PendingCasinoRefund = 0;
            SaveManager.Instance.MarkDirty();
            TutorialFlow.RaiseChanged();
            return true;
        }

        /// <summary>CharaSOを直接控除するゲーム用。控除と同じ同期区間で呼ぶ。</summary>
        public static void Paid(UnityEngine.Object owner, int amount)
        {
            if (!Owns(owner) || amount <= 0) return;
            TutorialFlow.Progress.PendingCasinoRefund += amount;
            SaveManager.Instance.MarkDirty();
        }

        /// <summary>卓内残高を持つゲーム用。採掘など卓外の入金を上書きしない。</summary>
        public static bool SyncTableBalance(UnityEngine.Object owner, int tableBalance)
        {
            if (!Owns(owner)) return false;
            int delta = tableBalance - _lastTableBalance;
            _wallet.StarChip += delta;
            TutorialFlow.Progress.PendingCasinoRefund = Math.Max(0, TutorialFlow.Progress.PendingCasinoRefund - delta);
            _lastTableBalance = tableBalance;
            SaveManager.Instance.MarkDirty();
            return true;
        }

        public static void Settled(UnityEngine.Object owner, bool won)
        {
            if (!Owns(owner)) return;
            var data = TutorialFlow.Progress;
            data.PendingCasinoRefund = 0;
            data.CasinoGame = 0;
            data.WelcomeWinUsed = won;
            if (won) TutorialFlow.Record(TutorialQuestId.WinCasino);
            SaveManager.Instance.MarkDirty();
            UnityEngine.Object.FindFirstObjectByType<UIcanvasCtrl>()?.ApplyChipsHeldUI();
            ResetSession();
            SaveManager.Instance.SaveImmediateAsync().Forget();
            TutorialFlow.RaiseChanged();
        }

        /// <summary>既存の返金処理より前に呼ぶ。trueなら既存側は二重返金しない。</summary>
        public static bool Cancel(UnityEngine.Object owner)
        {
            if (!Owns(owner)) return false;
            var data = TutorialFlow.Progress;
            _wallet.StarChip += data.PendingCasinoRefund;
            data.PendingCasinoRefund = 0;
            data.CasinoGame = 0;
            SaveManager.Instance.MarkDirty();
            UnityEngine.Object.FindFirstObjectByType<UIcanvasCtrl>()?.ApplyChipsHeldUI();
            ResetSession();
            SaveManager.Instance.SaveImmediateAsync().Forget();
            TutorialFlow.RaiseChanged();
            return true;
        }

        public static void RequestCancel() { var cancel = _cancel; cancel?.Invoke(); }
        public static void ResetSession() { _owner = null; _wallet = null; _cancel = null; Game = TutorialCasinoGame.None; }
    }
}

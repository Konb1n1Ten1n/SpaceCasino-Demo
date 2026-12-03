using SpaceCasino.UI;
using SpaceCasino.Network;
using UnityEngine;

public partial class SaveManager
{
    public TutorialProgressData TutorialProgress => _currentSaveData?.TutorialProgress;
    public bool CanTrackTutorial => IsLoadCompleted && !IsSlotWriteSuppressed && !MultiplayerSession.IsActive;

    void RestoreTutorialProgress(bool titleShowcase)
    {
        TutorialCasino.ResetSession();
        if (titleShowcase || IsSlotWriteBlocked || MultiplayerSession.IsGuest) return;
        if (_currentSaveData.TutorialEnabled && _currentSaveData.TutorialProgress == null)
        {
            // 旧4項目の途中だったセーブだけを引き継ぐ。既存の完了セーブには開始しない。
            _currentSaveData.TutorialProgress = new TutorialProgressData
            {
                InitialNpcsGuaranteed = false,
                WelcomeWinUsed = false
            };
        }
        var progress = TutorialProgress;
        if (progress == null) return;
        if (progress.PendingCasinoRefund > 0 && _characterData != null)
        {
            // セーブ上の残高は控除後。未精算分だけ戻し、同じ記録から二度は返さない。
            _characterData.StarChip = (int)System.Math.Min(int.MaxValue,
                (long)_characterData.StarChip + progress.PendingCasinoRefund);
            _currentSaveData.StarChip = _characterData.StarChip;
            progress.PendingCasinoRefund = 0;
            MarkDirty();
        }
        progress.CasinoGame = 0;
    }

    public bool RecordTutorialQuest(TutorialQuestId id)
    {
        if (!CanTrackTutorial || !IsTutorialEnabled || TutorialProgress == null) return false;
        int flag = 1 << (int)id;
        if ((TutorialCompletedMask & flag) != 0) return true;
        SetTutorialCompletedMask(TutorialCompletedMask | flag);
        TutorialFlow.RaiseChanged();
        return true;
    }

    public void RecordTutorialIncome()
    {
        if (IsSlotWriteSuppressed || MultiplayerSession.IsActive || !IsTutorialEnabled || TutorialProgress == null) return;
        SetTutorialCompletedMask(TutorialCompletedMask | (1 << (int)TutorialQuestId.EarnIncome));
        TutorialFlow.RaiseChanged();
    }

    public void EnsureTutorialCasinoFunds()
    {
        TutorialCasino.Fund(_characterData);
    }

    public void SetTutorialPaused(bool paused)
    {
        if (!CanTrackTutorial || !IsTutorialEnabled || TutorialProgress == null) return;
        TutorialProgress.Paused = paused;
        if (paused) TutorialCasino.RequestCancel();
        TutorialFlow.RefreshMiningPause();
        MarkDirty();
        TutorialFlow.RaiseChanged();
    }
}

using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using SpaceCasino.Network;
using SpaceCasino.NPC;
using TextImport;
using UnityEngine;

namespace SpaceCasino.Story
{
    public sealed partial class StoryDirector
    {
        const int EndingBroadcastLength = 6;
        const int RegimeFallsAfterLine = 3;

        bool _endingBroadcastRunning;
        bool _endingMonumentsHidden;
        StoryTextEntry[] _endingBroadcast;
        string _stage3LineToResume;
        object _stage3LineSave;
        object _endingSaveFailedFor;

        static bool HasStoryViewFocus => Application.isEditor || Application.isFocused;

        void OnApplicationFocus(bool focused)
        {
            if (!focused && !Application.isEditor && _bubble != null &&
                (_endingBroadcastRunning || (_isRunning && HasStage3LineToResume(SaveManager.Instance))))
                _bubble.HideImmediate();
        }

        bool HasStage3LineToResume(SaveManager save) =>
            !string.IsNullOrEmpty(_stage3LineToResume) && save != null && save.StoryStageIndex == 3 &&
            ReferenceEquals(_stage3LineSave, save.StorySaveIdentity);

        static bool HasPendingEndingBroadcast(SaveManager save) =>
            save.EndingBroadcastLinesShown is >= 0 and < EndingBroadcastLength;

#if SPACECASINO_DEBUG
        internal static bool CanPlayEndingPreview =>
            s_Instance != null && s_Instance.CanStartEndingWork(SaveManager.Instance);

        internal static bool TryPlayEndingPreview()
        {
            if (!CanPlayEndingPreview) return false;

            StoryDirector director = s_Instance;
            director.RunEndingBroadcastAsync(
                SaveManager.Instance, director.GetCancellationTokenOnDestroy(), preview: true).Forget();
            return true;
        }

        internal void CancelEndingPreview()
        {
            if (SaveManager.Instance?.IsEndingPreviewPlaying == true && _bubble != null)
                _bubble.HideImmediate();
        }
#endif

        async UniTaskVoid WatchEndingAsync(CancellationToken token)
        {
            _endingBroadcast = ResolveEndingBroadcast();

            try
            {
                while (true)
                {
                    await UniTask.WaitUntil(HasEndingWork, cancellationToken: token);

                    SaveManager save = SaveManager.Instance;
                    ApplyEndingMonuments(save);

                    if (CanInitializeEndingClock(save))
                        save.RecordStoryCaptureTime();

                    if (CanResumeStage3Line(save))
                    {
                        RunOneAsync(false, token).Forget();
                        continue;
                    }

                    if (CanStartEndingWork(save) && (HasPendingEndingBroadcast(save) || CanBeginEnding(save)))
                        await RunEndingBroadcastAsync(save, token);
                }
            }
            catch (OperationCanceledException)
            {
                // シーン破棄時は保存済みの続きから再開する。
            }
        }

        bool HasEndingWork()
        {
            if (!isActiveAndEnabled || _endingBroadcastRunning) return false;
            SaveManager save = SaveManager.Instance;
            if (_ui != null && _ui.CasinoPlanet != null &&
                ShouldHideEndingMonuments(save) != _endingMonumentsHidden)
                return true;

            return CanInitializeEndingClock(save) || CanResumeStage3Line(save) ||
                (CanStartEndingWork(save) && (HasPendingEndingBroadcast(save) || CanBeginEnding(save)));
        }

        bool CanInitializeEndingClock(SaveManager save) =>
            IsStoryPlaySession(save) && save.StoryStageIndex < 4 && !save.LastStoryCapturePlayTime.HasValue &&
            _ui != null && _ui.CanPresentStoryEnding;

        bool CanRunStoryNow(SaveManager save) =>
            IsStoryPlaySession(save) && _bubble != null && _ui != null && HasStoryViewFocus &&
            !_isRunning && !_bubble.IsShowing && !_ui.IsInGameJoinConfirmationOpen && _ui.CanPresentStoryEnding;

        bool CanResumeStage3Line(SaveManager save) =>
            HasStage3LineToResume(save) && CanRunStoryNow(save);

        bool CanStartEndingWork(SaveManager save) =>
            !_endingBroadcastRunning && !MultiplayerSession.IsActive &&
            _endingBroadcast != null && !NPCBrain.HasPendingCapture &&
            CanRunStoryNow(save);

        static bool IsStoryPlaySession(SaveManager save) =>
            save != null && save.CanTrackStoryProgress && save.IsPlaySessionActive &&
            !UIcanvasCtrl.IsTitleScreenActive;

        bool CanBeginEnding(SaveManager save)
        {
            if (save.StoryStageIndex != 3 || save.EndingBroadcastLinesShown.HasValue ||
                save.LastStoryCapturePlayTime is not double lastCapture)
                return false;

            _progress.EnsureLoadedForCurrentSlot();
            return save.StoryStage3CompletedPlayTime is double stage3Complete &&
                save.StoryPlayTime - Math.Max(lastCapture, stage3Complete) >= _config.EndingCaptureFreeSeconds &&
                _progress.RemainingInBundle(StoryBundle.Stage3) == 0;
        }

        async UniTask RunEndingBroadcastAsync(SaveManager save, CancellationToken token, bool preview = false)
        {
            var slot = save.StorySaveIdentity;
            UIcanvasCtrl ui = _ui;
            (Transform tower, Transform gate) = preview ? FindEndingMonuments() : (null, null);
            bool towerWasActive = tower != null && tower.gameObject.activeSelf;
            bool gateWasActive = gate != null && gate.gameObject.activeSelf;
            _endingBroadcastRunning = true;
            if (!preview) _hasPendingCapture = false;

            try
            {
#if SPACECASINO_DEBUG
                if (preview) save.SetEndingPreviewPlaying(true);
#endif
                ui.BeginStoryEndingInputBlock();
                if (preview)
                {
                    SetEndingMonumentActive(tower, true);
                    SetEndingMonumentActive(gate, true);
                }
                else if (!save.EndingBroadcastLinesShown.HasValue)
                {
                    save.SetEndingBroadcastProgress(0, false);
                    await SaveEndingProgressAsync(save);
                }

                int linesShown = preview ? 0 : save.EndingBroadcastLinesShown.GetValueOrDefault();
                for (int index = linesShown; index < _endingBroadcast.Length; index++)
                {
                    if (!IsCurrentEndingSession(save, slot)) return;

                    StoryTextEntry entry = _endingBroadcast[index];
                    string body = _table.GetText(entry.Key, ui.CurrentLanguage);
                    _bubble.SetSourceKeys(string.Empty, entry.Key);
                    _bubble.SetLayout(StoryBubbleLayout.InGame);
                    bool finished = await _bubble.ShowAsync(
                        string.Empty, body, _config.ResolveDisplaySeconds(body), token);
                    if (!finished || !IsCurrentEndingSession(save, slot)) return;

                    int completed = index + 1;
                    bool regimeFell = completed == RegimeFallsAfterLine;
                    if (preview)
                    {
                        if (regimeFell)
                        {
                            SetEndingMonumentActive(tower, false);
                            SetEndingMonumentActive(gate, false);
                        }
                        continue;
                    }

                    save.SetEndingBroadcastProgress(completed, regimeFell);
                    if (regimeFell)
                    {
                        _progress.LoadFromSave();
                        ApplyEndingMonuments(save);
                    }

                    await SaveEndingProgressAsync(save);
                }
            }
            finally
            {
                if (preview)
                {
                    SetEndingMonumentActive(tower, towerWasActive);
                    SetEndingMonumentActive(gate, gateWasActive);
                }
                else
                    _lastShownUnscaledTime = Time.unscaledTime;
#if SPACECASINO_DEBUG
                if (preview && save != null) save.SetEndingPreviewPlaying(false);
#endif
                _endingBroadcastRunning = false;
                if (ui != null) ui.EndStoryEndingInputBlock();
            }
        }

        bool IsCurrentEndingSession(SaveManager save, object slot) =>
            isActiveAndEnabled && _ui != null && _bubble != null && HasStoryViewFocus &&
            ReferenceEquals(save, SaveManager.Instance) && IsStoryPlaySession(save) && !MultiplayerSession.IsActive &&
            ReferenceEquals(slot, save.StorySaveIdentity);

        async UniTask SaveEndingProgressAsync(SaveManager save)
        {
            object slot = save.StorySaveIdentity;
            if (ReferenceEquals(_endingSaveFailedFor, slot)) return;

            if (!await save.SaveAsync() && ReferenceEquals(slot, save.StorySaveIdentity))
            {
                // 書き込み先を開けない状態で放送ごとに再試行すると、同じバックアップが増える。
                // 以後の保存は通常のオートセーブと手動セーブに委ねる。
                _endingSaveFailedFor = slot;
                save.MarkDirty();
            }
        }

        static bool ShouldHideEndingMonuments(SaveManager save) =>
            save != null && save.CanTrackStoryProgress && save.StoryStageIndex >= 4 && !MultiplayerSession.IsActive;

        void ApplyEndingMonuments(SaveManager save)
        {
            bool hidden = ShouldHideEndingMonuments(save);
            if (hidden == _endingMonumentsHidden || _ui == null || _ui.CasinoPlanet == null) return;

            (Transform tower, Transform gate) = FindEndingMonuments();
            SetEndingMonumentActive(tower, !hidden);
            SetEndingMonumentActive(gate, !hidden);
            _endingMonumentsHidden = hidden;
        }

        (Transform tower, Transform gate) FindEndingMonuments()
        {
            // 配置ツールが付ける名前で、カジノ惑星直下の対象だけを切り替える。
            if (_ui == null || _ui.CasinoPlanet == null) return (null, null);
            Transform casino = _ui.CasinoPlanet.transform;
            return (casino.Find("Watchtower_Regime"), casino.Find("Gate_Regime"));
        }

        static void SetEndingMonumentActive(Transform monument, bool active)
        {
            if (monument != null) monument.gameObject.SetActive(active);
        }

        StoryTextEntry[] ResolveEndingBroadcast()
        {
            if (_table == null || _config == null) return null;
            var lines = new StoryTextEntry[EndingBroadcastLength];
            int count = 0;
            foreach (StoryTextEntry entry in _table.GetBundle(StoryBundle.Stage4, StoryTrack.News))
            {
                if (entry == null || !entry.IsEndingBroadcast) continue;
                int index = entry.OrderIndexInGroup;
                if (index < 0 || index >= lines.Length || lines[index] != null ||
                    !entry.IsDrawable || string.IsNullOrEmpty(_table.GetText(entry.Key, LocalizationLanguage.JP)))
                    break;

                lines[index] = entry;
                count++;
            }

            if (count == lines.Length) return lines;
            return null;
        }

    }
}

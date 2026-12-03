using SpaceCasino.Network;
using UnityEngine;

namespace SpaceCasino.PlanetEnvironment.HomePlanet
{
    public sealed partial class HomePlanetTerrainApplier
    {
        // 非同期集計の開始後に表示条件が変わった場合、その古い結果を適用しない。
        int _growthEvaluationRevision;

        /// <summary>訪問解放に使う段階。通常は保存済み最高段階、一時指定中だけ指定段階を使う。</summary>
        public static int ResolveOwnVisitGrowthStage()
        {
            var save = SaveManager.Instance;
#if SPACECASINO_DEBUG
            var planet = save != null ? save.GetPlanetCtrl() : null;
            if (planet != null && planet.TryGetComponent<HomePlanetTerrainApplier>(out var terrain) &&
                terrain.DebugGrowthStageOverride >= 0) return terrain.DebugGrowthStageOverride;
#endif
            return save != null ? save.MaxReachedGrowthStage : 0;
        }

        partial void InitializeGrowthDebug();
        partial void DisposeGrowthDebug();

        // 受信した表示の追従は通常ビルドでも必要。ローカルの指定操作だけをデバッグ定義に限定する。
        PlanetCtrl _debugVisualPlanet;

        partial void InitializeGrowthDebug()
        {
#if SPACECASINO_DEBUG
            MultiplayerSession.OnGuestJoinStarted += ResetDebugGrowthForGuest;
#endif
            OnTerrainEdited += RefreshDebugVegetationAfterTerrainEdit;
            if (TryGetComponent<PlanetCtrl>(out var planet))
            {
                _debugVisualPlanet = planet;
                planet.OnPlacementVisualChanged += RefreshDebugVegetationAfterTerrainEdit;
            }
        }

        partial void DisposeGrowthDebug()
        {
#if SPACECASINO_DEBUG
            MultiplayerSession.OnGuestJoinStarted -= ResetDebugGrowthForGuest;
#endif
            OnTerrainEdited -= RefreshDebugVegetationAfterTerrainEdit;
            if (!ReferenceEquals(_debugVisualPlanet, null))
                _debugVisualPlanet.OnPlacementVisualChanged -= RefreshDebugVegetationAfterTerrainEdit;
            _debugVisualPlanet = null;
            ClearDebugVegetation();
        }

        void RefreshDebugVegetationAfterTerrainEdit()
        {
            if (_hasAppliedGrowthState && _appliedGrowthState.IsDebugOverride)
                RefreshDebugVegetation(_appliedGrowthState);
        }

        bool TryApplyDebugGrowthState(HomePlanetGrowthState normalState)
        {
#if SPACECASINO_DEBUG
            if (_debugGrowthStage >= 0 && !MultiplayerSession.IsGuest)
            {
                // 通常の建築更新だけがこの入口へ来る。指定操作の値を到達・報酬に混ぜない。
                SaveManager.Instance?.ReportGrowthStageReached(normalState.StageIndex);
                ResolveCutscene()?.GrantPendingRewards(normalState.StageIndex);
                _normalStageBeforeDebug = Mathf.Max(_normalStageBeforeDebug, normalState.StageIndex);
                ApplyGrowthStateImmediate(CreateDebugGrowthState(_debugGrowthStage, normalState.GreenPoints),
                    CurrentGrowthStage, false);
                return true;
            }
#endif
            return false;
        }

#if SPACECASINO_DEBUG
        int _debugGrowthStage = -1;
        int _normalStageBeforeDebug = -1;
        public int DebugGrowthStageOverride => _debugGrowthStage;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void ResetGrowthDebugForPlay() => ResetGrowthDebugOverrides(false);

        // 自惑星の帰還用キャッシュが採られる前に、表示だけ通常状態へ戻す。ゲストの保存は行わない。
        void ResetDebugGrowthForGuest() => ResetDebugGrowthOverride(true, false);

        /// <summary>ロード・タイトル復帰用。通常の惑星移動やパネルを閉じたときは呼ばない。</summary>
        public static bool ResetGrowthDebugOverrides(bool restoreVisuals)
        {
            bool changed = false;
            foreach (var terrain in FindObjectsByType<HomePlanetTerrainApplier>(
                FindObjectsInactive.Include, FindObjectsSortMode.None))
                changed |= terrain.ResetDebugGrowthOverride(restoreVisuals);
            return changed;
        }

        /// <summary>公開操作の可否はUI表示時と適用時の両方で確認する。</summary>
        public bool CanChangeDebugGrowth(out string reason)
        {
            var save = SaveManager.Instance;
            var ui = CameraManager.Instance != null ? CameraManager.Instance.UICanvasCtrl : null;
            if (MultiplayerSession.IsGuest) reason = "ゲストはホストの緑化状態を使用します";
            else if (save == null || !save.IsLoadCompleted || save.IsTitleShowcaseSession)
                reason = "セーブの読み込み完了を待ってください";
            else if (ui == null || UIcanvasCtrl.IsTitleScreenActive || !ui.IsAtHomePlanet || ui.IsMovingToPlanet)
                reason = "自分のホーム惑星へ到着してから操作してください";
            else if (save.GetPlanetCtrl() == null || save.GetPlanetCtrl().gameObject != gameObject ||
                !save.GetPlanetCtrl().IsReady || !IsApplied || !isActiveAndEnabled ||
                _terrainResult == null || _profile == null || !_profile.EnableGrowth || CurrentGrowthStage < 0)
                reason = "ホーム惑星の準備完了を待ってください";
            else if (_growthRefreshPending || _hasPendingLevelUp || !IsGrowthVisualSettled)
                reason = "緑化演出の完了を待ってください";
            else if (VegetationFieldInfo == null || _grassMeshes == null || _grassMeshes.Length == 0)
                reason = "植生描画の設定を確認してください";
            else { reason = string.Empty; return true; }
            return false;
        }

        public bool TrySetDebugGrowthStage(int stage, out string reason)
        {
            if (!CanChangeDebugGrowth(out reason)) return false;
            if (stage < 0 || stage > 4 || stage >= _profile.GrowthThresholds.Count ||
                stage >= _profile.GrowthLakeFillRatios.Count || stage >= _profile.GrowthVegetationMultipliers.Count ||
                stage >= _profile.GrowthGreenness.Count)
            { reason = "指定した段階のプロファイルがありません"; return false; }

            if (_debugGrowthStage < 0) _normalStageBeforeDebug = CurrentGrowthStage;
            _debugGrowthStage = stage;
            _growthEvaluationRevision++;
            // 到達記録・基準点・報酬・カットシーンには、一時指定値を渡さない。
            ApplyGrowthStateImmediate(CreateDebugGrowthState(stage,
                SaveManager.Instance.CalculateSelfBuiltGreenPointsImmediate()), CurrentGrowthStage, false);
            RefreshNativeVisitGrowthStage();
            return true;
        }

        public bool TryClearDebugGrowthStage(out string reason)
        {
            if (!CanChangeDebugGrowth(out reason)) return false;
            if (_debugGrowthStage < 0) return true;
            int previousNormalStage = _normalStageBeforeDebug;
            ResetDebugGrowthOverride(false);
            // 一時指定中に通常建築で増えた実ポイントは、通常の到達・報酬処理へ戻す。
            ApplyGrowthState(EvaluateNormalGrowthNow(), previousNormalStage);
            RefreshNativeVisitGrowthStage();
            return true;
        }

        static void RefreshNativeVisitGrowthStage()
        {
            SpaceCasino.RabbitHomeworld.RabbitHomeworldController.Instance?.RefreshVisitGrowthStage();
            SpaceCasino.RabbitHomeworld.RabbitHomeworldController.Snagon?.RefreshVisitGrowthStage();
        }

        HomePlanetGrowthState EvaluateNormalGrowthNow() => HomePlanetGrowth.Evaluate(
            SaveManager.Instance.CalculateSelfBuiltGreenPointsImmediate(), _profile,
            SaveManager.Instance.MaxReachedGrowthStage);

        bool ResetDebugGrowthOverride(bool restoreVisuals, bool recordNormalProgress = true)
        {
            if (_debugGrowthStage < 0) return false;
            _debugGrowthStage = -1;
            _normalStageBeforeDebug = -1;
            _growthEvaluationRevision++;
            ClearDebugVegetation();
            if (restoreVisuals && SaveManager.Instance != null &&
                SaveManager.Instance.IsLoadCompleted && _terrainResult != null && _profile != null)
            {
                var state = EvaluateNormalGrowthNow();
                // タイトル復帰では演出を再開せず、実際に到達した分だけ既存の受領記録で回収する。
                if (recordNormalProgress && !MultiplayerSession.IsGuest)
                {
                    SaveManager.Instance.ReportGrowthStageReached(state.StageIndex);
                    ResolveCutscene()?.GrantPendingRewards(state.StageIndex);
                }
                ApplyGrowthStateImmediate(state, CurrentGrowthStage, false);
            }
            RefreshNativeVisitGrowthStage();
            return true;
        }

        HomePlanetGrowthState CreateDebugGrowthState(int stage, int points) => new HomePlanetGrowthState
        {
            StageIndex = stage,
            StageProgress = 0f,
            LakeFillRatio = _profile.GrowthLakeFillRatios[stage],
            VegetationMultiplier = _profile.GrowthVegetationMultipliers[stage],
            Greenness = _profile.GrowthGreenness[stage],
            GreenPoints = points,
            IsDebugOverride = true
        };
#endif
    }
}

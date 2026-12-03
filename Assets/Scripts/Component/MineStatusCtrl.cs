using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using SpaceCasino.NPC;
using TextImport;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// NPC採掘一覧の1行エントリーを制御するコンポーネント。
/// MiningUI.MineStatusListParent に Instantiate して使用する。
/// </summary>
public class MineStatusCtrl : MonoBehaviour
{
    [Header("一覧行 UI")]
    [Tooltip("NPCアイコン")]
    [SerializeField] private Image _iconImage;
    [Tooltip("NPC名 TMP")]
    [SerializeField] private TextMeshProUGUI _nameTMP;
    [Tooltip("採掘進行インジケーター Image（material の '_FillAmount' float を 0〜1 で制御）")]
    [SerializeField] private Image _indicatorImage;
    [Tooltip("残り時間 TMP")]
    [SerializeField] private TextMeshProUGUI _durationTMP;
    [Tooltip("獲得チップ数 TMP")]
    [SerializeField] private TextMeshProUGUI _chipTMP;
    [Tooltip("採掘開始／完了ボタン")]
    [SerializeField] private Button _actionButton;
    [Tooltip("採掘ボタンのラベル TMP")]
    [SerializeField] private TextMeshProUGUI _actionButtonTMP;
    [Tooltip("採掘中ラベル用 TextDataSO")]
    [SerializeField] private TextDataSO _miningLabelText;
    [Tooltip("開始ラベル用 TextDataSO")]
    [SerializeField] private TextDataSO _startLabelText;
    [Tooltip("完了ラベル用 TextDataSO")]
    [SerializeField] private TextDataSO _completedLabelText;
    [Tooltip("自動採掘中ラベル用 TextDataSO（AutomaticMining 有効時の採掘中に表示）")]
    [SerializeField] private TextDataSO _autoMiningLabelText;

    [Tooltip("台帳行の見た目制御（選択反転・▸マーカー）。未設定なら見た目制御は行わない")]
    [SerializeField] private RetroLedgerRow _row;

    // ── 内部状態 ───────────────────────────────────────────────────────────

    private string _npcId;
    private NpcRuntimeData _runtimeData;
    private MiningSiteSO _miningSite;
    private CharaSO _playerData;
    private LocalizationLanguage _lang;

    // インジケーター用の専用マテリアルインスタンス（共有マテリアルを汚染しない）
    private Material _indicatorMat;
    private static readonly int _indicatorId = Shader.PropertyToID("_FillAmount");
    private static readonly int _lifeRatioId = Shader.PropertyToID("_LifeRatio");

    private Tween _indicatorTween;
    private Tween _timerTween;
    private bool _isMining;
    private bool _isDestroying;
    private CancellationTokenSource _miningWaitCts;

    /// <summary>このエントリーが表す NpcId</summary>
    public string NpcId => _npcId;

    /// <summary>採掘完了時に UIcanvasCtrl へ通知するコールバック（chipDelta を渡す）</summary>
    public Action<MineStatusCtrl, int> OnMiningCompleted;

    /// <summary>このエントリーが選択されたときに呼ばれるコールバック</summary>
    public Action<MineStatusCtrl> OnSelected;

    // ── 初期化 ────────────────────────────────────────────────────────────

    private void Awake()
    {
        if (_indicatorImage != null && _indicatorImage.material != null)
        {
            _indicatorMat = new Material(_indicatorImage.material);
            _indicatorImage.material = _indicatorMat;
        }

        var rootButton = GetComponent<Button>();
        if (rootButton != null)
            rootButton.onClick.AddListener(() => OnSelected?.Invoke(this));
    }

    private void OnDestroy()
    {
        PrepareForDestroy();

        if (_indicatorMat != null)
        {
            Destroy(_indicatorMat);
            _indicatorMat = null;
        }
    }

    public void PrepareForDestroy()
    {
        _isDestroying = true;
        CancelMiningWait();
        KillMiningTweens();
        OnMiningCompleted = null;
        OnSelected = null;
    }

    /// <summary>この行が選択中かどうかを見た目に反映する（UIcanvasCtrl から呼ばれる）。</summary>
    public void SetRowSelected(bool selected)
    {
        if (_row != null)
            _row.SetSelected(selected);
    }

    /// <summary>
    /// エントリーを初期化する。Setup 後に RestoreOrApply() を呼ぶこと。
    /// </summary>
    /// <param name="runtimeData">このNPCの採掘ランタイムデータ</param>
    /// <param name="npcDataSO">表示名・アイコンの取得元</param>
    /// <param name="miningSite">速度アップ倍率など全体設定</param>
    /// <param name="playerData">チップ加減算先</param>
    /// <param name="lang">現在の表示言語</param>
    public void Setup(NpcRuntimeData runtimeData, NpcDataSO npcDataSO, MiningSiteSO miningSite, CharaSO playerData, LocalizationLanguage lang)
    {
        _runtimeData = runtimeData;
        _npcId = runtimeData.NpcId;
        _miningSite = miningSite;
        _playerData = playerData;
        _lang = lang;

        if (_iconImage != null)
            _iconImage.sprite = npcDataSO != null ? npcDataSO.MiningIcon : null;

        if (_nameTMP != null)
            _nameTMP.text = runtimeData.StaffRegistrationNumber > 0
                ? $"No. {runtimeData.StaffRegistrationNumber:0000}"
                : (npcDataSO != null ? npcDataSO.GetDisplayName((int)lang) : _npcId);

        if (_chipTMP != null)
            _chipTMP.text = runtimeData.MiningChip.ToString();

        ApplyLifeRatio();
    }

    /// <summary>
    /// セーブデータを見て採掘進行中であれば復元、未開始であれば Idle 状態を表示する。
    /// </summary>
    public void RestoreOrApply()
    {
        if (_isDestroying || _runtimeData == null) return;
        if (RefreshTutorialMiningPause()) return;

        if (_runtimeData.IsMining)
        {
            RestoreMiningProgress();
        }
        else
        {
            float duration = GetEffectiveDuration();
            SetDurationText(duration);

            bool canAutoStart = _miningSite != null && _miningSite.AutomaticMining && !_runtimeData.IsLifespanExpired;
            if (canAutoStart)
                StartMining();
            else
                SetActionState(ActionState.Idle);
        }
    }

    // ── 採掘開始 ──────────────────────────────────────────────────────────

    /// <summary>
    /// このNPCの採掘を開始する。
    /// </summary>
    public async void StartMining()
    {
        if (RefreshTutorialMiningPause()) return;
        if (_isDestroying || _isMining || _runtimeData == null) return;
        _isMining = true;
        // タイトル画面表示中（自動採掘の復元・自動継続で開始する場合）は採掘開始音を鳴らさない
        if (!UIcanvasCtrl.IsTitleScreenActive)
            AudioManager.Instance.PlaySE(SeType.MiningStart);

        _runtimeData.MiningStartTimestampUtc = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        // ⚠️ MarkDirty を忘れないこと。NpcRuntimeData は素のフィールドで、
        //    CharaSO や MiningSiteSO のようにセッターでダーティ化されない。
        //    下の即時セーブがディスクへ届く前に終了されると、_isDirty が立っていないせいで
        //    OnApplicationQuit の同期セーブにも拾われず、採掘開始時刻が丸ごと失われる
        SaveManager.Instance?.MarkDirty();

        float duration = GetEffectiveDuration();
        RunMiningTweens(duration, duration);

        SetActionState(ActionState.Mining);
        CancellationToken token = ResetMiningWaitToken();

        try
        {
            if (SaveManager.Instance != null)
                await SaveManager.Instance.SaveImmediateAsync();

            if (_isDestroying || token.IsCancellationRequested) return;

        // Tween 完了を待つ
            await UniTask.Delay(
                TimeSpan.FromSeconds(duration),
                DelayType.DeltaTime,
                PlayerLoopTiming.Update,
                token);

            if (_isDestroying || token.IsCancellationRequested) return;
            FinishMining(duration);
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>案内中断・マルチ参加中は短縮サイクルの残り時間を保存して待機する。</summary>
    public bool IsTutorialMining => _runtimeData?.TutorialMiningSeconds > 0;

    public bool RefreshTutorialMiningPause()
    {
        if (_runtimeData == null || _runtimeData.TutorialMiningSeconds <= 0) return false;
        bool paused = SpaceCasino.Network.MultiplayerSession.IsActive || SpaceCasino.UI.TutorialFlow.Progress?.Paused == true;
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (paused)
        {
            if (_runtimeData.TutorialMiningPausedUtc < 0) _runtimeData.TutorialMiningPausedUtc = now;
            CancelMiningWait();
            KillMiningTweens();
            _isMining = false;
            SaveManager.Instance?.MarkDirty();
            return true;
        }
        if (_runtimeData.TutorialMiningPausedUtc >= 0)
        {
            if (_runtimeData.IsMining)
                _runtimeData.MiningStartTimestampUtc += Math.Max(0, now - _runtimeData.TutorialMiningPausedUtc);
            _runtimeData.TutorialMiningPausedUtc = -1;
            SaveManager.Instance?.MarkDirty();
        }
        return false;
    }

    private CancellationToken ResetMiningWaitToken()
    {
        CancelMiningWait();
        _miningWaitCts = CancellationTokenSource.CreateLinkedTokenSource(this.GetCancellationTokenOnDestroy());
        return _miningWaitCts.Token;
    }

    private void CancelMiningWait()
    {
        if (_miningWaitCts == null) return;

        if (!_miningWaitCts.IsCancellationRequested)
            _miningWaitCts.Cancel();

        _miningWaitCts.Dispose();
        _miningWaitCts = null;
    }

    private async UniTaskVoid WaitForMiningCompletionAsync(float remaining, float totalDuration, CancellationToken token)
    {
        try
        {
            await UniTask.Delay(
                TimeSpan.FromSeconds(remaining),
                DelayType.DeltaTime,
                PlayerLoopTiming.Update,
                token);

            if (_isDestroying || token.IsCancellationRequested) return;
            FinishMining(totalDuration);
        }
        catch (OperationCanceledException)
        {
        }
    }

    // ── 採掘復元 ──────────────────────────────────────────────────────────

    private void RestoreMiningProgress()
    {
        float totalDuration = GetEffectiveDuration();
        float elapsed = (float)(DateTimeOffset.UtcNow.ToUnixTimeSeconds() - _runtimeData.MiningStartTimestampUtc);
        float remaining = Mathf.Max(0f, totalDuration - elapsed);

        if (remaining <= 0f)
        {
            if (_runtimeData.TutorialMiningSeconds > 0)
            {
                float normalDuration = GetNormalDuration();
                int extra = Mathf.FloorToInt(Mathf.Max(0f, elapsed - totalDuration) / normalDuration);
                if (_runtimeData.LifespanSec > 0)
                    extra = Mathf.Min(extra, Mathf.Max(0, Mathf.FloorToInt(
                        (_runtimeData.LifespanSec - _runtimeData.TotalWorkedSec - totalDuration) / normalDuration)));
                float worked = totalDuration + extra * normalDuration;
                FinishMining(normalDuration, 1 + extra, worked, _runtimeData.MiningStartTimestampUtc + (long)worked);
                return;
            }
            // オフライン中に完了していた（AutomaticMining有効時は複数サイクル分をまとめて精算する）
            int cycles = ResolveOfflineCompletedCycles(totalDuration, elapsed);
            if (cycles > 0)
            {
                FinishMining(totalDuration, cycles);
            }
            else
            {
                // 稼働限界に既に達しているため精算せず採掘を打ち切る
                _runtimeData.MiningStartTimestampUtc = -1L;
                // ⚠️ ここも MarkDirty が要る（StartMining と同じ理由）。
                //    打ち切りを保存し損ねると、次回起動でまた同じ判定をやり直す
                SaveManager.Instance?.MarkDirty();
                _isMining = false;
                SetIndicatorDirect(1f);
                SetDurationText(0f);
                ApplyLifeRatio();
                SetActionState(ActionState.Idle);
            }
            return;
        }

        _isMining = true;
        float progress = 1f - (remaining / totalDuration);
        SetIndicatorDirect(1f - progress);
        RunMiningTweens(remaining, remaining);
        WaitForMiningCompletionAsync(remaining, totalDuration, ResetMiningWaitToken()).Forget();
        SetActionState(ActionState.Mining);
    }

    /// <summary>
    /// オフライン中（アプリ非起動中）に完了した採掘サイクル数を算出する。
    /// AutomaticMining が無効な場合は従来どおり常に1サイクルとして扱う。
    /// AutomaticMining が有効な場合は経過時間から完了サイクル数を求め、稼働限界の残り容量で頭打ちにする。
    /// </summary>
    private int ResolveOfflineCompletedCycles(float totalDuration, float elapsed)
    {
        bool isAuto = _miningSite != null && _miningSite.AutomaticMining;
        if (!isAuto) return 1;

        int completedCycles = Mathf.Max(1, Mathf.FloorToInt(elapsed / totalDuration));

        if (_runtimeData.LifespanSec <= 0L) return completedCycles;

        long remainingCapacitySec = Math.Max(0L, _runtimeData.LifespanSec - _runtimeData.TotalWorkedSec);
        int maxCyclesByLifespan = Mathf.FloorToInt(remainingCapacitySec / totalDuration);
        return Mathf.Min(completedCycles, maxCyclesByLifespan);
    }

    // ── 採掘完了 ──────────────────────────────────────────────────────────

    private void FinishMining(float totalDuration, int cycles = 1, float workedSeconds = -1f, long nextStartTimestamp = -1)
    {
        if (_isDestroying || _runtimeData == null || cycles <= 0) return;

        int chip = _runtimeData.MiningChip * cycles;
        if (_playerData != null)
            _playerData.StarChip += chip;
        // タイトル画面表示中は採掘完了の通知音を鳴らさない（チップ加算・UI更新は継続する）
        if (!UIcanvasCtrl.IsTitleScreenActive)
            AudioManager.Instance.PlaySE(SeType.MiningComplete);

        _runtimeData.TotalWorkedSec += workedSeconds >= 0 ? (long)workedSeconds : (long)totalDuration * cycles;
        _runtimeData.TutorialMiningSeconds = 0;
        if (chip > 0 && _playerData != null)
            SaveManager.Instance?.RecordTutorialIncome();
        _runtimeData.MiningStartTimestampUtc = -1L;
        // ⚠️ MarkDirty を忘れないこと。上の StarChip 加算が CharaSO のセッター経由で
        //    ダーティ化してくれるのは chip が実際に増えたときだけで、
        //    chip==0・_playerData==null・体験版のチップ上限クランプでは効かない。
        //    その場合、完了サイクルと TotalWorkedSec の加算が終了時セーブにも拾われず消える
        SaveManager.Instance?.MarkDirty();

        _isMining = false;
        CancelMiningWait();
        KillMiningTweens();

        SetIndicatorDirect(1f);
        SetDurationText(0f);
        ApplyLifeRatio();

        // AutomaticMining が有効かつ稼働限界に達していなければ、ボタン待ちにせず次サイクルへ自動継続する
        bool canAutoContinue = _miningSite != null && _miningSite.AutomaticMining && !_runtimeData.IsLifespanExpired;
        if (canAutoContinue)
        {
            StartMining();
            if (nextStartTimestamp >= 0 && _runtimeData.IsMining)
            {
                _runtimeData.MiningStartTimestampUtc = nextStartTimestamp;
                RestoreMiningProgress();
            }
        }
        else
            SetActionState(ActionState.Idle);

        OnMiningCompleted?.Invoke(this, chip);

        SaveManager.Instance?.SaveImmediateAsync().Forget();
    }

    // ── Tween ────────────────────────────────────────────────────────────

    private void RunMiningTweens(float remaining, float tweenDuration)
    {
        KillMiningTweens();

        float startValue = _indicatorMat != null ? _indicatorMat.GetFloat(_indicatorId) : 1f;
        _indicatorTween = DOTween.To(
            () => startValue,
            x =>
            {
                if (_isDestroying) return;
                startValue = x;
                SetIndicatorDirect(x);
            },
            0f, tweenDuration)
            .SetEase(Ease.Linear)
            .SetTarget(this);

        float timer = remaining;
        _timerTween = DOTween.To(() => timer, x =>
        {
            if (_isDestroying) return;
            timer = x;
            SetDurationText(x);
        }, 0f, tweenDuration)
            .SetEase(Ease.Linear)
            .SetTarget(this);
    }

    private void KillMiningTweens()
    {
        Tween indicatorTween = _indicatorTween;
        Tween timerTween = _timerTween;

        _indicatorTween = null;
        _timerTween = null;

        KillTween(indicatorTween);
        KillTween(timerTween);
    }

    private static void KillTween(Tween tween)
    {
        if (tween != null && tween.IsActive())
            tween.Kill(false);
    }

    // ── ボタン状態 ────────────────────────────────────────────────────────

    public enum ActionState { Idle, Mining, Completed }

    private void SetActionState(ActionState state)
    {
        if (_actionButton == null) return;

        _actionButton.onClick.RemoveAllListeners();

        switch (state)
        {
            case ActionState.Idle:
                _actionButton.interactable = true;
                if (_actionButtonTMP != null && _startLabelText != null)
                    _actionButtonTMP.text = _startLabelText.GetText(_lang);
                _actionButton.onClick.AddListener(StartMining);
                break;

            case ActionState.Mining:
                _actionButton.interactable = false;
                bool isAutoMining = _miningSite != null && _miningSite.AutomaticMining;
                TextDataSO miningLabel = isAutoMining && _autoMiningLabelText != null ? _autoMiningLabelText : _miningLabelText;
                if (_actionButtonTMP != null && miningLabel != null)
                    _actionButtonTMP.text = miningLabel.GetText(_lang);
                break;

            case ActionState.Completed:
                _actionButton.interactable = true;
                if (_actionButtonTMP != null && _completedLabelText != null)
                    _actionButtonTMP.text = _completedLabelText.GetText(_lang);
                _actionButton.onClick.AddListener(StartMining);
                break;
        }
    }

    /// <summary>
    /// 外部から言語が変わったときにラベルを更新する。
    /// </summary>
    public void ApplyLanguage(LocalizationLanguage lang)
    {
        _lang = lang;
        if (_nameTMP != null && NpcSpawnManager.Instance != null)
        {
            var npcData = NpcSpawnManager.Instance.GetNpcData(_npcId);
            if (_runtimeData.StaffRegistrationNumber > 0)
                _nameTMP.text = $"No. {_runtimeData.StaffRegistrationNumber:0000}";
            else if (npcData != null)
                _nameTMP.text = npcData.GetDisplayName((int)lang);
        }
    }

    // ── ヘルパー ──────────────────────────────────────────────────────────

    private float GetEffectiveDuration()
    {
        if (_runtimeData != null && _runtimeData.TutorialMiningSeconds > 0)
            return _runtimeData.TutorialMiningSeconds;
        return GetNormalDuration();
    }

    private float GetNormalDuration()
    {
        if (_runtimeData == null) return 0f;
        float d = _runtimeData.MiningDurationSec;
        if (_miningSite != null)
            d = Mathf.Floor(d * _miningSite.GetDurationMultiplier());
        return Mathf.Max(1f, d);
    }

    private void SetIndicatorDirect(float value)
    {
        if (_indicatorMat != null)
            _indicatorMat.SetFloat(_indicatorId, Mathf.Clamp01(value));
    }

    private void SetDurationText(float seconds)
    {
        if (_durationTMP == null) return;
        int m = Mathf.FloorToInt(seconds / 60f);
        int s = Mathf.FloorToInt(seconds % 60f);
        _durationTMP.text = $"{m:00}:{s:00}";
    }

    private void ApplyLifeRatio()
    {
        if (_runtimeData == null || _indicatorMat == null) return;
        float ratio = _runtimeData.LifespanSec > 0L
            ? Mathf.Clamp01((float)_runtimeData.TotalWorkedSec / _runtimeData.LifespanSec)
            : 0f;
        _indicatorMat.SetFloat(_lifeRatioId, ratio);
    }

    // ── インジケーター描画（後方互換）────────────────────────────────────

    /// <summary>インジケーターの進捗を 0(空) 〜 1(満) で設定する。</summary>
    public void SetIndicator(float value) => SetIndicatorDirect(value);

    /// <summary>稼働限界の消費率を 0 〜 1 で設定する。</summary>
    public void SetLifeRatio(float ratio) => ApplyLifeRatio();
}

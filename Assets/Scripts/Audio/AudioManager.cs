using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using UnityEngine;
using UnityEngine.Audio;

public interface ICasinoBgmSpeaker
{
    void SetBgmClip(AudioClip clip);
    void ApplyBgmVolumeScale(float scale);
}

[DisallowMultipleComponent]
public class AudioManager : GameManager<AudioManager>
{
    const int SE_POOL_SIZE = 10;
    const float FADE_DURATION = 1f;
    const string CAMERA_CONTROL_MOVE_SOURCE_NAME = "CameraControleMove Audio Source";
    const string CAMERA_CONTROL_ROTATE_SOURCE_NAME = "CameraControleRotate Audio Source";
    const string ROULETTE_BALL_ROLL_SOURCE_NAME = "RouletteBallRoll Audio Source";
    const string SLOT_SPIN_LOOP_SOURCE_NAME = "SlotSpinLoop Audio Source";
    const string SLOT_REACH_LOOP_SOURCE_NAME = "SlotReachLoop Audio Source";
    const string SLOT_PRESENTATION_SOURCE_NAME = "SlotPresentation Audio Source";
    const string SLOT_PRESENTATION_ACCENT_SOURCE_NAME = "SlotPresentationAccent Audio Source";
    const string CHINCHIRO_DICE_ROLL_LOOP_SOURCE_NAME = "ChinchiroDiceRollLoop Audio Source";
    const string CHINCHIRO_BOWL_SCRAPE_LOOP_SOURCE_NAME = "ChinchiroBowlScrapeLoop Audio Source";
    const string CHINCHIRO_DICE_IMPACT_SOURCE_NAME = "ChinchiroDiceImpact Audio Source";
    const string ROULETTE_BALL_IMPACT_SOURCE_NAME = "RouletteBallImpact Audio Source";
    const string BGM_ANALYSIS_SOURCE_NAME = "BgmAnalysis Audio Source";
    const float CAMERA_CONTROL_STOP_EPSILON = 0.001f;

    [SerializeField] BgmDataSO m_BgmData;
    [SerializeField] SeDataSO m_SeData;

    // BGM
    [SerializeField] AudioSource m_BgmSource;
    public bool IsBgmSourceMissing => m_BgmSource == null;
    [SerializeField, Min(0f)] float m_HomeToCasinoBgmFadeOutDuration = 3f;

    // BGM解析専用（audio-reactive演出用）。可聴経路とは独立に volume=1 固定でミラーリング再生し、
    // -80dB のミキサーグループへ出力することで「解析はフル振幅・可聴はほぼ無音」を両立する。
    [Tooltip("解析専用サイレントソースの出力先。-80dBに設定したAudioMixerグループを割り当てる。未設定時は従来どおり m_BgmSource を解析する。")]
    [SerializeField] AudioMixerGroup m_BgmAnalysisMixerGroup;
    AudioSource m_BgmAnalysisSource;

    // SEプール
    [SerializeField] AudioSource[] m_SePool;
    int m_SePoolIndex;

    [Header("Gauge Adjust SE")]
    [SerializeField] AudioClip gaugeAdjustClip;
    [SerializeField, Min(0f)] float gaugeAdjustInterval = 0.075f;
    float m_LastGaugeAdjustSeTime = float.NegativeInfinity;

    [Header("Camera Control Move SE")]
    [SerializeField] AudioSource m_CameraControlMoveSource;
    [SerializeField] AudioClip m_CameraControlMoveClip;
    [SerializeField, Range(0f, 1f)] float m_CameraControlMoveVolume = 1f;
    [SerializeField, Min(0f)] float m_CameraControlMoveFadeOutDuration = 0.08f;
    Tween m_CameraControlMoveFadeTween;
    bool m_IsCameraControlMoveFading;
    float m_CameraControlMoveSpeedNormalized;

    [Header("Camera Control Rotate SE")]
    [SerializeField] AudioSource m_CameraControlRotateSource;
    [SerializeField] AudioClip m_CameraControlRotateClip;
    [SerializeField, Range(0f, 1f)] float m_CameraControlRotateVolume = 1f;
    [SerializeField, Min(0f)] float m_CameraControlRotateFadeOutDuration = 0.08f;
    Tween m_CameraControlRotateFadeTween;
    bool m_IsCameraControlRotateFading;

    [Header("Roulette Ball Roll SE")]
    [SerializeField] AudioSource m_RouletteBallRollSource;
    [SerializeField] AudioClip m_RouletteBallRollClip;
    [SerializeField, Range(0f, 1f)] float m_RouletteBallRollVolume = 1f;
    [SerializeField, Min(0f)] float m_RouletteBallRollFadeOutDuration = 0.08f;
    [SerializeField, Min(0f), Tooltip("正規化速度0のときのピッチ")] float m_RouletteBallRollPitchMin = 0.85f;
    [SerializeField, Min(0f), Tooltip("正規化速度1のときのピッチ")] float m_RouletteBallRollPitchMax = 1.35f;
    Tween m_RouletteBallRollFadeTween;
    bool m_IsRouletteBallRollFading;
    float m_RouletteBallRollSpeedNormalized;

    [Header("Slot Spin Loop SE")]
    [SerializeField] AudioSource m_SlotSpinLoopSource;
    [SerializeField] AudioClip m_SlotSpinLoopClip;
    [SerializeField, Range(0f, 1f)] float m_SlotSpinLoopVolume = 1f;
    [SerializeField, Min(0f)] float m_SlotSpinLoopFadeOutDuration = 0.08f;
    [SerializeField, Min(0f), Tooltip("正規化速度0のときのピッチ")] float m_SlotSpinLoopPitchMin = 0.7f;
    [SerializeField, Min(0f), Tooltip("正規化速度1のときのピッチ")] float m_SlotSpinLoopPitchMax = 1.1f;
    Tween m_SlotSpinLoopFadeTween;
    bool m_IsSlotSpinLoopFading;
    float m_SlotSpinLoopSpeedNormalized;

    [Header("Slot Reach Loop SE")]
    [SerializeField] AudioSource m_SlotReachLoopSource;
    [SerializeField] AudioClip m_SlotReachLoopClip;
    [SerializeField, Range(0f, 1f)] float m_SlotReachLoopVolume = 1f;
    [SerializeField, Min(0f)] float m_SlotReachFadeOutDuration = 0.22f;
    Tween m_SlotReachFadeTween;
    bool m_IsSlotReachFading;

    [Header("Slot Presentation SE")]
    [SerializeField] AudioSource m_SlotPresentationSource;
    [SerializeField] AudioSource m_SlotPresentationAccentSource;
    [SerializeField, Range(0f, 1f)] float m_SlotPresentationVolume = 1f;

    [Header("Chinchiro Dice Roll Loop SE")]
    [SerializeField] AudioSource m_ChinchiroDiceRollLoopSource;
    [SerializeField] AudioClip m_ChinchiroDiceRollLoopClip;
    [SerializeField, Range(0f, 1f)] float m_ChinchiroDiceRollLoopVolume = 1f;
    [SerializeField, Min(0f)] float m_ChinchiroDiceRollLoopFadeOutDuration = 0.08f;
    [SerializeField, Min(0f), Tooltip("正規化速度0のときのピッチ")] float m_ChinchiroDiceRollLoopPitchMin = 1.0f;
    [SerializeField, Min(0f), Tooltip("正規化速度1のときのピッチ")] float m_ChinchiroDiceRollLoopPitchMax = 1.5f;
    Tween m_ChinchiroDiceRollLoopFadeTween;
    bool m_IsChinchiroDiceRollLoopFading;
    float m_ChinchiroDiceRollLoopSpeedNormalized;

    [Header("Chinchiro Bowl Scrape Loop SE")]
    [SerializeField] AudioSource m_ChinchiroBowlScrapeLoopSource;
    [SerializeField] AudioClip m_ChinchiroBowlScrapeLoopClip;
    [SerializeField, Range(0f, 1f)] float m_ChinchiroBowlScrapeLoopVolume = 1f;
    [SerializeField, Min(0f)] float m_ChinchiroBowlScrapeLoopFadeOutDuration = 0.08f;
    Tween m_ChinchiroBowlScrapeLoopFadeTween;
    bool m_IsChinchiroBowlScrapeLoopFading;

    [Header("Chinchiro Dice Impact SE")]
    [SerializeField] AudioSource m_ChinchiroDiceImpactSource;
    [SerializeField, Tooltip("衝突ごとにランダム選択される単発クリップ")] AudioClip[] m_ChinchiroDiceImpactClips;
    [SerializeField, Range(0f, 1f)] float m_ChinchiroDiceImpactVolume = 0.8f;
    [SerializeField, Min(0f), Tooltip("連続衝突の鳴りすぎ防止の最小再生間隔（秒）")] float m_ChinchiroDiceImpactMinInterval = 0.06f;
    [SerializeField, Min(0f)] float m_ChinchiroDiceImpactPitchMin = 1.3f;
    [SerializeField, Min(0f)] float m_ChinchiroDiceImpactPitchMax = 1.8f;
    float m_LastChinchiroDiceImpactTime = float.NegativeInfinity;

    [Header("Roulette Ball Impact SE")]
    [SerializeField] AudioSource m_RouletteBallImpactSource;
    [SerializeField, Tooltip("衝突ごとにランダム選択される単発クリップ")] AudioClip[] m_RouletteBallImpactClips;
    [SerializeField, Range(0f, 1f)] float m_RouletteBallImpactVolume = 0.8f;
    [SerializeField, Min(0f), Tooltip("連続衝突の鳴りすぎ防止の最小再生間隔（秒）")] float m_RouletteBallImpactMinInterval = 0.05f;
    [SerializeField, Min(0f)] float m_RouletteBallImpactPitchMin = 1.1f;
    [SerializeField, Min(0f)] float m_RouletteBallImpactPitchMax = 1.6f;
    float m_LastRouletteBallImpactTime = float.NegativeInfinity;

    // 音量（0〜1）: セーブ読込前に鳴るSEが爆音にならないよう、初期値はデフォルト設定と揃える
    float m_MasterVolume = 0.4f;
    float m_BgmVolume = 0.3f;
    float m_SeVolume = 0.7f;

    // SE重複管理: SeType → 現在再生中の数
    readonly Dictionary<SeType, int> m_SePlayingCount = new Dictionary<SeType, int>();

    // BGMフェード用Tween
    Tween m_BgmFadeTween;
    int m_BgmFadeRequestVersion;

    // 現在再生中のBGM
    BgmType m_CurrentBgmType = BgmType.None;

    // 現在再生中BGMエントリの音量スケール。
    // 再生開始（DOFade）では target に entry.VolumeScale が乗るため、
    // 音量スライダー由来の ApplyBgmVolume でも同じスケールを掛けて一致させる。
    float m_CurrentBgmVolumeScale = 1f;

    // カットシーン中に BGM を一時的に下げるための係数（1 で通常、0 で無音）。
    // 音量設定（m_BgmVolume）とも BGM エントリ固有のスケールとも独立して掛ける。
    float m_BgmDuckScale = 1f;
    readonly HashSet<int> m_VisitHouseRadios = new HashSet<int>();
    float VisitHouseRadioBgmScale => m_VisitHouseRadios.Count > 0 ? .15f : 1f;
    Tween m_BgmDuckTween;

    protected override void Awake()
    {
        base.Awake();
        InitializeCameraControlAudioSources();
        //SetupAudioSources();
    }

    void InitializeCameraControlAudioSources()
    {
        m_CameraControlMoveSource = ResolveCameraControlSource(
            m_CameraControlMoveSource,
            CAMERA_CONTROL_MOVE_SOURCE_NAME);
        m_CameraControlRotateSource = ResolveCameraControlSource(
            m_CameraControlRotateSource,
            CAMERA_CONTROL_ROTATE_SOURCE_NAME);
        m_RouletteBallRollSource = ResolveCameraControlSource(
            m_RouletteBallRollSource,
            ROULETTE_BALL_ROLL_SOURCE_NAME);
        m_SlotSpinLoopSource = ResolveCameraControlSource(
            m_SlotSpinLoopSource,
            SLOT_SPIN_LOOP_SOURCE_NAME);
        m_SlotReachLoopSource = ResolveCameraControlSource(
            m_SlotReachLoopSource,
            SLOT_REACH_LOOP_SOURCE_NAME);
        m_SlotPresentationSource = ResolveCameraControlSource(
            m_SlotPresentationSource,
            SLOT_PRESENTATION_SOURCE_NAME);
        m_SlotPresentationAccentSource = ResolveCameraControlSource(
            m_SlotPresentationAccentSource,
            SLOT_PRESENTATION_ACCENT_SOURCE_NAME);
        m_ChinchiroDiceRollLoopSource = ResolveCameraControlSource(
            m_ChinchiroDiceRollLoopSource,
            CHINCHIRO_DICE_ROLL_LOOP_SOURCE_NAME);
        m_ChinchiroBowlScrapeLoopSource = ResolveCameraControlSource(
            m_ChinchiroBowlScrapeLoopSource,
            CHINCHIRO_BOWL_SCRAPE_LOOP_SOURCE_NAME);
        m_ChinchiroDiceImpactSource = ResolveCameraControlSource(
            m_ChinchiroDiceImpactSource,
            CHINCHIRO_DICE_IMPACT_SOURCE_NAME);
        m_RouletteBallImpactSource = ResolveCameraControlSource(
            m_RouletteBallImpactSource,
            ROULETTE_BALL_IMPACT_SOURCE_NAME);

        ConfigureCameraControlSource(m_CameraControlMoveSource, GetCameraControlMoveVolume());
        ConfigureCameraControlSource(m_CameraControlRotateSource, GetCameraControlRotateVolume());
        ConfigureCameraControlSource(m_RouletteBallRollSource, GetRouletteBallRollVolume());
        ConfigureCameraControlSource(m_SlotSpinLoopSource, GetSlotSpinLoopVolume());
        ConfigureCameraControlSource(m_SlotReachLoopSource, GetSlotReachLoopVolume());
        ConfigurePresentationSource(m_SlotPresentationSource, GetSlotPresentationVolume());
        ConfigurePresentationSource(m_SlotPresentationAccentSource, GetSlotPresentationVolume());
        ConfigureCameraControlSource(m_ChinchiroDiceRollLoopSource, GetChinchiroDiceRollLoopVolume());
        ConfigureCameraControlSource(m_ChinchiroBowlScrapeLoopSource, GetChinchiroBowlScrapeLoopVolume());
        ConfigureImpactSource(m_ChinchiroDiceImpactSource);
        ConfigureImpactSource(m_RouletteBallImpactSource);
    }

    AudioSource ResolveCameraControlSource(AudioSource source, string sourceName)
    {
        if (source != null)
            return source;

        Transform sourceTransform = transform.Find(sourceName);
        if (sourceTransform == null)
        {
            var sourceObject = new GameObject(sourceName);
            sourceObject.transform.SetParent(transform, false);
            sourceTransform = sourceObject.transform;
        }

        if (!sourceTransform.TryGetComponent(out source))
            source = sourceTransform.gameObject.AddComponent<AudioSource>();

        return source;
    }

    static void ConfigureCameraControlSource(AudioSource source, float volume)
    {
        if (source == null)
            return;

        source.playOnAwake = false;
        source.loop = true;
        source.spatialBlend = 0f;
        source.Stop();
        source.volume = volume;
    }

    /// <summary>
    /// 衝突単発SE用のAudioSourceを設定する。音量は PlayOneShot の volumeScale 側で制御するため1固定。
    /// </summary>
    static void ConfigureImpactSource(AudioSource source)
    {
        if (source == null)
            return;

        source.playOnAwake = false;
        source.loop = false;
        source.spatialBlend = 0f;
        source.Stop();
        source.volume = 1f;
    }

    static void ConfigurePresentationSource(AudioSource source, float volume)
    {
        if (source == null)
            return;

        source.playOnAwake = false;
        source.loop = false;
        source.spatialBlend = 0f;
        source.Stop();
        source.volume = volume;
    }

    /*
    private void SetupAudioSources()
    {
        // BGM用AudioSource
        GameObject bgmObj = new GameObject("BGM");
        bgmObj.transform.SetParent(transform);
        m_BgmSource = bgmObj.AddComponent<AudioSource>();
        m_BgmSource.loop = true;
        m_BgmSource.playOnAwake = false;

        // SEプール用AudioSource
        m_SePool = new AudioSource[SE_POOL_SIZE];
        for (int i = 0; i < SE_POOL_SIZE; i++)
        {
            GameObject seObj = new GameObject($"SE_{i}");
            seObj.transform.SetParent(transform);
            AudioSource src = seObj.AddComponent<AudioSource>();
            src.loop = false;
            src.playOnAwake = false;
            m_SePool[i] = src;
        }
    }
    */

    // -------------------------------------------------------
    // 音量設定
    // -------------------------------------------------------

    /// <summary>
    /// マスター音量を設定する（0〜1）
    /// </summary>
    public void SetMasterVolume(float volume)
    {
        m_MasterVolume = Mathf.Clamp01(volume);
        ApplyBgmVolume();
        ApplySeVolume();
    }

    /// <summary>
    /// BGM音量を設定する（0〜1）
    /// </summary>
    public void SetBgmVolume(float volume)
    {
        m_BgmVolume = Mathf.Clamp01(volume);
        ApplyBgmVolume();
    }

    /// <summary>
    /// SE音量を設定する（0〜1）
    /// </summary>
    public void SetSeVolume(float volume)
    {
        m_SeVolume = Mathf.Clamp01(volume);
        ApplySeVolume();
    }

    /// <summary>
    /// カットシーン中などに BGM を一時的に下げる（ダッキング）。
    /// 音量設定を書き換えないため、演出が終われば必ず元の音量へ戻る。
    /// </summary>
    /// <param name="targetScale">目標係数（0〜1）。1 で通常音量</param>
    /// <param name="duration">遷移秒数</param>
    public void DuckBgm(float targetScale, float duration)
    {
        m_BgmDuckTween?.Kill();

        float clampedTarget = Mathf.Clamp01(targetScale);
        if (duration <= 0f)
        {
            m_BgmDuckScale = clampedTarget;
            ApplyBgmVolume();
            return;
        }

        // Time.timeScale の影響を受けないようにする（カットシーン中にポーズされても戻せる）。
        m_BgmDuckTween = DOTween.To(
                () => m_BgmDuckScale,
                x => { m_BgmDuckScale = x; ApplyBgmVolume(); },
                clampedTarget,
                duration)
            .SetUpdate(true);
    }

    /// <summary>ダッキングを解除して通常音量へ戻す。</summary>
    public void UnduckBgm(float duration) => DuckBgm(1f, duration);

    public void SetVisitHouseRadioActive(int sourceId, bool active)
    {
        bool changed = active ? m_VisitHouseRadios.Add(sourceId) : m_VisitHouseRadios.Remove(sourceId);
        if (changed) ApplyBgmVolume();
    }

    public float MasterVolume => m_MasterVolume;
    public float BgmVolume => m_BgmVolume;
    public float SeVolume => m_SeVolume;
    public float VisitHouseRadioBgmVolumeScale => VisitHouseRadioBgmScale;
    public SeDataSO SeData => m_SeData;

    /// <summary>
    /// 再生中BGMの周波数スペクトルを取得する（audio-reactive演出用）。
    /// 解析ロジックは持たず、AudioSource のスペクトルデータを渡すだけに留める。
    /// 解析専用サイレントソースを優先して読むため、BGM音量設定に依存せず一定の振幅が得られる。
    /// </summary>
    /// <param name="buffer">格納先。長さは2の累乗（64〜8192）であること。</param>
    /// <param name="window">FFT窓関数。</param>
    /// <returns>BGMが再生中でデータを取得できたら true。</returns>
    public bool TryGetBgmSpectrum(float[] buffer, FFTWindow window = FFTWindow.BlackmanHarris)
    {
        if (buffer == null)
            return false;

        // 解析専用ソース優先：音量設定に非依存で、スピーカー引継ぎ中（中央ソースStop時）も解析できる
        if (m_BgmAnalysisSource != null && m_BgmAnalysisSource.isPlaying)
        {
            m_BgmAnalysisSource.GetSpectrumData(buffer, 0, window);
            return true;
        }

        // フォールバック（ミキサーグループ未配線時の従来動作）
        if (m_BgmSource == null || !m_BgmSource.isPlaying)
            return false;

        m_BgmSource.GetSpectrumData(buffer, 0, window);
        return true;
    }

    /// <summary>
    /// 解析専用サイレントAudioSourceを生成する。
    /// ミキサーグループ未設定時は可聴の二重再生を避けるため生成しない（従来解析へフォールバック）。
    /// </summary>
    void EnsureBgmAnalysisSource()
    {
        if (m_BgmAnalysisSource != null || m_BgmAnalysisMixerGroup == null)
            return;

        var sourceObject = new GameObject(BGM_ANALYSIS_SOURCE_NAME);
        sourceObject.transform.SetParent(transform, false);
        m_BgmAnalysisSource = sourceObject.AddComponent<AudioSource>();
        m_BgmAnalysisSource.playOnAwake = false;
        m_BgmAnalysisSource.loop = true;
        m_BgmAnalysisSource.spatialBlend = 0f;
        // 常に一定音量で解析する。可聴音はミキサー側の-80dB減衰で消す
        m_BgmAnalysisSource.volume = 1f;
        m_BgmAnalysisSource.outputAudioMixerGroup = m_BgmAnalysisMixerGroup;
    }

    /// <summary>
    /// 解析専用ソースで現在のBGMクリップをミラーリング再生する。
    /// 可聴経路（m_BgmSource・スピーカー）の音量やフェードには一切影響しない。
    /// </summary>
    void PlayBgmAnalysis(AudioClip clip)
    {
        EnsureBgmAnalysisSource();
        if (m_BgmAnalysisSource == null || clip == null)
            return;

        if (m_BgmAnalysisSource.clip == clip && m_BgmAnalysisSource.isPlaying)
            return;

        m_BgmAnalysisSource.clip = clip;
        m_BgmAnalysisSource.Play();
    }

    /// <summary>解析専用ソースを停止する（BGM完全停止時に呼ぶ）。</summary>
    void StopBgmAnalysis()
    {
        if (m_BgmAnalysisSource == null)
            return;

        m_BgmAnalysisSource.Stop();
        m_BgmAnalysisSource.clip = null;
    }

    private void ApplyBgmVolume()
    {
        if (m_BgmSource != null)
            m_BgmSource.volume = m_BgmVolume * m_MasterVolume * m_CurrentBgmVolumeScale * m_BgmDuckScale * VisitHouseRadioBgmScale;

        if (m_CurrentBgmType == BgmType.Casino)
            ApplyCasinoBgmVolumeToAllSpeakers();
    }

    private void ApplySeVolume()
    {
        float targetVolume = m_SeVolume * m_MasterVolume;
        foreach (AudioSource src in m_SePool)
        {
            src.volume = targetVolume;
        }

        if (m_CameraControlMoveSource != null && !m_IsCameraControlMoveFading)
            m_CameraControlMoveSource.volume = GetCameraControlMoveVolume();
        if (m_CameraControlRotateSource != null && !m_IsCameraControlRotateFading)
            m_CameraControlRotateSource.volume = GetCameraControlRotateVolume();
        if (m_RouletteBallRollSource != null && !m_IsRouletteBallRollFading)
            m_RouletteBallRollSource.volume = GetRouletteBallRollVolume();
        if (m_SlotSpinLoopSource != null && !m_IsSlotSpinLoopFading)
            m_SlotSpinLoopSource.volume = GetSlotSpinLoopVolume();
        if (m_SlotReachLoopSource != null && !m_IsSlotReachFading)
            m_SlotReachLoopSource.volume = GetSlotReachLoopVolume();
        if (m_SlotPresentationSource != null)
            m_SlotPresentationSource.volume = GetSlotPresentationVolume();
        if (m_SlotPresentationAccentSource != null)
            m_SlotPresentationAccentSource.volume = GetSlotPresentationVolume();
        if (m_ChinchiroDiceRollLoopSource != null && !m_IsChinchiroDiceRollLoopFading)
            m_ChinchiroDiceRollLoopSource.volume = GetChinchiroDiceRollLoopVolume();
        if (m_ChinchiroBowlScrapeLoopSource != null && !m_IsChinchiroBowlScrapeLoopFading)
            m_ChinchiroBowlScrapeLoopSource.volume = GetChinchiroBowlScrapeLoopVolume();
    }

    // -------------------------------------------------------
    // セーブ / ロード
    // -------------------------------------------------------

    /// <summary>
    /// 設定データから音量設定を読み込む
    /// </summary>
    public void LoadVolumeFromSaveData(SettingsData data)
    {
        if (data == null) return;
        m_MasterVolume = data.MasterVolume;
        m_BgmVolume = data.BgmVolume;
        m_SeVolume = data.SeVolume;
        ApplyBgmVolume();
        ApplySeVolume();
    }

    /// <summary>
    /// 現在の音量設定をSettingsDataに書き込む
    /// </summary>
    public void WriteToSettingsData(SettingsData data)
    {
        if (data == null) return;
        data.MasterVolume = m_MasterVolume;
        data.BgmVolume = m_BgmVolume;
        data.SeVolume = m_SeVolume;
    }

    // -------------------------------------------------------
    // BGM
    // -------------------------------------------------------

    /// <summary>
    /// BGMをフェードイン/アウトで切り替えて再生する
    /// </summary>
    public void PlayBgm(BgmType type)
    {
        if (m_CurrentBgmType == type) return;

        m_BgmFadeRequestVersion++;

        if (m_BgmSource != null && m_BgmSource.isPlaying)
        {
            FadeOutThenPlayAsync(type).Forget();
        }
        else
        {
            PlayBgmDirectAsync(type).Forget();
        }
    }

    /// <summary>
    /// BGMをフェードアウトして停止する
    /// </summary>
    public void StopBgm()
    {
        m_BgmFadeRequestVersion++;
        m_CurrentBgmType = BgmType.None;
        StopBgmAnalysis();

        if (m_BgmSource == null) return;

        m_BgmFadeTween?.Kill();
        m_BgmFadeTween = m_BgmSource.DOFade(0f, FADE_DURATION).OnComplete(() =>
        {
            m_BgmSource.Stop();
            m_BgmSource.clip = null;
        });
    }

    /// <summary>
    /// Fades the persistent HomeScene BGM out before CasinoScene is loaded.
    /// </summary>
    public UniTask FadeOutHomeBgmForCasinoTransitionAsync()
    {
        return FadeOutBgmAndStopAsync(m_HomeToCasinoBgmFadeOutDuration);
    }

    public async UniTask FadeOutBgmAndStopAsync(float duration)
    {
        if (m_BgmSource == null || !m_BgmSource.isPlaying)
            return;

        int requestVersion = ++m_BgmFadeRequestVersion;
        m_BgmFadeTween?.Kill();

        float fadeDuration = Mathf.Max(0f, duration);
        if (fadeDuration > 0f)
        {
            m_BgmFadeTween = m_BgmSource.DOFade(0f, fadeDuration).SetUpdate(true);
            await m_BgmFadeTween.AsyncWaitForCompletion();
        }

        if (requestVersion != m_BgmFadeRequestVersion || m_BgmSource == null)
            return;

        m_BgmSource.Stop();
        m_BgmSource.clip = null;
        m_CurrentBgmType = BgmType.None;
        m_BgmFadeTween = null;
        StopBgmAnalysis();
    }

    private async UniTaskVoid FadeOutThenPlayAsync(BgmType type)
    {
        if (m_BgmSource == null) return;
        m_BgmFadeTween?.Kill();

        await m_BgmSource.DOFade(0f, FADE_DURATION).AsyncWaitForCompletion();

        m_BgmSource.Stop();
        m_BgmSource.clip = null;

        await PlayBgmDirectAsync(type);
    }

    private async UniTask PlayBgmDirectAsync(BgmType type)
    {
        if (m_BgmData == null) return;

        BgmEntry entry = m_BgmData.GetEntry(type);
        if (entry == null || entry.Clip == null)
        {
            Debug.LogWarning($"[AudioManager] BGMクリップが見つかりません: {type}");
            return;
        }

        m_CurrentBgmType = type;
        m_CurrentBgmVolumeScale = entry.VolumeScale;

        // BGM の wav は Load In Background で、未ロードのまま Play() すると読み終わるまで鳴らない。
        // その間にフェードインだけ進むと途中の音量で唐突に鳴り出し、解析ソースとも出だしがずれる。
        // 先に裏で読ませて完了を待つ（主スレッドは止まらない）。待っている間に別の BGM へ
        // 切り替わったら、そちらに任せて抜ける。
        AudioClip clip = entry.Clip;
        if (clip.loadState != AudioDataLoadState.Loaded)
        {
            if (clip.loadState == AudioDataLoadState.Unloaded || clip.loadState == AudioDataLoadState.Failed)
                clip.LoadAudioData();
            await UniTask.WaitUntil(
                () => clip.loadState != AudioDataLoadState.Loading || m_CurrentBgmType != type,
                cancellationToken: this.GetCancellationTokenOnDestroy());
            if (m_CurrentBgmType != type) return;
            if (clip.loadState != AudioDataLoadState.Loaded)
                Debug.LogWarning($"[AudioManager] BGM の読み込みに失敗しました: {type}（{clip.loadState}）");
        }

        // 解析専用ソースは可聴経路と独立に一定音量でミラーリング再生する
        // （スピーカー引継ぎで中央ソースが停止しても解析を継続できる）
        PlayBgmAnalysis(entry.Clip);

        // カジノシーンにfbx_ShootingStarSpeakerが1台以上設置されている場合は、
        // 中央のBGMソースではなく設置済みスピーカー群からBGMを再生する。
        if (type == BgmType.Casino && m_CasinoBgmSpeakers.Count > 0)
        {
            if (m_BgmSource != null)
            {
                m_BgmFadeTween?.Kill();
                m_BgmSource.Stop();
                m_BgmSource.clip = null;
            }

            ApplyCasinoBgmToAllSpeakers();
            return;
        }

        if (m_BgmSource == null) return;

        m_BgmSource.clip = clip;
        m_BgmSource.volume = 0f;
        m_BgmSource.Play();

        float targetVolume = m_BgmVolume * m_MasterVolume * entry.VolumeScale * VisitHouseRadioBgmScale;
        m_BgmFadeTween?.Kill();
        await m_BgmSource.DOFade(targetVolume, FADE_DURATION).AsyncWaitForCompletion();

        // フェード中に音量スライダーが操作されても、フェード完了で旧目標値へ戻らないよう
        // 完了時点のライブ音量へスナップする（BGMが差し替わっていない場合のみ）。
        if (m_CurrentBgmType == type)
            ApplyBgmVolume();
    }

    // -------------------------------------------------------
    // カジノシーンBGM（fbx_ShootingStarSpeaker連携）
    // -------------------------------------------------------

    readonly List<ICasinoBgmSpeaker> m_CasinoBgmSpeakers = new List<ICasinoBgmSpeaker>();

    /// <summary>
    /// CasinoSceneに設置された fbx_ShootingStarSpeaker（SpeakerBouncer）を登録する。
    /// 現在のBGMがCasinoの場合、登録直後にBGMクリップと音量を反映する。
    /// </summary>
    public void RegisterCasinoBgmSpeaker(ICasinoBgmSpeaker speaker)
    {
        if (speaker == null || m_CasinoBgmSpeakers.Contains(speaker))
            return;

        m_CasinoBgmSpeakers.Add(speaker);

        if (m_CurrentBgmType != BgmType.Casino)
            return;

        // 最初の1台が登録された場合、中央のフォールバック再生から切り替える。
        if (m_CasinoBgmSpeakers.Count == 1 && m_BgmSource != null && m_BgmSource.isPlaying)
        {
            m_BgmFadeTween?.Kill();
            m_BgmSource.Stop();
            m_BgmSource.clip = null;
        }

        ApplyCasinoBgmToSpeaker(speaker);
    }

    /// <summary>
    /// fbx_ShootingStarSpeaker が非アクティブ化・削除される際に登録を解除する。
    /// 登録数が0になった場合は中央のBGMソースにフォールバックする。
    /// </summary>
    public void UnregisterCasinoBgmSpeaker(ICasinoBgmSpeaker speaker)
    {
        if (!m_CasinoBgmSpeakers.Remove(speaker))
            return;

        if (m_CasinoBgmSpeakers.Count == 0 && m_CurrentBgmType == BgmType.Casino)
            PlayBgmDirectAsync(BgmType.Casino).Forget();
    }

    void ApplyCasinoBgmToSpeaker(ICasinoBgmSpeaker speaker)
    {
        if (speaker == null) return;

        BgmEntry entry = m_BgmData?.GetEntry(BgmType.Casino);
        if (entry == null || entry.Clip == null) return;

        speaker.SetBgmClip(entry.Clip);
        speaker.ApplyBgmVolumeScale(GetCasinoBgmVolumeScale(entry));
    }

    void ApplyCasinoBgmToAllSpeakers()
    {
        for (int i = 0; i < m_CasinoBgmSpeakers.Count; i++)
            ApplyCasinoBgmToSpeaker(m_CasinoBgmSpeakers[i]);
    }

    void ApplyCasinoBgmVolumeToAllSpeakers()
    {
        BgmEntry entry = m_BgmData?.GetEntry(BgmType.Casino);
        float scale = GetCasinoBgmVolumeScale(entry);
        for (int i = 0; i < m_CasinoBgmSpeakers.Count; i++)
            m_CasinoBgmSpeakers[i]?.ApplyBgmVolumeScale(scale);
    }

    float GetCasinoBgmVolumeScale(BgmEntry entry) =>
        m_BgmVolume * m_MasterVolume * (entry?.VolumeScale ?? 1f) * VisitHouseRadioBgmScale;

    // -------------------------------------------------------
    // SE
    // -------------------------------------------------------

    /// <summary>
    /// SEを再生する
    /// </summary>
    /// <param name="type">再生するSEの種類</param>
    /// <param name="ignoreLimit">trueの場合、同時再生数の制限を無視する（演出用）</param>
    public AudioSource PlaySE(SeType type, bool ignoreLimit = false)
    {
        if (m_SeData == null) return null;

        SeEntry entry = m_SeData.GetEntry(type);
        if (entry == null || entry.Clip == null)
        {
            Debug.LogWarning($"[AudioManager] SEクリップが見つかりません: {type}");
            return null;
        }

        if (!ignoreLimit)
        {
            m_SePlayingCount.TryGetValue(type, out int count);
            if (count >= entry.MaxSimultaneous) return null;
        }

        AudioSource source = GetPooledSeSource();
        if (source == null) return null;

        source.clip = entry.Clip;
        source.volume = m_SeVolume * m_MasterVolume * entry.VolumeScale;
        source.Play();

        TrackSeCompletion(type, source, entry.Clip.length, ignoreLimit).Forget();

        return source;
    }

    /// <summary>
    /// 再生中のSEを指定した時間でフェードアウトしながら途中で停止する。
    /// </summary>
    public void FadeOutAndStopSE(AudioSource source, float fadeDuration)
    {
        if (source == null) return;
        FadeOutAndStopSEAsync(source, fadeDuration).Forget();
    }

    private async UniTaskVoid FadeOutAndStopSEAsync(AudioSource source, float fadeDuration)
    {
        if (source == null || !source.isPlaying) return;

        if (fadeDuration <= 0f)
        {
            source.Stop();
            return;
        }

        try
        {
            await source.DOFade(0f, fadeDuration).SetUpdate(true).ToUniTask();
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[FadeOutAndStopSEAsync] SEフェードアウト中断: {e.Message}");
        }

        if (source != null)
            source.Stop();
    }

    /// <summary>
    /// Plays the setting gauge adjustment sound without looking up SeDataSO.
    /// </summary>
    public void PlayGaugeAdjustSE()
    {
        if (gaugeAdjustClip == null) return;

        float cooldown = Mathf.Max(gaugeAdjustInterval, gaugeAdjustClip.length);
        if (Time.unscaledTime - m_LastGaugeAdjustSeTime < cooldown) return;

        AudioSource source = GetPooledSeSource();
        if (source == null) return;

        source.clip = gaugeAdjustClip;
        source.volume = m_SeVolume * m_MasterVolume;
        source.Play();
        m_LastGaugeAdjustSeTime = Time.unscaledTime;
    }

    /// <summary>
    /// Updates the dedicated movement loop from the camera's normalized current velocity.
    /// The caller should supply 0 at rest and 1 at maximum movement speed.
    /// </summary>
    public void UpdateCameraControlMoveSE(float normalizedSpeed)
    {
        m_CameraControlMoveSpeedNormalized = Mathf.Clamp01(normalizedSpeed);
        if (m_CameraControlMoveSpeedNormalized <= CAMERA_CONTROL_STOP_EPSILON)
        {
            StopCameraControlMoveSE();
            return;
        }

        StartCameraControlMoveSE();
        if (m_CameraControlMoveSource != null && !m_IsCameraControlMoveFading)
            m_CameraControlMoveSource.volume = GetCameraControlMoveVolume();
    }

    public void StartCameraControlMoveSE()
    {
        if (m_CameraControlMoveSource == null)
            InitializeCameraControlAudioSources();
        if (m_CameraControlMoveSource == null || m_CameraControlMoveClip == null)
            return;

        m_CameraControlMoveFadeTween?.Kill();
        m_CameraControlMoveFadeTween = null;
        m_IsCameraControlMoveFading = false;

        if (m_CameraControlMoveSource.clip != m_CameraControlMoveClip)
        {
            m_CameraControlMoveSource.Stop();
            m_CameraControlMoveSource.clip = m_CameraControlMoveClip;
        }

        m_CameraControlMoveSource.loop = true;
        m_CameraControlMoveSource.volume = GetCameraControlMoveVolume();
        if (!m_CameraControlMoveSource.isPlaying)
            m_CameraControlMoveSource.Play();
    }

    public void StopCameraControlMoveSE()
    {
        if (m_CameraControlMoveSource == null || !m_CameraControlMoveSource.isPlaying)
            return;

        // 既にフェードアウト中なら何もしない。
        // 毎フレーム呼ばれてもTweenを再生成せず、進行中のフェードを完了させる
        if (m_IsCameraControlMoveFading)
            return;

        m_CameraControlMoveFadeTween?.Kill();
        m_CameraControlMoveFadeTween = null;
        m_IsCameraControlMoveFading = false;

        if (m_CameraControlMoveFadeOutDuration <= 0f)
        {
            m_CameraControlMoveSource.Stop();
            m_CameraControlMoveSource.volume = GetCameraControlMoveVolume();
            return;
        }

        m_IsCameraControlMoveFading = true;
        m_CameraControlMoveFadeTween = m_CameraControlMoveSource
            .DOFade(0f, m_CameraControlMoveFadeOutDuration)
            .SetUpdate(true)
            .OnComplete(() =>
            {
                m_CameraControlMoveSource.Stop();
                m_CameraControlMoveSource.volume = GetCameraControlMoveVolume();
                m_CameraControlMoveFadeTween = null;
                m_IsCameraControlMoveFading = false;
            });
    }

    float GetCameraControlMoveVolume() =>
        m_SeVolume * m_MasterVolume * m_CameraControlMoveVolume * m_CameraControlMoveSpeedNormalized;

    /// <summary>
    /// Starts or fades out the dedicated rotation loop independently from movement.
    /// </summary>
    public void SetCameraControlRotateSEActive(bool isActive)
    {
        if (isActive)
            StartCameraControlRotateSE();
        else
            StopCameraControlRotateSE();
    }

    public void StartCameraControlRotateSE()
    {
        if (m_CameraControlRotateSource == null)
            InitializeCameraControlAudioSources();
        if (m_CameraControlRotateSource == null || m_CameraControlRotateClip == null)
            return;

        m_CameraControlRotateFadeTween?.Kill();
        m_CameraControlRotateFadeTween = null;
        m_IsCameraControlRotateFading = false;

        if (m_CameraControlRotateSource.clip != m_CameraControlRotateClip)
        {
            m_CameraControlRotateSource.Stop();
            m_CameraControlRotateSource.clip = m_CameraControlRotateClip;
        }

        m_CameraControlRotateSource.loop = true;
        m_CameraControlRotateSource.volume = GetCameraControlRotateVolume();
        if (!m_CameraControlRotateSource.isPlaying)
            m_CameraControlRotateSource.Play();
    }

    public void StopCameraControlRotateSE()
    {
        if (m_CameraControlRotateSource == null || !m_CameraControlRotateSource.isPlaying)
            return;

        // 既にフェードアウト中なら何もしない。
        // 毎フレーム呼ばれてもTweenを再生成せず、進行中のフェードを完了させる
        if (m_IsCameraControlRotateFading)
            return;

        m_CameraControlRotateFadeTween?.Kill();
        m_CameraControlRotateFadeTween = null;
        m_IsCameraControlRotateFading = false;

        if (m_CameraControlRotateFadeOutDuration <= 0f)
        {
            m_CameraControlRotateSource.Stop();
            m_CameraControlRotateSource.volume = GetCameraControlRotateVolume();
            return;
        }

        m_IsCameraControlRotateFading = true;
        m_CameraControlRotateFadeTween = m_CameraControlRotateSource
            .DOFade(0f, m_CameraControlRotateFadeOutDuration)
            .SetUpdate(true)
            .OnComplete(() =>
            {
                m_CameraControlRotateSource.Stop();
                m_CameraControlRotateSource.volume = GetCameraControlRotateVolume();
                m_CameraControlRotateFadeTween = null;
                m_IsCameraControlRotateFading = false;
            });
    }

    public void StopCameraControlSE()
    {
        StopCameraControlMoveSE();
        StopCameraControlRotateSE();
    }

    float GetCameraControlRotateVolume() => m_SeVolume * m_MasterVolume * m_CameraControlRotateVolume;

    /// <summary>
    /// ルーレットボールの転がり速度に応じてループSEの音量とピッチを更新する。
    /// 呼び出し側は毎フレーム、0（静止）〜1（最高速）に正規化した速度を渡すこと。
    /// </summary>
    public void UpdateRouletteBallRollSE(float normalizedSpeed)
    {
        m_RouletteBallRollSpeedNormalized = Mathf.Clamp01(normalizedSpeed);
        if (m_RouletteBallRollSpeedNormalized <= CAMERA_CONTROL_STOP_EPSILON)
        {
            StopRouletteBallRollSE();
            return;
        }

        StartRouletteBallRollSE();
        if (m_RouletteBallRollSource != null)
        {
            m_RouletteBallRollSource.pitch = Mathf.Lerp(
                m_RouletteBallRollPitchMin, m_RouletteBallRollPitchMax, m_RouletteBallRollSpeedNormalized);
            if (!m_IsRouletteBallRollFading)
                m_RouletteBallRollSource.volume = GetRouletteBallRollVolume();
        }
    }

    public void StartRouletteBallRollSE()
    {
        if (m_RouletteBallRollSource == null)
            InitializeCameraControlAudioSources();
        if (m_RouletteBallRollSource == null || m_RouletteBallRollClip == null)
            return;

        m_RouletteBallRollFadeTween?.Kill();
        m_RouletteBallRollFadeTween = null;
        m_IsRouletteBallRollFading = false;

        if (m_RouletteBallRollSource.clip != m_RouletteBallRollClip)
        {
            m_RouletteBallRollSource.Stop();
            m_RouletteBallRollSource.clip = m_RouletteBallRollClip;
        }

        m_RouletteBallRollSource.loop = true;
        m_RouletteBallRollSource.volume = GetRouletteBallRollVolume();
        if (!m_RouletteBallRollSource.isPlaying)
            m_RouletteBallRollSource.Play();
    }

    public void StopRouletteBallRollSE()
    {
        if (m_RouletteBallRollSource == null || !m_RouletteBallRollSource.isPlaying)
            return;

        m_RouletteBallRollFadeTween?.Kill();
        m_RouletteBallRollFadeTween = null;
        m_IsRouletteBallRollFading = false;

        if (m_RouletteBallRollFadeOutDuration <= 0f)
        {
            m_RouletteBallRollSource.Stop();
            m_RouletteBallRollSource.volume = GetRouletteBallRollVolume();
            return;
        }

        m_IsRouletteBallRollFading = true;
        m_RouletteBallRollFadeTween = m_RouletteBallRollSource
            .DOFade(0f, m_RouletteBallRollFadeOutDuration)
            .SetUpdate(true)
            .OnComplete(() =>
            {
                m_RouletteBallRollSource.Stop();
                m_RouletteBallRollSource.volume = GetRouletteBallRollVolume();
                m_RouletteBallRollFadeTween = null;
                m_IsRouletteBallRollFading = false;
            });
    }

    float GetRouletteBallRollVolume() =>
        m_SeVolume * m_MasterVolume * m_RouletteBallRollVolume * m_RouletteBallRollSpeedNormalized;

    /// <summary>
    /// スロットのリール回転速度に応じてループSEの音量とピッチを更新する。
    /// 呼び出し側は毎フレーム、0（停止）〜1（最高速）に正規化した速度を渡すこと。
    /// </summary>
    public void UpdateSlotSpinLoopSE(float normalizedSpeed)
    {
        m_SlotSpinLoopSpeedNormalized = Mathf.Clamp01(normalizedSpeed);
        if (m_SlotSpinLoopSpeedNormalized <= CAMERA_CONTROL_STOP_EPSILON)
        {
            StopSlotSpinLoopSE();
            return;
        }

        StartSlotSpinLoopSE();
        if (m_SlotSpinLoopSource != null)
        {
            m_SlotSpinLoopSource.pitch = Mathf.Lerp(
                m_SlotSpinLoopPitchMin, m_SlotSpinLoopPitchMax, m_SlotSpinLoopSpeedNormalized);
            if (!m_IsSlotSpinLoopFading)
                m_SlotSpinLoopSource.volume = GetSlotSpinLoopVolume();
        }
    }

    /// <summary>
    /// スロットのリール回転中に再生するループSEを開始する。
    /// </summary>
    public void StartSlotSpinLoopSE()
    {
        if (m_SlotSpinLoopSource == null)
            InitializeCameraControlAudioSources();
        if (m_SlotSpinLoopSource == null || m_SlotSpinLoopClip == null)
            return;

        // 速度供給前の直接呼び出し（スピン開始直後）は全速扱いにして無音開始を防ぐ
        if (m_SlotSpinLoopSpeedNormalized <= CAMERA_CONTROL_STOP_EPSILON)
            m_SlotSpinLoopSpeedNormalized = 1f;

        m_SlotSpinLoopFadeTween?.Kill();
        m_SlotSpinLoopFadeTween = null;
        m_IsSlotSpinLoopFading = false;

        if (m_SlotSpinLoopSource.clip != m_SlotSpinLoopClip)
        {
            m_SlotSpinLoopSource.Stop();
            m_SlotSpinLoopSource.clip = m_SlotSpinLoopClip;
        }

        m_SlotSpinLoopSource.loop = true;
        m_SlotSpinLoopSource.volume = GetSlotSpinLoopVolume();
        if (!m_SlotSpinLoopSource.isPlaying)
            m_SlotSpinLoopSource.Play();
    }

    public void StopSlotSpinLoopSE()
    {
        if (m_SlotSpinLoopSource == null || !m_SlotSpinLoopSource.isPlaying)
            return;

        m_SlotSpinLoopFadeTween?.Kill();
        m_SlotSpinLoopFadeTween = null;
        m_IsSlotSpinLoopFading = false;

        if (m_SlotSpinLoopFadeOutDuration <= 0f)
        {
            m_SlotSpinLoopSource.Stop();
            m_SlotSpinLoopSource.volume = GetSlotSpinLoopVolume();
            return;
        }

        m_IsSlotSpinLoopFading = true;
        m_SlotSpinLoopFadeTween = m_SlotSpinLoopSource
            .DOFade(0f, m_SlotSpinLoopFadeOutDuration)
            .SetUpdate(true)
            .OnComplete(() =>
            {
                m_SlotSpinLoopSource.Stop();
                m_SlotSpinLoopSource.volume = GetSlotSpinLoopVolume();
                m_SlotSpinLoopFadeTween = null;
                m_IsSlotSpinLoopFading = false;
            });
    }

    float GetSlotSpinLoopVolume() =>
        m_SeVolume * m_MasterVolume * m_SlotSpinLoopVolume * m_SlotSpinLoopSpeedNormalized;

    /// <summary>実在するリーチ中だけ鳴らす上昇ループSEを開始する。</summary>
    public void StartSlotReachSE()
    {
        if (m_SlotReachLoopSource == null)
            InitializeCameraControlAudioSources();
        if (m_SlotReachLoopSource == null || m_SlotReachLoopClip == null)
            return;

        m_SlotReachFadeTween?.Kill();
        m_SlotReachFadeTween = null;
        m_IsSlotReachFading = false;

        if (m_SlotReachLoopSource.clip != m_SlotReachLoopClip)
        {
            m_SlotReachLoopSource.Stop();
            m_SlotReachLoopSource.clip = m_SlotReachLoopClip;
        }

        m_SlotReachLoopSource.loop = true;
        m_SlotReachLoopSource.volume = GetSlotReachLoopVolume();
        if (!m_SlotReachLoopSource.isPlaying)
            m_SlotReachLoopSource.Play();
    }

    /// <summary>リーチ上昇音を即時、または設定時間で収束させて停止する。</summary>
    public void StopSlotReachSE(bool immediate = false)
    {
        m_SlotReachFadeTween?.Kill();
        m_SlotReachFadeTween = null;
        m_IsSlotReachFading = false;

        if (m_SlotReachLoopSource == null)
            return;

        if (immediate || !m_SlotReachLoopSource.isPlaying || m_SlotReachFadeOutDuration <= 0f)
        {
            m_SlotReachLoopSource.Stop();
            m_SlotReachLoopSource.volume = GetSlotReachLoopVolume();
            return;
        }

        m_IsSlotReachFading = true;
        m_SlotReachFadeTween = m_SlotReachLoopSource
            .DOFade(0f, m_SlotReachFadeOutDuration)
            .SetUpdate(true)
            .SetLink(gameObject)
            .OnComplete(() =>
            {
                m_SlotReachLoopSource.Stop();
                m_SlotReachLoopSource.volume = GetSlotReachLoopVolume();
                m_SlotReachFadeTween = null;
                m_IsSlotReachFading = false;
            });
    }

    /// <summary>主演出と副演出の単発SEを専用ソースで再生する。</summary>
    public void PlaySlotPresentationSE(AudioClip mainClip, AudioClip accentClip = null)
    {
        if (m_SlotPresentationSource == null || m_SlotPresentationAccentSource == null)
            InitializeCameraControlAudioSources();

        PlaySlotPresentationClip(m_SlotPresentationSource, mainClip);
        PlaySlotPresentationClip(m_SlotPresentationAccentSource, accentClip);
    }

    /// <summary>主演出を止めずに、スロット副演出の音だけを再生する。</summary>
    public void PlaySlotPresentationAccentSE(AudioClip clip)
    {
        if (m_SlotPresentationAccentSource == null)
            InitializeCameraControlAudioSources();
        PlaySlotPresentationClip(m_SlotPresentationAccentSource, clip);
    }

    /// <summary>スロット専用の単発演出音だけを停止する。</summary>
    public void StopSlotPresentationSE()
    {
        StopSlotPresentationSource(m_SlotPresentationSource);
        StopSlotPresentationSource(m_SlotPresentationAccentSource);
    }

    void PlaySlotPresentationClip(AudioSource source, AudioClip clip)
    {
        if (source == null)
            return;

        source.Stop();
        source.clip = clip;
        source.loop = false;
        source.volume = GetSlotPresentationVolume();
        if (clip != null)
            source.Play();
    }

    static void StopSlotPresentationSource(AudioSource source)
    {
        if (source == null)
            return;

        source.Stop();
        source.clip = null;
    }

    float GetSlotReachLoopVolume() => m_SeVolume * m_MasterVolume * m_SlotReachLoopVolume;

    float GetSlotPresentationVolume() => m_SeVolume * m_MasterVolume * m_SlotPresentationVolume;

    /// <summary>
    /// チンチロのサイコロの転がり速度（角速度）に応じてループSEの音量とピッチを更新する。
    /// 呼び出し側は毎フレーム、0（静止）〜1（最高速）に正規化した速度を渡すこと。
    /// </summary>
    public void UpdateChinchiroDiceRollLoopSE(float normalizedSpeed)
    {
        m_ChinchiroDiceRollLoopSpeedNormalized = Mathf.Clamp01(normalizedSpeed);
        if (m_ChinchiroDiceRollLoopSpeedNormalized <= CAMERA_CONTROL_STOP_EPSILON)
        {
            StopChinchiroDiceRollLoopSE();
            return;
        }

        StartChinchiroDiceRollLoopSE();
        if (m_ChinchiroDiceRollLoopSource != null)
        {
            m_ChinchiroDiceRollLoopSource.pitch = Mathf.Lerp(
                m_ChinchiroDiceRollLoopPitchMin, m_ChinchiroDiceRollLoopPitchMax, m_ChinchiroDiceRollLoopSpeedNormalized);
            if (!m_IsChinchiroDiceRollLoopFading)
                m_ChinchiroDiceRollLoopSource.volume = GetChinchiroDiceRollLoopVolume();
        }
    }

    /// <summary>
    /// チンチロのサイコロが転がっている間に再生するループSEを開始する。
    /// </summary>
    public void StartChinchiroDiceRollLoopSE()
    {
        if (m_ChinchiroDiceRollLoopSource == null)
            InitializeCameraControlAudioSources();
        if (m_ChinchiroDiceRollLoopSource == null || m_ChinchiroDiceRollLoopClip == null)
            return;

        // 速度供給前の直接呼び出しは全速扱いにして無音開始を防ぐ
        if (m_ChinchiroDiceRollLoopSpeedNormalized <= CAMERA_CONTROL_STOP_EPSILON)
            m_ChinchiroDiceRollLoopSpeedNormalized = 1f;

        m_ChinchiroDiceRollLoopFadeTween?.Kill();
        m_ChinchiroDiceRollLoopFadeTween = null;
        m_IsChinchiroDiceRollLoopFading = false;

        if (m_ChinchiroDiceRollLoopSource.clip != m_ChinchiroDiceRollLoopClip)
        {
            m_ChinchiroDiceRollLoopSource.Stop();
            m_ChinchiroDiceRollLoopSource.clip = m_ChinchiroDiceRollLoopClip;
        }

        m_ChinchiroDiceRollLoopSource.loop = true;
        m_ChinchiroDiceRollLoopSource.volume = GetChinchiroDiceRollLoopVolume();
        if (!m_ChinchiroDiceRollLoopSource.isPlaying)
            m_ChinchiroDiceRollLoopSource.Play();
    }

    public void StopChinchiroDiceRollLoopSE()
    {
        if (m_ChinchiroDiceRollLoopSource == null || !m_ChinchiroDiceRollLoopSource.isPlaying)
            return;

        m_ChinchiroDiceRollLoopFadeTween?.Kill();
        m_ChinchiroDiceRollLoopFadeTween = null;
        m_IsChinchiroDiceRollLoopFading = false;

        if (m_ChinchiroDiceRollLoopFadeOutDuration <= 0f)
        {
            m_ChinchiroDiceRollLoopSource.Stop();
            m_ChinchiroDiceRollLoopSource.volume = GetChinchiroDiceRollLoopVolume();
            return;
        }

        m_IsChinchiroDiceRollLoopFading = true;
        m_ChinchiroDiceRollLoopFadeTween = m_ChinchiroDiceRollLoopSource
            .DOFade(0f, m_ChinchiroDiceRollLoopFadeOutDuration)
            .SetUpdate(true)
            .OnComplete(() =>
            {
                m_ChinchiroDiceRollLoopSource.Stop();
                m_ChinchiroDiceRollLoopSource.volume = GetChinchiroDiceRollLoopVolume();
                m_ChinchiroDiceRollLoopFadeTween = null;
                m_IsChinchiroDiceRollLoopFading = false;
            });
    }

    float GetChinchiroDiceRollLoopVolume() =>
        m_SeVolume * m_MasterVolume * m_ChinchiroDiceRollLoopVolume * m_ChinchiroDiceRollLoopSpeedNormalized;

    float GetChinchiroBowlScrapeLoopVolume() => m_SeVolume * m_MasterVolume * m_ChinchiroBowlScrapeLoopVolume;

    /// <summary>
    /// チンチロの Bowl がテーブルを擦っている間に再生するループSEを開始する。
    /// </summary>
    public void StartChinchiroBowlScrapeLoopSE()
    {
        if (m_ChinchiroBowlScrapeLoopSource == null)
            InitializeCameraControlAudioSources();
        if (m_ChinchiroBowlScrapeLoopSource == null || m_ChinchiroBowlScrapeLoopClip == null)
            return;

        m_ChinchiroBowlScrapeLoopFadeTween?.Kill();
        m_ChinchiroBowlScrapeLoopFadeTween = null;
        m_IsChinchiroBowlScrapeLoopFading = false;

        if (m_ChinchiroBowlScrapeLoopSource.clip != m_ChinchiroBowlScrapeLoopClip)
        {
            m_ChinchiroBowlScrapeLoopSource.Stop();
            m_ChinchiroBowlScrapeLoopSource.clip = m_ChinchiroBowlScrapeLoopClip;
        }

        m_ChinchiroBowlScrapeLoopSource.loop = true;
        m_ChinchiroBowlScrapeLoopSource.volume = GetChinchiroBowlScrapeLoopVolume();
        if (!m_ChinchiroBowlScrapeLoopSource.isPlaying)
            m_ChinchiroBowlScrapeLoopSource.Play();
    }

    public void StopChinchiroBowlScrapeLoopSE()
    {
        if (m_ChinchiroBowlScrapeLoopSource == null || !m_ChinchiroBowlScrapeLoopSource.isPlaying)
            return;

        m_ChinchiroBowlScrapeLoopFadeTween?.Kill();
        m_ChinchiroBowlScrapeLoopFadeTween = null;
        m_IsChinchiroBowlScrapeLoopFading = false;

        if (m_ChinchiroBowlScrapeLoopFadeOutDuration <= 0f)
        {
            m_ChinchiroBowlScrapeLoopSource.Stop();
            m_ChinchiroBowlScrapeLoopSource.volume = GetChinchiroBowlScrapeLoopVolume();
            return;
        }

        m_IsChinchiroBowlScrapeLoopFading = true;
        m_ChinchiroBowlScrapeLoopFadeTween = m_ChinchiroBowlScrapeLoopSource
            .DOFade(0f, m_ChinchiroBowlScrapeLoopFadeOutDuration)
            .SetUpdate(true)
            .OnComplete(() =>
            {
                m_ChinchiroBowlScrapeLoopSource.Stop();
                m_ChinchiroBowlScrapeLoopSource.volume = GetChinchiroBowlScrapeLoopVolume();
                m_ChinchiroBowlScrapeLoopFadeTween = null;
                m_IsChinchiroBowlScrapeLoopFading = false;
            });
    }

    /// <summary>
    /// チンチロのダイス衝突時に単発SEを再生する。強度は相対速度を0〜1に正規化した値。
    /// </summary>
    public void PlayChinchiroDiceImpactSE(float normalizedIntensity)
    {
        PlayImpactSE(
            ref m_LastChinchiroDiceImpactTime,
            m_ChinchiroDiceImpactSource,
            m_ChinchiroDiceImpactClips,
            m_ChinchiroDiceImpactVolume,
            m_ChinchiroDiceImpactMinInterval,
            m_ChinchiroDiceImpactPitchMin,
            m_ChinchiroDiceImpactPitchMax,
            normalizedIntensity);
    }

    /// <summary>
    /// ルーレットボールがフレット/ポケットへ衝突した瞬間に単発SEを再生する。強度は相対速度を0〜1に正規化した値。
    /// </summary>
    public void PlayRouletteBallImpactSE(float normalizedIntensity)
    {
        PlayImpactSE(
            ref m_LastRouletteBallImpactTime,
            m_RouletteBallImpactSource,
            m_RouletteBallImpactClips,
            m_RouletteBallImpactVolume,
            m_RouletteBallImpactMinInterval,
            m_RouletteBallImpactPitchMin,
            m_RouletteBallImpactPitchMax,
            normalizedIntensity);
    }

    /// <summary>
    /// 衝突単発SEの共通再生処理。最小間隔でデバウンスし、ランダムクリップ＋ランダムピッチで機械的な繰り返し感を避ける。
    /// SEプールの同時再生カウントを消費しないよう専用ソースの PlayOneShot を使う。
    /// </summary>
    void PlayImpactSE(
        ref float lastPlayTime,
        AudioSource source,
        AudioClip[] clips,
        float volume,
        float minInterval,
        float pitchMin,
        float pitchMax,
        float normalizedIntensity)
    {
        if (source == null || clips == null || clips.Length == 0)
            return;

        normalizedIntensity = Mathf.Clamp01(normalizedIntensity);
        if (normalizedIntensity <= CAMERA_CONTROL_STOP_EPSILON)
            return;

        if (Time.unscaledTime - lastPlayTime < minInterval)
            return;

        AudioClip clip = clips[UnityEngine.Random.Range(0, clips.Length)];
        if (clip == null)
            return;

        lastPlayTime = Time.unscaledTime;
        source.pitch = UnityEngine.Random.Range(pitchMin, pitchMax);
        source.PlayOneShot(clip, m_SeVolume * m_MasterVolume * volume * normalizedIntensity);
    }

    private AudioSource GetPooledSeSource()
    {
        for (int i = 0; i < SE_POOL_SIZE; i++)
        {
            int index = (m_SePoolIndex + i) % SE_POOL_SIZE;
            if (!m_SePool[index].isPlaying)
            {
                m_SePoolIndex = (index + 1) % SE_POOL_SIZE;
                return m_SePool[index];
            }
        }
        // 全て使用中の場合は最も古い（次のインデックス）を上書き
        AudioSource fallback = m_SePool[m_SePoolIndex];
        m_SePoolIndex = (m_SePoolIndex + 1) % SE_POOL_SIZE;
        fallback.Stop();
        return fallback;
    }

    private async UniTaskVoid TrackSeCompletion(SeType type, AudioSource source, float clipLength, bool ignoreLimit)
    {
        if (!ignoreLimit)
        {
            if (!m_SePlayingCount.ContainsKey(type)) m_SePlayingCount[type] = 0;
            m_SePlayingCount[type]++;
        }

        // クリップ実長を待つだけでなく、FadeOutAndStopSE 等による早期停止や
        // プールソースの別SEへの再利用を検知したら即座にカウントを解放する
        AudioClip playedClip = source != null ? source.clip : null;
        float elapsed = 0f;
        const float pollInterval = 0.1f;
        while (elapsed < clipLength)
        {
            await UniTask.Delay(System.TimeSpan.FromSeconds(pollInterval));
            elapsed += pollInterval;

            if (source == null || !source.isPlaying || source.clip != playedClip)
                break;
        }

        if (!ignoreLimit && m_SePlayingCount.ContainsKey(type))
        {
            m_SePlayingCount[type] = Mathf.Max(0, m_SePlayingCount[type] - 1);
        }
    }
}

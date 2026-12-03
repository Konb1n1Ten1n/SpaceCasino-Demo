using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// カジノ惑星専用のBGMリアクティブ演出ドライバー。
/// BGMの低音域スペクトル（ビート）を解析し、カジノ惑星のネオン発光・追加Bloom・
/// 照明・追加パーティクル（流星バースト）をリアルタイムに脈動させる。
///
/// - カジノ惑星ルート配下に配置する想定。出発時の SetActive(false) 連動で
///   OnEnable/OnDisable が自然に発火し、本星滞在中は停止する。
/// - さらに UIcanvasCtrl.IsAtCasinoPlanet で二重にゲートし、本星へ一切波及させない。
/// - ネオン/スカイボックスへは Shader.SetGlobalFloat（_CasinoBgmLevel / _CasinoBgmBeat）で渡す。
///   カジノ用シェーダーのみが参照し、非反応時は0にリセットするため本星は不変。
/// - Update() は使わず UniTask ループで駆動する（プロジェクト規約）。
/// </summary>
public class CasinoPlanetBgmReactor : MonoBehaviour
{
    // Shader.SetGlobalFloat 用プロパティID
    static readonly int LevelPropId = Shader.PropertyToID("_CasinoBgmLevel");
    static readonly int BeatPropId = Shader.PropertyToID("_CasinoBgmBeat");

    const int SpectrumSize = 512;

    [Header("参照")]
    [Tooltip("カジノ惑星滞在判定に使う UIcanvasCtrl。未設定時は起動時に自動検索する。")]
    [SerializeField] UIcanvasCtrl m_UICanvasCtrl;
    [Tooltip("ビートで weight を駆動するカジノ専用の追加Bloom Volume（任意）。")]
    [SerializeField] Volume m_ReactiveBloomVolume;
    [Tooltip("ビートで強度を脈動させるライト群（任意）。")]
    [SerializeField] Light[] m_ReactiveLights = Array.Empty<Light>();
    [Tooltip("強ビート時にバースト放出するカジノ専用パーティクル群（任意）。rateOverTime=0・Play状態で運用。")]
    [SerializeField] ParticleSystem[] m_BeatBurstSystems = Array.Empty<ParticleSystem>();

    [Header("低音域スペクトル解析")]
    [Tooltip("低音域として集計する開始ビン（0は直流成分なので1以上）。")]
    [SerializeField, Min(1)] int m_LowBandStartBin = 1;
    [Tooltip("低音域として集計する終了ビン。")]
    [SerializeField, Min(2)] int m_LowBandEndBin = 16;
    [Tooltip("低音域エネルギーを0..1へ正規化するゲイン。解析専用ソース（常に音量1.0相当）基準の値。")]
    [SerializeField, Min(0f)] float m_LevelGain = 60f;

    [Header("平滑化（アタック速め・ディケイ緩め）")]
    [SerializeField, Min(0f)] float m_AttackPerSec = 18f;
    [SerializeField, Min(0f)] float m_DecayPerSec = 4f;
    [Tooltip("ビート判定用の移動平均の追従速度。")]
    [SerializeField, Min(0f)] float m_AveragePerSec = 2.5f;

    [Header("ビート検出")]
    [Tooltip("移動平均に対してこの倍率を超えたらビートとみなす。")]
    [SerializeField, Min(1f)] float m_BeatThreshold = 1.4f;
    [Tooltip("ビート判定の最小間隔（秒）。")]
    [SerializeField, Min(0f)] float m_BeatCooldown = 0.18f;
    [Tooltip("ビート瞬間値が0へ戻る速度。")]
    [SerializeField, Min(0f)] float m_BeatDecayPerSec = 5f;

    [Header("演出強度")]
    [Tooltip("追加Bloom Volume の最大 weight。")]
    [SerializeField, Range(0f, 1f)] float m_BloomWeightMax = 1f;
    [Tooltip("ライト強度の最大ブースト倍率（base×(1+boost)）。")]
    [SerializeField, Min(0f)] float m_LightIntensityBoost = 0.8f;
    [Tooltip("エフェクト品質『高』時の1ビートあたりのバースト放出数。")]
    [SerializeField, Min(0)] int m_BurstCountHigh = 6;

    float[] m_Spectrum;
    float[] m_LightBaseIntensities;
    float m_Level;
    float m_Average;
    float m_Beat;
    float m_LastBeatTime = -999f;
    bool m_WasReacting;
    CancellationTokenSource m_Cts;

    void OnEnable()
    {
        if (m_UICanvasCtrl == null)
            m_UICanvasCtrl = FindFirstObjectByType<UIcanvasCtrl>(FindObjectsInactive.Include);

        m_Spectrum = new float[SpectrumSize];
        CacheLightBaseIntensities();

        m_Level = 0f;
        m_Average = 0f;
        m_Beat = 0f;
        m_WasReacting = false;

        m_Cts = CancellationTokenSource.CreateLinkedTokenSource(this.GetCancellationTokenOnDestroy());
        RunLoopAsync(m_Cts.Token).Forget();
    }

    void OnDisable()
    {
        m_Cts?.Cancel();
        m_Cts?.Dispose();
        m_Cts = null;

        // 本星へ演出を持ち越さないよう必ずベースラインへ戻す
        ResetToBaseline();
    }

    void CacheLightBaseIntensities()
    {
        if (m_ReactiveLights == null)
        {
            m_LightBaseIntensities = Array.Empty<float>();
            return;
        }

        m_LightBaseIntensities = new float[m_ReactiveLights.Length];
        for (int i = 0; i < m_ReactiveLights.Length; i++)
            m_LightBaseIntensities[i] = m_ReactiveLights[i] != null ? m_ReactiveLights[i].intensity : 0f;
    }

    async UniTaskVoid RunLoopAsync(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                Tick();
                await UniTask.Yield(PlayerLoopTiming.Update, token);
            }
        }
        catch (OperationCanceledException)
        {
            // 破棄・無効化時の正常終了
        }
    }

    void Tick()
    {
        bool shouldReact = m_UICanvasCtrl != null
            && m_UICanvasCtrl.IsAtCasinoPlanet
            && !m_UICanvasCtrl.IsMovingToPlanet;

        if (!shouldReact)
        {
            if (m_WasReacting)
                ResetToBaseline();
            m_WasReacting = false;
            return;
        }

        float dt = Time.deltaTime;

        // ---- 低音域エネルギーを取得 ----
        float rawLevel = 0f;
        AudioManager audio = AudioManager.Instance;
        if (audio != null && audio.TryGetBgmSpectrum(m_Spectrum))
        {
            int start = Mathf.Clamp(m_LowBandStartBin, 1, SpectrumSize - 1);
            int end = Mathf.Clamp(m_LowBandEndBin, start + 1, SpectrumSize);
            float sum = 0f;
            for (int i = start; i < end; i++)
                sum += m_Spectrum[i];
            float avgEnergy = sum / (end - start);
            rawLevel = Mathf.Clamp01(avgEnergy * m_LevelGain);
        }

        // ---- 平滑化（アタック速め・ディケイ緩め。フレームレート非依存）----
        float rate = rawLevel > m_Level ? m_AttackPerSec : m_DecayPerSec;
        m_Level = Mathf.Lerp(m_Level, rawLevel, 1f - Mathf.Exp(-rate * dt));

        // ---- ビート検出（移動平均比）----
        m_Average = Mathf.Lerp(m_Average, rawLevel, 1f - Mathf.Exp(-m_AveragePerSec * dt));
        if (rawLevel > m_Average * m_BeatThreshold
            && rawLevel > 0.05f
            && Time.time >= m_LastBeatTime + m_BeatCooldown)
        {
            m_Beat = 1f;
            m_LastBeatTime = Time.time;
            EmitBeatBursts();
        }
        m_Beat = Mathf.MoveTowards(m_Beat, 0f, m_BeatDecayPerSec * dt);

        // ---- 駆動 ----
        Shader.SetGlobalFloat(LevelPropId, m_Level);
        Shader.SetGlobalFloat(BeatPropId, m_Beat);

        float energy = Mathf.Clamp01(m_Level + m_Beat);

        if (m_ReactiveBloomVolume != null)
            m_ReactiveBloomVolume.weight = energy * m_BloomWeightMax;

        DriveLights(energy);

        m_WasReacting = true;
    }

    void DriveLights(float energy)
    {
        if (m_ReactiveLights == null || m_LightBaseIntensities == null) return;
        for (int i = 0; i < m_ReactiveLights.Length && i < m_LightBaseIntensities.Length; i++)
        {
            Light light = m_ReactiveLights[i];
            if (light == null) continue;
            light.intensity = m_LightBaseIntensities[i] * (1f + energy * m_LightIntensityBoost);
        }
    }

    void EmitBeatBursts()
    {
        int count = ResolveBurstCount();
        if (count <= 0 || m_BeatBurstSystems == null) return;

        foreach (ParticleSystem ps in m_BeatBurstSystems)
            if (ps != null) ps.Emit(count);
    }

    /// <summary>エフェクト品質でGPU負荷の高い追加パーティクルを段階的に抑制する（0=高 / 1=低 / 2=オフ）。</summary>
    int ResolveBurstCount()
    {
        switch (GraphicsQualityApplier.CurrentEffectQuality)
        {
            case 2: return 0;                     // オフ：追加バーストなし
            case 1: return m_BurstCountHigh / 2;  // 低：半減
            default: return m_BurstCountHigh;     // 高：フル
        }
    }

    void ResetToBaseline()
    {
        Shader.SetGlobalFloat(LevelPropId, 0f);
        Shader.SetGlobalFloat(BeatPropId, 0f);
        m_Level = 0f;
        m_Beat = 0f;

        if (m_ReactiveBloomVolume != null)
            m_ReactiveBloomVolume.weight = 0f;

        if (m_ReactiveLights != null && m_LightBaseIntensities != null)
        {
            for (int i = 0; i < m_ReactiveLights.Length && i < m_LightBaseIntensities.Length; i++)
                if (m_ReactiveLights[i] != null)
                    m_ReactiveLights[i].intensity = m_LightBaseIntensities[i];
        }
    }
}

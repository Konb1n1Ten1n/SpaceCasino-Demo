using UnityEngine;
using DG.Tweening;

[DisallowMultipleComponent]
[RequireComponent(typeof(AudioSource))]
public class SpeakerBouncer : MonoBehaviour, ICasinoBgmSpeaker
{
    [Header("Visualiser")]
    [SerializeField] SkinnedMeshRenderer m_MeshRenderer;
    [SerializeField] int m_BlendShapeIndex;
    [SerializeField, Range(0f, 100f)] float m_MinBlendShapeWeight;
    [SerializeField, Range(0f, 100f)] float m_MaxBlendShapeWeight = 65f;
    [SerializeField, Min(0.0001f)] float m_RawSignalAtFullWeight = 0.12f;
    [SerializeField] AnimationCurve m_ResponseCurve = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);
    [SerializeField] float m_SmoothSpeed = 15f;

    [Header("Speaker 3D BGM")]
    [SerializeField] AudioSource m_AudioSource;
    [SerializeField] bool m_PlayOnEnable = true;
    [SerializeField, Range(0f, 1f)] float m_MaxAudibleVolume = 0.35f;
    [SerializeField, Min(0.01f)] float m_MinDistance = 6f;
    [SerializeField, Min(0.01f)] float m_MaxDistance = 36f;
    [SerializeField, Range(0f, 1f)] float m_MaxDistanceVolume = 0.03f;
    [SerializeField, Range(0f, 1f)] float m_RearVolumeMultiplier = 0.2f;
    [SerializeField, Min(0.01f)] float m_DirectionFalloff = 1.5f;
    [SerializeField, Min(0f), Tooltip("BGM再生開始時に0から目標音量までフェードインする秒数")] float m_BgmFadeInDuration = 1.5f;

    readonly float[] m_WaveformData = new float[256];
    float m_CurrentWeight;
    float m_AuthoredVolume;
    AudioListener m_AudioListener;
    bool m_LoggedUnavailableClipData;

    // AudioManagerから供給されるBGM音量スケール（既定値1で従来通り）。
    float m_ExternalVolumeScale = 1f;

    // BGMフェードイン用Tweenと、直前が停止状態からの再生開始だったかどうかのフラグ。
    Tweener m_BgmVolumeFadeTween;
    bool m_PendingBgmFadeIn;

    void Awake()
    {
        if (m_AudioSource == null && TryGetComponent<AudioSource>(out var audioSource))
            m_AudioSource = audioSource;
        if (m_MeshRenderer == null && TryGetComponent<SkinnedMeshRenderer>(out var meshRenderer))
            m_MeshRenderer = meshRenderer;

        if (m_AudioSource != null)
        {
            m_AuthoredVolume = m_AudioSource.volume;
            ConfigureSpatialBgmSource();
        }
    }

    void OnEnable()
    {
        if (m_PlayOnEnable && m_AudioSource != null && m_AudioSource.clip != null && !m_AudioSource.isPlaying)
            m_AudioSource.Play();

        AudioManager.Instance?.RegisterCasinoBgmSpeaker(this);
    }

    void OnDisable()
    {
        AudioManager.Instance?.UnregisterCasinoBgmSpeaker(this);

        m_BgmVolumeFadeTween?.Kill();
        m_BgmVolumeFadeTween = null;
        m_PendingBgmFadeIn = false;
    }

    void Update()
    {
        UpdateDirectionalSpeakerVolume();
        UpdateVisualiser();
    }

    void ConfigureSpatialBgmSource()
    {
        m_AudioSource.playOnAwake = m_PlayOnEnable;
        m_AudioSource.loop = true;
        m_AudioSource.spatialBlend = 1f;
        m_AudioSource.minDistance = m_MinDistance;
        m_AudioSource.maxDistance = Mathf.Max(m_MinDistance, m_MaxDistance);
        m_AudioSource.rolloffMode = AudioRolloffMode.Custom;
        m_AudioSource.SetCustomCurve(
            AudioSourceCurveType.CustomRolloff,
            AnimationCurve.EaseInOut(0f, 1f, 1f, m_MaxDistanceVolume));
        m_AudioSource.dopplerLevel = 0f;
    }

    void UpdateDirectionalSpeakerVolume()
    {
        if (m_AudioSource == null)
            return;

        if (m_AudioListener == null)
            m_AudioListener = FindFirstObjectByType<AudioListener>();
        if (m_AudioListener == null)
            return;

        Vector3 toListener = m_AudioListener.transform.position - transform.position;
        if (toListener.sqrMagnitude <= 0.0001f)
            return;

        float frontAlignment = Mathf.Clamp01((Vector3.Dot(transform.forward, toListener.normalized) + 1f) * 0.5f);
        float directionWeight = Mathf.Pow(frontAlignment, m_DirectionFalloff);
        float directionalVolume = Mathf.Lerp(m_RearVolumeMultiplier, 1f, directionWeight);
        m_AudioSource.volume = m_AuthoredVolume * m_MaxAudibleVolume * directionalVolume * m_ExternalVolumeScale;
    }

    void UpdateVisualiser()
    {
        if (m_MeshRenderer == null)
            return;

        float signal01 = 0f;
        if (m_AudioSource != null && m_AudioSource.isPlaying)
            signal01 = ReadRawClipSignal01();

        float response = m_ResponseCurve != null
            ? Mathf.Clamp01(m_ResponseCurve.Evaluate(signal01))
            : signal01;
        float minWeight = Mathf.Clamp(m_MinBlendShapeWeight, 0f, 100f);
        float maxWeight = Mathf.Clamp(Mathf.Max(minWeight, m_MaxBlendShapeWeight), 0f, 100f);
        float targetWeight = Mathf.Lerp(minWeight, maxWeight, response);

        m_CurrentWeight = Mathf.Lerp(m_CurrentWeight, targetWeight, Time.deltaTime * m_SmoothSpeed);
        m_MeshRenderer.SetBlendShapeWeight(m_BlendShapeIndex, m_CurrentWeight);
    }

    float ReadRawClipSignal01()
    {
        AudioClip clip = m_AudioSource.clip;
        if (clip == null || clip.samples <= 0 || clip.channels <= 0)
            return 0f;

        int frameCount = Mathf.Max(1, m_WaveformData.Length / clip.channels);
        int maxStartSample = Mathf.Max(0, clip.samples - frameCount);
        int startSample = Mathf.Clamp(m_AudioSource.timeSamples, 0, maxStartSample);
        if (!clip.GetData(m_WaveformData, startSample))
        {
            if (!m_LoggedUnavailableClipData)
            {
                Debug.LogWarning("[SpeakerBouncer] AudioClip.GetData is unavailable. Set the clip Load Type to Decompress On Load.", this);
                m_LoggedUnavailableClipData = true;
            }
            return 0f;
        }

        float sumSquares = 0f;
        for (int i = 0; i < m_WaveformData.Length; i++)
            sumSquares += m_WaveformData[i] * m_WaveformData[i];

        float rms = Mathf.Sqrt(sumSquares / m_WaveformData.Length);
        return Mathf.Clamp01(rms / m_RawSignalAtFullWeight);
    }

    /// <summary>
    /// AudioManagerからBGMクリップを供給する。CasinoSceneの公式BGMに切り替える際に使用する。
    /// </summary>
    public void SetBgmClip(AudioClip clip)
    {
        if (m_AudioSource == null || clip == null)
            return;

        if (m_AudioSource.clip != clip)
        {
            m_AudioSource.Stop();
            m_AudioSource.clip = clip;
        }

        ConfigureSpatialBgmSource();
        if (!m_AudioSource.isPlaying)
        {
            // 停止状態からの再生開始のみフェードイン対象とする（音量スライダー変更時の即時反映とは区別する）。
            m_PendingBgmFadeIn = true;
            m_AudioSource.Play();
        }
    }

    /// <summary>
    /// AudioManagerのBGM音量設定（マスター/BGMスライダー）を反映する。
    /// 直前がSetBgmClipによる停止状態からの再生開始だった場合は0から目標音量までフェードインし、
    /// フェードイン中に本メソッドが再度呼ばれた場合（音量スライダー変更等）はフェード先の目標値だけ更新する。
    /// </summary>
    public void ApplyBgmVolumeScale(float scale)
    {
        float targetScale = Mathf.Max(0f, scale);

        if (m_PendingBgmFadeIn)
        {
            m_PendingBgmFadeIn = false;
            m_ExternalVolumeScale = 0f;
            m_BgmVolumeFadeTween?.Kill();
            m_BgmVolumeFadeTween = DOTween.To(
                    () => m_ExternalVolumeScale,
                    value => m_ExternalVolumeScale = value,
                    targetScale,
                    m_BgmFadeInDuration)
                .SetUpdate(true);
            return;
        }

        if (m_BgmVolumeFadeTween != null && m_BgmVolumeFadeTween.IsActive())
        {
            // フェードイン中に音量設定側から呼ばれた場合は、フェード先の目標値だけ差し替える。
            m_BgmVolumeFadeTween.ChangeEndValue(targetScale, true);
            return;
        }

        m_ExternalVolumeScale = targetScale;
        UpdateDirectionalSpeakerVolume();
    }

    void OnValidate()
    {
        if (m_AudioSource == null && TryGetComponent<AudioSource>(out var audioSource))
            m_AudioSource = audioSource;
        if (m_AudioSource != null)
            ConfigureSpatialBgmSource();
    }
}

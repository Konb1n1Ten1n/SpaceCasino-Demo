using DG.Tweening;
using UnityEngine;

/// <summary>
/// カジノ卓のローカルライト制御。常時は弱く点灯し、その卓のプレイ中のみ強く点灯する。
/// 卓インスタンスの子（Light を持つ GameObject）に付与し、CasinoTableSessionCtrl から切り替える。
/// GPU負荷を抑えるためシャドウは使わず、強度フェードのみで表現する。
/// </summary>
public sealed class CasinoTableLight : MonoBehaviour
{
    [SerializeField, Tooltip("制御対象のライト。未設定なら自身から取得する")]
    Light m_Light;

    [SerializeField, Min(0f), Tooltip("非プレイ時の強度（常時弱点灯）")]
    float m_IdleIntensity = 0.75f;

    [SerializeField, Min(0f), Tooltip("プレイ中の強度")]
    float m_PlayIntensity = 3f;

    [SerializeField, Min(0.01f), Tooltip("強度切替のフェード秒数")]
    float m_FadeDuration = 0.4f;

    Tween m_FadeTween;

    void Awake()
    {
        if (m_Light == null)
            TryGetComponent(out m_Light);
        if (m_Light != null)
            m_Light.intensity = m_IdleIntensity;
    }

    /// <summary>プレイ中の強点灯へ切り替える（false で常時弱点灯へ戻す）</summary>
    public void SetPlayMode(bool isPlaying)
    {
        if (m_Light == null)
            return;

        m_FadeTween?.Kill();
        m_FadeTween = m_Light
            .DOIntensity(isPlaying ? m_PlayIntensity : m_IdleIntensity, m_FadeDuration)
            .SetLink(gameObject);
    }

    void OnDestroy()
    {
        m_FadeTween?.Kill();
    }
}

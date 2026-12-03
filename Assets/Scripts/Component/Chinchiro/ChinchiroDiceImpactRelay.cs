using System;
using UnityEngine;

/// <summary>
/// チンチロのダイスにアタッチし、衝突イベントを ChinchiroView へ中継する。
/// 物理コールバックは Rigidbody と同じ GameObject でしか受け取れないため薄いリレーとして実装し、
/// 音を鳴らすかどうかの判断は受け取り側（ChinchiroView → AudioManager）に委ねる。
/// ChinchiroView.CacheDiceState から実行時に AddComponent される。
/// </summary>
public sealed class ChinchiroDiceImpactRelay : MonoBehaviour
{
    Action<float> m_OnImpact;
    bool m_IsRelayActive;

    /// <summary>ChinchiroView から一度だけ呼び出す。引数は衝突相対速度（m/s）を受け取るコールバック。</summary>
    public void Initialize(Action<float> onImpact) => m_OnImpact = onImpact;

    /// <summary>ロール演出中のみ有効化する。演出外の位置リセット等で誤発火させないためのゲート。</summary>
    public void SetRelayActive(bool isActive) => m_IsRelayActive = isActive;

    void OnCollisionEnter(Collision collision)
    {
        if (!m_IsRelayActive || m_OnImpact == null)
            return;

        m_OnImpact.Invoke(collision.relativeVelocity.magnitude);
    }
}

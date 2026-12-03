using DG.Tweening;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// インジケータ等のゆっくり点滅（アルファの Yoyo ループ）。
/// </summary>
public class RetroBlink : MonoBehaviour
{
    [Tooltip("点滅させる Graphic（Image / TMP など）")]
    [SerializeField] Graphic m_Target;

    [Tooltip("片道の点滅時間（秒）")]
    [SerializeField, Min(0.05f)] float m_Interval = 0.8f;

    [Tooltip("最小アルファ")]
    [SerializeField, Range(0f, 1f)] float m_MinAlpha = 0.15f;

    Tween m_Tween;

    void OnEnable()
    {
        if (m_Target == null) return;

        Color c = m_Target.color;
        c.a = 1f;
        m_Target.color = c;

        m_Tween = m_Target.DOFade(m_MinAlpha, m_Interval)
            .SetLoops(-1, LoopType.Yoyo)
            .SetLink(gameObject);
    }

    void OnDisable()
    {
        m_Tween?.Kill();
        m_Tween = null;
    }
}

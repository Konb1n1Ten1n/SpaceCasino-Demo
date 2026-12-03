using DG.Tweening;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// CRTチャンネル切替ノイズ。Play() で一瞬だけ全画面ノイズを表示し、UVをずらしてちらつかせる。
/// GameObject は通常非アクティブにしておき、Play() が自身をアクティブ化・終了時に非アクティブ化する。
/// </summary>
public class RetroChannelNoise : MonoBehaviour
{
    [Tooltip("演出全体のフェード制御用 CanvasGroup")]
    [SerializeField] CanvasGroup m_Group;

    [Tooltip("ノイズテクスチャを表示する RawImage（uvRect をずらす）")]
    [SerializeField] RawImage m_NoiseImage;

    [Tooltip("ノイズ表示時間（秒）")]
    [SerializeField, Min(0.02f)] float m_Duration = 0.12f;

    [Tooltip("UVをずらす回数")]
    [SerializeField, Range(1, 8)] int m_JitterSteps = 3;

    Sequence m_Sequence;

    /// <summary>チャンネル切替ノイズを1回再生する。再生中の再呼び出しは演出を先頭からやり直す。</summary>
    public void Play()
    {
        if (m_Group == null) return;

        m_Sequence?.Kill();
        gameObject.SetActive(true);
        m_Group.alpha = 1f;

        m_Sequence = DOTween.Sequence().SetLink(gameObject);
        float stepTime = m_Duration / m_JitterSteps;
        for (int i = 0; i < m_JitterSteps; i++)
        {
            m_Sequence.AppendCallback(() =>
            {
                if (m_NoiseImage != null)
                {
                    Rect uv = m_NoiseImage.uvRect;
                    uv.x = Random.value;
                    uv.y = Random.value;
                    m_NoiseImage.uvRect = uv;
                }
            });
            m_Sequence.AppendInterval(stepTime);
        }
        m_Sequence.Append(m_Group.DOFade(0f, 0.05f));
        m_Sequence.OnComplete(() => gameObject.SetActive(false));
    }

    void OnDisable()
    {
        m_Sequence?.Kill();
        m_Sequence = null;
    }
}

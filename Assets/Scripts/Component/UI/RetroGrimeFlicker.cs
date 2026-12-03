using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 廃れた古い端末の「ほのかな揺らぎ」。発光のごく微かな呼吸、まれな微小明滅、
/// 走査線のゆっくりした流れを担う。常時HUDの退色・摩耗表現に添える控えめな演出。
/// Update を使わず DOTween（呼吸・走査線）と UniTask（まれな明滅）で駆動する。
///
/// 呼吸は Graphic.color のアルファを、明滅は CanvasRenderer のアルファ乗算を使う。
/// 両者は別チャンネルのため衝突せず、既存の色代入（レアリティ色など）とも干渉しない。
/// </summary>
public class RetroGrimeFlicker : MonoBehaviour
{
    [Header("発光の呼吸")]
    [Tooltip("ごく微かにアルファを呼吸させる Graphic 群（発光文字・枠など）")]
    [SerializeField] Graphic[] m_GlowTargets;
    [Tooltip("呼吸の振幅（元アルファからの下げ幅）")]
    [SerializeField, Range(0f, 0.5f)] float m_BreatheAmplitude = 0.06f;
    [Tooltip("ひと呼吸の片道秒数（大きいほどゆっくり）")]
    [SerializeField, Min(0.2f)] float m_BreathePeriod = 3.5f;

    [Header("まれな明滅")]
    [Tooltip("明滅の発生間隔（秒・ランダム範囲）")]
    [SerializeField] Vector2 m_FlickerInterval = new Vector2(6f, 16f);
    [Tooltip("明滅で一瞬沈むアルファ倍率（0.6=6割まで沈む）")]
    [SerializeField, Range(0f, 1f)] float m_FlickerDrop = 0.6f;
    [Tooltip("明滅1パルスの長さ（秒）")]
    [SerializeField, Min(0.01f)] float m_FlickerDuration = 0.06f;

    [Header("走査線の流れ（任意）")]
    [Tooltip("ゆっくり縦スクロールさせる走査線 RawImage（未設定なら無効）")]
    [SerializeField] RawImage m_ScanScroll;
    [Tooltip("走査線スクロール速度（UV/秒・微小・符号で向き）")]
    [SerializeField] float m_ScanScrollSpeed = 0.012f;

    readonly List<Tween> m_Tweens = new List<Tween>();
    float[] m_BaseAlpha;
    CancellationTokenSource m_Cts;

    void OnEnable()
    {
        // 呼吸: 各ターゲットのアルファを base <-> base-amplitude で Yoyo
        if (m_GlowTargets != null)
        {
            m_BaseAlpha = new float[m_GlowTargets.Length];
            for (int i = 0; i < m_GlowTargets.Length; i++)
            {
                Graphic g = m_GlowTargets[i];
                if (g == null) continue;

                // 明滅用の乗算アルファは常に基準へ戻しておく
                g.canvasRenderer.SetAlpha(1f);

                m_BaseAlpha[i] = g.color.a;
                float min = Mathf.Clamp01(m_BaseAlpha[i] - m_BreatheAmplitude);
                Tween tw = g.DOFade(min, m_BreathePeriod)
                    .SetLoops(-1, LoopType.Yoyo)
                    .SetEase(Ease.InOutSine)
                    .SetLink(gameObject);
                m_Tweens.Add(tw);
            }
        }

        // 走査線スクロール: uvRect.y を 0->±1 で回し続ける
        if (m_ScanScroll != null && !Mathf.Approximately(m_ScanScrollSpeed, 0f))
        {
            float dur = 1f / Mathf.Max(0.0001f, Mathf.Abs(m_ScanScrollSpeed));
            float dir = Mathf.Sign(m_ScanScrollSpeed);
            Tween scan = DOVirtual.Float(0f, dir, dur, v =>
            {
                if (m_ScanScroll == null) return;
                Rect r = m_ScanScroll.uvRect;
                r.y = v;
                m_ScanScroll.uvRect = r;
            }).SetLoops(-1, LoopType.Restart).SetEase(Ease.Linear).SetLink(gameObject);
            m_Tweens.Add(scan);
        }

        // まれな明滅
        m_Cts = new CancellationTokenSource();
        FlickerLoopAsync(m_Cts.Token).Forget();
    }

    void OnDisable()
    {
        foreach (Tween t in m_Tweens)
            t?.Kill();
        m_Tweens.Clear();

        m_Cts?.Cancel();
        m_Cts?.Dispose();
        m_Cts = null;

        // 元アルファ（色・乗算とも）へ戻す
        if (m_GlowTargets != null && m_BaseAlpha != null)
        {
            for (int i = 0; i < m_GlowTargets.Length; i++)
            {
                Graphic g = m_GlowTargets[i];
                if (g == null || i >= m_BaseAlpha.Length) continue;

                Color c = g.color;
                c.a = m_BaseAlpha[i];
                g.color = c;
                g.canvasRenderer.SetAlpha(1f);
            }
        }
    }

    async UniTaskVoid FlickerLoopAsync(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                float wait = UnityEngine.Random.Range(m_FlickerInterval.x, m_FlickerInterval.y);
                await UniTask.Delay(TimeSpan.FromSeconds(wait), ignoreTimeScale: true, cancellationToken: token);

                int pulses = UnityEngine.Random.Range(1, 3); // 1〜2回の素早い沈み
                for (int p = 0; p < pulses && !token.IsCancellationRequested; p++)
                {
                    SetFlickerAlpha(m_FlickerDrop);
                    await UniTask.Delay(TimeSpan.FromSeconds(m_FlickerDuration), ignoreTimeScale: true, cancellationToken: token);
                    SetFlickerAlpha(1f);
                    await UniTask.Delay(TimeSpan.FromSeconds(m_FlickerDuration * 0.6f), ignoreTimeScale: true, cancellationToken: token);
                }
            }
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>
    /// 明滅は CanvasRenderer のアルファ乗算で表現する。
    /// 呼吸（color.a）とは別チャンネルのため、両者が同時でも打ち消し合わない。
    /// </summary>
    void SetFlickerAlpha(float mul)
    {
        if (m_GlowTargets == null) return;
        foreach (Graphic g in m_GlowTargets)
        {
            if (g == null) continue;
            g.canvasRenderer.SetAlpha(mul);
        }
    }
}

using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using TMPro;
using UnityEngine;

/// <summary>
/// ヘッダーの MET（ミッション経過時間）表示。起動からの実時間を1秒間隔で更新する。
/// </summary>
public class RetroMetClock : MonoBehaviour
{
    [Tooltip("表示先の TMP テキスト")]
    [SerializeField] TMP_Text m_Text;

    [Tooltip("時刻の前に付ける接頭辞")]
    [SerializeField] string m_Prefix = "MET ";

    CancellationTokenSource m_Cts;

    void OnEnable()
    {
        m_Cts = new CancellationTokenSource();
        UpdateLoopAsync(m_Cts.Token).Forget();
    }

    void OnDisable()
    {
        m_Cts?.Cancel();
        m_Cts?.Dispose();
        m_Cts = null;
    }

    async UniTaskVoid UpdateLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            if (m_Text != null)
            {
                TimeSpan elapsed = TimeSpan.FromSeconds(Time.realtimeSinceStartupAsDouble);
                m_Text.text = m_Prefix + elapsed.ToString(@"hh\:mm\:ss");
            }

            await UniTask.Delay(1000, ignoreTimeScale: true, cancellationToken: token);
        }
    }
}

using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace SpaceCasino.House
{
    /// <summary>筐体画面が確認した出来事だけを鳴らす。音量・同時再生数は既存のAudioManagerに従う。</summary>
    public sealed class HouseMiniGameAudio : MonoBehaviour
    {
        private int m_Generation;

        public static void Click(SeType type = SeType.ArcadeSelect) => AudioManager.Instance?.PlaySE(type);
        public void Cancel() => m_Generation++;
        private void OnDisable() => Cancel();

        public void PlaySequence(IReadOnlyList<SeType> cues)
        {
            // 選択や同じ状態の再描画では、進行中の結果音を取り消さない。
            if (cues.Count == 0 || !isActiveAndEnabled) return;
            var copy = new SeType[cues.Count];
            for (int i = 0; i < copy.Length; i++) copy[i] = cues[i];
            PlayAsync(copy, ++m_Generation).Forget();
        }

        private async UniTaskVoid PlayAsync(SeType[] cues, int generation)
        {
            var token = this.GetCancellationTokenOnDestroy();
            for (int i = 0; i < cues.Length; i++)
            {
                if (i > 0 && await UniTask.Delay(160, ignoreTimeScale: true, cancellationToken: token).SuppressCancellationThrow()) return;
                if (this == null || !isActiveAndEnabled || generation != m_Generation) return;
                Click(cues[i]);
            }
        }
    }
}

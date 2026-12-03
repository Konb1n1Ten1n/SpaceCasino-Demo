using UnityEngine;

namespace SpaceCasino.Story
{
    /// <summary>
    /// 物語の吹き出しの調整値。
    /// ⚠️ コードに数値を直接書かないこと。ここが唯一の置き場である。
    /// </summary>
    [CreateAssetMenu(fileName = "StoryConfig", menuName = "Story/StoryConfigSO")]
    public sealed class StoryConfigSO : ScriptableObject
    {
        [Header("段階の進行")]
        [Min(0), Tooltip("段階2へ上がる捕獲累計（AND 条件。もう一方は「その段を出し切ったこと」）")]
        public int Stage2CaptureThreshold = 5;

        [Min(0), Tooltip("段階3へ上がる捕獲累計")]
        public int Stage3CaptureThreshold = 15;

        [Min(0f)]
        public float EndingCaptureFreeSeconds = 900f;

        [Header("出す間隔")]
        [Min(0f), Tooltip("ゲーム内トリガの最短間隔（秒）。捕獲だけはこれを無視する")]
        public float InGameCooldownSeconds = 90f;

        [Min(0f), Tooltip("タイトルが出そろってから吹き出しを出すまで（秒）")]
        public float TitleShowDelaySeconds = 1.2f;

        // ⚠️ 2026-08-21 に「目立たなくする」ため一段短くした（ユーザー決定）。
        //    32文字で 6.4秒 → 4.7秒。消え際は FadeOutSeconds を 0.6→1.0 に伸ばして
        //    ぱたりと消えないようにしてある。短くするならフェードアウトも合わせて見ること
        [Header("表示時間")]
        [Min(0f), Tooltip("表示時間の基準（秒）")]
        public float BaseDisplaySeconds = 2.5f;

        [Min(0f), Tooltip("本文1文字あたりの加算（秒）")]
        public float SecondsPerCharacter = 0.07f;

        [Min(0f), Tooltip("表示時間の下限（秒）")]
        public float MinDisplaySeconds = 3f;

        [Min(0f), Tooltip("表示時間の上限（秒）。ロシア語はここに当たる想定")]
        public float MaxDisplaySeconds = 6.5f;

        [Header("フェード")]
        [Min(0f)] public float FadeInSeconds = 0.35f;
        [Min(0f)] public float FadeOutSeconds = 1f;

        [Header("タイトル")]
        [Min(0f), Tooltip("タイトルでスロット走査の完了を待つ上限（秒）。超えたら出さない")]
        public float TitleSlotScanWaitTimeoutSeconds = 5f;

        [Min(0f), Tooltip("タイトルUIが実際に出そろうのを待つ上限（秒）。超えたら出さない")]
        public float TitleUiVisibleWaitTimeoutSeconds = 30f;

        [Header("その他の演出との待ち合わせ")]
        [Min(0f), Tooltip("緑化テロップが引くのを待つ上限（秒）。超えたら重なりを承知で進む")]
        public float GrowthTelopWaitTimeoutSeconds = 20f;

        /// <summary>本文の長さから表示時間を求める。</summary>
        public float ResolveDisplaySeconds(string body)
        {
            int length = string.IsNullOrEmpty(body) ? 0 : body.Length;
            float seconds = BaseDisplaySeconds + SecondsPerCharacter * length;
            return Mathf.Clamp(seconds, MinDisplaySeconds, Mathf.Max(MinDisplaySeconds, MaxDisplaySeconds));
        }

        /// <summary>その段階から次の段階へ上がるのに要る捕獲累計。上げ先が無ければ int.MaxValue。</summary>
        public int GetCaptureThresholdForNextStage(int currentStage)
        {
            return currentStage switch
            {
                1 => Stage2CaptureThreshold,
                2 => Stage3CaptureThreshold,
                _ => int.MaxValue,   // S4（クリア後）はエンディング到達が条件。本書の範囲では到達しない
            };
        }
    }
}

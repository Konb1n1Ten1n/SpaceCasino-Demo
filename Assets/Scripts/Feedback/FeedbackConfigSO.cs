using UnityEngine;

namespace SpaceCasino.Feedback
{
    /// <summary>
    /// ゲーム内フィードバックの送信設定。
    /// Assets/Resources/FeedbackConfig.asset として配置し、FeedbackConfigSO.Load() 経由で参照する。
    /// EndpointUrl / ClientToken が空のあいだフィードバック機能は自動的に無効化される。
    /// </summary>
    [CreateAssetMenu(fileName = "FeedbackConfig", menuName = "SpaceCasino/FeedbackConfigSO")]
    public class FeedbackConfigSO : ScriptableObject
    {
        const string RESOURCE_PATH = "FeedbackConfig";

        static FeedbackConfigSO s_Instance;

        [Header("送信先")]
        [Tooltip("Cloudflare Worker のエンドポイント URL。空のときフィードバック機能は無効になる")]
        public string EndpointUrl = "";

        [Tooltip("Worker の CLIENT_TOKEN と同じ文字列。X-SC-Client ヘッダで送る識別子（秘密情報ではない）")]
        public string ClientToken = "";

        [Header("送信制限")]
        [Tooltip("送信のタイムアウト秒数")]
        [Min(1f)] public float TimeoutSeconds = 20f;

        [Tooltip("連続送信のクールダウン秒数（サーバー側でも別途制限している）")]
        [Min(0f)] public float CooldownSeconds = 60f;

        [Tooltip("1セッションで送信できる最大件数")]
        [Min(1)] public int MaxSendsPerSession = 5;

        [Tooltip("本文の最大文字数")]
        [Min(1)] public int MaxBodyLength = 1000;

        [Header("スクリーンショット")]
        [Tooltip("添付スクリーンショットの最大幅。これを超える場合は縦横比を保って縮小する")]
        [Min(320)] public int ScreenshotMaxWidth = 1280;

        [Tooltip("JPEG 品質")]
        [Range(1, 100)] public int ScreenshotJpegQuality = 75;

        [Header("ログ")]
        [Tooltip("添付する直近エラーログの最大件数。0 でログを添付しない")]
        [Min(0)] public int MaxLogEntries = 30;

        /// <summary>送信に必要な設定が揃っているかどうか。</summary>
        public bool IsConfigured =>
            !string.IsNullOrWhiteSpace(EndpointUrl) && !string.IsNullOrWhiteSpace(ClientToken);

        /// <summary>Resources から共有設定を読み込む。未配置なら null を返す。</summary>
        public static FeedbackConfigSO Load()
        {
#if PORTFOLIO_DEMO
            return null;
#else
            if (s_Instance != null) return s_Instance;

            s_Instance = Resources.Load<FeedbackConfigSO>(RESOURCE_PATH);
            if (s_Instance == null)
                Debug.LogWarning($"[Feedback] Resources/{RESOURCE_PATH}.asset が見つかりません。フィードバック送信は無効になります。");

            return s_Instance;
#endif
        }
    }
}

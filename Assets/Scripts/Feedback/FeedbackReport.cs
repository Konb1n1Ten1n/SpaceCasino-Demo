using System;
using UnityEngine;

namespace SpaceCasino.Feedback
{
    /// <summary>
    /// 送信するフィードバック1件分のデータ。
    /// ToJson() が返す JSON のフィールド名は Worker 側の validatePayload / postToDiscord と一致させること。
    /// </summary>
    public class FeedbackReport
    {
        public FeedbackCategory Category = FeedbackCategory.Bug;
        public string Body = string.Empty;

        public string Version = string.Empty;
        public string Build = string.Empty;
        public string Language = string.Empty;
        public string Os = string.Empty;
        public string Gpu = string.Empty;
        public string Resolution = string.Empty;
        public string Scene = string.Empty;
        public string Playtime = string.Empty;
        public string Chips = string.Empty;
        public string Network = string.Empty;
        public string SessionId = string.Empty;
        public string Logs = string.Empty;

        /// <summary>Worker が期待する JSON へ直列化する。</summary>
        public string ToJson()
        {
            var dto = new PayloadDto
            {
                category = Category.ToWireValue(),
                body = Body ?? string.Empty,
                version = Version ?? string.Empty,
                build = Build ?? string.Empty,
                language = Language ?? string.Empty,
                os = Os ?? string.Empty,
                gpu = Gpu ?? string.Empty,
                resolution = Resolution ?? string.Empty,
                scene = Scene ?? string.Empty,
                playtime = Playtime ?? string.Empty,
                chips = Chips ?? string.Empty,
                network = Network ?? string.Empty,
                sessionId = SessionId ?? string.Empty,
                logs = Logs ?? string.Empty,
            };

            return JsonUtility.ToJson(dto);
        }

        // JsonUtility はフィールド名をそのまま出力するため、
        // Worker 側のキー名（小文字キャメル）に合わせた専用 DTO を用意する
        [Serializable]
        class PayloadDto
        {
            public string category;
            public string body;
            public string version;
            public string build;
            public string language;
            public string os;
            public string gpu;
            public string resolution;
            public string scene;
            public string playtime;
            public string chips;
            public string network;
            public string sessionId;
            public string logs;
        }
    }

    /// <summary>付帯情報の収集ヘルパー。プレイ状況は UI 層から渡してもらう。</summary>
    public static class FeedbackContext
    {
        static string s_SessionId;

        /// <summary>
        /// このプレイセッションを識別する短いID。
        /// 個人を特定するものではなく、同一プレイでの複数報告を紐づけるためだけに使う。
        /// </summary>
        public static string SessionId
        {
            get
            {
                if (string.IsNullOrEmpty(s_SessionId))
                    s_SessionId = Guid.NewGuid().ToString("N").Substring(0, 8);
                return s_SessionId;
            }
        }

        /// <summary>環境情報（バージョン・OS・GPU・解像度）を report に書き込む。</summary>
        public static void FillEnvironment(FeedbackReport report)
        {
            if (report == null) return;

            report.Version = string.IsNullOrEmpty(Application.version) ? "0.0.0" : Application.version;
            // 制限つきビルドは体験版とプレイテスト版の2種類あるので、報告先で区別できるよう3値にする
            report.Build = DemoBuild.IsPlaytest ? "playtest" : (DemoBuild.IsDemo ? "demo" : "product");
            report.Os = SystemInfo.operatingSystem;
            report.Gpu = $"{SystemInfo.graphicsDeviceName} ({SystemInfo.graphicsDeviceType})";
            report.Resolution = $"{Screen.width}x{Screen.height} {(Screen.fullScreen ? "FS" : "Win")}";
            report.SessionId = SessionId;
        }

        /// <summary>プレイ時間表記（このセッションの経過時間）を返す。</summary>
        public static string FormatSessionPlaytime()
        {
            TimeSpan span = TimeSpan.FromSeconds(Time.realtimeSinceStartup);
            return $"{(int)span.TotalHours:00}:{span.Minutes:00}:{span.Seconds:00}";
        }
    }
}

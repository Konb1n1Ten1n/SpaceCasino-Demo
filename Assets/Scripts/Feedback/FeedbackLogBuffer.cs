using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

namespace SpaceCasino.Feedback
{
    /// <summary>
    /// 直近のエラー・例外ログを保持するリングバッファ。
    /// 起動直後の例外も拾えるよう RuntimeInitializeOnLoadMethod で購読する。
    /// 取り出し時にユーザー名・実パスをマスキングする。
    /// </summary>
    public static class FeedbackLogBuffer
    {
        const int CAPACITY = 60;

        /// <summary>
        /// 通信の足跡の保持件数。エラーログとは別枠で持つ。
        /// 切断の直前に何が起きていたかを追うには、エラーになっていない出来事
        /// （接続・着席・卓の要求）の並びが要る。
        /// </summary>
        const int BREADCRUMB_CAPACITY = 40;

        /// <summary>足跡1行の最大文字数。</summary>
        const int BREADCRUMB_MAX_LENGTH = 300;

        static readonly Queue<string> s_Entries = new Queue<string>(CAPACITY);
        static readonly Queue<string> s_Breadcrumbs = new Queue<string>(BREADCRUMB_CAPACITY);
        static readonly object s_Lock = new object();
        static bool s_Subscribed;

        /// <summary>直前に積んだ足跡の本文（連続重複を畳むための比較用）。</summary>
        static string s_LastBreadcrumbBody;

        /// <summary>直前の足跡が連続して重複した回数。</summary>
        static int s_RepeatedBreadcrumbCount;

        // "C:\Users\名前" / "/Users/名前" / "/home/名前" のユーザー名部分を伏せる
        static readonly Regex s_WindowsUserPath = new Regex(
            @"(?<prefix>[A-Za-z]:[\\/]Users[\\/])(?<name>[^\\/]+)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        static readonly Regex s_UnixUserPath = new Regex(
            @"(?<prefix>/Users/|/home/)(?<name>[^/]+)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Subscribe()
        {
            // このプロジェクトはドメインリロード無効設定のため、
            // Play モード再開時に静的状態が残る。二重購読と前回ログの持ち越しを防ぐ。
            Application.logMessageReceivedThreaded -= OnLogMessage;
            Application.logMessageReceivedThreaded += OnLogMessage;
            s_Subscribed = true;

            lock (s_Lock)
            {
                s_Entries.Clear();
                s_Breadcrumbs.Clear();
                s_LastBreadcrumbBody = null;
                s_RepeatedBreadcrumbCount = 0;
            }
        }

        /// <summary>購読済みかどうか（デバッグ確認用）。</summary>
        public static bool IsSubscribed => s_Subscribed;

        /// <summary>
        /// 保持している通信の足跡の件数（送信内容の明示に使う）。
        /// 畳んでいる連続分は、送信時に1行へまとめられるぶんを足して数える。
        /// ⚠️ ここで実際に吐き出してはいけない。件数を読むだけでリングの最古の1件が
        ///    押し出される（＝読み取りが観測対象を変える）ことになる。
        /// </summary>
        public static int BreadcrumbCount
        {
            get
            {
                lock (s_Lock)
                {
                    return s_Breadcrumbs.Count + (s_RepeatedBreadcrumbCount > 0 ? 1 : 0);
                }
            }
        }

        /// <summary>
        /// 通信の足跡を1行積む。
        ///
        /// ⚠️ エラーログではないので <see cref="OnLogMessage"/> には乗らない。
        ///    Mirror はハンドラ内の例外で接続を切る（exceptionsDisconnect が既定 true）ため、
        ///    切断そのものは Debug.LogError として残るが、「その直前に誰が何を要求したか」は
        ///    どこにも残らない。原因の切り分けにはその並びが要る。
        /// ⚠️ SteamID や表示名をそのまま入れないこと。送信されるフィードバックに載る。
        /// ⚠️ Unity API を呼ばないこと。ログ購読と同じロックを共有しており、
        ///    メインスレッド以外から呼ばれても壊れないようにしてある。
        /// </summary>
        public static void AddBreadcrumb(string message)
        {
            if (string.IsNullOrEmpty(message)) return;

            // ⚠️ 1行の長さを必ず切ること。トランスポート例外はスタックトレース込みで
            //    数KBになるため、切らないと40件で送信ペイロードが破綻する。
            if (message.Length > BREADCRUMB_MAX_LENGTH)
                message = message.Substring(0, BREADCRUMB_MAX_LENGTH) + "…";

            lock (s_Lock)
            {
                // ⚠️ 連続する同一メッセージは畳むこと。回線が切れるとトランスポートエラーが
                //    連発し、それだけでリングが埋まって、本当に追いたい接続・着席の並びが
                //    押し出される。畳んだ回数は次の別メッセージの直前に1行で残す。
                if (s_LastBreadcrumbBody == message)
                {
                    s_RepeatedBreadcrumbCount++;
                    return;
                }

                FlushPendingRepeatLocked();
                s_LastBreadcrumbBody = message;
                EnqueueBreadcrumb($"[{DateTime.Now:HH:mm:ss.fff}] {message}");
            }
        }

        /// <summary>
        /// 畳んでいた連続分を1行にして吐き出す。ロックを取った状態で呼ぶこと。
        /// ⚠️ 読み出し側からも必ず呼ぶこと。「次の別メッセージが来たら吐く」だけにすると、
        ///    同じエラーが出続けている最中に送信された場合に回数が丸ごと落ちる。
        ///    回線が死んだときはトランスポートエラーが延々と続くので、
        ///    切断調査で一番効く「何回起きたか」を取りこぼすのはまさにその場面である。
        /// </summary>
        static void FlushPendingRepeatLocked()
        {
            if (s_RepeatedBreadcrumbCount <= 0) return;

            EnqueueBreadcrumb($"（直前のメッセージが他に {s_RepeatedBreadcrumbCount} 回）");
            s_RepeatedBreadcrumbCount = 0;

            // ⚠️ 比較用の本文も忘れずに落とすこと。残したままにすると、吐き出した直後に
            //    同じメッセージが来たときの集計行が集計行の真下に並び、
            //    「集計行そのものが繰り返された」ようにしか読めなくなる。
            s_LastBreadcrumbBody = null;
        }

        /// <summary>ロックを取った状態で呼ぶこと。</summary>
        static void EnqueueBreadcrumb(string entry)
        {
            if (s_Breadcrumbs.Count >= BREADCRUMB_CAPACITY)
                s_Breadcrumbs.Dequeue();
            s_Breadcrumbs.Enqueue(entry);
        }

        static void OnLogMessage(string condition, string stackTrace, LogType type)
        {
            if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert)
                return;

            // 別スレッドから呼ばれるため、ここでは Unity API を触らず文字列の積み込みだけ行う
            string trace = TrimStackTrace(stackTrace, 3);
            string entry = string.IsNullOrEmpty(trace)
                ? $"[{type}] {condition}"
                : $"[{type}] {condition}\n{trace}";

            lock (s_Lock)
            {
                if (s_Entries.Count >= CAPACITY)
                    s_Entries.Dequeue();
                s_Entries.Enqueue(entry);
            }
        }

        /// <summary>保持しているエラーログの件数。</summary>
        public static int Count
        {
            get { lock (s_Lock) { return s_Entries.Count; } }
        }

        /// <summary>
        /// 直近ログをマスキングして返す。1件も無ければ空文字列。
        /// Application.persistentDataPath を参照するためメインスレッドから呼ぶこと。
        /// </summary>
        public static string GetMaskedLog(int maxEntries)
        {
            if (maxEntries <= 0) return string.Empty;

            string[] snapshot;
            string[] breadcrumbs;
            lock (s_Lock)
            {
                // 畳んでいた連続分をここで吐き出してから取り出す
                FlushPendingRepeatLocked();

                if (s_Entries.Count == 0 && s_Breadcrumbs.Count == 0) return string.Empty;
                snapshot = s_Entries.ToArray();
                breadcrumbs = s_Breadcrumbs.ToArray();
            }

            int start = Mathf.Max(0, snapshot.Length - maxEntries);
            var sb = new StringBuilder(1024);
            for (int i = start; i < snapshot.Length; i++)
                sb.AppendLine(snapshot[i]);

            // 足跡はエラーの後ろへ回す。エラー本体を上限で切り落とさないため、
            // また「エラーは無いが切断された」場合にも必ず残るようにするため。
            if (breadcrumbs.Length > 0)
            {
                sb.AppendLine("---- 通信の足跡 ----");
                for (int i = 0; i < breadcrumbs.Length; i++)
                    sb.AppendLine(breadcrumbs[i]);
            }

            return Mask(sb.ToString());
        }

        /// <summary>ユーザー名・実パスを伏せ字に置き換える。</summary>
        public static string Mask(string source)
        {
            if (string.IsNullOrEmpty(source)) return string.Empty;

            string masked = source;

            // 実データパスはユーザー名を含むため先に記号へ置き換える
            masked = ReplacePath(masked, Application.persistentDataPath, "<persistentData>");
            masked = ReplacePath(masked, Application.dataPath, "<data>");

            masked = s_WindowsUserPath.Replace(masked, "${prefix}<user>");
            masked = s_UnixUserPath.Replace(masked, "${prefix}<user>");

            // 上記パターンに載らない箇所（ウィンドウタイトル等）に残るユーザー名も潰す
            string userName = System.Environment.UserName;
            if (!string.IsNullOrEmpty(userName) && userName.Length >= 3)
                masked = masked.Replace(userName, "<user>");

            return masked;
        }

        static string ReplacePath(string source, string target, string replacement)
        {
            if (string.IsNullOrEmpty(target)) return source;

            string result = source.Replace(target, replacement);
            // Unity のパスは "/" 区切りだが、.NET 由来のログは "\" 区切りで出るため両方を潰す
            result = result.Replace(target.Replace('/', '\\'), replacement);
            return result;
        }

        static string TrimStackTrace(string stackTrace, int maxLines)
        {
            if (string.IsNullOrEmpty(stackTrace) || maxLines <= 0) return string.Empty;

            string[] lines = stackTrace.Split('\n');
            int count = Mathf.Min(maxLines, lines.Length);
            var sb = new StringBuilder(256);
            for (int i = 0; i < count; i++)
            {
                string line = lines[i].TrimEnd();
                if (line.Length == 0) continue;
                if (sb.Length > 0) sb.Append('\n');
                sb.Append("  ").Append(line);
            }
            return sb.ToString();
        }
    }
}

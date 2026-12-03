using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Cysharp.Threading.Tasks;
using UnityEditor;
using UnityEngine;

namespace SpaceCasino.EditorTools
{
    /// <summary>
    /// Play Mode で実フローを自動走行させ、例外・エラーログを収集して JSON に書き出す。
    /// 並列作業パイプラインの L2 ゲート本体。見た目の正しさは判定しない。
    /// </summary>
    public static class AutoPlaythrough
    {
        // Disable Domain Reload が有効なので static は Play を跨いで残る。
        // 走行開始時に必ず全部初期化すること。
        static bool s_Running;
        static int s_StepIndex;
        static double s_StepStartedAt;
        static double s_RunStartedAt;
        static string s_ReportPath;
        static readonly List<StepResult> s_Steps = new List<StepResult>();
        static readonly List<LogEntry> s_Errors = new List<LogEntry>();

        /// <summary>
        /// Editor 自身が出した例外。ゲームの不具合ではないので errors に入れず ok にも影響させないが、
        /// 握り潰さずレポートに全件残す。
        /// </summary>
        static readonly List<LogEntry> s_EditorNoise = new List<LogEntry>();

        /// <summary>
        /// Editor 由来とみなすスタックフレームの接頭辞。
        /// Play 突入時に Inspector のリスト表示が壊れる Unity 標準の不具合がここに該当する。
        ///
        /// このリストは今後も足りなくなることがあるが、それでよい。
        /// 足りないときの症状は「Editor のノイズが errors に出る」＝目に見える偽陽性であって、
        /// 「本物のエラーを見逃す」ではない。安全側に倒れる設計なので予防的に広げず、
        /// 実際に観測したフレームだけを追加すること。
        /// </summary>
        static readonly string[] EditorNoiseFramePrefixes =
        {
            "UnityEditor.",
            "UnityEngine.UIElements.",
            "UnityEngine.Bindings.",

            // Editor の IMGUI イベント配送の最外周。
            // 実測で、同じ Inspector の不具合でも配送経路が 2 通りあり、片方だけこのフレームで終わっていた
            // （もう片方は UnityEditor.RetainedMode.UpdateSchedulers で終わる）。
            "UnityEngine.GUIUtility.",
        };

        /// <summary>ステップが 1 つ完了するたびに、そのステップ名で発火する。L3 の撮影がここに乗る。</summary>
        public static event Action<string> StepCompleted;

        /// <summary>走行するステップ列。走行開始のたびに組み直す。</summary>
        static Step[] s_StepDefs = Array.Empty<Step>();

        /// <summary>現在のステップに入場済みか（開始ログと計測開始を 1 回に限定する）。</summary>
        static bool s_StepEntered;

        /// <summary>現在のステップのアクションを呼び終えたか（「1 回だけ呼ぶ」の保証）。</summary>
        static bool s_ActionInvoked;

        /// <summary>アクションを呼んだ時刻。遷移が始まらなかったことの検出に使う。</summary>
        static double s_ActionInvokedAt;

        /// <summary>
        /// 遷移ステップで IsMovingToPlanet == true を一度でも観測したか。
        /// これをラッチせずに false を待つと、遷移が始まる前に即通過してしまう。
        /// </summary>
        static bool s_TransitionLatched;

        /// <summary>走行開始時刻（ISO 8601）。レポートの startedAt に入れる。</summary>
        static string s_StartedAtIso = string.Empty;

        /// <summary>アクション実行後、遷移の開始（IsMovingToPlanet == true）を待つ上限秒数。</summary>
        const double TransitionStartTimeoutSeconds = 5.0;

        /// <summary>
        /// 保留の要求数。0 より大きいあいだ、次ステップへの遷移とアクション実行を行わない。
        /// L3 の撮影が「次のステップが始まる前に撮る」ために使う。
        /// </summary>
        static int s_HoldCount;

        /// <summary>いま続いている保留が始まった時刻。安全タイムアウトの判定に使う。</summary>
        static double s_HoldStartedAt;

        /// <summary>保留を要求している理由（入れ子になるので複数持つ）。タイムアウト時の記録に使う。</summary>
        static readonly List<string> s_HoldReasons = new List<string>();

        /// <summary>
        /// 保留の安全タイムアウト秒数。購読側が EndHold を呼び忘れても走行が永久に止まらないよう、
        /// これを超えたら強制的に解除して続行する。
        /// </summary>
        const double HoldTimeoutSeconds = 30.0;

        /// <summary>既定のレポート出力先（プロジェクトルート基準）。</summary>
        const string DefaultReportDirectoryName = ".autoplaythrough";
        const string DefaultReportFileName = "report.json";

        // ------------------------------------------------------------------
        // エントリポイント
        // ------------------------------------------------------------------

        /// <summary>メニューから手動で自動走行を開始する。レポートは既定の場所に出る。</summary>
        [MenuItem("Tools/並列パイプライン/自動走行を実行")]
        public static void RunFromMenu()
        {
            Run(null);
        }

        /// <summary>
        /// 自動走行を開始する。/verify-auto から execute_code 経由で呼ぶ用。
        /// 呼び出しは即座に戻り、以降は EditorApplication.update が状態機械を回す。
        /// </summary>
        /// <param name="reportPath">レポートの出力先。空なら &lt;プロジェクトルート&gt;/.autoplaythrough/report.json を使う。</param>
        public static void Run(string reportPath)
        {
            if (s_Running)
            {
                // Debug.LogError を使うとレポートの errors に自分のログが混ざるので警告に留める。
                Debug.LogWarning("[自動走行] すでに走行中のため、新しい走行は開始しない。");
                return;
            }

            // Disable Domain Reload により前回の走行の値が残っているので、ここで全部初期化する。
            // StepCompleted だけは購読側（L3 の撮影）が Run の直前に登録するため、意図的に消さない。
            s_Steps.Clear();
            s_Errors.Clear();
            s_EditorNoise.Clear();
            s_StepIndex = 0;
            s_StepEntered = false;
            s_ActionInvoked = false;
            s_ActionInvokedAt = 0.0;
            s_TransitionLatched = false;

            // Disable Domain Reload により前回の走行の保留が残っていることがあるので、必ず 0 に戻す。
            s_HoldCount = 0;
            s_HoldStartedAt = 0.0;
            s_HoldReasons.Clear();

            s_StepDefs = BuildSteps();
            s_ReportPath = ResolveReportPath(reportPath);
            s_RunStartedAt = EditorApplication.timeSinceStartup;
            s_StepStartedAt = s_RunStartedAt;
            s_StartedAtIso = DateTimeOffset.Now.ToString("o", CultureInfo.InvariantCulture);
            s_Running = true;

            // 二重購読を確実に防ぐため、必ず解除してから購読する
            // （Disable Domain Reload だと前回の走行のデリゲートが残っていることがある）。
            EditorApplication.update -= OnEditorUpdate;
            EditorApplication.update += OnEditorUpdate;
            Application.logMessageReceived -= OnLogMessageReceived;
            Application.logMessageReceived += OnLogMessageReceived;

            Debug.Log($"[自動走行] 走行を開始する（全 {s_StepDefs.Length} ステップ）。レポート: {s_ReportPath}");
        }

        // ------------------------------------------------------------------
        // 保留機構（L3 の撮影が「次のステップが始まる前に撮る」ために使う）
        // ------------------------------------------------------------------

        /// <summary>
        /// 撮影などのために、次ステップの実行を一時的に止める。BeginHold と EndHold は必ず対で呼ぶ。
        /// StepCompleted の購読ハンドラの中から同期的に呼ぶこと
        /// （次の EditorApplication.update より前に立てないと、次ステップのアクションが先に走ってしまう）。
        /// </summary>
        public static void BeginHold(string reason)
        {
            string label = string.IsNullOrEmpty(reason) ? "(理由なし)" : reason;

            // 入れ子の一番外側でだけ時刻を記録する（安全タイムアウトは連続した保留の合計で測る）。
            if (s_HoldCount <= 0)
            {
                s_HoldCount = 0;
                s_HoldStartedAt = EditorApplication.timeSinceStartup;
            }

            s_HoldCount++;
            s_HoldReasons.Add(label);
            Debug.Log($"[自動走行] 走行を保留する（{label}、保留数 {s_HoldCount}）");
        }

        /// <summary>保留を 1 つ解除する。対になっていない呼び出しは警告して無視する（0 未満にはしない）。</summary>
        public static void EndHold(string reason)
        {
            string label = string.IsNullOrEmpty(reason) ? "(理由なし)" : reason;

            if (s_HoldCount <= 0)
            {
                s_HoldCount = 0;
                s_HoldReasons.Clear();
                Debug.LogWarning($"[自動走行] 対になっていない EndHold を無視する（{label}）");
                return;
            }

            s_HoldCount--;

            int at = s_HoldReasons.LastIndexOf(label);
            if (at < 0) at = s_HoldReasons.Count - 1;
            if (at >= 0) s_HoldReasons.RemoveAt(at);

            if (s_HoldCount > 0)
            {
                Debug.Log($"[自動走行] 保留を 1 つ解除した（{label}、残り {s_HoldCount}）");
                return;
            }

            double held = EditorApplication.timeSinceStartup - s_HoldStartedAt;
            ShiftTimersBy(held);
            s_HoldReasons.Clear();
            Debug.Log($"[自動走行] 走行の保留を解除した（{label}、{held.ToString("F1", CultureInfo.InvariantCulture)} 秒）");
        }

        /// <summary>
        /// 保留中の処理。安全タイムアウトを超えていれば強制解除して true（＝このフレームから走行を続行）を返す。
        /// まだ保留を続ける場合は false を返す。
        /// </summary>
        static bool ReleaseHoldIfTimedOut()
        {
            double held = EditorApplication.timeSinceStartup - s_HoldStartedAt;
            if (held < HoldTimeoutSeconds) return false;

            string reasons = s_HoldReasons.Count > 0 ? string.Join(", ", s_HoldReasons) : "(理由なし)";

            // 購読側が EndHold を呼び忘れた場合の保険。走行は続行するが、失敗として必ず記録に残す。
            s_Errors.Add(new LogEntry(CurrentStepName(), "HoldTimeout", reasons, string.Empty));

            // Debug.LogError にすると自分のログが errors に二重で入るので警告に留める。
            Debug.LogWarning($"[自動走行] 保留が {HoldTimeoutSeconds.ToString("F0", CultureInfo.InvariantCulture)} 秒を超えたので強制的に解除して続行する（{reasons}）");

            s_HoldCount = 0;
            s_HoldReasons.Clear();
            ShiftTimersBy(held);
            return true;
        }

        /// <summary>
        /// 保留していた時間ぶん、計測の開始時刻を後ろへずらす。
        /// これをしないと「こちらの都合で止めていた時間」がステップのタイムアウトを食いつぶす。
        /// 保留が一度も要求されなければ呼ばれないので、従来の走行の挙動は変わらない。
        /// </summary>
        static void ShiftTimersBy(double seconds)
        {
            if (seconds <= 0.0) return;

            s_StepStartedAt += seconds;
            if (s_ActionInvokedAt > 0.0) s_ActionInvokedAt += seconds;
        }

        // ------------------------------------------------------------------
        // ステップ定義
        // ------------------------------------------------------------------

        static Step[] BuildSteps()
        {
            return new[]
            {
                // 1. Play Mode に入る
                new Step("EnterPlayMode", 60.0, EnterPlayModeAction, o => EditorApplication.isPlaying),

                // 2. タイトル画面が出るまで待つ
                new Step("WaitForTitle", 90.0, null, o => o.Title),

                // 3. 「惑星へ降り立つ」を押す
                //    ⚠️ GameStartButton() ではなく BeginLandingImmediately() を呼ぶこと。
                //       前者はセーブスロット選択画面を開くので、自動走行はそこで止まる。
                //       スロット選択そのものの検証はこのゲートの守備範囲外（手動で行う）。
                new Step("StartGame", 30.0,
                    () => InvokeOnCanvas(canvas => canvas.BeginLandingImmediately()),
                    o => !o.Title),

                // 4. 着地演出の完了を待つ（判定できる公開フラグが無いので固定待機）
                Step.Hold("WaitForLanding", 20.0),

                // 5. ホーム惑星で放置する（NPC・VFX を回して例外を誘発させる）
                Step.Hold("SettleHome", 10.0),

                // 6. カジノ惑星へ移動する
                //    OnTravelConfirmButton() は m_IsTravelConfirmVisible が立っていないと即 return するため使わない。
                Step.Transition("TravelToCasino", 120.0,
                    () => InvokeOnCanvas(canvas => canvas.TravelToPlanetAsync(SpaceCasino.RabbitHomeworld.GamePlanetId.Casino).Forget()),
                    o => o.HasCanvas && o.Casino),

                // 7. カジノ惑星で放置する
                Step.Hold("SettleCasino", 10.0),

                // 8. ホーム惑星へ戻る
                Step.Transition("ReturnHome", 120.0,
                    () => InvokeOnCanvas(canvas => canvas.TravelToPlanetAsync(SpaceCasino.RabbitHomeworld.GamePlanetId.Home).Forget()),
                    o => o.HasCanvas && !o.Casino),

                // 9. タイトルへ戻る
                //    InGame_ReturnToTitleAsync() は処理の冒頭で IsTitleScreenActive = true を立てるため、
                //    目的地フラグだけで判定すると 0 秒で誤って完了する。IsMovingToPlanet のラッチが主軸。
                Step.Transition("ReturnToTitle", 120.0,
                    () => InvokeOnCanvas(canvas => canvas.InGame_ReturnToTitle()),
                    o => o.HasCanvas && o.Title),

                // 10. Play Mode を抜ける
                new Step("ExitPlayMode", 60.0, ExitPlayModeAction, o => !EditorApplication.isPlaying),
            };
        }

        static bool EnterPlayModeAction()
        {
            EditorApplication.EnterPlaymode();
            return true;
        }

        static bool ExitPlayModeAction()
        {
            EditorApplication.ExitPlaymode();
            return true;
        }

        /// <summary>
        /// UIcanvasCtrl を捕まえて操作する。まだ生成されていないフレームは false を返し、
        /// 「まだ準備できていない」として次フレームで再試行する（タイムアウトで失敗になる）。
        /// プロジェクト規約により FindObjectOfType は使わない。
        /// </summary>
        static bool InvokeOnCanvas(Action<UIcanvasCtrl> action)
        {
            UIcanvasCtrl canvas = UnityEngine.Object.FindAnyObjectByType<UIcanvasCtrl>();
            if (canvas == null) return false;

            action(canvas);
            return true;
        }

        /// <summary>
        /// このフレームのゲーム側の状態をまとめて 1 回だけ読む。
        /// IsTitleScreenActive は static なので UIcanvasCtrl が取れなくても読める。
        /// </summary>
        static Observation Observe()
        {
            UIcanvasCtrl canvas = UnityEngine.Object.FindAnyObjectByType<UIcanvasCtrl>();
            bool hasCanvas = canvas != null;

            return new Observation(
                UIcanvasCtrl.IsTitleScreenActive,
                hasCanvas && canvas.IsAtCasinoPlanet,
                hasCanvas && canvas.IsMovingToPlanet,
                hasCanvas);
        }

        // ------------------------------------------------------------------
        // 状態機械の駆動
        // ------------------------------------------------------------------

        static void OnEditorUpdate()
        {
            if (!s_Running)
            {
                // 走行していないのに呼ばれたら購読が残っているので外す。
                EditorApplication.update -= OnEditorUpdate;
                return;
            }

            if (s_StepIndex < 0 || s_StepIndex >= s_StepDefs.Length)
            {
                Finish();
                return;
            }

            // 撮影などで保留が要求されているあいだは、次ステップへ進まずアクションも実行しない。
            // 保留が無ければ（s_HoldCount == 0）この行は素通りするので、従来の走行と 1 フレームも変わらない。
            if (s_HoldCount > 0 && !ReleaseHoldIfTimedOut()) return;

            Step step = s_StepDefs[s_StepIndex];

            // ステップ入場は 1 回だけ。ここで時間計測を開始する。
            if (!s_StepEntered)
            {
                s_StepEntered = true;
                s_StepStartedAt = EditorApplication.timeSinceStartup;
                Debug.Log($"[自動走行] ステップ {s_StepIndex + 1}/{s_StepDefs.Length} {step.Name} を開始");
            }

            // 時間は EditorApplication.timeSinceStartup で測る。
            // Time.time / Time.deltaTime は timeScale と Play 状態に影響されるので使わない。
            double elapsed = EditorApplication.timeSinceStartup - s_StepStartedAt;

            // アクションはステップ入場後に「1 回だけ」呼ぶ。
            // EditorApplication.update は毎フレーム走るので、ここを守らないと遷移中に何十回も再入して壊れる。
            if (!s_ActionInvoked)
            {
                bool invoked;
                try
                {
                    invoked = step.Enter == null || step.Enter();
                }
                catch (Exception e)
                {
                    // ゲーム側から飛んできた例外は errors に残したいので LogException で流す
                    // （LogType.Exception は収集対象）。
                    Debug.LogException(e);
                    FailCurrentStep("exception");
                    return;
                }

                if (!invoked)
                {
                    // UIcanvasCtrl がまだ生成されていない等。タイムアウトまで待ち続ける。
                    if (step.TimeoutSeconds > 0.0 && elapsed >= step.TimeoutSeconds) FailCurrentStep("timeout");
                    return;
                }

                s_ActionInvoked = true;
                s_ActionInvokedAt = EditorApplication.timeSinceStartup;

                // アクションの効果は次フレーム以降に現れるので、この場では完了判定しない。
                return;
            }

            // 固定待機のステップ（完了条件が無いもの）
            if (step.HoldSeconds > 0.0)
            {
                if (elapsed >= step.HoldSeconds) CompleteCurrentStep(elapsed);
                return;
            }

            Observation observation = Observe();

            if (step.IsTransition)
            {
                UpdateTransitionStep(step, observation, elapsed);
                return;
            }

            bool done;
            try
            {
                done = step.IsDone == null || step.IsDone(observation);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                FailCurrentStep("exception");
                return;
            }

            if (done)
            {
                CompleteCurrentStep(elapsed);
                return;
            }

            if (step.TimeoutSeconds > 0.0 && elapsed >= step.TimeoutSeconds) FailCurrentStep("timeout");
        }

        /// <summary>
        /// 遷移ステップ（惑星間移動・タイトル復帰）の完了判定。
        /// 目的地フラグだけで判定してはいけない。InGame_ReturnToTitleAsync() は処理の冒頭で
        /// IsTitleScreenActive = true を立てるため、遷移が始まった瞬間に完了と誤判定してしまう。
        /// 正しい完了シグナルは IsMovingToPlanet が true になってから false に戻ること。
        /// </summary>
        static void UpdateTransitionStep(Step step, Observation observation, double elapsed)
        {
            // まだ遷移の開始を観測していない
            if (!s_TransitionLatched)
            {
                if (observation.HasCanvas && observation.Moving)
                {
                    s_TransitionLatched = true;
                    Debug.Log($"[自動走行] {step.Name} の遷移開始を検出した（IsMovingToPlanet = true）");
                }
                else if (EditorApplication.timeSinceStartup - s_ActionInvokedAt >= TransitionStartTimeoutSeconds)
                {
                    // 多重押下ガード（if (m_IsMovingToPlanet) return;）に弾かれた場合などがここに来る。
                    // 目的地フラグが最初から期待値でも、遷移していない以上は通さない。
                    FailCurrentStep("transition-not-started");
                    return;
                }
            }

            // 遷移が終わった（moving が false に戻った）うえで、目的地フラグが期待値になっているか
            if (s_TransitionLatched && observation.HasCanvas && !observation.Moving)
            {
                bool reached;
                try
                {
                    reached = step.IsDone == null || step.IsDone(observation);
                }
                catch (Exception e)
                {
                    Debug.LogException(e);
                    FailCurrentStep("exception");
                    return;
                }

                if (reached)
                {
                    CompleteCurrentStep(elapsed);
                    return;
                }
            }

            if (step.TimeoutSeconds > 0.0 && elapsed >= step.TimeoutSeconds)
            {
                FailCurrentStep(s_TransitionLatched ? "transition-timeout" : "timeout");
            }
        }

        static void CompleteCurrentStep(double seconds)
        {
            Step step = s_StepDefs[s_StepIndex];
            s_Steps.Add(new StepResult(step.Name, true, seconds, string.Empty, Observe(), s_TransitionLatched));
            Debug.Log($"[自動走行] ステップ {s_StepIndex + 1}/{s_StepDefs.Length} {step.Name} が完了（{seconds.ToString("F1", CultureInfo.InvariantCulture)} 秒）");

            RaiseStepCompleted(step.Name);
            AdvanceStep();
        }

        static void FailCurrentStep(string reason)
        {
            Step step = s_StepDefs[s_StepIndex];
            double seconds = EditorApplication.timeSinceStartup - s_StepStartedAt;
            Observation observation = Observe();
            s_Steps.Add(new StepResult(step.Name, false, seconds, reason, observation, s_TransitionLatched));

            // Debug.LogError にすると自分のログが errors に混ざるので警告に留める。
            Debug.LogWarning($"[自動走行] ステップ {s_StepIndex + 1}/{s_StepDefs.Length} {step.Name} が失敗（理由: {reason}、{seconds.ToString("F1", CultureInfo.InvariantCulture)} 秒）");

            int exitIndex = s_StepDefs.Length - 1;

            // 最後の ExitPlayMode で失敗した場合はもう逃げ場が無いので、そのまま終了する。
            if (s_StepIndex >= exitIndex)
            {
                s_StepIndex = s_StepDefs.Length;
                Finish();
                return;
            }

            // 残りのステップは飛ばして ExitPlayMode に直行する（Play Mode を開いたまま放置しない）。
            for (int i = s_StepIndex + 1; i < exitIndex; i++)
            {
                s_Steps.Add(new StepResult(s_StepDefs[i].Name, false, 0.0, "skipped", observation, false));
            }

            Debug.Log("[自動走行] 残りのステップを飛ばして ExitPlayMode に直行する");
            s_StepIndex = exitIndex;
            s_StepEntered = false;
            s_ActionInvoked = false;
            s_ActionInvokedAt = 0.0;
            s_TransitionLatched = false;
            s_StepStartedAt = EditorApplication.timeSinceStartup;
        }

        static void AdvanceStep()
        {
            s_StepIndex++;
            s_StepEntered = false;
            s_ActionInvoked = false;
            s_ActionInvokedAt = 0.0;
            s_TransitionLatched = false;
            s_StepStartedAt = EditorApplication.timeSinceStartup;

            if (s_StepIndex >= s_StepDefs.Length) Finish();
        }

        /// <summary>
        /// StepCompleted を発火する。購読側（L3 の撮影）が例外を投げても走行は止めず、
        /// 握り潰した例外はレポートの errors に HookException として記録する。
        /// </summary>
        static void RaiseStepCompleted(string stepName)
        {
            Action<string> handler = StepCompleted;
            if (handler == null) return;

            // 1 つの購読者が投げても後続の購読者に届くよう、1 件ずつ呼ぶ。
            Delegate[] subscribers = handler.GetInvocationList();
            for (int i = 0; i < subscribers.Length; i++)
            {
                try
                {
                    ((Action<string>)subscribers[i])(stepName);
                }
                catch (Exception e)
                {
                    s_Errors.Add(new LogEntry(stepName, "HookException", e.Message ?? string.Empty, e.StackTrace ?? string.Empty));
                    Debug.LogWarning($"[自動走行] StepCompleted の購読側で例外が出たが、走行は継続する: {e.Message}");
                }
            }
        }

        // ------------------------------------------------------------------
        // ログ収集
        // ------------------------------------------------------------------

        static void OnLogMessageReceived(string condition, string stackTrace, LogType type)
        {
            // Warning と Log は収集しない（自分の進捗ログを errors に混ぜないため）。
            if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;

            var entry = new LogEntry(
                CurrentStepName(),
                type.ToString(),
                condition ?? string.Empty,
                stackTrace ?? string.Empty);

            // Application.logMessageReceived は Editor 自身の例外も拾う。
            // Inspector の再描画で落ちたものをゲームのエラーとして数えると偽陽性になるので分けて記録する。
            if (IsEditorNoise(entry.Stack))
            {
                s_EditorNoise.Add(entry);
                return;
            }

            s_Errors.Add(entry);
        }

        /// <summary>
        /// スタックトレースの全フレームが Editor 由来かを判定する。
        /// 1 フレームでも他が混ざれば false（安全側）。
        /// たとえば UnityEngine.Animator の中で落ちたものはゲーム由来として数える。
        /// スタックが空のものは判定できないので false にして errors 行きにする。
        /// </summary>
        static bool IsEditorNoise(string stackTrace)
        {
            if (string.IsNullOrEmpty(stackTrace)) return false;

            bool sawFrame = false;
            string[] lines = stackTrace.Split('\n');

            for (int i = 0; i < lines.Length; i++)
            {
                string frame = NormalizeStackFrame(lines[i]);
                if (frame.Length == 0) continue;

                sawFrame = true;
                if (!IsEditorFrame(frame)) return false;
            }

            // フレームを 1 つも読み取れなければ判定不能。安全側に倒して errors に入れる。
            return sawFrame;
        }

        /// <summary>
        /// スタックの 1 行から型名の先頭を取り出す。
        /// "  at Foo.Bar () [0x00000] in &lt;...&gt;:0" や "(wrapper managed-to-native) Foo:Bar ()" を吸収する。
        /// </summary>
        static string NormalizeStackFrame(string line)
        {
            string frame = (line ?? string.Empty).Trim();
            if (frame.Length == 0) return string.Empty;

            // "(wrapper ...)" のような装飾を落とす。
            while (frame.Length > 0 && frame[0] == '(')
            {
                int close = frame.IndexOf(')');
                if (close < 0) return string.Empty;

                frame = frame.Substring(close + 1).Trim();
            }

            // Mono 形式の "at " を落とす。
            if (frame.StartsWith("at ", StringComparison.Ordinal)) frame = frame.Substring(3).Trim();

            return frame;
        }

        static bool IsEditorFrame(string frame)
        {
            for (int i = 0; i < EditorNoiseFramePrefixes.Length; i++)
            {
                if (frame.StartsWith(EditorNoiseFramePrefixes[i], StringComparison.Ordinal)) return true;
            }

            return false;
        }

        static string CurrentStepName()
        {
            if (s_StepIndex < 0 || s_StepIndex >= s_StepDefs.Length) return string.Empty;
            return s_StepDefs[s_StepIndex].Name;
        }

        // ------------------------------------------------------------------
        // 終了処理とレポート出力
        // ------------------------------------------------------------------

        static void Finish()
        {
            if (!s_Running) return;

            // 後始末は必ず通る。ここを外すと次の走行でログが多重記録される。
            s_Running = false;
            EditorApplication.update -= OnEditorUpdate;
            Application.logMessageReceived -= OnLogMessageReceived;

            double durationSeconds = EditorApplication.timeSinceStartup - s_RunStartedAt;
            string finishedAtIso = DateTimeOffset.Now.ToString("o", CultureInfo.InvariantCulture);

            // ok は「全ステップが ok かつ errors が空」のときだけ true。
            bool ok = s_Errors.Count == 0;
            for (int i = 0; i < s_Steps.Count; i++)
            {
                if (s_Steps[i].Ok) continue;
                ok = false;
                break;
            }

            WriteReport(ok, s_StartedAtIso, finishedAtIso, durationSeconds);

            // 除外した件数は必ず表に出す（黙って捨てると、本物のエラーを見逃したのか分からなくなる）。
            Debug.Log($"[自動走行] Editor 由来として errors から除外した例外: {s_EditorNoise.Count} 件（詳細はレポートの editorNoise を見ること）");
            Debug.Log($"[自動走行] 走行を終了した（結果: {(ok ? "成功" : "失敗")}、{durationSeconds.ToString("F1", CultureInfo.InvariantCulture)} 秒、エラー {s_Errors.Count} 件）。レポート: {s_ReportPath}");
        }

        static void WriteReport(bool ok, string startedAtIso, string finishedAtIso, double durationSeconds)
        {
            // JsonUtility は List<T> の入れ子と null の扱いが弱いので StringBuilder で手組みする。
            var sb = new StringBuilder(4096);
            sb.Append("{\n");
            sb.Append("  \"ok\": ").Append(Bool(ok)).Append(",\n");
            sb.Append("  \"startedAt\": ").Append(Quote(startedAtIso)).Append(",\n");
            sb.Append("  \"finishedAt\": ").Append(Quote(finishedAtIso)).Append(",\n");
            sb.Append("  \"durationSeconds\": ").Append(Number(durationSeconds)).Append(",\n");

            sb.Append("  \"steps\": [");
            for (int i = 0; i < s_Steps.Count; i++)
            {
                StepResult step = s_Steps[i];
                sb.Append(i == 0 ? "\n" : ",\n");
                sb.Append("    { \"name\": ").Append(Quote(step.Name));
                sb.Append(", \"ok\": ").Append(Bool(step.Ok));
                sb.Append(", \"seconds\": ").Append(Number(step.Seconds));
                sb.Append(", \"reason\": ").Append(Quote(step.Reason)).Append(",\n");
                sb.Append("      \"observed\": { \"title\": ").Append(Bool(step.Title));
                sb.Append(", \"casino\": ").Append(Bool(step.Casino));
                sb.Append(", \"moving\": ").Append(Bool(step.Moving));
                sb.Append(", \"latched\": ").Append(Bool(step.Latched)).Append(" } }");
            }
            sb.Append(s_Steps.Count == 0 ? "],\n" : "\n  ],\n");

            AppendLogArray(sb, "errors", s_Errors, true);

            // Editor 由来として除外したものも、握り潰さず同じ形式で全件残す。
            AppendLogArray(sb, "editorNoise", s_EditorNoise, false);

            sb.Append("}\n");

            try
            {
                string directory = Path.GetDirectoryName(s_ReportPath);
                if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory)) Directory.CreateDirectory(directory);

                // BOM なしの UTF-8 で書き出す。
                File.WriteAllText(s_ReportPath, sb.ToString(), new UTF8Encoding(false));
            }
            catch (Exception e)
            {
                // ここは既にログ購読を解除したあとなので、errors には混ざらない。
                Debug.LogError($"[自動走行] レポートの書き出しに失敗した: {s_ReportPath} / {e.Message}");
            }
        }

        /// <summary>errors / editorNoise を同じ形式で書き出す。</summary>
        static void AppendLogArray(StringBuilder sb, string name, List<LogEntry> entries, bool trailingComma)
        {
            sb.Append("  \"").Append(name).Append("\": [");

            for (int i = 0; i < entries.Count; i++)
            {
                LogEntry entry = entries[i];
                sb.Append(i == 0 ? "\n" : ",\n");
                sb.Append("    { \"step\": ").Append(Quote(entry.Step));
                sb.Append(", \"type\": ").Append(Quote(entry.Type));
                sb.Append(", \"message\": ").Append(Quote(entry.Message));
                sb.Append(", \"stack\": ").Append(Quote(entry.Stack)).Append(" }");
            }

            sb.Append(entries.Count == 0 ? "]" : "\n  ]");
            sb.Append(trailingComma ? ",\n" : "\n");
        }

        static string ResolveReportPath(string reportPath)
        {
            if (!string.IsNullOrEmpty(reportPath) && !string.IsNullOrEmpty(reportPath.Trim())) return reportPath.Trim();

            // Application.dataPath は <プロジェクトルート>/Assets を指す。
            DirectoryInfo parent = Directory.GetParent(Application.dataPath);
            string projectRoot = parent != null ? parent.FullName : Application.dataPath;
            return Path.Combine(projectRoot, DefaultReportDirectoryName, DefaultReportFileName);
        }

        static string Bool(bool value)
        {
            return value ? "true" : "false";
        }

        /// <summary>小数を JSON の数値として書く（ロケールで "," にならないよう InvariantCulture 固定）。</summary>
        static string Number(double value)
        {
            return value.ToString("F1", CultureInfo.InvariantCulture);
        }

        /// <summary>JSON の文字列としてエスケープして引用符で囲む（スタックトレースに " と改行が入る）。</summary>
        static string Quote(string value)
        {
            var sb = new StringBuilder((value == null ? 0 : value.Length) + 2);
            sb.Append('"');

            if (!string.IsNullOrEmpty(value))
            {
                for (int i = 0; i < value.Length; i++)
                {
                    char c = value[i];
                    switch (c)
                    {
                        case '"': sb.Append("\\\""); break;
                        case '\\': sb.Append("\\\\"); break;
                        case '\b': sb.Append("\\b"); break;
                        case '\f': sb.Append("\\f"); break;
                        case '\n': sb.Append("\\n"); break;
                        case '\r': sb.Append("\\r"); break;
                        case '\t': sb.Append("\\t"); break;
                        default:
                            if (c < ' ') sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                            else sb.Append(c);
                            break;
                    }
                }
            }

            sb.Append('"');
            return sb.ToString();
        }

        // ------------------------------------------------------------------
        // 内部データ型
        // ------------------------------------------------------------------

        /// <summary>そのフレームに観測したゲーム側の状態。</summary>
        readonly struct Observation
        {
            /// <summary>タイトル画面が有効か（static なので UIcanvasCtrl が取れなくても読める）。</summary>
            public readonly bool Title;

            /// <summary>カジノ惑星に滞在中か。</summary>
            public readonly bool Casino;

            /// <summary>惑星間移動・タイトル復帰の演出が進行中か。</summary>
            public readonly bool Moving;

            /// <summary>UIcanvasCtrl を捕まえられたか。false のとき Casino と Moving は信用できない。</summary>
            public readonly bool HasCanvas;

            public Observation(bool title, bool casino, bool moving, bool hasCanvas)
            {
                Title = title;
                Casino = casino;
                Moving = moving;
                HasCanvas = hasCanvas;
            }
        }

        /// <summary>1 ステップの定義。HoldSeconds が正なら固定待機、そうでなければ IsDone で完了判定する。</summary>
        sealed class Step
        {
            public readonly string Name;

            /// <summary>ステップ入場時に 1 回だけ呼ぶアクション。false を返すと「まだ準備できていない」として再試行する。</summary>
            public readonly Func<bool> Enter;

            /// <summary>完了条件。遷移ステップでは「目的地フラグが期待値か」の判定に使う。</summary>
            public readonly Func<Observation, bool> IsDone;

            /// <summary>タイムアウト秒。0 以下ならタイムアウトしない。</summary>
            public readonly double TimeoutSeconds;

            /// <summary>固定待機の秒数。正のときは IsDone を使わずこの時間だけ待つ。</summary>
            public readonly double HoldSeconds;

            /// <summary>IsMovingToPlanet のラッチ（true→false）で完了判定する遷移ステップか。</summary>
            public readonly bool IsTransition;

            public Step(string name, double timeoutSeconds, Func<bool> enter, Func<Observation, bool> isDone)
                : this(name, timeoutSeconds, enter, isDone, 0.0, false)
            {
            }

            Step(string name, double timeoutSeconds, Func<bool> enter, Func<Observation, bool> isDone, double holdSeconds, bool isTransition)
            {
                Name = name;
                TimeoutSeconds = timeoutSeconds;
                Enter = enter;
                IsDone = isDone;
                HoldSeconds = holdSeconds;
                IsTransition = isTransition;
            }

            /// <summary>固定待機のステップを作る。</summary>
            public static Step Hold(string name, double holdSeconds)
            {
                return new Step(name, 0.0, null, null, holdSeconds, false);
            }

            /// <summary>遷移ステップを作る。destinationReached は「目的地フラグが期待値か」を返す。</summary>
            public static Step Transition(string name, double timeoutSeconds, Func<bool> enter, Func<Observation, bool> destinationReached)
            {
                return new Step(name, timeoutSeconds, enter, destinationReached, 0.0, true);
            }
        }

        /// <summary>レポートの steps 要素。</summary>
        sealed class StepResult
        {
            public readonly string Name;
            public readonly bool Ok;
            public readonly double Seconds;
            public readonly string Reason;

            // observed: このステップを記録した時点のゲーム側の状態。
            // 「本当に遷移したのか」をレポート自身が証拠として持つためのもの。
            public readonly bool Title;
            public readonly bool Casino;
            public readonly bool Moving;
            public readonly bool Latched;

            public StepResult(string name, bool ok, double seconds, string reason, Observation observation, bool latched)
            {
                Name = name;
                Ok = ok;
                Seconds = seconds;
                Reason = reason;
                Title = observation.Title;
                Casino = observation.Casino;
                Moving = observation.Moving;
                Latched = latched;
            }
        }

        /// <summary>レポートの errors 要素。</summary>
        sealed class LogEntry
        {
            public readonly string Step;
            public readonly string Type;
            public readonly string Message;
            public readonly string Stack;

            public LogEntry(string step, string type, string message, string stack)
            {
                Step = step;
                Type = type;
                Message = message;
                Stack = stack;
            }
        }
    }
}

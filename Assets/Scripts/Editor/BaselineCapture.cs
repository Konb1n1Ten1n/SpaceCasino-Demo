using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace SpaceCasino.EditorTools
{
    /// <summary>
    /// 自動走行（L2）のステップ完了イベントに乗って定点スクリーンショットを撮り、
    /// 基準画像との差分で「触っていない箇所の見た目が変わった」ことを機械検出する。
    /// 並列作業パイプラインの L3 ゲート本体。
    ///
    /// 検出できるのは「基準画像との差」だけである。新機能の見た目が意図どおりかは判定できない
    /// （基準画像が存在しないため原理的に不可能）。それは人間の目視の担当。
    ///
    /// ■ 撮影タイミングについて（重要・実装上の制約）
    /// AutoPlaythrough は StepCompleted を発火した直後のフレームで「次のステップのアクション」を呼ぶ。
    /// 本クラスは TAA を切ってから数フレーム待って撮るので、実際に写る絵は
    /// 「指定ステップの完了直後」＝「次のステップの冒頭」になる。
    /// したがって thresholds.json の step には「その次が静止しているステップ」を指定すると安定する。
    /// </summary>
    public static class BaselineCapture
    {
        // ------------------------------------------------------------------
        // 定数
        // ------------------------------------------------------------------

        /// <summary>撮影結果の既定の出力先（プロジェクトルート基準）。L2 と同じ .autoplaythrough 配下。</summary>
        const string DefaultOutputDirectoryName = ".autoplaythrough";
        const string DefaultShotsDirectoryName = "shots";

        /// <summary>基準画像としきい値定義の置き場（プロジェクトルート基準）。ここだけ Git 管理される。</summary>
        const string BaselineDirectoryRelative = "Docs/Baseline";
        const string ThresholdsFileName = "thresholds.json";

        const string ReportFileName = "baseline-report.json";
        const string CaptureStateFileName = "capture-state.json";
        const string CalibrationFileName = "baseline-calibration.json";

        /// <summary>縮小比較のキャリブレーション結果。既存の baseline-calibration.json とは別ファイルにする。</summary>
        const string DownscaleCalibrationFileName = "baseline-calibration-downscale.json";

        /// <summary>比較モードの綴り。thresholds.json の compareMode に書く値。</summary>
        const string CompareModePixel = "pixel";
        const string CompareModeDownscale = "downscale";

        /// <summary>CalibrateDownscale で測る縮小後の横幅の既定値。</summary>
        static readonly int[] DefaultCalibrationWidths = { 256, 128, 64, 32, 16, 8 };

        /// <summary>TAA を切ってから撮るまでに待つフレーム数。直後の 1 フレームは前フレームの影響が残る。</summary>
        const int SettleFrameCount = 5;

        /// <summary>ScreenCapture の書き込み完了を待つ上限秒数。</summary>
        const double FileWaitTimeoutSeconds = 10.0;

        /// <summary>キャリブレーションで提案するしきい値の下限（％）。</summary>
        const double MinimumSuggestedThresholdPercent = 2.0;

        /// <summary>キャリブレーションで提案するしきい値の倍率（ノイズフロア × この値）。</summary>
        const double SuggestedThresholdMultiplier = 3.0;

        /// <summary>
        /// AutoPlaythrough が発火するステップ名の一覧。
        /// thresholds.json の step の綴り間違いを Arm の時点で気づくためだけに使う。
        /// AutoPlaythrough 側は変更しない方針なので、ここは手書きの控えである。
        /// </summary>
        static readonly string[] KnownStepNames =
        {
            "EnterPlayMode",
            "WaitForTitle",
            "StartGame",
            "WaitForLanding",
            "SettleHome",
            "TravelToCasino",
            "SettleCasino",
            "ReturnHome",
            "ReturnToTitle",
            "ExitPlayMode",
        };

        // ------------------------------------------------------------------
        // 状態（Disable Domain Reload により Play を跨いで残るので Arm で必ず初期化する）
        // ------------------------------------------------------------------

        static bool s_Armed;
        static string s_OutputDir = string.Empty;
        static BaselineConfig s_Config;

        /// <summary>撮影待ちのショット。ステップ完了イベントで積まれる。</summary>
        static readonly List<ShotDefinition> s_PendingShots = new List<ShotDefinition>();

        /// <summary>撮影のために TAA を切ったカメラと、その元の値。復元に使う。</summary>
        static readonly List<CameraAntialiasingState> s_ModifiedCameras = new List<CameraAntialiasingState>();

        /// <summary>この走行で撮影を試みたショットの記録。capture-state.json に書き出して Compare が読む。</summary>
        static readonly List<CaptureRecord> s_Captures = new List<CaptureRecord>();

        /// <summary>
        /// AutoPlaythrough へ要求した保留のうち、まだ解除していないもの（1 ショットにつき 1 つ）。
        /// 撮影が終わるまで次のステップを走らせないための鍵なので、取りこぼすと走行が 30 秒止まる。
        /// </summary>
        static readonly List<string> s_HeldReasons = new List<string>();

        static CaptureStage s_Stage = CaptureStage.Idle;
        static ShotDefinition s_CurrentShot;
        static string s_CurrentPath = string.Empty;
        static int s_SettleFrames;
        static double s_FileWaitStartedAt;
        static long s_LastFileSize = -1L;
        static bool s_HasLastFileSize;
        static bool s_PumpSubscribed;

        /// <summary>撮影時に観測した実解像度。未観測なら 0。</summary>
        static int s_ObservedWidth;
        static int s_ObservedHeight;

        /// <summary>一度でも解像度不一致を観測したか。</summary>
        static bool s_ResolutionMismatch;

        static string s_ArmedAtIso = string.Empty;

        // ------------------------------------------------------------------
        // エントリポイント: Arm / Disarm
        // ------------------------------------------------------------------

        /// <summary>
        /// 撮影を有効化する。/verify-auto が AutoPlaythrough.Run() の直前に呼ぶ。
        /// </summary>
        /// <param name="outputDir">
        /// 撮影先ディレクトリ。空なら &lt;プロジェクトルート&gt;/.autoplaythrough/shots を使う。
        /// </param>
        public static void Arm(string outputDir)
        {
            // Disable Domain Reload なので前回の走行の状態が残っている。
            // 二重購読・TAA の切りっぱなしを防ぐため、まず完全に無害化してから組み直す。
            ResetAll();

            s_OutputDir = ResolveOutputDirectory(outputDir);
            s_ArmedAtIso = DateTimeOffset.Now.ToString("o", CultureInfo.InvariantCulture);

            try
            {
                if (!Directory.Exists(s_OutputDir)) Directory.CreateDirectory(s_OutputDir);
            }
            catch (Exception e)
            {
                Debug.LogError($"[基準画像] 出力先を作成できなかった: {s_OutputDir} / {e.Message}");
                WriteCaptureState();
                return;
            }

            string configPath = ResolveThresholdsPath(null);
            s_Config = LoadConfig(configPath, out string configError);
            if (s_Config == null)
            {
                Debug.LogError($"[基準画像] しきい値定義を読めなかったので撮影しない: {configPath} / {configError}");
                WriteCaptureState();
                return;
            }

            WarnUnknownSteps(s_Config);

            AutoPlaythrough.StepCompleted -= OnStepCompleted;
            AutoPlaythrough.StepCompleted += OnStepCompleted;
            s_Armed = true;

            WriteCaptureState();

            int enabledCount = 0;
            for (int i = 0; i < s_Config.Shots.Count; i++)
            {
                if (s_Config.Shots[i].Enabled) enabledCount++;
            }

            Debug.Log($"[基準画像] 撮影を有効化した（対象 {enabledCount}/{s_Config.Shots.Count} ショット、期待解像度 {s_Config.ExpectedWidth}x{s_Config.ExpectedHeight}）。出力先: {s_OutputDir}");
        }

        /// <summary>
        /// 撮影を無効化し、カメラ設定を必ず元へ戻す。走行が失敗しても例外が出ても、これを呼べば復元される。
        /// </summary>
        public static void Disarm()
        {
            if (!s_Armed && s_ModifiedCameras.Count == 0 && s_Stage == CaptureStage.Idle && !s_PumpSubscribed)
            {
                // 何も掴んでいないので黙って戻る（多重 Disarm を安全にする）。
                return;
            }

            try
            {
                // どの段階で例外が出てもカメラだけは必ず戻すため、復元は finally に置く。
                try
                {
                    AutoPlaythrough.StepCompleted -= OnStepCompleted;
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"[基準画像] StepCompleted の購読解除で例外が出たが続行する: {e.Message}");
                }

                UnsubscribePump();
                AbortPendingCaptures("disarmed");
            }
            finally
            {
                int restored = RestoreCameras();
                s_Armed = false;
                s_Stage = CaptureStage.Idle;
                s_CurrentShot = null;
                s_CurrentPath = string.Empty;

                WriteCaptureState();
                Debug.Log($"[基準画像] 撮影を無効化した（カメラ設定を {restored} 台復元）。");
            }
        }

        /// <summary>Arm の前後で状態を完全に初期化する。TAA が切られたままなら先に戻す。</summary>
        static void ResetAll()
        {
            try
            {
                AutoPlaythrough.StepCompleted -= OnStepCompleted;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[基準画像] 初期化中の購読解除で例外が出たが続行する: {e.Message}");
            }

            UnsubscribePump();

            // 前回の走行が Disarm されずに終わっていた場合の保険。
            RestoreCameras();
            ReleaseAllHolds();

            s_Armed = false;
            s_Config = null;
            s_PendingShots.Clear();
            s_Captures.Clear();
            s_Stage = CaptureStage.Idle;
            s_CurrentShot = null;
            s_CurrentPath = string.Empty;
            s_SettleFrames = 0;
            s_FileWaitStartedAt = 0.0;
            s_LastFileSize = -1L;
            s_HasLastFileSize = false;
            s_ObservedWidth = 0;
            s_ObservedHeight = 0;
            s_ResolutionMismatch = false;
        }

        // ------------------------------------------------------------------
        // ステップ完了イベント
        // ------------------------------------------------------------------

        /// <summary>
        /// AutoPlaythrough のステップ完了で呼ばれる。ここでは撮影を予約し、走行の保留だけを立てる。
        /// 実際の撮影は EditorApplication.update のポンプが行う（この場でフレームを進められないため）。
        ///
        /// 保留は必ずこのハンドラの中で同期的に立てること。
        /// AutoPlaythrough は StepCompleted を発火した直後の update で次ステップのアクションを実行するので、
        /// ここで止めておかないと撮影が次のステップに食い込む（title-return に至っては Play Mode を抜けたあとになる）。
        /// </summary>
        static void OnStepCompleted(string stepName)
        {
            try
            {
                if (!s_Armed || s_Config == null) return;

                for (int i = 0; i < s_Config.Shots.Count; i++)
                {
                    ShotDefinition shot = s_Config.Shots[i];
                    if (!string.Equals(shot.Step, stepName, StringComparison.Ordinal)) continue;

                    if (!shot.Enabled)
                    {
                        // 撮影しないステップでは保留を要求しない（走行を 1 フレームも遅らせない）。
                        Debug.Log($"[基準画像] {shot.Name} は enabled:false なので撮影しない。");
                        continue;
                    }

                    s_PendingShots.Add(shot);
                    BeginCaptureHold(shot);
                    Debug.Log($"[基準画像] {shot.Name} の撮影を予約した（ステップ {stepName} 完了）。");
                }

                if (s_PendingShots.Count > 0) SubscribePump();
            }
            catch (Exception e)
            {
                // ここで投げても AutoPlaythrough は走行を止めない設計だが、握り潰さずログには残す。
                Debug.LogWarning($"[基準画像] 撮影の予約で例外が出たが走行は継続する: {e.Message}");

                // 予約だけ済んで購読に失敗すると、保留を解除する者が誰もいなくなる。必ずポンプを回す。
                if (s_PendingShots.Count > 0) SubscribePump();
            }
        }

        // ------------------------------------------------------------------
        // 走行の保留（撮影が終わるまで次のステップを走らせない）
        // ------------------------------------------------------------------

        static string BuildHoldReason(ShotDefinition shot)
        {
            return "撮影: " + (shot == null ? "(不明)" : shot.Name);
        }

        /// <summary>撮影のあいだ走行を止める。1 ショットにつき必ず 1 回だけ呼ぶ。</summary>
        static void BeginCaptureHold(ShotDefinition shot)
        {
            string reason = BuildHoldReason(shot);

            try
            {
                AutoPlaythrough.BeginHold(reason);
                s_HeldReasons.Add(reason);
            }
            catch (Exception e)
            {
                // 保留を立てられなくても撮影自体は続行する（絵が次ステップに食い込むだけで済む）。
                Debug.LogWarning($"[基準画像] 走行の保留を要求できなかったが撮影は続行する: {e.Message}");
            }
        }

        /// <summary>撮影の保留を解除する。二重解除にならないよう、記録がある場合だけ実際に呼ぶ。</summary>
        static void EndCaptureHold(ShotDefinition shot)
        {
            if (s_HeldReasons.Count == 0) return;

            string reason = BuildHoldReason(shot);
            int at = s_HeldReasons.LastIndexOf(reason);
            if (at < 0)
            {
                at = s_HeldReasons.Count - 1;
                reason = s_HeldReasons[at];
            }

            s_HeldReasons.RemoveAt(at);

            try
            {
                AutoPlaythrough.EndHold(reason);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[基準画像] 走行の保留を解除できなかった: {e.Message}");
            }
        }

        /// <summary>残っている保留をすべて解除する（Disarm と再 Arm の保険）。</summary>
        static void ReleaseAllHolds()
        {
            while (s_HeldReasons.Count > 0) EndCaptureHold(null);
        }

        // ------------------------------------------------------------------
        // 撮影ポンプ（EditorApplication.update 駆動）
        // ------------------------------------------------------------------

        static void SubscribePump()
        {
            // s_PumpSubscribed を見て早期 return してはいけない。
            // フラグと実際の購読状態がずれた場合に二度と購読できなくなるため、常に外してから足す（冪等）。
            EditorApplication.update -= OnPumpUpdate;
            EditorApplication.update += OnPumpUpdate;
            s_PumpSubscribed = true;
        }

        static void UnsubscribePump()
        {
            EditorApplication.update -= OnPumpUpdate;
            s_PumpSubscribed = false;
        }

        static void OnPumpUpdate()
        {
            try
            {
                if (!s_Armed)
                {
                    UnsubscribePump();
                    return;
                }

                switch (s_Stage)
                {
                    case CaptureStage.Idle:
                        PumpIdle();
                        break;
                    case CaptureStage.Settling:
                        PumpSettling();
                        break;
                    case CaptureStage.WaitingForFile:
                        PumpWaitingForFile();
                        break;
                }
            }
            catch (Exception e)
            {
                // ポンプで例外が出たら TAA を切ったまま放置しないこと。必ず復元してから撮影を諦める。
                Debug.LogError($"[基準画像] 撮影中に例外が出た: {e.Message}");
                FinishCurrentShot("capture-failed", "exception:" + (e.Message ?? string.Empty));
            }
        }

        static void PumpIdle()
        {
            if (s_PendingShots.Count == 0)
            {
                UnsubscribePump();
                return;
            }

            ShotDefinition shot = s_PendingShots[0];
            s_PendingShots.RemoveAt(0);

            s_CurrentShot = shot;
            s_CurrentPath = Path.Combine(s_OutputDir, shot.Name + ".png");

            // 解像度を検証する。基準画像と解像度が違えば比較は無意味なので、黙って続行してはいけない。
            int width = Screen.width;
            int height = Screen.height;
            s_ObservedWidth = width;
            s_ObservedHeight = height;

            if (width != s_Config.ExpectedWidth || height != s_Config.ExpectedHeight)
            {
                s_ResolutionMismatch = true;
                Debug.LogError($"[基準画像] 解像度が一致しないので撮影しない: 実際 {width}x{height} / 期待 {s_Config.ExpectedWidth}x{s_Config.ExpectedHeight}（Game ビューの解像度を固定すること）");
                RecordCapture(shot, "resolution-mismatch", $"{width}x{height} != {s_Config.ExpectedWidth}x{s_Config.ExpectedHeight}", string.Empty);
                s_CurrentShot = null;
                s_CurrentPath = string.Empty;
                WriteCaptureState();

                // 撮らないと決めた以上、走行を止めておく理由は無い。
                EndCaptureHold(shot);
                return;
            }

            // TAA は前フレームを混ぜるので同じ絵にならない。撮影の間だけ落とす。
            int disabled = DisableTemporalAntialiasing();
            Debug.Log($"[基準画像] {shot.Name} の撮影を開始する（TAA を {disabled} 台で一時的に無効化）。");

            s_SettleFrames = 0;
            s_Stage = CaptureStage.Settling;
        }

        static void PumpSettling()
        {
            s_SettleFrames++;
            if (s_SettleFrames < SettleFrameCount) return;

            // 前回の走行の画像が残っていると「サイズが 2 回連続で同じ」が即成立してしまう。必ず消す。
            try
            {
                if (File.Exists(s_CurrentPath)) File.Delete(s_CurrentPath);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[基準画像] 既存ファイルを削除できなかった: {s_CurrentPath} / {e.Message}");
            }

            // RenderTexture + ReadPixels や手動 cam.Render() では VFX が 1 ピクセルも写らない（実測済み）。
            // 必ずファイル出力版の ScreenCapture.CaptureScreenshot を使うこと。
            ScreenCapture.CaptureScreenshot(s_CurrentPath);

            s_FileWaitStartedAt = EditorApplication.timeSinceStartup;
            s_LastFileSize = -1L;
            s_HasLastFileSize = false;
            s_Stage = CaptureStage.WaitingForFile;
        }

        static void PumpWaitingForFile()
        {
            // CaptureScreenshot の書き込みは非同期。呼んだ直後に読んではいけない。
            // ファイルが存在し、かつサイズが 2 回連続で同じになるまで待つ。
            long size = -1L;
            bool exists = false;
            try
            {
                if (File.Exists(s_CurrentPath))
                {
                    exists = true;
                    size = new FileInfo(s_CurrentPath).Length;
                }
            }
            catch (Exception e)
            {
                // 書き込み中はサイズ取得に失敗することがある。次のフレームで取り直す。
                Debug.LogWarning($"[基準画像] ファイルサイズを取得できなかった（次フレームで再試行）: {e.Message}");
                exists = false;
            }

            if (exists && size > 0L)
            {
                if (s_HasLastFileSize && size == s_LastFileSize)
                {
                    Debug.Log($"[基準画像] {s_CurrentShot.Name} を撮影した（{size} バイト）: {s_CurrentPath}");
                    FinishCurrentShot("captured", string.Empty);
                    return;
                }

                s_LastFileSize = size;
                s_HasLastFileSize = true;
            }

            if (EditorApplication.timeSinceStartup - s_FileWaitStartedAt >= FileWaitTimeoutSeconds)
            {
                Debug.LogWarning($"[基準画像] {s_CurrentShot.Name} の書き込みが {FileWaitTimeoutSeconds} 秒以内に完了しなかった: {s_CurrentPath}");
                FinishCurrentShot("capture-failed", "write-timeout");
            }
        }

        /// <summary>撮影中のショットを終了し、カメラ設定を復元して Idle に戻す。</summary>
        static void FinishCurrentShot(string status, string reason)
        {
            ShotDefinition shot = s_CurrentShot;
            string path = s_CurrentPath;

            s_CurrentShot = null;
            s_CurrentPath = string.Empty;
            s_Stage = CaptureStage.Idle;
            s_SettleFrames = 0;
            s_LastFileSize = -1L;
            s_HasLastFileSize = false;

            try
            {
                if (shot != null) RecordCapture(shot, status, reason, status == "captured" ? path : string.Empty);
            }
            finally
            {
                try
                {
                    // 撮影が成功しても失敗しても、カメラ設定は必ず記録どおりに戻す。
                    RestoreCameras();
                    WriteCaptureState();
                }
                finally
                {
                    // 保留の解除は必ず最後（TAA を戻し終えてから走行を再開させる）。
                    // 例外が出てもここへ到達しないと、走行が安全タイムアウトの 30 秒まで止まってしまう。
                    if (shot != null) EndCaptureHold(shot);
                }
            }
        }

        /// <summary>撮影待ち・撮影中のショットをまとめて中断として記録する。</summary>
        static void AbortPendingCaptures(string reason)
        {
            if (s_CurrentShot != null)
            {
                ShotDefinition current = s_CurrentShot;
                s_CurrentShot = null;
                s_CurrentPath = string.Empty;

                RecordCapture(current, "capture-failed", reason, string.Empty);
                EndCaptureHold(current);
            }

            for (int i = 0; i < s_PendingShots.Count; i++)
            {
                RecordCapture(s_PendingShots[i], "capture-failed", reason, string.Empty);
                EndCaptureHold(s_PendingShots[i]);
            }

            s_PendingShots.Clear();
        }

        static void RecordCapture(ShotDefinition shot, string status, string reason, string file)
        {
            // 同じショットを撮り直した場合は最後の結果で上書きする。
            for (int i = 0; i < s_Captures.Count; i++)
            {
                if (!string.Equals(s_Captures[i].Name, shot.Name, StringComparison.Ordinal)) continue;

                s_Captures[i].Status = status;
                s_Captures[i].Reason = reason ?? string.Empty;
                s_Captures[i].File = file ?? string.Empty;
                return;
            }

            s_Captures.Add(new CaptureRecord
            {
                Name = shot.Name,
                Step = shot.Step,
                Status = status,
                Reason = reason ?? string.Empty,
                File = file ?? string.Empty,
            });
        }

        // ------------------------------------------------------------------
        // カメラ設定（TAA）の一時変更と復元
        // ------------------------------------------------------------------

        /// <summary>
        /// TemporalAntiAliasing のカメラをすべて None に落とす。変更したカメラと元の値は必ず記録する。
        /// FXAA は時間的でないので触らない。
        /// </summary>
        static int DisableTemporalAntialiasing()
        {
            int changed = 0;

            Camera[] cameras = UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (int i = 0; i < cameras.Length; i++)
            {
                Camera camera = cameras[i];
                if (camera == null) continue;
                if (!camera.TryGetComponent(out UniversalAdditionalCameraData data)) continue;
                if (data == null) continue;

                AntialiasingMode original;
                try
                {
                    original = data.antialiasing;
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"[基準画像] カメラ {camera.name} のアンチエイリアス設定を読めなかった: {e.Message}");
                    continue;
                }

                if (original != AntialiasingMode.TemporalAntiAliasing) continue;

                try
                {
                    data.antialiasing = AntialiasingMode.None;
                }
                catch (Exception e)
                {
                    // 設定に失敗したものは記録しない（戻すべき変更が無いため）。
                    Debug.LogWarning($"[基準画像] カメラ {camera.name} の TAA を無効化できなかった: {e.Message}");
                    continue;
                }

                s_ModifiedCameras.Add(new CameraAntialiasingState(data, original));
                changed++;
            }

            return changed;
        }

        /// <summary>
        /// 記録したカメラ設定を復元する。破棄されたカメラ（シーン遷移）はその分だけスキップし、
        /// 1 台で例外が出ても残りは必ず復元する。
        /// </summary>
        static int RestoreCameras()
        {
            int restored = 0;
            int skipped = 0;

            try
            {
                for (int i = 0; i < s_ModifiedCameras.Count; i++)
                {
                    CameraAntialiasingState entry = s_ModifiedCameras[i];

                    // シーン遷移で破棄されたカメラは戻しようがないのでスキップする。
                    if (entry.Data == null)
                    {
                        skipped++;
                        continue;
                    }

                    try
                    {
                        entry.Data.antialiasing = entry.Original;
                        restored++;
                    }
                    catch (Exception e)
                    {
                        skipped++;
                        Debug.LogWarning($"[基準画像] カメラ設定の復元に失敗したが残りを続行する: {e.Message}");
                    }
                }
            }
            finally
            {
                s_ModifiedCameras.Clear();
            }

            if (skipped > 0) Debug.LogWarning($"[基準画像] カメラ設定の復元で {skipped} 台をスキップした（破棄済みか失敗）。");
            return restored;
        }

        // ------------------------------------------------------------------
        // エントリポイント: Compare
        // ------------------------------------------------------------------

        /// <summary>
        /// 撮影済み画像と基準画像を比較し、レポート JSON を書き出してそのパスを返す。
        /// </summary>
        /// <param name="capturedDir">撮影結果のディレクトリ。空なら既定の出力先。</param>
        /// <param name="baselineDir">基準画像のディレクトリ。空なら Docs/Baseline。</param>
        public static string Compare(string capturedDir, string baselineDir)
        {
            string captured = ResolveOutputDirectory(capturedDir);
            string baseline = ResolveBaselineDirectory(baselineDir);
            string reportPath = Path.Combine(captured, ReportFileName);

            string configPath = ResolveThresholdsPath(baseline);
            BaselineConfig config = LoadConfig(configPath, out string configError);
            if (config == null)
            {
                Debug.LogError($"[基準画像] しきい値定義を読めなかったので比較できない: {configPath} / {configError}");
                WriteReport(reportPath, false, 0, 0, "0x0", false, new List<ShotComparison>(), captured, baseline, "config-error:" + configError);
                return reportPath;
            }

            Dictionary<string, CaptureRecord> captureStates = LoadCaptureState(captured);

            var results = new List<ShotComparison>(config.Shots.Count);
            int observedWidth = 0;
            int observedHeight = 0;
            bool resolutionMatch = true;

            // 撮影側が記録した解像度があればそれを優先する（撮影されなかった場合の証拠になる）。
            if (captureStates.TryGetValue("__resolution__", out CaptureRecord resolutionRecord))
            {
                observedWidth = (int)ParseLongOrDefault(resolutionRecord.Name, 0);
                observedHeight = (int)ParseLongOrDefault(resolutionRecord.Step, 0);
                resolutionMatch = resolutionRecord.Status != "mismatch";
            }

            for (int i = 0; i < config.Shots.Count; i++)
            {
                ShotDefinition shot = config.Shots[i];
                double threshold = shot.ThresholdPercent.HasValue ? shot.ThresholdPercent.Value : config.DefaultThresholdPercent;

                string capturedPath = Path.Combine(captured, shot.Name + ".png");
                string baselinePath = Path.Combine(baseline, shot.Name + ".png");

                if (!shot.Enabled)
                {
                    results.Add(ShotComparison.Simple(shot, "disabled", threshold, string.Empty, string.Empty, "enabled:false"));
                    Debug.Log($"[基準画像] {shot.Name} は対象外（enabled:false）。");
                    continue;
                }

                // 撮影側が失敗を記録しているならそれをそのまま伝える。
                if (captureStates.TryGetValue(shot.Name, out CaptureRecord record) && record.Status != "captured")
                {
                    string status = record.Status == "resolution-mismatch" ? "resolution-mismatch" : "capture-failed";
                    if (status == "resolution-mismatch") resolutionMatch = false;

                    results.Add(ShotComparison.Simple(shot, status, threshold, string.Empty, baselinePath, record.Reason));
                    Debug.LogWarning($"[基準画像] {shot.Name} は撮影できていない（{status}: {record.Reason}）。");
                    continue;
                }

                if (!File.Exists(capturedPath))
                {
                    results.Add(ShotComparison.Simple(shot, "not-captured", threshold, string.Empty, baselinePath, "captured-file-missing"));
                    Debug.LogWarning($"[基準画像] {shot.Name} の撮影画像が無い: {capturedPath}");
                    continue;
                }

                Texture2D capturedTexture = null;
                Texture2D baselineTexture = null;
                Texture2D diffTexture = null;

                try
                {
                    capturedTexture = LoadTexture(capturedPath, out string capturedError);
                    if (capturedTexture == null)
                    {
                        results.Add(ShotComparison.Simple(shot, "capture-failed", threshold, capturedPath, baselinePath, "unreadable:" + capturedError));
                        Debug.LogError($"[基準画像] {shot.Name} の撮影画像を読めなかった: {capturedPath} / {capturedError}");
                        continue;
                    }

                    if (observedWidth == 0 && observedHeight == 0)
                    {
                        observedWidth = capturedTexture.width;
                        observedHeight = capturedTexture.height;
                    }

                    // 撮影画像そのものの解像度も検証する（撮影側の記録が無い場合の最後の砦）。
                    if (capturedTexture.width != config.ExpectedWidth || capturedTexture.height != config.ExpectedHeight)
                    {
                        resolutionMatch = false;
                        results.Add(ShotComparison.Simple(shot, "resolution-mismatch", threshold, capturedPath, baselinePath,
                            $"{capturedTexture.width}x{capturedTexture.height} != {config.ExpectedWidth}x{config.ExpectedHeight}"));
                        Debug.LogError($"[基準画像] {shot.Name} の解像度が期待値と違う: {capturedTexture.width}x{capturedTexture.height} / 期待 {config.ExpectedWidth}x{config.ExpectedHeight}");
                        continue;
                    }

                    if (!File.Exists(baselinePath))
                    {
                        // 基準画像が無いショットは新規扱い。失敗にはしない。
                        results.Add(ShotComparison.Simple(shot, "no-baseline", threshold, capturedPath, string.Empty, "baseline-missing"));
                        Debug.Log($"[基準画像] {shot.Name} は基準画像が無いので比較しない（新規ショット扱い）。");
                        continue;
                    }

                    baselineTexture = LoadTexture(baselinePath, out string baselineError);
                    if (baselineTexture == null)
                    {
                        results.Add(ShotComparison.Simple(shot, "no-baseline", threshold, capturedPath, baselinePath, "baseline-unreadable:" + baselineError));
                        Debug.LogError($"[基準画像] {shot.Name} の基準画像を読めなかった: {baselinePath} / {baselineError}");
                        continue;
                    }

                    if (capturedTexture.width != baselineTexture.width || capturedTexture.height != baselineTexture.height)
                    {
                        results.Add(ShotComparison.Simple(shot, "size-mismatch", threshold, capturedPath, baselinePath,
                            $"{capturedTexture.width}x{capturedTexture.height} != {baselineTexture.width}x{baselineTexture.height}"));
                        Debug.LogError($"[基準画像] {shot.Name} は基準画像とサイズが違う: {capturedTexture.width}x{capturedTexture.height} / 基準 {baselineTexture.width}x{baselineTexture.height}");
                        continue;
                    }

                    Color32[] capturedPixels = capturedTexture.GetPixels32();
                    Color32[] baselinePixels = baselineTexture.GetPixels32();

                    int sourceWidth = capturedTexture.width;
                    int sourceHeight = capturedTexture.height;

                    // 0 なら縮小しない。pixel モードのショットはここが必ず 0 になり、以降は従来と同じ経路を通る。
                    int downscaleWidth = ResolveDownscaleWidth(shot, sourceWidth);
                    int downscaleHeight = 0;

                    Color32[] comparedCaptured = capturedPixels;
                    Color32[] comparedBaseline = baselinePixels;

                    if (downscaleWidth > 0)
                    {
                        downscaleHeight = ComputeDownscaleHeight(sourceWidth, sourceHeight, downscaleWidth);
                        comparedCaptured = DownscalePixels(capturedPixels, sourceWidth, sourceHeight, downscaleWidth, downscaleHeight);
                        comparedBaseline = DownscalePixels(baselinePixels, sourceWidth, sourceHeight, downscaleWidth, downscaleHeight);

                        if (comparedCaptured == null || comparedBaseline == null)
                        {
                            results.Add(ShotComparison.Simple(shot, "capture-failed", threshold, capturedPath, baselinePath, "downscale-failed"));
                            Debug.LogError($"[基準画像] {shot.Name} の縮小に失敗した（{sourceWidth}x{sourceHeight} → {downscaleWidth}x{downscaleHeight}）。");
                            continue;
                        }
                    }

                    bool[] diffMask = new bool[comparedCaptured.Length];
                    int diffCount = CountDifferentPixels(comparedCaptured, comparedBaseline, config.PixelDeltaTolerance, diffMask);
                    double diffPercent = comparedCaptured.Length == 0 ? 0.0 : diffCount * 100.0 / comparedCaptured.Length;

                    bool changed = diffPercent > threshold;
                    string diffImagePath = string.Empty;

                    if (changed)
                    {
                        diffImagePath = Path.Combine(captured, shot.Name + ".diff.png");

                        // 縮小したときは、縮小後の小さな画像をそのまま出しても人が見て分からない。
                        // 元の解像度まで最近傍で拡大し、どのブロックが変わったかが見える形で出す。
                        diffTexture = downscaleWidth > 0
                            ? BuildUpscaledDiffTexture(comparedCaptured, diffMask, downscaleWidth, downscaleHeight, sourceWidth, sourceHeight)
                            : BuildDiffTexture(capturedTexture, capturedPixels, diffMask);

                        if (!WritePng(diffTexture, diffImagePath)) diffImagePath = string.Empty;
                    }

                    results.Add(new ShotComparison
                    {
                        Name = shot.Name,
                        Status = changed ? "changed" : "ok",
                        DiffPercent = diffPercent,
                        Threshold = threshold,
                        Captured = capturedPath,
                        Baseline = baselinePath,
                        DiffImage = diffImagePath,
                        Reason = string.Empty,
                        CompareMode = downscaleWidth > 0 ? CompareModeDownscale : CompareModePixel,
                        DownscaleWidth = downscaleWidth,
                    });

                    string verdict = changed ? "変化を検出" : "OK";
                    string modeLabel = downscaleWidth > 0
                        ? $"縮小 {downscaleWidth}x{downscaleHeight}"
                        : "per-pixel";
                    Debug.Log($"[基準画像] {shot.Name} 差分 {diffPercent.ToString("F2", CultureInfo.InvariantCulture)}% (しきい値 {threshold.ToString("F2", CultureInfo.InvariantCulture)}%、{modeLabel}) {verdict}");
                }
                finally
                {
                    // Editor では Texture2D を放置するとリークする。必ず解放する。
                    DestroyTexture(ref capturedTexture);
                    DestroyTexture(ref baselineTexture);
                    DestroyTexture(ref diffTexture);
                }
            }

            bool ok = true;
            for (int i = 0; i < results.Count; i++)
            {
                if (!IsFailingStatus(results[i].Status)) continue;
                ok = false;
                break;
            }

            string expected = $"{config.ExpectedWidth}x{config.ExpectedHeight}";
            WriteReport(reportPath, ok, observedWidth, observedHeight, expected, resolutionMatch, results, captured, baseline, string.Empty);

            Debug.Log($"[基準画像] 比較を終了した（結果: {(ok ? "成功" : "失敗")}、{results.Count} ショット）。レポート: {reportPath}");
            return reportPath;
        }

        /// <summary>
        /// ok を偽にするステータスか。no-baseline / disabled / not-captured / capture-failed は
        /// 「比較できなかった」であって「変わった」ではないので失敗にしない（ログには必ず残す）。
        /// </summary>
        static bool IsFailingStatus(string status)
        {
            return status == "changed" || status == "size-mismatch" || status == "resolution-mismatch";
        }

        // ------------------------------------------------------------------
        // エントリポイント: Calibrate
        // ------------------------------------------------------------------

        /// <summary>
        /// 同じ内容の 2 回の走行結果を突き合わせ、ショットごとの差分率（＝ノイズフロア）を出力する。
        /// これは人がしきい値を決めるための材料であり、thresholds.json を自動で書き換えることはしない。
        /// </summary>
        public static string Calibrate(string dirA, string dirB)
        {
            string a = ResolveOutputDirectory(dirA);
            string b = string.IsNullOrEmpty(dirB) ? a : dirB.Trim();
            string outputPath = Path.Combine(a, CalibrationFileName);

            string configPath = ResolveThresholdsPath(null);
            BaselineConfig config = LoadConfig(configPath, out string configError);
            if (config == null)
            {
                Debug.LogError($"[基準画像] しきい値定義を読めなかったのでキャリブレーションできない: {configPath} / {configError}");
                return string.Empty;
            }

            var lines = new List<string>();
            var sb = new StringBuilder(2048);
            sb.Append("{\n");
            sb.Append("  \"generatedAt\": ").Append(Quote(DateTimeOffset.Now.ToString("o", CultureInfo.InvariantCulture))).Append(",\n");
            sb.Append("  \"dirA\": ").Append(Quote(a)).Append(",\n");
            sb.Append("  \"dirB\": ").Append(Quote(b)).Append(",\n");
            sb.Append("  \"pixelDeltaTolerance\": ").Append(config.PixelDeltaTolerance.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            sb.Append("  \"note\": ").Append(Quote("suggestedThresholdPercent は提案値である。thresholds.json は人が手で更新すること。")).Append(",\n");
            sb.Append("  \"shots\": [");

            int written = 0;
            for (int i = 0; i < config.Shots.Count; i++)
            {
                ShotDefinition shot = config.Shots[i];
                string pathA = Path.Combine(a, shot.Name + ".png");
                string pathB = Path.Combine(b, shot.Name + ".png");

                string status;
                double noise = 0.0;
                double suggested = MinimumSuggestedThresholdPercent;

                Texture2D textureA = null;
                Texture2D textureB = null;
                try
                {
                    if (!File.Exists(pathA) || !File.Exists(pathB))
                    {
                        status = "missing";
                    }
                    else
                    {
                        textureA = LoadTexture(pathA, out string errorA);
                        textureB = LoadTexture(pathB, out string errorB);

                        if (textureA == null || textureB == null)
                        {
                            status = "unreadable";
                            Debug.LogWarning($"[基準画像] キャリブレーション用の画像を読めなかった: {shot.Name} / {errorA} {errorB}");
                        }
                        else if (textureA.width != textureB.width || textureA.height != textureB.height)
                        {
                            status = "size-mismatch";
                        }
                        else
                        {
                            Color32[] pixelsA = textureA.GetPixels32();
                            Color32[] pixelsB = textureB.GetPixels32();
                            int diffCount = CountDifferentPixels(pixelsA, pixelsB, config.PixelDeltaTolerance, null);
                            noise = pixelsA.Length == 0 ? 0.0 : diffCount * 100.0 / pixelsA.Length;
                            suggested = Math.Max(noise * SuggestedThresholdMultiplier, MinimumSuggestedThresholdPercent);
                            status = "measured";
                        }
                    }
                }
                finally
                {
                    DestroyTexture(ref textureA);
                    DestroyTexture(ref textureB);
                }

                sb.Append(written == 0 ? "\n" : ",\n");
                sb.Append("    { \"name\": ").Append(Quote(shot.Name));
                sb.Append(", \"status\": ").Append(Quote(status));
                sb.Append(", \"enabled\": ").Append(shot.Enabled ? "true" : "false");
                sb.Append(", \"noiseFloorPercent\": ").Append(Number(noise));
                sb.Append(", \"suggestedThresholdPercent\": ").Append(Number(suggested)).Append(" }");
                written++;

                if (status == "measured")
                {
                    lines.Add($"[基準画像] {shot.Name} ノイズフロア {noise.ToString("F4", CultureInfo.InvariantCulture)}% → 推奨しきい値 {suggested.ToString("F2", CultureInfo.InvariantCulture)}%");
                }
                else
                {
                    lines.Add($"[基準画像] {shot.Name} は測定できなかった（{status}）");
                }
            }

            sb.Append(written == 0 ? "]\n" : "\n  ]\n");
            sb.Append("}\n");

            if (!WriteTextFile(outputPath, sb.ToString())) return string.Empty;

            for (int i = 0; i < lines.Count; i++) Debug.Log(lines[i]);
            Debug.Log($"[基準画像] キャリブレーション結果を書き出した（thresholds.json は変更していない）: {outputPath}");
            return outputPath;
        }

        // ------------------------------------------------------------------
        // エントリポイント: CalibrateDownscale
        // ------------------------------------------------------------------

        /// <summary>
        /// 同じ内容の 2 回の走行結果を、複数の縮小サイズで突き合わせてノイズフロアを一括測定する。
        ///
        /// 既存の Calibrate（per-pixel 専用）は変更していない。こちらは
        /// 「どこまで縮めればノイズが消えるのか」「そもそも消えるのか」を人が判断するための材料である。
        /// **thresholds.json を書き換える経路はここにも無い。**
        /// </summary>
        /// <param name="dirA">1 回目の走行の撮影ディレクトリ。空なら既定の出力先。</param>
        /// <param name="dirB">2 回目の走行の撮影ディレクトリ。空なら dirA と同じ。</param>
        /// <param name="widths">測る縮小後の横幅。null または空なら { 256, 128, 64, 32, 16, 8 }。</param>
        public static string CalibrateDownscale(string dirA, string dirB, int[] widths)
        {
            string a = ResolveOutputDirectory(dirA);
            string b = string.IsNullOrEmpty(dirB) ? a : dirB.Trim();
            string outputPath = Path.Combine(a, DownscaleCalibrationFileName);

            string configPath = ResolveThresholdsPath(null);
            BaselineConfig config = LoadConfig(configPath, out string configError);
            if (config == null)
            {
                Debug.LogError($"[基準画像] しきい値定義を読めなかったので縮小キャリブレーションできない: {configPath} / {configError}");
                return string.Empty;
            }

            int[] requested = (widths == null || widths.Length == 0) ? DefaultCalibrationWidths : widths;

            var lines = new List<string>();
            var sb = new StringBuilder(4096);
            sb.Append("{\n");
            sb.Append("  \"generatedAt\": ").Append(Quote(DateTimeOffset.Now.ToString("o", CultureInfo.InvariantCulture))).Append(",\n");
            sb.Append("  \"dirA\": ").Append(Quote(a)).Append(",\n");
            sb.Append("  \"dirB\": ").Append(Quote(b)).Append(",\n");
            sb.Append("  \"pixelDeltaTolerance\": ").Append(config.PixelDeltaTolerance.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            sb.Append("  \"note\": ").Append(Quote("採用可否は人が判断する。しきい値を自動で書き換えないこと。")).Append(",\n");
            sb.Append("  \"shots\": [");

            int written = 0;
            for (int i = 0; i < config.Shots.Count; i++)
            {
                ShotDefinition shot = config.Shots[i];
                string pathA = Path.Combine(a, shot.Name + ".png");
                string pathB = Path.Combine(b, shot.Name + ".png");

                string status;
                var measurements = new List<DownscaleMeasurement>();

                Texture2D textureA = null;
                Texture2D textureB = null;
                try
                {
                    if (!File.Exists(pathA) || !File.Exists(pathB))
                    {
                        status = "missing";
                    }
                    else
                    {
                        textureA = LoadTexture(pathA, out string errorA);
                        textureB = LoadTexture(pathB, out string errorB);

                        if (textureA == null || textureB == null)
                        {
                            status = "unreadable";
                            Debug.LogWarning($"[基準画像] 縮小キャリブレーション用の画像を読めなかった: {shot.Name} / {errorA} {errorB}");
                        }
                        else if (textureA.width != textureB.width || textureA.height != textureB.height)
                        {
                            status = "size-mismatch";
                        }
                        else
                        {
                            Color32[] pixelsA = textureA.GetPixels32();
                            Color32[] pixelsB = textureB.GetPixels32();

                            status = MeasureDownscaleNoiseFloors(
                                pixelsA, pixelsB, textureA.width, textureA.height,
                                requested, config.PixelDeltaTolerance, measurements)
                                ? "measured"
                                : "downscale-failed";
                        }
                    }
                }
                finally
                {
                    DestroyTexture(ref textureA);
                    DestroyTexture(ref textureB);
                }

                sb.Append(written == 0 ? "\n" : ",\n");
                sb.Append("    { \"name\": ").Append(Quote(shot.Name));
                sb.Append(", \"status\": ").Append(Quote(status));
                sb.Append(", \"enabled\": ").Append(shot.Enabled ? "true" : "false");
                sb.Append(",\n      \"byWidth\": [");

                for (int m = 0; m < measurements.Count; m++)
                {
                    DownscaleMeasurement measurement = measurements[m];
                    sb.Append(m == 0 ? "\n" : ",\n");
                    sb.Append("        { \"width\": ").Append(measurement.Width.ToString(CultureInfo.InvariantCulture));
                    sb.Append(", \"height\": ").Append(measurement.Height.ToString(CultureInfo.InvariantCulture));
                    sb.Append(", \"noiseFloorPercent\": ").Append(Number(measurement.NoiseFloorPercent));
                    sb.Append(", \"suggestedThresholdPercent\": ").Append(Number(measurement.SuggestedThresholdPercent)).Append(" }");
                }

                sb.Append(measurements.Count == 0 ? "] }" : "\n      ] }");
                written++;

                if (status == "measured")
                {
                    for (int m = 0; m < measurements.Count; m++)
                    {
                        DownscaleMeasurement measurement = measurements[m];
                        lines.Add($"[基準画像] {shot.Name} {measurement.Width}x{measurement.Height} ノイズフロア {measurement.NoiseFloorPercent.ToString("F4", CultureInfo.InvariantCulture)}% → 推奨しきい値 {measurement.SuggestedThresholdPercent.ToString("F2", CultureInfo.InvariantCulture)}%");
                    }
                }
                else
                {
                    lines.Add($"[基準画像] {shot.Name} は測定できなかった（{status}）");
                }
            }

            sb.Append(written == 0 ? "]\n" : "\n  ]\n");
            sb.Append("}\n");

            if (!WriteTextFile(outputPath, sb.ToString())) return string.Empty;

            for (int i = 0; i < lines.Count; i++) Debug.Log(lines[i]);
            Debug.Log($"[基準画像] 縮小キャリブレーション結果を書き出した（thresholds.json は変更していない）: {outputPath}");
            return outputPath;
        }

        /// <summary>
        /// 1 ショット分のノイズフロアを、縮小なし（＝元の解像度）と指定された各縮小サイズで測る。
        /// 縮小なしの行は比較の基準になるので必ず先頭に入れる。
        /// </summary>
        static bool MeasureDownscaleNoiseFloors(Color32[] pixelsA, Color32[] pixelsB, int sourceWidth, int sourceHeight,
            int[] widths, int tolerance, List<DownscaleMeasurement> results)
        {
            // 縮小なし（元の解像度）。これが従来の per-pixel のノイズフロアそのもの。
            int fullDiff = CountDifferentPixels(pixelsA, pixelsB, tolerance, null);
            AddMeasurement(results, sourceWidth, sourceHeight, fullDiff, pixelsA.Length);

            for (int i = 0; i < widths.Length; i++)
            {
                int width = widths[i];

                // 元画像以上のサイズは縮小にならないので測らない（先頭の行と重複するだけ）。
                if (width <= 0 || width >= sourceWidth) continue;

                bool duplicate = false;
                for (int k = 0; k < results.Count; k++)
                {
                    if (results[k].Width != width) continue;
                    duplicate = true;
                    break;
                }
                if (duplicate) continue;

                int height = ComputeDownscaleHeight(sourceWidth, sourceHeight, width);
                Color32[] smallA = DownscalePixels(pixelsA, sourceWidth, sourceHeight, width, height);
                Color32[] smallB = DownscalePixels(pixelsB, sourceWidth, sourceHeight, width, height);

                if (smallA == null || smallB == null)
                {
                    Debug.LogWarning($"[基準画像] 縮小に失敗したので {width} は測れなかった（{sourceWidth}x{sourceHeight} → {width}x{height}）。");
                    return false;
                }

                int diff = CountDifferentPixels(smallA, smallB, tolerance, null);
                AddMeasurement(results, width, height, diff, smallA.Length);
            }

            return true;
        }

        static void AddMeasurement(List<DownscaleMeasurement> results, int width, int height, int diffCount, int totalCount)
        {
            double noise = totalCount == 0 ? 0.0 : diffCount * 100.0 / totalCount;

            results.Add(new DownscaleMeasurement
            {
                Width = width,
                Height = height,
                NoiseFloorPercent = noise,
                SuggestedThresholdPercent = Math.Max(noise * SuggestedThresholdMultiplier, MinimumSuggestedThresholdPercent),
            });
        }

        // ------------------------------------------------------------------
        // エントリポイント: PromoteToBaseline
        // ------------------------------------------------------------------

        /// <summary>直近の撮影結果を基準画像として Docs/Baseline へ昇格させる。</summary>
        [MenuItem("Tools/並列パイプライン/基準画像を更新")]
        public static void PromoteToBaseline()
        {
            string capturedDir = ResolveOutputDirectory(null);
            string baselineDir = ResolveBaselineDirectory(null);

            string configPath = ResolveThresholdsPath(baselineDir);
            BaselineConfig config = LoadConfig(configPath, out string configError);
            if (config == null)
            {
                Debug.LogError($"[基準画像] しきい値定義を読めなかったので昇格できない: {configPath} / {configError}");
                return;
            }

            var promotable = new List<string>();
            for (int i = 0; i < config.Shots.Count; i++)
            {
                string source = Path.Combine(capturedDir, config.Shots[i].Name + ".png");
                if (File.Exists(source)) promotable.Add(config.Shots[i].Name);
            }

            if (promotable.Count == 0)
            {
                Debug.LogWarning($"[基準画像] 昇格できる撮影結果が無い: {capturedDir}");
                return;
            }

            if (!Application.isBatchMode)
            {
                bool proceed = EditorUtility.DisplayDialog(
                    "基準画像を更新",
                    $"{capturedDir}\nの {promotable.Count} 枚を基準画像として\n{baselineDir}\nへ上書きする。よいか？",
                    "更新する",
                    "やめる");

                if (!proceed)
                {
                    Debug.Log("[基準画像] 基準画像の更新を中止した。");
                    return;
                }
            }

            try
            {
                if (!Directory.Exists(baselineDir)) Directory.CreateDirectory(baselineDir);
            }
            catch (Exception e)
            {
                Debug.LogError($"[基準画像] 基準画像の置き場を作成できなかった: {baselineDir} / {e.Message}");
                return;
            }

            int copied = 0;
            for (int i = 0; i < promotable.Count; i++)
            {
                string source = Path.Combine(capturedDir, promotable[i] + ".png");
                string destination = Path.Combine(baselineDir, promotable[i] + ".png");

                try
                {
                    File.Copy(source, destination, true);
                    copied++;
                    Debug.Log($"[基準画像] {promotable[i]} を基準画像に昇格した: {destination}");
                }
                catch (Exception e)
                {
                    Debug.LogError($"[基準画像] {promotable[i]} の昇格に失敗した: {e.Message}");
                }
            }

            Debug.Log($"[基準画像] 基準画像を {copied}/{promotable.Count} 枚更新した: {baselineDir}");
        }

        // ------------------------------------------------------------------
        // 画像処理
        // ------------------------------------------------------------------

        /// <summary>
        /// R/G/B の差の最大値が許容差を超えたピクセルを数える。diffMask に true を立てる（不要なら null）。
        /// </summary>
        static int CountDifferentPixels(Color32[] a, Color32[] b, int tolerance, bool[] diffMask)
        {
            int count = 0;
            int length = Math.Min(a.Length, b.Length);

            for (int i = 0; i < length; i++)
            {
                int dr = a[i].r - b[i].r;
                if (dr < 0) dr = -dr;
                int dg = a[i].g - b[i].g;
                if (dg < 0) dg = -dg;
                int db = a[i].b - b[i].b;
                if (db < 0) db = -db;

                int delta = dr;
                if (dg > delta) delta = dg;
                if (db > delta) delta = db;

                if (delta <= tolerance) continue;

                count++;
                if (diffMask != null && i < diffMask.Length) diffMask[i] = true;
            }

            return count;
        }

        /// <summary>
        /// そのショットで実際に使う縮小後の横幅を決める。0 は「縮小しない」＝従来の per-pixel 比較。
        ///
        /// compareMode が pixel、downscaleWidth が 0 以下、あるいは元画像の幅以上のときは縮小しない。
        /// 元画像以上を要求されたときに拡大しないのは、比較の情報量が増えないうえに
        /// ブロックの割り当てが破綻するため。
        /// </summary>
        static int ResolveDownscaleWidth(ShotDefinition shot, int sourceWidth)
        {
            if (shot == null) return 0;
            if (!string.Equals(shot.CompareMode, CompareModeDownscale, StringComparison.Ordinal)) return 0;
            if (shot.DownscaleWidth <= 0) return 0;
            if (sourceWidth > 0 && shot.DownscaleWidth >= sourceWidth) return 0;

            return shot.DownscaleWidth;
        }

        /// <summary>
        /// 縮小後の高さを元のアスペクト比から求める（1920x1080 を横 32 にするなら 18）。
        /// 浮動小数を一切使わない整数演算（四捨五入）なので、環境によらず必ず同じ値になる。
        /// </summary>
        static int ComputeDownscaleHeight(int sourceWidth, int sourceHeight, int targetWidth)
        {
            if (sourceWidth <= 0 || sourceHeight <= 0 || targetWidth <= 0) return 0;

            long height = ((long)targetWidth * sourceHeight + sourceWidth / 2) / sourceWidth;
            if (height < 1) height = 1;
            if (height > sourceHeight) height = sourceHeight;

            return (int)height;
        }

        /// <summary>
        /// ボックスフィルタ（単純平均）で縮小する。失敗したら null を返す。
        ///
        /// Texture2D の Resize や GetPixelBilinear は使わない。GPU の状態やフィルタ設定に依存して
        /// 結果が変わり、比較が非決定的になるため。CPU 側で平均を取れば同じ入力から必ず同じ出力になる。
        ///
        /// ブロックの範囲は srcX = x * srcW / dstW 〜 (x+1) * srcW / dstW とする（切り捨てではない）。
        /// この式なら隣り合うブロックが必ず連続し、端数のピクセルが 1 つも落ちない。
        /// </summary>
        static Color32[] DownscalePixels(Color32[] source, int sourceWidth, int sourceHeight, int targetWidth, int targetHeight)
        {
            if (source == null || sourceWidth <= 0 || sourceHeight <= 0 || targetWidth <= 0 || targetHeight <= 0) return null;
            if (targetWidth > sourceWidth || targetHeight > sourceHeight) return null;
            if (source.Length < sourceWidth * sourceHeight) return null;

            var result = new Color32[targetWidth * targetHeight];

            for (int y = 0; y < targetHeight; y++)
            {
                int y0 = (int)((long)y * sourceHeight / targetHeight);
                int y1 = (int)((long)(y + 1) * sourceHeight / targetHeight);
                if (y1 <= y0) y1 = y0 + 1;
                if (y1 > sourceHeight) y1 = sourceHeight;

                for (int x = 0; x < targetWidth; x++)
                {
                    int x0 = (int)((long)x * sourceWidth / targetWidth);
                    int x1 = (int)((long)(x + 1) * sourceWidth / targetWidth);
                    if (x1 <= x0) x1 = x0 + 1;
                    if (x1 > sourceWidth) x1 = sourceWidth;

                    long sumR = 0L;
                    long sumG = 0L;
                    long sumB = 0L;
                    long sumA = 0L;
                    long count = 0L;

                    for (int sy = y0; sy < y1; sy++)
                    {
                        int rowOffset = sy * sourceWidth;
                        for (int sx = x0; sx < x1; sx++)
                        {
                            Color32 c = source[rowOffset + sx];
                            sumR += c.r;
                            sumG += c.g;
                            sumB += c.b;
                            sumA += c.a;
                            count++;
                        }
                    }

                    int index = y * targetWidth + x;
                    if (count <= 0L)
                    {
                        // ブロックの割り当てが正しければ到達しないが、黙って未初期化を返さない。
                        result[index] = new Color32(0, 0, 0, 255);
                        continue;
                    }

                    // 四捨五入（+ count/2）。切り捨てでも決定的だが、丸め誤差を片側に寄せない。
                    result[index] = new Color32(
                        (byte)((sumR + count / 2) / count),
                        (byte)((sumG + count / 2) / count),
                        (byte)((sumB + count / 2) / count),
                        (byte)((sumA + count / 2) / count));
                }
            }

            return result;
        }

        /// <summary>
        /// 縮小して比較した結果を、元の解像度まで最近傍で拡大した差分画像にする。
        /// ブロックの矩形は DownscalePixels とまったく同じ式で求めるので、
        /// 赤く塗られる範囲は実際に比較したブロックと 1 ピクセルもずれない。
        /// </summary>
        static Texture2D BuildUpscaledDiffTexture(Color32[] smallPixels, bool[] diffMask,
            int smallWidth, int smallHeight, int targetWidth, int targetHeight)
        {
            var texture = new Texture2D(targetWidth, targetHeight, TextureFormat.RGBA32, false);
            var pixels = new Color32[targetWidth * targetHeight];

            for (int y = 0; y < smallHeight; y++)
            {
                int y0 = (int)((long)y * targetHeight / smallHeight);
                int y1 = (int)((long)(y + 1) * targetHeight / smallHeight);
                if (y1 <= y0) y1 = y0 + 1;
                if (y1 > targetHeight) y1 = targetHeight;

                for (int x = 0; x < smallWidth; x++)
                {
                    int x0 = (int)((long)x * targetWidth / smallWidth);
                    int x1 = (int)((long)(x + 1) * targetWidth / smallWidth);
                    if (x1 <= x0) x1 = x0 + 1;
                    if (x1 > targetWidth) x1 = targetWidth;

                    int smallIndex = y * smallWidth + x;
                    bool isDiff = diffMask != null && smallIndex < diffMask.Length && diffMask[smallIndex];

                    Color32 fill;
                    if (isDiff)
                    {
                        fill = new Color32(255, 0, 0, 255);
                    }
                    else
                    {
                        Color32 c = smallPixels[smallIndex];
                        fill = new Color32((byte)(c.r / 4), (byte)(c.g / 4), (byte)(c.b / 4), 255);
                    }

                    for (int dy = y0; dy < y1; dy++)
                    {
                        int rowOffset = dy * targetWidth;
                        for (int dx = x0; dx < x1; dx++) pixels[rowOffset + dx] = fill;
                    }
                }
            }

            texture.SetPixels32(pixels);
            texture.Apply();
            return texture;
        }

        /// <summary>差分ピクセルを赤で塗った画像を作る。背景は撮影画像を暗くしたもの。</summary>
        static Texture2D BuildDiffTexture(Texture2D source, Color32[] sourcePixels, bool[] diffMask)
        {
            var texture = new Texture2D(source.width, source.height, TextureFormat.RGBA32, false);
            var pixels = new Color32[sourcePixels.Length];

            for (int i = 0; i < sourcePixels.Length; i++)
            {
                if (diffMask != null && i < diffMask.Length && diffMask[i])
                {
                    pixels[i] = new Color32(255, 0, 0, 255);
                    continue;
                }

                Color32 c = sourcePixels[i];
                pixels[i] = new Color32((byte)(c.r / 4), (byte)(c.g / 4), (byte)(c.b / 4), 255);
            }

            texture.SetPixels32(pixels);
            texture.Apply();
            return texture;
        }

        static Texture2D LoadTexture(string path, out string error)
        {
            error = string.Empty;
            Texture2D texture = null;

            try
            {
                byte[] bytes = File.ReadAllBytes(path);
                texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (texture.LoadImage(bytes)) return texture;

                error = "LoadImage failed";
            }
            catch (Exception e)
            {
                error = e.Message ?? string.Empty;
            }

            DestroyTexture(ref texture);
            return null;
        }

        static bool WritePng(Texture2D texture, string path)
        {
            if (texture == null) return false;

            try
            {
                byte[] bytes = texture.EncodeToPNG();
                if (bytes == null || bytes.Length == 0)
                {
                    Debug.LogWarning($"[基準画像] 差分画像を PNG に変換できなかった: {path}");
                    return false;
                }

                string directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory)) Directory.CreateDirectory(directory);

                File.WriteAllBytes(path, bytes);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[基準画像] 差分画像を書き出せなかった: {path} / {e.Message}");
                return false;
            }
        }

        /// <summary>Editor では Texture2D を放置するとリークするので必ずこれで解放する。</summary>
        static void DestroyTexture(ref Texture2D texture)
        {
            if (texture == null)
            {
                texture = null;
                return;
            }

            try
            {
                UnityEngine.Object.DestroyImmediate(texture);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[基準画像] Texture2D の解放に失敗した: {e.Message}");
            }

            texture = null;
        }

        // ------------------------------------------------------------------
        // 設定の読み込み
        // ------------------------------------------------------------------

        static void WarnUnknownSteps(BaselineConfig config)
        {
            for (int i = 0; i < config.Shots.Count; i++)
            {
                ShotDefinition shot = config.Shots[i];
                bool known = false;

                for (int k = 0; k < KnownStepNames.Length; k++)
                {
                    if (!string.Equals(KnownStepNames[k], shot.Step, StringComparison.Ordinal)) continue;
                    known = true;
                    break;
                }

                if (known) continue;

                // 綴り間違いは「1 枚も撮れないのに緑」という最悪の結果を生むので、ここで大きく警告する。
                Debug.LogError($"[基準画像] ショット {shot.Name} の step \"{shot.Step}\" は AutoPlaythrough に存在しないステップ名である。撮影されない。");
            }
        }

        static BaselineConfig LoadConfig(string path, out string error)
        {
            error = string.Empty;

            try
            {
                if (!File.Exists(path))
                {
                    error = "file-not-found";
                    return null;
                }

                string text = File.ReadAllText(path);
                JsonValue root = MiniJson.Parse(text);
                if (root == null || root.Type != JsonValue.Kind.Object)
                {
                    error = "root-is-not-object";
                    return null;
                }

                var config = new BaselineConfig
                {
                    Version = (int)root.GetNumber("version", 1.0),
                    ExpectedWidth = (int)root.GetNumber("expectedWidth", 1920.0),
                    ExpectedHeight = (int)root.GetNumber("expectedHeight", 1080.0),
                    DefaultThresholdPercent = root.GetNumber("defaultThresholdPercent", 2.0),
                    PixelDeltaTolerance = (int)root.GetNumber("pixelDeltaTolerance", 8.0),
                    Shots = new List<ShotDefinition>(),
                };

                JsonValue shots = root.GetMember("shots");
                if (shots != null && shots.Type == JsonValue.Kind.Array)
                {
                    for (int i = 0; i < shots.Array.Count; i++)
                    {
                        JsonValue entry = shots.Array[i];
                        if (entry == null || entry.Type != JsonValue.Kind.Object) continue;

                        string name = entry.GetString("name", string.Empty);
                        if (string.IsNullOrEmpty(name)) continue;

                        // compareMode が無い古い thresholds.json は従来どおり per-pixel で比較する（後方互換）。
                        string compareMode = entry.GetString("compareMode", CompareModePixel);
                        if (string.IsNullOrEmpty(compareMode)) compareMode = CompareModePixel;

                        if (!string.Equals(compareMode, CompareModePixel, StringComparison.Ordinal) &&
                            !string.Equals(compareMode, CompareModeDownscale, StringComparison.Ordinal))
                        {
                            // 未知のモードは pixel（＝より厳しい側）に倒す。緩い側に倒すと黙って検出力が消える。
                            Debug.LogWarning($"[基準画像] ショット {name} の compareMode \"{compareMode}\" は未知なので pixel として扱う。");
                            compareMode = CompareModePixel;
                        }

                        // 未指定・0・負値は「縮小しない」。
                        int downscaleWidth = (int)entry.GetNumber("downscaleWidth", 0.0);
                        if (downscaleWidth < 0) downscaleWidth = 0;

                        config.Shots.Add(new ShotDefinition
                        {
                            Name = name,
                            Step = entry.GetString("step", string.Empty),
                            Enabled = entry.GetBool("enabled", true),
                            // null のときは既定のしきい値を使う。0 として読んではいけない（全ショットが失敗する）。
                            ThresholdPercent = entry.GetNullableNumber("thresholdPercent"),
                            CompareMode = compareMode,
                            DownscaleWidth = downscaleWidth,
                        });
                    }
                }

                if (config.ExpectedWidth <= 0 || config.ExpectedHeight <= 0)
                {
                    error = "invalid-expected-resolution";
                    return null;
                }

                return config;
            }
            catch (Exception e)
            {
                error = e.Message ?? string.Empty;
                return null;
            }
        }

        // ------------------------------------------------------------------
        // capture-state.json（撮影側 → Compare への引き継ぎ）
        // ------------------------------------------------------------------

        static void WriteCaptureState()
        {
            if (string.IsNullOrEmpty(s_OutputDir)) return;

            var sb = new StringBuilder(1024);
            sb.Append("{\n");
            sb.Append("  \"armedAt\": ").Append(Quote(s_ArmedAtIso)).Append(",\n");
            sb.Append("  \"outputDir\": ").Append(Quote(s_OutputDir)).Append(",\n");
            sb.Append("  \"armed\": ").Append(s_Armed ? "true" : "false").Append(",\n");
            sb.Append("  \"resolution\": { \"width\": ").Append(s_ObservedWidth.ToString(CultureInfo.InvariantCulture));
            sb.Append(", \"height\": ").Append(s_ObservedHeight.ToString(CultureInfo.InvariantCulture));
            sb.Append(", \"match\": ").Append(s_ResolutionMismatch ? "false" : "true").Append(" },\n");

            sb.Append("  \"shots\": [");
            for (int i = 0; i < s_Captures.Count; i++)
            {
                CaptureRecord record = s_Captures[i];
                sb.Append(i == 0 ? "\n" : ",\n");
                sb.Append("    { \"name\": ").Append(Quote(record.Name));
                sb.Append(", \"step\": ").Append(Quote(record.Step));
                sb.Append(", \"status\": ").Append(Quote(record.Status));
                sb.Append(", \"reason\": ").Append(Quote(record.Reason));
                sb.Append(", \"file\": ").Append(Quote(record.File)).Append(" }");
            }
            sb.Append(s_Captures.Count == 0 ? "]\n" : "\n  ]\n");
            sb.Append("}\n");

            WriteTextFile(Path.Combine(s_OutputDir, CaptureStateFileName), sb.ToString());
        }

        /// <summary>
        /// capture-state.json を読む。ショット名 → 記録の辞書に加え、
        /// 解像度を "__resolution__" という特殊キーで返す（Name に幅、Step に高さを入れる）。
        /// </summary>
        static Dictionary<string, CaptureRecord> LoadCaptureState(string capturedDir)
        {
            var map = new Dictionary<string, CaptureRecord>(StringComparer.Ordinal);
            string path = Path.Combine(capturedDir, CaptureStateFileName);

            try
            {
                if (!File.Exists(path)) return map;

                JsonValue root = MiniJson.Parse(File.ReadAllText(path));
                if (root == null || root.Type != JsonValue.Kind.Object) return map;

                JsonValue resolution = root.GetMember("resolution");
                if (resolution != null && resolution.Type == JsonValue.Kind.Object)
                {
                    int width = (int)resolution.GetNumber("width", 0.0);
                    int height = (int)resolution.GetNumber("height", 0.0);
                    bool match = resolution.GetBool("match", true);

                    if (width > 0 && height > 0)
                    {
                        map["__resolution__"] = new CaptureRecord
                        {
                            Name = width.ToString(CultureInfo.InvariantCulture),
                            Step = height.ToString(CultureInfo.InvariantCulture),
                            Status = match ? "match" : "mismatch",
                            Reason = string.Empty,
                            File = string.Empty,
                        };
                    }
                }

                JsonValue shots = root.GetMember("shots");
                if (shots == null || shots.Type != JsonValue.Kind.Array) return map;

                for (int i = 0; i < shots.Array.Count; i++)
                {
                    JsonValue entry = shots.Array[i];
                    if (entry == null || entry.Type != JsonValue.Kind.Object) continue;

                    string name = entry.GetString("name", string.Empty);
                    if (string.IsNullOrEmpty(name)) continue;

                    map[name] = new CaptureRecord
                    {
                        Name = name,
                        Step = entry.GetString("step", string.Empty),
                        Status = entry.GetString("status", string.Empty),
                        Reason = entry.GetString("reason", string.Empty),
                        File = entry.GetString("file", string.Empty),
                    };
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[基準画像] 撮影状態ファイルを読めなかったので無視する: {path} / {e.Message}");
            }

            return map;
        }

        // ------------------------------------------------------------------
        // レポート出力
        // ------------------------------------------------------------------

        static void WriteReport(string path, bool ok, int width, int height, string expected, bool resolutionMatch,
            List<ShotComparison> shots, string capturedDir, string baselineDir, string error)
        {
            var sb = new StringBuilder(4096);
            sb.Append("{\n");
            sb.Append("  \"ok\": ").Append(ok ? "true" : "false").Append(",\n");
            sb.Append("  \"generatedAt\": ").Append(Quote(DateTimeOffset.Now.ToString("o", CultureInfo.InvariantCulture))).Append(",\n");
            sb.Append("  \"capturedDir\": ").Append(Quote(capturedDir)).Append(",\n");
            sb.Append("  \"baselineDir\": ").Append(Quote(baselineDir)).Append(",\n");
            sb.Append("  \"error\": ").Append(Quote(error)).Append(",\n");
            sb.Append("  \"resolution\": { \"width\": ").Append(width.ToString(CultureInfo.InvariantCulture));
            sb.Append(", \"height\": ").Append(height.ToString(CultureInfo.InvariantCulture));
            sb.Append(", \"expected\": ").Append(Quote(expected));
            sb.Append(", \"match\": ").Append(resolutionMatch ? "true" : "false").Append(" },\n");

            sb.Append("  \"shots\": [");
            for (int i = 0; i < shots.Count; i++)
            {
                ShotComparison shot = shots[i];
                sb.Append(i == 0 ? "\n" : ",\n");
                sb.Append("    { \"name\": ").Append(Quote(shot.Name));
                sb.Append(", \"status\": ").Append(Quote(shot.Status));
                sb.Append(", \"diffPercent\": ").Append(Number(shot.DiffPercent));
                sb.Append(", \"threshold\": ").Append(Number(shot.Threshold));
                sb.Append(", \"compareMode\": ").Append(Quote(string.IsNullOrEmpty(shot.CompareMode) ? CompareModePixel : shot.CompareMode));
                sb.Append(", \"downscaleWidth\": ").Append(shot.DownscaleWidth.ToString(CultureInfo.InvariantCulture));
                sb.Append(", \"reason\": ").Append(Quote(shot.Reason)).Append(",\n");
                sb.Append("      \"captured\": ").Append(Quote(shot.Captured));
                sb.Append(", \"baseline\": ").Append(Quote(shot.Baseline));
                sb.Append(", \"diffImage\": ").Append(Quote(shot.DiffImage)).Append(" }");
            }
            sb.Append(shots.Count == 0 ? "]\n" : "\n  ]\n");
            sb.Append("}\n");

            WriteTextFile(path, sb.ToString());
        }

        static bool WriteTextFile(string path, string text)
        {
            try
            {
                string directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory)) Directory.CreateDirectory(directory);

                // BOM なしの UTF-8 で書き出す。
                File.WriteAllText(path, text, new UTF8Encoding(false));
                return true;
            }
            catch (Exception e)
            {
                Debug.LogError($"[基準画像] ファイルを書き出せなかった: {path} / {e.Message}");
                return false;
            }
        }

        // ------------------------------------------------------------------
        // パス解決
        // ------------------------------------------------------------------

        /// <summary>Application.dataPath は &lt;プロジェクトルート&gt;/Assets を指す。</summary>
        static string GetProjectRoot()
        {
            DirectoryInfo parent = Directory.GetParent(Application.dataPath);
            return parent != null ? parent.FullName : Application.dataPath;
        }

        static string ResolveOutputDirectory(string outputDir)
        {
            if (!string.IsNullOrEmpty(outputDir) && !string.IsNullOrEmpty(outputDir.Trim())) return outputDir.Trim();
            return Path.Combine(GetProjectRoot(), DefaultOutputDirectoryName, DefaultShotsDirectoryName);
        }

        static string ResolveBaselineDirectory(string baselineDir)
        {
            if (!string.IsNullOrEmpty(baselineDir) && !string.IsNullOrEmpty(baselineDir.Trim())) return baselineDir.Trim();
            return Path.Combine(GetProjectRoot(), "Docs", "Baseline");
        }

        /// <summary>
        /// thresholds.json の場所を決める。基準画像ディレクトリが指定されていればそこを優先し、
        /// 無ければプロジェクトの Docs/Baseline を使う。
        /// </summary>
        static string ResolveThresholdsPath(string baselineDir)
        {
            string projectDefault = Path.Combine(GetProjectRoot(), BaselineDirectoryRelative.Replace('/', Path.DirectorySeparatorChar), ThresholdsFileName);

            if (string.IsNullOrEmpty(baselineDir)) return projectDefault;

            string candidate = Path.Combine(baselineDir, ThresholdsFileName);
            return File.Exists(candidate) ? candidate : projectDefault;
        }

        static long ParseLongOrDefault(string text, long fallback)
        {
            return long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out long value) ? value : fallback;
        }

        // ------------------------------------------------------------------
        // JSON 書き出しの補助
        // ------------------------------------------------------------------

        /// <summary>小数を JSON の数値として書く（ロケールで "," にならないよう InvariantCulture 固定）。</summary>
        static string Number(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value)) return "0";
            return value.ToString("0.######", CultureInfo.InvariantCulture);
        }

        /// <summary>JSON の文字列としてエスケープして引用符で囲む（Windows のパスに \ が入る）。</summary>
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

        enum CaptureStage
        {
            /// <summary>撮影していない。</summary>
            Idle,

            /// <summary>TAA を切ったあと、絵が落ち着くまでフレームを待っている。</summary>
            Settling,

            /// <summary>ScreenCapture の非同期書き込みが終わるのを待っている。</summary>
            WaitingForFile,
        }

        /// <summary>thresholds.json の 1 ショット定義。</summary>
        sealed class ShotDefinition
        {
            public string Name;
            public string Step;
            public bool Enabled;

            /// <summary>null なら defaultThresholdPercent を使う。</summary>
            public double? ThresholdPercent;

            /// <summary>"pixel"（従来の per-pixel）か "downscale"（縮小してから比較）。未指定は "pixel"。</summary>
            public string CompareMode;

            /// <summary>縮小後の横幅。0 なら縮小しない。高さは元のアスペクト比から求める。</summary>
            public int DownscaleWidth;
        }

        /// <summary>thresholds.json 全体。</summary>
        sealed class BaselineConfig
        {
            public int Version;
            public int ExpectedWidth;
            public int ExpectedHeight;
            public double DefaultThresholdPercent;
            public int PixelDeltaTolerance;
            public List<ShotDefinition> Shots;
        }

        /// <summary>TAA を切ったカメラと、その元の値。復元に使う。</summary>
        readonly struct CameraAntialiasingState
        {
            public readonly UniversalAdditionalCameraData Data;
            public readonly AntialiasingMode Original;

            public CameraAntialiasingState(UniversalAdditionalCameraData data, AntialiasingMode original)
            {
                Data = data;
                Original = original;
            }
        }

        /// <summary>縮小キャリブレーションの 1 サイズ分の測定結果。</summary>
        sealed class DownscaleMeasurement
        {
            public int Width;
            public int Height;
            public double NoiseFloorPercent;
            public double SuggestedThresholdPercent;
        }

        /// <summary>撮影の結果（capture-state.json の 1 要素）。</summary>
        sealed class CaptureRecord
        {
            public string Name;
            public string Step;
            public string Status;
            public string Reason;
            public string File;
        }

        /// <summary>比較の結果（baseline-report.json の 1 要素）。</summary>
        sealed class ShotComparison
        {
            public string Name;
            public string Status;
            public double DiffPercent;
            public double Threshold;
            public string Captured;
            public string Baseline;
            public string DiffImage;
            public string Reason;

            /// <summary>実際に使った比較モード。</summary>
            public string CompareMode;

            /// <summary>実際に使った縮小後の横幅。0 なら縮小していない。</summary>
            public int DownscaleWidth;

            /// <summary>
            /// 比較まで到達しなかったショットの結果を作る。
            /// 比較していない以上「実際に使った値」は無いので、設定上の値をそのまま載せる。
            /// </summary>
            public static ShotComparison Simple(ShotDefinition shot, string status, double threshold, string captured, string baseline, string reason)
            {
                int downscaleWidth = ResolveDownscaleWidth(shot, 0);

                return new ShotComparison
                {
                    Name = shot == null ? string.Empty : shot.Name,
                    Status = status,
                    DiffPercent = 0.0,
                    Threshold = threshold,
                    Captured = captured ?? string.Empty,
                    Baseline = baseline ?? string.Empty,
                    DiffImage = string.Empty,
                    Reason = reason ?? string.Empty,
                    CompareMode = downscaleWidth > 0 ? CompareModeDownscale : CompareModePixel,
                    DownscaleWidth = downscaleWidth,
                };
            }
        }

        // ------------------------------------------------------------------
        // 最小 JSON パーサ
        //
        // JsonUtility は "thresholdPercent": null を float フィールドに 0 として読んでしまう。
        // しきい値 0 は「全ショットが必ず失敗する」を意味するので、そこだけは絶対に間違えられない。
        // したがって null を null のまま扱える最小のパーサを自前で持つ。
        // ------------------------------------------------------------------

        sealed class JsonValue
        {
            public enum Kind
            {
                Null,
                Bool,
                Number,
                String,
                Array,
                Object,
            }

            public Kind Type;
            public bool BoolValue;
            public double NumberValue;
            public string StringValue;
            public List<JsonValue> Array;
            public Dictionary<string, JsonValue> Object;

            public JsonValue GetMember(string key)
            {
                if (Type != Kind.Object || Object == null) return null;
                return Object.TryGetValue(key, out JsonValue value) ? value : null;
            }

            public double GetNumber(string key, double fallback)
            {
                JsonValue value = GetMember(key);
                if (value == null || value.Type != Kind.Number) return fallback;
                return value.NumberValue;
            }

            /// <summary>キーが無い / null のときは null を返す（既定値へのフォールバック判定に使う）。</summary>
            public double? GetNullableNumber(string key)
            {
                JsonValue value = GetMember(key);
                if (value == null || value.Type != Kind.Number) return null;
                return value.NumberValue;
            }

            public bool GetBool(string key, bool fallback)
            {
                JsonValue value = GetMember(key);
                if (value == null || value.Type != Kind.Bool) return fallback;
                return value.BoolValue;
            }

            public string GetString(string key, string fallback)
            {
                JsonValue value = GetMember(key);
                if (value == null || value.Type != Kind.String) return fallback;
                return value.StringValue ?? fallback;
            }
        }

        static class MiniJson
        {
            public static JsonValue Parse(string text)
            {
                if (string.IsNullOrEmpty(text)) throw new FormatException("空の JSON");

                int index = 0;
                JsonValue value = ParseValue(text, ref index);
                SkipWhitespace(text, ref index);

                if (index != text.Length) throw new FormatException($"JSON の末尾に余分な文字がある（位置 {index}）");
                return value;
            }

            static JsonValue ParseValue(string text, ref int index)
            {
                SkipWhitespace(text, ref index);
                if (index >= text.Length) throw new FormatException("JSON が途中で終わっている");

                char c = text[index];
                switch (c)
                {
                    case '{': return ParseObject(text, ref index);
                    case '[': return ParseArray(text, ref index);
                    case '"': return new JsonValue { Type = JsonValue.Kind.String, StringValue = ParseString(text, ref index) };
                    case 't': Expect(text, ref index, "true"); return new JsonValue { Type = JsonValue.Kind.Bool, BoolValue = true };
                    case 'f': Expect(text, ref index, "false"); return new JsonValue { Type = JsonValue.Kind.Bool, BoolValue = false };
                    case 'n': Expect(text, ref index, "null"); return new JsonValue { Type = JsonValue.Kind.Null };
                    default: return ParseNumber(text, ref index);
                }
            }

            static JsonValue ParseObject(string text, ref int index)
            {
                var result = new JsonValue
                {
                    Type = JsonValue.Kind.Object,
                    Object = new Dictionary<string, JsonValue>(StringComparer.Ordinal),
                };

                index++; // '{'
                SkipWhitespace(text, ref index);

                if (index < text.Length && text[index] == '}')
                {
                    index++;
                    return result;
                }

                while (true)
                {
                    SkipWhitespace(text, ref index);
                    if (index >= text.Length || text[index] != '"') throw new FormatException($"オブジェクトのキーが文字列でない（位置 {index}）");

                    string key = ParseString(text, ref index);
                    SkipWhitespace(text, ref index);

                    if (index >= text.Length || text[index] != ':') throw new FormatException($"キーの後に ':' が無い（位置 {index}）");
                    index++;

                    result.Object[key] = ParseValue(text, ref index);
                    SkipWhitespace(text, ref index);

                    if (index >= text.Length) throw new FormatException("オブジェクトが閉じていない");
                    if (text[index] == ',')
                    {
                        index++;
                        continue;
                    }

                    if (text[index] == '}')
                    {
                        index++;
                        return result;
                    }

                    throw new FormatException($"オブジェクトの区切りが不正（位置 {index}）");
                }
            }

            static JsonValue ParseArray(string text, ref int index)
            {
                var result = new JsonValue
                {
                    Type = JsonValue.Kind.Array,
                    Array = new List<JsonValue>(),
                };

                index++; // '['
                SkipWhitespace(text, ref index);

                if (index < text.Length && text[index] == ']')
                {
                    index++;
                    return result;
                }

                while (true)
                {
                    result.Array.Add(ParseValue(text, ref index));
                    SkipWhitespace(text, ref index);

                    if (index >= text.Length) throw new FormatException("配列が閉じていない");
                    if (text[index] == ',')
                    {
                        index++;
                        continue;
                    }

                    if (text[index] == ']')
                    {
                        index++;
                        return result;
                    }

                    throw new FormatException($"配列の区切りが不正（位置 {index}）");
                }
            }

            static string ParseString(string text, ref int index)
            {
                index++; // '"'
                var sb = new StringBuilder();

                while (index < text.Length)
                {
                    char c = text[index++];
                    if (c == '"') return sb.ToString();

                    if (c != '\\')
                    {
                        sb.Append(c);
                        continue;
                    }

                    if (index >= text.Length) break;
                    char escape = text[index++];

                    switch (escape)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (index + 4 > text.Length) throw new FormatException("\\u の桁が足りない");
                            sb.Append((char)Convert.ToInt32(text.Substring(index, 4), 16));
                            index += 4;
                            break;
                        default: throw new FormatException($"不正なエスケープ \\{escape}");
                    }
                }

                throw new FormatException("文字列が閉じていない");
            }

            static JsonValue ParseNumber(string text, ref int index)
            {
                int start = index;

                if (index < text.Length && (text[index] == '-' || text[index] == '+')) index++;
                while (index < text.Length)
                {
                    char c = text[index];
                    if (c >= '0' && c <= '9') { index++; continue; }
                    if (c == '.' || c == 'e' || c == 'E' || c == '+' || c == '-') { index++; continue; }
                    break;
                }

                string slice = text.Substring(start, index - start);
                if (!double.TryParse(slice, NumberStyles.Float, CultureInfo.InvariantCulture, out double number))
                {
                    throw new FormatException($"数値として読めない: \"{slice}\"（位置 {start}）");
                }

                return new JsonValue { Type = JsonValue.Kind.Number, NumberValue = number };
            }

            static void Expect(string text, ref int index, string literal)
            {
                if (index + literal.Length > text.Length || string.CompareOrdinal(text, index, literal, 0, literal.Length) != 0)
                {
                    throw new FormatException($"\"{literal}\" を期待した（位置 {index}）");
                }

                index += literal.Length;
            }

            static void SkipWhitespace(string text, ref int index)
            {
                while (index < text.Length)
                {
                    char c = text[index];
                    if (c != ' ' && c != '\t' && c != '\n' && c != '\r') return;
                    index++;
                }
            }
        }
    }
}

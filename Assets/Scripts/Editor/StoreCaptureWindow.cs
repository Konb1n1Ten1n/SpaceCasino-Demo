using System.Threading;
using Cysharp.Threading.Tasks;
using SpaceCasino.Capture;
using UnityEditor;
using UnityEngine;

namespace SpaceCasino.EditorTools
{
    /// <summary>
    /// ストア用アセットの撮影ウィンドウ。
    ///
    /// 撮影は Play Mode でしか成立しない（地形が実行時生成で、惑星半径が
    /// Edit Mode 30 / 実行時 50〜55.6 と別物になるため）。
    /// このウィンドウは「Play Mode に入る → 惑星のロードを待つ → 撮る」までを案内する。
    /// </summary>
    public class StoreCaptureWindow : EditorWindow
    {
        private StoreCaptureRunner _runner;
        private CancellationTokenSource _cts;
        private Vector2 _scroll;

        /// <summary>手動撮影が読む設定。プリセット撮影と違い、シーンにコンポーネントが無くても使える。</summary>
        [SerializeField] private StoreCaptureProfileSO _manualProfile;

        /// <summary>手動撮影のファイル名に付く見出し。</summary>
        [SerializeField] private string _manualLabel = "casino";

        /// <summary>プロファイルの自動検索を1回に留めるためのフラグ。毎リペイントの走査を防ぐ。</summary>
        private bool _hasSearchedProfile;

        private CancellationTokenSource _manualCts;

        [MenuItem("Tools/SpaceCasino/ストア用アセット撮影...")]
        private static void Open()
        {
            StoreCaptureWindow window = GetWindow<StoreCaptureWindow>();
            window.titleContent = new GUIContent("ストア用アセット撮影");
            window.minSize = new Vector2(420f, 320f);
            window.Show();
        }

        private void OnEnable()
        {
            // 進捗表示を毎フレーム更新するために、Editor の更新へ乗せる。
            EditorApplication.update += Repaint;
        }

        private void OnDisable()
        {
            EditorApplication.update -= Repaint;
            CancelIfRunning();
            CancelManualIfRunning();
        }

        private void OnGUI()
        {
            _scroll = EditorGUILayout.BeginScrollView(_scroll);

            EditorGUILayout.HelpBox(
                "撮影は Play Mode でのみ動きます。\n" +
                "Edit Mode の惑星は半径30で地形も未生成のため、撮っても製品と別物の絵になります。",
                MessageType.Info);

            DrawBuildModeWarning();

            EditorGUILayout.Space();
            DrawManualSection();

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("ホーム惑星の一括撮影（緑化段階ごと）", EditorStyles.boldLabel);

            EditorGUILayout.HelpBox(
                "一括撮影は撮影カメラで描くため、VFX Graph（砂嵐・流れ星・成長パルス）が\n" +
                "1ピクセルも写りません。惑星の地形・建築物・海の絵を撮る用途に限ってください。",
                MessageType.Warning);

            DrawRunnerField();

            EditorGUILayout.Space();

            if (!EditorApplication.isPlaying)
            {
                DrawEditModeSection();
            }
            else
            {
                DrawPlayModeSection();
            }

            EditorGUILayout.EndScrollView();
        }

        /// <summary>
        /// 体験版・プレイテスト版のままだと緑化段階が上限で頭打ちになるので、先に気付けるようにする。
        /// ここを見落とすと、段階3・4のつもりで撮った絵が段階2と同じものになる。
        /// </summary>
        private void DrawBuildModeWarning()
        {
            int cap = DemoBuild.MaxGrowthStageIndex;
            if (cap < 0) return;

            EditorGUILayout.HelpBox(
                $"現在のビルドモードでは緑化段階が {cap} で頭打ちです。\n" +
                "ストア用に段階3・4を撮るなら、先に " +
                "Tools/SpaceCasino/Build Mode/製品版に切り替え (Release) を実行してください。",
                MessageType.Warning);
        }

        /// <summary>
        /// 任意の画面をそのまま撮る手動撮影。カジノ惑星・各卓・メニューなど、
        /// プリセット撮影（ホーム惑星専用）では作れない場面のために用意している。
        /// </summary>
        private void DrawManualSection()
        {
            EditorGUILayout.LabelField("手動撮影（いま画面に出ている絵）", EditorStyles.boldLabel);

            // 自動検索は1回だけ。毎リペイントで走らせると AssetDatabase.FindAssets が回り続け、
            // ユーザーが欄を空にしても次のリペイントで勝手に戻ってきて消せなくなる。
            if (_manualProfile == null && !_hasSearchedProfile)
            {
                _hasSearchedProfile = true;
                _manualProfile = LoadDefaultProfile();
            }

            _manualProfile = (StoreCaptureProfileSO)EditorGUILayout.ObjectField(
                "撮影プロファイル", _manualProfile, typeof(StoreCaptureProfileSO), false);

            _manualLabel = EditorGUILayout.TextField("ファイル名の見出し", _manualLabel);

            if (_manualProfile == null)
            {
                EditorGUILayout.HelpBox(
                    "StoreCaptureProfileSO を割り当ててください（Assets/SOdata/StoreCaptureProfile.asset）。",
                    MessageType.Warning);
                return;
            }

            int super = _manualProfile.ManualSuperSize;
            string sizeHint = EditorApplication.isPlaying
                ? $"出力サイズ: ゲームビュー x{super}"
                : $"出力サイズ: ゲームビュー x{super}（Play Mode で確定）";
            EditorGUILayout.LabelField(sizeHint);

            EditorGUILayout.HelpBox(
                "HUD あり（ScreenCapture）と HUD なし（撮影カメラ）の2枚を出します。\n" +
                "HUD ありの解像度はゲームビューの実サイズ依存なので、Game ビューを 1920x1080 に\n" +
                "固定してから撮ってください（Free Aspect のままだと中途半端な寸法になります）。",
                MessageType.None);

            EditorGUILayout.HelpBox(
                "HUD なし側は撮影カメラで描き直すため、HUD だけでなく VFX Graph と\n" +
                "オーバーレイカメラ（3D UI リグ等）も写りません。\n" +
                "砂嵐・流れ星・リザルト演出などが要る絵は HUD あり側を使ってください。",
                MessageType.Warning);

            using (new EditorGUI.DisabledScope(!EditorApplication.isPlaying || StoreManualCapture.IsRunning))
            {
                if (GUILayout.Button("この画面を撮る", GUILayout.Height(32f)))
                {
                    StartManualCapture();
                }
            }

            EditorGUILayout.LabelField("状態", StoreManualCapture.LastMessage);
        }

        private void StartManualCapture()
        {
            CancelManualIfRunning();
            _manualCts = new CancellationTokenSource();

            string root = ResolveProjectPath(_manualProfile.OutputFolder);
            string folder = System.IO.Path.Combine(root, _manualProfile.ManualSubFolder);

            StoreManualCapture.CaptureAsync(
                _manualLabel,
                _manualProfile.ManualSuperSize,
                _manualProfile.ManualCaptureCleanVariant,
                folder,
                _manualCts.Token).Forget();
        }

        private void CancelManualIfRunning()
        {
            if (_manualCts == null) return;
            _manualCts.Cancel();
            _manualCts.Dispose();
            _manualCts = null;
        }

        /// <summary>プロジェクト直下からの相対パスを絶対パスへ直す。</summary>
        private static string ResolveProjectPath(string relative)
        {
            string projectRoot = System.IO.Directory.GetParent(Application.dataPath).FullName;
            return System.IO.Path.Combine(projectRoot, relative);
        }

        /// <summary>プロジェクト内の撮影プロファイルを1件探す。複数あっても最初の1件を使う。</summary>
        private static StoreCaptureProfileSO LoadDefaultProfile()
        {
            string[] guids = AssetDatabase.FindAssets($"t:{nameof(StoreCaptureProfileSO)}");
            if (guids.Length == 0) return null;

            string path = AssetDatabase.GUIDToAssetPath(guids[0]);
            return AssetDatabase.LoadAssetAtPath<StoreCaptureProfileSO>(path);
        }

        /// <summary>撮影コンポーネントの参照欄。Play Mode では自動で探し直す。</summary>
        private void DrawRunnerField()
        {
            if (_runner == null && EditorApplication.isPlaying)
            {
                _runner = FindAnyObjectByType<StoreCaptureRunner>();
            }

            _runner = (StoreCaptureRunner)EditorGUILayout.ObjectField(
                "撮影コンポーネント", _runner, typeof(StoreCaptureRunner), true);

            if (_runner == null)
            {
                EditorGUILayout.HelpBox(
                    "シーンに StoreCaptureRunner がありません。\n" +
                    "空の GameObject に追加し、撮影プロファイル・地形プロファイル・建築DB を割り当ててください。",
                    MessageType.Warning);
            }
        }

        /// <summary>Edit Mode のときの案内。</summary>
        private void DrawEditModeSection()
        {
            EditorGUILayout.LabelField("手順", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("1. HomeScene を開く");
            EditorGUILayout.LabelField("2. 下のボタンで Play Mode に入る");
            EditorGUILayout.LabelField("3. 惑星のロードが終わったら「撮影を開始」");

            EditorGUILayout.Space();

            if (GUILayout.Button("Play Mode に入る", GUILayout.Height(28f)))
            {
                EditorApplication.isPlaying = true;
            }
        }

        /// <summary>Play Mode のときの操作。</summary>
        private void DrawPlayModeSection()
        {
            if (_runner == null) return;

            EditorGUILayout.LabelField("状態", EditorStyles.boldLabel);
            EditorGUILayout.LabelField(_runner.StatusMessage);

            Rect bar = EditorGUILayout.GetControlRect(false, 18f);
            EditorGUI.ProgressBar(bar, _runner.Progress, $"{Mathf.RoundToInt(_runner.Progress * 100f)}%");

            EditorGUILayout.Space();

            using (new EditorGUI.DisabledScope(_runner.IsRunning))
            {
                if (GUILayout.Button("撮影を開始", GUILayout.Height(32f)))
                {
                    StartCapture();
                }
            }

            using (new EditorGUI.DisabledScope(!_runner.IsRunning))
            {
                if (GUILayout.Button("中断"))
                {
                    CancelIfRunning();
                }
            }

            EditorGUILayout.Space();
            EditorGUILayout.HelpBox(
                "撮影中は撮影専用スロットへセーブを切り替えます。\n" +
                "開始前に現在のセーブを自動保存し、終了後に元のスロットへ戻します。",
                MessageType.None);
        }

        private void StartCapture()
        {
            CancelIfRunning();
            _cts = new CancellationTokenSource();
            _runner.RunAsync(_cts.Token).Forget();
        }

        private void CancelIfRunning()
        {
            if (_cts == null) return;
            _cts.Cancel();
            _cts.Dispose();
            _cts = null;
        }
    }
}

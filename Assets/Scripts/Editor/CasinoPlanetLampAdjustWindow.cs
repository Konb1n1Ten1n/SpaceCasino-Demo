#if UNITY_EDITOR

using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// 環状路の街灯Aの位置をシーンで見ながら詰めるための開発者用ウィンドウ。
/// スライダーを動かすと街灯だけを置き直す（他の装飾には触れない）。
/// 「確定して保存」で CasinoPlanetLampLayout.cs の定数へ書き戻す。
/// </summary>
public sealed class CasinoPlanetLampAdjustWindow : EditorWindow
{
    private const string LayoutSourcePath =
        "Assets/Scripts/Editor/CasinoPlanetLampLayout.cs";
    private const string TuningBeginMarker = "// <LampTuning>";
    private const string TuningEndMarker = "// </LampTuning>";

    [SerializeField] private bool _buildInnerLoop = true;
    [SerializeField] private bool _buildOuterLoop = true;
    [SerializeField] private CasinoPlanetLampLayout.SideMode _side;
    [SerializeField] private CasinoPlanetLampLayout.FacingMode _facing;
    [SerializeField] private float _spacing = 11f;
    [SerializeField] private float _edgeMargin = 1f;
    [SerializeField] private float _clearRun = 1.6f;
    [SerializeField] private float _searchLimit = 8f;
    [SerializeField] private float _bearingNudgeStep = 1.5f;
    [SerializeField] private int _bearingNudgeMaxSteps = 8;
    [SerializeField] private float _sink = 0.005f;

    [SerializeField] private bool _autoPreview = true;
    [SerializeField] private bool _hasReport;
    [SerializeField] private string _reportText = string.Empty;

    private Vector2 _scroll;

    [MenuItem("Tools/SpaceCasino/Casino Planet Environment/街灯位置調整")]
    private static void OpenWindow()
    {
        GetWindow<CasinoPlanetLampAdjustWindow>("街灯位置調整").minSize =
            new Vector2(340f, 420f);
    }

    private void OnEnable()
    {
        ResetToSource();
    }

    private void OnGUI()
    {
        _scroll = EditorGUILayout.BeginScrollView(_scroll);

        EditorGUILayout.HelpBox(
            "MainPath の街灯A だけを置き直します。舗装の外の素地を実測して立てるので、"
            + "余白を 0 にしても舗装の上には乗りません。",
            MessageType.Info);

        EditorGUI.BeginChangeCheck();

        EditorGUILayout.LabelField("対象", EditorStyles.boldLabel);
        _buildInnerLoop = EditorGUILayout.Toggle("内周ループ（弧長30m）", _buildInnerLoop);
        _buildOuterLoop = EditorGUILayout.Toggle("外周ループ（弧長88m）", _buildOuterLoop);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("配置", EditorStyles.boldLabel);
        _side = (CasinoPlanetLampLayout.SideMode)EditorGUILayout.EnumPopup("並べる側", _side);
        _facing = (CasinoPlanetLampLayout.FacingMode)EditorGUILayout.EnumPopup("灯体の向き", _facing);
        _spacing = EditorGUILayout.Slider("間隔 (m)", _spacing, 4f, 25f);
        _edgeMargin = EditorGUILayout.Slider("舗装の縁からの余白 (m)", _edgeMargin, 0f, 4f);
        _sink = EditorGUILayout.Slider("沈み込み (m)", _sink, -0.1f, 0.3f);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("縁の判定", EditorStyles.boldLabel);
        _clearRun = EditorGUILayout.Slider("素地の連続確認長 (m)", _clearRun, 0.2f, 4f);
        _searchLimit = EditorGUILayout.Slider("路心からの探索上限 (m)", _searchLimit, 2f, 20f);
        _bearingNudgeStep = EditorGUILayout.Slider("方位ずらしの刻み (度)", _bearingNudgeStep, 0.5f, 5f);
        _bearingNudgeMaxSteps = EditorGUILayout.IntSlider("方位ずらしの上限 (回)", _bearingNudgeMaxSteps, 0, 20);

        bool changed = EditorGUI.EndChangeCheck();

        EditorGUILayout.Space();
        _autoPreview = EditorGUILayout.Toggle("変更したら自動で置き直す", _autoPreview);

        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("置き直す")) Apply();
            if (GUILayout.Button("ソースの値に戻す")) { ResetToSource(); Apply(); }
        }

        EditorGUILayout.Space();
        using (new EditorGUI.DisabledScope(!_hasReport))
        {
            if (GUILayout.Button("確定して保存（ソースへ書き戻す）", GUILayout.Height(28f)))
            {
                WriteBackToSource();
            }
        }

        if (_hasReport)
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("実測", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(_reportText, MessageType.None);
        }

        EditorGUILayout.EndScrollView();

        if (changed && _autoPreview) Apply();
    }

    private CasinoPlanetLampLayout.Settings BuildSettings()
    {
        return new CasinoPlanetLampLayout.Settings
        {
            BuildInnerLoop = _buildInnerLoop,
            BuildOuterLoop = _buildOuterLoop,
            Side = _side,
            Facing = _facing,
            Spacing = _spacing,
            EdgeMargin = _edgeMargin,
            ClearRun = _clearRun,
            SearchLimit = _searchLimit,
            BearingNudgeStep = _bearingNudgeStep,
            BearingNudgeMaxSteps = _bearingNudgeMaxSteps,
            Sink = _sink,
        };
    }

    private void ResetToSource()
    {
        CasinoPlanetLampLayout.Settings defaults = CasinoPlanetLampLayout.Settings.Default;
        _buildInnerLoop = defaults.BuildInnerLoop;
        _buildOuterLoop = defaults.BuildOuterLoop;
        _side = defaults.Side;
        _facing = defaults.Facing;
        _spacing = defaults.Spacing;
        _edgeMargin = defaults.EdgeMargin;
        _clearRun = defaults.ClearRun;
        _searchLimit = defaults.SearchLimit;
        _bearingNudgeStep = defaults.BearingNudgeStep;
        _bearingNudgeMaxSteps = defaults.BearingNudgeMaxSteps;
        _sink = defaults.Sink;
    }

    private void Apply()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            Debug.LogWarning("[CasinoPlanetLampAdjustWindow] Play Mode 中は置き直せません。");
            return;
        }

        int undoGroup = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("カジノ惑星 街灯位置調整");

        CasinoPlanetLampLayout.Report report =
            CasinoPlanetLampLayout.Rebuild(BuildSettings());

        Undo.CollapseUndoOperations(undoGroup);

        _hasReport = true;
        _reportText = report.ToString();
        EditorSceneManager.MarkSceneDirty(
            UnityEngine.SceneManagement.SceneManager.GetActiveScene());
        SceneView.RepaintAll();
    }

    /// <summary>
    /// 現在の値を CasinoPlanetLampLayout.cs の &lt;LampTuning&gt; ブロックへ書き戻す。
    /// ブロックごと差し替えるので、行の順序や書式は必ずこのメソッドが決める形になる。
    /// </summary>
    private void WriteBackToSource()
    {
        string fullPath = Path.GetFullPath(LayoutSourcePath);
        if (!File.Exists(fullPath))
        {
            Debug.LogError($"[CasinoPlanetLampAdjustWindow] ソースが見つかりません: {LayoutSourcePath}");
            return;
        }

        string source = File.ReadAllText(fullPath);
        int begin = source.IndexOf(TuningBeginMarker, System.StringComparison.Ordinal);
        int end = source.IndexOf(TuningEndMarker, System.StringComparison.Ordinal);
        if (begin < 0 || end < 0 || end < begin)
        {
            Debug.LogError(
                "[CasinoPlanetLampAdjustWindow] <LampTuning> ブロックが見つかりません。"
                + "マーカーコメントを消していないか確認してください。");
            return;
        }

        var block = new StringBuilder();
        block.AppendLine(TuningBeginMarker);
        block.AppendLine("    // このブロックは街灯位置調整ウィンドウが自動で書き換える。マーカー行は消さないこと。");
        block.AppendLine($"    private const bool DefaultBuildInnerLoop = {(_buildInnerLoop ? "true" : "false")};");
        block.AppendLine($"    private const bool DefaultBuildOuterLoop = {(_buildOuterLoop ? "true" : "false")};");
        block.AppendLine($"    private const int DefaultSide = {(int)_side};");
        block.AppendLine($"    private const int DefaultFacing = {(int)_facing};");
        block.AppendLine($"    private const float DefaultSpacing = {Literal(_spacing)};");
        block.AppendLine($"    private const float DefaultEdgeMargin = {Literal(_edgeMargin)};");
        block.AppendLine($"    private const float DefaultClearRun = {Literal(_clearRun)};");
        block.AppendLine($"    private const float DefaultSearchLimit = {Literal(_searchLimit)};");
        block.AppendLine($"    private const float DefaultBearingNudgeStep = {Literal(_bearingNudgeStep)};");
        block.AppendLine($"    private const int DefaultBearingNudgeMaxSteps = {_bearingNudgeMaxSteps};");
        block.AppendLine($"    private const float DefaultSink = {Literal(_sink)};");
        block.Append("    ");
        block.Append(TuningEndMarker);

        string updated = source.Substring(0, begin)
                       + block.ToString()
                       + source.Substring(end + TuningEndMarker.Length);

        File.WriteAllText(fullPath, updated);
        AssetDatabase.ImportAsset(LayoutSourcePath, ImportAssetOptions.ForceUpdate);
        Debug.Log(
            $"[CasinoPlanetLampAdjustWindow] {LayoutSourcePath} へ書き戻しました。"
            + "再コンパイル後、Build Area/1. MainPath でも同じ配置になります。");
    }

    /// <summary>
    /// float を C# のリテラルにする。ロケール依存で小数点が "," になるのを避ける。
    /// </summary>
    private static string Literal(float value)
    {
        return value.ToString("0.#####", CultureInfo.InvariantCulture) + "f";
    }
}

#endif

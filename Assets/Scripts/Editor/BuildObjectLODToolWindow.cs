using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using static BuildObjectLODApplier;
using static BuildObjectLODMaterialSimplifier;

// BuildObjectのLOD適用/更新/マテリアル簡略化を1つの画面から実行するための統合ツールウィンドウ。
// Apply LOD From Models / Update LOD Models / Simplify LOD Materials の3処理を、
// プレハブ単位(行ごと)または一括で実行できる。
class BuildObjectLODToolWindow : EditorWindow
{
    enum RowStatus
    {
        NotApplied,          // LODGroup未適用
        Applied,             // LODGroup適用済み(マテリアル未簡略化)
        MaterialsSimplified, // マテリアル簡略化済み
        NoMesh,              // MeshRenderer/参照元フォルダなし
        NoLodModel           // LOD1モデルが見つからない
    }

    class RowData
    {
        public string Path;
        public string Name;
        public RowStatus Status;
        public bool HasLod2Model;
        public string LastMessage;
    }

    List<RowData> _rows = new List<RowData>();
    bool _filterBySelection;
    bool _dryRun;
    LODFadeMode _fadeMode = LODFadeMode.CrossFade;
    float _fadeTransitionWidth = 0.2f;
    bool _animateCrossFading = true;
    // ドメインリロード(Ctrl+R)を跨いで入力値を保つ。既定値へ黙って戻ると、そのまま一括適用したときに全プレハブが壊れる。
    [SerializeField] float _lod1Distance = 25f;
    [SerializeField] float _lod2Distance = 50f;
    [SerializeField] float _cullDistance = 100f;
    [SerializeField] float _fovDegrees;
    [SerializeField] string _fovSource;
    string _thresholdInputError;
    string _lodDistanceScaleWarning;
    bool _scaleWarningDirty = true;
    Vector2 _scroll;

    [MenuItem("Tools/SpaceCasino/BuildObject/LOD Tool Window")]
    static void Open()
    {
        var window = GetWindow<BuildObjectLODToolWindow>("BuildObject LOD Tool");
        window.RefreshRows();
    }

    void OnEnable()
    {
        // Open() で設定すると、既にドッキング済みのウィンドウには反映されない。
        minSize = new Vector2(900, 360);

        // 初回だけ自動取得する。毎回上書きすると、リロードのたびにユーザーが入れたFOVが消える。
        if (_fovDegrees <= 0f)
            _fovDegrees = ResolveDefaultFov(out _fovSource);

        RefreshRows();
    }

    // 距離→しきい値の換算に使う垂直FOVの初期値。
    // ⚠️ Camera.fieldOfView のシリアライズ値は権威ではない。HorizontalFOVFitter が実行時に
    //    fieldOfViewDegree(既定は水平画角)とアスペクト比から毎フレーム上書きするため、
    //    シーンに保存されている値は「最後にfitされた残骸」でしかない。
    static float ResolveDefaultFov(out string source)
    {
        var fitter = Object.FindAnyObjectByType<HorizontalFOVFitter>(FindObjectsInactive.Include);
        if (fitter != null && fitter.fieldOfViewDegree > 0f)
        {
            using (var serialized = new SerializedObject(fitter))
            {
                SerializedProperty modeProperty = serialized.FindProperty("fovMode");
                bool isHorizontal = modeProperty != null && modeProperty.enumValueIndex == 1;

                if (isHorizontal)
                {
                    float vertical = 2f * Mathf.Rad2Deg * Mathf.Atan(
                        Mathf.Tan(fitter.fieldOfViewDegree * 0.5f * Mathf.Deg2Rad) / ReferenceAspect);
                    source = $"HorizontalFOVFitter 水平{fitter.fieldOfViewDegree:0.#}° を {ReferenceAspectLabel} で垂直換算";
                    return vertical;
                }

                source = $"HorizontalFOVFitter 垂直{fitter.fieldOfViewDegree:0.#}°";
                return fitter.fieldOfViewDegree;
            }
        }

        // タグ付きのメインカメラだけを見る。任意のカメラを拾うと画角35°のサブカメラを引いて換算が倍近くずれる。
        Camera camera = Camera.main;
        if (camera != null)
        {
            source = $"Camera.main({camera.name}) 垂直{camera.fieldOfView:0.#}°";
            return camera.fieldOfView;
        }

        source = "シーンから取得できず既定値60°";
        return 60f;
    }

    // BuildObjectBrgRenderer.m_LodDistanceScale は距離換算で1を前提にしているため、
    // 1以外だと入力した距離と実際の切り替え距離がずれる。OnGUIで毎回探すと重いのでスキャン時に1度だけ調べる。
    static string ResolveLodDistanceScaleWarning()
    {
        var renderer = Object.FindAnyObjectByType<SpaceCasino.PlanetEnvironment.BuildObjectBrgRenderer>(FindObjectsInactive.Include);
        if (renderer == null)
        {
            // 見つからないことと「1だった」ことは別。開いていないシーンの値は確認できない。
            return "BuildObjectBrgRenderer が開いているシーンに見つからないため、m_LodDistanceScale を確認できていません。";
        }

        using (var serialized = new SerializedObject(renderer))
        {
            SerializedProperty property = serialized.FindProperty("m_LodDistanceScale");
            if (property == null)
            {
                Debug.LogWarning("[BuildObjectLODTool] BuildObjectBrgRenderer に m_LodDistanceScale が見つかりません。フィールド名が変わった可能性があります。");
                return "m_LodDistanceScale を読み取れませんでした(フィールド名が変わった可能性があります)。";
            }

            float scale = property.floatValue;
            if (Mathf.Approximately(scale, 1f)) return null;

            return $"BuildObjectBrgRenderer.m_LodDistanceScale が {scale:0.###} です。換算は1を前提にしているため、" +
                   $"実行時の実際の切り替え距離は入力値の {scale:0.###} 倍になります。";
        }
    }

    void OnSelectionChange()
    {
        if (_filterBySelection)
        {
            RefreshRows();
            Repaint();
        }
    }

    void RefreshRows()
    {
        IEnumerable<string> paths;

        if (_filterBySelection && Selection.assetGUIDs.Length > 0)
        {
            paths = Selection.assetGUIDs
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(p => p.StartsWith(TargetRoot) && p.EndsWith(".prefab"));
        }
        else
        {
            paths = AssetDatabase.FindAssets("t:Prefab", new[] { TargetRoot })
                .Select(AssetDatabase.GUIDToAssetPath);
        }

        _rows = paths.Select(BuildRow).OrderBy(r => r.Name).ToList();

        // ここで直接代入すると、OnGUI中の再スキャンでHelpBoxの個数がLayoutパスとRepaintパスで食い違う。
        _scaleWarningDirty = true;
    }

    static RowData BuildRow(string path)
    {
        var row = new RowData { Path = path, Name = Path.GetFileNameWithoutExtension(path) };
        GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (asset == null)
        {
            row.Status = RowStatus.NoMesh;
            return row;
        }

        LODGroup lodGroup = asset.GetComponentInChildren<LODGroup>(true);
        if (lodGroup != null)
        {
            row.Status = IsMaterialsSimplified(asset) ? RowStatus.MaterialsSimplified : RowStatus.Applied;
            row.HasLod2Model = lodGroup.GetLODs().Length >= 3;
            return row;
        }

        Renderer[] meshRenderers = CollectMeshRenderers(asset);
        if (meshRenderers.Length == 0)
        {
            row.Status = RowStatus.NoMesh;
            return row;
        }

        string sourceFolder = FindSourceFolder(asset);
        if (sourceFolder == null || FindLodModel(sourceFolder, "LOD1") == null)
        {
            row.Status = RowStatus.NoLodModel;
            return row;
        }

        row.HasLod2Model = FindLodModel(sourceFolder, "LOD2") != null;
        row.Status = RowStatus.NotApplied;
        return row;
    }

    void OnGUI()
    {
        // Layoutパスでだけ解決する。他のパスで先に消費すると、直前のLayoutとHelpBoxの個数が食い違う。
        if (_scaleWarningDirty && Event.current.type == EventType.Layout)
        {
            _lodDistanceScaleWarning = ResolveLodDistanceScaleWarning();
            _scaleWarningDirty = false;
        }

        DrawToolbar();
        DrawFadeToolbar();
        DrawThresholdToolbar();
        EditorGUILayout.Space();
        DrawList();
    }

    void DrawToolbar()
    {
        using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
        {
            if (GUILayout.Button("再スキャン", EditorStyles.toolbarButton, GUILayout.Width(80)))
                RefreshRows();

            bool newFilter = GUILayout.Toggle(_filterBySelection, "Project選択で絞り込み", EditorStyles.toolbarButton, GUILayout.Width(160));
            if (newFilter != _filterBySelection)
            {
                _filterBySelection = newFilter;
                RefreshRows();
            }

            _dryRun = GUILayout.Toggle(_dryRun, "Dry Run(プレビューのみ)", EditorStyles.toolbarButton, GUILayout.Width(160));

            GUILayout.FlexibleSpace();

            if (GUILayout.Button("一覧内 Apply", EditorStyles.toolbarButton, GUILayout.Width(90)))
                RunBatch(row => row.Status == RowStatus.NotApplied, RunApply);

            if (GUILayout.Button("一覧内 Update", EditorStyles.toolbarButton, GUILayout.Width(90)))
                RunBatch(row => row.Status == RowStatus.Applied || row.Status == RowStatus.MaterialsSimplified, RunUpdate);

            if (GUILayout.Button("一覧内 Simplify", EditorStyles.toolbarButton, GUILayout.Width(90)))
                RunBatch(row => row.Status == RowStatus.Applied, RunSimplify);
        }
    }

    void DrawFadeToolbar()
    {
        using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
        {
            EditorGUILayout.LabelField("Fade一括設定:", GUILayout.Width(90));

            _fadeMode = (LODFadeMode)EditorGUILayout.EnumPopup(_fadeMode, EditorStyles.toolbarPopup, GUILayout.Width(100));

            EditorGUILayout.LabelField("遷移幅", GUILayout.Width(40));
            _fadeTransitionWidth = EditorGUILayout.Slider(_fadeTransitionWidth, 0f, 1f, GUILayout.Width(120));

            using (new EditorGUI.DisabledScope(_fadeMode != LODFadeMode.CrossFade))
            {
                _animateCrossFading = GUILayout.Toggle(_animateCrossFading, "Animate CrossFading", EditorStyles.toolbarButton, GUILayout.Width(150));
            }

            GUILayout.FlexibleSpace();

            if (GUILayout.Button("一覧内 Fade設定", EditorStyles.toolbarButton, GUILayout.Width(110)))
                RunBatch(row => row.Status == RowStatus.Applied || row.Status == RowStatus.MaterialsSimplified, RunFade);
        }
    }

    void DrawThresholdToolbar()
    {
        _thresholdInputError = ValidateThresholdDistances(_lod1Distance, _lod2Distance, _cullDistance, _fovDegrees);

        // GUILayout.Label を使う。EditorGUILayout.LabelField は PrefixLabel を通るため、
        // Width より長い文字列がクリップされず隣のフィールドに重なって描画される。
        using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
        {
            GUILayout.Label("距離しきい値:", GUILayout.Width(80));

            GUILayout.Label("LOD1切替", GUILayout.Width(60));
            _lod1Distance = EditorGUILayout.FloatField(_lod1Distance, EditorStyles.toolbarTextField, GUILayout.Width(50));
            GUILayout.Label("m", GUILayout.Width(14));

            GUILayout.Label("LOD2切替", GUILayout.Width(60));
            _lod2Distance = EditorGUILayout.FloatField(_lod2Distance, EditorStyles.toolbarTextField, GUILayout.Width(50));
            GUILayout.Label("m", GUILayout.Width(14));

            GUILayout.Label("消滅", GUILayout.Width(32));
            _cullDistance = EditorGUILayout.FloatField(_cullDistance, EditorStyles.toolbarTextField, GUILayout.Width(50));
            GUILayout.Label("m", GUILayout.Width(14));

            GUILayout.Label("垂直FOV", GUILayout.Width(52));
            EditorGUI.BeginChangeCheck();
            _fovDegrees = EditorGUILayout.FloatField(_fovDegrees, EditorStyles.toolbarTextField, GUILayout.Width(45));

            // 取得元の表示を残したまま手入力されると、換算の前提について嘘をつくことになる。
            if (EditorGUI.EndChangeCheck())
                _fovSource = "手入力";

            if (GUILayout.Button("再取得", EditorStyles.toolbarButton, GUILayout.Width(50)))
                _fovDegrees = ResolveDefaultFov(out _fovSource);

            GUILayout.FlexibleSpace();

            using (new EditorGUI.DisabledScope(_thresholdInputError != null))
            {
                if (GUILayout.Button("一覧内 しきい値適用", EditorStyles.toolbarButton, GUILayout.Width(130)))
                    RunThresholdBatch();
            }
        }

        if (!string.IsNullOrEmpty(_fovSource))
            EditorGUILayout.LabelField($"FOVの取得元: {_fovSource}", EditorStyles.miniLabel);

        if (_thresholdInputError != null)
            EditorGUILayout.HelpBox(_thresholdInputError, MessageType.Error);

        if (_lodDistanceScaleWarning != null)
            EditorGUILayout.HelpBox(_lodDistanceScaleWarning, MessageType.Warning);

        EditorGUILayout.HelpBox(
            $"入力した距離は lodBias=1(カメラを最も寄せた状態)・アスペクト{ReferenceAspectLabel}・" +
            "設置スケール=プレハブ既定 を基準に換算します。次の場合は実際の切り替え距離がずれます。\n" +
            "・カメラを引くと CameraManager が lodBias を MaxLodBias(既定4)まで上げ、概観モードでは 1000 になります(LODは事実上無効)。\n" +
            "・実行時の垂直FOVは HorizontalFOVFitter が水平画角とプレイヤーの解像度比から再計算するため、アスペクトが違うと切り替え距離も変わります。\n" +
            "・BRGは地平線由来の間引きでも消すので、消滅距離は上限であって保証ではありません(m_MaxDeathDistance 既定400mを超える指定は成立しません)。\n" +
            "・設置インスタンスを別スケールで置いた場合、その倍率だけ距離がずれます。\n" +
            "LOD2を持たない2段プレハブでは LOD2切替 の入力は使われず、消滅 の距離が2段目に入ります。",
            MessageType.Info);
    }

    void DrawList()
    {
        _scroll = EditorGUILayout.BeginScrollView(_scroll);

        foreach (var row in _rows)
        {
            using (new EditorGUILayout.VerticalScope("box"))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    string displayName = row.Name;
                    bool warnMissingLod2 = !row.HasLod2Model &&
                        (row.Status == RowStatus.NotApplied || row.Status == RowStatus.Applied || row.Status == RowStatus.MaterialsSimplified);
                    if (warnMissingLod2)
                        displayName += " (LOD2欠)";

                    EditorGUILayout.LabelField(displayName, GUILayout.Width(220));
                    EditorGUILayout.LabelField(StatusLabel(row.Status), GUILayout.Width(220));

                    using (new EditorGUI.DisabledScope(row.Status != RowStatus.NotApplied))
                    {
                        if (GUILayout.Button("Apply", GUILayout.Width(70)))
                            RunApply(row);
                    }

                    using (new EditorGUI.DisabledScope(row.Status != RowStatus.Applied && row.Status != RowStatus.MaterialsSimplified))
                    {
                        if (GUILayout.Button("Update", GUILayout.Width(70)))
                            RunUpdate(row);
                    }

                    using (new EditorGUI.DisabledScope(row.Status != RowStatus.Applied))
                    {
                        if (GUILayout.Button("Simplify", GUILayout.Width(70)))
                            RunSimplify(row);
                    }

                    using (new EditorGUI.DisabledScope(row.Status != RowStatus.Applied && row.Status != RowStatus.MaterialsSimplified))
                    {
                        if (GUILayout.Button("Fade設定", GUILayout.Width(70)))
                            RunFade(row);
                    }

                    using (new EditorGUI.DisabledScope(
                        (row.Status != RowStatus.Applied && row.Status != RowStatus.MaterialsSimplified) || _thresholdInputError != null))
                    {
                        if (GUILayout.Button("しきい値", GUILayout.Width(70)))
                            RunThreshold(row);
                    }

                    if (GUILayout.Button("選択", GUILayout.Width(50)))
                        Selection.activeObject = AssetDatabase.LoadAssetAtPath<GameObject>(row.Path);
                }

                if (!string.IsNullOrEmpty(row.LastMessage))
                    EditorGUILayout.HelpBox(row.LastMessage, MessageType.Info);
            }
        }

        EditorGUILayout.EndScrollView();
    }

    static string StatusLabel(RowStatus status)
    {
        switch (status)
        {
            case RowStatus.NotApplied: return "未適用";
            case RowStatus.Applied: return "適用済み(マテリアル未簡略化)";
            case RowStatus.MaterialsSimplified: return "マテリアル簡略化済み";
            case RowStatus.NoMesh: return "MeshRenderer/参照元フォルダなし";
            case RowStatus.NoLodModel: return "LOD1モデルなし";
            default: return status.ToString();
        }
    }

    void RunApply(RowData row)
    {
        var result = ApplyLodToPrefab(row.Path, _dryRun);
        row.LastMessage = result.Message;
        Debug.Log($"[BuildObjectLODTool] {row.Path} : {result.Message}");
        if (!_dryRun) RefreshRow(row);
    }

    void RunUpdate(RowData row)
    {
        var result = UpdateLodToPrefab(row.Path, _dryRun);
        row.LastMessage = result.Message;
        Debug.Log($"[BuildObjectLODTool] {row.Path} : {result.Message}");
        if (!_dryRun) RefreshRow(row);
    }

    void RunSimplify(RowData row)
    {
        var results = SimplifyMaterialsForPrefabs(new[] { row.Path }, _dryRun);
        var result = results.FirstOrDefault();
        row.LastMessage = result.Message;
        Debug.Log($"[BuildObjectLODTool] {row.Path} : {result.Message}");
        if (!_dryRun) RefreshRow(row);
    }

    void RunFade(RowData row)
    {
        var result = SetFadeToPrefab(row.Path, _fadeMode, _fadeTransitionWidth, _animateCrossFading, _dryRun);
        row.LastMessage = result.Message;
        Debug.Log($"[BuildObjectLODTool] {row.Path} : {result.Message}");
    }

    LodThresholdResult RunThreshold(RowData row)
    {
        LodThresholdResult result;
        try
        {
            result = SetThresholdsByDistanceToPrefab(row.Path, _lod1Distance, _lod2Distance, _cullDistance, _fovDegrees, _dryRun);
        }
        catch (ExitGUIException)
        {
            // IMGUIの制御用例外。握り潰すとGUIの状態が壊れるので素通しする。
            throw;
        }
        catch (System.Exception e)
        {
            // 1件の失敗で一括処理が中断すると、どこまで書き換わったのか分からなくなる。
            result = new LodThresholdResult(row.Path, LodThresholdOutcome.Failed, $"例外が発生しました: {e.Message}");
            Debug.LogException(e);
        }

        row.LastMessage = result.Message;
        Debug.Log($"[BuildObjectLODTool] {row.Path} : {result.Message}");
        return result;
    }

    // 一括適用。取り消せない破壊的な書き込みなので、件数と設定値を出して確認を取る。
    void RunThresholdBatch()
    {
        var targets = _rows
            .Where(row => row.Status == RowStatus.Applied || row.Status == RowStatus.MaterialsSimplified)
            .ToList();

        if (targets.Count == 0)
        {
            Debug.Log("[BuildObjectLODTool] しきい値適用の対象がありません");
            return;
        }

        if (!_dryRun && !EditorUtility.DisplayDialog(
                "LODしきい値の一括適用",
                $"{targets.Count}個のプレハブのLODしきい値を書き換えます。\n\n" +
                $"LOD1切替 {_lod1Distance:0.##}m / LOD2切替 {_lod2Distance:0.##}m / 消滅 {_cullDistance:0.##}m / 垂直FOV {_fovDegrees:0.#}°\n\n" +
                "この操作はUndoできません。",
                "実行する", "やめる"))
            return;

        var results = new List<LodThresholdResult>();
        try
        {
            for (int i = 0; i < targets.Count; i++)
            {
                RowData row = targets[i];
                if (EditorUtility.DisplayCancelableProgressBar(
                        "LODしきい値の一括適用", $"{row.Name} ({i + 1}/{targets.Count})", (float)i / targets.Count))
                {
                    Debug.LogWarning($"[BuildObjectLODTool] 中断しました({i}/{targets.Count}件を処理済み)");
                    break;
                }

                results.Add(RunThreshold(row));
            }
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }

        LogThresholdResults(results, _dryRun);
    }

    void RunBatch(System.Func<RowData, bool> predicate, System.Action<RowData> action)
    {
        foreach (var row in _rows.Where(predicate).ToList())
            action(row);
    }

    void RefreshRow(RowData row)
    {
        RowData updated = BuildRow(row.Path);
        updated.LastMessage = row.LastMessage;
        int index = _rows.IndexOf(row);
        if (index >= 0) _rows[index] = updated;
    }
}

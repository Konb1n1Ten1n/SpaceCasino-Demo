#if UNITY_EDITOR

using System;
using System.Collections.Generic;
using SpaceCasino.PlanetEnvironment.HomePlanet;
using UnityEditor;
using UnityEngine;

/// <summary>
/// ホーム惑星の手続き地形を Editor 上で生成・比較するための開発者専用ウィンドウ。
/// セーブデータ・PlanetCtrl・既存シーンには一切触れない。
/// </summary>
public sealed class HomePlanetTerrainPreviewWindow : EditorWindow
{
    private const string PreviewRootName = "__HomePlanetPreview";
    private const string ProfileFolder = "Assets/SOdata/Environment";
    private const string ProfilePath = ProfileFolder + "/HomePlanetTerrainProfile.asset";
    private const string DebugShaderName = "SpaceCasino/HomePlanetDebugVertexColor";
    private const string LakeWaterShaderName = "SpaceCasino/HomePlanetLakeWater";
    private const int BatchCount = 12;

    private sealed class PreviewEntry
    {
        public uint Seed;
        public HomePlanetTerrainResult Result;
    }

    private HomePlanetTerrainProfileSO _profile;
    private Editor _profileEditor;
    private uint _seed = 1u;
    private HomePlanetDebugColorMode _colorMode = HomePlanetDebugColorMode.高度;
    private Vector2 _scroll;
    private readonly List<PreviewEntry> _entries = new List<PreviewEntry>();

    [MenuItem("Window/SpaceCasino/ホーム惑星 地形プレビュー")]
    private static void Open()
    {
        GetWindow<HomePlanetTerrainPreviewWindow>("ホーム惑星 地形プレビュー");
    }

    private void OnEnable()
    {
        EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
        _profile = AssetDatabase.LoadAssetAtPath<HomePlanetTerrainProfileSO>(ProfilePath);
        RecreateProfileEditor();
    }

    private void OnDisable()
    {
        EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
    }

    private void OnGUI()
    {
        _scroll = EditorGUILayout.BeginScrollView(_scroll);
        EditorGUILayout.LabelField("生成設定", EditorStyles.boldLabel);
        EditorGUI.BeginChangeCheck();
        HomePlanetTerrainProfileSO selected = (HomePlanetTerrainProfileSO)EditorGUILayout.ObjectField(
            "プロファイル", _profile, typeof(HomePlanetTerrainProfileSO), false);
        if (EditorGUI.EndChangeCheck())
        {
            _profile = selected;
            RecreateProfileEditor();
        }

        if (_profile == null && GUILayout.Button("新規作成"))
        {
            CreateDefaultProfile();
        }

        if (!HasDirectionalLight())
        {
            EditorGUILayout.HelpBox(
                "シーンに Directional Light がありません。頂点カラーの起伏表示が正しく見えない可能性があります。",
                MessageType.Warning);
        }

        EditorGUILayout.Space();
        long seedInput = EditorGUILayout.LongField("シード", _seed);
        _seed = (uint)Math.Max(0L, Math.Min(uint.MaxValue, seedInput));
        if (GUILayout.Button("ランダムシード"))
        {
            _seed = unchecked((uint)UnityEngine.Random.Range(int.MinValue, int.MaxValue));
        }

        using (new EditorGUI.DisabledScope(_profile == null))
        {
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("1個生成")) GeneratePreview(1);
            if (GUILayout.Button("12個一括生成")) GeneratePreview(BatchCount);
            EditorGUILayout.EndHorizontal();
        }

        if (GUILayout.Button("プレビューを削除")) ClearPreview();

        EditorGUI.BeginChangeCheck();
        HomePlanetDebugColorMode newMode = (HomePlanetDebugColorMode)EditorGUILayout.EnumPopup(
            "表示モード", _colorMode);
        if (EditorGUI.EndChangeCheck())
        {
            _colorMode = newMode;
            ApplyColorMode();
        }

        DrawLakeFillRatio();
        if (_profile != null && !_profile.EnableWaterSystem
            && _colorMode == HomePlanetDebugColorMode.水系)
        {
            EditorGUILayout.HelpBox(
                "水系が無効なため、水系表示では高度カラーを表示します。",
                MessageType.Info);
        }

        DrawStatistics();

        if (_profileEditor != null)
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("プロファイル設定", EditorStyles.boldLabel);
            _profileEditor.OnInspectorGUI();
        }
        EditorGUILayout.EndScrollView();
    }

    private void OnDestroy()
    {
        ClearPreview();
        if (_profileEditor != null)
        {
            DestroyImmediate(_profileEditor);
            _profileEditor = null;
        }
    }

    private void OnPlayModeStateChanged(PlayModeStateChange state)
    {
        if (state == PlayModeStateChange.ExitingEditMode)
        {
            ClearPreview();
        }
    }

    private void GeneratePreview(int count)
    {
        ClearPreview();
        Shader shader = Shader.Find(DebugShaderName);
        if (shader == null)
        {
            Debug.LogError("ホーム惑星のデバッグ表示シェーダーが見つかりません。");
            return;
        }

        GameObject root = GetOrCreatePreviewRoot();
        float spacing = _profile.BaseRadius * 2.6f;
        try
        {
            for (int i = 0; i < count; i++)
            {
                EditorUtility.DisplayProgressBar(
                    "ホーム惑星 地形生成", $"{i + 1} / {count} を生成中", (float)i / count);
                uint currentSeed = _seed + (uint)i;
                HomePlanetTerrainResult result = HomePlanetTerrainGenerator.Generate(currentSeed, _profile);
                if (result == null) continue;

                GameObject preview = new GameObject($"HomePlanet_{currentSeed}");
                preview.hideFlags = HideFlags.DontSave;
                preview.transform.SetParent(root.transform, false);
                if (count > 1)
                {
                    int column = i % 4;
                    int row = i / 4;
                    preview.transform.localPosition = new Vector3(
                        (column - 1.5f) * spacing, 0f, (row - 1f) * spacing);
                }

                MeshFilter filter = preview.AddComponent<MeshFilter>();
                MeshRenderer renderer = preview.AddComponent<MeshRenderer>();
                Material material = new Material(shader)
                {
                    name = $"ホーム惑星プレビュー_{currentSeed}",
                    hideFlags = HideFlags.DontSave,
                };
                result.Mesh.hideFlags = HideFlags.DontSave;
                filter.sharedMesh = result.Mesh;
                renderer.sharedMaterial = material;

                if (result.LakeSurfaceMesh != null)
                {
                    Shader lakeShader = Shader.Find(LakeWaterShaderName);
                    if (lakeShader == null)
                    {
                        Debug.LogError("ホーム惑星の湖水面シェーダーが見つかりません。");
                        DestroyImmediate(result.LakeSurfaceMesh);
                        result.LakeSurfaceMesh = null;
                    }
                    else
                    {
                        GameObject lakeSurface = new GameObject("LakeSurface");
                        lakeSurface.hideFlags = HideFlags.DontSave;
                        lakeSurface.transform.SetParent(preview.transform, false);
                        MeshFilter lakeFilter = lakeSurface.AddComponent<MeshFilter>();
                        MeshRenderer lakeRenderer = lakeSurface.AddComponent<MeshRenderer>();
                        Material lakeMaterial = new Material(lakeShader)
                        {
                            name = $"ホーム惑星湖水面_{currentSeed}",
                            hideFlags = HideFlags.DontSave,
                        };
                        result.LakeSurfaceMesh.hideFlags = HideFlags.DontSave;
                        lakeFilter.sharedMesh = result.LakeSurfaceMesh;
                        lakeRenderer.sharedMaterial = lakeMaterial;
                    }
                }
                _entries.Add(new PreviewEntry { Seed = currentSeed, Result = result });
            }
            ApplyColorMode();
            SceneView.RepaintAll();
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }
    }

    private void ApplyColorMode()
    {
        for (int i = 0; i < _entries.Count; i++)
        {
            HomePlanetTerrainResult result = _entries[i].Result;
            if (result?.Mesh == null) continue;
            switch (_colorMode)
            {
                case HomePlanetDebugColorMode.高度:
                    result.Mesh.colors = result.ColorsByElevation;
                    break;
                case HomePlanetDebugColorMode.傾斜:
                    result.Mesh.colors = result.ColorsBySlope;
                    break;
                case HomePlanetDebugColorMode.侵食量:
                    result.Mesh.colors = result.ColorsByErosion;
                    break;
                case HomePlanetDebugColorMode.水系:
                    result.Mesh.colors = _profile != null && _profile.EnableWaterSystem
                        ? result.ColorsByWater
                        : result.ColorsByElevation;
                    break;
                default:
                    Color[] white = new Color[result.Mesh.vertexCount];
                    for (int vertex = 0; vertex < white.Length; vertex++) white[vertex] = Color.white;
                    result.Mesh.colors = white;
                    break;
            }
        }
        SceneView.RepaintAll();
    }

    private void DrawStatistics()
    {
        if (_entries.Count == 0) return;
        EditorGUILayout.Space();
        EditorGUILayout.LabelField("生成統計", EditorStyles.boldLabel);
        EditorGUILayout.LabelField(
            "Seed      頂点      三角形    間隔(m)  標高差(m) 平坦地(%)  ノイズ/侵食/水系/メッシュ/合計(ms)",
            EditorStyles.miniBoldLabel);
        for (int i = 0; i < _entries.Count; i++)
        {
            PreviewEntry entry = _entries[i];
            HomePlanetTerrainStats stats = entry.Result.Stats;
            string waterMilliseconds = _profile != null && _profile.EnableWaterSystem
                ? stats.WaterMilliseconds.ToString("F1")
                : "-";
            EditorGUILayout.LabelField(
                $"{entry.Seed,-10} {stats.VertexCount,-9:N0} {stats.TriangleCount,-9:N0} " +
                $"{stats.AverageVertexSpacing,7:F3}  {stats.MaxElevation - stats.MinElevation,8:F3} " +
                $"{stats.FlatAreaRatio * 100f,8:F2}  " +
                $"{stats.NoiseMilliseconds:F1} / {stats.ErosionMilliseconds:F1} / " +
                $"{waterMilliseconds} / {stats.MeshMilliseconds:F1} / {stats.TotalMilliseconds:F1}");

            if (_profile != null && _profile.EnableWaterSystem)
            {
                EditorGUILayout.LabelField(
                    $"    川セル数: {stats.RiverCellCount:N0}  湖の数: {stats.LakeCount:N0}  " +
                    $"水面比率: {stats.WaterAreaRatio * 100f:F2}%  " +
                    $"最大湖の直径: {stats.LargestLakeDiameter:F2}m");
            }
            else
            {
                EditorGUILayout.LabelField(
                    "    川セル数: -  湖の数: -  水面比率: -  最大湖の直径: -  水系(ms): -");
            }
        }
    }

    private void DrawLakeFillRatio()
    {
        if (_profile == null) return;

        SerializedObject serializedProfile = new SerializedObject(_profile);
        serializedProfile.Update();
        SerializedProperty fillRatioProperty = serializedProfile.FindProperty("_lakeFillRatio");
        if (fillRatioProperty == null) return;

        EditorGUI.BeginChangeCheck();
        float fillRatio = EditorGUILayout.Slider(
            "湖の充填率", fillRatioProperty.floatValue, 0f, 1f);
        if (!EditorGUI.EndChangeCheck()) return;

        Undo.RecordObject(_profile, "湖の充填率を変更");
        fillRatioProperty.floatValue = fillRatio;
        serializedProfile.ApplyModifiedProperties();
        EditorUtility.SetDirty(_profile);

        int previewCount = _entries.Count;
        if (previewCount > 0) GeneratePreview(previewCount);
    }

    private void CreateDefaultProfile()
    {
        if (!AssetDatabase.IsValidFolder("Assets/SOdata"))
        {
            AssetDatabase.CreateFolder("Assets", "SOdata");
        }
        if (!AssetDatabase.IsValidFolder(ProfileFolder))
        {
            AssetDatabase.CreateFolder("Assets/SOdata", "Environment");
        }

        HomePlanetTerrainProfileSO existing =
            AssetDatabase.LoadAssetAtPath<HomePlanetTerrainProfileSO>(ProfilePath);
        if (existing != null)
        {
            _profile = existing;
        }
        else
        {
            _profile = CreateInstance<HomePlanetTerrainProfileSO>();
            AssetDatabase.CreateAsset(_profile, ProfilePath);
            AssetDatabase.SaveAssets();
        }
        RecreateProfileEditor();
        Selection.activeObject = _profile;
    }

    private void RecreateProfileEditor()
    {
        if (_profileEditor != null) DestroyImmediate(_profileEditor);
        _profileEditor = _profile != null ? Editor.CreateEditor(_profile) : null;
    }

    private static bool HasDirectionalLight()
    {
        Light[] lights = FindObjectsByType<Light>(FindObjectsSortMode.None);
        for (int i = 0; i < lights.Length; i++)
        {
            if (lights[i].type == LightType.Directional) return true;
        }
        return false;
    }

    private static GameObject GetOrCreatePreviewRoot()
    {
        GameObject root = GameObject.Find(PreviewRootName);
        if (root == null)
        {
            root = new GameObject(PreviewRootName);
            root.hideFlags = HideFlags.DontSave;
        }
        return root;
    }

    private void ClearPreview()
    {
        GameObject root = GameObject.Find(PreviewRootName);
        if (root != null)
        {
            MeshFilter[] filters = root.GetComponentsInChildren<MeshFilter>(true);
            for (int i = 0; i < filters.Length; i++)
            {
                if (filters[i].sharedMesh != null) DestroyImmediate(filters[i].sharedMesh);
            }

            MeshRenderer[] renderers = root.GetComponentsInChildren<MeshRenderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i].sharedMaterial != null) DestroyImmediate(renderers[i].sharedMaterial);
            }
            DestroyImmediate(root);
        }
        _entries.Clear();
        Repaint();
    }
}

#endif

#if UNITY_EDITOR

using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 全 BuildObjectData に緑化カテゴリを一括で割り当て、算出される緑化ポイントを一覧表示する開発者用ツール。
/// 何度実行しても同じ結果になるようにする。
/// </summary>
public sealed class GreenCategoryAssignment : EditorWindow
{
    private const string ConfigPath = "Assets/SOdata/Environment/GreenPointConfig.asset";

    /// <summary>アセットファイル名（拡張子なし）から緑化カテゴリへの対応表。</summary>
    private static readonly Dictionary<string, GreenCategory> CategoryTable =
        new Dictionary<string, GreenCategory>(StringComparer.Ordinal)
        {
            // 植生（係数2.0）
            ["BOD_GrassPatch_S"] = GreenCategory.Vegetation,
            ["BOD_GrassPatch_L"] = GreenCategory.Vegetation,
            ["BOD_Hedge_Straight_2m"] = GreenCategory.Vegetation,
            ["BOD_Hedge_Straight_4m"] = GreenCategory.Vegetation,
            ["BOD_Hedge_Corner"] = GreenCategory.Vegetation,
            ["BOD_Hedge_Arc"] = GreenCategory.Vegetation,
            ["BOD_Plant_Potted_A"] = GreenCategory.Vegetation,
            ["BOD_Plant_Potted_B"] = GreenCategory.Vegetation,
            ["BOD_Tree_Cone"] = GreenCategory.Vegetation,
            ["BOD_Tree_Sphere"] = GreenCategory.Vegetation,
            ["BOD_Tree_Palm"] = GreenCategory.Vegetation,

            // 自然物（係数1.5）
            ["BOD_CosmicTree"] = GreenCategory.Natural,
            ["BOD_FirTree"] = GreenCategory.Natural,
            ["BOD_Oak"] = GreenCategory.Natural,
            ["BOD_PlasmaFountain"] = GreenCategory.Natural,

            // 建材・地面（係数0.5）
            ["BOD_AluminumFence"] = GreenCategory.Structure,
            ["BOD_ConcreteBlockFence"] = GreenCategory.Structure,
            ["BOD_Ground Decal Asphalt"] = GreenCategory.Structure,
            ["BOD_Ground Decal Block"] = GreenCategory.Structure,
            ["BOD_Ground Decal Flooring"] = GreenCategory.Structure,
            ["BOD_Ground Decal Metal"] = GreenCategory.Structure,
            ["BOD_Ground Decal Projector"] = GreenCategory.Structure,
            ["BOD_Ground Decal Sand"] = GreenCategory.Structure,
            ["BOD_Ground Decal Snow"] = GreenCategory.Structure,

            // 一般家具・装飾（係数1.0）
            ["BOD_Bench"] = GreenCategory.Furniture,
            ["BOD_Vender"] = GreenCategory.Furniture,
            ["BOD_GalaxyVender"] = GreenCategory.Furniture,
            ["BOD_MeteorKitchnCar"] = GreenCategory.Furniture,
            ["BOD_Torii"] = GreenCategory.Furniture,
            ["BOD_Toriiexe"] = GreenCategory.Furniture,
            ["BOD_StreetLight"] = GreenCategory.Furniture,
            ["BOD_NeonStreetLight"] = GreenCategory.Furniture,
            ["BOD_CanvasEasel"] = GreenCategory.Furniture,
            ["BOD_CanvasEaselMuse"] = GreenCategory.Furniture,
            ["BOD_Clothes Rack"] = GreenCategory.Furniture,
            ["BOD_Guiter"] = GreenCategory.Furniture,
            ["BOD_ShootingStarSpeaker"] = GreenCategory.Furniture,
            ["BOD_Smallwritingdesk"] = GreenCategory.Furniture,
            ["BOD_SunLamp"] = GreenCategory.Furniture
        };

    private Vector2 _scrollPosition;
    private static string _log = "待機中";

    [MenuItem("Window/SpaceCasino/緑化カテゴリの一括割り当て")]
    private static void Open()
    {
        GetWindow<GreenCategoryAssignment>("緑化カテゴリの一括割り当て");
    }

    private void OnGUI()
    {
        EditorGUILayout.LabelField("緑化カテゴリ", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox(
            "全 BuildObjectData へ緑化カテゴリを書き込み、GreenPointConfig が無ければ作成する。",
            MessageType.Info);

        if (GUILayout.Button("割り当て・更新"))
        {
            Assign();
        }

        if (GUILayout.Button("算出結果をログ出力"))
        {
            LogCalculatedPoints();
        }

        _scrollPosition = EditorGUILayout.BeginScrollView(_scrollPosition);
        EditorGUILayout.LabelField(_log, EditorStyles.wordWrappedLabel);
        EditorGUILayout.EndScrollView();
    }

    /// <summary>GreenPointConfig を取得する。無ければ既定値で作成する。</summary>
    private static GreenPointConfigSO LoadOrCreateConfig()
    {
        GreenPointConfigSO config = AssetDatabase.LoadAssetAtPath<GreenPointConfigSO>(ConfigPath);
        if (config != null)
        {
            return config;
        }

        string folder = Path.GetDirectoryName(ConfigPath)?.Replace('\\', '/');
        if (!string.IsNullOrEmpty(folder) && !AssetDatabase.IsValidFolder(folder))
        {
            throw new InvalidOperationException($"保存先フォルダーがありません: {folder}");
        }

        config = CreateInstance<GreenPointConfigSO>();
        AssetDatabase.CreateAsset(config, ConfigPath);
        AssetDatabase.SaveAssets();
        Debug.Log($"[GreenCategoryAssignment] GreenPointConfig を作成しました: {ConfigPath}");
        return config;
    }

    private static void Assign()
    {
        try
        {
            LoadOrCreateConfig();

            string[] guids = AssetDatabase.FindAssets("t:BuildObjectData", new[] { "Assets/SOdata" });
            int assigned = 0;
            List<string> unknown = new List<string>();

            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                BuildObjectData data = AssetDatabase.LoadAssetAtPath<BuildObjectData>(path);
                if (data == null)
                {
                    continue;
                }

                string assetName = Path.GetFileNameWithoutExtension(path);
                if (!CategoryTable.TryGetValue(assetName, out GreenCategory category))
                {
                    unknown.Add(assetName);
                    category = GreenCategory.Furniture;
                }

                SerializedObject serialized = new SerializedObject(data);
                serialized.FindProperty("GreenPointCategory").enumValueIndex = (int)category;
                // 既存アセットは新フィールドを 0 で読み込むため、自動算出を表す -1 を明示的に書き込む
                serialized.FindProperty("GreenPointOverride").intValue = -1;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(data);
                assigned++;
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            _log = $"{assigned} 件へ緑化カテゴリを割り当てました。";
            if (unknown.Count > 0)
            {
                _log += $"\n対応表に無いため Furniture を割り当てたアセット: {string.Join(", ", unknown)}";
                Debug.LogWarning($"[GreenCategoryAssignment] 対応表に無いアセット {unknown.Count} 件: {string.Join(", ", unknown)}");
            }
            Debug.Log($"[GreenCategoryAssignment] {_log}");
        }
        catch (Exception exception)
        {
            _log = $"割り当てに失敗しました。{exception.Message}";
            Debug.LogError($"{_log}\n{exception}");
        }
    }

    private static void LogCalculatedPoints()
    {
        try
        {
            GreenPointConfigSO config = LoadOrCreateConfig();
            string[] guids = AssetDatabase.FindAssets("t:BuildObjectData", new[] { "Assets/SOdata" });
            List<string> lines = new List<string>(guids.Length);

            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                BuildObjectData data = AssetDatabase.LoadAssetAtPath<BuildObjectData>(path);
                if (data == null)
                {
                    continue;
                }

                lines.Add($"{Path.GetFileNameWithoutExtension(path),-32} " +
                          $"{data.GreenPointCategory,-10} 価格={data.Price,-5} " +
                          $"上書き={data.GreenPointOverride,-5} 緑化pt={config.CalculateGreenPoint(data)}");
            }

            lines.Sort(StringComparer.Ordinal);
            _log = string.Join("\n", lines);
            Debug.Log($"[GreenCategoryAssignment] 緑化ポイント算出結果\n{_log}");
        }
        catch (Exception exception)
        {
            _log = $"ログ出力に失敗しました。{exception.Message}";
            Debug.LogError($"{_log}\n{exception}");
        }
    }
}

#endif

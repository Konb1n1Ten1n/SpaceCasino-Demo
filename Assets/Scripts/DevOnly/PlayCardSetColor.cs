#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEditor;
using UnityEngine;

[CreateAssetMenu(fileName = "PlayCardSetColor", menuName = "Dev Only/PlayCardSetColor")]
public class PlayCardSetColor : ScriptableObject
{
    public Color TMPColor;
    List<GameObject> FoundCards = new List<GameObject>();

    const string TARGET_TAG = "PlayCardPrefab";

    public void FindCardPrefabs()
    {
        string folderPath = EditorUtility.OpenFolderPanel("検索するフォルダを選択してください", "Assets", "");

        if (string.IsNullOrEmpty(folderPath)) return;

        if (!folderPath.StartsWith(Application.dataPath))
        {
            Debug.LogError("エラー: プロジェクト内の Assets フォルダ以下のフォルダを選択してください。");
            return;
        }

        string[] prefabFiles = Directory.GetFiles(folderPath, "*.prefab", SearchOption.AllDirectories);

        FoundCards = new List<GameObject>();

        foreach (string absolutePath in prefabFiles)
        {
            string normalizedPath = absolutePath.Replace("\\", "/");

            string assetPath = "Assets" + normalizedPath.Substring(Application.dataPath.Length);

            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);

            if (prefab != null)
            {
                if (prefab.CompareTag(TARGET_TAG))
                {
                    FoundCards.Add(prefab);
                }
            }
        }

        // --- 結果の確認 ---
        Debug.Log($"検索完了: {FoundCards.Count} 個のタグ「{TARGET_TAG}」が付いたPrefabが見つかりました。");
    }

    public void SetColor()
    {
        foreach (var obj in FoundCards)
        {
            if (obj.transform.GetChild(0).TryGetComponent<TextMeshPro>(out var tmp))
            {
                tmp.color = TMPColor;
            }
        }
    }
}

[CustomEditor(typeof(PlayCardSetColor))]
public class PlayCardSetColorEditor : Editor
{
    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();
        PlayCardSetColor ctrl = (PlayCardSetColor)target;
        GUILayout.Space(10);
        if (GUILayout.Button("Find Prefab"))
        {
            ctrl.FindCardPrefabs();
        }
        if (GUILayout.Button("Set Color"))
        {
            ctrl.SetColor();
        }
    }
}
#endif
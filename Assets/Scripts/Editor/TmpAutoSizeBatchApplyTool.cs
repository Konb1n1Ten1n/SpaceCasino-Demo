#if UNITY_EDITOR

using TMPro;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 選択した階層以下の TextMeshProUGUI に AutoSize（フォントサイズ自動縮小）を一括適用するツール。
/// 多言語切替時のテキストはみ出し対策（デバッグチェックリスト 01-No.12）。
/// </summary>
public static class TmpAutoSizeBatchApplyTool
{
    const float MIN_FONT_SIZE_RATIO = 0.5f;
    const float MIN_FONT_SIZE_FLOOR = 8f;

    [MenuItem("Tools/SpaceCasino/選択階層のTMPにAutoSize一括適用")]
    static void ApplyToSelection()
    {
        if (Selection.gameObjects == null || Selection.gameObjects.Length == 0)
        {
            Debug.LogWarning("[TmpAutoSize] 適用先の GameObject をヒエラルキーで選択してから実行してください");
            return;
        }

        int applied = 0;
        int skipped = 0;

        foreach (GameObject root in Selection.gameObjects)
        {
            TextMeshProUGUI[] texts = root.GetComponentsInChildren<TextMeshProUGUI>(true);
            foreach (TextMeshProUGUI text in texts)
            {
                // 既に AutoSize 有効なものは既存調整を尊重してスキップ
                if (text.enableAutoSizing)
                {
                    skipped++;
                    continue;
                }

                // InputField / Dropdown 配下は挙動が乱れるためスキップ
                if (text.GetComponentInParent<TMP_InputField>(true) != null ||
                    text.GetComponentInParent<TMP_Dropdown>(true) != null)
                {
                    skipped++;
                    continue;
                }

                Undo.RecordObject(text, "Apply TMP AutoSize");
                float baseSize = text.fontSize;
                text.fontSizeMax = baseSize;
                text.fontSizeMin = Mathf.Max(MIN_FONT_SIZE_FLOOR, Mathf.Ceil(baseSize * MIN_FONT_SIZE_RATIO));
                text.enableAutoSizing = true;
                EditorUtility.SetDirty(text);
                applied++;
            }
        }

        Debug.Log($"[TmpAutoSize] 適用 {applied} 件 / スキップ {skipped} 件（選択ルート {Selection.gameObjects.Length} 個）");
    }
}

#endif

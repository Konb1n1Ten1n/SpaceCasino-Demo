using System;
using System.IO;
using SpaceCasino.UI.Minimap;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>水域マスクの陸地全体を囲む固定地図を設定する。地形や水域を再生成しない。</summary>
public static class MinimapGlobalMapSetup
{
    [MenuItem("Tools/SpaceCasino/Minimap/カジノの全体地図を設定")]
    public static void Apply()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
            throw new InvalidOperationException("Play Mode を停止してください。");
        var hud = UnityEngine.Object.FindFirstObjectByType<MinimapHud>(FindObjectsInactive.Include);
        if (hud == null || hud.gameObject.scene.path != "Assets/Scenes/HomeScene.unity")
            throw new InvalidOperationException("HomeScene を開いてください。");
        var serialized = new SerializedObject(hud);
        var bindings = serialized.FindProperty("m_Planets");
        for (int i = 0; i < bindings.arraySize; i++)
        {
            var binding = bindings.GetArrayElementAtIndex(i);
            var planet = binding.FindPropertyRelative("Planet").objectReferenceValue as PlanetCtrl;
            if (planet == null || planet.name != "PlanetCasino_Terrain") continue;
            var mask = binding.FindPropertyRelative("WaterMask").objectReferenceValue as Texture2D;
            if (mask == null) throw new InvalidOperationException("先にカジノの水域をベイクしてください。");
            var readable = new Texture2D(2, 2);
            try
            {
                if (!ImageConversion.LoadImage(readable, File.ReadAllBytes(AssetDatabase.GetAssetPath(mask))))
                    throw new InvalidOperationException("水域画像を読み込めません。");
                var basis = new MinimapBasis(Vector3.zero, Vector3.up, Vector3.forward,
                    MinimapProjectionMode.GlobalMercator);
                Vector2 min = Vector2.one * float.MaxValue, max = -min;
                int land = 0;
                for (int y = 0; y < readable.height; y++)
                for (int x = 0; x < readable.width; x++)
                {
                    if (readable.GetPixel(x, y).r > .5f) continue;
                    float longitude = ((x + .5f) / readable.width - .5f) * 2f * Mathf.PI;
                    float latitude = ((y + .5f) / readable.height - .5f) * Mathf.PI;
                    Vector3 direction = new Vector3(Mathf.Sin(longitude) * Mathf.Cos(latitude),
                        Mathf.Sin(latitude), Mathf.Cos(longitude) * Mathf.Cos(latitude));
                    if (!basis.TryProject(direction, out Vector2 point))
                        throw new InvalidOperationException("地図の極に陸地があります。投影軸を見直してください。");
                    min = Vector2.Min(min, point);
                    max = Vector2.Max(max, point);
                    land++;
                }
                if (land == 0) throw new InvalidOperationException("水域画像に陸地がありません。");
                Vector2 center = (min + max) * .5f;
                // 外枠とアイコン用に周囲15%の余白を確保。縦横同じ縮尺を保つ。
                float halfRange = Mathf.Max(max.x - min.x, max.y - min.y) * .5f / .85f;
                binding.FindPropertyRelative("GlobalMap").boolValue = true;
                binding.FindPropertyRelative("GlobalMapWindow").vector3Value =
                    new Vector3(center.x, center.y, halfRange);
                serialized.ApplyModifiedPropertiesWithoutUndo();
                EditorSceneManager.MarkSceneDirty(hud.gameObject.scene);
                EditorSceneManager.SaveScene(hud.gameObject.scene);
                return;
            }
            finally { UnityEngine.Object.DestroyImmediate(readable); }
        }
        throw new InvalidOperationException("カジノ惑星のミニマップ設定がありません。");
    }
}

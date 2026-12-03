using System;
using System.Linq;
using SpaceCasino.UI.Minimap;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>カジノの卓マーカーをエリアの代表地点へまとめる。地形の生成処理は変更しない。</summary>
public static class MinimapCasinoAreaSetup
{
    const string Art = "Assets/Textures/UI/Minimap/CasinoAreas/";
    const string IconSetPath = "Assets/SOdata/Minimap/MinimapIconSet_Casino.asset";
    const string MarkerRoot = "MinimapAreas";

    static readonly MinimapCategory[] Categories =
    {
        MinimapCategory.AreaDice, MinimapCategory.AreaCard, MinimapCategory.AreaRoulette,
        MinimapCategory.AreaSlot, MinimapCategory.AreaCentralPlaza, MinimapCategory.AreaGatePlaza,
        MinimapCategory.AreaWatchtower, MinimapCategory.AreaPortal
    };

    static readonly string[] Icons =
    {
        "dice-five-fill", "spade-fill", "roulette", "cherries-fill",
        "park-fill", "castle-turret-fill", "lighthouse-fill", "door-open-fill"
    };

    // 白いキャラクター表示と区別できる、エリアごとの単色。
    static readonly Color32[] AreaColors =
    {
        new Color32(255, 209, 102, 255), new Color32(114, 183, 255, 255),
        new Color32(255, 112, 120, 255), new Color32(255, 143, 212, 255),
        new Color32(147, 232, 133, 255), new Color32(196, 160, 255, 255),
        new Color32(103, 226, 215, 255), new Color32(255, 171, 115, 255)
    };

    [MenuItem("Tools/SpaceCasino/Minimap/カジノのエリアアイコンを設定")]
    public static void Apply()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
            throw new InvalidOperationException("Play Mode を停止してください。");

        Scene scene = SceneManager.GetActiveScene();
        if (scene.path != "Assets/Scenes/HomeScene.unity")
            throw new InvalidOperationException("HomeScene を開いてください。");
        var planetObject = HomeSceneHierarchy.FindRoot(scene, "PlanetCasino_Terrain");
        if (planetObject == null) throw new InvalidOperationException("カジノ惑星がありません。");
        Transform planet = planetObject.transform;
        Transform terrain = Require(planet, "mdl_CasinoPlanet_Terrain");
        Transform portal = Require(planet, "Environment/Portal/pfb_SM_Portal_Device");
        Transform fountain = Require(planet, "Environment/CentralHub/pfb_SM_Fountain_CentralHub");
        Transform slot0 = Require(planet, "CasinoTables/Slot_0");
        Transform slot1 = Require(planet, "CasinoTables/Slot_1");
        var iconSet = AssetDatabase.LoadAssetAtPath<MinimapIconSetSO>(IconSetPath);
        if (iconSet == null) throw new InvalidOperationException("カジノのアイコン定義がありません。");
        foreach (string icon in Icons)
            if (AssetDatabase.LoadAssetAtPath<Texture2D>(Art + icon + ".png") == null)
                throw new InvalidOperationException($"アイコンがありません: {icon}");

        // 床の Transform は惑星中心にあるため、エリア中心方向と実際の床 Collider から位置を取る。
        Physics.SyncTransforms();
        Vector3 slotDirection = ((slot0.position + slot1.position) * 0.5f - planet.position).normalized;
        Vector3[] positions =
        {
            Surface(planet, terrain, "ChinchiroCorner_Floor", Direction(planet, 56f, -90f)),
            Surface(planet, terrain, "CardDeck_Floor", Direction(planet, 55f, 0f)),
            Surface(planet, terrain, "RouletteRing_Floor", Direction(planet, 55f, 180f)),
            Surface(planet, terrain, "CentralHub", slotDirection),
            fountain.position,
            Surface(planet, terrain, "GatePlaza", Direction(planet, 68f, 90f)),
            Surface(planet, terrain, "EyeTower_Base", Direction(planet, 68f, 135f)),
            portal.position
        };

        // 必要な参照と床を検証してからアセット・シーンを変更する。
        Sprite[] sprites = Icons.Select(ImportIcon).ToArray();
        ConfigureStyles(iconSet, sprites);
        Transform container = planet.Find(MarkerRoot);
        if (container == null)
        {
            var go = new GameObject(MarkerRoot);
            go.transform.SetParent(planet, false);
            container = go.transform;
        }
        for (int i = 0; i < Categories.Length; i++)
        {
            // ポータルは既存のランドマークを再利用する。
            Transform target = portal;
            if (Categories[i] != MinimapCategory.AreaPortal)
            {
                // 表示名を手で変えても同じエリアを再利用する。
                target = container.GetComponentsInChildren<MinimapLandmark>(true)
                    .FirstOrDefault(marker => marker.Category == Categories[i])?.transform;
                if (target == null)
                {
                    var go = new GameObject(Categories[i].ToString());
                    go.transform.SetParent(container, false);
                    target = go.transform;
                }
                target.position = positions[i];
            }
            if (!target.TryGetComponent<MinimapLandmark>(out var landmark))
                landmark = target.gameObject.AddComponent<MinimapLandmark>();
            var serialized = new SerializedObject(landmark);
            serialized.FindProperty("m_Category").intValue = (int)Categories[i];
            serialized.ApplyModifiedPropertiesWithoutUndo();
            PrefabUtility.RecordPrefabInstancePropertyModifications(landmark);
        }
        AssetDatabase.SaveAssetIfDirty(iconSet);
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Debug.Log("カジノ惑星のエリアアイコン8種類を設定しました。");
    }

    static Transform Require(Transform root, string path)
    {
        Transform target = root.Find(path);
        if (target == null) throw new InvalidOperationException($"配置対象がありません: {path}");
        return target;
    }

    static Vector3 Direction(Transform planet, float arcMeters, float longitude)
    {
        // 既存の100mカジノ地形と同じ極からの弧長・経度の定義を使う。
        float angle = arcMeters / 100f;
        float lon = longitude * Mathf.Deg2Rad;
        return planet.TransformDirection(new Vector3(Mathf.Sin(angle) * Mathf.Cos(lon),
            Mathf.Cos(angle), Mathf.Sin(angle) * Mathf.Sin(lon))).normalized;
    }

    static Vector3 Surface(Transform planet, Transform terrain, string floor, Vector3 direction)
    {
        Transform target = Require(terrain, floor);
        if (!target.TryGetComponent<MeshCollider>(out var collider))
            throw new InvalidOperationException($"床の MeshCollider がありません: {floor}");
        var ray = new Ray(planet.position + direction * 200f, -direction);
        if (!collider.Raycast(ray, out RaycastHit hit, 200f))
            throw new InvalidOperationException($"エリア中心の床を検出できません: {floor}");
        return hit.point;
    }

    static Sprite ImportIcon(string icon)
    {
        string path = Art + icon + ".png";
        var importer = (TextureImporter)AssetImporter.GetAtPath(path);
        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Single;
        importer.alphaIsTransparency = true;
        importer.mipmapEnabled = false;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.filterMode = FilterMode.Bilinear;
        importer.npotScale = TextureImporterNPOTScale.None;
        importer.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Sprite>(path);
    }

    static void ConfigureStyles(MinimapIconSetSO iconSet, Sprite[] sprites)
    {
        var serialized = new SerializedObject(iconSet);
        var entries = serialized.FindProperty("m_Entries");
        for (int i = 0; i < entries.arraySize; i++)
        {
            var entry = entries.GetArrayElementAtIndex(i);
            int category = entry.FindPropertyRelative("Category").intValue;
            if (category >= (int)MinimapCategory.TableDice && category <= (int)MinimapCategory.TableSlot)
                entry.FindPropertyRelative("Visible").boolValue = false;
        }
        for (int i = 0; i < Categories.Length; i++)
        {
            SerializedProperty entry = null;
            for (int j = 0; j < entries.arraySize; j++)
            {
                var candidate = entries.GetArrayElementAtIndex(j);
                if (candidate.FindPropertyRelative("Category").intValue == (int)Categories[i])
                {
                    entry = candidate;
                    break;
                }
            }
            if (entry == null)
            {
                int index = entries.arraySize++;
                entry = entries.GetArrayElementAtIndex(index);
            }
            entry.FindPropertyRelative("Category").intValue = (int)Categories[i];
            entry.FindPropertyRelative("Visible").boolValue = true;
            entry.FindPropertyRelative("Sprite").objectReferenceValue = sprites[i];
            entry.FindPropertyRelative("Color").colorValue = AreaColors[i];
            entry.FindPropertyRelative("SizePx").floatValue = 28f;
            entry.FindPropertyRelative("Priority").intValue = 95;
            entry.FindPropertyRelative("MaxCount").intValue = 1;
        }
        serialized.ApplyModifiedPropertiesWithoutUndo();
    }
}

#if UNITY_EDITOR

using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public sealed class RegimeMonumentSetupWindow : EditorWindow
{
    private enum MonumentType
    {
        Watchtower,
        Gate
    }

    private const string ShaderName = "Custom/SpaceCasino/RegimeMonument";
    private const string MaterialFolderPath = "Assets/Models/PlanetCasino/Materials";
    private const string SourceMaterialPrefix = "M_";
    private const string ExternalMaterialPrefix = "mat_";
    private const string PlanetObjectName = "mdl_PlanetCasino";
    private const string WatchtowerObjectName = "Watchtower_Regime";
    private const string GateObjectName = "Gate_Regime";
    private const string WatchtowerFbxPath =
        "Assets/Models/PlanetCasino/Watchtower/mdl_Watchtower_Regime.fbx";
    private const string GateFbxPath =
        "Assets/Models/PlanetCasino/Gate/mdl_Gate_Regime.fbx";

    private static readonly string[] FbxPaths =
    {
        WatchtowerFbxPath,
        GateFbxPath
    };

    private static readonly HashSet<string> SurfaceShaders = new HashSet<string>
    {
        "URP/NeonCasinoPlanet",
        "Custom/NaturalBowl",
        "Custom/Tatami_SmoothShadow",
        "Shader Graphs/shg_InnerBowl"
    };

    private static readonly string[] MonumentDisplayNames = { "監視塔", "門" };

    private MonumentType _monumentType;
    private float _latitude;
    private float _longitude;
    private float _scale = 1f;
    private float _yawRotation;
    private float _surfaceInset;
    private float _searchlightHeight = 32f;
    private float _searchlightRadius = 5f;

    private readonly struct MaterialDefinition
    {
        public MaterialDefinition(
            string assetName,
            Color baseColor,
            Color shadowColor,
            Color emissionColor,
            float emissionIntensity,
            float pulseAmount)
        {
            AssetName = assetName;
            BaseColor = baseColor;
            ShadowColor = shadowColor;
            EmissionColor = emissionColor;
            EmissionIntensity = emissionIntensity;
            PulseAmount = pulseAmount;
        }

        public string AssetName { get; }
        public Color BaseColor { get; }
        public Color ShadowColor { get; }
        public Color EmissionColor { get; }
        public float EmissionIntensity { get; }
        public float PulseAmount { get; }
    }

    private static readonly MaterialDefinition[] MaterialDefinitions =
    {
        new MaterialDefinition(
            "mat_Regime_Black",
            new Color(0.020f, 0.020f, 0.025f, 1f),
            new Color(0.005f, 0.005f, 0.008f, 1f),
            new Color(0f, 0f, 0f, 1f),
            0f,
            0f),
        new MaterialDefinition(
            "mat_Regime_Gold",
            new Color(1.000f, 0.760f, 0.280f, 1f),
            new Color(0.35f, 0.24f, 0.07f, 1f),
            new Color(1.000f, 0.760f, 0.280f, 1f),
            0.6f,
            0f),
        new MaterialDefinition(
            "mat_Regime_BloodGlow",
            new Color(0.820f, 0.070f, 0.055f, 1f),
            new Color(0.30f, 0.02f, 0.02f, 1f),
            new Color(0.820f, 0.070f, 0.055f, 1f),
            3.0f,
            0.35f)
    };

    [MenuItem("Tools/SpaceCasino/Regime Monuments")]
    private static void OpenWindow()
    {
        GetWindow<RegimeMonumentSetupWindow>("Regime Monuments");
    }

    private void OnGUI()
    {
        EditorGUILayout.LabelField("体制モニュメント", EditorStyles.boldLabel);

        if (GUILayout.Button("マテリアル生成"))
        {
            GenerateMaterials();
        }

        if (GUILayout.Button("FBX リマップ"))
        {
            RemapFbxMaterials();
        }

        EditorGUILayout.Space(12f);
        EditorGUILayout.LabelField("惑星表面への配置", EditorStyles.boldLabel);

        _monumentType = (MonumentType)EditorGUILayout.Popup(
            "配置対象",
            (int)_monumentType,
            MonumentDisplayNames);
        _latitude = EditorGUILayout.Slider("緯度", _latitude, -90f, 90f);
        _longitude = EditorGUILayout.Slider("経度", _longitude, -180f, 180f);
        _scale = EditorGUILayout.FloatField("スケール", _scale);
        _yawRotation = EditorGUILayout.Slider(
            "ヨー回転",
            _yawRotation,
            -180f,
            180f);
        _surfaceInset = EditorGUILayout.FloatField(
            "地表へのめり込み量",
            _surfaceInset);

        if (_monumentType == MonumentType.Watchtower)
        {
            EditorGUILayout.Space(6f);
            EditorGUILayout.LabelField(
                "サーチライト初期配置",
                EditorStyles.boldLabel);
            _searchlightHeight = EditorGUILayout.FloatField(
                "ライト高さ",
                _searchlightHeight);
            _searchlightRadius = EditorGUILayout.FloatField(
                "ライト半径",
                _searchlightRadius);
        }

        EditorGUILayout.HelpBox(
            "配置後はシーンを保存しません。配置結果を確認してから手動で保存してください。",
            MessageType.Info);

        if (GUILayout.Button("配置 / 更新", GUILayout.Height(28f)))
        {
            PlaceOrUpdateMonument();
        }
    }

    internal static bool GenerateMaterials()
    {
        Shader shader = Shader.Find(ShaderName);
        if (shader == null)
        {
            Debug.LogError($"体制モニュメント用シェーダーが見つかりません: {ShaderName}");
            return false;
        }

        EnsureMaterialFolder();

        for (int i = 0; i < MaterialDefinitions.Length; i++)
        {
            MaterialDefinition definition = MaterialDefinitions[i];
            string assetPath = $"{MaterialFolderPath}/{definition.AssetName}.mat";
            Material existingMaterial = AssetDatabase.LoadAssetAtPath<Material>(assetPath);
            if (existingMaterial != null)
            {
                Debug.Log($"既存マテリアルを再利用します: {assetPath}");
                continue;
            }

            Material material = new Material(shader);
            material.SetColor("_BaseColor", definition.BaseColor);
            material.SetColor("_ShadowColor", definition.ShadowColor);
            material.SetColor("_EmissionColor", definition.EmissionColor);
            material.SetFloat("_EmissionIntensity", definition.EmissionIntensity);
            material.SetFloat("_PulseAmount", definition.PulseAmount);

            AssetDatabase.CreateAsset(material, assetPath);
            Debug.Log($"体制モニュメント用マテリアルを生成しました: {assetPath}");
        }

        AssetDatabase.SaveAssets();
        return true;
    }

    internal static bool RemapFbxMaterials()
    {
        bool succeeded = true;
        for (int i = 0; i < FbxPaths.Length; i++)
        {
            succeeded &= RemapFbxMaterials(FbxPaths[i]);
        }

        return succeeded;
    }

    private static bool RemapFbxMaterials(string fbxPath)
    {
        if (!(AssetImporter.GetAtPath(fbxPath) is ModelImporter importer))
        {
            Debug.LogError($"ModelImporter を取得できません: {fbxPath}");
            return false;
        }

        HashSet<string> slotNames = CollectMaterialSlotNames(
            importer,
            fbxPath);

        foreach (string slotName in slotNames)
        {
            Material externalMaterial = LoadExternalMaterialForSlot(slotName);
            if (externalMaterial == null)
            {
                Debug.LogWarning(
                    $"対応する外部マテリアルが見つからないためスロットを維持します: "
                    + $"{slotName} ({fbxPath})");
                continue;
            }

            AssetImporter.SourceAssetIdentifier identifier =
                new AssetImporter.SourceAssetIdentifier(typeof(Material), slotName);
            importer.AddRemap(identifier, externalMaterial);
        }

        if (slotNames.Count == 0)
        {
            Debug.LogWarning($"FBX からマテリアルスロットを取得できませんでした: {fbxPath}");
        }

        AssetDatabase.WriteImportSettingsIfDirty(fbxPath);
        AssetDatabase.ImportAsset(fbxPath, ImportAssetOptions.ForceUpdate);
        Debug.Log($"FBX のマテリアルリマップを更新しました: {fbxPath}");
        return slotNames.Count > 0;
    }

    private static HashSet<string> CollectMaterialSlotNames(
        ModelImporter importer,
        string fbxPath)
    {
        HashSet<string> slotNames = new HashSet<string>();
        Object[] sourceAssets = AssetDatabase.LoadAllAssetsAtPath(fbxPath);
        for (int i = 0; i < sourceAssets.Length; i++)
        {
            if (sourceAssets[i] is Material sourceMaterial)
            {
                slotNames.Add(sourceMaterial.name);
            }
        }

        // 外部リマップ後に内部 Material が列挙されない場合も、
        // SourceAssetIdentifier に保持された実スロット名で再実行できるようにする
        foreach (AssetImporter.SourceAssetIdentifier identifier
                 in importer.GetExternalObjectMap().Keys)
        {
            if (identifier.type == typeof(Material))
            {
                slotNames.Add(identifier.name);
            }
        }

        return slotNames;
    }

    private static Material LoadExternalMaterialForSlot(string slotName)
    {
        if (string.IsNullOrEmpty(slotName)
            || !slotName.StartsWith(SourceMaterialPrefix))
        {
            return null;
        }

        string materialName =
            ExternalMaterialPrefix + slotName.Substring(SourceMaterialPrefix.Length);
        string materialPath = $"{MaterialFolderPath}/{materialName}.mat";
        return AssetDatabase.LoadAssetAtPath<Material>(materialPath);
    }

    private void PlaceOrUpdateMonument()
    {
        GameObject planet = FindPlanetObject();
        if (planet == null)
        {
            Debug.LogError(
                $"惑星オブジェクトが見つかりません: {PlanetObjectName}");
            return;
        }

        if (!TryCalculateSurfaceBounds(
                planet,
                out Vector3 surfaceCenter,
                out float surfaceRadius))
        {
            return;
        }

        string fbxPath = _monumentType == MonumentType.Watchtower
            ? WatchtowerFbxPath
            : GateFbxPath;
        string objectName = _monumentType == MonumentType.Watchtower
            ? WatchtowerObjectName
            : GateObjectName;

        GameObject fbxAsset = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
        if (fbxAsset == null)
        {
            Debug.LogError($"配置対象の FBX が見つかりません: {fbxPath}");
            return;
        }

        float latitudeRadians = _latitude * Mathf.Deg2Rad;
        float longitudeRadians = _longitude * Mathf.Deg2Rad;
        Vector3 normal = new Vector3(
            Mathf.Cos(latitudeRadians) * Mathf.Cos(longitudeRadians),
            Mathf.Sin(latitudeRadians),
            Mathf.Cos(latitudeRadians) * Mathf.Sin(longitudeRadians))
            .normalized;
        Vector3 position =
            surfaceCenter + normal * (surfaceRadius - _surfaceInset);
        Quaternion surfaceRotation =
            Quaternion.FromToRotation(Vector3.up, normal);
        Quaternion yawRotation =
            Quaternion.AngleAxis(_yawRotation, normal);
        Quaternion rotation = yawRotation * surfaceRotation;

        Transform existingTransform = planet.transform.Find(objectName);
        GameObject monument;
        if (existingTransform == null)
        {
            monument = PrefabUtility.InstantiatePrefab(
                fbxAsset,
                planet.transform) as GameObject;
            if (monument == null)
            {
                Debug.LogError($"FBX の配置に失敗しました: {fbxPath}");
                return;
            }

            monument.name = objectName;
            Undo.RegisterCreatedObjectUndo(
                monument,
                "体制モニュメントを配置");
        }
        else
        {
            monument = existingTransform.gameObject;
            Undo.RecordObject(
                monument.transform,
                "体制モニュメントを更新");
        }

        monument.transform.position = position;
        monument.transform.rotation = rotation;

        // 親 mdl_PlanetCasino の localScale 0.6 が乗るため、
        // ワールド上の高さはモデル高さ × この localScale × 0.6 になる
        monument.transform.localScale = Vector3.one * _scale;

        if (_monumentType == MonumentType.Watchtower)
        {
            EnsureSearchlights(monument);
        }

        EditorSceneManager.MarkSceneDirty(planet.scene);
        Selection.activeGameObject = monument;
        Debug.Log(
            $"体制モニュメントを配置または更新しました: {objectName} "
            + $"(地表中心 {surfaceCenter}, 半径 {surfaceRadius:F2})");
    }

    private static GameObject FindPlanetObject()
    {
        PlanetCtrl planetController = Object.FindAnyObjectByType<PlanetCtrl>();
        if (planetController != null
            && planetController.gameObject.name == PlanetObjectName)
        {
            return planetController.gameObject;
        }

        return GameObject.Find(PlanetObjectName);
    }

    private static bool TryCalculateSurfaceBounds(
        GameObject planet,
        out Vector3 center,
        out float radius)
    {
        center = Vector3.zero;
        radius = 0f;
        Renderer[] renderers = planet.GetComponentsInChildren<Renderer>(true);
        Bounds surfaceBounds = default;
        bool hasSurfaceBounds = false;

        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer renderer = renderers[i];
            if (!UsesSurfaceShader(renderer))
            {
                continue;
            }

            if (!hasSurfaceBounds)
            {
                surfaceBounds = renderer.bounds;
                hasSurfaceBounds = true;
            }
            else
            {
                surfaceBounds.Encapsulate(renderer.bounds);
            }
        }

        if (!hasSurfaceBounds)
        {
            Debug.LogError(
                "地表シェーダーを使う Renderer が見つからないため、"
                + "惑星半径を算出できません。");
            return false;
        }

        center = surfaceBounds.center;
        Vector3 extents = surfaceBounds.extents;
        radius = Mathf.Max(extents.x, extents.y, extents.z);
        if (radius <= Mathf.Epsilon)
        {
            Debug.LogError("算出した惑星半径が 0 以下です。");
            return false;
        }

        return true;
    }

    private static bool UsesSurfaceShader(Renderer renderer)
    {
        Material[] materials = renderer.sharedMaterials;
        for (int i = 0; i < materials.Length; i++)
        {
            Material material = materials[i];
            if (material != null
                && material.shader != null
                && SurfaceShaders.Contains(material.shader.name))
            {
                return true;
            }
        }

        return false;
    }

    private void EnsureSearchlights(GameObject watchtower)
    {
        const int searchlightCount = 3;
        for (int i = 0; i < searchlightCount; i++)
        {
            string searchlightName = $"Searchlight_{i}";
            Transform searchlightTransform =
                watchtower.transform.Find(searchlightName);
            GameObject searchlightObject;
            bool created = searchlightTransform == null;

            if (created)
            {
                searchlightObject = new GameObject(searchlightName);
                searchlightObject.transform.SetParent(
                    watchtower.transform,
                    false);
                Undo.RegisterCreatedObjectUndo(
                    searchlightObject,
                    "サーチライトを生成");
            }
            else
            {
                searchlightObject = searchlightTransform.gameObject;
                Undo.RecordObject(
                    searchlightObject.transform,
                    "サーチライト位置を更新");
            }

            float phaseOffset = i / (float)searchlightCount;
            float angleRadians = phaseOffset * Mathf.PI * 2f;
            searchlightObject.transform.localPosition = new Vector3(
                Mathf.Cos(angleRadians) * _searchlightRadius,
                _searchlightHeight,
                Mathf.Sin(angleRadians) * _searchlightRadius);

            if (!searchlightObject.TryGetComponent<Light>(out var spotLight))
            {
                spotLight = Undo.AddComponent<Light>(searchlightObject);
                spotLight.type = LightType.Spot;
                spotLight.color = new Color(0.90f, 0.10f, 0.08f, 1f);
                spotLight.spotAngle = 30f;
                spotLight.range = 60f;
                spotLight.intensity = 8f;
            }

            if (!searchlightObject.TryGetComponent<RegimeSearchlight>(
                    out var searchlight))
            {
                searchlight =
                    Undo.AddComponent<RegimeSearchlight>(searchlightObject);
                SerializedObject serializedSearchlight =
                    new SerializedObject(searchlight);
                SerializedProperty phaseProperty =
                    serializedSearchlight.FindProperty("_phaseOffset");
                if (phaseProperty != null)
                {
                    phaseProperty.floatValue = phaseOffset;
                }

                serializedSearchlight.ApplyModifiedProperties();
                searchlightObject.transform.localRotation =
                    Quaternion.Euler(25f, phaseOffset * 360f, 0f);
            }
        }
    }

    private static void EnsureMaterialFolder()
    {
        if (!AssetDatabase.IsValidFolder(MaterialFolderPath))
        {
            AssetDatabase.CreateFolder(
                "Assets/Models/PlanetCasino",
                "Materials");
        }
    }
}

#endif

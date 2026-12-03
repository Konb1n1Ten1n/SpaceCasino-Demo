using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Blender で生成済みのカジノ惑星 Outer_Sea を Unity 側へ設定する。
/// </summary>
public static class CasinoPlanetSeaSetup
{
    public const string SeaShaderName = "Custom/SpaceCasino/CasinoPlanetSea";

    private const string SeaFbxPath =
        "Assets/Models/PlanetCasino/Terrain/mdl_CasinoPlanet_Sea.fbx";
    private const string TerrainFbxPath =
        "Assets/Models/PlanetCasino/Terrain/mdl_CasinoPlanet_Terrain.fbx";
    private const string MaterialFolder =
        "Assets/Models/PlanetCasino/Materials";
    private const string MaterialPath =
        "Assets/Models/PlanetCasino/Materials/mat_CasinoPlanet_OuterSea.mat";
    private const string PrefabPath =
        "Assets/Prefabs/pfb_PlanetCasino_Terrain.prefab";
    private const string AutoExtractedMaterialFolder =
        "Assets/Models/PlanetCasino/Terrain/Materials";
    private const string SubdividedMeshPath =
        "Assets/Models/PlanetCasino/Terrain/mesh_CasinoPlanet_OuterSea_Subdivided.asset";

    private const string SeaMaterialName = "Outer_Sea";
    private const string SeaModelName = "mdl_CasinoPlanet_Sea";
    private const string TerrainModelName = "mdl_CasinoPlanet_Terrain";
    private const int ExpectedTriangleCount = 63645;

    [MenuItem("Tools/SpaceCasino/Casino Planet Sea Setup")]
    private static void Setup()
    {
        var report = new StringBuilder();
        var hasError = false;
        report.AppendLine("カジノ惑星の海セットアップ結果");

        try
        {
            var shader = Shader.Find(SeaShaderName);
            if (shader == null)
            {
                report.AppendLine($"1. シェーダー: 見つかりません（{SeaShaderName}）");
                Debug.LogError(report.ToString());
                return;
            }

            var material = CreateOrUpdateSeaMaterial(shader);
            report.AppendLine($"1. 海マテリアル: {MaterialPath}");

            if (ConfigureImporterAndRemapMaterial(material))
            {
                report.AppendLine($"2. 海 FBX インポータとマテリアルリマップ: OK（{SeaFbxPath}）");
            }
            else
            {
                report.AppendLine($"2. 海 FBX インポータとマテリアルリマップ: NG（{SeaFbxPath}）");
                hasError = true;
            }

            if (ConfigurePrefab(material))
            {
                report.AppendLine($"3. 地形プレハブへの海モデル追加: OK（{PrefabPath}）");
            }
            else
            {
                report.AppendLine($"3. 地形プレハブへの海モデル追加: NG（{PrefabPath}）");
                hasError = true;
            }

            var obsoleteAssetDeleted =
                !AssetDatabase.LoadAssetAtPath<Mesh>(SubdividedMeshPath)
                || AssetDatabase.DeleteAsset(SubdividedMeshPath);
            report.AppendLine(
                $"4. 旧細分化メッシュ削除: {(obsoleteAssetDeleted ? "OK" : "NG")}（{SubdividedMeshPath}）");
            hasError |= !obsoleteAssetDeleted;

            if (!ValidateSeaFbx(report))
            {
                hasError = true;
            }

            AssetDatabase.SaveAssets();
        }
        catch (System.Exception exception)
        {
            report.AppendLine($"例外が発生しました: {exception}");
            hasError = true;
        }

        if (hasError)
        {
            Debug.LogError(report.ToString());
        }
        else
        {
            Debug.Log(report.ToString());
        }
    }

    private static Material CreateOrUpdateSeaMaterial(Shader shader)
    {
        if (!AssetDatabase.IsValidFolder(MaterialFolder))
        {
            AssetDatabase.CreateFolder("Assets/Models/PlanetCasino", "Materials");
        }

        var material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
        if (material == null)
        {
            material = new Material(shader);
            AssetDatabase.CreateAsset(material, MaterialPath);
        }
        else
        {
            material.shader = shader;
        }

        ApplySeaMaterialProperties(material);
        EditorUtility.SetDirty(material);
        AssetDatabase.SaveAssets();
        return material;
    }

    private static bool ConfigureImporterAndRemapMaterial(Material material)
    {
        if (AssetImporter.GetAtPath(SeaFbxPath) is not ModelImporter importer)
        {
            return false;
        }

        importer.isReadable = true;
        importer.materialImportMode =
            ModelImporterMaterialImportMode.ImportViaMaterialDescription;
        importer.materialLocation = ModelImporterMaterialLocation.InPrefab;
        importer.materialName = ModelImporterMaterialName.BasedOnMaterialName;
        importer.materialSearch = ModelImporterMaterialSearch.Everywhere;
        importer.globalScale = 1f;
        importer.importNormals = ModelImporterNormals.Import;
        importer.normalSmoothingAngle = 60f;
        importer.generateSecondaryUV = false;
        importer.addCollider = false;
        importer.useFileScale = true;

        var identifier = new AssetImporter.SourceAssetIdentifier(
            typeof(Material),
            SeaMaterialName);
        importer.AddRemap(identifier, material);
        importer.SaveAndReimport();
        DeleteAutoExtractedMaterialFolder();
        return true;
    }

    private static void DeleteAutoExtractedMaterialFolder()
    {
        if (!AssetDatabase.IsValidFolder(AutoExtractedMaterialFolder))
        {
            return;
        }

        AssetDatabase.DeleteAsset(AutoExtractedMaterialFolder);
        AssetDatabase.Refresh();
        AssetDatabase.ImportAsset(SeaFbxPath, ImportAssetOptions.ForceUpdate);
    }

    private static bool ConfigurePrefab(Material material)
    {
        var terrainModel = AssetDatabase.LoadAssetAtPath<GameObject>(TerrainFbxPath);
        var seaModel = AssetDatabase.LoadAssetAtPath<GameObject>(SeaFbxPath);
        if (terrainModel == null || seaModel == null)
        {
            return false;
        }

        var contents = PrefabUtility.LoadPrefabContents(PrefabPath);
        if (contents == null)
        {
            return false;
        }

        try
        {
            var terrainInstance = FindModelInstance(
                contents,
                terrainModel,
                TerrainModelName);
            if (terrainInstance == null)
            {
                return false;
            }

            var seaInstance = FindModelInstance(
                contents,
                seaModel,
                SeaModelName);
            if (seaInstance == null)
            {
                seaInstance =
                    PrefabUtility.InstantiatePrefab(
                        seaModel,
                        terrainInstance.transform.parent) as GameObject;
            }

            if (seaInstance == null)
            {
                return false;
            }

            seaInstance.name = SeaModelName;
            CopyLocalTransform(terrainInstance.transform, seaInstance.transform);

            foreach (var collider in seaInstance.GetComponentsInChildren<Collider>(true))
            {
                Object.DestroyImmediate(collider);
            }

            var renderers = seaInstance.GetComponentsInChildren<MeshRenderer>(true);
            if (renderers.Length == 0)
            {
                return false;
            }

            foreach (var meshRenderer in renderers)
            {
                meshRenderer.sharedMaterial = material;
                meshRenderer.shadowCastingMode = ShadowCastingMode.Off;
                meshRenderer.receiveShadows = true;
            }

            var savedPrefab = PrefabUtility.SaveAsPrefabAsset(contents, PrefabPath);
            return savedPrefab != null;
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }

    private static GameObject FindModelInstance(
        GameObject prefabRoot,
        GameObject sourceModel,
        string fallbackName)
    {
        foreach (var current in prefabRoot.GetComponentsInChildren<Transform>(true))
        {
            var source =
                PrefabUtility.GetCorrespondingObjectFromSource(current.gameObject);
            if (source == sourceModel)
            {
                return current.gameObject;
            }
        }

        foreach (var current in prefabRoot.GetComponentsInChildren<Transform>(true))
        {
            if (current.name == fallbackName)
            {
                return current.gameObject;
            }
        }

        return null;
    }

    private static void CopyLocalTransform(Transform source, Transform destination)
    {
        destination.SetParent(source.parent, false);
        destination.localPosition = source.localPosition;
        destination.localRotation = source.localRotation;
        destination.localScale = source.localScale;
    }

    private static bool ValidateSeaFbx(StringBuilder report)
    {
        var root = AssetDatabase.LoadAssetAtPath<GameObject>(SeaFbxPath);
        if (root == null)
        {
            report.AppendLine($"5. 海 FBX 検証: NG（再ロードできません: {SeaFbxPath}）");
            return false;
        }

        var meshFilters = root.GetComponentsInChildren<MeshFilter>(true);
        if (meshFilters.Length != 1 || meshFilters[0].sharedMesh == null)
        {
            report.AppendLine(
                $"5. 海 FBX 検証: NG（MeshFilter 数 {meshFilters.Length} / 期待値 1）");
            return false;
        }

        var mesh = meshFilters[0].sharedMesh;
        if (!mesh.isReadable)
        {
            report.AppendLine("5. 海 FBX 検証: NG（メッシュが isReadable ではありません）");
            return false;
        }

        var triangleCount = mesh.triangles.Length / 3;
        var uv = mesh.uv;
        var hasUv = uv.Length == mesh.vertexCount && uv.Length > 0;
        var maxDepth = float.NegativeInfinity;
        var maxShoreDistance = float.NegativeInfinity;

        if (hasUv)
        {
            foreach (var data in uv)
            {
                maxDepth = Mathf.Max(maxDepth, data.x);
                maxShoreDistance = Mathf.Max(maxShoreDistance, data.y);
            }
        }

        var triangleCountValid = triangleCount == ExpectedTriangleCount;
        var depthValid = hasUv && maxDepth >= 6.4f && maxDepth <= 6.6f;
        var shoreDistanceValid =
            hasUv && maxShoreDistance >= 205f && maxShoreDistance <= 215f;
        var valid = triangleCountValid && depthValid && shoreDistanceValid;

        report.AppendLine(
            $"5. 海 FBX 検証: {(valid ? "OK" : "NG")} "
            + $"（三角形 {triangleCount:N0} / 期待値 {ExpectedTriangleCount:N0}, "
            + $"UV0 {hasUv}, uv.x 最大 {maxDepth:F3} / 期待範囲 6.4〜6.6, "
            + $"uv.y 最大 {maxShoreDistance:F2} / 期待範囲 205〜215）");
        return valid;
    }

    /// <summary>
    /// 海マテリアルへシェーダー既定値と同じプロパティを適用する。
    /// </summary>
    public static void ApplySeaMaterialProperties(Material material)
    {
        material.SetColor("_ShallowColor", ParseColor("#3E9C96"));
        material.SetColor("_DeepColor", ParseColor("#0A2630"));
        material.SetColor("_ShadowColor", ParseColor("#061A22"));
        material.SetFloat("_DepthFadeDistance", 5f);
        material.SetFloat("_DepthBands", 3f);

        material.SetFloat("_ShadeThreshold", 0.35f);
        material.SetFloat("_ShadeSoftness", 0.06f);
        material.SetFloat("_AmbientStrength", 0.35f);

        material.SetFloat("_SwellWavelength", 28f);
        material.SetFloat("_SwellAmplitude", 0.90f);
        material.SetFloat("_SwellSpeed", 4.8f);
        material.SetFloat("_WaveWavelength", 12f);
        material.SetFloat("_WaveAmplitude", 0.55f);
        material.SetFloat("_WaveSpeed", 3.2f);
        material.SetFloat("_GerstnerQ", 0.60f);

        material.SetFloat("_RingWobble", 4.30f);
        material.SetFloat("_ModWavelengthA", 55f);
        material.SetFloat("_ModWavelengthB", 37f);
        material.SetFloat("_ModSpeedA", 0.11f);
        material.SetFloat("_ModSpeedB", -0.07f);
        material.SetFloat("_AmpModulation", 0.45f);
        material.SetFloat("_FadeShoreDistance", 3f);
        material.SetFloat("_FadeDepth", 1f);

        material.SetFloat("_DetailWavelength", 6f);
        material.SetFloat("_DetailSlope", 0.25f);
        material.SetFloat("_DetailSpeed", 2f);

        material.SetColor("_FoamColor", ParseColor("#E8F7FA"));
        material.SetFloat("_CrestFoamThreshold", 0.55f);
        material.SetFloat("_CrestFoamSoftness", 0.12f);
        material.SetFloat("_ShoreFoamWidth", 3.5f);
        material.SetFloat("_ShoreFoamSoftness", 0.18f);
        material.SetFloat("_ShoreFoamWaveInfluence", 0.25f);

        material.SetFloat("_ReflectionStrength", 0.75f);
        material.SetFloat("_FresnelPower", 4f);
        material.SetFloat("_FresnelMin", 0.04f);
        material.SetFloat("_SkyReflectionMip", 1f);

        material.SetColor("_GlintColor", ParseColor("#FFF0C8"));
        material.SetFloat("_GlintThreshold", 0.95f);
        material.SetFloat("_GlintSoftness", 0.015f);

        material.globalIlluminationFlags =
            MaterialGlobalIlluminationFlags.EmissiveIsBlack;
    }

    private static Color ParseColor(string htmlColor)
    {
        if (ColorUtility.TryParseHtmlString(htmlColor, out var color))
        {
            return color;
        }

        throw new System.InvalidOperationException($"色コードを解釈できません: {htmlColor}");
    }
}

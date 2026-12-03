using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// カジノ惑星の海（FFT版）のセットアップ。
/// 現行のトゥーン版マテリアルは残したまま、FFT版マテリアルを別に用意し、
/// プレハブ上の海レンダラーがどちらを使うかをメニューで切り替えられるようにする。
/// </summary>
public static class CasinoPlanetSeaFFTSetup
{
    public const string FftShaderName = "Custom/SpaceCasino/CasinoPlanetSeaFFT";

    private const string FftMaterialPath =
        "Assets/Models/PlanetCasino/Materials/mat_CasinoPlanet_OuterSea_FFT.mat";
    private const string ToonMaterialPath =
        "Assets/Models/PlanetCasino/Materials/mat_CasinoPlanet_OuterSea.mat";
    private const string ComputeShaderPath =
        "Assets/Models/PlanetCasino/Terrain/CasinoPlanetSeaFFT.compute";
    private const string PrefabPath =
        "Assets/Prefabs/pfb_PlanetCasino_Terrain.prefab";
    private const string SeaModelName = "mdl_CasinoPlanet_Sea";

    [MenuItem("Tools/SpaceCasino/Casino Planet Sea FFT/Setup")]
    private static void Setup()
    {
        var report = new StringBuilder();
        report.AppendLine("カジノ惑星の海（FFT版）セットアップ結果");
        var hasError = false;

        var shader = Shader.Find(FftShaderName);
        if (shader == null)
        {
            Debug.LogError($"シェーダーが見つかりません: {FftShaderName}");
            return;
        }

        var material = AssetDatabase.LoadAssetAtPath<Material>(FftMaterialPath);
        if (material == null)
        {
            material = new Material(shader);
            AssetDatabase.CreateAsset(material, FftMaterialPath);
        }
        else
        {
            material.shader = shader;
        }

        material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        material.globalIlluminationFlags =
            MaterialGlobalIlluminationFlags.EmissiveIsBlack;
        EditorUtility.SetDirty(material);
        report.AppendLine($"1. FFT版マテリアル: {FftMaterialPath}");

        if (AttachSimulation(report))
        {
            report.AppendLine("2. シミュレーション部品の取り付け: OK");
        }
        else
        {
            report.AppendLine("2. シミュレーション部品の取り付け: NG");
            hasError = true;
        }

        AssetDatabase.SaveAssets();

        if (hasError)
        {
            Debug.LogError(report.ToString());
        }
        else
        {
            Debug.Log(report.ToString());
        }
    }

    [MenuItem("Tools/SpaceCasino/Casino Planet Sea FFT/Use FFT (Photoreal)")]
    private static void UseFft()
    {
        SwapSeaMaterial(FftMaterialPath);
    }

    [MenuItem("Tools/SpaceCasino/Casino Planet Sea FFT/Use Toon (Legacy)")]
    private static void UseToon()
    {
        SwapSeaMaterial(ToonMaterialPath);
    }

    private static bool AttachSimulation(StringBuilder report)
    {
        var computeShader = AssetDatabase.LoadAssetAtPath<ComputeShader>(ComputeShaderPath);
        if (computeShader == null)
        {
            report.AppendLine($"   Compute Shader が見つかりません: {ComputeShaderPath}");
            return false;
        }

        var contents = PrefabUtility.LoadPrefabContents(PrefabPath);
        if (contents == null)
        {
            return false;
        }

        try
        {
            var seaObject = FindChildByName(contents, SeaModelName);
            if (seaObject == null)
            {
                report.AppendLine($"   海モデルが見つかりません: {SeaModelName}");
                return false;
            }

            if (!seaObject.TryGetComponent<CasinoPlanetSeaFFTSimulation>(out var simulation))
            {
                simulation = seaObject.AddComponent<CasinoPlanetSeaFFTSimulation>();
            }

            var serialized = new SerializedObject(simulation);
            serialized.FindProperty("m_ComputeShader").objectReferenceValue = computeShader;
            serialized.ApplyModifiedPropertiesWithoutUndo();

            PrefabUtility.SaveAsPrefabAsset(contents, PrefabPath);
            return true;
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }

    private static void SwapSeaMaterial(string materialPath)
    {
        var material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
        if (material == null)
        {
            Debug.LogError($"マテリアルが見つかりません: {materialPath}");
            return;
        }

        var contents = PrefabUtility.LoadPrefabContents(PrefabPath);
        if (contents == null)
        {
            return;
        }

        try
        {
            var seaObject = FindChildByName(contents, SeaModelName);
            if (seaObject == null)
            {
                Debug.LogError($"海モデルが見つかりません: {SeaModelName}");
                return;
            }

            var renderers = seaObject.GetComponentsInChildren<MeshRenderer>(true);
            foreach (var meshRenderer in renderers)
            {
                meshRenderer.sharedMaterial = material;
            }

            PrefabUtility.SaveAsPrefabAsset(contents, PrefabPath);
            Debug.Log($"カジノ惑星の海マテリアルを切り替えました: {materialPath}（{renderers.Length} レンダラー）");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }

    private static GameObject FindChildByName(GameObject root, string targetName)
    {
        foreach (var current in root.GetComponentsInChildren<Transform>(true))
        {
            if (current.name == targetName)
            {
                return current.gameObject;
            }
        }

        return null;
    }
}

using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using SpaceCasino.PlanetEnvironment.HomePlanet;
using SpaceCasino.Rendering;

public static class HomePlanetActivityAreaSetup
{
    [MenuItem("Tools/SpaceCasino/ホーム惑星の活動範囲を設定")]
    public static void Configure()
    {
        const string folder = "Assets/Resources";
        if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder("Assets", "Resources");
        const string profilePath = folder + "/HomePlanetActivityProfile.asset";
        if (AssetDatabase.LoadAssetAtPath<HomePlanetActivityProfile>(profilePath) == null)
            AssetDatabase.CreateAsset(ScriptableObject.CreateInstance<HomePlanetActivityProfile>(), profilePath);
        const string materialPath = folder + "/HomePlanetBoundaryGlitch.mat";
        var material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
        if (material == null)
        {
            var shader = Shader.Find("SpaceCasino/UI/HomePlanetBoundaryGlitch");
            if (shader == null) throw new System.InvalidOperationException("境界グリッチのシェーダーが見つかりません。");
            material = new Material(shader);
            AssetDatabase.CreateAsset(material, materialPath);
        }
        foreach (string path in new[] { "Assets/Settings/PC_Renderer.asset", "Assets/Settings/UI_Renderer.asset" })
        {
            var renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(path);
            if (renderer == null) throw new System.InvalidOperationException("レンダラーが見つかりません: " + path);
            bool exists = renderer.rendererFeatures.Exists(feature => feature is HomePlanetBoundaryGlitch);
            if (exists) continue;
            var feature = ScriptableObject.CreateInstance<HomePlanetBoundaryGlitch>();
            feature.name = "ホーム惑星の境界グリッチ";
            AssetDatabase.AddObjectToAsset(feature, renderer);
            renderer.rendererFeatures.Add(feature);
            renderer.SetDirty();
            EditorUtility.SetDirty(renderer);
            AssetDatabase.SaveAssetIfDirty(renderer);
        }
        Debug.Log("[HomePlanetActivityAreaSetup] 活動範囲の設定と描画パスを作成しました。");
    }
}

using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using SpaceCasino.PlanetEnvironment.HomePlanet;

namespace SpaceCasino.EditorTools
{
    /// <summary>
    /// ホーム惑星の一様ライティング化に必要なアセット生成とシーン設定をまとめて行う開発者用ツール。
    /// カジノ惑星と共有している散布物マテリアルをホーム惑星専用へ複製し、
    /// HomePlanetTerrainApplier の参照を差し替える。
    /// </summary>
    public static class HomePlanetUniformLightingSetup
    {
        private const string ScatterShaderPath = "Assets/Models/Planet/HomePlanetScatter.shader";
        private const string TerrainMaterialPath = "Assets/Models/Planet/HomePlanetTerrain.mat";
        private const string OutputFolder = "Assets/Models/Planet/Materials";

        private const string SourceStonePath =
            "Assets/Models/PlanetCasino/Materials/Scatter/mat_Scatter_Stone.mat";
        private const string SourceFoliagePath =
            "Assets/Models/PlanetCasino/Materials/Scatter/mat_Scatter_Foliage.mat";

        [MenuItem("Tools/SpaceCasino/ホーム惑星/一様ライティングをセットアップ")]
        public static void Setup()
        {
            if (!Directory.Exists(OutputFolder))
            {
                Directory.CreateDirectory(OutputFolder);
                AssetDatabase.Refresh();
            }

            Shader scatterShader = AssetDatabase.LoadAssetAtPath<Shader>(ScatterShaderPath);
            if (scatterShader == null)
            {
                Debug.LogError($"[HomePlanetUniformLightingSetup] シェーダーが見つかりません: {ScatterShaderPath}");
                return;
            }

            Material stone = CreateScatterMaterial(SourceStonePath, "mat_HomeScatter_Stone", scatterShader);
            Material foliage = CreateScatterMaterial(SourceFoliagePath, "mat_HomeScatter_Foliage", scatterShader);

            UpdateTerrainMaterial();
            ConfigureScene(stone, foliage);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[HomePlanetUniformLightingSetup] セットアップ完了。");
        }

        /// <summary>
        /// カジノ惑星の散布物マテリアルから色だけを引き継いだホーム惑星専用マテリアルを作る。
        /// ⚠️ 元マテリアルは絶対に書き換えないこと（カジノ惑星が使用中）。
        /// </summary>
        private static Material CreateScatterMaterial(string sourcePath, string newName, Shader shader)
        {
            Material source = AssetDatabase.LoadAssetAtPath<Material>(sourcePath);
            string path = $"{OutputFolder}/{newName}.mat";

            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(shader);
                AssetDatabase.CreateAsset(material, path);
            }
            else
            {
                material.shader = shader;
            }

            if (source != null)
            {
                // 新旧シェーダーで共通するプロパティ名だけを引き継ぐ
                CopyColor(source, material, "_BaseColor");
                CopyColor(source, material, "_ShadowColor");
                CopyColor(source, material, "_MidColor");
                CopyColor(source, material, "_SpecColor");
                CopyColor(source, material, "_RimColor");
                CopyColor(source, material, "_EmissionColor");
                CopyFloat(source, material, "_ShadeThreshold");
                CopyFloat(source, material, "_MidThreshold");
                CopyFloat(source, material, "_ShadeSoftness");
                CopyFloat(source, material, "_SpecThreshold");
                CopyFloat(source, material, "_SpecSmoothness");
                CopyFloat(source, material, "_RimPower");
                CopyFloat(source, material, "_RimIntensity");
                CopyFloat(source, material, "_EmissionIntensity");
            }

            // 地形シェーダーと同じ仮想ライト設定に揃える
            material.SetVector("_VirtualLightDir", new Vector4(-0.40f, 0.60f, 0.70f, 0f));
            material.SetColor("_VirtualLightColor", new Color(1f, 0.97f, 0.92f, 1f));
            material.SetFloat("_AmbientStrength", 0.55f);

            EditorUtility.SetDirty(material);
            return material;
        }

        private static void CopyColor(Material from, Material to, string property)
        {
            if (from.HasProperty(property) && to.HasProperty(property))
                to.SetColor(property, from.GetColor(property));
        }

        private static void CopyFloat(Material from, Material to, string property)
        {
            if (from.HasProperty(property) && to.HasProperty(property))
                to.SetFloat(property, from.GetFloat(property));
        }

        /// <summary>地形マテリアルに保存済みの旧既定値を新しい方針に合わせて更新する。</summary>
        private static void UpdateTerrainMaterial()
        {
            Material terrain = AssetDatabase.LoadAssetAtPath<Material>(TerrainMaterialPath);
            if (terrain == null)
            {
                Debug.LogWarning($"[HomePlanetUniformLightingSetup] 地形マテリアルが見つかりません: {TerrainMaterialPath}");
                return;
            }

            // 旧実装では 0.30（陰が暗い）。一様ライティングでは陰の底上げ量になるので上げる。
            terrain.SetFloat("_AmbientStrength", 0.55f);
            // 高度ブレンドの帯を崩すため強めにする
            terrain.SetFloat("_MacroStrength", 0.22f);
            EditorUtility.SetDirty(terrain);
        }

        /// <summary>
        /// シーンの mdl_HomePlanet に HomePlanetUniformLight を追加し、
        /// HomePlanetTerrainApplier の散布物マテリアル参照を専用マテリアルへ差し替える。
        /// </summary>
        private static void ConfigureScene(Material stone, Material foliage)
        {
            GameObject planet = GameObject.Find("mdl_HomePlanet");
            if (planet == null)
            {
                Debug.LogWarning("[HomePlanetUniformLightingSetup] mdl_HomePlanet がシーンに見つかりません。HomeScene を開いてから実行してください。");
                return;
            }

            if (!planet.TryGetComponent<HomePlanetUniformLight>(out _))
            {
                planet.AddComponent<HomePlanetUniformLight>();
            }

            MonoBehaviour applier = null;
            foreach (MonoBehaviour mb in planet.GetComponents<MonoBehaviour>())
            {
                if (mb != null && mb.GetType().Name == "HomePlanetTerrainApplier")
                {
                    applier = mb;
                    break;
                }
            }

            if (applier != null)
            {
                SerializedObject so = new SerializedObject(applier);

                SerializedProperty grass = so.FindProperty("_grassMaterials");
                if (grass != null && grass.isArray && grass.arraySize >= 2)
                {
                    // 配列の並びは _grassMeshes と対応（0: SM_Plant_Ground_A, 1: SM_Plant_Ground_B）。
                    // 元の割り当ては 0: mat_Scatter_Stone / 1: mat_Scatter_Foliage。
                    grass.GetArrayElementAtIndex(0).objectReferenceValue = stone;
                    grass.GetArrayElementAtIndex(1).objectReferenceValue = foliage;
                }

                SerializedProperty crystalBase = so.FindProperty("_crystalBaseMaterial");
                if (crystalBase != null) crystalBase.objectReferenceValue = stone;

                so.ApplyModifiedProperties();
                EditorUtility.SetDirty(applier);
            }

            EditorSceneManager.MarkSceneDirty(planet.scene);
        }
    }
}

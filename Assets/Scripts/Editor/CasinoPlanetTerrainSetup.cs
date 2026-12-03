using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class CasinoPlanetTerrainSetup
{
    private const string ShaderName = "Custom/SpaceCasino/CasinoPlanetTerrain";
    private const string FbxPath =
        "Assets/Models/PlanetCasino/Terrain/mdl_CasinoPlanet_Terrain.fbx";
    private const string MaterialFolder = "Assets/Models/PlanetCasino/Materials";

    /// <summary>
    /// materialLocation=External 時に Unity が FBX の隣へ自動生成する抽出先。掃除対象。
    /// </summary>
    private const string AutoExtractedMaterialFolder =
        "Assets/Models/PlanetCasino/Terrain/Materials";
    private const int ExpectedMaterialCount = 12;
    private const int ExpectedMeshFilterCount = 14;
    private const int ExpectedTriangleCount = 18642;

    /// <summary>
    /// 旧 RegimeMonument シェーダーのプロパティ。新シェーダーには存在しないため掃除する。
    /// </summary>
    private static readonly string[] ObsoleteFloatProperties =
    {
        "_BgmReactStrength",
        "_PulseSpeed",
        "_PulseAmount"
    };

    // 配色方針: 岩・崖・惑星ベースはくすませ、ゲームエリアの床と発光トリムだけ彩度を上げる。
    // 権力軸（Gate_Plaza / Eye_Tower_Base）は金/黒/血赤を維持し、緑の惑星の中で異質に浮かせる。
    private static readonly MaterialDefinition[] MaterialDefinitions =
    {
        // 惑星ベース: くすんだ苔緑。崖ほどではない緩やかな地層を薄く乗せる
        new()
        {
            FbxMaterialName = "Planet_Base",
            AssetName = "mat_CasinoPlanet_Base",
            BaseColorHtml = "#2E4728",
            RimColorHtml = "#5A7A4A",
            RimIntensity = 0.08f,
            ChiselStrength = 0.35f,
            ChiselScale = 6f,
            StrataStrength = 0.45f,
            StrataScale = 0.9f
        },

        // 主動線: 岩を切り出して敷いた道。ブロック目地＋ノミ跡を最も強く出す
        new()
        {
            FbxMaterialName = "Main_Path",
            AssetName = "mat_CasinoPlanet_MainPath",
            BaseColorHtml = "#4A4136",
            RimColorHtml = "#6B5C4A",
            RimIntensity = 0.06f,
            BlockStrength = 1f,
            BlockScale = 1.2f,
            BlockAspect = 2f,
            BlockGroutWidth = 0.045f,
            BlockGroutDarken = 0.55f,
            BlockValueJitter = 0.18f,
            ChiselStrength = 0.3f,
            ChiselScale = 22f
        },

        // 中央ハブ: 最も加工度が高い場所。目地を細かく揃え、むらを抑えて研磨感を出す
        new()
        {
            FbxMaterialName = "Central_Hub",
            AssetName = "mat_CasinoPlanet_CentralHub",
            BaseColorHtml = "#5A5248",
            RimColorHtml = "#7A6E5C",
            RimIntensity = 0.06f,
            BlockStrength = 0.85f,
            BlockScale = 2.2f,
            BlockAspect = 1.5f,
            BlockGroutWidth = 0.03f,
            BlockGroutDarken = 0.45f,
            BlockValueJitter = 0.08f,
            ChiselStrength = 0.14f,
            ChiselScale = 30f
        },

        // 査閲広場: 権力軸。黒石の大判スラブ。配色は独裁リデザインのまま維持する
        new()
        {
            FbxMaterialName = "Gate_Plaza",
            AssetName = "mat_CasinoPlanet_GatePlaza",
            BaseColorHtml = "#101018",
            RimColorHtml = "#D11410",
            RimIntensity = 0.15f,
            BlockStrength = 0.9f,
            BlockScale = 0.7f,
            BlockAspect = 1f,
            BlockGroutWidth = 0.035f,
            BlockGroutDarken = 0.6f,
            BlockValueJitter = 0.06f,
            ChiselStrength = 0.12f,
            ChiselScale = 20f
        },

        // カードエリア床: 青。細かいタイル敷き＋低い定常発光で夜側でも読み取れるようにする
        new()
        {
            FbxMaterialName = "Card_Deck_Floor",
            AssetName = "mat_CasinoPlanet_CardDeckFloor",
            BaseColorHtml = "#1E5CC8",
            EmissionColorHtml = "#1240A0",
            EmissionIntensity = 0.35f,
            RimColorHtml = "#1E5CC8",
            RimIntensity = 0.05f,
            BlockStrength = 0.7f,
            BlockScale = 3f,
            BlockAspect = 1f,
            BlockGroutWidth = 0.05f,
            BlockGroutDarken = 0.5f,
            BlockValueJitter = 0.1f,
            ChiselStrength = 0.1f,
            ChiselScale = 30f
        },

        // ルーレットエリア床: 赤
        new()
        {
            FbxMaterialName = "Roulette_Ring_Floor",
            AssetName = "mat_CasinoPlanet_RouletteRingFloor",
            BaseColorHtml = "#B4243A",
            EmissionColorHtml = "#8C1224",
            EmissionIntensity = 0.35f,
            RimColorHtml = "#B4243A",
            RimIntensity = 0.05f,
            BlockStrength = 0.7f,
            BlockScale = 3f,
            BlockAspect = 1f,
            BlockGroutWidth = 0.05f,
            BlockGroutDarken = 0.5f,
            BlockValueJitter = 0.1f,
            ChiselStrength = 0.1f,
            ChiselScale = 30f
        },

        // チンチロエリア床: 翡翠緑。惑星ベースの苔緑と混ざらないよう彩度を上げて青みを足す
        new()
        {
            FbxMaterialName = "Chinchiro_Corner_Floor",
            AssetName = "mat_CasinoPlanet_ChinchiroCornerFloor",
            BaseColorHtml = "#12A85E",
            EmissionColorHtml = "#0A7A42",
            EmissionIntensity = 0.35f,
            RimColorHtml = "#12A85E",
            RimIntensity = 0.05f,
            BlockStrength = 0.7f,
            BlockScale = 3f,
            BlockAspect = 1f,
            BlockGroutWidth = 0.05f,
            BlockGroutDarken = 0.5f,
            BlockValueJitter = 0.1f,
            ChiselStrength = 0.1f,
            ChiselScale = 30f
        },

        // 監視塔の基部: 権力軸。琥珀色の定常発光を維持し、走査アニメは付けない
        new()
        {
            FbxMaterialName = "Eye_Tower_Base",
            AssetName = "mat_CasinoPlanet_EyeTowerBase",
            BaseColorHtml = "#1C1C30",
            EmissionColorHtml = "#FFB03A",
            EmissionIntensity = 0.35f,
            RimColorHtml = "#D11410",
            RimIntensity = 0.15f,
            BlockStrength = 0.9f,
            BlockScale = 0.9f,
            BlockAspect = 1f,
            BlockGroutWidth = 0.035f,
            BlockGroutDarken = 0.6f,
            BlockValueJitter = 0.06f,
            ChiselStrength = 0.12f,
            ChiselScale = 20f
        },

        // ポータル基部: 発光寄り。走査を低速・幅広にして落ち着いた明滅にする
        new()
        {
            FbxMaterialName = "Portal_Base",
            AssetName = "mat_CasinoPlanet_PortalBase",
            BaseColorHtml = "#1A2050",
            EmissionColorHtml = "#4A5CFF",
            EmissionIntensity = 0.6f,
            RimColorHtml = "#4A5CFF",
            RimIntensity = 0.1f,
            BlockStrength = 0.5f,
            BlockScale = 2f,
            BlockAspect = 1f,
            BlockGroutWidth = 0.04f,
            BlockGroutDarken = 0.5f,
            BlockValueJitter = 0.1f,
            ChiselStrength = 0.1f,
            ChiselScale = 26f,
            FlowIntensity = 1.2f,
            FlowSpeed = 0.12f,
            FlowTiling = 6f,
            FlowWidth = 0.35f,
            FlowFalloff = 1.5f,
            BreathSpeed = 0.9f,
            BreathAmount = 0.12f
        },

        // 発光トリム: 流れる光（ランニングライト）＋呼吸。本作業の主役
        // 通路が明るすぎたので、地の発光と流れる光をどちらも落として落ち着かせている。
        // Bloom は threshold 0.9 なので、EmissionIntensity を 1.0 未満まで下げると
        // 光のにじみが完全に消えてトリムがただの塗りになる。1.4 はその手前の値。
        new()
        {
            FbxMaterialName = "Emissive_Trim",
            AssetName = "mat_CasinoPlanet_EmissiveTrim",
            BaseColorHtml = "#FFB03A",
            EmissionColorHtml = "#FFB03A",
            EmissionIntensity = 1.4f,
            RimColorHtml = "#FFB03A",
            RimIntensity = 0.1f,
            FlowIntensity = 1.2f,
            FlowSpeed = 0.35f,
            FlowTiling = 8f,
            FlowWidth = 0.25f,
            FlowFalloff = 2f,
            BreathSpeed = 1.2f,
            BreathAmount = 0.18f
        },

        // 崖・外周面: 層状岩盤。半径が変化する切り立った面に地層が現れる
        new()
        {
            FbxMaterialName = "Cliff_or_Outer_Surface",
            AssetName = "mat_CasinoPlanet_Cliff",
            BaseColorHtml = "#3A342C",
            RimColorHtml = "#6B5C4A",
            RimIntensity = 0.06f,
            ChiselStrength = 0.4f,
            ChiselScale = 10f,
            StrataStrength = 0.7f,
            StrataScale = 1.6f,
            StrataSharpness = 2.5f
        },

        // 植え込み: 惑星ベースより濃い苔と土。ノミ跡ノイズを強めて有機的にする
        new()
        {
            FbxMaterialName = "Planting_Bed",
            AssetName = "mat_CasinoPlanet_PlantingBed",
            BaseColorHtml = "#22381C",
            RimColorHtml = "#4A6B3E",
            RimIntensity = 0.08f,
            ChiselStrength = 0.55f,
            ChiselScale = 26f,
            StrataStrength = 0.2f,
            StrataScale = 2f
        }
    };

    [MenuItem("Tools/SpaceCasino/Casino Planet Terrain Setup")]
    private static void Setup()
    {
        try
        {
            EnsureMaterialFolder();

            var shader = Shader.Find(ShaderName);
            if (shader == null)
            {
                Debug.LogError($"カジノ惑星地形セットアップ: シェーダーが見つかりません: {ShaderName}");
                return;
            }

            var materials = CreateOrUpdateMaterials(shader);
            AssetDatabase.SaveAssets();

            if (!ConfigureImporterAndRemapMaterials(materials))
            {
                return;
            }

            ValidateSetup(materials.Count);
        }
        catch (Exception exception)
        {
            Debug.LogError($"カジノ惑星地形セットアップ中に例外が発生しました: {exception}");
        }
    }

    private static void EnsureMaterialFolder()
    {
        if (!AssetDatabase.IsValidFolder(MaterialFolder))
        {
            AssetDatabase.CreateFolder("Assets/Models/PlanetCasino", "Materials");
        }
    }

    private static Dictionary<string, Material> CreateOrUpdateMaterials(Shader shader)
    {
        var materials = new Dictionary<string, Material>(ExpectedMaterialCount);

        foreach (var definition in MaterialDefinitions)
        {
            var materialPath = $"{MaterialFolder}/{definition.AssetName}.mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
            if (material == null)
            {
                material = new Material(shader);
                AssetDatabase.CreateAsset(material, materialPath);
            }
            else
            {
                material.shader = shader;
            }

            ApplyMaterialProperties(material, definition);
            RemoveObsoleteProperties(material);
            EditorUtility.SetDirty(material);
            materials.Add(definition.FbxMaterialName, material);
        }

        return materials;
    }

    private static void ApplyMaterialProperties(
        Material material,
        MaterialDefinition definition)
    {
        var baseColor = ParseHtmlColor(definition.BaseColorHtml);
        var emissionColor = string.IsNullOrEmpty(definition.EmissionColorHtml)
            ? new Color(0f, 0f, 0f, 1f)
            : ParseHtmlColor(definition.EmissionColorHtml);

        material.SetColor("_BaseColor", baseColor);
        material.SetColor(
            "_ShadowColor",
            new Color(baseColor.r * 0.35f, baseColor.g * 0.35f, baseColor.b * 0.35f, 1f));
        material.SetColor(
            "_MidColor",
            new Color(baseColor.r * 0.65f, baseColor.g * 0.65f, baseColor.b * 0.65f, 1f));
        material.SetFloat("_AmbientFloor", 0.5f);
        material.SetFloat("_ShadeThreshold", 0.35f);
        material.SetFloat("_MidThreshold", 0.65f);
        material.SetFloat("_ShadeSoftness", 0.05f);
        // 地形ではトゥーンスペキュラを切る。
        // 明るい _SpecColor をそのまま使うと、半径100mの滑らかな球面では
        // dot(N,H) が閾値を超える範囲が角度25°相当の巨大なキャップになり、惑星の一角が真っ白に飛ぶ。
        // 閾値を上げても球面では帯が大きいままなので、色を黒にして無効化する。
        material.SetColor("_SpecColor", new Color(0f, 0f, 0f, 1f));
        material.SetFloat("_SpecThreshold", 0.985f);
        material.SetFloat("_SpecSmoothness", 0.01f);
        material.SetColor("_RimColor", ParseHtmlColor(definition.RimColorHtml));
        material.SetFloat("_RimPower", 2.5f);
        material.SetFloat("_RimIntensity", definition.RimIntensity);

        // 切り出しブロック目地
        material.SetFloat("_BlockStrength", definition.BlockStrength);
        material.SetFloat("_BlockScale", definition.BlockScale);
        material.SetFloat("_BlockAspect", definition.BlockAspect);
        material.SetFloat("_BlockGroutWidth", definition.BlockGroutWidth);
        material.SetFloat("_BlockGroutDarken", definition.BlockGroutDarken);
        material.SetFloat("_BlockValueJitter", definition.BlockValueJitter);

        // ノミ跡ノイズ
        material.SetFloat("_ChiselStrength", definition.ChiselStrength);
        material.SetFloat("_ChiselScale", definition.ChiselScale);

        // 地層縞
        material.SetFloat("_StrataStrength", definition.StrataStrength);
        material.SetFloat("_StrataScale", definition.StrataScale);
        material.SetFloat("_StrataSharpness", definition.StrataSharpness);

        // 発光と走査アニメ
        material.SetColor("_EmissionColor", emissionColor);
        material.SetFloat("_EmissionIntensity", definition.EmissionIntensity);
        material.SetFloat("_FlowIntensity", definition.FlowIntensity);
        material.SetFloat("_FlowSpeed", definition.FlowSpeed);
        material.SetFloat("_FlowTiling", definition.FlowTiling);
        material.SetFloat("_FlowWidth", definition.FlowWidth);
        material.SetFloat("_FlowFalloff", definition.FlowFalloff);
        material.SetFloat("_FlowLatitudeMix", definition.FlowLatitudeMix);
        material.SetFloat("_BreathSpeed", definition.BreathSpeed);
        material.SetFloat("_BreathAmount", definition.BreathAmount);

        // CasinoPlanetTerrain シェーダーは _EMISSION キーワードを参照しないため、
        // キーワード操作は行わず GI フラグだけを設定する
        material.globalIlluminationFlags = definition.EmissionIntensity > 0f
            ? MaterialGlobalIlluminationFlags.RealtimeEmissive
            : MaterialGlobalIlluminationFlags.EmissiveIsBlack;
    }

    /// <summary>
    /// 旧 RegimeMonument シェーダー由来で、新シェーダーが参照しなくなったプロパティを
    /// serialized property から削除する。shader 差し替えだけでは値が残り続けるため。
    /// </summary>
    private static void RemoveObsoleteProperties(Material material)
    {
        var serializedObject = new SerializedObject(material);
        var floats = serializedObject.FindProperty("m_SavedProperties.m_Floats");
        if (floats == null || !floats.isArray)
        {
            return;
        }

        var removed = false;
        for (var index = floats.arraySize - 1; index >= 0; index--)
        {
            var entry = floats.GetArrayElementAtIndex(index);
            var nameProperty = entry.FindPropertyRelative("first");
            if (nameProperty == null)
            {
                continue;
            }

            if (System.Array.IndexOf(ObsoleteFloatProperties, nameProperty.stringValue) < 0)
            {
                continue;
            }

            floats.DeleteArrayElementAtIndex(index);
            removed = true;
        }

        if (removed)
        {
            serializedObject.ApplyModifiedPropertiesWithoutUndo();
        }
    }

    private static Color ParseHtmlColor(string htmlColor)
    {
        if (ColorUtility.TryParseHtmlString(htmlColor, out var color))
        {
            return color;
        }

        throw new InvalidOperationException($"色コードを解釈できません: {htmlColor}");
    }

    private static bool ConfigureImporterAndRemapMaterials(
        IReadOnlyDictionary<string, Material> materials)
    {
        if (AssetImporter.GetAtPath(FbxPath) is not ModelImporter importer)
        {
            Debug.LogError($"カジノ惑星地形セットアップ: ModelImporter を取得できません: {FbxPath}");
            return false;
        }

        importer.isReadable = true;
        importer.materialImportMode =
            ModelImporterMaterialImportMode.ImportViaMaterialDescription;
        // External にすると Unity が FBX 隣に Materials/ を自動生成してマテリアルを抽出し、
        // 抽出物が externalObjects リマップより優先されてしまう。
        // 埋め込みのまま（InPrefab）リマップを効かせるのが正しい運用。
        importer.materialLocation = ModelImporterMaterialLocation.InPrefab;
        importer.materialName = ModelImporterMaterialName.BasedOnMaterialName;
        importer.materialSearch = ModelImporterMaterialSearch.Everywhere;

        foreach (var definition in MaterialDefinitions)
        {
            var identifier = new AssetImporter.SourceAssetIdentifier(
                typeof(Material),
                definition.FbxMaterialName);
            importer.AddRemap(identifier, materials[definition.FbxMaterialName]);
        }

        importer.SaveAndReimport();
        DeleteAutoExtractedMaterialFolder();
        return true;
    }

    /// <summary>
    /// 過去に materialLocation=External で実行した場合に生成される自動抽出フォルダを掃除する。
    /// 残っているとリマップより優先され、URP Lit の仮マテリアルが表示されてしまう。
    /// </summary>
    private static void DeleteAutoExtractedMaterialFolder()
    {
        if (!AssetDatabase.IsValidFolder(AutoExtractedMaterialFolder))
        {
            return;
        }

        AssetDatabase.DeleteAsset(AutoExtractedMaterialFolder);
        AssetDatabase.Refresh();
        AssetDatabase.ImportAsset(FbxPath, ImportAssetOptions.ForceUpdate);
        Debug.Log(
            $"カジノ惑星地形セットアップ: 自動抽出マテリアルフォルダを削除しました: {AutoExtractedMaterialFolder}");
    }

    private static void ValidateSetup(int updatedMaterialCount)
    {
        var report = new StringBuilder();
        var hasError = false;

        report.AppendLine("カジノ惑星地形セットアップ検証結果");
        var materialCountValid = updatedMaterialCount == ExpectedMaterialCount;
        report.AppendLine(
            $"1. 作成／更新マテリアル数: {updatedMaterialCount} / 期待値 {ExpectedMaterialCount}");
        hasError |= !materialCountValid;

        var root = AssetDatabase.LoadAssetAtPath<GameObject>(FbxPath);
        if (root == null)
        {
            Debug.LogError($"カジノ惑星地形セットアップ: FBX を再ロードできません: {FbxPath}");
            return;
        }

        var renderers = root.GetComponentsInChildren<MeshRenderer>(true);
        report.AppendLine("2. MeshRenderer の sharedMaterial アセットパス:");
        foreach (var meshRenderer in renderers)
        {
            var materialPath = AssetDatabase.GetAssetPath(meshRenderer.sharedMaterial);
            report.AppendLine($"   {meshRenderer.name}: {materialPath}");

            var isExternalTerrainMaterial =
                materialPath.StartsWith(
                    $"{MaterialFolder}/mat_CasinoPlanet_",
                    StringComparison.Ordinal)
                && materialPath.EndsWith(".mat", StringComparison.Ordinal);
            hasError |= !isExternalTerrainMaterial;
        }

        var meshFilters = root.GetComponentsInChildren<MeshFilter>(true);
        var totalTriangles = 0;
        var allMeshesReadable = true;
        Mesh planetBaseMesh = null;

        foreach (var meshFilter in meshFilters)
        {
            var mesh = meshFilter.sharedMesh;
            if (mesh == null)
            {
                allMeshesReadable = false;
                continue;
            }

            allMeshesReadable &= mesh.isReadable;
            if (mesh.isReadable)
            {
                totalTriangles += mesh.triangles.Length / 3;
            }

            if (string.Equals(meshFilter.name, "Planet_Base", StringComparison.Ordinal))
            {
                planetBaseMesh = mesh;
            }
        }

        report.AppendLine(
            $"3. MeshFilter 数: {meshFilters.Length} / 期待値 {ExpectedMeshFilterCount}, "
            + $"合計 tris: {totalTriangles:N0} / 期待値 {ExpectedTriangleCount:N0}");
        hasError |= meshFilters.Length != ExpectedMeshFilterCount;
        hasError |= totalTriangles != ExpectedTriangleCount;

        report.AppendLine($"4. 全メッシュ isReadable: {allMeshesReadable}");
        hasError |= !allMeshesReadable;

        if (planetBaseMesh == null || !planetBaseMesh.isReadable)
        {
            report.AppendLine("5. Planet_Base の頂点距離: 取得できません");
            hasError = true;
        }
        else
        {
            var minRadius = float.PositiveInfinity;
            var maxRadius = float.NegativeInfinity;
            foreach (var vertex in planetBaseMesh.vertices)
            {
                var radius = vertex.magnitude;
                minRadius = Mathf.Min(minRadius, radius);
                maxRadius = Mathf.Max(maxRadius, radius);
            }

            // 頂点座標は float のため 100 をわずかに超える（実測 100.0000153）。
            // 浮動小数点誤差で検証全体が失敗しないよう許容誤差を設ける
            const float radiusTolerance = 0.001f;
            report.AppendLine(
                $"5. Planet_Base の頂点距離 |v|: 最小 {minRadius:F6}, 最大 {maxRadius:F6} "
                + "（期待値 99.92〜100.00、許容誤差 ±0.001）");
            hasError |= minRadius < 99.92f - radiusTolerance
                || maxRadius > 100f + radiusTolerance;
        }

        var rootScale = root.transform.localScale;
        report.AppendLine($"6. ルート localScale: {rootScale} / 期待値 (1.00, 1.00, 1.00)");
        hasError |= !Approximately(rootScale, Vector3.one);

        if (hasError)
        {
            Debug.LogError(report.ToString());
        }
        else
        {
            Debug.Log(report.ToString());
        }
    }

    private static bool Approximately(Vector3 left, Vector3 right)
    {
        return Mathf.Approximately(left.x, right.x)
            && Mathf.Approximately(left.y, right.y)
            && Mathf.Approximately(left.z, right.z);
    }

    /// <summary>
    /// 地形マテリアル1件ぶんの定義。既定値は「模様なし・発光なし」で、
    /// 必要な項目だけオブジェクト初期化子で上書きする運用にしている。
    /// </summary>
    private sealed class MaterialDefinition
    {
        public string FbxMaterialName;
        public string AssetName;
        public string BaseColorHtml;

        /// <summary>null または空文字で発光なし。</summary>
        public string EmissionColorHtml;
        public float EmissionIntensity;

        // リム。血赤は権力軸（Gate_Plaza / Eye_Tower_Base）専用の記号として扱い、
        // 他の面は素材に馴染む色と低い強度にして遠景の赤被りを防ぐ
        public string RimColorHtml = "#6B5C4A";
        public float RimIntensity = 0.06f;

        // 切り出しブロック目地（BlockStrength = 0 で無効）
        public float BlockStrength;
        public float BlockScale = 1.2f;
        public float BlockAspect = 2f;
        public float BlockGroutWidth = 0.045f;
        public float BlockGroutDarken = 0.55f;
        public float BlockValueJitter = 0.18f;

        // ノミ跡ノイズ（ChiselStrength = 0 で無効）
        public float ChiselStrength;
        public float ChiselScale = 18f;

        // 地層縞（StrataStrength = 0 で無効）
        public float StrataStrength;
        public float StrataScale = 1.5f;
        public float StrataSharpness = 2f;

        // 流れる光（FlowIntensity = 0 で無効）。
        // FlowTiling は経度一周を分割する数なので、継ぎ目を出さないため整数を設定すること
        public float FlowIntensity;
        public float FlowSpeed = 0.35f;
        public float FlowTiling = 8f;
        public float FlowWidth = 0.25f;
        public float FlowFalloff = 2f;
        public float FlowLatitudeMix;

        // 発光の呼吸（BreathAmount = 0 で無効）
        public float BreathSpeed = 1.2f;
        public float BreathAmount;
    }
}

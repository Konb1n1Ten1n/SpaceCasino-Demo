using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using SpaceCasino.PlanetEnvironment;

/// <summary>
/// カジノ惑星のクリスタルを屈折シェーダーへ移行するためのセットアップ。
/// マテリアルとプレハブの張り替えはすべてこのメニューを権威ソースとする。
/// 設置プレハブも散布クリスタルと同じマテリアルへ統一する。専用だった
/// mat_Env_Crystal はどこからも参照されなくなったが、アセット自体は
/// 意図的に未使用のまま残してある（削除は別途判断する）。
/// </summary>
public static class CasinoPlanetCrystalSetup
{
    private const string ShaderName = "Custom/SpaceCasino/CasinoPlanetCrystal";

    private const string ScatterMaterialFolder =
        "Assets/Models/PlanetCasino/Materials/Scatter";

    /// <summary>
    /// 設置プレハブの結晶サブメッシュに使う散布マテリアル。
    /// 旧 mat_Env_Crystal（BaseColor 0.30,0.24,0.58）に最も近い色味がこの紫
    /// （0.34,0.20,0.55）なので、統一による色の変化を最小にできる。同一ではない。
    /// </summary>
    private const string PlacedCrystalMaterialName = "mat_Scatter_Crystal_Purple";

    private const string PrefabFolder =
        "Assets/Models/PlanetCasino/Environment/Prefabs";

    private static readonly string[] CrystalPrefabNames =
    {
        "pfb_SM_Crystal_S",
        "pfb_SM_Crystal_M",
        "pfb_SM_Crystal_L",
        "pfb_SM_CrystalCluster_M",
        "pfb_SM_CrystalCluster_L"
    };

    /// <summary>色ごとの見た目設定。</summary>
    private struct CrystalTint
    {
        public string MaterialName;
        public Color BaseColor;
        public Color InteriorColor;
        public Color CoreColor;
    }

    private static readonly CrystalTint[] ScatterTints =
    {
        new CrystalTint
        {
            MaterialName  = "mat_Scatter_Crystal_Blue",
            BaseColor     = new Color(0.18f, 0.33f, 0.62f, 1f),
            InteriorColor = new Color(0.05f, 0.12f, 0.30f, 1f),
            CoreColor     = new Color(0.25f, 0.55f, 1.00f, 1f)
        },
        new CrystalTint
        {
            MaterialName  = "mat_Scatter_Crystal_Green",
            BaseColor     = new Color(0.16f, 0.46f, 0.30f, 1f),
            InteriorColor = new Color(0.04f, 0.20f, 0.12f, 1f),
            CoreColor     = new Color(0.30f, 1.00f, 0.55f, 1f)
        },
        new CrystalTint
        {
            MaterialName  = "mat_Scatter_Crystal_Purple",
            BaseColor     = new Color(0.34f, 0.20f, 0.55f, 1f),
            InteriorColor = new Color(0.14f, 0.06f, 0.26f, 1f),
            CoreColor     = new Color(0.70f, 0.35f, 1.00f, 1f)
        },
        new CrystalTint
        {
            MaterialName  = "mat_Scatter_Crystal_Red",
            BaseColor     = new Color(0.55f, 0.14f, 0.12f, 1f),
            InteriorColor = new Color(0.26f, 0.04f, 0.03f, 1f),
            CoreColor     = new Color(1.00f, 0.28f, 0.20f, 1f)
        }
    };

    [MenuItem("Tools/SpaceCasino/Casino Planet Crystal Setup")]
    public static void Setup()
    {
        Shader shader = Shader.Find(ShaderName);
        if (shader == null)
        {
            Debug.LogError($"[CrystalSetup] シェーダーが見つからない: {ShaderName}");
            return;
        }

        int updated = 0;

        // ── 散布マテリアル4枚を差し替える ──
        for (int i = 0; i < ScatterTints.Length; i++)
        {
            CrystalTint tint = ScatterTints[i];
            string path = $"{ScatterMaterialFolder}/{tint.MaterialName}.mat";
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                Debug.LogError($"[CrystalSetup] マテリアルが無い: {path}");
                continue;
            }

            ApplyCrystalMaterial(material, shader, tint);
            EditorUtility.SetDirty(material);
            updated++;
        }

        // ── 設置プレハブに載せる散布マテリアルを取り出す ──
        // 専用マテリアルは持たせない。散布クリスタルと完全に同じ実体を共有する
        string placedMaterialPath =
            $"{ScatterMaterialFolder}/{PlacedCrystalMaterialName}.mat";
        Material placedMaterial =
            AssetDatabase.LoadAssetAtPath<Material>(placedMaterialPath);
        if (placedMaterial == null)
        {
            // 上の散布ループでも同じパスを読んでいるのでエラーは既に出ている。
            // ここで return すると SaveAssets とキャプチャ要求の追加まで飛ぶので、
            // プレハブの張り替えだけを飛ばして後段は通す
            Debug.LogError($"[CrystalSetup] マテリアルが無い: {placedMaterialPath}");
        }

        // ── プレハブのサブメッシュ1 を張り替える ──
        int prefabUpdated = 0;
        for (int i = 0; placedMaterial != null && i < CrystalPrefabNames.Length; i++)
        {
            string path = $"{PrefabFolder}/{CrystalPrefabNames[i]}.prefab";
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
            {
                Debug.LogError($"[CrystalSetup] プレハブが無い: {path}");
                continue;
            }

            if (!prefab.TryGetComponent(out MeshRenderer renderer))
            {
                renderer = prefab.GetComponentInChildren<MeshRenderer>(true);
            }

            if (renderer == null)
            {
                Debug.LogError($"[CrystalSetup] MeshRenderer が無い: {path}");
                continue;
            }

            List<Material> materials = new List<Material>(renderer.sharedMaterials);
            if (materials.Count < 2)
            {
                Debug.LogError(
                    $"[CrystalSetup] サブメッシュが2枚未満: {path} ({materials.Count})");
                continue;
            }

            // サブメッシュ0 は土台の岩。触らない
            materials[1] = placedMaterial;
            renderer.sharedMaterials = materials.ToArray();
            EditorUtility.SetDirty(prefab);
            prefabUpdated++;
        }

        // ── 開いているシーンにキャプチャ要求コンポーネントを1個だけ置く ──
        AddCaptureRequesterToOpenScene();

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        Debug.Log(
            $"[CrystalSetup] 完了。マテリアル {updated} 枚 / プレハブ {prefabUpdated} 個を更新した。");
    }

    private static void ApplyCrystalMaterial(Material material, Shader shader, CrystalTint tint)
    {
        // シェーダーを差し替えても旧シェーダーのプロパティは .mat に残る。
        // 見た目に効く値はここで明示的に全部書き込むこと
        material.shader = shader;

        material.SetColor("_BaseColor", tint.BaseColor);
        material.SetColor("_InteriorColor", tint.InteriorColor);
        material.SetColor("_CoreColor", tint.CoreColor);

        // 屈折はもっと大きくずらさないと歪みとして知覚できない
        material.SetFloat("_RefractionStrength", 1.4f);
        material.SetFloat("_Ior", 1.55f);
        material.SetFloat("_Dispersion", 0.08f);
        material.SetFloat("_MaxScreenOffset", 0.12f);

        // ★吸収は必ず低く保つこと。ガラス質に見せるにはここが最重要。
        //   実測: 0.30 で中央が背景から 0.14 ずれて濁る。0.08 なら 0.03 まで縮まり
        //   背景がほぼそのまま透ける（＝ガラス）。1.0 を超えると厚み 2m で
        //   背景の 95% 以上が吸収されて消え、「透けて歪む」要件を満たせなくなる
        material.SetFloat("_AbsorptionDensity", 0.08f);
        material.SetFloat("_MaxThickness", 2.0f);

        material.SetFloat("_InteriorSteps", 8f);
        material.SetFloat("_NoiseScale", 3.5f);
        material.SetFloat("_LayerScale", 9.0f);
        material.SetFloat("_LayerSharpness", 2.5f);
        // 内包物は光路長に加算されるので、増やすと吸収を上げたのと同じ＝濁る
        material.SetFloat("_InclusionAmount", 0.12f);
        // 「うっすら発光」の量。実測で背景に対し +0.08 程度の暖色の持ち上げになる。
        // 0.6 を超えると発光が背景を塗りつぶして不透明に見え始める
        material.SetFloat("_CoreEmissionIntensity", 0.22f);
        material.SetFloat("_CoreFalloff", 2.5f);

        // 縁だけ光らせる。Power を下げると面の中央まで反射が乗って濁る
        material.SetFloat("_FresnelPower", 5.0f);
        material.SetFloat("_FresnelIntensity", 0.8f);
        // ★白 + 閾値 0.90 だと、低ポリの平らな面が丸ごと閾値を超えて真っ白に塗られ、
        //   実測で (0.068, 0.088, 0.127) の青白い持ち上げ＝乳白さの最大要因になる。
        //   閾値を上げて色を落とし、ハイライトを面の一部に絞ること
        material.SetColor("_SpecColor", new Color(0.35f, 0.35f, 0.35f, 1f));
        material.SetFloat("_SpecThreshold", 0.97f);
        material.SetFloat("_SpecSmoothness", 0.012f);

        // 血の赤いリムは球面のグレージングで全体を赤く染めてしまうため、非常に弱くする
        material.SetColor("_RimColor", new Color(0.82f, 0.08f, 0.06f, 1f));
        material.SetFloat("_RimPower", 2.5f);
        material.SetFloat("_RimIntensity", 0.05f);

        material.SetFloat("_PulseSpeed", 1.5f);
        material.SetFloat("_PulseAmount", 0.15f);
        material.SetFloat("_BgmReactStrength", 0f);

        // ── 自律キラキラ（実光源に依存しない宝石の輝き）──
        // 太陽や街灯には一切反応させない設計なので、昼夜・日陰・惑星上の位置に
        // 関係なく常に同じようにキラキラする。強度はここを起点に Inspector で詰める。
        // ★ノイズによる微細グリントは「ざらつき」に見えるため撤去済み。
        //   キラキラは面ごとのファセット反射だけで作る
        material.SetColor("_SparkleColor", new Color(1.00f, 0.96f, 0.90f, 1f));
        material.SetFloat("_FacetSparkleIntensity", 1.1f);
        material.SetFloat("_FacetSparkleSharpness", 24f);
        material.SetFloat("_SparkleSpeed", 2.2f);
        // Bloom の暴走防止の上限。1.0 まで下げれば HDR のにじみが実質無効になる
        material.SetFloat("_SparkleHdrCap", 2.2f);

        material.SetFloat("_DetailNearDistance", 25f);
        material.SetFloat("_DetailFarDistance", 70f);

        // 散布は Graphics.RenderMeshInstanced で描くため必須
        material.enableInstancing = true;
    }

    private static void AddCaptureRequesterToOpenScene()
    {
        CrystalRefractionCaptureRequester existing =
            Object.FindFirstObjectByType<CrystalRefractionCaptureRequester>(
                FindObjectsInactive.Include);
        if (existing != null)
        {
            Debug.Log("[CrystalSetup] キャプチャ要求コンポーネントは既にある。");
            return;
        }

        EnvScatterRenderer scatter =
            Object.FindFirstObjectByType<EnvScatterRenderer>(FindObjectsInactive.Include);
        if (scatter == null)
        {
            Debug.LogWarning(
                "[CrystalSetup] EnvScatterRenderer が見つからない。"
                + " CrystalRefractionCaptureRequester を手動で配置すること。");
            return;
        }

        Undo.AddComponent<CrystalRefractionCaptureRequester>(scatter.gameObject);
        EditorSceneManager.MarkSceneDirty(scatter.gameObject.scene);
        Debug.Log(
            $"[CrystalSetup] {scatter.gameObject.name} に"
            + " CrystalRefractionCaptureRequester を追加した。");
    }
}

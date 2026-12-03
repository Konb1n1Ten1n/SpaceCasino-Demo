#if UNITY_EDITOR

using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using SpaceCasino.PlanetEnvironment;

/// <summary>
/// カジノ惑星の未舗装面を緑化する。散布の実体は
/// <see cref="CasinoPlanetEnvironmentScatter"/> が担当し、ここでは
/// 「何を・どのくらいの密度で・どこを疎にして撒くか」だけを決める。
/// </summary>
public static class CasinoPlanetEnvironmentGreening
{
    /// <summary>散布先の ScriptableObject。</summary>
    public const string FieldAssetPath =
        "Assets/SOdata/Environment/EnvScatterField_CasinoPlanet.asset";

    private const string ScatterMaterialFolder =
        "Assets/Models/PlanetCasino/Materials/Scatter";

    /// <summary>惑星の歩ける天面の緯度範囲（実測: Planet_Base は 26.68〜90）。</summary>
    private static readonly Vector2 PlanetCapLatRange = new Vector2(26.5f, 90f);

    /// <summary>権力軸（門 lon 90 ⇔ 極 ⇔ チンチロ／ポータル lon −90）の経度。</summary>
    private static readonly float[] PowerAxisLongitudes = { 90f, -90f };

    /// <summary>権力軸の疎にする幅（度）。</summary>
    private const float PowerAxisHalfWidthDeg = 14f;

    /// <summary>権力軸の中心の密度。0 にすると軸が不自然に禿げるので少し残す。</summary>
    private const float PowerAxisMinDensity = 0.18f;

    /// <summary>
    /// 散布の濃さ。ユーザー選択は「基本高密度・権力軸だけ疎」なので既定は Dense。
    /// </summary>
    public enum Density
    {
        /// <summary>疎。エリアの縁や広場まわりの緩衝帯に使う。</summary>
        Sparse,

        /// <summary>中。</summary>
        Normal,

        /// <summary>密。未舗装面の既定。</summary>
        Dense
    }

    private static Material Load(string materialName)
    {
        Material material = AssetDatabase.LoadAssetAtPath<Material>(
            $"{ScatterMaterialFolder}/{materialName}.mat");
        if (material == null)
        {
            Debug.LogError(
                $"[CasinoPlanetEnvironmentGreening] 散布用マテリアルが見つかりません: {materialName}");
        }

        return material;
    }

    /// <summary>散布先の SO を取得する。無ければ作る。</summary>
    public static EnvScatterFieldSO GetOrCreateField()
    {
        EnvScatterFieldSO field =
            AssetDatabase.LoadAssetAtPath<EnvScatterFieldSO>(FieldAssetPath);
        if (field != null)
        {
            return field;
        }

        if (!AssetDatabase.IsValidFolder("Assets/SOdata/Environment"))
        {
            AssetDatabase.CreateFolder("Assets/SOdata", "Environment");
        }

        field = ScriptableObject.CreateInstance<EnvScatterFieldSO>();
        AssetDatabase.CreateAsset(field, FieldAssetPath);
        AssetDatabase.SaveAssets();
        return field;
    }

    /// <summary>
    /// 自然物の種一式を作る。
    ///
    /// ⚠️ 大物（IsLarge）の MinSpacing は全て同じ値に揃えてある。
    /// 間隔がばらばらだと、最も小さい間隔の種が先に飽和して盤面を埋め、
    /// それより大きい間隔を要求する種が1個も入らなくなる（実測で
    /// クリスタル L が 0 個になった）。**希少性は Weight で決めること。**
    /// </summary>
    public static List<CasinoPlanetEnvironmentScatter.ScatterKind> BuildNatureKinds(
        Density density)
    {
        Material foliage = Load("mat_Scatter_Foliage");
        Material stone = Load("mat_Scatter_Stone");
        Material wood = Load("mat_Scatter_Wood");
        Material crystalBlue = Load("mat_Scatter_Crystal_Blue");
        Material crystalPurple = Load("mat_Scatter_Crystal_Purple");
        Material crystalGreen = Load("mat_Scatter_Crystal_Green");

        // 濃さは最小間隔で決める。草は 0.62m で約 1.75 個/m²（実測）。
        //
        // 大物の間隔は「森」の密度を決める。樹木の樹冠は直径 2〜3m なので
        // **4.5m 間隔で林立させると森として読める**（8m だと 1本/101m² で疎林にしかならない）。
        float grassSpacing;
        float largeSpacing;
        switch (density)
        {
            case Density.Sparse:
                grassSpacing = 1.20f;
                largeSpacing = 9f;
                break;
            case Density.Normal:
                grassSpacing = 0.85f;
                largeSpacing = 6.5f;
                break;
            default:
                grassSpacing = 0.62f;

                // 樹冠は直径2〜3m あるので、3.0m 間隔だと枝が重なり合う密林になる。
                // 当たり判定は幹だけ（半径0.2m）なので、この密度でも歩ける。
                largeSpacing = 3.0f;
                break;
        }

        Material[] plantMaterials = { stone, foliage };
        Material[] treeMaterials = { wood, foliage };

        return new List<CasinoPlanetEnvironmentScatter.ScatterKind>
        {
            // ── 地被（当たり判定なし）──
            Kind("SM_Plant_Ground_A", 48f, grassSpacing, 0.40f, false,
                "grass", plantMaterials, 0.75f, 1.55f),
            Kind("SM_Plant_Ground_B", 48f, grassSpacing, 0.40f, false,
                "grass", plantMaterials, 0.75f, 1.55f),

            // ── 小さな発光クリスタル（当たり判定なし）──
            Kind("SM_Crystal_S", 3f, grassSpacing * 5.6f, 0.60f, false,
                "rock", new[] { stone, crystalBlue }, 0.70f, 1.30f),

            // ── 大物（クラスタ BoxCollider の対象・影あり）──
            //
            // ⚠️ グループ内の MinSpacing は必ず揃える。1m でも差があると、
            // 間隔の小さい種が先に盤面を飽和させて、大きい種が1個も入らなくなる
            // （実測: 樹木7m が飽和してクリスタル8m が 0 個）。
            // **希少性は Weight だけで決めること。**
            //
            // 「森」にするため樹木の重みを圧倒的に大きくしてある（樹木 : クリスタル ≒ 9 : 1）。
            // ⚠️ スケールの上限は「樹冠の直径 × Scale ≤ largeSpacing」に収める。
            // 間隔はグループ内で揃える必要がある（違えると小さい種が飽和して
            // 大きい種が0個になる）ので、代わりに樹冠側を抑えて重なりを防ぐ。
            // ⚠️ 除数は「軸平行 bounds の幅」ではなく **ピボット周りの掃引直径**。
            // yaw がランダムなので、回したときに一番張り出す径で見ないと重なる。
            // 実測の掃引直径: Cone 2.10 / Sphere 2.70 / Palm 3.44
            Kind("SM_Tree_Cone_A", 42f, largeSpacing, 2.00f, true,
                "large", treeMaterials, 0.80f, largeSpacing / 2.10f),
            Kind("SM_Tree_Sphere_A", 30f, largeSpacing, 2.00f, true,
                "large", treeMaterials, 0.80f, largeSpacing / 2.70f),
            Kind("SM_Tree_Palm_A", 18f, largeSpacing, 2.00f, true,
                "large", treeMaterials, 0.78f, largeSpacing / 3.44f),

            Kind("SM_Crystal_M", 4.5f, largeSpacing, 1.20f, true,
                "large", new[] { stone, crystalPurple }, 0.80f, 1.25f),
            Kind("SM_CrystalCluster_M", 3.0f, largeSpacing, 1.40f, true,
                "large", new[] { stone, crystalGreen }, 0.80f, 1.25f),
            Kind("SM_Crystal_L", 1.6f, largeSpacing, 1.80f, true,
                "large", new[] { stone, crystalBlue }, 0.90f, 1.35f),
            Kind("SM_CrystalCluster_L", 1.2f, largeSpacing, 1.80f, true,
                "large", new[] { stone, crystalPurple }, 0.85f, 1.20f)
        };
    }

    private static CasinoPlanetEnvironmentScatter.ScatterKind Kind(
        string prefabName,
        float weight,
        float minSpacing,
        float clearance,
        bool isLarge,
        string spacingGroup,
        Material[] materials,
        float scaleMin,
        float scaleMax)
    {
        return new CasinoPlanetEnvironmentScatter.ScatterKind
        {
            PrefabName = prefabName,
            Weight = weight,
            MinSpacing = minSpacing,
            Clearance = clearance,
            IsLarge = isLarge,
            SpacingGroup = spacingGroup,
            MaterialOverrides = materials,
            ScaleRange = new Vector2(scaleMin, scaleMax),

            // 通路の縁からの離隔の下限。実際には
            // `ColliderRadius × Scale + 0.15m` と比べて大きいほうが使われる。
            // 当たり判定は幹サイズ（半径0.2m前後）なので 0.55m で通路を侵さない。
            // 0.9m だと外周の細い緑地帯（最小2.6m幅）に樹木が1本も入らず、
            // リムの森が4か所で途切れた。
            TerrainClearance = isLarge ? 0.55f : 0f,

            // 完全直立だと機械的に整列して見える。樹木は幹が太いので控えめに、
            // 草と岩は大きめに倒す。
            MaxTiltDeg = isLarge ? 3f : 7f
        };
    }

    /// <summary>
    /// 権力軸（門 ⇔ 極 ⇔ ポータル）沿いだけ密度を落とす。
    /// 「余白＝寂しさ」の演出を殺さずに、それ以外は全面緑化するための重み。
    /// </summary>
    public static float PowerAxisDensity(float latDeg, float lonDeg)
    {
        float nearest = float.MaxValue;
        for (int i = 0; i < PowerAxisLongitudes.Length; i++)
        {
            float delta = Mathf.Abs(
                Mathf.DeltaAngle(lonDeg, PowerAxisLongitudes[i]));

            // 極に近いほど同じ経度差でも実距離が縮むので、緯度で補正して
            // 軸の「幅」が地表の実寸で一定になるようにする。
            float scaled = delta * Mathf.Cos(latDeg * Mathf.Deg2Rad);
            nearest = Mathf.Min(nearest, scaled);
        }

        if (nearest >= PowerAxisHalfWidthDeg)
        {
            return 1f;
        }

        float t = Mathf.Clamp01(nearest / PowerAxisHalfWidthDeg);
        return Mathf.Lerp(PowerAxisMinDensity, 1f, t * t);
    }

    /// <summary>惑星全体の未舗装面を緑化する。</summary>
    [MenuItem(
        "Tools/SpaceCasino/Casino Planet Environment/Scatter/9. Greening (惑星全体)")]
    public static void BuildGreening()
    {
        EnvScatterFieldSO field = GetOrCreateField();

        CasinoPlanetEnvironmentScatter.ScatterRequest request =
            new CasinoPlanetEnvironmentScatter.ScatterRequest
            {
                AreaName = "Greening",
                GroupPrefix = "Greening",

                // 候補は球全体に撒くので、天面（球の約 27%）に必要な数の
                // 逆算が要る。天面の未舗装部を 0.62m 間隔で埋めるには
                // 実測で 100万候補あたり約 2,700個/1,546m² が出る。
                CandidateCount = 14000000,
                Seed = 20260727,
                LatRange = PlanetCapLatRange,
                LonRange = new Vector2(-180f, 180f),
                MaxSlopeDeg = 25f,

                // ⚠️ 樹木の間隔（4.5m）より短くすること。連結距離のほうが長いと
                // 森全体が単連結でひと繋がりになり、惑星をまたぐ巨大な
                // BoxCollider が1個できてしまう。
                ClusterLinkDistance = 2.5f,
                GenerateColliders = true,
                DensityWeight = PowerAxisDensity,
                Kinds = BuildNatureKinds(Density.Dense)
            };

        CasinoPlanetEnvironmentScatter.Bake(field, request);
    }

    /// <summary>
    /// 縁石の外〜汀線までの法面（`Outer_Surface`）に岩とクリスタルを撒く。
    ///
    /// この帯は弧長5.3〜8.6m あって装飾ゼロだったため、
    /// 「緑 → 素の岩 → 白い波泡」という硬い3段の境界になっていた。
    /// 傾斜36度の法面なので、通常の緑化（傾斜25度まで）では1本も乗らない。
    /// </summary>
    [MenuItem(
        "Tools/SpaceCasino/Casino Planet Environment/Scatter/10. Rim Rocks (法面)")]
    public static void BuildRimRocks()
    {
        EnvScatterFieldSO field = GetOrCreateField();
        Material stone = Load("mat_Scatter_Stone");
        Material crystalBlue = Load("mat_Scatter_Crystal_Blue");
        Material crystalGreen = Load("mat_Scatter_Crystal_Green");
        Material foliage = Load("mat_Scatter_Foliage");

        List<CasinoPlanetEnvironmentScatter.ScatterKind> kinds =
            new List<CasinoPlanetEnvironmentScatter.ScatterKind>
            {
                Kind("SM_Plant_Ground_B", 30f, 1.10f, 0.40f, false,
                    "rimGrass", new[] { stone, foliage }, 0.60f, 1.00f),
                Kind("SM_Crystal_S", 14f, 2.20f, 0.50f, false,
                    "rimRock", new[] { stone, crystalBlue }, 0.70f, 1.20f),
                Kind("SM_Crystal_M", 4f, 5.0f, 0.90f, false,
                    "rimRock", new[] { stone, crystalGreen }, 0.70f, 1.10f)
            };

        // 法面には当たり判定を作らない（歩けない斜面なので不要）。
        for (int i = 0; i < kinds.Count; i++)
        {
            kinds[i].TerrainClearance = 0.35f;
            kinds[i].MaxTiltDeg = 10f;
        }

        CasinoPlanetEnvironmentScatter.ScatterRequest request =
            new CasinoPlanetEnvironmentScatter.ScatterRequest
            {
                AreaName = "RimRocks",
                GroupPrefix = "RimRocks",
                CandidateCount = 2500000,
                Seed = 20260728,

                // ⚠️ 実測: 半径97.2m以上かつ傾斜42度以下の法面は **緯度24.4〜34.8** に
                // 分布する。19〜28.5 だと円周の22%にしか帯が入らず、残り78%が
                // 素の斜面のまま残った（軌道から黒いリングとして見える）。
                LatRange = new Vector2(24.0f, 35.5f),
                LonRange = new Vector2(-180f, 180f),

                // 法面は約36度。緑化の 25 度では1本も乗らない。
                MaxSlopeDeg = 42f,

                // 海面は半径 96.50 ちょうど。0.7m の余裕を見て切る。
                MinSurfaceRadius = 97.2f,

                // 34〜36度の斜面なので、姿勢を面へ完全に追従させないと底面が浮く。
                SurfaceAlignWeight = 1.0f,
                GenerateColliders = false,
                ScatterableSurfaceNames = new[] { "Outer_Surface" },
                Kinds = kinds
            };

        CasinoPlanetEnvironmentScatter.Bake(field, request);
    }

    /// <summary>緑化を全て取り除く。</summary>
    [MenuItem(
        "Tools/SpaceCasino/Casino Planet Environment/Scatter/Clear Greening")]
    public static void ClearGreening()
    {
        EnvScatterFieldSO field =
            AssetDatabase.LoadAssetAtPath<EnvScatterFieldSO>(FieldAssetPath);
        if (field == null)
        {
            return;
        }

        // ⚠️ 法面パス（RimRocks）も消す。片方だけ消すと「全消し」したつもりで
        // SO に残り、焼き直しで二重になる。
        field.EditorRemoveGroups(
            group => group != null
                && group.SourceName != null
                && (group.SourceName.StartsWith("Greening/")
                    || group.SourceName.StartsWith("RimRocks/")));
        EditorUtility.SetDirty(field);
        AssetDatabase.SaveAssets();

        foreach (string areaName in new[] { "Greening", "RimRocks" })
        {
            GameObject areaRoot = HomeSceneHierarchy.FindActive(
                $"/PlanetCasino_Terrain/Environment/{areaName}");
            if (areaRoot != null)
            {
                Undo.DestroyObjectImmediate(areaRoot);
            }
        }

        EnvScatterRenderer[] renderers =
            Object.FindObjectsByType<EnvScatterRenderer>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < renderers.Length; i++)
        {
            if (renderers[i] != null && renderers[i].Field == field)
            {
                renderers[i].Rebuild();
            }
        }

        Debug.Log("[CasinoPlanetEnvironmentGreening] 緑化を削除した。");
    }
}

#endif

using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

// LOD1/LOD2レンダラーに割り当てられたfbx埋め込みの仮マテリアルを、
// 対応するLOD0レンダラーのマテリアルへ差し替えるエディタツール。
// BuildObjectLODApplier で LODGroup を適用済みのプレハブが対象。
//
// ⚠️ 対応付けはレンダラー名ではなく「メッシュ形状(ルート基準のAABB)」で行う。
//    デシメーションツールは Blender の連番サフィックスを振り直すため、
//    名前一致(連番サフィックス除去を含む)では別のパーツに紐づくことがある。
//    実際に fbx_mdl_PlasmaFountain では LOD2 で水盤と水面のマテリアルが入れ替わり、
//    水盤が透明な青の水マテリアルで描かれて遠景が真っ青になっていた。
//    デシメーションは頂点を間引くだけで外形はほぼ保つので、AABB は名前より遥かに信頼できる。
static class BuildObjectLODMaterialSimplifier
{
    /// <summary>
    /// 2番目の候補がこの倍率以内のコストなら「形状で区別できていない」とみなして警告する。
    /// 実測では正しい対応のコストは 1e-5 未満、取り違えのコストは 1e-2 台なので十分に離れている。
    /// </summary>
    private const float AmbiguityCostRatio = 4f;

    /// <summary>これを超えるコストは、対応するLOD0パーツが無い(形状が作り直された)とみなして警告する。</summary>
    private const float NoCounterpartCost = 0.05f;

    internal enum MaterialSimplifyOutcome
    {
        Applied,
        SkippedNoLodGroup,
        SkippedNoLod1,
        SkippedNoLod0Material,
        SkippedNoRenderer
    }

    internal readonly struct MaterialSimplifyResult
    {
        public readonly string Path;
        public readonly MaterialSimplifyOutcome Outcome;
        public readonly string Message;

        public MaterialSimplifyResult(string path, MaterialSimplifyOutcome outcome, string message)
        {
            Path = path;
            Outcome = outcome;
            Message = message;
        }
    }

    /// <summary>ルート基準のAABBを添えたレンダラー1件ぶんの情報。</summary>
    private readonly struct RendererGeometry
    {
        public readonly Renderer Renderer;
        public readonly Vector3 Center;
        public readonly Vector3 Extents;

        public RendererGeometry(Renderer renderer, Vector3 center, Vector3 extents)
        {
            Renderer = renderer;
            Center = center;
            Extents = extents;
        }
    }

    /// <summary>LOD1以降のレンダラー1件に対して求めた「あるべきマテリアル配列」。</summary>
    private readonly struct ResolvedAssignment
    {
        public readonly Renderer Renderer;
        public readonly Material[] Materials;

        public ResolvedAssignment(Renderer renderer, Material[] materials)
        {
            Renderer = renderer;
            Materials = materials;
        }
    }

    [MenuItem("Tools/SpaceCasino/BuildObject/Simplify LOD Materials")]
    static void SimplifyLodMaterials()
    {
        var guids = AssetDatabase.FindAssets("t:Prefab", new[] { BuildObjectLODApplier.TargetRoot });
        var results = SimplifyMaterialsForPrefabs(guids.Select(AssetDatabase.GUIDToAssetPath));
        LogResults(results);
    }

    // 指定されたプレハブだけを対象に、LOD1以降の各レンダラーへ、形状が対応するLOD0レンダラーのマテリアルを割り当てる。
    // dryRun=trueの場合、プレハブ保存を行わず結果のみを返す(プレビュー用)。
    internal static List<MaterialSimplifyResult> SimplifyMaterialsForPrefabs(IEnumerable<string> paths, bool dryRun = false)
    {
        var prefabPaths = paths.Distinct().ToList();
        var results = new List<MaterialSimplifyResult>();
        var warnings = new List<string>();

        foreach (string path in prefabPaths)
            results.Add(SimplifyMaterialsForPrefab(path, warnings, dryRun));

        if (!dryRun)
            AssetDatabase.SaveAssets();

        if (warnings.Count > 0)
            Debug.LogWarning($"[BuildObjectLODMaterial] 形状の対応付けに注意が必要: {warnings.Count}件\n" + string.Join("\n", warnings));

        return results;
    }

    // LOD1以降の全レンダラーが、形状の対応するLOD0レンダラーと同じマテリアルを持っているか。
    internal static bool IsMaterialsSimplified(GameObject root)
    {
        if (root == null) return false;

        LODGroup lodGroup = root.GetComponentInChildren<LODGroup>(true);
        if (lodGroup == null) return false;

        LOD[] lods = lodGroup.GetLODs();
        if (lods.Length < 2) return false;

        List<ResolvedAssignment> assignments = ResolveAssignments(lods, root.transform, null, null);
        if (assignments == null) return false;

        // 対象レンダラーが1件も無いプレハブは「揃える対象が無い＝揃っている」とみなす。
        // false を返すとバッチ処理のたびに拾われ続けて SkippedNoRenderer を吐く。
        if (assignments.Count == 0) return true;

        foreach (ResolvedAssignment assignment in assignments)
        {
            Material[] current = assignment.Renderer.sharedMaterials;
            Material[] desired = assignment.Materials;
            if (current.Length != desired.Length) return false;

            for (int slot = 0; slot < current.Length; slot++)
            {
                if (current[slot] != desired[slot]) return false;
            }
        }

        return true;
    }

    internal static void LogResults(IReadOnlyList<MaterialSimplifyResult> results)
    {
        var applied = results.Where(r => r.Outcome == MaterialSimplifyOutcome.Applied).ToList();
        var skipped = results.Where(r => r.Outcome != MaterialSimplifyOutcome.Applied).ToList();

        Debug.Log($"[BuildObjectLODMaterial] 適用完了: {applied.Count}件\n" + string.Join("\n", applied.Select(FormatResult)));
        if (skipped.Count > 0)
            Debug.LogWarning($"[BuildObjectLODMaterial] スキップ: {skipped.Count}件\n" + string.Join("\n", skipped.Select(FormatResult)));
    }

    static MaterialSimplifyResult SimplifyMaterialsForPrefab(string path, List<string> warnings, bool dryRun)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(path);

        try
        {
            LODGroup lodGroup = root.GetComponentInChildren<LODGroup>(true);
            if (lodGroup == null)
                return new MaterialSimplifyResult(path, MaterialSimplifyOutcome.SkippedNoLodGroup, "LODGroupなし");

            LOD[] lods = lodGroup.GetLODs();
            if (lods.Length < 2)
                return new MaterialSimplifyResult(path, MaterialSimplifyOutcome.SkippedNoLod1, "LOD1が存在しません");

            List<ResolvedAssignment> assignments = ResolveAssignments(lods, root.transform, warnings, path);
            if (assignments == null)
                return new MaterialSimplifyResult(path, MaterialSimplifyOutcome.SkippedNoLod0Material, "LOD0にメッシュ付きレンダリングがありません");

            if (assignments.Count == 0)
                return new MaterialSimplifyResult(path, MaterialSimplifyOutcome.SkippedNoRenderer, "対象レンダリングなし");

            if (dryRun)
                return new MaterialSimplifyResult(path, MaterialSimplifyOutcome.Applied, "[ドライラン] LODマテリアルをLOD0に合わせる予定");

            bool dirty = false;
            foreach (ResolvedAssignment assignment in assignments)
            {
                Material[] current = assignment.Renderer.sharedMaterials;
                Material[] desired = assignment.Materials;

                bool changed = current.Length != desired.Length;
                if (!changed)
                {
                    for (int slot = 0; slot < current.Length; slot++)
                    {
                        if (current[slot] != desired[slot])
                        {
                            changed = true;
                            break;
                        }
                    }
                }

                if (!changed) continue;

                assignment.Renderer.sharedMaterials = desired;
                dirty = true;
            }

            if (!dirty)
                return new MaterialSimplifyResult(path, MaterialSimplifyOutcome.Applied, "変更なし(既にLOD0と一致)");

            PrefabUtility.SaveAsPrefabAsset(root, path);
            return new MaterialSimplifyResult(path, MaterialSimplifyOutcome.Applied, "LODマテリアルをLOD0に合わせました");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    /// <summary>
    /// LOD1以降の各レンダラーに対して「形状が対応するLOD0レンダラーのマテリアル配列」を求める。
    /// LOD0にメッシュ付きレンダリングが1つも無い場合だけ null を返す。
    /// warnings / path に null を渡すと警告を記録しない(状態判定用)。
    /// </summary>
    static List<ResolvedAssignment> ResolveAssignments(LOD[] lods, Transform root, List<string> warnings, string path)
    {
        Matrix4x4 rootInverse = root.worldToLocalMatrix;
        var skipped = new List<string>();

        List<RendererGeometry> lod0 = CollectGeometry(lods[0], rootInverse, skipped);
        if (lod0.Count == 0) return null;

        if (warnings != null && skipped.Count > 0)
            warnings.Add($"{path} : LOD0 の {string.Join(" / ", skipped)} はメッシュを引けず対応付けの候補から外しました");

        // コストをプレハブの大きさで割って無次元化する。小物と建物で同じしきい値を使えるようにするため。
        float referenceSize = CalculateReferenceSize(lod0);
        float referenceSqr = Mathf.Max(0.0001f, referenceSize * referenceSize);

        var assignments = new List<ResolvedAssignment>();

        for (int levelIndex = 1; levelIndex < lods.Length; levelIndex++)
        {
            skipped.Clear();
            List<RendererGeometry> level = CollectGeometry(lods[levelIndex], rootInverse, skipped);

            if (warnings != null && skipped.Count > 0)
                warnings.Add($"{path} : {string.Join(" / ", skipped)} (LOD{levelIndex}) はメッシュを引けずマテリアルを更新できませんでした");

            if (level.Count == 0) continue;

            int[] matched = MatchToLod0(level, lod0, referenceSqr, warnings, path, levelIndex);

            for (int i = 0; i < level.Count; i++)
            {
                int sourceIndex = matched[i];
                if (sourceIndex < 0) continue;

                Renderer target = level[i].Renderer;
                Material[] source = lod0[sourceIndex].Renderer.sharedMaterials;
                int slotCount = target.sharedMaterials.Length;
                if (slotCount == 0 || source.Length == 0) continue;

                var desired = new Material[slotCount];
                for (int slot = 0; slot < slotCount; slot++)
                {
                    // サブメッシュ数が段で変わることがあるので、足りないぶんは巡回させる
                    desired[slot] = source[slot % source.Length];
                }

                assignments.Add(new ResolvedAssignment(target, desired));
            }
        }

        return assignments;
    }

    /// <summary>
    /// 形状コストの小さい組から貪欲に1対1で確定させる。
    /// LOD0 より段のレンダラーが多い場合、余ったぶんは最近傍へ(重複を許して)割り当てる。
    /// </summary>
    static int[] MatchToLod0(
        List<RendererGeometry> level,
        List<RendererGeometry> lod0,
        float referenceSqr,
        List<string> warnings,
        string path,
        int levelIndex)
    {
        int levelCount = level.Count;
        int sourceCount = lod0.Count;

        var cost = new float[levelCount, sourceCount];
        for (int i = 0; i < levelCount; i++)
        {
            for (int j = 0; j < sourceCount; j++)
            {
                cost[i, j] = ((level[i].Center - lod0[j].Center).sqrMagnitude
                    + (level[i].Extents - lod0[j].Extents).sqrMagnitude) / referenceSqr;
            }
        }

        var matched = new int[levelCount];
        for (int i = 0; i < levelCount; i++) matched[i] = -1;

        var sourceUsed = new bool[sourceCount];
        int pairs = Mathf.Min(levelCount, sourceCount);

        for (int step = 0; step < pairs; step++)
        {
            float best = float.MaxValue;
            int bestLevel = -1;
            int bestSource = -1;

            for (int i = 0; i < levelCount; i++)
            {
                if (matched[i] >= 0) continue;
                for (int j = 0; j < sourceCount; j++)
                {
                    if (sourceUsed[j]) continue;
                    if (cost[i, j] >= best) continue;

                    best = cost[i, j];
                    bestLevel = i;
                    bestSource = j;
                }
            }

            if (bestLevel < 0) break;

            matched[bestLevel] = bestSource;
            sourceUsed[bestSource] = true;
        }

        // 余ったレンダラーは重複を許して最近傍へ寄せる(LOD0 より段のパーツが多い場合)
        for (int i = 0; i < levelCount; i++)
        {
            if (matched[i] >= 0) continue;

            float best = float.MaxValue;
            int bestSource = -1;
            for (int j = 0; j < sourceCount; j++)
            {
                if (cost[i, j] >= best) continue;
                best = cost[i, j];
                bestSource = j;
            }

            matched[i] = bestSource;
        }

        if (warnings != null) ReportMatchRisks(level, lod0, cost, matched, warnings, path, levelIndex);
        return matched;
    }

    /// <summary>
    /// 対応付けが怪しい箇所を警告に積む。ここで黙って通すと、まさに今回の
    /// 「LOD2 で水盤と水面が入れ替わって真っ青になる」類の事故が再発するため。
    /// </summary>
    static void ReportMatchRisks(
        List<RendererGeometry> level,
        List<RendererGeometry> lod0,
        float[,] cost,
        int[] matched,
        List<string> warnings,
        string path,
        int levelIndex)
    {
        for (int i = 0; i < level.Count; i++)
        {
            int assigned = matched[i];
            if (assigned < 0)
            {
                warnings.Add($"{path} : {level[i].Renderer.name} (LOD{levelIndex}) は対応するLOD0レンダリングが見つかりませんでした");
                continue;
            }

            float assignedCost = cost[i, assigned];
            if (assignedCost > NoCounterpartCost)
            {
                warnings.Add($"{path} : {level[i].Renderer.name} (LOD{levelIndex}) は形状の一致度が低い"
                    + $"(コスト {assignedCost:0.####})まま {lod0[assigned].Renderer.name} に対応付けました");
            }

            // 2番手が僅差で、しかもマテリアルが違うなら形状だけでは決められていない
            float second = float.MaxValue;
            int secondIndex = -1;
            for (int j = 0; j < lod0.Count; j++)
            {
                if (j == assigned) continue;
                if (cost[i, j] >= second) continue;
                second = cost[i, j];
                secondIndex = j;
            }

            if (secondIndex < 0) continue;
            if (second > (assignedCost * AmbiguityCostRatio) + 0.000001f) continue;
            if (SameMaterials(lod0[assigned].Renderer.sharedMaterials, lod0[secondIndex].Renderer.sharedMaterials)) continue;

            warnings.Add($"{path} : {level[i].Renderer.name} (LOD{levelIndex}) は "
                + $"{lod0[assigned].Renderer.name} と {lod0[secondIndex].Renderer.name} の形状が僅差で、"
                + "マテリアルも異なります。取り違えていないか目視で確認してください");
        }
    }

    static bool SameMaterials(Material[] a, Material[] b)
    {
        if (a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++)
        {
            if (a[i] != b[i]) return false;
        }

        return true;
    }

    /// <summary>
    /// メッシュを引けるレンダラーだけを、ルート基準のAABB付きで集める。
    /// 引けなかったレンダラーの名前は skipped に積む(黙って落とすと今回と同じ「気付けない不具合」になる)。
    /// </summary>
    static List<RendererGeometry> CollectGeometry(LOD lod, Matrix4x4 rootInverse, List<string> skipped)
    {
        var result = new List<RendererGeometry>();
        if (lod.renderers == null) return result;

        foreach (Renderer renderer in lod.renderers)
        {
            if (renderer == null) continue;

            if (!TryGetMesh(renderer, out Mesh mesh))
            {
                skipped?.Add(renderer.name);
                continue;
            }

            Matrix4x4 matrix = rootInverse * renderer.transform.localToWorldMatrix;
            Bounds local = mesh.bounds;
            Vector3 center = local.center;
            Vector3 extents = local.extents;

            // 回転が入っていても正しい値になるよう、AABBの8頂点を移してから取り直す
            Vector3 min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            Vector3 max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            for (int corner = 0; corner < 8; corner++)
            {
                Vector3 point = center + new Vector3(
                    ((corner & 1) != 0) ? extents.x : -extents.x,
                    ((corner & 2) != 0) ? extents.y : -extents.y,
                    ((corner & 4) != 0) ? extents.z : -extents.z);
                Vector3 moved = matrix.MultiplyPoint3x4(point);
                min = Vector3.Min(min, moved);
                max = Vector3.Max(max, moved);
            }

            result.Add(new RendererGeometry(renderer, (min + max) * 0.5f, (max - min) * 0.5f));
        }

        return result;
    }

    /// <summary>
    /// レンダラーから共有メッシュを引く。
    /// ⚠️ SkinnedMeshRenderer は MeshFilter を持たない。BuildObjectLODApplier.CollectMeshRenderers は
    ///    SkinnedMeshRenderer も LOD 構成に含めるので、MeshFilter だけを見ると黙って対象外になる。
    /// </summary>
    static bool TryGetMesh(Renderer renderer, out Mesh mesh)
    {
        if (renderer is SkinnedMeshRenderer skinned)
        {
            mesh = skinned.sharedMesh;
            return mesh != null;
        }

        if (renderer.TryGetComponent<MeshFilter>(out MeshFilter filter))
        {
            mesh = filter.sharedMesh;
            return mesh != null;
        }

        mesh = null;
        return false;
    }

    /// <summary>LOD0 全体の外接AABBの対角長。コストの無次元化に使う。</summary>
    static float CalculateReferenceSize(List<RendererGeometry> lod0)
    {
        Vector3 min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        Vector3 max = new Vector3(float.MinValue, float.MinValue, float.MinValue);

        foreach (RendererGeometry geometry in lod0)
        {
            min = Vector3.Min(min, geometry.Center - geometry.Extents);
            max = Vector3.Max(max, geometry.Center + geometry.Extents);
        }

        return Mathf.Max(0.0001f, (max - min).magnitude);
    }

    static string FormatResult(MaterialSimplifyResult result) => $"{result.Path} ({result.Message})";
}

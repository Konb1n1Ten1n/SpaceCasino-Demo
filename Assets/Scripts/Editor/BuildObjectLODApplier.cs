using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

// 建築オブジェクト(BuildObject)プレハブに、モデルフォルダ内の "* LOD1.fbx" / "* LOD2.fbx" を
// 自動検出して LODGroup を一括適用/更新するエディタツール。
static class BuildObjectLODApplier
{
    internal const string TargetRoot = "Assets/Prefabs/BuildObject";

    // Unityの一般的なLODしきい値(画面占有率)。LOD2未満はLODGroupの仕様により自動的にCulled(非表示)になる。
    internal const float Lod0Threshold = 0.6f;
    internal const float Lod1Threshold = 0.3f;
    internal const float Lod2Threshold = 0.1f;

    // しきい値の上限。1以上にするとその段が一度も表示されなくなる。
    internal const float MaxThreshold = 0.99f;

    // しきい値の下限。BuildObjectBrgCatalog が 0.0001 未満を切り上げるので、それより下は焼き込んでも意味がない。
    internal const float MinThreshold = 0.0001f;

    // 距離換算の基準アスペクト比。実行時の垂直FOVはプレイヤーの解像度比で変わるため、基準を固定しておく。
    internal const float ReferenceAspect = 16f / 9f;
    internal const string ReferenceAspectLabel = "16:9";

    internal enum LodApplyOutcome
    {
        Applied,
        SkippedExisting,
        SkippedNoMesh,
        SkippedNoLodModel
    }

    internal readonly struct LodApplyResult
    {
        public readonly string Path;
        public readonly LodApplyOutcome Outcome;
        public readonly bool HasLod2;
        public readonly string Message;

        public LodApplyResult(string path, LodApplyOutcome outcome, bool hasLod2, string message)
        {
            Path = path;
            Outcome = outcome;
            HasLod2 = hasLod2;
            Message = message;
        }
    }

    internal enum LodUpdateOutcome
    {
        Updated,
        SkippedNoLodGroup,
        SkippedNoMesh,
        SkippedNoLodModel
    }

    internal readonly struct LodUpdateResult
    {
        public readonly string Path;
        public readonly LodUpdateOutcome Outcome;
        public readonly bool HasLod2;
        public readonly string Message;

        public LodUpdateResult(string path, LodUpdateOutcome outcome, bool hasLod2, string message)
        {
            Path = path;
            Outcome = outcome;
            HasLod2 = hasLod2;
            Message = message;
        }
    }

    internal enum LodFadeOutcome
    {
        Applied,
        SkippedNoLodGroup
    }

    internal readonly struct LodFadeResult
    {
        public readonly string Path;
        public readonly LodFadeOutcome Outcome;
        public readonly string Message;

        public LodFadeResult(string path, LodFadeOutcome outcome, string message)
        {
            Path = path;
            Outcome = outcome;
            Message = message;
        }
    }

    internal enum LodThresholdOutcome
    {
        Applied,
        SkippedNoLodGroup,
        SkippedInvalidInput,
        SkippedUnsupportedLevelCount,
        SaveFailed,
        Failed
    }

    internal readonly struct LodThresholdResult
    {
        public readonly string Path;
        public readonly LodThresholdOutcome Outcome;
        public readonly string Message;

        public LodThresholdResult(string path, LodThresholdOutcome outcome, string message)
        {
            Path = path;
            Outcome = outcome;
            Message = message;
        }
    }

    [MenuItem("Tools/SpaceCasino/BuildObject/Apply LOD From Models")]
    static void ApplyLOD()
    {
        var guids = AssetDatabase.FindAssets("t:Prefab", new[] { TargetRoot });
        var results = guids.Select(g => ApplyLodToPrefab(AssetDatabase.GUIDToAssetPath(g))).ToList();
        LogApplyResults(results);
    }

    [MenuItem("Tools/SpaceCasino/BuildObject/Update LOD Models")]
    static void UpdateLOD()
    {
        var guids = AssetDatabase.FindAssets("t:Prefab", new[] { TargetRoot });
        var results = guids.Select(g => UpdateLodToPrefab(AssetDatabase.GUIDToAssetPath(g))).ToList();
        LogUpdateResults(results);
    }

    // 新規にLODGroupを適用する。既にLODGroupがあるプレハブはスキップする(モデル更新はUpdateLodToPrefabを使うこと)。
    // dryRun=trueの場合、プレハブへの保存を行わず結果のみを返す(プレビュー用)。
    internal static LodApplyResult ApplyLodToPrefab(string path, bool dryRun = false)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            if (root.GetComponentInChildren<LODGroup>(true) != null)
                return new LodApplyResult(path, LodApplyOutcome.SkippedExisting, false, "既にLODGroup設定済み");

            Renderer[] lod0Renderers = CollectMeshRenderers(root);
            if (lod0Renderers.Length == 0)
                return new LodApplyResult(path, LodApplyOutcome.SkippedNoMesh, false, "MeshRendererが見つかりません");

            string sourceFolder = FindSourceFolder(root);
            if (sourceFolder == null)
                return new LodApplyResult(path, LodApplyOutcome.SkippedNoMesh, false, "参照元フォルダが特定できません");

            string lod1Path = FindLodModel(sourceFolder, "LOD1");
            if (lod1Path == null)
            {
                string candidates = FormatModelCandidates(sourceFolder);
                return new LodApplyResult(path, LodApplyOutcome.SkippedNoLodModel, false,
                    $"LOD1モデルが見つかりません (フォルダ内モデル: {candidates})");
            }

            string lod2Path = FindLodModel(sourceFolder, "LOD2");
            if (lod2Path == null)
                Debug.LogWarning($"[BuildObjectLOD] {path} : LOD2モデルが見つかりませんでした(LOD1のみで適用します)。フォルダ内モデル: {FormatModelCandidates(sourceFolder)}");

            if (dryRun)
            {
                return new LodApplyResult(path, LodApplyOutcome.Applied, lod2Path != null,
                    $"[ドライラン] LOD1={lod1Path}{(lod2Path != null ? $", LOD2={lod2Path}" : "")} を適用予定");
            }

            var lods = new List<LOD> { new LOD(Lod0Threshold, lod0Renderers) };

            Renderer[] lod1Renderers = InstantiateLodChild(root, lod1Path, "LOD1");
            lods.Add(new LOD(Lod1Threshold, lod1Renderers));

            if (lod2Path != null)
            {
                Renderer[] lod2Renderers = InstantiateLodChild(root, lod2Path, "LOD2");
                lods.Add(new LOD(Lod2Threshold, lod2Renderers));
            }

            LODGroup lodGroup = root.AddComponent<LODGroup>();
            lodGroup.SetLODs(lods.ToArray());
            lodGroup.RecalculateBounds();

            PrefabUtility.SaveAsPrefabAsset(root, path);
            return new LodApplyResult(path, LodApplyOutcome.Applied, lod2Path != null,
                $"LOD1{(lod2Path != null ? "+LOD2" : "")} を適用しました");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    // 既存LODGroupのしきい値(screenRelativeTransitionHeight)・クロスフェード設定(fadeTransitionWidth / fadeMode)は
    // 一切変更せず、LOD1/LOD2のRenderer参照のみをフォルダ内の最新モデルで差し替える。
    // dryRun=trueの場合、プレハブへの保存を行わず結果のみを返す(プレビュー用)。
    internal static LodUpdateResult UpdateLodToPrefab(string path, bool dryRun = false)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            LODGroup lodGroup = root.GetComponentInChildren<LODGroup>(true);
            if (lodGroup == null)
                return new LodUpdateResult(path, LodUpdateOutcome.SkippedNoLodGroup, false,
                    "LODGroupが未適用です(先にApply LOD From Modelsを実行してください)");

            string sourceFolder = FindSourceFolder(root);
            if (sourceFolder == null)
                return new LodUpdateResult(path, LodUpdateOutcome.SkippedNoMesh, false, "参照元フォルダが特定できません");

            string lod1Path = FindLodModel(sourceFolder, "LOD1");
            if (lod1Path == null)
            {
                string candidates = FormatModelCandidates(sourceFolder);
                return new LodUpdateResult(path, LodUpdateOutcome.SkippedNoLodModel, false,
                    $"LOD1モデルが見つかりません (フォルダ内モデル: {candidates})");
            }

            string lod2Path = FindLodModel(sourceFolder, "LOD2");
            if (lod2Path == null)
                Debug.LogWarning($"[BuildObjectLOD] {path} : LOD2モデルが見つかりませんでした。フォルダ内モデル: {FormatModelCandidates(sourceFolder)}");

            if (dryRun)
            {
                return new LodUpdateResult(path, LodUpdateOutcome.Updated, lod2Path != null,
                    $"[ドライラン] LOD1={lod1Path}{(lod2Path != null ? $", LOD2={lod2Path}" : "")} に差し替え予定 (しきい値・クロスフェードは保持)");
            }

            LOD[] existingLods = lodGroup.GetLODs();
            if (existingLods.Length < 2)
                return new LodUpdateResult(path, LodUpdateOutcome.SkippedNoLodGroup, false, "LOD1が存在しません(先にApply LOD From Modelsを実行してください)");

            RemoveExistingGeneratedLodChildren(root, existingLods);

            Renderer[] lod1Renderers = InstantiateLodChild(root, lod1Path, "LOD1");
            existingLods[1].renderers = lod1Renderers;

            if (lod2Path != null)
            {
                Renderer[] lod2Renderers = InstantiateLodChild(root, lod2Path, "LOD2");
                if (existingLods.Length >= 3)
                {
                    existingLods[2].renderers = lod2Renderers;
                    existingLods = existingLods.Take(3).ToArray();
                }
                else
                {
                    var lods = existingLods.ToList();
                    lods.Add(new LOD(Lod2Threshold, lod2Renderers));
                    existingLods = lods.ToArray();
                }
            }
            else if (existingLods.Length > 2)
            {
                existingLods = existingLods.Take(2).ToArray();
            }

            lodGroup.SetLODs(existingLods);
            lodGroup.RecalculateBounds();

            PrefabUtility.SaveAsPrefabAsset(root, path);
            return new LodUpdateResult(path, LodUpdateOutcome.Updated, lod2Path != null,
                $"LOD1{(lod2Path != null ? "+LOD2" : "")} を差し替えました(しきい値・クロスフェードは保持)");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    // LODGroupのfadeMode・全LOD共通のfadeTransitionWidth・animateCrossFadingを一括設定する。
    // LOD1/LOD2のRendererやscreenRelativeTransitionHeight(しきい値)には触れない。
    // dryRun=trueの場合、プレハブへの保存を行わず結果のみを返す(プレビュー用)。
    internal static LodFadeResult SetFadeToPrefab(string path, LODFadeMode fadeMode, float transitionWidth, bool animateCrossFading, bool dryRun = false)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            LODGroup lodGroup = root.GetComponentInChildren<LODGroup>(true);
            if (lodGroup == null)
                return new LodFadeResult(path, LodFadeOutcome.SkippedNoLodGroup,
                    "LODGroupが未適用です(先にApply LOD From Modelsを実行してください)");

            float clampedWidth = Mathf.Clamp01(transitionWidth);

            if (dryRun)
            {
                return new LodFadeResult(path, LodFadeOutcome.Applied,
                    $"[ドライラン] fadeMode={fadeMode}, 遷移幅={clampedWidth:0.00}, animateCrossFading={animateCrossFading} を設定予定");
            }

            LOD[] lods = lodGroup.GetLODs();
            for (int i = 0; i < lods.Length; i++)
                lods[i].fadeTransitionWidth = clampedWidth;

            lodGroup.fadeMode = fadeMode;
            lodGroup.animateCrossFading = animateCrossFading;
            lodGroup.SetLODs(lods);

            PrefabUtility.SaveAsPrefabAsset(root, path);
            return new LodFadeResult(path, LodFadeOutcome.Applied,
                $"fadeMode={fadeMode}, 遷移幅={clampedWidth:0.00}, animateCrossFading={animateCrossFading} を設定しました");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    // 距離入力の妥当性を検証する。問題があればエラー文を、無ければnullを返す。
    internal static string ValidateThresholdDistances(float lod1Distance, float lod2Distance, float cullDistance, float fovDegrees)
    {
        // NaN・無限大は以降の比較を素通りしてしきい値に書き込まれてしまうので、真っ先に弾く。
        if (!float.IsFinite(lod1Distance) || !float.IsFinite(lod2Distance) ||
            !float.IsFinite(cullDistance) || !float.IsFinite(fovDegrees))
            return "距離とFOVには有限の数値を指定してください";

        if (fovDegrees <= 0f || fovDegrees >= 180f)
            return $"FOVが不正です({fovDegrees})。0〜180の範囲で指定してください";

        if (lod1Distance <= 0f || lod2Distance <= 0f || cullDistance <= 0f)
            return "距離は正の値で指定してください";

        // LODGroupはしきい値が降順である前提で段を選ぶ。距離が昇順でないと段が逆転して壊れる。
        if (lod1Distance >= lod2Distance || lod2Distance >= cullDistance)
            return $"距離は昇順で指定してください(LOD1={lod1Distance:0.##}m < LOD2={lod2Distance:0.##}m < 消滅={cullDistance:0.##}m)";

        return null;
    }

    // Unity の LODGroup と同じ式で、切り替え距離(m)を画面占有率のしきい値へ換算する。
    //   relativeHeight = worldSize / (distance × 2 × tan(FOV/2))
    // ⚠️ worldSize は LODGroup.size そのものではなく size × スケール最大成分。
    //    LODGroup.size はローカル空間の値で、Unity も BuildObjectBrgCullJob も
    //    境界距離に lossyScale を掛けている(BuildObjectBrgCullJob.cs の boundary = factor × scale × …)。
    //    スケールを落とすと、ルートを 0.3 倍で置いているプレハブは指定の 0.3 倍の距離で切り替わってしまう。
    // QualitySettings.lodBias = 1(＝最寄りズーム)を基準とする。
    internal static float DistanceToThreshold(float worldSize, float distance, float fovDegrees)
    {
        float halfAngleTan = Mathf.Tan(Mathf.Deg2Rad * fovDegrees * 0.5f);
        float denominator = Mathf.Max(0.0001f, distance * 2f * halfAngleTan);
        return worldSize / denominator;
    }

    // DistanceToThreshold の逆。丸めが起きた段の実効距離をログに出すために使う。
    internal static float ThresholdToDistance(float worldSize, float threshold, float fovDegrees)
    {
        float halfAngleTan = Mathf.Tan(Mathf.Deg2Rad * fovDegrees * 0.5f);
        float denominator = Mathf.Max(0.000001f, threshold * 2f * halfAngleTan);
        return worldSize / denominator;
    }

    // 実行時(BuildObjectBrgRenderer)が境界距離に掛けるのと同じ、スケールの最大成分。
    internal static float MaxAbsScale(Vector3 scale)
    {
        float maxAbs = Mathf.Max(Mathf.Abs(scale.x), Mathf.Max(Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
        return Mathf.Max(0.0001f, maxAbs);
    }

    // 距離(m)で指定した切り替え位置をLODGroupのしきい値へ換算して設定する。
    // Renderer参照・fadeMode・fadeTransitionWidthには一切触れない。
    // 段の割り当ては次のとおり(最終段のしきい値＝オブジェクトが消える距離)。
    //   3段 → [0]=LOD1切替, [1]=LOD2切替, [2]=消滅
    //   2段 → [0]=LOD1切替, [1]=消滅          (LOD2切替の入力は使わない)
    //   1段 → [0]=消滅
    // dryRun=trueの場合、プレハブへの保存を行わず結果のみを返す(プレビュー用)。
    internal static LodThresholdResult SetThresholdsByDistanceToPrefab(
        string path, float lod1Distance, float lod2Distance, float cullDistance, float fovDegrees, bool dryRun = false)
    {
        string inputError = ValidateThresholdDistances(lod1Distance, lod2Distance, cullDistance, fovDegrees);
        if (inputError != null)
            return new LodThresholdResult(path, LodThresholdOutcome.SkippedInvalidInput, inputError);

        GameObject root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            LODGroup lodGroup = root.GetComponentInChildren<LODGroup>(true);
            if (lodGroup == null)
                return new LodThresholdResult(path, LodThresholdOutcome.SkippedNoLodGroup,
                    "LODGroupが未適用です(先にApply LOD From Modelsを実行してください)");

            LOD[] lods = lodGroup.GetLODs();
            if (lods.Length == 0)
                return new LodThresholdResult(path, LodThresholdOutcome.SkippedNoLodGroup, "LOD段がありません");

            if (lods.Length > 3)
                return new LodThresholdResult(path, LodThresholdOutcome.SkippedUnsupportedLevelCount,
                    $"LOD段が{lods.Length}段あります(このツールは3段までのため対象外)");

            // LODGroup.size は RecalculateBounds で決まるローカル空間の外接サイズ。
            // BuildObjectBrgCatalog も同じ値を読んで境界距離を焼き込むため、ここでは再計算せず現在値をそのまま使う
            // (RecalculateBounds を呼ぶと size が動き、焼き込み済みの係数まで変わってしまう)。
            float size = Mathf.Max(0.0001f, lodGroup.size);
            float scale = MaxAbsScale(lodGroup.transform.lossyScale);
            float worldSize = size * scale;

            float[] distances;
            if (lods.Length >= 3)
                distances = new[] { lod1Distance, lod2Distance, cullDistance };
            else if (lods.Length == 2)
                distances = new[] { lod1Distance, cullDistance };
            else
                distances = new[] { cullDistance };

            var thresholds = new float[lods.Length];
            bool clamped = false;
            for (int i = 0; i < lods.Length; i++)
            {
                float raw = DistanceToThreshold(worldSize, distances[i], fovDegrees);
                float value = Mathf.Clamp(raw, MinThreshold, MaxThreshold);

                // Mathf.Approximately は相対誤差なので上限直上の丸めを見逃す。厳密比較で判定する。
                if (value != raw) clamped = true;
                thresholds[i] = value;
            }

            // 丸めの結果しきい値が降順でなくなると LODGroup の段が壊れるので、書き込まずに中止する。
            for (int i = 1; i < thresholds.Length; i++)
            {
                if (thresholds[i] < thresholds[i - 1]) continue;

                string distanceText = string.Join("/", distances.Select(d => d.ToString("0.##")));
                return new LodThresholdResult(path, LodThresholdOutcome.SkippedInvalidInput,
                    $"オブジェクトが大きすぎる(または距離が近すぎる)ためしきい値が降順になりません" +
                    $"(worldSize={worldSize:0.###}, 距離={distanceText}m)");
            }

            string detail = FormatThresholdDetail(distances, thresholds, size, scale, worldSize, fovDegrees, clamped);

            if (dryRun)
                return new LodThresholdResult(path, LodThresholdOutcome.Applied, $"[ドライラン] {detail}");

            for (int i = 0; i < lods.Length; i++)
                lods[i].screenRelativeTransitionHeight = thresholds[i];

            lodGroup.SetLODs(lods);

            PrefabUtility.SaveAsPrefabAsset(root, path, out bool saved);
            if (!saved)
                return new LodThresholdResult(path, LodThresholdOutcome.SaveFailed,
                    "プレハブの保存に失敗しました(読み取り専用・バージョン管理のロックなどを確認してください)");

            // BuildObjectBrgCatalog は size/しきい値の係数を static 辞書に焼き込む。
            // このプロジェクトは DisableDomainReload なので、破棄しないと次の Play でも古い係数が残る。
            // なお Play 実行中の書き換えは反映されない（BuildObjectBrgRenderer が Entry を掴んでいるため）。
            SpaceCasino.PlanetEnvironment.BuildObjectBrgCatalog.ClearCache();

            return new LodThresholdResult(path, LodThresholdOutcome.Applied, detail);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    static string FormatThresholdDetail(
        float[] distances, float[] thresholds, float size, float scale, float worldSize, float fovDegrees, bool clamped)
    {
        var parts = new List<string>();
        for (int i = 0; i < thresholds.Length; i++)
        {
            string label = i == thresholds.Length - 1 ? "消滅" : $"LOD{i + 1}";

            // 丸めが入ると指定距離と実効距離が食い違うので、検算できるよう両方出す。
            float effective = ThresholdToDistance(worldSize, thresholds[i], fovDegrees);
            parts.Add($"{label} 指定{distances[i]:0.##}m→しきい値{thresholds[i]:0.#####}(実効{effective:0.##}m)");
        }

        string suffix = clamped ? " ※0〜1に収まらない段を丸めたため実効距離が指定と異なります" : "";
        return $"しきい値設定 (size={size:0.###}×scale={scale:0.###}={worldSize:0.###}, FOV={fovDegrees:0.#}, " +
               $"lodBias=1・{ReferenceAspectLabel}基準): {string.Join(", ", parts)}{suffix}";
    }

    internal static void LogThresholdResults(IReadOnlyList<LodThresholdResult> results, bool dryRun)
    {
        var applied = results.Where(r => r.Outcome == LodThresholdOutcome.Applied).ToList();
        var skipped = results.Where(r =>
            r.Outcome == LodThresholdOutcome.SkippedNoLodGroup ||
            r.Outcome == LodThresholdOutcome.SkippedInvalidInput ||
            r.Outcome == LodThresholdOutcome.SkippedUnsupportedLevelCount).ToList();
        var failed = results.Where(r =>
            r.Outcome == LodThresholdOutcome.SaveFailed || r.Outcome == LodThresholdOutcome.Failed).ToList();

        // ドライランを書き込みと同じ文面で出すと、サマリ1行だけ見たときに保存済みと誤読される。
        string headline = dryRun ? "しきい値設定[ドライラン・未保存]" : "しきい値設定完了";
        Debug.Log($"[BuildObjectLOD] {headline}: 対象{applied.Count}件 / スキップ{skipped.Count}件 / 失敗{failed.Count}件");

        if (skipped.Count > 0)
            Debug.LogWarning($"[BuildObjectLOD] スキップ: {skipped.Count}件\n" +
                             string.Join("\n", skipped.Select(r => $"{r.Path} ({r.Message})")));

        if (failed.Count > 0)
            Debug.LogError($"[BuildObjectLOD] 失敗: {failed.Count}件\n" +
                           string.Join("\n", failed.Select(r => $"{r.Path} ({r.Message})")));
    }

    internal static void LogApplyResults(IReadOnlyList<LodApplyResult> results)
    {
        var applied = results.Where(r => r.Outcome == LodApplyOutcome.Applied).ToList();
        var skippedExisting = results.Where(r => r.Outcome == LodApplyOutcome.SkippedExisting).ToList();
        var skippedNoMesh = results.Where(r => r.Outcome == LodApplyOutcome.SkippedNoMesh).ToList();
        var skippedNoLodModel = results.Where(r => r.Outcome == LodApplyOutcome.SkippedNoLodModel).ToList();

        Debug.Log($"[BuildObjectLOD] LOD適用完了: {applied.Count}件\n" + string.Join("\n", applied.Select(FormatResult)));
        if (applied.Count > 0)
            Debug.Log("[BuildObjectLOD] LOD適用後は Tools/SpaceCasino/BuildObject/Simplify LOD Materials を実行してください。");

        if (skippedExisting.Count > 0)
            Debug.Log($"[BuildObjectLOD] 既にLODGroup設定済みのためスキップ: {skippedExisting.Count}件\n" + string.Join("\n", skippedExisting.Select(FormatResult)));

        if (skippedNoMesh.Count > 0)
            Debug.LogWarning($"[BuildObjectLOD] MeshRenderer/参照元フォルダが見つからずスキップ: {skippedNoMesh.Count}件\n" + string.Join("\n", skippedNoMesh.Select(FormatResult)));

        if (skippedNoLodModel.Count > 0)
            Debug.LogWarning($"[BuildObjectLOD] LOD1モデルが見つからずスキップ: {skippedNoLodModel.Count}件\n" + string.Join("\n", skippedNoLodModel.Select(FormatResult)));
    }

    internal static void LogUpdateResults(IReadOnlyList<LodUpdateResult> results)
    {
        var updated = results.Where(r => r.Outcome == LodUpdateOutcome.Updated).ToList();
        var skippedNoLodGroup = results.Where(r => r.Outcome == LodUpdateOutcome.SkippedNoLodGroup).ToList();
        var skippedNoMesh = results.Where(r => r.Outcome == LodUpdateOutcome.SkippedNoMesh).ToList();
        var skippedNoLodModel = results.Where(r => r.Outcome == LodUpdateOutcome.SkippedNoLodModel).ToList();

        Debug.Log($"[BuildObjectLOD] LODモデル更新完了: {updated.Count}件\n" + string.Join("\n", updated.Select(FormatResult)));
        if (updated.Count > 0)
            Debug.Log("[BuildObjectLOD] LODモデル更新後は Tools/SpaceCasino/BuildObject/Simplify LOD Materials を再実行してください。");

        if (skippedNoLodGroup.Count > 0)
            Debug.LogWarning($"[BuildObjectLOD] LODGroup未適用のためスキップ: {skippedNoLodGroup.Count}件\n" + string.Join("\n", skippedNoLodGroup.Select(FormatResult)));

        if (skippedNoMesh.Count > 0)
            Debug.LogWarning($"[BuildObjectLOD] 参照元フォルダが見つからずスキップ: {skippedNoMesh.Count}件\n" + string.Join("\n", skippedNoMesh.Select(FormatResult)));

        if (skippedNoLodModel.Count > 0)
            Debug.LogWarning($"[BuildObjectLOD] LOD1モデルが見つからずスキップ: {skippedNoLodModel.Count}件\n" + string.Join("\n", skippedNoLodModel.Select(FormatResult)));
    }

    // MeshRenderer / SkinnedMeshRenderer のみを対象とする(パーティクル等はLOD対象外)
    internal static Renderer[] CollectMeshRenderers(GameObject root)
    {
        var result = new List<Renderer>();
        result.AddRange(root.GetComponentsInChildren<MeshRenderer>(true));
        result.AddRange(root.GetComponentsInChildren<SkinnedMeshRenderer>(true));
        return result.ToArray();
    }

    // 既存メッシュのインポート元アセットパスから、LODモデルが置かれているフォルダを特定する
    internal static string FindSourceFolder(GameObject root)
    {
        foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null) continue;
            string assetPath = AssetDatabase.GetAssetPath(mf.sharedMesh);
            if (string.IsNullOrEmpty(assetPath)) continue;
            return Path.GetDirectoryName(assetPath)?.Replace('\\', '/');
        }

        foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (smr.sharedMesh == null) continue;
            string assetPath = AssetDatabase.GetAssetPath(smr.sharedMesh);
            if (string.IsNullOrEmpty(assetPath)) continue;
            return Path.GetDirectoryName(assetPath)?.Replace('\\', '/');
        }

        return null;
    }

    // フォルダ内から "LOD1" / "LOD2" を含むモデルアセットを検索する
    internal static string FindLodModel(string folder, string lodTag)
    {
        var matches = AssetDatabase.FindAssets("t:Model", new[] { folder })
            .Select(AssetDatabase.GUIDToAssetPath)
            .Where(p => Path.GetFileNameWithoutExtension(p).Replace(" ", "").ToUpperInvariant().Contains(lodTag))
            .ToList();

        if (matches.Count == 0) return null;

        if (matches.Count > 1)
            Debug.LogWarning($"[BuildObjectLOD] {folder} 内に {lodTag} 候補が複数見つかりました。先頭を使用します: {string.Join(", ", matches)}");

        return matches[0];
    }

    internal static IReadOnlyList<string> ListModelAssetNames(string folder)
    {
        return AssetDatabase.FindAssets("t:Model", new[] { folder })
            .Select(AssetDatabase.GUIDToAssetPath)
            .Select(Path.GetFileName)
            .Where(name => !string.IsNullOrEmpty(name))
            .OrderBy(name => name)
            .ToList();
    }

    // LODモデルをプレハブ直下に子として複製し、そのRendererを返す
    static Renderer[] InstantiateLodChild(GameObject root, string modelPath, string label)
    {
        GameObject sourceAsset = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
        GameObject instance = Object.Instantiate(sourceAsset, root.transform);
        instance.name = $"{root.name}_{label}";
        instance.transform.localPosition = Vector3.zero;
        instance.transform.localRotation = Quaternion.identity;
        instance.transform.localScale = Vector3.one;
        SetLayerRecursively(instance, root.layer);
        return CollectMeshRenderers(instance);
    }

    static void RemoveExistingGeneratedLodChildren(GameObject root, LOD[] lods)
    {
        var targets = new HashSet<GameObject>();
        for (int lodIndex = 1; lodIndex < lods.Length; lodIndex++)
        {
            foreach (var renderer in lods[lodIndex].renderers)
            {
                if (renderer == null) continue;
                GameObject directChild = FindDirectChildUnderRoot(root.transform, renderer.transform);
                if (directChild != null && directChild != root)
                    targets.Add(directChild);
            }
        }

        foreach (var target in targets)
            Object.DestroyImmediate(target);
    }

    static GameObject FindDirectChildUnderRoot(Transform root, Transform child)
    {
        Transform current = child;
        while (current != null && current.parent != root)
            current = current.parent;

        return current == null ? null : current.gameObject;
    }

    static string FormatModelCandidates(string folder)
    {
        var candidates = ListModelAssetNames(folder);
        return candidates.Count == 0 ? "なし" : string.Join(", ", candidates);
    }

    static string FormatResult(LodApplyResult result) => $"{result.Path} ({result.Message})";

    static string FormatResult(LodUpdateResult result) => $"{result.Path} ({result.Message})";

    static void SetLayerRecursively(GameObject go, int layer)
    {
        go.layer = layer;
        foreach (Transform child in go.transform)
            SetLayerRecursively(child.gameObject, layer);
    }
}

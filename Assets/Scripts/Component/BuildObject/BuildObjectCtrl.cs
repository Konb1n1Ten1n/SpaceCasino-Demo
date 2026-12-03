using Cysharp.Threading.Tasks;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;

/// <summary>
/// 建築物の配置判定に使うワールド空間の四角形（OBB）
/// </summary>
public struct PlacementJudgeWorldBox
{
    public Vector3 Center;
    public Vector3 HalfExtents;
    public Quaternion Rotation;
}

public class BuildObjectCtrl : MonoBehaviour
{
    /// <summary>
    /// 配置判定用のローカル空間ボックス（Inspector から設定）
    /// </summary>
    [System.Serializable]
    public class PlacementJudgeBox
    {
        [Tooltip("ローカル座標での中心")]
        public Vector3 Center = Vector3.zero;

        [Tooltip("ローカル座標でのサイズ")]
        public Vector3 Size = Vector3.one;
    }

    [SerializeField] BuildEffectCtrl m_BuildEffectCtrl;

    [SerializeField] float m_TargetOutlineWidth = 4.0f;
    [SerializeField] Vector3 m_SurfacePlacementEulerOffset;
    [SerializeField] bool m_AllowsNpcPassThrough;
    [SerializeField] bool m_BlocksNpcNavigation = true;
    [SerializeField] bool m_EnableNpcTraceMovement;
    [SerializeField] bool m_AttractsNpcWanderDestination;
    [SerializeField, Range(0f, 1f)] float m_NpcApproachChance = 0.8f;
    [SerializeField, Min(0f)] float m_NpcApproachMinDistance = 1.5f;
    [SerializeField, Min(0f)] float m_NpcApproachMaxDistance = 4.0f;
    [SerializeField, Min(0f)] float m_NpcLeaveDistance = 8.0f;
    [SerializeField, Min(0f)] float m_NpcTraceRadius = 4.0f;
    [SerializeField, Range(0f, 1f)] float m_NpcTraceBlend = 0.65f;
    [SerializeField] Vector3 m_NpcTraceLocalDirection = Vector3.forward;
    [SerializeField] bool m_AffectsNpcPathCost;
    [SerializeField, Range(0.05f, 1f)] float m_NpcPathCostMultiplier = 1.0f;
    [SerializeField, Min(0f)] float m_NpcPathCostRadius = 4.0f;

    [Header("配置判定（NPC用トリガーとは独立した四角形判定）")]
    [Tooltip("配置判定に使うボックス（ローカル座標）。未設定の場合はレンダラー／非トリガーコライダーの境界から自動算出する")]
    [SerializeField] List<PlacementJudgeBox> m_PlacementJudgeBoxes = new List<PlacementJudgeBox>();
    [Tooltip("有効にすると配置判定・NPC通行遮断の対象から除外される（床デカール等、重なりを許可したいオブジェクト用）")]
    [SerializeField] bool m_ExcludeFromPlacementJudge;

    [Tooltip("配置判定の水平範囲を、オブジェクト底面から一定高さの帯にあるメッシュだけで算出する。" +
             "木の樹冠や街灯の笠を不可範囲から外すための設定。右クリック選択の判定には影響しない。")]
    [SerializeField] bool m_UseFootprintJudge = true;

    [Tooltip("フットプリント帯の高さ（ルートのローカル単位）。底面からこの高さまでにあるメッシュだけで" +
             "水平範囲を決める。0 以下にすると帯を使わず従来どおり階層全体で判定する。")]
    [SerializeField, Min(0f)] float m_FootprintHeight = 1.5f;

    // 自動算出したローカル境界のキャッシュ（プレイ中のみ保持。形状は実行中に変化しない想定）
    bool m_HasCachedFullBounds;
    Bounds m_CachedFullLocalBounds;
    bool m_HasCachedFootprintBounds;
    Bounds m_CachedFootprintLocalBounds;

    // 右クリック選択用に「レンダラー／非トリガーコライダー単位」へ分割したローカルボックスのキャッシュ（プレイ中のみ）
    bool m_HasCachedSelectionBoxes;
    readonly List<Bounds> m_CachedSelectionLocalBoxes = new List<Bounds>();

    /// <summary>
    /// 右クリック選択で持てる分割ボックスの上限。分割数が増えるほどレイ判定の回数と可視化の線が
    /// 増えるので青天井にはしない。
    /// ⚠️ 超えた場合は全体を1個の AABB にまとめ直す＝今回直したはずの「緩い判定」へ戻る。
    ///    黙って劣化させないよう、超えたら Editor で警告を出す（同じ相手には一度だけ）。
    ///    実測ではホーム惑星の設置物 80 個すべてが 1 個（重複を捨てた後）なので、通常は到達しない。
    /// </summary>
    const int MaxSelectionBoxCount = 32;

    static readonly Vector3[] BoundsCornerSigns =
    {
        new Vector3(1f, 1f, 1f), new Vector3(1f, 1f, -1f),
        new Vector3(1f, -1f, 1f), new Vector3(1f, -1f, -1f),
        new Vector3(-1f, 1f, 1f), new Vector3(-1f, 1f, -1f),
        new Vector3(-1f, -1f, 1f), new Vector3(-1f, -1f, -1f)
    };

    public Quaternion PlacementRotationOffset => Quaternion.Euler(m_SurfacePlacementEulerOffset);
    public bool AllowsNpcPassThrough => m_AllowsNpcPassThrough;
    public bool BlocksNpcNavigation => m_BlocksNpcNavigation;
    public bool EnableNpcTraceMovement => m_EnableNpcTraceMovement;
    public bool AttractsNpcWanderDestination => m_AttractsNpcWanderDestination;
    public float NpcApproachChance => m_NpcApproachChance;
    public float NpcApproachMinDistance => m_NpcApproachMinDistance;
    public float NpcApproachMaxDistance => Mathf.Max(m_NpcApproachMinDistance, m_NpcApproachMaxDistance);
    public float NpcLeaveDistance => m_NpcLeaveDistance;
    public float NpcTraceRadius => m_NpcTraceRadius;
    public float NpcTraceBlend => m_NpcTraceBlend;
    public bool AffectsNpcPathCost => m_AffectsNpcPathCost;
    public float NpcPathCostMultiplier => m_NpcPathCostMultiplier;
    public float NpcPathCostRadius => m_NpcPathCostRadius;
    public bool ExcludeFromPlacementJudge => m_ExcludeFromPlacementJudge;
    public bool HasCustomPlacementJudgeBoxes => m_PlacementJudgeBoxes != null && m_PlacementJudgeBoxes.Count > 0;
    public Vector3 NpcTraceWorldDirection
    {
        get
        {
            Vector3 localDirection = m_NpcTraceLocalDirection.sqrMagnitude > 0.001f
                ? m_NpcTraceLocalDirection.normalized
                : Vector3.forward;
            return transform.TransformDirection(localDirection);
        }
    }

    /// <summary>
    /// 配置判定ボックスをワールド空間（OBB）で取得して <paramref name="results"/> に追加する。
    /// カスタム設定が無い場合はレンダラー／非トリガーコライダー境界から自動算出した1個のボックスを返す。
    /// NPC用トリガーコライダーは判定に含めない。
    /// </summary>
    /// <returns>追加したボックス数</returns>
    public int GetPlacementJudgeWorldBoxes(List<PlacementJudgeWorldBox> results, float horizontalPadding = 0f)
    {
        if (results == null || m_ExcludeFromPlacementJudge)
            return 0;

        return AppendWorldBoxes(results, horizontalPadding, useFootprint: true);
    }

    /// <summary>
    /// 右クリック選択の当たり判定に使うワールド空間ボックスを取得する。
    /// 配置判定と違い ExcludeFromPlacementJudge（床デカール等）でも返す。
    /// 選択できないと回収・移動ができなくなるため。
    /// ⚠️ 配置判定と違い、こちらはレンダラー／非トリガーコライダー単位に分割した複数ボックスを返し、
    ///    コライダーはワールド AABB ではなくローカル形状から作る。
    ///    実測（pfb_BOD_Tree_Cone）: 従来の箱は 6.66×7.73×7.06m もあり、その体積の 97.2% は
    ///    木が存在しない空間だった。「木の横の何もない所を右クリックすると木が選ばれる」の正体はこれ。
    /// </summary>
    /// <returns>追加したボックス数</returns>
    public int GetSelectionWorldBoxes(List<PlacementJudgeWorldBox> results, float horizontalPadding = 0f)
    {
        if (results == null)
            return 0;

        // ⚠️ 選択用はフットプリントに縮めないこと。縮めると木の樹冠を右クリックしても選べなくなる。
        return AppendWorldBoxes(results, horizontalPadding, useFootprint: false, splitByRenderer: true);
    }

    int AppendWorldBoxes(List<PlacementJudgeWorldBox> results, float horizontalPadding, bool useFootprint, bool splitByRenderer = false)
    {
        int added = 0;
        if (HasCustomPlacementJudgeBoxes)
        {
            foreach (PlacementJudgeBox box in m_PlacementJudgeBoxes)
            {
                if (box == null) continue;
                results.Add(CreateWorldBox(box.Center, box.Size * 0.5f, horizontalPadding));
                added++;
            }

            if (added > 0)
                return added;
        }

        // ⚠️ カスタムボックス（m_PlacementJudgeBoxes）を持つプレハブは、上で return 済みなのでここへ来ない。
        //    手で置いた箱は配置判定と選択判定の両方に効く（＝手動設定が最優先）という既存の約束を保つため。
        if (splitByRenderer && TryGetSelectionLocalBoxes(out List<Bounds> selectionBoxes))
        {
            for (int i = 0; i < selectionBoxes.Count; i++)
            {
                results.Add(CreateWorldBox(selectionBoxes[i].center, selectionBoxes[i].extents, horizontalPadding));
                added++;
            }

            return added;
        }

        if (TryGetFallbackLocalBounds(useFootprint, out Bounds localBounds))
        {
            results.Add(CreateWorldBox(localBounds.center, localBounds.extents, horizontalPadding));
            added++;
        }

        return added;
    }

    /// <summary>
    /// 選択用の分割ローカルボックスを取得する。プレイ中だけキャッシュする（形状は実行中に変化しない想定）。
    /// </summary>
    bool TryGetSelectionLocalBoxes(out List<Bounds> boxes)
    {
        boxes = m_CachedSelectionLocalBoxes;

        if (m_HasCachedSelectionBoxes)
            return boxes.Count > 0;

        ComputeSelectionLocalBoxes(m_CachedSelectionLocalBoxes);

        // Edit Mode は編集中に形が変わるのでキャッシュしない（既存の境界キャッシュと同じ方針）
        if (Application.isPlaying)
            m_HasCachedSelectionBoxes = true;

        return m_CachedSelectionLocalBoxes.Count > 0;
    }

    /// <summary>
    /// レンダラー／非トリガーコライダーごとに、ルートローカル空間の AABB を1個ずつ作る。
    /// ⚠️ renderer.enabled で弾かないこと（BRG が MeshRenderer を全て無効化するため）。
    ///    読んでいるのは共有メッシュの境界なので、描画の有効／無効とは無関係である。
    /// </summary>
    void ComputeSelectionLocalBoxes(List<Bounds> results)
    {
        results.Clear();
        Transform root = transform;

        // LODGroup を持つ階層は LOD0 だけを見る。LOD1 以降はほぼ同じ形が重なるだけで
        // 判定範囲は変わらず、ボックス数と可視化の線だけが増えるため。
        s_SelectionExcludedRenderers.Clear();
        foreach (LODGroup lodGroup in GetComponentsInChildren<LODGroup>())
        {
            if (lodGroup == null) continue;

            LOD[] lods = lodGroup.GetLODs();
            for (int level = 1; level < lods.Length; level++)
            {
                Renderer[] lodRenderers = lods[level].renderers;
                if (lodRenderers == null) continue;

                for (int i = 0; i < lodRenderers.Length; i++)
                {
                    if (lodRenderers[i] == null) continue;
                    s_SelectionExcludedRenderers.Add(lodRenderers[i]);
                }
            }
        }

        foreach (Renderer childRenderer in GetComponentsInChildren<Renderer>())
        {
            if (childRenderer == null) continue;
            if (s_SelectionExcludedRenderers.Contains(childRenderer)) continue;
            if (!TryGetRendererLocalBounds(childRenderer, out _, out Bounds rendererLocalBounds)) continue;

            Bounds localBounds = default;
            bool hasBounds = false;
            EncapsulateTransformLocalBounds(root, childRenderer.transform, rendererLocalBounds.center, rendererLocalBounds.extents, ref localBounds, ref hasBounds);
            if (hasBounds)
                results.Add(localBounds);
        }

        foreach (Collider col in GetComponentsInChildren<Collider>())
        {
            if (col == null || !col.enabled || col.isTrigger) continue;

            Bounds localBounds = default;
            bool hasBounds = false;

            // ⚠️ col.bounds（ワールド AABB）を使ってはいけない。惑星の球面に沿って傾いた設置物では
            //    軸に沿わないぶんだけ膨らみ、実測で幅 1.49m の木が 3.81m の箱になっていた（2.56倍）。
            //    「木の横の何もない空間を右クリックすると木が選ばれる」の主因がこれ。
            //    コライダー自身のローカル形状を取って、8隅をルートローカルへ変換する。
            if (TryGetColliderLocalBounds(col, out Vector3 colliderCenter, out Vector3 colliderExtents))
                EncapsulateTransformLocalBounds(root, col.transform, colliderCenter, colliderExtents, ref localBounds, ref hasBounds);
            else
                EncapsulateWorldBoundsInLocal(root, col.bounds, ref localBounds, ref hasBounds);

            if (hasBounds)
                results.Add(localBounds);
        }

        s_SelectionExcludedRenderers.Clear();

        RemoveContainedSelectionBoxes(results);

        if (results.Count > MaxSelectionBoxCount)
        {
#if UNITY_EDITOR
            // ⚠️ Edit Mode ではボックスをキャッシュしないので、ここは Gizmo の再描画のたびに通る。
            //    一度出した相手を覚えておかないとコンソールが警告で埋まる。
            if (s_SelectionOverflowWarned.Add(GetInstanceID()))
            {
                Debug.LogWarning($"[BuildObjectCtrl] {name} の選択判定ボックスが {results.Count} 個で上限 {MaxSelectionBoxCount} を超えたため、" +
                                 "全体を囲む1個へまとめ直しました。この設置物だけ右クリック判定が緩くなります。" +
                                 "気になる場合は配置判定ボックス（PlacementJudgeBoxes）を手で設定してください。", this);
            }
#endif
            Bounds merged = results[0];
            for (int i = 1; i < results.Count; i++)
                merged.Encapsulate(results[i]);

            results.Clear();
            results.Add(merged);
        }
    }

    /// <summary>
    /// 他の箱に丸ごと含まれる箱を捨てる。メッシュとコライダーが同じ形（木は実測でどちらも 1.49×5.23×1.49）
    /// のとき、同じ箱を2つ持つとレイ判定も可視化の線も二重になるため。
    /// </summary>
    static void RemoveContainedSelectionBoxes(List<Bounds> results)
    {
        for (int i = results.Count - 1; i >= 0; i--)
        {
            for (int j = 0; j < results.Count; j++)
            {
                if (i == j) continue;

                // 同一サイズの箱が2つあると相互に「含まれる」と判定されて両方消えるので、
                // 大きさが同じ場合は添字の小さい方だけを残す
                if (Mathf.Approximately(results[i].size.sqrMagnitude, results[j].size.sqrMagnitude) && j > i) continue;
                if (!Contains(results[j], results[i])) continue;

                results.RemoveAt(i);
                break;
            }
        }
    }

    /// <summary><paramref name="outer"/> が <paramref name="inner"/> を丸ごと含むか（1mm の余裕つき）。</summary>
    static bool Contains(Bounds outer, Bounds inner)
    {
        const float epsilon = 0.001f;
        return outer.min.x - epsilon <= inner.min.x && outer.max.x + epsilon >= inner.max.x
            && outer.min.y - epsilon <= inner.min.y && outer.max.y + epsilon >= inner.max.y
            && outer.min.z - epsilon <= inner.min.z && outer.max.z + epsilon >= inner.max.z;
    }

    /// <summary>
    /// コライダー自身のローカル形状（スケール適用前）を返す。未対応の種類は false を返し、
    /// 呼び出し側でワールド AABB へフォールバックさせる。
    /// </summary>
    static bool TryGetColliderLocalBounds(Collider col, out Vector3 center, out Vector3 extents)
    {
        center = Vector3.zero;
        extents = Vector3.zero;

        switch (col)
        {
            case BoxCollider box:
                center = box.center;
                extents = box.size * 0.5f;
                return true;

            case SphereCollider sphere:
                center = sphere.center;
                extents = Vector3.one * sphere.radius;
                return true;

            case CapsuleCollider capsule:
            {
                center = capsule.center;
                float radius = capsule.radius;
                float half = Mathf.Max(capsule.height * 0.5f, radius);
                extents = capsule.direction == 0 ? new Vector3(half, radius, radius)
                    : capsule.direction == 1 ? new Vector3(radius, half, radius)
                    : new Vector3(radius, radius, half);
                return true;
            }

            case MeshCollider meshCollider when meshCollider.sharedMesh != null:
                center = meshCollider.sharedMesh.bounds.center;
                extents = meshCollider.sharedMesh.bounds.extents;
                return true;

            default:
                return false;
        }
    }

    /// <summary>
    /// レイと OBB（配置判定ボックス）の交差判定。スラブ法をボックスのローカル空間で行う。
    /// </summary>
    /// <param name="distance">交差した場合のレイ原点からの距離。レイ原点がボックス内なら 0。</param>
    public static bool RayIntersectsBox(Ray ray, PlacementJudgeWorldBox box, out float distance)
    {
        distance = 0f;

        Quaternion inverseRotation = Quaternion.Inverse(box.Rotation);
        Vector3 localOrigin = inverseRotation * (ray.origin - box.Center);
        Vector3 localDirection = inverseRotation * ray.direction;
        Vector3 extents = box.HalfExtents;

        float tMin = 0f;
        float tMax = float.MaxValue;

        for (int axis = 0; axis < 3; axis++)
        {
            float direction = localDirection[axis];
            float origin = localOrigin[axis];
            float extent = Mathf.Abs(extents[axis]);

            if (Mathf.Abs(direction) < 0.000001f)
            {
                // レイが軸に平行。スラブの外にいれば交差しない
                if (Mathf.Abs(origin) > extent) return false;
                continue;
            }

            float t1 = (-extent - origin) / direction;
            float t2 = (extent - origin) / direction;
            if (t1 > t2)
            {
                float swap = t1; t1 = t2; t2 = swap;
            }

            if (t1 > tMin) tMin = t1;
            if (t2 < tMax) tMax = t2;
            if (tMin > tMax) return false;
        }

        if (tMax < 0f) return false;

        distance = tMin;
        return true;
    }

    PlacementJudgeWorldBox CreateWorldBox(Vector3 localCenter, Vector3 localExtents, float horizontalPadding)
    {
        Vector3 lossyScale = transform.lossyScale;
        float padding = Mathf.Max(0f, horizontalPadding);
        Vector3 halfExtents = new Vector3(
            Mathf.Abs(localExtents.x * lossyScale.x) + padding,
            Mathf.Abs(localExtents.y * lossyScale.y),
            Mathf.Abs(localExtents.z * lossyScale.z) + padding);

        return new PlacementJudgeWorldBox
        {
            Center = transform.TransformPoint(localCenter),
            HalfExtents = halfExtents,
            Rotation = transform.rotation
        };
    }

    /// <summary>
    /// 自動算出したローカル境界を取得する。
    /// <paramref name="useFootprint"/> が true のときは水平範囲をフットプリント帯で縮めた境界を返す。
    /// 全体用とフットプリント用でキャッシュを分けて持つ。
    /// </summary>
    bool TryGetFallbackLocalBounds(bool useFootprint, out Bounds localBounds)
    {
        // フットプリント判定が無効、または帯の高さが 0 以下なら従来どおり全体境界を使う
        if (useFootprint && (!m_UseFootprintJudge || m_FootprintHeight <= 0f))
            useFootprint = false;

        if (useFootprint)
        {
            if (m_HasCachedFootprintBounds)
            {
                localBounds = m_CachedFootprintLocalBounds;
                return true;
            }

            bool hasFootprintBounds = ComputeFootprintLocalBounds(out localBounds);
            if (hasFootprintBounds && Application.isPlaying)
            {
                m_CachedFootprintLocalBounds = localBounds;
                m_HasCachedFootprintBounds = true;
            }

            return hasFootprintBounds;
        }

        if (m_HasCachedFullBounds)
        {
            localBounds = m_CachedFullLocalBounds;
            return true;
        }

        bool hasBounds = ComputeFullLocalBounds(out localBounds);
        if (hasBounds && Application.isPlaying)
        {
            m_CachedFullLocalBounds = localBounds;
            m_HasCachedFullBounds = true;
        }

        return hasBounds;
    }

    /// <summary>
    /// 非トリガーコライダーとメッシュレンダラーからルートローカル空間の境界を算出する。
    /// NPCインタラクション用のトリガーコライダーは配置判定に含めない。
    /// </summary>
    bool ComputeFullLocalBounds(out Bounds localBounds)
    {
        localBounds = default;
        bool hasBounds = false;
        Transform root = transform;

        foreach (Collider col in GetComponentsInChildren<Collider>())
        {
            if (col == null || !col.enabled || col.isTrigger) continue;
            EncapsulateWorldBoundsInLocal(root, col.bounds, ref localBounds, ref hasBounds);
        }

        // ⚠️ renderer.enabled で弾かないこと。
        //    BRG（BuildObjectBrgRenderer）が設置済みオブジェクトの MeshRenderer を全て無効化するため、
        //    enabled を条件にすると配置判定ボックスが 1 個も作れなくなる（実測 79/83 が 0 個になっていた）。
        //    ここで読んでいるのは MeshFilter.sharedMesh.bounds なので、描画の有効/無効とは無関係。
        foreach (Renderer childRenderer in GetComponentsInChildren<Renderer>())
        {
            if (childRenderer == null) continue;
            if (IsRuntimeGeneratedRenderer(childRenderer)) continue;

            if (childRenderer is SkinnedMeshRenderer skinnedMeshRenderer)
            {
                // ⚠️ SkinnedMeshRenderer.localBounds を使ってはいけない。あれは「ルートボーン空間」の境界で、
                //    ここで掛けている childRenderer.transform とは別の空間である。両者の向きが違うモデルでは
                //    箱がそのぶん回ってしまう（実測: ミシンは高さ 1.436 が Z 軸に入り、判定が横倒しかつ
                //    半分地面に埋まった）。メッシュ空間の sharedMesh.bounds なら MeshRenderer 側と同じ扱いになる。
                if (skinnedMeshRenderer.sharedMesh == null) continue;

                Bounds skinnedBounds = skinnedMeshRenderer.sharedMesh.bounds;
                EncapsulateTransformLocalBounds(root, skinnedMeshRenderer.transform, skinnedBounds.center, skinnedBounds.extents, ref localBounds, ref hasBounds);
                continue;
            }

            if (childRenderer is MeshRenderer &&
                childRenderer.TryGetComponent<MeshFilter>(out MeshFilter meshFilter) &&
                meshFilter.sharedMesh != null)
            {
                Bounds meshBounds = meshFilter.sharedMesh.bounds;
                EncapsulateTransformLocalBounds(root, childRenderer.transform, meshBounds.center, meshBounds.extents, ref localBounds, ref hasBounds);
            }
        }

        return hasBounds;
    }

    /// <summary>
    /// フットプリント帯（オブジェクト底面から <see cref="m_FootprintHeight"/> までの高さ帯）に
    /// 存在するメッシュだけで水平範囲を算出したローカル境界を返す。
    /// Y 範囲は全体境界のものをそのまま使う（縦方向を縮めると上下の重なり判定が消えるため）。
    /// </summary>
    bool ComputeFootprintLocalBounds(out Bounds localBounds)
    {
        // 1. まず全体境界を得る。全体境界が無ければフットプリントも作れない
        if (!ComputeFullLocalBounds(out Bounds full))
        {
            localBounds = default;
            return false;
        }

        // 6. 帯に何も入らなかった場合は全体境界をそのまま返すので、既定値として入れておく
        localBounds = full;

        Transform root = transform;

        // ⚠️ renderer.enabled で弾かないこと。
        //    BRG（BuildObjectBrgRenderer）が設置済みオブジェクトの MeshRenderer を全て無効化するため、
        //    enabled を条件にするとフットプリントが 1 個も作れなくなる。
        Renderer[] childRenderers = GetComponentsInChildren<Renderer>();

        // 2. フットプリント帯（ルートのローカル単位）。
        //    帯の底面はメッシュのローカル境界だけから求める。全体境界 full.min.y は
        //    コライダーのワールド AABB 由来の値を含み、同じプレハブでも設置向きによって変動するため、
        //    そのまま使うと static キャッシュのキーが一致せずインスタンスごとに頂点走査が走ってしまう。
        //    メッシュが1つも無いときだけ full.min.y にフォールバックする。
        float bottomY = TryComputeRendererLocalBottom(root, childRenderers, out float rendererBottomY)
            ? rendererBottomY
            : full.min.y;

        // 帯の値は static キャッシュのキーに入るので、浮動小数の下位ビットのばらつきを
        // 吸収できるよう 1mm 単位に丸める（丸めた値をそのまま走査にも使うのでズレは生じない）。
        float bandMin = QuantizeBand(bottomY);
        float bandMax = QuantizeBand(bandMin + m_FootprintHeight);

        bool hasFootprint = false;
        float minX = 0f;
        float minZ = 0f;
        float maxX = 0f;
        float maxZ = 0f;

        foreach (Renderer childRenderer in childRenderers)
        {
            // メッシュを持たない Renderer（VFX 等）はフットプリントに含めない
            if (!TryGetRendererLocalBounds(childRenderer, out Mesh mesh, out Bounds rendererLocalBounds))
                continue;

            // 子→ルートの変換はシリアライズ済みのローカル TRS だけから組み立てる。
            // ワールド行列経由だと同一プレハブでも設置座標によって下位ビットがずれ、static キャッシュが効かなくなる。
            Matrix4x4 childToRoot = BuildChildToRootMatrix(root, childRenderer.transform);

            FootprintSpan span;
            if (mesh != null && mesh.isReadable)
            {
                // 3. 頂点をルートローカルへ変換し、帯に入る頂点だけで x/z の最小・最大を集める
                span = GetOrComputeFootprintSpan(mesh, childToRoot, bandMin, bandMax);
            }
            else
            {
                // 5. mesh.isReadable == false（.asset メッシュ等）は頂点を読めないので、
                //    子のローカル境界の8隅をルートローカルへ変換した AABB が帯と縦方向に交差するなら
                //    その x/z 範囲を丸ごと採用する近似にフォールバックする
                span = ComputeBoundsFootprintSpan(childToRoot, rendererLocalBounds, bandMin, bandMax);
            }

            if (!span.HasValue) continue;

            if (!hasFootprint)
            {
                minX = span.MinX;
                minZ = span.MinZ;
                maxX = span.MaxX;
                maxZ = span.MaxZ;
                hasFootprint = true;
                continue;
            }

            if (span.MinX < minX) minX = span.MinX;
            if (span.MinZ < minZ) minZ = span.MinZ;
            if (span.MaxX > maxX) maxX = span.MaxX;
            if (span.MaxZ > maxZ) maxZ = span.MaxZ;
        }

        // 6. 帯に何も入らなかった場合（想定外）は全体境界をそのまま返す
        if (!hasFootprint)
            return true;

        // 7. Y 範囲は全体境界のまま、水平（x/z）だけをフットプリントで置き換える
        Vector3 center = new Vector3((minX + maxX) * 0.5f, full.center.y, (minZ + maxZ) * 0.5f);
        Vector3 size = new Vector3(maxX - minX, full.size.y, maxZ - minZ);
        localBounds = new Bounds(center, size);
        return true;
    }

    /// <summary>
    /// 実行時に生成された、プレハブには存在しないレンダラーかどうか。
    ///
    /// ⚠️ Volumetric Light Beam のビーム実体（"Beam Geometry"）がこれに当たる。
    ///    VLB は Start() で子 GameObject を作って MeshRenderer を付けるので、プレハブ資産には無いのに
    ///    実行中だけ階層に現れる。境界計算は BRG 対策で renderer.enabled を条件にしていないため、
    ///    弾かないと光の円錐がオブジェクトの一部として当たり判定に入る。
    ///    実測: 厚さ 0.154m の募集板が、ビーム追加後は奥行き 1.33m として判定されていた（8.6倍）。
    ///    hideFlags に DontSave が立っているのが目印で、VLB に限らず「保存されない実行時生成物」全般に効く。
    /// </summary>
    public static bool IsRuntimeGeneratedRenderer(Renderer childRenderer)
    {
        return childRenderer != null && (childRenderer.gameObject.hideFlags & HideFlags.DontSave) != 0;
    }

    /// <summary>
    /// フットプリント算出に使う Renderer のメッシュとローカル境界を取り出す。
    /// メッシュを持たない Renderer（VFX 等）と、実行時に生成されたレンダラー
    /// （<see cref="IsRuntimeGeneratedRenderer"/>）は false を返す。
    /// SkinnedMeshRenderer も MeshRenderer と同じくメッシュ空間の sharedMesh.bounds を返す
    /// （localBounds はルートボーン空間なので使わない。理由は下のコメント）。
    /// </summary>
    static bool TryGetRendererLocalBounds(Renderer childRenderer, out Mesh mesh, out Bounds rendererLocalBounds)
    {
        mesh = null;
        rendererLocalBounds = default;
        if (childRenderer == null) return false;
        if (IsRuntimeGeneratedRenderer(childRenderer)) return false;

        if (childRenderer is SkinnedMeshRenderer skinnedMeshRenderer)
        {
            mesh = skinnedMeshRenderer.sharedMesh;
            if (mesh == null) return false;

            // ⚠️ localBounds はルートボーン空間なので返さないこと。呼び出し側はどれも
            //    childRenderer.transform で変換しており、空間が食い違って箱が回る。
            //    mesh.bounds はメッシュ空間で、頂点走査（GetOrComputeFootprintSpan）と同じ空間でもある。
            rendererLocalBounds = mesh.bounds;
            return true;
        }

        if (childRenderer is MeshRenderer &&
            childRenderer.TryGetComponent<MeshFilter>(out MeshFilter meshFilter) &&
            meshFilter.sharedMesh != null)
        {
            mesh = meshFilter.sharedMesh;
            rendererLocalBounds = mesh.bounds;
            return true;
        }

        return false;
    }

    /// <summary>
    /// メッシュのローカル境界だけからフットプリント帯の底面（ルートローカルの最小 y）を求める。
    /// シリアライズ済みのローカル TRS だけを使うので、同一プレハブなら設置向きに依らず同じ値になる。
    /// </summary>
    static bool TryComputeRendererLocalBottom(Transform root, Renderer[] childRenderers, out float bottomY)
    {
        bottomY = float.MaxValue;
        bool hasAny = false;

        foreach (Renderer childRenderer in childRenderers)
        {
            if (!TryGetRendererLocalBounds(childRenderer, out _, out Bounds rendererLocalBounds))
                continue;

            Matrix4x4 childToRoot = BuildChildToRootMatrix(root, childRenderer.transform);
            foreach (Vector3 signs in BoundsCornerSigns)
            {
                Vector3 corner = rendererLocalBounds.center + Vector3.Scale(rendererLocalBounds.extents, signs);
                float y = childToRoot.MultiplyPoint3x4(corner).y;
                if (y < bottomY) bottomY = y;
            }

            hasAny = true;
        }

        return hasAny;
    }

    /// <summary>フットプリント帯の値を 1mm 単位に丸める（static キャッシュのキーを一致させるため）。</summary>
    static float QuantizeBand(float value)
    {
        return Mathf.Round(value / FootprintBandQuantizeStep) * FootprintBandQuantizeStep;
    }

    /// <summary>
    /// 子からルートへの変換行列を、シリアライズ済みのローカル TRS だけから組み立てる。
    /// 同一プレハブのインスタンス間では完全に同じ行列になるので、static キャッシュのキーに使える。
    /// </summary>
    static Matrix4x4 BuildChildToRootMatrix(Transform root, Transform child)
    {
        Matrix4x4 matrix = Matrix4x4.identity;
        Transform current = child;
        while (current != null && current != root)
        {
            matrix = Matrix4x4.TRS(current.localPosition, current.localRotation, current.localScale) * matrix;
            current = current.parent;
        }

        return matrix;
    }

    /// <summary>
    /// メッシュの頂点を走査してフットプリント帯の水平範囲を求める。
    /// 同一プレハブの全インスタンスは同じ (メッシュ, 子→ルート行列, 帯) を持つので、
    /// static キャッシュにより走査は組み合わせごとに1回だけになる。
    /// </summary>
    static FootprintSpan GetOrComputeFootprintSpan(Mesh mesh, Matrix4x4 childToRoot, float bandMin, float bandMax)
    {
        FootprintCacheKey key = new FootprintCacheKey(mesh, childToRoot, bandMin, bandMax);

        // エディタの編集中はプレハブを弄ると結果が変わるため、キャッシュはプレイ中だけ使う
        bool useCache = Application.isPlaying;
        if (useCache && s_FootprintCache.TryGetValue(key, out FootprintSpan cached))
            return cached;

        s_FootprintVertexBuffer.Clear();
        mesh.GetVertices(s_FootprintVertexBuffer);

        float minX = float.MaxValue;
        float minZ = float.MaxValue;
        float maxX = float.MinValue;
        float maxZ = float.MinValue;
        bool hasAny = false;

        for (int i = 0; i < s_FootprintVertexBuffer.Count; i++)
        {
            Vector3 point = childToRoot.MultiplyPoint3x4(s_FootprintVertexBuffer[i]);
            if (point.y < bandMin || point.y > bandMax) continue;

            if (point.x < minX) minX = point.x;
            if (point.x > maxX) maxX = point.x;
            if (point.z < minZ) minZ = point.z;
            if (point.z > maxZ) maxZ = point.z;
            hasAny = true;
        }

        s_FootprintVertexBuffer.Clear();

        FootprintSpan span = hasAny ? new FootprintSpan(minX, minZ, maxX, maxZ) : default;
        if (useCache)
            s_FootprintCache[key] = span;

        return span;
    }

    /// <summary>
    /// 頂点を読めないメッシュ向けの近似。子のローカル境界の8隅をルートローカルへ変換した AABB が
    /// 帯と縦方向に交差するなら、その x/z 範囲を丸ごと採用する。
    /// </summary>
    static FootprintSpan ComputeBoundsFootprintSpan(Matrix4x4 childToRoot, Bounds childLocalBounds, float bandMin, float bandMax)
    {
        float minX = float.MaxValue;
        float minY = float.MaxValue;
        float minZ = float.MaxValue;
        float maxX = float.MinValue;
        float maxY = float.MinValue;
        float maxZ = float.MinValue;

        foreach (Vector3 signs in BoundsCornerSigns)
        {
            Vector3 corner = childLocalBounds.center + Vector3.Scale(childLocalBounds.extents, signs);
            Vector3 point = childToRoot.MultiplyPoint3x4(corner);

            if (point.x < minX) minX = point.x;
            if (point.x > maxX) maxX = point.x;
            if (point.y < minY) minY = point.y;
            if (point.y > maxY) maxY = point.y;
            if (point.z < minZ) minZ = point.z;
            if (point.z > maxZ) maxZ = point.z;
        }

        // 帯と縦方向に交差しないなら、この子はフットプリントに寄与しない
        if (maxY < bandMin || minY > bandMax)
            return default;

        return new FootprintSpan(minX, minZ, maxX, maxZ);
    }

    /// <summary>フットプリント帯に入ったメッシュの水平範囲（ルートローカル空間の x/z）。</summary>
    readonly struct FootprintSpan
    {
        public readonly bool HasValue;
        public readonly float MinX;
        public readonly float MinZ;
        public readonly float MaxX;
        public readonly float MaxZ;

        public FootprintSpan(float minX, float minZ, float maxX, float maxZ)
        {
            HasValue = true;
            MinX = minX;
            MinZ = minZ;
            MaxX = maxX;
            MaxZ = maxZ;
        }
    }

    /// <summary>フットプリント走査結果の static キャッシュのキー。</summary>
    readonly struct FootprintCacheKey : System.IEquatable<FootprintCacheKey>
    {
        public readonly Mesh Mesh;
        public readonly Matrix4x4 ChildToRoot;
        public readonly float BandMin;
        public readonly float BandMax;

        public FootprintCacheKey(Mesh mesh, Matrix4x4 childToRoot, float bandMin, float bandMax)
        {
            Mesh = mesh;
            ChildToRoot = childToRoot;
            BandMin = bandMin;
            BandMax = bandMax;
        }

        public bool Equals(FootprintCacheKey other)
        {
            // Unity の == は「破棄済み＝null」判定が入るので参照比較を使う
            return ReferenceEquals(Mesh, other.Mesh)
                   && ChildToRoot.Equals(other.ChildToRoot)
                   && BandMin.Equals(other.BandMin)
                   && BandMax.Equals(other.BandMax);
        }

        public override bool Equals(object obj)
        {
            return obj is FootprintCacheKey other && Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = Mesh != null ? Mesh.GetInstanceID() : 0;
                hash = (hash * 397) ^ ChildToRoot.GetHashCode();
                hash = (hash * 397) ^ BandMin.GetHashCode();
                hash = (hash * 397) ^ BandMax.GetHashCode();
                return hash;
            }
        }
    }

    // フットプリント帯の丸め幅（ルートのローカル単位）
    const float FootprintBandQuantizeStep = 0.001f;

    // (メッシュ, 子→ルート行列, 帯) ごとの走査結果。草を含め設置物は数千個になり得るので、
    // インスタンスごとに頂点走査すると建築モードが固まる。
    static readonly Dictionary<FootprintCacheKey, FootprintSpan> s_FootprintCache = new Dictionary<FootprintCacheKey, FootprintSpan>();

    // Mesh.GetVertices 用の再利用バッファ（毎回 mesh.vertices を読むと配列が確保されるため）
    static readonly List<Vector3> s_FootprintVertexBuffer = new List<Vector3>();

    // 選択用ボックスの算出中だけ使う「LOD1 以降のレンダラー」集合。使い終わりに必ず空にする
    static readonly HashSet<Renderer> s_SelectionExcludedRenderers = new HashSet<Renderer>();

#if UNITY_EDITOR
    // 分割ボックスが上限を超えた警告を出した相手（インスタンスID）。同じ相手に何度も出さないため
    static readonly HashSet<int> s_SelectionOverflowWarned = new HashSet<int>();
#endif

    /// <summary>
    /// ドメインリロード無効設定だと static がプレイ跨ぎで残るため、起動時にキャッシュを捨てる。
    /// </summary>
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetFootprintCache()
    {
        s_FootprintCache.Clear();
        s_FootprintVertexBuffer.Clear();
        s_SelectionExcludedRenderers.Clear();
#if UNITY_EDITOR
        s_SelectionOverflowWarned.Clear();
#endif
    }

    static void EncapsulateTransformLocalBounds(Transform root, Transform source, Vector3 localCenter, Vector3 localExtents, ref Bounds localBounds, ref bool hasBounds)
    {
        foreach (Vector3 signs in BoundsCornerSigns)
        {
            Vector3 corner = localCenter + Vector3.Scale(localExtents, signs);
            Vector3 rootLocalPoint = root.InverseTransformPoint(source.TransformPoint(corner));
            EncapsulateLocalPoint(rootLocalPoint, ref localBounds, ref hasBounds);
        }
    }

    static void EncapsulateWorldBoundsInLocal(Transform root, Bounds worldBounds, ref Bounds localBounds, ref bool hasBounds)
    {
        foreach (Vector3 signs in BoundsCornerSigns)
        {
            Vector3 corner = worldBounds.center + Vector3.Scale(worldBounds.extents, signs);
            Vector3 rootLocalPoint = root.InverseTransformPoint(corner);
            EncapsulateLocalPoint(rootLocalPoint, ref localBounds, ref hasBounds);
        }
    }

    static void EncapsulateLocalPoint(Vector3 localPoint, ref Bounds localBounds, ref bool hasBounds)
    {
        if (!hasBounds)
        {
            localBounds = new Bounds(localPoint, Vector3.zero);
            hasBounds = true;
            return;
        }

        localBounds.Encapsulate(localPoint);
    }

    /// <summary>再生中の設置エフェクトを打ち切るための発行元。再入と破棄の両方で使う</summary>
    CancellationTokenSource m_BuildEffectCts;

    /// <summary>
    /// 設置エフェクトの再生を諦めるまでの秒数。
    /// ⚠️ カメラに映っていない VFX は Unity にカリングされ、aliveParticleCount が -1 や
    ///    途中の値のまま凍る（実測: 画面外に置いた煙は 3 秒経っても 5 のまま動かない）。
    ///    粒子の数だけを頼りにすると待機が永久に終わらず、煙のオブジェクトが出しっぱなしになる。
    ///    マルチプレイでは他プレイヤーの設置・移動が画面外で起きるのが普通なので、
    ///    この上限が無いと置かれるたびに終わらない待機が1本ずつ積み上がる。
    /// </summary>
    const float BUILD_EFFECT_TIMEOUT_SECONDS = 5f;

    /// <summary>
    /// 設置エフェクト（煙）を最初から再生する。
    /// 新規設置・移動確定のどちらからも呼ばれ、マルチプレイでは他プレイヤーの操作を
    /// 受け取った側（PlanetNetworkSync の Rpc / ゲスト要求の適用）からも呼ばれる。
    /// </summary>
    public async UniTask ActiveBuildEffect()
    {
        // ⚠️ 設置エフェクトの配線が抜けた建築プレハブがあると、ここで NullReference になる。
        //    呼び元は全て Forget() で投げっぱなしなので、落ちても設置自体は通ってしまい、
        //    「未観測の例外」としてコンソールに出るだけで気づきにくい。設置を止めずに素通りする。
        //    ⚠️ ただし黙って返すと、次に配線を忘れたプレハブが増えても誰も気づけない。
        //    建築オブジェクトは全て設置エフェクトを持つ決まりなので、抜けは警告として残す。
        if (m_BuildEffectCtrl == null || !m_BuildEffectCtrl.VFXNullCheck())
        {
            Debug.LogWarning($"[BuildObjectCtrl] 設置エフェクトが未設定のため再生をスキップした: {name}", this);
            return;
        }

        // ⚠️ 前の再生が残っているうちにもう一度呼ばれることがある（置いた直後に動かす、など）。
        //    打ち切らずに走らせると、2本の待機が同じ GameObject を取り合い、
        //    後から来た方の煙が出ないまま終わる。前を打ち切って必ず出し直す。
        CancelBuildEffect();

        // ⚠️ 待機を挟むので、煙が消えるまでの間に撤去されると破棄済みの参照を触ることになる。
        //    破棄でキャンセルされるトークンと繋いでおき、その場合も待機ごと打ち切る
        //    （UniTask は既定でキャンセル例外を報告しないので、Forget() でも静かに終わる）。
        CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(this.GetCancellationTokenOnDestroy());
        m_BuildEffectCts = cts;
        CancellationToken cancellationToken = cts.Token;

        // ⚠️ 一度落としてから点け直すこと。既にアクティブなら SetActive(true) は何もせず、
        //    VFX の再生も始まらない（再入時に煙が出ない原因はこれ）。
        GameObject effectObject = m_BuildEffectCtrl.gameObject;
        effectObject.SetActive(false);
        effectObject.SetActive(true);

        // 上限は待機の打ち切りではなく条件そのものに混ぜる。キャンセルにしてしまうと
        // 下の SetActive(false) へ到達せず、畳みたかった煙が出しっぱなしのまま残る。
        // ⚠️ 実時間ではなくゲーム時間で測ること。VFX も既定でゲーム時間で流れるので、
        //    ポーズ中に実時間で数えると止まったままの煙を打ち切ってしまう。
        // ⚠️ 上限は2つの待機で共有せず、それぞれに与えること。1つの期限を共有すると、
        //    画面外に長く居て期限ぎりぎりで粒子が出た煙が、出た直後に畳まれて消える。
        float appearDeadline = Time.time + BUILD_EFFECT_TIMEOUT_SECONDS;
        await UniTask.WaitUntil(() => Time.time >= appearDeadline || m_BuildEffectCtrl.m_SmokeVfxPrefab.aliveParticleCount > 0,
                                cancellationToken: cancellationToken);

        float vanishDeadline = Time.time + BUILD_EFFECT_TIMEOUT_SECONDS;
        await UniTask.WaitUntil(() => Time.time >= vanishDeadline || m_BuildEffectCtrl.m_SmokeVfxPrefab.aliveParticleCount <= 0,
                                cancellationToken: cancellationToken);

        effectObject.SetActive(false);

        // ⚠️ 正常に終わったらここで捨てること。捨てないと、一度置いたきり動かさない建築物では
        //    破棄トークンへの登録ごとオブジェクトの寿命いっぱい残り続ける（次に呼ばれる保証は無い）。
        //    待っている間に再入して差し替わっていれば、それは新しい再生の持ち物なので触らない。
        if (ReferenceEquals(m_BuildEffectCts, cts))
        {
            cts.Dispose();
            m_BuildEffectCts = null;
        }
    }

    /// <summary>再生中の設置エフェクトがあれば打ち切る</summary>
    void CancelBuildEffect()
    {
        if (m_BuildEffectCts == null) return;

        m_BuildEffectCts.Cancel();
        m_BuildEffectCts.Dispose();
        m_BuildEffectCts = null;
    }

    void OnDestroy()
    {
        CancelBuildEffect();
    }

    public void SetOutline() { }

    public void UnSetOutline() { }

#if UNITY_EDITOR
    static readonly Color PlacementJudgeGizmoColor = new Color(1f, 0.9f, 0.1f, 0.95f);
    static readonly Color SelectionJudgeGizmoColor = new Color(0.15f, 0.85f, 1f, 0.7f);
    static readonly Color SelectionJudgeGizmoHighlightColor = new Color(1f, 0.35f, 0.05f, 1f);
    static readonly List<PlacementJudgeWorldBox> s_GizmoBoxBuffer = new List<PlacementJudgeWorldBox>();

    /// <summary>
    /// 右クリック選択の判定ボックスを、選択していないオブジェクトも含めて一括表示する。
    /// Play Mode に入らなくても（Edit Mode でも）出る。
    /// ⚠️ PlanetGizmoVisibility とは別のトグルにしてある。設置物は草を含め数千個になり得るので、
    ///    惑星Gizmoを出すたびに選択ボックスまで出るとシーンビューが埋まって使えなくなる。
    /// </summary>
    void OnDrawGizmos()
    {
        if (!BuildSelectionGizmoVisibility.Enabled)
            return;

        // 距離で間引く。0 なら全部描く（設置物が少ない惑星向け）
        Camera gizmoCamera = Camera.current;
        float maxDistance = BuildSelectionGizmoVisibility.MaxDistance;
        if (gizmoCamera != null && maxDistance > 0f &&
            (gizmoCamera.transform.position - transform.position).sqrMagnitude > maxDistance * maxDistance)
            return;

        s_GizmoBoxBuffer.Clear();
        if (GetSelectionWorldBoxes(s_GizmoBoxBuffer) == 0)
            return;

        // シーンビューでの「強調」は選択中のオブジェクト。実際に右クリックで選ばれる物の強調は
        // ゲーム内オーバーレイ（BuildObjectJudgeBoxOverlay）が担当する。
        DrawJudgeGizmoBoxes(s_GizmoBoxBuffer,
            UnityEditor.Selection.Contains(gameObject) ? SelectionJudgeGizmoHighlightColor : SelectionJudgeGizmoColor);
    }

    void OnDrawGizmosSelected()
    {
        // 惑星Gizmo一括表示がOFFのときは描画しない（マスターANDゲート）
        if (!PlanetGizmoVisibility.Enabled)
            return;

        s_GizmoBoxBuffer.Clear();
        if (GetPlacementJudgeWorldBoxes(s_GizmoBoxBuffer) == 0)
            return;

        DrawJudgeGizmoBoxes(s_GizmoBoxBuffer, PlacementJudgeGizmoColor);
    }

    static void DrawJudgeGizmoBoxes(List<PlacementJudgeWorldBox> boxes, Color color)
    {
        Matrix4x4 previousMatrix = Gizmos.matrix;
        Color previousColor = Gizmos.color;
        Gizmos.color = color;

        foreach (PlacementJudgeWorldBox box in boxes)
        {
            Gizmos.matrix = Matrix4x4.TRS(box.Center, box.Rotation, Vector3.one);
            Gizmos.DrawWireCube(Vector3.zero, box.HalfExtents * 2f);
        }

        Gizmos.matrix = previousMatrix;
        Gizmos.color = previousColor;
    }
#endif
}


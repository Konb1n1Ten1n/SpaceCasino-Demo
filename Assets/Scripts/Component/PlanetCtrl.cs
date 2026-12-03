using Cysharp.Threading.Tasks;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using UnityEngine;

public class PlanetCtrl : MonoBehaviour
{
    [Header("惑星コライダー")]
    [SerializeField] private SphereCollider _planetCollider;

    [Header("メッシュスナップ設定")]
    [SerializeField] private MeshFilter _planetMeshFilter;

    [Header("手続き地形（ホーム惑星のみ）")]
    [Tooltip("設定されている場合、この適用完了を待ってからメッシュキャッシュを構築する。カジノ惑星では未設定でよい")]
    [SerializeField] private SpaceCasino.PlanetEnvironment.HomePlanet.HomePlanetTerrainApplier _terrainApplier;

    [Tooltip("エディタから手動でメッシュキャッシュを再生成")]
    [SerializeField] private bool _rebuildCache = false;

    [Header("静的惑星設定")]
    [Tooltip("true のとき SaveManager へ登録せず、建築・セーブ対象外の観賞用惑星として動作する（カジノ惑星用）。NPC徘徊用のメッシュキャッシュとPathfinder連携は通常どおり行う")]
    [SerializeField] private bool _isStaticPlanet = false;

    private Dictionary<string, GameObject> _placedObjects = new Dictionary<string, GameObject>();
    private List<PlacedObjectMarker> _tempMarkerList = new List<PlacedObjectMarker>();

    /// <summary>建築オブジェクトを BatchRendererGroup で描画するコンポーネント（同じ GameObject に付く）。</summary>
    private SpaceCasino.PlanetEnvironment.BuildObjectBrgRenderer _brgRenderer;
    private bool _brgRendererResolved;

    /// <summary>地形適用の完了を待つ上限秒数。超えたらエラーログを出して先へ進む。</summary>
    private const float TERRAIN_APPLY_WAIT_TIMEOUT_SECONDS = 30f;

    /// <summary>BRG 描画コンポーネントを取得する。付いていなければ null（従来の GameObject 描画のまま）。</summary>
    private SpaceCasino.PlanetEnvironment.BuildObjectBrgRenderer BrgRenderer
    {
        get
        {
            if (!_brgRendererResolved)
            {
                _brgRendererResolved = true;
                TryGetComponent(out _brgRenderer);
            }

            return _brgRenderer;
        }
    }

    /// <summary>配置物の描画を BRG へ引き渡す。</summary>
    private void AttachToBrg(GameObject obj, int dataIndex)
    {
        BrgRenderer?.Add(obj, dataIndex);
    }

    /// <summary>草むら小だけ、BRG への登録前にホーム惑星の実地形へ合わせる。</summary>
    public bool TryGroundGrassBuildObject(GameObject obj, int dataIndex)
    {
        return obj != null && dataIndex == 37 && _terrainApplier != null &&
               _terrainApplier.TryGroundGrassBuildObject(obj.transform);
    }

    /// <summary>配置物の描画を BRG から外す。</summary>
    private void DetachFromBrg(GameObject obj)
    {
        BrgRenderer?.Remove(obj);
    }

    /// <summary>
    /// 建築モードで選択中のあいだだけ BRG 描画から外す（MeshRenderer を復帰させる）。
    /// BRG が MeshRenderer を無効化したままだとマテリアル差し替えが画面に出ないため、
    /// 選択中マテリアルへ差し替える前に必ず呼ぶこと。
    /// </summary>
    /// <returns>実際に BRG から外したら true。もともと BRG 管理下でなければ false。</returns>
    public bool DetachPlacedObjectFromBrgForSelection(GameObject obj)
    {
        if (obj == null) return false;

        SpaceCasino.PlanetEnvironment.BuildObjectBrgRenderer renderer = BrgRenderer;
        if (renderer == null || !renderer.IsManaged(obj)) return false;

        renderer.Remove(obj);
        return true;
    }

    /// <summary>
    /// 多数の配置物をまとめて動かしたあとに呼び、BRG のワールド行列を取り直す。
    /// 経路探索は全ノード再評価で作り直す。
    ///
    /// ⚠️ BRG の行列は登録した瞬間のスナップショットで、Transform の移動を追わない。
    ///    地形の修復パスなどで配置物を動かしたら必ずこれを呼ぶこと。
    ///    呼び忘れると「当たり判定は正しいのに見た目だけ古い位置」という状態になる。
    ///
    /// ⚠️ 全ノード再評価は実測606〜682msかかるので、**多数をまとめて動かす一括処理でしか使わないこと**。
    ///    1個だけ動かす経路（ホストがゲストの移動を適用する等）から呼ぶと、その場で画面が固まる。
    ///    1個の移動は MoveRemotePlacedObject を使う。
    ///    現在の唯一の呼び出し元は HomePlanetTerrainApplier の地形修復で、
    ///    ゲスト参加時の地形再生成（プレイ中）からも通るが、そちらは直前に
    ///    ClearLocalPlacedObjects で配置物が消えており修復対象0件で素通りする。
    /// </summary>
    /// <returns>BRG の行列を実際に取り直した件数。</returns>
    public int NotifyPlacedObjectsMoved(List<GameObject> movedObjects, bool refreshPathfinder = true)
    {
        if (movedObjects == null || movedObjects.Count == 0) return 0;

        SpaceCasino.PlanetEnvironment.BuildObjectBrgRenderer renderer = BrgRenderer;
        int refreshedCount = 0;

        if (renderer != null)
        {
            for (int i = 0; i < movedObjects.Count; i++)
            {
                if (renderer.RefreshTransform(movedObjects[i])) refreshedCount++;
            }
        }

        // 動かした配置物はコライダーも古いままなので、物理と経路探索の障害物を作り直す。
        if (refreshPathfinder) RefreshPathfinderObstacles();
        OnPlacementVisualChanged?.Invoke();
        return refreshedCount;
    }

    /// <summary>
    /// 配置済みオブジェクトを <paramref name="results"/> に詰める（右クリック選択の絞り込み用）。
    /// 毎フレーム呼ぶ用途ではないので、呼び出し側で使い回すリストを渡すこと。
    /// </summary>
    public void CollectPlacedObjects(List<GameObject> results)
    {
        if (results == null) return;

        results.Clear();
        foreach (KeyValuePair<string, GameObject> pair in _placedObjects)
        {
            if (pair.Value != null) results.Add(pair.Value);
        }
    }

    internal bool TryGetRegisteredPlacement(string uniqueId, out GameObject placement)
    {
        return _placedObjects.TryGetValue(uniqueId, out placement) && placement != null;
    }

    /// <summary>
    /// 生成済みの設置物をまとめて登録する（デフォルト草の一括配置用）。
    /// 1個ずつ RegisterPlacedObject を呼ぶと Physics.SyncTransforms と経路探索通知が
    /// そのたびに走って起動が止まるため、最後に一度だけまとめて反映する。
    /// </summary>
    public void RegisterPlacedObjectsBulk(List<GameObject> objects, int dataIndex)
    {
        if (objects == null || objects.Count == 0) return;

        for (int i = 0; i < objects.Count; i++)
        {
            GameObject obj = objects[i];
            if (obj == null) continue;

            if (!obj.TryGetComponent<PlacedObjectMarker>(out PlacedObjectMarker marker))
            {
                marker = obj.AddComponent<PlacedObjectMarker>();
            }

            marker.DataIndex = dataIndex;
            if (_placedObjects.ContainsKey(marker.UniqueId)) continue;

            _placedObjects.Add(marker.UniqueId, obj);
            AttachToBrg(obj, dataIndex);
            AddPlacementJudgeTarget(obj);
        }

        Physics.SyncTransforms();
        RefreshPathfinderObstacles();
        OnPlacementVisualChanged?.Invoke();
    }

    /// <summary>
    /// 手続き地形の適用が終わるまで待つ。地形を使わない惑星では即座に返る。
    ///
    /// ⚠️ 配置物のスキャン／登録より前に必ず待つこと。
    ///    地形適用の中で RepairPlacedObjectPositions が配置物を地表へ動かすため、
    ///    先にスキャンすると BRG・配置判定ボックス・経路探索の障害物が
    ///    すべて「動かす前の座標」で作られてしまう。
    /// </summary>
    public async UniTask WaitUntilTerrainAppliedAsync(CancellationToken cancellationToken)
    {
        if (_terrainApplier == null) return;
        if (_terrainApplier.IsApplied) return;

        // 万一 ApplyAsync が例外で落ちても、ロード画面で無限に固まらないようにする。
        float deadline = Time.realtimeSinceStartup + TERRAIN_APPLY_WAIT_TIMEOUT_SECONDS;
        await UniTask.WaitUntil(
            () => _terrainApplier.IsApplied || Time.realtimeSinceStartup >= deadline,
            cancellationToken: cancellationToken);

        if (!_terrainApplier.IsApplied)
        {
            Debug.LogError(
                $"[PlanetCtrl] 地形の適用が {TERRAIN_APPLY_WAIT_TIMEOUT_SECONDS} 秒以内に完了しませんでした。" +
                "配置物が地中に描画される可能性があります。");
        }
    }

    /// <summary>
    /// 地形メッシュを作り直したあとに、建築スナップ用のキャッシュと経路探索グラフを作り直す。
    /// マルチプレイのゲストがホストのシードで地形を再生成したときに呼ばれる。
    /// ⚠️ これを呼ばないと、スナップ点も NPC の経路も旧地形のまま残る。
    /// </summary>
    public void RebuildAfterTerrainRegenerated()
    {
        BuildMeshSnapCache();

        Pathfinder = ResolvePathfinder();
        Pathfinder?.RebuildGraph();
    }

    /// <summary>整地の経路更新は別途フレーム分散するため、ここではスナップだけ更新する。</summary>
    public void RefreshTerrainSnapCache() => BuildMeshSnapCache();

    /// <summary>
    /// デフォルトの草と既設クリスタルを建築オブジェクトとして配置する（新規セーブの初回のみ）。
    /// 手続き地形を使わない惑星では何もしない。
    /// </summary>
    public async UniTask SpawnDefaultVegetationAsync(CancellationToken cancellationToken)
    {
        if (_terrainApplier == null) return;
        await _terrainApplier.SpawnDefaultGrassAsync(cancellationToken);

        // 既設クリスタルの建築オブジェクト化も、増殖を避けるため同じ「新規セーブの初回」経路に乗せる。
        await _terrainApplier.SpawnDefaultCrystalsAsync(cancellationToken);
    }

    /// <summary>
    /// 選択解除時に BRG 描画へ戻す。移動後に呼べば新しい行列で焼き直される。
    /// 回収などで配置物リストから消えている場合は戻さない。
    /// </summary>
    public void AttachPlacedObjectToBrgAfterSelection(GameObject obj, int dataIndex)
    {
        if (obj == null) return;
        if (!obj.TryGetComponent<PlacedObjectMarker>(out var marker)) return;
        if (!_placedObjects.ContainsKey(marker.UniqueId)) return;

        if (dataIndex < 0)
        {
            dataIndex = marker.DataIndex;
        }

        AttachToBrg(obj, dataIndex);
    }

    // 経路探索システムへの参照（動的障害物更新用）
    public SphericalPathfinder Pathfinder;

    // メッシュの頂点・辺中点のキャッシュ（ワールド座標）
    private Vector3[] _cachedVertices = null;
    private Vector3[] _cachedEdgeMidpoints = null;
    private Vector3[] _cachedNavigationPoints = null;
    private int[] _cachedNavigationEdges = null;

    private const float MeshPointKeyScale = 1000f;
    private const float MinimumPlacementBoxExtent = 0.01f;

    private struct BuildPlacementBox
    {
        public Vector3 Center;
        public Vector3 HalfExtents;
        public Quaternion Rotation;
    }

#if UNITY_EDITOR
    [Header("Editor Only Random Build Placement")]
    [SerializeField] private List<BuildObjectData> _editorRandomBuildObjectCandidates = new List<BuildObjectData>();
    [SerializeField] private int _editorRandomPlacementCount = 10;
    [SerializeField] private bool _editorUseRandomSeed = false;
    [SerializeField] private int _editorRandomSeed = 0;
    [SerializeField] private bool _editorAvoidOccupiedGridPoints = true;
    [SerializeField] private bool _editorRandomizeYaw = true;
    [SerializeField] private float _editorOccupiedGridPointRadius = 0.25f;
#endif

    [Header("Build Placement Validation")]
    [SerializeField] private LayerMask _buildPlacementObjectLayers = 1 << 16;
    [SerializeField, Min(0f)] private float _buildPlacementObjectPadding = 0f;
    [SerializeField, Min(0.01f)] private float _buildPlacementFallbackRadius = 1.5f;

#if UNITY_EDITOR
    [Header("Build Placement Validation Gizmos")]
    [SerializeField] private bool _showBuildPlacementObjectValidationGizmos = true;
    [SerializeField] private bool _showBuildPlacementBaseRadiusGizmos = false;
    [SerializeField] private bool _enableBuildPlacementObjectPaddingSceneHandle = true;
    [SerializeField] private Color _buildPlacementObjectRadiusGizmoColor = new Color(1f, 0.45f, 0f, 0.85f);
    [SerializeField] private Color _buildPlacementObjectBaseRadiusGizmoColor = new Color(1f, 1f, 1f, 0.25f);
#endif

    private readonly Collider[] _placementValidationHits = new Collider[64];

    // 配置判定ボックス（OBB）用の再利用バッファ
    private readonly List<PlacementJudgeWorldBox> _candidatePlacementBoxes = new List<PlacementJudgeWorldBox>();
    private readonly List<PlacementJudgeWorldBox> _blockerPlacementBoxes = new List<PlacementJudgeWorldBox>();
    private readonly List<BuildObjectCtrl> _buildObjectCtrlBuffer = new List<BuildObjectCtrl>();

    /// <summary>
    /// 建築オブジェクトのスキャン・復元が完了したかどうか
    /// </summary>
    public bool IsReady { get; private set; } = false;

    /// <summary>
    /// 静的惑星（SaveManager 非登録・建築不可の観賞用惑星）かどうか
    /// </summary>
    public bool IsStaticPlanet => _isStaticPlanet;

    /// <summary>
    /// 惑星のワールドスケールを考慮した半径。
    /// SphereCollider.radius はローカルスケール基準のため、最大スケール軸で補正する。
    /// </summary>
    public float PlanetRadius
    {
        get
        {
            if (_planetCollider == null) return 0f;
            float scale = Mathf.Max(
                Mathf.Abs(transform.lossyScale.x),
                Mathf.Abs(transform.lossyScale.y),
                Mathf.Abs(transform.lossyScale.z));
            return _planetCollider.radius * scale;
        }
    }

    private async UniTaskVoid Start()
    {
        // 静的惑星はセーブ・建築の対象外のため SaveManager へ登録しない
        if (!_isStaticPlanet)
        {
            await UniTask.WaitUntil(() => SaveManager.Instance != null,
                cancellationToken: this.GetCancellationTokenOnDestroy());
            SaveManager.Instance.SetPlanetCtrl(this);
        }

        // 手続き地形を使う惑星では、地形の適用が終わるまでメッシュキャッシュを構築してはならない。
        // シード未確定のままキャッシュを作ると、建築のスナップ点が最終地形とずれる。
        if (_terrainApplier != null)
        {
            await _terrainApplier.ApplyAsync(this.GetCancellationTokenOnDestroy());
        }

        // メッシュキャッシュを初期化
        if (ResolveBuildSnapMesh() != null)
        {
            BuildMeshSnapCache();
        }

        Pathfinder = ResolvePathfinder();

        ScanExistingPlacedObjects();
    }

    /// <summary>
    /// この惑星に対応する SphericalPathfinder を解決する。
    /// 本星＋カジノ惑星のように複数の惑星が同一シーンへ共存するため、
    /// 自身を参照している Pathfinder（または自身の子の Pathfinder）を優先して選択する。
    /// </summary>
    private SphericalPathfinder ResolvePathfinder()
    {
        // Inspector で明示的に割り当て済みならそれを使う
        if (Pathfinder != null) return Pathfinder;

        SphericalPathfinder fallback = null;
        SphericalPathfinder[] pathfinders = FindObjectsByType<SphericalPathfinder>(FindObjectsSortMode.None);
        foreach (SphericalPathfinder pathfinder in pathfinders)
        {
            if (pathfinder == null) continue;
            if (pathfinder.Planet == this || pathfinder.transform.IsChildOf(transform)) return pathfinder;

            // 惑星参照が未設定の Pathfinder は SaveManager 登録惑星（本星）に紐づく想定のため、
            // 静的惑星のフォールバック先にはしない
            if (pathfinder.Planet == null && !_isStaticPlanet) fallback = fallback != null ? fallback : pathfinder;
        }

        return fallback;
    }

#if UNITY_EDITOR
    private void OnValidate()
    {
        if (_rebuildCache && ResolvePlanetMeshFilter() != null && Application.isPlaying)
        {
            BuildMeshSnapCache();
            _rebuildCache = false;
        }
    }
#endif

    private MeshFilter ResolvePlanetMeshFilter()
    {
        if (_planetMeshFilter != null)
        {
            return _planetMeshFilter;
        }

        _planetMeshFilter = GetComponent<MeshFilter>();
        if (_planetMeshFilter == null)
        {
            _planetMeshFilter = GetComponentInChildren<MeshFilter>(true);
        }

        return _planetMeshFilter;
    }

    /// <summary>
    /// 建築スナップに使うメッシュを返す。
    /// 手続き地形の場合は描画メッシュより低解像度の専用メッシュを使う。
    /// 描画メッシュ（1面64解像度＝24,576頂点）をそのままスナップ点にすると、
    /// GetNearestMeshVertex の線形走査が約98,000点へ増える。
    /// 現行のスナップ解像度は31で、ナビ点は約21,780点（頂点＋辺中点）。
    /// </summary>
    private Mesh ResolveBuildSnapMesh()
    {
        if (_terrainApplier != null && _terrainApplier.BuildSnapMesh != null)
        {
            return _terrainApplier.BuildSnapMesh;
        }

        MeshFilter meshFilter = ResolvePlanetMeshFilter();
        return meshFilter != null ? meshFilter.sharedMesh : null;
    }

    /// <summary>
    /// メッシュの頂点と辺中点をキャッシュ（ワールド座標に変換）
    /// </summary>
    private void BuildMeshSnapCache()
    {
        Mesh mesh = ResolveBuildSnapMesh();
        if (mesh == null)
        {
            Debug.LogWarning("[PlanetCtrl] 建築スナップ用メッシュが取得できません。");
            return;
        }

        Vector3[] localVertices = mesh.vertices;
        int[] triangles = mesh.triangles;

        var uniqueVertices = new List<Vector3>();
        var vertexLookup = new Dictionary<Vector3Int, int>();
        var navigationPoints = new List<Vector3>();
        var navigationPointLookup = new Dictionary<Vector3Int, int>();
        int[] navVertexByMeshIndex = new int[localVertices.Length];

        for (int i = 0; i < localVertices.Length; i++)
        {
            Vector3 worldVertex = transform.TransformPoint(localVertices[i]);
            AddUniquePoint(worldVertex, vertexLookup, uniqueVertices);
            navVertexByMeshIndex[i] = AddUniquePoint(worldVertex, navigationPointLookup, navigationPoints);
        }

        var edgeMidpointsList = new List<Vector3>();
        var meshEdgeKeys = new HashSet<ulong>();
        var navigationEdges = new List<int>();
        var navigationEdgeKeys = new HashSet<ulong>();

        for (int i = 0; i < triangles.Length; i += 3)
        {
            AddMeshNavigationEdge(triangles[i], triangles[i + 1]);
            AddMeshNavigationEdge(triangles[i + 1], triangles[i + 2]);
            AddMeshNavigationEdge(triangles[i + 2], triangles[i]);
        }

        _cachedVertices = uniqueVertices.ToArray();
        _cachedEdgeMidpoints = edgeMidpointsList.ToArray();
        _cachedNavigationPoints = navigationPoints.ToArray();
        _cachedNavigationEdges = navigationEdges.ToArray();

        Debug.Log($"[PlanetCtrl] メッシュキャッシュ構築完了: " +
                  $"頂点数={_cachedVertices.Length}, 辺中点数={_cachedEdgeMidpoints.Length}");

        void AddMeshNavigationEdge(int meshIndexA, int meshIndexB)
        {
            int navVertexA = navVertexByMeshIndex[meshIndexA];
            int navVertexB = navVertexByMeshIndex[meshIndexB];
            ulong meshEdgeKey = GetEdgeKey(navVertexA, navVertexB);
            if (!meshEdgeKeys.Add(meshEdgeKey)) return;

            Vector3 midpoint = (navigationPoints[navVertexA] + navigationPoints[navVertexB]) * 0.5f;
            edgeMidpointsList.Add(midpoint);

            int navMidpoint = AddUniquePoint(midpoint, navigationPointLookup, navigationPoints);
            AddNavigationEdge(navVertexA, navMidpoint);
            AddNavigationEdge(navMidpoint, navVertexB);
        }

        void AddNavigationEdge(int nodeA, int nodeB)
        {
            if (nodeA == nodeB) return;
            ulong key = GetEdgeKey(nodeA, nodeB);
            if (!navigationEdgeKeys.Add(key)) return;

            navigationEdges.Add(nodeA);
            navigationEdges.Add(nodeB);
        }
    }

    public bool TryGetMeshNavigationGraph(out Vector3[] points, out int[] edges)
    {
        if ((_cachedNavigationPoints == null || _cachedNavigationEdges == null) && ResolvePlanetMeshFilter() != null)
        {
            BuildMeshSnapCache();
        }

        points = _cachedNavigationPoints;
        edges = _cachedNavigationEdges;
        return points != null && points.Length > 0 && edges != null && edges.Length > 0;
    }

    private static int AddUniquePoint(Vector3 point, Dictionary<Vector3Int, int> lookup, List<Vector3> points)
    {
        Vector3Int key = GetPointKey(point);
        if (lookup.TryGetValue(key, out int index))
        {
            return index;
        }

        index = points.Count;
        lookup.Add(key, index);
        points.Add(point);
        return index;
    }

    private static Vector3Int GetPointKey(Vector3 point)
    {
        return new Vector3Int(
            Mathf.RoundToInt(point.x * MeshPointKeyScale),
            Mathf.RoundToInt(point.y * MeshPointKeyScale),
            Mathf.RoundToInt(point.z * MeshPointKeyScale));
    }

    private static ulong GetEdgeKey(int indexA, int indexB)
    {
        uint min = (uint)Mathf.Min(indexA, indexB);
        uint max = (uint)Mathf.Max(indexA, indexB);
        return ((ulong)min << 32) | max;
    }

#if UNITY_EDITOR
    public int EditorPlaceRandomBuildObjects()
    {
        if (_editorRandomPlacementCount <= 0)
        {
            Debug.LogWarning("[PlanetCtrl] Random placement count must be greater than 0.");
            return 0;
        }

        var candidates = _editorRandomBuildObjectCandidates
            .Where(data => data != null && data.BuildObjPrefab != null)
            .ToList();

        if (candidates.Count == 0)
        {
            Debug.LogWarning("[PlanetCtrl] No BuildObjectData candidates with prefabs are assigned.");
            return 0;
        }

        if (!TryGetMeshNavigationGraph(out Vector3[] points, out _))
        {
            Debug.LogWarning("[PlanetCtrl] Mesh navigation graph is not available.");
            return 0;
        }

        var availablePoints = new List<Vector3>(points);
        if (_editorAvoidOccupiedGridPoints)
        {
            RemoveOccupiedEditorGridPoints(availablePoints);
        }

        if (availablePoints.Count == 0)
        {
            Debug.LogWarning("[PlanetCtrl] No available grid points for random placement.");
            return 0;
        }

        int requestedPlaceCount = Mathf.Min(_editorRandomPlacementCount, availablePoints.Count);
        var random = _editorUseRandomSeed ? new System.Random(_editorRandomSeed) : new System.Random();
        int undoGroup = UnityEditor.Undo.GetCurrentGroup();
        UnityEditor.Undo.SetCurrentGroupName("Random Place Build Objects");

        int placedCount = 0;
        while (placedCount < requestedPlaceCount && availablePoints.Count > 0)
        {
            int pointIndex = random.Next(availablePoints.Count);
            Vector3 position = availablePoints[pointIndex];
            availablePoints.RemoveAt(pointIndex);

            BuildObjectData buildData = candidates[random.Next(candidates.Count)];
            GameObject placedObject = UnityEditor.PrefabUtility.InstantiatePrefab(buildData.BuildObjPrefab, transform) as GameObject;
            if (placedObject == null)
            {
                placedObject = Instantiate(buildData.BuildObjPrefab, transform);
            }

            placedObject.transform.position = position;
            placedObject.transform.rotation = GetEditorRandomBuildRotation(position, random);

            if (!CanPlaceBuildObject(placedObject, placedObject, out _))
            {
                DestroyImmediate(placedObject);
                continue;
            }

            UnityEditor.Undo.RegisterCreatedObjectUndo(placedObject, "Place Build Object");
            UnityEditor.Undo.RecordObject(placedObject.transform, "Move Build Object");

            RegisterPlacedObject(placedObject, buildData.DataIndex);
            UnityEditor.EditorUtility.SetDirty(placedObject);
            placedCount++;
        }

        UnityEditor.Undo.CollapseUndoOperations(undoGroup);
        UnityEditor.EditorUtility.SetDirty(this);
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(gameObject.scene);
        RefreshPathfinderObstacles();

        Debug.Log($"[PlanetCtrl] Random placed {placedCount} build objects.");
        return placedCount;
    }

    private void RemoveOccupiedEditorGridPoints(List<Vector3> points)
    {
        if (points == null || points.Count == 0) return;

        PlacedObjectMarker[] markers = GetComponentsInChildren<PlacedObjectMarker>(true);
        if (markers == null || markers.Length == 0) return;

        float radiusSqr = Mathf.Max(0.001f, _editorOccupiedGridPointRadius);
        radiusSqr *= radiusSqr;

        for (int i = points.Count - 1; i >= 0; i--)
        {
            Vector3 point = points[i];
            bool occupied = false;

            foreach (PlacedObjectMarker marker in markers)
            {
                if (marker == null) continue;
                if ((marker.transform.position - point).sqrMagnitude <= radiusSqr)
                {
                    occupied = true;
                    break;
                }
            }

            if (occupied)
            {
                points.RemoveAt(i);
            }
        }
    }

    private Quaternion GetEditorRandomBuildRotation(Vector3 position, System.Random random)
    {
        Vector3 directionToCenter = (transform.position - position).normalized;
        if (directionToCenter == Vector3.zero)
        {
            directionToCenter = Vector3.down;
        }

        Quaternion baseRotation = Quaternion.FromToRotation(Vector3.down, directionToCenter);
        if (!_editorRandomizeYaw)
        {
            return baseRotation;
        }

        float yaw = random.Next(8) * 45f;
        Quaternion yawRotation = Quaternion.AngleAxis(yaw, -directionToCenter);
        return yawRotation * baseRotation;
    }
#endif

    /// <summary>
    /// 指定した座標に最も近いメッシュの頂点を返す（ワールド座標）
    /// </summary>
    public Vector3 GetNearestMeshVertex(Vector3 worldPos)
    {
        if (_cachedVertices == null || _cachedVertices.Length == 0)
        {
            Debug.LogWarning("[PlanetCtrl] メッシュキャッシュが未構築です。");
            return worldPos;
        }

        Vector3 nearestVertex = _cachedVertices[0];
        float minDistSqr = (worldPos - nearestVertex).sqrMagnitude;

        for (int i = 1; i < _cachedVertices.Length; i++)
        {
            float distSqr = (worldPos - _cachedVertices[i]).sqrMagnitude;
            if (distSqr < minDistSqr)
            {
                minDistSqr = distSqr;
                nearestVertex = _cachedVertices[i];
            }
        }

        return nearestVertex;
    }

    /// <summary>
    /// 指定した座標に最も近いメッシュの辺中点を返す（ワールド座標）
    /// </summary>
    public Vector3 GetNearestMeshEdgeMidpoint(Vector3 worldPos)
    {
        if (_cachedEdgeMidpoints == null || _cachedEdgeMidpoints.Length == 0)
        {
            Debug.LogWarning("[PlanetCtrl] 辺中点キャッシュが未構築です。");
            return worldPos;
        }

        Vector3 nearestMidpoint = _cachedEdgeMidpoints[0];
        float minDistSqr = (worldPos - nearestMidpoint).sqrMagnitude;

        for (int i = 1; i < _cachedEdgeMidpoints.Length; i++)
        {
            float distSqr = (worldPos - _cachedEdgeMidpoints[i]).sqrMagnitude;
            if (distSqr < minDistSqr)
            {
                minDistSqr = distSqr;
                nearestMidpoint = _cachedEdgeMidpoints[i];
            }
        }

        return nearestMidpoint;
    }

    public bool CanPlaceBuildObject(GameObject candidateObject, GameObject ignoreObject, out string reason)
    {
        reason = string.Empty;

        if (candidateObject == null)
        {
            reason = "配置対象の建築物がありません。";
            return false;
        }

        Physics.SyncTransforms();

        // 配置判定はNPC用トリガーとは独立した「配置判定ボックス」（四角形）で行う
        var activityArea = SpaceCasino.PlanetEnvironment.HomePlanet.HomePlanetActivityArea.ForPlanet(this);
        if (activityArea != null && !activityArea.CanPlace(candidateObject))
        {
            reason = "緑化して活動範囲を広げると建築できます。";
            return false;
        }
        CollectPlacementJudgeBoxes(candidateObject, _buildPlacementObjectPadding, _candidatePlacementBoxes);

        // 1) 建築物以外の障害物（BuildObjectCtrl を持たないレイヤー上のコライダー）との重なりチェック
        for (int i = 0; i < _candidatePlacementBoxes.Count; i++)
        {
            PlacementJudgeWorldBox judgeBox = _candidatePlacementBoxes[i];
            BuildPlacementBox checkBox = new BuildPlacementBox
            {
                Center = judgeBox.Center,
                HalfExtents = judgeBox.HalfExtents,
                Rotation = judgeBox.Rotation
            };

            if (HasBlockingBuildObject(checkBox, ignoreObject))
            {
                reason = "近くに別の建築物があります。";
                return false;
            }
        }

        // 2) 既存建築物の配置判定ボックスとの重なりチェック（OBB同士）
        if (HasOverlappingPlacementJudgeBox(candidateObject, ignoreObject))
        {
            reason = "近くに別の建築物があります。";
            return false;
        }

        return true;
    }

    /// <summary>
    /// 対象オブジェクトの配置判定ボックスを収集する。
    /// BuildObjectCtrl があればその設定（カスタム or 自動算出）を使い、
    /// 無い場合は従来どおりコライダー／レンダラー境界から1個生成する。
    /// </summary>
    private void CollectPlacementJudgeBoxes(GameObject obj, float horizontalPadding, List<PlacementJudgeWorldBox> results)
    {
        results.Clear();
        if (obj == null) return;

        if (obj.TryGetComponent<BuildObjectCtrl>(out BuildObjectCtrl buildObjectCtrl))
        {
            // 判定除外オブジェクト（床デカール等）はボックスを持たない
            if (buildObjectCtrl.ExcludeFromPlacementJudge) return;
            if (buildObjectCtrl.GetPlacementJudgeWorldBoxes(results, horizontalPadding) > 0) return;
        }

        BuildPlacementBox legacyBox = GetBuildPlacementBox(obj, horizontalPadding);
        results.Add(new PlacementJudgeWorldBox
        {
            Center = legacyBox.Center,
            HalfExtents = legacyBox.HalfExtents,
            Rotation = legacyBox.Rotation
        });
    }

    /// <summary>
    /// 配置判定に参加する（＝ExcludeFromPlacementJudge が false の）設置物の BuildObjectCtrl。
    /// 草を建築オブジェクト化すると数千個になるため、毎回 GetComponentsInChildren で
    /// 全走査すると建築モードが重くなる。登録／解除のタイミングで差分更新する。
    /// </summary>
    private readonly List<BuildObjectCtrl> _placementJudgeTargets = new List<BuildObjectCtrl>();

    /// <summary>配置判定対象リストへ追加する（既に入っていれば何もしない）。</summary>
    private void AddPlacementJudgeTarget(GameObject obj)
    {
        if (obj == null) return;
        if (!obj.TryGetComponent<BuildObjectCtrl>(out BuildObjectCtrl ctrl)) return;
        if (ctrl.ExcludeFromPlacementJudge) return;
        if (_placementJudgeTargets.Contains(ctrl)) return;
        _placementJudgeTargets.Add(ctrl);
    }

    /// <summary>配置判定対象リストから外す。</summary>
    private void RemovePlacementJudgeTarget(GameObject obj)
    {
        if (obj == null) return;
        if (!obj.TryGetComponent<BuildObjectCtrl>(out BuildObjectCtrl ctrl)) return;
        _placementJudgeTargets.Remove(ctrl);
    }

    /// <summary>
    /// 惑星上の既存建築物の配置判定ボックスと候補ボックスが重なっているか判定する
    /// </summary>
    private bool HasOverlappingPlacementJudgeBox(GameObject candidateObject, GameObject ignoreObject)
    {
        if (_candidatePlacementBoxes.Count == 0) return false;

        // 破棄済みの要素を掃除しつつ判定する
        for (int i = _placementJudgeTargets.Count - 1; i >= 0; i--)
        {
            if (_placementJudgeTargets[i] == null) _placementJudgeTargets.RemoveAt(i);
        }

        _buildObjectCtrlBuffer.Clear();
        _buildObjectCtrlBuffer.AddRange(_placementJudgeTargets);

        for (int i = 0; i < _buildObjectCtrlBuffer.Count; i++)
        {
            BuildObjectCtrl other = _buildObjectCtrlBuffer[i];
            if (other == null) continue;

            Transform otherTransform = other.transform;
            if (candidateObject != null &&
                (otherTransform == candidateObject.transform || otherTransform.IsChildOf(candidateObject.transform)))
                continue;
            if (ignoreObject != null &&
                (otherTransform == ignoreObject.transform || otherTransform.IsChildOf(ignoreObject.transform)))
                continue;

            _blockerPlacementBoxes.Clear();
            if (other.GetPlacementJudgeWorldBoxes(_blockerPlacementBoxes) == 0) continue;

            for (int c = 0; c < _candidatePlacementBoxes.Count; c++)
            {
                for (int b = 0; b < _blockerPlacementBoxes.Count; b++)
                {
                    if (OrientedBoxesIntersect(_candidatePlacementBoxes[c], _blockerPlacementBoxes[b]))
                        return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// OBB同士の交差判定（分離軸定理・15軸）
    /// </summary>
    private static bool OrientedBoxesIntersect(PlacementJudgeWorldBox a, PlacementJudgeWorldBox b)
    {
        Vector3 aAxisX = a.Rotation * Vector3.right;
        Vector3 aAxisY = a.Rotation * Vector3.up;
        Vector3 aAxisZ = a.Rotation * Vector3.forward;
        Vector3 bAxisX = b.Rotation * Vector3.right;
        Vector3 bAxisY = b.Rotation * Vector3.up;
        Vector3 bAxisZ = b.Rotation * Vector3.forward;
        Vector3 centerDelta = b.Center - a.Center;

        bool SeparatedOnAxis(Vector3 axis)
        {
            // 平行な軸同士の外積はゼロベクトルになるため分離軸として扱わない
            if (axis.sqrMagnitude < 0.000001f) return false;

            float projectionA =
                a.HalfExtents.x * Mathf.Abs(Vector3.Dot(aAxisX, axis)) +
                a.HalfExtents.y * Mathf.Abs(Vector3.Dot(aAxisY, axis)) +
                a.HalfExtents.z * Mathf.Abs(Vector3.Dot(aAxisZ, axis));
            float projectionB =
                b.HalfExtents.x * Mathf.Abs(Vector3.Dot(bAxisX, axis)) +
                b.HalfExtents.y * Mathf.Abs(Vector3.Dot(bAxisY, axis)) +
                b.HalfExtents.z * Mathf.Abs(Vector3.Dot(bAxisZ, axis));

            return Mathf.Abs(Vector3.Dot(centerDelta, axis)) > projectionA + projectionB;
        }

        if (SeparatedOnAxis(aAxisX) || SeparatedOnAxis(aAxisY) || SeparatedOnAxis(aAxisZ)) return false;
        if (SeparatedOnAxis(bAxisX) || SeparatedOnAxis(bAxisY) || SeparatedOnAxis(bAxisZ)) return false;

        if (SeparatedOnAxis(Vector3.Cross(aAxisX, bAxisX)) ||
            SeparatedOnAxis(Vector3.Cross(aAxisX, bAxisY)) ||
            SeparatedOnAxis(Vector3.Cross(aAxisX, bAxisZ)) ||
            SeparatedOnAxis(Vector3.Cross(aAxisY, bAxisX)) ||
            SeparatedOnAxis(Vector3.Cross(aAxisY, bAxisY)) ||
            SeparatedOnAxis(Vector3.Cross(aAxisY, bAxisZ)) ||
            SeparatedOnAxis(Vector3.Cross(aAxisZ, bAxisX)) ||
            SeparatedOnAxis(Vector3.Cross(aAxisZ, bAxisY)) ||
            SeparatedOnAxis(Vector3.Cross(aAxisZ, bAxisZ)))
            return false;

        return true;
    }

    private BuildPlacementBox GetBuildPlacementBox(GameObject candidateObject, float horizontalPadding)
    {
        horizontalPadding = Mathf.Max(0f, horizontalPadding);

        if (TryGetObjectLocalBounds(candidateObject, out Bounds localBounds))
        {
            Transform candidateTransform = candidateObject.transform;
            Vector3 halfExtents = GetWorldHalfExtents(candidateTransform, localBounds.extents);
            halfExtents.x = Mathf.Max(MinimumPlacementBoxExtent, halfExtents.x + horizontalPadding);
            halfExtents.y = Mathf.Max(MinimumPlacementBoxExtent, halfExtents.y);
            halfExtents.z = Mathf.Max(MinimumPlacementBoxExtent, halfExtents.z + horizontalPadding);

            return new BuildPlacementBox
            {
                Center = candidateTransform.TransformPoint(localBounds.center),
                HalfExtents = halfExtents,
                Rotation = candidateTransform.rotation
            };
        }

        float fallbackHorizontalExtent = Mathf.Max(MinimumPlacementBoxExtent, _buildPlacementFallbackRadius + horizontalPadding);
        float fallbackVerticalExtent = Mathf.Max(MinimumPlacementBoxExtent, _buildPlacementFallbackRadius);
        Vector3 fallbackHalfExtents = new Vector3(fallbackHorizontalExtent, fallbackVerticalExtent, fallbackHorizontalExtent);

        return new BuildPlacementBox
        {
            Center = candidateObject.transform.position,
            HalfExtents = fallbackHalfExtents,
            Rotation = candidateObject.transform.rotation
        };
    }

    private static Vector3 GetWorldHalfExtents(Transform targetTransform, Vector3 localExtents)
    {
        return new Vector3(
            Mathf.Max(MinimumPlacementBoxExtent, targetTransform.TransformVector(localExtents.x, 0f, 0f).magnitude),
            Mathf.Max(MinimumPlacementBoxExtent, targetTransform.TransformVector(0f, localExtents.y, 0f).magnitude),
            Mathf.Max(MinimumPlacementBoxExtent, targetTransform.TransformVector(0f, 0f, localExtents.z).magnitude));
    }

#if UNITY_EDITOR
    public bool ShowBuildPlacementObjectValidationGizmos => _showBuildPlacementObjectValidationGizmos;
    public bool EnableBuildPlacementObjectPaddingSceneHandle => _enableBuildPlacementObjectPaddingSceneHandle;
    public Color BuildPlacementObjectRadiusGizmoColor => _buildPlacementObjectRadiusGizmoColor;
    public float BuildPlacementObjectPadding => Mathf.Max(0f, _buildPlacementObjectPadding);

    public void SetBuildPlacementObjectPadding(float padding)
    {
        _buildPlacementObjectPadding = Mathf.Max(0f, padding);
    }
#endif

    /// <summary>
    /// 配置判定ボックスを取り出す。Sceneギズモ／ハンドルのほか、
    /// ランタイム側のツール（<see cref="SpaceCasino.Capture.TownPlanPlacer"/>）からも呼ぶため、
    /// エディタ専用ブロックの外に置いている。ここを #if UNITY_EDITOR の中へ戻すと
    /// エディタでは通るのにプレイヤービルドだけコンパイルが落ちる。
    /// </summary>
    public bool TryGetBuildPlacementObjectValidationBox(GameObject candidateObject, out Vector3 center, out Vector3 baseHalfExtents, out Vector3 validationHalfExtents, out Quaternion rotation)
    {
        center = Vector3.zero;
        baseHalfExtents = Vector3.zero;
        validationHalfExtents = Vector3.zero;
        rotation = Quaternion.identity;

        if (candidateObject == null)
            return false;

        CollectPlacementJudgeBoxes(candidateObject, 0f, _candidatePlacementBoxes);
        if (_candidatePlacementBoxes.Count == 0)
            return false;

        // 複数ボックスを持つ場合は先頭のボックスを代表としてハンドル表示に使う
        PlacementJudgeWorldBox baseBox = _candidatePlacementBoxes[0];
        float padding = Mathf.Max(0f, _buildPlacementObjectPadding);
        center = baseBox.Center;
        baseHalfExtents = baseBox.HalfExtents;
        validationHalfExtents = baseBox.HalfExtents + new Vector3(padding, 0f, padding);
        rotation = baseBox.Rotation;
        return true;
    }

    private bool HasBlockingBuildObject(BuildPlacementBox placementBox, GameObject ignoreObject)
    {
        int hitCount = Physics.OverlapBoxNonAlloc(
            placementBox.Center,
            placementBox.HalfExtents,
            _placementValidationHits,
            placementBox.Rotation,
            _buildPlacementObjectLayers,
            QueryTriggerInteraction.Collide);

        for (int i = 0; i < hitCount; i++)
        {
            Collider hit = _placementValidationHits[i];
            if (hit == null) continue;
            if (IsIgnoredPlacementHit(hit, ignoreObject)) continue;

            // BuildObjectCtrl 配下のコライダー（NPC用トリガー等）は配置判定ボックス側で扱うため無視する
            if (hit.GetComponentInParent<BuildObjectCtrl>() != null) continue;

            return true;
        }

        return false;
    }

    private static bool IsIgnoredPlacementHit(Collider hit, GameObject ignoreObject)
    {
        if (hit == null || ignoreObject == null) return false;

        Transform ignoredTransform = ignoreObject.transform;
        Transform hitTransform = hit.transform;
        return hitTransform == ignoredTransform || hitTransform.IsChildOf(ignoredTransform);
    }

    public void ScanExistingPlacedObjects()
    {
        _tempMarkerList.Clear();
        GetComponentsInChildren(false, _tempMarkerList);

        foreach (PlacedObjectMarker marker in _tempMarkerList)
        {
            if (!_placedObjects.ContainsKey(marker.UniqueId))
            {
                TryGroundGrassBuildObject(marker.gameObject, marker.DataIndex);
                _placedObjects.Add(marker.UniqueId, marker.gameObject);
                AttachToBrg(marker.gameObject, marker.DataIndex);
                AddPlacementJudgeTarget(marker.gameObject);
            }
        }

        IsReady = true;
        RefreshPathfinderObstacles();
    }

    public void RegisterPlacedObject(GameObject obj, int dataIndex)
    {
        if (!obj.TryGetComponent<PlacedObjectMarker>(out var marker))
        {
            marker = obj.AddComponent<PlacedObjectMarker>();
        }

        marker.DataIndex = dataIndex;

        if (!_placedObjects.ContainsKey(marker.UniqueId))
        {
            TryGroundGrassBuildObject(obj, dataIndex);
            _placedObjects.Add(marker.UniqueId, obj);
            AttachToBrg(obj, dataIndex);
            AddPlacementJudgeTarget(obj);
        }

        // 経路探索システムに障害物を通知
        Physics.SyncTransforms();
        NotifyPathfinderObstacleAdded(obj);

        // 配置オブジェクトがダートデカールを含む場合があるため構成キャッシュを無効化する
        ProceduralDirtDecalRegistry.MarkStructureDirty();

        // マルチプレイ: ゲストへ設置を通知する（ソロ時は購読者なしで何も起きない）
        OnPlacedObjectAdded?.Invoke(marker);
        OnPlacementVisualChanged?.Invoke();
    }

    public void UnregisterPlacedObject(GameObject obj)
    {
        if (obj == null) return;
        if (!obj.TryGetComponent<PlacedObjectMarker>(out var marker)) return;
        string uniqueId = marker.UniqueId;

        // 掴まれたまま撤去された場合に備え、切ったコライダー等を先に戻しておく
        EndGrabPlacedObject(uniqueId, refreshPathfinder: false);

        _placedObjects.Remove(uniqueId);
        DetachFromBrg(obj);
        RemovePlacementJudgeTarget(obj);

        // 経路探索システムに障害物除去を通知（翌フレームの局所更新は Notify 側が予約する）
        NotifyPathfinderObstacleRemoved(obj);

        // 配置オブジェクトがダートデカールを含む場合があるため構成キャッシュを無効化する
        ProceduralDirtDecalRegistry.MarkStructureDirty();

        // マルチプレイ: ゲストへ撤去を通知する
        OnPlacedObjectRemoved?.Invoke(uniqueId);
        OnPlacementVisualChanged?.Invoke();
    }

    // ---------------- 掴み中の配置物（物理・配置判定・経路探索・セーブから外す） ----------------

    /// <summary>掴み中の配置物1件分の退避情報。</summary>
    private sealed class GrabbedPlacedObjectState
    {
        public GameObject Target;
        public Vector3 LocalPosition;
        public Quaternion LocalRotation;
        public Vector3 ObstacleCenter;
        public float ObstacleRadius;
        public Collider[] DisabledColliders;
    }

    /// <summary>
    /// いま誰かが掴んで移動中の配置物（UniqueId → 掴む直前の状態）。
    /// ⚠️ 掴んでいる間、実体の Transform はカーソルに追従して動き続ける。そのまま扱うと
    ///    ① セーブに空中の座標が焼かれ ② 途中参加のゲストへ空中の座標が配られ
    ///    ③ NPC が空中の障害物を避けて歩き ④ プレイヤーが空中の物に当たる。
    ///    この辞書に載っている間は「掴む直前の姿勢」を正とし、
    ///    物理・配置判定・経路探索からは実体を外しておく。
    /// </summary>
    private readonly Dictionary<string, GrabbedPlacedObjectState> _grabbedPlacedObjects =
        new Dictionary<string, GrabbedPlacedObjectState>();

    private readonly List<PlacementJudgeWorldBox> _grabJudgeBoxWarmupBuffer = new List<PlacementJudgeWorldBox>();
    private readonly List<Collider> _grabColliderBuffer = new List<Collider>();

    /// <summary>その配置物がいま掴まれているか。</summary>
    public bool IsPlacedObjectGrabbed(string uniqueId) =>
        !string.IsNullOrEmpty(uniqueId) && _grabbedPlacedObjects.ContainsKey(uniqueId);

    /// <summary>掴み状態をまとめて設定する（true=掴み開始 / false=掴み終了）。</summary>
    public void SetPlacedObjectGrabbed(string uniqueId, bool grabbed, bool refreshPathfinder = true)
    {
        if (grabbed) BeginGrabPlacedObject(uniqueId);
        else EndGrabPlacedObject(uniqueId, refreshPathfinder);
    }

    /// <summary>
    /// 掴み開始。物理（コライダー）・配置判定ボックス・経路探索の障害物から外し、
    /// 掴む直前の姿勢を控える。既に掴まれている物には何もしない。
    /// </summary>
    public void BeginGrabPlacedObject(string uniqueId)
    {
        if (string.IsNullOrEmpty(uniqueId)) return;
        if (_grabbedPlacedObjects.ContainsKey(uniqueId)) return;
        if (!_placedObjects.TryGetValue(uniqueId, out GameObject obj) || obj == null) return;

        // ⚠️ 判定ボックスのキャッシュを先に温めること。BuildObjectCtrl の自動算出は
        //    「有効なコライダー」を読むため、コライダーを切ってから初回算出されると
        //    形の違うボックス（最悪0個）が焼き付き、以後ずっとその値が使われる。
        if (obj.TryGetComponent<BuildObjectCtrl>(out BuildObjectCtrl warmupCtrl))
        {
            _grabJudgeBoxWarmupBuffer.Clear();
            warmupCtrl.GetPlacementJudgeWorldBoxes(_grabJudgeBoxWarmupBuffer);
            _grabJudgeBoxWarmupBuffer.Clear();
            warmupCtrl.GetSelectionWorldBoxes(_grabJudgeBoxWarmupBuffer);
            _grabJudgeBoxWarmupBuffer.Clear();
        }

        // ⚠️ 経路探索の影響範囲はコライダーを切る前に取ること。
        //    TryGetObjectBounds は無効なコライダーを読まないため、切ったあとでは
        //    「位置＋半径1.5m」の代用値に落ち、大きい建築物の跡が塞がったまま残る。
        // ⚠️ このプロジェクトは Auto Sync Transforms が OFF なので先に同期する。
        Physics.SyncTransforms();
        TryGetObstacleAreaForPathfinder(obj, out Vector3 obstacleCenter, out float obstacleRadius);

        Transform objTransform = obj.transform;
        _grabbedPlacedObjects.Add(uniqueId, new GrabbedPlacedObjectState
        {
            Target = obj,
            LocalPosition = objTransform.localPosition,
            LocalRotation = objTransform.localRotation,
            ObstacleCenter = obstacleCenter,
            ObstacleRadius = obstacleRadius,
            DisabledColliders = DisableCollidersForGrab(obj),
        });

        // 他の建築物を置けるかの判定（配置判定ボックス）からも外す
        RemovePlacementJudgeTarget(obj);

        // 掴んだ跡のノードを歩けるように戻す（コライダーは既に切ってある）。
        // ⚠️ 同期版の RefreshObstaclesArea は使わない。あちらは範囲を絞っても
        //    BuildConnectedComponents / RebuildRoadComponents が全ノード走査になり、
        //    掴んだ瞬間に数百msのヒッチが出る（移動確定側で分散版へ置き換えた経緯と同じ）。
        //    マルチプレイでは他人が掴むたび全員の画面で走るため、なおさら分散版にする。
        Physics.SyncTransforms();
        Pathfinder?.RefreshObstaclesAreasDeferred(
            obstacleCenter, obstacleRadius, obstacleCenter, obstacleRadius);
    }

    /// <summary>
    /// 掴み終了。外していたコライダー・配置判定・経路探索を戻す。
    /// </summary>
    /// <param name="refreshPathfinder">
    /// 呼び出し側が旧位置・新位置の局所更新を自前で行う場合は false。
    /// （<see cref="RefreshPathfinderObstaclesForMove"/> と二重に走らせないため）
    /// </param>
    public void EndGrabPlacedObject(string uniqueId, bool refreshPathfinder = true)
    {
        if (string.IsNullOrEmpty(uniqueId)) return;
        if (!_grabbedPlacedObjects.TryGetValue(uniqueId, out GrabbedPlacedObjectState state)) return;
        _grabbedPlacedObjects.Remove(uniqueId);

        GameObject obj = state.Target;
        if (obj == null)
        {
            // 掴んでいる間に他プレイヤーが回収・破壊した。旧位置のノードだけ戻しておく
            // （BeginGrab と同じ理由で分散版を使う。同期版は全ノード走査になる）
            if (refreshPathfinder)
            {
                Pathfinder?.RefreshObstaclesAreasDeferred(
                    state.ObstacleCenter, state.ObstacleRadius, state.ObstacleCenter, state.ObstacleRadius);
            }
            return;
        }

        RestoreCollidersAfterGrab(state.DisabledColliders);
        AddPlacementJudgeTarget(obj);
        Physics.SyncTransforms();

        if (!refreshPathfinder || Pathfinder == null) return;

        // 旧位置（掴む前）と新位置（確定後）の両方を局所更新する。
        // 新位置だけだと旧位置のノードが塞がれたまま取り残される。
        TryGetObstacleAreaForPathfinder(obj, out Vector3 newCenter, out float newRadius);
        Pathfinder.RefreshObstaclesAreasDeferred(
            state.ObstacleCenter, state.ObstacleRadius, newCenter, newRadius);
    }

    /// <summary>
    /// 全ての掴み状態を解除する。セッション終了時などに呼ぶ。
    /// ⚠️ 呼ばずに放置すると、コライダーを切ったままの建築物が残ってすり抜けられる。
    /// </summary>
    public void ClearAllGrabbedPlacedObjects()
    {
        if (_grabbedPlacedObjects.Count == 0) return;

        var uniqueIds = new List<string>(_grabbedPlacedObjects.Keys);
        for (int i = 0; i < uniqueIds.Count; i++)
            EndGrabPlacedObject(uniqueIds[i]);
    }

    /// <summary>掴み中に切るコライダーを集めて無効化し、切ったものだけを返す。</summary>
    private Collider[] DisableCollidersForGrab(GameObject obj)
    {
        _grabColliderBuffer.Clear();

        // 非アクティブな子も含めて集める（LODの下段など、後から有効になる物を取り残さない）
        Collider[] colliders = obj.GetComponentsInChildren<Collider>(true);
        for (int i = 0; i < colliders.Length; i++)
        {
            Collider collider = colliders[i];
            if (collider == null || !collider.enabled) continue;

            collider.enabled = false;
            _grabColliderBuffer.Add(collider);
        }

        Collider[] disabled = _grabColliderBuffer.ToArray();
        _grabColliderBuffer.Clear();
        return disabled;
    }

    /// <summary>掴み中に切ったコライダーだけを元へ戻す。</summary>
    private static void RestoreCollidersAfterGrab(Collider[] disabledColliders)
    {
        if (disabledColliders == null) return;

        for (int i = 0; i < disabledColliders.Length; i++)
        {
            if (disabledColliders[i] != null) disabledColliders[i].enabled = true;
        }
    }

    public void RefreshPathfinderObstacles()
    {
        Physics.SyncTransforms();
        Pathfinder?.RefreshObstacles();
    }

    private IEnumerator RefreshPathfinderObstaclesAfterFrame()
    {
        yield return null;
        RefreshPathfinderObstacles();
    }

    /// <summary>
    /// 建築物の移動確定時に、旧位置と新位置の周辺だけを局所更新する（複数フレームに分散）。
    /// ⚠️ 全ノード再評価（RefreshPathfinderObstacles）はノード2万個規模で約650msのヒッチになるため使わない。
    /// 呼ぶ時点で <paramref name="obj"/> は既に新位置へ動いていること。
    /// </summary>
    /// <param name="previousCenter">移動前に <see cref="TryGetPathfinderObstacleArea"/> で控えた影響範囲の中心</param>
    /// <param name="previousRadius">同じく控えた半径。0以下なら未取得として新位置の半径で代用する</param>
    public void RefreshPathfinderObstaclesForMove(GameObject obj, Vector3 previousCenter, float previousRadius)
    {
        if (obj == null) return;

        if (Pathfinder == null)
        {
            // 経路探索が無い惑星でも物理側の同期だけは合わせておく
            Physics.SyncTransforms();
            return;
        }

        // ⚠️ このプロジェクトは Auto Sync Transforms が OFF。ここで同期しないと
        //    Collider.bounds が旧位置を返し、新位置の局所更新が旧位置のやり直しになる。
        Physics.SyncTransforms();

        TryGetObstacleAreaForPathfinder(obj, out Vector3 newCenter, out float newRadius);
        if (previousRadius <= 0f) previousRadius = newRadius;

        Pathfinder.RefreshObstaclesAreasDeferred(previousCenter, previousRadius, newCenter, newRadius);
    }

    /// <summary>
    /// 建築物の経路探索用の影響範囲（外接球）を返す。
    /// 移動確定時には旧位置の範囲も要るが、動かしたあとでは取り直せないため、
    /// 掴んだ時点で控えておけるように公開している。
    /// </summary>
    public bool TryGetPathfinderObstacleArea(GameObject obj, out Vector3 center, out float radius)
    {
        return TryGetObstacleAreaForPathfinder(obj, out center, out radius);
    }

    private bool TryGetObstacleAreaForPathfinder(GameObject obj, out Vector3 center, out float radius)
    {
        if (TryGetObjectBounds(obj, out Bounds bounds))
        {
            center = bounds.center;
            radius = Mathf.Max(bounds.extents.x, bounds.extents.y, bounds.extents.z);
            return true;
        }

        center = obj != null ? obj.transform.position : Vector3.zero;
        radius = 1.5f;
        return false;
    }

    private bool IsPathfinderPassThrough(GameObject obj)
    {
        if (obj == null) return false;
        if (!obj.TryGetComponent<BuildObjectCtrl>(out var ctrl)) return false;
        return ctrl.AllowsNpcPassThrough || !ctrl.BlocksNpcNavigation;
    }

    private void NotifyPathfinderObstacleAdded(GameObject obj)
    {
        if (Pathfinder == null) return;

        // 建築物（すり抜け可・道コスト系を含む）は影響範囲のみ局所更新する。
        // 全ノード再評価（RefreshObstacles）はヒッチになるため使わない
        // （ホーム惑星のノード21,709個で実測606〜682ms。2026-08-07計測）
        if (obj != null && obj.TryGetComponent<BuildObjectCtrl>(out _))
        {
            TryGetObstacleAreaForPathfinder(obj, out Vector3 buildCenter, out float buildRadius);
            Pathfinder.RefreshObstaclesArea(buildCenter, buildRadius);
            return;
        }

        TryGetObstacleAreaForPathfinder(obj, out Vector3 center, out float radius);
        Pathfinder.MarkObstacleArea(center, radius);
    }

    private void NotifyPathfinderObstacleRemoved(GameObject obj)
    {
        if (Pathfinder == null) return;

        // 建築物は撤去コライダーの破棄が完了する翌フレームに影響範囲のみ局所更新する
        if (obj != null && obj.TryGetComponent<BuildObjectCtrl>(out _))
        {
            TryGetObstacleAreaForPathfinder(obj, out Vector3 buildCenter, out float buildRadius);
            StartCoroutine(RefreshPathfinderObstaclesAreaAfterFrame(buildCenter, buildRadius));
            return;
        }

        TryGetObstacleAreaForPathfinder(obj, out Vector3 center, out float radius);
        Pathfinder.ClearObstacleArea(center, radius);
    }

    private IEnumerator RefreshPathfinderObstaclesAreaAfterFrame(Vector3 center, float radius)
    {
        yield return null;
        Pathfinder?.RefreshObstaclesArea(center, radius);
    }

    private static bool TryGetObjectBounds(GameObject obj, out Bounds bounds)
    {
        bounds = default;
        if (obj == null) return false;

        Collider[] colliders = obj.GetComponentsInChildren<Collider>();
        bool hasBounds = false;

        foreach (Collider col in colliders)
        {
            if (col == null || !col.enabled) continue;

            if (!hasBounds)
            {
                bounds = col.bounds;
                hasBounds = true;
            }
            else
            {
                bounds.Encapsulate(col.bounds);
            }
        }

        return hasBounds;
    }

    private static bool TryGetObjectLocalBounds(GameObject obj, out Bounds localBounds)
    {
        localBounds = default;
        if (obj == null) return false;

        Transform root = obj.transform;
        bool hasBounds = false;

        Collider[] colliders = obj.GetComponentsInChildren<Collider>();
        foreach (Collider col in colliders)
        {
            if (col == null || !col.enabled) continue;
            EncapsulateColliderBoundsInLocal(root, col, ref localBounds, ref hasBounds);
        }

        Renderer[] renderers = obj.GetComponentsInChildren<Renderer>();
        foreach (Renderer renderer in renderers)
        {
            if (renderer == null || !renderer.enabled) continue;
            if (!(renderer is MeshRenderer) && !(renderer is SkinnedMeshRenderer)) continue;

            // ⚠️ 実行時に生成された、プレハブには存在しないレンダラーは数えない。
            //    Volumetric Light Beam のビーム実体（"Beam Geometry"）がこれで、
            //    弾かないと光の円錐がオブジェクトの一部として配置判定に入る。
            //    判定は BuildObjectCtrl と共有する（式を写すと片方だけ直して乖離する）。
            if (BuildObjectCtrl.IsRuntimeGeneratedRenderer(renderer)) continue;

            EncapsulateRendererBoundsInLocal(root, renderer, ref localBounds, ref hasBounds);
        }

        return hasBounds;
    }

    private static void EncapsulateColliderBoundsInLocal(Transform root, Collider col, ref Bounds localBounds, ref bool hasBounds)
    {
        if (col is BoxCollider boxCollider)
        {
            EncapsulateTransformLocalBounds(root, boxCollider.transform, boxCollider.center, boxCollider.size * 0.5f, ref localBounds, ref hasBounds);
            return;
        }

        if (col is SphereCollider sphereCollider)
        {
            Vector3 extents = Vector3.one * sphereCollider.radius;
            EncapsulateTransformLocalBounds(root, sphereCollider.transform, sphereCollider.center, extents, ref localBounds, ref hasBounds);
            return;
        }

        if (col is CapsuleCollider capsuleCollider)
        {
            Vector3 extents = Vector3.one * capsuleCollider.radius;
            float halfHeight = Mathf.Max(capsuleCollider.radius, capsuleCollider.height * 0.5f);
            if (capsuleCollider.direction == 0)
                extents.x = halfHeight;
            else if (capsuleCollider.direction == 1)
                extents.y = halfHeight;
            else
                extents.z = halfHeight;

            EncapsulateTransformLocalBounds(root, capsuleCollider.transform, capsuleCollider.center, extents, ref localBounds, ref hasBounds);
            return;
        }

        if (col is MeshCollider meshCollider && meshCollider.sharedMesh != null)
        {
            Bounds meshBounds = meshCollider.sharedMesh.bounds;
            EncapsulateTransformLocalBounds(root, meshCollider.transform, meshBounds.center, meshBounds.extents, ref localBounds, ref hasBounds);
            return;
        }

        EncapsulateWorldBoundsInLocal(root, col.bounds, ref localBounds, ref hasBounds);
    }

    private static void EncapsulateRendererBoundsInLocal(Transform root, Renderer renderer, ref Bounds localBounds, ref bool hasBounds)
    {
        if (renderer is SkinnedMeshRenderer skinnedMeshRenderer)
        {
            // ⚠️ SkinnedMeshRenderer.localBounds は「ルートボーン空間」なので、ここで掛けている
            //    renderer 自身の transform とは別空間である。両者の向きが違うモデルでは箱がそのぶん回る
            //    （実測: ミシンは高さ 1.436 が Z 軸に入り、判定が横倒しかつ半分地面に埋まった）。
            //    メッシュ空間の sharedMesh.bounds なら下の MeshFilter 側と同じ扱いになる。
            //    BuildObjectCtrl.ComputeFullLocalBounds / TryGetRendererLocalBounds も同じ理由で直してある。
            //    メッシュが無いときは、この関数の末尾にある既存のフォールバック(ワールド AABB)へ落ちる。
            if (skinnedMeshRenderer.sharedMesh != null)
            {
                Bounds skinnedBounds = skinnedMeshRenderer.sharedMesh.bounds;
                EncapsulateTransformLocalBounds(root, skinnedMeshRenderer.transform, skinnedBounds.center, skinnedBounds.extents, ref localBounds, ref hasBounds);
                return;
            }
        }

        MeshFilter meshFilter = renderer.GetComponent<MeshFilter>();
        if (meshFilter != null && meshFilter.sharedMesh != null)
        {
            Bounds meshBounds = meshFilter.sharedMesh.bounds;
            EncapsulateTransformLocalBounds(root, renderer.transform, meshBounds.center, meshBounds.extents, ref localBounds, ref hasBounds);
            return;
        }

        EncapsulateWorldBoundsInLocal(root, renderer.bounds, ref localBounds, ref hasBounds);
    }

    private static void EncapsulateTransformLocalBounds(Transform root, Transform sourceTransform, Vector3 localCenter, Vector3 localExtents, ref Bounds localBounds, ref bool hasBounds)
    {
        Vector3 min = localCenter - localExtents;
        Vector3 max = localCenter + localExtents;

        EncapsulateSourceLocalPoint(root, sourceTransform, new Vector3(min.x, min.y, min.z), ref localBounds, ref hasBounds);
        EncapsulateSourceLocalPoint(root, sourceTransform, new Vector3(min.x, min.y, max.z), ref localBounds, ref hasBounds);
        EncapsulateSourceLocalPoint(root, sourceTransform, new Vector3(min.x, max.y, min.z), ref localBounds, ref hasBounds);
        EncapsulateSourceLocalPoint(root, sourceTransform, new Vector3(min.x, max.y, max.z), ref localBounds, ref hasBounds);
        EncapsulateSourceLocalPoint(root, sourceTransform, new Vector3(max.x, min.y, min.z), ref localBounds, ref hasBounds);
        EncapsulateSourceLocalPoint(root, sourceTransform, new Vector3(max.x, min.y, max.z), ref localBounds, ref hasBounds);
        EncapsulateSourceLocalPoint(root, sourceTransform, new Vector3(max.x, max.y, min.z), ref localBounds, ref hasBounds);
        EncapsulateSourceLocalPoint(root, sourceTransform, new Vector3(max.x, max.y, max.z), ref localBounds, ref hasBounds);
    }

    private static void EncapsulateWorldBoundsInLocal(Transform root, Bounds worldBounds, ref Bounds localBounds, ref bool hasBounds)
    {
        Vector3 min = worldBounds.min;
        Vector3 max = worldBounds.max;

        EncapsulateWorldPointInLocal(root, new Vector3(min.x, min.y, min.z), ref localBounds, ref hasBounds);
        EncapsulateWorldPointInLocal(root, new Vector3(min.x, min.y, max.z), ref localBounds, ref hasBounds);
        EncapsulateWorldPointInLocal(root, new Vector3(min.x, max.y, min.z), ref localBounds, ref hasBounds);
        EncapsulateWorldPointInLocal(root, new Vector3(min.x, max.y, max.z), ref localBounds, ref hasBounds);
        EncapsulateWorldPointInLocal(root, new Vector3(max.x, min.y, min.z), ref localBounds, ref hasBounds);
        EncapsulateWorldPointInLocal(root, new Vector3(max.x, min.y, max.z), ref localBounds, ref hasBounds);
        EncapsulateWorldPointInLocal(root, new Vector3(max.x, max.y, min.z), ref localBounds, ref hasBounds);
        EncapsulateWorldPointInLocal(root, new Vector3(max.x, max.y, max.z), ref localBounds, ref hasBounds);
    }

    private static void EncapsulateSourceLocalPoint(Transform root, Transform sourceTransform, Vector3 sourceLocalPoint, ref Bounds localBounds, ref bool hasBounds)
    {
        Vector3 worldPoint = sourceTransform.TransformPoint(sourceLocalPoint);
        Vector3 rootLocalPoint = root.InverseTransformPoint(worldPoint);
        EncapsulateLocalPoint(rootLocalPoint, ref localBounds, ref hasBounds);
    }

    private static void EncapsulateWorldPointInLocal(Transform root, Vector3 worldPoint, ref Bounds localBounds, ref bool hasBounds)
    {
        Vector3 localPoint = root.InverseTransformPoint(worldPoint);
        EncapsulateLocalPoint(localPoint, ref localBounds, ref hasBounds);
    }

    private static void EncapsulateLocalPoint(Vector3 localPoint, ref Bounds localBounds, ref bool hasBounds)
    {
        if (!hasBounds)
        {
            localBounds = new Bounds(localPoint, Vector3.zero);
            hasBounds = true;
            return;
        }

        localBounds.Encapsulate(localPoint);
    }

#if UNITY_EDITOR
    private void OnDrawGizmosSelected()
    {
        // 惑星Gizmo一括表示がOFFのときは、個別トグルに関わらず全て描画しない（マスターANDゲート）
        if (!PlanetGizmoVisibility.Enabled)
            return;

        if (!_showBuildPlacementObjectValidationGizmos)
            return;

        PlacedObjectMarker[] markers = GetComponentsInChildren<PlacedObjectMarker>(true);
        if (markers == null || markers.Length == 0)
            return;

        float padding = Mathf.Max(0f, _buildPlacementObjectPadding);

        foreach (PlacedObjectMarker marker in markers)
        {
            if (marker == null)
                continue;

            // 各建築物の配置判定ボックス（複数可）をすべて描画する
            CollectPlacementJudgeBoxes(marker.gameObject, 0f, _candidatePlacementBoxes);

            foreach (PlacementJudgeWorldBox box in _candidatePlacementBoxes)
            {
                Matrix4x4 previousMatrix = Gizmos.matrix;
                Gizmos.matrix = Matrix4x4.TRS(box.Center, box.Rotation, Vector3.one);

                if (_showBuildPlacementBaseRadiusGizmos)
                {
                    Gizmos.color = _buildPlacementObjectBaseRadiusGizmoColor;
                    Gizmos.DrawWireCube(Vector3.zero, box.HalfExtents * 2f);
                }

                Gizmos.color = _buildPlacementObjectRadiusGizmoColor;
                Vector3 paddedHalfExtents = box.HalfExtents + new Vector3(padding, 0f, padding);
                Gizmos.DrawWireCube(Vector3.zero, paddedHalfExtents * 2f);
                Gizmos.matrix = previousMatrix;
            }
        }
    }
#endif

    // ---------------------------------------------------------------
    // マルチプレイ同期用（SpaceCasino.Network.PlanetNetworkSync から利用される）
    // ---------------------------------------------------------------

    /// <summary>配置物の設置がRegisterPlacedObjectで確定したときに発火する（ホスト側で購読）</summary>
    public event Action<PlacedObjectMarker> OnPlacedObjectAdded;

    /// <summary>配置物の撤去がUnregisterPlacedObjectで確定したときに発火する（引数はUniqueId）</summary>
    public event Action<string> OnPlacedObjectRemoved;

    /// <summary>既存配置物の移動が確定したときに発火する</summary>
    public event Action<PlacedObjectMarker> OnPlacedObjectMoved;

    /// <summary>ローカル・受信済み配置の見た目が変わった通知。ネットワーク送信には使わない。</summary>
    public event Action OnPlacementVisualChanged;

    /// <summary>既存配置オブジェクトの移動確定をネットワーク層へ通知する（BuildModeの移動確定から呼ぶ）</summary>
    public void NotifyPlacedObjectMoved(GameObject obj)
    {
        if (obj == null) return;
        if (!obj.TryGetComponent<PlacedObjectMarker>(out var marker)) return;
        OnPlacedObjectMoved?.Invoke(marker);
        OnPlacementVisualChanged?.Invoke();
    }

    /// <summary>リモート（ホスト）の設置をゲスト側で再現する。イベントは発火しない。</summary>
    public void ApplyRemotePlacedObject(string uniqueId, int dataIndex, Vector3 localPosition, Quaternion localRotation)
    {
        if (_placedObjects.ContainsKey(uniqueId)) return;

        BuildObjectData buildData = SaveManager.Instance != null
            ? SaveManager.Instance.GetBuildDataByDataIndex(dataIndex)
            : null;
        if (buildData == null || buildData.BuildObjPrefab == null) return;

        GameObject instance = Instantiate(buildData.BuildObjPrefab, transform);
        instance.transform.localPosition = localPosition;
        instance.transform.localRotation = localRotation;

        if (!instance.TryGetComponent<PlacedObjectMarker>(out var marker))
        {
            marker = instance.AddComponent<PlacedObjectMarker>();
        }
        marker.UniqueId = uniqueId;
        marker.DataIndex = dataIndex;

        // ゲストはホストから届いた姿勢をそのまま使い、地形同期中の位置差を増やさない。
        _placedObjects.Add(uniqueId, instance);
        AttachToBrg(instance, dataIndex);
        AddPlacementJudgeTarget(instance);
        OnPlacementVisualChanged?.Invoke();
    }

    /// <summary>リモート（ホスト）の撤去をゲスト側で再現する。</summary>
    public void RemoveRemotePlacedObject(string uniqueId)
    {
        if (!_placedObjects.TryGetValue(uniqueId, out GameObject obj)) return;
        _placedObjects.Remove(uniqueId);
        DetachFromBrg(obj);
        RemovePlacementJudgeTarget(obj);
        if (obj != null) Destroy(obj);
        OnPlacementVisualChanged?.Invoke();
    }

    /// <summary>
    /// 他プレイヤーが動かした配置物をこちら側で再現する。
    /// ゲストが Rpc で受け取る経路と、ホストがゲストの移動要求を適用する経路の両方が使う。
    /// Transform の書き込み・物理同期・BRG 行列の焼き直し・経路探索の局所更新までを行う。
    /// </summary>
    public void MoveRemotePlacedObject(string uniqueId, Vector3 localPosition, Quaternion localRotation)
    {
        if (string.IsNullOrEmpty(uniqueId)) return;

        if (!_placedObjects.TryGetValue(uniqueId, out GameObject obj) || obj == null)
        {
            // ⚠️ 黙って捨てない。ここを通ると「この画面だけ配置物が旧位置のまま」になり、
            //    以後どの通知でも直らないのに、ログが無いと原因を追う手がかりが残らない。
            //    実体を作り直す手もあるが、直後に届くスナップショットが全消し・再生成するため
            //    移動前の位置で作り直されるだけで、症状は変わらない（お絵描きの絵も失われる）。
            Debug.LogWarning(
                $"[PlanetCtrl] 移動通知を受けた配置物がこちらに存在しません（UniqueId={uniqueId}）。" +
                "この配置物はこの画面だけ旧位置のまま残ります。");
            return;
        }

        // ⚠️ 移動前の位置を先に控えること。経路探索の局所更新は旧位置にも要る
        //    （新位置だけ更新すると、旧位置のノードが塞がれたまま残る）。
        TryGetObstacleAreaForPathfinder(obj, out Vector3 oldCenter, out float oldRadius);

        obj.transform.localPosition = localPosition;
        obj.transform.localRotation = localRotation;
        if (!SpaceCasino.Network.MultiplayerSession.IsGuest &&
            obj.TryGetComponent<PlacedObjectMarker>(out var movedMarker))
            TryGroundGrassBuildObject(obj, movedMarker.DataIndex);

        // ⚠️ このプロジェクトは Auto Sync Transforms が OFF。ここで同期しないと
        //    Collider.bounds が旧位置を返し、下の「新位置」の局所更新が旧位置の
        //    やり直しになって、新位置のノードが通行可のまま残る。
        Physics.SyncTransforms();

        // ⚠️ BRG の行列は登録した瞬間のスナップショットで Transform の移動を追わない。
        //    焼き直さないと、他プレイヤーが動かした物がこの画面では古い位置に描かれ続ける
        //    （3人が3箇所に見ている、という状態になる）。
        BrgRenderer?.RefreshTransform(obj);

        // 経路探索の障害物は旧位置と新位置の局所更新で済ませる。
        // ⚠️ 全ノード再評価（RefreshObstacles）はヒッチになるため使わない（実測606〜682ms）。
        //    NotifyPathfinderObstacleAdded / NotifyPathfinderObstacleRemoved と同じ方針。
        // 2範囲を1回でまとめて渡すと、全ノード走査になる後段を2回払わずに済み、
        // さらにフレーム分散されるのでソロの移動確定と同じ挙動になる。
        if (Pathfinder != null)
        {
            TryGetObstacleAreaForPathfinder(obj, out Vector3 newCenter, out float newRadius);
            Pathfinder.RefreshObstaclesAreasDeferred(oldCenter, oldRadius, newCenter, newRadius);
        }
        OnPlacementVisualChanged?.Invoke();
    }

    /// <summary>UniqueId から設置済みGameObjectを取得する（見つからなければ null）。</summary>
    public GameObject FindPlacedObject(string uniqueId)
    {
        return _placedObjects.TryGetValue(uniqueId, out var obj) ? obj : null;
    }

    public List<PlacedObjectSaveData> GetPlacedObjectsData()
    {
        List<PlacedObjectSaveData> dataList = new List<PlacedObjectSaveData>();

        foreach (var kvp in _placedObjects)
        {
            if (kvp.Value == null) continue;

            if (!kvp.Value.TryGetComponent<PlacedObjectMarker>(out var marker))
                continue;

            Transform objTransform = kvp.Value.transform;
            Vector3 localPosition = objTransform.localPosition;
            Quaternion localRotation = objTransform.localRotation;

            // ⚠️ 掴んで移動中の物は、実体ではなく「掴む直前の姿勢」を書き出すこと。
            //    実体はカーソルに追従して空中を漂っているため、そのまま保存すると
            //    次回起動で宙に浮き、途中参加のゲストにも空中の座標が配られる。
            if (_grabbedPlacedObjects.TryGetValue(marker.UniqueId, out GrabbedPlacedObjectState grabbed))
            {
                localPosition = grabbed.LocalPosition;
                localRotation = grabbed.LocalRotation;
            }

            PlacedObjectSaveData data = new PlacedObjectSaveData(
                marker.UniqueId,
                marker.DataIndex,
                localPosition,
                localRotation
            );

            // お絵描きキャンバスなら描画内容をPNGとして保存する
            if (kvp.Value.TryGetComponent<PaintableCanvas>(out var paintCanvas))
                data.PaintPng = paintCanvas.ExportPngBytes();

            dataList.Add(data);
        }

        return dataList;
    }

    public void RestorePlacedObjects(List<PlacedObjectSaveData> dataList, BuildObjectInventory inventory)
    {
        foreach (Transform child in transform)
        {
            if (child.TryGetComponent<PlacedObjectMarker>(out _))
            {
                Destroy(child.gameObject);
            }
        }
        _placedObjects.Clear();
        BrgRenderer?.Clear();
        _placementJudgeTargets.Clear();

        // 実体を全て作り直したので、掴み中の退避情報（コライダー参照・旧姿勢）は全て無効になる。
        // ⚠️ EndGrabPlacedObject は呼ばない。破棄済みの実体を触るうえ、
        //    存在しない位置の経路探索を更新してしまう。呼び出し側（PlanetNetworkSync）が
        //    作り直しの後に掴み状態を貼り直す。
        _grabbedPlacedObjects.Clear();

        if (dataList == null)
        {
            IsReady = true;
            StartCoroutine(RefreshPathfinderObstaclesAfterFrame());
            return;
        }

        foreach (PlacedObjectSaveData data in dataList)
        {
            // 設置済みオブジェクトはインベントリから消えているため、マスターDBから検索する
            BuildObjectData buildData = SaveManager.Instance != null
                ? SaveManager.Instance.GetBuildDataByDataIndex(data.DataIndex)
                : inventory?.BuildObjList.FirstOrDefault(b => b != null && b.DataIndex == data.DataIndex);
            if (buildData == null || buildData.BuildObjPrefab == null) continue;

            GameObject instance = Instantiate(buildData.BuildObjPrefab, transform);
            instance.transform.localPosition = data.GetPosition();
            instance.transform.localRotation = data.GetRotation();

            if (!instance.TryGetComponent<PlacedObjectMarker>(out var marker))
            {
                marker = instance.AddComponent<PlacedObjectMarker>();
            }

            marker.UniqueId = data.UniqueId;
            marker.DataIndex = data.DataIndex;
            // ゲストのスナップショットにはホスト確定済みの姿勢が入る。
            if (!SpaceCasino.Network.MultiplayerSession.IsGuest)
                TryGroundGrassBuildObject(instance, data.DataIndex);

            // お絵描きキャンバスなら保存済みPNGを描画面へ復元する
            if (data.PaintPng != null && data.PaintPng.Length > 0
                && instance.TryGetComponent<PaintableCanvas>(out var paintCanvas))
            {
                paintCanvas.ImportPngBytes(data.PaintPng);
            }

            _placedObjects.Add(marker.UniqueId, instance);
            AttachToBrg(instance, data.DataIndex);
            AddPlacementJudgeTarget(instance);
        }

        IsReady = true;
        StartCoroutine(RefreshPathfinderObstaclesAfterFrame());
        OnPlacementVisualChanged?.Invoke();
    }

    /// <summary>
    /// ローカルの配置物を全て破棄して登録を空にする（ホスト権威のマルチプレイ参加時に使用）。
    /// RestorePlacedObjects の破棄部分と同等だが、再生成・IsReady 変更は行わない。
    /// </summary>
    public void ClearLocalPlacedObjects()
    {
        SaveManager.Instance?.CaptureLocalPlacedObjectsForVisit(this);
        foreach (Transform child in transform)
        {
            if (child.TryGetComponent<PlacedObjectMarker>(out _))
            {
                Destroy(child.gameObject);
            }
        }
        _placedObjects.Clear();
        BrgRenderer?.Clear();
        _placementJudgeTargets.Clear();

        // 実体を全て破棄したので掴み中の退避情報も無効。RestorePlacedObjects と同じ理由で
        // EndGrabPlacedObject は呼ばず捨てる（破棄済みの実体を触らないため）
        _grabbedPlacedObjects.Clear();

        RefreshPathfinderObstacles();
        OnPlacementVisualChanged?.Invoke();
    }

    // ---------------------------------------------------------------
    // NPC AI 用ヘルパー
    // ---------------------------------------------------------------

    /// <summary>
    /// ワールド座標 <paramref name="worldPos"/> から惑星中心へ向かう重力方向を返す（正規化済み）。
    /// </summary>
    public Vector3 GetGravityDirection(Vector3 worldPos)
    {
        return (transform.position - worldPos).normalized;
    }

    /// <summary>
    /// ワールド座標 <paramref name="worldPos"/> における惑星表面法線を返す（惑星中心からの外向き、正規化済み）。
    /// </summary>
    public Vector3 GetSurfaceNormal(Vector3 worldPos)
    {
        return (worldPos - transform.position).normalized;
    }
}

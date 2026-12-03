using UnityEngine;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using SpaceCasino.NPC.Navigation;
using SpaceCasino.PlanetEnvironment.HomePlanet;

/// <summary>
/// 球面上のノードグラフを管理し、A*経路探索を提供するクラス
/// </summary>
public class SphericalPathfinder : MonoBehaviour
{
    public bool IsTerrainRefreshing { get; private set; }
    int _activeTerrainPathSearches;
    readonly HashSet<ulong> _terrainBlockedEdges = new HashSet<ulong>();

    /// <summary>既存ノードの識別子を保って地表へ投影し、影響範囲だけ再評価する。</summary>
    public async UniTask RefreshTerrainAreaAsync(HomePlanetTerrainApplier applier, Vector3 localCenter, float radius, CancellationToken ct)
    {
        if (!_graphInitialized || applier == null || applier.TerrainDeformation == null) return;
        await UniTask.WaitUntil(() => !_deferredAreaRunning && !IsTerrainRefreshing, cancellationToken: ct);
        IsTerrainRefreshing = true;
        var affected = new List<PathNode>();
        var edges = new List<int>();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var terrain = applier.TerrainDeformation;
        try
        {
            // ワーカースレッドのA*が共有ノードを読み終わってから位置を書き換える。
            await UniTask.WaitUntil(() => _activeTerrainPathSearches == 0, cancellationToken: ct);
            Physics.SyncTransforms();
            ProceduralDirtDecalRegistry.ApplyNow();
            RebuildPlacementJudgeEntries();
            foreach (PathNode node in _nodes)
            {
                Vector3 local = applier.transform.InverseTransformPoint(node.Position);
                Vector3 direction = local.normalized;
                float distance = Mathf.Atan2(Vector3.Cross(direction, localCenter).magnitude, Vector3.Dot(direction, localCenter)) * terrain.BaseRadius;
                if (radius > 0f && distance > radius + _pathCostSearchRadius + _edgeClearanceRadius + 5f) continue;
                node.Position = applier.transform.TransformPoint(direction * terrain.SampleRadius(direction));
                node.Submerged = applier.IsWorldDirectionSubmergedAtMaxWaterLevel(node.Position - applier.transform.position);
                node.OffTerrain = false;
                RefreshNodeObstacleState(node);
                affected.Add(node);
                if (watch.Elapsed.TotalMilliseconds > DeferredAreaFrameBudgetMs)
                { await UniTask.Yield(PlayerLoopTiming.Update, ct); watch.Restart(); }
            }
            CollectIncidentEdges(affected, edges);
            foreach (int index in edges)
            {
                GraphEdge edge = _graphEdges[index];
                Vector3 a = _nodes[edge.A].Position - applier.transform.position;
                Vector3 b = _nodes[edge.B].Position - applier.transform.position;
                float run = Vector3.Angle(a, b) * Mathf.Deg2Rad * terrain.BaseRadius;
                ulong key = GetGraphEdgeKey(edge.A, edge.B);
                _blockedEdgeKeys.Remove(key);
                if (_maxEdgeSlopeDeg > 0f && _maxEdgeSlopeDeg < 90f &&
                    Mathf.Atan2(Mathf.Abs(a.magnitude - b.magnitude), Mathf.Max(0.001f, run)) * Mathf.Rad2Deg > _maxEdgeSlopeDeg)
                    _terrainBlockedEdges.Add(key);
                else _terrainBlockedEdges.Remove(key);
                RefreshConnectionForEdge(index);
                if (watch.Elapsed.TotalMilliseconds > DeferredAreaFrameBudgetMs)
                { await UniTask.Yield(PlayerLoopTiming.Update, ct); watch.Restart(); }
            }
            BuildNodeSpatialGrid();
            BuildConnectedComponents(out _);
            RebuildRoadComponents();
        }
        finally { _graphVersion++; IsTerrainRefreshing = false; }
    }
    [Header("惑星参照")]
    [SerializeField] private PlanetCtrl _planet;

    [Header("ノードグラフ設定")]
    [SerializeField] private bool _usePlanetMeshGrid = true;
    [SerializeField] private int _nodeCount = 500;
    [SerializeField] private float _nodeConnectionRadius = 15f;
    [Tooltip("エッジの通過判定に使うNPCクリアランス半径")]
    [SerializeField] private float _edgeClearanceRadius = 1.0f;

    [Header("地形投影（段差のある惑星でのみ有効化する）")]
    [Tooltip("ノードを惑星中心方向へレイキャストして実際の歩行面へスナップする。" +
             "false のとき従来どおり理想球面上に固定される（本星はこちら）")]
    [SerializeField] private bool _projectNodesToTerrain = false;

    [Tooltip("投影レイが当たる地形のレイヤー。Nothing のときは惑星オブジェクトと同じレイヤーを使う")]
    [SerializeField] private LayerMask _terrainProjectionLayers = 0;

    [Tooltip("投影レイの開始位置（PlanetRadius から外向きのオフセット）")]
    [SerializeField, Min(0f)] private float _projectionRayStartHeight = 10f;

    [Tooltip("投影レイの長さ")]
    [SerializeField, Min(0.01f)] private float _projectionRayLength = 30f;

    [Tooltip("投影後のエッジ傾斜の上限（度）。これを超えるエッジは壁とみなして接続しない。" +
             "0 で無効。地形投影が有効なときだけ働く")]
    [SerializeField, Range(0f, 90f)] private float _maxEdgeSlopeDeg = 50f;

    [Tooltip("エッジに沿って進むとき、乗り越えられる段差の上限（m・ワールド実寸）。" +
             "これを超える垂直な段差があるエッジは接続しない。" +
             "⚠️ 傾斜角だけで判定すると、ノード間隔が短いとき垂直な壁を坂と誤認する")]
    [SerializeField, Min(0f)] private float _maxEdgeStepHeight = 0.25f;

    [Tooltip("エッジ沿いに地形をサンプリングする間隔（m）")]
    [SerializeField, Min(0.05f)] private float _edgeStepSampleInterval = 0.25f;

    [Header("床面の追加ウェイポイント")]
    [Tooltip("この名前の地形メッシュの上には、細かい間隔でノードを追加生成する。" +
             "嵩上げ床は装飾で分断されやすく、既定のノード間隔(約3.7m)では通り抜けられないため")]
    [SerializeField] private string[] _denseNodeSurfaceNames = new string[0];

    [Tooltip("追加ノードの間隔（m）")]
    [SerializeField, Min(0.5f)] private float _denseNodeSpacing = 1.5f;

    [Tooltip("NPC をスポーンさせてよい地形メッシュ名。空なら制限しない")]
    [SerializeField] private string[] _spawnSurfaceNames = new string[0];

    [Header("障害物検出")]
    [SerializeField] private LayerMask _obstacleLayers;
    [SerializeField] private float _obstacleCheckRadius = 2f;
    [SerializeField, Tooltip("true にすると、惑星の準備完了だけではノードグラフを作らず、RequestGraphBuild() が呼ばれるまで待つ。" +
        "起動時に滞在しない惑星（カジノ惑星）用。グラフ構築は数秒級の同期処理なので、画面が覆われている間に呼ぶこと")]
    private bool _buildGraphOnDemand = false;

    [Header("NPC Path Cost")]
    [SerializeField, Min(0f)] private float _pathCostSearchRadius = 12f;

    [Header("Visualization")]
    [SerializeField] private bool _drawEditorPreview = true;
    [SerializeField] private bool _drawPreviewNodes = true;
    [SerializeField] private bool _drawPreviewEdges = true;
    [Tooltip("建築物の配置判定ボックス（四角形）をGizmosで描画する")]
    [SerializeField] private bool _drawPlacementJudgeBoxes = true;

    private List<PathNode> _nodes = new List<PathNode>();
    private readonly List<List<PathNode>> _connectedComponents = new List<List<PathNode>>();
    private readonly List<GraphEdge> _graphEdges = new List<GraphEdge>();
    private readonly HashSet<ulong> _graphEdgeKeys = new HashSet<ulong>();

    // 実行中に「NPCが登れなかった」と判明して通行不可にしたエッジのキー。
    // ⚠️ _graphEdges から削除してはいけない。_nodeIncidentEdges が添字を保持しているため、
    // 1本消すと以降の局所更新が別のエッジを見るようになる。除外リストで無効化する。
    private readonly HashSet<ulong> _blockedEdgeKeys = new HashSet<ulong>();
    private readonly List<RoadComponent> _roadComponents = new List<RoadComponent>();
    private readonly HashSet<PathNode> _roadComponentVisited = new HashSet<PathNode>();
    private readonly Queue<PathNode> _roadComponentQueue = new Queue<PathNode>();
    private bool _graphInitialized = false;
    // _buildGraphOnDemand のとき、RequestGraphBuild() が呼ばれたか。惑星の準備より先に呼ばれても取りこぼさないよう保持する
    private bool _graphBuildRequested = false;
    private int _largestComponentId = -1;

    // グラフ変更検知用バージョン。Walkable／接続が再計算されるたびにインクリメントされる
    private int _graphVersion;
    // FindPathAsync 用の隣接スナップショットキャッシュ（グラフ変更時のみ再構築し、全NPCで共有する）
    private Dictionary<PathNode, PathNode[]> _cachedNeighborSnapshot;
    private int _cachedNeighborSnapshotVersion = -1;

    // 局所更新用: ノードIndex→そのノードに接するエッジ（_graphEdges の添字）の索引。
    // エッジはグラフ初期化時にのみ追加されるため、初期化後は不変
    private readonly List<List<int>> _nodeIncidentEdges = new List<List<int>>();
    // 局所更新の作業バッファ（毎回の確保を避ける）
    private readonly List<PathNode> _areaNodeBuffer = new List<PathNode>();
    private readonly HashSet<int> _areaEdgeIndexBuffer = new HashSet<int>();
    // CollectIncidentEdges の結果を受ける同期版の作業リスト（フレーム分散版とは別実体にすること）
    private readonly List<int> _areaEdgeIndexList = new List<int>();

    // フレーム分散版の局所更新の待ち行列（RefreshObstaclesAreasDeferred 用）
    private readonly List<PathNode> _deferredAreaNodes = new List<PathNode>();
    // 「積んだが未処理」のノード集合。処理済みは外すので、再度積まれれば最新の判定でやり直される
    private readonly HashSet<PathNode> _deferredAreaNodeSet = new HashSet<PathNode>();
    // 1周ぶんの処理対象。周の開始時に待ち行列から移し替える（周の途中で伸びないようにするため）
    private readonly List<PathNode> _deferredAreaWorkingNodes = new List<PathNode>();
    // 1周ぶんの接続再評価対象。await を跨いで保持するので同期版とは別実体にする
    private readonly List<int> _deferredAreaWorkingEdges = new List<int>();
    private bool _deferredAreaRunning;
    // グラフ作り直しの世代。分散中に InitializeGraph が走ったら打ち切るために使う
    private int _deferredAreaGeneration;
    // 1フレームあたりノード再評価に使ってよい時間。前後の処理と合わせて1フレーム予算(16ms)に収める値
    private const double DeferredAreaFrameBudgetMs = 6.0;
    // 局所更新として受け付ける外接半径の上限（m）。惑星の直径より十分大きく、
    // かつセル走査が破綻しない値。これを超える範囲は不正な入力として捨てる
    private const float MaxLocalUpdateRadius = 200f;

    /// <summary>グラフの現在バージョン。SphericalMovement 側のキャッシュ無効化判定に使う</summary>
    public int GraphVersion => _graphVersion;

    /// <summary>
    /// ノードグラフが構築済みか。_buildGraphOnDemand の惑星では RequestGraphBuild() まで false のままなので、
    /// スポーンや経路探索を始める側はこれを待つこと（未構築のまま探索すると NotFound が返り続ける）。
    /// </summary>
    public bool IsGraphInitialized => _graphInitialized;

    /// <summary>この経路探索が対象とする惑星。複数惑星シーンで PlanetCtrl 側が自分用の Pathfinder を特定するために使う</summary>
    public PlanetCtrl Planet => _planet;

    // GetNearestNode の全ノード線形探索を避けるための空間分割グリッド（ノード数が多い場合の負荷対策）
    private Dictionary<Vector3Int, List<PathNode>> _nodeSpatialGrid;
    private float _nodeGridCellSize = 1f;
    private const int MaxNodeGridSearchRadius = 8;

    private readonly Collider[] _obstacleHitsBuffer = new Collider[16];
    private readonly RaycastHit[] _obstacleCastHitsBuffer = new RaycastHit[16];
    private readonly Collider[] _pathCostHitsBuffer = new Collider[32];
    private const QueryTriggerInteraction ObstacleQuery = QueryTriggerInteraction.Collide;
    private const float MinimumPathCostMultiplier = 0.05f;
    private const float RoadCostThreshold = 0.999f;
    private const int MaxEdgeStepSampleCount = 16;

    /// <summary>
    /// 建築物の配置判定ボックス（四角形）のキャッシュエントリ
    /// </summary>
    private struct PlacementJudgeEntry
    {
        public Vector3 Center;
        public Vector3 HalfExtents;
        public Quaternion Rotation;
        public Quaternion InverseRotation;
        public float BoundingRadius;
        public bool Blocks;
    }

    private readonly List<PlacementJudgeEntry> _placementJudgeEntries = new List<PlacementJudgeEntry>();
    private readonly List<BuildObjectCtrl> _judgeCtrlBuffer = new List<BuildObjectCtrl>();
    private readonly List<PlacementJudgeWorldBox> _judgeBoxBuffer = new List<PlacementJudgeWorldBox>();

    // 配置判定ボックスの空間分割グリッド（セル → _placementJudgeEntries の添字）。
    // ノード 2 万個 × ボックス数千個の総当たりを避けるため、各ボックスを外接球の AABB が掛かる全セルに登録し、
    // 問い合わせは点／線分の AABB を膨らませた範囲のセルだけ走査する。外接球どうしが交わるなら必ず同じセルを共有する
    // ので、結果は総当たりと一致する。_placementJudgeEntries を作り直す RebuildPlacementJudgeEntries で必ず作り直すこと。
    private readonly Dictionary<Vector3Int, List<int>> _judgeEntryGrid = new Dictionary<Vector3Int, List<int>>();
    private const float JudgeGridCellSize = 4f;
    // 同じボックスが複数セルから重複して出てくるのを弾くための訪問印（添字ごとの最終走査番号）
    private int[] _judgeEntryVisitStamp = new int[0];
    private int _judgeQueryStamp;
    private readonly List<int> _judgeQueryBuffer = new List<int>();

    // 配置判定に関わるウェイポイント・ボックスのGizmos表示色（黄色）
    private static readonly Color PlacementJudgeNodeColor = new Color(1f, 0.9f, 0.1f, 0.9f);
    private static readonly Color PlacementJudgeBoxGizmoColor = new Color(1f, 0.9f, 0.1f, 0.6f);

    /// <summary>
    /// 経路探索用ノード
    /// </summary>
    public class PathNode
    {
        public int Index;
        public Vector3 Position;
        public List<PathNode> Neighbors = new List<PathNode>();
        public bool Walkable = true;
        /// <summary>湖が最大まで育った状態で水没する位置か。グラフ構築時に一度だけ判定する。</summary>
        public bool Submerged;
        public int ComponentId = -1;
        public string SurfaceName;
        public float CostMultiplier = 1f;
        public float PathCostRadius = 0f;

        // 地形投影のレイが地形に当たらなかったノード（崖の外・海の上など）。
        // Walkable は障害物チェックのたびに上書きされるため、恒久的な状態は別に保持する
        public bool OffTerrain;

        // 建築物の配置判定ボックスに覆われているか（Gizmosの黄色表示用）
        public bool InPlacementJudge;
        // 配置判定ボックスによって通行不可になっているか
        public bool BlockedByPlacementJudge;
        // 障害物レイヤーのコライダーが _obstacleCheckRadius 以内に 1 つでもあるか（遮断しないものも含む）。
        // 両端がともに false のエッジは、区間の物理クエリを省いても結果が変わらない（IsEdgeSegmentBlocked 参照）。
        // 未評価（OffTerrain 等で物理判定まで到達しなかった）は「ある」扱いにして省略させない。
        public bool HasNearbyObstacleCollider = true;

        // A*アルゴリズム用
        public float GCost;
        public float HCost;
        public float FCost => GCost + HCost;
        public PathNode Parent;

        public void ResetPathfindingData()
        {
            GCost = float.MaxValue;
            HCost = 0;
            Parent = null;
        }
    }

    public enum PathSearchStatus
    {
        Success,
        NotFound,
        Unreachable
    }

    public readonly struct PathSearchResult
    {
        public readonly PathSearchStatus Status;
        public readonly List<Vector3> Path;

        public PathSearchResult(PathSearchStatus status, List<Vector3> path)
        {
            Status = status;
            Path = path;
        }
    }

    private sealed class RoadComponent
    {
        public readonly List<PathNode> Nodes = new List<PathNode>();
        public PathNode EndpointA;
        public PathNode EndpointB;
        public float Length;
    }

    private void Start()
    {
        InitializeAsync(this.GetCancellationTokenOnDestroy()).Forget();
    }

    /// <summary>
    /// 惑星の準備完了を待ってから経路探索グラフを構築する。
    /// 手続き地形の惑星ではメッシュとコライダーが非同期に差し替わるため、
    /// 待たずにグラフを作ると旧メッシュ・旧半径で構築されてしまう。
    /// </summary>
    private async UniTaskVoid InitializeAsync(CancellationToken cancellationToken)
    {
        if (_planet == null)
        {
            await UniTask.WaitUntil(
                () => SaveManager.Instance != null,
                cancellationToken: cancellationToken);
            _planet = SaveManager.Instance.GetPlanetCtrl();
        }

        if (_planet == null)
        {
            Debug.LogError("[SphericalPathfinder] 惑星参照が設定されていません。");
            return;
        }

        if (_planet.TryGetComponent<SpaceCasino.PlanetEnvironment.HomePlanet.HomePlanetTerrainApplier>(
                out var terrainApplier))
        {
            await UniTask.WaitUntil(
                () => _planet.IsReady && terrainApplier.IsApplied,
                cancellationToken: cancellationToken);
        }
        else
        {
            await UniTask.WaitUntil(() => _planet.IsReady, cancellationToken: cancellationToken);
        }

        // 起動時に滞在しない惑星は、ここでは作らない。起動直後に SetActive(false) で止められる惑星の
        // グラフを数秒かけて作っても丸ごと無駄になる（実測でブート中の 1 フレームを 2 秒以上止めていた）。
        // RequestGraphBuild() が画面の覆われている間に呼ぶ。準備完了より先に呼ばれていればここで作る。
        // 準備完了と同じフレームに RequestGraphBuild() が先に作り終えていたら、ここで二重に作らない。
        if (_buildGraphOnDemand && (!_graphBuildRequested || _graphInitialized)) return;

        InitializeGraph();
    }

    /// <summary>
    /// _buildGraphOnDemand の惑星のノードグラフ構築を要求する。構築済みなら何もしない。
    /// 惑星の準備（IsReady / 地形適用）が済んでいればその場で同期構築し、まだなら準備完了後に
    /// <see cref="InitializeAsync"/> が構築する。
    /// ⚠️ 構築は数秒級の同期処理。ワープ演出で画面が完全に覆われた瞬間など、止まっても見えない場面で呼ぶこと。
    /// </summary>
    public void RequestGraphBuild()
    {
        _graphBuildRequested = true;
        if (_graphInitialized) return;
        if (_planet == null || !_planet.IsReady) return;
        if (_planet.TryGetComponent<HomePlanetTerrainApplier>(out var terrainApplier) && !terrainApplier.IsApplied)
        {
            return;
        }

        InitializeGraph();
    }

    /// <summary>
    /// 惑星のメッシュが差し替わったあとにノードグラフを作り直す。
    /// マルチプレイのゲストがホストのシードで地形を再生成したときに PlanetCtrl から呼ばれる。
    /// </summary>
    public void RebuildGraph()
    {
        if (_planet == null)
        {
            Debug.LogWarning("[SphericalPathfinder] 惑星参照が無いためノードグラフを作り直せません。");
            return;
        }

        InitializeGraph();
    }

    /// <summary>
    /// フィボナッチ球面法で均等なノード網を生成
    /// </summary>
    private void InitializeGraph()
    {
        // ⚠️ グラフを作り直す前に必ず捨てること。分散中の局所更新が
        //    破棄済みの PathNode と古い Index を掴んだまま次フレームに戻ってくる
        ResetDeferredAreaState();

        _nodes.Clear();
        _connectedComponents.Clear();
        _graphEdges.Clear();
        _graphEdgeKeys.Clear();
        _blockedEdgeKeys.Clear();
        _terrainBlockedEdges.Clear();
        _nodeIncidentEdges.Clear();

        if (!_usePlanetMeshGrid || !TryBuildPlanetMeshGraph())
        {
            BuildFibonacciGraph();
        }

        // 湖に沈むノードを通行不可にする。
        // ⚠️ ここで掛けること。TryBuildPlanetMeshGraph の中に置くと、
        // BuildFibonacciGraph へフォールバックした経路で判定が丸ごと抜け、
        // 湖の真ん中のノードが「陸」として扱われる。
        int submergedCount = MarkSubmergedNodes();
        if (submergedCount > 0)
        {
            Debug.Log($"[SphericalPathfinder] 水没して通行不可にしたノード {submergedCount} 件");
        }

        _graphInitialized = true;
        BuildNodeSpatialGrid();

        // 初期障害物チェック
        RefreshObstacles();
        int maxComponentSize = _largestComponentId >= 0
            ? _connectedComponents[_largestComponentId].Count
            : 0;
        Debug.Log($"[SphericalPathfinder] ノードグラフ初期化完了: {_nodes.Count} ノード / " +
                  $"連結成分 {_connectedComponents.Count} 件 / 最大成分 {maxComponentSize} ノード");
        LogSurfaceComponentStats();
    }

    /// <summary>
    /// 通行可能ノードの連結成分を構築時に一度だけ計算してキャッシュする。
    /// </summary>
    private void BuildConnectedComponents(out int maxComponentSize)
    {
        _connectedComponents.Clear();
        _largestComponentId = -1;
        maxComponentSize = 0;

        foreach (PathNode node in _nodes)
        {
            node.ComponentId = -1;
        }

        var queue = new Queue<PathNode>();
        foreach (PathNode startNode in _nodes)
        {
            if (!startNode.Walkable || startNode.ComponentId >= 0)
                continue;

            int componentId = _connectedComponents.Count;
            var componentNodes = new List<PathNode>();
            _connectedComponents.Add(componentNodes);

            startNode.ComponentId = componentId;
            queue.Enqueue(startNode);

            while (queue.Count > 0)
            {
                PathNode current = queue.Dequeue();
                componentNodes.Add(current);

                foreach (PathNode neighbor in current.Neighbors)
                {
                    if (!neighbor.Walkable || neighbor.ComponentId >= 0)
                        continue;

                    neighbor.ComponentId = componentId;
                    queue.Enqueue(neighbor);
                }
            }

            if (componentNodes.Count > maxComponentSize)
            {
                maxComponentSize = componentNodes.Count;
                _largestComponentId = componentId;
            }
        }
    }

    /// <summary>
    /// 面ごとの通行可能ノード数と、そのうち最大連結成分に属する数をログへ出す。
    /// </summary>
    private void LogSurfaceComponentStats()
    {
        var countsBySurface = new Dictionary<string, int[]>();
        for (int i = 0; i < _nodes.Count; i++)
        {
            PathNode node = _nodes[i];
            if (!node.Walkable) continue;

            string surfaceName = string.IsNullOrEmpty(node.SurfaceName)
                ? "面名未取得"
                : node.SurfaceName;
            if (!countsBySurface.TryGetValue(surfaceName, out int[] counts))
            {
                counts = new int[2];
                countsBySurface[surfaceName] = counts;
            }

            counts[0]++;
            if (node.ComponentId == _largestComponentId)
            {
                counts[1]++;
            }
        }

        var surfaceNames = new List<string>(countsBySurface.Keys);
        surfaceNames.Sort();
        var summaries = new List<string>(surfaceNames.Count);
        for (int i = 0; i < surfaceNames.Count; i++)
        {
            string surfaceName = surfaceNames[i];
            int[] counts = countsBySurface[surfaceName];
            summaries.Add($"{surfaceName} {counts[0]}/{counts[1]}");
        }

        Debug.Log($"[SphericalPathfinder] 面別ノード（通行可能/最大成分）: " +
                  $"{string.Join(" / ", summaries)}");
    }

    private bool TryBuildPlanetMeshGraph()
    {
        if (_planet == null || !_planet.TryGetMeshNavigationGraph(out Vector3[] points, out int[] edges))
        {
            return false;
        }

        // 地形投影は物理クエリを使うため、直前のTransform変更を反映させる
        if (_projectNodesToTerrain ||
            (_denseNodeSurfaceNames != null && _denseNodeSurfaceNames.Length > 0))
        {
            Physics.SyncTransforms();
        }

        int offTerrainCount = 0;
        for (int i = 0; i < points.Length; i++)
        {
            Vector3 position = points[i];
            bool offTerrain = false;
            string surfaceName = null;

            if (_projectNodesToTerrain &&
                !TryProjectPointToTerrain(position, out position, out surfaceName))
            {
                // 地形に載らないノード（崖の外・海の上）は通行不可として残す。
                // 削除するとエッジのインデックスがずれるため、位置は投影前のまま保持する
                position = points[i];
                offTerrain = true;
                offTerrainCount++;
            }

            PathNode node = AddNode(position);
            node.OffTerrain = offTerrain;
            node.SurfaceName = surfaceName;
        }

        // 既存ノードの生成後、エッジを構築する前に嵩上げ床用の高密度ノードを追加する。
        int denseNodeStartIndex = _nodes.Count;
        int denseNodeCount = GenerateDenseSurfaceNodes();

        int steepEdgeCount = 0;
        int stepBlockedEdgeCount = 0;
        for (int i = 0; i < edges.Length - 1; i += 2)
        {
            int indexA = edges[i];
            int indexB = edges[i + 1];

            if (_projectNodesToTerrain && IsEdgeTooSteep(indexA, indexB))
            {
                // 擁壁など登れない段差。ここで _graphEdges に入れないことで、
                // 以降の RefreshConnections でも復活しない
                steepEdgeCount++;
                continue;
            }

            if (_projectNodesToTerrain && IsEdgeBlockedByStep(indexA, indexB))
            {
                // 垂直な壁や地形の切れ目を通るエッジは、以降の再接続でも復活させない。
                stepBlockedEdgeCount++;
                continue;
            }

            AddGraphEdge(indexA, indexB);
        }

        stepBlockedEdgeCount += ConnectDenseSurfaceNodes(denseNodeStartIndex);

        // 急傾斜エッジを除外した結果、どこにも繋がらないノードが残ることがある。
        // GetNearestNode は Walkable を見ずに最寄りを返すため、放置するとモブがそこに湧いて
        // 経路を引けず動けなくなる。構造的に孤立したノードは通行不可として扱う
        int isolatedCount = 0;
        if (_projectNodesToTerrain)
        {
            for (int i = 0; i < _nodes.Count; i++)
            {
                if (_nodes[i].OffTerrain || _nodeIncidentEdges[i].Count > 0) continue;

                _nodes[i].OffTerrain = true;
                isolatedCount++;
            }
        }

        if (_projectNodesToTerrain)
        {
            Debug.Log($"[SphericalPathfinder] 地形投影: ノード {points.Length} 件中 " +
                      $"投影失敗 {offTerrainCount} 件 / 急傾斜で除外したエッジ {steepEdgeCount} 件 " +
                      $"/ 段差で除外したエッジ {stepBlockedEdgeCount} 件 " +
                      $"/ 孤立して通行不可にしたノード {isolatedCount} 件");
        }
        Debug.Log($"[SphericalPathfinder] 追加ウェイポイント {denseNodeCount} 件");

        return _nodes.Count > 0 && _graphEdges.Count > 0;
    }

    /// <summary>
    /// 湖が最大まで育った状態で水没するノードに印を付け、その件数を返す。
    ///
    /// ⚠️ 判定に使う水没フラグは<b>湖だけ</b>で、川は含まない
    /// （川には水面メッシュもコライダーも作られないため、通行を止める対象にしていない）。
    /// ⚠️ 水没判定はホーム惑星の地形にしか存在しない。
    /// カジノ惑星には <see cref="HomePlanetTerrainApplier"/> が居ないので、この処理は丸ごと空振りする。
    /// </summary>
    private int MarkSubmergedNodes()
    {
        if (_planet == null ||
            !_planet.TryGetComponent(out HomePlanetTerrainApplier terrainApplier))
        {
            return 0;
        }

        Vector3 planetCenter = _planet.transform.position;
        int submergedCount = 0;
        for (int i = 0; i < _nodes.Count; i++)
        {
            PathNode node = _nodes[i];
            Vector3 direction = node.Position - planetCenter;
            if (!terrainApplier.IsWorldDirectionSubmergedAtMaxWaterLevel(direction)) continue;

            node.Submerged = true;
            submergedCount++;
        }

        return submergedCount;
    }

    /// <summary>
    /// ノード位置を惑星中心方向へレイキャストして実際の歩行面へ投影する。
    /// </summary>
    private bool TryProjectPointToTerrain(
        Vector3 worldPosition,
        out Vector3 projected,
        out string surfaceName)
    {
        projected = worldPosition;
        surfaceName = null;

        Vector3 center = _planet.transform.position;
        Vector3 up = (worldPosition - center).normalized;
        if (up.sqrMagnitude < 0.5f)
        {
            return false;
        }

        int layerMask = _terrainProjectionLayers.value != 0
            ? _terrainProjectionLayers.value
            : 1 << _planet.gameObject.layer;

        Vector3 origin = center + up * (_planet.PlanetRadius + _projectionRayStartHeight);
        if (!NpcGroundQuery.Raycast(origin, -up, _projectionRayLength, layerMask, out RaycastHit hit))
        {
            return false;
        }

        projected = hit.point;
        surfaceName = hit.collider.gameObject.name;
        return true;
    }

    private sealed class DenseSurfaceBounds
    {
        public string SurfaceName;
        public Bounds Bounds;
    }

    /// <summary>
    /// 指定された床面のバウンズ内だけを緯度経度で走査し、高密度ノードを追加する。
    /// レイが別の地形へ当たった候補は除外するため、AABB の余白にはノードを作らない。
    /// </summary>
    private int GenerateDenseSurfaceNodes()
    {
        if (_denseNodeSurfaceNames == null || _denseNodeSurfaceNames.Length == 0)
        {
            return 0;
        }

        List<DenseSurfaceBounds> surfaceBounds = CollectDenseSurfaceBounds();
        if (surfaceBounds.Count == 0)
        {
            return 0;
        }

        float spacing = Mathf.Max(0.5f, _denseNodeSpacing);
        float planetRadius = Mathf.Max(0.01f, _planet.PlanetRadius);
        float latitudeStep = spacing / planetRadius;
        float duplicateCellSize = spacing * 0.25f;
        var occupiedCells = new HashSet<Vector3Int>();
        int addedCount = 0;

        for (int i = 0; i < surfaceBounds.Count; i++)
        {
            addedCount += GenerateDenseNodesInBounds(
                surfaceBounds[i],
                latitudeStep,
                spacing,
                duplicateCellSize,
                occupiedCells);
        }

        return addedCount;
    }

    private List<DenseSurfaceBounds> CollectDenseSurfaceBounds()
    {
        var boundsByObject = new Dictionary<int, DenseSurfaceBounds>();
        Renderer[] renderers = _planet.GetComponentsInChildren<Renderer>(true);
        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer renderer = renderers[i];
            if (renderer == null ||
                !IsSurfaceNameIncluded(renderer.gameObject.name, _denseNodeSurfaceNames))
            {
                continue;
            }

            AddDenseSurfaceBounds(
                boundsByObject,
                renderer.gameObject.GetInstanceID(),
                renderer.gameObject.name,
                renderer.bounds);
        }

        Collider[] colliders = _planet.GetComponentsInChildren<Collider>(true);
        for (int i = 0; i < colliders.Length; i++)
        {
            Collider collider = colliders[i];
            if (collider == null ||
                !IsSurfaceNameIncluded(collider.gameObject.name, _denseNodeSurfaceNames))
            {
                continue;
            }

            AddDenseSurfaceBounds(
                boundsByObject,
                collider.gameObject.GetInstanceID(),
                collider.gameObject.name,
                collider.bounds);
        }

        return new List<DenseSurfaceBounds>(boundsByObject.Values);
    }

    private static void AddDenseSurfaceBounds(
        Dictionary<int, DenseSurfaceBounds> boundsByObject,
        int instanceId,
        string surfaceName,
        Bounds bounds)
    {
        if (boundsByObject.TryGetValue(instanceId, out DenseSurfaceBounds existing))
        {
            existing.Bounds.Encapsulate(bounds);
            return;
        }

        boundsByObject[instanceId] = new DenseSurfaceBounds
        {
            SurfaceName = surfaceName,
            Bounds = bounds
        };
    }

    private int GenerateDenseNodesInBounds(
        DenseSurfaceBounds surface,
        float latitudeStep,
        float spacing,
        float duplicateCellSize,
        HashSet<Vector3Int> occupiedCells)
    {
        Vector3 center = _planet.transform.position;
        Vector3 boundsMin = surface.Bounds.min;
        Vector3 boundsCenter = surface.Bounds.center;
        Vector3 boundsMax = surface.Bounds.max;
        var longitudes = new List<float>(27);
        float minLatitude = float.MaxValue;
        float maxLatitude = float.MinValue;

        // AABB の角だけでは球面上の緯度経度の極値を取りこぼすため、各軸の中央も含める。
        for (int x = 0; x < 3; x++)
        {
            for (int y = 0; y < 3; y++)
            {
                for (int z = 0; z < 3; z++)
                {
                    Vector3 boundsPoint = new Vector3(
                        GetBoundsSampleAxis(boundsMin.x, boundsCenter.x, boundsMax.x, x),
                        GetBoundsSampleAxis(boundsMin.y, boundsCenter.y, boundsMax.y, y),
                        GetBoundsSampleAxis(boundsMin.z, boundsCenter.z, boundsMax.z, z));
                    Vector3 direction = (boundsPoint - center).normalized;
                    if (direction.sqrMagnitude < 0.5f) continue;

                    float latitude = Mathf.Asin(Mathf.Clamp(direction.y, -1f, 1f));
                    float longitude = Mathf.Atan2(direction.z, direction.x);
                    if (longitude < 0f) longitude += Mathf.PI * 2f;
                    minLatitude = Mathf.Min(minLatitude, latitude);
                    maxLatitude = Mathf.Max(maxLatitude, latitude);
                    longitudes.Add(longitude);
                }
            }
        }

        if (longitudes.Count == 0)
        {
            return 0;
        }

        longitudes.Sort();
        FindSmallestLongitudeArc(longitudes, out float longitudeStart, out float longitudeSpan);

        minLatitude = Mathf.Max(-Mathf.PI * 0.5f, minLatitude - latitudeStep * 0.5f);
        maxLatitude = Mathf.Min(Mathf.PI * 0.5f, maxLatitude + latitudeStep * 0.5f);
        longitudeStart -= latitudeStep * 0.5f;
        longitudeSpan += latitudeStep;

        int latitudeSteps = Mathf.Max(
            1,
            Mathf.CeilToInt((maxLatitude - minLatitude) / latitudeStep));
        int addedCount = 0;

        for (int latitudeIndex = 0; latitudeIndex <= latitudeSteps; latitudeIndex++)
        {
            float latitude = Mathf.Lerp(
                minLatitude,
                maxLatitude,
                (float)latitudeIndex / latitudeSteps);
            float cosLatitude = Mathf.Cos(latitude);
            float longitudeStep = spacing /
                                  Mathf.Max(0.01f, _planet.PlanetRadius * Mathf.Max(0.1f, cosLatitude));
            int longitudeSteps = Mathf.Max(1, Mathf.CeilToInt(longitudeSpan / longitudeStep));

            for (int longitudeIndex = 0; longitudeIndex <= longitudeSteps; longitudeIndex++)
            {
                float longitude = longitudeStart +
                                  longitudeSpan * ((float)longitudeIndex / longitudeSteps);
                Vector3 direction = new Vector3(
                    cosLatitude * Mathf.Cos(longitude),
                    Mathf.Sin(latitude),
                    cosLatitude * Mathf.Sin(longitude));
                Vector3 candidate = center + direction * _planet.PlanetRadius;

                if (!TryProjectPointToTerrain(
                        candidate,
                        out Vector3 projected,
                        out string hitSurfaceName) ||
                    hitSurfaceName != surface.SurfaceName)
                {
                    continue;
                }

                Vector3Int occupiedCell = new Vector3Int(
                    Mathf.RoundToInt(projected.x / duplicateCellSize),
                    Mathf.RoundToInt(projected.y / duplicateCellSize),
                    Mathf.RoundToInt(projected.z / duplicateCellSize));
                if (!occupiedCells.Add(occupiedCell))
                {
                    continue;
                }

                PathNode node = AddNode(projected);
                node.SurfaceName = hitSurfaceName;
                addedCount++;
            }
        }

        return addedCount;
    }

    private static float GetBoundsSampleAxis(float min, float center, float max, int index)
    {
        if (index == 0) return min;
        return index == 1 ? center : max;
    }

    private static void FindSmallestLongitudeArc(
        List<float> sortedLongitudes,
        out float start,
        out float span)
    {
        float fullCircle = Mathf.PI * 2f;
        float largestGap = sortedLongitudes[0] + fullCircle -
                           sortedLongitudes[sortedLongitudes.Count - 1];
        start = sortedLongitudes[0];

        for (int i = 0; i < sortedLongitudes.Count - 1; i++)
        {
            float gap = sortedLongitudes[i + 1] - sortedLongitudes[i];
            if (gap <= largestGap) continue;

            largestGap = gap;
            start = sortedLongitudes[i + 1];
        }

        span = fullCircle - largestGap;
    }

    /// <summary>
    /// 高密度ノードを近傍の既存ノード・高密度ノードへ接続する。
    /// 空間ハッシュの隣接セルだけを調べ、全ノード同士の総当たりを避ける。
    /// </summary>
    private int ConnectDenseSurfaceNodes(int denseNodeStartIndex)
    {
        if (denseNodeStartIndex >= _nodes.Count)
        {
            return 0;
        }

        float connectionRadius = Mathf.Max(0.5f, _denseNodeSpacing) * 1.6f;
        float connectionRadiusSqr = connectionRadius * connectionRadius;
        var nodeGrid = new Dictionary<Vector3Int, List<int>>();
        int stepBlockedEdgeCount = 0;

        for (int i = 0; i < _nodes.Count; i++)
        {
            Vector3Int cell = ToConnectionGridCell(_nodes[i].Position, connectionRadius);
            if (!nodeGrid.TryGetValue(cell, out List<int> indices))
            {
                indices = new List<int>();
                nodeGrid[cell] = indices;
            }
            indices.Add(i);
        }

        for (int nodeIndex = denseNodeStartIndex; nodeIndex < _nodes.Count; nodeIndex++)
        {
            PathNode node = _nodes[nodeIndex];
            Vector3Int centerCell = ToConnectionGridCell(node.Position, connectionRadius);

            for (int x = -1; x <= 1; x++)
            {
                for (int y = -1; y <= 1; y++)
                {
                    for (int z = -1; z <= 1; z++)
                    {
                        Vector3Int cell = centerCell + new Vector3Int(x, y, z);
                        if (!nodeGrid.TryGetValue(cell, out List<int> indices)) continue;

                        for (int i = 0; i < indices.Count; i++)
                        {
                            int otherIndex = indices[i];
                            if (otherIndex >= nodeIndex) continue;
                            if ((_nodes[otherIndex].Position - node.Position).sqrMagnitude >
                                connectionRadiusSqr)
                            {
                                continue;
                            }
                            if (_projectNodesToTerrain && IsEdgeTooSteep(otherIndex, nodeIndex))
                            {
                                continue;
                            }
                            if (_projectNodesToTerrain &&
                                IsEdgeBlockedByStep(otherIndex, nodeIndex))
                            {
                                stepBlockedEdgeCount++;
                                continue;
                            }

                            AddGraphEdge(otherIndex, nodeIndex);
                        }
                    }
                }
            }
        }

        return stepBlockedEdgeCount;
    }

    private static Vector3Int ToConnectionGridCell(Vector3 position, float cellSize)
    {
        return new Vector3Int(
            Mathf.FloorToInt(position.x / cellSize),
            Mathf.FloorToInt(position.y / cellSize),
            Mathf.FloorToInt(position.z / cellSize));
    }

    /// <summary>
    /// 投影後の2ノードを結ぶエッジが、登れない段差（壁）かどうかを傾斜で判定する。
    /// 半径方向を「上」とし、上下方向の変化量と水平方向の距離の比から角度を求める。
    /// </summary>
    private bool IsEdgeTooSteep(int indexA, int indexB)
    {
        if (_maxEdgeSlopeDeg <= 0f || _maxEdgeSlopeDeg >= 90f)
        {
            return false;
        }

        if (indexA < 0 || indexB < 0 || indexA >= _nodes.Count || indexB >= _nodes.Count)
        {
            return false;
        }

        Vector3 positionA = _nodes[indexA].Position;
        Vector3 positionB = _nodes[indexB].Position;
        Vector3 center = _planet.transform.position;

        Vector3 up = ((positionA + positionB) * 0.5f - center).normalized;
        Vector3 delta = positionB - positionA;
        float vertical = Vector3.Dot(delta, up);
        float horizontal = (delta - up * vertical).magnitude;

        // 真上に伸びるエッジは水平距離0になるため、無条件に急傾斜とみなす
        if (horizontal < 0.001f)
        {
            return true;
        }

        float slopeDeg = Mathf.Atan2(Mathf.Abs(vertical), horizontal) * Mathf.Rad2Deg;
        return slopeDeg > _maxEdgeSlopeDeg;
    }

    /// <summary>
    /// エッジ沿いの地形面を投影し、乗り越え上限を超える段差や地形の切れ目があるか判定する。
    /// </summary>
    private bool IsEdgeBlockedByStep(int indexA, int indexB)
    {
        if (!_projectNodesToTerrain ||
            indexA < 0 ||
            indexB < 0 ||
            indexA >= _nodes.Count ||
            indexB >= _nodes.Count)
        {
            return false;
        }

        Vector3 positionA = _nodes[indexA].Position;
        Vector3 positionB = _nodes[indexB].Position;
        float edgeLength = Vector3.Distance(positionA, positionB);
        float sampleInterval = Mathf.Max(0.05f, _edgeStepSampleInterval);
        int sampleCount = Mathf.Clamp(
            Mathf.CeilToInt(edgeLength / sampleInterval) + 1,
            2,
            MaxEdgeStepSampleCount);
        Vector3 planetCenter = _planet.transform.position;
        float previousHeight = 0f;

        for (int sampleIndex = 0; sampleIndex < sampleCount; sampleIndex++)
        {
            float t = (float)sampleIndex / (sampleCount - 1);
            Vector3 samplePosition = Vector3.Lerp(positionA, positionB, t);
            if (!TryProjectPointToTerrain(samplePosition, out Vector3 projected, out _))
            {
                // 崖の外など地形面が存在しない区間を通るエッジは接続しない。
                return true;
            }

            float height = Vector3.Distance(planetCenter, projected);
            if (sampleIndex > 0 &&
                Mathf.Abs(height - previousHeight) > _maxEdgeStepHeight)
            {
                return true;
            }

            previousHeight = height;
        }

        return false;
    }

    private void BuildFibonacciGraph()
    {
        Vector3 center = _planet.transform.position;
        float radius = _planet.PlanetRadius;

        float goldenRatio = (1f + Mathf.Sqrt(5f)) / 2f;
        float angleIncrement = Mathf.PI * 2f * goldenRatio;

        for (int i = 0; i < _nodeCount; i++)
        {
            float t = (float)i / _nodeCount;
            float inclination = Mathf.Acos(1f - 2f * t);
            float azimuth = angleIncrement * i;

            float x = Mathf.Sin(inclination) * Mathf.Cos(azimuth);
            float y = Mathf.Sin(inclination) * Mathf.Sin(azimuth);
            float z = Mathf.Cos(inclination);

            Vector3 direction = new Vector3(x, y, z);
            AddNode(center + direction * radius);
        }

        for (int i = 0; i < _nodes.Count; i++)
        {
            for (int j = i + 1; j < _nodes.Count; j++)
            {
                float distance = Vector3.Distance(_nodes[i].Position, _nodes[j].Position);
                if (distance <= _nodeConnectionRadius)
                {
                    AddGraphEdge(i, j);
                }
            }
        }
    }

    private PathNode AddNode(Vector3 position)
    {
        var node = new PathNode
        {
            Index = _nodes.Count,
            Position = position,
            Walkable = true
        };
        _nodes.Add(node);
        _nodeIncidentEdges.Add(new List<int>());
        return node;
    }

    /// <summary>
    /// GetNearestNode 用の空間分割グリッドを構築する。
    /// セルサイズはノード間の想定接続距離（_nodeConnectionRadius）を流用する。
    /// </summary>
    private void BuildNodeSpatialGrid()
    {
        _nodeGridCellSize = Mathf.Max(_nodeConnectionRadius, 0.01f);
        _nodeSpatialGrid = new Dictionary<Vector3Int, List<PathNode>>();

        foreach (PathNode node in _nodes)
        {
            Vector3Int cell = WorldToGridCell(node.Position);
            if (!_nodeSpatialGrid.TryGetValue(cell, out List<PathNode> nodesInCell))
            {
                nodesInCell = new List<PathNode>();
                _nodeSpatialGrid[cell] = nodesInCell;
            }
            nodesInCell.Add(node);
        }
    }

    private Vector3Int WorldToGridCell(Vector3 worldPos)
    {
        return new Vector3Int(
            Mathf.FloorToInt(worldPos.x / _nodeGridCellSize),
            Mathf.FloorToInt(worldPos.y / _nodeGridCellSize),
            Mathf.FloorToInt(worldPos.z / _nodeGridCellSize));
    }

    private void AddGraphEdge(int indexA, int indexB)
    {
        if (indexA == indexB) return;
        if (indexA < 0 || indexA >= _nodes.Count) return;
        if (indexB < 0 || indexB >= _nodes.Count) return;

        uint min = (uint)Mathf.Min(indexA, indexB);
        uint max = (uint)Mathf.Max(indexA, indexB);
        ulong key = ((ulong)min << 32) | max;
        if (!_graphEdgeKeys.Add(key)) return;

        _graphEdges.Add(new GraphEdge((int)min, (int)max));

        // 局所更新用の接続エッジ索引を両端ノードに登録する
        int edgeIndex = _graphEdges.Count - 1;
        _nodeIncidentEdges[(int)min].Add(edgeIndex);
        _nodeIncidentEdges[(int)max].Add(edgeIndex);
    }

    /// <summary>
    /// 実行中に通行不可にできるエッジの上限。
    /// ⚠️ ナビ点の約75%は「辺の中点」で次数2しかないため、1本封鎖するたびにどこかの中点が
    /// 袋小路になる。上限が無いとグラフが不可逆に痩せ、NPCが孤立ノードに閉じ込められる。
    /// </summary>
    private const int MaxRuntimeBlockedEdges = 64;

    private static ulong GetGraphEdgeKey(int indexA, int indexB)
    {
        uint min = (uint)Mathf.Min(indexA, indexB);
        uint max = (uint)Mathf.Max(indexA, indexB);
        return ((ulong)min << 32) | max;
    }

    private bool IsEdgeBlockedAtRuntime(int indexA, int indexB)
    {
        ulong key = GetGraphEdgeKey(indexA, indexB);
        return _blockedEdgeKeys.Contains(key) || _terrainBlockedEdges.Contains(key);
    }

    /// <summary>
    /// 指定した2点をつなぐエッジを、実行中だけ通行不可にする。
    /// NPCが「グラフは通れると言っているのに実際には登れない斜面」で詰まったときに呼ぶ。
    ///
    /// ⚠️ グラフは全NPCで共有されている。ここを無条件に呼ぶと、
    /// NPC同士の押し合いなど一時的な理由で詰まった場所まで恒久的に封鎖され、
    /// プレイが長くなるほど歩ける範囲が痩せていく。呼ぶ側で「地形が登坂限界を超えている」ことを
    /// 実測してから呼ぶこと。
    /// ⚠️ 実行中のみの措置で、セーブにもグラフの再構築後にも残らない。
    /// </summary>
    /// <returns>実際に新しく通行不可にできたら true</returns>
    public bool BlockEdgeBetween(Vector3 fromWorldPos, Vector3 toWorldPos)
    {
        if (!_graphInitialized) return false;

        PathNode nodeA = GetNearestNode(fromWorldPos);
        PathNode nodeB = GetNearestNode(toWorldPos);
        if (nodeA == null || nodeB == null || nodeA == nodeB) return false;

        ulong key = GetGraphEdgeKey(nodeA.Index, nodeB.Index);
        if (!_graphEdgeKeys.Contains(key)) return false;   // そもそも直接つながっていない
        if (_blockedEdgeKeys.Contains(key)) return false;  // 既に封鎖済み

        // ⚠️ 封鎖の総数に上限を設ける。上限が無いと、詰まるたびに1本ずつ削られて
        // プレイが長くなるほど歩ける範囲が痩せ、最後はNPCが孤立ノードに閉じ込められる。
        if (_blockedEdgeKeys.Count >= MaxRuntimeBlockedEdges)
        {
            return false;
        }

        _blockedEdgeKeys.Add(key);

        // ⚠️ ここで RefreshConnections() を呼んではいけない。
        // あれは全エッジを物理クエリで判定し直す関数で、実測では 0.5 秒級のフレーム停止になる
        // （ホーム惑星でエッジ32,535本 × OverlapSphere2回＋SphereCast1回）。
        // 「1本外す」意味論は、その1本の隣接を落として版を上げるだけで完全に等価。
        nodeA.Neighbors.Remove(nodeB);
        nodeB.Neighbors.Remove(nodeA);
        _graphVersion++;

        BuildConnectedComponents(out _);
        RebuildRoadComponents();
        return true;
    }

    /// <summary>実行中に通行不可にしたエッジの本数（検証用）。</summary>
    public int BlockedEdgeCount => _blockedEdgeKeys.Count;

    /// <summary>
    /// 指定位置に最も近いノードを取得。
    /// NPC数・呼び出し頻度が多くなっても負荷が増えないよう、空間分割グリッドで近傍セルのみ探索する。
    /// </summary>
    public PathNode GetNearestNode(Vector3 worldPos)
    {
        return GetNearestNode(worldPos, false);
    }

    /// <summary>
    /// 指定位置に最も近いノードを取得する。
    /// 通行可能ノードに限定する場合は、空間グリッドの探索範囲を超えたノードを返さない。
    /// </summary>
    public PathNode GetNearestNode(Vector3 worldPos, bool walkableOnly)
    {
        if (_nodes.Count == 0) return null;
        float maxSearchDistance = MaxNodeGridSearchRadius * _nodeGridCellSize;
        float maxSearchDistanceSqr = walkableOnly
            ? maxSearchDistance * maxSearchDistance
            : float.PositiveInfinity;

        if (_nodeSpatialGrid == null || _nodeSpatialGrid.Count == 0)
        {
            return GetNearestNodeLinear(worldPos, walkableOnly, maxSearchDistanceSqr);
        }

        Vector3Int centerCell = WorldToGridCell(worldPos);
        PathNode nearest = null;
        float nearestDistSqr = float.MaxValue;
        int foundAtRing = -1;

        for (int ring = 0; ring <= MaxNodeGridSearchRadius; ring++)
        {
            ScanNodeGridRing(
                centerCell,
                ring,
                worldPos,
                walkableOnly,
                ref nearest,
                ref nearestDistSqr);

            if (nearest != null)
            {
                if (foundAtRing < 0)
                {
                    // 対角セルに、より近いノードが存在し得るため、見つかった次のリングまでは探索を続ける
                    foundAtRing = ring;
                }
                else if (ring > foundAtRing)
                {
                    break;
                }
            }
        }

        if (walkableOnly)
        {
            return nearestDistSqr <= maxSearchDistanceSqr ? nearest : null;
        }

        return nearest ?? GetNearestNodeLinear(worldPos, false, float.PositiveInfinity);
    }

    /// <summary>
    /// 指定位置から実際に到達できるノードの中からランダムに1点返す。
    ///
    /// ⚠️ 障害物の有無だけで目的地を選ぶと、グラフが分断されている惑星では
    /// 別の連結成分の点を選んでしまい、A* が必ず失敗して NPC が止まり続ける。
    /// </summary>
    public bool TryGetReachableRandomPoint(
        Vector3 fromPosition,
        out Vector3 result,
        string[] avoidedSurfaceNames = null,
        HomePlanetActivityBounds? activityBounds = null)
    {
        result = Vector3.zero;

        PathNode nearestNode = GetNearestWalkableNode(fromPosition);
        if (nearestNode == null ||
            nearestNode.ComponentId < 0 ||
            nearestNode.ComponentId >= _connectedComponents.Count)
        {
            return false;
        }

        List<PathNode> componentNodes = _connectedComponents[nearestNode.ComponentId];
        if (componentNodes.Count <= 1)
        {
            return false;
        }

        int candidateCount = 0;
        PathNode selectedNode = null;
        for (int i = 0; i < componentNodes.Count; i++)
        {
            PathNode node = componentNodes[i];
            if (node == nearestNode ||
                (activityBounds.HasValue && !activityBounds.Value.Contains(node.Position)) ||
                IsSurfaceNameExcluded(node.SurfaceName, avoidedSurfaceNames))
            {
                continue;
            }

            candidateCount++;
            if (Random.Range(0, candidateCount) == 0)
            {
                selectedNode = node;
            }
        }

        if (selectedNode == null)
        {
            return false;
        }

        result = selectedNode.Position;
        return true;
    }

    /// <summary>
    /// スポーンに適した点を返す。最大連結成分に属し、かつ指定した面の上にあるノードだけを候補にする。
    ///
    /// ⚠️ グラフが分断されている惑星で、到達不能な島や森の中に湧かせると
    /// NPC はその場から出られず、経路探索の失敗を延々と繰り返す。
    /// </summary>
    public bool TryGetSpawnPoint(out Vector3 result, HomePlanetActivityBounds? activityBounds = null)
    {
        result = Vector3.zero;
        if (_largestComponentId < 0 ||
            _largestComponentId >= _connectedComponents.Count)
        {
            return false;
        }

        List<PathNode> largestComponent = _connectedComponents[_largestComponentId];
        int candidateCount = 0;
        PathNode selectedNode = null;

        // リザーバサンプリングで候補リストの一時確保を避ける。
        for (int i = 0; i < largestComponent.Count; i++)
        {
            PathNode node = largestComponent[i];
            if (!node.Walkable ||
                (activityBounds.HasValue && !activityBounds.Value.Contains(node.Position)) ||
                !IsSurfaceNameIncluded(node.SurfaceName, _spawnSurfaceNames))
            {
                continue;
            }

            candidateCount++;
            if (Random.Range(0, candidateCount) == 0)
            {
                selectedNode = node;
            }
        }

        if (selectedNode == null)
        {
            return false;
        }

        result = selectedNode.Position;
        return true;
    }

    private static bool IsSurfaceNameIncluded(string surfaceName, string[] allowedSurfaceNames)
    {
        if (allowedSurfaceNames == null || allowedSurfaceNames.Length == 0)
        {
            return true;
        }

        if (string.IsNullOrEmpty(surfaceName))
        {
            return false;
        }

        for (int i = 0; i < allowedSurfaceNames.Length; i++)
        {
            if (surfaceName == allowedSurfaceNames[i])
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsSurfaceNameExcluded(string surfaceName, string[] excludedSurfaceNames)
    {
        if (string.IsNullOrEmpty(surfaceName) ||
            excludedSurfaceNames == null ||
            excludedSurfaceNames.Length == 0)
        {
            return false;
        }

        for (int i = 0; i < excludedSurfaceNames.Length; i++)
        {
            if (surfaceName == excludedSurfaceNames[i])
            {
                return true;
            }
        }

        return false;
    }

    private void ScanNodeGridRing(
        Vector3Int centerCell,
        int ring,
        Vector3 worldPos,
        bool walkableOnly,
        ref PathNode nearest,
        ref float nearestDistSqr)
    {
        if (ring == 0)
        {
            ScanNodeGridCell(centerCell, worldPos, walkableOnly, ref nearest, ref nearestDistSqr);
            return;
        }

        for (int x = -ring; x <= ring; x++)
        {
            int absX = Mathf.Abs(x);
            for (int y = -ring; y <= ring; y++)
            {
                int maxXY = Mathf.Max(absX, Mathf.Abs(y));
                for (int z = -ring; z <= ring; z++)
                {
                    // リングの外殻セルのみを走査する（内側は探索済み）
                    // 3引数の Mathf.Max は params 配列を毎回確保するため2引数ネストで書く
                    if (Mathf.Max(maxXY, Mathf.Abs(z)) != ring) continue;
                    ScanNodeGridCell(
                        centerCell + new Vector3Int(x, y, z),
                        worldPos,
                        walkableOnly,
                        ref nearest,
                        ref nearestDistSqr);
                }
            }
        }
    }

    private void ScanNodeGridCell(
        Vector3Int cell,
        Vector3 worldPos,
        bool walkableOnly,
        ref PathNode nearest,
        ref float nearestDistSqr)
    {
        if (!_nodeSpatialGrid.TryGetValue(cell, out List<PathNode> nodesInCell)) return;

        for (int i = 0; i < nodesInCell.Count; i++)
        {
            PathNode node = nodesInCell[i];
            if (walkableOnly && !node.Walkable) continue;

            float distSqr = (worldPos - node.Position).sqrMagnitude;
            if (distSqr < nearestDistSqr)
            {
                nearestDistSqr = distSqr;
                nearest = node;
            }
        }
    }

    private PathNode GetNearestNodeLinear(
        Vector3 worldPos,
        bool walkableOnly,
        float maxSearchDistanceSqr)
    {
        PathNode nearest = null;
        float minDistSqr = maxSearchDistanceSqr;

        foreach (var node in _nodes)
        {
            if (walkableOnly && !node.Walkable) continue;

            float distSqr = (worldPos - node.Position).sqrMagnitude;
            if (distSqr < minDistSqr)
            {
                minDistSqr = distSqr;
                nearest = node;
            }
        }

        return nearest;
    }

    /// <summary>
    /// A*アルゴリズムによる経路探索（非同期）
    /// </summary>
    public async Task<List<Vector3>> FindPathAsync(Vector3 startPos, Vector3 goalPos, CancellationToken cancellationToken)
    {
        PathSearchResult result = await FindPathResultAsync(startPos, goalPos, cancellationToken);
        return result.Path;
    }

    /// <summary>
    /// A*アルゴリズムによる経路探索結果を返す（非同期）。
    /// </summary>
    public async Task<PathSearchResult> FindPathResultAsync(
        Vector3 startPos,
        Vector3 goalPos,
        CancellationToken cancellationToken,
        HomePlanetActivityBounds? activityBounds = null)
    {
        await UniTask.WaitUntil(() => !IsTerrainRefreshing, cancellationToken: cancellationToken);
        _activeTerrainPathSearches++;
        try { return await FindTerrainSafePathResultAsync(startPos, goalPos, cancellationToken, activityBounds); }
        finally { _activeTerrainPathSearches--; }
    }

    async UniTask<PathSearchResult> FindTerrainSafePathResultAsync(
        Vector3 startPos, Vector3 goalPos, CancellationToken cancellationToken, HomePlanetActivityBounds? activityBounds)
    {
        if (!_graphInitialized)
        {
            Debug.LogWarning("[SphericalPathfinder] グラフが初期化されていません。");
            return new PathSearchResult(PathSearchStatus.NotFound, null);
        }

        PathNode startNode = GetNearestActivityNode(startPos, activityBounds);
        PathNode goalNode = GetNearestActivityNode(goalPos, activityBounds);

        if (startNode == null || goalNode == null)
        {
            return new PathSearchResult(PathSearchStatus.NotFound, null);
        }

        if (startNode.ComponentId < 0 ||
            goalNode.ComponentId < 0 ||
            startNode.ComponentId != goalNode.ComponentId)
        {
            return new PathSearchResult(PathSearchStatus.Unreachable, null);
        }

        List<Vector3> path = await FindPathBetweenNodesAsync(startNode, goalNode, cancellationToken, activityBounds);
        PathSearchStatus status = path != null && path.Count > 0
            ? PathSearchStatus.Success
            : PathSearchStatus.NotFound;
        return new PathSearchResult(status, path);
    }

    private async Task<List<Vector3>> FindPathBetweenNodesAsync(
        PathNode startNode,
        PathNode goalNode,
        CancellationToken cancellationToken,
        HomePlanetActivityBounds? activityBounds = null)
    {
        Dictionary<PathNode, PathNode[]> neighborSnapshot = GetOrBuildNeighborSnapshot();
        if (activityBounds.HasValue)
        {
            // 個体専用の隣接表。共有グラフの Walkable とキャッシュは変更しない。
            var filtered = new Dictionary<PathNode, PathNode[]>();
            var bounds = activityBounds.Value;
            foreach (var entry in neighborSnapshot)
            {
                if (!bounds.Contains(entry.Key.Position)) continue;
                var neighbors = new List<PathNode>();
                foreach (var neighbor in entry.Value)
                    if (bounds.ContainsSegment(entry.Key.Position, neighbor.Position)) neighbors.Add(neighbor);
                filtered.Add(entry.Key, neighbors.ToArray());
            }
            neighborSnapshot = filtered;
        }

        List<PathNode> sharedNodePath = await Task.Run(() => NpcAStar.FindPath(
            startNode,
            goalNode,
            node => neighborSnapshot.TryGetValue(node, out PathNode[] neighbors) ? neighbors : System.Array.Empty<PathNode>(),
            GetTraversalCost,
            node => GetHeuristicCost(node, goalNode),
            cancellationToken));

        if (sharedNodePath != null)
        {
            var sharedPath = new List<Vector3>(sharedNodePath.Count);
            foreach (PathNode node in sharedNodePath)
                sharedPath.Add(node.Position);

            return sharedPath;
        }

        return await Task.Run(() =>
        {
            // A*探索の初期化
            MinHeap openSet = new MinHeap();
            HashSet<PathNode> closedSet = new HashSet<PathNode>();
            Dictionary<PathNode, float> gCosts = new Dictionary<PathNode, float>();
            Dictionary<PathNode, float> hCosts = new Dictionary<PathNode, float>();
            Dictionary<PathNode, PathNode> parents = new Dictionary<PathNode, PathNode>();

            gCosts[startNode] = 0f;
            hCosts[startNode] = GetHeuristicCost(startNode, goalNode);
            openSet.Push(startNode, hCosts[startNode]);

            while (openSet.Count > 0)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    return null;
                }

                // 最小FCostのノードを取得
                PathNode current = openSet.Pop();
                if (closedSet.Contains(current))
                {
                    continue;
                }

                closedSet.Add(current);

                // ゴール到達
                if (current == goalNode)
                {
                    return ReconstructPath(current, parents);
                }

                // 隣接ノードを評価
                if (!neighborSnapshot.TryGetValue(current, out PathNode[] neighbors))
                {
                    continue;
                }

                foreach (var neighbor in neighbors)
                {
                    if (closedSet.Contains(neighbor))
                    {
                        continue;
                    }

                    float currentGCost = gCosts.TryGetValue(current, out float currentCost) ? currentCost : float.MaxValue;
                    float tentativeGCost = currentGCost + GetTraversalCost(current, neighbor);
                    float neighborGCost = gCosts.TryGetValue(neighbor, out float storedCost) ? storedCost : float.MaxValue;

                    if (tentativeGCost < neighborGCost)
                    {
                        parents[neighbor] = current;
                        gCosts[neighbor] = tentativeGCost;

                        if (!hCosts.TryGetValue(neighbor, out float hCost))
                        {
                            hCost = GetHeuristicCost(neighbor, goalNode);
                            hCosts[neighbor] = hCost;
                        }

                        openSet.Push(neighbor, tentativeGCost + hCost);
                    }
                }
            }

            // 経路が見つからない
            return null;
        }, cancellationToken);
    }

    /// <summary>
    /// A*用の隣接スナップショットを取得する。グラフが変わっていなければキャッシュを返す。
    /// スレッドプール上のA*が旧スナップショットを参照中の可能性があるため、
    /// 再構築時は既存の辞書を Clear() して再利用せず、必ず新しいインスタンスを構築して差し替えること。
    /// </summary>
    private Dictionary<PathNode, PathNode[]> GetOrBuildNeighborSnapshot()
    {
        if (_cachedNeighborSnapshot != null && _cachedNeighborSnapshotVersion == _graphVersion)
        {
            return _cachedNeighborSnapshot;
        }

        var snapshot = new Dictionary<PathNode, PathNode[]>(_nodes.Count);
        var walkableNeighbors = new List<PathNode>();

        foreach (PathNode node in _nodes)
        {
            if (!node.Walkable) continue;

            walkableNeighbors.Clear();
            foreach (PathNode neighbor in node.Neighbors)
            {
                if (neighbor.Walkable)
                {
                    walkableNeighbors.Add(neighbor);
                }
            }

            snapshot[node] = walkableNeighbors.ToArray();
        }

        _cachedNeighborSnapshot = snapshot;
        _cachedNeighborSnapshotVersion = _graphVersion;
        return snapshot;
    }

    /// <summary>
    /// ノードから経路を再構築
    /// </summary>
    private List<Vector3> ReconstructPath(PathNode endNode, Dictionary<PathNode, PathNode> parents)
    {
        List<Vector3> path = new List<Vector3>();
        PathNode current = endNode;

        while (current != null)
        {
            path.Add(current.Position);
            parents.TryGetValue(current, out current);
        }

        path.Reverse();
        return path;
    }

    public bool IsSegmentBlocked(Vector3 from, Vector3 to, float clearanceRadius)
    {
        Vector3 delta = to - from;
        float distance = delta.magnitude;
        if (distance <= Mathf.Epsilon) return false;

        float radius = Mathf.Max(0.01f, clearanceRadius);
        Vector3 direction = delta / distance;

        if (HasBlockingObstacle(from, radius) || HasBlockingObstacle(to, radius))
        {
            return true;
        }

        if (SphereCastBlockingObstacle(from, radius, direction, distance))
        {
            return true;
        }

        // 建築物の配置判定ボックス（四角形）との近接チェック
        return IsSegmentNearBlockingJudge(from, to, radius);
    }

    /// <summary>
    /// 指定位置周辺のノードを通行不可にする（建築物配置時）
    /// </summary>
    public void MarkObstacleArea(Vector3 center, float radius)
    {
        float blockRadius = GetDynamicObstacleBlockRadius(radius);
        float blockRadiusSqr = blockRadius * blockRadius;

        foreach (var node in _nodes)
        {
            if ((node.Position - center).sqrMagnitude <= blockRadiusSqr)
            {
                node.Walkable = false;
                // 物理を見ずに書き換えたので、このノードに接するエッジは物理クエリを省略させない
                node.HasNearbyObstacleCollider = true;
            }
        }

        RefreshConnections();
        BuildConnectedComponents(out _);
        RebuildRoadComponents();
    }

    /// <summary>
    /// 指定位置周辺のノードを通行可能に戻す
    /// </summary>
    public void ClearObstacleArea(Vector3 center, float radius)
    {
        float blockRadius = GetDynamicObstacleBlockRadius(radius);
        float blockRadiusSqr = blockRadius * blockRadius;

        foreach (var node in _nodes)
        {
            if ((node.Position - center).sqrMagnitude <= blockRadiusSqr)
            {
                // ⚠️ 水没ノードを通行可能へ戻してはいけない。
                // BuildObjectCtrl を持たない建築物（イーゼルなど）の撤去でここが呼ばれるため、
                // 湖のほとりで撤去すると半径数mぶんの湖底が歩けるようになってしまう。
                node.Walkable = !node.OffTerrain && !node.Submerged;
                // 物理を見ずに書き換えたので、このノードに接するエッジは物理クエリを省略させない
                node.HasNearbyObstacleCollider = true;
            }
        }

        RefreshConnections();
        BuildConnectedComponents(out _);
        RebuildRoadComponents();
    }

    /// <summary>
    /// すべてのノードで障害物チェックを実行
    /// </summary>
    public void RefreshObstacles()
    {
        if (!_graphInitialized) return;

        Physics.SyncTransforms();
        ProceduralDirtDecalRegistry.ApplyNow();
        RebuildPlacementJudgeEntries();

        foreach (var node in _nodes)
        {
            RefreshNodeObstacleState(node);
        }

        RefreshConnections();
        BuildConnectedComponents(out _);
        RebuildRoadComponents();
    }

    /// <summary>
    /// ノード位置で障害物を検出して状態を更新する
    /// （建築物は配置判定ボックス、それ以外は物理コライダーで判定）
    /// </summary>
    private void RefreshNodeObstacleState(PathNode node)
    {
        EvaluatePlacementJudgeAtPoint(node.Position, out bool inJudge, out bool blockedByJudge);
        node.InPlacementJudge = inJudge;
        node.BlockedByPlacementJudge = blockedByJudge;

        // 物理判定まで到達しないノードは「近くに何かある」扱いにしておく（エッジ側で省略させないため）
        node.HasNearbyObstacleCollider = true;
        bool walkable = !node.OffTerrain && !node.Submerged && !blockedByJudge;
        if (walkable)
        {
            walkable = !HasBlockingObstacle(node.Position, _obstacleCheckRadius, out bool anyColliderNearby);
            node.HasNearbyObstacleCollider = anyColliderNearby;
        }
        node.Walkable = walkable;
        node.CostMultiplier = GetPathCostMultiplier(node.Position, out float pathCostRadius);
        node.PathCostRadius = pathCostRadius;
    }

    /// <summary>
    /// 指定範囲の周辺ノードのみ障害物チェックを実行する（建築物の設置/撤去時用）。
    /// 全ノード再評価（RefreshObstacles）はヒッチになる（ホーム惑星のノード21,709個で実測606〜682ms）ため、
    /// 影響半径内のノードと、それらに接するエッジだけを再評価する。
    /// </summary>
    public void RefreshObstaclesArea(Vector3 center, float radius)
    {
        if (!_graphInitialized) return;

        // 空間分割グリッド未構築時は全体更新にフォールバック
        if (_nodeSpatialGrid == null || _nodeSpatialGrid.Count == 0)
        {
            RefreshObstacles();
            return;
        }

        Physics.SyncTransforms();
        ProceduralDirtDecalRegistry.ApplyNow();
        RebuildPlacementJudgeEntries();

        // 影響半径 = 対象の外接半径 + 障害物/道コスト評価の到達距離 + NPCクリアランス
        float influenceRadius = radius + Mathf.Max(_obstacleCheckRadius, _pathCostSearchRadius) + _edgeClearanceRadius;
        CollectNodesInRadius(center, influenceRadius, _areaNodeBuffer);
        if (_areaNodeBuffer.Count == 0) return;

        foreach (PathNode node in _areaNodeBuffer)
        {
            RefreshNodeObstacleState(node);
        }

        RefreshConnectionsForNodes(_areaNodeBuffer);
        BuildConnectedComponents(out _);
        RebuildRoadComponents();
    }

    /// <summary>
    /// 2つの範囲のノードを複数フレームに分散して再評価する（建築物の移動確定用）。
    /// 旧位置と新位置を1回の呼び出しにまとめるのは、全ノード走査になる後段
    /// （BuildConnectedComponents / RebuildRoadComponents / RebuildPlacementJudgeEntries）を
    /// 2回払わないため。さらにノード再評価を時間予算で区切ることで、
    /// 1フレームに乗る負荷を抑えてヒッチを避ける。
    /// ⚠️ 反映は即時ではない。設置確定と同じフレームで経路グラフが更新される前提の処理から呼ばないこと。
    /// </summary>
    public void RefreshObstaclesAreasDeferred(Vector3 centerA, float radiusA, Vector3 centerB, float radiusB)
    {
        if (!_graphInitialized) return;

        // 空間分割グリッド未構築時は範囲を絞れないため全体更新にフォールバックする。
        // 分散中の分もこの1回で正されるので、待ち行列は捨ててループを打ち切る
        if (_nodeSpatialGrid == null || _nodeSpatialGrid.Count == 0)
        {
            ResetDeferredAreaState();
            RefreshObstacles();
            return;
        }

        // ⚠️ 範囲の正気チェックはここで必ず通すこと。この関数はネットワーク越しの座標が
        //    そのまま届く経路（ホストがゲストの移動要求を適用する）から呼ばれる。
        bool validA = ValidateLocalUpdateArea(centerA, radiusA);
        bool validB = ValidateLocalUpdateArea(centerB, radiusB);
        if (!validA && !validB) return;

        Physics.SyncTransforms();
        ProceduralDirtDecalRegistry.ApplyNow();
        RebuildPlacementJudgeEntries();

        if (validA) EnqueueDeferredArea(centerA, radiusA);
        if (validB) EnqueueDeferredArea(centerB, radiusB);

        if (_deferredAreaNodes.Count == 0) return;
        // 実行中のループが次の周で拾うので、二重に起動しない
        if (_deferredAreaRunning) return;

        RefreshDeferredAreaNodesAsync().Forget();
    }

    /// <summary>
    /// 局所更新の範囲が正気かを確かめる。
    /// ⚠️ CollectNodesInRadius のセル走査は半径の3乗で伸び、上限クランプが無い。
    ///    NaN や桁外れの座標をそのまま通すと、走査回数が天文学的になってその場で固まる
    ///    （建築物の座標は Collider.bounds 由来なので、遠方の座標では float の丸めだけで
    ///    外接半径が数万まで膨らむ）。
    /// </summary>
    private bool ValidateLocalUpdateArea(Vector3 center, float radius)
    {
        bool centerIsFinite = !float.IsNaN(center.x) && !float.IsInfinity(center.x)
                              && !float.IsNaN(center.y) && !float.IsInfinity(center.y)
                              && !float.IsNaN(center.z) && !float.IsInfinity(center.z);

        if (centerIsFinite && !float.IsNaN(radius) && !float.IsInfinity(radius) &&
            radius >= 0f && radius <= MaxLocalUpdateRadius)
        {
            return true;
        }

        Debug.LogWarning(
            $"[SphericalPathfinder] 局所更新の範囲が不正なため無視しました（center={center}, radius={radius}）。" +
            "この範囲の経路グラフは更新されません。");
        return false;
    }

    /// <summary>指定範囲の影響下ノードを再評価待ちリストへ積む（重複は積まない）</summary>
    private void EnqueueDeferredArea(Vector3 center, float radius)
    {
        // 影響半径の求め方は RefreshObstaclesArea と同一にすること
        float influenceRadius = radius + Mathf.Max(_obstacleCheckRadius, _pathCostSearchRadius) + _edgeClearanceRadius;
        CollectNodesInRadius(center, influenceRadius, _areaNodeBuffer);

        foreach (PathNode node in _areaNodeBuffer)
        {
            if (_deferredAreaNodeSet.Add(node))
            {
                _deferredAreaNodes.Add(node);
            }
        }
    }

    /// <summary>分散中の局所更新を打ち切り、待ち行列を捨てる（グラフ再構築・全体更新の直前に呼ぶ）</summary>
    private void ResetDeferredAreaState()
    {
        _deferredAreaNodes.Clear();
        _deferredAreaNodeSet.Clear();
        _deferredAreaWorkingNodes.Clear();
        _deferredAreaWorkingEdges.Clear();
        // 世代を進めると、実行中のループが次の再開時に自分から降りる
        _deferredAreaGeneration++;
        _deferredAreaRunning = false;
    }

    /// <summary>
    /// 再評価待ちノードを時間予算ぶんずつ処理し、周ごとに接続と連結成分を作り直す。
    /// ⚠️ 1周の対象は周の開始時に確定させること。処理中に積まれたぶんまで同じ周で拾うと、
    ///    要求が来続けるかぎり後段（接続・連結成分の再構築）に永久に到達せず、
    ///    「Walkable だけ新しく、接続と _graphVersion は古い」グラフが残る。
    ///    そうなると A* は正常に動いているように見えて古い経路を返し続ける。
    /// </summary>
    private async UniTaskVoid RefreshDeferredAreaNodesAsync()
    {
        _deferredAreaRunning = true;
        int generation = _deferredAreaGeneration;
        var stopwatch = new System.Diagnostics.Stopwatch();
        CancellationToken cancellationToken = this.GetCancellationTokenOnDestroy();
        bool completed = false;

        try
        {
            await UniTask.WaitUntil(() => !IsTerrainRefreshing, cancellationToken: cancellationToken);
            while (_deferredAreaNodes.Count > 0)
            {
                // この周で処理する分を確定する。以降に積まれたぶんは次の周へ回る
                _deferredAreaWorkingNodes.Clear();
                _deferredAreaWorkingNodes.AddRange(_deferredAreaNodes);
                _deferredAreaNodes.Clear();
                _deferredAreaNodeSet.Clear();

                int index = 0;
                while (true)
                {
                    // ⚠️ 処理より先に譲ること。呼び出し元（移動確定）のフレームには
                    //    RefreshObstaclesAreasDeferred の同期部分だけを残し、ノード再評価は
                    //    次フレーム以降へ回す。ここを後ろに置くと最初の1バッチが確定フレームに乗る。
                    //    後段（接続・連結成分の再構築）も同様に、最後のバッチとは別フレームになる。
                    await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);

                    // 待っている間にグラフが作り直されていたら、掴んでいるノードはもう他人のもの
                    if (generation != _deferredAreaGeneration) return;

                    if (index >= _deferredAreaWorkingNodes.Count) break;

                    stopwatch.Restart();
                    while (index < _deferredAreaWorkingNodes.Count &&
                           stopwatch.Elapsed.TotalMilliseconds < DeferredAreaFrameBudgetMs)
                    {
                        RefreshNodeObstacleState(_deferredAreaWorkingNodes[index]);
                        index++;
                    }
                }

                // 接続の再評価はエッジ1本ごとに SphereCast と判定ボックス走査が入り、
                // 実測で561ノードぶん11.7ms かかる。ノードと同じ予算で分割する
                CollectIncidentEdges(_deferredAreaWorkingNodes, _deferredAreaWorkingEdges);
                int edgeCursor = 0;
                while (true)
                {
                    await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
                    if (generation != _deferredAreaGeneration) return;
                    if (edgeCursor >= _deferredAreaWorkingEdges.Count) break;

                    stopwatch.Restart();
                    while (edgeCursor < _deferredAreaWorkingEdges.Count &&
                           stopwatch.Elapsed.TotalMilliseconds < DeferredAreaFrameBudgetMs)
                    {
                        RefreshConnectionForEdge(_deferredAreaWorkingEdges[edgeCursor]);
                        edgeCursor++;
                    }
                }

                // ⚠️ 接続が全部出そろってからバージョンを上げること。途中で上げると、
                //    半分だけ張り替わったグラフから隣接スナップショットが作り直される
                _graphVersion++;

                // 連結成分は全ノードを一度に舐める必要があるので分割しない（実測5.4ms）
                BuildConnectedComponents(out _);
                RebuildRoadComponents();
            }

            completed = true;
        }
        catch (System.OperationCanceledException)
        {
            // 破棄時。グラフごと捨てられるので後始末は finally のリセットだけでよい
        }
        catch (System.Exception ex)
        {
            // ⚠️ 握り潰さない。ここで抜けると接続が半分だけ張り替わり、連結成分も作り直されない。
            //    A* は「正常に動いているように見えて」古い経路や到達不能を返し続けるので、
            //    重いのを承知で全ノード再評価に落として整合性だけは取り戻す
            Debug.LogError($"[SphericalPathfinder] 局所更新の分散処理が中断しました。全体更新で復旧します: {ex}");
            try
            {
                ResetDeferredAreaState();
                RefreshObstacles();
            }
            catch (System.Exception fallbackEx)
            {
                Debug.LogError($"[SphericalPathfinder] 全体更新での復旧にも失敗しました: {fallbackEx}");
            }
        }
        finally
        {
            // 途中で抜けた場合はグラフが半端なので、隣接スナップショットを作り直させる
            if (!completed) _graphVersion++;

            // 世代が進んでいれば別の実行が状態を握っているので触らない
            if (generation == _deferredAreaGeneration)
            {
                _deferredAreaNodes.Clear();
                _deferredAreaNodeSet.Clear();
                _deferredAreaWorkingNodes.Clear();
                _deferredAreaWorkingEdges.Clear();
                _deferredAreaRunning = false;
            }
        }
    }

    /// <summary>
    /// 空間分割グリッドから指定半径内のノードを収集する
    /// </summary>
    private void CollectNodesInRadius(Vector3 center, float radius, List<PathNode> results)
    {
        results.Clear();

        Vector3Int minCell = WorldToGridCell(center - new Vector3(radius, radius, radius));
        Vector3Int maxCell = WorldToGridCell(center + new Vector3(radius, radius, radius));
        float radiusSqr = radius * radius;

        for (int x = minCell.x; x <= maxCell.x; x++)
        {
            for (int y = minCell.y; y <= maxCell.y; y++)
            {
                for (int z = minCell.z; z <= maxCell.z; z++)
                {
                    if (!_nodeSpatialGrid.TryGetValue(new Vector3Int(x, y, z), out List<PathNode> nodesInCell))
                        continue;

                    for (int i = 0; i < nodesInCell.Count; i++)
                    {
                        PathNode node = nodesInCell[i];
                        if ((node.Position - center).sqrMagnitude <= radiusSqr)
                        {
                            results.Add(node);
                        }
                    }
                }
            }
        }
    }

    /// <summary>
    /// 指定ノード群に接するエッジのみ接続を再評価する（RefreshConnections の局所版）。
    /// 再評価条件は RefreshConnections と完全に同一にすること。
    /// </summary>
    private void RefreshConnectionsForNodes(List<PathNode> nodes)
    {
        CollectIncidentEdges(nodes, _areaEdgeIndexList);

        for (int i = 0; i < _areaEdgeIndexList.Count; i++)
        {
            RefreshConnectionForEdge(_areaEdgeIndexList[i]);
        }

        // 接続が変わったので隣接スナップショットとウェイポイントキャッシュを無効化する
        _graphVersion++;
    }

    /// <summary>指定ノード群に接するエッジの添字を重複なく集める（評価はしない）</summary>
    private void CollectIncidentEdges(List<PathNode> nodes, List<int> results)
    {
        _areaEdgeIndexBuffer.Clear();
        foreach (PathNode node in nodes)
        {
            List<int> incidentEdges = _nodeIncidentEdges[node.Index];
            for (int i = 0; i < incidentEdges.Count; i++)
            {
                _areaEdgeIndexBuffer.Add(incidentEdges[i]);
            }
        }

        results.Clear();
        foreach (int edgeIndex in _areaEdgeIndexBuffer)
        {
            results.Add(edgeIndex);
        }
    }

    /// <summary>
    /// エッジ1本の接続を再評価する。
    /// ⚠️ 判定条件は RefreshConnections と完全に同一にすること。
    /// </summary>
    private void RefreshConnectionForEdge(int edgeIndex)
    {
        GraphEdge edge = _graphEdges[edgeIndex];
        PathNode nodeA = _nodes[edge.A];
        PathNode nodeB = _nodes[edge.B];

        // 一旦両側から接続を外してから再評価する（多重登録を防ぐ）
        nodeA.Neighbors.Remove(nodeB);
        nodeB.Neighbors.Remove(nodeA);

        if (IsEdgeBlockedAtRuntime(edge.A, edge.B)) return;
        if (!nodeA.Walkable || !nodeB.Walkable) return;
        if (IsEdgeSegmentBlocked(nodeA, nodeB)) return;

        nodeA.Neighbors.Add(nodeB);
        nodeB.Neighbors.Add(nodeA);
    }

    /// <summary>
    /// 惑星上の建築物から配置判定ボックス（四角形）を収集してキャッシュする
    /// </summary>
    private void RebuildPlacementJudgeEntries()
    {
        _placementJudgeEntries.Clear();
        _judgeEntryGrid.Clear();
        if (_planet == null) return;

        _planet.GetComponentsInChildren(false, _judgeCtrlBuffer);
        foreach (BuildObjectCtrl buildObjectCtrl in _judgeCtrlBuffer)
        {
            if (buildObjectCtrl == null) continue;

            _judgeBoxBuffer.Clear();
            if (buildObjectCtrl.GetPlacementJudgeWorldBoxes(_judgeBoxBuffer) == 0) continue;

            bool blocks = buildObjectCtrl.BlocksNpcNavigation && !buildObjectCtrl.AllowsNpcPassThrough;
            foreach (PlacementJudgeWorldBox box in _judgeBoxBuffer)
            {
                _placementJudgeEntries.Add(new PlacementJudgeEntry
                {
                    Center = box.Center,
                    HalfExtents = box.HalfExtents,
                    Rotation = box.Rotation,
                    InverseRotation = Quaternion.Inverse(box.Rotation),
                    BoundingRadius = box.HalfExtents.magnitude,
                    Blocks = blocks
                });
            }
        }

        BuildJudgeEntryGrid();
    }

    /// <summary>各ボックスを、外接球の AABB が掛かる全セルに登録する</summary>
    private void BuildJudgeEntryGrid()
    {
        _judgeEntryGrid.Clear();
        if (_judgeEntryVisitStamp.Length < _placementJudgeEntries.Count)
        {
            _judgeEntryVisitStamp = new int[Mathf.Max(_placementJudgeEntries.Count, _judgeEntryVisitStamp.Length * 2)];
        }

        for (int i = 0; i < _placementJudgeEntries.Count; i++)
        {
            PlacementJudgeEntry entry = _placementJudgeEntries[i];
            Vector3 extent = Vector3.one * entry.BoundingRadius;
            Vector3Int min = WorldToJudgeGridCell(entry.Center - extent);
            Vector3Int max = WorldToJudgeGridCell(entry.Center + extent);
            for (int x = min.x; x <= max.x; x++)
            for (int y = min.y; y <= max.y; y++)
            for (int z = min.z; z <= max.z; z++)
            {
                var cell = new Vector3Int(x, y, z);
                if (!_judgeEntryGrid.TryGetValue(cell, out List<int> entriesInCell))
                {
                    entriesInCell = new List<int>();
                    _judgeEntryGrid[cell] = entriesInCell;
                }
                entriesInCell.Add(i);
            }
        }
    }

    private static Vector3Int WorldToJudgeGridCell(Vector3 worldPos)
    {
        return new Vector3Int(
            Mathf.FloorToInt(worldPos.x / JudgeGridCellSize),
            Mathf.FloorToInt(worldPos.y / JudgeGridCellSize),
            Mathf.FloorToInt(worldPos.z / JudgeGridCellSize));
    }

    /// <summary>
    /// AABB（min〜max）に掛かるセルのボックス添字を <paramref name="results"/> に重複なく集める。
    /// AABB は問い合わせ側の膨らみ（クリアランス）まで含めて渡すこと。
    /// </summary>
    private void CollectJudgeEntriesInBounds(Vector3 boundsMin, Vector3 boundsMax, List<int> results)
    {
        results.Clear();
        if (_placementJudgeEntries.Count == 0) return;

        // 0 は未訪問と衝突するので飛ばす（配列は 0 初期化）
        _judgeQueryStamp++;
        if (_judgeQueryStamp == 0) _judgeQueryStamp = 1;
        int stamp = _judgeQueryStamp;

        Vector3Int min = WorldToJudgeGridCell(boundsMin);
        Vector3Int max = WorldToJudgeGridCell(boundsMax);
        for (int x = min.x; x <= max.x; x++)
        for (int y = min.y; y <= max.y; y++)
        for (int z = min.z; z <= max.z; z++)
        {
            if (!_judgeEntryGrid.TryGetValue(new Vector3Int(x, y, z), out List<int> entriesInCell)) continue;
            for (int i = 0; i < entriesInCell.Count; i++)
            {
                int entryIndex = entriesInCell[i];
                if (_judgeEntryVisitStamp[entryIndex] == stamp) continue;
                _judgeEntryVisitStamp[entryIndex] = stamp;
                results.Add(entryIndex);
            }
        }
    }

    /// <summary>
    /// 指定位置が建築物の配置判定ボックス（遮断対象）に覆われているかを返す。
    /// ノードの Walkable 判定と同一基準（_edgeClearanceRadius 膨張込み）で評価する。
    /// SphericalMovement の移動直前ブロック判定から、経路グラフと同じ基準で
    /// 建築物の遮断を評価するために公開する。
    /// </summary>
    public bool IsBlockedByPlacementJudge(Vector3 position)
    {
        EvaluatePlacementJudgeAtPoint(position, out _, out bool blockedByJudge);
        return blockedByJudge;
    }

    /// <summary>
    /// 指定位置が配置判定ボックスに覆われているか・通行不可になるかを判定する。
    /// NPCのクリアランス半径（_edgeClearanceRadius）分だけボックスを膨らませて評価する。
    /// </summary>
    private void EvaluatePlacementJudgeAtPoint(Vector3 position, out bool inJudge, out bool blockedByJudge)
    {
        inJudge = false;
        blockedByJudge = false;

        float inflate = _edgeClearanceRadius;
        // 走査範囲は 0 未満に縮めない（負のクリアランスで min/max が反転すると候補が 0 件になり判定が丸ごと消える）
        Vector3 extent = Vector3.one * Mathf.Max(0f, inflate);
        CollectJudgeEntriesInBounds(position - extent, position + extent, _judgeQueryBuffer);
        for (int q = 0; q < _judgeQueryBuffer.Count; q++)
        {
            PlacementJudgeEntry entry = _placementJudgeEntries[_judgeQueryBuffer[q]];
            if (!IsPointInsideJudgeEntry(entry, position, inflate)) continue;

            inJudge = true;
            if (entry.Blocks)
            {
                blockedByJudge = true;
                return;
            }
        }
    }

    private static bool IsPointInsideJudgeEntry(in PlacementJudgeEntry entry, Vector3 position, float inflate)
    {
        Vector3 offset = position - entry.Center;
        float pruneRadius = entry.BoundingRadius + inflate;
        if (offset.sqrMagnitude > pruneRadius * pruneRadius) return false;

        Vector3 local = entry.InverseRotation * offset;
        return Mathf.Abs(local.x) <= entry.HalfExtents.x + inflate
            && Mathf.Abs(local.y) <= entry.HalfExtents.y + inflate
            && Mathf.Abs(local.z) <= entry.HalfExtents.z + inflate;
    }

    /// <summary>
    /// 線分が建築物の配置判定ボックス（遮断対象）に近接しているか判定する
    /// </summary>
    private bool IsSegmentNearBlockingJudge(Vector3 from, Vector3 to, float clearanceRadius)
    {
        if (_placementJudgeEntries.Count == 0) return false;

        Vector3 delta = to - from;
        float length = delta.magnitude;
        int steps = Mathf.Max(1, Mathf.CeilToInt(length / Mathf.Max(0.25f, clearanceRadius)));

        Vector3 extent = Vector3.one * Mathf.Max(0f, clearanceRadius);
        CollectJudgeEntriesInBounds(
            Vector3.Min(from, to) - extent, Vector3.Max(from, to) + extent, _judgeQueryBuffer);
        for (int q = 0; q < _judgeQueryBuffer.Count; q++)
        {
            PlacementJudgeEntry entry = _placementJudgeEntries[_judgeQueryBuffer[q]];
            if (!entry.Blocks) continue;

            // 線分とボックス中心の距離で粗く枝刈りする
            float pruneRadius = entry.BoundingRadius + clearanceRadius;
            if (SqrDistancePointSegment(entry.Center, from, to) > pruneRadius * pruneRadius) continue;

            for (int s = 0; s <= steps; s++)
            {
                Vector3 samplePoint = from + delta * ((float)s / steps);
                if (IsPointInsideJudgeEntry(entry, samplePoint, clearanceRadius))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static float SqrDistancePointSegment(Vector3 point, Vector3 segmentStart, Vector3 segmentEnd)
    {
        Vector3 segment = segmentEnd - segmentStart;
        float sqrLength = segment.sqrMagnitude;
        if (sqrLength <= Mathf.Epsilon)
            return (point - segmentStart).sqrMagnitude;

        float t = Mathf.Clamp01(Vector3.Dot(point - segmentStart, segment) / sqrLength);
        Vector3 closest = segmentStart + segment * t;
        return (point - closest).sqrMagnitude;
    }

    private float GetTraversalCost(PathNode from, PathNode to)
    {
        float fromMultiplier = Mathf.Max(MinimumPathCostMultiplier, from != null ? from.CostMultiplier : 1f);
        float toMultiplier = Mathf.Max(MinimumPathCostMultiplier, to != null ? to.CostMultiplier : 1f);
        float multiplier = (fromMultiplier + toMultiplier) * 0.5f;
        return Vector3.Distance(from.Position, to.Position) * multiplier;
    }

    private float GetHeuristicCost(PathNode from, PathNode goal)
    {
        return Vector3.Distance(from.Position, goal.Position) * MinimumPathCostMultiplier;
    }

    public bool TryGetPathCostInfo(Vector3 worldPos, out float multiplier, out float radius)
    {
        multiplier = 1f;
        radius = 0f;

        PathNode node = GetNearestNode(worldPos);
        if (!IsRoadNode(node))
            return false;

        multiplier = node.CostMultiplier;
        radius = node.PathCostRadius;
        return true;
    }

    public bool TryGetRoadEndpointDestination(
        Vector3 worldPos,
        float searchRadius,
        float endpointStartDistance,
        float minRoadLength,
        out Vector3 destination)
    {
        destination = Vector3.zero;
        if (_roadComponents.Count == 0)
            return false;

        float searchRadiusSqr = searchRadius * searchRadius;
        RoadComponent bestComponent = null;
        float bestLength = Mathf.Max(0f, minRoadLength);
        float bestDistanceSqr = float.MaxValue;

        for (int i = 0; i < _roadComponents.Count; i++)
        {
            RoadComponent component = _roadComponents[i];
            if (component.EndpointA == null || component.EndpointB == null || component.Length < bestLength)
                continue;

            float nearestSqr = GetNearestRoadComponentDistanceSqr(worldPos, component);
            if (nearestSqr > searchRadiusSqr)
                continue;

            if (component.Length > bestLength || nearestSqr < bestDistanceSqr)
            {
                bestComponent = component;
                bestLength = component.Length;
                bestDistanceSqr = nearestSqr;
            }
        }

        if (bestComponent == null)
            return false;

        Vector3 endpointA = bestComponent.EndpointA.Position;
        Vector3 endpointB = bestComponent.EndpointB.Position;
        float distanceToA = Vector3.Distance(worldPos, endpointA);
        float distanceToB = Vector3.Distance(worldPos, endpointB);
        float startDistance = Mathf.Max(0f, endpointStartDistance);

        if (Mathf.Min(distanceToA, distanceToB) > startDistance)
        {
            destination = distanceToA <= distanceToB ? endpointA : endpointB;
            return true;
        }

        destination = distanceToA <= distanceToB ? endpointB : endpointA;
        return true;
    }

    private float GetPathCostMultiplier(Vector3 position)
    {
        return GetPathCostMultiplier(position, out _);
    }

    private float GetPathCostMultiplier(Vector3 position, out float pathCostRadius)
    {
        int hitCount = Physics.OverlapSphereNonAlloc(
            position,
            Mathf.Max(0.1f, _pathCostSearchRadius),
            _pathCostHitsBuffer,
            _obstacleLayers,
            ObstacleQuery);

        float multiplier = 1f;
        pathCostRadius = 0f;
        if (ProceduralDirtDecalRegistry.TryGetNpcPathCostInfo(position, out float decalMultiplier, out float decalRadius))
        {
            multiplier = Mathf.Min(multiplier, decalMultiplier);
            pathCostRadius = Mathf.Max(pathCostRadius, decalRadius);
        }

        for (int i = 0; i < hitCount; i++)
        {
            Collider hit = _pathCostHitsBuffer[i];
            if (hit == null) continue;

            BuildObjectCtrl buildObjectCtrl = hit.GetComponentInParent<BuildObjectCtrl>();
            if (buildObjectCtrl == null || !buildObjectCtrl.AffectsNpcPathCost)
                continue;

            float radius = Mathf.Max(0.01f, buildObjectCtrl.NpcPathCostRadius);
            Vector3 closestPoint = hit.ClosestPoint(position);
            if ((position - closestPoint).sqrMagnitude > radius * radius)
                continue;

            multiplier = Mathf.Min(multiplier, buildObjectCtrl.NpcPathCostMultiplier);
            pathCostRadius = Mathf.Max(pathCostRadius, radius);
        }

        return multiplier;
    }

    private bool HasBlockingObstacle(Vector3 position, float radius)
    {
        return HasBlockingObstacle(position, radius, out _);
    }

    /// <param name="anyColliderNearby">遮断するかどうかに関わらず、障害物レイヤーのコライダーが 1 つでも掛かったか。
    /// バッファが埋まった（取りこぼしの可能性がある）ときも true</param>
    private bool HasBlockingObstacle(Vector3 position, float radius, out bool anyColliderNearby)
    {
        int hitCount = Physics.OverlapSphereNonAlloc(
            position,
            radius,
            _obstacleHitsBuffer,
            _obstacleLayers,
            ObstacleQuery);
        anyColliderNearby = hitCount > 0;

        for (int i = 0; i < hitCount; i++)
        {
            if (IsBlockingObstacle(_obstacleHitsBuffer[i]))
            {
                return true;
            }
        }

        return false;
    }

    private bool SphereCastBlockingObstacle(Vector3 origin, float radius, Vector3 direction, float distance)
    {
        int hitCount = Physics.SphereCastNonAlloc(
            origin,
            radius,
            direction,
            _obstacleCastHitsBuffer,
            distance,
            _obstacleLayers,
            ObstacleQuery);

        for (int i = 0; i < hitCount; i++)
        {
            if (IsBlockingObstacle(_obstacleCastHitsBuffer[i].collider))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsBlockingObstacle(Collider hit)
    {
        if (hit == null) return false;

        // 建築物（BuildObjectCtrl配下）は配置判定ボックスで通行判定するため、
        // NPC用トリガー等の物理コライダーでは遮断しない
        BuildObjectCtrl buildObjectCtrl = hit.GetComponentInParent<BuildObjectCtrl>();
        return buildObjectCtrl == null;
    }

    private void RebuildRoadComponents()
    {
        _roadComponents.Clear();
        _roadComponentVisited.Clear();
        _roadComponentQueue.Clear();

        for (int i = 0; i < _nodes.Count; i++)
        {
            PathNode start = _nodes[i];
            if (!IsRoadNode(start) || _roadComponentVisited.Contains(start))
                continue;

            RoadComponent component = new RoadComponent();
            _roadComponentVisited.Add(start);
            _roadComponentQueue.Enqueue(start);

            while (_roadComponentQueue.Count > 0)
            {
                PathNode current = _roadComponentQueue.Dequeue();
                component.Nodes.Add(current);

                for (int neighborIndex = 0; neighborIndex < current.Neighbors.Count; neighborIndex++)
                {
                    PathNode neighbor = current.Neighbors[neighborIndex];
                    if (!IsRoadNode(neighbor) || _roadComponentVisited.Contains(neighbor))
                        continue;

                    _roadComponentVisited.Add(neighbor);
                    _roadComponentQueue.Enqueue(neighbor);
                }
            }

            if (component.Nodes.Count == 0)
                continue;

            PathNode seed = component.Nodes[0];
            PathNode endpointA = FindRoadComponentFarthestNode(seed, component, out _);
            PathNode endpointB = FindRoadComponentFarthestNode(endpointA, component, out float length);
            component.EndpointA = endpointA;
            component.EndpointB = endpointB;
            component.Length = length;
            _roadComponents.Add(component);
        }
    }

    private PathNode FindRoadComponentFarthestNode(PathNode start, RoadComponent component, out float farthestDistance)
    {
        farthestDistance = 0f;
        PathNode farthestNode = start;
        if (start == null)
            return null;

        var componentNodes = new HashSet<PathNode>(component.Nodes);
        var closedSet = new HashSet<PathNode>();
        var distances = new Dictionary<PathNode, float>();
        MinHeap openSet = new MinHeap();

        distances[start] = 0f;
        openSet.Push(start, 0f);

        while (openSet.Count > 0)
        {
            PathNode current = openSet.Pop();
            if (!closedSet.Add(current))
                continue;

            float currentDistance = distances[current];
            if (currentDistance > farthestDistance)
            {
                farthestDistance = currentDistance;
                farthestNode = current;
            }

            for (int i = 0; i < current.Neighbors.Count; i++)
            {
                PathNode neighbor = current.Neighbors[i];
                if (!componentNodes.Contains(neighbor) || closedSet.Contains(neighbor))
                    continue;

                float tentativeDistance = currentDistance + Vector3.Distance(current.Position, neighbor.Position);
                if (distances.TryGetValue(neighbor, out float storedDistance) && tentativeDistance >= storedDistance)
                    continue;

                distances[neighbor] = tentativeDistance;
                openSet.Push(neighbor, tentativeDistance);
            }
        }

        return farthestNode;
    }

    private static bool IsRoadNode(PathNode node)
    {
        return node != null && node.Walkable && node.CostMultiplier < RoadCostThreshold;
    }

    private static float GetNearestRoadComponentDistanceSqr(Vector3 worldPos, RoadComponent component)
    {
        float nearestSqr = float.MaxValue;
        for (int i = 0; i < component.Nodes.Count; i++)
        {
            float distanceSqr = (worldPos - component.Nodes[i].Position).sqrMagnitude;
            if (distanceSqr < nearestSqr)
                nearestSqr = distanceSqr;
        }

        return nearestSqr;
    }

    private float GetDynamicObstacleBlockRadius(float obstacleRadius)
    {
        return obstacleRadius + _edgeClearanceRadius + (_nodeConnectionRadius * 0.5f);
    }

    private PathNode GetNearestWalkableNode(Vector3 worldPos)
    {
        return GetNearestNode(worldPos, true);
    }

    PathNode GetNearestActivityNode(Vector3 position, HomePlanetActivityBounds? bounds)
    {
        if (!bounds.HasValue) return GetNearestWalkableNode(position);
        if (!bounds.Value.Contains(position)) return null;
        PathNode nearest = null;
        float best = float.PositiveInfinity;
        foreach (var node in _nodes)
        {
            float distance = (node.Position - position).sqrMagnitude;
            if (!node.Walkable || distance >= best || !bounds.Value.ContainsSegment(position, node.Position)) continue;
            best = distance;
            nearest = node;
        }
        return nearest;
    }

    internal bool TryResolveVisitStop(Vector3 position, Vector3 visitorPosition,
        HomePlanetActivityBounds? bounds, float maxSnap, Vector3? priorStop,
        float minSpacing, out Vector3 stop)
    {
        stop = default;
        if (!_graphInitialized || _nodeSpatialGrid == null) return false;

        PathNode start = GetNearestActivityNode(visitorPosition, bounds);
        if (start == null || start.ComponentId < 0) return false;
        Vector3Int low = WorldToGridCell(position - Vector3.one * maxSnap);
        Vector3Int high = WorldToGridCell(position + Vector3.one * maxSnap);
        PathNode nearest = null;
        float nearestDistance = maxSnap * maxSnap;
        for (int x = low.x; x <= high.x; x++)
        for (int y = low.y; y <= high.y; y++)
        for (int z = low.z; z <= high.z; z++)
        {
            if (!_nodeSpatialGrid.TryGetValue(new Vector3Int(x, y, z), out var nodes)) continue;
            foreach (PathNode node in nodes)
            {
                if (!node.Walkable || node.ComponentId != start.ComponentId) continue;
                float distance = (position - node.Position).sqrMagnitude;
                if (distance >= nearestDistance ||
                    (bounds.HasValue && !bounds.Value.ContainsSegment(position, node.Position)) ||
                    (priorStop.HasValue && (priorStop.Value - node.Position).sqrMagnitude < minSpacing * minSpacing))
                    continue;
                nearest = node;
                nearestDistance = distance;
            }
        }

        if (nearest == null) return false;
        stop = nearest.Position;
        return true;
    }

    private void RefreshConnections()
    {
        foreach (PathNode node in _nodes)
        {
            node.Neighbors.Clear();
        }

        foreach (GraphEdge edge in _graphEdges)
        {
            PathNode nodeA = _nodes[edge.A];
            PathNode nodeB = _nodes[edge.B];

            if (IsEdgeBlockedAtRuntime(edge.A, edge.B)) continue;
            if (!nodeA.Walkable || !nodeB.Walkable) continue;
            if (IsEdgeSegmentBlocked(nodeA, nodeB)) continue;

            nodeA.Neighbors.Add(nodeB);
            nodeB.Neighbors.Add(nodeA);
        }

        // 接続が変わったので隣接スナップショットとウェイポイントキャッシュを無効化する
        _graphVersion++;
    }

    /// <summary>
    /// エッジ区間が遮られているか。<see cref="IsSegmentBlocked"/> と同じ結果を、物理クエリを省ける場合は省いて返す。
    ///
    /// 省略の根拠: 区間の物理判定（両端の OverlapSphere と SphereCast、半径 c = _edgeClearanceRadius）に掛かる
    /// コライダーは、区間上のどこかの点から c 以内にある。区間上の点は近い方の端点から L/2 以内なので、
    /// そのコライダーは端点から c + L/2 以内にある。ノード評価時の OverlapSphere（半径 R = _obstacleCheckRadius）が
    /// 両端とも 1 つも拾っていなければ、c + L/2 ≤ R である限り区間にも何も掛からない。
    /// 呼ぶ側は両端が Walkable（＝ノード評価で物理判定まで到達済み）であることを確認してから呼ぶこと。
    /// 配置判定ボックスの判定は物理と独立なので常に行う。
    /// </summary>
    private bool IsEdgeSegmentBlocked(PathNode nodeA, PathNode nodeB)
    {
        Vector3 from = nodeA.Position;
        Vector3 to = nodeB.Position;
        float clearance = Mathf.Max(0.01f, _edgeClearanceRadius);

        if (!nodeA.HasNearbyObstacleCollider && !nodeB.HasNearbyObstacleCollider)
        {
            float halfLength = Vector3.Distance(from, to) * 0.5f;
            if (clearance + halfLength <= _obstacleCheckRadius)
            {
                return IsSegmentNearBlockingJudge(from, to, clearance);
            }
        }

        return IsSegmentBlocked(from, to, _edgeClearanceRadius);
    }

    private struct GraphEdge
    {
        public readonly int A;
        public readonly int B;

        public GraphEdge(int a, int b)
        {
            A = a;
            B = b;
        }
    }

    private class MinHeap
    {
        private readonly List<HeapItem> _items = new List<HeapItem>();

        public int Count => _items.Count;

        public void Push(PathNode node, float priority)
        {
            _items.Add(new HeapItem(node, priority));
            SiftUp(_items.Count - 1);
        }

        public PathNode Pop()
        {
            PathNode result = _items[0].Node;
            int lastIndex = _items.Count - 1;
            _items[0] = _items[lastIndex];
            _items.RemoveAt(lastIndex);

            if (_items.Count > 0)
            {
                SiftDown(0);
            }

            return result;
        }

        private void SiftUp(int index)
        {
            while (index > 0)
            {
                int parent = (index - 1) / 2;
                if (_items[parent].Priority <= _items[index].Priority) break;

                Swap(parent, index);
                index = parent;
            }
        }

        private void SiftDown(int index)
        {
            while (true)
            {
                int left = (index * 2) + 1;
                int right = left + 1;
                int smallest = index;

                if (left < _items.Count && _items[left].Priority < _items[smallest].Priority)
                {
                    smallest = left;
                }

                if (right < _items.Count && _items[right].Priority < _items[smallest].Priority)
                {
                    smallest = right;
                }

                if (smallest == index) break;

                Swap(index, smallest);
                index = smallest;
            }
        }

        private void Swap(int a, int b)
        {
            HeapItem temp = _items[a];
            _items[a] = _items[b];
            _items[b] = temp;
        }

        private struct HeapItem
        {
            public readonly PathNode Node;
            public readonly float Priority;

            public HeapItem(PathNode node, float priority)
            {
                Node = node;
                Priority = priority;
            }
        }
    }

#if UNITY_EDITOR
    private void OnDrawGizmos()
    {
        // 惑星Gizmo一括表示がOFFのときは描画しない（マスターANDゲート）
        if (!PlanetGizmoVisibility.Enabled)
            return;

        if (!Application.isPlaying)
        {
            if (_drawEditorPreview)
                DrawEditorPreview();
            return;
        }

        if (!_graphInitialized || _nodes.Count == 0) return;

        // ノードの描画（配置判定ボックスに覆われたウェイポイントは黄色）
        foreach (var node in _nodes)
        {
            if (node.Walkable)
            {
                bool hasRoadCost = node.CostMultiplier < 0.999f;
                Gizmos.color = node.InPlacementJudge
                    ? PlacementJudgeNodeColor
                    : hasRoadCost ? GetRoadCostGizmoColor() : new Color(0f, 1f, 0f, 0.6f);
                Gizmos.DrawSphere(node.Position, hasRoadCost ? 0.45f : 0.3f);
            }
            else
            {
                // 配置判定ボックスによる遮断は黄色、その他の障害物は赤色
                Gizmos.color = node.BlockedByPlacementJudge
                    ? PlacementJudgeNodeColor
                    : new Color(1f, 0f, 0f, 0.8f);
                Gizmos.DrawCube(node.Position, Vector3.one * 0.5f);
            }
        }

        DrawPlacementJudgeBoxGizmos();
    }

    /// <summary>
    /// 建築物の配置判定ボックス（四角形）をワイヤーキューブで描画する
    /// </summary>
    private void DrawPlacementJudgeBoxGizmos()
    {
        if (!_drawPlacementJudgeBoxes || _placementJudgeEntries.Count == 0) return;

        Matrix4x4 previousMatrix = Gizmos.matrix;
        Gizmos.color = PlacementJudgeBoxGizmoColor;
        for (int i = 0; i < _placementJudgeEntries.Count; i++)
        {
            PlacementJudgeEntry entry = _placementJudgeEntries[i];
            Gizmos.matrix = Matrix4x4.TRS(entry.Center, entry.Rotation, Vector3.one);
            Gizmos.DrawWireCube(Vector3.zero, entry.HalfExtents * 2f);
        }

        Gizmos.matrix = previousMatrix;
    }

    private void DrawEditorPreview()
    {
        if (_planet == null || !_usePlanetMeshGrid ||
            !_planet.TryGetMeshNavigationGraph(out Vector3[] points, out int[] edges))
            return;

        ProceduralDirtDecalRegistry.ApplyNow();
        RebuildPlacementJudgeEntries();

        // ランタイムと同じ見え方にするため、プレビューでも地形へ投影する。
        // TryGetMeshNavigationGraph が返す配列は PlanetCtrl のキャッシュ実体なので、
        // 複製してから書き換えること（元データを壊さない）
        var offTerrain = new bool[points.Length];
        if (_projectNodesToTerrain)
        {
            Physics.SyncTransforms();
            var projectedPoints = new Vector3[points.Length];
            for (int index = 0; index < points.Length; index++)
            {
                if (TryProjectPointToTerrain(
                        points[index],
                        out Vector3 projected,
                        out _))
                {
                    projectedPoints[index] = projected;
                }
                else
                {
                    projectedPoints[index] = points[index];
                    offTerrain[index] = true;
                }
            }

            points = projectedPoints;
        }

        var walkable = new bool[points.Length];
        var roadCost = new bool[points.Length];
        for (int index = 0; index < points.Length; index++)
        {
            EvaluatePlacementJudgeAtPoint(points[index], out bool inJudge, out bool blockedByJudge);
            walkable[index] = !offTerrain[index]
                              && !blockedByJudge
                              && !HasBlockingObstacle(points[index], _obstacleCheckRadius);
            roadCost[index] = walkable[index] && GetPathCostMultiplier(points[index]) < 0.999f;

            if (!_drawPreviewNodes)
                continue;

            // 配置判定ボックスに覆われたウェイポイントは黄色で表示する
            Gizmos.color = !walkable[index]
                ? (blockedByJudge ? PlacementJudgeNodeColor : new Color(1f, 0f, 0f, 0.8f))
                : inJudge
                    ? PlacementJudgeNodeColor
                    : roadCost[index] ? GetRoadCostGizmoColor() : new Color(0f, 1f, 0f, 0.6f);
            Gizmos.DrawCube(points[index], Vector3.one * (roadCost[index] ? 0.55f : walkable[index] ? 0.35f : 0.5f));
        }

        DrawPlacementJudgeBoxGizmos();

        if (!_drawPreviewEdges)
            return;

        for (int index = 0; index < edges.Length - 1; index += 2)
        {
            int from = edges[index];
            int to = edges[index + 1];
            if (from < 0 || to < 0 || from >= points.Length || to >= points.Length)
                continue;

            bool blocked = !walkable[from]
                           || !walkable[to]
                           || IsPreviewEdgeTooSteep(points[from], points[to])
                           || IsSegmentBlocked(points[from], points[to], _edgeClearanceRadius);
            Gizmos.color = blocked
                ? new Color(1f, 0f, 0f, 0.55f)
                : roadCost[from] && roadCost[to] ? GetRoadCostGizmoColor(0.55f) : new Color(0.2f, 0.7f, 1f, 0.35f);
            Gizmos.DrawLine(points[from], points[to]);
        }
    }

    /// <summary>
    /// プレビュー用の急傾斜判定。ランタイムの IsEdgeTooSteep と同じ計算をノード配列に依らず行う。
    /// </summary>
    private bool IsPreviewEdgeTooSteep(Vector3 positionA, Vector3 positionB)
    {
        if (!_projectNodesToTerrain || _maxEdgeSlopeDeg <= 0f || _maxEdgeSlopeDeg >= 90f)
        {
            return false;
        }

        Vector3 center = _planet.transform.position;
        Vector3 up = ((positionA + positionB) * 0.5f - center).normalized;
        Vector3 delta = positionB - positionA;
        float vertical = Vector3.Dot(delta, up);
        float horizontal = (delta - up * vertical).magnitude;

        if (horizontal < 0.001f)
        {
            return true;
        }

        return Mathf.Atan2(Mathf.Abs(vertical), horizontal) * Mathf.Rad2Deg > _maxEdgeSlopeDeg;
    }

    private static Color GetRoadCostGizmoColor(float alpha = 0.9f)
    {
        return new Color(1f, 0.55f, 0f, alpha);
    }
#endif
}

#if UNITY_EDITOR

using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using SpaceCasino.PlanetEnvironment;

/// <summary>
/// カジノ惑星の未舗装面へ環境装飾を散布し、EnvScatterFieldSO へ焼き込む。
/// 描画は GameObject ではなく GPU インスタンシングなので、生成するのは
/// 大物の群れを囲う BoxCollider だけ。
/// </summary>
public static class CasinoPlanetEnvironmentScatter
{
    public const float PlanetRadius = 100f;

    private const string PlanetRootPath = "/PlanetCasino_Terrain";
    private const string TerrainRootName = "mdl_CasinoPlanet_Terrain";
    private const string EnvironmentContainerName = "Environment";
    private const string ColliderContainerName = "ScatterColliders";
    private const string PrefabFolderPath =
        "Assets/Models/PlanetCasino/Environment/Prefabs";
    private const string UndoGroupName = "カジノ惑星 環境装飾の散布";
    private const int BuildObjectLayer = 16;

    /// <summary>散布してよい地形メッシュの名前。これ以外に当たった候補点は捨てる。</summary>
    private static readonly HashSet<string> ScatterableSurfaces =
        new HashSet<string> { "Planet_Base", "PlantingBeds" };

    /// <summary>散布する種の定義。</summary>
    public sealed class ScatterKind
    {
        /// <summary>プレハブ名（例: SM_Plant_Ground_A）。pfb_ 接頭辞は付けない。</summary>
        public string PrefabName;

        /// <summary>重み付き抽選の重み。</summary>
        public float Weight = 1f;

        /// <summary>スケールの下限・上限。</summary>
        public Vector2 ScaleRange = new Vector2(0.85f, 1.25f);

        /// <summary>true なら BoxCollider の生成対象になり、影も落とす。</summary>
        public bool IsLarge;

        /// <summary>この種を置くときに必要な、既設オブジェクトからの離隔（m）。</summary>
        public float Clearance = 0.6f;

        /// <summary>
        /// 法線からランダムに倒す最大角（度）。0 なら完全直立。
        /// 全部を法線どおり真っ直ぐ立てると、実測で up ベクトルの差が最大 0.03 度に
        /// なり、機械的に整列して見える。
        /// </summary>
        public float MaxTiltDeg;

        /// <summary>この種どうしの最小間隔（m）。</summary>
        public float MinSpacing = 0.8f;

        /// <summary>
        /// 最小間隔を共有するグループ名。同じ名前の種どうしは互いの間隔も見る。
        /// null または空なら種ごとに独立（＝その種どうしだけ間隔を見る）。
        /// 大物は全て同じ名前にしておかないと、樹木の中にクリスタルが生えるような重なりが起きる。
        /// グループ内で MinSpacing が食い違ってもよい。2点の間には
        /// 「両者の MinSpacing のうち大きいほう」が空く（最大値で一律にはしない）。
        /// </summary>
        public string SpacingGroup;

        /// <summary>
        /// プレハブの sharedMaterials の代わりに使うマテリアル。null なら元のまま。
        /// 数万個を敷き詰めると、モニュメント向けの金スペキュラと血赤リムが
        /// 面ごと白飛び・全面赤化を起こすため、散布専用の派生マテリアルを渡すのに使う。
        /// 長さはメッシュのサブメッシュ数と揃えること。
        /// </summary>
        public Material[] MaterialOverrides;

        /// <summary>
        /// 散布してよい面（`Planet_Base` / `PlantingBeds`）以外の地形から、
        /// これだけ離れていない候補は捨てる（m）。0 なら判定しない。
        ///
        /// ⚠️ 散布点そのものが通路の上でなくても、**大物のクラスタ BoxCollider は
        /// 樹冠ぶんの大きさがあるので通路へはみ出す**（実測で通路サンプルの19%が塞がれた）。
        /// 樹木のように太い物には樹冠の半径ぶんの離隔を持たせること。
        /// </summary>
        public float TerrainClearance;
    }

    /// <summary>1回の散布のリクエスト。</summary>
    public sealed class ScatterRequest
    {
        /// <summary>Environment 配下のエリア名。コライダーの親になる。</summary>
        public string AreaName;

        /// <summary>SO 内のグループ名の接頭辞。焼き直しのときの削除キーにもなる。</summary>
        public string GroupPrefix;

        /// <summary>撒く種。</summary>
        public List<ScatterKind> Kinds = new List<ScatterKind>();

        /// <summary>候補点の総数。多いほど密になる（除外を通るのはこの一部）。</summary>
        public int CandidateCount = 60000;

        /// <summary>乱数シード。同じ値なら必ず同じ結果になる。</summary>
        public int Seed = 20260726;

        /// <summary>緯度の下限・上限（度）。</summary>
        public Vector2 LatRange = new Vector2(-90f, 90f);

        /// <summary>経度の下限・上限（度）。下限が上限より大きい場合は 180 度をまたぐ範囲とみなす。</summary>
        public Vector2 LonRange = new Vector2(-180f, 180f);

        /// <summary>面の傾斜がこの角度を超えたら捨てる（度）。</summary>
        public float MaxSlopeDeg = 25f;

        /// <summary>緯度経度から 0〜1 の密度重みを返す。null なら一律 1。</summary>
        public Func<float, float, float> DensityWeight;

        /// <summary>BoxCollider を作るときの単連結クラスタリングの連結距離（m）。</summary>
        public float ClusterLinkDistance = 4f;

        /// <summary>true なら BoxCollider を生成する。</summary>
        public bool GenerateColliders = true;

        /// <summary>
        /// 散布してよい地形メッシュ名。null なら既定（`Planet_Base` / `PlantingBeds`）。
        /// 崖の法面に岩を置くなど、例外的に別の面へ撒くときだけ指定する。
        /// </summary>
        public string[] ScatterableSurfaceNames;

        /// <summary>
        /// 接地点の半径がこれ未満なら捨てる。0 なら判定しない。
        ///
        /// ⚠️ 崖の法面は軸対称ではなく、**同じ緯度でも経度によって半径が
        /// 93〜100 と振れる**。緯度の範囲だけで区切ると、低いところでは
        /// 海面（半径 96.50）より下に沈んだ岩ができる（実測で最小 90.67）。
        /// </summary>
        public float MinSurfaceRadius;

        /// <summary>
        /// 姿勢を地形の法線へ寄せる度合い（0＝惑星の動径どおり / 1＝面に完全追従）。
        ///
        /// ⚠️ 平地では 0 でよいが、**斜面では底面が斜面と交差して下り側が丸ごと浮く**。
        /// 34〜36度の法面では、草の99%が自身の高さの4〜6割ぶん浮いた（最大0.248m）。
        /// </summary>
        public float SurfaceAlignWeight;
    }

    /// <summary>散布の結果（検証・ログ用）。</summary>
    public sealed class ScatterResult
    {
        public int CandidateCount;
        public int RejectedByRange;
        public int RejectedByDensity;
        public int RejectedByRaycast;
        public int RejectedBySurface;
        public int RejectedBySlope;
        public int RejectedByClearance;
        public int RejectedBySpacing;
        public int PlacedCount;
        public int LargeCount;
        public int ColliderCount;

        public override string ToString()
        {
            return $"候補 {CandidateCount} → 配置 {PlacedCount}（大物 {LargeCount} / "
                + $"コライダー {ColliderCount}） 除外: 範囲 {RejectedByRange} / 密度 {RejectedByDensity} / "
                + $"レイ外れ {RejectedByRaycast} / 面 {RejectedBySurface} / 傾斜 {RejectedBySlope} / "
                + $"離隔 {RejectedByClearance} / 間隔 {RejectedBySpacing}";
        }
    }

    private sealed class KindRuntimeData
    {
        public ScatterKind Kind;
        public Mesh Mesh;
        public Material[] Materials;
        public EnvScatterFieldSO.Group Group;
        public LatLonSpacingGrid SpacingGrid;

        /// <summary>プレハブのコライダーの水平半径（スケール1のとき）。</summary>
        public float ColliderRadius;

        /// <summary>プレハブのコライダーの天端の高さ（スケール1のとき）。</summary>
        public float ColliderTop;

        /// <summary>
        /// メッシュをピボット周りに回したときの水平最大半径（掃引半径）。
        /// 樹冠は宙にあるので地形判定には使わないが、**既設の柵やベンチとの
        /// 離隔にはこちらを使う**（幹半径で見ると枝が手すりを貫く）。
        /// </summary>
        public float MeshSweptRadius;
    }

    private readonly struct LargeInstance
    {
        public LargeInstance(
            Vector3 position, float scale, float radius, float top)
        {
            Position = position;
            Scale = scale;
            Radius = radius;
            Top = top;
        }

        public Vector3 Position { get; }
        public float Scale { get; }

        /// <summary>当たり判定の水平半径。**メッシュの幅ではない。**</summary>
        public float Radius { get; }

        /// <summary>当たり判定の天端の高さ。</summary>
        public float Top { get; }
    }

    /// <summary>
    /// プレハブのコライダーから、当たり判定の水平半径と天端の高さを求める。
    ///
    /// ⚠️ メッシュの bounds を使ってはいけない。樹木のコライダーは**幹だけ**を覆う
    /// CapsuleCollider（半径 0.16〜0.20m）で、メッシュ幅（2.0〜3.0m）の 1/6 しかない。
    /// bounds で作ると樹冠が地面まで届く壁になり、森の中を歩けなくなる。
    /// </summary>
    private static void MeasurePrefabCollider(
        GameObject prefab, Mesh mesh, out float radius, out float top)
    {
        radius = 0f;
        top = 0f;
        Collider[] colliders = prefab.GetComponentsInChildren<Collider>(true);
        for (int i = 0; i < colliders.Length; i++)
        {
            Collider collider = colliders[i];
            if (collider == null || collider.isTrigger)
            {
                continue;
            }

            if (collider is CapsuleCollider capsule)
            {
                radius = Mathf.Max(radius, capsule.radius);
                top = Mathf.Max(
                    top, capsule.center.y + capsule.height * 0.5f);
            }
            else if (collider is BoxCollider box)
            {
                radius = Mathf.Max(
                    radius,
                    Mathf.Max(box.size.x, box.size.z) * 0.5f);
                top = Mathf.Max(top, box.center.y + box.size.y * 0.5f);
            }
            else if (collider is SphereCollider sphere)
            {
                radius = Mathf.Max(radius, sphere.radius);
                top = Mathf.Max(top, sphere.center.y + sphere.radius);
            }
            else if (collider is MeshCollider meshCollider
                     && meshCollider.sharedMesh != null)
            {
                Bounds bounds = meshCollider.sharedMesh.bounds;
                radius = Mathf.Max(
                    radius,
                    Mathf.Max(bounds.size.x, bounds.size.z) * 0.5f);
                top = Mathf.Max(top, bounds.max.y);
            }
        }

        if (radius <= 0f && mesh != null)
        {
            // コライダーが無い物は仕方なくメッシュから取る。
            radius = Mathf.Max(mesh.bounds.size.x, mesh.bounds.size.z) * 0.5f;
            top = mesh.bounds.max.y;
        }
    }

    /// <summary>
    /// 緯度経度をセルに分け、採用済みの点との最小間隔を判定する。
    /// 複数の種でグリッドを共有できるように、間隔は点ごとに保持し、
    /// 2点の間には「両者の要求間隔のうち大きいほう」を空ける。
    /// </summary>
    private sealed class LatLonSpacingGrid
    {
        private readonly struct StoredPoint
        {
            public StoredPoint(Vector3 position, float spacing)
            {
                Position = position;
                Spacing = spacing;
            }

            public Vector3 Position { get; }
            public float Spacing { get; }
        }

        /// <summary>セル分割の基準にする間隔。グループ内の最大値を渡す。</summary>
        private readonly float m_CellSpacing;
        private readonly float m_CellSizeDeg;
        private readonly int m_LatCellCount;
        private readonly int m_LonCellCount;
        private readonly Dictionary<long, List<StoredPoint>> m_Cells =
            new Dictionary<long, List<StoredPoint>>();

        /// <summary>これまでに追加した点の最大間隔。探索範囲の下限に使う。</summary>
        private float m_LargestStoredSpacing;

        public LatLonSpacingGrid(float cellSpacing)
        {
            m_CellSpacing = Mathf.Max(0f, cellSpacing);
            m_CellSizeDeg = Mathf.Max(
                m_CellSpacing / PlanetRadius * Mathf.Rad2Deg, 0.0001f);
            m_LatCellCount = Mathf.Max(
                1, Mathf.CeilToInt(180f / m_CellSizeDeg));
            m_LonCellCount = Mathf.Max(
                1, Mathf.CeilToInt(360f / m_CellSizeDeg));
        }

        public bool HasPointWithin(
            Vector3 position, float latDeg, float lonDeg, float querySpacing)
        {
            // 既に置いた点のほうが大きい間隔を要求することがあるので、
            // 探索範囲は「候補の間隔」と「保持している最大間隔」の大きいほうで取る。
            float minSpacing =
                Mathf.Max(Mathf.Max(0f, querySpacing), m_LargestStoredSpacing);
            if (minSpacing <= 0f)
            {
                return false;
            }

            int centerLatCell = GetLatCell(latDeg);
            int centerLonCell = GetLonCell(lonDeg);
            int latSearchCells = Mathf.Max(
                1,
                Mathf.CeilToInt(
                    minSpacing / PlanetRadius * Mathf.Rad2Deg
                    / m_CellSizeDeg));
            float angularSpacingDeg =
                minSpacing / PlanetRadius * Mathf.Rad2Deg;
            float furthestLatitude =
                Mathf.Min(90f, Mathf.Abs(latDeg) + angularSpacingDeg);
            float minimumCosine =
                Mathf.Cos(furthestLatitude * Mathf.Deg2Rad);
            int lonSearchCells = minimumCosine <= 0.0001f
                ? m_LonCellCount
                : Mathf.CeilToInt(
                    angularSpacingDeg / minimumCosine / m_CellSizeDeg);

            for (int latOffset = -latSearchCells;
                 latOffset <= latSearchCells;
                 latOffset++)
            {
                int latCell = centerLatCell + latOffset;
                if (latCell < 0 || latCell >= m_LatCellCount)
                {
                    continue;
                }

                if (lonSearchCells * 2 + 1 >= m_LonCellCount)
                {
                    for (int lonCell = 0; lonCell < m_LonCellCount; lonCell++)
                    {
                        if (HasNearbyPoint(
                                latCell, lonCell, position, querySpacing))
                        {
                            return true;
                        }
                    }

                    continue;
                }

                for (int lonOffset = -lonSearchCells;
                     lonOffset <= lonSearchCells;
                     lonOffset++)
                {
                    int lonCell = WrapLonCell(centerLonCell + lonOffset);
                    if (HasNearbyPoint(
                            latCell, lonCell, position, querySpacing))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        public void Add(
            Vector3 position, float latDeg, float lonDeg, float spacing)
        {
            long key = MakeKey(GetLatCell(latDeg), GetLonCell(lonDeg));
            if (!m_Cells.TryGetValue(key, out List<StoredPoint> points))
            {
                points = new List<StoredPoint>();
                m_Cells.Add(key, points);
            }

            float clamped = Mathf.Max(0f, spacing);
            points.Add(new StoredPoint(position, clamped));
            if (clamped > m_LargestStoredSpacing)
            {
                m_LargestStoredSpacing = clamped;
            }
        }

        private bool HasNearbyPoint(
            int latCell, int lonCell, Vector3 position, float querySpacing)
        {
            if (!m_Cells.TryGetValue(
                    MakeKey(latCell, lonCell), out List<StoredPoint> points))
            {
                return false;
            }

            for (int i = 0; i < points.Count; i++)
            {
                // 2点の間には両者の要求間隔のうち大きいほうを空ける。
                // これで巨大なクリスタルの 18m と草の 0.6m を同じグリッドで扱える。
                float required = Mathf.Max(points[i].Spacing, querySpacing);
                if ((points[i].Position - position).sqrMagnitude
                    < required * required)
                {
                    return true;
                }
            }

            return false;
        }

        private int GetLatCell(float latDeg)
        {
            return Mathf.Clamp(
                Mathf.FloorToInt((latDeg + 90f) / m_CellSizeDeg),
                0,
                m_LatCellCount - 1);
        }

        private int GetLonCell(float lonDeg)
        {
            float normalized = NormalizeLongitude(lonDeg);
            int cell = Mathf.FloorToInt(
                (normalized + 180f) / m_CellSizeDeg);
            return WrapLonCell(cell);
        }

        private int WrapLonCell(int cell)
        {
            int wrapped = cell % m_LonCellCount;
            return wrapped < 0 ? wrapped + m_LonCellCount : wrapped;
        }

        private static long MakeKey(int latCell, int lonCell)
        {
            return ((long)latCell << 32) | (uint)lonCell;
        }
    }

    private sealed class UnionFind
    {
        private readonly int[] m_Parents;
        private readonly byte[] m_Ranks;

        public UnionFind(int count)
        {
            m_Parents = new int[count];
            m_Ranks = new byte[count];
            for (int i = 0; i < count; i++)
            {
                m_Parents[i] = i;
            }
        }

        public int Find(int index)
        {
            int root = index;
            while (m_Parents[root] != root)
            {
                root = m_Parents[root];
            }

            while (m_Parents[index] != index)
            {
                int parent = m_Parents[index];
                m_Parents[index] = root;
                index = parent;
            }

            return root;
        }

        public void Union(int left, int right)
        {
            int leftRoot = Find(left);
            int rightRoot = Find(right);
            if (leftRoot == rightRoot)
            {
                return;
            }

            if (m_Ranks[leftRoot] < m_Ranks[rightRoot])
            {
                m_Parents[leftRoot] = rightRoot;
                return;
            }

            m_Parents[rightRoot] = leftRoot;
            if (m_Ranks[leftRoot] == m_Ranks[rightRoot])
            {
                m_Ranks[leftRoot]++;
            }
        }
    }

    /// <summary>
    /// リクエストに従って散布し、SO へ焼き込み、BoxCollider を生成する。
    /// </summary>
    public static ScatterResult Bake(EnvScatterFieldSO field, ScatterRequest request)
    {
        if (field == null)
        {
            Debug.LogError(
                "[CasinoPlanetEnvironmentScatter] 散布先のフィールドが指定されていません。");
            return null;
        }

        if (request == null
            || request.Kinds == null
            || request.Kinds.Count == 0)
        {
            Debug.LogError(
                "[CasinoPlanetEnvironmentScatter] 散布リクエストまたは種が空です。");
            return null;
        }

        if (string.IsNullOrWhiteSpace(request.AreaName)
            || string.IsNullOrWhiteSpace(request.GroupPrefix))
        {
            Debug.LogError(
                "[CasinoPlanetEnvironmentScatter] エリア名とグループ接頭辞を指定してください。");
            return null;
        }

        GameObject planetRoot = HomeSceneHierarchy.FindActive(PlanetRootPath);
        if (planetRoot == null)
        {
            Debug.LogError(
                $"[CasinoPlanetEnvironmentScatter] 惑星ルートが見つかりません: {PlanetRootPath}");
            return null;
        }

        Transform terrainRoot = planetRoot.transform.Find(TerrainRootName);
        if (terrainRoot == null)
        {
            Debug.LogError(
                $"[CasinoPlanetEnvironmentScatter] 地形ルートが見つかりません: {TerrainRootName}");
            return null;
        }

        HashSet<string> allowedSurfaces =
            request.ScatterableSurfaceNames == null
                || request.ScatterableSurfaceNames.Length == 0
                ? ScatterableSurfaces
                : new HashSet<string>(request.ScatterableSurfaceNames);

        List<KindRuntimeData> kinds = LoadKinds(request);
        float totalKindWeight = GetTotalKindWeight(kinds);
        if (kinds.Count == 0 || totalKindWeight <= 0f)
        {
            Debug.LogError(
                "[CasinoPlanetEnvironmentScatter] 散布できる有効な種がありません。");
            return null;
        }

        int undoGroup = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName(UndoGroupName);

        string groupPrefix = request.GroupPrefix + "/";
        field.EditorRemoveGroups(
            group => group != null
                && group.SourceName != null
                && group.SourceName.StartsWith(
                    groupPrefix, StringComparison.Ordinal));

        Transform areaRoot =
            CasinoPlanetEnvironmentBuilder.GetAreaRoot(request.AreaName);
        Transform oldColliderRoot = areaRoot.Find(ColliderContainerName);
        if (oldColliderRoot != null)
        {
            Undo.DestroyObjectImmediate(oldColliderRoot.gameObject);
        }

        Physics.SyncTransforms();

        Vector3 planetCenter =
            CasinoPlanetEnvironmentBuilder.GetPlanetCenter();
        int candidateCount = Mathf.Max(0, request.CandidateCount);
        ScatterResult result =
            new ScatterResult { CandidateCount = candidateCount };
        List<LargeInstance> largeInstances = new List<LargeInstance>();
        System.Random random = new System.Random(request.Seed);
        float nominalSpacingRadians = Mathf.Sqrt(
            4f * Mathf.PI / Mathf.Max(1, candidateCount));

        for (int candidateIndex = 0;
             candidateIndex < candidateCount;
             candidateIndex++)
        {
            Vector3 normal = CreateJitteredDirection(
                candidateIndex,
                candidateCount,
                nominalSpacingRadians,
                random);
            CasinoPlanetEnvironmentBuilder.NormalToLatLon(
                normal, out float latitude, out float longitude);

            if (!IsInLatLonRange(
                    latitude,
                    longitude,
                    request.LatRange,
                    request.LonRange))
            {
                result.RejectedByRange++;
                continue;
            }

            float density = request.DensityWeight == null
                ? 1f
                : Mathf.Clamp01(
                    request.DensityWeight(latitude, longitude));
            if (random.NextDouble() >= density)
            {
                result.RejectedByDensity++;
                continue;
            }

            Vector3 rayOrigin =
                planetCenter + normal * (PlanetRadius + 10f);
            RaycastHit[] hits =
                Physics.RaycastAll(rayOrigin, -normal, 25f);
            if (!TrySelectTerrainHit(
                    hits, terrainRoot, planetCenter, out RaycastHit terrainHit))
            {
                result.RejectedByRaycast++;
                continue;
            }

            if (!allowedSurfaces.Contains(
                    terrainHit.collider.gameObject.name))
            {
                result.RejectedBySurface++;
                continue;
            }

            if (Vector3.Angle(terrainHit.normal, normal)
                > request.MaxSlopeDeg)
            {
                result.RejectedBySlope++;
                continue;
            }

            if (request.MinSurfaceRadius > 0f
                && (terrainHit.point - planetCenter).magnitude
                    < request.MinSurfaceRadius)
            {
                result.RejectedBySurface++;
                continue;
            }

            KindRuntimeData selectedKind =
                SelectKind(kinds, totalKindWeight, random);

            // ⚠️ スケールは可否判定より先に決める。
            // 候補点1点だけで可否を決めて実寸を見ないと、1.55倍に伸びた草が
            // 縁石やネオン帯へ食い込み、柵をすり抜け、柵の外側にまではみ出す
            // （実測: 柵の外に537個 / 地形へのめり込み1,751個 / 柵の貫通141個）。
            float scale = Mathf.Lerp(
                selectedKind.Kind.ScaleRange.x,
                selectedKind.Kind.ScaleRange.y,
                (float)random.NextDouble());

            // その個体が地面で占める実半径。ColliderRadius は樹木なら幹、
            // 草やクリスタルならメッシュの水平半径になる（樹冠は宙にあるので
            // 地面の判定には効かせない）。
            const float footprintMargin = 0.15f;
            float footprint =
                selectedKind.ColliderRadius * scale + footprintMargin;

            // 散布してよい面の縁からの離隔。実寸ぶん確保しないと、
            // 縁石・発光トリム・通路へ葉が埋まり、外周では柵の海側へこぼれる。
            float terrainClearance = Mathf.Max(
                selectedKind.Kind.TerrainClearance, footprint);
            if (terrainClearance > 0f
                && !HasTerrainClearance(
                    normal,
                    terrainClearance,
                    terrainRoot,
                    planetCenter,
                    allowedSurfaces))
            {
                result.RejectedBySurface++;
                continue;
            }

            // 既設オブジェクトからの離隔も実寸で見る。固定値のままだと
            // 1.55倍の草が 0.53m 先の柵を貫通した。
            // 既設物との離隔は樹冠まで含めた掃引半径で見る。
            float clearance = Mathf.Max(
                selectedKind.Kind.Clearance,
                selectedKind.MeshSweptRadius * scale);
            if (clearance > 0f
                && HasClearanceObstacle(
                    terrainHit.point, clearance, terrainRoot))
            {
                result.RejectedByClearance++;
                continue;
            }

            if (selectedKind.SpacingGrid.HasPointWithin(
                    terrainHit.point,
                    latitude,
                    longitude,
                    selectedKind.Kind.MinSpacing))
            {
                result.RejectedBySpacing++;
                continue;
            }

            float yaw = (float)random.NextDouble() * 360f;

            // 斜面では地形の法線へ寄せないと底面が浮く。接地オフセットも同じ軸で取る。
            Vector3 up = request.SurfaceAlignWeight > 0f
                ? Vector3.Slerp(
                    normal,
                    terrainHit.normal,
                    Mathf.Clamp01(request.SurfaceAlignWeight)).normalized
                : normal;
            Vector3 position = terrainHit.point - up * 0.005f;
            Quaternion rotation =
                Quaternion.AngleAxis(yaw, up)
                * Quaternion.FromToRotation(Vector3.up, up);

            float maxTilt = Mathf.Max(0f, selectedKind.Kind.MaxTiltDeg);
            if (maxTilt > 0f)
            {
                // 法線と平行にならない参照から接線軸を作る（極でも退化しない）。
                Vector3 reference =
                    Mathf.Abs(up.y) < 0.99f ? Vector3.up : Vector3.right;
                Vector3 tiltAxis =
                    Vector3.Cross(up, reference).normalized;
                float azimuth = (float)random.NextDouble() * 360f;
                tiltAxis = Quaternion.AngleAxis(azimuth, up) * tiltAxis;
                float tilt =
                    ((float)random.NextDouble() * 2f - 1f) * maxTilt;
                rotation = Quaternion.AngleAxis(tilt, tiltAxis) * rotation;
            }

            selectedKind.Group.Instances.Add(
                new EnvScatterFieldSO.Instance
                {
                    Position = position,
                    Rotation = rotation,
                    Scale = scale
                });
            selectedKind.SpacingGrid.Add(
                terrainHit.point,
                latitude,
                longitude,
                selectedKind.Kind.MinSpacing);

            result.PlacedCount++;
            if (selectedKind.Kind.IsLarge)
            {
                largeInstances.Add(
                    new LargeInstance(
                        position,
                        scale,
                        selectedKind.ColliderRadius,
                        selectedKind.ColliderTop));
                result.LargeCount++;
            }
        }

        HashSet<Material> usedMaterials = new HashSet<Material>();
        for (int kindIndex = 0; kindIndex < kinds.Count; kindIndex++)
        {
            KindRuntimeData kind = kinds[kindIndex];
            field.EditorAddGroup(kind.Group);

            for (int materialIndex = 0;
                 materialIndex < kind.Materials.Length;
                 materialIndex++)
            {
                Material material = kind.Materials[materialIndex];
                if (material != null)
                {
                    usedMaterials.Add(material);
                }
            }
        }

        foreach (Material material in usedMaterials)
        {
            material.enableInstancing = true;
            EditorUtility.SetDirty(material);
        }

        if (request.GenerateColliders)
        {
            result.ColliderCount = GenerateClusterColliders(
                areaRoot,
                planetCenter,
                largeInstances,
                request.ClusterLinkDistance);
        }

        EditorUtility.SetDirty(field);
        AssetDatabase.SaveAssets();
        Undo.CollapseUndoOperations(undoGroup);

        // 描画側は OnEnable で行列をキャッシュするので、焼き直しただけでは
        // 画面が変わらない。このフィールドを見ているレンダラーを作り直す。
        RefreshRenderers(field);

        Debug.Log($"[CasinoPlanetEnvironmentScatter] {result}");
        return result;
    }

    /// <summary>
    /// 指定したフィールドを参照している EnvScatterRenderer に行列を作り直させる。
    /// </summary>
    private static void RefreshRenderers(EnvScatterFieldSO field)
    {
        EnvScatterRenderer[] renderers =
            UnityEngine.Object.FindObjectsByType<EnvScatterRenderer>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < renderers.Length; i++)
        {
            if (renderers[i] != null && renderers[i].Field == field)
            {
                renderers[i].Rebuild();
            }
        }
    }

    private static List<KindRuntimeData> LoadKinds(ScatterRequest request)
    {
        List<KindRuntimeData> result = new List<KindRuntimeData>();

        // 同じ SpacingGroup の種は1つのグリッドを共有する。グリッドは生成時に
        // 間隔が決まるので、先に全種を走査してグループごとの最大 MinSpacing を求めておく。
        Dictionary<string, float> groupSpacings = new Dictionary<string, float>();
        for (int i = 0; i < request.Kinds.Count; i++)
        {
            ScatterKind scanned = request.Kinds[i];
            if (scanned == null
                || string.IsNullOrWhiteSpace(scanned.SpacingGroup))
            {
                continue;
            }

            if (!groupSpacings.TryGetValue(
                    scanned.SpacingGroup, out float spacing)
                || scanned.MinSpacing > spacing)
            {
                groupSpacings[scanned.SpacingGroup] = scanned.MinSpacing;
            }
        }

        Dictionary<string, LatLonSpacingGrid> sharedGrids =
            new Dictionary<string, LatLonSpacingGrid>();
        for (int i = 0; i < request.Kinds.Count; i++)
        {
            ScatterKind kind = request.Kinds[i];
            if (kind == null || string.IsNullOrWhiteSpace(kind.PrefabName))
            {
                Debug.LogError(
                    "[CasinoPlanetEnvironmentScatter] プレハブ名が空の種を除外しました。");
                continue;
            }

            string prefabPath =
                $"{PrefabFolderPath}/pfb_{kind.PrefabName}.prefab";
            GameObject prefab =
                AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab == null)
            {
                Debug.LogError(
                    $"[CasinoPlanetEnvironmentScatter] プレハブが見つかりません: {prefabPath}");
                continue;
            }

            if (!prefab.TryGetComponent(out MeshFilter meshFilter)
                || meshFilter.sharedMesh == null)
            {
                Debug.LogError(
                    $"[CasinoPlanetEnvironmentScatter] ルートに MeshFilter がありません: {prefabPath}");
                continue;
            }

            if (!prefab.TryGetComponent(out MeshRenderer meshRenderer))
            {
                Debug.LogError(
                    $"[CasinoPlanetEnvironmentScatter] ルートに MeshRenderer がありません: {prefabPath}");
                continue;
            }

            Material[] materials = meshRenderer.sharedMaterials;
            if (kind.MaterialOverrides != null
                && kind.MaterialOverrides.Length > 0)
            {
                if (kind.MaterialOverrides.Length
                    != meshFilter.sharedMesh.subMeshCount)
                {
                    Debug.LogWarning(
                        $"[CasinoPlanetEnvironmentScatter] {kind.PrefabName} の MaterialOverrides の要素数 "
                        + $"{kind.MaterialOverrides.Length} がサブメッシュ数 "
                        + $"{meshFilter.sharedMesh.subMeshCount} と一致しません。");
                }

                materials = kind.MaterialOverrides;
            }

            EnvScatterFieldSO.Group group =
                new EnvScatterFieldSO.Group
                {
                    SourceName =
                        $"{request.GroupPrefix}/{kind.PrefabName}",
                    Mesh = meshFilter.sharedMesh,
                    Materials = materials,
                    CastShadows = kind.IsLarge,
                    Instances = new List<EnvScatterFieldSO.Instance>()
                };
            LatLonSpacingGrid spacingGrid;
            if (string.IsNullOrWhiteSpace(kind.SpacingGroup))
            {
                spacingGrid = new LatLonSpacingGrid(kind.MinSpacing);
            }
            else if (!sharedGrids.TryGetValue(
                         kind.SpacingGroup, out spacingGrid))
            {
                spacingGrid = new LatLonSpacingGrid(
                    groupSpacings[kind.SpacingGroup]);
                sharedGrids[kind.SpacingGroup] = spacingGrid;
            }

            MeasurePrefabCollider(
                prefab,
                meshFilter.sharedMesh,
                out float colliderRadius,
                out float colliderTop);

            float sweptRadius = 0f;
            Vector3[] meshVertices = meshFilter.sharedMesh.vertices;
            for (int v = 0; v < meshVertices.Length; v++)
            {
                sweptRadius = Mathf.Max(
                    sweptRadius,
                    new Vector2(meshVertices[v].x, meshVertices[v].z)
                        .magnitude);
            }

            result.Add(
                new KindRuntimeData
                {
                    Kind = kind,
                    Mesh = meshFilter.sharedMesh,
                    Materials = materials,
                    Group = group,
                    SpacingGrid = spacingGrid,
                    ColliderRadius = colliderRadius,
                    ColliderTop = colliderTop,
                    MeshSweptRadius = sweptRadius
                });
        }

        return result;
    }

    private static float GetTotalKindWeight(List<KindRuntimeData> kinds)
    {
        float total = 0f;
        for (int i = 0; i < kinds.Count; i++)
        {
            total += Mathf.Max(0f, kinds[i].Kind.Weight);
        }

        return total;
    }

    private static KindRuntimeData SelectKind(
        List<KindRuntimeData> kinds,
        float totalWeight,
        System.Random random)
    {
        float selection = (float)random.NextDouble() * totalWeight;
        KindRuntimeData fallback = null;
        for (int i = 0; i < kinds.Count; i++)
        {
            float weight = Mathf.Max(0f, kinds[i].Kind.Weight);
            if (weight <= 0f)
            {
                continue;
            }

            fallback = kinds[i];
            if (selection < weight)
            {
                return kinds[i];
            }

            selection -= weight;
        }

        return fallback;
    }

    private static Vector3 CreateJitteredDirection(
        int index,
        int total,
        float nominalSpacingRadians,
        System.Random random)
    {
        Vector3 baseDirection = total <= 1
            ? Vector3.up
            : FibonacciDirection(index, total);
        float azimuth = (float)random.NextDouble() * Mathf.PI * 2f;
        float jitterAngle =
            Mathf.Sqrt((float)random.NextDouble())
            * nominalSpacingRadians
            * 0.4f;
        Vector3 reference =
            Mathf.Abs(baseDirection.y) < 0.99f
                ? Vector3.up
                : Vector3.right;
        Vector3 tangentA =
            Vector3.Cross(reference, baseDirection).normalized;
        Vector3 tangentB =
            Vector3.Cross(baseDirection, tangentA).normalized;
        Vector3 tangentDirection =
            tangentA * Mathf.Cos(azimuth)
            + tangentB * Mathf.Sin(azimuth);
        return (
            baseDirection * Mathf.Cos(jitterAngle)
            + tangentDirection * Mathf.Sin(jitterAngle)).normalized;
    }

    private static bool IsInLatLonRange(
        float latitude,
        float longitude,
        Vector2 latRange,
        Vector2 lonRange)
    {
        if (latitude < latRange.x || latitude > latRange.y)
        {
            return false;
        }

        if (Mathf.Abs(lonRange.y - lonRange.x) >= 360f)
        {
            return true;
        }

        float minimumLongitude = NormalizeLongitude(lonRange.x);
        float maximumLongitude = NormalizeLongitude(lonRange.y);
        float normalizedLongitude = NormalizeLongitude(longitude);
        if (minimumLongitude <= maximumLongitude)
        {
            return normalizedLongitude >= minimumLongitude
                && normalizedLongitude <= maximumLongitude;
        }

        return normalizedLongitude >= minimumLongitude
            || normalizedLongitude <= maximumLongitude;
    }

    private static float NormalizeLongitude(float longitude)
    {
        return Mathf.Repeat(longitude + 180f, 360f) - 180f;
    }

    private static bool TrySelectTerrainHit(
        RaycastHit[] hits,
        Transform terrainRoot,
        Vector3 planetCenter,
        out RaycastHit selectedHit)
    {
        selectedHit = default;
        bool found = false;
        float furthestRadiusSqr = float.MinValue;

        for (int i = 0; i < hits.Length; i++)
        {
            RaycastHit hit = hits[i];
            if (hit.collider == null
                || !IsTerrainTransform(
                    hit.collider.transform, terrainRoot))
            {
                continue;
            }

            float radiusSqr =
                (hit.point - planetCenter).sqrMagnitude;
            if (!found || radiusSqr > furthestRadiusSqr)
            {
                selectedHit = hit;
                furthestRadiusSqr = radiusSqr;
                found = true;
            }
        }

        return found;
    }

    private static bool HasClearanceObstacle(
        Vector3 point,
        float clearance,
        Transform terrainRoot)
    {
        Collider[] colliders = Physics.OverlapSphere(point, clearance);
        for (int i = 0; i < colliders.Length; i++)
        {
            Collider collider = colliders[i];
            if (collider != null
                && !IsTerrainTransform(collider.transform, terrainRoot))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 候補点のまわり8方向を測って、散布してよい面の縁から離れているか調べる。
    /// </summary>
    private static bool HasTerrainClearance(
        Vector3 normal,
        float clearance,
        Transform terrainRoot,
        Vector3 planetCenter,
        HashSet<string> allowedSurfaces)
    {
        Vector3 center = normal.normalized;
        Vector3 axisA = Vector3.ProjectOnPlane(
            Mathf.Abs(center.y) < 0.99f ? Vector3.up : Vector3.right,
            center).normalized;
        Vector3 axisB = Vector3.Cross(center, axisA);
        float angle = clearance / PlanetRadius;

        for (int i = 0; i < 8; i++)
        {
            float bearing = Mathf.PI * 2f * i / 8f;
            Vector3 direction =
                (axisA * Mathf.Cos(bearing) + axisB * Mathf.Sin(bearing))
                .normalized;
            Vector3 probe =
                (center * Mathf.Cos(angle) + direction * Mathf.Sin(angle))
                .normalized;

            RaycastHit[] hits = Physics.RaycastAll(
                planetCenter + probe * (PlanetRadius + 10f), -probe, 25f);
            if (!TrySelectTerrainHit(
                    hits, terrainRoot, planetCenter, out RaycastHit hit))
            {
                continue;
            }

            if (!allowedSurfaces.Contains(hit.collider.gameObject.name))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsTerrainTransform(
        Transform candidate, Transform terrainRoot)
    {
        return candidate == terrainRoot || candidate.IsChildOf(terrainRoot);
    }

    private static int GenerateClusterColliders(
        Transform areaRoot,
        Vector3 planetCenter,
        List<LargeInstance> largeInstances,
        float clusterLinkDistance)
    {
        if (largeInstances.Count == 0)
        {
            return 0;
        }

        List<List<int>> clusters =
            BuildSingleLinkClusters(
                largeInstances, Mathf.Max(0f, clusterLinkDistance));
        GameObject colliderContainer =
            new GameObject(ColliderContainerName);
        Undo.RegisterCreatedObjectUndo(
            colliderContainer, UndoGroupName);
        colliderContainer.transform.SetParent(areaRoot, false);

        for (int clusterIndex = 0;
             clusterIndex < clusters.Count;
             clusterIndex++)
        {
            CreateClusterCollider(
                colliderContainer.transform,
                planetCenter,
                largeInstances,
                clusters[clusterIndex],
                clusterIndex);
        }

        return clusters.Count;
    }

    private static List<List<int>> BuildSingleLinkClusters(
        List<LargeInstance> instances,
        float linkDistance)
    {
        UnionFind unionFind = new UnionFind(instances.Count);
        if (linkDistance > 0f)
        {
            float linkDistanceSqr = linkDistance * linkDistance;
            Dictionary<Vector3Int, List<int>> cells =
                new Dictionary<Vector3Int, List<int>>();

            for (int i = 0; i < instances.Count; i++)
            {
                Vector3Int cell =
                    GetWorldCell(instances[i].Position, linkDistance);
                for (int x = -1; x <= 1; x++)
                {
                    for (int y = -1; y <= 1; y++)
                    {
                        for (int z = -1; z <= 1; z++)
                        {
                            Vector3Int neighbor =
                                cell + new Vector3Int(x, y, z);
                            if (!cells.TryGetValue(
                                    neighbor, out List<int> indices))
                            {
                                continue;
                            }

                            for (int index = 0;
                                 index < indices.Count;
                                 index++)
                            {
                                int other = indices[index];
                                if ((instances[i].Position
                                     - instances[other].Position)
                                    .sqrMagnitude <= linkDistanceSqr)
                                {
                                    unionFind.Union(i, other);
                                }
                            }
                        }
                    }
                }

                if (!cells.TryGetValue(cell, out List<int> ownCell))
                {
                    ownCell = new List<int>();
                    cells.Add(cell, ownCell);
                }

                ownCell.Add(i);
            }
        }

        Dictionary<int, List<int>> clusterMap =
            new Dictionary<int, List<int>>();
        for (int i = 0; i < instances.Count; i++)
        {
            int root = unionFind.Find(i);
            if (!clusterMap.TryGetValue(root, out List<int> cluster))
            {
                cluster = new List<int>();
                clusterMap.Add(root, cluster);
            }

            cluster.Add(i);
        }

        return new List<List<int>>(clusterMap.Values);
    }

    private static Vector3Int GetWorldCell(
        Vector3 position, float cellSize)
    {
        return new Vector3Int(
            Mathf.FloorToInt(position.x / cellSize),
            Mathf.FloorToInt(position.y / cellSize),
            Mathf.FloorToInt(position.z / cellSize));
    }

    private static void CreateClusterCollider(
        Transform parent,
        Vector3 planetCenter,
        List<LargeInstance> instances,
        List<int> cluster,
        int clusterIndex)
    {
        Vector3 centroid = Vector3.zero;
        for (int i = 0; i < cluster.Count; i++)
        {
            centroid += instances[cluster[i]].Position;
        }

        centroid /= cluster.Count;
        Vector3 up = (centroid - planetCenter).normalized;
        Quaternion rotation =
            Quaternion.FromToRotation(Vector3.up, up);
        Quaternion inverseRotation = Quaternion.Inverse(rotation);
        Vector3 minimum =
            new Vector3(
                float.PositiveInfinity,
                float.PositiveInfinity,
                float.PositiveInfinity);
        Vector3 maximum =
            new Vector3(
                float.NegativeInfinity,
                float.NegativeInfinity,
                float.NegativeInfinity);

        for (int i = 0; i < cluster.Count; i++)
        {
            LargeInstance instance = instances[cluster[i]];
            Vector3 localPosition =
                inverseRotation * (instance.Position - centroid);
            float scale = Mathf.Abs(instance.Scale);
            float horizontalRadius = instance.Radius * scale;
            float height = instance.Top * scale;
            Vector3 instanceMinimum =
                new Vector3(
                    localPosition.x - horizontalRadius,
                    localPosition.y,
                    localPosition.z - horizontalRadius);
            Vector3 instanceMaximum =
                new Vector3(
                    localPosition.x + horizontalRadius,
                    localPosition.y + height,
                    localPosition.z + horizontalRadius);
            minimum = Vector3.Min(minimum, instanceMinimum);
            maximum = Vector3.Max(maximum, instanceMaximum);
        }

        GameObject colliderObject =
            new GameObject($"ScatterCollider_{clusterIndex:D4}");
        Undo.RegisterCreatedObjectUndo(
            colliderObject, UndoGroupName);
        colliderObject.layer = BuildObjectLayer;
        colliderObject.transform.SetParent(parent, false);
        colliderObject.transform.position = centroid;
        colliderObject.transform.rotation = rotation;

        BoxCollider boxCollider =
            Undo.AddComponent<BoxCollider>(colliderObject);
        boxCollider.center = (minimum + maximum) * 0.5f;
        boxCollider.size = maximum - minimum;
    }

    /// <summary>フィボナッチ球でおおよそ等間隔な方向を作る。</summary>
    private static Vector3 FibonacciDirection(int index, int total)
    {
        float y = 1f - index / (float)(total - 1) * 2f;
        float radius = Mathf.Sqrt(Mathf.Max(0f, 1f - y * y));
        float theta = index * 2.399963f; // 黄金角 = π(3 - √5)
        return new Vector3(
            Mathf.Cos(theta) * radius, y, Mathf.Sin(theta) * radius).normalized;
    }
}

#endif

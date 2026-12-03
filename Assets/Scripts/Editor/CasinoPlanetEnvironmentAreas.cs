#if UNITY_EDITOR

using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// カジノ惑星の各ゲームエリア（Card Deck / Roulette Ring / Chinchiro Corner /
/// Eye Tower / Portal）へ装飾を配置する。
///
/// 配置プリミティブは <see cref="CasinoPlanetEnvironmentBuilder"/> を使う。
/// ここには「床の輪郭を実測で辿る」共通処理と、エリアごとのレイアウトを置く。
/// </summary>
public static class CasinoPlanetEnvironmentAreas
{
    private const float PlanetRadius =
        CasinoPlanetEnvironmentBuilder.PlanetRadius;

    private const string TerrainRootPath =
        "/PlanetCasino_Terrain/mdl_CasinoPlanet_Terrain";

    /// <summary>接地させるときに沈める量。浮きを目視で消すための実測値。</summary>
    private const float SinkMeters = 0.005f;

    /// <summary>NPC が障害物として見る唯一のレイヤー（BuildObject）。</summary>
    private const int BuildObjectLayer = 16;

    private static Transform s_TerrainRoot;

    private static Transform TerrainRoot
    {
        get
        {
            if (s_TerrainRoot == null)
            {
                GameObject found = HomeSceneHierarchy.FindActive(TerrainRootPath);
                if (found == null)
                {
                    Debug.LogError(
                        $"[CasinoPlanetEnvironmentAreas] 地形ルートが見つかりません: {TerrainRootPath}");
                    return null;
                }

                s_TerrainRoot = found.transform;
            }

            return s_TerrainRoot;
        }
    }

    /// <summary>
    /// 惑星表面へレイを落として、当たった地形メッシュの名前と半径を返す。
    /// 既設の装飾に当たらないよう、地形ルートの子だけを見る。
    /// </summary>
    public static bool TrySampleTerrain(
        Vector3 normal, out string surfaceName, out float radius)
    {
        surfaceName = null;
        radius = 0f;
        Transform terrain = TerrainRoot;
        if (terrain == null)
        {
            return false;
        }

        Vector3 center = CasinoPlanetEnvironmentBuilder.GetPlanetCenter();
        Vector3 normalized = normal.normalized;
        RaycastHit[] hits = Physics.RaycastAll(
            center + normalized * (PlanetRadius + 18f), -normalized, 35f);

        float furthest = -1f;
        for (int i = 0; i < hits.Length; i++)
        {
            if (hits[i].collider == null
                || !hits[i].collider.transform.IsChildOf(terrain))
            {
                continue;
            }

            float hitRadius = (hits[i].point - center).magnitude;
            if (hitRadius > furthest)
            {
                furthest = hitRadius;
                surfaceName = hits[i].collider.gameObject.name;
            }
        }

        if (furthest < 0f)
        {
            return false;
        }

        radius = furthest;
        return true;
    }

    /// <summary>
    /// 中心法線からの方位と弧長で、球面上の法線を求める。
    /// bearing 0 は referenceDirection の向き、90 度で右回り。
    /// </summary>
    public static Vector3 StepFromCenter(
        Vector3 centerNormal,
        Vector3 referenceDirection,
        float bearingDeg,
        float arcMeters)
    {
        Vector3 center = centerNormal.normalized;
        Vector3 axisA =
            Vector3.ProjectOnPlane(referenceDirection, center).normalized;
        Vector3 axisB = Vector3.Cross(center, axisA);
        float bearing = bearingDeg * Mathf.Deg2Rad;
        Vector3 direction =
            (axisA * Mathf.Cos(bearing) + axisB * Mathf.Sin(bearing))
            .normalized;
        float angle = arcMeters / PlanetRadius;
        return (center * Mathf.Cos(angle) + direction * Mathf.Sin(angle))
            .normalized;
    }

    /// <summary>
    /// 床メッシュの輪郭を、中心から放射状にレイを飛ばして実測で辿る。
    ///
    /// 床は理想的な円ではなく多角形メッシュなので、経度・弧長の直線で
    /// 近似すると角の膨らみぶん内側に入り、柵の外側に歩ける床が残る。
    /// 中心からの方位ごとに実測するとその取りこぼしが出ない。
    /// </summary>
    /// <param name="floorName">輪郭を辿る地形メッシュの GameObject 名。</param>
    /// <param name="centerNormal">床の中心の法線。</param>
    /// <param name="referenceDirection">bearing 0 とする方向。</param>
    /// <param name="bearingCount">方位の分割数。</param>
    /// <param name="maxArc">中心から探す最大の弧長。</param>
    /// <summary>床の縁を1方位ぶん測った結果。</summary>
    public readonly struct BoundarySample
    {
        public BoundarySample(
            float bearingDeg,
            float edgeArc,
            Vector3 placementNormal,
            string outsideSurface)
        {
            BearingDeg = bearingDeg;
            EdgeArc = edgeArc;
            PlacementNormal = placementNormal;
            OutsideSurface = outsideSurface;
        }

        public float BearingDeg { get; }

        /// <summary>中心から床の縁までの弧長。</summary>
        public float EdgeArc { get; }

        /// <summary>柵などを置く位置（縁から inset だけ内側）。</summary>
        public Vector3 PlacementNormal { get; }

        /// <summary>縁のすぐ外側にある地形メッシュ名。階段の開口判定に使う。</summary>
        public string OutsideSurface { get; }
    }

    /// <param name="insetMeters">縁からどれだけ内側に入れるか。</param>
    public static List<BoundarySample> TraceFloorBoundary(
        string floorName,
        Vector3 centerNormal,
        Vector3 referenceDirection,
        int bearingCount,
        float maxArc,
        float insetMeters)
    {
        const float coarseStep = 0.25f;
        const float fineStep = 0.02f;

        float[] edgeArcs = new float[bearingCount];
        string[] outsideSurfaces = new string[bearingCount];

        for (int i = 0; i < bearingCount; i++)
        {
            float bearing = 360f * i / bearingCount;
            float lastOnFloor = -1f;

            for (float arc = coarseStep; arc <= maxArc; arc += coarseStep)
            {
                Vector3 probe = StepFromCenter(
                    centerNormal, referenceDirection, bearing, arc);
                if (!TrySampleTerrain(probe, out string surface, out float _))
                {
                    continue;
                }

                if (surface == floorName)
                {
                    lastOnFloor = arc;
                }
                else if (lastOnFloor > 0f && arc - lastOnFloor > 1.0f)
                {
                    // 床を出てしばらく戻ってこないので、そこが縁。
                    break;
                }
            }

            if (lastOnFloor <= 0f)
            {
                Debug.LogWarning(
                    $"[CasinoPlanetEnvironmentAreas] 方位 {bearing:F0} 度で {floorName} の縁を見つけられませんでした。");
                edgeArcs[i] = -1f;
                continue;
            }

            // 粗い刻みのままだと縁の位置が ±0.125m 量子化され、方位ごとに
            // ぎざぎざになる。そのまま PlacePath へ渡すと経路長が実長より
            // 1割ほど長く出て、柵が余分に入って重なる。ここで細かく詰める。
            for (float arc = lastOnFloor;
                 arc <= lastOnFloor + coarseStep;
                 arc += fineStep)
            {
                Vector3 probe = StepFromCenter(
                    centerNormal, referenceDirection, bearing, arc);
                if (TrySampleTerrain(probe, out string surface, out float _)
                    && surface == floorName)
                {
                    edgeArcs[i] = arc;
                }
            }

            if (edgeArcs[i] <= 0f)
            {
                edgeArcs[i] = lastOnFloor;
            }

            // 縁のすぐ外側を測っておく。階段の踏み面が出ていればそこは開口で、
            // 柵を回すと降りられなくなる。
            Vector3 outside = StepFromCenter(
                centerNormal, referenceDirection, bearing, edgeArcs[i] + 1.2f);
            TrySampleTerrain(outside, out string outsideSurface, out float _);
            outsideSurfaces[i] = outsideSurface;
        }

        // 残った測定ノイズを移動平均でならす。
        // ⚠️ 窓が狭いと、多角形の直線の辺で残ったぶれがジグザグとして積み上がり、
        // 経路長が実長より1割以上長く出て柵が余分に入る（八角形で実測 +10.2%、
        // 滑らかな楕円では +0.2% で済む）。1度刻みなので ±4 度ぶんならしても
        // 45度の実在する角は鈍らない。
        const int smoothingRadius = 4;
        float[] smoothed = new float[bearingCount];
        for (int i = 0; i < bearingCount; i++)
        {
            if (edgeArcs[i] < 0f)
            {
                smoothed[i] = -1f;
                continue;
            }

            float sum = 0f;
            int count = 0;
            for (int offset = -smoothingRadius;
                 offset <= smoothingRadius;
                 offset++)
            {
                int index = (i + offset + bearingCount) % bearingCount;
                if (edgeArcs[index] < 0f)
                {
                    continue;
                }

                sum += edgeArcs[index];
                count++;
            }

            smoothed[i] = count > 0 ? sum / count : edgeArcs[i];
        }

        List<BoundarySample> boundary = new List<BoundarySample>();
        for (int i = 0; i < bearingCount; i++)
        {
            if (smoothed[i] < 0f)
            {
                continue;
            }

            float bearing = 360f * i / bearingCount;
            float placementArc = Mathf.Max(0.5f, smoothed[i] - insetMeters);
            boundary.Add(
                new BoundarySample(
                    bearing,
                    smoothed[i],
                    StepFromCenter(
                        centerNormal,
                        referenceDirection,
                        bearing,
                        placementArc),
                    outsideSurfaces[i]));
        }

        return boundary;
    }

    /// <summary>指定した面が縁の外側にある方位が1つでもあるか。</summary>
    public static bool HasOpening(
        List<BoundarySample> boundary, params string[] openingSurfaces)
    {
        HashSet<string> openings = new HashSet<string>(openingSurfaces);
        for (int i = 0; i < boundary.Count; i++)
        {
            if (boundary[i].OutsideSurface != null
                && openings.Contains(boundary[i].OutsideSurface))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 法線の並びについて、地形の最も低い半径を返す。
    /// 柵のような長物は run 単位でこの値に合わせないと、多角形の床の
    /// たわみぶん（実測で最大 13cm）どこかが浮く。
    /// </summary>
    public static float LowestSurfaceRadius(
        IReadOnlyList<Vector3> normals, string expectedFloor)
    {
        float lowest = float.MaxValue;
        for (int i = 0; i < normals.Count; i++)
        {
            if (!TrySampleTerrain(
                    normals[i], out string surface, out float radius))
            {
                continue;
            }

            if (expectedFloor != null && surface != expectedFloor)
            {
                continue;
            }

            lowest = Mathf.Min(lowest, radius);
        }

        return lowest == float.MaxValue ? PlanetRadius : lowest;
    }

    /// <summary>
    /// 単体物を地形へ接地させて置く。実面から 5mm 沈める。
    /// </summary>
    /// <param name="markAsObstacle">
    /// NPC の障害物レイヤーへ載せるか。`SphericalPathfinder` は障害物を
    /// 半径 2.0m で潰すので、直径0.2m のボラードのような細い物を載せると
    /// 通路の幅を実体よりはるかに大きく食い潰す。細い装飾は false にする。
    /// </param>
    public static GameObject PlaceOnGround(
        Transform parent,
        string prefabName,
        Vector3 normal,
        float yaw,
        float scale = 1f,
        float heightOffset = 0f,
        bool markAsObstacle = true)
    {
        if (!TrySampleTerrain(normal, out string _, out float radius))
        {
            Debug.LogWarning(
                $"[CasinoPlanetEnvironmentAreas] 接地点が見つかりません: {prefabName}");
            radius = PlanetRadius;
        }

        GameObject instance = CasinoPlanetEnvironmentBuilder.Place(
            parent,
            prefabName,
            normal,
            radius - SinkMeters + heightOffset,
            yaw,
            scale);
        if (markAsObstacle)
        {
            MarkAsNpcObstacle(instance);
        }
        else
        {
            ForceDefaultLayer(instance);
        }

        return instance;
    }

    /// <summary>
    /// 障害物レイヤーから明示的に外す。
    ///
    /// ⚠️ 「何もしない」では駄目。プレハブ側がレイヤー16 になっていると
    /// インスタンスもそれを継承してしまい、階段口に置いたボラードが
    /// また門を塞ぐ。トリガーであっても `Physics.OverlapSphere` は既定で
    /// トリガーを拾うので、レイヤー自体を落とす必要がある。
    /// </summary>
    public static void ForceDefaultLayer(GameObject instance)
    {
        if (instance == null)
        {
            return;
        }

        Transform[] children =
            instance.GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < children.Length; i++)
        {
            children[i].gameObject.layer = 0;
        }
    }

    /// <summary>
    /// 平らな物を球面に置いたとき、外周が接平面からせり上がる量を返す。
    ///
    /// 半径 s の平板を半径 R の球に接するように置くと、外周は球面から
    /// おおよそ s²/(2R) だけ浮く。8m の発光リング（s=4.08）では 82mm、
    /// 4m の台座（s=2.08）でも 21mm あり、そのまま置くと下に空が透ける。
    /// **平らで大きい物は必ずこの量だけ余分に沈めること。**
    /// </summary>
    public static float SagittaDrop(float horizontalRadius, float sphereRadius)
    {
        if (sphereRadius <= 0f)
        {
            return 0f;
        }

        return horizontalRadius * horizontalRadius / (2f * sphereRadius);
    }

    /// <summary>
    /// NPC の障害物判定はレイヤー16（BuildObject）だけを見る。
    /// 実コライダーを持つのにレイヤー0 のままだと、NPC はグラフ上は
    /// 通れると判断して突っ込み、物理で止められて足踏みする。
    /// 置いた実体側でレイヤーを揃えて、その乖離を作らないようにする。
    /// </summary>
    public static void MarkAsNpcObstacle(GameObject instance)
    {
        if (instance == null)
        {
            return;
        }

        // 実体のあるコライダーを持たない物（発光ラインやホログラムなど）は
        // 障害物にしない。歩けるはずの場所を塞いでしまう。
        Collider[] colliders = instance.GetComponentsInChildren<Collider>(true);
        bool hasSolidCollider = false;
        for (int i = 0; i < colliders.Length; i++)
        {
            if (colliders[i] != null && !colliders[i].isTrigger)
            {
                hasSolidCollider = true;
                break;
            }
        }

        if (!hasSolidCollider)
        {
            return;
        }

        instance.layer = BuildObjectLayer;
        Transform[] children =
            instance.GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < children.Length; i++)
        {
            children[i].gameObject.layer = BuildObjectLayer;
        }
    }

    /// <summary>
    /// from の位置における接平面上で、to へ向かう単位ベクトルを返す。
    /// 看板やネオンを「どちらへ向けるか」を決めるのに使う。
    /// </summary>
    public static Vector3 TangentTowards(Vector3 fromNormal, Vector3 toNormal)
    {
        Vector3 from = fromNormal.normalized;
        Vector3 projected =
            Vector3.ProjectOnPlane(toNormal.normalized, from);
        return projected.sqrMagnitude < 1e-8f
            ? Vector3.ProjectOnPlane(Vector3.up, from).normalized
            : projected.normalized;
    }

    /// <summary>
    /// 縁の測定結果を、開口（階段など）で切った連続した run に分ける。
    /// </summary>
    private static List<List<BoundarySample>> SplitIntoRuns(
        List<BoundarySample> boundary, params string[] openingSurfaces)
    {
        List<List<BoundarySample>> runs = new List<List<BoundarySample>>();
        if (boundary.Count == 0)
        {
            return runs;
        }

        HashSet<string> openings = new HashSet<string>(openingSurfaces);
        bool[] isOpening = new bool[boundary.Count];
        int openingCount = 0;
        for (int i = 0; i < boundary.Count; i++)
        {
            isOpening[i] = boundary[i].OutsideSurface != null
                && openings.Contains(boundary[i].OutsideSurface);
            if (isOpening[i])
            {
                openingCount++;
            }
        }

        // 開口が無ければ全体で1本の閉じた run になる。
        if (openingCount == 0)
        {
            runs.Add(new List<BoundarySample>(boundary));
            return runs;
        }

        // 開口の直後から走査を始めて、閉じ側の切れ目をまたがないようにする。
        int start = 0;
        while (start < boundary.Count && !isOpening[start])
        {
            start++;
        }

        List<BoundarySample> current = null;
        for (int step = 0; step < boundary.Count; step++)
        {
            int index = (start + step) % boundary.Count;
            if (isOpening[index])
            {
                if (current != null && current.Count >= 2)
                {
                    runs.Add(current);
                }

                current = null;
                continue;
            }

            if (current == null)
            {
                current = new List<BoundarySample>();
            }

            current.Add(boundary[index]);
        }

        if (current != null && current.Count >= 2)
        {
            runs.Add(current);
        }

        return runs;
    }

    private static List<Vector3> ToNormals(List<BoundarySample> samples)
    {
        List<Vector3> normals = new List<Vector3>(samples.Count);
        for (int i = 0; i < samples.Count; i++)
        {
            normals.Add(samples[i].PlacementNormal);
        }

        return normals;
    }

    /// <summary>
    /// 経路を「実在する角」で分割する。
    ///
    /// ⚠️ 多角形の床では、角をまたいで 2m の直線部材を置くと far 端が
    /// `moduleLength · sin(θ/2)` だけ外へ振り出す（八角形の 45 度で 0.78m）。
    /// 内側へ寄せて逃げようとすると、今度は柵の外に歩ける帯が残って
    /// 落下防止の意味が無くなる。**角で切って面ごとに敷くのが唯一の解。**
    /// </summary>
    private static List<List<Vector3>> SplitAtCorners(
        List<Vector3> normals, float maxTurnDeg)
    {
        List<List<Vector3>> parts = new List<List<Vector3>>();
        if (normals.Count < 2)
        {
            return parts;
        }

        List<Vector3> current = new List<Vector3> { normals[0] };
        for (int i = 1; i < normals.Count; i++)
        {
            current.Add(normals[i]);
            if (i >= normals.Count - 1)
            {
                continue;
            }

            Vector3 incoming = Vector3.ProjectOnPlane(
                normals[i] - normals[i - 1], normals[i]);
            Vector3 outgoing = Vector3.ProjectOnPlane(
                normals[i + 1] - normals[i], normals[i]);
            if (incoming.sqrMagnitude < 1e-10f
                || outgoing.sqrMagnitude < 1e-10f)
            {
                continue;
            }

            if (Vector3.Angle(incoming, outgoing) > maxTurnDeg)
            {
                // 角の点は両方の面に属させて、継ぎ目に穴を作らない。
                parts.Add(current);
                current = new List<Vector3> { normals[i] };
            }
        }

        if (current.Count >= 2)
        {
            parts.Add(current);
        }

        return parts;
    }

    /// <summary>法線の並びの弧長を、指定した半径で測る。</summary>
    private static float PolylineLength(
        IReadOnlyList<Vector3> normals, float radius)
    {
        float total = 0f;
        for (int i = 1; i < normals.Count; i++)
        {
            total += radius * Mathf.Acos(
                Mathf.Clamp(
                    Vector3.Dot(normals[i - 1].normalized,
                        normals[i].normalized),
                    -1f,
                    1f));
        }

        return total;
    }

    /// <summary>
    /// 経路を間引く。開口の検出には1度刻みの精度が要るが、
    /// **その細かさのまま `PlacePath` へ渡してはいけない。**
    ///
    /// 放射状に測った縁は方位ごとに ±1cm 程度ぶれる。滑らかな楕円なら誤差は
    /// 経路長の 0.2% で済むが、**多角形の直線の辺ではぶれがジグザグとして積み上がり、
    /// 実長 58.2m の八角形が 64.2m（+10.2%）に化ける**。`PlacePath` は渡された
    /// 経路長で本数を決めるので、部材が4本多く入り、全継ぎ目が 0.28m 重なって
    /// 支柱と発光ラインが二重に見えた。
    /// </summary>
    private static List<Vector3> ToNormalsDecimated(
        List<BoundarySample> samples, int step)
    {
        List<Vector3> normals = new List<Vector3>();
        if (samples.Count == 0)
        {
            return normals;
        }

        for (int i = 0; i < samples.Count; i += Mathf.Max(1, step))
        {
            normals.Add(samples[i].PlacementNormal);
        }

        // 端は必ず残す。落とすと run が短くなって端に穴が空く。
        Vector3 last = samples[samples.Count - 1].PlacementNormal;
        if (normals.Count == 0
            || Vector3.Angle(normals[normals.Count - 1], last) > 0.01f)
        {
            normals.Add(last);
        }

        return normals;
    }

    // ─────────────────────────────────────────────────────────
    // 嵩上げプラットフォーム型エリアの共通ビルダー
    //
    // Card Deck / Roulette Ring / Eye Tower はいずれも
    // 「素地より高い楕円の床に、極方向から階段で上がる」構造なので同じ手順で組める。
    // Chinchiro Corner と Portal は逆に沈んでいるので別扱いにする。
    // ─────────────────────────────────────────────────────────

    /// <summary>嵩上げプラットフォーム型エリア1つぶんの設定。</summary>
    private sealed class PlatformAreaConfig
    {
        /// <summary>Environment 配下のコンテナ名。</summary>
        public string AreaName;

        /// <summary>縁を辿る地形メッシュの GameObject 名。</summary>
        public string FloorName;

        /// <summary>広場へ通じる道の地形メッシュ名。柵で入口を塞がないために使う。</summary>
        public string OpeningSurface = "Stairs";

        /// <summary>床の中心の弧長（極からの距離）。</summary>
        public float CenterArc;

        /// <summary>床の中心の経度。</summary>
        public float CenterLon;

        /// <summary>中心から縁を探す最大の弧長。</summary>
        public float MaxSearchArc = 30f;

        /// <summary>
        /// 柵を縁からどれだけ内側に立てるか。
        ///
        /// ⚠️ 床が多角形だと、角で 2m の直線部材が外へ張り出す。張り出し量は
        /// 曲がり角 θ に対して `2·sin(θ/2)` で、八角形（θ=45°）なら **0.77m** になる。
        /// 滑らかな楕円（Card Deck / Roulette Ring）は 0.30 で足りるが、
        /// 八角形の Eye Tower は 0.30 だと柵34本中19本が床からはみ出した。
        /// </summary>
        public float RailingInset = 0.30f;

        /// <summary>奥（方位180）の台座に立てるエリアのネオンサイン。null なら置かない。</summary>
        public string NeonPrefab;

        /// <summary>階段口の左右に置くホログラム。</summary>
        public string HologramPrefab;

        /// <summary>
        /// ネオン台座の左右に置く鉢植えの方位。もう1個は左右対称（360 − この値）へ置く。
        ///
        /// ⚠️ 0 と 180 は使えない。左右対称の相手が自分と同じ方位になり、2個が同じ場所へ重なる。
        /// </summary>
        public float PottedBearing = 168f;

        /// <summary>
        /// 鉢植えを柵からどれだけ内側に置くか。
        /// 縁ではなく柵の線から測るので、床の形が変わっても柵の外へは出ない。
        /// </summary>
        public float PottedInset = 5.5f;

        /// <summary>
        /// 周囲に並べる象徴オブジェクト。方位 55/100/145/220/265/310 に置く。空なら置かない。
        /// </summary>
        public string[] FeaturePrefabs;

        /// <summary>象徴オブジェクトを載せる土台。</summary>
        public string FeatureMountPrefab = "SM_Suit_Mount_Floor";

        /// <summary>
        /// 土台の天板高さ ＋ 象徴オブジェクトのピボット補正。
        /// `SM_Suit_Mount_Floor`(天板 0.2995) にスート(ピボット中心・半高 0.468) を
        /// 立てるなら 0.7675。`SM_Pedestal_Round_2m`(天板 0.2948) に足元ピボットの
        /// 物を載せるなら 0.2948。
        /// </summary>
        public float FeatureLift = 0.7675f;

        /// <summary>
        /// 象徴オブジェクトの**最後のサブメッシュ**（発光部）に差し替えるマテリアル。
        /// `FeaturePrefabs` と同じ長さにするか、1個だけ渡して全部に適用する。null なら差し替えない。
        ///
        /// ⚠️ クリスタルの既定 `mat_Env_Emissive` は琥珀色・強度2.5 で、
        /// 至近距離では白飛びして無特徴の白い柱に見える（Gate Plaza でも同じ対処をした）。
        /// </summary>
        public string[] FeatureEmissiveMaterials;

        /// <summary>
        /// 小さい床向けの間引いた編成にする。
        /// Card Deck（45×25m）で確定した25個編成は、Eye Tower（直径約20m）のような
        /// 小さい床には入らず、看板とベンチが 1.39m まで寄る。
        /// true にするとベンチ・鉢植え・境界ポール・中央リングを省き、
        /// 街灯と象徴オブジェクトの数も減らす。
        /// </summary>
        public bool Compact;
    }

    /// <summary>Card Deck（東 lon 0 / 弧長 43〜68 / 床 |v| ≒ 101.57 / 素地より 1.6m 高い）。</summary>
    [MenuItem("Tools/SpaceCasino/Casino Planet Environment/Build Area/4. CardDeck")]
    private static void BuildCardDeck()
    {
        BuildPlatformArea(
            new PlatformAreaConfig
            {
                AreaName = "CardDeck",
                FloorName = "CardDeck_Floor",
                CenterArc = 55f,
                CenterLon = 0f,
                NeonPrefab = "SM_Neon_CardDeck",
                HologramPrefab = "SM_Hologram_Card",
                FeaturePrefabs = new[]
                {
                    "SM_Suit_Spade",
                    "SM_Suit_Heart",
                    "SM_Suit_Diamond",
                    "SM_Suit_Club",
                    "SM_Suit_Coin",
                    "SM_Suit_Dice"
                },
                FeatureMountPrefab = "SM_Suit_Mount_Floor",
                FeatureLift = 0.2995f + 0.4680f
            });
    }

    // ─────────────────────────────────────────────────────────
    // 沈んだピット型エリアの共通ビルダー
    //
    // Chinchiro Corner と Portal は床が周囲より低い。落ちる危険が無いので
    // 転落防止柵は要らず、代わりに縁を**外側から**ロープ柵で縁取り、
    // 観戦用のベンチと街灯を縁の外（素地の側）に置く。
    // ─────────────────────────────────────────────────────────

    /// <summary>沈んだピット型エリア1つぶんの設定。</summary>
    private sealed class SunkenAreaConfig
    {
        public string AreaName;
        public string FloorName;
        public float CenterArc;
        public float CenterLon;
        public float MaxSearchArc = 30f;

        /// <summary>ピットの床がこの半径より低い箇所だけを「床」とみなす。</summary>
        public float FloorRadiusCeiling = 99.5f;

        public string NeonPrefab;

        /// <summary>
        /// ネオン台座を置く方位。既定は奥（階段の正面）。
        ///
        /// ⚠️ 通り抜けのピットでは 180 が使えない。Chinchiro Corner は北の
        /// <c>COL_Nav_Ramp_Chinchiro_In</c> と南の <c>COL_Nav_Ramp_Chinchiro_Out</c> で
        /// 両端が開いており、奥（180）へ置くと底縁半径 2.08m の台座が出口ランプの
        /// 正面を塞ぐ。
        /// </summary>
        public float NeonBearing = 180f;

        /// <summary>
        /// ネオン台座の中心からの弧長（半径100m 換算。床の上の実弧長ではない）。
        /// 0 以下なら「縁から 3.2m 内側」で決める既定の置き方をする。
        ///
        /// 値を入れるのは、縁ではなく別の物との間合いで位置が決まるときだけにすること。
        /// 縁で決まるなら 0 のままにして実測に任せる方が床の変更に強い。
        /// 入れた値も縁の内側へ丸めるので、床から張り出すことはない。
        /// </summary>
        public float NeonArc;

        public string HologramPrefab;
        public string[] FeaturePrefabs;
        public string FeatureMountPrefab = "SM_Pedestal_Round_2m";
        public float FeatureLift = 0.2948f;
        public string[] FeatureEmissiveMaterials;

        /// <summary>
        /// 床の中央に置く物。既定の発光リングは卓の設置範囲を示すためのもので、
        /// 平らなので球面のサジッタ補正を掛ける。別の物を置くときは
        /// <see cref="CenterIsFlatRing"/> を false にして普通に接地させる。
        /// null なら何も置かない。
        /// </summary>
        public string CenterPrefab = "SM_Line_Ring_8m";

        public bool CenterIsFlatRing = true;

        /// <summary>小さいピット向けに象徴オブジェクトとベンチを減らす。</summary>
        public bool Compact;
    }

    /// <summary>Chinchiro Corner（南 lon −90 / 弧長 44〜68 / 床 |v| ≒ 98.99 / 素地より 1.0m 低い）。</summary>
    [MenuItem("Tools/SpaceCasino/Casino Planet Environment/Build Area/6. ChinchiroCorner")]
    private static void BuildChinchiroCorner()
    {
        BuildSunkenArea(
            new SunkenAreaConfig
            {
                AreaName = "ChinchiroCorner",
                FloorName = "ChinchiroCorner_Floor",
                CenterArc = 56f,
                CenterLon = -90f,
                NeonPrefab = "SM_Neon_Chinchiro",

                // ネオン台座は西端へ。奥（方位180）は南の出口ランプの正面なので置けず、
                // 中央は発光リングの内側で、卓の同心円（中央1台＋外周6台）の主卓が座る。
                // 斜め（方位 ±135 付近）は既存の SM_Pedestal_Round_2m と重なる。
                // 東西だけが端まで 22m あって空いており、そのうち西を選んだ。
                // 弧長 11.1111（半径100m 換算。床 |v|≒99 の上では 11.00m）は、
                // 外周卓（中心から 5.50m・奥行き 1.85m）の縁から 2.49m 空く値。
                // 卓の側で決まる間合いなので縁からの内寄せでは書けない。
                NeonBearing = 270f,
                NeonArc = 11.1111f,

                HologramPrefab = "SM_Hologram_Dice",
                FeaturePrefabs = new[]
                {
                    "SM_Crystal_M",
                    "SM_CrystalCluster_M",
                    "SM_Crystal_M",
                    "SM_CrystalCluster_M",
                    "SM_Crystal_M",
                    "SM_CrystalCluster_M"
                },
                FeatureEmissiveMaterials = new[]
                {
                    "Assets/Models/PlanetCasino/Materials/Scatter/mat_Scatter_Crystal_Red.mat",
                    "Assets/Models/PlanetCasino/Materials/Scatter/mat_Scatter_Crystal_Purple.mat"
                }
            });
    }

    /// <summary>Portal（南の外周 lon −95〜−85 / 弧長 92〜109 / 床 |v| ≒ 99.00）。</summary>
    [MenuItem("Tools/SpaceCasino/Casino Planet Environment/Build Area/8. Portal")]
    private static void BuildPortal()
    {
        BuildSunkenArea(
            new SunkenAreaConfig
            {
                AreaName = "Portal",
                FloorName = "Portal_Base",
                CenterArc = 100f,
                CenterLon = -90f,
                MaxSearchArc = 14f,
                FloorRadiusCeiling = 99.5f,
                NeonPrefab = "SM_Neon_Portal",
                HologramPrefab = "SM_Hologram_Portal",

                // 中央はポータル装置そのもの（8.08m）。発光リングは置かない。
                CenterPrefab = "SM_Portal_Device",
                CenterIsFlatRing = false,

                FeaturePrefabs = new[]
                {
                    "SM_Crystal_M",
                    "SM_CrystalCluster_M",
                    "SM_Crystal_M",
                    "SM_CrystalCluster_M"
                },
                FeatureEmissiveMaterials = new[]
                {
                    "Assets/Models/PlanetCasino/Materials/Scatter/mat_Scatter_Crystal_Purple.mat",
                    "Assets/Models/PlanetCasino/Materials/Scatter/mat_Scatter_Crystal_Blue.mat"
                },

                // 14.7×17m しかないので間引く。
                Compact = true
            });
    }

    private static void BuildSunkenArea(SunkenAreaConfig config)
    {
        string areaName = config.AreaName;
        CasinoPlanetEnvironmentBuilder.ClearArea(areaName);
        Transform area = CasinoPlanetEnvironmentBuilder.GetAreaRoot(areaName);

        Vector3 center = CasinoPlanetEnvironmentBuilder.NormalFromArc(
            config.CenterArc, config.CenterLon);
        Vector3 reference = CasinoPlanetEnvironmentBuilder.NormalFromArc(
            Mathf.Max(1f, config.CenterArc - 25f), config.CenterLon);

        // ⚠️ ピットの床メッシュには「縁の立ち上がり（|v| ≒ 100.18）」も含まれる。
        // メッシュ名だけで縁を辿ると、実際に歩ける低い床ではなく縁の天端を拾う。
        // 半径の上限で低い部分だけを床とみなす。
        List<BoundarySample> boundary = TracePitBoundary(
            config.FloorName,
            config.FloorRadiusCeiling,
            center,
            reference,
            360,
            config.MaxSearchArc);
        if (boundary.Count == 0)
        {
            Debug.LogError(
                $"[CasinoPlanetEnvironmentAreas] {areaName} の縁を取得できませんでした。");
            return;
        }

        int ropeCount = BuildPitRope(area, boundary);
        int propCount =
            BuildSunkenProps(area, boundary, center, reference, config);

        Debug.Log(
            $"[CasinoPlanetEnvironmentAreas] {areaName}: 縁 {boundary.Count} 点 / "
            + $"ロープ柵 {ropeCount} 個 / 装飾 {propCount} 個 / "
            + $"合計 {area.childCount} 個");
    }

    /// <summary>Eye Tower Base（北西 lon 135 / 弧長 56〜80 / 床 |v| ≒ 104.49 / 素地より 4.5m 高い）。</summary>
    [MenuItem("Tools/SpaceCasino/Casino Planet Environment/Build Area/7. EyeTower")]
    private static void BuildEyeTower()
    {
        BuildPlatformArea(
            new PlatformAreaConfig
            {
                AreaName = "EyeTower",
                FloorName = "EyeTower_Base",
                CenterArc = 68f,
                CenterLon = 135f,

                // 監視塔にはエリア専用のネオンが用意されていないので置かない。
                NeonPrefab = null,
                HologramPrefab = "SM_Hologram_Eye",
                FeaturePrefabs = new[]
                {
                    "SM_Crystal_L",
                    "SM_Crystal_L",
                    "SM_Crystal_L",
                    "SM_Crystal_L",
                    "SM_Crystal_L",
                    "SM_Crystal_L"
                },
                FeatureMountPrefab = "SM_Pedestal_Round_2m",
                FeatureLift = 0.2948f,

                // 監視塔なので血赤で統一する。
                // ⚠️ `mat_Regime_BloodGlow` はモニュメント用で強度3.0・金スペキュラ・
                // リム0.6 なので、面の多いクリスタルに載せると淡いサーモンに白飛びする
                // （実測: 彩度 0.339 対 Roulette の 0.546）。散布用と同じ調律の
                // 専用マテリアルを使う。
                FeatureEmissiveMaterials = new[]
                {
                    "Assets/Models/PlanetCasino/Materials/Scatter/mat_Scatter_Crystal_Red.mat"
                },

                // 角で run を切るようにしたので大きな内寄せは不要。角の継ぎ目で
                // 台座が 14cm はみ出すぶんだけ 0.30 から足してある。
                RailingInset = 0.42f,

                // 直径約20mの小さい床なので間引いた編成にする。
                Compact = true
            });
    }

    private static void BuildPlatformArea(PlatformAreaConfig config)
    {
        string areaName = config.AreaName;
        string floorName = config.FloorName;
        CasinoPlanetEnvironmentBuilder.ClearArea(areaName);
        Transform area = CasinoPlanetEnvironmentBuilder.GetAreaRoot(areaName);

        Vector3 center = CasinoPlanetEnvironmentBuilder.NormalFromArc(
            config.CenterArc, config.CenterLon);

        // bearing 0 を極方向にする。階段は必ず極側に付いている。
        Vector3 reference = CasinoPlanetEnvironmentBuilder.NormalFromArc(
            Mathf.Max(1f, config.CenterArc - 25f), config.CenterLon);

        // 縁を実測で辿る。0.6m 内側だと柵の外に歩ける床が残って見えるので
        // 0.3m まで寄せる（プレイヤーの半径 0.71m では入れない幅）。
        // 方位は1度刻み。2度刻みだと階段の開口の端が最大0.28m ずれて、
        // 柵の無い帯が門の肩に残る。
        List<BoundarySample> boundary = TraceFloorBoundary(
            floorName,
            center,
            reference,
            360,
            config.MaxSearchArc,
            config.RailingInset);
        if (boundary.Count == 0)
        {
            Debug.LogError(
                $"[CasinoPlanetEnvironmentAreas] {areaName} の縁を取得できませんでした。");
            return;
        }

        int railingCount = 0;
        // 開口が1つでもあれば、run が1本でも閉じた経路にしてはいけない。
        // 閉じると広場へ通じる道を塞ぐ。
        bool hasOpening = HasOpening(boundary, config.OpeningSurface);
        List<List<BoundarySample>> runs =
            SplitIntoRuns(boundary, config.OpeningSurface);
        for (int i = 0; i < runs.Count; i++)
        {
            // 5度おきに間引いて渡す。1度刻みのままだと多角形の辺でジグザグが
            // 積み上がり、経路長が1割膨らんで部材が余分に入る。
            List<Vector3> normals = ToNormalsDecimated(runs[i], 5);

            // 長物は run 単位で「経路上の地形の最低半径 − 5mm」に置く。
            // 一定半径で置くと多角形の床のたわみぶんどこかが浮く。
            float radius =
                LowestSurfaceRadius(normals, floorName) - SinkMeters;

            // 実在する角で切り、面ごとに敷く。角をまたぐと部材の far 端が
            // 外へ振り出して床から落ちる（八角形の Eye Tower で実測 1.01m）。
            List<List<Vector3>> faces = SplitAtCorners(normals, 18f);
            bool[] faceHasRailing = new bool[faces.Count];
            for (int f = 0; f < faces.Count; f++)
            {
                List<Vector3> face = faces[f];
                float faceLength = PolylineLength(face, radius);
                if (faceLength < 1.2f)
                {
                    // 部材1本ぶんも無い面には敷かない。継ぎ目の支柱で埋める。
                    continue;
                }

                // 転落防止柵なので端数を捨ててはいけない。既定のままだと経路の端に
                // 1.5m の穴が空き、そこから 1.6m 下へ落ちられてしまう。
                // ただし端数を間隔へ配ると継ぎ目で支柱が食い込むので、継ぎ目は部材の
                // 寸法そのもので決め、端数は面の部材を同率で伸縮させて吸収する。
                List<GameObject> placed =
                    CasinoPlanetEnvironmentBuilder.PlaceModules(
                        area,
                        CasinoPlanetEnvironmentBuilder.PlanModuleRun(
                            faceLength, "SM_Railing_Straight_2m", 2f),
                        face,
                        radius,
                        false);
                for (int r = 0; r < placed.Count; r++)
                {
                    MarkAsNpcObstacle(placed[r]);
                }

                faceHasRailing[f] = placed.Count > 0;
                railingCount += placed.Count;
            }

            // 角と run の両端は支柱で仕舞う。角の点は隣り合う面が共有しているので、
            // 各面の始点に1本ずつ立てれば単独の支柱どうしは重複しない。
            // ⚠️ ただし柵の部材は始端に支柱を内蔵している。部材を敷いた面の始点にも
            // 立てると、そこだけ支柱が 0.06m 差で2本重なる（実測20箇所）。
            // 支柱で埋めるのは部材が1本も入らなかった面の始点だけでよい。
            for (int f = 0; f < faces.Count; f++)
            {
                if (faceHasRailing[f]) continue;
                PlaceOnGround(area, "SM_Railing_Post", faces[f][0], 0f);
            }

            // run の終端は、最後の部材の far 端に支柱が無いので必ず立てる。
            if (faces.Count > 0)
            {
                List<Vector3> lastFace = faces[faces.Count - 1];
                PlaceOnGround(
                    area,
                    "SM_Railing_Post",
                    lastFace[lastFace.Count - 1],
                    0f);
            }
        }

        int propCount =
            BuildPlatformProps(area, boundary, center, reference, config);

        Debug.Log(
            $"[CasinoPlanetEnvironmentAreas] {areaName}: 縁 {boundary.Count} 点 / "
            + $"run {runs.Count} 本 / 柵 {railingCount} 個 / 装飾 {propCount} 個 / "
            + $"合計 {area.childCount} 個");
    }

    /// <summary>
    /// 沈んだピットの「歩ける床」の輪郭を辿る。床メッシュ名が一致し、かつ
    /// 半径が上限より低い箇所だけを床とみなす（縁の立ち上がりを除くため）。
    /// </summary>
    private static List<BoundarySample> TracePitBoundary(
        string floorName,
        float radiusCeiling,
        Vector3 centerNormal,
        Vector3 referenceDirection,
        int bearingCount,
        float maxArc)
    {
        const float step = 0.10f;
        List<BoundarySample> boundary = new List<BoundarySample>();
        float[] edgeArcs = new float[bearingCount];
        string[] outsides = new string[bearingCount];

        for (int i = 0; i < bearingCount; i++)
        {
            float bearing = 360f * i / bearingCount;
            float last = -1f;
            for (float arc = step; arc <= maxArc; arc += step)
            {
                Vector3 probe = StepFromCenter(
                    centerNormal, referenceDirection, bearing, arc);
                if (!TrySampleTerrain(
                        probe, out string surface, out float radius))
                {
                    continue;
                }

                if (surface == floorName && radius <= radiusCeiling)
                {
                    last = arc;
                }
                else if (last > 0f && arc - last > 0.8f)
                {
                    break;
                }
            }

            edgeArcs[i] = last;
            if (last <= 0f)
            {
                continue;
            }

            Vector3 outside = StepFromCenter(
                centerNormal, referenceDirection, bearing, last + 1.6f);
            TrySampleTerrain(outside, out string outsideSurface, out float _);
            outsides[i] = outsideSurface;
        }

        // ノイズをならす（多角形のジグザグ対策は嵩上げ型と同じ理由）。
        const int smoothingRadius = 4;
        for (int i = 0; i < bearingCount; i++)
        {
            if (edgeArcs[i] < 0f)
            {
                continue;
            }

            float sum = 0f;
            int count = 0;
            for (int offset = -smoothingRadius;
                 offset <= smoothingRadius;
                 offset++)
            {
                int index = (i + offset + bearingCount) % bearingCount;
                if (edgeArcs[index] < 0f)
                {
                    continue;
                }

                sum += edgeArcs[index];
                count++;
            }

            float smoothed = count > 0 ? sum / count : edgeArcs[i];
            float bearing = 360f * i / bearingCount;

            // ロープ柵はピットの**外側**（縁から 0.8m 外）に立てる。
            boundary.Add(
                new BoundarySample(
                    bearing,
                    smoothed,
                    StepFromCenter(
                        centerNormal,
                        referenceDirection,
                        bearing,
                        smoothed + 0.8f),
                    outsides[i]));
        }

        return boundary;
    }

    /// <summary>
    /// ピットの縁にボラード列を回す。階段の開口は空ける。
    ///
    /// ⚠️ 連結バーのある `SM_BoundaryPole_Bar_2m` を `PlacePath` で敷いてはいけない。
    /// ピットの縁は「低い床 → 立ち上がり → 素地」と段差があるのに、`PlacePath` は
    /// run 全体を1つの半径で置くため、run の最低半径（＝ピット床 98.99）に合わせると
    /// 縁（100.18）に乗る部材が **1.31m 埋没**する。
    /// 段差のある面では、1本ずつその場で接地させること。
    /// </summary>
    private static int BuildPitRope(
        Transform area, List<BoundarySample> boundary)
    {
        const float spacingMeters = 3.0f;
        int count = 0;
        List<List<BoundarySample>> runs = SplitIntoRuns(boundary, "Stairs");

        for (int i = 0; i < runs.Count; i++)
        {
            List<BoundarySample> run = runs[i];
            float travelled = spacingMeters;
            Vector3 previous = run[0].PlacementNormal;

            for (int j = 0; j < run.Count; j++)
            {
                Vector3 normal = run[j].PlacementNormal;
                travelled += PlanetRadius * Mathf.Acos(
                    Mathf.Clamp(Vector3.Dot(previous, normal), -1f, 1f));
                previous = normal;
                if (travelled < spacingMeters && j != run.Count - 1)
                {
                    continue;
                }

                travelled = 0f;

                // ⚠️ 障害物には載せない。直径0.2m のボラードを半径2.0m で潰すと
                // ピットの周りを NPC が一周できなくなる。
                if (PlaceOnGround(
                        area,
                        "SM_BoundaryPole_Plain",
                        normal,
                        CasinoPlanetEnvironmentBuilder.YawForForward(
                            normal, TangentTowards(normal, run[0].PlacementNormal)),
                        markAsObstacle: false) != null)
                {
                    count++;
                }
            }
        }

        return count;
    }

    /// <summary>指定した方位における床の縁までの弧長を、実測結果から引く。</summary>
    private static float EdgeArcAt(
        List<BoundarySample> boundary, float bearingDeg)
    {
        float best = 0f;
        float bestDelta = float.MaxValue;
        for (int i = 0; i < boundary.Count; i++)
        {
            float delta = Mathf.Abs(
                Mathf.DeltaAngle(boundary[i].BearingDeg, bearingDeg));
            if (delta < bestDelta)
            {
                bestDelta = delta;
                best = boundary[i].EdgeArc;
            }
        }

        return best;
    }

    /// <summary>
    /// 沈んだピット型エリアの装飾。ピットの中は将来の卓のため中央を空け、
    /// 観戦用のベンチと街灯は縁の**外**（素地の側）に置く。
    /// </summary>
    private static int BuildSunkenProps(
        Transform area,
        List<BoundarySample> boundary,
        Vector3 center,
        Vector3 reference,
        SunkenAreaConfig config)
    {
        const float pedestal4mTop = 0.3796f;
        const float pedestal4mBottomRadius = 2.0794f;
        const float emitterMount = 0.35f;
        const float ringMeshBottom = 0.0829f;
        const float ringOuterRadius = 4.0f;
        int count = 0;

        // ピットの内側へ（縁から inset だけ内側）
        System.Func<float, float, float> inArc =
            (bearing, inset) => Mathf.Max(
                3f, EdgeArcAt(boundary, bearing) - inset);

        // ピットの外側へ（縁から outset だけ外側）
        System.Func<float, float, float> outArc =
            (bearing, outset) => EdgeArcAt(boundary, bearing) + outset;

        // ── ピット中央（既定は卓の設置範囲を示す発光リング）──
        if (!string.IsNullOrEmpty(config.CenterPrefab)
            && TrySampleTerrain(center, out string _, out float centerRadius))
        {
            float lift = config.CenterIsFlatRing
                ? ringMeshBottom - SagittaDrop(ringOuterRadius, centerRadius)
                : 0f;
            GameObject centerPiece = CasinoPlanetEnvironmentBuilder.Place(
                area,
                config.CenterPrefab,
                center,
                centerRadius + lift - SinkMeters,
                CasinoPlanetEnvironmentBuilder.YawForForward(
                    center, TangentTowards(center, reference)));
            if (centerPiece != null)
            {
                if (!config.CenterIsFlatRing)
                {
                    MarkAsNpcObstacle(centerPiece);
                }

                count++;
            }
        }

        // ── エリアのネオンサイン（既定は奥＝階段の正面）──
        // NeonArc が入っているときだけ絶対弧長で置く。縁の内側へは必ず丸める。
        float neonArc = config.NeonArc > 0f
            ? Mathf.Min(config.NeonArc, inArc(config.NeonBearing, 3.2f))
            : inArc(config.NeonBearing, 3.2f);
        Vector3 neonNormal =
            StepFromCenter(center, reference, config.NeonBearing, neonArc);
        if (!string.IsNullOrEmpty(config.NeonPrefab)
            && TrySampleTerrain(neonNormal, out string _, out float neonGround))
        {
            float yaw = CasinoPlanetEnvironmentBuilder.YawForForward(
                neonNormal, TangentTowards(neonNormal, center));
            float pedestalRadius = neonGround
                - SagittaDrop(pedestal4mBottomRadius, neonGround)
                - SinkMeters;
            GameObject pedestal = CasinoPlanetEnvironmentBuilder.Place(
                area, "SM_Pedestal_Round_4m", neonNormal, pedestalRadius, yaw);
            if (pedestal != null)
            {
                MarkAsNpcObstacle(pedestal);
                count++;
            }

            if (CasinoPlanetEnvironmentBuilder.Place(
                    area, config.NeonPrefab, neonNormal,
                    pedestalRadius + pedestal4mTop, yaw) != null)
            {
                count++;
            }
        }

        Vector3 stairMouth =
            StepFromCenter(center, reference, 0f, inArc(0f, 1.5f));

        // ── 階段を降りた正面にエリア看板 ──
        // 小さいピットでは方位45 だとホログラム（方位32）と 0.96m まで寄るので横へ振る。
        float signBearing = config.Compact ? 90f : 45f;
        Vector3 signNormal = StepFromCenter(
            center, reference, signBearing, inArc(signBearing, 2.4f));
        if (PlaceOnGround(
                area,
                "SM_Sign_Area_S",
                signNormal,
                CasinoPlanetEnvironmentBuilder.YawForForward(
                    signNormal, TangentTowards(signNormal, stairMouth))) != null)
        {
            count++;
        }

        // ── 象徴オブジェクトをピットの内周へ ──
        float[] featureBearings = config.Compact
            ? new[] { 70f, 145f, 215f, 290f }
            : new[] { 55f, 100f, 145f, 220f, 265f, 310f };
        int featureCount = config.FeaturePrefabs == null
            ? 0
            : Mathf.Min(config.FeaturePrefabs.Length, featureBearings.Length);
        for (int i = 0; i < featureCount; i++)
        {
            Vector3 normal = StepFromCenter(
                center, reference, featureBearings[i],
                inArc(featureBearings[i], 2.6f));
            if (!TrySampleTerrain(normal, out string _, out float ground))
            {
                continue;
            }

            float yaw = CasinoPlanetEnvironmentBuilder.YawForForward(
                normal, TangentTowards(normal, center));
            GameObject mount = CasinoPlanetEnvironmentBuilder.Place(
                area, config.FeatureMountPrefab, normal,
                ground - SinkMeters, yaw);
            if (mount != null)
            {
                MarkAsNpcObstacle(mount);
                count++;
            }

            GameObject feature = CasinoPlanetEnvironmentBuilder.Place(
                area, config.FeaturePrefabs[i], normal,
                ground - SinkMeters + config.FeatureLift, yaw);
            if (feature != null)
            {
                ApplyEmissiveOverrideSunken(feature, config, i);
                count++;
            }
        }

        // ── 階段口を挟んでホログラム（ピットの中）──
        float[] hologramBearings = { 32f, 328f };
        for (int i = 0; i < hologramBearings.Length; i++)
        {
            Vector3 normal = StepFromCenter(
                center, reference, hologramBearings[i],
                inArc(hologramBearings[i], 2.4f));
            if (!TrySampleTerrain(normal, out string _, out float ground))
            {
                continue;
            }

            float yaw = CasinoPlanetEnvironmentBuilder.YawForForward(
                normal, TangentTowards(normal, stairMouth));
            GameObject emitter = CasinoPlanetEnvironmentBuilder.Place(
                area, "SM_Hologram_Emitter_Base", normal,
                ground - SinkMeters, yaw);
            if (emitter != null)
            {
                Collider[] colliders =
                    emitter.GetComponentsInChildren<Collider>(true);
                for (int c = 0; c < colliders.Length; c++)
                {
                    colliders[c].isTrigger = true;
                }

                // トリガーでも OverlapSphere は既定で拾うので、レイヤーも落とす。
                ForceDefaultLayer(emitter);
                count++;
            }

            if (CasinoPlanetEnvironmentBuilder.Place(
                    area, config.HologramPrefab, normal,
                    ground - SinkMeters + emitterMount, yaw) != null)
            {
                count++;
            }
        }

        // ── 観戦ベンチはピットの外の素地に置いて中を向かせる ──
        float[] benchBearings = config.Compact
            ? new[] { 110f, 250f }
            : new[] { 65f, 115f, 245f, 295f };
        for (int i = 0; i < benchBearings.Length; i++)
        {
            Vector3 normal = StepFromCenter(
                center, reference, benchBearings[i],
                outArc(benchBearings[i], 2.8f));
            if (!TrySampleTerrain(normal, out string surface, out float _)
                || surface == config.FloorName)
            {
                continue;
            }

            float yaw = CasinoPlanetEnvironmentBuilder.YawForForward(
                normal, TangentTowards(normal, center));
            if (PlaceOnGround(
                    area,
                    i % 2 == 0 ? "SM_Bench_Back" : "SM_Bench_NoBack",
                    normal,
                    yaw) != null)
            {
                count++;
            }
        }

        // ── 街灯もピットの外へ ──
        float[] lampBearings = { 25f, 90f, 155f, 205f, 270f, 335f };
        for (int i = 0; i < lampBearings.Length; i++)
        {
            Vector3 normal = StepFromCenter(
                center, reference, lampBearings[i],
                outArc(lampBearings[i], 1.9f));
            if (!TrySampleTerrain(normal, out string surface, out float _)
                || surface == config.FloorName)
            {
                continue;
            }

            float yaw = CasinoPlanetEnvironmentBuilder.YawForForward(
                normal, TangentTowards(normal, center));
            GameObject lamp =
                PlaceOnGround(area, "SM_Lamp_Casino_A", normal, yaw);
            if (lamp != null)
            {
                AttachLampLight(lamp, "FX_Light_Casino_A", 12f);
                count++;
            }
        }

        return count;
    }

    private static void ApplyEmissiveOverrideSunken(
        GameObject instance, SunkenAreaConfig config, int index)
    {
        string[] overrides = config.FeatureEmissiveMaterials;
        if (instance == null || overrides == null || overrides.Length == 0)
        {
            return;
        }

        string path = overrides[index % overrides.Length];
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null
            || !instance.TryGetComponent(out MeshRenderer renderer))
        {
            return;
        }

        Material[] materials = renderer.sharedMaterials;
        if (materials.Length == 0)
        {
            return;
        }

        materials[materials.Length - 1] = material;
        renderer.sharedMaterials = materials;
    }

    /// <summary>象徴オブジェクトの発光サブメッシュのマテリアルを差し替える。</summary>
    private static void ApplyEmissiveOverride(
        GameObject instance, PlatformAreaConfig config, int index)
    {
        string[] overrides = config.FeatureEmissiveMaterials;
        if (instance == null || overrides == null || overrides.Length == 0)
        {
            return;
        }

        string path = overrides[Mathf.Min(index, overrides.Length - 1)];
        if (string.IsNullOrEmpty(path))
        {
            return;
        }

        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            Debug.LogError(
                $"[CasinoPlanetEnvironmentAreas] マテリアルが見つかりません: {path}");
            return;
        }

        if (!instance.TryGetComponent(out MeshRenderer renderer))
        {
            return;
        }

        Material[] materials = renderer.sharedMaterials;
        if (materials.Length == 0)
        {
            return;
        }

        materials[materials.Length - 1] = material;
        renderer.sharedMaterials = materials;
    }

    /// <summary>街灯の灯体に実光源を足す。既存エリアと同じ設定に揃える。</summary>
    private static void AttachLampLight(
        GameObject lamp, string mountName, float range)
    {
        if (lamp == null)
        {
            return;
        }

        // 可視ビームは実光源とは別物なので、Light の有無にかかわらず必ず付ける。
        CasinoPlanetLampBeam.AttachBeams(lamp);

        Transform mount = lamp.transform.Find(mountName);
        if (mount == null || mount.TryGetComponent<Light>(out Light _))
        {
            return;
        }

        Light light = mount.gameObject.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = new Color(1.000f, 0.710f, 0.353f);
        light.intensity = 3.0f;
        light.range = range;
        light.shadows = LightShadows.None;
    }

    /// <summary>
    /// プラットフォーム型エリアの卓以外の装飾を置く。床の中央は将来の卓のため空ける。
    ///
    /// 方位の割り当ては CardDeck で3周のレビューを経て確定した値。
    /// **短軸（方位0/180 側）は中心から 12.5m しかなく、同じ角度差でも実距離が
    /// 長軸の半分になる。奥に物を詰めると必ず衝突する**ので、この配分を崩さないこと。
    /// </summary>
    private static int BuildPlatformProps(
        Transform area,
        List<BoundarySample> boundary,
        Vector3 center,
        Vector3 reference,
        PlatformAreaConfig config)
    {
        // ⚠️ bounds.max.y は金縁リングの天端。物を載せる平坦な天板はその下。
        const float pedestal4mTop = 0.3796f;
        const float emitterMount = 0.35f;

        // スート記号はピボットが板の中心（min.y = −0.468）。
        // ⚠️ SM_Suit_Mount_Floor は中空リングではなく、y=0.2995 に蓋のある実体の鉢。
        // 記号の半幅 0.468 は鉢の内径 0.303 より大きいので、床の高さに置くと
        // 内壁を貫いて 0.30m 埋没する。**天板の上に載せること。**
        const float suitMountTop = 0.2995f;
        const float suitHalfHeight = 0.4680f;

        // SM_Line_Ring_8m はメッシュ全体がピボットより下（−0.083〜−0.047）にある。
        const float ringMeshBottom = 0.0829f;
        const float ringOuterRadius = 4.0f;

        // SM_Pedestal_Round_4m の底縁の水平半径。
        const float pedestal4mBottomRadius = 2.0794f;

        int count = 0;

        // ⚠️ 弧長を固定値で書いてはいけない。プラットフォームの大きさはエリアごとに違い、
        // Eye Tower は短い方向で中心から 7.7m しかない。CardDeck 基準の固定値
        // （看板10.5 / ホログラム11.0 / ネオン9.5）をそのまま使うと縁を越えて
        // 床の外へ張り出す（実測で頂点121個が床外）。**必ず実測した縁から引くこと。**
        // ⚠️ 装飾の余白は「床の縁」ではなく「柵の線」から測ること。
        // 縁基準のまま RailingInset だけ 0.30 → 1.15 に上げると、柵が内側へ寄った
        // ぶん装飾が柵に食い込む（Eye Tower で看板・街灯・ホログラム計9個が貫通した）。
        // 下の (clearance - 0.30) は「柵からの距離」で、Card Deck / Roulette Ring で
        // 実証済みの見え方をそのまま再現する。
        System.Func<float, float, float, float> arcAt =
            (bearing, desired, clearance) => Mathf.Max(
                3f,
                Mathf.Min(
                    desired,
                    EdgeArcAt(boundary, bearing)
                        - config.RailingInset
                        - (clearance - 0.30f)));

        // 縁ではなく柵の線から内側へ measure する版（上限なし）。
        System.Func<float, float, float> railArc =
            (bearing, clearance) => Mathf.Max(
                3f,
                EdgeArcAt(boundary, bearing)
                    - config.RailingInset
                    - (clearance - 0.30f));

        // ── 中央の発光リング（卓の設置範囲を示す）──
        float smallestEdgeArc = float.MaxValue;
        for (int i = 0; i < boundary.Count; i++)
        {
            smallestEdgeArc = Mathf.Min(smallestEdgeArc, boundary[i].EdgeArc);
        }

        // リングの半径は 4.08m。床がそれより狭い方向を持つなら置かない。
        if (!config.Compact
            && smallestEdgeArc > 5.0f
            && TrySampleTerrain(center, out string _, out float centerRadius))
        {
            // ⚠️ メッシュのオフセットを打ち消すだけでは 82mm 浮く。リングは平らなので
            // 球面のサジッタぶん余分に沈めないと、下から空が透けて見える。
            float ringLift = ringMeshBottom
                - SagittaDrop(ringOuterRadius, centerRadius);
            if (CasinoPlanetEnvironmentBuilder.Place(
                    area, "SM_Line_Ring_8m", center,
                    centerRadius + ringLift - SinkMeters, 0f) != null)
            {
                count++;
            }
        }

        // ── 奥（階段の正面）にエリアのネオンサイン ──
        // 台座の底縁半径 2.08m ぶんの余白を必ず残す。
        Vector3 neonNormal = StepFromCenter(
            center, reference, 180f, arcAt(180f, 9.5f, 2.6f));
        if (!string.IsNullOrEmpty(config.NeonPrefab)
            && TrySampleTerrain(neonNormal, out string _, out float neonGround))
        {
            float yaw = CasinoPlanetEnvironmentBuilder.YawForForward(
                neonNormal, TangentTowards(neonNormal, center));

            // 台座も平らな円盤なので、外縁のサジッタ（21mm）ぶん余分に沈める。
            float pedestalRadius = neonGround
                - SagittaDrop(pedestal4mBottomRadius, neonGround)
                - SinkMeters;
            GameObject pedestal = CasinoPlanetEnvironmentBuilder.Place(
                area, "SM_Pedestal_Round_4m", neonNormal, pedestalRadius, yaw);
            if (pedestal != null)
            {
                MarkAsNpcObstacle(pedestal);
                count++;
            }

            GameObject neon = CasinoPlanetEnvironmentBuilder.Place(
                area, config.NeonPrefab, neonNormal,
                pedestalRadius + pedestal4mTop, yaw);
            if (neon != null)
            {
                MarkAsNpcObstacle(neon);
                count++;
            }
        }

        // ── 階段を上がってすぐの位置にエリア看板 ──
        // 狙い先は「階段を上がった人が実際に立つ位置」（縁の 1.5m 内側）にする。
        // 縁の外を狙うと立ち位置から見て十数度ずれる。
        Vector3 stairMouth = StepFromCenter(
            center,
            reference,
            0f,
            railArc(0f, 1.5f));

        // 街灯・ベンチ・ホログラムと10度以上離れる方位へ。
        // Compact ではベンチが無いので、階段の正面（奥）に置いて正面性を出す。
        float signBearing = config.Compact ? 180f : 45f;
        Vector3 signNormal = StepFromCenter(
            center, reference, signBearing, arcAt(signBearing, 10.5f, 1.6f));
        if (PlaceOnGround(
                area,
                "SM_Sign_Area_S",
                signNormal,
                CasinoPlanetEnvironmentBuilder.YawForForward(
                    signNormal, TangentTowards(signNormal, stairMouth))) != null)
        {
            count++;
        }

        // ── スート記号6種を床置きリングに立てて周囲へ並べる ──
        // ⚠️ 方位は街灯・ベンチ・看板と最低でも 10 度以上ずらすこと。
        // 縁からの内側量が違っても、方位が近いと球面上では 1m 前後まで寄る。
        float[] featureBearings = config.Compact
            ? new[] { 40f, 90f, 140f, 220f, 270f, 320f }
            : new[] { 55f, 100f, 145f, 220f, 265f, 310f };
        int featureCount = config.FeaturePrefabs == null
            ? 0
            : Mathf.Min(config.FeaturePrefabs.Length, featureBearings.Length);
        for (int i = 0; i < featureCount; i++)
        {
            float arc =
                railArc(featureBearings[i], 3.6f);
            Vector3 normal =
                StepFromCenter(center, reference, featureBearings[i], arc);
            if (!TrySampleTerrain(normal, out string _, out float ground))
            {
                continue;
            }

            float yaw = CasinoPlanetEnvironmentBuilder.YawForForward(
                normal, TangentTowards(normal, center));
            GameObject mount = CasinoPlanetEnvironmentBuilder.Place(
                area, config.FeatureMountPrefab, normal,
                ground - SinkMeters, yaw);
            if (mount != null)
            {
                MarkAsNpcObstacle(mount);
                count++;
            }

            GameObject feature = CasinoPlanetEnvironmentBuilder.Place(
                area, config.FeaturePrefabs[i], normal,
                ground - SinkMeters + config.FeatureLift, yaw);
            if (feature != null)
            {
                ApplyEmissiveOverride(feature, config, i);
                count++;
            }
        }

        // ── ベンチは縁に沿わせて中央を向かせる ──
        float[] benchBearings = config.Compact
            ? new float[0]
            : new[] { 40f, 85f, 130f, 235f, 280f };
        for (int i = 0; i < benchBearings.Length; i++)
        {
            float arc =
                railArc(benchBearings[i], 2.4f);
            Vector3 normal =
                StepFromCenter(center, reference, benchBearings[i], arc);
            float yaw = CasinoPlanetEnvironmentBuilder.YawForForward(
                normal, TangentTowards(normal, center));
            if (PlaceOnGround(
                    area,
                    i % 2 == 0 ? "SM_Bench_Back" : "SM_Bench_NoBack",
                    normal,
                    yaw) != null)
            {
                count++;
            }
        }

        // ── 街灯は柵のすぐ内側に回す ──
        // 方位20/340 は柵 run の端の支柱（方位18/342）と 0.96m しか離れず密集する。
        // またデッキは短軸（方位0/180 側）で中心から 12.5m しかなく、同じ角度差でも
        // 実距離が長軸の半分になる。奥（150〜210）に物を詰めると必ず衝突するので薄くする。
        float[] lampBearings = config.Compact
            ? new[] { 65f, 115f, 245f, 295f }
            : new[] { 70f, 115f, 160f, 205f, 250f, 295f, 325f };
        for (int i = 0; i < lampBearings.Length; i++)
        {
            float arc =
                railArc(lampBearings[i], 1.3f);
            Vector3 normal =
                StepFromCenter(center, reference, lampBearings[i], arc);
            float yaw = CasinoPlanetEnvironmentBuilder.YawForForward(
                normal, TangentTowards(normal, center));
            GameObject lamp =
                PlaceOnGround(area, "SM_Lamp_Casino_A", normal, yaw);
            if (lamp != null)
            {
                AttachLampLight(lamp, "FX_Light_Casino_A", 12f);
                count++;
            }
        }

        // ── 階段口を挟んでカードのホログラム ──
        // 方位18〜20 だと柵 run の端の支柱（方位17/343）と 1.0m まで寄る。
        float[] hologramBearings = { 32f, 328f };
        for (int i = 0; i < hologramBearings.Length; i++)
        {
            Vector3 normal = StepFromCenter(
                center,
                reference,
                hologramBearings[i],
                arcAt(hologramBearings[i], 11f, 1.4f));
            if (!TrySampleTerrain(normal, out string _, out float ground))
            {
                continue;
            }

            float yaw = CasinoPlanetEnvironmentBuilder.YawForForward(
                normal, TangentTowards(normal, stairMouth));
            // ⚠️ 障害物に載せてはいけない。直径0.66m・高さ0.25m のパックだが、
            // `SphericalPathfinder` は半径2.0m で潰すため、階段口の左右に置くと
            // 門の通行帯が消える（実測で到達可能ノードが 10 → 3）。
            // 境界ポールを層0 に戻しても、実際に門を塞いでいたのはこちらだった。
            GameObject emitter = CasinoPlanetEnvironmentBuilder.Place(
                area, "SM_Hologram_Emitter_Base", normal,
                ground - SinkMeters, yaw);
            if (emitter != null)
            {
                // レイヤー16 に載せると門を塞ぐが、レイヤー0 のまま実体を持たせると
                // 今度は「グラフは通れると言うのに物理で止まる」乖離になり、
                // NPC の足踏みを誘発する。高さ0.25m のパックなので当たり判定を
                // 消してしまうのが両方を避ける唯一の手。
                Collider[] colliders =
                    emitter.GetComponentsInChildren<Collider>(true);
                for (int c = 0; c < colliders.Length; c++)
                {
                    colliders[c].isTrigger = true;
                }

                // トリガーでも OverlapSphere は既定で拾うので、レイヤーも落とす。
                ForceDefaultLayer(emitter);
                count++;
            }

            // emitterMount(0.35) は台の天端(0.25)ではなく FX_Hologram_Emitter の
            // 高さ。ホログラムが台から 100mm 浮くのは演出として意図どおりで、
            // Central Hub の既存配置とも揃えてある。
            if (CasinoPlanetEnvironmentBuilder.Place(
                    area, config.HologramPrefab, normal,
                    ground - SinkMeters + emitterMount, yaw) != null)
            {
                count++;
            }
        }

        // ── ネオンサインの左右に鉢植え ──
        // ⚠️ 弧長をハードコードしてはいけない。方位 172/188 の縁は 12.55m なので
        // 12.5 と書くと鉢が柵の外へ出て、1.6m の落差の上に張り出す。
        // 他の装飾と同じく実測した縁からの内側で指定する。
        // ⚠️ 台座（方位180・弧長9.5・底縁半径2.08）の真上に来ると鉢が壇の中へ埋まり、
        // 天板から葉だけが生えた状態になる。台座軸から水平 2.4m 以上離すこと。
        // ⚠️ 方位を既定（168/192）から動かすときは、街灯の方位
        // （非Compact は 70/115/160/205/250/295/325）と重ならないか確かめること。
        // Roulette Ring は 160 へ寄せてあり街灯と同じ方位に並ぶが、半径方向に
        // 2.46m ずらしてあるので実測のコライダー間隔は 2.21m 空いている。
        // また奥の短軸側は縁まで 12.5m しかなく、街灯・スートと合わせて4鉢は入らない。
        // （方位1度差の街灯と 0.416m まで寄った）ので2鉢に絞り、内側へ引く。
        (float Bearing, float Inset, string Prefab)[] potted = config.Compact
            ? new (float, float, string)[0]
            : new (float, float, string)[]
            {
                (config.PottedBearing, config.PottedInset, "SM_Plant_Potted_A"),
                (360f - config.PottedBearing, config.PottedInset, "SM_Plant_Potted_A")
            };
        for (int i = 0; i < potted.Length; i++)
        {
            float arc = railArc(potted[i].Bearing, potted[i].Inset);
            Vector3 normal = StepFromCenter(
                center, reference, potted[i].Bearing, arc);
            float yaw = CasinoPlanetEnvironmentBuilder.YawForForward(
                normal, TangentTowards(normal, center));
            if (PlaceOnGround(area, potted[i].Prefab, normal, yaw) != null)
            {
                count++;
            }
        }

        // ── 階段口の内側に境界ポール（内門）──
        // ⚠️ 階段口の真ん中（縁から1m）に置き、かつレイヤー16 に載せると、
        // `SphericalPathfinder` が半径2.0m で潰すため唯一の入口が閉塞し、
        // NPC がデッキへ入れなくなる（実測で到達可能ノードが 14 → 1）。
        // 直径0.2m のボラードなので障害物には載せず、位置も奥へ寄せる。
        float[] poleBearings =
            config.Compact ? new float[0] : new[] { 10f, 350f };
        for (int i = 0; i < poleBearings.Length; i++)
        {
            float arc =
                railArc(poleBearings[i], 4.0f);
            Vector3 normal =
                StepFromCenter(center, reference, poleBearings[i], arc);
            float yaw = CasinoPlanetEnvironmentBuilder.YawForForward(
                normal, TangentTowards(normal, center));
            if (PlaceOnGround(
                    area,
                    "SM_BoundaryPole_Plain",
                    normal,
                    yaw,
                    markAsObstacle: false) != null)
            {
                count++;
            }
        }

        return count;
    }
}

#endif

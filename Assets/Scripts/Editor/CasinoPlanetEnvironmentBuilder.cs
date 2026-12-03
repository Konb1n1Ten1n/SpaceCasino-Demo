#if UNITY_EDITOR

using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// カジノ惑星の球面上へ環境装飾を配置するためのプリミティブを提供する。
/// </summary>
public static class CasinoPlanetEnvironmentBuilder
{
    public const float PlanetRadius = 100f;

    private const string PlanetRootPath = "/PlanetCasino_Terrain";
    private const string EnvironmentContainerName = "Environment";
    private const string PrefabFolderPath =
        "Assets/Models/PlanetCasino/Environment/Prefabs";
    private const string UndoGroupName = "カジノ惑星 環境装飾";
    private const float PathSampleInterval = 0.25f;
    private const float EdgeCurbTopRadius = 100.40f;
    private const float EdgeCurbTopTolerance = 0.02f;
    private const float LongitudeBinSize = 1.0f;
    /// <summary>縁石の内外両縁を捉えたと判断する緯度差の下限（幅0.8m＝およそ0.46°）。</summary>
    private const float MinimumCurbLatitudeSpan = 0.30f;

    private readonly struct PathSample
    {
        public PathSample(Vector3 normal, float distance)
        {
            Normal = normal;
            Distance = distance;
        }

        public Vector3 Normal { get; }
        public float Distance { get; }
    }

    private struct LatitudeBin
    {
        public float Min;
        public float Max;
        public int Count;
        public List<float> Latitudes;

        /// <summary>Min/Max を比較で埋められるようにした空のビン。</summary>
        public static LatitudeBin Empty =>
            new LatitudeBin
            {
                Min = float.MaxValue,
                Max = float.MinValue,
                Count = 0,
                Latitudes = new List<float>()
            };
    }

    /// <summary>
    /// 惑星ルートを探して中心座標を返す。
    /// </summary>
    public static Vector3 GetPlanetCenter()
    {
        return GetPlanetRoot().transform.position;
    }

    /// <summary>
    /// 緯度経度を単位法線へ変換する。
    /// </summary>
    public static Vector3 LatLonToNormal(float latDeg, float lonDeg)
    {
        float latitudeRadians = latDeg * Mathf.Deg2Rad;
        float longitudeRadians = lonDeg * Mathf.Deg2Rad;
        return new Vector3(
            Mathf.Cos(latitudeRadians) * Mathf.Cos(longitudeRadians),
            Mathf.Sin(latitudeRadians),
            Mathf.Cos(latitudeRadians) * Mathf.Sin(longitudeRadians)).normalized;
    }

    /// <summary>
    /// 法線を緯度経度へ変換する。
    /// </summary>
    public static void NormalToLatLon(
        Vector3 normal, out float latDeg, out float lonDeg)
    {
        Vector3 normalized = normal.normalized;
        latDeg =
            Mathf.Asin(Mathf.Clamp(normalized.y, -1f, 1f)) * Mathf.Rad2Deg;
        lonDeg = Mathf.Atan2(normalized.z, normalized.x) * Mathf.Rad2Deg;
    }

    /// <summary>
    /// 極から弧長と方位を指定して法線を求める。
    /// </summary>
    public static Vector3 NormalFromArc(float arcMeters, float bearingDeg)
    {
        float latitude =
            90f - arcMeters / PlanetRadius * Mathf.Rad2Deg;
        return LatLonToNormal(latitude, bearingDeg);
    }

    /// <summary>
    /// ローカル -X を指定したワールド方向へ向ける Yaw を求める。
    /// </summary>
    public static float YawForModuleDirection(
        Vector3 normal, Vector3 worldDir)
    {
        Vector3 normalized = normal.normalized;
        Quaternion surfaceRotation =
            Quaternion.FromToRotation(Vector3.up, normalized);
        Vector3 baseDirection =
            surfaceRotation * new Vector3(-1f, 0f, 0f);
        Vector3 target =
            Vector3.ProjectOnPlane(worldDir, normalized).normalized;
        return Vector3.SignedAngle(baseDirection, target, normalized);
    }

    /// <summary>
    /// ローカル +Z を指定したワールド方向へ向ける Yaw を求める。
    /// </summary>
    public static float YawForForward(
        Vector3 normal, Vector3 worldDir)
    {
        Vector3 normalized = normal.normalized;
        Quaternion surfaceRotation =
            Quaternion.FromToRotation(Vector3.up, normalized);
        Vector3 baseDirection = surfaceRotation * Vector3.forward;
        Vector3 target =
            Vector3.ProjectOnPlane(worldDir, normalized).normalized;
        return Vector3.SignedAngle(baseDirection, target, normalized);
    }

    /// <summary>
    /// エリアコンテナを取得し、存在しない場合は生成する。
    /// </summary>
    public static Transform GetAreaRoot(string areaName)
    {
        GameObject planetRoot = GetPlanetRoot();
        Transform environmentRoot =
            planetRoot.transform.Find(EnvironmentContainerName);
        if (environmentRoot == null)
        {
            environmentRoot =
                CreateContainer(EnvironmentContainerName, planetRoot.transform);
        }

        Transform areaRoot = environmentRoot.Find(areaName);
        if (areaRoot == null)
        {
            areaRoot = CreateContainer(areaName, environmentRoot);
        }

        return areaRoot;
    }

    /// <summary>
    /// 指定エリアの中身をすべて削除する。
    /// </summary>
    public static void ClearArea(string areaName)
    {
        Transform areaRoot = GetAreaRoot(areaName);
        for (int i = areaRoot.childCount - 1; i >= 0; i--)
        {
            Undo.DestroyObjectImmediate(areaRoot.GetChild(i).gameObject);
        }
    }

    /// <summary>
    /// プレハブを球面上へ1個配置する。
    /// </summary>
    public static GameObject Place(
        Transform parent,
        string prefabName,
        Vector3 normal,
        float radius,
        float yaw,
        float scale = 1f)
    {
        string prefabPath =
            $"{PrefabFolderPath}/pfb_{prefabName}.prefab";
        GameObject prefab =
            AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (prefab == null)
        {
            Debug.LogError(
                $"[CasinoPlanetEnvironmentBuilder] プレハブが見つかりません: {prefabPath}");
            return null;
        }

        GameObject instance =
            PrefabUtility.InstantiatePrefab(prefab, parent) as GameObject;
        if (instance == null)
        {
            Debug.LogError(
                $"[CasinoPlanetEnvironmentBuilder] プレハブを配置できません: {prefabPath}");
            return null;
        }

        Vector3 normalized = normal.normalized;
        instance.transform.position =
            GetPlanetCenter() + normalized * radius;
        instance.transform.rotation =
            Quaternion.AngleAxis(yaw, normalized)
            * Quaternion.FromToRotation(Vector3.up, normalized);
        instance.transform.localScale = Vector3.one * scale;
        Undo.RegisterCreatedObjectUndo(instance, UndoGroupName);
        return instance;
    }

    /// <summary>
    /// 緯度経度を指定してプレハブを1個配置する。
    /// </summary>
    public static GameObject PlaceLatLon(
        Transform parent,
        string prefabName,
        float latDeg,
        float lonDeg,
        float radius,
        float yaw,
        float scale = 1f)
    {
        return Place(
            parent,
            prefabName,
            LatLonToNormal(latDeg, lonDeg),
            radius,
            yaw,
            scale);
    }

    /// <summary>
    /// 法線で示した経路に沿ってモジュールを敷き詰める。
    /// </summary>
    /// <param name="distributeRemainder">
    /// 開いた経路で端数を捨てず、間隔を詰めて経路の端まで敷き詰める。
    /// 既定の false は端数を残す（既存エリアの見た目を変えないため）。
    /// 転落防止柵のように「途中で途切れてはいけない」経路では true にする。
    /// </param>
    public static List<GameObject> PlacePath(
        Transform parent,
        string prefabName,
        float moduleLength,
        IReadOnlyList<Vector3> waypointNormals,
        float radius,
        bool closed,
        bool distributeRemainder = false)
    {
        List<GameObject> instances = new List<GameObject>();
        if (moduleLength <= 0f)
        {
            Debug.LogError(
                "[CasinoPlanetEnvironmentBuilder] モジュール長は0より大きい値を指定してください。");
            return instances;
        }

        if (waypointNormals == null || waypointNormals.Count < 2)
        {
            Debug.LogError(
                "[CasinoPlanetEnvironmentBuilder] 経路には2点以上の法線が必要です。");
            return instances;
        }

        // 弧長は実際の配置半径で測る。PlanetRadius(100) で測ると外周柵(radius=100.40)で
        // 弧長が 0.4% 短く出て、モジュール間隔が実寸 4m ではなく約 4.017m になってしまう。
        List<PathSample> samples =
            BuildPathSamples(waypointNormals, closed, radius);
        if (samples.Count < 2)
        {
            Debug.LogError(
                "[CasinoPlanetEnvironmentBuilder] 有効な経路を作成できませんでした。");
            return instances;
        }

        float totalLength = samples[samples.Count - 1].Distance;
        int moduleCount;
        float effectiveLength;

        if (closed)
        {
            moduleCount =
                Mathf.Max(1, Mathf.RoundToInt(totalLength / moduleLength));
            effectiveLength = totalLength / moduleCount;
        }
        else if (distributeRemainder)
        {
            // 開いた経路では、最後のモジュールが経路の終端まで届く必要がある。
            // 設置点は moduleCount-1 個ぶんの間隔で並び、そこから更に部材1本ぶん
            // 伸びるので、間隔は (全長 − 部材長) / (本数 − 1) になる。
            // これを FloorToInt のまま放置すると、端に部材1本ぶん近い穴が空く
            // （実測: 113.5m の縁で 1.535m の穴。転落防止柵なので致命的だった）。
            // ⚠️ 下限を2本にしてはいけない。部材1本ぶんしかない短い区間に
            // 2本置くと 0.8m 間隔で重なり、2本目が経路の外へ振り出す。
            moduleCount =
                Mathf.Max(1, Mathf.RoundToInt(totalLength / moduleLength));
            effectiveLength = moduleCount > 1
                ? (totalLength - moduleLength) / (moduleCount - 1)
                : moduleLength;
        }
        else
        {
            moduleCount = Mathf.FloorToInt(totalLength / moduleLength);
            effectiveLength = moduleLength;
            float remainder = totalLength - moduleCount * moduleLength;
            if (remainder > Mathf.Epsilon)
            {
                Debug.Log(
                    $"[CasinoPlanetEnvironmentBuilder] 開いた経路の端数 {remainder:F3}m は配置せず残します。");
            }
        }

        // 各モジュールの設置点を先に全部求めておく。
        // 向きは「次の設置点へ向かう弦」にする必要があり、接線では経路が曲がったときに
        // 末端が経路から外れて継ぎ目に隙間ができるため（4m部材で約9cm）。
        Vector3[] moduleNormals = new Vector3[moduleCount];
        for (int i = 0; i < moduleCount; i++)
        {
            EvaluatePath(
                samples, i * effectiveLength, out Vector3 normal, out Vector3 _);
            moduleNormals[i] = normal;
        }

        for (int i = 0; i < moduleCount; i++)
        {
            Vector3 normal = moduleNormals[i];

            // 次の設置点。閉じた経路なら最後は先頭へ、開いた経路なら経路の終端へ向ける。
            Vector3 nextNormal;
            if (i + 1 < moduleCount)
            {
                nextNormal = moduleNormals[i + 1];
            }
            else if (closed)
            {
                nextNormal = moduleNormals[0];
            }
            else
            {
                EvaluatePath(
                    samples, totalLength, out nextNormal, out Vector3 _);
            }

            // 弦の方向を接平面へ落としてモジュールの伸びる向き（ローカル -X）に使う
            Vector3 chord = Vector3.ProjectOnPlane(nextNormal - normal, normal);
            if (chord.sqrMagnitude < 1e-10f)
            {
                // 退化した場合だけ接線で代用する
                EvaluatePath(
                    samples, i * effectiveLength, out Vector3 _, out chord);
            }

            float yaw = YawForModuleDirection(normal, chord);
            GameObject instance =
                Place(parent, prefabName, normal, radius, yaw);
            if (instance != null)
            {
                instances.Add(instance);
            }
        }

        return instances;
    }

    /// <summary>
    /// 経路に沿って敷く部材1個ぶんの指定。<see cref="PlaceModules"/> へ渡す。
    /// </summary>
    public readonly struct ModulePlacement
    {
        public ModulePlacement(
            string prefabName, float nominalLength, float lengthScale)
        {
            PrefabName = prefabName;
            NominalLength = nominalLength;
            LengthScale = lengthScale;
        }

        /// <summary>プレハブ名（先頭の pfb_ を除いた部分）。</summary>
        public string PrefabName { get; }

        /// <summary>部材の素の長さ（m）。</summary>
        public float NominalLength { get; }

        /// <summary>ローカルX方向の伸縮率。1 なら素の寸法のまま。</summary>
        public float LengthScale { get; }

        /// <summary>この部材が経路上で占める弧長（m）。</summary>
        public float ArcLength => NominalLength * LengthScale;
    }

    /// <summary>
    /// 伸縮率が素の長さからこの比率を超えてずれたら警告を出す。
    /// 2m 部材で 0.06 は継ぎ目の段差およそ 2.5mm にあたり、
    /// <see cref="MaxLongModuleStretch"/> が 4m 部材に許す 2.4mm と釣り合わせてある。
    /// </summary>
    private const float ModuleStretchWarnRatio = 0.06f;

    /// <summary>
    /// 長い部材を混ぜてよい伸縮率の上限。継ぎ目の段差は部材長の2乗で効くので
    /// （下の ⚠️ を参照）、伸縮が要る run では長い部材を避けて短い部材だけで敷く。
    /// 4m 部材で 0.015 は段差およそ 2.4mm。
    /// </summary>
    private const float MaxLongModuleStretch = 0.015f;

    /// <summary>
    /// 経路長を部材の組合せで埋める並びを作る。
    ///
    /// ⚠️ 継ぎ目の位置を「間隔」で調整してはいけない。柵の部材は奥端に支柱を持たず、
    /// 短い部材の長さごとに1本ずつ内蔵している（4m 部材なら 0m と 2m の2本）。
    /// 間隔だけを縮めると隣の部材の支柱がこちらの胴体へ食い込み、伸ばすと支柱の間隔だけが
    /// 広がって見える。継ぎ目は必ず部材の寸法そのもので決め、端数は部材の伸縮で吸収する。
    ///
    /// ⚠️ 端数を末尾の1本に集めてはいけない。部材メッシュは Blender 側で惑星の球面へ
    /// 焼き込まれており（Tools/Blender/cp_env_run.py の sphere_wrap）、ローカルXを s 倍しても
    /// 焼き込んだ反りは変わらないので、部材の奥端が正しい球面から (s²−1)·L²/2R だけ浮く。
    /// 末尾集中だと実測で 4m部材 s=1.128 で 22mm、2m部材 s=1.393 で 17mm の段差が出た。
    /// run 全体へ同率で配れば、部材が十分入る run では s が 0.99〜1.03 に収まり
    /// 段差は 1.2mm 程度に収まる（支柱の間隔も run 内で一定の 公称×s に保たれる）。
    /// s の上限は 1/(2×本数) なので、短い run ほど大きくなる。そこは警告ログで知らせる。
    /// </summary>
    /// <param name="pathLength">埋めたい経路の弧長（m）。</param>
    /// <param name="shortPrefabName">基本になる短い部材。支柱の間隔はこの長さで刻まれる。</param>
    /// <param name="shortLength">短い部材の素の長さ（m）。</param>
    /// <param name="longPrefabName">まとめて置ける長い部材。使わないなら null。</param>
    /// <param name="longLength">長い部材の素の長さ（m）。短い部材の整数倍であること。</param>
    public static List<ModulePlacement> PlanModuleRun(
        float pathLength,
        string shortPrefabName,
        float shortLength,
        string longPrefabName = null,
        float longLength = 0f)
    {
        List<ModulePlacement> plan = new List<ModulePlacement>();
        if (shortLength <= Mathf.Epsilon)
        {
            Debug.LogError(
                "[CasinoPlanetEnvironmentBuilder] 部材の長さは0より大きい値を指定してください。");
            return plan;
        }

        if (pathLength < shortLength * 0.5f)
        {
            Debug.LogWarning(
                $"[CasinoPlanetEnvironmentBuilder] 経路 {pathLength:F3}m は部材の半分にも満たないので敷きません。");
            return plan;
        }

        // 支柱の間隔は短い部材の長さで刻まれるので、まずその本数を決める。
        // 端数は本数では調整せず、全部材を同率で伸縮させて吸収する。
        int shortCount = Mathf.Max(1, Mathf.RoundToInt(pathLength / shortLength));
        float scale = pathLength / (shortCount * shortLength);

        int longCount = 0;
        if (!string.IsNullOrEmpty(longPrefabName) && longLength > shortLength)
        {
            int perLong = Mathf.RoundToInt(longLength / shortLength);
            if (perLong < 2
                || Mathf.Abs(longLength - perLong * shortLength) > 0.0001f)
            {
                // 整数倍でないと公称長の合計が経路長とずれ、末端に穴が空く
                Debug.LogError(
                    $"[CasinoPlanetEnvironmentBuilder] 長い部材 {longLength}m は"
                    + $"短い部材 {shortLength}m の整数倍ではありません。短い部材だけで敷きます。");
            }
            else if (Mathf.Abs(scale - 1f) <= MaxLongModuleStretch)
            {
                longCount = shortCount / perLong;
                shortCount -= longCount * perLong;
            }
        }

        // 端数の短い部材は先頭へ置く（支柱の位置は並び順に依らない）
        for (int i = 0; i < shortCount; i++)
        {
            plan.Add(new ModulePlacement(shortPrefabName, shortLength, scale));
        }

        for (int i = 0; i < longCount; i++)
        {
            plan.Add(new ModulePlacement(longPrefabName, longLength, scale));
        }

        if (Mathf.Abs(scale - 1f) > ModuleStretchWarnRatio)
        {
            // 本数を ±1 すれば伸縮率は下げられるが、代わりに支柱の間隔が崩れる。
            // どちらを取るかは経路の性格しだいなので、ここでは直さず知らせるだけにする。
            Debug.LogWarning(
                $"[CasinoPlanetEnvironmentBuilder] 経路 {pathLength:F3}m に部材が {plan.Count} 本しか"
                + $"入らず {scale:F3} 倍に伸縮しました。継ぎ目に段差が出ます。");
        }

        return plan;
    }

    /// <summary>
    /// <see cref="PlanModuleRun"/> が作った並びを経路の先頭から順に敷く。
    /// 各部材は自分の弧長ぶんだけ前進するので、継ぎ目は部材の寸法（伸縮後）どおりに合う。
    /// </summary>
    public static List<GameObject> PlaceModules(
        Transform parent,
        IReadOnlyList<ModulePlacement> plan,
        IReadOnlyList<Vector3> waypointNormals,
        float radius,
        bool closed)
    {
        List<GameObject> instances = new List<GameObject>();
        if (plan == null || plan.Count == 0)
        {
            return instances;
        }

        if (waypointNormals == null || waypointNormals.Count < 2)
        {
            Debug.LogError(
                "[CasinoPlanetEnvironmentBuilder] 経路には2点以上の法線が必要です。");
            return instances;
        }

        List<PathSample> samples =
            BuildPathSamples(waypointNormals, closed, radius);
        if (samples.Count < 2)
        {
            Debug.LogError(
                "[CasinoPlanetEnvironmentBuilder] 有効な経路を作成できませんでした。");
            return instances;
        }

        float totalLength = samples[samples.Count - 1].Distance;
        float cursor = 0f;
        for (int i = 0; i < plan.Count; i++)
        {
            ModulePlacement module = plan[i];
            if (module.ArcLength <= Mathf.Epsilon)
            {
                continue;
            }

            // 並びの総長が経路長を超えていると、EvaluatePath のクランプで余りが
            // すべて経路の終点へ重なって積み上がる。無言で起きるので止める。
            if (cursor > totalLength + 0.001f)
            {
                Debug.LogError(
                    $"[CasinoPlanetEnvironmentBuilder] 部材の総長が経路長 {totalLength:F3}m を"
                    + $"超えました。残り {plan.Count - i} 本は置きません。");
                break;
            }

            EvaluatePath(
                samples, cursor, out Vector3 normal, out Vector3 tangent);
            EvaluatePath(
                samples,
                cursor + module.ArcLength,
                out Vector3 endNormal,
                out Vector3 _);

            // 向きは「自分の終端へ向かう弦」にする。接線だと経路が曲がったときに
            // 末端が経路から外れて継ぎ目に隙間ができる（PlacePath と同じ理由）。
            Vector3 chord = Vector3.ProjectOnPlane(endNormal - normal, normal);
            if (chord.sqrMagnitude < 1e-10f)
            {
                chord = tangent;
            }

            GameObject instance = Place(
                parent,
                module.PrefabName,
                normal,
                radius,
                YawForModuleDirection(normal, chord));
            if (instance != null)
            {
                if (!Mathf.Approximately(module.LengthScale, 1f))
                {
                    // 部材はローカル -X 方向へ伸びるので X だけ伸縮させる。
                    // 素のまま保たれるのは高さ(Y)と走行方向に直交する厚み(Z)だけで、
                    // 支柱や巾木の「走行方向の」厚みは s 倍になる。run 全体を同率で
                    // 伸縮させるのは、この差が隣どうしで並ばないようにするためでもある。
                    instance.transform.localScale =
                        new Vector3(module.LengthScale, 1f, 1f);
                }

                instances.Add(instance);
            }

            cursor += module.ArcLength;
        }

        // 逆に総長が足りないと run の末端に穴が空く。転落防止柵では致命的なうえ、
        // 呼び出し側が別の半径で測ったときの典型的な失敗なので、必ず気づけるようにする。
        if (instances.Count > 0 && cursor < totalLength - 0.01f)
        {
            Debug.LogError(
                $"[CasinoPlanetEnvironmentBuilder] 部材の総長 {cursor:F3}m が経路長 {totalLength:F3}m に"
                + $"届きません。末端に {(totalLength - cursor):F3}m の穴が空きます。");
        }

        return instances;
    }

    /// <summary>
    /// EdgeCurb の天端中心線を法線の並びとして抽出する。
    /// </summary>
    public static List<Vector3> ExtractEdgeCurbOutline()
    {
        List<Vector3> outline = new List<Vector3>();
        GameObject edgeCurb = HomeSceneHierarchy.FindActive(
            "/PlanetCasino_Terrain/mdl_CasinoPlanet_Terrain/EdgeCurb");
        if (edgeCurb == null)
        {
            Debug.LogError(
                "[CasinoPlanetEnvironmentBuilder] EdgeCurb が見つかりません。");
            return outline;
        }

        if (!edgeCurb.TryGetComponent<MeshFilter>(out MeshFilter meshFilter)
            || meshFilter.sharedMesh == null)
        {
            Debug.LogError(
                "[CasinoPlanetEnvironmentBuilder] EdgeCurb の MeshFilter またはメッシュが見つかりません。");
            return outline;
        }

        Vector3 planetCenter = GetPlanetCenter();
        Vector3[] vertices = meshFilter.sharedMesh.vertices;
        Dictionary<int, LatitudeBin> bins =
            new Dictionary<int, LatitudeBin>();
        int topVertexCount = 0;

        for (int i = 0; i < vertices.Length; i++)
        {
            Vector3 worldPosition =
                edgeCurb.transform.TransformPoint(vertices[i]);
            Vector3 fromCenter = worldPosition - planetCenter;
            if (Mathf.Abs(fromCenter.magnitude - EdgeCurbTopRadius)
                > EdgeCurbTopTolerance)
            {
                continue;
            }

            topVertexCount++;
            NormalToLatLon(
                fromCenter.normalized,
                out float latitude,
                out float longitude);
            int binIndex =
                Mathf.FloorToInt(longitude / LongitudeBinSize);
            if (!bins.TryGetValue(binIndex, out LatitudeBin bin))
            {
                bin = LatitudeBin.Empty;
            }
            bin.Min = Mathf.Min(bin.Min, latitude);
            bin.Max = Mathf.Max(bin.Max, latitude);
            bin.Count++;
            bin.Latitudes.Add(latitude);
            bins[binIndex] = bin;
        }

        if (topVertexCount == 0)
        {
            Debug.LogError(
                "[CasinoPlanetEnvironmentBuilder] EdgeCurb の天端頂点が見つかりません。");
            return outline;
        }

        List<int> sortedBinIndices = new List<int>(bins.Keys);
        sortedBinIndices.Sort();
        int discardedBinCount = 0;

        for (int i = 0; i < sortedBinIndices.Count; i++)
        {
            int binIndex = sortedBinIndices[i];
            LatitudeBin bin = bins[binIndex];

            // 縁石は幅0.8m＝緯度差およそ0.46°ある。内側と外側の両方の縁を捉えたビンだけを使い、
            // その中点を中心線とする。片縁しか入っていないビンを混ぜると中心線が±0.2°振動し、
            // 隣接点どうしで実在しない90°の折れが生じる。
            //
            // 既知の限界: 南（経度 -105°〜-96°、Portal の張り出し部）では縁石が急な斜めに走り、
            // かつ頂点が約3°おきにしか無いため、この方式の中心線が実形状から最大0.7mずれる。
            // 結果として柵1本（経度 -98° 付近）が中ほどで縁石を外れる。
            // 帯のクラスタ分けも試したが、内外の縁の間隔(0.46°)と帯どうしの間隔(0.18〜0.62°)が
            // 同程度で分離できず、正常なビンまで壊れたため採用していない。
            // 恒久的に直すなら、経度ビンではなく縁石天端の境界エッジを辿る実装にする必要がある。
            if (bin.Max - bin.Min < MinimumCurbLatitudeSpan)
            {
                discardedBinCount++;
                continue;
            }

            float centerLatitude = (bin.Min + bin.Max) * 0.5f;
            float binCenterLongitude =
                (binIndex + 0.5f) * LongitudeBinSize;
            outline.Add(
                LatLonToNormal(centerLatitude, binCenterLongitude));
        }

        Debug.Log(
            $"[CasinoPlanetEnvironmentBuilder] EdgeCurb 外周: 天端頂点 {topVertexCount} / "
            + $"採用ビン {outline.Count} / 片縁のみで除外 {discardedBinCount}");
        return outline;
    }

    [MenuItem(
        "Tools/SpaceCasino/Casino Planet Environment/Clear All Areas")]
    private static void ClearAllAreas()
    {
        GameObject planetRoot = GetPlanetRoot();
        Transform environmentRoot =
            planetRoot.transform.Find(EnvironmentContainerName);
        if (environmentRoot != null)
        {
            Undo.DestroyObjectImmediate(environmentRoot.gameObject);
        }
    }

    private static GameObject GetPlanetRoot()
    {
        GameObject planetRoot = HomeSceneHierarchy.FindActive(PlanetRootPath);
        if (planetRoot == null)
        {
            throw new InvalidOperationException(
                "惑星ルート PlanetCasino_Terrain が見つかりません。");
        }

        return planetRoot;
    }

    private static Transform CreateContainer(
        string containerName, Transform parent)
    {
        GameObject container = new GameObject(containerName);
        Undo.RegisterCreatedObjectUndo(container, UndoGroupName);
        Undo.SetTransformParent(container.transform, parent, UndoGroupName);
        container.transform.localPosition = Vector3.zero;
        container.transform.localRotation = Quaternion.identity;
        container.transform.localScale = Vector3.one;
        return container.transform;
    }

    /// <summary>
    /// 経路を細かくサンプリングして累積弧長つきのポリラインを作る。
    /// 弧長は実際に配置する半径 pathRadius で測る（PlanetRadius ではない）。
    /// </summary>
    private static List<PathSample> BuildPathSamples(
        IReadOnlyList<Vector3> waypointNormals, bool closed, float pathRadius)
    {
        List<PathSample> samples = new List<PathSample>
        {
            new PathSample(waypointNormals[0].normalized, 0f)
        };
        int segmentCount =
            closed ? waypointNormals.Count : waypointNormals.Count - 1;
        float cumulativeDistance = 0f;

        for (int segmentIndex = 0;
             segmentIndex < segmentCount;
             segmentIndex++)
        {
            Vector3 start =
                waypointNormals[segmentIndex].normalized;
            int endIndex = (segmentIndex + 1) % waypointNormals.Count;
            Vector3 end = waypointNormals[endIndex].normalized;
            float segmentAngle = Mathf.Acos(
                Mathf.Clamp(Vector3.Dot(start, end), -1f, 1f));
            float segmentLength = pathRadius * segmentAngle;
            if (segmentLength <= Mathf.Epsilon)
            {
                continue;
            }

            int sampleCount =
                Mathf.Max(1, Mathf.CeilToInt(
                    segmentLength / PathSampleInterval));

            // Slerp は大円上を角速度一定で進むので、区間長を等分すれば弧長は正確に出る。
            // 微小角の Acos を積算すると桁落ちで弧長を 0.1% ほど過小評価し、
            // モジュール本数が1個足りなくなって経路の端に隙間が残る。
            float stepLength = segmentLength / sampleCount;
            float segmentStartDistance = cumulativeDistance;
            for (int sampleIndex = 1;
                 sampleIndex <= sampleCount;
                 sampleIndex++)
            {
                float t = sampleIndex / (float)sampleCount;
                Vector3 current = Vector3.Slerp(start, end, t).normalized;
                samples.Add(
                    new PathSample(current, segmentStartDistance + stepLength * sampleIndex));
            }
            cumulativeDistance = segmentStartDistance + segmentLength;
        }

        return samples;
    }

    private static void EvaluatePath(
        IReadOnlyList<PathSample> samples,
        float distance,
        out Vector3 normal,
        out Vector3 tangent)
    {
        int segmentIndex = 0;
        while (segmentIndex < samples.Count - 2
               && samples[segmentIndex + 1].Distance < distance)
        {
            segmentIndex++;
        }

        PathSample start = samples[segmentIndex];
        PathSample end = samples[segmentIndex + 1];
        float segmentLength = end.Distance - start.Distance;
        float t = segmentLength > Mathf.Epsilon
            ? Mathf.Clamp01((distance - start.Distance) / segmentLength)
            : 0f;
        normal = Vector3.Slerp(start.Normal, end.Normal, t).normalized;
        Vector3 greatCircleAxis =
            Vector3.Cross(start.Normal, end.Normal).normalized;
        tangent = Vector3.Cross(greatCircleAxis, normal).normalized;
    }
}

#endif

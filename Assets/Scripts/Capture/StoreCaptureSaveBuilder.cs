using System.Collections.Generic;
using SpaceCasino.PlanetEnvironment.HomePlanet;
using UnityEngine;

namespace SpaceCasino.Capture
{
    /// <summary>
    /// 撮影用セーブデータの組み立て。
    ///
    /// 緑化段階は「設置物の緑化ポイント合計 − GreenPointBaseline」から導かれるが、
    /// この基準値はシーン初期配置（木80本＝約2,880pt）を実行時に数えて決まるため、
    /// Edit Mode では正しい値が分からない。そこで本クラスは Play Mode から呼ばれ、
    /// 実行中の SaveManager が持つ基準値を受け取って組み立てる。
    ///
    /// さらに MaxReachedGrowthStage を明示的に立てる。HomePlanetGrowth.Evaluate は
    /// この値まで段階を引き上げる仕様なので、ポイント計算が多少ずれても
    /// 狙った段階の絵が確実に撮れる。
    /// </summary>
    public static class StoreCaptureSaveBuilder
    {
        /// <summary>設置物どうしの最小間隔（m）。フットプリント化後の実測下限 1.178m に余裕を持たせた値。</summary>
        private const float MinSpacing = 2.2f;

        /// <summary>
        /// 湖判定に使う地形アプライヤ。Build の先頭で1回だけ引き当ててここに置く。
        /// 地表点の生成は SnapToSurface に一本化されているので、ここに持たせるのが最も配線が少ない。
        /// 撮影ツールは Editor から単一スレッドで動かす前提なので静的で問題ない。
        /// </summary>
        private static HomePlanetTerrainApplier _terrainApplier;

        /// <summary>
        /// クラスタ1つあたりの半径（m）。
        /// 26m だと段階4の88個が広がりすぎて「街」ではなく「散らばり」に見えたため詰めた。
        /// </summary>
        private const float ClusterRadius = 13f;

        /// <summary>配置を諦めるまでの試行回数。</summary>
        private const int MaxAttemptsPerObject = 40;

        /// <summary>
        /// 指定段階の撮影用セーブを組み立てる。
        /// </summary>
        /// <param name="planetSeed">現在プレイ中のセーブの惑星シード。これを引き継がないと地形が変わり、設置物が地中や空中へずれる。</param>
        /// <param name="stageIndex">狙う緑化段階。</param>
        /// <param name="targetSelfBuiltPoints">この段階で必要な「自分で建てた分」の緑化ポイント。</param>
        /// <param name="greenPointBaseline">実行時に確定したシーン初期配置分の緑化ポイント。</param>
        /// <param name="catalogue">建築オブジェクトのマスタDB。</param>
        /// <param name="greenConfig">緑化ポイントの算出設定。</param>
        /// <param name="planet">配置先の惑星。地表への吸着に使う。</param>
        /// <param name="focusLatitude">街を作る中心の緯度。カメラの注視点に合わせる。</param>
        /// <param name="focusLongitude">街を作る中心の経度。</param>
        public static SaveData Build(
            uint planetSeed,
            int stageIndex,
            int targetSelfBuiltPoints,
            int greenPointBaseline,
            BuildObjectInventory catalogue,
            GreenPointConfigSO greenConfig,
            PlanetCtrl planet,
            float focusLatitude,
            float focusLongitude)
        {
            // 湖の上に建てないための判定元をここで確保する。
            // 木の生成が使っているのと同じ FindDryWorldDirection を通すので、
            // 自動生成した街と既存の植生とで水際の扱いが食い違わない。
            _terrainApplier = planet != null ? planet.GetComponent<HomePlanetTerrainApplier>() : null;
            if (_terrainApplier == null && planet != null)
            {
                _terrainApplier = Object.FindAnyObjectByType<HomePlanetTerrainApplier>();
            }

            var data = new SaveData();

            // 惑星シードは絶対に変えない。変えると地形が作り直され、
            // 設置物が地中や空中へずれる（SaveData.PlanetSeed のコメント参照）。
            data.PlanetSeed = planetSeed;
            data.CharacterName = "StoreCapture";
            data.MaxReachedGrowthStage = Mathf.Max(0, stageIndex);
            data.GreenPointBaseline = greenPointBaseline;

            // 段階の到達報酬は「受け取り済み」にしておく。
            // 撮影のたびに報酬カットシーンが割り込むと画が濁るため。
            data.ClaimedGrowthRewardStages = new List<int>();
            for (int i = 0; i <= stageIndex; i++)
            {
                data.ClaimedGrowthRewardStages.Add(i);
            }

            if (targetSelfBuiltPoints <= 0 || catalogue == null || planet == null)
            {
                // 段階0は「何も建っていない素の惑星」が正しい絵なので、設置物なしで返す。
                data.PlacedObjects = new List<PlacedObjectSaveData>();
                return data;
            }

            GreenPointConfigSO config = greenConfig != null ? greenConfig : GreenPointConfigSO.Fallback;
            List<BuildObjectData> palette = BuildPalette(catalogue, config);
            if (palette.Count == 0)
            {
                Debug.LogWarning("[StoreCapture] 緑化ポイントを持つ建築オブジェクトが1件も見つかりません。設置物なしで組み立てます。");
                data.PlacedObjects = new List<PlacedObjectSaveData>();
                return data;
            }

            data.PlacedObjects = PlaceUntilPointsReached(
                palette, config, planet, targetSelfBuiltPoints,
                focusLatitude, focusLongitude, stageIndex);

            return data;
        }

        /// <summary>
        /// 配置に使う建築オブジェクトを絞り込む。
        /// プレハブが無いもの、緑化ポイントが0のもの（草など）は「建てても段階が上がらない」ため除く。
        /// </summary>
        private static List<BuildObjectData> BuildPalette(
            BuildObjectInventory catalogue, GreenPointConfigSO config)
        {
            var palette = new List<BuildObjectData>();
            foreach (BuildObjectData data in catalogue.BuildObjList)
            {
                if (data == null || data.BuildObjPrefab == null) continue;
                if (config.CalculateGreenPoint(data) <= 0) continue;
                palette.Add(data);
            }

            // 緑化ポイントの高い順に並べる。目標に近づいたら小さいものへ切り替えて
            // 過剰に建てすぎないようにするため、順序を決めておく。
            palette.Sort((a, b) => config.CalculateGreenPoint(b).CompareTo(config.CalculateGreenPoint(a)));
            return palette;
        }

        /// <summary>
        /// 目標ポイントに達するまで設置物を並べる。
        /// カメラの注視点まわりに数個のクラスタを作り、その中へ散らすことで「街」に見せる。
        /// </summary>
        private static List<PlacedObjectSaveData> PlaceUntilPointsReached(
            List<BuildObjectData> palette,
            GreenPointConfigSO config,
            PlanetCtrl planet,
            int targetPoints,
            float focusLatitude,
            float focusLongitude,
            int stageIndex)
        {
            // 段階ごとに固定シードを使う。同じ段階なら何度生成しても同じ街になり、
            // 撮り直しでビフォーアフターの位置がずれない。
            var rng = new System.Random(unchecked(0x5CA5E00 + stageIndex));
            var placed = new List<PlacedObjectSaveData>();
            var placedPositions = new List<Vector3>();

            Vector3 planetCenter = planet.transform.position;
            float radius = Mathf.Max(1f, planet.PlanetRadius);

            // 段階が進むほどクラスタを増やし、街が広がっていくように見せる。
            int clusterCount = Mathf.Clamp(1 + stageIndex, 1, 6);
            List<Vector3> clusterCenters = BuildClusterCenters(
                planet, planetCenter, radius, focusLatitude, focusLongitude, clusterCount, rng);

            int accumulated = 0;
            int guard = 0;
            const int MaxObjects = 4000;

            while (accumulated < targetPoints && placed.Count < MaxObjects && guard++ < MaxObjects * 2)
            {
                int remaining = targetPoints - accumulated;
                BuildObjectData pick = PickForRemaining(palette, config, remaining, rng);
                if (pick == null) break;

                Vector3 center = clusterCenters[rng.Next(clusterCenters.Count)];
                if (!TryFindSpot(planet, planetCenter, center, radius, placedPositions, rng, out Vector3 spot))
                {
                    // このクラスタが埋まっている。クラスタを増やして続行する。
                    Vector3 extra = RandomSurfacePointNear(
                        planet, planetCenter, clusterCenters[0], radius, ClusterRadius * 3f, rng);
                    clusterCenters.Add(extra);
                    continue;
                }

                Quaternion rotation = BuildSurfaceRotation(planet, planetCenter, spot, rng);
                placed.Add(new PlacedObjectSaveData(
                    System.Guid.NewGuid().ToString(), pick.DataIndex, spot, rotation));
                placedPositions.Add(spot);
                accumulated += config.CalculateGreenPoint(pick);
            }

            Debug.Log($"[StoreCapture] 段階{stageIndex}: 設置物 {placed.Count} 個 / 緑化ポイント {accumulated}（目標 {targetPoints}）");
            return placed;
        }

        /// <summary>
        /// 残りポイントに見合う建築オブジェクトを選ぶ。
        /// 残りが多いうちは大きいものを、目標に近づいたら残りを超えないものを選ぶ。
        /// </summary>
        private static BuildObjectData PickForRemaining(
            List<BuildObjectData> palette, GreenPointConfigSO config, int remaining, System.Random rng)
        {
            // 残りを超えない候補を集める。1つも無ければ最小のものを返して必ず前進させる。
            var candidates = new List<BuildObjectData>();
            foreach (BuildObjectData data in palette)
            {
                if (config.CalculateGreenPoint(data) <= remaining) candidates.Add(data);
            }

            if (candidates.Count == 0)
            {
                return palette[palette.Count - 1];
            }

            // 同じ建物ばかり並ぶと不自然なので、候補からランダムに引く。
            return candidates[rng.Next(candidates.Count)];
        }

        /// <summary>注視点のまわりにクラスタ中心を作る。</summary>
        private static List<Vector3> BuildClusterCenters(
            PlanetCtrl planet, Vector3 planetCenter, float radius,
            float focusLatitude, float focusLongitude, int count, System.Random rng)
        {
            var centers = new List<Vector3>();
            Vector3 focusDir = LatLonToDirection(focusLatitude, focusLongitude);
            centers.Add(SnapToSurface(planet, planetCenter, focusDir, radius));

            for (int i = 1; i < count; i++)
            {
                centers.Add(RandomSurfacePointNear(
                    planet, planetCenter, centers[0], radius, ClusterRadius * 2.4f, rng));
            }
            return centers;
        }

        /// <summary>基準点から一定距離内のランダムな地表点を返す。</summary>
        private static Vector3 RandomSurfacePointNear(
            PlanetCtrl planet, Vector3 planetCenter, Vector3 origin, float radius,
            float maxArcDistance, System.Random rng)
        {
            Vector3 originDir = (origin - planetCenter).normalized;
            Vector3 tangent = Vector3.Cross(originDir, Vector3.up);
            if (tangent.sqrMagnitude < 0.001f) tangent = Vector3.Cross(originDir, Vector3.right);
            tangent.Normalize();
            Vector3 bitangent = Vector3.Cross(originDir, tangent);

            float angle = (float)rng.NextDouble() * Mathf.PI * 2f;
            float arc = Mathf.Sqrt((float)rng.NextDouble()) * maxArcDistance;
            float arcAngle = arc / radius;

            Vector3 offsetDir = (tangent * Mathf.Cos(angle) + bitangent * Mathf.Sin(angle)).normalized;
            Vector3 dir = (originDir * Mathf.Cos(arcAngle) + offsetDir * Mathf.Sin(arcAngle)).normalized;
            return SnapToSurface(planet, planetCenter, dir, radius);
        }

        /// <summary>クラスタ内で、既存の設置物と重ならない場所を探す。</summary>
        private static bool TryFindSpot(
            PlanetCtrl planet, Vector3 planetCenter, Vector3 clusterCenter, float radius,
            List<Vector3> placedPositions, System.Random rng, out Vector3 spot)
        {
            for (int attempt = 0; attempt < MaxAttemptsPerObject; attempt++)
            {
                Vector3 candidate = RandomSurfacePointNear(
                    planet, planetCenter, clusterCenter, radius, ClusterRadius, rng);

                bool tooClose = false;
                for (int i = 0; i < placedPositions.Count; i++)
                {
                    if ((placedPositions[i] - candidate).sqrMagnitude < MinSpacing * MinSpacing)
                    {
                        tooClose = true;
                        break;
                    }
                }

                if (!tooClose)
                {
                    spot = candidate;
                    return true;
                }
            }

            spot = Vector3.zero;
            return false;
        }

        /// <summary>
        /// 方向ベクトルから地表の座標を求める。
        /// 手続き地形は起伏があるので、球面上の理論値ではなく実際のメッシュ頂点へ吸着させる。
        /// </summary>
        private static Vector3 SnapToSurface(
            PlanetCtrl planet, Vector3 planetCenter, Vector3 direction, float radius)
        {
            // 湖の上なら、最寄りの陸地方向へずらしてから地表を取る。
            // ⚠️ 生成時点の水位ではなく「最大水位」で判定される（FindDryWorldDirection の中身）。
            //    緑化が進むと水位が上がるので、生成時の水位で判定すると後から水没する。
            Vector3 dir = direction.normalized;
            if (_terrainApplier != null)
            {
                dir = _terrainApplier.FindDryWorldDirection(dir).normalized;
            }

            // 起伏の最大値ぶん外側から探す。地形は半径50に対し 50.085〜55.609 の範囲にある。
            Vector3 probe = planetCenter + dir * (radius * 1.25f);
            Vector3 vertex = planet.GetNearestMeshVertex(probe);

            // 頂点が取れないケース（メッシュ未生成など）は球面上の点で代替する。
            if (vertex == Vector3.zero) return planetCenter + dir * radius;
            return vertex;
        }

        /// <summary>地表の法線に沿って立たせ、向きだけランダムに振る。</summary>
        private static Quaternion BuildSurfaceRotation(
            PlanetCtrl planet, Vector3 planetCenter, Vector3 position, System.Random rng)
        {
            Vector3 up = planet.GetSurfaceNormal(position);
            if (up.sqrMagnitude < 0.001f) up = (position - planetCenter).normalized;

            Vector3 forward = Vector3.Cross(up, Vector3.up);
            if (forward.sqrMagnitude < 0.001f) forward = Vector3.Cross(up, Vector3.right);
            forward.Normalize();

            Quaternion align = Quaternion.LookRotation(forward, up);
            return align * Quaternion.AngleAxis((float)rng.NextDouble() * 360f, Vector3.up);
        }

        /// <summary>緯度経度を惑星中心からの方向ベクトルに変換する。</summary>
        public static Vector3 LatLonToDirection(float latitudeDeg, float longitudeDeg)
        {
            float lat = latitudeDeg * Mathf.Deg2Rad;
            float lon = longitudeDeg * Mathf.Deg2Rad;
            float cosLat = Mathf.Cos(lat);
            return new Vector3(
                cosLat * Mathf.Sin(lon),
                Mathf.Sin(lat),
                cosLat * Mathf.Cos(lon)).normalized;
        }
    }
}

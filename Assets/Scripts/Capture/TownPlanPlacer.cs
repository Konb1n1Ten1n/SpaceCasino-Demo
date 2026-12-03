using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEngine;
using SpaceCasino.PlanetEnvironment.HomePlanet;

namespace SpaceCasino.Capture
{
    /// <summary>
    /// 街の設計図（SVG）を読んで、惑星表面へ建築オブジェクトを配置する。
    ///
    /// 設計図は townplan.py が生成し、Assets/SOdata/Environment/TownPlan.svg.txt に置かれる。
    /// 各要素は data-idx（BuildObjectData.DataIndex）・data-stage・data-x・data-y・data-rot を持つ。
    /// 座標はローカル接平面のメートルで、原点が街の中心、+X が東、+Y が北。
    ///
    /// 設計図の時点で 2D の重なりは 0 件であることが検証済みなので、
    /// ここでの実行時判定は「シーンに元からある木」や地形起因の弾かれを拾う安全網として働く。
    /// </summary>
    public static class TownPlanPlacer
    {
        /// <summary>建築オブジェクトのレイヤー（PlanetCtrl の配置判定と同じ）。</summary>
        private const int BuildObjectLayer = 16;

        /// <summary>OverlapBox の結果を受けるバッファ。</summary>
        private static readonly Collider[] OverlapBuffer = new Collider[16];

        private static readonly Regex ElementPattern = new Regex(
            "data-idx=\"(?<idx>-?\\d+)\"\\s+data-stage=\"(?<stage>\\d+)\"\\s+" +
            "data-x=\"(?<x>-?[\\d.]+)\"\\s+data-y=\"(?<y>-?[\\d.]+)\"\\s+data-rot=\"(?<rot>-?[\\d.]+)\"",
            RegexOptions.Compiled);

        /// <summary>設計図から読み取った1要素。</summary>
        public struct PlanEntry
        {
            public int DataIndex;
            public int Stage;
            public float PlanX;
            public float PlanY;
            public float Rotation;
        }

        /// <summary>設計図をパースする。</summary>
        public static List<PlanEntry> Parse(string svg)
        {
            var entries = new List<PlanEntry>();
            if (string.IsNullOrEmpty(svg)) return entries;

            foreach (Match m in ElementPattern.Matches(svg))
            {
                entries.Add(new PlanEntry
                {
                    DataIndex = int.Parse(m.Groups["idx"].Value),
                    Stage = int.Parse(m.Groups["stage"].Value),
                    PlanX = float.Parse(m.Groups["x"].Value),
                    PlanY = float.Parse(m.Groups["y"].Value),
                    Rotation = float.Parse(m.Groups["rot"].Value)
                });
            }
            return entries;
        }

        /// <summary>
        /// 指定段階までの要素を惑星表面へ配置し、セーブデータを返す。
        /// </summary>
        /// <param name="entries">設計図の全要素。</param>
        /// <param name="stageIndex">この段階までの要素を配置する（累積）。</param>
        /// <param name="planet">配置先の惑星。</param>
        /// <param name="catalogue">DataIndex からプレハブを引くためのマスタDB。</param>
        /// <param name="centerLatitude">街の中心の緯度。</param>
        /// <param name="centerLongitude">街の中心の経度。</param>
        /// <param name="skipped">配置できずに飛ばした件数。</param>
        public static List<PlacedObjectSaveData> Place(
            List<PlanEntry> entries,
            int stageIndex,
            PlanetCtrl planet,
            BuildObjectInventory catalogue,
            float centerLatitude,
            float centerLongitude,
            out int skipped)
        {
            var results = new List<PlacedObjectSaveData>();
            skipped = 0;
            if (entries == null || planet == null || catalogue == null) return results;

            Vector3 planetCenter = planet.transform.position;
            float radius = Mathf.Max(1f, planet.PlanetRadius);

            // 街の中心と、そこでの接平面の基底（東・北）を作る。
            Vector3 centerDir = StoreCaptureSaveBuilder.LatLonToDirection(centerLatitude, centerLongitude);
            Vector3 east = Vector3.Cross(centerDir, Vector3.up);
            if (east.sqrMagnitude < 1e-6f) east = Vector3.Cross(centerDir, Vector3.right);
            east.Normalize();
            Vector3 north = Vector3.Cross(east, centerDir).normalized;

            HomePlanetTerrainApplier applier = planet.GetComponent<HomePlanetTerrainApplier>();
            if (applier == null) applier = Object.FindAnyObjectByType<HomePlanetTerrainApplier>();

            foreach (PlanEntry e in entries)
            {
                if (e.Stage > stageIndex) continue;

                BuildObjectData data = catalogue.FindByDataIndex(e.DataIndex);
                if (data == null || data.BuildObjPrefab == null)
                {
                    skipped++;
                    continue;
                }

                // 平面図の (x, y) を球面へ写す。
                // 中心からの距離を弧長とみなし、その方位へ中心方向を回す。
                float arc = Mathf.Sqrt(e.PlanX * e.PlanX + e.PlanY * e.PlanY);
                Vector3 worldDir;
                if (arc < 1e-4f)
                {
                    worldDir = centerDir;
                }
                else
                {
                    Vector3 tangent = (east * (e.PlanX / arc) + north * (e.PlanY / arc)).normalized;
                    float arcAngle = arc / radius;
                    worldDir = (centerDir * Mathf.Cos(arcAngle) + tangent * Mathf.Sin(arcAngle)).normalized;
                }

                // 湖の上には置かない。判定は最大水位基準なので段階が変わっても結果は同じ。
                if (applier != null) worldDir = applier.FindDryWorldDirection(worldDir).normalized;

                Vector3 position = planet.GetNearestMeshVertex(planetCenter + worldDir * (radius * 1.25f));
                if (position == Vector3.zero) position = planetCenter + worldDir * radius;

                Quaternion rotation = BuildRotation(planet, planetCenter, position, e.Rotation);

                // 設計図の位置に置けないとき（シーン初期配置の木などと干渉）、
                // すぐ近くの空き地へずらす。設計図からの位置ずれは出るが、
                // 街の密度が保てるほうを優先する。
                if (!IsPlaceable(data.BuildObjPrefab, position, rotation, planet)
                    && !TryRelocate(data.BuildObjPrefab, planet, planetCenter, radius,
                                    worldDir, east, north, applier, e.Rotation,
                                    ref position, ref rotation))
                {
                    skipped++;
                    continue;
                }

                results.Add(new PlacedObjectSaveData(
                    System.Guid.NewGuid().ToString(), e.DataIndex, position, rotation));
            }

            return results;
        }

        /// <summary>ずらし探索のリング数。1リングごとに RelocateStep だけ外へ広がる。</summary>
        private const int RelocateRings = 5;

        /// <summary>1リングあたりの距離（m）。</summary>
        private const float RelocateStep = 1.6f;

        /// <summary>1リングで試す方位の数。</summary>
        private const int RelocateSamplesPerRing = 10;

        /// <summary>
        /// 元の位置に置けないとき、同心円状に広げながら空き地を探す。
        /// 探索順は決定論的なので、同じ設計図なら毎回同じ場所に落ち着く。
        /// </summary>
        private static bool TryRelocate(
            GameObject prefab, PlanetCtrl planet, Vector3 planetCenter, float radius,
            Vector3 originDir, Vector3 east, Vector3 north,
            HomePlanetTerrainApplier applier, float planRotationDeg,
            ref Vector3 position, ref Quaternion rotation)
        {
            for (int ring = 1; ring <= RelocateRings; ring++)
            {
                float arc = ring * RelocateStep;
                float arcAngle = arc / radius;

                for (int sample = 0; sample < RelocateSamplesPerRing; sample++)
                {
                    float phi = sample * (360f / RelocateSamplesPerRing) * Mathf.Deg2Rad;
                    Vector3 tangent = (east * Mathf.Cos(phi) + north * Mathf.Sin(phi)).normalized;
                    Vector3 dir = (originDir * Mathf.Cos(arcAngle) + tangent * Mathf.Sin(arcAngle)).normalized;

                    if (applier != null) dir = applier.FindDryWorldDirection(dir).normalized;

                    Vector3 candidate = planet.GetNearestMeshVertex(planetCenter + dir * (radius * 1.25f));
                    if (candidate == Vector3.zero) continue;

                    Quaternion candidateRot = BuildRotation(planet, planetCenter, candidate, planRotationDeg);
                    if (IsPlaceable(prefab, candidate, candidateRot, planet))
                    {
                        position = candidate;
                        rotation = candidateRot;
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>地表の法線に沿って立たせ、設計図の向きぶんだけ回す。</summary>
        private static Quaternion BuildRotation(
            PlanetCtrl planet, Vector3 planetCenter, Vector3 position, float planRotationDeg)
        {
            Vector3 up = planet.GetSurfaceNormal(position);
            if (up.sqrMagnitude < 1e-6f) up = (position - planetCenter).normalized;

            Vector3 forward = Vector3.Cross(up, Vector3.up);
            if (forward.sqrMagnitude < 1e-6f) forward = Vector3.Cross(up, Vector3.right);
            forward.Normalize();

            return Quaternion.LookRotation(forward, up) * Quaternion.AngleAxis(planRotationDeg, Vector3.up);
        }

        /// <summary>
        /// ゲーム本体と同じ配置判定を通す。
        /// プレハブを一時生成して PlanetCtrl から判定ボックスを取り、
        /// 建築オブジェクトのレイヤーに対して OverlapBox する。
        /// </summary>
        private static bool IsPlaceable(
            GameObject prefab, Vector3 position, Quaternion rotation, PlanetCtrl planet)
        {
            GameObject probe = Object.Instantiate(prefab, position, rotation);
            probe.hideFlags = HideFlags.HideAndDontSave;

            try
            {
                if (!planet.TryGetBuildPlacementObjectValidationBox(
                        probe, out Vector3 center, out Vector3 _, out Vector3 halfExtents, out Quaternion boxRot))
                {
                    // 判定ボックスが取れない物（地面デカールなど）は素通しでよい。
                    return true;
                }

                // 自分自身のコライダーは無視したいので、判定の前に非アクティブにする。
                probe.SetActive(false);

                int count = Physics.OverlapBoxNonAlloc(
                    center, halfExtents, OverlapBuffer, boxRot,
                    1 << BuildObjectLayer, QueryTriggerInteraction.Collide);

                return count == 0;
            }
            finally
            {
                Object.DestroyImmediate(probe);
            }
        }
    }
}

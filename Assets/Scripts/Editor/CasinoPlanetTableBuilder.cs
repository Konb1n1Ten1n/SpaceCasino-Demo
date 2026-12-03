#if UNITY_EDITOR

using System.Collections.Generic;
using System.Text;
using SpaceCasino.Casino;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// カジノ惑星のゲーム卓を CasinoPlanetTableLayout の定義から一括生成・検証・削除する。
/// エディット中のみ動作する。
/// </summary>
public static class CasinoPlanetTableBuilder
{
    private const string MenuRoot = "Tools/SpaceCasino/Casino Planet Tables/";
    private const string UndoGroupName = "カジノ惑星 卓の一括生成";

    // 生成した卓の情報（検証に使う）
    private struct PlacedTable
    {
        public string Name;
        public Vector2 Footprint;
        public MeshCollider HallFloor;
        public Transform Transform;
        public Vector3 FootprintOffset;
        public Vector3 FootprintCenter => Transform.position + FootprintOffset;
        public string FloorName;
        public float FloorRadius;
    }

    [MenuItem(MenuRoot + "卓を一括生成", false, 10)]
    public static void BuildTables()
    {
        Transform tablesRoot = ResolveTablesRoot(true);
        if (tablesRoot == null) return;

        Undo.SetCurrentGroupName(UndoGroupName);
        int undoGroup = Undo.GetCurrentGroup();

        // 既存の生成物を消してから作り直す（レイアウトを変えたときの二重生成を防ぐ）
        for (int i = tablesRoot.childCount - 1; i >= 0; i--)
            Undo.DestroyObjectImmediate(tablesRoot.GetChild(i).gameObject);

        var placed = new List<PlacedTable>();
        int failed = 0;

        for (int i = 0; i < CasinoPlanetTableLayout.Entries.Length; i++)
        {
            CasinoTableEntry entry = CasinoPlanetTableLayout.Entries[i];

            if (!TryProbeFloor(
                    CasinoPlanetTableLayout.ToDirection(entry.Latitude, entry.Longitude),
                    entry.FloorName, entry.FloorRadius, out Vector3 groundPoint))
            {
                Debug.LogError(
                    $"[CasinoPlanetTableBuilder] {entry.Name}: 床 {entry.FloorName} " +
                    $"(|v|={entry.FloorRadius:F2}) にヒットしませんでした。スキップします。");
                failed++;
                continue;
            }

            string prefabPath = CasinoPlanetTableLayout.GetPrefabPath(entry.Kind);
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab == null)
            {
                Debug.LogError($"[CasinoPlanetTableBuilder] プレハブが見つかりません: {prefabPath}");
                failed++;
                continue;
            }

            // プレハブ接続を保つため PrefabUtility.InstantiatePrefab を使う
            // （Object.Instantiate では接続が切れる）
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, tablesRoot);
            instance.name = entry.Name;
            Undo.RegisterCreatedObjectUndo(instance, UndoGroupName);

            instance.transform.SetPositionAndRotation(
                groundPoint, CasinoPlanetTableLayout.ToRotation(groundPoint, entry.Yaw));

            // スケールは実寸バリアント側に焼き込み済みのため、ここでは触らない

            // レイヤーは変更しない（インタラクトのレイキャスト対象そのもののため）
            // PlacedObjectMarker タグも付けない（建築物復元で全消失するため）

            AttachTableLight(instance, entry.Kind);

            placed.Add(new PlacedTable
            {
                Name = entry.Name,
                Footprint = CasinoPlanetTableLayout.GetFootprint(entry.Kind),
                Transform = instance.transform,
                FloorName = entry.FloorName,
                FloorRadius = entry.FloorRadius,
            });
        }

        // マルチ用ブリッジを付与して CasinoTableSession まで配線する（スロットは対象外）
        int addedBridges = 0;
        int wiredFields = 0;
        CasinoPlanetDevPlacementWindow.AttachNetworkBridges(
            tablesRoot.gameObject, ref addedBridges, ref wiredFields);

        // 生成したコライダーを物理シーンへ反映してから検証する
        Physics.SyncTransforms();

        Undo.CollapseUndoOperations(undoGroup);
        EditorSceneManager.MarkSceneDirty(tablesRoot.gameObject.scene);

        Debug.Log(
            $"[CasinoPlanetTableBuilder] 卓を生成しました: 成功 {placed.Count} 台 / 失敗 {failed} 台 / " +
            $"ブリッジ追加 {addedBridges} 件 / 参照配線 {wiredFields} 件");

        ReportValidation(placed);
    }

    [MenuItem(MenuRoot + "配置を検証", false, 11)]
    public static void ValidateTables()
    {
        Transform tablesRoot = ResolveTablesRoot(false);
        if (tablesRoot == null) return;

        Physics.SyncTransforms();

        var placed = new List<PlacedTable>();
        for (int i = 0; i < CasinoPlanetTableLayout.Entries.Length; i++)
        {
            CasinoTableEntry entry = CasinoPlanetTableLayout.Entries[i];
            Transform child = tablesRoot.Find(entry.Name);
            if (child == null)
            {
                Debug.LogWarning($"[CasinoPlanetTableBuilder] {entry.Name} がシーンにありません。");
                continue;
            }
            placed.Add(new PlacedTable
            {
                Name = entry.Name,
                Footprint = CasinoPlanetTableLayout.GetFootprint(entry.Kind),
                Transform = child,
                FloorName = entry.FloorName,
                FloorRadius = entry.FloorRadius,
            });
        }
        Collider hallWalls = AddHallTables(tablesRoot.parent, placed);
        ReportValidation(placed, hallWalls);
    }

    [MenuItem(MenuRoot + "生成した卓を削除", false, 12)]
    public static void ClearTables()
    {
        Transform tablesRoot = ResolveTablesRoot(false);
        if (tablesRoot == null) return;

        Undo.SetCurrentGroupName("カジノ惑星 卓の削除");
        int undoGroup = Undo.GetCurrentGroup();
        int removed = tablesRoot.childCount;
        for (int i = tablesRoot.childCount - 1; i >= 0; i--)
            Undo.DestroyObjectImmediate(tablesRoot.GetChild(i).gameObject);
        Undo.CollapseUndoOperations(undoGroup);
        EditorSceneManager.MarkSceneDirty(tablesRoot.gameObject.scene);

        Debug.Log($"[CasinoPlanetTableBuilder] 卓を {removed} 台削除しました。" +
                  "CasinoTableSession は Mirror の index 同期のため削除していません。");
    }

    // ===================== 内部処理 =====================

    private static Collider AddHallTables(Transform planet, List<PlacedTable> placed)
    {
        Transform hall = planet.Find("RouletteCrownHall");
        Transform tables = hall != null ? hall.Find("Tables") : null;
        if (tables == null)
        {
            Debug.LogWarning("[CasinoPlanetTableBuilder] ルーレット館の卓の親オブジェクトが見つかりません。");
            return null;
        }

        Transform floor = planet.Find("mdl_CasinoPlanet_Terrain/RouletteHallFloor");
        MeshCollider floorCollider = null;
        if (floor == null || !floor.TryGetComponent(out floorCollider))
            Debug.LogWarning("[CasinoPlanetTableBuilder] ルーレット館の床の当たり判定が見つかりません。");

        const int expectedCountPerKind = 4;
        int legacyCount = 0;
        int orbitCount = 0;
        foreach (Transform table in tables.GetComponentsInChildren<Transform>(false))
        {
            if (table == tables || !table.gameObject.activeInHierarchy) continue;

            bool isOrbit = table.TryGetComponent(out OrbitRouletteTable orbit);
            bool isLegacy = table.TryGetComponent(out RouletteCtrl legacy);
            if (!isOrbit && !isLegacy) continue;

            Behaviour controller = isOrbit ? orbit : legacy;
            if (!controller.enabled)
                Debug.LogWarning($"[CasinoPlanetTableBuilder] {table.name} の操作コンポーネントが無効です。");
            else if (isOrbit) orbitCount++;
            else legacyCount++;
            if (floorCollider == null) continue;

            var placement = new PlacedTable
            {
                Name = table.name,
                Footprint = CasinoPlanetTableLayout.GetFootprint(CasinoTableKind.Roulette),
                Transform = table,
                HallFloor = floorCollider,
            };
            if (isOrbit)
            {
                Transform top = table.Find("R09-2/R09-2_Tabletop");
                if (top == null || !top.TryGetComponent(out MeshFilter filter) || filter.sharedMesh == null)
                {
                    Debug.LogWarning($"[CasinoPlanetTableBuilder] {table.name} の天板メッシュが見つからないため、卓の配置を検証できません。");
                    continue;
                }
                Bounds bounds = filter.sharedMesh.bounds;
                placement.FootprintOffset = Vector3.ProjectOnPlane(top.TransformPoint(bounds.center) - table.position, table.up);
                Vector3 sizeX = top.TransformVector(Vector3.right * bounds.size.x);
                Vector3 sizeY = top.TransformVector(Vector3.up * bounds.size.y);
                Vector3 sizeZ = top.TransformVector(Vector3.forward * bounds.size.z);
                float ProjectedSize(Vector3 axis) => Mathf.Abs(Vector3.Dot(axis, sizeX))
                                                   + Mathf.Abs(Vector3.Dot(axis, sizeY))
                                                   + Mathf.Abs(Vector3.Dot(axis, sizeZ));
                placement.Footprint = new Vector2(ProjectedSize(table.right), ProjectedSize(table.forward));
            }
            placed.Add(placement);
        }

        if (legacyCount != expectedCountPerKind || orbitCount != expectedCountPerKind)
            Debug.LogWarning($"[CasinoPlanetTableBuilder] ルーレット館は旧卓 {legacyCount} 台、新卓 {orbitCount} 台です。各 {expectedCountPerKind} 台にしてください。");

        if (floorCollider == null) return null;

        Transform walls = hall.Find("COL_HallWalls");
        if (walls != null && walls.TryGetComponent(out Collider wallCollider))
            return wallCollider;

        Debug.LogWarning("[CasinoPlanetTableBuilder] ルーレット館の壁の当たり判定が見つかりません。");
        return null;
    }

    /// <summary>PlanetCasino_Terrain/CasinoTables を取得する。createIfMissing で無ければ作る</summary>
    private static Transform ResolveTablesRoot(bool createIfMissing)
    {
        GameObject planetRoot = null;
        GameObject[] all = Object.FindObjectsByType<GameObject>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < all.Length; i++)
        {
            if (all[i].name != CasinoPlanetTableLayout.PlanetRootName) continue;
            planetRoot = all[i];
            break;
        }
        if (planetRoot == null)
        {
            Debug.LogError(
                $"[CasinoPlanetTableBuilder] {CasinoPlanetTableLayout.PlanetRootName} が " +
                "シーンに見つかりません。HomeScene を開いてから実行してください。");
            return null;
        }

        // 惑星中心が想定とずれていたら座標が全部ずれるので必ず検証する
        float centerError = Vector3.Distance(
            planetRoot.transform.position, CasinoPlanetTableLayout.PlanetCenter);
        if (centerError > 0.01f)
        {
            Debug.LogError(
                $"[CasinoPlanetTableBuilder] {CasinoPlanetTableLayout.PlanetRootName} の位置が " +
                $"想定 {CasinoPlanetTableLayout.PlanetCenter} と {centerError:F3}m ずれています。中止します。");
            return null;
        }

        Transform tablesRoot = planetRoot.transform.Find(CasinoPlanetTableLayout.TablesRootName);
        if (tablesRoot == null)
        {
            if (!createIfMissing)
            {
                Debug.LogError(
                    $"[CasinoPlanetTableBuilder] {CasinoPlanetTableLayout.TablesRootName} が見つかりません。");
                return null;
            }
            var go = new GameObject(CasinoPlanetTableLayout.TablesRootName);
            Undo.RegisterCreatedObjectUndo(go, UndoGroupName);
            go.transform.SetParent(planetRoot.transform, false);
            tablesRoot = go.transform;
        }
        return tablesRoot;
    }

    /// <summary>
    /// 指定方向へ床のレイキャストを行い、床メッシュ名と |v| が一致するヒットの座標を返す。
    /// NPC ナビ用の COL_Nav_* は床より数cm上にあるため除外する。
    /// </summary>
    private static bool TryProbeFloor(
        Vector3 direction, string floorName, float floorRadius, out Vector3 groundPoint)
    {
        groundPoint = Vector3.zero;
        Vector3 origin = CasinoPlanetTableLayout.PlanetCenter
                         + direction * CasinoPlanetTableLayout.ProbeStartRadius;

        RaycastHit[] hits = Physics.RaycastAll(
            origin, -direction, CasinoPlanetTableLayout.ProbeDistance, ~0, QueryTriggerInteraction.Ignore);

        for (int i = 0; i < hits.Length; i++)
        {
            if (hits[i].collider.gameObject.name != floorName) continue;
            float radius = (hits[i].point - CasinoPlanetTableLayout.PlanetCenter).magnitude;
            // 床の側面・裾を拾わないよう上面だけに絞る
            if (Mathf.Abs(radius - floorRadius) > CasinoPlanetTableLayout.FloorRadiusTolerance) continue;
            groundPoint = hits[i].point;
            return true;
        }
        return false;
    }

    /// <summary>卓ローカルライトを子として付ける。ルート scale を打ち消してワールド値を合わせる</summary>
    private static void AttachTableLight(GameObject tableRoot, CasinoTableKind kind)
    {
        CasinoTableLightSetting setting = CasinoPlanetTableLayout.GetLightSetting(kind);

        var lightObject = new GameObject(CasinoPlanetTableLayout.TableLightObjectName);
        Undo.RegisterCreatedObjectUndo(lightObject, UndoGroupName);
        lightObject.transform.SetParent(tableRoot.transform, false);

        // PlayCard_Table はルート scale が 0.5 なので、ローカル値をワールド値へ換算する
        float scale = tableRoot.transform.lossyScale.y;
        if (Mathf.Abs(scale) < 1e-4f) scale = 1f;

        lightObject.transform.localPosition = new Vector3(0f, setting.WorldHeight / scale, 0f);

        Light light = lightObject.AddComponent<Light>();
        light.type = LightType.Point;
        light.shadows = LightShadows.None;
        light.color = CasinoPlanetTableLayout.TableLightColor;
        light.range = setting.WorldRange / scale;
        light.intensity = setting.IdleIntensity;

        CasinoTableLight tableLight = lightObject.AddComponent<CasinoTableLight>();
        var serialized = new SerializedObject(tableLight);
        SetObjectProperty(serialized, "m_Light", light);
        SetFloatProperty(serialized, "m_IdleIntensity", setting.IdleIntensity);
        SetFloatProperty(serialized, "m_PlayIntensity", setting.PlayIntensity);
        serialized.ApplyModifiedProperties();
        EditorUtility.SetDirty(tableLight);
    }

    private static void SetObjectProperty(SerializedObject serialized, string name, Object value)
    {
        SerializedProperty property = serialized.FindProperty(name);
        if (property != null) property.objectReferenceValue = value;
    }

    private static void SetFloatProperty(SerializedObject serialized, string name, float value)
    {
        SerializedProperty property = serialized.FindProperty(name);
        if (property != null) property.floatValue = value;
    }

    /// <summary>配置の妥当性（床への載り・装飾との距離・卓どうしの距離）を計測してログに出す</summary>
    private static void ReportValidation(List<PlacedTable> placed, Collider hallWalls = null)
    {
        if (placed.Count == 0)
        {
            Debug.LogWarning("[CasinoPlanetTableBuilder] 検証対象の卓がありません。");
            return;
        }

        // 既存装飾（pfb_ で始まる Renderer）を円で近似して集める
        var decorations = new List<(string Name, Vector3 Center, float Radius)>();
        Renderer[] renderers = Object.FindObjectsByType<Renderer>(
            FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer renderer = renderers[i];
            if (!renderer.gameObject.name.StartsWith("pfb_")) continue;
            // 床の発光リングは平面装飾なので干渉対象から除く
            if (renderer.gameObject.name.Contains("Line_Ring")) continue;
            Vector3 offset = renderer.bounds.center - CasinoPlanetTableLayout.PlanetCenter;
            if (offset.magnitude > 112f) continue;
            decorations.Add((
                renderer.gameObject.name,
                renderer.bounds.center,
                Mathf.Max(renderer.bounds.size.x, renderer.bounds.size.z) * 0.5f));
        }

        var log = new StringBuilder();
        log.AppendLine("[CasinoPlanetTableBuilder] 配置検証");

        float worstClearance = float.MaxValue;
        float worstWallClearance = float.PositiveInfinity;
        string nearestWallTable = "-";
        int cornerFailures = 0;

        for (int i = 0; i < placed.Count; i++)
        {
            PlacedTable table = placed[i];
            Vector2 footprint = table.Footprint;
            float halfX = footprint.x * 0.5f;
            float halfZ = footprint.y * 0.5f;
            Vector3 position = table.FootprintCenter;
            Vector3 up = (position - CasinoPlanetTableLayout.PlanetCenter).normalized;
            Vector3 axisX = table.Transform.right;
            Vector3 axisZ = table.Transform.forward;

            // フットプリント四隅が床の上にあるか
            int outside = 0;
            for (int sx = -1; sx <= 1; sx += 2)
            for (int sz = -1; sz <= 1; sz += 2)
            {
                Vector3 corner = position + axisX * (halfX * sx) + axisZ * (halfZ * sz);
                Vector3 dir = (corner - CasinoPlanetTableLayout.PlanetCenter).normalized;
                bool supported = table.HallFloor != null
                    ? table.HallFloor.Raycast(new Ray(corner + up * 2f, -up), out RaycastHit hit, 4f)
                      && Mathf.Abs(hit.distance - 2f) <= CasinoPlanetTableLayout.FloorRadiusTolerance
                    : TryProbeFloor(dir, table.FloorName, table.FloorRadius, out _);
                if (!supported) outside++;
            }
            cornerFailures += outside;

            // 装飾との最小距離
            float nearest = float.MaxValue;
            string nearestName = "-";
            for (int d = 0; d < decorations.Count; d++)
            {
                Vector3 relative = decorations[d].Center - position;
                float localY = Vector3.Dot(relative, up);
                if (Mathf.Abs(localY) > 8f) continue;
                float clampedX = Mathf.Max(0f, Mathf.Abs(Vector3.Dot(relative, axisX)) - halfX);
                float clampedZ = Mathf.Max(0f, Mathf.Abs(Vector3.Dot(relative, axisZ)) - halfZ);
                float distance = Mathf.Sqrt(clampedX * clampedX + clampedZ * clampedZ)
                                 - decorations[d].Radius;
                if (distance >= nearest) continue;
                nearest = distance;
                nearestName = decorations[d].Name;
            }
            if (nearest < worstClearance) worstClearance = nearest;

            if (hallWalls != null && table.HallFloor != null)
            {
                float wallClearance = SampleHallWallClearance(table, hallWalls);
                if (wallClearance < worstWallClearance)
                {
                    worstWallClearance = wallClearance;
                    nearestWallTable = table.Name;
                }
            }

            float radius = (position - CasinoPlanetTableLayout.PlanetCenter).magnitude;
            log.AppendLine(
                $"   {table.Name,-13} |v|={radius,7:F3}  隅の床外れ={outside}  " +
                $"装飾クリアランス={nearest,6:F2}m ({nearestName})");
        }

        // 卓どうしの最小間隔
        float worstSeparation = float.MaxValue;
        string worstPair = "-";
        float worstHallSeparation = float.MaxValue;
        string worstHallPair = "-";
        for (int i = 0; i < placed.Count; i++)
        for (int j = i + 1; j < placed.Count; j++)
        {
            float separation = Mathf.Min(
                RectDistance(placed[i], placed[j]), RectDistance(placed[j], placed[i]));
            bool hallPair = placed[i].HallFloor != null && placed[j].HallFloor != null;
            if (hallPair && separation < worstHallSeparation)
            {
                worstHallSeparation = separation;
                worstHallPair = $"{placed[i].Name} ↔ {placed[j].Name}";
            }
            if (!hallPair && separation < worstSeparation)
            {
                worstSeparation = separation;
                worstPair = $"{placed[i].Name} ↔ {placed[j].Name}";
            }
        }

        log.AppendLine($"   ---- 隅の床外れ 合計 = {cornerFailures}（0 が正常）");
        log.AppendLine($"   ---- 装飾との最小クリアランス = {worstClearance:F2}m（0.70m 以上が正常）");
        if (worstSeparation < float.MaxValue)
            log.AppendLine($"   ---- 卓どうしの最小間隔 = {worstSeparation:F2}m ({worstPair})（1.80m 以上が正常）");

        // プレイヤーの歩行判定の直径 0.80m に余裕を加える。
        const float hallMinSeparation = 1.30f;
        if (worstHallSeparation < float.MaxValue)
            log.AppendLine($"   ---- 館内の卓どうしの最小間隔 = {worstHallSeparation:F2}m ({worstHallPair})（{hallMinSeparation:F2}m 以上が正常）");

        const float wallMinClearance = 0.70f;
        if (!float.IsPositiveInfinity(worstWallClearance))
            log.AppendLine($"   ---- 館内の壁との最小間隔（概算）= {worstWallClearance:F2}m ({nearestWallTable})（{wallMinClearance:F2}m 以上が目安）");

        if (cornerFailures > 0 || worstClearance < 0.70f || worstSeparation < 1.80f ||
            worstHallSeparation < hallMinSeparation || worstWallClearance < wallMinClearance)
            Debug.LogWarning(log.ToString());
        else
            Debug.Log(log.ToString());
    }

    /// <summary>卓の中心から水平にレイを放ち、卓の縁から壁までの間隔を概算する。</summary>
    private static float SampleHallWallClearance(PlacedTable table, Collider walls)
    {
        const int directions = 64;
        Vector2 half = table.Footprint * 0.5f;
        Transform pose = table.Transform;
        Vector3 center = table.FootprintCenter + pose.up * 0.50f;
        float closest = float.PositiveInfinity;
        for (int i = 0; i < directions; i++)
        {
            float angle = i * 2f * Mathf.PI / directions;
            float x = Mathf.Cos(angle);
            float z = Mathf.Sin(angle);
            float edge = Mathf.Min(half.x / Mathf.Abs(x), half.y / Mathf.Abs(z));
            Vector3 direction = pose.right * x + pose.forward * z;
            if (walls.Raycast(new Ray(center, direction), out RaycastHit hit, edge + 2f))
                closest = Mathf.Min(closest, hit.distance - edge);
        }

        return closest;
    }

    /// <summary>a の四隅から b の矩形までの最短距離</summary>
    private static float RectDistance(PlacedTable a, PlacedTable b)
    {
        Vector2 fa = a.Footprint;
        Vector2 fb = b.Footprint;
        Vector3 pa = a.FootprintCenter;
        Vector3 pb = b.FootprintCenter;
        Vector3 bx = b.Transform.right;
        Vector3 bz = b.Transform.forward;

        float minimum = float.MaxValue;
        for (int sx = -1; sx <= 1; sx += 2)
        for (int sz = -1; sz <= 1; sz += 2)
        {
            Vector3 corner = pa + a.Transform.right * (fa.x * 0.5f * sx)
                                + a.Transform.forward * (fa.y * 0.5f * sz);
            Vector3 relative = corner - pb;
            float clampedX = Mathf.Max(0f, Mathf.Abs(Vector3.Dot(relative, bx)) - fb.x * 0.5f);
            float clampedZ = Mathf.Max(0f, Mathf.Abs(Vector3.Dot(relative, bz)) - fb.y * 0.5f);
            float distance = Mathf.Sqrt(clampedX * clampedX + clampedZ * clampedZ);
            if (distance < minimum) minimum = distance;
        }
        return minimum;
    }
}

#endif

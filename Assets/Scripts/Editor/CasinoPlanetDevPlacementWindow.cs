#if UNITY_EDITOR

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using SpaceCasino.Casino;
using SpaceCasino.Network;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditorInternal;
using UnityEngine;

/// <summary>
/// カジノ惑星（mdl_PlanetCasino）の球面へ任意の Prefab を自由配置する開発者専用ツール。
/// エディット中のみ動作し、Play Mode 用のランタイム機能は持たない。
/// </summary>
public sealed class CasinoPlanetDevPlacementWindow : EditorWindow
{
    private const string PlanetObjectName = "mdl_PlanetCasino";
    private const string ContainerName = "DevPlacedObjects";
    private const string LayoutFolderPath = "Assets/SOdata/CasinoPlanetLayouts";
    private const string UndoGroupName = "カジノ惑星 開発配置";

    // 惑星参照
    private PlanetCtrl _planet;

    // 配置設定
    private GameObject _prefabToPlace;
    private LayerMask _obstacleLayers;
    private bool _registerAsObstacle = true;
    private bool _autoAttachNetworkBridge = true;
    private float _defaultScale = 1f;
    private float _defaultSurfaceInset;
    private float _gridSnapDegrees; // 0 でスナップ無効

    // 配置モード
    private bool _placementMode;

    // 選択中オブジェクトの数値編集用
    private float _selectedLatitude;
    private float _selectedLongitude;
    private float _selectedSurfaceInset;
    private float _selectedYaw;
    private float _selectedScale = 1f;
    private Transform _cachedSelection;

    // レイアウト入出力
    private bool _clearBeforeLoad = true;

    private Vector2 _scroll;

    [Serializable]
    private sealed class LayoutEntry
    {
        public string Name;
        public string PrefabGuid;
        public float Latitude;
        public float Longitude;
        public float SurfaceInset;
        public float Yaw;
        public float Scale;
        public bool IsObstacle;
    }

    [Serializable]
    private sealed class LayoutFile
    {
        public string PlanetName;
        public float PlanetRadius;
        public List<LayoutEntry> Entries = new List<LayoutEntry>();
    }

    [MenuItem("Tools/SpaceCasino/Casino Planet Dev Placement")]
    private static void OpenWindow()
    {
        GetWindow<CasinoPlanetDevPlacementWindow>("惑星配置ツール");
    }

    private void OnEnable()
    {
        SceneView.duringSceneGui += OnSceneGUI;
        ResolvePlanet();
        ResolveObstacleLayers();
    }

    private void OnDisable()
    {
        SceneView.duringSceneGui -= OnSceneGUI;
        _placementMode = false;
    }

    private void OnSelectionChange()
    {
        Repaint();
    }

    private void ResolvePlanet()
    {
        if (_planet != null) return;

        PlanetCtrl[] planets = UnityEngine.Object.FindObjectsByType<PlanetCtrl>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < planets.Length; i++)
        {
            if (planets[i] != null && planets[i].gameObject.name == PlanetObjectName)
            {
                _planet = planets[i];
                return;
            }
        }

        // 名前で見つからない場合は静的惑星フラグで拾う
        for (int i = 0; i < planets.Length; i++)
        {
            if (planets[i] != null && planets[i].IsStaticPlanet)
            {
                _planet = planets[i];
                return;
            }
        }
    }

    private bool TryGetPlanetSphere(out Vector3 center, out float radius)
    {
        center = Vector3.zero;
        radius = 0f;
        if (_planet == null) return false;

        SphereCollider sphere = null;
        SerializedObject serialized = new SerializedObject(_planet);
        SerializedProperty property = serialized.FindProperty("_planetCollider");
        if (property != null) sphere = property.objectReferenceValue as SphereCollider;
        if (sphere == null) _planet.TryGetComponent(out sphere);
        if (sphere == null) return false;

        center = sphere.transform.TransformPoint(sphere.center);
        Vector3 lossyScale = sphere.transform.lossyScale;
        float scale = Mathf.Max(
            Mathf.Abs(lossyScale.x),
            Mathf.Max(Mathf.Abs(lossyScale.y), Mathf.Abs(lossyScale.z)));
        radius = sphere.radius * scale;
        return radius > 0f;
    }

    private void ResolveObstacleLayers()
    {
        if (_planet == null) return;

        SphericalPathfinder[] pathfinders = UnityEngine.Object.FindObjectsByType<SphericalPathfinder>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < pathfinders.Length; i++)
        {
            SphericalPathfinder pathfinder = pathfinders[i];
            if (pathfinder == null) continue;
            if (pathfinder.Planet != _planet
                && !pathfinder.transform.IsChildOf(_planet.transform)) continue;

            SerializedProperty property =
                new SerializedObject(pathfinder).FindProperty("_obstacleLayers");
            if (property != null) _obstacleLayers = property.intValue;
            return;
        }
    }

    private Transform GetOrCreateContainer()
    {
        if (_planet == null) return null;

        Transform container = _planet.transform.Find(ContainerName);
        if (container != null) return container;

        GameObject created = new GameObject(ContainerName);
        Undo.RegisterCreatedObjectUndo(created, UndoGroupName);
        Undo.SetTransformParent(created.transform, _planet.transform, UndoGroupName);
        created.transform.localPosition = Vector3.zero;
        created.transform.localRotation = Quaternion.identity;
        created.transform.localScale = Vector3.one;
        return created.transform;
    }

    private static Vector3 LatLonToNormal(float latitudeDegrees, float longitudeDegrees)
    {
        float latitudeRadians = latitudeDegrees * Mathf.Deg2Rad;
        float longitudeRadians = longitudeDegrees * Mathf.Deg2Rad;
        return new Vector3(
            Mathf.Cos(latitudeRadians) * Mathf.Cos(longitudeRadians),
            Mathf.Sin(latitudeRadians),
            Mathf.Cos(latitudeRadians) * Mathf.Sin(longitudeRadians)).normalized;
    }

    private static void NormalToLatLon(
        Vector3 normal, out float latitudeDegrees, out float longitudeDegrees)
    {
        Vector3 n = normal.normalized;
        latitudeDegrees = Mathf.Asin(Mathf.Clamp(n.y, -1f, 1f)) * Mathf.Rad2Deg;
        longitudeDegrees = Mathf.Atan2(n.z, n.x) * Mathf.Rad2Deg;
    }

    private float ExtractYaw(Transform target, Vector3 normal)
    {
        Quaternion surfaceRotation = Quaternion.FromToRotation(Vector3.up, normal);
        Quaternion delta = target.rotation * Quaternion.Inverse(surfaceRotation);
        delta.ToAngleAxis(out float angle, out Vector3 axis);
        if (float.IsNaN(axis.x) || axis.sqrMagnitude < 1e-6f) return 0f;
        if (Vector3.Dot(axis, normal) < 0f) angle = -angle;
        while (angle > 180f) angle -= 360f;
        while (angle < -180f) angle += 360f;
        return angle;
    }

    private void ApplySurfaceTransform(
        Transform target, float latitude, float longitude,
        float surfaceInset, float yaw, float scale)
    {
        if (!TryGetPlanetSphere(out Vector3 center, out float radius)) return;

        Vector3 normal = LatLonToNormal(latitude, longitude);
        Undo.RecordObject(target, UndoGroupName);
        target.position = center + normal * (radius - surfaceInset);
        target.rotation = Quaternion.AngleAxis(yaw, normal)
                        * Quaternion.FromToRotation(Vector3.up, normal);
        target.localScale = Vector3.one * scale;
    }

    private float SnapDegrees(float value)
    {
        if (_gridSnapDegrees <= 0f) return value;
        return Mathf.Round(value / _gridSnapDegrees) * _gridSnapDegrees;
    }

    private void ApplyObstacleSetting(GameObject target, bool isObstacle)
    {
        if (target == null) return;

        int obstacleLayer = FirstLayerInMask(_obstacleLayers);
        if (obstacleLayer < 0)
        {
            Debug.LogWarning("[CasinoPlanetDevPlacement] 障害物レイヤーが未設定のためレイヤー変更をスキップしました。");
            return;
        }

        int targetLayer = isObstacle ? obstacleLayer : FirstLayerOutsideMask(_obstacleLayers);
        Collider[] colliders = target.GetComponentsInChildren<Collider>(true);

        if (isObstacle && colliders.Length == 0)
        {
            // Collider が1つも無い場合のみ、MeshFilter を持つルートへ MeshCollider を付与する
            if (target.TryGetComponent<MeshFilter>(out MeshFilter meshFilter)
                && meshFilter.sharedMesh != null)
            {
                MeshCollider added = Undo.AddComponent<MeshCollider>(target);
                added.sharedMesh = meshFilter.sharedMesh;
                colliders = new Collider[] { added };
            }
            else
            {
                Debug.LogWarning(
                    $"[CasinoPlanetDevPlacement] Collider も MeshFilter も無いため障害物にできません: {target.name}");
                return;
            }
        }

        for (int i = 0; i < colliders.Length; i++)
        {
            GameObject colliderObject = colliders[i].gameObject;
            Undo.RecordObject(colliderObject, UndoGroupName);
            colliderObject.layer = targetLayer;
        }
    }

    private static int FirstLayerInMask(LayerMask mask)
    {
        for (int i = 0; i < 32; i++)
        {
            if ((mask.value & (1 << i)) != 0) return i;
        }

        return -1;
    }

    private static int FirstLayerOutsideMask(LayerMask mask)
    {
        for (int i = 0; i < 32; i++)
        {
            if ((mask.value & (1 << i)) == 0) return i;
        }

        return 0;
    }

    private bool IsObstacle(GameObject target)
    {
        Collider[] colliders = target.GetComponentsInChildren<Collider>(true);
        for (int i = 0; i < colliders.Length; i++)
        {
            if ((_obstacleLayers.value & (1 << colliders[i].gameObject.layer)) != 0) return true;
        }

        return false;
    }

    /// <summary>
    /// 既に他のブリッジから参照されている CasinoTableSession を集める。
    /// requestingBridge 自身の参照は「使用中」に数えない。
    /// </summary>
    private static HashSet<Component> CollectUsedSessions(Component requestingBridge)
    {
        HashSet<Component> used = new HashSet<Component>();
        CollectUsedSessionsFrom<ChinchiroNetworkBridge>(used, requestingBridge);
        CollectUsedSessionsFrom<RouletteNetworkBridge>(used, requestingBridge);
        CollectUsedSessionsFrom<PlayCardNetworkBridge>(used, requestingBridge);
        CollectUsedSessionsFrom<OrbitRouletteTable>(used, requestingBridge, "m_NetworkSession");
        return used;
    }

    private static void CollectUsedSessionsFrom<TBridge>(
        HashSet<Component> used, Component requestingBridge, string sessionProperty = "m_Session")
        where TBridge : Component
    {
        TBridge[] bridges = UnityEngine.Object.FindObjectsByType<TBridge>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < bridges.Length; i++)
        {
            if (bridges[i] == null || bridges[i] == requestingBridge) continue;

            SerializedProperty property =
                new SerializedObject(bridges[i]).FindProperty(sessionProperty);
            if (property != null
                && property.objectReferenceValue is Component session)
            {
                used.Add(session);
            }
        }
    }

    /// <summary>
    /// 未使用の CasinoTableSession を返す。空きが無ければ PlanetNetworkSync へ新規追加する。
    /// CasinoTableSession は NetworkIdentity を持つ PlanetNetworkSync の GameObject に
    /// 集約する決まりのため、卓側へは絶対に付けない。
    /// </summary>
    private static Component ResolveOrCreateSession(Component requestingBridge)
    {
        Type syncType = typeof(ChinchiroNetworkBridge).Assembly.GetType(
            "SpaceCasino.Network.PlanetNetworkSync");
        Type sessionType = typeof(ChinchiroNetworkBridge).Assembly.GetType(
            "SpaceCasino.Network.CasinoTableSession");
        UnityEngine.Object[] syncObjects = syncType == null
            ? Array.Empty<UnityEngine.Object>()
            : UnityEngine.Object.FindObjectsByType(
                syncType, FindObjectsInactive.Include, FindObjectsSortMode.None);
        Component sync = syncObjects.Length > 0 ? syncObjects[0] as Component : null;
        if (sync == null)
        {
            Debug.LogWarning(
                "[CasinoPlanetDevPlacement] PlanetNetworkSync が見つからないため CasinoTableSession を解決できません。");
            return null;
        }

        HashSet<Component> used = CollectUsedSessions(requestingBridge);
        Component[] sessions = sessionType == null
            ? Array.Empty<Component>()
            : sync.gameObject.GetComponents(sessionType);
        for (int i = 0; i < sessions.Length; i++)
        {
            if (used.Contains(sessions[i])) continue;

            Debug.Log(
                $"[CasinoPlanetDevPlacement] 未使用の CasinoTableSession を再利用しました（{i + 1} 個目 / 全 {sessions.Length} 個）。");
            return sessions[i];
        }

        // 空きが無いので末尾へ追加する。既存の並び順は変えないこと（Mirror の同期インデックスが変わる）
        Component created = sessionType == null
            ? null
            : Undo.AddComponent(sync.gameObject, sessionType);
        if (created == null)
        {
            Debug.LogWarning(
                "[CasinoPlanetDevPlacement] CasinoTableSession の型を解決できないため追加できません。");
            return null;
        }

        EditorUtility.SetDirty(sync.gameObject);
        Debug.Log(
            $"[CasinoPlanetDevPlacement] 空きが無いため PlanetNetworkSync へ CasinoTableSession を新規追加しました（計 {sessions.Length + 1} 個）。");
        return created;
    }

    private static bool AssignIfNull(
        SerializedObject serialized, string propertyName, UnityEngine.Object value)
    {
        if (value == null) return false;

        SerializedProperty property = serialized.FindProperty(propertyName);
        if (property == null || property.objectReferenceValue != null) return false;

        property.objectReferenceValue = value;
        return true;
    }

    /// <summary>
    /// root 配下の卓へ、種別に応じたマルチプレイ用ブリッジを付与して配線する。
    /// </summary>
    internal static void AttachNetworkBridges(
        GameObject root, ref int addedBridges, ref int wiredFields)
    {
        if (root == null) return;

        AttachBridgeFor<ChinchiroCtrl, ChinchiroNetworkBridge>(
            root, "m_Chinchiro", ref addedBridges, ref wiredFields);
        AttachBridgeFor<RouletteCtrl, RouletteNetworkBridge>(
            root, "m_Roulette", ref addedBridges, ref wiredFields);
        AttachBridgeFor<PlayCardCtrl, PlayCardNetworkBridge>(
            root, "m_PlayCard", ref addedBridges, ref wiredFields);
    }

    private static void AttachBridgeFor<TCtrl, TBridge>(
        GameObject root, string controllerFieldName,
        ref int addedBridges, ref int wiredFields)
        where TCtrl : Component
        where TBridge : Component
    {
        TCtrl[] controllers = root.GetComponentsInChildren<TCtrl>(true);
        for (int i = 0; i < controllers.Length; i++)
        {
            TCtrl controller = controllers[i];
            if (controller == null) continue;

            GameObject host = controller.gameObject;

            // 二重付与はイベントの二重購読を招くため、既にあれば追加しない
            if (!host.TryGetComponent(out TBridge bridge))
            {
                bridge = Undo.AddComponent<TBridge>(host);
                addedBridges++;
                Debug.Log(
                    $"[CasinoPlanetDevPlacement] {typeof(TBridge).Name} を付与しました: {host.name}");
            }

            SerializedObject serialized = new SerializedObject(bridge);
            bool modified = false;

            if (AssignIfNull(serialized, controllerFieldName, controller)) modified = true;

            // チンチロのみ ChinchiroView の配線が必要（Ctrl と同じ GameObject に同居する）
            if (bridge is ChinchiroNetworkBridge
                && host.TryGetComponent(out ChinchiroView view)
                && AssignIfNull(serialized, "m_View", view))
            {
                modified = true;
            }

            SerializedProperty sessionProperty = serialized.FindProperty("m_Session");
            if (sessionProperty != null && sessionProperty.objectReferenceValue == null)
            {
                Component session = ResolveOrCreateSession(bridge);
                if (session != null)
                {
                    sessionProperty.objectReferenceValue = session;
                    modified = true;
                }
            }

            if (modified)
            {
                serialized.ApplyModifiedProperties();
                EditorUtility.SetDirty(bridge);
                wiredFields++;
            }
        }
    }

    /// <summary>
    /// 惑星上に既に置かれている卓を走査し、不足しているブリッジと参照を補完する。
    /// </summary>
    private void RepairNetworkBridgesOnPlanet()
    {
        if (_planet == null) return;

        Undo.IncrementCurrentGroup();
        int undoGroup = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName(UndoGroupName);

        int addedBridges = 0;
        int wiredFields = 0;
        AttachNetworkBridges(_planet.gameObject, ref addedBridges, ref wiredFields);

        Undo.CollapseUndoOperations(undoGroup);

        if (addedBridges > 0 || wiredFields > 0)
        {
            EditorSceneManager.MarkSceneDirty(_planet.gameObject.scene);
        }

        Debug.Log(
            $"[CasinoPlanetDevPlacement] 卓のマルチ配線を検査しました: ブリッジ追加 {addedBridges} 件 / 参照補完 {wiredFields} 件");
    }

    private void OnGUI()
    {
        _scroll = EditorGUILayout.BeginScrollView(_scroll);

        DrawPlanetSection();
        EditorGUILayout.Space();
        DrawPlacementSettingsSection();
        EditorGUILayout.Space();
        DrawPlacementModeSection();
        EditorGUILayout.Space();
        DrawSelectedObjectSection();
        EditorGUILayout.Space();
        DrawNetworkSection();
        EditorGUILayout.Space();
        DrawLayoutSection();
        EditorGUILayout.Space();

        EditorGUILayout.HelpBox(
            "シーンは自動保存しません。配置結果を確認してから手動で保存してください。\n"
            + "ワールド実寸 = モデル寸法 × スケール になります（親 pfb_PlanetCasino_Terrain の localScale は 1.0）。\n"
            + "配置物は mdl_PlanetCasino/DevPlacedObjects の子として生成されます。",
            MessageType.Info);

        EditorGUILayout.EndScrollView();
    }

    private void DrawPlanetSection()
    {
        EditorGUILayout.LabelField("惑星", EditorStyles.boldLabel);

        PlanetCtrl selectedPlanet = (PlanetCtrl)EditorGUILayout.ObjectField(
            "惑星", _planet, typeof(PlanetCtrl), true);
        if (selectedPlanet != _planet)
        {
            _planet = selectedPlanet;
            _cachedSelection = null;
            _obstacleLayers = 0;
            ResolveObstacleLayers();
        }

        if (GUILayout.Button("再検索"))
        {
            _planet = null;
            ResolvePlanet();
            ResolveObstacleLayers();
            _cachedSelection = null;
        }

        if (TryGetPlanetSphere(out Vector3 center, out float radius))
        {
            EditorGUILayout.LabelField(
                $"中心 ({center.x:F2}, {center.y:F2}, {center.z:F2}) / 半径 {radius:F3}");
        }
        else
        {
            EditorGUILayout.HelpBox(
                "惑星の SphereCollider から中心と半径を取得できません。",
                MessageType.Error);
        }
    }

    private void DrawPlacementSettingsSection()
    {
        EditorGUILayout.LabelField("配置設定", EditorStyles.boldLabel);

        _prefabToPlace = (GameObject)EditorGUILayout.ObjectField(
            "配置する Prefab", _prefabToPlace, typeof(GameObject), false);
        _obstacleLayers = DrawLayerMaskField("障害物レイヤー", _obstacleLayers);

        if (GUILayout.Button("Pathfinder から再取得"))
        {
            ResolveObstacleLayers();
        }

        _registerAsObstacle =
            EditorGUILayout.Toggle("NPC 障害物にする", _registerAsObstacle);
        _autoAttachNetworkBridge = EditorGUILayout.Toggle(
            new GUIContent(
                "マルチ用ブリッジを自動付与",
                "卓を配置したとき、種別に応じた NetworkBridge を付けて CasinoTableSession まで配線します。"),
            _autoAttachNetworkBridge);
        _defaultScale = EditorGUILayout.FloatField("既定スケール", _defaultScale);
        _defaultSurfaceInset =
            EditorGUILayout.FloatField("既定のめり込み量", _defaultSurfaceInset);
        _gridSnapDegrees = EditorGUILayout.FloatField(
            new GUIContent("グリッドスナップ（度）", "0 でスナップを無効にします。"),
            _gridSnapDegrees);
    }

    private void DrawPlacementModeSection()
    {
        EditorGUILayout.LabelField("配置モード", EditorStyles.boldLabel);

        EditorGUI.BeginDisabledGroup(_prefabToPlace == null || _planet == null);
        Color previousBackgroundColor = GUI.backgroundColor;
        if (_placementMode) GUI.backgroundColor = new Color(1f, 0.65f, 0.25f);

        string label = _placementMode
            ? "配置モード: ON（Scene ビューをクリックで配置 / Esc で終了）"
            : "配置モードを開始";
        _placementMode = GUILayout.Toggle(
            _placementMode, label, GUI.skin.button, GUILayout.Height(32f));

        GUI.backgroundColor = previousBackgroundColor;
        EditorGUI.EndDisabledGroup();
    }

    private void DrawSelectedObjectSection()
    {
        EditorGUILayout.LabelField("選択中オブジェクト", EditorStyles.boldLabel);

        Transform selected = Selection.activeTransform;
        if (!IsContainerChild(selected))
        {
            _cachedSelection = null;
            EditorGUILayout.HelpBox(
                "コンテナ配下のオブジェクトを選択してください。",
                MessageType.Info);
            return;
        }

        if (_cachedSelection != selected)
        {
            SynchronizeSelectedValues(selected);
        }

        EditorGUI.BeginChangeCheck();
        _selectedLatitude =
            EditorGUILayout.Slider("緯度", _selectedLatitude, -90f, 90f);
        _selectedLongitude =
            EditorGUILayout.Slider("経度", _selectedLongitude, -180f, 180f);
        _selectedSurfaceInset =
            EditorGUILayout.FloatField("めり込み量", _selectedSurfaceInset);
        _selectedYaw = EditorGUILayout.Slider("Yaw", _selectedYaw, -180f, 180f);
        _selectedScale = EditorGUILayout.FloatField("スケール", _selectedScale);
        if (EditorGUI.EndChangeCheck())
        {
            ApplySurfaceTransform(
                selected,
                _selectedLatitude,
                _selectedLongitude,
                _selectedSurfaceInset,
                _selectedYaw,
                _selectedScale);
            EditorSceneManager.MarkSceneDirty(_planet.gameObject.scene);
        }

        bool obstacle = IsObstacle(selected.gameObject);
        EditorGUI.BeginChangeCheck();
        obstacle = EditorGUILayout.Toggle("NPC 障害物にする", obstacle);
        if (EditorGUI.EndChangeCheck())
        {
            ApplyObstacleSetting(selected.gameObject, obstacle);
            EditorSceneManager.MarkSceneDirty(_planet.gameObject.scene);
        }

        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button("複製"))
        {
            DuplicateSelected(selected);
        }

        if (GUILayout.Button("削除"))
        {
            DeleteSelected(selected);
        }

        EditorGUILayout.EndHorizontal();
    }

    private void DrawNetworkSection()
    {
        EditorGUILayout.LabelField("マルチプレイ配線", EditorStyles.boldLabel);

        EditorGUI.BeginDisabledGroup(_planet == null);
        if (GUILayout.Button("惑星上の卓を検査してブリッジを補完"))
        {
            RepairNetworkBridgesOnPlanet();
        }

        EditorGUI.EndDisabledGroup();

        EditorGUILayout.HelpBox(
            "CasinoTableSession は PlanetNetworkSync の GameObject に集約されます。"
            + "空きが無い場合はそこへ1つ追加して割り当てます（既存の並び順は変更しません）。",
            MessageType.Info);
    }

    private void DrawLayoutSection()
    {
        EditorGUILayout.LabelField("レイアウト（JSON）", EditorStyles.boldLabel);

        EditorGUILayout.BeginHorizontal();
        EditorGUI.BeginDisabledGroup(_planet == null);
        if (GUILayout.Button("レイアウトを保存"))
        {
            SaveLayout();
        }

        if (GUILayout.Button("レイアウトを読込"))
        {
            LoadLayout();
        }

        EditorGUI.EndDisabledGroup();
        EditorGUILayout.EndHorizontal();

        _clearBeforeLoad =
            EditorGUILayout.Toggle("読込前にコンテナ内を全削除", _clearBeforeLoad);
    }

    private static LayerMask DrawLayerMaskField(string label, LayerMask layerMask)
    {
        string[] layerNames = InternalEditorUtility.layers;
        int compactMask = 0;

        for (int i = 0; i < layerNames.Length; i++)
        {
            int layer = LayerMask.NameToLayer(layerNames[i]);
            if (layer >= 0 && (layerMask.value & (1 << layer)) != 0)
            {
                compactMask |= 1 << i;
            }
        }

        compactMask = EditorGUILayout.MaskField(label, compactMask, layerNames);

        int expandedMask = 0;
        for (int i = 0; i < layerNames.Length; i++)
        {
            if ((compactMask & (1 << i)) == 0) continue;

            int layer = LayerMask.NameToLayer(layerNames[i]);
            if (layer >= 0) expandedMask |= 1 << layer;
        }

        layerMask.value = expandedMask;
        return layerMask;
    }

    private bool IsContainerChild(Transform target)
    {
        if (_planet == null || target == null) return false;

        Transform container = _planet.transform.Find(ContainerName);
        return container != null && target != container && target.IsChildOf(container);
    }

    private void SynchronizeSelectedValues(Transform selected)
    {
        if (!TryGetPlanetSphere(out Vector3 center, out float radius)) return;

        Vector3 fromCenter = selected.position - center;
        if (fromCenter.sqrMagnitude < 1e-6f) return;

        Vector3 normal = fromCenter.normalized;
        NormalToLatLon(normal, out _selectedLatitude, out _selectedLongitude);
        _selectedSurfaceInset = radius - fromCenter.magnitude;
        _selectedYaw = ExtractYaw(selected, normal);
        _selectedScale = selected.localScale.x;
        _cachedSelection = selected;
    }

    private void OnSceneGUI(SceneView sceneView)
    {
        if (_planet == null) return;
        if (!TryGetPlanetSphere(out Vector3 center, out float radius)) return;

        // 選択中オブジェクトの位置に法線ハンドルを描く（配置モード外でも常に描く）
        DrawSelectionHandle(center, radius);

        if (!_placementMode) return;

        // 既定の選択操作を奪ってクリックを配置に使う
        int controlId = GUIUtility.GetControlID(FocusType.Passive);
        HandleUtility.AddDefaultControl(controlId);

        Event current = Event.current;

        if (current.type == EventType.KeyDown && current.keyCode == KeyCode.Escape)
        {
            _placementMode = false;
            current.Use();
            Repaint();
            return;
        }

        // マウス位置から惑星表面を求めてプレビューを描く
        Ray ray = HandleUtility.GUIPointToWorldRay(current.mousePosition);
        bool hasSurface =
            TryRaycastPlanetSphere(ray, center, radius, out Vector3 surfaceNormal);
        if (hasSurface) DrawPlacementPreview(center, radius, surfaceNormal);

        if (current.alt) return; // Alt はカメラ操作に譲る

        if (hasSurface && current.type == EventType.MouseDown && current.button == 0)
        {
            PlaceAtNormal(surfaceNormal);
            current.Use();
        }
        else if (hasSurface && current.type == EventType.MouseDrag && current.button == 0)
        {
            DragSelectedToNormal(surfaceNormal);
            current.Use();
        }

        sceneView.Repaint();
    }

    private void DrawSelectionHandle(Vector3 center, float radius)
    {
        Transform selected = Selection.activeTransform;
        if (!IsContainerChild(selected)) return;

        Vector3 fromCenter = selected.position - center;
        if (fromCenter.sqrMagnitude < 1e-6f) return;

        Vector3 normal = fromCenter.normalized;
        Vector3 surfacePosition = center + normal * radius;
        Handles.color = new Color(0.25f, 0.8f, 1f, 0.9f);
        Handles.DrawWireDisc(selected.position, normal, 0.7f);
        Handles.DrawLine(surfacePosition, selected.position + normal * 3f);
    }

    private static bool TryRaycastPlanetSphere(
        Ray ray, Vector3 center, float radius, out Vector3 surfaceNormal)
    {
        surfaceNormal = Vector3.zero;

        Vector3 direction = ray.direction.normalized;
        Vector3 originToCenter = ray.origin - center;
        float b = Vector3.Dot(originToCenter, direction);
        float c = Vector3.Dot(originToCenter, originToCenter) - radius * radius;
        float discriminant = b * b - c;
        if (discriminant < 0f) return false;

        float sqrtDiscriminant = Mathf.Sqrt(discriminant);
        float distance = -b - sqrtDiscriminant;
        if (distance < 0f) distance = -b + sqrtDiscriminant;
        if (distance < 0f) return false;

        surfaceNormal = ((ray.origin + direction * distance) - center).normalized;
        return true;
    }

    private void DrawPlacementPreview(Vector3 center, float radius, Vector3 normal)
    {
        NormalToLatLon(normal, out float latitude, out float longitude);
        latitude = SnapDegrees(latitude);
        longitude = SnapDegrees(longitude);
        Vector3 snappedNormal = LatLonToNormal(latitude, longitude);
        Vector3 position =
            center + snappedNormal * (radius - _defaultSurfaceInset);

        Handles.color = new Color(1f, 0.72f, 0.28f, 0.9f);
        Handles.DrawWireDisc(position, snappedNormal, 1.0f);
        Handles.DrawLine(position, position + snappedNormal * 3f);
        Handles.Label(
            position + snappedNormal * 3.2f,
            $"緯度 {latitude:F1}° / 経度 {longitude:F1}°");
    }

    private void PlaceAtNormal(Vector3 normal)
    {
        if (_prefabToPlace == null) return;
        Transform container = GetOrCreateContainer();
        if (container == null) return;

        GameObject instance =
            PrefabUtility.InstantiatePrefab(_prefabToPlace, container) as GameObject;
        if (instance == null) return;

        Undo.RegisterCreatedObjectUndo(instance, UndoGroupName);

        NormalToLatLon(normal, out float latitude, out float longitude);
        ApplySurfaceTransform(
            instance.transform,
            SnapDegrees(latitude),
            SnapDegrees(longitude),
            _defaultSurfaceInset,
            0f,
            _defaultScale);

        ApplyObstacleSetting(instance, _registerAsObstacle);

        if (_autoAttachNetworkBridge)
        {
            int addedBridges = 0;
            int wiredFields = 0;
            AttachNetworkBridges(instance, ref addedBridges, ref wiredFields);
        }

        Selection.activeGameObject = instance;
        _cachedSelection = null; // 数値欄を再同期させる
        EditorSceneManager.MarkSceneDirty(_planet.gameObject.scene);
        Repaint();
    }

    private void DragSelectedToNormal(Vector3 normal)
    {
        Transform selected = Selection.activeTransform;
        if (!IsContainerChild(selected)) return;
        if (!TryGetPlanetSphere(out Vector3 center, out float radius)) return;

        Vector3 currentFromCenter = selected.position - center;
        if (currentFromCenter.sqrMagnitude < 1e-6f) return;

        float surfaceInset = radius - currentFromCenter.magnitude;
        float yaw = ExtractYaw(selected, currentFromCenter.normalized);
        float scale = selected.localScale.x;

        NormalToLatLon(normal, out float latitude, out float longitude);
        ApplySurfaceTransform(
            selected,
            SnapDegrees(latitude),
            SnapDegrees(longitude),
            surfaceInset,
            yaw,
            scale);

        _cachedSelection = null;
        EditorSceneManager.MarkSceneDirty(_planet.gameObject.scene);
        Repaint();
    }

    private void DuplicateSelected(Transform selected)
    {
        if (!IsContainerChild(selected)) return;
        if (!TryGetPlanetSphere(out Vector3 center, out float radius)) return;

        // Object.Instantiate はシーン上のプレハブインスタンスを複製してもプレハブ接続を引き継がない。
        // 接続が切れると SaveLayout の GUID 取得に失敗して JSON から抜け落ちるため、
        // 元アセットが辿れる場合は PrefabUtility.InstantiatePrefab で複製する
        GameObject originalSource =
            PrefabUtility.GetCorrespondingObjectFromOriginalSource(selected.gameObject);
        GameObject duplicate = originalSource != null
            ? PrefabUtility.InstantiatePrefab(originalSource, selected.parent) as GameObject
            : UnityEngine.Object.Instantiate(selected.gameObject, selected.parent);
        if (duplicate == null) return;

        Undo.RegisterCreatedObjectUndo(duplicate, UndoGroupName);
        duplicate.name =
            GameObjectUtility.GetUniqueNameForSibling(selected.parent, selected.gameObject.name);

        Vector3 fromCenter = selected.position - center;
        if (fromCenter.sqrMagnitude < 1e-6f) return;

        Vector3 normal = fromCenter.normalized;
        NormalToLatLon(normal, out float latitude, out float longitude);
        float surfaceInset = radius - fromCenter.magnitude;
        float yaw = ExtractYaw(selected, normal);
        float longitudeOffset = _gridSnapDegrees > 0f ? _gridSnapDegrees : 2f;

        ApplySurfaceTransform(
            duplicate.transform,
            latitude,
            longitude + longitudeOffset,
            surfaceInset,
            yaw,
            selected.localScale.x);

        // プレハブから複製した場合はレイヤーが元アセットの値に戻るため、複製元の障害物設定を引き継ぐ
        ApplyObstacleSetting(duplicate, IsObstacle(selected.gameObject));

        Selection.activeGameObject = duplicate;
        _cachedSelection = null;
        EditorSceneManager.MarkSceneDirty(_planet.gameObject.scene);
        Repaint();
    }

    private void DeleteSelected(Transform selected)
    {
        if (!IsContainerChild(selected)) return;

        Undo.DestroyObjectImmediate(selected.gameObject);
        _cachedSelection = null;
        EditorSceneManager.MarkSceneDirty(_planet.gameObject.scene);
        Repaint();
    }

    private void SaveLayout()
    {
        if (!TryGetPlanetSphere(out Vector3 center, out float radius)) return;

        Directory.CreateDirectory(LayoutFolderPath);
        string path = EditorUtility.SaveFilePanel(
            "レイアウトを保存", LayoutFolderPath, "CasinoPlanetLayout", "json");
        if (string.IsNullOrEmpty(path)) return;

        LayoutFile layout = new LayoutFile
        {
            PlanetName = _planet.gameObject.name,
            PlanetRadius = radius
        };

        Transform container = _planet.transform.Find(ContainerName);
        if (container != null)
        {
            for (int i = 0; i < container.childCount; i++)
            {
                Transform child = container.GetChild(i);
                GameObject source =
                    PrefabUtility.GetCorrespondingObjectFromOriginalSource(child.gameObject);
                string assetPath = source != null
                    ? AssetDatabase.GetAssetPath(source)
                    : string.Empty;
                string prefabGuid = string.IsNullOrEmpty(assetPath)
                    ? string.Empty
                    : AssetDatabase.AssetPathToGUID(assetPath);

                if (string.IsNullOrEmpty(prefabGuid))
                {
                    Debug.LogWarning(
                        $"[CasinoPlanetDevPlacement] Prefab GUID を取得できないため保存をスキップしました: {child.name}");
                    continue;
                }

                Vector3 fromCenter = child.position - center;
                Vector3 normal = fromCenter.normalized;
                NormalToLatLon(normal, out float latitude, out float longitude);
                layout.Entries.Add(new LayoutEntry
                {
                    Name = child.name,
                    PrefabGuid = prefabGuid,
                    Latitude = latitude,
                    Longitude = longitude,
                    SurfaceInset = radius - fromCenter.magnitude,
                    Yaw = ExtractYaw(child, normal),
                    Scale = child.localScale.x,
                    IsObstacle = IsObstacle(child.gameObject)
                });
            }
        }

        string json = JsonUtility.ToJson(layout, true);
        File.WriteAllText(path, json, Encoding.UTF8);

        string normalizedPath = path.Replace('\\', '/');
        string normalizedAssetsPath = Application.dataPath.Replace('\\', '/');
        if (normalizedPath.StartsWith(normalizedAssetsPath, StringComparison.OrdinalIgnoreCase)
            || normalizedPath.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase))
        {
            AssetDatabase.Refresh();
        }

        Debug.Log(
            $"[CasinoPlanetDevPlacement] レイアウトを保存しました: {path} ({layout.Entries.Count}件)");
    }

    private void LoadLayout()
    {
        string path =
            EditorUtility.OpenFilePanel("レイアウトを読込", LayoutFolderPath, "json");
        if (string.IsNullOrEmpty(path)) return;

        string json = File.ReadAllText(path, Encoding.UTF8);
        LayoutFile layout = JsonUtility.FromJson<LayoutFile>(json);
        if (layout == null || layout.Entries == null)
        {
            Debug.LogWarning("[CasinoPlanetDevPlacement] レイアウト JSON を読み込めませんでした。");
            return;
        }

        Undo.IncrementCurrentGroup();
        int undoGroup = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName(UndoGroupName);

        Transform container = GetOrCreateContainer();
        if (container == null)
        {
            Undo.CollapseUndoOperations(undoGroup);
            return;
        }

        if (_clearBeforeLoad)
        {
            for (int i = container.childCount - 1; i >= 0; i--)
            {
                Undo.DestroyObjectImmediate(container.GetChild(i).gameObject);
            }
        }

        int loadedCount = 0;
        for (int i = 0; i < layout.Entries.Count; i++)
        {
            LayoutEntry entry = layout.Entries[i];
            string assetPath = AssetDatabase.GUIDToAssetPath(entry.PrefabGuid);
            GameObject prefab = string.IsNullOrEmpty(assetPath)
                ? null
                : AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
            if (prefab == null)
            {
                Debug.LogWarning(
                    $"[CasinoPlanetDevPlacement] Prefab を解決できないため読込をスキップしました: {entry.Name} ({entry.PrefabGuid})");
                continue;
            }

            GameObject instance =
                PrefabUtility.InstantiatePrefab(prefab, container) as GameObject;
            if (instance == null)
            {
                Debug.LogWarning(
                    $"[CasinoPlanetDevPlacement] Prefab を生成できないため読込をスキップしました: {entry.Name}");
                continue;
            }

            Undo.RegisterCreatedObjectUndo(instance, UndoGroupName);
            instance.name = entry.Name;
            ApplySurfaceTransform(
                instance.transform,
                entry.Latitude,
                entry.Longitude,
                entry.SurfaceInset,
                entry.Yaw,
                entry.Scale);
            ApplyObstacleSetting(instance, entry.IsObstacle);
            loadedCount++;
        }

        Undo.CollapseUndoOperations(undoGroup);
        _cachedSelection = null;
        EditorSceneManager.MarkSceneDirty(_planet.gameObject.scene);
        Repaint();
        Debug.Log(
            $"[CasinoPlanetDevPlacement] レイアウトを読み込みました: {path} ({loadedCount}件)");
    }
}

#endif

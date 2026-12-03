#if UNITY_EDITOR

using System;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// カジノ惑星の新地形プレハブを決定論的に生成する。
/// </summary>
public static class CasinoPlanetTerrainPrefabBuilder
{
    private const string TerrainModelPath =
        "Assets/Models/PlanetCasino/Terrain/mdl_CasinoPlanet_Terrain.fbx";
    private const string SeaModelPath =
        "Assets/Models/PlanetCasino/Terrain/mdl_CasinoPlanet_Sea.fbx";
    private const string SeaMaterialPath =
        "Assets/Models/PlanetCasino/Materials/mat_CasinoPlanet_OuterSea.mat";
    private const string PrefabPath =
        "Assets/Prefabs/pfb_PlanetCasino_Terrain.prefab";
    private const string RootName = "pfb_PlanetCasino_Terrain";
    private const string TerrainModelName = "mdl_CasinoPlanet_Terrain";
    private const string SeaModelName = "mdl_CasinoPlanet_Sea";
    private const string PlanetBaseName = "Planet_Base";
    // Outer_Sea は別 FBX の描画専用メッシュになったため、地形側は14個。
    private const int ExpectedMeshColliderCount = 14;

    [MenuItem("Tools/SpaceCasino/Casino Planet Terrain/1. Build Prefab")]
    private static void BuildPrefab()
    {
        GameObject terrainModel =
            AssetDatabase.LoadAssetAtPath<GameObject>(TerrainModelPath);
        if (terrainModel == null)
        {
            Debug.LogError(
                $"[CasinoPlanetTerrainPrefabBuilder] 地形 FBX を読み込めません: {TerrainModelPath}");
            return;
        }

        GameObject root = null;
        try
        {
            root = new GameObject(RootName)
            {
                layer = 0
            };
            SetIdentity(root.transform);

            // 半径100の理想球。PlanetCtrl.PlanetRadius / 重力の基準としてのみ使うため、
            // 物理は無効化する（enabled=false でも radius は読めるので PlanetRadius は 100 のまま）。
            // 有効なままだと地表と同じ |v|=100 に実体があるため、接地 SphereCast がこの球に当たり、
            // 沈下エリア（チンチロ床 |v|=99.0 / ポータル |v|=98.2）へ降りられなくなる。
            // トリガー化では回避できない: Physics.queriesHitTriggers=true かつ
            // SphericalMovement の SphereCast は QueryTriggerInteraction を渡していないため。
            SphereCollider sphereCollider = root.AddComponent<SphereCollider>();
            sphereCollider.center = Vector3.zero;
            sphereCollider.radius = 100f;
            sphereCollider.isTrigger = false;
            sphereCollider.enabled = false;

            PlanetCtrl planetCtrl = root.AddComponent<PlanetCtrl>();

            GameObject terrainInstance =
                PrefabUtility.InstantiatePrefab(terrainModel, root.transform) as GameObject;
            if (terrainInstance == null)
            {
                throw new InvalidOperationException("地形 FBX のプレハブインスタンスを生成できません。");
            }

            terrainInstance.name = TerrainModelName;
            SetIdentity(terrainInstance.transform);
            SetLayerRecursively(terrainInstance.transform, 0);

            int meshColliderCount = 0;
            MeshFilter planetBaseMeshFilter = null;
            ConfigureMeshColliders(
                terrainInstance.transform,
                ref meshColliderCount,
                ref planetBaseMeshFilter);

            if (planetBaseMeshFilter == null)
            {
                throw new InvalidOperationException(
                    $"{PlanetBaseName} の MeshFilter が見つかりません。");
            }

            CreateSeaInstance(root.transform);

            CreateEmptyContainer(root.transform, "CasinoTables");
            CreateEmptyContainer(root.transform, "DevPlacedObjects");

            SerializedObject planetSerialized = new SerializedObject(planetCtrl);
            SetObjectReference(
                planetSerialized, "_planetCollider", sphereCollider);
            SetObjectReference(
                planetSerialized, "_planetMeshFilter", planetBaseMeshFilter);
            SetBool(planetSerialized, "_isStaticPlanet", true);
            SetBool(planetSerialized, "_rebuildCache", false);
            SetObjectReference(planetSerialized, "Pathfinder", null);
            SetInt(planetSerialized, "_buildPlacementObjectLayers", 1 << 16);
            planetSerialized.ApplyModifiedProperties();

            GameObject savedPrefab =
                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath, out bool success);
            if (!success || savedPrefab == null)
            {
                throw new InvalidOperationException(
                    $"プレハブを保存できません: {PrefabPath}");
            }

            AssetDatabase.SaveAssets();
            ValidatePrefab(savedPrefab);

            if (meshColliderCount != ExpectedMeshColliderCount)
            {
                Debug.LogError(
                    $"[CasinoPlanetTerrainPrefabBuilder] 生成時の MeshCollider 数が不正です: "
                    + $"{meshColliderCount}（期待値 {ExpectedMeshColliderCount}）");
            }
        }
        catch (Exception exception)
        {
            Debug.LogError(
                $"[CasinoPlanetTerrainPrefabBuilder] プレハブ生成に失敗しました: {exception}");
        }
        finally
        {
            if (root != null)
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }
    }

    private static void CreateSeaInstance(Transform parent)
    {
        GameObject seaModel =
            AssetDatabase.LoadAssetAtPath<GameObject>(SeaModelPath);
        if (seaModel == null)
        {
            Debug.LogError(
                $"[CasinoPlanetTerrainPrefabBuilder] 海 FBX を読み込めません: {SeaModelPath}");
            return;
        }

        GameObject seaInstance =
            PrefabUtility.InstantiatePrefab(seaModel, parent) as GameObject;
        if (seaInstance == null)
        {
            Debug.LogError(
                "[CasinoPlanetTerrainPrefabBuilder] 海 FBX のプレハブインスタンスを生成できません。");
            return;
        }

        seaInstance.name = SeaModelName;
        SetIdentity(seaInstance.transform);
        SetLayerRecursively(seaInstance.transform, 0);

        Collider[] colliders = seaInstance.GetComponentsInChildren<Collider>(true);
        for (int i = 0; i < colliders.Length; i++)
        {
            UnityEngine.Object.DestroyImmediate(colliders[i]);
        }

        Material seaMaterial =
            AssetDatabase.LoadAssetAtPath<Material>(SeaMaterialPath);
        MeshRenderer[] renderers =
            seaInstance.GetComponentsInChildren<MeshRenderer>(true);
        for (int i = 0; i < renderers.Length; i++)
        {
            renderers[i].shadowCastingMode = ShadowCastingMode.Off;
            renderers[i].receiveShadows = true;
            if (seaMaterial != null)
            {
                renderers[i].sharedMaterial = seaMaterial;
            }
        }
    }

    private static void ConfigureMeshColliders(
        Transform current,
        ref int meshColliderCount,
        ref MeshFilter planetBaseMeshFilter)
    {
        SetIdentity(current);

        if (current.gameObject.TryGetComponent<MeshFilter>(out var meshFilter)
            && meshFilter.sharedMesh != null)
        {
            if (!current.gameObject.TryGetComponent<MeshCollider>(out var meshCollider))
            {
                meshCollider = current.gameObject.AddComponent<MeshCollider>();
            }

            meshCollider.sharedMesh = meshFilter.sharedMesh;
            meshCollider.convex = false;
            meshCollider.isTrigger = false;
            meshColliderCount++;

            if (current.name == PlanetBaseName)
            {
                planetBaseMeshFilter = meshFilter;
            }
        }

        for (int i = 0; i < current.childCount; i++)
        {
            ConfigureMeshColliders(
                current.GetChild(i),
                ref meshColliderCount,
                ref planetBaseMeshFilter);
        }
    }

    private static void CreateEmptyContainer(Transform parent, string name)
    {
        GameObject container = new GameObject(name)
        {
            layer = 0
        };
        container.transform.SetParent(parent, false);
        SetIdentity(container.transform);
    }

    private static void SetLayerRecursively(Transform current, int layer)
    {
        current.gameObject.layer = layer;
        for (int i = 0; i < current.childCount; i++)
        {
            SetLayerRecursively(current.GetChild(i), layer);
        }
    }

    private static void SetIdentity(Transform target)
    {
        target.localPosition = Vector3.zero;
        target.localRotation = Quaternion.identity;
        target.localScale = Vector3.one;
    }

    private static void SetObjectReference(
        SerializedObject serializedObject,
        string propertyName,
        UnityEngine.Object value)
    {
        SerializedProperty property = RequireProperty(serializedObject, propertyName);
        property.objectReferenceValue = value;
    }

    private static void SetBool(
        SerializedObject serializedObject,
        string propertyName,
        bool value)
    {
        SerializedProperty property = RequireProperty(serializedObject, propertyName);
        property.boolValue = value;
    }

    private static void SetInt(
        SerializedObject serializedObject,
        string propertyName,
        int value)
    {
        SerializedProperty property = RequireProperty(serializedObject, propertyName);
        property.intValue = value;
    }

    private static SerializedProperty RequireProperty(
        SerializedObject serializedObject,
        string propertyName)
    {
        SerializedProperty property = serializedObject.FindProperty(propertyName);
        if (property == null)
        {
            throw new InvalidOperationException(
                $"{serializedObject.targetObject.GetType().Name}.{propertyName} が見つかりません。");
        }

        return property;
    }

    private static void ValidatePrefab(GameObject prefabRoot)
    {
        StringBuilder childNames = new StringBuilder();
        for (int i = 0; i < prefabRoot.transform.childCount; i++)
        {
            if (i > 0) childNames.Append(", ");
            childNames.Append(prefabRoot.transform.GetChild(i).name);
        }

        Debug.Log(
            $"[CasinoPlanetTerrainPrefabBuilder] プレハブ: {PrefabPath} / "
            + $"ルート直下: {childNames}");

        int meshColliderCount = 0;
        bool allMeshPathsIdentity = true;
        MeshFilter planetBaseMeshFilter = null;
        ValidateMeshHierarchy(
            prefabRoot.transform,
            prefabRoot.transform,
            ref meshColliderCount,
            ref allMeshPathsIdentity,
            ref planetBaseMeshFilter);

        LogValidation(
            meshColliderCount == ExpectedMeshColliderCount,
            $"MeshCollider 数: {meshColliderCount}（期待値 {ExpectedMeshColliderCount}）");
        LogValidation(
            allMeshPathsIdentity,
            $"ルートから各メッシュまでの transform identity: {allMeshPathsIdentity}");

        Transform seaTransform = prefabRoot.transform.Find(SeaModelName);
        bool seaExists =
            seaTransform != null && seaTransform.parent == prefabRoot.transform;
        LogValidation(
            seaExists,
            $"海インスタンスがルート直下に存在: {seaExists}");

        MeshFilter[] seaMeshFilters = seaTransform != null
            ? seaTransform.GetComponentsInChildren<MeshFilter>(true)
            : Array.Empty<MeshFilter>();
        LogValidation(
            seaMeshFilters.Length == 1,
            $"海の MeshFilter 数: {seaMeshFilters.Length}（期待値 1）");

        Collider[] seaColliders = seaTransform != null
            ? seaTransform.GetComponentsInChildren<Collider>(true)
            : Array.Empty<Collider>();
        LogValidation(
            seaColliders.Length == 0,
            $"海の Collider 数: {seaColliders.Length}（期待値 0）");

        MeshRenderer[] seaRenderers = seaTransform != null
            ? seaTransform.GetComponentsInChildren<MeshRenderer>(true)
            : Array.Empty<MeshRenderer>();
        bool seaShadowsOff = seaRenderers.Length > 0;
        for (int i = 0; i < seaRenderers.Length; i++)
        {
            if (seaRenderers[i].shadowCastingMode != ShadowCastingMode.Off)
            {
                seaShadowsOff = false;
                break;
            }
        }

        LogValidation(
            seaShadowsOff,
            $"海の shadowCastingMode が全て Off: {seaShadowsOff}");

        if (!prefabRoot.TryGetComponent<SphereCollider>(out var sphereCollider))
        {
            Debug.LogError(
                "[CasinoPlanetTerrainPrefabBuilder] SphereCollider が見つかりません。");
        }
        else
        {
            LogValidation(
                Mathf.Approximately(sphereCollider.radius, 100f),
                $"SphereCollider.radius: {sphereCollider.radius:F3}（期待値 100）"
                + $" / enabled: {sphereCollider.enabled}（期待値 False）");
        }

        if (!prefabRoot.TryGetComponent<PlanetCtrl>(out var planetCtrl))
        {
            Debug.LogError(
                "[CasinoPlanetTerrainPrefabBuilder] PlanetCtrl が見つかりません。");
            return;
        }

        SerializedObject planetSerialized = new SerializedObject(planetCtrl);
        MeshFilter configuredMeshFilter =
            RequireProperty(planetSerialized, "_planetMeshFilter").objectReferenceValue
                as MeshFilter;
        bool isStaticPlanet =
            RequireProperty(planetSerialized, "_isStaticPlanet").boolValue;

        string meshFilterName =
            configuredMeshFilter != null ? configuredMeshFilter.gameObject.name : "null";
        LogValidation(
            configuredMeshFilter != null
            && configuredMeshFilter == planetBaseMeshFilter
            && meshFilterName == PlanetBaseName,
            $"PlanetCtrl._planetMeshFilter: {meshFilterName}（期待値 {PlanetBaseName}）");
        LogValidation(
            isStaticPlanet,
            $"PlanetCtrl._isStaticPlanet: {isStaticPlanet}（期待値 true）");
    }

    private static void ValidateMeshHierarchy(
        Transform current,
        Transform root,
        ref int meshColliderCount,
        ref bool allMeshPathsIdentity,
        ref MeshFilter planetBaseMeshFilter)
    {
        if (current.gameObject.TryGetComponent<MeshFilter>(out var meshFilter)
            && meshFilter.sharedMesh != null)
        {
            if (current.gameObject.TryGetComponent<MeshCollider>(out _))
            {
                meshColliderCount++;
            }

            if (!IsIdentityPath(current, root))
            {
                allMeshPathsIdentity = false;
                Debug.LogError(
                    $"[CasinoPlanetTerrainPrefabBuilder] transform が identity ではありません: "
                    + $"{GetRelativePath(current, root)}");
            }

            if (current.name == PlanetBaseName)
            {
                planetBaseMeshFilter = meshFilter;
            }
        }

        for (int i = 0; i < current.childCount; i++)
        {
            ValidateMeshHierarchy(
                current.GetChild(i),
                root,
                ref meshColliderCount,
                ref allMeshPathsIdentity,
                ref planetBaseMeshFilter);
        }
    }

    private static bool IsIdentityPath(Transform target, Transform root)
    {
        Transform current = target;
        while (current != null)
        {
            if (current.localPosition != Vector3.zero
                || current.localRotation != Quaternion.identity
                || current.localScale != Vector3.one)
            {
                return false;
            }

            if (current == root)
            {
                return true;
            }

            current = current.parent;
        }

        return false;
    }

    private static string GetRelativePath(Transform target, Transform root)
    {
        StringBuilder path = new StringBuilder(target.name);
        Transform current = target.parent;
        while (current != null && current != root)
        {
            path.Insert(0, current.name + "/");
            current = current.parent;
        }

        return path.ToString();
    }

    private static void LogValidation(bool success, string message)
    {
        if (success)
        {
            Debug.Log($"[CasinoPlanetTerrainPrefabBuilder] {message}");
        }
        else
        {
            Debug.LogError($"[CasinoPlanetTerrainPrefabBuilder] {message}");
        }
    }
}

#endif

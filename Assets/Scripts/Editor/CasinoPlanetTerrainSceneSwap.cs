#if UNITY_EDITOR

using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// HomeScene の旧カジノ惑星を新地形プレハブへ差し替える。
/// シーンは保存せず、変更内容を Undo とシーンの Dirty 状態へ登録する。
/// </summary>
public static class CasinoPlanetTerrainSceneSwap
{
    private const string HomeSceneName = "HomeScene";
    private const string HomeScenePath = "Assets/Scenes/HomeScene.unity";
    private const string OldPlanetName = "mdl_PlanetCasino";
    private const string TemporaryTerrainName = "mdl_CasinoPlanet_Terrain";
    private const string NewPlanetName = "PlanetCasino_Terrain";
    private const string PrefabPath =
        "Assets/Prefabs/pfb_PlanetCasino_Terrain.prefab";
    private const string UndoGroupName = "カジノ惑星の新地形への差し替え";
    private const string PlanetBaseName = "Planet_Base";
    // Outer_Sea は別 FBX の描画専用メッシュになったため、地形側は14個。
    private const int ExpectedMeshColliderCount = 14;

    private static readonly string[] ReactiveObjectNames =
    {
        "CasinoBgmReactor",
        "CasinoReactiveBloom",
        "NeonGlowLight_Cyan",
        "NeonGlowLight_Magenta",
        "CasinoBeatBurst"
    };

    [MenuItem("Tools/SpaceCasino/Casino Planet Terrain/2. Swap In HomeScene")]
    private static void SwapInHomeScene()
    {
        Scene activeScene = SceneManager.GetActiveScene();
        if (!activeScene.IsValid()
            || !activeScene.isLoaded
            || activeScene.name != HomeSceneName
            || activeScene.path != HomeScenePath)
        {
            Debug.LogError(
                $"[CasinoPlanetTerrainSceneSwap] {HomeSceneName} をアクティブシーンとして開いてください。"
                + $"現在: {activeScene.name}");
            return;
        }

        // 1. 旧惑星を探す
        GameObject oldPlanet = FindRootObject(activeScene, OldPlanetName);
        if (oldPlanet == null)
        {
            Debug.LogError(
                $"[CasinoPlanetTerrainSceneSwap] 旧惑星 {OldPlanetName} が見つかりません。");
            return;
        }

        if (!TryResolveDependencies(
                activeScene,
                oldPlanet,
                out GameObject prefab,
                out UIcanvasCtrl uiCanvasCtrl,
                out SphericalPathfinder pathfinder,
                out CasinoPlanetMobSpawner mobSpawner,
                out Dictionary<string, Transform> reactiveObjects))
        {
            return;
        }

        Undo.IncrementCurrentGroup();
        int undoGroup = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName(UndoGroupName);

        try
        {
            // 2. ルートへ仮置きされた地形を削除する
            DestroyTemporaryTerrainRoots(activeScene);

            // 3. 新プレハブを配置する
            GameObject newPlanet =
                PrefabUtility.InstantiatePrefab(prefab, activeScene) as GameObject;
            if (newPlanet == null)
            {
                throw new InvalidOperationException("新惑星プレハブをシーンへ配置できません。");
            }

            Undo.RegisterCreatedObjectUndo(newPlanet, UndoGroupName);
            Undo.RecordObject(newPlanet, UndoGroupName);
            Undo.RecordObject(newPlanet.transform, UndoGroupName);
            newPlanet.name = NewPlanetName;
            newPlanet.transform.position = new Vector3(250f, 0f, 0f);
            newPlanet.transform.rotation = Quaternion.identity;
            newPlanet.transform.localScale = Vector3.one;
            HomeSceneHierarchy.KeepGroup(newPlanet, "Worlds");

            if (!newPlanet.TryGetComponent<PlanetCtrl>(out var newPlanetCtrl)
                || !newPlanet.TryGetComponent<SphereCollider>(out var newSphereCollider))
            {
                throw new InvalidOperationException(
                    "新惑星プレハブに PlanetCtrl または SphereCollider がありません。");
            }

            // 4. BGM リアクティブ一式を旧惑星から移設する
            MoveReactiveObjects(newPlanet.transform, reactiveObjects);

            // 5. 参照5本を新惑星へ張り替える
            SetObjectReference(
                uiCanvasCtrl, "m_CasinoPlanetCtrl", newPlanetCtrl);
            SetObjectReference(
                pathfinder, "_planet", newPlanetCtrl);
            SetObjectReference(
                mobSpawner, "_planetCtrl", newPlanetCtrl);
            SetObjectReference(
                newPlanetCtrl, "Pathfinder", pathfinder);
            SetObjectReference(
                newPlanetCtrl, "_planetCollider", newSphereCollider);

            // 6. 新地形の歩行可能な台地に合わせてモブスポーナーを再調整する
            ConfigureMobSpawner(mobSpawner);

            // 7. 参照と演出の移設完了後に旧惑星を削除する
            Undo.DestroyObjectImmediate(oldPlanet);

            // 8. 保存はせず、シーンを Dirty にして検証結果を出力する
            EditorSceneManager.MarkSceneDirty(activeScene);
            ValidateSwap(
                activeScene,
                newPlanet,
                newPlanetCtrl,
                newSphereCollider,
                uiCanvasCtrl,
                pathfinder,
                mobSpawner);
        }
        catch (Exception exception)
        {
            Debug.LogError(
                $"[CasinoPlanetTerrainSceneSwap] 差し替えに失敗しました: {exception}");
        }
        finally
        {
            Undo.CollapseUndoOperations(undoGroup);
        }
    }

    private static bool TryResolveDependencies(
        Scene scene,
        GameObject oldPlanet,
        out GameObject prefab,
        out UIcanvasCtrl uiCanvasCtrl,
        out SphericalPathfinder pathfinder,
        out CasinoPlanetMobSpawner mobSpawner,
        out Dictionary<string, Transform> reactiveObjects)
    {
        prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        uiCanvasCtrl = null;
        pathfinder = null;
        mobSpawner = null;
        reactiveObjects = new Dictionary<string, Transform>();

        if (prefab == null)
        {
            Debug.LogError(
                $"[CasinoPlanetTerrainSceneSwap] 先にプレハブ生成メニューを実行してください: {PrefabPath}");
            return false;
        }

        if (!prefab.TryGetComponent<PlanetCtrl>(out _)
            || !prefab.TryGetComponent<SphereCollider>(out _))
        {
            Debug.LogError(
                "[CasinoPlanetTerrainSceneSwap] 新惑星プレハブの構成が不正です。"
                + "PlanetCtrl と SphereCollider が必要です。");
            return false;
        }

        GameObject uiCanvasObject = FindRootObject(scene, "UI Canvas");
        if (uiCanvasObject == null
            || !uiCanvasObject.TryGetComponent(out uiCanvasCtrl))
        {
            Debug.LogError(
                "[CasinoPlanetTerrainSceneSwap] UI Canvas の UIcanvasCtrl が見つかりません。");
            return false;
        }

        GameObject pathfinderObject =
            FindRootObject(scene, "CasinoPlanet_PathfindingManager");
        if (pathfinderObject == null
            || !pathfinderObject.TryGetComponent(out pathfinder))
        {
            Debug.LogError(
                "[CasinoPlanetTerrainSceneSwap] CasinoPlanet_PathfindingManager の "
                + "SphericalPathfinder が見つかりません。");
            return false;
        }

        GameObject mobSpawnerObject =
            FindRootObject(scene, "CasinoPlanet_MobSpawner");
        if (mobSpawnerObject == null
            || !mobSpawnerObject.TryGetComponent(out mobSpawner))
        {
            Debug.LogError(
                "[CasinoPlanetTerrainSceneSwap] CasinoPlanet_MobSpawner の "
                + "CasinoPlanetMobSpawner が見つかりません。");
            return false;
        }

        for (int i = 0; i < ReactiveObjectNames.Length; i++)
        {
            string objectName = ReactiveObjectNames[i];
            Transform child = oldPlanet.transform.Find(objectName);
            if (child == null || child.parent != oldPlanet.transform)
            {
                Debug.LogError(
                    $"[CasinoPlanetTerrainSceneSwap] 旧惑星直下に {objectName} が見つかりません。");
                return false;
            }

            reactiveObjects.Add(objectName, child);
        }

        if (!reactiveObjects["NeonGlowLight_Cyan"].gameObject.TryGetComponent<Light>(out _)
            || !reactiveObjects["NeonGlowLight_Magenta"].gameObject.TryGetComponent<Light>(out _))
        {
            Debug.LogError(
                "[CasinoPlanetTerrainSceneSwap] ネオングローライトに Light がありません。");
            return false;
        }

        return true;
    }

    private static void DestroyTemporaryTerrainRoots(Scene scene)
    {
        GameObject[] roots = scene.GetRootGameObjects();
        for (int i = roots.Length - 1; i >= 0; i--)
        {
            if (roots[i] != null && roots[i].name == TemporaryTerrainName)
            {
                Undo.DestroyObjectImmediate(roots[i]);
            }
        }
    }

    private static void MoveReactiveObjects(
        Transform newPlanetRoot,
        Dictionary<string, Transform> reactiveObjects)
    {
        MoveReactiveObject(
            reactiveObjects["CasinoBgmReactor"],
            newPlanetRoot,
            Vector3.zero,
            Vector3.one);
        MoveReactiveObject(
            reactiveObjects["CasinoReactiveBloom"],
            newPlanetRoot,
            Vector3.zero,
            Vector3.one);

        Transform cyanLight = reactiveObjects["NeonGlowLight_Cyan"];
        MoveReactiveObject(
            cyanLight,
            newPlanetRoot,
            new Vector3(122.06f, 88.77f, -77.67f),
            Vector3.one);
        SetLightRange(cyanLight, 250f);

        Transform magentaLight = reactiveObjects["NeonGlowLight_Magenta"];
        MoveReactiveObject(
            magentaLight,
            newPlanetRoot,
            new Vector3(-122.06f, -88.77f, 77.67f),
            Vector3.one);
        SetLightRange(magentaLight, 250f);

        MoveReactiveObject(
            reactiveObjects["CasinoBeatBurst"],
            newPlanetRoot,
            Vector3.zero,
            new Vector3(5.55f, 5.55f, 5.55f));
    }

    private static void MoveReactiveObject(
        Transform target,
        Transform parent,
        Vector3 localPosition,
        Vector3 localScale)
    {
        Undo.SetTransformParent(target, parent, false, UndoGroupName);
        Undo.RecordObject(target, UndoGroupName);
        target.localPosition = localPosition;
        target.localScale = localScale;
    }

    private static void SetLightRange(Transform target, float range)
    {
        if (!target.gameObject.TryGetComponent<Light>(out var light))
        {
            throw new InvalidOperationException($"{target.name} に Light がありません。");
        }

        Undo.RecordObject(light, UndoGroupName);
        light.range = range;
    }

    private static void ConfigureMobSpawner(CasinoPlanetMobSpawner mobSpawner)
    {
        Undo.RecordObject(mobSpawner, UndoGroupName);
        SerializedObject serialized = new SerializedObject(mobSpawner);
        RequireProperty(serialized, "_spawnCountPerNpc").intValue = 6;
        RequireProperty(serialized, "_maxPolarAngleDeg").floatValue = 52f;
        RequireProperty(serialized, "_minSurfaceRadiusRatio").floatValue = 0.97f;
        serialized.ApplyModifiedProperties();
    }

    private static void SetObjectReference(
        UnityEngine.Object target,
        string propertyName,
        UnityEngine.Object value)
    {
        Undo.RecordObject(target, UndoGroupName);
        SerializedObject serialized = new SerializedObject(target);
        RequireProperty(serialized, propertyName).objectReferenceValue = value;
        serialized.ApplyModifiedProperties();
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

    private static void ValidateSwap(
        Scene scene,
        GameObject newPlanet,
        PlanetCtrl newPlanetCtrl,
        SphereCollider newSphereCollider,
        UIcanvasCtrl uiCanvasCtrl,
        SphericalPathfinder pathfinder,
        CasinoPlanetMobSpawner mobSpawner)
    {
        LogValidation(
            Mathf.Approximately(newPlanetCtrl.PlanetRadius, 100f),
            $"新惑星の PlanetRadius: {newPlanetCtrl.PlanetRadius:F3}（期待値 100.0）");

        int meshColliderCount = 0;
        bool allColliderLayersDefault = true;
        bool allMeshPathsIdentity = true;
        MeshFilter planetBaseMeshFilter = null;
        ValidateTerrainHierarchy(
            newPlanet.transform,
            newPlanet.transform,
            ref meshColliderCount,
            ref allColliderLayersDefault,
            ref allMeshPathsIdentity,
            ref planetBaseMeshFilter);
        LogValidation(
            meshColliderCount == ExpectedMeshColliderCount,
            $"MeshCollider 数: {meshColliderCount}（期待値 {ExpectedMeshColliderCount}）");
        LogValidation(
            allColliderLayersDefault,
            $"MeshCollider のレイヤーが全て Default(0): {allColliderLayersDefault}");

        SerializedObject uiSerialized = new SerializedObject(uiCanvasCtrl);
        SerializedObject pathfinderSerialized = new SerializedObject(pathfinder);
        SerializedObject spawnerSerialized = new SerializedObject(mobSpawner);
        SerializedObject planetSerialized = new SerializedObject(newPlanetCtrl);

        bool referencesValid =
            RequireProperty(uiSerialized, "m_CasinoPlanetCtrl").objectReferenceValue
                == newPlanetCtrl
            && RequireProperty(pathfinderSerialized, "_planet").objectReferenceValue
                == newPlanetCtrl
            && RequireProperty(spawnerSerialized, "_planetCtrl").objectReferenceValue
                == newPlanetCtrl
            && RequireProperty(planetSerialized, "Pathfinder").objectReferenceValue
                == pathfinder
            && RequireProperty(planetSerialized, "_planetCollider").objectReferenceValue
                == newSphereCollider;
        LogValidation(
            referencesValid,
            $"参照5本が全て新惑星へ接続済み: {referencesValid}");

        bool reactiveChildrenValid = true;
        for (int i = 0; i < ReactiveObjectNames.Length; i++)
        {
            Transform child = newPlanet.transform.Find(ReactiveObjectNames[i]);
            if (child == null || child.parent != newPlanet.transform)
            {
                reactiveChildrenValid = false;
                Debug.LogError(
                    $"[CasinoPlanetTerrainSceneSwap] 新惑星直下に "
                    + $"{ReactiveObjectNames[i]} がありません。");
            }
        }

        bool reactorReferencesValid = ValidateReactorReferences(newPlanet.transform);
        LogValidation(
            reactiveChildrenValid,
            $"BGM リアクティブ5個が新惑星直下へ移設済み: {reactiveChildrenValid}");
        LogValidation(
            reactorReferencesValid,
            $"CasinoPlanetBgmReactor の参照4種が非 null: {reactorReferencesValid}");

        bool oldPlanetRemoved = FindRootObject(scene, OldPlanetName) == null;
        bool temporaryTerrainRemoved =
            FindRootObject(scene, TemporaryTerrainName) == null;
        LogValidation(
            oldPlanetRemoved,
            $"旧惑星 {OldPlanetName} がシーンに残っていない: {oldPlanetRemoved}");
        LogValidation(
            temporaryTerrainRemoved,
            $"仮置き地形 {TemporaryTerrainName} がルートに残っていない: "
            + temporaryTerrainRemoved);

        LogValidation(
            allMeshPathsIdentity,
            $"新惑星ルートから各メッシュまでの transform identity: "
            + allMeshPathsIdentity);

        MeshFilter configuredMeshFilter =
            RequireProperty(planetSerialized, "_planetMeshFilter").objectReferenceValue
                as MeshFilter;
        bool planetBaseConfigured =
            configuredMeshFilter != null
            && configuredMeshFilter == planetBaseMeshFilter
            && configuredMeshFilter.gameObject.name == PlanetBaseName;
        string configuredName =
            configuredMeshFilter != null ? configuredMeshFilter.gameObject.name : "null";
        LogValidation(
            planetBaseConfigured,
            $"PlanetCtrl._planetMeshFilter: {configuredName}（期待値 {PlanetBaseName}）");

        bool mobSpawnerConfigured =
            RequireProperty(spawnerSerialized, "_spawnCountPerNpc").intValue == 6
            && Mathf.Approximately(
                RequireProperty(spawnerSerialized, "_maxPolarAngleDeg").floatValue,
                52f)
            && Mathf.Approximately(
                RequireProperty(spawnerSerialized, "_minSurfaceRadiusRatio").floatValue,
                0.97f);
        LogValidation(
            mobSpawnerConfigured,
            $"CasinoPlanetMobSpawner の設定値が 6 / 52 / 0.97: "
            + mobSpawnerConfigured);
    }

    private static void ValidateTerrainHierarchy(
        Transform current,
        Transform root,
        ref int meshColliderCount,
        ref bool allColliderLayersDefault,
        ref bool allMeshPathsIdentity,
        ref MeshFilter planetBaseMeshFilter)
    {
        if (current.gameObject.TryGetComponent<MeshFilter>(out var meshFilter)
            && meshFilter.sharedMesh != null)
        {
            if (current.gameObject.TryGetComponent<MeshCollider>(out _))
            {
                meshColliderCount++;
                if (current.gameObject.layer != 0)
                {
                    allColliderLayersDefault = false;
                    Debug.LogError(
                        $"[CasinoPlanetTerrainSceneSwap] MeshCollider のレイヤーが "
                        + $"Default ではありません: {current.name} / "
                        + $"{current.gameObject.layer}");
                }
            }

            if (!IsIdentityBelowRoot(current, root))
            {
                allMeshPathsIdentity = false;
                Debug.LogError(
                    $"[CasinoPlanetTerrainSceneSwap] transform が identity ではありません: "
                    + current.name);
            }

            if (current.name == PlanetBaseName)
            {
                planetBaseMeshFilter = meshFilter;
            }
        }

        for (int i = 0; i < current.childCount; i++)
        {
            ValidateTerrainHierarchy(
                current.GetChild(i),
                root,
                ref meshColliderCount,
                ref allColliderLayersDefault,
                ref allMeshPathsIdentity,
                ref planetBaseMeshFilter);
        }
    }

    private static bool IsIdentityBelowRoot(Transform target, Transform root)
    {
        Transform current = target;
        while (current != null && current != root)
        {
            if (current.localPosition != Vector3.zero
                || current.localRotation != Quaternion.identity
                || current.localScale != Vector3.one)
            {
                return false;
            }

            current = current.parent;
        }

        return current == root;
    }

    private static bool ValidateReactorReferences(Transform newPlanetRoot)
    {
        Transform reactorTransform = newPlanetRoot.Find("CasinoBgmReactor");
        if (reactorTransform == null
            || !reactorTransform.gameObject.TryGetComponent<CasinoPlanetBgmReactor>(
                out var reactor))
        {
            return false;
        }

        SerializedObject serialized = new SerializedObject(reactor);
        if (RequireProperty(serialized, "m_UICanvasCtrl").objectReferenceValue == null
            || RequireProperty(serialized, "m_ReactiveBloomVolume").objectReferenceValue
                == null)
        {
            return false;
        }

        SerializedProperty lights =
            RequireProperty(serialized, "m_ReactiveLights");
        if (lights.arraySize < 2)
        {
            return false;
        }

        for (int i = 0; i < lights.arraySize; i++)
        {
            if (lights.GetArrayElementAtIndex(i).objectReferenceValue == null)
            {
                return false;
            }
        }

        SerializedProperty burstSystems =
            RequireProperty(serialized, "m_BeatBurstSystems");
        if (burstSystems.arraySize < 1)
        {
            return false;
        }

        for (int i = 0; i < burstSystems.arraySize; i++)
        {
            if (burstSystems.GetArrayElementAtIndex(i).objectReferenceValue == null)
            {
                return false;
            }
        }

        return true;
    }

    private static GameObject FindRootObject(Scene scene, string objectName)
    {
        return HomeSceneHierarchy.FindRoot(scene, objectName);
    }

    private static void LogValidation(bool success, string message)
    {
        if (success)
        {
            Debug.Log($"[CasinoPlanetTerrainSceneSwap] {message}");
        }
        else
        {
            Debug.LogError($"[CasinoPlanetTerrainSceneSwap] {message}");
        }
    }
}

#endif

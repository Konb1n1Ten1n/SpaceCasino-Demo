using System;
using System.Linq;
using SpaceCasino.Casino;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

public static partial class OrbitRoulettePrototype
{
    const string GuardName = "COL_Ball_Guard";
    const string TrackName = "COL_Wheel_Track";
    const string BodyMaterialFile = "OrbitSurface.physicMaterial";
    const string GuardMaterialFile = "OrbitGuard.physicMaterial";
    const string TrackMaterialFile = "OrbitTrack.physicMaterial";
    const string DividerMaterialFile = "OrbitDivider.physicMaterial";

    static void PrepareImports()
    {
        PrepareModel(TableFile, false);
        PrepareModel(BallFile, false);
        PrepareModel(CollidersFile, true);
    }

    static void PrepareModel(string filename, bool colliders)
    {
        var importer = (ModelImporter)AssetImporter.GetAtPath(Root + filename);
        importer.bakeAxisConversion = true;
        importer.preserveHierarchy = true;
        importer.isReadable = colliders;
        importer.addCollider = false;
        if (colliders) importer.meshOptimizationFlags = 0;
        importer.SaveAndReimport();
    }

    static PhysicsMaterial MakePhysics(bool guard)
    {
        string path = Root + (guard ? GuardMaterialFile : BodyMaterialFile);
        var material = AssetDatabase.LoadAssetAtPath<PhysicsMaterial>(path);
        if (material != null) return material;
        material = new PhysicsMaterial(guard ? GuardName : nameof(OrbitRouletteWheel))
        {
            dynamicFriction = guard ? 0f : .07f,
            staticFriction = guard ? 0f : .09f,
            bounciness = guard ? .24f : .21f,
            frictionCombine = guard ? PhysicsMaterialCombine.Minimum : PhysicsMaterialCombine.Average,
            bounceCombine = PhysicsMaterialCombine.Minimum
        };
        AssetDatabase.CreateAsset(material, path);
        return material;
    }

    static Collider[] AddCollision(Transform rig, bool convex, int layer, PhysicsMaterial material, PhysicsMaterial guard)
    {
        foreach (var filter in rig.GetComponentsInChildren<MeshFilter>())
        {
            var obj = filter.gameObject;
            obj.layer = layer;
            var collider = obj.AddComponent<MeshCollider>();
            collider.sharedMesh = filter.sharedMesh;
            collider.convex = convex;
            collider.contactOffset = .00025f;
            collider.sharedMaterial = obj.name == GuardName ? guard : material;
            if (obj.TryGetComponent(out MeshRenderer renderer)) Object.DestroyImmediate(renderer);
            Object.DestroyImmediate(filter);
        }
        return rig.GetComponentsInChildren<Collider>();
    }

    static Rigidbody AddBall(GameObject ball, PhysicsMaterial material)
    {
        var body = ball.AddComponent<Rigidbody>();
        body.mass = .004f;
        body.useGravity = false;
        body.linearDamping = .08f;
        body.angularDamping = .1f;
        body.solverIterations = 12;
        body.solverVelocityIterations = 6;
        body.maxAngularVelocity = 280f;
        body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        body.detectCollisions = false;

        var collider = ball.AddComponent<SphereCollider>();
        collider.radius = .007f;
        collider.contactOffset = .00025f;
        collider.sharedMaterial = material;
        return body;
    }

    static BetArea[] AddPocketTargets(Transform rotor, Transform pivot)
    {
        var result = new BetArea[s_PocketOrder.Length];
        int layer = LayerMask.NameToLayer(PocketLayer);
        for (int i = 0; i < s_PocketOrder.Length; i++)
        {
            int number = s_PocketOrder[i];
            // Unityへ取り込んだ番号帯は、緑の0からrotor.upの負方向に並ぶ。
            float angle = -2 * Mathf.PI * i / s_PocketOrder.Length;
            Vector3 radial = rotor.right * Mathf.Cos(angle) + rotor.up * Mathf.Sin(angle);
            var pocket = new GameObject(nameof(BetArea) + number);
            pocket.layer = layer;
            pocket.transform.SetParent(pivot, false);
            pocket.transform.SetPositionAndRotation(pivot.position + radial * .096f - pivot.up * .004f,
                Quaternion.LookRotation(radial, pivot.up));
            var collider = pocket.AddComponent<BoxCollider>();
            collider.isTrigger = true;
            collider.size = new Vector3(.009f, .009f, .019f);
            result[number] = pocket.AddComponent<BetArea>();
            result[number].SetRole((BettingDividend)number);
        }
        return result;
    }

    [MenuItem(PreviewMenu)]
    public static void PreviewAtSelection()
    {
        if (!Application.isPlaying || !OrbitRouletteTable.IsSoloSession || Selection.activeGameObject == null) return;
        var ui = CameraManager.Instance != null ? CameraManager.Instance.UICanvasCtrl : null;
        if (ui == null || !ui.IsAtCasinoPlanet || ui.IsCasinoPlaying || ui.IsCasinoPlazaModeActive) return;
        var original = Selection.activeGameObject.GetComponentInParent<RouletteCtrl>();
        if (original == null || !original.gameObject.activeInHierarchy) return;

        RestorePreview();
        var prefab = Load<GameObject>(PrefabPath);
        var location = original.transform;
        s_Preview = Object.Instantiate(prefab, location.position, location.rotation);
        SceneManager.MoveGameObjectToScene(s_Preview, location.gameObject.scene);
        s_Preview.transform.SetParent(location.parent, true);
        s_Original = original;
        original.gameObject.SetActive(false);
        Selection.activeGameObject = s_Preview;
        EditorApplication.update += WatchPreview;
        EditorApplication.playModeStateChanged += OnPreviewPlayModeChanged;
    }

    [MenuItem(RestoreMenu)]
    public static void RestorePreview()
    {
        if (!Application.isPlaying) return;
        var ui = CameraManager.Instance != null ? CameraManager.Instance.UICanvasCtrl : null;
        if (ui != null && (ui.IsCasinoPlaying || ui.IsCasinoPlazaModeActive)) return;
        RestorePreviewObjects();
    }

    static void WatchPreview()
    {
        if (s_Preview == null || !OrbitRouletteTable.IsSoloSession) RestorePreviewObjects();
    }

    static void OnPreviewPlayModeChanged(PlayModeStateChange state)
    {
        if (state == PlayModeStateChange.ExitingPlayMode) RestorePreviewObjects();
    }

    static void RestorePreviewObjects()
    {
        EditorApplication.update -= WatchPreview;
        EditorApplication.playModeStateChanged -= OnPreviewPlayModeChanged;
        if (s_Preview != null)
        {
            s_Preview.SetActive(false);
            Object.Destroy(s_Preview);
        }
        if (s_Original != null)
        {
            s_Original.gameObject.SetActive(true);
            Selection.activeGameObject = s_Original.gameObject;
        }
        s_Preview = null;
        s_Original = null;
    }
}

using System;
using System.Linq;
using SpaceCasino.Casino;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

public static partial class OrbitRoulettePrototype
{
    const string Root = "Assets/Models/OrbitRoulette/";
    const string PrefabPath = Root + "pfb_OrbitRoulette.prefab";
    // 天板の元の形を保ち、既存卓と同じ幅 2.90 m になるように卓全体を拡大する。
    const float TableScale = 2.9048786f;
    const string DefaultTable = "Assets/Prefabs/CasinoTable/PlanetVariants/pfb_Roulette_Planet.prefab";
    const string FontPath = "Assets/Fonts/ShinRetroMaruGothic-Medium SDF.asset";
    const string BuildMenu = "Tools/SpaceCasino/Orbit Roulette/Build Prototype Prefab";
    const string PreviewMenu = "Tools/SpaceCasino/Orbit Roulette/Preview At Selected Table";
    const string RestoreMenu = "Tools/SpaceCasino/Orbit Roulette/Restore Table";
    const string TableFile = "R09-2_Table.fbx";
    const string CollidersFile = "R09-2_Colliders.fbx";
    const string BallFile = "R09-2_Ball.fbx";
    const string PivotName = "R09-2_Wheel_Pivot";
    const string RotorName = "R09-2_Wheel_Rotor";
    const string StaticColliderRoot = "COL_Static";
    const string MovingColliderRoot = "COL_Rotor";
    const string RouletteLayer = "Roulette";
    const string PocketLayer = "Roulette_Betarea";

    static readonly int[] s_PocketOrder =
    {
        0, 32, 15, 19, 4, 21, 2, 25, 17, 34, 6, 27, 13, 36, 11, 30, 8, 23, 10, 5,
        24, 16, 33, 1, 20, 14, 31, 9, 22, 18, 29, 7, 28, 12, 35, 3, 26
    };

    static GameObject s_Preview;
    static RouletteCtrl s_Original;

    [MenuItem(BuildMenu)]
    public static void BuildPrefab()
    {
        if (Application.isPlaying) return;
        PrepareImports();
        Scene previous = SceneManager.GetActiveScene();
        Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
        try
        {
            if (SceneManager.GetActiveScene() != scene && !SceneManager.SetActiveScene(scene))
                throw new InvalidOperationException(nameof(scene));
            AssemblePrefab(scene);
        }
        finally
        {
            if (previous.IsValid() && previous.isLoaded) SceneManager.SetActiveScene(previous);
            EditorSceneManager.CloseScene(scene, true);
        }
    }

    static void AssemblePrefab(Scene scene)
    {
        int layer = LayerMask.NameToLayer(RouletteLayer);
        var table = InstantiateSource(TableFile, scene);
        table.name = "pfb_OrbitRoulette";
        var pivot = Find(table, PivotName);
        var rotor = Find(table, RotorName);
        var collision = InstantiateSource(CollidersFile, scene);
        var fixedRig = Find(collision, StaticColliderRoot);
        var rotorRig = Find(collision, MovingColliderRoot);
        fixedRig.SetParent(table.transform, true);
        rotorRig.SetParent(pivot, true);
        Object.DestroyImmediate(collision);

        var bodyMaterial = MakePhysics(false);
        var stationary = AddCollision(fixedRig, false, layer, bodyMaterial, MakePhysics(true));
        var spinning = AddCollision(rotorRig, true, layer, bodyMaterial, null);
        var body = pivot.gameObject.AddComponent<Rigidbody>();
        body.mass = .55f;
        body.angularDamping = .1f;
        body.useGravity = false;
        body.isKinematic = true;
        body.solverIterations = 12;
        body.solverVelocityIterations = 6;
        var axle = pivot.gameObject.AddComponent<HingeJoint>();
        axle.axis = Vector3.up;
        axle.autoConfigureConnectedAnchor = false;
        axle.connectedAnchor = pivot.position;

        var ballObject = InstantiateSource(BallFile, scene);
        ballObject.transform.SetParent(table.transform, false);
        var ball = AddBall(ballObject, bodyMaterial);
        var pocketMarks = AddPocketTargets(rotor, pivot);
        var detector = ballObject.AddComponent<RouletteBallPocketDetector>();
        var detectorData = new SerializedObject(detector);
        detectorData.FindProperty("m_SettleTime").floatValue = .5f;
        detectorData.FindProperty("m_DetectRadius").floatValue = .0085f;
        detectorData.FindProperty("m_GracePeriod").floatValue = 0f;
        detectorData.FindProperty("m_RequireContinuousSettle").boolValue = true;
        detectorData.FindProperty("m_RelativeVelThreshold").floatValue = .045f * .045f;
        detectorData.FindProperty("m_ImpactMinRelativeSpeed").floatValue = .14f;
        detectorData.FindProperty("m_ImpactMaxRelativeSpeed").floatValue = 1.2f;
        detectorData.ApplyModifiedPropertiesWithoutUndo();

        var wheel = table.AddComponent<OrbitRouletteWheel>();
        var visual = MakeAppearance(table, ballObject, pivot);
        var wheelData = new SerializedObject(wheel);
        wheelData.FindProperty("m_Rotor").objectReferenceValue = body;
        wheelData.FindProperty("m_Ball").objectReferenceValue = ball;
        wheelData.FindProperty("m_Axle").objectReferenceValue = axle;
        wheelData.FindProperty("m_Detector").objectReferenceValue = detector;
        wheelData.FindProperty("m_PocketMarker").objectReferenceValue = visual.marker;
        wheelData.FindProperty("m_OuterTrack").objectReferenceValue =
            stationary.Single(collider => collider.name == TrackName);
        wheelData.FindProperty("m_TrackMaterial").objectReferenceValue = Load<PhysicsMaterial>(Root + TrackMaterialFile);
        wheelData.FindProperty("m_DividerMaterial").objectReferenceValue = Load<PhysicsMaterial>(Root + DividerMaterialFile);
        BindArray(wheelData.FindProperty("m_Pockets"), pocketMarks);
        BindArray(wheelData.FindProperty("m_FixedColliders"), stationary);
        BindArray(wheelData.FindProperty("m_RotorColliders"), spinning);
        wheelData.ApplyModifiedPropertiesWithoutUndo();

        var view = table.AddComponent<OrbitRouletteView>();
        var viewData = new SerializedObject(view);
        viewData.FindProperty("m_Font").objectReferenceValue = Load<TMP_FontAsset>(FontPath);
        viewData.FindProperty("m_Japanese").objectReferenceValue = Load<TextAsset>(Root + "OrbitRoulette_JP.txt");
        viewData.ApplyModifiedPropertiesWithoutUndo();

        var existing = Load<GameObject>(DefaultTable).GetComponentInChildren<RouletteCtrl>(true);
        var player = new SerializedObject(existing).FindProperty("m_PlayerData").objectReferenceValue;
        if (player == null) throw new InvalidOperationException(DefaultTable);
        var target = new SerializedObject(table.AddComponent<OrbitRouletteTable>());
        target.FindProperty("m_PlayerData").objectReferenceValue = player;
        target.FindProperty("m_Wheel").objectReferenceValue = wheel;
        target.FindProperty("m_View").objectReferenceValue = view;
        target.FindProperty("m_BetCamera").objectReferenceValue = visual.betCamera;
        target.FindProperty("m_SpinCamera").objectReferenceValue = visual.spinCamera;
        target.FindProperty("m_Leg").objectReferenceValue = visual.leg;
        target.FindProperty("m_LegMaterialSlot").intValue = 1;
        target.FindProperty("m_Trim").objectReferenceValue = visual.trim;
        target.FindProperty("m_Spindle").objectReferenceValue = visual.spindle;
        target.FindProperty("m_MeterFill").objectReferenceValue = visual.meter;
        target.FindProperty("m_LaunchSweep").objectReferenceValue = visual.launchSweep;
        var launchPath = target.FindProperty("m_LaunchPath");
        launchPath.arraySize = s_LegLightPath.Length;
        for (int i = 0; i < s_LegLightPath.Length; i++)
            launchPath.GetArrayElementAtIndex(i).vector3Value = s_LegLightPath[i];
        target.ApplyModifiedPropertiesWithoutUndo();
        table.transform.localScale = Vector3.one * TableScale;
        var saved = PrefabUtility.SaveAsPrefabAsset(table, PrefabPath);
        if (saved == null) throw new InvalidOperationException(PrefabPath);
    }

    static T Load<T>(string path) where T : Object
    {
        T asset = AssetDatabase.LoadAssetAtPath<T>(path);
        if (asset == null) throw new InvalidOperationException(path);
        return asset;
    }

    static GameObject InstantiateSource(string name, Scene scene)
    {
        var asset = Load<GameObject>(Root + name);
        var copy = (GameObject)PrefabUtility.InstantiatePrefab(asset, scene);
        PrefabUtility.UnpackPrefabInstance(copy, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
        return copy;
    }

    static Transform Find(GameObject root, string name) =>
        root.GetComponentsInChildren<Transform>(true).Single(t => t.name == name);

    static void BindArray<T>(SerializedProperty property, T[] values) where T : Object
    {
        property.arraySize = values.Length;
        for (int i = 0; i < values.Length; i++)
            property.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
    }
}

#if UNITY_EDITOR

using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// カジノ惑星の環境装飾 FBX から部品プレハブを生成する。
/// </summary>
public sealed class CasinoPlanetEnvironmentPrefabGenerator
{
    private const string EnvironmentFolderPath =
        "Assets/Models/PlanetCasino/Environment";
    private const string PrefabFolderPath =
        EnvironmentFolderPath + "/Prefabs";
    private const int ObstacleLayer = 16;

    private static readonly string[] FbxFileNames =
    {
        "Benches.fbx",
        "Crystals.fbx",
        "Decorations.fbx",
        "EmissiveLines.fbx",
        "Fountain.fbx",
        "Holograms.fbx",
        "Lamps.fbx",
        "Pedestals.fbx",
        "Portal.fbx",
        "Railings.fbx",
        "Signs.fbx",
        "Vegetation.fbx"
    };

    private static readonly Dictionary<string, string> ColliderMeshNames =
        new Dictionary<string, string>
        {
            { "SM_Railing_Straight_2m", "COL_Railing_Straight_2m" },
            { "SM_Railing_Straight_4m", "COL_Railing_Straight_4m" },
            { "SM_Bench_Back", "COL_Bench_Back" },
            { "SM_Bench_NoBack", "COL_Bench_NoBack" },
            { "SM_Fountain_CentralHub", "COL_Fountain_CentralHub" }
        };

    private static readonly HashSet<string> SelfMeshObstacleNames =
        new HashSet<string>
        {
            "SM_Railing_Curve_4m",
            "SM_Railing_Post",
            "SM_Railing_EndCap",
            "SM_Hedge_Straight_2m",
            "SM_Hedge_Straight_4m",
            "SM_Hedge_Corner",
            "SM_Hedge_Arc_4m",
            "SM_Pedestal_Round_2m",
            "SM_Pedestal_Round_4m",
            "SM_Pedestal_Round_8m",
            "SM_Pedestal_Gate_4m"
        };

    private static readonly Dictionary<string, CapsuleSettings> ObstacleCapsules =
        new Dictionary<string, CapsuleSettings>
        {
            { "SM_Tree_Cone_A", new CapsuleSettings(0.18f, 2f, 1f) },
            { "SM_Tree_Sphere_A", new CapsuleSettings(0.20f, 2.05f, 1.03f) },
            { "SM_Tree_Palm_A", new CapsuleSettings(0.16f, 2.85f, 1.43f) }
        };

    private static readonly Dictionary<string, CapsuleSettings> DefaultCapsules =
        new Dictionary<string, CapsuleSettings>
        {
            { "SM_Lamp_Casino_A", new CapsuleSettings(0.09f, 3f, 1.5f) },
            { "SM_Lamp_Casino_B", new CapsuleSettings(0.11f, 3.5f, 1.75f) },
            { "SM_Sign_Direction_A", new CapsuleSettings(0.08f, 1.8f, 0.9f) },
            { "SM_BoundaryPole_Plain", new CapsuleSettings(0.08f, 1.2f, 0.6f) },
            { "SM_BoundaryPole_Link", new CapsuleSettings(0.08f, 1.2f, 0.6f) },
            { "SM_Plant_Potted_A", new CapsuleSettings(0.23f, 0.9f, 0.45f) },
            { "SM_Plant_Potted_B", new CapsuleSettings(0.20f, 1.2f, 0.6f) }
        };

    private static readonly Dictionary<string, BoxSettings> DefaultBoxes =
        new Dictionary<string, BoxSettings>
        {
            {
                "SM_Sign_Area_L",
                new BoxSettings(
                    new Vector3(2.98f, 2.60f, 0.21f),
                    new Vector3(0f, 1.30f, 0f))
            },
            {
                "SM_Sign_Area_S",
                new BoxSettings(
                    new Vector3(1.98f, 2.00f, 0.18f),
                    new Vector3(0f, 1.00f, 0f))
            },
            {
                "SM_Suit_Mount_Stand",
                new BoxSettings(
                    new Vector3(0.85f, 1.60f, 0.67f),
                    new Vector3(0f, 0.80f, 0f))
            }
        };

    private static readonly HashSet<string> BoundsBoxNames =
        new HashSet<string>
        {
            "SM_Neon_CardDeck",
            "SM_Neon_Roulette",
            "SM_Neon_Chinchiro",
            "SM_Neon_CentralHub",
            "SM_Neon_Portal"
        };

    private static readonly HashSet<string> DefaultSelfMeshColliderNames =
        new HashSet<string>
        {
            "SM_Portal_Device",
            "SM_Suit_Mount_Floor",
            "SM_Crystal_S",
            "SM_Crystal_M",
            "SM_Crystal_L",
            "SM_CrystalCluster_M",
            "SM_CrystalCluster_L",
            "SM_Hologram_Emitter_Base",
            "SM_Handrail_Post",
            "SM_Handrail_Bar_2m",
            "SM_Handrail_EndCurl"
        };

    private static readonly HashSet<string> NoColliderNames =
        new HashSet<string>
        {
            "SM_Line_Arc_R4",
            "SM_Line_Cross",
            "SM_Line_Curve_45",
            "SM_Line_Curve_90",
            "SM_Line_Ring_4m",
            "SM_Line_Ring_8m",
            "SM_Line_Straight_2m",
            "SM_Line_Straight_4m",
            "SM_Line_Tee",
            "SM_Hologram_Card",
            "SM_Hologram_Roulette",
            "SM_Hologram_Dice",
            "SM_Hologram_Eye",
            "SM_Hologram_Entrance",
            "SM_Hologram_Portal",
            "SM_Sign_Direction_Arrow",
            "SM_Suit_Heart",
            "SM_Suit_Diamond",
            "SM_Suit_Club",
            "SM_Suit_Spade",
            "SM_Suit_Coin",
            "SM_Suit_Dice",
            "SM_Suit_Mount_Wall",
            "SM_Fountain_CentralHub_Water",
            "SM_Fountain_Ornament_Spade",
            "SM_Fountain_Ornament_Coin",
            "SM_Fountain_Ornament_Dice",
            "SM_BoundaryPole_Bar_2m",
            "SM_Plant_Ground_A",
            "SM_Plant_Ground_B"
        };

    private static readonly Dictionary<string, string[]> FxNamesByMesh =
        new Dictionary<string, string[]>
        {
            { "SM_Crystal_S", new[] { "FX_CrystalGlow_Crystal_S" } },
            { "SM_Crystal_M", new[] { "FX_CrystalGlow_Crystal_M" } },
            { "SM_Crystal_L", new[] { "FX_CrystalGlow_Crystal_L" } },
            {
                "SM_CrystalCluster_M",
                new[] { "FX_CrystalGlow_CrystalCluster_M" }
            },
            {
                "SM_CrystalCluster_L",
                new[] { "FX_CrystalGlow_CrystalCluster_L" }
            },
            { "SM_Pedestal_Gate_4m", new[] { "FX_CrystalGlow_GatePedestal" } },
            { "SM_Fountain_CentralHub", new[] { "FX_Fountain_Center" } },
            {
                "SM_Fountain_CentralHub_Water",
                new[]
                {
                    "FX_Water_Center",
                    "FX_Water_E",
                    "FX_Water_N",
                    "FX_Water_S",
                    "FX_Water_W"
                }
            },
            { "SM_Hologram_Emitter_Base", new[] { "FX_Hologram_Emitter" } },
            {
                "SM_Lamp_Casino_A",
                new[] { "FX_Light_Casino_A", "FX_Spotlight_Casino_A" }
            },
            {
                "SM_Lamp_Casino_B",
                new[]
                {
                    "FX_Light_Casino_B",
                    "FX_Spotlight_Casino_B_NX",
                    "FX_Spotlight_Casino_B_NY",
                    "FX_Spotlight_Casino_B_PX",
                    "FX_Spotlight_Casino_B_PY"
                }
            },
            {
                "SM_Portal_Device",
                new[]
                {
                    "FX_Light_Portal_1",
                    "FX_Light_Portal_2",
                    "FX_Light_Portal_3",
                    "FX_Light_Portal_4",
                    "FX_Portal_Center"
                }
            },
            { "SM_Sign_Area_L", new[] { "FX_SignFace_L" } },
            { "SM_Sign_Area_S", new[] { "FX_SignFace_S" } }
        };

    private readonly struct CapsuleSettings
    {
        public CapsuleSettings(float radius, float height, float centerY)
        {
            Radius = radius;
            Height = height;
            CenterY = centerY;
        }

        public float Radius { get; }
        public float Height { get; }
        public float CenterY { get; }
    }

    private readonly struct BoxSettings
    {
        public BoxSettings(Vector3 size, Vector3 center)
        {
            Size = size;
            Center = center;
        }

        public Vector3 Size { get; }
        public Vector3 Center { get; }
    }

    private CasinoPlanetEnvironmentPrefabGenerator()
    {
    }

    [MenuItem(
        "Tools/SpaceCasino/Casino Planet Environment/Generate Part Prefabs")]
    private static void GeneratePartPrefabs()
    {
        EnsurePrefabFolder();

        int generatedCount = 0;
        HashSet<string> discoveredMeshNames = new HashSet<string>();

        for (int i = 0; i < FbxFileNames.Length; i++)
        {
            string fbxPath =
                $"{EnvironmentFolderPath}/{FbxFileNames[i]}";
            GameObject modelRoot =
                AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
            if (modelRoot == null)
            {
                Debug.LogError(
                    $"[CasinoPlanetEnvironmentPrefabGenerator] FBX を読み込めません: {fbxPath}");
                continue;
            }

            Dictionary<string, MeshFilter> meshFilters = new Dictionary<string, MeshFilter>();
            Dictionary<string, Transform> transforms = new Dictionary<string, Transform>();
            CollectModelObjects(modelRoot.transform, meshFilters, transforms);

            foreach (KeyValuePair<string, MeshFilter> entry in meshFilters)
            {
                if (!entry.Key.StartsWith("SM_", StringComparison.Ordinal))
                {
                    continue;
                }

                discoveredMeshNames.Add(entry.Key);
                if (CreateOrUpdatePrefab(
                        entry.Key,
                        entry.Value,
                        meshFilters,
                        transforms,
                        modelRoot.transform))
                {
                    generatedCount++;
                }
            }
        }

        LogMissingExpectedMeshes(discoveredMeshNames);
        AssetDatabase.SaveAssets();
        Debug.Log(
            $"[CasinoPlanetEnvironmentPrefabGenerator] 部品プレハブを生成/更新しました: {generatedCount}件");
    }

    private static void EnsurePrefabFolder()
    {
        if (!AssetDatabase.IsValidFolder(PrefabFolderPath))
        {
            AssetDatabase.CreateFolder(EnvironmentFolderPath, "Prefabs");
        }
    }

    private static void LogMissingExpectedMeshes(
        HashSet<string> discoveredMeshNames)
    {
        HashSet<string> expectedMeshNames = new HashSet<string>();
        expectedMeshNames.UnionWith(ColliderMeshNames.Keys);
        expectedMeshNames.UnionWith(SelfMeshObstacleNames);
        expectedMeshNames.UnionWith(ObstacleCapsules.Keys);
        expectedMeshNames.UnionWith(DefaultCapsules.Keys);
        expectedMeshNames.UnionWith(DefaultBoxes.Keys);
        expectedMeshNames.UnionWith(BoundsBoxNames);
        expectedMeshNames.UnionWith(DefaultSelfMeshColliderNames);
        expectedMeshNames.UnionWith(NoColliderNames);

        foreach (string expectedMeshName in expectedMeshNames)
        {
            if (!discoveredMeshNames.Contains(expectedMeshName))
            {
                Debug.LogError(
                    $"[CasinoPlanetEnvironmentPrefabGenerator] 描画メッシュが見つかりません: {expectedMeshName}");
            }
        }
    }

    private static void CollectModelObjects(
        Transform current,
        Dictionary<string, MeshFilter> meshFilters,
        Dictionary<string, Transform> transforms)
    {
        transforms[current.name] = current;

        if (current.TryGetComponent<MeshFilter>(out MeshFilter meshFilter)
            && meshFilter.sharedMesh != null)
        {
            meshFilters[meshFilter.sharedMesh.name] = meshFilter;
        }

        for (int i = 0; i < current.childCount; i++)
        {
            CollectModelObjects(
                current.GetChild(i), meshFilters, transforms);
        }
    }

    private static bool CreateOrUpdatePrefab(
        string meshName,
        MeshFilter sourceMeshFilter,
        IReadOnlyDictionary<string, MeshFilter> meshFilters,
        IReadOnlyDictionary<string, Transform> transforms,
        Transform modelRoot)
    {
        if (!sourceMeshFilter.TryGetComponent<MeshRenderer>(
                out MeshRenderer sourceRenderer))
        {
            Debug.LogError(
                $"[CasinoPlanetEnvironmentPrefabGenerator] MeshRenderer が見つかりません: {meshName}");
            return false;
        }

        GameObject root = new GameObject(meshName)
        {
            layer = 0,
            tag = "Untagged"
        };
        root.transform.localPosition = Vector3.zero;
        root.transform.localRotation = Quaternion.identity;
        root.transform.localScale = Vector3.one;

        try
        {
            MeshFilter meshFilter = root.AddComponent<MeshFilter>();
            meshFilter.sharedMesh = sourceMeshFilter.sharedMesh;

            MeshRenderer meshRenderer = root.AddComponent<MeshRenderer>();
            meshRenderer.sharedMaterials = sourceRenderer.sharedMaterials;

            ConfigureColliderAndLayer(
                root, meshName, sourceMeshFilter.sharedMesh, meshFilters);
            CopyFxAttachmentPoints(
                root.transform, meshName, transforms, modelRoot);

            GameObjectUtility.SetStaticEditorFlags(
                root,
                StaticEditorFlags.BatchingStatic
                | StaticEditorFlags.OccluderStatic
                | StaticEditorFlags.OccludeeStatic);

            string prefabPath =
                $"{PrefabFolderPath}/pfb_{meshName}.prefab";
            GameObject savedPrefab =
                PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            if (savedPrefab == null)
            {
                Debug.LogError(
                    $"[CasinoPlanetEnvironmentPrefabGenerator] プレハブを保存できません: {prefabPath}");
                return false;
            }

            return true;
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }
    }

    private static void ConfigureColliderAndLayer(
        GameObject root,
        string meshName,
        Mesh ownMesh,
        IReadOnlyDictionary<string, MeshFilter> meshFilters)
    {
        if (ColliderMeshNames.TryGetValue(
                meshName, out string colliderMeshName))
        {
            root.layer = ObstacleLayer;
            if (!meshFilters.TryGetValue(
                    colliderMeshName, out MeshFilter colliderMeshFilter)
                || colliderMeshFilter.sharedMesh == null)
            {
                Debug.LogError(
                    $"[CasinoPlanetEnvironmentPrefabGenerator] 対応するコライダーメッシュが見つかりません: {meshName} ← {colliderMeshName}");
                return;
            }

            AddMeshCollider(root, colliderMeshFilter.sharedMesh);
            return;
        }

        if (SelfMeshObstacleNames.Contains(meshName))
        {
            root.layer = ObstacleLayer;
            AddMeshCollider(root, ownMesh);
            return;
        }

        if (ObstacleCapsules.TryGetValue(
                meshName, out CapsuleSettings obstacleCapsule))
        {
            root.layer = ObstacleLayer;
            AddCapsuleCollider(root, obstacleCapsule);
            return;
        }

        if (DefaultCapsules.TryGetValue(
                meshName, out CapsuleSettings defaultCapsule))
        {
            AddCapsuleCollider(root, defaultCapsule);
            return;
        }

        if (DefaultBoxes.TryGetValue(
                meshName, out BoxSettings defaultBox))
        {
            AddBoxCollider(root, defaultBox.Size, defaultBox.Center);
            return;
        }

        if (BoundsBoxNames.Contains(meshName))
        {
            AddBoxCollider(root, ownMesh.bounds.size, ownMesh.bounds.center);
            return;
        }

        if (DefaultSelfMeshColliderNames.Contains(meshName))
        {
            AddMeshCollider(root, ownMesh);
        }
    }

    private static void AddMeshCollider(GameObject root, Mesh mesh)
    {
        MeshCollider collider = root.AddComponent<MeshCollider>();
        collider.sharedMesh = mesh;
        collider.convex = false;
    }

    private static void AddCapsuleCollider(
        GameObject root, CapsuleSettings settings)
    {
        CapsuleCollider collider = root.AddComponent<CapsuleCollider>();
        collider.radius = settings.Radius;
        collider.height = settings.Height;
        collider.center = new Vector3(0f, settings.CenterY, 0f);
        collider.direction = 1;
    }

    private static void AddBoxCollider(
        GameObject root, Vector3 size, Vector3 center)
    {
        BoxCollider collider = root.AddComponent<BoxCollider>();
        collider.size = size;
        collider.center = center;
    }

    private static void CopyFxAttachmentPoints(
        Transform prefabRoot,
        string meshName,
        IReadOnlyDictionary<string, Transform> transforms,
        Transform modelRoot)
    {
        if (!FxNamesByMesh.TryGetValue(meshName, out string[] fxNames))
        {
            return;
        }

        for (int i = 0; i < fxNames.Length; i++)
        {
            string fxName = fxNames[i];
            if (!transforms.TryGetValue(fxName, out Transform sourceFx))
            {
                Debug.LogError(
                    $"[CasinoPlanetEnvironmentPrefabGenerator] FX 取付点が見つかりません: {meshName} ← {fxName}");
                continue;
            }

            GameObject fxObject = new GameObject(fxName);
            Transform fxTransform = fxObject.transform;
            fxTransform.SetParent(prefabRoot, false);
            fxTransform.localPosition =
                modelRoot.InverseTransformPoint(sourceFx.position);
            fxTransform.localRotation =
                Quaternion.Inverse(modelRoot.rotation) * sourceFx.rotation;
            fxTransform.localScale = GetRelativeScale(modelRoot, sourceFx);
        }
    }

    private static Vector3 GetRelativeScale(
        Transform modelRoot, Transform source)
    {
        Vector3 rootScale = modelRoot.lossyScale;
        Vector3 sourceScale = source.lossyScale;
        return new Vector3(
            SafeDivide(sourceScale.x, rootScale.x),
            SafeDivide(sourceScale.y, rootScale.y),
            SafeDivide(sourceScale.z, rootScale.z));
    }

    private static float SafeDivide(float value, float divisor)
    {
        return Mathf.Abs(divisor) > Mathf.Epsilon ? value / divisor : value;
    }
}

#endif

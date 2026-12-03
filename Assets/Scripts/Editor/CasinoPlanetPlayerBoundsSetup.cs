using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class CasinoPlanetPlayerBoundsSetup
{
    const string PlanetRootPath = "/PlanetCasino_Terrain";
    const string TerrainRootPath = "/PlanetCasino_Terrain/mdl_CasinoPlanet_Terrain";
    const string BoundsAssetPath = "Assets/SOdata/Environment/CasinoPlanetSurfaceBounds.asset";
    const float PlanetRadius = 100f;
    const float EdgeSampleInterval = 0.5f;

    static readonly string[] LandMeshNames =
    {
        "Planet_Base",
        "MainPath",
        "CentralHub",
        "GatePlaza",
        "EyeTower_Base",
        "CardDeck_Floor",
        "RouletteRing_Floor",
        "ChinchiroCorner_Floor",
        "Portal_Base",
        "Stairs",
        "PlantingBeds",
        "EdgeCurb",
        "Emissive_Trims"
    };

    [MenuItem("Tools/SpaceCasino/Casino Planet/Bake Player Surface Bounds")]
    static void BakePlayerSurfaceBounds()
    {
        GameObject planetRootObject = HomeSceneHierarchy.FindActive(PlanetRootPath);
        if (planetRootObject == null)
        {
            Debug.LogError($"カジノ惑星ルートが見つかりません: {PlanetRootPath}");
            return;
        }

        GameObject terrainRootObject = HomeSceneHierarchy.FindActive(TerrainRootPath);
        if (terrainRootObject == null)
        {
            Debug.LogError($"カジノ惑星の地形メッシュ親が見つかりません: {TerrainRootPath}");
            return;
        }

        float[] table = new float[CasinoPlanetSurfaceBoundsSO.BinCount];
        for (int i = 0; i < table.Length; i++)
            table[i] = -1f;

        int adoptedMeshCount = 0;
        long samplePointCount = 0;
        Transform planetTransform = planetRootObject.transform;
        Vector3 planetCenter = planetTransform.position;

        foreach (string meshName in LandMeshNames)
        {
            Transform meshTransform = terrainRootObject.transform.Find(meshName);
            if (meshTransform == null)
            {
                Debug.LogWarning($"境界焼き込み対象のメッシュが見つかりません: {meshName}");
                continue;
            }

            if (!meshTransform.TryGetComponent<MeshFilter>(out MeshFilter meshFilter)
                || meshFilter.sharedMesh == null)
            {
                Debug.LogWarning($"境界焼き込み対象の MeshFilter またはメッシュが見つかりません: {meshName}");
                continue;
            }

            Mesh mesh = meshFilter.sharedMesh;
            Vector3[] vertices = mesh.vertices;
            int[] triangles = mesh.triangles;
            adoptedMeshCount++;

            for (int triangleIndex = 0; triangleIndex < triangles.Length; triangleIndex += 3)
            {
                Vector3 a = vertices[triangles[triangleIndex]];
                Vector3 b = vertices[triangles[triangleIndex + 1]];
                Vector3 c = vertices[triangles[triangleIndex + 2]];

                samplePointCount += SampleEdge(
                    a, b, meshTransform, planetTransform, planetCenter, table);
                samplePointCount += SampleEdge(
                    b, c, meshTransform, planetTransform, planetCenter, table);
                samplePointCount += SampleEdge(
                    c, a, meshTransform, planetTransform, planetCenter, table);
            }
        }

        int validBinCount = 0;
        for (int i = 0; i < table.Length; i++)
        {
            if (table[i] >= 0f)
                validBinCount++;
        }

        if (validBinCount == 0)
        {
            Debug.LogError("境界を焼き込めるサンプル点がなく、全ビンが未サンプルのため中断しました。");
            return;
        }

        int interpolatedBinCount = FillMissingBins(table);
        if (interpolatedBinCount > 0)
            Debug.LogWarning($"未サンプルだった {interpolatedBinCount} ビンを円環補間で埋めました。");

        CasinoPlanetSurfaceBoundsSO bounds =
            AssetDatabase.LoadAssetAtPath<CasinoPlanetSurfaceBoundsSO>(BoundsAssetPath);
        if (bounds == null)
        {
            bounds = ScriptableObject.CreateInstance<CasinoPlanetSurfaceBoundsSO>();
            AssetDatabase.CreateAsset(bounds, BoundsAssetPath);
        }

        string bakeInfo =
            $"焼き込み日時: {DateTime.Now:yyyy-MM-dd HH:mm:ss}\n"
            + $"採用メッシュ数: {adoptedMeshCount}\n"
            + $"サンプル点数: {samplePointCount}";
        bounds.SetBakedData(PlanetRadius, table, bakeInfo);
        EditorUtility.SetDirty(bounds);
        AssetDatabase.SaveAssets();

        float minPolarDeg = Mathf.Min(table);
        float maxPolarDeg = Mathf.Max(table);
        float portalArcLength = PolarAngleToArcLength(bounds.GetBoundaryPolarAngleDeg(-90f));
        float rouletteArcLength = PolarAngleToArcLength(bounds.GetBoundaryPolarAngleDeg(0f));
        float cardDeckArcLength = PolarAngleToArcLength(bounds.GetBoundaryPolarAngleDeg(180f));

        Debug.Log(
            $"境界焼き込み完了: 採用メッシュ数 {adoptedMeshCount} / "
            + $"サンプル点数 {samplePointCount} / 補間ビン数 {interpolatedBinCount}");
        Debug.Log(
            $"境界極角の最小値: {minPolarDeg:F3}° / "
            + $"弧長 {PolarAngleToArcLength(minPolarDeg):F3}m");
        Debug.Log(
            $"境界極角の最大値: {maxPolarDeg:F3}° / "
            + $"弧長 {PolarAngleToArcLength(maxPolarDeg):F3}m");
        Debug.Log($"経度 -90°（Portal 方向）の境界弧長: {portalArcLength:F3}m");
        Debug.Log(
            $"経度 0°（Roulette 方向）の境界弧長: {rouletteArcLength:F3}m / "
            + $"経度 180°（CardDeck 方向）の境界弧長: {cardDeckArcLength:F3}m");
    }

    [MenuItem("Tools/SpaceCasino/Casino Planet/Create Player Spawn Point")]
    static void CreatePlayerSpawnPoint()
    {
        GameObject planetRootObject = HomeSceneHierarchy.FindActive(PlanetRootPath);
        if (planetRootObject == null)
        {
            Debug.LogError($"カジノ惑星ルートが見つかりません: {PlanetRootPath}");
            return;
        }

        GameObject portalBaseObject = HomeSceneHierarchy.FindActive($"{TerrainRootPath}/Portal_Base");
        if (portalBaseObject == null
            || !portalBaseObject.TryGetComponent<MeshFilter>(out MeshFilter meshFilter)
            || meshFilter.sharedMesh == null)
        {
            Debug.LogError($"Portal_Base の MeshFilter またはメッシュが見つかりません: {TerrainRootPath}/Portal_Base");
            return;
        }

        Transform planetTransform = planetRootObject.transform;
        Vector3 planetCenter = planetTransform.position;
        Vector3[] vertices = meshFilter.sharedMesh.vertices;
        if (vertices.Length == 0)
        {
            Debug.LogError("Portal_Base のメッシュに頂点がないため、スポーン地点を作成できません。");
            return;
        }

        Vector3 averageDirection = Vector3.zero;
        for (int i = 0; i < vertices.Length; i++)
        {
            Vector3 worldPoint = portalBaseObject.transform.TransformPoint(vertices[i]);
            Vector3 direction = worldPoint - planetCenter;
            if (direction != Vector3.zero)
                averageDirection += direction.normalized;
        }

        if (averageDirection == Vector3.zero)
        {
            Debug.LogError("Portal_Base の重心方向を算出できないため、スポーン地点を作成できません。");
            return;
        }

        averageDirection.Normalize();
        Transform spawnPoint = planetTransform.Find("PlayerSpawnPoint");
        if (spawnPoint == null)
        {
            GameObject spawnPointObject = new GameObject("PlayerSpawnPoint");
            Undo.RegisterCreatedObjectUndo(spawnPointObject, "PlayerSpawnPoint を作成");
            Undo.SetTransformParent(spawnPointObject.transform, planetTransform, "PlayerSpawnPoint の親を設定");
            spawnPoint = spawnPointObject.transform;
        }

        spawnPoint.position = planetCenter + averageDirection * 99f;
        spawnPoint.rotation = Quaternion.identity;
        spawnPoint.localScale = Vector3.one;

        EditorUtility.SetDirty(spawnPoint);
        EditorSceneManager.MarkSceneDirty(planetRootObject.scene);

        Vector3 localDirection = planetTransform.InverseTransformDirection(averageDirection).normalized;
        CasinoPlanetSurfaceBoundsSO.DirectionToLatLon(
            localDirection, out float latitudeDeg, out float longitudeDeg);
        float polarAngleDeg = 90f - latitudeDeg;
        float arcLength = PolarAngleToArcLength(polarAngleDeg);
        Debug.Log(
            $"PlayerSpawnPoint を確定しました: 緯度 {latitudeDeg:F3}° / "
            + $"経度 {longitudeDeg:F3}° / 弧距離 {arcLength:F3}m");
    }

    static int SampleEdge(
        Vector3 a,
        Vector3 b,
        Transform meshTransform,
        Transform planetTransform,
        Vector3 planetCenter,
        float[] table)
    {
        int steps = Mathf.Max(1, Mathf.CeilToInt(Vector3.Distance(a, b) / EdgeSampleInterval));
        int sampleCount = 0;

        for (int i = 0; i <= steps; i++)
        {
            float t = (float)i / steps;
            Vector3 sample = Vector3.Lerp(a, b, t);
            Vector3 worldPoint = meshTransform.TransformPoint(sample);
            Vector3 worldDirection = worldPoint - planetCenter;
            if (worldDirection == Vector3.zero)
                continue;

            Vector3 localDirection =
                planetTransform.InverseTransformDirection(worldDirection.normalized).normalized;
            CasinoPlanetSurfaceBoundsSO.DirectionToLatLon(
                localDirection, out float latitudeDeg, out float longitudeDeg);

            int binIndex = Mathf.Clamp(
                Mathf.FloorToInt(Mathf.Repeat(longitudeDeg + 180f, 360f)),
                0,
                CasinoPlanetSurfaceBoundsSO.BinCount - 1);
            table[binIndex] = Mathf.Max(table[binIndex], 90f - latitudeDeg);
            sampleCount++;
        }

        return sampleCount;
    }

    static int FillMissingBins(float[] table)
    {
        float[] sampledTable = (float[])table.Clone();
        int filledCount = 0;

        for (int index = 0; index < table.Length; index++)
        {
            if (sampledTable[index] >= 0f)
                continue;

            int previousDistance = 1;
            while (sampledTable[RepeatIndex(index - previousDistance, table.Length)] < 0f)
                previousDistance++;

            int nextDistance = 1;
            while (sampledTable[RepeatIndex(index + nextDistance, table.Length)] < 0f)
                nextDistance++;

            int previousIndex = RepeatIndex(index - previousDistance, table.Length);
            int nextIndex = RepeatIndex(index + nextDistance, table.Length);
            float t = (float)previousDistance / (previousDistance + nextDistance);
            table[index] = Mathf.Lerp(sampledTable[previousIndex], sampledTable[nextIndex], t);
            filledCount++;
        }

        return filledCount;
    }

    static int RepeatIndex(int index, int length)
    {
        return ((index % length) + length) % length;
    }

    static float PolarAngleToArcLength(float polarAngleDeg)
    {
        return PlanetRadius * polarAngleDeg * Mathf.Deg2Rad;
    }
}

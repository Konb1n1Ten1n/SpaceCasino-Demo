#if UNITY_EDITOR

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using TextImport;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Vegetation.fbx の植生メッシュから、建築オブジェクト一式を生成して登録する開発者用ツール。
/// 既存アセットは削除せず更新し、何度実行しても同じ結果になるようにする。
/// </summary>
public sealed class VegetationBuildObjectSetup : EditorWindow
{
    private const string VegetationFbxPath = "Assets/Models/PlanetCasino/Environment/Vegetation.fbx";
    private const string PrefabFolder = "Assets/Prefabs/BuildObject/Vegetation";
    private const string DataFolder = "Assets/SOdata/BuildObjectDatas/Vegetation";
    private const string IconFolder = "Assets/Prefabs/HomeUI/BuildObject";
    private const string TextFolder = "Assets/Scripts/TextImport/OutputData/BuildObject";
    private const string DataBasePath = "Assets/SOdata/BuildObjectDataBase.asset";
    private const string ReferencePrefab = "Assets/Prefabs/BuildObject/fbx_mdl_CosmicTree.prefab";
    private const string ScatterStonePath = "Assets/Models/PlanetCasino/Materials/Scatter/mat_Scatter_Stone.mat";
    private const string GrassPatchSoilPath = "Assets/Models/Planet/Materials/mat_HomeScatter_GrassPatchSoil.mat";
    private const string ScatterWoodPath = "Assets/Models/PlanetCasino/Materials/Scatter/mat_Scatter_Wood.mat";
    private const string ScatterFoliagePath = "Assets/Models/PlanetCasino/Materials/Scatter/mat_Scatter_Foliage.mat";
    private const int BuildObjectLayer = 16;
    private const int PreviewRetryLimit = 200;

    /// <summary>
    /// 丸影の子オブジェクト名。このツールが作るものではなく手で足すものなので、作り直しのときに残す。
    /// BuildObjectShadowDecalResizer が丸影を探すときの名前と一致させること。
    /// </summary>
    private const string ShadowNodeName = "DecalShadow";

    private struct Entry
    {
        public int DataIndex;
        public string MeshName;
        public string AssetName;
        public string EnglishName;
        public int Price;
        public int Rarity;
        public int ClusterCount;
        public bool PassThrough;
    }

    private sealed class TranslationSet
    {
        public readonly string[] Name;
        public readonly string[] Description;

        public TranslationSet(string[] name, string[] description)
        {
            Name = name;
            Description = description;
        }
    }

    /// <summary>
    /// Editor アセンブリの参照を増やさず、固定シードの Unity.Mathematics.Random を使用する。
    /// </summary>
    private sealed class MathematicsRandom
    {
        private readonly object _random;
        private readonly MethodInfo _nextFloat;

        public MathematicsRandom(uint seed)
        {
            Type randomType = Type.GetType("Unity.Mathematics.Random, Unity.Mathematics");
            if (randomType == null)
                throw new InvalidOperationException("Unity.Mathematics.Random を読み込めませんでした。");

            _random = Activator.CreateInstance(randomType, seed);
            _nextFloat = randomType.GetMethod("NextFloat", new[] { typeof(float), typeof(float) });
            if (_nextFloat == null)
                throw new MissingMethodException("Unity.Mathematics.Random.NextFloat(float, float) が見つかりません。");
        }

        public float NextFloat(float min, float max)
        {
            return (float)_nextFloat.Invoke(_random, new object[] { min, max });
        }
    }

    private static readonly Dictionary<string, TranslationSet> Translations =
        new Dictionary<string, TranslationSet>
        {
            ["TreeCone"] = new TranslationSet(
                new[] { "円錐樹", "Conifer", "锥形树", "Хвойное дерево", "원뿔나무" },
                new[] { "乾いた土でも育つ、背の高い円錐形の木。", "A tall conifer that thrives even in dry soil.", "即使在干燥土壤中也能生长的锥形高树。", "Высокое хвойное дерево, растущее даже на сухой почве.", "마른 흙에서도 자라는 키 큰 원뿔나무." }),
            ["TreeSphere"] = new TranslationSet(
                new[] { "球樹", "Round Tree", "球形树", "Круглое дерево", "둥근나무" },
                new[] { "まるい樹冠が目を引く、丈夫な木。", "A hardy tree with an eye-catching round crown.", "圆形树冠引人注目的坚韧树木。", "Выносливое дерево с приметной круглой кроной.", "둥근 수관이 눈길을 끄는 튼튼한 나무." }),
            ["TreePalm"] = new TranslationSet(
                new[] { "ヤシの木", "Palm Tree", "棕榈树", "Пальма", "야자나무" },
                new[] { "荒野に涼しげな陰をつくるヤシ。", "A palm that casts cool shade over the badlands.", "为荒野带来清凉树荫的棕榈。", "Пальма, дающая прохладную тень в пустоши.", "황야에 시원한 그늘을 만드는 야자나무." }),
            ["PottedPlantA"] = new TranslationSet(
                new[] { "鉢植え・小", "Potted Plant S", "小盆栽", "Горшечное растение S", "화분 소" },
                new[] { "玄関先に置きたい小さな鉢植え。", "A small potted plant for an entrance.", "适合放在门口的小盆栽。", "Небольшое растение в горшке для входа.", "현관에 두고 싶은 작은 화분." }),
            ["PottedPlantB"] = new TranslationSet(
                new[] { "鉢植え・大", "Potted Plant L", "大盆栽", "Горшечное растение L", "화분 대" },
                new[] { "存在感のある大きめの鉢植え。", "A larger potted plant with real presence.", "存在感十足的大盆栽。", "Крупное горшечное растение с характером.", "존재감 있는 큰 화분." }),
            ["HedgeStraight2m"] = new TranslationSet(
                new[] { "生垣・直線2m", "Hedge 2m", "直线绿篱2m", "Живая изгородь 2м", "생울타리 2m" },
                new[] { "敷地を区切る短い生垣。", "A short hedge for dividing a plot.", "用于分隔场地的短绿篱。", "Короткая изгородь для разделения участка.", "부지를 나누는 짧은 생울타리." }),
            ["HedgeStraight4m"] = new TranslationSet(
                new[] { "生垣・直線4m", "Hedge 4m", "直线绿篱4m", "Живая изгородь 4м", "생울타리 4m" },
                new[] { "長い区画を囲うのに向いた生垣。", "A long hedge suited to enclosing an area.", "适合围起大片区域的绿篱。", "Длинная изгородь для ограждения участка.", "넓은 구획을 두르기 좋은 생울타리." }),
            ["HedgeCorner"] = new TranslationSet(
                new[] { "生垣・コーナー", "Hedge Corner", "转角绿篱", "Угловая изгородь", "생울타리 코너" },
                new[] { "生垣を直角につなぐコーナー部材。", "A corner piece that joins hedges at a right angle.", "将绿篱直角连接的转角部件。", "Угловой элемент для стыковки изгородей.", "생울타리를 직각으로 잇는 코너 부재." }),
            ["HedgeArc"] = new TranslationSet(
                new[] { "生垣・アーチ", "Hedge Arch", "拱形绿篱", "Арочная изгородь", "생울타리 아치" },
                new[] { "くぐり抜けられる生垣のアーチ。", "A hedge arch you can walk through.", "可以穿过的绿篱拱门。", "Арка из живой изгороди, под которой можно пройти.", "지나갈 수 있는 생울타리 아치." }),
            ["GrassPatchS"] = new TranslationSet(
                new[] { "草むら・小", "Grass Patch S", "小草丛", "Малый пучок травы", "풀숲 소" },
                new[] { "足元をやわらげる小さな草むら。", "A small patch of grass to soften the ground.", "让地面变得柔和的小草丛。", "Небольшой пучок травы, смягчающий землю.", "발밑을 부드럽게 하는 작은 풀숲." }),
            ["GrassPatchL"] = new TranslationSet(
                new[] { "草むら・大", "Grass Patch L", "大草丛", "Большой пучок травы", "풀숲 대" },
                new[] { "まとまって生える大きな草むら。", "A large clump of grass growing together.", "成片生长的大草丛。", "Большая куртина травы.", "뭉쳐서 자라는 큰 풀숲." })
        };

    private static List<Entry> _generationEntries;
    private static int _generationIndex;
    private static int _previewRetryCount;
    private static bool _registerAfterGeneration;
    private static bool _isGenerating;
    private static string _log = "待機中";
    private Vector2 _scrollPosition;

    public static bool IsGenerating => _isGenerating;
    public static string CurrentLog => _log;

    [MenuItem("Window/SpaceCasino/植生の建築オブジェクト生成")]
    private static void Open()
    {
        GetWindow<VegetationBuildObjectSetup>("植生の建築オブジェクト生成");
    }

    private void OnGUI()
    {
        EditorGUILayout.LabelField("植生の建築オブジェクト", EditorStyles.boldLabel);
        EditorGUILayout.Space();

        _scrollPosition = EditorGUILayout.BeginScrollView(_scrollPosition, GUILayout.Height(280f));
        EditorGUILayout.BeginHorizontal();
        EditorGUILayout.LabelField("Index", GUILayout.Width(42f));
        EditorGUILayout.LabelField("AssetName", GUILayout.Width(190f));
        EditorGUILayout.LabelField("Mesh", GUILayout.Width(180f));
        EditorGUILayout.LabelField("価格", GUILayout.Width(40f));
        EditorGUILayout.LabelField("株数", GUILayout.Width(40f));
        EditorGUILayout.EndHorizontal();

        foreach (Entry entry in BuildEntries())
        {
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField(entry.DataIndex.ToString(), GUILayout.Width(42f));
            EditorGUILayout.LabelField(entry.AssetName, GUILayout.Width(190f));
            EditorGUILayout.LabelField(entry.MeshName, GUILayout.Width(180f));
            EditorGUILayout.LabelField(entry.Price.ToString(), GUILayout.Width(40f));
            EditorGUILayout.LabelField(entry.ClusterCount.ToString(), GUILayout.Width(40f));
            EditorGUILayout.EndHorizontal();
        }

        EditorGUILayout.EndScrollView();
        EditorGUILayout.Space();

        using (new EditorGUI.DisabledScope(_isGenerating))
        {
            if (GUILayout.Button("生成・更新"))
                StartGeneration(false);
            if (GUILayout.Button("BuildObjectDataBase へ登録"))
                RegisterDatabase();
            if (GUILayout.Button("初期所持品へ追加"))
                RegisterInitial();
        }

        EditorGUILayout.Space();
        EditorGUILayout.HelpBox(_log, _isGenerating ? MessageType.Info : MessageType.None);
    }

    /// <summary>
    /// 自動検証から生成と登録を一括実行するための入口。
    /// アイコンのプレビュー生成は Editor の更新イベント上で待機する。
    /// </summary>
    public static void GenerateAndRegisterAll()
    {
        StartGeneration(true);
    }

    private static List<Entry> BuildEntries()
    {
        return new List<Entry>
        {
            new Entry { DataIndex = 28, MeshName = "SM_Tree_Cone_A", AssetName = "BOD_Tree_Cone", EnglishName = "TreeCone", Price = 80, Rarity = 2, ClusterCount = 1, PassThrough = false },
            new Entry { DataIndex = 29, MeshName = "SM_Tree_Sphere_A", AssetName = "BOD_Tree_Sphere", EnglishName = "TreeSphere", Price = 85, Rarity = 2, ClusterCount = 1, PassThrough = false },
            new Entry { DataIndex = 30, MeshName = "SM_Tree_Palm_A", AssetName = "BOD_Tree_Palm", EnglishName = "TreePalm", Price = 90, Rarity = 2, ClusterCount = 1, PassThrough = false },
            new Entry { DataIndex = 31, MeshName = "SM_Plant_Potted_A", AssetName = "BOD_Plant_Potted_A", EnglishName = "PottedPlantA", Price = 45, Rarity = 1, ClusterCount = 1, PassThrough = false },
            new Entry { DataIndex = 32, MeshName = "SM_Plant_Potted_B", AssetName = "BOD_Plant_Potted_B", EnglishName = "PottedPlantB", Price = 50, Rarity = 1, ClusterCount = 1, PassThrough = false },
            new Entry { DataIndex = 33, MeshName = "SM_Hedge_Straight_2m", AssetName = "BOD_Hedge_Straight_2m", EnglishName = "HedgeStraight2m", Price = 30, Rarity = 1, ClusterCount = 1, PassThrough = false },
            new Entry { DataIndex = 34, MeshName = "SM_Hedge_Straight_4m", AssetName = "BOD_Hedge_Straight_4m", EnglishName = "HedgeStraight4m", Price = 45, Rarity = 1, ClusterCount = 1, PassThrough = false },
            new Entry { DataIndex = 35, MeshName = "SM_Hedge_Corner", AssetName = "BOD_Hedge_Corner", EnglishName = "HedgeCorner", Price = 35, Rarity = 1, ClusterCount = 1, PassThrough = false },
            new Entry { DataIndex = 36, MeshName = "SM_Hedge_Arc_4m", AssetName = "BOD_Hedge_Arc", EnglishName = "HedgeArc", Price = 55, Rarity = 2, ClusterCount = 1, PassThrough = false },
            new Entry { DataIndex = 37, MeshName = "SM_Plant_Ground_A", AssetName = "BOD_GrassPatch_S", EnglishName = "GrassPatchS", Price = 15, Rarity = 1, ClusterCount = 5, PassThrough = true },
            new Entry { DataIndex = 38, MeshName = "SM_Plant_Ground_A", AssetName = "BOD_GrassPatch_L", EnglishName = "GrassPatchL", Price = 25, Rarity = 1, ClusterCount = 9, PassThrough = true }
        };
    }

    private static void StartGeneration(bool registerAfterGeneration)
    {
        if (_isGenerating)
        {
            Debug.LogWarning("植生建築オブジェクトの生成はすでに実行中です。");
            return;
        }

        try
        {
            ValidateInputs();
            EnsureFolder(PrefabFolder);
            EnsureFolder(DataFolder);
            EnsureFolder(IconFolder);
            EnsureFolder(TextFolder);

            _generationEntries = BuildEntries();
            foreach (Entry entry in _generationEntries)
            {
                CreatePrefab(entry);
                CreateTexts(entry);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            _generationIndex = 0;
            _previewRetryCount = 0;
            _registerAfterGeneration = registerAfterGeneration;
            _isGenerating = true;
            _log = "プレハブとテキストを生成しました。アイコンのプレビューを取得中です。";
            EditorApplication.update += ContinueIconGeneration;
            RepaintWindow();
        }
        catch (Exception exception)
        {
            FailGeneration("生成の開始に失敗しました。", exception);
        }
    }

    private static void ContinueIconGeneration()
    {
        try
        {
            if (_generationEntries == null || _generationIndex >= _generationEntries.Count)
            {
                FinishGeneration();
                return;
            }

            Entry entry = _generationEntries[_generationIndex];
            string prefabPath = GetPrefabPath(entry);
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab == null)
                throw new InvalidOperationException($"プレハブを読み込めません: {prefabPath}");

            Texture2D preview = AssetPreview.GetAssetPreview(prefab);
            if (preview == null)
            {
                if (AssetPreview.IsLoadingAssetPreview(prefab.GetInstanceID()))
                {
                    _log = $"アイコン用プレビューを待機中: {entry.EnglishName}";
                    RepaintWindow();
                    return;
                }

                _previewRetryCount++;
                if (_previewRetryCount >= PreviewRetryLimit)
                    throw new TimeoutException($"AssetPreview の取得がタイムアウトしました: {prefabPath}");

                AssetPreview.GetAssetPreview(prefab);
                _log = $"アイコン用プレビューを再試行中: {entry.EnglishName} ({_previewRetryCount}/{PreviewRetryLimit})";
                RepaintWindow();
                return;
            }

            CreateIcon(entry, preview);
            CreateData(entry);
            _generationIndex++;
            _previewRetryCount = 0;
            _log = $"アイコンとデータを生成中: {_generationIndex}/{_generationEntries.Count}";
            RepaintWindow();
        }
        catch (Exception exception)
        {
            FailGeneration("アイコンまたはデータの生成に失敗しました。", exception);
        }
    }

    private static void FinishGeneration()
    {
        EditorApplication.update -= ContinueIconGeneration;

        if (_registerAfterGeneration)
        {
            RegisterDatabase();
            RegisterInitial();
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        _isGenerating = false;
        _log = _registerAfterGeneration
            ? "植生建築オブジェクト11件の生成と登録が完了しました。"
            : "植生建築オブジェクト11件の生成が完了しました。";
        Debug.Log(_log);
        RepaintWindow();
    }

    private static void FailGeneration(string message, Exception exception)
    {
        EditorApplication.update -= ContinueIconGeneration;
        _isGenerating = false;
        _log = $"{message} {exception.Message}";
        Debug.LogError($"{_log}\n{exception}");
        RepaintWindow();
    }

    private static void ValidateInputs()
    {
        if (AssetDatabase.LoadAssetAtPath<GameObject>(VegetationFbxPath) == null)
            throw new InvalidOperationException($"Vegetation.fbx が見つかりません: {VegetationFbxPath}");
        if (AssetDatabase.LoadAssetAtPath<GameObject>(ReferencePrefab) == null)
            throw new InvalidOperationException($"参照プレハブが見つかりません: {ReferencePrefab}");
        if (LayerMask.NameToLayer("BuildObject") != BuildObjectLayer)
            throw new InvalidOperationException("BuildObject レイヤーが16番に設定されていません。");
    }

    private static void CreatePrefab(Entry entry)
    {
        string prefabPath = GetPrefabPath(entry);
        bool prefabExists = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath) != null;
        GameObject root = prefabExists
            ? PrefabUtility.LoadPrefabContents(prefabPath)
            : new GameObject($"pfb_{entry.AssetName}");

        try
        {
            root.name = $"pfb_{entry.AssetName}";
            root.layer = BuildObjectLayer;
            root.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            root.transform.localScale = Vector3.one;

            for (int childIndex = root.transform.childCount - 1; childIndex >= 0; childIndex--)
            {
                Transform child = root.transform.GetChild(childIndex);

                // 丸影だけは残す。ここで消すと、このツールを実行するたびに手で足した丸影が黙って失われる。
                // メッシュの子は作り直されるので、丸影の大きさは「丸影サイズ再算出」で取り直すこと。
                if (child.name == ShadowNodeName)
                    continue;

                DestroyImmediate(child.gameObject);
            }

            List<MeshFilter> meshFilters = CreateMeshChildren(root.transform, entry);

            if (!root.TryGetComponent<RendererGroupAlpha>(out _))
                root.AddComponent<RendererGroupAlpha>();

            if (!root.TryGetComponent<BoxCollider>(out BoxCollider boxCollider))
                boxCollider = root.AddComponent<BoxCollider>();

            Bounds localBounds = CalculateLocalMeshBounds(root.transform, meshFilters);
            boxCollider.center = localBounds.center;
            boxCollider.size = localBounds.size;
            boxCollider.isTrigger = false;

            if (!root.TryGetComponent<BuildObjectCtrl>(out BuildObjectCtrl targetCtrl))
                targetCtrl = root.AddComponent<BuildObjectCtrl>();

            CopyBuildObjectSettings(root.transform, targetCtrl, entry.PassThrough);
            SetLayerRecursively(root.transform, BuildObjectLayer);
            PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
        }
        finally
        {
            if (prefabExists)
                PrefabUtility.UnloadPrefabContents(root);
            else
                DestroyImmediate(root);
        }
    }

    private static List<MeshFilter> CreateMeshChildren(Transform root, Entry entry)
    {
        List<MeshFilter> filters = new List<MeshFilter>();
        float radius = entry.ClusterCount == 5 ? 0.6f : 1.1f;
        MathematicsRandom random = entry.ClusterCount > 1
            ? new MathematicsRandom((uint)(0x6E624EB7 + entry.DataIndex * 997))
            : null;
        List<Vector2> positions = new List<Vector2>();

        for (int index = 0; index < entry.ClusterCount; index++)
        {
            string meshName = entry.AssetName == "BOD_GrassPatch_L" && index % 2 == 1
                ? "SM_Plant_Ground_B"
                : entry.MeshName;
            Mesh mesh = LoadMesh(meshName);
            GameObject child = new GameObject(entry.ClusterCount == 1 ? meshName : $"{meshName}_{index + 1:00}");
            child.layer = BuildObjectLayer;
            child.transform.SetParent(root, false);

            if (entry.ClusterCount > 1)
            {
                Vector2 position = FindClusterPosition(random, positions, radius, entry.ClusterCount);
                positions.Add(position);
                child.transform.localPosition = new Vector3(position.x, 0f, position.y);
                child.transform.localRotation = Quaternion.Euler(0f, random.NextFloat(0f, 360f), 0f);
                float scale = random.NextFloat(0.8f, 1.2f);
                child.transform.localScale = Vector3.one * scale;
            }

            MeshFilter filter = child.AddComponent<MeshFilter>();
            filter.sharedMesh = mesh;
            MeshRenderer renderer = child.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = GetMaterials(entry, meshName, mesh.subMeshCount);
            filters.Add(filter);
        }

        return filters;
    }

    private static Vector2 FindClusterPosition(MathematicsRandom random, List<Vector2> existing, float radius, int clusterCount)
    {
        float minimumDistance = clusterCount == 5 ? 0.28f : 0.32f;
        for (int attempt = 0; attempt < 100; attempt++)
        {
            float angle = random.NextFloat(0f, Mathf.PI * 2f);
            float distance = Mathf.Sqrt(random.NextFloat(0f, 1f)) * radius;
            Vector2 candidate = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * distance;
            if (existing.All(position => Vector2.Distance(position, candidate) >= minimumDistance))
                return candidate;
        }

        throw new InvalidOperationException("草むらの株を重ならずに配置できませんでした。");
    }

    private static Mesh LoadMesh(string meshName)
    {
        Mesh mesh = AssetDatabase.LoadAllAssetsAtPath(VegetationFbxPath)
            .OfType<Mesh>()
            .FirstOrDefault(candidate => candidate.name == meshName);
        if (mesh == null)
            throw new InvalidOperationException($"Vegetation.fbx 内にメッシュが見つかりません: {meshName}");
        return mesh;
    }

    private static Material[] GetMaterials(Entry entry, string meshName, int subMeshCount)
    {
        if (subMeshCount == 3)
        {
            GameObject source = AssetDatabase.LoadAssetAtPath<GameObject>(VegetationFbxPath);
            foreach (MeshFilter filter in source.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter.sharedMesh == null || filter.sharedMesh.name != meshName)
                    continue;
                if (filter.gameObject.TryGetComponent<MeshRenderer>(out MeshRenderer sourceRenderer))
                    return sourceRenderer.sharedMaterials;
            }
        }

        // 草むら・小の土だけ専用材を維持し、他の植生は従来の材を使う。
        string firstMaterialPath = entry.AssetName == "BOD_GrassPatch_S"
            ? GrassPatchSoilPath
            : meshName.StartsWith("SM_Tree_", StringComparison.Ordinal)
                ? ScatterWoodPath
                : ScatterStonePath;
        Material first = AssetDatabase.LoadAssetAtPath<Material>(firstMaterialPath);
        Material foliage = AssetDatabase.LoadAssetAtPath<Material>(ScatterFoliagePath);
        if (first == null || foliage == null)
            throw new InvalidOperationException($"散布用マテリアルを読み込めません: {meshName}");
        return new[] { first, foliage };
    }

    private static Bounds CalculateLocalMeshBounds(Transform root, List<MeshFilter> filters)
    {
        bool hasBounds = false;
        Bounds combined = default;
        foreach (MeshFilter filter in filters)
        {
            Bounds meshBounds = filter.sharedMesh.bounds;
            Matrix4x4 toRoot = root.worldToLocalMatrix * filter.transform.localToWorldMatrix;
            Vector3 center = meshBounds.center;
            Vector3 extents = meshBounds.extents;

            for (int x = -1; x <= 1; x += 2)
            for (int y = -1; y <= 1; y += 2)
            for (int z = -1; z <= 1; z += 2)
            {
                Vector3 corner = center + Vector3.Scale(extents, new Vector3(x, y, z));
                Vector3 localPoint = toRoot.MultiplyPoint3x4(corner);
                if (!hasBounds)
                {
                    combined = new Bounds(localPoint, Vector3.zero);
                    hasBounds = true;
                }
                else
                {
                    combined.Encapsulate(localPoint);
                }
            }
        }

        if (!hasBounds)
            throw new InvalidOperationException("BoxCollider の算出対象メッシュがありません。");
        return combined;
    }

    private static void CopyBuildObjectSettings(Transform root, BuildObjectCtrl targetCtrl, bool passThrough)
    {
        GameObject referenceRoot = AssetDatabase.LoadAssetAtPath<GameObject>(ReferencePrefab);
        if (!referenceRoot.TryGetComponent<BuildObjectCtrl>(out BuildObjectCtrl referenceCtrl))
            throw new InvalidOperationException("参照プレハブに BuildObjectCtrl がありません。");

        SerializedObject referenceSerialized = new SerializedObject(referenceCtrl);
        Component referenceEffect = referenceSerialized.FindProperty("m_BuildEffectCtrl").objectReferenceValue as Component;

        EditorUtility.CopySerialized(referenceCtrl, targetCtrl);
        SerializedObject targetSerialized = new SerializedObject(targetCtrl);
        targetSerialized.FindProperty("m_AllowsNpcPassThrough").boolValue = passThrough;
        targetSerialized.FindProperty("m_BlocksNpcNavigation").boolValue = !passThrough;

        if (referenceEffect != null)
        {
            GameObject effectObject = Instantiate(referenceEffect.gameObject, root);
            effectObject.name = "BuildInstVFX";
            effectObject.SetActive(false);
            Component clonedEffect = effectObject.GetComponents<Component>()
                .FirstOrDefault(component => component != null && component.GetType() == referenceEffect.GetType());
            targetSerialized.FindProperty("m_BuildEffectCtrl").objectReferenceValue = clonedEffect;
        }
        else
        {
            targetSerialized.FindProperty("m_BuildEffectCtrl").objectReferenceValue = null;
        }

        targetSerialized.ApplyModifiedPropertiesWithoutUndo();
    }

    private static void SetLayerRecursively(Transform target, int layer)
    {
        target.gameObject.layer = layer;
        for (int index = 0; index < target.childCount; index++)
            SetLayerRecursively(target.GetChild(index), layer);
    }

    private static void CreateIcon(Entry entry, Texture2D preview)
    {
        string iconPath = GetIconPath(entry);
        string absolutePath = Path.GetFullPath(iconPath);
        byte[] png = preview.EncodeToPNG();
        if (png == null || png.Length == 0)
            throw new InvalidOperationException($"アイコンPNGをエンコードできません: {entry.EnglishName}");

        File.WriteAllBytes(absolutePath, png);
        AssetDatabase.ImportAsset(iconPath, ImportAssetOptions.ForceUpdate);
        TextureImporter importer = AssetImporter.GetAtPath(iconPath) as TextureImporter;
        if (importer == null)
            throw new InvalidOperationException($"TextureImporter を取得できません: {iconPath}");
        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Single;
        importer.SaveAndReimport();
    }

    private static void CreateTexts(Entry entry)
    {
        TranslationSet translation = Translations[entry.EnglishName];
        CreateTextAsset($"BuildObj_{entry.EnglishName}_Name", translation.Name);
        CreateTextAsset($"BuildObj_{entry.EnglishName}_Description", translation.Description);
    }

    private static TextDataSO CreateTextAsset(string assetName, string[] values)
    {
        string path = $"{TextFolder}/{assetName}.asset";
        TextDataSO textData = AssetDatabase.LoadAssetAtPath<TextDataSO>(path);
        if (textData == null)
        {
            textData = CreateInstance<TextDataSO>();
            AssetDatabase.CreateAsset(textData, path);
        }

        textData.name = assetName;
        textData.key = assetName;
        textData.translations = new List<TranslationData>(5);
        for (int languageIndex = 0; languageIndex < 5; languageIndex++)
        {
            textData.translations.Add(new TranslationData
            {
                language = (LocalizationLanguage)languageIndex,
                text = values[languageIndex]
            });
        }

        EditorUtility.SetDirty(textData);
        return textData;
    }

    private static void CreateData(Entry entry)
    {
        string path = GetDataPath(entry);
        BuildObjectData data = AssetDatabase.LoadAssetAtPath<BuildObjectData>(path);
        if (data == null)
        {
            data = CreateInstance<BuildObjectData>();
            AssetDatabase.CreateAsset(data, path);
        }

        data.name = entry.AssetName;
        data.DataIndex = entry.DataIndex;
        data.BuildObjPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(GetPrefabPath(entry));
        data.BuildObjIcon = AssetDatabase.LoadAssetAtPath<Sprite>(GetIconPath(entry));
        data.BuildObjNameText = AssetDatabase.LoadAssetAtPath<TextDataSO>($"{TextFolder}/BuildObj_{entry.EnglishName}_Name.asset");
        data.BuildObjDescriptionText = AssetDatabase.LoadAssetAtPath<TextDataSO>($"{TextFolder}/BuildObj_{entry.EnglishName}_Description.asset");
        data.Rarity = entry.Rarity;
        data.Price = entry.Price;
        data.GreenPointCategory = GreenCategory.Vegetation;
        data.GreenPointOverride = -1;
        data.MinStock = 1;
        data.MaxStock = entry.Rarity == 1 ? 3 : 2;

        if (data.BuildObjPrefab == null || data.BuildObjIcon == null || data.BuildObjNameText == null || data.BuildObjDescriptionText == null)
            throw new InvalidOperationException($"BuildObjectData の参照を割り当てられません: {entry.AssetName}");

        EditorUtility.SetDirty(data);
        AssetDatabase.SaveAssets();
    }

    private static void RegisterDatabase()
    {
        BuildObjectInventory database = AssetDatabase.LoadAssetAtPath<BuildObjectInventory>(DataBasePath);
        if (database == null)
            throw new InvalidOperationException($"BuildObjectDataBase を読み込めません: {DataBasePath}");

        foreach (Entry entry in BuildEntries())
        {
            BuildObjectData data = AssetDatabase.LoadAssetAtPath<BuildObjectData>(GetDataPath(entry));
            if (data == null)
                throw new InvalidOperationException($"登録対象データがありません: {entry.AssetName}");

            List<int> matchingIndices = new List<int>();
            for (int index = 0; index < database.BuildObjList.Count; index++)
            {
                BuildObjectData current = database.BuildObjList[index];
                if (current != null && current.DataIndex == entry.DataIndex)
                    matchingIndices.Add(index);
            }

            if (matchingIndices.Count > 0)
            {
                database.BuildObjList[matchingIndices[0]] = data;
                for (int index = matchingIndices.Count - 1; index >= 1; index--)
                    database.BuildObjList.RemoveAt(matchingIndices[index]);
            }
            else
            {
                database.BuildObjList.Add(data);
            }
        }

        database.InvalidateLookup();
        EditorUtility.SetDirty(database);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        _log = "BuildObjectDataBase に DataIndex 28〜38 を重複なく登録しました。";
        Debug.Log(_log);
        RepaintWindow();
    }

    private static void RegisterInitial()
    {
        string[] configGuids = AssetDatabase.FindAssets("t:ClosedBetaConfigSO", new[] { "Assets/SOdata" });
        if (configGuids.Length != 1)
            throw new InvalidOperationException($"ClosedBetaConfigSO の実アセットを一意に特定できません。件数: {configGuids.Length}");

        string configPath = AssetDatabase.GUIDToAssetPath(configGuids[0]);
        ClosedBetaConfigSO config = AssetDatabase.LoadAssetAtPath<ClosedBetaConfigSO>(configPath);
        if (config == null)
            throw new InvalidOperationException($"ClosedBetaConfigSO を読み込めません: {configPath}");

        int[] initialIndices = { 37, 33 };
        foreach (int dataIndex in initialIndices)
        {
            Entry entry = BuildEntries().First(candidate => candidate.DataIndex == dataIndex);
            BuildObjectData data = AssetDatabase.LoadAssetAtPath<BuildObjectData>(GetDataPath(entry));
            if (data == null)
                throw new InvalidOperationException($"初期所持の対象データがありません: {entry.AssetName}");
            if (config.InitialInventoryItems.All(current => current == null || current.DataIndex != dataIndex))
                config.InitialInventoryItems.Add(data);
        }

        EditorUtility.SetDirty(config);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        _log = "ClosedBetaConfigSO の初期所持へ草むら（小）と生垣（直線2m）を登録しました。";
        Debug.Log(_log);
        RepaintWindow();
    }

    private static void EnsureFolder(string folderPath)
    {
        if (AssetDatabase.IsValidFolder(folderPath))
            return;

        string parent = Path.GetDirectoryName(folderPath)?.Replace('\\', '/');
        string folderName = Path.GetFileName(folderPath);
        if (string.IsNullOrEmpty(parent) || string.IsNullOrEmpty(folderName))
            throw new InvalidOperationException($"フォルダーのパスが不正です: {folderPath}");
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, folderName);
    }

    private static string GetPrefabPath(Entry entry) => $"{PrefabFolder}/pfb_{entry.AssetName}.prefab";
    private static string GetDataPath(Entry entry) => $"{DataFolder}/{entry.AssetName}.asset";
    private static string GetIconPath(Entry entry) => $"{IconFolder}/Icon_{entry.EnglishName}.png";

    private static void RepaintWindow()
    {
        if (HasOpenInstances<VegetationBuildObjectSetup>())
            GetWindow<VegetationBuildObjectSetup>().Repaint();
    }
}

#endif

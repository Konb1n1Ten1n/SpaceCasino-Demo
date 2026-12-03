using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

[ExecuteAlways]
[DisallowMultipleComponent]
[DefaultExecutionOrder(-10000)]
[RequireComponent(typeof(DecalProjector))]
public sealed class ProceduralDirtDecalProjector : MonoBehaviour
{
    internal const string ShaderName = "SpaceCasino/Decal/Procedural Dirt";
    internal const string ShaderNameStraight = "SpaceCasino/Decal/Procedural Ground Straight";
    internal const float MinValue = 0.0001f;

    [SerializeField] DecalProjector decalProjector;
    [SerializeField] float edgeSeed;

    public float EdgeSeed => edgeSeed;

    void Reset()
    {
        decalProjector = GetComponent<DecalProjector>();
        EnsureSeed();
    }

    void OnValidate()
    {
        if (decalProjector == null)
            decalProjector = GetComponent<DecalProjector>();

        EnsureSeed();

        if (isActiveAndEnabled)
            ProceduralDirtDecalRegistry.Register(this);

        ProceduralDirtDecalRegistry.MarkStructureDirty();
    }

    void OnEnable()
    {
        if (decalProjector == null)
            decalProjector = GetComponent<DecalProjector>();

        EnsureSeed();
        ProceduralDirtDecalRegistry.Register(this);
    }

    void OnDisable()
    {
        ProceduralDirtDecalRegistry.Unregister(this);
    }

    [ContextMenu("Regenerate Seed")]
    void RegenerateSeed()
    {
        edgeSeed = CreateSeed();
        ProceduralDirtDecalRegistry.Register(this);
        ProceduralDirtDecalRegistry.MarkStructureDirty();
    }

    void EnsureSeed()
    {
        if (edgeSeed <= 0f)
            edgeSeed = CreateSeed();
    }

    static float CreateSeed()
    {
        return Random.Range(1f, 10000f);
    }

    internal bool TryBuildShaderData(out Vector4 centerRadius, out Vector4 axisX, out Vector4 axisY)
    {
        if (!isActiveAndEnabled)
        {
            centerRadius = Vector4.zero;
            axisX = Vector4.zero;
            axisY = Vector4.zero;
            return false;
        }

        return TryBuildShaderData(decalProjector, edgeSeed, out centerRadius, out axisX, out axisY);
    }

    internal static bool TryBuildShaderData(DecalProjector decalProjector, float seed, out Vector4 centerRadius, out Vector4 axisX, out Vector4 axisY)
    {
        centerRadius = Vector4.zero;
        axisX = Vector4.zero;
        axisY = Vector4.zero;

        if (decalProjector == null || !decalProjector.isActiveAndEnabled || !UsesTargetShader(decalProjector))
            return false;

        Matrix4x4 decalSpaceMatrix = BuildDecalSpaceMatrix(decalProjector);
        Vector3 axisXWorld = decalSpaceMatrix.MultiplyVector(Vector3.right);
        Vector3 axisYWorld = decalSpaceMatrix.MultiplyVector(Vector3.forward);

        if (!TryNormalize(axisXWorld, out Vector3 projectedRight))
            return false;

        if (!TryNormalize(axisYWorld, out Vector3 projectedUp))
            return false;

        if (Mathf.Abs(Vector3.Dot(projectedRight, projectedUp)) > 0.95f)
            return false;

        Vector3 size = decalProjector.size;
        float radius = Mathf.Min(
            axisXWorld.magnitude * Mathf.Abs(size.x) * 0.5f,
            axisYWorld.magnitude * Mathf.Abs(size.y) * 0.5f);

        radius = Mathf.Max(radius, MinValue);

        Vector3 pivot = decalProjector.pivot;
        Vector3 decalOffset = new Vector3(pivot.x, -pivot.z, pivot.y);
        Vector3 center = decalSpaceMatrix.MultiplyPoint3x4(decalOffset);

        float connectionDist = GetConnectionDist(decalProjector);
        float groupId = ComputeGroupId(decalProjector, seed);

        centerRadius = new Vector4(center.x, center.y, center.z, radius);
        axisX = new Vector4(projectedRight.x, projectedRight.y, projectedRight.z, groupId);
        axisY = new Vector4(projectedUp.x, projectedUp.y, projectedUp.z, connectionDist);
        return true;
    }

    static Matrix4x4 BuildDecalSpaceMatrix(DecalProjector decalProjector)
    {
        Transform projectorTransform = decalProjector.transform;
        Vector3 scale = decalProjector.scaleMode == DecalScaleMode.InheritFromHierarchy
            ? projectorTransform.lossyScale
            : Vector3.one;

        return Matrix4x4.TRS(projectorTransform.position, projectorTransform.rotation, scale) *
               Matrix4x4.Rotate(Quaternion.Euler(-90f, 0f, 0f));
    }

    public static bool UsesTargetShader(DecalProjector decalProjector)
    {
        if (decalProjector == null)
            return false;

        Material material = decalProjector.material;
        if (material == null)
            return false;

        ResolveShaders();
        Shader shader = material.shader;
        return shader == s_TargetShader || shader == s_StraightShader;
    }

    internal static bool UsesStraightShader(Material material)
    {
        if (material == null)
            return false;

        ResolveShaders();
        return material.shader == s_StraightShader;
    }

    static Shader s_TargetShader;
    static Shader s_StraightShader;
    static bool s_ShadersResolved;

    // Shader.Find の結果をキャッシュする。shader.name は呼び出し毎にmanaged文字列を
    // 確保するため、名前比較ではなく参照比較で判定する
    static void ResolveShaders()
    {
        if (s_ShadersResolved)
            return;

        s_TargetShader = Shader.Find(ShaderName);
        s_StraightShader = Shader.Find(ShaderNameStraight);
        s_ShadersResolved = true;
    }

    static readonly int ConnectionDistPropertyId = Shader.PropertyToID("_ConnectionDist");
    static readonly int DecalGroupIdPropertyId = Shader.PropertyToID("_DecalGroupId");

    internal static void ApplyMaterialGroupId(DecalProjector decalProjector, float groupId)
    {
        Material mat = decalProjector.material;
        if (!UsesStraightShader(mat) || !mat.HasProperty(DecalGroupIdPropertyId))
            return;

        mat.SetFloat(DecalGroupIdPropertyId, groupId);
    }

    internal static float ComputeGroupId(DecalProjector decalProjector, float seed)
    {
        Material mat = decalProjector.material;
        if (!UsesStraightShader(mat))
            return seed;

        return -1024f - (mat.GetInstanceID() & 0x3FFFFF);
    }

    static float GetConnectionDist(DecalProjector decalProjector)
    {
        Material mat = decalProjector.material;
        if (mat != null && mat.HasProperty(ConnectionDistPropertyId))
            return Mathf.Max(0f, mat.GetFloat(ConnectionDistPropertyId));
        return 0f;
    }

    static bool TryNormalize(Vector3 axis, out Vector3 normalized)
    {
        normalized = axis;
        float length = normalized.magnitude;
        if (length <= MinValue)
            return false;

        normalized /= length;
        return true;
    }
}

public static class ProceduralDirtDecalRegistry
{
    const int MaxDecalCount = 64;

    static readonly int DecalCountId = Shader.PropertyToID("_ProceduralDirtDecalCount");
    static readonly int CenterRadiusId = Shader.PropertyToID("_ProceduralDirtDecalCenterRadius");
    static readonly int AxisXId = Shader.PropertyToID("_ProceduralDirtDecalAxisX");
    static readonly int AxisYId = Shader.PropertyToID("_ProceduralDirtDecalAxisY");
    static readonly int StraightDecalCountId = Shader.PropertyToID("_StraightDecalCount");
    static readonly int StraightDecalCenterRadiusId = Shader.PropertyToID("_StraightDecalCenterRadius");
    static readonly int StraightDecalAxisXId = Shader.PropertyToID("_StraightDecalAxisX");
    static readonly int StraightDecalAxisYId = Shader.PropertyToID("_StraightDecalAxisY");

    static readonly List<ProceduralDirtDecalProjector> Decals = new List<ProceduralDirtDecalProjector>(MaxDecalCount);
    static readonly Vector4[] CenterRadius = new Vector4[MaxDecalCount];
    static readonly Vector4[] AxisX = new Vector4[MaxDecalCount];
    static readonly Vector4[] AxisY = new Vector4[MaxDecalCount];
    static readonly Vector4[] StraightCenterRadius = new Vector4[MaxDecalCount];
    static readonly Vector4[] StraightAxisX = new Vector4[MaxDecalCount];
    static readonly Vector4[] StraightAxisY = new Vector4[MaxDecalCount];
    static readonly float[] NpcPathCostMultiplier = new float[MaxDecalCount];
    static readonly float[] NpcPathCostRadius = new float[MaxDecalCount];
    static readonly float[] NpcRadiusScale = new float[MaxDecalCount];
    static readonly float[] NpcUnionSmoothness = new float[MaxDecalCount];
    static readonly float[] NpcEdgeWidth = new float[MaxDecalCount];
    static readonly bool[] NpcUsesBoxSdf = new bool[MaxDecalCount];
    static readonly Vector3[] NpcPlaneNormal = new Vector3[MaxDecalCount];
    static readonly float[] NpcPlaneHalfThickness = new float[MaxDecalCount];
    static readonly Dictionary<int, float> RuntimeSeeds = new Dictionary<int, float>(MaxDecalCount);

    // フレーム間で不変のデカール構成データ。構成変化時（MarkStructureDirty）のみ再構築する
    struct CachedDecalEntry
    {
        public DecalProjector Projector;
        public Material Material;
        public float Seed;
        public bool UsesStraight;
        public float PathCostMultiplier;
        public float PathCostRadius;
        public float RadiusScale;
        public float UnionSmoothness;
        public float EdgeWidth;

        // 前回 ApplyNow 適用時のスナップショット。
        // 全エントリで変化がないフレームはシェーダー定数の再計算・再設定を丸ごとスキップする。
        // Transform参照もここに保持し、毎フレームの projector.transform 呼び出しを避ける
        public Transform CachedTransform;
        public Matrix4x4 LastLocalToWorld;
        public bool LastActive;
    }

    static readonly List<CachedDecalEntry> CachedEntries = new List<CachedDecalEntry>(MaxDecalCount);
    static bool StructureDirty = true;

    static readonly int RadiusPropertyId = Shader.PropertyToID("_Radius");
    static readonly int UnionSmoothnessPropertyId = Shader.PropertyToID("_UnionSmoothness");
    static readonly int EdgeWidthPropertyId = Shader.PropertyToID("_EdgeWidth");

    static int lastAppliedFrame = -1;

    public static int LastAppliedCount { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterAssembliesLoaded)]
    static void Initialize()
    {
        RegisterRenderHook();
    }

    static void RegisterRenderHook()
    {
        RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
        RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
        // シーンの追加ロード/アンロードでプロジェクター構成が変わるため再構築する
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        SceneManager.sceneUnloaded -= OnSceneUnloaded;
        SceneManager.sceneUnloaded += OnSceneUnloaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        MarkStructureDirty();
    }

    static void OnSceneUnloaded(Scene scene)
    {
        MarkStructureDirty();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void Reset()
    {
        Decals.Clear();
        RuntimeSeeds.Clear();
        CachedEntries.Clear();
        StructureDirty = true;
        lastAppliedFrame = -1;
        LastAppliedCount = 0;
    }

    static void OnBeginCameraRendering(ScriptableRenderContext context, Camera camera)
    {
#if UNITY_EDITOR
        if (!Application.isPlaying)
        {
            // 編集モードではヒエラルキー変更を検知できないため毎回再構築する
            StructureDirty = true;
            ApplyNow();
            return;
        }
#endif

        ApplyOncePerFrame();
    }

    public static void Register(ProceduralDirtDecalProjector decal)
    {
        if (decal == null || Decals.Contains(decal))
            return;

        Decals.Add(decal);
        MarkStructureDirty();
    }

    public static void Unregister(ProceduralDirtDecalProjector decal)
    {
        if (Decals.Remove(decal))
            MarkStructureDirty();
    }

    /// <summary>
    /// デカール構成（プロジェクターの生成/破棄・マテリアル差し替え・親のBuildObjectCtrl変更）が
    /// 変わった可能性があるときに呼ぶ。次回 ApplyNow 時に構造キャッシュを再構築する。
    /// </summary>
    public static void MarkStructureDirty()
    {
        StructureDirty = true;
    }

    public static void ApplyOncePerFrame()
    {
#if UNITY_EDITOR
        if (!Application.isPlaying)
        {
            ApplyNow();
            return;
        }
#endif

        if (lastAppliedFrame == Time.frameCount)
            return;

        ApplyNow();
    }

    public static void ApplyNow()
    {
        if (StructureDirty)
            RebuildStructureCache();
        else if (!HasAnyDecalChanged())
        {
            // 構成もトランスフォームも変化していないフレームは、
            // 前回設定したシェーダーグローバル定数がそのまま有効なため何もしない
            lastAppliedFrame = Time.frameCount;
            return;
        }

        int count = 0;
        int straightCount = 0;

        for (int i = 0; i < CachedEntries.Count && count < MaxDecalCount; i++)
        {
            CachedDecalEntry entry = CachedEntries[i];
            DecalProjector projector = entry.Projector;

            // 破棄・マテリアル差し替えを検知したら次回再構築を予約する
            // （このフレームは該当エントリのみスキップ）
            if (projector == null || !ReferenceEquals(projector.material, entry.Material))
            {
                StructureDirty = true;
                continue;
            }

            // 次フレームの変化検知用に現在の状態を記録する
            if (entry.CachedTransform == null)
                entry.CachedTransform = projector.transform;
            entry.LastLocalToWorld = entry.CachedTransform.localToWorldMatrix;
            entry.LastActive = projector.isActiveAndEnabled;
            CachedEntries[i] = entry;

            if (!ProceduralDirtDecalProjector.TryBuildShaderData(projector, entry.Seed, out CenterRadius[count], out AxisX[count], out AxisY[count]))
                continue;

            if (entry.UsesStraight && straightCount < MaxDecalCount)
            {
                StraightCenterRadius[straightCount] = CenterRadius[count];
                StraightAxisX[straightCount] = AxisX[count];
                StraightAxisY[straightCount] = AxisY[count];
                straightCount++;
            }

            ApplyNpcPathData(entry, count);
            count++;
        }

        Shader.SetGlobalInt(DecalCountId, count);
        Shader.SetGlobalVectorArray(CenterRadiusId, CenterRadius);
        Shader.SetGlobalVectorArray(AxisXId, AxisX);
        Shader.SetGlobalVectorArray(AxisYId, AxisY);
        Shader.SetGlobalInt(StraightDecalCountId, straightCount);
        Shader.SetGlobalVectorArray(StraightDecalCenterRadiusId, StraightCenterRadius);
        Shader.SetGlobalVectorArray(StraightDecalAxisXId, StraightAxisX);
        Shader.SetGlobalVectorArray(StraightDecalAxisYId, StraightAxisY);
        LastAppliedCount = count;
        lastAppliedFrame = Time.frameCount;
    }

    /// <summary>
    /// 前回 ApplyNow 適用時からデカールの位置・有効状態に変化があったかを返す。
    /// 破棄やマテリアル差し替えも「変化あり」として ApplyNow 側の既存処理に委ねる。
    /// </summary>
    static bool HasAnyDecalChanged()
    {
        for (int i = 0; i < CachedEntries.Count; i++)
        {
            CachedDecalEntry entry = CachedEntries[i];
            DecalProjector projector = entry.Projector;

            if (projector == null || !ReferenceEquals(projector.material, entry.Material))
                return true;

            if (projector.isActiveAndEnabled != entry.LastActive)
                return true;

            // Transform未キャッシュ（再構築直後の初回）は変化ありとして ApplyNow に記録させる
            if (entry.CachedTransform == null)
                return true;

            if (entry.CachedTransform.localToWorldMatrix != entry.LastLocalToWorld)
                return true;
        }

        return false;
    }

    /// <summary>
    /// 構造キャッシュを再構築する。FindObjectsByType・GetComponentInParent・
    /// マテリアル定数の読み取りは全てここに集約し、毎フレーム実行しない。
    /// </summary>
    static void RebuildStructureCache()
    {
        StructureDirty = false;
        CachedEntries.Clear();

        DecalProjector[] projectors = GameObject.FindObjectsByType<DecalProjector>(FindObjectsSortMode.InstanceID);

        for (int i = 0; i < projectors.Length && CachedEntries.Count < MaxDecalCount; i++)
        {
            DecalProjector projector = projectors[i];
            if (!ProceduralDirtDecalProjector.UsesTargetShader(projector))
                continue;

            Material material = projector.material;
            bool usesStraight = ProceduralDirtDecalProjector.UsesStraightShader(material);
            float seed = GetSeed(projector);

            // _DecalGroupId はマテリアル固有値のため再構築時に一度だけ書き込む
            if (usesStraight)
                ProceduralDirtDecalProjector.ApplyMaterialGroupId(projector, ProceduralDirtDecalProjector.ComputeGroupId(projector, seed));

            BuildObjectCtrl buildObjectCtrl = projector.GetComponentInParent<BuildObjectCtrl>();
            bool affectsPathCost = buildObjectCtrl != null && buildObjectCtrl.AffectsNpcPathCost;

            CachedEntries.Add(new CachedDecalEntry
            {
                Projector = projector,
                Material = material,
                Seed = seed,
                UsesStraight = usesStraight,
                PathCostMultiplier = affectsPathCost ? Mathf.Clamp(buildObjectCtrl.NpcPathCostMultiplier, 0.05f, 1f) : 1f,
                PathCostRadius = affectsPathCost ? Mathf.Max(0f, buildObjectCtrl.NpcPathCostRadius) : 0f,
                RadiusScale = GetMaterialFloat(material, RadiusPropertyId, 1f),
                UnionSmoothness = GetMaterialFloat(material, UnionSmoothnessPropertyId, 2.5f),
                EdgeWidth = GetMaterialFloat(material, EdgeWidthPropertyId, 0.001f)
            });
        }

        for (int i = Decals.Count - 1; i >= 0; i--)
        {
            if (Decals[i] == null)
                Decals.RemoveAt(i);
        }
    }

    public static bool TryGetNpcPathCostMultiplier(Vector3 worldPosition, out float multiplier)
    {
        return TryGetNpcPathCostInfo(worldPosition, out multiplier, out _);
    }

    public static bool TryGetNpcPathCostInfo(Vector3 worldPosition, out float multiplier, out float radius)
    {
        multiplier = 1f;
        radius = 0f;

        int count = Mathf.Min(LastAppliedCount, MaxDecalCount);
        if (count <= 0)
            return false;

        float field = 0f;
        float smoothSdf = 0f;
        float maxEdgeWidth = 0f;
        bool hasInfluence = false;

        for (int i = 0; i < count; i++)
        {
            float pathMultiplier = NpcPathCostMultiplier[i];
            if (pathMultiplier >= 1f)
                continue;
            if (!IsInsideNpcProjectionDepth(worldPosition, i))
                continue;

            float sdf = GetDecalSdf(worldPosition, i);
            float influenceRange = Mathf.Max(NpcUnionSmoothness[i], ProceduralDirtDecalProjector.MinValue);
            float contribution = Mathf.Max(1f - (sdf / influenceRange), 0f);
            if (contribution <= 0f)
                continue;

            field += contribution;
            smoothSdf = hasInfluence ? SmoothMin(smoothSdf, sdf, influenceRange) : sdf;
            maxEdgeWidth = Mathf.Max(maxEdgeWidth, NpcEdgeWidth[i]);
            multiplier = Mathf.Min(multiplier, pathMultiplier);
            radius = Mathf.Max(radius, NpcPathCostRadius[i]);
            hasInfluence = true;
        }

        if (!hasInfluence)
            return false;

        float edgeWidth = Mathf.Max(maxEdgeWidth, ProceduralDirtDecalProjector.MinValue);
        field = Mathf.Max(field, SdfMetaballContribution(smoothSdf, edgeWidth));
        return field >= 1f - edgeWidth;
    }

    static void ApplyNpcPathData(in CachedDecalEntry entry, int index)
    {
        // フレーム間で不変の値はキャッシュから転記する
        NpcPathCostMultiplier[index] = entry.PathCostMultiplier;
        NpcPathCostRadius[index] = entry.PathCostRadius;
        NpcUsesBoxSdf[index] = entry.UsesStraight;
        NpcRadiusScale[index] = entry.RadiusScale;
        NpcUnionSmoothness[index] = entry.UnionSmoothness;
        NpcEdgeWidth[index] = entry.EdgeWidth;

        // トランスフォーム依存の値のみ毎フレーム再計算する
        DecalProjector projector = entry.Projector;
        Vector3 axisX = new Vector3(AxisX[index].x, AxisX[index].y, AxisX[index].z);
        Vector3 axisY = new Vector3(AxisY[index].x, AxisY[index].y, AxisY[index].z);
        Vector3 normal = Vector3.Cross(axisX, axisY);
        NpcPlaneNormal[index] = normal.sqrMagnitude > ProceduralDirtDecalProjector.MinValue
            ? normal.normalized
            : projector.transform.up;

        Vector3 scale = projector.scaleMode == DecalScaleMode.InheritFromHierarchy
            ? projector.transform.lossyScale
            : Vector3.one;
        float maxScale = Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z));
        NpcPlaneHalfThickness[index] = Mathf.Max(0.25f, Mathf.Abs(projector.size.z) * maxScale * 0.5f);
    }

    static float GetMaterialFloat(Material material, int propertyId, float fallback)
    {
        return material != null && material.HasProperty(propertyId)
            ? material.GetFloat(propertyId)
            : fallback;
    }

    static float GetDecalSdf(Vector3 worldPosition, int index)
    {
        Vector4 centerRadius = CenterRadius[index];
        Vector3 delta = worldPosition - new Vector3(centerRadius.x, centerRadius.y, centerRadius.z);
        Vector4 axisX = AxisX[index];
        Vector4 axisY = AxisY[index];
        Vector2 localP = new Vector2(
            Vector3.Dot(delta, new Vector3(axisX.x, axisX.y, axisX.z)),
            Vector3.Dot(delta, new Vector3(axisY.x, axisY.y, axisY.z)));

        float radius = Mathf.Max(centerRadius.w * Mathf.Max(NpcRadiusScale[index], ProceduralDirtDecalProjector.MinValue), ProceduralDirtDecalProjector.MinValue);
        if (NpcUsesBoxSdf[index])
            return BoxSdf(localP, radius);

        return localP.magnitude - radius;
    }

    static float BoxSdf(Vector2 localP, float halfExtent)
    {
        Vector2 d = new Vector2(Mathf.Abs(localP.x), Mathf.Abs(localP.y)) - new Vector2(halfExtent, halfExtent);
        Vector2 outside = new Vector2(Mathf.Max(d.x, 0f), Mathf.Max(d.y, 0f));
        return outside.magnitude + Mathf.Min(Mathf.Max(d.x, d.y), 0f);
    }

    static bool IsInsideNpcProjectionDepth(Vector3 worldPosition, int index)
    {
        Vector4 centerRadius = CenterRadius[index];
        Vector3 center = new Vector3(centerRadius.x, centerRadius.y, centerRadius.z);
        float planeDistance = Mathf.Abs(Vector3.Dot(worldPosition - center, NpcPlaneNormal[index]));
        return planeDistance <= NpcPlaneHalfThickness[index];
    }

    static float SmoothMin(float a, float b, float k)
    {
        if (k <= ProceduralDirtDecalProjector.MinValue)
            return Mathf.Min(a, b);

        float h = Mathf.Clamp01(0.5f + (0.5f * (b - a) / k));
        return Mathf.Lerp(b, a, h) - k * h * (1f - h);
    }

    static float SdfMetaballContribution(float sdf, float influenceRange)
    {
        return Mathf.Max(1f - (sdf / influenceRange), 0f);
    }

    static float GetSeed(DecalProjector projector)
    {
        if (projector.TryGetComponent(out ProceduralDirtDecalProjector component) && component.EdgeSeed > 0f)
            return component.EdgeSeed;

        int id = projector.GetInstanceID();
        if (!RuntimeSeeds.TryGetValue(id, out float seed))
        {
            seed = Random.Range(1f, 10000f);
            RuntimeSeeds.Add(id, seed);
        }

        return seed;
    }
}

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

/// <summary>
/// カジノ惑星の海（FFT版）のシミュレーション。
/// Phillips スペクトルから毎フレーム逆FFTを回し、変位・微分・泡のマップを
/// グローバルテクスチャとして公開する。描画は行わない（シェーダー側の仕事）。
///
/// Update() は使わず RenderPipelineManager.beginContextRendering で駆動する。
/// </summary>
[ExecuteAlways]
[DisallowMultipleComponent]
public class CasinoPlanetSeaFFTSimulation : MonoBehaviour
{
    /// <summary>変位マップ（Texture2DArray・スライス＝カスケード）。xyz = 変位[m]。</summary>
    public const string DisplacementTextureName = "_CasinoSeaDisplacement";

    /// <summary>微分マップ。xy = 高さ場の傾き、zw = 水平変位の対角微分。</summary>
    public const string DerivativesTextureName = "_CasinoSeaDerivatives";

    /// <summary>泡マップ。r = 泡の蓄積、g = Jacobian。</summary>
    public const string TurbulenceTextureName = "_CasinoSeaTurbulence";

    /// <summary>各カスケードのタイル長[m]。</summary>
    public const string LengthScalesName = "_CasinoSeaLengthScales";

    /// <summary>(choppiness, カスケード数, 0, 0)。</summary>
    public const string SimulationParamsName = "_CasinoSeaSimParams";

    /// <summary>シミュレーションが有効なら 1。</summary>
    public const string SimulationValidName = "_CasinoSeaSimValid";

    private const int Resolution = 256;
    private const int LogResolution = 8;
    private const int CascadeCount = 2;
    private const int BuffersPerCascade = 4;
    private const int ThreadGroups = Resolution / 8;

    [Header("Compute")]
    [SerializeField, Tooltip("CasinoPlanetSeaFFT.compute を割り当てる")]
    private ComputeShader m_ComputeShader;

    [Header("Cascades")]
    [SerializeField, Tooltip("大うねり用タイルの一辺[m]")]
    private float m_LengthScaleSwell = 200f;

    [SerializeField, Tooltip("ディテール用タイルの一辺[m]")]
    private float m_LengthScaleDetail = 12f;

    // 波長6mで分割する。うねり側は6m以上（メッシュの頂点間隔1.82mで表現できる範囲）、
    // ディテール側は6m未満を担当し、法線だけで表現する
    [SerializeField, Tooltip("カスケードの境界となる波数[rad/m]。2π/6 ＝ 波長6mで分割")]
    private float m_CascadeBoundary = 1.0472f;

    [Header("Spectrum")]
    // 既定値は実測較正済み。高さRMS 0.100m（有義波高0.400m）になる値。
    // RMS は sqrt(Amplitude) に比例するので、目標波高への再較正は1回の測定で解ける
    [SerializeField, Tooltip("Phillips の定数。波高の全体スケール")]
    private float m_Amplitude = 6.28e-4f;

    // 風速は支配波長を決める（実効波長 8.0m）。半径96.5の惑星では目線高1.8mからの
    // 水平線が約18.6mしかないので、可視範囲に2〜3波入るこの値にしてある
    [SerializeField, Range(0.5f, 30f), Tooltip("風速[m/s]。支配波長を決める")]
    private float m_WindSpeed = 5.5f;

    [SerializeField, Tooltip("風向（XZ平面・自動で正規化する）")]
    private Vector2 m_WindDirection = new Vector2(1f, 0.35f);

    [SerializeField, Range(0.5f, 8f), Tooltip("風向への集中度")]
    private float m_Directionality = 2f;

    [SerializeField, Range(0f, 1f), Tooltip("逆風側の波を残す割合")]
    private float m_BackwardSuppression = 0.12f;

    [SerializeField, Range(0f, 2f), Tooltip("これ以下の波長を抑制する長さ[m]")]
    private float m_SmallWaveLength = 0.02f;

    [SerializeField, Range(1f, 200f), Tooltip("分散関係に使う水深[m]")]
    private float m_WaterDepth = 50f;

    [SerializeField, Range(20f, 600f), Tooltip("アニメーションが完全ループする周期[s]")]
    private float m_RepeatTime = 200f;

    [Header("Displacement / Foam")]
    [SerializeField, Range(0f, 2f), Tooltip("水平変位の強さ。上げると波頭が尖る")]
    private float m_Choppiness = 1.1f;

    // 較正済み。この海の Jacobian は 0.65〜1.50 に収まるので 0.55 では泡が一切出ない。
    // 実測の被覆率: 0.85→3.2% / 0.88→約8% / 0.90→12.3% / 0.93→16.0%。
    // 「鮮やかな水色に白い泡」の絵作りに合わせて 0.93 を採用（下げると泡が減って水面が単調になる）。
    // 見た目の印象を最も大きく変えるダイヤルなので、好みに応じてここを動かすこと
    [SerializeField, Range(0f, 2f), Tooltip("Jacobian がこの値を下回ると泡が出る。海の見た目を最も左右する")]
    private float m_FoamThreshold = 0.93f;

    [SerializeField, Range(0f, 8f), Tooltip("泡の出やすさ")]
    private float m_FoamStrength = 2.4f;

    [SerializeField, Range(0f, 4f), Tooltip("泡が消える速さ[1/s]")]
    private float m_FoamDecay = 0.5f;

    [Header("Time")]
    [SerializeField, Range(0f, 4f), Tooltip("シミュレーションの進む速さ")]
    private float m_TimeScale = 1f;

    private RenderTexture m_InitialSpectrum;
    private RenderTexture m_WavesData;
    private RenderTexture m_FourierBuffer;
    private RenderTexture m_FourierPing;
    private RenderTexture m_TwiddleFactors;
    private RenderTexture m_Displacement;
    private RenderTexture m_Derivatives;
    private RenderTexture m_Turbulence;

    private int m_KernelInitializeSpectrum = -1;
    private int m_KernelPackConjugate = -1;
    private int m_KernelPrecomputeTwiddle = -1;
    private int m_KernelUpdateSpectrum = -1;
    private int m_KernelHorizontalStep = -1;
    private int m_KernelVerticalStep = -1;
    private int m_KernelPermute = -1;
    private int m_KernelAssemble = -1;

    /// <summary>Edit Mode でシミュレーションを進める最短間隔[s]（60fps 相当）。</summary>
    private const double EditModeDispatchInterval = 1.0 / 60.0;

    private bool m_ResourcesReady;
    private bool m_SpectrumDirty = true;
    private int m_LastDispatchedFrame = -1;
    private double m_LastDispatchRealtime;
    private double m_SimulationTime;
    private double m_LastRealtime;

    private void OnEnable()
    {
        m_LastRealtime = Time.realtimeSinceStartupAsDouble;
        m_SpectrumDirty = true;
        // 二重購読を避けるため一度外してから購読する
        RenderPipelineManager.beginContextRendering -= OnBeginContextRendering;
        RenderPipelineManager.beginContextRendering += OnBeginContextRendering;
        CasinoPlanetSeaCaptureFeature.AddRequester();
    }

#if UNITY_EDITOR
    /// <summary>
    /// スクリプトを再コンパイルするとドメインリロードで beginContextRendering の購読が失われ、
    /// Edit Mode では OnEnable が呼び直されないことがある。その状態だとシミュレーションが
    /// 走らず海が静止して見えるので、リロード後に自分で購読し直す。
    /// </summary>
    [UnityEditor.InitializeOnLoadMethod]
    private static void RearmAfterDomainReload()
    {
        UnityEditor.EditorApplication.delayCall += () =>
        {
            var simulations = FindObjectsByType<CasinoPlanetSeaFFTSimulation>(
                FindObjectsInactive.Exclude,
                FindObjectsSortMode.None);

            foreach (var simulation in simulations)
            {
                if (simulation == null || !simulation.isActiveAndEnabled)
                {
                    continue;
                }

                // ドメインリロードで RenderTexture の参照は失われているので確保し直させる
                simulation.ReleaseResources();
                simulation.m_LastDispatchedFrame = -1;
                simulation.m_SpectrumDirty = true;
                RenderPipelineManager.beginContextRendering -= simulation.OnBeginContextRendering;
                RenderPipelineManager.beginContextRendering += simulation.OnBeginContextRendering;
            }
        };
    }
#endif

    private void OnDisable()
    {
        RenderPipelineManager.beginContextRendering -= OnBeginContextRendering;
        CasinoPlanetSeaCaptureFeature.RemoveRequester();
        ReleaseResources();
        Shader.SetGlobalFloat(SimulationValidName, 0f);
    }

    private void OnDestroy()
    {
        ReleaseResources();
    }

    private void OnValidate()
    {
        // パラメータが変わったときだけ初期スペクトルを作り直す（毎フレームは論外）
        m_SpectrumDirty = true;
    }

    private void OnBeginContextRendering(ScriptableRenderContext context, List<Camera> cameras)
    {
        // beginContextRendering はカメラ構成によって複数回呼ばれうるので1フレーム1回に間引く。
        // ただし Edit Mode では Time.frameCount も Time.renderedFrameCount も止まったままに
        // なることがあり、フレーム数でガードすると最初の1回以降が永久に弾かれて海が静止する。
        // そのため Edit Mode では実時間で間引く
        if (Application.isPlaying)
        {
            if (m_LastDispatchedFrame == Time.frameCount)
            {
                return;
            }

            m_LastDispatchedFrame = Time.frameCount;
        }
        else
        {
            var now = Time.realtimeSinceStartupAsDouble;
            if (now - m_LastDispatchRealtime < EditModeDispatchInterval)
            {
                return;
            }

            m_LastDispatchRealtime = now;
        }

        Simulate();
    }

    private void Simulate()
    {
        if (m_ComputeShader == null || !SystemInfo.supportsComputeShaders)
        {
            Shader.SetGlobalFloat(SimulationValidName, 0f);
            return;
        }

        if (!EnsureResources())
        {
            Shader.SetGlobalFloat(SimulationValidName, 0f);
            return;
        }

        var deltaTime = AdvanceTime();

        if (m_SpectrumDirty)
        {
            RebuildSpectrum();
            m_SpectrumDirty = false;
        }

        SetCommonParameters(deltaTime);

        // 時間発展 → 4本の複素信号へ詰める
        BindFourierBuffers(m_KernelUpdateSpectrum);
        m_ComputeShader.SetTexture(m_KernelUpdateSpectrum, "_InitialSpectrum", m_InitialSpectrum);
        m_ComputeShader.SetTexture(m_KernelUpdateSpectrum, "_WavesData", m_WavesData);
        m_ComputeShader.Dispatch(m_KernelUpdateSpectrum, ThreadGroups, ThreadGroups, CascadeCount);

        // 逆FFT（横 → 縦）
        DispatchInverseFFT();

        // 出力マップの組み立て
        BindFourierBuffers(m_KernelAssemble);
        m_ComputeShader.SetTexture(m_KernelAssemble, "_Displacement", m_Displacement);
        m_ComputeShader.SetTexture(m_KernelAssemble, "_Derivatives", m_Derivatives);
        m_ComputeShader.SetTexture(m_KernelAssemble, "_Turbulence", m_Turbulence);
        m_ComputeShader.Dispatch(m_KernelAssemble, ThreadGroups, ThreadGroups, CascadeCount);

        m_Displacement.GenerateMips();
        m_Derivatives.GenerateMips();
        m_Turbulence.GenerateMips();

        PublishGlobals();
    }

    private double AdvanceTime()
    {
        double deltaTime;

        if (Application.isPlaying)
        {
            deltaTime = Time.deltaTime;
        }
        else
        {
            // Edit Mode では Time.deltaTime が進まないので実時間から求める
            var now = Time.realtimeSinceStartupAsDouble;
            deltaTime = System.Math.Min(now - m_LastRealtime, 0.1);
            m_LastRealtime = now;
        }

        deltaTime = System.Math.Max(deltaTime, 0.0) * m_TimeScale;
        m_SimulationTime += deltaTime;
        return deltaTime;
    }

    private void DispatchInverseFFT()
    {
        var pingPong = false;

        BindFourierBuffers(m_KernelHorizontalStep);
        m_ComputeShader.SetTexture(m_KernelHorizontalStep, "_TwiddleFactors", m_TwiddleFactors);
        for (var step = 0; step < LogResolution; step++)
        {
            m_ComputeShader.SetInt("_Step", step);
            m_ComputeShader.SetInt("_PingPong", pingPong ? 1 : 0);
            m_ComputeShader.Dispatch(
                m_KernelHorizontalStep,
                ThreadGroups,
                ThreadGroups,
                CascadeCount * BuffersPerCascade);
            pingPong = !pingPong;
        }

        BindFourierBuffers(m_KernelVerticalStep);
        m_ComputeShader.SetTexture(m_KernelVerticalStep, "_TwiddleFactors", m_TwiddleFactors);
        for (var step = 0; step < LogResolution; step++)
        {
            m_ComputeShader.SetInt("_Step", step);
            m_ComputeShader.SetInt("_PingPong", pingPong ? 1 : 0);
            m_ComputeShader.Dispatch(
                m_KernelVerticalStep,
                ThreadGroups,
                ThreadGroups,
                CascadeCount * BuffersPerCascade);
            pingPong = !pingPong;
        }

        // 横8段＋縦8段の計16段。偶数なので最終結果は必ず _FourierBuffer 側にある
        BindFourierBuffers(m_KernelPermute);
        m_ComputeShader.Dispatch(
            m_KernelPermute,
            ThreadGroups,
            ThreadGroups,
            CascadeCount * BuffersPerCascade);
    }

    private void RebuildSpectrum()
    {
        SetCommonParameters(0f);

        m_ComputeShader.SetTexture(m_KernelPrecomputeTwiddle, "_TwiddleFactors", m_TwiddleFactors);
        m_ComputeShader.Dispatch(m_KernelPrecomputeTwiddle, LogResolution, Resolution / 2 / 8, 1);

        m_ComputeShader.SetTexture(m_KernelInitializeSpectrum, "_InitialSpectrum", m_InitialSpectrum);
        m_ComputeShader.SetTexture(m_KernelInitializeSpectrum, "_WavesData", m_WavesData);
        m_ComputeShader.Dispatch(m_KernelInitializeSpectrum, ThreadGroups, ThreadGroups, CascadeCount);

        m_ComputeShader.SetTexture(m_KernelPackConjugate, "_InitialSpectrum", m_InitialSpectrum);
        m_ComputeShader.Dispatch(m_KernelPackConjugate, ThreadGroups, ThreadGroups, CascadeCount);
    }

    private void SetCommonParameters(double deltaTime)
    {
        var windDirection = m_WindDirection.sqrMagnitude > 1e-6f
            ? m_WindDirection.normalized
            : Vector2.right;

        m_ComputeShader.SetInt("_Size", Resolution);
        m_ComputeShader.SetInt("_LogSize", LogResolution);
        m_ComputeShader.SetInt("_CascadeCount", CascadeCount);

        m_ComputeShader.SetVector(
            "_LengthScales",
            new Vector4(m_LengthScaleSwell, m_LengthScaleDetail, 0f, 0f));
        m_ComputeShader.SetVector(
            "_CutoffsLow",
            new Vector4(0.0001f, m_CascadeBoundary, 0f, 0f));
        m_ComputeShader.SetVector(
            "_CutoffsHigh",
            new Vector4(m_CascadeBoundary, 9999f, 0f, 0f));

        m_ComputeShader.SetFloat("_Amplitude", m_Amplitude);
        m_ComputeShader.SetFloat("_WindSpeed", m_WindSpeed);
        m_ComputeShader.SetVector("_WindDirection", windDirection);
        m_ComputeShader.SetFloat("_Directionality", m_Directionality);
        m_ComputeShader.SetFloat("_BackwardSuppression", m_BackwardSuppression);
        m_ComputeShader.SetFloat("_SmallWaveLength", m_SmallWaveLength);
        m_ComputeShader.SetFloat("_WaterDepth", m_WaterDepth);
        m_ComputeShader.SetFloat("_RepeatTime", m_RepeatTime);

        m_ComputeShader.SetFloat("_SimulationTime", (float)m_SimulationTime);
        m_ComputeShader.SetFloat("_DeltaTime", (float)deltaTime);
        m_ComputeShader.SetFloat("_Lambda", m_Choppiness);
        m_ComputeShader.SetFloat("_FoamThreshold", m_FoamThreshold);
        m_ComputeShader.SetFloat("_FoamStrength", m_FoamStrength);
        m_ComputeShader.SetFloat("_FoamDecay", m_FoamDecay);
    }

    private void BindFourierBuffers(int kernel)
    {
        m_ComputeShader.SetTexture(kernel, "_FourierBuffer", m_FourierBuffer);
        m_ComputeShader.SetTexture(kernel, "_FourierPing", m_FourierPing);
    }

    private void PublishGlobals()
    {
        Shader.SetGlobalTexture(DisplacementTextureName, m_Displacement);
        Shader.SetGlobalTexture(DerivativesTextureName, m_Derivatives);
        Shader.SetGlobalTexture(TurbulenceTextureName, m_Turbulence);
        Shader.SetGlobalVector(
            LengthScalesName,
            new Vector4(m_LengthScaleSwell, m_LengthScaleDetail, 0f, 0f));
        Shader.SetGlobalVector(
            SimulationParamsName,
            new Vector4(m_Choppiness, CascadeCount, 0f, 0f));
        Shader.SetGlobalFloat(SimulationValidName, 1f);
    }

    private bool EnsureResources()
    {
        if (m_ResourcesReady)
        {
            return true;
        }

        if (!TryResolveKernels())
        {
            return false;
        }

        m_InitialSpectrum = CreateArray(GraphicsFormat.R32G32B32A32_SFloat, CascadeCount, false);
        m_WavesData = CreateArray(GraphicsFormat.R32G32B32A32_SFloat, CascadeCount, false);

        var fourierSlices = CascadeCount * BuffersPerCascade;
        m_FourierBuffer = CreateArray(GraphicsFormat.R32G32_SFloat, fourierSlices, false);
        m_FourierPing = CreateArray(GraphicsFormat.R32G32_SFloat, fourierSlices, false);

        m_Displacement = CreateArray(GraphicsFormat.R16G16B16A16_SFloat, CascadeCount, true);
        m_Derivatives = CreateArray(GraphicsFormat.R16G16B16A16_SFloat, CascadeCount, true);
        m_Turbulence = CreateArray(GraphicsFormat.R16G16_SFloat, CascadeCount, true);

        m_TwiddleFactors = new RenderTexture(
            LogResolution,
            Resolution,
            0,
            GraphicsFormat.R32G32B32A32_SFloat)
        {
            name = "CasinoSeaTwiddleFactors",
            enableRandomWrite = true,
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp,
        };
        m_TwiddleFactors.Create();

        m_ResourcesReady = true;
        m_SpectrumDirty = true;
        return true;
    }

    private static RenderTexture CreateArray(GraphicsFormat format, int slices, bool withMips)
    {
        var texture = new RenderTexture(Resolution, Resolution, 0, format)
        {
            name = "CasinoSeaFFT",
            dimension = UnityEngine.Rendering.TextureDimension.Tex2DArray,
            volumeDepth = slices,
            enableRandomWrite = true,
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Repeat,
            useMipMap = withMips,
            autoGenerateMips = false,
            anisoLevel = withMips ? 4 : 0,
        };
        texture.Create();
        return texture;
    }

    private bool TryResolveKernels()
    {
        if (!m_ComputeShader.HasKernel("InitializeSpectrum"))
        {
            Debug.LogError("CasinoPlanetSeaFFT.compute にカーネルが見つかりません", this);
            return false;
        }

        m_KernelInitializeSpectrum = m_ComputeShader.FindKernel("InitializeSpectrum");
        m_KernelPackConjugate = m_ComputeShader.FindKernel("PackSpectrumConjugate");
        m_KernelPrecomputeTwiddle = m_ComputeShader.FindKernel("PrecomputeTwiddleFactors");
        m_KernelUpdateSpectrum = m_ComputeShader.FindKernel("UpdateSpectrumForFFT");
        m_KernelHorizontalStep = m_ComputeShader.FindKernel("HorizontalStepInverseFFT");
        m_KernelVerticalStep = m_ComputeShader.FindKernel("VerticalStepInverseFFT");
        m_KernelPermute = m_ComputeShader.FindKernel("PermuteFFT");
        m_KernelAssemble = m_ComputeShader.FindKernel("AssembleMaps");
        return true;
    }

    private void ReleaseResources()
    {
        ReleaseTexture(ref m_InitialSpectrum);
        ReleaseTexture(ref m_WavesData);
        ReleaseTexture(ref m_FourierBuffer);
        ReleaseTexture(ref m_FourierPing);
        ReleaseTexture(ref m_TwiddleFactors);
        ReleaseTexture(ref m_Displacement);
        ReleaseTexture(ref m_Derivatives);
        ReleaseTexture(ref m_Turbulence);
        m_ResourcesReady = false;
    }

    private static void ReleaseTexture(ref RenderTexture texture)
    {
        if (texture == null)
        {
            return;
        }

        texture.Release();

        if (Application.isPlaying)
        {
            Destroy(texture);
        }
        else
        {
            DestroyImmediate(texture);
        }

        texture = null;
    }
}

using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

/// <summary>
/// カジノ惑星の海（FFT版）が使う「不透明＋スカイボックス描画後のカラー」と
/// 「線形視点深度」を自前のグローバルテクスチャとして公開する Renderer Feature。
///
/// このプロジェクトでは URP 標準の _CameraOpaqueTexture / _CameraDepthTexture が
/// カスタムシェーダーへ届かないため（実測確定・原因未解明）、KawaseBlurRenderFeature と
/// 同じ「永続 RTHandle を ImportTexture して SetRenderFunc 内で SetGlobalTexture」方式で配布する。
/// </summary>
public class CasinoPlanetSeaCaptureFeature : ScriptableRendererFeature
{
    /// <summary>公開するグローバルテクスチャ名（カラー）。</summary>
    public const string OpaqueColorTextureName = "_CasinoSeaOpaqueColor";

    /// <summary>公開するグローバルテクスチャ名（線形視点深度[m]・R32_SFloat）。</summary>
    public const string OpaqueDepthTextureName = "_CasinoSeaOpaqueDepth";

    /// <summary>公開するグローバルベクトル名。(width, height, 1/width, 1/height)。</summary>
    public const string CaptureParamsName = "_CasinoSeaCaptureParams";

    /// <summary>公開するグローバル float 名。キャプチャ成立時のみ 1。</summary>
    public const string CaptureValidName = "_CasinoSeaCaptureValid";

    [System.Serializable]
    public class CaptureSettings
    {
        [Tooltip("不透明とスカイボックスを描いた直後。透明より前でなければならない")]
        public RenderPassEvent renderPassEvent = RenderPassEvent.AfterRenderingSkybox;

        [Tooltip("Hidden/SpaceCasino/CasinoPlanetSeaCapture を割り当てる")]
        public Material captureMaterial;

        [Tooltip("0 で等倍。1 で半分、2 で 1/4。GPU 負荷を下げたいときだけ上げる")]
        [Range(0, 2)]
        public int downsample;

        [Tooltip("利用者（海）が居なくてもキャプチャを走らせる。検証用")]
        public bool runWithoutRequester;
    }

    public CaptureSettings settings = new CaptureSettings();

    private CasinoPlanetSeaCapturePass m_CapturePass;

    // キャプチャを必要としているオブジェクト（＝海）の数。
    // 0 の間はパス発行を丸ごとスキップして GPU 負荷を節約する
    private static int s_ActiveRequesterCount;

    public static void AddRequester()
    {
        s_ActiveRequesterCount++;
    }

    public static void RemoveRequester()
    {
        s_ActiveRequesterCount = Mathf.Max(0, s_ActiveRequesterCount - 1);
    }

    public static bool HasActiveRequester => s_ActiveRequesterCount > 0;

    // Enter Play Mode Options（ドメインリロード無効）でも参照カウントが残留しないよう、
    // Play 開始時に必ずリセットする
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStaticState()
    {
        s_ActiveRequesterCount = 0;
        Shader.SetGlobalFloat(CaptureValidName, 0f);
    }

    public override void Create()
    {
        if (settings.captureMaterial == null)
        {
            return;
        }

        m_CapturePass = new CasinoPlanetSeaCapturePass(settings);
    }

    public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
    {
        if (m_CapturePass == null)
        {
            return;
        }

        if (!settings.runWithoutRequester && !HasActiveRequester)
        {
            // 海が居ない間は前フレームの値が残らないよう無効を明示する
            Shader.SetGlobalFloat(CaptureValidName, 0f);
            return;
        }

        // ゲーム画面と Scene ビューで実行する。Scene ビューを外すと、そこでは深度も
        // 不透明カラーも取れずシェーダーがフォールバック（屈折なしの単色）で描かれ、
        // 実際のゲーム画面とまったく違う見た目になってマテリアル調整ができない
        var cameraType = renderingData.cameraData.cameraType;
        if (cameraType != CameraType.Game && cameraType != CameraType.SceneView)
        {
            return;
        }

        // Base カメラのみ。Overlay（UI カメラ等）でも走らせると、カメラスタックの最後に
        // 実行された UI カメラの内容でキャプチャが上書きされ、海の屈折と SSR が壊れる
        if (renderingData.cameraData.renderType != CameraRenderType.Base)
        {
            return;
        }

        renderer.EnqueuePass(m_CapturePass);
    }

    protected override void Dispose(bool disposing)
    {
        m_CapturePass?.Dispose();
        m_CapturePass = null;
        Shader.SetGlobalFloat(CaptureValidName, 0f);
    }

    private class CasinoPlanetSeaCapturePass : ScriptableRenderPass
    {
        private const int ColorPassIndex = 0;
        private const int DepthPassIndex = 1;

        private readonly CaptureSettings m_Settings;
        private readonly int m_ColorTextureId;
        private readonly int m_DepthTextureId;
        private readonly int m_CaptureParamsId;
        private readonly int m_CaptureValidId;

        private RTHandle m_ColorHandle;
        private RTHandle m_DepthHandle;

        public CasinoPlanetSeaCapturePass(CaptureSettings settings)
        {
            m_Settings = settings;
            renderPassEvent = settings.renderPassEvent;

            m_ColorTextureId = Shader.PropertyToID(OpaqueColorTextureName);
            m_DepthTextureId = Shader.PropertyToID(OpaqueDepthTextureName);
            m_CaptureParamsId = Shader.PropertyToID(CaptureParamsName);
            m_CaptureValidId = Shader.PropertyToID(CaptureValidName);
        }

        public void Dispose()
        {
            m_ColorHandle?.Release();
            m_ColorHandle = null;
            m_DepthHandle?.Release();
            m_DepthHandle = null;
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            var resourceData = frameData.Get<UniversalResourceData>();
            var cameraData = frameData.Get<UniversalCameraData>();

            var sourceColor = resourceData.activeColorTexture;
            var sourceDepth = resourceData.cameraDepthTexture;

            // 深度コピーが無効な構成では成立しない。海側がフォールバックできるようフラグを落とす
            if (!sourceColor.IsValid() || !sourceDepth.IsValid() || m_Settings.captureMaterial == null)
            {
                Shader.SetGlobalFloat(m_CaptureValidId, 0f);
                return;
            }

            var descriptor = cameraData.cameraTargetDescriptor;
            var width = Mathf.Max(1, descriptor.width >> m_Settings.downsample);
            var height = Mathf.Max(1, descriptor.height >> m_Settings.downsample);

            var colorDescriptor = descriptor;
            colorDescriptor.width = width;
            colorDescriptor.height = height;
            colorDescriptor.depthBufferBits = 0;
            colorDescriptor.msaaSamples = 1;
            colorDescriptor.useMipMap = false;
            colorDescriptor.autoGenerateMips = false;

            var depthDescriptor = colorDescriptor;
            depthDescriptor.graphicsFormat = GraphicsFormat.R32_SFloat;

            RenderingUtils.ReAllocateHandleIfNeeded(
                ref m_ColorHandle,
                colorDescriptor,
                FilterMode.Bilinear,
                TextureWrapMode.Clamp,
                name: OpaqueColorTextureName);
            RenderingUtils.ReAllocateHandleIfNeeded(
                ref m_DepthHandle,
                depthDescriptor,
                FilterMode.Point,
                TextureWrapMode.Clamp,
                name: OpaqueDepthTextureName);

            var colorTarget = renderGraph.ImportTexture(m_ColorHandle);
            var depthTarget = renderGraph.ImportTexture(m_DepthHandle);

            AddCapturePass(
                renderGraph,
                "CasinoSea Capture Color",
                sourceColor,
                colorTarget,
                ColorPassIndex);
            AddCapturePass(
                renderGraph,
                "CasinoSea Capture Depth",
                sourceDepth,
                depthTarget,
                DepthPassIndex);

            // Render Graph の管理外（カメラスタック全体・次フレーム含む）へ強制登録する。
            // SetGlobalTextureAfterPass はグラフ終了時に解除されるので使ってはいけない
            using (var builder = renderGraph.AddRasterRenderPass<PublishPassData>(
                "CasinoSea Capture Publish",
                out var passData))
            {
                passData.colorTextureId = m_ColorTextureId;
                passData.depthTextureId = m_DepthTextureId;
                passData.captureParamsId = m_CaptureParamsId;
                passData.captureValidId = m_CaptureValidId;
                passData.colorHandle = m_ColorHandle;
                passData.depthHandle = m_DepthHandle;
                passData.captureParams = new Vector4(width, height, 1f / width, 1f / height);

                builder.UseTexture(colorTarget, AccessFlags.Read);
                builder.UseTexture(depthTarget, AccessFlags.Read);
                builder.AllowPassCulling(false);

                builder.SetRenderFunc((PublishPassData data, RasterGraphContext context) =>
                {
                    Shader.SetGlobalTexture(data.colorTextureId, data.colorHandle);
                    Shader.SetGlobalTexture(data.depthTextureId, data.depthHandle);
                    Shader.SetGlobalVector(data.captureParamsId, data.captureParams);
                    Shader.SetGlobalFloat(data.captureValidId, 1f);
                });
            }
        }

        private void AddCapturePass(
            RenderGraph renderGraph,
            string passName,
            TextureHandle source,
            TextureHandle destination,
            int shaderPass)
        {
            using (var builder = renderGraph.AddRasterRenderPass<CapturePassData>(passName, out var passData))
            {
                passData.material = m_Settings.captureMaterial;
                passData.source = source;
                passData.shaderPass = shaderPass;

                builder.UseTexture(source, AccessFlags.Read);
                builder.SetRenderAttachment(destination, 0, AccessFlags.Write);
                builder.AllowPassCulling(false);

                builder.SetRenderFunc((CapturePassData data, RasterGraphContext context) =>
                {
                    Blitter.BlitTexture(
                        context.cmd,
                        data.source,
                        new Vector4(1f, 1f, 0f, 0f),
                        data.material,
                        data.shaderPass);
                });
            }
        }

        private class CapturePassData
        {
            public Material material;
            public TextureHandle source;
            public int shaderPass;
        }

        private class PublishPassData
        {
            public int colorTextureId;
            public int depthTextureId;
            public int captureParamsId;
            public int captureValidId;
            public RTHandle colorHandle;
            public RTHandle depthHandle;
            public Vector4 captureParams;
        }
    }
}

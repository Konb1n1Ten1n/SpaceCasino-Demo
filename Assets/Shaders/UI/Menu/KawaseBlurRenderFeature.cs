using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.Rendering.RenderGraphModule;

public class KawaseBlurRenderFeature : ScriptableRendererFeature
{
    [System.Serializable]
    public class BlurSettings
    {
        public RenderPassEvent renderPassEvent = RenderPassEvent.AfterRenderingTransparents;
        public Material blurMaterial;
        [Range(1, 4)] public int downsample = 2;
        [Range(1, 8)] public int iterations = 3;
        [Range(0.5f, 5.0f)] public float blurOffset = 1.0f;
        public string globalTextureName = "_GlobalUIBlurTexture";
    }

    public BlurSettings settings = new BlurSettings();
    private KawaseBlurPass blurPass;

    // ブラー背景を使用するUI（GlobalBlurRequester）が有効な数。
    // 0の間はブラーパスの発行を丸ごとスキップしてGPU負荷を節約する
    static int s_ActiveRequesterCount;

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
    // Play開始時に必ずリセットする（各RequesterのOnEnableはこの後に実行される）
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStaticState()
    {
        s_ActiveRequesterCount = 0;
    }

    public override void Create()
    {
        if (settings.blurMaterial == null) return;
        blurPass = new KawaseBlurPass(settings);
    }

    public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
    {
        if (blurPass == null) return;

        // ブラーを使うUIが1つも表示されていない間はパス発行自体をスキップする
        if (!HasActiveRequester) return;

        // プレビューカメラ等は除外し、ゲーム画面のメインカメラのみ実行
        if (renderingData.cameraData.cameraType == CameraType.Game)
        {
            renderer.EnqueuePass(blurPass);
        }
    }

    protected override void Dispose(bool disposing)
    {
        blurPass?.Dispose();
    }

    class KawaseBlurPass : ScriptableRenderPass
    {
        private BlurSettings settings;
        private static readonly int offsetId = Shader.PropertyToID("_Offset");
        private int globalTextureId;
        private RTHandle persistentBlurTexture;

        public KawaseBlurPass(BlurSettings settings)
        {
            this.settings = settings;
            this.renderPassEvent = settings.renderPassEvent;
            this.globalTextureId = Shader.PropertyToID(settings.globalTextureName);
        }

        public void Dispose()
        {
            persistentBlurTexture?.Release();
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            var resourceData = frameData.Get<UniversalResourceData>();
            var cameraData = frameData.Get<UniversalCameraData>();

            TextureHandle srcHandle = resourceData.activeColorTexture;
            if (!srcHandle.IsValid() || settings.blurMaterial == null) return;

            RenderTextureDescriptor desc = cameraData.cameraTargetDescriptor;
            desc.depthBufferBits = 0;
            desc.width = Mathf.Max(1, desc.width >> settings.downsample);
            desc.height = Mathf.Max(1, desc.height >> settings.downsample);

            RenderingUtils.ReAllocateHandleIfNeeded(ref persistentBlurTexture, desc, FilterMode.Bilinear, TextureWrapMode.Clamp, name: "_PersistentBlurTex");

            TextureHandle tex0 = UniversalRenderer.CreateRenderGraphTexture(renderGraph, desc, "KawaseBlur_Temp0", false);
            TextureHandle tex1 = UniversalRenderer.CreateRenderGraphTexture(renderGraph, desc, "KawaseBlur_Temp1", false);
            TextureHandle destination = renderGraph.ImportTexture(persistentBlurTexture);

            TextureHandle currentSrc = srcHandle;
            TextureHandle currentDst = tex0;

            // 1. ダウンサンプリング
            AddBlitPass(renderGraph, "Kawase Downsample", settings.blurMaterial, 0, currentSrc, currentDst, 0.0f);
            currentSrc = tex0;
            currentDst = tex1;

            // 2. ブラー反復
            for (int i = 0; i < settings.iterations; i++)
            {
                bool isLast = (i == settings.iterations - 1);
                TextureHandle target = isLast ? destination : currentDst;
                float offset = (i + 0.5f) * settings.blurOffset;

                AddBlitPass(renderGraph, $"Kawase Blur Iteration {i}", settings.blurMaterial, 1, currentSrc, target, offset);

                var temp = currentSrc;
                currentSrc = target;
                currentDst = temp;
            }

            // 3. 【修正ポイント】カメラスタックを越えてテクスチャを固定するパス
            using (var builder = renderGraph.AddRasterRenderPass<PassData>("Global Texture Binding", out var passData))
            {
                passData.globalTexId = globalTextureId;
                passData.persistentRT = persistentBlurTexture;

                builder.UseTexture(destination, AccessFlags.Read);
                builder.AllowPassCulling(false);

                builder.SetRenderFunc((PassData data, RasterGraphContext context) =>
                {
                    // Render Graphの管理外（カメラスタック全体）にテクスチャを強制登録する
                    Shader.SetGlobalTexture(data.globalTexId, data.persistentRT);
                });
            }
        }

        private void AddBlitPass(RenderGraph renderGraph, string passName, Material mat, int passIndex, TextureHandle src, TextureHandle dst, float offset)
        {
            using (var builder = renderGraph.AddRasterRenderPass<PassData>(passName, out var passData))
            {
                passData.material = mat;
                passData.source = src;
                passData.offset = offset;
                passData.shaderPass = passIndex;

                builder.UseTexture(src, AccessFlags.Read);
                builder.SetRenderAttachment(dst, 0, AccessFlags.Write);

                builder.SetRenderFunc((PassData data, RasterGraphContext context) =>
                {
                    data.material.SetFloat(offsetId, data.offset);
                    Blitter.BlitTexture(context.cmd, data.source, new Vector4(1, 1, 0, 0), data.material, data.shaderPass);
                });
            }
        }

        private class PassData
        {
            public Material material;
            public TextureHandle source;
            public float offset;
            public int shaderPass;
            public int globalTexId;
            public RTHandle persistentRT;
        }
    }
}

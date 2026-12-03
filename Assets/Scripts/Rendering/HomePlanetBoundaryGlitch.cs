using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.Rendering.Universal.Internal;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using SpaceCasino.PlanetEnvironment.HomePlanet;

namespace SpaceCasino.Rendering
{
    public sealed class HomePlanetBoundaryGlitch : ScriptableRendererFeature
    {
        [SerializeField] Material _material;
        static Camera s_PlayerCamera;
        static float s_Intensity;
        static int s_StateFrame;
        GlitchPass _pass;
        Material _runtimeMaterial;
        static Camera s_AreaCamera;
        static HomePlanetActivityArea s_Area;
        static int s_AreaFrame;
        AreaPass _areaPass;
        CopyDepthPass _areaDepthCopyPass;
        CopyDepthPass _areaResolvedDepthCopyPass;

        public static void SetArea(Camera camera, HomePlanetActivityArea area)
        {
            s_AreaCamera = camera;
            s_Area = area;
            s_AreaFrame = Time.frameCount;
        }

        public static void SetState(Camera playerCamera, float intensity)
        {
            s_PlayerCamera = playerCamera;
            s_Intensity = Mathf.Clamp01(intensity);
            s_StateFrame = Time.frameCount;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetState()
        {
            s_PlayerCamera = null; s_Intensity = 0f; s_StateFrame = -1;
            s_AreaCamera = null; s_Area = null; s_AreaFrame = -1;
        }

        public override void Create()
        {
            _areaDepthCopyPass?.Dispose();
            _areaResolvedDepthCopyPass?.Dispose();
            _areaDepthCopyPass = null;
            _areaResolvedDepthCopyPass = null;
            var rendererResources = GraphicsSettings.GetRenderPipelineSettings<UniversalRendererResources>();
            if (rendererResources != null && rendererResources.copyDepthPS != null)
            {
                _areaDepthCopyPass = new CopyDepthPass(RenderPassEvent.BeforeRenderingPostProcessing,
                    rendererResources.copyDepthPS, customPassName: "ホーム惑星未解放範囲の深度コピー");
                _areaResolvedDepthCopyPass = new CopyDepthPass(RenderPassEvent.BeforeRenderingPostProcessing,
                    rendererResources.copyDepthPS, copyResolvedDepth: true,
                    customPassName: "ホーム惑星未解放範囲の解決済み深度コピー");
            }

            _pass = new GlitchPass { renderPassEvent = RenderPassEvent.AfterRenderingPostProcessing };
            _areaPass = new AreaPass(_areaDepthCopyPass, _areaResolvedDepthCopyPass)
                { renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing };
        }

        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
        {
            var data = renderingData.cameraData;
            if (!Application.isPlaying || data.cameraType != CameraType.Game) return;
            if (_material == null) _material = Resources.Load<Material>("HomePlanetBoundaryGlitch");
            if (_material == null) return;
            if (_runtimeMaterial == null) _runtimeMaterial = new Material(_material);
            var effects = ScreenEffectsController.Active;
            bool fog = effects != null && effects.Profile != null && effects.Profile.Fog;

            // ベースカメラの3D映像だけを減光する。後続の手元・HUDカメラには適用しない。
            if (data.camera == s_AreaCamera && s_AreaFrame == Time.frameCount
                && s_Area != null && s_Area.IsReady && !s_Area.Bounds.IsUnlimited
                && (s_Area.Profile.LockedAreaDarkness > 0f ||
                    (ScreenEffectsController.Active != null && ScreenEffectsController.Active.Profile != null && ScreenEffectsController.Active.Profile.Fog)))
            {
                var bounds = s_Area.Bounds;
                _runtimeMaterial.SetVector("_ActivityOrigin", new Vector4(bounds.Origin.x, bounds.Origin.y, bounds.Origin.z, bounds.Radius));
                _runtimeMaterial.SetVector("_ActivityCenter", new Vector4(bounds.CenterDirection.x, bounds.CenterDirection.y, bounds.CenterDirection.z,
                    (fog ? Mathf.Max(bounds.Distance, effects.FogBoundaryDistance) : bounds.Distance) / bounds.Radius));
                _runtimeMaterial.SetVector("_ActivityAppearance", new Vector4(s_Area.Profile.LockedAreaDarkness,
                    Mathf.Max(.01f, s_Area.Profile.LockedAreaFeather), 0f, 0f));
                _runtimeMaterial.SetVector("_ActivityFog", fog ? new Vector4(1, effects.Profile.FogDistance, effects.Profile.FogOpacity * effects.FogWeight, 0) : Vector4.zero);
                if (fog) _runtimeMaterial.SetColor("_ActivityFogColor", effects.Profile.FogColor.linear);
                _areaPass.Material = _runtimeMaterial;
                _areaPass.requiresIntermediateTexture = true;
                renderer.EnqueuePass(_areaPass);
            }
            if (!Application.isPlaying || s_Intensity <= 0f || s_StateFrame != Time.frameCount
                || s_PlayerCamera == null || !data.resolveFinalTarget || data.cameraType != CameraType.Game) return;
            bool playerStack = data.camera == s_PlayerCamera;
            if (!playerStack && s_PlayerCamera.TryGetComponent<UniversalAdditionalCameraData>(out var cameraData))
                playerStack = cameraData.cameraStack != null && cameraData.cameraStack.Contains(data.camera);
            if (!playerStack) return;
            if (_material == null) _material = Resources.Load<Material>("HomePlanetBoundaryGlitch");
            if (_material == null) return;
            if (_runtimeMaterial == null) _runtimeMaterial = new Material(_material);
            _runtimeMaterial.SetFloat("_BoundaryIntensity", s_Intensity);
            _pass.Material = _runtimeMaterial;
            _pass.requiresIntermediateTexture = true;
            renderer.EnqueuePass(_pass);
        }

        protected override void Dispose(bool disposing)
        {
            _areaDepthCopyPass?.Dispose();
            _areaResolvedDepthCopyPass?.Dispose();
            _areaDepthCopyPass = null;
            _areaResolvedDepthCopyPass = null;
            CoreUtils.Destroy(_runtimeMaterial);
        }

        sealed class AreaPass : ScriptableRenderPass
        {
            readonly CopyDepthPass _depthCopyPass;
            readonly CopyDepthPass _resolvedDepthCopyPass;
            public Material Material;
            sealed class PassData { public TextureHandle Source, Depth; public Material Material; }

            public AreaPass(CopyDepthPass depthCopyPass, CopyDepthPass resolvedDepthCopyPass)
            {
                _depthCopyPass = depthCopyPass;
                _resolvedDepthCopyPass = resolvedDepthCopyPass;
            }

            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
            {
                var resources = frameData.Get<UniversalResourceData>();
                var source = resources.activeColorTexture;
                var activeDepth = resources.activeDepthTexture;
                if (Material == null || !source.IsValid() || !activeDepth.IsValid()
                    || resources.isActiveTargetBackBuffer) return;

                var depthDescriptor = graph.GetTextureDesc(activeDepth);
                // bindTextureMS が無効な MSAA 深度は既に解決済みなので、通常のサンプルとしてコピーする。
                var depthCopyPass = depthDescriptor.bindTextureMS ? _depthCopyPass : _resolvedDepthCopyPass;
                if (depthCopyPass == null) return;

                depthDescriptor.name = "未解放範囲の減光用深度";
                depthDescriptor.format = GraphicsFormat.R32_SFloat;
                depthDescriptor.msaaSamples = MSAASamples.None;
                depthDescriptor.bindTextureMS = false;
                depthDescriptor.isShadowMap = false;
                depthDescriptor.memoryless = RenderTextureMemoryless.None;
                depthDescriptor.clearBuffer = false;
                var depth = graph.CreateTexture(depthDescriptor);
                depthCopyPass.Render(graph, frameData, depth, activeDepth, bindAsCameraDepth: false,
                    passName: "ホーム惑星未解放範囲の深度コピー");

                var descriptor = graph.GetTextureDesc(source);
                descriptor.name = "未解放範囲の減光結果";
                descriptor.clearBuffer = false;
                descriptor.depthBufferBits = DepthBits.None;
                var destination = graph.CreateTexture(descriptor);
                using (var builder = graph.AddRasterRenderPass<PassData>("ホーム惑星未解放範囲", out var pass))
                {
                    pass.Source = source; pass.Depth = depth; pass.Material = Material;
                    builder.UseTexture(source, AccessFlags.Read);
                    builder.UseTexture(depth, AccessFlags.Read);
                    builder.SetRenderAttachment(destination, 0, AccessFlags.Write);
                    builder.AllowGlobalStateModification(true);
                    builder.SetRenderFunc((PassData data, RasterGraphContext context) =>
                    {
                        context.cmd.SetGlobalTexture("_ActivityDepthTexture", data.Depth);
                        Blitter.BlitTexture(context.cmd, data.Source, new Vector4(1f, 1f, 0f, 0f), data.Material, 1);
                    });
                }
                // スタック後続カメラはベースカメラの既存アタッチメントを引き継ぐ。
                // 新しいハンドルへの差し替えだけでは後続カメラで減光結果が失われる。
                graph.AddBlitPass(destination, source, Vector2.one, Vector2.zero, passName: "未解放範囲をカメラスタックへ反映");
            }
        }

        sealed class GlitchPass : ScriptableRenderPass
        {
            public Material Material;
            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
            {
                var resources = frameData.Get<UniversalResourceData>();
                var source = resources.activeColorTexture;
                if (!source.IsValid() || resources.isActiveTargetBackBuffer) return;
                var descriptor = graph.GetTextureDesc(source);
                descriptor.name = "ホーム惑星境界の合成結果";
                descriptor.clearBuffer = false;
                descriptor.depthBufferBits = DepthBits.None;
                var destination = graph.CreateTexture(descriptor);
                graph.AddBlitPass(new RenderGraphUtils.BlitMaterialParameters(source, destination, Material, 0),
                    passName: "ホーム惑星境界グリッチ");
                resources.cameraColor = destination;
            }
        }
    }
}

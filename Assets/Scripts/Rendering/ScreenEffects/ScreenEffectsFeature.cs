using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.Rendering.Universal.Internal;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;

namespace SpaceCasino.Rendering
{
    public sealed class ScreenEffectsFeature : ScriptableRendererFeature
    {
        public Shader CompositeShader;
        public Shader RimShader;
        ScreenEffectsRimPass _rim;
        Material _material;
        EffectPass _pass;
        CopyDepthPass _depth, _resolved;
        public int VisibleRimCount => _rim?.VisibleCount ?? 0;
        public override void Create()
        {
            _rim?.Dispose(); _rim = new ScreenEffectsRimPass(RimShader);
            _depth?.Dispose(); _resolved?.Dispose();
            var r = GraphicsSettings.GetRenderPipelineSettings<UniversalRendererResources>();
            if (r == null || r.copyDepthPS == null) return;
            _depth = new CopyDepthPass(RenderPassEvent.BeforeRenderingPostProcessing, r.copyDepthPS);
            _resolved = new CopyDepthPass(RenderPassEvent.BeforeRenderingPostProcessing, r.copyDepthPS, copyResolvedDepth: true);
            _pass = new EffectPass(_depth, _resolved) { renderPassEvent = (RenderPassEvent)((int)RenderPassEvent.BeforeRenderingPostProcessing + 1) };
        }
        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData data)
        {
            var active = ScreenEffectsController.Active;
            if (active != null && data.cameraData.postProcessEnabled)
                active.ApplyLensDirt(data.cameraData.camera, VolumeManager.instance.stack.GetComponent<Bloom>());
            if (_pass == null || active == null || !active.Applies(data.cameraData.camera) || CompositeShader == null) return;
            if (_material == null) _material = CoreUtils.CreateEngineMaterial(CompositeShader);
            var p = active.Profile;
            if (p.Rim) renderer.EnqueuePass(_rim);
            var bloom = VolumeManager.instance.stack.GetComponent<Bloom>();
            // Dirtの描画はURPに任せるが、既存の深度・法線供給は比較中も維持する。
            bool dirtActive = p.Dirt && p.DirtTexture != null && p.DirtIntensity > 0 && active.DirtWeight > 0 &&
                bloom != null && bloom.IsActive();
            if (!p.Chromatic && !(p.DepthOfField && active.FocusEnd > 0) &&
                !dirtActive && !p.OverrideAo) return;
            _material.SetVector("_ScreenLens", new Vector4(p.Chromatic ? p.ChromaticPixels : 0,
                p.DepthOfField && active.FocusEnd > 0 ? p.BlurPixels : 0, active.FocusEnd, p.FocusFade));
            _pass.Material = _material;
            _pass.requiresIntermediateTexture = true;
            renderer.EnqueuePass(_pass);
        }
        protected override void Dispose(bool disposing)
        {
            _depth?.Dispose(); _resolved?.Dispose(); CoreUtils.Destroy(_material);
            _rim?.Dispose();
        }
        sealed class EffectPass : ScriptableRenderPass
        {
            readonly CopyDepthPass _depth, _resolved;
            public Material Material;
            public EffectPass(CopyDepthPass depth, CopyDepthPass resolved)
            {
                _depth = depth; _resolved = resolved;
                // SSAOを切っても、水面などが使う深度・法線の供給を維持する。
                ConfigureInput(ScriptableRenderPassInput.Depth | ScriptableRenderPassInput.Normal);
            }
            sealed class Data { public TextureHandle Color, Depth; public Material Material; }
            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
            {
                var resources = frameData.Get<UniversalResourceData>();
                var source = resources.activeColorTexture;
                var activeDepth = resources.activeDepthTexture;
                if (!source.IsValid() || !activeDepth.IsValid() || resources.isActiveTargetBackBuffer) return;
                var desc = graph.GetTextureDesc(activeDepth);
                var copy = desc.bindTextureMS ? _depth : _resolved;
                desc.name = "画面効果比較の深度"; desc.format = GraphicsFormat.R32_SFloat;
                desc.msaaSamples = MSAASamples.None; desc.bindTextureMS = false;
                desc.isShadowMap = false; desc.memoryless = RenderTextureMemoryless.None; desc.clearBuffer = false;
                var depth = graph.CreateTexture(desc);
                copy.Render(graph, frameData, depth, activeDepth, bindAsCameraDepth: false);
                var colorDesc = graph.GetTextureDesc(source);
                colorDesc.name = "画面効果比較の結果"; colorDesc.depthBufferBits = DepthBits.None; colorDesc.clearBuffer = false;
                var result = graph.CreateTexture(colorDesc);
                using (var builder = graph.AddRasterRenderPass<Data>("画面効果比較", out var pass))
                {
                    pass.Color = source; pass.Depth = depth; pass.Material = Material;
                    builder.UseTexture(source); builder.UseTexture(depth);
                    builder.SetRenderAttachment(result, 0); builder.AllowGlobalStateModification(true);
                    builder.SetRenderFunc((Data d, RasterGraphContext c) =>
                    {
                        c.cmd.SetGlobalTexture("_ScreenEffectsDepth", d.Depth);
                        Blitter.BlitTexture(c.cmd, d.Color, new Vector4(1, 1, 0, 0), d.Material, 0);
                    });
                }
                graph.AddBlitPass(result, source, Vector2.one, Vector2.zero, passName: "画面効果をスタックへ反映");
            }
        }
    }
}

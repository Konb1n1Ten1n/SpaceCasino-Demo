using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.Rendering.RenderGraphModule;
using SpaceCasino.PlanetEnvironment;

namespace SpaceCasino.Rendering
{
    // 既存の共通ライティングを使わないNPCと建築物だけを同じHLSLで補う。
    sealed class ScreenEffectsRimPass : ScriptableRenderPass
    {
        readonly List<ScreenEffectsGeometry> _items = new();
        readonly List<ScreenEffectsGeometry> _candidates = new();
        readonly List<ScreenEffectsGeometry> _visible = new();
        readonly Plane[] _frustumPlanes = new Plane[6];
        readonly Dictionary<Material, Material> _materials = new();
        double _nextScan;
        Shader _shader;
        public int VisibleCount { get; private set; }
        public ScreenEffectsRimPass(Shader shader)
        { _shader = shader; renderPassEvent = RenderPassEvent.AfterRenderingOpaques; }
        public void Dispose()
        { foreach (var material in _materials.Values) CoreUtils.Destroy(material); _materials.Clear(); _items.Clear(); _candidates.Clear(); _visible.Clear(); VisibleCount = 0; }
        Material RimMaterial(Material source)
        {
            if (source == null || source.shader == null) return null;
            if (_materials.TryGetValue(source, out var found)) return found;
            string name = source.shader.name;
            bool excluded = source.renderQueue > 2500 || source.HasProperty("_RimIntensity") ||
                name.Contains("Water") || name.Contains("Sea") || name.Contains("Terrain") ||
                source.IsKeywordEnabled("_VEGETATION_VAT");
#if UNITY_EDITOR
            string path = UnityEditor.AssetDatabase.GetAssetPath(source.shader);
            if (System.IO.File.Exists(path))
            {
                string code = System.IO.File.ReadAllText(path);
                excluded |= code.Contains("PlanetObjectLighting.hlsl") || code.Contains("FresnelNode") || code.Contains("ScreenEffectsRim.hlsl");
            }
#endif
            Material material = null;
            if (!excluded)
            {
                material = CoreUtils.CreateEngineMaterial(_shader);
                material.SetColor("_BaseColor", source.HasProperty("_BaseColor") ? source.GetColor("_BaseColor") :
                    source.HasProperty("_Color") ? source.GetColor("_Color") : Color.white);
                string map = source.HasProperty("_BaseMap") ? "_BaseMap" : source.HasProperty("_MainTex") ? "_MainTex" : null;
                if (map != null)
                {
                    material.SetTexture("_BaseMap", source.GetTexture(map));
                    material.SetTextureScale("_BaseMap", source.GetTextureScale(map));
                    material.SetTextureOffset("_BaseMap", source.GetTextureOffset(map));
                }
                material.SetFloat("_Cutoff", source.IsKeywordEnabled("_ALPHATEST_ON") && source.HasProperty("_Cutoff") ? source.GetFloat("_Cutoff") : 0);
            }
            _materials[source] = material;
            return material;
        }
        void Scan(Camera camera)
        {
            if (Time.unscaledTimeAsDouble < _nextScan) return;
            _nextScan = Time.unscaledTimeAsDouble + .5;
            _items.Clear(); _candidates.Clear();
            foreach (var renderer in Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
            {
                if (!renderer.enabled || renderer is ParticleSystemRenderer || renderer.GetComponentInParent<Canvas>() != null ||
                    (camera.cullingMask & (1 << renderer.gameObject.layer)) == 0) continue;
                if (renderer.GetComponentInParent<SpaceCasino.NPC.NPCBrain>() == null && renderer.GetComponentInParent<BuildObjectCtrl>() == null) continue;
                Mesh mesh = null;
                if (renderer is SkinnedMeshRenderer skin) mesh = skin.sharedMesh;
                else if (renderer.TryGetComponent<MeshFilter>(out var filter)) mesh = filter.sharedMesh;
                if (mesh == null) continue;
                var materials = renderer.sharedMaterials;
                for (int sub = 0; sub < Mathf.Min(mesh.subMeshCount, materials.Length); sub++)
                    _items.Add(new ScreenEffectsGeometry(mesh, sub, materials[sub], renderer.localToWorldMatrix, renderer.GetInstanceID(), renderer));
            }
            foreach (var brg in Object.FindObjectsByType<BuildObjectBrgRenderer>(FindObjectsSortMode.None))
                if (brg.isActiveAndEnabled) brg.CollectRimGeometry(_items);
            // 未対応材質の判定と一時マテリアル作成は描画コールの外で行う。
            foreach (var item in _items)
                if (RimMaterial(item.Material) != null) _candidates.Add(item);
            _items.Clear();
        }
        static Bounds WorldBounds(Bounds bounds, Matrix4x4 matrix)
        {
            Vector3 e = bounds.extents;
            Vector3 x = matrix.MultiplyVector(new Vector3(e.x, 0, 0));
            Vector3 y = matrix.MultiplyVector(new Vector3(0, e.y, 0));
            Vector3 z = matrix.MultiplyVector(new Vector3(0, 0, e.z));
            return new Bounds(matrix.MultiplyPoint3x4(bounds.center), new Vector3(
                Mathf.Abs(x.x) + Mathf.Abs(y.x) + Mathf.Abs(z.x),
                Mathf.Abs(x.y) + Mathf.Abs(y.y) + Mathf.Abs(z.y),
                Mathf.Abs(x.z) + Mathf.Abs(y.z) + Mathf.Abs(z.z)) * 2);
        }
        sealed class Data { public TextureHandle Color, Depth; public ScreenEffectsRimPass Owner; public List<ScreenEffectsGeometry> Items; }
        public override void RecordRenderGraph(RenderGraph graph, ContextContainer context)
        {
            if (_shader == null) { VisibleCount = 0; return; }
            var camera = context.Get<UniversalCameraData>().camera;
            Scan(camera);
            GeometryUtility.CalculateFrustumPlanes(camera, _frustumPlanes);
            _visible.Clear();
            foreach (var item in _candidates)
            {
                if (item.Mesh == null) continue;
                Bounds bounds;
                if (item.Renderer != null)
                {
                    if (!item.Renderer.enabled || !item.Renderer.gameObject.activeInHierarchy) continue;
                    bounds = item.Renderer.bounds;
                }
                else bounds = WorldBounds(item.Mesh.bounds, item.Matrix);
                if (GeometryUtility.TestPlanesAABB(_frustumPlanes, bounds)) _visible.Add(item);
            }
            VisibleCount = _visible.Count;
            if (VisibleCount == 0) return;
            var resources = context.Get<UniversalResourceData>();
            using var builder = graph.AddUnsafePass<Data>("NPC・建築物の比較輪郭光", out var data);
            data.Color = resources.activeColorTexture; data.Depth = resources.activeDepthTexture;
            // このカメラのRenderGraph実行まではリストを更新しない。毎フレームの配列生成を避ける。
            data.Owner = this; data.Items = _visible;
            builder.UseTexture(data.Color, AccessFlags.ReadWrite); builder.UseTexture(data.Depth, AccessFlags.Read);
            builder.SetRenderFunc((Data d, UnsafeGraphContext c) =>
            {
                var cmd = CommandBufferHelpers.GetNativeCommandBuffer(c.cmd);
                c.cmd.SetRenderTarget(d.Color, d.Depth);
                foreach (var item in d.Items)
                {
                    if (item.Material == null || item.Mesh == null || !d.Owner._materials.TryGetValue(item.Material, out var material) || material == null) continue;
                    if (item.Renderer != null)
                    {
                        if (item.Renderer.enabled && item.Renderer.gameObject.activeInHierarchy)
                            cmd.DrawRenderer(item.Renderer, material, item.SubMesh);
                    }
                    else cmd.DrawMesh(item.Mesh, item.Matrix, material, item.SubMesh);
                }
            });
        }
    }
}

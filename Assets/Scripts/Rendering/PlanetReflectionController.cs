using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using SpaceCasino.PlanetEnvironment;
using SpaceCasino.PlanetEnvironment.HomePlanet;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace SpaceCasino.Rendering
{
    /// <summary>訪問先の景色を局所プローブへ取り込む。同時更新は常に1個まで。</summary>
    [DisallowMultipleComponent]
    public sealed class PlanetReflectionController : MonoBehaviour
    {
        sealed class PlanetState
        {
            public PlanetCtrl Planet;
            public HomePlanetTerrainApplier Terrain;
            public readonly List<ProbeState> Probes = new();
            public int Revision = 1;
            public float RefreshAfter;
            public Action PlacementChanged;
            public Action<int, int> GrowthChanged;
        }

        sealed class ProbeState
        {
            public ReflectionProbe Probe;
            public Vector3 SurfaceDirection;
            public int CapturedRevision;
        }

        static readonly int CaptureFlag = Shader.PropertyToID("_PlanetReflectionCapture");
        static readonly int LocalProbe = Shader.PropertyToID("_PlanetLocalProbe");
        static readonly int LocalProbeValid = Shader.PropertyToID("_PlanetLocalProbeValid");
        static readonly int LocalProbePosition = Shader.PropertyToID("_PlanetLocalProbePosition");
        static readonly int LocalProbeBoxMin = Shader.PropertyToID("_PlanetLocalProbeBoxMin");
        static readonly int LocalProbeBoxMax = Shader.PropertyToID("_PlanetLocalProbeBoxMax");
        static readonly int LocalProbeHdr = Shader.PropertyToID("_PlanetLocalProbeHDR");
        readonly List<PlanetState> _planets = new();
        CancellationTokenSource _lifetime;
        UIcanvasCtrl _ui;
        PlanetState _visited;
        bool _captureFailed;
        public int CompletedCaptures { get; private set; }
        public bool IsCapturing { get; private set; }
        public bool CaptureFailed => _captureFailed;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Register()
        {
            Shader.SetGlobalFloat(CaptureFlag, 0);
            Shader.SetGlobalFloat(LocalProbeValid, 0);
            SceneManager.sceneLoaded -= Install;
            SceneManager.sceneLoaded += Install;
        }

        static void Install(Scene scene, LoadSceneMode mode)
        {
            if (scene.name != "HomeScene") return;
            var root = new GameObject("PlanetReflectionController");
            SceneManager.MoveGameObjectToScene(root, scene);
            root.AddComponent<PlanetReflectionController>();
        }

        void OnEnable()
        {
            _captureFailed = false;
            _lifetime = new CancellationTokenSource();
            RenderPipelineManager.beginCameraRendering += BeginCamera;
            RenderPipelineManager.endCameraRendering += EndCamera;
            RunAsync(_lifetime.Token).Forget();
        }

        void OnDisable()
        {
            _lifetime?.Cancel();
            _lifetime?.Dispose();
            _lifetime = null;
            RenderPipelineManager.beginCameraRendering -= BeginCamera;
            RenderPipelineManager.endCameraRendering -= EndCamera;
            Shader.SetGlobalFloat(CaptureFlag, 0);
            Shader.SetGlobalFloat(LocalProbeValid, 0);
            Shader.SetGlobalTexture(LocalProbe, null);
            foreach (var state in _planets)
            {
                if (state.Planet != null) state.Planet.OnPlacementVisualChanged -= state.PlacementChanged;
                if (state.Terrain != null) state.Terrain.OnGrowthStageChanged -= state.GrowthChanged;
                foreach (var probe in state.Probes)
                    if (probe.Probe != null) Destroy(probe.Probe.gameObject);
            }
            _planets.Clear();
            _visited = null;
            IsCapturing = false;
        }

        void BeginCamera(ScriptableRenderContext context, Camera camera)
        {
            Shader.SetGlobalFloat(CaptureFlag, camera.cameraType == CameraType.Reflection ? 1 : 0);
            Shader.SetGlobalFloat(LocalProbeValid, 0);
            var state = ReadyDestination();
            if (camera.cameraType != CameraType.Game || state == null || IsCapturing) return;
            // この水晶パスの自動選択では局所の景色が届かないため、完成済みプローブを渡す。
            // テクスチャの選択のみで撮影は行わない。未撮影や別惑星の景色は使わない。
            ReflectionProbe nearest = null;
            float distance = float.PositiveInfinity;
            foreach (var item in state.Probes)
            {
                var probe = item.Probe;
                if (item.CapturedRevision == 0 || probe == null || probe.texture == null) continue;
                float candidate = (probe.transform.position - camera.transform.position).sqrMagnitude;
                if (candidate >= distance) continue;
                nearest = probe;
                distance = candidate;
            }
            if (nearest == null) return;
            Vector3 position = nearest.transform.position;
            Shader.SetGlobalTexture(LocalProbe, nearest.texture);
            Shader.SetGlobalVector(LocalProbePosition, new Vector4(position.x, position.y, position.z, 1));
            Shader.SetGlobalVector(LocalProbeBoxMin, nearest.bounds.min);
            Shader.SetGlobalVector(LocalProbeBoxMax, nearest.bounds.max);
            Shader.SetGlobalVector(LocalProbeHdr, nearest.textureHDRDecodeValues);
            Shader.SetGlobalFloat(LocalProbeValid, 1);
        }
        static void EndCamera(ScriptableRenderContext context, Camera camera) => Shader.SetGlobalFloat(CaptureFlag, 0);

        void Bind(PlanetCtrl planet)
        {
            if (planet == null) return;
            var state = new PlanetState { Planet = planet };
            planet.TryGetComponent(out state.Terrain);
            state.PlacementChanged = () => Invalidate(state);
            state.GrowthChanged = (_, _) => Invalidate(state);
            planet.OnPlacementVisualChanged += state.PlacementChanged;
            if (state.Terrain != null) state.Terrain.OnGrowthStageChanged += state.GrowthChanged;
            _planets.Add(state);
        }

        static void Invalidate(PlanetState state)
        {
            state.Revision++;
            // 連続配置と破棄のフレームをまとめ、建築途中の景色を連写しない。
            state.RefreshAfter = Time.unscaledTime + .5f;
        }

        PlanetState ReadyDestination()
        {
            if (_ui == null || SaveManager.Instance == null || !SaveManager.Instance.IsPlaySessionActive
                || UIcanvasCtrl.IsTitleScreenActive || _ui.IsMovingToPlanet || _ui.IsCinematicInputBlocked)
                return null;
            PlanetCtrl planet = _ui.IsAtCasinoPlanet ? _ui.CasinoPlanet : SaveManager.Instance.GetPlanetCtrl();
            foreach (var state in _planets)
            {
                if (state.Planet == null || state.Planet != planet || !planet.IsReady
                    || PlanetDistantView.IsInDistantMode(planet.gameObject)) continue;
                if (state.Terrain != null && (!state.Terrain.IsApplied || !state.Terrain.IsGrowthVisualSettled)) continue;
                return state;
            }
            return null;
        }

        bool HasWork()
        {
            var state = ReadyDestination();
            if (state == null || _captureFailed) return false;
            if (state != _visited || state.Probes.Count == 0) return true;
            if (Time.unscaledTime < state.RefreshAfter) return false;
            foreach (var probe in state.Probes)
                if (probe.CapturedRevision != state.Revision) return true;
            return false;
        }

        async UniTaskVoid RunAsync(CancellationToken ct)
        {
            try
            {
                await UniTask.WaitUntil(() => CameraManager.Instance != null && CameraManager.Instance.UICanvasCtrl != null
                    && SaveManager.Instance != null && SaveManager.Instance.GetPlanetCtrl() != null
                    && CameraManager.Instance.UICanvasCtrl.CasinoPlanet != null, cancellationToken: ct);
                _ui = CameraManager.Instance.UICanvasCtrl;
                Bind(SaveManager.Instance.GetPlanetCtrl());
                Bind(_ui.CasinoPlanet);
                while (!ct.IsCancellationRequested)
                {
                    await UniTask.WaitUntil(HasWork, cancellationToken: ct);
                    var state = ReadyDestination();
                    if (state != _visited) { _visited = state; Invalidate(state); }
                    if (state.Probes.Count == 0) CreateProbes(state);
                    if (Time.unscaledTime < state.RefreshAfter)
                    {
                        await UniTask.Delay(TimeSpan.FromSeconds(.5), ignoreTimeScale: true, cancellationToken: ct);
                        continue;
                    }
                    ProbeState pending = null;
                    float nearest = float.PositiveInfinity;
                    Vector3 eye = Camera.main != null ? Camera.main.transform.position : state.Planet.transform.position;
                    foreach (var item in state.Probes)
                    {
                        if (item.CapturedRevision == state.Revision) continue;
                        float distance = (item.Probe.transform.position - eye).sqrMagnitude;
                        if (distance < nearest) { nearest = distance; pending = item; }
                    }
                    if (pending == null) continue;
                    // 緑化で高さが変わった地表のプローブを埋めたままにしない。
                    if (pending.SurfaceDirection != Vector3.zero)
                        pending.Probe.transform.position = SurfacePosition(state.Planet, pending.SurfaceDirection);
                    if (!state.Planet.IsStaticPlanet)
                        pending.Probe.size = Vector3.one * state.Planet.PlanetRadius * 1.5f;
                    pending.Probe.farClipPlane = Mathf.Max(150f, state.Planet.PlanetRadius * 4f);
                    pending.Probe.enabled = true;
                    int revision = state.Revision;
                    int renderId = pending.Probe.RenderProbe();
                    if (renderId < 0)
                    {
                        _captureFailed = true;
                        Debug.LogWarning("[惑星反射] プローブの更新を開始できませんでした。");
                        continue;
                    }
                    IsCapturing = true;
                    float started = Time.unscaledTime;
                    // 到着先や建築状態が変わっても、完了までは次を発行しない。
                    await UniTask.WaitUntil(() => pending.Probe == null || pending.Probe.IsFinishedRendering(renderId)
                        || Time.unscaledTime - started > 30f, cancellationToken: ct);
                    IsCapturing = false;
                    if (pending.Probe == null) continue;
                    if (!pending.Probe.IsFinishedRendering(renderId))
                    {
                        _captureFailed = true;
                        Debug.LogWarning("[惑星反射] 更新が完了しないため追加の撮影を停止しました。");
                        continue;
                    }
                    pending.CapturedRevision = revision;
                    CompletedCaptures++;
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                IsCapturing = false;
                _captureFailed = true;
                Debug.LogError("[惑星反射] 更新処理を停止しました: " + ex);
            }
        }

        static Vector3 SurfacePosition(PlanetCtrl planet, Vector3 direction)
        {
            Vector3 center = planet.transform.position;
            float radius = planet.PlanetRadius;
            Vector3 origin = center + direction * (radius + 30f);
            // 両惑星の実地形は Default、カジノの歩行面は NpcWalkable にもある。
            // 他惑星や建築物の専用レイヤーを拾わず、最も手前の地表へ合わせる。
            float nearest = float.PositiveInfinity;
            Vector3 surface = default;
            foreach (var hit in Physics.RaycastAll(origin, -direction, 60f,
                         LayerMask.GetMask("Default", "Ground", "NpcWalkable"), QueryTriggerInteraction.Ignore))
            {
                if (!hit.collider.transform.IsChildOf(planet.transform) || hit.distance >= nearest) continue;
                bool placedObject = false;
                for (var parent = hit.collider.transform; parent != null && parent != planet.transform; parent = parent.parent)
                {
                    if (!parent.TryGetComponent<PlacedObjectMarker>(out _)) continue;
                    placedObject = true;
                    break;
                }
                if (placedObject) continue;
                nearest = hit.distance;
                surface = hit.point;
            }
            // 海底や湖底を検出しても、撮影位置を惑星の基準面より内側へ下げない。
            if (!float.IsPositiveInfinity(nearest))
                return center + direction * (Mathf.Max(radius, Vector3.Dot(surface - center, direction)) + 2.5f);
            return center + direction * (radius + 2.5f);
        }

        void CreateProbes(PlanetState state)
        {
            if (!state.Planet.IsStaticPlanet)
            {
                foreach (var direction in new[] { Vector3.up, Vector3.down, Vector3.left, Vector3.right, Vector3.forward, Vector3.back })
                    AddProbe(state, "Home", SurfacePosition(state.Planet, direction),
                        Vector3.one * state.Planet.PlanetRadius * 1.5f, 1, direction);
                return;
            }
            // 卓の配置を動かさず、各エリアの実座標から反射範囲を求める。
            var groups = new Dictionary<string, List<Vector3>>();
            foreach (var light in state.Planet.GetComponentsInChildren<CasinoTableLight>(true))
            {
                string key = light.transform.parent.name.Split('_')[0];
                if (!groups.TryGetValue(key, out var points)) groups[key] = points = new List<Vector3>();
                points.Add(light.transform.parent.position);
            }
            foreach (var group in groups)
            {
                Vector3 center = Vector3.zero;
                var bounds = new Bounds(group.Value[0], Vector3.zero);
                foreach (var point in group.Value) { center += point; bounds.Encapsulate(point); }
                center /= group.Value.Count;
                Vector3 up = (center - state.Planet.transform.position).normalized;
                AddProbe(state, group.Key, center + up * 3f, bounds.size + Vector3.one * 30f, 10, Vector3.zero);
            }
            AddProbe(state, "Hub", SurfacePosition(state.Planet, Vector3.up), Vector3.one * 55f, 2, Vector3.up);
            // 海面の斜め方向と裏側も、最寄りの局所反射範囲に含める。
            foreach (var direction in new[] { Vector3.up, Vector3.down, Vector3.left, Vector3.right, Vector3.forward, Vector3.back })
                AddProbe(state, "Shore", SurfacePosition(state.Planet, direction),
                    Vector3.one * state.Planet.PlanetRadius * 1.6f, 1, direction);
        }

        static void AddProbe(PlanetState state, string area, Vector3 position, Vector3 size, int importance, Vector3 direction)
        {
            var root = new GameObject("Reflection_" + area + "_" + state.Probes.Count);
            root.transform.SetParent(state.Planet.transform, true);
            root.transform.SetPositionAndRotation(position, Quaternion.identity);
            var probe = root.AddComponent<ReflectionProbe>();
            probe.mode = ReflectionProbeMode.Realtime;
            probe.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
            probe.timeSlicingMode = ReflectionProbeTimeSlicingMode.IndividualFaces;
            probe.resolution = 256;
            probe.hdr = true;
            probe.boxProjection = true;
            probe.size = size;
            probe.blendDistance = 5f;
            probe.importance = importance;
            probe.nearClipPlane = .15f;
            probe.farClipPlane = Mathf.Max(150f, state.Planet.PlanetRadius * 4f);
            probe.clearFlags = ReflectionProbeClearFlags.Skybox;
            probe.cullingMask = ~LayerMask.GetMask("UI", "3D_UI", "Front3D_UI", "NPC", "FirstPersonView", "HouseInterior");
            state.Probes.Add(new ProbeState { Probe = probe, SurfaceDirection = direction });
        }
    }
}

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using SpaceCasino.PlanetEnvironment.HomePlanet;

namespace SpaceCasino.Rendering
{
    // 比較中だけ CameraManager に取り付ける。共有アセットやセーブは変更しない。
    [DisallowMultipleComponent]
    public sealed class ScreenEffectsController : MonoBehaviour
    {
        public static ScreenEffectsController Active { get; private set; }
        public ScreenEffectsProfile Profile;
        public Camera WorldCamera { get; private set; }
        public float FocusEnd { get; private set; }
        public float DirtWeight { get; private set; }
        public float FogBoundaryDistance { get; private set; }
        public float FogWeight { get; private set; }
        public double CpuFrameMilliseconds { get; private set; }
        public double GpuFrameMilliseconds { get; private set; }
        public string Status { get; private set; } = "待機中";
        static Transform s_Dialogue, s_Table;
        readonly List<Renderer> _focusRenderers = new();
        Transform _lastFocus;
        HomePlanetActivityArea _home;
        UIcanvasCtrl _ui;
        float _dirt, _targetDirt, _targetFog, _targetFogWeight, _previousDirt, _previousFog, _previousFogWeight;
        bool _stageTransition;
        bool _fogUnlockPending;
        float _fogUnlockStart, _fogUnlockDuration, _fogUnlockFrom, _fogUnlockTo, _fogUnlockWeightFrom, _fogUnlockWeightTo;
        readonly FrameTiming[] _timing = new FrameTiming[1];
        bool _initializedDirt;
        Bloom _dirtBloom;
        Camera _dirtOverrideCamera;
        Texture _previousDirtTexture;
        float _previousDirtIntensity;
        public static void SetDialogue(Transform target) => s_Dialogue = target;
        public static void SetTable(Transform target) => s_Table = target;


        // 正式な解放通知より前の降下演出で霧を退かせる。移動可能範囲は変更しない。
        public void BeginActivityUnlock(int stage, float seconds)
        {
            if (_home == null || !_home.IsReady) return;
            _fogUnlockPending = true;
            _fogUnlockStart = Time.unscaledTime;
            _fogUnlockDuration = Mathf.Max(.01f, seconds);
            _fogUnlockFrom = FogBoundaryDistance;
            _fogUnlockWeightFrom = FogWeight;
            float full = _home.Bounds.Radius * Mathf.PI;
            _fogUnlockTo = Mathf.Min(full, _home.Profile.GetDistance(DemoBuild.ClampGrowthStageIndex(stage)));
            _fogUnlockWeightTo = _fogUnlockTo >= full ? 0 : 1;
        }

        public void EndActivityUnlock()
        {
            if (!_fogUnlockPending) return;
            _fogUnlockPending = false;
            ReadStageTargets();
            FogBoundaryDistance = _targetFog; FogWeight = _targetFogWeight;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { Active = null; s_Dialogue = null; s_Table = null; }

        void OnEnable()
        {
            Active = this;
            RenderPipelineManager.beginContextRendering += Prepare;
            RenderPipelineManager.endCameraRendering += RestoreLensDirtAfterCamera;
        }

        void OnDisable()
        {
            RenderPipelineManager.beginContextRendering -= Prepare;
            RenderPipelineManager.endCameraRendering -= RestoreLensDirtAfterCamera;
            RestoreLensDirt();
            if (_home != null) _home.Changed -= OnHomeChanged;
            Shader.SetGlobalVector("_ScreenEffectsRim", Vector4.zero);
            if (Active == this) Active = null;
        }

        public bool Applies(Camera camera) => Application.isPlaying && Profile != null &&
            camera != null && camera == WorldCamera && camera.cameraType == CameraType.Game;

        public void ApplyLensDirt(Camera camera, Bloom bloom)
        {
            if (!Application.isPlaying || Profile == null || !Profile.Dirt || Profile.DirtTexture == null ||
                Profile.DirtIntensity <= 0 || DirtWeight <= 0 || bloom == null || !bloom.IsActive() ||
                !IsDirtCamera(camera)) return;
            RestoreLensDirt();
            // 実描画用のスタックだけを書き換え、カメラ描画後に戻す。共有Volumeアセットは変更しない。
            _dirtBloom = bloom;
            _dirtOverrideCamera = camera;
            _previousDirtTexture = bloom.dirtTexture.value;
            _previousDirtIntensity = bloom.dirtIntensity.value;
            bloom.dirtTexture.value = Profile.DirtTexture;
            // Bloomのぼかしと光の色はURP標準処理に任せる。強度を二重に乗算しない。
            bloom.dirtIntensity.value = Profile.DirtIntensity * DirtWeight;
        }

        bool IsDirtCamera(Camera camera)
        {
            if (camera == null || camera.cameraType != CameraType.Game || WorldCamera == null ||
                !WorldCamera.TryGetComponent<UniversalAdditionalCameraData>(out var worldData)) return false;
            if (worldData.renderPostProcessing) return camera == WorldCamera;
            // 一人称表示ではBaseではなくOverlayがBloomを担当する。最初の有効な担当カメラだけに適用する。
            var stack = worldData.cameraStack;
            if (stack == null) return false;
            var worldRenderer = worldData.scriptableRenderer;
            if (worldRenderer == null) return false;
            foreach (Camera overlay in stack)
                if (overlay != null && overlay.isActiveAndEnabled &&
                    overlay.TryGetComponent<UniversalAdditionalCameraData>(out var data) &&
                    data.renderType == CameraRenderType.Overlay && data.renderPostProcessing)
                {
                    var renderer = data.scriptableRenderer;
                    if (renderer == null || renderer.GetType() != worldRenderer.GetType() ||
                        !renderer.SupportsCameraStackingType(CameraRenderType.Overlay)) continue;
                    return camera == overlay;
                }
            return false;
        }

        void RestoreLensDirtAfterCamera(ScriptableRenderContext context, Camera camera)
        {
            if (camera == _dirtOverrideCamera) RestoreLensDirt();
        }

        void RestoreLensDirt()
        {
            if (_dirtBloom != null)
            {
                _dirtBloom.dirtTexture.value = _previousDirtTexture;
                _dirtBloom.dirtIntensity.value = _previousDirtIntensity;
            }
            _dirtBloom = null;
            _dirtOverrideCamera = null;
            _previousDirtTexture = null;
        }

        void Prepare(ScriptableRenderContext context, List<Camera> cameras)
        {
            RestoreLensDirt();
            if (Profile == null) return;
            WorldCamera = null;
            foreach (Camera candidate in cameras)
            {
                if (candidate == null || !candidate.isActiveAndEnabled || candidate.cameraType != CameraType.Game) continue;
                if (!candidate.CompareTag("MainCamera")) continue;
                if (candidate.TryGetComponent<UniversalAdditionalCameraData>(out var data) && data.renderType == CameraRenderType.Base)
                { WorldCamera = candidate; break; }
            }
            if (WorldCamera == null) return;
            bool playing = StartSceneManager.Instance != null && StartSceneManager.Instance.LandingOnMyPlanet;
            FrameTimingManager.CaptureFrameTimings();
            if (FrameTimingManager.GetLatestTimings(1, _timing) > 0)
            { CpuFrameMilliseconds = _timing[0].cpuFrameTime; GpuFrameMilliseconds = _timing[0].gpuFrameTime; }
            if (_ui == null) _ui = FindFirstObjectByType<UIcanvasCtrl>();
            if (!playing || _ui == null || !_ui.IsNpcDialogueActive) s_Dialogue = null;
            if (!playing || _ui == null || !_ui.IsCasinoPlazaModeActive || !_ui.IsCasinoPlaying) s_Table = null;
            Transform target = playing ? (s_Dialogue != null ? s_Dialogue : s_Table) : null;
            if (target != _lastFocus)
            {
                _focusRenderers.Clear();
                if (target != null) target.GetComponentsInChildren(false, _focusRenderers);
                _lastFocus = target;
            }
            FocusEnd = 0;
            if (target != null && target.gameObject.activeInHierarchy)
            {
                float far = Vector3.Dot(target.position - WorldCamera.transform.position, WorldCamera.transform.forward);
                foreach (Renderer r in _focusRenderers)
                {
                    if (r == null || !r.gameObject.activeInHierarchy || r is ParticleSystemRenderer) continue;
                    Bounds b = r.bounds;
                    Vector3 f = WorldCamera.transform.forward;
                    far = Mathf.Max(far, Vector3.Dot(b.center - WorldCamera.transform.position, f) +
                        Vector3.Dot(b.extents, new Vector3(Mathf.Abs(f.x), Mathf.Abs(f.y), Mathf.Abs(f.z))));
                }
                FocusEnd = Mathf.Max(.1f, far + Profile.FocusMargin);
            }
            if (_home == null)
            {
                _home = FindFirstObjectByType<HomePlanetActivityArea>();
                if (_home != null) { _home.Changed += OnHomeChanged; _initializedDirt = false; }
            }
            bool atHome = playing && _ui != null && !_ui.IsAtCasinoPlanet && !_ui.IsMovingToPlanet &&
                _home != null && _home.isActiveAndEnabled && _home.IsReady;
            if (_home != null && _home.IsReady)
            {
                if (!_initializedDirt)
                {
                    ReadStageTargets(); _dirt = _targetDirt; FogBoundaryDistance = _targetFog; FogWeight = _targetFogWeight;
                    _initializedDirt = true;
                }
                else if (_stageTransition && _ui != null && _ui.IsGrowthCutscenePlaying)
                {
                    float t = Mathf.Clamp01(Shader.GetGlobalVector("_HomeGrowthWaveParams").x / Mathf.PI);
                    _dirt = Mathf.Lerp(_previousDirt, _targetDirt, t);
                    FogBoundaryDistance = Mathf.Lerp(_previousFog, _targetFog, t);
                    FogWeight = Mathf.Lerp(_previousFogWeight, _targetFogWeight, t);
                }
                else
                {
                    _dirt = Mathf.MoveTowards(_dirt, _targetDirt, Time.unscaledDeltaTime * .5f);
                    FogBoundaryDistance = Mathf.MoveTowards(FogBoundaryDistance, _targetFog, Time.unscaledDeltaTime * 20);
                    FogWeight = Mathf.MoveTowards(FogWeight, _targetFogWeight, Time.unscaledDeltaTime * .5f);
                    if (Mathf.Approximately(_dirt, _targetDirt) && Mathf.Approximately(FogWeight, _targetFogWeight)) _stageTransition = false;
                }
            }
            if (_fogUnlockPending)
            {
                float t = Mathf.SmoothStep(0, 1, Mathf.Clamp01((Time.unscaledTime - _fogUnlockStart) / _fogUnlockDuration));
                FogBoundaryDistance = Mathf.Lerp(_fogUnlockFrom, _fogUnlockTo, t);
                FogWeight = Mathf.Lerp(_fogUnlockWeightFrom, _fogUnlockWeightTo, t);
            }
            DirtWeight = atHome ? _dirt : 0;
            Shader.SetGlobalVector("_ScreenEffectsRim", Profile.Rim ?
                new Vector4(Profile.RimIntensity, Profile.RimPower, 0, 0) : Vector4.zero);
            Shader.SetGlobalColor("_ScreenEffectsRimColor", Profile.RimColor.linear);
            Status = playing ? "画面効果を表示中" : "ゲーム開始を待っています。";
        }
        void ReadStageTargets()
        {
            if (_home == null || !_home.IsReady) return;
            _targetDirt = 1f - Mathf.Clamp01(_home.Stage / 4f);
            _targetFogWeight = _home.Bounds.IsUnlimited ? 0 : 1;
            _targetFog = _home.Bounds.IsUnlimited ? _home.Bounds.Radius * Mathf.PI : _home.Bounds.Distance;
        }
        void OnHomeChanged()
        {
            // スキップや演出中断でも、正式に解放された境界より内側へ霧を戻さない。
            if (_fogUnlockPending) EndActivityUnlock();
            _previousDirt = _dirt; _previousFog = FogBoundaryDistance; _previousFogWeight = FogWeight;
            ReadStageTargets(); _stageTransition = true;
        }
    }
}

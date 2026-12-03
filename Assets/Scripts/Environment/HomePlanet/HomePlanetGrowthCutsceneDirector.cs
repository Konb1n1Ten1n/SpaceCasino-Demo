using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using UnityEngine;
using UnityEngine.InputSystem;

namespace SpaceCasino.PlanetEnvironment.HomePlanet
{
    /// <summary>
    /// 緑化段階が上がったときのカットシーン。
    /// ドローン（＝カメラ）が地表へ降下して波紋を見送り、宇宙へ上昇して惑星全体を見せ、元の視点へ戻る。
    ///
    /// ⚠️ ホーム惑星に三人称のプレイヤーアバターは存在しない。カメラそのものがプレイヤーである。
    /// ⚠️ 波紋の描画は行わない。進行度をグローバルシェーダー変数へ書き出すだけで、
    ///    実際に緑化するのは第3段階で対応するシェーダー側。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class HomePlanetGrowthCutsceneDirector : MonoBehaviour, IHomePlanetGrowthCutscene
    {
        [Header("参照")]
        [Tooltip("ホーム惑星のカメラ制御。未割当なら実行時にシーンから探す")]
        [SerializeField] private Home_CameraMoveCtrl _homeCamera;

        [Tooltip("ホーム惑星の PlanetCtrl。未割当なら実行時にシーンから探す")]
        [SerializeField] private PlanetCtrl _planet;

        [Header("タイムライン（秒）")]
        [SerializeField, Min(0f)] private float _diveSeconds = 0.8f;
        [SerializeField, Min(0f)] private float _waveSeconds = 2.4f;
        [SerializeField, Min(0f)] private float _ascendSeconds = 2.2f;
        [SerializeField, Min(0f)] private float _holdSeconds = 1.6f;
        [SerializeField, Min(0f)] private float _returnSeconds = 1.1f;

        [Header("カメラ")]
        [Tooltip("降下したときに、設置した建築物の足元から何m上にカメラを置くか。" +
                 "建築物は最大13.55m（鳥居）あるので、それを超える値にすること")]
        [SerializeField, Min(1f)] private float _diveHeight = 16f;

        [Tooltip("降下したときに、設置した建築物から水平方向へ何m離れるか。" +
                 "0 にすると真上から見下ろす形になり建築物を貫通しやすい")]
        [SerializeField, Min(0f)] private float _diveLateralDistance = 21f;

        [Tooltip("降下時に見つめる高さ。設置した建築物の足元から何m上を画面中心にするか")]
        [SerializeField, Min(0f)] private float _diveLookHeight = 3f;

        [Tooltip("上昇しきったときの距離を惑星半径の何倍にするか")]
        [SerializeField, Min(1.2f)] private float _spaceDistanceMultiplier = 3.5f;

        [Header("波紋")]
        [Tooltip("波紋の帯の幅（度）。狭いほど細い緑の輪になる")]
        [SerializeField, Range(2f, 90f)] private float _waveWidthDegrees = 18f;

        [Tooltip("波紋の強さ。0 で完全に無効")]
        [SerializeField, Range(0f, 3f)] private float _waveStrength = 1f;

        [Header("音")]
        [Tooltip("カットシーン中に下げる BGM の係数（0〜1）")]
        [SerializeField, Range(0f, 1f)] private float _bgmDuckScale = 0.35f;

        [SerializeField, Min(0f)] private float _bgmDuckFadeSeconds = 0.5f;

        [Header("テロップと報酬")]
        [Tooltip("段階ごとの報酬定義。未割当なら報酬を配らず、段階の呼称も出さない")]
        [SerializeField] private HomePlanetGrowthRewardSO _rewardData;

        [Tooltip("報酬の建築アイテムを入れるインベントリ")]
        [SerializeField] private BuildObjectInventory _buildInventory;

        [Tooltip("スターチップの残高を持つプレイヤーキャラクター")]
        [SerializeField] private CharaSO _character;

        // グローバルシェーダー変数の ID。第3段階でシェーダー側がこの名前を読む。
        private static readonly int WaveOriginId = Shader.PropertyToID("_HomeGrowthWaveOrigin");
        private static readonly int WaveParamsId = Shader.PropertyToID("_HomeGrowthWaveParams");
        private static readonly int PlanetCenterId = Shader.PropertyToID("_HomeGrowthPlanetCenter");

        private InputAction _skipAction;
        private bool _skipRequested;
        private Sequence _cameraSequence;

        public bool IsPlaying { get; private set; }

        private void Awake()
        {
            ResolveReferences();
            ClearWaveGlobals();
        }

        private void OnDestroy()
        {
            _cameraSequence?.Kill();
            _cameraSequence = null;
            DisposeSkipAction();
            ClearWaveGlobals();
        }

        private void ResolveReferences()
        {
            if (_homeCamera == null)
            {
                _homeCamera = FindFirstObjectByType<Home_CameraMoveCtrl>(FindObjectsInactive.Exclude);
            }
            if (_planet == null)
            {
                _planet = GetComponentInParent<PlanetCtrl>();
            }
            if (_planet == null)
            {
                _planet = FindFirstObjectByType<PlanetCtrl>(FindObjectsInactive.Exclude);
            }
        }

        /// <inheritdoc />
        public async UniTask PlayAsync(
            HomePlanetGrowthCutsceneContext context,
            Action applyVisuals,
            CancellationToken cancellationToken)
        {
            if (IsPlaying)
            {
                // 再生中に次の段階アップが来た場合は、見た目だけ即座に適用して終える。
                applyVisuals?.Invoke();
                return;
            }

            ResolveReferences();
            if (_homeCamera == null || _planet == null || !context.HasOrigin)
            {
                // カメラや惑星が取れない、または起点が無い（ロード直後など）ときは演出しない。
                Debug.LogWarning("[HomePlanetGrowthCutsceneDirector] 前提が揃わないため演出を省略します。");
                applyVisuals?.Invoke();
                return;
            }

            IsPlaying = true;
            UIcanvasCtrl ui = CameraManager.Instance?.UICanvasCtrl;
            Transform cameraTransform = _homeCamera.CameraRigTransform;
            Vector3 savedPosition = cameraTransform.position;
            Quaternion savedRotation = cameraTransform.rotation;

            try
            {
                BeginCutscene(ui);
                SpaceCasino.Rendering.ScreenEffectsController.Active?.BeginActivityUnlock(context.NewStage, _diveSeconds);
                await RunTimelineAsync(context, applyVisuals, cameraTransform,
                    savedPosition, savedRotation, cancellationToken);
            }
            finally
            {
                SpaceCasino.Rendering.ScreenEffectsController.Active?.EndActivityUnlock();
                EndCutscene(ui, cameraTransform, savedPosition, savedRotation);
            }
        }

        private void BeginCutscene(UIcanvasCtrl ui)
        {
            if (ui != null) ui.IsGrowthCutscenePlaying = true;
            _homeCamera.BeginGrowthCutsceneCamera();

            _skipRequested = false;
            CreateSkipAction();

            PlayerDroneSignals.SetThruster(true);
            AudioManager.Instance?.DuckBgm(_bgmDuckScale, _bgmDuckFadeSeconds);
        }

        private void EndCutscene(
            UIcanvasCtrl ui, Transform cameraTransform, Vector3 savedPosition, Quaternion savedRotation)
        {
            _cameraSequence?.Kill();
            _cameraSequence = null;

            // 軌道由来の位置と食い違ったまま操作を戻すと1フレーム飛ぶため、必ず元へ戻す。
            // ⚠️ シーン破棄中に finally から呼ばれることがあるため、破棄済みの参照を触らないこと。
            if (cameraTransform != null)
            {
                cameraTransform.position = savedPosition;
                cameraTransform.rotation = savedRotation;
            }

            ClearWaveGlobals();
            DisposeSkipAction();

            PlayerDroneSignals.SetThruster(false);
            AudioManager.Instance?.UnduckBgm(_bgmDuckFadeSeconds);

            if (_homeCamera != null)
            {
                _homeCamera.EndGrowthCutsceneCamera();
            }
            if (ui != null) ui.IsGrowthCutscenePlaying = false;

            IsPlaying = false;
        }

        private async UniTask RunTimelineAsync(
            HomePlanetGrowthCutsceneContext context,
            Action applyVisuals,
            Transform cameraTransform,
            Vector3 savedPosition,
            Quaternion savedRotation,
            CancellationToken cancellationToken)
        {
            Vector3 planetCenter = _planet.transform.position;
            Vector3 originDirection = (context.OriginWorldPosition - planetCenter).normalized;
            if (originDirection.sqrMagnitude < 0.5f)
            {
                originDirection = (savedPosition - planetCenter).normalized;
            }

            float planetRadius = Mathf.Max(1f, _planet.PlanetRadius);

            // ⚠️ 降下先を「惑星中心 + 基準半径 + 高さ」で決めてはならない。
            // ホーム惑星には起伏があり、建築物は最大13.55m（鳥居）あるため、
            // 基準球からの高さで置くとカメラが地形や建築物を貫通する。
            // 設置された建築物は必ず地表に建っているので、その位置を地面の基準にする。
            Vector3 groundPoint = context.OriginWorldPosition;

            // 横へ逃がす方向は、カメラが今いる側を選ぶ（視点が飛ばず酔いにくい）。
            Vector3 lateral = Vector3.ProjectOnPlane(savedPosition - planetCenter, originDirection);
            if (lateral.sqrMagnitude < 0.0001f)
            {
                lateral = Vector3.ProjectOnPlane(Vector3.up, originDirection);
            }
            if (lateral.sqrMagnitude < 0.0001f)
            {
                lateral = Vector3.ProjectOnPlane(Vector3.right, originDirection);
            }
            lateral = lateral.normalized;

            Vector3 surfacePosition = groundPoint
                + originDirection * _diveHeight
                + lateral * _diveLateralDistance;

            Vector3 spacePosition = planetCenter + originDirection * (planetRadius * _spaceDistanceMultiplier);

            Shader.SetGlobalVector(PlanetCenterId, planetCenter);
            Shader.SetGlobalVector(WaveOriginId, originDirection);
            SetWaveProgress(0f);

            // ── 降下（設置した建築物を斜め上から捉える）
            Vector3 diveLookTarget = groundPoint + originDirection * _diveLookHeight;
            Quaternion surfaceLook = BuildSurfaceLookRotation(diveLookTarget, surfacePosition, originDirection);
            await TweenCameraAsync(cameraTransform, surfacePosition, surfaceLook,
                _diveSeconds, Ease.InOutSine, cancellationToken);
            if (_skipRequested) { applyVisuals?.Invoke(); return; }

            // ── 波紋（ここで世界の見た目を適用する）
            applyVisuals?.Invoke();
            AudioManager.Instance?.PlaySE(SeType.HomePlanetGrowthWave, ignoreLimit: true);
            await AnimateWaveAsync(0f, 0.45f, _waveSeconds, cancellationToken);
            if (_skipRequested) return;

            // ── 上昇（波が裏側まで回り込む間に宇宙へ）
            AudioManager.Instance?.PlaySE(SeType.HomePlanetGrowthAscend, ignoreLimit: true);
            Quaternion spaceLook = Quaternion.LookRotation((planetCenter - spacePosition).normalized, Vector3.up);
            UniTask ascendTask = TweenCameraAsync(cameraTransform, spacePosition, spaceLook,
                _ascendSeconds, Ease.InOutQuad, cancellationToken);
            UniTask waveTask = AnimateWaveAsync(0.45f, 1f, _ascendSeconds, cancellationToken);
            await UniTask.WhenAll(ascendTask, waveTask);
            if (_skipRequested) return;

            // ── 全景ホールド（テロップと報酬をここで出す）
            await ShowTelopAsync(context.NewStage, cancellationToken);
            if (_skipRequested) return;

            // ── 復帰
            await TweenCameraAsync(cameraTransform, savedPosition, savedRotation,
                _returnSeconds, Ease.InOutSine, cancellationToken);
        }

        /// <summary>
        /// 地表を見下ろす向きを作る。起点とカメラ位置が重なると LookRotation が壊れるためガードする。
        /// </summary>
        private Quaternion BuildSurfaceLookRotation(
            Vector3 lookTarget, Vector3 cameraPosition, Vector3 upDirection)
        {
            Vector3 forward = lookTarget - cameraPosition;
            if (forward.sqrMagnitude < 0.0001f)
            {
                // 真上から見下ろす形にフォールバックする。
                forward = -upDirection;
            }

            return Quaternion.LookRotation(forward.normalized, upDirection);
        }

        private async UniTask TweenCameraAsync(
            Transform cameraTransform, Vector3 targetPosition, Quaternion targetRotation,
            float duration, Ease ease, CancellationToken cancellationToken)
        {
            if (duration <= 0f)
            {
                cameraTransform.position = targetPosition;
                cameraTransform.rotation = targetRotation;
                return;
            }

            _cameraSequence?.Kill();
            _cameraSequence = DOTween.Sequence()
                .Join(cameraTransform.DOMove(targetPosition, duration).SetEase(ease))
                .Join(cameraTransform.DORotateQuaternion(targetRotation, duration).SetEase(ease))
                .SetUpdate(true)
                .SetLink(gameObject);

            await _cameraSequence.ToUniTask(cancellationToken: cancellationToken);
        }

        /// <summary>
        /// 到達段階の報酬を付与し、テロップを表示する。
        /// 報酬が受領済みなら内訳は空になり、テロップは段階の表示だけになる。
        /// </summary>
        private async UniTask ShowTelopAsync(int stageIndex, CancellationToken cancellationToken)
        {
            HomePlanetGrowthRewardGranter.GrantResult grant =
                HomePlanetGrowthRewardGranter.Grant(stageIndex, _rewardData, _buildInventory, _character);

            string stageName = _rewardData != null ? _rewardData.ResolveStageName(stageIndex) : string.Empty;

            UIcanvasCtrl ui = CameraManager.Instance?.UICanvasCtrl;
            if (ui == null)
            {
                await UniTask.Delay(
                    TimeSpan.FromSeconds(_holdSeconds), DelayType.UnscaledDeltaTime,
                    cancellationToken: cancellationToken);
                return;
            }

            await ui.ShowGrowthTelopAsync(
                stageIndex, stageName, grant.Lines, _holdSeconds, cancellationToken);

            // 物語の吹き出し（緑化段階アップ）。
            // ⚠️ テロップを await した「後」に置くこと。前に置くと緑化のテロップと黒帯が同時に出る。
            SpaceCasino.Story.StoryDirector.Notify(SpaceCasino.Story.StoryTriggerId.GrowthStageUp);
        }

        /// <summary>
        /// 到達済みなのに未受領のままの段階報酬を、演出なしでまとめて配る。
        /// <see cref="HomePlanetGrowthRewardGranter.Grant"/> は受領済み・報酬定義なし・
        /// マルチプレイのゲストをそれぞれ自分で弾くので、何度呼んでも二重には配られない。
        /// </summary>
        public void GrantPendingRewards(int reachedStageIndex)
        {
            for (int stage = 0; stage <= reachedStageIndex; stage++)
            {
                HomePlanetGrowthRewardGranter.Grant(stage, _rewardData, _buildInventory, _character);
            }
        }

        /// <summary>
        /// 波面の進行度を from → to へ動かす。1 で惑星の裏側まで回り込んだ状態。
        /// </summary>
        private async UniTask AnimateWaveAsync(
            float from, float to, float duration, CancellationToken cancellationToken)
        {
            if (duration <= 0f)
            {
                SetWaveProgress(to);
                return;
            }

            float elapsed = 0f;
            while (elapsed < duration)
            {
                if (_skipRequested)
                {
                    SetWaveProgress(to);
                    return;
                }

                cancellationToken.ThrowIfCancellationRequested();
                elapsed += Time.unscaledDeltaTime;
                SetWaveProgress(Mathf.Lerp(from, to, Mathf.Clamp01(elapsed / duration)));
                await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
            }

            SetWaveProgress(to);
        }

        /// <summary>
        /// 波面の角度と強度をグローバルシェーダー変数へ書き出す。
        /// x = 波面の角度（ラジアン・0 で起点、π で対蹠点）
        /// y = 帯の幅（ラジアン）
        /// z = 強度（0 で無効）
        /// w = 未使用
        /// </summary>
        private void SetWaveProgress(float progress01)
        {
            float frontAngle = Mathf.Lerp(0f, Mathf.PI, Mathf.Clamp01(progress01));
            float widthRadians = _waveWidthDegrees * Mathf.Deg2Rad;
            Shader.SetGlobalVector(WaveParamsId,
                new Vector4(frontAngle, widthRadians, _waveStrength, 0f));
        }

        private void ClearWaveGlobals()
        {
            // 強度 0 が「波紋なし」の意味。第3段階のシェーダーはこれを見て早期 return する。
            Shader.SetGlobalVector(WaveParamsId, new Vector4(0f, 0.1f, 0f, 0f));
        }

        private void CreateSkipAction()
        {
            DisposeSkipAction();

            _skipAction = new InputAction("HomePlanetGrowthCutsceneSkip", InputActionType.Button);
            _skipAction.AddBinding("<Keyboard>/space");
            _skipAction.AddBinding("<Gamepad>/buttonSouth");
            _skipAction.performed += HandleSkipPerformed;
            _skipAction.Enable();
        }

        private void DisposeSkipAction()
        {
            if (_skipAction == null) return;

            _skipAction.performed -= HandleSkipPerformed;
            _skipAction.Disable();
            _skipAction.Dispose();
            _skipAction = null;
        }

        private void HandleSkipPerformed(InputAction.CallbackContext context)
        {
            if (!IsPlaying) return;

            _skipRequested = true;
            _cameraSequence?.Kill();
            _cameraSequence = null;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace SpaceCasino.NPC
{
    public sealed class CasinoNpcWanderController : MonoBehaviour
    {
        [SerializeField, Min(0.1f)] private float _rotationSpeed = 540f;
        [SerializeField, Min(0.05f)] private float _arrivalDistance = 0.15f;
        [SerializeField, Min(0f)] private float _idleMinSeconds = 1.5f;
        [SerializeField, Min(0f)] private float _idleMaxSeconds = 4f;
        [SerializeField, Range(0f, 1f), Tooltip("徘徊1サイクルごとに観戦ポイントへ向かう確率")]
        private float _interestPointChance = 0.35f;

        private NpcDataSO _npcData;
        private CasinoNpcPathfinder _pathfinder;
        private Animator _animator;
        private NpcLocomotionView _locomotionView;
        private RabbitHopLocomotion _rabbitHop;
        private int _isWalkHash;
        private bool _hasWalkParameter;
        private int _happyHash;
        private bool _hasHappyParameter;
        private int _tiredWalkHash;
        private bool _hasTiredWalkParameter;
        private int _tiredHash;
        private bool _hasTiredParameter;
        private bool _isTired;
        private bool _isInitialized;
        private IReadOnlyList<Vector3> _debugPath;
        private int _debugWaypointIndex;

        public void Initialize(NpcDataSO npcData, CasinoNpcPathfinder pathfinder, bool isTired = false)
        {
            _npcData = npcData;
            _pathfinder = pathfinder;
            _animator = GetComponentInChildren<Animator>();
            TryGetComponent(out _locomotionView);
            if (TryGetComponent(out _rabbitHop)) _rabbitHop.Initialize(npcData);
            _isTired = isTired;
            _hasWalkParameter = TryGetWalkParameter(out _isWalkHash);
            _hasHappyParameter = TryGetHappyParameter(out _happyHash);
            _hasTiredWalkParameter = TryGetBoolParameter(_npcData?.AnimParamIsTiredWalk, out _tiredWalkHash);
            _hasTiredParameter = TryGetBoolParameter(_npcData?.AnimParamIsTired, out _tiredHash);
            _isInitialized = _npcData != null && _pathfinder != null;

            if (_isInitialized)
                WanderAsync(this.GetCancellationTokenOnDestroy()).Forget();
        }

        private async UniTaskVoid WanderAsync(CancellationToken cancellationToken)
        {
            try
            {
                while (!cancellationToken.IsCancellationRequested)
                {
                    // 一定確率で空いている観戦ポイントへ向かい、台の前で立ち止まって観戦する
                    if (_isInitialized &&
                        UnityEngine.Random.value < _interestPointChance &&
                        CasinoNpcInterestPoint.TryGetRandomFreePoint(out CasinoNpcInterestPoint interestPoint))
                    {
                        await VisitInterestPointAsync(interestPoint, cancellationToken);
                        continue;
                    }

                    if (!_isInitialized || !_pathfinder.TryGetRandomPoint(out Vector3 destination))
                    {
                        await UniTask.Delay(TimeSpan.FromSeconds(0.25f), cancellationToken: cancellationToken);
                        continue;
                    }

                    List<Vector3> path = await _pathfinder.FindPathAsync(transform.position, destination, cancellationToken);
                    _debugPath = path;
                    _debugWaypointIndex = 1;
                    if (path == null || !await FollowPathAsync(path, cancellationToken))
                    {
                        SetWalking(false);
                        await UniTask.Delay(TimeSpan.FromSeconds(0.5f), cancellationToken: cancellationToken);
                        continue;
                    }

                    SetWalking(false);
                    float delay = UnityEngine.Random.Range(_idleMinSeconds, Mathf.Max(_idleMinSeconds, _idleMaxSeconds));
                    await UniTask.Delay(TimeSpan.FromSeconds(delay), cancellationToken: cancellationToken);
                }
            }
            catch (OperationCanceledException)
            {
            }
            finally
            {
                SetWalking(false);
            }
        }

        private async UniTask<bool> FollowPathAsync(IReadOnlyList<Vector3> path, CancellationToken cancellationToken)
        {
            SetWalking(true);
            float speed = Mathf.Max(0.01f, _npcData.MoveSpeed);

            for (int index = 1; index < path.Count; index++)
            {
                _debugWaypointIndex = index;
                Vector3 waypoint = path[index];
                while ((transform.position - waypoint).sqrMagnitude > _arrivalDistance * _arrivalDistance)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!isActiveAndEnabled) return false;
                    Vector3 direction = waypoint - transform.position;
                    direction.y = 0f;
                    if (direction.sqrMagnitude <= Mathf.Epsilon)
                        break;

                    direction.Normalize();
                    bool rabbitGait = _rabbitHop != null && _rabbitHop.isActiveAndEnabled && _rabbitHop.IsConfigured;
                    float deltaTime = rabbitGait ? Time.fixedDeltaTime : Time.deltaTime;
                    float gaitScale = rabbitGait ? _rabbitHop.MovementScale(deltaTime) : 1f;
                    float step = speed * deltaTime * gaitScale;
                    float radius = _pathfinder.ObstacleCheckRadius;
                    if (Physics.SphereCast(transform.position + Vector3.up * radius, radius, direction, out _, step + 0.1f, _pathfinder.ObstacleLayers, QueryTriggerInteraction.Ignore))
                        return false;

                    transform.position = Vector3.MoveTowards(transform.position, waypoint, step);
                    Quaternion targetRotation = Quaternion.LookRotation(direction, Vector3.up);
                    transform.rotation = Quaternion.RotateTowards(transform.rotation, targetRotation, _rotationSpeed * deltaTime);
                    if (rabbitGait) await UniTask.WaitForFixedUpdate(cancellationToken);
                    else await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
                }
            }

            return true;
        }

        /// <summary>
        /// 観戦ポイントへ歩いて向かい、台の方向を向いて一定時間観戦する。
        /// 到着後は通常個体が確率で Happy、疲労個体が確率で Tired モーションを再生する。
        /// </summary>
        private async UniTask VisitInterestPointAsync(CasinoNpcInterestPoint point, CancellationToken cancellationToken)
        {
            point.SetOccupied(true);
            try
            {
                List<Vector3> path = await _pathfinder.FindPathAsync(transform.position, point.transform.position, cancellationToken);
                _debugPath = path;
                _debugWaypointIndex = 1;
                if (path == null || !await FollowPathAsync(path, cancellationToken))
                {
                    SetWalking(false);
                    return;
                }

                SetWalking(false);

                // ゲーム台の方向（ポイントの +Z）へ向き直る
                Quaternion targetRotation = Quaternion.LookRotation(point.transform.forward, Vector3.up);
                while (Quaternion.Angle(transform.rotation, targetRotation) > 1f)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    transform.rotation = Quaternion.RotateTowards(transform.rotation, targetRotation, _rotationSpeed * Time.deltaTime);
                    await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
                }

                // 疲労個体は高確率で Tired(疲労待機) を再生し Happy は出さない。通常個体は従来どおり Happy。
                if (_isTired)
                {
                    if (_hasTiredParameter && UnityEngine.Random.value < point.TiredChance)
                        SetTired(true);
                }
                else if (UnityEngine.Random.value < point.HappyChance)
                {
                    TriggerHappy();
                }

                float watchSeconds = UnityEngine.Random.Range(
                    point.WatchMinSeconds,
                    Mathf.Max(point.WatchMinSeconds, point.WatchMaxSeconds));
                await UniTask.Delay(TimeSpan.FromSeconds(watchSeconds), cancellationToken: cancellationToken);
            }
            finally
            {
                // 観戦終了・中断時に疲労待機を必ず解除する
                SetTired(false);
                point.SetOccupied(false);
            }
        }

        private bool TryGetWalkParameter(out int hash)
        {
            hash = 0;
            if (_animator == null || string.IsNullOrWhiteSpace(_npcData?.AnimParamIsWalk))
                return false;

            hash = Animator.StringToHash(_npcData.AnimParamIsWalk);

            foreach (AnimatorControllerParameter parameter in _animator.parameters)
            {
                if (parameter.type == AnimatorControllerParameterType.Bool && parameter.name == _npcData.AnimParamIsWalk)
                    return true;
            }

            if (_animator.parameters.Length > 0)
            {
                Debug.LogWarning(
                    $"[CasinoNpcWanderController] Animator parameter '{_npcData.AnimParamIsWalk}' (Bool) was not found. " +
                    $"Check NpcDataSO '{(_npcData != null ? _npcData.name : "null")}' and Animator Controller.",
                    this);
            }

            return true;
        }

        private bool TryGetHappyParameter(out int hash)
        {
            hash = 0;
            if (_animator == null || string.IsNullOrWhiteSpace(_npcData?.AnimParamHappy))
                return false;

            hash = Animator.StringToHash(_npcData.AnimParamHappy);
            foreach (AnimatorControllerParameter parameter in _animator.parameters)
            {
                if (parameter.type == AnimatorControllerParameterType.Trigger && parameter.name == _npcData.AnimParamHappy)
                    return true;
            }

            return false;
        }

        private void TriggerHappy()
        {
            if (_hasHappyParameter && _animator != null)
                _animator.SetTrigger(_happyHash);
        }

        private bool TryGetBoolParameter(string parameterName, out int hash)
        {
            hash = 0;
            if (_animator == null || string.IsNullOrWhiteSpace(parameterName))
                return false;

            hash = Animator.StringToHash(parameterName);
            foreach (AnimatorControllerParameter parameter in _animator.parameters)
            {
                if (parameter.type == AnimatorControllerParameterType.Bool && parameter.name == parameterName)
                    return true;
            }

            return false;
        }

        private void SetTired(bool value)
        {
            if (_hasTiredParameter && _animator != null)
                _animator.SetBool(_tiredHash, value);
        }

        private void SetWalking(bool value)
        {
            _rabbitHop?.SetIntent(value);
            if (_animator != null)
            {
                if (_isTired)
                {
                    // 疲労個体：歩行は isTiredWalk を使用。通常 isWalk は無効化し、歩行開始時は疲労待機を解除する
                    if (_hasTiredWalkParameter)
                        _animator.SetBool(_tiredWalkHash, value);
                    if (_hasWalkParameter && _isWalkHash != _tiredWalkHash)
                        _animator.SetBool(_isWalkHash, false);
                    if (value && _hasTiredParameter)
                        _animator.SetBool(_tiredHash, false);
                }
                else
                {
                    // 通常個体：従来どおり isWalk のみ
                    if (_hasWalkParameter)
                        _animator.SetBool(_isWalkHash, value);
                }
            }

            if (_rabbitHop == null || !_rabbitHop.IsConfigured)
                _locomotionView?.SetMoving(value, Mathf.Max(0.01f, _npcData.MoveSpeed));
        }

        private void OnDisable()
        {
            _rabbitHop?.SetIntent(false);
        }

#if UNITY_EDITOR
        private void OnDrawGizmosSelected()
        {
            if (_debugPath == null || _debugPath.Count == 0)
                return;

            Gizmos.color = Color.yellow;
            Vector3 from = Application.isPlaying ? transform.position : _debugPath[0];
            for (int index = Mathf.Clamp(_debugWaypointIndex, 0, _debugPath.Count - 1); index < _debugPath.Count; index++)
            {
                Vector3 waypoint = _debugPath[index];
                Gizmos.DrawLine(from, waypoint);
                Gizmos.DrawWireSphere(waypoint, 0.15f);
                from = waypoint;
            }
        }
#endif
    }
}

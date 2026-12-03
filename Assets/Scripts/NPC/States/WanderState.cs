using UnityEngine;

namespace SpaceCasino.NPC
{
    /// <summary>
    /// NPC徘徊ステート。
    /// 惑星表面上のランダムな目的地を計算し、そこへ向かって歩く。
    /// 到着したら <see cref="IdleState"/> へ戻る。
    /// </summary>
    public class WanderState : IState
    {
        private readonly NPCBrain _brain;
        private readonly BacksideShopVisit _shopVisit;
        private bool _isVisitingShop;
        private bool _skipNextShopVisit;

        private const float ArrivalDistance = 1.0f;
        private const float RetryDelay = 1.0f; // 移動失敗時の再試行までの待機時間
        private const float MinWait = 3f;
        private const float MaxWait = 8f;
        private static readonly string[] AvoidedDestinationSurfaceNames =
        {
            "Planet_Base",
            "PlantingBeds"
        };

        private Vector3 _destination;
        private float _retryTimer = 0f;
        private bool _isRetrying = false;
        private bool _moveRequested = false;
        private bool _hasLoggedDestinationFailure = false;

        private bool _isWaiting = false;
        private float _waitTimer;

        public WanderState(NPCBrain brain)
        {
            _brain = brain;
            _shopVisit = new BacksideShopVisit(brain);
        }

        public void Enter()
        {
            _isWaiting = false;
            _isRetrying = false;
            StartNextDestination();
        }

        private void StartNextDestination()
        {
            if (!_skipNextShopVisit && _shopVisit.TryStart())
            {
                _isVisitingShop = true;
                _skipNextShopVisit = true;
                return;
            }

            _skipNextShopVisit = false;
            _destination = GetSafeRandomDestination();
            _brain.SetWalkAnimation(true);

            // 移動失敗イベントを購読
            _brain.Movement.OnMoveFailed += HandleMoveFailed;
            _brain.Movement.OnDestinationReached += HandleDestinationReached;

            // 一度だけ MoveTo を呼ぶ
            _brain.Movement.MoveTo(_destination);
            _moveRequested = true;
            _isWaiting = false;
            _waitTimer = 0f;
        }

        public void Tick()
        {
            if (_isVisitingShop)
            {
                if (_shopVisit.Tick()) return;
                _isVisitingShop = false;
                StartNextDestination();
                return;
            }

            // 待機フェーズ
            if (_isWaiting)
            {
                _waitTimer -= Time.deltaTime;
                if (_waitTimer <= 0f)
                {
                    StartNextDestination();
                }
                return;
            }

            // 再試行待機中
            if (_isRetrying)
            {
                _retryTimer -= Time.deltaTime;
                if (_retryTimer <= 0f)
                {
                    _isRetrying = false;
                    _destination = GetSafeRandomDestination();
                    _brain.Movement.MoveTo(_destination);
                    _moveRequested = true;
                }
                return;
            }

            /*
            // 到着判定
            float dist = Vector3.Distance(_brain.transform.position, _destination);
            if (dist <= ArrivalDistance)
            {
                // 待機状態に移行
                _brain.Movement.StopMove();
                _brain.Movement.OnMoveFailed -= HandleMoveFailed; // 購読解除
                _brain.SetWalkAnimation(false);
                _isWaiting = true;
                _waitTimer = Random.Range(MinWait, MaxWait);
                _moveRequested = false;
                return;
            }
            */
        }

        public void FixedTick()
        {
            // 以前はここで毎フレーム MoveTo を呼んでいたが削除
            // 移動は SphericalMovement が内部で制御する
        }

        public void Exit()
        {
            CancelShopVisit();
            _isVisitingShop = false;
            _brain.Movement.StopMove();

            // イベント購読解除
            _brain.Movement.OnMoveFailed -= HandleMoveFailed;
            _brain.Movement.OnDestinationReached -= HandleDestinationReached;
        }

        internal void CancelShopVisit() => _shopVisit.Stop();

        /// <summary>
        /// 移動失敗時のコールバック
        /// </summary>
        private void HandleMoveFailed()
        {
            Debug.Log($"[WanderState] 移動失敗を検知。{RetryDelay}秒後に新しい目的地へ再試行します。");
            _isRetrying = true;
            _retryTimer = RetryDelay;
        }

        private void HandleDestinationReached()
        {
            if (_isWaiting) return;

            _brain.Movement.OnMoveFailed -= HandleMoveFailed;
            _brain.Movement.OnDestinationReached -= HandleDestinationReached; // 購読解除

            _brain.SetWalkAnimation(false);
            _isWaiting = true;
            _waitTimer = Random.Range(MinWait, MaxWait);
            _moveRequested = false;
        }

        /// <summary>
        /// 安全なランダム目的地を取得（障害物に埋まっていない座標）
        /// </summary>
        private Vector3 GetSafeRandomDestination()
        {
            const int MaxAttempts = 10;
            if (_brain.Movement.TryGetBuildObjectHabitDestination(out Vector3 habitDestination) &&
                _brain.Movement.IsActivityDestinationAllowed(habitDestination) &&
                !_brain.Movement.IsBuildObjectDestinationBlocked(habitDestination, 0.8f))
            {
                _hasLoggedDestinationFailure = false;
                return habitDestination;
            }

            SphericalPathfinder pathfinder = _brain.Movement.Pathfinder;
            if (pathfinder != null)
            {
                for (int i = 0; i < MaxAttempts; i++)
                {
                    if (!pathfinder.TryGetReachableRandomPoint(
                            _brain.transform.position,
                            out Vector3 reachableCandidate,
                            AvoidedDestinationSurfaceNames, _brain.Movement.ActivityBounds))
                    {
                        continue;
                    }

                    // ⚠️ TryGetReachableRandomPoint が返す点はナビグラフのノードで、
                    // 既に _obstacleCheckRadius(0.55m) で通行可否を検証済み。
                    // ここで更に大きい半径(0.8m)で判定すると、グラフが通行可能と認めた点を
                    // 弾いてしまい、NPC が目的地を選べなくなる。
                    _hasLoggedDestinationFailure = false;
                    return reachableCandidate;
                }
            }

            // 全て失敗した場合は現在地を返す（その場で待機）
            if (!_hasLoggedDestinationFailure)
            {
                Debug.LogWarning("[WanderState] 安全な目的地が見つかりませんでした。現在地に留まります。");
                _hasLoggedDestinationFailure = true;
            }
            return _brain.transform.position;
        }
    }
}

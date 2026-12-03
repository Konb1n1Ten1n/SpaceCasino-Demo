using UnityEngine;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using SpaceCasino.NPC.Navigation;
using SpaceCasino.PlanetEnvironment.HomePlanet;

#if UNITY_EDITOR
using UnityEditor;
#endif

namespace SpaceCasino.NPC
{
    /// <summary>
    /// 球面惑星上でのNPC移動・姿勢制御を担うコンポーネント。
    /// A*経路探索（SphericalPathfinder）によるグローバルナビゲーションシステム。
    /// - カスタム重力（惑星中心方向）の適用
    /// - SphereCast による凸凹地形への追従
    /// - A*で計算された経路（ウェイポイント）を順番に辿る
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public partial class SphericalMovement : MonoBehaviour
    {
        // ---------------------------------------------------------------
        // インスペクター設定
        // ---------------------------------------------------------------

        [Header("惑星参照")]
        [SerializeField, ReadOnly] private PlanetCtrl _planet;

        [Header("経路探索")]
        [SerializeField, ReadOnly] private SphericalPathfinder _pathfinder;
        [SerializeField, Tooltip("ウェイポイント到達判定距離（大きめに設定してオーバーシュートを防止）")]
        private float _waypointArrivalThreshold = 1.0f;

        [Header("重力")]
        [SerializeField] private float _gravityStrength = 20f;

        [Header("移動")]
        [Tooltip("水平移動速度（m/s）。NPCBrain から NpcDataSO の moveSpeed で上書きされる")]
        [SerializeField] private float _moveSpeed = 3f;
        [Tooltip("水平方向の加速度（m/s^2）")]
        [SerializeField] private float _moveAcceleration = 10f;
        [Tooltip("姿勢補正（upベクトル）の補間速度")]
        [SerializeField] private float _uprightSmoothSpeed = 10f;
        [Tooltip("進行方向への回転補間速度")]
        [SerializeField] private float _rotationSmoothSpeed = 8f;

        [Header("段差の乗り越え")]
        [Tooltip("この高さまでの段差は乗り越える（m・ワールド実寸）。" +
                 "⚠️ 地形の段差は NPC のスケールに関係なく固定なので、この値はスケールに追従させない")]
        [SerializeField, Min(0f)] private float _maxStepHeight = 0.25f;

        [Tooltip("段差検出のために前方を見る距離（m）。移動量に加算される余裕")]
        [SerializeField, Min(0.01f)] private float _stepProbeAhead = 0.25f;

        [Tooltip("足裏が真下の地形からこの高さ以内にあるときだけ段差を乗り越える（m・ワールド実寸）。" +
                 "⚠️ この判定が無いと空中に居る個体まで前方の地形に合わせて持ち上げ続けてしまい、" +
                 "重力を打ち消しながら上昇して宙を歩く。" +
                 "段差の上限は _maxStepHeight で決め、再接地するまで追加の持ち上げは行わない")]
        [SerializeField, Min(0f)] private float _groundContactTolerance = 0.05f;

        [Header("斜面の登坂")]
        [Tooltip("この角度までの斜面は登れるようにする（度）。" +
                 "⚠️ SphericalPathfinder の _maxEdgeSlopeDeg と揃えること。" +
                 "経路探索が歩けると判断した坂を移動側が登れないと、NPCはその坂の途中で永久に停止する")]
        [SerializeField, Range(0f, 89f)] private float _maxClimbAngle = 50f;

        [Tooltip("_maxClimbAngle の斜面を登るときの速度倍率。平地では1倍で、急になるほどこの値へ近づく。" +
                 "下り坂には適用しない")]
        [SerializeField, Range(0.1f, 1f)] private float _uphillSpeedFactor = 0.6f;

        [Tooltip("打ち消す摩擦の係数。地形とNPCのコライダーの摩擦係数に合わせる（既定0.6）。" +
                 "⚠️ 0 にすると摩擦の抵抗がそのまま残り、比例制御の推力が食われて" +
                 "設定した moveSpeed の3割程度しか出せなくなる。" +
                 "実測では上り15〜25°の坂で推力が摩擦を下回り、2960フレーム連続で速度0の完全停止になった")]
        [SerializeField, Min(0f)] private float _slopeFrictionCompensation = 0.6f;

        [Header("地形追従 SphereCast")]
        [Tooltip("SphereCast のキャスト半径")]
        [SerializeField] private float _groundCastRadius = 0.3f;
        [Tooltip("SphereCast のオフセット（NPC足元から上方向へのオフセット）")]
        [SerializeField] private float _groundCastOriginOffset = 1.0f;
        [Tooltip("SphereCast の最大距離")]
        [SerializeField] private float _groundCastDistance = 3.0f;
        [Tooltip("SphereCast を実行するフレーム間隔（負荷軽減）")]
        [SerializeField] private int _groundCastInterval = 3;
        [Tooltip("地面スナップのバネ強度")]
        [SerializeField] private float _groundSnapStrength = 15f;

        [Header("惑星コアへの沈み込み救済")]
        [Tooltip("惑星中心からの距離が PlanetRadius × この比率を下回ったら、" +
                 "地形をすり抜けて沈んだとみなして地表へ復帰させる。0 で無効。" +
                 "⚠️ 接地スナップの SphereCast は足元から2mしか届かないため、" +
                 "一度深く潜ると自力では二度と戻れない")]
        [SerializeField, Range(0f, 1f)] private float _fallThroughRescueRadiusRatio = 0.9f;

        [Header("水場からの復帰")]
        [Tooltip("水没する位置に居ないかを確認する間隔（秒）。居たら最寄りの陸へ歩いて向かう。" +
                 "⚠️ 経路探索は最大水位で水没する場所を通行不可にしてあるので通常はここに入らない。" +
                 "物理的に押し流された場合や、グラフを使わないスポーン経路で水没方位に湧いた場合の保険。" +
                 "判定は最大水位なので、緑化段階が上がって後から水没することは原理的に起きない")]
        [SerializeField, Min(0.1f)] private float _waterEscapeCheckInterval = 1f;

        [Header("NPC同士の回避")]
        [Tooltip("隣接NPC検索半径")]
        [SerializeField] private float _neighborRadius = 3.0f;
        [Tooltip("回避力の強さ")]
        [SerializeField] private float _separationStrength = 5.0f;
        [Tooltip("隣接NPC検索のフレーム間隔（Tick分散）")]
        [SerializeField] private int _separationTickInterval = 10;
        [SerializeField] private float _separationMaxForce = 12f;
        [SerializeField] private bool _ignoreNpcLayerCollision = true;

        [Header("ローカル障害物回避")]
        [Tooltip("前方の障害物を検出する距離")]
        [SerializeField] private float _localAvoidanceCheckDistance = 2f;
        [Tooltip("チェック用の球半径")]
        [SerializeField] private float _localAvoidanceRadius = 0.5f;
        [Tooltip("回避力の強さ")]
        [SerializeField] private float _localAvoidanceStrength = 10f;
        [Tooltip("回避チェックのフレーム間隔")]
        [SerializeField] private int _localAvoidanceInterval = 3;

        [Header("建築物への習性")]
        [SerializeField, Min(0f)] private float _buildObjectHabitSearchRadius = 40f;
        [SerializeField, Min(0f)] private float _buildObjectTraceSearchRadius = 8f;

        [Header("視線チェック（ストリングプリング）")]
        [SerializeField] private LayerMask _obstacleLayerMask = 1 << 16; // "BuildObject" layer
        [Tooltip("視線チェックの半径（SphereCast）")]
        [SerializeField] private float _sightCheckRadius = 0.4f;
        [Tooltip("視線チェックを行うフレーム間隔")]
        [SerializeField] private int _sightCheckInterval = 5;
        [SerializeField] private bool _enableWaypointSkipping = false;
        [SerializeField] private bool _enableRoadWaypointAdvance = true;
        [SerializeField, Min(0f)] private float _roadWaypointAdvanceRadiusMultiplier = 1.5f;
        [SerializeField, Min(0f)] private float _roadWaypointAdvanceMinDistance = 3f;
        [SerializeField, Min(0f)] private float _roadWaypointAdvanceMaxDistance = 18f;
        [SerializeField] private bool _enableRoadEndpointDestination = true;
        [SerializeField, Min(0f)] private float _roadEndpointSearchRadius = 40f;
        [SerializeField, Min(0f)] private float _roadEndpointStartDistance = 3f;
        [SerializeField, Min(0f)] private float _roadEndpointMinLength = 8f;
        [SerializeField] private float _movementBlockCheckSkin = 0.1f;

        [Header("スタック検知")]
        [SerializeField] private float _stuckCheckInterval = 1.0f;
        [SerializeField] private float _stuckMinMoveDistance = 0.1f;
        [SerializeField] private float _stuckRepathTime = 2.0f;

        // ---------------------------------------------------------------
        // 内部状態
        // ---------------------------------------------------------------

        private Rigidbody _rb;
        private bool _terrainEditSuspended;
        private bool _terrainResumeRequested;
        private bool _terrainWasKinematic;
        private Vector3 _terrainRequestedTarget;
        private Vector3 _terrainOldPosition;

        public void BeginTerrainEdit()
        {
            if (_terrainEditSuspended) return;
            bool resume = _isMoving || _isCalculatingPath;
            if (_currentPath != null && _currentPath.Count > 0) _terrainRequestedTarget = _currentPath[_currentPath.Count - 1];
            StopMove();
            _terrainResumeRequested = resume;
            _terrainEditSuspended = true;
            _terrainOldPosition = transform.position;
            if (_rb != null) { _terrainWasKinematic = _rb.isKinematic; _rb.isKinematic = true; }
        }

        public void FollowEditedTerrain(Transform planet, HomePlanetTerrainDeformation terrain, float[] previous)
        {
            if (!_terrainEditSuspended) return;
            Vector3 direction = planet.InverseTransformPoint(_terrainOldPosition).normalized;
            float oldRadius = terrain.SampleRadius(direction, previous);
            float footGap = planet.InverseTransformPoint(_terrainOldPosition).magnitude - oldRadius - GetColliderFootOffset();
            if (!_hasGroundContact && Mathf.Abs(footGap) > 0.5f) return;
            Vector3 next = _terrainOldPosition + planet.TransformVector(direction * (terrain.SampleRadius(direction) - oldRadius));
            transform.position = next;
            if (_rb != null) _rb.position = next;
        }

        public void RollbackTerrainEditPosition()
        {
            if (!_terrainEditSuspended) return;
            transform.position = _terrainOldPosition;
            if (_rb != null) _rb.position = _terrainOldPosition;
        }

        public void EndTerrainEdit()
        {
            if (!_terrainEditSuspended) return;
            _terrainEditSuspended = false;
            if (_rb != null) _rb.isKinematic = _terrainWasKinematic;
            if (_terrainResumeRequested && isActiveAndEnabled) MoveTo(_terrainRequestedTarget);
            _terrainResumeRequested = false;
        }
        private Collider _npcCollider;
        private PhysicsMaterial _standingPhysicsMaterial;
        private PhysicsMaterial _movingPhysicsMaterial;
        private Collider[] _npcColliders;
        private Vector3 _moveDirection = Vector3.zero;
        private Transform _facingTarget;
        private float _facingRotationSpeed;
        private bool _isMoving;

        // A*経路追従
        private List<Vector3> _currentPath;
        private int _currentWaypointIndex;
        private CancellationTokenSource _pathfindingCts;

        // 経路計算ロック
        [SerializeField, ReadOnly] private bool _isCalculatingPath = false;

        // 再計算クールダウン
        [SerializeField, ReadOnly] private float _repathCooldownTimer = 0f;
        [SerializeField, Min(0f)] private float _passThroughCollisionIgnoreRadius = 10f;
        [Tooltip("すり抜け対象の事前スキャンを実行するFixedUpdate間隔（Tick分散）")]
        [SerializeField] private int _passThroughIgnoreInterval = 5;
        [Tooltip("トレース対象建築物の検索を実行するFixedUpdate間隔（Tick分散）")]
        [SerializeField] private int _buildObjectTraceSearchInterval = 5;

        // SphereCast 間引き用カウンタ
        private int _groundCastFrame;
        private int _separationFrame;
        private int _sightCheckFrame;
        private int _localAvoidanceFrame;
        private int _passThroughIgnoreFrame;
        private int _traceSearchFrame;
        private BuildObjectCtrl _cachedTraceTarget;
        private Vector3 _separationForce = Vector3.zero;
        private readonly Collider[] _obstacleHits = new Collider[32];
        private readonly RaycastHit[] _obstacleCastHits = new RaycastHit[32];
        private readonly Collider[] _buildObjectInfluenceHits = new Collider[32];
        private const QueryTriggerInteraction ObstacleQuery = QueryTriggerInteraction.Collide;
        private float _stuckCheckTimer;
        private float _stuckTimer;
        private Vector3 _lastStuckCheckPosition;
        private int _lastStuckWaypointIndex;
        private float _lastStuckWaypointDistance;
        private int _consecutiveStuckCount;
        private Vector3 _stuckEscapeDirection;
        private float _stuckEscapeTimer;
        private float _nextStuckLogTime;
        private float _nextMovementBlockedLogTime;
        private bool _hasLoggedConsecutiveUnreachableDestination;
        private float _nextFallThroughRescueLogTime;
        private const float StuckEscapeDuration = 0.5f;
        private const float StuckLogSuppressDuration = 10f;
        private const float MovementBlockedLogSuppressDuration = 10f;
        private const float StepMinimumRise = 0.02f;
        private const float StepLiftClearance = 0.02f;
        private const float FallThroughRescueLogSuppressDuration = 10f;
        // 登坂補助を切るときの緩衝角度。硬く切ると限界角付近で補助のON/OFFがばたつく
        private const float SlopeAssistFadeAngle = 5f;
        // 前方斜面への補助の有効率がこれを下回ったら助けない（接地面に沿って押しても登れない領域）
        private const float MinSlopeAssistEfficiency = 0.2f;
        // 前方斜面への補助の上限（重力の何倍まで）。有効率の逆数が発散するのを止める
        private const float MaxSlopeAssistGravityRatio = 3f;

        // 接地面の情報。SnapToGround の SphereCast から取り、移動時の斜面補正に使う。
        // ⚠️ キャストは _groundCastInterval フレームに1回なので、最大で2フレーム古い値になる
        private Vector3 _groundNormal = Vector3.up;
        private bool _hasGroundContact;
        private bool _stepAwaitingGroundContact;
        private Collider _stepSupportCollider;
        private Vector3 _stepSupportPoint;
        private static readonly HashSet<SphericalMovement> ActiveMovements = new HashSet<SphericalMovement>();
        private Collider[] _stepClearanceHits = new Collider[64];

        // 接地は物理の実接触を優先して判定する。
        // ⚠️ 真下へのキャストだけで判定してはいけない。カプセル（実半径0.403m）が凹凸の上に乗っていると
        // 真下の地形は最大0.14m下になり、実際には接地しているのに「浮いている」と誤判定する。
        // そうなると登坂補助が丸ごと早期returnし、NPCがその場から一切動けなくなる（実測: 60秒で0.14m）。
        private float _lastGroundContactTime = -999f;
        private Vector3 _lastGroundContactNormal = Vector3.up;
        private const float GroundContactGraceDuration = 0.15f;

        // 水場からの復帰
        private HomePlanetTerrainApplier _terrainApplier;
        private bool _hasResolvedTerrainApplier;
        private float _waterEscapeTimer;
        private bool _isEscapingWater;
        private Vector3 _waterEscapeTarget;
        private bool _isWaterEscapeSuspended;
        private float _nextWaterEscapeLogTime;
        private const float WaterEscapeLogSuppressDuration = 10f;

        // 登坂限界超の区間を封鎖したときのログ抑制
        private float _nextBlockedSegmentLogTime;
        private const float BlockedSegmentLogSuppressDuration = 10f;
        // 封鎖してよい「区間の始点からの距離」の上限（m）。これより離れていたら別の区間に居るとみなす
        private const float MaxBlockSegmentStartDistance = 4f;

        // ウェイポイント情報キャッシュ。
        // 経路確定時に一括計算し、毎ステップの GetNearestNode／TryGetPathCostInfo 呼び出しを回避する
        private struct WaypointInfo
        {
            public bool IsRoad;
            public float RoadRadius;
            public SphericalPathfinder.PathNode Node;
        }
        private WaypointInfo[] _waypointInfos;
        private List<Vector3> _waypointInfoPath;
        private int _waypointInfoGraphVersion = -1;

#if UNITY_EDITOR
        // エディター可視化用キャッシュ
        private Vector3 _debugTargetWorldPos;
        private bool _debugHasTarget;
#endif

        // ---------------------------------------------------------------
        // 公開プロパティ
        // ---------------------------------------------------------------

        public PlanetCtrl Planet => _planet;
        public SphericalPathfinder Pathfinder => _pathfinder;
        public float MoveSpeed
        {
            get => _moveSpeed;
            set => _moveSpeed = value;
        }
        public bool IsMoving => _isMoving;
        internal bool HasPendingDestination =>
            _terrainEditSuspended ? _terrainResumeRequested : _isMoving || _isCalculatingPath;
        internal bool IsEscapingWater => _isEscapingWater;

        /// <summary>
        /// 移動失敗時に発火するイベント（目的地ブロック、スタック検知など）
        /// </summary>
        public event System.Action OnMoveFailed;
        public event System.Action OnDestinationReached;

        // ---------------------------------------------------------------
        // Unity ライフサイクル
        // ---------------------------------------------------------------

        private void Awake()
        {
            TryGetComponent(out _rb);
            TryGetComponent(out _npcCollider);
            _npcColliders = GetComponentsInChildren<Collider>(true);
            _rb.useGravity = false;                 // 標準重力を無効化
            _rb.constraints = RigidbodyConstraints.FreezeRotation; // 物理回転をロック（姿勢は Transform で制御）
            ConfigureNpcLayerCollision();

            // Tick分散：スポーン時にインスタンスIDでオフセット（全NPCが同フレームに計算しない）
            _separationFrame = Mathf.Abs(GetInstanceID()) % Mathf.Max(1, _separationTickInterval);
            _groundCastFrame  = Mathf.Abs(GetInstanceID()) % Mathf.Max(1, _groundCastInterval);
            _sightCheckFrame  = Mathf.Abs(GetInstanceID()) % Mathf.Max(1, _sightCheckInterval);
            _localAvoidanceFrame = Mathf.Abs(GetInstanceID()) % Mathf.Max(1, _localAvoidanceInterval);
            _passThroughIgnoreFrame = Mathf.Abs(GetInstanceID()) % Mathf.Max(1, _passThroughIgnoreInterval);
            _traceSearchFrame = Mathf.Abs(GetInstanceID()) % Mathf.Max(1, _buildObjectTraceSearchInterval);
            ResetStuckTracking();
        }

        private void ConfigureNpcLayerCollision()
        {
            if (!_ignoreNpcLayerCollision) return;

            int npcLayer = LayerMask.NameToLayer("NPC");
            if (npcLayer < 0) return;

            Physics.IgnoreLayerCollision(npcLayer, npcLayer, true);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetActiveMovements() => ActiveMovements.Clear();

        private void OnEnable() => ActiveMovements.Add(this);

        private void OnDisable()
        {
            ActiveMovements.Remove(this);
            StopMove();
            _hasGroundContact = false;
            _lastGroundContactTime = -999f;
            _stepAwaitingGroundContact = false;
        }

        private void OnDestroy()
        {
            SetMovementFriction(false);
            if (_movingPhysicsMaterial == null) return;
            if (Application.isPlaying) Destroy(_movingPhysicsMaterial);
            else DestroyImmediate(_movingPhysicsMaterial);
        }

        private void SetMovementFriction(bool moving)
        {
            if (_npcCollider == null) return;
            if (!moving)
            {
                if (_movingPhysicsMaterial != null && _npcCollider.sharedMaterial == _movingPhysicsMaterial)
                    _npcCollider.sharedMaterial = _standingPhysicsMaterial;
                return;
            }
            if (_movingPhysicsMaterial != null && _npcCollider.sharedMaterial == _movingPhysicsMaterial) return;

            // 低速時は摩擦を力で補うと、1物理ステップの補助だけで目標速度を超え、加減速を繰り返す。
            // 移動中は速度制御に任せ、待機・会話・無効化では元の摩擦を復元して坂で滑らないようにする。
            _standingPhysicsMaterial = _npcCollider.sharedMaterial;
            if (_movingPhysicsMaterial == null)
            {
                _movingPhysicsMaterial = new PhysicsMaterial("NPC移動時")
                {
                    hideFlags = HideFlags.HideAndDontSave,
                    dynamicFriction = 0f,
                    staticFriction = 0f,
                    frictionCombine = PhysicsMaterialCombine.Minimum
                };
            }
            _movingPhysicsMaterial.bounciness = _standingPhysicsMaterial != null ? _standingPhysicsMaterial.bounciness : 0f;
            _movingPhysicsMaterial.bounceCombine = _standingPhysicsMaterial != null
                ? _standingPhysicsMaterial.bounceCombine : PhysicsMaterialCombine.Average;
            _npcCollider.sharedMaterial = _movingPhysicsMaterial;
        }

        private float CurrentFrictionCompensation =>
            _movingPhysicsMaterial != null && _npcCollider != null && _npcCollider.sharedMaterial == _movingPhysicsMaterial
                ? 0f : _slopeFrictionCompensation;

        private void OnCollisionEnter(Collision collision)
        {
            TryIgnorePassThroughBuildObjectCollision(collision.collider);
            TryRecordGroundContact(collision);
        }

        private void OnCollisionStay(Collision collision)
        {
            TryIgnorePassThroughBuildObjectCollision(collision.collider);
            TryRecordGroundContact(collision);
        }

        /// <summary>
        /// 地形との実接触を記録する。接地判定と接地面法線の第一情報源。
        /// </summary>
        private void TryRecordGroundContact(Collision collision)
        {
            if (_planet == null) return;
            if (((1 << collision.gameObject.layer) & GetGroundLayer().value) == 0 ||
                !NpcGroundQuery.IsGround(collision.collider)) return;

            // 最も上を向いた接触点の法線を接地面とみなす。壁や天井だけの接触は接地にしない
            Vector3 up = GetSurfaceNormal();
            Vector3 bestNormal = Vector3.zero;
            float bestDot = Mathf.Cos((_maxClimbAngle + SlopeAssistFadeAngle) * Mathf.Deg2Rad);
            int contactCount = collision.contactCount;
            for (int i = 0; i < contactCount; i++)
            {
                Vector3 normal = collision.GetContact(i).normal;
                float dot = Vector3.Dot(normal, up);
                if (dot <= bestDot) continue;

                bestDot = dot;
                bestNormal = normal;
            }

            if (bestNormal.sqrMagnitude <= 0.0001f) return;

            // 床と段差が別Colliderでも、同じ物理フレームの床法線を側面の接触で上書きしない。
            if (_lastGroundContactTime == Time.time &&
                Vector3.Dot(_lastGroundContactNormal, up) >= bestDot) return;

            _lastGroundContactTime = Time.time;
            _lastGroundContactNormal = bestNormal;
            if (_stepSupportCollider == null) _stepAwaitingGroundContact = false;
        }

        private void StepPhysics()
        {
            if (_terrainEditSuspended) return;
            if (_planet == null)
            {
                return;
            }

            // 参照している惑星が非アクティブ化されている間は物理（重力・地面スナップ・移動）を一切適用しない。
            // 惑星ルートを SetActive(false) するとコライダーも無効化されるため、重力だけが働くとNPCが
            // 地面をすり抜けて惑星コアへ沈み、進行方向が放射方向に潰れてその場足踏みになる。
            if (!_planet.isActiveAndEnabled)
            {
                if (_isMoving) StopMove();
                ResetRabbitHop();
                return;
            }

            if (_pathfinder == null)
            {
                _pathfinder = _planet.Pathfinder;
            }

            // 再計算クールダウンを減算
            if (_repathCooldownTimer > 0f)
            {
                _repathCooldownTimer -= Time.fixedDeltaTime;
            }

            IgnoreNearbyPassThroughBuildObjectCollisions();

            // 地形をすり抜けて沈んだ個体は、重力を掛ける前に地表へ戻す
            if (TryRescueFallThrough())
            {
                return;
            }

            ApplyGravity();
            SnapToGround();
            ApplySeparation();
            ApplyLocalObstacleAvoidance();
            PrepareRabbitHopStep();

            // 水没していれば陸へ上がることを最優先にし、通常の経路追従は行わない
            if (TryEscapeFromWater())
            {
                ApplyRotation();
                return;
            }

            if (_isMoving)
            {
                UpdateMoveDirection();
                if (!RabbitHolding)
                {
                    ApplyBuildObjectTraceMovement();
                    ApplyStuckEscape();
                }
                ApplyMovement();
                if (_isMoving && !RabbitHolding)
                {
                    UpdateStuckDetection();
                }
            }
            else
            {
                ApplyIdleBraking();
            }
            ApplyRotation();
        }

        // ---------------------------------------------------------------
        // 公開 API
        // ---------------------------------------------------------------

        /// <summary>惑星参照を注入する（NpcSpawnManager から呼ぶ）</summary>
        public void SetPlanet(PlanetCtrl planet)
        {
            ResetRabbitHop();
            _planet = planet;
            _pathfinder = _planet != null ? _planet.Pathfinder : null;

            // 惑星が変わったら地形の水没判定も取り直す
            _terrainApplier = null;
            _hasResolvedTerrainApplier = false;
            _isEscapingWater = false;
            _waterEscapeTimer = 0f;
            _nextWaterEscapeLogTime = 0f;
        }

        /// <summary>
        /// 水場からの復帰を一時停止する。
        /// 会話中など「勝手に歩き出させたくない」状態から呼ぶ。
        ///
        /// ⚠️ 会話ステートは <see cref="StopMove"/> を呼ぶだけでこのコンポーネントを無効化しないため、
        /// これが無いと会話中のNPCが水場判定で歩き去り、会話UIだけが残る。
        /// </summary>
        public void SetWaterEscapeSuspended(bool suspended)
        {
            _isWaterEscapeSuspended = suspended;
            if (suspended)
            {
                _isEscapingWater = false;
            }
        }

        /// <summary>
        /// 指定のワールド座標へ向かって移動を開始する。
        /// A*経路探索を実行し、経路に沿って移動する。
        /// </summary>
        public void MoveTo(Vector3 targetWorldPos)
        {
            MoveToAsync(targetWorldPos, false).Forget();
        }

        private async UniTask MoveToAsync(Vector3 targetWorldPos, bool isRepath)
        {
            _terrainRequestedTarget = targetWorldPos;
            if (_terrainEditSuspended) { _terrainResumeRequested = true; return; }
            int stuckCount = isRepath ? _consecutiveStuckCount : 0;
            StopMove();
            _consecutiveStuckCount = stuckCount;
            if (!isActiveAndEnabled)
            {
                OnMoveFailed?.Invoke();
                return;
            }

#if UNITY_EDITOR
            _debugTargetWorldPos = targetWorldPos;
            _debugHasTarget = true;
#endif

            if (_pathfinder == null)
            {
                Debug.LogWarning("[SphericalMovement] SphericalPathfinder が設定されていません。");
                OnMoveFailed?.Invoke();
                return;
            }

            _isCalculatingPath = true;
            var request = new CancellationTokenSource();
            _pathfindingCts = request;
            bool failed = false;

            try
            {
                // A*経路探索を非同期実行
                SphericalPathfinder.PathSearchResult pathResult =
                    await _pathfinder.FindPathResultAsync(
                        transform.position,
                        targetWorldPos,
                        request.Token, ActivityBounds);
                // キャンセルされた古い探索が、新しい移動や会話中の停止を上書きしてはいけない。
                if (request.IsCancellationRequested || _pathfindingCts != request) return;
                List<Vector3> path = pathResult.Path;

                if (pathResult.Status == SphericalPathfinder.PathSearchStatus.Unreachable)
                {
                    if (!_hasLoggedConsecutiveUnreachableDestination)
                    {
                        Debug.Log("[SphericalMovement] 目的地が到達不能な区画にあるため別の目的地を探します。");
                        _hasLoggedConsecutiveUnreachableDestination = true;
                    }

                    failed = true;
                    return;
                }

                _hasLoggedConsecutiveUnreachableDestination = false;

                if (path == null || path.Count == 0)
                {
                    Debug.LogWarning("[SphericalMovement] 経路が見つかりませんでした。");
                    failed = true;
                    return;
                }

                // 経路をセット
                _currentPath = path;
                _currentWaypointIndex = 0;
                _isMoving = true;
                ResetStuckTracking();

                Debug.Log($"[SphericalMovement] 経路探索成功: {path.Count} ウェイポイント");
            }
            catch (System.OperationCanceledException)
            {
                // 停止・目的地変更・破棄に伴うキャンセルは移動失敗として通知しない。
            }
            catch (System.Exception exception)
            {
                Debug.LogException(exception, this);
                failed = true;
            }
            finally
            {
                if (_pathfindingCts == request)
                {
                    _pathfindingCts = null;
                    _isCalculatingPath = false;
                    if (failed) OnMoveFailed?.Invoke();
                }
                request.Dispose();
            }
        }

        /// <summary>移動を停止する</summary>
        public void StopMove()
        {
            ResetRabbitHop();
            if (_terrainEditSuspended) _terrainResumeRequested = false;
            SetMovementFriction(false);
            _stepSupportCollider = null;
            _isMoving = false;
            _moveDirection = Vector3.zero;
            _currentPath = null;
            _currentWaypointIndex = 0;
            _waypointInfos = null;
            _waypointInfoPath = null;
            _isCalculatingPath = false;
            _stuckEscapeTimer = 0f;
            _stuckEscapeDirection = Vector3.zero;
            _separationForce = Vector3.zero;
            _consecutiveStuckCount = 0;
            ResetStuckTracking();

            // 経路探索をキャンセル
            _pathfindingCts?.Cancel();
            _pathfindingCts = null;

            // 水平速度成分を減速（垂直成分は重力ループで管理）
            if (_rb != null && !_rb.isKinematic)
                _rb.linearVelocity = Vector3.Project(_rb.linearVelocity, GetSurfaceNormal());

#if UNITY_EDITOR
            _debugHasTarget = false;
#endif
        }

        /// <summary>
        /// ウェイポイントに沿って移動方向を更新
        /// </summary>
        private void UpdateMoveDirection()
        {
            if (_currentPath == null || _currentPath.Count == 0)
            {
                _moveDirection = Vector3.zero;
                return;
            }

            EnsureWaypointInfoCache();

            // 地形上の経由点とNPCのピボットには高さの差がある。
            // 到達済みの点を一度に消費し、足元の点へ向き直るフレームを作らない。
            Vector3 position = transform.position;
            Vector3 surfaceNormal = GetSurfaceNormal();
            Vector3 targetWaypoint = _currentPath[_currentWaypointIndex];
            while (HasReachedWaypoint(_currentWaypointIndex, position, surfaceNormal))
            {
                _currentWaypointIndex++;

                // 経路の最後に到達
                if (_currentWaypointIndex >= _currentPath.Count)
                {
                    Debug.Log("[SphericalMovement] 目的地に到達しました。");
                    StopMove();
                    OnDestinationReached?.Invoke();
                    return;
                }

                targetWaypoint = _currentPath[_currentWaypointIndex];
            }

            // --- 視線チェックによるショートカット（ストリングプリング） ---
            if (_enableRoadWaypointAdvance && TryAdvanceRoadWaypoints())
            {
                if (_currentPath == null || _currentWaypointIndex >= _currentPath.Count)
                    return;

                targetWaypoint = _currentPath[_currentWaypointIndex];
            }

            _sightCheckFrame++;
            bool shouldCheckPath = _sightCheckFrame % Mathf.Max(1, _sightCheckInterval) == 0;

            // 前方のウェイポイントが通行不可になっていないかチェック（クールダウン付き）
            if (shouldCheckPath && _pathfinder != null && _repathCooldownTimer <= 0f && !_isCalculatingPath)
            {
                if (ShouldRepathForBlockedPath(targetWaypoint))
                {
                    Debug.Log("[SphericalMovement] 経路上に障害物を検知したため再探索します。");
                    RepathToFinalDestination();
                    return;
                }

                if (_enableWaypointSkipping)
                {
                    TrySkipWaypoints();
                    if (_currentPath == null || _currentWaypointIndex >= _currentPath.Count)
                    {
                        return;
                    }

                    targetWaypoint = _currentPath[_currentWaypointIndex];
                }
                // 次のウェイポイントをチェック（現在地の誤判定防止）
                int checkIndex = _currentWaypointIndex + 1;
                if (checkIndex >= _currentPath.Count)
                {
                    checkIndex = _currentWaypointIndex; // 最後のウェイポイントは現在のものをチェック
                }

                SphericalPathfinder.PathNode waypointNode = GetCachedWaypointNode(checkIndex);
                if (waypointNode != null && !waypointNode.Walkable)
                {
                    Debug.Log("[SphericalMovement] 前方のウェイポイントが通行不可になりました。経路を再計算します。");
                    RepathToFinalDestination();
                    return;
                }
            }

            // ウェイポイントへの方向を計算
            Vector3 toWaypoint = targetWaypoint - transform.position;
            Vector3 projectedDir = Vector3.ProjectOnPlane(toWaypoint, surfaceNormal).normalized;

            _moveDirection = projectedDir;
        }

        private bool HasReachedWaypoint(int index, Vector3 position, Vector3 up)
        {
            Vector3 delta = _currentPath[index] - position;
            if (delta.magnitude <= _waypointArrivalThreshold) return true;

            // 坂で丸い足元が持ち上がる分と段差だけを許容する。
            // 高さを無視すると、橋や高台の下から上の経由点まで到達扱いになる。
            float heightTolerance = Mathf.Max(_waypointArrivalThreshold,
                _maxStepHeight + GetColliderRadius() * Mathf.Tan(_maxClimbAngle * Mathf.Deg2Rad));
            if (index > 0 && !TryGetCachedRoadInfo(index, out _))
            {
                // 坂を通過した後は高度が変わっていても引き返さない。
                // ただし経路の延長線から離れた別階層は通過扱いにしない。
                Vector3 edge = _currentPath[index] - _currentPath[index - 1];
                Vector3 fromWaypointToFeet = -delta - up * GetColliderFootOffset();
                if (Vector3.Dot(fromWaypointToFeet, edge) > 0f &&
                    Vector3.ProjectOnPlane(fromWaypointToFeet, edge.normalized).magnitude <= heightTolerance)
                    return true;
            }
            float heightFromFeet = Vector3.Dot(delta, up) + GetColliderFootOffset();
            if (!_hasGroundContact || Mathf.Abs(heightFromFeet) > heightTolerance) return false;

            Vector3 tangentDelta = Vector3.ProjectOnPlane(delta, up);
            return tangentDelta.magnitude <= _waypointArrivalThreshold;
        }

        /// <summary>
        /// NPC 本体の当たり判定の水平半径を実寸で返す。
        ///
        /// ⚠️ BoxCollider を扱わずに固定値へ落ちると、スケールを変えたときに
        /// 障害物判定が実体と乖離して足踏みの原因になる。
        /// </summary>
        private float GetColliderRadius()
        {
            if (_npcCollider == null) return 0.5f;

            Vector3 lossyScale = _npcCollider.transform.lossyScale;
            float scaleX = Mathf.Abs(lossyScale.x);
            float scaleZ = Mathf.Abs(lossyScale.z);
            float maxScale = Mathf.Max(
                scaleX,
                Mathf.Max(Mathf.Abs(lossyScale.y), scaleZ));

            if (_npcCollider is SphereCollider sphereCollider)
                return sphereCollider.radius * maxScale;

            if (_npcCollider is CapsuleCollider capsuleCollider)
                return capsuleCollider.radius * maxScale;

            if (_npcCollider is BoxCollider boxCollider)
            {
                float halfWidth = boxCollider.size.x * scaleX * 0.5f;
                float halfDepth = boxCollider.size.z * scaleZ * 0.5f;
                return Mathf.Max(halfWidth, halfDepth);
            }

            return 0.5f;
        }

        /// <summary>
        /// ピボットから当たり判定の下端（足裏）までの距離を実寸で返す。
        ///
        /// ⚠️ 接地していても NPC のピボットはこの分だけ地形より上に来る（実測 0.045m）。
        /// これを差し引かずに接地判定すると、正常に立っている個体まで「浮いている」と
        /// 誤判定して段差を一切乗り越えられなくなる。
        /// </summary>
        private float GetColliderFootOffset()
        {
            if (_npcCollider == null) return 0f;

            float scaleY = Mathf.Abs(_npcCollider.transform.lossyScale.y);

            if (_npcCollider is CapsuleCollider capsuleCollider)
            {
                // direction 1 のときだけ height がローカルY軸を向く。それ以外は半径がY方向の広がりになる
                float halfExtent = capsuleCollider.direction == 1
                    ? capsuleCollider.height * 0.5f
                    : capsuleCollider.radius;
                return (halfExtent - capsuleCollider.center.y) * scaleY;
            }

            if (_npcCollider is SphereCollider sphereCollider)
                return (sphereCollider.radius - sphereCollider.center.y) * scaleY;

            if (_npcCollider is BoxCollider boxCollider)
                return (boxCollider.size.y * 0.5f - boxCollider.center.y) * scaleY;

            return 0f;
        }

        /// <summary>スケール1を基準とした移動用距離パラメータの倍率を返す。</summary>
        private float GetMovementScale()
        {
            Vector3 lossyScale = transform.lossyScale;
            return Mathf.Max(
                0.01f,
                Mathf.Max(
                    Mathf.Abs(lossyScale.x),
                    Mathf.Max(Mathf.Abs(lossyScale.y), Mathf.Abs(lossyScale.z))));
        }

        private bool ShouldRepathForBlockedPath(Vector3 targetWaypoint)
        {
            if (_pathfinder == null || _currentPath == null || _currentPath.Count == 0)
            {
                return false;
            }

            // ⚠️ _sightCheckRadius(1.61) は Prefab 固定値でスケールに追従しない。
            // 経路探索のクリアランス(0.7〜0.8m)より大きいと、グラフは通れると言うのに
            // 移動直前で必ずブロックされ、再探索を繰り返して足踏みになる。
            float checkRadius = Mathf.Max(
                0.01f,
                GetColliderRadius() + _movementBlockCheckSkin);

            if (IsWaypointNodeBlocked(_currentWaypointIndex))
            {
                return true;
            }

            // 障害物の内側へ押された個体には外へ歩く余地を残す。先の区間と実衝突は引き続き検査する。
            bool startsInsideObstacle = HasBlockingObstacle(transform.position, checkRadius) ||
                _pathfinder.IsBlockedByPlacementJudge(transform.position);
            if (!startsInsideObstacle &&
                _pathfinder.IsSegmentBlocked(transform.position, targetWaypoint, checkRadius))
            {
                return true;
            }

            int nextIndex = _currentWaypointIndex + 1;
            if (nextIndex >= _currentPath.Count)
            {
                return false;
            }

            if (IsWaypointNodeBlocked(nextIndex))
            {
                return true;
            }

            return _pathfinder.IsSegmentBlocked(targetWaypoint, _currentPath[nextIndex], checkRadius);
        }

        private bool IsWaypointNodeBlocked(int waypointIndex)
        {
            if (_pathfinder == null || _currentPath == null ||
                waypointIndex < 0 || waypointIndex >= _currentPath.Count)
            {
                return false;
            }

            SphericalPathfinder.PathNode waypointNode = GetCachedWaypointNode(waypointIndex);
            return waypointNode != null && !waypointNode.Walkable;
        }

        private void RepathToFinalDestination()
        {
            if (_currentPath == null || _currentPath.Count == 0)
            {
                OnMoveFailed?.Invoke();
                return;
            }

            if (++_consecutiveStuckCount >= 4)
            {
                StopMove();
                OnMoveFailed?.Invoke();
                return;
            }

            Vector3 finalDestination = _currentPath[_currentPath.Count - 1];
            _repathCooldownTimer = 1.0f;
            MoveToAsync(finalDestination, true).Forget();
        }

        private void ResetStuckTracking()
        {
            _stuckCheckTimer = 0f;
            _stuckTimer = 0f;
            _lastStuckCheckPosition = transform.position;
            _lastStuckWaypointIndex = _currentWaypointIndex;
            _lastStuckWaypointDistance = _currentPath != null && _currentWaypointIndex < _currentPath.Count
                ? Vector3.Distance(transform.position, _currentPath[_currentWaypointIndex])
                : float.PositiveInfinity;
        }

        private void UpdateStuckDetection()
        {
            if (_currentPath == null || _currentPath.Count == 0) return;
            if (_isCalculatingPath || _repathCooldownTimer > 0f) return;

            _stuckCheckTimer += Time.fixedDeltaTime;
            float checkInterval = Mathf.Max(0.1f, _stuckCheckInterval);
            if (_stuckCheckTimer < checkInterval) return;

            Vector3 surfaceNormal = GetSurfaceNormal();
            Vector3 movedVector = Vector3.ProjectOnPlane(transform.position - _lastStuckCheckPosition, surfaceNormal);
            float movedDistance = movedVector.magnitude;
            // 小型・低速NPCが通常の登坂速度で進んでいるだけなら、横への脱出を発動しない。
            float expectedDistance = _moveSpeed * _uphillSpeedFactor * _stuckCheckTimer;
            float minMoveDistance = Mathf.Min(_stuckMinMoveDistance * GetMovementScale(),
                Mathf.Max(0.001f, expectedDistance * 0.25f));

            float waypointDistance = Vector3.Distance(transform.position, _currentPath[_currentWaypointIndex]);
            bool madeProgress = _currentWaypointIndex != _lastStuckWaypointIndex ||
                                _lastStuckWaypointDistance - waypointDistance >= minMoveDistance;
            if (movedDistance < minMoveDistance || !madeProgress)
            {
                _stuckTimer += _stuckCheckTimer;
            }
            else
            {
                _stuckTimer = 0f;
                _consecutiveStuckCount = 0;
                _nextStuckLogTime = 0f;
            }

            _lastStuckCheckPosition = transform.position;
            _lastStuckWaypointIndex = _currentWaypointIndex;
            _lastStuckWaypointDistance = waypointDistance;
            _stuckCheckTimer = 0f;

            if (_stuckTimer < _stuckRepathTime) return;

            _stuckTimer = 0f;
            _consecutiveStuckCount++;

            // 同じ目的地への再探索が成功し続けても、実際に進めなければ徘徊先を選び直す。
            if (_consecutiveStuckCount >= 4)
            {
                StopMove();
                OnMoveFailed?.Invoke();
                return;
            }

            // 登れない斜面が原因で詰まっているなら、その区間をグラフから外して別ルートを引かせる。
            // 実際に通ろうとしている区間だけを評価し、障害物越しにウェイポイントを飛ばさない。
            if (TryBlockUnclimbablePathSegment())
            {
                return;
            }

            BeginStuckEscape();

            if (Time.time >= _nextStuckLogTime)
            {
                Debug.Log(
                    "[SphericalMovement] スタックを検知しました。横方向への脱出を試みます。 " +
                    GetStuckTerrainDiagnostics());
                _nextStuckLogTime = Time.time + StuckLogSuppressDuration;
            }

            // 初回は同じ経路上での脱出を優先し、継続時だけ再探索する。
            if (_consecutiveStuckCount >= 2)
            {
                RepathToFinalDestination();
            }
        }

        /// <summary>
        /// 詰まった原因が「登坂限界を超える斜面」なら、いま通ろうとしている区間を
        /// 経路グラフから通行不可にして再探索する。
        ///
        /// ⚠️ グラフは全NPCで共有されているので、詰まったら何でも封鎖してはいけない。
        /// NPC同士の押し合いや建築物で一時的に詰まっただけの場所まで塞ぐと、
        /// プレイが長くなるほど歩ける範囲が痩せていく。
        /// ここでは実際に前方の地形を測り、登坂補助が完全に切れる角度を超えたときだけ封鎖する。
        /// </summary>
        /// <returns>封鎖して再探索したら true</returns>
        private bool TryBlockUnclimbablePathSegment()
        {
            if (_pathfinder == null || _currentPath == null) return false;
            if (_currentWaypointIndex <= 0 || _currentWaypointIndex >= _currentPath.Count) return false;

            // ⚠️ 空中に居るときは封鎖しない。落下中のNPCは水平移動がほぼ0なのでスタック判定が成立し、
            // そのまま崖の壁面を測って健全なエッジを封鎖してしまう。
            if (!_hasGroundContact) return false;

            // ⚠️ 前の周回でウェイポイントが飛ばされていると、いま居る区間と封鎖する区間が食い違う。
            // 区間の始点から離れすぎているときは封鎖しない（無関係なエッジを塞がないため）。
            Vector3 segmentStart = _currentPath[_currentWaypointIndex - 1];
            if ((transform.position - segmentStart).sqrMagnitude >
                MaxBlockSegmentStartDistance * MaxBlockSegmentStartDistance)
            {
                return false;
            }

            Vector3 surfaceNormal = GetSurfaceNormal();
            Vector3 toWaypoint = Vector3.ProjectOnPlane(
                _currentPath[_currentWaypointIndex] - transform.position, surfaceNormal);
            if (toWaypoint.sqrMagnitude <= 0.0001f) return false;

            if (!TryGetForwardSlopeAngle(toWaypoint.normalized, surfaceNormal, out float forwardSlopeAngle))
            {
                return false;
            }

            // 補助が完全に切れる角度を超えたときだけ封鎖する（誤封鎖を避けるため厳しめに取る）
            if (forwardSlopeAngle <= _maxClimbAngle + SlopeAssistFadeAngle)
            {
                return false;
            }

            if (!_pathfinder.BlockEdgeBetween(segmentStart, _currentPath[_currentWaypointIndex]))
            {
                return false;
            }

            // 対処したので、次のスタックは「まず横へ脱出」から始めさせる
            _consecutiveStuckCount = 0;

            if (Time.time >= _nextBlockedSegmentLogTime)
            {
                _nextBlockedSegmentLogTime = Time.time + BlockedSegmentLogSuppressDuration;
                Debug.Log(
                    $"[SphericalMovement] {name} の前方が {forwardSlopeAngle:F0}度 で登坂限界を超えているため、" +
                    $"その区間を通行不可にして再探索します。（累計 {_pathfinder.BlockedEdgeCount} 区間）");
            }

            RepathToFinalDestination();
            return true;
        }

        private void BeginStuckEscape()
        {
            Vector3 surfaceNormal = GetSurfaceNormal();
            Vector3 forward = Vector3.ProjectOnPlane(_moveDirection, surfaceNormal);
            if (forward.sqrMagnitude <= 0.001f)
            {
                forward = Vector3.ProjectOnPlane(transform.forward, surfaceNormal);
            }

            if (forward.sqrMagnitude <= 0.001f)
                return;

            float side = _consecutiveStuckCount % 2 == 0 ? -1f : 1f;
            _stuckEscapeDirection = Vector3.Cross(surfaceNormal, forward.normalized).normalized * side;
            _stuckEscapeTimer = StuckEscapeDuration;
        }

        private void ApplyStuckEscape()
        {
            if (!_isMoving || _stuckEscapeTimer <= 0f || _stuckEscapeDirection.sqrMagnitude <= 0.001f)
                return;

            _stuckEscapeTimer -= Time.fixedDeltaTime;
            // 通常の速度制御と同じ目標方向へ入れる。別の力だと直後の速度制御に打ち消される。
            _moveDirection = Vector3.ProjectOnPlane(_stuckEscapeDirection, GetSurfaceNormal()).normalized;
        }

        private string GetStuckTerrainDiagnostics()
        {
            if (_moveDirection.sqrMagnitude <= 0.001f)
                return "進行方向が無いため前方地形を診断できません。";

            Vector3 currentPosition = transform.position;
            if (!TryGetTerrainHeight(currentPosition, out float currentHeight, out _))
                return "現在位置の地形面を検出できません。";

            Vector3 forward = _moveDirection.normalized;
            return "前方地形: " +
                   GetTerrainProbeDescription(currentPosition, forward, 0.3f, currentHeight) + " / " +
                   GetTerrainProbeDescription(currentPosition, forward, 0.6f, currentHeight) + " / " +
                   GetTerrainProbeDescription(currentPosition, forward, 0.9f, currentHeight);
        }

        private string GetTerrainProbeDescription(
            Vector3 currentPosition,
            Vector3 forward,
            float distance,
            float currentHeight)
        {
            Vector3 probePosition = currentPosition + forward * distance;
            if (!TryGetTerrainHeight(probePosition, out float terrainHeight, out RaycastHit hit))
                return $"{distance:F1}m先=地形未検出";

            int heightDifferenceMillimeters =
                Mathf.RoundToInt((terrainHeight - currentHeight) * 1000f);
            string terrainName = hit.collider != null ? hit.collider.name : "不明";
            return $"{distance:F1}m先={terrainName} " +
                   $"{heightDifferenceMillimeters:+0;-0;0}mm";
        }

        /// <summary>
        /// 視線が通る限りウェイポイントを飛ばす（ストリングプリング）
        /// </summary>
        private void TrySkipWaypoints()
        {
            if (_currentPath == null || _currentWaypointIndex >= _currentPath.Count - 1)
                return;

            int skipTo = _currentWaypointIndex;
            Vector3 currentPos = transform.position;
            // ⚠️ _sightCheckRadius(1.61) は Prefab 固定値でスケールに追従しない。
            // 経路探索のクリアランス(0.7〜0.8m)より大きいと、グラフは通れると言うのに
            // 移動直前で必ずブロックされ、再探索を繰り返して足踏みになる。
            float checkRadius = Mathf.Max(
                0.01f,
                GetColliderRadius() + _movementBlockCheckSkin);

            for (int i = _currentWaypointIndex + 1; i < _currentPath.Count; i++)
            {
                Vector3 targetPos = _currentPath[i];
                Vector3 dir = (targetPos - currentPos).normalized;
                float dist = Vector3.Distance(currentPos, targetPos);

                // SphereCast で障害物に当たるかチェック
                if (SphereCastBlockingObstacle(currentPos, checkRadius, dir, dist, out _))
                {
                    break; // 障害物があったのでこれ以上スキップできない
                }

                skipTo = i;
            }

            if (skipTo > _currentWaypointIndex)
            {
                _currentWaypointIndex = skipTo;
            }

        }

        /// <summary>
        /// 道コストWaypointが連続する区間だけ、道幅に応じて先のWaypointへ進める。
        /// </summary>
        private bool TryAdvanceRoadWaypoints()
        {
            if (_pathfinder == null || _currentPath == null || _currentWaypointIndex >= _currentPath.Count - 1)
                return false;

            if (!TryGetCachedRoadInfo(_currentWaypointIndex, out float roadRadius))
                return false;

            float maxAdvanceDistance = Mathf.Clamp(
                roadRadius * _roadWaypointAdvanceRadiusMultiplier,
                _roadWaypointAdvanceMinDistance,
                Mathf.Max(_roadWaypointAdvanceMinDistance, _roadWaypointAdvanceMaxDistance));

            if (maxAdvanceDistance <= 0f)
                return false;

            int advanceTo = _currentWaypointIndex;
            Vector3 currentPos = transform.position;
            // ⚠️ _sightCheckRadius(1.61) は Prefab 固定値でスケールに追従しない。
            // 経路探索のクリアランス(0.7〜0.8m)より大きいと、グラフは通れると言うのに
            // 移動直前で必ずブロックされ、再探索を繰り返して足踏みになる。
            float checkRadius = Mathf.Max(
                0.01f,
                GetColliderRadius() + _movementBlockCheckSkin);

            for (int i = _currentWaypointIndex + 1; i < _currentPath.Count; i++)
            {
                Vector3 targetPos = _currentPath[i];
                if (!TryGetCachedRoadInfo(i, out float targetRoadRadius))
                    break;

                float allowedDistance = Mathf.Clamp(
                    Mathf.Max(roadRadius, targetRoadRadius) * _roadWaypointAdvanceRadiusMultiplier,
                    _roadWaypointAdvanceMinDistance,
                    Mathf.Max(_roadWaypointAdvanceMinDistance, _roadWaypointAdvanceMaxDistance));

                float distance = Vector3.Distance(currentPos, targetPos);
                if (distance > allowedDistance)
                    break;

                if (distance > 0.001f)
                {
                    Vector3 direction = (targetPos - currentPos) / distance;
                    if (SphereCastBlockingObstacle(currentPos, checkRadius, direction, distance, out _))
                        break;
                }

                advanceTo = i;
            }

            if (advanceTo <= _currentWaypointIndex)
                return false;

            _currentWaypointIndex = advanceTo;
            return true;
        }

        private bool TryGetRoadWaypointInfo(Vector3 waypoint, out float multiplier, out float radius)
        {
            multiplier = 1f;
            radius = 0f;

            return _pathfinder != null &&
                   _pathfinder.TryGetPathCostInfo(waypoint, out multiplier, out radius) &&
                   multiplier < 0.999f;
        }

        /// <summary>
        /// ウェイポイント情報キャッシュを最新化する。
        /// 経路インスタンスが変わったとき、またはグラフバージョンが変わったときのみ再構築する。
        /// </summary>
        private void EnsureWaypointInfoCache()
        {
            if (_pathfinder == null || _currentPath == null)
                return;

            if (_waypointInfos != null &&
                ReferenceEquals(_waypointInfoPath, _currentPath) &&
                _waypointInfoGraphVersion == _pathfinder.GraphVersion)
                return;

            RebuildWaypointInfoCache();
        }

        private void RebuildWaypointInfoCache()
        {
            _waypointInfos = new WaypointInfo[_currentPath.Count];
            for (int i = 0; i < _currentPath.Count; i++)
            {
                Vector3 waypoint = _currentPath[i];
                bool isRoad = TryGetRoadWaypointInfo(waypoint, out _, out float roadRadius);
                _waypointInfos[i] = new WaypointInfo
                {
                    IsRoad = isRoad,
                    RoadRadius = roadRadius,
                    Node = _pathfinder.GetNearestNode(waypoint)
                };
            }

            _waypointInfoPath = _currentPath;
            _waypointInfoGraphVersion = _pathfinder.GraphVersion;
        }

        private bool TryGetCachedRoadInfo(int waypointIndex, out float roadRadius)
        {
            roadRadius = 0f;
            if (_waypointInfos == null || waypointIndex < 0 || waypointIndex >= _waypointInfos.Length)
                return false;

            roadRadius = _waypointInfos[waypointIndex].RoadRadius;
            return _waypointInfos[waypointIndex].IsRoad;
        }

        private SphericalPathfinder.PathNode GetCachedWaypointNode(int waypointIndex)
        {
            if (_waypointInfos == null || waypointIndex < 0 || waypointIndex >= _waypointInfos.Length)
                return null;

            return _waypointInfos[waypointIndex].Node;
        }

        /// <summary>惑星表面法線を返す</summary>
        public Vector3 GetSurfaceNormal()
        {
            if (_planet == null) return Vector3.up;
            return _planet.GetSurfaceNormal(transform.position);
        }

        /// <summary>
        /// 球面上のランダムな目的地座標を返す。
        /// WanderState から呼ばれる。
        /// </summary>
        public Vector3 GetRandomSurfacePoint()
        {
            if (_planet == null) return transform.position;

            Vector3 center = _planet.transform.position;
            float radius   = _planet.PlanetRadius;

            for (int i = 0; i < 30; i++)
            {
                Vector3 dir     = Random.onUnitSphere;
                Vector3 origin  = center + dir * (radius + 5f);
                Vector3 rayDir  = (center - origin).normalized;

                if (NpcGroundQuery.SphereCast(origin, _groundCastRadius, rayDir,
                    radius + 10f, GetGroundLayer(), out RaycastHit hit))
                {
                    return hit.point;
                }
            }

            // フォールバック：表面上の点を近似で返す
            return center + Random.onUnitSphere.normalized * radius;
        }

        public bool TryGetBuildObjectHabitDestination(out Vector3 destination)
        {
            destination = Vector3.zero;
            if (TryGetRoadEndpointHabitDestination(out destination))
                return true;

            if (!TryFindNpcHabitBuildObject(out BuildObjectCtrl target))
                return false;

            bool approach = Random.value <= target.NpcApproachChance;
            destination = approach
                ? GetBuildObjectApproachPoint(target)
                : GetBuildObjectLeavePoint(target);
            return true;
        }

        private bool TryGetRoadEndpointHabitDestination(out Vector3 destination)
        {
            destination = Vector3.zero;
            if (!_enableRoadEndpointDestination || _pathfinder == null)
                return false;

            return _pathfinder.TryGetRoadEndpointDestination(
                transform.position,
                Mathf.Max(0f, _roadEndpointSearchRadius),
                Mathf.Max(0f, _roadEndpointStartDistance),
                Mathf.Max(0f, _roadEndpointMinLength),
                out destination);
        }

        public bool IsBuildObjectDestinationBlocked(Vector3 position, float radius)
        {
            return HasBlockingObstacle(position, radius);
        }

        private bool TryFindNpcHabitBuildObject(out BuildObjectCtrl target)
        {
            target = null;
            float nearestSqr = float.MaxValue;
            int hitCount = Physics.OverlapSphereNonAlloc(
                transform.position,
                Mathf.Max(0.1f, _buildObjectHabitSearchRadius),
                _buildObjectInfluenceHits,
                _obstacleLayerMask,
                ObstacleQuery);

            for (int i = 0; i < hitCount; i++)
            {
                Collider hit = _buildObjectInfluenceHits[i];
                if (hit == null) continue;

                BuildObjectCtrl buildObjectCtrl = hit.GetComponentInParent<BuildObjectCtrl>();
                if (buildObjectCtrl == null || !buildObjectCtrl.AttractsNpcWanderDestination)
                    continue;

                float sqrDistance = (buildObjectCtrl.transform.position - transform.position).sqrMagnitude;
                if (sqrDistance >= nearestSqr)
                    continue;

                nearestSqr = sqrDistance;
                target = buildObjectCtrl;
            }

            return target != null;
        }

        private Vector3 GetBuildObjectApproachPoint(BuildObjectCtrl target)
        {
            Vector3 surfaceNormal = GetSurfaceNormalAt(target.transform.position);
            Vector3 reference = Vector3.ProjectOnPlane(transform.position - target.transform.position, surfaceNormal);
            if (reference.sqrMagnitude <= 0.001f)
                reference = Vector3.ProjectOnPlane(target.transform.forward, surfaceNormal);
            if (reference.sqrMagnitude <= 0.001f)
                reference = Vector3.Cross(surfaceNormal, Vector3.right);
            if (reference.sqrMagnitude <= 0.001f)
                reference = Vector3.Cross(surfaceNormal, Vector3.forward);

            reference.Normalize();
            Vector3 direction = Quaternion.AngleAxis(Random.Range(0f, 360f), surfaceNormal) * reference;
            float distance = Random.Range(target.NpcApproachMinDistance, target.NpcApproachMaxDistance);
            return ProjectToPlanetSurface(target.transform.position + direction * distance);
        }

        private Vector3 GetBuildObjectLeavePoint(BuildObjectCtrl target)
        {
            Vector3 surfaceNormal = GetSurfaceNormalAt(target.transform.position);
            Vector3 away = Vector3.ProjectOnPlane(transform.position - target.transform.position, surfaceNormal);
            if (away.sqrMagnitude <= 0.001f)
                away = Vector3.ProjectOnPlane(Random.onUnitSphere, surfaceNormal);
            if (away.sqrMagnitude <= 0.001f)
                away = Vector3.Cross(surfaceNormal, Vector3.right);

            away.Normalize();
            return ProjectToPlanetSurface(target.transform.position + away * target.NpcLeaveDistance);
        }

        internal Vector3 ProjectToPlanetSurface(Vector3 worldPosition)
        {
            if (_planet == null) return worldPosition;

            Vector3 center = _planet.transform.position;
            Vector3 direction = worldPosition - center;
            if (direction.sqrMagnitude <= 0.001f)
                direction = transform.position - center;
            if (direction.sqrMagnitude <= 0.001f)
                direction = Random.onUnitSphere;

            direction.Normalize();
            float radius = _planet.PlanetRadius;
            Vector3 origin = center + direction * (radius + 5f);
            Vector3 rayDir = (center - origin).normalized;

            if (NpcGroundQuery.SphereCast(origin, _groundCastRadius, rayDir, radius + 10f, GetGroundLayer(), out RaycastHit hit))
            {
                return hit.point;
            }

            return center + direction * radius;
        }

        private Vector3 GetSurfaceNormalAt(Vector3 worldPosition)
        {
            return _planet != null ? _planet.GetSurfaceNormal(worldPosition) : Vector3.up;
        }

        // ---------------------------------------------------------------
        // 物理 / 移動 内部処理
        // ---------------------------------------------------------------

        /// <summary>
        /// 地形をすり抜けて惑星コアへ沈んだNPCを地表へ復帰させる。
        ///
        /// ⚠️ 接地スナップの SphereCast は足元から _groundCastDistance(3m) しか届かないため、
        /// いったん地表より2m以上深く潜ると復帰用の上向き力が一切かからなくなり、
        /// 重力だけで惑星中心まで落ちてコアの中で足踏みし続ける。
        /// </summary>
        /// <returns>救済を実行したか（true のときは以降の物理処理をスキップする）</returns>
        private bool TryRescueFallThrough()
        {
            if (_fallThroughRescueRadiusRatio <= 0f) return false;

            Vector3 planetCenter = _planet.transform.position;
            float rescueRadius = _planet.PlanetRadius * _fallThroughRescueRadiusRatio;
            if ((transform.position - planetCenter).sqrMagnitude >= rescueRadius * rescueRadius)
            {
                return false;
            }

            if (!TryGetSurfaceRescuePoint(out Vector3 rescuePoint))
            {
                return false;
            }

            StopMove();

            Vector3 up = (rescuePoint - planetCenter).normalized;
            rescuePoint += up * (GetColliderFootOffset() + StepLiftClearance);
            Quaternion rescueRotation = Quaternion.FromToRotation(transform.up, up) * transform.rotation;

            _rb.linearVelocity = Vector3.zero;
            _rb.angularVelocity = Vector3.zero;
            transform.SetPositionAndRotation(rescuePoint, rescueRotation);
            _rb.position = rescuePoint;
            _rb.rotation = rescueRotation;

            ResetStuckTracking();
            _lastGroundContactTime = -999f;
            _hasGroundContact = false;
            _stepAwaitingGroundContact = false;

            if (Time.time >= _nextFallThroughRescueLogTime)
            {
                _nextFallThroughRescueLogTime = Time.time + FallThroughRescueLogSuppressDuration;
                Debug.LogWarning(
                    $"[SphericalMovement] {name} が地形をすり抜けて惑星コアへ沈んだため地表へ復帰させました。" +
                    $"復帰先={rescuePoint}");
            }

            OnMoveFailed?.Invoke();
            return true;
        }

        /// <summary>
        /// 復帰先となる地表の座標を返す。
        /// ナビグラフの最大連結成分から選ぶため、復帰後に必ず経路探索できる。
        /// </summary>
        private bool TryGetSurfaceRescuePoint(out Vector3 rescuePoint)
        {
            rescuePoint = Vector3.zero;

            if (_pathfinder != null && _pathfinder.TryGetSpawnPoint(out rescuePoint))
            {
                return true;
            }

            // グラフが使えない場合は、現在の方位の真上から地形へレイキャストする
            Vector3 planetCenter = _planet.transform.position;
            Vector3 toNpc = transform.position - planetCenter;
            Vector3 up = toNpc.sqrMagnitude > 0.001f ? toNpc.normalized : Random.onUnitSphere;
            Vector3 origin = planetCenter + up * (_planet.PlanetRadius + 5f);

            if (NpcGroundQuery.Raycast(
                    origin,
                    -up,
                    _planet.PlanetRadius + 10f,
                    GetGroundLayer(),
                    out RaycastHit hit))
            {
                rescuePoint = hit.point;
                return true;
            }

            return false;
        }

        /// <summary>
        /// 水没した位置に居るNPCを、最寄りの通行可能な陸へ直接歩かせる。
        /// 陸へ向かって移動させた分は true を返し、通常の経路追従を止める。
        ///
        /// ⚠️ ここで <see cref="MoveTo"/>（A*）を使ってはいけない。
        /// 経路探索は開始も目標も GetNearestWalkableNode でスナップするため、
        /// 「最寄りの陸ノード」を目標にすると開始＝目標になり、ウェイポイント1個の経路しか返らない。
        /// さらに到達通知が状態機械へ飛んで、徘徊の目的地を横取りしてしまう。
        /// なのでこの処理は経路探索もイベントも介さず、目標へ直接ステアリングする。
        ///
        /// ⚠️ 経路探索のノードは最大水位で水没する場所を通行不可にしてあるので、通常はここへ入らない。
        /// NPCが物理的に押し流された場合や、グラフを使わないスポーン経路で水没方位に湧いた場合の保険。
        /// テレポートはしないので、周囲を完全に水で囲まれた地形に取り残されると戻れない。
        /// </summary>
        private bool TryEscapeFromWater()
        {
            if (_isWaterEscapeSuspended)
            {
                _isEscapingWater = false;
                return false;
            }

            _waterEscapeTimer += Time.fixedDeltaTime;
            if (_waterEscapeTimer >= Mathf.Max(0.1f, _waterEscapeCheckInterval))
            {
                _waterEscapeTimer = 0f;
                UpdateWaterEscapeTarget();
            }

            if (!_isEscapingWater) return false;

            Vector3 surfaceNormal = GetSurfaceNormal();
            Vector3 toTarget = Vector3.ProjectOnPlane(_waterEscapeTarget - transform.position, surfaceNormal);
            if (toTarget.sqrMagnitude <= 0.0001f) return false;

            _moveDirection = toTarget.normalized;
            ApplyMovement();
            return true;
        }

        /// <summary>
        /// 水没しているかを判定し、していれば向かう先の陸を決める。
        /// </summary>
        private void UpdateWaterEscapeTarget()
        {
            if (!TryGetTerrainApplier(out HomePlanetTerrainApplier terrainApplier) || _pathfinder == null)
            {
                _isEscapingWater = false;
                return;
            }

            Vector3 planetCenter = _planet.transform.position;
            if (!terrainApplier.IsWorldDirectionSubmergedAtMaxWaterLevel(transform.position - planetCenter))
            {
                _isEscapingWater = false;
                return;
            }

            SphericalPathfinder.PathNode landNode = _pathfinder.GetNearestNode(transform.position, true);
            if (landNode == null)
            {
                _isEscapingWater = false;
                if (Time.time >= _nextWaterEscapeLogTime)
                {
                    _nextWaterEscapeLogTime = Time.time + WaterEscapeLogSuppressDuration;
                    Debug.LogWarning(
                        $"[SphericalMovement] {name} が水没する位置に居ますが、上がれる陸が見つかりませんでした。");
                }
                return;
            }

            _waterEscapeTarget = landNode.Position;
            if (_isEscapingWater) return;

            _isEscapingWater = true;

            // ⚠️ 経路追従を黙って止めると、状態機械は到達も失敗も受け取れないまま待ち続ける。
            // 移動失敗として通知し、次の目的地を選び直させる。
            bool wasMoving = _isMoving;
            StopMove();
            if (wasMoving) OnMoveFailed?.Invoke();

            if (Time.time >= _nextWaterEscapeLogTime)
            {
                _nextWaterEscapeLogTime = Time.time + WaterEscapeLogSuppressDuration;
                Debug.Log($"[SphericalMovement] {name} が水没する位置に居るため最寄りの陸へ移動します。");
            }
        }

        /// <summary>
        /// ホーム惑星の地形適用コンポーネントを一度だけ解決する。
        /// カジノ惑星には存在しないので、その場合は常に false を返して水場処理を丸ごと止める。
        /// </summary>
        private bool TryGetTerrainApplier(out HomePlanetTerrainApplier terrainApplier)
        {
            if (!_hasResolvedTerrainApplier)
            {
                _hasResolvedTerrainApplier = true;
                _planet.TryGetComponent(out _terrainApplier);
            }

            terrainApplier = _terrainApplier;
            return terrainApplier != null;
        }

        private void ApplyGravity()
        {
            Vector3 gravityDir = _planet.GetGravityDirection(transform.position);
            _rb.AddForce(gravityDir * _gravityStrength, ForceMode.Acceleration);
        }

        /// <summary>会話などで体を向ける対象を設定する。回転は物理更新でまとめて反映する。</summary>
        public void SetFacingTarget(Transform target, float rotationSpeed)
        {
            _facingTarget = target;
            _facingRotationSpeed = Mathf.Max(0f, rotationSpeed);
        }

        public void ClearFacingTarget()
        {
            _facingTarget = null;
        }

        private void ApplyRotation()
        {
            Vector3 targetUp = GetSurfaceNormal();
            // 補間済みのTransformを基準にすると、描画フレームの回転が次の物理更新で巻き戻る。
            // 会話・歩行・直立姿勢をRigidbodyの姿勢から計算し、1物理フレームに一度だけ反映する。
            Quaternion currentRot = _rb.rotation;
            Quaternion targetRot = Quaternion.FromToRotation(currentRot * Vector3.up, targetUp) * currentRot;
            float speed = _uprightSmoothSpeed;
            Vector3 direction = _facingTarget != null
                ? _facingTarget.position - _rb.position
                : _moveDirection;
            direction = Vector3.ProjectOnPlane(direction, targetUp);
            if (direction.sqrMagnitude > 0.001f)
            {
                targetRot = Quaternion.LookRotation(direction.normalized, targetUp);
                speed = _facingTarget != null ? _facingRotationSpeed : _rotationSmoothSpeed;
            }
            _rb.MoveRotation(Quaternion.Slerp(currentRot, targetRot, speed * Time.fixedDeltaTime));
        }

        private void SnapToGround()
        {
            if (TryMaintainStepSupport(GetSurfaceNormal())) return;

            _groundCastFrame++;
            if (_groundCastFrame % Mathf.Max(1, _groundCastInterval) != 0) return;

            float movementScale = GetMovementScale();
            Vector3 up     = GetSurfaceNormal();
            float originOffset = _groundCastOriginOffset * movementScale;
            float castRadius = _groundCastRadius * movementScale;
            float castDistance = _groundCastDistance * movementScale;
            Vector3 origin = transform.position + up * originOffset;

            if (NpcGroundQuery.SphereCast(origin, castRadius, -up,
                castDistance, GetGroundLayer(), out RaycastHit hit))
            {
                // hit.distance は球中心の移動距離なので、実際の接触点をキャスト軸へ投影して距離を求める。
                float desiredDist = originOffset + GetColliderFootOffset();
                float currentDist = Vector3.Dot(origin - hit.point, up);
                float error       = desiredDist - currentDist;
                // メッシュの継ぎ目では実接触が抜けることがある。足裏の真下にも床がある場合だけ、
                // 浅い沈み込みを戻す。バネ力だけでは重力に負け、床下へ落ち切ってしまう。
                if (error > StepLiftClearance && error <= _maxStepHeight && _npcCollider != null &&
                    NpcGroundQuery.Raycast(origin, -up, castDistance + castRadius, GetGroundLayer(),
                        out RaycastHit floorHit) && Vector3.Angle(floorHit.normal, up) <= _maxClimbAngle)
                {
                    float depth = desiredDist - Vector3.Dot(origin - floorHit.point, up);
                    Vector3 lift = up * (depth + StepLiftClearance);
                    if (depth > StepLiftClearance && depth <= _maxStepHeight && HasStepClearance(lift))
                    {
                        _rb.position += lift;
                        float fallingSpeed = Vector3.Dot(_rb.linearVelocity, up);
                        if (fallingSpeed < 0f) _rb.linearVelocity -= up * fallingSpeed;
                        hit = floorHit;
                        currentDist = desiredDist + StepLiftClearance;
                        error = -StepLiftClearance;
                    }
                }
                if (Mathf.Abs(error) <= Mathf.Max(_maxStepHeight, _groundContactTolerance))
                    _rb.AddForce(up * error * _groundSnapStrength, ForceMode.Acceleration);

                // 踏んでいる面の法線を保持する（移動の斜面補正が使う。レイキャストは増やさない）。
                // ⚠️ 実接触があればそれを最優先する。キャストの隙間だけで判定すると、
                // 凹凸の上に乗っているNPCを「浮いている」と誤判定して補助が全部止まる。
                float footGap = currentDist - originOffset - GetColliderFootOffset();
                bool physicalContact = Time.time - _lastGroundContactTime <= GroundContactGraceDuration;
                _hasGroundContact = physicalContact ||
                    (Mathf.Abs(footGap) <= _groundContactTolerance &&
                     Vector3.Angle(hit.normal, up) <= _maxClimbAngle);
                _groundNormal = physicalContact
                    ? _lastGroundContactNormal
                    : (_hasGroundContact ? hit.normal : up);
                // 継ぎ目などで実接触が届かなくても、足裏の真下へ着地したことが確認できれば次の段へ進む。
                // 前の床が足元から離れたままなら解除せず、同じ段差による追加浮上を防ぐ。
                if (_stepAwaitingGroundContact && _hasGroundContact &&
                    Vector3.Dot(_rb.linearVelocity, up) <= 0.1f &&
                    NpcGroundQuery.Raycast(origin, -up, castDistance + castRadius, GetGroundLayer(),
                        out RaycastHit landingHit) && Vector3.Angle(landingHit.normal, up) <= _maxClimbAngle)
                {
                    float landingGap = Vector3.Dot(_rb.position - landingHit.point, up) - GetColliderFootOffset();
                    if (Mathf.Abs(landingGap) <= _groundContactTolerance)
                        _stepAwaitingGroundContact = false;
                }
            }
            else
            {
                _hasGroundContact = Time.time - _lastGroundContactTime <= GroundContactGraceDuration;
                _groundNormal = _hasGroundContact ? _lastGroundContactNormal : up;
            }
        }

        private void ApplyBuildObjectTraceMovement()
        {
            if (_moveDirection.sqrMagnitude <= 0.001f)
                return;

            // 検索（OverlapSphere＋GetComponentInParent）はTick分散で間引き、対象をキャッシュする
            _traceSearchFrame++;
            if (_traceSearchFrame % Mathf.Max(1, _buildObjectTraceSearchInterval) == 0)
            {
                TryFindTraceBuildObject(out _cachedTraceTarget, out _);
            }

            BuildObjectCtrl target = _cachedTraceTarget;
            if (target == null)
                return;

            float distance = Vector3.Distance(transform.position, target.transform.position);
            if (distance > target.NpcTraceRadius)
                return;

            Vector3 pathDirection = _moveDirection;
            Vector3 surfaceNormal = GetSurfaceNormal();
            Vector3 traceDirection = Vector3.ProjectOnPlane(target.NpcTraceWorldDirection, surfaceNormal);
            if (traceDirection.sqrMagnitude <= 0.001f)
            {
                Vector3 toObject = Vector3.ProjectOnPlane(target.transform.position - transform.position, surfaceNormal);
                if (toObject.sqrMagnitude <= 0.001f)
                    return;

                traceDirection = Vector3.Cross(surfaceNormal, toObject);
            }

            traceDirection.Normalize();
            if (Vector3.Dot(traceDirection, pathDirection) < 0f)
                traceDirection = -traceDirection;

            float alignment = Vector3.Dot(traceDirection, pathDirection);
            if (alignment < 0.75f)
                return;

            float radius = Mathf.Max(0.01f, target.NpcTraceRadius);
            float proximity = Mathf.Clamp01(1f - distance / radius);
            float alignmentWeight = Mathf.InverseLerp(0.75f, 1f, alignment);
            float blend = Mathf.Min(target.NpcTraceBlend, 0.25f) * proximity * alignmentWeight;
            _moveDirection = Vector3.Slerp(pathDirection, traceDirection, blend).normalized;
        }

        private bool TryFindTraceBuildObject(out BuildObjectCtrl target, out float distance)
        {
            target = null;
            distance = float.MaxValue;
            int hitCount = Physics.OverlapSphereNonAlloc(
                transform.position,
                Mathf.Max(0.1f, _buildObjectTraceSearchRadius),
                _buildObjectInfluenceHits,
                _obstacleLayerMask,
                ObstacleQuery);

            for (int i = 0; i < hitCount; i++)
            {
                Collider hit = _buildObjectInfluenceHits[i];
                if (hit == null) continue;

                BuildObjectCtrl buildObjectCtrl = hit.GetComponentInParent<BuildObjectCtrl>();
                if (buildObjectCtrl == null || !buildObjectCtrl.EnableNpcTraceMovement)
                    continue;

                float currentDistance = Vector3.Distance(transform.position, buildObjectCtrl.transform.position);
                if (currentDistance > buildObjectCtrl.NpcTraceRadius || currentDistance >= distance)
                    continue;

                target = buildObjectCtrl;
                distance = currentDistance;
            }

            return target != null;
        }

        private void ApplyMovement()
        {
            if (RabbitHolding)
            {
                SetMovementFriction(false);
                Vector3 supportNormal = _hasGroundContact ? _groundNormal : GetSurfaceNormal();
                _rb.linearVelocity = _hasGroundContact ? Vector3.zero : Vector3.Project(_rb.linearVelocity, supportNormal);
                if (_hasGroundContact)
                {
                    Vector3 gravity = _planet.GetGravityDirection(transform.position) * _gravityStrength;
                    _rb.AddForce(-Vector3.ProjectOnPlane(gravity, supportNormal), ForceMode.Acceleration);
                }
                return;
            }
            // 水場からの復帰は経路追従を止めた状態でも、この移動処理を使う。
            if (_moveSpeed <= 0f || _moveDirection == Vector3.zero)
            {
                ApplyIdleBraking();
                return;
            }

            Vector3 surfaceNormal  = GetSurfaceNormal();

            if (IsImmediateMovementBlocked(_moveDirection, out RaycastHit blockingHit))
            {
                SetMovementFriction(false);
                Vector3 verticalVelocity = Vector3.Project(_rb.linearVelocity, surfaceNormal);
                _rb.linearVelocity = verticalVelocity;
                ApplyIdleBraking();
                LogImmediateMovementBlocked(blockingHit);

                // 再探索でスタック計測を毎回リセットしない。一定時間進めなければ復帰処理が担当する。
                return;
            }

            SetMovementFriction(true);

            // 接地しているときは惑星中心基準の水平面ではなく、実際に踏んでいる斜面に沿って進む。
            // 平面へ投影すると、坂では進行方向が斜面へめり込む向きになり推力が法線方向へ逃げる。
            // ⚠️ 接地面の法線（登坂補助が使う）と、速度を投影する平面の法線は別物として持つ。
            // 1つの変数で兼ねると、下の退避で惑星基準へ書き換えたときに登坂補助が
            // 「斜度0°＝平地」と誤認し、最も助けが要る急斜面で補助が消える。
            Vector3 contactNormal = _hasGroundContact ? _groundNormal : surfaceNormal;
            Vector3 movementPlaneNormal = contactNormal;
            Vector3 steering = _moveDirection +
                _separationForce / Mathf.Max(1f, _moveAcceleration * _moveSpeed);
            float forwardAmount = Vector3.Dot(steering, _moveDirection);
            if (forwardAmount < 0.25f) steering += _moveDirection * (0.25f - forwardAmount);
            Vector3 slopeDirection = Vector3.ProjectOnPlane(steering, movementPlaneNormal);
            if (slopeDirection.sqrMagnitude <= 0.0001f)
            {
                // 進行方向が接地面の法線と平行なとき（ほぼ垂直な面）は惑星基準へ退避する
                movementPlaneNormal = surfaceNormal;
                slopeDirection = Vector3.ProjectOnPlane(_moveDirection, surfaceNormal);

                // ⚠️ ここで return してはいけない。分離力・段差の乗り越え・進行方向への回転まで
                // 丸ごと飛んでしまう。惑星基準でも縮退する場合は元の進行方向をそのまま使う。
                if (slopeDirection.sqrMagnitude <= 0.0001f)
                {
                    slopeDirection = _moveDirection;
                }
            }

            slopeDirection.Normalize();
            Vector3 targetVelocity = slopeDirection * (_moveSpeed * _rabbitHopMovementScale * GetUphillSpeedFactor(slopeDirection, surfaceNormal));
            targetVelocity = LimitNeighbourApproach(targetVelocity, movementPlaneNormal);

            // 現在の水平速度を目標速度へ向けて補間
            Vector3 currentHorizVel = Vector3.ProjectOnPlane(_rb.linearVelocity, movementPlaneNormal);
            Vector3 velocityDelta   = targetVelocity - currentHorizVel;
            float acceleration = _rabbitHop != null && _rabbitHop.HasIntent
                ? Mathf.Max(_moveAcceleration, 1f / Time.fixedDeltaTime) : _moveAcceleration;
            _rb.AddForce(velocityDelta * acceleration, ForceMode.Acceleration);

            // 目標速度に達していない間だけ摩擦を補う。
            // 常に補うと、実際の摩擦より補いが大きい場面（接地が浅いときなど）で目標速度を超えて加速し続ける。
            bool needsFrictionSupport =
                Vector3.Dot(currentHorizVel, slopeDirection) < targetVelocity.magnitude;
            ApplySlopeClimbAssist(slopeDirection, contactNormal, surfaceNormal, needsFrictionSupport);

            TryStepUp(surfaceNormal);
        }

        private void ApplyIdleBraking()
        {
            SetMovementFriction(false);
            if (!_hasGroundContact) return;

            // 低摩擦の個体も待機・会話中に坂を滑り落ちないよう、接地面に沿う重力を相殺する。
            // 空中の落下や、接地面に垂直な重力は維持する。
            Vector3 surfaceNormal = GetSurfaceNormal();
            ApplySlopeClimbAssist(Vector3.zero, _groundNormal, surfaceNormal, false);
            _rb.AddForce(-Vector3.ProjectOnPlane(_rb.linearVelocity, _groundNormal) * _moveAcceleration,
                ForceMode.Acceleration);
        }

        /// <summary>
        /// 上り坂での速度倍率を返す。平地と下りでは 1 倍。
        /// </summary>
        private float GetUphillSpeedFactor(Vector3 slopeDirection, Vector3 planetUp)
        {
            // 進行方向の上向き成分がそのまま上り勾配の sin になる
            float climbSin = Mathf.Clamp(Vector3.Dot(slopeDirection, planetUp), -1f, 1f);
            if (climbSin <= 0f) return 1f;

            float climbAngle = Mathf.Asin(climbSin) * Mathf.Rad2Deg;
            float t = Mathf.Clamp01(climbAngle / Mathf.Max(0.01f, _maxClimbAngle));
            return Mathf.Lerp(1f, _uphillSpeedFactor, t);
        }

        /// <summary>
        /// 接地している間、移動を妨げる2つの外力を打ち消して、NPCが設定した速度で歩けるようにする。
        ///
        /// ⚠️ これが無いと、比例制御の推力（moveSpeed × moveAcceleration）が重力の斜面成分と摩擦に
        /// 食われる。実測では平地でも設定速度の34%（1.8に対し0.62m/s）しか出ておらず、
        /// 上り15〜25°の坂では推力が摩擦を下回って2960フレーム連続で速度0の完全停止になった。
        /// 経路探索は _maxEdgeSlopeDeg（既定50°）まで歩けると判断して経路を通すため、
        /// 補助が無いとグラフと移動能力が食い違い、NPCがその坂で永久に足踏みする。
        /// </summary>
        private void ApplySlopeClimbAssist(
            Vector3 slopeDirection,
            Vector3 groundNormal,
            Vector3 planetUp,
            bool compensateFriction)
        {
            // 空中では重力をそのまま働かせる（崖からは今まで通り落ちる）
            if (!_hasGroundContact) return;

            // 登坂限界を超えた斜面は助けない。境界での点滅を避けるため緩衝角度で落とす
            float slopeAngle = Vector3.Angle(groundNormal, planetUp);
            float assist = 1f - Mathf.Clamp01(
                (slopeAngle - _maxClimbAngle) / SlopeAssistFadeAngle);
            if (assist <= 0f) return;

            Vector3 gravity = _planet.GetGravityDirection(transform.position) * _gravityStrength;

            // ① 斜面に沿って下向きへ働く重力成分を打ち消す（平地ではほぼゼロ）
            Vector3 support = -Vector3.ProjectOnPlane(gravity, groundNormal);

            // ② 接地面へ押し付けられている分の摩擦抵抗を進行方向へ補う
            if (compensateFriction)
            {
                float normalLoad = Mathf.Abs(Vector3.Dot(gravity, groundNormal));
                support += slopeDirection * (normalLoad * CurrentFrictionCompensation);
            }

            // ③ これから押し込む面が、いま立っている面より急なら、その不足分を足す。
            // ⚠️ ①②は「足の下の面」しか見ていない。緩い場所に立って急な斜面へ突っ込むと
            // 補助が足りず、経路探索が通した坂の途中で完全に停止する
            // （実測: 接地面14.1°に対し進行方向の地形38°で、加速度40相当の推力が必要だった）。
            if (compensateFriction)
            {
                support += slopeDirection * GetForwardSlopeAssist(slopeDirection, planetUp);
            }

            _rb.AddForce(support * assist, ForceMode.Acceleration);
        }

        /// <summary>
        /// これから押し込む地形が、いま立っている面より急なときに不足している推力（m/s²）を返す。
        ///
        /// ⚠️ 補助は「接地面に沿った向き」に加わるので、前方の急な面に対しては cos δ ぶんしか効かず、
        /// 残りの sin δ は面へ押し付けて摩擦を増やしてしまう（δ＝2面の角度差）。
        /// この有効率 `cos δ − μ sin δ` で割り戻さないと必要量に届かない。
        /// 実測（接地14.1°／前方38°）では必要量15.9に対し、割り戻さないと7.4しか出ず、
        /// 「動かない」と実測済みの推力すら下回っていた。
        ///
        /// ⚠️ 基準は接地面の最急勾配ではなく「進行方向の接地勾配」を使う。
        /// 最急勾配で比べると、斜めに登るときに実際より急だと誤認して補助が丸ごと消える。
        /// </summary>
        private float GetForwardSlopeAssist(Vector3 slopeDirection, Vector3 planetUp)
        {
            if (!TryGetForwardSlopeAngle(slopeDirection, planetUp, out float forwardAngle))
            {
                return 0f;
            }

            float contactAngle =
                Mathf.Asin(Mathf.Clamp(Vector3.Dot(slopeDirection, planetUp), -1f, 1f)) * Mathf.Rad2Deg;
            if (forwardAngle <= contactAngle) return 0f;

            // 登坂限界を超えた斜面は助けない。硬く切ると限界角付近でON/OFFがばたつくので緩衝角度で落とす
            float fade = 1f - Mathf.Clamp01((forwardAngle - _maxClimbAngle) / SlopeAssistFadeAngle);
            if (fade <= 0f) return 0f;

            float deltaRad = (forwardAngle - contactAngle) * Mathf.Deg2Rad;
            float friction = CurrentFrictionCompensation;
            float efficiency =
                Mathf.Cos(deltaRad) - friction * Mathf.Sin(deltaRad);
            // 有効率が尽きると、接地面に沿ってどれだけ押しても原理的に登れない（自己ロック）
            if (efficiency <= MinSlopeAssistEfficiency) return 0f;

            float forwardRad = forwardAngle * Mathf.Deg2Rad;
            float contactRad = contactAngle * Mathf.Deg2Rad;
            float required = _gravityStrength *
                             (Mathf.Sin(forwardRad) + friction * Mathf.Cos(forwardRad));
            float alreadyProvided = _gravityStrength *
                                    (Mathf.Sin(contactRad) + friction * Mathf.Cos(contactRad));

            float extra = required / efficiency - alreadyProvided;
            return Mathf.Clamp(extra, 0f, _gravityStrength * MaxSlopeAssistGravityRatio) * fade;
        }

        /// <summary>
        /// 進行方向の地形の勾配（度）を求める。地形が取れなければ false。
        /// </summary>
        private bool TryGetForwardSlopeAngle(Vector3 slopeDirection, Vector3 planetUp, out float slopeAngleDegrees)
        {
            slopeAngleDegrees = 0f;

            Vector3 currentPosition = transform.position;
            if (!TryGetTerrainHeight(currentPosition, out float currentHeight, out _))
            {
                return false;
            }

            Vector3 forward = Vector3.ProjectOnPlane(slopeDirection, planetUp);
            if (forward.sqrMagnitude <= 0.0001f) return false;
            forward.Normalize();

            // ⚠️ 1点だけで測ると、手前の緩い区間が混ざって勾配を過小評価する
            // （実測プロファイルで実勾配38.3°に対し割線34.97°）。区間ごとの勾配の最大を採る。
            float nearDistance = GetColliderRadius() + _moveSpeed * Time.fixedDeltaTime;
            float farDistance = nearDistance + _stepProbeAhead;

            if (!TryGetTerrainHeight(currentPosition + forward * nearDistance, out float nearHeight, out _))
            {
                return false;
            }

            float steepestTangent = (nearHeight - currentHeight) / nearDistance;
            if (TryGetTerrainHeight(currentPosition + forward * farDistance, out float farHeight, out _))
            {
                steepestTangent = Mathf.Max(
                    steepestTangent,
                    (farHeight - nearHeight) / (farDistance - nearDistance));
            }

            if (steepestTangent <= 0f) return false;

            slopeAngleDegrees = Mathf.Atan(steepestTangent) * Mathf.Rad2Deg;
            return true;
        }

        private void TryStepUp(Vector3 up)
        {
            if (!_isMoving || _moveSpeed <= 0f || !_hasGroundContact || _stepAwaitingGroundContact ||
                _maxStepHeight <= 0f || _moveDirection.sqrMagnitude <= 0.001f || _npcCollider == null)
                return;

            Vector3 forward = Vector3.ProjectOnPlane(_moveDirection, up).normalized;
            Vector3 foot = _rb.position - up * GetColliderFootOffset();
            Vector3 probeFoot = foot + GetStepProbeOffset(up, forward);
            float radius = GetColliderRadius();
            float skin = Mathf.Min(StepLiftClearance, radius * 0.1f);
            // 足元の球が実際にぶつかる面を見る。球の縮小で薄い縁への接触位置が遅れる分も探索する。
            if (!NpcGroundQuery.SphereCast(probeFoot + up * radius, Mathf.Max(0.01f, radius - skin),
                    forward, radius + _moveSpeed * Time.fixedDeltaTime, GetGroundLayer(), out var contact))
                return;
            // 先に見つけた面でも、体が次の物理更新で触れないなら持ち上げない。
            if (!Physics.ComputePenetration(_npcCollider,
                    _npcCollider.transform.position + forward * (_moveSpeed * Time.fixedDeltaTime + skin),
                    _npcCollider.transform.rotation, contact.collider, contact.collider.transform.position,
                    contact.collider.transform.rotation, out _, out _))
                return;
            // SphereCastの角の法線は丸められる。低い階段の垂直面を坂と取り違えないよう実面も測る。
            bool hasRiser = NpcGroundQuery.Raycast(probeFoot + up * StepMinimumRise, forward,
                radius + _moveSpeed * Time.fixedDeltaTime + skin * 2f, GetGroundLayer(), out var riser);
            if (hasRiser && Vector3.Angle(riser.normal, up) <= _maxClimbAngle) return;
            // 地面から少し浮いた細い縁では低いレイが下を通る。体が接触した位置の上面を調べる。
            Vector3 stepPoint = hasRiser ? riser.point : contact.point;

            Vector3 topOrigin = stepPoint + forward * StepLiftClearance + up * (_maxStepHeight + skin);
            if (!NpcGroundQuery.Raycast(topOrigin, -up, _maxStepHeight + skin * 2f,
                    GetGroundLayer(), out var tread) || Vector3.Angle(tread.normal, up) > _maxClimbAngle)
                return;

            float rise = Vector3.Dot(tread.point - foot, up);
            if (rise <= StepMinimumRise || rise > _maxStepHeight + 0.001f) return;
            Vector3 lift = up * (rise + skin);
            if (!HasStepClearance(lift)) return;

            _rb.position += lift;
            _rb.linearVelocity -= Vector3.Project(_rb.linearVelocity, up);
            // 再接地まで追加の持ち上げを禁じ、同じ段差による上昇の積み重ねを防ぐ。
            _stepAwaitingGroundContact = true;
            _hasGroundContact = false;
            _lastGroundContactTime = -999f;
            _stepSupportCollider = tread.collider;
            _stepSupportPoint = tread.point;
        }

        private Vector3 GetStepProbeOffset(Vector3 up, Vector3 forward)
        {
            if (!(_npcCollider is CapsuleCollider capsule)) return Vector3.zero;
            Vector3 centerOffset = Vector3.ProjectOnPlane(
                capsule.transform.TransformPoint(capsule.center) - _rb.position, up);
            Vector3 localAxis = capsule.direction == 0 ? Vector3.right :
                capsule.direction == 2 ? Vector3.forward : Vector3.up;
            Vector3 axis = capsule.transform.TransformVector(localAxis);
            float projection = Vector3.Dot(axis, forward);
            // 横向きカプセルは半径だけでなく、前端の球までの長さも段差検出に含める。
            float halfSegment = Mathf.Max(0f, capsule.height * 0.5f - capsule.radius);
            return centerOffset + Vector3.ProjectOnPlane(axis, up) *
                (Mathf.Abs(projection) > 0.001f ? Mathf.Sign(projection) * halfSegment : 0f);
        }

        private bool TryMaintainStepSupport(Vector3 up)
        {
            if (_stepSupportCollider == null) return false;

            Vector3 foot = _rb.position - up * GetColliderFootOffset();
            Vector3 toSupport = _stepSupportPoint - foot;
            Vector3 forward = Vector3.ProjectOnPlane(_moveDirection, up).normalized;
            float radius = GetColliderRadius();
            float height = Vector3.Dot(toSupport, up);
            // 確認済みの踏面へ足の中心が届くまで、その一段だけを支える。
            // 低速だと通常の自由落下では踏面へ進む前に元の段へ落ち戻ってしまう。
            if (!_isMoving || _moveSpeed <= 0f || !_stepSupportCollider.enabled ||
                !_stepSupportCollider.gameObject.activeInHierarchy ||
                Vector3.Dot(toSupport, forward) <= 0f ||
                Vector3.ProjectOnPlane(toSupport, up).magnitude >
                    radius + GetStepProbeOffset(up, forward).magnitude + StepLiftClearance * 3f ||
                height < -_groundContactTolerance || height > _maxStepHeight ||
                !NpcGroundQuery.Raycast(_stepSupportPoint + up * _groundContactTolerance, -up,
                    _groundContactTolerance * 2f, GetGroundLayer(), out var support) ||
                support.collider != _stepSupportCollider || Vector3.Angle(support.normal, up) > _maxClimbAngle)
            {
                _stepSupportCollider = null;
                return false;
            }

            Vector3 lift = up * Mathf.Max(0f, height + StepLiftClearance);
            if (lift.sqrMagnitude > 0f && !HasStepClearance(lift))
            {
                _stepSupportCollider = null;
                return false;
            }

            _rb.position += lift;
            _rb.linearVelocity -= Vector3.Project(_rb.linearVelocity, up);
            _rb.AddForce(up * _gravityStrength, ForceMode.Acceleration);
            _hasGroundContact = true;
            _groundNormal = up;
            _stepAwaitingGroundContact = true;
            return true;
        }

        private bool HasStepClearance(Vector3 lift)
        {
            Bounds bounds = _npcCollider.bounds;
            int count;
            while ((count = Physics.OverlapSphereNonAlloc(bounds.center + lift, bounds.extents.magnitude,
                       _stepClearanceHits, GetGroundLayer().value | _obstacleLayerMask.value,
                       QueryTriggerInteraction.Ignore)) == _stepClearanceHits.Length)
                System.Array.Resize(ref _stepClearanceHits, _stepClearanceHits.Length * 2);
            for (int i = 0; i < count; i++)
            {
                Collider other = _stepClearanceHits[i];
                if (!NpcGroundQuery.IsGround(other) || !IsBlockingObstacle(other)) continue;
                if (Physics.ComputePenetration(_npcCollider, _npcCollider.transform.position + lift,
                        _npcCollider.transform.rotation, other, other.transform.position, other.transform.rotation,
                        out _, out float penetration) && penetration > 0.001f)
                    return false;
            }
            return true;
        }

        private bool TryGetTerrainHeight(
            Vector3 samplePosition,
            out float terrainHeight,
            out RaycastHit hit)
        {
            terrainHeight = 0f;
            hit = default;
            if (_planet == null)
                return false;

            Vector3 planetCenter = _planet.transform.position;
            Vector3 toCenter = planetCenter - samplePosition;
            if (toCenter.sqrMagnitude <= 0.001f)
                return false;

            Vector3 castDirection = toCenter.normalized;
            // 診断では乗り越え上限を超える壁も測るため、接地キャスト距離を上方向の余裕にも使う。
            float castOriginOffset = Mathf.Max(
                _maxStepHeight + StepLiftClearance,
                _groundCastDistance);
            Vector3 castOrigin = samplePosition - castDirection * castOriginOffset;
            float castDistance = castOriginOffset * 2f;

            if (!NpcGroundQuery.Raycast(
                    castOrigin,
                    castDirection,
                    castDistance,
                    GetGroundLayer(),
                    out hit))
            {
                return false;
            }

            terrainHeight = Vector3.Distance(planetCenter, hit.point);
            return true;
        }

        private bool IsImmediateMovementBlocked(Vector3 moveDirection, out RaycastHit blockingHit)
        {
            blockingHit = default;
            if (moveDirection.sqrMagnitude <= 0.001f) return false;

            Vector3 forward = moveDirection.normalized;
            float movementScale = GetMovementScale();
            float scaledSkin = _movementBlockCheckSkin * movementScale;
            float radius = Mathf.Max(
                0.01f * movementScale,
                GetColliderRadius() + scaledSkin);
            float castDistance = Mathf.Max(
                _moveSpeed * Time.fixedDeltaTime + scaledSkin,
                0.01f * movementScale);

            // 停止判定は、この FixedUpdate で実際に衝突する非トリガーの実コライダーだけを対象にする。
            return SphereCastBlockingObstacle(
                transform.position,
                radius,
                forward,
                castDistance,
                out blockingHit,
                QueryTriggerInteraction.Ignore,
                ignoreInitialOverlap: true);
        }

        private void LogImmediateMovementBlocked(RaycastHit blockingHit)
        {
            if (Time.time < _nextMovementBlockedLogTime)
                return;

            string colliderName = blockingHit.collider != null
                ? blockingHit.collider.name
                : "不明";
            Debug.Log(
                $"[SphericalMovement] 移動直前にコライダー「{colliderName}」への衝突を検知したため停止します。距離: {blockingHit.distance:F3}m");
            _nextMovementBlockedLogTime = Time.time + MovementBlockedLogSuppressDuration;
        }

        private bool HasBlockingObstacle(Vector3 position, float radius)
        {
            int hitCount = Physics.OverlapSphereNonAlloc(
                position,
                radius,
                _obstacleHits,
                _obstacleLayerMask,
                ObstacleQuery);

            for (int i = 0; i < hitCount; i++)
            {
                if (IsBlockingObstacle(_obstacleHits[i]))
                {
                    return true;
                }
            }

            return false;
        }

        private bool SphereCastBlockingObstacle(
            Vector3 origin,
            float radius,
            Vector3 direction,
            float distance,
            out RaycastHit blockingHit,
            QueryTriggerInteraction queryTriggerInteraction = ObstacleQuery,
            bool ignoreInitialOverlap = false)
        {
            blockingHit = default;
            if (direction.sqrMagnitude <= 0.001f)
                return false;

            int hitCount = Physics.SphereCastNonAlloc(
                origin,
                radius,
                direction.normalized,
                _obstacleCastHits,
                distance,
                _obstacleLayerMask,
                queryTriggerInteraction);

            float nearestDistance = float.MaxValue;
            bool hasBlockingHit = false;
            for (int i = 0; i < hitCount; i++)
            {
                RaycastHit hit = _obstacleCastHits[i];
                if (!IsBlockingObstacle(hit.collider))
                    continue;

                // 初期重なりの法線は進行方向の逆を返すため、離れる方向まで遮断してしまう。
                // 実際のめり込みはRigidbodyの接触解決に任せ、新たな衝突だけで事前停止する。
                if (ignoreInitialOverlap && hit.distance <= 0.0001f) continue;

                if (hit.distance >= nearestDistance)
                    continue;

                nearestDistance = hit.distance;
                blockingHit = hit;
                hasBlockingHit = true;
            }

            return hasBlockingHit;
        }

        private static bool IsBlockingObstacle(Collider hit)
        {
            if (hit == null) return false;

            BuildObjectCtrl buildObjectCtrl = hit.GetComponentInParent<BuildObjectCtrl>();
            return buildObjectCtrl == null ||
                   (!buildObjectCtrl.AllowsNpcPassThrough && buildObjectCtrl.BlocksNpcNavigation);
        }

        /// <summary>
        /// 建築物（BuildObjectCtrl配下）を除いた遮断コライダーかどうか。
        /// 建築物の遮断は経路グラフと同じ配置判定ボックス
        /// （SphericalPathfinder.IsBlockedByPlacementJudge）で評価する。
        /// </summary>
        private static bool IsBlockingNonBuildObstacle(Collider hit)
        {
            if (hit == null) return false;
            return hit.GetComponentInParent<BuildObjectCtrl>() == null;
        }

        private bool HasBlockingNonBuildObstacle(Vector3 position, float radius)
        {
            int hitCount = Physics.OverlapSphereNonAlloc(
                position,
                radius,
                _obstacleHits,
                _obstacleLayerMask,
                ObstacleQuery);

            for (int i = 0; i < hitCount; i++)
            {
                if (IsBlockingNonBuildObstacle(_obstacleHits[i]))
                {
                    return true;
                }
            }

            return false;
        }

        private bool SphereCastBlockingNonBuildObstacle(Vector3 origin, float radius, Vector3 direction, float distance)
        {
            if (direction.sqrMagnitude <= 0.001f)
                return false;

            int hitCount = Physics.SphereCastNonAlloc(
                origin,
                radius,
                direction.normalized,
                _obstacleCastHits,
                distance,
                _obstacleLayerMask,
                ObstacleQuery);

            for (int i = 0; i < hitCount; i++)
            {
                if (IsBlockingNonBuildObstacle(_obstacleCastHits[i].collider))
                {
                    return true;
                }
            }

            return false;
        }

        private void IgnoreNearbyPassThroughBuildObjectCollisions()
        {
            // 事前スキャンはTick分散で間引く（実接触は OnCollisionEnter/Stay が即時処理する）
            _passThroughIgnoreFrame++;
            if (_passThroughIgnoreFrame % Mathf.Max(1, _passThroughIgnoreInterval) != 0) return;

            int hitCount = Physics.OverlapSphereNonAlloc(
                transform.position,
                Mathf.Max(0.1f, _passThroughCollisionIgnoreRadius),
                _buildObjectInfluenceHits,
                _obstacleLayerMask,
                ObstacleQuery);

            for (int i = 0; i < hitCount; i++)
            {
                TryIgnorePassThroughBuildObjectCollision(_buildObjectInfluenceHits[i]);
            }
        }

        private void TryIgnorePassThroughBuildObjectCollision(Collider buildObjectCollider)
        {
            if (buildObjectCollider == null || !buildObjectCollider.enabled) return;

            BuildObjectCtrl buildObjectCtrl = buildObjectCollider.GetComponentInParent<BuildObjectCtrl>();
            if (buildObjectCtrl == null || !buildObjectCtrl.AllowsNpcPassThrough)
                return;

            if (_npcColliders == null || _npcColliders.Length == 0)
                _npcColliders = GetComponentsInChildren<Collider>(true);

            for (int i = 0; i < _npcColliders.Length; i++)
            {
                Collider npcCollider = _npcColliders[i];
                if (npcCollider == null || !npcCollider.enabled || npcCollider == buildObjectCollider)
                    continue;

                Physics.IgnoreCollision(npcCollider, buildObjectCollider, true);
            }
        }

        private void ApplySeparation()
        {
            _separationFrame++;
            if (_separationFrame % Mathf.Max(1, _separationTickInterval) != 0) return;

            Vector3 surfaceNormal  = GetSurfaceNormal();
            Vector3 separationVec  = Vector3.zero;
            Vector3 forward = Vector3.ProjectOnPlane(_moveDirection, surfaceNormal).normalized;
            Vector3 right = Vector3.Cross(surfaceNormal, forward);
            Vector3 ownPosition = transform.position;
            float ownRadius = GetSeparationRadius();
            // 地形や建築物で物理クエリのバッファが埋まらないよう、移動コンポーネントを一体ずつ見る。
            foreach (SphericalMovement otherMovement in ActiveMovements)
            {
                if (otherMovement == null || otherMovement == this || otherMovement.Planet != _planet) continue;
                Vector3 away = ownPosition - otherMovement.transform.position;
                away = Vector3.ProjectOnPlane(away, surfaceNormal);
                float dist = away.magnitude;
                if (dist > _neighborRadius) continue;
                if (!SharesMovementHeight(otherMovement, surfaceNormal)) continue;

                float clearance = ownRadius + otherMovement.GetSeparationRadius() + _movementBlockCheckSkin;
                Vector3 lateral = away - forward * Vector3.Dot(away, forward);
                if (dist > 0.01f)
                    separationVec += lateral / (dist * dist);

                // 対面時は双方が自分の右へ寄る。正面から押し返すだけでは前進力と釣り合って停止する。
                float ahead = -Vector3.Dot(away, forward);
                if (ahead >= -0.01f && lateral.magnitude < clearance)
                    separationVec += right * (1f - lateral.magnitude / clearance) /
                                     Mathf.Max(clearance * 0.5f, dist);
            }

            _separationForce = Vector3.ClampMagnitude(separationVec * _separationStrength, _separationMaxForce);
        }

        // 横向きカプセルの胴の長さも含める（アイスカルゴ等）。地形用の半径とは分離する。
        private float GetSeparationRadius()
        {
            if (_npcCollider is CapsuleCollider capsule && capsule.direction != 1)
                return Mathf.Max(GetColliderRadius(), capsule.height * 0.5f *
                    Mathf.Max(Mathf.Abs(transform.lossyScale.x), Mathf.Abs(transform.lossyScale.z)));
            return GetColliderRadius();
        }

        private Vector3 LimitNeighbourApproach(Vector3 velocity, Vector3 normal)
        {
            Vector3 ownPosition = transform.position;
            float ownRadius = GetSeparationRadius();
            float horizon = 2f / Mathf.Max(1f, _moveAcceleration) + Time.fixedDeltaTime * 2f;
            foreach (SphericalMovement other in ActiveMovements)
            {
                if (other == null || other == this || other.Planet != _planet) continue;
                Vector3 delta = Vector3.ProjectOnPlane(other.transform.position - ownPosition, normal);
                float distance = delta.magnitude;
                float clearance = ownRadius + other.GetSeparationRadius() + _movementBlockCheckSkin;
                if (distance > clearance + 0.5f || distance < 0.0001f) continue;
                if (!SharesMovementHeight(other, normal)) continue;
                Vector3 toward = delta / distance;
                // 両者が譲る余地を残し、加速の遅れと次の物理ステップ分だけ早めに減速する。
                float allowed = Mathf.Max(0f, distance - clearance) / horizon * 0.5f;
                float approach = Vector3.Dot(velocity, toward);
                if (approach > allowed) velocity -= toward * (approach - allowed);
                // 既に重なった場合も横へ抜けるだけにせず、離れる方向へ戻す。
                if (distance < clearance)
                    velocity -= toward * Mathf.Min(_moveSpeed, (clearance - distance) / horizon);
            }
            return Vector3.ClampMagnitude(velocity, _moveSpeed * _rabbitHopMovementScale);
        }

        // 接線平面へ投影すると別の階・惑星の裏側まで近隣に見えるため、高さも比較する。
        private bool SharesMovementHeight(SphericalMovement other, Vector3 normal)
        {
            if (_npcCollider == null || other._npcCollider == null) return true;
            Bounds own = _npcCollider.bounds;
            Bounds neighbour = other._npcCollider.bounds;
            Vector3 axis = new Vector3(Mathf.Abs(normal.x), Mathf.Abs(normal.y), Mathf.Abs(normal.z));
            float heightRange = Vector3.Dot(own.extents + neighbour.extents, axis) + _movementBlockCheckSkin;
            return Mathf.Abs(Vector3.Dot(neighbour.center - own.center, normal)) <= heightRange;
        }

        private void ApplyLocalObstacleAvoidance()
        {
            if (_moveDirection == Vector3.zero) return;

            _localAvoidanceFrame++;
            if (_localAvoidanceFrame % Mathf.Max(1, _localAvoidanceInterval) != 0) return;

            Vector3 origin = transform.position;
            Vector3 forward = _moveDirection;
            float movementScale = GetMovementScale();
            float scaledSkin = _movementBlockCheckSkin * movementScale;
            float checkDist = Mathf.Max(
                _localAvoidanceCheckDistance * movementScale,
                0.01f * movementScale);
            float radius = Mathf.Max(
                0.01f * movementScale,
                GetColliderRadius() + scaledSkin);

            if (SphereCastBlockingObstacle(origin, radius, forward, checkDist, out RaycastHit hit))
            {
                Vector3 toObstacle = hit.point - origin;
                Vector3 right = Vector3.Cross(forward, GetSurfaceNormal()).normalized;
                float dot = Vector3.Dot(toObstacle, right);
                Vector3 avoidanceDir = -right * Mathf.Sign(dot);
                float strength = Mathf.Clamp01(1f - (hit.distance / checkDist));
                _rb.AddForce(avoidanceDir * _localAvoidanceStrength * strength, ForceMode.Acceleration);
            }
        }

        private LayerMask GetGroundLayer()
        {
            // Planet レイヤーを動的に取得（PlanetCtrl がいるレイヤー）
            return 1 << _planet.gameObject.layer;
        }

#if UNITY_EDITOR
        /// <summary>
        /// エディターでのギズモ描画
        /// </summary>
        private void OnDrawGizmosSelected()
        {
            // 惑星Gizmo一括表示がOFFのときは描画しない（マスターANDゲート）
            if (!PlanetGizmoVisibility.Enabled) return;
            if (!Application.isPlaying) return;
            if (_planet == null) return;

            Vector3 currentPos = transform.position;
            Vector3 surfaceNormal = GetSurfaceNormal();

            // A*経路の可視化（青いライン）
            if (_currentPath != null && _currentPath.Count > 0)
            {
                for (int i = 0; i < _currentPath.Count - 1; i++)
                {
                    bool fromRoad = IsRoadCostWaypoint(_currentPath[i]);
                    bool toRoad = IsRoadCostWaypoint(_currentPath[i + 1]);
                    Gizmos.color = fromRoad && toRoad ? GetRoadWaypointGizmoColor(0.9f) : new Color(0f, 0.5f, 1f, 0.8f);
                    Gizmos.DrawLine(_currentPath[i], _currentPath[i + 1]);
                    Gizmos.color = fromRoad ? GetRoadWaypointGizmoColor() : new Color(0f, 0.5f, 1f, 0.8f);
                    Gizmos.DrawWireSphere(_currentPath[i], 0.2f);
                }

                // 現在のウェイポイントを強調
                if (_currentWaypointIndex < _currentPath.Count)
                {
                    // 到着閾値の可視化（黄色ワイヤースフィア）
                    Gizmos.color = Color.yellow;
                    Gizmos.DrawWireSphere(_currentPath[_currentWaypointIndex], _waypointArrivalThreshold);

                    // ターゲットウェイポイント本体
                    Gizmos.color = IsRoadCostWaypoint(_currentPath[_currentWaypointIndex])
                        ? GetRoadWaypointGizmoColor()
                        : Color.cyan;
                    Gizmos.DrawWireSphere(_currentPath[_currentWaypointIndex], 0.3f);
                }

                // 最終目的地
                Gizmos.color = IsRoadCostWaypoint(_currentPath[_currentPath.Count - 1])
                    ? GetRoadWaypointGizmoColor()
                    : Color.green;
                Gizmos.DrawWireSphere(_currentPath[_currentPath.Count - 1], 0.4f);
            }

            // 目的地への直線（緑のライン）
            if (_debugHasTarget)
            {
                Gizmos.color = new Color(0f, 1f, 0f, 0.3f);
                Gizmos.DrawLine(currentPos, _debugTargetWorldPos);
            }

            // 移動方向（青の矢印）
            if (_moveDirection != Vector3.zero)
            {
                Gizmos.color = Color.blue;
                Gizmos.DrawRay(currentPos, _moveDirection * 2f);
            }

            // NPC反発ベクトル（黄色の矢印）
            if (_separationForce != Vector3.zero)
            {
                Gizmos.color = Color.yellow;
                Gizmos.DrawRay(currentPos, _separationForce);
            }

            // NPC反発範囲（シアンのワイヤースフィア）
            Gizmos.color = new Color(0f, 1f, 1f, 0.3f);
            Gizmos.DrawWireSphere(currentPos, _neighborRadius);

            // 地形追従チェック範囲（マゼンタのワイヤースフィア）
            float movementScale = GetMovementScale();
            float groundCastOriginOffset = _groundCastOriginOffset * movementScale;
            float groundCastRadius = _groundCastRadius * movementScale;
            Vector3 castOrigin = currentPos + surfaceNormal * groundCastOriginOffset;
            Gizmos.color = new Color(1f, 0f, 1f, 0.3f);
            Gizmos.DrawWireSphere(castOrigin, groundCastRadius);
            Gizmos.DrawLine(currentPos, castOrigin);

            // ローカル障害物回避の可視化（赤）
            if (_moveDirection != Vector3.zero)
            {
                Vector3 forward = _moveDirection.normalized;
                float checkDist = Mathf.Max(
                    _localAvoidanceCheckDistance * movementScale,
                    0.01f * movementScale);
                float radius = Mathf.Max(
                    0.01f * movementScale,
                    GetColliderRadius() + _movementBlockCheckSkin * movementScale);
                Gizmos.color = Color.red;
                Gizmos.DrawRay(currentPos, forward * checkDist);
                for (float d = 0; d <= checkDist; d += radius * 0.5f)
                {
                    Gizmos.DrawWireSphere(currentPos + forward * d, radius);
                }
            }

            // 視線チェック（ストリングプリング）の可視化（マゼンタ）
            if (_currentPath != null && _currentWaypointIndex < _currentPath.Count)
            {
                Gizmos.color = Color.magenta;
                Vector3 from = currentPos;
                for (int i = _currentWaypointIndex; i < _currentPath.Count; i++)
                {
                    Vector3 to = _currentPath[i];
                    Gizmos.DrawLine(from, to);
                    Vector3 dir = (to - from).normalized;
                    float dist = Vector3.Distance(from, to);
                    // ⚠️ _sightCheckRadius(1.61) は Prefab 固定値でスケールに追従しない。
                    // 経路探索のクリアランス(0.7〜0.8m)より大きいと、グラフは通れると言うのに
                    // 移動直前で必ずブロックされ、再探索を繰り返して足踏みになる。
                    float gizmoRadius = Mathf.Max(
                        0.01f,
                        GetColliderRadius() + _movementBlockCheckSkin);
                    for (float d = 0; d <= dist; d += gizmoRadius)
                    {
                        Gizmos.DrawWireSphere(from + dir * d, gizmoRadius);
                    }
                    from = to;
                }
            }
        }

        private bool IsRoadCostWaypoint(Vector3 waypoint)
        {
            if (_pathfinder == null)
                return false;

            SphericalPathfinder.PathNode node = _pathfinder.GetNearestNode(waypoint);
            return node != null && node.Walkable && node.CostMultiplier < 0.999f;
        }

        private static Color GetRoadWaypointGizmoColor(float alpha = 1f)
        {
            return new Color(1f, 0.55f, 0f, alpha);
        }
#endif
    }
}

using System.Collections.Generic;
using UnityEngine;

namespace SpaceCasino.NPC
{
    /// <summary>
    /// NPCのステートマシン本体。
    /// ステートの生成・遷移管理と Animator パラメータの一元制御を担う。
    /// NpcSpawnManager からスポーン後に <see cref="Initialize"/> を呼んで初期化する。
    /// </summary>
    [RequireComponent(typeof(SphericalMovement))]
    [RequireComponent(typeof(AudioSource))]
    public class NPCBrain : MonoBehaviour
    {
        // ---------------------------------------------------------------
        // インスペクター設定
        // ---------------------------------------------------------------

        [Header("Idle設定")]
        [SerializeField] private float _idleTimeMin = 3f;
        [SerializeField] private float _idleTimeMax = 8f;
        [Tooltip("Idle中にHappyアニメーションが発生する確率（0〜1）")]
        [SerializeField, Range(0f, 1f)] private float _happyChance = 0.3f;
        [Tooltip("HappyアニメーションのトリガーチェックをするInterval（秒）")]
        [SerializeField] private float _happyCheckInterval = 4f;

        [Header("アニメーション自動切り替え設定")]
        [Tooltip("この速度（m/s）以上で歩行アニメーションに切り替える")]
        [SerializeField] private float _walkSpeedThreshold = 0.1f;
        [Tooltip("アニメーション切り替えのデバッグログを表示する")]
        [SerializeField] private bool _debugAnimationSwitch = false;

        [Header("採掘設定")]
        [Tooltip("捕獲時に罪状テキストをランダム決定するための SO")]
        [SerializeField] private CrimeTextDataSO _crimeTextData;

        [Header("移動SE設定")]
        [Tooltip("歩行中にループ再生する効果音")]
        [SerializeField] private AudioClip _walkAudioClip;
        [SerializeField, Range(0f, 1f)] private float _walkAudioVolume = 0.5f;

        // ---------------------------------------------------------------
        // 参照
        // ---------------------------------------------------------------

        private Animator _animator;
        private SphericalMovement _movement;
        private NpcDataSO _npcDataSO;
        private NpcRuntimeData _runtimeData;
        private Rigidbody _rb;
        private AudioSource _walkAudioSource;
        private bool _walkAnimationActive;
        private float _walkSlowTime;
        private const float WalkStopDelay = 0.15f;

        // ---------------------------------------------------------------
        // ステート
        // ---------------------------------------------------------------

        private IState _currentState;
        private IdleState _idleState;
        private WanderState _wanderState;
        private CaptureState _captureState;
        private TalkState _talkState;
        private SpaceCasino.RabbitHomeworld.RabbitHomeworldResident _foreignResident;
        private SpaceCasino.RabbitHomeworld.RabbitHomeworldAmbientResident _ambientResident;

        // ---------------------------------------------------------------
        // 公開プロパティ
        // ---------------------------------------------------------------

        public SphericalMovement Movement => _movement;
        public Animator NpcAnimator => _animator;
        public NpcRuntimeData RuntimeData => _runtimeData;
        public NpcDataSO NpcDataSO => _npcDataSO;
        public CrimeTextDataSO CrimeTextData => _crimeTextData;
        public float IdleTimeMin => _idleTimeMin;
        public float IdleTimeMax => _idleTimeMax;
        public float HappyChance => _happyChance;
        public float HappyCheckInterval => _happyCheckInterval;
        internal bool IsHomeShopVisitor => _foreignResident == null && _ambientResident == null;

        /// <summary>捕獲演出中かどうか（DespawnNpcのガード用）</summary>
        public bool IsBeingCaptured { get; private set; }

        static readonly HashSet<NPCBrain> s_PendingCaptures = new();
        bool _capturePendingForStory;
        internal static bool HasPendingCapture => s_PendingCaptures.Count > 0;

        /// <summary>会話中かどうか</summary>
        public bool IsTalking => _currentState is TalkState;

        /// <summary>TalkState中のプレイヤー注視ターゲット（NpcLookAtRigControllerが使用）</summary>
        public Transform TalkLookTarget => _talkState?.LookTarget;
        internal Transform ShopLookTarget { get; set; }

        // ---------------------------------------------------------------
        // Animator パラメータ名（NpcDataSOから動的に設定されるハッシュ値）
        // ---------------------------------------------------------------

        private int _animIsWalk;
        private int _animIsTiredWalk;
        private int _animIsTired;
        private int _animHappy;
        private int _animCapture;
        private bool _hasAnimIsWalk;
        private bool _hasAnimIsTiredWalk;
        private bool _hasAnimIsTired;
        private bool _hasAnimHappy;
        private bool _hasAnimCapture;

        // ---------------------------------------------------------------
        // 初期化
        // ---------------------------------------------------------------

        /// <summary>
        /// NpcSpawnManager からスポーン直後に呼ぶ初期化メソッド。
        /// </summary>
        public void Initialize(NpcDataSO npcDataSO, PlanetCtrl planet)
        {
            if (!TryGetComponent(out _movement))
                return;
            _animator  = GetComponentInChildren<Animator>();
            TryGetComponent(out _rb);
            _npcDataSO = npcDataSO;
            _movement.ConfigureRabbitHop(npcDataSO);
            TryGetComponent(out _foreignResident);
            TryGetComponent(out _ambientResident);

            if (!TryGetComponent(out _walkAudioSource))
                _walkAudioSource = gameObject.AddComponent<AudioSource>();
            _walkAudioSource.playOnAwake = false;
            _walkAudioSource.loop = true;
            _walkAudioSource.spatialBlend = 1f;
            _walkAudioSource.volume = _walkAudioVolume;

            if (_npcDataSO == null) return;

            _crimeTextData = _npcDataSO.CrimeTextData ?? _crimeTextData;

            // NpcDataSOからAnimatorパラメータ名を動的に取得してハッシュ化
            _hasAnimIsWalk      = TryGetAnimatorParameter(_npcDataSO.AnimParamIsWalk, AnimatorControllerParameterType.Bool, out _animIsWalk);
            _hasAnimIsTiredWalk = TryGetAnimatorParameter(_npcDataSO.AnimParamIsTiredWalk, AnimatorControllerParameterType.Bool, out _animIsTiredWalk);
            _hasAnimIsTired     = TryGetAnimatorParameter(_npcDataSO.AnimParamIsTired, AnimatorControllerParameterType.Bool, out _animIsTired);
            _hasAnimHappy       = TryGetAnimatorParameter(_npcDataSO.AnimParamHappy, AnimatorControllerParameterType.Trigger, out _animHappy);
            _hasAnimCapture     = TryGetAnimatorParameter(_npcDataSO.AnimParamCapture, AnimatorControllerParameterType.Trigger, out _animCapture);

            // 惑星参照と移動速度を注入
            _movement.SetPlanet(planet);
            _movement.MoveSpeed = npcDataSO.MoveSpeed;

            // 個体データをレジストリから取得（なければ新規作成）
            _runtimeData = _foreignResident == null && _ambientResident == null && NpcDataRegistry.Instance != null
                ? NpcDataRegistry.Instance.GetOrCreate(npcDataSO.NpcId)
                : new NpcRuntimeData(npcDataSO.NpcId);

            // ステートを生成
            _idleState    = new IdleState(this);
            _wanderState  = new WanderState(this);
            _captureState = new CaptureState(this);
            _talkState    = new TalkState(this);

            // 初期ステートへ遷移
            ChangeState(_idleState);
        }

        // ---------------------------------------------------------------
        // Unity ライフサイクル
        // ---------------------------------------------------------------

        private void Update()
        {
            _currentState?.Tick();
            UpdateWalkAnimationBySpeed();
        }

        private void FixedUpdate()
        {
            _currentState?.FixedTick();
        }

        private void OnEnable()
        {
            if (_capturePendingForStory) s_PendingCaptures.Add(this);
        }

        private void OnDisable()
        {
            s_PendingCaptures.Remove(this);
            _wanderState?.CancelShopVisit();
            SetWalkAudio(false);
        }

        /// <summary>
        /// 実際の移動速度に基づいて歩行アニメーションを自動切り替える
        /// </summary>
        private void UpdateWalkAnimationBySpeed()
        {
            if (_rb == null || _movement == null) return;

            Vector3 surfaceNormal = _movement.GetSurfaceNormal();
            Vector3 horizontalVel = Vector3.ProjectOnPlane(_rb.linearVelocity, surfaceNormal);
            float speed = horizontalVel.magnitude;

            // ⚠️ IsMoving は経路を取得した時点で true になる。実速度を見ないと、
            // 物理でブロックされて止まっているのに歩行アニメが回り「足踏み」に見える。
            bool shouldWalk = ShouldPlayWalkAnimation(speed, Time.deltaTime);

#if UNITY_EDITOR
            if (_debugAnimationSwitch)
            {
                Debug.Log($"[NPCBrain] {gameObject.name} Speed={speed:F3} m/s, shouldWalk={shouldWalk}, IsMoving={_movement.IsMoving}, isTired={_runtimeData?.IsTired}");
            }
#endif

            SetWalkAnimation(shouldWalk);
            SetWalkAudio(shouldWalk);
        }

        private bool ShouldPlayWalkAnimation(float speed, float deltaTime)
        {
            if (!_movement.IsMoving)
            {
                _movement.ResetRabbitHop();
                return false;
            }
            if (_movement.KeepRabbitWalkAnimation)
            {
                _walkSlowTime = 0f;
                return true;
            }

            // 接触解決の一瞬の減速で待機へ戻すと、ブレンドを繰り返して脚の振りが小さくなる。
            // 開始と停止の閾値を分け、実際に止まり続けた場合だけ待機へ戻す。
            float threshold = _walkAnimationActive ? _walkSpeedThreshold * 0.5f : _walkSpeedThreshold;
            if (speed > threshold)
            {
                _walkSlowTime = 0f;
                return true;
            }

            _walkSlowTime += deltaTime;
            return _walkAnimationActive && _walkSlowTime < WalkStopDelay;
        }

        // ---------------------------------------------------------------
        // ステート遷移
        // ---------------------------------------------------------------

        public void ChangeState(IState nextState)
        {
            _currentState?.Exit();
            _currentState = nextState;
            _currentState.Enter();
        }

        public void GoToIdle()   => ChangeState(_idleState);
        public void GoToWander() => ChangeState(_foreignResident != null ? _idleState : _wanderState);

        /// <summary>
        /// 会話ステートに移行する。
        /// </summary>
        /// <param name="lookTarget">注視ターゲット（通常は Camera.main.transform）</param>
        public void GoToTalk(Transform lookTarget)
        {
            _talkState.SetTarget(lookTarget);
            ChangeState(_talkState);
        }

        /// <summary>
        /// 会話ステートを抜けてアイドルに戻る。
        /// </summary>
        public void ExitTalk()
        {
            if (IsTalking) GoToIdle();
        }

        // ---------------------------------------------------------------
        // 捕獲
        // ---------------------------------------------------------------

        /// <summary>
        /// プレイヤーキャラクターから捕獲トリガーを受け取る外部 API。
        /// </summary>
        public void TriggerCapture()
        {
            // 一般住民は勧誘枠や捕獲演出へ進めない。
            if (_ambientResident != null) return;
            if (IsBeingCaptured) return;
            if (_foreignResident != null && !_foreignResident.TryBeginRecruitment()) return;
            IsBeingCaptured = true;
            _capturePendingForStory = true;
            s_PendingCaptures.Add(this);

            // ドローンのアームアクション演出（捕獲開始）
            PlayerDroneSignals.RaiseArmAction();

            // 同種の残り個体を退去させる（多重捕獲による採掘個体値の再抽選を防止）
            if (_foreignResident == null && NpcSpawnManager.Instance != null && _npcDataSO != null)
                NpcSpawnManager.Instance.NotifyNpcCaptureStarted(_npcDataSO.NpcId, gameObject);

            ChangeState(_captureState);
        }

        internal void CompleteStoryCapture()
        {
            _capturePendingForStory = false;
            s_PendingCaptures.Remove(this);
        }

        // ---------------------------------------------------------------
        // Animator 制御ヘルパー（ステートから呼ぶ）
        // ---------------------------------------------------------------

        public void SetWalkAnimation(bool walking)
        {
            _walkAnimationActive = walking;
            if (!walking) _walkSlowTime = 0f;
            if (_animator == null) return;

            // HomeScene では捕獲状態に関わらず疲労アニメ(Tired/TiredWalk)を再生しない。
            // 通常の歩行/待機のみを使用し、疲労パラメータは常に false に固定する。
            SetAnimatorBool(_hasAnimIsWalk, _animIsWalk, walking);
            // isTiredWalk が isWalk と同一パラメータに紐付いている場合は上書きをスキップ
            if (_animIsTiredWalk != _animIsWalk)
                SetAnimatorBool(_hasAnimIsTiredWalk, _animIsTiredWalk, false);
            SetAnimatorBool(_hasAnimIsTired, _animIsTired, false);
        }

        public void TriggerHappyAnimation()
        {
            if (_animator == null || !_hasAnimHappy) return;
            _animator.SetTrigger(_animHappy);
        }

        /// <summary>
        /// 歩行中のループ効果音を再生/停止する（ステートを問わず実速度判定から呼ばれる）。
        /// </summary>
        public void SetWalkAudio(bool walking)
        {
            if (_walkAudioSource == null || _walkAudioClip == null) return;

            if (walking)
            {
                if (_walkAudioSource.clip != _walkAudioClip)
                    _walkAudioSource.clip = _walkAudioClip;
                _walkAudioSource.volume = _walkAudioVolume;
                if (!_walkAudioSource.isPlaying)
                    _walkAudioSource.Play();
            }
            else if (_walkAudioSource.isPlaying)
            {
                _walkAudioSource.Stop();
            }
        }

        public void TriggerCaptureAnimation()
        {
            if (_animator == null || !_hasAnimCapture) return;
            _animator.SetTrigger(_animCapture);
        }

        private bool TryGetAnimatorParameter(string parameterName, AnimatorControllerParameterType type, out int hash)
        {
            hash = 0;
            if (_animator == null || string.IsNullOrWhiteSpace(parameterName)) return false;

            hash = Animator.StringToHash(parameterName);

            foreach (AnimatorControllerParameter parameter in _animator.parameters)
            {
                if (parameter.name == parameterName && parameter.type == type) return true;
            }

            if (_animator.parameters.Length > 0)
            {
                Debug.LogWarning(
                    $"[NPCBrain] Animator parameter '{parameterName}' (type: {type}) was not found. " +
                    $"Check NpcDataSO '{(_npcDataSO != null ? _npcDataSO.name : "null")}' and Animator Controller.",
                    this);
            }

            return true;
        }

        private void SetAnimatorBool(bool hasParameter, int hash, bool value)
        {
            if (hasParameter) _animator.SetBool(hash, value);
        }
    }
}

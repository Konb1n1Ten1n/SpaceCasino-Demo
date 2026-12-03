using System.Collections.Generic;
using System.Threading;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.EventSystems;
using Cysharp.Threading.Tasks;
using DG.Tweening;

public partial class Home_CameraMoveCtrl : MonoBehaviour
{
    public InputAction DisableCameraAction;
    public InputAction DashAction;
    // 新Input System: WASD/左スティックなどの移動入力。x=左右、y=前後として扱う。
    public InputAction MoveAction;
    // 新Input System: マウスdelta/右スティックなどの視点操作入力。
    public InputAction LookAction;
    public InputAction RadialMenuAction;
    public InputAction ZoomInAction;
    public InputAction ZoomOutAction;

    InputAction m_CameraClickAction;
    InputAction m_CancelCameraAction;

    [Header("ターゲット設定")]
    [SerializeField] Transform m_Target;
    public Camera MainCamera;
    [SerializeField] UIcanvasCtrl m_UIcanvasCtrl;

    [Header("周回設定")]
    [SerializeField] float m_OrbitDuration = 10f;
    [SerializeField] float m_OrbitRadius = 50f;
    [SerializeField] float m_OrbitStartAngle = 0f;
    [SerializeField] bool m_OrbitClockwise = true;
    [SerializeField] Vector3 m_OrbitCameraRotationOffset = Vector3.zero;

    [Header("惑星間移動設定")]
    [Tooltip("惑星間フライト経路の中間点をワールドY方向へ持ち上げる量")]
    [SerializeField] float m_TravelArcHeight = 60f;

    [Header("惑星間ワープ設定")]
    [Tooltip("ワープ出発時にカメラが前方へ加速する距離")]
    [SerializeField, Min(0f)] float m_WarpAccelDistance = 8f;

    [Tooltip("ワープ到着時の減速距離（この距離だけ手前へテレポートし、到着位置へ滑り込む）")]
    [SerializeField, Min(0f)] float m_WarpDecelDistance = 15f;

    [Tooltip("ワープ中のFOVキック量（現在FOVへの加算値）")]
    [SerializeField, Min(0f)] float m_WarpFovKick = 18f;

    [Tooltip("ワープ中に再生する星流しパーティクル（カメラ配下・未割当でも動作する）")]
    [SerializeField] ParticleSystem m_WarpParticles;

    // 惑星切替時のズーム範囲補正（対象惑星半径 − 本星半径）。本星滞在時は 0
    float m_PlanetDistanceOffset = 0f;
    // 本星（初期ターゲット惑星）の半径。初回の惑星間移動時に記録する
    float m_BasePlanetRadius = -1f;

    // 設定は CameraManager シングルトンから取得して保持する（シーン跨ぎで共有）
    float m_MoveSpeed = 50f;
    float m_Acceleration = 5f;
    float m_Deceleration = 3f;
    [SerializeField, Min(1f)] float m_SprintSpeedMultiplier = 1.8f;

    float m_Distance = 10f;
    float m_MinDistance = 2f;
    float m_MaxDistance = 20f;
    float m_ZoomSpeed = 2f;
    bool m_DistanceInitialized;
    float m_TargetDistance = 10f;
    float m_ZoomVelocity;
    const float HomeZoomSmoothTime = 0.067f;
    const float HomeZoomSettleDistance = 0.01f;

    [Header("地形めり込み回避")]
    [Tooltip("地形が軌道半径より高い場所でカメラを一時的に押し上げ、地中へ潜って惑星が透けるのを防ぐ")]
    [SerializeField] bool m_TerrainClearanceEnabled = true;

    [Tooltip("地形表面からカメラまでに確保する余裕（m）。子カメラの浮遊揺れ（振幅0.2m）と近クリップ面の対角（約0.16m）を飲み込める値にすること")]
    [SerializeField, Min(0f)] float m_TerrainClearance = 0.8f;

    [Tooltip("地形を測る範囲の半径（m）。カメラ直下だけでなく周囲も見て、斜面で手前側にかすらないようにする")]
    [SerializeField, Min(0f)] float m_TerrainProbeRadius = 1f;

    [Tooltip("周囲を測る点の数。0 にするとカメラ直下の1点だけになる")]
    [SerializeField, Range(0, 8)] int m_TerrainProbeRingCount = 4;

    [Tooltip("押し上げが元へ戻る速さ（m/秒）。上げるときは即時で、下げるときだけこの速度で戻す")]
    [SerializeField, Min(0f)] float m_TerrainClearanceFallSpeed = 4f;

    [Tooltip("地形を測るレイのレイヤー。既定は地形メッシュのある Default のみ。木や建物にも当てたいなら BuildObject を足す")]
    [SerializeField] LayerMask m_TerrainProbeLayers = 1;

    // 現在の押し上げ量（m）。ユーザーのズーム値を汚さないよう m_Distance には足し込まず、
    // 位置を作るときにだけ加算する
    float m_TerrainClearanceBoost;
    readonly RaycastHit[] m_TerrainProbeHits = new RaycastHit[16];

    [Header("障害物の進行ブロック")]
    [Tooltip("建築オブジェクトの足元フットプリントへ進入できないようにする（木の幹や建物にぶつかって止まる）")]
    [SerializeField] bool m_ObstacleBlockEnabled = true;

    [Tooltip("プレイヤーの体の半径（m）。フットプリントにこの分の余白を足して判定する")]
    [SerializeField, Min(0f)] float m_ObstacleBodyRadius = 0.4f;

    [Tooltip("プレイヤー（ドローン）の体の高さ（m）。カメラリグの位置を中心にこの高さぶんを体とみなし、" +
             "判定ボックスと縦に重なったときだけ塞ぐ。0 にすると一点判定になる")]
    [SerializeField, Min(0f)] float m_ObstacleBodyHeight = 2.0f;

    [Tooltip("障害物を探すレイヤー。既定は BuildObject（16）")]
    [SerializeField] LayerMask m_ObstacleLayers = 1 << 16;

    readonly Collider[] m_ObstacleColliders = new Collider[32];
    readonly List<PlacementJudgeWorldBox> m_ObstacleBoxes = new List<PlacementJudgeWorldBox>();

    [Header("樹冠のカメラ近接フェード")]
    [Tooltip("カメラが木の樹冠に入り込んだとき、近くの葉をディザで透かして視界を確保する")]
    [SerializeField] bool m_ProximityFadeEnabled = true;

    [Tooltip("これより近い建築オブジェクトのピクセルは完全に消える（m）")]
    [SerializeField, Min(0f)] float m_ProximityFadeNear = 0.4f;

    [Tooltip("これより遠ければ完全に見える（m）。Near 以下にすると無効になる")]
    [SerializeField, Min(0f)] float m_ProximityFadeFar = 2.2f;

    static readonly int ProximityFadeShaderId = Shader.PropertyToID("_BuildObjectProximityFade");

    [Header("タイトルからの着地演出")]
    [Tooltip("着地点の真上へ回り込むのにかける秒数（第1段）")]
    [SerializeField] float m_LandingApproachDuration = 2.0f;
    [Tooltip("回り込みの進み方")]
    [SerializeField] AnimationCurve m_LandingApproachCurve = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);
    [Tooltip("真上から降りるのにかける秒数（第2段）")]
    [SerializeField] float m_LandingDescentDuration = 2.2f;
    [Tooltip("降下の進み方。加速して減速するカーブにすると降下感が出る")]
    [SerializeField] AnimationCurve m_LandingDescentCurve = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);
    [Tooltip("周回カメラの向きから球面カメラの向きへブレンドを終える割合（第1段に対する比率）")]
    [SerializeField, Range(0.05f, 1f)] float m_LandingRotationBlend = 0.4f;
    [Tooltip("重い初期化の完了を待つ上限秒数。超えたら警告を出してそのまま降下を始める")]
    [SerializeField] float m_LandingWorldReadyTimeout = 15f;
    [Tooltip("降下を始める前に「この時間より速いフレーム」が連続して来ることを確認する（ミリ秒）")]
    [SerializeField] float m_LandingSettleFrameMilliseconds = 50f;
    [Tooltip("降下を始めるのに必要な、速いフレームの連続回数")]
    [SerializeField, Min(1)] int m_LandingSettleFrames = 3;
    [Tooltip("演出の1フレームあたりの進行上限（秒）。フレーム落ちしてもカメラがワープしないようにする")]
    [SerializeField] float m_LandingMaxStepSeconds = 1f / 30f;
    [Tooltip("回り込み中に機体を傾ける強さ（PlayerDroneSignals の移動強度として発行する）")]
    [SerializeField, Range(0f, 1.5f)] float m_LandingDroneLean = 0.8f;
    [Tooltip("手がせり上がり始めるタイミング（第1段に対する割合）")]
    [SerializeField, Range(0f, 1f)] float m_LandingHandEntryStart = 0.55f;
    [Tooltip("降下中に一時的に広げる画角（度）。0 で無効")]
    [SerializeField] float m_LandingFovPunch = 8f;
    [Tooltip("接地直前に入れる微振動の強さ（メートル）。0 で無効")]
    [SerializeField] float m_LandingShakeAmplitude = 0.25f;
    [Tooltip("微振動を始めるタイミング（降下全体に対する割合）")]
    [SerializeField, Range(0f, 1f)] float m_LandingShakeStart = 0.78f;
    [Tooltip("微振動の速さ（Hz）")]
    [SerializeField] float m_LandingShakeFrequency = 22f;
    [Tooltip("着地したときの惑星中心からの距離（m）。ズーム可動域と地表クリアランスでクランプされる")]
    [SerializeField] float m_LandingEndDistance = 65f;
    [Tooltip("着地したときのピッチ（度）。0 は真下ではなく地平線（＝宇宙）を向く。負の値で見下ろす")]
    [SerializeField] float m_LandingEndPitch = -50.409f;
    [Tooltip("降下の終点が地表からこれ以上高いことを保証する（メートル）")]
    [SerializeField] float m_LandingMinClearance = 3f;
    [Tooltip("接地時にスラスターSEをフェードアウトさせる秒数")]
    [SerializeField] float m_LandingThrusterFadeOutSeconds = 0.35f;
    [Tooltip("着地時に出す砂煙のプレハブ。未設定なら砂煙を出さない")]
    [SerializeField] GameObject m_LandingDustPrefab;
    [Tooltip("砂煙の大きさ倍率")]
    [SerializeField] float m_LandingDustScale = 1f;
    [Tooltip("砂煙を地表から浮かせる距離（m）。Zファイティング防止")]
    [SerializeField] float m_LandingDustSurfaceOffset = 0.05f;
    [Tooltip("砂煙を視線方向へ送り出す距離（m）。0 だとカメラの真下＝画面外に出てしまう。" +
             "実測では 1m ごとにスクリーン座標が約71px 上がる（4m 以下だと画面外へ落ちる）")]
    [SerializeField] float m_LandingDustForwardOffset = 5f;
    [Tooltip("砂煙を自動で破棄するまでの秒数")]
    [SerializeField] float m_LandingDustLifetimeSeconds = 4f;

    [Header("タイトルへの上昇演出")]
    [Tooltip("方位を保ったまま周回軌道の高さまで上がる秒数（第1段）")]
    [SerializeField] float m_AscentClimbDuration = 2.0f;
    [Tooltip("上昇の進み方")]
    [SerializeField] AnimationCurve m_AscentClimbCurve = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);
    [Tooltip("周回円の上の点へ回り込む秒数（第2段）")]
    [SerializeField] float m_AscentSwingDuration = 1.6f;
    [Tooltip("回り込みの進み方")]
    [SerializeField] AnimationCurve m_AscentSwingCurve = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);
    [Tooltip("球面カメラの向きから周回カメラの向きへブレンドを始めるタイミング（第2段に対する割合）")]
    [SerializeField, Range(0f, 0.95f)] float m_AscentRotationBlendStart = 0.45f;
    [Tooltip("上昇中に向けるピッチ（度）。0 は真上ではなく地平線（＝宇宙）。負の値で惑星を見下ろしたまま上がる")]
    [SerializeField] float m_AscentPitch = -30f;
    [Tooltip("ドローンの手を引っ込め始めるタイミング（第2段に対する割合）")]
    [SerializeField, Range(0f, 1f)] float m_AscentHandExitStart = 0.35f;
    [Tooltip("上昇中に一時的に広げる画角（度）。0 で無効")]
    [SerializeField] float m_AscentFovPunch = 6f;

    /// <summary>タイトルからの降下演出中か。Update での操作反映を止めるために使う。</summary>
    bool m_IsLandingDescent;

    /// <summary>
    /// タイトル周回の高さ（惑星中心からの Y オフセット）。
    /// 起動時の周回で実測値を記録し、上昇演出の終点に使う。
    /// 既定値は GameStartScene() がカメラを置く初期位置の y と同じ。
    /// </summary>
    float m_TitleOrbitHeight = 22.7f;

    /// <summary>周回の高さを記録済みか。</summary>
    bool m_HasTitleOrbitHeight;

    /// <summary>降下開始前に数えている「速いフレーム」の連続回数。</summary>
    int m_LandingSettleFrameCount;

    float m_FloatAmplitude = 0.2f;
    float m_FloatSpeed = 1f;

    bool m_FirstPersonMode = false;
    float m_MouseSensitivity = 2f;
    bool m_LastLookInputFromGamepad;
    float m_FirstPersonMoveSpeed = 5f;
    float m_MinPitch = -80f;
    float m_MaxPitch = 80f;
    [SerializeField, Range(0f, 1f)] float m_CameraControlSoundInputDeadzone = 0.08f;
    
    [SerializeField, ReadOnly] Quaternion m_CurrentRotation;
    float m_FloatTime;
    Vector2 m_CurrentVelocity;
    float m_Yaw;
    [SerializeField, ReadOnly] float m_Pitch;

    // カジノ卓セッション退避用の軌道カメラ内部状態（インタラクト前の姿勢を完全復元するため）
    bool m_HasSavedCasinoSessionCameraState;
    Quaternion m_SavedCasinoSessionRotation;
    float m_SavedCasinoSessionDistance;
    float m_SavedCasinoSessionPitch;

    // カメラ操作が有効かどうか（デフォルトは無効）
    bool m_CameraControlEnabled = false;
    bool m_IsExistingObjectMovePlacementActive;

    [Header("カジノ惑星カメラ")]
    [SerializeField, Min(0.5f), Tooltip("カジノ惑星滞在中の地表からの高さ（m）。惑星半径に加算した距離へ寄せる。Play Mode中の変更も即座に反映される")]
    float m_CasinoPlanetGroundClearance = 5f;

    [SerializeField, Min(0.1f), Tooltip("カジノ惑星滞在中の移動速度（m/秒）。本星は角速度指定だが、カジノ惑星は半径が大きく体感が変わるため線速度で指定する。Play Mode中の変更も即座に反映される")]
    float m_CasinoPlanetMoveSpeed = 5.95f;

    [SerializeField, Min(1f), Tooltip("カジノ惑星滞在中に固定距離へ寄せる速度（unit/秒）")]
    float m_CasinoPlanetApproachSpeed = 25f;

    [Tooltip("カジノ惑星の陸地（台地）の外形。海・崖の側へ出ないよう移動をクランプする。未割当ならクランプしない")]
    [SerializeField] CasinoPlanetSurfaceBoundsSO m_CasinoPlanetSurfaceBounds;

    [SerializeField, Min(0f), Tooltip("台地の外周より内側に確保する余白（m）。縁ぎりぎりで止まらないようにする")]
    float m_CasinoPlanetBoundaryMargin = 1.5f;

    [Tooltip("カジノ惑星の地形メッシュの親（mdl_CasinoPlanet_Terrain）。接地レイはこの直下の子に当たったヒットだけを採用する。未割当なら惑星直下から名前で解決する")]
    [SerializeField] Transform m_CasinoPlanetTerrainMeshRoot;

    [Tooltip("接地レイのレイヤーマスク。地形メッシュのレイヤー（既定 Default）")]
    [SerializeField] LayerMask m_CasinoGroundMask = 1;

    [SerializeField, Min(0f), Tooltip("一度に登れる段差の上限（m）。超える段差は壁として扱い進めない。実測: 階段の蹴上0.16〜0.19m／登る必要がある最大0.434m／塞ぎたい壁の最小1.201m")]
    float m_CasinoMaxStepUp = 0.5f;

    [SerializeField, Min(0f), Tooltip("沈下エリアの床にいるときだけ適用する段差上限（m）。Portal ピットは全方位が1.198mの壁で囲まれており、通常の上限では出られなくなるため引き上げる")]
    float m_CasinoSunkenAreaMaxStepUp = 1.4f;

    [Tooltip("沈下エリアの床とみなす地形メッシュ名（完全一致）。ここに居るときだけ上の上限が使われる")]
    [SerializeField] string[] m_CasinoSunkenAreaSurfaceNames = { "Portal_Base", "ChinchiroCorner_Floor" };

    [SerializeField, Min(0.1f), Tooltip("地表が高くなるときのカメラ追従速度（m/秒）。階段を上るときのカクつきを抑える")]
    float m_CasinoGroundRiseSpeed = 8f;

    [SerializeField, Min(0.1f), Tooltip("地表が低くなるときのカメラ追従速度（m/秒）。高台から降りるときは少し速い方が自然に見える")]
    float m_CasinoGroundFallSpeed = 12f;

    [SerializeField, Min(0f), Tooltip("頭上に必要な余裕（m）。接地面から「カメラ高さ＋この値」の範囲に地形があるセルは、体が入らない場所として進入禁止にする")]
    float m_CasinoHeadroomMargin = 0.3f;

    [SerializeField, Min(0f), Tooltip("壁の手前で止まる余白（m）。進行方向のこの距離だけ先も判定し、そこが壁なら進まない。近クリップ面（0.1m）が壁に埋まるのを防ぐ")]
    float m_CasinoWallStandoff = 0.4f;

    // 接地レイの射出高さ／到達深さ（惑星半径からのオフセット）。
    // 歩ける面は半径 99.0〜104.5 に収まるので、110 から 88 までを見れば必ず捉えられる。
    const float CasinoGroundProbeAbove = 10f;
    const float CasinoGroundProbeBelow = 12f;

    // 接地面と同一とみなす誤差（m）。この範囲の高さ違いは「屋根」として扱わない
    const float CasinoHeadroomEpsilon = 0.05f;
    // 天井を探す上向きレイの到達距離（m）。いちばん高い地形でも足元との差は5.6m程度
    const float CasinoCeilingProbeRange = 20f;

    // 現在の接地半径（惑星中心からの距離）のキャッシュ。カジノ惑星滞在中のみ使う
    float m_CasinoGroundRadius;
    bool m_HasCasinoGroundRadius;
    // 現在接地している地形メッシュ名。沈下エリアの判定に使う
    string m_CasinoGroundSurfaceName;
    Transform m_ResolvedCasinoTerrainMeshRoot;
    readonly List<MeshCollider> m_SnagonHouseFloors = new List<MeshCollider>();
    readonly List<SpaceCasino.RabbitHomeworld.RabbitHouseFloor> m_RabbitHouseFloors = new();
    bool m_RabbitHouseFloorsResolved;
    bool m_SnagonHouseFloorsResolved;
    MeshCollider m_SnagonWalkableFloor;
    Vector3 m_SnagonFloorProbeNormal;
    float m_SnagonFloorStepCeiling = float.NegativeInfinity;
    readonly RaycastHit[] m_CasinoGroundHits = new RaycastHit[16];
    // 天井を探す上向きレイ用のバッファ。m_CasinoGroundHits は下向きレイの結果を保持したまま
    // 参照するため、必ず別配列にすること
    readonly RaycastHit[] m_CasinoCeilingHits = new RaycastHit[16];

    [Header("Overview Orbit Drag")]
    [SerializeField] float m_OverviewDragYawSpeed = 0.12f;
    [SerializeField] float m_OverviewDragPitchSpeed = 0.08f;
    [SerializeField, Range(0f, 1f)] float m_OverviewGamepadLookDeadzone = 0.18f;
    [SerializeField] float m_OverviewMinElevation = -75f;
    [SerializeField] float m_OverviewMaxElevation = 75f;
    bool m_IsOverviewDragging;

    [Header("Radial Menu Debug")]
    [SerializeField] bool _showRadialDebug;
    [SerializeField, Range(2, 16)] int _radialSliceCount = 8;
    [SerializeField, Range(0f, 1f)] float _radialDeadZone = 0.25f;
    [SerializeField] float _radialDebugRadius = 96f;
    [SerializeField] Vector2 _radialDebugScreenOffset = Vector2.zero;
    [SerializeField, ReadOnly] Vector2 _radialInput;
    [SerializeField, ReadOnly] float _radialInputAngle;
    [SerializeField, ReadOnly] float _radialInputStrength;
    [SerializeField, ReadOnly] int _radialSelectedSlice = -1;
    bool m_IsRadialMenuHoldActive;
    bool m_ShowCursorOnRelease;
    bool m_IsRadialMenuKeyboardMouseInput;
    bool m_RadialMouseStartedLocked;
    Vector2 m_RadialMouseStartPosition;
    Vector2 m_RadialMouseAccumulatedDelta;
    int m_RadialMouseDeltaReadFrame = -1;
    const float RadialMouseFullStrengthPixels = 120f;
    static Texture2D s_RadialDebugTexture;

    /// <summary>
    /// カメラ操作が有効かどうかを外部から参照するプロパティ
    /// </summary>
    public bool IsCameraControlEnabled => m_CameraControlEnabled;
    public InputAction CameraClickAction => m_CameraClickAction;
    public bool IsAltitudeControlAvailable => !m_FirstPersonMode && !UsesVisitingPlanetGround;
    public float CurrentDistance => m_Distance;
    public bool IsRadialMenuHoldActive => m_IsRadialMenuHoldActive;
    public bool IsRadialMenuKeyboardMouseInput =>
        m_IsRadialMenuHoldActive && m_IsRadialMenuKeyboardMouseInput;
    public int CurrentRadialSelectedSlice => _radialSelectedSlice;
    public float CurrentRadialInputAngle => _radialInputAngle;
    public float CurrentRadialInputStrength => _radialInputStrength;

    System.Threading.CancellationTokenSource m_OrbitCancellationTokenSource;

    public bool BuildModeActive { get; set; }

    void Start()
    {
        InitializeInputActions();

        GameStartScene();
        StartSetUp();
    }

    void OnDisable()
    {
        CancelRadialMenuHold(false);
        ResetZoomSmoothing();
        SpaceCasino.Rendering.HomePlanetBoundaryGlitch.SetState(MainCamera, 0f);
        // グローバル値はエディタの Play Mode を抜けても残り、Scene ビューの植生まで
        // 透けたままになるため必ず戻す
        Shader.SetGlobalVector(ProximityFadeShaderId, Vector4.zero);

        StopCameraControlMoveSE();
        m_OrbitCancellationTokenSource?.Cancel();
        m_OrbitCancellationTokenSource?.Dispose();
        m_OrbitCancellationTokenSource = null;

        var mgr = CameraManager.Instance;
        if (mgr != null)
            mgr.OnSettingsChanged -= OnCameraSettingsChanged;

        if (DisableCameraAction != null)
        {
            DisableCameraAction.started -= OnDisableCameraHoldStarted;
            DisableCameraAction.canceled -= OnDisableCameraHoldCanceled;
        }

        if (m_CancelCameraAction != null)
            m_CancelCameraAction.performed -= OnCancelCameraPressed;

        DisposeInputAction(ref DisableCameraAction);
        DisposeInputAction(ref DashAction);
        DisposeInputAction(ref MoveAction);
        DisposeInputAction(ref LookAction);
        DisposeInputAction(ref RadialMenuAction);
        DisposeInputAction(ref ZoomInAction);
        DisposeInputAction(ref ZoomOutAction);
        DisposeInputAction(ref m_CameraClickAction);
        DisposeInputAction(ref m_CancelCameraAction);
    }

    void InitializeInputActions()
    {
        // 既定バインドは旧操作と同じキーを使い、キーコンフィグではAction側だけを差し替える。
        DisableCameraAction = new InputAction("DisableCamera", InputActionType.Button);
        DisableCameraAction.AddBinding("<Keyboard>/space");
        // ゲームパッドのLT/RT長押し中だけカメラ操作を止め、リングメニュー入力を読む。
        // LB/RBはアイテムスライダーに転用するため除外。
        DisableCameraAction.AddBinding("<Gamepad>/leftTrigger");
        DisableCameraAction.AddBinding("<Gamepad>/rightTrigger");
        DisableCameraAction.AddBinding("<Joystick>/button5");
        DisableCameraAction.AddBinding("<Joystick>/button7");
        DisableCameraAction.AddBinding("*/{PrimaryTrigger}");
        DisableCameraAction.started += OnDisableCameraHoldStarted;
        DisableCameraAction.canceled += OnDisableCameraHoldCanceled;
        DisableCameraAction.Enable();

        m_CancelCameraAction = new InputAction("CancelCameraControl", InputActionType.Button);
        m_CancelCameraAction.AddBinding("<Keyboard>/escape");
        m_CancelCameraAction.AddBinding("<Gamepad>/buttonEast");
        m_CancelCameraAction.AddBinding("<Gamepad>/start");
        m_CancelCameraAction.AddBinding("<Joystick>/button2");
        m_CancelCameraAction.AddBinding("*/{Cancel}");
        m_CancelCameraAction.AddBinding("*/{Back}");
        m_CancelCameraAction.performed += OnCancelCameraPressed;
        m_CancelCameraAction.Enable();

        DashAction = new InputAction("Dash", InputActionType.Button);
        DashAction.AddBinding("<Gamepad>/leftStickPress");
        DashAction.AddBinding("<Joystick>/button10");
        DashAction.AddCompositeBinding("OptionalModifier")
            .With("Modifier", "")
            .With("Binding", "<Keyboard>/leftShift");
        DashAction.Enable();

        MoveAction = CreateDefaultMoveAction();
        MoveAction.Enable();

        RadialMenuAction = new InputAction("Radial Menu", InputActionType.Value, "<Gamepad>/leftStick");
        RadialMenuAction.AddBinding("<Gamepad>/dpad");
        RadialMenuAction.AddBinding("<Joystick>/stick");
        RadialMenuAction.AddBinding("*/{Primary2DMotion}");
        RadialMenuAction.Enable();

        LookAction = new InputAction("Look", InputActionType.PassThrough);
        LookAction.expectedControlType = "Vector2";
        LookAction.AddBinding("<Mouse>/delta");
        LookAction.AddBinding("*/{Secondary2DMotion}");
        LookAction.AddCompositeBinding("2DVector(mode=1)")
            .With("Up", "<Gamepad>/rightStick/up")
            .With("Down", "<Gamepad>/rightStick/down")
            .With("Left", "<Gamepad>/rightStick/left")
            .With("Right", "<Gamepad>/rightStick/right");
        LookAction.Enable();

        m_CameraClickAction = new InputAction("CameraClick", InputActionType.Button);
        m_CameraClickAction.AddBinding("<Mouse>/leftButton");
        m_CameraClickAction.AddBinding("<Gamepad>/buttonSouth");
        m_CameraClickAction.AddBinding("<Joystick>/trigger");
        m_CameraClickAction.AddBinding("<Joystick>/button1");
        m_CameraClickAction.AddBinding("*/{Submit}");
        m_CameraClickAction.AddBinding("*/{PrimaryAction}");
        m_CameraClickAction.Enable();

        ZoomInAction = new InputAction("ZoomIn", InputActionType.Button);
        ZoomInAction.AddBinding("<Mouse>/scroll/up");
        ZoomInAction.AddBinding("<Gamepad>/dpad/up");
        ZoomInAction.AddBinding("<Joystick>/{Hatswitch}/up");
        ZoomInAction.Enable();

        ZoomOutAction = new InputAction("ZoomOut", InputActionType.Button);
        ZoomOutAction.AddBinding("<Mouse>/scroll/down");
        ZoomOutAction.AddBinding("<Gamepad>/dpad/down");
        ZoomOutAction.AddBinding("<Joystick>/{Hatswitch}/down");
        ZoomOutAction.Enable();
    }

    InputAction CreateDefaultMoveAction()
    {
        var action = new InputAction("Move", InputActionType.Value);
        action.expectedControlType = "Vector2";
        action.AddCompositeBinding("2DVector(mode=1)")
            .With("Up", "<Keyboard>/w")
            .With("Down", "<Keyboard>/s")
            .With("Left", "<Keyboard>/a")
            .With("Right", "<Keyboard>/d");
        action.AddCompositeBinding("2DVector(mode=1)")
            .With("Up", "<Gamepad>/leftStick/up")
            .With("Down", "<Gamepad>/leftStick/down")
            .With("Left", "<Gamepad>/leftStick/left")
            .With("Right", "<Gamepad>/leftStick/right");
        action.AddBinding("<Joystick>/stick");
        action.AddBinding("<Joystick>/{Hatswitch}");
        action.AddBinding("*/{Primary2DMotion}");
        action.AddBinding("*/{Hatswitch}");
        return action;
    }

    static void DisposeInputAction(ref InputAction action)
    {
        if (action == null) return;
        action.Disable();
        action.Dispose();
        action = null;
    }

    Vector2 ReadMoveInput()
    {
        Vector2 value = MoveAction != null ? MoveAction.ReadValue<Vector2>() : Vector2.zero;

        // チュートリアルの「移動する」判定。スティックの遊びを拾わないよう閾値を設ける。
        // ⚠️ 旗は「通知した」ではなく「通知が受理された」ときだけ立てること。
        //    Notify はチュートリアルの初期化前や非表示中は false を返して握り潰すので、
        //    呼んだ時点で旗を立てると、その1回で移動目標が永久に未達成のままになる
        //    （＝全達成にならず、リストが消えなくなる）。
        if (!m_TutorialMoveNotified && value.sqrMagnitude > 0.25f)
        {
            m_TutorialMoveNotified = SpaceCasino.UI.TutorialQuestCtrl.Notify(
                SpaceCasino.UI.TutorialQuestId.Move);
        }

        return value;
    }

    /// <summary>チュートリアルへ移動を1回だけ通知するための既済み旗</summary>
    bool m_TutorialMoveNotified;
    Vector2 ReadLookInput()
    {
        if (LookAction == null) return Vector2.zero;
        Vector2 val = LookAction.ReadValue<Vector2>();
        bool usedJoystickFallback = false;

        // 一部デバイスは Gamepad ではなく Joystick として認識され、右スティックが z/rz 軸で届く。
        // その場合 LookAction の <Gamepad>/rightStick は反応しないため、z/rz からフォールバックする。
        if (val.sqrMagnitude <= 0.000001f)
        {
            Vector2 fallback = ReadJoystickLookFallback();
            if (fallback.sqrMagnitude > 0.000001f)
            {
                val = fallback;
                usedJoystickFallback = true;
            }
        }

        // 現在の入力がゲームパッド由来だった場合のみ、数値をマウス並みに増幅させる。
        // activeControl の型ではなく device 判定にすることで、rightStick 入力を安定して検出する。
        var activeControl = LookAction.activeControl;
        bool isPadLikeInput = usedJoystickFallback || (activeControl != null && (activeControl.device is Gamepad || activeControl.device is Joystick));
        m_LastLookInputFromGamepad = isPadLikeInput;

        if (isPadLikeInput)
        {
            float gamepadSensitivity = CameraManager.Instance != null ? CameraManager.Instance.GamepadLookSensitivity : 1f;
            val *= gamepadSensitivity * 800f * Time.deltaTime;
        }

        return val;
    }

    // ReadLookInput() 内でゲームパッド感度を適用済みの場合は、マウス感度を重ねない
    float GetLookSensitivityScale() => m_LastLookInputFromGamepad ? 1f : m_MouseSensitivity;

    // ReadJoystickLookFallback 用のキャッシュ。
    // TryGetChildControl は文字列検索のため毎フレーム呼ばず、デバイスが変わったときのみ再解決する
    Joystick m_FallbackJoystick;
    UnityEngine.InputSystem.Controls.AxisControl m_FallbackZAxis;
    UnityEngine.InputSystem.Controls.AxisControl m_FallbackRzAxis;

    Vector2 ReadJoystickLookFallback()
    {
        var joystick = Joystick.current;
        if (joystick == null) return Vector2.zero;

        if (!ReferenceEquals(joystick, m_FallbackJoystick))
        {
            m_FallbackJoystick = joystick;
            m_FallbackZAxis = joystick.TryGetChildControl<UnityEngine.InputSystem.Controls.AxisControl>("z");
            m_FallbackRzAxis = joystick.TryGetChildControl<UnityEngine.InputSystem.Controls.AxisControl>("rz");
            if (m_FallbackZAxis == null || m_FallbackRzAxis == null)
            {
                m_FallbackZAxis = joystick.TryGetChildControl<UnityEngine.InputSystem.Controls.AxisControl>("rx");
                m_FallbackRzAxis = joystick.TryGetChildControl<UnityEngine.InputSystem.Controls.AxisControl>("ry");
            }
        }
        if (m_FallbackZAxis == null || m_FallbackRzAxis == null) return Vector2.zero;

        float x = m_FallbackZAxis.ReadValue();
        float y = m_FallbackRzAxis.ReadValue();
        Vector2 fallback = new Vector2(x, y);

        // 微小ノイズ除去
        if (fallback.sqrMagnitude < 0.0004f)
            return Vector2.zero;

        return fallback;
    }

    float ReadZoomInput()
    {
        float zoomIn = ZoomInAction != null && ZoomInAction.IsPressed() ? 1f : 0f;
        float zoomOut = ZoomOutAction != null && ZoomOutAction.IsPressed() ? 1f : 0f;
        return zoomIn - zoomOut;
    }

    void UpdateCameraControlSE(Vector2 lookInput, float movementSpeedNormalized, float zoomInput, bool forceRotateActive = false)
    {
        float deadzoneSqr = m_CameraControlSoundInputDeadzone * m_CameraControlSoundInputDeadzone;
        bool isRotating = forceRotateActive ||
                          lookInput.sqrMagnitude > deadzoneSqr ||
                          Mathf.Abs(zoomInput) > m_CameraControlSoundInputDeadzone;
        AudioManager.Instance?.UpdateCameraControlMoveSE(movementSpeedNormalized);
        AudioManager.Instance?.SetCameraControlRotateSEActive(isRotating);
    }

    void StopCameraControlMoveSE() => AudioManager.Instance?.StopCameraControlSE();
    bool WasCameraClickPressedThisFrame() => m_CameraClickAction != null && m_CameraClickAction.WasPressedThisFrame();
    bool IsCameraClickPressed() => m_CameraClickAction != null && m_CameraClickAction.IsPressed();

    void UpdateRadialMenuInput()
    {
        if (m_IsRadialMenuKeyboardMouseInput)
        {
            Mouse mouse = Mouse.current;
            if (mouse == null)
            {
                ApplyRadialMenuInput(Vector2.zero);
                return;
            }

            Vector2 mouseDisplacement;
            if (m_RadialMouseStartedLocked)
            {
                if (m_RadialMouseDeltaReadFrame != Time.frameCount)
                {
                    m_RadialMouseAccumulatedDelta += mouse.delta.ReadValue();
                    m_RadialMouseDeltaReadFrame = Time.frameCount;
                }
                mouseDisplacement = m_RadialMouseAccumulatedDelta;
            }
            else
            {
                mouseDisplacement = mouse.position.ReadValue() - m_RadialMouseStartPosition;
            }

            ApplyRadialMenuInput(Vector2.ClampMagnitude(
                mouseDisplacement / RadialMouseFullStrengthPixels, 1f));
            return;
        }

        ApplyRadialMenuInput(RadialMenuAction != null
            ? RadialMenuAction.ReadValue<Vector2>()
            : Vector2.zero);
    }

    void ApplyRadialMenuInput(Vector2 input)
    {
        _radialInput = input;
        _radialInputStrength = _radialInput.magnitude;

        if (_radialInputStrength < _radialDeadZone)
        {
            _radialInputAngle = 0f;
            _radialSelectedSlice = -1;
            return;
        }

        // 上方向を0度として、時計回りにスライス番号を計算する。
        _radialInputAngle = Mathf.Atan2(_radialInput.x, _radialInput.y) * Mathf.Rad2Deg;
        if (_radialInputAngle < 0f)
            _radialInputAngle += 360f;

        int sliceCount = GetEffectiveRadialSliceCount();
        float sliceAngle = 360f / sliceCount;
        _radialSelectedSlice = Mathf.FloorToInt((_radialInputAngle + sliceAngle * 0.5f) / sliceAngle) % sliceCount;
    }

    void ResetRadialMenuInput()
    {
        _radialInput = Vector2.zero;
        _radialInputAngle = 0f;
        _radialInputStrength = 0f;
        _radialSelectedSlice = -1;
        m_RadialMouseStartPosition = Vector2.zero;
        m_RadialMouseAccumulatedDelta = Vector2.zero;
        m_RadialMouseDeltaReadFrame = -1;
    }

    int GetEffectiveRadialSliceCount()
    {
        int fallbackSliceCount = Mathf.Max(2, _radialSliceCount);
        return m_UIcanvasCtrl != null
            ? m_UIcanvasCtrl.GetRadialMenuSliceCount(fallbackSliceCount)
            : fallbackSliceCount;
    }

    void SyncRadialMenuUiSelection()
    {
        m_UIcanvasCtrl?.UpdateRadialMenuSelection(_radialSelectedSlice, GetEffectiveRadialSliceCount());
    }

    public void CancelRadialMenuHold(bool restoreCameraControl = true)
    {
        if (!m_IsRadialMenuHoldActive)
            return;

        bool wasKeyboardMouseInput = m_IsRadialMenuKeyboardMouseInput;
        m_IsRadialMenuHoldActive = false;
        m_IsRadialMenuKeyboardMouseInput = false;
        ResetRadialMenuInput();
        m_UIcanvasCtrl?.EndRadialMenu(false);
        if (wasKeyboardMouseInput)
            m_UIcanvasCtrl?.NotifyKeyboardMouseRadialMenuCanceled();
        if (!restoreCameraControl)
            return;
        if (m_UIcanvasCtrl != null && m_UIcanvasCtrl.IsCameraControlBlockedByUi)
        {
            DisableCameraControlForGameplayUi(!m_UIcanvasCtrl.IsGamepadActive);
            return;
        }

        if (m_UIcanvasCtrl != null && m_UIcanvasCtrl.onOverviewMode)
            DisableCameraControl();
        else
            EnableCameraControl();
    }

    public bool BeginKeyboardMouseRadialMenu()
    {
        return TryBeginRadialMenu(true);
    }

    public void CompleteKeyboardMouseRadialMenu()
    {
        if (!m_IsRadialMenuHoldActive || !m_IsRadialMenuKeyboardMouseInput)
            return;

        CompleteRadialMenuHold();
    }

#if UNITY_EDITOR
    void OnGUI()
    {
        if (!_showRadialDebug)
            return;

        DrawRadialDebugGui();
    }

    void DrawRadialDebugGui()
    {
        int sliceCount = GetEffectiveRadialSliceCount();
        float radius = Mathf.Max(24f, _radialDebugRadius);
        Vector2 center = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f) + _radialDebugScreenOffset;
        float sliceAngle = 360f / sliceCount;
        float halfSlice = sliceAngle * 0.5f;

        DrawGuiCircle(center, radius * Mathf.Clamp01(_radialDeadZone), new Color(0.35f, 0.35f, 0.35f, 0.8f), 48, 2f);
        DrawGuiCircle(center, radius, new Color(1f, 1f, 1f, 0.55f), 64, 2f);

        for (int i = 0; i < sliceCount; i++)
        {
            float boundaryAngle = i * sliceAngle - halfSlice;
            Color color = i == _radialSelectedSlice || ((i + 1) % sliceCount) == _radialSelectedSlice
                ? Color.yellow
                : new Color(1f, 1f, 1f, 0.35f);
            DrawGuiLine(center, center + AngleToGuiDirection(boundaryAngle) * radius, color, 2f);
        }

        if (_radialSelectedSlice >= 0)
        {
            float centerAngle = _radialSelectedSlice * sliceAngle;
            DrawGuiLine(center, center + AngleToGuiDirection(centerAngle) * radius, new Color(1f, 0.2f, 0.1f, 0.9f), 4f);
        }

        if (_radialInputStrength >= _radialDeadZone)
            DrawGuiLine(center, center + AngleToGuiDirection(_radialInputAngle) * radius * Mathf.Clamp01(_radialInputStrength), Color.red, 3f);

        GUI.Label(new Rect(center.x + radius + 12f, center.y - 36f, 220f, 80f),
            $"Angle: {_radialInputAngle:0.0}\nStrength: {_radialInputStrength:0.00}\nSlice: {_radialSelectedSlice}");
    }

    static Vector2 AngleToGuiDirection(float angle)
    {
        float rad = angle * Mathf.Deg2Rad;
        return new Vector2(Mathf.Sin(rad), -Mathf.Cos(rad));
    }

    static void DrawGuiCircle(Vector2 center, float radius, Color color, int segments, float width)
    {
        if (radius <= 0f) return;

        Vector2 prev = center + AngleToGuiDirection(0f) * radius;
        for (int i = 1; i <= segments; i++)
        {
            float angle = 360f * i / segments;
            Vector2 next = center + AngleToGuiDirection(angle) * radius;
            DrawGuiLine(prev, next, color, width);
            prev = next;
        }
    }

    static void DrawGuiLine(Vector2 start, Vector2 end, Color color, float width)
    {
        if (s_RadialDebugTexture == null)
        {
            s_RadialDebugTexture = new Texture2D(1, 1);
            s_RadialDebugTexture.SetPixel(0, 0, Color.white);
            s_RadialDebugTexture.Apply();
        }

        Matrix4x4 matrix = GUI.matrix;
        Color previousColor = GUI.color;
        Vector2 delta = end - start;
        float angle = Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg;
        float length = delta.magnitude;

        GUI.color = color;
        GUIUtility.RotateAroundPivot(angle, start);
        GUI.DrawTexture(new Rect(start.x, start.y - width * 0.5f, length, width), s_RadialDebugTexture);
        GUI.matrix = matrix;
        GUI.color = previousColor;
    }
#endif

    void Update()
    {
        // 着地演出中はカメラ状態を演出側が全面的に握る
        if (m_IsLandingDescent)
        {
            ResetZoomSmoothing();
            return;
        }

        // 惑星間移動アニメーションや緑化カットシーンの再生中は、カメラ操作の有効化・
        // ラジアルメニュー等の入力を全面ブロックする。
        // フライト開始時に DisableCameraControl() でカーソルは表示状態のため、クリックしても非表示化・カメラ移動は起きない。
        if (m_UIcanvasCtrl != null && m_UIcanvasCtrl.IsCinematicInputBlocked)
        {
            ResetZoomSmoothing();
            StopCameraControlMoveSE();
            return;
        }

        // カジノ惑星の平場滞在中はホーム側カメラ入力を全面停止する（歩行カメラ側が入力を担当）
        if (m_UIcanvasCtrl != null && m_UIcanvasCtrl.IsCasinoPlazaModeActive)
        {
            ResetZoomSmoothing();
            StopCameraControlMoveSE();
            return;
        }

        if (m_UIcanvasCtrl != null && m_UIcanvasCtrl.onOverviewMode)
        {
            ResetZoomSmoothing();
            if (m_IsRadialMenuHoldActive)
            {
                StopCameraControlMoveSE();
                UpdateRadialMenuInput();
                SyncRadialMenuUiSelection();
                return;
            }

            HandleOverviewOrbitDrag();
            UpdateCameraControlSE(ReadOverviewGamepadLookInput(), 0f, 0f, m_IsOverviewDragging);
            return;
        }
        // 浮遊アニメーション
        // （お絵描きの描画中と、筐体のミニゲーム中は揺れを止めてカメラを固定する）
        //
        // ⚠️ このブロックは m_CameraControlEnabled も IsCameraControlBlockedByUi も見ていない。
        //    面の正面へカメラを寄せる機構（PaintableCanvas / HouseMiniGameHost）は
        //    子カメラの localPosition を 0 にしてリグ側で位置を決めるので、ここを止めないと
        //    次のフレームで振幅ぶん上書きされ、寄せたはずの画面が揺れ続ける。
        //    寄せ距離は 1m 未満なのに FloatAmplitude は 0.35（HomeCameraSetting.asset）ある。
        //    **カメラを固定する機構を足したら、必ずここの条件にも足すこと。**
        if (MainCamera != null
            && m_VisitHouseRoom == null
            && !PaintableCanvas.IsAnyPainting
            && !SpaceCasino.House.HouseMiniGameHost.IsAnyPlaying)
        {
            m_FloatTime += Time.deltaTime * m_FloatSpeed;
            float yOffset = Mathf.Sin(m_FloatTime) * m_FloatAmplitude;
            MainCamera.transform.localPosition = new Vector3(0f, yOffset, 0f);
        }

        if (m_IsRadialMenuHoldActive)
        {
            UpdateRadialMenuInput();
            SyncRadialMenuUiSelection();
        }

        // 入力でカメラ操作の有効/無効を切り替え
        // NPC 会話中は左クリックによるカメラ有効化を完全にブロックする
        // （会話開始フレームと同一フレームで EnableCameraControl が呼ばれる競合を防ぐ）
        if (m_UIcanvasCtrl != null && m_UIcanvasCtrl.IsCameraControlBlockedByUi)
        {
            ResetZoomSmoothing();
            StopCameraControlMoveSE();
            if (m_CameraControlEnabled)
                DisableCameraControlForGameplayUi(!m_UIcanvasCtrl.IsGamepadActive);
            return;
        }

        bool isNpcDialogueActive = m_UIcanvasCtrl != null && m_UIcanvasCtrl.IsNpcDialogueActive;

        if (!isNpcDialogueActive &&
            !PaintableCanvas.IsAnyPainting &&
            // 筐体のミニゲーム中も同じ理由でブロックする。ワールド空間のキャンバスは
            // 画面の外側（筐体の本体や部屋）を指すクリックが UI の上に乗らないため、
            // IsPointerOverGameObject では弾けず、コマンドを外した一発でカメラ操作が戻ってしまう。
            !SpaceCasino.House.HouseMiniGameHost.IsAnyPlaying &&
            WasCameraClickPressedThisFrame() && !m_CameraControlEnabled &&
            !m_IsRadialMenuHoldActive && !BuildModeActive
            && (m_UIcanvasCtrl == null || !m_UIcanvasCtrl.IsContextMenuVisible))
        {
            // UIの上でない場合のみカメラコントロールを有効化
            // お絵描きキャンバスの描画中は、描くための左クリックでカメラ操作が復帰しないようブロックする
            if (EventSystem.current == null || !EventSystem.current.IsPointerOverGameObject())
            {
                EnableCameraControl();
            }
        }

    }

    void LateUpdate()
    {
        if (m_VisitHouseRoom != null) { TickVisitHouseMovement(); return; }
        if (!TickActivityArea())
        {
            ResetZoomSmoothing();
            return;
        }
        if (m_UIcanvasCtrl != null && m_UIcanvasCtrl.onOverviewMode)
        {
            ResetZoomSmoothing();
            return;
        }
        // 惑星間移動アニメーション中はカメラ移動を停止する
        if (m_UIcanvasCtrl != null && m_UIcanvasCtrl.IsCinematicInputBlocked)
        {
            ResetZoomSmoothing();
            StopCameraControlMoveSE();
            return;
        }
        // カジノ惑星の平場滞在中はカメラ移動を停止する
        if (m_UIcanvasCtrl != null && m_UIcanvasCtrl.IsCasinoPlazaModeActive)
        {
            ResetZoomSmoothing();
            StopCameraControlMoveSE();
            return;
        }
        if (m_UIcanvasCtrl != null && m_UIcanvasCtrl.IsCameraControlBlockedByUi)
        {
            ResetZoomSmoothing();
            StopCameraControlMoveSE();
            return;
        }

        // 建築モード中も WASD 移動・ズームは有効にする
        if (BuildModeActive)
        {
            BuildModeCameraMove();
            return;
        }

        // カメラ操作が有効なときだけ移動処理を実行
        if (!m_CameraControlEnabled)
        {
            ResetZoomSmoothing();
            StopCameraControlMoveSE();
            return;
        }

        if (m_FirstPersonMode)
            FirstPersonCameraMove();
        else
            PlanetCameraMove();
    }

    void OnDisableCameraHoldStarted(InputAction.CallbackContext context)
    {
        if (IsKeyboardMouseDisableCameraControl(context))
        {
#if SPACECASINO_DEBUG
            if (SaveManager.Instance?.IsEndingPreviewPlaying == true) return;
#endif
            m_ShowCursorOnRelease = m_CameraControlEnabled;
            return;
        }
        TryBeginRadialMenu(false);
    }

    bool TryBeginRadialMenu(bool keyboardMouseInput)
    {
        if (m_IsRadialMenuHoldActive)
            return false;
        // 惑星間移動アニメーション中はラジアルメニューを開かせない
        if (m_UIcanvasCtrl != null && m_UIcanvasCtrl.IsCinematicInputBlocked)
            return false;
        // 平場滞在中はホーム側のラジアルメニューを開かせない（歩行カメラ側が担当する）
        if (m_UIcanvasCtrl != null && m_UIcanvasCtrl.IsCasinoPlazaModeActive)
            return false;
        if (m_UIcanvasCtrl != null && m_UIcanvasCtrl.IsCameraControlBlockedByUi)
            return false;

        if (m_UIcanvasCtrl == null || !m_UIcanvasCtrl.BeginRadialMenu(GetEffectiveRadialSliceCount()))
            return false;

        m_IsRadialMenuHoldActive = true;
        m_IsRadialMenuKeyboardMouseInput = keyboardMouseInput;
        m_RadialMouseStartedLocked = keyboardMouseInput && Cursor.lockState == CursorLockMode.Locked;
        m_RadialMouseStartPosition = keyboardMouseInput && Mouse.current != null
            ? Mouse.current.position.ReadValue()
            : Vector2.zero;
        m_RadialMouseAccumulatedDelta = Vector2.zero;
        m_RadialMouseDeltaReadFrame = m_RadialMouseStartedLocked ? Time.frameCount : -1;
        if (keyboardMouseInput)
            ApplyRadialMenuInput(Vector2.zero);
        else
            UpdateRadialMenuInput();
        SyncRadialMenuUiSelection();
        DisableCameraControl();
        return true;
    }

    void OnDisableCameraHoldCanceled(InputAction.CallbackContext context)
    {
        if (IsKeyboardMouseDisableCameraControl(context))
        {
#if SPACECASINO_DEBUG
            if (SaveManager.Instance?.IsEndingPreviewPlaying == true)
            {
                m_ShowCursorOnRelease = false;
                return;
            }
#endif
            if (m_ShowCursorOnRelease) DisableCameraControl();
            m_ShowCursorOnRelease = false;
            return;
        }
        if (m_IsRadialMenuKeyboardMouseInput)
            return;
        // 惑星間移動アニメーション中はカメラ操作を再有効化しない
        if (m_UIcanvasCtrl != null && m_UIcanvasCtrl.IsCinematicInputBlocked)
            return;
        // 平場滞在中はカメラ操作を再有効化しない
        if (m_UIcanvasCtrl != null && m_UIcanvasCtrl.IsCasinoPlazaModeActive)
            return;
        if (!m_IsRadialMenuHoldActive)
            return;

        CompleteRadialMenuHold();
    }

    void CompleteRadialMenuHold()
    {
        UpdateRadialMenuInput();
        SyncRadialMenuUiSelection();
        bool shouldExecuteRadialSelection = _radialSelectedSlice >= 0;
        m_IsRadialMenuHoldActive = false;
        m_IsRadialMenuKeyboardMouseInput = false;
        ResetRadialMenuInput();
        m_UIcanvasCtrl?.EndRadialMenu(shouldExecuteRadialSelection);
        if (m_UIcanvasCtrl != null && m_UIcanvasCtrl.IsCameraControlBlockedByUi)
        {
            DisableCameraControlForGameplayUi(!m_UIcanvasCtrl.IsGamepadActive);
            return;
        }

        if (m_UIcanvasCtrl != null && m_UIcanvasCtrl.onOverviewMode)
        {
            DisableCameraControl();
            return;
        }

        EnableCameraControl();
    }

    bool IsKeyboardMouseDisableCameraControl(InputAction.CallbackContext context)
    {
        return context.control?.device is Keyboard or Mouse;
    }

    void OnCancelCameraPressed(InputAction.CallbackContext context)
    {
#if SPACECASINO_DEBUG
        if (SaveManager.Instance?.IsEndingPreviewPlaying == true) return;
#endif
        if (m_IsRadialMenuHoldActive)
        {
            CancelRadialMenuHold();
            return;
        }

        if (m_CameraControlEnabled)
            DisableCameraControl();
    }

    void OnApplicationFocus(bool hasFocus)
    {
        if (!hasFocus)
            CancelRadialMenuHold();
    }

    /// <summary>
    /// カジノへ出発する直前にカメラ状態を StartSceneManager に保存する
    /// </summary>
    public void SaveDepartureCameraState()
    {
        var sm = StartSceneManager.Instance;
        if (sm == null) return;
        sm.SavedCameraPosition = transform.position;
        sm.SavedCameraCurrentRotation = m_CurrentRotation;
        sm.SavedCameraPitch = m_Pitch;
        sm.SavedCameraDistance = m_Distance;
    }

    /// <summary>
    /// 惑星間をカメラ飛行で移動し、到着後は対象惑星の球面カメラ操作へ切り替える。
    /// シーンロードを伴わない1シーン運用（カジノ惑星との往復）用。
    /// </summary>
    /// <param name="destinationPlanet">移動先の惑星</param>
    /// <param name="hoverHeight">到着時の惑星表面からのカメラ高さ</param>
    /// <param name="duration">フライト秒数</param>
    /// <param name="ease">フライトのイージング</param>
    public async UniTask TravelToPlanetAsync(PlanetCtrl destinationPlanet, float hoverHeight, float duration, Ease ease,
        Transform arrivalAnchor = null, Transform arrivalLookAt = null)
    {
        if (destinationPlanet == null || m_Target == null) return;

        // ズーム範囲補正の基準となる本星半径を初回に記録する
        if (m_BasePlanetRadius < 0f)
        {
            m_BasePlanetRadius = m_Target.TryGetComponent<PlanetCtrl>(out PlanetCtrl basePlanet)
                ? basePlanet.PlanetRadius
                : 0f;
        }

        StopOverviewOrbitDrag();
        DisableCameraControlForTravel();

        Transform destTransform = destinationPlanet.transform;
        Vector3 startPos = transform.position;

        // 到着アンカー（スポーン地点）があればその面へ、無ければ従来どおり出発惑星側の面へ降りる
        Vector3 arrivalDir = GetArrivalDirection(destTransform, arrivalAnchor);
        float arrivalDistance = destinationPlanet.PlanetRadius + Mathf.Max(1f, hoverHeight);
        Vector3 arrivalPos = destTransform.position + arrivalDir * arrivalDistance;
        Vector3 midPos = (startPos + arrivalPos) * 0.5f + Vector3.up * m_TravelArcHeight;

        Tween pathTw = transform
            .DOPath(new[] { startPos, midPos, arrivalPos }, duration, PathType.CatmullRom)
            .SetEase(ease);
        Tween rotTw = transform
            .DORotateQuaternion(Quaternion.LookRotation((destTransform.position - arrivalPos).normalized, Vector3.up), duration)
            .SetEase(ease);

        await UniTask.WhenAll(pathTw.ToUniTask(), rotTw.ToUniTask());

        // ターゲット切替とズーム範囲補正（惑星半径差分）を反映してから球面カメラ状態を再同期する
        m_Target = destTransform;
        m_PlanetDistanceOffset = Mathf.Max(0f, destinationPlanet.PlanetRadius - m_BasePlanetRadius);
        ResetCasinoGroundCache();
        InitializePlanetCameraState();
        ApplyArrivalAnchorOrientation(arrivalAnchor, arrivalDir, arrivalLookAt);
        UpdateCameraPosition();
        CameraManager.Instance?.UpdateDynamicLodBias(m_Distance - m_PlanetDistanceOffset);

        EnableCameraControl();
    }

    /// <summary>
    /// ワープ演出による惑星間移動（時空跳躍）。
    /// 加速 → （フラッシュが画面を覆っている間に）テレポート → 到着位置へ減速着地。
    /// オーバーレイ演出（UIcanvasCtrl側）と同一の秒数を渡して並走させる前提。
    /// 例外処理は呼び出し側（OnClickMovementDialogueButton）に委ねる（TravelToPlanetAsyncと同方針）。
    /// </summary>
    public async UniTask WarpToPlanetAsync(PlanetCtrl destinationPlanet, float hoverHeight,
        float accelDuration, float flashInDuration, float holdDuration, float decelDuration,
        Transform arrivalAnchor = null, Transform arrivalLookAt = null)
    {
        if (destinationPlanet == null || m_Target == null) return;

        // ズーム範囲補正の基準となる本星半径を初回に記録する（TravelToPlanetAsyncと同じ）
        if (m_BasePlanetRadius < 0f)
        {
            m_BasePlanetRadius = m_Target.TryGetComponent<PlanetCtrl>(out PlanetCtrl basePlanet)
                ? basePlanet.PlanetRadius
                : 0f;
        }

        StopOverviewOrbitDrag();
        DisableCameraControlForTravel();

        Transform destTransform = destinationPlanet.transform;

        // 到着アンカー（スポーン地点）があればその面へ、無ければ従来どおり出発惑星側の面へ降りる
        Vector3 arrivalDir = GetArrivalDirection(destTransform, arrivalAnchor);
        float arrivalDistance = destinationPlanet.PlanetRadius + Mathf.Max(1f, hoverHeight);
        Vector3 arrivalPos = destTransform.position + arrivalDir * arrivalDistance;

        // アンカー着地時は「地表を水平に見る」向きで降りる（惑星北極 = カジノ中央へ正対する）。
        // アンカーが無い場合は従来どおり惑星中心を見下ろす向き。
        Quaternion arrivalRot;
        if (TryResolveArrivalLook(arrivalLookAt, arrivalPos, arrivalDir, out Vector3 lookTangent, out float lookPitch))
            arrivalRot = Quaternion.LookRotation(Quaternion.AngleAxis(lookPitch,
                Vector3.Cross(lookTangent, arrivalDir).normalized) * lookTangent, arrivalDir);
        else if (arrivalAnchor != null && TryGetPoleTangent(destTransform, arrivalDir, out Vector3 poleTangent))
            arrivalRot = Quaternion.LookRotation(poleTangent, arrivalDir);
        else
            arrivalRot = Quaternion.LookRotation((destTransform.position - arrivalPos).normalized, Vector3.up);

        float baseFov = MainCamera != null ? MainCamera.fieldOfView : 60f;

        // 星流しパーティクルを再生開始
        if (m_WarpParticles != null) m_WarpParticles.Play();

        // 加速フェーズ: フラッシュが画面を覆いきるまで前方へ加速し、FOVを広げる
        float accelTotal = accelDuration + flashInDuration;
        Vector3 accelTargetPos = transform.position + transform.forward * m_WarpAccelDistance;
        Tween accelTw = transform.DOMove(accelTargetPos, accelTotal).SetEase(Ease.InQuart);
        Tween fovTw = MainCamera != null
            ? MainCamera.DOFieldOfView(baseFov + m_WarpFovKick, accelTotal).SetEase(Ease.InQuad)
            : null;

        await UniTask.WhenAll(
            accelTw.ToUniTask(),
            fovTw != null ? fovTw.ToUniTask() : UniTask.CompletedTask);

        // ---- ここでフラッシュが画面を覆っている（オーバーレイ側タイムラインと同期）----
        // 到着位置の手前（到着時の進行方向の後方）へ瞬間移動する
        Vector3 arrivalForward = arrivalRot * Vector3.forward;
        transform.position = arrivalPos - arrivalForward * m_WarpDecelDistance;
        transform.rotation = arrivalRot;

        // パーティクルは放出のみ停止し、残った粒子は自然消滅させる
        if (m_WarpParticles != null) m_WarpParticles.Stop(true, ParticleSystemStopBehavior.StopEmitting);

        // フラッシュ保持（この間に移動先惑星の描画が安定する）
        await UniTask.Delay((int)(holdDuration * 1000f), cancellationToken: this.GetCancellationTokenOnDestroy());

        // 減速フェーズ: 到着位置へ滑り込みながらFOVを戻す
        Tween decelTw = transform.DOMove(arrivalPos, decelDuration).SetEase(Ease.OutCubic);
        Tween fovBackTw = MainCamera != null
            ? MainCamera.DOFieldOfView(baseFov, decelDuration).SetEase(Ease.OutQuad)
            : null;

        await UniTask.WhenAll(
            decelTw.ToUniTask(),
            fovBackTw != null ? fovBackTw.ToUniTask() : UniTask.CompletedTask);

        // Tween誤差対策としてFOVを厳密に元へ戻す
        if (MainCamera != null) MainCamera.fieldOfView = baseFov;

        // ターゲット切替とズーム範囲補正（TravelToPlanetAsyncと同じ後処理）
        m_Target = destTransform;
        m_PlanetDistanceOffset = Mathf.Max(0f, destinationPlanet.PlanetRadius - m_BasePlanetRadius);
        ResetCasinoGroundCache();
        InitializePlanetCameraState();
        ApplyArrivalAnchorOrientation(arrivalAnchor, arrivalDir, arrivalLookAt);
        UpdateCameraPosition();
        CameraManager.Instance?.UpdateDynamicLodBias(m_Distance - m_PlanetDistanceOffset);

        EnableCameraControl();
    }

    /// <summary>
    /// 到着面の法線方向を求める。到着アンカー（スポーン地点）があればその方向、無ければ出発惑星側の面。
    /// </summary>
    Vector3 GetArrivalDirection(Transform destTransform, Transform arrivalAnchor)
    {
        Vector3 arrivalDir = Vector3.zero;

        if (arrivalAnchor != null)
            arrivalDir = (arrivalAnchor.position - destTransform.position).normalized;

        // アンカー未設定、または惑星中心と重なっている場合は従来の算出へフォールバックする
        if (arrivalDir == Vector3.zero && m_Target != null)
            arrivalDir = (m_Target.position - destTransform.position).normalized;

        if (arrivalDir == Vector3.zero) arrivalDir = Vector3.up;
        return arrivalDir;
    }

    /// <summary>
    /// 到着面から見て「惑星の北極（＝カジノ中央）へ向かう接線方向」を求める。
    /// 極の真上（外積が退化する位置）では false を返す。
    /// </summary>
    bool TryGetPoleTangent(Transform planetTransform, Vector3 surfaceNormal, out Vector3 poleTangent)
    {
        Vector3 poleAxis = planetTransform != null ? planetTransform.up : Vector3.up;
        poleTangent = Vector3.ProjectOnPlane(poleAxis, surfaceNormal.normalized);
        if (poleTangent.sqrMagnitude < 1e-6f)
        {
            poleTangent = Vector3.zero;
            return false;
        }

        poleTangent.Normalize();
        return true;
    }

    /// <summary>
    /// 到着アンカーが指定されている場合に、球面カメラの姿勢を「地表を水平に見て、
    /// 惑星北極（カジノ中央）へ正対する」状態へ確定させる。
    /// InitializePlanetCameraState の後に呼ぶこと（あちらは transform から再導出するため、
    /// ワープ着地時の見下ろし姿勢がそのままピッチに入ってしまう）。
    /// </summary>
    void ApplyArrivalAnchorOrientation(Transform arrivalAnchor, Vector3 arrivalDir, Transform arrivalLookAt = null)
    {
        float lookRadius = m_Distance;
        // 到着演出の高度ではなく、既存の接地追従が落ち着く目線から向きを求める。
        // 距離・浮遊・接地キャッシュ自体は変更しない。
        if (arrivalLookAt != null && m_Target != null &&
            ProbeCasinoGround(arrivalDir, out float groundRadius, out _) == CasinoGroundProbeResult.Found)
            lookRadius = groundRadius + m_CasinoPlanetGroundClearance;
        if (m_Target != null && TryResolveArrivalLook(arrivalLookAt,
            m_Target.position + arrivalDir.normalized * lookRadius, arrivalDir, out Vector3 tangent, out float pitch))
        {
            // Transformだけを向けると次フレームに戻るため、球面操作の基準とピッチへ反映する。
            m_CurrentRotation = Quaternion.LookRotation(arrivalDir.normalized, tangent);
            m_Pitch = pitch;
            return;
        }
        if (arrivalAnchor == null || m_Target == null) return;
        if (!TryGetPoleTangent(m_Target, arrivalDir, out Vector3 poleTangent)) return;

        // m_CurrentRotation は forward が球面法線、up が視線の基準方向（UpdateCameraPosition 参照）
        m_CurrentRotation = Quaternion.LookRotation(arrivalDir.normalized, poleTangent);
        m_Pitch = 0f;
    }

    bool TryResolveArrivalLook(Transform lookAt, Vector3 cameraPosition, Vector3 surfaceNormal,
        out Vector3 tangent, out float pitch)
    {
        tangent = Vector3.zero;
        pitch = 0f;
        if (lookAt == null || surfaceNormal.sqrMagnitude < 1e-6f) return false;
        Vector3 direction = lookAt.position - cameraPosition;
        if (direction.sqrMagnitude < 1e-6f) return false;
        surfaceNormal.Normalize();
        direction.Normalize();
        tangent = Vector3.ProjectOnPlane(direction, surfaceNormal);
        if (tangent.sqrMagnitude < 1e-6f) return false;
        tangent.Normalize();
        pitch = Mathf.Clamp(Mathf.Asin(Mathf.Clamp(Vector3.Dot(direction, surfaceNormal), -1f, 1f)) *
            Mathf.Rad2Deg, m_MinPitch, m_MaxPitch);
        return true;
    }

    async void GameStartScene()
    {
        await UniTask.WaitUntil(() => StartSceneManager.Instance != null);
        await UniTask.WaitUntil(() => CameraManager.Instance != null);

        // カジノから戻った場合は出発時のカメラ状態を復元してタイトル演出・周回をスキップ
        if (StartSceneManager.Instance.ReturnedFromCasino)
        {
            var sm = StartSceneManager.Instance;
            m_CurrentRotation = sm.SavedCameraCurrentRotation;
            m_Pitch = sm.SavedCameraPitch;
            m_Distance = sm.SavedCameraDistance;
            ResetZoomSmoothing();
            UpdateCameraPosition();
            CameraManager.Instance.UpdateDynamicLodBias(m_Distance);

            CameraManager.Instance.UICanvasCtrl.SetSaveCameraPos();
            CameraManager.Instance.UICanvasCtrl.onOverviewMode = false;
            // フラグのリセットと HomeSceneParent 表示は SetInit() 側で行う
            return;
        }

        CameraManager.Instance.UICanvasCtrl.SetSaveCameraPos();
        CameraManager.Instance.UICanvasCtrl.onOverviewMode = true;
        DisableCameraControl();
        this.transform.position = new Vector3(-25.6f, 22.7f, -43.7f);
        this.transform.eulerAngles = Vector3.zero;

        CameraManager.Instance.UICanvasCtrl.HomeSceneParent.gameObject.SetActive(false);
        CameraManager.Instance.UICanvasCtrl.StartScene.StartSceneParent.gameObject.SetActive(true);

        StartOrbitAsync().Forget();
    }

    void StartSetUp()
    {
        if (m_Target == null)
        {
            Debug.LogWarning("ターゲットが設定されていません");
            return;
        }
        // デフォルトではマウスカーソルを表示し、カメラ操作は無効にする
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;

        if (m_FirstPersonMode)
        {
            // 一人称モードの初期化
            Vector3 eulerAngles = transform.eulerAngles;
            m_Yaw = eulerAngles.y;
            m_Pitch = eulerAngles.x;
            if (m_Pitch > 180f) m_Pitch -= 360f;
        }
        else
        {
            // 三人称モードの初期化
            Vector3 directionToCamera = (transform.position - m_Target.position).normalized;
            m_CurrentRotation = Quaternion.LookRotation(directionToCamera);
            UpdateCameraPosition();
        }

        var mgr = CameraManager.Instance;
        if (mgr != null)
        {
            ApplySettings(mgr);
            mgr.OnSettingsChanged += OnCameraSettingsChanged;
        }
    }

    void OnCameraSettingsChanged()
    {
        var mgr = CameraManager.Instance;
        if (mgr != null) ApplySettings(mgr);
    }

    void EnableCameraControl()
    {
        ResetZoomSmoothing();
        m_CameraControlEnabled = true;
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
    }

    public void EnableCameraControlForGameplay()
    {
        m_IsOverviewDragging = false;
        EnableCameraControl();
    }

    public void BeginExistingObjectMovePlacement(bool useGamepad)
    {
        m_IsExistingObjectMovePlacementActive = true;
        ApplyExistingObjectMoveCameraMode(useGamepad);
    }

    public void EndExistingObjectMovePlacement()
    {
        if (!m_IsExistingObjectMovePlacementActive)
            return;

        m_IsExistingObjectMovePlacementActive = false;
        EnableCameraControlForGameplay();
    }

    void ApplyExistingObjectMoveCameraMode(bool useGamepad)
    {
        if (m_CameraControlEnabled != useGamepad)
        {
            m_CurrentVelocity = Vector2.zero;
            ResetZoomSmoothing();
        }

        m_CameraControlEnabled = useGamepad;
        Cursor.lockState = useGamepad ? CursorLockMode.Locked : CursorLockMode.None;
        Cursor.visible = !useGamepad;
    }

    void DisableCameraControl()
    {
        ResetZoomSmoothing();
        StopCameraControlMoveSE();
        m_CameraControlEnabled = false;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
        // 操作停止時は慣性をリセット
        m_CurrentVelocity = Vector2.zero;
    }

    /// <summary>
    /// 惑星間フライト中のカメラ制御無効化。カメラ操作は無効化しつつ、カーソルは非表示のままにする。
    /// フライト中は Update() が IsMovingToPlanet で早期 return するためカメラは動かない。
    /// 入力ポーリングによる Cursor.visible=true 復帰を防ぐため lockState=Locked も設定する。
    /// </summary>
    void DisableCameraControlForTravel()
    {
        DisableCameraControl();
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
    }

    /// <summary>
    /// 緑化カットシーンがカメラを乗っ取る前に呼ぶ。
    /// 軌道ドラッグを止め、カメラ操作を切り、カーソルを隠す。
    /// 軌道の内部状態（m_CurrentRotation / m_Pitch / m_Distance）は変更しないため、
    /// EndGrowthCutsceneCamera を呼べば元の視点へ戻る。
    /// </summary>
    public void BeginGrowthCutsceneCamera()
    {
        StopOverviewOrbitDrag();
        DisableCameraControlForTravel();
    }

    /// <summary>
    /// 緑化カットシーンの終了時に呼ぶ。軌道由来の位置へ復帰させ、カメラ操作を戻す。
    /// </summary>
    public void EndGrowthCutsceneCamera()
    {
        UpdateCameraPosition();
        CameraManager.Instance?.UpdateDynamicLodBias(m_Distance - m_PlanetDistanceOffset);
        EnableCameraControl();
    }

    /// <summary>
    /// タイトルからホーム惑星へ降り立つ演出（2段構成）。
    ///   第1段：高度を保ったまま着地点の真上へ回り込む
    ///   第2段：方位を固定してまっすぐ降りる
    ///
    /// ⚠️ transform を直接トゥイーンしてはならない。
    ///    球面カメラの位置は UpdateCameraPosition() が
    ///    「惑星中心 + 法線 × m_Distance」で毎回作り直すため、transform だけ動かすと
    ///    演出の終わりに距離がクランプし直されてカメラが瞬間移動する。
    ///    内部状態そのものを補間すれば、最終フレームがそのままゲーム中の状態になる。
    /// </summary>
    public async UniTask DescendFromTitleAsync(CancellationToken cancellationToken)
    {
        if (m_Target == null) return;

        StopOverviewOrbitDrag();
        DisableCameraControlForTravel();
        m_IsLandingDescent = true;

        Camera mainCamera = MainCamera;
        float baseFov = mainCamera != null ? mainCamera.fieldOfView : 60f;
        bool thrusterStarted = false;
        AudioSource thrusterSe = null;

        try
        {
            // --- 始点：いま周回しているカメラの状態から求める ---
            Vector3 startDirection = (transform.position - m_Target.position).normalized;
            if (startDirection.sqrMagnitude < 1e-6f) startDirection = Vector3.up;
            float startDistance = Vector3.Distance(transform.position, m_Target.position);
            float startPitch = m_Pitch;

            // ⚠️ 周回カメラは LookRotation(進行方向) × Euler(m_OrbitCameraRotationOffset) という
            //    独自の向きを transform へ直接書いている。球面カメラの向きへいきなり差し替えると
            //    1フレームで 82.6° 飛ぶ（実測）。実際の向きをここで捕まえ、第1段の前半でブレンドする。
            Quaternion startRotation = transform.rotation;

            // --- 終点：方位は従来の着地点から、距離と見下ろし角は実行時に求める ---
            // ⚠️ InitialPlanetPlayerPos をそのまま座標として使ってはならない。
            //    あれは旧半径30m時代の値で、半径45m＝現在の惑星（地表50〜56m）の内部にある。
            //    方位（向き）だけを引き継ぎ、距離はカメラ設定の既定値を使う。
            Vector3 endDirection = ResolveLandingDirection(startDirection);
            float endDistance = ResolveLandingDistance();
            float endPitch = ResolveLandingPitch();

            // ================= 第1段：高度を保ったまま着地点の真上へ回り込む =================
            float approachDuration = Mathf.Max(0.01f, m_LandingApproachDuration);
            float elapsed = 0f;

            while (elapsed < approachDuration)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
                // ⚠️ Time.deltaTime をそのまま足してはならない。
                //    500ms 級のフレーム落ちが1回でも起きると、その1フレームで演出が一気に進み、
                //    カメラが 22m ワープする（実測）。1フレームの進行量に上限を設ける。
                elapsed = Mathf.Min(approachDuration, elapsed + LandingStep());

                float linear = elapsed / approachDuration;
                float t = EvaluateLandingCurve(m_LandingApproachCurve, linear);

                // 方位だけを動かし、高度は保つ
                Vector3 direction = Vector3.Slerp(startDirection, endDirection, t).normalized;
                m_CurrentRotation = Quaternion.LookRotation(direction);
                m_Distance = startDistance;
                m_Pitch = Mathf.Lerp(startPitch, endPitch, t);
                UpdateCameraPosition();

                // 周回の向き → 球面カメラの向きへブレンドする（前半で完了させる）
                float blend = m_LandingRotationBlend <= 0f
                    ? 1f
                    : Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(linear / m_LandingRotationBlend));
                transform.rotation = Quaternion.Slerp(startRotation, transform.rotation, blend);

                // 回り込みは横移動。既存の移動強度の仕組みで機体を進行方向へ傾ける
                PlayerDroneSignals.SetMoveIntensity(m_LandingDroneLean);

                // 後半でスラスターを点火する。
                // ⚠️ PlayerDroneFirstPersonView.EvaluateVisible は
                //    IsThrusterActive を最優先で見るため、点火した時点で
                //    onOverviewMode が true のままでも手が表示される。これを登場の合図に使う。
                if (linear >= m_LandingHandEntryStart)
                {
                    if (!thrusterStarted)
                    {
                        thrusterStarted = true;
                        PlayerDroneSignals.SetThruster(true);

                        // 降下中のスラスター音。ループ再生し、接地でフェードアウトする。
                        // ⚠️ SeEntry にループ設定は無いので、返ってきた AudioSource へ直接 loop を立てる。
                        //    プールの使い回しで loop が立ちっぱなしにならないよう、停止時に必ず false へ戻す。
                        thrusterSe = AudioManager.Instance?.PlaySE(
                            SeType.HomePlanetLandingThruster, ignoreLimit: true);
                        if (thrusterSe != null) thrusterSe.loop = true;
                    }

                    float entry = Mathf.InverseLerp(m_LandingHandEntryStart, 1f, linear);
                    ApplyDroneHandEntry(Mathf.SmoothStep(0f, 1f, entry));
                }
                else
                {
                    ApplyDroneHandEntry(0f);
                }

                CameraManager.Instance?.UpdateDynamicLodBias(m_Distance - m_PlanetDistanceOffset);
            }

            // 回り込み完了。向きを完全に球面カメラ基準へ揃え、手も定位置へ
            m_CurrentRotation = Quaternion.LookRotation(endDirection);
            m_Distance = startDistance;
            m_Pitch = endPitch;
            UpdateCameraPosition();
            ApplyDroneHandEntry(1f);

            // ⚠️ ここで概観モードを降ろす。
            //    第2段の終わりでスラスターを消すため、その前に onOverviewMode を false に
            //    しておかないと EvaluateVisible が false になって手が消える。
            CameraManager.Instance?.UICanvasCtrl?.OnLandingDescentPhaseStarted();

            // ================= 第2段：方位を固定してまっすぐ降りる =================
            float descentDuration = Mathf.Max(0.01f, m_LandingDescentDuration);
            elapsed = 0f;
            bool dustSpawned = false;

            while (elapsed < descentDuration)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
                elapsed = Mathf.Min(descentDuration, elapsed + LandingStep());

                float linear = elapsed / descentDuration;
                float t = EvaluateLandingCurve(m_LandingDescentCurve, linear);

                // 方位は固定。高度だけを単調に下げるので着地点が画面中心に留まる
                m_CurrentRotation = Quaternion.LookRotation(endDirection);
                m_Distance = Mathf.Lerp(startDistance, endDistance, t);
                m_Pitch = endPitch;
                UpdateCameraPosition();

                // 降下中だけ画角を少し広げて戻す（速度感を出す）
                if (mainCamera != null && m_LandingFovPunch > 0f)
                {
                    mainCamera.fieldOfView = baseFov + m_LandingFovPunch * Mathf.Sin(Mathf.PI * linear);
                }

                // 接地へ向けて機体を水平へ戻す
                PlayerDroneSignals.SetMoveIntensity(m_LandingDroneLean * (1f - linear));

                // 微振動の開始と同時に、着地点へ砂煙を出す（1回だけ）
                if (!dustSpawned && linear > m_LandingShakeStart)
                {
                    dustSpawned = true;
                    SpawnLandingDust();
                }

                // 接地直前の微振動。終了時にはゼロへ収束させる
                if (m_LandingShakeAmplitude > 0f && linear > m_LandingShakeStart)
                {
                    float shakeT = Mathf.InverseLerp(m_LandingShakeStart, 1f, linear);
                    float decay = 1f - shakeT;
                    float phase = elapsed * m_LandingShakeFrequency;
                    Vector3 right = m_CurrentRotation * Vector3.right;
                    Vector3 up = m_CurrentRotation * Vector3.up;
                    transform.position +=
                        (right * Mathf.Sin(phase) + up * Mathf.Sin(phase * 1.37f))
                        * (m_LandingShakeAmplitude * decay);
                }

                CameraManager.Instance?.UpdateDynamicLodBias(m_Distance - m_PlanetDistanceOffset);
            }

            // 最終状態を厳密に置き直す（微振動の残りを消し、状態と transform を一致させる）
            m_CurrentRotation = Quaternion.LookRotation(endDirection);
            m_Distance = endDistance;
            m_Pitch = endPitch;
            UpdateCameraPosition();

            // 接地音
            AudioManager.Instance?.PlaySE(SeType.HomePlanetLandingTouchdown, ignoreLimit: true);
        }
        catch (System.OperationCanceledException)
        {
            // シーン破棄によるキャンセルは正常終了として扱う
        }
        finally
        {
            ResetZoomSmoothing();
            if (mainCamera != null) mainCamera.fieldOfView = baseFov;
            ApplyDroneHandEntry(1f);
            PlayerDroneSignals.SetMoveIntensity(0f);
            if (thrusterStarted) PlayerDroneSignals.SetThruster(false);
            StopLandingThrusterSeAsync(thrusterSe, m_LandingThrusterFadeOutSeconds).Forget();
            m_IsLandingDescent = false;
            CameraManager.Instance?.UpdateDynamicLodBias(m_Distance - m_PlanetDistanceOffset);
        }
    }

    /// <summary>
    /// ホーム惑星からタイトルの周回軌道へ戻る上昇演出（2段構成）。<see cref="DescendFromTitleAsync"/> の対。
    ///   第1段：方位を保ったまま周回軌道の半径まで上がる
    ///   第2段：半径を保ったまま周回円の上の点へ回り込み、後半で周回カメラの向きへブレンドする
    ///
    /// ⚠️ transform を直接トゥイーンしてはならない（降下と同じ理由）。
    ///    球面カメラの位置は UpdateCameraPosition() が「惑星中心 + 法線 × m_Distance」で作り直す。
    /// ⚠️ 終点は必ず「周回円の上の点」にすること。
    ///    StartOrbitAsync は XZ 半径に m_OrbitRadius、高さに m_TitleOrbitHeight を使うため、
    ///    そこからずれた位置で RestartOrbit すると最初のフレームでカメラが半径方向へ飛ぶ。
    /// </summary>
    public async UniTask AscendToTitleAsync(CancellationToken cancellationToken)
    {
        if (m_Target == null) return;

        StopOverviewOrbitDrag();
        DisableCameraControlForTravel();
        // 演出中に Update がカメラ状態へ触れないよう、降下と同じゲートを使う
        m_IsLandingDescent = true;

        Camera mainCamera = MainCamera;
        float baseFov = mainCamera != null ? mainCamera.fieldOfView : 60f;
        AudioSource thrusterSe = null;

        try
        {
            // --- 始点：いまのカメラ状態から求める ---
            Vector3 startDirection = (transform.position - m_Target.position).normalized;
            if (startDirection.sqrMagnitude < 1e-6f) startDirection = Vector3.up;
            float startDistance = Vector3.Distance(transform.position, m_Target.position);
            float startPitch = m_Pitch;

            // --- 終点：周回円の上で、いまの経度にいちばん近い点 ---
            Vector3 orbitPoint = ResolveTitleOrbitPoint(startDirection);
            Vector3 endDirection = (orbitPoint - m_Target.position).normalized;
            float endDistance = Vector3.Distance(orbitPoint, m_Target.position);
            Quaternion orbitRotation = ResolveTitleOrbitRotation(orbitPoint);
            float endPitch = Mathf.Clamp(m_AscentPitch, m_MinPitch, m_MaxPitch);

            // 離陸の合図としてスラスターを点火する。
            // ⚠️ PlayerDroneFirstPersonView.EvaluateVisible は IsThrusterActive を最優先で見るため、
            //    呼び出し側が onOverviewMode を既に true にしていてもドローンの手は出たままになる。
            PlayerDroneSignals.SetThruster(true);
            thrusterSe = AudioManager.Instance?.PlaySE(
                SeType.HomePlanetLandingThruster, ignoreLimit: true);
            if (thrusterSe != null) thrusterSe.loop = true;

            // ================= 第1段：方位を保ったまま上がる =================
            float climbDuration = Mathf.Max(0.01f, m_AscentClimbDuration);
            float elapsed = 0f;

            while (elapsed < climbDuration)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
                // ⚠️ Time.deltaTime をそのまま足してはならない（降下と同じ理由）。
                elapsed = Mathf.Min(climbDuration, elapsed + LandingStep());

                float linear = elapsed / climbDuration;
                float t = EvaluateLandingCurve(m_AscentClimbCurve, linear);

                m_CurrentRotation = Quaternion.LookRotation(startDirection);
                m_Distance = Mathf.Lerp(startDistance, endDistance, t);
                m_Pitch = Mathf.Lerp(startPitch, endPitch, t);
                UpdateCameraPosition();

                if (mainCamera != null && m_AscentFovPunch > 0f)
                {
                    mainCamera.fieldOfView = baseFov + m_AscentFovPunch * Mathf.Sin(Mathf.PI * linear);
                }

                // 上昇は縦移動。機体は傾けない
                PlayerDroneSignals.SetMoveIntensity(0f);
                ApplyDroneHandEntry(1f);

                CameraManager.Instance?.UpdateDynamicLodBias(m_Distance - m_PlanetDistanceOffset);
            }

            m_CurrentRotation = Quaternion.LookRotation(startDirection);
            m_Distance = endDistance;
            m_Pitch = endPitch;
            UpdateCameraPosition();

            // ================= 第2段：半径を保って周回円の上へ回り込む =================
            float swingDuration = Mathf.Max(0.01f, m_AscentSwingDuration);
            elapsed = 0f;

            while (elapsed < swingDuration)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
                elapsed = Mathf.Min(swingDuration, elapsed + LandingStep());

                float linear = elapsed / swingDuration;
                float t = EvaluateLandingCurve(m_AscentSwingCurve, linear);

                Vector3 direction = Vector3.Slerp(startDirection, endDirection, t).normalized;
                m_CurrentRotation = Quaternion.LookRotation(direction);
                m_Distance = endDistance;
                m_Pitch = endPitch;
                UpdateCameraPosition();

                // 球面カメラの向き → 周回カメラの向きへブレンドする（後半で完了させる）。
                // ⚠️ 周回カメラは LookRotation(進行方向) × Euler(m_OrbitCameraRotationOffset) という
                //    球面カメラとは別系統の向きを持つ。ここで繋がないと RestartOrbit の
                //    最初のフレームで向きが飛ぶ（降下側の実測で 82.6°）。
                float blend = Mathf.SmoothStep(0f, 1f,
                    Mathf.InverseLerp(m_AscentRotationBlendStart, 1f, linear));
                transform.rotation = Quaternion.Slerp(transform.rotation, orbitRotation, blend);

                // ドローンの手を引っ込める（finally でスラスターを消すまでに引っ込め切る）
                float exit = Mathf.InverseLerp(m_AscentHandExitStart, 1f, linear);
                ApplyDroneHandEntry(1f - Mathf.SmoothStep(0f, 1f, exit));

                // 回り込みは横移動。機体を進行方向へ傾ける
                PlayerDroneSignals.SetMoveIntensity(m_LandingDroneLean * t);

                CameraManager.Instance?.UpdateDynamicLodBias(m_Distance - m_PlanetDistanceOffset);
            }

            // 最終状態を厳密に置き直す。
            // 周回はこの位置から開始角度を逆算するため、円の上へ正確に乗せてから抜けること。
            m_CurrentRotation = Quaternion.LookRotation(endDirection);
            m_Distance = endDistance;
            m_Pitch = endPitch;
            UpdateCameraPosition();
            transform.position = orbitPoint;
            transform.rotation = orbitRotation;
        }
        catch (System.OperationCanceledException)
        {
            // シーン破棄によるキャンセルは正常終了として扱う
        }
        finally
        {
            ResetZoomSmoothing();
            if (mainCamera != null) mainCamera.fieldOfView = baseFov;
            ApplyDroneHandEntry(0f);
            PlayerDroneSignals.SetMoveIntensity(0f);
            PlayerDroneSignals.SetThruster(false);
            StopLandingThrusterSeAsync(thrusterSe, m_LandingThrusterFadeOutSeconds).Forget();
            m_IsLandingDescent = false;
            CameraManager.Instance?.UpdateDynamicLodBias(m_Distance - m_PlanetDistanceOffset);
        }
    }

    /// <summary>
    /// タイトル周回円の上で、指定方向にいちばん近い点（＝同じ経度の点）をワールド座標で返す。
    /// 周回円は「XZ 半径 m_OrbitRadius・惑星中心から高さ m_TitleOrbitHeight」の円。
    /// いちばん近い点を終点にすることで、上昇の回り込みが緯度方向のわずかな振りだけで済む。
    /// </summary>
    Vector3 ResolveTitleOrbitPoint(Vector3 currentDirection)
    {
        Vector2 xz = new Vector2(currentDirection.x, currentDirection.z);
        if (xz.sqrMagnitude < 1e-6f) xz = new Vector2(1f, 0f);
        xz.Normalize();

        float radius = m_OrbitRadius > 0f
            ? m_OrbitRadius
            : new Vector2(transform.position.x - m_Target.position.x,
                          transform.position.z - m_Target.position.z).magnitude;

        return m_Target.position + new Vector3(xz.x * radius, m_TitleOrbitHeight, xz.y * radius);
    }

    /// <summary>
    /// 周回円上の指定点において、周回カメラが取る向きを返す。
    /// StartOrbitAsync がループ内で作っている式と同じものを使うこと（別式にすると復帰時に向きが飛ぶ）。
    /// </summary>
    Quaternion ResolveTitleOrbitRotation(Vector3 orbitPoint)
    {
        Vector3 local = orbitPoint - m_Target.position;
        float currentAngle = Mathf.Atan2(local.z, local.x) * Mathf.Rad2Deg;
        float nextAngle = currentAngle + (m_OrbitClockwise ? 1f : -1f);
        float nextRadians = nextAngle * Mathf.Deg2Rad;

        float radius = new Vector2(local.x, local.z).magnitude;
        Vector3 nextPosition = m_Target.position + new Vector3(
            Mathf.Cos(nextRadians) * radius, local.y, Mathf.Sin(nextRadians) * radius);

        Vector3 travelDirection = (nextPosition - orbitPoint).normalized;
        if (travelDirection.sqrMagnitude < 1e-6f) return transform.rotation;

        Quaternion baseRotation = Quaternion.LookRotation(travelDirection, Vector3.up);
        Quaternion offsetRotation = Quaternion.Euler(m_OrbitCameraRotationOffset);
        return baseRotation * offsetRotation;
    }

    /// <summary>
    /// 着地演出のカーブを評価する。
    /// ⚠️ 既存シーンのインスタンスで AnimationCurve がキー0本（空カーブ）として
    ///    読まれた場合、Evaluate は常に 0 を返して演出がまったく進まなくなる。
    ///    空なら SmoothStep へフォールバックする。
    /// </summary>
    static float EvaluateLandingCurve(AnimationCurve curve, float linear)
    {
        if (curve == null || curve.length < 2) return Mathf.SmoothStep(0f, 1f, linear);
        return curve.Evaluate(linear);
    }

    /// <summary>
    /// スラスターSEをフェードアウトさせ、停止する直前に loop を降ろす。
    ///
    /// ⚠️ loop を立てたまま返すと、SEプールを使い回した別の効果音が鳴り続けてしまう。
    /// ⚠️ 「停止してから降ろす」にしてはならない。
    ///    FadeOutAndStopSE はフェードの最後に Stop() を呼び、GetPooledSeSource は
    ///    !isPlaying のソースを拾うため、停止から loop 解除までの隙間に別のSEへ
    ///    そのソースが渡ると、そちらが無限ループしてしまう。
    ///    フェードが終わる少し前に降ろせば、鳴り方を変えずにこの隙間を無くせる。
    /// </summary>
    static async UniTaskVoid StopLandingThrusterSeAsync(AudioSource source, float fadeSeconds)
    {
        if (source == null) return;

        float fade = Mathf.Max(0f, fadeSeconds);
        AudioManager.Instance?.FadeOutAndStopSE(source, fade);

        // Stop() が呼ばれる前に降ろしたいので、フェード時間より僅かに短く待つ
        float waitSeconds = Mathf.Max(0f, fade - 0.05f);
        if (waitSeconds > 0f)
        {
            try
            {
                await UniTask.Delay(
                    System.TimeSpan.FromSeconds(waitSeconds), ignoreTimeScale: true);
            }
            catch (System.OperationCanceledException)
            {
                // 破棄によるキャンセルは正常終了として扱う
            }
        }

        if (source != null) source.loop = false;
    }

    /// <summary>
    /// 着地演出の1フレームぶんの進行量（秒）。
    /// フレーム落ちしても演出が飛ばないよう上限で頭打ちにする。
    /// 頭打ちにした分だけ演出は実時間より長くなるが、カメラのワープよりはるかに目立たない。
    /// </summary>
    float LandingStep()
    {
        float limit = m_LandingMaxStepSeconds > 0f ? m_LandingMaxStepSeconds : float.MaxValue;
        return Mathf.Min(Time.deltaTime, limit);
    }

    /// <summary>
    /// 着地点の地表へ砂煙を出す。
    /// プレハブ未設定・地表が取れない場合は何もしない。
    ///
    /// ⚠️ カメラの真下にそのまま出してはならない。
    ///    着地時のピッチは -50.4°（地平線寄り）なので、真下はスクリーン座標 Y=-254 と
    ///    画面の下へ完全にはみ出す（実測）。視線方向へ少し送り出して画面内に収める。
    /// </summary>
    void SpawnLandingDust()
    {
        if (m_LandingDustPrefab == null || m_Target == null) return;

        // カメラから惑星中心へ向けてレイを飛ばし、地表を実測する。
        // ⚠️ レイヤーマスクは惑星のレイヤーだけに絞る。全レイヤーだと建築物や草に当たり、
        //    砂煙が地表ではなく設置物の上に出てしまう。
        Vector3 origin = transform.position;
        Vector3 down = (m_Target.position - origin).normalized;
        int planetLayerMask = 1 << m_Target.gameObject.layer;
        float rayLength = Vector3.Distance(origin, m_Target.position);

        // 視線方向へ球面に沿って送り出す（画面内に入れるため）
        if (Mathf.Abs(m_LandingDustForwardOffset) > 0.01f)
        {
            Vector3 up = -down;
            Vector3 tangent = Vector3.ProjectOnPlane(transform.forward, up);
            if (tangent.sqrMagnitude > 1e-6f)
            {
                tangent.Normalize();
                float surfaceRadius = Mathf.Max(1f, rayLength);
                float angle = m_LandingDustForwardOffset / surfaceRadius * Mathf.Rad2Deg;
                Vector3 axis = Vector3.Cross(up, tangent);
                if (axis.sqrMagnitude > 1e-6f)
                {
                    Vector3 shifted = Quaternion.AngleAxis(angle, axis.normalized) * up;
                    origin = m_Target.position + shifted * surfaceRadius;
                    down = -shifted;
                    rayLength = surfaceRadius;
                }
            }
        }

        if (!Physics.Raycast(origin, down, out RaycastHit hit, rayLength,
                planetLayerMask, QueryTriggerInteraction.Ignore))
        {
            return;
        }

        Vector3 surfaceNormal = hit.normal.sqrMagnitude > 1e-6f ? hit.normal.normalized : -down;
        GameObject dust = Instantiate(
            m_LandingDustPrefab,
            hit.point + surfaceNormal * Mathf.Max(0f, m_LandingDustSurfaceOffset),
            Quaternion.FromToRotation(Vector3.up, surfaceNormal),
            m_Target);

        dust.transform.localScale = Vector3.one * Mathf.Max(0.01f, m_LandingDustScale);
        Destroy(dust, Mathf.Max(0.1f, m_LandingDustLifetimeSeconds));
    }

    /// <summary>ドローンの手のせり上がり進捗を反映する（1人称ビューが無ければ何もしない）。</summary>
    static void ApplyDroneHandEntry(float progress01)
    {
        PlayerDroneFirstPersonView.Instance?.SetLandingEntryProgress(progress01);
    }

    /// <summary>
    /// 着地する方位を求める。StartSceneManager の着地点は「向き」としてのみ使う。
    /// 取得できないときは現在の方位をそのまま使う。
    /// </summary>
    Vector3 ResolveLandingDirection(Vector3 fallbackDirection)
    {
        StartSceneManager manager = StartSceneManager.Instance;
        if (manager == null) return fallbackDirection;

        Vector3 direction = manager.InitialPlanetPlayerPos;
        if (direction.sqrMagnitude < 1e-6f) return fallbackDirection;
        return direction.normalized;
    }

    /// <summary>
    /// 着地したときの惑星中心からの距離を求める。
    /// 着地専用の設定距離を使い、ズームの可動域と「地表からの最低クリアランス」で挟む。
    /// </summary>
    float ResolveLandingDistance()
    {
        // ⚠️ HomeCameraSettings.Distance（既定 75）ではなく専用の値を使う。
        //    プレイヤーが Play Mode で実際に合わせた距離感が 65m だったため、
        //    ゲーム中の既定ズーム距離とは切り離して着地の終点だけを持つ。
        float distance = m_LandingEndDistance;

        distance = Mathf.Clamp(
            distance,
            m_MinDistance + m_PlanetDistanceOffset,
            m_MaxDistance + m_PlanetDistanceOffset);

        // 地表（惑星半径＋起伏）より必ず上に出す
        float surfaceTop = 0f;
        if (m_Target != null && m_Target.TryGetComponent<PlanetCtrl>(out PlanetCtrl planet))
        {
            surfaceTop = planet.PlanetRadius;
        }
        return Mathf.Max(distance, surfaceTop + Mathf.Max(0f, m_LandingMinClearance));
    }

    /// <summary>
    /// 着地したときのピッチ（地表を見下ろす角度）を求める。
    ///
    /// ⚠️ ピッチ 0 は「地平線（＝宇宙）を向く」であって真下ではない。
    ///    UpdateCameraPosition は視線を AngleAxis(m_Pitch, 右) × 上 で作るため、
    ///    0 のまま着地すると惑星がまったく映らない。
    ///    真下（惑星中心）はピッチ -90 だが、可動域は m_MinPitch..m_MaxPitch（既定 ±80）なので届かない。
    ///
    /// 以前は StartSceneManager.InitialPlanetPlayerRot から逆算していた（-75.41°）が、
    /// プレイヤーが Play Mode で実際に合わせた値が -50.41° だったため設定値に切り替えた。
    /// </summary>
    float ResolveLandingPitch()
    {
        return Mathf.Clamp(m_LandingEndPitch, m_MinPitch, m_MaxPitch);
    }

    /// <summary>カットシーンがカメラを動かすために参照する Transform。</summary>
    public Transform CameraRigTransform => transform;

    /// <summary>
    /// NPC会話中のカメラ操作無効化（カーソルを表示したままにする）
    /// </summary>
    public void DisableCameraControlForDialogue() => DisableCameraControl();

    public void DisableCameraControlForGameplayUi(bool showCursor)
    {
        ResetZoomSmoothing();
        StopCameraControlMoveSE();
        m_CameraControlEnabled = false;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = showCursor;
        m_CurrentVelocity = Vector2.zero;
        m_IsOverviewDragging = false;
    }

    public void DisableCameraControlForContextMenu()
    {
        DisableCameraControl();
    }

    public void StopOverviewOrbitDrag()
    {
        m_IsOverviewDragging = false;
        StopCameraControlMoveSE();
    }

    void HandleOverviewOrbitDrag()
    {
        if (!CanUseOverviewOrbitDrag())
        {
            m_IsOverviewDragging = false;
            return;
        }

        Vector2 gamepadDelta = ReadOverviewGamepadLookInput();
        if (gamepadDelta.sqrMagnitude > 0.0001f)
        {
            m_IsOverviewDragging = false;
            ApplyOverviewOrbitDrag(gamepadDelta);
            return;
        }

        if (WasCameraClickPressedThisFrame())
            m_IsOverviewDragging = EventSystem.current == null || !EventSystem.current.IsPointerOverGameObject();

        if (!IsCameraClickPressed())
        {
            m_IsOverviewDragging = false;
            return;
        }

        if (!m_IsOverviewDragging)
            return;

        Vector2 delta = ReadLookInput();
        if (delta.sqrMagnitude <= 0.0001f)
            return;

        ApplyOverviewOrbitDrag(delta);
    }

    bool CanUseOverviewOrbitDrag()
    {
        if (m_Target == null || LookAction == null)
            return false;
        if (m_UIcanvasCtrl == null || !m_UIcanvasCtrl.onOverviewMode || m_UIcanvasCtrl.IsCameraToggleMoving)
            return false;
        if (StartSceneManager.Instance != null && !StartSceneManager.Instance.LandingOnMyPlanet)
            return false;

        return true;
    }

    Vector2 ReadOverviewGamepadLookInput()
    {
        if (m_UIcanvasCtrl == null || !m_UIcanvasCtrl.IsGamepadActive)
            return Vector2.zero;

        Vector2 raw = Vector2.zero;
        if (Gamepad.current != null)
            raw = Gamepad.current.rightStick.ReadValue();

        if (raw.sqrMagnitude < m_OverviewGamepadLookDeadzone * m_OverviewGamepadLookDeadzone)
        {
            raw = ReadJoystickLookFallback();
            if (raw.sqrMagnitude < m_OverviewGamepadLookDeadzone * m_OverviewGamepadLookDeadzone)
                return Vector2.zero;
        }

        float gamepadSensitivity = CameraManager.Instance != null ? CameraManager.Instance.GamepadLookSensitivity : 1f;
        return -raw * gamepadSensitivity * 800f * Time.deltaTime;
    }

    void ApplyOverviewOrbitDrag(Vector2 mouseDelta)
    {
        Vector3 center = m_Target.position;
        Vector3 offset = transform.position - center;
        float radius = offset.magnitude;
        if (radius <= 0.001f)
            return;

        Vector3 normalizedOffset = offset / radius;
        float yaw = Mathf.Atan2(normalizedOffset.z, normalizedOffset.x);
        float elevation = Mathf.Asin(Mathf.Clamp(normalizedOffset.y, -1f, 1f));

        yaw -= mouseDelta.x * m_OverviewDragYawSpeed * Mathf.Deg2Rad;
        elevation -= mouseDelta.y * m_OverviewDragPitchSpeed * Mathf.Deg2Rad;
        elevation = Mathf.Clamp(
            elevation,
            m_OverviewMinElevation * Mathf.Deg2Rad,
            m_OverviewMaxElevation * Mathf.Deg2Rad
        );

        float horizontalRadius = Mathf.Cos(elevation);
        Vector3 nextOffset = new Vector3(
            Mathf.Cos(yaw) * horizontalRadius,
            Mathf.Sin(elevation),
            Mathf.Sin(yaw) * horizontalRadius
        ) * radius;

        transform.position = center + nextOffset;
        Vector3 lookDirection = center - transform.position;
        if (lookDirection.sqrMagnitude <= 0.0001f)
            return;

        transform.rotation = Quaternion.LookRotation(lookDirection.normalized, Vector3.up);
        // 復帰目標（m_SavedCameraPosition/Rotation）は概観モード突入時の保存値を維持する。
        // ここで現在位置に上書きすると復帰時の移動距離がゼロになりアニメーションが再生されない。
    }

    float GetSprintMultiplier()
    {
        bool isDashPressed = DashAction != null && DashAction.IsPressed();

        return isDashPressed
            ? Mathf.Max(1f, m_SprintSpeedMultiplier)
            : 1f;
    }

    /// <summary>
    /// カジノ惑星に滞在中かどうか。速度・カメラ距離をカジノ惑星専用の設定へ切り替える判定に使う。
    /// </summary>
    bool IsAtCasinoPlanet => m_UIcanvasCtrl != null && m_UIcanvasCtrl.IsAtCasinoPlanet;
    bool UsesVisitingPlanetGround => IsAtCasinoPlanet || IsAtSnagonPlanet || IsAtRabbitPlanet;

    bool IsAtRabbitPlanet =>
        (m_Target != null && SpaceCasino.RabbitHomeworld.RabbitHomeworldController.Instance != null &&
        SpaceCasino.RabbitHomeworld.RabbitHomeworldController.Instance.Planet != null &&
        m_Target == SpaceCasino.RabbitHomeworld.RabbitHomeworldController.Instance.Planet.transform);

    bool IsAtSnagonPlanet => m_Target != null && SpaceCasino.SnagonHomeworld.SnagonHomeworldController.Instance != null &&
        SpaceCasino.SnagonHomeworld.SnagonHomeworldController.Instance.Planet != null &&
        m_Target == SpaceCasino.SnagonHomeworld.SnagonHomeworldController.Instance.Planet.transform;

    /// <summary>
    /// カジノ惑星滞在中の目標カメラ距離（惑星中心から）。
    /// Inspector では地表からの高さで指定するため、足元の地形の半径を足して距離へ変換する。
    /// 接地半径が取れていれば階段・高台・沈下エリアの高さに追従し、
    /// 取れていない間だけ惑星半径（＝基準面）を使う。
    /// 半径が取得できない場合は現在距離を返し、意図しないカメラの寄りを防ぐ。
    /// </summary>
    float GetCasinoPlanetTargetDistance()
    {
        if (m_Target == null) return m_Distance;
        if (!m_Target.TryGetComponent<PlanetCtrl>(out PlanetCtrl planet)) return m_Distance;

        float radius = planet.PlanetRadius;
        if (radius <= 0f) return m_Distance;

        if (m_HasCasinoGroundRadius)
            return m_CasinoGroundRadius + m_CasinoPlanetGroundClearance;

        return radius + m_CasinoPlanetGroundClearance;
    }

    /// <summary>
    /// NPC会話終了後のカメラ操作復帰（カーソルをロックしてカメラ制御を再開）
    /// </summary>
    public void EnableCameraControlForDialogue()
    {
        ResetZoomSmoothing();
        m_CameraControlEnabled = true;
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
    }

    /// <summary>
    /// 建築モード中の右クリックカメラ回転を処理する
    /// </summary>
    public void ApplyBuildModeMouseRotation(Vector2 mouseDelta)
    {
        if (m_Target == null) return;
        Vector3 normalDirection = m_CurrentRotation * Vector3.forward;
        if (Mathf.Abs(mouseDelta.x) > 0.01f)
        {
            Quaternion yawRotation = Quaternion.AngleAxis(mouseDelta.x * m_MouseSensitivity * 0.1f, normalDirection);
            m_CurrentRotation = yawRotation * m_CurrentRotation;
        }
        if (Mathf.Abs(mouseDelta.y) > 0.01f)
        {
            m_Pitch += mouseDelta.y * m_MouseSensitivity * 0.1f;
            m_Pitch = Mathf.Clamp(m_Pitch, m_MinPitch, m_MaxPitch);
        }
        UpdateCameraPosition();
    }

    /// <summary>
    /// 建築モード中のカメラ移動（WASD + ズーム。右クリックローテーションとは独立）
    /// </summary>
    void BuildModeCameraMove()
    {
        if (m_Target == null) return;

        bool useGamepad = m_UIcanvasCtrl != null && m_UIcanvasCtrl.IsGamepadActive;
        bool isPointerRotating = !useGamepad && m_UIcanvasCtrl != null && m_UIcanvasCtrl.IsBuildPlacementCameraRotating;
        if (m_IsExistingObjectMovePlacementActive)
        {
            if (!useGamepad)
            {
                // UIcanvasCtrl owns cursor locking while the mouse right button rotates the camera.
                if (!isPointerRotating)
                    ApplyExistingObjectMoveCameraMode(false);
            }
            else
            {
                ApplyExistingObjectMoveCameraMode(true);
            }
        }

        Vector2 lookInput = Vector2.zero;
        if (useGamepad)
        {
            lookInput = ReadLookInput();
            float lookSensitivity = GetLookSensitivityScale();
            Vector3 normalDirection = m_CurrentRotation * Vector3.forward;
            if (Mathf.Abs(lookInput.x) > 0.01f)
            {
                Quaternion yawRotation = Quaternion.AngleAxis(lookInput.x * lookSensitivity * 0.1f, normalDirection);
                m_CurrentRotation = yawRotation * m_CurrentRotation;
            }

            if (Mathf.Abs(lookInput.y) > 0.01f)
            {
                m_Pitch += lookInput.y * lookSensitivity * 0.1f;
                m_Pitch = Mathf.Clamp(m_Pitch, m_MinPitch, m_MaxPitch);
            }
        }

        Vector2 moveInput = ReadMoveInput();
        Vector2 inputVector = new Vector2(-moveInput.x, moveInput.y);
        ApplySphericalMovement(inputVector);

        // ホーム惑星では目標距離へ滑らかに寄せる。屋内とカジノ惑星は従来のズームを保つ。
        float scroll = ReadZoomInput();
        if (!UsesVisitingPlanetGround && !IsInsideHouse)
        {
            UpdateHomeZoom(scroll);
        }
        else
        {
            m_Distance = Mathf.Clamp(m_Distance - scroll * m_ZoomSpeed, MinCameraDistance, MaxCameraDistance);
            ResetZoomSmoothing();
        }
        CameraManager.Instance?.UpdateDynamicLodBias(m_Distance - m_PlanetDistanceOffset);

        UpdateCameraControlSE(lookInput, m_CurrentVelocity.magnitude, scroll, isPointerRotating);
        UpdateCameraPositionWithTerrainClearance();
    }

    public void RestartOrbit()
    {
        StartSceneManager.Instance.LandingOnMyPlanet = false;
        CameraManager.Instance.UICanvasCtrl.onOverviewMode = true;
        DisableCameraControl();
        StartOrbitAsync().Forget();
    }

    public void InitializePlanetCameraState()
    {
        if (m_Target == null) return;

        // 現在のカメラ位置から惑星中心への方向ベクトルを計算
        Vector3 directionToCamera = (transform.position - m_Target.position).normalized;
        m_CurrentRotation = Quaternion.LookRotation(directionToCamera);

        // 概観モード復帰時のスナップ防止:
        // UpdateCameraPosition は「惑星中心 + 法線 × m_Distance」で位置を再構成するため、
        // m_Distance が実際のカメラ距離とずれていると、操作再開の最初のフレームで
        // カメラが半径方向へジャンプし、ズーム（FOV）が急変したように見える。
        // 現在位置から距離を再同期する（min/max の範囲内に収める）。
        m_Distance = Mathf.Clamp(
            Vector3.Distance(transform.position, m_Target.position),
            MinCameraDistance,
            MaxCameraDistance);
        ResetZoomSmoothing();

        // 現在のカメラの視線方向
        Vector3 currentLookDirection = transform.forward;

        // 球面のローカル座標系での右方向と上方向
        Vector3 cameraRight = m_CurrentRotation * Vector3.right;
        Vector3 cameraUp = m_CurrentRotation * Vector3.up;

        // m_Pitchを計算（UpdateCameraPosition()の逆算）
        // cameraUpからcurrentLookDirectionへの回転を、cameraRight軸周りの角度として計算
        Vector3 projectedLook = Vector3.ProjectOnPlane(currentLookDirection, cameraRight).normalized;
        Vector3 projectedUp = Vector3.ProjectOnPlane(cameraUp, cameraRight).normalized;

        if (projectedLook.magnitude > 0.01f && projectedUp.magnitude > 0.01f)
        {
            float angle = Vector3.SignedAngle(projectedUp, projectedLook, cameraRight);
            m_Pitch = angle;
            m_Pitch = Mathf.Clamp(m_Pitch, m_MinPitch, m_MaxPitch);
        }
        else
        {
            m_Pitch = 0f;
        }
    }

    /// <summary>
    /// カジノ卓セッション開始時に、軌道カメラの内部状態（球面法線フレーム・距離・ピッチ）を退避する。
    /// 終了時に <see cref="RestoreCasinoSessionCameraState"/> で完全復元し、
    /// インタラクト前と同一の位置・角度へ戻す。
    /// </summary>
    public void CaptureCasinoSessionCameraState()
    {
        ResetZoomSmoothing();
        m_SavedCasinoSessionRotation = m_CurrentRotation;
        m_SavedCasinoSessionDistance = m_Distance;
        m_SavedCasinoSessionPitch = m_Pitch;
        m_HasSavedCasinoSessionCameraState = true;
    }

    /// <summary>
    /// <see cref="CaptureCasinoSessionCameraState"/> で退避した内部状態を復元する。
    /// InitializePlanetCameraState の再導出（LookRotation による法線周り方位＝ロールの欠落）を避けるため、
    /// 退避値をそのまま戻す。これにより操作再開（クリック/ドラッグ）時の視点ジャンプが起きない。
    /// 退避が無い場合は従来どおり現在の transform から再導出する。
    /// </summary>
    public void RestoreCasinoSessionCameraState()
    {
        if (!m_HasSavedCasinoSessionCameraState)
        {
            InitializePlanetCameraState();
            return;
        }

        m_CurrentRotation = m_SavedCasinoSessionRotation;
        m_Distance = m_SavedCasinoSessionDistance;
        ResetZoomSmoothing();
        m_Pitch = m_SavedCasinoSessionPitch;
        m_HasSavedCasinoSessionCameraState = false;
    }

    void ApplySphericalMovement(Vector2 inputVector)
    {
        if (_activityRetreatRemaining > 0f) return;
        if (inputVector.sqrMagnitude < 0.0001f) _activityBoundaryLatched = false;
        if (inputVector.magnitude > 0f)
            m_CurrentVelocity = Vector2.Lerp(m_CurrentVelocity, inputVector, m_Acceleration * Time.deltaTime);
        else
            m_CurrentVelocity = Vector2.Lerp(m_CurrentVelocity, Vector2.zero, m_Deceleration * Time.deltaTime);

        // 1人称ドローン演出用にWASD移動強度を発行する（マウスの視点回転では発行されない）
        PlayerDroneSignals.SetMoveIntensity(m_CurrentVelocity.magnitude * GetSprintMultiplier());

        if (m_CurrentVelocity.magnitude <= 0.01f) return;

        Vector3 normalDirection = m_CurrentRotation * Vector3.forward;
        Vector3 localRight = m_CurrentRotation * Vector3.right;
        Vector3 localUp = m_CurrentRotation * Vector3.up;
        Vector3 moveDirection = (localUp * m_CurrentVelocity.y + localRight * m_CurrentVelocity.x).normalized;

        if (moveDirection.magnitude <= 0.01f) return;

        Vector3 rotationAxis = Vector3.Cross(normalDirection, moveDirection).normalized;

        // 移動は惑星中心まわりの角速度で行うため、線速度は「角速度 × カメラ距離」に比例する。
        // カジノ惑星は本星（半径30）に対し半径100と大きく、同じ角速度では線速度が過大になる。
        // そのため設定値を m/秒 として扱い、現在のカメラ距離から角速度へ換算する。
        // こうすることで地表からの高さを変えても体感速度が変わらない。
        float angularSpeed;
        if (UsesVisitingPlanetGround)
        {
            float orbitRadius = Mathf.Max(0.01f, m_Distance);
            angularSpeed = m_CasinoPlanetMoveSpeed / orbitRadius * Mathf.Rad2Deg;
        }
        else if (IsInsideHouse)
        {
            // 屋内の惑星は半径が本星（30）よりはるかに大きいので、本星と同じ角速度で回すと
            // 線速度が桁違いになる。カジノ惑星と同じく m/秒 指定を角速度へ換算する。
            float orbitRadius = Mathf.Max(0.01f, m_Distance);
            angularSpeed = m_IndoorMoveSpeed / orbitRadius * Mathf.Rad2Deg;
        }
        else
        {
            angularSpeed = m_MoveSpeed;
        }

        float angularStepPerUnit = angularSpeed * GetSprintMultiplier() * Time.deltaTime;
        float rotationAngle = angularStepPerUnit * m_CurrentVelocity.magnitude;

        if (UsesVisitingPlanetGround)
        {
            ApplyCasinoMovement(m_CurrentVelocity, angularStepPerUnit);
        }
        else
        {
            // 建築オブジェクトのフットプリントへは進入させない。カジノ惑星の段差判定と同じく、
            // 真正面から当たれば止まり、斜めに当たれば通る成分だけ採用して壁沿いに滑る。
            Quaternion rotationBeforeMove = m_CurrentRotation;

            bool moved = TryHomeStepMove(rotationBeforeMove, m_CurrentVelocity, angularStepPerUnit);
            if (!moved && Mathf.Abs(m_CurrentVelocity.x) > 0.001f)
                moved = TryHomeStepMove(rotationBeforeMove, new Vector2(m_CurrentVelocity.x, 0f), angularStepPerUnit);
            if (!moved && Mathf.Abs(m_CurrentVelocity.y) > 0.001f)
                moved = TryHomeStepMove(rotationBeforeMove, new Vector2(0f, m_CurrentVelocity.y), angularStepPerUnit);

            if (!moved)
                m_CurrentRotation = rotationBeforeMove;

            ClampToCasinoPlanetSurfaceBounds();
            ClampToIndoorBounds();
        }

        // 境界クランプで進めなかったぶんをドローン演出へ反映する。
        // 上で発行済みの強度は入力値そのままなので、実際に進めた割合を掛けて上書きする。
        // これをしないと、壁に押し当てて完全に停止していても手のボブと機体の傾きが
        // 全速力のまま出続けて気持ち悪い。
        if (rotationAngle > 0.0001f)
        {
            Vector3 normalAfterMove = m_CurrentRotation * Vector3.forward;

            // Vector3.Angle は Acos ベースで微小角の精度が悪いため atan2 で求める
            float achievedAngle = Mathf.Atan2(
                Vector3.Cross(normalDirection, normalAfterMove).magnitude,
                Vector3.Dot(normalDirection, normalAfterMove)) * Mathf.Rad2Deg;

            float movedRatio = Mathf.Clamp01(achievedAngle / rotationAngle);
            PlayerDroneSignals.SetMoveIntensity(
                m_CurrentVelocity.magnitude * GetSprintMultiplier() * movedRatio);
        }
    }

    /// <summary>
    /// カジノ惑星滞在中に、陸地（台地）の外へ出ないよう球面上の位置を引き戻す。
    /// 経度を保ったまま極角だけクランプするため、境界に押し当てると縁に沿ってスライドする。
    /// 本星や境界データ未割当のときは何もしない。
    /// </summary>
    void ClampToCasinoPlanetSurfaceBounds()
    {
        if (!IsAtCasinoPlanet) return;
        if (m_Target == null) return;
        if (m_CasinoPlanetSurfaceBounds == null || !m_CasinoPlanetSurfaceBounds.IsValid) return;

        Vector3 worldNormal = (m_CurrentRotation * Vector3.forward).normalized;
        Vector3 localNormal = m_Target.InverseTransformDirection(worldNormal).normalized;

        if (!m_CasinoPlanetSurfaceBounds.TryClampDirection(
                localNormal, m_CasinoPlanetBoundaryMargin, out Vector3 clampedLocal))
        {
            return;
        }

        Vector3 clampedWorld = m_Target.TransformDirection(clampedLocal).normalized;

        // 法線まわりの向き（ヨー）を保ったまま法線だけ差し替える。
        //
        // ⚠️ ここで Quaternion.FromToRotation を使ってはいけない。
        // 1フレームぶんの補正角は約0.064°しかなく、この領域では FromToRotation が
        // 補正を無視して単位クォータニオンを返すフレームが混ざる。結果、境界の外へ
        // じりじりはみ出しては引き戻される 30Hz の振動（振幅11cm）が発生する。
        //
        // 現在の視線基準（up）を新しい接平面へ正射影し、LookRotation で姿勢を組み直す。
        // 直交基底を直接構築するので微小角の精度問題が起きない。
        Vector3 currentUp = m_CurrentRotation * Vector3.up;
        Vector3 clampedUp = Vector3.ProjectOnPlane(currentUp, clampedWorld);

        // 視線基準が新しい法線と平行に潰れた場合（極付近など）は右方向から作り直す
        if (clampedUp.sqrMagnitude < 1e-6f)
            clampedUp = Vector3.ProjectOnPlane(m_CurrentRotation * Vector3.right, clampedWorld);
        if (clampedUp.sqrMagnitude < 1e-6f)
            return;

        m_CurrentRotation = Quaternion.LookRotation(clampedWorld, clampedUp.normalized);

        // m_CurrentVelocity は平滑化された入力値であって慣性ではないため、ここでは減衰させない。
        // 減衰させると境界に斜めに押し当てたときの「縁沿いのスライド」まで失速してしまう。
    }

    /// <summary>接地プローブの結果。</summary>
    enum CasinoGroundProbeResult
    {
        /// <summary>地形が見つからなかった（直前の高さを維持する）。</summary>
        NotFound,
        /// <summary>登れる範囲に地形が見つかった。</summary>
        Found,
        /// <summary>地形はあるが、すべて段差の上限を超えていた（＝登れない段差）。</summary>
        BlockedByStep,
        /// <summary>接地面はあるが頭上に体が入らない（＝地形の内部、または低すぎる天井）。</summary>
        BlockedByCeiling
    }

    /// <summary>
    /// 地形メッシュの親（mdl_CasinoPlanet_Terrain）を解決する。
    /// Inspector 未割当のときだけ惑星直下から名前で探し、実行時キャッシュへ保持する。
    /// </summary>
    Transform ResolveCasinoTerrainMeshRoot()
    {
        if (IsAtSnagonPlanet) return SpaceCasino.SnagonHomeworld.SnagonHomeworldController.Instance.Terrain;
        var rabbit = SpaceCasino.RabbitHomeworld.RabbitHomeworldController.Instance;
        if (rabbit != null && rabbit.Planet != null && m_Target == rabbit.Planet.transform)
            return m_Target.Find("Terrain");
        if (m_CasinoPlanetTerrainMeshRoot != null) return m_CasinoPlanetTerrainMeshRoot;
        if (m_ResolvedCasinoTerrainMeshRoot != null) return m_ResolvedCasinoTerrainMeshRoot;
        if (m_Target == null) return null;

        m_ResolvedCasinoTerrainMeshRoot = m_Target.Find("mdl_CasinoPlanet_Terrain");
        return m_ResolvedCasinoTerrainMeshRoot;
    }

    /// <summary>
    /// 指定した球面法線の真下にある地形面の半径（惑星中心からの距離）を求める。
    ///
    /// ⚠️ 地形と同じ Default レイヤーに装飾のコライダーが約70個ある（境界ポール・ホログラム台座）。
    /// レイヤーだけで絞るとその上に乗り上げてしまうため、
    /// 「ヒットしたコライダーの親が地形メッシュの親であること」を必ず確認する。
    ///
    /// また、直前の接地半径 + 段差上限 より高い面は「登れない」ものとして候補から外す。
    /// これにより、階段の下に敷かれた舗装の上に居るときに階段の天端へ持ち上げられる事故も防げる
    /// （NPC 側で実際に起きた問題。CasinoPlanet_NavCollision_Spec.md 参照）。
    /// </summary>
    CasinoGroundProbeResult ProbeCasinoGround(
        Vector3 worldNormal, out float groundRadius, out string groundSurfaceName)
    {
        groundRadius = 0f;
        groundSurfaceName = null;
        m_SnagonWalkableFloor = null;
        m_SnagonFloorStepCeiling = float.NegativeInfinity;

        Transform meshRoot = ResolveCasinoTerrainMeshRoot();
        if (meshRoot == null || m_Target == null) return CasinoGroundProbeResult.NotFound;
        if (!m_Target.TryGetComponent<PlanetCtrl>(out PlanetCtrl planet)) return CasinoGroundProbeResult.NotFound;

        Vector3 center = m_Target.position;
        Vector3 normal = worldNormal.normalized;
        Vector3 origin = center + normal * (planet.PlanetRadius + CasinoGroundProbeAbove);

        int count = Physics.RaycastNonAlloc(
            origin, -normal, m_CasinoGroundHits,
            CasinoGroundProbeAbove + CasinoGroundProbeBelow,
            m_CasinoGroundMask, QueryTriggerInteraction.Ignore);

        // 沈下エリア（Portal ピット等）の床にいるときは、外へ出られるよう上限を引き上げる。
        // Portal は全方位が1.198mの壁で囲まれており、通常の上限では閉じ込められる。
        float maxStepUp = IsCasinoSunkenAreaSurface(m_CasinoGroundSurfaceName)
            ? m_CasinoSunkenAreaMaxStepUp
            : m_CasinoMaxStepUp;

        // 未取得のうちは上限なし（到着直後の初期化用）
        float ceiling = m_HasCasinoGroundRadius
            ? m_CasinoGroundRadius + maxStepUp
            : float.MaxValue;
        m_SnagonFloorStepCeiling = ceiling;
        m_SnagonFloorProbeNormal = normal;

        float best = -1f;
        string bestName = null;
        bool sawTerrain = false;

        for (int i = 0; i < count; i++)
        {
            Transform hitTransform = m_CasinoGroundHits[i].collider.transform;
            if (hitTransform != meshRoot && hitTransform.parent != meshRoot) continue;   // 装飾・海・卓は無視する

            sawTerrain = true;
            float radius = (m_CasinoGroundHits[i].point - center).magnitude;
            if (radius > ceiling) continue;                  // 登れない高さ
            if (radius > best) { best = radius; bestName = hitTransform.name; }  // 登れる範囲でいちばん上の面を採る
        }

        // 住宅床は障害物レイヤーのまま保持し、所有する6棟の床COLだけを接地候補に加える。
        // 全装飾を地形レイへ混ぜず、壁・屋根・家具を登れる床として扱わない。
        if (IsAtSnagonPlanet)
        {
            if (!m_SnagonHouseFloorsResolved)
            {
                m_SnagonHouseFloorsResolved = true;
                for (int i = 0; i < 6; i++)
                {
                    var house = m_Target.Find("Settlement/ShelterHouse_" + i);
                    if (house == null) continue;
                    foreach (var floor in house.GetComponentsInChildren<MeshCollider>(true))
                        if (floor.name == "SN-05_Floor_COL" && !floor.isTrigger)
                            m_SnagonHouseFloors.Add(floor);
                }
            }
            var ray = new Ray(origin, -normal);
            foreach (var floor in m_SnagonHouseFloors)
            {
                if (floor == null || !floor.enabled || !floor.gameObject.activeInHierarchy ||
                    !floor.Raycast(ray, out var hit, CasinoGroundProbeAbove + CasinoGroundProbeBelow)) continue;
                sawTerrain = true;
                float radius = (hit.point - center).magnitude;
                if (radius <= ceiling && radius > best)
                {
                    best = radius; bestName = floor.name;
                    m_SnagonWalkableFloor = floor;
                    m_SnagonFloorProbeNormal = normal;
                }
            }
        }

        if (IsAtRabbitPlanet)
        {
            if (!m_RabbitHouseFloorsResolved)
            {
                m_RabbitHouseFloorsResolved = true;
                m_Target.GetComponentsInChildren(true, m_RabbitHouseFloors);
            }
            var ray = new Ray(origin, -normal);
            foreach (var floor in m_RabbitHouseFloors)
            {
                var surface = floor != null ? floor.Surface : null;
                if (surface == null || surface.isTrigger || !surface.enabled || !surface.gameObject.activeInHierarchy ||
                    !surface.Raycast(ray, out var hit, CasinoGroundProbeAbove + CasinoGroundProbeBelow)) continue;
                sawTerrain = true;
                float radius = (hit.point - center).magnitude;
                if (radius <= ceiling && radius > best) { best = radius; bestName = surface.name; }
            }
        }

        if (best >= 0f)
        {
            // 接地面の真上に体が入らないなら、そこは立てる場所ではない。
            // 高台の下を通っている Planet_Base を掴んで段差の内部へ潜り込むのを防ぐ。
            if (!HasCasinoHeadroom(center, normal, best, meshRoot, count))
                return CasinoGroundProbeResult.BlockedByCeiling;

            groundRadius = best;
            groundSurfaceName = bestName;
            return CasinoGroundProbeResult.Found;
        }

        return sawTerrain ? CasinoGroundProbeResult.BlockedByStep : CasinoGroundProbeResult.NotFound;
    }

    /// <summary>
    /// 接地面の真上に、プレイヤーの体（カメラ高さ ＋ 余裕）が入る空間があるかを判定する。
    ///
    /// 下向きレイの結果に接地面より上の地形があれば、そこは「屋根の下」か「地形の内部」のどちらか。
    /// Unity は既定で裏面にヒットしない（Physics.queriesHitBackfaces == false）ため、
    /// 足元から上向きにレイを撃つと、
    ///   ・アーチや橋の下 → 下を向いた天井面（表）に当たる
    ///   ・段差の内部     → 天板は裏面なので何にも当たらない
    /// という形で両者を確実に区別できる。
    /// </summary>
    /// <param name="downHitCount">直前に撃った下向きレイのヒット数（m_CasinoGroundHits の有効長）</param>
    bool HasCasinoHeadroom(
        Vector3 center, Vector3 normal, float groundRadius, Transform meshRoot, int downHitCount)
    {
        // ① 接地面より上に地形があるか
        bool hasRoof = false;
        for (int i = 0; i < downHitCount; i++)
        {
            Transform hitTransform = m_CasinoGroundHits[i].collider.transform;
            if (hitTransform != meshRoot && hitTransform.parent != meshRoot) continue;

            float radius = (m_CasinoGroundHits[i].point - center).magnitude;
            if (radius > groundRadius + CasinoHeadroomEpsilon) { hasRoof = true; break; }
        }

        if (!hasRoof) return true;   // 頭上は空

        // ② 屋根がある場合だけ、足元から上向きにレイを撃って本当の天井を探す
        Vector3 upOrigin = center + normal * (groundRadius + CasinoHeadroomEpsilon);
        int upCount = Physics.RaycastNonAlloc(
            upOrigin, normal, m_CasinoCeilingHits, CasinoCeilingProbeRange,
            m_CasinoGroundMask, QueryTriggerInteraction.Ignore);

        float ceilingHeight = -1f;
        for (int i = 0; i < upCount; i++)
        {
            Transform hitTransform = m_CasinoCeilingHits[i].collider.transform;
            if (hitTransform != meshRoot && hitTransform.parent != meshRoot) continue;

            float height = (m_CasinoCeilingHits[i].point - center).magnitude - groundRadius;
            if (height < 0f) continue;
            if (ceilingHeight < 0f || height < ceilingHeight) ceilingHeight = height;
        }

        // 天井が1枚も見つからない＝地形の内部にいる
        if (ceilingHeight < 0f) return false;

        return ceilingHeight >= m_CasinoPlanetGroundClearance + m_CasinoHeadroomMargin;
    }

    /// <summary>
    /// 指定の地形メッシュ名が沈下エリアの床かどうか（完全一致で判定する）。
    /// </summary>
    bool IsCasinoSunkenAreaSurface(string surfaceName)
    {
        if (string.IsNullOrEmpty(surfaceName)) return false;
        if (m_CasinoSunkenAreaSurfaceNames == null) return false;

        for (int i = 0; i < m_CasinoSunkenAreaSurfaceNames.Length; i++)
        {
            if (m_CasinoSunkenAreaSurfaceNames[i] == surfaceName) return true;
        }

        return false;
    }

    /// <summary>
    /// 接地半径が未取得なら現在の球面法線で初期化する（到着直後・その場から動かない場合用）。
    /// </summary>
    void EnsureCasinoGroundRadius()
    {
        if (m_HasCasinoGroundRadius) return;

        if (ProbeCasinoGround(m_CurrentRotation * Vector3.forward, out float radius, out string surfaceName)
            == CasinoGroundProbeResult.Found)
        {
            m_CasinoGroundRadius = radius;
            m_CasinoGroundSurfaceName = surfaceName;
            m_HasCasinoGroundRadius = true;
        }
    }

    /// <summary>
    /// 惑星を移動したときに接地キャッシュを捨てる。到着先で必ず取り直させる。
    /// </summary>
    void ResetCasinoGroundCache()
    {
        m_HasCasinoGroundRadius = false;
        m_CasinoGroundRadius = 0f;
        m_CasinoGroundSurfaceName = null;
        m_ResolvedCasinoTerrainMeshRoot = null;
        m_SnagonHouseFloors.Clear();
        m_SnagonHouseFloorsResolved = false;
        m_RabbitHouseFloors.Clear();
        m_RabbitHouseFloorsResolved = false;
        m_SnagonWalkableFloor = null;
        m_SnagonFloorProbeNormal = Vector3.zero;
        m_SnagonFloorStepCeiling = float.NegativeInfinity;
    }

    /// <summary>
    /// 1フレーム分の球面移動を小区間に分け、区間ごとに接地・装飾と壁沿い移動を判定する。
    /// </summary>
    void ApplyCasinoMovement(Vector2 velocity, float angularStepPerUnit)
    {
        // 低フレームレートやダッシュでも薄い家具を飛び越さないよう、体の半径以内に分割する。
        float travelDistance = Mathf.Abs(angularStepPerUnit) * Mathf.Deg2Rad
            * velocity.magnitude * Mathf.Max(0.01f, m_Distance);
        int steps = Mathf.Max(1, Mathf.CeilToInt(travelDistance / Mathf.Max(0.1f, m_ObstacleBodyRadius)));
        float stepAngle = angularStepPerUnit / steps;
        for (int i = 0; i < steps; i++)
        {
            // 接触した小区間でも、その場から通る成分を選び直して同じフレーム内に壁沿いへ進む。
            Quaternion previousRotation = m_CurrentRotation;
            bool moved = TryStepMove(previousRotation, velocity, stepAngle);
            if (!moved && Mathf.Abs(velocity.x) > 0.001f)
                moved = TryStepMove(previousRotation, new Vector2(velocity.x, 0f), stepAngle);
            if (!moved && Mathf.Abs(velocity.y) > 0.001f)
                moved = TryStepMove(previousRotation, new Vector2(0f, velocity.y), stepAngle);
            if (!moved)
            {
                m_CurrentRotation = previousRotation;
                break;
            }
        }
    }

    /// <summary>
    /// 小区間の移動を試す。false のときの回転は呼び出し側で戻し、接地キャッシュは維持する。
    /// </summary>
    bool TryStepMove(Quaternion fromRotation, Vector2 velocity, float angularStepPerUnit)
    {
        if (velocity.magnitude <= 0.001f) return false;

        Vector3 normal = fromRotation * Vector3.forward;
        Vector3 localRight = fromRotation * Vector3.right;
        Vector3 localUp = fromRotation * Vector3.up;
        Vector3 moveDirection = (localUp * velocity.y + localRight * velocity.x).normalized;
        if (moveDirection.sqrMagnitude <= 0.0001f) return false;

        Vector3 axis = Vector3.Cross(normal, moveDirection).normalized;
        if (axis == Vector3.zero) return false;

        m_CurrentRotation = Quaternion.AngleAxis(angularStepPerUnit * velocity.magnitude, axis) * fromRotation;
        ClampToCasinoPlanetSurfaceBounds();

        CasinoGroundProbeResult result = ProbeCasinoGround(
            m_CurrentRotation * Vector3.forward, out float groundRadius, out string groundSurfaceName);

        // 登れない段差、または頭上に体が入らない場所へは進めない
        if (result == CasinoGroundProbeResult.BlockedByStep
            || result == CasinoGroundProbeResult.BlockedByCeiling)
            return false;

        // カジノでは接地面から体を立てる。追従途中のカメラ高さで低い椅子を通り抜けないようにする。
        // 接地判定は地形専用のまま保ち、装飾を登れる床として扱わない。
        // 床と接する薄板や台座の5cm未満の突起はまたげるよう、体の下端に余裕を持たせる。
        const float footClearance = 0.05f;
        float footRadius = result == CasinoGroundProbeResult.Found ? groundRadius
            : (m_HasCasinoGroundRadius ? m_CasinoGroundRadius : m_Distance - m_CasinoPlanetGroundClearance);
        if (IsFootprintBlocked(m_CurrentRotation, footRadius + m_ObstacleBodyHeight * 0.5f + footClearance))
            return false;

        // 先読みは「目的地の足元」を基準に判定させたいので、先にキャッシュを更新する。
        // 却下したときに元へ戻せるよう、直前の値を控えておく。
        float previousRadius = m_CasinoGroundRadius;
        string previousSurfaceName = m_CasinoGroundSurfaceName;
        bool previousHasRadius = m_HasCasinoGroundRadius;

        if (result == CasinoGroundProbeResult.Found)
        {
            m_CasinoGroundRadius = groundRadius;
            m_CasinoGroundSurfaceName = groundSurfaceName;
            m_HasCasinoGroundRadius = true;
        }

        // 壁の手前に余白を確保する。
        // 対象は「頭上に体が入らない壁」だけ。登れない段差は上端がカメラより下にあり
        // 近クリップ面に映り込まないうえ、余白を適用すると階段を登れなくなる。
        if (m_CasinoWallStandoff > 0.0001f
            && m_Target != null
            && m_Target.TryGetComponent<PlanetCtrl>(out PlanetCtrl planet)
            && planet.PlanetRadius > 0.01f)
        {
            float standoffAngle = m_CasinoWallStandoff / planet.PlanetRadius * Mathf.Rad2Deg;
            Quaternion lookAhead = Quaternion.AngleAxis(standoffAngle, axis) * m_CurrentRotation;

            if (ProbeCasinoGround(lookAhead * Vector3.forward, out _, out _)
                == CasinoGroundProbeResult.BlockedByCeiling)
            {
                m_CasinoGroundRadius = previousRadius;
                m_CasinoGroundSurfaceName = previousSurfaceName;
                m_HasCasinoGroundRadius = previousHasRadius;
                return false;
            }
        }

        // NotFound のフレームは直前の高さを維持したまま移動を許可する
        return true;
    }

    void PlanetCameraMove()
    {
        if (m_Target == null) return;

        // 現在の球面の法線方向
        Vector3 normalDirection = m_CurrentRotation * Vector3.forward;
        
        // マウスで視点回転（球面のローカル座標系で）
        Vector2 mouseDelta = ReadLookInput();
        float lookSensitivity = GetLookSensitivityScale();
        
        // 水平回転（Yaw）- 法線周りの回転
        if (Mathf.Abs(mouseDelta.x) > 0.01f)
        {
            Quaternion yawRotation = Quaternion.AngleAxis(mouseDelta.x * lookSensitivity * 0.1f, normalDirection);
            m_CurrentRotation = yawRotation * m_CurrentRotation;
        }
        
        // 垂直回転（Pitch）の累積
        m_Pitch += mouseDelta.y * lookSensitivity * 0.1f;
        m_Pitch = Mathf.Clamp(m_Pitch, m_MinPitch, m_MaxPitch);

        Vector2 moveInput = ReadMoveInput();
        Vector2 inputVector = new Vector2(-moveInput.x, moveInput.y);
        ApplySphericalMovement(inputVector);

        float scroll;
        if (UsesVisitingPlanetGround)
        {
            // カジノ惑星滞在中はズームを無効化し、足元の地形の高さで決まる距離へ滑らかに寄せる。
            // 上りと下りで速度を分けることで、階段のカクつきを抑えつつ降下は自然に見せる。
            scroll = 0f;
            EnsureCasinoGroundRadius();

            float targetDistance = GetCasinoPlanetTargetDistance();
            float followSpeed = m_HasCasinoGroundRadius
                ? (targetDistance > m_Distance ? m_CasinoGroundRiseSpeed : m_CasinoGroundFallSpeed)
                : m_CasinoPlanetApproachSpeed;

            m_Distance = Mathf.MoveTowards(m_Distance, targetDistance, followSpeed * Time.deltaTime);
            ResetZoomSmoothing();
        }
        else
        {
            // マウスホイールと方向キーでズーム
            scroll = ReadZoomInput();
            if (IsInsideHouse)
            {
                m_Distance = Mathf.Clamp(m_Distance - scroll * m_ZoomSpeed, MinCameraDistance, MaxCameraDistance);
                ResetZoomSmoothing();
            }
            else
            {
                UpdateHomeZoom(scroll);
            }
        }
        CameraManager.Instance?.UpdateDynamicLodBias(m_Distance - m_PlanetDistanceOffset);

        UpdateCameraControlSE(mouseDelta, m_CurrentVelocity.magnitude, scroll);
        UpdateCameraPositionWithTerrainClearance();
    }

    void ResetZoomSmoothing()
    {
        m_TargetDistance = m_Distance;
        m_ZoomVelocity = 0f;
    }

    void UpdateHomeZoom(float scroll)
    {
        float minDistance = MinCameraDistance;
        float maxDistance = MaxCameraDistance;
        m_TargetDistance = Mathf.Clamp(m_TargetDistance - scroll * m_ZoomSpeed, minDistance, maxDistance);
        m_Distance = Mathf.Clamp(m_Distance, minDistance, maxDistance);

        // 目標を追い越す慣性を残さず、入力を反転した瞬間から新しい方向へ向かう。
        if ((m_TargetDistance - m_Distance) * m_ZoomVelocity < 0f)
            m_ZoomVelocity = 0f;

        if (Mathf.Abs(m_TargetDistance - m_Distance) <= HomeZoomSettleDistance)
        {
            m_Distance = m_TargetDistance;
            m_ZoomVelocity = 0f;
            return;
        }

        float previousDistance = m_Distance;
        float nextDistance = Mathf.SmoothDamp(m_Distance, m_TargetDistance, ref m_ZoomVelocity,
            HomeZoomSmoothTime, Mathf.Infinity, Time.deltaTime);
        m_Distance = Mathf.Clamp(nextDistance,
            Mathf.Min(previousDistance, m_TargetDistance),
            Mathf.Max(previousDistance, m_TargetDistance));

        if (Mathf.Abs(m_TargetDistance - m_Distance) <= HomeZoomSettleDistance)
        {
            m_Distance = m_TargetDistance;
            m_ZoomVelocity = 0f;
        }
    }

    void ApplySettings(CameraManager mgr)
    {
        //if (mgr == null) return;
        if (this == null || mgr == null) return;

        m_MoveSpeed = mgr.HomeCameraSettings.MoveSpeed;
        m_Acceleration = mgr.HomeCameraSettings.Acceleration;
        m_Deceleration = mgr.HomeCameraSettings.Deceleration;

        m_MinDistance = mgr.HomeCameraSettings.MinDistance;
        m_MaxDistance = mgr.HomeCameraSettings.MaxDistance;
        m_ZoomSpeed = mgr.HomeCameraSettings.ZoomSpeed;

        if (!m_DistanceInitialized)
        {
            m_Distance = mgr.HomeCameraSettings.Distance;
            m_DistanceInitialized = true;
        }
        else if (m_VisitHouseRoom == null)
        {
            // ユーザーが操作した現在のズーム量は保持し、min/max の範囲内にのみ収める
            m_Distance = Mathf.Clamp(m_Distance, MinCameraDistance, MaxCameraDistance);
        }
        ResetZoomSmoothing();

        m_FloatAmplitude = mgr.HomeCameraSettings.FloatAmplitude;
        m_FloatSpeed = mgr.HomeCameraSettings.FloatSpeed;

        m_FirstPersonMode = mgr.FirstPersonMode;
        m_MouseSensitivity = mgr.MouseSensitivity;
        m_FirstPersonMoveSpeed = mgr.FirstPersonMoveSpeed;
        m_MinPitch = mgr.MinPitch;
        m_MaxPitch = mgr.MaxPitch;

        // 設定変更時にカメラ位置／回転を即時反映（概観モード中は専用処理が位置を制御する）
        bool inOverviewMode = m_UIcanvasCtrl != null && m_UIcanvasCtrl.onOverviewMode;
        if (m_VisitHouseRoom == null && !m_FirstPersonMode && !inOverviewMode)
        {
            UpdateCameraPosition();
            mgr.UpdateDynamicLodBias(m_Distance - m_PlanetDistanceOffset);
        }
    }
    
    void FirstPersonCameraMove()
    {
        if (m_Target == null) return;

        // マウスで視点回転
        Vector2 mouseDelta = ReadLookInput();
        float lookSensitivity = GetLookSensitivityScale();
        m_Yaw += mouseDelta.x * lookSensitivity * 0.1f;
        m_Pitch += mouseDelta.y * lookSensitivity * 0.1f;
        m_Pitch = Mathf.Clamp(m_Pitch, m_MinPitch, m_MaxPitch);

        // カメラの回転を適用
        Quaternion rotation = Quaternion.Euler(m_Pitch, m_Yaw, 0f);
        transform.rotation = rotation;

        // WASD キー入力で移動
        Vector2 moveInput = ReadMoveInput();
        Vector3 moveDirection = Vector3.zero;
        moveDirection += transform.forward * moveInput.y;
        moveDirection += transform.right * moveInput.x;

        // 1人称ドローン演出用にWASD移動強度を発行する（マウスの視点回転では発行されない）
        PlayerDroneSignals.SetMoveIntensity(Mathf.Clamp01(moveInput.magnitude) * GetSprintMultiplier());

        if (moveDirection.magnitude > 0f)
        {
            moveDirection.Normalize();
            transform.position += moveDirection * m_FirstPersonMoveSpeed * GetSprintMultiplier() * Time.deltaTime;
        }

        // マウスホイールでズーム（移動速度変更）
        float scroll = ReadZoomInput();
        m_FirstPersonMoveSpeed += scroll * 0.5f;
        m_FirstPersonMoveSpeed = Mathf.Max(1f, m_FirstPersonMoveSpeed);

        UpdateCameraControlSE(mouseDelta, moveInput.magnitude, scroll);
    }
    
    void UpdateCameraPosition() => UpdateCameraPosition(m_Distance);

    /// <summary>
    /// 球面カメラを惑星中心から指定半径の位置へ配置する。
    /// ⚠️ 着地演出・惑星間移動・成長カットシーンは m_Distance を直接動かしてから
    ///    引数なしのオーバーロードを呼ぶ。演出中に地形の押し上げを混ぜると軌道が壊れるため、
    ///    押し上げを効かせたい通常操作だけが半径を明示して呼ぶこと。
    /// </summary>
    void UpdateCameraPosition(float radius)
    {
        // 球面の法線方向
        Vector3 normalDirection = m_CurrentRotation * Vector3.forward;

        // カメラの位置を球面上に配置
        transform.position = m_Target.position + normalDirection * radius;

        // 球面のローカル座標系での右方向と上方向
        Vector3 cameraRight = m_CurrentRotation * Vector3.right;
        Vector3 cameraUp = m_CurrentRotation * Vector3.up;
        
        // Pitch（上下の視点回転）を適用
        Quaternion pitchRotation = Quaternion.AngleAxis(m_Pitch, cameraRight);
        Vector3 lookDirection = pitchRotation * cameraUp;
        
        // カメラの上方向を計算（右ベクトルと視線方向から）
        Vector3 upDirection = Vector3.Cross(cameraRight, lookDirection).normalized;
        
        // カメラの回転を設定
        transform.rotation = Quaternion.LookRotation(lookDirection, upDirection);
    }

    /// <summary>
    /// 通常操作（球面移動・建築モード）用のカメラ位置更新。地形の押し上げを反映する。
    /// カジノ惑星は既存の接地追従が距離を決めているため押し上げは行わない。
    /// </summary>
    void UpdateCameraPositionWithTerrainClearance()
    {
        if (UsesVisitingPlanetGround)
        {
            m_TerrainClearanceBoost = 0f;
            ApplyProximityFadeGlobal(false);
            UpdateCameraPosition();
            return;
        }

        ApplyProximityFadeGlobal(true);
        UpdateTerrainClearance();
        UpdateCameraPosition(m_Distance + m_TerrainClearanceBoost);
    }

    /// <summary>整地直後にも通常の地表クリアランスを適用し、最初の描画で地中へ入れない。</summary>
    public void RefreshAfterTerrainEdit(Transform planet)
    {
        if (m_Target == planet && !IsAtCasinoPlanet) UpdateCameraPositionWithTerrainClearance();
    }

    /// <summary>
    /// 樹冠フェードのグローバル値を更新する。x=完全に消える距離 / y=完全に見える距離。
    ///
    /// ⚠️ これをマテリアルのプロパティにしてはならない。建築オブジェクトは BatchRendererGroup で
    ///    描いており、後から足したマテリアル定数は BRG のインスタンスデータ経路に載らず、
    ///    シェーダー側では 0 のままになる（far=500 にしても一切フェードしないことを実測で確認）。
    ///    グローバル値なら BRG 経由でも確実に届く。
    /// ⚠️ カジノ惑星では無効にする。同じシェーダーを街灯・台座・看板・門・監視塔が使っており、
    ///    有効なままだと近づいた装飾まで透けてしまう。
    /// </summary>
    void ApplyProximityFadeGlobal(bool active)
    {
        Vector4 value = active && m_ProximityFadeEnabled && m_ProximityFadeFar > m_ProximityFadeNear
            ? new Vector4(m_ProximityFadeNear, m_ProximityFadeFar, 0f, 0f)
            : Vector4.zero;
        Shader.SetGlobalVector(ProximityFadeShaderId, value);
    }

    /// <summary>
    /// カメラ周辺の地形の高さを測り、地中へ潜らないための押し上げ量を更新する。
    ///
    /// このカメラは「惑星中心 + 法線 × m_Distance」で毎回位置を作り直すだけで地形の起伏を追わない。
    /// ホーム惑星の地形半径は 50.085〜55.609（起伏 5.524m）あるのに対しズーム下限は 55.0 なので、
    /// 55m を超える高所ではカメラが地表より内側に入り、裏面カリングで惑星が透けて見える。
    /// </summary>
    void UpdateTerrainClearance()
    {
        float fallStep = m_TerrainClearanceFallSpeed * Time.deltaTime;

        if (!m_TerrainClearanceEnabled || m_Target == null)
        {
            m_TerrainClearanceBoost = Mathf.MoveTowards(m_TerrainClearanceBoost, 0f, fallStep);
            return;
        }

        Vector3 center = m_Target.position;
        Vector3 normalDirection = m_CurrentRotation * Vector3.forward;
        Vector3 tangentRight = m_CurrentRotation * Vector3.right;
        Vector3 tangentUp = m_CurrentRotation * Vector3.up;

        // 地形より確実に外側からレイを撃つ。カメラが既に地中にいても表面を拾えるようにするため、
        // カメラ位置からではなくズーム上限より外から撃つ
        float probeStart = Mathf.Max(m_Distance, MaxCameraDistance) + 5f;
        float offsetBase = Mathf.Max(1f, m_Distance);

        float highestSurface = -1f;
        int ringCount = Mathf.Max(0, m_TerrainProbeRingCount);
        for (int i = 0; i <= ringCount; i++)
        {
            Vector3 direction;
            if (i == 0)
            {
                direction = normalDirection;
            }
            else
            {
                float phi = (i - 1) * Mathf.PI * 2f / ringCount;
                Vector3 offset = (tangentRight * Mathf.Cos(phi) + tangentUp * Mathf.Sin(phi)) * m_TerrainProbeRadius;
                direction = (normalDirection * offsetBase + offset).normalized;
            }

            float surface = SampleTerrainRadius(center, direction, probeStart);
            if (surface > highestSurface) highestSurface = surface;
        }

        // 一点も地形を拾えなかったときは押し上げを解除していく（惑星の外や地形未生成のとき）
        float targetBoost = highestSurface > 0f
            ? Mathf.Max(0f, highestSurface + m_TerrainClearance - m_Distance)
            : 0f;

        // 埋まるのは1フレームも許さないので上げるときは即時。戻すときだけ補間する
        m_TerrainClearanceBoost = targetBoost > m_TerrainClearanceBoost
            ? targetBoost
            : Mathf.MoveTowards(m_TerrainClearanceBoost, targetBoost, fallStep);
    }

    /// <summary>
    /// 惑星中心から direction 方向にある地形表面の半径を返す。拾えなければ -1。
    ///
    /// ⚠️ 惑星には地形の MeshCollider と半径の権威である SphereCollider（半径50）が
    ///    同一 GameObject・同一レイヤー（Default）で同居しているため、レイヤーマスクでは分離できない。
    ///    SphereCollider のヒットは明示的に捨てること。
    /// </summary>
    float SampleTerrainRadius(Vector3 center, Vector3 direction, float probeStart)
    {
        Vector3 origin = center + direction * probeStart;
        int hitCount = Physics.RaycastNonAlloc(origin, -direction, m_TerrainProbeHits, probeStart,
            m_TerrainProbeLayers, QueryTriggerInteraction.Ignore);

        float best = -1f;
        for (int i = 0; i < hitCount; i++)
        {
            if (m_TerrainProbeHits[i].collider is SphereCollider) continue;
            float radius = Vector3.Distance(m_TerrainProbeHits[i].point, center);
            if (radius > best) best = radius;
        }
        return best;
    }

    /// <summary>
    /// 指定の速度成分で1ステップだけ進めてみる。移動先の足元が障害物なら進めずに false を返す。
    /// カジノ惑星の <see cref="TryStepMove"/> と同じ「通る成分だけ採用する」壁ずりのために使う。
    /// </summary>
    bool TryHomeStepMove(Quaternion baseRotation, Vector2 velocity, float angularStepPerUnit)
    {
        Vector3 normalDirection = baseRotation * Vector3.forward;
        Vector3 localRight = baseRotation * Vector3.right;
        Vector3 localUp = baseRotation * Vector3.up;
        Vector3 moveDirection = (localUp * velocity.y + localRight * velocity.x).normalized;
        if (moveDirection.sqrMagnitude <= 0.0001f) return false;

        Vector3 rotationAxis = Vector3.Cross(normalDirection, moveDirection).normalized;
        if (rotationAxis == Vector3.zero) return false;

        Quaternion candidate = Quaternion.AngleAxis(angularStepPerUnit * velocity.magnitude, rotationAxis) * baseRotation;
        if (!ConstrainActivityStep(baseRotation, ref candidate)) return false;
        if (IsFootprintBlocked(candidate)) return false;

        RememberActivityStep(baseRotation);
        m_CurrentRotation = candidate;
        return true;
    }

    /// <summary>
    /// 移動先の足元が建築オブジェクトの配置判定フットプリントに入るなら true。
    ///
    /// ⚠️ 木のコライダーは <c>isTrigger = true</c>（FirTree / CosmicTree で確認）。
    ///    広域検索を <c>QueryTriggerInteraction.Ignore</c> にすると木をすり抜けるので
    ///    必ず <c>Collide</c> で撃つこと。
    /// ⚠️ 地表の足元で判定してはならない。プレイヤー（PlayerDrone）は地表を歩いておらず、
    ///    カメラリグと同じ半径を浮遊している（実測: リグ r=65.0 に対し直下の地形 r=51.05＝13.9m 上空）。
    ///    地表基準にすると、はるか上空を飛んでいるのに地面の木へ引っかかる。
    ///    リグの位置を中心に <see cref="m_ObstacleBodyHeight"/> ぶんを体とみなし、
    ///    判定ボックスと縦に重なったときだけ塞ぐこと。
    /// </summary>
    bool IsFootprintBlocked(Quaternion candidateRotation)
    {
        return IsFootprintBlocked(candidateRotation, m_Distance + m_TerrainClearanceBoost);
    }

    bool IsFootprintBlocked(Quaternion candidateRotation, float bodyCenterRadius)
    {
        if (!m_ObstacleBlockEnabled || m_Target == null) return false;

        Vector3 center = m_Target.position;
        Vector3 direction = candidateRotation * Vector3.forward;

        Vector3 bodyCenter = center + direction * bodyCenterRadius;
        float capsuleRadius = m_ObstacleBodyRadius;
        float halfSegmentHeight = m_ObstacleBodyHeight * 0.5f;
        if (IsAtSnagonPlanet || IsAtRabbitPlanet)
        {
            // 静的な壁との接触では、両端の球を含めて指定の体高へ収める。
            capsuleRadius = Mathf.Clamp(capsuleRadius, 0f, Mathf.Max(0f, halfSegmentHeight));
            halfSegmentHeight = Mathf.Max(0f, halfSegmentHeight - capsuleRadius);
        }
        Vector3 halfHeight = direction * halfSegmentHeight;
        Vector3 bodyBottom = bodyCenter - halfHeight;
        Vector3 bodyTop = bodyCenter + halfHeight;

        int count = Physics.OverlapCapsuleNonAlloc(bodyBottom, bodyTop, capsuleRadius, m_ObstacleColliders,
            m_ObstacleLayers, QueryTriggerInteraction.Collide);

        for (int i = 0; i < count; i++)
        {
            Collider hit = m_ObstacleColliders[i];
            if (hit == null) continue;

            if (IsVisitHouseEntranceObstacle(hit)) return true;
            if (IsAtRabbitPlanet && IsRabbitHouseWall(hit)) return true;
            if (hit.transform.IsChildOf(m_Target) &&
                hit.GetComponentInParent<SpaceCasino.Casino.RouletteHallBarrier>() is { } hall &&
                hall.BlocksWalking(hit)) return true;

            // 接地候補から却下された高い床は壁として残す。面の最上部も同じ段差上限で確認する。
            if (IsAtSnagonPlanet && hit is MeshCollider floor && m_SnagonHouseFloors.Contains(floor) &&
                IsSnagonFloorWithinStep(floor, center, direction)) continue;

            // 静的な設置物は建築・セーブへ登録しない。穴を残したCOLとの実接触を使う。
            if (IsAtSnagonPlanet && hit.transform.IsChildOf(m_Target) &&
                hit.GetComponentInParent<SpaceCasino.SnagonHomeworld.SnagonHomeworldObstacle>() != null) return true;

            if (!hit.TryGetComponent(out BuildObjectCtrl ctrl))
            {
                ctrl = hit.GetComponentInParent<BuildObjectCtrl>();
                if (ctrl == null) continue;
            }

            m_ObstacleBoxes.Clear();
            // ExcludeFromPlacementJudge（草・床デカール等）は 0 個を返すので素通りする。
            // 体の半径は horizontalPadding として箱側に足してもらう。
            if (ctrl.GetPlacementJudgeWorldBoxes(m_ObstacleBoxes, m_ObstacleBodyRadius) == 0) continue;

            for (int b = 0; b < m_ObstacleBoxes.Count; b++)
                if (IsBodyOverlappingBox(bodyCenter, direction, m_ObstacleBodyHeight, m_ObstacleBoxes[b])) return true;
        }

        return false;
    }

    bool IsRabbitHouseWall(Collider hit)
    {
        // うさぎ惑星に属するRH15の壁だけを判定し、他の装飾や惑星の衝突を変えない。
        if (hit == null || hit.isTrigger || !(hit is BoxCollider) || hit.name != "RH15_Wall_COL" ||
            m_Target == null || !hit.transform.IsChildOf(m_Target)) return false;
        Transform parent = hit.transform.parent;
        return parent != null && parent.TryGetComponent<MeshFilter>(out var filter) &&
            filter.sharedMesh != null && filter.sharedMesh.name == "RH15_VillageHouse_COL";
    }

    bool IsSnagonFloorWithinStep(MeshCollider floor, Vector3 center, Vector3 direction)
    {
        if (floor.sharedMesh == null) return false;
        if (Vector3.Dot(direction, m_SnagonFloorProbeNormal) < .999999f) return false;
        // 同じ移動先で段差上限内の接地点として採用した床は、遠い角の高さで再び却下しない。
        if (floor == m_SnagonWalkableFloor && Vector3.Dot(direction, m_SnagonFloorProbeNormal) > .999999f) return true;
        var bounds = floor.sharedMesh.bounds;
        // 回転後のworld AABBを使うと床の高さが膨らむため、元のboundsを移動先の鉛直へ射影する。
        Vector3 projected = floor.transform.localToWorldMatrix.transpose.MultiplyVector(direction);
        float top = Vector3.Dot(floor.transform.TransformPoint(bounds.center) - center, direction) +
            Mathf.Abs(projected.x) * bounds.extents.x + Mathf.Abs(projected.y) * bounds.extents.y +
            Mathf.Abs(projected.z) * bounds.extents.z;
        // プローブ後に接地キャッシュが下の地面へ変わっても、降りる途中の床を壁へ戻さない。
        if (top <= m_SnagonFloorStepCeiling + .0001f) return true;

        // 入口では体の先端が床へ触れても、足元の中心はまだ床の外にある。
        // 斜面に沿う床の遠い角だけで拒否すると、小刻みな入力で敷居に閉じ込められる。
        // 実際に重なった所有床を、体半径の範囲内で入口側から測る。高い床は引き続き壁にする。
        if (!float.IsFinite(m_SnagonFloorStepCeiling)) return false;
        Vector3 towardFloor = Vector3.ProjectOnPlane(floor.bounds.center - center, direction);
        float reach = Mathf.Min(towardFloor.magnitude, Mathf.Max(0f, m_ObstacleBodyRadius) + .001f);
        Vector3 offset = towardFloor.sqrMagnitude > .000001f ? towardFloor.normalized * reach : Vector3.zero;
        float above = Mathf.Max(0f, m_ObstacleBodyHeight) + 1f;
        var ray = new Ray(center + direction * (m_SnagonFloorStepCeiling + above) + offset, -direction);
        return floor.Raycast(ray, out var contact, above + Mathf.Max(0f, m_CasinoMaxStepUp) + 1f)
            && Vector3.Dot(contact.point - center, direction) <= m_SnagonFloorStepCeiling + .0001f;
    }

    /// <summary>
    /// <paramref name="bodyCenter"/> を中心に高さ <paramref name="bodyHeight"/> ぶんを体とみなし、
    /// 配置判定ボックスと水平・垂直の両方で重なっているかを返す。
    ///
    /// 体の下端が箱の上端より上（建築物の上空を通過）、
    /// または体の上端が箱の下端より下（高床の下をくぐる）なら重なっていないので塞がない。
    /// </summary>
    static bool IsBodyOverlappingBox(Vector3 bodyCenter, Vector3 up, float bodyHeight, PlacementJudgeWorldBox box)
    {
        Quaternion inverse = Quaternion.Inverse(box.Rotation);
        Vector3 local = inverse * (bodyCenter - box.Center);

        // 水平断面の外なら当たらない
        if (Mathf.Abs(local.x) > box.HalfExtents.x) return false;
        if (Mathf.Abs(local.z) > box.HalfExtents.z) return false;

        // 体の縦幅を箱のローカル上方向へ投影する。惑星の曲率で法線が少しずれても破綻しない
        float half = Mathf.Abs((inverse * up).y) * bodyHeight * 0.5f;

        if (local.y - half > box.HalfExtents.y) return false;   // 上空を通過している
        if (local.y + half < -box.HalfExtents.y) return false;  // 下をくぐっている
        return true;
    }

    /// <summary>
    /// タイトルの周回を抜けてよいか。「降り立つ」が押され、かつ重い初期化が終わっているときだけ true。
    /// 上限秒数を超えたら警告を出して抜ける（初期化が失敗しても永久に周回しないための保険）。
    /// </summary>
    bool IsReadyToLeaveTitleOrbit(ref float deadline)
    {
        if (StartSceneManager.Instance == null) return false;
        if (!StartSceneManager.Instance.LandingOnMyPlanet) return false;

        if (deadline < 0f)
        {
            deadline = Time.realtimeSinceStartup + Mathf.Max(0f, m_LandingWorldReadyTimeout);
        }

        if (Time.realtimeSinceStartup >= deadline)
        {
            Debug.LogWarning(
                "[Home_CameraMoveCtrl] 初期化の完了を待てなかったため、そのまま降下を開始します。" +
                "降下中にフレーム落ちが出る可能性があります。");
            return true;
        }

        if (!IsWorldReadyForLanding())
        {
            m_LandingSettleFrameCount = 0;
            return false;
        }

        // ⚠️ 読み込み完了だけでは足りない。
        //    タイトルUIを畳んでゲーム画面へ切り替わる最初の描画で、実測 515〜525ms のフレームが
        //    1回だけ発生する（エディタでのシェーダーバリアント生成が主因と見られる。
        //    ロード・草生成・緑化集計・BGM・LODバイアス・HUD構築はいずれも計測して犯人でないことを確認済み）。
        //    このフレームを降下中に踏むとカメラが 22m ワープするため、
        //    「速いフレームが続いた」ことを確認してから降下へ移る。周回中に踏めば見た目に影響しない。
        if (Time.unscaledDeltaTime * 1000f > Mathf.Max(1f, m_LandingSettleFrameMilliseconds))
        {
            m_LandingSettleFrameCount = 0;
            return false;
        }

        m_LandingSettleFrameCount++;
        return m_LandingSettleFrameCount >= Mathf.Max(1, m_LandingSettleFrames);
    }

    /// <summary>
    /// 降下を始めてよいか（重い初期化が終わったか）。
    /// 内訳は SaveManager の読み込み（デフォルト草 1,400 個の生成を含む）と、
    /// 緑化段階の初回適用に含まれる緑化ポイント集計（実測 388ms）。
    /// </summary>
    bool IsWorldReadyForLanding()
    {
        if (SaveManager.Instance == null || !SaveManager.Instance.IsLoadCompleted) return false;

        if (m_Target != null && m_Target.TryGetComponent(
                out SpaceCasino.PlanetEnvironment.HomePlanet.HomePlanetTerrainApplier applier))
        {
            if (!applier.IsApplied) return false;
            // CurrentGrowthStage は未適用のとき -1。0 以上なら初回の成長適用が終わっている
            if (applier.CurrentGrowthStage < 0) return false;
        }

        return true;
    }

    async UniTask StartOrbitAsync()
    {
        if (m_Target == null)
        {
            Debug.LogWarning("ターゲットが設定されていないため、周回を開始できません");
            return;
        }

        m_OrbitCancellationTokenSource?.Cancel();
        m_OrbitCancellationTokenSource?.Dispose();
        m_OrbitCancellationTokenSource = new System.Threading.CancellationTokenSource();

        var token = m_OrbitCancellationTokenSource.Token;

        Vector3 toCamera = transform.position - m_Target.position;
        float currentRadiusXZ = new Vector2(toCamera.x, toCamera.z).magnitude;

        // ⚠️ 周回の高さを「そのときのカメラの y」から取ってはならない。
        //    タイトル復帰（AscendToTitleAsync → RestartOrbit）で毎回この値が入れ替わると、
        //    復帰のたびに周回の高さが変わってしまう。起動時の1回だけ記録して以後それを使う。
        if (!m_HasTitleOrbitHeight)
        {
            m_HasTitleOrbitHeight = true;
            m_TitleOrbitHeight = toCamera.y;
        }
        float currentHeight = m_TitleOrbitHeight;

        if (m_OrbitRadius <= 0f)
            m_OrbitRadius = currentRadiusXZ;

        // 現在のカメラ位置から開始角度を逆算してジャンプを防ぐ
        float currentAngle = Mathf.Atan2(toCamera.z, toCamera.x) * Mathf.Rad2Deg;
        float angularSpeed = 360f / m_OrbitDuration;

        if (!m_OrbitClockwise)
            angularSpeed = -angularSpeed;

        // 「降り立つ」が押されてから初期化完了を待つ上限。初回に一度だけ設定する
        float landingReadyDeadline = -1f;

        try
        {
            // ⚠️ LandingOnMyPlanet だけで抜けてはならない。
            //    降下と重い初期化が並走すると 1 フレーム 522ms のフリーズが起き、
            //    その1フレームでカメラが 16.3m ワープする（実測）。
            //    初期化が終わるまでは周回を続けてから降下へ移る。
            while (!IsReadyToLeaveTitleOrbit(ref landingReadyDeadline))
            {
                await UniTask.Yield(PlayerLoopTiming.Update, token);

                currentAngle += angularSpeed * Time.deltaTime;

                float radians = currentAngle * Mathf.Deg2Rad;
                float x = Mathf.Cos(radians) * m_OrbitRadius;
                float z = Mathf.Sin(radians) * m_OrbitRadius;

                transform.position = m_Target.position + new Vector3(x, currentHeight, z);

                float nextAngle = currentAngle + (m_OrbitClockwise ? 1f : -1f);
                float nextRadians = nextAngle * Mathf.Deg2Rad;
                float nextX = Mathf.Cos(nextRadians) * m_OrbitRadius;
                float nextZ = Mathf.Sin(nextRadians) * m_OrbitRadius;
                Vector3 nextPosition = m_Target.position + new Vector3(nextX, currentHeight, nextZ);

                Vector3 travelDirection = (nextPosition - transform.position).normalized;

                Quaternion baseRotation = Quaternion.LookRotation(travelDirection, Vector3.up);
                Quaternion offsetRotation = Quaternion.Euler(m_OrbitCameraRotationOffset);
                transform.rotation = baseRotation * offsetRotation;
            }

            // ⚠️ SwitchToCamera（概観モードのトグル）ではなく着地専用の演出を使う。
            //    SwitchToCamera は transform を DOPath でトゥイーンするため、
            //    終点が距離クランプの外にあるとカメラが惑星内部で止まり、直後に瞬間移動する。
            CameraManager.Instance.UICanvasCtrl.DescendFromTitle();
        }
        catch (System.OperationCanceledException)
        {
        }
    }

    // ---------------------------------------------------------------
    // 屋内（ドローンステーションの中）
    // ---------------------------------------------------------------

    [Header("屋内（ドローンステーションの中）")]
    [SerializeField, Min(0.1f), Tooltip("屋内での移動速度（m/秒）。屋内の惑星は半径が大きいため、本星の角速度指定ではなく線速度で指定する")]
    float m_IndoorMoveSpeed = 5f;

    [SerializeField, Min(0.5f), Tooltip("屋内へ入った直後の床からのカメラ高さ（m）")]
    float m_IndoorCameraHeight = 9f;

    [SerializeField, Min(0.5f), Tooltip("屋内でのズーム下限（床からの高さ・m）")]
    float m_IndoorMinCameraHeight = 5f;

    [SerializeField, Min(0.5f), Tooltip("屋内でのズーム上限（床からの高さ・m）。ドームの天井より低くすること")]
    float m_IndoorMaxCameraHeight = 13f;

    /// <summary>
    /// いま家の屋内にいるか。<see cref="HouseInteriorCtrl"/> が入退室で切り替える。
    ///
    /// ⚠️ 惑星間移動の m_Target 差し替えとは別のフラグにすること。屋内の惑星は
    ///    _isStaticPlanet = true で SaveManager にも登録されないため、
    ///    「m_Target が本星でない」ことからは屋内かどうかを判別できない。
    /// </summary>
    public bool IsInsideHouse { get; private set; }

    /// <summary>屋内の滞在状態を切り替える。<see cref="HouseInteriorCtrl"/> からのみ呼ぶ。</summary>
    public void SetInsideHouse(bool inside)
    {
        ResetZoomSmoothing();
        IsInsideHouse = inside;
    }

    /// <summary>いま追従している惑星の半径。取れなければ 0。</summary>
    float CurrentPlanetRadius =>
        m_Target != null && m_Target.TryGetComponent<PlanetCtrl>(out PlanetCtrl planet) ? planet.PlanetRadius : 0f;

    /// <summary>
    /// ズーム下限（惑星中心からの距離）。屋内では惑星半径に床からの高さを足して求める。
    ///
    /// ⚠️ 屋内で m_MinDistance + m_PlanetDistanceOffset を使ってはいけない。
    ///    あれは「本星の半径 30 に対する 55〜75」＝地表から 25〜45m のカメラ高さであり、
    ///    そのままでは部屋の天井をはるかに越えてカメラが屋外へ出る。
    /// </summary>
    float MinCameraDistance =>
        IsInsideHouse ? CurrentPlanetRadius + m_IndoorMinCameraHeight : m_MinDistance + m_PlanetDistanceOffset;

    /// <summary>ズーム上限（惑星中心からの距離）。<see cref="MinCameraDistance"/> と対。</summary>
    float MaxCameraDistance =>
        IsInsideHouse ? CurrentPlanetRadius + m_IndoorMaxCameraHeight : m_MaxDistance + m_PlanetDistanceOffset;

    /// <summary>
    /// 屋内で部屋の外へ出ないよう、床の中心（惑星ローカルの +Y）からの角度をクランプする。
    /// カジノ惑星の <see cref="ClampToCasinoPlanetSurfaceBounds"/> と同じ考え方で、
    /// 経度は保ったまま極角だけ引き戻すため、境界に押し当てると縁沿いに滑る。
    /// </summary>
    void ClampToIndoorBounds()
    {
        if (!IsInsideHouse || m_Target == null) return;

        HouseInteriorCtrl interior = HouseInteriorCtrl.Current;
        if (interior == null) return;

        float limitDegrees = interior.WalkableAngleLimitDegrees;
        if (limitDegrees <= 0f) return;

        Vector3 worldNormal = (m_CurrentRotation * Vector3.forward).normalized;
        Vector3 localNormal = m_Target.InverseTransformDirection(worldNormal).normalized;

        float angle = Vector3.Angle(Vector3.up, localNormal);
        if (angle <= limitDegrees) return;

        // 経度（+Y まわりの向き）を保ったまま極角だけ戻す。
        // 軸が潰れるのは真上・真下に立っているときだけで、真上は上の early return が拾う。
        Vector3 axis = Vector3.Cross(Vector3.up, localNormal);
        if (axis.sqrMagnitude < 1e-8f) return;

        Vector3 clampedLocal = Quaternion.AngleAxis(limitDegrees, axis.normalized) * Vector3.up;
        Vector3 clampedWorld = m_Target.TransformDirection(clampedLocal).normalized;

        // 法線まわりの向き（ヨー）を保ったまま法線だけ差し替える。
        // ⚠️ FromToRotation を使わない理由は ClampToCasinoPlanetSurfaceBounds のコメントを読むこと。
        Vector3 currentUp = m_CurrentRotation * Vector3.up;
        Vector3 clampedUp = Vector3.ProjectOnPlane(currentUp, clampedWorld);
        if (clampedUp.sqrMagnitude < 1e-6f)
            clampedUp = Vector3.ProjectOnPlane(m_CurrentRotation * Vector3.right, clampedWorld);
        if (clampedUp.sqrMagnitude < 1e-6f) return;

        m_CurrentRotation = Quaternion.LookRotation(clampedWorld, clampedUp.normalized);
    }

    /// <summary>
    /// 惑星上の立ち位置（追従先・姿勢・ズーム）の控え。屋内から戻るときに使う。
    /// </summary>
    public readonly struct PlanetStandpoint
    {
        public readonly Transform Target;
        public readonly Quaternion Rotation;
        public readonly float Pitch;
        public readonly float Distance;
        public readonly float PlanetDistanceOffset;

        public PlanetStandpoint(Transform target, Quaternion rotation, float pitch, float distance, float offset)
        {
            Target = target;
            Rotation = rotation;
            Pitch = pitch;
            Distance = distance;
            PlanetDistanceOffset = offset;
        }

        /// <summary>控えとして使えるか（追従先がまだ生きているか）。</summary>
        public bool IsValid => Target != null;
    }

    /// <summary>いまの立ち位置を控える。</summary>
    public PlanetStandpoint CaptureStandpoint()
        => new PlanetStandpoint(m_Target, m_CurrentRotation, m_Pitch, m_Distance, m_PlanetDistanceOffset);

    /// <summary>
    /// 控えた立ち位置へ戻す。IsValid が false なら何もしない。
    /// </summary>
    public void RestoreStandpoint(PlanetStandpoint standpoint)
    {
        if (!standpoint.IsValid) return;

        m_Target = standpoint.Target;
        m_PlanetDistanceOffset = standpoint.PlanetDistanceOffset;
        m_CurrentRotation = standpoint.Rotation;
        m_Pitch = standpoint.Pitch;

        // ⚠️ クランプは m_Target と m_PlanetDistanceOffset を戻したあとに行うこと。
        //    MinCameraDistance / MaxCameraDistance は現在の追従先から求めるため、
        //    先にクランプすると屋内の範囲で屋外の距離を丸めてしまう。
        m_Distance = Mathf.Clamp(standpoint.Distance, MinCameraDistance, MaxCameraDistance);
        ResetZoomSmoothing();

        m_TerrainClearanceBoost = 0f;

        ResetCasinoGroundCache();
        UpdateCameraPosition();
        CameraManager.Instance?.UpdateDynamicLodBias(m_Distance - m_PlanetDistanceOffset);
    }

    /// <summary>
    /// 演出を挟まずに、指定した惑星の地表点へ立たせる（家への出入りで使う）。
    ///
    /// ⚠️ 呼び出し側で暗転しているあいだに呼ぶこと。カメラ位置がその場で切り替わる。
    /// </summary>
    /// <param name="planet">移動先の惑星</param>
    /// <param name="worldStandPoint">立たせたい地表付近のワールド座標（惑星中心からの方向だけを使う）</param>
    /// <param name="heightAboveSurface">地表からのカメラ高さ（m）。0 以下なら現在の高さを保つ</param>
    public void TeleportToPlanetSurface(PlanetCtrl planet, Vector3 worldStandPoint, float heightAboveSurface)
    {
        if (planet == null) return;

        // ズーム範囲補正の基準となる本星半径を初回に記録する（WarpToPlanetAsync と同じ）。
        // ⚠️ 家へ入るほうがカジノ惑星への初移動より早い場合があるので、ここでも必ず通すこと。
        if (m_BasePlanetRadius < 0f)
        {
            m_BasePlanetRadius = m_Target != null && m_Target.TryGetComponent<PlanetCtrl>(out PlanetCtrl basePlanet)
                ? basePlanet.PlanetRadius
                : 0f;
        }

        Transform destination = planet.transform;
        Vector3 normal = worldStandPoint - destination.position;
        if (normal.sqrMagnitude < 1e-6f) normal = destination.up;
        normal.Normalize();

        m_Target = destination;
        m_PlanetDistanceOffset = Mathf.Max(0f, planet.PlanetRadius - m_BasePlanetRadius);

        // 視線の基準（up）は「部屋の中心から離れる向き」を接平面へ落として作る。
        // 真上に立っているときは潰れるので、そのときだけ惑星の forward / right から作り直す。
        Vector3 upHint = Vector3.ProjectOnPlane(-destination.up, normal);
        if (upHint.sqrMagnitude < 1e-6f) upHint = Vector3.ProjectOnPlane(destination.forward, normal);
        if (upHint.sqrMagnitude < 1e-6f) upHint = Vector3.ProjectOnPlane(destination.right, normal);
        if (upHint.sqrMagnitude < 1e-6f) return;

        m_CurrentRotation = Quaternion.LookRotation(normal, upHint.normalized);
        m_Pitch = 0f;

        float targetDistance = heightAboveSurface > 0f
            ? planet.PlanetRadius + heightAboveSurface
            : m_Distance;
        m_Distance = Mathf.Clamp(targetDistance, MinCameraDistance, MaxCameraDistance);
        ResetZoomSmoothing();

        // 屋内へ入った直後は押し上げ量を持ち越さない。屋外の起伏で溜まった値をそのまま使うと
        // 部屋の床から数メートル浮いた位置で始まる。
        m_TerrainClearanceBoost = 0f;

        ResetCasinoGroundCache();
        UpdateCameraPosition();
        CameraManager.Instance?.UpdateDynamicLodBias(m_Distance - m_PlanetDistanceOffset);
    }

    /// <summary>屋内へ入った直後の既定のカメラ高さ（床から・m）。</summary>
    public float IndoorCameraHeight => m_IndoorCameraHeight;
}

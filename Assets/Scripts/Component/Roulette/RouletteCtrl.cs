using Cysharp.Threading.Tasks;
using DG.Tweening;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using TextImport;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.Rendering;
using Sequence = DG.Tweening.Sequence;

public partial class RouletteCtrl : MonoBehaviour, ICasinoInteractable
{
    public enum RoulettePhase
    {
        None,
        Bet,
        StartRoulette,
    }

    // ---- ハイブリッドナビゲーション用のゾーン ----
    public enum FocusZone
    {
        HologramBoard,
        BetDisplay,
        ActionButton
    }

    // ---- ハイブリッドナビゲーション用のデバイス管理 ----
    public enum ActiveDevice
    {
        Mouse,
        Gamepad
    }

    private ActiveDevice m_CurrentDevice = ActiveDevice.Mouse;

    public GameObject Owner => this.gameObject;
    public string InteractionPrompt
    {
        get => m_InteractionPrompt; 
        set => m_InteractionPrompt = value;
    }
    public UnityEvent InteractEvent
    {
        get => m_InteractEvent;
        set => m_InteractEvent = value;
    }
    public UnityEvent ReleaseEvent
    {
        get => m_ReleaseEvent;
        set => m_ReleaseEvent = value;
    }
    [SerializeField] string m_InteractionPrompt;
    [SerializeField] UnityEvent m_InteractEvent;
    [SerializeField] UnityEvent m_ReleaseEvent;

    [SerializeField] CharaSO m_PlayerData;
    [SerializeField, Tooltip("マルチプレイ同期ブリッジ（同一GameObject。ソロ専用卓ではnull可）")]
    SpaceCasino.Network.RouletteNetworkBridge m_NetworkBridge;
    [SerializeField, Tooltip("マルチプレイ: 他プレイヤーのベット確定待ち")]
    TextDataSO m_RouletteWaitingOthersText;
    [SerializeField, Tooltip("マルチプレイ: 卓オーナーへの案内（スタートを押す）")]
    TextDataSO m_RouletteOwnerCanStartText;
    [SerializeField, Tooltip("マルチプレイ: 卓オーナーの開始待ち")]
    TextDataSO m_RouletteWaitingOwnerText;
    [SerializeField, Tooltip("マルチプレイ: スピン中")]
    TextDataSO m_RouletteSpinningText;
    [SerializeField, Tooltip("マルチプレイ: 結果表示後、卓オーナーが次へ進めるのを待っている")]
    TextDataSO m_RouletteWaitingNextRoundText;
    [SerializeField] Rigidbody rb;
    [SerializeField] Rigidbody ballRb;
    [SerializeField] Canvas m_DisplayCanvas;
    [SerializeField] Transform m_DefaultCameraPosTrans;
    Vector3 m_InitBallLocalPos;
    
    [Header("Roulette Settings")]
    [SerializeField] float spinForce = 500f;
    [SerializeField, Min(0.1f), Tooltip("ボール転動SEの音量を正規化するための最高速度の目安値。ballRb.linearVelocity.magnitude をこの値で割って0〜1に丸める")]
    float m_BallRollMaxSpeedReference = 5f;
    [SerializeField, Min(1f), Tooltip(
        "ボールがポケットに収まらないまま経過したときに結果を強制確定するまでの秒数。" +
        "ネットワーク卓ではこれが唯一の脱出口になる。" +
        "惑星卓の実測着地時間は着地検知の高速化後で 7.4〜10.6 秒なので、正常なスピンを誤って打ち切らないよう十分な余裕を取る")]
    float m_SpinSettleTimeoutSeconds = 60f;
    [SerializeField, Min(0f), Tooltip(
        "マルチプレイ: 結果の回転演出が終わってから、卓オーナーの入力が無いまま自動で次のベットフェーズへ進むまでの秒数")]
    float m_NextBetPhaseTimeoutSeconds = 10f;

    /// <summary>
    /// クライアントが当選番号を受け取ってから待機フェーズに入るまでの所要秒数の見積もり。
    /// 内訳: フェーズ表示のフェードアウト 0.15 ＋ 数字の回転 2.5（末尾の1コマで最大 +0.2 超過）
    ///       ＋ 余韻 0.15 ＋ 所持チップのカウントアップ 0.2 ＝ 最大 3.2 秒。少し余裕を持たせる。
    /// ⚠️ 短く見積もってはいけない。この時間が過ぎた時点でホストはオーナーの要求を捨てるので、
    ///    まだ演出中のオーナーが押した分が消える（押したのに進まない）。
    /// </summary>
    private const float RESULT_PRESENTATION_SECONDS = 3.4f;

    [SerializeField] Collider[] m_FirstInteractionColliders;
    [SerializeField, ReadOnly] Collider[] bowlColliders;

    [SerializeField] HologramBedArea m_Hologram;

    [SerializeField] Transform m_BettingAreaParent;
    [SerializeField] RendererGroupAlpha m_BettingAreaGroup;
    [SerializeField, ReadOnly] TextMeshPro[] m_BettingNumTMps;

    [SerializeField] Transform m_StartRouletteCameraTrans;
    [SerializeField] Volume m_StartRouletteVolume;

    [Header("Bet Input Settings")]
    [SerializeField] BetListUI m_BetListUI;
    internal SpaceCasino.UI.OasRouletteBetCanvasView GameUiBetCanvas;
    public bool IsGameUiBetting => m_RoulettePhase == RoulettePhase.Bet;
    public BetArea GameUiFocusedBetArea => m_CurrentBetArea;
    public RendererGroupAlpha GameUiBetBoard => m_Hologram?.BetAreaGroup;
    public RendererGroupAlpha GameUiBetDisplay => m_Hologram?.DisplayGroup;
    public RendererGroupAlpha GameUiBetLight => m_Hologram?.LightGroup;
    public BetListUI GameUiBetList => m_BetListUI;
    public GameObject GameUiClearBets => m_ClearBetsButton;
    [SerializeField] GameObject m_ClearBetsButton;
    [SerializeField] LayerMask m_BetAreaLayer = ~0;
    [SerializeField] LayerMask m_InnerAreaLayer = ~0;
    [SerializeField, ReadOnly] RoulettePhase m_RoulettePhase;
    [Header("Highlight Settings")]
    [SerializeField] Transform m_ItemHighlight;
    [SerializeField] Transform m_RegionHighlight;

    [Header("UI Navigation (Roulette)")]
    [SerializeField, Min(0f)] float m_UiNavigationDeadzone = 0.5f;
    [SerializeField, Min(0.01f)] float m_UiNavigationRepeatDelay = 0.35f;
    [SerializeField, Min(0.01f)] float m_UiNavigationRepeatInterval = 0.1f;

    #pragma warning disable CS0649
        Tween m_ReadyFadeTween;
    #pragma warning restore CS0649
    Vector3 m_SaveInitialPlayerPos;
    Quaternion m_SaveInitialPlayerRot;

    [SerializeField, Min(0.05f), Tooltip("終了時にカメラを元の位置へ戻す秒数")]
    float m_ReleaseCameraDuration = 0.25f;

    bool m_PrevHasBet;
    bool m_ReadyUiWasActive;
    int m_ReadyUiVersion;
    bool m_IsBallRolling;
    /// <summary>着席前のFOV（プレイヤーの設定値）。プレイ終了時と離席時の復帰先になる</summary>
    float m_SaveFov;
    float m_BetAreaEntryFov;
    InputAction m_EscapeAction;
    UnityEvent m_RouletteReleaseEvent;
    UnityEvent m_HologramBackEvent;
    CancellationTokenSource m_InteractCts;
    CancellationToken m_PresentationSessionToken;
    static RouletteCtrl s_PresentationOwner;
    bool m_RegisteredInteractListener;
    bool m_RegisteredReleaseListener;
    bool m_IsReleasing;
    bool m_IsReturningFromBetArea;

    // ネットワークラウンド状態
    bool m_IsNetworkRound;
    bool m_NetworkBetWindowClosed;
    bool m_LocalBetConfirmed;
    bool m_LocalBetAccepted;
    bool m_LocalSettlementComplete;
    int m_LocalConfirmedBetChips;
    bool m_GuestPhysicsOverridden;
    bool m_WheelWasKinematic;
    bool m_BallWasKinematic;

    /// <summary>この卓が転動SE（全卓で共有の AudioSource）を鳴らしている最中か。</summary>
    bool m_BallRollSeDriven;

    // ShouldPlayTableSe の1フレームキャッシュ
    int m_TableSeAllowedFrame = -1;
    bool m_TableSeAllowedCache;

    /// <summary>スピン待ちUIのループが動作中か（二重起動防止）。</summary>
    bool m_IsNetworkSpinWaitUiActive;

    /// <summary>いま「スタート」を押してスピンを要求できるか（卓オーナーかつ全員確定済み）。</summary>
    bool m_CanRequestOwnerSpin;

    /// <summary>このラウンドで既にスピン開始を要求したか（連打での二重要求を防ぐ）。</summary>
    bool m_HasRequestedOwnerSpin;

    /// <summary>結果表示の待機中に、既に「次のベットフェーズへ」を要求したか。</summary>
    bool m_HasRequestedNextPhase;
    int m_ResultBetChips;
    bool m_ResultReplayRequested;
    bool m_ResultHidden;

    /// <summary>
    /// このラウンドの精算に入ったか。
    /// ⚠️ 精算「完了」（<see cref="m_LocalSettlementComplete"/>）ではなく「開始」で判定すること。
    ///    完了が立つのは結果の回転演出（約2.6秒）が終わってから。その間に返金経路が走ると、
    ///    外れた掛け金が戻り、当たりなら配当と掛け金が二重に入る。
    /// </summary>
    bool m_LocalSettlementStarted;
    TMP_Text m_NetworkPhaseText;
    string m_DefaultNetworkPhaseText;
    CancellationTokenSource m_NetworkCts;

    [SerializeField] bool on;
    [SerializeField] Vector3 camPos;

    [SerializeField] RouletteBallPocketDetector m_BallDetector;

    // ハイブリッドナビゲーション用変数
    private FocusZone m_FocusZone = FocusZone.HologramBoard;
    private FocusZone m_PreviousFocusZone = FocusZone.HologramBoard;
    private FocusZone m_ActionButtonReturnZone = FocusZone.HologramBoard;
    private BetEntryItem m_ActionButtonReturnBetItem;
    private BetArea m_CurrentBetArea;
    private readonly List<BetArea> m_AllBetAreas = new List<BetArea>();
    private Renderer[] m_ItemHighlightRenderers = Array.Empty<Renderer>();
    private Renderer[] m_RegionHighlightRenderers = Array.Empty<Renderer>();
    private Transform m_CachedItemHighlight;
    private Transform m_CachedRegionHighlight;
    private static readonly int HighlightUvAspectId = Shader.PropertyToID("_UvAspect");
    private MaterialPropertyBlock m_HighlightPropertyBlock;
    private const float ITEM_HIGHLIGHT_SURFACE_OFFSET = 0.01f;
    private const float ITEM_HIGHLIGHT_SCALE_PADDING = 1.04f;
    private const float ITEM_HIGHLIGHT_MIN_SURFACE_SIZE = 0.01f;
    private const float ITEM_HIGHLIGHT_MIN_THICKNESS = 0.003f;
    private const float REGION_HIGHLIGHT_SURFACE_OFFSET = 0.025f;
    private const float REGION_HIGHLIGHT_PADDING = 0.12f;
    private const float REGION_HIGHLIGHT_MIN_SURFACE_SIZE = 0.2f;
    private const float REGION_HIGHLIGHT_THICKNESS = 0.012f;
    private Vector2 m_LastSnapNavigationDirection;
    private Vector2 m_LastListNavigationDirection;
    private Vector2 m_LastZoneNavigationDirection;
    private float m_NextSnapNavigationTime;
    private float m_NextListNavigationTime;
    private float m_NextZoneNavigationTime;
    private GameObject m_ActiveRouletteActionHoverTarget;
    private bool m_AllowRouletteReadySubmitThisFrame;

    public static RouletteCtrl ActiveInstance { get; private set; }
    public bool IsBetPhaseHybridNavigationActive => m_RoulettePhase == RoulettePhase.Bet;

    void Awake()
    {
        // ⚠️ 卓セッションが Physics.gravity を縮める前に控えること（理由は
        //    BeginBallGravityOverrideForSpin のコメント参照）
        if (Physics.gravity.sqrMagnitude > 0.0001f)
            m_WorldGravityMagnitude = Physics.gravity.magnitude;

        if (m_NetworkBridge == null)
            TryGetComponent(out m_NetworkBridge);
        if (m_NetworkBridge != null && m_NetworkBridge.Session != null)
            m_NetworkBridge.Session.OnNetworkRoundAborted += OnNetworkRoundAborted;

        m_InteractEvent ??= new UnityEvent();
        m_ReleaseEvent ??= new UnityEvent();
        if (m_InteractEvent.GetPersistentEventCount() == 0)
        {
            m_InteractEvent.AddListener(InteractObject);
            m_RegisteredInteractListener = true;
        }
        if (m_ReleaseEvent.GetPersistentEventCount() == 0)
        {
            m_ReleaseEvent.AddListener(ReleaseObject);
            m_RegisteredReleaseListener = true;
        }
    }

    void OnEnable()
    {
        ActiveInstance = this;
    }

    void Start()
    {
        CameraInDisplayCanvas().Forget();

        ResolveItemHighlight();
        ResolveRegionHighlight();
        HideItemHighlight();
        HideRegionHighlight();

        if (m_BallDetector == null)
            m_BallDetector = ballRb.gameObject.AddComponent<RouletteBallPocketDetector>();
        m_BallDetector.Initialize(ballRb, rb, m_InnerAreaLayer);

        // ⚠️ 衝突SEの可否は検知器では判断できない。ネットワーク卓ではホストが離席していても
        //    物理が動くため、「ローカルがこの卓に着席しているか」を渡して鳴らし分ける。
        m_BallDetector.ImpactSePredicate = () => ShouldPlayTableSe;

        m_InitBallLocalPos = ballRb.transform.localPosition;
        m_WheelWasKinematic = rb != null && rb.isKinematic;
        m_BallWasKinematic = ballRb != null && ballRb.isKinematic;

        // ゲスト側: ホイール＋ボールのストリーム適用先を登録する（ホストでは無視される）
        if (m_NetworkBridge != null && m_NetworkBridge.Session != null && rb != null && ballRb != null)
        {
            m_NetworkBridge.Session.RegisterClientStreamTargets(
                SpaceCasino.Network.RouletteNetworkBridge.WheelStreamId,
                new Transform[] { rb.transform, ballRb.transform });
            StartNetworkCoordinationAsync().Forget();
        }

        RegisterClearBetsButton();
        RefreshBetAreas();
    }

    sealed class ServerBetWindowState
    {
        public readonly ulong[] WatchedSteamIds;

        public ServerBetWindowState(int seatCount)
        {
            WatchedSteamIds = new ulong[Mathf.Max(1, seatCount)];
        }
    }

    async UniTaskVoid StartNetworkCoordinationAsync()
    {
        CancellationToken destroyToken = this.GetCancellationTokenOnDestroy();
        try
        {
            await UniTask.WaitUntil(
                () => m_NetworkBridge == null || m_NetworkBridge.IsNetworkTable,
                cancellationToken: destroyToken);
            if (m_NetworkBridge == null || !m_NetworkBridge.IsNetworkTable)
                return;

            m_NetworkCts?.Cancel();
            m_NetworkCts?.Dispose();
            m_NetworkCts = CancellationTokenSource.CreateLinkedTokenSource(destroyToken);

            RunNetworkDecisionConsumerLoopAsync(m_NetworkCts.Token).Forget();
            if (Mirror.NetworkServer.active)
                RunNetworkHostAuthorityLoopAsync(m_NetworkCts.Token).Forget();

            await UniTask.WaitUntil(
                () => m_NetworkBridge == null || !m_NetworkBridge.IsNetworkTable,
                cancellationToken: destroyToken);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            m_NetworkCts?.Cancel();
            RestoreGuestPhysicsState();
            m_IsNetworkRound = false;
        }
    }

    async UniTask RunNetworkHostAuthorityLoopAsync(CancellationToken token)
    {
        // ⚠️ このループが生きている間だけ、ホストが着席していなくてもこの卓は回せる。
        //    卓セッションはこの申告を見てゲストの着席可否を決めるので、例外・キャンセルで
        //    抜けたときも必ず finally で降ろすこと。降ろし忘れると「進行を回す者が居ない卓」に
        //    ゲストが座り、ラウンド開始を永久に待つことになる。
        m_NetworkBridge.Session?.SetServerFlowAlive(true);
        try
        {
            while (m_NetworkBridge != null && m_NetworkBridge.IsNetworkTable)
            {
                await UniTask.WaitUntil(
                    () => !m_NetworkBridge.IsNetworkTable ||
                          (!m_NetworkBridge.Session.RoundInProgress &&
                           m_NetworkBridge.Session.HasAnySeatedPlayer),
                    cancellationToken: token);
                if (!m_NetworkBridge.IsNetworkTable)
                    break;

                using var confirmationCts = CancellationTokenSource.CreateLinkedTokenSource(token);
                var windowState = new ServerBetWindowState(m_NetworkBridge.Session.SeatCount);

                // 前ラウンドの持ち越しを捨ててから待ち始める
                m_NetworkBridge.Session.ServerClearAllBetConfirmed();
                m_NetworkBridge.Session.ServerClearOwnerActionRequest();

                // ① 着席者全員のベット確定を待ち、② 揃ったら卓オーナーの「スタート」を待つ。
                // ⚠️ 時間切れで勝手に回さない（タイマー廃止）。代わりに、途中で全員が
                //    離席したらこの周回を捨てて待ち直す。
                bool startSpin = false;
                while (m_NetworkBridge.IsNetworkTable)
                {
                    if (!m_NetworkBridge.Session.HasAnySeatedPlayer)
                        break;

                    EnsureServerBetConfirmationWatchers(windowState, confirmationCts.Token);

                    if (!m_NetworkBridge.Session.AllSeatedBetConfirmed)
                    {
                        // ⚠️ 揃う前に押された開始要求は捨てる。溜めておくと、
                        //    最後の1人が確定した瞬間に本人の意思と無関係で回り始める。
                        m_NetworkBridge.Session.ServerClearOwnerActionRequest();
                    }
                    else if (m_NetworkBridge.Session.ServerConsumeOwnerActionRequest())
                    {
                        startSpin = true;
                        break;
                    }

                    await UniTask.Yield(PlayerLoopTiming.Update, token);
                }
                confirmationCts.Cancel();

                if (!m_NetworkBridge.IsNetworkTable)
                    break;

                if (!startSpin)
                {
                    // 全員が離席した。確定状態を落として次の着席を待ち直す
                    m_NetworkBridge.Session.ServerClearAllBetConfirmed();
                    continue;
                }

                bool streamStarted = false;
                bool spinStartedPublished = false;
                bool resultPublished = false;
                bool nextPhasePublished = false;
                m_NetworkBridge.Session.ServerBeginRound();
                try
                {
                    // ⚠️ ホストが離席していてもこの卓の物理は回す必要がある。離席時に落とした
                    //    コライダーのままだとボールがボウルを貫通して着地せず、ラウンドが永久に
                    //    終わらない（RoundInProgress が立ちっぱなしで卓が塞がる）。
                    //    ただし出しっぱなしにもできない。bowlColliders にはボール本体の
                    //    コライダー（Layer 0 = Default）が含まれ、有効なまま残すと
                    //    CasinoTableSessionCtrl.RaycastTable が卓ではなくボールに当たり、
                    //    ホイールを向いた画角で卓のインタラクトが効かなくなる。
                    //    そのためスピンの間だけ有効化し、finally で必ず元の状態へ戻す。
                    EnableCollidersForSpin();

                    // ⚠️ 重力も卓基準にする。離席したホストではワールド下向きに戻っており、
                    //    31.5°傾いた卓ではボールがボウルから転がり出て永久に着地しない。
                    BeginBallGravityOverrideForSpin();

                    // ⚠️ ServerBeginRound の後に出すこと。あちらが決定の連番を0へ戻すため、
                    //    これが「連番0の決定」＝各クライアントの受信キューを掃除する合図になる。
                    m_NetworkBridge.PublishSpinStarted();
                    spinStartedPublished = true;
                    m_NetworkBridge.ServerBeginWheelStream(rb.transform, ballRb.transform);
                    streamStarted = true;

                    // 着席者が居なくなったらスピンを打ち切る（結果は「該当なし」として配る）。
                    // ⚠️ 打ち切らないと、誰も見ていない演出のあいだ RoundInProgress が立ち続け、
                    //    その卓には誰も着席できない。ゲストが強制終了した直後がこれに当たる。
                    BetArea settledArea = await RunPhysicalSpinAsync(
                        dropBallAutomatically: true,
                        cancellationToken: token,
                        abortWhen: () => m_NetworkBridge == null || !m_NetworkBridge.IsNetworkTable ||
                                         !m_NetworkBridge.Session.HasAnySeatedPlayer);
                    CompletePhysicalSpin();
                    m_NetworkBridge.ServerEndWheelStream();
                    streamStarted = false;

                    int pocketNumber = settledArea != null ? (int)settledArea.Role : -1;
                    m_NetworkBridge.PublishSpinResult(pocketNumber);
                    resultPublished = true;

                    // ⚠️ 着席を再開させる ServerEndRound より前にボールを戻すこと。
                    //    打ち切り・時間切れではボールが卓から遠く離れた位置に居るため、
                    //    先に着席されると InteractObjectAsync が m_InitBallLocalPos に
                    //    その座標を焼き付け、以後そのセッションは毎回そこから始まる。
                    await ResetBallPosAndTorqueAsync(token);

                    m_NetworkBridge.Session.ServerEndRound();
                    m_NetworkBridge.PublishRoundEnd();

                    // 結果を見せ終わったら、卓オーナーの入力か時間切れで全員を次のベットフェーズへ送る。
                    // ⚠️ 進行の権威はホスト1つに限ること。各自が自分の入力で進むと、ベット確定の
                    //    揃い待ちで足並みがずれ、待たされている側からは固まったように見える。
                    await ServerWaitForNextBetPhaseAsync(token);
                    if (m_NetworkBridge != null && m_NetworkBridge.Session != null)
                    {
                        m_NetworkBridge.PublishNextBetPhase();
                        nextPhasePublished = true;
                    }
                }
                finally
                {
                    // ⚠️ 例外・キャンセルで抜けた場合に転動状態とSEが残らないよう、ここでも落とす
                    //    （正常系では try の中で済んでいるので、ここは何もしない）。
                    CompletePhysicalSpin();
                    RestoreColliderStates();
                    EndBallGravityOverride();

                    if (streamStarted && Mirror.NetworkServer.active)
                        m_NetworkBridge.ServerEndWheelStream();

                    // ⚠️ 例外で抜けた場合でも、結果とラウンド終了は必ず配ること。
                    //    配らずに抜けると全クライアントが ConsumeSpinResultAsync /
                    //    ConsumeRoundEndAsync で無期限に待ち続ける（あちらにタイムアウトは無い）。
                    //    スピン開始時に ESC とキャンセルパネルを畳んでいるので、待たされた側は
                    //    強制終了以外に卓から出られなくなる。
                    // ⚠️ ただし PublishSpinStarted まで到達していないなら配ってはいけない。
                    //    ServerBeginRound が連番を0へ戻した直後なので、ここで配る決定が
                    //    「連番0」＝ラウンド先頭とみなされ、各クライアントの受信キューを
                    //    掃除したうえで誰も待っていない決定を積むことになる。
                    //    この場合クライアントは SpinStarted 待ちのままで、次ラウンドの
                    //    本物の連番0が来れば自己修復する。
                    if (Mirror.NetworkServer.active && spinStartedPublished && !resultPublished)
                        m_NetworkBridge.PublishSpinResult(-1);

                    // ⚠️ ラウンドの終了だけは spinStartedPublished に関係なく必ず行うこと。
                    //    ServerEndRound は決定を配らない（連番0の問題と無関係）ので配信ゲートの
                    //    対象外。ここを飛ばすと RoundInProgress が立ちっぱなしになり、
                    //    誰も着席できず、ベット確定済みの人は離席すらできなくなる。
                    if (Mirror.NetworkServer.active &&
                        m_NetworkBridge.Session != null && m_NetworkBridge.Session.RoundInProgress)
                    {
                        m_NetworkBridge.Session.ServerEndRound();
                        if (spinStartedPublished)
                            m_NetworkBridge.PublishRoundEnd();
                    }

                    // ⚠️ 次フェーズの合図も必ず配ること。配らずに抜けると、結果表示のあと
                    //    全クライアントが待機したまま戻らなくなる（離席以外の出口が無い）。
                    if (Mirror.NetworkServer.active && spinStartedPublished && !nextPhasePublished)
                        m_NetworkBridge.PublishNextBetPhase();
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (m_NetworkBridge != null)
                m_NetworkBridge.Session?.SetServerFlowAlive(false);
        }
    }

    /// <summary>
    /// [ホスト] 結果を配ったあと、次のベットフェーズへ進めてよくなるまで待つ。
    /// 抜ける条件は「卓オーナーが何か押した」か「時間切れ」。
    /// ⚠️ 結果の回転演出が終わるまでは時間切れにしない。先に切ると、まだ演出中の人の
    ///    当選番号が出る前に次のフェーズへ送ってしまう。
    /// </summary>
    async UniTask ServerWaitForNextBetPhaseAsync(CancellationToken token)
    {
        float presentationEnd = Time.unscaledTime + RESULT_PRESENTATION_SECONDS;
        while (Time.unscaledTime < presentationEnd)
        {
            if (!IsServerNextPhaseWaitAlive()) return;
            await UniTask.Yield(PlayerLoopTiming.Update, token);
        }

        // ⚠️ ここで要求を捨ててはいけない。捨てて良い「前フェーズの持ち越し」は待ちに入る直前の
        //    ServerEndRound が既に落としており、この時点で溜まっている要求は「演出を早く見終えた
        //    オーナーの正当な押下」しかない。捨てると、クライアント側は一度しか送らないので
        //    押下が握り潰され、押したのに時間切れまで進まなくなる。
        float deadline = Time.unscaledTime + m_NextBetPhaseTimeoutSeconds;
        while (Time.unscaledTime < deadline)
        {
            if (!IsServerNextPhaseWaitAlive()) return;
            if (m_NetworkBridge.Session.ServerConsumeOwnerNextPhaseRequest()) return;
            await UniTask.Yield(PlayerLoopTiming.Update, token);
        }
    }

    /// <summary>待ち続ける意味があるか（卓が生きていて、まだ誰か座っているか）。</summary>
    bool IsServerNextPhaseWaitAlive()
    {
        return m_NetworkBridge != null && m_NetworkBridge.IsNetworkTable &&
               m_NetworkBridge.Session.HasAnySeatedPlayer;
    }

    void EnsureServerBetConfirmationWatchers(ServerBetWindowState state, CancellationToken token)
    {
        int seatCount = Mathf.Min(state.WatchedSteamIds.Length, m_NetworkBridge.Session.SeatCount);
        for (int seat = 0; seat < seatCount; seat++)
        {
            SpaceCasino.Network.TableSeatState seatState = m_NetworkBridge.Session.GetSeat(seat);
            if (seatState.Occupant != SpaceCasino.Network.TableSeatOccupant.LocalOrRemotePlayer ||
                seatState.SteamId == 0)
            {
                state.WatchedSteamIds[seat] = 0;

                // ⚠️ 空いた席の確定状態は必ず落とすこと。残すと、次に座った人が
                //    まだ何もしていないのに「確定済み」として扱われ、勝手に回せてしまう。
                m_NetworkBridge.Session.ServerSetSeatBetConfirmed(seat, false);
                continue;
            }

            if (state.WatchedSteamIds[seat] == seatState.SteamId)
                continue;

            // 席の主が入れ替わったので、前の人の確定状態は引き継がせない
            m_NetworkBridge.Session.ServerSetSeatBetConfirmed(seat, false);

            state.WatchedSteamIds[seat] = seatState.SteamId;
            RunServerBetConfirmationWatcherAsync(seat, seatState.SteamId, state, token).Forget();
        }
    }

    async UniTask RunServerBetConfirmationWatcherAsync(
        int seat,
        ulong steamId,
        ServerBetWindowState state,
        CancellationToken token)
    {
        bool accepted = false;
        try
        {
            if (seat == m_NetworkBridge.LocalSeatIndex)
            {
                await m_NetworkBridge.ConsumeBetConfirmedAsync(seat, token);
            }
            else
            {
                long[] input = await m_NetworkBridge.ServerAwaitRemoteAsync(
                    seat, SpaceCasino.Network.RouletteDecisionType.BetConfirmed, token);
                if (input == null)
                    return;

                SpaceCasino.Network.TableSeatState currentSeat = m_NetworkBridge.Session.GetSeat(seat);
                if (currentSeat.SteamId != steamId ||
                    currentSeat.Occupant != SpaceCasino.Network.TableSeatOccupant.LocalOrRemotePlayer)
                    return;

                m_NetworkBridge.PublishBetConfirmed(seat);
                await m_NetworkBridge.ConsumeBetConfirmedAsync(seat, token);
            }

            accepted = true;
            if (seat == m_NetworkBridge.LocalSeatIndex)
                m_LocalBetAccepted = true;

            // 全クライアントへ「この席は確定済み」を配る（開始ボタンの活性判定に使う）
            m_NetworkBridge.Session.ServerSetSeatBetConfirmed(seat, true);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (!accepted && seat >= 0 && seat < state.WatchedSteamIds.Length &&
                state.WatchedSteamIds[seat] == steamId)
            {
                state.WatchedSteamIds[seat] = 0;
            }
        }
    }

    async UniTask RunNetworkDecisionConsumerLoopAsync(CancellationToken token)
    {
        try
        {
            while (m_NetworkBridge != null && m_NetworkBridge.IsNetworkTable)
            {
                await m_NetworkBridge.ConsumeSpinStartedAsync(token);
                CancellationToken presentationToken = m_PresentationSessionToken;
                m_IsNetworkRound = true;

                // 回り始めた時点でベットは締め切り。以降は掛け直せないし、離席もできない
                m_NetworkBetWindowClosed = true;
                if (IsLocalRouletteUiActive())
                {
                    m_EscapeAction?.Disable();
                    CameraManager.Instance?.UICanvasCtrl?.HideCancelPanel().Forget();
                }
                SetGuestPhysicsStreaming(true);

                // ⚠️ ホストに受理されないまま回り始めた場合は控えたチップを返す。
                //    返さないと、精算対象にならないベット分がそのまま失われる。
                if (m_LocalBetConfirmed && !m_LocalBetAccepted)
                    await RefundUnacceptedLocalBetAsync();

                SetNetworkPhaseText(m_RouletteSpinningText);

                int pocketNumber = await m_NetworkBridge.ConsumeSpinResultAsync(token);
                bool hasValidPocket = pocketNumber >= 0 && pocketNumber <= 36;

                // ⚠️ 当選番号が届いた時点でこのベットの行方は決まっている。以降は返金してはならない。
                //    精算演出の完了を待つと、その2.6秒の間に退出・切断が挟まって二重に増える。
                //    ただし「結果なし」(-1) は行方が決まっていない。中断・時間切れでホストが
                //    これを配ることがあるので、そのときは控えた掛け金を必ず返すこと。
                //    ラッチを先に立ててしまうと RefundPendingNetworkBetImmediate が閉じ、
                //    掛け金が配当も返金もされないまま消える。
                if (hasValidPocket)
                    m_LocalSettlementStarted = true;
                else
                    RefundPendingNetworkBetImmediate();

                if (IsCurrentPresentationSession(presentationToken))
                    await HideNetworkPhaseAsync();

                if (hasValidPocket && m_LocalBetAccepted && m_LocalBetConfirmed && IsLocalRouletteUiActive())
                {
                    await SettleWithPocketAsync(pocketNumber, networkTable: true, presentationToken: presentationToken);
                }
                else
                {
                    // ⚠️ 精算演出を通らずに終わる席にも必ず操作を返すこと。ESC とキャンセルパネルは
                    //    スピン開始時に畳んであり、戻す処理は精算演出の末尾にしか無い。
                    //    ここを通さないとカメラがスピン位置に固定され、強制終了以外に出口が無くなる。
                    await RestoreLocalControlAfterRoundAsync(presentationToken);
                }

                await m_NetworkBridge.ConsumeRoundEndAsync(token);
                ResetLocalNetworkRoundState();
                RestoreGuestPhysicsState();
                m_IsNetworkRound = false;
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            RestoreGuestPhysicsState();
            m_IsNetworkRound = false;
        }
    }

    async UniTaskVoid AwaitLocalBetAcceptanceAsync(int seat, CancellationToken token)
    {
        try
        {
            m_NetworkBridge.SubmitMyInput(
                SpaceCasino.Network.RouletteDecisionType.BetConfirmed, Array.Empty<long>());

            // ホスト自身の決定は権威ループが消費し、受理状態を反映する
            if (Mirror.NetworkServer.active)
                return;

            while (m_LocalBetConfirmed && !m_LocalBetAccepted &&
                   m_NetworkBridge != null && m_NetworkBridge.IsNetworkTable)
            {
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeoutCts.CancelAfter(TimeSpan.FromSeconds(0.5f));
                try
                {
                    await m_NetworkBridge.ConsumeBetConfirmedAsync(seat, timeoutCts.Token);
                    if (m_NetworkBridge.LocalSeatIndex == seat && m_LocalBetConfirmed)
                        m_LocalBetAccepted = true;
                    return;
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested)
                {
                    // ホスト側の待受開始前に届いたCommandは保持されないため、受理まで再送する
                    m_NetworkBridge.SubmitMyInput(
                        SpaceCasino.Network.RouletteDecisionType.BetConfirmed, Array.Empty<long>());
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>
    /// ベット確定後のスピン待ちUI。着席者全員の確定状況と自分がオーナーかどうかで表示を変え、
    /// 卓オーナーのときだけ「スタート」を押せるようにする。
    /// 自分のベット確定から、スピンが始まる（またはこの卓を離れる）まで回り続ける。
    /// </summary>
    async UniTaskVoid RunNetworkSpinWaitUiAsync(CancellationToken token)
    {
        if (m_IsNetworkSpinWaitUiActive) return;
        m_IsNetworkSpinWaitUiActive = true;

        try
        {
            if (!IsLocalRouletteUiActive()) return;

            // 表示グループ自体は呼び出し側（ToggleStartRouletteCamAsync）が出している。
            // ここで重ねて ShowGroup すると同じ CanvasGroup へ2本のTweenが走る
            ResolveNetworkPhaseText();

            // ⚠️ 待ちは時間無制限なので、この間は離席手段を必ず開けておくこと。
            //    ベット確定時に ESC とキャンセルパネルを両方畳んでいるため、
            //    ここで戻さないと「確定しない誰か1人」が卓の全員を閉じ込める。
            m_EscapeAction?.Enable();
            CameraManager.Instance?.UICanvasCtrl?.ShowCancelPanel(GetRouletteReleaseEvent()).Forget();

            while (m_NetworkBridge != null && m_NetworkBridge.IsNetworkTable &&
                   m_LocalBetConfirmed && !m_NetworkBetWindowClosed && IsLocalRouletteUiActive())
            {
                bool allConfirmed = m_NetworkBridge.AllSeatedBetConfirmed;
                bool isOwner = m_NetworkBridge.IsLocalSeatOwner;

                // ⚠️ 揃っていない間は要求済みラッチを落とすこと。ホスト側も同じ条件で
                //    溜まった要求を捨てるため、片側だけ立てっぱなしにすると
                //    「押したのに捨てられ、二度と押せない」状態が自己修復しない。
                if (!allConfirmed || !isOwner) m_HasRequestedOwnerSpin = false;

                if (!allConfirmed)
                    SetNetworkPhaseText(m_RouletteWaitingOthersText);
                else if (isOwner && !m_HasRequestedOwnerSpin)
                    SetNetworkPhaseText(m_RouletteOwnerCanStartText);
                else
                    SetNetworkPhaseText(m_RouletteWaitingOwnerText);

                // オーナーが押せるのは全員確定してから。既に要求済みなら押させない
                m_CanRequestOwnerSpin = allConfirmed && isOwner && !m_HasRequestedOwnerSpin;

                await UniTask.Yield(PlayerLoopTiming.Update, token);
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            // ⚠️ 要求済みラッチもここで必ず落とすこと。押した直後に離席すると
            //    ラッチだけが残り、次に着席したときスタートが押せなくなる。
            m_CanRequestOwnerSpin = false;
            m_HasRequestedOwnerSpin = false;
            m_IsNetworkSpinWaitUiActive = false;
        }
    }

    /// <summary>
    /// フェーズ表示の文言を差し替える。
    /// ⚠️ 自分がこの卓のUIを出しているときだけ書くこと。書き込み先は卓で共有している
    ///    TMP なので、着席していないクライアントが書くと戻す経路が無く残り続ける
    ///    （HideNetworkPhaseAsync は UI 非表示時に何もしない）。
    /// </summary>
    void SetNetworkPhaseText(TextDataSO textData)
    {
        if (!IsLocalRouletteUiActive()) return;

        ResolveNetworkPhaseText();
        if (m_NetworkPhaseText == null) return;

        // ⚠️ string.Format は通さない。翻訳文に波括弧が混ざると FormatException になり、
        //    毎フレーム呼ぶこのループが未処理例外で止まる（以後スタートが押せなくなる）。
        UIcanvasCtrl canvasCtrl = CameraManager.Instance?.UICanvasCtrl;
        LocalizationLanguage language = canvasCtrl != null ? canvasCtrl.CurrentLanguage : LocalizationLanguage.JP;
        string text = textData != null ? textData.GetText(language) : string.Empty;

        if (m_NetworkPhaseText.text != text)
            m_NetworkPhaseText.text = text;
    }

    void ResolveNetworkPhaseText()
    {
        if (m_NetworkPhaseText != null)
            return;

        RendererGroupAlpha phaseGroup = CameraManager.Instance?.ModelUICameraCtrl?.Roulette.StartRoulette;
        if (phaseGroup == null)
            return;

        m_NetworkPhaseText = phaseGroup.GetComponentsInChildren<TMP_Text>(true).FirstOrDefault();
        if (m_NetworkPhaseText != null)
            m_DefaultNetworkPhaseText = m_NetworkPhaseText.text;
    }

    async UniTask HideNetworkPhaseAsync()
    {
        if (!IsLocalRouletteUiActive())
            return;

        RendererGroupAlpha phaseGroup = CameraManager.Instance.ModelUICameraCtrl.Roulette.StartRoulette;
        await CameraManager.Instance.ModelUICameraCtrl.HideGroup(phaseGroup);
        if (m_NetworkPhaseText != null)
            m_NetworkPhaseText.text = m_DefaultNetworkPhaseText;
    }

    bool IsLocalRouletteUiActive()
    {
        return m_NetworkBridge != null && m_NetworkBridge.LocalSeatIndex >= 0 &&
               CameraManager.Instance?.UICanvasCtrl != null &&
               CameraManager.Instance.UICanvasCtrl.IsCasinoPlaying;
    }

    bool IsLocalRouletteResultUiActive()
    {
        // 通信の席判定は保ち、ソロではこの卓の着席セッションで表示の寿命を判定する。
        if (m_IsReleasing || m_InteractCts == null || m_InteractCts.IsCancellationRequested) return false;
        if (m_NetworkBridge != null && m_NetworkBridge.IsNetworkTable) return IsLocalRouletteUiActive();
        return CameraManager.Instance?.UICanvasCtrl?.IsCasinoPlaying == true &&
               CameraManager.Instance.ModelUICameraCtrl?.Roulette?.RouletteGroup?.activeInHierarchy == true;
    }

    bool IsCurrentPresentationSession(CancellationToken token)
    {
        return s_PresentationOwner == this && token.CanBeCanceled &&
               !token.IsCancellationRequested && token == m_PresentationSessionToken &&
               IsLocalRouletteResultUiActive();
    }

    /// <summary>
    /// この卓の演出音を鳴らしてよいか。
    /// ⚠️ ネットワーク卓ではホストが離席していても物理スピンを回す。無条件に鳴らすと、
    ///    卓を離れてカジノを歩いているホストにルーレットのSEが鳴り続ける。
    ///    ソロ卓（ネットワーク卓でない）では従来どおり常に鳴らすこと。
    /// ⚠️ 1フレーム1回だけ実評価する。判定は最終的に Steamworks の SteamUser.GetSteamID()
    ///    （P/Invoke）と SyncList の線形走査に落ちるが、この判定は毎フレームの転動SEと
    ///    ボールの衝突ごとに引かれる。
    /// </summary>
    bool ShouldPlayTableSe
    {
        get
        {
            if (m_TableSeAllowedFrame == Time.frameCount)
                return m_TableSeAllowedCache;

            m_TableSeAllowedFrame = Time.frameCount;
            m_TableSeAllowedCache =
                m_NetworkBridge == null || !m_NetworkBridge.IsNetworkTable || IsLocalRouletteUiActive();
            return m_TableSeAllowedCache;
        }
    }

    async UniTask RefundUnacceptedLocalBetAsync()
    {
        int refundChips = m_LocalConfirmedBetChips;

        // ⚠️ 加算とフラグの解除は await を挟まずに済ませること。表示更新を待っている間に
        //    RefundAllPendingNetworkBets（退出・切断経路）が走ると、同じ掛け金がもう一度返る。
        m_LocalBetConfirmed = false;
        m_LocalConfirmedBetChips = 0;

        if (refundChips <= 0 || m_PlayerData == null) return;

        m_PlayerData.StarChip += refundChips;
        Debug.Log("締め切りまでにベット確定が受理されなかったため、控除したチップを返却しました");
        await CameraManager.Instance.ModelUICameraCtrl.SetCurrentChipsHeldValue();
    }

    /// <summary>
    /// 精算演出を通らずにラウンドが終わったとき、カメラと操作をベット画面へ戻す。
    /// ⚠️ 戻す内容は <see cref="SettleWithPocketAsync"/> の末尾と揃えること。片方だけ直すと、
    ///    どちらかの経路で卓から出られなくなる。
    /// </summary>
    async UniTask RestoreLocalControlAfterRoundAsync(CancellationToken presentationToken)
    {
        if (!IsCurrentPresentationSession(presentationToken)) return;

        if (m_PlayerData != null && m_PlayerData.StarChip <= 0)
        {
            await ResetCameraPosition(true);
            if (!IsCurrentPresentationSession(presentationToken)) return;
            ReleaseObject();
            return;
        }

        await UniTask.WhenAll(
            ResetCameraPosition(),
            CameraManager.Instance.UICanvasCtrl.ShowCancelPanel(GetRouletteReleaseEvent()));
        if (!IsCurrentPresentationSession(presentationToken)) return;
        m_EscapeAction?.Enable();
        ResetBallPosAndTorque();
    }

    void ResetLocalNetworkRoundState()
    {
        m_NetworkBetWindowClosed = false;
        m_LocalBetConfirmed = false;
        m_LocalBetAccepted = false;
        m_LocalSettlementComplete = false;
        m_LocalSettlementStarted = false;
        m_LocalConfirmedBetChips = 0;
        m_CanRequestOwnerSpin = false;
        m_HasRequestedOwnerSpin = false;
    }

    void SetGuestPhysicsStreaming(bool enabled)
    {
        if (Mirror.NetworkServer.active || rb == null || ballRb == null)
            return;

        if (enabled)
        {
            if (m_GuestPhysicsOverridden)
                return;

            rb.isKinematic = true;
            ballRb.isKinematic = true;
            m_GuestPhysicsOverridden = true;
            return;
        }

        RestoreGuestPhysicsState();
    }

    void RestoreGuestPhysicsState()
    {
        if (!m_GuestPhysicsOverridden)
            return;

        if (rb != null) rb.isKinematic = m_WheelWasKinematic;
        if (ballRb != null) ballRb.isKinematic = m_BallWasKinematic;
        m_GuestPhysicsOverridden = false;
    }

    void Update()
    {
        if (!IsCurrentPresentationSession(m_PresentationSessionToken))
        {
            m_ReadyUiWasActive = false;
            if (m_BallRollSeDriven)
            {
                m_BallRollSeDriven = false;
                AudioManager.Instance?.StopRouletteBallRollSE();
            }
            return;
        }
        if (m_RoulettePhase != RoulettePhase.Bet)
        {
            m_ReadyUiWasActive = false;
            if (m_IsBallRolling)
            {
                // ⚠️ ネットワーク卓ではホストが離席していてもボールは転がる。卓に居ない側では
                //    鳴らさず、転動中に離席した場合は鳴っている音を止める。
                if (ShouldPlayTableSe)
                {
                    float normalizedSpeed = Mathf.Clamp01(ballRb.linearVelocity.magnitude / m_BallRollMaxSpeedReference);
                    AudioManager.Instance.UpdateRouletteBallRollSE(normalizedSpeed);
                    m_BallRollSeDriven = true;
                }
                else if (m_BallRollSeDriven)
                {
                    // ⚠️ 毎フレーム止めに行かないこと。StopRouletteBallRollSE はフェード用の Tween を
                    //    張り直すため、連呼すると OnComplete に到達せず AudioSource が永久に止まらない。
                    // ⚠️ 転動SEは卓ごとではなく全卓で1本の AudioSource を共有している。自分が鳴らした
                    //    ときだけ止めること。無条件に止めると、同時に回っている別の卓で着席している
                    //    プレイヤーの音を毎フレーム潰し合う。
                    m_BallRollSeDriven = false;
                    AudioManager.Instance?.StopRouletteBallRollSE();
                }
            }
            UpdateActiveDevice();
            ClearRouletteGamepadHint();
            UpdateRegionHighlight();
            return;
        }

        HandleHybridNavigation();

        bool hasBet = HasPositiveRouletteBet();
        if (!m_ReadyUiWasActive || hasBet != m_PrevHasBet)
        {
            m_ReadyUiWasActive = true;
            m_PrevHasBet = hasBet;
            var roulette = CameraManager.Instance.ModelUICameraCtrl.Roulette;
            SetReadyUiVisibility(roulette.Ready, hasBet);
        }

        if (on)
        {
            CameraManager.Instance.Casino_MainCameraCtrl.transform.position = camPos;
        }
    }

    #region ハイブリッドナビゲーション

    void SetReadyUiVisibility(RendererGroupAlpha ready, bool visible)
    {
        StopReadyUiTween();
        int version = m_ReadyUiVersion;
        if (visible) ready.gameObject.SetActive(true);
        m_ReadyFadeTween = DOTween.To(() => ready.Alpha, value => ready.Alpha = value,
                visible ? 1f : 0f, ModelUICameraCtrl.PlayCardUI.DISPLAY_DURATION)
            .SetEase(Ease.Linear).SetLink(gameObject)
            .OnComplete(() => { if (!visible && version == m_ReadyUiVersion) ready.gameObject.SetActive(false); });
    }

    void StopReadyUiTween()
    {
        ++m_ReadyUiVersion;
        m_ReadyFadeTween?.Kill();
        m_ReadyFadeTween = null;
    }

    void ResolveItemHighlight()
    {
        if (m_ItemHighlight != null)
        {
            CacheItemHighlightRenderers();
            return;
        }

        Transform direct = transform.Find("ItemHighlight");
        if (direct != null)
        {
            m_ItemHighlight = direct;
            CacheItemHighlightRenderers();
            return;
        }

        Transform[] children = GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < children.Length; i++)
        {
            if (children[i] != null && children[i].name == "ItemHighlight")
            {
                m_ItemHighlight = children[i];
                CacheItemHighlightRenderers();
                return;
            }
        }
    }

    void ResolveRegionHighlight()
    {
        if (m_RegionHighlight != null)
        {
            CacheRegionHighlightRenderers();
            return;
        }

        Transform direct = transform.Find("RegionHighlight");
        if (direct != null)
        {
            m_RegionHighlight = direct;
            CacheRegionHighlightRenderers();
            return;
        }

        Transform[] children = GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < children.Length; i++)
        {
            if (children[i] != null && children[i].name == "RegionHighlight")
            {
                m_RegionHighlight = children[i];
                CacheRegionHighlightRenderers();
                return;
            }
        }
    }

    void CacheItemHighlightRenderers()
    {
        if (m_ItemHighlight == null || m_CachedItemHighlight == m_ItemHighlight)
            return;

        m_CachedItemHighlight = m_ItemHighlight;
        m_ItemHighlightRenderers = m_ItemHighlight.GetComponentsInChildren<Renderer>(true);
    }

    void CacheRegionHighlightRenderers()
    {
        if (m_RegionHighlight == null || m_CachedRegionHighlight == m_RegionHighlight)
            return;

        m_CachedRegionHighlight = m_RegionHighlight;
        m_RegionHighlightRenderers = m_RegionHighlight.GetComponentsInChildren<Renderer>(true);
    }

    void RefreshBetAreas()
    {
        m_AllBetAreas.Clear();

        if (m_Hologram != null && m_Hologram.BetAreaGroup != null)
            AddBetAreasFrom(m_Hologram.BetAreaGroup.transform);

        if (m_BettingAreaParent != null)
            AddBetAreasFrom(m_BettingAreaParent);

        if (m_AllBetAreas.Count == 0)
            AddBetAreasFrom(transform);
    }

    void AddBetAreasFrom(Transform searchRoot)
    {
        if (searchRoot == null)
            return;

        BetArea[] areas = searchRoot.GetComponentsInChildren<BetArea>(true);
        for (int i = 0; i < areas.Length; i++)
        {
            if (areas[i] != null && !m_AllBetAreas.Contains(areas[i]))
                m_AllBetAreas.Add(areas[i]);
        }
    }

    void UpdateActiveDevice()
    {
        if (Keyboard.current != null && Keyboard.current.anyKey.wasPressedThisFrame)
        {
            ActivateKeyboardMouseDevice();
            return;
        }

        // マウス操作を検出（移動または左クリック）
        if (Mouse.current != null)
        {
            if (Mouse.current.delta.ReadValue().sqrMagnitude > 0f ||
                Mouse.current.leftButton.wasPressedThisFrame)
            {
                ActivateKeyboardMouseDevice();
                return;
            }
        }

        // ゲームパッド操作を検出（スティックがデッドゾーンを超えた、または何らかのボタンが押された）
        Gamepad pad = Gamepad.current;
        if (pad != null)
        {
            float deadzoneSqr = m_UiNavigationDeadzone * m_UiNavigationDeadzone;
            Vector2 leftStick = pad.leftStick.ReadValue();
            Vector2 dpad = pad.dpad.ReadValue();
            Vector2 rightStick = pad.rightStick.ReadValue();

            if (leftStick.sqrMagnitude > deadzoneSqr ||
                dpad.sqrMagnitude > deadzoneSqr ||
                rightStick.sqrMagnitude > deadzoneSqr ||
                AnyGamepadButtonPressedThisFrame(pad))
            {
                ActivateGamepadDevice();
                return;
            }
        }
    }

    void ActivateKeyboardMouseDevice()
    {
        SetActiveDevice(ActiveDevice.Mouse);

        if (m_RoulettePhase == RoulettePhase.Bet)
        {
            if (m_FocusZone == FocusZone.ActionButton)
                SetFocusZone(GetActionButtonReturnZoneOrDefault());
        }
    }

    void ActivateGamepadDevice()
    {
        bool changed = m_CurrentDevice != ActiveDevice.Gamepad;
        SetActiveDevice(ActiveDevice.Gamepad);

        if (changed && m_RoulettePhase == RoulettePhase.Bet)
        {
            if (m_FocusZone == FocusZone.ActionButton)
                SetFocusZone(GetActionButtonReturnZoneOrDefault());
        }
    }

    void SetActiveDevice(ActiveDevice nextDevice)
    {
        if (m_CurrentDevice == nextDevice)
            return;

        m_CurrentDevice = nextDevice;
        ClearRouletteActionHover();
        ResetRouletteNavigationRepeatState();
        UpdateRouletteGamepadHint(m_FocusZone);
    }

    FocusZone GetActionButtonReturnZoneOrDefault()
    {
        return m_ActionButtonReturnZone == FocusZone.ActionButton ? FocusZone.HologramBoard : m_ActionButtonReturnZone;
    }

    void SetRouletteReadyScaleSuppressed(bool suppressed)
    {
        var model = CameraManager.Instance?.ModelUICameraCtrl;
        var readyTrigger = model?.Roulette?.ReadyET;
        if (model == null || readyTrigger == null)
            return;

        model.SetButtonScaleAnimationSuppressed(readyTrigger.gameObject, suppressed);
    }

    bool AnyGamepadButtonPressedThisFrame(Gamepad pad)
    {
        return pad.buttonSouth.wasPressedThisFrame ||
               pad.buttonEast.wasPressedThisFrame ||
               pad.buttonWest.wasPressedThisFrame ||
               pad.buttonNorth.wasPressedThisFrame ||
               pad.startButton.wasPressedThisFrame ||
               pad.selectButton.wasPressedThisFrame ||
               pad.leftShoulder.wasPressedThisFrame ||
               pad.rightShoulder.wasPressedThisFrame ||
               pad.leftTrigger.wasPressedThisFrame ||
               pad.rightTrigger.wasPressedThisFrame ||
               pad.leftStickButton.wasPressedThisFrame ||
               pad.rightStickButton.wasPressedThisFrame ||
               pad.dpad.up.wasPressedThisFrame ||
               pad.dpad.down.wasPressedThisFrame ||
               pad.dpad.left.wasPressedThisFrame ||
               pad.dpad.right.wasPressedThisFrame;
    }

    void HandleHybridNavigation()
    {
        UpdateActiveDevice();
        ResolveItemHighlight();
        ResolveRegionHighlight();

        Gamepad pad = Gamepad.current;
        float deadzoneSqr = m_UiNavigationDeadzone * m_UiNavigationDeadzone;

        // 右スティックでゾーン切替（既存のしきい値は維持）
        if (pad != null)
        {
            Vector2 rightStick = pad.rightStick.ReadValue();
            bool rightActive = rightStick.sqrMagnitude > deadzoneSqr;
            if (rightActive)
            {
                Vector2 zoneDirection = Mathf.Abs(rightStick.x) >= Mathf.Abs(rightStick.y)
                    ? new Vector2(rightStick.x >= 0f ? 1f : -1f, 0f)
                    : new Vector2(0f, rightStick.y >= 0f ? 1f : -1f);

                if (ShouldProcessRepeatedNavigation(zoneDirection, ref m_LastZoneNavigationDirection, ref m_NextZoneNavigationTime))
                {
                    if (Mathf.Abs(zoneDirection.x) > 0f)
                        MoveFocusZone(zoneDirection.x > 0f ? 1 : -1);
                    else
                        MoveFocusZoneVertical(zoneDirection.y);
                }
            }
            else
            {
                ResetRepeatedNavigation(ref m_LastZoneNavigationDirection, ref m_NextZoneNavigationTime);
            }
        }

        // フォーカスゾーンが切り替わったらEventSystemの選択状態を制御
        if (m_FocusZone != m_PreviousFocusZone)
        {
            ApplyFocusZoneChanged();
        }

        if (m_FocusZone == FocusZone.HologramBoard)
        {
            // HologramBoard中は常にEventSystemのフォーカスを無効化
            EventSystem.current?.SetSelectedGameObject(null);

            // ── デバイスに応じてハイライトと入力処理を完全分岐 ──
            if (m_CurrentDevice == ActiveDevice.Mouse)
            {
                // マウス操作時：マウス追従ハイライト & クリック
                UpdateHighlightViaMouse();

                if (Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame)
                {
                    HandleMouseBetClick();
                }
            }
            else // ActiveDevice.Gamepad
            {
                // ゲームパッド操作時：スナップ移動 & 選択ハイライト固定
                if (pad != null)
                {
                    Vector2 primaryNavigation = ReadPrimaryNavigation(pad);
                    bool leftActive = primaryNavigation.sqrMagnitude > deadzoneSqr;

                    if (leftActive)
                    {
                        Vector2 snapDirection = GetNavigationRepeatKey(primaryNavigation, false, false);
                        if (ShouldProcessRepeatedNavigation(snapDirection, ref m_LastSnapNavigationDirection, ref m_NextSnapNavigationTime))
                            SnapToAdjacentBetArea(snapDirection);
                    }
                    else
                    {
                        ResetRepeatedNavigation(ref m_LastSnapNavigationDirection, ref m_NextSnapNavigationTime);
                    }
                }

                UpdateHighlightToCurrentBetArea();

                // 決定（Aボタン）
                if (pad != null && pad.buttonSouth.wasPressedThisFrame)
                    SubmitCurrentBetArea();
            }
        }
        else if (m_FocusZone == FocusZone.BetDisplay)
        {
            // ItemHighlight は常に非表示
            HideItemHighlight();

            // ゲームパッド時はリスト移動を行う（マウスでは何もしない）
            if (m_CurrentDevice == ActiveDevice.Gamepad && pad != null)
            {
                Vector2 primaryNavigation = ReadPrimaryNavigation(pad);
                bool leftActive = primaryNavigation.sqrMagnitude > deadzoneSqr;

                if (leftActive)
                {
                    Vector2 listDirection = Mathf.Abs(primaryNavigation.x) > Mathf.Abs(primaryNavigation.y)
                        ? new Vector2(primaryNavigation.x >= 0f ? 1f : -1f, 0f)
                        : new Vector2(0f, primaryNavigation.y >= 0f ? 1f : -1f);
                    if (ShouldProcessRepeatedNavigation(listDirection, ref m_LastListNavigationDirection, ref m_NextListNavigationTime))
                    {
                        if (Mathf.Abs(listDirection.x) > 0f)
                            AdjustBetDisplayAmount(listDirection.x, pad);
                        else
                            MoveBetDisplayFocus(listDirection.y);
                    }
                }
                else
                {
                    ResetRepeatedNavigation(ref m_LastListNavigationDirection, ref m_NextListNavigationTime);
                }
            }

            // 決定（Aボタン）
            if (pad != null && pad.buttonSouth.wasPressedThisFrame)
            {
                SetFocusZone(FocusZone.HologramBoard);
            }
        }
        else // m_FocusZone == FocusZone.ActionButton
        {
            HideItemHighlight();
            m_BetListUI?.ClearFocus();

            if (pad != null)
            {
                Vector2 primaryNavigation = ReadPrimaryNavigation(pad);
                bool upActive = primaryNavigation.sqrMagnitude > deadzoneSqr &&
                                primaryNavigation.y > 0f &&
                                Mathf.Abs(primaryNavigation.y) >= Mathf.Abs(primaryNavigation.x);
                if (upActive)
                {
                    Vector2 upDirection = new Vector2(0f, 1f);
                    if (ShouldProcessRepeatedNavigation(upDirection, ref m_LastListNavigationDirection, ref m_NextListNavigationTime))
                        MoveFocusZoneVertical(1f);
                }
                else
                {
                    ResetRepeatedNavigation(ref m_LastListNavigationDirection, ref m_NextListNavigationTime);
                }
            }

            if (m_FocusZone != FocusZone.ActionButton)
            {
                UpdateRegionHighlight();
                return;
            }

            if (pad != null && pad.buttonSouth.wasPressedThisFrame)
            {
                SubmitVisibleRouletteActionTarget();
                return;
            }

            SelectVisibleRouletteActionTarget();
        }

        UpdateRegionHighlight();
    }

    void SetFocusZone(FocusZone nextZone)
    {
        if (m_FocusZone == nextZone)
        {
            if (nextZone == FocusZone.HologramBoard)
                EventSystem.current?.SetSelectedGameObject(null);
            else if (nextZone == FocusZone.ActionButton)
                SelectVisibleRouletteActionTarget();
            return;
        }

        if (nextZone == FocusZone.ActionButton && m_FocusZone != FocusZone.ActionButton)
        {
            m_ActionButtonReturnZone = m_FocusZone == FocusZone.BetDisplay ? FocusZone.BetDisplay : FocusZone.HologramBoard;
            m_ActionButtonReturnBetItem = m_FocusZone == FocusZone.BetDisplay ? m_BetListUI?.GetCurrentFocusedItem() : null;
        }
        else if (nextZone == FocusZone.HologramBoard)
        {
            m_ActionButtonReturnBetItem = null;
        }

        m_FocusZone = nextZone;
        ApplyFocusZoneChanged();
    }

    void MoveFocusZone(int direction)
    {
        FocusZone next = GetNextFocusZone(m_FocusZone, direction);
        SetFocusZone(next);
    }

    void MoveFocusZoneVertical(float vertical)
    {
        if (vertical > 0f)
        {
            if (m_FocusZone == FocusZone.ActionButton)
                ClearRouletteActionHover();

            SetFocusZone(m_FocusZone == FocusZone.ActionButton ? m_ActionButtonReturnZone : FocusZone.HologramBoard);
            return;
        }

        if (GetVisibleRouletteActionTarget() != null)
            SetFocusZone(FocusZone.ActionButton);
    }

    FocusZone GetNextFocusZone(FocusZone current, int direction)
    {
        if (direction == 0)
            return current;

        bool hasBetDisplay = m_BetListUI != null && m_BetListUI.ChipCounts.Count > 0;
        bool hasActionButton = GetVisibleRouletteActionTarget() != null;

        if (direction > 0)
        {
            if (current == FocusZone.HologramBoard)
                return hasBetDisplay ? FocusZone.BetDisplay : (hasActionButton ? FocusZone.ActionButton : FocusZone.HologramBoard);
            if (current == FocusZone.BetDisplay)
                return hasActionButton ? FocusZone.ActionButton : FocusZone.BetDisplay;
            return FocusZone.ActionButton;
        }

        if (current == FocusZone.ActionButton)
            return hasBetDisplay ? FocusZone.BetDisplay : FocusZone.HologramBoard;
        if (current == FocusZone.BetDisplay)
            return FocusZone.HologramBoard;
        return FocusZone.HologramBoard;
    }

    void ApplyFocusZoneChanged()
    {
        m_PreviousFocusZone = m_FocusZone;
        ResetRepeatedNavigation(ref m_LastSnapNavigationDirection, ref m_NextSnapNavigationTime);
        ResetRepeatedNavigation(ref m_LastListNavigationDirection, ref m_NextListNavigationTime);

        if (m_FocusZone == FocusZone.ActionButton && GetVisibleRouletteActionTarget() == null)
            m_FocusZone = m_BetListUI != null && m_BetListUI.ChipCounts.Count > 0 ? FocusZone.BetDisplay : FocusZone.HologramBoard;

        if (m_FocusZone == FocusZone.HologramBoard)
        {
            UpdateRouletteGamepadHint(m_FocusZone);
            ClearRouletteActionHover();
            EventSystem.current?.SetSelectedGameObject(null);
            m_BetListUI?.ClearFocus();
            if (m_CurrentDevice == ActiveDevice.Gamepad)
                EnsureCurrentBetArea();
            UpdateHighlightToCurrentBetArea();
            return;
        }

        if (m_FocusZone == FocusZone.BetDisplay)
        {
            UpdateRouletteGamepadHint(m_FocusZone);
            ClearRouletteActionHover();
            HideItemHighlight();
            FocusBetDisplayCurrentItem();
            return;
        }

        UpdateRouletteGamepadHint(m_FocusZone);
        HideItemHighlight();
        m_BetListUI?.ClearFocus();
        SelectVisibleRouletteActionTarget();
    }

    void UpdateRouletteGamepadHint(FocusZone zone)
    {
        var roulette = CameraManager.Instance?.ModelUICameraCtrl?.Roulette;
        if (roulette?.GamepadHintText == null)
            return;

        if (m_CurrentDevice != ActiveDevice.Gamepad || m_RoulettePhase != RoulettePhase.Bet)
        {
            roulette.GamepadHintText.text = string.Empty;
            return;
        }

        roulette.GamepadHintText.text = zone switch
        {
            FocusZone.HologramBoard => "(右スティック) ベット欄へ",
            FocusZone.BetDisplay => "(右スティック) Readyへ / (十字キー) 金額調整",
            FocusZone.ActionButton => "(A) 決定",
            _ => string.Empty,
        };
    }

    void ClearRouletteGamepadHint()
    {
        var roulette = CameraManager.Instance?.ModelUICameraCtrl?.Roulette;
        if (roulette?.GamepadHintText != null)
            roulette.GamepadHintText.text = string.Empty;
    }

    void FocusBetDisplayCurrentItem()
    {
        if (m_BetListUI == null)
        {
            EventSystem.current?.SetSelectedGameObject(null);
            return;
        }

        if (m_BetListUI.GetCurrentFocusedItem() == null)
        {
            if (m_ActionButtonReturnBetItem != null && m_ActionButtonReturnBetItem.gameObject.activeInHierarchy)
                m_ActionButtonReturnBetItem.FocusInput();
            else
                m_BetListUI.TryMoveFocusDown();
        }

        BetEntryItem focusedItem = m_BetListUI.GetCurrentFocusedItem();
        EventSystem.current?.SetSelectedGameObject(focusedItem != null ? focusedItem.gameObject : null);
    }

    void MoveBetDisplayFocus(float vertical)
    {
        if (m_BetListUI == null)
            return;

        bool moved = vertical > 0f ? m_BetListUI.TryMoveFocusUp() : m_BetListUI.TryMoveFocusDown();
        if (moved)
            FocusBetDisplayCurrentItem();
    }

    void AdjustBetDisplayAmount(float horizontal, Gamepad pad)
    {
        if (m_BetListUI == null)
            return;

        if (m_BetListUI.GetCurrentFocusedItem() == null)
            FocusBetDisplayCurrentItem();

        int step = GetBetDisplayAdjustmentStep(pad);
        m_BetListUI.TryAdjustFocusedBet(horizontal > 0f ? step : -step);
    }

    int GetBetDisplayAdjustmentStep(Gamepad pad)
    {
        if (pad == null)
            return 1;

        if (pad.leftTrigger.ReadValue() > 0.5f)
            return 10000;
        if (pad.leftShoulder.isPressed)
            return 1000;
        if (pad.rightTrigger.ReadValue() > 0.5f)
            return 100;
        if (pad.rightShoulder.isPressed)
            return 10;

        return 1;
    }

    Vector2 GetNavigationRepeatKey(Vector2 input, bool horizontalOnly, bool verticalOnly)
    {
        if (input.sqrMagnitude <= 0.0001f)
            return Vector2.zero;

        if (horizontalOnly)
            return new Vector2(input.x >= 0f ? 1f : -1f, 0f);

        if (verticalOnly)
            return new Vector2(0f, input.y >= 0f ? 1f : -1f);

        float absX = Mathf.Abs(input.x);
        float absY = Mathf.Abs(input.y);
        if (absX > absY * 1.5f)
            return new Vector2(input.x >= 0f ? 1f : -1f, 0f);
        if (absY > absX * 1.5f)
            return new Vector2(0f, input.y >= 0f ? 1f : -1f);

        return new Vector2(input.x >= 0f ? 1f : -1f, input.y >= 0f ? 1f : -1f);
    }

    bool ShouldProcessRepeatedNavigation(Vector2 direction, ref Vector2 lastDirection, ref float nextTime)
    {
        if (direction == Vector2.zero)
        {
            ResetRepeatedNavigation(ref lastDirection, ref nextTime);
            return false;
        }

        if (direction != lastDirection)
        {
            lastDirection = direction;
            nextTime = 0f;
        }

        if (Time.unscaledTime < nextTime)
            return false;

        nextTime = Time.unscaledTime + (nextTime <= 0f ? m_UiNavigationRepeatDelay : m_UiNavigationRepeatInterval);
        return true;
    }

    void ResetRepeatedNavigation(ref Vector2 lastDirection, ref float nextTime)
    {
        lastDirection = Vector2.zero;
        nextTime = 0f;
    }

    void ResetRouletteNavigationRepeatState()
    {
        ResetRepeatedNavigation(ref m_LastSnapNavigationDirection, ref m_NextSnapNavigationTime);
        ResetRepeatedNavigation(ref m_LastListNavigationDirection, ref m_NextListNavigationTime);
        ResetRepeatedNavigation(ref m_LastZoneNavigationDirection, ref m_NextZoneNavigationTime);
    }

    Vector2 ReadPrimaryNavigation(Gamepad pad)
    {
        if (pad == null)
            return Vector2.zero;

        Vector2 dpad = pad.dpad.ReadValue();
        if (dpad.sqrMagnitude > 0.0001f)
            return dpad;

        return pad.leftStick.ReadValue();
    }

    GameObject GetVisibleRouletteActionTarget()
    {
        if (!HasPositiveRouletteBet())
            return null;

        var roulette = CameraManager.Instance?.ModelUICameraCtrl?.Roulette;
        if (roulette == null)
            return null;

        if (IsRendererGroupVisible(roulette.Ready) && roulette.ReadyET != null)
            return roulette.ReadyET.gameObject;

        return null;
    }

    bool IsRendererGroupVisible(RendererGroupAlpha group)
    {
        return group != null &&
               group.gameObject.activeInHierarchy &&
               group.TotalAlpha > 0.01f;
    }

    bool HasPositiveRouletteBet()
    {
        if (m_BetListUI == null)
            return false;

        foreach (int chipCount in m_BetListUI.ChipCounts.Values)
        {
            if (chipCount > 0)
                return true;
        }

        return false;
    }

    void SelectVisibleRouletteActionTarget()
    {
        GameObject target = GetVisibleRouletteActionTarget();
        if (target == null)
        {
            ClearRouletteActionHover();
            EventSystem.current?.SetSelectedGameObject(null);
            return;
        }

        EventSystem.current?.SetSelectedGameObject(null);
        SetRouletteActionHover(target);
    }

    void RegisterClearBetsButton()
    {
        if (m_ClearBetsButton == null)
            return;

        if (!m_ClearBetsButton.TryGetComponent<EventTrigger>(out var trigger))
            trigger = m_ClearBetsButton.AddComponent<EventTrigger>();

        trigger.triggers ??= new List<EventTrigger.Entry>();
        trigger.triggers.RemoveAll(e => e.eventID == EventTriggerType.PointerClick);

        EventTrigger.Entry entry = new EventTrigger.Entry { eventID = EventTriggerType.PointerClick };
        entry.callback.AddListener(_ =>
        {
            if (m_RoulettePhase == RoulettePhase.Bet) m_BetListUI?.ClearAllBets();
        });
        trigger.triggers.Add(entry);
    }

    void SubmitVisibleRouletteActionTarget()
    {
        GameObject target = GetVisibleRouletteActionTarget();
        if (target == null)
            return;

        PointerEventData pointerData = CreateRouletteActionPointerEventData(target);
        m_AllowRouletteReadySubmitThisFrame = true;
        try
        {
            ExecuteEvents.Execute(target, pointerData, ExecuteEvents.pointerDownHandler);
            ExecuteEvents.Execute(target, pointerData, ExecuteEvents.pointerUpHandler);
            ExecuteEvents.Execute(target, pointerData, ExecuteEvents.pointerClickHandler);
        }
        finally
        {
            m_AllowRouletteReadySubmitThisFrame = false;
        }
    }

    void SetRouletteActionHover(GameObject target)
    {
        if (m_ActiveRouletteActionHoverTarget == target)
            return;

        ClearRouletteActionHover();
        if (target == null)
            return;

        PointerEventData pointerData = CreateRouletteActionPointerEventData(target);
        ExecuteEvents.Execute(target, pointerData, ExecuteEvents.pointerEnterHandler);
        m_ActiveRouletteActionHoverTarget = target;
    }

    void ClearRouletteActionHover()
    {
        if (m_ActiveRouletteActionHoverTarget == null)
            return;

        GameObject target = m_ActiveRouletteActionHoverTarget;
        m_ActiveRouletteActionHoverTarget = null;

        if (target != null && target.activeInHierarchy)
            ExecuteEvents.Execute(target, CreateRouletteActionPointerEventData(target), ExecuteEvents.pointerExitHandler);
    }

    PointerEventData CreateRouletteActionPointerEventData(GameObject target)
    {
        EventSystem eventSystem = EventSystem.current;
        PointerEventData pointerData = new PointerEventData(eventSystem);
        pointerData.pointerEnter = target;
        pointerData.pointerPress = target;
        pointerData.rawPointerPress = target;
        pointerData.button = PointerEventData.InputButton.Left;

        Camera cam = CameraManager.Instance?.Casino_MainCameraCtrl?.MainCamera;
        pointerData.position = cam != null
            ? cam.WorldToScreenPoint(target.transform.position)
            : new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
        pointerData.pointerCurrentRaycast = new RaycastResult { gameObject = target };
        return pointerData;
    }

    void UpdateRegionHighlight()
    {
        ResolveRegionHighlight();
        if (m_RegionHighlight == null)
            return;

        if (m_CurrentDevice != ActiveDevice.Gamepad)
        {
            HideRegionHighlight();
            return;
        }

        if (m_RoulettePhase == RoulettePhase.Bet && m_FocusZone == FocusZone.ActionButton)
        {
            HideRegionHighlight();
            return;
        }

        Transform target = GetCurrentRegionHighlightTarget();
        if (target == null || !target.gameObject.activeInHierarchy)
        {
            HideRegionHighlight();
            return;
        }

        if (!TryGetRegionHighlightFrame(target, out Vector3 center, out Quaternion rotation, out Vector3 worldSize, out Vector3 normal))
        {
            HideRegionHighlight();
            return;
        }

        m_RegionHighlight.gameObject.SetActive(true);
        RestoreRegionHighlightRenderers();
        m_RegionHighlight.SetPositionAndRotation(center + normal * REGION_HIGHLIGHT_SURFACE_OFFSET, GetRegionHighlightRotation(rotation));
        SetWorldScale(m_RegionHighlight, worldSize);
        ApplyHighlightShaderAspect(m_RegionHighlightRenderers, worldSize);
    }

    Transform GetCurrentRegionHighlightTarget()
    {
        if (m_RoulettePhase == RoulettePhase.Bet)
            return GetRegionHighlightTarget();

        return GetSelectedRouletteNavigationTarget();
    }

    Transform GetRegionHighlightTarget()
    {
        if (m_FocusZone == FocusZone.HologramBoard)
            return m_Hologram != null && m_Hologram.BetAreaGroup != null ? m_Hologram.BetAreaGroup.transform : null;

        if (m_FocusZone == FocusZone.BetDisplay)
            return m_BetListUI != null ? m_BetListUI.transform : (m_Hologram != null && m_Hologram.DisplayGroup != null ? m_Hologram.DisplayGroup.transform : null);

        GameObject actionTarget = GetVisibleRouletteActionTarget();
        return actionTarget != null ? actionTarget.transform : null;
    }

    Transform GetSelectedRouletteNavigationTarget()
    {
        if (CameraManager.Instance?.UICanvasCtrl == null || !CameraManager.Instance.UICanvasCtrl.IsCasinoPlaying)
            return null;

        var roulette = CameraManager.Instance?.ModelUICameraCtrl?.Roulette;
        if (roulette == null || roulette.RouletteGroup == null || !roulette.RouletteGroup.activeInHierarchy)
            return null;

        GameObject selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
        if (selected == null)
            return null;

        if (IsSelectedRouletteNavigationTarget(selected, roulette.BetET, roulette.Bet) ||
            IsSelectedRouletteNavigationTarget(selected, roulette.ReadyET, roulette.Ready) ||
            IsSelectedRouletteNavigationTarget(selected, roulette.StartRouletteET, roulette.StartRoulette))
        {
            return selected.transform;
        }

        return null;
    }

    bool IsSelectedRouletteNavigationTarget(GameObject selected, EventTrigger trigger, RendererGroupAlpha group)
    {
        if (selected == null || trigger == null || group == null || !IsRendererGroupVisible(group))
            return false;

        Transform selectedTransform = selected.transform;
        Transform triggerTransform = trigger.transform;
        return selectedTransform == triggerTransform || selectedTransform.IsChildOf(triggerTransform);
    }

    bool TryGetRegionHighlightFrame(Transform target, out Vector3 center, out Quaternion rotation, out Vector3 worldSize, out Vector3 normal)
    {
        center = Vector3.zero;
        rotation = Quaternion.identity;
        worldSize = Vector3.zero;
        normal = Vector3.forward;

        if (target == null)
            return false;

        RectTransform rect = target as RectTransform;
        if (rect != null)
            return TryGetRectRegionHighlightFrame(rect, out center, out rotation, out worldSize, out normal);

        return TryGetRendererRegionHighlightFrame(target, out center, out rotation, out worldSize, out normal);
    }

    bool TryGetRectRegionHighlightFrame(RectTransform rect, out Vector3 center, out Quaternion rotation, out Vector3 worldSize, out Vector3 normal)
    {
        Vector3[] corners = new Vector3[4];
        rect.GetWorldCorners(corners);

        center = (corners[0] + corners[1] + corners[2] + corners[3]) * 0.25f;
        normal = GetVisibleNormal(rect.rotation, center);
        Vector3 up = rect.rotation * Vector3.up;
        if (Mathf.Abs(Vector3.Dot(normal, up.normalized)) > 0.98f)
            up = rect.rotation * Vector3.right;

        rotation = Quaternion.LookRotation(normal, up);
        float width = Vector3.Distance(corners[0], corners[3]);
        float height = Vector3.Distance(corners[0], corners[1]);
        worldSize = new Vector3(
            Mathf.Max(width + REGION_HIGHLIGHT_PADDING, REGION_HIGHLIGHT_MIN_SURFACE_SIZE),
            Mathf.Max(height + REGION_HIGHLIGHT_PADDING, REGION_HIGHLIGHT_MIN_SURFACE_SIZE),
            REGION_HIGHLIGHT_THICKNESS);
        return true;
    }

    bool TryGetRendererRegionHighlightFrame(Transform target, out Vector3 center, out Quaternion rotation, out Vector3 worldSize, out Vector3 normal)
    {
        Renderer[] renderers = target.GetComponentsInChildren<Renderer>(false);
        Bounds bounds = new Bounds(target.position, Vector3.zero);
        bool hasBounds = false;

        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer renderer = renderers[i];
            if (renderer == null || !renderer.enabled || IsHighlightRenderer(renderer))
                continue;

            if (!hasBounds)
            {
                bounds = renderer.bounds;
                hasBounds = true;
            }
            else
            {
                bounds.Encapsulate(renderer.bounds);
            }
        }

        if (!hasBounds)
        {
            center = target.position;
            normal = GetVisibleNormal(target.rotation, center);
            Vector3 up = target.rotation * Vector3.up;
            rotation = Quaternion.LookRotation(normal, up);
            worldSize = new Vector3(1f, 1f, REGION_HIGHLIGHT_THICKNESS);
            return true;
        }

        center = bounds.center;
        normal = GetVisibleNormal(target.rotation, center);
        Vector3 targetUp = target.rotation * Vector3.up;
        if (Mathf.Abs(Vector3.Dot(normal, targetUp.normalized)) > 0.98f)
            targetUp = target.rotation * Vector3.right;

        rotation = Quaternion.LookRotation(normal, targetUp);
        worldSize = GetProjectedBoundsSize(bounds, rotation);
        worldSize = new Vector3(
            Mathf.Max(worldSize.x + REGION_HIGHLIGHT_PADDING, REGION_HIGHLIGHT_MIN_SURFACE_SIZE),
            Mathf.Max(worldSize.y + REGION_HIGHLIGHT_PADDING, REGION_HIGHLIGHT_MIN_SURFACE_SIZE),
            REGION_HIGHLIGHT_THICKNESS);
        return true;
    }

    Vector3 GetProjectedBoundsSize(Bounds bounds, Quaternion rotation)
    {
        Vector3 right = rotation * Vector3.right;
        Vector3 up = rotation * Vector3.up;
        Vector3 forward = rotation * Vector3.forward;
        Vector3 center = bounds.center;
        Vector3 extents = bounds.extents;

        float minX = float.PositiveInfinity;
        float maxX = float.NegativeInfinity;
        float minY = float.PositiveInfinity;
        float maxY = float.NegativeInfinity;
        float minZ = float.PositiveInfinity;
        float maxZ = float.NegativeInfinity;

        for (int x = -1; x <= 1; x += 2)
        for (int y = -1; y <= 1; y += 2)
        for (int z = -1; z <= 1; z += 2)
        {
            Vector3 corner = center + Vector3.Scale(extents, new Vector3(x, y, z));
            Vector3 offset = corner - center;
            float px = Vector3.Dot(offset, right);
            float py = Vector3.Dot(offset, up);
            float pz = Vector3.Dot(offset, forward);
            minX = Mathf.Min(minX, px);
            maxX = Mathf.Max(maxX, px);
            minY = Mathf.Min(minY, py);
            maxY = Mathf.Max(maxY, py);
            minZ = Mathf.Min(minZ, pz);
            maxZ = Mathf.Max(maxZ, pz);
        }

        return new Vector3(maxX - minX, maxY - minY, maxZ - minZ);
    }

    Vector3 GetVisibleNormal(Quaternion sourceRotation, Vector3 center)
    {
        Vector3 result = sourceRotation * -Vector3.forward;
        Camera cam = CameraManager.Instance?.Casino_MainCameraCtrl?.MainCamera;
        if (cam != null && Vector3.Dot(result, cam.transform.position - center) < 0f)
            result = -result;

        return result.normalized;
    }

    Quaternion GetRegionHighlightRotation(Quaternion frameRotation)
    {
        return frameRotation * Quaternion.Euler(0f, 180f, 0f);
    }

    bool IsHighlightRenderer(Renderer renderer)
    {
        if (renderer == null)
            return false;

        Transform rendererTransform = renderer.transform;
        return (m_ItemHighlight != null && rendererTransform.IsChildOf(m_ItemHighlight)) ||
               (m_RegionHighlight != null && rendererTransform.IsChildOf(m_RegionHighlight));
    }

    void HideRegionHighlight()
    {
        if (m_RegionHighlight != null)
            m_RegionHighlight.gameObject.SetActive(false);
    }

    void RestoreRegionHighlightRenderers()
    {
        if (m_RegionHighlight == null)
            return;

        CacheRegionHighlightRenderers();
        for (int i = 0; i < m_RegionHighlightRenderers.Length; i++)
        {
            if (m_RegionHighlightRenderers[i] != null)
                m_RegionHighlightRenderers[i].enabled = true;
        }
    }

    void HandleMouseBetClick()
    {
        if (GameUiBetCanvas != null && GameUiBetCanvas.IsVisible)
        {
            GameUiBetCanvas.CommitOutsideClick();
            return;
        }
        BetArea clickedArea = RaycastBetArea();
        if (clickedArea != null)
        {
            m_CurrentBetArea = clickedArea;
            SubmitBetArea(clickedArea);
        }
        else
        {
            m_BetListUI?.ClearFocus();
        }
    }

    void UpdateHighlightViaMouse()
    {
        if (GameUiBetCanvas != null && GameUiBetCanvas.IsVisible)
        {
            HideItemHighlight();
            return;
        }
        if (TryGetBetAreaPoint(out BetArea area, out Vector3 point, out Vector3 normal))
        {
            m_CurrentBetArea = area;
            ApplyItemHighlight(area, point, normal);
        }
        else
        {
            m_CurrentBetArea = GetDefaultBetArea();
            UpdateHighlightToCurrentBetArea();
        }
    }

    void UpdateHighlightToCurrentBetArea()
    {
        if (GameUiBetCanvas != null && GameUiBetCanvas.IsVisible)
        {
            HideItemHighlight();
            return;
        }
        EnsureCurrentBetArea();

        if (m_CurrentBetArea == null || !m_CurrentBetArea.gameObject.activeInHierarchy)
        {
            HideItemHighlight();
            return;
        }

        ApplyItemHighlight(m_CurrentBetArea, GetBetAreaHighlightPosition(m_CurrentBetArea), GetBetAreaVisibleNormal(m_CurrentBetArea));
    }

    void ApplyItemHighlight(BetArea area, Vector3 position, Vector3 normal)
    {
        if (m_ItemHighlight == null || area == null)
            return;

        Vector3 visibleNormal = normal.sqrMagnitude > 0.0001f ? normal.normalized : GetBetAreaVisibleNormal(area);
        float surfaceOffset = GetBetAreaSurfaceOffset(area);
        m_ItemHighlight.gameObject.SetActive(true);
        RestoreItemHighlightRenderers();
        m_ItemHighlight.SetPositionAndRotation(position + visibleNormal * surfaceOffset, GetItemHighlightRotation(area, visibleNormal));
        MatchItemHighlightScale(area);
    }

    void HideItemHighlight()
    {
        if (m_ItemHighlight != null)
            m_ItemHighlight.gameObject.SetActive(false);
    }

    void EnsureCurrentBetArea()
    {
        RefreshBetAreas();
        if (m_CurrentBetArea != null && m_AllBetAreas.Contains(m_CurrentBetArea) && m_CurrentBetArea.gameObject.activeInHierarchy)
            return;

        m_CurrentBetArea = GetDefaultBetArea();
    }

    BetArea GetDefaultBetArea()
    {
        BetArea defaultArea = m_AllBetAreas.Find(a => a != null && a.Role == BettingDividend._1);
        if (defaultArea != null)
            return defaultArea;

        return m_AllBetAreas.Count > 0 ? m_AllBetAreas[0] : null;
    }

    Vector3 GetBetAreaHighlightPosition(BetArea area)
    {
        if (area == null)
            return Vector3.zero;

        if (area.TryGetComponent<BoxCollider>(out var boxCollider))
            return area.transform.TransformPoint(boxCollider.center);

        if (area.TryGetComponent<Collider>(out var areaCollider) && areaCollider.enabled && areaCollider.gameObject.activeInHierarchy)
            return areaCollider.bounds.center;

        return area.transform.position;
    }

    Vector3 GetBetAreaVisibleNormal(BetArea area)
    {
        if (area == null)
            return Vector3.up;

        return (-area.transform.forward).normalized;
    }

    Quaternion GetItemHighlightRotation(BetArea area, Vector3 visibleNormal)
    {
        if (area == null)
            return Quaternion.identity;

        Vector3 forward = visibleNormal.sqrMagnitude > 0.0001f ? visibleNormal.normalized : area.transform.forward;
        Vector3 up = area.transform.up;
        if (Mathf.Abs(Vector3.Dot(forward, up.normalized)) > 0.98f)
            up = area.transform.right;

        return Quaternion.LookRotation(forward, up);
    }

    float GetBetAreaSurfaceOffset(BetArea area)
    {
        if (area == null || !area.TryGetComponent<BoxCollider>(out var boxCollider))
            return ITEM_HIGHLIGHT_SURFACE_OFFSET;

        float areaHalfDepth = area.transform.TransformVector(Vector3.forward * boxCollider.size.z).magnitude * 0.5f;
        float highlightHalfDepth = Mathf.Max(
            area.transform.TransformVector(Vector3.forward * boxCollider.size.z).magnitude,
            ITEM_HIGHLIGHT_MIN_THICKNESS) * 0.5f;

        return areaHalfDepth + highlightHalfDepth + ITEM_HIGHLIGHT_SURFACE_OFFSET;
    }

    void MatchItemHighlightScale(BetArea area)
    {
        if (m_ItemHighlight == null || area == null)
            return;

        if (!area.TryGetComponent<BoxCollider>(out var boxCollider))
            return;

        Vector3 worldSize = Vector3.Scale(boxCollider.size, area.transform.lossyScale);
        worldSize = new Vector3(
            Mathf.Max(Mathf.Abs(worldSize.x) * ITEM_HIGHLIGHT_SCALE_PADDING, ITEM_HIGHLIGHT_MIN_SURFACE_SIZE),
            Mathf.Max(Mathf.Abs(worldSize.y) * ITEM_HIGHLIGHT_SCALE_PADDING, ITEM_HIGHLIGHT_MIN_SURFACE_SIZE),
            Mathf.Max(Mathf.Abs(worldSize.z), ITEM_HIGHLIGHT_MIN_THICKNESS));

        SetWorldScale(m_ItemHighlight, worldSize);
        ApplyHighlightShaderAspect(m_ItemHighlightRenderers, worldSize);
    }

    void SetWorldScale(Transform target, Vector3 worldScale)
    {
        if (target == null)
            return;

        Transform parent = target.parent;
        if (parent == null)
        {
            target.localScale = worldScale;
            return;
        }

        Vector3 parentScale = parent.lossyScale;
        target.localScale = new Vector3(
            Mathf.Abs(parentScale.x) > Mathf.Epsilon ? worldScale.x / parentScale.x : worldScale.x,
            Mathf.Abs(parentScale.y) > Mathf.Epsilon ? worldScale.y / parentScale.y : worldScale.y,
            Mathf.Abs(parentScale.z) > Mathf.Epsilon ? worldScale.z / parentScale.z : worldScale.z);
    }

    void ApplyHighlightShaderAspect(Renderer[] renderers, Vector3 worldSize)
    {
        if (renderers == null)
            return;

        if (m_HighlightPropertyBlock == null)
            m_HighlightPropertyBlock = new MaterialPropertyBlock();

        float width = Mathf.Max(Mathf.Abs(worldSize.x), 0.0001f);
        float height = Mathf.Max(Mathf.Abs(worldSize.y), 0.0001f);
        float aspect = width / height;

        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer highlightRenderer = renderers[i];
            if (highlightRenderer == null)
                continue;

            m_HighlightPropertyBlock.Clear();
            highlightRenderer.GetPropertyBlock(m_HighlightPropertyBlock);
            m_HighlightPropertyBlock.SetFloat(HighlightUvAspectId, aspect);
            highlightRenderer.SetPropertyBlock(m_HighlightPropertyBlock);
        }
    }

    void RestoreItemHighlightRenderers()
    {
        if (m_ItemHighlight == null)
            return;

        CacheItemHighlightRenderers();
        for (int i = 0; i < m_ItemHighlightRenderers.Length; i++)
        {
            if (m_ItemHighlightRenderers[i] != null)
                m_ItemHighlightRenderers[i].enabled = true;
        }
    }

    void SnapToAdjacentBetArea(Vector2 stickDir)
    {
        RefreshBetAreas();
        if (m_AllBetAreas.Count == 0)
        {
            HideItemHighlight();
            return;
        }

        if (m_CurrentBetArea == null)
        {
            // 数字「1」のマスをデフォルトとして検索
            m_CurrentBetArea = GetDefaultBetArea();
            UpdateHighlightToCurrentBetArea();
            return;
        }

        // 盤面基準の移動方向（m_CurrentBetAreaのローカル軸を使用）
        if (TrySnapToLogicalHorizontalBetArea(stickDir))
            return;

        Vector3 surfaceNormal = -m_CurrentBetArea.transform.forward;
        Vector3 horizontalAxis = -Vector3.ProjectOnPlane(m_CurrentBetArea.transform.right, surfaceNormal).normalized;
        Vector3 verticalAxis = Vector3.ProjectOnPlane(m_CurrentBetArea.transform.up, surfaceNormal).normalized;
        Vector3 worldDir = (horizontalAxis * stickDir.x + verticalAxis * stickDir.y).normalized;

        Vector3 refPos = GetBetAreaHighlightPosition(m_CurrentBetArea);
        BetArea best = null;
        float bestScore = float.MaxValue;

        foreach (var area in m_AllBetAreas)
        {
            if (area == null || area == m_CurrentBetArea || !area.gameObject.activeInHierarchy)
                continue;
            Vector3 toArea = Vector3.ProjectOnPlane(GetBetAreaHighlightPosition(area) - refPos, surfaceNormal);
            if (toArea.sqrMagnitude < 0.0001f) continue;
            Vector3 dirToArea = toArea.normalized;
            float dot = Vector3.Dot(worldDir, dirToArea);
            if (dot < 0.25f) continue;

            float dist = toArea.magnitude;
            float score = dist / Mathf.Max(dot, 0.01f);
            if (score < bestScore)
            {
                bestScore = score;
                best = area;
            }
        }

        if (best != null)
        {
            m_CurrentBetArea = best;
            UpdateHighlightToCurrentBetArea();
        }
    }

    bool TrySnapToLogicalHorizontalBetArea(Vector2 stickDir)
    {
        if (m_CurrentBetArea == null || Mathf.Abs(stickDir.x) < Mathf.Abs(stickDir.y))
            return false;

        int direction = stickDir.x > 0f ? 1 : -1;

        if (TryMoveWithinRoleSequence(direction, BettingDividend._1st12, BettingDividend._2nd12, BettingDividend._3rd12))
            return true;

        if (TryMoveWithinRoleSequence(direction,
            BettingDividend.LowNum,
            BettingDividend.Even,
            BettingDividend.Red,
            BettingDividend.Black,
            BettingDividend.Odd,
            BettingDividend.HighNum))
        {
            return true;
        }

        return false;
    }

    bool TryMoveWithinRoleSequence(int direction, params BettingDividend[] sequence)
    {
        int index = Array.IndexOf(sequence, m_CurrentBetArea.Role);
        if (index < 0)
            return false;

        int nextIndex = index + direction;
        if (nextIndex < 0 || nextIndex >= sequence.Length)
            return true;

        BetArea target = FindActiveBetArea(sequence[nextIndex]);
        if (target != null)
        {
            m_CurrentBetArea = target;
            UpdateHighlightToCurrentBetArea();
        }

        return true;
    }

    BetArea FindActiveBetArea(BettingDividend role)
    {
        for (int i = 0; i < m_AllBetAreas.Count; i++)
        {
            BetArea area = m_AllBetAreas[i];
            if (area != null && area.Role == role && area.gameObject.activeInHierarchy)
                return area;
        }

        return null;
    }

    void SubmitCurrentBetArea()
    {
        EnsureCurrentBetArea();
        SubmitBetArea(m_CurrentBetArea);
    }

    void SubmitBetArea(BetArea area)
    {
        if (m_RoulettePhase != RoulettePhase.Bet) return;
        if (SpaceCasino.UI.TutorialCasino.Owns(this) && area != null && area.Role != BettingDividend.Red) return;
        if (area == null || m_BetListUI == null)
            return;

        if (!m_BetListUI.ChipCounts.ContainsKey(area.Role))
            m_BetListUI.SetBet(area.Role, 1);

        m_BetListUI.FocusInputField(area.Role);
        if (m_RoulettePhase == RoulettePhase.Bet && m_CurrentDevice == ActiveDevice.Gamepad)
            SetFocusZone(FocusZone.BetDisplay);
        else if (m_FocusZone == FocusZone.HologramBoard)
            EventSystem.current?.SetSelectedGameObject(null);
    }

    /// <summary>共通Canvasからの選択も、既存の賭け先処理へ渡す。</summary>
    public void SubmitGameUiBet(BetArea area)
    {
        if (!IsGameUiBetting || area == null || !area.gameObject.activeInHierarchy) return;
        m_CurrentBetArea = area;
        SubmitBetArea(area);
    }

    void InitializeHybridNavigationForBetPhase()
    {
        RestoreTutorialBall();
        m_TutorialRouletteCancelled = false;
        SpaceCasino.UI.TutorialCasino.Begin(this, m_PlayerData, SpaceCasino.UI.TutorialCasinoGame.Roulette, ReleaseObject);
        ResolveItemHighlight();
        RefreshBetAreas();

        m_CurrentDevice = CameraManager.Instance?.UICanvasCtrl != null && CameraManager.Instance.UICanvasCtrl.IsGamepadActive
            ? ActiveDevice.Gamepad
            : ActiveDevice.Mouse;

        m_FocusZone = FocusZone.HologramBoard;
        m_PreviousFocusZone = FocusZone.BetDisplay;
        m_CurrentBetArea = GetDefaultBetArea();
        ResetRouletteNavigationRepeatState();

        ApplyFocusZoneChanged();
    }

    #endregion

    BetArea RaycastBetArea()
    {
        if (GameUiBetCanvas != null && GameUiBetCanvas.IsVisible) return null;
        var cam = CameraManager.Instance.Casino_MainCameraCtrl.MainCamera;
        if (cam == null)
            return null;

        var ray = cam.ScreenPointToRay(GetRouletteInteractionScreenPosition());
        if (Physics.Raycast(ray, out RaycastHit hit, Mathf.Infinity, m_BetAreaLayer))
        {
            if (hit.collider.TryGetComponent<BetArea>(out var area))
                return area;
            return hit.collider.GetComponentInParent<BetArea>();
        }
        return null;
    }

    bool WasBetSelectPressedThisFrame()
    {
        UIcanvasCtrl ui = CameraManager.Instance?.UICanvasCtrl;
        ui?.ClearCasinoRoundResult(this);
        if (ui != null)
            return ui.WasInteractInputPressedThisFrame();

        if (Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame)
            return true;

        return Gamepad.current != null && Gamepad.current.buttonSouth.wasPressedThisFrame;
    }

    Vector2 GetRouletteInteractionScreenPosition()
    {
        if (m_CurrentDevice == ActiveDevice.Gamepad)
            return new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);

        if (Mouse.current != null)
            return Mouse.current.position.ReadValue();

        return new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
    }

    public void InteractObject() => InteractObjectAsync().Forget();

    async UniTaskVoid InteractObjectAsync()
    {
        if (m_PlayerData != null && m_PlayerData.StarChip <= 0)
        {
            Debug.LogWarning("チップが0のためゲームに参加できません");
            return;
        }

        // ネットワーク卓では席を取得してから着席演出へ進む。満席なら入場しない
        if (m_NetworkBridge != null && m_NetworkBridge.IsNetworkTable &&
            m_NetworkBridge.LocalSeatIndex < 0)
        {
            SpaceCasino.Network.TableSeatClaimResult claim =
                await m_NetworkBridge.TryClaimSeatAsync(this.GetCancellationTokenOnDestroy());
            if (claim != SpaceCasino.Network.TableSeatClaimResult.Seated)
            {
                Debug.Log($"ネットワーク卓: 着席できませんでした（理由={claim}）");
                CameraManager.Instance?.UICanvasCtrl?.ShowTableSeatClaimFailedNotice(claim);
                return;
            }
        }

        m_InteractCts?.Cancel();
        m_InteractCts?.Dispose();
        m_InteractCts = CancellationTokenSource.CreateLinkedTokenSource(this.GetCancellationTokenOnDestroy());
        CancellationToken interactToken = m_InteractCts.Token;
        m_PresentationSessionToken = interactToken;
        s_PresentationOwner = this;

        m_InitBallLocalPos = ballRb.transform.localPosition;
        CameraManager.Instance.Casino_MainCameraCtrl.DisableCameraAction.Disable();
        m_RoulettePhase = RoulettePhase.None;

        if (m_EscapeAction == null)
        {
            Debug.Log("escキーにアクションを登録");
            m_EscapeAction = new InputAction("Cancel", InputActionType.Button);
            m_EscapeAction.AddBinding("<Keyboard>/escape");
            m_EscapeAction.AddBinding("<Gamepad>/buttonEast");
            m_EscapeAction.AddBinding("<Gamepad>/start");
            m_EscapeAction.performed += OnEscapePressed;
        }

        var cameraCtrl = CameraManager.Instance.Casino_MainCameraCtrl;
        var uiRoulette = CameraManager.Instance.ModelUICameraCtrl.Roulette;
        cameraCtrl.DisableCameraControl(true);

        m_SaveInitialPlayerPos = cameraCtrl.transform.position;
        m_SaveInitialPlayerRot = cameraCtrl.transform.rotation;
        // 着席前のFOVをここで押さえる。ベット盤（112）とスピン（60）で画角を書き換えるため、
        // 演出の途中で取ると復帰先が演出値に汚染され、プレイ後に超広角が残ってしまう
        m_SaveFov = CameraManager.Instance.FOVFitter.fieldOfViewDegree;

        try
        {
            if (m_NetworkBridge != null && m_NetworkBridge.IsNetworkTable &&
                !m_NetworkBridge.Session.GameStarted)
            {
                var session = m_NetworkBridge.Session;
                CameraManager.Instance.UICanvasCtrl.IsCasinoPlaying = true;
                m_EscapeAction.Enable();
                CameraManager.Instance.UICanvasCtrl.ShowTableLobby(session);
                await UniTask.WaitUntil(() => !m_NetworkBridge.IsNetworkTable ||
                    m_NetworkBridge.LocalSeatIndex < 0 || session.GameStarted, cancellationToken: interactToken);
                if (!m_NetworkBridge.IsNetworkTable || m_NetworkBridge.LocalSeatIndex < 0)
                {
                    ReleaseObject();
                    return;
                }
                CameraManager.Instance.UICanvasCtrl.HideTableLobby();
                m_EscapeAction.Disable();
            }
            interactToken.ThrowIfCancellationRequested();
            CameraManager.Instance.UICanvasCtrl.BindGameRoulettePresentation(this);
            SetRouletteReadyScaleSuppressed(true);
            uiRoulette.RouletteGroup.SetActive(true);
            // 着席位置へ瞬間移動する
            await CameraManager.Instance.UICanvasCtrl.PlayGameTransitionAsync(() =>
            {
                cameraCtrl.transform.position = m_DefaultCameraPosTrans.position;
                cameraCtrl.SnapToRotation(m_DefaultCameraPosTrans.rotation);
            });
            interactToken.ThrowIfCancellationRequested();

            for (int i = 0; i < m_FirstInteractionColliders.Length; i++)
            {
                m_FirstInteractionColliders[i].enabled = false;
            }
            ColliderEnable();

            m_EscapeAction.Enable();
            CameraManager.Instance.UICanvasCtrl.IsCasinoPlaying = true;

            await UniTask.WhenAll(
                CameraManager.Instance.ModelUICameraCtrl.ShowGroup(uiRoulette.Bet).AttachExternalCancellation(interactToken),
                    CameraManager.Instance.UICanvasCtrl.ShowCancelPanel(GetRouletteReleaseEvent()).AttachExternalCancellation(interactToken)
                );
            interactToken.ThrowIfCancellationRequested();
            CameraManager.Instance.UICanvasCtrl.Roulette.RouletteParent.gameObject.SetActive(true);

            EventTrigger.Entry betEntry = uiRoulette.BetET.triggers.Find(e => e.eventID == EventTriggerType.PointerClick);
            betEntry.callback.AddListener(DisplayHologramBetArea);

            EventTrigger.Entry readytEntry = uiRoulette.ReadyET.triggers.Find(e => e.eventID == EventTriggerType.PointerClick);
            readytEntry.callback.AddListener(ToggleStartRouletteCam);

            EventTrigger.Entry startEntry = uiRoulette.StartRouletteET.triggers.Find(e => e.eventID == EventTriggerType.PointerClick);
            startEntry.callback.AddListener(StartRouletteAnimation);
            startEntry.callback.AddListener(DropBall);
        }
        catch (OperationCanceledException)
        {
        }
    }
    public void ReleaseObject() => ReleaseObjectAsync().Forget();

    void OnNetworkRoundAborted()
    {
        // 控えているベットは必ず返す（返す物が無ければ何もしない）。
        // ⚠️ この経路はラウンド進行中（ServerBeginRound 済み）でしか発火しない。
        //    確定からスピン開始までの無制限の待ちを守っているのは、退出・切断側から呼ばれる
        //    RefundAllPendingNetworkBets の方であって、ここではない。
        RefundPendingNetworkBetImmediate();

        if (!m_IsNetworkRound) return;
        Debug.Log("セッション終了によりルーレットのネットワークラウンドを中断");
        m_IsNetworkRound = false;
        m_NetworkCts?.Cancel();
        ResetLocalNetworkRoundState();
        ReleaseObject();
    }

    /// <summary>
    /// 精算されないまま控えているベットを即座に返す。返すものが無ければ何もしない。
    /// ⚠️ チップをセーブへ書き戻す処理（退出・切断）より前に呼ぶこと。
    ///    後から返しても、書き戻し済みの残高が正となって差額が消える。
    /// </summary>
    public void RefundPendingNetworkBetImmediate()
    {
        if (!m_LocalBetConfirmed || m_LocalSettlementStarted || m_LocalSettlementComplete) return;
        if (m_LocalConfirmedBetChips <= 0)
        {
            m_LocalBetConfirmed = false;
            return;
        }

        if (m_PlayerData != null) m_PlayerData.StarChip += m_LocalConfirmedBetChips;
        Debug.Log($"精算前に卓を離れたため、控えていた {m_LocalConfirmedBetChips} チップを返却しました");

        m_LocalBetConfirmed = false;
        m_LocalBetAccepted = false;
        m_LocalConfirmedBetChips = 0;

        // ⚠️ 賭け内容の表示も必ず消すこと。返金したのに残しておくと、そのあと
        //    ソロ扱いで精算が走った場合に「返金済みの賭け」に対して配当が付く。
        m_BetListUI?.ClearAllBets();

        // 表示の更新は追従でよい（await するとセーブの書き戻しに間に合わない）
        CameraManager.Instance?.ModelUICameraCtrl?.SetCurrentChipsHeldValue().Forget();
    }

    /// <summary>
    /// シーン上の全ルーレット卓で、精算前に控えているベットを返す。
    /// セッション終了・切断の経路から、チップをセーブへ書き戻すより前に呼ぶ。
    /// </summary>
    public static void RefundAllPendingNetworkBets()
    {
        foreach (RouletteCtrl roulette in FindObjectsByType<RouletteCtrl>(
            FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            roulette.RefundPendingNetworkBetImmediate();
        }
    }

    /// <summary>
    /// ネットワーク卓のスピンがいま走っているか。
    /// ⚠️ 自分の受信（SpinStarted）だけでなくホストの進行状態（RoundInProgress）も見ること。
    ///    どちらか一方だけだと、通信の往復のぶん判定が抜ける。
    /// </summary>
    bool IsNetworkSpinRunning =>
        m_IsNetworkRound ||
        (m_NetworkBridge != null && m_NetworkBridge.IsNetworkRound);

    async UniTaskVoid ReleaseObjectAsync()
    {
        CancelTutorialRoulette();
        // ⚠️ 離席を止めてよいのは「実際にホイールが回っている間」だけにすること。
        //    タイマーを廃止したため、全員のベットが揃うまでの待ちは無制限になった。
        //    ここで確定済みを一律に拘束すると、確定しない人が1人いるだけで
        //    他の全員がアプリを落とすまで卓から出られなくなる。
        // ⚠️ RoundInProgress も見ること。SpinStarted がこちらへ届くまでの1RTTの間に
        //    抜けられると、ホストは本人抜きでラウンドを回しているのに掛け金だけ戻る。
        if (IsNetworkSpinRunning && m_LocalBetConfirmed && !m_LocalSettlementComplete)
        {
            Debug.Log("スピン中のため、ルーレット卓からは離席できません");
            return;
        }

        // スピン前に抜けるなら、控えたチップを返してから離席する
        RefundPendingNetworkBetImmediate();

        if (m_IsReleasing)
            return;

        m_IsReleasing = true;
        ClearResultPresentation();
        // セッション終了で無効化される前のカメラ参照を控える。
        var releaseCamera = CameraManager.Instance.Casino_MainCameraCtrl;
        try
        {
            m_InteractCts?.Cancel();
            if (m_NetworkBridge != null && m_NetworkBridge.IsNetworkTable)
                m_NetworkBridge.LeaveSeat();

            CameraManager.Instance.UICanvasCtrl.HideTableLobby();
            CameraManager.Instance.UICanvasCtrl.IsCasinoPlaying = false;
            Cursor.visible = false;

            // ⚠️ ホスト権威のスピンが飛んでいる間（＝控えがある間）はコライダーを落とさない。
            //    落とすとボールがボウルを貫通して着地せず、ラウンドが終わらなくなる。
            //    代わりに控えを「全て無効」へ書き換え、スピン終了時の RestoreColliderStates に
            //    離席後の状態として反映させる。
            // ⚠️ ここで ColliderDisable() を呼んではいけない。セッション終了でスピン中に離席する
            //    経路（OnNetworkRoundAborted → ReleaseObject）では、数フレーム後に走る復元が
            //    「着席中の状態＝全て有効」で上書きし、離席したのに有効なまま残る。
            //    bowlColliders には Layer 0 のボールが含まれるため、その状態は
            //    CasinoTableSessionCtrl.RaycastTable を塞ぎ、卓のインタラクトが効かなくなる。
            if (m_SavedColliderStates != null)
                Array.Clear(m_SavedColliderStates, 0, m_SavedColliderStates.Length);
            else
                ColliderDisable();

            m_RoulettePhase = RoulettePhase.None;

            SetRouletteReadyScaleSuppressed(false);
            ClearRouletteActionHover();
            HideItemHighlight();
            HideRegionHighlight();

            var cameraCtrl = releaseCamera;
            var modelCtrl = CameraManager.Instance.ModelUICameraCtrl;

            // 離席後に別の卓で賭け盤や準備ボタンが再表示されないよう閉じる。
            StopReadyUiTween();
            modelCtrl.Roulette.Ready.Alpha = 0f;
            modelCtrl.Roulette.Ready.gameObject.SetActive(false);
            m_Hologram?.BetAreaGroup?.gameObject.SetActive(false);
            m_Hologram?.LightGroup?.gameObject.SetActive(false);
            m_Hologram?.DisplayGroup?.gameObject.SetActive(false);

            m_EscapeAction.Disable();
            RemoveLstenerButton();

            if (cameraCtrl != null) cameraCtrl.DisableCameraAction?.Enable();

            // 元のカメラ位置・FOV へ瞬間復帰する（UI 非表示はこれと並行）
            await UniTask.WhenAll(
                CameraManager.Instance.UICanvasCtrl.PlayGameTransitionAsync(() =>
                {
                    if (cameraCtrl != null)
                    {
                        cameraCtrl.transform.position = m_SaveInitialPlayerPos;
                        cameraCtrl.SnapToRotation(m_SaveInitialPlayerRot);
                    }

                    // 演出途中の離席でも画角を設定値へ戻す。
                    // 暗転を挟むカット切替なので、次の FixedUpdate を待たず即座に反映する。
                    // 着席前に離脱した場合は m_SaveFov が未取得（0）なので触らない。
                    // PlayGameTransitionAsync はコールバック内の例外を握り潰すので、
                    // 卓から出るための位置・回転の復帰を先に済ませてから画角を戻す
                    if (m_SaveFov > 0f)
                    {
                        CameraManager.Instance.FOVFitter.fieldOfViewDegree = m_SaveFov;
                        CameraManager.Instance.FOVFitter.ApplyImmediately();
                    }
                }),
                modelCtrl.HideGroup(modelCtrl.Roulette.Bet),
                // ⚠️ スピン待ちの表示も畳むこと。ベット確定後に離席できるようになったため、
                //    畳まないと卓を出たあともパネルが出たまま残り、再着席で Bet と重なる。
                modelCtrl.HideGroup(modelCtrl.Roulette.StartRoulette),
                CameraManager.Instance.UICanvasCtrl.HideCancelPanel()
                );

            // フェーズ表示の文言も既定へ戻す（次に開いたとき前回の待ち文言が残らないように）
            if (m_NetworkPhaseText != null)
                m_NetworkPhaseText.text = m_DefaultNetworkPhaseText;

            if (cameraCtrl != null) cameraCtrl.EnableCameraControl();

            // ⚠️ スピンが飛んでいる間（＝控えがある間）はインタラクト用コライダーを戻さない。
            //    ボールの初期位置がこのカプセルの内部にあるため、有効化するとボールが押し出される。
            //    代わりに控えを「離席後の状態＝有効」へ書き換え、スピン終了時の復元に反映させる。
            if (m_SavedFirstInteractionColliderStates != null)
            {
                for (int i = 0; i < m_SavedFirstInteractionColliderStates.Length; i++)
                    m_SavedFirstInteractionColliderStates[i] = true;
            }
            else
            {
                for (int i = 0; i < m_FirstInteractionColliders.Length; i++)
                {
                    if (m_FirstInteractionColliders[i] != null)
                        m_FirstInteractionColliders[i].enabled = true;
                }
            }
        }
        finally
        {
            m_IsReleasing = false;
        }
    }

    void OnEscapePressed(InputAction.CallbackContext context)
    {
        // 拘束するのは実際に回っている間だけ（理由は ReleaseObjectAsync のコメント参照）
        if (IsNetworkSpinRunning && m_LocalBetConfirmed && !m_LocalSettlementComplete)
        {
            Debug.Log("スピン中のため、ルーレット卓からは離席できません");
            return;
        }

        if (m_RoulettePhase == RoulettePhase.Bet)
        {
            ReturnFromHologramBetAreaAsync().Forget();
            return;
        }

        ReleaseObject();
    }

    UnityEvent GetRouletteReleaseEvent()
    {
        m_RouletteReleaseEvent ??= new UnityEvent();
        m_RouletteReleaseEvent.RemoveAllListeners();
        m_RouletteReleaseEvent.AddListener(ReleaseObject);
        return m_RouletteReleaseEvent;
    }

    UnityEvent GetHologramBackEvent()
    {
        m_HologramBackEvent ??= new UnityEvent();
        m_HologramBackEvent.RemoveAllListeners();
        m_HologramBackEvent.AddListener(() => ReturnFromHologramBetAreaAsync().Forget());
        return m_HologramBackEvent;
    }

    async UniTask ReturnFromHologramBetAreaAsync()
    {
        if (m_IsReturningFromBetArea || m_RoulettePhase != RoulettePhase.Bet)
            return;

        m_IsReturningFromBetArea = true;
        m_EscapeAction?.Disable();

        try
        {
            var roulette = CameraManager.Instance.ModelUICameraCtrl.Roulette;
            m_BetListUI?.ClearFocus();
            m_PrevHasBet = false;
            m_RoulettePhase = RoulettePhase.None;

            Tween fovTw = DOTween.To(
                () => CameraManager.Instance.FOVFitter.fieldOfViewDegree,
                x => CameraManager.Instance.FOVFitter.fieldOfViewDegree = x,
                m_BetAreaEntryFov,
                0.25f);

            await UniTask.WhenAll(
                HideHologramBetArea(RoulettePhase.None),
                CameraManager.Instance.ModelUICameraCtrl.ShowGroup(roulette.Bet),
                CameraManager.Instance.ModelUICameraCtrl.HideGroup(roulette.Ready),
                CameraManager.Instance.UICanvasCtrl.ShowCancelPanel(GetRouletteReleaseEvent()),
                fovTw.AsyncWaitForCompletion().AsUniTask());

            m_EscapeAction?.Enable();
        }
        finally
        {
            m_IsReturningFromBetArea = false;
        }
    }

    async UniTaskVoid CameraInDisplayCanvas()
    {
        // シングルトン破棄（Play終了・シーン遷移）に耐えるよう、null安全な述語＋破棄トークンで待機する
        await UniTask.WaitUntil(
            () => CameraManager.Instance != null && CameraManager.Instance.Casino_MainCameraCtrl != null,
            cancellationToken: this.GetCancellationTokenOnDestroy());
        m_DisplayCanvas.worldCamera = CameraManager.Instance.Casino_MainCameraCtrl.MainCamera;
    }

    void OnDisable()
    {
        StopReadyUiTween();
        ClearResultPresentation();
        m_InteractCts?.Cancel();
        if (ActiveInstance == this)
            ActiveInstance = null;

        SetRouletteReadyScaleSuppressed(false);
        ClearRouletteActionHover();
        HideItemHighlight();
        HideRegionHighlight();
        m_EscapeAction?.Disable();
        RestoreGuestPhysicsState();
        RestoreColliderStates();
        EndBallGravityOverride();
    }

    void OnDestroy()
    {
        StopReadyUiTween();
        ClearResultPresentation();
        CancelTutorialRoulette();
        if (m_NetworkBridge != null && m_NetworkBridge.Session != null)
            m_NetworkBridge.Session.OnNetworkRoundAborted -= OnNetworkRoundAborted;

        if (ActiveInstance == this)
            ActiveInstance = null;

        SetRouletteReadyScaleSuppressed(false);
        ClearRouletteActionHover();
        HideRegionHighlight();
        RemoveLstenerButton();
        if (m_RegisteredInteractListener)
            m_InteractEvent?.RemoveListener(InteractObject);
        if (m_RegisteredReleaseListener)
            m_ReleaseEvent?.RemoveListener(ReleaseObject);
        m_InteractCts?.Cancel();
        m_InteractCts?.Dispose();
        m_NetworkCts?.Cancel();
        m_NetworkCts?.Dispose();
        RestoreGuestPhysicsState();
        RestoreColliderStates();
        EndBallGravityOverride();
        if (m_EscapeAction != null)
        {
            m_EscapeAction.performed -= OnEscapePressed;
            m_EscapeAction.Disable();
        }
    }

    void RemoveLstenerButton()
    {
        if (CameraManager.Instance == null) return;
        var roulette = CameraManager.Instance.ModelUICameraCtrl.Roulette;

        EventTrigger.Entry betEntry = roulette.BetET.triggers.Find(e => e.eventID == EventTriggerType.PointerClick);
        betEntry.callback.RemoveListener(DisplayHologramBetArea);

        EventTrigger.Entry readyEntry = roulette.ReadyET.triggers.Find(e => e.eventID == EventTriggerType.PointerClick);
        readyEntry.callback.RemoveListener(ToggleStartRouletteCam);

        EventTrigger.Entry startEntry = roulette.StartRouletteET.triggers.Find(e => e.eventID == EventTriggerType.PointerClick);
        startEntry.callback.RemoveListener(StartRouletteAnimation);
        startEntry.callback.RemoveListener(DropBall);

        if (m_ClearBetsButton != null && m_ClearBetsButton.TryGetComponent<EventTrigger>(out var clearTrigger))
            clearTrigger.triggers.RemoveAll(e => e.eventID == EventTriggerType.PointerClick);
    }

#if UNITY_EDITOR
    [ContextMenu("Get Num Text")]
    void GetBettingAreaNums()
    {
        m_BettingNumTMps = m_BettingAreaParent.GetComponentsInChildren<TextMeshPro>();
    }

    [ContextMenu("Select a Num Text")]
    void SelectTMP()
    {
        UnityEditor.Selection.objects = m_BettingNumTMps
            .Where(o => o != null)
            .Select(o => o.gameObject)
            .Cast<UnityEngine.Object>()
            .ToArray();
    }
#endif

    public void GetColliders()
    {
        bowlColliders = this.transform.GetComponentsInChildren<Collider>();
    }

    public void ColliderEnable()
    {
        if (bowlColliders == null) return;
        for (int i = 0; i < bowlColliders.Length; i++)
        {
            if (bowlColliders[i] != null)
                bowlColliders[i].enabled = true;
        }
    }

    public void ColliderDisable()
    {
        if (bowlColliders == null) return;
        for (int i = 0; i < bowlColliders.Length; i++)
        {
            if (bowlColliders[i] != null)
                bowlColliders[i].enabled = false;
        }
    }

    /// <summary>
    /// [ホスト] スピンの間だけコライダーを有効化する前の enabled 状態の控え。
    /// null なら「控えていない＝復元するものが無い」を意味する。
    /// </summary>
    bool[] m_SavedColliderStates;

    /// <summary>スピン前の <see cref="m_FirstInteractionColliders"/> の enabled 状態の控え。</summary>
    bool[] m_SavedFirstInteractionColliderStates;

    /// <summary>
    /// スピンのあいだだけ、着席時とまったく同じコライダー構成にする。
    /// 必ず <see cref="RestoreColliderStates"/> と対で呼ぶこと。
    /// ⚠️ ボウル側を有効化するだけでは足りない。卓ルートのインタラクト用コライダー
    ///    （<see cref="m_FirstInteractionColliders"/>・離席中は有効）は必ず落とすこと。
    ///    ボールの初期位置はそのカプセルの内部にあり（実測: 表面までの距離0）、
    ///    有効なままボールのコライダーを有効化すると PhysX の押し出しでボールが高速で
    ///    弾き出され、薄いボウル壁（実測厚み0.031m・貫通閾値2.76m/s）を貫通して落下する。
    ///    これが「ボールがホイールを貫通して落ちる」症状の直接の機構である。
    ///    着席経路（InteractObjectAsync）が先にこれを無効化してから ColliderEnable している
    ///    のと同じ順序を、ホストが離席しているときにも再現する。
    /// ⚠️ 二重に呼ばれても控えを上書きしない。上書きすると「有効化した後の状態」を元の状態として
    ///    覚えてしまい、復元しても永久に有効なままになる。
    /// </summary>
    void EnableCollidersForSpin()
    {
        if (bowlColliders == null || m_SavedColliderStates != null) return;

        if (m_FirstInteractionColliders != null)
        {
            m_SavedFirstInteractionColliderStates = new bool[m_FirstInteractionColliders.Length];
            for (int i = 0; i < m_FirstInteractionColliders.Length; i++)
            {
                if (m_FirstInteractionColliders[i] == null) continue;

                m_SavedFirstInteractionColliderStates[i] = m_FirstInteractionColliders[i].enabled;
                m_FirstInteractionColliders[i].enabled = false;
            }
        }

        m_SavedColliderStates = new bool[bowlColliders.Length];
        for (int i = 0; i < bowlColliders.Length; i++)
        {
            if (bowlColliders[i] == null) continue;

            m_SavedColliderStates[i] = bowlColliders[i].enabled;
            bowlColliders[i].enabled = true;
        }
    }

    /// <summary>スピン中だけボールへ卓基準の重力を自前で与えているか。</summary>
    bool m_BallGravityOverridden;

    /// <summary>差し替え中にボールへ与える加速度（卓の下向き × 相似則の縮尺）。</summary>
    Vector3 m_SpinGravityAcceleration;

    /// <summary>
    /// プロジェクト設定の重力の大きさ。Awakeで控え、卓の縮尺を一度だけ掛ける。
    /// </summary>
    float m_WorldGravityMagnitude = 9.81f;

    /// <summary>
    /// 傾いた卓のスピン中は、この球だけに卓基準の重力を与える。
    /// ソロとネットワーク権威で共用し、ホストの着席や別卓の向きに依存させない。
    /// </summary>
    void BeginBallGravityOverrideForSpin()
    {
        if (m_BallGravityOverridden || ballRb == null) return;

        Vector3 tableDown = -transform.up;

        float physicsScale = TryGetComponent(out CasinoTablePhysicsTuner tuner) ? tuner.PhysicsScale : 1f;
        m_SpinGravityAcceleration = tableDown * (m_WorldGravityMagnitude * physicsScale);
        m_BallGravityOverridden = true;
        ballRb.useGravity = false;
    }

    /// <summary>ボールへの重力差し替えを解除する。していなければ何もしない。</summary>
    void EndBallGravityOverride()
    {
        if (!m_BallGravityOverridden) return;

        m_BallGravityOverridden = false;
        // useGravity はラウンド終了時に ResetBallPosAndTorqueAsync が false へ戻し、
        // 次のスピンで DropBallInternal が張り直すので、ここでは触らない
    }

    void FixedUpdate()
    {
        // 差し替え中は、ボールが落ち始めてから（DropBallInternal 以降）だけ重力を与える
        if (!m_BallGravityOverridden || !m_IsBallRolling || ballRb == null) return;

        ballRb.AddForce(m_SpinGravityAcceleration, ForceMode.Acceleration);
    }

    /// <summary>スピン前の enabled 状態へ戻す。控えが無ければ何もしない。</summary>
    void RestoreColliderStates()
    {
        if (m_SavedColliderStates == null) return;

        if (bowlColliders != null)
        {
            int count = Mathf.Min(bowlColliders.Length, m_SavedColliderStates.Length);
            for (int i = 0; i < count; i++)
            {
                if (bowlColliders[i] != null)
                    bowlColliders[i].enabled = m_SavedColliderStates[i];
            }
        }
        m_SavedColliderStates = null;

        if (m_FirstInteractionColliders != null && m_SavedFirstInteractionColliderStates != null)
        {
            int count = Mathf.Min(m_FirstInteractionColliders.Length, m_SavedFirstInteractionColliderStates.Length);
            for (int i = 0; i < count; i++)
            {
                if (m_FirstInteractionColliders[i] != null)
                    m_FirstInteractionColliders[i].enabled = m_SavedFirstInteractionColliderStates[i];
            }
        }
        m_SavedFirstInteractionColliderStates = null;
    }

    public void StartRouletteAnimation(BaseEventData evt)
    {
        // ネットワーク卓の物理スピンはホスト権威ループだけが回す。
        // 卓オーナーは、着席者全員のベットが確定してからホストへ開始を要求できる。
        if (m_NetworkBridge != null && m_NetworkBridge.IsNetworkTable)
        {
            if (!m_CanRequestOwnerSpin) return;

            m_CanRequestOwnerSpin = false;
            m_HasRequestedOwnerSpin = true;
            AudioManager.Instance?.PlaySE(SeType.RouletteSpinStart);
            m_NetworkBridge.RequestOwnerSpin();
            return;
        }

        StartRouletteAnimationAsync(evt).Forget();
    }

    async UniTaskVoid StartRouletteAnimationAsync(BaseEventData evt)
    {
        CancellationToken presentationToken = m_PresentationSessionToken;
        ClearRouletteActionHover();
        HideItemHighlight();
        HideRegionHighlight();

        var roulette = CameraManager.Instance.ModelUICameraCtrl.Roulette;
        CameraManager.Instance.ModelUICameraCtrl.HideGroup(roulette.StartRoulette).Forget();

        try
        {
            BetArea settledArea = await RunPhysicalSpinAsync(
                dropBallAutomatically: false,
                this.GetCancellationTokenOnDestroy());

            if (settledArea != null)
                await SettleWithPocketAsync((int)settledArea.Role, presentationToken: presentationToken);
            else
            Debug.Log("BetArea が存在しません（着地したポケットに BetArea コンポーネントがありません）");

        }
        finally { CompletePhysicalSpin(); }
    }

    /// <param name="abortWhen">
    /// 毎フレーム評価し、true になった時点で着地を待たずに null を返す打ち切り条件。
    /// ネットワーク卓で着席者が居なくなったときに使う（ソロ経路では null）。
    /// </param>
    async UniTask<BetArea> RunPhysicalSpinAsync(
        bool dropBallAutomatically,
        CancellationToken cancellationToken,
        Func<bool> abortWhen = null)
    {
        if (SpaceCasino.UI.TutorialCasino.Owns(this))
            return await SpinTutorialRoulette(cancellationToken);

        BeginBallGravityOverrideForSpin();
        if (ShouldPlayTableSe)
            AudioManager.Instance.PlaySE(SeType.RouletteWheelSpin);
        // ホイールの回転軸は卓の傾きに追従させる（水平卓では従来と同値）
        rb.AddTorque(rb.transform.up * spinForce, ForceMode.Impulse);

        m_BallDetector.ResetDetector();
        bool hasSettled = false;
        BetArea settledArea = null;
        void OnSettled(BetArea area)
        {
            hasSettled = true;
            settledArea = area;
        }
        m_BallDetector.OnPocketSettled += OnSettled;

        if (dropBallAutomatically)
            DropBallInternal();

#if UNITY_EDITOR || SPACECASINO_DEBUG
        // デバッグツール: 指定ポケットへボールをワープさせる
        if (CasinoDebugState.RouletteForceEnabled)
            WarpBallToForcedPocketAsync(CasinoDebugState.RouletteForcedPocket).Forget();
#endif

        try
        {
            // ⚠️ 着地検知が来ないままここを抜けられないと、ネットワーク卓では ServerEndRound に
            //    到達せず、その卓は再起動まで「使用中」のまま二度と使えなくなる。必ず時間で打ち切る。
            //    ⚠️ 時計は timeScale に左右されない Time.unscaledTime を使うこと。ここは詰まった
            //    ときの唯一の脱出口なので、timeScale が 0 になった瞬間に時間切れが永久に来なく
            //    なる作りにしてはいけない（CasinoTableSession のストリーム補間も同じ理由で unscaled）。
            float deadline = Time.unscaledTime + m_SpinSettleTimeoutSeconds;
            while (!hasSettled)
            {
                if (abortWhen != null && abortWhen())
                {
                    Debug.Log("ルーレット: 着席者が居なくなった（またはセッションが終了した）ためスピンを打ち切りました");
                    return null;
                }

                if (Time.unscaledTime >= deadline)
                {
                    settledArea = ResolveTimeoutPocket();
                    string pocket = settledArea != null ? ((int)settledArea.Role).ToString() : "該当なし";
                    Debug.LogWarning(
                        $"ルーレット: {m_SpinSettleTimeoutSeconds:0.#} 秒経ってもボールが着地しなかったため、結果をポケット {pocket} で強制確定しました");
                    break;
                }

                await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
            }
        }
        finally
        {
            m_BallDetector.OnPocketSettled -= OnSettled;

            // ⚠️ 検知器だけはどの抜け方でも必ず止める。時間切れ・打ち切りではボールが着地して
            //    いないので検知器は自力では止まらず、残すと結果表示の裏で跳ね続けて衝突SEが鳴る。
            // ⚠️ 転動SEと m_IsBallRolling はここで触らないこと。ソロは結果表示と入力待ちが
            //    終わるまで転動音を鳴らし続ける作りで、ここで止めると演出が変わる。
            //    落とすのは呼び出し側（CompletePhysicalSpin）の責任のままにする。
            m_BallDetector?.StopDetector();
        }

#if UNITY_EDITOR || SPACECASINO_DEBUG
        // デバッグツール: 別ポケットに確定してしまった場合の保険として結果を上書きする
        settledArea = ApplyRouletteDebugOverride(settledArea);
#endif

        return settledArea;
    }

    /// <summary>
    /// 時間切れで結果を強制確定するときの当選ポケットを決める。
    /// ボールに最も近いポケットを採用し、それも取れないときだけ 0〜36 から抽選する。
    /// </summary>
    BetArea ResolveTimeoutPocket()
    {
        BetArea nearest = FindNearestPocketBetArea();
        if (nearest != null)
            return nearest;

        // ボールが卓の外まで落ちている等で最寄りが決められない。せめて有効な番号を1つ返す
        return FindPocketBetArea(UnityEngine.Random.Range(0, 37));
    }

    /// <summary>
    /// ボールに最も近いポケット（0〜36 の BetArea）を返す。1つも見つからなければ null。
    /// ⚠️ 座標はコライダーが有効なときだけ bounds.center を使うこと。この関数が呼ばれるのは
    ///    コライダーが落ちている異常時でもあり得るので、無効な collider の bounds は当てにしない。
    /// </summary>
    BetArea FindNearestPocketBetArea()
    {
        if (rb == null || ballRb == null) return null;

        BetArea[] areas = rb.GetComponentsInChildren<BetArea>(true);
        Vector3 ballPos = ballRb.position;
        BetArea nearest = null;
        float nearestSqrDistance = float.MaxValue;

        for (int i = 0; i < areas.Length; i++)
        {
            int number = (int)areas[i].Role;
            if (number < 0 || number > 36) continue; // ポケット以外のベット面（Red/Even 等）は除く
            if (!areas[i].gameObject.activeInHierarchy) continue; // 非アクティブは原点付近の座標を返す

            Vector3 center = areas[i].TryGetComponent(out Collider pocketCollider) && pocketCollider.enabled
                ? pocketCollider.bounds.center
                : areas[i].transform.position;

            float sqrDistance = (center - ballPos).sqrMagnitude;
            if (sqrDistance >= nearestSqrDistance) continue;

            nearestSqrDistance = sqrDistance;
            nearest = areas[i];
        }

        return nearest;
    }

    /// <summary>
    /// 同期済みの当選ポケット番号で、既存のローカルベットを精算する。
    /// 配当計算は従来処理をそのまま使用する。
    /// </summary>
    /// <param name="networkTable">
    /// ネットワーク卓か。true なら結果表示のあとの進行は自分の入力ではなく、
    /// ホストが配る「次のベットフェーズへ」の合図で決まる。
    /// </param>
    async UniTask SettleWithPocketAsync(int pocketNumber, bool networkTable = false,
        CancellationToken presentationToken = default)
    {
        // 精算に入ったらもう返金しない（ソロ経路からもここを通る）
        m_LocalSettlementStarted = true;

        if (pocketNumber < 0 || pocketNumber > 36)
        {
            Debug.Log("BetArea が存在しません（着地したポケットに BetArea コンポーネントがありません）");
            m_LocalSettlementComplete = true;
            // 配当を出さずに終わるので、ネットワーク卓ではここでも操作を返す
            // （ソロは着席の概念が無いため RestoreLocalControlAfterRoundAsync は何もしない）
            await RestoreLocalControlAfterRoundAsync(presentationToken);
            return;
        }

        BettingDividend pocket = (BettingDividend)pocketNumber;
        int allCount = 0;
        foreach (var (role, count) in m_BetListUI.ChipCounts)
        {
            if (count <= 0) continue;

            if (IsBetWin(pocket, role))
            {
                int winChips   = CalculateWinChips(role, count);
                int totalChips = winChips + count;
                Debug.Log($"{role} に {count} チップ 当たり！利益: +{winChips} チップ（合計返却: {totalChips} チップ）");
                allCount += totalChips;
            }
            else
            {
                Debug.Log($"{role} に {count} チップ 外れンゴ");
            }
        }

        await ShowResult(allCount, pocketNumber, presentationToken);
        m_LocalSettlementComplete = true;

        if (networkTable)
        {
            if (IsCurrentPresentationSession(presentationToken))
                await WaitForNetworkNextBetPhaseAsync(presentationToken);

            // ⚠️ 待機中に離席していたら、ここから先のカメラ・UI 復帰は走らせない。
            //    走らせると、卓を出たのにベット画面とキャンセルパネルが出し直され、
            //    カメラが着席位置へ引き戻される（ESC も卓の離席用に張り付いたまま残る）。
            //    兄弟経路 RestoreLocalControlAfterRoundAsync の先頭ガードと揃えること。
            if (!IsCurrentPresentationSession(presentationToken))
            {
                // 演出は離席・無効化側で解除済み。古いラウンドから共有UIには触れない。
                ResetBallPosAndTorque();
                return;
            }
        }
        else
        {
            await UniTask.WaitUntil(() => m_ResultReplayRequested ||
                (m_ResultHidden && IsAdvanceButtonPressedThisFrame() && !CameraManager.Instance.UICanvasCtrl.ConsumeCasinoResultCommand()) ||
                !IsCurrentPresentationSession(presentationToken),
                cancellationToken: this.GetCancellationTokenOnDestroy());
            if (!IsCurrentPresentationSession(presentationToken)) return;
        }

        if (m_PlayerData.StarChip > 0)
        {
            // ⚠️ ネットワーク卓では待機フェーズで既にキャンセルパネルを出している。
            //    ShowCancelPanel は冪等でなく alpha を 0 へ戻してからフェードし直すので、
            //    ここで呼ぶとボタンが一瞬消える。
            if (networkTable)
                await ResetCameraPosition();
            else
                await UniTask.WhenAll(
                    ResetCameraPosition(),
                    CameraManager.Instance.UICanvasCtrl.ShowCancelPanel(GetRouletteReleaseEvent()));

            if (!IsCurrentPresentationSession(presentationToken)) return;
            m_EscapeAction.Enable();
        }
        if (m_PlayerData.StarChip <= 0)
        {
            await ResetCameraPosition(true);
            if (!IsCurrentPresentationSession(presentationToken)) return;
            ReleaseObject();
        }
        ResetBallPosAndTorque();
    }

    /// <summary>
    /// このフレームに何らかの入力があったか（結果表示を切り上げる合図に使う）。
    /// </summary>
    bool IsAnyInputPressedThisFrame()
    {
        UIcanvasCtrl ui = CameraManager.Instance?.UICanvasCtrl;
        if (ui != null && ui.WasAnyUserInputPressedThisFrame())
            return true;

        if (Keyboard.current != null && Keyboard.current.anyKey.wasPressedThisFrame)
            return true;

        if (Mouse.current != null && (
            Mouse.current.leftButton.wasPressedThisFrame   ||
            Mouse.current.rightButton.wasPressedThisFrame  ||
            Mouse.current.middleButton.wasPressedThisFrame ||
            Mouse.current.forwardButton.wasPressedThisFrame ||
            Mouse.current.backButton.wasPressedThisFrame))
            return true;

        if (Gamepad.current != null && (
            Gamepad.current.buttonSouth.wasPressedThisFrame ||
            Gamepad.current.buttonEast.wasPressedThisFrame ||
            Gamepad.current.buttonWest.wasPressedThisFrame ||
            Gamepad.current.buttonNorth.wasPressedThisFrame ||
            Gamepad.current.startButton.wasPressedThisFrame))
            return true;

        if (Joystick.current != null)
        {
            foreach (InputControl control in Joystick.current.allControls)
            {
                if (control is ButtonControl button && button.wasPressedThisFrame)
                    return true;
            }
        }

        return false;
    }

    /// <summary>
    /// このフレームに「次へ進めたい」と言えるだけの押下があったか。
    /// ⚠️ <see cref="IsAnyInputPressedThisFrame"/> を流用してはいけない。あちらは
    ///    UIcanvasCtrl.WasAnyUserInputPressedThisFrame を含み、マウスの微動（デルタ 0.01）や
    ///    スティックの傾きでも true になる「入力デバイスが動いたか」の判定である。
    ///    卓の全員の結果表示を打ち切る合図には緩すぎるので、ここは押下だけを見る。
    /// </summary>
    bool IsAdvanceButtonPressedThisFrame()
    {
        if (Keyboard.current != null && Keyboard.current.anyKey.wasPressedThisFrame)
            return true;

        if (Mouse.current != null && (
            Mouse.current.leftButton.wasPressedThisFrame ||
            Mouse.current.rightButton.wasPressedThisFrame ||
            Mouse.current.middleButton.wasPressedThisFrame))
            return true;

        if (Gamepad.current != null && (
            Gamepad.current.buttonSouth.wasPressedThisFrame ||
            Gamepad.current.buttonEast.wasPressedThisFrame ||
            Gamepad.current.buttonWest.wasPressedThisFrame ||
            Gamepad.current.buttonNorth.wasPressedThisFrame ||
            Gamepad.current.startButton.wasPressedThisFrame))
            return true;

        if (Joystick.current != null)
        {
            foreach (InputControl control in Joystick.current.allControls)
            {
                if (control is ButtonControl button && button.wasPressedThisFrame)
                    return true;
            }
        }

        return false;
    }

    /// <summary>
    /// [ネットワーク卓] 結果表示のあと、ホストが配る「次のベットフェーズへ」の合図を待つ。
    ///
    /// ⚠️ ここで自分の入力では抜けないこと。抜けられるようにすると各自バラバラに次へ進み、
    ///    先に進んだ人はベット確定の揃い待ちで結局止まる（＝待たされている理由が分からない）。
    ///    進める権利は卓オーナーだけが持ち、その入力もホストへ要求として送るだけにする。
    /// ⚠️ 待っている間は離席だけ開けておくこと。スピン開始時に ESC とキャンセルパネルを畳んで
    ///    あるので、ここで戻さないと「待つ以外に何もできない」ではなく「卓から出られない」になる。
    /// </summary>
    async UniTask WaitForNetworkNextBetPhaseAsync(CancellationToken presentationToken)
    {
        // ⚠️ 既に卓を離れているなら何も出さずに帰る。結果演出（ShowResult）はキャンセル不能なので、
        //    セッション終了で離席させられた後にここへ到達し得る。その状態で表示グループを出すと、
        //    畳む側（HideNetworkPhaseAsync）は UI 非アクティブで素通りするため、
        //    卓を出たあとも待機テロップが画面に貼り付いたまま残る。
        if (!IsCurrentPresentationSession(presentationToken)) return;

        CancellationToken token = m_NetworkCts != null
            ? m_NetworkCts.Token
            : this.GetCancellationTokenOnDestroy();

        m_EscapeAction?.Enable();
        CameraManager.Instance?.UICanvasCtrl?.ShowCancelPanel(GetRouletteReleaseEvent()).Forget();

        // ⚠️ 文言を書く前に表示グループを出すこと。精算に入る直前に HideNetworkPhaseAsync が
        //    このグループを SetActive(false) しているので、SetNetworkPhaseText だけでは
        //    非アクティブな TMP に書き込むことになり、1フレームも画面に出ない。
        RendererGroupAlpha phaseGroup = CameraManager.Instance?.ModelUICameraCtrl?.Roulette.StartRoulette;
        if (phaseGroup != null)
            CameraManager.Instance.ModelUICameraCtrl.ShowGroup(phaseGroup).Forget();
        SetNetworkPhaseText(m_RouletteWaitingNextRoundText);

        m_HasRequestedNextPhase = false;
        try
        {
            while (m_NetworkBridge != null && m_NetworkBridge.IsNetworkTable)
            {
                if (m_NetworkBridge.TryConsumeNextBetPhase())
                    break;

                // 卓を離れたら待たない（離席・切断でこのUIは自分のものでなくなる）。
                // ⚠️ 要求を送るより先に見ること。離席のクリックで「次へ」まで送ってしまうと、
                //    抜けた本人の操作で残った全員の結果表示が打ち切られる。
                if (!IsCurrentPresentationSession(presentationToken))
                    break;

                if (!m_HasRequestedNextPhase && m_NetworkBridge.IsLocalSeatOwner &&
                    (m_ResultReplayRequested || (m_ResultHidden && IsAdvanceButtonPressedThisFrame() &&
                        !CameraManager.Instance.UICanvasCtrl.ConsumeCasinoResultCommand())))
                {
                    // ⚠️ 一度送ったら押し直させない。合図が返るまで毎フレーム Command を投げると、
                    //    スピン開始側が m_HasRequestedOwnerSpin で避けているのと同じ連打になる。
                    m_HasRequestedNextPhase = true;
                    m_NetworkBridge.RequestOwnerNextPhase();
                }

                await UniTask.Yield(PlayerLoopTiming.Update, token);
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (IsCurrentPresentationSession(presentationToken))
                m_HasRequestedNextPhase = false;
        }

        if (IsCurrentPresentationSession(presentationToken))
            await HideNetworkPhaseAsync();
    }

    void CompletePhysicalSpin()
    {
        m_IsBallRolling = false;
        EndBallGravityOverride();

        // ⚠️ この関数はホスト権威ループの try の中からも呼ばれる。ここで例外を投げると
        //    ラウンドの結果が配られないまま抜けるので、シングルトンは必ず null 安全に触ること。
        if (m_BallRollSeDriven)
        {
            m_BallRollSeDriven = false;
            AudioManager.Instance?.StopRouletteBallRollSE();
        }
        m_BallDetector?.StopDetector();
    }

    /// <summary>
    /// 指定ポケット番号（0〜36）の BetArea を、ホイール（rb）配下から検索する。
    /// ⚠️ ランタイム（時間切れの強制確定）からも呼ぶので `#if UNITY_EDITOR` で囲わないこと。
    ///    囲うとエディタでは通り、プレイヤービルドだけがコンパイルに失敗する。
    /// </summary>
    BetArea FindPocketBetArea(int pocketNumber)
    {
        if (pocketNumber < 0 || pocketNumber > 36) return null;
        if (rb == null) return null;
        var targetRole = (BettingDividend)pocketNumber; // _0〜_36 は列挙値 0〜36 に対応
        BetArea[] areas = rb.GetComponentsInChildren<BetArea>(true);
        for (int i = 0; i < areas.Length; i++)
        {
            if (areas[i].Role == targetRole)
                return areas[i];
        }
        return null;
    }

#if UNITY_EDITOR || SPACECASINO_DEBUG
    /// <summary>
    /// デバッグツール用: スピン演出を数秒見せた後、ボールを目標ポケット中心へワープさせて静止させる。
    /// 以降は RouletteBallPocketDetector が通常どおり着地を確定する。
    /// </summary>
    async UniTaskVoid WarpBallToForcedPocketAsync(int pocketNumber)
    {
        BetArea target = FindPocketBetArea(pocketNumber);
        if (target == null)
        {
            Debug.LogWarning($"[DebugTools] ポケット {pocketNumber} の BetArea が見つかりません");
            return;
        }

        // 演出として3秒だけ通常のスピンを見せる
        await UniTask.Delay(System.TimeSpan.FromSeconds(3.0), cancellationToken: this.GetCancellationTokenOnDestroy());

        if (ballRb == null) return;

        // ポケットコライダー中心のやや上へ配置し、ホイールとの相対速度をゼロにする（上方向は卓基準）
        Vector3 pocketCenter = target.TryGetComponent<Collider>(out Collider pocketCollider)
            ? pocketCollider.bounds.center
            : target.transform.position;
        ballRb.position        = pocketCenter + rb.transform.up * 0.01f;
        ballRb.linearVelocity  = rb.GetPointVelocity(pocketCenter);
        ballRb.angularVelocity = Vector3.zero;
        Debug.Log($"[DebugTools] ボールをポケット {pocketNumber} へワープしました");
    }

    /// <summary>デバッグツール用: 確定ポケットが目標と異なる場合に結果を上書きする</summary>
    BetArea ApplyRouletteDebugOverride(BetArea settledArea)
    {
        if (!CasinoDebugState.RouletteForceEnabled) return settledArea;
        BetArea target = FindPocketBetArea(CasinoDebugState.RouletteForcedPocket);
        if (target == null || target == settledArea) return settledArea;
        Debug.LogWarning($"[DebugTools] 着地={settledArea?.Role} → 強制={target.Role} に結果を上書きします");
        return target;
    }
#endif

    public void DropBall(BaseEventData evt)
    {
        // ネットワーク卓のボール投下はホスト権威ループだけが行う
        if (m_NetworkBridge != null && m_NetworkBridge.IsNetworkTable)
            return;

        DropBallInternal();
    }

    void DropBallInternal()
    {
        // 卓基準の重力を FixedUpdate で自前に与えている間は、ワールド重力を二重に効かせない
        ballRb.useGravity = !m_BallGravityOverridden;
        m_IsBallRolling = true;
    }

    public void DisplayHologramBetArea(BaseEventData evt) => DisplayHologramBetAreaAsync(evt).Forget();

    async UniTaskVoid DisplayHologramBetAreaAsync(BaseEventData evt)
    {
        CancellationToken presentationToken = m_PresentationSessionToken;
        if (!IsCurrentPresentationSession(presentationToken)) return;
        AudioManager.Instance.PlaySE(SeType.RouletteHologramShow);
        m_EscapeAction.Disable();
        m_BetAreaEntryFov = CameraManager.Instance.FOVFitter.fieldOfViewDegree;

        var roulette = CameraManager.Instance.ModelUICameraCtrl.Roulette;

        m_Hologram.DisplayGroup.gameObject.SetActive(true);

        Tween fovTw = DOTween.To(
            () => CameraManager.Instance.FOVFitter.fieldOfViewDegree,
            x => CameraManager.Instance.FOVFitter.fieldOfViewDegree = x,
            112.0f, 0.25f);

        await UniTask.WhenAll(
            CameraManager.Instance.ModelUICameraCtrl.ShowGroup(m_Hologram.BetAreaGroup, 0.25f),
            CameraManager.Instance.UICanvasCtrl.HideCancelPanel(),
            CameraManager.Instance.ModelUICameraCtrl.HideGroup(roulette.Bet),
            CameraManager.Instance.ModelUICameraCtrl.ShowGroup(m_Hologram.LightGroup, 0.25f),
            SlideInFromOffCamera(
            m_Hologram.DisplayGroup.transform,
            m_Hologram.SetDisplay.position,
            Vector2.right,
            m_Hologram.HoloDisplayDuration,
            CameraManager.Instance.Casino_MainCameraCtrl.MainCamera),
            fovTw.AsyncWaitForCompletion().AsUniTask()
            );

        if (!IsCurrentPresentationSession(presentationToken)) return;
        m_RoulettePhase = RoulettePhase.Bet;
        await CameraManager.Instance.UICanvasCtrl.ShowCancelPanel(GetHologramBackEvent());
        if (!IsCurrentPresentationSession(presentationToken)) return;
        m_EscapeAction.Enable();
        InitializeHybridNavigationForBetPhase();
    }

    public async UniTask HideHologramBetArea(RoulettePhase nextPhase)
    {
        CancellationToken presentationToken = m_PresentationSessionToken;
        AudioManager.Instance.PlaySE(SeType.RouletteHologramHide);
        ClearRouletteActionHover();
        HideItemHighlight();
        HideRegionHighlight();

        await UniTask.WhenAll(
            CameraManager.Instance.ModelUICameraCtrl.HideGroup(m_Hologram.BetAreaGroup),
            CameraManager.Instance.ModelUICameraCtrl.HideGroup(m_Hologram.LightGroup),
            SlideOutFromOnCamera(
            m_Hologram.DisplayGroup.transform,
            m_Hologram.SetDisplay.position,
            Vector2.right,
            m_Hologram.HoloDisplayDuration,
            CameraManager.Instance.Casino_MainCameraCtrl.MainCamera)
            );

        if (!IsCurrentPresentationSession(presentationToken)) return;
        m_Hologram.DisplayGroup.gameObject.SetActive(false);

        m_RoulettePhase = nextPhase;
    }

    async UniTask SlideInFromOffCamera(
        Transform obj,
        Vector3 toPosition,
        Vector2 slideInFrom,
        float duration,
        Camera cam = null)
    {
        cam ??= Camera.main;

        Vector3 vpTarget = cam.WorldToViewportPoint(toPosition);
        Vector3 vpStart = vpTarget + new Vector3(slideInFrom.x, slideInFrom.y, 0f) * 2f;
        vpStart.z = vpTarget.z;

        obj.position = cam.ViewportToWorldPoint(vpStart);
        await obj.DOMove(toPosition, duration).AsyncWaitForCompletion().AsUniTask();
    }
    async UniTask SlideOutFromOnCamera(
        Transform obj,
        Vector3 fromPosition,
        Vector2 slideOutTo,
        float duration,
        Camera cam = null)
    {
        cam ??= Camera.main;

        Vector3 vpFrom = cam.WorldToViewportPoint(fromPosition);
        Vector3 vpEnd = vpFrom + new Vector3(slideOutTo.x, slideOutTo.y, 0f) * 2f;
        vpEnd.z = vpFrom.z;

        obj.position = fromPosition;
        await obj.DOMove(cam.ViewportToWorldPoint(vpEnd), duration).AsyncWaitForCompletion().AsUniTask();
    }

    [ContextMenu("ToggleCam")]
    void ToggleStartRouletteCam(BaseEventData evt) => ToggleStartRouletteCamAsync(evt).Forget();

    async UniTaskVoid ToggleStartRouletteCamAsync(BaseEventData evt)
    {
        CancellationToken presentationToken = m_PresentationSessionToken;
        if (!IsCurrentPresentationSession(presentationToken)) return;
        if (m_RoulettePhase != RoulettePhase.Bet) return;
        if (m_RoulettePhase == RoulettePhase.Bet &&
            m_CurrentDevice == ActiveDevice.Gamepad &&
            !m_AllowRouletteReadySubmitThisFrame)
        {
            return;
        }

        bool isNetworkTable = m_NetworkBridge != null && m_NetworkBridge.IsNetworkTable;
        if (isNetworkTable &&
            (m_NetworkBridge.LocalSeatIndex < 0 || m_LocalBetConfirmed ||
             m_NetworkBetWindowClosed || m_NetworkBridge.Session.RoundInProgress))
        {
            return;
        }

        // 入力欄の編集中でも、準備完了は画面に見えている金額で確定する。
        m_BetListUI?.ClearFocus();
        if (m_BetListUI == null || m_BetListUI.ChipCounts.Count == 0) return;

        if (SpaceCasino.UI.TutorialCasino.Owns(this) &&
            (m_BetListUI.ChipCounts.Count != 1 || !m_BetListUI.ChipCounts.TryGetValue(BettingDividend.Red, out int redBet) || redBet <= 0)) return;
        AudioManager.Instance.PlaySE(SeType.RouletteSpinStart);
        m_EscapeAction.Disable();
        CameraManager.Instance.UICanvasCtrl.HideCancelPanel().Forget();
        // 演出を待っている間も、確定済みの賭け先や金額は変更させない。
        m_RoulettePhase = RoulettePhase.None;
        _ = HideHologramBetArea(RoulettePhase.StartRoulette);
        int maxBetChips = m_PlayerData != null ? m_PlayerData.StarChip : 0;
        int totalBetChips = Mathf.Min(m_BetListUI.ChipCounts.Values.Sum(), maxBetChips);
        Debug.Log(totalBetChips + " 賭けた");
        m_PlayerData.StarChip -= totalBetChips;
        m_ResultBetChips = totalBetChips;
        CameraManager.Instance.UICanvasCtrl.ClearCasinoRoundResult(this);
        SpaceCasino.UI.TutorialCasino.Paid(this, totalBetChips);

        if (isNetworkTable)
        {
            m_LocalBetConfirmed = true;
            m_LocalBetAccepted = false;
            m_LocalSettlementComplete = false;

            // ⚠️ 精算開始フラグもここで必ず落とすこと。ソロで1回精算した卓は
            //    ResetLocalNetworkRoundState を通らないので、立てっぱなしのまま
            //    セッションへ持ち込まれ、以後どの経路でも返金が効かなくなる。
            m_LocalSettlementStarted = false;

            m_LocalConfirmedBetChips = totalBetChips;
            CancellationToken token = m_NetworkCts != null
                ? m_NetworkCts.Token
                : this.GetCancellationTokenOnDestroy();
            AwaitLocalBetAcceptanceAsync(m_NetworkBridge.LocalSeatIndex, token).Forget();
        }

        // 控除済みのベットを追跡してから表示を待つ。演出の中断で返金記録を失わない。
        await CameraManager.Instance.ModelUICameraCtrl.SetCurrentChipsHeldValue();
        if (!IsCurrentPresentationSession(presentationToken)) return;

        var roulette = CameraManager.Instance.ModelUICameraCtrl.Roulette;

        _ = CameraManager.Instance.Casino_MainCameraCtrl.transform
            .DOMove(m_StartRouletteCameraTrans.position, 1.5f)
            .SetEase(Ease.InSine);
        CameraManager.Instance.Casino_MainCameraCtrl.TweenToRotation(m_StartRouletteCameraTrans.rotation, 1.5f).Forget();
        _ = DOTween.To(() => CameraManager.Instance.FOVFitter.fieldOfViewDegree,
            x => CameraManager.Instance.FOVFitter.fieldOfViewDegree = x,
            60.0f, 1.5f);

        m_StartRouletteVolume.weight = 0;
        m_StartRouletteVolume.gameObject.SetActive(true);
        _ = DOTween.To(() => m_StartRouletteVolume.weight, x => m_StartRouletteVolume.weight = x, 1f, 1.5f);

        await UniTask.WhenAll(
            CameraManager.Instance.UICanvasCtrl.SetLetterbox(0.123f, 1.5f),
            CameraManager.Instance.ModelUICameraCtrl.HideGroup(roulette.Bet),
            CameraManager.Instance.ModelUICameraCtrl.HideGroup(roulette.Ready)
            );
        if (!IsCurrentPresentationSession(presentationToken)) return;
        _ = CameraManager.Instance.ModelUICameraCtrl.ShowGroup(roulette.StartRoulette);

        // ネットワーク卓: ここからは全員のベット確定待ち → 卓オーナーの「スタート」待ち。
        // 状況表示と開始ボタンの活殺はこのループが受け持つ。
        if (isNetworkTable)
        {
            CancellationToken waitToken = m_NetworkCts != null
                ? m_NetworkCts.Token
                : this.GetCancellationTokenOnDestroy();
            RunNetworkSpinWaitUiAsync(waitToken).Forget();
        }
    }

    internal static bool IsBetWin(BettingDividend result, BettingDividend bet)
    {
        if (result == bet) return true;

        int num = (int)result;
        if (num < 1 || num > 36) return false;

        return bet switch
        {
            BettingDividend.LowNum       => num >= 1 && num <= 18,
            BettingDividend.HighNum      => num >= 19 && num <= 36,
            BettingDividend.Even         => num % 2 == 0,
            BettingDividend.Odd          => num % 2 == 1,
            BettingDividend.Red          => s_RedNumbers.Contains(num),
            BettingDividend.Black        => !s_RedNumbers.Contains(num),
            BettingDividend._1st12       => num >= 1 && num <= 12,
            BettingDividend._2nd12       => num >= 13 && num <= 24,
            BettingDividend._3rd12       => num >= 25 && num <= 36,
            BettingDividend.FirstColumn  => num % 3 == 1,
            BettingDividend.SecondColumn => num % 3 == 2,
            BettingDividend.ThirdColumn  => num % 3 == 0,
            _ => s_BetNumbers.TryGetValue(bet, out var nums) && nums.Contains(num)
        };
    }

    static readonly HashSet<int> s_RedNumbers = new HashSet<int>
        { 1, 3, 5, 7, 9, 12, 14, 16, 18, 19, 21, 23, 25, 27, 30, 32, 34, 36 };

    static readonly Dictionary<BettingDividend, HashSet<int>> s_BetNumbers = new Dictionary<BettingDividend, HashSet<int>>
    {
        { BettingDividend._1to6,   new HashSet<int> { 1,2,3,4,5,6 } },
        { BettingDividend._4to9,   new HashSet<int> { 4,5,6,7,8,9 } },
        { BettingDividend._7to12,  new HashSet<int> { 7,8,9,10,11,12 } },
        { BettingDividend._10to15, new HashSet<int> { 10,11,12,13,14,15 } },
        { BettingDividend._13to18, new HashSet<int> { 13,14,15,16,17,18 } },
        { BettingDividend._16to21, new HashSet<int> { 16,17,18,19,20,21 } },
        { BettingDividend._19to24, new HashSet<int> { 19,20,21,22,23,24 } },
        { BettingDividend._22to27, new HashSet<int> { 22,23,24,25,26,27 } },
        { BettingDividend._25to30, new HashSet<int> { 25,26,27,28,29,30 } },
        { BettingDividend._28to33, new HashSet<int> { 28,29,30,31,32,33 } },
        { BettingDividend._31to36, new HashSet<int> { 31,32,33,34,35,36 } },

        { BettingDividend._1_2_4_5,     new HashSet<int> { 1,2,4,5 } },
        { BettingDividend._4_5_7_8,     new HashSet<int> { 4,5,7,8 } },
        { BettingDividend._7_8_10_11,   new HashSet<int> { 7,8,10,11 } },
        { BettingDividend._10_11_13_14, new HashSet<int> { 10,11,13,14 } },
        { BettingDividend._13_14_16_17, new HashSet<int> { 13,14,16,17 } },
        { BettingDividend._16_17_19_20, new HashSet<int> { 16,17,19,20 } },
        { BettingDividend._19_20_22_23, new HashSet<int> { 19,20,22,23 } },
        { BettingDividend._22_23_25_26, new HashSet<int> { 22,23,25,26 } },
        { BettingDividend._25_26_28_29, new HashSet<int> { 25,26,28,29 } },
        { BettingDividend._28_29_31_32, new HashSet<int> { 28,29,31,32 } },
        { BettingDividend._31_32_34_35, new HashSet<int> { 31,32,34,35 } },

        { BettingDividend._2_3_5_6,     new HashSet<int> { 2,3,5,6 } },
        { BettingDividend._5_6_8_9,     new HashSet<int> { 5,6,8,9 } },
        { BettingDividend._8_9_11_12,   new HashSet<int> { 8,9,11,12 } },
        { BettingDividend._11_12_14_15, new HashSet<int> { 11,12,14,15 } },
        { BettingDividend._14_15_17_18, new HashSet<int> { 14,15,17,18 } },
        { BettingDividend._17_18_20_21, new HashSet<int> { 17,18,20,21 } },
        { BettingDividend._20_21_23_24, new HashSet<int> { 20,21,23,24 } },
        { BettingDividend._23_24_26_27, new HashSet<int> { 23,24,26,27 } },
        { BettingDividend._26_27_29_30, new HashSet<int> { 26,27,29,30 } },
        { BettingDividend._29_30_32_33, new HashSet<int> { 29,30,32,33 } },
        { BettingDividend._32_33_35_36, new HashSet<int> { 32,33,35,36 } },

        { BettingDividend._1_2_3,    new HashSet<int> { 1,2,3 } },
        { BettingDividend._4_5_6,    new HashSet<int> { 4,5,6 } },
        { BettingDividend._7_8_9,    new HashSet<int> { 7,8,9 } },
        { BettingDividend._10_11_12, new HashSet<int> { 10,11,12 } },
        { BettingDividend._13_14_15, new HashSet<int> { 13,14,15 } },
        { BettingDividend._16_17_18, new HashSet<int> { 16,17,18 } },
        { BettingDividend._19_20_21, new HashSet<int> { 19,20,21 } },
        { BettingDividend._22_23_24, new HashSet<int> { 22,23,24 } },
        { BettingDividend._25_26_27, new HashSet<int> { 25,26,27 } },
        { BettingDividend._28_29_30, new HashSet<int> { 28,29,30 } },
        { BettingDividend._31_32_33, new HashSet<int> { 31,32,33 } },
        { BettingDividend._34_35_36, new HashSet<int> { 34,35,36 } },

        { BettingDividend._1_2,   new HashSet<int> { 1,2 } },
        { BettingDividend._2_3,   new HashSet<int> { 2,3 } },
        { BettingDividend._4_5,   new HashSet<int> { 4,5 } },
        { BettingDividend._5_6,   new HashSet<int> { 5,6 } },
        { BettingDividend._7_8,   new HashSet<int> { 7,8 } },
        { BettingDividend._8_9,   new HashSet<int> { 8,9 } },
        { BettingDividend._10_11, new HashSet<int> { 10,11 } },
        { BettingDividend._11_12, new HashSet<int> { 11,12 } },
        { BettingDividend._13_14, new HashSet<int> { 13,14 } },
        { BettingDividend._14_15, new HashSet<int> { 14,15 } },
        { BettingDividend._16_17, new HashSet<int> { 16,17 } },
        { BettingDividend._17_18, new HashSet<int> { 17,18 } },
        { BettingDividend._19_20, new HashSet<int> { 19,20 } },
        { BettingDividend._20_21, new HashSet<int> { 20,21 } },
        { BettingDividend._22_23, new HashSet<int> { 22,23 } },
        { BettingDividend._23_24, new HashSet<int> { 23,24 } },
        { BettingDividend._25_26, new HashSet<int> { 25,26 } },
        { BettingDividend._26_27, new HashSet<int> { 26,27 } },
        { BettingDividend._28_29, new HashSet<int> { 28,29 } },
        { BettingDividend._29_30, new HashSet<int> { 29,30 } },
        { BettingDividend._31_32, new HashSet<int> { 31,32 } },
        { BettingDividend._32_33, new HashSet<int> { 32,33 } },
        { BettingDividend._34_35, new HashSet<int> { 34,35 } },
        { BettingDividend._35_36, new HashSet<int> { 35,36 } },

        { BettingDividend._1_4,   new HashSet<int> { 1,4 } },
        { BettingDividend._2_5,   new HashSet<int> { 2,5 } },
        { BettingDividend._3_6,   new HashSet<int> { 3,6 } },
        { BettingDividend._4_7,   new HashSet<int> { 4,7 } },
        { BettingDividend._5_8,   new HashSet<int> { 5,8 } },
        { BettingDividend._6_9,   new HashSet<int> { 6,9 } },
        { BettingDividend._7_10,  new HashSet<int> { 7,10 } },
        { BettingDividend._8_11,  new HashSet<int> { 8,11 } },
        { BettingDividend._9_12,  new HashSet<int> { 9,12 } },
        { BettingDividend._10_13, new HashSet<int> { 10,13 } },
        { BettingDividend._11_14, new HashSet<int> { 11,14 } },
        { BettingDividend._12_15, new HashSet<int> { 12,15 } },
        { BettingDividend._13_16, new HashSet<int> { 13,16 } },
        { BettingDividend._14_17, new HashSet<int> { 14,17 } },
        { BettingDividend._15_18, new HashSet<int> { 15,18 } },
        { BettingDividend._16_19, new HashSet<int> { 16,19 } },
        { BettingDividend._17_20, new HashSet<int> { 17,20 } },
        { BettingDividend._18_21, new HashSet<int> { 18,21 } },
        { BettingDividend._19_22, new HashSet<int> { 19,22 } },
        { BettingDividend._20_23, new HashSet<int> { 20,23 } },
        { BettingDividend._21_24, new HashSet<int> { 21,24 } },
        { BettingDividend._22_25, new HashSet<int> { 22,25 } },
        { BettingDividend._23_26, new HashSet<int> { 23,26 } },
        { BettingDividend._24_27, new HashSet<int> { 24,27 } },
        { BettingDividend._25_28, new HashSet<int> { 25,28 } },
        { BettingDividend._26_29, new HashSet<int> { 26,29 } },
        { BettingDividend._27_30, new HashSet<int> { 27,30 } },
        { BettingDividend._28_31, new HashSet<int> { 28,31 } },
        { BettingDividend._29_32, new HashSet<int> { 29,32 } },
        { BettingDividend._30_33, new HashSet<int> { 30,33 } },
        { BettingDividend._31_34, new HashSet<int> { 31,34 } },
        { BettingDividend._32_35, new HashSet<int> { 32,35 } },
        { BettingDividend._33_36, new HashSet<int> { 33,36 } },
    };

    int GetMultiplier(BettingDividend bet)
    {
        if ((int)bet <= (int)BettingDividend._36)
            return 35;

        return bet switch
        {
            BettingDividend.LowNum or BettingDividend.HighNum or
            BettingDividend.Even or BettingDividend.Odd or
            BettingDividend.Red or BettingDividend.Black => 1,

            BettingDividend._1st12 or BettingDividend._2nd12 or BettingDividend._3rd12 or
            BettingDividend.FirstColumn or BettingDividend.SecondColumn or BettingDividend.ThirdColumn => 2,

            _ when s_BetNumbers.TryGetValue(bet, out var nums) => nums.Count switch
            {
                6 => 5,
                4 => 8,
                3 => 11,
                2 => 17,
                _ => 0
            },
            _ => 0
        };
    }

    int CalculateWinChips(BettingDividend bet, int chipCount)
        => chipCount * GetMultiplier(bet);

    async UniTask ShowResult(int targetNumber, int pocketNumber, CancellationToken presentationToken)
    {
        int tutorialEpoch = m_TutorialRouletteEpoch;
        if (m_TutorialRouletteCancelled || tutorialEpoch != m_TutorialRouletteEpoch) throw new OperationCanceledException();
        int tutorialBet = SpaceCasino.UI.TutorialCasino.Owns(this) ? SpaceCasino.UI.TutorialFlow.Progress.PendingCasinoRefund : 0;
        m_PlayerData.StarChip += targetNumber;
        SpaceCasino.UI.TutorialCasino.Settled(this, targetNumber > tutorialBet);
        await CameraManager.Instance.ModelUICameraCtrl.SetCurrentChipsHeldValue();
        if (!IsCurrentPresentationSession(presentationToken)) return;
        m_ResultReplayRequested = false;
        UIcanvasCtrl ui = CameraManager.Instance.UICanvasCtrl;
        ui.Roulette.ResultTMP.transform.parent.gameObject.SetActive(false);
        if (!IsLocalRouletteResultUiActive()) return;
        m_ResultHidden = false;
        bool instant = false;
#if UNITY_EDITOR || SPACECASINO_DEBUG
        m_ResultHidden = CasinoDebugState.RouletteResultMode == CasinoDebugState.RouletteResultDisplay.Hidden;
        instant = m_ResultHidden || CasinoDebugState.RouletteResultMode == CasinoDebugState.RouletteResultDisplay.Instant;
#endif
        if (!m_ResultHidden) AudioManager.Instance.PlaySE(SeType.RouletteResultReveal);
        bool canAdvance = m_PlayerData.StarChip > 0 &&
            (m_NetworkBridge == null || !m_NetworkBridge.IsNetworkTable || m_NetworkBridge.IsLocalSeatOwner);
        ui.PresentCasinoRoundResult(this,
            SpaceCasino.Casino.Result.CasinoRoundResult.FromSettlement(
                SpaceCasino.Casino.Result.CasinoGameKind.Roulette,
                targetNumber > 0 ? SpaceCasino.Casino.Result.CasinoResultOutcome.Win : SpaceCasino.Casino.Result.CasinoResultOutcome.Lose,
                m_ResultBetChips, targetNumber, m_PlayerData.StarChip,
                SpaceCasino.Casino.Result.CasinoResultReason.RoulettePocket, pocketNumber),
            () => m_ResultReplayRequested = true, ReleaseObject, canAdvance, visible: !m_ResultHidden, instant: instant);
        m_EscapeAction?.Enable();
        Debug.Log($"結果: {targetNumber}");
    }

    /// <summary>
    /// 結果演出（配当の数字・レターボックス・スピン用Volume）を即座に畳む。
    /// ⚠️ 通常は <see cref="ResetCameraPosition"/> がトゥイーンで畳んでいる。あちらはカメラも
    ///    動かすので、既に卓を離れた後（カメラは離席側が戻し済み）には使えない。
    ///    畳む対象を増やしたら両方に反映すること。
    /// </summary>
    void ClearResultPresentation()
    {
        // 未着席の卓や、以前のラウンドから別卓の共有表示を畳まない。
        if (s_PresentationOwner != this) return;
        StopReadyUiTween();
        s_PresentationOwner = null;
        m_PresentationSessionToken = default;
        UIcanvasCtrl ui = CameraManager.Instance?.UICanvasCtrl;
        ui?.ClearCasinoRoundResult(this);
        if (ui != null)
        {
            TMPro.TextMeshProUGUI resultTmp = ui.Roulette.ResultTMP;
            if (resultTmp != null)
            {
                resultTmp.DOKill();
                resultTmp.transform.parent.gameObject.SetActive(false);
                resultTmp.color = new Color(resultTmp.color.r, resultTmp.color.g, resultTmp.color.b, 1.0f);
            }
            ui.SetLetterbox(0.0f, 0f).Forget();
        }

        if (m_StartRouletteVolume != null)
        {
            // ⚠️ この DOKill は今のところ空振りする。weight を動かす DOTween.To は
            //    SetTarget を付けていないので、Volume を対象にした Kill には当たらない。
            //    直後の代入で目的は足りているが、「Kill したから上書きされない」とは読まないこと。
            m_StartRouletteVolume.DOKill();
            m_StartRouletteVolume.weight = 0f;
            m_StartRouletteVolume.gameObject.SetActive(false);
        }
    }

    async UniTask ResetCameraPosition(bool onEnd = false)
    {
        CancellationToken presentationToken = m_PresentationSessionToken;
        if (!IsCurrentPresentationSession(presentationToken)) return;
        CameraManager.Instance?.UICanvasCtrl?.ClearCasinoRoundResult(this);
        m_RoulettePhase = RoulettePhase.None;
        HideRegionHighlight();

        float dura = 0.5f;
        Transform c = CameraManager.Instance.Casino_MainCameraCtrl.transform;
        UIcanvasCtrl.RouletteUI rouletteUI = CameraManager.Instance.UICanvasCtrl.Roulette;

        Sequence seq = DOTween.Sequence();

        Tween posTw = c.DOMove(m_DefaultCameraPosTrans.position, dura);
        UniTask rotTask = CameraManager.Instance.Casino_MainCameraCtrl.TweenToRotation(m_DefaultCameraPosTrans.rotation, dura);
        Tween volumeTw =
            DOTween.To(() => m_StartRouletteVolume.weight, x => m_StartRouletteVolume.weight = x, 0f, dura)
            .OnComplete(() => m_StartRouletteVolume.gameObject.SetActive(false));
        Tween resultTextTw = 
            rouletteUI.ResultTMP.DOFade(0.0f, dura).OnComplete(() =>
                {
                    rouletteUI.ResultTMP.transform.parent.gameObject.SetActive(false);
                    rouletteUI.ResultTMP.color = 
                    new Color(rouletteUI.ResultTMP.color.r, rouletteUI.ResultTMP.color.g, rouletteUI.ResultTMP.color.b, 1.0f);
                });
        Tween fovTw =
            DOTween.To(() => CameraManager.Instance.FOVFitter.fieldOfViewDegree,
            x => CameraManager.Instance.FOVFitter.fieldOfViewDegree = x,
            m_SaveFov, dura);

        UniTask letterboxTask = CameraManager.Instance.UICanvasCtrl.SetLetterbox(0.0f, dura);
        _ = seq.Join(posTw)
            .Join(volumeTw)
            .Join(resultTextTw)
            .Join(fovTw);

        await UniTask.WhenAll(seq.AsyncWaitForCompletion().AsUniTask(), rotTask, letterboxTask);

        if (!IsCurrentPresentationSession(presentationToken)) return;

        if (onEnd == true) return;
        var roulette = CameraManager.Instance.ModelUICameraCtrl.Roulette;
        CameraManager.Instance.ModelUICameraCtrl.ShowGroup(roulette.Bet).Forget();
    }

    void ResetBallPosAndTorque()
    {
        ResetBallPosAndTorqueAsync(this.GetCancellationTokenOnDestroy()).Forget();
    }

    async UniTask ResetBallPosAndTorqueAsync(CancellationToken cancellationToken)
    {
        ballRb.useGravity = false;

        await UniTask.WaitUntil(() => ballRb.useGravity == false,
            cancellationToken: cancellationToken);

        ballRb.transform.localPosition = m_InitBallLocalPos;

        // ゲストのストリーム再生中はKinematicのため、Transformだけ戻して物理速度には触れない
        if (!rb.isKinematic)
            rb.angularVelocity = Vector3.zero;
        if (!ballRb.isKinematic)
        {
            ballRb.angularVelocity = Vector3.zero;
            ballRb.linearVelocity = Vector3.zero;
        }
    }

    private bool TryGetBetAreaPoint(out BetArea area, out Vector3 point, out Vector3 normal)
    {
        area = null;
        point = normal = Vector3.zero;
        if (GameUiBetCanvas != null && GameUiBetCanvas.IsVisible) return false;
        var cam = CameraManager.Instance?.Casino_MainCameraCtrl?.MainCamera;
        if (cam == null) return false;

        var screenPos = GetRouletteInteractionScreenPosition();
        var ray = cam.ScreenPointToRay(screenPos);

        if (Physics.Raycast(ray, out RaycastHit hit, Mathf.Infinity, m_BetAreaLayer))
        {
            if (!hit.collider.TryGetComponent<BetArea>(out area))
                area = hit.collider.GetComponentInParent<BetArea>();
            if (area != null)
            {
                point = GetBetAreaHighlightPosition(area);
                normal = GetBetAreaVisibleNormal(area);
                return true;
            }
        }
        return false;
    }

#if UNITY_EDITOR
    void OnDrawGizmos()
    {
        float rayDis = 5.0f;
        Vector3 origin = ballRb.transform.position;
        Vector3 direction = Vector3.down;

        Gizmos.color = Color.white;
        Gizmos.DrawRay(origin, direction * rayDis);

        if (Application.isPlaying)
        {
            Ray ray = new Ray(origin, direction);
            if (Physics.Raycast(ray, out RaycastHit hit, rayDis, m_InnerAreaLayer))
            {
                Gizmos.color = Color.red;
                Gizmos.DrawSphere(hit.point, 0.05f);
            }
        }
    }
#endif

    [Serializable]
    class HologramBedArea
    {
        [Range(0,1)] public float HoloDisplayDuration = 0.5f;
        #pragma warning disable CS0649
        public RendererGroupAlpha BetAreaGroup;
        public RendererGroupAlpha LightGroup;
        public RendererGroupAlpha DisplayGroup;
        public Transform SetDisplay;
        #pragma warning restore CS0649
    }
}

public enum BettingDividend
{
    _0,
    _1,
    _2,
    _3,
    _4,
    _5,
    _6,
    _7,
    _8,
    _9,
    _10,
    _11,
    _12,
    _13,
    _14,
    _15,
    _16,
    _17,
    _18,
    _19,
    _20,
    _21,
    _22,
    _23,
    _24,
    _25,
    _26,
    _27,
    _28,
    _29,
    _30,
    _31,
    _32,
    _33,
    _34,
    _35,
    _36,
    LowNum,
    Even,
    Red,
    Black,
    Odd,
    HighNum,
    _1st12,
    _2nd12,
    _3rd12,
    FirstColumn,
    SecondColumn,
    ThirdColumn,
    _1to6,
    _4to9,
    _7to12,
    _10to15,
    _13to18,
    _16to21,
    _19to24,
    _22to27,
    _25to30,
    _28to33,
    _31to36,
    _1_2_4_5,
    _4_5_7_8,
    _7_8_10_11,
    _10_11_13_14,
    _13_14_16_17,
    _16_17_19_20,
    _19_20_22_23,
    _22_23_25_26,
    _25_26_28_29,
    _28_29_31_32,
    _31_32_34_35,
    _2_3_5_6,
    _5_6_8_9,
    _8_9_11_12,
    _11_12_14_15,
    _14_15_17_18,
    _17_18_20_21,
    _20_21_23_24,
    _23_24_26_27,
    _26_27_29_30,
    _29_30_32_33,
    _32_33_35_36,
    _1_2_3,
    _4_5_6,
    _7_8_9,
    _10_11_12,
    _13_14_15,
    _16_17_18,
    _19_20_21,
    _22_23_24,
    _25_26_27,
    _28_29_30,
    _31_32_33,
    _34_35_36,
    _1_2,
    _2_3,
    _4_5,
    _5_6,
    _7_8,
    _8_9,
    _10_11,
    _11_12,
    _13_14,
    _14_15,
    _16_17,
    _17_18,
    _19_20,
    _20_21,
    _22_23,
    _23_24,
    _25_26,
    _26_27,
    _28_29,
    _29_30,
    _31_32,
    _32_33,
    _34_35,
    _35_36,
    _1_4,
    _2_5,
    _3_6,
    _4_7,
    _5_8,
    _6_9,
    _7_10,
    _8_11,
    _9_12,
    _10_13,
    _11_14,
    _12_15,
    _13_16,
    _14_17,
    _15_18,
    _16_19,
    _17_20,
    _18_21,
    _19_22,
    _20_23,
    _21_24,
    _22_25,
    _23_26,
    _24_27,
    _25_28,
    _26_29,
    _27_30,
    _28_31,
    _29_32,
    _30_33,
    _31_34,
    _32_35,
    _33_36,
}

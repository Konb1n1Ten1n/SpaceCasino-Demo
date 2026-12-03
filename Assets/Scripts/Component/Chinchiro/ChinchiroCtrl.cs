using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using UnityEngine;
using UnityEngine.Events;
using Random = UnityEngine.Random;

public enum ChinchiroFlow
{
    None,
    DealerSelection,
    Betting,
    DealerRoll,
    PlayerRoll,
    Settlement,
    Completed,
}

public readonly struct ChinchiroSettlement
{
    public int ChildSlotIndex { get; }
    public ChinchiroOutcome Outcome { get; }
    public int Bet { get; }
    public int Multiplier { get; }
    public int DealerPayment { get; }
    public int ChildNetDelta { get; }

    public ChinchiroSettlement(
        int childSlotIndex,
        ChinchiroOutcome outcome,
        int bet,
        int multiplier,
        int dealerPayment)
    {
        ChildSlotIndex = childSlotIndex;
        Outcome = outcome;
        Bet = bet;
        Multiplier = multiplier;
        DealerPayment = dealerPayment;
        ChildNetDelta = outcome switch
        {
            ChinchiroOutcome.ChildWin => dealerPayment,
            ChinchiroOutcome.DealerWin => -bet * multiplier,
            ChinchiroOutcome.NoHandDraw => -bet,
            _ => 0,
        };
    }
}

public sealed partial class ChinchiroCtrl : MonoBehaviour, ICasinoInteractable
{
    [Serializable]
    sealed class PlayerSlot
    {
        public bool isLocalPlayer;
        public bool isNPC;
        public bool isRemotePlayer;
        public string remoteName;
        public NpcStrength npcStrength;
        public int npcInitialChips = 1000;

        [NonSerialized] public int chips;
    }

    const int ParticipantCount = 4;
    /// <summary>1ラウンドで賭ける子の人数。親を除いた全員</summary>
    public const int ChildCount = ParticipantCount - 1;
    const int ChildPlayerCount = ParticipantCount;
    const int NpcCount = ParticipantCount - 1;
    const int LocalPlayerSlotIndex = 0;
    const int FirstNpcSlotIndex = LocalPlayerSlotIndex + 1;
    /// <summary>役の最大倍率。ベット上限（所持 ÷ この値）と親の支払い余力の計算に使う</summary>
    public const int MaximumMultiplier = 5;
    /// <summary>1人が振れる最大回数。役が出なければこの回数まで振り直す</summary>
    public const int MaximumRollAttempts = 3;
    const int PotSeatIndex = -1;
    const HideFlags GeneratedSeatAnchorHideFlags = HideFlags.HideInHierarchy | HideFlags.NotEditable;
    static ChinchiroCtrl s_ActiveInstance;

    [Header("Interaction")]
    [SerializeField, Tooltip("インタラクト対象に表示する文言")]
    string m_InteractionPrompt;
    [SerializeField, Tooltip("インタラクト開始時に呼び出すイベント")]
    UnityEvent m_InteractEvent;
    [SerializeField, Tooltip("ゲーム終了時に呼び出すイベント")]
    UnityEvent m_ReleaseEvent;

    [Header("Chinchiro")]
    [SerializeField, Tooltip("ローカルプレイヤーのチップデータ")]
    CharaSO m_PlayerData;
    [SerializeField, Tooltip("マルチプレイ同期ブリッジ（同一GameObject。ソロ専用卓ではnull可）")]
    SpaceCasino.Network.ChinchiroNetworkBridge m_NetworkBridge;
    [SerializeField, Tooltip("子として参加する3人のNPCデータ")]
    NPCCharaSO[] m_NpcData = new NPCCharaSO[NpcCount];
    [SerializeField, Tooltip("チンチロの演出とUIを担当するView")]
    ChinchiroView m_View;
    [SerializeField, Tooltip("ゲーム中に無効化するインタラクト用Collider")]
    Collider m_InteractionCollider;
    [SerializeField, Tooltip("親NPCへのチップ移動データの基準位置")]
    Transform m_DealerChipAnchor;
    [SerializeField, Tooltip("着席時に生成するNPCの親Transform。未設定時はChinchiro自身を親にします")]
    Transform m_NpcSpawnParent;
    [SerializeField, Tooltip("NPCを席アンカーから配置するローカルオフセット")]
    Vector3 m_NpcSeatOffset;
    [SerializeField, Tooltip("NPCを接地させる床Collider")]
    Collider m_NpcGroundCollider;
    [SerializeField, Tooltip("床上面からNPCルートまでの高さ補正")]
    float m_NpcGroundOffset;
    [SerializeField, Min(0.01f), Tooltip("生成するNPCの実効スケール。惑星上のNPC（0.45）に合わせる。卓の子として生成すると卓の縮尺を継承してしまうため、ここで打ち消す")]
    float m_NpcReferenceScale = 0.45f;
    [SerializeField, Min(0), Tooltip("ゲームに参加しない傍観NPCの人数")]
    int m_SpectatorNpcCount = 4;
    [SerializeField, Tooltip("着席中のNPCの移動・AIコンポーネントを停止する")]
    bool m_DisableSpawnedNpcBehaviours = true;
    [SerializeField, Min(0f), Tooltip("NPCがベット・ロール決定まで待機する秒数")]
    float m_NpcThinkSeconds;
    [SerializeField, Min(0f), Tooltip("NPCターンでスキップ・早送り操作を受け付ける最小秒数")]
    float m_NpcControlWindowSeconds = 0.25f;
    [SerializeField, Min(1f), Tooltip("早送り時のBowl・ダイス演出の時間倍率。力は増加させない")]
    float m_NpcFastForwardPlaybackSpeed = 3f;

    [Header("Dice Result Camera")]
    // 高さ／水平距離は「見下ろす角度」だけを決める。カメラまでの距離は
    // m_ResultCameraDiceScreenFill とダイスの実寸から実行時に求めるので、この2つの大きさ自体は効かない
    [SerializeField, Min(0.1f), Tooltip("各ダイスを見下ろす角度を決める高さ成分（比率のみ使う）")]
    float m_ResultCameraHeight = 1.35f;
    [SerializeField, Min(0f), Tooltip("各ダイスを見下ろす角度を決める水平成分（比率のみ使う）")]
    float m_ResultCameraBackOffset = 0.8f;
    [SerializeField, Range(0.1f, 0.9f), Tooltip("出目確認時にダイスが画面の高さに占める割合")]
    float m_ResultCameraDiceScreenFill = 0.32f;
    [SerializeField, Min(0f), Tooltip("ダイスCollider境界から確保するカメラ余白（下限距離。通常は効かない）")]
    float m_ResultCameraPadding = 0.005f;
    [SerializeField, Min(0.01f), Tooltip("各ダイスへカメラが移動する秒数")]
    float m_ResultCameraDuration = 0.35f;
    [SerializeField, Range(-180f, 180f), Tooltip("通常視点から結果カメラへ加えるY軸角度")]
    float m_ResultCameraYawOffset = 180f;
    [SerializeField, Min(0f), Tooltip("各ダイスを結果カメラで表示する秒数")]
    float m_ResultCameraPerDiceDisplaySeconds = 0.8f;
    [SerializeField, Min(0f), Tooltip("勝敗表示後に終了/再戦UIを表示するまでの秒数")]
    float m_ResultDisplayDuration = 1.2f;

    [Header("Seats")]
    [SerializeField, Tooltip("4席のローカル座標基準となる親Transform")]
    Transform m_SeatAnchorParent;
    [SerializeField, Tooltip("テーブル中央と親チップ基準に使用するTransform")]
    Transform m_TableCenter;
    [SerializeField, Tooltip("席の弧の中心となるローカル座標")]
    Vector3 m_SeatCenterLocalPosition;
    [SerializeField, Min(0.1f), Tooltip("席の弧のX方向の幅")]
    float m_SeatWidthX = 8.5f;
    [SerializeField, Min(0.1f), Tooltip("席の弧のZ方向の幅")]
    float m_SeatWidthZ = 8.5f;
    [SerializeField, Min(ParticipantCount), Tooltip("円形に配置する1列目の席数。ローカルプレイヤーと参加NPCはこの列だけを使用する")]
    int m_FrontRowSeatCount = ParticipantCount;
    [SerializeField, Min(0), Tooltip("1列目の外側に追加する傍観席の列数")]
    int m_BackRowCount = 1;
    [SerializeField, Min(1), Tooltip("傍観席1列あたりの席数")]
    int m_BackRowSeatCount = 4;
    [SerializeField, Min(0f), Tooltip("傍観席を1列外側へ広げるX方向の距離")]
    float m_BackRowSpacingX = 1.6f;
    [SerializeField, Min(0f), Tooltip("傍観席を1列外側へ広げるZ方向の距離")]
    float m_BackRowSpacingZ = 1.2f;
    [SerializeField, Range(0f, 1f), Tooltip("傍観席を前列の席間へずらす角度比率")]
    float m_BackRowAngularOffset = 0.5f;
    [SerializeField, Tooltip("傍観席を後列へ進めるごとに加える高さ")]
    float m_BackRowHeightOffset;
    [SerializeField, Tooltip("席に移動するカメラの高さオフセット")]
    float m_SeatHeight;
    [SerializeField, Tooltip(
        "着席時の視線を卓中央（畳の中央あたり）へ向けて見下ろさせる。" +
        "OFFにすると従来どおり水平を向く")]
    bool m_SeatLookDownAtTableCenter = true;
    [SerializeField, Range(-30f, 60f), Tooltip(
        "卓中央を向いた角度に、さらに加える見下ろし角度。正の値でより下を向く")]
    float m_SeatLookDownExtraDegrees;
    [SerializeField, Tooltip(
        "見下ろし角度をNPCにも適用する。OFFにするとNPCは直立したまま卓の方を向く")]
    bool m_ApplySeatLookDownToNpc = true;
    [SerializeField, Min(0.01f), Tooltip("着席・復帰時のカメラ移動秒数")]
    float m_SeatMoveDuration = 0.5f;

    [SerializeField, Min(0.05f), Tooltip("ゲーム終了時にカメラを元の位置へ戻す秒数")]
    float m_ReleaseCameraDuration = 0.25f;

    [SerializeField, Tooltip("自動配置された4席のアンカー")]
    Transform[] m_SeatAnchors = new Transform[ParticipantCount];

    readonly List<PlayerSlot> m_PlayerSlots = new List<PlayerSlot>(ParticipantCount);
    readonly int[] m_Bets = new int[ParticipantCount];
    readonly ChinchiroHand[] m_Hands = new ChinchiroHand[ParticipantCount];
    readonly int[] m_SeatIndexByPlayerSlot = new int[ParticipantCount];
    readonly NPCCharaSO[] m_SelectedParticipantNpcData = new NPCCharaSO[NpcCount];
    readonly List<int> m_SpectatorSeatIndices = new List<int>();
    readonly List<GameObject> m_SpawnedNpcObjects = new List<GameObject>();
    // NPCの接地レイ用バッファ。実測では1席あたり2件しか返らないので16件で十分
    readonly RaycastHit[] m_GroundProbeHits = new RaycastHit[16];

    // ネットワークラウンド状態（ソロ時は常にfalse/未使用）
    bool m_IsNetworkRound;
    readonly long[] m_NetworkSeatChips = new long[ParticipantCount];

    CancellationTokenSource m_RoundCts;
    CancellationTokenSource m_SeatPresentationCts;
    CancellationTokenSource m_NpcTurnCts;
    int m_DealerSeatIndex = -1;

    /// <summary>このラウンドで自分のベットが確定したか。役一覧の上限表示を凍結するのに使う</summary>
    bool m_LocalBetResolved;
    [SerializeField, ReadOnly] int m_LocalPlayerSeatIndex;
    int m_DealerMaximumExposure;
    bool m_IsPlaying;
    bool m_IsEntering;
    bool m_IsReleasing;
    bool m_RegisteredInteractListener;
    bool m_RegisteredReleaseListener;
    bool m_HasSavedCameraPose;
    bool m_HasSeatCameraPose;
    bool m_HasAssignedSeatIndices;
    bool m_IsNpcThinkPhase;
    bool m_NpcSkipCurrentTurnRequested;
    bool m_NpcFastForwardEnabled;
    bool m_NetworkPresentationReleased;
    bool m_HasWarnedMissingSeatFloor;
    Vector3 m_SavedCameraPosition;
    Quaternion m_SavedCameraRotation;
    Quaternion m_SavedCameraRootRotation;
    Quaternion m_SavedCameraChildRotation;
    Vector3 m_SeatCameraPosition;
    Quaternion m_SeatCameraRotation;

    public GameObject Owner => gameObject;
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

    public ChinchiroFlow Flow { get; private set; }
    public static ChinchiroCtrl ActiveInstance => s_ActiveInstance;
    public int DealerSeatIndex => m_DealerSeatIndex;
    public bool IsPlaying => m_IsPlaying;

    public event Action<ChinchiroFlow> FlowChanged;
    public event Action<int, int> BetChanged;
    public event Action<int, ChinchiroHand, int> HandRolled;
    public event Action<ChinchiroSettlement> Settled;

    void Log(string message)
    {
        Debug.Log($"[Chinchiro] {message}", this);
    }

    UIcanvasCtrl GetChinchiroCanvasCtrl()
    {
        if (m_IsNetworkRound &&
            (m_NetworkPresentationReleased || m_NetworkBridge == null || m_NetworkBridge.LocalSeatIndex < 0))
            return null;
        return CameraManager.Instance?.UICanvasCtrl;
    }

    void Awake()
    {
        if (m_NetworkBridge == null)
            TryGetComponent(out m_NetworkBridge);
        if (m_NetworkBridge != null && m_NetworkBridge.Session != null)
            m_NetworkBridge.Session.OnNetworkRoundAborted += OnNetworkRoundAborted;

        if (m_View == null)
            Debug.LogError("[Chinchiro] ViewをInspectorで設定してください。", this);
        if (m_InteractionCollider == null)
            Debug.LogError("[Chinchiro] Interaction ColliderをInspectorで設定してください。", this);
        EnsureSeatAnchors();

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

    void OnValidate()
    {
        ClampSeatSettings();
        ResizeSeatAnchorArray();
        UpdateExistingSeatAnchors();
    }

    void OnDestroy()
    {
        CancelGame();
        m_SeatPresentationCts?.Dispose();
        if (m_NetworkBridge != null && m_NetworkBridge.Session != null)
            m_NetworkBridge.Session.OnNetworkRoundAborted -= OnNetworkRoundAborted;

        if (s_ActiveInstance == this)
            s_ActiveInstance = null;
        if (m_RegisteredInteractListener)
            m_InteractEvent?.RemoveListener(InteractObject);
        if (m_RegisteredReleaseListener)
            m_ReleaseEvent?.RemoveListener(ReleaseObject);
        m_RoundCts?.Cancel();
        m_RoundCts?.Dispose();
        m_NpcTurnCts?.Cancel();
        m_NpcTurnCts?.Dispose();
    }

    public void InteractObject()
    {
        EnterGameAsync().Forget();
    }

    public void ReleaseObject()
    {
        ReleaseGameAsync().Forget();
    }

    public void StartGame()
    {
        if (m_IsPlaying || m_View == null || m_PlayerData == null ||
            (s_ActiveInstance != null && s_ActiveInstance != this))
            return;

        s_ActiveInstance = this;
        Log("ラウンド開始");
        CameraManager.Instance?.UICanvasCtrl?.ClearCasinoRoundResult(this);
        CameraManager.Instance?.UICanvasCtrl?.HideChinchiroUi();
        m_RoundCts?.Cancel();
        m_RoundCts?.Dispose();
        m_RoundCts = CancellationTokenSource.CreateLinkedTokenSource(this.GetCancellationTokenOnDestroy());
        RunRoundAsync(m_RoundCts.Token).Forget();
    }

    public void CancelGame()
    {
        m_SeatPresentationCts?.Cancel();
        m_RoundCts?.Cancel();
        if (m_View != null) m_View.TutorialDice = null;
        if (SpaceCasino.UI.TutorialCasino.Cancel(this))
            m_PlayerSlots[LocalPlayerSlotIndex].chips = m_PlayerData.StarChip;
    }

    void OnNetworkRoundAborted()
    {
        if (!m_IsNetworkRound) return;
        Log("セッション終了によりネットワークラウンドを中断");
        m_IsNetworkRound = false;
        CancelGame();
        ReleaseGameAsync().Forget();
    }

    async UniTask EnterGameAsync()
    {
        if (m_IsEntering || m_IsReleasing || m_PlayerData == null || m_PlayerData.StarChip <= 0 ||
            (s_ActiveInstance != null && s_ActiveInstance != this))
            return;

        // ネットワーク卓: 席を取得してから着席演出へ。取れなければ入場しない
        if (m_NetworkBridge != null && m_NetworkBridge.IsNetworkTable)
        {
            if (m_NetworkBridge.LocalSeatIndex < 0)
            {
                SpaceCasino.Network.TableSeatClaimResult claim =
                    await m_NetworkBridge.TryClaimSeatAsync(this.GetCancellationTokenOnDestroy());
                if (claim != SpaceCasino.Network.TableSeatClaimResult.Seated)
                {
                    Log($"ネットワーク卓: 着席できませんでした（理由={claim}）");
                    CameraManager.Instance?.UICanvasCtrl?.ShowTableSeatClaimFailedNotice(claim);
                    return;
                }
            }
        }
        else if (m_IsPlaying)
        {
            return;
        }

        s_ActiveInstance = this;
        m_IsEntering = true;
        m_SeatPresentationCts?.Cancel();
        m_SeatPresentationCts?.Dispose();
        m_SeatPresentationCts = CancellationTokenSource.CreateLinkedTokenSource(destroyCancellationToken);
        CancellationToken presentationToken = m_SeatPresentationCts.Token;
        Log("インタラクト: 着席と初期演出を開始");
        try
        {
            CameraManager manager = CameraManager.Instance;
            Casino_CameraMoveCtrl cameraCtrl = manager?.Casino_MainCameraCtrl;
            UIcanvasCtrl canvasCtrl = manager?.UICanvasCtrl;

            cameraCtrl?.DisableCameraAction.Disable();
            cameraCtrl?.DisableCameraControl(true);
            if (m_InteractionCollider != null)
                m_InteractionCollider.enabled = false;
            if (m_NetworkBridge != null && m_NetworkBridge.IsNetworkTable)
                PrepareNetworkSeatPresentation();
            else
            {
                AssignSeatIndices();
                SpawnNpcObjects();
            }
            await MoveLocalPlayerToSeatAsync(cameraCtrl, presentationToken);
            await PlayLocalDicePresentationAsync(
                () => m_View.PlayOpeningDiceSequenceAsync(presentationToken));
            presentationToken.ThrowIfCancellationRequested();
            if (canvasCtrl != null)
            {
                canvasCtrl.IsCasinoPlaying = true;
                await canvasCtrl.ShowCancelPanel(m_ReleaseEvent);
            }
            presentationToken.ThrowIfCancellationRequested();

            if (m_NetworkBridge != null && m_NetworkBridge.IsNetworkTable)
                StartGameNetwork();
            else
                StartGame();
        }
        catch (OperationCanceledException)
        {
            // 着席演出中にシーン離脱・オブジェクト破棄等でキャンセルされた場合は、
            // 後続の StartGame() を実行せず静かに抜ける。
            // 席は必ず返す。返さないと占有が残り、「同時にアクティブな卓は1つ」の制約で
            // 以降どのプレイヤーもどの卓にも着席できなくなる
            if (m_NetworkBridge != null && m_NetworkBridge.IsNetworkTable &&
                m_NetworkBridge.LocalSeatIndex >= 0)
                m_NetworkBridge.LeaveSeat();
            s_ActiveInstance = null;
        }
        finally
        {
            m_IsEntering = false;
        }
    }

    /// <summary>
    /// ネットワーク卓のラウンド起動。
    /// ホスト: 待機ロビーの開始合図を待ってラウンド開始し、権威フローを回す。
    /// ゲスト: ラウンド開始（RoundInProgress）を待って消費フローを回す。
    /// 既にラウンドが走っている場合は何もしない（自分は次ラウンドから参加）。
    /// </summary>
    void StartGameNetwork()
    {
        if (m_IsPlaying || m_View == null)
            return;

        m_RoundCts?.Cancel();
        m_RoundCts?.Dispose();
        m_RoundCts = CancellationTokenSource.CreateLinkedTokenSource(this.GetCancellationTokenOnDestroy());
        RunNetworkRoundEntryAsync(m_RoundCts.Token).Forget();
    }

    async UniTask RunNetworkRoundEntryAsync(CancellationToken cancellationToken)
    {
        // ホスト/ゲスト共通: 待機ロビーを表示し、オーナーの「今すぐ開始」（GameStarted）を待つ。
        // 連戦（既に GameStarted 済み）ではロビーを出さずそのまま進む。
        if (!m_NetworkBridge.Session.GameStarted)
        {
            CameraManager.Instance?.UICanvasCtrl?.ShowTableLobby(m_NetworkBridge.Session);
            await UniTask.WaitUntil(() => m_NetworkBridge.Session.GameStarted,
                cancellationToken: cancellationToken);
            CameraManager.Instance?.UICanvasCtrl?.HideTableLobby();
        }

        if (m_NetworkBridge.RunsLocalAuthority)
        {
            // ホスト: 既にラウンド中なら新たに起動しない（進行中フローが継続している）
            if (m_NetworkBridge.Session.RoundInProgress || m_IsPlaying) return;
            await m_NetworkBridge.ServerWaitLobbyStartAsync(cancellationToken);
        }
        else
        {
            // ゲスト: ホストのラウンド開始を待つ
            await UniTask.WaitUntil(() => m_NetworkBridge.Session.RoundInProgress,
                cancellationToken: cancellationToken);
        }

        m_IsNetworkRound = true;
        try
        {
            await RunRoundAsync(cancellationToken);
        }
        finally
        {
            m_IsNetworkRound = false;
            if (m_NetworkBridge.RunsLocalAuthority)
                m_NetworkBridge.Session.ServerEndRound();
        }
    }

    async UniTask ReleaseGameAsync()
    {
        if (m_IsReleasing)
            return;

        m_IsReleasing = true;
        CameraManager.Instance?.UICanvasCtrl?.ClearCasinoRoundResult(this);
        Log("終了要求: 状態を初期化");
        CancelGame();
        m_View?.ReleaseLocalAudio();

        // ネットワーク卓では自席を必ず返す。ここで返さないと、キャンセルパネルやESCで
        // 抜けた席がサーバー上で占有されたままになり、「同時にアクティブな卓は1つ」の制約
        // （CasinoTableSession.CmdRequestSeat）により、以降どのプレイヤーもどの卓にも
        // 着席できなくなる（「この卓は使用中です」が出続ける）。
        if (m_NetworkBridge != null && m_NetworkBridge.IsNetworkTable &&
            m_NetworkBridge.LocalSeatIndex >= 0)
            m_NetworkBridge.LeaveSeat();
        // RunRoundAsync 側のキャンセル巻き戻しが finally で後始末を終える猶予を与える。
        await UniTask.Yield();
        // ベット入力のfinallyによるフェード終了を待ってからカメラを返す。
        if (m_View != null)
            await m_View.WaitForBetInputClosedAsync(destroyCancellationToken);
        await UniTask.WaitUntil(() => !m_IsEntering, cancellationToken: destroyCancellationToken);
        SetFlow(ChinchiroFlow.None);
        CameraManager.Instance?.UICanvasCtrl?.SetChinchiroFastForwardActive(false);
        // 待機ロビーは正常開始の経路でしか閉じられていない。キャンセル経路で閉じ忘れると、
        // レイキャストを食うロビーパネルが画面に残り、席状態の購読も外れないまま増え続ける
        CameraManager.Instance?.UICanvasCtrl?.HideTableLobby();
        CameraManager.Instance?.UICanvasCtrl?.HideChinchiroUi();
        if (m_NetworkBridge == null || !m_NetworkBridge.IsNetworkTable ||
            !m_NetworkBridge.Session.DetachedAuthorityEnabled || !Mirror.NetworkServer.active)
            m_View?.ResetDicePresentation();
        DespawnNpcObjects();
        try
        {
            CameraManager manager = CameraManager.Instance;
            UIcanvasCtrl canvasCtrl = manager?.UICanvasCtrl;
            Casino_CameraMoveCtrl cameraCtrl = manager?.Casino_MainCameraCtrl;

            await FinishLocalPresentationAsync(canvasCtrl, cameraCtrl);
        }
        finally
        {
            m_IsReleasing = false;
            m_NetworkPresentationReleased = false;
            if (s_ActiveInstance == this)
                s_ActiveInstance = null;
        }
    }

    async UniTask RunRoundAsync(CancellationToken cancellationToken)
    {
        m_IsPlaying = true;
        m_NpcFastForwardEnabled = false;
        try
        {
            bool replay;
            do
            {
                SpaceCasino.UI.TutorialCasino.Begin(this, m_PlayerData, SpaceCasino.UI.TutorialCasinoGame.Chinchiro,
                    () => ReleaseGameAsync().Forget());
                UIcanvasCtrl canvasCtrl = GetChinchiroCanvasCtrl();
                if (m_IsNetworkRound)
                    await InitializeNetworkRoundAsync(m_RoundCts.Token);
                else
                    InitializePlayers();
                m_NpcFastForwardEnabled = false;
                m_View.SetDiceRollPlaybackSpeed(1f);
                canvasCtrl?.SetChinchiroFastForwardActive(false);
                if (m_IsNetworkRound)
                {
                    // 親抽選はホストが行い、全員が消費する
                    if (m_NetworkBridge.RunsLocalAuthority)
                        m_NetworkBridge.PublishDealer(UnityEngine.Random.Range(0, ParticipantCount));
                    m_DealerSeatIndex = await m_NetworkBridge.ConsumeDealerAsync(m_RoundCts.Token);
                }
                else
                {
                    m_DealerSeatIndex = Random.Range(0, ParticipantCount);
                    if (SpaceCasino.UI.TutorialCasino.Owns(this)) m_DealerSeatIndex = 1;
                }
                canvasCtrl?.ShowChinchiroRoleList();
                canvasCtrl?.ShowChinchiroHandList(m_DealerSeatIndex, BuildParticipantInfos());
                SetFlow(ChinchiroFlow.DealerSelection);
                m_View.ShowDealer(m_DealerSeatIndex);
                AudioManager.Instance.PlaySE(SeType.ChinchiroDealerDecided);
                Log($"親を抽選: {GetParticipantDisplayName(m_DealerSeatIndex)}");

                // 自分が親のときはベット入力が無い（仕様）。
                // ベット画面が出ないことが不具合と誤認されないよう通知する。
                if (m_PlayerSlots[m_DealerSeatIndex].isLocalPlayer)
                    canvasCtrl?.ShowChinchiroDealerNotice();

                m_LocalBetResolved = false;
                PublishLocalBetLimit(canvasCtrl);

                SetFlow(ChinchiroFlow.Betting);
                await RunBettingPhaseAsync(cancellationToken);

                SetFlow(ChinchiroFlow.DealerRoll);
                ChinchiroHand dealerHand = await RollSeatAsync(m_DealerSeatIndex, cancellationToken);
                m_Hands[m_DealerSeatIndex] = dealerHand;

                if (!dealerHand.IsDealerImmediate)
                {
                    SetFlow(ChinchiroFlow.PlayerRoll);
                    foreach (int childSeatIndex in GetChildTurnOrder())
                    {
                        if (m_Bets[childSeatIndex] > 0)
                            m_Hands[childSeatIndex] = await RollSeatAsync(childSeatIndex, cancellationToken);
                        else
                            canvasCtrl?.SetChinchiroHandListNoBet(childSeatIndex);
                    }
                }
                else
                {
                    foreach (int childSeatIndex in GetChildTurnOrder())
                        canvasCtrl?.SetChinchiroHandListDealerImmediate(childSeatIndex);
                }

                canvasCtrl?.HideChinchiroNpcTurnControls();
                SetFlow(ChinchiroFlow.Settlement);
                await SettleAsync(dealerHand, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                SetFlow(ChinchiroFlow.Completed);
                if (canvasCtrl != null)
                    await UniTask.WaitUntil(() => !canvasCtrl.IsCasinoResultRevealing, cancellationToken: cancellationToken);

                if (m_IsNetworkRound)
                {
                    replay = await DecideNetworkReplayAsync(canvasCtrl, cancellationToken);
                }
                else
                {
                    replay = canvasCtrl != null && await canvasCtrl.WaitForChinchiroEndDecisionAsync(
                        m_PlayerData.StarChip > 0,
                        cancellationToken);
                }
                if (replay)
                {
                    canvasCtrl?.ClearCasinoRoundResult(this);
                    Log("再戦を選択");
                    await RestoreCameraToSeatAsync(CameraManager.Instance?.Casino_MainCameraCtrl, cancellationToken);
                    await PlayLocalDicePresentationAsync(() => m_View.PrepareNextRoundAsync(cancellationToken));
                    await PlayLocalDicePresentationAsync(() => m_View.PlayOpeningDiceSequenceAsync(cancellationToken));
                    continue;
                }

                Log("終了を選択");
                await ReleaseGameAsync();
            }
            while (replay);
        }
        catch (OperationCanceledException)
        {
            SetFlow(ChinchiroFlow.None);
        }
        finally
        {
            m_IsPlaying = false;
        }
    }

    /// <summary>
    /// ゲスト自身がローカルにBowl・ダイスを動かす演出（初期演出・再戦準備）を実行する。
    /// 実行中はホストからのTransformストリームの適用を止める。止めないと同じTransformへ
    /// ローカル演出（50Hz）とストリーム（20Hz）が交互に書き込み、丼がワープを繰り返す。
    /// これらの演出はストリーム区間の外側にあり、各クライアントが自前で再生する前提のため。
    /// </summary>
    async UniTask PlayLocalDicePresentationAsync(Func<UniTask> presentation)
    {
        if (m_NetworkBridge != null && m_NetworkBridge.IsNetworkTable &&
            m_NetworkBridge.Session.DetachedAuthorityEnabled && Mirror.NetworkServer.active)
            return;
        // 引数を UniTask で受けると、C#の引数評価順により演出が動き出した後に停止することになる。
        // 必ず遅延実行（Func）で受け、停止してから演出を開始すること
        bool suspended = m_NetworkBridge != null && m_NetworkBridge.IsNetworkTable;
        if (suspended)
            m_NetworkBridge.SuspendClientStream();
        try
        {
            await presentation();
        }
        finally
        {
            if (suspended)
                m_NetworkBridge.ResumeClientStream();
        }
    }

    void InitializePlayers()
    {
        m_PlayerSlots.Clear();
        m_PlayerSlots.Add(new PlayerSlot
        {
            isLocalPlayer = true,
            isNPC = false,
            chips = Mathf.Max(0, m_PlayerData.StarChip),
        });

        for (int i = 0; i < NpcCount; i++)
        {
            NPCCharaSO npc = m_SelectedParticipantNpcData[i];
            int initialChips = npc != null ? npc.InitialChips : 1000;
            m_PlayerSlots.Add(new PlayerSlot
            {
                isLocalPlayer = false,
                isNPC = true,
                npcStrength = npc != null ? npc.Strength : NpcStrength.Normal,
                npcInitialChips = initialChips,
                chips = initialChips,
            });
        }

        Array.Clear(m_Bets, 0, m_Bets.Length);
        Array.Clear(m_Hands, 0, m_Hands.Length);
        m_DealerMaximumExposure = 0;
    }

    /// <summary>
    /// ネットワークラウンドのスロット構成。
    /// ホスト: 席ロスター確定→席アンカー割り・NPC選定を行いRoundSetupとして配信。
    ///         各プレイヤー席のチップ残高を回収（ChipReport）して配信。
    /// ゲスト: RoundSetup/ChipReportを消費して同一構成を再現。自席のチップは自分から提出する。
    /// </summary>
    async UniTask InitializeNetworkRoundAsync(CancellationToken token)
    {
        var session = m_NetworkBridge.Session;

        if (m_NetworkBridge.RunsLocalAuthority)
        {
            // --- ホスト: 構成を決めて配信する ---
            AssignSeatIndices();          // 席アンカーのシャッフル（従来処理）
            SelectParticipantNpcData();   // NPC選定（従来処理）… 空席をNPCで埋める分のみ使われる

            var payload = new List<long>(16);
            for (int i = 0; i < ParticipantCount; i++) payload.Add(m_SeatIndexByPlayerSlot[i]);
            for (int i = 0; i < NpcCount; i++) payload.Add(FindNpcDataIndex(m_SelectedParticipantNpcData[i]));
            payload.Add(UnityEngine.Random.Range(0, int.MaxValue)); // 傍観NPC用seed
            for (int i = 0; i < ParticipantCount; i++)
                payload.Add((long)session.GetSeat(i).Occupant);     // 各slotの占有種別
            m_NetworkBridge.PublishRoundSetup(payload.ToArray());
        }

        long[] setup = await m_NetworkBridge.ConsumeRoundSetupAsync(token);

        // --- 全クライアント: 配信された構成でスロットを構築 ---
        int cursor = 0;
        for (int i = 0; i < ParticipantCount; i++) m_SeatIndexByPlayerSlot[i] = (int)setup[cursor++];
        var npcDataIndices = new int[NpcCount];
        for (int i = 0; i < NpcCount; i++) npcDataIndices[i] = (int)setup[cursor++];
        int spectatorSeed = (int)setup[cursor++];
        var occupants = new SpaceCasino.Network.TableSeatOccupant[ParticipantCount];
        for (int i = 0; i < ParticipantCount; i++)
            occupants[i] = (SpaceCasino.Network.TableSeatOccupant)setup[cursor++];

        m_HasAssignedSeatIndices = true;
        RebuildSpectatorSeatIndices();
        int localSlot = m_NetworkBridge.LocalSeatIndex;
        if (localSlot >= 0)
        {
            m_LocalPlayerSeatIndex = m_SeatIndexByPlayerSlot[localSlot];
            SnapLocalPlayerToAssignedNetworkSeat();
        }

        m_PlayerSlots.Clear();
        int npcCursor = 0;
        for (int slot = 0; slot < ParticipantCount; slot++)
        {
            bool isPlayer = occupants[slot] == SpaceCasino.Network.TableSeatOccupant.LocalOrRemotePlayer;
            bool isMe = isPlayer && slot == m_NetworkBridge.LocalSeatIndex;
            NPCCharaSO npcData = null;
            if (!isPlayer)
            {
                int dataIndex = npcCursor < NpcCount ? npcDataIndices[npcCursor++] : -1;
                npcData = (dataIndex >= 0 && dataIndex < m_NpcData.Length) ? m_NpcData[dataIndex] : null;
                m_SelectedParticipantNpcData[Mathf.Min(npcCursor - 1, NpcCount - 1)] = npcData;
            }

            m_PlayerSlots.Add(new PlayerSlot
            {
                isLocalPlayer = isMe,
                isNPC = !isPlayer,
                isRemotePlayer = isPlayer && !isMe,
                remoteName = isPlayer ? session.GetSeat(slot).DisplayName : null,
                npcStrength = npcData != null ? npcData.Strength : NpcStrength.Normal,
                npcInitialChips = npcData != null ? npcData.InitialChips : 1000,
                chips = npcData != null ? npcData.InitialChips : 1000, // プレイヤー席はChipReportで上書き
            });
        }

        // --- チップ回収: 自席の残高を提出し、全プレイヤー席分を消費する ---
        if (m_NetworkBridge.LocalSeatIndex >= 0)
            m_NetworkBridge.SubmitMyInput(
                SpaceCasino.Network.ChinchiroDecisionType.ChipReport,
                new long[] { Mathf.Max(0, m_PlayerData.StarChip) });

        Array.Clear(m_NetworkSeatChips, 0, m_NetworkSeatChips.Length);

        // ⚠️ ホストは全リモート席の待ち受けを「1件も await する前に」まとめて張ること。
        // チップ申告はゲスト全員が RoundSetup 受信直後に同時提出するため、1席ずつ待つと
        // まだ待ち受けを張っていない席の入力が破棄され（CasinoTableSession.CmdSubmitInput）、
        // その席は30秒のタイムアウト後に残高0として全員へ配信される。
        // 0は本人のCharaSOへ書き戻されてオートセーブに乗るため、所持チップが消える。
        var pendingChipReports = m_NetworkBridge.RunsLocalAuthority
            ? new Dictionary<int, UniTask<long[]>>(ParticipantCount)
            : null;
        if (pendingChipReports != null)
        {
            for (int slot = 0; slot < ParticipantCount; slot++)
            {
                if (m_PlayerSlots[slot].isRemotePlayer)
                    pendingChipReports[slot] = m_NetworkBridge.ServerAwaitRemoteAsync(
                        slot, SpaceCasino.Network.ChinchiroDecisionType.ChipReport, token).Preserve();
            }
        }

        for (int slot = 0; slot < ParticipantCount; slot++)
        {
            if (!m_PlayerSlots[slot].isLocalPlayer && !m_PlayerSlots[slot].isRemotePlayer) continue;

            if (pendingChipReports != null &&
                pendingChipReports.TryGetValue(slot, out UniTask<long[]> pendingReport))
            {
                long[] report = await pendingReport;
                long chips = report != null && report.Length > 0 ? report[0] : 0;
                m_NetworkBridge.PublishChipReport(slot, chips);
            }

            long reported = await m_NetworkBridge.ConsumeChipReportAsync(slot, token);
            m_NetworkSeatChips[slot] = reported;
            m_PlayerSlots[slot].chips = (int)reported;
        }

        Array.Clear(m_Bets, 0, m_Bets.Length);
        Array.Clear(m_Hands, 0, m_Hands.Length);
        m_DealerMaximumExposure = 0;

        // 見た目: NPC参加者と傍観NPC（seed同期）を配置。プレイヤー席にはNPCを置かない
        SpawnNetworkNpcObjects(spectatorSeed);
    }

    int FindNpcDataIndex(NPCCharaSO data)
    {
        for (int i = 0; i < m_NpcData.Length; i++)
        {
            if (m_NpcData[i] == data) return i;
        }
        return -1;
    }

    void AssignSeatIndices()
    {
        var firstRowSeatIndices = new List<int>(GetFrontRowSeatCount());
        for (int seatIndex = 0; seatIndex < GetFrontRowSeatCount(); seatIndex++)
            firstRowSeatIndices.Add(seatIndex);
        Shuffle(firstRowSeatIndices);
        for (int playerSlotIndex = 0; playerSlotIndex < ParticipantCount; playerSlotIndex++)
            m_SeatIndexByPlayerSlot[playerSlotIndex] = firstRowSeatIndices[playerSlotIndex];

        m_LocalPlayerSeatIndex = m_SeatIndexByPlayerSlot[LocalPlayerSlotIndex];
        m_HasAssignedSeatIndices = true;
        RebuildSpectatorSeatIndices();
    }

    void RebuildSpectatorSeatIndices()
    {
        m_SpectatorSeatIndices.Clear();
        for (int seatIndex = 0; seatIndex < GetSeatCount(); seatIndex++)
        {
            if (!IsParticipantSeat(seatIndex))
                m_SpectatorSeatIndices.Add(seatIndex);
        }
        EnsureSeatAnchors();
    }

    void PrepareNetworkSeatPresentation()
    {
        m_NetworkPresentationReleased = false;
        for (int slot = 0; slot < ParticipantCount; slot++)
            m_SeatIndexByPlayerSlot[slot] = slot;

        m_LocalPlayerSeatIndex = Mathf.Clamp(m_NetworkBridge.LocalSeatIndex, 0, GetFrontRowSeatCount() - 1);
        m_HasAssignedSeatIndices = true;
        RebuildSpectatorSeatIndices();
        DespawnNpcObjects();
    }

    void SnapLocalPlayerToAssignedNetworkSeat()
    {
        Casino_CameraMoveCtrl cameraCtrl = CameraManager.Instance?.Casino_MainCameraCtrl;
        if (cameraCtrl == null || m_LocalPlayerSeatIndex < 0 || m_LocalPlayerSeatIndex >= m_SeatAnchors.Length)
            return;

        Transform seat = m_SeatAnchors[m_LocalPlayerSeatIndex];
        if (seat == null)
            return;

        cameraCtrl.transform.position = seat.position;
        cameraCtrl.SnapToRotation(GetLocalSeatViewRotation(cameraCtrl, seat));
        m_SeatCameraPosition = cameraCtrl.transform.position;
        m_SeatCameraRotation = GetCameraViewRotation(cameraCtrl);
        m_HasSeatCameraPose = true;
    }

    void SpawnNpcObjects()
    {
        DespawnNpcObjects();
        EnsureSeatAnchors();
        SelectParticipantNpcData();
        Transform spawnParent = m_NpcSpawnParent != null ? m_NpcSpawnParent : transform;
        for (int npcIndex = 0; npcIndex < NpcCount; npcIndex++)
        {
            NPCCharaSO npcData = m_SelectedParticipantNpcData[npcIndex];
            int playerSlotIndex = FirstNpcSlotIndex + npcIndex;
            Transform seat = m_SeatAnchors[m_SeatIndexByPlayerSlot[playerSlotIndex]];
            SpawnNpcObject(npcData, seat, spawnParent, $"ChinchiroParticipantNpc_{npcIndex + 1}");
        }

        int spectatorCount = Mathf.Min(m_SpectatorNpcCount, m_SpectatorSeatIndices.Count);
        for (int spectatorIndex = 0; spectatorIndex < spectatorCount; spectatorIndex++)
        {
            NPCCharaSO npcData = GetRandomNpcData();
            Transform seat = m_SeatAnchors[m_SpectatorSeatIndices[spectatorIndex]];
            SpawnNpcObject(npcData, seat, spawnParent, $"ChinchiroSpectatorNpc_{spectatorIndex + 1}");
        }
    }

    /// <summary>
    /// ネットワークラウンド用のNPC見た目配置。
    /// 参加NPC: プレイヤーが座っていないslotのみ配置する。
    /// 傍観NPC: 配信されたseedで決定的に選定する（全クライアントで同一見た目）。
    /// </summary>
    void SpawnNetworkNpcObjects(int spectatorSeed)
    {
        DespawnNpcObjects();
        EnsureSeatAnchors();
        Transform spawnParent = m_NpcSpawnParent != null ? m_NpcSpawnParent : transform;

        int npcIndex = 0;
        for (int slot = 0; slot < ParticipantCount; slot++)
        {
            if (!m_PlayerSlots[slot].isNPC) continue;
            NPCCharaSO npcData = m_SelectedParticipantNpcData[Mathf.Min(npcIndex, NpcCount - 1)];
            npcIndex++;
            Transform seat = m_SeatAnchors[m_SeatIndexByPlayerSlot[slot]];
            SpawnNpcObject(npcData, seat, spawnParent, $"ChinchiroParticipantNpc_{npcIndex}");
        }

        var rng = new System.Random(spectatorSeed);
        int spectatorCount = Mathf.Min(m_SpectatorNpcCount, m_SpectatorSeatIndices.Count);
        for (int spectatorIndex = 0; spectatorIndex < spectatorCount; spectatorIndex++)
        {
            NPCCharaSO npcData = m_NpcData.Length > 0 ? m_NpcData[rng.Next(m_NpcData.Length)] : null;
            Transform seat = m_SeatAnchors[m_SpectatorSeatIndices[spectatorIndex]];
            SpawnNpcObject(npcData, seat, spawnParent, $"ChinchiroSpectatorNpc_{spectatorIndex + 1}");
        }
    }

    void SelectParticipantNpcData()
    {
        for (int npcIndex = 0; npcIndex < m_SelectedParticipantNpcData.Length; npcIndex++)
            m_SelectedParticipantNpcData[npcIndex] = GetRandomNpcData();
    }

    NPCCharaSO GetRandomNpcData()
    {
        if (m_NpcData == null || m_NpcData.Length == 0)
            return null;

        int validDataCount = 0;
        for (int i = 0; i < m_NpcData.Length; i++)
        {
            if (m_NpcData[i] != null && m_NpcData[i].Prefab != null)
                validDataCount++;
        }
        if (validDataCount == 0)
            return null;

        int selected = Random.Range(0, validDataCount);
        for (int i = 0; i < m_NpcData.Length; i++)
        {
            NPCCharaSO npcData = m_NpcData[i];
            if (npcData == null || npcData.Prefab == null)
                continue;
            if (selected-- == 0)
                return npcData;
        }
        return null;
    }

    void SpawnNpcObject(NPCCharaSO npcData, Transform seat, Transform spawnParent, string objectName)
    {
        if (npcData == null || npcData.Prefab == null || seat == null)
        {
            Debug.LogWarning($"[Chinchiro] {objectName} のNPCデータまたは席が未設定です。", this);
            return;
        }

        // 生成前に接地位置を決める。先に Instantiate すると、生成直後のNPC自身の
        // Colliderが卓の原点に居るまま接地レイに拾われてしまう。
        Vector3 position = seat.TransformPoint(m_NpcSeatOffset);
        if (TryMeasureSeatGroundAlongUp(position, spawnParent, out float groundTopAlongUp))
        {
            Vector3 up = transform.up;
            float targetAlongUp = groundTopAlongUp + m_NpcGroundOffset + m_NpcSeatOffset.y;
            position += (targetAlongUp - Vector3.Dot(position, up)) * up;
        }

        GameObject npcObject = Instantiate(npcData.Prefab, spawnParent);
        npcObject.name = objectName;
        // 卓の子にすると卓の縮尺を継承して極端に小さくなるので、惑星上のNPCと同じ大きさへ戻す
        CasinoNpcScale.Apply(npcObject, m_NpcReferenceScale);
        // 見下ろし角はNPCの体ごと傾ける。直立させたい場合は m_ApplySeatLookDownToNpc を切る
        bool hasPresentation = npcObject.TryGetComponent<CasinoNpcPresentation>(out var presentation);
        Quaternion rotation = m_ApplySeatLookDownToNpc && !hasPresentation
            ? GetSeatViewRotation(position, seat)
            : seat.rotation;
        npcObject.transform.SetPositionAndRotation(position, rotation);
        if (hasPresentation)
            presentation.PlaceAtTable(transform, m_TableCenter);
        CasinoNpcPresentation.ClearSeatedNeighbours(npcObject, transform, m_TableCenter, m_SpawnedNpcObjects);
        // 体のColliderより腕や胴の描画が大きい種も、先に配置した客から離す。
        ClearNpcRenderedNeighbours(npcObject, spawnParent, presentation, position);
        ConfigureSpawnedNpc(npcObject);
        m_SpawnedNpcObjects.Add(npcObject);
    }

    void ClearNpcRenderedNeighbours(GameObject npcObject, Transform spawnParent,
        CasinoNpcPresentation presentation, Vector3 originalFloorPosition)
    {
        Vector3 up = transform.up;
        Vector3 center = m_TableCenter != null ? m_TableCenter.position : transform.position;
        Vector3 outward = Vector3.ProjectOnPlane(npcObject.transform.position - center, up).normalized;
        if (outward.sqrMagnitude < 0.0001f) outward = -npcObject.transform.forward;
        float margin = 0.06f / Mathf.Max(transform.TransformVector(Vector3.right).magnitude, 0.0001f);
        for (int step = 0; step < 160; step++)
        {
            if (!TryGetNpcPlanarBounds(npcObject, out Rect footprint)) return;
            footprint.xMin -= margin;
            footprint.xMax += margin;
            footprint.yMin -= margin;
            footprint.yMax += margin;
            bool overlaps = false;
            foreach (GameObject neighbour in m_SpawnedNpcObjects)
            {
                if (neighbour != null && TryGetNpcPlanarBounds(neighbour, out Rect other) && footprint.Overlaps(other))
                {
                    overlaps = true;
                    break;
                }
            }
            if (overlaps)
                npcObject.transform.position += outward * 0.05f;

            // 水平方向の補正先で床を測り直し、補助台も新しい床までつなぎ直す。
            Vector3 floorPosition = npcObject.transform.position;
            float floorHeight = Vector3.Dot(originalFloorPosition, up);
            if (TryMeasureSeatGroundAlongUp(floorPosition, spawnParent, out float groundHeight))
                floorHeight = groundHeight + m_NpcGroundOffset + m_NpcSeatOffset.y;
            floorPosition += up * (floorHeight - Vector3.Dot(floorPosition, up));
            Vector3 beforePlacement = npcObject.transform.position;
            npcObject.transform.position = floorPosition;
            if (presentation != null)
                presentation.PlaceAtTable(transform, m_TableCenter);
            if (!overlaps && Vector3.ProjectOnPlane(npcObject.transform.position - beforePlacement, up).sqrMagnitude < 0.000001f)
                return;
        }
        Debug.LogWarning("[Chinchiro] NPCの描画範囲を離しても配置を確保できませんでした。", this);
    }

    bool TryGetNpcPlanarBounds(GameObject npcObject, out Rect footprint)
    {
        Vector2 minimum = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
        Vector2 maximum = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
        bool found = false;
        foreach (Renderer renderer in npcObject.GetComponentsInChildren<Renderer>())
        {
            if (renderer is not MeshRenderer && renderer is not SkinnedMeshRenderer) continue;
            // 補助台の表示は体の間隔判定へ含めない。
            bool isSupport = false;
            for (Transform parent = renderer.transform; parent != null && parent != npcObject.transform; parent = parent.parent)
                if (parent.name == "TableNpcSupport") { isSupport = true; break; }
            if (isSupport) continue;
            Bounds bounds = renderer.localBounds;
            for (int corner = 0; corner < 8; corner++)
            {
                Vector3 localCorner = bounds.center + Vector3.Scale(bounds.extents,
                    new Vector3((corner & 1) == 0 ? -1f : 1f, (corner & 2) == 0 ? -1f : 1f, (corner & 4) == 0 ? -1f : 1f));
                Vector3 point = transform.InverseTransformPoint(renderer.transform.TransformPoint(localCorner));
                Vector2 planar = new Vector2(point.x, point.z);
                minimum = Vector2.Min(minimum, planar);
                maximum = Vector2.Max(maximum, planar);
                found = true;
            }
        }
        footprint = found ? Rect.MinMaxRect(minimum.x, minimum.y, maximum.x, maximum.y) : default;
        return found;
    }

    /// <summary>
    /// 席の真下にある接地面の高さを、卓の上方向成分として求めます。
    /// 席は畳（m_NpcGroundCollider）の外周に並ぶので畳へのレイはそもそも当たらず、
    /// 従来は必ずワールド軸AABB近似へ落ちていました。AABBは球面惑星の傾いた卓で膨らむため、
    /// 実測ではNPCが 0.42〜0.65m 浮きます。まず周囲の実際の床を物理レイで実測します。
    /// </summary>
    bool TryMeasureSeatGroundAlongUp(Vector3 seatPosition, Transform spawnParent, out float groundTopAlongUp)
    {
        Vector3 up = transform.up;
        if (TryMeasureFloorAlongUp(seatPosition, up, spawnParent, out groundTopAlongUp))
            return true;

        // 床が実測できない卓は従来の床Collider経路へ落ちる。黙って落ちると
        // 「傾いた卓でNPCが浮く」元のバグへ戻ったことに誰も気づけないので警告する。
        if (!m_HasWarnedMissingSeatFloor)
        {
            m_HasWarnedMissingSeatFloor = true;
            Debug.LogWarning(
                "[Chinchiro] 席の真下に床Colliderが見つかりません。指定された床Collider" +
                $"（{(m_NpcGroundCollider == null ? "未設定" : m_NpcGroundCollider.name)}）で代用します。" +
                "傾いた卓ではNPCが浮く可能性があります。", this);
        }

        // 床Colliderが周囲に無い卓では、従来どおり指定された床Colliderを使う
        if (m_NpcGroundCollider == null)
            return false;

        Bounds groundBounds = m_NpcGroundCollider.bounds;
        if (TryMeasureGroundColliderTopAlongUp(seatPosition, up, out groundTopAlongUp) ||
            // 席の真上で外れたら床Collider自身の中心を通してもう一度実測する。
            // 上面が卓の上方向に垂直な平板であれば、これは席位置での高さと一致する。
            TryMeasureGroundColliderTopAlongUp(groundBounds.center, up, out groundTopAlongUp))
            return true;

        // すべて外れた場合のみ従来のAABB近似へフォールバックする（水平卓では同値）
        groundTopAlongUp = Vector3.Dot(groundBounds.center, up) +
            Vector3.Dot(groundBounds.extents, new Vector3(Mathf.Abs(up.x), Mathf.Abs(up.y), Mathf.Abs(up.z)));
        return true;
    }

    /// <summary>
    /// 席のすぐ上から卓の下方向へ物理レイを撃ち、実際の床面の高さを実測します。
    /// 卓自身（畳・椀・ダイス）と生成済みの着席NPCは床ではないので除外します。
    /// 席より上からは撃たないので、天井や庇を床と取り違えることはありません。
    /// </summary>
    bool TryMeasureFloorAlongUp(Vector3 seatPosition, Vector3 up, Transform spawnParent, out float floorAlongUp)
    {
        floorAlongUp = 0f;

        // 席から床までの距離は地形の起伏で決まるので、卓の設定値からは本来求まらない。
        // 席の高さに席の輪の半径（その卓が許容する地形のうねりの目安）を足した分を見込み、
        // さらに2倍して余裕を取る。卓のスケールへは上方向の実長で追従させる
        // （lossyScale.y はワールドY成分なので、傾いた卓では上方向のスケールと一致しない）。
        float scaleAlongUp = Mathf.Max(transform.TransformVector(Vector3.up).magnitude, 0.0001f);
        float localReach = Mathf.Abs(m_SeatHeight) + Mathf.Abs(m_NpcSeatOffset.y) +
            Mathf.Max(m_SeatWidthX, m_SeatWidthZ) * 0.5f +
            Mathf.Max(0, m_BackRowCount) * (m_BackRowSpacingX + m_BackRowSpacingZ);
        float probeDistance = Mathf.Max(localReach, 1f) * scaleAlongUp * 2f;
        // 席と同じ高さの床を浮動小数点誤差で取りこぼさないための、わずかな撃ち上げ余裕
        float upwardMargin = probeDistance * 0.001f;

        int hitCount = Physics.RaycastNonAlloc(
            new Ray(seatPosition + up * upwardMargin, -up),
            m_GroundProbeHits,
            upwardMargin + probeDistance,
            Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore);

        bool found = false;
        for (int i = 0; i < hitCount; i++)
        {
            Transform hitTransform = m_GroundProbeHits[i].collider.transform;
            if (hitTransform.IsChildOf(transform))
                continue;
            if (spawnParent != null && hitTransform.IsChildOf(spawnParent))
                continue;

            // 除外した分を飛ばした先の、最も高い面を床として採る
            float hitAlongUp = Vector3.Dot(m_GroundProbeHits[i].point, up);
            if (found && hitAlongUp <= floorAlongUp)
                continue;

            floorAlongUp = hitAlongUp;
            found = true;
        }
        return found;
    }

    /// <summary>
    /// 指定した位置の真上から卓の下方向へレイを撃ち、床Colliderの上面の高さを
    /// 卓の上方向成分として実測します。当たらなければ false を返します。
    /// </summary>
    bool TryMeasureGroundColliderTopAlongUp(Vector3 samplePosition, Vector3 up, out float groundTopAlongUp)
    {
        groundTopAlongUp = 0f;
        Bounds groundBounds = m_NpcGroundCollider.bounds;
        float rayLength = (groundBounds.extents.magnitude +
            Vector3.Distance(samplePosition, groundBounds.center)) * 2f + 0.01f;
        var ray = new Ray(samplePosition + up * rayLength, -up);
        if (!m_NpcGroundCollider.Raycast(ray, out RaycastHit groundHit, rayLength * 2f))
            return false;

        groundTopAlongUp = Vector3.Dot(groundHit.point, up);
        return true;
    }

    void ConfigureSpawnedNpc(GameObject npcObject)
    {
        if (!m_DisableSpawnedNpcBehaviours)
            return;

        CasinoNpcPhysicsLock.Apply(npcObject);
    }

    void DespawnNpcObjects()
    {
        for (int i = m_SpawnedNpcObjects.Count - 1; i >= 0; i--)
        {
            if (m_SpawnedNpcObjects[i] != null)
            {
                m_SpawnedNpcObjects[i].SetActive(false);
                Destroy(m_SpawnedNpcObjects[i]);
            }
        }
        m_SpawnedNpcObjects.Clear();
        // 接地の警告は生成のたびに1回だけ出す
        m_HasWarnedMissingSeatFloor = false;
    }

    void EnsureSeatAnchors()
    {
        ClampSeatSettings();
        ResizeSeatAnchorArray();

        Transform anchorParent = m_SeatAnchorParent;
        if (anchorParent == null)
        {
            var anchorRoot = new GameObject("ChinchiroSeats");
            anchorRoot.hideFlags = GeneratedSeatAnchorHideFlags;
            anchorRoot.transform.SetParent(transform, false);
            anchorParent = anchorRoot.transform;
            m_SeatAnchorParent = anchorParent;
        }
        ApplyGeneratedSeatAnchorHideFlags(anchorParent);

        for (int seatIndex = 0; seatIndex < m_SeatAnchors.Length; seatIndex++)
        {
            if (m_SeatAnchors[seatIndex] == null)
            {
                var seat = new GameObject($"Seat_{seatIndex}");
                seat.hideFlags = GeneratedSeatAnchorHideFlags;
                seat.transform.SetParent(anchorParent, false);
                m_SeatAnchors[seatIndex] = seat.transform;
            }

            ApplyGeneratedSeatAnchorHideFlags(m_SeatAnchors[seatIndex]);
            GetSeatLocalPose(seatIndex, out Vector3 localPosition, out Quaternion localRotation);
            m_SeatAnchors[seatIndex].SetLocalPositionAndRotation(localPosition, localRotation);
        }

        if (m_View != null)
        {
            var playerSlotAnchors = new Transform[ParticipantCount];
            for (int slotIndex = 0; slotIndex < ParticipantCount; slotIndex++)
                playerSlotAnchors[slotIndex] = m_SeatAnchors[GetSeatIndexForPlayerSlot(slotIndex)];
            m_View.ConfigureSeatAnchors(
                playerSlotAnchors,
                m_TableCenter != null ? m_TableCenter : transform,
                m_DealerChipAnchor != null ? m_DealerChipAnchor : m_TableCenter);
        }
    }

    void ClampSeatSettings()
    {
        m_NpcData ??= Array.Empty<NPCCharaSO>();
        m_FrontRowSeatCount = Mathf.Max(ParticipantCount, m_FrontRowSeatCount);
        m_BackRowCount = Mathf.Max(0, m_BackRowCount);
        m_BackRowSeatCount = Mathf.Max(1, m_BackRowSeatCount);
    }

    void ResizeSeatAnchorArray()
    {
        if (m_SeatAnchors == null || m_SeatAnchors.Length != GetSeatCount())
            Array.Resize(ref m_SeatAnchors, GetSeatCount());
    }

    void UpdateExistingSeatAnchors()
    {
        ApplyGeneratedSeatAnchorHideFlags(m_SeatAnchorParent);
        if (m_SeatAnchors == null)
            return;

        for (int seatIndex = 0; seatIndex < m_SeatAnchors.Length; seatIndex++)
        {
            Transform seatAnchor = m_SeatAnchors[seatIndex];
            if (seatAnchor == null)
                continue;

            ApplyGeneratedSeatAnchorHideFlags(seatAnchor);
            GetSeatLocalPose(seatIndex, out Vector3 localPosition, out Quaternion localRotation);
            seatAnchor.SetLocalPositionAndRotation(localPosition, localRotation);
        }
    }

    static void ApplyGeneratedSeatAnchorHideFlags(Transform target)
    {
        if (target == null)
            return;

        if (target.name == "ChinchiroSeats" ||
            target.name == "SeatParent" ||
            target.name.StartsWith("Seat_", StringComparison.Ordinal))
            target.gameObject.hideFlags = GeneratedSeatAnchorHideFlags;
    }

    async UniTask MoveLocalPlayerToSeatAsync(Casino_CameraMoveCtrl cameraCtrl, CancellationToken cancellationToken)
    {
        if (cameraCtrl == null)
            return;

        EnsureSeatAnchors();
        Transform seat = m_SeatAnchors[m_LocalPlayerSeatIndex];
        if (seat == null)
            return;

        m_SavedCameraPosition = cameraCtrl.transform.position;
        m_SavedCameraRotation = GetCameraViewRotation(cameraCtrl);
        m_SavedCameraRootRotation = cameraCtrl.transform.rotation;
        m_SavedCameraChildRotation = cameraCtrl.MainCamera != null
            ? cameraCtrl.MainCamera.transform.localRotation : Quaternion.identity;
        m_HasSavedCameraPose = true;
        // 着席中は実カメラの浮遊で注視点がずれないようにする。子位置への反映後に姿勢を求める。
        cameraCtrl.SetFloatingAnimationOverride(0f, 0f, immediate: true);
        await UniTask.Yield(PlayerLoopTiming.LastPostLateUpdate, cancellationToken);

        // 着席位置へ瞬間移動する（席への「スーッ」としたカメラ移動は挟まない）
        await CameraManager.Instance.UICanvasCtrl.PlayGameTransitionAsync(() =>
        {
            cameraCtrl.transform.position = seat.position;
            cameraCtrl.SnapToRotation(GetLocalSeatViewRotation(cameraCtrl, seat));
            m_SeatCameraPosition = cameraCtrl.transform.position;
            m_SeatCameraRotation = GetCameraViewRotation(cameraCtrl);
            m_HasSeatCameraPose = true;
        });
    }

    static Quaternion GetCameraViewRotation(Casino_CameraMoveCtrl cameraCtrl)
    {
        // Yawは親、Pitchは子に分かれているため、実カメラの合成回転を保存する。
        return cameraCtrl.MainCamera != null ? cameraCtrl.MainCamera.transform.rotation : cameraCtrl.transform.rotation;
    }

    Quaternion GetLocalSeatViewRotation(Casino_CameraMoveCtrl cameraCtrl, Transform seat)
    {
        Vector3 eyePosition = cameraCtrl.MainCamera != null
            ? cameraCtrl.MainCamera.transform.position : cameraCtrl.transform.position;
        Vector3 center = m_TableCenter != null ? m_TableCenter.position
            : (m_SeatAnchorParent != null ? m_SeatAnchorParent : transform).TransformPoint(m_SeatCenterLocalPosition);
        Vector3 direction = center - eyePosition;
        return direction.sqrMagnitude > 0.0001f ? Quaternion.LookRotation(direction, transform.up) : seat.rotation;
    }

    async UniTask RestoreLocalPlayerPositionAsync(Casino_CameraMoveCtrl cameraCtrl)
    {
        if (!m_HasSavedCameraPose)
            return;

        // 元のカメラ位置へ瞬間復帰する
        await CameraManager.Instance.UICanvasCtrl.PlayGameTransitionAsync(() =>
        {
            cameraCtrl.transform.position = m_SavedCameraPosition;
            cameraCtrl.SnapToRotation(m_SavedCameraRotation);
            // Yaw/Pitchの内部値を同期した後、分解では失われる元のロールも復元する。
            cameraCtrl.transform.rotation = m_SavedCameraRootRotation;
            if (cameraCtrl.MainCamera != null)
                cameraCtrl.MainCamera.transform.localRotation = m_SavedCameraChildRotation;
            m_HasSavedCameraPose = false;
            m_HasSeatCameraPose = false;
        });
    }

    async UniTask ShowDiceResultCameraAsync(
        IReadOnlyList<int> diceValues,
        ChinchiroHand hand,
        CancellationToken cancellationToken)
    {
        using var presentationCts = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken, m_SeatPresentationCts?.Token ?? destroyCancellationToken);
        CancellationToken presentationToken = presentationCts.Token;
        Casino_CameraMoveCtrl cameraCtrl = CameraManager.Instance?.Casino_MainCameraCtrl;
        UIcanvasCtrl canvasCtrl = CameraManager.Instance?.UICanvasCtrl;
        canvasCtrl?.BeginChinchiroDiceReveal();
        // ダイスまで数cmまで寄るため、カメラの浮遊揺れを止める。
        // 揺れ幅0.035mは寄り画の画面高（約0.07m）に対して大きすぎ、出目が枠外へ流れてしまう
        if (cameraCtrl != null)
            cameraCtrl.SetFloatingAnimationOverride(0f, 0f);
        try
        {
            for (int diceIndex = 0; diceIndex < m_View.DiceCount; diceIndex++)
            {
                if (m_View.TryGetDiceBounds(diceIndex, out Bounds diceBounds))
                {
                    canvasCtrl?.HideChinchiroDiceRevealDuringCameraMove();
                    await FocusCameraOnDiceResultAsync(cameraCtrl, diceBounds, presentationToken);
                }

                int value = diceValues != null && diceIndex < diceValues.Count ? diceValues[diceIndex] : 0;
                canvasCtrl?.RevealChinchiroDiceValue(diceIndex, value, hand);
                await UniTask.Delay(TimeSpan.FromSeconds(m_ResultCameraPerDiceDisplaySeconds), cancellationToken: presentationToken);
            }
            canvasCtrl?.HideChinchiroDiceRevealDuringCameraMove();
            await RestoreCameraToSeatAsync(cameraCtrl, presentationToken);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // ホストが表示だけを終了しても、卓の権威ラウンドは続行する。
        }
        finally
        {
            // 退席やキャンセルで中断しても揺れは必ず戻す（戻さないと歩行カメラが固まったままになる）
            if (cameraCtrl != null && presentationToken.IsCancellationRequested)
                cameraCtrl.ClearFloatingAnimationOverride();
            canvasCtrl?.EndChinchiroDiceReveal();
        }
    }

    async UniTask RestoreCameraToSeatAsync(Casino_CameraMoveCtrl cameraCtrl, CancellationToken cancellationToken)
    {
        if (cameraCtrl == null || !m_HasSeatCameraPose)
            return;

        await UniTask.WhenAll(
            MoveResultCameraAsync(cameraCtrl, m_SeatCameraPosition, Ease.InOutQuad, cancellationToken),
            cameraCtrl.TweenToRotation(m_SeatCameraRotation, m_ResultCameraDuration, cancellationToken));
    }

    async UniTask FocusCameraOnDiceResultAsync(Casino_CameraMoveCtrl cameraCtrl, Bounds diceBounds, CancellationToken cancellationToken)
    {
        if (cameraCtrl == null)
            return;

        // 卓の傾きに追従するよう、上方向は卓基準で計算する（水平卓では従来と同値）
        Vector3 up = transform.up;
        Vector3 center = diceBounds.center;
        Vector3 backward = m_TableCenter != null ? -m_TableCenter.forward : -transform.forward;
        backward = Vector3.ProjectOnPlane(backward, up);
        if (backward.sqrMagnitude < 0.0001f)
            backward = Vector3.ProjectOnPlane(-transform.forward, up);
        backward.Normalize();

        Vector3 resultDirection = Quaternion.AngleAxis(m_ResultCameraYawOffset, up) * backward;
        // 高さ／水平成分は向きだけに使い、距離は画角とダイスの実寸から求める。
        // こうしないと卓のスケール（ホーム惑星の卓は 0.18、カジノシーンの卓は 1）ごとに寄り具合が変わる
        Vector3 offsetDirection = up * m_ResultCameraHeight + resultDirection * m_ResultCameraBackOffset;
        offsetDirection = offsetDirection.sqrMagnitude > 0.0001f ? offsetDirection.normalized : up;

        Quaternion cameraRotation = Quaternion.LookRotation(-offsetDirection, up);
        float focusDistance = CalculateDiceFocusDistance(cameraCtrl.MainCamera, diceBounds, cameraRotation * Vector3.up);
        // 注視点はリグの位置で組み立てる。実カメラはリグ直下の子で、目の高さ（m_EyeHeight）は
        // カジノ卓リグでは 0 に設定されているため、リグ位置＝カメラ位置として扱ってよい
        Vector3 cameraPosition = center + offsetDirection * focusDistance;
        await UniTask.WhenAll(
            MoveResultCameraAsync(cameraCtrl, cameraPosition, Ease.OutQuad, cancellationToken),
            cameraCtrl.TweenToRotation(cameraRotation, m_ResultCameraDuration, cancellationToken));
    }

    async UniTask MoveResultCameraAsync(Casino_CameraMoveCtrl cameraCtrl, Vector3 position, Ease ease,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Tween tween = cameraCtrl.transform.DOMove(position, m_ResultCameraDuration).SetEase(ease);
        bool awaitCompleted = false;
        try
        {
            await tween.ToUniTask(TweenCancelBehaviour.CancelAwait, cancellationToken: cancellationToken);
            awaitCompleted = true;
        }
        finally
        {
            if (!awaitCompleted && tween.active) tween.Kill();
        }
    }

    async UniTask FinishLocalPresentationAsync(UIcanvasCtrl canvasCtrl, Casino_CameraMoveCtrl cameraCtrl)
    {
        if (canvasCtrl != null)
            await canvasCtrl.HideCancelPanel();
        if (cameraCtrl != null)
        {
            cameraCtrl.ClearFloatingAnimationOverride();
            await RestoreLocalPlayerPositionAsync(cameraCtrl);
            cameraCtrl.InteractionFixedCamera = false;
            cameraCtrl.EnableCameraControl();
            cameraCtrl.DisableCameraAction?.Enable();
        }
        if (m_InteractionCollider != null)
            m_InteractionCollider.enabled = true;
        // 卓セッションが惑星カメラへ切り替える通知は、UIと演出の後始末が済んでから行う。
        if (canvasCtrl != null)
            canvasCtrl.IsCasinoPlaying = false;
    }

    /// <summary>
    /// ダイスが画面の高さの <c>m_ResultCameraDiceScreenFill</c> を占める距離を求める。
    /// 画角は HorizontalFOVFitter が水平画角とアスペクト比から毎フレーム決めるため実行時の値を読む。
    /// 距離をプレハブに固定値で焼くと、モニタの縦横比と卓のスケールで寄り具合が変わってしまう。
    /// </summary>
    float CalculateDiceFocusDistance(Camera resultCamera, Bounds diceBounds, Vector3 cameraUp)
    {
        Vector3 extents = diceBounds.extents;
        // カメラに映ったときのダイスの高さの半分（AABBをカメラの上方向へ射影した支持関数）
        float projectedHalfHeight =
            Mathf.Abs(extents.x * cameraUp.x) +
            Mathf.Abs(extents.y * cameraUp.y) +
            Mathf.Abs(extents.z * cameraUp.z);

        // ダイスの手前がカメラの描画開始面より奥に収まる距離を確保する。
        float near = resultCamera != null ? resultCamera.nearClipPlane : 0f;
        float minimumDistance = extents.magnitude + m_ResultCameraPadding + near;
        if (resultCamera == null || projectedHalfHeight <= 0.0001f)
            return minimumDistance;

        float halfFovTangent = Mathf.Tan(resultCamera.fieldOfView * 0.5f * Mathf.Deg2Rad);
        if (halfFovTangent <= 0.0001f)
            return minimumDistance;

        // 画面の高さの半分 = 距離 * tan(画角/2)。ダイスの高さの半分がその screenFill 倍になる距離を採る
        float screenFill = Mathf.Clamp(m_ResultCameraDiceScreenFill, 0.1f, 0.9f);
        float framedDistance = projectedHalfHeight / (screenFill * halfFovTangent);
        return Mathf.Max(framedDistance, minimumDistance);
    }

    int GetSeatIndexForPlayerSlot(int playerSlotIndex)
    {
        return playerSlotIndex is >= 0 and < ParticipantCount
            ? m_SeatIndexByPlayerSlot[playerSlotIndex]
            : 0;
    }

    int GetFrontRowSeatCount()
    {
        return Mathf.Max(ParticipantCount, m_FrontRowSeatCount);
    }

    int GetSeatCount()
    {
        return GetFrontRowSeatCount() + Mathf.Max(0, m_BackRowCount) * Mathf.Max(1, m_BackRowSeatCount);
    }

    bool IsParticipantSeat(int seatIndex)
    {
        for (int playerSlotIndex = 0; playerSlotIndex < ParticipantCount; playerSlotIndex++)
        {
            if (m_SeatIndexByPlayerSlot[playerSlotIndex] == seatIndex)
                return true;
        }
        return false;
    }

    static void Shuffle<T>(IList<T> items)
    {
        for (int index = items.Count - 1; index > 0; index--)
        {
            int swapIndex = Random.Range(0, index + 1);
            (items[index], items[swapIndex]) = (items[swapIndex], items[index]);
        }
    }

    /// <summary>
    /// 着席時に卓中央（畳の中央あたり）を見下ろす回転を返す。
    /// 席アンカー自身の回転は水平のまま変えない（アンカーは <see cref="GetSeatLocalPose"/> が
    /// OnValidate 経由でも作り直す生成物で、そこへ見下ろし角を焼くと
    /// 「自動更新で子のX軸回転を変えない」という規約に触れるため）。
    /// 見下ろし角はカメラとNPCへ適用する時点で足す。
    /// </summary>
    /// <param name="viewPosition">視点のワールド座標（カメラ位置・NPCの頭ではなく設置位置）</param>
    /// <param name="seat">席アンカー。向きの基準に使う</param>
    Quaternion GetSeatViewRotation(Vector3 viewPosition, Transform seat)
    {
        if (seat == null)
            return Quaternion.identity;
        if (!m_SeatLookDownAtTableCenter && Mathf.Approximately(m_SeatLookDownExtraDegrees, 0f))
            return seat.rotation;

        Vector3 up = transform.up;
        Vector3 lookTarget = m_TableCenter != null
            ? m_TableCenter.position
            : (m_SeatAnchorParent != null ? m_SeatAnchorParent : transform)
                .TransformPoint(m_SeatCenterLocalPosition);

        Vector3 toTarget = lookTarget - viewPosition;
        Vector3 flat = Vector3.ProjectOnPlane(toTarget, up);
        if (flat.sqrMagnitude < 0.0001f)
            return seat.rotation;

        // 卓が球面上で傾いているので、見下ろし角は卓の上方向を基準に測る
        float pitchDegrees = m_SeatLookDownAtTableCenter
            ? Mathf.Atan2(-Vector3.Dot(toTarget, up), flat.magnitude) * Mathf.Rad2Deg
            : 0f;
        pitchDegrees += m_SeatLookDownExtraDegrees;

        return Quaternion.LookRotation(flat, up) * Quaternion.Euler(pitchDegrees, 0f, 0f);
    }

    void GetSeatLocalPose(int seatIndex, out Vector3 localPosition, out Quaternion localRotation)
    {
        int frontRowSeatCount = GetFrontRowSeatCount();
        int rowIndex = 0;
        int seatIndexInRow = seatIndex;
        int seatsInRow = frontRowSeatCount;
        if (seatIndex >= frontRowSeatCount)
        {
            rowIndex = (seatIndex - frontRowSeatCount) / Mathf.Max(1, m_BackRowSeatCount) + 1;
            seatIndexInRow = (seatIndex - frontRowSeatCount) % Mathf.Max(1, m_BackRowSeatCount);
            seatsInRow = Mathf.Max(1, m_BackRowSeatCount);
        }

        float angleOffset = rowIndex == 0 ? 0f : m_BackRowAngularOffset;
        float angle = (seatIndexInRow + angleOffset) * Mathf.PI * 2f / seatsInRow;
        float radiusX = m_SeatWidthX * 0.5f + m_BackRowSpacingX * rowIndex;
        float radiusZ = m_SeatWidthZ * 0.5f + m_BackRowSpacingZ * rowIndex;
        localPosition = m_SeatCenterLocalPosition + new Vector3(
            Mathf.Sin(angle) * radiusX,
            m_SeatHeight + m_BackRowHeightOffset * rowIndex,
            Mathf.Cos(angle) * radiusZ);
        Vector3 localLookDirection = m_SeatCenterLocalPosition - localPosition;
        localLookDirection.y = 0f;
        localRotation = localLookDirection.sqrMagnitude > 0.0001f
            ? Quaternion.LookRotation(localLookDirection)
            : Quaternion.identity;
    }

    void OnDrawGizmos()
    {
        Transform anchorParent = m_SeatAnchorParent != null ? m_SeatAnchorParent : transform;
        Vector3 centerPosition = anchorParent.TransformPoint(m_SeatCenterLocalPosition);
        Gizmos.color = new Color(1f, 0.85f, 0.1f, 0.35f);
        Vector3 previousPosition = default;
        int seatCount = GetSeatCount();
        for (int seatIndex = 0; seatIndex < seatCount; seatIndex++)
        {
            GetSeatLocalPose(seatIndex, out Vector3 localPosition, out Quaternion localRotation);
            Vector3 position = anchorParent.TransformPoint(localPosition);
            Quaternion rotation = anchorParent.rotation * localRotation;
            bool isLocalPlayerSeat = m_HasAssignedSeatIndices && seatIndex == m_LocalPlayerSeatIndex;
            Gizmos.color = isLocalPlayerSeat
                ? Color.cyan
                : IsParticipantSeat(seatIndex) ? Color.yellow : Color.magenta;
            Gizmos.DrawSphere(position, 0.16f);
            Gizmos.DrawLine(position, position + rotation * Vector3.forward * 0.5f);
            Gizmos.DrawLine(centerPosition, position);
            if (seatIndex > 0)
            {
                Gizmos.color = new Color(1f, 0.85f, 0.1f, 0.35f);
                Gizmos.DrawLine(previousPosition, position);
            }
            previousPosition = position;
#if UNITY_EDITOR
            string label = isLocalPlayerSeat
                ? $"Seat {seatIndex + 1} / Player"
                : IsParticipantSeat(seatIndex) ? $"Seat {seatIndex + 1} / Participant" : $"Seat {seatIndex + 1} / Spectator";
            UnityEditor.Handles.Label(position + Vector3.up * 0.25f, label);
#endif
        }
        if (seatCount > 1)
        {
            Gizmos.color = new Color(1f, 0.85f, 0.1f, 0.35f);
            Gizmos.DrawLine(previousPosition, anchorParent.TransformPoint(GetSeatLocalPosition(0)));
        }
    }

    Vector3 GetSeatLocalPosition(int seatIndex)
    {
        GetSeatLocalPose(seatIndex, out Vector3 localPosition, out _);
        return localPosition;
    }

    async UniTask RunBettingPhaseAsync(CancellationToken cancellationToken)
    {
        Log("ベット開始");
        var chipTransfers = new List<UniTask>(ChildPlayerCount);
        bool splitDealerCoverage = ShouldSplitDealerCoverage();
        var pendingChildren = new List<int>(ChildPlayerCount);
        foreach (int childSeatIndex in GetChildTurnOrder())
            pendingChildren.Add(childSeatIndex);

        for (int order = 0; order < pendingChildren.Count; order++)
        {
            int childSeatIndex = pendingChildren[order];
            int share = splitDealerCoverage
                ? CountBettableChildren(pendingChildren, order)
                : 1;
            int maxBet = GetMaxBet(childSeatIndex, share);
            if (m_PlayerSlots[childSeatIndex].isLocalPlayer && maxBet <= 0)
            {
                // 無言でベットなし（観戦）になると不具合と誤認されるため、理由を通知しログを残す。
                // 理由は役一覧パネルの上限表示と揃える（PublishLocalBetLimit と同じ判定）
                bool ownChipsShort = m_PlayerSlots[childSeatIndex].chips / MaximumMultiplier <= 0;
                Log($"ベット不可: MaxBet={maxBet}, 所持={m_PlayerSlots[childSeatIndex].chips}, 親所持={m_PlayerSlots[m_DealerSeatIndex].chips}, 親最大支払い={m_DealerMaximumExposure}, 自分のチップ不足={ownChipsShort}");
                CameraManager.Instance?.UICanvasCtrl?.ShowChinchiroNoBetNotice(ownChipsShort);
            }
            int bet = maxBet <= 0 ? 0 : await DecideBetAsync(childSeatIndex, maxBet, cancellationToken);
            await PlaceBetAsync(childSeatIndex, bet);
            chipTransfers.Add(m_View.AnimateChipTransferAsync(childSeatIndex, PotSeatIndex, bet, cancellationToken));
        }
        await UniTask.WhenAll(chipTransfers);
    }

    async UniTask<int> DecideBetAsync(int seatIndex, int maxBet, CancellationToken cancellationToken)
    {
        UIcanvasCtrl canvasCtrl = GetChinchiroCanvasCtrl();
        m_View.ShowTurn(seatIndex);
        if (m_PlayerSlots[seatIndex].isLocalPlayer)
        {
            canvasCtrl?.HideChinchiroNpcTurnControls();
            m_View.SetDiceRollPlaybackSpeed(1f);
            bool detachedInput = m_IsNetworkRound && m_NetworkBridge.Session.DetachedAuthorityEnabled;
            int selectedBet = 0;
            if (detachedInput)
                await m_NetworkBridge.Session.CollectDetachedLocalInputAsync(seatIndex,
                    (int)SpaceCasino.Network.ChinchiroDecisionType.Bet,
                    (int)SpaceCasino.Network.ChinchiroDecisionType.Bet,
                    ct => m_View.WaitForPlayerBetAsync(maxBet, ct),
                    value => new long[] { Mathf.Clamp(value, 0, maxBet) }, cancellationToken);
            else
            {
                if (m_IsNetworkRound) m_NetworkBridge.PrepareMyInput(SpaceCasino.Network.ChinchiroDecisionType.Bet);
                selectedBet = await m_View.WaitForPlayerBetAsync(maxBet, cancellationToken);
            }
            int myBet = Mathf.Clamp(selectedBet, 0, maxBet);
            if (m_IsNetworkRound)
            {
                // 自分の入力を配信し、配信値を消費して確定する（全クライアント同値保証）
                if (!detachedInput) m_NetworkBridge.SubmitMyInput(
                    SpaceCasino.Network.ChinchiroDecisionType.Bet, new long[] { myBet });
                return await m_NetworkBridge.ConsumeBetAsync(seatIndex, cancellationToken);
            }
            return myBet;
        }

        if (m_IsNetworkRound && m_PlayerSlots[seatIndex].isRemotePlayer)
        {
            // リモートプレイヤー席: ホストは入力を待って配信（切断/超過はNPC代行値）、ゲストは消費のみ
            if (m_NetworkBridge.RunsLocalAuthority)
            {
                long[] input = await m_NetworkBridge.ServerAwaitRemoteAsync(
                    seatIndex, SpaceCasino.Network.ChinchiroDecisionType.Bet, cancellationToken);
                int bet = input != null
                    ? Mathf.Clamp((int)input[0], 0, maxBet)
                    : ComputeNpcBet(NpcStrength.Normal, maxBet);
                m_NetworkBridge.PublishBet(seatIndex, bet);
            }
            canvasCtrl?.ShowChinchiroRollTurn(seatIndex, 1);
            return await m_NetworkBridge.ConsumeBetAsync(seatIndex, cancellationToken);
        }

        BeginNpcTurnControls(canvasCtrl);
        if (await WaitForNpcTurnAsync(m_NpcThinkSeconds, cancellationToken))
        {
            if (canvasCtrl != null)
                await canvasCtrl.PlayChinchiroSkipTransitionAsync(cancellationToken);
        }

        if (m_IsNetworkRound)
        {
            // NPC席: ホストだけがAI値を作って配信し、全員が消費する
            if (m_NetworkBridge.RunsLocalAuthority)
                m_NetworkBridge.PublishBet(seatIndex, ComputeNpcBet(m_PlayerSlots[seatIndex].npcStrength, maxBet));
            return await m_NetworkBridge.ConsumeBetAsync(seatIndex, cancellationToken);
        }

        return ComputeNpcBet(m_PlayerSlots[seatIndex].npcStrength, maxBet);
    }

    /// <summary>NPCのベットAI（従来のratio計算を関数化。ロジック変更禁止）</summary>
    int ComputeNpcBet(NpcStrength strength, int maxBet)
    {
        float ratio = strength switch
        {
            NpcStrength.VeryEasy => Random.Range(0.10f, 0.25f),
            NpcStrength.Easy => Random.Range(0.15f, 0.35f),
            NpcStrength.Normal => Random.Range(0.25f, 0.50f),
            NpcStrength.Hard => Random.Range(0.40f, 0.70f),
            _ => Random.Range(0.55f, 0.90f),
        };
        return Mathf.Clamp(Mathf.Max(1, Mathf.FloorToInt(maxBet * ratio)), 1, maxBet);
    }

    async UniTask PlaceBetAsync(int childSeatIndex, int bet)
    {
        // 0で確定した場合も自分の手番は済んでいる。以後は上限表示を動かさない
        if (childSeatIndex == GetLocalPlayerSlotIndex())
            m_LocalBetResolved = true;

        if (bet <= 0)
        {
            // 0ベットは所持チップも親の支払い余力も動かさないので、上限表示を出し直す必要が無い。
            // ⚠️ この前提が崩れると、画面に出ている上限と実際に入力できる上限がズレる
            Log($"ベット: Seat={childSeatIndex}, Amount=0");
            return;
        }

        AudioManager.Instance.PlaySE(SeType.ChinchiroBetConfirm);
        m_PlayerSlots[childSeatIndex].chips -= bet;
        m_Bets[childSeatIndex] = bet;
        m_DealerMaximumExposure += bet * MaximumMultiplier;
        Log($"ベット: Seat={childSeatIndex}, Amount={bet}, 親最大支払い={m_DealerMaximumExposure}");
        BetChanged?.Invoke(childSeatIndex, bet);
        PublishLocalBetLimit(GetChinchiroCanvasCtrl());
        if (m_PlayerSlots[childSeatIndex].isLocalPlayer)
            await SyncLocalPlayerChipsAsync();
    }

    /// <summary>
    /// この子が賭けられる上限。親の残り支払い余力を <paramref name="shareCount"/> 人で分け合う。
    ///
    /// 配分しないと、先に賭ける子が親の余力を使い切った時点で後続の子は maxBet=0 になり、
    /// ベット画面すら出ない（<see cref="RunBettingPhaseAsync"/> が DecideBetAsync ごと飛ばす）。
    /// ベット順は席index順で固定、かつネットワーク卓では席0＝最初に着席した実プレイヤーなので、
    /// 配分しないと後から座ったプレイヤーはほぼ毎回ベットできなくなる。
    /// 使い残した余力は次の子の計算時に再計算されて繰り越されるため、
    /// 親の総支払い上限（Σ bet×5 ≦ 親の所持）は従来と変わらない。
    ///
    /// ⚠️ この値はホストとゲストが各自ローカルに計算する。両者で 0 と 1以上 に割れると、
    /// 片側だけが DecideBetAsync を飛ばして決定ストリームが噛み合わなくなるため、
    /// 引数は必ず全クライアントで同じ値になる情報（同期済みのチップと席構成）から作ること。
    /// </summary>
    /// <param name="shareCount">親の余力を分け合う人数。1 なら従来どおり残り全額を1人で使える</param>
    int GetMaxBet(int childSeatIndex, int shareCount)
    {
        int childMaxBet = m_PlayerSlots[childSeatIndex].chips / MaximumMultiplier;
        int dealerRemainingCoverage = m_PlayerSlots[m_DealerSeatIndex].chips - m_DealerMaximumExposure;
        if (shareCount > 1)
            dealerRemainingCoverage /= shareCount;
        int dealerMaxBet = Mathf.Max(0, dealerRemainingCoverage / MaximumMultiplier);
        return Mathf.Min(childMaxBet, dealerMaxBet);
    }

    /// <summary>
    /// 親の支払い余力を子で分け合うか。
    /// 実プレイヤーが2人以上座っているときだけ配分する。1人（ホストのみ＋NPC）の卓で配分すると、
    /// 従来より賭けられる額が減るだけになる。
    /// </summary>
    bool ShouldSplitDealerCoverage()
    {
        return m_IsNetworkRound && CountSeatedPlayers() >= 2;
    }

    /// <summary>
    /// 役一覧パネルの「今回のあなたの上限」を更新する。
    /// 先に賭ける子が親の余力を使うと自分の上限は下がるので、ベット確定のたびに出し直す。
    /// 自分の手番が済んだあとは、そのラウンドで自分に適用された値を残す（更新しない）。
    /// 0で確定した場合も手番は済んでいるので、<see cref="m_LocalBetResolved"/> で止める。
    /// </summary>
    void PublishLocalBetLimit(UIcanvasCtrl canvasCtrl)
    {
        if (canvasCtrl == null)
            return;

        int localSlot = GetLocalPlayerSlotIndex();
        if (localSlot < 0 || localSlot >= m_PlayerSlots.Count || !m_PlayerSlots[localSlot].isLocalPlayer)
        {
            // 席が無い（観戦）ときは上限の行自体を出さない
            canvasCtrl.SetChinchiroBetLimit(ChinchiroBetLimitDisplay.Hidden, 0);
            return;
        }

        if (localSlot == m_DealerSeatIndex)
        {
            canvasCtrl.SetChinchiroBetLimit(ChinchiroBetLimitDisplay.Dealer, 0);
            return;
        }

        if (m_LocalBetResolved)
            return;

        int maxBet = GetMaxBet(localSlot, GetDealerCoverageShareCount(localSlot));
        if (maxBet > 0)
        {
            canvasCtrl.SetChinchiroBetLimit(ChinchiroBetLimitDisplay.Amount, maxBet);
            return;
        }

        // 上限0の理由は「自分のチップ不足」と「親の余力不足」の2つある。
        // 取り違えると、同時に出る通知（ChinchiroNoBetNoticeLabel）と正反対のことを言う
        bool ownChipsShort = m_PlayerSlots[localSlot].chips / MaximumMultiplier <= 0;
        canvasCtrl.SetChinchiroBetLimit(
            ownChipsShort
                ? ChinchiroBetLimitDisplay.NotAllowedNoChips
                : ChinchiroBetLimitDisplay.NotAllowedDealerShort,
            0);
    }

    /// <summary>自分の席のスロット番号。卓に着いていなければ負数</summary>
    int GetLocalPlayerSlotIndex()
    {
        return m_IsNetworkRound ? m_NetworkBridge.LocalSeatIndex : LocalPlayerSlotIndex;
    }

    /// <summary>
    /// この子が親の余力を何人で分け合うか。表示専用。
    /// ⚠️ <see cref="RunBettingPhaseAsync"/> の配分と同じ規則で数えること。食い違うと、
    /// 画面に出した上限と実際に入力できる上限がズレる。
    /// </summary>
    int GetDealerCoverageShareCount(int childSeatIndex)
    {
        if (!ShouldSplitDealerCoverage())
            return 1;

        var pendingChildren = new List<int>(ChildPlayerCount);
        foreach (int seatIndex in GetChildTurnOrder())
            pendingChildren.Add(seatIndex);
        int order = pendingChildren.IndexOf(childSeatIndex);
        return order < 0 ? 1 : CountBettableChildren(pendingChildren, order);
    }

    /// <summary>着席している実プレイヤー（ローカル＋リモート）の人数</summary>
    int CountSeatedPlayers()
    {
        int count = 0;
        for (int slot = 0; slot < m_PlayerSlots.Count; slot++)
        {
            if (m_PlayerSlots[slot].isLocalPlayer || m_PlayerSlots[slot].isRemotePlayer)
                count++;
        }
        return count;
    }

    /// <summary>
    /// <paramref name="order"/> 番目以降の子のうち、自分のチップで最低1チップ賭けられる人数。
    /// 賭けられない子まで頭数に入れると、賭けられる子の上限が不要に小さくなる。
    /// 参照するチップは全クライアントで同期済みなので、結果はホストとゲストで一致する。
    /// </summary>
    int CountBettableChildren(List<int> turnOrder, int order)
    {
        int count = 0;
        for (int i = order; i < turnOrder.Count; i++)
        {
            if (m_PlayerSlots[turnOrder[i]].chips >= MaximumMultiplier)
                count++;
        }
        return Mathf.Max(1, count);
    }

    void BeginNpcTurnControls(UIcanvasCtrl canvasCtrl)
    {
        m_NpcSkipCurrentTurnRequested = false;
        if (canvasCtrl?.Chinchiro?.NpcSkipButton != null)
            canvasCtrl.Chinchiro.NpcSkipButton.gameObject.SetActive(!m_IsNetworkRound);
        canvasCtrl?.ShowChinchiroNpcTurnControls(
            () =>
            {
                m_NpcSkipCurrentTurnRequested = true;
                m_NpcTurnCts?.Cancel();
            },
            () =>
            {
                m_NpcFastForwardEnabled = true;
                m_View.SetDiceRollPlaybackSpeed(m_NpcFastForwardPlaybackSpeed);
                canvasCtrl?.SetChinchiroFastForwardActive(true);
                if (m_IsNpcThinkPhase)
                    m_NpcTurnCts?.Cancel();
            });
    }

    async UniTask<bool> WaitForNpcTurnAsync(float seconds, CancellationToken cancellationToken)
    {
        if (m_NpcFastForwardEnabled || seconds <= 0f)
            return m_NpcSkipCurrentTurnRequested;

        using var npcTurnCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        m_NpcTurnCts = npcTurnCts;
        m_IsNpcThinkPhase = true;
        try
        {
            await UniTask.Delay(TimeSpan.FromSeconds(seconds), cancellationToken: npcTurnCts.Token);
        }
        catch (OperationCanceledException) when (m_NpcSkipCurrentTurnRequested || m_NpcFastForwardEnabled)
        {
            return m_NpcSkipCurrentTurnRequested;
        }
        finally
        {
            m_IsNpcThinkPhase = false;
            if (m_NpcTurnCts == npcTurnCts)
                m_NpcTurnCts = null;
        }
        return m_NpcSkipCurrentTurnRequested;
    }

    async UniTask<int[]> PlayNpcDiceRollAsync(int seatIndex, int attempt, CancellationToken cancellationToken)
    {
        using var npcTurnCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        m_NpcTurnCts = npcTurnCts;
        try
        {
            return await m_View.PlayDiceRollAsync(
                seatIndex,
                attempt,
                npcTurnCts.Token,
                m_NpcFastForwardEnabled ? m_NpcFastForwardPlaybackSpeed : 1f);
        }
        finally
        {
            if (m_NpcTurnCts == npcTurnCts)
                m_NpcTurnCts = null;
        }
    }

    async UniTask<ChinchiroHand> RollSeatAsync(int seatIndex, CancellationToken cancellationToken)
    {
        ChinchiroHand hand = default;
        UIcanvasCtrl canvasCtrl = GetChinchiroCanvasCtrl();
        for (int attempt = 1; attempt <= MaximumRollAttempts; attempt++)
        {
            Log($"ロール待機: Seat={seatIndex}, Attempt={attempt}");
            m_View.ShowTurn(seatIndex);
            canvasCtrl?.SetChinchiroHandListActiveParticipant(seatIndex);
            canvasCtrl?.ShowChinchiroRollTurn(seatIndex, attempt);
            bool isNpcTurn = m_PlayerSlots[seatIndex].isNPC;
            if (m_IsNetworkRound)
            {
                if (m_PlayerSlots[seatIndex].isLocalPlayer)
                {
                    canvasCtrl?.HideChinchiroNpcTurnControls();
                    m_View.SetDiceRollPlaybackSpeed(1f);
                    if (m_NetworkBridge.Session.DetachedAuthorityEnabled)
                        await m_NetworkBridge.Session.CollectDetachedLocalInputAsync(seatIndex,
                            (int)SpaceCasino.Network.ChinchiroDecisionType.RollStart,
                            (int)SpaceCasino.Network.ChinchiroDecisionType.DiceResult,
                            async ct => { await m_View.WaitForPlayerRollAsync(attempt, ct); return true; },
                            _ => Array.Empty<long>(), cancellationToken);
                    else
                    {
                        m_NetworkBridge.PrepareMyInput(SpaceCasino.Network.ChinchiroDecisionType.RollStart);
                        await m_View.WaitForPlayerRollAsync(attempt, cancellationToken);
                        if (!m_NetworkBridge.RunsLocalAuthority)
                            m_NetworkBridge.SubmitMyInput(SpaceCasino.Network.ChinchiroDecisionType.RollStart, Array.Empty<long>());
                    }
                }
                else if (m_PlayerSlots[seatIndex].isRemotePlayer)
                {
                    // ホストはリモート席のクリックを待つ。切断・タイムアウト時は自動ロールする
                    if (m_NetworkBridge.RunsLocalAuthority)
                    {
                        await m_NetworkBridge.ServerAwaitRemoteAsync(
                            seatIndex,
                            SpaceCasino.Network.ChinchiroDecisionType.RollStart,
                            cancellationToken);
                    }
                }
                else if (m_NetworkBridge.RunsLocalAuthority)
                {
                    // NPC席の思考待ちはホストだけが行う。ネットワーク中はスキップ不可
                    BeginNpcTurnControls(canvasCtrl);
                    float waitSeconds = Mathf.Max(m_NpcThinkSeconds, m_NpcControlWindowSeconds);
                    await WaitForNpcTurnAsync(waitSeconds, cancellationToken);
                }
            }
            else
            {
                if (isNpcTurn)
                {
                    BeginNpcTurnControls(canvasCtrl);
                }
                if (m_PlayerSlots[seatIndex].isLocalPlayer)
                {
                    canvasCtrl?.HideChinchiroNpcTurnControls();
                    m_View.SetDiceRollPlaybackSpeed(1f);
                    await m_View.WaitForPlayerRollAsync(attempt, cancellationToken);
                }
                else
                {
                    float waitSeconds = Mathf.Max(m_NpcThinkSeconds, m_NpcControlWindowSeconds);
                    if (await WaitForNpcTurnAsync(waitSeconds, cancellationToken) && !SpaceCasino.UI.TutorialCasino.Owns(this))
                    {
                        canvasCtrl?.HideChinchiroNpcTurnControls();
                        canvasCtrl?.HideChinchiroRollTurn();
                        if (canvasCtrl != null)
                            await canvasCtrl.PlayChinchiroSkipTransitionAsync(cancellationToken);
                        return ResolveSeatImmediately(seatIndex, canvasCtrl);
                    }
                }
            }

            AudioManager.Instance.PlaySE(SeType.ChinchiroDiceRoll);
            // 転がりループSEは ChinchiroView がダイスの実角速度から毎フレーム駆動する
            int[] dice;
            try
            {
                bool rollsLocally = !m_IsNetworkRound ||
                    m_NetworkBridge.RunsLocalAuthority; // ホストは全席の物理ロールを実行する権威

                if (rollsLocally)
                {
                    if (SpaceCasino.UI.TutorialCasino.Owns(this))
                        m_View.TutorialDice = seatIndex == LocalPlayerSlotIndex ? new[] { 4, 4, 6 } : new[] { 2, 2, 3 };
                    if (m_IsNetworkRound) m_NetworkBridge.ServerBeginDiceStream();
                    try
                    {
                        dice = isNpcTurn
                            ? await PlayNpcDiceRollAsync(seatIndex, attempt, cancellationToken)
                            : await m_View.PlayDiceRollAsync(seatIndex, attempt, cancellationToken);
                    }
                    finally
                    {
                        if (m_IsNetworkRound) m_NetworkBridge.ServerEndDiceStream();
                    }
                    if (m_IsNetworkRound)
                        m_NetworkBridge.PublishDice(seatIndex, attempt, dice.Length == 3 ? dice : RollDice());
                }
                else
                {
                    // ゲスト: ダイスはストリームで動いている。結果値の配信を待つ
                    dice = await m_NetworkBridge.ConsumeDiceAsync(seatIndex, cancellationToken);
                }

                if (m_IsNetworkRound && m_NetworkBridge.RunsLocalAuthority)
                {
                    // ホストも配信値を消費してキューを空にする（値は自分が発行したものと同一）
                    dice = await m_NetworkBridge.ConsumeDiceAsync(seatIndex, cancellationToken);
                }
            }
            catch (OperationCanceledException) when (isNpcTurn && m_NpcSkipCurrentTurnRequested)
            {
                AudioManager.Instance.StopChinchiroDiceRollLoopSE();
                canvasCtrl?.HideChinchiroNpcTurnControls();
                canvasCtrl?.HideChinchiroRollTurn();
                if (canvasCtrl != null)
                    await canvasCtrl.PlayChinchiroSkipTransitionAsync(cancellationToken);
                return ResolveSeatImmediately(seatIndex, canvasCtrl);
            }
            catch
            {
                AudioManager.Instance.StopChinchiroDiceRollLoopSE();
                throw;
            }
            AudioManager.Instance.StopChinchiroDiceRollLoopSE();
            int[] resolvedDice = dice.Length == 3 ? dice : RollDice();
            hand = ChinchiroHandEvaluator.Evaluate(resolvedDice);
            canvasCtrl?.UpdateChinchiroHandList(seatIndex, hand, attempt);
            Log($"ロール結果: Seat={seatIndex}, Dice=[{string.Join(",", hand.Dice)}], Role={hand.Role}, Deme={hand.Deme}, Multiplier={hand.Multiplier}");
            if ((m_PlayerSlots[seatIndex].isLocalPlayer || seatIndex == m_DealerSeatIndex) &&
                (!m_IsNetworkRound || m_NetworkBridge.LocalSeatIndex >= 0))
                await ShowDiceResultCameraAsync(resolvedDice, hand, cancellationToken);
            canvasCtrl?.HideChinchiroRollTurn();
            HandRolled?.Invoke(seatIndex, hand, attempt);
            if (hand.IsResolved)
                return hand;

            if (canvasCtrl != null && attempt < MaximumRollAttempts)
                await canvasCtrl.ShowChinchiroRerollNoticeAsync(GetParticipantDisplayName(seatIndex), attempt + 1, cancellationToken);

        }
        return hand;
    }

    ChinchiroHand ResolveSeatImmediately(int seatIndex, UIcanvasCtrl canvasCtrl)
    {
        ChinchiroHand hand = default;
        for (int attempt = 1; attempt <= MaximumRollAttempts; attempt++)
        {
            canvasCtrl?.SetChinchiroHandListActiveParticipant(seatIndex);
            hand = ChinchiroHandEvaluator.Evaluate(SpaceCasino.UI.TutorialCasino.Owns(this)
                ? (seatIndex == LocalPlayerSlotIndex ? new[] { 4, 4, 6 } : new[] { 2, 2, 3 }) : RollDice());
            canvasCtrl?.UpdateChinchiroHandList(seatIndex, hand, attempt);
            HandRolled?.Invoke(seatIndex, hand, attempt);
            if (hand.IsResolved)
                return hand;
        }

        return hand;
    }

    /// <summary>
    /// 出目一覧へ渡す参加者スロット順の素性。
    /// マルチではスロット0が自分とは限らないため、UI側で決め打ちさせずここで解決する。
    /// 表示名ではなく素性を渡すのは、UI側でラウンド途中の言語切替に追従させるため。
    /// </summary>
    ChinchiroParticipantInfo[] BuildParticipantInfos()
    {
        var infos = new ChinchiroParticipantInfo[ParticipantCount];
        for (int slot = 0; slot < ParticipantCount; slot++)
        {
            if (slot < m_PlayerSlots.Count && m_PlayerSlots[slot].isLocalPlayer)
            {
                infos[slot] = new ChinchiroParticipantInfo { Kind = ChinchiroParticipantKind.LocalPlayer };
                continue;
            }
            if (slot < m_PlayerSlots.Count && m_PlayerSlots[slot].isRemotePlayer)
            {
                infos[slot] = new ChinchiroParticipantInfo
                {
                    Kind = ChinchiroParticipantKind.RemotePlayer,
                    RemoteName = m_PlayerSlots[slot].remoteName,
                };
                continue;
            }
            infos[slot] = new ChinchiroParticipantInfo
            {
                Kind = ChinchiroParticipantKind.Npc,
                NpcNumber = GetNpcDisplayNumber(slot),
            };
        }
        return infos;
    }

    /// <summary>
    /// 参加者の表示名。文言は多言語テーブルを持つ UIcanvasCtrl 側から取る。
    /// UIが無い（観戦・卓の外）ときはログ用に日本語の既定値を返す。
    /// </summary>
    string GetParticipantDisplayName(int seatIndex)
    {
        UIcanvasCtrl canvasCtrl = GetChinchiroCanvasCtrl();
        if (seatIndex >= 0 && seatIndex < m_PlayerSlots.Count)
        {
            if (m_PlayerSlots[seatIndex].isLocalPlayer)
                return canvasCtrl != null ? canvasCtrl.ChinchiroYouLabel : "あなた";
            if (m_PlayerSlots[seatIndex].isRemotePlayer)
            {
                if (!string.IsNullOrEmpty(m_PlayerSlots[seatIndex].remoteName))
                    return m_PlayerSlots[seatIndex].remoteName;
                return canvasCtrl != null ? canvasCtrl.ChinchiroRemotePlayerLabel : "リモートプレイヤー";
            }
        }
        int npcNumber = GetNpcDisplayNumber(seatIndex);
        return canvasCtrl != null ? canvasCtrl.GetChinchiroNpcLabel(npcNumber) : $"NPC {npcNumber}";
    }

    int GetNpcDisplayNumber(int seatIndex)
    {
        int number = 0;
        for (int slot = 0; slot <= seatIndex && slot < m_PlayerSlots.Count; slot++)
        {
            if (m_PlayerSlots[slot].isNPC)
                number++;
        }
        return Mathf.Max(1, number);
    }

    async UniTask SettleAsync(ChinchiroHand dealerHand, CancellationToken cancellationToken)
    {
        int localSlot = m_IsNetworkRound ? m_NetworkBridge.LocalSeatIndex : LocalPlayerSlotIndex;
        bool hasLocalPlayer = localSlot >= 0 && localSlot < m_PlayerSlots.Count;
        int localChipsBeforeSettlement = hasLocalPlayer ? m_PlayerSlots[localSlot].chips : 0;
        int localNetDelta = 0;
        foreach (int childSeatIndex in GetChildTurnOrder())
        {
            int bet = m_Bets[childSeatIndex];
            if (bet <= 0)
                continue;

            ChinchiroOutcome outcome = dealerHand.IsDealerImmediate
                ? (dealerHand.IsDealerImmediateWin ? ChinchiroOutcome.DealerWin : ChinchiroOutcome.ChildWin)
                : ChinchiroHandEvaluator.Compare(dealerHand, m_Hands[childSeatIndex]);
            int multiplier = ChinchiroHandEvaluator.GetPayoutMultiplier(
                dealerHand,
                m_Hands[childSeatIndex],
                outcome);
            int dealerPayment = outcome == ChinchiroOutcome.ChildWin
                ? Mathf.Min(bet * multiplier, Mathf.Max(0, m_PlayerSlots[m_DealerSeatIndex].chips))
                : 0;
            var settlement = new ChinchiroSettlement(
                childSeatIndex,
                outcome,
                bet,
                multiplier,
                dealerPayment);
            ApplySettlement(settlement);
            Log($"精算: Child={childSeatIndex}, Outcome={outcome}, Bet={bet}, Multiplier={multiplier}, DealerPayment={dealerPayment}, Delta={settlement.ChildNetDelta}");
            await AnimateSettlementAsync(settlement, cancellationToken);
            if (settlement.ChildSlotIndex == localSlot)
                localNetDelta += settlement.ChildNetDelta;
            Settled?.Invoke(settlement);
        }

        SyncLocalPlayerChips();
        SpaceCasino.UI.TutorialCasino.Settled(this, localNetDelta > 0);
        if (m_View != null) m_View.TutorialDice = null;
        // 精算は上で確定済み。案内の所有権を解放した後に卓内残高を再代入しない。
        await SyncLocalPlayerChipsAsync(syncBalance: false);
        // 離席中に終わった精算から、閉じた結果画面を開き直さない。
        cancellationToken.ThrowIfCancellationRequested();
        if (!hasLocalPlayer)
            return;

        if (m_DealerSeatIndex == localSlot)
            localNetDelta = m_PlayerSlots[localSlot].chips - localChipsBeforeSettlement;

        bool localRolled = m_DealerSeatIndex == localSlot ||
                           (m_Bets[localSlot] > 0 && !dealerHand.IsDealerImmediate);

        if (localNetDelta > 0)
            AudioManager.Instance.PlaySE(SeType.ChinchiroResultWin);
        else if (localNetDelta < 0)
            AudioManager.Instance.PlaySE(SeType.ChinchiroResultLose);

        CameraManager.Instance?.UICanvasCtrl?.ShowChinchiroResult(
            localNetDelta,
            dealerHand,
            m_Hands[localSlot],
            localRolled,
            m_DealerSeatIndex == localSlot,
            this, m_DealerSeatIndex == localSlot ? -1 : m_Bets[localSlot], m_PlayerData.StarChip);
    }

    void ApplySettlement(ChinchiroSettlement settlement)
    {
        PlayerSlot dealer = m_PlayerSlots[m_DealerSeatIndex];
        PlayerSlot child = m_PlayerSlots[settlement.ChildSlotIndex];
        int payment = settlement.Bet * settlement.Multiplier;

        switch (settlement.Outcome)
        {
            case ChinchiroOutcome.DealerWin:
                child.chips -= payment - settlement.Bet;
                dealer.chips += payment;
                break;
            case ChinchiroOutcome.ChildWin:
                child.chips += settlement.Bet + settlement.DealerPayment;
                dealer.chips -= settlement.DealerPayment;
                break;
            case ChinchiroOutcome.Draw:
                child.chips += settlement.Bet;
                break;
            case ChinchiroOutcome.NoHandDraw:
                break;
        }
    }

    async UniTask AnimateSettlementAsync(ChinchiroSettlement settlement, CancellationToken cancellationToken)
    {
        int payment = settlement.Bet * settlement.Multiplier;
        switch (settlement.Outcome)
        {
            case ChinchiroOutcome.DealerWin:
                await UniTask.WhenAll(
                    m_View.AnimateChipTransferAsync(PotSeatIndex, m_DealerSeatIndex, settlement.Bet, cancellationToken),
                    m_View.AnimateChipTransferAsync(settlement.ChildSlotIndex, m_DealerSeatIndex, payment - settlement.Bet, cancellationToken));
                break;
            case ChinchiroOutcome.ChildWin:
                await UniTask.WhenAll(
                    m_View.AnimateChipTransferAsync(PotSeatIndex, settlement.ChildSlotIndex, settlement.Bet, cancellationToken),
                    m_View.AnimateChipTransferAsync(
                        m_DealerSeatIndex,
                        settlement.ChildSlotIndex,
                        settlement.DealerPayment,
                        cancellationToken));
                break;
            case ChinchiroOutcome.Draw:
                await m_View.AnimateChipTransferAsync(PotSeatIndex, settlement.ChildSlotIndex, settlement.Bet, cancellationToken);
                break;
            case ChinchiroOutcome.NoHandDraw:
                break;
        }
    }

    IEnumerable<int> GetChildTurnOrder()
    {
        for (int seatIndex = 0; seatIndex < ParticipantCount; seatIndex++)
        {
            if (seatIndex != m_DealerSeatIndex)
                yield return seatIndex;
        }
    }

    static int[] RollDice()
    {
#if UNITY_EDITOR || SPACECASINO_DEBUG
        // デバッグツール: 強制出目が指定されていればそれを返す
        if (CasinoDebugState.TryConsumeChinchiroDice(out int[] forcedDice))
            return forcedDice;
#endif
        return new[] { Random.Range(1, 7), Random.Range(1, 7), Random.Range(1, 7) };
    }

    void SetFlow(ChinchiroFlow flow)
    {
        Flow = flow;
        Log($"状態遷移: {flow}");
        m_View.SetState(flow);
        FlowChanged?.Invoke(flow);
    }

    void SyncLocalPlayerChips()
    {
        // ネットワークラウンドでは自分の席は slot 0 とは限らない
        int mySlot = m_IsNetworkRound ? m_NetworkBridge.LocalSeatIndex : LocalPlayerSlotIndex;
        if (mySlot < 0) return; // 観戦（ホストが不参加で権威実行しているだけ）の場合は書き戻さない
        if (!SpaceCasino.UI.TutorialCasino.SyncTableBalance(this, m_PlayerSlots[mySlot].chips))
            m_PlayerData.StarChip = m_PlayerSlots[mySlot].chips;
    }

    async UniTask SyncLocalPlayerChipsAsync(bool syncBalance = true)
    {
        if (syncBalance) SyncLocalPlayerChips();
        if (m_IsNetworkRound && (m_NetworkPresentationReleased || m_NetworkBridge.LocalSeatIndex < 0))
            return;
        if (CameraManager.Instance?.ModelUICameraCtrl != null)
            await CameraManager.Instance.ModelUICameraCtrl.SetCurrentChipsHeldValue();
    }

    /// <summary>
    /// ネットワークラウンドの再戦決定。
    /// 各プレイヤー席が再戦/終了を投票し、1人でも再戦がいれば次ラウンドへ（終了者は離席）。
    /// </summary>
    async UniTask<bool> DecideNetworkReplayAsync(UIcanvasCtrl canvasCtrl, CancellationToken token)
    {
        int mySlot = m_NetworkBridge.LocalSeatIndex;

        // ⚠️ リモート席の待ち受けは、自分の投票UIを出すより前に張ること。
        // 投票UIは全クライアントで同時に出るので、ゲストがホストより速くクリックすると
        // その票は待ち受け前に届いて破棄され（CasinoTableSession.CmdSubmitInput）、
        // 30秒後に「終了」と見なされて再戦を押した本人が卓から蹴り出される。
        Dictionary<int, UniTask<long[]>> pendingVotes = null;
        if (m_NetworkBridge.RunsLocalAuthority)
        {
            pendingVotes = new Dictionary<int, UniTask<long[]>>(ParticipantCount);
            for (int slot = 0; slot < ParticipantCount; slot++)
            {
                if (m_PlayerSlots[slot].isRemotePlayer)
                    pendingVotes[slot] = m_NetworkBridge.ServerAwaitRemoteAsync(
                        slot, SpaceCasino.Network.ChinchiroDecisionType.ReplayVote, token).Preserve();
            }
        }

        // 自席があれば従来の終了/再戦UIで意思表示して提出する
        if (mySlot >= 0)
        {
            if (m_NetworkBridge.Session.DetachedAuthorityEnabled)
                await m_NetworkBridge.Session.CollectDetachedLocalInputAsync(mySlot,
                    (int)SpaceCasino.Network.ChinchiroDecisionType.ReplayVote,
                    (int)SpaceCasino.Network.ChinchiroDecisionType.ReplayVote,
                    async ct => canvasCtrl != null && await canvasCtrl.WaitForChinchiroEndDecisionAsync(m_PlayerData.StarChip > 0, ct),
                    value => new long[] { value ? 1 : 0 }, token);
            else
            {
                m_NetworkBridge.PrepareMyInput(SpaceCasino.Network.ChinchiroDecisionType.ReplayVote);
                bool myVote = canvasCtrl != null && await canvasCtrl.WaitForChinchiroEndDecisionAsync(m_PlayerData.StarChip > 0, token);
                m_NetworkBridge.SubmitMyInput(SpaceCasino.Network.ChinchiroDecisionType.ReplayVote, new long[] { myVote ? 1 : 0 });
            }
        }

        // ホスト: 全プレイヤー席の投票を回収して配信する
        if (pendingVotes != null)
        {
            foreach (var pair in pendingVotes)
            {
                long[] vote = await pair.Value;
                m_NetworkBridge.PublishReplayVote(pair.Key, vote != null && vote.Length > 0 && vote[0] == 1);
            }
        }

        // 全クライアント: 全プレイヤー席の投票を消費して合議する
        bool anyReplay = false;
        bool myVoted = mySlot < 0;
        for (int slot = 0; slot < ParticipantCount; slot++)
        {
            if (!m_PlayerSlots[slot].isLocalPlayer && !m_PlayerSlots[slot].isRemotePlayer) continue;
            bool voted = await m_NetworkBridge.ConsumeReplayVoteAsync(slot, token);
            anyReplay |= voted;
            if (slot == mySlot)
                myVoted = voted;

            // 終了を選んだプレイヤーの席はホストがNPC引き継ぎにし、次ラウンドでNPC席として再構成する
            if (!voted && m_NetworkBridge.RunsLocalAuthority && m_PlayerSlots[slot].isRemotePlayer)
                m_NetworkBridge.Session.ServerHandleClientDisconnect(m_NetworkBridge.Session.GetSeat(slot).SteamId);
        }

        // 自分が終了を選んだ場合は自分だけ離席する（他プレイヤーが再戦でも自分は抜ける）
        if (mySlot >= 0 && !myVoted)
        {
            m_NetworkBridge.LeaveSeat();
            if (m_NetworkBridge.RunsLocalAuthority && anyReplay)
            {
                // ホストは退卓後も卓の権威実行を継続する
                m_PlayerSlots[mySlot].isLocalPlayer = false;
                m_PlayerSlots[mySlot].isRemotePlayer = false;
                m_PlayerSlots[mySlot].isNPC = true;
                await ReleaseNetworkHostPresentationAsync();
                return true;
            }

            await ReleaseGameAsync();
            return false;
        }

        return anyReplay;
    }

    /// <summary>ホストが退卓した後もネットワーク卓の権威実行を止めず、ローカル表示だけを終了する。</summary>
    async UniTask ReleaseNetworkHostPresentationAsync()
    {
        if (m_IsReleasing)
            return;

        m_IsReleasing = true;
        m_NetworkPresentationReleased = true;
        m_SeatPresentationCts?.Cancel();
        Log("ホスト退卓: ネットワーク卓の権威実行を継続");
        CameraManager.Instance?.UICanvasCtrl?.SetChinchiroFastForwardActive(false);
        CameraManager.Instance?.UICanvasCtrl?.HideChinchiroUi();
        try
        {
            CameraManager manager = CameraManager.Instance;
            UIcanvasCtrl canvasCtrl = manager?.UICanvasCtrl;
            Casino_CameraMoveCtrl cameraCtrl = manager?.Casino_MainCameraCtrl;

            await UniTask.Yield();
            await FinishLocalPresentationAsync(canvasCtrl, cameraCtrl);
        }
        finally
        {
            m_IsReleasing = false;
            if (s_ActiveInstance == this)
                s_ActiveInstance = null;
        }
    }
}

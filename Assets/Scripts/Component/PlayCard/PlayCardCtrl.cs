using Cysharp.Threading.Tasks;
using DG.Tweening;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using TextImport;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.UI;
using Random = UnityEngine.Random;
using Sequence = DG.Tweening.Sequence;
using SpaceCasino.Casino.Result;

public partial class PlayCardCtrl : MonoBehaviour, ICasinoInteractable
{
    long m_ResultStartChips;
    CasinoResultOutcome m_BlackjackResultOutcome;
    bool m_ResultReplayStarting;

    void BeginRoundPresentation(bool useSeatChips)
    {
        CameraManager.Instance.UICanvasCtrl.ClearCasinoRoundResult(this);
        m_ResultReplayStarting = false;
        PlayerSlot local = m_PlayerSlots.Find(slot => slot.isLocalPlayer);
        m_ResultStartChips = useSeatChips && local != null ? local.chips : m_CharaSO.StarChip;
    }

    void PresentCardResult(CasinoGameKind game, CasinoResultOutcome outcome, long returned,
        CasinoResultReason reason, int primary = 0, int secondary = 0, long wagered = -1,
        BaccaratWinningBet winningBaccaratBets = BaccaratWinningBet.None,
        BaccaratWinningBet pushedBaccaratBets = BaccaratWinningBet.None,
        BaccaratWinningBet losingBaccaratBets = BaccaratWinningBet.None)
    {
        PlayerSlot local = m_PlayerSlots.Find(slot => slot.isLocalPlayer);
        long balance = game == CasinoGameKind.Blackjack ? m_CharaSO.StarChip : local != null ? local.chips : m_CharaSO.StarChip;
        long net = balance - m_ResultStartChips;
        if (wagered < 0) wagered = returned - net;
        UIcanvasCtrl ui = CameraManager.Instance.UICanvasCtrl;
        ui.HidePokerPhaseBanner();
        ui.PresentCasinoRoundResult(this, new CasinoRoundResult(game, outcome, net, balance,
            wagered, returned, reason, primary, secondary, winningBaccaratBets: winningBaccaratBets,
            pushedBaccaratBets: pushedBaccaratBets, losingBaccaratBets: losingBaccaratBets));
    }
    public enum PlayCardType
    {
        FirstMenu,
        Poker,
        Baccarat,
        Blackjack,
    }

    public enum PokerFlow
    {
        None,
        Preflop,
        BettingRound,
        Flop,
        Turn,
        River,
        Showdown,
    }

    public enum BaccaratFlow
    {
        None,
        Betting,
        InitialDeal,
        ThirdCardDraw,
        Result,
    }

    public enum BlackjackFlow
    {
        None,
        Betting,
        InitialDeal,
        Insurance,
        PlayerAction,
        DealerAction,
        Result,
    }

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
    [SerializeField] CasinoRuleSO m_PorkerRule;
    [SerializeField] CasinoRuleSO m_BacarratRule;
    [SerializeField] CasinoRuleSO m_BlackJackRule;

    [SerializeField] Collider[] m_FirstInteractionColliders;
    [SerializeField, ReadOnly] PlayCardType m_PlayCardPhase;
    [SerializeField, ReadOnly] PokerFlow m_PokerFlow;

    [Header("Casino Text Table")]
    [SerializeField] TextImport.CasinoTextTableSO m_CasinoTextTable;

    [SerializeField] Camera m_CommunityCardRenderCamera;
    [SerializeField] Transform m_DefaultCameraPosTransParent;
    [SerializeField] Transform m_BaccaratCameraPos;
    [SerializeField, Min(0f), Tooltip("バカラの着席カメラを視線方向へ後退させる距離（卓ローカル単位。ワールドでは卓の縮尺が掛かる）。0 で m_BaccaratCameraPos の位置そのまま")]
    float m_BaccaratCameraPullBack = 3.69f;
    [SerializeField] Transform m_BlackjackCameraPos;
    [SerializeField, Min(0f), Tooltip("ブラックジャックの着席カメラを視線方向へ後退させる距離（卓ローカル単位。ワールドでは卓の縮尺が掛かる）。0 で m_BlackjackCameraPos の位置そのまま")]
    float m_BlackjackCameraPullBack = 3.69f;
    [SerializeField] List<Transform> m_DefaultCameraPosTrans = new List<Transform>();
    [SerializeField] Transform m_CommyunityCard;

    [Header("Camera Bezier Control Points")]
    [SerializeField] List<Transform> m_BezierControlPoints = new List<Transform>();

    [Header("Bezier Arc Parameters")]
    [SerializeField] float m_ZSpread = 10f;       // 始点・終点のZ軸方向の広がり
    [SerializeField] float m_InnerZSpread = 6f;   // 中間制御点（P1〜Pn-2）のZ軸方向の広がり
    [SerializeField] float m_XArcHeight = 5f;     // X軸方向の弧の高さ
    [SerializeField, Range(0f, 1f)] float m_WaypointSpan = 1f; // 曲線中央からのウェイポイント配置範囲（0〜1）

    [SerializeField] Transform m_DeckParent;
    [SerializeField] GameObject[] m_CardPrefabs;
    // ⚠️ 山札・手札・コミュニティカードの間隔は卓ローカル単位。ワールドでは卓の縮尺（TableScale）が掛かる。
    //    ワールド絶対値のままだと、卓を 0.13 倍に縮めた惑星卓では 52 枚の山札が 2.6m の列に広がり、
    //    手札は卓の下に沈んで見えなくなる（ブラックジャックの m_BlackjackCardMaxSpacing と同じ規約）。
    [SerializeField, Min(0f), Tooltip("山札を積むときの 1 枚ごとの厚み（卓ローカル単位。ワールドでは卓の縮尺が掛かる）")]
    float m_DefaultDeckSpace = 0.1f;
    [SerializeField] Vector3 m_AllignDeckDirection;
    [SerializeField, Min(0f), Tooltip("山札を横へずらして扇状にするときの 1 枚ごとのずれ（卓ローカル単位。ワールドでは卓の縮尺が掛かる）")]
    float m_AllignDeckSpace = 0.0f;
    [SerializeField, ReadOnly] GameObject[] m_SpawnCards;
    [SerializeField] List<Transform> m_HandCardList = new List<Transform>();
    [SerializeField, Min(0f), Tooltip("ポーカーの手札・コミュニティカードの並び間隔（卓ローカル単位。ワールドでは卓の縮尺が掛かる）")]
    float m_PokerHandCardSpacing = 1.5f;

    // ランタイム管理用（非シリアライズ）
    List<GameObject>[] m_PlayerHandCards;   // [プレイヤーIndex] → 手札リスト
    List<GameObject> m_CommunityCards;      // テーブルのコミュニティカード
    bool[] m_FoldedSlots;                   // [プレイヤーIndex] → フォールドしたか
    int m_Pot;                              // 現在のポット
    int m_CurrentBet;                       // 現在のラウンドの最高ベット額
    int[] m_RoundBets;                      // [プレイヤーIndex] → このラウンドのベット額

    // ブラインド設定。固定シート（0番人=SB, 1番人=BB）で徴収する。
    // ディーラーボタンのローテーションは未実装のため、常に同じ2席が担当する。
    [SerializeField] int m_SmallBlindAmount = 5;
    [SerializeField] int m_BigBlindAmount = 10;

    [SerializeField, ReadOnly] float m_SaveCameraFov;
    Vector3 m_SaveCameraPos;
    Quaternion m_SaveCameraRot;
    float m_SaveCameraYaw;
    float m_SaveCameraPitch;
    // 着席（ルール確認後のカメラ移動）が完了したか。終了時のカメラ復帰可否に使う
    bool m_HasSeated;
    InputAction m_EscapeAction;
    // 待機ロビーの開始待ちを中断するためのCTS（ESCでの離席から止める）
    CancellationTokenSource m_TableLobbyCts;
    CancellationTokenSource m_BaccaratReadCts;
    readonly Dictionary<TMP_Text, string> m_PokerBettingOriginalTmpLabels = new Dictionary<TMP_Text, string>();
    readonly Dictionary<TMP_Text, Color> m_PokerBettingOriginalTmpColors = new Dictionary<TMP_Text, Color>();
    readonly Dictionary<TMP_Text, TextAlignmentOptions> m_PokerBettingOriginalTmpAlignments = new Dictionary<TMP_Text, TextAlignmentOptions>();
    readonly Dictionary<Transform, Vector3> m_PokerBettingPanelDefaultScales = new Dictionary<Transform, Vector3>();
    [SerializeField, Min(0.1f)] float m_PokerPhaseDescriptionDisplaySeconds = 2.5f;
    CancellationTokenSource m_PokerPhaseDescriptionTooltipCts;
    Keyboard m_TextInputKeyboard;
    int m_TextInputCaptureCount;

    [Header("カメラの浮遊揺れ")]
    [SerializeField, Range(0f, 1f), Tooltip("着席中の上下の揺れ幅の倍率（1 で通常、0 で完全停止）")]
    float m_CameraFloatScale = 0.2f;

    // スロットと違い中心をずらす指定は無いので既定は 0（倍率を下げても揺れの平均位置は動かない）
    [SerializeField, Range(-0.5f, 0.5f), Tooltip("着席中の揺れの中心を目の高さから上下にずらす量（m）")]
    float m_CameraFloatCenterOffset;

    [Header("Hand Card Placement")]
    [SerializeField] Transform m_HandCardParent;       // HandCardの親（nullの場合はthis.transform）
    // ⚠️ 席アンカーからの距離・高さも卓ローカル単位。ワールド絶対値のままだと惑星卓（0.13 倍）では
    //    席の視線方向へ 2.2m も進んで卓の下に潜り、自分の手札が画面に出なかった。
    [SerializeField, Tooltip("席アンカーの forward 軸上の距離（卓ローカル単位。ワールドでは卓の縮尺が掛かる）")]
    float m_HandCardOffset = 5f;
    [SerializeField, Tooltip("卓の上方向への高さ調整（卓ローカル単位。ワールドでは卓の縮尺が掛かる）")]
    float m_HandCardHeight = 0f;
    [SerializeField] float m_HandCardRotationX = 0f;   // X軸回転（度）

    [Header("Drop Card Placement")]
    [SerializeField] Transform m_HandDropCardParent;
    [SerializeField] List<Transform> m_HandDropCardChildList = new List<Transform>();
    [SerializeField] Vector3 m_HandDropCardRotation = new Vector3(-90f, 0f, 180f);
    [SerializeField, Tooltip("席アンカーの forward 軸上の距離（卓ローカル単位。ワールドでは卓の縮尺が掛かる）")]
    float m_HandDropCardOffset = 5f;
    [SerializeField] float m_FoldAnimationDuration = 0.5f; // フォールドアニメーションの速度
    [SerializeField] float m_FoldCardSpacing = 0.3f;       // フォールドカード間の間隔

    [Header("Player Slots")]
    [SerializeField] CharaSO m_CharaSO;
    [SerializeField, Tooltip("マルチプレイ同期ブリッジ（同一GameObject。ソロ専用卓ではnull可）")]
    SpaceCasino.Network.PlayCardNetworkBridge m_NetworkBridge;
    [SerializeField] List<PlayerSlot> m_PlayerSlots = new List<PlayerSlot>();

    const int NetworkPlayerSlotCount = 4;
    bool m_NetworkAuthorityOnly;

    [Header("NPC")]
    [SerializeField] List<NPCCtrl> m_NPCPrefabs = new List<NPCCtrl>();
    [SerializeField, Min(0.01f), Tooltip("生成するNPCの実効スケール。惑星上のNPC（0.45）に合わせる。プレハブごとに素のスケールが違う（ディーラーは1.0）ため、ここで揃える")]
    float m_NpcReferenceScale = 0.45f;
    [SerializeField] List<NPCCharaSO> m_NPCCharaSOList = new List<NPCCharaSO>();
    [SerializeField] List<string> m_RandomNPCNames = new List<string> { "NPC A", "NPC B", "NPC C", "NPC D" };
    [SerializeField] float m_NPCDistance = 3f;      // カメラ位置からNPCまでの距離（外側）
    [SerializeField] float m_NPCHeight = 0f;        // NPCのY軸オフセット
    [SerializeField] LayerMask m_GroundLayerMask = -1;
    [SerializeField] float m_RaycastHeight = 100f;
    Transform[] m_SpawnNPCs = Array.Empty<Transform>();
    string[] m_NPCNames;

    [Header("Dealer NPC")]
    [SerializeField] NPCCtrl m_DealerNPCPrefab;          // ディーラーNPCプレハブ
    [SerializeField] Transform m_DealerNPCSpawnPos;      // ディーラーNPC配置位置
    [SerializeField, Min(0.01f), Tooltip("PlayCardのディーラー専用の実効スケール。客NPCや共通プレハブの大きさは変更しない")]
    float m_DealerNpcReferenceScale = 0.36f;
    NPCCtrl m_SpawnDealerNPC;                            // 生成されたディーラーNPCインスタンス
    SpaceCasino.UI.PokerLocalHandPresentation m_LocalPokerHandPresentation;
    Transform m_PokerFocusDisplay;
    Camera m_PokerFocusCamera;
    Vector3[] m_PokerFocusCorners;
    Vector3 m_PokerFocusCenter;

    [Header("NPC Camera")]
    [SerializeField] Camera m_NPCCameraPrefab;           // NPCカメラのプレハブ
    [SerializeField] float m_NPCCameraDistance = 1f;    // HeadPositionからの距離
    [SerializeField] float m_NPCCameraHeight = 0.5f;    // 高さオフセット
    [SerializeField] Vector3 m_NPCCameraAngleOffset = Vector3.zero; // 角度調整
    Camera[] m_SpawnNPCCameras;

    [Header("NPC UI Display")]
    [SerializeField] float m_PlayerUIDisplaySpacing = 1.5f;  // UI整列間隔
    RenderTexture[] m_SpawnNPCRenderTextures;                // 生成されたレンダーテクスチャ配列
    GameObject[] m_SpawnPlayerUIDisplays;                     // 生成されたUIプレハブ配列

    [Header("Teble Up Display")]
    [SerializeField] Transform[] m_UpDisplay = new Transform[3];
    [SerializeField] float m_UpDisplayDuration = 0.2f;
    // 従来のプレハブ保存値は保持する。ポーカーの画角はディスプレイから自動計算する。
    [SerializeField, HideInInspector] float m_UpDisplayTargetFov = 60;
    [SerializeField, Min(1f), Tooltip("バカラ・ブラックジャックのプレイ中に固定する水平FOV（設定値の影響を受けない）")]
    float m_PlayCardFixedFov = 90f;

    [SerializeField] SpeechBubble m_SpeechBubblePrefab;

    [Header("Baccarat Card Placement")]
    [SerializeField] Transform m_BaccaratPlayerCardParent;  // プレイヤー側カード配置親
    [SerializeField] Transform m_BaccaratBankerCardParent;  // バンカー側カード配置親
    [SerializeField] TextMeshPro m_BaccaratPlayerLabel;     // プレイヤー側カードエリアの常設ラベル（3D配置）
    [SerializeField] TextMeshPro m_BaccaratBankerLabel;     // バンカー側カードエリアの常設ラベル（3D配置）
    [SerializeField, Min(0f), Tooltip("バカラのカード間隔（卓ローカル単位。ワールドでは卓の縮尺が掛かる）")]
    float m_BaccaratCardSpacing = 1.5f;    // カード間隔
    // バカラ用ランタイム管理変数
    List<GameObject> m_BaccaratPlayerCards;     // プレイヤー側のカード
    List<GameObject> m_BaccaratBankerCards;     // バンカー側のカード
    int[] m_BaccaratPlayerBets;                 // [スロットIndex] → Playerへのベット額
    int[] m_BaccaratBankerBets;                 // [スロットIndex] → Bankerへのベット額
    int[] m_BaccaratTieBets;                    // [スロットIndex] → Tieへのベット額
    int[] m_BaccaratPlayerPairBets;             // [スロットIndex] → Player Pairへのベット額
    int[] m_BaccaratBankerPairBets;             // [スロットIndex] → Banker Pairへのベット額
    Dictionary<string, int> m_BaccaratTempBets; // プレイヤーの一時ベット管理 ("Player", "Banker", "Tie", "PlayerPair", "BankerPair")

    [Header("Baccarat UI Colors")]
    [SerializeField, ColorUsage(true, true)] Color m_BetConfirmButtonDisabledColor = new Color(0.3f, 0.3f, 0.3f, 1.0f);
    [SerializeField, ColorUsage(true, true)] Color m_BetConfirmButtonEnabledColor = Color.white;
    [SerializeField] Color m_BetConfirmButtonDisabledTextColor = new Color(0.3f, 0.3f, 0.3f, 1.0f);
    [SerializeField] Color m_BetConfirmButtonEnabledTextColor = Color.white;

    // バカラUI用アルファ値定数
    const float ALPHA_BACKGROUND = 0.96f;
    const float ALPHA_FRAME = 1.0f;

    [Header("Blackjack Card Placement")]
    [SerializeField] Transform m_BlackjackPlayerCardParent;
    [SerializeField] Transform m_BlackjackDealerCardParent;
    [SerializeField] Transform m_FirstHandCardParent;
    [SerializeField] Transform m_SecondHandCardParent;
    //[SerializeField] Transform m_CardBackGround;
    //[SerializeField] Transform m_SecondCardBackGround;
    [SerializeField] RendererGroupAlpha m_BankerBackGroundGroup;
    [SerializeField] TextMeshPro m_BankerSideInfo;
    [SerializeField] RendererGroupAlpha m_CardBackGroundGroup;
    [SerializeField] TextMeshPro m_PlayerSideInfo;
    [SerializeField] RendererGroupAlpha m_SecondCardBackGroundGroup;
    [SerializeField] TextMeshPro m_PlayerSecondSideInfo;
    [SerializeField, Min(0f), Tooltip("ブラックジャックの手札を並べる基準間隔（卓ローカル単位。ワールドでは卓の縮尺が掛かる）。この間隔で並べ、背景パネルの幅に収まらない枚数になったときだけ自動で詰まる")]
    float m_BlackjackCardMaxSpacing = 1.0148f;
    [SerializeField, Range(0f, 1f), Tooltip("カードを重ねずに並べるときの、隣とのすき間（カード幅に対する割合）。0 でカード同士が接する")]
    float m_BlackjackCardGapRatio = 0.05f;
    [SerializeField, Min(1f), Tooltip("手札の並びを背景パネルの何倍の幅まで広げてよいか。重ねない代わりに横へ伸ばし、この上限を超えたときだけカードを縮小する")]
    float m_BlackjackCardMaxRowWidthRatio = 2.1f;

    [Header("Blackjack Inactive Dim")]
    [SerializeField, Range(0f, 1f)] float m_InactiveDimMultiplier = 0.3f;

    [Header("Blackjack Action Button Animation")]
    [SerializeField] float m_ActionPanelSlideOffsetX = 800f;
    [SerializeField] float m_ActionPanelShowDuration = 0.4f;
    [Header("Blackjack Card Rotation")]
    [SerializeField] Vector3 m_BlackjackCardFaceUpRotation = Vector3.zero;      // 表向きの回転
    [SerializeField] Vector3 m_BlackjackCardFaceDownRotation = new Vector3(0f, 180f, 0f);  // 裏向きの回転
    [SerializeField] float m_BlackjackCardFlipDuration = 0.3f;  // カード反転アニメーション時間
    [SerializeField] float m_PlayerHandsXRot;

    // ブラックジャック用ランタイム管理変数
    List<GameObject> m_BlackjackPlayerCards;    // プレイヤーの手札（第1ハンド）
    List<GameObject> m_BlackjackDealerCards;    // ディーラーの手札
    int m_BlackjackPlayerBet;                   // プレイヤーのベット額
    bool m_BlackjackInsuranceTaken;             // インシュランスを取ったか
    int m_BlackjackInsuranceBet;                // インシュランスベット額
    bool m_BlackjackPlayerStood;                // プレイヤーがStandしたか
    bool m_BlackjackDealerHoleCardRevealed;     // ディーラーのホールカード公開済みか

    // Split用変数
    bool m_BlackjackSplitActive;                // Splitが行われたか
    List<GameObject> m_BlackjackSplitCards;     // Split後の第2ハンド
    int m_BlackjackSplitBet;                    // Split時の追加ベット額
    int m_BlackjackActiveHand;                  // 現在プレイ中のハンド（0: 第1, 1: 第2）
    #pragma warning disable CS0414
    bool m_BlackjackFirstHandStood;             // 第1ハンドがStandしたか
    bool m_BlackjackSecondHandStood;            // 第2ハンドがStandしたか
#pragma warning restore CS0414
    bool m_BlackjackSurrendered;                // Surrenderしたか

    // side-info TMP のオリジナル色キャッシュ（暗化復元用）
    Dictionary<TextMeshPro, Color> m_TmpOriginalColors = new Dictionary<TextMeshPro, Color>();


#if UNITY_EDITOR
    void OnValidate()
    {
        // 選択状態チェック - 非選択なら早期return
        if (!IsThisObjectOrDescendantSelected())
            return;

        if (m_BezierControlPoints == null || m_BezierControlPoints.Count < 2) return;
        foreach (var p in m_BezierControlPoints)
            if (p == null) return;

        BuildBezierControlPoints();

        // プレイヤースロット数に合わせて位置関連リストを同期
        SyncAllPlayerPositions();

        // NPCカメラのパラメータ調整（ランタイム・エディタ両対応）
        UpdateNPCCameraPositions();
    }

    [ContextMenu("Force Update OnValidate")]
    void ForceUpdateOnValidate()
    {
        if (m_BezierControlPoints == null || m_BezierControlPoints.Count < 2) return;
        foreach (var p in m_BezierControlPoints)
            if (p == null) return;

        BuildBezierControlPoints();
        SyncAllPlayerPositions();
        UpdateNPCCameraPositions();
    }

    bool IsThisObjectOrDescendantSelected()
    {
        var selectedObjects = UnityEditor.Selection.gameObjects;
        if (selectedObjects == null || selectedObjects.Length == 0)
            return false;

        foreach (var selected in selectedObjects)
        {
            // 選択されたオブジェクトがこのオブジェクトと同じか確認
            if (selected == this.gameObject)
                return true;

            // 選択されたオブジェクトの親階層を辿ってこのオブジェクトを探す
            Transform parent = selected.transform.parent;
            while (parent != null)
            {
                if (parent.gameObject == this.gameObject)
                    return true;
                parent = parent.parent;
            }
        }

        return false;
    }
#endif

    void Awake()
    {
        if (m_NetworkBridge == null)
            TryGetComponent(out m_NetworkBridge);
        if (m_NetworkBridge != null && m_NetworkBridge.Session != null)
            m_NetworkBridge.Session.OnNetworkRoundAborted += OnNetworkRoundAborted;
    }

    void Start()
    {
        StartAsync().Forget();
    }

    UniTaskVoid StartAsync()
    {
        BuildBezierControlPoints();
        PlaceCameraPositionsOnBezier();
        PlaceHandCards();
        return default;
    }

    async UniTask RegisterEndNextButton()
    {
        // ModelUICameraCtrl準備待機
        await UniTask.WaitUntil(() => CameraManager.Instance != null && CameraManager.Instance.ModelUICameraCtrl != null);
        var showDownUi = CameraManager.Instance.ModelUICameraCtrl.PlayCard.ShowDown;
        var sharedUi = CameraManager.Instance.ModelUICameraCtrl.PlayCard.SharedUI;

        // 次ゲームボタンのEventTrigger登録
        if (sharedUi.NextGamePanel != null && sharedUi.NextGamePanel != null)
        {
            var nextGameObj = sharedUi.NextGamePanel;
            if (!nextGameObj.TryGetComponent<EventTrigger>(out var trigger))
                trigger = nextGameObj.AddComponent<EventTrigger>();

            // 既存のPointerClickエントリをクリアしてから追加（重複防止）
            // インタラクトのたびに本メソッドが呼ばれるため、これが無いと
            // 「次へ」1クリックで PokerCtrl 等が多重起動し席割当が壊れる
            trigger.triggers.RemoveAll(e => e.eventID == EventTriggerType.PointerClick);

            EventTrigger.Entry entry = new EventTrigger.Entry();
            entry.eventID = EventTriggerType.PointerClick;
            entry.callback.AddListener(LocalCardAction(async (data) =>
            {
                UIcanvasCtrl resultUi = CameraManager.Instance.UICanvasCtrl;
                if (resultUi.ConsumeCasinoResultCommand() || m_ResultReplayStarting) return;
                m_ResultReplayStarting = true;
                resultUi.ClearCasinoRoundResult(this);
                // フェードアウト
                await UniTask.WaitUntil(() => !CameraManager.Instance.ModelUICameraCtrl.isClickAnimation);
                await CameraManager.Instance.ModelUICameraCtrl.HideEndNext();

                for (int i = 0; i < m_SpawnNPCs.Length; i++)
                {
                    Destroy(m_SpawnPlayerUIDisplays[i]);
                    Destroy(m_SpawnNPCs[i].gameObject);
                    Destroy(m_SpawnNPCRenderTextures[i]);
                }

                await CameraManager.Instance.ModelUICameraCtrl.HideGroup(showDownUi.ShowDownGroup);

                // 現在のゲームタイプに応じて再開
                if (m_PlayCardPhase == PlayCardType.Poker)
                    // ブラインド投入は、次の開始操作を受けてから行う。
                    await PokerCtrl();
                else if (m_PlayCardPhase == PlayCardType.Baccarat)
                    await BaccaratCtrl(true);
                else if (m_PlayCardPhase == PlayCardType.Blackjack)
                    await BlackjackCtrl(true);
            }));
            trigger.triggers.Add(entry);
        }

        // 終了ボタンのEventTrigger登録
        /*
        if (sharedUi.EndGamePanel != null && sharedUi.EndGamePanel != null)
        {
            var endGameObj = sharedUi.EndGamePanel;
            if (!endGameObj.TryGetComponent<EventTrigger>(out var trigger))
                trigger = endGameObj.AddComponent<EventTrigger>();

            EventTrigger.Entry entry = new EventTrigger.Entry();
            entry.eventID = EventTriggerType.PointerClick;
            entry.callback.AddListener(async (data) =>
            {
                if (CameraManager.Instance.UICanvasCtrl.ConsumeCasinoResultCommand()) return;
                await UniTask.WaitUntil(() => !CameraManager.Instance.ModelUICameraCtrl.isClickAnimation);
                EndButtonGuarded().Forget();
            });
            trigger.triggers.Add(entry);
        }
        */
        // 終了ボタンのEventTrigger登録
        if (sharedUi.EndGamePanel != null)
        {
            var endGameObj = sharedUi.EndGamePanel;
            if (!endGameObj.TryGetComponent<EventTrigger>(out var trigger))
                trigger = endGameObj.AddComponent<EventTrigger>();

            // 既存のPointerClickエントリをクリアしてから追加（重複防止）
            trigger.triggers.RemoveAll(e => e.eventID == EventTriggerType.PointerClick);

            EventTrigger.Entry entry = new EventTrigger.Entry();
            entry.eventID = EventTriggerType.PointerClick;
            entry.callback.AddListener(LocalCardAction(async (data) =>
            {
                if (CameraManager.Instance.UICanvasCtrl.ConsumeCasinoResultCommand()) return;
                await UniTask.WaitUntil(() => !CameraManager.Instance.ModelUICameraCtrl.isClickAnimation);
                EndButtonGuarded().Forget();
            }));
            trigger.triggers.Add(entry);
        }
    }

    /// <summary>
    /// EndButton は本体の途中に await を挟むため、そこで例外が飛ぶと寄り画用の絞りを戻す行まで
    /// 到達しない。本体を try で包むと再インデントが大きくなるので、呼び出し口で確実に戻す。
    /// 正常終了時は既に既定値へ戻っているので、二重に呼んでも何も起きない。
    /// </summary>
    async UniTask EndButtonGuarded(bool keepNetworkAuthority = false)
    {
        CameraManager.Instance?.UICanvasCtrl?.ClearCasinoRoundResult(this);
        try
        {
            await EndButton(keepNetworkAuthority);
        }
        finally
        {
            // 例外で抜けた場合はカメラの位置が定まらないので、飛ばさず補間で戻す。
            // finally 自身が投げて元の例外を潰さないよう、ここだけは参照を確認してから触る
            var cameraCtrl = CameraManager.Instance != null
                ? CameraManager.Instance.Casino_MainCameraCtrl
                : null;
            if (cameraCtrl != null)
                cameraCtrl.ClearFloatingAnimationOverride();
        }
    }

    async UniTask EndButton(bool keepNetworkAuthority = false)
    {
        m_LocalTableInteractionActive = false;
        m_BaccaratReadCts?.Cancel();
        StopPokerDisplayFocus();
        StopLocalPokerHandPresentation();
        Cursor.visible = false;
        Cursor.lockState = CursorLockMode.Locked;
        m_EscapeAction?.Disable();

        var firstUi = CameraManager.Instance.ModelUICameraCtrl.PlayCard.PlayingCard_FirstMenuGroup;
        var showDownUi = CameraManager.Instance.ModelUICameraCtrl.PlayCard.ShowDown;
        var porkerUi = CameraManager.Instance.ModelUICameraCtrl.PlayCard.PokerGroup;
        var baccaraUi = CameraManager.Instance.ModelUICameraCtrl.PlayCard.BaccaratGroup;
        var blackjackUi = CameraManager.Instance.ModelUICameraCtrl.PlayCard.BlackjackGroup;
        var sharedUi = CameraManager.Instance.ModelUICameraCtrl.PlayCard.SharedUI;

        // フェードアウト
        await CameraManager.Instance.ModelUICameraCtrl.HideEndNext();
        porkerUi.PokerParent.gameObject.SetActive(false);

        // ポーカー終了時はPokerPhaseBannerGroupを非表示にする
        if (m_PlayCardPhase == PlayCardType.Poker)
            CameraManager.Instance.UICanvasCtrl.HidePokerPhaseBanner();

        //Sequence uiFadeSq = DOTween.Sequence();

        // 現在のゲームタイプに応じてフロー変数をリセット
        //if (m_PlayCardPhase == PlayCardType.Poker)
            //m_PokerFlow = PokerFlow.None;
        //else if (m_PlayCardPhase == PlayCardType.Baccarat)
            //m_BaccaratFlow = BaccaratFlow.None;
        //else if (m_PlayCardPhase == PlayCardType.Blackjack)
            //m_BlackjackFlow = BlackjackFlow.None;

        //uiFadeSq.Join(showDownUi.isWinTMP.DOFade(0.0f, 0.2f));

        for (int i = 0; i < m_SpawnNPCs.Length; i++)
        {
            Destroy(m_SpawnPlayerUIDisplays[i]);
            Destroy(m_SpawnNPCs[i].gameObject);
            Destroy(m_SpawnNPCRenderTextures[i]);
        }
        m_SpawnPlayerUIDisplays = Array.Empty<GameObject>();
        m_SpawnNPCs = Array.Empty<Transform>();
        m_SpawnNPCRenderTextures = Array.Empty<RenderTexture>();

        // ディーラーNPCを破棄
        if (m_SpawnDealerNPC != null)
        {
            Destroy(m_SpawnDealerNPC.gameObject);
            m_SpawnDealerNPC = null;
        }

        // カードフェードアウトとブラックジャック背景フェードアウトを同時実行
        var cardFadeTask = (m_SpawnCards != null && m_SpawnCards.Length > 0)
            ? CardFadeOut()
            : UniTask.CompletedTask;
        var bgHideTask = (m_PlayCardPhase == PlayCardType.Blackjack)
            ? HideBlackjackCardBackgrounds()
            : UniTask.CompletedTask;
        await UniTask.WhenAll(cardFadeTask, bgHideTask);

        for (int i = 0; i < m_SpawnCards.Length; i++)
        {
            Destroy(m_SpawnCards[i]);
        }
        m_SpawnCards = Array.Empty<GameObject>();

        // ブラックジャック時はバンカー背景をフェードアウト
        if (m_PlayCardPhase == PlayCardType.Blackjack)
        {
            await HideBankerBackGroundAsync();
        }

        Debug.Log($"SaveFov={m_SaveCameraFov}, CurrentFov={CameraManager.Instance.FOVFitter.fieldOfViewDegree}");

        // 元のカメラ位置・FOV・Yaw/Pitch を瞬間復帰する（ShowChips / ShowDown 非表示はこれと並行）
        await UniTask.WhenAll(
            CameraManager.Instance.UICanvasCtrl.PlayGameTransitionAsync(() =>
            {
                CameraManager.Instance.FOVFitter.fieldOfViewDegree = m_SaveCameraFov;
                CameraManager.Instance.FOVFitter.ApplyImmediately();
                CameraManager.Instance.Casino_MainCameraCtrl.transform.position = m_SaveCameraPos;
                CameraManager.Instance.Casino_MainCameraCtrl.SnapToYawPitch(m_SaveCameraYaw, m_SaveCameraPitch);

                // PlayGameTransitionAsync はコールバック内の例外を握り潰す実装なので、
                // カメラの復帰を先に済ませ、揺れは末尾に置く。
                // 先に揺れを戻すと、カメラ復帰が失敗したときに寄り画へ取り残されて卓から出られない。
                // 揺れをここで取りこぼしても EndButtonGuarded の finally が戻す
                ApplySeatedCameraFloating(false, immediate: true);
            }),
            CameraManager.Instance.ModelUICameraCtrl.ShowChips(1, true),
            CameraManager.Instance.ModelUICameraCtrl.HideGroup(showDownUi.ShowDownGroup)
            );
        m_HasSeated = false;
        //showDownUi.ShowDownParent.gameObject.SetActive(false);
        firstUi.FirstMenuGroup.gameObject.SetActive(false);
        baccaraUi.BaccaratParent.gameObject.SetActive(false);
        blackjackUi.BlackjackParent.gameObject.SetActive(false);
        sharedUi.InputNumParent.gameObject.SetActive(false);

        for (int i = 0; i < m_FirstInteractionColliders.Length; i++)
        {
            m_FirstInteractionColliders[i].enabled = true;
        }
        CameraManager.Instance.Casino_MainCameraCtrl.EnableCameraControl();
        CameraManager.Instance.Casino_MainCameraCtrl.InteractionFixedCamera = false;
        CameraManager.Instance.UICanvasCtrl.IsCasinoPlaying = false;           // 追加
        CameraManager.Instance.Casino_MainCameraCtrl.DisableCameraAction.Enable(); // 追加

        if (m_NetworkBridge != null && m_NetworkBridge.IsNetworkTable)
        {
            m_NetworkBridge.LeaveSeat();
            if (m_NetworkBridge.RunsLocalAuthority && !keepNetworkAuthority &&
                m_NetworkBridge.Session.RoundInProgress)
            {
                m_NetworkBridge.Session.ServerEndRound();
                m_NetworkBridge.ServerClearGameSelection();
            }
        }

        if (!keepNetworkAuthority)
            m_NetworkAuthorityOnly = false;
        ClearLocalCardInputHandlers();
        StopTextInputCapture();
        m_LocalCardFlowCts?.Cancel();
        Debug.Log("ゲーム終了");
    }

    void Update()
    {
        HandlePokerPhaseDescriptionShortcutInput();
    }

    public void InteractObject() => InteractObjectAsync().Forget();

    async UniTask InteractObjectAsync()
    {
        CameraManager.Instance.Casino_MainCameraCtrl.DisableCameraAction.Disable();
        if (m_CharaSO != null && m_CharaSO.StarChip <= 0)
        {
            Debug.LogWarning("チップが0のためゲームに参加できません");
            return;
        }

        if (m_NetworkBridge != null && m_NetworkBridge.IsNetworkTable &&
            m_NetworkBridge.LocalSeatIndex < 0)
        {
            SpaceCasino.Network.TableSeatClaimResult claim =
                await m_NetworkBridge.TryClaimSeatAsync(destroyCancellationToken);
            if (claim != SpaceCasino.Network.TableSeatClaimResult.Seated)
                {
                    Debug.Log($"ネットワーク卓に着席できませんでした（理由={claim}）");
                    CameraManager.Instance.Casino_MainCameraCtrl.DisableCameraAction.Enable();
                    CameraManager.Instance?.UICanvasCtrl?.ShowTableSeatClaimFailedNotice(claim);
                    return;
                }
        }

        BeginLocalCardFlow();
        m_LocalTableInteractionActive = true;
        if (m_NetworkBridge == null || !m_NetworkBridge.IsNetworkTable)
            RegisterEndNextButton().Forget();

        CameraManager.Instance.Casino_MainCameraCtrl.DisableCameraControl(true);
        for (int i = 0; i < m_FirstInteractionColliders.Length; i++)
        {
            m_FirstInteractionColliders[i].enabled = false;
        }
        m_SaveCameraFov = CameraManager.Instance.FOVFitter.fieldOfViewDegree;
        m_SaveCameraPos = CameraManager.Instance.Casino_MainCameraCtrl.transform.position;
        m_SaveCameraRot = CameraManager.Instance.Casino_MainCameraCtrl.transform.rotation;
        (m_SaveCameraYaw, m_SaveCameraPitch) = CameraManager.Instance.Casino_MainCameraCtrl.GetYawPitch();

        if (m_EscapeAction == null)
        {
            m_EscapeAction = new InputAction("Cancel", InputActionType.Button);
            m_EscapeAction.AddBinding("<Keyboard>/escape");
            m_EscapeAction.AddBinding("<Gamepad>/buttonEast");
            m_EscapeAction.AddBinding("<Gamepad>/start");
            m_EscapeAction.AddBinding("<Joystick>/button2");
            m_EscapeAction.AddBinding("*/{Cancel}");
            m_EscapeAction.AddBinding("*/{Back}");
            m_EscapeAction.canceled += OnEscapePressed;
        }

        CameraManager.Instance.UICanvasCtrl.IsCasinoPlaying = true;
        CameraManager.Instance.UICanvasCtrl.BindGameCardHandPresentation(
            m_BankerBackGroundGroup, m_CardBackGroundGroup, m_SecondCardBackGroundGroup);

        // ネットワーク卓: 待機ロビーを表示し、オーナーの「今すぐ開始」（GameStarted）を待つ。
        // ソロは従来どおりロビーを出さず即ルール選択へ進む。
        if (m_NetworkBridge != null && m_NetworkBridge.IsNetworkTable)
        {
            var ct = TutorialCardToken;

            // ロビー待機と、そのあとの「卓オーナーのゲーム選択待ち」はどちらも
            // 相手の操作次第でいくらでも延びる。ESCとキャンセルパネルの両方を出しておかないと、
            // カメラも操作も止まったまま卓から出られなくなる（＝画面が固まったように見える）。
            m_EscapeAction.Enable();
            m_TableLobbyCts?.Cancel();
            m_TableLobbyCts?.Dispose();
            m_TableLobbyCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var lobbyToken = m_TableLobbyCts.Token;

            bool isOwner;
            try
            {
                // 連戦などで既に開始済みならロビーを出さない（1フレームだけ出て消えるのを防ぐ）
                if (!m_NetworkBridge.Session.GameStarted)
                {
                    CameraManager.Instance.UICanvasCtrl.ShowTableLobby(m_NetworkBridge.Session);
                    await UniTask.WaitUntil(() => m_NetworkBridge.Session.GameStarted,
                        cancellationToken: lobbyToken);
                    CameraManager.Instance.UICanvasCtrl.HideTableLobby();
                }

                isOwner = m_NetworkBridge.Session.IsLocalSeatOwner;
                if (!isOwner)
                {
                    // 非オーナーはこの先の「ゲーム選択待ち」に脱出口が無いので、
                    // ロビーを閉じた後にキャンセルパネルを出す。
                    // ロビー表示中に出さないのは、ロビーが全画面でレイキャストを取るため
                    // （ロビー表示中の脱出はESC／パッドBと、ロビー自身のボタンが担当する）。
                    // オーナー側は直後の SelectPlayingCardRule が自前で出すのでここでは出さない
                    // （二重に出すと一度 alpha 0 へ落ちて瞬きする）。
                    await CameraManager.Instance.UICanvasCtrl.ShowCancelPanel(m_ReleaseEvent);

                    // 非オーナー: 卓オーナーのゲーム選択を待って参加する。
                    // オーナーが選ばずに抜ける可能性があるので、ここもESCで抜けられる状態を保つ
                    await WaitForNetworkGameSelectionAsync(lobbyToken);
                }
            }
            catch (OperationCanceledException)
            {
                // ESC・キャンセルパネルでの離席（ReleaseObjectAsync）が後始末を済ませている。
                // ただしロビーは自分で閉じる。全画面パネルが残るとカジノ惑星のクリックが全部死ぬ
                CameraManager.Instance?.UICanvasCtrl?.HideTableLobby();
                return;
            }

            if (isOwner)
            {
                // オーナー: ゲーム選択UIへ（Next確定で即ラウンド開始）
                await SelectPlayingCardRule();
            }
        }
        else
        {
            // ソロ: 従来どおり
            await SelectPlayingCardRule();
        }
    }

    /// <summary>
    /// 着席中の寄り画かどうかに応じてカメラの上下の揺れを切り替える。
    /// 着席・離席の分岐が複数あるため、m_HasSeated を立てる／降ろす経路には必ずこれを対応させること
    /// （EndButtonGuarded の finally だけは最後の砦なので、m_HasSeated に触れず直接 Clear する）。
    /// <paramref name="immediate"/> は、カメラがカットで飛ぶ瞬間に呼ぶときだけ true にする。
    /// カットが起きない経路で true にすると、揺れの差分がそのまま段差として見えてしまう。
    /// </summary>
    void ApplySeatedCameraFloating(bool seated, bool immediate)
    {
        var cameraCtrl = CameraManager.Instance.Casino_MainCameraCtrl;
        if (seated)
            cameraCtrl.SetFloatingAnimationOverride(
                m_CameraFloatScale, m_CameraFloatCenterOffset, immediate);
        else
            cameraCtrl.ClearFloatingAnimationOverride(immediate);
    }

    public void ReleaseObject() => ReleaseObjectAsync().Forget();

    async UniTask ReleaseObjectAsync()
    {
        m_LocalTableInteractionActive = false;
        ClearLocalCardInputHandlers();
        m_BaccaratReadCts?.Cancel();
        CameraManager.Instance?.UICanvasCtrl?.ClearCasinoRoundResult(this);
        StopPokerDisplayFocus();
        StopLocalPokerHandPresentation(true);
        CancelTutorialCards();
        StopTextInputCapture();
        var cardUi = CameraManager.Instance.ModelUICameraCtrl.PlayCard;
        // 途中で離席したときも、次の卓に操作パネルを残さない。
        cardUi.SharedUI.InputNumParent.gameObject.SetActive(false);
        cardUi.PokerGroup.PokerParent.gameObject.SetActive(false);
        cardUi.BaccaratGroup.BaccaratParent.gameObject.SetActive(false);
        cardUi.BlackjackGroup.BlackjackParent.gameObject.SetActive(false);
        // どのカードゲームの離席でも、次の卓へリザルトとフェーズ案内を持ち越さない。
        CameraManager.Instance.UICanvasCtrl.HidePokerPhaseBanner();
        var showDown = cardUi.ShowDown;
        if (showDown.isWinTMP != null) showDown.isWinTMP.text = string.Empty;
        // 待機ロビーで止まっている場合はその待ちを解いて閉じる（開始待ちのまま残さない）
        m_TableLobbyCts?.Cancel();
        CameraManager.Instance?.UICanvasCtrl?.HideTableLobby();
        if (m_NetworkBridge != null && m_NetworkBridge.IsNetworkTable &&
            m_NetworkBridge.LocalSeatIndex >= 0)
            m_NetworkBridge.LeaveSeat();
        CameraManager.Instance.UICanvasCtrl.IsCasinoPlaying = false;
        Cursor.visible = false;
        Cursor.lockState = CursorLockMode.Locked;
        m_EscapeAction?.Disable();

        // 着席済みのときのみカメラを元へ戻す（着席前の離脱はカメラ未移動のため復帰不要）
        bool wasSeated = m_HasSeated;
        m_HasSeated = false;
        // 着席済みならこの直後の PlayGameTransitionAsync が同じフレームでカメラを元へ飛ばすので即時。
        // 着席前の離脱ではカットが起きないため補間で戻す（即時だと揺れの差分が段差として見える）
        ApplySeatedCameraFloating(false, immediate: wasSeated);
        await UniTask.WhenAll(
            wasSeated
                ? CameraManager.Instance.UICanvasCtrl.PlayGameTransitionAsync(() =>
                  {
                      CameraManager.Instance.FOVFitter.fieldOfViewDegree = m_SaveCameraFov;
                      CameraManager.Instance.FOVFitter.ApplyImmediately();
                      CameraManager.Instance.Casino_MainCameraCtrl.transform.position = m_SaveCameraPos;
                      CameraManager.Instance.Casino_MainCameraCtrl.SnapToYawPitch(m_SaveCameraYaw, m_SaveCameraPitch);
                  })
                : UniTask.CompletedTask,
            CameraManager.Instance.ModelUICameraCtrl.HideRule(),
            CameraManager.Instance.ModelUICameraCtrl.HideEndNext(),
            CameraManager.Instance.ModelUICameraCtrl.HideFirstPanel(),
            CameraManager.Instance.ModelUICameraCtrl.HideGroup(showDown.ShowDownGroup),
            CameraManager.Instance.UICanvasCtrl.HideCancelPanel()
            );

        m_CommunityCardRenderCamera.gameObject.SetActive(false);
        for (int i = 0; i < m_FirstInteractionColliders.Length; i++)
        {
            m_FirstInteractionColliders[i].enabled = true;
        }
        var cameraCtrl = CameraManager.Instance.Casino_MainCameraCtrl;
        if (cameraCtrl != null)
        {
            cameraCtrl.EnableCameraControl();
            cameraCtrl.InteractionFixedCamera = false;
            // 切断で先に卓のカメラが無効になると、入力アクションは破棄される。
            cameraCtrl.DisableCameraAction?.Enable();
        }
    }

    /// <summary>後続着席者が卓オーナーのゲーム選択を受信し、該当フローへ直行する。</summary>
    async UniTask WaitForNetworkGameSelectionAsync(CancellationToken token)
    {
        await UniTask.WaitUntil(
            () => m_NetworkBridge.SelectedGameType != PlayCardType.FirstMenu || m_NetworkBridge.Session.IsLocalSeatOwner,
            cancellationToken: token);
        if (m_NetworkBridge.SelectedGameType == PlayCardType.FirstMenu && m_NetworkBridge.Session.IsLocalSeatOwner)
        {
            await SelectPlayingCardRule();
            return;
        }

        long[] selection;
        do
        {
            selection = await m_NetworkBridge.ConsumeGameSelectAsync(token);
        }
        while (selection.Length < 1 ||
               (PlayCardType)selection[0] != m_NetworkBridge.SelectedGameType);

        if (selection.Length < 1)
            return;

        m_PlayCardPhase = (PlayCardType)selection[0];
        if (m_PlayCardPhase == PlayCardType.Blackjack ||
            !DemoBuild.IsPlayCardGameUnlocked(m_PlayCardPhase))
        {
            Debug.Log(m_PlayCardPhase == PlayCardType.Blackjack
                ? "ブラックジャックは1プレイヤー専用のため着席を解除します"
                : "体験版で未解放のゲームが選択されたため着席を解除します");
            m_NetworkBridge.LeaveSeat();
            await ReleaseObjectAsync();
            return;
        }

        await UniTask.WaitUntil(() => m_NetworkBridge.Session.RoundInProgress,
            cancellationToken: token);

        // ここから実ラウンド。待ち時間用の脱出口（ESC・キャンセルパネル）は閉じ、
        // 以降の入力受付は各ゲームのフローへ渡す（オーナー側の SelectPlayingCardRule と同じ状態）
        ExitTableWaitingUi();

        if (m_PlayCardPhase == PlayCardType.Poker)
            await PokerCtrl(true);
        else if (m_PlayCardPhase == PlayCardType.Baccarat)
            await BaccaratCtrl(true);
    }

    /// <summary>ロビー・ゲーム選択待ちのあいだだけ出していた脱出口を閉じる。</summary>
    void ExitTableWaitingUi()
    {
        m_EscapeAction?.Disable();
        CameraManager.Instance?.UICanvasCtrl?.HideCancelPanel().Forget();
    }

    /// <summary>卓オーナーのゲーム選択を配信し、シーティング窓後のラウンド開始を待つ。</summary>
    async UniTask StartSelectedNetworkGameAsync(PlayCardType gameType, int npcCount, CancellationToken token)
    {
        if (m_NetworkBridge == null || !m_NetworkBridge.IsNetworkTable)
            return;

        m_NetworkBridge.SubmitGameSelect(gameType, npcCount);
        long[] confirmed;
        do
        {
            confirmed = await m_NetworkBridge.ConsumeGameSelectAsync(token);
        }
        while (confirmed.Length < 2 ||
               (PlayCardType)confirmed[0] != gameType ||
               (int)confirmed[1] != npcCount);

        if (confirmed.Length > 0)
            m_PlayCardPhase = (PlayCardType)confirmed[0];

        await UniTask.WaitUntil(() => m_NetworkBridge.Session.RoundInProgress,
            cancellationToken: token);
    }

    void OnDisable()
    {
        StopPokerDisplayFocus();
        StopLocalPokerHandPresentation(true);
        StopTextInputCapture();
    }

    void OnDestroy()
    {
        m_LocalCardFlowCts?.Cancel();
        StopPokerDisplayFocus();
        StopLocalPokerHandPresentation(true);
        CancelTutorialCards();
        m_LocalCardFlowCts?.Dispose();
        m_LocalCardFlowCts = null;
        if (m_NetworkBridge != null && m_NetworkBridge.Session != null)
            m_NetworkBridge.Session.OnNetworkRoundAborted -= OnNetworkRoundAborted;

        StopTextInputCapture();
        // 有効なまま破棄されると、InputAction が生き残って破棄済みの自分を叩き続ける。
        // ここでは Dispose も null 代入もしない（破棄後に走る継続がこのフィールドを
        // null チェック無しで触る箇所が複数あり、それらを例外にしないため）
        if (m_EscapeAction != null)
        {
            m_EscapeAction.canceled -= OnEscapePressed;
            m_EscapeAction.Disable();
        }
        m_TableLobbyCts?.Cancel();
        m_TableLobbyCts?.Dispose();
        m_TableLobbyCts = null;
        m_BaccaratReadCts?.Cancel();
        m_PokerPhaseDescriptionTooltipCts?.Cancel();
        m_PokerPhaseDescriptionTooltipCts?.Dispose();
        m_PokerPhaseDescriptionTooltipCts = null;
    }

    void OnNetworkRoundAborted()
    {
        if (!m_LocalTableInteractionActive) return;
        Debug.Log("セッション終了によりプレイカードのネットワークラウンドを中断");
        ReleaseObject();
    }

    async UniTask SelectPlayingCardRule()
    {
        var uiGroup = CameraManager.Instance.ModelUICameraCtrl.PlayCard.PlayingCard_FirstMenuGroup;
        /*
        AllMaterialSetTransparent(uiGroup.PorkerPanelSet.MeshR.materials, 0.0f);
        uiGroup.PorkerPanelSet.TMP.color =
            new Color(uiGroup.PorkerPanelSet.TMP.color.r, uiGroup.PorkerPanelSet.TMP.color.g, uiGroup.PorkerPanelSet.TMP.color.b, 0);
        AllMaterialSetTransparent(uiGroup.BaccaratPanelSet.MeshR.materials, 0.0f);
        uiGroup.BaccaratPanelSet.TMP.color =
            new Color(uiGroup.BaccaratPanelSet.TMP.color.r, uiGroup.BaccaratPanelSet.TMP.color.g, uiGroup.BaccaratPanelSet.TMP.color.b, 0);
        AllMaterialSetTransparent(uiGroup.BlackjackPanelSet.MeshR.materials, 0.0f);
        uiGroup.BlackjackPanelSet.TMP.color =
            new Color(uiGroup.BlackjackPanelSet.TMP.color.r, uiGroup.BlackjackPanelSet.TMP.color.g, uiGroup.BlackjackPanelSet.TMP.color.b, 0);
        uiGroup.FirstMenuParent.gameObject.SetActive(true);
        */
        //CameraManager.Instance.ModelUICameraCtrl.PlayCard.SharedUI.SharedUIParent.gameObject.SetActive(true);

        //Sequence seq = DOTween.Sequence();
        /*
        for (int i = 0; i < 4; i++)
        {
            if (i % 2 == 0)
            {
                if (uiGroup.PorkerPanelSet.MeshR != null)
                    seq.Join(uiGroup.PorkerPanelSet.MeshR.materials[i].DOFade(1.0f, 0.2f));
                if (uiGroup.BaccaratPanelSet.MeshR != null) 
                    seq.Join(uiGroup.BaccaratPanelSet.MeshR.materials[i].DOFade(1.0f, 0.2f));
                if (uiGroup.BlackjackPanelSet.MeshR != null) 
                    seq.Join(uiGroup.BlackjackPanelSet.MeshR.materials[i].DOFade(1.0f, 0.2f));
            }
            else
            {
                if (uiGroup.PorkerPanelSet.MeshR != null)
                    seq.Join(uiGroup.PorkerPanelSet.MeshR.materials[i].DOFade(0.97f, 0.2f));
                if (uiGroup.BaccaratPanelSet.MeshR != null)
                    seq.Join(uiGroup.BaccaratPanelSet.MeshR.materials[i].DOFade(0.97f, 0.2f));
                if (uiGroup.BlackjackPanelSet.MeshR != null) 
                    seq.Join(uiGroup.BlackjackPanelSet.MeshR.materials[i].DOFade(0.97f, 0.2f));
            }
        }

        if (uiGroup.PorkerPanelSet.TMP != null)
            seq.Join(uiGroup.PorkerPanelSet.TMP.DOFade(1.0f, 0.2f));
        if (uiGroup.BaccaratPanelSet.TMP != null)
            seq.Join(uiGroup.BaccaratPanelSet.TMP.DOFade(1.0f, 0.2f));
        if (uiGroup.BlackjackPanelSet.TMP != null) 
            seq.Join(uiGroup.BlackjackPanelSet.TMP.DOFade(1.0f, 0.2f));
        */

        await UniTask.WhenAll(
            CameraManager.Instance.ModelUICameraCtrl.ShowFirstPanel(),
            CameraManager.Instance.UICanvasCtrl.ShowCancelPanel(m_ReleaseEvent)
            );

        m_EscapeAction.Enable();

        // 体験版：ロック中のゲームパネルを減光する
        // （ShowFirstPanel の表示アニメ完了後に上書きするため、この位置＝await の後で行う）
        bool pokerUnlocked = DemoBuild.IsPlayCardGameUnlocked(PlayCardType.Poker);
        bool baccaratUnlocked = DemoBuild.IsPlayCardGameUnlocked(PlayCardType.Baccarat);
        if (!pokerUnlocked)
            FadeLockedGamePanel(uiGroup.PorkerPanelSet);
        if (!baccaratUnlocked)
            FadeLockedGamePanel(uiGroup.BaccaratPanelSet);

        // ボタンを押すまで待機
        if (pokerUnlocked)
        {
            RegisterButtonAction(uiGroup.PorkerPanelSet.gameObject, EventTriggerType.PointerClick, async (data) =>
            {
                m_EscapeAction.Disable();
                ClearButtonAction(uiGroup.PorkerPanelSet.gameObject);
                ClearButtonAction(uiGroup.BaccaratPanelSet.gameObject);
                ClearButtonAction(uiGroup.BlackjackPanelSet.gameObject);

                await UniTask.WaitUntil(() => !CameraManager.Instance.ModelUICameraCtrl.isClickAnimation);
                await UniTask.WhenAll(
                    CameraManager.Instance.ModelUICameraCtrl.HideFirstPanel(),
                    CameraManager.Instance.UICanvasCtrl.HideCancelPanel()
                    );

                m_PlayCardPhase = PlayCardType.Poker;
                _ = PokerCtrl();
            });
        }
        else
        {
            // 体験版ロック：ゲームは開始せず通知のみ（多重登録防止のため一度クリアしてから登録）
            ClearButtonAction(uiGroup.PorkerPanelSet.gameObject);
            RegisterButtonAction(uiGroup.PorkerPanelSet.gameObject, EventTriggerType.PointerClick, (data) =>
            {
                AudioManager.Instance?.PlaySE(SeType.Cancel);
                CameraManager.Instance.UICanvasCtrl.ShowDemoLockedGameNotice();
            });
        }

        if (baccaratUnlocked)
        {
            RegisterButtonAction(uiGroup.BaccaratPanelSet.gameObject, EventTriggerType.PointerClick, async (data) =>
            {
                m_EscapeAction.Disable();
                ClearButtonAction(uiGroup.PorkerPanelSet.gameObject);
                ClearButtonAction(uiGroup.BaccaratPanelSet.gameObject);
                ClearButtonAction(uiGroup.BlackjackPanelSet.gameObject);

                await UniTask.WaitUntil(() => !CameraManager.Instance.ModelUICameraCtrl.isClickAnimation);
                await UniTask.WhenAll(
                    CameraManager.Instance.ModelUICameraCtrl.HideFirstPanel(),
                    CameraManager.Instance.UICanvasCtrl.HideCancelPanel()
                    );

                m_PlayCardPhase = PlayCardType.Baccarat;
                _ = BaccaratCtrl();
            });
        }
        else
        {
            // 体験版ロック：ゲームは開始せず通知のみ（多重登録防止のため一度クリアしてから登録）
            ClearButtonAction(uiGroup.BaccaratPanelSet.gameObject);
            RegisterButtonAction(uiGroup.BaccaratPanelSet.gameObject, EventTriggerType.PointerClick, (data) =>
            {
                AudioManager.Instance?.PlaySE(SeType.Cancel);
                CameraManager.Instance.UICanvasCtrl.ShowDemoLockedGameNotice();
            });
        }

        RegisterButtonAction(uiGroup.BlackjackPanelSet.gameObject, EventTriggerType.PointerClick, async (data) =>
        {
            m_EscapeAction.Disable();
            ClearButtonAction(uiGroup.PorkerPanelSet.gameObject);
            ClearButtonAction(uiGroup.BaccaratPanelSet.gameObject);
            ClearButtonAction(uiGroup.BlackjackPanelSet.gameObject);

            await UniTask.WaitUntil(() => !CameraManager.Instance.ModelUICameraCtrl.isClickAnimation);
            await UniTask.WhenAll(
                CameraManager.Instance.ModelUICameraCtrl.HideFirstPanel(),
                CameraManager.Instance.UICanvasCtrl.HideCancelPanel()
                );

            m_PlayCardPhase = PlayCardType.Blackjack;
            _ = BlackjackCtrl();
        });
    }

    /// <summary>
    /// 体験版でロックされているゲームパネルを減光する
    /// </summary>
    void FadeLockedGamePanel(GameObject panel)
    {
        if (panel == null) return;

        foreach (var renderer in panel.GetComponentsInChildren<Renderer>(true))
        {
            if (renderer.TryGetComponent<TMP_Text>(out _))
                continue;

            foreach (var mat in renderer.materials)
                mat.DOFade(0.35f, 0.15f);
        }

        foreach (var text in panel.GetComponentsInChildren<TMP_Text>(true))
            text.DOFade(0.4f, 0.15f);
    }

    void RegisterButtonAction(GameObject targetObj, EventTriggerType eventType, UnityAction<BaseEventData> action)
    {
        if (targetObj == null) return;
        if (!targetObj.TryGetComponent<EventTrigger>(out EventTrigger trigger))
        {
            trigger = targetObj.AddComponent<EventTrigger>();
        }

        EventTrigger.Entry entry = trigger.triggers.Find(e => e.eventID == eventType);

        if (entry == null)
        {
            entry = new EventTrigger.Entry();
            entry.eventID = eventType;
            trigger.triggers.Add(entry);
        }

        entry.callback.AddListener(action);
    }

    void ClearButtonAction(GameObject targetObj, EventTriggerType? eventType = null, UnityAction<BaseEventData> action = null)
    {
        if (targetObj == null) return;
        if (targetObj.TryGetComponent<EventTrigger>(out EventTrigger trigger))
        {
            if (eventType.HasValue && action != null)
            {
                EventTrigger.Entry entry = trigger.triggers.Find(e => e.eventID == eventType.Value);
                entry?.callback.RemoveListener(action); // ?. に変更
            }
            if (!eventType.HasValue && action != null)
            {
                EventTrigger.Entry entry = trigger.triggers.Find(e => e.eventID == EventTriggerType.PointerClick);
                entry?.callback.RemoveListener(action); // ?. に変更
            }
            if (eventType.HasValue && action == null)
            {
                EventTrigger.Entry entry = trigger.triggers.Find(e => e.eventID == eventType.Value);
                entry?.callback.RemoveAllListeners(); // ?. に変更
            }
            if (!eventType.HasValue && action == null)
            {
                EventTrigger.Entry entry = trigger.triggers.Find(e => e.eventID == EventTriggerType.PointerClick);
                entry?.callback.RemoveAllListeners(); // ?. に変更
            }
        }
    }

    async UniTask CardFadeOut()
    {
        GameObject[] activeObjects = m_SpawnCards.Where(go => go.activeInHierarchy).ToArray();
        Sequence seq = DOTween.Sequence();

        for (int i = 0; i < activeObjects.Length; i++)
        {
            if (activeObjects[i].TryGetComponent<MeshRenderer>(out var card))
            {
                Tween tw = DOTween.To(() => card.material.GetFloat("_Alpha"),
                    x => card.material.SetFloat("_Alpha", x),
                    0.0f, 0.25f);
                if (!activeObjects[i].transform.GetChild(0).TryGetComponent<MeshRenderer>(out MeshRenderer childMeshR))
                    continue;
                Tween childTw = DOTween.To(() => childMeshR.material.GetFloat("_Alpha"),
                    x => childMeshR.material.SetFloat("_Alpha", x),
                    0.0f, 0.25f);
                _ = seq.Join(tw);
                _ = seq.Join(childTw);
            }
        }

        await seq.AsyncWaitForCompletion().AsUniTask();
    }

    void OnEscapePressed(InputAction.CallbackContext context)
    {
        if (ShouldIgnoreEscapeForPokerBetShortcut(context))
            return;

        m_ReleaseEvent?.Invoke();
    }

    bool ShouldIgnoreEscapeForPokerBetShortcut(InputAction.CallbackContext context)
    {
        if (!IsButtonEastInput(context.control))
            return false;

        var poker = CameraManager.Instance?.ModelUICameraCtrl?.PlayCard?.PokerGroup;
        if (poker == null || !IsPokerActionPanelAvailable(poker.BetPanel))
            return false;

        var shared = CameraManager.Instance?.ModelUICameraCtrl?.PlayCard?.SharedUI;
        return shared == null ||
               shared.InputNumGroup == null ||
               !shared.InputNumGroup.gameObject.activeInHierarchy ||
               shared.InputNumGroup.Alpha <= 0.01f;
    }

    bool IsButtonEastInput(InputControl control)
    {
        if (control == null)
            return false;

        string path = control.path;
        string displayName = control.displayName;
        string shortName = control.shortDisplayName;
        return ContainsIgnoreCase(path, "buttonEast") ||
               ContainsIgnoreCase(path, "button2") ||
               ContainsIgnoreCase(displayName, "B") ||
               ContainsIgnoreCase(displayName, "Circle") ||
               ContainsIgnoreCase(shortName, "B") ||
               ContainsIgnoreCase(shortName, "Circle");
    }

    bool ContainsIgnoreCase(string value, string pattern)
    {
        return !string.IsNullOrEmpty(value) &&
               !string.IsNullOrEmpty(pattern) &&
               value.IndexOf(pattern, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    #region ポーカー
    public enum BettingAction { Fold, Check, Bet, Call, Raise }

    /// <summary>
    /// バカラ専用：BetConfirmButton選択時のフェードアウト処理
    /// </summary>
    async UniTaskVoid FadeOutBaccaratBettingAreaAsync(ModelUICameraCtrl.PlayCardUI ui, ModelUICameraCtrl.PlayCardUI.Baccarat baccaratUI)
    {
        //float fadeDuration = 0.2f;
        //Sequence fadeoutSeq = DOTween.Sequence();

        // ベッティングエリア5つをフェードアウト
        await CameraManager.Instance.ModelUICameraCtrl.HideGroup(ui.BaccaratGroup.BettingAreaParentGroup);

        /*
        for (int i = 0; i < ui.BaccaratGroup.BettingPlayerSet.MeshR.materials.Length; i++)
        {
            fadeoutSeq.Join(ui.BaccaratGroup.BettingTieSet.MeshR.materials[i].DOFade(0.0f, fadeDuration));
            fadeoutSeq.Join(ui.BaccaratGroup.BettingBankerSet.MeshR.materials[i].DOFade(0.0f, fadeDuration));
            fadeoutSeq.Join(ui.BaccaratGroup.BettingPlayerSet.MeshR.materials[i].DOFade(0.0f, fadeDuration));
            fadeoutSeq.Join(ui.BaccaratGroup.PlayerPairSet.MeshR.materials[i].DOFade(0.0f, fadeDuration));
            fadeoutSeq.Join(ui.BaccaratGroup.BakerPairSet.MeshR.materials[i].DOFade(0.0f, fadeDuration));
        }

        fadeoutSeq.Join(ui.BaccaratGroup.BettingTieSet.TMP.DOFade(0.0f, fadeDuration));
        fadeoutSeq.Join(ui.BaccaratGroup.BettingBankerSet.TMP.DOFade(0.0f, fadeDuration));
        fadeoutSeq.Join(ui.BaccaratGroup.BettingPlayerSet.TMP.DOFade(0.0f, fadeDuration));
        fadeoutSeq.Join(ui.BaccaratGroup.PlayerPairSet.TMP.DOFade(0.0f, fadeDuration));
        fadeoutSeq.Join(ui.BaccaratGroup.BakerPairSet.TMP.DOFade(0.0f, fadeDuration));

        // BetConfirmButtonを全マテリアルフェードアウト（materials[0]とmaterials[1]両方）
        if (baccaratUI.BetConfirmButton != null && baccaratUI.BetConfirmButton.MeshR != null)
        {
            for (int i = 0; i < baccaratUI.BetConfirmButton.MeshR.materials.Length; i++)
            {
                fadeoutSeq.Join(baccaratUI.BetConfirmButton.MeshR.materials[i].DOFade(0.0f, fadeDuration));
            }
            if (baccaratUI.BetConfirmButton.TMP != null)
                fadeoutSeq.Join(baccaratUI.BetConfirmButton.TMP.DOFade(0.0f, fadeDuration));
        }

        // 表示中のオーバーレイをフェードアウト
        if (baccaratUI.PlayerOverlay != null && baccaratUI.PlayerOverlay.MeshR.gameObject.activeSelf)
        {
            for (int i = 0; i < baccaratUI.PlayerOverlay.MeshR.materials.Length; i++)
            {
                fadeoutSeq.Join(baccaratUI.PlayerOverlay.MeshR.materials[i].DOFade(0.0f, fadeDuration));
            }
            if (baccaratUI.PlayerOverlay.TMP != null)
                fadeoutSeq.Join(baccaratUI.PlayerOverlay.TMP.DOFade(0.0f, fadeDuration));
        }

        if (baccaratUI.BankerOverlay != null && baccaratUI.BankerOverlay.MeshR.gameObject.activeSelf)
        {
            for (int i = 0; i < baccaratUI.BankerOverlay.MeshR.materials.Length; i++)
            {
                fadeoutSeq.Join(baccaratUI.BankerOverlay.MeshR.materials[i].DOFade(0.0f, fadeDuration));
            }
            if (baccaratUI.BankerOverlay.TMP != null)
                fadeoutSeq.Join(baccaratUI.BankerOverlay.TMP.DOFade(0.0f, fadeDuration));
        }

        if (baccaratUI.TieOverlay != null && baccaratUI.TieOverlay.MeshR.gameObject.activeSelf)
        {
            for (int i = 0; i < baccaratUI.TieOverlay.MeshR.materials.Length; i++)
            {
                fadeoutSeq.Join(baccaratUI.TieOverlay.MeshR.materials[i].DOFade(0.0f, fadeDuration));
            }
            if (baccaratUI.TieOverlay.TMP != null)
                fadeoutSeq.Join(baccaratUI.TieOverlay.TMP.DOFade(0.0f, fadeDuration));
        }

        if (baccaratUI.PlayerPairOverlay != null && baccaratUI.PlayerPairOverlay.MeshR.gameObject.activeSelf)
        {
            for (int i = 0; i < baccaratUI.PlayerPairOverlay.MeshR.materials.Length; i++)
            {
                fadeoutSeq.Join(baccaratUI.PlayerPairOverlay.MeshR.materials[i].DOFade(0.0f, fadeDuration));
            }
            if (baccaratUI.PlayerPairOverlay.TMP != null)
                fadeoutSeq.Join(baccaratUI.PlayerPairOverlay.TMP.DOFade(0.0f, fadeDuration));
        }

        if (baccaratUI.BankerPairOverlay != null && baccaratUI.BankerPairOverlay.MeshR.gameObject.activeSelf)
        {
            for (int i = 0; i < baccaratUI.BankerPairOverlay.MeshR.materials.Length; i++)
            {
                fadeoutSeq.Join(baccaratUI.BankerPairOverlay.MeshR.materials[i].DOFade(0.0f, fadeDuration));
            }
            if (baccaratUI.BankerPairOverlay.TMP != null)
                fadeoutSeq.Join(baccaratUI.BankerPairOverlay.TMP.DOFade(0.0f, fadeDuration));
        }

        // フェードアウト完了を待機
        await fadeoutSeq.AsyncWaitForCompletion().AsUniTask();
        */

        // アニメーション完了後、非表示にする
        //ui.BaccaratGroup.BettingAreaParentGroup.gameObject.SetActive(false);
        if (baccaratUI.PlayerOverlay != null) baccaratUI.PlayerOverlay.MeshR.gameObject.SetActive(false);
        if (baccaratUI.BankerOverlay != null) baccaratUI.BankerOverlay.MeshR.gameObject.SetActive(false);
        if (baccaratUI.TieOverlay != null) baccaratUI.TieOverlay.MeshR.gameObject.SetActive(false);
        if (baccaratUI.PlayerPairOverlay != null) baccaratUI.PlayerPairOverlay.MeshR.gameObject.SetActive(false);
        if (baccaratUI.BankerPairOverlay != null) baccaratUI.BankerPairOverlay.MeshR.gameObject.SetActive(false);
    }

    /// <summary>
    /// BetConfirmButtonのグレーアウト状態を更新
    /// </summary>
    void UpdateBetConfirmButtonState()
    {
        var baccaratUI = CameraManager.Instance.ModelUICameraCtrl.PlayCard.BaccaratGroup;
        if (baccaratUI.BetConfirmObj == null) return;

        bool hasBets = m_BaccaratTempBets != null && m_BaccaratTempBets.Count > 0;

        if (hasBets)
        {
            // 有効化（アルファ値を強制的に1.0fに設定）
            Color enabledColor = m_BetConfirmButtonEnabledColor;
            enabledColor.a = ALPHA_FRAME;
            baccaratUI.BettingAreaParentGroup.SetOverrideColor(baccaratUI.BetConfirmButton.MeshR, enabledColor, 1);
            baccaratUI.BettingAreaParentGroup.SetOverrideColor(baccaratUI.BetConfirmButton.TMP, m_BetConfirmButtonEnabledTextColor);
        }
        else
        {
            // グレーアウト（アルファ値を強制的に1.0fに設定）
            Color disabledColor = m_BetConfirmButtonDisabledColor;
            disabledColor.a = ALPHA_FRAME;
            baccaratUI.BettingAreaParentGroup.SetOverrideColor(baccaratUI.BetConfirmButton.MeshR, disabledColor, 1);
            baccaratUI.BettingAreaParentGroup.SetOverrideColor(baccaratUI.BetConfirmButton.TMP, m_BetConfirmButtonDisabledTextColor);
        }
    }

    /// <summary>
    /// Baccaratのオーバーレイ表示を更新（ベット額0の場合は辞書から削除）
    /// </summary>
    void UpdateBaccaratOverlays()
    {
        var baccaratUI = CameraManager.Instance.ModelUICameraCtrl.PlayCard.BaccaratGroup;
        if (m_BaccaratTempBets == null) return;

        // ベット額0のキーを削除
        var keysToRemove = m_BaccaratTempBets.Where(kvp => kvp.Value <= 0).Select(kvp => kvp.Key).ToList();
        foreach (var key in keysToRemove)
        {
            m_BaccaratTempBets.Remove(key);
        }

        UpdateBaccaratWagerText();

        // Player Overlay
        if (baccaratUI.PlayerOverlay != null)
        {
            if (m_BaccaratTempBets.ContainsKey("Player") && m_BaccaratTempBets["Player"] > 0)
            {
                baccaratUI.PlayerOverlay.MeshR.gameObject.SetActive(true);
                if (baccaratUI.PlayerOverlay.TMP != null)
                    baccaratUI.PlayerOverlay.TMP.text = m_BaccaratTempBets["Player"].ToString();
            }
            else
            {
                baccaratUI.PlayerOverlay.MeshR.gameObject.SetActive(false);
            }
        }

        // Banker Overlay
        if (baccaratUI.BankerOverlay != null)
        {
            if (m_BaccaratTempBets.ContainsKey("Banker") && m_BaccaratTempBets["Banker"] > 0)
            {
                baccaratUI.BankerOverlay.MeshR.gameObject.SetActive(true);
                if (baccaratUI.BankerOverlay.TMP != null)
                    baccaratUI.BankerOverlay.TMP.text = m_BaccaratTempBets["Banker"].ToString();
            }
            else
            {
                baccaratUI.BankerOverlay.MeshR.gameObject.SetActive(false);
            }
        }

        // Tie Overlay
        if (baccaratUI.TieOverlay != null)
        {
            if (m_BaccaratTempBets.ContainsKey("Tie") && m_BaccaratTempBets["Tie"] > 0)
            {
                baccaratUI.TieOverlay.MeshR.gameObject.SetActive(true);
                if (baccaratUI.TieOverlay.TMP != null)
                    baccaratUI.TieOverlay.TMP.text = m_BaccaratTempBets["Tie"].ToString();
            }
            else
            {
                baccaratUI.TieOverlay.MeshR.gameObject.SetActive(false);
            }
        }

        // PlayerPair Overlay
        if (baccaratUI.PlayerPairOverlay != null)
        {
            if (m_BaccaratTempBets.ContainsKey("PlayerPair") && m_BaccaratTempBets["PlayerPair"] > 0)
            {
                baccaratUI.PlayerPairOverlay.MeshR.gameObject.SetActive(true);
                if (baccaratUI.PlayerPairOverlay.TMP != null)
                    baccaratUI.PlayerPairOverlay.TMP.text = m_BaccaratTempBets["PlayerPair"].ToString();
            }
            else
            {
                baccaratUI.PlayerPairOverlay.MeshR.gameObject.SetActive(false);
            }
        }

        // BankerPair Overlay
        if (baccaratUI.BankerPairOverlay != null)
        {
            if (m_BaccaratTempBets.ContainsKey("BankerPair") && m_BaccaratTempBets["BankerPair"] > 0)
            {
                baccaratUI.BankerPairOverlay.MeshR.gameObject.SetActive(true);
                if (baccaratUI.BankerPairOverlay.TMP != null)
                    baccaratUI.BankerPairOverlay.TMP.text = m_BaccaratTempBets["BankerPair"].ToString();
            }
            else
            {
                baccaratUI.BankerPairOverlay.MeshR.gameObject.SetActive(false);
            }
        }
    }

    // 精算用ポットを変えず、選択中の賭け額だけを操作帯へ表示する。
    void UpdateBaccaratWagerText()
    {
        var wagerText = CameraManager.Instance.ModelUICameraCtrl.Fixed?.PotPanel?.TMP_1;
        if (wagerText != null)
            wagerText.text = (m_BaccaratTempBets?.Values.Sum(amount => (long)amount) ?? 0L).ToString("N0");
    }

    /// <summary>
    /// バカラのオーバーレイを初期化（アルファ値をデフォルトに設定）
    /// </summary>
    void InitializeBaccaratOverlays()
    {
        var baccaratUI = CameraManager.Instance.ModelUICameraCtrl.PlayCard.BaccaratGroup;
        if (baccaratUI == null) return;

        // 全オーバーレイを非表示にし、アルファ値を初期化
        var overlays = new[]
        {
            baccaratUI.PlayerOverlay,
            baccaratUI.BankerOverlay,
            baccaratUI.TieOverlay,
            baccaratUI.PlayerPairOverlay,
            baccaratUI.BankerPairOverlay
        };

        foreach (var overlay in overlays)
        {
            if (overlay == null || overlay.MeshR == null) continue;

            // 非表示
            overlay.MeshR.gameObject.SetActive(false);

            // アルファ値初期化: materials[0] = 1.0f, materials[1] = 0.96f
            if (overlay.MeshR.materials.Length > 0)
                overlay.MeshR.materials[0].SetColor("_Color", new Color(
                    overlay.MeshR.materials[0].GetColor("_Color").r,
                    overlay.MeshR.materials[0].GetColor("_Color").g,
                    overlay.MeshR.materials[0].GetColor("_Color").b,
                    ALPHA_FRAME));

            if (overlay.MeshR.materials.Length > 1)
                overlay.MeshR.materials[1].SetColor("_Color", new Color(
                    overlay.MeshR.materials[1].GetColor("_Color").r,
                    overlay.MeshR.materials[1].GetColor("_Color").g,
                    overlay.MeshR.materials[1].GetColor("_Color").b,
                    ALPHA_BACKGROUND));

            // テキストのアルファ値も初期化
            if (overlay.TMP != null)
                overlay.TMP.color = new Color(
                    overlay.TMP.color.r,
                    overlay.TMP.color.g,
                    overlay.TMP.color.b,
                    ALPHA_FRAME);
        }
    }

    /// <summary>
    /// BetConfirmButtonを初期化（アルファ値をデフォルトに設定）
    /// </summary>
    void InitializeBetConfirmButton()
    {
        var baccaratUI = CameraManager.Instance.ModelUICameraCtrl.PlayCard.BaccaratGroup;
        if (baccaratUI == null || baccaratUI.BetConfirmButton == null || baccaratUI.BetConfirmButton.MeshR == null) return;

        if (!baccaratUI.BettingAreaParentGroup.gameObject.activeSelf)
        {
            baccaratUI.BettingAreaParentGroup.Alpha = 0f; // 見えないようにしておく
            baccaratUI.BettingAreaParentGroup.gameObject.SetActive(true);
        }

        Color initColor = baccaratUI.BetConfirmButton.MeshR.sharedMaterials[0].GetColor("_Color");
        initColor.a = ALPHA_BACKGROUND;
        baccaratUI.BettingAreaParentGroup.SetOverrideColor(baccaratUI.BetConfirmButton.MeshR, initColor, 0);

        Color disabledColor = m_BetConfirmButtonDisabledColor;
        disabledColor.a = ALPHA_FRAME;
        baccaratUI.BettingAreaParentGroup.SetOverrideColor(baccaratUI.BetConfirmButton.MeshR, disabledColor, 1);
        baccaratUI.BettingAreaParentGroup.SetOverrideColor(baccaratUI.BetConfirmButton.TMP, m_BetConfirmButtonDisabledTextColor);
    }

    /// <summary>
    /// ゲーム終了時の状態にリセット（Blackjack Cancel用）
    /// </summary>
    async UniTask ResetToGameEndState()
    {
        StopPokerDisplayFocus();
        StopLocalPokerHandPresentation();
        var ui = CameraManager.Instance.ModelUICameraCtrl.PlayCard;
        var sharedUi = ui.SharedUI;
        var showDownUi = ui.ShowDown;
        var firstUi = ui.PlayingCard_FirstMenuGroup;
        var baccaraUi = ui.BaccaratGroup;
        var blackjackUi = ui.BlackjackGroup;

        Cursor.visible = false;
        Cursor.lockState = CursorLockMode.Locked;

        //Sequence uiFadeSq = DOTween.Sequence();

        // フロー変数をリセット
        //m_BlackjackFlow = BlackjackFlow.None;

        /*
        for (int i = 0; i < 4; i++)
        {
            if (i % 2 == 0)
            {
                uiFadeSq.Join(sharedUi.ChipsHeldPanel.MeshR.materials[i].DOFade(0.0f, 0.2f));
            }
            else
            {
                uiFadeSq.Join(sharedUi.ChipsHeldPanel.MeshR.materials[i].DOFade(0.0f, 0.2f));
            }
        }
        uiFadeSq.Join(sharedUi.ChipsHeldPanel.TMP.DOFade(0.0f, 0.2f));
        uiFadeSq.Join(sharedUi.ChipsHeldPanel.TMP_1.DOFade(0.0f, 0.2f));
        uiFadeSq.Join(showDownUi.WinnerTMP.DOFade(0.0f, 0.2f));
        uiFadeSq.Join(showDownUi.isWinTMP.DOFade(0.0f, 0.2f));
        */

        // NPCs/Cards破棄
        for (int i = 0; i < m_SpawnNPCs.Length; i++)
        {
            Destroy(m_SpawnPlayerUIDisplays[i]);
            Destroy(m_SpawnNPCs[i].gameObject);
            Destroy(m_SpawnNPCRenderTextures[i]);
        }
        m_SpawnPlayerUIDisplays = Array.Empty<GameObject>();
        m_SpawnNPCs = Array.Empty<Transform>();
        m_SpawnNPCRenderTextures = Array.Empty<RenderTexture>();

        for (int i = 0; i < m_SpawnCards.Length; i++)
        {
            Destroy(m_SpawnCards[i]);
        }
        m_SpawnCards = Array.Empty<GameObject>();

        // ブラックジャック時はカード背景をフェードアウト
        await HideBlackjackCardBackgrounds();

        Sequence seq = DOTween.Sequence();

        /*
        if (!sharedUi.PotPanel.MeshR.gameObject.activeSelf)
        {
            AllMaterialSetTransparent(sharedUi.PotPanel.MeshR.materials, 0.0f);
            _ = AllMaterialDOFade(sharedUi.PotPanel.MeshR.materials, 0.0f);
            seq.Join(sharedUi.PotPanel.TMP.DOFade(0.0f, 0.2f));
            seq.Join(sharedUi.PotPanel.TMP_1.DOFade(0.0f, 0.2f));
        }

        if (!sharedUi.ChipsHeldPanel.MeshR.gameObject.activeSelf)
        {
            AllMaterialSetTransparent(sharedUi.ChipsHeldPanel.MeshR.materials, 0.0f);
            _ = AllMaterialDOFade(sharedUi.ChipsHeldPanel.MeshR.materials, 0.0f);
            seq.Join(sharedUi.ChipsHeldPanel.TMP.DOFade(0.0f, 0.2f));
            seq.Join(sharedUi.ChipsHeldPanel.TMP_1.DOFade(0.0f, 0.2f));
        }
        */

        Debug.Log("aaaaaaa");
        Tween tw = DOTween.To(() => CameraManager.Instance.FOVFitter.fieldOfViewDegree,
                x => CameraManager.Instance.FOVFitter.fieldOfViewDegree = x, m_SaveCameraFov, m_UpDisplayDuration * 1.2f);
        _ = seq.Join(tw);
        _ = seq.Join(CameraManager.Instance.Casino_MainCameraCtrl.transform.DOMove(m_SaveCameraPos, m_UpDisplayDuration * 1.2f));

        await UniTask.WhenAll(
            seq.AsyncWaitForCompletion().AsUniTask(),
            TweenCameraToYawPitch(m_SaveCameraYaw, m_SaveCameraPitch, m_UpDisplayDuration * 1.2f),
            //uiFadeSq.AsyncWaitForCompletion().AsUniTask(),
            CameraManager.Instance.ModelUICameraCtrl.ShowChips(1, true)
            );

        showDownUi.ShowDownGroup.gameObject.SetActive(false);
        firstUi.FirstMenuGroup.gameObject.SetActive(false);
        baccaraUi.BaccaratParent.gameObject.SetActive(false);
        sharedUi.InputNumParent.gameObject.SetActive(false);
        //sharedUi.ChipsHeldPanel.MeshR.gameObject.SetActive(false);
        //sharedUi.PotPanel.MeshR.gameObject.SetActive(false);
        //sharedUi.SharedUIParent.gameObject.SetActive(false);

        if (blackjackUi != null && blackjackUi.BlackjackParent != null)
            blackjackUi.BlackjackParent.gameObject.SetActive(false);

        for (int i = 0; i < m_FirstInteractionColliders.Length; i++)
        {
            m_FirstInteractionColliders[i].enabled = true;
        }
        CameraManager.Instance.Casino_MainCameraCtrl.EnableCameraControl();
        CameraManager.Instance.Casino_MainCameraCtrl.InteractionFixedCamera = false;
        Debug.Log("Blackjack キャンセル - ゲーム終了");
    }

    void RegisterButtonTooltip(GameObject panelGO, TextDataSO tooltipText)
    {
        if (panelGO == null || tooltipText == null) return;
        if (!panelGO.TryGetComponent<UnityEngine.EventSystems.EventTrigger>(out var et))
            et = panelGO.AddComponent<UnityEngine.EventSystems.EventTrigger>();

        var enterEntry = et.triggers.Find(x => x.eventID == EventTriggerType.PointerEnter);
        if (enterEntry == null)
        {
            enterEntry = new UnityEngine.EventSystems.EventTrigger.Entry { eventID = EventTriggerType.PointerEnter };
            et.triggers.Add(enterEntry);
        }
        enterEntry.callback.AddListener((_) => CameraManager.Instance.UICanvasCtrl.ShowButtonTooltip(tooltipText.GetText(CameraManager.Instance.UICanvasCtrl.CurrentLanguage), panelGO));

        var exitEntry = et.triggers.Find(x => x.eventID == EventTriggerType.PointerExit);
        if (exitEntry == null)
        {
            exitEntry = new UnityEngine.EventSystems.EventTrigger.Entry { eventID = EventTriggerType.PointerExit };
            et.triggers.Add(exitEntry);
        }
        exitEntry.callback.AddListener((_) => CameraManager.Instance.UICanvasCtrl.HideButtonTooltip());
    }

    void ShowPokerPhase(PokerFlow phase, CancellationToken ct)
    {
        if (!TryGetPokerPhaseText(phase, out string currentPhaseText, out string currentDescText))
            return;

        string nextPhaseText = string.Empty;
        string nextDescText = string.Empty;
        PokerFlow nextPhase = GetNextPokerPhase(phase);
        if (nextPhase != PokerFlow.None)
            TryGetPokerPhaseText(nextPhase, out nextPhaseText, out nextDescText);

        CameraManager.Instance.UICanvasCtrl
            .ShowPokerPhaseBanner(
            currentPhaseText,
            currentDescText,
            nextPhaseText,
            nextDescText,
            ct)
            .Forget();
    }

    bool TryGetPokerPhaseText(PokerFlow phase, out string phaseText, out string descText)
    {
        phaseText = string.Empty;
        descText = string.Empty;

        if (m_CasinoTextTable == null)
            return false;

        if (!TryGetPokerPhaseData(phase, out TextDataSO phaseData, out TextDataSO descData) || phaseData == null)
            return false;

        var lang = CameraManager.Instance.UICanvasCtrl.CurrentLanguage;
        phaseText = phaseData.GetText(lang);
        descText = descData?.GetText(lang) ?? string.Empty;
        return !string.IsNullOrWhiteSpace(phaseText);
    }

    bool TryGetPokerPhaseData(PokerFlow phase, out TextDataSO phaseData, out TextDataSO descData)
    {
        var t = m_CasinoTextTable;
        switch (phase)
        {
            case PokerFlow.Preflop:
                phaseData = t?.PreflopPhaseText;
                descData = t?.PreflopDescText;
                return true;
            case PokerFlow.Flop:
                phaseData = t?.FlopPhaseText;
                descData = t?.FlopDescText;
                return true;
            case PokerFlow.Turn:
                phaseData = t?.TurnPhaseText;
                descData = t?.TurnDescText;
                return true;
            case PokerFlow.River:
                phaseData = t?.RiverPhaseText;
                descData = t?.RiverDescText;
                return true;
            case PokerFlow.Showdown:
                phaseData = t?.ShowdownPhaseText;
                descData = t?.ShowdownDescText;
                return true;
            default:
                phaseData = null;
                descData = null;
                return false;
        }
    }

    PokerFlow GetNextPokerPhase(PokerFlow phase)
    {
        switch (phase)
        {
            case PokerFlow.Preflop:
                return PokerFlow.Flop;
            case PokerFlow.Flop:
                return PokerFlow.Turn;
            case PokerFlow.Turn:
                return PokerFlow.River;
            case PokerFlow.River:
                return PokerFlow.Showdown;
            default:
                return PokerFlow.None;
        }
    }

    void HandlePokerPhaseDescriptionShortcutInput()
    {
        if (!ShouldHandlePokerPhaseDescriptionShortcuts())
            return;

        if (WasPokerShortcutPressed(PokerShortcutButton.RT))
        {
            ShowPokerPhaseDescriptionTooltip(m_PokerFlow, false);
            return;
        }

        if (WasPokerShortcutPressed(PokerShortcutButton.LT))
        {
            PokerFlow nextPhase = GetNextPokerPhase(m_PokerFlow);
            if (nextPhase != PokerFlow.None)
                ShowPokerPhaseDescriptionTooltip(nextPhase, true);
        }
    }

    bool ShouldHandlePokerPhaseDescriptionShortcuts()
    {
        if (m_PlayCardPhase != PlayCardType.Poker || m_PokerFlow == PokerFlow.None)
            return false;

        var playCard = CameraManager.Instance?.ModelUICameraCtrl?.PlayCard;
        if (playCard == null)
            return false;

        if (IsRendererGroupShowing(playCard.RuleGroup))
            return false;

        var shared = playCard.SharedUI;
        if (shared != null && IsRendererGroupShowing(shared.InputNumGroup))
            return false;

        return true;
    }

    bool IsRendererGroupShowing(RendererGroupAlpha group)
    {
        return group != null && group.gameObject.activeInHierarchy && group.Alpha > 0.01f;
    }

    void ShowPokerPhaseDescriptionTooltip(PokerFlow phase, bool next)
    {
        if (!TryGetPokerPhaseText(phase, out string phaseText, out string descText))
            return;

        UIcanvasCtrl canvas = CameraManager.Instance?.UICanvasCtrl;
        if (canvas == null)
            return;

        GameObject source = next
            ? canvas.PlayCard.PokerNextPhaseTMP?.gameObject
            : canvas.PlayCard.PokerPhaseTMP?.gameObject;
        string message = string.IsNullOrWhiteSpace(descText)
            ? phaseText
            : $"{phaseText}\n{descText}";

        canvas.ShowButtonTooltip(message, source);

        m_PokerPhaseDescriptionTooltipCts?.Cancel();
        m_PokerPhaseDescriptionTooltipCts?.Dispose();
        m_PokerPhaseDescriptionTooltipCts = new CancellationTokenSource();
        HidePokerPhaseDescriptionTooltipAfterDelay(m_PokerPhaseDescriptionTooltipCts.Token).Forget();
    }

    async UniTask HidePokerPhaseDescriptionTooltipAfterDelay(CancellationToken ct)
    {
        try
        {
            await UniTask.Delay(
                TimeSpan.FromSeconds(m_PokerPhaseDescriptionDisplaySeconds),
                ignoreTimeScale: true,
                cancellationToken: ct);
            CameraManager.Instance?.UICanvasCtrl?.HideButtonTooltip();
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>
    /// UIの値を現在のポットの値にセット（ポーカー専用：PotChipTMPに表示）
    /// </summary>
    /// <returns></returns>
    async UniTask SetCurrentPotValue()
    {
        await CameraManager.Instance.UICanvasCtrl.SetPokerPotTMP(m_Pot);
    }

    /// <summary>
    /// ディーラーNPC（Pairuca）をPlayCardの卓に必ず1体生成します。
    /// 既に生成済みの場合、またはプレハブが未設定の場合は何もしません。
    /// ポーカー・バカラ・ブラックジャックいずれのゲーム開始処理からも呼び出してください。
    /// </summary>
    async UniTask SpawnDealerNpcIfNeeded()
    {
        if (m_DealerNPCPrefab == null)
        {
            Debug.LogWarning("[PlayCardCtrl] ディーラーNPCプレハブ(m_DealerNPCPrefab)が未設定のため、ディーラーNPCを生成できません。");
            return;
        }

        if (m_SpawnDealerNPC != null)
            return;

        var dealerOp = UnityEngine.Object.InstantiateAsync(m_DealerNPCPrefab.gameObject);
        await dealerOp.ToUniTask(cancellationToken: TutorialCardToken);
        var dealerGO = dealerOp.Result[0];
        dealerGO.TryGetComponent<NPCCtrl>(out m_SpawnDealerNPC);
        // モニターと顔が重ならないディーラー専用の大きさへ揃える。
        CasinoNpcScale.Apply(dealerGO, m_DealerNpcReferenceScale);
        if (m_DealerNPCSpawnPos != null)
        {
            dealerGO.transform.position = m_DealerNPCSpawnPos.position;
            dealerGO.transform.rotation = m_DealerNPCSpawnPos.rotation;
        }

        CasinoNpcPhysicsLock.Apply(dealerGO);
        Debug.Log("[PlayCardCtrl] ディーラーNPCを生成しました");
    }

    void BeginPokerDisplayFocus(int areaIndex)
    {
        StopPokerDisplayFocus();
        var manager = CameraManager.Instance;
        if (areaIndex < 0 || areaIndex >= m_UpDisplay.Length || m_UpDisplay[areaIndex] == null
            || manager?.Casino_MainCameraCtrl?.MainCamera == null
            || !m_UpDisplay[areaIndex].TryGetComponent<MeshFilter>(out var mesh)
            || mesh.sharedMesh == null) return;

        m_PokerFocusDisplay = m_UpDisplay[areaIndex];
        m_PokerFocusCamera = manager.Casino_MainCameraCtrl.MainCamera;
        Bounds bounds = mesh.sharedMesh.bounds;
        m_PokerFocusCenter = bounds.center;
        m_PokerFocusCorners = new Vector3[8];
        for (int i = 0; i < m_PokerFocusCorners.Length; i++)
            m_PokerFocusCorners[i] = bounds.center + Vector3.Scale(bounds.extents,
                new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
        UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering += BeforePokerCameraRendering;
        FramePokerDisplay();
    }

    void BeforePokerCameraRendering(UnityEngine.Rendering.ScriptableRenderContext context, Camera camera)
    {
        if (camera == m_PokerFocusCamera && m_HasSeated && m_PlayCardPhase == PlayCardType.Poker
            && CameraManager.Instance?.UICanvasCtrl?.IsCasinoPlaying == true)
            FramePokerDisplay();
    }

    void FramePokerDisplay()
    {
        var manager = CameraManager.Instance;
        var ctrl = manager != null ? manager.Casino_MainCameraCtrl : null;
        if (m_PokerFocusDisplay == null || m_PokerFocusCamera == null || ctrl == null
            || manager.FOVFitter == null || m_PokerFocusCamera.aspect <= 0f) return;
        Vector3 direction = m_PokerFocusDisplay.TransformPoint(m_PokerFocusCenter)
            - m_PokerFocusCamera.transform.position;
        if (direction.sqrMagnitude < 0.0001f) return;
        Quaternion centerRotation = Quaternion.LookRotation(direction, transform.up);
        float low = 1f;
        float high = 120f;
        // 指定領域の内側へ収め、浮遊揺れと投影誤差の余白を残す。
        if (!PokerDisplayFits(centerRotation, high, out _)) return;
        for (int i = 0; i < 20; i++)
        {
            float middle = (low + high) * 0.5f;
            if (PokerDisplayFits(centerRotation, middle, out _)) high = middle;
            else low = middle;
        }
        PokerDisplayFits(centerRotation, high, out Quaternion rotation);
        ctrl.SnapToRotation(rotation);
        // カジノのFOVFitterは水平画角を保持する。Cameraへの直接代入はしない。
        manager.FOVFitter.fieldOfViewDegree = 2f * Mathf.Rad2Deg * Mathf.Atan(
            Mathf.Tan(high * Mathf.Deg2Rad * 0.5f) * m_PokerFocusCamera.aspect);
        manager.FOVFitter.ApplyImmediately();
    }

    bool PokerDisplayFits(Quaternion centerRotation, float verticalFov, out Quaternion rotation)
    {
        float tangent = Mathf.Tan(verticalFov * Mathf.Deg2Rad * 0.5f);
        // ディスプレイ中央を画面高の61%へ置き、手札のために下を空ける。
        float pitch = Mathf.Atan(0.22f * tangent) * Mathf.Rad2Deg;
        rotation = centerRotation * Quaternion.Euler(pitch, 0f, 0f);
        Quaternion inverse = Quaternion.Inverse(rotation);
        foreach (Vector3 corner in m_PokerFocusCorners)
        {
            Vector3 local = inverse * (m_PokerFocusDisplay.TransformPoint(corner)
                - m_PokerFocusCamera.transform.position);
            if (local.z <= m_PokerFocusCamera.nearClipPlane) return false;
            float x = 0.5f + local.x / (2f * local.z * tangent * m_PokerFocusCamera.aspect);
            float y = 0.5f + local.y / (2f * local.z * tangent);
            if (x < 0.26f || x > 0.74f || y < 0.34f || y > 0.88f) return false;
        }
        return true;
    }

    void StopPokerDisplayFocus()
    {
        UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering -= BeforePokerCameraRendering;
        m_PokerFocusDisplay = null;
        m_PokerFocusCamera = null;
        m_PokerFocusCorners = null;
    }

    bool BeginLocalPokerHandPresentation(int slot, bool dealing = false)
    {
        var manager = CameraManager.Instance;
        if (slot < 0 || slot >= m_PlayerSlots.Count || !m_PlayerSlots[slot].isLocalPlayer
            || slot >= m_DefaultCameraPosTrans.Count || m_DefaultCameraPosTrans[slot] == null
            || manager?.Casino_MainCameraCtrl?.MainCamera == null || manager.UICanvasCtrl == null) return false;
        var root = new GameObject("PokerLocalHandPresentation");
        root.transform.SetParent(transform, false);
        m_LocalPokerHandPresentation = root.AddComponent<SpaceCasino.UI.PokerLocalHandPresentation>();
        m_LocalPokerHandPresentation.Bind(manager.Casino_MainCameraCtrl.MainCamera, manager.UICanvasCtrl,
            m_PlayerHandCards[slot], m_DefaultCameraPosTrans[slot].rotation, CanHoverLocalPokerHand, dealing,
            dealing ? CalculateAlignedPositions(m_PlayerHandCards[slot].Count, m_HandCardList[slot].position,
                m_HandCardList[slot].right, m_PokerHandCardSpacing * TableScale) : null);
        if (m_LocalPokerHandPresentation.IsBound) return true;
        StopLocalPokerHandPresentation();
        return false;
    }

    bool CanHoverLocalPokerHand()
    {
        var manager = CameraManager.Instance;
        var canvas = manager != null ? manager.UICanvasCtrl : null;
        var input = manager?.ModelUICameraCtrl?.PlayCard?.SharedUI?.InputNumGroup;
        return isActiveAndEnabled && canvas != null && canvas.IsCasinoPlaying
            && m_PlayCardPhase == PlayCardType.Poker && m_PokerFlow != PokerFlow.Showdown
            && !canvas.IsCinematicInputBlocked && !canvas.IsCameraControlBlockedByUi
            && (input == null || !input.gameObject.activeInHierarchy || input.Alpha <= 0.001f);
    }

    void StopLocalPokerHandPresentation(bool restorePose = false)
    {
        if (m_LocalPokerHandPresentation == null) return;
        m_LocalPokerHandPresentation.Clear(restorePose);
        Destroy(m_LocalPokerHandPresentation.gameObject);
        m_LocalPokerHandPresentation = null;
    }

    async UniTask PokerCtrl(bool skipRule = false)
    {
        CameraManager.Instance.UICanvasCtrl.ClearCasinoRoundResult(this);
        StopPokerDisplayFocus();
        StopLocalPokerHandPresentation(true);
        BeginTutorialCards(SpaceCasino.UI.TutorialCasinoGame.Poker);
        var playCard = CameraManager.Instance.ModelUICameraCtrl.PlayCard;
        var ui = CameraManager.Instance.ModelUICameraCtrl.PlayCard.PokerGroup;
        var modelUi = CameraManager.Instance.ModelUICameraCtrl;

        // ポーカー中は ChipsHeldGroup を非表示にする
        await TutorialAwait(modelUi.HideGroup(modelUi.Fixed.ChipsHeldGroup));

        ui.PokerParent.gameObject.SetActive(true);
        m_CommunityCardRenderCamera.gameObject.SetActive(true);
        if (!skipRule)
        {
            await TutorialAwait(CameraManager.Instance.ModelUICameraCtrl.ShowRule(m_PorkerRule));

            // 決定ボタンが押されるまで待機
            var decisionTcs = new UniTaskCompletionSource();
            var escapeTcs = new UniTaskCompletionSource();

            // キャンセルボタンはESCと同じ「ルール選択に戻る」動作にする
            var cancelBackEvent = new UnityEngine.Events.UnityEvent();
            cancelBackEvent.AddListener(() => escapeTcs.TrySetResult());
            await TutorialAwait(CameraManager.Instance.UICanvasCtrl.ShowCancelPanel(cancelBackEvent));

            // ルール確認中のESCはルール選択画面に戻る
            m_EscapeAction.canceled -= OnEscapePressed;
            Action<InputAction.CallbackContext> ruleEscapeHandler = (ctx) => escapeTcs.TrySetResult();
            m_EscapeAction.canceled += ruleEscapeHandler;
            m_EscapeAction.Enable();

            if (playCard.RuleDecision != null)
                RegisterButtonAction(playCard.RuleDecision, decisionTcs);

            int ruleWinner = await TutorialAwait(UniTask.WhenAny(decisionTcs.Task, escapeTcs.Task));

            m_EscapeAction.canceled -= ruleEscapeHandler;
            m_EscapeAction.canceled += OnEscapePressed;
            m_EscapeAction.Disable();

            if (playCard.RuleDecision != null)
                RemoveButtonAction(playCard.RuleDecision, decisionTcs);

            await TutorialAwait(CameraManager.Instance.UICanvasCtrl.HideCancelPanel());

            if (ruleWinner == 1) // ESCが押された → ルール選択画面に戻る
            {
                // ルール確認中のキャンセルパネル表示によって InteractionFixedCamera が
                // false に上書きされている場合があるため、ここで明示的に再アサートする。
                CameraManager.Instance.Casino_MainCameraCtrl.DisableCameraControl(true);

                await TutorialAwait(UniTask.WaitUntil(() => !CameraManager.Instance.ModelUICameraCtrl.isClickAnimation));
                await TutorialAwait(CameraManager.Instance.ModelUICameraCtrl.HideRule());
                ui.PokerParent.gameObject.SetActive(false);
                m_CommunityCardRenderCamera.gameObject.SetActive(false);
                await TutorialAwait(SelectPlayingCardRule());
                return;
            }
        }

        // NPC数を取得してバリデーション
        int npcCount = Mathf.Clamp(playCard.NPCCount, 0, ModelUICameraCtrl.PlayCardUI.Porker.MAX_NPC_COUNT);
        if (TutorialCards) npcCount = Mathf.Max(1, npcCount);
        Debug.Log($"ゲーム設定: プレイヤー1人 + NPC {npcCount}人");

        if (!skipRule && m_NetworkBridge != null && m_NetworkBridge.IsNetworkTable)
            await TutorialAwait(StartSelectedNetworkGameAsync(PlayCardType.Poker, npcCount, TutorialCardToken));

        // m_PlayerSlotsを動的生成（1プレイヤー + n NPC）
        // プレイヤーの席は0〜npcCount番目（最大0〜4）の中からランダムに決定し、
        // 残りの席にNPCを詰めることでNPCの席と重複しないようにする
        m_PlayerSlots.Clear();

        if (m_NetworkBridge != null && m_NetworkBridge.IsNetworkRound)
        {
            await TutorialAwait(BuildNetworkPokerSlotsAsync(npcCount, TutorialCardToken));
        }
        else
        {
            List<PlayerSlot> pokerNpcSlots = new List<PlayerSlot>();
            for (int i = 0; i < npcCount; i++)
            {
                pokerNpcSlots.Add(new PlayerSlot
                {
                    isLocalPlayer = false,
                    isNPC = true,
                    chips = 1000,
                    npcInitialChips = 1000,
                    npcStrength = (NpcStrength)Random.Range(0, 5) // VeryEasy~VeryHard
                });
            }

            PlayerSlot pokerLocalPlayerSlot = new PlayerSlot
            {
                isLocalPlayer = true,
                isNPC = false,
                chips = m_CharaSO != null ? m_CharaSO.StarChip : 1000,
                npcInitialChips = 0,
                npcStrength = NpcStrength.Normal
            };

            m_PlayerSlots.AddRange(pokerNpcSlots);
            m_PlayerSlots.Insert(Random.Range(0, npcCount + 1), pokerLocalPlayerSlot);
        }

        // 決定ボタン押下後、全要素を同時にフェードアウト
        /*
        var fadeOutTasks = new List<UniTask>
        {
            AllMaterialDOFade(ui.RulePanel.MeshR.materials, 0.0f),
            ui.RulePanel.TMP.DOFade(0.0f, 0.2f).AsyncWaitForCompletion().AsUniTask(),
            AllMaterialDOFade(ui.NPCCountField.materials, 0.0f),
            ui.NPCCountFieldText.DOFade(0.0f, 0.2f).AsyncWaitForCompletion().AsUniTask(),
            AllMaterialDOFade(ui.NPCCountAdd.materials, 0.0f),
            AllMaterialDOFade(ui.NPCCountRemove.materials, 0.0f),
            AllMaterialDOFade(ui.RuleDecision.materials, 0.0f)
        };
        if (ui.RuleTMpro != null)
            fadeOutTasks.Add(ui.RuleTMpro.DOFade(0.0f, 0.2f).AsyncWaitForCompletion().AsUniTask());
        if (ui.NPCCountTitleText != null)
            fadeOutTasks.Add(ui.NPCCountTitleText.DOFade(0.0f, 0.2f).AsyncWaitForCompletion().AsUniTask());
        if (ui.RuleDecisionTMpro != null)
            fadeOutTasks.Add(ui.RuleDecisionTMpro.DOFade(0.0f, 0.2f).AsyncWaitForCompletion().AsUniTask());

        await UniTask.WhenAll(fadeOutTasks);

        ui.RuleSettingParent.gameObject.SetActive(false);
        */
        await TutorialAwait(UniTask.WaitUntil(() => !CameraManager.Instance.ModelUICameraCtrl.isClickAnimation));
        await TutorialAwait(CameraManager.Instance.ModelUICameraCtrl.HideRule());

        // フェードアウト後の透明度リセット（念のため）
        /*
        AllMaterialSetTransparent(ui.RulePanel.MeshR.materials, 0.0f);
        if (ui.RulePanel != null)
            ui.RulePanel.TMP.color = new Color(ui.RulePanel.TMP.color.r, ui.RulePanel.TMP.color.g, ui.RulePanel.TMP.color.b, 0.0f);
        if (ui.RuleTMpro != null)
            ui.RuleTMpro.color = new Color(ui.RuleTMpro.color.r, ui.RuleTMpro.color.g, ui.RuleTMpro.color.b, 0.0f);
        if (ui.NPCCountTitleText != null)
            ui.NPCCountTitleText.color = new Color(ui.NPCCountTitleText.color.r, ui.NPCCountTitleText.color.g, ui.NPCCountTitleText.color.b, 0.0f);
        AllMaterialSetTransparent(ui.NPCCountField.materials, 0.0f);
        ui.NPCCountFieldText.color = new Color(ui.NPCCountFieldText.color.r, ui.NPCCountFieldText.color.g, ui.NPCCountFieldText.color.b, 0.0f);
        AllMaterialSetTransparent(ui.NPCCountAdd.materials, 0.0f);
        AllMaterialSetTransparent(ui.NPCCountRemove.materials, 0.0f);
        AllMaterialSetTransparent(ui.RuleDecision.materials, 0.0f);
        if (ui.RuleDecisionTMpro != null)
            ui.RuleDecisionTMpro.color = new Color(ui.RuleDecisionTMpro.color.r, ui.RuleDecisionTMpro.color.g, ui.RuleDecisionTMpro.color.b, 0.0f);
        */

        // プレイヤースロット数に合わせて位置関連リストを同期
        // ⚠️ カメラを席へ動かす前に呼ぶこと。後に回すと、カメラは同期前（プレハブの5席）の
        //    アンカーに置かれ、同期でベジェ上に並べ直された席・手札・NPC の位置と食い違う。
        //    実際に、自分の手札が画面外の席に置かれ、隣の NPC が自分の背中に座っていた。
        SyncAllPlayerPositions();

        // isLocalPlayer=trueのスロットインデックスを検索
        int playerSlotIndex = -1;
        for (int i = 0; i < m_PlayerSlots.Count; i++)
        {
            if (m_PlayerSlots[i].isLocalPlayer)
            {
                playerSlotIndex = i;
                break;
            }
        }

        // プレイヤーのカメラ位置へ移動（「席位置→ディスプレイ注視→固定FOV」を瞬間適用）
        if (playerSlotIndex != -1 && playerSlotIndex < m_DefaultCameraPosTrans.Count)
        {
            var targetCameraPos = m_DefaultCameraPosTrans[playerSlotIndex];
            int areaIndex = CalculateAreaIndexFromSlot(playerSlotIndex);

            await TutorialAwait(CameraManager.Instance.UICanvasCtrl.PlayGameTransitionAsync(() =>
            {
                var cam = CameraManager.Instance.Casino_MainCameraCtrl;
                cam.transform.position = targetCameraPos.position;
                cam.SnapToRotation(targetCameraPos.rotation);

                // 絞りはカメラ移動の後（コールバックの末尾）に置く。
                // PlayGameTransitionAsync は例外を握り潰すので、移動が失敗したときに
                // 絞りだけ効くと隠すカットが無いまま段差が見える。取りこぼしても通常の揺れに戻るだけ
                ApplySeatedCameraFloating(true, immediate: true);
                BeginPokerDisplayFocus(areaIndex);
            }));
            m_HasSeated = true;
            Debug.Log($"プレイヤー席（スロット{playerSlotIndex}）へカメラ移動完了");

            if (areaIndex >= 0 && areaIndex < m_UpDisplay.Length && m_UpDisplay[areaIndex] != null)
            {
                // ポーカー専用：ChipsHeldTMP/PotChipTMPを初期値で初期化
                var uiCanvas = CameraManager.Instance.UICanvasCtrl;
                if (uiCanvas.PlayCard.ChipsHeldTMP != null)
                    uiCanvas.PlayCard.ChipsHeldTMP.text = m_CharaSO != null ? m_CharaSO.StarChip.ToString() : "0";
                if (uiCanvas.PlayCard.PotChipTMP != null)
                    uiCanvas.PlayCard.PotChipTMP.text = "0";
                if (uiCanvas.PlayCard.PlayerCountTMP != null)
                    uiCanvas.PlayCard.PlayerCountTMP.text = m_PlayerSlots.Count.ToString();
                Debug.Log(m_PlayerSlots.Count.ToString());
                Debug.Log($"カメラをm_UpDisplay[{areaIndex}]に向けました");
            }
            else if (areaIndex < 0)
            {
                Debug.LogWarning($"エリア判定失敗（playerSlotIndex={playerSlotIndex}）");
            }
        }
        else
        {
            Debug.LogWarning($"プレイヤースロットが見つかりません（playerSlotIndex={playerSlotIndex}）");
        }

        ui.PokerParent.gameObject.SetActive(true);

        // 既存NPCカメラ・NPC・レンダーテクスチャ・UIディスプレイを全て破棄
        if (m_SpawnNPCCameras != null)
        {
            foreach (var cam in m_SpawnNPCCameras)
            {
                if (cam != null)
                    Destroy(cam.gameObject);
            }
            m_SpawnNPCCameras = null;
        }

        // 既存NPCを全て破棄
        if (m_SpawnNPCs != null)
        {
            foreach (var npc in m_SpawnNPCs)
            {
                if (npc != null)
                    Destroy(npc.gameObject);
            }
            m_SpawnNPCs = null;
        }

        if (m_SpawnNPCRenderTextures != null)
        {
            foreach (var rt in m_SpawnNPCRenderTextures)
            {
                if (rt != null)
                    Destroy(rt);
            }
            m_SpawnNPCRenderTextures = null;
        }

        if (m_SpawnPlayerUIDisplays != null)
        {
            foreach (var uiDisplay in m_SpawnPlayerUIDisplays)
            {
                if (uiDisplay != null)
                    Destroy(uiDisplay);
            }
            m_SpawnPlayerUIDisplays = null;
        }

        // 既存カードを全て破棄
        if (m_SpawnCards != null)
        {
            await TutorialAwait(CardFadeOut());

            foreach (var card in m_SpawnCards)
            {
                if (card != null)
                    Destroy(card);
            }
        }

        // 新規カード生成（ジョーカーを除外）
        var pokerPrefabs = m_CardPrefabs
            .Where(p => p != null && p.name.IndexOf("Joker", System.StringComparison.OrdinalIgnoreCase) < 0)
            .ToArray();
        var spawnTasks = new UniTask[pokerPrefabs.Length];
        var ops = new AsyncInstantiateOperation<GameObject>[pokerPrefabs.Length];
        for (int i = 0; i < pokerPrefabs.Length; i++)
        {
            ops[i] = UnityEngine.Object.InstantiateAsync(pokerPrefabs[i], m_DeckParent);
            spawnTasks[i] = ops[i].ToUniTask(cancellationToken: TutorialCardToken);
        }

        await TutorialAwait(UniTask.WhenAll(spawnTasks));

        // 生成結果の取得
        m_SpawnCards = new GameObject[pokerPrefabs.Length];
        for (int i = 0; i < ops.Length; i++)
        {
            m_SpawnCards[i] = ops[i].Result[0];
            m_SpawnCards[i].transform.localPosition = Vector3.zero;
            m_SpawnCards[i].transform.localRotation = Quaternion.identity;
        }

        m_PokerFlow = PokerFlow.Preflop;
        await TutorialAwait(ShuffleDeckSyncedAsync(TutorialCardToken));
#if UNITY_EDITOR || SPACECASINO_DEBUG
        ApplyDebugPokerCards();
#endif
        // 卓ローカル単位で持っているのでワールドへ直す（卓を縮めても山札の見え方が変わらない）
        float deckThickness = m_DefaultDeckSpace * TableScale;
        float deckFanStep = m_AllignDeckSpace * TableScale;
        Vector3 deckUp = transform.up;
        AlignObjectsCentered(
                m_SpawnCards.Select(card => card.transform).ToList(),
                m_DeckParent.position,
                -deckUp, // 山札は卓の下方向へ積む（傾いた卓に追従）
                deckThickness
                );
        int deckCount = m_DeckParent.childCount;
        var targetPositions = CalculateAlignedPositions(
                deckCount,
                m_DeckParent.position,
                transform.TransformDirection(m_AllignDeckDirection),
                deckFanStep);
        // ⚠️ 横へずらすだけだと 52 枚が同じ高さに重なって面がちらつく。
        //    先頭（最初に配る札）が一番上になるよう、山札の位置を底にして厚みぶん積み上げる。
        for (int i = 0; i < deckCount; i++)
        {
            targetPositions[i] += deckUp * (deckThickness * (deckCount - 1 - i));
        }
        Sequence deckSq = DOTween.Sequence();
        for (int i = 0; i < deckCount; i++)
        {
            int value = i;
            _ = deckSq.Join(m_DeckParent.GetChild(value).DOMove(targetPositions[value], 0.5f));
        }

        await TutorialAwait(deckSq.AsyncWaitForCompletion().AsUniTask());

        // 手札リスト・コミュニティカードリストを初期化
        int slotCount = m_PlayerSlots.Count;
        m_PlayerHandCards = new List<GameObject>[slotCount];
        for (int i = 0; i < slotCount; i++)
            m_PlayerHandCards[i] = new List<GameObject>();
        m_CommunityCards = new List<GameObject>();
        m_FoldedSlots = new bool[slotCount];

        // ここでNPC生成
        List<int> npcSlotIndices = new List<int>();  // NPCが配置されるスロットのインデックスを記録
        for (int i = 0; i < m_PlayerSlots.Count; i++)
        {
            if (m_PlayerSlots[i].isNPC)
                npcSlotIndices.Add(i);
        }

        m_SpawnNPCs = new Transform[npcSlotIndices.Count];
        m_NPCNames = new string[npcSlotIndices.Count];
        var npcSpawnTasks = new UniTask[m_SpawnNPCs.Length];
        var npcOps = new AsyncInstantiateOperation<GameObject>[m_SpawnNPCs.Length];

        // 固定の先頭数種だけでなく、登録済みの卓客全種を候補にする。
        int npcPoolStart = 0;
        if (m_NPCCharaSOList != null && m_NPCCharaSOList.Count > 0)
            // 公開された卓IDを使う。外見を山札の内容と結び付けない。
            npcPoolStart = m_NetworkBridge != null && m_NetworkBridge.IsNetworkRound
                ? (int)(m_NetworkBridge.Session.netId % (uint)m_NPCCharaSOList.Count)
                : Random.Range(0, m_NPCCharaSOList.Count);

        for (int i = 0; i < m_SpawnNPCs.Length; i++)
        {
            GameObject prefabToSpawn = null;

            // NPCCharaSOリストから選択（あれば）
            int dataIndex = m_NPCCharaSOList != null && m_NPCCharaSOList.Count > 0
                ? (npcPoolStart + i) % m_NPCCharaSOList.Count : -1;
            if (dataIndex >= 0 && m_NPCCharaSOList[dataIndex] != null)
            {
                var npcCharaSO = m_NPCCharaSOList[dataIndex];
                prefabToSpawn = npcCharaSO.Prefab;
                m_NPCNames[i] = npcCharaSO.Name;

                // PlayerSlotにNPCCharaSOのデータを反映
                int slotIndex = npcSlotIndices[i];
                if (m_NetworkBridge == null || !m_NetworkBridge.IsNetworkRound)
                {
                    m_PlayerSlots[slotIndex].npcStrength = npcCharaSO.Strength;
                    m_PlayerSlots[slotIndex].npcInitialChips = npcCharaSO.InitialChips;
                    m_PlayerSlots[slotIndex].chips = npcCharaSO.InitialChips;
                }
            }
            else
            {
                // フォールバック: 既存のm_NPCPrefabsからランダム選択
                int randomIndex = UnityEngine.Random.Range(0, m_NPCPrefabs.Count);
                prefabToSpawn = m_NPCPrefabs[randomIndex].gameObject;

                // ランダム名前リストから選択
                if (m_RandomNPCNames != null && m_RandomNPCNames.Count > 0)
                {
                    int nameIndex = i % m_RandomNPCNames.Count;
                    m_NPCNames[i] = m_RandomNPCNames[nameIndex];
                }
                else
                {
                    m_NPCNames[i] = $"NPC {i + 1}";
                }
            }

            npcOps[i] = UnityEngine.Object.InstantiateAsync(prefabToSpawn);
            npcSpawnTasks[i] = npcOps[i].ToUniTask(cancellationToken: TutorialCardToken);
        }

        await TutorialAwait(UniTask.WhenAll(npcSpawnTasks));

        // 生成結果の取得と配置
        for (int i = 0; i < npcOps.Length; i++)
        {
            var npcGO = npcOps[i].Result[0];
            // 客NPCは新旧両方のプレハブを使うため、旧NPCCtrlへの依存を持たせない。
            m_SpawnNPCs[i] = npcGO.transform;

            // 客NPCも同じ基準で揃える（プレハブが差し替わっても大きさが揺れないようにする）
            CasinoNpcScale.Apply(npcGO, m_NpcReferenceScale);

            // NPCを対応するスロットの位置に配置
            int slotIndex = npcSlotIndices[i];
            if (slotIndex < m_DefaultCameraPosTrans.Count &&
                m_DefaultCameraPosTrans[slotIndex] != null &&
                m_DefaultCameraPosTransParent != null)
            {
                PlaceNPC(m_SpawnNPCs[i].transform, m_DefaultCameraPosTrans[slotIndex]);
            }

            // 徘徊NPCとの物理接触で動いてしまわないよう固定する
            CasinoNpcPhysicsLock.Apply(npcGO);
        }

        // NPCカメラを生成・配置
        if (m_NPCCameraPrefab != null)
        {
            m_SpawnNPCCameras = new Camera[m_SpawnNPCs.Length];
            var cameraSpawnTasks = new UniTask[m_SpawnNPCs.Length];
            var cameraOps = new AsyncInstantiateOperation<GameObject>[m_SpawnNPCs.Length];

            for (int i = 0; i < m_SpawnNPCs.Length; i++)
            {
                cameraOps[i] = UnityEngine.Object.InstantiateAsync(m_NPCCameraPrefab.gameObject);
                cameraSpawnTasks[i] = cameraOps[i].ToUniTask(cancellationToken: TutorialCardToken);
            }

            await TutorialAwait(UniTask.WhenAll(cameraSpawnTasks));

            for (int i = 0; i < cameraOps.Length; i++)
            {
                var cameraGO = cameraOps[i].Result[0];
                cameraGO.TryGetComponent<Camera>(out m_SpawnNPCCameras[i]);

                if (m_SpawnNPCCameras[i] != null)
                {
                    PlaceNPCCamera(m_SpawnNPCCameras[i].transform, m_SpawnNPCs[i].transform);
                }
            }
        }

        // レンダーテクスチャを生成してカメラに設定
        if (CameraManager.Instance != null && 
            CameraManager.Instance.ModelUICameraCtrl != null && 
            CameraManager.Instance.ModelUICameraCtrl.NPCCameraRenderTextureTemplate != null &&
            m_SpawnNPCCameras != null)
        {
            m_SpawnNPCRenderTextures = new RenderTexture[m_SpawnNPCCameras.Length];
            var rtTemplate = CameraManager.Instance.ModelUICameraCtrl.NPCCameraRenderTextureTemplate;

            for (int i = 0; i < m_SpawnNPCCameras.Length; i++)
            {
                if (m_SpawnNPCCameras[i] != null)
                {
                    // レンダーテクスチャを複製
                    m_SpawnNPCRenderTextures[i] = new RenderTexture(rtTemplate.width, rtTemplate.height, rtTemplate.depth, rtTemplate.format);
                    m_SpawnNPCRenderTextures[i].name = $"NPCCameraRT_{i}";

                    // カメラに設定
                    m_SpawnNPCCameras[i].targetTexture = m_SpawnNPCRenderTextures[i];
                    Debug.Log($"NPCカメラ[{i}]にレンダーテクスチャを設定しました");
                }
            }
        }

        // UIディスプレイを生成・配置
        if (CameraManager.Instance != null && 
            CameraManager.Instance.ModelUICameraCtrl != null && 
            CameraManager.Instance.ModelUICameraCtrl.PokerPlayerUIDisplayPrefab != null &&
            CameraManager.Instance.ModelUICameraCtrl.PlayerUIDisplayGroupParent != null &&
            m_SpawnNPCRenderTextures != null)
        {
            m_SpawnPlayerUIDisplays = new GameObject[m_SpawnNPCRenderTextures.Length];
            var uiSpawnTasks = new UniTask[m_SpawnPlayerUIDisplays.Length];
            var uiOps = new AsyncInstantiateOperation<GameObject>[m_SpawnPlayerUIDisplays.Length];

            var uiPrefab = CameraManager.Instance.ModelUICameraCtrl.PokerPlayerUIDisplayPrefab;
            var uiParent = CameraManager.Instance.ModelUICameraCtrl.PlayerUIDisplayGroupParent;

            for (int i = 0; i < m_SpawnPlayerUIDisplays.Length; i++)
            {
                uiOps[i] = UnityEngine.Object.InstantiateAsync(uiPrefab, uiParent);
                uiSpawnTasks[i] = uiOps[i].ToUniTask(cancellationToken: TutorialCardToken);
            }

            await TutorialAwait(UniTask.WhenAll(uiSpawnTasks));

            // UIを中央揃えで縦整列
            var uiPositions = CalculateAlignedPositions(
                m_SpawnPlayerUIDisplays.Length,
                uiParent.position,
                Vector3.up,
                m_PlayerUIDisplaySpacing);

            for (int i = 0; i < uiOps.Length; i++)
            {
                m_SpawnPlayerUIDisplays[i] = uiOps[i].Result[0];
                m_SpawnPlayerUIDisplays[i].transform.position = uiPositions[i];

                // MeshRendererのマテリアルにレンダーテクスチャを設定
                if (m_SpawnPlayerUIDisplays[i].TryGetComponent<MeshRenderer>(out var meshRenderer))
                {
                    if (meshRenderer.materials.Length > 1 && m_SpawnNPCRenderTextures[i] != null)
                    {
                        meshRenderer.materials[1].SetTexture("_Raw_Tex", m_SpawnNPCRenderTextures[i]);
                        Debug.Log($"UIディスプレイ[{i}]にレンダーテクスチャを設定しました");
                    }
                    else
                    {
                        Debug.LogWarning($"UIディスプレイ[{i}]: マテリアル数が不足しているか、レンダーテクスチャがnullです");
                    }
                }
                else
                {
                    Debug.LogWarning($"UIディスプレイ[{i}]: MeshRendererが見つかりません");
                }
                CameraManager.Instance.UICanvasCtrl.BindGamePokerPlayerPresentation(
                    m_SpawnPlayerUIDisplays[i], m_SpawnNPCRenderTextures[i], i);
            }

            Debug.Log($"{m_SpawnPlayerUIDisplays.Length}個のUIディスプレイを生成・配置しました");
        }

        // ここでディーラーNPCを生成（PlayCardの卓に必ず1体ポップさせる）
        await TutorialAwait(SpawnDealerNpcIfNeeded());

        InitChips();
        m_Pot = 0;
        _ = SetCurrentPotValue();

        int cardIndex = 0;
        // 配札を始める前に手札を登録し、自分のカードの着地点を確定する。
        for (int i = 0; i < slotCount; i++)
        {
            for (int j = 0; j < 2; j++)
            {
                if (cardIndex >= m_SpawnCards.Length) break;
                
                var card = m_SpawnCards[cardIndex];
                card.transform.SetParent(m_HandCardList[i], true);
                m_PlayerHandCards[i].Add(card);

                // プレイヤー自身の手札のみ内容を表示し、NPCの手札は縁だけ見える状態にする
                SetCardContentVisible(card, m_PlayerSlots[i].isLocalPlayer);
                cardIndex++;
            }
        }

        bool localHandDealing = BeginLocalPokerHandPresentation(playerSlotIndex, true);
        Sequence dealSeq = DOTween.Sequence();
        dealSeq.SetLink(gameObject, LinkBehaviour.KillOnDisable);
        bool dealCompleted = false;
        dealSeq.OnComplete(() => dealCompleted = true);
        for (int i = 0; i < slotCount; i++)
        {
            foreach (var card in m_PlayerHandCards[i])
            {
                AudioManager.Instance.PlaySE(SeType.PlayCardCardMove);
                if (localHandDealing && i == playerSlotIndex)
                {
                    _ = dealSeq.Append(m_LocalPokerHandPresentation.CreateDealTween(card.transform, 0.15f));
                    continue;
                }
                // カードをデッキから手札親のローカル(0,0,0)へ移動（順次実行）
                _ = dealSeq.Append(card.transform.DOLocalMove(Vector3.zero, 0.15f));
                _ = dealSeq.Join(card.transform.DOLocalRotateQuaternion(Quaternion.identity, 0.15f));
            }
        }

        // フェーズ1完了を待機
        if (localHandDealing) m_LocalPokerHandPresentation.TrackDealSequence(dealSeq);
        await TutorialAwait(dealSeq.AsyncWaitForCompletion().AsUniTask());
        if (!dealCompleted || !isActiveAndEnabled) return;

        // フェーズ2: 各プレイヤーの手札を広げる（全プレイヤー同時実行）
        Sequence spreadSeq = DOTween.Sequence();
        spreadSeq.SetLink(gameObject, LinkBehaviour.KillOnDisable);
        bool spreadCompleted = false;
        spreadSeq.OnComplete(() => spreadCompleted = true);
        _ = spreadSeq.AppendInterval(0.25f);

        for (int i = 0; i < slotCount; i++)
        {
            if (localHandDealing && i == playerSlotIndex) continue;
            var targetCardPoss = CalculateAlignedPositions(
                2,
                m_HandCardList[i].position,
                m_HandCardList[i].right,
                m_PokerHandCardSpacing * TableScale);

            for (int j = 0; j < m_PlayerHandCards[i].Count; j++)
            {
                var card = m_PlayerHandCards[i][j];
                // 各プレイヤーの手札を同時に広げる
                AudioManager.Instance.PlaySE(SeType.PlayCardCardMove);
                _ = spreadSeq.Join(card.transform.DOMove(targetCardPoss[j], 0.25f));
            }
        }

        // フェーズ2完了を待機
        if (localHandDealing) m_LocalPokerHandPresentation.TrackDealSequence(spreadSeq);
        await TutorialAwait(spreadSeq.AsyncWaitForCompletion().AsUniTask());
        if (!spreadCompleted || !isActiveAndEnabled) return;

        if (localHandDealing) m_LocalPokerHandPresentation?.CompleteDeal();

        // Preflop ベッティング（ブラインドを徴収してから開始）
        m_PokerFlow = PokerFlow.Preflop;
        ShowPokerPhase(m_PokerFlow, TutorialCardToken);
        BeginRoundPresentation(useSeatChips: true);
        (int preflopInitialBet, int[] preflopRoundBets) = PostBlinds();
        bool playerFolded = await TutorialAwait(RunBettingRoundAsync(ui, preflopInitialBet, preflopRoundBets));

        // 早期終了チェック：残り1人だけか？
        if (CheckSingleWinner(ui)) { _ = EndPoker(ui); return; }

        // プレイヤーがFoldした場合：裏で自動進行
        if (playerFolded && (m_NetworkBridge == null || !m_NetworkBridge.IsNetworkRound))
        {
            // 残りのコミュニティカードを配布（アニメーションなし）
            CompleteRemainingCommunityCards(ref cardIndex);

            // 残りのベッティングラウンドを裏で自動進行
            while (m_CommunityCards.Count < 5)
            {
                RunNpcBettingRoundSilently();
                if (CheckSingleWinner(ui)) { _ = EndPoker(ui); return; }
            }

            // Showdown実行
            m_PokerFlow = PokerFlow.Showdown;
            ShowPokerPhase(m_PokerFlow, TutorialCardToken);
            EvaluateShowdownAsync(ui);
            await TutorialAwait(EndPoker(ui));
            return;
        }

        // Flop：コミュニティ3枚
        m_PokerFlow = PokerFlow.Flop;
        ShowPokerPhase(m_PokerFlow, TutorialCardToken);
        cardIndex = await TutorialAwait(DealCommunityCards(3, cardIndex));

        // Flop ベッティング
        playerFolded = await TutorialAwait(RunBettingRoundAsync(ui));
        if (CheckSingleWinner(ui)) { _ =EndPoker(ui); return; }
        if (playerFolded && (m_NetworkBridge == null || !m_NetworkBridge.IsNetworkRound))
        {
            CompleteRemainingCommunityCards(ref cardIndex);
            while (m_CommunityCards.Count < 5)
            {
                RunNpcBettingRoundSilently();
                if (CheckSingleWinner(ui)) { _ = EndPoker(ui); return; }
            }
            m_PokerFlow = PokerFlow.Showdown;
            ShowPokerPhase(m_PokerFlow, TutorialCardToken);
            EvaluateShowdownAsync(ui);
            await TutorialAwait(EndPoker(ui));
            return;
        }

        // Turn：+1枚
        m_PokerFlow = PokerFlow.Turn;
        ShowPokerPhase(m_PokerFlow, TutorialCardToken);
        cardIndex = await TutorialAwait(DealCommunityCards(1, cardIndex, true));

        // Turn ベッティング
        playerFolded = await TutorialAwait(RunBettingRoundAsync(ui));
        if (CheckSingleWinner(ui)) { _ = EndPoker(ui); return; }
        if (playerFolded && (m_NetworkBridge == null || !m_NetworkBridge.IsNetworkRound))
        {
            CompleteRemainingCommunityCards(ref cardIndex);
            RunNpcBettingRoundSilently();
            if (CheckSingleWinner(ui)) { _ = EndPoker(ui); return; }
            m_PokerFlow = PokerFlow.Showdown;
            ShowPokerPhase(m_PokerFlow, TutorialCardToken);
            EvaluateShowdownAsync(ui);
            await TutorialAwait(EndPoker(ui));
            return;
        }

        // River：+1枚
        m_PokerFlow = PokerFlow.River;
        ShowPokerPhase(m_PokerFlow, TutorialCardToken);
        cardIndex = await TutorialAwait(DealCommunityCards(1, cardIndex, true));

        // River ベッティング
        playerFolded = await TutorialAwait(RunBettingRoundAsync(ui));
        if (CheckSingleWinner(ui)) { _ = EndPoker(ui); return; }
        if (playerFolded)
        {
            m_PokerFlow = PokerFlow.Showdown;
            ShowPokerPhase(m_PokerFlow, TutorialCardToken);
            EvaluateShowdownAsync(ui);
            await TutorialAwait(EndPoker(ui));
            return;
        }

        // Showdown
        m_PokerFlow = PokerFlow.Showdown;
        ShowPokerPhase(m_PokerFlow, TutorialCardToken);
        EvaluateShowdownAsync(ui);
        await TutorialAwait(EndPoker(ui));
    }

    /// <summary>ネットワークポーカーの4スロットをRoundSetupから構築する。</summary>
    async UniTask BuildNetworkPokerSlotsAsync(int npcCount, CancellationToken token)
    {
        // ネットワーク時のNPC数は着席者数から決まり、ルールUIの値は使用しない。
        _ = npcCount;
        await BuildNetworkPlayerSlotsAsync(token);
    }

    /// <summary>ネットワークバカラの4スロットをRoundSetupから構築する。</summary>
    async UniTask BuildNetworkBaccaratSlotsAsync(int npcCount, CancellationToken token)
    {
        // ネットワーク時のNPC数は着席者数から決まり、ルールUIの値は使用しない。
        _ = npcCount;
        await BuildNetworkPlayerSlotsAsync(token);
    }

    /// <summary>
    /// ホストが席占有種別とNPC強さを配信し、全クライアントが同一スロットを構築する。
    /// 席indexとプレイヤースロットindexは0〜3で一対一に対応する。
    /// </summary>
    async UniTask BuildNetworkPlayerSlotsAsync(CancellationToken token)
    {
        var session = m_NetworkBridge.Session;
        if (m_NetworkBridge.RunsLocalAuthority)
        {
            var payload = new List<long>(1 + NetworkPlayerSlotCount * 3)
            {
                NetworkPlayerSlotCount
            };

            for (int slot = 0; slot < NetworkPlayerSlotCount; slot++)
                payload.Add((long)session.GetSeat(slot).Occupant);

            for (int slot = 0; slot < NetworkPlayerSlotCount; slot++)
            {
                bool isPlayer = session.GetSeat(slot).Occupant ==
                    SpaceCasino.Network.TableSeatOccupant.LocalOrRemotePlayer;
                payload.Add(isPlayer ? (long)NpcStrength.Normal : Random.Range(0, 5));
            }

            for (int seat = 0; seat < NetworkPlayerSlotCount; seat++)
                payload.Add(seat);

            m_NetworkBridge.PublishRoundSetup(payload.ToArray());
        }

        long[] setup = await m_NetworkBridge.ConsumeRoundSetupAsync(token);
        if (setup.Length < 1 + NetworkPlayerSlotCount * 3)
            throw new InvalidOperationException("プレイカード卓のRoundSetupペイロードが不足しています");

        int cursor = 0;
        int slotCount = Mathf.Clamp((int)setup[cursor++], 1, NetworkPlayerSlotCount);
        var occupants = new SpaceCasino.Network.TableSeatOccupant[NetworkPlayerSlotCount];
        var strengths = new NpcStrength[NetworkPlayerSlotCount];
        var slotBySeat = new int[NetworkPlayerSlotCount];
        for (int i = 0; i < NetworkPlayerSlotCount; i++)
            occupants[i] = (SpaceCasino.Network.TableSeatOccupant)setup[cursor++];
        for (int i = 0; i < NetworkPlayerSlotCount; i++)
            strengths[i] = (NpcStrength)setup[cursor++];
        for (int i = 0; i < NetworkPlayerSlotCount; i++)
            slotBySeat[i] = (int)setup[cursor++];

        m_PlayerSlots.Clear();
        for (int slot = 0; slot < slotCount; slot++)
        {
            int seat = Array.IndexOf(slotBySeat, slot);
            if (seat < 0) seat = slot;
            bool isPlayer = occupants[seat] == SpaceCasino.Network.TableSeatOccupant.LocalOrRemotePlayer;
            bool isLocalPlayer = isPlayer && seat == m_NetworkBridge.LocalSeatIndex;
            m_PlayerSlots.Add(new PlayerSlot
            {
                isLocalPlayer = isLocalPlayer,
                isNPC = !isPlayer,
                isRemotePlayer = isPlayer && !isLocalPlayer,
                remoteName = isPlayer ? session.GetSeat(seat).DisplayName : null,
                npcStrength = strengths[slot],
                npcInitialChips = 1000,
                chips = isPlayer ? 0 : 1000,
            });
        }

        m_NetworkAuthorityOnly = m_NetworkBridge.LocalSeatIndex < 0;

        if (m_NetworkBridge.LocalSeatIndex >= 0)
        {
            m_NetworkBridge.SubmitMyInput(
                SpaceCasino.Network.PlayCardDecisionType.ChipReport,
                new long[] { Mathf.Max(0, m_CharaSO != null ? m_CharaSO.StarChip : 0) });
        }

        // ⚠️ ホストは全リモート席の待ち受けを「1件も await する前に」まとめて張ること。
        // チップ申告はゲスト全員が同時に提出するため、1席ずつ待つとまだ待ち受けを張っていない
        // 席の入力が破棄され（CasinoTableSession.CmdSubmitInput）、その席は30秒のタイムアウト後に
        // 残高0として配信される。0は本人のCharaSOへ書き戻されてオートセーブに乗る。
        var pendingChipReports = m_NetworkBridge.RunsLocalAuthority
            ? new Dictionary<int, UniTask<long[]>>(m_PlayerSlots.Count)
            : null;
        if (pendingChipReports != null)
        {
            for (int slot = 0; slot < m_PlayerSlots.Count; slot++)
            {
                if (m_PlayerSlots[slot].isRemotePlayer)
                    pendingChipReports[slot] = m_NetworkBridge.ServerAwaitRemoteAsync(
                        slot, SpaceCasino.Network.PlayCardDecisionType.ChipReport, token).Preserve();
            }
        }

        for (int slot = 0; slot < m_PlayerSlots.Count; slot++)
        {
            if (!m_PlayerSlots[slot].isLocalPlayer && !m_PlayerSlots[slot].isRemotePlayer)
                continue;

            if (pendingChipReports != null &&
                pendingChipReports.TryGetValue(slot, out UniTask<long[]> pendingReport))
            {
                long[] report = await pendingReport;
                m_NetworkBridge.PublishChipReport(slot, report != null && report.Length > 0 ? report[0] : 0);
            }

            long chips = await m_NetworkBridge.ConsumeChipReportAsync(slot, token);
            m_PlayerSlots[slot].chips = (int)Math.Min(Math.Max(chips, 0L), int.MaxValue);
        }
    }

    /// <summary>
    /// プレイヤーのベットアクション入力を非同期で待機します。
    /// Bet/Raise の場合は BetInputPanel を表示して確定を待ちます。
    /// </summary>
    async UniTask<(BettingAction action, int amount)> WaitForPlayerBettingAsync(ModelUICameraCtrl.PlayCardUI ui, int playerChips)
    {
        var sharedUi = ui.SharedUI;
        var tcs = new UniTaskCompletionSource<BettingAction>();

        RegisterBettingAction(ui.PokerGroup.FoldPanel, BettingAction.Fold, tcs);
        RegisterBettingAction(ui.PokerGroup.CheckPanel, BettingAction.Check, tcs);
        RegisterButtonTooltip(ui.PokerGroup.FoldPanel, m_CasinoTextTable?.FoldTooltip);
        RegisterButtonTooltip(ui.PokerGroup.CheckPanel, m_CasinoTextTable?.CheckTooltip);
        RegisterButtonTooltip(ui.PokerGroup.BetPanel, m_CasinoTextTable?.BetTooltip);
        RegisterButtonTooltip(ui.PokerGroup.CallPanel, m_CasinoTextTable?.CallTooltip);
        RegisterButtonTooltip(ui.PokerGroup.RaisePanel, m_CasinoTextTable?.RaiseTooltip);
        RegisterBettingAction(ui.PokerGroup.BetPanel, BettingAction.Bet, tcs);
        RegisterBettingAction(ui.PokerGroup.CallPanel, BettingAction.Call, tcs);
        RegisterBettingAction(ui.PokerGroup.RaisePanel, BettingAction.Raise, tcs);

        using var shortcutCts = CancellationTokenSource.CreateLinkedTokenSource(CardInputToken);
        MonitorPokerBettingShortcutsAsync(ui.PokerGroup, tcs, shortcutCts.Token).Forget();

        var action = await CardInputAwait(tcs.Task);
        shortcutCts.Cancel();
        AudioManager.Instance.PlaySE(SeType.PlayCardPokerBetAction);

        ClearBettingAction(ui.PokerGroup.FoldPanel);
        ClearBettingAction(ui.PokerGroup.CheckPanel);
        ClearBettingAction(ui.PokerGroup.BetPanel);
        ClearBettingAction(ui.PokerGroup.CallPanel);
        ClearBettingAction(ui.PokerGroup.RaisePanel);

        int amount = 0;
        if (action == BettingAction.Bet || action == BettingAction.Raise)
        {
            // チップが0の場合は最低ベット額を保証できないため、1チップを返す
            if (playerChips <= 0)
            {
                Debug.LogWarning("チップが0のためベットできません");
                return (action, 0);
            }

            sharedUi.NumFieldPanel.TMP.text = "1";

            // 数字キーのみ検知できるようにする
            BeginTextInputCapture();
            // バックスペース監視用のキャンセレーショントークン
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(CardInputToken);

            // バックスペース監視タスクを開始
            MonitorBackspaceAsync(cts.Token).Forget();

            var confirmTcs = new UniTaskCompletionSource<int>();

            UnityAction<BaseEventData> confirm = (data) =>
            {
                if (int.TryParse(sharedUi.NumFieldPanel.TMP.text, out int val))
                    confirmTcs.TrySetResult(Mathf.Clamp(val, 1, playerChips));
                else
                    confirmTcs.TrySetResult(1);
            };

            sharedUi.DecisionButton.TryGetComponent<EventTrigger>(out var decisionTrigger);
            EventTrigger.Entry confirmEntry = new EventTrigger.Entry();
            confirmEntry.eventID = EventTriggerType.PointerClick;
            confirmEntry.callback.AddListener(confirm);
            decisionTrigger.triggers.Add(confirmEntry);
            //ui.ConfirmBetButton.onClick.AddListener(confirm);

            // ここでUI表示（フェードインアニメーション追加）
            await CardInputAwait(CameraManager.Instance.ModelUICameraCtrl.ShowNumInput());

            // 待機
            amount = await CardInputAwait(confirmTcs.Task);

            // ここでUI非表示（フェードアウトアニメーション追加）
            await CardInputAwait(CameraManager.Instance.ModelUICameraCtrl.HideNumInput());

            decisionTrigger.triggers.RemoveAll(entry => entry.eventID == EventTriggerType.PointerClick);
            //ui.ConfirmBetButton.onClick.RemoveListener(confirm);

            // バックスペース監視を停止
            cts.Cancel();
            // イベント解除
            EndTextInputCapture();
        }

        RestorePokerBettingShortcutLabels(ui.PokerGroup);
        return (action, amount);
    }

    /// <summary>
    /// ブラックジャック/バカラ用のベット額入力を非同期で待機します。
    /// 数値入力UIを表示して確定を待ちます。
    /// </summary>
    /// <param name="skipAnimation">trueの場合、フェードアニメーションをスキップして即座に表示/非表示</param>
    /// <param name="allowZero">trueの場合、ベット額0を許可（バカラ用）</param>
    /// <param name="alreadyCommittedChips">他のベット項目に割り当て済みのチップ数</param>
    /// <returns>(cancelled, amount) - cancelledがtrueの場合はキャンセルされた</returns>
    async UniTask<(bool cancelled, int amount)> WaitForPlayerBettingAmountAsync(bool skipAnimation = false, bool allowZero = false, int alreadyCommittedChips = 0)
    {
        var ui = CameraManager.Instance.ModelUICameraCtrl.PlayCard;
        var sharedUi = ui.SharedUI;
        int playerChips = m_CharaSO != null ? m_CharaSO.StarChip : 1000;
        // 他のベット項目に既に割り当て済みのチップ分を差し引いた、この項目に使える残高上限
        playerChips = Mathf.Max(0, playerChips - alreadyCommittedChips);

        // チップが0の場合は最低ベット額を保証できないため、0を返す
        if (playerChips <= 0)
        {
            Debug.LogWarning("チップが0のためベットできません");
            return (false, 0);
        }

        sharedUi.NumFieldPanel.TMP.text = "1";

        // 数字キーのみ検知できるようにする
        BeginTextInputCapture();
        // バックスペース監視用のキャンセレーショントークン
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(CardInputToken);

        // バックスペース監視タスクを開始
        MonitorBackspaceAsync(cts.Token).Forget();

        var decisionTcs = new UniTaskCompletionSource<(bool cancelled, int amount)>();

        UnityAction<BaseEventData> decistion = LocalCardAction(async (data) =>
        {
            await CardInputAwait(UniTask.WaitUntil(() => !CameraManager.Instance.ModelUICameraCtrl.isClickAnimation));
            if (int.TryParse(sharedUi.NumFieldPanel.TMP.text, out int val))
            {
                int minBet = allowZero ? 0 : 1;
                decisionTcs.TrySetResult((false, Mathf.Clamp(val, minBet, playerChips)));
            }
            else
            {
                int defaultBet = allowZero ? 0 : 1;
                decisionTcs.TrySetResult((false, defaultBet));
            }
        });

        UnityAction<BaseEventData> cancel = LocalCardAction(async (data) =>
        {
            await CardInputAwait(UniTask.WaitUntil(() => !CameraManager.Instance.ModelUICameraCtrl.isClickAnimation));
            AudioManager.Instance.PlaySE(SeType.Cancel);
            decisionTcs.TrySetResult((true, 0));
        });

        sharedUi.DecisionButton.TryGetComponent<EventTrigger>(out var decisionTrigger);
        EventTrigger.Entry decistionEntry = decisionTrigger.triggers.Find(e => e.eventID == EventTriggerType.PointerClick);
        if (decistionEntry == null)
        {
            decistionEntry = new EventTrigger.Entry();
            decistionEntry.eventID = EventTriggerType.PointerClick;
            decisionTrigger.triggers.Add(decistionEntry);
        }

        decistionEntry.callback.AddListener(decistion);

        // BetCancelButton の登録
        if (!sharedUi.BetCancelButton.TryGetComponent<EventTrigger>(out var cancelTrigger))
            cancelTrigger = sharedUi.BetCancelButton.AddComponent<EventTrigger>();
        EventTrigger.Entry cancelEntry = cancelTrigger.triggers.Find(e => e.eventID == EventTriggerType.PointerClick);

        if (cancelEntry == null)
        {
            cancelEntry = new EventTrigger.Entry();
            cancelEntry.eventID = EventTriggerType.PointerClick;
            cancelTrigger.triggers.Add(cancelEntry);
        }

        cancelEntry.callback.AddListener(cancel);

        // ここでUI表示（フェードインアニメーション追加）
        await CardInputAwait(UniTask.WaitUntil(() => !CameraManager.Instance.ModelUICameraCtrl.isClickAnimation));
        sharedUi.InputNumParent.gameObject.SetActive(true);

        if (skipAnimation)
        {
            // 即座に表示
            /*
            AllMaterialSetTransparent(sharedUi.NumFieldPanel.MeshR.materials, 1.0f);
            sharedUi.NumFieldPanel.TMP.color = new Color(sharedUi.NumFieldPanel.TMP.color.r, sharedUi.NumFieldPanel.TMP.color.g, sharedUi.NumFieldPanel.TMP.color.b, 1.0f);

            for (int i = 0; i < sharedUi.InputNumButtons.Length; i++)
            {
                AllMaterialSetTransparent(sharedUi.InputNumButtons[i].MeshR.materials, 1.0f);
                sharedUi.InputNumButtons[i].TMP.color = new Color(
                    sharedUi.InputNumButtons[i].TMP.color.r,
                    sharedUi.InputNumButtons[i].TMP.color.g,
                    sharedUi.InputNumButtons[i].TMP.color.b,
                    1.0f);
            }

            AllMaterialSetTransparent(sharedUi.DeleteButton.MeshR.materials, 1.0f);
            sharedUi.DeleteButton.TMP.color = new Color(sharedUi.DeleteButton.TMP.color.r, sharedUi.DeleteButton.TMP.color.g, sharedUi.DeleteButton.TMP.color.b, 1.0f);
            AllMaterialSetTransparent(sharedUi.DecisionButton.MeshR.materials, 1.0f);
            sharedUi.DecisionButton.TMP.color = new Color(sharedUi.DecisionButton.TMP.color.r, sharedUi.DecisionButton.TMP.color.g, sharedUi.DecisionButton.TMP.color.b, 1.0f);

            if (sharedUi.BetCancelButton != null && sharedUi.BetCancelButton.MeshR != null)
            {
                AllMaterialSetTransparent(sharedUi.BetCancelButton.MeshR.materials, 1.0f);
                if (sharedUi.BetCancelButton.TMP != null)
                    sharedUi.BetCancelButton.TMP.color = new Color(sharedUi.BetCancelButton.TMP.color.r, sharedUi.BetCancelButton.TMP.color.g, sharedUi.BetCancelButton.TMP.color.b, 1.0f);
            }
            */
            // 一旦アニメーションありで表示させちゃう
            await CardInputAwait(CameraManager.Instance.ModelUICameraCtrl.ShowNumInput());
        }
        else
        {
            // フェードインアニメーション
            /*
            AllMaterialSetTransparent(sharedUi.NumFieldPanel.MeshR.materials, 0.0f);
            sharedUi.NumFieldPanel.TMP.color = new Color(sharedUi.NumFieldPanel.TMP.color.r, sharedUi.NumFieldPanel.TMP.color.g, sharedUi.NumFieldPanel.TMP.color.b, 0.0f);
            Sequence displaySeq = DOTween.Sequence();
            // 数字表示
            Tween[] numDisplayTw = new Tween[sharedUi.InputNumButtons.Length];
            Tween[] buttontextTw = new Tween[sharedUi.InputNumButtons.Length];
            float displayDura = 0.2f;
            int num = 0;
            for (int i = 0; i < sharedUi.InputNumButtons.Length; i++)
            {
                AllMaterialSetTransparent(sharedUi.InputNumButtons[num].MeshR.materials, 0.0f);
                sharedUi.InputNumButtons[num].TMP.color = new Color(
                    sharedUi.InputNumButtons[num].TMP.color.r,
                    sharedUi.InputNumButtons[num].TMP.color.g,
                    sharedUi.InputNumButtons[num].TMP.color.b,
                    0.0f);
                buttontextTw[num] = sharedUi.InputNumButtons[num].TMP.DOFade(1.0f, displayDura);
                displaySeq.Join(buttontextTw[num]);
                for (int c = 0; c < sharedUi.InputNumButtons[num].MeshR.materials.Length; c++)
                {
                    numDisplayTw[num] = sharedUi.InputNumButtons[num].MeshR.materials[c].DOFade(1, displayDura);
                    displaySeq.Join(numDisplayTw[num]);
                }
                num++;
            }
            // フィールド表示
            for (int c = 0; c < sharedUi.NumFieldPanel.MeshR.materials.Length; c++)
            {
                displaySeq.Join(sharedUi.NumFieldPanel.MeshR.materials[c].DOFade(1.0f, displayDura));
            }
            // その他表示
            for (int c = 0; c < sharedUi.DeleteButton.MeshR.materials.Length; c++)
            {
                displaySeq.Join(sharedUi.DeleteButton.MeshR.materials[c].DOFade(1.0f, displayDura));
            }
            for (int c = 0; c < sharedUi.DecisionButton.MeshR.materials.Length; c++)
            {
                displaySeq.Join(sharedUi.DecisionButton.MeshR.materials[c].DOFade(1.0f, displayDura));
            }
            displaySeq.Join(sharedUi.DeleteButton.TMP.DOFade(1.0f, displayDura));
            displaySeq.Join(sharedUi.DecisionButton.TMP.DOFade(1.0f, displayDura));
            displaySeq.Join(sharedUi.NumFieldPanel.TMP.DOFade(1.0f, displayDura));
            */
            await CardInputAwait(CameraManager.Instance.ModelUICameraCtrl.ShowNumInput());

            // BetCancelButton のフェードイン
            /*
            if (sharedUi.BetCancelButton != null && sharedUi.BetCancelButton.MeshR != null)
            {
                AllMaterialSetTransparent(sharedUi.BetCancelButton.MeshR.materials, 0.0f);
                if (sharedUi.BetCancelButton.TMP != null)
                    sharedUi.BetCancelButton.TMP.color = new Color(sharedUi.BetCancelButton.TMP.color.r, sharedUi.BetCancelButton.TMP.color.g, sharedUi.BetCancelButton.TMP.color.b, 0.0f);

                for (int c = 0; c < sharedUi.BetCancelButton.MeshR.materials.Length; c++)
                {
                    displaySeq.Join(sharedUi.BetCancelButton.MeshR.materials[c].DOFade(1.0f, displayDura));
                }
                if (sharedUi.BetCancelButton.TMP != null)
                    displaySeq.Join(sharedUi.BetCancelButton.TMP.DOFade(1.0f, displayDura));
            }

            await displaySeq.AsyncWaitForCompletion().AsUniTask();
            */
        }

        var result = await CardInputAwait(decisionTcs.Task);

        // ここでUI非表示（フェードアウトアニメーション追加）
        if (skipAnimation)
        {
            // 即座に非表示
            sharedUi.InputNumParent.gameObject.SetActive(false);
        }
        else
        {
            // フェードアウトアニメーション
            /*
            float displayDura = 0.2f;
            Sequence hideSeq = DOTween.Sequence();
            for (int i = 0; i < sharedUi.InputNumButtons.Length; i++)
            {
                hideSeq.Join(sharedUi.InputNumButtons[i].TMP.DOFade(0.0f, displayDura));
                for (int c = 0; c < sharedUi.InputNumButtons[i].MeshR.materials.Length; c++)
                {
                    hideSeq.Join(sharedUi.InputNumButtons[i].MeshR.materials[c].DOFade(0.0f, displayDura));
                }
            }
            for (int c = 0; c < sharedUi.NumFieldPanel.MeshR.materials.Length; c++)
            {
                hideSeq.Join(sharedUi.NumFieldPanel.MeshR.materials[c].DOFade(0.0f, displayDura));
            }
            for (int c = 0; c < sharedUi.DeleteButton.MeshR.materials.Length; c++)
            {
                hideSeq.Join(sharedUi.DeleteButton.MeshR.materials[c].DOFade(0.0f, displayDura));
            }
            for (int c = 0; c < sharedUi.DecisionButton.MeshR.materials.Length; c++)
            {
                hideSeq.Join(sharedUi.DecisionButton.MeshR.materials[c].DOFade(0.0f, displayDura));
            }
            hideSeq.Join(sharedUi.DeleteButton.TMP.DOFade(0.0f, displayDura));
            hideSeq.Join(sharedUi.DecisionButton.TMP.DOFade(0.0f, displayDura));
            hideSeq.Join(sharedUi.NumFieldPanel.TMP.DOFade(0.0f, displayDura));

            // BetCancelButton のフェードアウト
            if (sharedUi.BetCancelButton != null && sharedUi.BetCancelButton.MeshR != null)
            {
                for (int c = 0; c < sharedUi.BetCancelButton.MeshR.materials.Length; c++)
                {
                    hideSeq.Join(sharedUi.BetCancelButton.MeshR.materials[c].DOFade(0.0f, displayDura));
                }
                if (sharedUi.BetCancelButton.TMP != null)
                    hideSeq.Join(sharedUi.BetCancelButton.TMP.DOFade(0.0f, displayDura));
            }

            await hideSeq.AsyncWaitForCompletion().AsUniTask();
            sharedUi.InputNumParent.gameObject.SetActive(false);
            */
            await CardInputAwait(CameraManager.Instance.ModelUICameraCtrl.HideNumInput());
        }

        /*
        decisionTrigger.triggers.RemoveAll(entry => entry.eventID == EventTriggerType.PointerClick);
        if (cancelTrigger != null)
            cancelTrigger.triggers.RemoveAll(entry => entry.eventID == EventTriggerType.PointerClick);
        */

        decistionEntry.callback.RemoveListener(decistion);
        cancelEntry.callback.RemoveListener(cancel);

        // バックスペース監視を停止
        cts.Cancel();
        cts.Dispose();
        // イベント解除
        EndTextInputCapture();
        return result;
    }

    void RegisterButtonAction(GameObject targetObj, UniTaskCompletionSource tcs)
    {
        targetObj.TryGetComponent<EventTrigger>(out EventTrigger trigger);
        if (trigger == null)
            trigger = targetObj.AddComponent<EventTrigger>();

        // 新しいエントリーを作成して登録
        EventTrigger.Entry entry = new EventTrigger.Entry();
        entry.eventID = EventTriggerType.PointerClick;
        entry.callback.AddListener((data) => tcs.TrySetResult());
        trigger.triggers.Add(entry);
    }

    void RemoveButtonAction(GameObject targetObj, UniTaskCompletionSource tcs)
    {
        if (targetObj.TryGetComponent<EventTrigger>(out EventTrigger trigger))
            trigger.triggers.RemoveAll(entry => entry.eventID == EventTriggerType.PointerClick);
    }

    /// <summary>
    /// 【登録用】ベッティング系オブジェクリック時にアクションを送信するイベントをセットします
    /// </summary>
    void RegisterBettingAction(GameObject targetObj, BettingAction action, UniTaskCompletionSource<BettingAction> tcs)
    {
        if (TutorialCards && action != BettingAction.Check && action != BettingAction.Call) return;
        targetObj.TryGetComponent<EventTrigger>(out EventTrigger trigger);
        if (trigger == null)
            trigger = targetObj.AddComponent<EventTrigger>();

        // 新しいエントリーを作成して登録
        EventTrigger.Entry entry = new EventTrigger.Entry();
        entry.eventID = EventTriggerType.PointerClick;
        entry.callback.AddListener((data) =>
        {
            tcs.TrySetResult(action);
        });
        trigger.triggers.Add(entry);
    }

    /// <summary>
    /// 【解除用】ベッティング系オブジェに登録されているクリックイベントを全て削除します
    /// </summary>
    void ClearBettingAction(GameObject targetObj)
    {
        if (!targetObj.TryGetComponent<EventTrigger>(out EventTrigger trigger))
            return;

        // PointerClickのイベントエントリーをリストから全て削除する
        trigger.triggers.RemoveAll(entry => entry.eventID == EventTriggerType.PointerClick);
    }

    async UniTaskVoid MonitorPokerBettingShortcutsAsync(
        ModelUICameraCtrl.PlayCardUI.Porker ui,
        UniTaskCompletionSource<BettingAction> tcs,
        CancellationToken ct)
    {
        try
        {
            bool lastGamepadPresentation = IsPlayCardGamepadActive();
            while (!ct.IsCancellationRequested)
            {
                bool gamepadPresentation = IsPlayCardGamepadActive();
                if (gamepadPresentation != lastGamepadPresentation)
                {
                    ApplyPokerBettingShortcutLabels(ui);
                    lastGamepadPresentation = gamepadPresentation;
                }

                if (TryReadPokerBettingShortcut(ui, out BettingAction action))
                {
                    tcs.TrySetResult(action);
                    return;
                }

                await UniTask.Yield(PlayerLoopTiming.Update, ct);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    bool TryReadPokerBettingShortcut(ModelUICameraCtrl.PlayCardUI.Porker ui, out BettingAction action)
    {
        action = BettingAction.Check;
        if (ui == null)
            return false;

        if (IsPokerActionPanelAvailable(ui.FoldPanel) && WasPokerShortcutPressed(PokerShortcutButton.B))
        {
            action = BettingAction.Fold;
            return true;
        }

        if (IsPokerActionPanelAvailable(ui.CheckPanel) && WasPokerShortcutPressed(PokerShortcutButton.A))
        {
            action = BettingAction.Check;
            return true;
        }

        if (IsPokerActionPanelAvailable(ui.BetPanel) && WasPokerShortcutPressed(PokerShortcutButton.RB))
        {
            action = BettingAction.Bet;
            return true;
        }

        if (IsPokerActionPanelAvailable(ui.CallPanel) && WasPokerShortcutPressed(PokerShortcutButton.X))
        {
            action = BettingAction.Call;
            return true;
        }

        if (IsPokerActionPanelAvailable(ui.RaisePanel) && WasPokerShortcutPressed(PokerShortcutButton.Y))
        {
            action = BettingAction.Raise;
            return true;
        }

        return false;
    }

    enum PokerShortcutButton
    {
        RB,
        RT,
        LT,
        A,
        B,
        X,
        Y
    }

    bool WasPokerShortcutPressed(PokerShortcutButton button)
    {
        for (int i = 0; i < Gamepad.all.Count; i++)
        {
            Gamepad pad = Gamepad.all[i];
            if (pad == null)
                continue;

            switch (button)
            {
                case PokerShortcutButton.RB:
                    if (pad.rightShoulder.wasPressedThisFrame) return true;
                    break;
                case PokerShortcutButton.RT:
                    if (pad.rightTrigger.wasPressedThisFrame) return true;
                    break;
                case PokerShortcutButton.LT:
                    if (pad.leftTrigger.wasPressedThisFrame) return true;
                    break;
                case PokerShortcutButton.A:
                    if (pad.buttonSouth.wasPressedThisFrame) return true;
                    break;
                case PokerShortcutButton.B:
                    if (pad.buttonEast.wasPressedThisFrame) return true;
                    break;
                case PokerShortcutButton.X:
                    if (pad.buttonWest.wasPressedThisFrame) return true;
                    break;
                case PokerShortcutButton.Y:
                    if (pad.buttonNorth.wasPressedThisFrame) return true;
                    break;
            }
        }

        for (int i = 0; i < InputSystem.devices.Count; i++)
        {
            InputDevice device = InputSystem.devices[i];
            if (device is Gamepad || !(device is Joystick))
                continue;

            for (int j = 0; j < device.allControls.Count; j++)
            {
                if (device.allControls[j] is ButtonControl control &&
                    control.wasPressedThisFrame &&
                    IsInputSystemButtonForPokerShortcut(control, button))
                {
                    return true;
                }
            }
        }

        return false;
    }

    bool IsInputSystemButtonForPokerShortcut(ButtonControl control, PokerShortcutButton button)
    {
        switch (button)
        {
            case PokerShortcutButton.RB:
                return IsControlNamedLike(control, "rightShoulder", "right shoulder", "right bumper", "rb", "r1", "button5", "button6");
            case PokerShortcutButton.RT:
                return HasControlUsage(control, "PrimaryTrigger") ||
                       IsControlNamedLike(control, "rightTrigger", "right trigger", "rt", "r2", "button7", "button8");
            case PokerShortcutButton.LT:
                return HasControlUsage(control, "SecondaryTrigger") ||
                       IsControlNamedLike(control, "leftTrigger", "left trigger", "lt", "l2", "button6", "button7");
            case PokerShortcutButton.A:
                return HasControlUsage(control, "Submit") ||
                       HasControlUsage(control, "PrimaryAction") ||
                       IsControlNamedLike(control, "buttonSouth", "a", "cross", "button0", "button1");
            case PokerShortcutButton.B:
                return HasControlUsage(control, "Cancel") ||
                       HasControlUsage(control, "Back") ||
                       IsControlNamedLike(control, "buttonEast", "b", "circle", "button1", "button2");
            case PokerShortcutButton.X:
                return HasControlUsage(control, "SecondaryAction") ||
                       IsControlNamedLike(control, "buttonWest", "x", "square", "button2", "button3");
            case PokerShortcutButton.Y:
                return IsControlNamedLike(control, "buttonNorth", "y", "triangle", "button3", "button4");
            default:
                return false;
        }
    }

    bool HasControlUsage(InputControl control, string usage)
    {
        if (control == null || string.IsNullOrEmpty(usage))
            return false;

        for (int i = 0; i < control.usages.Count; i++)
        {
            if (string.Equals(control.usages[i].ToString(), usage, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    bool IsControlNamedLike(InputControl control, params string[] names)
    {
        if (control == null || names == null)
            return false;

        for (int i = 0; i < names.Length; i++)
        {
            string expected = names[i];
            if (string.IsNullOrEmpty(expected))
                continue;

            if (string.Equals(control.name, expected, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(control.displayName, expected, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(control.shortDisplayName, expected, StringComparison.OrdinalIgnoreCase) ||
                (expected.Length > 2 && ContainsIgnoreCase(control.path, expected)))
            {
                return true;
            }
        }

        return false;
    }

    bool IsPokerActionPanelAvailable(GameObject panel)
    {
        return IsPokerActionPanelAvailable(panel, null);
    }

    bool IsPokerActionPanelAvailable(GameObject panel, List<Transform> plannedActiveTransforms)
    {
        if (panel == null || !panel.activeInHierarchy)
        {
            bool plannedActive = false;
            if (plannedActiveTransforms != null)
            {
                for (int i = 0; i < plannedActiveTransforms.Count; i++)
                {
                    if (plannedActiveTransforms[i] != null && plannedActiveTransforms[i].gameObject == panel)
                    {
                        plannedActive = true;
                        break;
                    }
                }
            }

            if (!plannedActive)
                return false;
        }

        Selectable selectable = panel.GetComponentInChildren<Selectable>(true);
        return selectable == null || selectable.IsInteractable();
    }

    bool IsPlayCardGamepadActive()
    {
        return CameraManager.Instance?.UICanvasCtrl != null &&
               CameraManager.Instance.UICanvasCtrl.IsGamepadActive;
    }

    void ApplyPokerBettingShortcutLabels(ModelUICameraCtrl.PlayCardUI.Porker ui, List<Transform> plannedActiveTransforms = null)
    {
        if (ui == null)
            return;

        bool useGamepadPresentation = IsPlayCardGamepadActive();
        ApplyPokerBettingShortcutLabel(ui.FoldPanel, BettingAction.Fold, "(B)", useGamepadPresentation, plannedActiveTransforms);
        ApplyPokerBettingShortcutLabel(ui.CheckPanel, BettingAction.Check, "(A)", useGamepadPresentation, plannedActiveTransforms);
        ApplyPokerBettingShortcutLabel(ui.BetPanel, BettingAction.Bet, "(RB)", useGamepadPresentation, plannedActiveTransforms);
        ApplyPokerBettingShortcutLabel(ui.CallPanel, BettingAction.Call, "(X)", useGamepadPresentation, plannedActiveTransforms);
        ApplyPokerBettingShortcutLabel(ui.RaisePanel, BettingAction.Raise, "(Y)", useGamepadPresentation, plannedActiveTransforms);
    }

    void ApplyPokerBettingShortcutLabel(
        GameObject panel,
        BettingAction action,
        string shortcut,
        bool useGamepadPresentation,
        List<Transform> plannedActiveTransforms)
    {
        if (panel == null)
            return;

        bool enabled = IsPokerActionPanelAvailable(panel, plannedActiveTransforms);
        string fallbackLabel = GetPokerBettingBaseLabel(action);

        TMP_Text tmp = panel.GetComponentInChildren<TMP_Text>(true);
        if (tmp != null)
        {
            if (!m_PokerBettingOriginalTmpLabels.ContainsKey(tmp))
                m_PokerBettingOriginalTmpLabels[tmp] = StripShortcutPrefix(tmp.text);
            if (!m_PokerBettingOriginalTmpColors.ContainsKey(tmp))
                m_PokerBettingOriginalTmpColors[tmp] = tmp.color;
            if (!m_PokerBettingOriginalTmpAlignments.ContainsKey(tmp))
                m_PokerBettingOriginalTmpAlignments[tmp] = tmp.alignment;

            string baseLabel = string.IsNullOrWhiteSpace(m_PokerBettingOriginalTmpLabels[tmp])
                ? fallbackLabel
                : m_PokerBettingOriginalTmpLabels[tmp];
            string label = enabled && useGamepadPresentation ? $"{shortcut} {baseLabel}" : baseLabel;
            Color originalColor = m_PokerBettingOriginalTmpColors[tmp];
            tmp.text = label;
            tmp.color = originalColor;
            tmp.alignment = useGamepadPresentation ? TextAlignmentOptions.Left : TextAlignmentOptions.Center;
            if (tmp.TryGetComponent<Graphic>(out var graphic))
                PreservePokerBettingSelectableTextColor(panel, graphic, originalColor);
            return;
        }
    }

    void PreservePokerBettingSelectableTextColor(GameObject panel, Graphic textGraphic, Color fixedColor)
    {
        if (panel == null || textGraphic == null)
            return;

        Selectable[] selectables = panel.GetComponentsInChildren<Selectable>(true);
        for (int i = 0; i < selectables.Length; i++)
        {
            Selectable selectable = selectables[i];
            if (selectable == null || selectable.targetGraphic != textGraphic)
                continue;

            ColorBlock colors = selectable.colors;
            colors.normalColor = fixedColor;
            colors.highlightedColor = fixedColor;
            colors.pressedColor = fixedColor;
            colors.selectedColor = fixedColor;
            colors.disabledColor = fixedColor;
            selectable.colors = colors;
            textGraphic.color = fixedColor;
        }
    }

    string GetPokerBettingBaseLabel(BettingAction action)
    {
        switch (action)
        {
            case BettingAction.Fold:
                return "Fold";
            case BettingAction.Check:
                return "Check";
            case BettingAction.Bet:
                return "Bet";
            case BettingAction.Call:
                return "Call";
            case BettingAction.Raise:
                return "Raise";
            default:
                return action.ToString();
        }
    }

    string StripShortcutPrefix(string label)
    {
        if (string.IsNullOrWhiteSpace(label))
            return string.Empty;

        string trimmed = label.Trim();
        if (!trimmed.StartsWith("(", StringComparison.Ordinal))
            return trimmed;

        int closeIndex = trimmed.IndexOf(')');
        if (closeIndex < 0 || closeIndex + 1 >= trimmed.Length)
            return trimmed;

        return trimmed.Substring(closeIndex + 1).TrimStart();
    }

    void RestorePokerBettingShortcutLabels(ModelUICameraCtrl.PlayCardUI.Porker ui)
    {
        if (ui == null)
            return;

        RestorePokerBettingShortcutLabel(ui.FoldPanel);
        RestorePokerBettingShortcutLabel(ui.CheckPanel);
        RestorePokerBettingShortcutLabel(ui.BetPanel);
        RestorePokerBettingShortcutLabel(ui.CallPanel);
        RestorePokerBettingShortcutLabel(ui.RaisePanel);
    }

    void RestorePokerBettingShortcutLabel(GameObject panel)
    {
        if (panel == null)
            return;

        TMP_Text tmp = panel.GetComponentInChildren<TMP_Text>(true);
        if (tmp != null)
        {
            if (m_PokerBettingOriginalTmpLabels.TryGetValue(tmp, out string label))
                tmp.text = label;
            if (m_PokerBettingOriginalTmpColors.TryGetValue(tmp, out Color color))
                tmp.color = color;
            if (m_PokerBettingOriginalTmpAlignments.TryGetValue(tmp, out TextAlignmentOptions alignment))
                tmp.alignment = alignment;
            return;
        }
    }

    void BeginTextInputCapture()
    {
        Keyboard keyboard = Keyboard.current;
        if (keyboard == null)
        {
            StopTextInputCapture();
            return;
        }

        if (m_TextInputKeyboard != keyboard)
        {
            StopTextInputCapture();
            m_TextInputKeyboard = keyboard;
        }

        if (m_TextInputCaptureCount == 0)
        {
            // Clear any legacy duplicate registration before adding the single managed handler.
            for (int i = 0; i < 4; i++)
                m_TextInputKeyboard.onTextInput -= OnTextInput;

            m_TextInputKeyboard.onTextInput += OnTextInput;
        }

        m_TextInputCaptureCount++;
    }

    void EndTextInputCapture()
    {
        if (m_TextInputCaptureCount <= 0)
            return;

        m_TextInputCaptureCount--;
        if (m_TextInputCaptureCount == 0)
            StopTextInputCapture();
    }

    void StopTextInputCapture()
    {
        if (m_TextInputKeyboard != null)
        {
            for (int i = 0; i < 4; i++)
                m_TextInputKeyboard.onTextInput -= OnTextInput;
        }

        m_TextInputKeyboard = null;
        m_TextInputCaptureCount = 0;
    }

    bool TryGetActiveTextInputField(out TMP_Text textField)
    {
        textField = null;

        ModelUICameraCtrl model = CameraManager.Instance != null
            ? CameraManager.Instance.ModelUICameraCtrl
            : null;
        ModelUICameraCtrl.PlayCardUI.SharedGameUI sharedUi = model?.PlayCard?.SharedUI;
        if (sharedUi == null || sharedUi.InputNumGroup == null ||
            !sharedUi.InputNumGroup.gameObject.activeInHierarchy ||
            sharedUi.InputNumGroup.Alpha <= 0.01f ||
            sharedUi.NumFieldPanel == null)
        {
            return false;
        }

        textField = sharedUi.NumFieldPanel.TMP;
        return textField != null && textField.gameObject.activeInHierarchy;
    }

    void OnTextInput(char c)
    {
        const int maxLength = 11;
        if (m_TextInputCaptureCount <= 0 || !char.IsDigit(c) ||
            !TryGetActiveTextInputField(out TMP_Text textField))
        {
            return;
        }

        string currentText = textField.text ?? string.Empty;
        if (currentText.Length < maxLength)
        {
            textField.text = currentText + c;
            AudioManager.Instance.PlaySE(SeType.TypingSound);
        }
    }
    /// <summary>
    /// バックスペースの入力を監視してテキストを削除します
    /// </summary>
    async UniTaskVoid MonitorBackspaceAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            if (Keyboard.current != null && Keyboard.current.backspaceKey.wasPressedThisFrame &&
                TryGetActiveTextInputField(out TMP_Text textField))
            {
                string currentText = textField.text ?? string.Empty;
                if (currentText.Length > 0)
                {
                    textField.text = currentText.Substring(0, currentText.Length - 1);
                    AudioManager.Instance.PlaySE(SeType.TypingSound);
                }
            }

            await UniTask.Yield(ct);
        }
    }
    /// <summary>
    /// 全席のベッティングを順番に処理します。ローカルプレイヤーがフォールドした場合 true を返します。
    /// Raise/Betがあった場合、全員が同じベット額になるまでループを続けます。
    /// </summary>
    async UniTask<bool> RunBettingRoundAsync(ModelUICameraCtrl.PlayCardUI.Porker ui, int initialBet = 0, int[] initialRoundBets = null)
    {
        m_CurrentBet = initialBet;
        m_RoundBets = initialRoundBets ?? new int[m_PlayerSlots.Count];
        bool playerFolded = false;

        // 各プレイヤーがアクション済みかどうかを追跡
        bool[] hasActed = new bool[m_PlayerSlots.Count];

        // オールイン済み（チップ0だがFoldしていない）のプレイヤーは既にアクション済みとしてマーク
        for (int i = 0; i < m_PlayerSlots.Count; i++)
        {
            if (!m_FoldedSlots[i] && m_PlayerSlots[i].chips <= 0)
            {
                hasActed[i] = true;
                Debug.Log($"Player {i}: チップ0のためオールイン扱い（ラウンドスキップ）");
            }
        }

        while (true)
        {
            bool allDone = true;
            bool noBetPhase = (m_CurrentBet == 0);

            for (int i = 0; i < m_PlayerSlots.Count; i++)
            {
                if (m_FoldedSlots[i]) continue;

                // オールイン済みはラウンドベット額が0のままなので m_CurrentBet と一致しない場合があるが
                // ベットの追加支払い不要のためスキップ（チップ0かつアクション済み）
                if (m_PlayerSlots[i].chips <= 0 && hasActed[i]) continue;

                // 既にアクション済みで、ベット額が現在の最高額と一致している場合はスキップ
                if (hasActed[i] && m_RoundBets[i] == m_CurrentBet) continue;

                // まだアクションが必要なプレイヤーがいる
                allDone = false;
                hasActed[i] = true;

                var slot = m_PlayerSlots[i];
                BettingAction action;
                int betAmount = 0;
                bool isNetwork = m_NetworkBridge != null && m_NetworkBridge.IsNetworkRound;

                if (slot.isLocalPlayer)
                {
                    // UpdateChipUI(ui, slot.chips);
                    //ui.BettingRoundGroup.gameObject.SetActive(true);
                    await TutorialAwait(SetBettingButtons(ui, noBetPhase, slot.chips));
                    bool detachedInput = isNetwork && m_NetworkBridge.Session.DetachedAuthorityEnabled;
                    action = default;
                    if (detachedInput)
                        await CollectDetachedCardInputAsync(SpaceCasino.Network.PlayCardDecisionType.PokerAction,
                            () => WaitForPlayerBettingAsync(CameraManager.Instance.ModelUICameraCtrl.PlayCard, slot.chips),
                            result => new long[] { (long)result.action, result.amount }, TutorialCardToken);
                    else
                    {
                        if (isNetwork) m_NetworkBridge.PrepareMyInput(SpaceCasino.Network.PlayCardDecisionType.PokerAction);
                        (action, betAmount) = await TutorialAwait(WaitForPlayerBettingAsync(CameraManager.Instance.ModelUICameraCtrl.PlayCard, slot.chips));
                    }

                    // BettingRoundParentをフェードアウトして非表示
                    // await AllMaterialDOFade(ui.BettingRoundParent.GetComponentsInChildren<MeshRenderer>().SelectMany(mr => mr.materials).ToArray(), 0.0f);
                    //ui.BettingRoundGroup.gameObject.SetActive(false);
                    await TutorialAwait(CameraManager.Instance.ModelUICameraCtrl.HideGroup(ui.BettingRoundGroup));
                    CameraManager.Instance.UICanvasCtrl.HideButtonTooltip();

                    if (isNetwork)
                    {
                        if (!detachedInput) m_NetworkBridge.SubmitMyInput(
                            SpaceCasino.Network.PlayCardDecisionType.PokerAction,
                            new long[] { (long)action, betAmount });
                        long[] confirmed = await TutorialAwait(m_NetworkBridge.ConsumePokerActionAsync(
                            i, TutorialCardToken));
                        action = (BettingAction)confirmed[0];
                        betAmount = (int)confirmed[1];
                    }
                }
                else if (isNetwork && slot.isRemotePlayer)
                {
                    if (m_NetworkBridge.RunsLocalAuthority)
                    {
                        long[] input = await TutorialAwait(m_NetworkBridge.ServerAwaitRemoteAsync(
                            i,
                            SpaceCasino.Network.PlayCardDecisionType.PokerAction,
                            TutorialCardToken));
                        long[] resolved = input ?? BuildNpcPokerActionPayload(slot, noBetPhase);
                        m_NetworkBridge.PublishPokerAction(i, resolved);
                    }

                    long[] confirmed = await TutorialAwait(m_NetworkBridge.ConsumePokerActionAsync(
                        i, TutorialCardToken));
                    action = (BettingAction)confirmed[0];
                    betAmount = (int)confirmed[1];
                    Debug.Log($"リモートプレイヤー[{slot.remoteName}] → {action} (bet: {betAmount})");
                }
                else if (isNetwork)
                {
                    if (m_NetworkBridge.RunsLocalAuthority)
                        m_NetworkBridge.PublishPokerAction(i, BuildNpcPokerActionPayload(slot, noBetPhase));

                    long[] confirmed = await TutorialAwait(m_NetworkBridge.ConsumePokerActionAsync(
                        i, TutorialCardToken));
                    action = (BettingAction)confirmed[0];
                    betAmount = (int)confirmed[1];
                }
                else
                {
                    action = DecideNpcAction(slot, noBetPhase);
                    if (action == BettingAction.Bet || action == BettingAction.Raise)
                        betAmount = DecideNpcBetAmount(slot);
                    Debug.Log($"NPC[{i}] → {action} (bet: {betAmount})");
                }

                string actionMessage = action switch
                {
                    BettingAction.Fold => "Fold",
                    BettingAction.Check => "Check",
                    BettingAction.Bet => $"Bet {betAmount}",
                    BettingAction.Call => "Call",
                    BettingAction.Raise => $"Raise {betAmount}",
                    _ => ""
                };

                if (!string.IsNullOrEmpty(actionMessage))
                {
                    // 吹き出しを表示
                    await TutorialAwait(ShowSpeechBubbleAsync(i, actionMessage, 0.5f));
                }

                switch (action)
                {
                    case BettingAction.Fold:
                        m_FoldedSlots[i] = true;
                        await TutorialAwait(FoldCardsAnimationAsync(i, false)); // 常に裏面
                        if (slot.isLocalPlayer) playerFolded = true;
                        if (isNetwork && m_FoldedSlots.Count(folded => !folded) == 1)
                            return playerFolded;
                        break;

                    case BettingAction.Bet:
                    {
                        // チップが0の場合はスキップ
                        if (slot.chips <= 0)
                        {
                            Debug.LogWarning($"Player {i}: チップが0のためBetできません（Check扱い）");
                            break;
                        }

                        int actual = Mathf.Clamp(betAmount, 1, slot.chips);
                        slot.chips -= actual;
                        m_RoundBets[i] = actual;
                        m_Pot += actual;
                        m_CurrentBet = actual;

                        // プレイヤーの場合、CharaSOにリアルタイム反映
                        if (slot.isLocalPlayer)
                        {
                            SaveChipsToCharaSO();
                            _ = CameraManager.Instance.ModelUICameraCtrl.SetCurrentChipsHeldValue();
                            _ = CameraManager.Instance.UICanvasCtrl.SetPokerChipsTMP(slot.chips);
                        }

                        // アニメーション
                        _ = SetCurrentPotValue();

                        // Betしたので、他のプレイヤーのアクション状態をリセット
                        for (int j = 0; j < hasActed.Length; j++)
                            if (j != i) hasActed[j] = false;
                        break;
                    }

                    case BettingAction.Call:
                    {
                        // チップが0の場合はスキップ
                        if (slot.chips <= 0)
                        {
                            Debug.LogWarning($"Player {i}: チップが0のためCallできません");
                            break;
                        }

                        int callNeeded = Mathf.Min(m_CurrentBet - m_RoundBets[i], slot.chips);
                        slot.chips -= callNeeded;
                        m_RoundBets[i] += callNeeded;
                        m_Pot += callNeeded;

                        // プレイヤーの場合、CharaSOにリアルタイム反映
                        if (slot.isLocalPlayer)
                        {
                            SaveChipsToCharaSO();
                            _ = CameraManager.Instance.ModelUICameraCtrl.SetCurrentChipsHeldValue();
                            _ = CameraManager.Instance.UICanvasCtrl.SetPokerChipsTMP(slot.chips);
                        }

                        // アニメーション
                        _ = SetCurrentPotValue();
                        break;
                    }

                    case BettingAction.Raise:
                    {
                        // チップが0の場合はスキップ
                        if (slot.chips <= 0)
                        {
                            Debug.LogWarning($"Player {i}: チップが0のためRaiseできません（Check扱い）");
                            break;
                        }

                        int callPart = m_CurrentBet - m_RoundBets[i];
                        int raisePart = Mathf.Max(1, betAmount);
                        int total = Mathf.Min(callPart + raisePart, slot.chips);
                        slot.chips -= total;
                        m_RoundBets[i] += total;
                        m_Pot += total;
                        m_CurrentBet = m_RoundBets[i];

                        // プレイヤーの場合、CharaSOにリアルタイム反映
                        if (slot.isLocalPlayer)
                        {
                            SaveChipsToCharaSO();
                            _ = CameraManager.Instance.ModelUICameraCtrl.SetCurrentChipsHeldValue();
                            _ = CameraManager.Instance.UICanvasCtrl.SetPokerChipsTMP(slot.chips);
                        }

                        // Raiseしたので、他のプレイヤーのアクション状態をリセット
                        for (int j = 0; j < hasActed.Length; j++)
                            if (j != i) hasActed[j] = false;
                        break;
                    }
                    // Check: チップ移動なし
                }

                _ = SetCurrentPotValue();
            }

            // 全員がアクション完了していればループ終了
            if (allDone) break;
        }

        return playerFolded;
    }

    /// <summary>
    /// NPC用の吹き出しを表示します（m_SpawnPlayerUIDisplaysの子オブジェクトを使用）
    /// </summary>
    /// <param name="slotIndex">プレイヤースロットのインデックス</param>
    /// <param name="message">表示するメッセージ</param>
    /// <param name="duration">表示時間（秒）</param>
    async UniTask ShowSpeechBubbleAsync(int slotIndex, string message, float? duration = 0.5f)
    {
        var slot = m_PlayerSlots[slotIndex];

        if (slot.isRemotePlayer)
        {
            if (m_SpeechBubblePrefab == null || slotIndex < 0 || slotIndex >= m_HandCardList.Count ||
                m_HandCardList[slotIndex] == null)
                return;

            Transform anchor = m_HandCardList[slotIndex];
            SpeechBubble remoteBubble = Instantiate(
                m_SpeechBubblePrefab, anchor.position, anchor.rotation, transform);
            string displayName = string.IsNullOrEmpty(slot.remoteName) ? "Remote Player" : slot.remoteName;
            remoteBubble.SetMessage($"{displayName}: {message}");
            remoteBubble.ActiveSpeechBubble();
            try
            {
                int displayIndex = m_SpawnPlayerUIDisplays?.Length ?? 0;
                for (int i = 0; i < slotIndex; i++)
                    if (m_PlayerSlots[i].isRemotePlayer) displayIndex++;
                CameraManager.Instance.UICanvasCtrl.BindGamePokerPlayerPresentation(
                    remoteBubble.gameObject, null, displayIndex);
                await remoteBubble.Show(transform.right, duration);
            }
            finally
            {
                if (remoteBubble != null) Destroy(remoteBubble.gameObject);
            }
            return;
        }

        // ローカルプレイヤーの場合は吹き出しを表示しない
        if (!slot.isNPC)
            return;

        // NPCインデックスを取得
        int npcIndex = GetNPCIndexFromSlotIndex(slotIndex);
        if (npcIndex < 0 || npcIndex >= m_SpawnPlayerUIDisplays.Length)
        {
            Debug.LogWarning($"ShowSpeechBubbleAsync: Invalid NPC index {npcIndex} for slot {slotIndex}");
            return;
        }

        // UIディスプレイの子オブジェクト（0番目）を取得
        var uiDisplay = m_SpawnPlayerUIDisplays[npcIndex];
        if (uiDisplay == null || uiDisplay.transform.childCount == 0)
        {
            Debug.LogWarning($"ShowSpeechBubbleAsync: UIディスプレイ[{npcIndex}]に子オブジェクトがありません");
            return;
        }

        Transform speechBubbleTransform = uiDisplay.transform.GetChild(0);
        if (speechBubbleTransform == null)
        {
            Debug.LogWarning($"ShowSpeechBubbleAsync: UIディスプレイ[{npcIndex}]の子オブジェクト0番目が見つかりません");
            return;
        }

        // SpeechBubbleコンポーネントを取得
        if (!speechBubbleTransform.TryGetComponent<SpeechBubble>(out var bubble))
        {
            Debug.LogWarning($"ShowSpeechBubbleAsync: UIディスプレイ[{npcIndex}]の子オブジェクトにSpeechBubbleコンポーネントがありません");
            return;
        }

        // 吹き出しを表示
        bubble.SetMessage(message);
        bubble.ActiveSpeechBubble();
        await bubble.Show(Vector3.right, duration.Value);
        bubble.InactiveSpeechBubble();
    }

    /// <summary>
    /// スロットインデックスから対応するNPCインデックスを取得します
    /// </summary>
    int GetNPCIndexFromSlotIndex(int slotIndex)
    {
        int npcCount = 0;
        for (int i = 0; i < m_PlayerSlots.Count; i++)
        {
            if (m_PlayerSlots[i].isNPC)
            {
                if (i == slotIndex)
                    return npcCount;
                npcCount++;
            }
        }
        return -1;
    }

    /// <summary>
    /// プレイヤーの手札をフォールド位置に移動させるアニメーションを実行します。
    /// </summary>
    /// <param name="playerIndex">プレイヤーのインデックス</param>
    /// <param name="showFace">true: 表面、false: 裏面</param>
    async UniTask FoldCardsAnimationAsync(int playerIndex, bool showFace)
    {
        if (playerIndex < 0 || playerIndex >= m_PlayerHandCards.Length) return;
        if (playerIndex >= m_HandDropCardChildList.Count || m_HandDropCardChildList[playerIndex] == null) return;

        var handCards = m_PlayerHandCards[playerIndex];
        if (handCards == null || handCards.Count == 0) return;

        Transform dropCardChild = m_HandDropCardChildList[playerIndex];

        // カードの回転を決定（showFace: 表面 = -90, 裏面 = 90）
        float targetRotationX = showFace ? -90f : 90f;
        Vector3 targetRotation = new Vector3(targetRotationX, m_HandDropCardRotation.y, m_HandDropCardRotation.z);

        // CalculateAlignedPositions で中央揃えの配置位置を計算（ローカル座標）
        var targetPositions = CalculateAlignedPositions(
            handCards.Count,
            Vector3.zero,
            Vector3.right,
            m_FoldCardSpacing);

        Sequence foldSeq = DOTween.Sequence();

        for (int j = 0; j < handCards.Count; j++)
        {
            var card = handCards[j];
            if (card == null) continue;

            // カードの親を変更
            card.transform.SetParent(dropCardChild, true);

            // アニメーション（常に同時移動）
            AudioManager.Instance.PlaySE(SeType.PlayCardCardMove);
            _ = foldSeq.Join(card.transform.DOLocalMove(targetPositions[j], m_FoldAnimationDuration));
            _ = foldSeq.Join(card.transform.DOLocalRotate(targetRotation, m_FoldAnimationDuration));
        }

        await foldSeq.AsyncWaitForCompletion().AsUniTask();
    }

    /// <summary>
    /// プレイヤーの手札を即座にフォールド位置に移動します（アニメーションなし・同期版）。
    /// </summary>
    /// <param name="playerIndex">プレイヤーのインデックス</param>
    /// <param name="showFace">true: 表面、false: 裏面</param>
    void FoldCardsImmediately(int playerIndex, bool showFace)
    {
        if (playerIndex < 0 || playerIndex >= m_PlayerHandCards.Length) return;
        if (playerIndex >= m_HandDropCardChildList.Count || m_HandDropCardChildList[playerIndex] == null) return;

        var handCards = m_PlayerHandCards[playerIndex];
        if (handCards == null || handCards.Count == 0) return;

        Transform dropCardChild = m_HandDropCardChildList[playerIndex];

        // カードの回転を決定（showFace: 表面 = -90, 裏面 = 90）
        float targetRotationX = showFace ? -90f : 90f;
        Vector3 targetRotation = new Vector3(targetRotationX, m_HandDropCardRotation.y, m_HandDropCardRotation.z);

        // CalculateAlignedPositions で中央揃えの配置位置を計算（ローカル座標）
        var targetPositions = CalculateAlignedPositions(
            handCards.Count,
            Vector3.zero,
            Vector3.right,
            m_FoldCardSpacing);

        for (int j = 0; j < handCards.Count; j++)
        {
            var card = handCards[j];
            if (card == null) continue;

            // カードの親を変更
            card.transform.SetParent(dropCardChild, true);

            // アニメーションなしで即座に移動・回転
            card.transform.localPosition = targetPositions[j];
            card.transform.localRotation = Quaternion.Euler(targetRotation);
        }
    }

    /// <summary>
    /// NPCの強度に応じたベットアクションを確率で決定します。
    /// チップが0の場合は強制的にFoldを返します。
    /// </summary>
    BettingAction DecideNpcAction(PlayerSlot slot, bool noBetPhase)
    {
        if (TutorialCards) return noBetPhase ? BettingAction.Check : BettingAction.Call;
        // チップが0の場合は強制Fold
        if (slot.chips <= 0)
            return BettingAction.Fold;

        float foldWeight, passiveWeight;

        switch (slot.npcStrength)
        {
            case NpcStrength.VeryEasy:
                foldWeight = 0.40f; passiveWeight = 0.45f; break;
            case NpcStrength.Easy:
                foldWeight = 0.30f; passiveWeight = 0.50f; break;
            case NpcStrength.Hard:
                foldWeight = 0.10f; passiveWeight = 0.40f; break;
            case NpcStrength.VeryHard:
                foldWeight = 0.05f; passiveWeight = 0.25f; break;
            default: // Normal
                foldWeight = 0.20f; passiveWeight = 0.50f; break;
        }

        float roll = Random.value;
        if (roll < foldWeight)
            return BettingAction.Fold;
        if (roll < foldWeight + passiveWeight)
            return noBetPhase ? BettingAction.Check : BettingAction.Call;
        return noBetPhase ? BettingAction.Bet : BettingAction.Raise;
    }

    /// <summary>
    /// プリフロップ開始前にスモールブラインド・ビッグブラインドを徴収する。
    /// 固定シート（0番人=SB, 1番人=BB）。戻り値はベッティングラウンドの初期状態。
    /// </summary>
    (int currentBet, int[] roundBets) PostBlinds()
    {
        int[] roundBets = new int[m_PlayerSlots.Count];
        if (m_PlayerSlots.Count < 2)
            return (0, roundBets);

        int sbIndex = 0;
        int bbIndex = 1;

        roundBets[sbIndex] = PostBlind(sbIndex, m_SmallBlindAmount);
        roundBets[bbIndex] = PostBlind(bbIndex, m_BigBlindAmount);

        _ = SetCurrentPotValue();
        return (roundBets[bbIndex], roundBets);
    }

    /// <summary>
    /// 指定シートから所持チップを上限にブラインドを徴収し、実際に徴収した額を返す
    /// （所持チップがブラインド額に満たない場合はオールイン扱いで全額徴収）。
    /// </summary>
    int PostBlind(int slotIndex, int amount)
    {
        var slot = m_PlayerSlots[slotIndex];
        int actual = Mathf.Clamp(amount, 0, slot.chips);
        slot.chips -= actual;
        m_Pot += actual;

        if (slot.isLocalPlayer)
        {
            SaveChipsToCharaSO();
            _ = CameraManager.Instance.ModelUICameraCtrl.SetCurrentChipsHeldValue();
            _ = CameraManager.Instance.UICanvasCtrl.SetPokerChipsTMP(slot.chips);
        }

        return actual;
    }

    void ShowBaccaratCardAreaLabels()
    {
        if (m_BaccaratPlayerLabel != null)
        {
            m_BaccaratPlayerLabel.text = GetLocalizedSD(m_CasinoTextTable?.BaccaratPlayerTooltip, "PLAYER");
            m_BaccaratPlayerLabel.gameObject.SetActive(true);
        }
        if (m_BaccaratBankerLabel != null)
        {
            m_BaccaratBankerLabel.text = GetLocalizedSD(m_CasinoTextTable?.BaccaratBankerTooltip, "BANKER");
            m_BaccaratBankerLabel.gameObject.SetActive(true);
        }
    }

    void HideBaccaratCardAreaLabels()
    {
        if (m_BaccaratPlayerLabel != null) m_BaccaratPlayerLabel.gameObject.SetActive(false);
        if (m_BaccaratBankerLabel != null) m_BaccaratBankerLabel.gameObject.SetActive(false);
    }

    /// <summary>
    /// ゲーム開始時に全席のチップを初期化します。
    /// ローカルプレイヤーは前ゲームから引継ぎ（chips <= 0の場合のみCharaSO.StarChipから復元）
    /// NPCは毎ゲーム強制的にnpcInitialChipsでリセット
    /// </summary>
    void InitChips()
    {
        for (int i = 0; i < m_PlayerSlots.Count; i++)
        {
            var slot = m_PlayerSlots[i];

            if (!slot.isLocalPlayer && !slot.isRemotePlayer)
            {
                // NPCは毎ゲーム強制リセット
                slot.chips = slot.npcInitialChips;
            }
            else if (slot.chips <= 0)
            {
                // プレイヤーはチップ0時のみCharaSOから復元
                slot.chips = m_CharaSO != null ? m_CharaSO.StarChip : 1000;
            }
        }
    }

    /// <summary>
    /// Step⑥-③：ローカルプレイヤーのチップを CharaSO.StarChip に書き戻します（複数ラウンド後に保存、後で変更可能）
    /// </summary>
    void SaveChipsToCharaSO()
    {
        if (m_CharaSO == null) return;
        for (int i = 0; i < m_PlayerSlots.Count; i++)
        {
            if (m_PlayerSlots[i].isLocalPlayer)
            {
                if (!SpaceCasino.UI.TutorialCasino.SyncTableBalance(this, m_PlayerSlots[i].chips))
                    m_CharaSO.StarChip = m_PlayerSlots[i].chips;
                Debug.Log($"CharaSO.StarChip に {m_PlayerSlots[i].chips} チップを保存しました");
                return;
            }
        }
    }

    /// <summary>
    /// NPCのベット/レイズ額を強度に応じて決定します。
    /// </summary>
    int DecideNpcBetAmount(PlayerSlot slot)
    {
        float ratio = slot.npcStrength switch
        {
            NpcStrength.VeryEasy => Random.Range(0.05f, 0.15f),
            NpcStrength.Easy     => Random.Range(0.10f, 0.20f),
            NpcStrength.Hard     => Random.Range(0.25f, 0.45f),
            NpcStrength.VeryHard => Random.Range(0.40f, 0.70f),
            _                    => Random.Range(0.15f, 0.30f),
        };
        return Mathf.Max(1, (int)(slot.chips * ratio));
    }

    /// <summary>NPCの既存ポーカーAI判断をDecisionペイロードへ変換する。</summary>
    long[] BuildNpcPokerActionPayload(PlayerSlot slot, bool noBetPhase)
    {
        BettingAction action = DecideNpcAction(slot, noBetPhase);
        int amount = (action == BettingAction.Bet || action == BettingAction.Raise)
            ? DecideNpcBetAmount(slot)
            : 0;
        return new long[] { (long)action, amount };
    }

    /// <summary>
    /// フェーズに応じてベットボタンの表示を切り替えます。
    /// noBetPhase=true  → Check / Bet / Fold
    /// noBetPhase=false → Call / Raise / Fold
    /// チップが0の場合、Bet/Call/Raiseボタンは無効化されます。
    /// </summary>
    async UniTask SetBettingButtons(ModelUICameraCtrl.PlayCardUI.Porker ui, bool noBetPhase, int playerChips)
    {
        bool canBet = playerChips > 0;
        RestorePokerBettingPanelDefaultScales(ui);

        // フェードインアニメーション
        ui.BettingRoundGroup.Alpha = 1.0f;

        ui.CheckPanel.SetActive(false);
        ui.BetPanel.SetActive(false);
        ui.CallPanel.SetActive(false);
        ui.RaisePanel.SetActive(false);
        ui.FoldPanel.SetActive(false);

        var transforms = new List<Transform>();
        transforms.Add(ui.FoldPanel.transform);
        if (!noBetPhase && canBet) transforms.Add(ui.RaisePanel.transform);
        if (!noBetPhase && canBet) transforms.Add(ui.CallPanel.transform);
        if (noBetPhase && canBet) transforms.Add(ui.BetPanel.transform);
        if (noBetPhase) transforms.Add(ui.CheckPanel.transform);

        if (TutorialCards)
            transforms.RemoveAll(t => t != (noBetPhase ? ui.CheckPanel.transform : ui.CallPanel.transform));

        AlignObjectsCentered(
            transforms,
            ui.BettingRoundGroup.transform.position,
            Vector3.up, 3.0f);

        ApplyPokerBettingShortcutLabels(ui, transforms);
        ui.BettingRoundGroup.gameObject.SetActive(true);
        await TutorialAwait(CameraManager.Instance.ModelUICameraCtrl.ShowBettingRoundAnimation(transforms.ToArray()));
        ApplyPokerBettingShortcutLabels(ui);
        //await CameraManager.Instance.ModelUICameraCtrl.ShowGroup(ui.BettingRoundGroup);
    }

    void RestorePokerBettingPanelDefaultScales(ModelUICameraCtrl.PlayCardUI.Porker ui)
    {
        if (ui == null)
            return;

        RestorePokerBettingPanelDefaultScale(ui.FoldPanel);
        RestorePokerBettingPanelDefaultScale(ui.CheckPanel);
        RestorePokerBettingPanelDefaultScale(ui.BetPanel);
        RestorePokerBettingPanelDefaultScale(ui.CallPanel);
        RestorePokerBettingPanelDefaultScale(ui.RaisePanel);
    }

    void RestorePokerBettingPanelDefaultScale(GameObject panel)
    {
        Transform target = panel != null ? panel.transform : null;
        if (target == null)
            return;

        if (!m_PokerBettingPanelDefaultScales.ContainsKey(target))
            m_PokerBettingPanelDefaultScales[target] = target.localScale;

        target.DOKill();
        target.localScale = m_PokerBettingPanelDefaultScales[target];
    }

    /// <summary>
    /// m_SpawnCards から count 枚をコミュニティカードとして配ります。
    /// </summary>
    /// <param name="count">配るカードの枚数</param>
    /// <param name="cardIndex">現在のカードインデックス</param>
    /// <param name="isConcurrent">同時アニメーションするかどうか</param>
    /// <returns>更新後のカードインデックス</returns>
    async UniTask<int> DealCommunityCards(int count, int cardIndex, bool? isConcurrent = false)
    {
        AudioManager.Instance.PlaySE(SeType.PlayCardDealCommunityCards);
        for (int j = 0; j < count; j++)
        {
            if (cardIndex >= m_SpawnCards.Length) break;
            var card = m_SpawnCards[cardIndex];
            card.transform.SetParent(m_CommyunityCard, true);
            m_CommunityCards.Add(card);

            cardIndex++;
        }

        // コミュニティカードを広げる（全カード同時実行）
        var targetCardPoss = CalculateAlignedPositions(
            m_CommunityCards.Count,
            m_CommyunityCard.position,
            m_CommyunityCard.right,
            m_PokerHandCardSpacing * TableScale);

        Sequence spreadSeq = DOTween.Sequence();
        for (int j = 0; j < m_CommunityCards.Count; j++)
        {
            var card = m_CommunityCards[j];
            if (isConcurrent.Value)
            {
                AudioManager.Instance.PlaySE(SeType.PlayCardCardMove);
                _ = spreadSeq.Join(card.transform.DOMove(targetCardPoss[j], 0.25f));
                _ = spreadSeq.Join(card.transform.DOLocalRotateQuaternion(Quaternion.identity, 0.15f));
            }
            else
            {
                AudioManager.Instance.PlaySE(SeType.PlayCardCardMove);
                _ = spreadSeq.Append(card.transform.DOMove(targetCardPoss[j], 0.25f));
                _ = spreadSeq.Join(card.transform.DOLocalRotateQuaternion(Quaternion.identity, 0.15f));
            }
        }

        await TutorialAwait(spreadSeq.AsyncWaitForCompletion().AsUniTask());

        return cardIndex;
    }

    /// <summary>ネットワークラウンドの再戦投票を回収し、1人でも続行ならtrueを返す。</summary>
    async UniTask<(bool anyReplay, bool myVote)> DecideNetworkReplayAsync(
        ModelUICameraCtrl.PlayCardUI.SharedGameUI sharedUi,
        bool canLocalReplay,
        CancellationToken token)
    {
        int mySlot = m_NetworkBridge.LocalSeatIndex;
        bool myVote = false;

        // ⚠️ リモート席の待ち受けは、自分の投票UIを出すより前に張ること。
        // 投票UIは全クライアントで同時に出るので、ゲストがホストより速くクリックすると
        // その票は待ち受け前に届いて破棄され（CasinoTableSession.CmdSubmitInput）、
        // 30秒後に「終了」と見なされて再戦を押した本人が卓から蹴り出される。
        Dictionary<int, UniTask<long[]>> pendingVotes = null;
        if (m_NetworkBridge.RunsLocalAuthority)
        {
            pendingVotes = new Dictionary<int, UniTask<long[]>>(m_PlayerSlots.Count);
            for (int slot = 0; slot < m_PlayerSlots.Count; slot++)
            {
                if (m_PlayerSlots[slot].isRemotePlayer)
                    pendingVotes[slot] = m_NetworkBridge.ServerAwaitRemoteAsync(
                        slot, SpaceCasino.Network.PlayCardDecisionType.ReplayVote, token).Preserve();
            }
        }

        if (mySlot >= 0 && !m_NetworkAuthorityOnly)
        {
            var voteTcs = new UniTaskCompletionSource<bool>();
            UnityAction<BaseEventData> replayAction = _ => voteTcs.TrySetResult(true);
            UnityAction<BaseEventData> leaveAction = _ => voteTcs.TrySetResult(false);

            ClearButtonAction(sharedUi.NextGamePanel.gameObject, EventTriggerType.PointerClick);
            ClearButtonAction(sharedUi.EndGamePanel.gameObject, EventTriggerType.PointerClick);
            if (canLocalReplay)
                RegisterButtonAction(sharedUi.NextGamePanel.gameObject, EventTriggerType.PointerClick, replayAction);
            RegisterButtonAction(sharedUi.EndGamePanel.gameObject, EventTriggerType.PointerClick, leaveAction);

            try
            {
                if (m_NetworkBridge.Session.DetachedAuthorityEnabled)
                    await CollectDetachedCardInputAsync(SpaceCasino.Network.PlayCardDecisionType.ReplayVote,
                        () => voteTcs.Task.AttachExternalCancellation(CardInputToken),
                        result => new long[] { result ? 1 : 0 }, token);
                else
                {
                    m_NetworkBridge.PrepareMyInput(SpaceCasino.Network.PlayCardDecisionType.ReplayVote);
                    myVote = await voteTcs.Task.AttachExternalCancellation(token);
                    m_NetworkBridge.SubmitMyInput(SpaceCasino.Network.PlayCardDecisionType.ReplayVote,
                        new long[] { myVote ? 1 : 0 });
                }
            }
            finally
            {
                ClearButtonAction(sharedUi.NextGamePanel.gameObject, EventTriggerType.PointerClick, replayAction);
                ClearButtonAction(sharedUi.EndGamePanel.gameObject, EventTriggerType.PointerClick, leaveAction);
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

        bool anyReplay = false;
        for (int slot = 0; slot < m_PlayerSlots.Count; slot++)
        {
            if (!m_PlayerSlots[slot].isLocalPlayer && !m_PlayerSlots[slot].isRemotePlayer)
                continue;

            bool voted = await m_NetworkBridge.ConsumeReplayVoteAsync(slot, token);
            anyReplay |= voted;
            if (slot == mySlot)
                myVote = voted;

            if (!voted && m_NetworkBridge.RunsLocalAuthority && m_PlayerSlots[slot].isRemotePlayer)
                m_NetworkBridge.Session.ServerHandleClientDisconnect(
                    m_NetworkBridge.Session.GetSeat(slot).SteamId);
        }

        if (mySlot >= 0 && !myVote)
            m_NetworkBridge.LeaveSeat();

        return (anyReplay, myVote);
    }

    async UniTask EndPoker(ModelUICameraCtrl.PlayCardUI.Porker ui)
    {
        // 自分の2枚は決着中も残し、再戦・離席の後始末で解除する。
        // BettingRoundParentをフェードアウトして非表示
        await CameraManager.Instance.ModelUICameraCtrl.HideGroup(ui.BettingRoundGroup);
        CameraManager.Instance.UICanvasCtrl.HideButtonTooltip();
        //CameraManager.Instance.UICanvasCtrl.HidePokerPhaseBanner();

        m_PokerFlow = PokerFlow.None;

        var sharedUi = CameraManager.Instance.ModelUICameraCtrl.PlayCard.SharedUI;

        bool canPlayNext = m_CharaSO != null && m_CharaSO.StarChip > 0;

        if (m_NetworkBridge != null && m_NetworkBridge.IsNetworkRound)
        {
            if (m_NetworkBridge.LocalSeatIndex >= 0 && !m_NetworkAuthorityOnly)
            {
                if (canPlayNext)
                {
                    await CameraManager.Instance.ModelUICameraCtrl.ShowEndNext();
                }
                else
                {
                    sharedUi.NextGamePanel.gameObject.SetActive(false);
                    var endTrans = sharedUi.EndGamePanel.transform;
                    endTrans.localPosition = new Vector2(0f, endTrans.localPosition.y);
                    await CameraManager.Instance.ModelUICameraCtrl.ShowGroup(sharedUi.EndNextParent);
                }
            }

            (bool anyReplay, bool myVote) = await DecideNetworkReplayAsync(
                sharedUi, canPlayNext, TutorialCardToken);
            await CameraManager.Instance.ModelUICameraCtrl.HideEndNext();

            if (!anyReplay)
            {
                await EndButtonGuarded();
                return;
            }

            if (!myVote)
            {
                if (m_NetworkBridge.RunsLocalAuthority)
                {
                    await EndButtonGuarded(true);
                    m_NetworkAuthorityOnly = true;
                    await PokerCtrl(true);
                }
                else
                {
                    await EndButtonGuarded();
                }
                return;
            }

            await PokerCtrl(true);
            return;
        }

        if (!canPlayNext)
        {
            Debug.LogWarning("チップが0のため次ゲームはプレイできません。");

            sharedUi.NextGamePanel.gameObject.SetActive(false);
            //sharedUi.EndNextParent.gameObject.SetActive(true);

            var endTrans = sharedUi.EndGamePanel.transform;
            endTrans.localPosition =
                new Vector2(0.0f, endTrans.localPosition.y);
            await CameraManager.Instance.ModelUICameraCtrl.ShowGroup(sharedUi.EndNextParent);
            
            return;
        }

        Debug.Log("ゲーム終了");

        // EndNextParentを表示し、次ゲーム・終了ボタンをフェードインして表示
        if (sharedUi.EndNextParent != null)
            sharedUi.EndNextParent.gameObject.SetActive(true);

        // 両方のパネルを同時にフェードイン
        await CameraManager.Instance.ModelUICameraCtrl.ShowEndNext();
    }

    /// <summary>
    /// 残り1人だけかチェックし、該当する場合は勝者にポットを付与して true を返します。
    /// </summary>
    bool CheckSingleWinner(ModelUICameraCtrl.PlayCardUI.Porker ui)
    {
        int remainingCount = 0;
        int winnerId = -1;

        for (int i = 0; i < m_FoldedSlots.Length; i++)
        {
            if (!m_FoldedSlots[i])
            {
                remainingCount++;
                winnerId = i;
            }
        }

        if (remainingCount == 1 && winnerId != -1)
        {
            int wonChips = m_Pot;
            m_PlayerSlots[winnerId].chips += wonChips;

            // プレイヤーが勝者の場合、CharaSOにリアルタイム反映
            if (m_PlayerSlots[winnerId].isLocalPlayer)
            {
                SaveChipsToCharaSO();
                _ = CameraManager.Instance.UICanvasCtrl.SetPokerChipsTMP(m_PlayerSlots[winnerId].chips);
            }

            m_Pot = 0;
            _ = SetCurrentPotValue();

            // ShowDown UI表示
            var showDownUi = CameraManager.Instance.ModelUICameraCtrl.PlayCard.ShowDown;
            string winnerName = GetPlayerDisplayName(winnerId);

            // 名前が8文字以上ならリッチテキストで縮小
            if (winnerName.Length >= 8)
            {
                winnerName = $"<size=70%>{winnerName}</size>";
            }

            showDownUi.UpTo2People.SetUpTo2PeopleWinnerText($"{winnerName}\n+{wonChips} Chips\n{GetLocalizedSD(m_CasinoTextTable?.SD_AllOthersFolded, "All others folded")}");

            bool isLocalPlayerWinner = m_PlayerSlots[winnerId].isLocalPlayer;
            showDownUi.isWinTMP.text = isLocalPlayerWinner ? "WIN" : "LOSE";
            AudioManager.Instance.PlaySE(isLocalPlayerWinner ? SeType.PlayCardPokerResultWin : SeType.PlayCardPokerResultLose);
            ApplyShowDownFont(showDownUi);

            //showDownUi.ShowDownParent.gameObject.SetActive(true);
            //showDownUi.isWinTMP.DOFade(1.0f, 0.2f);

            CameraManager.Instance.ModelUICameraCtrl.ShowGroup(showDownUi.ShowDownGroup).Forget();
            PresentCardResult(CasinoGameKind.Poker,
                isLocalPlayerWinner ? CasinoResultOutcome.Win : CasinoResultOutcome.Lose,
                isLocalPlayerWinner ? wonChips : 0, CasinoResultReason.PokerFold);

            Debug.Log($"早期勝利: {winnerName} が {wonChips}チップ獲得（残り1人）");

            return true;
        }

        return false;
    }

    /// <summary>
    /// プレイヤースロットインデックスから表示名を取得
    /// </summary>
    string GetPlayerDisplayName(int slotIndex)
    {
        if (slotIndex < 0 || slotIndex >= m_PlayerSlots.Count)
            return "Unknown";

        // ローカルプレイヤーの場合
        if (m_PlayerSlots[slotIndex].isLocalPlayer)
        {
            if (m_CharaSO != null && !string.IsNullOrEmpty(m_CharaSO.Name))
                return m_CharaSO.Name;
            return "Player";
        }

        // NPCの場合
        if (m_PlayerSlots[slotIndex].isNPC)
        {
            // m_NPCNamesから名前を取得（slotIndexからNPC配列インデックスに変換）
            int npcArrayIndex = 0;
            for (int i = 0; i < slotIndex; i++)
            {
                if (m_PlayerSlots[i].isNPC)
                    npcArrayIndex++;
            }

            if (m_NPCNames != null && npcArrayIndex < m_NPCNames.Length)
                return m_NPCNames[npcArrayIndex];

            return $"NPC {npcArrayIndex + 1}";
        }

        return $"Player {slotIndex}";
    }

    /// <summary>
    /// NPC同士のベッティングを裏で自動進行します（UI非表示）。
    /// Raise後に再ターンが回るようhasActed[]ループを実装。
    /// </summary>
    void RunNpcBettingRoundSilently()
    {
        m_CurrentBet = 0;
        m_RoundBets = new int[m_PlayerSlots.Count];

        // チップ0のNPCを自動Fold
        for (int i = 0; i < m_PlayerSlots.Count; i++)
        {
            if (!m_FoldedSlots[i] && !m_PlayerSlots[i].isLocalPlayer && m_PlayerSlots[i].chips <= 0)
            {
                m_FoldedSlots[i] = true;
                FoldCardsImmediately(i, false);
                Debug.Log($"NPC[{i}]: チップが0のため自動的にFoldしました（裏進行）");
            }
        }

        // 各NPCがアクション済みかどうかを追跡
        bool[] hasActed = new bool[m_PlayerSlots.Count];

        while (true)
        {
            bool allDone = true;
            bool noBetPhase = (m_CurrentBet == 0);

            for (int i = 0; i < m_PlayerSlots.Count; i++)
            {
                if (m_FoldedSlots[i]) continue;

                var slot = m_PlayerSlots[i];
                if (slot.isLocalPlayer) continue; // プレイヤーはスキップ

                // 既にアクション済みで、ベット額が現在の最高額と一致している場合はスキップ
                if (hasActed[i] && m_RoundBets[i] == m_CurrentBet) continue;

                // まだアクションが必要なNPCがいる
                allDone = false;
                hasActed[i] = true;

                var action = DecideNpcAction(slot, noBetPhase);
                int betAmount = 0;

                if (action == BettingAction.Bet || action == BettingAction.Raise)
                    betAmount = DecideNpcBetAmount(slot);

                switch (action)
                {
                    case BettingAction.Fold:
                        m_FoldedSlots[i] = true;
                        FoldCardsImmediately(i, false);
                        break;
                    case BettingAction.Bet:
                    {
                        int actual = Mathf.Clamp(betAmount, 1, slot.chips);
                        slot.chips -= actual;
                        m_RoundBets[i] = actual;
                        m_Pot += actual;
                        m_CurrentBet = actual;

                        // Betしたので、他のNPCのアクション状態をリセット
                        for (int j = 0; j < hasActed.Length; j++)
                            if (j != i && !m_PlayerSlots[j].isLocalPlayer) hasActed[j] = false;
                        break;
                    }
                    case BettingAction.Call:
                    {
                        int callNeeded = Mathf.Min(m_CurrentBet - m_RoundBets[i], slot.chips);
                        slot.chips -= callNeeded;
                        m_RoundBets[i] += callNeeded;
                        m_Pot += callNeeded;
                        break;
                    }
                    case BettingAction.Raise:
                    {
                        int callPart = m_CurrentBet - m_RoundBets[i];
                        int raisePart = Mathf.Max(1, betAmount);
                        int total = Mathf.Min(callPart + raisePart, slot.chips);
                        slot.chips -= total;
                        m_RoundBets[i] += total;
                        m_Pot += total;
                        m_CurrentBet = m_RoundBets[i];

                        // Raiseしたので、他のNPCのアクション状態をリセット
                        for (int j = 0; j < hasActed.Length; j++)
                            if (j != i && !m_PlayerSlots[j].isLocalPlayer) hasActed[j] = false;
                        break;
                    }
                }
            }

            // 全NPCがアクション完了していればループ終了
            if (allDone) break;
        }

        // ポットUIを更新
        var ui = CameraManager.Instance.ModelUICameraCtrl.PlayCard.PokerGroup;
        _ = SetCurrentPotValue();
    }

    /// <summary>
    /// 残りのコミュニティカードを配布します（アニメーションなし）。
    /// </summary>
    void CompleteRemainingCommunityCards(ref int cardIndex)
    {
        // 現在のコミュニティカード枚数を確認
        int currentCount = m_CommunityCards.Count;
        int neededCount = 5 - currentCount;

        if (neededCount <= 0) return;

        for (int j = 0; j < neededCount; j++)
        {
            if (cardIndex >= m_SpawnCards.Length) break;
            var card = m_SpawnCards[cardIndex];
            card.transform.SetParent(m_CommyunityCard, true);
            m_CommunityCards.Add(card);
            cardIndex++;
        }

        // カードを即座に配置（アニメーションなし）
        var targetCardPoss = CalculateAlignedPositions(
            m_CommunityCards.Count,
            m_CommyunityCard.position,
            m_CommyunityCard.right,
            m_PokerHandCardSpacing * TableScale);

        for (int j = 0; j < m_CommunityCards.Count; j++)
        {
            m_CommunityCards[j].transform.position = targetCardPoss[j];
            m_CommunityCards[j].transform.localRotation = Quaternion.identity;
        }
    }

    #region Poker Hand Evaluation

    enum HandRank
    {
        HighCard,
        OnePair,
        TwoPair,
        ThreeOfAKind,
        Straight,
        Flush,
        FullHouse,
        FourOfAKind,
        StraightFlush,
        RoyalFlush,
    }

    struct HandResult
    {
        public HandRank rank;
        public int primaryValue;
        public int secondaryValue;
        public string description;
    }

    /// <summary>
    /// Showdown処理：各プレイヤーの手役を評価し勝者を決定します。
    /// 引き分けの場合はポットを均等に分配します。
    /// </summary>
    void EvaluateShowdownAsync(ModelUICameraCtrl.PlayCardUI.Porker ui)
    {
        var hands = new HandResult[m_PlayerSlots.Count];
        for (int i = 0; i < m_PlayerSlots.Count; i++)
        {
            if (m_FoldedSlots[i])
            {
                hands[i] = new HandResult { rank = HandRank.HighCard, description = "Folded" };
                continue;
            }

            var holeCards = m_PlayerHandCards[i].Select(CardData.GetOrCreate).ToList();
            var community = m_CommunityCards.Select(CardData.GetOrCreate).ToList();
            hands[i] = EvaluateBestHand(holeCards, community);

            Debug.Log($"Player {i}: {hands[i].description}");
        }

        // 勝者を特定（複数の可能性あり）
        List<int> winners = new List<int>();
        for (int i = 0; i < hands.Length; i++)
        {
            if (m_FoldedSlots[i]) continue;

            if (winners.Count == 0)
            {
                winners.Add(i);
            }
            else
            {
                int cmp = CompareHands(hands[i], hands[winners[0]]);
                if (cmp > 0)
                {
                    // より強い手役が見つかった
                    winners.Clear();
                    winners.Add(i);
                }
                else if (cmp == 0)
                {
                    // 同じ強さ（引き分け）
                    winners.Add(i);
                }
            }
        }

        // ポット分配
        if (winners.Count > 0)
        {
            // Step⑥-①：カードめくり演出（後で変更可能）
            // 現状：全プレイヤーのホールカードを一斉に表示（既に配置済みなので演出なし）
            // 将来的に DOTween で回転・強調表示などを追加可能
            //ToDo: アニメーション - Showdown 時に全プレイヤーのホールカードをめくる（回転演出）
            //ToDo: アニメーション - 勝者のカードを強調表示（スケール拡大・光るエフェクト）

            // Step⑥-②：チップ獲得演出（後で変更可能）
            // DOTween でポット表示から勝者席へチップ移動のアニメーション
            //ToDo: アニメーション - ポットから勝者席へチップが飛んでいく演出
            // ポット表示アニメーションは3D UI化時に実装予定

            int totalPot = m_Pot;
            int potPerWinner = totalPot / winners.Count;
            int remainder = totalPot % winners.Count;

            // 実際の配当計算とプレイヤー情報収集
            var payoutInfo = new List<(int winnerId, int payout)>();

            foreach (int winnerId in winners)
            {
                int payout = potPerWinner;
                if (remainder > 0)
                {
                    payout++; // 端数を最初の勝者から順に配る
                    remainder--;
                }

                m_PlayerSlots[winnerId].chips += payout;
                if (m_PlayerSlots[winnerId].isLocalPlayer)
                {
                    SaveChipsToCharaSO();
                    _ = CameraManager.Instance.UICanvasCtrl.SetPokerChipsTMP(m_PlayerSlots[winnerId].chips);
                    SpaceCasino.UI.TutorialCasino.Settled(this, winners.Count == 1);
                }

                payoutInfo.Add((winnerId, payout));

                Debug.Log($"勝者: Player {winnerId} ({hands[winnerId].description}) - {payout}チップ獲得");
            }

            if (winners.Count > 1)
            {
                Debug.Log($"引き分け: {winners.Count}人でポット分配（合計{totalPot}チップ）");
            }

            m_Pot = 0;
            _ = SetCurrentPotValue();

            // ShowDown UI表示
            var showDownUi = CameraManager.Instance.ModelUICameraCtrl.PlayCard.ShowDown;
            StringBuilder winnerTextBuilder = new StringBuilder();

            bool isLocalPlayerWinner = false;
            // リザルト演出用に、ローカルプレイヤーの獲得チップを控える（配当計算はしない）
            int localPlayerWonChips = 0;

            foreach (var (winnerId, payout) in payoutInfo)
            {
                string winnerName = GetPlayerDisplayName(winnerId);

                // 名前が8文字以上ならリッチテキストで縮小
                if (winnerName.Length >= 8)
                {
                    winnerName = $"<size=70%>{winnerName}</size>";
                }

                winnerTextBuilder.AppendLine($"{winnerName}: +{payout} Chips");
                winnerTextBuilder.AppendLine(GetLocalizedHandDescription(hands[winnerId]));

                if (m_PlayerSlots[winnerId].isLocalPlayer)
                {
                    isLocalPlayerWinner = true;
                    // バカラ側と同じく、既存の配当計算が出した獲得チップをそのまま演出用に控える
                    localPlayerWonChips = payout;
                }
            }

            // 勝者数に応じてテキストを分割表示
            if (payoutInfo.Count <= 2)
            {
                showDownUi.UpTo2People.SetUpTo2PeopleWinnerText(winnerTextBuilder.ToString().TrimEnd());
            }
            else
            {
                // 3人: 左=1人目, 右=2~3人目  /  4人: 左=1~2人目, 右=3~4人目
                int leftCount = payoutInfo.Count == 3 ? 1 : 2;
                var leftBuilder = new StringBuilder();
                var rightBuilder = new StringBuilder();
                for (int wi = 0; wi < payoutInfo.Count; wi++)
                {
                    var (wId, wPayout) = payoutInfo[wi];
                    string wName = GetPlayerDisplayName(wId);
                    if (wName.Length >= 8) wName = $"<size=70%>{wName}</size>";
                    string entry = $"{wName}: +{wPayout} Chips\n{GetLocalizedHandDescription(hands[wId])}";
                    if (wi < leftCount)
                        leftBuilder.AppendLine(entry);
                    else
                        rightBuilder.AppendLine(entry);
                }
                showDownUi.From3People.SetFrom3PeopleWinnerText(
                    leftBuilder.ToString().TrimEnd(),
                    rightBuilder.ToString().TrimEnd());
            }

            showDownUi.isWinTMP.text = isLocalPlayerWinner ? "WIN" : "LOSE";
            AudioManager.Instance.PlaySE(isLocalPlayerWinner ? SeType.PlayCardPokerResultWin : SeType.PlayCardPokerResultLose);
            ApplyShowDownFont(showDownUi);
            CameraManager.Instance.ModelUICameraCtrl.ShowGroup(showDownUi.ShowDownGroup).Forget();
            int localIndex = m_PlayerSlots.FindIndex(slot => slot.isLocalPlayer);
            PresentCardResult(CasinoGameKind.Poker,
                isLocalPlayerWinner ? (payoutInfo.Count > 1 ? CasinoResultOutcome.Draw : CasinoResultOutcome.Win) : CasinoResultOutcome.Lose,
                localPlayerWonChips, CasinoResultReason.PokerShowdown,
                (int)hands[payoutInfo[0].winnerId].rank,
                localIndex >= 0 && !m_FoldedSlots[localIndex] ? (int)hands[localIndex].rank : -1);
        }
    }

    /// <summary>
    /// ホールカード2枚 + コミュニティ5枚から最強5枚を評価します。
    /// </summary>
    HandResult EvaluateBestHand(List<CardData> holeCards, List<CardData> community)
    {
        var allCards = new List<CardData>(holeCards);
        allCards.AddRange(community);

        // ジョーカーを除外（ポーカーではジョーカー未使用）
        allCards = allCards.Where(c => c.suit != Suit.Joker).ToList();
        if (allCards.Count < 5) return new HandResult { rank = HandRank.HighCard, description = "不正な手札" };

        HandResult best = new HandResult { rank = HandRank.HighCard };
        foreach (var fiveCards in GetCombinations(allCards, 5))
        {
            var result = EvaluateFiveCards(fiveCards);
            if (CompareHands(result, best) > 0)
                best = result;
        }
        return best;
    }

    /// <summary>
    /// 5枚の手役を評価します。
    /// </summary>
    HandResult EvaluateFiveCards(List<CardData> cards)
    {
        var ranks = cards.Select(c => (int)c.rank).OrderByDescending(r => r).ToList();
        var suits = cards.Select(c => c.suit).ToList();

        bool isFlush = suits.Distinct().Count() == 1;
        bool isStraight = CheckStraight(ranks, out int straightHigh);

        if (isFlush && isStraight)
        {
            if (straightHigh == 14)
                return new HandResult { rank = HandRank.RoyalFlush, primaryValue = 14, description = "ロイヤルフラッシュ" };
            return new HandResult { rank = HandRank.StraightFlush, primaryValue = straightHigh, description = $"ストレートフラッシュ ({RankName(straightHigh)}ハイ)" };
        }

        var groups = ranks.GroupBy(r => r).OrderByDescending(g => g.Count()).ThenByDescending(g => g.Key).ToList();
        int[] counts = groups.Select(g => g.Count()).ToArray();

        if (counts[0] == 4)
            return new HandResult { rank = HandRank.FourOfAKind, primaryValue = groups[0].Key, description = $"フォーカード ({RankName(groups[0].Key)})" };

        if (counts[0] == 3 && counts[1] == 2)
            return new HandResult { rank = HandRank.FullHouse, primaryValue = groups[0].Key, secondaryValue = groups[1].Key, description = $"フルハウス ({RankName(groups[0].Key)}s over {RankName(groups[1].Key)}s)" };

        if (isFlush)
            return new HandResult { rank = HandRank.Flush, primaryValue = ranks[0], description = $"フラッシュ ({RankName(ranks[0])}ハイ)" };

        if (isStraight)
            return new HandResult { rank = HandRank.Straight, primaryValue = straightHigh, description = $"ストレート ({RankName(straightHigh)}ハイ)" };

        if (counts[0] == 3)
            return new HandResult { rank = HandRank.ThreeOfAKind, primaryValue = groups[0].Key, description = $"スリーカード ({RankName(groups[0].Key)})" };

        if (counts[0] == 2 && counts[1] == 2)
            return new HandResult { rank = HandRank.TwoPair, primaryValue = groups[0].Key, secondaryValue = groups[1].Key, description = $"ツーペア ({RankName(groups[0].Key)}s & {RankName(groups[1].Key)}s)" };

        if (counts[0] == 2)
            return new HandResult { rank = HandRank.OnePair, primaryValue = groups[0].Key, description = $"ワンペア ({RankName(groups[0].Key)}s)" };

        return new HandResult { rank = HandRank.HighCard, primaryValue = ranks[0], description = $"ハイカード ({RankName(ranks[0])})" };
    }

    /// <summary>
    /// ストレート判定（Aは1または14として扱う）
    /// </summary>
    bool CheckStraight(List<int> ranks, out int high)
    {
        high = 0;
        var distinct = ranks.Distinct().OrderBy(r => r).ToList();
        if (distinct.Count != 5) return false;

        // 通常のストレート
        if (distinct[4] - distinct[0] == 4)
        {
            high = distinct[4];
            return true;
        }

        // A-2-3-4-5 (Aを1として扱う)
        if (distinct.SequenceEqual(new[] { 1, 2, 3, 4, 5 }))
        {
            high = 5;
            return true;
        }

        // 10-J-Q-K-A (Aを14として扱う)
        if (distinct.Contains(1))
        {
            var adjusted = distinct.Select(r => r == 1 ? 14 : r).OrderBy(r => r).ToList();
            if (adjusted[4] - adjusted[0] == 4)
            {
                high = 14;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 2つの手役を比較（result1 > result2 なら正、同じなら0、負なら負）
    /// </summary>
    int CompareHands(HandResult h1, HandResult h2)
    {
        if (h1.rank != h2.rank) return h1.rank > h2.rank ? 1 : -1;
        if (h1.primaryValue != h2.primaryValue) return h1.primaryValue.CompareTo(h2.primaryValue);
        return h1.secondaryValue.CompareTo(h2.secondaryValue);
    }

    /// <summary>
    /// ランク名を取得
    /// </summary>
    string RankName(int rank)
    {
        return rank switch
        {
            1 or 14 => "A",
            11 => "J",
            12 => "Q",
            13 => "K",
            _ => rank.ToString(),
        };
    }

    /// <summary>
    /// リストから n 個の組み合わせを全列挙
    /// </summary>
    IEnumerable<List<T>> GetCombinations<T>(List<T> list, int n)
    {
        if (n == 0) yield return new List<T>();
        else if (list.Count >= n)
        {
            for (int i = 0; i <= list.Count - n; i++)
            {
                foreach (var tail in GetCombinations(list.Skip(i + 1).ToList(), n - 1))
                {
                    var result = new List<T> { list[i] };
                    result.AddRange(tail);
                    yield return result;
                }
            }
        }
    }

    /// <summary>
    /// CasinoTextTableSO から現在言語テキストを取得し、未設定ならフォールバック文字列を返します。
    /// </summary>
    string GetLocalizedSD(TextImport.TextDataSO so, string fallback)
    {
        if (so == null) return fallback;
        var lang = CameraManager.Instance.UICanvasCtrl.CurrentLanguage;
        var text = so.GetText(lang);
        return string.IsNullOrEmpty(text) ? fallback : text;
    }

    /// <summary>
    /// ShowDownUI に現在言語のフォントを適用します。
    /// </summary>
    void ApplyShowDownFont(ModelUICameraCtrl.PlayCardUI.ShowDownUI showDownUi)
    {
        if (showDownUi == null) return;
        var lang = CameraManager.Instance.UICanvasCtrl.CurrentLanguage;
        var fontSettings = CameraManager.Instance.UICanvasCtrl.FontSettings;
        if (fontSettings == null) return;
        var font = fontSettings.GetFont(lang);
        if (font == null) return;
        showDownUi.UpTo2People?.ApplyFont(font);
        showDownUi.From3People?.ApplyFont(font);
        if (showDownUi.isWinTMP != null)
            showDownUi.isWinTMP.font = font;
    }

    /// <summary>
    /// ShowDown のリザルトVFX演出を投げっぱなしで起動する。
    /// 表示面は ShowDownGroup の子に置いた ModelSpaceResultVfxSurface を使う。
    /// 勝敗は呼び出し元が既存の判定結果から明示的に渡すこと。
    /// ブラックジャックの払い戻し額はグロス（負け=0、プッシュ=ベット額）なので、
    /// 額の符号から勝敗を推測するとプッシュと負けを取り違える。
    /// </summary>
    void PlayShowDownResultVfx(
        ModelUICameraCtrl.PlayCardUI.ShowDownUI showDownUi,
        SpaceCasino.Casino.Result.CasinoResultContext context)
    {
        if (showDownUi == null || showDownUi.ResultVfxSurface == null) return;

        var director = SpaceCasino.Casino.Result.CasinoResultVfxDirector.Instance;
        if (director == null) return;

        director.PlayAsync(
            context,
            showDownUi.ResultVfxSurface,
            TutorialCardToken).Forget();
    }

    /// <summary>
    /// HandResult を現在の言語でフォーマットした役名文字列を返します。
    /// CasinoTextTableSO が未設定の場合は既存の description をフォールバックとして使用します。
    /// </summary>
    string GetLocalizedHandDescription(HandResult hand)
    {
        if (m_CasinoTextTable == null) return hand.description;
        // フォールドはdescriptionで判別（HandRankはHighCardと共用）
        if (hand.description == "Folded")
            return GetLocalizedSD(m_CasinoTextTable.SD_Folded, "Folded");
        var lang = CameraManager.Instance.UICanvasCtrl.CurrentLanguage;
        var t = m_CasinoTextTable;

        string r1 = RankName(hand.primaryValue);
        string r2 = RankName(hand.secondaryValue);

        string Fmt1(TextDataSO so) => so != null ? string.Format(so.GetText(lang), r1) : hand.description;
        string Fmt2(TextDataSO so) => so != null ? string.Format(so.GetText(lang), r1, r2) : hand.description;
        string Plain(TextDataSO so) => so != null ? so.GetText(lang) : hand.description;

        return hand.rank switch
        {
            HandRank.RoyalFlush    => Plain(t.SD_RoyalFlush),
            HandRank.StraightFlush => Fmt1(t.SD_StraightFlushFmt),
            HandRank.FourOfAKind   => Fmt1(t.SD_FourOfAKindFmt),
            HandRank.FullHouse     => Fmt2(t.SD_FullHouseFmt),
            HandRank.Flush         => Fmt1(t.SD_FlushFmt),
            HandRank.Straight      => Fmt1(t.SD_StraightFmt),
            HandRank.ThreeOfAKind  => Fmt1(t.SD_ThreeOfAKindFmt),
            HandRank.TwoPair       => Fmt2(t.SD_TwoPairFmt),
            HandRank.OnePair       => Fmt1(t.SD_OnePairFmt),
            HandRank.HighCard      => Fmt1(t.SD_HighCardFmt),
            _ => hand.description,
        };
    }

    #endregion

    /// <summary>
    /// objects を center を基準に direction 方向へ等間隔・中央揃えで配置します。
    /// </summary>
    /// <param name="objects">整列させる Transform のリスト</param>
    /// <param name="center">整列の中心座標</param>
    /// <param name="direction">整列する方向（正規化済みを推奨）</param>
    /// <param name="spacing">オブジェクト間の間隔</param>
    void AlignObjectsCentered(List<Transform> objects, Vector3 center, Vector3 direction, float spacing)
    {
        int count = objects.Count;
        if (count == 0) return;

        // 全体の幅を計算し、先頭位置を中心からずらす
        float totalWidth = spacing * (count - 1);
        Vector3 startPos = center - direction * (totalWidth * 0.5f);

        for (int i = 0; i < count; i++)
        {
            if (objects[i] == null) continue;
            objects[i].position = startPos + direction * (spacing * i);
        }
    }

    /// <summary>
    /// 等間隔・中央揃えの座標を計算して Vector3 のリストとして返します。
    /// </summary>
    /// <param name="count">オブジェクトの数</param>
    /// <param name="center">整列の中心座標</param>
    /// <param name="direction">整列する方向（正規化済みを推奨）</param>
    /// <param name="spacing">オブジェクト間の間隔</param>
    /// <returns>計算された座標のリスト</returns>
    List<Vector3> CalculateAlignedPositions(int count, Vector3 center, Vector3 direction, float spacing)
    {
        var positions = new List<Vector3>(count);
        if (count == 0) return positions;

        // 全体の幅を計算し、先頭位置を中心からずらす
        float totalWidth = spacing * (count - 1);
        Vector3 startPos = center - direction * (totalWidth * 0.5f);

        for (int i = 0; i < count; i++)
        {
            positions.Add(startPos + direction * (spacing * i));
        }

        return positions;
    }

    /// <summary>
    /// m_ZSpread / m_InnerZSpread / m_XArcHeight をもとに
    /// m_BezierControlPoints を自動配置します。
    /// </summary>
    void BuildBezierControlPoints()
    {
        if (m_BezierControlPoints.Count < 2) return;
        foreach (var p in m_BezierControlPoints)
            if (p == null) return;

        int n = m_BezierControlPoints.Count;
        for (int i = 0; i < n; i++)
        {
            float t = (float)i / (n - 1);

            // Z: 始点・終点は ±zSpread/2、中間点は ±innerZSpread/2 内に均等配置
            float z;
            if (i == 0)
                z = -m_ZSpread * 0.5f;
            else if (i == n - 1)
                z = m_ZSpread * 0.5f;
            else
            {
                float innerT = (n - 3) == 0 ? 0.5f : (float)(i - 1) / (n - 3);
                z = Mathf.Lerp(-m_InnerZSpread * 0.5f, m_InnerZSpread * 0.5f, innerT);
            }

            // X: 始点・終点は常に 0、中間は sin(π*t) でピーク
            float x = (i == 0 || i == n - 1) ? 0f : m_XArcHeight * Mathf.Sin(Mathf.PI * t);

            // BezierParent ローカル座標で設定（Y は常に 0）
            m_BezierControlPoints[i].localPosition = new Vector3(x, 0f, z);
        }
    }

    /// <summary>
    /// m_HandCardList[i] を m_DefaultCameraPosTrans[i] の forward 軸上に配置し、
    /// m_DefaultCameraPosTrans[i]の方向に向けます（X軸のみm_HandCardRotationXで調整可能）。
    /// </summary>
    void PlaceHandCards()
    {
        int count = Mathf.Min(m_HandCardList.Count, m_DefaultCameraPosTrans.Count);
        Vector3 up = transform.up;
        for (int i = 0; i < count; i++)
        {
            if (m_HandCardList[i] == null || m_DefaultCameraPosTrans[i] == null) continue;
            Transform waypoint = m_DefaultCameraPosTrans[i];

            // forward軸上の m_HandCardOffset 先に配置 + 高さ調整（上方向は卓基準）
            // 卓ローカル単位で持っているのでワールドへ直す
            Vector3 basePos = waypoint.position + waypoint.forward * (m_HandCardOffset * TableScale);
            m_HandCardList[i].position = basePos + up * (m_HandCardHeight * TableScale);

            // アンカーの逆向き（プレイヤー正対）をベースに、卓ローカルのX軸回転だけ m_HandCardRotationX で上書き
            Vector3 flatForward = Vector3.ProjectOnPlane(-waypoint.forward, up).normalized;
            if (flatForward.sqrMagnitude < 0.0001f)
                flatForward = -waypoint.forward;
            m_HandCardList[i].rotation =
                Quaternion.LookRotation(flatForward, up) * Quaternion.Euler(m_HandCardRotationX, 0f, 0f);
        }
    }

    /// <summary>
    /// m_HandDropCardChildList[i] を m_DefaultCameraPosTrans[i] の forward 軸上に配置します。
    /// 高さは m_HandDropCardParent.position.y に固定し、孫オブジェクトをローカル(0,0,0)に配置します。
    /// </summary>
    void PlaceDropCards()
    {
        if (m_HandDropCardChildList == null || m_HandDropCardChildList.Count == 0) return;
        if (m_HandDropCardParent == null) return;

        int count = Mathf.Min(m_HandDropCardChildList.Count, m_DefaultCameraPosTrans.Count);
        // 高さは m_HandDropCardParent を通る卓水平面に固定する（上方向は卓基準）
        Vector3 up = transform.up;
        float fixedHeightAlongUp = Vector3.Dot(m_HandDropCardParent.position, up);

        for (int i = 0; i < count; i++)
        {
            if (m_HandDropCardChildList[i] == null || m_DefaultCameraPosTrans[i] == null) continue;
            Transform waypoint = m_DefaultCameraPosTrans[i];

            // forward軸上の m_HandDropCardOffset 先に配置 + 固定高さ（卓ローカル単位なのでワールドへ直す）
            Vector3 basePos = waypoint.position + waypoint.forward * (m_HandDropCardOffset * TableScale);
            basePos += (fixedHeightAlongUp - Vector3.Dot(basePos, up)) * up;
            m_HandDropCardChildList[i].position = basePos;

            // アンカーのYawを継承しつつ、卓水平面に寝かせる（X軸0度相当）
            Vector3 flatForward = Vector3.ProjectOnPlane(waypoint.forward, up).normalized;
            if (flatForward.sqrMagnitude < 0.0001f)
                flatForward = waypoint.forward;
            m_HandDropCardChildList[i].rotation = Quaternion.LookRotation(flatForward, up);

            // 孫オブジェクト（カード）をローカル(0,0,0)に配置し、回転を設定
            for (int j = 0; j < m_HandDropCardChildList[i].childCount; j++)
            {
                Transform grandChild = m_HandDropCardChildList[i].GetChild(j);
                if (grandChild == null) continue;

                grandChild.localPosition = Vector3.zero;
                grandChild.localRotation = Quaternion.Euler(m_HandDropCardRotation);
            }
        }
    }

    /// <summary>
    /// 卓のワールド縮尺。カメラアンカーやカード配置はすべて卓の子なので卓を拡大すれば比例して動くが、
    /// ワールド単位で持っている調整値は追従しない。それらを卓ローカル単位で持ち、ここを掛けて使う。
    /// NPCの大きさ（m_NpcReferenceScale）は卓と一緒に変えてはいけないので、これを掛けない
    /// </summary>
    float TableScale => transform.lossyScale.x;

    /// <summary>
    /// NPC の足元にする地面を探す。
    ///
    /// ⚠️ m_GroundLayerMask（Ground レイヤー）だけでは惑星の卓で床が見つからない。
    ///    カジノ惑星の卓デッキ床は Default（CardDeck_Floor）と NpcWalkable（COL_Nav）で、
    ///    Ground には何も無い。外れると「席カメラの高さ＝目線」に足を置く既定値へ落ち、
    ///    NPC が床から約 1.3m 浮いて立つ（着席ビューでは巨大に浮いて見える）。
    ///    そのため 1 段目が外れたら、卓自身・NPC・UI 系レイヤーを除いた最寄りの当たりを床にする。
    ///    CasinoScene の卓は 1 段目で当たるので挙動は変わらない。
    /// </summary>
    bool TryFindNpcGround(Vector3 origin, Vector3 direction, float distance, out RaycastHit hit)
    {
        if (Physics.Raycast(origin, direction, out hit, distance, m_GroundLayerMask, QueryTriggerInteraction.Ignore))
            return true;

        int excluded = 0;
        foreach (string layerName in NpcGroundFallbackExcludedLayers)
        {
            int layer = LayerMask.NameToLayer(layerName);
            if (layer >= 0) excluded |= 1 << layer;
        }

        RaycastHit[] hits = Physics.RaycastAll(origin, direction, distance, ~excluded, QueryTriggerInteraction.Ignore);
        bool found = false;
        float nearest = float.MaxValue;
        foreach (RaycastHit candidate in hits)
        {
            // 卓自身（天板・脚）は床ではない
            if (candidate.collider.transform.IsChildOf(transform)) continue;
            if (candidate.distance >= nearest) continue;
            nearest = candidate.distance;
            hit = candidate;
            found = true;
        }
        return found;
    }

    /// <summary>NPC の床探しの 2 段目で無視するレイヤー（NPC 自身・UI・一人称の腕・水・チップ）</summary>
    static readonly string[] NpcGroundFallbackExcludedLayers =
    {
        "NPC", "UI", "Ignore Raycast", "TransparentFX", "Water", "3D_UI", "Front3D_UI",
        "FirstPersonView", "Chip", "Roulette_Betarea", "SlotButton", "Chinchiro-DiceFallCollider",
    };

    /// <summary>
    /// NPCをカメラ位置の外側に配置し、テーブル中心に向けます（Y軸回転のみ）
    /// Raycastで地面の高さを検出して配置します。
    /// </summary>
    /// <param name="npc">配置するNPCのTransform</param>
    /// <param name="cameraPos">基準となるカメラ位置</param>
    void PlaceNPC(Transform npc, Transform cameraPos)
    {
        if (npc == null || cameraPos == null || m_DefaultCameraPosTransParent == null) return;

        // 卓の傾きに追従できるよう、高さ・向きは卓基準の上方向で計算する（水平卓では従来と同値）
        Vector3 up = transform.up;

        // カメラからテーブル中心への方向を計算
        Vector3 toCenter = (m_DefaultCameraPosTransParent.position - cameraPos.position).normalized;
        // 外側方向は逆向き
        Vector3 toOutside = -toCenter;

        // NPCの水平位置を計算（高さは仮）
        Vector3 horizontalPos = cameraPos.position + toOutside * m_NPCDistance;

        // Raycastで地面の高さを検出（卓の下方向へ）
        Vector3 rayStart = horizontalPos + up * m_RaycastHeight;
        Vector3 npcPos;

        if (TryFindNpcGround(rayStart, -up, m_RaycastHeight * 2f, out RaycastHit hit))
        {
            // 地面が見つかった場合、その位置 + オフセットを使用
            npcPos = hit.point + up * m_NPCHeight;
            Debug.Log($"NPC配置: 地面検出成功 ({npcPos})");
        }
        else
        {
            // 地面が見つからない場合、警告を出して元の高さ + オフセットを使用
            Debug.LogWarning($"NPC配置: 地面が検出できませんでした。デフォルト高さを使用します。");
            npcPos = horizontalPos + up * m_NPCHeight;
        }

        // NPCの最終位置を設定
        npc.position = npcPos;

        // テーブル中心に向ける（卓面内の回転のみ）
        Vector3 lookDirection = Vector3.ProjectOnPlane(m_DefaultCameraPosTransParent.position - npc.position, up);
        if (lookDirection.sqrMagnitude > 0.0001f)
        {
            npc.rotation = Quaternion.LookRotation(lookDirection, up);
        }
        if (npc.TryGetComponent<CasinoNpcPresentation>(out var presentation))
            presentation.PlaceAtTable(transform, m_DefaultCameraPosTransParent);
    }

    const string CARD_CONTENT_CHILD_NAME = "Inner";

    /// <summary>
    /// カードの内容（スート・ランクの絵柄）の表示/非表示を切り替えます。
    /// カード縁（ルートのMeshRenderer）には影響しません。
    /// </summary>
    /// <param name="card">対象のカードGameObject</param>
    /// <param name="visible">true: 内容を表示 / false: 内容のみ非表示</param>
    void SetCardContentVisible(GameObject card, bool visible)
    {
        if (card == null) return;

        Transform inner = card.transform.Find(CARD_CONTENT_CHILD_NAME);
        if (inner != null && inner.TryGetComponent<MeshRenderer>(out var innerRenderer))
        {
            innerRenderer.enabled = visible;
        }
    }

    /// <summary>
    /// NPC用カメラをHeadPositionに向けて配置します。
    /// 「NPCの足元→HeadPositionへのベクトル」ではなくNPC自身の向き(forward)を基準にすることで、
    /// NPCプレハブごとにHeadPositionのローカル座標(高さ・前方オフセット)がばらついていても、
    /// 常に同じ見え方になるようにします。
    /// </summary>
    /// <param name="camera">配置するカメラのTransform</param>
    /// <param name="headPosition">NPCのHeadPosition Transform</param>
    /// <param name="npc">NPCのTransform（向きの基準）</param>
    void ApplyNpcCameraTransform(Transform camera, Transform headPosition, Transform npc)
    {
        // 距離・高さを適用した位置を計算（NPC自身の向き・上方向を基準にすることで種族差や卓の傾きの影響を受けない）
        Vector3 cameraPos = headPosition.position + npc.forward * m_NPCCameraDistance + npc.up * m_NPCCameraHeight;
        camera.position = cameraPos;

        // HeadPositionを向く
        Vector3 lookDirection = headPosition.position - camera.position;
        if (lookDirection != Vector3.zero)
        {
            camera.rotation = Quaternion.LookRotation(lookDirection, npc.up);
            // 角度オフセットを適用
            camera.Rotate(m_NPCCameraAngleOffset, Space.Self);
        }
    }

    /// <summary>
    /// NPCカメラをNPCのHeadPositionに向けて配置します。
    /// </summary>
    /// <param name="camera">配置するカメラのTransform</param>
    /// <param name="npc">NPCのTransform</param>
    void PlaceNPCCamera(Transform camera, Transform npc)
    {
        if (camera == null || npc == null) return;

        // HeadPositionをタグで検索
        Transform headPosition = FindChildWithTag(npc, "HeadPosition");
        if (headPosition == null)
        {
            Debug.LogWarning($"HeadPosition not found in NPC {npc.name}, using NPC transform instead.");
            headPosition = npc;
        }

        // カメラをNPCの子にする
        camera.SetParent(npc, true);

        ApplyNpcCameraTransform(camera, headPosition, npc);

        Debug.Log($"NPCカメラ配置完了: {npc.name} の HeadPosition に向けて配置");
    }

    /// <summary>
    /// 既存のNPCカメラの位置を現在のパラメータに基づいて更新します（リアルタイム調整用）
    /// </summary>
    void UpdateNPCCameraPositions()
    {
        // ランタイム中かつNPCカメラが存在する場合のみ更新
        if (m_SpawnNPCCameras == null || m_SpawnNPCs == null) return;
        if (m_SpawnNPCCameras.Length != m_SpawnNPCs.Length) return;

        for (int i = 0; i < m_SpawnNPCCameras.Length; i++)
        {
            if (m_SpawnNPCCameras[i] != null && m_SpawnNPCs[i] != null)
            {
                // HeadPositionをタグで検索
                Transform headPosition = FindChildWithTag(m_SpawnNPCs[i].transform, "HeadPosition");
                if (headPosition == null)
                {
                    headPosition = m_SpawnNPCs[i].transform;
                }

                ApplyNpcCameraTransform(m_SpawnNPCCameras[i].transform, headPosition, m_SpawnNPCs[i].transform);
            }
        }
    }

    /// <summary>
    /// 指定されたタグを持つ子オブジェクトを再帰的に検索します。
    /// </summary>
    Transform FindChildWithTag(Transform parent, string tag)
    {
        if (parent == null) return null;

        // 直接の子をチェック
        for (int i = 0; i < parent.childCount; i++)
        {
            Transform child = parent.GetChild(i);
            if (child.CompareTag(tag))
                return child;
        }

        // 再帰的に孫以下をチェック
        for (int i = 0; i < parent.childCount; i++)
        {
            Transform result = FindChildWithTag(parent.GetChild(i), tag);
            if (result != null)
                return result;
        }

        return null;
    }

    /// <summary>
    /// スロットインデックスからベジェ曲線エリア（0~2）を計算します。
    /// PlaceCameraPositionsOnBezier()と同じロジックでt値を算出し、3分割してエリアを決定します。
    /// </summary>
    /// <param name="slotIndex">プレイヤースロットのインデックス</param>
    /// <returns>エリアインデックス（0~2）。エラー時は-1</returns>
    int CalculateAreaIndexFromSlot(int slotIndex)
    {
        int count = m_DefaultCameraPosTrans.Count;
        if (count == 0 || slotIndex < 0 || slotIndex >= count) return -1;

        // PlaceCameraPositionsOnBezier()と同じロジックでt値を計算
        float tNorm = count == 1 ? 0.5f : (float)slotIndex / (count - 1);
        float tMin = 0.5f - m_WaypointSpan * 0.5f;
        float tMax = 0.5f + m_WaypointSpan * 0.5f;
        float t = Mathf.Lerp(tMin, tMax, tNorm);

        // t値を3分割してエリア決定
        if (t < 1f / 3f) return 0;
        else if (t < 2f / 3f) return 1;
        else return 2;
    }

    void Shuffle<T>(T[] array)
    {
        for (int i = array.Length - 1; i > 0; i--)
        {
            int j = Random.Range(0, i + 1);
            (array[i], array[j]) = (array[j], array[i]);
        }
    }

    /// <summary>
    /// 山札を混ぜる。ソロは従来のローカルシャッフル、ネットワークはホストの並びを全員で適用する。
    /// ブラックジャックは1プレイヤー専用のため従来どおりローカルで混ぜる。
    /// </summary>
    async UniTask ShuffleDeckSyncedAsync(CancellationToken token)
    {
        if (m_NetworkBridge == null || !m_NetworkBridge.IsNetworkRound ||
            m_PlayCardPhase == PlayCardType.Blackjack)
        {
            Shuffle(m_SpawnCards);
            PrepareTutorialDeck();
            return;
        }

        if (m_NetworkBridge.RunsLocalAuthority)
            m_NetworkBridge.ServerPublishDeckOrder(m_SpawnCards.Length);

        int[] order = await m_NetworkBridge.ConsumeDeckOrderAsync(token);
        var reordered = new GameObject[m_SpawnCards.Length];
        for (int i = 0; i < order.Length && i < m_SpawnCards.Length; i++)
            reordered[i] = m_SpawnCards[order[i]];
        m_SpawnCards = reordered;
    }

    void PlaceCameraPositionsOnBezier()
    {
        if (m_BezierControlPoints.Count < 2) return;
        int count = m_DefaultCameraPosTrans.Count;
        if (count == 0) return;

        for (int i = 0; i < count; i++)
        {
            float tNorm = count == 1 ? 0.5f : (float)i / (count - 1);
            float tMin = 0.5f - m_WaypointSpan * 0.5f;
            float tMax = 0.5f + m_WaypointSpan * 0.5f;
            float t = Mathf.Lerp(tMin, tMax, tNorm);
            Vector3 pos = EvaluateBezier(m_BezierControlPoints, t);
            Vector3 tangent = EvaluateBezierTangent(m_BezierControlPoints, t);

            m_DefaultCameraPosTrans[i].position = pos;
            // 傾いた卓でもアンカーのロールが破綻しないよう、上方向は卓基準にする
            if (m_DefaultCameraPosTransParent != null)
            {
                Vector3 dir = m_DefaultCameraPosTransParent.position - pos;
                if (dir != Vector3.zero)
                    m_DefaultCameraPosTrans[i].rotation = Quaternion.LookRotation(dir, transform.up);
            }
            else if (tangent != Vector3.zero)
            {
                m_DefaultCameraPosTrans[i].rotation = Quaternion.LookRotation(tangent, transform.up);
            }
        }
    }

    // De Casteljauアルゴリズム（任意の制御点数に対応）
    static Vector3 EvaluateBezier(List<Transform> points, float t)
    {
        int n = points.Count;
        Vector3[] pts = new Vector3[n];
        for (int i = 0; i < n; i++) pts[i] = points[i].position;

        for (int r = 1; r < n; r++)
            for (int i = 0; i < n - r; i++)
                pts[i] = Vector3.Lerp(pts[i], pts[i + 1], t);

        return pts[0];
    }

    // 数値微分で接線を近似
    static Vector3 EvaluateBezierTangent(List<Transform> points, float t)
    {
        const float eps = 0.001f;
        Vector3 p0 = EvaluateBezier(points, Mathf.Max(0f, t - eps));
        Vector3 p1 = EvaluateBezier(points, Mathf.Min(1f, t + eps));
        return (p1 - p0).normalized;
    }

#if UNITY_EDITOR
    void OnDrawGizmosSelected()
    {
        if (m_BezierControlPoints.Count < 2) return;
        foreach (var p in m_BezierControlPoints)
            if (p == null) return;

        const int segments = 60;
        Gizmos.color = Color.cyan;
        Vector3 prev = EvaluateBezier(m_BezierControlPoints, 0f);
        for (int i = 1; i <= segments; i++)
        {
            float t = (float)i / segments;
            Vector3 next = EvaluateBezier(m_BezierControlPoints, t);
            Gizmos.DrawLine(prev, next);
            prev = next;
        }

        // 制御点と接続線
        for (int i = 0; i < m_BezierControlPoints.Count; i++)
        {
            Gizmos.color = (i == 0 || i == m_BezierControlPoints.Count - 1) ? Color.yellow : Color.red;
            Gizmos.DrawWireSphere(m_BezierControlPoints[i].position, 0.1f);
            if (i < m_BezierControlPoints.Count - 1)
            {
                Gizmos.color = Color.gray;
                Gizmos.DrawLine(m_BezierControlPoints[i].position, m_BezierControlPoints[i + 1].position);
            }
        }
    }
#endif

    /// <summary>
    /// m_PlayerSlots の要素数に合わせて、カメラ位置・手札位置・ドロップカード位置を自動同期します。
    /// エディタとランタイムの両方で動作します。
    /// </summary>
    void SyncAllPlayerPositions()
    {
        int targetCount = m_PlayerSlots.Count;
        if (targetCount <= 0) return;

        bool isEditor = false;

#if UNITY_EDITOR
        isEditor = !Application.isPlaying;
#endif

        // 1. m_DefaultCameraPosTrans の同期
        Transform cameraParent = m_DefaultCameraPosTransParent != null ? m_DefaultCameraPosTransParent : transform;

        // 超過分を削除
        while (m_DefaultCameraPosTrans.Count > targetCount)
        {
            int last = m_DefaultCameraPosTrans.Count - 1;
            if (m_DefaultCameraPosTrans[last] != null)
            {
                if (isEditor)
                {
#if UNITY_EDITOR
                    UnityEditor.Undo.DestroyObjectImmediate(m_DefaultCameraPosTrans[last].gameObject);
#endif
                }
                else
                    Destroy(m_DefaultCameraPosTrans[last].gameObject);
            }
            m_DefaultCameraPosTrans.RemoveAt(last);
        }

        // 不足分を生成
        while (m_DefaultCameraPosTrans.Count < targetCount)
        {
            var go = new GameObject($"CameraPos_{m_DefaultCameraPosTrans.Count}");
#if UNITY_EDITOR
            if (isEditor)
                UnityEditor.Undo.RegisterCreatedObjectUndo(go, "Create CameraPos");
#endif
            go.transform.SetParent(cameraParent, false);
            m_DefaultCameraPosTrans.Add(go.transform);
        }

        // 2. m_HandCardList の同期
        Transform handCardParent = m_HandCardParent != null ? m_HandCardParent : transform;

        // 超過分を削除
        while (m_HandCardList.Count > targetCount)
        {
            int last = m_HandCardList.Count - 1;
            if (m_HandCardList[last] != null)
            {
                if (isEditor)
                {
#if UNITY_EDITOR
                    UnityEditor.Undo.DestroyObjectImmediate(m_HandCardList[last].gameObject);
#endif
                }
                else
                    Destroy(m_HandCardList[last].gameObject);
            }
            m_HandCardList.RemoveAt(last);
        }

        // 不足分を生成
        while (m_HandCardList.Count < targetCount)
        {
            var go = new GameObject($"HandCard_{m_HandCardList.Count}");
#if UNITY_EDITOR
            if (isEditor)
                UnityEditor.Undo.RegisterCreatedObjectUndo(go, "Create HandCard");
#endif
            go.transform.SetParent(handCardParent, false);
            m_HandCardList.Add(go.transform);
        }

        // 3. m_HandDropCardChildList の同期
        if (m_HandDropCardParent != null)
        {
            // 超過分を削除
            while (m_HandDropCardChildList.Count > targetCount)
            {
                int last = m_HandDropCardChildList.Count - 1;
                if (m_HandDropCardChildList[last] != null)
                {
                    if (isEditor)
                    {
#if UNITY_EDITOR
                        UnityEditor.Undo.DestroyObjectImmediate(m_HandDropCardChildList[last].gameObject);
#endif
                    }
                    else
                        Destroy(m_HandDropCardChildList[last].gameObject);
                }
                m_HandDropCardChildList.RemoveAt(last);
            }

            // 不足分を生成
            while (m_HandDropCardChildList.Count < targetCount)
            {
                var go = new GameObject($"HandDropCardChild_{m_HandDropCardChildList.Count}");
#if UNITY_EDITOR
                if (isEditor)
                    UnityEditor.Undo.RegisterCreatedObjectUndo(go, "Create HandDropCardChild");
#endif
                go.transform.SetParent(m_HandDropCardParent, false);
                
                // 既存の要素がある場合、その回転をコピー
                if (m_HandDropCardChildList.Count > 0 && m_HandDropCardChildList[0] != null)
                {
                    go.transform.localRotation = m_HandDropCardChildList[0].localRotation;
                }
                
                m_HandDropCardChildList.Add(go.transform);
            }
        }

        // 4. ベジェ曲線上にカメラ位置を配置
        if (m_BezierControlPoints != null && m_BezierControlPoints.Count >= 2)
        {
            bool validBezier = true;
            foreach (var p in m_BezierControlPoints)
            {
                if (p == null)
                {
                    validBezier = false;
                    break;
                }
            }
            if (validBezier)
                PlaceCameraPositionsOnBezier();
        }

        // 5. 手札位置とドロップカード位置を配置
        PlaceHandCards();
        PlaceDropCards();

#if UNITY_EDITOR
        if (isEditor)
        {
            UnityEditor.EditorUtility.SetDirty(this);
            Debug.Log($"プレイヤースロット数 {targetCount} に合わせて位置を同期しました");
        }
#endif
    }

    [ContextMenu("Set Card Prefabs")]
    void SetCardPrefabs()
    {
#if UNITY_EDITOR
        string folderPath = "Assets/Prefabs/PlayingCards";

        // フォルダ内の全サブフォルダも含めてログ出力
        string[] allFolders = UnityEditor.AssetDatabase.GetSubFolders(folderPath);
        Debug.Log($"── サブフォルダ一覧 ({allFolders.Length}件) ──");
        foreach (var f in allFolders)
        {
            string[] subGuids = UnityEditor.AssetDatabase.FindAssets("t:Prefab", new[] { f });
        }

        // 直下のプレハブ数
        string[] rootGuids = UnityEditor.AssetDatabase.FindAssets("t:Prefab", new[] { folderPath });
        Debug.Log($"── 全体検索結果: {rootGuids.Length}件 ──");

        var paths = new string[rootGuids.Length];
        for (int i = 0; i < rootGuids.Length; i++)
            paths[i] = UnityEditor.AssetDatabase.GUIDToAssetPath(rootGuids[i]);

        System.Array.Sort(paths);

        m_CardPrefabs = new GameObject[paths.Length];
        for (int i = 0; i < paths.Length; i++)
            m_CardPrefabs[i] = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(paths[i]);

        UnityEditor.EditorUtility.SetDirty(this);
        Debug.Log($"カードプレハブを {paths.Length} 件セットしました");
#endif
    }
    #endregion

    #region バカラ
    /// <summary>
    /// バカラゲームのメイン制御メソッド
    /// </summary>
    async UniTask BaccaratCtrl(bool skipRule = false)
    {
        m_BaccaratReadCts?.Cancel();
        CameraManager.Instance.UICanvasCtrl.ClearCasinoRoundResult(this);
        BeginTutorialCards(SpaceCasino.UI.TutorialCasinoGame.Baccarat);
        var ui = CameraManager.Instance.ModelUICameraCtrl.PlayCard;
        var baccaratUI = ui.BaccaratGroup;

        ui.BaccaratGroup.BaccaratParent.gameObject.SetActive(true);

        // 初期化処理
        if (m_BaccaratTempBets != null)
            m_BaccaratTempBets.Clear();
        UpdateBaccaratWagerText();
        InitializeBaccaratOverlays();
        InitializeBetConfirmButton();

        // NPC数選択UI表示（ポーカーと同じロジック）
        /*
            AllMaterialSetTransparent(ui.PokerGroup.RulePanel.MeshR.materials, 0.0f);
            if (ui.PokerGroup.RulePanel.TMP != null)
                ui.PokerGroup.RuleTMpro.color = new Color(ui.PokerGroup.RuleTMpro.color.r, ui.PokerGroup.RuleTMpro.color.g, ui.PokerGroup.RuleTMpro.color.b, 0.0f);
            if (ui.PokerGroup.RuleTMpro != null)
                ui.PokerGroup.RuleTMpro.color = new Color(ui.PokerGroup.RuleTMpro.color.r, ui.PokerGroup.RuleTMpro.color.g, ui.PokerGroup.RuleTMpro.color.b, 0.0f);
            if (ui.PokerGroup.NPCCountTitleText != null)
                ui.PokerGroup.NPCCountTitleText.color = new Color(ui.PokerGroup.NPCCountTitleText.color.r, ui.PokerGroup.NPCCountTitleText.color.g, ui.PokerGroup.NPCCountTitleText.color.b, 0.0f);
            AllMaterialSetTransparent(ui.PokerGroup.NPCCountField.materials, 0.0f);
            ui.PokerGroup.NPCCountFieldText.color = new Color(ui.PokerGroup.NPCCountFieldText.color.r, ui.PokerGroup.NPCCountFieldText.color.g, ui.PokerGroup.NPCCountFieldText.color.b, 0.0f);
            AllMaterialSetTransparent(ui.PokerGroup.NPCCountAdd.materials, 0.0f);
            AllMaterialSetTransparent(ui.PokerGroup.NPCCountRemove.materials, 0.0f);
            AllMaterialSetTransparent(ui.PokerGroup.RuleDecision.materials, 0.0f);
            if (ui.PokerGroup.RuleDecisionTMpro != null)
                ui.PokerGroup.RuleDecisionTMpro.color = new Color(ui.PokerGroup.RuleDecisionTMpro.color.r, ui.PokerGroup.RuleDecisionTMpro.color.g, ui.PokerGroup.RuleDecisionTMpro.color.b, 0.0f);
            */

        /*
        var fadeInTasks = new List<UniTask>
        {
            AllMaterialDOFade(ui.PokerGroup.RulePanel.MeshR.materials, 1.0f),
            ui.PokerGroup.RulePanel.TMP.DOFade(1.0f, 0.2f).AsyncWaitForCompletion().AsUniTask(),
            AllMaterialDOFade(ui.PokerGroup.NPCCountField.materials, 1.0f),
            ui.PokerGroup.NPCCountFieldText.DOFade(1.0f, 0.2f).AsyncWaitForCompletion().AsUniTask(),
            AllMaterialDOFade(ui.PokerGroup.NPCCountAdd.materials, 1.0f),
            AllMaterialDOFade(ui.PokerGroup.NPCCountRemove.materials, 1.0f),
            AllMaterialDOFade(ui.PokerGroup.RuleDecision.materials, 1.0f)
        };
        if (ui.PokerGroup.RuleTMpro != null)
            fadeInTasks.Add(ui.PokerGroup.RuleTMpro.DOFade(1.0f, 0.2f).AsyncWaitForCompletion().AsUniTask());
        if (ui.PokerGroup.NPCCountTitleText != null)
            fadeInTasks.Add(ui.PokerGroup.NPCCountTitleText.DOFade(1.0f, 0.2f).AsyncWaitForCompletion().AsUniTask());
        if (ui.PokerGroup.RuleDecisionTMpro != null)
            fadeInTasks.Add(ui.PokerGroup.RuleDecisionTMpro.DOFade(1.0f, 0.2f).AsyncWaitForCompletion().AsUniTask());
        */
        if (!skipRule)
        {
            await TutorialAwait(CameraManager.Instance.ModelUICameraCtrl.ShowRule(m_BacarratRule));

            // 決定ボタン待機
            var decisionTcs = new UniTaskCompletionSource();
            var escapeTcs = new UniTaskCompletionSource();

            // キャンセルボタンはESCと同じ「ルール選択に戻る」動作にする
            var cancelBackEvent = new UnityEngine.Events.UnityEvent();
            cancelBackEvent.AddListener(() => escapeTcs.TrySetResult());
            await TutorialAwait(CameraManager.Instance.UICanvasCtrl.ShowCancelPanel(cancelBackEvent));

            // ルール確認中のESCはルール選択画面に戻る
            m_EscapeAction.canceled -= OnEscapePressed;
            Action<InputAction.CallbackContext> ruleEscapeHandler = (ctx) => escapeTcs.TrySetResult();
            m_EscapeAction.canceled += ruleEscapeHandler;
            m_EscapeAction.Enable();

            if (ui.RuleDecision != null)
                RegisterButtonAction(ui.RuleDecision.gameObject, decisionTcs);

            int ruleWinner = await TutorialAwait(UniTask.WhenAny(decisionTcs.Task, escapeTcs.Task));

            m_EscapeAction.canceled -= ruleEscapeHandler;
            m_EscapeAction.canceled += OnEscapePressed;
            m_EscapeAction.Disable();

            if (ui.RuleDecision != null)
                RemoveButtonAction(ui.RuleDecision.gameObject, decisionTcs);

            await TutorialAwait(CameraManager.Instance.UICanvasCtrl.HideCancelPanel());

            if (ruleWinner == 1) // ESCが押された → ルール選択画面に戻る
            {
                // ルール確認中のキャンセルパネル表示によって InteractionFixedCamera が
                // false に上書きされている場合があるため、ここで明示的に再アサートする。
                CameraManager.Instance.Casino_MainCameraCtrl.DisableCameraControl(true);

                await TutorialAwait(UniTask.WaitUntil(() => !CameraManager.Instance.ModelUICameraCtrl.isClickAnimation));
                await TutorialAwait(CameraManager.Instance.ModelUICameraCtrl.HideRule());
                ui.BaccaratGroup.BaccaratParent.gameObject.SetActive(false);
                await TutorialAwait(SelectPlayingCardRule());
                return;
            }
        }

        // NPC数を取得
        int npcCount = Mathf.Clamp(ui.NPCCount, 0, ModelUICameraCtrl.PlayCardUI.Porker.MAX_NPC_COUNT);
        Debug.Log($"バカラゲーム設定: プレイヤー1人 + NPC {npcCount}人");

        if (!skipRule && m_NetworkBridge != null && m_NetworkBridge.IsNetworkTable)
            await TutorialAwait(StartSelectedNetworkGameAsync(PlayCardType.Baccarat, npcCount, TutorialCardToken));

        // m_PlayerSlotsを動的生成
        // プレイヤーの席は0〜npcCount番目（最大0〜4）の中からランダムに決定し、
        // 残りの席にNPCを詰めることでNPCの席と重複しないようにする
        m_PlayerSlots.Clear();

        if (m_NetworkBridge != null && m_NetworkBridge.IsNetworkRound)
        {
            await TutorialAwait(BuildNetworkBaccaratSlotsAsync(npcCount, TutorialCardToken));
        }
        else
        {
            List<PlayerSlot> baccaratNpcSlots = new List<PlayerSlot>();
            for (int i = 0; i < npcCount; i++)
            {
                baccaratNpcSlots.Add(new PlayerSlot
                {
                    isLocalPlayer = false,
                    isNPC = true,
                    chips = 1000,
                    npcInitialChips = 1000,
                    npcStrength = (NpcStrength)Random.Range(0, 5)
                });
            }

            PlayerSlot baccaratLocalPlayerSlot = new PlayerSlot
            {
                isLocalPlayer = true,
                isNPC = false,
                chips = m_CharaSO != null ? m_CharaSO.StarChip : 1000,
                npcInitialChips = 0,
                npcStrength = NpcStrength.Normal
            };

            m_PlayerSlots.AddRange(baccaratNpcSlots);
            m_PlayerSlots.Insert(Random.Range(0, npcCount + 1), baccaratLocalPlayerSlot);
        }

        /*
        var fadeOutTasks = new List<UniTask>
        {
            AllMaterialDOFade(ui.PokerGroup.RulePanel.MeshR.materials, 0.0f),
            ui.PokerGroup.RulePanel.TMP.DOFade(0.0f, 0.2f).AsyncWaitForCompletion().AsUniTask(),
            AllMaterialDOFade(ui.PokerGroup.NPCCountField.materials, 0.0f),
            ui.PokerGroup.NPCCountFieldText.DOFade(0.0f, 0.2f).AsyncWaitForCompletion().AsUniTask(),
            AllMaterialDOFade(ui.PokerGroup.NPCCountAdd.materials, 0.0f),
            AllMaterialDOFade(ui.PokerGroup.NPCCountRemove.materials, 0.0f),
            AllMaterialDOFade(ui.PokerGroup.RuleDecision.materials, 0.0f)
        };
        if (ui.PokerGroup.RuleTMpro != null)
            fadeOutTasks.Add(ui.PokerGroup.RuleTMpro.DOFade(0.0f, 0.2f).AsyncWaitForCompletion().AsUniTask());
        if (ui.PokerGroup.NPCCountTitleText != null)
            fadeOutTasks.Add(ui.PokerGroup.NPCCountTitleText.DOFade(0.0f, 0.2f).AsyncWaitForCompletion().AsUniTask());
        if (ui.PokerGroup.RuleDecisionTMpro != null)
            fadeOutTasks.Add(ui.PokerGroup.RuleDecisionTMpro.DOFade(0.0f, 0.2f).AsyncWaitForCompletion().AsUniTask());

        await UniTask.WhenAll(fadeOutTasks);
        ui.PokerGroup.RuleSettingParent.gameObject.SetActive(false);
        */
        await TutorialAwait(UniTask.WaitUntil(() => !CameraManager.Instance.ModelUICameraCtrl.isClickAnimation));
        await TutorialAwait(CameraManager.Instance.ModelUICameraCtrl.HideRule());

        // ここでディーラーNPCを生成（PlayCardの卓に必ず1体ポップさせる）
        await TutorialAwait(SpawnDealerNpcIfNeeded());

        // プレイヤーのカメラ位置へ移動（ポーカーと同じロジック）
        int playerSlotIndex = -1;
        for (int i = 0; i < m_PlayerSlots.Count; i++)
        {
            if (m_PlayerSlots[i].isLocalPlayer)
            {
                playerSlotIndex = i;
                break;
            }
        }

        /*
        if (playerSlotIndex != -1 && playerSlotIndex < m_DefaultCameraPosTrans.Count)
        {
            var targetCameraPos = m_DefaultCameraPosTrans[playerSlotIndex];

            await UniTask.WhenAll(
                CameraManager.Instance.Casino_MainCameraCtrl.transform
                    .DOMove(targetCameraPos.position, 0.5f)
                    .AsyncWaitForCompletion().AsUniTask(),
                CameraManager.Instance.Casino_MainCameraCtrl.transform
                    .DORotateQuaternion(targetCameraPos.rotation, 0.5f)
                    .AsyncWaitForCompletion().AsUniTask()
            );
        }
        */
        // 着席位置・固定FOVを瞬間適用する（ShowChips はこれと並行）
        await TutorialAwait(UniTask.WhenAll(
            CameraManager.Instance.UICanvasCtrl.PlayGameTransitionAsync(() =>
            {
                var cam = CameraManager.Instance.Casino_MainCameraCtrl;
                // ブラックジャックと同様、卓に寄りすぎるので向きは変えずに視線方向へ後退させる
                cam.transform.position =
                    m_BaccaratCameraPos.position - m_BaccaratCameraPos.forward * (m_BaccaratCameraPullBack * TableScale);
                cam.SnapToRotation(m_BaccaratCameraPos.rotation);
                // プレイ中はユーザーのFOV設定に依存しない固定FOVへ（離脱時は m_SaveCameraFov に復元される）
                CameraManager.Instance.FOVFitter.fieldOfViewDegree = m_PlayCardFixedFov;
                CameraManager.Instance.FOVFitter.ApplyImmediately();

                // 絞りはカメラ移動の後（コールバックの末尾）に置く。理由はポーカー側と同じ。
                // m_HasSeated もここで立てる。ここだけ ShowChips と WhenAll しているため、
                // コールバックの外に置くと数フレーム遅れ、その窓で離脱すると
                // wasSeated が false と読まれてカメラ復帰のカットが走らず、寄り画に取り残される
                ApplySeatedCameraFloating(true, immediate: true);
                m_HasSeated = true;
            }),
            CameraManager.Instance.ModelUICameraCtrl.ShowChips(3, true)
            ));
        await TutorialAwait(CameraManager.Instance.ModelUICameraCtrl.SetCurrentChipsHeldValue());

        // ベット配列の初期化
        int slotCount = m_PlayerSlots.Count;
        m_BaccaratPlayerBets = new int[slotCount];
        m_BaccaratBankerBets = new int[slotCount];
        m_BaccaratTieBets = new int[slotCount];
        m_BaccaratPlayerPairBets = new int[slotCount];
        m_BaccaratBankerPairBets = new int[slotCount];

        // カードリストの初期化
        m_BaccaratPlayerCards = new List<GameObject>();
        m_BaccaratBankerCards = new List<GameObject>();

        // カードデッキの生成とシャッフル
        if (m_SpawnCards != null)
        {
            await TutorialAwait(CardFadeOut());

            foreach (var card in m_SpawnCards)
            {
                if (card != null)
                    Destroy(card);
            }
        }

        // バカラではジョーカーを除外してデッキを生成する
        var baccaratPrefabs = m_CardPrefabs
            .Where(p => p != null && p.name.IndexOf("Joker", System.StringComparison.OrdinalIgnoreCase) < 0)
            .ToArray();
        var spawnTasks = new UniTask[baccaratPrefabs.Length];
        var ops = new AsyncInstantiateOperation<GameObject>[baccaratPrefabs.Length];
        for (int i = 0; i < baccaratPrefabs.Length; i++)
        {
            ops[i] = UnityEngine.Object.InstantiateAsync(baccaratPrefabs[i], m_DeckParent);
            spawnTasks[i] = ops[i].ToUniTask(cancellationToken: TutorialCardToken);
        }

        await TutorialAwait(UniTask.WhenAll(spawnTasks));

        m_SpawnCards = new GameObject[baccaratPrefabs.Length];
        for (int i = 0; i < ops.Length; i++)
        {
            m_SpawnCards[i] = ops[i].Result[0];
            m_SpawnCards[i].transform.localPosition = Vector3.zero;
            m_SpawnCards[i].transform.localRotation = Quaternion.identity;
        }

        await TutorialAwait(ShuffleDeckSyncedAsync(TutorialCardToken));
#if UNITY_EDITOR || SPACECASINO_DEBUG
        ApplyDebugBaccaratCards();
#endif
        AlignObjectsCentered(
            m_SpawnCards.Select(card => card.transform).ToList(),
            m_DeckParent.position,
            -transform.up, // 山札は卓の下方向へ積む（傾いた卓に追従）
            m_DefaultDeckSpace * TableScale // 卓ローカル単位なのでワールドへ直す
        );

        //m_BaccaratFlow = BaccaratFlow.Betting;

        if (m_NetworkBridge != null && m_NetworkBridge.IsNetworkRound)
        {
            BeginRoundPresentation(useSeatChips: true);
            await TutorialAwait(RunBaccaratNetworkBettingAsync(ui, TutorialCardToken));
        }
        else
        {
            // プレイヤーのベット処理（新版：複数ベット対応）
            BeginRoundPresentation(useSeatChips: true);
            long[] bets = await TutorialAwait(CollectBaccaratMultipleBetsAsync(ui));
            ApplyBaccaratBetPayload(playerSlotIndex, bets);
            SaveChipsToCharaSO();
            await TutorialAwait(CameraManager.Instance.ModelUICameraCtrl.SetCurrentChipsHeldValue());

            // NPCのベット処理（全員同時）
            for (int i = 0; i < m_PlayerSlots.Count; i++)
            {
                if (m_PlayerSlots[i].isNPC)
                    DecideNpcBaccaratBet(i);
            }
        }

        // 全スロットのベット合計をポットに設定してUIに反映
        m_Pot = 0;
        for (int i = 0; i < m_PlayerSlots.Count; i++)
        {
            m_Pot += m_BaccaratPlayerBets[i] + m_BaccaratBankerBets[i] + m_BaccaratTieBets[i]
                   + m_BaccaratPlayerPairBets[i] + m_BaccaratBankerPairBets[i];
        }
        _ = SetCurrentPotValue();

        //m_BaccaratFlow = BaccaratFlow.InitialDeal;

        ShowBaccaratCardAreaLabels();

        // 初期カード配布（プレイヤー・バンカー交互に2枚ずつ）
        int cardIndex = 0;
        Sequence dealSeq = DOTween.Sequence();

        // 1枚目: Player
        var card1 = m_SpawnCards[cardIndex++];
        card1.transform.SetParent(m_BaccaratPlayerCardParent, true);
        m_BaccaratPlayerCards.Add(card1);
        AudioManager.Instance.PlaySE(SeType.PlayCardCardMove);
        _ = dealSeq.Append(card1.transform.DOMove(m_BaccaratPlayerCardParent.position, 0.15f));
        _ = dealSeq.Join(card1.transform.DOLocalRotateQuaternion(Quaternion.identity, 0.15f));

        // 2枚目: Banker
        var card2 = m_SpawnCards[cardIndex++];
        card2.transform.SetParent(m_BaccaratBankerCardParent, true);
        m_BaccaratBankerCards.Add(card2);
        AudioManager.Instance.PlaySE(SeType.PlayCardCardMove);
        _ = dealSeq.Append(card2.transform.DOMove(m_BaccaratBankerCardParent.position, 0.15f));
        _ = dealSeq.Join(card2.transform.DOLocalRotateQuaternion(Quaternion.identity, 0.15f));

        // 3枚目: Player
        var card3 = m_SpawnCards[cardIndex++];
        card3.transform.SetParent(m_BaccaratPlayerCardParent, true);
        m_BaccaratPlayerCards.Add(card3);
        AudioManager.Instance.PlaySE(SeType.PlayCardCardMove);
        _ = dealSeq.Append(card3.transform.DOMove(m_BaccaratPlayerCardParent.position, 0.15f));
        _ = dealSeq.Join(card3.transform.DOLocalRotateQuaternion(Quaternion.identity, 0.15f));

        // 4枚目: Banker
        var card4 = m_SpawnCards[cardIndex++];
        card4.transform.SetParent(m_BaccaratBankerCardParent, true);
        m_BaccaratBankerCards.Add(card4);
        AudioManager.Instance.PlaySE(SeType.PlayCardCardMove);
        _ = dealSeq.Append(card4.transform.DOMove(m_BaccaratBankerCardParent.position, 0.15f));
        _ = dealSeq.Join(card4.transform.DOLocalRotateQuaternion(Quaternion.identity, 0.15f));

        await TutorialAwait(dealSeq.AsyncWaitForCompletion().AsUniTask());

        // カードを広げる
        await TutorialAwait(SpreadBaccaratCards());

        //m_BaccaratFlow = BaccaratFlow.ThirdCardDraw;

        // 3枚目のカード判定（簡易ルール：5点以下で引く）
        int playerTotal = CalculateBaccaratHandTotal(m_BaccaratPlayerCards);
        int bankerTotal = CalculateBaccaratHandTotal(m_BaccaratBankerCards);

        bool playerDraw = playerTotal <= 5;
        bool bankerDraw = bankerTotal <= 5;

        if (playerDraw)
        {
            var card = m_SpawnCards[cardIndex++];
            card.transform.SetParent(m_BaccaratPlayerCardParent, true);
            m_BaccaratPlayerCards.Add(card);

            // 位置と回転を同時にアニメーション
            AudioManager.Instance.PlaySE(SeType.PlayCardCardMove);
            await TutorialAwait(UniTask.WhenAll(
                card.transform.DOMove(m_BaccaratPlayerCardParent.position, 0.15f).AsyncWaitForCompletion().AsUniTask(),
                card.transform.DOLocalRotateQuaternion(Quaternion.identity, 0.15f).AsyncWaitForCompletion().AsUniTask()
            ));

            await TutorialAwait(SpreadBaccaratCards());
        }

        if (bankerDraw)
        {
            var card = m_SpawnCards[cardIndex++];
            card.transform.SetParent(m_BaccaratBankerCardParent, true);
            m_BaccaratBankerCards.Add(card);

            // 位置と回転を同時にアニメーション
            AudioManager.Instance.PlaySE(SeType.PlayCardCardMove);
            await TutorialAwait(UniTask.WhenAll(
                card.transform.DOMove(m_BaccaratBankerCardParent.position, 0.15f).AsyncWaitForCompletion().AsUniTask(),
                card.transform.DOLocalRotateQuaternion(Quaternion.identity, 0.15f).AsyncWaitForCompletion().AsUniTask()
            ));

            await TutorialAwait(SpreadBaccaratCards());
        }

        // 最後の配札が落ち着いてから、カードを読む時間を取る。
        using (var reading = CancellationTokenSource.CreateLinkedTokenSource(
            destroyCancellationToken, TutorialCardToken))
        {
            m_BaccaratReadCts?.Cancel();
            m_BaccaratReadCts = reading;
            bool canceled;
            try
            {
                canceled = await UniTask.Delay(TimeSpan.FromSeconds(1.2f),
                    cancellationToken: reading.Token).SuppressCancellationThrow();
            }
            finally
            {
                if (m_BaccaratReadCts == reading) m_BaccaratReadCts = null;
            }
            // 離席・切断・新しいラウンドが待機を取り消した場合、精算へ進めない。
            if (canceled) return;
        }

        //m_BaccaratFlow = BaccaratFlow.Result;

        // 勝敗判定と配当
        playerTotal = CalculateBaccaratHandTotal(m_BaccaratPlayerCards);
        bankerTotal = CalculateBaccaratHandTotal(m_BaccaratBankerCards);
        int winner = DetermineBaccaratWinner(playerTotal, bankerTotal);

        Debug.Log($"バカラ結果 - Player: {playerTotal}, Banker: {bankerTotal}, Winner: {winner}");

        // 配当計算と適用
        int localPlayerPayout = 0;
        CasinoResultOutcome localBaccaratOutcome = CasinoResultOutcome.Lose;
        BaccaratWinningBet localWinningBets = BaccaratWinningBet.None;
        BaccaratWinningBet localPushedBets = BaccaratWinningBet.None;
        BaccaratWinningBet localLosingBets = BaccaratWinningBet.None;
        for (int i = 0; i < m_PlayerSlots.Count; i++)
        {
            int payout = CalculateBaccaratPayout(i, winner, playerTotal, bankerTotal);
            m_PlayerSlots[i].chips += payout;

            if (m_PlayerSlots[i].isLocalPlayer)
            {
                SaveChipsToCharaSO();
                localPlayerPayout = payout;
                localWinningBets = GetWinningBaccaratBets(i, winner);
                BaccaratWinningBet placedBets = GetPlacedBaccaratBets(i);
                localPushedBets = winner == 0 ? placedBets &
                    (BaccaratWinningBet.Player | BaccaratWinningBet.Banker) : BaccaratWinningBet.None;
                localLosingBets = placedBets & ~(localWinningBets | localPushedBets);
                // 返金と的中を分ける。複数ベットの収支がゼロでも、的中した賭けは的中として伝える。
                bool pushed = winner == 0 && (m_BaccaratPlayerBets[i] > 0 || m_BaccaratBankerBets[i] > 0);
                localBaccaratOutcome = localWinningBets != BaccaratWinningBet.None ? CasinoResultOutcome.Win :
                    pushed ? CasinoResultOutcome.Draw : CasinoResultOutcome.Lose;
                SpaceCasino.UI.TutorialCasino.Settled(this, winner == 1 && payout > m_BaccaratPlayerBets[i]);
            }
        }

        await TutorialAwait(UniTask.Delay(TimeSpan.FromSeconds(0.35f)));

        // 所持チップをUIに反映（ポットを0にするアニメーションと同時実行）
        m_Pot = 0;
        await TutorialAwait(UniTask.WhenAll(
            CameraManager.Instance.ModelUICameraCtrl.SetCurrentChipsHeldValue(),
            SetCurrentPotValue()
        ));

        // 結果表示
        //await UniTask.Delay(2000);

        string baccaratResultText = winner switch
        {
            0 => GetLocalizedSD(m_CasinoTextTable?.SD_BaccaratTieWin,    "Tie Win"),
            1 => GetLocalizedSD(m_CasinoTextTable?.SD_BaccaratPlayerWin, "Player Win"),
            _ => GetLocalizedSD(m_CasinoTextTable?.SD_BaccaratBankerWin, "Banker Win"),
        };
        ui.ShowDown.UpTo2People.SetUpTo2PeopleWinnerText(baccaratResultText);
        string payoutSign = localPlayerPayout > 0 ? "+" : localPlayerPayout < 0 ? "-" : string.Empty;
        ui.ShowDown.isWinTMP.text = $"{payoutSign}{Mathf.Abs(localPlayerPayout)}";
        if (localBaccaratOutcome == CasinoResultOutcome.Win)
            AudioManager.Instance.PlaySE(SeType.PlayCardBaccaratResultWin);
        else if (localBaccaratOutcome == CasinoResultOutcome.Lose)
            AudioManager.Instance.PlaySE(SeType.PlayCardBaccaratResultLose);
        ApplyShowDownFont(ui.ShowDown);
        CameraManager.Instance.ModelUICameraCtrl.ShowGroup(ui.ShowDown.ShowDownGroup).Forget();
        PresentCardResult(CasinoGameKind.Baccarat, localBaccaratOutcome,
            localPlayerPayout, CasinoResultReason.BaccaratTotals, playerTotal, bankerTotal,
            winningBaccaratBets: localWinningBets, pushedBaccaratBets: localPushedBets,
            losingBaccaratBets: localLosingBets);

        HideBaccaratCardAreaLabels();

        // ゲーム終了処理
        await TutorialAwait(EndBaccarat(ui));
    }

    /// <summary>精算理由の表示用に、この席が賭けた種類を取り出す。</summary>
    BaccaratWinningBet GetPlacedBaccaratBets(int slotIndex)
    {
        BaccaratWinningBet bets = BaccaratWinningBet.None;
        if (m_BaccaratPlayerBets[slotIndex] > 0) bets |= BaccaratWinningBet.Player;
        if (m_BaccaratBankerBets[slotIndex] > 0) bets |= BaccaratWinningBet.Banker;
        if (m_BaccaratTieBets[slotIndex] > 0) bets |= BaccaratWinningBet.Tie;
        if (m_BaccaratPlayerPairBets[slotIndex] > 0) bets |= BaccaratWinningBet.PlayerPair;
        if (m_BaccaratBankerPairBets[slotIndex] > 0) bets |= BaccaratWinningBet.BankerPair;
        return bets;
    }

    /// <summary>確定したカードとベットから的中先だけを取り出す。配当とチップは変更しない。</summary>
    BaccaratWinningBet GetWinningBaccaratBets(int slotIndex, int winner)
    {
        BaccaratWinningBet bets = BaccaratWinningBet.None;
        if (winner == 1 && m_BaccaratPlayerBets[slotIndex] > 0) bets |= BaccaratWinningBet.Player;
        if (winner == 2 && m_BaccaratBankerBets[slotIndex] > 0) bets |= BaccaratWinningBet.Banker;
        if (winner == 0 && m_BaccaratTieBets[slotIndex] > 0) bets |= BaccaratWinningBet.Tie;
        if (m_BaccaratPlayerPairBets[slotIndex] > 0 && m_BaccaratPlayerCards.Count >= 2 &&
            CardData.GetOrCreate(m_BaccaratPlayerCards[0]).rank == CardData.GetOrCreate(m_BaccaratPlayerCards[1]).rank)
            bets |= BaccaratWinningBet.PlayerPair;
        if (m_BaccaratBankerPairBets[slotIndex] > 0 && m_BaccaratBankerCards.Count >= 2 &&
            CardData.GetOrCreate(m_BaccaratBankerCards[0]).rank == CardData.GetOrCreate(m_BaccaratBankerCards[1]).rank)
            bets |= BaccaratWinningBet.BankerPair;
        return bets;
    }

    /// <summary>各席のバカラベットを自席・リモート席・NPC席の3分岐で同期する。</summary>
    async UniTask RunBaccaratNetworkBettingAsync(ModelUICameraCtrl.PlayCardUI ui, CancellationToken token)
    {
        for (int slotIndex = 0; slotIndex < m_PlayerSlots.Count; slotIndex++)
        {
            m_NetworkInputPhase = "bet/" + slotIndex;
            PlayerSlot slot = m_PlayerSlots[slotIndex];
            if (slot.isLocalPlayer)
            {
                bool detachedInput = m_NetworkBridge.Session.DetachedAuthorityEnabled;
                long[] submitted = null;
                if (detachedInput)
                    await CollectDetachedCardInputAsync(SpaceCasino.Network.PlayCardDecisionType.BaccaratBet,
                        () => CollectBaccaratMultipleBetsAsync(ui), result => result, token);
                else
                {
                    m_NetworkBridge.PrepareMyInput(SpaceCasino.Network.PlayCardDecisionType.BaccaratBet);
                    submitted = await CollectBaccaratMultipleBetsAsync(ui);
                }

                ui.BaccaratGroup.BettingAreaParentGroup.gameObject.SetActive(false);
                foreach (var overlay in new[] { ui.BaccaratGroup.PlayerOverlay, ui.BaccaratGroup.BankerOverlay,
                    ui.BaccaratGroup.TieOverlay, ui.BaccaratGroup.PlayerPairOverlay, ui.BaccaratGroup.BankerPairOverlay })
                    if (overlay != null) overlay.MeshR.gameObject.SetActive(false);

                if (!detachedInput) m_NetworkBridge.SubmitMyInput(
                    SpaceCasino.Network.PlayCardDecisionType.BaccaratBet, submitted);

                long[] confirmed = await m_NetworkBridge.ConsumeBaccaratBetAsync(slotIndex, token);
                ApplyBaccaratBetPayload(slotIndex, confirmed);
                SaveChipsToCharaSO();
                m_NetworkInputPhase = "chips-ui";
                await CameraManager.Instance.ModelUICameraCtrl.SetCurrentChipsHeldValue();
            }
            else if (slot.isRemotePlayer)
            {
                if (m_NetworkBridge.RunsLocalAuthority)
                {
                    long[] input = await m_NetworkBridge.ServerAwaitRemoteAsync(
                        slotIndex, SpaceCasino.Network.PlayCardDecisionType.BaccaratBet, token);
                    long[] resolved = input ?? BuildNpcBaccaratBetPayload(slotIndex);
                    m_NetworkBridge.PublishBaccaratBet(slotIndex, resolved);
                }

                long[] confirmed = await m_NetworkBridge.ConsumeBaccaratBetAsync(slotIndex, token);
                ApplyBaccaratBetPayload(slotIndex, confirmed);
                Debug.Log($"リモートプレイヤー[{slot.remoteName}]のバカラベットを確定しました");
            }
            else
            {
                if (m_NetworkBridge.RunsLocalAuthority)
                    m_NetworkBridge.PublishBaccaratBet(slotIndex, BuildNpcBaccaratBetPayload(slotIndex));

                long[] confirmed = await m_NetworkBridge.ConsumeBaccaratBetAsync(slotIndex, token);
                ApplyBaccaratBetPayload(slotIndex, confirmed);
            }
        }
    }

    /// <summary>既存NPC AIの結果を、5種類のベットを保持するDecisionペイロードへ変換する。</summary>
    long[] BuildNpcBaccaratBetPayload(int slotIndex)
    {
        int chipsBeforeDecision = m_PlayerSlots[slotIndex].chips;
        ClearBaccaratBets(slotIndex);
        DecideNpcBaccaratBet(slotIndex);
        long[] payload = CaptureBaccaratBetPayload(slotIndex);
        m_PlayerSlots[slotIndex].chips = chipsBeforeDecision;
        ClearBaccaratBets(slotIndex);
        return payload;
    }

    long[] CaptureBaccaratBetPayload(int slotIndex)
    {
        return new long[]
        {
            m_BaccaratPlayerBets[slotIndex],
            m_BaccaratBankerBets[slotIndex],
            m_BaccaratTieBets[slotIndex],
            m_BaccaratPlayerPairBets[slotIndex],
            m_BaccaratBankerPairBets[slotIndex],
        };
    }

    void ApplyBaccaratBetPayload(int slotIndex, long[] payload)
    {
        ClearBaccaratBets(slotIndex);
        int remaining = Mathf.Max(0, m_PlayerSlots[slotIndex].chips);
        m_BaccaratPlayerBets[slotIndex] = ReadBaccaratBet(payload, 0, ref remaining);
        m_BaccaratBankerBets[slotIndex] = ReadBaccaratBet(payload, 1, ref remaining);
        m_BaccaratTieBets[slotIndex] = ReadBaccaratBet(payload, 2, ref remaining);
        m_BaccaratPlayerPairBets[slotIndex] = ReadBaccaratBet(payload, 3, ref remaining);
        m_BaccaratBankerPairBets[slotIndex] = ReadBaccaratBet(payload, 4, ref remaining);
        m_PlayerSlots[slotIndex].chips = remaining;
    }

    static int ReadBaccaratBet(long[] payload, int index, ref int remaining)
    {
        if (payload == null || index >= payload.Length)
            return 0;

        int requested = (int)Math.Min(Math.Max(payload[index], 0L), int.MaxValue);
        int accepted = Mathf.Min(requested, remaining);
        remaining -= accepted;
        return accepted;
    }

    void ClearBaccaratBets(int slotIndex)
    {
        m_BaccaratPlayerBets[slotIndex] = 0;
        m_BaccaratBankerBets[slotIndex] = 0;
        m_BaccaratTieBets[slotIndex] = 0;
        m_BaccaratPlayerPairBets[slotIndex] = 0;
        m_BaccaratBankerPairBets[slotIndex] = 0;
    }

    /// <summary>
    /// プレイヤーのベット処理
    /// </summary>
    /*
    async UniTask RunBaccaratBettingAsync(ModelUICameraCtrl.PlayCardUI ui, int playerSlotIndex)
    {
        var baccaratUI = ui.BaccaratGroup;

        // ベットUI表示
        ui.BaccaratGroup.BettingAreaParent.gameObject.SetActive(true);

        AllMaterialSetTransparent(ui.BaccaratGroup.BettingTieSet.MeshR.materials, 0.0f);
        ui.BaccaratGroup.BettingTieSet.TMP.color =
            new Color(ui.BaccaratGroup.BettingTieSet.TMP.color.r, ui.BaccaratGroup.BettingTieSet.TMP.color.g, ui.BaccaratGroup.BettingTieSet.TMP.color.b, 0);
        AllMaterialSetTransparent(ui.BaccaratGroup.BettingBankerSet.MeshR.materials, 0.0f);
        ui.BaccaratGroup.BettingBankerSet.TMP.color =
            new Color(ui.BaccaratGroup.BettingBankerSet.TMP.color.r, ui.BaccaratGroup.BettingBankerSet.TMP.color.g, ui.BaccaratGroup.BettingBankerSet.TMP.color.b, 0);
        AllMaterialSetTransparent(ui.BaccaratGroup.BettingPlayerSet.MeshR.materials, 0.0f);
        ui.BaccaratGroup.BettingPlayerSet.TMP.color =
            new Color(ui.BaccaratGroup.BettingPlayerSet.TMP.color.r, ui.BaccaratGroup.BettingPlayerSet.TMP.color.g, ui.BaccaratGroup.BettingPlayerSet.TMP.color.b, 0);

        AllMaterialSetTransparent(ui.BaccaratGroup.PlayerPairSet.MeshR.materials, 0.0f);
        ui.BaccaratGroup.PlayerPairSet.TMP.color =
            new Color(ui.BaccaratGroup.PlayerPairSet.TMP.color.r, ui.BaccaratGroup.PlayerPairSet.TMP.color.g, ui.BaccaratGroup.PlayerPairSet.TMP.color.b, 0);
        AllMaterialSetTransparent(ui.BaccaratGroup.BakerPairSet.MeshR.materials, 0.0f);
        ui.BaccaratGroup.BakerPairSet.TMP.color =
            new Color(ui.BaccaratGroup.BakerPairSet.TMP.color.r, ui.BaccaratGroup.BakerPairSet.TMP.color.g, ui.BaccaratGroup.BakerPairSet.TMP.color.b, 0);

        Sequence fadeinSeq = DOTween.Sequence();
        for (int i = 0; i < ui.BaccaratGroup.BettingPlayerSet.MeshR.materials.Length; i++)
        {
            if (i % 2 == 0)
            {
                fadeinSeq.Join(ui.BaccaratGroup.BettingTieSet.MeshR.materials[i].DOFade(1.0f, 0.2f));
                fadeinSeq.Join(ui.BaccaratGroup.BettingBankerSet.MeshR.materials[i].DOFade(1.0f, 0.2f));
                fadeinSeq.Join(ui.BaccaratGroup.BettingPlayerSet.MeshR.materials[i].DOFade(1.0f, 0.2f));

                fadeinSeq.Join(ui.BaccaratGroup.PlayerPairSet.MeshR.materials[i].DOFade(1.0f, 0.2f));
                fadeinSeq.Join(ui.BaccaratGroup.BakerPairSet.MeshR.materials[i].DOFade(1.0f, 0.2f));
            }
            else
            {
                fadeinSeq.Join(ui.BaccaratGroup.BettingTieSet.MeshR.materials[i].DOFade(0.97f, 0.2f));
                fadeinSeq.Join(ui.BaccaratGroup.BettingBankerSet.MeshR.materials[i].DOFade(0.97f, 0.2f));
                fadeinSeq.Join(ui.BaccaratGroup.BettingPlayerSet.MeshR.materials[i].DOFade(0.97f, 0.2f));

                fadeinSeq.Join(ui.BaccaratGroup.PlayerPairSet.MeshR.materials[i].DOFade(0.97f, 0.2f));
                fadeinSeq.Join(ui.BaccaratGroup.BakerPairSet.MeshR.materials[i].DOFade(0.97f, 0.2f));
            }
        }

        fadeinSeq.Join(ui.BaccaratGroup.BettingTieSet.TMP.DOFade(1.0f, 0.2f));
        fadeinSeq.Join(ui.BaccaratGroup.BettingBankerSet.TMP.DOFade(1.0f, 0.2f));
        fadeinSeq.Join(ui.BaccaratGroup.BettingPlayerSet.TMP.DOFade(1.0f, 0.2f));

        fadeinSeq.Join(ui.BaccaratGroup.PlayerPairSet.TMP.DOFade(1.0f, 0.2f));
        fadeinSeq.Join(ui.BaccaratGroup.BakerPairSet.TMP.DOFade(1.0f, 0.2f));

        var betTcs = new UniTaskCompletionSource<string>();

        // ベットボタンの登録
        RegisterButtonAction(baccaratUI.BettingPlayerSet.MeshR.gameObject, EventTriggerType.PointerClick, (data) =>
        {
            betTcs.TrySetResult("Player");
        });
        RegisterButtonAction(baccaratUI.BettingBankerSet.MeshR.gameObject, EventTriggerType.PointerClick, (data) =>
        {
            betTcs.TrySetResult("Banker");
        });
        RegisterButtonAction(baccaratUI.BettingTieSet.MeshR.gameObject, EventTriggerType.PointerClick, (data) =>
        {
            betTcs.TrySetResult("Tie");
        });

        string betChoice = await betTcs.Task;

        // ベット額決定（固定額：100チップ）
        int betAmount = 100;
        m_PlayerSlots[playerSlotIndex].chips -= betAmount;

        if (betChoice == "Player")
            m_BaccaratPlayerBets[playerSlotIndex] = betAmount;
        else if (betChoice == "Banker")
            m_BaccaratBankerBets[playerSlotIndex] = betAmount;
        else if (betChoice == "Tie")
            m_BaccaratTieBets[playerSlotIndex] = betAmount;

        // プレイヤーの場合、CharaSOにリアルタイム反映
        if (m_PlayerSlots[playerSlotIndex].isLocalPlayer)
        {
            SaveChipsToCharaSO();
            await CameraManager.Instance.ModelUICameraCtrl.SetCurrentChipsHeldValue();
        }

        Debug.Log($"プレイヤーベット: {betChoice} - {betAmount}チップ");

        SaveChipsToCharaSO();
        await CameraManager.Instance.ModelUICameraCtrl.SetCurrentChipsHeldValue();

        Sequence fadeoutSeq = DOTween.Sequence();
        for (int i = 0; i < ui.BaccaratGroup.BettingPlayerSet.MeshR.materials.Length; i++)
        {
            if (i % 2 == 0)
            {
                fadeoutSeq.Join(ui.BaccaratGroup.BettingTieSet.MeshR.materials[i].DOFade(0.0f, 0.2f));
                fadeoutSeq.Join(ui.BaccaratGroup.BettingBankerSet.MeshR.materials[i].DOFade(0.0f, 0.2f));
                fadeoutSeq.Join(ui.BaccaratGroup.BettingPlayerSet.MeshR.materials[i].DOFade(0.0f, 0.2f));

                fadeoutSeq.Join(ui.BaccaratGroup.PlayerPairSet.MeshR.materials[i].DOFade(0.0f, 0.2f));
                fadeoutSeq.Join(ui.BaccaratGroup.BakerPairSet.MeshR.materials[i].DOFade(0.0f, 0.2f));
            }
            else
            {
                fadeoutSeq.Join(ui.BaccaratGroup.BettingTieSet.MeshR.materials[i].DOFade(0.0f, 0.2f));
                fadeoutSeq.Join(ui.BaccaratGroup.BettingBankerSet.MeshR.materials[i].DOFade(0.0f, 0.2f));
                fadeoutSeq.Join(ui.BaccaratGroup.BettingPlayerSet.MeshR.materials[i].DOFade(0.0f, 0.2f));

                fadeoutSeq.Join(ui.BaccaratGroup.PlayerPairSet.MeshR.materials[i].DOFade(0.0f, 0.2f));
                fadeoutSeq.Join(ui.BaccaratGroup.BakerPairSet.MeshR.materials[i].DOFade(0.0f, 0.2f));
            }
        }

        fadeoutSeq.Join(ui.BaccaratGroup.BettingTieSet.TMP.DOFade(0.0f, 0.2f));
        fadeoutSeq.Join(ui.BaccaratGroup.BettingBankerSet.TMP.DOFade(0.0f, 0.2f));
        fadeoutSeq.Join(ui.BaccaratGroup.BettingPlayerSet.TMP.DOFade(0.0f, 0.2f));

        fadeoutSeq.Join(ui.BaccaratGroup.PlayerPairSet.TMP.DOFade(0.0f, 0.2f));
        fadeoutSeq.Join(ui.BaccaratGroup.BakerPairSet.TMP.DOFade(0.0f, 0.2f));

        await fadeoutSeq.AsyncWaitForCompletion().AsUniTask();

        ui.BaccaratGroup.BettingAreaParent.gameObject.SetActive(false);
    }
    */

    /// <summary>
    /// プレイヤーの複数ベット処理（新版）
    /// </summary>
    async UniTask<long[]> CollectBaccaratMultipleBetsAsync(ModelUICameraCtrl.PlayCardUI ui)
    {
        var baccaratUI = ui.BaccaratGroup;

        // 一時ベット辞書を初期化
        m_BaccaratTempBets = new Dictionary<string, int>();

        // オーバーレイを初期化（全て非表示）
        if (baccaratUI.PlayerOverlay != null) baccaratUI.PlayerOverlay.MeshR.gameObject.SetActive(false);
        if (baccaratUI.BankerOverlay != null) baccaratUI.BankerOverlay.MeshR.gameObject.SetActive(false);
        if (baccaratUI.TieOverlay != null) baccaratUI.TieOverlay.MeshR.gameObject.SetActive(false);
        if (baccaratUI.PlayerPairOverlay != null) baccaratUI.PlayerPairOverlay.MeshR.gameObject.SetActive(false);
        if (baccaratUI.BankerPairOverlay != null) baccaratUI.BankerPairOverlay.MeshR.gameObject.SetActive(false);

        // BetConfirmButtonを最初はグレーアウトで表示
        UpdateBetConfirmButtonState();

        bool bettingComplete = false;
        bool isFirstLoop = true;

        while (!bettingComplete)
        {
            // ベットUI表示
            if (!isFirstLoop)
            {
                // 2回目以降は即座に表示（オーバーレイも含む）
                ui.BaccaratGroup.BettingAreaParentGroup.Alpha = 1.0f;
                ui.BaccaratGroup.BettingAreaParentGroup.gameObject.SetActive(true);

                // 全てのマテリアルを即座に表示
                /*
                for (int i = 0; i < ui.BaccaratGroup.BettingPlayerSet.MeshR.materials.Length; i++)
                {
                    if (i % 2 == 0)
                    {
                        ui.BaccaratGroup.BettingTieSet.MeshR.materials[i].SetColor("_Color", new Color(
                            ui.BaccaratGroup.BettingTieSet.MeshR.materials[i].GetColor("_Color").r,
                            ui.BaccaratGroup.BettingTieSet.MeshR.materials[i].GetColor("_Color").g,
                            ui.BaccaratGroup.BettingTieSet.MeshR.materials[i].GetColor("_Color").b,
                            1.0f));
                        ui.BaccaratGroup.BettingBankerSet.MeshR.materials[i].SetColor("_Color", new Color(
                            ui.BaccaratGroup.BettingBankerSet.MeshR.materials[i].GetColor("_Color").r,
                            ui.BaccaratGroup.BettingBankerSet.MeshR.materials[i].GetColor("_Color").g,
                            ui.BaccaratGroup.BettingBankerSet.MeshR.materials[i].GetColor("_Color").b,
                            1.0f));
                        ui.BaccaratGroup.BettingPlayerSet.MeshR.materials[i].SetColor("_Color", new Color(
                            ui.BaccaratGroup.BettingPlayerSet.MeshR.materials[i].GetColor("_Color").r,
                            ui.BaccaratGroup.BettingPlayerSet.MeshR.materials[i].GetColor("_Color").g,
                            ui.BaccaratGroup.BettingPlayerSet.MeshR.materials[i].GetColor("_Color").b,
                            1.0f));
                        ui.BaccaratGroup.PlayerPairSet.MeshR.materials[i].SetColor("_Color", new Color(
                            ui.BaccaratGroup.PlayerPairSet.MeshR.materials[i].GetColor("_Color").r,
                            ui.BaccaratGroup.PlayerPairSet.MeshR.materials[i].GetColor("_Color").g,
                            ui.BaccaratGroup.PlayerPairSet.MeshR.materials[i].GetColor("_Color").b,
                            1.0f));
                        ui.BaccaratGroup.BakerPairSet.MeshR.materials[i].SetColor("_Color", new Color(
                            ui.BaccaratGroup.BakerPairSet.MeshR.materials[i].GetColor("_Color").r,
                            ui.BaccaratGroup.BakerPairSet.MeshR.materials[i].GetColor("_Color").g,
                            ui.BaccaratGroup.BakerPairSet.MeshR.materials[i].GetColor("_Color").b,
                            1.0f));
                    }
                    else
                    {
                        ui.BaccaratGroup.BettingTieSet.MeshR.materials[i].SetColor("_Color", new Color(
                            ui.BaccaratGroup.BettingTieSet.MeshR.materials[i].GetColor("_Color").r,
                            ui.BaccaratGroup.BettingTieSet.MeshR.materials[i].GetColor("_Color").g,
                            ui.BaccaratGroup.BettingTieSet.MeshR.materials[i].GetColor("_Color").b,
                            0.97f));
                        ui.BaccaratGroup.BettingBankerSet.MeshR.materials[i].SetColor("_Color", new Color(
                            ui.BaccaratGroup.BettingBankerSet.MeshR.materials[i].GetColor("_Color").r,
                            ui.BaccaratGroup.BettingBankerSet.MeshR.materials[i].GetColor("_Color").g,
                            ui.BaccaratGroup.BettingBankerSet.MeshR.materials[i].GetColor("_Color").b,
                            0.97f));
                        ui.BaccaratGroup.BettingPlayerSet.MeshR.materials[i].SetColor("_Color", new Color(
                            ui.BaccaratGroup.BettingPlayerSet.MeshR.materials[i].GetColor("_Color").r,
                            ui.BaccaratGroup.BettingPlayerSet.MeshR.materials[i].GetColor("_Color").g,
                            ui.BaccaratGroup.BettingPlayerSet.MeshR.materials[i].GetColor("_Color").b,
                            0.97f));
                        ui.BaccaratGroup.PlayerPairSet.MeshR.materials[i].SetColor("_Color", new Color(
                            ui.BaccaratGroup.PlayerPairSet.MeshR.materials[i].GetColor("_Color").r,
                            ui.BaccaratGroup.PlayerPairSet.MeshR.materials[i].GetColor("_Color").g,
                            ui.BaccaratGroup.PlayerPairSet.MeshR.materials[i].GetColor("_Color").b,
                            0.97f));
                        ui.BaccaratGroup.BakerPairSet.MeshR.materials[i].SetColor("_Color", new Color(
                            ui.BaccaratGroup.BakerPairSet.MeshR.materials[i].GetColor("_Color").r,
                            ui.BaccaratGroup.BakerPairSet.MeshR.materials[i].GetColor("_Color").g,
                            ui.BaccaratGroup.BakerPairSet.MeshR.materials[i].GetColor("_Color").b,
                            0.97f));
                    }
                }

                // テキストも即座に表示
                ui.BaccaratGroup.BettingTieSet.TMP.color = new Color(
                    ui.BaccaratGroup.BettingTieSet.TMP.color.r,
                    ui.BaccaratGroup.BettingTieSet.TMP.color.g,
                    ui.BaccaratGroup.BettingTieSet.TMP.color.b,
                    1.0f);
                ui.BaccaratGroup.BettingBankerSet.TMP.color = new Color(
                    ui.BaccaratGroup.BettingBankerSet.TMP.color.r,
                    ui.BaccaratGroup.BettingBankerSet.TMP.color.g,
                    ui.BaccaratGroup.BettingBankerSet.TMP.color.b,
                    1.0f);
                ui.BaccaratGroup.BettingPlayerSet.TMP.color = new Color(
                    ui.BaccaratGroup.BettingPlayerSet.TMP.color.r,
                    ui.BaccaratGroup.BettingPlayerSet.TMP.color.g,
                    ui.BaccaratGroup.BettingPlayerSet.TMP.color.b,
                    1.0f);
                ui.BaccaratGroup.PlayerPairSet.TMP.color = new Color(
                    ui.BaccaratGroup.PlayerPairSet.TMP.color.r,
                    ui.BaccaratGroup.PlayerPairSet.TMP.color.g,
                    ui.BaccaratGroup.PlayerPairSet.TMP.color.b,
                    1.0f);
                ui.BaccaratGroup.BakerPairSet.TMP.color = new Color(
                    ui.BaccaratGroup.BakerPairSet.TMP.color.r,
                    ui.BaccaratGroup.BakerPairSet.TMP.color.g,
                    ui.BaccaratGroup.BakerPairSet.TMP.color.b,
                    1.0f);
                */

                // BetConfirmButtonも即座に表示
                if (baccaratUI.BetConfirmButton != null && baccaratUI.BetConfirmButton.MeshR != null)
                {
                    bool hasBets = m_BaccaratTempBets.Count > 0;
                    Color targetColor = hasBets ? m_BetConfirmButtonEnabledColor : m_BetConfirmButtonDisabledColor;
                    Color targetTextColor = hasBets ? m_BetConfirmButtonEnabledTextColor : m_BetConfirmButtonDisabledTextColor;

                    Color setFrameColor = new Color(targetColor.r, targetColor.g, targetColor.b, ALPHA_FRAME);

                    // 【修正】targetColor.gamma ではなく、直接Colorを渡す
                    baccaratUI.BettingAreaParentGroup.SetOverrideColor(baccaratUI.BetConfirmButton.MeshR, setFrameColor, 1);
                    baccaratUI.BettingAreaParentGroup.SetOverrideColor(baccaratUI.BetConfirmButton.TMP, targetTextColor);
                }
            }
            else
            {
                // 最初のループのみフェードイン
                //ui.BaccaratGroup.BettingAreaParentGroup.gameObject.SetActive(true);
                /*
                AllMaterialSetTransparent(ui.BaccaratGroup.BettingTieSet.MeshR.materials, 0.0f);
                ui.BaccaratGroup.BettingTieSet.TMP.color =
                    new Color(ui.BaccaratGroup.BettingTieSet.TMP.color.r, ui.BaccaratGroup.BettingTieSet.TMP.color.g, ui.BaccaratGroup.BettingTieSet.TMP.color.b, 0);
                AllMaterialSetTransparent(ui.BaccaratGroup.BettingBankerSet.MeshR.materials, 0.0f);
                ui.BaccaratGroup.BettingBankerSet.TMP.color =
                    new Color(ui.BaccaratGroup.BettingBankerSet.TMP.color.r, ui.BaccaratGroup.BettingBankerSet.TMP.color.g, ui.BaccaratGroup.BettingBankerSet.TMP.color.b, 0);
                AllMaterialSetTransparent(ui.BaccaratGroup.BettingPlayerSet.MeshR.materials, 0.0f);
                ui.BaccaratGroup.BettingPlayerSet.TMP.color =
                    new Color(ui.BaccaratGroup.BettingPlayerSet.TMP.color.r, ui.BaccaratGroup.BettingPlayerSet.TMP.color.g, ui.BaccaratGroup.BettingPlayerSet.TMP.color.b, 0);

                AllMaterialSetTransparent(ui.BaccaratGroup.PlayerPairSet.MeshR.materials, 0.0f);
                ui.BaccaratGroup.PlayerPairSet.TMP.color =
                    new Color(ui.BaccaratGroup.PlayerPairSet.TMP.color.r, ui.BaccaratGroup.PlayerPairSet.TMP.color.g, ui.BaccaratGroup.PlayerPairSet.TMP.color.b, 0);
                AllMaterialSetTransparent(ui.BaccaratGroup.BakerPairSet.MeshR.materials, 0.0f);
                ui.BaccaratGroup.BakerPairSet.TMP.color =
                    new Color(ui.BaccaratGroup.BakerPairSet.TMP.color.r, ui.BaccaratGroup.BakerPairSet.TMP.color.g, ui.BaccaratGroup.BakerPairSet.TMP.color.b, 0);
                */

                // BetConfirmButtonもフェードイン
                /*
                if (baccaratUI.BetConfirmButton != null && baccaratUI.BetConfirmButton.MeshR != null)
                {
                    //SetBaccaratBetConfirmButtonAlpha(baccaratUI, 0.0f);
                    CameraManager.Instance.ModelUICameraCtrl.PlayCard.BaccaratGroup.BetConfirmGroup.Alpha = 0.0f;
                }
                */

                /*
                Sequence fadeinSeq = DOTween.Sequence();
                for (int i = 0; i < ui.BaccaratGroup.BettingPlayerSet.MeshR.materials.Length; i++)
            {
                if (i % 2 == 0)
                {
                    fadeinSeq.Join(ui.BaccaratGroup.BettingTieSet.MeshR.materials[i].DOFade(1.0f, 0.2f));
                    fadeinSeq.Join(ui.BaccaratGroup.BettingBankerSet.MeshR.materials[i].DOFade(1.0f, 0.2f));
                    fadeinSeq.Join(ui.BaccaratGroup.BettingPlayerSet.MeshR.materials[i].DOFade(1.0f, 0.2f));

                    fadeinSeq.Join(ui.BaccaratGroup.PlayerPairSet.MeshR.materials[i].DOFade(1.0f, 0.2f));
                    fadeinSeq.Join(ui.BaccaratGroup.BakerPairSet.MeshR.materials[i].DOFade(1.0f, 0.2f));
                }
                else
                {
                    fadeinSeq.Join(ui.BaccaratGroup.BettingTieSet.MeshR.materials[i].DOFade(0.97f, 0.2f));
                    fadeinSeq.Join(ui.BaccaratGroup.BettingBankerSet.MeshR.materials[i].DOFade(0.97f, 0.2f));
                    fadeinSeq.Join(ui.BaccaratGroup.BettingPlayerSet.MeshR.materials[i].DOFade(0.97f, 0.2f));

                    fadeinSeq.Join(ui.BaccaratGroup.PlayerPairSet.MeshR.materials[i].DOFade(0.97f, 0.2f));
                    fadeinSeq.Join(ui.BaccaratGroup.BakerPairSet.MeshR.materials[i].DOFade(0.97f, 0.2f));
                }
            }

                fadeinSeq.Join(ui.BaccaratGroup.BettingTieSet.TMP.DOFade(1.0f, 0.2f));
                fadeinSeq.Join(ui.BaccaratGroup.BettingBankerSet.TMP.DOFade(1.0f, 0.2f));
                fadeinSeq.Join(ui.BaccaratGroup.BettingPlayerSet.TMP.DOFade(1.0f, 0.2f));

                fadeinSeq.Join(ui.BaccaratGroup.PlayerPairSet.TMP.DOFade(1.0f, 0.2f));
                fadeinSeq.Join(ui.BaccaratGroup.BakerPairSet.TMP.DOFade(1.0f, 0.2f));
                */

                // BetConfirmButtonのフェードイン（現在の状態の色で）
                if (baccaratUI.BetConfirmButton != null && baccaratUI.BetConfirmButton.MeshR != null)
                {
                    bool hasBets = m_BaccaratTempBets.Count > 0;
                    Color targetColor = hasBets ? m_BetConfirmButtonEnabledColor : m_BetConfirmButtonDisabledColor;
                    Color targetTextColor = hasBets ? m_BetConfirmButtonEnabledTextColor : m_BetConfirmButtonDisabledTextColor;

                    Color setFrameColor = new Color(targetColor.r, targetColor.g, targetColor.b, ALPHA_FRAME);
                    baccaratUI.BettingAreaParentGroup.SetOverrideColor(baccaratUI.BetConfirmButton.MeshR, setFrameColor, 1);
                    baccaratUI.BettingAreaParentGroup.SetOverrideColor(baccaratUI.BetConfirmButton.TMP, targetTextColor);
                    //var mat = baccaratUI.BetConfirmButton.MeshR.materials[1];
                    //mat.SetColor("_Color", new Color(targetColor.r, targetColor.g, targetColor.b, mat.GetColor("_Color").a));
                    //fadeinSeq.Join(mat.DOColor(targetColor, 0.2f));
                    /*
                    if (baccaratUI.BetConfirmButton.TMP != null)
                    {
                        baccaratUI.BetConfirmButton.TMP.color = new Color(targetTextColor.r, targetTextColor.g, targetTextColor.b, 0);
                        //fadeinSeq.Join(baccaratUI.BetConfirmButton.TMP.DOColor(targetTextColor, 0.2f));
                    }
                    */
                }

                await CardInputAwait(CameraManager.Instance.ModelUICameraCtrl.ShowGroup(ui.BaccaratGroup.BettingAreaParentGroup));

                //await fadeinSeq.AsyncWaitForCompletion().AsUniTask();
            }

            var betTcs = new UniTaskCompletionSource<string>();

            // ベットエリアボタンの登録
            UnityAction<BaseEventData> playerEvt = LocalCardAction(async (data) =>
            {
                await CardInputAwait(UniTask.WaitUntil(() => !CameraManager.Instance.ModelUICameraCtrl.isClickAnimation));
                betTcs.TrySetResult("Player");
            });
            UnityAction<BaseEventData> bankerEvt = LocalCardAction(async (data) =>
            {
                await CardInputAwait(UniTask.WaitUntil(() => !CameraManager.Instance.ModelUICameraCtrl.isClickAnimation));
                if (!TutorialCards) betTcs.TrySetResult("Banker");
            });
            UnityAction<BaseEventData> tieEvt = LocalCardAction(async (data) =>
            {
                await CardInputAwait(UniTask.WaitUntil(() => !CameraManager.Instance.ModelUICameraCtrl.isClickAnimation));
                if (!TutorialCards) betTcs.TrySetResult("Tie");
            });
            UnityAction<BaseEventData> playerPairEvt = LocalCardAction(async (data) =>
            {
                await CardInputAwait(UniTask.WaitUntil(() => !CameraManager.Instance.ModelUICameraCtrl.isClickAnimation));
                if (!TutorialCards) betTcs.TrySetResult("PlayerPair");
            });
            UnityAction<BaseEventData> bankerPairEvt = LocalCardAction(async (data) =>
            {
                await CardInputAwait(UniTask.WaitUntil(() => !CameraManager.Instance.ModelUICameraCtrl.isClickAnimation));
                if (!TutorialCards) betTcs.TrySetResult("BankerPair");
            });
            UnityAction<BaseEventData> confirmEvt = LocalCardAction(async (data) =>
            {
                await CardInputAwait(UniTask.WaitUntil(() => !CameraManager.Instance.ModelUICameraCtrl.isClickAnimation));
                if (m_BaccaratTempBets.Count > 0)
                    betTcs.TrySetResult("Confirm");
            });

            RegisterButtonAction(baccaratUI.BettingPlayer.gameObject, EventTriggerType.PointerClick, playerEvt);
            RegisterButtonAction(baccaratUI.BettingBanker.gameObject, EventTriggerType.PointerClick, bankerEvt);
            RegisterButtonAction(baccaratUI.BettingTie.gameObject, EventTriggerType.PointerClick, tieEvt);
            RegisterButtonAction(baccaratUI.PlayerPair.gameObject, EventTriggerType.PointerClick, playerPairEvt);
            RegisterButtonAction(baccaratUI.BakerPair.gameObject, EventTriggerType.PointerClick, bankerPairEvt);
            RegisterButtonTooltip(baccaratUI.BettingPlayer.gameObject, m_CasinoTextTable?.BaccaratPlayerTooltip);
            RegisterButtonTooltip(baccaratUI.BettingBanker.gameObject, m_CasinoTextTable?.BaccaratBankerTooltip);
            RegisterButtonTooltip(baccaratUI.BettingTie.gameObject, m_CasinoTextTable?.BaccaratTieTooltip);
            RegisterButtonTooltip(baccaratUI.PlayerPair.gameObject, m_CasinoTextTable?.BaccaratPlayerPairTooltip);
            RegisterButtonTooltip(baccaratUI.BakerPair.gameObject, m_CasinoTextTable?.BaccaratBankerPairTooltip);

            // BetConfirmButtonの登録
            if (baccaratUI.BetConfirmObj != null)
            {
                RegisterButtonAction(baccaratUI.BetConfirmObj.gameObject, EventTriggerType.PointerClick, confirmEvt);
            }

            SetTutorialBaccaratChoices(TutorialCards);
            string betChoice = await CardInputAwait(betTcs.Task);

            // イベント削除
            ClearButtonAction(baccaratUI.BettingPlayer.gameObject, EventTriggerType.PointerClick, playerEvt);
            ClearButtonAction(baccaratUI.BettingBanker.gameObject, EventTriggerType.PointerClick, bankerEvt);
            ClearButtonAction(baccaratUI.BettingTie.gameObject, EventTriggerType.PointerClick, tieEvt);
            ClearButtonAction(baccaratUI.PlayerPair.gameObject, EventTriggerType.PointerClick, playerPairEvt);
            ClearButtonAction(baccaratUI.BakerPair.gameObject, EventTriggerType.PointerClick, bankerPairEvt);
            if (baccaratUI.BetConfirmObj != null)
            {
                ClearButtonAction(baccaratUI.BetConfirmObj.gameObject, EventTriggerType.PointerClick, confirmEvt);
            }

            if (betChoice == "Confirm")
            {
                AudioManager.Instance.PlaySE(SeType.PlayCardBaccaratBetConfirm);
                // フェードアウトをバックグラウンドで実行（カード配布と同時）
                FadeOutBaccaratBettingAreaAsync(ui, baccaratUI).Forget();
                bettingComplete = true;
            }
            else
            {
                // ベットエリアとオーバーレイを即座に非表示
                ui.BaccaratGroup.BettingAreaParentGroup.gameObject.SetActive(false);
                if (baccaratUI.PlayerOverlay != null) baccaratUI.PlayerOverlay.MeshR.gameObject.SetActive(false);
                if (baccaratUI.BankerOverlay != null) baccaratUI.BankerOverlay.MeshR.gameObject.SetActive(false);
                if (baccaratUI.TieOverlay != null) baccaratUI.TieOverlay.MeshR.gameObject.SetActive(false);
                if (baccaratUI.PlayerPairOverlay != null) baccaratUI.PlayerPairOverlay.MeshR.gameObject.SetActive(false);
                if (baccaratUI.BankerPairOverlay != null) baccaratUI.BankerPairOverlay.MeshR.gameObject.SetActive(false);

                // ベットエリア選択 → 番号入力（2回目以降は即座に切り替え、バカラは0を許可）
                // 現在編集中の betChoice 自身は除いた、他項目への割当済みチップ合計を上限計算に渡す
                int alreadyCommitted = m_BaccaratTempBets.Where(kvp => kvp.Key != betChoice).Sum(kvp => kvp.Value);
                var betResult = await CardInputAwait(WaitForPlayerBettingAmountAsync(skipAnimation: !isFirstLoop, allowZero: true, alreadyCommittedChips: alreadyCommitted));

                if (!betResult.cancelled)
                {
                    // 一時ベットに保存（上書き）
                    m_BaccaratTempBets[betChoice] = betResult.amount;

                    // オーバーレイ更新（ベット額0の場合は辞書から削除される）
                    UpdateBaccaratOverlays();

                    // BetConfirmButton状態更新
                    UpdateBetConfirmButtonState();

                    Debug.Log($"Baccarat 一時ベット: {betChoice} - {betResult.amount}チップ");
                }
                // キャンセルされた場合は選択画面に戻る（一時ベットは保持）
            }

            // 最初のループが終わったらフラグを下げる
            if (isFirstLoop)
                isFirstLoop = false;
            }

        return new long[]
        {
            m_BaccaratTempBets.GetValueOrDefault("Player"),
            m_BaccaratTempBets.GetValueOrDefault("Banker"),
            m_BaccaratTempBets.GetValueOrDefault("Tie"),
            m_BaccaratTempBets.GetValueOrDefault("PlayerPair"),
            m_BaccaratTempBets.GetValueOrDefault("BankerPair"),
        };

    }

    /// <summary>
    /// NPCのベット決定（確率ベース + Pair betting）
    /// </summary>
    void DecideNpcBaccaratBet(int slotIndex)
    {
        ApplyBaccaratBetPayload(slotIndex, CreateNpcBaccaratBetPayload(m_PlayerSlots[slotIndex]));
    }

    static long[] CreateNpcBaccaratBetPayload(PlayerSlot slot)
    {
        var payload = new long[5];
        int remaining = slot.chips;
        if (remaining <= 0) return payload;

        // メインベット額（所持チップの5-35%）
        float mainBetRatio = slot.npcStrength switch
        {
            NpcStrength.VeryEasy => Random.Range(0.05f, 0.15f),
            NpcStrength.Easy => Random.Range(0.10f, 0.20f),
            NpcStrength.Normal => Random.Range(0.15f, 0.25f),
            NpcStrength.Hard => Random.Range(0.20f, 0.30f),
            NpcStrength.VeryHard => Random.Range(0.25f, 0.35f),
            _ => Random.Range(0.15f, 0.25f)
        };

        int mainBetAmount = Mathf.Max(10, (int)(remaining * mainBetRatio));
        mainBetAmount = Mathf.Min(mainBetAmount, remaining);

        // 強度に応じた確率でベット先を決定
        float playerProb = slot.npcStrength switch
        {
            NpcStrength.VeryEasy => 0.45f,
            NpcStrength.Easy => 0.48f,
            NpcStrength.Normal => 0.50f,
            NpcStrength.Hard => 0.52f,
            NpcStrength.VeryHard => 0.55f,
            _ => 0.50f
        };

        int mainBetSide = 0; // 0: Player, 1: Banker, 2: Tie
        float roll = Random.value;
        if (roll < playerProb)
        {
            payload[0] = mainBetAmount;
            mainBetSide = 0;
        }
        else if (roll < playerProb + 0.40f)
        {
            payload[1] = mainBetAmount;
            mainBetSide = 1;
        }
        else
        {
            payload[2] = mainBetAmount;
            mainBetSide = 2;
        }

        remaining -= mainBetAmount;

        // Pair betting判定（強度に応じて5-25%の確率）
        float pairBetProbability = slot.npcStrength switch
        {
            NpcStrength.VeryEasy => 0.05f,
            NpcStrength.Easy => 0.10f,
            NpcStrength.Normal => 0.15f,
            NpcStrength.Hard => 0.20f,
            NpcStrength.VeryHard => 0.25f,
            _ => 0.15f
        };

        if (Random.value < pairBetProbability && remaining > 0)
        {
            // Pair bet額（メインベットの30-50%）
            float pairBetRatio = Random.Range(0.30f, 0.50f);
            int pairBetAmount = Mathf.Max(10, (int)(mainBetAmount * pairBetRatio));
            pairBetAmount = Mathf.Min(pairBetAmount, remaining);

            // 70%の確率でメインベットと同じサイドのPairに賭ける
            if (Random.value < 0.70f)
            {
                if (mainBetSide == 0) // Playerにメインベット
                {
                    payload[3] = pairBetAmount;
                }
                else if (mainBetSide == 1) // Bankerにメインベット
                {
                    payload[4] = pairBetAmount;
                }
                else // Tieの場合はランダム
                {
                    if (Random.value < 0.5f)
                        payload[3] = pairBetAmount;
                    else
                        payload[4] = pairBetAmount;
                }
            }
            else
            {
                // 30%の確率で逆サイドのPairに賭ける
                if (mainBetSide == 0) // Playerにメインベット
                {
                    payload[4] = pairBetAmount;
                }
                else // BankerまたはTie
                {
                    payload[3] = pairBetAmount;
                }
            }

            remaining -= pairBetAmount;
        }

        return payload;
    }

    /// <summary>
    /// バカラのカードを広げる
    /// </summary>
    async UniTask SpreadBaccaratCards()
    {
        Sequence seq = DOTween.Sequence();

        if (m_BaccaratPlayerCards.Count > 0)
        {
            var playerPositions = CalculateAlignedPositions(
                m_BaccaratPlayerCards.Count,
                m_BaccaratPlayerCardParent.position,
                m_BaccaratPlayerCardParent.right,
                m_BaccaratCardSpacing * TableScale // 卓ローカル単位なのでワールドへ直す
            );

            for (int i = 0; i < m_BaccaratPlayerCards.Count; i++)
            {
                AudioManager.Instance.PlaySE(SeType.PlayCardCardMove);
                _ = seq.Join(m_BaccaratPlayerCards[i].transform.DOMove(playerPositions[i], 0.25f));
            }
        }

        if (m_BaccaratBankerCards.Count > 0)
        {
            var bankerPositions = CalculateAlignedPositions(
                m_BaccaratBankerCards.Count,
                m_BaccaratBankerCardParent.position,
                m_BaccaratBankerCardParent.right,
                m_BaccaratCardSpacing * TableScale // 卓ローカル単位なのでワールドへ直す
            );

            for (int i = 0; i < m_BaccaratBankerCards.Count; i++)
            {
                AudioManager.Instance.PlaySE(SeType.PlayCardCardMove);
                _ = seq.Join(m_BaccaratBankerCards[i].transform.DOMove(bankerPositions[i], 0.25f));
            }
        }

        await TutorialAwait(seq.AsyncWaitForCompletion().AsUniTask());
    }

    /// <summary>
    /// バカラのカード値を計算（A=1, 絵札=0, それ以外は数値）
    /// </summary>
    int CalculateBaccaratCardValue(GameObject cardObj)
    {
        var cardData = CardData.GetOrCreate(cardObj);
        int rank = (int)cardData.rank;

        if (rank == 1) return 1; // A
        if (rank >= 10) return 0; // 10, J, Q, K
        return rank;
    }

    /// <summary>
    /// バカラの手札合計値を計算（下一桁のみ）
    /// </summary>
    int CalculateBaccaratHandTotal(List<GameObject> cards)
    {
        int total = 0;
        foreach (var card in cards)
        {
            total += CalculateBaccaratCardValue(card);
        }
        return total % 10;
    }

    /// <summary>
    /// バカラの勝者を判定（0: Tie, 1: Player, 2: Banker）
    /// </summary>
    int DetermineBaccaratWinner(int playerTotal, int bankerTotal)
    {
        if (playerTotal == bankerTotal) return 0; // Tie
        return playerTotal > bankerTotal ? 1 : 2; // Player : Banker
    }

    /// <summary>
    /// バカラの配当を計算
    /// </summary>
    int CalculateBaccaratPayout(int slotIndex, int winner, int playerTotal, int bankerTotal)
    {
        int payout = 0;

        // メインベット配当
        if (winner == 1 && m_BaccaratPlayerBets[slotIndex] > 0)
        {
            payout += m_BaccaratPlayerBets[slotIndex] * 2; // 1:1 + 元本
        }
        else if (winner == 2 && m_BaccaratBankerBets[slotIndex] > 0)
        {
            int grossPayout = (int)(m_BaccaratBankerBets[slotIndex] * 1.95f); // 1:0.95
            payout += m_BaccaratBankerBets[slotIndex] + grossPayout;
        }
        else if (winner == 0)
        {
            // Tieの場合
            if (m_BaccaratTieBets[slotIndex] > 0)
            {
                payout += m_BaccaratTieBets[slotIndex] * 9; // 1:8 + 元本
            }
            // PlayerとBankerのベットは返却（プッシュ）
            payout += m_BaccaratPlayerBets[slotIndex];
            payout += m_BaccaratBankerBets[slotIndex];
        }

        // ペアベット配当
        if (m_BaccaratPlayerCards.Count >= 2 && m_BaccaratPlayerPairBets[slotIndex] > 0)
        {
            var card1 = CardData.GetOrCreate(m_BaccaratPlayerCards[0]);
            var card2 = CardData.GetOrCreate(m_BaccaratPlayerCards[1]);
            if (card1.rank == card2.rank)
            {
                payout += m_BaccaratPlayerPairBets[slotIndex] * 12; // 1:11 + 元本
            }
        }

        if (m_BaccaratBankerCards.Count >= 2 && m_BaccaratBankerPairBets[slotIndex] > 0)
        {
            var card1 = CardData.GetOrCreate(m_BaccaratBankerCards[0]);
            var card2 = CardData.GetOrCreate(m_BaccaratBankerCards[1]);
            if (card1.rank == card2.rank)
            {
                payout += m_BaccaratBankerPairBets[slotIndex] * 12; // 1:11 + 元本
            }
        }

        return payout;
    }

    /// <summary>
    /// バカラゲーム終了処理
    /// </summary>
    async UniTask EndBaccarat(ModelUICameraCtrl.PlayCardUI ui)
    {
        //m_BaccaratFlow = BaccaratFlow.None;

        // 一時ベットとオーバーレイをリセット
        if (m_BaccaratTempBets != null)
            m_BaccaratTempBets.Clear();

        var baccaratUI = ui.BaccaratGroup;
        if (baccaratUI.PlayerOverlay != null) baccaratUI.PlayerOverlay.MeshR.gameObject.SetActive(false);
        if (baccaratUI.BankerOverlay != null) baccaratUI.BankerOverlay.MeshR.gameObject.SetActive(false);
        if (baccaratUI.TieOverlay != null) baccaratUI.TieOverlay.MeshR.gameObject.SetActive(false);
        if (baccaratUI.PlayerPairOverlay != null) baccaratUI.PlayerPairOverlay.MeshR.gameObject.SetActive(false);
        if (baccaratUI.BankerPairOverlay != null) baccaratUI.BankerPairOverlay.MeshR.gameObject.SetActive(false);

        bool canPlayNext = m_CharaSO != null && m_CharaSO.StarChip > 0;

        if (m_NetworkBridge != null && m_NetworkBridge.IsNetworkRound)
        {
            if (m_NetworkBridge.LocalSeatIndex >= 0 && !m_NetworkAuthorityOnly)
            {
                if (canPlayNext)
                {
                    await CameraManager.Instance.ModelUICameraCtrl.ShowEndNext();
                }
                else
                {
                    ui.SharedUI.NextGamePanel.gameObject.SetActive(false);
                    var endTrans = ui.SharedUI.EndGamePanel.transform;
                    endTrans.localPosition = new Vector2(0f, endTrans.localPosition.y);
                    await CameraManager.Instance.ModelUICameraCtrl.ShowGroup(ui.SharedUI.EndNextParent);
                }
            }

            (bool anyReplay, bool myVote) = await DecideNetworkReplayAsync(
                ui.SharedUI, canPlayNext, TutorialCardToken);
            await CameraManager.Instance.ModelUICameraCtrl.HideEndNext();

            if (!anyReplay)
            {
                await EndButtonGuarded();
                return;
            }

            if (!myVote)
            {
                if (m_NetworkBridge.RunsLocalAuthority)
                {
                    await EndButtonGuarded(true);
                    m_NetworkAuthorityOnly = true;
                    await BaccaratCtrl(true);
                }
                else
                {
                    await EndButtonGuarded();
                }
                return;
            }

            await BaccaratCtrl(true);
            return;
        }

        if (!canPlayNext)
        {
            Debug.LogWarning("チップが0のため次ゲームはプレイできません。");

            ui.SharedUI.NextGamePanel.gameObject.SetActive(false);
            //sharedUi.EndNextParent.gameObject.SetActive(true);

            var endTrans = ui.SharedUI.EndGamePanel.transform;
            endTrans.localPosition =
                new Vector2(0.0f, endTrans.localPosition.y);
            await CameraManager.Instance.ModelUICameraCtrl.ShowGroup(ui.SharedUI.EndNextParent);

            return;
        }

        await CameraManager.Instance.ModelUICameraCtrl.ShowEndNext();

        Debug.Log("バカラゲーム終了");
    }

    #endregion

    #region ブラックジャック

    /// <summary>
    /// ブラックジャックゲームのメイン制御メソッド
    /// </summary>
    async UniTask BlackjackCtrl(bool skipRule = false)
    {
        CameraManager.Instance.UICanvasCtrl.ClearCasinoRoundResult(this);
        BeginTutorialCards(SpaceCasino.UI.TutorialCasinoGame.Blackjack);
        var ui = CameraManager.Instance.ModelUICameraCtrl.PlayCard;
        var blackjackUI = ui.BlackjackGroup;

        if (!skipRule)
        {
            await TutorialAwait(CameraManager.Instance.ModelUICameraCtrl.ShowRule(m_BlackJackRule));

            var decisionTcs = new UniTaskCompletionSource();
            var escapeTcs = new UniTaskCompletionSource();

            // キャンセルボタンはESCと同じ「ルール選択に戻る」動作にする
            var cancelBackEvent = new UnityEngine.Events.UnityEvent();
            cancelBackEvent.AddListener(() => escapeTcs.TrySetResult());
            await TutorialAwait(CameraManager.Instance.UICanvasCtrl.ShowCancelPanel(cancelBackEvent));

            // ルール確認中のESCはルール選択画面に戻る
            m_EscapeAction.canceled -= OnEscapePressed;
            Action<InputAction.CallbackContext> ruleEscapeHandler = (ctx) => escapeTcs.TrySetResult();
            m_EscapeAction.canceled += ruleEscapeHandler;
            m_EscapeAction.Enable();

            if (ui.RuleDecision != null)
                RegisterButtonAction(ui.RuleDecision.gameObject, decisionTcs);

            int ruleWinner = await TutorialAwait(UniTask.WhenAny(decisionTcs.Task, escapeTcs.Task));

            m_EscapeAction.canceled -= ruleEscapeHandler;
            m_EscapeAction.canceled += OnEscapePressed;
            m_EscapeAction.Disable();

            if (ui.RuleDecision != null)
                RemoveButtonAction(ui.RuleDecision.gameObject, decisionTcs);

            await TutorialAwait(CameraManager.Instance.UICanvasCtrl.HideCancelPanel());

            if (ruleWinner == 1) // ESCが押された → ルール選択画面に戻る
            {
                // ルール確認中のキャンセルパネル表示によって InteractionFixedCamera が
                // false に上書きされている場合があるため、ここで明示的に再アサートする。
                CameraManager.Instance.Casino_MainCameraCtrl.DisableCameraControl(true);

                await TutorialAwait(UniTask.WaitUntil(() => !CameraManager.Instance.ModelUICameraCtrl.isClickAnimation));
                await TutorialAwait(CameraManager.Instance.ModelUICameraCtrl.HideRule());
                ui.BlackjackGroup.BlackjackParent.gameObject.SetActive(false);
                await TutorialAwait(SelectPlayingCardRule());
                return;
            }
        }

        if (!skipRule && m_NetworkBridge != null && m_NetworkBridge.IsNetworkTable)
        {
            await TutorialAwait(StartSelectedNetworkGameAsync(
                PlayCardType.Blackjack, 0, TutorialCardToken));
            // ブラックジャックは1プレイヤー進行のため、次ゲーム/終了UIは従来処理を使用する。
            RegisterEndNextButton().Forget();
        }

        await TutorialAwait(UniTask.WaitUntil(() => !CameraManager.Instance.ModelUICameraCtrl.isClickAnimation));
        await TutorialAwait(CameraManager.Instance.ModelUICameraCtrl.HideRule());

        ui.BlackjackGroup.BlackjackParent.gameObject.SetActive(true);

        // ここでディーラーNPCを生成（PlayCardの卓に必ず1体ポップさせる）
        await TutorialAwait(SpawnDealerNpcIfNeeded());

        // カメラを固定位置へ瞬間移動（FOVもプレイ用固定値へ）
        await TutorialAwait(CameraManager.Instance.UICanvasCtrl.PlayGameTransitionAsync(() =>
        {
            var cam = CameraManager.Instance.Casino_MainCameraCtrl;
            // 卓に寄りすぎて手札が画面外へ切れるため、向きは変えずに視線方向へ後退させる。
            // 手札やUIの配置は卓側に固定されているので、後退量だけで見える範囲を調整できる
            cam.transform.position =
                m_BlackjackCameraPos.position - m_BlackjackCameraPos.forward * (m_BlackjackCameraPullBack * TableScale);
            cam.SnapToRotation(m_BlackjackCameraPos.rotation);
            CameraManager.Instance.FOVFitter.fieldOfViewDegree = m_PlayCardFixedFov;
            CameraManager.Instance.FOVFitter.ApplyImmediately();

            // 絞りはカメラ移動の後（コールバックの末尾）に置く。理由はポーカー側と同じ
            ApplySeatedCameraFloating(true, immediate: true);
        }));
        m_HasSeated = true;
        await TutorialAwait(CameraManager.Instance.ModelUICameraCtrl.SetCurrentChipsHeldValue());

        // ランタイム変数初期化
        m_BlackjackPlayerCards = new List<GameObject>();
        m_BlackjackDealerCards = new List<GameObject>();
        m_BlackjackPlayerBet = 0;
        m_BlackjackInsuranceTaken = false;
        m_BlackjackInsuranceBet = 0;
        m_BlackjackPlayerStood = false;
        m_BlackjackDealerHoleCardRevealed = false;

        // Split用変数初期化
        m_BlackjackSplitActive = false;
        m_BlackjackSplitCards = new List<GameObject>();
        m_BlackjackSplitBet = 0;
        m_BlackjackActiveHand = 0;
        m_BlackjackFirstHandStood = false;
        m_BlackjackSecondHandStood = false;
        m_BlackjackSurrendered = false;

        // 暗化状態をリセット
        ResetBlackjackDimStates();

        // デッキの準備（カードフェードアウトと第2背景フェードアウトを並行実行）
        if (m_SpawnCards != null)
        {
            // カードフェードアウト開始と同時に side-info テキストを数値なしにリセット
            if (m_BankerSideInfo != null) m_BankerSideInfo.text = "Dealer";
            if (m_PlayerSideInfo != null) m_PlayerSideInfo.text = "Player";

            var cardFadeTask2 = CardFadeOut();
            var secondBgTask = (m_SecondCardBackGroundGroup != null && m_SecondCardBackGroundGroup.gameObject.activeSelf)
                ? DOTween.To(() => m_SecondCardBackGroundGroup.Alpha,
                    x => m_SecondCardBackGroundGroup.Alpha = x,
                    0f, m_UpDisplayDuration)
                    .AsyncWaitForCompletion().AsUniTask()
                    .ContinueWith(() => m_SecondCardBackGroundGroup.gameObject.SetActive(false))
                : UniTask.CompletedTask;
            await TutorialAwait(UniTask.WhenAll(cardFadeTask2, secondBgTask));

            foreach (var card in m_SpawnCards)
            {
                if (card != null)
                    Destroy(card);
            }
        }
        m_SpawnCards = null;

        await TutorialAwait(UniTask.WaitUntil(() => m_SpawnCards == null || m_SpawnCards.Length == 0));

        // ブラックジャックではジョーカーを除外してデッキを生成する
        var bjPrefabs = m_CardPrefabs
            .Where(p => p != null && p.name.IndexOf("Joker", System.StringComparison.OrdinalIgnoreCase) < 0)
            .ToArray();
        m_SpawnCards = new GameObject[bjPrefabs.Length];
        for (int i = 0; i < bjPrefabs.Length; i++)
        {
            m_SpawnCards[i] = Instantiate(bjPrefabs[i], m_DeckParent);
            m_SpawnCards[i].transform.localPosition = Vector3.zero;
            m_SpawnCards[i].SetActive(false);
        }
        Shuffle(m_SpawnCards);

        PrepareTutorialDeck();

        // ベッティングフェーズ
        //m_BlackjackFlow = BlackjackFlow.Betting;
        BeginRoundPresentation(useSeatChips: false);
        await TutorialAwait(RunBlackjackBettingAsync());

        // 初期配布フェーズ
        //m_BlackjackFlow = BlackjackFlow.InitialDeal;
        await TutorialAwait(DealBlackjackInitialCards());

        // プレイヤーのブラックジャック判定
        int playerValue = CalculateBlackjackHandValue(m_BlackjackPlayerCards);
        int dealerUpCardValue = CalculateBlackjackHandValue(new List<GameObject> { m_BlackjackDealerCards[0] });
        bool playerBlackjack = IsBlackjack(m_BlackjackPlayerCards);

        // ディーラーのアップカードがAの場合、インシュランス
        if (dealerUpCardValue == 11 && !playerBlackjack)
        {
            //m_BlackjackFlow = BlackjackFlow.Insurance;
            await TutorialAwait(RunInsuranceAsync());
        }

        // プレイヤーがブラックジャックの場合、即座に結果へ
        if (playerBlackjack)
        {
            // ディーラーのホールカードを公開
            await TutorialAwait(RevealDealerHoleCard());
            bool dealerBlackjack = IsBlackjack(m_BlackjackDealerCards);

            if (dealerBlackjack)
            {
                Debug.Log("両者ブラックジャック - プッシュ");
                await TutorialAwait(ShowBlackjackResult(
                    GetLocalizedSD(m_CasinoTextTable?.SD_BJPush, "Push"),
                    0,
                    SpaceCasino.Casino.Result.CasinoResultOutcome.Draw));
            }
            else
            {
                Debug.Log("プレイヤー ブラックジャック勝利!");
                int payout = (int)(m_BlackjackPlayerBet * 2.5f); // 1.5倍 + 元本
                await TutorialAwait(ShowBlackjackResult(
                    GetLocalizedSD(m_CasinoTextTable?.SD_BJBlackjack, "Blackjack!"),
                    payout,
                    SpaceCasino.Casino.Result.CasinoResultOutcome.Win));
            }
        }
        else
        {
            // プレイヤーアクションフェーズ
            //m_BlackjackFlow = BlackjackFlow.PlayerAction;
            bool playerBusted = await TutorialAwait(RunPlayerActionPhase());

            // Surrenderの場合は即座に終了
            if (m_BlackjackSurrendered)
            {
                // サレンダーはベットの半分を失うので負け扱い
                await TutorialAwait(ShowBlackjackResult(
                    GetLocalizedSD(m_CasinoTextTable?.SD_BJSurrendered, "Surrendered"),
                    0,
                    SpaceCasino.Casino.Result.CasinoResultOutcome.Lose));
            }
            else if (m_BlackjackSplitActive)
            {
                // Split手をプレイした場合
                // ディーラーアクションフェーズ
                //m_BlackjackFlow = BlackjackFlow.DealerAction;
                await TutorialAwait(RunDealerActionPhase());

                // 各ハンドの結果を判定
                //m_BlackjackFlow = BlackjackFlow.Result;

                int firstHandValue = CalculateBlackjackHandValue(m_BlackjackPlayerCards);
                int secondHandValue = CalculateBlackjackHandValue(m_BlackjackSplitCards);
                int dealerValue = CalculateBlackjackHandValue(m_BlackjackDealerCards);

                int totalPayout = 0;
                string resultText = "";

                // 第1ハンド判定
                string hand1Result;
                if (firstHandValue > 21)
                {
                    hand1Result = GetLocalizedSD(m_CasinoTextTable?.SD_BJBust, "Bust");
                }
                else if (dealerValue > 21 || firstHandValue > dealerValue)
                {
                    totalPayout += m_BlackjackPlayerBet * 2;
                    hand1Result = GetLocalizedSD(m_CasinoTextTable?.SD_BJYouWin, "Win");
                }
                else if (firstHandValue < dealerValue)
                {
                    hand1Result = GetLocalizedSD(m_CasinoTextTable?.SD_BJDealerWins, "Lose");
                }
                else
                {
                    totalPayout += m_BlackjackPlayerBet;
                    hand1Result = GetLocalizedSD(m_CasinoTextTable?.SD_BJPush, "Push");
                }

                // 第2ハンド判定
                string hand2Result;
                if (secondHandValue > 21)
                {
                    hand2Result = GetLocalizedSD(m_CasinoTextTable?.SD_BJBust, "Bust");
                }
                else if (dealerValue > 21 || secondHandValue > dealerValue)
                {
                    totalPayout += m_BlackjackSplitBet * 2;
                    hand2Result = GetLocalizedSD(m_CasinoTextTable?.SD_BJYouWin, "Win");
                }
                else if (secondHandValue < dealerValue)
                {
                    hand2Result = GetLocalizedSD(m_CasinoTextTable?.SD_BJDealerWins, "Lose");
                }
                else
                {
                    totalPayout += m_BlackjackSplitBet;
                    hand2Result = GetLocalizedSD(m_CasinoTextTable?.SD_BJPush, "Push");
                }

                string splitLineFmt = m_CasinoTextTable?.SD_BJSplitLineFmt != null
                    ? m_CasinoTextTable.SD_BJSplitLineFmt.GetText(CameraManager.Instance.UICanvasCtrl.CurrentLanguage)
                    : "Hand {0}: {1}";
                if (string.IsNullOrEmpty(splitLineFmt)) splitLineFmt = "Hand {0}: {1}";
                resultText = string.Format(splitLineFmt, 1, hand1Result) + "\n" + string.Format(splitLineFmt, 2, hand2Result);

                // スプリットは2ハンド合算で勝敗を決める。totalPayout はグロスなので、
                // 既に確定している両ハンドのベット額を引いて収支に直す（新しい配当計算はしない）。
                int splitStake = m_BlackjackPlayerBet + m_BlackjackSplitBet;
                var splitOutcome = totalPayout > splitStake
                    ? SpaceCasino.Casino.Result.CasinoResultOutcome.Win
                    : totalPayout < splitStake
                        ? SpaceCasino.Casino.Result.CasinoResultOutcome.Lose
                        : SpaceCasino.Casino.Result.CasinoResultOutcome.Draw;
                await TutorialAwait(ShowBlackjackResult(resultText, totalPayout, splitOutcome));
            }
            else if (!playerBusted)
            {
                // ディーラーアクションフェーズ
                //m_BlackjackFlow = BlackjackFlow.DealerAction;
                await TutorialAwait(RunDealerActionPhase());

                // 勝敗判定
                //m_BlackjackFlow = BlackjackFlow.Result;
                int result = DetermineBlackjackWinner();
                int payout = CalculateBlackjackPayout(result);

                string resultText = result == 1 ? GetLocalizedSD(m_CasinoTextTable?.SD_BJYouWin, "You Win!")
                                 : result == -1 ? GetLocalizedSD(m_CasinoTextTable?.SD_BJDealerWins, "Dealer Wins")
                                 :                GetLocalizedSD(m_CasinoTextTable?.SD_BJPush, "Push");
                // 既存の勝敗判定 result（1=勝ち / -1=負け / 0=プッシュ）をそのまま演出へ渡す
                await TutorialAwait(ShowBlackjackResult(
                    resultText,
                    payout,
                    result == 1 ? SpaceCasino.Casino.Result.CasinoResultOutcome.Win
                    : result == -1 ? SpaceCasino.Casino.Result.CasinoResultOutcome.Lose
                    : SpaceCasino.Casino.Result.CasinoResultOutcome.Draw));
            }
            else
            {
                // プレイヤーバースト
                await TutorialAwait(ShowBlackjackResult(
                    GetLocalizedSD(m_CasinoTextTable?.SD_BJBust, "Bust!"),
                    0,
                    SpaceCasino.Casino.Result.CasinoResultOutcome.Lose));
            }
        }

        // インシュランス配当
        if (m_BlackjackInsuranceTaken)
        {
            await TutorialAwait(RevealDealerHoleCard());
            bool dealerBlackjack = IsBlackjack(m_BlackjackDealerCards);
            if (dealerBlackjack)
            {
                int insurancePayout = m_BlackjackInsuranceBet * 3; // 2:1 + 元本
                m_CharaSO.StarChip += insurancePayout;
                Debug.Log($"インシュランス成功: +{insurancePayout}チップ");
            }
        }

        // 終了処理
        long blackjackWager = (long)m_BlackjackPlayerBet + m_BlackjackSplitBet + m_BlackjackInsuranceBet;
        long blackjackNet = m_CharaSO.StarChip - m_ResultStartChips;
        PresentCardResult(CasinoGameKind.Blackjack, m_BlackjackResultOutcome,
            blackjackWager + blackjackNet,
            m_BlackjackSurrendered ? CasinoResultReason.BlackjackSurrender :
            m_BlackjackSplitActive ? CasinoResultReason.BlackjackSplit : CasinoResultReason.BlackjackTotals,
            CalculateBlackjackHandValue(m_BlackjackPlayerCards),
            m_BlackjackSplitActive ? CalculateBlackjackHandValue(m_BlackjackSplitCards) : CalculateBlackjackHandValue(m_BlackjackDealerCards),
            blackjackWager);
        await TutorialAwait(CameraManager.Instance.ModelUICameraCtrl.SetCurrentChipsHeldValue());
        await TutorialAwait(EndBlackjack(ui));
    }

    /// <summary>
    /// ベッティングフェーズ - プレイヤーがベット額を入力
    /// </summary>
    async UniTask RunBlackjackBettingAsync()
    {
        var ui = CameraManager.Instance.ModelUICameraCtrl.PlayCard;
        var blackjackUI = ui.BlackjackGroup;
        //var sharedUI = ui.SharedUI;

        // ベットパネル表示
        /*if (sharedUI.PotPanel != null)
        {
            AllMaterialSetTransparent(sharedUI.PotPanel.MeshR.materials, 0.0f);
            sharedUI.PotPanel.TMP.color = new Color(sharedUI.PotPanel.TMP.color.r, sharedUI.PotPanel.TMP.color.g, sharedUI.PotPanel.TMP.color.b, 0.0f);
            sharedUI.PotPanel.TMP_1.color = new Color(sharedUI.PotPanel.TMP_1.color.r, sharedUI.PotPanel.TMP_1.color.g, sharedUI.PotPanel.TMP_1.color.b, 0.0f);
            sharedUI.PotPanel.MeshR.gameObject.SetActive(true);

            Sequence fadeInSeq = DOTween.Sequence();
            fadeInSeq.Join(AllMaterialDOFadeSequence(sharedUI.PotPanel.MeshR.materials, new float[] { 1.0f, 0.97f, 1.0f, 0.97f }));
            fadeInSeq.Join(sharedUI.PotPanel.TMP.DOFade(1.0f, 0.2f));
            fadeInSeq.Join(sharedUI.PotPanel.TMP_1.DOFade(1.0f, 0.2f));
            await fadeInSeq.AsyncWaitForCompletion().AsUniTask();
        }*/

        // ベット額入力（ポーカーと同じシステム使用）
        var betResult = await TutorialAwait(WaitForPlayerBettingAmountAsync());
        if (betResult.cancelled)
        {
            // キャンセルされた場合、ゲーム終了処理を実行
            await TutorialAwait(ResetToGameEndState());
            return;
        }

        m_BlackjackPlayerBet = betResult.amount;
        m_CharaSO.StarChip -= m_BlackjackPlayerBet;
        SpaceCasino.UI.TutorialCasino.Paid(this, m_BlackjackPlayerBet);

        // 所持チップ更新
        await TutorialAwait(CameraManager.Instance.ModelUICameraCtrl.SetCurrentChipsHeldValue());

        // ベットパネル非表示
        /*if (sharedUI.PotPanel != null)
        {
            Sequence fadeOutSeq = DOTween.Sequence();
            fadeOutSeq.Join(AllMaterialDOFadeSequence(sharedUI.PotPanel.MeshR.materials, 0.0f));
            fadeOutSeq.Join(sharedUI.PotPanel.TMP.DOFade(0.0f, 0.2f));
            fadeOutSeq.Join(sharedUI.PotPanel.TMP_1.DOFade(0.0f, 0.2f));
            await fadeOutSeq.AsyncWaitForCompletion().AsUniTask();
            sharedUI.PotPanel.MeshR.gameObject.SetActive(false);
        }*/

        Debug.Log($"ブラックジャック ベット: {m_BlackjackPlayerBet}チップ");
    }

    /// <summary>
    /// 初期カード配布 - プレイヤーとディーラーに2枚ずつ
    /// </summary>
    async UniTask DealBlackjackInitialCards()
    {
#if UNITY_EDITOR || SPACECASINO_DEBUG
        ApplyDebugBlackjackInitialCards();
#endif
        // カード背景を表示（フェードイン）
        await TutorialAwait(HandCardDialogueDirection());

        // プレイヤー1枚目
        await TutorialAwait(DealCardToBlackjackHand(m_BlackjackPlayerCards, m_BlackjackPlayerCardParent, true, true));
        await TutorialAwait(UniTask.Delay(300));

        // ディーラー1枚目（表向き） + バンカー背景フェードイン（初回のみ）
        bool bankerWasActive = m_BankerBackGroundGroup != null && m_BankerBackGroundGroup.gameObject.activeSelf;
        var bankerFadeTask = bankerWasActive
            ? UniTask.CompletedTask
            : ShowBankerBackGroundAsync();
        await TutorialAwait(UniTask.WhenAll(
            DealCardToBlackjackHand(m_BlackjackDealerCards, m_BlackjackDealerCardParent, true),
            bankerFadeTask));
        await TutorialAwait(UniTask.Delay(300));

        // プレイヤー2枚目
        await TutorialAwait(DealCardToBlackjackHand(m_BlackjackPlayerCards, m_BlackjackPlayerCardParent, true, true));
        await TutorialAwait(UniTask.Delay(300));

        // ディーラー2枚目（裏向き）
        await TutorialAwait(DealCardToBlackjackHand(m_BlackjackDealerCards, m_BlackjackDealerCardParent, false));
        await TutorialAwait(UniTask.Delay(300));

        // ハンド価値更新
        await TutorialAwait(UpdateBlackjackHandValueUI());
    }

    async UniTask ShowBankerBackGroundAsync()
    {
        if (m_BankerBackGroundGroup == null) return;

        // side-info テキスト設定
        if (m_BankerSideInfo != null)
            m_BankerSideInfo.text = "Dealer";

        m_BankerBackGroundGroup.gameObject.SetActive(true);
        m_BankerBackGroundGroup.Alpha = 0f;
        await DOTween.To(() => m_BankerBackGroundGroup.Alpha,
            x => m_BankerBackGroundGroup.Alpha = x,
            1f, m_UpDisplayDuration).AsyncWaitForCompletion().AsUniTask();
    }

    async UniTask HideBankerBackGroundAsync()
    {
        if (m_BankerBackGroundGroup == null || !m_BankerBackGroundGroup.gameObject.activeSelf) return;
        await DOTween.To(() => m_BankerBackGroundGroup.Alpha,
            x => m_BankerBackGroundGroup.Alpha = x,
            0f, m_UpDisplayDuration).AsyncWaitForCompletion().AsUniTask();
        m_BankerBackGroundGroup.gameObject.SetActive(false);
    }

    /// <summary>
    /// ブラックジャックアクションパネルをスライド+スケールでアニメーション表示します。
    /// </summary>
    async UniTask ShowActionPanelAsync(GameObject panel)
    {
        if (panel == null) return;
        var t = panel.transform;
        Vector3 origPos = t.localPosition;
        t.localPosition = new Vector3(m_ActionPanelSlideOffsetX, origPos.y, origPos.z);
        t.localScale = Vector3.one * 0.8f;
        panel.SetActive(true);
        await DOTween.Sequence()
            .Join(t.DOLocalMoveX(origPos.x, m_ActionPanelShowDuration).SetEase(Ease.OutBack))
            .Join(t.DOScale(Vector3.one, m_ActionPanelShowDuration).SetEase(Ease.OutBack))
            .AsyncWaitForCompletion().AsUniTask();
    }

    /// <summary>
    /// ブラックジャックアクションパネルをスライド+スケールでアニメーション非表示にします。
    /// </summary>
    async UniTask HideActionPanelAsync(GameObject panel)
    {
        if (panel == null || !panel.activeSelf) return;
        var t = panel.transform;
        Vector3 origPos = t.localPosition;
        await DOTween.Sequence()
            .Join(t.DOLocalMoveX(m_ActionPanelSlideOffsetX, m_ActionPanelShowDuration).SetEase(Ease.OutBack))
            .Join(t.DOScale(Vector3.one * 0.8f, m_ActionPanelShowDuration).SetEase(Ease.OutBack))
            .AsyncWaitForCompletion().AsUniTask();
        panel.SetActive(false);
        t.localPosition = origPos;
        t.localScale = Vector3.one;
    }

    /// <summary>
    /// アクションパネルを順番にスタガーアニメーションで表示します（ポーカーのベットボタン演出に倣う）。
    /// </summary>
    async UniTask ShowActionPanelsStaggered(List<GameObject> panels)
    {
        if (panels == null || panels.Count == 0) return;

        var origPositions = new Vector3[panels.Count];
        Sequence seq = DOTween.Sequence();

        for (int i = 0; i < panels.Count; i++)
        {
            if (panels[i] == null) continue;
            var t = panels[i].transform;

            // アクティブ化前に必ずスケールをリセットし位置を画面外にセット
            t.localScale = Vector3.one;
            panels[i].SetActive(false);
            origPositions[i] = t.localPosition;
            t.localPosition = new Vector3(m_ActionPanelSlideOffsetX, origPositions[i].y, origPositions[i].z);
            t.localScale = Vector3.one * 0.8f;
            panels[i].SetActive(true);

            float startTime = i * 0.15f;
            _ = seq.Insert(startTime, t.DOLocalMoveX(origPositions[i].x, m_ActionPanelShowDuration).SetEase(Ease.OutBack));
            _ = seq.Insert(startTime, t.DOScale(Vector3.one, m_ActionPanelShowDuration).SetEase(Ease.OutBack));
        }

        await seq.AsyncWaitForCompletion().AsUniTask();
    }

    // _EdgeColor 暗化用キャッシュ（Renderer → オリジナル色）
    Dictionary<Renderer, Color> m_RendererOriginalEdgeColors = new Dictionary<Renderer, Color>();

    // side-info カウントアップアニメーション用・前回表示値
    int m_SideInfoPrevPlayerValue = 0;
    int m_SideInfoPrevSecondPlayerValue = 0;
    int m_SideInfoPrevDealerValue = 0;

    /// <summary>
    /// 非アクティブなブラックジャックダイアログを _EdgeColor で暗化/復元します。
    /// </summary>
    void SetBlackjackGroupDim(RendererGroupAlpha group, bool dim)
    {
        if (group == null) return;
        int propId = Shader.PropertyToID("_EdgeColor");
        var mpb = new MaterialPropertyBlock();

        foreach (var r in group.GetComponentsInChildren<Renderer>(true))
        {
            if (r.sharedMaterials.Length == 0 || r.sharedMaterials[0] == null) continue;
            if (!r.sharedMaterials[0].HasProperty(propId)) continue;

            if (!m_RendererOriginalEdgeColors.ContainsKey(r))
                m_RendererOriginalEdgeColors[r] = r.sharedMaterials[0].GetColor(propId);

            Color orig = m_RendererOriginalEdgeColors[r];
            Color target = dim
                ? new Color(orig.r * m_InactiveDimMultiplier, orig.g * m_InactiveDimMultiplier, orig.b * m_InactiveDimMultiplier, orig.a)
                : orig;

            r.GetPropertyBlock(mpb, 0);
            mpb.SetColor(propId, target);
            r.SetPropertyBlock(mpb, 0);
        }
    }

    /// <summary>
    /// side-info TMP のテキスト色と _GlowColor を暗化/復元します。
    /// </summary>
    void SetSideInfoDim(TextMeshPro tmp, bool dim)
    {
        if (tmp == null) return;

        // オリジナル色をキャッシュ
        if (!m_TmpOriginalColors.ContainsKey(tmp))
            m_TmpOriginalColors[tmp] = tmp.color;

        if (dim)
        {
            Color orig = m_TmpOriginalColors[tmp];
            Color dimmed = new Color(orig.r * m_InactiveDimMultiplier,
                                     orig.g * m_InactiveDimMultiplier,
                                     orig.b * m_InactiveDimMultiplier,
                                     orig.a);
            tmp.color = dimmed;
            tmp.fontMaterial.SetColor("_GlowColor", dimmed);
        }
        else
        {
            Color orig = m_TmpOriginalColors[tmp];
            tmp.color = orig;
            tmp.fontMaterial.SetColor("_GlowColor", orig);
        }
    }

    /// <summary>
    /// ブラックジャック開始時に全暗化状態をリセットします。
    /// </summary>
    void ResetBlackjackDimStates()
    {
        SetBlackjackGroupDim(m_CardBackGroundGroup, false);
        SetBlackjackGroupDim(m_SecondCardBackGroundGroup, false);
        SetBlackjackGroupDim(m_BankerBackGroundGroup, false);
        SetSideInfoDim(m_PlayerSideInfo, false);
        SetSideInfoDim(m_PlayerSecondSideInfo, false);
        SetSideInfoDim(m_BankerSideInfo, false);

        // カウントアップ前回値をリセット
        m_SideInfoPrevPlayerValue = 0;
        m_SideInfoPrevSecondPlayerValue = 0;
        m_SideInfoPrevDealerValue = 0;
    }

    /// <summary>
    /// 手札のダイアログの向きを配布されるプレイヤーカードと同じ向きに合わせます。
    /// </summary>
    async UniTask HandCardDialogueDirection()
    {
        if (m_CardBackGroundGroup == null || m_DeckParent == null) return;

        // プレイヤーカード（表向き）と同じ world rotation を m_CardBackGround に直接設定する
        m_CardBackGroundGroup.transform.rotation = m_DeckParent.rotation * Quaternion.Euler(
            m_PlayerHandsXRot,
            m_BlackjackCardFaceUpRotation.y,
            m_BlackjackCardFaceUpRotation.z);

        // side-info テキスト設定
        if (m_PlayerSideInfo != null)
            m_PlayerSideInfo.text = "Player";

        // すでにアクティブ（次ゲームの再利用）の場合はフェードインをスキップ
        if (m_CardBackGroundGroup.gameObject.activeSelf)
            return;

        // フェードイン
        m_CardBackGroundGroup.gameObject.SetActive(true);
        if (m_CardBackGroundGroup != null)
        {
            m_CardBackGroundGroup.Alpha = 0f;
            await DOTween.To(() => m_CardBackGroundGroup.Alpha,
                x => m_CardBackGroundGroup.Alpha = x,
                1f, m_UpDisplayDuration).AsyncWaitForCompletion().AsUniTask();
        }
    }

    async UniTask SecondHandCardDialogueDirection()
    {
        if (m_SecondCardBackGroundGroup == null || m_DeckParent == null) return;

        m_SecondCardBackGroundGroup.transform.rotation = m_DeckParent.rotation * Quaternion.Euler(
            m_PlayerHandsXRot,
            m_BlackjackCardFaceUpRotation.y,
            m_BlackjackCardFaceUpRotation.z);

        // side-info テキスト設定（第2ハンドは dim 状態で表示）
        if (m_PlayerSecondSideInfo != null)
            m_PlayerSecondSideInfo.text = "Player";
        SetBlackjackGroupDim(m_SecondCardBackGroundGroup, true);
        SetSideInfoDim(m_PlayerSecondSideInfo, true);

        // フェードイン（暗化状態を維持したままフェードイン）
        m_SecondCardBackGroundGroup.gameObject.SetActive(true);
        if (m_SecondCardBackGroundGroup != null)
        {
            m_SecondCardBackGroundGroup.Alpha = 0f;
            // SetActive 後に MPB が保持されるよう dim を再適用
            SetBlackjackGroupDim(m_SecondCardBackGroundGroup, true);
            await DOTween.To(() => m_SecondCardBackGroundGroup.Alpha,
                x => m_SecondCardBackGroundGroup.Alpha = x,
                1f, m_UpDisplayDuration).AsyncWaitForCompletion().AsUniTask();
        }
    }

    /// <summary>
    /// ブラックジャックのカード背景をフェードアウトして非アクティブにする
    /// </summary>
    async UniTask HideBlackjackCardBackgrounds()
    {
        var tasks = new List<UniTask>();

        if (m_CardBackGroundGroup != null && m_CardBackGroundGroup.gameObject.activeSelf)
        {
            if (m_CardBackGroundGroup != null)
            {
                tasks.Add(DOTween.To(() => m_CardBackGroundGroup.Alpha,
                    x => m_CardBackGroundGroup.Alpha = x,
                    0f, m_UpDisplayDuration)
                    .AsyncWaitForCompletion().AsUniTask()
                    .ContinueWith(() => m_CardBackGroundGroup.gameObject.SetActive(false)));
            }
            else
            {
                m_CardBackGroundGroup.gameObject.SetActive(false);
            }
        }

        if (m_SecondCardBackGroundGroup != null && m_SecondCardBackGroundGroup.gameObject.activeSelf)
        {
            if (m_SecondCardBackGroundGroup != null)
            {
                tasks.Add(DOTween.To(() => m_SecondCardBackGroundGroup.Alpha,
                    x => m_SecondCardBackGroundGroup.Alpha = x,
                    0f, m_UpDisplayDuration)
                    .AsyncWaitForCompletion().AsUniTask()
                    .ContinueWith(() => m_SecondCardBackGroundGroup.gameObject.SetActive(false)));
            }
            else
            {
                m_SecondCardBackGroundGroup.gameObject.SetActive(false);
            }
        }

        if (tasks.Count > 0)
            await UniTask.WhenAll(tasks);

        // バンカー背景は EndBlackjack 側でフェードアウトするためここでは操作しない
    }

    /// <summary>
    /// ブラックジャックハンドにカードを配る
    /// </summary>
    async UniTask DealCardToBlackjackHand(List<GameObject> hand, Transform parent, bool faceUp, bool? player = false)
    {
        if (m_SpawnCards == null || m_SpawnCards.Length == 0) return;

#if UNITY_EDITOR || SPACECASINO_DEBUG
        ApplyDebugBlackjackNextHit();
#endif
        // 次の未使用カードを探す
        GameObject card = null;
        for (int i = 0; i < m_SpawnCards.Length; i++)
        {
            if (!m_SpawnCards[i].activeSelf)
            {
                card = m_SpawnCards[i];
                break;
            }
        }

        if (card == null)
        {
            Debug.LogWarning("デッキにカードが残っていません");
            return;
        }

        hand.Add(card);
        card.SetActive(true);
        AudioManager.Instance.PlaySE(SeType.PlayCardBlackjackDealCard);

        // カードの向きを設定（インスペクター調整可能）
        if (!faceUp)
        {
            // 裏向き
            //card.transform.localRotation = Quaternion.Euler(m_BlackjackCardFaceDownRotation);
            if (player.Value)
            {
                card.transform.localRotation = Quaternion.Euler(new Vector3(m_PlayerHandsXRot, m_BlackjackCardFaceDownRotation.y, m_BlackjackCardFaceDownRotation.z));
            }
            else
            {
                card.transform.localRotation = Quaternion.Euler(m_BlackjackCardFaceDownRotation);
            }
        }
        else
        {
            // 表向き
            //card.transform.localRotation = Quaternion.Euler(m_BlackjackCardFaceUpRotation);
            if (player.Value)
            {
                Vector3 dir = new Vector3(m_PlayerHandsXRot, m_BlackjackCardFaceUpRotation.y, m_BlackjackCardFaceUpRotation.z);
                card.transform.localRotation = Quaternion.Euler(dir);
            }
            else
            {
                card.transform.localRotation = Quaternion.Euler(m_BlackjackCardFaceUpRotation);
            }
        }

        // カードを親の下に配置してアニメーション
        await TutorialAwait(SpreadBlackjackCards(hand, parent));
    }

    /// <summary>
    /// ブラックジャックのカードを整列表示
    /// </summary>
    async UniTask SpreadBlackjackCards(List<GameObject> cards, Transform parent)
    {
        // 前回の縮小が残ったまま幅を測ると、配り直すたびに縮み続けるのでまず基準スケールへ戻す
        ApplyBlackjackCardScale(cards, 1f);

        float spacing = CalculateBlackjackCardSpacing(cards, parent, out float cardScale, out float cardWidth);
        ApplyBlackjackCardScale(cards, cardScale);

        List<Vector3> positions = CalculateAlignedPositions(cards.Count, parent.position, parent.right, spacing);
        Vector3 liftStep = GetBlackjackCardLiftStep(parent, cardWidth);

        var tasks = new List<UniTask>();
        for (int i = 0; i < cards.Count; i++)
        {
            if (cards[i] == null) continue;
            AudioManager.Instance.PlaySE(SeType.PlayCardCardMove);
            // 後に配ったカードほどカメラ側へ寄せ、重なったときの前後を確定させる（同一平面だとちらつく）
            tasks.Add(cards[i].transform.DOMove(positions[i] + liftStep * i, 0.3f).AsyncWaitForCompletion().AsUniTask());
        }

        await UniTask.WhenAll(tasks);
    }

    /// <summary>
    /// 手札の並び間隔を求める。カード同士は重ねない。
    /// 背景パネルに収まるうちはパネル幅に合わせて詰め、収まらなくなったら原寸のまま横へ広げる。
    /// 広げてよいのはパネル幅の <see cref="m_BlackjackCardMaxRowWidthRatio"/> 倍までで、
    /// それを超える枚数では <paramref name="cardScale"/> でカードごと縮小して収める。
    /// 幅が測れないときは基準間隔をそのまま使う
    /// </summary>
    float CalculateBlackjackCardSpacing(List<GameObject> cards, Transform parent, out float cardScale, out float cardWidth)
    {
        cardScale = 1f;
        cardWidth = 0f;

        // 卓ローカル単位で持っているのでワールドへ直す（卓を拡大しても見え方が変わらない）
        float maxSpacing = m_BlackjackCardMaxSpacing * TableScale;

        float spacing = maxSpacing;
        if (cards == null || cards.Count <= 1 || parent == null) return spacing;

        GameObject sample = null;
        for (int i = 0; i < cards.Count && sample == null; i++) sample = cards[i];
        if (sample == null) return spacing;

        cardWidth = MeasureWidthAlong(sample.transform, parent.right);
        if (cardWidth <= 0f) return spacing;

        // 重ねない最小の間隔。わずかなすき間を足して隣とくっついて見えないようにする
        float noOverlapSpacing = cardWidth * (1f + m_BlackjackCardGapRatio);

        RendererGroupAlpha background = ResolveBlackjackCardBackground(parent);
        float panelWidth = background != null ? MeasureWidthAlong(background.transform, parent.right) : 0f;
        if (panelWidth <= 0f) return Mathf.Max(noOverlapSpacing, spacing);

        // パネルに収まるなら合わせて詰めるが、重なる所までは詰めない。
        // 下限が基準間隔を上回るときは重ねない方を優先する（Mathf.Clamp は min を勝たせる）
        int gaps = cards.Count - 1;
        spacing = Mathf.Clamp((panelWidth - cardWidth) / gaps, noOverlapSpacing, maxSpacing);

        // 重ねない分だけ横に伸びるので、広げてよい上限を超えた分はカードごと縮めて収める
        float maxRowWidth = panelWidth * m_BlackjackCardMaxRowWidthRatio;
        float span = spacing * gaps + cardWidth;
        if (span > maxRowWidth)
        {
            cardScale = maxRowWidth / span;
            spacing *= cardScale;
            cardWidth *= cardScale;
        }

        return spacing;
    }

    /// <summary>
    /// 手札のスケールをプレハブ基準の倍率で設定する。
    /// 現在値に掛けると再配置のたびに縮み続けるため、必ず基準スケールから作り直す
    /// </summary>
    void ApplyBlackjackCardScale(List<GameObject> cards, float scale)
    {
        if (cards == null) return;

        Vector3 baseScale = m_CardPrefabs != null && m_CardPrefabs.Length > 0 && m_CardPrefabs[0] != null
            ? m_CardPrefabs[0].transform.localScale
            : Vector3.one;

        for (int i = 0; i < cards.Count; i++)
        {
            if (cards[i] == null) continue;
            cards[i].transform.localScale = baseScale * scale;
        }
    }

    /// <summary>
    /// 重なったカードが同一平面上で描画順を奪い合わないよう、1枚ごとにカメラ側へ寄せる量を返す。
    /// 卓の向きに依存しないよう、卓の法線ではなくカメラへの方向を使う
    /// </summary>
    Vector3 GetBlackjackCardLiftStep(Transform parent, float cardWidth)
    {
        if (parent == null || cardWidth <= 0f) return Vector3.zero;

        Camera cam = CameraManager.Instance != null && CameraManager.Instance.Casino_MainCameraCtrl != null
            ? CameraManager.Instance.Casino_MainCameraCtrl.MainCamera
            : null;
        if (cam == null) return Vector3.zero;

        Vector3 toCamera = cam.transform.position - parent.position;
        if (toCamera.sqrMagnitude <= Mathf.Epsilon) return Vector3.zero;

        return toCamera.normalized * (cardWidth * 0.01f);
    }

    /// <summary>手札の親から、対応する背景パネルを引く</summary>
    RendererGroupAlpha ResolveBlackjackCardBackground(Transform parent)
    {
        if (parent == m_SecondHandCardParent) return m_SecondCardBackGroundGroup;
        if (parent == m_BlackjackDealerCardParent) return m_BankerBackGroundGroup;
        return m_CardBackGroundGroup;
    }

    /// <summary>
    /// 指定軸に沿ったワールド幅を求める。
    /// 卓が傾いておりカードも回転しているため、軸並行境界（Renderer.bounds）では実寸より大きく出る。
    /// メッシュのローカル境界を実際の回転・スケールごと軸へ射影して実寸を得る。
    /// bounds はメッシュを読めない設定でも取得できるので isReadable に依存しない
    /// </summary>
    float MeasureWidthAlong(Transform root, Vector3 axis)
    {
        if (root == null) return 0f;

        float min = float.MaxValue;
        float max = float.MinValue;

        MeshFilter[] filters = root.GetComponentsInChildren<MeshFilter>(true);
        for (int i = 0; i < filters.Length; i++)
        {
            Mesh mesh = filters[i].sharedMesh;
            if (mesh == null) continue;

            Matrix4x4 m = filters[i].transform.localToWorldMatrix;
            Bounds local = mesh.bounds;
            Vector3 e = local.extents;

            // ローカル各軸をワールドへ移してから射影する（＝有向境界の射影幅）
            float half =
                Mathf.Abs(Vector3.Dot(axis, m.MultiplyVector(Vector3.right) * e.x)) +
                Mathf.Abs(Vector3.Dot(axis, m.MultiplyVector(Vector3.up) * e.y)) +
                Mathf.Abs(Vector3.Dot(axis, m.MultiplyVector(Vector3.forward) * e.z));

            float center = Vector3.Dot(axis, m.MultiplyPoint3x4(local.center));
            min = Mathf.Min(min, center - half);
            max = Mathf.Max(max, center + half);
        }

        return max > min ? max - min : 0f;
    }

    /// <summary>
    /// インシュランスの選択
    /// </summary>
    async UniTask RunInsuranceAsync()
    {
        var ui = CameraManager.Instance.ModelUICameraCtrl.PlayCard;
        var blackjackUI = ui.BlackjackGroup;

        // インシュランスパネル表示
        /*
        if (blackjackUI.InsuranceParent != null)
        {
            blackjackUI.InsuranceParent.gameObject.SetActive(true);
            AllMaterialSetTransparent(blackjackUI.InsuranceYesPanel.MeshR.materials, 0.0f);
            AllMaterialSetTransparent(blackjackUI.InsuranceNoPanel.MeshR.materials, 0.0f);
            blackjackUI.InsuranceYesPanel.TMP.color = new Color(blackjackUI.InsuranceYesPanel.TMP.color.r, blackjackUI.InsuranceYesPanel.TMP.color.g, blackjackUI.InsuranceYesPanel.TMP.color.b, 0.0f);
            blackjackUI.InsuranceNoPanel.TMP.color = new Color(blackjackUI.InsuranceNoPanel.TMP.color.r, blackjackUI.InsuranceNoPanel.TMP.color.g, blackjackUI.InsuranceNoPanel.TMP.color.b, 0.0f);

            Sequence fadeInSeq = DOTween.Sequence();
            fadeInSeq.Join(AllMaterialDOFadeSequence(blackjackUI.InsuranceYesPanel.MeshR.materials, new float[] { 1.0f, 0.97f, 1.0f, 0.97f }));
            fadeInSeq.Join(AllMaterialDOFadeSequence(blackjackUI.InsuranceNoPanel.MeshR.materials, new float[] { 1.0f, 0.97f, 1.0f, 0.97f }));
            fadeInSeq.Join(blackjackUI.InsuranceYesPanel.TMP.DOFade(1.0f, 0.2f));
            fadeInSeq.Join(blackjackUI.InsuranceNoPanel.TMP.DOFade(1.0f, 0.2f));
            await fadeInSeq.AsyncWaitForCompletion().AsUniTask();
        }
        */
        await TutorialAwait(CameraManager.Instance.ModelUICameraCtrl.ShowGroup(blackjackUI.InsuranceGroup));

        var tcs = new UniTaskCompletionSource<bool>();

        RegisterButtonAction(blackjackUI.InsuranceYes.gameObject, EventTriggerType.PointerClick, async (data) =>
        {
            await TutorialAwait(UniTask.WaitUntil(() => !CameraManager.Instance.ModelUICameraCtrl.isClickAnimation));
            tcs.TrySetResult(true);
        });
        RegisterButtonAction(blackjackUI.InsuranceNo.gameObject, EventTriggerType.PointerClick, async (data) =>
        {
            await TutorialAwait(UniTask.WaitUntil(() => !CameraManager.Instance.ModelUICameraCtrl.isClickAnimation));
            tcs.TrySetResult(false);
        });

        bool takeInsurance = await TutorialAwait(tcs.Task);

        ClearBettingAction(blackjackUI.InsuranceYes.gameObject);
        ClearBettingAction(blackjackUI.InsuranceNo.gameObject);

        if (takeInsurance)
        {
            m_BlackjackInsuranceTaken = true;
            m_BlackjackInsuranceBet = m_BlackjackPlayerBet / 2;
            m_CharaSO.StarChip -= m_BlackjackInsuranceBet;
            Debug.Log($"インシュランス取得: {m_BlackjackInsuranceBet}チップ");

            // 所持チップ更新
            var sharedUI = CameraManager.Instance.ModelUICameraCtrl.Fixed;
            if (sharedUI.ChipsHeldPanel != null)
                sharedUI.ChipsHeldPanel.TMP_1.text = m_CharaSO.StarChip.ToString();
        }

        // インシュランスパネル非表示
        /*
        if (blackjackUI.InsuranceParent != null)
        {
            Sequence fadeOutSeq = DOTween.Sequence();
            fadeOutSeq.Join(AllMaterialDOFadeSequence(blackjackUI.InsuranceYesPanel.MeshR.materials, 0.0f));
            fadeOutSeq.Join(AllMaterialDOFadeSequence(blackjackUI.InsuranceNoPanel.MeshR.materials, 0.0f));
            fadeOutSeq.Join(blackjackUI.InsuranceYesPanel.TMP.DOFade(0.0f, 0.2f));
            fadeOutSeq.Join(blackjackUI.InsuranceNoPanel.TMP.DOFade(0.0f, 0.2f));
            await fadeOutSeq.AsyncWaitForCompletion().AsUniTask();
            blackjackUI.InsuranceParent.gameObject.SetActive(false);
        }
        */
        await TutorialAwait(CameraManager.Instance.ModelUICameraCtrl.HideGroup(blackjackUI.InsuranceGroup));
    }

    /// <summary>
    /// プレイヤーアクションフェーズ - Hit/Stand/Double/Split/Surrender
    /// </summary>
    /// <returns>バーストしたかどうか</returns>
    async UniTask<bool> RunPlayerActionPhase()
    {
        var ui = CameraManager.Instance.ModelUICameraCtrl.PlayCard;
        var blackjackUI = ui.BlackjackGroup;

        // アクションボタン表示
        if (blackjackUI.ActionButtonGroup != null)
        {
            /*
            blackjackUI.ActionButtonParent.gameObject.SetActive(true);
            AllMaterialSetTransparent(blackjackUI.HitPanel.MeshR.materials, 0.0f);
            AllMaterialSetTransparent(blackjackUI.StandPanel.MeshR.materials, 0.0f);
            AllMaterialSetTransparent(blackjackUI.DoublePanel.MeshR.materials, 0.0f);

            if (blackjackUI.SplitPanel != null)
                AllMaterialSetTransparent(blackjackUI.SplitPanel.MeshR.materials, 0.0f);
            if (blackjackUI.SurrenderPanel != null)
                AllMaterialSetTransparent(blackjackUI.SurrenderPanel.MeshR.materials, 0.0f);
            */

            /*
            blackjackUI.HitPanel.TMP.color = new Color(blackjackUI.HitPanel.TMP.color.r, blackjackUI.HitPanel.TMP.color.g, blackjackUI.HitPanel.TMP.color.b, 0.0f);
            blackjackUI.StandPanel.TMP.color = new Color(blackjackUI.StandPanel.TMP.color.r, blackjackUI.StandPanel.TMP.color.g, blackjackUI.StandPanel.TMP.color.b, 0.0f);
            blackjackUI.DoublePanel.TMP.color = new Color(blackjackUI.DoublePanel.TMP.color.r, blackjackUI.DoublePanel.TMP.color.g, blackjackUI.DoublePanel.TMP.color.b, 0.0f);

            if (blackjackUI.SplitPanel != null)
                blackjackUI.SplitPanel.TMP.color = new Color(blackjackUI.SplitPanel.TMP.color.r, blackjackUI.SplitPanel.TMP.color.g, blackjackUI.SplitPanel.TMP.color.b, 0.0f);
            if (blackjackUI.SurrenderPanel != null)
                blackjackUI.SurrenderPanel.TMP.color = new Color(blackjackUI.SurrenderPanel.TMP.color.r, blackjackUI.SurrenderPanel.TMP.color.g, blackjackUI.SurrenderPanel.TMP.color.b, 0.0f);
            */

            /*
            Sequence fadeInSeq = DOTween.Sequence();
            fadeInSeq.Join(AllMaterialDOFadeSequence(blackjackUI.HitPanel.MeshR.materials, new float[] { 1.0f, 0.97f, 1.0f, 0.97f }));
            fadeInSeq.Join(AllMaterialDOFadeSequence(blackjackUI.StandPanel.MeshR.materials, new float[] { 1.0f, 0.97f, 1.0f, 0.97f }));
            */

            // ダブルダウンは最初のターンのみ可能
            bool showDouble = m_BlackjackPlayerCards.Count == 2 && m_CharaSO.StarChip >= m_BlackjackPlayerBet;

            // Splitは最初のターンで同じランクの2枚の時のみ可能
            bool canSplit = m_BlackjackPlayerCards.Count == 2 && !m_BlackjackSplitActive && m_CharaSO.StarChip >= m_BlackjackPlayerBet;
            if (canSplit && m_BlackjackPlayerCards.Count == 2)
            {
                var card1 = CardData.GetOrCreate(m_BlackjackPlayerCards[0]);
                var card2 = CardData.GetOrCreate(m_BlackjackPlayerCards[1]);
                canSplit = card1.rank == card2.rank;
            }

            // Surrenderは最初のターンのみ可能
            bool showSurrender = m_BlackjackPlayerCards.Count == 2 && blackjackUI.SurrenderPanel != null;

            // バンカー背景と side-info を暗化（プレイヤーターン中）
            SetBlackjackGroupDim(m_BankerBackGroundGroup, true);
            SetSideInfoDim(m_BankerSideInfo, true);

            // 各パネルを順番にスタガーアニメーションで表示（Hit→Stand→Double→Split→Surrender）
            var orderedPanels = new List<GameObject>();
            orderedPanels.Add(blackjackUI.HitPanel);
            orderedPanels.Add(blackjackUI.StandPanel);
            if (showDouble && blackjackUI.DoublePanel != null)
                orderedPanels.Add(blackjackUI.DoublePanel);
            else if (blackjackUI.DoublePanel != null)
                blackjackUI.DoublePanel.SetActive(false);
            if (canSplit && blackjackUI.SplitPanel != null)
                orderedPanels.Add(blackjackUI.SplitPanel);
            else if (blackjackUI.SplitPanel != null)
                blackjackUI.SplitPanel.SetActive(false);
            if (showSurrender)
                orderedPanels.Add(blackjackUI.SurrenderPanel);
            else if (blackjackUI.SurrenderPanel != null)
                blackjackUI.SurrenderPanel.SetActive(false);

            // フェードインなし：グループを即アクティブ化してスタガースライドのみ実行
            blackjackUI.ActionButtonGroup.Alpha = 1f;
            blackjackUI.ActionButtonGroup.gameObject.SetActive(true);
            await TutorialAwait(ShowActionPanelsStaggered(orderedPanels));
        }

        bool busted = false;
        while (!m_BlackjackPlayerStood && !busted && !m_BlackjackSurrendered)
        {
            var tcs = new UniTaskCompletionSource<string>();

            // ボタン登録
            RegisterButtonAction(blackjackUI.HitPanel, EventTriggerType.PointerClick, async (data) =>
            {
                await TutorialAwait(UniTask.WaitUntil(() => !CameraManager.Instance.ModelUICameraCtrl.isClickAnimation));
                if (TutorialBlackjackAction("Hit")) tcs.TrySetResult("Hit");
            });
            RegisterButtonAction(blackjackUI.StandPanel, EventTriggerType.PointerClick, async (data) =>
            {
                await TutorialAwait(UniTask.WaitUntil(() => !CameraManager.Instance.ModelUICameraCtrl.isClickAnimation));
                if (TutorialBlackjackAction("Stand")) tcs.TrySetResult("Stand");
            });
            RegisterButtonTooltip(blackjackUI.HitPanel?.gameObject,    m_CasinoTextTable?.BlackjackHitTooltip);
            RegisterButtonTooltip(blackjackUI.StandPanel?.gameObject,   m_CasinoTextTable?.BlackjackStandTooltip);
            RegisterButtonTooltip(blackjackUI.DoublePanel?.gameObject,   m_CasinoTextTable?.BlackjackDoubleTooltip);
            if (blackjackUI.SplitPanel != null)
                RegisterButtonTooltip(blackjackUI.SplitPanel.gameObject, m_CasinoTextTable?.BlackjackSplitTooltip);
            if (blackjackUI.SurrenderPanel != null)
                RegisterButtonTooltip(blackjackUI.SurrenderPanel.gameObject, m_CasinoTextTable?.BlackjackSurrenderTooltip);

            // ダブルダウンは最初のターンのみ
            if (m_BlackjackPlayerCards.Count == 2 && m_CharaSO.StarChip >= m_BlackjackPlayerBet)
            {
                RegisterButtonAction(blackjackUI.DoublePanel, EventTriggerType.PointerClick, async (data) =>
                {
                    await TutorialAwait(UniTask.WaitUntil(() => !CameraManager.Instance.ModelUICameraCtrl.isClickAnimation));
                    if (TutorialBlackjackAction("Double")) tcs.TrySetResult("Double");
                });
            }

            // Splitは最初のターンで同じランクの2枚の時のみ
            bool canSplit = m_BlackjackPlayerCards.Count == 2 && !m_BlackjackSplitActive && m_CharaSO.StarChip >= m_BlackjackPlayerBet;
            if (canSplit && m_BlackjackPlayerCards.Count == 2)
            {
                var card1 = CardData.GetOrCreate(m_BlackjackPlayerCards[0]);
                var card2 = CardData.GetOrCreate(m_BlackjackPlayerCards[1]);
                canSplit = card1.rank == card2.rank;
            }

            if (canSplit && blackjackUI.SplitPanel != null)
            {
                RegisterButtonAction(blackjackUI.SplitPanel, EventTriggerType.PointerClick, async (data) =>
                {
                    await TutorialAwait(UniTask.WaitUntil(() => !CameraManager.Instance.ModelUICameraCtrl.isClickAnimation));
                    if (TutorialBlackjackAction("Split")) tcs.TrySetResult("Split");
                });
            }

            // Surrenderは最初のターンのみ
            if (m_BlackjackPlayerCards.Count == 2 && blackjackUI.SurrenderPanel != null)
            {
                RegisterButtonAction(blackjackUI.SurrenderPanel, EventTriggerType.PointerClick, async (data) =>
                {
                    await TutorialAwait(UniTask.WaitUntil(() => !CameraManager.Instance.ModelUICameraCtrl.isClickAnimation));
                    if (TutorialBlackjackAction("Surrender")) tcs.TrySetResult("Surrender");
                });
            }

            if (TutorialCards)
            {
                blackjackUI.HitPanel.SetActive(TutorialBlackjackAction("Hit"));
                blackjackUI.StandPanel.SetActive(TutorialBlackjackAction("Stand"));
                blackjackUI.DoublePanel?.SetActive(false);
                blackjackUI.SplitPanel?.SetActive(false);
                blackjackUI.SurrenderPanel?.SetActive(false);
            }
            string action = await TutorialAwait(tcs.Task);
            AudioManager.Instance.PlaySE(SeType.PlayCardBlackjackPlayerAction);

            ClearBettingAction(blackjackUI.HitPanel);
            ClearBettingAction(blackjackUI.StandPanel);
            ClearBettingAction(blackjackUI.DoublePanel);
            if (blackjackUI.SplitPanel != null) ClearBettingAction(blackjackUI.SplitPanel);
            if (blackjackUI.SurrenderPanel != null) ClearBettingAction(blackjackUI.SurrenderPanel);

            // Surrender以外のアクション実行時はSurrenderパネルをスライドアウトで非表示
            // Split選択時はSplitPanelも同時に非表示
            if (action != "Surrender" && blackjackUI.SurrenderPanel != null && blackjackUI.SurrenderPanel.activeSelf)
                _ = HideActionPanelAsync(blackjackUI.SurrenderPanel);
            if (action == "Split" && blackjackUI.SplitPanel != null && blackjackUI.SplitPanel.activeSelf)
                _ = HideActionPanelAsync(blackjackUI.SplitPanel);

            if (action == "Hit")
            {
                await TutorialAwait(DealCardToBlackjackHand(m_BlackjackPlayerCards, m_BlackjackPlayerCardParent, true, true));
                await TutorialAwait(UpdateBlackjackHandValueUI());

                int handValue = CalculateBlackjackHandValue(m_BlackjackPlayerCards);
                if (handValue > 21)
                {
                    busted = true;
                    Debug.Log("プレイヤー バースト!");
                }
            }
            else if (action == "Stand")
            {
                m_BlackjackPlayerStood = true;
                Debug.Log("プレイヤー スタンド");
            }
            else if (action == "Double")
            {
                // ベット額を倍にする
                m_CharaSO.StarChip -= m_BlackjackPlayerBet;
                m_BlackjackPlayerBet *= 2;

                // 所持チップ更新
                var sharedUI = CameraManager.Instance.ModelUICameraCtrl.Fixed;
                if (sharedUI.ChipsHeldPanel != null)
                    sharedUI.ChipsHeldPanel.TMP_1.text = m_CharaSO.StarChip.ToString();

                // 1枚だけ引いて自動的にスタンド
                await TutorialAwait(DealCardToBlackjackHand(m_BlackjackPlayerCards, m_BlackjackPlayerCardParent, true, true));
                await TutorialAwait(UpdateBlackjackHandValueUI());

                int handValue = CalculateBlackjackHandValue(m_BlackjackPlayerCards);
                if (handValue > 21)
                {
                    busted = true;
                    Debug.Log("プレイヤー ダブルダウン後 バースト!");
                }
                else
                {
                    m_BlackjackPlayerStood = true;
                    Debug.Log("プレイヤー ダブルダウン");
                }
            }
            else if (action == "Split")
            {
                // Split処理
                m_BlackjackSplitActive = true;
                m_BlackjackSplitBet = m_BlackjackPlayerBet;
                m_CharaSO.StarChip -= m_BlackjackSplitBet;

                // 2枚目のカードを第2ハンドに移動
                var secondCard = m_BlackjackPlayerCards[1];
                m_BlackjackPlayerCards.RemoveAt(1);
                m_BlackjackSplitCards.Add(secondCard);

                // カード親の変更（Inspector設定があれば）
                if (m_FirstHandCardParent != null)
                {
                    foreach (var card in m_BlackjackPlayerCards)
                        card.transform.SetParent(m_FirstHandCardParent, true);
                }

                if (m_SecondHandCardParent != null)
                {
                    foreach (var card in m_BlackjackSplitCards)
                        card.transform.SetParent(m_SecondHandCardParent, true);
                }

                // 各ハンドに1枚ずつ配る
                UniTask[] tasks = new UniTask[2];
                tasks[0] = DealCardToBlackjackHand(m_BlackjackPlayerCards, m_FirstHandCardParent, true, true);
                tasks[1] = DealCardToBlackjackHand(m_BlackjackSplitCards, m_SecondHandCardParent, true, true);
                await TutorialAwait(UniTask.WhenAll(tasks[0], tasks[1], SecondHandCardDialogueDirection()));

                await TutorialAwait(UpdateBlackjackHandValueUI());

                // 所持チップ更新
                var sharedUI = CameraManager.Instance.ModelUICameraCtrl.Fixed;
                if (sharedUI.ChipsHeldPanel != null)
                    sharedUI.ChipsHeldPanel.TMP_1.text = m_CharaSO.StarChip.ToString();

                Debug.Log("プレイヤー スプリット実行");

                // 第1ハンドをプレイ（第2手札ダイアログを暗化）
                m_BlackjackActiveHand = 0;
                SetBlackjackGroupDim(m_SecondCardBackGroundGroup, true);
                SetSideInfoDim(m_PlayerSecondSideInfo, true);
                SetBlackjackGroupDim(m_CardBackGroundGroup, false);
                SetSideInfoDim(m_PlayerSideInfo, false);
                bool firstHandBusted = await TutorialAwait(PlaySplitHand(blackjackUI, m_BlackjackPlayerCards, m_BlackjackPlayerCardParent));

                // 第2ハンドをプレイ（第1手札ダイアログを暗化）
                m_BlackjackActiveHand = 1;
                SetBlackjackGroupDim(m_CardBackGroundGroup, true);
                SetSideInfoDim(m_PlayerSideInfo, true);
                SetBlackjackGroupDim(m_SecondCardBackGroundGroup, false);
                SetSideInfoDim(m_PlayerSecondSideInfo, false);
                bool secondHandBusted = await TutorialAwait(PlaySplitHand(blackjackUI, m_BlackjackSplitCards, m_SecondHandCardParent));

                // スプリット完了後もプレイヤー側は暗化維持（RunDealerActionPhase で処理）

                // 両方バーストしたら終了
                if (firstHandBusted && secondHandBusted)
                    busted = true;

                m_BlackjackPlayerStood = true;
            }
            else if (action == "Surrender")
            {
                // Surrender処理：ベットの半額を返却
                int returnAmount = m_BlackjackPlayerBet / 2;
                m_CharaSO.StarChip += returnAmount;

                // 所持チップ更新
                var sharedUI = CameraManager.Instance.ModelUICameraCtrl.Fixed;
                if (sharedUI.ChipsHeldPanel != null)
                    sharedUI.ChipsHeldPanel.TMP_1.text = m_CharaSO.StarChip.ToString();

                m_BlackjackSurrendered = true;
                m_BlackjackPlayerStood = true;
                Debug.Log($"プレイヤー サレンダー - {returnAmount}チップ返却");
            }
        }

        // アクションボタン非表示
        /*
        if (blackjackUI.ActionButtonParent != null)
        {
            Sequence fadeOutSeq = DOTween.Sequence();
            fadeOutSeq.Join(AllMaterialDOFadeSequence(blackjackUI.HitPanel.MeshR.materials, 0.0f));
            fadeOutSeq.Join(AllMaterialDOFadeSequence(blackjackUI.StandPanel.MeshR.materials, 0.0f));
            fadeOutSeq.Join(AllMaterialDOFadeSequence(blackjackUI.DoublePanel.MeshR.materials, 0.0f));

            if (blackjackUI.SplitPanel != null)
                fadeOutSeq.Join(AllMaterialDOFadeSequence(blackjackUI.SplitPanel.MeshR.materials, 0.0f));
            if (blackjackUI.SurrenderPanel != null)
                fadeOutSeq.Join(AllMaterialDOFadeSequence(blackjackUI.SurrenderPanel.MeshR.materials, 0.0f));

            fadeOutSeq.Join(blackjackUI.HitPanel.TMP.DOFade(0.0f, 0.2f));
            fadeOutSeq.Join(blackjackUI.StandPanel.TMP.DOFade(0.0f, 0.2f));
            fadeOutSeq.Join(blackjackUI.DoublePanel.TMP.DOFade(0.0f, 0.2f));

            if (blackjackUI.SplitPanel != null)
                fadeOutSeq.Join(blackjackUI.SplitPanel.TMP.DOFade(0.0f, 0.2f));
            if (blackjackUI.SurrenderPanel != null)
                fadeOutSeq.Join(blackjackUI.SurrenderPanel.TMP.DOFade(0.0f, 0.2f));

            await fadeOutSeq.AsyncWaitForCompletion().AsUniTask();
            blackjackUI.ActionButtonParent.gameObject.SetActive(false);
        }
        */
        await TutorialAwait(CameraManager.Instance.ModelUICameraCtrl.HideGroup(blackjackUI.ActionButtonGroup));

        return busted;
    }

    /// <summary>
    /// スプリット後の1つのハンドをプレイ（HitとStandのみ）
    /// </summary>
    async UniTask<bool> PlaySplitHand(ModelUICameraCtrl.PlayCardUI.Blackjack blackjackUI, List<GameObject> handCards, Transform cardParent)
    {
        Debug.Log($"スプリットハンド {m_BlackjackActiveHand + 1} をプレイ中");

        bool stood = false;
        bool busted = false;

        while (!stood && !busted)
        {
            var tcs = new UniTaskCompletionSource<string>();

            // HitとStandのみ登録
            RegisterButtonAction(blackjackUI.HitPanel, EventTriggerType.PointerClick, async (data) =>
            {
                await TutorialAwait(UniTask.WaitUntil(() => !CameraManager.Instance.ModelUICameraCtrl.isClickAnimation));
                tcs.TrySetResult("Hit");
            });
            RegisterButtonAction(blackjackUI.StandPanel, EventTriggerType.PointerClick, async (data) =>
            {
                await TutorialAwait(UniTask.WaitUntil(() => !CameraManager.Instance.ModelUICameraCtrl.isClickAnimation));
                tcs.TrySetResult("Stand");
            });

            string action = await TutorialAwait(tcs.Task);

            ClearBettingAction(blackjackUI.HitPanel);
            ClearBettingAction(blackjackUI.StandPanel);

            if (action == "Hit")
            {
                await TutorialAwait(DealCardToBlackjackHand(handCards, cardParent, true, true));
                await TutorialAwait(UpdateBlackjackHandValueUI());

                int handValue = CalculateBlackjackHandValue(handCards);
                if (handValue > 21)
                {
                    busted = true;
                    Debug.Log($"スプリットハンド {m_BlackjackActiveHand + 1} バースト!");
                }
            }
            else if (action == "Stand")
            {
                stood = true;
                Debug.Log($"スプリットハンド {m_BlackjackActiveHand + 1} スタンド");
            }
        }

        return busted;
    }

    /// <summary>
    /// ディーラーアクションフェーズ - 17以上になるまでヒット
    /// </summary>
    async UniTask RunDealerActionPhase()
    {
        // バンカー背景と side-info を復元し、プレイヤー背景を暗化（ディーラーターン中）
        SetBlackjackGroupDim(m_BankerBackGroundGroup, false);
        SetSideInfoDim(m_BankerSideInfo, false);
        SetBlackjackGroupDim(m_CardBackGroundGroup, true);
        SetSideInfoDim(m_PlayerSideInfo, true);
        if (m_BlackjackSplitActive)
        {
            SetBlackjackGroupDim(m_SecondCardBackGroundGroup, true);
            SetSideInfoDim(m_PlayerSecondSideInfo, true);
        }

        // ホールカードを公開
        await TutorialAwait(RevealDealerHoleCard());
        await TutorialAwait(UniTask.Delay(500));

        // ディーラーは17以上になるまでヒット
        while (true)
        {
            int dealerValue = CalculateBlackjackHandValue(m_BlackjackDealerCards);

            if (dealerValue >= 17)
            {
                Debug.Log($"ディーラー スタンド (価値: {dealerValue})");
                break;
            }

            Debug.Log("ディーラー ヒット");
            await TutorialAwait(DealCardToBlackjackHand(m_BlackjackDealerCards, m_BlackjackDealerCardParent, true));
            await TutorialAwait(UpdateBlackjackHandValueUI());
            await TutorialAwait(UniTask.Delay(800));

            dealerValue = CalculateBlackjackHandValue(m_BlackjackDealerCards);
            if (dealerValue > 21)
            {
                Debug.Log("ディーラー バースト!");
                break;
            }
        }

        // 暗化を全解除（結果表示フェーズへ）
        SetBlackjackGroupDim(m_BankerBackGroundGroup, false);
        SetSideInfoDim(m_BankerSideInfo, false);
        SetBlackjackGroupDim(m_CardBackGroundGroup, false);
        SetSideInfoDim(m_PlayerSideInfo, false);
        SetBlackjackGroupDim(m_SecondCardBackGroundGroup, false);
        SetSideInfoDim(m_PlayerSecondSideInfo, false);
    }

    /// <summary>
    /// ディーラーのホールカード（2枚目）を公開
    /// </summary>
    async UniTask RevealDealerHoleCard()
    {
        if (m_BlackjackDealerHoleCardRevealed) return;
        if (m_BlackjackDealerCards.Count < 2) return;

        AudioManager.Instance.PlaySE(SeType.PlayCardBlackjackHoleCardReveal);
        GameObject holeCard = m_BlackjackDealerCards[1];
        // ローカル回転でアニメーション（親の回転に影響されない）
        await TutorialAwait(holeCard.transform.DOLocalRotate(m_BlackjackCardFaceUpRotation, m_BlackjackCardFlipDuration).AsyncWaitForCompletion().AsUniTask());
        m_BlackjackDealerHoleCardRevealed = true;

        await TutorialAwait(UpdateBlackjackHandValueUI());
    }

    /// <summary>
    /// ハンドの価値をUIに表示
    /// </summary>
    async UniTask UpdateBlackjackHandValueUI()
    {
        var ui = CameraManager.Instance.ModelUICameraCtrl.PlayCard;
        var blackjackUI = ui.BlackjackGroup;

        int playerValue = CalculateBlackjackHandValue(m_BlackjackPlayerCards);

        /*
        if (blackjackUI.PlayerHandValuePanel != null && blackjackUI.PlayerHandValuePanel.TMP != null)
        {
            blackjackUI.PlayerHandValuePanel.TMP.text = playerValue.ToString();

            // 初回表示時のフェードイン
            if (!blackjackUI.PlayerHandValuePanel.MeshR.gameObject.activeSelf)
            {
                AllMaterialSetTransparent(blackjackUI.PlayerHandValuePanel.MeshR.materials, 0.0f);
                blackjackUI.PlayerHandValuePanel.TMP.color = new Color(blackjackUI.PlayerHandValuePanel.TMP.color.r, blackjackUI.PlayerHandValuePanel.TMP.color.g, blackjackUI.PlayerHandValuePanel.TMP.color.b, 0.0f);
                blackjackUI.PlayerHandValuePanel.MeshR.gameObject.SetActive(true);

                Sequence fadeInSeq = DOTween.Sequence();
                fadeInSeq.Join(AllMaterialDOFadeSequence(blackjackUI.PlayerHandValuePanel.MeshR.materials, new float[] { 1.0f, 0.97f, 1.0f, 0.97f }));
                fadeInSeq.Join(blackjackUI.PlayerHandValuePanel.TMP.DOFade(1.0f, 0.2f));
                await fadeInSeq.AsyncWaitForCompletion().AsUniTask();
            }
        }
        */
        blackjackUI.PlayerHandValuePanel.TMP.text = playerValue.ToString();
        if (!blackjackUI.PlayerHandValuePanel.MeshR.gameObject.activeSelf)
            await CameraManager.Instance.ModelUICameraCtrl.ShowGroup(blackjackUI.PlayerHandValueGroup);

        // スプリットハンドの第2ハンド表示
        if (m_BlackjackSplitActive && m_BlackjackSplitCards.Count > 0)
        {
            int splitValue = CalculateBlackjackHandValue(m_BlackjackSplitCards);

            if (blackjackUI.SecondHandValuePanel != null && blackjackUI.SecondHandValuePanel.TMP != null)
            {
                blackjackUI.SecondHandValuePanel.TMP.text = splitValue.ToString();

                // 初回表示時のフェードイン
                if (!blackjackUI.SecondHandValueGroup.gameObject.activeSelf)
                {
                    await CameraManager.Instance.ModelUICameraCtrl.ShowGroup(blackjackUI.SecondHandValueGroup);
                    /*
                    AllMaterialSetTransparent(blackjackUI.SecondHandValuePanel.MeshR.materials, 0.0f);
                    blackjackUI.SecondHandValuePanel.TMP.color = new Color(blackjackUI.SecondHandValuePanel.TMP.color.r, blackjackUI.SecondHandValuePanel.TMP.color.g, blackjackUI.SecondHandValuePanel.TMP.color.b, 0.0f);
                    blackjackUI.SecondHandValuePanel.MeshR.gameObject.SetActive(true);

                    Sequence fadeInSeq = DOTween.Sequence();
                    fadeInSeq.Join(AllMaterialDOFadeSequence(blackjackUI.SecondHandValuePanel.MeshR.materials, new float[] { 1.0f, 0.97f, 1.0f, 0.97f }));
                    fadeInSeq.Join(blackjackUI.SecondHandValuePanel.TMP.DOFade(1.0f, 0.2f));
                    await fadeInSeq.AsyncWaitForCompletion().AsUniTask();
                    */
                }
            }
        }
        
        if (m_BlackjackSplitActive)
        {
            int splitValue = CalculateBlackjackHandValue(m_BlackjackSplitCards);
            blackjackUI.SecondHandValuePanel.TMP.text = splitValue.ToString();
            if (!blackjackUI.SecondHandValuePanel.MeshR.gameObject.activeSelf)
                await CameraManager.Instance.ModelUICameraCtrl.ShowGroup(blackjackUI.DealerHandValueGroup);
        }

        // ディーラーの手札価値（ホールカードが公開されている場合のみ）
        if (m_BlackjackDealerHoleCardRevealed)
        {
            int dealerValue = CalculateBlackjackHandValue(m_BlackjackDealerCards);

            if (blackjackUI.DealerHandValuePanel != null && blackjackUI.DealerHandValuePanel.TMP != null)
            {
                blackjackUI.DealerHandValuePanel.TMP.text = dealerValue.ToString();

                // 初回表示時のフェードイン
                if (!blackjackUI.DealerHandValuePanel.MeshR.gameObject.activeSelf)
                {
                    await CameraManager.Instance.ModelUICameraCtrl.ShowGroup(blackjackUI.DealerHandValueGroup);
                    /*
                    AllMaterialSetTransparent(blackjackUI.DealerHandValuePanel.MeshR.materials, 0.0f);
                    blackjackUI.DealerHandValuePanel.TMP.color = new Color(blackjackUI.DealerHandValuePanel.TMP.color.r, blackjackUI.DealerHandValuePanel.TMP.color.g, blackjackUI.DealerHandValuePanel.TMP.color.b, 0.0f);
                    blackjackUI.DealerHandValuePanel.MeshR.gameObject.SetActive(true);

                    Sequence fadeInSeq = DOTween.Sequence();
                    fadeInSeq.Join(AllMaterialDOFadeSequence(blackjackUI.DealerHandValuePanel.MeshR.materials, new float[] { 1.0f, 0.97f, 1.0f, 0.97f }));
                    fadeInSeq.Join(blackjackUI.DealerHandValuePanel.TMP.DOFade(1.0f, 0.2f));
                    await fadeInSeq.AsyncWaitForCompletion().AsUniTask();
                    */
                }
            }
        }
        else
        {
            // ホールカードが非公開の場合、アップカードのみの価値を表示
            if (m_BlackjackDealerCards.Count > 0)
            {
                int dealerUpValue = CalculateBlackjackHandValue(new List<GameObject> { m_BlackjackDealerCards[0] });

                if (blackjackUI.DealerHandValuePanel != null && blackjackUI.DealerHandValuePanel.TMP != null)
                {
                    blackjackUI.DealerHandValuePanel.TMP.text = dealerUpValue.ToString() + "+?";

                    // 初回表示時のフェードイン
                    if (!blackjackUI.DealerHandValuePanel.MeshR.gameObject.activeSelf)
                    {
                        await CameraManager.Instance.ModelUICameraCtrl.ShowGroup(blackjackUI.DealerHandValueGroup);
                        /*
                        AllMaterialSetTransparent(blackjackUI.DealerHandValuePanel.MeshR.materials, 0.0f);
                        blackjackUI.DealerHandValuePanel.TMP.color = new Color(blackjackUI.DealerHandValuePanel.TMP.color.r, blackjackUI.DealerHandValuePanel.TMP.color.g, blackjackUI.DealerHandValuePanel.TMP.color.b, 0.0f);
                        blackjackUI.DealerHandValuePanel.MeshR.gameObject.SetActive(true);

                        Sequence fadeInSeq = DOTween.Sequence();
                        fadeInSeq.Join(AllMaterialDOFadeSequence(blackjackUI.DealerHandValuePanel.MeshR.materials, new float[] { 1.0f, 0.97f, 1.0f, 0.97f }));
                        fadeInSeq.Join(blackjackUI.DealerHandValuePanel.TMP.DOFade(1.0f, 0.2f));
                        await fadeInSeq.AsyncWaitForCompletion().AsUniTask();
                        */
                    }
                }
            }
        }

        // side-info テキストを更新
        await UpdateBlackjackSideInfoText();
    }

    /// <summary>
    /// ブラックジャックの side-info TMP テキストを現在の手札に合わせて更新します。
    /// Player: "Player\n{合計値}" / Dealer: "Dealer\n? + {アップカード値}" or "Dealer\n{合計値}"
    /// 数値部分は前回値から新しい値へ 0.1 秒カウントアップアニメーションします。
    /// </summary>
    async UniTask UpdateBlackjackSideInfoText()
    {
        const float ANIM_DURATION = 0.1f;
        var tasks = new List<UniTask>();

        // プレイヤー第1ハンド
        if (m_PlayerSideInfo != null && m_BlackjackPlayerCards != null && m_BlackjackPlayerCards.Count > 0)
        {
            int newVal = CalculateBlackjackHandValue(m_BlackjackPlayerCards);
            int fromVal = m_SideInfoPrevPlayerValue;
            m_SideInfoPrevPlayerValue = newVal;
            var tmp = m_PlayerSideInfo;
            if (fromVal != newVal)
            {
                float f = fromVal;
                tasks.Add(DOTween.To(() => f, x => { f = x; tmp.text = $"Player\n{Mathf.RoundToInt(x)}"; }, newVal, ANIM_DURATION)
                    .AsyncWaitForCompletion().AsUniTask());
            }
            else
            {
                tmp.text = $"Player\n{newVal}";
            }
        }

        // プレイヤー第2ハンド（スプリット）
        if (m_PlayerSecondSideInfo != null && m_BlackjackSplitActive && m_BlackjackSplitCards != null && m_BlackjackSplitCards.Count > 0)
        {
            int newVal = CalculateBlackjackHandValue(m_BlackjackSplitCards);
            int fromVal = m_SideInfoPrevSecondPlayerValue;
            m_SideInfoPrevSecondPlayerValue = newVal;
            var tmp = m_PlayerSecondSideInfo;
            if (fromVal != newVal)
            {
                float f = fromVal;
                tasks.Add(DOTween.To(() => f, x => { f = x; tmp.text = $"Player\n{Mathf.RoundToInt(x)}"; }, newVal, ANIM_DURATION)
                    .AsyncWaitForCompletion().AsUniTask());
            }
            else
            {
                tmp.text = $"Player\n{newVal}";
            }
        }

        // ディーラー
        if (m_BankerSideInfo != null && m_BlackjackDealerCards != null && m_BlackjackDealerCards.Count > 0)
        {
            if (m_BlackjackDealerHoleCardRevealed)
            {
                int newVal = CalculateBlackjackHandValue(m_BlackjackDealerCards);
                int fromVal = m_SideInfoPrevDealerValue;
                m_SideInfoPrevDealerValue = newVal;
                var tmp = m_BankerSideInfo;
                if (fromVal != newVal)
                {
                    float f = fromVal;
                    tasks.Add(DOTween.To(() => f, x => { f = x; tmp.text = $"Dealer\n{Mathf.RoundToInt(x)}"; }, newVal, ANIM_DURATION)
                        .AsyncWaitForCompletion().AsUniTask());
                }
                else
                {
                    tmp.text = $"Dealer\n{newVal}";
                }
            }
            else
            {
                // ホールカード非公開：アップカード（1枚目）の値はアニメーションなしで即表示
                int upValue = CalculateBlackjackHandValue(new List<GameObject> { m_BlackjackDealerCards[0] });
                m_BankerSideInfo.text = $"Dealer\n? + {upValue}";
                // 前回値はアップカード値で初期化（次回公開時のカウントアップ基点）
                m_SideInfoPrevDealerValue = upValue;
            }
        }

        if (tasks.Count > 0)
            await UniTask.WhenAll(tasks);
    }

    /// <summary>
    /// ブラックジャックのハンド価値を計算（Aは1または11として最適値）
    /// </summary>
    int CalculateBlackjackHandValue(List<GameObject> cards)
    {
        int value = 0;
        int aceCount = 0;

        foreach (var cardObj in cards)
        {
            var card = CardData.GetOrCreate(cardObj);
            int rank = (int)card.rank;

            if (rank == 1) // A
            {
                aceCount++;
                value += 11;
            }
            else if (rank >= 11 && rank <= 13) // J, Q, K
            {
                value += 10;
            }
            else
            {
                value += rank;
            }
        }

        // Aを1として扱う方が有利な場合は調整
        while (value > 21 && aceCount > 0)
        {
            value -= 10; // Aを11から1に変更
            aceCount--;
        }

        return value;
    }

    /// <summary>
    /// ブラックジャック（最初の2枚で21）かどうか
    /// </summary>
    bool IsBlackjack(List<GameObject> cards)
    {
        if (cards.Count != 2) return false;
        return CalculateBlackjackHandValue(cards) == 21;
    }

    /// <summary>
    /// 勝敗判定 - 1: プレイヤー勝利, -1: ディーラー勝利, 0: プッシュ
    /// </summary>
    int DetermineBlackjackWinner()
    {
        int playerValue = CalculateBlackjackHandValue(m_BlackjackPlayerCards);
        int dealerValue = CalculateBlackjackHandValue(m_BlackjackDealerCards);

        if (playerValue > 21)
            return -1; // プレイヤーバースト
        if (dealerValue > 21)
            return 1; // ディーラーバースト

        if (playerValue > dealerValue)
            return 1; // プレイヤー勝利
        else if (playerValue < dealerValue)
            return -1; // ディーラー勝利
        else
            return 0; // プッシュ
    }

    /// <summary>
    /// 配当計算
    /// </summary>
    int CalculateBlackjackPayout(int result)
    {
        if (result == 1)
            return m_BlackjackPlayerBet * 2; // 1:1 + 元本
        else if (result == 0)
            return m_BlackjackPlayerBet; // プッシュ - 元本返却
        else
            return 0; // 負け
    }

    /// <summary>
    /// 結果表示
    /// </summary>
    /// <param name="outcome">
    /// リザルト演出に使う勝敗。payout はグロス（負け=0、プッシュ=ベット額）で符号から勝敗を判別できないため、
    /// 呼び出し元が既存の勝敗判定をそのまま渡すこと。
    /// </param>
    async UniTask ShowBlackjackResult(
        string resultText,
        int payout,
        SpaceCasino.Casino.Result.CasinoResultOutcome outcome)
    {
        m_BlackjackResultOutcome = outcome;
        var ui = CameraManager.Instance.ModelUICameraCtrl.PlayCard;
        var showDownUi = ui.ShowDown;
        var sharedUI = ui.SharedUI;

        m_CharaSO.StarChip += payout;
        SpaceCasino.UI.TutorialCasino.Settled(this, payout > m_BlackjackPlayerBet);

        // ShowDownUIを表示
        if (showDownUi.ShowDownGroup != null)
        {
            //showDownUi.ShowDownGroup.gameObject.SetActive(true);
            //showDownUi.isWinTMP.color = new Color(showDownUi.isWinTMP.color.r, showDownUi.isWinTMP.color.g, showDownUi.isWinTMP.color.b, 0.0f);

            showDownUi.UpTo2People.SetUpTo2PeopleWinnerText(resultText);
            showDownUi.isWinTMP.text = payout > 0 ? $"+{payout} Chips" : payout == 0 && m_BlackjackSurrendered == false ? "Push" : "-";
            if (payout > 0)
                AudioManager.Instance.PlaySE(SeType.PlayCardBlackjackResultWin);
            else if (payout < 0)
                AudioManager.Instance.PlaySE(SeType.PlayCardBlackjackResultLose);
            ApplyShowDownFont(showDownUi);
        }

        // 所持チップ更新
        await TutorialAwait(CameraManager.Instance.ModelUICameraCtrl.SetCurrentChipsHeldValue());

        //await UniTask.Delay(2000);
    }

    /// <summary>
    /// ブラックジャック終了処理
    /// </summary>
    async UniTask EndBlackjack(ModelUICameraCtrl.PlayCardUI ui)
    {
        //m_BlackjackFlow = BlackjackFlow.None;

        var sharedUI = ui.SharedUI;

        // 次ゲーム・終了ボタン表示（バンカー背景は EndButton 側でフェードアウト）
        if (sharedUI.EndNextParent != null)
            sharedUI.EndNextParent.gameObject.SetActive(true);

        bool canPlayNext = m_CharaSO != null && m_CharaSO.StarChip > 0;

        /*
        if (sharedUI.NextGamePanel != null)
        {
            AllMaterialSetTransparent(sharedUI.NextGamePanel.MeshR.materials, 0.0f);
            sharedUI.NextGamePanel.TMP.color = new Color(sharedUI.NextGamePanel.TMP.color.r, sharedUI.NextGamePanel.TMP.color.g, sharedUI.NextGamePanel.TMP.color.b, 0.0f);
            sharedUI.NextGamePanel.MeshR.gameObject.SetActive(true);
        }
        if (sharedUI.EndGamePanel != null)
        {
            AllMaterialSetTransparent(sharedUI.EndGamePanel.MeshR.materials, 0.0f);
            sharedUI.EndGamePanel.TMP.color = new Color(sharedUI.EndGamePanel.TMP.color.r, sharedUI.EndGamePanel.TMP.color.g, sharedUI.EndGamePanel.TMP.color.b, 0.0f);
            sharedUI.EndGamePanel.MeshR.gameObject.SetActive(true);
        }
        */

        /*
        var fadeInTasks = new List<UniTask>();
        if (sharedUI.NextGamePanel != null)
        {
            float targetAlpha = canPlayNext ? 1.0f : 0.3f;
            fadeInTasks.Add(AllMaterialDOFade(sharedUI.NextGamePanel.MeshR.materials, targetAlpha));
            fadeInTasks.Add(sharedUI.NextGamePanel.TMP.DOFade(targetAlpha, 0.2f).AsyncWaitForCompletion().AsUniTask());
        }
        if (sharedUI.EndGamePanel != null)
        {
            fadeInTasks.Add(AllMaterialDOFade(sharedUI.EndGamePanel.MeshR.materials, 1.0f));
            fadeInTasks.Add(sharedUI.EndGamePanel.TMP.DOFade(1.0f, 0.2f).AsyncWaitForCompletion().AsUniTask());
        }
        if (fadeInTasks.Count > 0)
        {
            //await UniTask.WhenAll(fadeInTasks);
        }
        */
        if (!canPlayNext)
        {
            Debug.LogWarning("チップが0のため次ゲームはプレイできません。");

            ui.SharedUI.NextGamePanel.gameObject.SetActive(false);
            //sharedUi.EndNextParent.gameObject.SetActive(true);

            var endTrans = ui.SharedUI.EndGamePanel.transform;
            endTrans.localPosition =
                new Vector2(0.0f, endTrans.localPosition.y);
            await CameraManager.Instance.ModelUICameraCtrl.ShowGroup(ui.SharedUI.EndNextParent);

            return;
        }

        await CameraManager.Instance.ModelUICameraCtrl.ShowGroup(sharedUI.EndNextParent);

        Debug.Log("ブラックジャック終了");
    }

    /// <summary>
    /// Casino_CameraMoveCtrl の parent=Yaw / child(MainCamera)=Pitch 分離構造に対応したカメラ回転tween。
    /// 分解処理は Casino_CameraMoveCtrl 側（基準フレーム対応済み）へ委譲する。
    /// </summary>
    async UniTask TweenCameraToWorldRotation(Quaternion worldRotation, float duration)
    {
        await CameraManager.Instance.Casino_MainCameraCtrl.TweenToRotation(worldRotation, duration);
    }

    /// <summary>
    /// 保存済みのYaw/Pitchへ直接アニメーションする。
    /// EndButton のカメラ復帰など、保存値が明確な場合に使う（基準フレーム相対）。
    /// </summary>
    async UniTask TweenCameraToYawPitch(float yaw, float pitch, float duration)
    {
        await CameraManager.Instance.Casino_MainCameraCtrl.TweenToYawPitch(yaw, pitch, duration);
    }

    #endregion

#if UNITY_EDITOR || SPACECASINO_DEBUG
    #region Debug Card Application

    /// <summary>
    /// ポーカー用：シャッフル後に指定カードを各スロットの配布位置へ移動します。
    /// 配布順は スロット0カード1, スロット0カード2, スロット1カード1, ... の順です。
    /// </summary>
    void ApplyDebugPokerCards()
    {
        if (CasinoDebugDealSettings.PokerHands == null) return;

        int slotCount = m_PlayerSlots.Count;
        for (int i = 0; i < slotCount && i < CasinoDebugDealSettings.PokerHands.Count; i++)
        {
            var entry = CasinoDebugDealSettings.PokerHands[i];
            if (!entry.enabled) continue;

            int pos1 = i * 2;
            int pos2 = i * 2 + 1;

            if (entry.card1.enabled)
            {
                int found = FindDebugCardIndex(m_SpawnCards, entry.card1.suit, entry.card1.rank);
                if (found >= 0)
                    CasinoDebugDealSettings.SwapCards(m_SpawnCards, pos1, found);
                else
                    Debug.LogWarning($"[DebugCard] ポーカー スロット{i} カード1: {entry.card1.suit}/{entry.card1.rank} が見つかりません");
            }

            if (entry.card2.enabled)
            {
                int found = FindDebugCardIndex(m_SpawnCards, entry.card2.suit, entry.card2.rank);
                if (found >= 0)
                    CasinoDebugDealSettings.SwapCards(m_SpawnCards, pos2, found);
                else
                    Debug.LogWarning($"[DebugCard] ポーカー スロット{i} カード2: {entry.card2.suit}/{entry.card2.rank} が見つかりません");
            }
        }

        CasinoDebugDealSettings.PokerHands.ForEach(h => { h.enabled = false; h.card1.enabled = false; h.card2.enabled = false; });
    }

    void ApplyDebugBaccaratCards()
    {
        var entries = new[]
        {
            (CasinoDebugDealSettings.BaccaratPlayer1,   0),
            (CasinoDebugDealSettings.BaccaratBanker1,   1),
            (CasinoDebugDealSettings.BaccaratPlayer2,   2),
            (CasinoDebugDealSettings.BaccaratBanker2,   3),
            (CasinoDebugDealSettings.BaccaratPlayer3rd, 4),
            (CasinoDebugDealSettings.BaccaratBanker3rd, 5),
        };

        foreach (var (entry, pos) in entries)
        {
            if (!entry.enabled) continue;
            int found = FindDebugCardIndex(m_SpawnCards, entry.suit, entry.rank);
            if (found >= 0)
                CasinoDebugDealSettings.SwapCards(m_SpawnCards, pos, found);
            else
                Debug.LogWarning($"[DebugCard] バカラ [{pos}]: {entry.suit}/{entry.rank} が見つかりません");
        }

        CasinoDebugDealSettings.BaccaratPlayer1.enabled   = false;
        CasinoDebugDealSettings.BaccaratBanker1.enabled   = false;
        CasinoDebugDealSettings.BaccaratPlayer2.enabled   = false;
        CasinoDebugDealSettings.BaccaratBanker2.enabled   = false;
        CasinoDebugDealSettings.BaccaratPlayer3rd.enabled = false;
        CasinoDebugDealSettings.BaccaratBanker3rd.enabled = false;
    }

    void ApplyDebugBlackjackInitialCards()
    {
        // Player1 → Dealer1 → Player2 → Dealer2 の順でデッキ先頭にスワップ
        var entries = new[]
        {
            CasinoDebugDealSettings.BlackjackInitPlayer1,
            CasinoDebugDealSettings.BlackjackInitDealer1,
            CasinoDebugDealSettings.BlackjackInitPlayer2,
            CasinoDebugDealSettings.BlackjackInitDealer2,
        };
        string[] labels = { "初期 Player1枚目", "初期 Dealer1枚目", "初期 Player2枚目", "初期 Dealer2枚目" };

        // 使用済みスロットを除外しながら順番に配置
        int nextSlot = 0;
        for (int ei = 0; ei < entries.Length; ei++)
        {
            var entry = entries[ei];
            if (!entry.enabled) { nextSlot++; continue; }

            // nextSlot: 現時点で未使用の先頭インデックスを探す
            while (nextSlot < m_SpawnCards.Length && m_SpawnCards[nextSlot].activeSelf) nextSlot++;
            if (nextSlot >= m_SpawnCards.Length) break;

            int found = FindDebugCardIndex(m_SpawnCards, entry.suit, entry.rank);
            if (found >= 0)
                CasinoDebugDealSettings.SwapCards(m_SpawnCards, nextSlot, found);
            else
                Debug.LogWarning($"[DebugCard] ブラックジャック {labels[ei]}: {entry.suit}/{entry.rank} が見つかりません");

            entry.enabled = false;
            nextSlot++;
        }
    }

    void ApplyDebugBlackjackNextHit()
    {
        var entry = CasinoDebugDealSettings.BlackjackNextHit;
        if (!entry.enabled) return;

        int nextSlot = -1;
        for (int i = 0; i < m_SpawnCards.Length; i++)
        {
            if (!m_SpawnCards[i].activeSelf) { nextSlot = i; break; }
        }
        if (nextSlot < 0) return;

        int found = FindDebugCardIndex(m_SpawnCards, entry.suit, entry.rank);
        if (found >= 0)
            CasinoDebugDealSettings.SwapCards(m_SpawnCards, nextSlot, found);
        else
            Debug.LogWarning($"[DebugCard] ブラックジャック 次ヒット: {entry.suit}/{entry.rank} が見つかりません");

        entry.enabled = false;
    }

    static int FindDebugCardIndex(GameObject[] spawnCards, CasinoDebugSuit debugSuit, CasinoDebugRank debugRank)
    {
        var suit = (Suit)(int)debugSuit;
        var rank = (Rank)(int)debugRank;
        for (int i = 0; i < spawnCards.Length; i++)
        {
            if (spawnCards[i] == null) continue;
            var data = CardData.GetOrCreate(spawnCards[i]);
            if (data.suit == suit && data.rank == rank) return i;
        }
        return -1;
    }

    #endregion
#endif
}

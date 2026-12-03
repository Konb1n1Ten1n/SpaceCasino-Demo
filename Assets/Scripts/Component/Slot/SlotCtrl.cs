using System;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using Random = UnityEngine.Random;

public partial class SlotCtrl : MonoBehaviour, ICasinoInteractable
{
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

    [SerializeField] Transform m_DefaultCameraPosTrans;
    [SerializeField] Collider m_FirstInteractionCollider;
    [SerializeField] Transform[] m_ReelParents;

#if UNITY_EDITOR || SPACECASINO_DEBUG
    /// <summary>デバッグツール用: リール数（デバッグパネルが実行時にリール数へ合わせるために参照）</summary>
    public int DebugReelCount => m_ReelParents != null ? m_ReelParents.Length : 0;

    /// <summary>デバッグツール用: 指定リールのアイコン数（子オブジェクト数）を返す</summary>
    public int DebugGetReelIconCount(int reelIndex)
    {
        if (m_ReelParents == null || reelIndex < 0 || reelIndex >= m_ReelParents.Length || m_ReelParents[reelIndex] == null)
            return 0;
        return m_ReelParents[reelIndex].childCount;
    }
#endif

    [Header("Arc Layout Settings")]
    [SerializeField] float m_Radius = 5f;
    [SerializeField] float m_ArcAngle = 180f;
    [SerializeField] float m_Spacing = 15f;

    [Header("Rotation Settings")]
    [SerializeField] float m_RotationSpeed = 30f;
    [SerializeField] float m_DecelerationDuration = 2f;
    [SerializeField] bool m_IsSpinning = false;

    [Header("Stop Settings")]
    [SerializeField] float m_StopDelay = 0.3f;
    [SerializeField] float m_TargetStopAngle = 0f;

    [Header("Button")]
    [SerializeField] MeshRenderer m_ButtonMeshR;
    [SerializeField] LayerMask m_ButtonLayerMask;

    [Header("Reel Icon Settings")]
    [SerializeField] ReelIconDataBase m_ReelIconDataBase;
    [SerializeField] CharaSO m_PlayerData;
    [SerializeField, Tooltip("配当成立時のインライン演出")]
    SpaceCasino.Casino.Result.SlotResultVfx m_ResultVfx;

    [Header("台ごとの当たりはずれ")]
    [SerializeField, Min(0.5f), Tooltip("当たり台を全台へ配り直す周期（実時間の分）。セーブには残らない")]
    float m_LuckShufflePeriodMinutes = 10f;

    // ⚠️ 既定値は実測した払い戻し率（RTP）で決めてある。10万スピンの模擬で
    //    補正なし RTP 0.858 / 配当の付くスピン 29.0%。補助は +2.37 RTP/確率1.0、妨害は -0.84 RTP/確率1.0 動く。
    //    甘い台でも 1.0 を超えさせないこと。超えると「当たり台を見つけたら無限にチップが増える」台になる
    //    （補助 0.35 で RTP 1.686 になることを実測済み）。
    [SerializeField, Tooltip("台の調子の段。Weight の比率どおりの台数へ配られる。" +
                             "プレイヤーへの手がかりは出さないので、見た目・音・UI は全台同じまま。" +
                             "補助を上げすぎると甘い台の払い戻しが 100% を超えて無限に増やせるので注意")]
    System.Collections.Generic.List<SlotLuckTier> m_LuckTiers = new System.Collections.Generic.List<SlotLuckTier>
    {
        new SlotLuckTier { Name = "甘い", Weight = 1, WinAssistChance = 0.05f, WinBlockChance = 0f },
        new SlotLuckTier { Name = "普通", Weight = 3, WinAssistChance = 0f,    WinBlockChance = 0f },
        new SlotLuckTier { Name = "辛い", Weight = 2, WinAssistChance = 0f,    WinBlockChance = 0.25f },
    };

    [Header("Slot UI Colors")]
    [SerializeField, ColorUsage(true, true)] Color m_BetConfirmButtonDisabledColor = new Color(0.3f, 0.3f, 0.3f, 1.0f);
    [SerializeField, ColorUsage(true, true)] Color m_BetConfirmButtonEnabledColor = Color.white;
    [SerializeField] Color m_BetConfirmButtonDisabledTextColor = new Color(0.3f, 0.3f, 0.3f, 1.0f);
    [SerializeField] Color m_BetConfirmButtonEnabledTextColor = Color.white;
    [SerializeField, ColorUsage(true, true)] Color m_StopReelKeyButtonDisabledColor = new Color(0.3f, 0.3f, 0.3f, 1.0f);
    [SerializeField, ColorUsage(true, true)] Color m_StopReelKeyButtonEnabledColor = Color.white;
    [SerializeField] Color m_StopReelKeyButtonDisabledTextColor = new Color(0.3f, 0.3f, 0.3f, 1.0f);
    [SerializeField] Color m_StopReelKeyButtonEnabledTextColor = Color.white;

    InputAction m_EscapeAction;
    CancellationTokenSource m_Cts;
    CancellationTokenSource m_LinkedCts;
    CancellationToken m_LinkedToken;

    float[][] m_ChildAngles;
    float m_MaxAngle;
    float m_AngleRange;

    bool[] m_IsStopping;
    bool[] m_IsStopped;
    int[] m_TargetIconNumbers;
    float[] m_StopTimer;
    float[] m_StopDelayTimer;
    float[] m_InitialStopSpeed;
    bool[] m_IsDelayComplete;
    float[][] m_StartAngles;
    float[][] m_TargetAngles;
    bool m_onSlotMode;
    bool m_IsEnteringSlot;
    bool m_StartReel;
    bool m_BetUiBusy;
    public bool CanGameUiBet => m_onSlotMode && !m_BetUiBusy && m_PlayerData != null && m_PlayerData.StarChip > 0;
    int m_PressKeyNum = DEFAULT_KEY_NUM;
    bool m_IsClickTriggered;
    ReelIcon[][] m_ReelIcons;
    ReelIconData[] m_CurrentIconSet;
    int m_CurrentBetAmount;

    /// <summary>
    /// 控除済みでまだ精算されていない賭け金。0 なら未精算の賭け金は無い。
    ///
    /// ⚠️ 控除（PressButton）と精算（CalculateFinalPayout）は別の実行フローにある。
    ///    控除は OnBetButtonClicked から、精算は Update の減速処理がリールを止めた瞬間から走る。
    ///    そのため「控除したのに精算へ到達しない」抜け方が複数あり、これを持っていないと
    ///    賭け金が戻らないまま卓から降りることになる。
    ///
    /// ⚠️ 返金は RefundPendingBet() に一本化してある。PressButton の finally・離席処理・破棄の
    ///    3経路から呼ばれるが、返した時点で台帳を 0 にするので二重には戻らない。
    /// </summary>
    int m_PendingBetAmount;

    /// <summary>
    /// スピンの世代。控除のたびに増やす。
    /// ⚠️ 「未精算の賭け金がある」だけでは返金してよいか決まらない。配当なしの回は
    ///    CalculateFinalPayout が await を1つも通らずに精算とベットボタン復活まで走り切るため、
    ///    最終リールが止まったのと同じフレームに次のスピンが始まりうる。そのとき前のスピンの
    ///    finally が動くと、台帳に載っているのは「次の回の賭け金」であって自分のものではない。
    ///    世代を突き合わせずに返すと、次のスピンが賭け金を払わずに回る（無料スピン）。
    /// </summary>
    int m_SpinGeneration;

    int m_TotalPayout;
    Vector3 m_SaveInitialPlayerPos;
    Quaternion m_SaveInitialPlayerRot;

    /// <summary>当たりはずれの割り当てに使う台の添字。<see cref="SlotLuckDirector"/> が発番する。</summary>
    int m_LuckMachineIndex = -1;

    // このスピンの補正計画。スピン開始時に1回だけ決め、各リールの停止位置決定で参照する。
    // ⚠️ 停止位置はプレイヤーが停止キーを押した瞬間に決まる（回転中は決まっていない）。
    //    そのため補正は「押された時に何番へ止めるか」を差し替える形でしか掛けられない。
    bool m_SpinAssistWin;
    bool m_SpinBlockWin;

    // 停止位置の候補集め用（GC を避けるため使い回す）
    readonly System.Collections.Generic.List<int> m_LuckIconCandidates = new System.Collections.Generic.List<int>();

    // 席番号→段の写像で使う作業用（同上）
    readonly System.Collections.Generic.List<int> m_LuckSeatCounts = new System.Collections.Generic.List<int>();
    readonly System.Collections.Generic.List<long> m_LuckSeatRemainders = new System.Collections.Generic.List<long>();

    [SerializeField, Min(0.05f), Tooltip("終了時にカメラを元の位置へ戻す秒数")]
    float m_ReleaseCameraDuration = 0.25f;

    [Header("カメラの浮遊揺れ")]
    [SerializeField, Range(0f, 1f), Tooltip("スロット中の上下の揺れ幅の倍率（1 で通常、0 で完全停止）")]
    float m_CameraFloatScale = 0.2f;

    // 揺れの平均位置は目の高さのままなので、倍率を下げるだけでは画は動かない。
    // 既定値は「その平均位置ではなく、少し上を新しい中心にしたい」という指定に合わせた値で、
    // 旧振幅 0.035 の約81%にあたる。PlayCardCtrl 側に同じ指定は無いので 0
    // （揺れ幅の縮小だけにしたい場合はこの値を 0 にすればよい）
    [SerializeField, Range(-0.5f, 0.5f), Tooltip("スロット中の揺れの中心を目の高さから上下にずらす量（m）")]
    float m_CameraFloatCenterOffset = 0.0284f;

    bool m_RegisteredInteractListener;
    bool m_RegisteredReleaseListener;
    bool m_IsReleasing;
    bool m_IsReelSpinAudioActive;

    const int DEFAULT_KEY_NUM = -1;
    const int ICONS_PER_REEL = 6;
    const int BORDER_TYPE_NONE = 0;
    const int BORDER_TYPE_SOLID = 1;
    const int BORDER_TYPE_GRADIENT = 2;

    // キー配列（最大9リールまで対応）
    static readonly Key[] s_ReelStopKeys = new Key[]
    {
        Key.Digit1, Key.Digit2, Key.Digit3,
        Key.Digit4, Key.Digit5, Key.Digit6,
        Key.Digit7, Key.Digit8, Key.Digit9,
    };

    static readonly string[] s_KeyboardReelStopLabels = { "1", "2", "3", "4", "5", "6", "7", "8", "9" };
    static readonly string[] s_GamepadReelStopLabels = { "A", "B", "X", "Y", "LB", "RB", "←", "↑", "→" };

    void Awake()
    {
        // 台の並びを先に確定させる。スピンの時に初めて登録すると、
        // 別の台を触った瞬間に台数が変わって当たり台が入れ替わってしまう。
        m_LuckMachineIndex = SlotLuckDirector.Register(this);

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
        if (m_ReelParents != null && m_ReelParents.Length > 0)
        {
            ArrangeChildrenInArc();
        }
    }

    void OnDestroy()
    {
        ReleaseNetworkMachine();
        m_ResultVfx?.ResetImmediate();

        if (m_RegisteredInteractListener)
            m_InteractEvent?.RemoveListener(InteractObject);
        if (m_RegisteredReleaseListener)
            m_ReleaseEvent?.RemoveListener(ReleaseObject);
        if (m_EscapeAction != null)
            m_EscapeAction.performed -= OnEscapePressed;

        // ⚠️ Cancel 頼みにしないこと。リール停止待ち（UniTask.WaitUntil）はポーリング式で、
        //    継続が回るのは次の PlayerLoop。破棄で終わるフレームではそこまで進まないので
        //    PressButton の finally は走らない。ここで直接返しておく。
        //    （DOTween 待ちのようにキャンセル登録が同期発火する待機点なら finally も走るが、
        //     どちらが先でも RefundPendingBet が台帳を 0 にするので二重にはならない。）
        // ⚠️ アプリ終了時は救えない。Unity は OnApplicationQuit を OnDestroy より先に呼ぶため、
        //    SaveManager の同期セーブはこの返金より前に済んでおり、そもそも quit 中は
        //    SaveManager.Instance が null を返してダーティすら立たない。別途の課題として残す。
        m_onSlotMode = false;
        CameraManager.Instance?.UICanvasCtrl?.SetCasinoSlotPresentation(this, false);
        RefundPendingBet("卓が破棄された");

        m_Cts?.Cancel();
        m_Cts?.Dispose();
        m_LinkedCts?.Cancel();
        m_LinkedCts?.Dispose();
    }

    void ResetCancellationToken()
    {
        m_Cts?.Cancel();
        m_Cts?.Dispose();
        m_LinkedCts?.Cancel();
        m_LinkedCts?.Dispose();
        m_Cts = new CancellationTokenSource();
        m_LinkedCts = CancellationTokenSource.CreateLinkedTokenSource(m_Cts.Token, destroyCancellationToken);
        m_LinkedToken = m_LinkedCts.Token;
    }

    void Update()
    {
        //_ = PressButton();

        if (m_IsSpinning)
        {
            NormalSpin();
        }
        if (AnyReelStopping())
        {
            DecelerateSpin();
        }
        UpdateReelSpinLoopSE();
    }

    /// <summary>
    /// リールの実回転速度からループSEの音量・ピッチを毎フレーム更新する。
    /// 全リール停止後は0を一度渡してループを止め、以降は呼び出しを打ち切る。
    /// </summary>
    void UpdateReelSpinLoopSE()
    {
        bool isActive = m_IsSpinning || AnyReelStopping();
        if (!isActive && !m_IsReelSpinAudioActive)
            return;

        float normalizedSpeed = isActive ? CalculateNormalizedReelSpeed() : 0f;
        AudioManager.Instance.UpdateSlotSpinLoopSE(normalizedSpeed);
        m_IsReelSpinAudioActive = isActive;
    }

    /// <summary>
    /// 全リールの現在角速度を m_RotationSpeed 基準で正規化して平均する。
    /// 停止済みリールは0として寄与するため、リールが止まるごとに音が自然に痩せる。
    /// </summary>
    float CalculateNormalizedReelSpeed()
    {
        if (m_ReelParents == null || m_ReelParents.Length == 0 || m_RotationSpeed <= 0f)
            return 0f;

        float totalSpeed = 0f;
        for (int reelIndex = 0; reelIndex < m_ReelParents.Length; reelIndex++)
        {
            totalSpeed += CalculateCurrentReelSpeed(reelIndex);
        }
        return Mathf.Clamp01(totalSpeed / (m_ReelParents.Length * m_RotationSpeed));
    }

    /// <summary>
    /// 減速中は DecelerateSpin のイージング（easeT = 1-(1-t)^3）の時間微分から実角速度を算出する。
    /// </summary>
    float CalculateCurrentReelSpeed(int reelIndex)
    {
        if (m_ReelParents[reelIndex] == null)
            return 0f;
        if (m_IsStopped != null && m_IsStopped[reelIndex])
            return 0f;

        if (m_IsStopping != null && m_IsStopping[reelIndex])
        {
            // 停止ディレイ中はまだ全速で回っている
            if (m_IsDelayComplete == null || !m_IsDelayComplete[reelIndex])
                return m_RotationSpeed;

            // 目標角度が未計算の初回フレームは全速扱い
            if (m_StopTimer[reelIndex] <= 0f ||
                m_StartAngles?[reelIndex] == null || m_TargetAngles?[reelIndex] == null ||
                m_StartAngles[reelIndex].Length == 0 || m_TargetAngles[reelIndex].Length == 0)
                return m_RotationSpeed;

            float t = Mathf.Clamp01(m_StopTimer[reelIndex] / m_DecelerationDuration);
            float angleSpan = m_TargetAngles[reelIndex][0] - m_StartAngles[reelIndex][0];
            float easeDerivative = 3f * (1f - t) * (1f - t) / m_DecelerationDuration;
            return Mathf.Max(0f, angleSpan * easeDerivative);
        }

        return m_IsSpinning ? m_RotationSpeed : 0f;
    }

    public void InteractObject() => InteractObjectAsync().Forget();

    async UniTaskVoid InteractObjectAsync()
    {
        if (m_IsEnteringSlot || m_IsReleasing) return;
        if (m_PlayerData != null && m_PlayerData.StarChip <= 0)
        {
            Debug.LogWarning("チップが0のためゲームに参加できません");
            return;
        }

        if (!await ClaimNetworkMachineAsync()) return;
        ResetCancellationToken();
        if (m_ResultVfx != null && CameraManager.Instance.FOVFitter != null)
            m_ResultVfx.BeginSession(CameraManager.Instance.FOVFitter.fieldOfViewDegree);
        CameraManager.Instance.Casino_MainCameraCtrl.DisableCameraAction.Disable();
        if (m_EscapeAction == null)
        {
            m_EscapeAction = new InputAction("Cancel", InputActionType.Button);
            m_EscapeAction.AddBinding("<Keyboard>/escape");
            m_EscapeAction.AddBinding("<Gamepad>/buttonEast");
            m_EscapeAction.AddBinding("<Gamepad>/start");
            m_EscapeAction.performed += OnEscapePressed;
        }
        InitializeAngles();
        ArrangeChildrenInArc();
        InitializeStopVariables();

        CameraManager.Instance.Casino_MainCameraCtrl.DisableCameraControl(true);

        var cameraCtrl = CameraManager.Instance.Casino_MainCameraCtrl;
        m_SaveInitialPlayerPos = cameraCtrl.transform.position;
        m_SaveInitialPlayerRot = cameraCtrl.transform.rotation;

        m_IsEnteringSlot = true;
        var entryToken = m_LinkedToken;
        try
        {
            // 着席位置へ瞬間移動する
            await CameraManager.Instance.UICanvasCtrl.PlayGameTransitionAsync(() =>
            {
                if (entryToken.IsCancellationRequested) return;
                cameraCtrl.transform.position = m_DefaultCameraPosTrans.position;
                cameraCtrl.SnapToRotation(m_DefaultCameraPosTrans.rotation);

                // リールを見つづける寄り画なので上下の揺れを絞る。カメラが飛ぶこのカットと
                // 同じフレームで即時に変えることで、切り替え自体を見せない。
                // PlayGameTransitionAsync はコールバック内の例外を握り潰す実装なので、
                // 絞りは必ずカメラ移動の後（コールバックの末尾）に置くこと。
                // 移動が失敗したときに絞りだけ効くと、隠すカットが無いまま段差が見える。
                // 逆に絞りを取りこぼしても通常の揺れに戻るだけで害はない
                cameraCtrl.SetFloatingAnimationOverride(
                    m_CameraFloatScale, m_CameraFloatCenterOffset, immediate: true);
            }).AttachExternalCancellation(entryToken);
            entryToken.ThrowIfCancellationRequested();

            m_FirstInteractionCollider.enabled = false;
            m_onSlotMode = true;
            CameraManager.Instance.UICanvasCtrl.SetCasinoSlotPresentation(this, true);

            CameraManager.Instance.ModelUICameraCtrl.Slot.BetButtonGroup.Alpha = 0.0f;
            await UniTask.WaitUntil(() => CameraManager.Instance.ModelUICameraCtrl.Slot.BetButtonGroup.Alpha <= 0.0f, cancellationToken: entryToken);
            CameraManager.Instance.ModelUICameraCtrl.Slot.SlotRoot.gameObject.SetActive(true);
            InitializeReelIcons();
            SetupBetButtons();
            //await UniTask.WaitUntil(() => CameraManager.Instance.ModelUICameraCtrl.Slot.SlotRoot.gameObject.activeSelf, cancellationToken: m_LinkedToken);
            await UniTask.WhenAll(
                CameraManager.Instance.UICanvasCtrl.ShowCancelPanel(m_ReleaseEvent).AttachExternalCancellation(entryToken),
                ShowButton(0)
                );
            entryToken.ThrowIfCancellationRequested();
            m_EscapeAction.Enable();
            CameraManager.Instance.UICanvasCtrl.IsCasinoPlaying = true;
        }
        catch (OperationCanceledException)
        {
            ReleaseNetworkMachine();
            // 破棄などで ReleaseObjectAsync を通らずに中断された場合に備えて必ず戻す。
            // カメラが寄り画に残ったままのこともあるので、飛ばさず補間で戻す。
            // 通常の離脱では ReleaseObjectAsync が先に既定値へ戻しているためここは何もしない
            // （Unity の破棄チェックが効くよう ?. は使わない）
            if (cameraCtrl != null)
                cameraCtrl.ClearFloatingAnimationOverride();
            m_ResultVfx?.EndSession();
            Debug.Log("[SlotCtrl] InteractObject がキャンセルされました。");
        }
        finally { m_IsEnteringSlot = false; }
    }

    void OnEscapePressed(InputAction.CallbackContext context)
    {
        m_ReleaseEvent?.Invoke();
    }

    void InitializeReelIcons()
    {
        if (m_ReelParents == null || m_ReelParents.Length == 0) return;

        m_ReelIcons = new ReelIcon[m_ReelParents.Length][];

        for (int reelIndex = 0; reelIndex < m_ReelParents.Length; reelIndex++)
        {
            if (m_ReelParents[reelIndex] == null) continue;

            int childCount = m_ReelParents[reelIndex].childCount;
            m_ReelIcons[reelIndex] = new ReelIcon[childCount];

            for (int i = 0; i < childCount; i++)
            {
                Transform child = m_ReelParents[reelIndex].GetChild(i);
                if (!child.TryGetComponent<ReelIcon>(out ReelIcon reelIcon))
                {
                    reelIcon = child.gameObject.AddComponent<ReelIcon>();
                }

                m_ReelIcons[reelIndex][i] = reelIcon;
            }
        }
    }

    /// <summary>
    /// ボタン表示
    /// </summary>
    /// <param name="buttonType">0:ベット額 1:StopReelKeyUI 2:全て</param>
    /// <returns></returns>
    async UniTask ShowButton(int buttonType)
    {
        var slot = CameraManager.Instance.ModelUICameraCtrl.Slot;
        var group = slot.BetButtonGroup;

        Sequence seq = DOTween.Sequence();
        System.Collections.Generic.List<UniTask> tasks = new System.Collections.Generic.List<UniTask>();

        if (buttonType == 0 || buttonType == 2)
        {
            tasks.Add(CameraManager.Instance.ModelUICameraCtrl.ShowGroup(group).AttachExternalCancellation(m_LinkedToken));
        }

        if (buttonType == 1 || buttonType == 2)
        {
            var targetPos = new Vector3[slot.StopReelKeyUIParent.childCount];
            var targetScale = new Vector3[slot.StopReelKeyUIParent.childCount];
            for (int i = 0; i < slot.StopReelKeyUIParent.childCount; i++)
            {
                var betButton = slot.StopReelKeyUIParent.GetChild(i);
                targetPos[i] = betButton.localPosition;
                targetScale[i] = betButton.localScale;

                betButton.localPosition = targetPos[i] + Vector3.down * slot.PopupStartOffsetY;
                betButton.localScale = Vector3.zero;
                betButton.gameObject.SetActive(true);

                float startTime = i * 0.25f;

                _ = seq.Insert(startTime, betButton.DOLocalMoveY(targetPos[i].y, ModelUICameraCtrl.SlotUI.POPUP_DURATION).SetEase(Ease.OutBack));
                _ = seq.Insert(startTime, betButton.DOScale(targetScale[i], ModelUICameraCtrl.SlotUI.POPUP_DURATION).SetEase(Ease.OutBack));
            }

            tasks.Add(seq.AsyncWaitForCompletion().AsUniTask().AttachExternalCancellation(m_LinkedToken));
        }

        try
        {
            await UniTask.WhenAll(tasks);
        }
        catch (OperationCanceledException)
        {
            Debug.Log("[SlotCtrl] ShowButton がキャンセルされました。");
            throw;
        }
    }

    async UniTask HideButton()
    {
        m_EscapeAction.Disable();
        var slot = CameraManager.Instance.ModelUICameraCtrl.Slot;
        var group = slot.BetButtonGroup;

        Sequence seq = DOTween.Sequence();
        Tween fadeTw = DOTween.To(() => group.Alpha, x => group.Alpha = x, 0f, UIcanvasCtrl.FixedUI.DISPLAY_DURA);
        _ = seq.Join(fadeTw);

        var initPos = new Vector3[slot.StopReelKeyUIParent.childCount];
        var initScale = new Vector3[slot.StopReelKeyUIParent.childCount];
        var targetPos = new Vector3[slot.StopReelKeyUIParent.childCount];
        var targetScale = new Vector3[slot.StopReelKeyUIParent.childCount];
        for (int i = 0; i < slot.StopReelKeyUIParent.childCount; i++)
        {
            initPos[i] = slot.StopReelKeyUIParent.GetChild(i).localPosition;
            initScale[i] = slot.StopReelKeyUIParent.GetChild(i).localScale;
            HideStopReelKey(i, seq);
        }

        try
        {
            await UniTask.WhenAll(
                seq.AsyncWaitForCompletion().AsUniTask().AttachExternalCancellation(destroyCancellationToken),
                CameraManager.Instance.UICanvasCtrl.HideCancelPanel().AttachExternalCancellation(destroyCancellationToken)
                );
        }
        catch (OperationCanceledException)
        {
            Debug.Log("[SlotCtrl] HideButton がキャンセルされました。");
            throw;
        }

        for (int i = 0; i < slot.StopReelKeyUIParent.childCount; i++)
        {
            slot.StopReelKeyUIParent.GetChild(i).gameObject.SetActive(false);
            var betButton = slot.StopReelKeyUIParent.GetChild(i);
            betButton.localPosition = initPos[i];
            betButton.localScale = initScale[i];
        }
        m_FirstInteractionCollider.enabled = true;

        CameraManager.Instance.Casino_MainCameraCtrl.EnableCameraControl();
    }

    async UniTask HideStopReelKey(int keyIndex)
    {
        var slot = CameraManager.Instance.ModelUICameraCtrl.Slot;
        var betButton = slot.StopReelKeyUIParent.GetChild(keyIndex);
        var targetPos = betButton.localPosition + Vector3.down * slot.PopupStartOffsetY;
        var targetScale = betButton.localScale * 0.5f;
        var initPos = betButton.localPosition;
        var initScale = betButton.localScale;

        Sequence seq = DOTween.Sequence();
        _ = seq.Join(betButton.DOLocalMoveY(targetPos.y, ModelUICameraCtrl.SlotUI.POPUP_DURATION / 2).SetEase(Ease.InBack));
        _ = seq.Join(betButton.DOScale(targetScale, ModelUICameraCtrl.SlotUI.POPUP_DURATION).SetEase(Ease.InBack));

        try
        {
            await seq.AsyncWaitForCompletion().AsUniTask().AttachExternalCancellation(m_LinkedToken);
        }
        catch (OperationCanceledException)
        {
            Debug.Log("[SlotCtrl] HideStopReelKey がキャンセルされました。");
            return;
        }

        betButton.gameObject.SetActive(false);
        betButton.localPosition = initPos;
        betButton.localScale = initScale;
    }

    void HideStopReelKey(int keyIndex, Sequence seq)
    {
        var slot = CameraManager.Instance.ModelUICameraCtrl.Slot;
        var betButton = slot.StopReelKeyUIParent.GetChild(keyIndex);
        var targetPos = betButton.localPosition + Vector3.down * slot.PopupStartOffsetY;
        var targetScale = betButton.localScale * 0.5f;

        seq.Join(betButton.DOLocalMoveY(targetPos.y, ModelUICameraCtrl.SlotUI.POPUP_DURATION / 2).SetEase(Ease.InBack));
        seq.Join(betButton.DOScale(targetScale, ModelUICameraCtrl.SlotUI.POPUP_DURATION).SetEase(Ease.InBack));
    }

    void SetupBetButtons()
    {
        m_BetUiBusy = false;
        SpaceCasino.UI.TutorialCasino.Begin(this, m_PlayerData, SpaceCasino.UI.TutorialCasinoGame.Slot, ReleaseObject);
        var slot = CameraManager.Instance.ModelUICameraCtrl.Slot;
        if (slot.BetButtons == null) return;

        for (int i = 0; i < slot.BetButtons.Length; i++)
        {
            int index = i;

            MeshRenderer targetMeshRenderer = slot.BetButtons[i].MeshR;
            slot.BetButtonGroup.ResetColor(targetMeshRenderer, 1);

            EventTrigger evt = slot.BetButtons[i].Et;
            EventTrigger.Entry ent = slot.BetButtons[i].Et.triggers.Find(e => e.eventID == EventTriggerType.PointerClick);
            if (ent != null) ent.callback.RemoveAllListeners();

            EventTrigger.Entry entry = new EventTrigger.Entry();
            entry.eventID = EventTriggerType.PointerClick;
            entry.callback.AddListener((data) => OnBetButtonClicked(index));
            evt.triggers.Add(entry);
            int betAmount = Mathf.FloorToInt(m_PlayerData.StarChip * ModelUICameraCtrl.SlotUI.BetPercentages[index]);
            slot.BetButtons[index].TMP.text = betAmount.ToString();
            slot.BetButtons[index].Et.gameObject.SetActive(!SpaceCasino.UI.TutorialCasino.Owns(this) || index == 0);

            // 前回のベット確定時に固定したスケールサプレスを解除し、ホバー/クリック演出を復帰させる
            CameraManager.Instance.ModelUICameraCtrl.SetButtonScaleAnimationSuppressed(slot.BetButtons[i].Et.gameObject, false);
        }

        slot.CurrentBetPercentageIndex = 0;
    }

    /// <summary>
    /// StopReelKeyUIの各ボタンにクリックイベントを登録する
    /// </summary>
    void SetupStopReelKeyButtons()
    {
        var keyUIParent = CameraManager.Instance.ModelUICameraCtrl.Slot.StopReelKeyUIParent;
        int keyCount = Mathf.Min(keyUIParent.childCount, s_ReelStopKeys.Length);
        bool isGamepad = CameraManager.Instance?.UICanvasCtrl?.IsGamepadActive ?? false;
        string[] labels = isGamepad ? s_GamepadReelStopLabels : s_KeyboardReelStopLabels;

        for (int i = 0; i < keyCount; i++)
        {
            int index = i;
            Transform child = keyUIParent.GetChild(i);

            if (i < labels.Length)
            {
                TextMeshProUGUI tmp = child.GetComponentInChildren<TextMeshProUGUI>();
                if (tmp != null)
                    tmp.text = labels[i];
            }

            if (!child.TryGetComponent<EventTrigger>(out EventTrigger evt))
                evt = child.gameObject.AddComponent<EventTrigger>();

            EventTrigger.Entry entry = evt.triggers.Find(e => e.eventID == EventTriggerType.PointerClick);
            entry.callback.AddListener((data) =>
            {
                m_PressKeyNum = index + 1;
                m_IsClickTriggered = true;
            });
        }
    }

    void OnBetButtonClicked(int percentageIndex)
    {
        if (CameraManager.Instance.UICanvasCtrl.ConsumeCasinoResultCommand()) return;
        if (SpaceCasino.UI.TutorialCasino.Owns(this) && percentageIndex != 0) return;
        if (m_PlayerData == null) return;

        var slot = CameraManager.Instance.ModelUICameraCtrl.Slot;
        float percentage = ModelUICameraCtrl.SlotUI.BetPercentages[percentageIndex];
        int betAmount = Mathf.FloorToInt(m_PlayerData.StarChip * percentage);

        if (m_PlayerData.StarChip < betAmount || betAmount <= 0)
        {
            Debug.Log("[SlotCtrl] 所持チップが不足しています。このボタンは無効です。");
            return;
        }

        AudioManager.Instance.PlaySE(SeType.SlotBetConfirm);
        //var slot = CameraManager.Instance.ModelUICameraCtrl.Slot;
        slot.CurrentBetPercentageIndex = percentageIndex;
        Debug.Log($"[SlotCtrl] 賭け金を {percentage * 100}% ({betAmount} チップ) に設定しました。");

        //キャンセルボタンの無効化
        if (!SpaceCasino.UI.TutorialCasino.Owns(this)) m_EscapeAction.Disable();
        CameraManager.Instance.UICanvasCtrl.HideCancelPanel().AttachExternalCancellation(m_LinkedToken).Forget();

        var betButtonGroup = slot.BetButtonGroup;

        for (int i = 0; i < slot.BetButtons.Length; i++)
        {
            MeshRenderer targetMeshRenderer = slot.BetButtons[i].MeshR;

            if (i == percentageIndex)
            {
                betButtonGroup.ResetColor(targetMeshRenderer, 1);
            }
            else
            {
                betButtonGroup.SetOverrideColor(targetMeshRenderer, m_BetConfirmButtonDisabledColor, 1);
            }

            // ベット確定後はリール停止操作へフォーカスが移り PointerExit が発生しないことがあるため、
            // ホバー/クリックで拡大されたスケールを強制的に既定値へ戻して固定する
            CameraManager.Instance.ModelUICameraCtrl.SetButtonScaleAnimationSuppressed(slot.BetButtons[i].Et.gameObject, true);
        }

        // ⚠️ ここは `_ =` で捨ててはならない。async UniTask は await も Forget もされないと
        //    例外が promise に溜まったままコンソールに1行も出ない。PressButton は賭け金を
        //    控除するので、そこから先の未 catch 例外が無言だと「チップだけ減る」事故に気づけない。
        //    Forget なら未観測例外として必ず出る。
        //    （このファイルには他にも `_ =` で捨てている非同期呼び出しがある。それらは金銭を
        //     動かさないので優先度は落ちるが、例外が無言で消える点は同じで、
        //     OperationCanceledException 以外は握られていない。金銭を動かす呼び出しは
        //     必ず Forget にすること。）
        PressButton().Forget();
    }

    /// <summary>
    /// スロット終了処理
    /// </summary>
    public void ReleaseObject() => ReleaseObjectAsync().Forget();

    async UniTaskVoid ReleaseObjectAsync()
    {
        if (m_IsReleasing)
            return;

        m_IsReleasing = true;
        ReleaseNetworkMachine();
        CameraManager.Instance.UICanvasCtrl.ClearCasinoRoundResult(this);

        // フラグを即座にリセット（Bug 3, 4）
        m_IsSpinning = false;
        m_StartReel = false;
        m_onSlotMode = false;
        CameraManager.Instance?.UICanvasCtrl?.SetCasinoSlotPresentation(this, false);
        m_PressKeyNum = DEFAULT_KEY_NUM;
        AudioManager.Instance.StopSlotSpinLoopSE();
        m_ResultVfx?.EndSession();
        ResetAllBorders();

        CameraManager.Instance.UICanvasCtrl.IsCasinoPlaying = false;
        m_Cts?.Cancel();

        // ⚠️ 回転状態は m_IsSpinning だけでは止まらない。減速中のリールは m_IsStopping[] で
        //    表され、Update() は m_onSlotMode を見ずに DecelerateSpin() を回し続ける。
        //    落とさずに離席すると、卓を降りた後に最後の1本が止まって精算が走り、
        //    返金と配当の二重取りになる（CalculateFinalPayout 側にも入口ガードを置いてある）。
        ClearReelStopStates();

        // 未精算の賭け金を返す。PressButton の finally も返すが、そちらは継続が次の
        // PlayerLoop まで回らないと走らないため、離席側でも確実に返しておく。
        // RefundPendingBet は先に台帳を 0 にするので、両方から呼んでも二重には戻らない。
        RefundPendingBet("卓から離席");
        SpaceCasino.UI.TutorialCasino.Cancel(this);

        Cursor.visible = false;

        var cameraCtrl = CameraManager.Instance.Casino_MainCameraCtrl;

        // 中断・キャンセルで抜けても揺れは必ず戻す（戻さないと歩行カメラが絞られたままになる）。
        // 直後の PlayGameTransitionAsync が同じフレームでカメラを元の位置へ飛ばすので即時で反映する。
        // あちらのコールバック内へ移さないのは、例外を握り潰す実装なので確実に到達させたいため
        // （Unity の破棄チェックが効くよう ?. は使わない）
        if (cameraCtrl != null)
            cameraCtrl.ClearFloatingAnimationOverride(immediate: true);

        try
        {
            // 元のカメラ位置へ瞬間復帰する（UI 非表示はこれと並行）
            await UniTask.WhenAll(
                CameraManager.Instance.UICanvasCtrl.PlayGameTransitionAsync(() =>
                {
                    cameraCtrl.transform.position = m_SaveInitialPlayerPos;
                    cameraCtrl.SnapToRotation(m_SaveInitialPlayerRot);
                }),
                HideButton()
                );

            CameraManager.Instance.ModelUICameraCtrl.Slot.SlotRoot.gameObject.SetActive(false);
            // 離席の演出中に卓のカメラが無効になると、入力アクションは破棄される。
            if (cameraCtrl != null)
                cameraCtrl.DisableCameraAction?.Enable();
        }
        catch (OperationCanceledException)
        {
            Debug.Log("[SlotCtrl] ReleaseObject がキャンセルされました。");
        }
        finally
        {
            // ⚠️ 必ず finally で降ろすこと。try の中と OCE の catch だけで降ろしていると、
            //    それ以外の例外（カメラ参照の破棄など）で true のまま残り、以後
            //    冒頭の m_IsReleasing 判定が全ての離席要求を握り潰す＝台から降りられなくなる。
            m_IsReleasing = false;
        }
    }

    bool AnyReelStopping()
    {
        if (m_IsStopping == null) return false;

        for (int i = 0; i < m_IsStopping.Length; i++)
        {
            if (m_IsStopping[i]) return true;
        }
        return false;
    }

    void InitializeAngles()
    {
        if (m_ReelParents == null || m_ReelParents.Length == 0) return;

        m_ChildAngles = new float[m_ReelParents.Length][];

        for (int reelIndex = 0; reelIndex < m_ReelParents.Length; reelIndex++)
        {
            if (m_ReelParents[reelIndex] == null) continue;

            int childCount = m_ReelParents[reelIndex].childCount;
            if (childCount == 0) continue;

            m_ChildAngles[reelIndex] = new float[childCount];

            float totalArcAngle = Mathf.Min(m_ArcAngle, m_Spacing * (childCount - 1));
            float startAngle = -totalArcAngle / 2f;

            for (int i = 0; i < childCount; i++)
            {
                m_ChildAngles[reelIndex][i] = startAngle + (i * m_Spacing);
            }
        }

        if (m_ReelParents[0] != null && m_ReelParents[0].childCount > 0)
        {
            int childCount = m_ReelParents[0].childCount;
            float totalArcAngle = Mathf.Min(m_ArcAngle, m_Spacing * (childCount - 1));
            float startAngle = -totalArcAngle / 2f;

            m_MaxAngle = startAngle + (childCount * m_Spacing);
            m_AngleRange = childCount * m_Spacing;
        }
    }

    void InitializeStopVariables()
    {
        if (m_ReelParents == null || m_ReelParents.Length == 0) return;

        m_IsStopping = new bool[m_ReelParents.Length];
        m_IsStopped = new bool[m_ReelParents.Length];
        m_TargetIconNumbers = new int[m_ReelParents.Length];
        m_StopTimer = new float[m_ReelParents.Length];
        m_StopDelayTimer = new float[m_ReelParents.Length];
        m_InitialStopSpeed = new float[m_ReelParents.Length];
        m_IsDelayComplete = new bool[m_ReelParents.Length];
        m_StartAngles = new float[m_ReelParents.Length][];
        m_TargetAngles = new float[m_ReelParents.Length][];

        for (int i = 0; i < m_ReelParents.Length; i++)
        {
            if (m_ReelParents[i] != null)
            {
                int childCount = m_ReelParents[i].childCount;
                m_StartAngles[i] = new float[childCount];
                m_TargetAngles[i] = new float[childCount];
            }
        }
    }

    ReelIconData[] SelectRandomIconSet()
    {
        if (m_ReelIconDataBase == null || m_ReelIconDataBase.IconDataArray == null)
        {
            Debug.LogError("[SlotCtrl] ReelIconDataBase が設定されていません。");
            return null;
        }

        System.Collections.Generic.List<ReelIconData> availableIcons = new System.Collections.Generic.List<ReelIconData>();
        foreach (var data in m_ReelIconDataBase.IconDataArray)
        {
            if (data != null)
                availableIcons.Add(data);
        }

        if (availableIcons.Count < 3)
        {
            Debug.LogError("[SlotCtrl] 最低3種類のアイコンが必要です。");
            return null;
        }

        System.Collections.Generic.List<ReelIconData> selectedIcons = new System.Collections.Generic.List<ReelIconData>();
        System.Collections.Generic.Dictionary<ReelIconData, int> usageCount = new System.Collections.Generic.Dictionary<ReelIconData, int>();

        while (selectedIcons.Count < ICONS_PER_REEL)
        {
            ReelIconData randomIcon = availableIcons[Random.Range(0, availableIcons.Count)];

            if (!usageCount.ContainsKey(randomIcon))
                usageCount[randomIcon] = 0;

            if (usageCount[randomIcon] < 2)
            {
                selectedIcons.Add(randomIcon);
                usageCount[randomIcon]++;
            }

            if (usageCount.Keys.Count >= 3 && selectedIcons.Count < ICONS_PER_REEL)
            {
                continue;
            }
        }

        if (usageCount.Keys.Count < 3)
        {
            Debug.LogWarning("[SlotCtrl] 3種類未満のアイコンしか選択されませんでした。再試行します。");
            return SelectRandomIconSet();
        }

        return selectedIcons.ToArray();
    }

    void AssignIconsToReels()
    {
        if (m_CurrentIconSet == null || m_ReelIcons == null) return;

        for (int reelIndex = 0; reelIndex < m_ReelIcons.Length; reelIndex++)
        {
            if (m_ReelIcons[reelIndex] == null) continue;

            System.Collections.Generic.List<ReelIconData> shuffledIcons = new System.Collections.Generic.List<ReelIconData>(m_CurrentIconSet);

            for (int i = 0; i < shuffledIcons.Count; i++)
            {
                int randomIndex = Random.Range(i, shuffledIcons.Count);
                ReelIconData temp = shuffledIcons[i];
                shuffledIcons[i] = shuffledIcons[randomIndex];
                shuffledIcons[randomIndex] = temp;
            }

            for (int i = 0; i < m_ReelIcons[reelIndex].Length && i < shuffledIcons.Count; i++)
            {
                if (m_ReelIcons[reelIndex][i] != null)
                {
                    m_ReelIcons[reelIndex][i].SetIconData(shuffledIcons[i]);
                }
            }
        }
    }

    void NormalSpin()
    {
        if (m_ReelParents == null || m_ReelParents.Length == 0 || m_ChildAngles == null) return;

        for (int reelIndex = 0; reelIndex < m_ReelParents.Length; reelIndex++)
        {
            if (m_ReelParents[reelIndex] == null || m_ChildAngles[reelIndex] == null) continue;
            if (m_IsStopping != null && m_IsStopping[reelIndex]) continue;
            if (m_IsStopped != null && m_IsStopped[reelIndex]) continue;

            int childCount = m_ReelParents[reelIndex].childCount;
            if (childCount == 0) continue;

            for (int i = 0; i < childCount; i++)
            {
                m_ChildAngles[reelIndex][i] += m_RotationSpeed * Time.deltaTime;

                while (m_ChildAngles[reelIndex][i] >= m_MaxAngle)
                {
                    m_ChildAngles[reelIndex][i] -= m_AngleRange;
                }

                UpdateChildTransform(m_ReelParents[reelIndex].GetChild(i), m_ChildAngles[reelIndex][i]);
            }
        }
    }

    void DecelerateSpin()
    {
        if (m_ReelParents == null || m_ReelParents.Length == 0 || m_ChildAngles == null) return;

        for (int reelIndex = 0; reelIndex < m_ReelParents.Length; reelIndex++)
        {
            if (m_ReelParents[reelIndex] == null || m_ChildAngles[reelIndex] == null) continue;
            if (!m_IsStopping[reelIndex]) continue;

            int childCount = m_ReelParents[reelIndex].childCount;
            if (childCount == 0) continue;

            float currentSpeed = m_RotationSpeed;

            if (!m_IsDelayComplete[reelIndex])
            {
                bool canStartDelay = (reelIndex == 0) || (!m_IsStopping[reelIndex - 1]);

                if (canStartDelay)
                {
                    m_StopDelayTimer[reelIndex] += Time.deltaTime;
                    if (m_StopDelayTimer[reelIndex] >= m_StopDelay)
                    {
                        m_IsDelayComplete[reelIndex] = true;
                    }
                    else
                    {
                        currentSpeed = m_RotationSpeed;
                    }
                }
                else
                {
                    currentSpeed = m_RotationSpeed;
                }
            }

            if (m_IsDelayComplete[reelIndex])
            {
                if (m_StopTimer[reelIndex] == 0f)
                {
                    for (int i = 0; i < childCount; i++)
                    {
                        m_StartAngles[reelIndex][i] = m_ChildAngles[reelIndex][i];
                    }

                    float baseTargetAngle = GetTargetAngleForIcon(m_TargetIconNumbers[reelIndex], childCount);
                    for (int i = 0; i < childCount; i++)
                    {
                        float iconTargetAngle = baseTargetAngle + (i * m_Spacing);

                        float currentAngle = m_StartAngles[reelIndex][i];
                        float targetDiff = iconTargetAngle - currentAngle;

                        while (targetDiff <= 0)
                        {
                            targetDiff += m_AngleRange;
                        }

                        m_TargetAngles[reelIndex][i] = currentAngle + targetDiff;
                    }
                }

                m_StopTimer[reelIndex] += Time.deltaTime;
                float t = Mathf.Clamp01(m_StopTimer[reelIndex] / m_DecelerationDuration);

                float easeT = 1f - Mathf.Pow(1f - t, 3f);

                if (t >= 1f)
                {
                    Debug.Log("Reel " + reelIndex + " stopped at icon " + m_TargetIconNumbers[reelIndex]);

                    for (int i = 0; i < childCount; i++)
                    {
                        m_ChildAngles[reelIndex][i] = m_TargetAngles[reelIndex][i];

                        while (m_ChildAngles[reelIndex][i] >= m_MaxAngle)
                        {
                            m_ChildAngles[reelIndex][i] -= m_AngleRange;
                        }

                        UpdateChildTransform(m_ReelParents[reelIndex].GetChild(i), m_ChildAngles[reelIndex][i]);
                    }

                    m_IsStopping[reelIndex] = false;
                    m_IsStopped[reelIndex] = true;
                    AudioManager.Instance.PlaySE(SeType.SlotReelStop);
                    m_ResultVfx?.PlayReelStop(reelIndex);

                    CheckPaylineRealtime();

                    continue;
                }

                for (int i = 0; i < childCount; i++)
                {
                    m_ChildAngles[reelIndex][i] = Mathf.Lerp(m_StartAngles[reelIndex][i], m_TargetAngles[reelIndex][i], easeT);

                    while (m_ChildAngles[reelIndex][i] >= m_MaxAngle)
                    {
                        m_ChildAngles[reelIndex][i] -= m_AngleRange;
                    }

                    UpdateChildTransform(m_ReelParents[reelIndex].GetChild(i), m_ChildAngles[reelIndex][i]);
                }

                continue;
            }

            for (int i = 0; i < childCount; i++)
            {
                m_ChildAngles[reelIndex][i] += currentSpeed * Time.deltaTime;

                while (m_ChildAngles[reelIndex][i] >= m_MaxAngle)
                {
                    m_ChildAngles[reelIndex][i] -= m_AngleRange;
                }

                UpdateChildTransform(m_ReelParents[reelIndex].GetChild(i), m_ChildAngles[reelIndex][i]);
            }
        }
    }

    float GetTargetAngleForIcon(int iconNumber, int childCount)
    {
        float totalArcAngle = Mathf.Min(m_ArcAngle, m_Spacing * (childCount - 1));
        float startAngle = -totalArcAngle / 2f;
        return m_TargetStopAngle - (iconNumber * m_Spacing);
    }

    public void StopAtRandomIcon()
    {
        if (m_ReelParents == null || m_ReelParents.Length == 0) return;

        m_IsSpinning = false;

        for (int reelIndex = 0; reelIndex < m_ReelParents.Length; reelIndex++)
        {
            if (m_ReelParents[reelIndex] == null) continue;

            int childCount = m_ReelParents[reelIndex].childCount;
            if (childCount == 0) continue;

            int randomIconNumber = Random.Range(0, childCount);
            StopAtIcon(reelIndex, randomIconNumber);
        }
    }

    public void StopAtIcon(int reelIndex, int iconNumber)
    {
        if (reelIndex < 0 || reelIndex >= m_ReelParents.Length) return;
        if (m_ReelParents[reelIndex] == null) return;

        int childCount = m_ReelParents[reelIndex].childCount;
        if (iconNumber < 0 || iconNumber >= childCount) return;

        m_IsStopping[reelIndex] = true;
        m_TargetIconNumbers[reelIndex] = iconNumber;
        m_StopTimer[reelIndex] = 0f;
        m_StopDelayTimer[reelIndex] = 0f;
        m_InitialStopSpeed[reelIndex] = m_RotationSpeed;
        m_IsDelayComplete[reelIndex] = false;
    }

    public void StartSpin()
    {
        AudioManager.Instance.PlaySE(SeType.SlotSpinStart);
        AudioManager.Instance.StartSlotSpinLoopSE();
        m_ResultVfx?.BeginSpin();
        if (m_ChildAngles == null || m_IsStopping == null)
        {
            InitializeAngles();
            InitializeStopVariables();
        }

        m_IsSpinning = true;
        m_TotalPayout = 0;
        ResetAllBorders();

        if (m_IsStopping != null)
        {
            for (int i = 0; i < m_IsStopping.Length; i++)
            {
                m_IsStopping[i] = false;
                m_IsStopped[i] = false;
                m_IsDelayComplete[i] = false;
                m_StopDelayTimer[i] = 0f;
                m_StopTimer[i] = 0f;
            }
        }
    }

    public void ArrangeChildrenInArc()
    {
        if (m_ReelParents == null || m_ReelParents.Length == 0) return;

        for (int reelIndex = 0; reelIndex < m_ReelParents.Length; reelIndex++)
        {
            if (m_ReelParents[reelIndex] == null) continue;

            int childCount = m_ReelParents[reelIndex].childCount;
            if (childCount == 0) continue;

            float totalArcAngle = Mathf.Min(m_ArcAngle, m_Spacing * (childCount - 1));
            float startAngle = -totalArcAngle / 2f;

            for (int i = 0; i < childCount; i++)
            {
                Transform child = m_ReelParents[reelIndex].GetChild(i);
                float angle = startAngle + (i * m_Spacing);
                UpdateChildTransform(child, angle);
            }
        }
    }

    void UpdateChildTransform(Transform child, float angle)
    {
        float angleRad = angle * Mathf.Deg2Rad;

        Vector3 position = new Vector3(
            0f,
            Mathf.Sin(angleRad) * m_Radius,
            Mathf.Cos(angleRad) * m_Radius
        );

        child.localPosition = position;

        Vector3 localDirection = position.normalized;
        if (localDirection != Vector3.zero)
        {
            child.localRotation = Quaternion.LookRotation(-localDirection);
        }
    }

    void CheckPaylineRealtime()
    {
        if (m_ReelIcons == null || m_IsStopped == null) return;

        ResetAllBorders();

        int stoppedCount = 0;
        for (int i = 0; i < m_IsStopped.Length; i++)
        {
            if (m_IsStopped[i]) stoppedCount++;
        }

        if (stoppedCount < 2) return;

        System.Collections.Generic.List<PaylineInfo> potentialPaylines = new System.Collections.Generic.List<PaylineInfo>();

        CheckHorizontalLines(potentialPaylines, stoppedCount);
        CheckDiagonalLines(potentialPaylines, stoppedCount);

        foreach (var payline in potentialPaylines)
        {
            int borderType = payline.IsComplete ? BORDER_TYPE_GRADIENT : BORDER_TYPE_SOLID;

            foreach (var pos in payline.Positions)
            {
                if (pos.reelIndex < m_ReelIcons.Length && pos.iconIndex < m_ReelIcons[pos.reelIndex].Length)
                {
                    m_ReelIcons[pos.reelIndex][pos.iconIndex]?.SetBorderType(borderType);
                }
            }
        }

        if (stoppedCount == 2)
        {
            if (potentialPaylines.Count > 0)
                BeginSlotReachPresentation(potentialPaylines);
        }
        else if (stoppedCount == m_ReelParents.Length)
        {
            CalculateFinalPayout(potentialPaylines).Forget();
        }
    }

    void CheckHorizontalLines(System.Collections.Generic.List<PaylineInfo> paylines, int stoppedCount)
    {
        // 最初に停止したリールを基準行の参照元とする
        int firstStoppedReel = -1;
        for (int i = 0; i < m_ReelParents.Length; i++)
        {
            if (m_IsStopped[i]) { firstStoppedReel = i; break; }
        }
        if (firstStoppedReel < 0) return;

        int centerTarget = m_TargetIconNumbers[firstStoppedReel];
        int[] rowOffsets = { -1, 0, 1 }; // 上・中・下

        foreach (int offset in rowOffsets)
        {
            PaylineInfo payline = new PaylineInfo();
            ReelIconData firstIcon = null;
            bool allMatch = true;

            for (int reelIndex = 0; reelIndex < m_ReelParents.Length; reelIndex++)
            {
                // 未停止リールはスキップ（リーチ判定では無視）
                if (!m_IsStopped[reelIndex]) continue;

                int center = m_TargetIconNumbers[reelIndex];
                int targetRow = offset == -1 ? GetUpperIndex(center) :
                                offset == 1  ? GetLowerIndex(center) : center;

                ReelIconData currentIcon = m_ReelIcons[reelIndex][targetRow]?.GetIconData();

                if (firstIcon == null)
                {
                    firstIcon = currentIcon;
                }
                else if (currentIcon == null || currentIcon.IconID != firstIcon.IconID)
                {
                    allMatch = false;
                    break;
                }

                payline.Positions.Add((reelIndex, targetRow));
            }

            if (allMatch && firstIcon != null && payline.Positions.Count >= 2)
            {
                payline.IconData = firstIcon;
                payline.IsComplete = (stoppedCount == m_ReelParents.Length);
                paylines.Add(payline);
            }
        }
    }

    void CheckDiagonalLines(System.Collections.Generic.List<PaylineInfo> paylines, int stoppedCount)
    {
        // 斜めは3リール固定（上→中→下 / 下→中→上）
        int[][] diagonalPatterns = new int[][]
        {
            new int[] { 0, 1, 2 },
            new int[] { 2, 1, 0 }
        };

        foreach (var pattern in diagonalPatterns)
        {
            PaylineInfo payline = new PaylineInfo();
            ReelIconData firstIcon = null;
            bool allMatch = true;

            for (int reelIndex = 0; reelIndex < m_ReelParents.Length; reelIndex++)
            {
                // 未停止リールはスキップ（リーチ判定では無視）
                if (!m_IsStopped[reelIndex]) continue;

                int rowOffset = pattern[reelIndex];
                int targetRow = m_TargetIconNumbers[reelIndex];

                if (rowOffset == 0)
                    targetRow = GetUpperIndex(targetRow);
                else if (rowOffset == 2)
                    targetRow = GetLowerIndex(targetRow);

                ReelIconData currentIcon = m_ReelIcons[reelIndex][targetRow]?.GetIconData();

                if (firstIcon == null)
                {
                    firstIcon = currentIcon;
                }
                else if (currentIcon == null || currentIcon.IconID != firstIcon.IconID)
                {
                    allMatch = false;
                    break;
                }

                payline.Positions.Add((reelIndex, targetRow));
            }

            if (allMatch && firstIcon != null && payline.Positions.Count >= 2)
            {
                payline.IconData = firstIcon;
                payline.IsComplete = (stoppedCount == m_ReelParents.Length);
                paylines.Add(payline);
            }
        }
    }

    async UniTask CalculateFinalPayout(System.Collections.Generic.List<PaylineInfo> paylines)
    {
        // ⚠️ 卓に居ないときは精算してはならない。ReleaseObjectAsync はリールの停止状態を
        //    落とすが、それは今回入れた対処であって、それ以前は Update() が離席後も減速を
        //    回し続け、最後の1本が止まった瞬間にここへ到達していた。素通しにすると
        //    「離席で返した賭け金」を元手に配当が付き、賭け金＋配当の二重取りになる。
        //    m_onSlotMode を false にするのは ReleaseObjectAsync だけで、そこは同じ同期区間で
        //    返金まで済ませている。したがってここへ来た時点で賭け金は返済済みであり、
        //    弾くだけでよい（返金の心配は要らない）。
        if (!m_onSlotMode) return;

        // 精算に到達した＝この回の賭け金は消費された。返金対象から外す。
        m_PendingBetAmount = 0;

        m_TotalPayout = 0;
        float totalMultiplier = 0f;

        var completePaylines = paylines.FindAll(p => p.IsComplete && p.Positions.Count == m_ReelParents.Length);

        foreach (var payline in completePaylines)
        {
            if (payline.IconData != null)
            {
                int linePayout = Mathf.FloorToInt(m_CurrentBetAmount * payline.IconData.Multiplier);
                m_TotalPayout += linePayout;
                totalMultiplier += payline.IconData.Multiplier;

                Debug.Log($"[SlotCtrl] ペイライン成立！アイコン: {payline.IconData.IconID}, 倍率: {payline.IconData.Multiplier}x, 配当: {linePayout} チップ");
            }
        }

        if (m_TotalPayout > 0)
        {
            AudioManager.Instance.PlaySE(SeType.SlotWinPayout);

            PlaySlotWinPresentation(completePaylines, totalMultiplier);

            m_PlayerData.StarChip += m_TotalPayout;
            SpaceCasino.UI.TutorialCasino.Settled(this, m_TotalPayout > m_CurrentBetAmount);
            await CameraManager.Instance.ModelUICameraCtrl.SetCurrentChipsHeldValue();
            Debug.Log($"[SlotCtrl] 合計配当: {m_TotalPayout} チップ獲得！");
        }
        else
        {
            m_ResultVfx?.ResolveReachMiss();
            Debug.Log("[SlotCtrl] 配当なし");
        }

        m_StartReel = false;
        CameraManager.Instance.UICanvasCtrl.PresentCasinoRoundResult(this,
            SpaceCasino.Casino.Result.CasinoRoundResult.FromSettlement(
                SpaceCasino.Casino.Result.CasinoGameKind.Slot,
                m_TotalPayout > 0 ? SpaceCasino.Casino.Result.CasinoResultOutcome.Win : SpaceCasino.Casino.Result.CasinoResultOutcome.Lose,
                m_CurrentBetAmount, m_TotalPayout, m_PlayerData.StarChip,
                SpaceCasino.Casino.Result.CasinoResultReason.SlotLines, completePaylines.Count),
            leave: ReleaseObject);
        if (m_PlayerData.StarChip > 0) SetupBetButtons();

        m_EscapeAction.Enable();
        CameraManager.Instance.UICanvasCtrl.ShowCancelPanel(m_ReleaseEvent).AttachExternalCancellation(m_LinkedToken).Forget();
    }

    /// <summary>
    /// 暫定ペイラインをワールド座標へ変換し、実在する候補だけをリーチとして通知する。
    /// </summary>
    void BeginSlotReachPresentation(System.Collections.Generic.List<PaylineInfo> potentialPaylines)
    {
        if (m_ResultVfx == null || potentialPaylines == null || potentialPaylines.Count == 0)
            return;

        ReelIconData primaryIcon = SelectPrimaryPresentationIcon(potentialPaylines);
        var paylinePoints = BuildPaylineWorldPoints(potentialPaylines, extendToRemainingReel: true);
        int remainingReel = System.Array.FindIndex(m_IsStopped, stopped => !stopped);
        if (primaryIcon != null && paylinePoints.Count > 0)
            m_ResultVfx.BeginReach(primaryIcon, paylinePoints, remainingReel);
    }

    /// <summary>成立した全ラインと重複のない当選アイコンを当選演出へ渡す。</summary>
    void PlaySlotWinPresentation(System.Collections.Generic.List<PaylineInfo> completePaylines, float totalMultiplier)
    {
        if (m_ResultVfx == null || completePaylines == null || completePaylines.Count == 0)
            return;

        ReelIconData primaryIcon = SelectPrimaryPresentationIcon(completePaylines);
        var paylinePoints = BuildPaylineWorldPoints(completePaylines, extendToRemainingReel: false);
        var winningIcons = new System.Collections.Generic.List<Transform>();
        var uniqueIcons = new System.Collections.Generic.HashSet<Transform>();

        foreach (PaylineInfo payline in completePaylines)
        {
            foreach (var pos in payline.Positions)
            {
                if (!TryGetReelIcon(pos.reelIndex, pos.iconIndex, out ReelIcon icon))
                    continue;

                Transform iconTransform = icon.transform;
                if (uniqueIcons.Add(iconTransform))
                    winningIcons.Add(iconTransform);
            }
        }

        if (primaryIcon == null || paylinePoints.Count == 0)
            return;

        var context = new SpaceCasino.Casino.Result.SlotWinPresentationContext(
            primaryIcon,
            paylinePoints,
            winningIcons,
            totalMultiplier);
        m_ResultVfx.PlayWinAsync(context, m_LinkedToken).Forget();
    }

    System.Collections.Generic.List<System.Collections.Generic.IReadOnlyList<Vector3>> BuildPaylineWorldPoints(
        System.Collections.Generic.List<PaylineInfo> paylines,
        bool extendToRemainingReel)
    {
        var paylinePoints =
            new System.Collections.Generic.List<System.Collections.Generic.IReadOnlyList<Vector3>>(paylines.Count);

        foreach (PaylineInfo payline in paylines)
        {
            var points = new System.Collections.Generic.List<Vector3>(payline.Positions.Count);
            var reelIndices = new System.Collections.Generic.List<int>(payline.Positions.Count);
            foreach (var pos in payline.Positions)
            {
                if (!TryGetReelIcon(pos.reelIndex, pos.iconIndex, out ReelIcon icon))
                    continue;

                points.Add(icon.transform.position);
                reelIndices.Add(pos.reelIndex);
            }

            if (extendToRemainingReel && points.Count == 2 && m_ReelParents.Length == 3)
                ExtendReachPointsToRemainingReel(points, reelIndices);

            if (points.Count >= 2)
                paylinePoints.Add(points);
        }

        return paylinePoints;
    }

    static void ExtendReachPointsToRemainingReel(
        System.Collections.Generic.List<Vector3> points,
        System.Collections.Generic.List<int> reelIndices)
    {
        int firstReel = reelIndices[0];
        int secondReel = reelIndices[1];
        if (firstReel == secondReel)
            return;

        int missingReel = 3 - firstReel - secondReel;
        float interpolation = (float)(missingReel - firstReel) / (secondReel - firstReel);
        Vector3 missingPoint = Vector3.LerpUnclamped(points[0], points[1], interpolation);

        if (missingReel < firstReel)
        {
            points.Insert(0, missingPoint);
        }
        else if (missingReel > secondReel)
        {
            points.Add(missingPoint);
        }
        else
        {
            points.Insert(1, missingPoint);
        }
    }

    ReelIconData SelectPrimaryPresentationIcon(System.Collections.Generic.List<PaylineInfo> paylines)
    {
        ReelIconData primaryIcon = null;
        foreach (PaylineInfo payline in paylines)
        {
            ReelIconData candidate = payline.IconData;
            if (candidate == null)
                continue;

            if (primaryIcon == null || candidate.Multiplier > primaryIcon.Multiplier ||
                (Mathf.Approximately(candidate.Multiplier, primaryIcon.Multiplier) &&
                 (int)candidate.IconID < (int)primaryIcon.IconID))
            {
                primaryIcon = candidate;
            }
        }

        return primaryIcon;
    }

    bool TryGetReelIcon(int reelIndex, int iconIndex, out ReelIcon icon)
    {
        icon = null;
        if (m_ReelIcons == null || reelIndex < 0 || reelIndex >= m_ReelIcons.Length ||
            m_ReelIcons[reelIndex] == null || iconIndex < 0 || iconIndex >= m_ReelIcons[reelIndex].Length)
            return false;

        icon = m_ReelIcons[reelIndex][iconIndex];
        return icon != null;
    }

    void ResetAllBorders()
    {
        if (m_ReelIcons == null) return;

        for (int reelIndex = 0; reelIndex < m_ReelIcons.Length; reelIndex++)
        {
            if (m_ReelIcons[reelIndex] == null) continue;

            for (int i = 0; i < m_ReelIcons[reelIndex].Length; i++)
            {
                m_ReelIcons[reelIndex][i]?.ResetBorder();
            }
        }
    }

    int GetUpperIndex(int centerIndex)
    {
        int upperIndex = centerIndex - 1;
        if (upperIndex < 0)
            upperIndex = ICONS_PER_REEL - 1;
        return upperIndex;
    }

    int GetLowerIndex(int centerIndex)
    {
        int lowerIndex = centerIndex + 1;
        if (lowerIndex >= ICONS_PER_REEL)
            lowerIndex = 0;
        return lowerIndex;
    }

    // ====================================================================
    //  台ごとの当たりはずれ（変えるのは揃いやすさだけ。配当倍率には触らない）
    // ====================================================================

    /// <summary>
    /// このスピンを「揃えにいく」か「揃わないようにする」かを1回だけ決める。
    /// </summary>
    void DecideSpinLuckPlan()
    {
        m_SpinAssistWin = false;
        m_SpinBlockWin = false;

        SlotLuckTier tier = ResolveCurrentLuckTier();
        if (tier == null) return;

        // 補助と妨害は同時に立てない（同じ回に「揃えろ」と「潰せ」を同時指示することになるため）
        if (tier.WinAssistChance > 0f && Random.value < tier.WinAssistChance)
            m_SpinAssistWin = true;
        else if (tier.WinBlockChance > 0f && Random.value < tier.WinBlockChance)
            m_SpinBlockWin = true;

#if UNITY_EDITOR || SPACECASINO_DEBUG
        // ⚠️ プレイヤーには手がかりを一切出さない方針なので、ログもデバッグビルドの中に閉じる
        Debug.Log($"[SlotCtrl] 台の調子: {tier.Name}（補助 {m_SpinAssistWin} / 妨害 {m_SpinBlockWin}）");
#endif
    }

    /// <summary>いまの期間でこの台に割り当てられている段を返す。設定が無ければ null（＝素の乱数）。</summary>
    SlotLuckTier ResolveCurrentLuckTier()
    {
        if (m_LuckTiers == null || m_LuckTiers.Count == 0) return null;

        if (m_LuckMachineIndex < 0)
            m_LuckMachineIndex = SlotLuckDirector.Register(this);

        if (!SlotLuckDirector.TryGetSeat(m_LuckMachineIndex, m_LuckShufflePeriodMinutes, out int seat, out int machineCount))
            return null;

        return MapSeatToTier(seat, machineCount);
    }

    /// <summary>
    /// 並べ替え後の席番号を、この台自身の段テーブルへ写す。
    /// ⚠️ 写像は必ず台ごとに自分のテーブルで行うこと。割り当て役へテーブルを渡して向こうで写すと、
    ///    最初に問い合わせた台のテーブルが全台に効いてしまい、台ごとに設定を変えたときに黙って壊れる。
    /// 全台が同じテーブルなら、Weight の比率どおりの台数へ分かれる（端数は最大剰余法で配る）。
    /// </summary>
    SlotLuckTier MapSeatToTier(int seat, int machineCount)
    {
        if (machineCount <= 0) return null;

        // ⚠️ 按分は long で計算すること。Weight は Inspector から手で入る値なので、
        //    weight * machineCount を int で持つと桁あふれで符号が反転し、段割りが壊れる。
        //    上限で頭打ちにする案は「Weight 20万 : 10万」のような比率を 1:1 に潰すのでやめた。
        long totalWeight = 0;
        for (int i = 0; i < m_LuckTiers.Count; i++)
        {
            if (m_LuckTiers[i] == null) continue;
            totalWeight += Mathf.Max(0, m_LuckTiers[i].Weight);
        }

        // 重みが全部 0 なら先頭の段だけを使う（＝全台を素の乱数のままにもできる）
        if (totalWeight <= 0) return m_LuckTiers[0];

        m_LuckSeatCounts.Clear();
        m_LuckSeatRemainders.Clear();

        int assignedTotal = 0;
        for (int i = 0; i < m_LuckTiers.Count; i++)
        {
            long weight = m_LuckTiers[i] != null ? Mathf.Max(0, m_LuckTiers[i].Weight) : 0;
            int count = (int)(weight * machineCount / totalWeight);
            m_LuckSeatCounts.Add(count);
            m_LuckSeatRemainders.Add(weight * machineCount % totalWeight);
            assignedTotal += count;
        }

        // 端数の席は剰余の大きい段から1つずつ配る
        for (int leftover = machineCount - assignedTotal; leftover > 0; leftover--)
        {
            int bestIndex = -1;
            long bestRemainder = -1;
            for (int i = 0; i < m_LuckSeatRemainders.Count; i++)
            {
                if (m_LuckSeatRemainders[i] <= bestRemainder) continue;
                bestRemainder = m_LuckSeatRemainders[i];
                bestIndex = i;
            }

            if (bestIndex < 0) break;

            m_LuckSeatCounts[bestIndex]++;
            m_LuckSeatRemainders[bestIndex] = -1;
        }

        int cursor = 0;
        for (int i = 0; i < m_LuckTiers.Count; i++)
        {
            cursor += m_LuckSeatCounts[i];
            if (seat < cursor) return m_LuckTiers[i];
        }

        return m_LuckTiers[m_LuckTiers.Count - 1];
    }

    /// <summary>
    /// 停止キーが押されたリールを何番のアイコンで止めるかを決める。
    /// 素の挙動は「一様ランダム」で、台の調子による補正はここだけで効かせる。
    /// </summary>
    int ResolveStopIconNumber(int reelIndex)
    {
        if (SpaceCasino.UI.TutorialCasino.Owns(this) && m_TutorialIcon != null)
        {
            for (int i = 0; i < m_ReelParents[reelIndex].childCount; i++)
                if (GetReelIconData(reelIndex, i)?.IconID == m_TutorialIcon.IconID) return i;
        }
        if (m_ReelParents == null || reelIndex < 0 || reelIndex >= m_ReelParents.Length ||
            m_ReelParents[reelIndex] == null)
            return 0;

        int iconCount = m_ReelParents[reelIndex].childCount;
        if (iconCount <= 0) return 0;

#if UNITY_EDITOR || SPACECASINO_DEBUG
        // デバッグツールの強制指定は台の調子より優先する
        if (CasinoDebugState.TryGetForcedSlotStopIcon(reelIndex, iconCount, out int forcedIconNumber))
            return forcedIconNumber;
#endif

        if (m_SpinAssistWin && TryPickAssistedIconNumber(reelIndex, iconCount, out int assistedIconNumber))
            return assistedIconNumber;

        int iconNumber = Random.Range(0, iconCount);

        if (m_SpinBlockWin && TryPickBlockedIconNumber(reelIndex, iconCount, iconNumber, out int blockedIconNumber))
            return blockedIconNumber;

        return iconNumber;
    }

    /// <summary>
    /// 中央の横1本が揃う停止位置を選ぶ。
    /// ⚠️ 狙う絵柄は「既に停止指示が出ているリールの中央」に合わせること。
    ///    停止指示が出た時点で出目は確定しているので、m_IsStopped（減速し終わった）だけを見ると
    ///    減速中のリールを見落として別の絵柄を狙い、結局揃わなくなる。
    /// </summary>
    bool TryPickAssistedIconNumber(int reelIndex, int iconCount, out int iconNumber)
    {
        iconNumber = 0;

        ReelIconData targetIcon = ResolveAssistTargetIcon(reelIndex, iconCount);
        if (targetIcon == null) return false;

        m_LuckIconCandidates.Clear();
        for (int i = 0; i < iconCount; i++)
        {
            ReelIconData iconData = GetReelIconData(reelIndex, i);
            if (iconData != null && iconData.IconID == targetIcon.IconID)
                m_LuckIconCandidates.Add(i);
        }

        if (m_LuckIconCandidates.Count == 0) return false;

        iconNumber = m_LuckIconCandidates[Random.Range(0, m_LuckIconCandidates.Count)];
        return true;
    }

    /// <summary>揃えにいく絵柄を決める。既に出目が決まったリールがあればそれに合わせる。</summary>
    ReelIconData ResolveAssistTargetIcon(int reelIndex, int iconCount)
    {
        if (m_IsStopping != null && m_IsStopped != null && m_TargetIconNumbers != null)
        {
            for (int r = 0; r < m_ReelParents.Length; r++)
            {
                if (r >= m_IsStopping.Length || r >= m_IsStopped.Length) break;
                if (!m_IsStopping[r] && !m_IsStopped[r]) continue;

                ReelIconData decidedIcon = GetReelIconData(r, m_TargetIconNumbers[r]);
                if (decidedIcon != null) return decidedIcon;
            }
        }

        // まだどのリールも決まっていない。このリールの停止位置を素で引いて、その絵柄を狙う
        // （絵柄ごとの枚数差がそのまま重みになるので、揃う絵柄の偏りは素の抽選と同じになる）
        return GetReelIconData(reelIndex, Random.Range(0, iconCount));
    }

    /// <summary>
    /// 揃ってしまう停止位置を、揃わない停止位置へ差し替える。
    /// ⚠️ 効かせるのは最後の1本だけ。他に未確定のリールが残っている段階では、
    ///    その後の停止位置しだいで結果が変わるので潰しようがない。
    /// </summary>
    bool TryPickBlockedIconNumber(int reelIndex, int iconCount, int naturalIconNumber, out int iconNumber)
    {
        iconNumber = naturalIconNumber;

        if (CountUndecidedReels() > 1) return false;
        if (!WouldCompleteAnyPayline(reelIndex, naturalIconNumber)) return false;

        m_LuckIconCandidates.Clear();
        for (int i = 0; i < iconCount; i++)
        {
            if (i == naturalIconNumber) continue;
            if (WouldCompleteAnyPayline(reelIndex, i)) continue;
            m_LuckIconCandidates.Add(i);
        }

        // どこで止めても揃うなら諦めて素の出目のままにする
        if (m_LuckIconCandidates.Count == 0) return false;

        iconNumber = m_LuckIconCandidates[Random.Range(0, m_LuckIconCandidates.Count)];
        return true;
    }

    /// <summary>まだ停止指示が出ていないリールの数。</summary>
    int CountUndecidedReels()
    {
        if (m_IsStopping == null || m_IsStopped == null) return 0;

        int count = 0;
        for (int r = 0; r < m_ReelParents.Length; r++)
        {
            if (r >= m_IsStopping.Length || r >= m_IsStopped.Length) break;
            if (!m_IsStopping[r] && !m_IsStopped[r]) count++;
        }

        return count;
    }

    /// <summary>
    /// 指定リールを <paramref name="candidateIconNumber"/> で止めたとき、ペイラインが1本でも成立するか。
    /// ⚠️ 判定の形は <see cref="CheckHorizontalLines"/> / <see cref="CheckDiagonalLines"/> と揃えること。
    ///    片方だけ直すと「潰したはずなのに配当が付く」ことになる。
    /// </summary>
    bool WouldCompleteAnyPayline(int reelIndex, int candidateIconNumber)
    {
        int reelCount = m_ReelParents.Length;
        if (reelCount <= 0 || m_TargetIconNumbers == null) return false;

        // 横3本（上・中・下）
        for (int offset = -1; offset <= 1; offset++)
        {
            if (IsLineComplete(reelCount, reelIndex, candidateIconNumber, offset, null)) return true;
        }

        // 斜め2本。本家の判定と同じく3リール固定
        if (reelCount == 3)
        {
            foreach (int[] pattern in s_DiagonalPatterns)
            {
                if (IsLineComplete(reelCount, reelIndex, candidateIconNumber, 0, pattern)) return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 1本ぶんの成立判定。<paramref name="pattern"/> が null なら横ライン（offset: -1 上 / 0 中 / 1 下）、
    /// null でなければ斜めライン（本家と同じく 0 が上・2 が下・それ以外は中央）。
    /// </summary>
    bool IsLineComplete(int reelCount, int reelIndex, int candidateIconNumber, int offset, int[] pattern)
    {
        ReelIconData firstIcon = null;

        for (int r = 0; r < reelCount; r++)
        {
            int center = r == reelIndex ? candidateIconNumber : m_TargetIconNumbers[r];

            int row;
            if (pattern != null)
            {
                int rowOffset = pattern[r];
                row = rowOffset == 0 ? GetUpperIndex(center)
                    : rowOffset == 2 ? GetLowerIndex(center)
                    : center;
            }
            else
            {
                row = offset == -1 ? GetUpperIndex(center)
                    : offset == 1 ? GetLowerIndex(center)
                    : center;
            }

            ReelIconData iconData = GetReelIconData(r, row);
            if (iconData == null) return false;

            if (firstIcon == null) firstIcon = iconData;
            else if (iconData.IconID != firstIcon.IconID) return false;
        }

        return firstIcon != null;
    }

    ReelIconData GetReelIconData(int reelIndex, int iconIndex)
    {
        if (m_ReelIcons == null || reelIndex < 0 || reelIndex >= m_ReelIcons.Length) return null;

        ReelIcon[] icons = m_ReelIcons[reelIndex];
        if (icons == null || iconIndex < 0 || iconIndex >= icons.Length) return null;

        return icons[iconIndex]?.GetIconData();
    }

    // 斜めラインの形。CheckDiagonalLines と同じ並びにしておくこと
    static readonly int[][] s_DiagonalPatterns =
    {
        new[] { 0, 1, 2 },
        new[] { 2, 1, 0 },
    };

    class PaylineInfo
    {
        public System.Collections.Generic.List<(int reelIndex, int iconIndex)> Positions = new System.Collections.Generic.List<(int, int)>();
        public ReelIconData IconData;
        public bool IsComplete;
    }

    /// <summary>
    /// 停止指示がまだ出ていない（回転中の）リールが残っているかを返す。
    /// キーUIのアクティブ状態はフェード演出中も true になるため、ループ条件には使わないこと。
    /// </summary>
    bool AnyReelAwaitingStopInput()
    {
        if (m_IsStopping == null || m_IsStopped == null)
            return false;

        for (int i = 0; i < m_IsStopping.Length; i++)
        {
            if (!m_IsStopping[i] && !m_IsStopped[i])
                return true;
        }
        return false;
    }

    async UniTask PressButton()
    {
        if (!m_onSlotMode) return;
        if (m_StartReel) return;

        if (m_PlayerData == null || m_PlayerData.StarChip <= 0)
        {
            Debug.Log("[SlotCtrl] チップが不足しているため、スピンできません。");
            return;
        }

        // 控除に成功した回だけ 0 以外になる。finally はこれを見て「自分の賭け金か」を判定する。
        int spinGeneration = 0;

        try
        {
            var slot = CameraManager.Instance.ModelUICameraCtrl.Slot;
            for (int i = 0; i < slot.BetButtons.Length; i++)
            {
                var betButton = slot.BetButtons[i];
                /*
                EventTrigger.Entry ent = betButton.Et.triggers.Find(e => e.eventID == EventTriggerType.PointerClick);
                ent.callback.RemoveAllListeners();
                */
                betButton.Et.triggers.RemoveAll(e => e.eventID == EventTriggerType.PointerClick);
            }

            if (SpaceCasino.UI.TutorialCasino.Owns(this)) slot.CurrentBetPercentageIndex = 0;
            float percentage = ModelUICameraCtrl.SlotUI.BetPercentages[slot.CurrentBetPercentageIndex];
            m_CurrentBetAmount = Mathf.FloorToInt(m_PlayerData.StarChip * percentage);

            if (m_CurrentBetAmount <= 0)
            {
                Debug.Log("[SlotCtrl] 賭け金が0のため、スピンできません。");
                return;
            }

            m_PlayerData.StarChip -= m_CurrentBetAmount;
            m_BetUiBusy = true;
            CameraManager.Instance.UICanvasCtrl.ClearCasinoRoundResult(this);
            SpaceCasino.UI.TutorialCasino.Paid(this, m_CurrentBetAmount);
            // 控除した瞬間から「未精算」として持つ。ここから精算に到達するまでの
            // どの抜け方（キャンセル・早期 return・離席）でも返金できるようにする。
            m_PendingBetAmount = m_CurrentBetAmount;
            spinGeneration = ++m_SpinGeneration;
            await CameraManager.Instance.ModelUICameraCtrl.SetCurrentChipsHeldValue();
            Debug.Log($"[SlotCtrl] 賭け金 {m_CurrentBetAmount} チップを支払いました。");

            m_CurrentIconSet = SelectRandomIconSet();
            if (m_CurrentIconSet == null)
            {
                // 控除より後の早期 return。返金は下の finally が行う。
                Debug.LogError("[SlotCtrl] アイコンセットの選択に失敗しました。");
                return;
            }

            AssignIconsToReels();
            if (SpaceCasino.UI.TutorialCasino.Owns(this) && !SelectTutorialIcon()) return;

            // 台の調子による補正はリールの絵柄が確定してから決める（狙う絵柄を選ぶため）
            DecideSpinLuckPlan();

            m_ButtonMeshR.material.SetFloat("_Toggle", 1f);
            m_StartReel = true;
            Transform keyUIParent = CameraManager.Instance.ModelUICameraCtrl.Slot.StopReelKeyUIParent.transform;

            await ShowButton(1);
            SetupStopReelKeyButtons();
            StartSpin();

            int keyCount = Mathf.Min(keyUIParent.childCount, s_ReelStopKeys.Length);

            while (AnyReelAwaitingStopInput())
            {
                m_IsClickTriggered = false;

                await UniTask.WaitUntil(() =>
                {
                    // クリックによるトリガー
                    if (m_IsClickTriggered)
                        return true;

                    // キーボード入力によるトリガー
                    if (TryReadReelStopInput(keyCount, out int stopIndex))
                    {
                        m_PressKeyNum = stopIndex;
                        return true;
                    }
                    return false;
                }, cancellationToken: m_LinkedToken);

                m_IsClickTriggered = false;

                int childIndex = m_PressKeyNum - 1;
                if (childIndex >= 0 && childIndex < keyUIParent.childCount)
                {
                    if (!m_IsStopping[childIndex] && !m_IsStopped[childIndex])
                    {
                        AudioManager.Instance.PlaySE(SeType.SlotReelStopInput);
                        m_ResultVfx?.PlayStopInput(childIndex);
                        int stopIconNumber = ResolveStopIconNumber(childIndex);
                        StopAtIcon(childIndex, stopIconNumber);
                        _ = HideStopReelKey(childIndex);
                    }
                }
                m_PressKeyNum = DEFAULT_KEY_NUM;
            }

            await UniTask.WaitUntil(() => !AnyReelStopping(), cancellationToken: m_LinkedToken);

            m_IsSpinning = false;
            m_ButtonMeshR.material.SetFloat("_Toggle", 0f);
            m_StartReel = false;
            AudioManager.Instance.StopSlotSpinLoopSE();
        }
        catch (OperationCanceledException)
        {
            Debug.Log("[SlotCtrl] PressButton がキャンセルされました。");
            m_IsSpinning = false;
            m_StartReel = false;
            AudioManager.Instance.StopSlotSpinLoopSE();
        }
        finally
        {
            // ⚠️ catch ではなく finally で返すこと。控除より後には
            //    キャンセル・早期 return・未 catch の例外（material や EventTrigger の
            //    null 参照）という3種類の抜け方があり、catch(OperationCanceledException)
            //    だけでは後ろ2つで賭け金が消える。
            // ⚠️ 世代を必ず渡すこと。渡さないと、精算済みの回の finally が
            //    「次の回の賭け金」を返してしまう（m_SpinGeneration の説明を参照）。
            if (spinGeneration != 0)
                RefundPendingBet("スピンが成立しなかった", spinGeneration);
        }
    }

    /// <summary>
    /// リールの停止進行状態を落とす。離席時に呼び、Update() の減速処理を止める。
    /// </summary>
    void ClearReelStopStates()
    {
        if (m_IsStopping != null)
        {
            for (int i = 0; i < m_IsStopping.Length; i++)
                m_IsStopping[i] = false;
        }

        if (m_IsStopped != null)
        {
            for (int i = 0; i < m_IsStopped.Length; i++)
                m_IsStopped[i] = false;
        }
    }

    /// <summary>
    /// 未精算の賭け金があれば返す。無ければ何もしない。
    /// 精算に到達した時点で <see cref="CalculateFinalPayout"/> が 0 にするので、
    /// 当たり判定を通った回のぶんを二重に返すことはない。
    /// </summary>
    void RefundPendingBet(string reason, int spinGeneration = 0)
    {
        if (m_PendingBetAmount <= 0) return;

        // ⚠️ 世代を指定して呼ばれたのに台帳の世代と食い違う場合は、自分の回はすでに精算済みで、
        //    いま載っているのは次の回の賭け金である。返すと次のスピンが無料になる。
        //    離席・破棄からの呼び出しは世代を指定しない（そのとき載っている分をそのまま返す）。
        if (spinGeneration != 0 && spinGeneration != m_SpinGeneration) return;

        int refund = m_PendingBetAmount;

        // ⚠️ 返せないうちに台帳を 0 にしないこと。0 にしてから失敗すると、
        //    「返せなかった」とログに書きながら未精算額だけが消え、後から救済できない。
        if (m_PlayerData == null)
        {
            Debug.LogError($"[SlotCtrl] 返金先の CharaSO が無いため {refund} チップを返せません（{reason}）。");
            return;
        }

        m_PendingBetAmount = 0;
        if (!SpaceCasino.UI.TutorialCasino.Cancel(this)) m_PlayerData.StarChip += refund;
        Debug.Log($"[SlotCtrl] 未精算の賭け金 {refund} チップを返金しました（{reason}）。");

        // 卓に残る経路（アイコンセット取得失敗など）では、返しただけでは手持ち表示が
        // 控除後のまま残る。離席後は UI ごと消えるので更新しない。
        if (m_onSlotMode)
        {
            SetupBetButtons();
            CameraManager.Instance?.ModelUICameraCtrl?.SetCurrentChipsHeldValue().Forget();
        }
    }

    bool TryReadReelStopInput(int keyCount, out int stopIndex)
    {
        stopIndex = DEFAULT_KEY_NUM;

        if (TryReadKeyboardReelStopInput(keyCount, out stopIndex))
            return true;

        return TryReadGamepadReelStopInput(keyCount, out stopIndex);
    }

    bool TryReadKeyboardReelStopInput(int keyCount, out int stopIndex)
    {
        stopIndex = DEFAULT_KEY_NUM;

        if (Keyboard.current == null)
            return false;

        for (int i = 0; i < keyCount && i < s_ReelStopKeys.Length; i++)
        {
            if (Keyboard.current[s_ReelStopKeys[i]].wasPressedThisFrame)
            {
                stopIndex = i + 1;
                return true;
            }
        }

        return false;
    }

    bool TryReadGamepadReelStopInput(int keyCount, out int stopIndex)
    {
        stopIndex = DEFAULT_KEY_NUM;
        Gamepad gamepad = Gamepad.current;
        if (gamepad == null)
            return false;

        for (int i = 0; i < keyCount; i++)
        {
            ButtonControl button = GetGamepadReelStopButton(gamepad, i);
            if (button != null && button.wasPressedThisFrame)
            {
                stopIndex = i + 1;
                return true;
            }
        }

        return false;
    }

    ButtonControl GetGamepadReelStopButton(Gamepad gamepad, int zeroBasedIndex)
    {
        switch (zeroBasedIndex)
        {
            case 0:
                return gamepad.buttonSouth;
            case 1:
                return gamepad.buttonEast;
            case 2:
                return gamepad.buttonWest;
            case 3:
                return gamepad.buttonNorth;
            case 4:
                return gamepad.leftShoulder;
            case 5:
                return gamepad.rightShoulder;
            case 6:
                return gamepad.dpad.left;
            case 7:
                return gamepad.dpad.up;
            case 8:
                return gamepad.dpad.right;
            default:
                return null;
        }
    }

    bool HasActiveChild(Transform parent)
    {
        for (int i = 0; i < parent.childCount; i++)
        {
            if (parent.GetChild(i).gameObject.activeSelf) return true;
        }
        return false;
    }
}

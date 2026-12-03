using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public sealed class ChinchiroView : MonoBehaviour
{
    [Serializable]
    public sealed class SeatAnchor
    {
        [Tooltip("この席のチップ移動データの基準位置")]
        public Transform ChipAnchor;
    }

    [Serializable]
    public struct DiceFace
    {
        [Tooltip("ダイスTransform基準の面法線")]
        public Vector3 LocalNormal;
        [Tooltip("この面が上を向いたときの出目")]
        [Range(1, 6)] public int Value;

        public DiceFace(Vector3 localNormal, int value)
        {
            LocalNormal = localNormal;
            Value = value;
        }
    }

    [SerializeField, Tooltip("Bowl本体のTransform")]
    Transform m_DiceRoot;
    [SerializeField, Tooltip("3個のダイスの親Transform")]
    Transform m_DiceParent;
    [SerializeField, Tooltip("Bowl本体を物理移動するRigidbody")]
    Rigidbody m_BowlRigidbody;
    [SerializeField, Tooltip("ダイス接地判定に使用するTatamiのCollider")]
    Collider m_TatamiCollider;
    [SerializeField, Tooltip("固定配置する3個のダイスTransform")]
    Transform[] m_Dice = new Transform[3];
    [SerializeField, Tooltip("各ダイスTransformに対応するRigidbody")]
    Rigidbody[] m_DiceRigidbodies = new Rigidbody[3];
    [SerializeField, Tooltip("各ダイスTransformに対応するCollider")]
    Collider[] m_DiceColliders = new Collider[3];
    [SerializeField, Tooltip("ポットへのチップ移動データの基準位置")]
    Transform m_PotAnchor;
    [SerializeField, Tooltip("親NPCへのチップ移動データの基準位置")]
    Transform m_DealerChipAnchor;
    [SerializeField, Tooltip("子4人のチップ移動基準となる席アンカー")]
    SeatAnchor[] m_SeatAnchors = new SeatAnchor[4];
    [SerializeField, Min(0.01f), Tooltip("Bowlを結果表示位置まで上げる高さ")]
    float m_BowlLiftHeight = 1.4f;
    [SerializeField, Min(0.01f), Tooltip("Bowlを上昇させる秒数")]
    float m_BowlLiftDuration = 0.35f;
    [SerializeField, Min(0.01f), Tooltip("Bowlを上下反転させる秒数")]
    float m_BowlFlipDuration = 0.25f;
    [SerializeField, Min(0.01f), Tooltip("Bowl上昇後に出目判定まで待機する秒数")]
    float m_DiceResultSettleDuration = 0.35f;
    [SerializeField, Min(0.01f), Tooltip("ダイスをBowlへ投入する秒数")]
    float m_DiceInsertDuration = 0.4f;
    [SerializeField, Min(0f), Tooltip("ダイス投入軌道の高さ")]
    float m_DiceInsertArcHeight = 0.9f;
    [SerializeField, Min(0f), Tooltip("各ダイス投入開始の時間差")]
    float m_DiceInsertStagger = 0.08f;
    [SerializeField, Tooltip("Bowl内でダイスを投入する中心のローカル座標")]
    Vector3 m_DiceInsertTargetLocalCenter = new Vector3(0f, 0.1f, 0f);
    [SerializeField, Min(0f), Tooltip("Bowl内に投入するダイスの散らばり半径")]
    float m_DiceInsertTargetSpreadRadius = 0.1f;
    [SerializeField, Tooltip("再戦開始前にBowl外へ待機させるダイスのローカル座標")]
    Vector3[] m_NextRoundDiceStagingLocalPositions =
    {
        new Vector3(-0.55f, 0.15f, -0.2f),
        new Vector3(0.55f, 0.15f, -0.2f),
        new Vector3(0f, 0.15f, 0.55f),
    };
    [SerializeField, Min(0f), Tooltip("再戦時にBowlを初期位置へ戻す秒数")]
    float m_NextRoundBowlResetDuration = 0.25f;
    [SerializeField, Min(0f), Tooltip("Bowl外へ退避したダイスを見せる秒数")]
    float m_NextRoundDiceStagingDuration = 0.25f;
    [SerializeField, Min(0.01f), Tooltip("Bowlをダイスへかぶせる秒数")]
    float m_BowlFallDuration = 0.22f;
    [SerializeField, Min(0.01f), Tooltip("Bowl全体を揺らす合計秒数")]
    float m_BowlShakeDuration = 0.85f;
    [SerializeField, Min(0f), Tooltip("Bowl揺れのX方向最大距離")]
    float m_BowlShakeDistanceX = 0.18f;
    [SerializeField, Min(0f), Tooltip("Bowl揺れのZ方向最大距離")]
    float m_BowlShakeDistanceZ = 0.18f;
    [SerializeField, Min(1), Tooltip("Bowl揺れの分割回数")]
    int m_BowlShakeCount = 12;
    [SerializeField, Min(0f), Tooltip("Bowl揺れの左右回転（Yaw）最大角度。ダイスを転がす主成分")]
    float m_BowlShakeYawDegrees = 25f;
    [SerializeField, Min(0f), Tooltip(
        "Bowl揺れの傾き最大角度。Bowlの回転支点は畳面と同じ高さなので、傾けた分だけ片側の縁が畳へ沈む" +
        "（半径0.15mなら1度あたり約2.6mm）。縁の沈み込みが見えたらここを下げる")]
    float m_BowlShakeTiltDegrees = 3f;
    [SerializeField, Min(0f), Tooltip(
        "Bowl揺れで持ち上げる最大高さ（卓ローカル値。卓スケール0.3なら実寸はこの0.3倍）")]
    float m_BowlShakeLiftHeight = 0.015f;
    [SerializeField, Min(0f), Tooltip(
        "揺れ終了後、Bowlを被せたままダイスの静止を待つ最大秒数。0で待たない。" +
        "動いているうちにBowlを上げると、出目を読む時刻にまだ転がっていて表示と結果が食い違う")]
    float m_BowlShakeSettleTimeout = 0.8f;
    [SerializeField, Tooltip("Dynamic状態のダイスに重力を適用するか")]
    bool m_DiceUseGravity = true;
    float m_WorldGravityMagnitude;
    SpaceCasino.Network.ChinchiroNetworkBridge m_AudioBridge;
    bool CanPlayAudio => isActiveAndEnabled &&
        (m_AudioBridge == null || !m_AudioBridge.IsNetworkTable || m_AudioBridge.LocalSeatIndex >= 0);
    static ChinchiroView s_DiceRollAudioOwner;
    static ChinchiroView s_BowlScrapeAudioOwner;

    void OnDisable() => ReleaseLocalAudio();

    public void ReleaseLocalAudio()
    {
        StopOwnedDiceRollAudio();
        StopOwnedBowlScrapeAudio();
    }

    void StopOwnedDiceRollAudio()
    {
        if (s_DiceRollAudioOwner != this) return;
        s_DiceRollAudioOwner = null;
        AudioManager.Instance?.StopChinchiroDiceRollLoopSE();
    }

    void StopOwnedBowlScrapeAudio()
    {
        if (s_BowlScrapeAudioOwner != this) return;
        s_BowlScrapeAudioOwner = null;
        AudioManager.Instance?.StopChinchiroBowlScrapeLoopSE();
    }

    [SerializeField, Min(0.01f), Tooltip("Bowl内へ投入後に物理を安定させる秒数")]
    float m_DiceSettleDuration = 0.12f;
    [SerializeField, Min(0.01f), Tooltip("Bowl反転後にダイスを自然落下させる秒数")]
    float m_DiceDropPhysicsDuration = 0.65f;
    [SerializeField, Min(0f), Tooltip("ダイスをBowl真下へ寄せる加速度")]
    float m_DiceGatherAcceleration = 16f;
    [SerializeField, Min(0f), Tooltip("ダイス収束時の水平速度減衰")]
    float m_DiceGatherDamping = 5f;
    [SerializeField, Min(0.1f), Tooltip("ダイス収束時の水平最大速度")]
    float m_DiceGatherMaxPlanarSpeed = 2.5f;
    [SerializeField, Min(0.01f), Tooltip("ダイス収束を最低限継続する秒数")]
    float m_DiceGatherPhysicsDuration = 0.5f;
    [SerializeField, Min(0.01f), Tooltip("ダイス収束を待機する最大秒数。超過時は安全位置へ復帰する")]
    float m_DiceGatherTimeout = 2.5f;
    [SerializeField, Min(0.01f), Tooltip("Bowl真下と判定する水平半径")]
    float m_DiceGatherHorizontalRadius = 0.22f;
    [SerializeField, Min(0f), Tooltip(
        "ダイスが静止したとみなす速度(m/s)。速度の次元なので実寸バリアントでは縮尺 s 倍する")]
    float m_DiceRestLinearSpeed = 0.05f;
    [SerializeField, Min(0f), Tooltip(
        "ダイスが静止したとみなす角速度(rad/s)。角速度は相似則で不変なのでスケールしない")]
    float m_DiceRestAngularSpeed = 0.5f;
    [SerializeField, Min(0f), Tooltip("Tatami上面からダイス底面まで許容する距離")]
    float m_DiceGroundDistanceTolerance = 0.03f;
    [SerializeField, Min(0.01f), Tooltip("収束タイムアウト時にダイスを安全復帰させる散らばり半径")]
    float m_DiceGatherRecoverySpread = 0.08f;
    [SerializeField, Min(0.01f), Tooltip("ダイス転がりループSEが最大音量になる角速度（rad/s）")]
    float m_DiceRollLoopMaxAngularSpeed = 20f;
    [SerializeField, Min(0.01f), Tooltip("ダイス衝突SEが最大音量になる相対速度（m/s）")]
    float m_DiceImpactMaxRelativeSpeed = 3f;
    [SerializeField, Min(0f), Tooltip("これ未満の相対速度の衝突はSEを鳴らさない（m/s）")]
    float m_DiceImpactMinRelativeSpeed = 0.3f;
    [SerializeField, Tooltip("ローカル面法線と出目の対応表")]
    DiceFace[] m_DiceFaces =
    {
        new DiceFace(Vector3.up, 1),
        new DiceFace(Vector3.down, 6),
        new DiceFace(Vector3.forward, 2),
        new DiceFace(Vector3.back, 5),
        new DiceFace(Vector3.right, 3),
        new DiceFace(Vector3.left, 4),
    };
    [SerializeField, Tooltip("進行状態変更時に進行状態の数値を通知するイベント")]
    UnityEvent<int> m_OnStateChanged;
    [SerializeField, Tooltip("手番開始時に席番号を通知するイベント")]
    UnityEvent<int> m_OnTurnStarted;
    [SerializeField, Tooltip("ローカルプレイヤーへ最大ベット額を通知するイベント")]
    UnityEvent<int> m_OnBetRequested;
    [SerializeField, Tooltip("親NPCの論理スロット番号を通知するイベント")]
    UnityEvent<int> m_OnDealerSelected;
    [SerializeField, Tooltip("ローカルプレイヤーへロール確認を通知するイベント")]
    UnityEvent m_OnRollRequested;

    UniTaskCompletionSource<int> m_BetTcs;
    Rigidbody[] m_BowlColliderRigidbodies;
    ChinchiroDiceImpactRelay[] m_DiceImpactRelays;
    Vector3[] m_BowlColliderLocalPositions;
    Quaternion[] m_BowlColliderLocalRotations;
    Collider[] m_BowlColliders;
    bool[] m_BowlColliderInitialEnabledStates;
    Vector3[] m_DiceInitialLocalPositions;
    Quaternion[] m_DiceInitialLocalRotations;
    Vector3 m_BowlInitialLocalPosition;
    Quaternion m_BowlInitialLocalRotation;
    bool m_HasCachedDiceState;
    bool m_IsBowlRevealed;
    bool m_IsDiceRollPlaybackActive;
    float m_DiceRollPlaybackSpeed = 1f;
    readonly List<Tween> m_DiceRollPlaybackTweens = new List<Tween>();
    readonly List<Tween> m_PresentationTweens = new List<Tween>();
    bool m_IsBetInputOpen;

    void Log(string message)
    {
        Debug.Log($"[Chinchiro] {message}", this);
    }

    void Awake()
    {
        m_WorldGravityMagnitude = Physics.gravity.magnitude;
        m_AudioBridge = GetComponentInParent<SpaceCasino.Network.ChinchiroNetworkBridge>();
        CacheDiceState();
        ResetDicePresentation();
    }

    public UniTask WaitForBetInputClosedAsync(CancellationToken cancellationToken)
    {
        return UniTask.WaitUntil(() => !m_IsBetInputOpen, cancellationToken: cancellationToken);
    }

    void OnDrawGizmos()
    {
        if (!TryGetGatherTargetOnTatami(out Vector3 target))
            return;

        // 判定と同じく卓の上方向基準で描く（ワールド軸で描くと傾いた卓で判定範囲とズレる）
        Vector3 up = PhysicsUp;
        float height = Mathf.Max(m_DiceGroundDistanceTolerance, 0.005f);
        Gizmos.color = new Color(0f, 0.8f, 1f, 0.8f);
        DrawWireCylinder(target, up, m_DiceGatherHorizontalRadius, height);
        if (m_Dice == null)
            return;

        float radiusSqr = m_DiceGatherHorizontalRadius * m_DiceGatherHorizontalRadius;
        for (int i = 0; i < m_Dice.Length; i++)
        {
            Transform dice = m_Dice[i];
            if (dice == null)
                continue;

            Vector3 offset = dice.position - target;
            Vector3 tatamiPoint = dice.position - up * Vector3.Dot(offset, up);
            Gizmos.color = Vector3.ProjectOnPlane(offset, up).sqrMagnitude <= radiusSqr ? Color.green : Color.red;
            Gizmos.DrawLine(dice.position, tatamiPoint);
            Gizmos.DrawLine(tatamiPoint, target);
        }
    }

    static void DrawWireCylinder(Vector3 baseCenter, Vector3 up, float radius, float height)
    {
        const int segmentCount = 32;
        Vector3 axisX = Vector3.ProjectOnPlane(Vector3.right, up);
        if (axisX.sqrMagnitude < 0.0001f)
            axisX = Vector3.ProjectOnPlane(Vector3.forward, up);
        axisX.Normalize();
        Vector3 axisZ = Vector3.Cross(up, axisX);

        Vector3 previousBottom = baseCenter + axisX * radius;
        Vector3 previousTop = previousBottom + up * height;
        for (int i = 1; i <= segmentCount; i++)
        {
            float angle = i * Mathf.PI * 2f / segmentCount;
            Vector3 offset = (axisX * Mathf.Cos(angle) + axisZ * Mathf.Sin(angle)) * radius;
            Vector3 currentBottom = baseCenter + offset;
            Vector3 currentTop = currentBottom + up * height;
            Gizmos.DrawLine(previousBottom, currentBottom);
            Gizmos.DrawLine(previousTop, currentTop);
            if (i % 8 == 0)
                Gizmos.DrawLine(currentBottom, currentTop);
            previousBottom = currentBottom;
            previousTop = currentTop;
        }
    }

    public void SetState(ChinchiroFlow flow)
    {
        m_OnStateChanged?.Invoke((int)flow);
    }

    public void ShowTurn(int seatIndex)
    {
        m_OnTurnStarted?.Invoke(seatIndex);
    }

    public void ShowDealer(int seatIndex)
    {
        m_OnDealerSelected?.Invoke(seatIndex);
    }

    public void ConfigureSeatAnchors(Transform[] seatAnchors, Transform potAnchor, Transform dealerChipAnchor)
    {
        if (seatAnchors == null)
            return;

        m_SeatAnchors = new SeatAnchor[seatAnchors.Length];
        for (int i = 0; i < seatAnchors.Length; i++)
            m_SeatAnchors[i] = new SeatAnchor { ChipAnchor = seatAnchors[i] };
        m_PotAnchor = potAnchor;
        m_DealerChipAnchor = dealerChipAnchor;
    }

    public async UniTask<int> WaitForPlayerBetAsync(int maxBet, CancellationToken cancellationToken)
    {
        Log($"ベット入力表示: Max={maxBet}");
        if (TryGetSharedUi(out var sharedUi, out var modelUi))
        {
            m_OnBetRequested?.Invoke(maxBet);
            sharedUi.NumFieldPanel.TMP.text = "1";
            int result = await WaitForSharedDecisionAsync(sharedUi, modelUi, cancellationToken, maxBet);
            return Mathf.Clamp(result, 0, maxBet);
        }

        m_BetTcs = new UniTaskCompletionSource<int>();
        m_OnBetRequested?.Invoke(maxBet);
        return await m_BetTcs.Task.AttachExternalCancellation(cancellationToken);
    }

    public async UniTask WaitForPlayerRollAsync(int attempt, CancellationToken cancellationToken)
    {
        Log($"ロール確認表示: Attempt={attempt}");
        m_OnRollRequested?.Invoke();
        UIcanvasCtrl canvasCtrl = CameraManager.Instance?.UICanvasCtrl;
        if (canvasCtrl == null)
            throw new InvalidOperationException("[Chinchiro] UIcanvasCtrl が見つかりません。");
        await canvasCtrl.WaitForChinchiroRollConfirmationAsync(attempt, cancellationToken);
    }

    public void SubmitBet(int amount)
    {
        m_BetTcs?.TrySetResult(amount);
    }

    public async UniTask PlayOpeningDiceSequenceAsync(CancellationToken cancellationToken)
    {
        CacheDiceState();
        if (!m_HasCachedDiceState || m_BowlRigidbody == null)
            return;

        // 再入場時も物理演出より先に椀・ダイス・壁の姿勢を確定する。
        ResetDicePresentation();
        // 前回のMovePosition/MoveRotationの予約と補間姿勢を物理ステップで消化してから投入する。
        await UniTask.Yield(PlayerLoopTiming.LastFixedUpdate, cancellationToken);
        ResetDicePresentation();
        cancellationToken.ThrowIfCancellationRequested();
        SetBowlKinematic(true);
        SetDiceKinematic(true);
        SetBowlCollidersEnabled(true);
        Log("初期演出: ダイス投入を開始");
        // 投入着地（EnableDicePhysics後の接地）〜反転落下〜シェイクまでの衝突音を物理イベントから鳴らす
        SetDiceImpactRelaysActive(true);
        try
        {
            await InsertDiceIntoBowlAsync(cancellationToken);
            Vector3 liftedPosition = m_BowlInitialLocalPosition + Vector3.up * m_BowlLiftHeight;
            Quaternion invertedRotation = m_BowlInitialLocalRotation * Quaternion.Euler(180f, 0f, 0f);
            EnableDicePhysics();
            await UniTask.Delay(TimeSpan.FromSeconds(m_DiceSettleDuration), cancellationToken: cancellationToken);
            await MoveBowlAsync(liftedPosition, m_BowlInitialLocalRotation, m_BowlLiftDuration, Ease.OutQuad, cancellationToken);
            await MoveBowlAsync(liftedPosition, invertedRotation, m_BowlFlipDuration, Ease.InOutQuad, cancellationToken);

            SetBowlCollidersEnabled(false);
            // 反転する椀から受けた横向きの速度で卓外へ飛ばないよう、卓の重力だけで落とす。
            foreach (Rigidbody body in m_DiceRigidbodies)
                StopDynamicBody(body);
            await UniTask.Delay(TimeSpan.FromSeconds(m_DiceDropPhysicsDuration), cancellationToken: cancellationToken);

            bool gathered = await GatherDicePhysicallyAsync(cancellationToken);

            SetBowlCollidersEnabled(true);
            await MoveBowlAsync(m_BowlInitialLocalPosition, invertedRotation, m_BowlFallDuration, Ease.InQuad, cancellationToken);
            // 復帰配置は丼が被さって見えなくなってから行う（プレイヤーにワープが見えないようにするため）
            if (!gathered)
                RecoverDiceGatherState();
            await ShakeBowlPhysicallyAsync(0, cancellationToken);
            m_IsBowlRevealed = false;
            Log("初期演出完了: Bowlを閉じた状態でベット待機");
        }
        catch (OperationCanceledException)
        {
            ResetDicePresentation();
            throw;
        }
        finally
        {
            SetDiceImpactRelaysActive(false);
        }
    }

    public async UniTask PrepareNextRoundAsync(CancellationToken cancellationToken)
    {
        CacheDiceState();
        if (!m_HasCachedDiceState || m_BowlRigidbody == null)
            return;

        m_IsBowlRevealed = false;
        SetDiceKinematic(true);
        SetBowlKinematic(true);
        SetBowlCollidersEnabled(false);
        await MoveBowlAsync(
            m_BowlInitialLocalPosition,
            m_BowlInitialLocalRotation,
            m_NextRoundBowlResetDuration,
            Ease.OutQuad,
            cancellationToken);

        for (int i = 0; i < m_Dice.Length; i++)
        {
            Vector3 stagingWorldPosition = m_DiceRoot.TransformPoint(GetNextRoundStagingLocalPosition(i));
            Quaternion stagingWorldRotation = m_DiceRoot.rotation * m_DiceInitialLocalRotations[i];
            m_Dice[i].DOKill();
            m_DiceRigidbodies[i].position = stagingWorldPosition;
            m_DiceRigidbodies[i].rotation = stagingWorldRotation;
            StopDynamicBody(m_DiceRigidbodies[i]);
        }

        await UniTask.Delay(TimeSpan.FromSeconds(m_NextRoundDiceStagingDuration), cancellationToken: cancellationToken);
        Log("再戦準備完了: Bowl初期位置、ダイスはBowl外へ退避");
    }

    public void ResetDicePresentation()
    {
        ReleaseLocalAudio();
        if (!m_HasCachedDiceState)
            return;

        // 補間TweenはTransformを対象にしていないものもあるため、所有する全演出を停止する。
        Tween[] tweens = m_PresentationTweens.ToArray();
        foreach (Tween tween in tweens)
            if (tween.active) tween.Kill();
        m_PresentationTweens.Clear();
        EndDiceRollPlayback();
        SetDiceImpactRelaysActive(false);
        m_IsBowlRevealed = false;
        SetBowlKinematic(true);
        SetDiceKinematic(true);
        SetBowlCollidersEnabled(false);
        m_DiceRoot.DOKill();
        m_DiceRoot.SetLocalPositionAndRotation(m_BowlInitialLocalPosition, m_BowlInitialLocalRotation);
        if (m_BowlRigidbody != null)
        {
            m_BowlRigidbody.position = m_DiceRoot.position;
            m_BowlRigidbody.rotation = m_DiceRoot.rotation;
        }
        for (int i = 0; i < m_Dice.Length; i++)
        {
            m_Dice[i].DOKill();
            m_Dice[i].SetLocalPositionAndRotation(m_DiceInitialLocalPositions[i], m_DiceInitialLocalRotations[i]);
            Rigidbody body = m_DiceRigidbodies[i];
            body.position = m_Dice[i].position;
            body.rotation = m_Dice[i].rotation;
            // 卓セッション外の重力は卓の下向きではない。待機中は固定する。
            body.useGravity = false;
        }
        for (int i = 0; i < m_BowlColliderRigidbodies.Length; i++)
        {
            Rigidbody body = m_BowlColliderRigidbodies[i];
            body.position = m_DiceRoot.TransformPoint(m_BowlColliderLocalPositions[i]);
            body.rotation = m_DiceRoot.rotation * m_BowlColliderLocalRotations[i];
        }
        if (m_BowlColliders != null)
            SetBowlColliderEnabledStates(m_BowlColliderInitialEnabledStates);
        Physics.SyncTransforms();
    }

    Vector3 GetNextRoundStagingLocalPosition(int diceIndex)
    {
        if (m_NextRoundDiceStagingLocalPositions != null &&
            diceIndex >= 0 && diceIndex < m_NextRoundDiceStagingLocalPositions.Length)
            return m_NextRoundDiceStagingLocalPositions[diceIndex];

        float angle = diceIndex * Mathf.PI * 2f / Mathf.Max(1, m_Dice.Length);
        return new Vector3(Mathf.Cos(angle), 0.15f, Mathf.Sin(angle)) * 0.55f;
    }

    public async UniTask<int[]> PlayDiceRollAsync(
        int seatIndex,
        int attempt,
        CancellationToken cancellationToken,
        float playbackSpeed = 1f)
    {
        CacheDiceState();
        if (!m_HasCachedDiceState || m_BowlRigidbody == null)
            return GetTopFaceValues();

        BeginDiceRollPlayback(playbackSpeed);
        try
        {
            SetBowlKinematic(true);
            // スキップによる初期化で固定されたダイスは、次の投擲で物理へ戻して集め直す。
            bool needsDiceRecovery = Array.Exists(m_DiceRigidbodies,
                static body => body != null && body.isKinematic);
            if (needsDiceRecovery)
                EnableDicePhysics();
            bool gathered = true;
            if (m_IsBowlRevealed || needsDiceRecovery)
            {
                SetBowlCollidersEnabled(false);
                gathered = await GatherDicePhysicallyAsync(cancellationToken);
            }
            SetBowlCollidersEnabled(true);
            Log($"ロール演出開始: Seat={seatIndex}, Attempt={attempt}");
            Quaternion invertedRotation = m_BowlInitialLocalRotation * Quaternion.Euler(180f, 0f, 0f);
            await MoveBowlAsync(m_BowlInitialLocalPosition, invertedRotation, m_BowlFallDuration, Ease.InQuad, cancellationToken);
            // 復帰配置は丼が被さって見えなくなってから行う（プレイヤーにワープが見えないようにするため）
            if (!gathered)
                RecoverDiceGatherState();
            // 席と振り直し回数で揺れの向きを変える。どちらも全クライアントで同じ値なので同期は崩れない
            await ShakeBowlPhysicallyAsync(seatIndex * 3 + attempt, cancellationToken);
#if UNITY_EDITOR || SPACECASINO_DEBUG
            // デバッグツール: Bowl がダイスを隠している間に指定の目を上へ向ける
            if (CasinoDebugState.TryConsumeChinchiroDice(out int[] debugForcedDice))
                ApplyForcedDiceFaces(debugForcedDice);
#endif
            if (TutorialDice != null)
            {
                ApplyForcedDiceFaces(TutorialDice);
                TutorialDice = null;
            }
            await RevealDiceAsync(cancellationToken);
            Log("ロール演出完了: Bowlを上昇して出目を公開");
            return GetTopFaceValues();
        }
        catch (OperationCanceledException)
        {
            ResetDicePresentation();
            throw;
        }
        finally
        {
            EndDiceRollPlayback();
        }
    }

    public UniTask AnimateChipTransferAsync(int fromSeatIndex, int toSeatIndex, int amount, CancellationToken cancellationToken)
    {
        if (amount <= 0)
            return UniTask.CompletedTask;

        Log($"チップ移動データ: From={fromSeatIndex}, To={toSeatIndex}, Amount={amount}");
        return UniTask.CompletedTask;
    }

    async UniTask RevealDiceAsync(CancellationToken cancellationToken)
    {
        SetBowlCollidersEnabled(false);
        Vector3 liftedPosition = m_BowlInitialLocalPosition + Vector3.up * m_BowlLiftHeight;
        Quaternion invertedRotation = m_BowlInitialLocalRotation * Quaternion.Euler(180f, 0f, 0f);
        await MoveBowlAsync(liftedPosition, invertedRotation, m_BowlLiftDuration, Ease.OutQuad, cancellationToken);
        await WaitForDiceRollDurationAsync(m_DiceResultSettleDuration, cancellationToken);
        m_IsBowlRevealed = true;
    }

    public void SetDiceRollPlaybackSpeed(float playbackSpeed)
    {
        m_DiceRollPlaybackSpeed = Mathf.Max(1f, playbackSpeed);
        for (int i = m_DiceRollPlaybackTweens.Count - 1; i >= 0; i--)
        {
            Tween tween = m_DiceRollPlaybackTweens[i];
            if (tween == null || !tween.active)
            {
                m_DiceRollPlaybackTweens.RemoveAt(i);
                continue;
            }
            tween.timeScale = m_DiceRollPlaybackSpeed;
        }
    }

    void BeginDiceRollPlayback(float playbackSpeed)
    {
        m_IsDiceRollPlaybackActive = true;
        SetDiceRollPlaybackSpeed(playbackSpeed);
        SetDiceImpactRelaysActive(true);
        RunDiceRollLoopSEAsync(destroyCancellationToken).Forget();
    }

    void EndDiceRollPlayback()
    {
        m_IsDiceRollPlaybackActive = false;
        m_DiceRollPlaybackTweens.Clear();
        m_DiceRollPlaybackSpeed = 1f;
        SetDiceImpactRelaysActive(false);
    }

    async UniTask WaitForDiceRollDurationAsync(float duration, CancellationToken cancellationToken)
    {
        if (!m_IsDiceRollPlaybackActive || duration <= 0f)
        {
            if (duration > 0f)
                await UniTask.Delay(TimeSpan.FromSeconds(duration), cancellationToken: cancellationToken);
            return;
        }

        float elapsed = 0f;
        while (elapsed < duration)
        {
            await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
            elapsed += Time.deltaTime * m_DiceRollPlaybackSpeed;
        }
    }

    public int[] TutorialDice { private get; set; }
    /// <summary>
    /// 各ダイスを回転させ、指定した出目の面を卓の上に向ける。
    /// m_DiceFaces（ローカル面法線と出目の対応表）を使用するため、GetTopFaceValues と必ず一致する。
    /// </summary>
    void ApplyForcedDiceFaces(int[] forcedValues)
    {
        CacheDiceState();
        if (m_Dice == null || m_DiceFaces == null) return;

        for (int diceIndex = 0; diceIndex < m_Dice.Length && diceIndex < forcedValues.Length; diceIndex++)
        {
            int value = Mathf.Clamp(forcedValues[diceIndex], 1, 6);
            for (int faceIndex = 0; faceIndex < m_DiceFaces.Length; faceIndex++)
            {
                DiceFace face = m_DiceFaces[faceIndex];
                if (face.Value != value) continue;

                Transform dice = m_Dice[diceIndex];
                Vector3 worldNormal = dice.TransformDirection(face.LocalNormal.normalized);
                dice.rotation = Quaternion.FromToRotation(worldNormal, PhysicsUp) * dice.rotation;

                // 物理演算で再び転がらないよう静止させる
                if (dice.TryGetComponent<Rigidbody>(out Rigidbody diceRb))
                {
                    diceRb.linearVelocity  = Vector3.zero;
                    diceRb.angularVelocity = Vector3.zero;
                    diceRb.Sleep();
                }
                break;
            }
        }
    }

    public int[] GetTopFaceValues()
    {
        CacheDiceState();
        if (m_Dice == null)
            return Array.Empty<int>();

        var values = new int[m_Dice.Length];
        for (int diceIndex = 0; diceIndex < m_Dice.Length; diceIndex++)
        {
            float maxDot = float.NegativeInfinity;
            int topValue = 1;
            for (int faceIndex = 0; faceIndex < m_DiceFaces.Length; faceIndex++)
            {
                DiceFace face = m_DiceFaces[faceIndex];
                // 出目は「重力の反対方向を向いている面」で判定する（傾いた卓では卓の上向きと一致する）
                float dot = Vector3.Dot(m_Dice[diceIndex].TransformDirection(face.LocalNormal.normalized), PhysicsUp);
                if (dot > maxDot)
                {
                    maxDot = dot;
                    topValue = face.Value;
                }
            }
            values[diceIndex] = topValue;
        }
        return values;
    }

    public int DiceCount
    {
        get
        {
            CacheDiceState();
            return m_Dice?.Length ?? 0;
        }
    }

    /// <summary>マルチプレイ同期用: 物理ダイス3個のTransform（Transformストリームの送受信対象）</summary>
    public Transform[] DiceTransforms => m_Dice;

    Transform[] m_NetworkStreamTransforms;

    /// <summary>
    /// マルチプレイ同期用: Bowl＋ダイスのTransform（Transformストリームの送受信対象）。
    /// Bowlを含めないと、被せ・シェイク・持ち上げをホストだけがローカル再生することになり、
    /// ゲストの画面ではダイスだけが動いてBowlが止まったままになる。
    /// 要素0は必ずBowl。現在のプレハブではダイスとBowlは兄弟だが、将来ダイスをBowlの子に
    /// 変えても壊れないよう、親であるBowlを先に適用してから子の絶対姿勢を上書きする順序にしてある。
    /// </summary>
    public Transform[] NetworkStreamTransforms
    {
        get
        {
            CacheDiceState();
            Transform bowl = m_BowlRigidbody != null ? m_BowlRigidbody.transform : m_DiceRoot;
            if (m_Dice == null || bowl == null)
                return null;

            if (m_NetworkStreamTransforms == null ||
                m_NetworkStreamTransforms.Length != m_Dice.Length + 1)
                m_NetworkStreamTransforms = new Transform[m_Dice.Length + 1];

            m_NetworkStreamTransforms[0] = bowl;
            for (int i = 0; i < m_Dice.Length; i++)
                m_NetworkStreamTransforms[i + 1] = m_Dice[i];
            return m_NetworkStreamTransforms;
        }
    }

    public bool TryGetDiceBounds(int diceIndex, out Bounds bounds)
    {
        CacheDiceState();
        if (m_Dice == null || m_DiceColliders == null || diceIndex < 0 ||
            diceIndex >= m_Dice.Length || diceIndex >= m_DiceColliders.Length)
        {
            bounds = default;
            return false;
        }

        Collider diceCollider = m_DiceColliders[diceIndex];
        if (diceCollider == null)
        {
            bounds = default;
            return false;
        }

        bounds = diceCollider.bounds;
        if (bounds.size.sqrMagnitude > 0f)
            return true;
        if (diceCollider is not BoxCollider box)
            return false;

        // 停止後に当たり判定を切ったダイスも、箱の形状から画面に収める範囲を求める。
        Transform diceTransform = box.transform;
        Vector3 half = box.size * .5f;
        Vector3 x = diceTransform.TransformVector(half.x, 0f, 0f);
        Vector3 y = diceTransform.TransformVector(0f, half.y, 0f);
        Vector3 z = diceTransform.TransformVector(0f, 0f, half.z);
        Vector3 extents = new Vector3(
            Mathf.Abs(x.x) + Mathf.Abs(y.x) + Mathf.Abs(z.x),
            Mathf.Abs(x.y) + Mathf.Abs(y.y) + Mathf.Abs(z.y),
            Mathf.Abs(x.z) + Mathf.Abs(y.z) + Mathf.Abs(z.z));
        bounds = new Bounds(diceTransform.TransformPoint(box.center), extents * 2f);
        return bounds.size.sqrMagnitude > 0f;
    }

    void CacheDiceState()
    {
        if (m_HasCachedDiceState || m_DiceRoot == null || m_DiceParent == null)
            return;

        if (m_BowlRigidbody == null || !HasValidDiceReferences())
        {
            Debug.LogError("[Chinchiro] Bowl/Diceの物理参照をInspectorで設定してください。", this);
            return;
        }

        m_DiceInitialLocalPositions = new Vector3[m_Dice.Length];
        m_DiceInitialLocalRotations = new Quaternion[m_Dice.Length];
        m_BowlInitialLocalPosition = m_DiceRoot.localPosition;
        m_BowlInitialLocalRotation = m_DiceRoot.localRotation;

        var bowlColliderBodies = new List<Rigidbody>();
        foreach (Rigidbody body in m_DiceRoot.GetComponentsInChildren<Rigidbody>(true))
        {
            if (body != m_BowlRigidbody && !body.transform.IsChildOf(m_DiceParent))
                bowlColliderBodies.Add(body);
        }
        m_BowlColliderRigidbodies = bowlColliderBodies.ToArray();
        m_BowlColliderLocalPositions = new Vector3[m_BowlColliderRigidbodies.Length];
        m_BowlColliderLocalRotations = new Quaternion[m_BowlColliderRigidbodies.Length];
        for (int i = 0; i < m_BowlColliderRigidbodies.Length; i++)
        {
            Rigidbody body = m_BowlColliderRigidbodies[i];
            m_BowlColliderLocalPositions[i] = m_DiceRoot.InverseTransformPoint(body.position);
            m_BowlColliderLocalRotations[i] = Quaternion.Inverse(m_DiceRoot.rotation) * body.rotation;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            body.interpolation = RigidbodyInterpolation.Interpolate;
        }

        var bowlColliders = new List<Collider>();
        foreach (Collider collider in m_DiceRoot.GetComponentsInChildren<Collider>(true))
        {
            if (!collider.transform.IsChildOf(m_DiceParent))
                bowlColliders.Add(collider);
        }
        m_BowlColliders = bowlColliders.ToArray();
        m_BowlColliderInitialEnabledStates = new bool[m_BowlColliders.Length];
        for (int i = 0; i < m_BowlColliders.Length; i++)
            m_BowlColliderInitialEnabledStates[i] = m_BowlColliders[i].enabled;

        for (int i = 0; i < m_Dice.Length; i++)
        {
            if (m_DiceRigidbodies[i] != null)
            {
                m_DiceRigidbodies[i].collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
                m_DiceRigidbodies[i].interpolation = RigidbodyInterpolation.Interpolate;
            }
            m_DiceInitialLocalPositions[i] = m_Dice[i].localPosition;
            m_DiceInitialLocalRotations[i] = m_Dice[i].localRotation;
        }
        if (m_BowlRigidbody != null)
        {
            m_BowlRigidbody.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            m_BowlRigidbody.interpolation = RigidbodyInterpolation.Interpolate;
        }
        AttachDiceImpactRelays();
        m_HasCachedDiceState = true;
    }

    /// <summary>
    /// 各ダイスへ衝突リレーを取り付ける。物理コールバックはRigidbodyと同じGameObjectでしか受け取れない。
    /// </summary>
    void AttachDiceImpactRelays()
    {
        m_DiceImpactRelays = new ChinchiroDiceImpactRelay[m_DiceRigidbodies.Length];
        for (int i = 0; i < m_DiceRigidbodies.Length; i++)
        {
            if (m_DiceRigidbodies[i] == null)
                continue;

            if (!m_DiceRigidbodies[i].TryGetComponent(out ChinchiroDiceImpactRelay relay))
                relay = m_DiceRigidbodies[i].gameObject.AddComponent<ChinchiroDiceImpactRelay>();
            relay.Initialize(OnDiceImpact);
            m_DiceImpactRelays[i] = relay;
        }
    }

    void SetDiceImpactRelaysActive(bool isActive)
    {
        if (m_DiceImpactRelays == null)
            return;

        foreach (ChinchiroDiceImpactRelay relay in m_DiceImpactRelays)
        {
            if (relay != null)
                relay.SetRelayActive(isActive);
        }
    }

    /// <summary>
    /// ダイス同士・器・畳との衝突を単発SEへ変換する。相対速度を0〜1に正規化して強度として渡す。
    /// 発火ウィンドウは SetDiceImpactRelaysActive の有効化区間（ロール演出・初期投入演出）で制御する。
    /// </summary>
    void OnDiceImpact(float relativeSpeed)
    {
        if (relativeSpeed < m_DiceImpactMinRelativeSpeed)
            return;

        float normalizedIntensity = Mathf.Clamp01(relativeSpeed / m_DiceImpactMaxRelativeSpeed);
        if (CanPlayAudio) AudioManager.Instance?.PlayChinchiroDiceImpactSE(normalizedIntensity);
    }

    /// <summary>
    /// ロール演出中、ダイスRigidbodyの角速度を毎フレームサンプリングして転がりループSEを駆動する。
    /// 演出終了（m_IsDiceRollPlaybackActive = false）で自動的にループを停止する。
    /// </summary>
    async UniTask RunDiceRollLoopSEAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (m_IsDiceRollPlaybackActive)
            {
                float maxAngularSpeed = 0f;
                for (int i = 0; i < m_DiceRigidbodies.Length; i++)
                {
                    Rigidbody body = m_DiceRigidbodies[i];
                    if (body == null || body.isKinematic)
                        continue;
                    maxAngularSpeed = Mathf.Max(maxAngularSpeed, body.angularVelocity.magnitude);
                }

                float normalizedSpeed = Mathf.Clamp01(maxAngularSpeed / m_DiceRollLoopMaxAngularSpeed);
                if (CanPlayAudio)
                {
                    s_DiceRollAudioOwner = this;
                    AudioManager.Instance?.UpdateChinchiroDiceRollLoopSE(normalizedSpeed);
                }
                else StopOwnedDiceRollAudio();
                await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
            }
        }
        finally
        {
            StopOwnedDiceRollAudio();
        }
    }

    bool HasValidDiceReferences()
    {
        if (m_Dice == null || m_DiceRigidbodies == null || m_DiceColliders == null ||
            m_Dice.Length != 3 || m_DiceRigidbodies.Length != m_Dice.Length ||
            m_DiceColliders.Length != m_Dice.Length)
            return false;

        for (int i = 0; i < m_Dice.Length; i++)
        {
            if (m_Dice[i] == null || m_DiceRigidbodies[i] == null || m_DiceColliders[i] == null)
                return false;
        }

        return true;
    }

    void SetDiceKinematic(bool value)
    {
        for (int i = 0; i < m_DiceRigidbodies.Length; i++)
        {
            if (m_DiceRigidbodies[i] == null)
                continue;
            StopDynamicBody(m_DiceRigidbodies[i]);
            m_DiceRigidbodies[i].isKinematic = value;
        }
    }

    void SetBowlKinematic(bool value)
    {
        if (m_BowlRigidbody != null)
        {
            StopDynamicBody(m_BowlRigidbody);
            m_BowlRigidbody.useGravity = false;
            m_BowlRigidbody.isKinematic = value;
        }

        if (m_BowlColliderRigidbodies == null)
            return;

        for (int i = 0; i < m_BowlColliderRigidbodies.Length; i++)
        {
            Rigidbody body = m_BowlColliderRigidbodies[i];
            StopDynamicBody(body);
            body.useGravity = false;
            body.isKinematic = true;
        }
    }

    void SetBowlCollidersEnabled(bool value)
    {
        for (int i = 0; i < m_BowlColliders.Length; i++)
            m_BowlColliders[i].enabled = value;
    }

    void SetBowlColliderEnabledStates(bool[] states)
    {
        for (int i = 0; i < m_BowlColliders.Length; i++)
            m_BowlColliders[i].enabled = states[i];
    }

    void EnableDicePhysics()
    {
        for (int i = 0; i < m_Dice.Length; i++)
        {
            Rigidbody body = m_DiceRigidbodies[i];
            if (body == null)
                continue;

            body.isKinematic = false;
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            body.useGravity = false;
        }
    }

    /// <summary>
    /// ダイスの重力と出目判定に使う、この卓の上方向。
    /// </summary>
    Vector3 PhysicsUp
    {
        get
        {
            return transform.up;
        }
    }

    void FixedUpdate()
    {
        if (!m_DiceUseGravity || m_DiceRigidbodies == null) return;
        float scale = TryGetComponent(out CasinoTablePhysicsTuner tuner) ? tuner.PhysicsScale : 1f;
        Vector3 acceleration = -PhysicsUp * (m_WorldGravityMagnitude * scale);
        foreach (Rigidbody body in m_DiceRigidbodies)
            if (body != null && !body.isKinematic && !body.useGravity)
                body.AddForce(acceleration, ForceMode.Acceleration);
    }

    /// <summary>AABBの指定軸方向の半径（サポート関数）。傾いた卓でも軸方向の接地判定に使える</summary>
    static float ExtentAlongAxis(Bounds bounds, Vector3 axis)
    {
        return Vector3.Dot(bounds.extents,
            new Vector3(Mathf.Abs(axis.x), Mathf.Abs(axis.y), Mathf.Abs(axis.z)));
    }

    /// <summary>
    /// ダイスを丼の真下へ物理的に寄せる。収束できたら true、タイムアウトしたら false を返す。
    /// false のときの復帰配置は、丼が被さって見えなくなった後に呼び出し側が行う。
    /// </summary>
    async UniTask<bool> GatherDicePhysicallyAsync(CancellationToken cancellationToken)
    {
        float elapsed = 0f;
        float timeout = Mathf.Max(m_DiceGatherPhysicsDuration, m_DiceGatherTimeout);
        while (elapsed < timeout)
        {
            TryGetGatherTargetOnTatami(out Vector3 gatherCenter);
            Vector3 up = PhysicsUp;
            for (int i = 0; i < m_DiceRigidbodies.Length; i++)
            {
                Rigidbody body = m_DiceRigidbodies[i];
                if (body == null || body.isKinematic)
                    continue;

                Vector3 toCenter = Vector3.ProjectOnPlane(gatherCenter - body.position, up);
                Vector3 planarVelocity = Vector3.ProjectOnPlane(body.linearVelocity, up);
                body.AddForce(toCenter * m_DiceGatherAcceleration - planarVelocity * m_DiceGatherDamping, ForceMode.Acceleration);
                if (planarVelocity.magnitude > m_DiceGatherMaxPlanarSpeed)
                    body.linearVelocity = planarVelocity.normalized * m_DiceGatherMaxPlanarSpeed + up * Vector3.Dot(body.linearVelocity, up);
            }

            await UniTask.Yield(PlayerLoopTiming.FixedUpdate, cancellationToken);
            elapsed += Time.fixedDeltaTime;

            if (elapsed >= m_DiceGatherPhysicsDuration && AreDiceGathered())
                return true;
        }

        Log("ダイス収束タイムアウト: 丼を被せた後に安全位置へ復帰する");
        return false;
    }

    void RecoverDiceGatherState()
    {
        if (!TryGetGatherTargetOnTatami(out Vector3 gatherTarget))
            return;

        Log("ダイス安全位置へ復帰（丼で遮蔽済み）");
        SetDiceKinematic(true);
        // 卓の傾きに追従できるよう、上方向と接線基底を物理基準で構築する
        Vector3 up = PhysicsUp;
        Vector3 forward = Vector3.ProjectOnPlane(transform.forward, up).normalized;
        if (forward.sqrMagnitude < 0.0001f)
            forward = Vector3.ProjectOnPlane(transform.right, up).normalized;
        Vector3 right = Vector3.Cross(up, forward);
        for (int i = 0; i < m_Dice.Length; i++)
        {
            Collider diceCollider = m_DiceColliders[i];
            GetRestingDicePlacement(diceCollider, up, out Quaternion rotation, out float halfHeight);
            Vector2 offset = i switch
            {
                0 => new Vector2(-0.5f, -0.25f),
                1 => new Vector2(0.5f, -0.25f),
                _ => new Vector2(0f, 0.5f),
            } * m_DiceGatherRecoverySpread;
            Vector3 position = gatherTarget + right * offset.x + up * (halfHeight + m_DiceGroundDistanceTolerance) + forward * offset.y;
            Rigidbody body = m_DiceRigidbodies[i];
            if (body != null)
            {
                body.position = position;
                body.rotation = rotation;
                StopDynamicBody(body);
            }
            else
            {
                m_Dice[i].position = position;
                m_Dice[i].rotation = rotation;
            }
        }
        EnableDicePhysics();
    }

    /// <summary>ダイスのローカル面法線。復帰配置で「面が上を向いた」姿勢を作るのに使う</summary>
    static readonly Vector3[] s_DiceRestFaceNormals =
    {
        Vector3.up, Vector3.down, Vector3.forward, Vector3.back, Vector3.right, Vector3.left,
    };

    /// <summary>
    /// ダイスをタタミ面へ「面で」置くための姿勢と、その姿勢での上方向支持半径を求める。
    /// Quaternion.rotation のような任意姿勢だと、ワールドAABBのサポートが真の支持半径より
    /// 大きく出てダイスが面から浮くため、面法線を上へ揃えた姿勢に限定する。
    /// </summary>
    static void GetRestingDicePlacement(Collider diceCollider, Vector3 up, out Quaternion rotation, out float halfHeight)
    {
        Vector3 localNormal = s_DiceRestFaceNormals[UnityEngine.Random.Range(0, s_DiceRestFaceNormals.Length)];
        rotation = Quaternion.AngleAxis(UnityEngine.Random.Range(0, 4) * 90f, up) *
            Quaternion.FromToRotation(localNormal, up);

        Vector3 localHalfExtents = GetLocalHalfExtents(diceCollider);
        halfHeight = Vector3.Dot(localHalfExtents,
            new Vector3(Mathf.Abs(localNormal.x), Mathf.Abs(localNormal.y), Mathf.Abs(localNormal.z)));
    }

    /// <summary>
    /// コライダーのローカル軸ごとの半径（ワールドスケール適用済み）。
    /// Collider.bounds と違いワールド軸へ整列しないので、卓が傾いていても膨らまない。
    /// </summary>
    static Vector3 GetLocalHalfExtents(Collider collider)
    {
        if (collider == null)
            return Vector3.one * 0.06f;

        Vector3 scale = collider.transform.lossyScale;
        var absScale = new Vector3(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z));
        if (collider is BoxCollider box)
            return Vector3.Scale(box.size * 0.5f, absScale);
        if (collider is SphereCollider sphere)
            return Vector3.one * (sphere.radius * Mathf.Max(absScale.x, Mathf.Max(absScale.y, absScale.z)));

        // Box/Sphere 以外は従来どおりワールドAABBで近似する
        return collider.bounds.extents;
    }

    /// <summary>
    /// ダイスが丼の真下へ収束し、静止しているかを判定する。
    /// 高さの一致は見ない。Collider.bounds はワールド軸AABBなので、傾いた卓ではダイス自身の
    /// 底面高さも真値より最大で半辺の 0.37 倍ほど低く出てしまい、判定に使えないため。
    /// この間は丼のコライダーが OFF でダイスは必ずタタミまで落下しているので、
    /// 「静止している = 接地している」が成立する。
    /// </summary>
    bool AreDiceGathered()
    {
        if (!TryGetGatherTargetOnTatami(out Vector3 gatherTarget) || m_Dice == null || m_Dice.Length == 0)
            return false;

        Vector3 up = PhysicsUp;
        float radiusSqr = m_DiceGatherHorizontalRadius * m_DiceGatherHorizontalRadius;
        float restLinearSqr = m_DiceRestLinearSpeed * m_DiceRestLinearSpeed;
        float restAngularSqr = m_DiceRestAngularSpeed * m_DiceRestAngularSpeed;
        for (int i = 0; i < m_Dice.Length; i++)
        {
            Rigidbody body = m_DiceRigidbodies[i];
            if (body == null)
                return false;

            Vector3 horizontalOffset = Vector3.ProjectOnPlane(body.position - gatherTarget, up);
            if (horizontalOffset.sqrMagnitude > radiusSqr)
                return false;

            if (body.isKinematic)
                continue;

            if (body.linearVelocity.sqrMagnitude > restLinearSqr ||
                body.angularVelocity.sqrMagnitude > restAngularSqr)
                return false;
        }
        return true;
    }

    bool TryGetGatherTargetOnTatami(out Vector3 target)
    {
        if (m_TatamiCollider == null)
        {
            target = default;
            return false;
        }

        Vector3 up = PhysicsUp;
        Vector3 bowlPosition = m_DiceRoot != null ? m_DiceRoot.position : transform.position;
        Bounds tatamiBounds = m_TatamiCollider.bounds;

        // タタミ上面は Collider へのレイキャストで実測する。
        // Collider.bounds はワールド軸に整列した AABB なので、球面惑星の傾いた卓では
        // AABB 自体が膨らみ、実際の面よりずっと高い位置を返してしまう。
        // サポート関数（ExtentAlongAxis）を掛けても膨らんだ AABB のサポートしか得られない。
        float rayLength = (tatamiBounds.extents.magnitude +
            Vector3.Distance(bowlPosition, tatamiBounds.center)) * 2f + 0.01f;
        var ray = new Ray(bowlPosition + up * rayLength, -up);
        if (m_TatamiCollider.Raycast(ray, out RaycastHit hit, rayLength * 2f))
        {
            target = hit.point;
            return true;
        }

        // レイが外れた場合のみ従来の AABB 近似へフォールバックする（水平卓では同値）
        float tatamiTopAlongUp = Vector3.Dot(tatamiBounds.center, up) + ExtentAlongAxis(tatamiBounds, up);
        target = bowlPosition + (tatamiTopAlongUp - Vector3.Dot(bowlPosition, up)) * up;
        return true;
    }

    async UniTask InsertDiceIntoBowlAsync(CancellationToken cancellationToken)
    {
        var insertTasks = new UniTask[m_Dice.Length];
        for (int i = 0; i < m_Dice.Length; i++)
        {
            Rigidbody body = m_DiceRigidbodies[i];
            if (body == null)
                continue;

            Vector2 targetOffset = UnityEngine.Random.insideUnitCircle * m_DiceInsertTargetSpreadRadius;
            Vector3 targetPosition = m_DiceRoot.TransformPoint(m_DiceInsertTargetLocalCenter + new Vector3(targetOffset.x, 0f, targetOffset.y));
            insertTasks[i] = MoveDiceAlongArcAsync(body, targetPosition, i * m_DiceInsertStagger, cancellationToken);
        }
        await UniTask.WhenAll(insertTasks);
    }

    async UniTask MoveDiceAlongArcAsync(Rigidbody body, Vector3 targetPosition, float delay, CancellationToken cancellationToken)
    {
        if (delay > 0f)
            await UniTask.Delay(TimeSpan.FromSeconds(delay), cancellationToken: cancellationToken);

        body.isKinematic = true;
        Vector3 startPosition = body.position;
        Quaternion startRotation = body.rotation;
        Vector3 controlPosition = (startPosition + targetPosition) * 0.5f + PhysicsUp * m_DiceInsertArcHeight;
        Quaternion targetRotation = UnityEngine.Random.rotation;
        Tween tween = DOTween.To(() => 0f, progress =>
            {
                float inverse = 1f - progress;
                Vector3 position = inverse * inverse * startPosition + 2f * inverse * progress * controlPosition + progress * progress * targetPosition;
                body.MovePosition(position);
                body.MoveRotation(Quaternion.SlerpUnclamped(startRotation, targetRotation, progress));
            }, 1f, m_DiceInsertDuration)
            .SetEase(Ease.InOutQuad)
            .SetUpdate(UpdateType.Fixed);
        await WaitForBowlTweenAsync(tween, cancellationToken);
        // FixedUpdateの最終MovePositionが適用される前に物理へ戻さないよう、最終姿勢を確定する。
        cancellationToken.ThrowIfCancellationRequested();
        body.position = targetPosition;
        body.rotation = targetRotation;
    }

    static void StopDynamicBody(Rigidbody body)
    {
        if (body != null && !body.isKinematic)
        {
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
        }
    }

    async UniTask MoveBowlAsync(Vector3 targetLocalPosition, Quaternion targetLocalRotation, float duration, Ease ease, CancellationToken cancellationToken)
    {
        Transform parent = m_DiceRoot.parent;
        Vector3 startPosition = m_BowlRigidbody.position;
        Quaternion startRotation = m_BowlRigidbody.rotation;
        Vector3 targetPosition = parent != null ? parent.TransformPoint(targetLocalPosition) : targetLocalPosition;
        Quaternion targetRotation = parent != null ? parent.rotation * targetLocalRotation : targetLocalRotation;
        Tween tween = DOTween.To(() => 0f, progress =>
            {
                MoveBowlBodies(
                    Vector3.LerpUnclamped(startPosition, targetPosition, progress),
                    Quaternion.SlerpUnclamped(startRotation, targetRotation, progress));
            }, 1f, duration)
            .SetEase(ease)
            .SetUpdate(UpdateType.Fixed);
        await WaitForBowlTweenAsync(tween, cancellationToken);
    }

    /// <summary>
    /// Bowlを被せたままダイスをかき混ぜる。
    /// 水平の往復だけではダイスは床を滑るだけで転がらないため、Bowl自身の回転（Yaw）と
    /// 傾き・わずかな上下動を必ず重ねる。内壁がダイスを擦り上げる回転成分が転がりを生む。
    /// 振れ幅・角度はプレハブのInspector値で調整する。
    ///
    /// ⚠️ ここで乱数を使わないこと。この演出は初期演出・再戦準備ではストリーム同期の外側にあり、
    /// ホストとゲストが各自ローカルに再生する。乱数を挟むと丼の向きが左右で別方向を向き、
    /// 「Bowlが同期していない」という見え方になる。
    /// 揺れ方を変えたいときは <paramref name="shakeVariant"/> に、全クライアントで同じ値になるもの
    /// （席index・振り直し回数など）を渡すこと。乱数でなければ同期は崩れない。
    /// </summary>
    /// <param name="shakeVariant">揺れの向きをずらす値。全クライアントで同一である必要がある</param>
    async UniTask ShakeBowlPhysicallyAsync(int shakeVariant, CancellationToken cancellationToken)
    {
        Vector3 restPosition = m_BowlRigidbody.position;
        Quaternion restRotation = m_BowlRigidbody.rotation;
        Transform parent = m_DiceRoot.parent;
        float stepDuration = m_BowlShakeDuration / (m_BowlShakeCount + 1);
        if (CanPlayAudio)
        {
            s_BowlScrapeAudioOwner = this;
            AudioManager.Instance?.StartChinchiroBowlScrapeLoopSE();
        }
        try
        {
            for (int i = 0; i <= m_BowlShakeCount; i++)
            {
                if (i == m_BowlShakeCount)
                {
                    // 最後は必ず静止位置・静止姿勢へ戻す（次の持ち上げ演出の起点になる）
                    await MoveBowlWorldAsync(restPosition, restRotation, stepDuration, cancellationToken);
                    break;
                }

                // 1ステップごとに向きを反転させる。隣り合うステップが同じ側に出ると
                // 振れ幅（＝ダイスへ加わる力）が死ぬため、符号は必ず交互にする
                // 休眠に入ったダイスは、kinematic な丼が動いても起きない（Play Modeで実測）。
                // 起こさずに揺らすと、そのロールではダイスが1ミリも動かず出目が前回のまま固定される
                WakeDiceBodies();

                float sign = (i % 2 == 0) ? 1f : -1f;
                // 単調な往復に見えないよう向きを少しずつずらす。開始方向はロールごとに変える
                float angle = shakeVariant * 0.83f + i * 0.7f;
                float amount = 0.7f + 0.3f * Mathf.Abs(Mathf.Sin(i * 1.3f));
                Vector3 localOffset = new Vector3(
                    Mathf.Cos(angle) * m_BowlShakeDistanceX * amount * sign,
                    m_BowlShakeLiftHeight * amount,
                    Mathf.Sin(angle) * m_BowlShakeDistanceZ * amount * sign);
                Vector3 worldOffset = parent != null ? parent.TransformVector(localOffset) : localOffset;

                // Bowlのローカル軸で回す（被せ中は上下反転しているが、Yawは反転しても回転軸は同じ）。
                // 傾きにも amount を掛ける。掛けないと弱いステップでも縁が最大まで沈む
                float tilt = m_BowlShakeTiltDegrees * amount * sign;
                Quaternion spin = Quaternion.Euler(
                    -Mathf.Sin(angle) * tilt,
                    m_BowlShakeYawDegrees * amount * sign,
                    Mathf.Cos(angle) * tilt);
                await MoveBowlWorldAsync(
                    restPosition + worldOffset, restRotation * spin, stepDuration, cancellationToken);
            }
        }
        finally
        {
            StopOwnedBowlScrapeAudio();
        }

        // 丼を被せたまま静止を待つ。丼を上げてから待つと、丼のコライダーが既にOFFなので
        // 転がっているダイスが畳の外まで出てしまう。
        // 擦れループSEを止めた後に待つこと（丼はもう止まっているのに音だけ続いてしまう）。
        // ⚠️ 早送り倍率でこの待ちを縮めてはいけない。揺れ・落下・持ち上げの各Tweenは
        // 意図的に timeScale を適用していない（WaitForBowlTweenAsync 参照）ため、
        // ここだけ縮めると物理側の唯一のガードを削ることになる。
        await WaitForDiceRestAsync(m_BowlShakeSettleTimeout, cancellationToken);
    }

    /// <summary>
    /// 休眠中のダイスを起こす。丼は kinematic なので、いったん休眠したダイスは
    /// 丼が動いても自動では起きない（Play Modeで実測: 休眠後は振っても回転量が 0 rad）。
    /// 揺れの各ステップで呼ぶこと。
    /// </summary>
    void WakeDiceBodies()
    {
        if (m_DiceRigidbodies == null)
            return;
        for (int i = 0; i < m_DiceRigidbodies.Length; i++)
        {
            Rigidbody body = m_DiceRigidbodies[i];
            if (body != null && !body.isKinematic && body.IsSleeping())
                body.WakeUp();
        }
    }

    /// <summary>
    /// ダイスが静止するまで待つ（最大 <paramref name="timeoutSeconds"/> 秒）。位置は判定しない。
    /// 出目は物理で上を向いた面から読むため（<see cref="GetTopFaceValues"/>）、
    /// 動いている最中に読むと結果と表示が食い違う。
    /// </summary>
    async UniTask WaitForDiceRestAsync(float timeoutSeconds, CancellationToken cancellationToken)
    {
        if (timeoutSeconds <= 0f || m_DiceRigidbodies == null)
            return;

        float restLinearSqr = m_DiceRestLinearSpeed * m_DiceRestLinearSpeed;
        float restAngularSqr = m_DiceRestAngularSpeed * m_DiceRestAngularSpeed;
        float elapsed = 0f;
        while (elapsed < timeoutSeconds)
        {
            bool allResting = true;
            for (int i = 0; i < m_DiceRigidbodies.Length; i++)
            {
                Rigidbody body = m_DiceRigidbodies[i];
                if (body == null || body.isKinematic)
                    continue;
                if (body.linearVelocity.sqrMagnitude > restLinearSqr ||
                    body.angularVelocity.sqrMagnitude > restAngularSqr)
                {
                    allResting = false;
                    break;
                }
            }
            if (allResting)
                return;

            await UniTask.Yield(PlayerLoopTiming.FixedUpdate, cancellationToken);
            elapsed += Time.fixedDeltaTime;
        }
    }

    async UniTask MoveBowlWorldAsync(Vector3 targetPosition, Quaternion targetRotation, float duration, CancellationToken cancellationToken)
    {
        Vector3 startPosition = m_BowlRigidbody.position;
        Quaternion startRotation = m_BowlRigidbody.rotation;
        Tween tween = DOTween.To(() => 0f, progress =>
            {
                MoveBowlBodies(
                    Vector3.LerpUnclamped(startPosition, targetPosition, progress),
                    Quaternion.SlerpUnclamped(startRotation, targetRotation, progress));
            }, 1f, duration)
            .SetEase(Ease.Linear)
            .SetUpdate(UpdateType.Fixed);
        await WaitForBowlTweenAsync(tween, cancellationToken);
    }

    async UniTask WaitForBowlTweenAsync(Tween tween, CancellationToken cancellationToken)
    {
        m_PresentationTweens.Add(tween);
        tween.SetLink(gameObject);
        bool awaitCompleted = false;
        // Bowl の移動は Rigidbody.MovePosition/MoveRotation で物理挙動に直結しているため、
        // ここで timeScale を上げると実時間あたりの移動量が増え、ダイスへの衝突力が
        // 早送り倍率分だけ増加してしまう。
        // そのため Bowl の物理駆動 Tween には早送りの timeScale を適用しない。
        try
        {
            await tween.ToUniTask(TweenCancelBehaviour.CancelAwait, cancellationToken: cancellationToken);
            awaitCompleted = true;
        }
        finally
        {
            if (!awaitCompleted && tween.active)
                tween.Kill();
            m_PresentationTweens.Remove(tween);
        }
    }

    void MoveBowlBodies(Vector3 worldPosition, Quaternion worldRotation)
    {
        m_BowlRigidbody.MovePosition(worldPosition);
        m_BowlRigidbody.MoveRotation(worldRotation);
        for (int i = 0; i < m_BowlColliderRigidbodies.Length; i++)
        {
            Rigidbody body = m_BowlColliderRigidbodies[i];
            body.MovePosition(worldPosition + worldRotation * m_BowlColliderLocalPositions[i]);
            body.MoveRotation(worldRotation * m_BowlColliderLocalRotations[i]);
        }
    }

    Transform GetChipAnchor(int seatIndex)
    {
        if (seatIndex < 0)
            return m_PotAnchor;

        return seatIndex < m_SeatAnchors.Length
            ? m_SeatAnchors[seatIndex]?.ChipAnchor
            : m_DealerChipAnchor;
    }

    static bool TryGetSharedUi(
        out ModelUICameraCtrl.PlayCardUI.SharedGameUI sharedUi,
        out ModelUICameraCtrl modelUi)
    {
        modelUi = CameraManager.Instance?.ModelUICameraCtrl;
        sharedUi = modelUi?.PlayCard?.SharedUI;
        return sharedUi?.InputNumParent != null &&
               sharedUi.NumFieldPanel?.TMP != null &&
               sharedUi.DecisionButton != null;
    }

    async UniTask<int> WaitForSharedDecisionAsync(
        ModelUICameraCtrl.PlayCardUI.SharedGameUI sharedUi,
        ModelUICameraCtrl modelUi,
        CancellationToken cancellationToken,
        int maxBet)
    {
        var tcs = new UniTaskCompletionSource<int>();
        void SubmitDecision()
        {
            // 読み取れない入力は最小ベット（1チップ）にする。空欄も桁あふれも同じ扱い。
            // ここを上限にフォールバックさせると、消し間違い・押しすぎが全額ベットになる。
            // PlayCard 側（PlayCardCtrl の確定処理）も読み取り失敗は1にしているので、
            // 同じ数値入力UIで卓によって結果が割れないよう揃えてある。
            string input = sharedUi.NumFieldPanel.TMP.text;
            if (!int.TryParse(input, out int value))
                value = 1;
            tcs.TrySetResult(Mathf.Clamp(value, 1, maxBet));
        }

        EventTrigger decisionTrigger = GetOrAddEventTrigger(sharedUi.DecisionButton);
        EventTrigger.Entry decisionEntry = new EventTrigger.Entry { eventID = EventTriggerType.PointerClick };
        decisionEntry.callback.AddListener(_ => SubmitDecision());
        decisionTrigger.triggers.Add(decisionEntry);
        Button decisionButton = null;
        if (sharedUi.DecisionButton.TryGetComponent(out decisionButton))
            decisionButton.onClick.AddListener(SubmitDecision);

        bool restoreCancelButtonActive = false;
        bool cancelButtonActive = false;
        if (sharedUi.BetCancelButton != null)
        {
            restoreCancelButtonActive = true;
            cancelButtonActive = sharedUi.BetCancelButton.activeSelf;
            sharedUi.BetCancelButton.SetActive(false);
        }

        m_IsBetInputOpen = true;
        try
        {
            sharedUi.InputNumParent.gameObject.SetActive(true);
            await modelUi.ShowNumInput();
            CameraManager.Instance?.UICanvasCtrl?.FocusPlayCardInputDefaultTarget();
            return await tcs.Task.AttachExternalCancellation(cancellationToken);
        }
        finally
        {
            decisionTrigger.triggers.Remove(decisionEntry);
            if (decisionButton != null)
                decisionButton.onClick.RemoveListener(SubmitDecision);
            try
            {
                await modelUi.HideNumInput();
            }
            finally
            {
                // フェード中に中止ボタンを復活させない。キャンセル時も元の設定へ戻す。
                sharedUi.InputNumParent.gameObject.SetActive(false);
                if (restoreCancelButtonActive && sharedUi.BetCancelButton != null)
                    sharedUi.BetCancelButton.SetActive(cancelButtonActive);
                m_IsBetInputOpen = false;
            }
        }
    }

    static EventTrigger GetOrAddEventTrigger(GameObject target)
    {
        if (!target.TryGetComponent(out EventTrigger trigger))
            trigger = target.AddComponent<EventTrigger>();
        trigger.triggers ??= new List<EventTrigger.Entry>();
        return trigger;
    }
}

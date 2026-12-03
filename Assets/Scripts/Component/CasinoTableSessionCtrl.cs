using Cysharp.Threading.Tasks;
using SpaceCasino.Casino;
using System;
using System.Threading;
using UnityEngine;
using TextImport;

/// <summary>
/// カジノ惑星の軌道カメラから卓をクリックしてゲームを開始するセッション制御。
/// 卓は球面配置のまま傾いた状態でプレイする（惑星整列回転は廃止）。
/// ゲームカメラの Yaw/Pitch 分解基準フレームに卓の回転を設定する。
/// 卓の重力は各ゲームが対象のRigidbodyへ適用し、ここでは変更しない。
/// インタラクト時に惑星・卓・カメラは一切動かない（着席時のゲーム側カメラ移動のみ）。
/// HomeScene 専用。CasinoScene には配置しない。
/// </summary>
public sealed class CasinoTableSessionCtrl : MonoBehaviour
{
    [Header("参照")]
    [SerializeField, Tooltip("シーンの UIcanvasCtrl")]
    UIcanvasCtrl m_UICanvasCtrl;

    [SerializeField, Tooltip("ホームカメラの移動制御（Main Camera Parent 上）")]
    Home_CameraMoveCtrl m_HomeCameraMoveCtrl;

    [SerializeField, Tooltip("HomeScene の Main Camera（Base カメラ）の GameObject")]
    GameObject m_HomeCameraObject;

    [SerializeField, Tooltip("ゲーム用カメラリグのルート（pfb_CasinoWalkRig。初期非アクティブ・m_EnableControlOnStart=false）")]
    GameObject m_GameCameraRigRoot;

    [SerializeField, Tooltip("プレイヤーデータ（所持チップ0のときはセッションを開始しない）")]
    CharaSO m_PlayerData;

    [Header("レイキャスト設定")]
    [SerializeField, Tooltip("卓のレイヤー（Roulette / Slot / PlayCard / Chinchiro）")]
    LayerMask m_TableLayers;

    [SerializeField, Tooltip("視線を遮る物のレイヤー（惑星本体など）。卓より手前にあればホバー無効")]
    LayerMask m_BlockerLayers;

    [SerializeField, Min(1f), Tooltip("卓レイキャストの最大距離。歩いて近づいた卓だけをホバーさせるため短くする（プレイヤーカメラは地表 +5m にいる）")]
    float m_RayDistance = 12f;

    [Header("セッション設定")]
    [SerializeField, Min(1f), Tooltip("InteractEvent 後にゲーム開始（IsCasinoPlaying=true）を待つ最大秒数")]
    float m_GameStartTimeoutSeconds = 15f;

    [SerializeField, Min(0f), Tooltip("ゲーム終了検知後、ゲーム側の終了処理（カメラ復帰tween等）を待つ猶予秒数")]
    float m_GameEndGraceSeconds = 0.4f;

    ICasinoInteractable m_Hovered;
    bool m_SessionActive;
    bool m_InteractDeclined;
    LocalizationLanguage m_HoverLanguage;

    void Start()
    {
        MonitorLoopAsync(this.GetCancellationTokenOnDestroy()).Forget();
    }

    void OnDisable()
    {
        ClearHover();
    }

    /// <summary>カジノ惑星滞在中のみ卓ホバー/クリックを監視するループ</summary>
    async UniTaskVoid MonitorLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            await UniTask.Yield(PlayerLoopTiming.Update, ct);

            if (!isActiveAndEnabled || m_SessionActive || m_UICanvasCtrl == null)
                continue;
            if (!m_UICanvasCtrl.IsAtCasinoPlanet ||
                m_UICanvasCtrl.IsMovingToPlanet ||
                m_UICanvasCtrl.IsCinematicInputBlocked ||
                m_UICanvasCtrl.IsTutorialRadialVisible ||
                m_UICanvasCtrl.IsInGameJoinConfirmationOpen ||
                m_UICanvasCtrl.IsCameraControlBlockedByUi ||
                (m_PlayerData != null && m_PlayerData.StarChip <= 0))
            {
                ClearHover();
                continue;
            }

            UpdateHover();

            if (m_Hovered != null && m_UICanvasCtrl.WasTableInteractPressedThisFrame())
            {
                RunSessionAsync(m_Hovered, ct).Forget();
            }
        }
    }

    /// <summary>ホームカメラから卓レイキャストしてホバー状態を更新する</summary>
    void UpdateHover()
    {
        Camera cam = m_HomeCameraObject != null ? m_HomeCameraObject.GetComponent<Camera>() : null;
        if (cam == null || !cam.isActiveAndEnabled)
        {
            ClearHover();
            return;
        }

        // カーソルを出したままキーを押しても、直前に指していた卓を対象にする。
        Vector2 screenPos = m_UICanvasCtrl.GetTableInteractionScreenPosition();

        Ray ray = cam.ScreenPointToRay(screenPos);
        ICasinoInteractable hit = RaycastTable(ray);
        LocalizationLanguage language = m_UICanvasCtrl.CurrentLanguage;
        if (hit == m_Hovered && (hit == null || m_HoverLanguage == language))
            return;

        m_Hovered = hit;
        m_HoverLanguage = language;
        if (m_Hovered != null)
        {
            string prompt = m_Hovered is OrbitRouletteTable ? language switch
            {
                LocalizationLanguage.EN => "Orbit Roulette",
                LocalizationLanguage.CN => "轨道轮盘",
                LocalizationLanguage.RU => "Орбитальная рулетка",
                LocalizationLanguage.KO => "오비트 룰렛",
                _ => m_Hovered.InteractionPrompt
            } : m_Hovered.InteractionPrompt;
            m_UICanvasCtrl.DisplayInteractionPrompt(prompt, InteractPromptKind.TableSeat, m_Hovered.Owner);
        }
        else
            m_UICanvasCtrl.HideInteractionPrompt();
    }

    /// <summary>卓レイヤーと遮蔽物レイヤーをまとめてレイキャストし、最も手前が卓ならそれを返す</summary>
    ICasinoInteractable RaycastTable(Ray ray)
    {
        int mask = m_TableLayers.value | m_BlockerLayers.value;
        if (!Physics.Raycast(ray, out RaycastHit hitInfo, m_RayDistance, mask, QueryTriggerInteraction.Collide))
            return null;

        // 惑星本体などが手前にある場合はホバー無効（裏側の卓をクリックさせない）
        if ((m_TableLayers.value & (1 << hitInfo.collider.gameObject.layer)) == 0)
            return null;

        var hall = hitInfo.collider.GetComponentInParent<RouletteHallBarrier>();
        if (hall != null && hall.BlocksSight(ray, hitInfo.distance))
            return null;

        if (hitInfo.collider.TryGetComponent<ICasinoInteractable>(out var interactable))
            return interactable;
        return hitInfo.collider.GetComponentInParent<ICasinoInteractable>();
    }

    void ClearHover()
    {
        if (m_Hovered == null)
            return;
        m_Hovered = null;
        if (m_UICanvasCtrl != null)
            m_UICanvasCtrl.HideInteractionPrompt();
    }

    /// <summary>卓基準のカメラへ切り替え、ゲーム終了後に惑星の視点へ戻す。</summary>
    async UniTask RunSessionAsync(ICasinoInteractable interactable, CancellationToken ct)
    {
        if (m_SessionActive || interactable?.Owner == null)
            return;
        if (m_GameCameraRigRoot == null || m_HomeCameraObject == null)
        {
            Debug.LogWarning("[CasinoTableSessionCtrl] 参照未設定のためセッションを開始できません。", this);
            return;
        }
        // 所持チップ0はインタラクト不可（仕様）
        if (m_PlayerData != null && m_PlayerData.StarChip <= 0)
        {
            Debug.LogWarning("[CasinoTableSessionCtrl] チップが0のためゲームに参加できません。");
            return;
        }

        m_SessionActive = true;
        ClearHover();
        m_UICanvasCtrl.IsCasinoPlazaModeActive = true;
        if (m_HomeCameraMoveCtrl != null)
        {
            // インタラクト前の軌道カメラ内部状態を退避（終了時に完全復元してクリック時の視点ジャンプを防ぐ）
            m_HomeCameraMoveCtrl.CaptureCasinoSessionCameraState();
            m_HomeCameraMoveCtrl.DisableCameraControlForGameplayUi(true);
        }

        // 卓ローカルライト（あれば）をプレイ中の強点灯へ切り替える
        CasinoTableLight tableLight = interactable.Owner.GetComponentInChildren<CasinoTableLight>(true);

        try
        {
            Transform table = interactable.Owner.transform;

            if (tableLight != null)
                tableLight.SetPlayMode(true);

            // ホームカメラのポーズ・FOVを退避してからカメラを切り替える
            Transform homeCam = m_HomeCameraObject.transform;
            Vector3 handoffPosition = homeCam.position;
            Quaternion handoffRotation = homeCam.rotation;
            Camera homeCamera = m_HomeCameraObject.GetComponent<Camera>();
            float handoffFov = homeCamera != null ? homeCamera.fieldOfView : 60f;

            // AudioListener の二重化を避けるため、ホームカメラを先に無効化する
            var rigMoveCtrl = m_GameCameraRigRoot.GetComponent<Casino_CameraMoveCtrl>();
            m_HomeCameraObject.SetActive(false);
            m_GameCameraRigRoot.SetActive(true);

            // リグの Start/OnEnable（CameraManager 登録・InputAction 構築）完了を待ってからゲームを開始する。
            // 同一フレームで InteractEvent を発火するとゲーム側が未初期化の InputAction に触れて NRE になる
            await UniTask.WaitUntil(
                () => CameraManager.Instance != null && CameraManager.Instance.Casino_MainCameraCtrl == rigMoveCtrl,
                cancellationToken: ct);
            if (m_UICanvasCtrl.IsInGameJoinConfirmationOpen || m_UICanvasCtrl.IsCinematicInputBlocked)
                return;
            rigMoveCtrl.DisableCameraControl(true);

            // 卓の傾きをカメラ Yaw/Pitch 分解の基準フレームに設定する（傾いた卓でも着席視点が水平になる）
            rigMoveCtrl.SetReferenceFrame(table.rotation);

            // リグの初期化完了後に、ホームカメラと完全一致するポーズを設定する
            // （ルートに全回転・子カメラはローカル恒等・FOVも一致させ、切替時の視点ジャンプをゼロにする）
            m_GameCameraRigRoot.transform.SetPositionAndRotation(handoffPosition, handoffRotation);
            if (rigMoveCtrl.MainCamera != null)
            {
                Transform rigCamTr = rigMoveCtrl.MainCamera.transform;
                rigCamTr.localPosition = Vector3.zero;
                rigCamTr.localRotation = Quaternion.identity;
                rigMoveCtrl.MainCamera.fieldOfView = handoffFov;
            }
            // ゲーム側が着席前の保存・復元に使う内部Yaw/Pitchも現ポーズへ同期する（基準フレーム相対）
            Vector3 handoffEuler = (Quaternion.Inverse(table.rotation) * handoffRotation).eulerAngles;
            rigMoveCtrl.SyncYawPitch(
                handoffEuler.y,
                handoffEuler.x > 180f ? handoffEuler.x - 360f : handoffEuler.x);

            // 着席拒否（満席・進行中・他卓アクティブ等）でゲームが始まらない場合に、
            // タイムアウト（最大 m_GameStartTimeoutSeconds 秒）を待たず即座に復帰できるよう
            // 拒否通知イベントを購読する。購読は InteractEvent 発火の前に行う（取りこぼし防止）。
            m_InteractDeclined = false;
            m_UICanvasCtrl.OnCasinoInteractDeclined += OnCasinoInteractDeclined;

            // ゲーム開始
            interactable.InteractEvent?.Invoke();

            // ゲーム開始（IsCasinoPlaying=true）を待つ。着席拒否（m_InteractDeclined）でも待機を打ち切る。
            // タイムアウト時はゲーム側が開始を拒否したとみなす。
            var startWaitCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            bool timedOut = await UniTask
                .WaitUntil(() => m_UICanvasCtrl.IsCasinoPlaying || m_InteractDeclined, cancellationToken: startWaitCts.Token)
                .TimeoutWithoutException(
                    TimeSpan.FromSeconds(m_GameStartTimeoutSeconds),
                    taskCancellationTokenSource: startWaitCts);
            startWaitCts.Dispose();
            if (!timedOut && !m_InteractDeclined)
            {
                if (interactable.Owner.TryGetComponent<PlayCardCtrl>(out _) ||
                    interactable.Owner.TryGetComponent<RouletteCtrl>(out _) ||
                    interactable.Owner.TryGetComponent<ChinchiroCtrl>(out _))
                    SpaceCasino.Rendering.ScreenEffectsController.SetTable(interactable.Owner.transform);
                // ゲーム終了（IsCasinoPlaying=false）まで待機
                await UniTask.WaitUntil(() => !m_UICanvasCtrl.IsCasinoPlaying, cancellationToken: ct);
                // ゲーム側の終了処理（カメラ復帰tween等）が完了する猶予
                await UniTask.Delay(TimeSpan.FromSeconds(m_GameEndGraceSeconds), cancellationToken: ct);
            }
        }
        finally
        {
            SpaceCasino.Rendering.ScreenEffectsController.SetTable(null);
            // 拒否通知イベントの購読を解除する（未購読でも -= は安全）
            if (m_UICanvasCtrl != null)
                m_UICanvasCtrl.OnCasinoInteractDeclined -= OnCasinoInteractDeclined;

            // Play終了・シーン破棄中は復元処理を行わない（破棄済みオブジェクトへのアクセスで
            // MissingReferenceException / ObjectDisposedException が出るのを防ぐ）。
            // Unityの破棄チェックが効くよう、?.（C#のnull条件演算子）は使わない
            bool isTearingDown = this == null || !gameObject.scene.isLoaded;
            if (!isTearingDown)
            {
                // 卓ライトを常時弱点灯へ戻す
                if (tableLight != null)
                    tableLight.SetPlayMode(false);

                // ゲーム終了時に EnableCameraControl が呼ばれても歩行させない
                var rigCtrl = CameraManager.Instance != null ? CameraManager.Instance.Casino_MainCameraCtrl : null;
                if (rigCtrl != null)
                {
                    rigCtrl.DisableCameraControl();
                    rigCtrl.ResetReferenceFrame();
                }

                if (m_GameCameraRigRoot != null)
                    m_GameCameraRigRoot.SetActive(false);
                if (m_HomeCameraObject != null)
                    m_HomeCameraObject.SetActive(true);

                if (m_HomeCameraMoveCtrl != null)
                    m_HomeCameraMoveCtrl.RestoreCasinoSessionCameraState();
                if (m_UICanvasCtrl != null)
                    m_UICanvasCtrl.IsCasinoPlazaModeActive = false;

                // ゲーム終了後は惑星の通常状態（カーソル非表示＋操作可能）へ戻す。
                // これをしないと軌道カメラは操作無効・カーソル表示のまま残り、
                // 再度クリックするまで視点を動かせない（着陸直後と挙動を揃える）。
                if (m_HomeCameraMoveCtrl != null)
                    m_HomeCameraMoveCtrl.EnableCameraControlForGameplay();
            }
            m_SessionActive = false;
        }
    }

    /// <summary>着席拒否通知を受けて、開始待ちを即中断するためのフラグを立てる</summary>
    void OnCasinoInteractDeclined()
    {
        m_InteractDeclined = true;
    }
}

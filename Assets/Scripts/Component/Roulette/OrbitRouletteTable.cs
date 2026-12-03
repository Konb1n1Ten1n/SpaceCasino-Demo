using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using Mirror;
using SpaceCasino.Network;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;

namespace SpaceCasino.Casino
{
    public sealed partial class OrbitRouletteTable : MonoBehaviour, ICasinoInteractable
    {
        [SerializeField] string m_InteractionPrompt = "オービット・ルーレット";
        [SerializeField] UnityEvent m_InteractEvent = new();
        [SerializeField] UnityEvent m_ReleaseEvent = new();
        [SerializeField] CharaSO m_PlayerData;
        [SerializeField] OrbitRouletteWheel m_Wheel;
        [SerializeField] OrbitRouletteView m_View;
        [SerializeField, Min(.1f)] float m_SpinTimeout = 15f;

        UIcanvasCtrl m_Ui;
        Casino_CameraMoveCtrl m_Camera;
        Vector3 m_EntryPosition;
        Quaternion m_EntryRotation;
        float m_EntryFov;
        bool m_EntryCursor;
        CancellationTokenSource m_Seat;
        InputAction m_Cancel;
        BettingDividend? m_Selection;
        int m_Stake;
        int m_BonusPocket;
        bool m_Betting;
        bool m_Spinning;
        int m_Staked;
        int m_WinningPocket;
        int m_Payout;
        int m_Bonus;
        int m_Credited;
        bool m_Highest;
        double m_SpinDeadline;
        static UIcanvasCtrl s_PresentationUi;

        public GameObject Owner => gameObject;
        public static bool IsSoloSession => !NetworkClient.active && !NetworkServer.active;
        internal static bool IsPresentingFor(UIcanvasCtrl ui) => ui != null && s_PresentationUi == ui;
        public string InteractionPrompt { get => m_InteractionPrompt; set => m_InteractionPrompt = value; }
        public UnityEvent InteractEvent { get => m_InteractEvent; set => m_InteractEvent = value; }
        public UnityEvent ReleaseEvent { get => m_ReleaseEvent; set => m_ReleaseEvent = value; }

        void Awake()
        {
            m_InteractEvent.AddListener(Enter);
            m_ReleaseEvent.AddListener(Leave);
            m_Wheel.Settled += Settle;
            m_Cancel = new InputAction("Orbit Roulette Cancel", InputActionType.Button);
            m_Cancel.AddBinding("<Keyboard>/escape");
            m_Cancel.AddBinding("<Gamepad>/buttonEast");
            m_Cancel.performed += Cancel;
            if (m_NetworkSession != null) m_NetworkSession.RegisterOrbitAuthority(RunOrbitAuthorityRoundAsync);
            PrepareLights();
            ClearLights();
        }

        void OnDisable()
        {
            m_SeatClaim?.Cancel();
            EndSeat();
        }

        void OnDestroy()
        {
            m_InteractEvent.RemoveListener(Enter);
            m_ReleaseEvent.RemoveListener(Leave);
            if (m_Wheel != null) m_Wheel.Settled -= Settle;
            m_Cancel?.Dispose();
            DisposeLights();
        }

        void Enter() => EnterAsync().Forget();

        async UniTask EnterAsync()
        {
            if (!isActiveAndEnabled || m_Seat != null || m_SeatClaim != null) return;
            var manager = CameraManager.Instance;
            if (manager == null || !CanEnter(manager.UICanvasCtrl, manager.Casino_MainCameraCtrl)) return;
            var ui = manager.UICanvasCtrl;
            var camera = manager.Casino_MainCameraCtrl;

            if (IsSoloSession)
            {
                BeginSeat(manager, ui, camera);
                BindView();
                NextBet();
                m_CameraTween?.Complete();
                return;
            }

            if (m_NetworkSession == null || !m_NetworkSession.IsNetworkTable)
            {
                ui.ShowTableSeatClaimFailedNotice(TableSeatClaimResult.Unavailable);
                return;
            }

            if (m_PlayerData.StarChip < OrbitRouletteRules.MinimumStake)
            {
                ui.ShowTableSeatClaimFailedNotice(m_View.MinimumStakeNotice);
                return;
            }

            using var claim = CancellationTokenSource.CreateLinkedTokenSource(destroyCancellationToken);
            m_SeatClaim = claim;
            try
            {
                var result = await m_NetworkSession.RequestSeatAsync(claim.Token);
                if (result != TableSeatClaimResult.Seated)
                {
                    if (ui != null) ui.ShowTableSeatClaimFailedNotice(result);
                    return;
                }

                if (manager == null || manager.Casino_MainCameraCtrl != camera || !CanEnter(ui, camera) ||
                    !HasNetworkSeat)
                {
                    ReleaseNetworkSeat();
                    if (ui != null) ui.ShowTableSeatClaimFailedNotice(TableSeatClaimResult.Unavailable);
                    return;
                }

                m_IsNetworkSeat = true;
                BeginSeat(manager, ui, camera);
                RunNetworkSeatAsync(m_Seat.Token).Forget();
            }
            catch (OperationCanceledException) when (claim.IsCancellationRequested) { }
            catch (Exception exception)
            {
                Debug.LogException(exception, this);
                if (m_Seat != null) EndSeat();
                else
                {
                    m_IsNetworkSeat = false;
                    ReleaseNetworkSeat();
                }
                if (ui != null) ui.ShowTableSeatClaimFailedNotice(TableSeatClaimResult.Unavailable);
            }
            finally { m_SeatClaim = null; }
        }

        bool CanEnter(UIcanvasCtrl ui, Casino_CameraMoveCtrl camera) =>
            isActiveAndEnabled && ui != null && !ui.IsCasinoPlaying && m_PlayerData != null &&
            camera != null && camera.MainCamera != null;

        void BeginSeat(CameraManager manager, UIcanvasCtrl ui, Casino_CameraMoveCtrl camera)
        {
            m_Ui = ui;
            m_Camera = camera;
            m_EntryPosition = m_Camera.transform.position;
            m_EntryRotation = m_Camera.transform.rotation;
            m_EntryFov = manager.FOVFitter.fieldOfViewDegree;
            m_EntryCursor = Cursor.visible;
            m_Seat = CancellationTokenSource.CreateLinkedTokenSource(destroyCancellationToken);
            s_PresentationUi = m_Ui;
            m_Ui.IsCasinoPlaying = true;
            m_Camera.DisableCameraControl(true);
            m_Camera.DisableCameraAction?.Disable();
            Cursor.visible = true;
            m_Cancel.Enable();
        }

        void BindView() =>
            m_View.Bind(m_Camera.MainCamera, SetMatFocus, SelectBet, ChangeStake, TrySpin, NextBet, Leave, SkipBonus);

        void NextBet()
        {
            if (m_IsNetworkSeat)
            {
                if (HasNetworkSeat && m_NetworkSession.IsLocalSeatOwner && !m_Spinning)
                    m_NetworkSession.CmdRequestOrbitNext(m_LocalOrbitRound);
                return;
            }
            if (m_Seat == null || m_Spinning || m_Betting) return;
            m_Wheel.ResetWheel();
            OpenBet(UnityEngine.Random.Range(1, OrbitRouletteRules.PocketCount));
        }

        void OpenBet(int bonusPocket)
        {
            m_Wheel.ClearPocketStrips();
            ClearLights();
            m_Selection = null;
            m_Stake = OrbitRouletteRules.MinimumStake;
            m_BonusPocket = bonusPocket;
            m_Wheel.MarkPocket(m_BonusPocket);
            m_Betting = true;
            MoveCamera(m_BetCamera);
            m_View.ShowBet(m_BonusPocket);
            RefreshBet();
        }

        void SelectBet(BettingDividend bet)
        {
            if (!m_Betting || m_Staked != 0 || !OrbitRouletteRules.IsAvailable(bet)) return;
            m_Selection = bet;
            m_Wheel.ShowBetPockets(bet);
            AudioManager.Instance?.PlaySE(SeType.RouletteBetConfirm);
            RefreshBet();
        }

        void ChangeStake(int delta)
        {
            if (!m_Betting || m_Staked != 0) return;
            int maximum = Mathf.Min(OrbitRouletteRules.MaximumStake, m_PlayerData.StarChip);
            if (maximum < OrbitRouletteRules.MinimumStake) return;
            m_Stake = Mathf.Clamp(m_Stake + delta, OrbitRouletteRules.MinimumStake, maximum);
            RefreshBet();
        }

        void RefreshBet()
        {
            if (m_IsNetworkSeat)
                m_View.UpdateNetworkBet(m_Selection, m_Stake, m_BonusPocket, m_PlayerData.StarChip,
                    m_Staked != 0, m_OrbitBetAccepted, CanRequestOrbitSpin);
            else
                m_View.UpdateBet(m_Selection, m_Stake, m_BonusPocket, m_PlayerData.StarChip);
        }

        void TrySpin()
        {
            if (m_IsNetworkSeat)
            {
                ConfirmOrbitBetOrSpin();
                return;
            }
            if (!m_Betting || !m_Selection.HasValue ||
                !OrbitRouletteRules.CanSpin(m_Selection.Value, m_Stake, m_PlayerData.StarChip)) return;

            PrepareSpinPresentation();
            // 決着まで賭け金を予約し、途中で保存されても残高から差し引かない。
            m_Staked = m_Stake;
            m_SpinDeadline = Time.realtimeSinceStartupAsDouble + m_SpinTimeout;
            RunSpinAsync(m_Seat.Token).Forget();
        }

        void PrepareSpinPresentation()
        {
            StopMatFraming();
            m_Betting = false;
            m_Spinning = true;
            m_SkipBonus = false;
            m_WinningPocket = -1;
            m_Payout = m_Bonus = m_Credited = 0;
            m_Highest = false;
        }

        void Settle(int number)
        {
            if (m_IsNetworkSeat || !m_Spinning || m_Staked == 0 || m_Seat == null || !m_Selection.HasValue ||
                Time.realtimeSinceStartupAsDouble >= m_SpinDeadline) return;
            int roll = number == m_BonusPocket && OrbitRouletteRules.Covers(m_Selection.Value, number)
                ? UnityEngine.Random.Range(0, 100) : 0;
            ResolveBet(number, roll);
        }

        void ResolveBet(int number, int roll)
        {
            var (payout, bonus, highest) =
                OrbitRouletteRules.Settle(m_Selection.Value, m_Staked, number, m_BonusPocket, roll);
            int balance = m_PlayerData.StarChip;
            int stake = m_Staked;
            if (!OrbitRouletteRules.TryResolveStake(ref m_Staked, balance, payout + bonus, out int settledBalance)) return;
            m_PlayerData.StarChip = settledBalance;
            m_Credited = m_PlayerData.StarChip - (balance - stake);
            (m_Payout, m_Bonus, m_Highest) = (payout, bonus, highest);
            m_WinningPocket = number;
        }

        void Cancel(InputAction.CallbackContext _)
        {
            if (!m_View.TryBack()) Leave();
        }

        void Leave()
        {
            if (m_Spinning) return;
            if (m_IsNetworkSeat && HasNetworkSeat)
            {
                var seat = m_NetworkSession.GetSeat(m_NetworkSession.LocalSeatIndex);
                m_NetworkSession.CmdRequestOrbitLeave(seat.OrbitSeatId, m_OrbitResultDisplayed ? m_LocalOrbitRound : 0);
                return;
            }
            EndSeat();
        }

        void EndSeat()
        {
            if (m_Seat == null) return;
            var seat = m_Seat;
            bool networkSeat = m_IsNetworkSeat;
            if (networkSeat && m_NetworkSession != null) ApplyOrbitSettlement(m_NetworkSession.OrbitRound);
            m_IsNetworkSeat = false;
            m_Seat = null;
            if (networkSeat) ReleaseNetworkSeat();
            seat.Cancel();
            seat.Dispose();
            m_Cancel.Disable();
            StopMatFraming();
            m_CameraTween?.Kill();
            m_Staked = 0;
            m_Betting = m_Spinning = false;
            if (!networkSeat) m_Wheel.Freeze();
            m_Wheel.MarkPocket(-1);
            m_Wheel.ClearPocketStrips();
            ClearLights();
            m_View.Close();

            if (m_Camera != null && CameraManager.Instance != null &&
                CameraManager.Instance.Casino_MainCameraCtrl == m_Camera)
            {
                m_Camera.transform.position = m_EntryPosition;
                m_Camera.SnapToRotation(m_EntryRotation);
                m_Camera.DisableCameraAction?.Enable();
                CameraManager.Instance.FOVFitter.fieldOfViewDegree = m_EntryFov;
                CameraManager.Instance.FOVFitter.ApplyImmediately();
            }
            if (s_PresentationUi == m_Ui) s_PresentationUi = null;
            if (m_Ui != null)
            {
                m_Ui.IsCasinoPlaying = false;
                m_Ui.ApplyChipsHeldUI();
            }
            Cursor.visible = m_EntryCursor;
            m_Camera = null;
            m_Ui = null;
        }
    }
}

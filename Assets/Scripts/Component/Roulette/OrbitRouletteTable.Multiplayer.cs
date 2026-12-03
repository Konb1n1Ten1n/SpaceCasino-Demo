using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Mirror;
using SpaceCasino.Network;
using UnityEngine;

namespace SpaceCasino.Casino
{
    public sealed partial class OrbitRouletteTable
    {
        const float WheelStreamInterval = .02f;
        const float ResultPresentationSeconds = 3.4f;
        const float ResultWaitSeconds = 10f;

        [SerializeField] CasinoTableSession m_NetworkSession;

        CancellationTokenSource m_SeatClaim;
        bool m_IsNetworkSeat;
        bool m_OrbitLobbyOpen;
        bool m_OrbitBetAccepted;
        bool m_OrbitResultDisplayed;
        int m_LocalOrbitRound;
        int m_OrbitBetRequest;

        public CasinoTableSession NetworkSession => m_NetworkSession;
        bool HasNetworkSeat => m_NetworkSession != null && m_NetworkSession.IsNetworkTable &&
            m_NetworkSession.LocalSeatIndex >= 0;

        bool CanRequestOrbitSpin => HasNetworkSeat && m_NetworkSession.IsLocalSeatOwner &&
            m_NetworkSession.AllSeatedBetConfirmed && m_NetworkSession.OrbitRound.Phase == OrbitRoundPhase.Betting;

        void ConfirmOrbitBetOrSpin()
        {
            if (!HasNetworkSeat || !m_Betting || m_NetworkSession.OrbitRound.Id != m_LocalOrbitRound ||
                m_NetworkSession.OrbitRound.Phase != OrbitRoundPhase.Betting) return;

            if (m_OrbitBetAccepted && CanRequestOrbitSpin)
            {
                m_NetworkSession.CmdRequestOrbitSpin(m_LocalOrbitRound);
                return;
            }

            if (m_Staked != 0 || !m_Selection.HasValue ||
                !OrbitRouletteRules.CanSpin(m_Selection.Value, m_Stake, m_PlayerData.StarChip)) return;

            m_Staked = m_Stake;
            var seat = m_NetworkSession.GetSeat(m_NetworkSession.LocalSeatIndex);
            m_NetworkSession.CmdConfirmOrbitBet(seat.OrbitSeatId, m_LocalOrbitRound, ++m_OrbitBetRequest,
                (int)m_Selection.Value, m_Stake);
            RefreshBet();
        }

        void OnOrbitBetReceipt(int round, int request, bool accepted)
        {
            if (!m_IsNetworkSeat || round != m_LocalOrbitRound || request != m_OrbitBetRequest ||
                m_Staked == 0 || m_OrbitBetAccepted)
                return;

            m_OrbitBetAccepted = accepted;
            if (!accepted) m_Staked = 0;
            if (m_Betting) RefreshBet();
        }

        void RefreshOrbitSeatControls()
        {
            if (!m_IsNetworkSeat || !HasNetworkSeat) return;
            if (m_Betting) RefreshBet();
            else m_View.SetNextAvailable(CanAdvanceOrbitResult);
        }

        bool CanAdvanceOrbitResult => m_NetworkSession.IsLocalSeatOwner &&
            m_PlayerData.StarChip >= OrbitRouletteRules.MinimumStake;

        async UniTask RunNetworkSeatAsync(CancellationToken token)
        {
            m_NetworkSession.OnOrbitBetReceipt += OnOrbitBetReceipt;
            m_NetworkSession.OnSeatsChanged += RefreshOrbitSeatControls;
            m_NetworkSession.OnNetworkRoundAborted += EndSeat;
            try
            {
                m_LocalOrbitRound = 0;
                m_OrbitResultDisplayed = false;
                if (!m_NetworkSession.GameStarted)
                {
                    m_OrbitLobbyOpen = true;
                    m_Ui.ShowTableLobby(m_NetworkSession);
                    await WaitForOrbitStateAsync(() => m_NetworkSession.GameStarted, token);
                    if (!HasNetworkSeat) return;
                    CloseOrbitLobby();
                }

                BindView();
                while (HasNetworkSeat)
                {
                    await WaitForOrbitStateAsync(() =>
                        m_NetworkSession.OrbitRound.Phase == OrbitRoundPhase.Betting &&
                        m_NetworkSession.OrbitRound.Id != m_LocalOrbitRound, token);
                    if (!HasNetworkSeat) break;

                    var round = m_NetworkSession.OrbitRound;
                    m_LocalOrbitRound = round.Id;
                    m_OrbitBetAccepted = false;
                    m_OrbitResultDisplayed = false;
                    m_Staked = 0;
                    if (!NetworkServer.active)
                    {
                        m_Wheel.ResetWheel();
                        m_NetworkSession.RegisterClientStreamTargets(round.Id, m_Wheel.GetNetworkStreamTargets());
                    }
                    OpenBet(round.BonusPocket);

                    await WaitForOrbitStateAsync(() => m_NetworkSession.OrbitRound.Phase != OrbitRoundPhase.Betting ||
                        m_NetworkSession.OrbitRound.Id != round.Id, token);
                    if (!HasNetworkSeat) break;

                    PrepareSpinPresentation();
                    ShowSpinPresentation();
                    await WaitForOrbitStateAsync(() => m_NetworkSession.OrbitRound.SettledRoundId == round.Id ||
                        m_NetworkSession.OrbitRound.Id != round.Id ||
                        m_NetworkSession.OrbitRound.Phase == OrbitRoundPhase.Idle, token);
                    if (!HasNetworkSeat || m_NetworkSession.OrbitRound.SettledRoundId != round.Id) break;

                    round = m_NetworkSession.OrbitRound;
                    m_NetworkSession.ApplyOrbitResultPose(round);
                    m_NetworkSession.RegisterClientStreamTargets(m_LocalOrbitRound, null);
                    ApplyOrbitSettlement(round);
                    await ShowRoundResultAsync(token);
                    m_OrbitResultDisplayed = true;
                    if (m_PlayerData.StarChip < OrbitRouletteRules.MinimumStake)
                    {
                        await UniTask.WhenAny(
                            WaitForOrbitStateAsync(() => m_NetworkSession.OrbitRound.Phase != OrbitRoundPhase.Result ||
                                m_NetworkSession.OrbitRound.Id != m_LocalOrbitRound, token),
                            UniTask.Delay(TimeSpan.FromSeconds(ResultPresentationSeconds),
                                DelayType.UnscaledDeltaTime, cancellationToken: token));
                        break;
                    }
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception exception) { Debug.LogException(exception, this); }
            finally
            {
                if (m_Seat != null && m_Seat.Token == token) EndSeat();
            }
        }

        void ApplyOrbitSettlement(OrbitRoundState round)
        {
            if (round.SettledRoundId == m_LocalOrbitRound && round.WinningPocket >= 0 &&
                m_OrbitBetAccepted && m_Staked != 0 && m_Selection.HasValue && m_PlayerData != null)
                ResolveBet(round.WinningPocket, round.BonusRoll);
        }

        UniTask WaitForOrbitStateAsync(Func<bool> condition, CancellationToken token) =>
            UniTask.WaitUntil(() => !HasNetworkSeat || condition(), cancellationToken: token);

        void CloseOrbitLobby()
        {
            if (!m_OrbitLobbyOpen) return;
            m_OrbitLobbyOpen = false;
            if (m_Ui != null) m_Ui.HideTableLobby();
        }

        void ReleaseNetworkSeat()
        {
            CloseOrbitLobby();
            if (m_NetworkSession == null) return;
            m_NetworkSession.OnOrbitBetReceipt -= OnOrbitBetReceipt;
            m_NetworkSession.OnSeatsChanged -= RefreshOrbitSeatControls;
            m_NetworkSession.OnNetworkRoundAborted -= EndSeat;
            m_NetworkSession.RegisterClientStreamTargets(m_LocalOrbitRound, null);
            m_NetworkSession.InvalidateDetachedInputRequests();
            if (HasNetworkSeat) m_NetworkSession.CmdLeaveSeat();
        }

        async UniTask RunOrbitAuthorityRoundAsync(CancellationToken token)
        {
            int pocket = -1;

            m_Wheel.ResetWheel();
            int bonusPocket = UnityEngine.Random.Range(1, OrbitRouletteRules.PocketCount);
            m_NetworkSession.ServerOpenOrbitBetting(bonusPocket);
            int streamId = m_NetworkSession.OrbitRound.Id;
            try
            {
                await UniTask.WaitUntil(() => m_NetworkSession.OrbitRound.Phase == OrbitRoundPhase.Spinning,
                    cancellationToken: token);
                var targets = m_Wheel.GetNetworkStreamTargets();
                double deadline = Time.realtimeSinceStartupAsDouble + m_SpinTimeout;
                void Landed(int result)
                {
                    if (Time.realtimeSinceStartupAsDouble < deadline) pocket = result;
                }

                m_Wheel.Settled += Landed;
                try
                {
                    m_Wheel.Launch(UnityEngine.Random.Range(0f, 360f), m_IsNetworkSeat);
                    m_NetworkSession.ServerBeginTransformStream(streamId, targets, WheelStreamInterval);
                    await UniTask.WaitUntil(() => pocket >= 0 || Time.realtimeSinceStartupAsDouble >= deadline,
                        cancellationToken: token);
                }
                finally
                {
                    m_Wheel.Settled -= Landed;
                    m_Wheel.Freeze();
                    if (m_NetworkSession != null && m_NetworkSession.isServer)
                        m_NetworkSession.ServerEndTransformStream(streamId);
                }

                int roll = pocket == bonusPocket ? UnityEngine.Random.Range(0, 100) : 0;
                m_NetworkSession.ServerSetOrbitResult(pocket, roll, targets);
                await UniTask.Delay(TimeSpan.FromSeconds(ResultPresentationSeconds), DelayType.UnscaledDeltaTime,
                    cancellationToken: token);
                double next = Time.realtimeSinceStartupAsDouble + ResultWaitSeconds;
                await UniTask.WaitUntil(() => m_NetworkSession.OrbitNextRequested || Time.realtimeSinceStartupAsDouble >= next,
                    cancellationToken: token);
            }
            finally
            {
                if (m_NetworkSession != null && m_NetworkSession.isServer) m_NetworkSession.ServerCloseOrbitRound();
            }
        }
    }
}

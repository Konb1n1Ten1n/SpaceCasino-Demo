using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Mirror;
using SpaceCasino.Casino;
using UnityEngine;

namespace SpaceCasino.Network
{
    public enum OrbitRoundPhase : byte { Idle, Betting, Spinning, Result }

    public struct OrbitRoundState
    {
        public int Id;
        public OrbitRoundPhase Phase;
        public int BonusPocket;
        public int SettledRoundId;
        public int WinningPocket;
        public int BonusRoll;
        public TableStreamFrame FinalPose;
    }

    public partial class CasinoTableSession
    {
        [SyncVar] OrbitRoundState m_OrbitRound;
        bool m_OrbitTable;
        bool m_OrbitNextRequested;
        int m_NextOrbitSeatId;
        readonly Dictionary<int, (int seatId, int requestId, bool accepted)> m_OrbitBetReceipts = new();

        public OrbitRoundState OrbitRound => m_OrbitRound;
        public bool OrbitNextRequested => m_OrbitNextRequested;
        public event Action<int, int, bool> OnOrbitBetReceipt;

        public void RegisterOrbitAuthority(Func<CancellationToken, UniTask> playRound)
        {
            m_OrbitTable = true;
            RegisterDetachedAuthority(playRound);
        }

        [Server]
        public void ServerOpenOrbitBetting(int bonusPocket)
        {
            m_OrbitNextRequested = false;
            m_OrbitBetReceipts.Clear();
            var round = m_OrbitRound;
            round.Id++;
            round.Phase = OrbitRoundPhase.Betting;
            round.BonusPocket = bonusPocket;
            m_OrbitRound = round;
        }

        [Command(requiresAuthority = false)]
        public void CmdConfirmOrbitBet(int seatId, int roundId, int requestId, int bet, int stake,
            NetworkConnectionToClient sender = null)
        {
            if (!m_OrbitTable || sender == null) return;
            int seat = FindOrbitSeat(ResolveSteamId(sender));
            bool accepted = seat >= 0 && m_Seats[seat].OrbitSeatId == seatId && m_OrbitRound.Id == roundId &&
                ServerResolveOrbitBetRequest(seat, requestId, (BettingDividend)bet, stake);
            TargetOrbitBetReceipt(sender, roundId, requestId, accepted);
        }

        bool ServerResolveOrbitBetRequest(int seat, int requestId, BettingDividend bet, int stake)
        {
            var state = m_Seats[seat];
            if (m_OrbitBetReceipts.TryGetValue(seat, out var previous) && previous.seatId == state.OrbitSeatId)
            {
                if (requestId == previous.requestId) return previous.accepted;
                if (requestId < previous.requestId) return false;
            }

            if (state.BetConfirmed) return false;
            bool accepted = GameStarted && m_OrbitRound.Phase == OrbitRoundPhase.Betting &&
                OrbitRouletteRules.CanSpin(bet, stake, int.MaxValue);
            m_OrbitBetReceipts[seat] = (state.OrbitSeatId, requestId, accepted);
            if (accepted) ServerSetSeatBetConfirmed(seat, true);
            return accepted;
        }

        [TargetRpc]
        void TargetOrbitBetReceipt(NetworkConnectionToClient sender, int roundId, int requestId, bool accepted) =>
            OnOrbitBetReceipt?.Invoke(roundId, requestId, accepted);

        [Command(requiresAuthority = false)]
        public void CmdRequestOrbitSpin(int roundId, NetworkConnectionToClient sender = null)
        {
            if (!CanAdvanceOrbitRound(roundId, OrbitRoundPhase.Betting, sender) || !AllSeatedBetConfirmed) return;
            ServerBeginRound();
            SetOrbitPhase(OrbitRoundPhase.Spinning);
        }

        [Server]
        public void ServerSetOrbitResult(int winningPocket, int bonusRoll, Transform[] targets)
        {
            var round = m_OrbitRound;
            round.Phase = OrbitRoundPhase.Result;
            round.SettledRoundId = round.Id;
            round.WinningPocket = winningPocket;
            round.BonusRoll = bonusRoll;
            round.FinalPose = BuildFrame(round.Id, targets);
            m_OrbitRound = round;
        }

        public void ApplyOrbitResultPose(OrbitRoundState round) => ApplyFrame(round.FinalPose, snap: true);

        [Command(requiresAuthority = false)]
        public void CmdRequestOrbitNext(int roundId, NetworkConnectionToClient sender = null)
        {
            if (CanAdvanceOrbitRound(roundId, OrbitRoundPhase.Result, sender)) m_OrbitNextRequested = true;
        }

        [Command(requiresAuthority = false)]
        public void CmdRequestOrbitLeave(int seatId, int settledRoundId, NetworkConnectionToClient sender = null)
        {
            if (!m_OrbitTable || sender == null) return;
            ulong player = ResolveSteamId(sender);
            int seat = FindOrbitSeat(player);
            if (seat < 0 || m_Seats[seat].OrbitSeatId != seatId) return;
            if (m_RoundInProgress &&
                (m_OrbitRound.Phase != OrbitRoundPhase.Result || settledRoundId != m_OrbitRound.Id)) return;
            ServerReleaseSeatBySteamId(player, becauseDisconnect: false);
        }

        int FindOrbitSeat(ulong player)
        {
            if (player == 0) return -1;
            for (int seat = 0; seat < m_Seats.Count; seat++)
                if (m_Seats[seat].Occupant == TableSeatOccupant.LocalOrRemotePlayer &&
                    m_Seats[seat].SteamId == player) return seat;
            return -1;
        }

        [Server]
        public void ServerCloseOrbitRound() => SetOrbitPhase(OrbitRoundPhase.Idle);

        bool CanAdvanceOrbitRound(int roundId, OrbitRoundPhase phase, NetworkConnectionToClient sender)
        {
            if (!m_OrbitTable || sender == null || !GameStarted || !IsOrbitPhase(roundId, phase)) return false;
            ulong player = ResolveSteamId(sender);
            return player != 0 && IsOwnerSteamId(player);
        }

        bool IsOrbitPhase(int roundId, OrbitRoundPhase phase) =>
            m_OrbitRound.Id == roundId && m_OrbitRound.Phase == phase;

        void SetOrbitPhase(OrbitRoundPhase phase)
        {
            var round = m_OrbitRound;
            round.Phase = phase;
            m_OrbitRound = round;
        }
    }
}

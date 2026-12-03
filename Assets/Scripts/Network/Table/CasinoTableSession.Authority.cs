using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Mirror;
using UnityEngine;

namespace SpaceCasino.Network
{
    public partial class CasinoTableSession
    {
        bool m_DetachedAuthorityEnabled;
        Func<CancellationToken, UniTask> m_DetachedAuthorityFlow;
        CancellationTokenSource m_DetachedAuthorityCts;
        readonly Dictionary<(int, int), int> m_ServerInputRequests = new();
        readonly Dictionary<(int, int), int> m_ClientInputRequests = new();
        readonly Dictionary<(int, int), int> m_ClientPreparedRequests = new();
        readonly Dictionary<(int, int), UniTaskCompletionSource<bool>> m_ServerInputReadiness = new();
        readonly HashSet<(int, int)> m_ClientReadyInputs = new();
        int m_NextInputRequest;
        int m_LocalInputEpoch;
        bool m_LocalDecisionConsumerActive;
        float m_RemotePresentationTimeoutSeconds = 120f;

        public bool DetachedAuthorityEnabled => m_DetachedAuthorityEnabled ||
            (netIdentity != null && isClient && m_DetachedAuthorityFlow != null);

        bool HasQueuedDecision(int seat, int type) =>
            m_DecisionQueues.TryGetValue((seat, type), out var queue) && queue.Count > 0;

        /// <summary>時間切れの配信が届いたら古い入力画面を閉じ、決定自体は通常の消費経路へ残す。</summary>
        public async UniTask CollectDetachedLocalInputAsync<T>(int seat, int type, int decisionType,
            Func<CancellationToken, UniTask<T>> collect, Func<T, long[]> encode, CancellationToken token)
        {
            if (HasQueuedDecision(seat, decisionType)) return;
            using var inputCts = CancellationTokenSource.CreateLinkedTokenSource(token);
            var input = collect(inputCts.Token).ToAsyncLazy().Task;
            PrepareDetachedInput(seat, type);
            try
            {
                var (entered, value) = await UniTask.WhenAny(input,
                    UniTask.WaitUntil(() => HasQueuedDecision(seat, decisionType), cancellationToken: inputCts.Token));
                if (entered) SubmitDetachedInput(seat, type, encode(value));
                else
                {
                    TryTakeDetachedInputRequest((seat, type), out _);
                    m_ClientReadyInputs.Remove((seat, type));
                }
            }
            finally
            {
                inputCts.Cancel();
                try { await input; }
                catch (OperationCanceledException) when (inputCts.IsCancellationRequested) { }
            }
        }

        [Server]
        public void ServerReplaceUnreportedSeat(int seat, ulong owner)
        {
            RpcAbortUnreportedSeat(owner);
            ServerHandleClientDisconnect(owner);
        }

        [ClientRpc]
        void RpcAbortUnreportedSeat(ulong owner)
        {
            if (owner != NetworkSteamId.Local) return;
            InvalidateDetachedInputRequests();
            OnNetworkRoundAborted?.Invoke();
        }

        public void InvalidateDetachedInputRequests()
        {
            m_LocalDecisionConsumerActive = false;
            m_LocalInputEpoch++;
            m_ClientInputRequests.Clear();
            m_ClientPreparedRequests.Clear();
            m_ClientReadyInputs.Clear();
        }

        /// <summary>入力画面へ到達したことを伝える。相手の配札や結果表示中は制限時間を進めない。</summary>
        public void PrepareDetachedInput(int seat, int type)
        {
            var key = (seat, type);
            m_ClientReadyInputs.Add(key);
            if (TryBindDetachedInputRequest(key, out int request))
                CmdReadyDetachedInput(seat, type, request);
        }

        bool TryBindDetachedInputRequest((int, int) key, out int request)
        {
            request = 0;
            if (!m_ClientReadyInputs.Contains(key) || m_ClientPreparedRequests.ContainsKey(key) ||
                !m_ClientInputRequests.TryGetValue(key, out request)) return false;
            m_ClientPreparedRequests[key] = request;
            return true;
        }

        bool TryTakeDetachedInputRequest((int, int) key, out int request)
        {
            // 画面を開いた要求番号を使う。時間切れ後に届いた次の手番へ入力を付け替えない。
            if (!m_ClientPreparedRequests.TryGetValue(key, out request) &&
                !m_ClientInputRequests.TryGetValue(key, out request)) return false;
            m_ClientPreparedRequests.Remove(key);
            if (m_ClientInputRequests.TryGetValue(key, out int latest) && latest == request)
                m_ClientInputRequests.Remove(key);
            m_ClientReadyInputs.Remove(key);
            return true;
        }

        public void SubmitDetachedInput(int seat, int type, long[] payload) =>
            SubmitDetachedInputAsync(seat, type, payload, destroyCancellationToken).Forget();

        async UniTask SubmitDetachedInputAsync(int seat, int type, long[] payload, CancellationToken token)
        {
            var key = (seat, type);
            int epoch = m_LocalInputEpoch;
            try
            {
                await UniTask.WaitUntil(() => epoch != m_LocalInputEpoch || !IsNetworkTable || LocalSeatIndex != seat ||
                    m_ClientInputRequests.ContainsKey(key), cancellationToken: token);
                if (epoch != m_LocalInputEpoch || !IsNetworkTable || LocalSeatIndex != seat) return;
                if (!TryTakeDetachedInputRequest(key, out int request)) return;
                CmdSubmitDetachedInput(seat, type, request, payload);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        }

        [ClientRpc]
        void RpcRequestDetachedInput(int seat, int type, int request)
        {
            if (LocalSeatIndex != seat) return;
            m_ClientInputRequests[(seat, type)] = request;
            if (TryBindDetachedInputRequest((seat, type), out int prepared)) CmdReadyDetachedInput(seat, type, prepared);
        }

        [Command(requiresAuthority = false)]
        void CmdReadyDetachedInput(int seat, int type, int request, NetworkConnectionToClient sender = null) =>
            SignalDetachedInputReady(seat, type, request, sender);

        void SignalDetachedInputReady(int seat, int type, int request, NetworkConnectionToClient sender)
        {
            if (!m_ServerInputRequests.TryGetValue((seat, type), out int expected) || expected != request ||
                seat < 0 || seat >= m_Seats.Count || m_Seats[seat].Occupant != TableSeatOccupant.LocalOrRemotePlayer ||
                m_Seats[seat].SteamId != ResolveSteamId(sender)) return;
            if (m_ServerInputReadiness.TryGetValue((seat, type), out var ready)) ready.TrySetResult(true);
        }

        [Command(requiresAuthority = false)]
        void CmdSubmitDetachedInput(int seat, int type, int request, long[] payload, NetworkConnectionToClient sender = null)
        {
            if (!m_ServerInputRequests.TryGetValue((seat, type), out int expected) || expected != request) return;
            SignalDetachedInputReady(seat, type, request, sender);
            ServerSubmitInput(seat, type, payload, sender);
        }

        /// <summary>卓の進行を、ローカルの着席と独立したサーバー処理へ接続する。</summary>
        public void RegisterDetachedAuthority(Func<CancellationToken, UniTask> flow)
        {
            if (m_DetachedAuthorityFlow != null)
                throw new InvalidOperationException();
            m_DetachedAuthorityFlow = flow;
            if (netIdentity != null && netIdentity.isServer) StartDetachedAuthority();
        }

        void StartDetachedAuthority()
        {
            if (m_DetachedAuthorityFlow == null || m_DetachedAuthorityCts != null) return;
            m_DetachedAuthorityEnabled = true;
            m_ServerFlowDriverAlive = true;
            m_DetachedAuthorityCts = CancellationTokenSource.CreateLinkedTokenSource(destroyCancellationToken);
            RunDetachedAuthorityAsync(m_DetachedAuthorityCts.Token).Forget();
        }

        void StopDetachedAuthority()
        {
            m_LocalDecisionConsumerActive = false;
            m_DetachedAuthorityCts?.Cancel();
            m_DetachedAuthorityCts?.Dispose();
            m_DetachedAuthorityCts = null;
            m_DetachedAuthorityEnabled = false;
            m_ServerInputRequests.Clear();
            m_ClientInputRequests.Clear();
            m_ClientPreparedRequests.Clear();
            m_ServerInputReadiness.Clear();
            m_ClientReadyInputs.Clear();
        }

        async UniTaskVoid RunDetachedAuthorityAsync(CancellationToken token)
        {
            try
            {
                while (!token.IsCancellationRequested)
                {
                    await UniTask.WaitUntil(() => HasAnySeatedPlayer && GameStarted, cancellationToken: token);
                    using var round = CancellationTokenSource.CreateLinkedTokenSource(token);
                    CancelAuthorityWhenEmptyAsync(round).Forget();
                    try { await m_DetachedAuthorityFlow(round.Token); }
                    catch (OperationCanceledException) when (round.IsCancellationRequested) { }
                    catch (Exception error)
                    {
                        Debug.LogException(error, this);
                        RpcAbortDetachedAuthority();
                        for (int i = 0; i < m_Seats.Count; i++) m_Seats[i] = default;
                    }
                    finally
                    {
                        round.Cancel();
                        if (isServer)
                        {
                            ServerEndRound();
                            ServerResetLobbyIfEmpty();
                        }
                    }
                    await UniTask.Yield(PlayerLoopTiming.Update, token);
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            finally { m_ServerFlowDriverAlive = false; }
        }

        async UniTaskVoid CancelAuthorityWhenEmptyAsync(CancellationTokenSource round)
        {
            try
            {
                await UniTask.WaitUntil(() => !HasAnySeatedPlayer, cancellationToken: round.Token);
                round.Cancel();
            }
            catch (OperationCanceledException) { }
        }

        [ClientRpc]
        void RpcAbortDetachedAuthority() => OnNetworkRoundAborted?.Invoke();
    }
}

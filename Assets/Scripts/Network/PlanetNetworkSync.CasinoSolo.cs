using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using Mirror;
using UnityEngine;

namespace SpaceCasino.Network
{
    public partial class PlanetNetworkSync
    {
        readonly Dictionary<string, ulong> m_CasinoSoloOwners = new();
        readonly Dictionary<string, int> m_CasinoSoloClaims = new();
        readonly Dictionary<int, UniTaskCompletionSource<bool>> m_CasinoSoloPending = new();
        int m_NextCasinoSoloClaim;
        public event Action OnCasinoSoloDisconnected;

        public static string CasinoSoloKey(Transform target)
        {
            var parts = new Stack<string>();
            while (target != null)
            {
                parts.Push(target.name + ":" + target.GetSiblingIndex());
                target = target.parent;
            }
            return string.Join("/", parts);
        }

        public static bool HasCasinoSoloSeat(ulong steamId)
        {
            foreach (var sync in s_Instances)
                if (sync != null && sync.m_CasinoSoloOwners.Values.Contains(steamId)) return true;
            return false;
        }

        public async UniTask<int> ClaimCasinoSoloAsync(string key, CancellationToken token)
        {
            int claim = ++m_NextCasinoSoloClaim;
            var completion = new UniTaskCompletionSource<bool>();
            m_CasinoSoloPending.Add(claim, completion);
            try
            {
                CmdClaimCasinoSolo(key, claim);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                using var timeoutTimer = timeout.CancelAfterSlim(TimeSpan.FromSeconds(10), DelayType.Realtime);
                if (await completion.Task.AttachExternalCancellation(timeout.Token)) return claim;
            }
            catch (OperationCanceledException) { }
            finally { m_CasinoSoloPending.Remove(claim); }
            if (isClient) CmdReleaseCasinoSolo(key, claim);
            return 0;
        }

        [Command(requiresAuthority = false)]
        void CmdClaimCasinoSolo(string key, int claim, NetworkConnectionToClient sender = null)
        {
            ulong owner = NetworkSteamId.OfConnection(sender);
            bool valid = !m_IsHouseInterior && owner != 0 && !m_CasinoSoloOwners.ContainsKey(key) && !HasCasinoSoloSeat(owner) &&
                FindObjectsByType<SlotCtrl>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                    .Any(slot => CasinoSoloKey(slot.transform) == key);
            if (valid)
                foreach (var table in FindObjectsByType<CasinoTableSession>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                    for (int i = 0; i < table.SeatCount; i++)
                        if (table.GetSeat(i).SteamId == owner && table.GetSeat(i).Occupant == TableSeatOccupant.LocalOrRemotePlayer)
                            valid = false;
            if (valid)
            {
                m_CasinoSoloOwners.Add(key, owner);
                m_CasinoSoloClaims[key] = claim;
            }
            TargetCasinoSoloClaim(sender, claim, valid);
        }

        [TargetRpc]
        void TargetCasinoSoloClaim(NetworkConnectionToClient target, int claim, bool success)
        {
            if (m_CasinoSoloPending.TryGetValue(claim, out var pending)) pending.TrySetResult(success);
        }

        [Command(requiresAuthority = false)]
        public void CmdReleaseCasinoSolo(string key, int claim, NetworkConnectionToClient sender = null)
        {
            if (m_IsHouseInterior) return;
            if (m_CasinoSoloOwners.TryGetValue(key, out ulong owner) && owner == NetworkSteamId.OfConnection(sender) &&
                m_CasinoSoloClaims.TryGetValue(key, out int expected) && expected == claim)
            {
                m_CasinoSoloOwners.Remove(key);
                m_CasinoSoloClaims.Remove(key);
            }
        }

        public static void ServerReleaseCasinoSoloSeatsOnAll(ulong steamId)
        {
            foreach (var sync in s_Instances)
            {
                if (sync == null || !sync.isServer) continue;
                foreach (var key in sync.m_CasinoSoloOwners.Where(pair => pair.Value == steamId).Select(pair => pair.Key).ToArray())
                {
                    sync.m_CasinoSoloOwners.Remove(key);
                    sync.m_CasinoSoloClaims.Remove(key);
                }
            }
        }

        void StopCasinoSoloClient()
        {
            var pendingClaims = m_CasinoSoloPending.Values.ToArray();
            m_CasinoSoloPending.Clear();
            foreach (var pending in pendingClaims) pending.TrySetResult(false);
            OnCasinoSoloDisconnected?.Invoke();
        }
    }
}

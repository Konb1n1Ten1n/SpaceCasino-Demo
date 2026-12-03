using Cysharp.Threading.Tasks;
using SpaceCasino.Network;

public partial class SlotCtrl
{
    PlanetNetworkSync m_CasinoLeaseSync;
    string m_CasinoLeaseKey;
    int m_CasinoLeaseClaim;
    bool m_CasinoLeasePending;

    async UniTask<bool> ClaimNetworkMachineAsync()
    {
        if (!MultiplayerSession.IsActive) return true;
        if (m_CasinoLeasePending || m_CasinoLeaseClaim != 0) return false;
        m_CasinoLeasePending = true;
        try
        {
            m_CasinoLeaseSync = PlanetNetworkSync.FindInScene();
            if (m_CasinoLeaseSync == null || !m_CasinoLeaseSync.isClient) return false;
            m_CasinoLeaseKey = PlanetNetworkSync.CasinoSoloKey(transform);
            m_CasinoLeaseSync.OnCasinoSoloDisconnected += OnNetworkMachineDisconnected;
            m_CasinoLeaseClaim = await m_CasinoLeaseSync.ClaimCasinoSoloAsync(m_CasinoLeaseKey, destroyCancellationToken);
            if (m_CasinoLeaseClaim != 0) return true;
            ReleaseNetworkMachine();
            CameraManager.Instance?.UICanvasCtrl?.ShowTableSeatClaimFailedNotice(TableSeatClaimResult.Unavailable);
            return false;
        }
        finally { m_CasinoLeasePending = false; }
    }

    void ReleaseNetworkMachine()
    {
        if (m_CasinoLeaseSync != null)
        {
            m_CasinoLeaseSync.OnCasinoSoloDisconnected -= OnNetworkMachineDisconnected;
            if (m_CasinoLeaseClaim != 0 && m_CasinoLeaseSync.isClient)
                m_CasinoLeaseSync.CmdReleaseCasinoSolo(m_CasinoLeaseKey, m_CasinoLeaseClaim);
        }
        m_CasinoLeaseClaim = 0;
        m_CasinoLeaseSync = null;
    }

    void OnNetworkMachineDisconnected()
    {
        ReleaseNetworkMachine();
        if (m_IsEnteringSlot || m_onSlotMode || m_PendingBetAmount > 0) ReleaseObject();
    }
}

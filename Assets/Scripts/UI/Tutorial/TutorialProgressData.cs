using MessagePack;

namespace SpaceCasino.UI
{
    /// <summary>案内の再開と一度限りの支援を、残高と同じセーブに記録する。</summary>
    [MessagePackObject]
    public sealed class TutorialProgressData
    {
        [Key(0)] public bool Paused { get; set; }
        [Key(1)] public bool FirstPurchaseSupported { get; set; }
        [Key(2)] public bool ReturnPurchaseSupported { get; set; }
        [Key(3)] public bool CasinoSupported { get; set; }
        [Key(4)] public bool WelcomeWinUsed { get; set; }
        [Key(5)] public string FirstStaffId { get; set; }
        [Key(6)] public bool FirstMiningAssigned { get; set; }
        [Key(7)] public int PendingCasinoRefund { get; set; }
        [Key(8)] public int CasinoGame { get; set; }
        [Key(9)] public bool InitialNpcsGuaranteed { get; set; } = true;
        [Key(10)] public bool PurchasedAfterReturn { get; set; }
    }
}

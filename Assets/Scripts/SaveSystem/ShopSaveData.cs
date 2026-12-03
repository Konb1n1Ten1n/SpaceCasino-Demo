using MessagePack;
using System.Collections.Generic;

[MessagePackObject]
public class ShopSaveData
{
    [Key(0)]
    public long LastRefreshTimestamp { get; set; }

    [Key(1)]
    public List<ShopSlotSaveState> Slots { get; set; }

    public ShopSaveData()
    {
        LastRefreshTimestamp = 0;
        Slots = new List<ShopSlotSaveState>();
    }
}

[MessagePackObject]
public class ShopSlotSaveState
{
    [Key(0)]
    public int DataIndex { get; set; }

    [Key(1)]
    public int MaxStock { get; set; }

    [Key(2)]
    public int RemainingStock { get; set; }

    public ShopSlotSaveState()
    {
        DataIndex = -1;
        MaxStock = 0;
        RemainingStock = 0;
    }
}

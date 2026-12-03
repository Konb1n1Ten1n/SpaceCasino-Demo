using MessagePack;
using System.Collections.Generic;

/// <summary>
/// マルチプレイのゲスト側セッション永続データ。
/// ・ホスト惑星専用枠（ホストSteamIDごと・建築用40スロット）
/// ・持ち帰り枠（自分の惑星へ持ち帰る保留・3スロット・当期使用状況）
/// いずれもゲスト自身のセーブに保存する。ホスト惑星の配置物やNPCは含めない。
/// </summary>
[MessagePackObject]
public class GuestSessionData
{
    /// <summary>ホスト惑星専用枠（ホストSteamIDごと）。</summary>
    [Key(0)]
    public List<GuestHostInventoryEntry> HostInventories { get; set; }

    /// <summary>持ち帰り枠の保留アイテム（DataIndex。最大3件）。退出時に自分のインベントリへマージする。</summary>
    [Key(1)]
    public List<int> CarryHomePendingDataIndices { get; set; }

    /// <summary>当期に消費した持ち帰りスロット数（0〜3）。リセットで0へ戻す。</summary>
    [Key(2)]
    public int CarryHomeUsedSlots { get; set; }

    /// <summary>持ち帰り枠を最後にリセットした時刻（Unix秒）。</summary>
    [Key(3)]
    public long CarryHomeLastResetTimestamp { get; set; }

    public GuestSessionData()
    {
        HostInventories = new List<GuestHostInventoryEntry>();
        CarryHomePendingDataIndices = new List<int>();
        CarryHomeUsedSlots = 0;
        CarryHomeLastResetTimestamp = 0;
    }
}

/// <summary>ホスト惑星専用枠の1ホスト分。</summary>
[MessagePackObject]
public class GuestHostInventoryEntry
{
    [Key(0)]
    public ulong HostSteamId { get; set; }

    /// <summary>専用枠の中身（DataIndex。空スロットは -1）。</summary>
    [Key(1)]
    public List<int> DataIndices { get; set; }

    public GuestHostInventoryEntry()
    {
        HostSteamId = 0;
        DataIndices = new List<int>();
    }
}

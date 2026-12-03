using System;
using System.Collections.Generic;
using System.Text;
using TextImport;

[Flags]
internal enum BuildInventoryHudUnavailableReason
{
    None = 0,
    Unowned = 1 << 0,
    AllPlaced = 1 << 1,
    IndoorOnly = 1 << 2,
    OutdoorOnly = 1 << 3,
    SoldOut = 1 << 4,
}

internal readonly struct BuildInventoryHudFilter
{
    public readonly string Search;
    public readonly int CategoryIndex;
    public readonly int Rarity;
    public readonly bool ShowUnavailable;

    public BuildInventoryHudFilter(string search, int categoryIndex, int rarity, bool showUnavailable)
    {
        Search = search ?? string.Empty;
        CategoryIndex = categoryIndex;
        Rarity = rarity;
        ShowUnavailable = showUnavailable;
    }
}

internal sealed class BuildInventoryHudEntry
{
    public BuildObjectData Data { get; }
    public int UnplacedCount { get; }
    public int PlacedCount { get; }
    public int SourceSlotIndex { get; }
    public int RemainingStock { get; }
    public int MaxStock { get; }
    public BuildInventoryHudUnavailableReason UnavailableReason { get; }

    public int DataIndex => Data != null ? Data.DataIndex : -1;
    public bool CanPlace => Data != null && UnplacedCount > 0 &&
                            (UnavailableReason & (BuildInventoryHudUnavailableReason.IndoorOnly |
                                                  BuildInventoryHudUnavailableReason.OutdoorOnly)) == 0;

    public BuildInventoryHudEntry(
        BuildObjectData data,
        int unplacedCount,
        int placedCount,
        int sourceSlotIndex,
        int remainingStock,
        int maxStock,
        BuildInventoryHudUnavailableReason unavailableReason)
    {
        Data = data;
        UnplacedCount = Math.Max(0, unplacedCount);
        PlacedCount = Math.Max(0, placedCount);
        SourceSlotIndex = sourceSlotIndex;
        RemainingStock = Math.Max(0, remainingStock);
        MaxStock = Math.Max(0, maxStock);
        UnavailableReason = unavailableReason;
    }
}

/// <summary>
/// 建築インベントリとショップを表示用の行へ集約する。
/// 保存スロットの並び・null・個数は一切変更しない。
/// </summary>
internal static class BuildInventoryHudModel
{
    public static List<BuildInventoryHudEntry> BuildInventoryEntries(
        IReadOnlyList<BuildObjectData> catalogue,
        BuildObjectInventory inventory,
        IReadOnlyDictionary<int, int> placedCounts,
        bool isInsideHouse,
        LocalizationLanguage language,
        BuildInventoryHudFilter filter)
    {
        var unplacedCounts = new Dictionary<int, int>();
        if (inventory?.BuildObjList != null)
        {
            // 非null数が未配置数。配置済み数をここから再び引かない。
            for (int i = 0; i < inventory.BuildObjList.Count; i++)
            {
                BuildObjectData data = inventory.BuildObjList[i];
                if (data == null) continue;
                unplacedCounts.TryGetValue(data.DataIndex, out int count);
                unplacedCounts[data.DataIndex] = count + 1;
            }
        }

        var result = new List<BuildInventoryHudEntry>();
        if (catalogue == null) return result;

        var seen = new HashSet<int>();
        for (int i = 0; i < catalogue.Count; i++)
        {
            BuildObjectData data = catalogue[i];
            if (data == null || !seen.Add(data.DataIndex)) continue;

            unplacedCounts.TryGetValue(data.DataIndex, out int unplaced);
            int placed = 0;
            placedCounts?.TryGetValue(data.DataIndex, out placed);

            BuildInventoryHudUnavailableReason reason = BuildInventoryHudUnavailableReason.None;
            if (unplaced <= 0)
                reason |= placed > 0
                    ? BuildInventoryHudUnavailableReason.AllPlaced
                    : BuildInventoryHudUnavailableReason.Unowned;

            if (isInsideHouse && data.PlaceArea == BuildPlaceArea.Outdoor)
                reason |= BuildInventoryHudUnavailableReason.OutdoorOnly;
            else if (!isInsideHouse && data.PlaceArea == BuildPlaceArea.Indoor)
                reason |= BuildInventoryHudUnavailableReason.IndoorOnly;

            if (!filter.ShowUnavailable && reason != BuildInventoryHudUnavailableReason.None)
                continue;
            if (!Matches(data, language, filter))
                continue;

            result.Add(new BuildInventoryHudEntry(data, unplaced, placed, -1, 0, 0, reason));
        }

        return result;
    }

    public static List<BuildInventoryHudEntry> BuildShopEntries(
        ShopManager shop,
        LocalizationLanguage language,
        BuildInventoryHudFilter filter)
    {
        var result = new List<BuildInventoryHudEntry>();
        if (shop == null) return result;

        for (int slotIndex = 0; slotIndex < shop.SlotCount; slotIndex++)
        {
            ShopSlotState slot = shop.GetSlot(slotIndex);
            BuildObjectData data = slot.Data;
            if (data == null || !Matches(data, language, filter)) continue;

            BuildInventoryHudUnavailableReason reason = slot.IsSoldOut
                ? BuildInventoryHudUnavailableReason.SoldOut
                : BuildInventoryHudUnavailableReason.None;
            result.Add(new BuildInventoryHudEntry(
                data, 0, 0, slotIndex, slot.RemainingStock, slot.MaxStock, reason));
        }

        return result;
    }

    public static int ResolveSelectionIndex(
        IReadOnlyList<BuildInventoryHudEntry> entries,
        int selectedDataIndex,
        int previousDisplayIndex)
    {
        if (entries == null || entries.Count == 0) return -1;

        if (selectedDataIndex >= 0)
        {
            for (int i = 0; i < entries.Count; i++)
            {
                if (entries[i].DataIndex == selectedDataIndex)
                    return i;
            }
        }

        // 対象が消えた場合だけ旧位置の次、末尾なら前へ移す。
        if (previousDisplayIndex < 0) return 0;
        return Math.Min(previousDisplayIndex, entries.Count - 1);
    }

    public static string Stars(int rarity)
    {
        int clamped = Math.Max(1, Math.Min(3, rarity));
        return new string('★', clamped) + new string('☆', 3 - clamped);
    }

    static bool Matches(
        BuildObjectData data,
        LocalizationLanguage language,
        BuildInventoryHudFilter filter)
    {
        if (filter.CategoryIndex > 0 && (int)data.GreenPointCategory != filter.CategoryIndex - 1)
            return false;
        if (filter.Rarity > 0 && data.Rarity != filter.Rarity)
            return false;

        string search = Normalize(filter.Search);
        if (search.Length == 0) return true;

        string name = data.BuildObjNameText != null
            ? data.BuildObjNameText.GetText(language)
            : data.name;
        return Normalize(name).IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    static string Normalize(string value)
    {
        return string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : value.Trim().Normalize(NormalizationForm.FormKC);
    }
}

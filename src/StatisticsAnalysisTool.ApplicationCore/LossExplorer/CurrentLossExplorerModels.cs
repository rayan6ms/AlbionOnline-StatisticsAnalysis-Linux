namespace StatisticsAnalysisTool.ApplicationCore.LossExplorer;

public sealed class CurrentLossExplorerEvent
{
    public long EventId { get; init; }
    public DateTime TimeStampUtc { get; init; }
    public IReadOnlyList<CurrentLossExplorerEventItem> EquipmentItems { get; init; } = [];
    public IReadOnlyList<CurrentLossExplorerEventItem> InventoryItems { get; init; } = [];
}

public sealed class CurrentLossExplorerEventItem
{
    public string ItemUniqueName { get; init; } = string.Empty;
    public int Count { get; init; }
    public int QualityLevel { get; init; }
}

public sealed class CurrentLossExplorerProcessedEvent
{
    public long EventId { get; set; }
    public DateTime TimeStampUtc { get; set; }
}

public sealed class CurrentLossExplorerDailyEventCount
{
    public DateOnly Day { get; set; }
    public long EventCount { get; set; }
}

public sealed class CurrentLossExplorerDailyItem
{
    public DateOnly Day { get; set; }
    public string ItemUniqueName { get; set; } = string.Empty;
    public int QualityLevel { get; set; }
    public long EquipmentQuantity { get; set; }
    public long InventoryQuantity { get; set; }
}

public sealed class CurrentLossExplorerCachedItem
{
    public string ItemUniqueName { get; set; } = string.Empty;
    public int QualityLevel { get; set; }
    public decimal EquipmentQuantity { get; set; }
    public decimal InventoryQuantity { get; set; }
    public ulong UnitValue { get; set; }
    public bool HasPrice { get; set; }
}

public sealed class CurrentLossExplorerCache
{
    public DateTime CreatedUtc { get; set; }
    public DateTime LastSuccessfulSyncUtc { get; set; }
    public DateTime LastPriceSyncUtc { get; set; }
    public List<DateOnly> ObservedDays { get; set; } = [];
    public List<CurrentLossExplorerDailyEventCount> DailyEventCounts { get; set; } = [];
    public List<CurrentLossExplorerDailyItem> DailyItems { get; set; } = [];
    public List<CurrentLossExplorerProcessedEvent> RecentProcessedEvents { get; set; } = [];
    public List<CurrentLossExplorerCachedItem> Items { get; set; } = [];
}

public sealed record CurrentLossExplorerMarketPrice(
    string ItemTypeId,
    int QualityLevel,
    ulong SellPriceMin,
    ulong BuyPriceMax);

public sealed record CurrentLossExplorerItemMetadata(
    string LocalizedName,
    string ShopCategory,
    string ShopSubCategory1,
    int Tier,
    int EnchantmentLevel);

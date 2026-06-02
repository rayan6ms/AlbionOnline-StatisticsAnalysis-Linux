namespace StatisticsAnalysisTool.ApplicationCore.Trade;

public enum TradeRecordType
{
    Unknown = 0,
    Mail = 1,
    InstantSell = 2,
    InstantBuy = 3,
    ManualSell = 4,
    ManualBuy = 5,
    Crafting = 6,
    PlayerTradeIncoming = 7,
    PlayerTradeOutgoing = 8
}

public enum TradePlayerDirection
{
    Incoming = 0,
    Outgoing = 1
}

public sealed record TradeRecord
{
    public long Id { get; init; }

    public long Ticks { get; init; }

    public string? ClusterIndex { get; init; }

    public string? Description { get; init; }

    public TradeRecordType Type { get; init; }

    public int ItemIndex { get; init; }

    public Guid Guid { get; init; }

    public string? MailTypeText { get; init; }

    public TradeMailContent? MailContent { get; init; }

    public int Amount { get; init; }

    public TradeAuctionEntry? AuctionEntry { get; init; }

    public TradeInstantBuySellContent? InstantBuySellContent { get; init; }

    public TradePlayerContent? PlayerTradeContent { get; init; }
}

public sealed record TradeMailContent
{
    public int UsedQuantity { get; init; }

    public int Quantity { get; init; }

    public string? UniqueItemName { get; init; }

    public long InternalTotalPriceWithoutTax { get; init; }

    public long InternalUnitPricePaidWithOverpayment { get; init; }

    public long InternalTotalDistanceFee { get; init; }

    public double TaxRate { get; init; }

    public double TaxSetupRate { get; init; }
}

public sealed record TradeInstantBuySellContent
{
    public long InternalUnitPrice { get; init; }

    public long InternalDistanceFee { get; init; }

    public int Quantity { get; init; }

    public double TaxRate { get; init; }
}

public sealed record TradePlayerContent
{
    public string PartnerName { get; init; } = string.Empty;

    public TradePlayerDirection Direction { get; init; }

    public bool IsSilver { get; init; }

    public int Quantity { get; init; }

    public long InternalSilver { get; init; }
}

public sealed record TradeAuctionEntry
{
    public long Id { get; init; }

    public long UnitPriceSilver { get; init; }

    public long TotalDistanceFee { get; init; }

    public long TotalPriceSilver { get; init; }

    public int Amount { get; init; }

    public int Tier { get; init; }

    public bool IsFinished { get; init; }

    public string? AuctionType { get; init; }

    public bool HasBuyerFetched { get; init; }

    public bool HasSellerFetched { get; init; }

    public string? SellerCharacterId { get; init; }

    public string? SellerName { get; init; }

    public object? BuyerCharacterId { get; init; }

    public object? BuyerName { get; init; }

    public string? ItemTypeId { get; init; }

    public string? ItemGroupTypeId { get; init; }

    public int EnchantmentLevel { get; init; }

    public int QualityLevel { get; init; }

    public DateTime Expires { get; init; }

    public string? ReferenceId { get; init; }
}

public sealed record TradeRecordDecodeResult(
    IReadOnlyList<TradeRecord> Records,
    int DuplicateCount,
    bool MigratedLegacyProperties);

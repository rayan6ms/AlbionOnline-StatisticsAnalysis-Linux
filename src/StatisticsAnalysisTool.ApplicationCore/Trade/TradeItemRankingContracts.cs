namespace StatisticsAnalysisTool.ApplicationCore.Trade;

public readonly record struct TradeItemRankingRecord(
    string ItemUniqueName,
    string ItemName,
    string TierLevelDisplay,
    TradeProfitRecord Values);

public sealed record TradeItemRankingEntry
{
    public int Rank { get; init; }

    public string ItemUniqueName { get; init; } = string.Empty;

    public string ItemName { get; init; } = string.Empty;

    public string TierLevelDisplay { get; init; } = string.Empty;

    public double NetProfit { get; init; }

    public double Roi { get; init; }

    public double InvestedCapital { get; init; }

    public long SoldQuantity { get; init; }

    public long BoughtQuantity { get; init; }

    public int TradeCount { get; init; }

    public double HighlightValue { get; init; }
}

public sealed record TradeItemRankingResult(
    IReadOnlyList<TradeItemRankingEntry> TopItemsByProfit,
    IReadOnlyList<TradeItemRankingEntry> TopItemsByLoss,
    IReadOnlyList<TradeItemRankingEntry> TopItemsByRoi,
    IReadOnlyList<TradeItemRankingEntry> TopSoldItemsByVolume,
    IReadOnlyList<TradeItemRankingEntry> TopBoughtItemsByVolume);

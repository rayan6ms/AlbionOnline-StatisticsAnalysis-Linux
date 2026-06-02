using System.Collections.ObjectModel;
using System.Globalization;

namespace StatisticsAnalysisTool.ApplicationCore.Trade;

public enum TradeMarketLocation
{
    Unknown,
    SwampCross,
    ThetfordMarket,
    ThetfordPortal,
    LymhurstMarket,
    LymhurstPortal,
    ForestCross,
    SteppeCross,
    BridgewatchMarket,
    BridgewatchPortal,
    HighlandCross,
    BlackMarket,
    CaerleonMarket,
    MartlockMarket,
    MartlockPortal,
    FortSterlingMarket,
    FortSterlingPortal,
    MountainCross,
    ArthursRest,
    MerlynsRest,
    MorganasRest,
    BrecilienMarket,
    SmugglersDen
}

public enum TradeOverviewPeriod
{
    Today,
    ThisWeek,
    LastWeek,
    Month,
    LastMonth,
    Year,
    Total
}

public enum TradeTimeRangePreset
{
    All,
    Today,
    Last7Days,
    Last30Days,
    Last90Days,
    LastYear
}

public sealed record TradeQueryMetadata
{
    public string ItemUniqueName { get; init; } = string.Empty;
    public string ItemName { get; init; } = string.Empty;
    public string TierLevelDisplay { get; init; } = string.Empty;
    public int? ItemTier { get; init; }
    public int? ItemEnchantmentLevel { get; init; }
    public string LocationName { get; init; } = string.Empty;
    public string MailTypeDescription { get; init; } = string.Empty;
    public string ShopCategory { get; init; } = string.Empty;

    public static TradeQueryMetadata Empty { get; } = new();
}

public sealed record TradeQuerySource(
    TradeRecord Record,
    TradeQueryMetadata Metadata);

public sealed record TradeQueryOptions(
    DateTime From,
    DateTime To,
    string SearchText,
    int Tier,
    int EnchantmentLevel,
    TradeMarketLocation Location,
    IReadOnlyCollection<long> SelectedRecordIds,
    TradeProfitTimeAggregation ProfitTimeAggregation,
    int RankingLimit)
{
    public IReadOnlySet<int>? SelectedTiers { get; init; }
    public IReadOnlySet<int>? SelectedEnchantmentLevels { get; init; }
    public IReadOnlySet<TradeMarketLocation>? SelectedLocations { get; init; }

    public static TradeQueryOptions CreateWindowsReset(DateTime utcNow)
    {
        return new TradeQueryOptions(
            new DateTime(2017, 1, 1),
            utcNow.AddDays(1),
            string.Empty,
            0,
            -1,
            TradeMarketLocation.Unknown,
            Array.AsReadOnly(Array.Empty<long>()),
            TradeProfitTimeAggregation.Day,
            10);
    }

    public static (DateTime From, DateTime To) GetTimeRange(
        TradeTimeRangePreset preset,
        DateTime todayDate,
        IEnumerable<long>? tradeTicks = null)
    {
        var today = todayDate.Date;
        return preset switch
        {
            TradeTimeRangePreset.All => (
                GetOldestTradeDate(tradeTicks),
                today.AddDays(1)),
            TradeTimeRangePreset.Today => (today, today),
            TradeTimeRangePreset.Last7Days => (today.AddDays(-7), today),
            TradeTimeRangePreset.Last30Days => (today.AddDays(-30), today),
            TradeTimeRangePreset.Last90Days => (today.AddDays(-90), today),
            TradeTimeRangePreset.LastYear => (today.AddYears(-1), today),
            _ => (today, today)
        };
    }

    private static DateTime GetOldestTradeDate(IEnumerable<long>? tradeTicks)
    {
        if (tradeTicks is null)
        {
            return new DateTime(2017, 1, 1);
        }

        return tradeTicks
            .Where(ticks => ticks > 0 && ticks <= DateTime.MaxValue.Ticks)
            .Select(ticks => new DateTime(ticks).Date)
            .DefaultIfEmpty(new DateTime(2017, 1, 1))
            .Min();
    }
}

public sealed record TradeQueryRow(
    TradeRecord Record,
    TradeQueryMetadata Metadata,
    TradeMarketLocation Location,
    TradeProfitRecord Analytics,
    bool IsSelected);

public sealed record TradeOverviewValue(
    long Sold,
    long Bought,
    long Tax)
{
    public long NetProfit => Sold - (Bought + Tax);
}

public sealed record TradeOverviewSnapshot(
    IReadOnlyDictionary<TradeOverviewPeriod, TradeOverviewValue> Periods,
    TradeQueryRow? MostExpensiveSale,
    TradeQueryRow? MostExpensivePurchase)
{
    public TradeOverviewValue this[TradeOverviewPeriod period] =>
        Periods.TryGetValue(period, out var value)
            ? value
            : new TradeOverviewValue(0, 0, 0);

    public static TradeOverviewSnapshot Empty { get; } = new(
        new ReadOnlyDictionary<TradeOverviewPeriod, TradeOverviewValue>(
            new Dictionary<TradeOverviewPeriod, TradeOverviewValue>()),
        null,
        null);
}

public sealed record TradeOverviewPeriodComparison(
    TradeOverviewValue Current,
    TradeOverviewValue Previous)
{
    public long CurrentVolume => Current.Sold + Current.Bought;
    public long PreviousVolume => Previous.Sold + Previous.Bought;
    public long CurrentNetProfit => Current.NetProfit;
    public long PreviousNetProfit => Previous.NetProfit;

    public static TradeOverviewPeriodComparison Empty { get; } = new(
        new TradeOverviewValue(0, 0, 0),
        new TradeOverviewValue(0, 0, 0));
}

public sealed record TradeQueryResult(
    IReadOnlyList<TradeQueryRow> Rows,
    int CurrentCount,
    int TotalCount,
    int SelectedCount,
    TradeOverviewSnapshot Overview,
    TradeProfitTimeSeriesResult ProfitOverTime,
    TradeProfitTimeOfDayResult ProfitByTimeOfDay,
    TradeItemRankingResult Rankings,
    TradeQueryOptions Options,
    string CultureName,
    DateTime CalculatedAtUtc)
{
    public TradeOverviewPeriodComparison PeriodComparison { get; init; } =
        TradeOverviewPeriodComparison.Empty;

    public IReadOnlyList<TradeLocationStatisticsEntry> LocationStatistics
    {
        get;
        init;
    } = [];

    public static TradeQueryResult Empty { get; } = new(
        Array.AsReadOnly(Array.Empty<TradeQueryRow>()),
        0,
        0,
        0,
        TradeOverviewSnapshot.Empty,
        new TradeProfitTimeSeriesResult(
            Array.AsReadOnly(Array.Empty<TradeProfitTimeSeriesPoint>()),
            TradeProfitTimeAggregation.Hour,
            TradeProfitTimeAggregation.Hour,
            1),
        new TradeProfitTimeOfDayResult(
            Array.AsReadOnly(Array.Empty<TradeProfitTimeOfDayPoint>()),
            Array.AsReadOnly(Array.Empty<TradeProfitTimeOfDayPoint>())),
        new TradeItemRankingResult([], [], [], [], []),
        TradeQueryOptions.CreateWindowsReset(DateTime.UnixEpoch),
        CultureInfo.InvariantCulture.Name,
        DateTime.UnixEpoch);
}

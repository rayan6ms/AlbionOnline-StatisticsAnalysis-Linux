namespace StatisticsAnalysisTool.ApplicationCore.Trade;

public enum TradeProfitTimeAggregation
{
    Auto,
    Hour,
    Day,
    Week,
    Month,
    Year
}

public readonly record struct TradeProfitRecord(
    DateTime Timestamp,
    double Sold,
    double Bought,
    double Tax,
    long SoldQuantity = 0,
    long BoughtQuantity = 0);

public sealed record TradeProfitTimeSeriesPoint(
    DateTime PeriodStart,
    DateTime PeriodEnd,
    double Sold,
    double Bought,
    double Tax,
    double NetProfit,
    double CumulativeNetProfit,
    double AverageProfitPerTrade,
    int TradeCount);

public sealed record TradeProfitTimeSeriesResult(
    IReadOnlyList<TradeProfitTimeSeriesPoint> Points,
    TradeProfitTimeAggregation RequestedAggregation,
    TradeProfitTimeAggregation EffectiveAggregation,
    int BucketStepSize);

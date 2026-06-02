namespace StatisticsAnalysisTool.ApplicationCore.Trade;

public sealed record TradeProfitTimeOfDayPoint(
    int Hour,
    DayOfWeek? DayOfWeek,
    double Sold,
    double Bought,
    double Tax,
    double NetProfit,
    double AverageNetProfitPerTrade,
    int TradeCount);

public sealed record TradeProfitTimeOfDayResult(
    IReadOnlyList<TradeProfitTimeOfDayPoint> HeatmapPoints,
    IReadOnlyList<TradeProfitTimeOfDayPoint> HourlyPoints);

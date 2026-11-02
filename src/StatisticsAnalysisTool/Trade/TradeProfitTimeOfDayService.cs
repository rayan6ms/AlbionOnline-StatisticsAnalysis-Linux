using System;
using System.Collections.Generic;
using System.Linq;
using PortablePoint = StatisticsAnalysisTool.ApplicationCore.Trade.TradeProfitTimeOfDayPoint;
using PortableRecord = StatisticsAnalysisTool.ApplicationCore.Trade.TradeProfitRecord;
using PortableService = StatisticsAnalysisTool.ApplicationCore.Trade.TradeProfitTimeOfDayService;

namespace StatisticsAnalysisTool.Trade;

public sealed class TradeProfitTimeOfDayService
{
    private readonly TradeAnalyticsValueService _valueService = new();
    private readonly PortableService _portableService = new();

    public TradeProfitTimeOfDayResult Build(IEnumerable<Trade> trades)
    {
        var records = (trades ?? [])
            .Where(trade => trade is not null)
            .Select(ToPortableRecord)
            .ToList();
        var result = _portableService.Build(records);

        return new TradeProfitTimeOfDayResult
        {
            HeatmapPoints = result.HeatmapPoints
                .Select(ToWindowsPoint)
                .ToList(),
            HourlyPoints = result.HourlyPoints
                .Select(ToWindowsPoint)
                .ToList()
        };
    }

    private PortableRecord ToPortableRecord(Trade trade)
    {
        var breakdown = _valueService.GetBreakdown(trade);
        return new PortableRecord(
            trade.Timestamp,
            breakdown.Sold,
            breakdown.Bought,
            breakdown.Tax,
            breakdown.SoldQuantity,
            breakdown.BoughtQuantity);
    }

    private static TradeProfitTimeOfDayPoint ToWindowsPoint(PortablePoint point)
    {
        return new TradeProfitTimeOfDayPoint
        {
            Hour = point.Hour,
            DayOfWeek = point.DayOfWeek,
            Sold = point.Sold,
            Bought = point.Bought,
            Tax = point.Tax,
            NetProfit = point.NetProfit,
            AverageNetProfitPerTrade = point.AverageNetProfitPerTrade,
            TradeCount = point.TradeCount
        };
    }
}

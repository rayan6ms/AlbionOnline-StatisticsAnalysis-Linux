using System;
using System.Collections.Generic;
using System.Linq;
using PortableAggregation = StatisticsAnalysisTool.ApplicationCore.Trade.TradeProfitTimeAggregation;
using PortableRecord = StatisticsAnalysisTool.ApplicationCore.Trade.TradeProfitRecord;
using PortableService = StatisticsAnalysisTool.ApplicationCore.Trade.TradeProfitTimeSeriesService;

namespace StatisticsAnalysisTool.Trade;

public sealed class TradeProfitTimeSeriesService
{
    private readonly TradeAnalyticsValueService _valueService = new();
    private readonly PortableService _portableService = new();

    public const int MaxVisiblePoints = PortableService.MaxVisiblePoints;

    public TradeProfitTimeSeriesResult BuildTimeSeries(
        IEnumerable<Trade> trades,
        DateTime rangeStart,
        DateTime rangeEndInclusive,
        TradeProfitTimeAggregation requestedAggregation)
    {
        var records = (trades ?? [])
            .Where(trade => trade is not null)
            .Select(ToPortableRecord)
            .ToList();
        var result = _portableService.BuildTimeSeries(
            records,
            rangeStart,
            rangeEndInclusive,
            ToPortableAggregation(requestedAggregation));

        return new TradeProfitTimeSeriesResult
        {
            Points = result.Points
                .Select(point => new TradeProfitTimeSeriesPoint
                {
                    PeriodStart = point.PeriodStart,
                    PeriodEnd = point.PeriodEnd,
                    Sold = point.Sold,
                    Bought = point.Bought,
                    Tax = point.Tax,
                    NetProfit = point.NetProfit,
                    CumulativeNetProfit = point.CumulativeNetProfit,
                    AverageProfitPerTrade = point.AverageProfitPerTrade,
                    TradeCount = point.TradeCount
                })
                .ToList(),
            RequestedAggregation = requestedAggregation,
            EffectiveAggregation = ToWindowsAggregation(
                result.EffectiveAggregation),
            BucketStepSize = result.BucketStepSize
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

    private static PortableAggregation ToPortableAggregation(
        TradeProfitTimeAggregation aggregation)
    {
        return aggregation switch
        {
            TradeProfitTimeAggregation.Auto => PortableAggregation.Auto,
            TradeProfitTimeAggregation.Hour => PortableAggregation.Hour,
            TradeProfitTimeAggregation.Day => PortableAggregation.Day,
            TradeProfitTimeAggregation.Week => PortableAggregation.Week,
            TradeProfitTimeAggregation.Month => PortableAggregation.Month,
            TradeProfitTimeAggregation.Year => PortableAggregation.Year,
            _ => PortableAggregation.Day
        };
    }

    private static TradeProfitTimeAggregation ToWindowsAggregation(
        PortableAggregation aggregation)
    {
        return aggregation switch
        {
            PortableAggregation.Auto => TradeProfitTimeAggregation.Auto,
            PortableAggregation.Hour => TradeProfitTimeAggregation.Hour,
            PortableAggregation.Day => TradeProfitTimeAggregation.Day,
            PortableAggregation.Week => TradeProfitTimeAggregation.Week,
            PortableAggregation.Month => TradeProfitTimeAggregation.Month,
            PortableAggregation.Year => TradeProfitTimeAggregation.Year,
            _ => TradeProfitTimeAggregation.Day
        };
    }
}

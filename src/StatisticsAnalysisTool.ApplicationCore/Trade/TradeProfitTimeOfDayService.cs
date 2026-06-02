namespace StatisticsAnalysisTool.ApplicationCore.Trade;

public sealed class TradeProfitTimeOfDayService
{
    private static readonly DayOfWeek[] OrderedDays =
    [
        DayOfWeek.Monday,
        DayOfWeek.Tuesday,
        DayOfWeek.Wednesday,
        DayOfWeek.Thursday,
        DayOfWeek.Friday,
        DayOfWeek.Saturday,
        DayOfWeek.Sunday
    ];

    public TradeProfitTimeOfDayResult Build(
        IEnumerable<TradeProfitRecord>? trades)
    {
        var heatmapBuckets = CreateHeatmapBuckets();
        var hourlyBuckets = CreateHourlyBuckets();

        foreach (var trade in trades ?? [])
        {
            if (!HasRelevantValues(trade))
            {
                continue;
            }

            var hour = trade.Timestamp.Hour;
            var dayOfWeek = NormalizeDayOfWeek(trade.Timestamp.DayOfWeek);

            heatmapBuckets[(dayOfWeek, hour)].Add(trade);
            hourlyBuckets[hour].Add(trade);
        }

        return new TradeProfitTimeOfDayResult(
            BuildHeatmapPoints(heatmapBuckets),
            BuildHourlyPoints(hourlyBuckets));
    }

    private static Dictionary<(DayOfWeek DayOfWeek, int Hour),
        TradeProfitTimeOfDayAccumulator> CreateHeatmapBuckets()
    {
        var buckets = new Dictionary<(DayOfWeek DayOfWeek, int Hour),
            TradeProfitTimeOfDayAccumulator>(OrderedDays.Length * 24);

        foreach (var dayOfWeek in OrderedDays)
        {
            for (var hour = 0; hour < 24; hour++)
            {
                buckets[(dayOfWeek, hour)] =
                    new TradeProfitTimeOfDayAccumulator(dayOfWeek, hour);
            }
        }

        return buckets;
    }

    private static Dictionary<int, TradeProfitTimeOfDayAccumulator>
        CreateHourlyBuckets()
    {
        var buckets = new Dictionary<int, TradeProfitTimeOfDayAccumulator>(24);

        for (var hour = 0; hour < 24; hour++)
        {
            buckets[hour] = new TradeProfitTimeOfDayAccumulator(null, hour);
        }

        return buckets;
    }

    private static bool HasRelevantValues(TradeProfitRecord record)
    {
        return record.Sold > 0d
               || record.Bought > 0d
               || record.Tax > 0d
               || record.SoldQuantity > 0
               || record.BoughtQuantity > 0;
    }

    private static DayOfWeek NormalizeDayOfWeek(DayOfWeek dayOfWeek)
    {
        return OrderedDays.Contains(dayOfWeek)
            ? dayOfWeek
            : DayOfWeek.Sunday;
    }

    private static IReadOnlyList<TradeProfitTimeOfDayPoint>
        BuildHeatmapPoints(
            Dictionary<(DayOfWeek DayOfWeek, int Hour),
                TradeProfitTimeOfDayAccumulator> buckets)
    {
        var points = new List<TradeProfitTimeOfDayPoint>(
            OrderedDays.Length * 24);

        foreach (var dayOfWeek in OrderedDays)
        {
            for (var hour = 0; hour < 24; hour++)
            {
                points.Add(buckets[(dayOfWeek, hour)].ToPoint());
            }
        }

        return points;
    }

    private static IReadOnlyList<TradeProfitTimeOfDayPoint>
        BuildHourlyPoints(
            Dictionary<int, TradeProfitTimeOfDayAccumulator> buckets)
    {
        var points = new List<TradeProfitTimeOfDayPoint>(24);

        for (var hour = 0; hour < 24; hour++)
        {
            points.Add(buckets[hour].ToPoint());
        }

        return points;
    }

    private sealed class TradeProfitTimeOfDayAccumulator(
        DayOfWeek? dayOfWeek,
        int hour)
    {
        private double _sold;
        private double _bought;
        private double _tax;
        private int _tradeCount;

        public void Add(TradeProfitRecord record)
        {
            _sold += record.Sold;
            _bought += record.Bought;
            _tax += record.Tax;
            _tradeCount++;
        }

        public TradeProfitTimeOfDayPoint ToPoint()
        {
            var netProfit = _sold - _bought - _tax;

            return new TradeProfitTimeOfDayPoint(
                hour,
                dayOfWeek,
                _sold,
                _bought,
                _tax,
                netProfit,
                _tradeCount > 0 ? netProfit / _tradeCount : 0d,
                _tradeCount);
        }
    }
}

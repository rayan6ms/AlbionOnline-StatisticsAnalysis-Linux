using StatisticsAnalysisTool.ApplicationCore.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Dashboard;

/// <summary>Rich rows keep requested bucket order then insertion order, independently of scalar eligibility.</summary>
public sealed class DashboardLootIndex(Func<DateTime, DateTime> toLocalTime)
{
    private readonly Dictionary<DateTime, List<DashboardStatisticEntry>> _minutes = [], _hours = [], _days = [];
    public void Add(DashboardStatisticEntry entry)
    {
        if (entry.OccurredAtUtc == default || !(entry.ValueType == 10 && entry.ItemIndex > 0 && entry.ItemQuantity > 0
            || entry.ValueType == 11 && entry.TreasureRarity != 0)) return;
        var local = toLocalTime(entry.OccurredAtUtc);
        foreach (var unit in new[] { DashboardChartRangeUnit.Minute, DashboardChartRangeUnit.Hour, DashboardChartRangeUnit.Day })
        {
            var index = Index(unit); var start = DashboardTimeBuckets.Align(local, unit);
            if (!index.TryGetValue(start, out var rows)) index.Add(start, rows = []);
            rows.Add(entry);
        }
    }
    public IReadOnlyList<DashboardStatisticEntry> Get(int valueType, IReadOnlyCollection<DateTime>? buckets,
        DashboardChartRangeUnit unit, Guid? session = null, DashboardContentType? content = null)
    {
        if (buckets is null) return [];
        return buckets.Distinct().Where(Index(unit).ContainsKey).SelectMany(x => Index(unit)[x])
            .Where(x => x.ValueType == valueType && (session is null || x.SessionId == session)
                && (content is null || DashboardContentClassifier.Resolve(x.MapType, x.DungeonMode, x.ClusterMode) == content)).ToArray();
    }
    private Dictionary<DateTime, List<DashboardStatisticEntry>> Index(DashboardChartRangeUnit unit)
        => unit switch { DashboardChartRangeUnit.Minute => _minutes, DashboardChartRangeUnit.Hour => _hours, _ => _days };
}

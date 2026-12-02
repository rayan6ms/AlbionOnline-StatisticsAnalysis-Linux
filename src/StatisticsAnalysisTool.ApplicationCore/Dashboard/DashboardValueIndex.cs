using StatisticsAnalysisTool.ApplicationCore.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Dashboard;

public readonly record struct DashboardContentKey(int MapType, int DungeonMode, int ClusterMode);

/// <summary>Current WPF minute/hour/day value index; explicit timezone, immutable scalar entries.</summary>
public sealed class DashboardValueIndex(Func<DateTime, DateTime> toLocalTime)
{
    private readonly record struct Key(int ValueType, Guid SessionId, int MapType, int DungeonMode, int ClusterMode, int CityFaction);
    private readonly Dictionary<DateTime, Dictionary<Key, double>> _minutes = [], _hours = [], _days = [];
    private readonly object _sync = new();
    public void Add(DashboardStatisticEntry entry, bool historical = false)
    {
        if (entry.OccurredAtUtc == default) return;
        var local = toLocalTime(entry.OccurredAtUtc);
        var type = historical && entry.MapType == 7 ? entry.ValueType switch { 18 => 21, 19 => 22, _ => entry.ValueType } : entry.ValueType;
        var key = new Key(type, entry.SessionId, entry.MapType, entry.DungeonMode, entry.ClusterMode, entry.CityFaction);
        lock (_sync)
        {
            AddToUnit(_minutes, DashboardTimeBuckets.Align(local, DashboardChartRangeUnit.Minute), key, entry.Value);
            AddToUnit(_hours, DashboardTimeBuckets.Align(local, DashboardChartRangeUnit.Hour), key, entry.Value);
            AddToUnit(_days, DashboardTimeBuckets.Align(local, DashboardChartRangeUnit.Day), key, entry.Value);
        }
    }

    internal void AddForUnit(DashboardStatisticEntry entry, DashboardChartRangeUnit unit, bool historical = false)
    {
        if (entry.OccurredAtUtc == default) return;
        var local = toLocalTime(entry.OccurredAtUtc);
        var type = historical && entry.MapType == 7 ? entry.ValueType switch { 18 => 21, 19 => 22, _ => entry.ValueType } : entry.ValueType;
        var key = new Key(type, entry.SessionId, entry.MapType, entry.DungeonMode, entry.ClusterMode, entry.CityFaction);
        AddToUnit(Index(unit), DashboardTimeBuckets.Align(local, unit), key, entry.Value);
    }

    private static void AddToUnit(
        Dictionary<DateTime, Dictionary<Key, double>> index,
        DateTime bucket,
        Key key,
        double value)
    {
        if (!index.TryGetValue(bucket, out var values)) index.Add(bucket, values = []);
        values[key] = values.GetValueOrDefault(key) + value;
    }
    public Dictionary<int, Dictionary<DateTime, double>> Aggregate(IReadOnlyCollection<DateTime>? buckets, DashboardChartRangeUnit unit,
        Guid? sessionId = null, DashboardContentType? content = null, int? faction = null)
    {
        Dictionary<int, Dictionary<DateTime, double>> result = [];
        if (buckets is null) return result;
        lock (_sync)
        {
            foreach (var bucket in buckets.Distinct())
                if (Index(unit).TryGetValue(bucket, out var values))
                    foreach (var (key, value) in values)
                    {
                        if (!Matches(key, sessionId, content) || faction.HasValue && key.CityFaction != faction) continue;
                        if (!result.TryGetValue(key.ValueType, out var totals)) result.Add(key.ValueType, totals = []);
                        totals[bucket] = totals.GetValueOrDefault(bucket) + value;
                    }
        }
        return result;
    }
    public Dictionary<DashboardContentKey, double> ContentValues(IReadOnlyCollection<DateTime>? buckets, DashboardChartRangeUnit unit,
        Guid? sessionId, int valueType, DashboardContentType? content = null)
    {
        Dictionary<DashboardContentKey, double> result = [];
        if (buckets is null) return result;
        lock (_sync)
        {
            foreach (var bucket in buckets.Distinct())
                if (Index(unit).TryGetValue(bucket, out var values))
                    foreach (var (key, value) in values)
                    {
                        if (key.ValueType != valueType || !Matches(key, sessionId, content)) continue;
                        var context = new DashboardContentKey(key.MapType, key.MapType == 1 ? key.DungeonMode : 0,
                            key.MapType == 0 ? key.ClusterMode : 0);
                        result[context] = result.GetValueOrDefault(context) + value;
                    }
        }
        return result;
    }
    private Dictionary<DateTime, Dictionary<Key, double>> Index(DashboardChartRangeUnit unit)
        => unit switch { DashboardChartRangeUnit.Minute => _minutes, DashboardChartRangeUnit.Hour => _hours, _ => _days };
    private static bool Matches(Key key, Guid? session, DashboardContentType? content)
        => (!session.HasValue || key.SessionId == session) && (!content.HasValue
            || DashboardContentClassifier.Resolve(key.MapType, key.DungeonMode, key.ClusterMode) == content);
}

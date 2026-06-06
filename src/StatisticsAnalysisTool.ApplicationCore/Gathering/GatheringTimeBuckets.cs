using System.Globalization;

namespace StatisticsAnalysisTool.ApplicationCore.Gathering;

public sealed record GatheringTimeRangeOption(int BucketCount, GatheringTimeRangeUnit Unit);
public readonly record struct GatheringTimeRange(DateTime Start, DateTime End, int BucketCount, GatheringTimeRangeUnit Unit)
{
    public static GatheringTimeRange Empty => new(DateTime.MinValue, DateTime.MinValue, 0, GatheringTimeRangeUnit.Day);
}
public sealed record GatheringChartBucket(DateTime Start, string Label);

public static class GatheringTimeBuckets
{
    public static IReadOnlyList<GatheringTimeRangeOption> Defaults { get; } = Array.AsReadOnly<GatheringTimeRangeOption>(
    [new(10, GatheringTimeRangeUnit.Minute), new(30, GatheringTimeRangeUnit.Minute),
        new(1, GatheringTimeRangeUnit.Hour), new(3, GatheringTimeRangeUnit.Hour), new(12, GatheringTimeRangeUnit.Hour),
        new(24, GatheringTimeRangeUnit.Hour), new(3, GatheringTimeRangeUnit.Day), new(7, GatheringTimeRangeUnit.Day),
        new(30, GatheringTimeRangeUnit.Day), new(365, GatheringTimeRangeUnit.Day)]);
    public static GatheringTimeRangeOption Default => Defaults[5];

    // Wall-clock buckets deliberately retain WPF local-time/DST behavior.
    public static DateTime Align(DateTime localTime, GatheringTimeRangeUnit unit) => unit switch
    {
        GatheringTimeRangeUnit.Minute => new(localTime.Year, localTime.Month, localTime.Day, localTime.Hour, localTime.Minute, 0),
        GatheringTimeRangeUnit.Hour => new(localTime.Year, localTime.Month, localTime.Day, localTime.Hour, 0, 0),
        _ => localTime.Date
    };
    public static DateTime Add(DateTime start, int count, GatheringTimeRangeUnit unit) => unit switch
    {
        GatheringTimeRangeUnit.Minute => start.AddMinutes(count),
        GatheringTimeRangeUnit.Hour => start.AddHours(count), _ => start.AddDays(count)
    };
    public static GatheringTimeRange GetRange(GatheringTimeRangeOption? option, DateTime nowLocal)
    {
        if (option is null || option.BucketCount <= 0) return GatheringTimeRange.Empty;
        var current = Align(nowLocal, option.Unit);
        return new(Add(current, -(option.BucketCount - 1), option.Unit), Add(current, 1, option.Unit), option.BucketCount, option.Unit);
    }
    public static IReadOnlyList<GatheringChartBucket> Create(GatheringTimeRange range, CultureInfo culture)
        => Enumerable.Range(0, range.BucketCount).Select(i =>
        {
            var start = Add(range.Start, i, range.Unit);
            var format = range.Unit switch { GatheringTimeRangeUnit.Minute => "HH:mm", GatheringTimeRangeUnit.Hour => "dd.MM HH:mm", _ => "d" };
            return new GatheringChartBucket(start, start.ToString(format, culture));
        }).ToArray();
    public static string SessionLabel(DateTime startedLocal, string? characterName, bool active, CultureInfo culture)
        => $"{(active ? "* " : string.Empty)}{startedLocal.ToString("g", culture)} | {(string.IsNullOrWhiteSpace(characterName) ? "?" : characterName)}";
}

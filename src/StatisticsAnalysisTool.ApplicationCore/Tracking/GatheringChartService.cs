using System.Globalization;
using StatisticsAnalysisTool.ApplicationCore.GameData;

namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public enum GatheringTimeRange
{
    Hour,
    Today,
    ThisWeek,
    LastWeek,
    Last30Days,
    Last365Days
}

public enum GatheringChartValueType
{
    ResourceAmount,
    ResourceSilverValue
}

public sealed record GatheringChartSeries(
    GatheringResourceCategory ResourceCategory,
    IReadOnlyList<double> Values);

public sealed record GatheringChart(
    IReadOnlyList<string> Labels,
    IReadOnlyList<GatheringChartSeries> Series);

public sealed class GatheringChartService
{
    public static IReadOnlyList<GatheringResourceCategory> ResourceCategories
        { get; } =
    [
        GatheringResourceCategory.Wood,
        GatheringResourceCategory.Fiber,
        GatheringResourceCategory.Hide,
        GatheringResourceCategory.Ore,
        GatheringResourceCategory.Rock,
        GatheringResourceCategory.Fishing
    ];

    public GatheringChart CreateChart(
        IEnumerable<GatheringEntry> entries,
        ItemCatalog itemCatalog,
        GatheringTimeRange range,
        IEnumerable<GatheringResourceCategory> selectedCategories,
        GatheringChartValueType valueType,
        DateTimeOffset? now = null,
        CultureInfo? culture = null)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(itemCatalog);
        ArgumentNullException.ThrowIfNull(selectedCategories);

        var currentUtc = (now ?? DateTimeOffset.UtcNow).UtcDateTime;
        var chartRange = GetTimeRange(range, currentUtc);
        var buckets = CreateBuckets(chartRange, range, culture ?? CultureInfo.CurrentCulture);
        var selected = selectedCategories.ToHashSet();
        var filteredEntries = entries
            .Where(entry =>
                entry.GatheredAt.UtcDateTime >= chartRange.Start
                && entry.GatheredAt.UtcDateTime < chartRange.End)
            .ToArray();
        var series = new List<GatheringChartSeries>();

        foreach (var category in ResourceCategories)
        {
            if (!selected.Contains(category))
            {
                continue;
            }

            var valuesByBucket = filteredEntries
                .Where(entry => GetResourceCategory(entry, itemCatalog) == category)
                .GroupBy(entry => AlignTimestampToBucketStart(
                    entry.GatheredAt.UtcDateTime,
                    range))
                .ToDictionary(
                    group => group.Key,
                    group => GetMetricValue(group, valueType));
            series.Add(new GatheringChartSeries(
                category,
                buckets
                    .Select(bucket =>
                        valuesByBucket.GetValueOrDefault(bucket.Start))
                    .ToArray()));
        }

        return new GatheringChart(
            buckets.Select(bucket => bucket.Label).ToArray(),
            series);
    }

    private static IReadOnlyList<ChartBucket> CreateBuckets(
        ChartTimeRange timeRange,
        GatheringTimeRange range,
        CultureInfo culture)
    {
        var buckets = new List<ChartBucket>(timeRange.BucketCount);
        for (var index = 0; index < timeRange.BucketCount; index++)
        {
            var start = timeRange.Start.AddTicks(
                timeRange.BucketSize.Ticks * index);
            buckets.Add(new ChartBucket(
                start,
                GetBucketLabel(
                    start,
                    index,
                    timeRange.BucketCount,
                    range,
                    culture)));
        }

        return buckets;
    }

    private static string GetBucketLabel(
        DateTime start,
        int index,
        int totalBucketCount,
        GatheringTimeRange range,
        CultureInfo culture)
    {
        return range switch
        {
            GatheringTimeRange.Hour =>
                index % 10 == 0 || index == totalBucketCount - 1
                    ? start.ToString("HH:mm", culture)
                    : string.Empty,
            GatheringTimeRange.Today =>
                index % 2 == 0 || index == totalBucketCount - 1
                    ? start.ToString("HH:mm", culture)
                    : string.Empty,
            GatheringTimeRange.ThisWeek or GatheringTimeRange.LastWeek =>
                start.ToString("ddd", culture),
            GatheringTimeRange.Last30Days =>
                index % 5 == 0 || index == totalBucketCount - 1
                    ? start.ToString("dd.MM", culture)
                    : string.Empty,
            GatheringTimeRange.Last365Days =>
                start.Day == 1
                || index == 0
                || index == totalBucketCount - 1
                    ? start.ToString("MMM yy", culture)
                    : string.Empty,
            _ => start.ToString("g", culture)
        };
    }

    private static DateTime AlignTimestampToBucketStart(
        DateTime timestamp,
        GatheringTimeRange range)
    {
        return range switch
        {
            GatheringTimeRange.Hour => new DateTime(
                timestamp.Year,
                timestamp.Month,
                timestamp.Day,
                timestamp.Hour,
                timestamp.Minute,
                0,
                DateTimeKind.Utc),
            GatheringTimeRange.Today => new DateTime(
                timestamp.Year,
                timestamp.Month,
                timestamp.Day,
                timestamp.Hour,
                0,
                0,
                DateTimeKind.Utc),
            _ => timestamp.Date
        };
    }

    private static GatheringResourceCategory GetResourceCategory(
        GatheringEntry entry,
        ItemCatalog itemCatalog)
    {
        if (entry.HasBeenFished)
        {
            return GatheringResourceCategory.Fishing;
        }

        return itemCatalog.TryGet(entry.ItemIndex, out var item)
            ? item?.GatheringCategory ?? GatheringResourceCategory.Unknown
            : GatheringResourceCategory.Unknown;
    }

    private static double GetMetricValue(
        IEnumerable<GatheringEntry> entries,
        GatheringChartValueType valueType)
    {
        return valueType switch
        {
            GatheringChartValueType.ResourceSilverValue =>
                entries.Sum(entry => (double) entry.TotalMarketValue),
            _ => entries.Sum(entry => (double) entry.TotalAmount)
        };
    }

    private static ChartTimeRange GetTimeRange(
        GatheringTimeRange range,
        DateTime currentUtc)
    {
        var currentDay = currentUtc.Date;
        var currentMinute = new DateTime(
            currentUtc.Year,
            currentUtc.Month,
            currentUtc.Day,
            currentUtc.Hour,
            currentUtc.Minute,
            0,
            DateTimeKind.Utc);
        var startOfThisWeek = currentDay.AddDays(
            -((7 + (currentDay.DayOfWeek - DayOfWeek.Monday)) % 7));

        return range switch
        {
            GatheringTimeRange.Hour => new ChartTimeRange(
                currentMinute.AddHours(-1),
                currentMinute.AddMinutes(1),
                61,
                TimeSpan.FromMinutes(1)),
            GatheringTimeRange.Today => new ChartTimeRange(
                currentDay,
                currentDay.AddDays(1),
                24,
                TimeSpan.FromHours(1)),
            GatheringTimeRange.ThisWeek => new ChartTimeRange(
                startOfThisWeek,
                startOfThisWeek.AddDays(7),
                7,
                TimeSpan.FromDays(1)),
            GatheringTimeRange.LastWeek => new ChartTimeRange(
                startOfThisWeek.AddDays(-7),
                startOfThisWeek,
                7,
                TimeSpan.FromDays(1)),
            GatheringTimeRange.Last30Days => new ChartTimeRange(
                currentDay.AddDays(-29),
                currentDay.AddDays(1),
                30,
                TimeSpan.FromDays(1)),
            GatheringTimeRange.Last365Days => new ChartTimeRange(
                currentDay.AddDays(-364),
                currentDay.AddDays(1),
                365,
                TimeSpan.FromDays(1)),
            _ => throw new ArgumentOutOfRangeException(nameof(range), range, null)
        };
    }

    private readonly record struct ChartBucket(DateTime Start, string Label);

    private readonly record struct ChartTimeRange(
        DateTime Start,
        DateTime End,
        int BucketCount,
        TimeSpan BucketSize);
}

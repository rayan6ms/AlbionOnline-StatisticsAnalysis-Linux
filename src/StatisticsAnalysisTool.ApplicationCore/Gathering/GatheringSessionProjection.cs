using System.Globalization;
using StatisticsAnalysisTool.ApplicationCore.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Gathering;

public sealed record GatheringCategoryStatistics(GatheringResourceType ResourceType,
    IReadOnlyList<GatheringGroupedResource> Resources, long TotalValue, double ValuePerHour);
public sealed record GatheringChartSeries(GatheringResourceType ResourceType, IReadOnlyList<double> Values);
public sealed record GatheringSessionLabel(GatheringSessionChoice Choice, string Label);
public sealed record GatheringSessionStatisticsSnapshot(long TotalResources, long TotalGatheringProcesses,
    long TotalValue, double TotalValuePerHour, GatheringGroupedResource? MostGatheredResource,
    GatheringGroupedResource? MostGatheredCluster, GatheringStatisticsOverview<GatheringSessionRow> Overview,
    IReadOnlyList<GatheringCategoryStatistics> Categories, GatheringTimeRange TimeRange,
    IReadOnlyList<GatheringChartBucket> Buckets, IReadOnlyList<GatheringChartSeries> Series,
    IReadOnlyList<GatheringSessionLabel> Sessions, Guid? SelectedSessionId,
    bool HasSequenceGap, bool HasIncompleteIdentity, bool HasIncompleteContext, string? Error);

/// <summary>
/// Pure, dormant projection of one committed host generation. It does not infer
/// runtime row identity from DTO ObjectId, mutate history or read current prices.
/// Item/category and map display providers must match the current WPF lookup.
/// </summary>
public static class GatheringSessionProjection
{
    public static GatheringSessionStatisticsSnapshot Create(GatheringSessionHostSnapshot host,
        GatheringTimeRangeOption? timeRange, DateTime nowUtc, TimeZoneInfo timeZone,
        Func<string, string?> shopSubCategory2, Func<string, GatheringMapType, string, string> mapName,
        Func<string, GatheringClusterType> clusterType, CultureInfo culture,
        string allSessions, string noData, string otherMaps,
        GatheringChartValueType chartValue = GatheringChartValueType.ResourceAmount,
        IReadOnlySet<GatheringResourceType>? selectedChartTypes = null)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(timeZone);
        ArgumentNullException.ThrowIfNull(shopSubCategory2);
        ArgumentNullException.ThrowIfNull(mapName);
        ArgumentNullException.ThrowIfNull(clusterType);
        ArgumentNullException.ThrowIfNull(culture);
        if (nowUtc.Kind != DateTimeKind.Utc) throw new ArgumentException("Gathering projection needs a UTC clock.", nameof(nowUtc));
        var rows = host.Rows.Select(GatheringSessionRecordCodec.Clone).ToArray();
        DateTime Local(long ticks) => TimeZoneInfo.ConvertTimeFromUtc(new DateTime(ticks, DateTimeKind.Utc), timeZone);
        var range = GatheringTimeBuckets.GetRange(timeRange, Local(nowUtc.Ticks));
        var incomplete = host.HasIncompleteContext;
        GatheringStatisticsEntry<GatheringSessionRow> Entry(GatheringSessionRow row)
        {
            var category = row.HasBeenFished ? null : shopSubCategory2(row.UniqueItemName ?? string.Empty);
            if (!row.HasBeenFished && category is null) incomplete = true;
            var amount = unchecked(row.GainedStandardAmount + row.GainedBonusAmount + row.GainedPremiumBonusAmount);
            var cluster = row.ClusterIndex ?? string.Empty;
            var instance = row.InstanceName ?? string.Empty;
            return new(row, row.SessionId, row.UniqueItemName ?? string.Empty,
                GatheringStatisticsMath.Classify(category, row.HasBeenFished), row.Timestamp, Local(row.Timestamp), default,
                row.GainedStandardAmount, row.GainedBonusAmount, row.GainedPremiumBonusAmount, amount, row.GainedFame,
                row.MiningProcesses, row.HasBeenFished ? 1 : row.MiningProcesses,
                GatheringStatisticsMath.RowValue(amount, row.EstimatedMarketValueInternal), row.EstimatedMarketValueInternal,
                cluster, mapName(cluster, row.MapType, instance), row.MapType, instance);
        }
        var cache = new GatheringStatisticsCache<GatheringSessionRow>(Entry, Local, mapName, clusterType, () => noData);
        cache.Rebuild(rows, host.SelectedSessionId, range.Start, range.End, range.BucketCount, range.Unit);
        var overview = GatheringOverview.Create(cache, otherMaps);
        var buckets = GatheringTimeBuckets.Create(range, culture);
        var series = GatheringOverview.ChartOrder.Where(type => selectedChartTypes is null || selectedChartTypes.Contains(type))
            .Where(_ => buckets.Count > 0).Select(type => new GatheringChartSeries(type,
                buckets.Select(bucket => cache.GetChartValue(type, bucket.Start, chartValue)).ToArray())).ToArray();
        var labels = host.Choices.Select(choice => new GatheringSessionLabel(choice,
            choice.SessionId is null ? allSessions : GatheringTimeBuckets.SessionLabel(
                Local(choice.StartedAtUtc!.Value.Ticks), choice.CharacterName, choice.IsActive, culture))).ToArray();
        return new(cache.TotalResources, cache.TotalGatheringProcesses, cache.TotalValue, cache.TotalValuePerHour,
            cache.CreateMostGatheredResource(), cache.CreateMostGatheredCluster(), overview,
            GatheringOverview.Palette.Select(type => new GatheringCategoryStatistics(type, cache.CreateGroupedResources(type),
                cache.GetResourceValue(type), cache.GetResourceValuePerHour(type))).ToArray(), range, buckets, series, labels,
            host.SelectedSessionId, host.HasSequenceGap, host.HasIncompleteIdentity, incomplete, host.Error);
    }
}

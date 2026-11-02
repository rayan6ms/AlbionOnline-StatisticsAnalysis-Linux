using StatisticsAnalysisTool.Cluster;
using StatisticsAnalysisTool.Common;
using StatisticsAnalysisTool.GameFileData;
using StatisticsAnalysisTool.Localization;
using System;
using System.Collections.Generic;
using System.Linq;
using PortableGathering = StatisticsAnalysisTool.ApplicationCore.Gathering;
using StatisticsAnalysisTool.ApplicationCore.Tracking;

namespace StatisticsAnalysisTool.Gathering;

// WPF owns item/catalog/localization and view objects; all accumulation is shared.
public sealed class GatheringStatisticsCache
{
    private readonly PortableGathering.GatheringStatisticsCache<Gathered> _cache = new(CreateEntry,
        ticks => new DateTime(ticks, DateTimeKind.Utc).ToLocalTime(),
        (index, type, instance) => ClusterController.ComposingMapInfoString(index, (MapType)type, instance),
        index => (PortableGathering.GatheringClusterType)WorldData.GetClusterTypeByIndex(index),
        () => LocalizationController.Translation("NO_DATA"));

    public bool IsInitialized => _cache.IsInitialized;
    public bool MatchesFilter(Guid? sessionId, int bucketCount, GatheringTimeRangeUnit unit)
        => _cache.MatchesFilter(sessionId, bucketCount, (PortableGathering.GatheringTimeRangeUnit)unit);
    public void Rebuild(IEnumerable<Gathered> rows, Guid? sessionId, DateTime start, DateTime end,
        int bucketCount, GatheringTimeRangeUnit unit)
        => _cache.Rebuild(rows, sessionId, start, end, bucketCount, (PortableGathering.GatheringTimeRangeUnit)unit);
    public IReadOnlySet<GatheringResourceType> Update(Gathered row) => Types(_cache.Update(row));
    public IReadOnlySet<GatheringResourceType> Remove(Gathered row) => Types(_cache.Remove(row));
    public IReadOnlySet<GatheringResourceType> AdvanceTimeRange(DateTime start, DateTime end)
        => Types(_cache.AdvanceTimeRange(start, end));
    private static IReadOnlySet<GatheringResourceType> Types(IEnumerable<PortableGathering.GatheringResourceType> types)
        => types.Select(type => (GatheringResourceType)type).ToHashSet();
    public IReadOnlyList<Gathered> CreateGroupedResources(GatheringResourceType type)
        => _cache.CreateGroupedResources((PortableGathering.GatheringResourceType)type).Select(ToWindows).ToList();
    public long GetResourceValue(GatheringResourceType type) => _cache.GetResourceValue((PortableGathering.GatheringResourceType)type);
    public double GetResourceValuePerHour(GatheringResourceType type) => _cache.GetResourceValuePerHour((PortableGathering.GatheringResourceType)type);
    public Gathered CreateMostGatheredResource() => ToWindows(_cache.CreateMostGatheredResource());
    public Gathered CreateMostGatheredCluster() => ToWindows(_cache.CreateMostGatheredCluster());
    public long TotalResources => _cache.TotalResources;
    public long TotalGatheringProcesses => _cache.TotalGatheringProcesses;
    public long TotalValue => _cache.TotalValue;
    public double TotalValuePerHour => _cache.TotalValuePerHour;
    public long BestSingleGatheringValue => _cache.BestSingleGatheringValue;
    public double GatheringDurationSeconds => _cache.GatheringDurationSeconds;
    public IReadOnlyList<GatheringResourceSummary> CreateResourceSummaries()
        => _cache.CreateResourceSummaries().Select(ToWindows).ToList();
    public IReadOnlyList<GatheringMapSummary> CreateMapSummaries()
        => _cache.CreateMapSummaries().Select(ToWindows).ToList();
    public IReadOnlyList<ResourceTypeTotals> CreateResourceTypeTotals()
        => _cache.CreateResourceTypeTotals().Select(x => new ResourceTypeTotals((GatheringResourceType)x.ResourceType, x.TotalAmount, x.TotalValue)).ToList();
    public IReadOnlyList<Gathered> GetRecentGatherings(int count) => _cache.GetRecentGatherings(count);
    public double GetChartValue(GatheringResourceType type, DateTime start, GatheringChartValueType chartValue)
        => _cache.GetChartValue((PortableGathering.GatheringResourceType)type, start, (PortableGathering.GatheringChartValueType)chartValue);
    public PortableGathering.GatheringStatisticsOverview<Gathered> CreateOverview()
        => PortableGathering.GatheringOverview.Create(_cache, LocalizationController.Translation("OTHER_MAPS"));
    public readonly record struct ResourceTypeTotals(GatheringResourceType ResourceType, long TotalAmount, long TotalValue);

    private static PortableGathering.GatheringStatisticsEntry<Gathered> CreateEntry(Gathered row)
        => new(row, row.SessionId, row.UniqueName ?? string.Empty,
            PortableGathering.GatheringStatisticsMath.Classify(row.HasBeenFished ? null : row.Item?.FullItemInformation?.ShopSubCategory2, row.HasBeenFished),
            row.TimestampUtc, row.TimestampDateTimeUtc.ToLocalTime(), default, row.GainedStandardAmount, row.GainedBonusAmount,
            row.GainedPremiumBonusAmount, row.GainedTotalAmount, row.GainedFame, row.MiningProcesses,
            row.HasBeenFished ? 1 : row.MiningProcesses, row.TotalMarketValue.IntegerValue, row.EstimatedMarketValue.InternalValue,
            row.ClusterIndex ?? string.Empty, row.ClusterUniqueName, (GatheringMapType)row.MapType, row.InstanceName ?? string.Empty);

    private static Gathered ToWindows(PortableGathering.GatheringGroupedResource row)
        => row is null ? null : new Gathered
        {
            UniqueName = row.UniqueName, ClusterIndex = row.ClusterIndex,
            EstimatedMarketValue = FixPoint.FromInternalValue(row.EstimatedMarketValueInternal),
            GainedStandardAmount = row.GainedStandardAmount, GainedBonusAmount = row.GainedBonusAmount,
            GainedPremiumBonusAmount = row.GainedPremiumBonusAmount, GainedTotalAmount = row.GainedTotalAmount,
            GainedFame = row.GainedFame, MiningProcesses = row.MiningProcesses, HasBeenFished = row.HasBeenFished
        };
    internal static GatheringResourceSummary ToWindows(PortableGathering.GatheringResourceSummary row)
        => row is null ? null : new GatheringResourceSummary
        {
            Rank = row.Rank, UniqueName = row.UniqueName, Item = ItemController.GetItemByUniqueName(row.UniqueName),
            TimesGathered = row.TimesGathered, TotalAmount = row.TotalAmount, TotalValue = row.TotalValue,
            AverageValuePerGather = row.AverageValuePerGather, GatheringDurationSeconds = row.GatheringDurationSeconds,
            TopLocation = row.TopLocation
        };
    internal static GatheringMapSummary ToWindows(PortableGathering.GatheringMapSummary row)
        => row is null ? null : new GatheringMapSummary
        {
            Name = row.Name, ClusterIndex = row.ClusterIndex, TimesGathered = row.TimesGathered,
            TotalValue = row.TotalValue, ResourceTypeCount = row.ResourceTypeCount,
            GatheringDurationSeconds = row.GatheringDurationSeconds, ClusterType = (ClusterType)row.ClusterType,
            MostGatheredResource = string.IsNullOrWhiteSpace(row.MostGatheredResource) ? null : ItemController.GetItemByUniqueName(row.MostGatheredResource)
        };
}

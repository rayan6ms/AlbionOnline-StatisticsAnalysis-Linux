namespace StatisticsAnalysisTool.ApplicationCore.Gathering;

public sealed record GatheringStatisticsOverview<TSource>(int UniqueResourceTypes, double AverageResourceValue,
    long BestSingleGatheringValue, double GatheringDurationSeconds, GatheringResourceSummary? BestResource,
    GatheringResourceSummary? MostGatheredResourceDetails, GatheringMapSummary? BestGatheringMap,
    IReadOnlyList<GatheringResourceTypeSummary> ResourceTypeSummaries, IReadOnlyList<GatheringMapSummary> LocationSummaries,
    IReadOnlyList<GatheringResourceSummary> TopGatheredResources, IReadOnlyList<TSource> RecentGatherings) where TSource : class;

public static class GatheringOverview
{
    public static IReadOnlyList<GatheringResourceType> Palette { get; } = Array.AsReadOnly<GatheringResourceType>(
        [GatheringResourceType.Wood, GatheringResourceType.Fiber, GatheringResourceType.Fishing,
            GatheringResourceType.Ore, GatheringResourceType.Hide, GatheringResourceType.Rock]);
    public static IReadOnlyList<GatheringResourceType> ChartOrder { get; } = Array.AsReadOnly<GatheringResourceType>(
        [GatheringResourceType.Wood, GatheringResourceType.Fiber, GatheringResourceType.Hide,
            GatheringResourceType.Ore, GatheringResourceType.Rock, GatheringResourceType.Fishing]);

    public static GatheringStatisticsOverview<TSource> Create<TSource>(GatheringStatisticsCache<TSource> cache,
        string otherMaps) where TSource : class
    {
        var resources = cache.CreateResourceSummaries();
        var maps = cache.CreateMapSummaries();
        var totals = cache.CreateResourceTypeTotals().ToDictionary(x => x.ResourceType);
        var types = Palette.Where(totals.ContainsKey).Select(type =>
        {
            var value = totals[type];
            return new GatheringResourceTypeSummary(type, value.TotalAmount, value.TotalValue,
                cache.TotalValue > 0 ? (double)value.TotalValue / cache.TotalValue * 100 : 0);
        }).OrderByDescending(x => x.Value).ToArray();
        var locations = maps.Take(5).Select((map, index) => map with { PaletteIndex = index }).ToList();
        var remaining = maps.Skip(5).ToArray();
        if (remaining.Length > 0) locations.Add(new GatheringMapSummary
        {
            Name = otherMaps, TimesGathered = remaining.Sum(x => x.TimesGathered), TotalValue = remaining.Sum(x => x.TotalValue),
            ResourceTypeCount = remaining.Sum(x => x.ResourceTypeCount),
            GatheringDurationSeconds = remaining.Sum(x => x.GatheringDurationSeconds), PaletteIndex = 5
        });
        return new(resources.Count, cache.TotalResources > 0 ? (double)cache.TotalValue / cache.TotalResources : 0,
            cache.BestSingleGatheringValue, cache.GatheringDurationSeconds,
            resources.OrderByDescending(x => x.TotalValue).ThenByDescending(x => x.TotalAmount).FirstOrDefault(),
            resources.OrderByDescending(x => x.TotalAmount).ThenByDescending(x => x.TotalValue).FirstOrDefault(), maps.FirstOrDefault(),
            types, locations.ToArray(), resources.OrderByDescending(x => x.TotalAmount).ThenByDescending(x => x.TotalValue)
                .Take(5).Select((resource, index) => resource with { Rank = index + 1 }).ToArray(), cache.GetRecentGatherings(5));
    }
}

using StatisticsAnalysisTool.ApplicationCore.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Gathering;

// Values are pinned against the actual neutral WPF enums in contract tests.
public enum GatheringResourceType { Unknown, Wood, Fiber, Hide, Ore, Rock, Fishing }
public enum GatheringTimeRangeUnit { Minute, Hour, Day }
public enum GatheringChartValueType { ResourceAmount, ResourceSilverValue }
public enum GatheringClusterType { Unknown, PlayerIsland, GuildIsland, Expedition, SafeArea, Yellow, Red, Black, Corrupted }

public sealed record GatheringStatisticsEntry<TSource>(TSource Source, Guid SessionId, string UniqueName,
    GatheringResourceType ResourceType, long TimestampUtc, DateTime TimestampLocal, DateTime ChartBucketStart,
    int StandardAmount, int BonusAmount, int PremiumBonusAmount, int TotalAmount, int GainedFame,
    int MiningProcesses, int GatheringProcesses, long TotalValue, long EstimatedMarketValueInternal,
    string ClusterIndex, string ClusterUniqueName, GatheringMapType MapType, string InstanceName) where TSource : class;

public sealed record GatheringGroupedResource
{
    public string UniqueName { get; init; } = string.Empty;
    public string ClusterIndex { get; init; } = string.Empty;
    public long EstimatedMarketValueInternal { get; init; }
    public int GainedStandardAmount { get; init; }
    public int GainedBonusAmount { get; init; }
    public int GainedPremiumBonusAmount { get; init; }
    public int GainedTotalAmount { get; init; }
    public int GainedFame { get; init; }
    public int MiningProcesses { get; init; }
    public bool HasBeenFished { get; init; }
    // WPF truncates the weighted unit estimate before calculating the displayed group value.
    public long TotalMarketValue => GatheringStatisticsMath.RowValue(GainedTotalAmount, EstimatedMarketValueInternal);
}

public sealed record GatheringResourceSummary
{
    public int Rank { get; init; }
    public string UniqueName { get; init; } = string.Empty;
    public long TimesGathered { get; init; }
    public long TotalAmount { get; init; }
    public long TotalValue { get; init; }
    public double AverageValuePerGather { get; init; }
    public double GatheringDurationSeconds { get; init; }
    public string TopLocation { get; init; } = string.Empty;
}

public sealed record GatheringMapSummary
{
    public string Name { get; init; } = string.Empty;
    public string ClusterIndex { get; init; } = string.Empty;
    public long TimesGathered { get; init; }
    public long TotalValue { get; init; }
    public int ResourceTypeCount { get; init; }
    public double GatheringDurationSeconds { get; init; }
    public GatheringClusterType ClusterType { get; init; }
    public string? MostGatheredResource { get; init; }
    public int PaletteIndex { get; init; }
}

public sealed record GatheringResourceTypeSummary(GatheringResourceType ResourceType, long Amount, long Value, double SharePercentage);

public static class GatheringStatisticsMath
{
    public static GatheringResourceType Classify(string? shopSubCategory2, bool hasBeenFished)
        => hasBeenFished ? GatheringResourceType.Fishing : shopSubCategory2?.ToLowerInvariant() switch
        {
            "wood" => GatheringResourceType.Wood, "fiber" => GatheringResourceType.Fiber,
            "hide" => GatheringResourceType.Hide, "ore" => GatheringResourceType.Ore,
            "rock" => GatheringResourceType.Rock, _ => GatheringResourceType.Unknown
        };

    // Matches Gathered.TotalMarketValue -> FixPoint.FromFloatingPointValue -> IntegerValue,
    // including unchecked integer multiplication and the original floating-point conversion.
    public static long RowValue(int totalAmount, long estimatedInternal)
        => unchecked((long)Math.Round((double)unchecked(totalAmount * (estimatedInternal / 10_000)) * 10_000)) / 10_000;
}

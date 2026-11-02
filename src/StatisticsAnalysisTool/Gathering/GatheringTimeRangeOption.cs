using System.Linq;
using StatisticsAnalysisTool.Localization;
using System.Collections.Generic;

namespace StatisticsAnalysisTool.Gathering;

public sealed class GatheringTimeRangeOption
{
    public string Name { get; init; } = string.Empty;
    public int BucketCount { get; init; }
    public GatheringTimeRangeUnit Unit { get; init; }

    public static IReadOnlyList<GatheringTimeRangeOption> CreateDefault()
    {
        return StatisticsAnalysisTool.ApplicationCore.Gathering.GatheringTimeBuckets.Defaults
            .Select(option => Create(option.BucketCount, (GatheringTimeRangeUnit)option.Unit,
                $"{option.BucketCount} {LocalizationController.Translation(option.Unit switch
                {
                    StatisticsAnalysisTool.ApplicationCore.Gathering.GatheringTimeRangeUnit.Minute => "MINUTES",
                    StatisticsAnalysisTool.ApplicationCore.Gathering.GatheringTimeRangeUnit.Hour => option.BucketCount == 1 ? "HOUR" : "HOURS",
                    _ => "DAYS"
                })}"))
            .ToList();
    }

    private static GatheringTimeRangeOption Create(int bucketCount, GatheringTimeRangeUnit unit, string name)
    {
        return new GatheringTimeRangeOption
        {
            Name = name,
            BucketCount = bucketCount,
            Unit = unit
        };
    }
}
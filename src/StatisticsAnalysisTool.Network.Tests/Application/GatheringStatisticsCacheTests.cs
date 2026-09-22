using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Gathering;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using GatheringChartValueType = StatisticsAnalysisTool.ApplicationCore.Gathering.GatheringChartValueType;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class GatheringStatisticsCacheTests
{
    private static readonly DateTime Now = new(2026, 10, 6, 12, 30, 0, DateTimeKind.Utc);
    private sealed class Source(GatheringSessionRow row, string? category = "wood")
    {
        public GatheringSessionRow Row { get; set; } = row;
        public string? Category { get; set; } = category;
    }
    private static Source Row(int amount = 1, long price = 100_000, double hoursAgo = 0) => new(new()
    {
        UniqueItemName = "wood", Timestamp = Now.AddHours(-hoursAgo).Ticks, GainedStandardAmount = amount,
        EstimatedMarketValueInternal = price, MiningProcesses = 1, ClusterIndex = "Map"
    });
    private static GatheringStatisticsCache<Source> Cache()
    {
        return new(source =>
        {
            var row = source.Row;
            var amount = unchecked(row.GainedStandardAmount + row.GainedBonusAmount + row.GainedPremiumBonusAmount);
            return new(source, row.SessionId, row.UniqueItemName ?? string.Empty,
                GatheringStatisticsMath.Classify(source.Category, row.HasBeenFished), row.Timestamp,
                new DateTime(row.Timestamp, DateTimeKind.Unspecified), default, row.GainedStandardAmount, row.GainedBonusAmount,
                row.GainedPremiumBonusAmount, amount, row.GainedFame, row.MiningProcesses, row.HasBeenFished ? 1 : row.MiningProcesses,
                GatheringStatisticsMath.RowValue(amount, row.EstimatedMarketValueInternal), row.EstimatedMarketValueInternal,
                row.ClusterIndex ?? string.Empty, $"{row.ClusterIndex} ", row.MapType, row.InstanceName ?? string.Empty);
        }, ticks => new(ticks, DateTimeKind.Unspecified), (index, _, instance) => $"{index} {instance}",
            _ => GatheringClusterType.Red, () => "No data");
    }
    private static void Rebuild(GatheringStatisticsCache<Source> cache, params Source[] sources)
        => cache.Rebuild(sources, null, Now.AddHours(-23), Now.AddHours(1), 24, GatheringTimeRangeUnit.Hour);

    [Test]
    public void Update_RemovesFrozenOldValuesAndReportsBothCategories()
    {
        var cache = Cache(); var source = Row(amount: 2, price: 0); var other = Row(amount: 3, price: 200_000, hoursAgo: 2);
        Rebuild(cache, source, other);
        source.Row = source.Row with { UniqueItemName = "ore", ClusterIndex = "Other", EstimatedMarketValueInternal = 500_000, GainedStandardAmount = 4 };
        source.Category = "ore";
        cache.Update(source).Should().BeEquivalentTo(new[] { GatheringResourceType.Wood, GatheringResourceType.Ore });
        cache.TotalResources.Should().Be(7); cache.TotalValue.Should().Be(260); cache.BestSingleGatheringValue.Should().Be(200);
        cache.GetResourceValue(GatheringResourceType.Wood).Should().Be(60); cache.GetResourceValue(GatheringResourceType.Ore).Should().Be(200);
        cache.CreateResourceSummaries().Should().HaveCount(2); cache.CreateMapSummaries().Should().HaveCount(2);
        cache.Remove(source).Should().BeEquivalentTo(new[] { GatheringResourceType.Ore });
        cache.TotalValue.Should().Be(60); cache.GatheringDurationSeconds.Should().Be(0);
        cache.Remove(other); cache.TotalValue.Should().Be(0); cache.CreateMostGatheredResource().Should().BeNull();
        cache.CreateMapSummaries().Should().BeEmpty(); cache.CreateResourceTypeTotals().Should().BeEmpty(); cache.BestSingleGatheringValue.Should().Be(0);
    }

    [Test]
    public void DuplicateValuesAndTimestamps_RemainUntilTheirLastSourceIsRemoved()
    {
        var cache = Cache(); var first = Row(price: 200_000); var second = Row(price: 200_000); var older = Row(hoursAgo: 2);
        Rebuild(cache, first, second, older); cache.Remove(first);
        cache.BestSingleGatheringValue.Should().Be(20); cache.GatheringDurationSeconds.Should().Be(7200);
        cache.GetRecentGatherings(5).Should().Equal(second, older);
        cache.Remove(second); cache.BestSingleGatheringValue.Should().Be(10); cache.GatheringDurationSeconds.Should().Be(0);
        cache.CreateGroupedResources(GatheringResourceType.Wood).Single().GainedTotalAmount.Should().Be(1);
    }

    [Test]
    public void Filters_UseSessionAndShapeIdentityAndUpdateCanRemoveAChangedSession()
    {
        var cache = Cache(); var first = Row(); var selected = Guid.NewGuid(); first.Row = first.Row with { SessionId = selected };
        var second = Row(); cache.Rebuild([first, second], selected, Now.AddHours(-23), Now.AddHours(1), 24, GatheringTimeRangeUnit.Hour);
        cache.TotalResources.Should().Be(1); cache.MatchesFilter(selected, 24, GatheringTimeRangeUnit.Hour).Should().BeTrue();
        cache.MatchesFilter(null, 24, GatheringTimeRangeUnit.Hour).Should().BeFalse();
        cache.MatchesFilter(selected, 12, GatheringTimeRangeUnit.Hour).Should().BeFalse();
        cache.MatchesFilter(selected, 24, GatheringTimeRangeUnit.Minute).Should().BeFalse();
        first.Row = first.Row with { SessionId = Guid.NewGuid() }; cache.Update(first).Should().Contain(GatheringResourceType.Wood);
        cache.TotalResources.Should().Be(0); cache.Update(second).Should().BeEmpty();
    }

    [Test]
    public void AdvanceTimeRange_ExpiresOnlyAndRequiresUpdateOrRebuildForPreviouslyExcludedRows()
    {
        var cache = Cache(); var first = Row(); var future = Row(hoursAgo: -1);
        cache.Rebuild([first, future], null, Now.AddHours(-1), Now.AddHours(1), 2, GatheringTimeRangeUnit.Hour);
        cache.TotalResources.Should().Be(1); // future equals exclusive end
        cache.AdvanceTimeRange(Now.AddTicks(1), Now.AddHours(2)).Should().Contain(GatheringResourceType.Wood);
        cache.TotalResources.Should().Be(0); cache.Update(future); cache.TotalResources.Should().Be(1);
        cache.AdvanceTimeRange(Now.AddHours(-1), Now.AddHours(2)).Should().BeEmpty();
        cache.TotalResources.Should().Be(1); // moving time backward does not resurrect expired entries
        cache.Rebuild([first, future], null, Now.AddHours(-1), Now.AddHours(2), 3, GatheringTimeRangeUnit.Hour);
        cache.TotalResources.Should().Be(2);
    }

    [Test]
    public void FishingAndHarvestOfSameUniqueName_ShareSummaryButKeepSeparateCategoryGroups()
    {
        var cache = Cache(); var harvest = Row(amount: 2); var fish = Row(amount: 3); fish.Row = fish.Row with { HasBeenFished = true, MiningProcesses = 0 };
        Rebuild(cache, harvest, fish);
        cache.CreateResourceSummaries().Should().ContainSingle(); cache.CreateResourceSummaries()[0].TimesGathered.Should().Be(2);
        cache.CreateMostGatheredResource()!.HasBeenFished.Should().BeTrue(); cache.TotalGatheringProcesses.Should().Be(2);
        cache.CreateGroupedResources(GatheringResourceType.Wood).Single().GainedTotalAmount.Should().Be(2);
        cache.CreateGroupedResources(GatheringResourceType.Fishing).Single().MiningProcesses.Should().Be(0);
        cache.Remove(fish); cache.CreateMostGatheredResource()!.HasBeenFished.Should().BeFalse();
    }

    [Test]
    public void GroupConversion_UsesCheckedWindowsInt32Limits()
    {
        var cache = Cache(); Rebuild(cache, Row(amount: int.MaxValue, price: 0), Row(price: 0));
        cache.TotalResources.Should().Be((long)int.MaxValue + 1);
        ((Action)(() => cache.CreateGroupedResources(GatheringResourceType.Wood))).Should().Throw<OverflowException>();
    }

    [Test]
    public void ResourceTopLocation_PreservesUntrimmedDisplayWhileMapOverviewTrimsAndHasFallback()
    {
        var cache = Cache(); var first = Row(); var blank = Row(price: 300_000); blank.Row = blank.Row with { ClusterIndex = null };
        Rebuild(cache, first, blank);
        cache.CreateResourceSummaries()[0].TopLocation.Should().Be(" ");
        cache.CreateMapSummaries()[0].Name.Should().Be("No data");
        cache.CreateMostGatheredCluster()!.ClusterIndex.Should().Be("Map"); // mining count tie keeps first
    }

    [Test]
    public void GroupWeightedPricesAndUnknownCategories_UseUncheckedWindowsAccumulatorArithmetic()
    {
        var cache = Cache(); var source = Row(amount: int.MaxValue, price: long.MaxValue); source.Category = "unknown";
        Rebuild(cache, source);
        cache.TotalResources.Should().Be(int.MaxValue);
        cache.CreateResourceTypeTotals().Should().BeEmpty();
        cache.CreateMostGatheredResource()!.EstimatedMarketValueInternal.Should().Be(unchecked(long.MaxValue * int.MaxValue) / int.MaxValue);
        cache.GetChartValue(GatheringResourceType.Unknown, new DateTime(2026, 10, 6, 12, 0, 0), GatheringChartValueType.ResourceAmount).Should().Be(int.MaxValue);
    }
}

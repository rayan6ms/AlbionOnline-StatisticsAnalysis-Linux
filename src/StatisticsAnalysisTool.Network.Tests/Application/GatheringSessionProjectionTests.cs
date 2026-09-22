using System.Globalization;
using System.Text.Json;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Gathering;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using WpfGathering = StatisticsAnalysisTool.Gathering;
using GatheringChartValueType = StatisticsAnalysisTool.ApplicationCore.Gathering.GatheringChartValueType;
using static StatisticsAnalysisTool.Network.Tests.Application.GatheringStorageFixtures;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class GatheringSessionProjectionTests
{
    private static readonly DateTime Now = new(2026, 10, 6, 12, 37, 45, DateTimeKind.Utc);
    private static readonly Guid Session = Guid.Parse("e4cb6e1a-f9bb-44b3-9e17-22218a8b625c");
    private static GatheringSessionRow Gather(string name = "wood", int amount = 1, long price = 100_000,
        double hoursAgo = 0, string cluster = "1001", bool fish = false) => new()
    {
        SessionId = Session, CharacterName = "Alice", UniqueItemName = name, Timestamp = Now.AddHours(-hoursAgo).Ticks,
        GainedStandardAmount = amount, EstimatedMarketValueInternal = price, ClusterIndex = cluster,
        HasBeenFished = fish, MiningProcesses = fish ? 0 : 1
    };
    private static GatheringSessionHostSnapshot Snapshot(params GatheringSessionRow[] rows)
        => new(rows, [new(null, string.Empty, null, null, false, false)], null, null, false, false, false, null);
    private static GatheringSessionStatisticsSnapshot Project(GatheringSessionHostSnapshot host,
        GatheringTimeRangeOption? range = null, TimeZoneInfo? zone = null, DateTime? now = null,
        GatheringChartValueType value = GatheringChartValueType.ResourceAmount, IReadOnlySet<GatheringResourceType>? selected = null)
        => GatheringSessionProjection.Create(host, range ?? GatheringTimeBuckets.Default, now ?? Now, zone ?? TimeZoneInfo.Utc,
            name => name == "missing" ? null : name, (index, type, instance) => $"{index} {instance}",
            _ => GatheringClusterType.Black, CultureInfo.GetCultureInfo("en-US"), "All", "No data", "Other", value, selected);

    [Test]
    public void Enums_MatchActualWindowsSourceAndDefaultTimeChoices()
    {
        Enum.GetNames<GatheringResourceType>().Should().Equal(Enum.GetNames<WpfGathering.GatheringResourceType>());
        Enum.GetValues<GatheringResourceType>().Select(x => (int)x).Should().Equal(Enum.GetValues<WpfGathering.GatheringResourceType>().Select(x => (int)x));
        Enum.GetNames<GatheringTimeRangeUnit>().Should().Equal(Enum.GetNames<WpfGathering.GatheringTimeRangeUnit>());
        Enum.GetValues<GatheringTimeRangeUnit>().Select(x => (int)x).Should().Equal(Enum.GetValues<WpfGathering.GatheringTimeRangeUnit>().Select(x => (int)x));
        Enum.GetNames<GatheringChartValueType>().Should().Equal(Enum.GetNames<WpfGathering.GatheringChartValueType>());
        Enum.GetValues<GatheringChartValueType>().Select(x => (int)x).Should().Equal(Enum.GetValues<WpfGathering.GatheringChartValueType>().Select(x => (int)x));
        Enum.GetNames<GatheringClusterType>().Should().Equal(Enum.GetNames<StatisticsAnalysisTool.Cluster.ClusterType>());
        Enum.GetValues<GatheringClusterType>().Select(x => (int)x).Should().Equal(Enum.GetValues<StatisticsAnalysisTool.Cluster.ClusterType>().Select(x => (int)x));
        GatheringTimeBuckets.Defaults.Select(x => (x.BucketCount, x.Unit)).Should().Equal(
            (10, GatheringTimeRangeUnit.Minute), (30, GatheringTimeRangeUnit.Minute), (1, GatheringTimeRangeUnit.Hour),
            (3, GatheringTimeRangeUnit.Hour), (12, GatheringTimeRangeUnit.Hour), (24, GatheringTimeRangeUnit.Hour),
            (3, GatheringTimeRangeUnit.Day), (7, GatheringTimeRangeUnit.Day), (30, GatheringTimeRangeUnit.Day), (365, GatheringTimeRangeUnit.Day));
        GatheringTimeBuckets.Default.Should().Be(new GatheringTimeRangeOption(24, GatheringTimeRangeUnit.Hour));
    }

    [TestCase(10, GatheringTimeRangeUnit.Minute, "2026-10-06T12:28:00", "2026-10-06T12:38:00")]
    [TestCase(30, GatheringTimeRangeUnit.Minute, "2026-10-06T12:08:00", "2026-10-06T12:38:00")]
    [TestCase(1, GatheringTimeRangeUnit.Hour, "2026-10-06T12:00:00", "2026-10-06T13:00:00")]
    [TestCase(3, GatheringTimeRangeUnit.Hour, "2026-10-06T10:00:00", "2026-10-06T13:00:00")]
    [TestCase(12, GatheringTimeRangeUnit.Hour, "2026-10-06T01:00:00", "2026-10-06T13:00:00")]
    [TestCase(24, GatheringTimeRangeUnit.Hour, "2026-10-05T13:00:00", "2026-10-06T13:00:00")]
    [TestCase(3, GatheringTimeRangeUnit.Day, "2026-10-04T00:00:00", "2026-10-07T00:00:00")]
    [TestCase(7, GatheringTimeRangeUnit.Day, "2026-09-30T00:00:00", "2026-10-07T00:00:00")]
    [TestCase(30, GatheringTimeRangeUnit.Day, "2026-09-07T00:00:00", "2026-10-07T00:00:00")]
    [TestCase(365, GatheringTimeRangeUnit.Day, "2025-10-07T00:00:00", "2026-10-07T00:00:00")]
    public void TimeRange_UsesCurrentLocalBucketAndExclusiveFollowingBucket(int count, GatheringTimeRangeUnit unit, string start, string end)
    {
        var range = GatheringTimeBuckets.GetRange(new(count, unit), Now);
        range.Start.Should().Be(DateTime.Parse(start, CultureInfo.InvariantCulture));
        range.End.Should().Be(DateTime.Parse(end, CultureInfo.InvariantCulture));
        GatheringTimeBuckets.Create(range, CultureInfo.InvariantCulture).Should().HaveCount(count);
    }

    [Test]
    public void Projection_UsesHalfOpenLocalTimeAndIncludesLaterInCurrentBucket()
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("fixture-half-hour", TimeSpan.FromMinutes(330), "fixture", "fixture");
        var rows = new[] { Gather(), Gather(), Gather(), Gather() };
        var start = new DateTime(2026, 10, 6, 12, 30, 0, DateTimeKind.Utc);
        rows[0] = rows[0] with { Timestamp = start.AddTicks(-1).Ticks };
        rows[1] = rows[1] with { Timestamp = start.Ticks };
        rows[2] = rows[2] with { Timestamp = start.AddHours(1).AddTicks(-1).Ticks };
        rows[3] = rows[3] with { Timestamp = start.AddHours(1).Ticks };
        var result = Project(Snapshot(rows), new(1, GatheringTimeRangeUnit.Hour), zone);
        result.TotalResources.Should().Be(2); result.Series.First().Values.Should().Equal(2);
        result.TimeRange.Start.Hour.Should().Be(18);
    }

    [TestCase("2026-11-01T07:10:00Z", "2026-11-01T05:30:00Z", "2026-11-01T06:30:00Z", 3, "0,2,0")]
    [TestCase("2026-03-08T08:10:00Z", "2026-03-08T06:30:00Z", "2026-03-08T07:30:00Z", 4, "1,0,1,0")]
    public void Projection_PreservesRepeatedAndMissingLocalHoursAtDst(string clock, string first, string second, int count, string expected)
    {
        static DateTime Utc(string text) => DateTime.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);
        var result = Project(Snapshot(Gather() with { Timestamp = Utc(first).Ticks }, Gather() with { Timestamp = Utc(second).Ticks }),
            new(count, GatheringTimeRangeUnit.Hour), TimeZoneInfo.FindSystemTimeZoneById("America/New_York"), Utc(clock));
        result.Series.First().Values.Should().Equal(expected.Split(',').Select(x => double.Parse(x, CultureInfo.InvariantCulture)));
        result.Overview.GatheringDurationSeconds.Should().Be(3600);
    }

    [TestCase("WOOD", false, GatheringResourceType.Wood)]
    [TestCase("fiber", false, GatheringResourceType.Fiber)]
    [TestCase("hide", false, GatheringResourceType.Hide)]
    [TestCase("ore", false, GatheringResourceType.Ore)]
    [TestCase("rock", false, GatheringResourceType.Rock)]
    [TestCase("wood ", false, GatheringResourceType.Unknown)]
    [TestCase("fish", false, GatheringResourceType.Unknown)]
    [TestCase(null, false, GatheringResourceType.Unknown)]
    [TestCase(null, true, GatheringResourceType.Fishing)]
    public void Category_UsesExactSubcategoryWithoutTrimmingAndFishingOverride(string? category, bool fish, GatheringResourceType expected)
        => GatheringStatisticsMath.Classify(category, fish).Should().Be(expected);

    [TestCase(3, 19_999L)]
    [TestCase(3, 9_999L)]
    [TestCase(3, -19_999L)]
    [TestCase(-3, 19_999L)]
    [TestCase(int.MaxValue, long.MaxValue)]
    [TestCase(int.MinValue, long.MinValue)]
    public void RowValue_ExecutesActualWindowsFixPointArithmetic(int amount, long price)
    {
        var expected = StatisticsAnalysisTool.Common.FixPoint.FromFloatingPointValue(
            unchecked(amount * StatisticsAnalysisTool.Common.FixPoint.FromInternalValue(price).IntegerValue)).IntegerValue;
        GatheringStatisticsMath.RowValue(amount, price).Should().Be(expected);
    }

    [Test]
    public void Groups_KeepWeightedUnitPriceAndExactRowTotalsAsDifferentValues()
    {
        var result = Project(Snapshot(Gather(amount: 1, price: 100_000) with { GainedFame = 5, MiningProcesses = 2 },
            Gather(amount: 3, price: 200_000, hoursAgo: 1) with { GainedFame = 7, MiningProcesses = 3 }));
        var group = result.Categories.Single(x => x.ResourceType == GatheringResourceType.Wood).Resources.Single();
        group.EstimatedMarketValueInternal.Should().Be(175_000); group.TotalMarketValue.Should().Be(68);
        group.GainedFame.Should().Be(12); group.MiningProcesses.Should().Be(5);
        result.TotalValue.Should().Be(70); result.TotalGatheringProcesses.Should().Be(5);
        result.Overview.AverageResourceValue.Should().Be(17.5);
        result.Overview.BestSingleGatheringValue.Should().Be(60);
    }

    [Test]
    public void Rates_UseEachCategoryDurationWithOneHourMinimum()
    {
        var result = Project(Snapshot(Gather(price: 6_000_000, hoursAgo: 2), Gather(price: 6_000_000),
            Gather("ore", price: 9_000_000, hoursAgo: 1)));
        result.TotalValuePerHour.Should().Be(1050);
        result.Categories.Single(x => x.ResourceType == GatheringResourceType.Wood).ValuePerHour.Should().Be(600);
        result.Categories.Single(x => x.ResourceType == GatheringResourceType.Ore).ValuePerHour.Should().Be(900);
        result.Overview.GatheringDurationSeconds.Should().Be(7200);
    }

    [Test]
    public void Overview_UnknownAndBlankResourcesAffectTotalsButNotKnownTypeSharesOrUniqueNames()
    {
        var result = Project(Snapshot(Gather(amount: 2), Gather("", amount: 1), Gather("missing", amount: 1), Gather("ore", fish: true)));
        result.TotalResources.Should().Be(5); result.TotalGatheringProcesses.Should().Be(4);
        result.Overview.UniqueResourceTypes.Should().Be(3);
        result.Overview.ResourceTypeSummaries.Select(x => x.ResourceType).Should().Equal(GatheringResourceType.Wood, GatheringResourceType.Fishing);
        result.Overview.ResourceTypeSummaries.Select(x => x.SharePercentage).Should().Equal(40, 20);
        result.HasIncompleteContext.Should().BeTrue();
        result.Overview.BestGatheringMap!.ResourceTypeCount.Should().Be(2);
    }

    [Test]
    public void Ranking_OverviewBreaksAmountTiesByValueWhileLegacyMostResourceKeepsFirst()
    {
        var result = Project(Snapshot(Gather("wood", amount: 5), Gather("ore", amount: 5, price: 200_000)));
        result.MostGatheredResource!.UniqueName.Should().Be("wood");
        result.Overview.MostGatheredResourceDetails!.UniqueName.Should().Be("ore");
        result.Overview.BestResource!.UniqueName.Should().Be("ore");
        result.Overview.TopGatheredResources.Select(x => (x.Rank, x.UniqueName)).Should().Equal((1, "ore"), (2, "wood"));
        result.Overview.BestGatheringMap!.MostGatheredResource.Should().Be("ore");
    }

    [Test]
    public void Maps_UseFullMapTypeInstanceIdentityAndTopFivePlusSummedRemainder()
    {
        var rows = Enumerable.Range(0, 7).Select(i => Gather(price: (7 - i) * 100_000L) with
            { InstanceName = $"island-{i}", MapType = i % 2 == 0 ? GatheringMapType.Island : GatheringMapType.Hideout }).ToArray();
        var result = Project(Snapshot(rows));
        result.Overview.LocationSummaries.Should().HaveCount(6);
        var other = result.Overview.LocationSummaries.Last();
        other.Name.Should().Be("Other"); other.TotalValue.Should().Be(30); other.TimesGathered.Should().Be(2);
        other.ResourceTypeCount.Should().Be(2); other.ClusterIndex.Should().BeEmpty(); other.PaletteIndex.Should().Be(5);
        result.MostGatheredCluster!.MiningProcesses.Should().Be(7);
        result.Overview.LocationSummaries.Select(x => x.PaletteIndex).Should().Equal(0, 1, 2, 3, 4, 5);
    }

    [Test]
    public void RecentRows_AreNewestFirstAndBoundedToFive()
    {
        var result = Project(Snapshot(Enumerable.Range(0, 8).Select(i => Gather(hoursAgo: i)).ToArray()));
        result.Overview.RecentGatherings.Select(x => x.Timestamp).Should().Equal(Enumerable.Range(0, 5).Select(i => Now.AddHours(-i).Ticks));
    }

    [Test]
    public void ChartSelection_ChangesSeriesWithoutChangingStatisticsAndHasBothValueModes()
    {
        var host = Snapshot(Gather(amount: 3, price: 19_999));
        var result = Project(host, value: GatheringChartValueType.ResourceSilverValue, selected: new HashSet<GatheringResourceType> { GatheringResourceType.Wood });
        result.Series.Should().ContainSingle(); result.Series[0].Values.Sum().Should().Be(3);
        Project(host, selected: new HashSet<GatheringResourceType>()).Series.Should().BeEmpty();
        Project(host).Series.Select(x => x.ResourceType).Should().Equal(GatheringResourceType.Wood, GatheringResourceType.Fiber,
            GatheringResourceType.Hide, GatheringResourceType.Ore, GatheringResourceType.Rock, GatheringResourceType.Fishing);
        Project(host).TotalResources.Should().Be(result.TotalResources);
    }

    [TestCase("en-US")]
    [TestCase("pt-BR")]
    public void Labels_UseInjectedCultureAndLocalClockWithoutAlteringIdentity(string cultureName)
    {
        var culture = CultureInfo.GetCultureInfo(cultureName);
        var expected = Now.ToString("g", culture);
        GatheringTimeBuckets.SessionLabel(Now, " ", true, culture).Should().Be($"* {expected} | ?");
        GatheringTimeBuckets.SessionLabel(Now, "Alice", false, culture).Should().Be($"{expected} | Alice");
        var day = GatheringTimeBuckets.Create(new(Now.Date, Now.Date.AddDays(1), 1, GatheringTimeRangeUnit.Day), culture);
        day[0].Label.Should().Be(Now.Date.ToString("d", culture));
        var hour = GatheringTimeBuckets.Create(new(Now, Now.AddHours(1), 1, GatheringTimeRangeUnit.Hour), culture);
        hour[0].Label.Should().Be(Now.ToString("dd.MM HH:mm", culture));
    }

    [Test]
    public void EmptyAndUnavailableProjection_PreservesEvidenceAndReturnsZeroOrNullSummaries()
    {
        var result = Project(Snapshot() with { HasSequenceGap = true, HasIncompleteIdentity = true, HasIncompleteContext = true, Error = "fixture error" });
        result.TotalValue.Should().Be(0); result.MostGatheredResource.Should().BeNull(); result.MostGatheredCluster.Should().BeNull();
        result.Overview.BestGatheringMap.Should().BeNull(); result.Overview.BestResource.Should().BeNull();
        result.HasSequenceGap.Should().BeTrue(); result.HasIncompleteIdentity.Should().BeTrue(); result.HasIncompleteContext.Should().BeTrue();
        result.Error.Should().Be("fixture error");
        var noRange = GatheringSessionProjection.Create(Snapshot(Gather()), null, Now, TimeZoneInfo.Utc,
            _ => "wood", (_, _, _) => "Map", _ => GatheringClusterType.Unknown, CultureInfo.InvariantCulture, "All", "None", "Other");
        noRange.TotalResources.Should().Be(0); noRange.Buckets.Should().BeEmpty(); noRange.Series.Should().BeEmpty();
    }

    [Test]
    public void ActiveEmptySession_CanBeSelectedAndHasExactMarkerWithoutHistoryTotals()
    {
        var activeId = Guid.NewGuid();
        var host = Snapshot(Gather()) with
        {
            SelectedSessionId = activeId,
            Choices = [new(null, "", null, null, false, false), new(activeId, "Alice", Now, null, true, false)]
        };
        var result = Project(host);
        result.TotalResources.Should().Be(0); result.SelectedSessionId.Should().Be(activeId);
        result.Sessions[1].Label.Should().Be($"* {Now.ToString("g", CultureInfo.GetCultureInfo("en-US"))} | Alice");
        result.Sessions[1].Choice.CanDelete.Should().BeFalse();
    }

    [Test]
    public void FishProjection_DoesNotRequireResourceCategoryLookup()
    {
        var result = GatheringSessionProjection.Create(Snapshot(Gather("fish", fish: true)), GatheringTimeBuckets.Default,
            Now, TimeZoneInfo.Utc, _ => throw new InvalidOperationException("Fish must not query category"),
            (_, _, _) => "Map", _ => GatheringClusterType.Unknown, CultureInfo.InvariantCulture, "All", "None", "Other");
        result.TotalGatheringProcesses.Should().Be(1); result.HasIncompleteContext.Should().BeFalse();
        result.Categories.Single(x => x.ResourceType == GatheringResourceType.Fishing).Resources.Should().ContainSingle();
    }

    [Test]
    public void Projection_ClonesFuturePropertiesAndCannotModifyCommittedInput()
    {
        var row = Gather() with { AdditionalProperties = new() { ["Future"] = JsonSerializer.SerializeToElement(new { Mode = 1 }) } };
        var input = Snapshot(row); var result = Project(input);
        result.Overview.RecentGatherings[0].AdditionalProperties!.Clear();
        input.Rows[0].AdditionalProperties.Should().ContainKey("Future");
    }

    [TestCase(DateTimeKind.Local)]
    [TestCase(DateTimeKind.Unspecified)]
    public void Projection_RejectsAmbiguousClockInsteadOfGuessingLocalTime(DateTimeKind kind)
        => ((Action)(() => Project(Snapshot(), now: DateTime.SpecifyKind(Now, kind)))).Should().Throw<ArgumentException>();

    [Test]
    public async Task HostSelectionAndDeletion_ProjectsCommittedRowsWithoutMutatingOrPersistingSelection()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope();
        var older = Gather(amount: 2) with { SessionId = Guid.Empty, CharacterName = "", Timestamp = Now.AddHours(-1).Ticks };
        var rows = new[] { older, Gather(amount: 3) };
        File.WriteAllText(Path.Combine(directory.Path, "Gathering.json"), GatheringSessionRecordCodec.Serialize(rows));
        var host = Host(Store(directory)); (await host.LoadAsync(Now)).Should().BeTrue();
        (await host.SelectAsync(Guid.Empty)).Should().BeTrue();
        var current = host.Current;
        var original = GatheringSessionRecordCodec.Serialize(current.Rows);
        var result = Project(current);
        result.TotalResources.Should().Be(2); result.Sessions[0].Label.Should().Be("All");
        result.Sessions.Should().Contain(x => x.Choice.SessionId == Guid.Empty && x.Label.EndsWith(" | ?"));
        current.Rows.Should().HaveCount(2);
        var returned = result.Overview.RecentGatherings[0];
        returned.Should().NotBeSameAs(current.Rows[0]);
        GatheringSessionRecordCodec.Serialize(current.Rows).Should().Be(original);
        (await host.DeleteAsync(Guid.Empty, Now)).Should().BeTrue();
        var after = Project(host.Current); after.SelectedSessionId.Should().BeNull(); after.TotalResources.Should().Be(3);
        result.TotalResources.Should().Be(2); // old generation remains owned and usable
        var restarted = Host(Store(directory)); await restarted.LoadAsync(Now);
        Project(restarted.Current).TotalResources.Should().Be(3);
    }
}

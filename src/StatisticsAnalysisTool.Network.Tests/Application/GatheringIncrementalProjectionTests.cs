using System.Globalization;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Gathering;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network;
using StatisticsAnalysisTool.Network.Tracking;
using GatheringChartValueType = StatisticsAnalysisTool.ApplicationCore.Gathering.GatheringChartValueType;
using static StatisticsAnalysisTool.Network.Tests.Application.CharacterCaptureFixtures;
using static StatisticsAnalysisTool.Network.Tests.Application.GatheringStorageFixtures;
using static StatisticsAnalysisTool.Network.Tests.Application.GatheringSessionLifecycleTests;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class GatheringIncrementalProjectionTests
{
    private static void Harvest(CharacterCaptureFixtures fixture, long resource, int item = 50)
        => fixture.Accumulator.Add(new EventPacket((short) EventCodes.HarvestFinished,
            new() { [0] = 100L, [3] = resource, [4] = item, [5] = 3 }), Start);

    // Independent stable references and explicit WPF refresh operations form the same-sequence oracle.
    private sealed class ReferenceSource(GatheringSessionRow row) { internal GatheringSessionRow Row = row; }
    private static GatheringStatisticsCache<ReferenceSource> ReferenceCache(GatheringProjectionContext context)
        => new(source =>
        {
            var row = source.Row; var amount = unchecked(row.GainedStandardAmount + row.GainedBonusAmount + row.GainedPremiumBonusAmount);
            var cluster = row.ClusterIndex ?? ""; var instance = row.InstanceName ?? "";
            return new(source, row.SessionId, row.UniqueItemName ?? "",
                GatheringStatisticsMath.Classify(row.HasBeenFished ? null : context.Category(row.UniqueItemName ?? ""), row.HasBeenFished),
                row.Timestamp, TimeZoneInfo.ConvertTimeFromUtc(new(row.Timestamp, DateTimeKind.Utc), context.TimeZone), default,
                row.GainedStandardAmount, row.GainedBonusAmount, row.GainedPremiumBonusAmount, amount, row.GainedFame,
                row.MiningProcesses, row.HasBeenFished ? 1 : row.MiningProcesses,
                GatheringStatisticsMath.RowValue(amount, row.EstimatedMarketValueInternal), row.EstimatedMarketValueInternal,
                cluster, context.MapName(cluster, row.MapType, instance), row.MapType, instance);
        }, ticks => TimeZoneInfo.ConvertTimeFromUtc(new(ticks, DateTimeKind.Utc), context.TimeZone),
            context.MapName, context.ClusterType, () => context.NoData);

    private static void AssertReference(GatheringSessionStatisticsSnapshot actual, GatheringStatisticsCache<ReferenceSource> cache)
    {
        actual.TotalResources.Should().Be(cache.TotalResources);
        actual.TotalGatheringProcesses.Should().Be(cache.TotalGatheringProcesses);
        actual.TotalValue.Should().Be(cache.TotalValue); actual.TotalValuePerHour.Should().Be(cache.TotalValuePerHour);
        actual.MostGatheredResource.Should().BeEquivalentTo(cache.CreateMostGatheredResource());
        actual.MostGatheredCluster.Should().BeEquivalentTo(cache.CreateMostGatheredCluster());
        var overview = GatheringOverview.Create(cache, "Other");
        actual.Overview.Should().BeEquivalentTo(new GatheringStatisticsOverview<GatheringSessionRow>(overview.UniqueResourceTypes,
            overview.AverageResourceValue, overview.BestSingleGatheringValue, overview.GatheringDurationSeconds,
            overview.BestResource, overview.MostGatheredResourceDetails, overview.BestGatheringMap,
            overview.ResourceTypeSummaries, overview.LocationSummaries, overview.TopGatheredResources,
            overview.RecentGatherings.Select(x => x.Row).ToArray()), options => options.WithStrictOrdering());
        actual.Categories.Should().BeEquivalentTo(GatheringOverview.Palette.Select(type => new GatheringCategoryStatistics(type,
            cache.CreateGroupedResources(type), cache.GetResourceValue(type), cache.GetResourceValuePerHour(type))),
            options => options.WithStrictOrdering());
        foreach (var series in actual.Series)
            series.Values.Should().Equal(actual.Buckets.Select(bucket => cache.GetChartValue(series.ResourceType,
                bucket.Start, GatheringChartValueType.ResourceAmount)));
    }

    private static GatheringSessionStatisticsSnapshot Pure(GatheringSessionHost host, GatheringProjectionContext context,
        DateTime now, GatheringTimeRangeOption? option = null)
        => GatheringSessionProjection.Create(host.Current, option ?? GatheringTimeBuckets.Default, now, context.TimeZone, context.Category,
            context.MapName, context.ClusterType, context.Culture, context.AllSessions, context.NoData, context.OtherMaps);

    [Test]
    public async Task FirstTouchBatch_WithZeroDtoObjectIdsMatchesWindowsRefreshIncludingTiedRankingsAndRecentRows()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var host = Host(Store(directory));
        await host.LoadAsync(Start.UtcDateTime); var context = Context(name => name == "ITEM_51" ? "ore" : "wood");
        var projection = new GatheringIncrementalProjection(context); var fixture = new CharacterCaptureFixtures(); fixture.Join();
        Harvest(fixture, 20); Harvest(fixture, 20); Harvest(fixture, 21, 51); Harvest(fixture, 21, 51); Harvest(fixture, 22, 52);
        await host.ApplyAsync(fixture.Snapshot()); var first = projection.Update(host, Start.UtcDateTime);
        var sources = host.Current.Rows.Select(row => new ReferenceSource(row)).ToArray();
        var cache = ReferenceCache(context); cache.Rebuild(sources, null, first.TimeRange.Start, first.TimeRange.End, 24, GatheringTimeRangeUnit.Hour);
        AssertReference(first, cache); host.Current.Rows.Should().OnlyContain(x => x.ObjectId == 0);

        // The second source is touched first, even though its DTO occurs after the first source.
        Harvest(fixture, 21, 51); Harvest(fixture, 20); Harvest(fixture, 21, 51); Harvest(fixture, 20); Harvest(fixture, 22, 52);
        await host.ApplyAsync(fixture.Snapshot());
        host.ProjectionCommit.ChangedRows.Should().Equal(new[] { 1, 0, 2 }.Select(i => host.ReplayState.RowProofs[i].RowId));
        for (var i = 0; i < sources.Length; i++) sources[i].Row = host.Current.Rows[i];
        foreach (var i in new[] { 1, 0, 2 }) cache.Update(sources[i]);
        cache.AdvanceTimeRange(first.TimeRange.Start, first.TimeRange.End);
        var next = projection.Update(host, Start.UtcDateTime); AssertReference(next, cache);
        next.Overview.TopGatheredResources.Take(2).Select(x => x.TotalAmount).Should().Equal(12, 12);
        projection.RebuildCount.Should().Be(1); projection.UpdatedRows.Should().Be(3);
        projection.Update(host, Start.UtcDateTime).Should().BeEquivalentTo(next, options => options.WithStrictOrdering());
        projection.UpdatedRows.Should().Be(3);
    }

    [Test]
    public async Task Prune_RemovesExpiredSourcesBeforeApplyingChangesWithoutARebuild()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var rows = new[] { Row(Start.AddYears(-3).UtcTicks) };
        await Store(directory).CommitAsync(rows, State(rows) with { NeedsReplayBaseline = false }, Guid.Empty);
        var host = Host(Store(directory)); await host.LoadAsync(Start.UtcDateTime);
        var projection = new GatheringIncrementalProjection(Context()); projection.Update(host, Start.UtcDateTime);
        var fixture = new CharacterCaptureFixtures(); fixture.Join(); fixture.Harvest(); await host.ApplyAsync(fixture.Snapshot());
        var actual = projection.Update(host, Start.UtcDateTime);
        actual.Should().BeEquivalentTo(Pure(host, Context(), Start.UtcDateTime), options => options.WithStrictOrdering());
        host.Current.Rows.Should().ContainSingle(); projection.RebuildCount.Should().Be(1); projection.UpdatedRows.Should().Be(1);
    }

    [Test]
    public async Task CommandsAndFilters_RebuildForSelectionResetAndHistoricalDeletion()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var host = Host(Store(directory)); await host.LoadAsync(Start.UtcDateTime);
        var context = Context(); var projection = new GatheringIncrementalProjection(context);
        var fixture = new CharacterCaptureFixtures(); fixture.Join(); fixture.Harvest(); await host.ApplyAsync(fixture.Snapshot());
        projection.Update(host, Start.UtcDateTime); var historical = host.Current.ActiveSession!.Id;
        fixture.Join("Bob"); fixture.Harvest(); await host.ApplyAsync(fixture.Snapshot()); projection.Update(host, Start.UtcDateTime);
        await host.SelectAsync(historical); projection.Update(host, Start.UtcDateTime).TotalResources.Should().Be(6);
        projection.RebuildCount.Should().Be(2);
        projection.Update(host, Start.UtcDateTime, new(10, GatheringTimeRangeUnit.Minute)); projection.RebuildCount.Should().Be(3);
        await host.DeleteAsync(historical, Start.UtcDateTime);
        projection.Update(host, Start.UtcDateTime).Should().BeEquivalentTo(Pure(host, context, Start.UtcDateTime), options => options.WithStrictOrdering());
        projection.RebuildCount.Should().Be(4);
        await host.ResetAsync(Start.UtcDateTime); projection.Update(host, Start.UtcDateTime).TotalResources.Should().Be(0);
        projection.RebuildCount.Should().Be(5);
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task RevisionDiscontinuity_RebuildsAfterSkippedGenerationsOrHostRecovery(bool recover)
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var host = Host(Store(directory)); await host.LoadAsync(Start.UtcDateTime);
        var projection = new GatheringIncrementalProjection(Context()); var fixture = new CharacterCaptureFixtures(); fixture.Join(); fixture.Harvest();
        await host.ApplyAsync(fixture.Snapshot()); projection.Update(host, Start.UtcDateTime);
        if (recover) { host = Host(Store(directory)); await host.LoadAsync(Start.UtcDateTime); }
        else { fixture.Harvest(); await host.ApplyAsync(fixture.Snapshot()); fixture.Harvest(); await host.ApplyAsync(fixture.Snapshot()); }
        projection.Update(host, Start.UtcDateTime).Should().BeEquivalentTo(Pure(host, Context(), Start.UtcDateTime), options => options.WithStrictOrdering());
        projection.RebuildCount.Should().Be(2); projection.UpdatedRows.Should().Be(0);
    }

    [Test]
    public async Task MetadataInvalidation_ReclassifiesAndRelabelsCommittedRowsWithoutChangingHostHistory()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var host = Host(Store(directory)); await host.LoadAsync(Start.UtcDateTime);
        var category = "wood"; var map = "Original";
        var context = Context(_ => category) with { MapName = (_, _, _) => map };
        var projection = new GatheringIncrementalProjection(context); var fixture = new CharacterCaptureFixtures(); fixture.Join(); fixture.Harvest();
        await host.ApplyAsync(fixture.Snapshot()); projection.Update(host, Start.UtcDateTime); var revision = host.ReplayState.Revision;
        category = "ore"; map = "Changed"; projection.Invalidate();
        var next = projection.Update(host, Start.UtcDateTime);
        next.Categories.Single(x => x.ResourceType == GatheringResourceType.Ore).TotalValue.Should().Be(next.TotalValue);
        next.Overview.BestGatheringMap!.Name.Should().Be("Changed");
        next.Should().BeEquivalentTo(Pure(host, context, Start.UtcDateTime), options => options.WithStrictOrdering());
        host.ReplayState.Revision.Should().Be(revision); projection.RebuildCount.Should().Be(2);
    }

    [Test]
    public async Task ProviderFailure_InvalidatesPartialCacheAndTheSameGenerationRebuildsOnRetry()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var host = Host(Store(directory)); await host.LoadAsync(Start.UtcDateTime);
        var fail = false; var context = Context(_ => fail ? throw new InvalidOperationException("fixture category") : "wood");
        var projection = new GatheringIncrementalProjection(context); var fixture = new CharacterCaptureFixtures(); fixture.Join(); fixture.Harvest();
        await host.ApplyAsync(fixture.Snapshot()); projection.Update(host, Start.UtcDateTime);
        fixture.Harvest(); await host.ApplyAsync(fixture.Snapshot()); fail = true;
        ((Action)(() => projection.Update(host, Start.UtcDateTime))).Should().Throw<InvalidOperationException>();
        fail = false; projection.Update(host, Start.UtcDateTime).Should().BeEquivalentTo(Pure(host, context, Start.UtcDateTime), options => options.WithStrictOrdering());
        projection.RebuildCount.Should().Be(2);
    }

    [TestCase("2026-11-01T07:10:00Z", "2026-11-01T05:30:00Z", "2026-11-01T06:30:00Z", 3)]
    [TestCase("2026-03-08T08:10:00Z", "2026-03-08T06:30:00Z", "2026-03-08T07:30:00Z", 4)]
    public async Task DstAndClockAdvance_FollowTheSameLocalTimeCacheSequence(string clock, string first, string second, int count)
    {
        static DateTime Utc(string text) => DateTime.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);
        var now = Utc(clock); using var directory = new DashboardStorageFixtures.DirectoryScope();
        var rows = new[] { Row(Utc(first).Ticks), Row(Utc(second).Ticks) };
        await Store(directory).CommitAsync(rows, State(rows), Guid.Empty); var host = Host(Store(directory)); await host.LoadAsync(now);
        var context = Context() with { TimeZone = TimeZoneInfo.FindSystemTimeZoneById("America/New_York") };
        var projection = new GatheringIncrementalProjection(context); var option = new GatheringTimeRangeOption(count, GatheringTimeRangeUnit.Hour);
        var actual = projection.Update(host, now, option); var cache = ReferenceCache(context);
        cache.Rebuild(rows.Select(x => new ReferenceSource(x)), null, actual.TimeRange.Start, actual.TimeRange.End, count, GatheringTimeRangeUnit.Hour);
        AssertReference(actual, cache);
        now = now.AddHours(2); var range = GatheringTimeBuckets.GetRange(option, TimeZoneInfo.ConvertTimeFromUtc(now, context.TimeZone));
        cache.AdvanceTimeRange(range.Start, range.End); AssertReference(projection.Update(host, now, option), cache);
        projection.RebuildCount.Should().Be(1); projection.UpdatedRows.Should().Be(0);
    }

    [Test]
    public async Task ChartModesAndSelection_DoNotChangeCacheIdentityOrTotals()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var host = Host(Store(directory)); await host.LoadAsync(Start.UtcDateTime);
        var fixture = new CharacterCaptureFixtures(); fixture.Join(); fixture.Harvest(); await host.ApplyAsync(fixture.Snapshot());
        var projection = new GatheringIncrementalProjection(Context()); var original = projection.Update(host, Start.UtcDateTime);
        var selected = projection.Update(host, Start.UtcDateTime, chartValue: GatheringChartValueType.ResourceSilverValue,
            selectedChartTypes: new HashSet<GatheringResourceType> { GatheringResourceType.Wood });
        selected.Series.Should().ContainSingle().Which.Values.Sum().Should().Be(original.TotalValue);
        selected.TotalResources.Should().Be(original.TotalResources); projection.RebuildCount.Should().Be(1); projection.UpdatedRows.Should().Be(0);
    }

    [Test]
    public async Task ThreeThousandRows_UpdatesOnlyOneCacheSourceForOneGroupedHarvest()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var rows = Enumerable.Range(0, 3000)
            .Select(i => Row(Start.AddMinutes(-i % 1000).UtcTicks)).ToArray();
        await Store(directory).CommitAsync(rows, State(rows) with { NeedsReplayBaseline = false }, Guid.Empty);
        var host = Host(Store(directory)); await host.LoadAsync(Start.UtcDateTime); var projection = new GatheringIncrementalProjection(Context());
        var fixture = new CharacterCaptureFixtures(); fixture.Join(); fixture.Harvest(); await host.ApplyAsync(fixture.Snapshot());
        projection.Update(host, Start.UtcDateTime); fixture.Harvest(); await host.ApplyAsync(fixture.Snapshot());
        var next = projection.Update(host, Start.UtcDateTime);
        next.TotalResources.Should().Be(3000 * 6 + 12); projection.RebuildCount.Should().Be(1); projection.UpdatedRows.Should().Be(1);
        next.Should().BeEquivalentTo(Pure(host, Context(), Start.UtcDateTime), options => options.WithStrictOrdering());
    }
}

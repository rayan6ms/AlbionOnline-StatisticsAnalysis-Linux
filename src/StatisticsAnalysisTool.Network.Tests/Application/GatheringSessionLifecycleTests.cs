using System.Globalization;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Gathering;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Tracking;
using StatisticsAnalysisTool.Network;
using static StatisticsAnalysisTool.Network.Tests.Application.CharacterCaptureFixtures;
using static StatisticsAnalysisTool.Network.Tests.Application.GatheringStorageFixtures;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class GatheringSessionLifecycleTests
{
    internal static GatheringItemCatalog Items(string category = "wood") => new(new([
        new ItemCatalogEntry(50, "WOOD", new Dictionary<string, string>(), 4, 0, "", "wood", "")
            { GatheringMetadata = new(category, "7"), ItemType = ItemCatalogType.Simple },
        new ItemCatalogEntry(51, "FISH", new Dictionary<string, string>(), 4, 0, "", "", "")
            { GatheringMetadata = new("", "11"), ItemType = ItemCatalogType.Simple }]), CultureInfo.InvariantCulture);
    internal static GatheringProjectionContext Context(Func<string, string?>? category = null) => new(TimeZoneInfo.Utc,
        CultureInfo.GetCultureInfo("en-US"), category ?? (_ => "wood"), (index, _, instance) => $"{index} {instance}",
        _ => GatheringClusterType.Black, "All", "No data", "Other");
    internal static GatheringPriceBaseline Baseline(DateTimeOffset? capture = null) => new(AlbionServerLocation.Europe,
        capture ?? Start, [new("WOOD", TrackingItemQuality.Unknown, 123_456, Start.AddYears(-1))]);
    private sealed class CatalogState { internal GatheringItemCatalog? Catalog = Items(); }
    private static GatheringSessionLifecycle Lifecycle(IGatheringSessionRecordStore store, CatalogState? metadata = null,
        GatheringMapSaveGate? mapGate = null)
    {
        metadata ??= new(); return new(store, () => metadata.Catalog, _ => null, Context(), mapGate);
    }
    private static async Task<GatheringReplayStorageState> StateOf(DashboardStorageFixtures.DirectoryScope directory)
        => (await Store(directory).LoadAsync()).State!;

    [Test]
    public async Task CatalogReadiness_DoesNotOpenStorageOrConsumeRetainedEventsUntilReady()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var store = new ControlledStore(Store(directory));
        var metadata = new CatalogState { Catalog = null }; var life = Lifecycle(store, metadata);
        (await life.StartAsync(Start.UtcDateTime, Baseline())).Status.Should().Be(GatheringLifecycleStatus.WaitingForCatalog);
        store.Writes.Should().Be(0); var fixture = new CharacterCaptureFixtures(); fixture.Join(); fixture.Harvest();
        (await life.ApplyAsync(fixture.Snapshot(), Start.UtcDateTime)).Host.Rows.Should().BeEmpty();
        metadata.Catalog = Items(); await life.StartAsync(Start.UtcDateTime, Baseline());
        var result = await life.ApplyAsync(fixture.Snapshot(), Start.UtcDateTime);
        result.Status.Should().Be(GatheringLifecycleStatus.Ready); result.Host.Rows.Should().ContainSingle();
        result.Statistics!.TotalValue.Should().Be(72); // six units, integer unit value 12
    }

    [Test]
    public async Task BaselineReadiness_RequiresAnExplicitServerScopedPreCaptureImage()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var life = Lifecycle(Store(directory));
        (await life.StartAsync(Start.UtcDateTime)).Status.Should().Be(GatheringLifecycleStatus.WaitingForPriceBaseline);
        var fixture = new CharacterCaptureFixtures(); fixture.Join(); fixture.Harvest();
        await life.ApplyAsync(fixture.Snapshot(), Start.UtcDateTime);
        (await StateOf(directory)).Replay.CaptureStartedAt.Should().BeNull();
        await life.StartAsync(Start.UtcDateTime, Baseline()); await life.ApplyAsync(fixture.Snapshot(), Start.UtcDateTime);
        life.Current.Host.Rows.Single().EstimatedMarketValueInternal.Should().Be(123_456);
        (await StateOf(directory)).Prices.BaselineCaptureStartedAt.Should().Be(Start);
    }

    [Test]
    public async Task WrongCaptureBaseline_CannotConsumeOrBorrowTheSeedForAnEarlierCapture()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var life = Lifecycle(Store(directory));
        await life.StartAsync(Start.UtcDateTime, Baseline(Start.AddHours(1)));
        var fixture = new CharacterCaptureFixtures(); fixture.Join(); fixture.Harvest();
        var result = await life.ApplyAsync(fixture.Snapshot(), Start.UtcDateTime);
        result.Status.Should().Be(GatheringLifecycleStatus.WaitingForPriceBaseline); result.Host.Rows.Should().BeEmpty();
        (await StateOf(directory)).Replay.CaptureStartedAt.Should().BeNull();
    }

    [Test]
    public async Task WrongServerBaseline_IsRejectedWithoutReplacingOwnedPrices()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var life = Lifecycle(Store(directory));
        await life.StartAsync(Start.UtcDateTime);
        await ((Func<Task>)(() => life.StartAsync(Start.UtcDateTime, Baseline() with { Server = AlbionServerLocation.Asia })))
            .Should().ThrowAsync<InvalidOperationException>();
        (await StateOf(directory)).Prices.Values.Should().BeEmpty();
    }

    [Test]
    public async Task MetadataLoss_PreservesCursorsAndReplaysTheSameSnapshotAfterRecovery()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var metadata = new CatalogState();
        var life = Lifecycle(Store(directory), metadata); await life.StartAsync(Start.UtcDateTime, Baseline());
        var fixture = new CharacterCaptureFixtures(); fixture.Join(); fixture.Harvest(); await life.ApplyAsync(fixture.Snapshot(), Start.UtcDateTime);
        var previous = await StateOf(directory); metadata.Catalog = null; fixture.Harvest();
        (await life.ApplyAsync(fixture.Snapshot(), Start.UtcDateTime)).Status.Should().Be(GatheringLifecycleStatus.WaitingForCatalog);
        (await StateOf(directory)).Revision.Should().Be(previous.Revision);
        metadata.Catalog = Items(); var restored = await life.ApplyAsync(fixture.Snapshot(), Start.UtcDateTime);
        restored.Host.Rows.Single().MiningProcesses.Should().Be(2); restored.Statistics!.TotalResources.Should().Be(12);
    }

    [Test]
    public async Task Cadence_CapturesTheExactTwentiethCallInsideALargerCommittedBatch()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var life = Lifecycle(Store(directory));
        await life.StartAsync(Start.UtcDateTime, Baseline()); var fixture = new CharacterCaptureFixtures(); fixture.Join();
        for (var i = 0; i < 21; i++) fixture.Harvest();
        await life.ApplyAsync(fixture.Snapshot(), Start.UtcDateTime); var state = await StateOf(directory);
        state.PendingSaveCalls.Should().Be(1); state.CompletedMutationCalls.Should().Be(21);
        state.LastSaveImage!.Reason.Should().Be(GatheringSaveReason.Cadence); state.LastSaveImage.CompletedCalls.Should().Be(20);
        GatheringSessionRecordCodec.Deserialize(state.LastSaveImage.RowsJson).Single().MiningProcesses.Should().Be(20);
        life.Current.Host.Rows.Single().MiningProcesses.Should().Be(21);
        var revision = state.Revision; await life.ApplyAsync(fixture.Snapshot(), Start.UtcDateTime);
        (await StateOf(directory)).Revision.Should().Be(revision);
    }

    [Test]
    public async Task CadenceFailure_RetriesTheSameSaveImageAndCursorsAsOneTransaction()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var store = new ControlledStore(Store(directory)); var life = Lifecycle(store);
        await life.StartAsync(Start.UtcDateTime, Baseline()); var fixture = new CharacterCaptureFixtures(); fixture.Join();
        for (var i = 0; i < 9; i++) fixture.Harvest(); await life.ApplyAsync(fixture.Snapshot(), Start.UtcDateTime);
        fixture.Harvest(); store.Fail = true; await life.ApplyAsync(fixture.Snapshot(), Start.UtcDateTime);
        life.Current.Host.Rows.Single().MiningProcesses.Should().Be(9); (await StateOf(directory)).LastSaveImage.Should().BeNull();
        store.Fail = false; await life.ApplyAsync(fixture.Snapshot(), Start.UtcDateTime);
        var state = await StateOf(directory); state.PendingSaveCalls.Should().Be(0); state.LastSaveImage!.CompletedCalls.Should().Be(10);
        life.Current.Statistics!.TotalResources.Should().Be(60);
    }

    [TestCase(GatheringSaveReason.Manual)]
    [TestCase(GatheringSaveReason.MapCallback)]
    [TestCase(GatheringSaveReason.Shutdown)]
    public async Task ExplicitSave_FiltersOnlyTheSaveImageAndLeavesLiveRowsAndCadenceCounter(GatheringSaveReason reason)
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var old = new[] { Row(Start.AddYears(-3).UtcTicks) };
        await Store(directory).CommitAsync(old, GatheringStorageFixtures.State(old) with { NeedsReplayBaseline = false }, Guid.Empty);
        var life = Lifecycle(Store(directory)); await life.StartAsync(Start.UtcDateTime, Baseline());
        var fixture = new CharacterCaptureFixtures(); fixture.Join(); fixture.Harvest(at: Start); await life.ApplyAsync(fixture.Snapshot(), Start.UtcDateTime);
        var saved = reason switch
        {
            GatheringSaveReason.MapCallback => await life.MapChangedAsync(Start.AddDays(1).UtcDateTime),
            GatheringSaveReason.Shutdown => await life.StopAsync(Start.AddDays(1).UtcDateTime),
            _ => await life.SaveAsync(Start.AddDays(1).UtcDateTime)
        };
        saved.Should().BeTrue(); life.Current.Host.Rows.Should().HaveCount(2);
        var state = await StateOf(directory); state.PendingSaveCalls.Should().Be(1); state.LastSaveImage!.Reason.Should().Be(reason);
        GatheringSessionRecordCodec.Deserialize(state.LastSaveImage.RowsJson).Should().ContainSingle();
    }

    [Test]
    public async Task MapAutosave_ReservesFirstThenExactFifteenMinuteBoundaryAndHonorsMainCharacterGate()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var life = Lifecycle(Store(directory));
        await life.StartAsync(Start.UtcDateTime, Baseline());
        (await life.MapChangedAsync(Start.UtcDateTime, false)).Should().BeFalse();
        (await life.MapChangedAsync(Start.UtcDateTime)).Should().BeTrue();
        (await life.MapChangedAsync(Start.AddMinutes(15).AddTicks(-1).UtcDateTime)).Should().BeFalse();
        (await life.MapChangedAsync(Start.AddMinutes(15).UtcDateTime)).Should().BeTrue();
        (await life.MapChangedAsync(Start.UtcDateTime)).Should().BeFalse();
    }

    [Test]
    public async Task MapSaveFailure_KeepsTheReservedRateWindowButManualRetryCanSave()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var store = new ControlledStore(Store(directory)); var life = Lifecycle(store);
        await life.StartAsync(Start.UtcDateTime, Baseline()); store.Fail = true;
        (await life.MapChangedAsync(Start.UtcDateTime)).Should().BeFalse(); store.Fail = false;
        (await life.MapChangedAsync(Start.AddMinutes(1).UtcDateTime)).Should().BeFalse();
        (await life.SaveAsync(Start.AddMinutes(1).UtcDateTime)).Should().BeTrue();
    }

    [Test]
    public async Task Stop_DrainsAnInFlightApplySavesItsPricesAndRejectsLaterIngestion()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var store = new ControlledStore(Store(directory)); var life = Lifecycle(store);
        await life.StartAsync(Start.UtcDateTime, Baseline()); var fixture = new CharacterCaptureFixtures(); fixture.Join(); fixture.Harvest();
        store.Block = true; var apply = life.ApplyAsync(fixture.Snapshot(), Start.UtcDateTime);
        await store.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10)); var stop = life.StopAsync(Start.UtcDateTime);
        stop.IsCompleted.Should().BeFalse(); life.Current.Host.Rows.Should().BeEmpty();
        store.Release.TrySetResult(); await apply; (await stop).Should().BeTrue();
        life.Current.Status.Should().Be(GatheringLifecycleStatus.Stopped); fixture.Harvest(); await life.ApplyAsync(fixture.Snapshot(), Start.UtcDateTime);
        life.Current.Host.Rows.Single().MiningProcesses.Should().Be(1);
        (await StateOf(directory)).LastSaveImage!.Reason.Should().Be(GatheringSaveReason.Shutdown);
    }

    [Test]
    public async Task StopFailure_StaysQuiescedAndRetriesWithoutLosingCommittedRows()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var store = new ControlledStore(Store(directory)); var life = Lifecycle(store);
        await life.StartAsync(Start.UtcDateTime, Baseline()); var fixture = new CharacterCaptureFixtures(); fixture.Join(); fixture.Harvest();
        await life.ApplyAsync(fixture.Snapshot(), Start.UtcDateTime); store.Fail = true;
        (await life.StopAsync(Start.UtcDateTime)).Should().BeFalse(); life.Current.Status.Should().Be(GatheringLifecycleStatus.Stopping);
        fixture.Harvest(); await life.ApplyAsync(fixture.Snapshot(), Start.UtcDateTime); life.Current.Host.Rows.Single().MiningProcesses.Should().Be(1);
        store.Fail = false; (await life.StopAsync(Start.UtcDateTime)).Should().BeTrue();
        (await life.StopAsync(Start.UtcDateTime)).Should().BeTrue();
    }

    [Test]
    public async Task Restart_KeepsAuthoritativePricesAndPrivateIdsButStartsANewProcessCadence()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var life = Lifecycle(Store(directory));
        await life.StartAsync(Start.UtcDateTime, Baseline()); var fixture = new CharacterCaptureFixtures(); fixture.Join();
        for (var i = 0; i < 9; i++) fixture.Harvest(); await life.ApplyAsync(fixture.Snapshot(), Start.UtcDateTime);
        var old = await StateOf(directory); var restarted = Lifecycle(Store(directory)); await restarted.StartAsync(Start.UtcDateTime);
        (await StateOf(directory)).PendingSaveCalls.Should().Be(0); (await StateOf(directory)).RowProofs.Single().RowId.Should().Be(old.RowProofs.Single().RowId);
        fixture.Harvest(objectId: 21); var result = await restarted.ApplyAsync(fixture.Snapshot(), Start.UtcDateTime);
        result.Host.Rows.Should().HaveCount(2).And.OnlyContain(x => x.EstimatedMarketValueInternal == 123_456);
        (await StateOf(directory)).PendingSaveCalls.Should().Be(1); (await StateOf(directory)).LastSaveImage.Should().BeNull();
    }

    [Test]
    public async Task ReturnedSnapshots_CannotMutatePublishedHistoryOrIncrementalStatistics()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var life = Lifecycle(Store(directory));
        await life.StartAsync(Start.UtcDateTime, Baseline()); var fixture = new CharacterCaptureFixtures(); fixture.Join(); fixture.Harvest();
        var result = await life.ApplyAsync(fixture.Snapshot(), Start.UtcDateTime);
        ((GatheringSessionRow[])result.Host.Rows)[0] = Row() with { GainedStandardAmount = 99 };
        ((double[])result.Statistics!.Series[0].Values)[^1] = 99;
        ((GatheringSessionRow[])result.Statistics.Overview.RecentGatherings)[0] = Row() with { GainedStandardAmount = 99 };
        life.Current.Host.Rows.Single().GainedStandardAmount.Should().Be(3);
        life.Current.Statistics!.Series[0].Values.Sum().Should().Be(6);
    }

    [Test]
    public async Task InvalidClock_IsRejectedBeforeAnyCandidateMutation()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var life = Lifecycle(Store(directory));
        await life.StartAsync(Start.UtcDateTime, Baseline()); var fixture = new CharacterCaptureFixtures(); fixture.Join(); fixture.Harvest();
        await ((Func<Task>)(() => life.ApplyAsync(fixture.Snapshot(), DateTime.SpecifyKind(Start.DateTime, DateTimeKind.Unspecified))))
            .Should().ThrowAsync<ArgumentException>(); (await StateOf(directory)).Replay.CaptureStartedAt.Should().BeNull();
    }

    [Test]
    public async Task CatalogRefresh_RebuildsCategoriesAndReturnsToReadyAfterTemporaryLoss()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var metadata = new CatalogState();
        var life = Lifecycle(Store(directory), metadata); await life.StartAsync(Start.UtcDateTime, Baseline());
        var fixture = new CharacterCaptureFixtures(); fixture.Join(); fixture.Harvest(); await life.ApplyAsync(fixture.Snapshot(), Start.UtcDateTime);
        metadata.Catalog = null; (await life.RefreshAsync(Start.UtcDateTime)).Status.Should().Be(GatheringLifecycleStatus.WaitingForCatalog);
        metadata.Catalog = Items("ore"); var refreshed = await life.RefreshAsync(Start.UtcDateTime);
        refreshed.Status.Should().Be(GatheringLifecycleStatus.Ready);
        refreshed.Statistics!.Categories.Single(x => x.ResourceType == GatheringResourceType.Ore).TotalValue.Should().Be(72);
    }

    [Test]
    public async Task CommandFailure_PublishesFaultThenACommittedRetryRestoresReady()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var store = new ControlledStore(Store(directory)); var life = Lifecycle(store);
        await life.StartAsync(Start.UtcDateTime, Baseline()); var fixture = new CharacterCaptureFixtures(); fixture.Join(); fixture.Harvest();
        await life.ApplyAsync(fixture.Snapshot(), Start.UtcDateTime); store.Fail = true;
        (await life.ResetAsync(Start.UtcDateTime)).Should().BeFalse(); life.Current.Status.Should().Be(GatheringLifecycleStatus.Faulted);
        life.Current.Statistics!.TotalResources.Should().Be(6); store.Fail = false;
        (await life.ResetAsync(Start.UtcDateTime)).Should().BeTrue(); life.Current.Status.Should().Be(GatheringLifecycleStatus.Ready);
        life.Current.Statistics!.TotalResources.Should().Be(0);
    }

    [Test]
    public async Task ProjectionFailure_PublishesDurableHostWithoutStaleStatisticsAndRefreshRetries()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var fail = false;
        var context = Context() with { MapName = (_, _, _) => fail ? throw new InvalidOperationException("fixture map") : "Map" };
        var life = new GatheringSessionLifecycle(Store(directory), () => Items(), _ => null, context);
        await life.StartAsync(Start.UtcDateTime, Baseline()); var fixture = new CharacterCaptureFixtures(); fixture.Join(); fixture.Harvest();
        await life.ApplyAsync(fixture.Snapshot(), Start.UtcDateTime); fail = true; fixture.Harvest();
        var fault = await life.ApplyAsync(fixture.Snapshot(), Start.UtcDateTime);
        fault.Host.Rows.Single().MiningProcesses.Should().Be(2); fault.Status.Should().Be(GatheringLifecycleStatus.Faulted);
        fault.Statistics.Should().BeNull(); fault.Error.Should().Be("fixture map");
        fail = false; var retry = await life.RefreshAsync(Start.UtcDateTime);
        retry.Status.Should().Be(GatheringLifecycleStatus.Ready); retry.Statistics!.TotalResources.Should().Be(12); retry.Error.Should().BeNull();
    }

    [Test]
    public async Task CanceledShutdown_RemainsVisiblyQuiescedAndCanRetry()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var store = new ControlledStore(Store(directory)); var life = Lifecycle(store);
        await life.StartAsync(Start.UtcDateTime, Baseline()); using var canceled = new CancellationTokenSource(); store.Block = true;
        var stop = life.StopAsync(Start.UtcDateTime, canceled.Token); await store.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        life.Current.Status.Should().Be(GatheringLifecycleStatus.Stopping); canceled.Cancel();
        await ((Func<Task>)(() => stop)).Should().ThrowAsync<OperationCanceledException>();
        var fixture = new CharacterCaptureFixtures(); fixture.Join(); fixture.Harvest(); await life.ApplyAsync(fixture.Snapshot(), Start.UtcDateTime);
        life.Current.Host.Rows.Should().BeEmpty(); (await life.StopAsync(Start.UtcDateTime)).Should().BeTrue();
    }

    [Test]
    public async Task FailedBaselineSeed_DoesNotAdvancePricesAndCanRetryBeforeIngestion()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var store = new ControlledStore(Store(directory)); var life = Lifecycle(store);
        await life.StartAsync(Start.UtcDateTime); store.Fail = true;
        (await life.StartAsync(Start.UtcDateTime, Baseline())).Status.Should().Be(GatheringLifecycleStatus.Faulted);
        (await StateOf(directory)).Prices.BaselineCaptureStartedAt.Should().BeNull(); store.Fail = false;
        (await life.StartAsync(Start.UtcDateTime, Baseline())).Status.Should().Be(GatheringLifecycleStatus.Ready);
    }

    [Test]
    public async Task FutureBaselineObservation_IsRejectedWithoutBorrowingItsPrice()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var life = Lifecycle(Store(directory));
        var invalid = Baseline() with { Values = [new("WOOD", TrackingItemQuality.Unknown, 900_000, Start.AddTicks(1))] };
        (await life.StartAsync(Start.UtcDateTime, invalid)).Status.Should().Be(GatheringLifecycleStatus.Faulted);
        (await StateOf(directory)).Prices.Values.Should().BeEmpty();
        (await life.StartAsync(Start.UtcDateTime, Baseline())).Status.Should().Be(GatheringLifecycleStatus.Ready);
    }

    [Test]
    public async Task BaselineCannotReplaceConsumedEventTimePricesOrPrivateCursors()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var host = Host(Store(directory)); await host.LoadAsync(Start.UtcDateTime);
        await host.SeedPricesAsync(Baseline()); var fixture = new CharacterCaptureFixtures(); fixture.Join(); fixture.Harvest();
        await host.ApplyAsync(fixture.Snapshot()); var before = await StateOf(directory);
        await ((Func<Task>)(() => host.SeedPricesAsync(Baseline() with { Values = [] }))).Should().ThrowAsync<InvalidOperationException>();
        (await StateOf(directory)).Should().BeEquivalentTo(before);
    }

    private static void CompleteFish(CharacterCaptureFixtures fixture, params int[] items)
    {
        fixture.Cast(); fixture.Accumulator.Add(new RequestPacket((short) OperationCodes.FishingCatch, new() { [0] = 900L }), fixture.Next());
        foreach (var item in items)
        {
            fixture.Accumulator.Add(new EventPacket((short) EventCodes.NewSimpleItem, new() { [0] = 600L, [1] = item }), fixture.Next());
            fixture.Accumulator.Add(new EventPacket((short) EventCodes.RewardGranted, new() { [1] = item, [3] = 2 }), fixture.Next());
        }
        fixture.Accumulator.Add(new RequestPacket((short) OperationCodes.FishingFinish, new() { [1] = true }), fixture.Next());
        fixture.Accumulator.Add(new RequestPacket((short) OperationCodes.FishingCancel, []), fixture.Next());
    }

    [Test]
    public async Task TenEmptyFishFinishes_SaveOnceWhileAPartialBatchSkipsTheCounter()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var life = Lifecycle(Store(directory));
        await life.StartAsync(Start.UtcDateTime, Baseline()); var fixture = new CharacterCaptureFixtures(); fixture.Join();
        for (var i = 0; i < 10; i++) CompleteFish(fixture);
        await life.ApplyAsync(fixture.Snapshot(), Start.UtcDateTime, gatheringActive: false);
        var before = await StateOf(directory); before.LastSaveImage!.CompletedCalls.Should().Be(10); before.PendingSaveCalls.Should().Be(0);
        CompleteFish(fixture, 51, 52); await life.ApplyAsync(fixture.Snapshot(), Start.UtcDateTime, gatheringActive: false);
        var partial = await StateOf(directory); partial.CompletedMutationCalls.Should().Be(10); partial.LastSaveImage.Should().Be(before.LastSaveImage);
        life.Current.Host.Rows.Should().ContainSingle().Which.UniqueItemName.Should().Be("FISH");
    }

    [Test]
    public async Task CadenceImage_KeepsExpiredLiveRowsWhileManualImageFiltersThem()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var old = new[] { Row(Start.AddYears(-3).UtcTicks) };
        await Store(directory).CommitAsync(old, GatheringStorageFixtures.State(old) with { NeedsReplayBaseline = false }, Guid.Empty);
        var life = Lifecycle(Store(directory)); await life.StartAsync(Start.UtcDateTime, Baseline());
        var fixture = new CharacterCaptureFixtures(); fixture.Join(); fixture.Harvest(at: Start); await life.ApplyAsync(fixture.Snapshot(), Start.UtcDateTime);
        for (var i = 0; i < 9; i++) fixture.Harvest(at: Start.AddDays(1));
        await life.ApplyAsync(fixture.Snapshot(), Start.AddDays(1).UtcDateTime);
        GatheringSessionRecordCodec.Deserialize((await StateOf(directory)).LastSaveImage!.RowsJson).Should().HaveCount(2);
        await life.SaveAsync(Start.AddDays(1).UtcDateTime);
        GatheringSessionRecordCodec.Deserialize((await StateOf(directory)).LastSaveImage!.RowsJson).Should().ContainSingle();
        life.Current.Host.Rows.Should().HaveCount(2);
    }

    [TestCase("pending-negative")]
    [TestCase("pending-ten")]
    [TestCase("pending-exceeds-calls")]
    [TestCase("reason")]
    [TestCase("clock")]
    [TestCase("future-calls")]
    [TestCase("rows")]
    [TestCase("baseline")]
    public async Task MalformedPrivateSaveMetadata_IsRejectedWithoutReplacingCommittedState(string corruption)
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var store = Store(directory); var life = Lifecycle(store);
        await life.StartAsync(Start.UtcDateTime, Baseline()); await life.SaveAsync(Start.UtcDateTime); var before = await StateOf(directory);
        var candidate = corruption switch
        {
            "pending-negative" => before with { PendingSaveCalls = -1 },
            "pending-ten" => before with { PendingSaveCalls = 10 },
            "pending-exceeds-calls" => before with { PendingSaveCalls = 1 },
            "reason" => before with { LastSaveImage = before.LastSaveImage! with { Reason = (GatheringSaveReason)99 } },
            "clock" => before with { LastSaveImage = before.LastSaveImage! with { SavedAtUtc = Start.DateTime } },
            "future-calls" => before with { LastSaveImage = before.LastSaveImage! with { CompletedCalls = 1 } },
            "baseline" => before with { Prices = before.Prices with { Values = [new("WOOD", TrackingItemQuality.Unknown, 120_000, Start.AddDays(1))] } },
            _ => before with { LastSaveImage = before.LastSaveImage! with { RowsJson = "[" } }
        };
        (await store.CommitAsync([], candidate with { Revision = Guid.NewGuid() }, before.Revision)).Succeeded.Should().BeFalse();
        (await StateOf(directory)).Should().BeEquivalentTo(before);
    }

    internal sealed class ControlledStore(IGatheringSessionRecordStore inner) : IGatheringSessionRecordStore
    {
        internal bool Fail, Block;
        internal int Writes;
        internal TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public AlbionServerLocation Server => inner.Server;
        public Task<GatheringStoreLoadResult> LoadAsync(CancellationToken cancellationToken = default) => inner.LoadAsync(cancellationToken);
        public async Task<GatheringStoreWriteResult> CommitAsync(IReadOnlyList<GatheringSessionRow> rows, GatheringReplayStorageState state,
            Guid expectedRevision, CancellationToken cancellationToken = default)
        {
            Writes++; if (Block) { Block = false; Entered.TrySetResult(); await Release.Task.WaitAsync(cancellationToken); }
            return Fail ? new(false, "fixture failure") : await inner.CommitAsync(rows, state, expectedRevision, cancellationToken);
        }
    }
}

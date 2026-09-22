using System.Globalization;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.ApplicationCore.Items;
using StatisticsAnalysisTool.Network.Tracking;
using static StatisticsAnalysisTool.Network.Tests.Application.GlobalSaveContractTests;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class GlobalSaveLifecycleTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Test]
    public async Task GlobalSaveKeepsDashboardVersionsAndGatheringGateIndependentDuringIngestion()
    {
        using var fixture = new Fixture(); await fixture.Start(); await fixture.Ingest();
        fixture.DashboardStore.Control.Block = fixture.GatheringStore.Control.Block = true;
        var save = fixture.Coordinator.SaveAsync(Now);
        await Task.WhenAll(fixture.DashboardStore.Control.Entered.Task, fixture.GatheringStore.Control.Entered.Task).WaitAsync(Timeout);
        var gathering = Task.CompletedTask;
        try
        {
            await fixture.Dashboard.ApplyAsync(DashboardStorageFixtures.Snapshot(DashboardStorageFixtures.Join(1),
                DashboardStorageFixtures.Value(2), DashboardStorageFixtures.Value(3)), Now).WaitAsync(Timeout);
            await fixture.Dashboard.RefreshAsync(Now.AddSeconds(1));
            fixture.Dashboard.Current.Statistics!.Summaries[0].Metric.Value.Should().Be(20);
            fixture.Capture.Harvest(); gathering = fixture.Gathering.ApplyAsync(fixture.Capture.Snapshot(), Now);
            gathering.IsCompleted.Should().BeFalse(); fixture.Gathering.Current.Host.Rows.Single().MiningProcesses.Should().Be(1);
            (await fixture.Coordinator.SaveAsync(Now)).Should().Be(GlobalSaveOutcome.Suppressed);
        }
        finally { fixture.Release(); }
        await Task.WhenAll(save, gathering).WaitAsync(Timeout); fixture.Notifications.Should().Be(1);
        fixture.Dashboard.Current.Host.DirtySessionIds.Should().ContainSingle();
        (await fixture.DashboardStore.LoadAsync()).Files.Single().Entries.Should().ContainSingle();
        var gathered = await fixture.GatheringStore.LoadAsync(); gathered.Rows.Single().MiningProcesses.Should().Be(2);
        gathered.State!.PendingSaveCalls.Should().Be(2);
        GatheringSessionRecordCodec.Deserialize(gathered.State.LastSaveImage!.RowsJson).Single().MiningProcesses.Should().Be(1);
        (await fixture.Coordinator.SaveAsync(Now)).Should().Be(GlobalSaveOutcome.Completed);
        (await fixture.ReadPrices()).Single().EstimatedMarketValueDtos!.Single().MarketValueInternal.Should().Be(1_234_567);
        fixture.Dashboard.Current.Host.DirtySessionIds.Should().BeEmpty();
        (await fixture.DashboardStore.LoadAsync()).Files.Single().Entries.Should().HaveCount(2);
        gathered = await fixture.GatheringStore.LoadAsync(); gathered.State!.PendingSaveCalls.Should().Be(2);
        GatheringSessionRecordCodec.Deserialize(gathered.State.LastSaveImage!.RowsJson).Single().MiningProcesses.Should().Be(2);
    }

    [TestCase(false)] [TestCase(true)]
    public async Task ResetAndDeletionWaitForTheirOwnFeatureSaveWithoutBecomingAGlobalTransaction(bool delete)
    {
        using var fixture = new Fixture(); await fixture.Start(); await fixture.Ingest();
        var dashboardId = fixture.Dashboard.Current.Host.ActiveSession!.Id;
        var gatheringId = fixture.Gathering.Current.Host.Rows.Single().SessionId;
        if (delete)
        {
            await fixture.Dashboard.ApplyAsync(DashboardStorageFixtures.Snapshot(DashboardStorageFixtures.Join(1),
                DashboardStorageFixtures.Value(2), DashboardStorageFixtures.Join(3, DashboardStorageFixtures.Bob),
                DashboardStorageFixtures.Value(4, DashboardStorageFixtures.Bob)), Now);
            fixture.Capture.Join("Bob"); fixture.Capture.Harvest(); await fixture.Gathering.ApplyAsync(fixture.Capture.Snapshot(), Now);
        }
        fixture.DashboardStore.Control.Block = fixture.GatheringStore.Control.Block = true;
        var save = fixture.Coordinator.SaveAsync(Now);
        await Task.WhenAll(fixture.DashboardStore.Control.Entered.Task, fixture.GatheringStore.Control.Entered.Task).WaitAsync(Timeout);
        var dashboard = delete ? fixture.Dashboard.DeleteAsync(dashboardId, Now)
            : fixture.Dashboard.ResetAsync(Now);
        var gathering = delete ? fixture.Gathering.DeleteAsync(gatheringId, Now)
            : fixture.Gathering.ResetAsync(Now);
        dashboard.IsCompleted.Should().BeFalse(); gathering.IsCompleted.Should().BeFalse();
        fixture.Release(); await save.WaitAsync(Timeout);
        (await dashboard.WaitAsync(Timeout)).Should().BeTrue(); (await gathering.WaitAsync(Timeout)).Should().BeTrue();
        if (delete)
        {
            fixture.Dashboard.Current.Host.Files.Should().ContainSingle().Which.Session.CharacterName.Should().Be("Bob");
            fixture.Gathering.Current.Host.Rows.Should().ContainSingle().Which.CharacterName.Should().Be("Bob");
            (await fixture.DashboardStore.LoadAsync()).Files.Should().NotContain(x => x.Session.Id == dashboardId);
            (await fixture.GatheringStore.LoadAsync()).Rows.Should().NotContain(x => x.SessionId == gatheringId);
        }
        else
        {
            fixture.Dashboard.Current.Host.ActiveSession!.Id.Should().NotBe(dashboardId);
            fixture.Dashboard.Current.Host.Files.Should().NotContain(x => x.Session.Id == dashboardId);
            (await fixture.GatheringStore.LoadAsync()).Rows.Should().NotContain(x => x.SessionId == gatheringId);
        }
    }

    [TestCase(false)] [TestCase(true)]
    public async Task FailedMapSaveDoesNotRollBackOtherParticipantsOrReleaseTheReservedWindow(bool gatheringFails)
    {
        using var fixture = new Fixture(); await fixture.Start(); await fixture.Ingest();
        (gatheringFails ? fixture.GatheringStore.Control : fixture.DashboardStore.Control).Fail = true;
        await ((Func<Task>)(() => fixture.Coordinator.MapChangedAsync(Now))).Should().ThrowAsync<SessionSaveIncompleteException>();
        fixture.Coordinator.Status.Should().Be(GlobalSaveStatus.Done); fixture.Notifications.Should().Be(0);
        if (gatheringFails) fixture.Dashboard.Current.Host.DirtySessionIds.Should().BeEmpty();
        else
        {
            fixture.Dashboard.Current.Host.DirtySessionIds.Should().ContainSingle();
            (await fixture.GatheringStore.LoadAsync()).State!.LastSaveImage.Should().NotBeNull();
        }
        fixture.DashboardStore.Control.Fail = fixture.GatheringStore.Control.Fail = false;
        (await fixture.Coordinator.MapChangedAsync(Now.AddMinutes(1))).Should().Be(GlobalSaveOutcome.Suppressed);
        (await fixture.Coordinator.SaveAsync(Now.AddMinutes(1))).Should().Be(GlobalSaveOutcome.Completed);
        fixture.Notifications.Should().Be(1); fixture.Dashboard.Current.Host.DirtySessionIds.Should().BeEmpty();
        (await fixture.DashboardStore.LoadAsync()).Files.Single().Entries.Should().ContainSingle();
        (await fixture.GatheringStore.LoadAsync()).Rows.Single().MiningProcesses.Should().Be(1);
    }

    [Test]
    public async Task ShutdownQuiescesBothHostsBeforeDrainingCriticalAndDirectUserDataThenWritesFinalVersions()
    {
        using var fixture = new Fixture(); var release = Gate(); var favoritesEntered = Gate();
        fixture.Coordinator = fixture.Create(Services(favorites: _ => { favoritesEntered.TrySetResult(); return release.Task; },
            notify: () => fixture.Notifications++));
        await fixture.Start(); await fixture.Ingest();
        var save = fixture.Coordinator.SaveAsync(Now); await favoritesEntered.Task.WaitAsync(Timeout);
        await fixture.Dashboard.ApplyAsync(DashboardStorageFixtures.Snapshot(DashboardStorageFixtures.Join(1),
            DashboardStorageFixtures.Value(2), DashboardStorageFixtures.Value(3)), Now);
        fixture.Capture.Harvest(); await fixture.Gathering.ApplyAsync(fixture.Capture.Snapshot(), Now);
        var direct = fixture.Coordinator.SaveUserDataAsync(Now);
        var stop = fixture.Coordinator.StopAsync(Now); stop.IsCompleted.Should().BeFalse();
        fixture.Coordinator.StopAsync(Now).Should().BeSameAs(stop);
        fixture.Dashboard.Current.Status.Should().Be(DashboardLifecycleStatus.Stopping);
        fixture.Gathering.Current.Status.Should().Be(GatheringLifecycleStatus.Stopping);
        fixture.Dashboard.Current.RefreshDueAtUtc.Should().BeNull();
        (await fixture.Coordinator.SaveUserDataAsync(Now)).Should().Be(GlobalSaveOutcome.Suppressed);
        (await fixture.Dashboard.ResetAsync(Now)).Should().BeFalse(); (await fixture.Gathering.ResetAsync(Now)).Should().BeFalse();
        fixture.Capture.Harvest(); await fixture.Gathering.ApplyAsync(fixture.Capture.Snapshot(), Now);
        await fixture.Dashboard.ApplyAsync(DashboardStorageFixtures.Snapshot(DashboardStorageFixtures.Join(1),
            DashboardStorageFixtures.Value(2), DashboardStorageFixtures.Value(3), DashboardStorageFixtures.Value(4)), Now);
        release.SetResult(); await Task.WhenAll(save, direct, stop).WaitAsync(Timeout);
        fixture.Coordinator.Status.Should().Be(GlobalSaveStatus.Stopped); fixture.Notifications.Should().Be(2);
        var dashboard = await fixture.DashboardStore.LoadAsync(); dashboard.Files.Single().Entries.Should().HaveCount(2);
        dashboard.Files.Single().Session.EndedAtUtc.Should().BeNull(); fixture.Dashboard.Current.Host.DirtySessionIds.Should().BeEmpty();
        var gathering = await fixture.GatheringStore.LoadAsync(); gathering.Rows.Single().MiningProcesses.Should().Be(2);
        gathering.State!.RowProofs.Single().IsClosed.Should().BeFalse(); gathering.State!.LastSaveImage!.Reason.Should().Be(GatheringSaveReason.Shutdown);
        (await fixture.Coordinator.StopAsync(Now)).Should().Be(GlobalSaveOutcome.Completed); fixture.Notifications.Should().Be(2);
    }

    [TestCase(false)] [TestCase(true)]
    public async Task FailedFinalParticipantKeepsGlobalShutdownQuiescedAndRetryDoesNotRewriteSuccessfulStop(bool gatheringFails)
    {
        using var fixture = new Fixture(); await fixture.Start(); await fixture.Ingest();
        (gatheringFails ? fixture.GatheringStore.Control : fixture.DashboardStore.Control).Fail = true;
        await ((Func<Task>)(() => fixture.Coordinator.StopAsync(Now))).Should().ThrowAsync<SessionSaveIncompleteException>();
        fixture.Coordinator.Status.Should().Be(GlobalSaveStatus.Stopping); fixture.Notifications.Should().Be(0);
        fixture.Dashboard.Current.Status.Should().Be(gatheringFails ? DashboardLifecycleStatus.Stopped : DashboardLifecycleStatus.Stopping);
        fixture.Gathering.Current.Status.Should().Be(gatheringFails ? GatheringLifecycleStatus.Stopping : GatheringLifecycleStatus.Stopped);
        var successful = gatheringFails ? fixture.DashboardStore.Control : fixture.GatheringStore.Control; var writes = successful.Writes;
        fixture.Capture.Harvest(); await fixture.Gathering.ApplyAsync(fixture.Capture.Snapshot(), Now);
        fixture.DashboardStore.Control.Fail = fixture.GatheringStore.Control.Fail = false;
        (await fixture.Coordinator.StopAsync(Now)).Should().Be(GlobalSaveOutcome.Completed);
        successful.Writes.Should().Be(writes); fixture.Gathering.Current.Host.Rows.Single().MiningProcesses.Should().Be(1);
        fixture.Notifications.Should().Be(1); fixture.Coordinator.Status.Should().Be(GlobalSaveStatus.Stopped);
    }

    [Test]
    public async Task CancelledShutdownRemainsQuiescedAndRetriesBothHosts()
    {
        using var fixture = new Fixture(); await fixture.Start(); await fixture.Ingest(); using var cancellation = new CancellationTokenSource();
        fixture.DashboardStore.Control.Block = fixture.GatheringStore.Control.Block = true;
        var stop = fixture.Coordinator.StopAsync(Now, cancellation.Token);
        await Task.WhenAll(fixture.DashboardStore.Control.Entered.Task, fixture.GatheringStore.Control.Entered.Task).WaitAsync(Timeout);
        cancellation.Cancel(); await ((Func<Task>)(() => stop.WaitAsync(Timeout))).Should().ThrowAsync<OperationCanceledException>();
        fixture.Coordinator.Status.Should().Be(GlobalSaveStatus.Stopping); fixture.Notifications.Should().Be(0);
        fixture.Dashboard.Current.Status.Should().Be(DashboardLifecycleStatus.Stopping); fixture.Gathering.Current.Status.Should().Be(GatheringLifecycleStatus.Stopping);
        (await fixture.Coordinator.SaveAsync(Now)).Should().Be(GlobalSaveOutcome.Suppressed);
        (await fixture.Coordinator.StopAsync(Now)).Should().Be(GlobalSaveOutcome.Completed);
    }

    [Test]
    public async Task ShutdownDrainsInFlightGatheringIngestionWhileDashboardIsAlreadyQuiesced()
    {
        using var fixture = new Fixture(); await fixture.Start(); await fixture.Ingest();
        fixture.GatheringStore.Control.Block = true; fixture.Capture.Harvest();
        var apply = fixture.Gathering.ApplyAsync(fixture.Capture.Snapshot(), Now);
        await fixture.GatheringStore.Control.Entered.Task.WaitAsync(Timeout);
        var stop = fixture.Coordinator.StopAsync(Now); stop.IsCompleted.Should().BeFalse();
        fixture.Dashboard.Current.Status.Should().Be(DashboardLifecycleStatus.Stopping);
        fixture.Gathering.Current.Host.Rows.Single().MiningProcesses.Should().Be(1);
        fixture.Release(); await Task.WhenAll(apply, stop).WaitAsync(Timeout);
        fixture.Gathering.Current.Status.Should().Be(GatheringLifecycleStatus.Stopped);
        var disk = await fixture.GatheringStore.LoadAsync(); disk.Rows.Single().MiningProcesses.Should().Be(2);
        GatheringSessionRecordCodec.Deserialize(disk.State!.LastSaveImage!.RowsJson).Single().MiningProcesses.Should().Be(2);
    }

    [Test]
    public async Task PriceWriteFailureBlocksSavedNotificationKeepsOtherCommitsAndRetriesWithoutReleasingTheMapWindow()
    {
        using var fixture = new Fixture(); await fixture.Start(); await fixture.Ingest();
        Directory.CreateDirectory(fixture.PricePath + ".tmp");
        await ((Func<Task>)(() => fixture.Coordinator.MapChangedAsync(Now))).Should().ThrowAsync<SessionSaveIncompleteException>();
        fixture.Notifications.Should().Be(0); fixture.Dashboard.Current.Host.DirtySessionIds.Should().BeEmpty();
        (await fixture.GatheringStore.LoadAsync()).State!.LastSaveImage.Should().NotBeNull();
        fixture.Prices.Catalog.Items[0].EstimatedMarketValues.Should().BeSameAs(fixture.Prices.Values[0].EstimatedMarketValues);
        Directory.Delete(fixture.PricePath + ".tmp"); fixture.ObservePrice(9_876_543);
        (await fixture.Coordinator.MapChangedAsync(Now.AddSeconds(1))).Should().Be(GlobalSaveOutcome.Suppressed);
        (await fixture.Coordinator.SaveUserDataAsync(Now)).Should().Be(GlobalSaveOutcome.Completed);
        (await fixture.ReadPrices()).Single().EstimatedMarketValueDtos!.Single().MarketValueInternal.Should().Be(9_876_543);
        fixture.Notifications.Should().Be(0);
    }

    [Test]
    public async Task FailedPriceShutdownRemainsQuiescedAndRetriesFinalFileWithoutEndingSessions()
    {
        using var fixture = new Fixture(); await fixture.Start(); await fixture.Ingest();
        Directory.CreateDirectory(fixture.PricePath + ".tmp");
        await ((Func<Task>)(() => fixture.Coordinator.StopAsync(Now))).Should().ThrowAsync<SessionSaveIncompleteException>();
        fixture.PriceQuiesced.Should().BeTrue(); fixture.Coordinator.Status.Should().Be(GlobalSaveStatus.Stopping);
        fixture.Dashboard.Current.Status.Should().Be(DashboardLifecycleStatus.Stopped); fixture.Gathering.Current.Status.Should().Be(GatheringLifecycleStatus.Stopped);
        fixture.ObservePrice(99); fixture.Prices.Values[0].EstimatedMarketValues![0].MarketValueInternal.Should().Be(1_234_567);
        Directory.Delete(fixture.PricePath + ".tmp"); (await fixture.Coordinator.StopAsync(Now)).Should().Be(GlobalSaveOutcome.Completed);
        (await fixture.ReadPrices()).Single().EstimatedMarketValueDtos!.Single().MarketValueInternal.Should().Be(1_234_567);
        (await fixture.DashboardStore.LoadAsync()).Files.Single().Session.EndedAtUtc.Should().BeNull();
    }

    private sealed class Fixture : IDisposable
    {
        private readonly DashboardStorageFixtures.DirectoryScope _dashboardDirectory = new(), _gatheringDirectory = new(), _priceDirectory = new();
        internal readonly DashboardStore DashboardStore;
        internal readonly GatheringStore GatheringStore;
        internal readonly DashboardSessionLifecycle Dashboard;
        internal readonly GatheringSessionLifecycle Gathering;
        internal readonly CharacterCaptureFixtures Capture = new(encoded: true);
        internal readonly CurrentEstimatedMarketValueHost Prices;
        internal readonly CurrentEstimatedPriceSaveParticipant PriceSave;
        internal readonly string PricePath;
        internal bool PriceQuiesced;
        private readonly StagedFileLoadLocks _priceLocks = new();
        internal GlobalSaveCoordinator Coordinator;
        internal int Notifications;
        internal Fixture()
        {
            DashboardStore = new(new DashboardSessionRecordStore(_dashboardDirectory.Path, AlbionServerLocation.Europe));
            GatheringStore = new(new GatheringSessionRecordStore(_gatheringDirectory.Path, AlbionServerLocation.Europe));
            Dashboard = new(new(DashboardStore, _ => new(0, 0, 4)), new(TimeZoneInfo.Utc, CultureInfo.InvariantCulture)
            { LootItem = _ => null, Translate = x => x, AreaName = x => x, TranslateValue = (x, _) => x });
            Gathering = new(GatheringStore, () => GatheringSessionLifecycleTests.Items(), _ => null, GatheringSessionLifecycleTests.Context());
            var paths = new IsolatedServerUserDataPaths(_priceDirectory.Path); var scope = paths.ForServer(AlbionServerLocation.Europe);
            Prices = CurrentEstimatedPriceContractTests.Host(scope, "A"); PricePath = Path.Combine(scope.Directory, "prices.json");
            PriceSave = new(paths, Prices, () => true, () => "prices.json", _priceLocks, (_, _, _) => { }, () => { });
            Coordinator = Create(Services(notify: () => Notifications++));
        }
        internal GlobalSaveCoordinator Create(GlobalSaveServices services)
        {
            // The nine remaining features are explicit fixture callbacks, not ported production participants.
            var participants = Participants(); participants[TrackingSaveFeature.Dashboard] = SessionGlobalSaveParticipants.Dashboard(Dashboard);
            participants[TrackingSaveFeature.Gathering] = SessionGlobalSaveParticipants.Gathering(Gathering);
            participants[TrackingSaveFeature.EstimatedMarketValue] = PriceSave.GlobalParticipant(_ => { PriceQuiesced = true; return Task.CompletedTask; });
            return new(participants, services);
        }
        internal async Task Start()
        {
            await Dashboard.StartAsync(Now); await Gathering.StartAsync(Now, GatheringSessionLifecycleTests.Baseline());
        }
        internal async Task Ingest()
        {
            await Dashboard.ApplyAsync(DashboardStorageFixtures.Snapshot(DashboardStorageFixtures.Join(1), DashboardStorageFixtures.Value(2)), Now);
            Capture.Join(); Capture.Harvest(); await Gathering.ApplyAsync(Capture.Snapshot(), Now);
            ObservePrice(1_234_567);
        }
        internal void ObservePrice(long value) { if (!PriceQuiesced) Prices.Observe(1, value, () => Now); }
        internal Task<List<CurrentEstimatedMarketValueDto>> ReadPrices() => CurrentEstimatedPriceContractTests.Read(PricePath, _priceLocks);
        internal void Release() { DashboardStore.Control.Release.TrySetResult(); GatheringStore.Control.Release.TrySetResult(); }
        public void Dispose() { Release(); _dashboardDirectory.Dispose(); _gatheringDirectory.Dispose(); _priceDirectory.Dispose(); }
    }

    private sealed class StoreControl
    {
        internal bool Block, Fail;
        internal int Writes;
        internal readonly TaskCompletionSource Entered = Gate(), Release = Gate();
        internal async Task Before(CancellationToken token)
        {
            Writes++;
            if (Block) { Block = false; Entered.TrySetResult(); await Release.Task.WaitAsync(Timeout, token); }
        }
    }
    private sealed class DashboardStore(IDashboardSessionRecordStore inner) : IDashboardSessionRecordStore
    {
        internal readonly StoreControl Control = new();
        public AlbionServerLocation Server => inner.Server;
        public Task<DashboardSessionStoreLoadResult> LoadAsync(CancellationToken cancellationToken = default) => inner.LoadAsync(cancellationToken);
        public async Task<DashboardSessionStoreWriteResult> CommitAsync(IReadOnlyList<DashboardSessionRecordFile> files,
            DashboardReplayStorageState state, Guid expectedRevision, CancellationToken cancellationToken = default)
        {
            await Control.Before(cancellationToken);
            return Control.Fail ? new(false, "fixture write failure") : await inner.CommitAsync(files, state, expectedRevision, cancellationToken);
        }
    }
    private sealed class GatheringStore(IGatheringSessionRecordStore inner) : IGatheringSessionRecordStore
    {
        internal readonly StoreControl Control = new();
        public AlbionServerLocation Server => inner.Server;
        public Task<GatheringStoreLoadResult> LoadAsync(CancellationToken cancellationToken = default) => inner.LoadAsync(cancellationToken);
        public async Task<GatheringStoreWriteResult> CommitAsync(IReadOnlyList<GatheringSessionRow> rows,
            GatheringReplayStorageState state, Guid expectedRevision, CancellationToken cancellationToken = default)
        {
            await Control.Before(cancellationToken);
            return Control.Fail ? new(false, "fixture write failure") : await inner.CommitAsync(rows, state, expectedRevision, cancellationToken);
        }
    }
}

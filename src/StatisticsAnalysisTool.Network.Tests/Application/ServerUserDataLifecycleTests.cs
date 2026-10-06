using System.Globalization;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Tracking;
using static StatisticsAnalysisTool.Network.Tests.Application.GlobalSaveContractTests;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class ServerUserDataLifecycleTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Test]
    public async Task PreviousServerIsSavedBeforeLoadingIndependentCurrentHostsAndReentryUsesRecovery()
    {
        using var fixture = new Fixture(); await fixture.Start(); var europe = fixture.Hosts[AlbionServerLocation.Europe];
        await fixture.Ingest(europe); var oldDashboard = europe.Dashboard.Current.Host.ActiveSession!.Id;
        var oldGathering = europe.Gathering.Current.Host.ActiveSession!.Id;
        var result = await fixture.Coordinator.DetectedServerChangedAsync(AlbionServerLocation.Asia, Now);
        result.IsActiveDataLoaded.Should().BeTrue(); fixture.Calls.Should().Equal("save:Europe", "ensure:Asia", "load:Asia", "reset:Asia", "add:Asia");
        var europeDisk = await europe.DashboardStore.LoadAsync(); europeDisk.Files.Single().Entries.Should().ContainSingle();
        (await europe.GatheringStore.LoadAsync()).State!.LastSaveImage.Should().NotBeNull();
        var asia = fixture.Hosts[AlbionServerLocation.Asia]; asia.Dashboard.Current.Host.Files.Should().BeEmpty(); asia.Gathering.Current.Host.Rows.Should().BeEmpty();
        await fixture.Ingest(asia);
        await fixture.Coordinator.DetectedServerChangedAsync(AlbionServerLocation.Europe, Now);
        var recovered = fixture.Hosts[AlbionServerLocation.Europe]; recovered.Should().NotBeSameAs(europe);
        recovered.Dashboard.Current.Host.ActiveSession.Should().BeNull(); recovered.Gathering.Current.Host.ActiveSession.Should().BeNull();
        recovered.Dashboard.Current.Host.Files.Single().Session.Id.Should().Be(oldDashboard);
        recovered.Dashboard.Current.Host.Files.Single().Session.EndedAtUtc.Should().NotBeNull();
        recovered.Gathering.Current.Host.Rows.Single().SessionId.Should().Be(oldGathering);
        (await recovered.GatheringStore.LoadAsync()).State!.RowProofs.Single().IsClosed.Should().BeTrue();
        (await asia.DashboardStore.LoadAsync()).Files.Single().Session.ServerLocation.Should().Be(AlbionServerLocation.Asia);
        (await recovered.DashboardStore.LoadAsync()).Files.Single().Session.ServerLocation.Should().Be(AlbionServerLocation.Europe);
        fixture.SettingsSaves.Should().Be(0); fixture.Notifications.Should().Be(0); // Direct saves bypass the critical wrapper.
    }

    [TestCase(false)] [TestCase(true)]
    public async Task IncompletePreviousParticipantPreventsTargetLoadAndRetriesWithoutRelabellingHistory(bool gatheringFails)
    {
        using var fixture = new Fixture(); await fixture.Start(); var europe = fixture.Hosts[AlbionServerLocation.Europe]; await fixture.Ingest(europe);
        if (gatheringFails) europe.GatheringStore.Fail = true; else europe.DashboardStore.Fail = true;
        var result = await fixture.Coordinator.DetectedServerChangedAsync(AlbionServerLocation.Asia, Now);
        result.Status.Should().Be(ServerUserDataTransitionStatus.Failed); result.Phase.Should().Be(ServerUserDataTransitionPhase.SavePrevious);
        result.ActiveScope!.Server.Should().Be(AlbionServerLocation.Europe); fixture.Calls.Should().Equal("save:Europe");
        fixture.Hosts.Should().NotContainKey(AlbionServerLocation.Asia);
        Directory.Exists(fixture.Paths.ForServer(AlbionServerLocation.Asia).Directory).Should().BeFalse();
        europe.DashboardStore.Fail = europe.GatheringStore.Fail = false;
        (await fixture.Coordinator.DetectedServerChangedAsync(AlbionServerLocation.Asia, Now)).Status.Should().Be(ServerUserDataTransitionStatus.Completed);
        var saved = await europe.DashboardStore.LoadAsync(); saved.Files.Single().Session.CharacterName.Should().Be("Alice");
        saved.Files.Single().Session.ServerLocation.Should().Be(AlbionServerLocation.Europe); saved.Files.Single().Entries.Should().ContainSingle();
        (await europe.GatheringStore.LoadAsync()).Rows.Single().MiningProcesses.Should().Be(1);
        fixture.Hosts[AlbionServerLocation.Asia].Gathering.Current.Host.Rows.Should().BeEmpty();
    }

    [Test]
    public async Task CatalogReadinessFailureRetainsSelectedPathAndExplicitForcedRetryCompletesTheLoad()
    {
        using var fixture = new Fixture(); await fixture.Start(); await fixture.Ingest(fixture.Hosts[AlbionServerLocation.Europe]);
        fixture.CatalogReady = false;
        var result = await fixture.Coordinator.DetectedServerChangedAsync(AlbionServerLocation.Asia, Now);
        result.Status.Should().Be(ServerUserDataTransitionStatus.Failed); result.Phase.Should().Be(ServerUserDataTransitionPhase.Load);
        result.ActiveScope!.Server.Should().Be(AlbionServerLocation.Asia); result.IsActiveDataLoaded.Should().BeFalse();
        fixture.Hosts[AlbionServerLocation.Asia].Gathering.Current.Status.Should().Be(GatheringLifecycleStatus.WaitingForCatalog);
        fixture.Calls.Should().NotContain("reset:Asia"); fixture.CatalogReady = true;
        (await fixture.Coordinator.DetectedServerChangedAsync(AlbionServerLocation.Asia, Now)).IsActiveDataLoaded.Should().BeFalse();
        (await fixture.Coordinator.SyncCurrentServerAsync(() => AlbionServerLocation.Asia, Now)).IsActiveDataLoaded.Should().BeTrue();
        fixture.Hosts[AlbionServerLocation.Asia].Gathering.Current.Status.Should().Be(GatheringLifecycleStatus.Ready);
        fixture.Calls.Should().NotContain("reset:Asia");
    }

    [Test]
    public async Task StoppedGlobalCoordinatorCannotBeMisreportedAsASavedPreviousServer()
    {
        using var fixture = new Fixture(); await fixture.Start(); var europe = fixture.Hosts[AlbionServerLocation.Europe]; await fixture.Ingest(europe);
        await europe.Global.StopAsync(Now);
        var result = await fixture.Coordinator.DetectedServerChangedAsync(AlbionServerLocation.Asia, Now);
        result.Status.Should().Be(ServerUserDataTransitionStatus.Failed); result.Phase.Should().Be(ServerUserDataTransitionPhase.SavePrevious);
        result.Error.Should().Contain("not admitted"); fixture.Hosts.Should().NotContainKey(AlbionServerLocation.Asia);
    }

    [Test]
    public async Task UnavailablePreviousSaveCannotLoadTargetAndRecoveryRequiresAPerformedSave()
    {
        using var fixture = new Fixture(); await fixture.Start(); var europe = fixture.Hosts[AlbionServerLocation.Europe]; await fixture.Ingest(europe);
        fixture.UserDataAvailable = false;
        var result = await fixture.Coordinator.DetectedServerChangedAsync(AlbionServerLocation.Asia, Now);
        result.Status.Should().Be(ServerUserDataTransitionStatus.Failed); result.Phase.Should().Be(ServerUserDataTransitionPhase.SavePrevious);
        result.ActiveScope!.Server.Should().Be(AlbionServerLocation.Europe); result.IsActiveDataLoaded.Should().BeTrue();
        result.Error.Should().Contain("not admitted"); fixture.Calls.Should().Equal("save:Europe");
        fixture.Hosts.Should().NotContainKey(AlbionServerLocation.Asia);
        Directory.Exists(fixture.Paths.ForServer(AlbionServerLocation.Asia).Directory).Should().BeFalse();
        europe.Dashboard.Current.Host.DirtySessionIds.Should().ContainSingle();
        fixture.SettingsSaves.Should().Be(0); fixture.Notifications.Should().Be(0);

        fixture.UserDataAvailable = true; fixture.Calls.Clear();
        (await fixture.Coordinator.DetectedServerChangedAsync(AlbionServerLocation.Asia, Now)).IsActiveDataLoaded.Should().BeTrue();
        fixture.Calls.Should().Equal("save:Europe", "ensure:Asia", "load:Asia", "reset:Asia", "add:Asia");
        (await europe.DashboardStore.LoadAsync()).Files.Single().Entries.Should().ContainSingle();
        (await europe.GatheringStore.LoadAsync()).Rows.Single().MiningProcesses.Should().Be(1);
    }

    [Test]
    public async Task GlobalCriticalOverlapDoesNotSuppressTheDirectSwitchSaveAndOrdinaryIngestionIsNotStopped()
    {
        using var fixture = new Fixture(); var release = Gate(); var entered = Gate();
        fixture.Settings = _ => { entered.TrySetResult(); return release.Task; };
        await fixture.Start(); var europe = fixture.Hosts[AlbionServerLocation.Europe]; await fixture.Ingest(europe);
        var critical = europe.Global.SaveAsync(Now); await entered.Task.WaitAsync(Timeout);
        var switched = await fixture.Coordinator.DetectedServerChangedAsync(AlbionServerLocation.Asia, Now).WaitAsync(Timeout);
        switched.IsActiveDataLoaded.Should().BeTrue(); critical.IsCompleted.Should().BeFalse();
        europe.Dashboard.Current.Status.Should().Be(DashboardLifecycleStatus.Ready); europe.Gathering.Current.Status.Should().Be(GatheringLifecycleStatus.Ready);
        await europe.Dashboard.ApplyAsync(DashboardStorageFixtures.Snapshot(DashboardStorageFixtures.Join(1), DashboardStorageFixtures.Value(2),
            DashboardStorageFixtures.Value(3)), Now); // Explicit old-server producer phase, not a guessed latest-server ownership.
        release.SetResult(); await critical.WaitAsync(Timeout);
        europe.Dashboard.Current.Host.DirtySessionIds.Should().ContainSingle();
        (await europe.DashboardStore.LoadAsync()).Files.Single().Entries.Should().ContainSingle();
        await europe.Global.SaveUserDataAsync(Now); (await europe.DashboardStore.LoadAsync()).Files.Single().Entries.Should().HaveCount(2);
        fixture.Hosts[AlbionServerLocation.Asia].Dashboard.Current.Host.Files.Should().BeEmpty();
    }

    [Test]
    public async Task LoadingOneServerDoesNotBorrowAnotherServerSelectionOrBaselinePrices()
    {
        using var fixture = new Fixture(); await fixture.Start(); var europe = fixture.Hosts[AlbionServerLocation.Europe]; await fixture.Ingest(europe);
        await europe.Dashboard.SelectAsync(europe.Dashboard.Current.Host.ActiveSession!.Id, Now);
        await fixture.Coordinator.DetectedServerChangedAsync(AlbionServerLocation.Asia, Now); var asia = fixture.Hosts[AlbionServerLocation.Asia];
        asia.Dashboard.Current.Host.SelectedSessionId.Should().BeNull(); await fixture.Ingest(asia);
        asia.Gathering.Current.Host.Rows.Single().EstimatedMarketValueInternal.Should().Be(456_789);
        europe.Gathering.Current.Host.Rows.Single().EstimatedMarketValueInternal.Should().Be(123_456);
        await fixture.Coordinator.DetectedServerChangedAsync(AlbionServerLocation.Europe, Now);
        fixture.Hosts[AlbionServerLocation.Europe].Dashboard.Current.Host.SelectedSessionId.Should().Be(europe.Dashboard.Current.Host.SelectedSessionId);
        fixture.Hosts[AlbionServerLocation.Europe].Gathering.Current.Host.Rows.Single().EstimatedMarketValueInternal.Should().Be(123_456);
    }

    private sealed record Hosts(ServerUserDataScope Scope, DashboardStore DashboardStore, GatheringStore GatheringStore,
        DashboardSessionLifecycle Dashboard, GatheringSessionLifecycle Gathering, GlobalSaveCoordinator Global);
    private sealed class Fixture : IDisposable
    {
        private readonly DashboardStorageFixtures.DirectoryScope _directory = new();
        internal readonly IsolatedServerUserDataPaths Paths;
        internal readonly Dictionary<AlbionServerLocation, Hosts> Hosts = [];
        internal readonly List<string> Calls = [];
        internal ServerUserDataTransitionCoordinator Coordinator = null!;
        internal bool CatalogReady = true, UserDataAvailable = true;
        internal int SettingsSaves, Notifications;
        internal Func<CancellationToken, Task> Settings = _ => Task.CompletedTask;
        internal Fixture() => Paths = new(_directory.Path);
        internal async Task Start()
        {
            await Load(Paths.ForServer(AlbionServerLocation.Europe), Now, CancellationToken.None);
            Coordinator = new(Paths, AlbionServerLocation.Europe, new(
                scope => { Calls.Add("ensure:" + scope.Server); Directory.CreateDirectory(scope.Directory); },
                async (scope, now, token) => { Calls.Add("save:" + scope.Server); await ServerUserDataGlobalSaveAdapter.SaveAsync(Hosts[scope.Server].Global, now, token); },
                async (scope, now, token) => { Calls.Add("load:" + scope.Server); await Load(scope, now, token); },
                (scope, _) => { Calls.Add("reset:" + scope.Server); return Task.CompletedTask; },
                (scope, _) => { Calls.Add("add:" + scope.Server); return Task.CompletedTask; },
                _ => { }), initialDataLoaded: true);
        }
        private async Task Load(ServerUserDataScope scope, DateTime now, CancellationToken token)
        {
            var dashboardStore = new DashboardStore(new DashboardSessionRecordStore(scope.DashboardDirectory, scope.Server));
            var gatheringStore = new GatheringStore(new GatheringSessionRecordStore(scope.Directory, scope.Server));
            var dashboard = new DashboardSessionLifecycle(new(dashboardStore, _ => new(0, 0, 4)), new(TimeZoneInfo.Utc, CultureInfo.InvariantCulture)
            { LootItem = _ => null, Translate = x => x, AreaName = x => x, TranslateValue = (x, _) => x });
            var gathering = new GatheringSessionLifecycle(gatheringStore, () => CatalogReady ? GatheringSessionLifecycleTests.Items() : null,
                _ => null, GatheringSessionLifecycleTests.Context());
            var participants = Participants(); // Other ten features are explicit fixtures, not production saves/loaders.
            participants[TrackingSaveFeature.Dashboard] = SessionGlobalSaveParticipants.Dashboard(dashboard);
            participants[TrackingSaveFeature.Gathering] = SessionGlobalSaveParticipants.Gathering(gathering);
            var global = new GlobalSaveCoordinator(participants, Services(async cancellation => { Interlocked.Increment(ref SettingsSaves); await Settings(cancellation); },
                available: () => UserDataAvailable, notify: () => Notifications++));
            Hosts[scope.Server] = new(scope, dashboardStore, gatheringStore, dashboard, gathering, global);
            var baseline = GatheringSessionLifecycleTests.Baseline() with { Server = scope.Server,
                Values = [new("WOOD", TrackingItemQuality.Unknown, scope.Server == AlbionServerLocation.Asia ? 456_789 : 123_456, CharacterCaptureFixtures.Start.AddYears(-1))] };
            await Task.WhenAll(dashboard.StartAsync(now, cancellationToken: token), gathering.StartAsync(now, baseline, token));
            if (dashboard.Current.Status != DashboardLifecycleStatus.Ready || gathering.Current.Status != GatheringLifecycleStatus.Ready)
                throw new IOException("Isolated server lifecycle load is incomplete.");
        }
        internal async Task Ingest(Hosts hosts)
        {
            var player = DashboardStorageFixtures.Alice with { Server = hosts.Scope.Server };
            await hosts.Dashboard.ApplyAsync(DashboardStorageFixtures.Snapshot(DashboardStorageFixtures.Join(1, player), DashboardStorageFixtures.Value(2, player)), Now);
            var capture = new CharacterCaptureFixtures(encoded: true); capture.Join(server: hosts.Scope.Server); capture.Harvest();
            await hosts.Gathering.ApplyAsync(capture.Snapshot(), Now);
        }
        public void Dispose() => _directory.Dispose();
    }
    private sealed class DashboardStore(IDashboardSessionRecordStore inner) : IDashboardSessionRecordStore
    {
        internal bool Fail;
        public AlbionServerLocation Server => inner.Server;
        public Task<DashboardSessionStoreLoadResult> LoadAsync(CancellationToken cancellationToken = default) => inner.LoadAsync(cancellationToken);
        public Task<DashboardSessionStoreWriteResult> CommitAsync(IReadOnlyList<DashboardSessionRecordFile> files, DashboardReplayStorageState state,
            Guid expectedRevision, CancellationToken cancellationToken = default)
            => Fail ? Task.FromResult(new DashboardSessionStoreWriteResult(false, "fixture write failure")) : inner.CommitAsync(files, state, expectedRevision, cancellationToken);
    }
    private sealed class GatheringStore(IGatheringSessionRecordStore inner) : IGatheringSessionRecordStore
    {
        internal bool Fail;
        public AlbionServerLocation Server => inner.Server;
        public Task<GatheringStoreLoadResult> LoadAsync(CancellationToken cancellationToken = default) => inner.LoadAsync(cancellationToken);
        public Task<GatheringStoreWriteResult> CommitAsync(IReadOnlyList<GatheringSessionRow> rows, GatheringReplayStorageState state,
            Guid expectedRevision, CancellationToken cancellationToken = default)
            => Fail ? Task.FromResult(new GatheringStoreWriteResult(false, "fixture write failure")) : inner.CommitAsync(rows, state, expectedRevision, cancellationToken);
    }
}

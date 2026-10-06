using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.ApplicationCore.Items;
using StatisticsAnalysisTool.Network.Tracking;
using StatisticsAnalysisTool.WindowsContracts.TestsSupport;
using Wpf = StatisticsAnalysisTool.Models;
using WpfServer = StatisticsAnalysisTool.Enumerations.ServerLocation;
using static StatisticsAnalysisTool.Network.Tests.Application.GlobalSaveContractTests;
using static StatisticsAnalysisTool.Network.Tests.Application.UserDataLoadContractTests;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class UserDataLoadLifecycleTests
{
    private static readonly TimeSpan Timeout = UserDataLoadContractTests.Timeout;
    private static IEnumerable<TestCaseData> Identities() => new[] { false, true }.SelectMany(game =>
        new string?[] { null, "", "  ", "Alice", " Alice " }.Select(name => new TestCaseData(game, name)));
    [TestCaseSource(nameof(Identities))]
    public async Task RealRecoveredDashboardUsesExactPostLoadInGameAndUsernameRulesFromFrozenSource(bool inGame, string? username)
    {
        using var fixture = new Fixture(); var old = await fixture.Seed(AlbionServerLocation.Europe);
        fixture.Identity = _ => new(inGame, username);
        var result = await fixture.Coordinator.LoadAsync(AlbionServerLocation.Europe, Now);
        var hosts = fixture.States[result.Id];
        var stored = await old.DashboardStore.LoadAsync();
        var reference = new DashboardUserDataLoadReference { InGame = inGame, Username = username!, Server = WpfServer.Europe, Now = Now };
        reference.Load = _ =>
        {
            var statistics = new Wpf.DashboardStatistics
            {
                Sessions = stored.Files.Select(x => new Wpf.StatisticSession { Id = x.Session.Id, StartedAtUtc = x.Session.StartedAtUtc,
                    EndedAtUtc = x.Session.EndedAtUtc, CharacterName = x.Session.CharacterName, ServerLocation = WpfServer.Europe }).ToList(),
                Entries = stored.Files.SelectMany(x => x.Entries.Select(row => new Wpf.StatisticEntry
                    { SessionId = row.SessionId, OccurredAtUtc = row.OccurredAtUtc, Value = row.Value })).ToList()
            };
            statistics.InitializeAfterLoad(Now); return Task.FromResult(statistics);
        };
        await reference.LoadFromFileAsync();
        var active = hosts.Dashboard!.Current.Host.ActiveSession; var sourceActive = reference.Statistics.GetActiveSession();
        (active is not null).Should().Be(sourceActive is not null);
        active?.CharacterName.Should().Be(sourceActive?.CharacterName); active?.StartedAtUtc.Should().Be(sourceActive?.StartedAtUtc);
        hosts.LiveRestarts.Should().Be(reference.LiveRestarts);
        result.CompletedTracking.Should().HaveCount(12); result.TrackingAvailable.Should().BeTrue();
        hosts.Dashboard.Current.Host.Files.Single(x => x.Session.Id == old.Dashboard!.Current.Host.ActiveSession!.Id).Session.EndedAtUtc.Should().NotBeNull();
        hosts.Gathering!.Current.Host.ActiveSession.Should().BeNull(); hosts.Gathering.Current.Host.Rows.Should().ContainSingle();
        hosts.Items.Favorites.Should().Equal("favorite-Europe"); hosts.Items.Alerts.Should().Equal("alert-Europe");
        hosts.Items.PricesBackfilled.Should().BeTrue(); hosts.Finalized.Should().BeTrue();
        hosts.Items.Catalog.Resolve("favorite-Europe")!.AverageEstMarketValue.Should().Be(123);
        hosts.Prices.Values.Should().ContainSingle();
        hosts.Items.Catalog.Resolve("favorite-Europe")!.EstimatedMarketValues.Should().BeSameAs(hosts.Prices.Values[0].EstimatedMarketValues);
        if (active is not null)
        {
            await hosts.Dashboard.SaveAsync();
            (await hosts.DashboardStore.LoadAsync()).Files.Single(x => x.Session.Id == active.Id).Session.EndedAtUtc.Should().BeNull();
        }
    }

    [Test]
    public async Task IdentityIsSampledAfterDashboardLoadAndDoesNotInventGatheringOrConsumePacketSequences()
    {
        using var fixture = new Fixture(); await fixture.Seed(AlbionServerLocation.Europe);
        var entered = Gate(); var release = Gate(); var reads = 0; var inGame = false;
        fixture.Identity = _ => { reads++; return new(inGame, "Bob"); };
        fixture.BeforeFeature = async (feature, _) => { if (feature == TrackingLoadFeature.Dashboard) { entered.SetResult(); await release.Task.WaitAsync(Timeout); } };
        var loading = fixture.Coordinator.LoadAsync(AlbionServerLocation.Europe, Now); await entered.Task.WaitAsync(Timeout);
        reads.Should().Be(0); inGame = true; release.SetResult(); var result = await loading.WaitAsync(Timeout);
        var hosts = fixture.States[result.Id]; reads.Should().Be(1);
        hosts.Dashboard!.Current.Host.ActiveSession!.CharacterName.Should().Be("Bob"); hosts.Gathering!.Current.Host.ActiveSession.Should().BeNull();
        var checkpoint = await hosts.DashboardStore.LoadAsync(); var sequence = checkpoint.State!.Replay.LastSequence;
        await hosts.Dashboard.SaveAsync(); (await hosts.DashboardStore.LoadAsync()).State!.Replay.LastSequence.Should().Be(sequence);
        hosts.Dashboard.Current.Host.ActiveSession!.StartedAtUtc.Should().Be(Now); hosts.LiveRestarts.Should().Be(1);
        await hosts.Dashboard.CompleteUserDataLoadAsync(new(true, "Bob"), Now.AddSeconds(1), () => hosts.LiveRestarts++);
        hosts.LiveRestarts.Should().Be(1); // Same exact name/server keeps the active Dashboard session.
    }

    [TestCase(false)] [TestCase(true)]
    public async Task CatalogOrPriceReadinessBlocksSwitchCompletionAndForcedRetryRestoresIt(bool missingCatalog)
    {
        using var fixture = new Fixture(); fixture.CatalogReady = !missingCatalog; fixture.SeedPrices = missingCatalog;
        var transition = fixture.Transition();
        var failed = await transition.DetectedServerChangedAsync(AlbionServerLocation.Asia, Now);
        failed.Status.Should().Be(ServerUserDataTransitionStatus.Failed); failed.IsActiveDataLoaded.Should().BeFalse();
        failed.ActiveScope!.Server.Should().Be(AlbionServerLocation.Asia); failed.Phase.Should().Be(ServerUserDataTransitionPhase.Load);
        fixture.Coordinator.Current!.CompletedTracking.Should().HaveCount(11);
        fixture.States[fixture.Coordinator.Current.Id].Finalized.Should().BeFalse();
        fixture.Calls.Should().NotContain("prices:Asia");
        fixture.CatalogReady = fixture.SeedPrices = true;
        (await transition.DetectedServerChangedAsync(AlbionServerLocation.Asia, Now)).IsActiveDataLoaded.Should().BeFalse();
        var success = await transition.SyncCurrentServerAsync(() => AlbionServerLocation.Asia, Now);
        success.IsActiveDataLoaded.Should().BeTrue(); fixture.States[fixture.Coordinator.Current!.Id].Finalized.Should().BeTrue();
    }

    [TestCase(true)] [TestCase(false)]
    public async Task SkippedOrMissingTrackingCannotAttestALoadedServer(bool unavailable)
    {
        using var fixture = new Fixture(); fixture.Available = !unavailable; fixture.TrackingAvailable = unavailable;
        var transition = fixture.Transition(); var result = await transition.DetectedServerChangedAsync(AlbionServerLocation.Asia, Now);
        result.Status.Should().Be(ServerUserDataTransitionStatus.Failed); result.IsActiveDataLoaded.Should().BeFalse();
        fixture.Coordinator.Current!.Status.Should().Be(unavailable ? UserDataLoadStatus.Skipped : UserDataLoadStatus.Completed);
        fixture.Coordinator.Current.CompletedTracking.Should().BeEmpty();
    }

    [TestCaseSource(nameof(Features))]
    public async Task EveryExplicitReadinessFailureReportsFinallyAndRetainsOtherCompletedParticipants(TrackingLoadFeature broken)
    {
        using var fixture = new Fixture(); fixture.Readiness = feature => feature != broken;
        var progress = new ConcurrentQueue<(double, string)>();
        await ((Func<Task>)(() => fixture.Coordinator.LoadAsync(AlbionServerLocation.Europe, Now,
            (value, name) => progress.Enqueue((value, name))))).Should().ThrowAsync<IOException>();
        var result = fixture.Coordinator.Current!; result.Status.Should().Be(UserDataLoadStatus.Failed); result.Phase.Should().Be(UserDataLoadPhase.Tracking);
        result.CompletedTracking.Should().HaveCount(11).And.NotContain(broken);
        progress.Should().HaveCount(15); progress.Max(x => x.Item1).Should().Be(93.75);
        fixture.Calls.Should().NotContain("prices:Europe");
    }
    private static IEnumerable<TrackingLoadFeature> Features() => TrackingLoadFanOut.Order;

    [Test]
    public async Task FailedLiveStatsRestartRetainsTheNewSessionAndDoesNotRunTrailingWorkflow()
    {
        using var fixture = new Fixture(); fixture.Identity = _ => new(true, "Alice");
        fixture.RestartLiveStats = _ => throw new IOException("live stats");
        await ((Func<Task>)(() => fixture.Coordinator.LoadAsync(AlbionServerLocation.Europe, Now))).Should().ThrowAsync<IOException>();
        var hosts = fixture.States[fixture.Coordinator.Current!.Id];
        hosts.Dashboard!.Current.Host.ActiveSession!.CharacterName.Should().Be("Alice");
        hosts.Dashboard.Current.Host.DirtySessionIds.Should().ContainSingle(); hosts.Finalized.Should().BeFalse();
        fixture.Calls.Should().NotContain("prices:Europe");
    }

    [Test]
    public async Task AForeignScopeIsRejectedBeforeDispatchAndInvalidClockDoesNotChangeDiagnostic()
    {
        using var fixture = new Fixture(); var scope = fixture.Paths.ForServer(AlbionServerLocation.Europe);
        await ((Func<Task>)(() => ServerUserDataLoadAdapter.LoadAsync(fixture.Coordinator,
            scope with { Directory = Path.Combine(scope.Directory, "foreign") }, Now))).Should().ThrowAsync<ArgumentException>();
        await ((Func<Task>)(() => fixture.Coordinator.LoadAsync(AlbionServerLocation.Europe,
            DateTime.SpecifyKind(Now, DateTimeKind.Unspecified)))).Should().ThrowAsync<ArgumentException>();
        fixture.Coordinator.Current.Should().BeNull(); fixture.Calls.Should().BeEmpty();
    }

    [TestCase(false)] [TestCase(true)]
    public async Task OverlappingLoadsKeepTheirImmutableScopeAndOlderCompletionDoesNotReplaceLatestDiagnostic(bool firstFails)
    {
        using var fixture = new Fixture(); var entered = Gate(); var release = Gate();
        fixture.BeforeFavorites = async request =>
        {
            if (request.Scope.Server != AlbionServerLocation.Europe) return;
            entered.SetResult(); await release.Task.WaitAsync(Timeout); if (firstFails) throw new IOException("old load");
        };
        var first = fixture.Coordinator.LoadAsync(AlbionServerLocation.Europe, Now); await entered.Task.WaitAsync(Timeout);
        var second = await fixture.Coordinator.LoadAsync(AlbionServerLocation.Asia, Now).WaitAsync(Timeout);
        first.IsCompleted.Should().BeFalse(); second.Scope!.Server.Should().Be(AlbionServerLocation.Asia); release.SetResult();
        if (firstFails) await ((Func<Task>)(() => first)).Should().ThrowAsync<IOException>(); else (await first.WaitAsync(Timeout)).Scope!.Server.Should().Be(AlbionServerLocation.Europe);
        fixture.Coordinator.Current!.Id.Should().Be(second.Id); fixture.Coordinator.Current.Status.Should().Be(UserDataLoadStatus.Completed);
        fixture.States[second.Id].Items.Favorites.Should().Equal("favorite-Asia");
        fixture.States[second.Id].Items.Catalog.Resolve("favorite-Asia")!.AverageEstMarketValue.Should().Be(456);
        if (!firstFails) fixture.States[(await first).Id].Items.Favorites.Should().Equal("favorite-Europe");
        var owned = fixture.Coordinator.Current!; ((TrackingLoadFeature[])owned.CompletedTracking)[0] = (TrackingLoadFeature)99;
        fixture.Coordinator.Current.CompletedTracking.Should().NotContain((TrackingLoadFeature)99);
    }

    [Test]
    public async Task DispatcherDeliveryAndNestedLoaderAreBothAwaitedAndCancellationIsDiagnosed()
    {
        using var fixture = new Fixture(); var dispatch = Gate(); var favorites = Gate();
        fixture.Dispatch = async (callback, _) => { await dispatch.Task.WaitAsync(Timeout); return callback(); };
        fixture.BeforeFavorites = _ => favorites.Task;
        var entered = Gate(); fixture.FavoritesEntered = () => entered.TrySetResult();
        var pending = fixture.Coordinator.LoadAsync(AlbionServerLocation.Europe, Now); fixture.Coordinator.Current!.Phase.Should().Be(UserDataLoadPhase.Dispatch);
        dispatch.SetResult();
        await entered.Task.WaitAsync(Timeout);
        pending.IsCompleted.Should().BeFalse(); favorites.SetResult(); await pending.WaitAsync(Timeout);
        fixture.BeforeFavorites = _ => Task.FromCanceled(new CancellationToken(true));
        await ((Func<Task>)(() => fixture.Coordinator.LoadAsync(AlbionServerLocation.Europe, Now))).Should().ThrowAsync<OperationCanceledException>();
        fixture.Coordinator.Current!.Status.Should().Be(UserDataLoadStatus.Failed); fixture.Coordinator.Current.Phase.Should().Be(UserDataLoadPhase.Favorites);
        var oldId = fixture.Coordinator.Current.Id;
        await ((Func<Task>)(() => fixture.Coordinator.LoadAsync(AlbionServerLocation.Europe, Now, cancellationToken: new(true)))).Should().ThrowAsync<OperationCanceledException>();
        fixture.Coordinator.Current.Id.Should().Be(oldId);
    }

    [TestCase(AlbionServerLocation.Unknown)] [TestCase((AlbionServerLocation)9)]
    public async Task UnknownHasNoWritableScopeOrCallbacks(AlbionServerLocation server)
    {
        using var fixture = new Fixture(); var result = await fixture.Coordinator.LoadAsync(server, Now);
        result.Status.Should().Be(UserDataLoadStatus.Skipped); result.Scope.Should().BeNull(); fixture.Calls.Should().BeEmpty(); fixture.States.Should().BeEmpty();
    }

    [Test]
    public async Task CurrentItemReadinessBlocksAtResetBeforeProgressOrReadsAndForcedSwitchRetrySucceeds()
    {
        using var fixture = new Fixture(); fixture.ItemCatalogReady = false;
        var transition = fixture.Transition(); var failed = await transition.DetectedServerChangedAsync(AlbionServerLocation.Asia, Now);
        failed.Status.Should().Be(ServerUserDataTransitionStatus.Failed); failed.IsActiveDataLoaded.Should().BeFalse();
        fixture.Coordinator.Current!.Phase.Should().Be(UserDataLoadPhase.ResetItems);
        fixture.Coordinator.Current.CompletedTracking.Should().BeEmpty(); fixture.Calls.Should().NotContain("stop:Asia");
        fixture.ItemCatalogReady = true;
        (await transition.DetectedServerChangedAsync(AlbionServerLocation.Asia, Now)).IsActiveDataLoaded.Should().BeFalse();
        (await transition.SyncCurrentServerAsync(() => AlbionServerLocation.Asia, Now)).IsActiveDataLoaded.Should().BeTrue();
        fixture.States[fixture.Coordinator.Current.Id].Items.Favorites.Should().Equal("favorite-Asia");
    }

    [Test]
    public async Task ProgressFailureBeforeFavoritesCleansPendingOwnerWithoutRollingBackReset()
    {
        using var fixture = new Fixture();
        await ((Func<Task>)(() => fixture.Coordinator.LoadAsync(AlbionServerLocation.Europe, Now, (_, _) => throw new IOException("progress"))))
            .Should().ThrowAsync<IOException>();
        var snapshot = fixture.Coordinator.Current!; var state = fixture.States[snapshot.Id]; state.Items.Favorites.Should().BeEmpty();
        var request = new UserDataLoadRequest(snapshot.Id, snapshot.Scope!, Now);
        fixture.ItemParticipant.Invoking(x => x.ResetItems(request)).Should().NotThrow(); // finally released the pending owner.
        fixture.ItemParticipant.Abandon(request);
        var retry = await fixture.Coordinator.LoadAsync(AlbionServerLocation.Europe, Now);
        fixture.States[retry.Id].Items.Favorites.Should().Equal("favorite-Europe");
    }

    [Test]
    public async Task CurrentFavoritesReadyRecoveryAndMalformedCurrentAreExercisedByTheRealWorkflow()
    {
        using var fixture = new Fixture(); var directory = fixture.Paths.ForServer(AlbionServerLocation.Asia).Directory;
        File.WriteAllText(Path.Combine(directory, "favorites.json"), "[");
        File.WriteAllText(Path.Combine(directory, "favorites.json.ready"), "[\"other-Asia\",\"other-Asia\",null,\"missing\"]");
        File.WriteAllText(Path.Combine(directory, "favorites.json.tmp"), "partial");
        var recovered = await fixture.Coordinator.LoadAsync(AlbionServerLocation.Asia, Now);
        fixture.States[recovered.Id].Items.Favorites.Should().Equal("other-Asia");
        File.Exists(Path.Combine(directory, "favorites.json.ready")).Should().BeFalse();
        File.WriteAllText(Path.Combine(directory, "favorites.json"), "[\"favorite-Asia\",42]");
        var malformed = await fixture.Coordinator.LoadAsync(AlbionServerLocation.Asia, Now);
        malformed.Status.Should().Be(UserDataLoadStatus.Completed); fixture.States[malformed.Id].Items.Favorites.Should().BeEmpty();
    }

    [Test]
    public async Task RealWorkflowRetiresOldScheduledAlertsBeforeRestoringCurrentStructuredFile()
    {
        using var fixture = new Fixture(); CurrentAlertMonitor<CurrentItemUserDataItem>? old = null;
        fixture.BeforeFavorites = async request =>
        {
            var host = fixture.States[request.Id].Items.AlertHost;
            await host.LoadAsync(() => Task.FromResult<List<CurrentAlertSaveObject>?>([CurrentAlertRestorationContractTests.Row("other-Europe") with
                { IsPriceAlertActive = false, IsAvailabilityAlertActive = true }])); old = host.Alerts.Single();
        };
        var result = await fixture.Coordinator.LoadAsync(AlbionServerLocation.Europe, Now);
        old!.IsCancellationRequested.Should().BeTrue(); old.Item.IsAlertActive.Should().BeFalse();
        var current = fixture.States[result.Id].Items.AlertHost.Alerts.Single(); current.Item.Metadata.UniqueName.Should().Be("alert-Europe");
        current.IsStarted.Should().BeTrue(); current.IsCancellationRequested.Should().BeFalse();
        fixture.States[result.Id].Items.Favorites.Should().Equal("favorite-Europe");
    }

    [Test]
    public async Task DuplicateRestorationFailsSwitchAfterFavoritesAndKeepsStartedPrefixUntilExplicitRetirement()
    {
        using var fixture = new Fixture(); var path = Path.Combine(fixture.Paths.ForServer(AlbionServerLocation.Asia).Directory, "alerts.json");
        File.WriteAllText(path, JsonSerializer.Serialize(new[] { CurrentAlertRestorationContractTests.Row("alert-Asia"), CurrentAlertRestorationContractTests.Row("alert-Asia") }));
        var transition = fixture.Transition(); var failed = await transition.DetectedServerChangedAsync(AlbionServerLocation.Asia, Now);
        failed.IsActiveDataLoaded.Should().BeFalse(); fixture.Coordinator.Current!.Phase.Should().Be(UserDataLoadPhase.Alerts);
        fixture.Coordinator.Current.CompletedTracking.Should().BeEmpty(); var partial = fixture.States[fixture.Coordinator.Current.Id].Items;
        partial.Favorites.Should().Equal("favorite-Asia"); partial.AlertHost.Alerts.Should().ContainSingle().Which.IsStarted.Should().BeTrue();
        File.WriteAllText(path, JsonSerializer.Serialize(new[] { CurrentAlertRestorationContractTests.Row("alert-Asia") }));
        (await transition.SyncCurrentServerAsync(() => AlbionServerLocation.Asia, Now)).IsActiveDataLoaded.Should().BeTrue();
        partial.AlertHost.StopAll(); partial.AlertHost.Alerts.Should().BeEmpty();
    }

    [Test]
    public async Task UnreadyAlertOwnerBlocksAtStopAndForcedRetryRestoresTheScopedWorkflow()
    {
        using var fixture = new Fixture(); fixture.AlertOwnerReady = false; var transition = fixture.Transition();
        (await transition.DetectedServerChangedAsync(AlbionServerLocation.Asia, Now)).IsActiveDataLoaded.Should().BeFalse();
        fixture.Coordinator.Current!.Phase.Should().Be(UserDataLoadPhase.StopAlerts);
        fixture.States[fixture.Coordinator.Current.Id].Items.Favorites.Should().Equal("favorite-Asia");
        fixture.AlertOwnerReady = true;
        (await transition.SyncCurrentServerAsync(() => AlbionServerLocation.Asia, Now)).IsActiveDataLoaded.Should().BeTrue();
    }

    [Test]
    public async Task AlertProgressFailureCleansPendingStoppedOwnerWithoutRestartingIt()
    {
        using var fixture = new Fixture();
        await ((Func<Task>)(() => fixture.Coordinator.LoadAsync(AlbionServerLocation.Europe, Now,
            (value, _) => { if (value == 6.25) throw new IOException("alert progress"); }))).Should().ThrowAsync<IOException>();
        var snapshot = fixture.Coordinator.Current!; var request = new UserDataLoadRequest(snapshot.Id, snapshot.Scope!, Now);
        fixture.AlertParticipant.Invoking(x => x.StopAlerts(request)).Should().NotThrow(); fixture.AlertParticipant.Abandon(request);
        fixture.States[snapshot.Id].Items.Alerts.Should().BeEmpty();
    }

    [Test]
    public async Task ScopedWorkflowAcceptsExplicitPreviousServerRetirementWithoutRedirectingTargetFiles()
    {
        using var fixture = new Fixture(); var first = await fixture.Coordinator.LoadAsync(AlbionServerLocation.Europe, Now);
        var prior = fixture.States[first.Id].Items.AlertHost; var old = prior.Alerts.Single();
        fixture.PriorAlertOwner = _ => prior;
        var target = await fixture.Coordinator.LoadAsync(AlbionServerLocation.Asia, Now);
        old.IsCancellationRequested.Should().BeTrue(); prior.Alerts.Should().BeEmpty();
        fixture.States[target.Id].Items.Alerts.Should().Equal("alert-Asia");
        var reloaded = await CurrentAlertFileContractTests.Read(Path.Combine(fixture.Paths.ForServer(AlbionServerLocation.Europe).Directory, "alerts.json"), new());
        reloaded!.Single().UniqueName.Should().Be("alert-Europe");
    }

    [Test]
    public async Task PriceMappingFailureReportsAllTrackingCompletionsAndForcedRetryRestoresTheServer()
    {
        using var fixture = new Fixture(); var path = Path.Combine(fixture.Paths.ForServer(AlbionServerLocation.Asia).Directory, "prices.json");
        File.WriteAllText(path, "[{\"Name\":\"favorite-Asia\",\"EstValues\":[{\"TS\":-1}]}]");
        var transition = fixture.Transition(); var failed = await transition.DetectedServerChangedAsync(AlbionServerLocation.Asia, Now);
        failed.Status.Should().Be(ServerUserDataTransitionStatus.Failed); failed.IsActiveDataLoaded.Should().BeFalse();
        var state = fixture.Coordinator.Current!; state.Phase.Should().Be(UserDataLoadPhase.Tracking); state.CompletedTracking.Should().HaveCount(11).And.NotContain(TrackingLoadFeature.EstimatedMarketValue);
        fixture.Calls.Should().NotContain("prices:Asia"); fixture.States[state.Id].Items.Catalog.Resolve("favorite-Asia")!.EstimatedMarketValues.Should().BeNull();
        File.WriteAllText(path, JsonSerializer.Serialize(new[] { CurrentEstimatedPriceContractTests.Row("favorite-Asia", 987_654) }));
        (await transition.SyncCurrentServerAsync(() => AlbionServerLocation.Asia, Now)).IsActiveDataLoaded.Should().BeTrue();
        fixture.States[fixture.Coordinator.Current!.Id].Items.Catalog.Resolve("favorite-Asia")!.AverageEstMarketValue.Should().Be(98);
    }

    [Test]
    public async Task PriceNotificationFailureLeavesAssignedListButPreventsRefreshAndClearsPendingOwnership()
    {
        using var fixture = new Fixture();
        fixture.BeforeFeature = (feature, request) =>
        {
            if (feature == TrackingLoadFeature.EstimatedMarketValue)
                fixture.States[request.Id].Items.Catalog.Resolve("favorite-Europe")!.PropertyChanged += (_, _) => throw new IOException("price view");
            return Task.CompletedTask;
        };
        await ((Func<Task>)(() => fixture.Coordinator.LoadAsync(AlbionServerLocation.Europe, Now))).Should().ThrowAsync<IOException>();
        var state = fixture.Coordinator.Current!; state.Phase.Should().Be(UserDataLoadPhase.Prices); state.CompletedTracking.Should().HaveCount(12);
        var hosts = fixture.States[state.Id]; hosts.Items.Catalog.Resolve("favorite-Europe")!.EstimatedMarketValues.Should().BeSameAs(hosts.Prices.Values[0].EstimatedMarketValues);
        hosts.Finalized.Should().BeFalse(); fixture.Calls.Should().NotContain("items:Europe").And.NotContain("logging:Europe");
        var request = new UserDataLoadRequest(state.Id, state.Scope!, Now); fixture.PriceParticipant.IsReady(request).Should().BeFalse();
        fixture.PriceParticipant.Invoking(x => x.Prepare(request)).Should().NotThrow(); fixture.PriceParticipant.Abandon(request);
    }

    [Test]
    public async Task PriceProgressFailureReleasesLoadedOwnerBeforeBackfillWithoutClearingItsCollection()
    {
        using var fixture = new Fixture(); var seen = 0;
        await ((Func<Task>)(() => fixture.Coordinator.LoadAsync(AlbionServerLocation.Europe, Now, (progress, _) =>
            { if (progress == 93.75 && ++seen == 2) throw new IOException("price progress"); }))).Should().ThrowAsync<IOException>();
        var state = fixture.Coordinator.Current!; var hosts = fixture.States[state.Id]; hosts.Prices.Values.Should().ContainSingle();
        hosts.Items.Catalog.Resolve("favorite-Europe")!.EstimatedMarketValues.Should().BeNull();
        var request = new UserDataLoadRequest(state.Id, state.Scope!, Now); fixture.PriceParticipant.IsReady(request).Should().BeFalse();
        fixture.PriceParticipant.Invoking(x => x.Prepare(request)).Should().NotThrow(); fixture.PriceParticipant.Abandon(request);
    }

    private sealed class ItemState
    {
        internal readonly CurrentItemUserDataCatalog Catalog;
        internal readonly CurrentItemAlertHost AlertHost;
        internal IEnumerable<string> Favorites => Catalog.Items.Where(x => x.IsFavorite).Select(x => x.Metadata.UniqueName);
        internal IEnumerable<string> Alerts => AlertHost.Alerts.Select(x => x.Item.Metadata.UniqueName);
        internal Func<CurrentItemUserDataItem, CurrentBlackMarketItemFacts?> Facts = _ => new(CurrentBlackMarketItemKind.Other, false, false, false);
        internal bool PricesBackfilled;
        internal ItemState(ServerUserDataScope scope)
        {
            Catalog = new([CurrentItemFavoritesContractTests.Entry("favorite-" + scope.Server),
                CurrentItemFavoritesContractTests.Entry("other-" + scope.Server, 2), CurrentItemFavoritesContractTests.Entry("alert-" + scope.Server, 3)]);
            AlertHost = new(scope, Catalog, item => Facts(item), (_, _) => Task.CompletedTask, _ => { }, () => { });
        }
    }
    private sealed class Hosts
    {
        internal readonly DashboardSessionRecordStore DashboardStore;
        internal readonly GatheringSessionRecordStore GatheringStore;
        internal DashboardSessionLifecycle? Dashboard;
        internal GatheringSessionLifecycle? Gathering;
        internal readonly ItemState Items;
        internal readonly CurrentEstimatedMarketValueHost Prices;
        internal int LiveRestarts;
        internal bool Finalized;
        internal Hosts(ServerUserDataScope scope)
        {
            DashboardStore = new(scope.DashboardDirectory, scope.Server); GatheringStore = new(scope.Directory, scope.Server);
            Items = new(scope); Prices = new(scope, Items.Catalog);
        }
    }
    private sealed class Fixture : IDisposable
    {
        private readonly DashboardStorageFixtures.DirectoryScope _directory = new();
        internal readonly IsolatedServerUserDataPaths Paths;
        internal readonly ConcurrentDictionary<Guid, Hosts> States = new();
        internal readonly ConcurrentQueue<string> Calls = new();
        internal readonly UserDataLoadCoordinator Coordinator;
        internal readonly CurrentItemUserDataLoadParticipant ItemParticipant;
        internal readonly CurrentAlertUserDataLoadParticipant AlertParticipant;
        internal readonly CurrentEstimatedPriceLoadParticipant PriceParticipant;
        internal bool AlertOwnerReady = true;
        internal Func<UserDataLoadRequest, CurrentItemAlertHost?> PriorAlertOwner = _ => null;
        private readonly StagedFileLoadLocks _favoriteLocks = new();
        private readonly AsyncLocal<List<UserDataLoadRequest>> _attempt = new();
        internal bool ItemCatalogReady = true;
        internal bool CatalogReady = true, SeedPrices = true, Available = true, TrackingAvailable = true;
        internal Func<UserDataLoadRequest, DashboardUserDataLoadIdentity> Identity = _ => new(false, null);
        internal Action<Hosts> RestartLiveStats = hosts => hosts.LiveRestarts++;
        internal Func<TrackingLoadFeature, bool> Readiness = _ => true;
        internal Func<TrackingLoadFeature, UserDataLoadRequest, Task> BeforeFeature = (_, _) => Task.CompletedTask;
        internal Func<UserDataLoadRequest, Task> BeforeFavorites = _ => Task.CompletedTask;
        internal Action FavoritesEntered = () => { };
        internal Func<Func<Task>, CancellationToken, Task<Task>> Dispatch = (callback, _) => Task.FromResult(callback());
        private Hosts State(UserDataLoadRequest request) => States.GetOrAdd(request.Id, _ => new(request.Scope));
        internal Fixture()
        {
            Paths = new(_directory.Path);
            ItemParticipant = new(Paths, request => new(State(request).Items.Catalog, ItemCatalogReady),
                _ => "favorites.json", path => StagedFileLoadContractTests.Read(path, _favoriteLocks));
            AlertParticipant = new(Paths, request => new(State(request).Items.AlertHost, AlertOwnerReady, PriorAlertOwner(request)),
                _ => "alerts.json", path => CurrentAlertFileContractTests.Read(path, _favoriteLocks));
            PriceParticipant = new(Paths, request => new(State(request).Prices, true), _ => "prices.json",
                path => CurrentEstimatedPriceContractTests.Read(path, _favoriteLocks));
            foreach (var server in new[] { AlbionServerLocation.Europe, AlbionServerLocation.Asia })
            {
                var path = Paths.ForServer(server).Directory; Directory.CreateDirectory(path);
                File.WriteAllText(Path.Combine(path, "favorites.json"), JsonSerializer.Serialize(new[] { "favorite-" + server }));
                File.WriteAllText(Path.Combine(path, "alerts.json"), JsonSerializer.Serialize(new[] { CurrentAlertRestorationContractTests.Row("alert-" + server) }));
                File.WriteAllText(Path.Combine(path, "prices.json"), JsonSerializer.Serialize(new[]
                    { CurrentEstimatedPriceContractTests.Row("favorite-" + server, (server == AlbionServerLocation.Europe ? 123 : 456) * 10_000) }));
            }
            var loaders = TrackingLoadFanOut.Order.ToDictionary(feature => feature, feature => new UserDataTrackingLoader(Name(feature), async (request, token) =>
            {
                await BeforeFeature(feature, request); var hosts = State(request); Calls.Enqueue(feature + ":" + request.Scope.Server);
                if (feature == TrackingLoadFeature.EstimatedMarketValue) await PriceParticipant.LoadAsync(request, token);
                else if (feature == TrackingLoadFeature.Dashboard)
                {
                    hosts.Dashboard = Dashboard(hosts.DashboardStore); await hosts.Dashboard.StartAsync(request.NowUtc, cancellationToken: token);
                    if (hosts.Dashboard.Current.Status == DashboardLifecycleStatus.Ready)
                        await hosts.Dashboard.CompleteUserDataLoadAsync(Identity(request), request.NowUtc, () => RestartLiveStats(hosts), token);
                }
                else if (feature == TrackingLoadFeature.Gathering)
                {
                    hosts.Gathering = new(hosts.GatheringStore, () => CatalogReady ? GatheringSessionLifecycleTests.Items() : null,
                        _ => null, GatheringSessionLifecycleTests.Context());
                    await hosts.Gathering.StartAsync(request.NowUtc, SeedPrices ? GatheringSessionLifecycleTests.Baseline() with { Server = request.Scope.Server } : null, token);
                }
                // Other nine roles are explicit fixtures, not production feature loaders.
            }, request => Readiness(feature) && (feature switch
            { TrackingLoadFeature.EstimatedMarketValue => PriceParticipant.IsReady(request),
                TrackingLoadFeature.Dashboard => State(request).Dashboard?.Current.Status == DashboardLifecycleStatus.Ready,
                TrackingLoadFeature.Gathering => State(request).Gathering?.Current.Status == GatheringLifecycleStatus.Ready, _ => true })));
            Coordinator = new(Paths, new(
                (callback, token) => Dispatch(async () =>
                {
                    var requests = new List<UserDataLoadRequest>(); _attempt.Value = requests;
                    try { await callback(); }
                    finally { foreach (var request in requests) { ItemParticipant.Abandon(request); AlertParticipant.Abandon(request); PriceParticipant.Abandon(request); } }
                }, token), _ => Available,
                request => Call("unavailable", request), request => Call("loading", request),
                request => { Call("reset", request); _attempt.Value!.Add(request); ItemParticipant.ResetItems(request); PriceParticipant.Prepare(request); },
                async (request, token) => { FavoritesEntered(); await BeforeFavorites(request); await ItemParticipant.LoadFavoritesAsync(request, token); },
                request => { Call("stop", request); AlertParticipant.StopAlerts(request); },
                (request, token) => AlertParticipant.LoadAlertsAsync(request, token),
                _ => TrackingAvailable,
                async (request, token) => { Call("prices", request); await PriceParticipant.BackfillAsync(request, token); State(request).Items.PricesBackfilled = true; },
                request => Call("items", request), request => Call("logging", request),
                request => { Call("loaded", request); State(request).Finalized = true; }), Labels(), loaders);
        }
        private void Call(string phase, UserDataLoadRequest request) => Calls.Enqueue(phase + ":" + request.Scope.Server);
        private static DashboardSessionLifecycle Dashboard(DashboardSessionRecordStore store) => new(new(store, _ => new(0, 0, 4)),
            new(TimeZoneInfo.Utc, CultureInfo.InvariantCulture) { LootItem = _ => null, Translate = x => x, AreaName = x => x, TranslateValue = (x, _) => x });
        internal async Task<Hosts> Seed(AlbionServerLocation server)
        {
            var scope = Paths.ForServer(server); var hosts = new Hosts(scope) { Dashboard = Dashboard(new(scope.DashboardDirectory, server)) };
            hosts.Gathering = new(hosts.GatheringStore, () => GatheringSessionLifecycleTests.Items(), _ => null, GatheringSessionLifecycleTests.Context());
            await hosts.Dashboard.StartAsync(Now); await hosts.Gathering.StartAsync(Now, GatheringSessionLifecycleTests.Baseline() with { Server = server });
            var player = DashboardStorageFixtures.Alice with { Server = server };
            await hosts.Dashboard.ApplyAsync(DashboardStorageFixtures.Snapshot(DashboardStorageFixtures.Join(1, player), DashboardStorageFixtures.Value(2, player)), Now);
            var capture = new CharacterCaptureFixtures(encoded: true); capture.Join(server: server); capture.Harvest(); await hosts.Gathering.ApplyAsync(capture.Snapshot(), Now);
            await hosts.Dashboard.SaveAsync(); await hosts.Gathering.SaveAsync(Now); return hosts;
        }
        internal ServerUserDataTransitionCoordinator Transition() => new(Paths, AlbionServerLocation.Unknown, new(
            scope => Directory.CreateDirectory(scope.Directory), (_, _, _) => Task.CompletedTask,
            (scope, now, token) => ServerUserDataLoadAdapter.LoadAsync(Coordinator, scope, now, token),
            (_, _) => Task.CompletedTask, (_, _) => Task.CompletedTask, _ => { }));
        public void Dispose() => _directory.Dispose();
    }
}

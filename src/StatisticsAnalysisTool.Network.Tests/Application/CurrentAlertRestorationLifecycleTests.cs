using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Items;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Tracking;
using static StatisticsAnalysisTool.Network.Tests.Application.CurrentAlertRestorationContractTests;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class CurrentAlertRestorationLifecycleTests
{
    private static readonly TimeSpan Timeout = CurrentAlertRestorationContractTests.Timeout;
    private static readonly DateTime Now = new(2026, 10, 7, 14, 0, 0, DateTimeKind.Utc);
    private static UserDataLoadRequest Request(IsolatedServerUserDataPaths paths) => new(Guid.NewGuid(), paths.ForServer(AlbionServerLocation.Europe), Now);
    internal static CurrentItemAlertHost Host(ServerUserDataScope scope, Action<string>? changed = null,
        Func<CurrentItemUserDataItem, CurrentBlackMarketItemFacts?>? facts = null) => new(scope,
        new CurrentItemUserDataCatalog([CurrentItemFavoritesContractTests.Entry("A"), CurrentItemFavoritesContractTests.Entry("B", 2)]),
        facts ?? (_ => new(CurrentBlackMarketItemKind.Other, false, false, false)), (_, _) => Task.CompletedTask, changed ?? (_ => { }), () => { });

    [TestCase("missing")] [TestCase("unready")] [TestCase("foreign")]
    public void MissingUnreadyOrForeignOwnerBlocksStopBeforeMutationsOrFileAccess(string condition)
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var paths = new IsolatedServerUserDataPaths(directory.Path); var request = Request(paths);
        var host = Host(condition == "foreign" ? paths.ForServer(AlbionServerLocation.Asia) : request.Scope); var reads = 0;
        var participant = new CurrentAlertUserDataLoadParticipant(paths, _ => condition == "missing" ? null : new(host, condition != "unready"),
            _ => "alerts.json", _ => { reads++; return Task.FromResult<List<CurrentAlertSaveObject>?>([]); });
        participant.Invoking(x => x.StopAlerts(request)).Should().Throw<IOException>(); reads.Should().Be(0);
    }

    [TestCase("scope")] [TestCase("nullscope")] [TestCase("unknown")] [TestCase("id")]
    public async Task ForeignOrInvalidRequestsAreRejectedBeforeProvider(string condition)
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var paths = new IsolatedServerUserDataPaths(directory.Path); var request = Request(paths); var calls = 0;
        request = condition switch { "scope" => request with { Scope = request.Scope with { Directory = directory.Path } }, "nullscope" => request with { Scope = null! },
            "unknown" => request with { Scope = request.Scope with { Server = AlbionServerLocation.Unknown } }, _ => request with { Id = Guid.Empty } };
        var participant = new CurrentAlertUserDataLoadParticipant(paths, _ => { calls++; return null; }, _ => "alerts.json", _ => Task.FromResult<List<CurrentAlertSaveObject>?>([]));
        participant.Invoking(x => x.StopAlerts(request)).Should().Throw<ArgumentException>();
        await ((Func<Task>)(() => participant.LoadAlertsAsync(request))).Should().ThrowAsync<ArgumentException>(); calls.Should().Be(0);
    }

    [Test]
    public async Task StopIsRequiredMismatchesCannotConsumeOwnershipAndTheStoppedOwnerIsPinned()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var paths = new IsolatedServerUserDataPaths(directory.Path); var request = Request(paths);
        var old = Host(request.Scope); var replacement = Host(request.Scope); var current = old;
        await old.LoadAsync(() => Task.FromResult<List<CurrentAlertSaveObject>?>([Row()])); var previousMonitor = old.Alerts.Single();
        var release = new TaskCompletionSource<List<CurrentAlertSaveObject>?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var participant = new CurrentAlertUserDataLoadParticipant(paths, _ => new(current, true), _ => { previousMonitor.IsCancellationRequested.Should().BeTrue(); return "alerts.json"; },
            path => { path.Should().Be(Path.Combine(request.Scope.Directory, "alerts.json")); return release.Task; });
        await ((Func<Task>)(() => participant.LoadAlertsAsync(request))).Should().ThrowAsync<InvalidOperationException>();
        participant.StopAlerts(request); participant.Invoking(x => x.StopAlerts(request)).Should().Throw<InvalidOperationException>();
        await ((Func<Task>)(() => participant.LoadAlertsAsync(request with { NowUtc = Now.AddSeconds(1) }))).Should().ThrowAsync<InvalidOperationException>();
        participant.Abandon(request with { NowUtc = Now.AddSeconds(1) }); var pending = participant.LoadAlertsAsync(request); current = replacement;
        release.SetResult([Row("B")]); await pending.WaitAsync(Timeout); old.Alerts.Should().ContainSingle().Which.Item.Metadata.UniqueName.Should().Be("B"); replacement.Alerts.Should().BeEmpty();
    }

    [TestCase("../outside.json")] [TestCase("/tmp/outside.json")] [TestCase("")] [TestCase(" ")] [TestCase(".")] [TestCase("..")]
    public async Task FilenameIsReadOnlyAfterStopAndInvalidLeafCannotReachReader(string filename)
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var paths = new IsolatedServerUserDataPaths(directory.Path); var request = Request(paths);
        var host = Host(request.Scope); await host.LoadAsync(() => Task.FromResult<List<CurrentAlertSaveObject>?>([Row()])); var old = host.Alerts.Single(); var reads = 0;
        var participant = new CurrentAlertUserDataLoadParticipant(paths, _ => new(host, true), _ => { old.IsCancellationRequested.Should().BeTrue(); return filename; },
            _ => { reads++; return Task.FromResult<List<CurrentAlertSaveObject>?>([]); }); participant.StopAlerts(request);
        await ((Func<Task>)(() => participant.LoadAlertsAsync(request))).Should().ThrowAsync<ArgumentException>(); reads.Should().Be(0); host.Alerts.Should().BeEmpty();
    }

    [TestCase(false)] [TestCase(true)]
    public async Task CancellationBeforeOrAfterReadKeepsRetirementAndRequiresAnotherStopForRetry(bool duringRead)
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var paths = new IsolatedServerUserDataPaths(directory.Path); var request = Request(paths); var host = Host(request.Scope);
        await host.LoadAsync(() => Task.FromResult<List<CurrentAlertSaveObject>?>([Row()])); var old = host.Alerts.Single(); using var cancellation = new CancellationTokenSource(); var reads = 0;
        var participant = new CurrentAlertUserDataLoadParticipant(paths, _ => new(host, true), _ => "alerts.json", _ =>
        { reads++; cancellation.Cancel(); return Task.FromResult<List<CurrentAlertSaveObject>?>([Row("B")]); }); participant.StopAlerts(request); if (!duringRead) cancellation.Cancel();
        await ((Func<Task>)(() => participant.LoadAlertsAsync(request, cancellation.Token))).Should().ThrowAsync<OperationCanceledException>();
        reads.Should().Be(duringRead ? 1 : 0); old.IsCancellationRequested.Should().BeTrue(); host.Alerts.Should().BeEmpty();
        await ((Func<Task>)(() => participant.LoadAlertsAsync(request))).Should().ThrowAsync<InvalidOperationException>();
        participant.StopAlerts(request); await participant.LoadAlertsAsync(request); host.Alerts.Should().ContainSingle();
    }

    [Test]
    public async Task MissingEligibilityProofFailsAtTheEligiblePhaseAfterEarlierRowsButOrdinaryAlertsNeedNoBlackMarketProof()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var paths = new IsolatedServerUserDataPaths(directory.Path); var host = Host(Request(paths).Scope, facts: _ => null);
        await ((Func<Task>)(() => host.LoadAsync(() => Task.FromResult<List<CurrentAlertSaveObject>?>([Row(), Row("B") with
            { IsPriceAlertActive = false, IsBlackMarketBuyOrderAlertActive = true, BlackMarketMinimumBuyOrderPrice = 200 }])))).Should().ThrowAsync<IOException>();
        host.Alerts.Should().ContainSingle().Which.Item.Metadata.UniqueName.Should().Be("A"); host.Catalog.Items[1].IsAlertActive.Should().BeFalse();
    }

    [Test]
    public async Task ObserverStopFailureKeepsPartialStateAndDoesNotRegisterALoadUntilStopRetryAndAbandon()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var paths = new IsolatedServerUserDataPaths(directory.Path); var request = Request(paths); var failing = false;
        var host = Host(request.Scope, _ => { if (failing) throw new IOException("changed"); }); await host.LoadAsync(() => Task.FromResult<List<CurrentAlertSaveObject>?>([Row()])); failing = true;
        var participant = new CurrentAlertUserDataLoadParticipant(paths, _ => new(host, true), _ => "alerts.json", _ => Task.FromResult<List<CurrentAlertSaveObject>?>([Row("B")]));
        participant.Invoking(x => x.StopAlerts(request)).Should().Throw<IOException>(); host.Alerts.Should().ContainSingle().Which.IsCancellationRequested.Should().BeTrue();
        await ((Func<Task>)(() => participant.LoadAlertsAsync(request))).Should().ThrowAsync<InvalidOperationException>(); failing = false;
        participant.StopAlerts(request); participant.Abandon(request); participant.StopAlerts(request); await participant.LoadAlertsAsync(request);
        host.Alerts.Should().ContainSingle().Which.Item.Metadata.UniqueName.Should().Be("B");
    }

    [TestCase(false)] [TestCase(true)]
    public async Task ExplicitPriorServerOwnerIsRetiredBeforeTargetLoadOrRejectedBeforeTouchingIt(bool foreign)
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var paths = new IsolatedServerUserDataPaths(directory.Path); var request = Request(paths);
        var priorScope = paths.ForServer(AlbionServerLocation.Asia); if (foreign) priorScope = priorScope with { Directory = directory.Path };
        var prior = Host(priorScope); await prior.LoadAsync(() => Task.FromResult<List<CurrentAlertSaveObject>?>([Row()])); var old = prior.Alerts.Single();
        var target = Host(request.Scope); var participant = new CurrentAlertUserDataLoadParticipant(paths, _ => new(target, true, prior), _ => "alerts.json",
            _ => Task.FromResult<List<CurrentAlertSaveObject>?>([Row("B")]));
        if (foreign) { participant.Invoking(x => x.StopAlerts(request)).Should().Throw<IOException>(); old.IsCancellationRequested.Should().BeFalse(); }
        else
        {
            participant.StopAlerts(request); old.IsCancellationRequested.Should().BeTrue(); prior.Alerts.Should().BeEmpty();
            await participant.LoadAlertsAsync(request); target.Alerts.Should().ContainSingle().Which.Item.Metadata.UniqueName.Should().Be("B");
            old.Item.IsAlertActive.Should().BeFalse();
        }
    }

    [TestCase(false)] [TestCase(true)]
    public async Task SameOwnerOverlapOrIndependentServersKeepExplicitOwnership(bool independent)
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var paths = new IsolatedServerUserDataPaths(directory.Path); var firstRequest = Request(paths);
        var secondRequest = Request(paths) with { Scope = paths.ForServer(independent ? AlbionServerLocation.Asia : AlbionServerLocation.Europe) };
        var firstHost = Host(firstRequest.Scope); var secondHost = independent ? Host(secondRequest.Scope) : firstHost;
        var gates = new[] { new TaskCompletionSource<List<CurrentAlertSaveObject>?>(TaskCreationOptions.RunContinuationsAsynchronously), new TaskCompletionSource<List<CurrentAlertSaveObject>?>(TaskCreationOptions.RunContinuationsAsynchronously) };
        var reads = 0; var participant = new CurrentAlertUserDataLoadParticipant(paths, request => new(request.Id == firstRequest.Id ? firstHost : secondHost, true),
            _ => "alerts.json", _ => gates[reads++].Task);
        participant.StopAlerts(firstRequest); var first = participant.LoadAlertsAsync(firstRequest); participant.StopAlerts(secondRequest); var second = participant.LoadAlertsAsync(secondRequest);
        gates[1].SetResult([Row("B")]); await second.WaitAsync(Timeout); gates[0].SetResult([Row()]); await first.WaitAsync(Timeout);
        firstHost.Alerts.Select(x => x.Item.Metadata.UniqueName).Should().Equal(independent ? ["A"] : new[] { "B", "A" });
        if (independent) secondHost.Alerts.Select(x => x.Item.Metadata.UniqueName).Should().Equal("B");
    }
}

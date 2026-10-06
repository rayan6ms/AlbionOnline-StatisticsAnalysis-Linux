using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Tracking;
using StatisticsAnalysisTool.WindowsContracts.TestsSupport;
using WpfServer = StatisticsAnalysisTool.Enumerations.ServerLocation;
using static StatisticsAnalysisTool.Network.Tests.Application.GlobalSaveContractTests;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class ServerUserDataTransitionTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    private static readonly AlbionServerLocation[] Servers = [AlbionServerLocation.Unknown, AlbionServerLocation.America,
        AlbionServerLocation.Asia, AlbionServerLocation.Europe, (AlbionServerLocation)9];
    private static IEnumerable<TestCaseData> Requests() => Servers.SelectMany(previous => Servers.SelectMany(current =>
        new[] { (false, false), (true, false), (false, true), (true, true) }.Select(flags =>
            new TestCaseData(previous, current, flags.Item1, flags.Item2))));

    [TestCaseSource(nameof(Requests))]
    public async Task SharedSequenceMatchesFrozenWpfBodyForAllServerAndCallerFlags(AlbionServerLocation previous,
        AlbionServerLocation current, bool force, bool party)
    {
        var source = new TraceFixture(); var shared = new TraceFixture(); var request = new ServerUserDataSwitchRequest(previous, current, force, party);
        await source.Reference.ApplyAsync((WpfServer)(int)previous, (WpfServer)(int)current, force, party);
        await shared.Apply(request);
        shared.Calls.Should().Equal(source.Calls); shared.Active.Should().Be(source.Reference.Active);
        ServerUserDataSwitchSequence.IsSwitch(previous, current).Should().Be(ServerUserDataCoordinatorReference.IsServerSwitch((WpfServer)(int)previous, (WpfServer)(int)current));
    }

    [Test]
    public void KnownPortableServersAndIsolatedPathsUseActualWpfNumericAndDirectoryNames()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var paths = new IsolatedServerUserDataPaths(directory.Path);
        Enum.GetValues<WpfServer>().Select(x => ((int)x, x.ToString())).Should()
            .Equal(Enum.GetValues<AlbionServerLocation>().Select(x => ((int)x, x.ToString())));
        foreach (var server in Servers)
        {
            if (!ServerUserDataSwitchSequence.IsKnown(server))
                ((Action)(() => paths.ForServer(server))).Should().Throw<ArgumentOutOfRangeException>();
            else
            {
                var scope = paths.ForServer(server);
                scope.Directory.Should().Be(Path.Combine(directory.Path, "UserData-" + server.ToString().ToUpperInvariant()));
                scope.DashboardDirectory.Should().Be(Path.Combine(scope.Directory, "Data"));
                Directory.Exists(scope.Directory).Should().BeFalse();
            }
        }
        ((Action)(() => new IsolatedServerUserDataPaths("relative"))).Should().Throw<ArgumentException>();
    }

    private static IEnumerable<TestCaseData> Failures() => new[] { "select:Europe", "save:Europe", "select:Asia", "ensure:Asia", "load:Asia", "reset:Asia", "add:Asia" }
        .SelectMany(phase => new[] { new TestCaseData(phase, false), new TestCaseData(phase, true) });
    [TestCaseSource(nameof(Failures))]
    public async Task SourceCatchAndSharedSequencePreserveFailurePositionAndDoNotRollBackPathSelection(string phase, bool cancelled)
    {
        Exception error = cancelled ? new OperationCanceledException("fixture") : new IOException("fixture");
        var source = new TraceFixture { Broken = phase, Error = error }; var shared = new TraceFixture { Broken = phase, Error = error };
        await source.Reference.ApplyAsync(WpfServer.Europe, WpfServer.Asia, party: true);
        await shared.Apply(new(AlbionServerLocation.Europe, AlbionServerLocation.Asia, ResetParty: true));
        shared.Calls.Should().Equal(source.Calls); shared.Active.Should().Be(source.Reference.Active);
        shared.Failures.Single().Should().BeSameAs(error); source.Failures.Single().Should().BeSameAs(error);
        source.Broken = shared.Broken = null;
        await source.Reference.ApplyAsync(source.Reference.Active, WpfServer.Asia, force: true, party: true);
        await shared.Apply(new((AlbionServerLocation)(int)shared.Active, AlbionServerLocation.Asia, true, true));
        shared.Calls.Should().Equal(source.Calls); // Source semaphore was released after the failure.
    }

    [Test]
    public async Task SourceDispatcherUnwrapWaitsForBothDispatchAndLoaderBeforePartyReset()
    {
        var source = new TraceFixture(); var dispatch = Gate(); var loader = Gate();
        source.Reference.Dispatcher(async callback => { await dispatch.Task; return callback(); });
        source.Reference.Load = () => { source.Calls.Add("load:Asia"); return loader.Task; };
        var transition = source.Reference.ApplyAsync(WpfServer.Europe, WpfServer.Asia, party: true);
        source.Calls.Should().Equal("select:Europe", "save:Europe", "select:Asia", "ensure:Asia");
        transition.IsCompleted.Should().BeFalse(); dispatch.SetResult();
        var entered = Gate(); source.Reference.Reset = () => { entered.SetResult(); return Task.CompletedTask; };
        loader.SetResult(); await transition.WaitAsync(Timeout); await entered.Task.WaitAsync(Timeout);
        source.Calls.Last().Should().Be("add:Asia");
    }

    [TestCase(AlbionServerLocation.Unknown)] [TestCase(AlbionServerLocation.Europe)] [TestCase(AlbionServerLocation.Asia)]
    public async Task StartupSyncMatchesSourceForcedLoadAndNeverResetsParty(AlbionServerLocation detected)
    {
        var source = new TraceFixture(); source.Reference.Detected = () => (WpfServer)(int)detected;
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var portable = new CoordinatorFixture(directory.Path);
        source.Reference.Active = WpfServer.Europe; await source.Reference.SyncCurrentServerAsync();
        await portable.Coordinator.SyncCurrentServerAsync(() => detected, Now);
        portable.Calls.Should().Equal(source.Calls.Where(x => !x.StartsWith("select:")));
        portable.Coordinator.Current.ActiveScope!.Server.Should().Be((AlbionServerLocation)(int)source.Reference.Active);
        if (detected == AlbionServerLocation.Unknown) portable.Coordinator.Current.Request.Should().BeNull();
    }

    [Test]
    public async Task StartupDetectionIsReadAgainAfterTheKnownPrecheckAsInTheFrozenCaller()
    {
        var source = new TraceFixture(); var reads = 0;
        source.Reference.Detected = () => ++reads == 1 ? WpfServer.Asia : WpfServer.Unknown;
        await source.Reference.SyncCurrentServerAsync(); reads.Should().Be(2); source.Calls.Should().Equal("unknown:Europe");
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var fixture = new CoordinatorFixture(directory.Path); reads = 0;
        var result = await fixture.Coordinator.SyncCurrentServerAsync(() => ++reads == 1 ? AlbionServerLocation.Asia : AlbionServerLocation.Unknown, Now);
        reads.Should().Be(2); result.Status.Should().Be(ServerUserDataTransitionStatus.Ignored);
        result.ActiveScope!.Server.Should().Be(AlbionServerLocation.Europe); fixture.Calls.Should().BeEmpty();
    }

    [TestCase(false)] [TestCase(true)]
    public async Task QueuedDetectionKeepsThePreviousServerCapturedAtSaveOrLoadPhase(bool blockLoad)
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var fixture = new CoordinatorFixture(directory.Path);
        var entered = Gate(); var release = Gate();
        fixture.Before = async (name, _) =>
        { if (name == (blockLoad ? "load:Asia" : "save:Europe")) { entered.TrySetResult(); await release.Task.WaitAsync(Timeout); } };
        var first = fixture.Coordinator.DetectedServerChangedAsync(AlbionServerLocation.Asia, Now); await entered.Task.WaitAsync(Timeout);
        var second = fixture.Coordinator.DetectedServerChangedAsync(AlbionServerLocation.America, Now);
        second.IsCompleted.Should().BeFalse(); release.SetResult();
        await Task.WhenAll(first, second).WaitAsync(Timeout);
        var previous = blockLoad ? "Asia" : "Europe";
        fixture.Calls.Should().Equal("save:Europe", "ensure:Asia", "load:Asia", "reset:Asia", "add:Asia",
            "save:" + previous, "ensure:America", "load:America", "reset:America", "add:America");
        fixture.Coordinator.Current.Request!.Previous.Should().Be(blockLoad ? AlbionServerLocation.Asia : AlbionServerLocation.Europe);
        fixture.Coordinator.Current.IsActiveDataLoaded.Should().BeTrue();
    }

    [Test]
    public async Task UnknownEventWaitsForPriorSwitchThenKeepsTheSelectedServerAndLoadedProof()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var fixture = new CoordinatorFixture(directory.Path);
        var entered = Gate(); var release = Gate(); fixture.Before = async (name, _) =>
        { if (name == "load:Asia") { entered.SetResult(); await release.Task.WaitAsync(Timeout); } };
        var first = fixture.Coordinator.DetectedServerChangedAsync(AlbionServerLocation.Asia, Now); await entered.Task.WaitAsync(Timeout);
        var unknown = fixture.Coordinator.DetectedServerChangedAsync(AlbionServerLocation.Unknown, Now); unknown.IsCompleted.Should().BeFalse();
        release.SetResult(); await first; var result = await unknown.WaitAsync(Timeout);
        result.Status.Should().Be(ServerUserDataTransitionStatus.Ignored); result.ActiveScope!.Server.Should().Be(AlbionServerLocation.Asia);
        result.IsActiveDataLoaded.Should().BeTrue(); fixture.Calls.Should().HaveCount(5);
    }

    [Test]
    public async Task FailedLoadKeepsTheNewPathIncompleteUntilAnExplicitForcedRetryCompletes()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var fixture = new CoordinatorFixture(directory.Path);
        fixture.Before = (name, _) => name == "load:Asia" ? Task.FromException(new IOException("load failed")) : Task.CompletedTask;
        var failed = await fixture.Coordinator.DetectedServerChangedAsync(AlbionServerLocation.Asia, Now);
        failed.Status.Should().Be(ServerUserDataTransitionStatus.Failed); failed.ActiveScope!.Server.Should().Be(AlbionServerLocation.Asia);
        failed.LastCompletedLoad!.Server.Should().Be(AlbionServerLocation.Europe); failed.IsActiveDataLoaded.Should().BeFalse();
        failed.Phase.Should().Be(ServerUserDataTransitionPhase.Load); fixture.Failures.Should().ContainSingle();
        fixture.Before = (_, _) => Task.CompletedTask;
        var same = await fixture.Coordinator.DetectedServerChangedAsync(AlbionServerLocation.Asia, Now);
        same.Status.Should().Be(ServerUserDataTransitionStatus.Completed); same.IsActiveDataLoaded.Should().BeFalse();
        fixture.Calls.Count(x => x == "load:Asia").Should().Be(1);
        var retry = await fixture.Coordinator.SyncCurrentServerAsync(() => AlbionServerLocation.Asia, Now);
        retry.IsActiveDataLoaded.Should().BeTrue(); retry.LastCompletedLoad!.Server.Should().Be(AlbionServerLocation.Asia);
        fixture.Calls.Count(x => x.StartsWith("reset:")).Should().Be(0);
    }

    [TestCase("save:Europe", ServerUserDataTransitionPhase.SavePrevious, AlbionServerLocation.Europe)]
    [TestCase("ensure:Asia", ServerUserDataTransitionPhase.EnsureDirectory, AlbionServerLocation.Asia)]
    [TestCase("reset:Asia", ServerUserDataTransitionPhase.ResetParty, AlbionServerLocation.Asia)]
    [TestCase("add:Asia", ServerUserDataTransitionPhase.AddLocalParty, AlbionServerLocation.Asia)]
    public async Task CoordinatorReportsTheExactFailedPhaseWithoutRollbackOrTrailingCallbacks(string broken,
        ServerUserDataTransitionPhase phase, AlbionServerLocation active)
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var fixture = new CoordinatorFixture(directory.Path);
        fixture.Before = (name, _) => name == broken ? throw new KeyNotFoundException("fixture") : Task.CompletedTask;
        var result = await fixture.Coordinator.DetectedServerChangedAsync(AlbionServerLocation.Asia, Now);
        result.Status.Should().Be(ServerUserDataTransitionStatus.Failed); result.Phase.Should().Be(phase);
        result.ActiveScope!.Server.Should().Be(active); fixture.Calls.Last().Should().Be(broken);
        fixture.Failures.Single().Exception.Should().BeOfType<KeyNotFoundException>();
    }

    [Test]
    public async Task GateCancellationLeavesCurrentRequestUntouched()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var fixture = new CoordinatorFixture(directory.Path);
        var entered = Gate(); var release = Gate(); fixture.Before = async (name, _) =>
        { if (name == "save:Europe") { entered.TrySetResult(); await release.Task.WaitAsync(Timeout); } };
        var first = fixture.Coordinator.DetectedServerChangedAsync(AlbionServerLocation.Asia, Now); await entered.Task.WaitAsync(Timeout);
        using var cancelled = new CancellationTokenSource();
        var queued = fixture.Coordinator.DetectedServerChangedAsync(AlbionServerLocation.America, Now, cancelled.Token); cancelled.Cancel();
        await ((Func<Task>)(() => queued)).Should().ThrowAsync<OperationCanceledException>();
        fixture.Coordinator.Current.Request!.Current.Should().Be(AlbionServerLocation.Asia);
        release.SetResult(); await first.WaitAsync(Timeout);
    }

    [Test]
    public async Task AdmittedCallbackCancellationIsLoggedAndAThrowingLoggerStillReleasesTheGate()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var fixture = new CoordinatorFixture(directory.Path);
        fixture.Before = (_, _) => Task.FromException(new OperationCanceledException("callback"));
        var failed = await fixture.Coordinator.DetectedServerChangedAsync(AlbionServerLocation.Asia, Now);
        failed.Status.Should().Be(ServerUserDataTransitionStatus.Failed); fixture.Failures.Single().Exception.Should().BeOfType<OperationCanceledException>();
        fixture.ThrowLog = true;
        await ((Func<Task>)(() => fixture.Coordinator.DetectedServerChangedAsync(AlbionServerLocation.Asia, Now))).Should().ThrowAsync<IOException>();
        fixture.ThrowLog = false; fixture.Before = (_, _) => Task.CompletedTask;
        (await fixture.Coordinator.DetectedServerChangedAsync(AlbionServerLocation.Asia, Now).WaitAsync(Timeout)).Status.Should().Be(ServerUserDataTransitionStatus.Completed);
    }

    [Test]
    public void UnknownCannotAttestInitialLoadedDataAndUnspecifiedClocksDoNotAdmitRequests()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var fixture = new CoordinatorFixture(directory.Path);
        ((Action)(() => new ServerUserDataTransitionCoordinator(new(directory.Path), AlbionServerLocation.Unknown, fixture.Bindings(), initialDataLoaded: true)))
            .Should().Throw<ArgumentException>();
        ((Action)(() => fixture.Coordinator.DetectedServerChangedAsync(AlbionServerLocation.Asia, DateTime.SpecifyKind(Now, DateTimeKind.Unspecified))))
            .Should().Throw<ArgumentException>();
    }

    private sealed class TraceFixture
    {
        internal readonly List<string> Calls = [];
        internal readonly List<Exception> Failures = [];
        internal readonly ServerUserDataCoordinatorReference Reference = new();
        internal WpfServer Active = WpfServer.Europe;
        internal string? Broken;
        internal Exception Error = new IOException("fixture");
        internal TraceFixture()
        {
            Reference.Active = WpfServer.Europe;
            Reference.Select = server => Record("select:" + server);
            Reference.Save = () => Action("save:" + Reference.Active);
            Reference.Load = () => Action("load:" + Reference.Active);
            Reference.Reset = () => Action("reset:" + Reference.Active);
            Reference.AddLocal = () => Action("add:" + Reference.Active);
            Reference.Ensure = () => Record("ensure:" + Reference.Active);
            Reference.Unavailable = () => Record("unknown:" + Reference.Active);
            Reference.Failed = ex => { Failures.Add(ex); Calls.Add("failed"); };
        }
        private void Record(string name) { Calls.Add(name); if (name == Broken) throw Error; }
        private Task Action(string name) { Record(name); return Task.CompletedTask; }
        internal async Task Apply(ServerUserDataSwitchRequest request)
        {
            try
            {
                await ServerUserDataSwitchSequence.ApplyAsync(request, new(
                    server => { Active = (WpfServer)(int)server; Record("select:" + Active); },
                    server => Record("ensure:" + server), server => Action("save:" + server), server => Action("load:" + server),
                    async server => { await Action("reset:" + server); await Action("add:" + server); },
                    () => Record("unknown:" + Active), _ => { }));
            }
            catch (Exception ex) { Failures.Add(ex); Calls.Add("failed"); }
        }
    }

    private sealed class CoordinatorFixture
    {
        internal readonly List<string> Calls = [];
        internal readonly List<ServerUserDataTransitionFailure> Failures = [];
        internal Func<string, CancellationToken, Task> Before = (_, _) => Task.CompletedTask;
        internal bool ThrowLog;
        internal readonly ServerUserDataTransitionCoordinator Coordinator;
        internal CoordinatorFixture(string root) => Coordinator = new(new(root), AlbionServerLocation.Europe, Bindings(), initialDataLoaded: true);
        internal ServerUserDataTransitionBindings Bindings() => new(
            scope => { Calls.Add("ensure:" + scope.Server); Before("ensure:" + scope.Server, CancellationToken.None).GetAwaiter().GetResult(); },
            (scope, _, token) => Invoke("save:" + scope.Server, token), (scope, _, token) => Invoke("load:" + scope.Server, token),
            (scope, token) => Invoke("reset:" + scope.Server, token), (scope, token) => Invoke("add:" + scope.Server, token),
            failure => { Failures.Add(failure); if (ThrowLog) throw new IOException("logger failed"); });
        private Task Invoke(string name, CancellationToken token) { Calls.Add(name); return Before(name, token); }
    }
}

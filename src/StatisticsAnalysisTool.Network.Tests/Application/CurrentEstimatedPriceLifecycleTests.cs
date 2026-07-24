using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Items;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Tracking;
using static StatisticsAnalysisTool.Network.Tests.Application.CurrentEstimatedPriceContractTests;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class CurrentEstimatedPriceLifecycleTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    private static UserDataLoadRequest Request(IsolatedServerUserDataPaths paths, AlbionServerLocation server = AlbionServerLocation.Europe)
        => new(Guid.NewGuid(), paths.ForServer(server), Now);

    [TestCase("missing")] [TestCase("unready")] [TestCase("foreign")]
    public void UnavailableOrForeignOwnersBlockPreparationBeforeFilenameOrRead(string condition)
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var paths = new IsolatedServerUserDataPaths(directory.Path); var calls = 0;
        var host = Host(paths.ForServer(condition == "foreign" ? AlbionServerLocation.Asia : AlbionServerLocation.Europe), "A");
        var participant = new CurrentEstimatedPriceLoadParticipant(paths, _ => condition == "missing" ? null : new(host, condition != "unready"),
            _ => { calls++; return "prices"; }, _ => { calls++; return Task.FromResult(new List<CurrentEstimatedMarketValueDto>()); });
        Action prepare = () => participant.Prepare(Request(paths));
        if (condition == "foreign") prepare.Should().Throw<ArgumentException>(); else prepare.Should().Throw<IOException>();
        calls.Should().Be(0); host.Values.Should().BeEmpty();
    }

    [TestCase("unknown")] [TestCase("foreign")] [TestCase("id")] [TestCase("nullscope")]
    public async Task InvalidScopeIsRejectedBeforeOwnerAndPendingStateAreTouched(string condition)
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var paths = new IsolatedServerUserDataPaths(directory.Path); var calls = 0;
        var participant = new CurrentEstimatedPriceLoadParticipant(paths, _ => { calls++; return null; }, _ => "prices", _ => Task.FromResult(new List<CurrentEstimatedMarketValueDto>()));
        var request = Request(paths); request = condition switch { "unknown" => request with { Scope = request.Scope with { Server = AlbionServerLocation.Unknown } },
            "foreign" => request with { Scope = request.Scope with { Directory = directory.Path } }, "id" => request with { Id = Guid.Empty }, _ => request with { Scope = null! } };
        participant.Invoking(x => x.Prepare(request)).Should().Throw<ArgumentException>(); participant.Invoking(x => x.IsReady(request)).Should().Throw<ArgumentException>();
        await ((Func<Task>)(() => participant.LoadAsync(request))).Should().ThrowAsync<ArgumentException>();
        await ((Func<Task>)(() => participant.BackfillAsync(request))).Should().ThrowAsync<ArgumentException>(); calls.Should().Be(0);
    }

    [Test]
    public async Task PreparedOwnerIsPinnedAcrossAwaitAndMismatchedRequestCannotConsumeOrReleaseIt()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var paths = new IsolatedServerUserDataPaths(directory.Path); var request = Request(paths);
        var original = Host(request.Scope, "A"); var replacement = Host(request.Scope, "A"); var owner = original; var reads = 0;
        var gate = new TaskCompletionSource<List<CurrentEstimatedMarketValueDto>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var participant = new CurrentEstimatedPriceLoadParticipant(paths, _ => new(owner, true), _ => "prices.json", path =>
        { path.Should().Be(Path.Combine(request.Scope.Directory, "prices.json")); reads++; return gate.Task; });
        await ((Func<Task>)(() => participant.LoadAsync(request))).Should().ThrowAsync<InvalidOperationException>();
        participant.Prepare(request); participant.Invoking(x => x.Prepare(request)).Should().Throw<InvalidOperationException>();
        var foreign = request with { NowUtc = Now.AddSeconds(1) }; participant.IsReady(foreign).Should().BeFalse(); participant.Abandon(foreign);
        await ((Func<Task>)(() => participant.LoadAsync(foreign))).Should().ThrowAsync<InvalidOperationException>();
        await ((Func<Task>)(() => participant.BackfillAsync(foreign))).Should().ThrowAsync<InvalidOperationException>();
        var loading = participant.LoadAsync(request); owner = replacement; participant.IsReady(request).Should().BeFalse();
        gate.SetResult([Row()]); await loading.WaitAsync(Timeout); participant.IsReady(request).Should().BeTrue();
        original.Catalog.Items[0].EstimatedMarketValues.Should().BeNull(); await participant.BackfillAsync(request);
        original.Catalog.Items[0].EstimatedMarketValues.Should().BeSameAs(original.Values[0].EstimatedMarketValues); replacement.Values.Should().BeEmpty();
        replacement.Catalog.Items[0].EstimatedMarketValues.Should().BeNull(); reads.Should().Be(1); participant.IsReady(request).Should().BeFalse();
        await ((Func<Task>)(() => participant.BackfillAsync(request))).Should().ThrowAsync<InvalidOperationException>();
    }

    [TestCase("../prices.json")] [TestCase("/tmp/prices.json")] [TestCase("")] [TestCase(" ")] [TestCase(".")] [TestCase("..")]
    public async Task InvalidFilenameRetainsOldValuesAndAbandonPermitsAnotherAttempt(string filename)
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var paths = new IsolatedServerUserDataPaths(directory.Path); var request = Request(paths);
        var host = Host(request.Scope, "A"); await host.LoadAsync(() => Task.FromResult(new List<CurrentEstimatedMarketValueDto> { Row() })); await host.BackfillAsync();
        var old = host.Values; var previous = host.Catalog.Items[0].EstimatedMarketValues; var reads = 0;
        var participant = new CurrentEstimatedPriceLoadParticipant(paths, _ => new(host, true), _ => filename, _ => { reads++; return Task.FromResult(new List<CurrentEstimatedMarketValueDto>()); });
        participant.Prepare(request); await ((Func<Task>)(() => participant.LoadAsync(request))).Should().ThrowAsync<ArgumentException>();
        participant.IsReady(request).Should().BeFalse(); reads.Should().Be(0); host.Values.Should().BeSameAs(old); host.Catalog.Items[0].EstimatedMarketValues.Should().BeSameAs(previous);
        participant.Abandon(request); participant.Invoking(x => x.Prepare(request)).Should().NotThrow(); participant.Abandon(request);
    }

    [TestCase(false)] [TestCase(true)]
    public async Task CancellationAtReadBoundaryRetainsPreviousCollectionAndReadiness(bool duringRead)
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var paths = new IsolatedServerUserDataPaths(directory.Path); var request = Request(paths);
        var host = Host(request.Scope, "A"); await host.LoadAsync(() => Task.FromResult(new List<CurrentEstimatedMarketValueDto> { Row() })); var previous = host.Values;
        using var cancellation = new CancellationTokenSource(); var reads = 0;
        var participant = new CurrentEstimatedPriceLoadParticipant(paths, _ => new(host, true), _ => "prices", _ =>
        { reads++; cancellation.Cancel(); return Task.FromResult(new List<CurrentEstimatedMarketValueDto> { Row("A", 20_000) }); });
        participant.Prepare(request); if (!duringRead) cancellation.Cancel();
        await ((Func<Task>)(() => participant.LoadAsync(request, cancellation.Token))).Should().ThrowAsync<OperationCanceledException>();
        participant.IsReady(request).Should().BeFalse(); host.Values.Should().BeSameAs(previous); reads.Should().Be(duringRead ? 1 : 0);
        participant.Abandon(request); participant.Prepare(request); await participant.LoadAsync(request); await participant.BackfillAsync(request);
        host.Catalog.Items[0].AverageEstMarketValue.Should().Be(2);
    }

    [Test]
    public async Task TrackingSkippedBackfillsExistingValuesAndCanceledBackfillConsumesTheRequestBeforeMutation()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var paths = new IsolatedServerUserDataPaths(directory.Path); var request = Request(paths);
        var host = Host(request.Scope, "A"); await host.LoadAsync(() => Task.FromResult(new List<CurrentEstimatedMarketValueDto> { Row() }));
        var participant = new CurrentEstimatedPriceLoadParticipant(paths, _ => new(host, true), _ => throw new AssertionException("filename"), _ => throw new AssertionException("read"));
        participant.Prepare(request); participant.IsReady(request).Should().BeFalse();
        await ((Func<Task>)(() => participant.BackfillAsync(request, new(true)))).Should().ThrowAsync<OperationCanceledException>(); host.Catalog.Items[0].EstimatedMarketValues.Should().BeNull();
        await ((Func<Task>)(() => participant.BackfillAsync(request))).Should().ThrowAsync<InvalidOperationException>();
        participant.Prepare(request); await participant.BackfillAsync(request); host.Catalog.Items[0].AverageEstMarketValue.Should().Be(123);
    }

    [TestCase(false)] [TestCase(true)]
    public async Task OverlappingLoadsPreserveLastCompletingReplacementOrIndependentServerIsolation(bool independent)
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var paths = new IsolatedServerUserDataPaths(directory.Path);
        var a = Request(paths); var b = Request(paths, independent ? AlbionServerLocation.Asia : AlbionServerLocation.Europe);
        var first = Host(a.Scope, "A"); var second = independent ? Host(b.Scope, "A") : first;
        var gates = new[] { new TaskCompletionSource<List<CurrentEstimatedMarketValueDto>>(TaskCreationOptions.RunContinuationsAsynchronously),
            new TaskCompletionSource<List<CurrentEstimatedMarketValueDto>>(TaskCreationOptions.RunContinuationsAsynchronously) }; var reads = 0;
        var participant = new CurrentEstimatedPriceLoadParticipant(paths, request => new(request.Id == a.Id ? first : second, true), _ => "prices", _ => gates[reads++].Task);
        participant.Prepare(a); participant.Prepare(b); var loadingA = participant.LoadAsync(a); var loadingB = participant.LoadAsync(b);
        gates[1].SetResult([Row("A", 20_000)]); await loadingB.WaitAsync(Timeout); await participant.BackfillAsync(b);
        gates[0].SetResult([Row("A", 10_000)]); await loadingA.WaitAsync(Timeout); await participant.BackfillAsync(a);
        first.Catalog.Items[0].AverageEstMarketValue.Should().Be(1); second.Catalog.Items[0].AverageEstMarketValue.Should().Be(independent ? 2 : 1);
        first.Catalog.Items[0].EstimatedMarketValues.Should().BeSameAs(first.Values[0].EstimatedMarketValues);
    }

    [TestCase("missing")] [TestCase("ready")] [TestCase("invalidready")]
    public async Task StagedRecoveryIsSchemaBasedBeforeMappingAndDoesNotResetItemPrices(string condition)
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var paths = new IsolatedServerUserDataPaths(directory.Path); var request = Request(paths); var host = Host(request.Scope, "A");
        await host.LoadAsync(() => Task.FromResult(new List<CurrentEstimatedMarketValueDto> { Row() })); await host.BackfillAsync();
        var previous = host.Values; var assigned = host.Catalog.Items[0].EstimatedMarketValues; var path = Path.Combine(request.Scope.Directory, "prices.json"); Directory.CreateDirectory(request.Scope.Directory);
        File.WriteAllText(path + ".tmp", "incomplete");
        if (condition != "missing")
        {
            File.WriteAllText(path, "[]"); var dto = Row("A", 20_000); if (condition == "invalidready") dto.EstimatedMarketValueDtos![0].Ticks = -1;
            File.WriteAllText(path + ".ready", System.Text.Json.JsonSerializer.Serialize(new[] { dto }));
        }
        var participant = new CurrentEstimatedPriceLoadParticipant(paths, _ => new(host, true), _ => "prices.json", file => Read(file, new())); participant.Prepare(request);
        if (condition == "invalidready")
        {
            await ((Func<Task>)(() => participant.LoadAsync(request))).Should().ThrowAsync<ArgumentOutOfRangeException>();
            host.Values.Should().BeSameAs(previous); participant.IsReady(request).Should().BeFalse(); File.ReadAllText(path).Should().Contain("\"TS\":-1");
        }
        else
        {
            await participant.LoadAsync(request); participant.IsReady(request).Should().BeTrue();
            if (condition == "missing") host.Values.Should().BeEmpty(); else host.Values[0].EstimatedMarketValues![0].IntegerValue.Should().Be(2);
        }
        host.Catalog.Items[0].EstimatedMarketValues.Should().BeSameAs(assigned); File.Exists(path + ".tmp").Should().BeFalse(); File.Exists(path + ".ready").Should().BeFalse(); participant.Abandon(request);
    }
}

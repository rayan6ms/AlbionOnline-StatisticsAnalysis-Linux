using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Items;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Tracking;
using static StatisticsAnalysisTool.Network.Tests.Application.CurrentItemFavoritesContractTests;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class CurrentItemFavoritesLifecycleTests
{
    private static readonly TimeSpan Timeout = CurrentItemFavoritesContractTests.Timeout;
    private static readonly DateTime Now = new(2026, 10, 7, 12, 0, 0, DateTimeKind.Utc);
    private static UserDataLoadRequest Request(IsolatedServerUserDataPaths paths, AlbionServerLocation server = AlbionServerLocation.Europe)
        => new(Guid.NewGuid(), paths.ForServer(server), Now);

    [TestCase("missing")] [TestCase("unready")]
    public void MissingOrUnreadyCatalogBlocksResetBeforeFilenamesOrRead(string condition)
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var paths = new IsolatedServerUserDataPaths(directory.Path);
        var catalog = new CurrentItemUserDataCatalog([Entry("A")]); catalog.Items[0].IsFavorite = true; var calls = 0;
        var participant = new CurrentItemUserDataLoadParticipant(paths, _ => condition == "missing" ? null : new(catalog, false),
            _ => { calls++; return "favorites.json"; }, _ => { calls++; return Task.FromResult<List<string>?>([]); });
        participant.Invoking(x => x.ResetItems(Request(paths))).Should().Throw<IOException>(); calls.Should().Be(0); catalog.Items[0].IsFavorite.Should().BeTrue();
    }

    [TestCase("unknown")] [TestCase("foreign")] [TestCase("id")] [TestCase("nullscope")]
    public async Task ForeignOrInvalidRequestsAreRejectedBeforeAnyCatalogOrRead(string condition)
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var paths = new IsolatedServerUserDataPaths(directory.Path); var calls = 0;
        var participant = new CurrentItemUserDataLoadParticipant(paths, _ => { calls++; return null; }, _ => "favorites.json", _ => Task.FromResult<List<string>?>([]));
        var request = Request(paths); request = condition switch
        { "unknown" => request with { Scope = request.Scope with { Server = AlbionServerLocation.Unknown } },
            "foreign" => request with { Scope = request.Scope with { Directory = directory.Path } },
            "id" => request with { Id = Guid.Empty }, _ => request with { Scope = null! } };
        participant.Invoking(x => x.ResetItems(request)).Should().Throw<ArgumentException>();
        await ((Func<Task>)(() => participant.LoadFavoritesAsync(request))).Should().ThrowAsync<ArgumentException>(); calls.Should().Be(0);
    }

    [Test]
    public async Task ResetOwnershipIsPinnedAndMismatchedRequestCannotConsumeIt()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var paths = new IsolatedServerUserDataPaths(directory.Path);
        var original = new CurrentItemUserDataCatalog([Entry("A")]); var replacement = new CurrentItemUserDataCatalog([Entry("A")]);
        var current = original; var gate = new TaskCompletionSource<List<string>?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var request = Request(paths); var reads = 0;
        var participant = new CurrentItemUserDataLoadParticipant(paths, _ => new(current, true), _ => "favorites.json", path =>
        { path.Should().Be(Path.Combine(request.Scope.Directory, "favorites.json")); reads++; return gate.Task; });
        await ((Func<Task>)(() => participant.LoadFavoritesAsync(request))).Should().ThrowAsync<InvalidOperationException>();
        participant.ResetItems(request); participant.Invoking(x => x.ResetItems(request)).Should().Throw<InvalidOperationException>();
        await ((Func<Task>)(() => participant.LoadFavoritesAsync(request with { NowUtc = Now.AddSeconds(1) }))).Should().ThrowAsync<InvalidOperationException>();
        participant.Abandon(request with { NowUtc = Now.AddSeconds(1) });
        var pending = participant.LoadFavoritesAsync(request); current = replacement; gate.SetResult(["A"]); await pending.WaitAsync(Timeout);
        original.Items[0].IsFavorite.Should().BeTrue(); replacement.Items[0].IsFavorite.Should().BeFalse(); reads.Should().Be(1);
        await ((Func<Task>)(() => participant.LoadFavoritesAsync(request))).Should().ThrowAsync<InvalidOperationException>();
    }

    [TestCase("../escape.json")] [TestCase("/tmp/escape.json")] [TestCase("")] [TestCase(" ")] [TestCase(".")] [TestCase("..")]
    public async Task UnsafeFilenameFailsAfterFavoritesClearWithoutReading(string filename)
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var paths = new IsolatedServerUserDataPaths(directory.Path);
        var catalog = new CurrentItemUserDataCatalog([Entry("A")]); var reads = 0; var request = Request(paths);
        var participant = new CurrentItemUserDataLoadParticipant(paths, _ => new(catalog, true), _ => { catalog.Items[0].IsFavorite.Should().BeFalse(); return filename; },
            _ => { reads++; return Task.FromResult<List<string>?>([]); });
        participant.ResetItems(request); catalog.Items[0].IsFavorite = true;
        await ((Func<Task>)(() => participant.LoadFavoritesAsync(request))).Should().ThrowAsync<ArgumentException>(); reads.Should().Be(0); catalog.Items[0].IsFavorite.Should().BeFalse();
    }

    [TestCase(false)] [TestCase(true)]
    public async Task CancellationAtReadBoundaryDoesNotApplyFavoritesAndRetryRequiresReset(bool duringRead)
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var paths = new IsolatedServerUserDataPaths(directory.Path);
        var catalog = new CurrentItemUserDataCatalog([Entry("A")]); var request = Request(paths); using var cancellation = new CancellationTokenSource(); var reads = 0;
        var participant = new CurrentItemUserDataLoadParticipant(paths, _ => new(catalog, true), _ => "favorites.json", _ =>
        { reads++; cancellation.Cancel(); return Task.FromResult<List<string>?>(["A"]); });
        participant.ResetItems(request); if (!duringRead) cancellation.Cancel();
        await ((Func<Task>)(() => participant.LoadFavoritesAsync(request, cancellation.Token))).Should().ThrowAsync<OperationCanceledException>();
        reads.Should().Be(duringRead ? 1 : 0); catalog.Items[0].IsFavorite.Should().BeFalse();
        await ((Func<Task>)(() => participant.LoadFavoritesAsync(request))).Should().ThrowAsync<InvalidOperationException>();
        participant.ResetItems(request); await participant.LoadFavoritesAsync(request); catalog.Items[0].IsFavorite.Should().BeTrue();
    }

    [Test]
    public async Task AbandonedFailedAttemptCanResetAgainAndReadFailurePreservesResetState()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var paths = new IsolatedServerUserDataPaths(directory.Path);
        var catalog = new CurrentItemUserDataCatalog([Entry("A")]); var request = Request(paths);
        var participant = new CurrentItemUserDataLoadParticipant(paths, _ => new(catalog, true), _ => "favorites.json", _ => throw new IOException("read"));
        participant.ResetItems(request); participant.Abandon(request); participant.ResetItems(request);
        await ((Func<Task>)(() => participant.LoadFavoritesAsync(request))).Should().ThrowAsync<IOException>();
        catalog.Items[0].IsFavorite.Should().BeFalse(); catalog.Items[0].IsAlertSoundEnabled.Should().BeTrue();
        participant.Invoking(x => x.ResetItems(request)).Should().NotThrow(); participant.Abandon(request);
    }

    [TestCase(false)] [TestCase(true)]
    public async Task OverlappingRequestsPreserveSameOwnerInterleavingOrIndependentServerIsolation(bool independent)
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var paths = new IsolatedServerUserDataPaths(directory.Path);
        var firstCatalog = new CurrentItemUserDataCatalog([Entry("A"), Entry("B", 2)]);
        var secondCatalog = independent ? new CurrentItemUserDataCatalog([Entry("A"), Entry("B", 2)]) : firstCatalog;
        var firstRequest = Request(paths); var secondRequest = Request(paths, independent ? AlbionServerLocation.Asia : AlbionServerLocation.Europe);
        var gates = new[] { new TaskCompletionSource<List<string>?>(TaskCreationOptions.RunContinuationsAsynchronously), new TaskCompletionSource<List<string>?>(TaskCreationOptions.RunContinuationsAsynchronously) };
        var read = 0; var participant = new CurrentItemUserDataLoadParticipant(paths, request => new(request.Id == firstRequest.Id ? firstCatalog : secondCatalog, true),
            _ => "favorites.json", _ => gates[read++].Task);
        participant.ResetItems(firstRequest); var first = participant.LoadFavoritesAsync(firstRequest);
        participant.ResetItems(secondRequest); var second = participant.LoadFavoritesAsync(secondRequest);
        gates[1].SetResult(["B"]); await second.WaitAsync(Timeout); gates[0].SetResult(["A"]); await first.WaitAsync(Timeout);
        firstCatalog.Resolve("A")!.IsFavorite.Should().BeTrue(); secondCatalog.Resolve("B")!.IsFavorite.Should().BeTrue();
        firstCatalog.Resolve("B")!.IsFavorite.Should().Be(!independent); secondCatalog.Resolve("A")!.IsFavorite.Should().Be(!independent);
    }
}

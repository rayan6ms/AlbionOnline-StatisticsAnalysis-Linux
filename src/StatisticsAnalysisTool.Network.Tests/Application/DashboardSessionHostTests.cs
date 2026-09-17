using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Tracking;
using static StatisticsAnalysisTool.Network.Tests.Application.DashboardStorageFixtures;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class DashboardSessionHostTests
{
    private static DashboardSessionHost Host(IDashboardSessionRecordStore store,
        Func<TrackingSessionEvent, DashboardStatisticContext?>? context = null, Func<TrackingSessionEvent, bool?>? allowed = null)
        => new(store, context ?? (_ => new(12, 11, 4, 4)), trackingAllowed: allowed);
    private static DashboardSessionRecordStore Store(DirectoryScope directory)
        => new(directory.Path, AlbionServerLocation.Europe);
    private static DateTime Now => Start.AddMinutes(1).UtcDateTime;

    [Test]
    public async Task Host_StoresEightValueKindsWithEventTimeContextAndDeduplicates()
    {
        using var directory = new DirectoryScope();
        var host = Host(Store(directory)); await host.LoadAsync(Now);
        var events = new[] { Join(1) }.Concat(Enum.GetValues<TrackingSessionValueKind>()
            .Select((kind, index) => Value(index + 2, kind: kind))).ToArray();
        await host.ApplyAsync(Snapshot(events), Now);
        var entries = host.Current.Files.Single().Entries;
        entries.Select(x => x.ValueType).Should().Equal(0, 2, 1, 5, 6, 8, 3, 4);
        entries.Should().OnlyContain(x => x.MapType == 12 && x.DungeonMode == 11 && x.ClusterMode == 4 && x.CityFaction == 4);
        entries[0].OccurredAtUtc.Should().Be(Start.AddSeconds(2).UtcDateTime);
        (await host.SaveAsync()).Should().BeTrue();
        await host.ApplyAsync(Snapshot(events), Now);
        host.Current.DirtySessionIds.Should().BeEmpty();
        host.Current.Files.Single().Entries.Should().HaveCount(8);
        host.Current.HasSequenceGap.Should().BeFalse();
    }

    [Test]
    public async Task Host_RestartClosesAtLatestEntryAndDoesNotReplayConsumedValues()
    {
        using var directory = new DirectoryScope();
        var host = Host(Store(directory)); await host.LoadAsync(Now);
        var snapshot = Snapshot(Join(1), Value(2));
        await host.ApplyAsync(snapshot, Now); await host.SaveAsync();
        var originalId = host.Current.ActiveSession!.Id;
        var restarted = Host(Store(directory)); (await restarted.LoadAsync(Now.AddHours(2))).Should().BeTrue();
        restarted.Current.ActiveSession.Should().BeNull();
        restarted.Current.Files.Single().Session.EndedAtUtc.Should().Be(Start.AddSeconds(2).UtcDateTime);
        // Recovery itself is saved before the new host can ingest.
        (await Store(directory).LoadAsync()).Files.Single().Session.EndedAtUtc.Should().Be(Start.AddSeconds(2).UtcDateTime);
        await restarted.ApplyAsync(snapshot, Now.AddHours(2));
        restarted.Current.ActiveSession!.Id.Should().NotBe(originalId);
        restarted.Current.Files.SelectMany(x => x.Entries).Should().ContainSingle();
        await restarted.ApplyAsync(Snapshot(Join(1), Value(2), Value(3)), Now.AddHours(2));
        restarted.Current.Files.Single(x => x.Session.Id == restarted.Current.ActiveSession!.Id).Entries.Should().ContainSingle();
    }

    [Test]
    public async Task Host_RestartBeforeFirstSnapshotKeepsUnknownBaselineAndResumeIntentDurably()
    {
        using var directory = new DirectoryScope();
        var file = File();
        System.IO.File.WriteAllText(Path.Combine(directory.Path,
            DashboardSessionRecordCodec.GetFileName(file.Session.Id, file.Session.StartedAtUtc)), DashboardSessionRecordCodec.Serialize(file));
        await Host(Store(directory)).LoadAsync(Now);
        var intermediate = await Store(directory).LoadAsync();
        intermediate.State!.NeedsReplayBaseline.Should().BeTrue();
        intermediate.State.ResumeAfterRecovery.Should().NotBeNull();
        var restarted = Host(Store(directory)); await restarted.LoadAsync(Now);
        await restarted.ApplyAsync(Snapshot(Join(1), Value(2)), Now);
        restarted.Current.Files.SelectMany(x => x.Entries).Should().ContainSingle();
        restarted.Current.ActiveSession.Should().NotBeNull();
        restarted.Current.HasSequenceGap.Should().BeTrue();
        restarted.Current.HasIncompleteIdentity.Should().BeTrue();
        await restarted.SaveAsync();
        (await Store(directory).LoadAsync()).State!.NeedsReplayBaseline.Should().BeFalse();
    }

    [Test]
    public async Task Host_StaleOrIncompleteFirstSnapshotDoesNotConsumeRestartResumeIntent()
    {
        using var directory = new DirectoryScope();
        var host = Host(Store(directory)); await host.LoadAsync(Now);
        await host.ApplyAsync(Snapshot(Join(1), Value(2)), Now); await host.SaveAsync();
        var restarted = Host(Store(directory)); await restarted.LoadAsync(Now);
        await restarted.ApplyAsync(Snapshot(Join(1)) with { CaptureStartedAt = Start.AddHours(-1) }, Now);
        await restarted.ApplyAsync(Snapshot(Join(1)) with { LatestSessionEventSequence = null }, Now);
        restarted.Current.ActiveSession.Should().BeNull();
        await restarted.ApplyAsync(Snapshot(Join(1), Value(2), Value(3)), Now);
        restarted.Current.ActiveSession.Should().NotBeNull();
        restarted.Current.Files.SelectMany(x => x.Entries).Should().HaveCount(2);
    }

    [Test]
    public async Task Host_UnseenJoinAfterRestartOwnsNewSessionWithoutSpuriousMapReset()
    {
        using var directory = new DirectoryScope();
        var host = Host(Store(directory)); await host.LoadAsync(Now);
        await host.ApplyAsync(Snapshot(Join(1), Value(2)), Now); await host.SaveAsync();
        var restarted = Host(Store(directory)); await restarted.LoadAsync(Now);
        await restarted.ApplyAsync(Snapshot(Join(1), Value(2), Join(3), Value(4)), Now, resetOnMapChange: true);
        restarted.Current.Files.Should().HaveCount(2);
        restarted.Current.ActiveSession!.StartedAtUtc.Should().Be(Start.AddSeconds(3).UtcDateTime);
        restarted.Current.Files.SelectMany(x => x.Entries).Should().HaveCount(2);
    }

    [Test]
    public async Task Host_ResetAndDeletionStayDeletedAfterRestartAndRetainedReplay()
    {
        using var directory = new DirectoryScope();
        var host = Host(Store(directory)); await host.LoadAsync(Now);
        var snapshot = Snapshot(Join(1, Bob), Value(2, Bob), Join(3), Value(4));
        await host.ApplyAsync(snapshot, Now); await host.SaveAsync();
        var oldActive = host.Current.ActiveSession!.Id;
        var oldClosed = host.Current.Files.Single(x => x.Session.CharacterName == "Bob").Session.Id;
        (await host.DeleteAsync(oldActive)).Should().BeFalse();
        (await host.DeleteAsync(Guid.Empty)).Should().BeFalse();
        await host.SelectAsync(oldActive);
        (await host.ResetAsync(Now)).Should().BeTrue();
        host.Current.SelectedSessionId.Should().BeNull();
        host.Current.Files.Should().NotContain(x => x.Session.Id == oldActive);
        (await host.DeleteAsync(oldClosed)).Should().BeTrue();
        var restarted = Host(Store(directory)); await restarted.LoadAsync(Now);
        await restarted.ApplyAsync(snapshot, Now);
        restarted.Current.Files.Should().NotContain(x => x.Session.Id == oldActive || x.Session.Id == oldClosed);
        restarted.Current.Files.SelectMany(x => x.Entries).Should().BeEmpty();
        (await Store(directory).LoadAsync()).State!.Replay.LastSequence.Should().Be(4);
    }

    [Test]
    public async Task Host_UnseenValuesBeforeCharacterSwitchUseFrozenIdentityAfterRestart()
    {
        using var directory = new DirectoryScope();
        var host = Host(Store(directory)); await host.LoadAsync(Now);
        await host.ApplyAsync(Snapshot(Join(1), Value(2)), Now); await host.SaveAsync();
        var restarted = Host(Store(directory)); await restarted.LoadAsync(Now);
        await restarted.ApplyAsync(Snapshot(Join(1), Value(2), Value(3), Join(4, Bob), Value(5, Bob)), Now);
        restarted.Current.Files.Should().HaveCount(3);
        restarted.Current.Files.SelectMany(x => x.Entries).Should().HaveCount(3);
        restarted.Current.Files.Where(x => x.Session.CharacterName == "Alice").SelectMany(x => x.Entries).Should().HaveCount(2);
        restarted.Current.HasIncompleteIdentity.Should().BeFalse();
    }

    [Test]
    public async Task Host_ClassifierFailureDoesNotConsumeEventsOrPartiallyMutateSessions()
    {
        using var directory = new DirectoryScope();
        var fail = true;
        var host = Host(Store(directory), _ => fail ? throw new InvalidOperationException("fixture") : new(1, 1, 1));
        await host.LoadAsync(Now);
        await ((Func<Task>) (async () => await host.ApplyAsync(Snapshot(Join(1), Value(2)), Now)))
            .Should().ThrowAsync<InvalidOperationException>();
        host.Current.Files.Should().BeEmpty();
        fail = false;
        await host.ApplyAsync(Snapshot(Join(1), Value(2)), Now);
        host.Current.Files.Should().ContainSingle().Which.Entries.Should().ContainSingle();
    }

    [Test]
    public async Task Host_CancelledSaveKeepsDirtyVersionAndAllowsRetry()
    {
        using var directory = new DirectoryScope();
        var store = new ControlledStore(Store(directory)); var host = Host(store); await host.LoadAsync(Now);
        await host.ApplyAsync(Snapshot(Join(1), Value(2)), Now);
        store.BlockNext = true;
        using var cancellation = new CancellationTokenSource();
        var save = host.SaveAsync(cancellation.Token);
        await store.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        cancellation.Cancel();
        await ((Func<Task>) (async () => await save)).Should().ThrowAsync<OperationCanceledException>();
        host.Current.DirtySessionIds.Should().ContainSingle();
        (await host.SaveAsync()).Should().BeTrue();
        host.Current.DirtySessionIds.Should().BeEmpty();
    }

    [Test]
    public async Task Host_SelectionIncludesEmptySessionsAndPersistsThenFallsBackOnDeletion()
    {
        using var directory = new DirectoryScope();
        var host = Host(Store(directory)); await host.LoadAsync(Now);
        await host.ApplyAsync(Snapshot(Join(1), Join(2, Bob)), Now);
        var old = host.Current.Files.First().Session.Id;
        host.Current.Choices.Select(x => x.Session?.CharacterName).Should().Equal(null, "Bob", "Alice");
        host.Current.Choices.Select(x => x.CanDelete).Should().Equal(false, false, true);
        (await host.SelectAsync(Guid.NewGuid())).Should().BeFalse();
        (await host.SelectAsync(old)).Should().BeTrue(); await host.SaveAsync();
        var restarted = Host(Store(directory)); await restarted.LoadAsync(Now);
        restarted.Current.SelectedSessionId.Should().Be(old);
        await restarted.DeleteAsync(old);
        restarted.Current.SelectedSessionId.Should().BeNull();
        (await Store(directory).LoadAsync()).State!.SelectedSessionId.Should().BeNull();
    }

    [Test]
    public async Task Host_InvalidStoredSelectionFallsBackToAll()
    {
        using var directory = new DirectoryScope();
        await Store(directory).CommitAsync([], State() with { SelectedSessionId = Guid.NewGuid() }, Guid.Empty);
        var host = Host(Store(directory)); await host.LoadAsync(Now);
        host.Current.SelectedSessionId.Should().BeNull();
    }

    [Test]
    public async Task Host_DeletingOtherHistoryPreservesPendingRestartResume()
    {
        using var directory = new DirectoryScope();
        var host = Host(Store(directory)); await host.LoadAsync(Now);
        await host.ApplyAsync(Snapshot(Join(1, Bob), Value(2, Bob), Join(3), Value(4)), Now); await host.SaveAsync();
        var old = host.Current.Files.First().Session.Id;
        var restarted = Host(Store(directory)); await restarted.LoadAsync(Now);
        (await restarted.DeleteAsync(old)).Should().BeTrue();
        (await Store(directory).LoadAsync()).State!.ResumeAfterRecovery!.CharacterName.Should().Be("Alice");
        await restarted.ApplyAsync(Snapshot(Join(1, Bob), Value(2, Bob), Join(3), Value(4), Value(5)), Now);
        restarted.Current.ActiveSession!.CharacterName.Should().Be("Alice");
        restarted.Current.Files.SelectMany(x => x.Entries).Should().HaveCount(2);
    }

    [Test]
    public async Task Host_RetentionUsesStrictUtcDateCutoffAndRunsAgainOnNextDay()
    {
        using var directory = new DirectoryScope();
        var now = Start.UtcDateTime;
        var cutoff = now.Date.AddDays(-365);
        var expired = File(start: cutoff.AddDays(-1), end: cutoff.AddTicks(-1)) with { Entries = [] };
        var boundary = File(start: cutoff.AddDays(-1), end: cutoff) with
        { Entries = [new() { SessionId = Guid.Empty }] };
        boundary = boundary with { Entries = [new() { SessionId = boundary.Session.Id, OccurredAtUtc = cutoff, Value = 5 }] };
        await Store(directory).CommitAsync([expired, boundary], State(expired, boundary), Guid.Empty);
        var host = Host(Store(directory)); await host.LoadAsync(now, -365);
        host.Current.Files.Should().ContainSingle().Which.Entries.Should().ContainSingle();
        await host.ApplyAsync(Snapshot(Join(3)), now);
        var active = host.Current.ActiveSession!.Id;
        await host.ApplyAsync(Snapshot(Join(3)), now.Date.AddDays(1));
        host.Current.Files.Should().ContainSingle().Which.Session.Id.Should().Be(active);
    }

    [Test]
    public async Task Host_MainCharacterFilterAndMissingContextNeverInventEntryClassifications()
    {
        using var directory = new DirectoryScope();
        var host = Host(Store(directory), evt => evt.Sequence == 4 ? null : new(0, 0, 0), allowed: evt => evt.Sequence == 4); await host.LoadAsync(Now);
        await host.ApplyAsync(Snapshot(Join(1), Value(2), Join(3, Bob), Value(4, Bob)), Now, mainTrackingCharacterName: "Bob");
        host.Current.Files.SelectMany(x => x.Entries).Should().BeEmpty();
        host.Current.HasIncompleteContext.Should().BeTrue();
        await host.SaveAsync();
        var restarted = Host(Store(directory)); await restarted.LoadAsync(Now);
        restarted.Current.HasIncompleteContext.Should().BeTrue();
    }

    [Test]
    public async Task Host_ForeignServerJoinEndsScopedSessionButForeignValuesNeverEnterIt()
    {
        using var directory = new DirectoryScope();
        var host = Host(Store(directory)); await host.LoadAsync(Now);
        var asia = Alice with { Server = AlbionServerLocation.Asia };
        await host.ApplyAsync(Snapshot(Join(1), Value(2), Join(3, asia), Value(4, asia), Join(5), Value(6)), Now);
        host.Current.Files.Should().HaveCount(2).And.OnlyContain(x => x.Session.ServerLocation == AlbionServerLocation.Europe);
        host.Current.Files.SelectMany(x => x.Entries).Should().HaveCount(2);
        host.Current.Files.First().Session.EndedAtUtc.Should().Be(Start.AddSeconds(3).UtcDateTime);
        host.Current.HasSequenceGap.Should().BeFalse();
        await host.SaveAsync();
    }

    [Test]
    public async Task Host_FailedRecoveryBlocksIngestionAndAllowsRetry()
    {
        using var directory = new DirectoryScope();
        var store = new ControlledStore(Store(directory)) { FailNext = true };
        var host = Host(store);
        (await host.LoadAsync(Now)).Should().BeFalse();
        await ((Func<Task>) (async () => await host.ApplyAsync(Snapshot(Join(1)), Now)))
            .Should().ThrowAsync<InvalidOperationException>();
        (await host.LoadAsync(Now)).Should().BeTrue();
        await host.ApplyAsync(Snapshot(Join(1)), Now);
        host.Current.ActiveSession.Should().NotBeNull();
    }

    [TestCase("reset")]
    [TestCase("delete")]
    [TestCase("end")]
    [TestCase("map")]
    public async Task Host_FailedDestructiveCommandKeepsMemoryAndReplayPosition(string command)
    {
        using var directory = new DirectoryScope();
        var store = new ControlledStore(Store(directory));
        var host = Host(store); await host.LoadAsync(Now);
        await host.ApplyAsync(Snapshot(Join(1, Bob), Value(2, Bob), Join(3), Value(4)), Now); await host.SaveAsync();
        var before = host.Current;
        store.FailNext = true;
        switch (command)
        {
            case "reset": (await host.ResetAsync(Now)).Should().BeFalse(); break;
            case "delete": (await host.DeleteAsync(before.Files.First().Session.Id)).Should().BeFalse(); break;
            case "end": (await host.EndAsync(Now)).Should().BeFalse(); break;
            case "map": await host.ApplyAsync(Snapshot(Join(5), Value(6)), Now, resetOnMapChange: true); break;
        }
        host.Current.Files.Should().BeEquivalentTo(before.Files);
        host.Current.ActiveSession.Should().Be(before.ActiveSession);
        host.Current.Error.Should().Be("fixture failure");
        if (command == "map")
        {
            await host.ApplyAsync(Snapshot(Join(5), Value(6)), Now, resetOnMapChange: true);
            host.Current.ActiveSession!.Id.Should().NotBe(before.ActiveSession!.Id);
            host.Current.Files.SelectMany(x => x.Entries).Should().HaveCount(2);
        }
    }

    [Test]
    public async Task Host_NewEventsDuringSaveKeepNewVersionDirtyAndSaveTheLaterCursor()
    {
        using var directory = new DirectoryScope();
        var store = new ControlledStore(Store(directory));
        var host = Host(store); await host.LoadAsync(Now);
        await host.ApplyAsync(Snapshot(Join(1), Value(2)), Now);
        store.BlockNext = true;
        var save = host.SaveAsync();
        try
        {
            await store.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await host.ApplyAsync(Snapshot(Join(1), Value(2), Value(3)), Now);
            await host.SelectAsync(host.Current.ActiveSession!.Id);
        }
        finally { store.Release.TrySetResult(); }
        (await save).Should().BeTrue();
        host.Current.DirtySessionIds.Should().ContainSingle();
        (await Store(directory).LoadAsync()).Files.Single().Entries.Should().ContainSingle();
        (await host.SaveAsync()).Should().BeTrue();
        host.Current.DirtySessionIds.Should().BeEmpty();
        var durable = await Store(directory).LoadAsync();
        durable.Files.Single().Entries.Should().HaveCount(2);
        durable.State!.Replay.LastSequence.Should().Be(3);
        durable.State.SelectedSessionId.Should().Be(host.Current.ActiveSession!.Id);
    }

    [Test]
    public async Task Host_ResetWaitsForInFlightSaveAndCannotBeUndoneByIt()
    {
        using var directory = new DirectoryScope();
        var store = new ControlledStore(Store(directory));
        var host = Host(store); await host.LoadAsync(Now);
        await host.ApplyAsync(Snapshot(Join(1), Value(2)), Now);
        var deleted = host.Current.ActiveSession!.Id;
        store.BlockNext = true; var save = host.SaveAsync();
        await store.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var reset = host.ResetAsync(Now);
        reset.IsCompleted.Should().BeFalse();
        store.Release.TrySetResult();
        (await save).Should().BeTrue(); (await reset).Should().BeTrue();
        (await Store(directory).LoadAsync()).Files.Should().ContainSingle().Which.Session.Id.Should().NotBe(deleted);
    }

    [Test]
    public async Task Host_FailedSaveRemainsDirtyAndReturnedSnapshotsCannotMutateOwnedRecords()
    {
        using var directory = new DirectoryScope();
        var store = new ControlledStore(Store(directory)); var host = Host(store); await host.LoadAsync(Now);
        await host.ApplyAsync(Snapshot(Join(1), Value(2)), Now);
        var returned = host.Current; ((DashboardSessionRecordFile[]) returned.Files)[0] = File();
        host.Current.ActiveSession!.CharacterName.Should().Be("Alice");
        store.FailNext = true; (await host.SaveAsync()).Should().BeFalse();
        host.Current.DirtySessionIds.Should().ContainSingle();
        (await host.SaveAsync()).Should().BeTrue();
        host.Current.DirtySessionIds.Should().BeEmpty();
    }

    private sealed class ControlledStore(IDashboardSessionRecordStore inner) : IDashboardSessionRecordStore
    {
        public AlbionServerLocation Server => inner.Server;
        internal bool FailNext { get; set; }
        internal bool BlockNext { get; set; }
        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<DashboardSessionStoreLoadResult> LoadAsync(CancellationToken cancellationToken = default)
            => inner.LoadAsync(cancellationToken);
        public async Task<DashboardSessionStoreWriteResult> CommitAsync(IReadOnlyList<DashboardSessionRecordFile> files,
            DashboardReplayStorageState state, Guid expectedRevision, CancellationToken cancellationToken = default)
        {
            if (FailNext) { FailNext = false; return new(false, "fixture failure"); }
            if (BlockNext)
            {
                BlockNext = false; Entered.TrySetResult();
                await Release.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
            }
            return await inner.CommitAsync(files, state, expectedRevision, cancellationToken);
        }
    }
}

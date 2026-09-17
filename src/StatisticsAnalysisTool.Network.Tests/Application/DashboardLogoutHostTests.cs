using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Tracking;
using static StatisticsAnalysisTool.Network.Tests.Application.CharacterCaptureFixtures;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class DashboardLogoutHostTests
{
    private static DashboardSessionHost Host(IDashboardSessionRecordStore store) => new(store, _ => new(0, 0, 0));
    private static DashboardSessionRecordStore Store(DashboardStorageFixtures.DirectoryScope directory)
        => new(directory.Path, AlbionServerLocation.Europe);

    [Test]
    public async Task Host_ConfirmedLogoutPersistsBeforeReturnAndStaleCurrentPlayerCannotResumeAfterRestart()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope();
        var fixture = new CharacterCaptureFixtures(); fixture.Join(); fixture.Value();
        var host = Host(Store(directory)); await host.LoadAsync(Start.UtcDateTime);
        await host.ApplyAsync(fixture.Snapshot(), Start.UtcDateTime);
        var start = fixture.LogoutStart(); fixture.Accumulator.AdvanceCharacterLifecycle(start.AddSeconds(8));
        await host.ApplyAsync(fixture.Snapshot(), start.AddSeconds(8).UtcDateTime);
        host.Current.ActiveSession.Should().BeNull();
        var durable = await Store(directory).LoadAsync();
        durable.Files.Should().ContainSingle().Which.Session.EndedAtUtc.Should().Be(start.AddSeconds(8).UtcDateTime);
        durable.State!.Replay.LatestCharacterLifecycleEvent!.Kind.Should().Be(TrackingCharacterLifecycleKind.LogoutConfirmed);
        durable.State.ResumeAfterRecovery.Should().BeNull();
        var restarted = Host(Store(directory)); await restarted.LoadAsync(start.AddMinutes(1).UtcDateTime);
        await restarted.ApplyAsync(fixture.Snapshot(), start.AddMinutes(1).UtcDateTime);
        restarted.Current.ActiveSession.Should().BeNull(); restarted.Current.Files.Should().ContainSingle();
        fixture.Join(); fixture.Value(); await restarted.ApplyAsync(fixture.Snapshot(), start.AddMinutes(1).UtcDateTime);
        restarted.Current.Files.Should().HaveCount(2);
    }

    [Test]
    public async Task Host_LogoutReceivedAfterDesktopRestartClearsPendingResumeWithoutCreatingAnEmptySession()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope();
        var fixture = new CharacterCaptureFixtures(); fixture.Join(); fixture.Value();
        var host = Host(Store(directory)); await host.LoadAsync(Start.UtcDateTime);
        await host.ApplyAsync(fixture.Snapshot(), Start.UtcDateTime); await host.SaveAsync();
        var logout = fixture.LogoutStart(); fixture.Accumulator.AdvanceCharacterLifecycle(logout.AddSeconds(8));
        var restarted = Host(Store(directory)); await restarted.LoadAsync(logout.AddSeconds(10).UtcDateTime);
        await restarted.ApplyAsync(fixture.Snapshot(), logout.AddSeconds(10).UtcDateTime);
        restarted.Current.Files.Should().ContainSingle(); restarted.Current.ActiveSession.Should().BeNull();
        (await Store(directory).LoadAsync()).State!.ResumeAfterRecovery.Should().BeNull();
    }

    [Test]
    public async Task Host_FailedLogoutWritePreservesActiveStateAndCursorUntilRetrySucceeds()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope();
        var wrapper = new FailingStore(Store(directory));
        var fixture = new CharacterCaptureFixtures(); fixture.Join(); fixture.Value();
        var host = Host(wrapper); await host.LoadAsync(Start.UtcDateTime);
        await host.ApplyAsync(fixture.Snapshot(), Start.UtcDateTime); await host.SaveAsync();
        var active = host.Current.ActiveSession!;
        var logout = fixture.LogoutStart(); fixture.Accumulator.AdvanceCharacterLifecycle(logout.AddSeconds(8));
        wrapper.Fail = true;
        await host.ApplyAsync(fixture.Snapshot(), logout.UtcDateTime);
        host.Current.ActiveSession.Should().Be(active); host.Current.Error.Should().Be("fixture failure");
        (await Store(directory).LoadAsync()).State!.Replay.LastCharacterLifecycleSequence.Should().Be(1);
        wrapper.Fail = false;
        await host.ApplyAsync(fixture.Snapshot(), logout.UtcDateTime);
        host.Current.ActiveSession.Should().BeNull();
        (await Store(directory).LoadAsync()).State!.Replay.LastCharacterLifecycleSequence.Should().Be(2);
    }

    [Test]
    public async Task Host_UnknownImportedBaselineSuppressesOldValuesAndHonorsRetainedLogout()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope();
        var file = DashboardStorageFixtures.File();
        System.IO.File.WriteAllText(Path.Combine(directory.Path, DashboardSessionRecordCodec.GetFileName(file.Session.Id, file.Session.StartedAtUtc)), DashboardSessionRecordCodec.Serialize(file));
        var fixture = new CharacterCaptureFixtures(); fixture.Join(); fixture.Value();
        var logout = fixture.LogoutStart(); fixture.Accumulator.AdvanceCharacterLifecycle(logout.AddSeconds(8));
        var host = Host(Store(directory)); await host.LoadAsync(Start.UtcDateTime);
        await host.ApplyAsync(fixture.Snapshot(), logout.UtcDateTime); await host.SaveAsync();
        host.Current.Files.Should().ContainSingle().Which.Entries.Should().ContainSingle();
        host.Current.ActiveSession.Should().BeNull(); host.Current.HasSequenceGap.Should().BeTrue();
        (await Store(directory).LoadAsync()).State!.Replay.LastCaptureSequence.Should().Be(fixture.Snapshot().LatestCaptureSequence);
    }

    [Test]
    public async Task Host_LogoutFromANewCaptureWaitsForAnOlderSaveEvenWithASmallerLifecycleSequence()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope();
        var store = new BlockingStore(Store(directory));
        var host = Host(store); await host.LoadAsync(Start.UtcDateTime);
        var first = new CharacterCaptureFixtures(); first.Join(); first.Join(); first.Join(); first.Value();
        await host.ApplyAsync(first.Snapshot(), Start.UtcDateTime);
        var active = host.Current.ActiveSession!.Id;
        store.BlockNext = true;
        var save = host.SaveAsync();
        await store.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var next = new CharacterCaptureFixtures { CaptureStartedAt = Start.AddMinutes(1) };
        next.Join(); next.Value(); var logout = next.LogoutStart(); next.Accumulator.AdvanceCharacterLifecycle(logout.AddSeconds(8));
        var apply = host.ApplyAsync(next.Snapshot(), Start.AddMinutes(1).UtcDateTime);
        // The synchronous prefix must stop at the persistence semaphore.
        var blocked = !apply.IsCompleted;
        var preserved = host.Current.ActiveSession?.Id == active;
        store.Release.TrySetResult();
        (await save).Should().BeTrue(); await apply;
        blocked.Should().BeTrue(); preserved.Should().BeTrue();
        host.Current.ActiveSession.Should().BeNull(); host.Current.Error.Should().BeNull();
        var durable = await Store(directory).LoadAsync();
        durable.State!.Replay.CaptureStartedAt.Should().Be(next.CaptureStartedAt);
        durable.State.Replay.LastCharacterLifecycleSequence.Should().Be(2);
        durable.Files.Should().ContainSingle().Which.Entries.Should().HaveCount(2);
    }

    private sealed class BlockingStore(IDashboardSessionRecordStore inner) : IDashboardSessionRecordStore
    {
        public bool BlockNext { get; set; }
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public AlbionServerLocation Server => inner.Server;
        public Task<DashboardSessionStoreLoadResult> LoadAsync(CancellationToken cancellationToken = default) => inner.LoadAsync(cancellationToken);
        public async Task<DashboardSessionStoreWriteResult> CommitAsync(IReadOnlyList<DashboardSessionRecordFile> files,
            DashboardReplayStorageState state, Guid expectedRevision, CancellationToken cancellationToken = default)
        {
            if (BlockNext)
            {
                BlockNext = false; Entered.TrySetResult();
                await Release.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
            }
            return await inner.CommitAsync(files, state, expectedRevision, cancellationToken);
        }
    }

    private sealed class FailingStore(IDashboardSessionRecordStore inner) : IDashboardSessionRecordStore
    {
        public bool Fail { get; set; }
        public AlbionServerLocation Server => inner.Server;
        public Task<DashboardSessionStoreLoadResult> LoadAsync(CancellationToken cancellationToken = default) => inner.LoadAsync(cancellationToken);
        public Task<DashboardSessionStoreWriteResult> CommitAsync(IReadOnlyList<DashboardSessionRecordFile> files,
            DashboardReplayStorageState state, Guid expectedRevision, CancellationToken cancellationToken = default)
            => Fail ? Task.FromResult(new DashboardSessionStoreWriteResult(false, "fixture failure"))
                : inner.CommitAsync(files, state, expectedRevision, cancellationToken);
    }
}

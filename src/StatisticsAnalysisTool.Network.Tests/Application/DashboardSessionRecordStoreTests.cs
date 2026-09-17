using System.Text.Json;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Tracking;
using static StatisticsAnalysisTool.Network.Tests.Application.DashboardStorageFixtures;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class DashboardSessionRecordStoreTests
{
    private const string StateName = "dashboard-replay-v1.json";
    private const string JournalName = "dashboard-transaction-v1.json";
    private static DashboardSessionRecordStore Store(DirectoryScope directory)
        => new(directory.Path, AlbionServerLocation.Europe);
    private static string Name(DashboardSessionRecordFile file)
        => DashboardSessionRecordCodec.GetFileName(file.Session.Id, file.Session.StartedAtUtc);
    private static void Write(DirectoryScope directory, DashboardSessionRecordFile file, string? suffix = null)
        => System.IO.File.WriteAllText(Path.Combine(directory.Path, Name(file) + suffix), DashboardSessionRecordCodec.Serialize(file));

    [Test]
    public async Task Store_SavesWindowsFilesAndCheckpointWithPrivatePermissions()
    {
        using var directory = new DirectoryScope();
        var file = File();
        var state = State(file) with { SelectedSessionId = file.Session.Id };
        var store = Store(directory);
        (await store.CommitAsync([file], state, Guid.Empty)).Succeeded.Should().BeTrue();
        var loaded = await Store(directory).LoadAsync();
        loaded.Error.Should().BeNull();
        loaded.Files.Should().BeEquivalentTo(new[] { file });
        loaded.State!.Revision.Should().Be(state.Revision);
        loaded.State.SelectedSessionId.Should().Be(file.Session.Id);
        loaded.State.RecordHashes.Should().ContainKey(file.Session.Id);
        System.IO.File.Exists(Path.Combine(directory.Path, JournalName)).Should().BeFalse();
        if (OperatingSystem.IsLinux())
        {
            System.IO.File.GetUnixFileMode(directory.Path).Should().Be(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            System.IO.File.GetUnixFileMode(Path.Combine(directory.Path, Name(file))).Should().Be(UnixFileMode.UserRead | UnixFileMode.UserWrite);
            System.IO.File.GetUnixFileMode(Path.Combine(directory.Path, StateName)).Should().Be(UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    [Test]
    public async Task Store_DuplicateIdsFollowWindowsSortedFilenamePrecedenceAndCollapseOnSave()
    {
        using var directory = new DirectoryScope();
        var first = File();
        var last = File(first.Session.Id, Start.AddHours(1).UtcDateTime, value: 25);
        Write(directory, last); Write(directory, first);
        var loaded = await Store(directory).LoadAsync();
        loaded.Files.Should().ContainSingle().Which.Should().BeEquivalentTo(last);
        (await Store(directory).CommitAsync(loaded.Files, State(last), Guid.Empty)).Succeeded.Should().BeTrue();
        Directory.GetFiles(directory.Path, "statistics-*.json").Should().ContainSingle().Which.Should().EndWith(Name(last));
    }

    [Test]
    public async Task Store_RecoversCompletedReadyButLeavesUncommittedAndLegacyFilesIntact()
    {
        using var directory = new DirectoryScope();
        var file = File(); Write(directory, file, ".ready");
        System.IO.File.WriteAllText(Path.Combine(directory.Path, Name(file) + ".tmp"), "incomplete");
        foreach (var legacy in new[] { "Stats.json", "dashboard-statistics.json", "gathering.json" })
            System.IO.File.WriteAllText(Path.Combine(directory.Path, legacy), "legacy");
        var loaded = await Store(directory).LoadAsync();
        loaded.Error.Should().BeNull();
        loaded.Files.Should().ContainSingle();
        System.IO.File.Exists(Path.Combine(directory.Path, Name(file) + ".ready")).Should().BeFalse();
        (await Store(directory).CommitAsync([], State(), Guid.Empty)).Succeeded.Should().BeTrue();
        System.IO.File.Exists(Path.Combine(directory.Path, Name(file))).Should().BeFalse();
        System.IO.File.ReadAllText(Path.Combine(directory.Path, Name(file) + ".tmp")).Should().Be("incomplete");
        foreach (var legacy in new[] { "Stats.json", "dashboard-statistics.json", "gathering.json" })
            System.IO.File.ReadAllText(Path.Combine(directory.Path, legacy)).Should().Be("legacy");
        (await Store(directory).LoadAsync()).Files.Should().BeEmpty();
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task Store_PreservesMalformedPrimaryAndReadyAndRefusesWrites(bool ready)
    {
        using var directory = new DirectoryScope();
        var file = File(); Write(directory, file);
        var path = Path.Combine(directory.Path, Name(file) + (ready ? ".ready" : ""));
        System.IO.File.WriteAllText(path, "{broken");
        (await Store(directory).LoadAsync()).Error.Should().NotBeNull();
        (await Store(directory).CommitAsync([], State(), Guid.Empty)).Succeeded.Should().BeFalse();
        System.IO.File.ReadAllText(path).Should().Be("{broken");
        System.IO.File.Exists(Path.Combine(directory.Path, StateName)).Should().BeFalse();
    }

    [Test]
    public async Task Store_ValidReadyTakesWindowsPrecedenceOverInvalidPrimary()
    {
        using var directory = new DirectoryScope();
        var file = File(); Write(directory, file, ".ready");
        System.IO.File.WriteAllText(Path.Combine(directory.Path, Name(file)), "{broken");
        var result = await Store(directory).LoadAsync();
        result.Error.Should().BeNull();
        result.Files.Should().ContainSingle().Which.Should().BeEquivalentTo(file);
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task Store_CheckpointBlocksValidExternalEditsAndMissingFiles(bool missing)
    {
        using var directory = new DirectoryScope();
        var file = File(); var state = State(file);
        (await Store(directory).CommitAsync([file], state, Guid.Empty)).Succeeded.Should().BeTrue();
        if (missing) System.IO.File.Delete(Path.Combine(directory.Path, Name(file)));
        else Write(directory, file with { Entries = [] });
        var before = System.IO.File.ReadAllText(Path.Combine(directory.Path, StateName));
        (await Store(directory).LoadAsync()).Error.Should().Contain("checkpoint");
        (await Store(directory).CommitAsync([], State(), state.Revision)).Succeeded.Should().BeFalse();
        System.IO.File.ReadAllText(Path.Combine(directory.Path, StateName)).Should().Be(before);
    }

    [Test]
    public async Task Store_DoesNotPromoteReadyWhenItConflictsWithTheDurableCheckpoint()
    {
        using var directory = new DirectoryScope();
        var file = File(); var state = State(file);
        await Store(directory).CommitAsync([file], state, Guid.Empty);
        Write(directory, file with { Entries = [] }, ".ready");
        var before = System.IO.File.ReadAllText(Path.Combine(directory.Path, Name(file)));
        (await Store(directory).LoadAsync()).Error.Should().NotBeNull();
        System.IO.File.ReadAllText(Path.Combine(directory.Path, Name(file))).Should().Be(before);
        System.IO.File.Exists(Path.Combine(directory.Path, Name(file) + ".ready")).Should().BeTrue();
    }

    [Test]
    public async Task Store_RejectsStaleWriterAndIncompatibleInputWithoutMutatingFiles()
    {
        using var directory = new DirectoryScope();
        var file = File(); var state = State(file);
        await Store(directory).CommitAsync([file], state, Guid.Empty);
        (await Store(directory).CommitAsync([], State(), Guid.Empty)).Error.Should().Contain("reload");
        (await Store(directory).CommitAsync([null!], State(), state.Revision)).Succeeded.Should().BeFalse();
        (await Store(directory).CommitAsync([file, file], State(file), state.Revision)).Succeeded.Should().BeFalse();
        (await Store(directory).CommitAsync([file], state, state.Revision)).Succeeded.Should().BeFalse();
        (await Store(directory).CommitAsync([file], State(file) with { Version = 2 }, state.Revision)).Succeeded.Should().BeFalse();
        (await Store(directory).CommitAsync([file], State(file) with { Replay = state.Replay with { LastSequence = -1 } }, state.Revision)).Succeeded.Should().BeFalse();
        (await Store(directory).LoadAsync()).Files.Should().ContainSingle().Which.Should().BeEquivalentTo(file);
    }

    [Test]
    public async Task Store_RefusesForeignServerAndFilenameIdentityMismatch()
    {
        using var directory = new DirectoryScope();
        var file = File(); Write(directory, file);
        (await new DashboardSessionRecordStore(directory.Path, AlbionServerLocation.Asia).LoadAsync()).Error.Should().Contain("server");
        System.IO.File.Move(Path.Combine(directory.Path, Name(file)), Path.Combine(directory.Path, $"statistics-{Guid.NewGuid():N}-20261006-120000.json"));
        (await Store(directory).LoadAsync()).Error.Should().Contain("name");
    }

    [Test]
    public async Task Store_InterruptedTransactionRestoresAllOriginalsAndRemovesNewFiles()
    {
        using var directory = new DirectoryScope();
        var original = File(); var state = State(original);
        await Store(directory).CommitAsync([original], state, Guid.Empty);
        var created = File();
        var originals = new Dictionary<string, byte[]?>
        {
            [Name(original)] = System.IO.File.ReadAllBytes(Path.Combine(directory.Path, Name(original))),
            [Name(created)] = null,
            [StateName] = System.IO.File.ReadAllBytes(Path.Combine(directory.Path, StateName))
        };
        // Emulate a process exit after one deletion and one replacement, before the marker.
        System.IO.File.Delete(Path.Combine(directory.Path, Name(original)));
        Write(directory, created);
        System.IO.File.WriteAllText(Path.Combine(directory.Path, JournalName), JsonSerializer.Serialize(new { Revision = Guid.NewGuid(), Originals = originals }));
        var recovered = await Store(directory).LoadAsync();
        recovered.Error.Should().BeNull();
        recovered.State!.Revision.Should().Be(state.Revision);
        recovered.Files.Should().ContainSingle().Which.Should().BeEquivalentTo(original);
        System.IO.File.Exists(Path.Combine(directory.Path, Name(created))).Should().BeFalse();
        System.IO.File.Exists(Path.Combine(directory.Path, JournalName)).Should().BeFalse();
    }

    [Test]
    public async Task Store_CommittedMarkerKeepsDeletionWhenJournalCleanupWasInterrupted()
    {
        using var directory = new DirectoryScope();
        var file = File(); var state = State(file);
        await Store(directory).CommitAsync([file], state, Guid.Empty);
        var originals = new Dictionary<string, byte[]?>
        {
            [Name(file)] = System.IO.File.ReadAllBytes(Path.Combine(directory.Path, Name(file))),
            [StateName] = System.IO.File.ReadAllBytes(Path.Combine(directory.Path, StateName))
        };
        var committed = State();
        await Store(directory).CommitAsync([], committed, state.Revision);
        System.IO.File.WriteAllText(Path.Combine(directory.Path, JournalName), JsonSerializer.Serialize(new { committed.Revision, Originals = originals }));
        var loaded = await Store(directory).LoadAsync();
        loaded.Error.Should().BeNull(); loaded.Files.Should().BeEmpty();
        loaded.State!.Revision.Should().Be(committed.Revision);
        System.IO.File.Exists(Path.Combine(directory.Path, Name(file))).Should().BeFalse();
    }

    [TestCase("{broken")]
    [TestCase("{\"Revision\":\"00000000-0000-0000-0000-000000000000\",\"Originals\":{}}")]
    public async Task Store_PreservesInvalidJournalAndRejectsRecovery(string json)
    {
        using var directory = new DirectoryScope();
        System.IO.File.WriteAllText(Path.Combine(directory.Path, JournalName), json);
        (await Store(directory).LoadAsync()).Error.Should().NotBeNull();
        System.IO.File.ReadAllText(Path.Combine(directory.Path, JournalName)).Should().Be(json);
    }

    [Test]
    public async Task Store_RefusesPathTraversalInTheRecoveryJournal()
    {
        using var directory = new DirectoryScope();
        var json = JsonSerializer.Serialize(new { Revision = Guid.NewGuid(), Originals = new Dictionary<string, byte[]?>
            { [StateName] = null, ["../statistics-victim.json"] = null } });
        System.IO.File.WriteAllText(Path.Combine(directory.Path, JournalName), json);
        (await Store(directory).LoadAsync()).Error.Should().Contain("name");
        System.IO.File.ReadAllText(Path.Combine(directory.Path, JournalName)).Should().Be(json);
    }

    [Test]
    public async Task Store_RejectsSymlinkAndHeldStorageLock()
    {
        using var directory = new DirectoryScope();
        var store = Store(directory);
        await store.LoadAsync();
        using (var locked = new FileStream(Path.Combine(directory.Path, "dashboard-storage.lock"), FileMode.Open, FileAccess.Write, FileShare.None))
            (await store.LoadAsync()).Error.Should().NotBeNull();
        if (!OperatingSystem.IsWindows())
        {
            using var target = new DirectoryScope();
            var file = File(); Write(target, file);
            var path = Path.Combine(directory.Path, Name(file));
            System.IO.File.CreateSymbolicLink(path, Path.Combine(target.Path, Name(file)));
            (await store.LoadAsync()).Error.Should().Contain("symbolic");
            System.IO.File.ReadAllText(Path.Combine(target.Path, Name(file))).Should().Be(DashboardSessionRecordCodec.Serialize(file));
        }
    }

    [Test]
    public async Task Store_CancelledCommitLeavesGenerationIntact()
    {
        using var directory = new DirectoryScope();
        var file = File(); var state = State(file);
        await Store(directory).CommitAsync([file], state, Guid.Empty);
        using var cancel = new CancellationTokenSource(); cancel.Cancel();
        await ((Func<Task>) (async () => await Store(directory).CommitAsync([], State(), state.Revision, cancel.Token)))
            .Should().ThrowAsync<OperationCanceledException>();
        (await Store(directory).LoadAsync()).Files.Should().ContainSingle();
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task Store_FailureOrCancellationAfterFirstFileInstallRollsBackBeforeReturning(bool cancel)
    {
        using var directory = new DirectoryScope();
        var file = File(end: Start.AddMinutes(1).UtcDateTime); var state = State(file);
        await Store(directory).CommitAsync([file], state, Guid.Empty);
        var changed = file with { Entries = [file.Entries[0] with { Value = 20 }] };
        var created = File();
        using var cancellation = new CancellationTokenSource();
        var sawPartialInstall = false;
        var store = new DashboardSessionRecordStore(directory.Path, AlbionServerLocation.Europe, name =>
        {
            if (name != Name(created)) return;
            sawPartialInstall = DashboardSessionRecordCodec.Deserialize(System.IO.File.ReadAllText(
                Path.Combine(directory.Path, Name(file)))).Entries.Single().Value == 20;
            if (cancel) cancellation.Cancel();
            else throw new IOException("injected disk failure");
        });
        if (cancel)
            await ((Func<Task>) (async () => await store.CommitAsync([changed, created], State(changed, created), state.Revision, cancellation.Token)))
                .Should().ThrowAsync<OperationCanceledException>();
        else
            (await store.CommitAsync([changed, created], State(changed, created), state.Revision)).Error.Should().Contain("injected disk failure");
        sawPartialInstall.Should().BeTrue();
        var recovered = await Store(directory).LoadAsync();
        recovered.Error.Should().BeNull();
        recovered.Files.Should().ContainSingle().Which.Should().BeEquivalentTo(file);
        recovered.State!.Revision.Should().Be(state.Revision);
        System.IO.File.Exists(Path.Combine(directory.Path, Name(created))).Should().BeFalse();
        System.IO.File.Exists(Path.Combine(directory.Path, JournalName)).Should().BeFalse();
    }
}

using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Cluster;
using StatisticsAnalysisTool.Gathering;
using StatisticsAnalysisTool.Network.Tracking;
using static StatisticsAnalysisTool.Network.Tests.Application.GatheringStorageFixtures;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class GatheringSessionRecordTests
{
    [Test]
    public void Codec_InteroperatesWithEveryActualWindowsDtoPropertyAndEnumValue()
    {
        Enum.GetNames<GatheringMapType>().Should().Equal(Enum.GetNames<MapType>());
        foreach (var map in Enum.GetValues<MapType>())
        {
            var windows = new GatheredDto { Timestamp = Row().Timestamp, SessionId = Row().SessionId, CharacterName = "Alice",
                ObjectId = 42, UniqueItemName = "T5_FISH", GainedStandardAmount = 1, GainedBonusAmount = 2,
                GainedPremiumBonusAmount = 3, GainedFame = 4, MiningProcesses = 5, ClusterIndex = "1001",
                MapType = map, InstanceName = "Island", HasBeenFished = true, EstimatedMarketValueInternal = 123_456 };
            var json = JsonSerializer.Serialize(new[] { windows });
            var portable = GatheringSessionRecordCodec.Deserialize(json);
            ((int) portable[0].MapType).Should().Be((int) map);
            var roundTrip = JsonSerializer.Deserialize<GatheredDto[]>(GatheringSessionRecordCodec.Serialize(portable))!;
            roundTrip.Should().BeEquivalentTo(new[] { windows });
            JsonNode.Parse(GatheringSessionRecordCodec.Serialize(portable))![0]!.AsObject().Select(x => x.Key)
                .Should().BeEquivalentTo(JsonNode.Parse(json)![0]!.AsObject().Select(x => x.Key));
        }
    }
    [Test]
    public void Codec_PreservesLegacyDefaultsUnknownEnumsFuturePropertiesAndArrayOrder()
    {
        var json = "[{\"Timestamp\":1,\"MapType\":99,\"Future\":{\"Mode\":4}},{\"Timestamp\":0}]";
        var rows = GatheringSessionRecordCodec.Deserialize(json);
        rows.Select(x => x.Timestamp).Should().Equal(1, 0);
        rows[0].SessionId.Should().Be(Guid.Empty); rows[1].ObjectId.Should().Be(0);
        JsonNode.Parse(GatheringSessionRecordCodec.Serialize(rows))![0]!["Future"]!["Mode"]!.GetValue<int>().Should().Be(4);
    }
    [TestCase("null")]
    [TestCase("{}")]
    [TestCase("[null]")]
    [TestCase("[{\"Timestamp\":-1}]")]
    [TestCase("[{\"Timestamp\":9223372036854775807}]")]
    public void Codec_RejectsMalformedRows(string json)
        => ((Action) (() => GatheringSessionRecordCodec.Deserialize(json))).Should().Throw<JsonException>();

    [Test]
    public async Task Store_RoundTripsPrivateProofSeparatelyAndPreservesOldLinuxFiles()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope();
        var old = Path.Combine(directory.Path, "gathering.json"); File.WriteAllText(old, "preserved raw events");
        var rows = new[] { Row() }; var state = State(rows);
        (await Store(directory).CommitAsync(rows, state, Guid.Empty)).Succeeded.Should().BeTrue();
        var loaded = await Store(directory).LoadAsync();
        loaded.Rows.Should().BeEquivalentTo(rows); loaded.State!.RowProofs.Should().BeEquivalentTo(state.RowProofs);
        File.ReadAllText(old).Should().Be("preserved raw events");
        if (OperatingSystem.IsLinux())
        {
            File.GetUnixFileMode(directory.Path).Should().Be(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            File.GetUnixFileMode(Path.Combine(directory.Path, "Gathering.json")).Should().Be(UnixFileMode.UserRead | UnixFileMode.UserWrite);
            File.GetUnixFileMode(Path.Combine(directory.Path, GatheringSessionRecordStore.StateName)).Should().Be(UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }
    [Test]
    public async Task Store_ReadyWinsAndTmpIsPreservedWithoutMetadata()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope();
        File.WriteAllText(Path.Combine(directory.Path, "Gathering.json"), "invalid primary");
        File.WriteAllText(Path.Combine(directory.Path, "Gathering.json.ready"), GatheringSessionRecordCodec.Serialize([Row()]));
        File.WriteAllText(Path.Combine(directory.Path, "Gathering.json.tmp"), "incomplete");
        var loaded = await Store(directory).LoadAsync(); loaded.Error.Should().BeNull(); loaded.Rows.Should().ContainSingle();
        File.Exists(Path.Combine(directory.Path, "Gathering.json.ready")).Should().BeFalse();
        File.ReadAllText(Path.Combine(directory.Path, "Gathering.json.tmp")).Should().Be("incomplete");
    }
    [TestCase("primary")]
    [TestCase("ready")]
    [TestCase("metadata")]
    [TestCase("journal")]
    public async Task Store_MalformedEvidenceBlocksWritesAndPreservesBytes(string source)
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope();
        var name = source switch { "primary" => "Gathering.json", "ready" => "Gathering.json.ready",
            "metadata" => GatheringSessionRecordStore.StateName, _ => GatheringSessionRecordStore.JournalName };
        var path = Path.Combine(directory.Path, name); File.WriteAllText(path, "malformed");
        var store = Store(directory); (await store.LoadAsync()).Error.Should().NotBeNull();
        (await store.CommitAsync([], State([]), Guid.Empty)).Succeeded.Should().BeFalse();
        File.ReadAllText(path).Should().Be("malformed");
    }
    [TestCase("proof")]
    [TestCase("scope")]
    [TestCase("cursor")]
    [TestCase("revision")]
    public async Task Store_RejectsInvalidStateBeforeWriting(string field)
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope();
        var rows = new[] { Row() }; var state = State(rows);
        state = field switch { "proof" => state with { RowProofs = [] }, "scope" => state with { Server = AlbionServerLocation.Asia },
            "cursor" => state with { Replay = state.Replay with { LastCaptureSequence = -1 } }, _ => state with { Revision = Guid.Empty } };
        (await Store(directory).CommitAsync(rows, state, Guid.Empty)).Succeeded.Should().BeFalse();
        File.Exists(Path.Combine(directory.Path, "Gathering.json")).Should().BeFalse();
    }
    [Test]
    public async Task Store_RejectsStaleRevisionAndExternalRowEdits()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var store = Store(directory);
        var rows = new[] { Row() }; (await store.CommitAsync(rows, State(rows), Guid.Empty)).Succeeded.Should().BeTrue();
        (await store.CommitAsync([], State([]), Guid.Empty)).Succeeded.Should().BeFalse();
        File.WriteAllText(Path.Combine(directory.Path, "Gathering.json"), GatheringSessionRecordCodec.Serialize([Row() with { GainedStandardAmount = 999 }]));
        (await store.LoadAsync()).Error.Should().NotBeNull();
    }
    [TestCase(false)]
    [TestCase(true)]
    public async Task Store_FailureOrCancellationAfterReplacingRowsRollsBackBothFiles(bool cancel)
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope();
        var rows = new[] { Row() }; var initial = State(rows);
        await Store(directory).CommitAsync(rows, initial, Guid.Empty);
        using var cancellation = new CancellationTokenSource();
        var failing = new GatheringSessionRecordStore(directory.Path, AlbionServerLocation.Europe, name =>
        { if (name == GatheringSessionRecordStore.StateName) { if (cancel) cancellation.Cancel(); else throw new IOException("fixture"); } });
        var next = new[] { Row() with { GainedStandardAmount = 99 } };
        var write = failing.CommitAsync(next, State(next), initial.Revision, cancellation.Token);
        if (cancel) await ((Func<Task>) (async () => await write)).Should().ThrowAsync<OperationCanceledException>();
        else (await write).Succeeded.Should().BeFalse();
        var restored = await Store(directory).LoadAsync(); restored.Rows.Should().BeEquivalentTo(rows);
        restored.State!.Revision.Should().Be(initial.Revision);
    }
    [TestCase(false)]
    [TestCase(true)]
    public async Task Store_InterruptedTransactionUsesTheLastInstalledCheckpointAsCommitMarker(bool committed)
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var rows = new[] { Row() }; var initial = State(rows);
        await Store(directory).CommitAsync(rows, initial, Guid.Empty);
        var beforeRows = File.ReadAllBytes(Path.Combine(directory.Path, "Gathering.json"));
        var beforeState = File.ReadAllBytes(Path.Combine(directory.Path, GatheringSessionRecordStore.StateName));
        var next = new[] { Row() with { GainedStandardAmount = 99 } }; var state = State(next);
        if (committed) await Store(directory).CommitAsync(next, state, initial.Revision);
        else File.WriteAllText(Path.Combine(directory.Path, "Gathering.json"), GatheringSessionRecordCodec.Serialize(next));
        File.WriteAllText(Path.Combine(directory.Path, GatheringSessionRecordStore.JournalName), JsonSerializer.Serialize(
            new GatheringSessionRecordStore.Journal(state.Revision, beforeRows, beforeState)));
        var loaded = await Store(directory).LoadAsync(); loaded.Error.Should().BeNull();
        loaded.Rows[0].GainedStandardAmount.Should().Be(committed ? 99 : 3);
        File.Exists(Path.Combine(directory.Path, GatheringSessionRecordStore.JournalName)).Should().BeFalse();
    }
    [TestCase("rows")]
    [TestCase("directory")]
    [TestCase("lock")]
    public async Task Store_RejectsSymbolicLinksWithoutChangingTheirTargets(string target)
    {
        if (!OperatingSystem.IsLinux()) Assert.Ignore("Linux path boundary");
        using var directory = new DashboardStorageFixtures.DirectoryScope(); using var outside = new DashboardStorageFixtures.DirectoryScope();
        var file = Path.Combine(outside.Path, "target"); File.WriteAllText(file, "preserve");
        var path = target == "directory" ? Path.Combine(directory.Path, "link") : directory.Path;
        if (target == "directory") Directory.CreateSymbolicLink(path, outside.Path);
        else File.CreateSymbolicLink(Path.Combine(path, target == "rows" ? "Gathering.json" : "gathering-storage.lock"), file);
        var store = new GatheringSessionRecordStore(path, AlbionServerLocation.Europe);
        (await store.LoadAsync()).Error.Should().NotBeNull(); File.ReadAllText(file).Should().Be("preserve");
    }
    [Test]
    public async Task Store_HeldProcessLockPreventsAnotherWriter()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var store = Store(directory); await store.LoadAsync();
        using var held = new FileStream(Path.Combine(directory.Path, "gathering-storage.lock"), FileMode.Open, FileAccess.Write, FileShare.None);
        (await store.CommitAsync([], State([]), Guid.Empty)).Succeeded.Should().BeFalse();
    }

    [Test]
    public async Task Store_IncompleteJournalCannotDeleteExistingRows()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope();
        var rows = GatheringSessionRecordCodec.Serialize([Row()]); File.WriteAllText(Path.Combine(directory.Path, "Gathering.json"), rows);
        var journal = JsonSerializer.Serialize(new { Revision = Guid.NewGuid() });
        File.WriteAllText(Path.Combine(directory.Path, GatheringSessionRecordStore.JournalName), journal);
        (await Store(directory).LoadAsync()).Error.Should().NotBeNull();
        File.ReadAllText(Path.Combine(directory.Path, "Gathering.json")).Should().Be(rows);
        File.ReadAllText(Path.Combine(directory.Path, GatheringSessionRecordStore.JournalName)).Should().Be(journal);
    }

    [TestCase("rows")]
    [TestCase("checkpoint")]
    public async Task Store_DamagedJournalOriginalsCannotReplaceValidCurrentFiles(string damaged)
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var rows = new[] { Row() }; var state = State(rows);
        await Store(directory).CommitAsync(rows, state, Guid.Empty);
        var currentRows = File.ReadAllBytes(Path.Combine(directory.Path, "Gathering.json"));
        var currentState = File.ReadAllBytes(Path.Combine(directory.Path, GatheringSessionRecordStore.StateName));
        var broken = System.Text.Encoding.UTF8.GetBytes("malformed original");
        var journal = JsonSerializer.Serialize(new GatheringSessionRecordStore.Journal(Guid.NewGuid(),
            damaged == "rows" ? broken : currentRows, damaged == "checkpoint" ? broken : currentState));
        File.WriteAllText(Path.Combine(directory.Path, GatheringSessionRecordStore.JournalName), journal);
        (await Store(directory).LoadAsync()).Error.Should().NotBeNull();
        File.ReadAllBytes(Path.Combine(directory.Path, "Gathering.json")).Should().Equal(currentRows);
        File.ReadAllBytes(Path.Combine(directory.Path, GatheringSessionRecordStore.StateName)).Should().Equal(currentState);
    }
}

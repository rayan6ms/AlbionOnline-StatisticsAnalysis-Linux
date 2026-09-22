using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.LinuxIpc;
using StatisticsAnalysisTool.Network;
using StatisticsAnalysisTool.Network.Tracking;
using static StatisticsAnalysisTool.Network.Tests.Application.CharacterCaptureFixtures;
using static StatisticsAnalysisTool.Network.Tests.Application.GatheringStorageFixtures;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class GatheringCompletionProducerTests
{
    private static void Complete(CharacterCaptureFixtures fixture, int[] items, bool success = true)
    {
        fixture.Accumulator.Add(new RequestPacket((short) OperationCodes.FishingCatch, new() { [0] = 900L }), fixture.Next());
        foreach (var item in items)
        {
            fixture.Accumulator.Add(new EventPacket((short) EventCodes.NewSimpleItem, new() { [0] = 600L, [1] = item }), fixture.Next());
            fixture.Accumulator.Add(new EventPacket((short) EventCodes.RewardGranted, new() { [1] = item, [3] = 2 }), fixture.Next());
        }
        fixture.Accumulator.Add(new RequestPacket((short) OperationCodes.FishingFinish, new() { [1] = success }), fixture.Next());
        fixture.Accumulator.Add(new RequestPacket((short) OperationCodes.FishingCancel, []), fixture.Next());
    }

    private static async Task<GatheringSessionHost> WithHistoricalRow(DashboardStorageFixtures.DirectoryScope directory,
        Func<int, GatheringItemContext?>? item = null)
    {
        var old = new[] { Row(Start.AddYears(-3).UtcTicks) };
        (await Store(directory).CommitAsync(old, State(old) with { NeedsReplayBaseline = false }, Guid.Empty)).Succeeded.Should().BeTrue();
        var host = Host(Store(directory), item); await host.LoadAsync(Start.UtcDateTime); return host;
    }

    [TestCase(0)]
    [TestCase(3)]
    public void Producer_EmitsOneCompletionAndKeepsLegacyItemsExactlyOnce(int count)
    {
        var fixture = new CharacterCaptureFixtures(); fixture.Join(); var cast = fixture.Cast();
        Complete(fixture, Enumerable.Range(51, count).ToArray());
        var snapshot = fixture.Snapshot(); var completion = snapshot.FishingCompletions.Should().ContainSingle().Subject;
        completion.ItemCount.Should().Be(count); completion.FirstGatheringSequence.Should().Be(1);
        completion.Context.RowTimestampUtc.Should().Be(cast); completion.Context.ItemIndex.Should().Be(0);
        snapshot.GatheringEvents.Should().HaveCount(count);
        snapshot.GatheringEvents.Select(x => x.FishingItemOrdinal).Should().Equal(Enumerable.Range(0, count).Select(x => (int?) x));
        snapshot.GatheringEvents.Should().OnlyContain(x => x.FishingCompletionSequence == completion.Sequence
            && x.CaptureSequence == completion.Context.CaptureSequence);
        snapshot.LatestFishingCompletionSequence.Should().Be(1);
    }

    [Test]
    public async Task EmptySuccess_PrunesOnceAndCountsOneCompletedCallEvenWhenHarvestingIsInactive()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var host = await WithHistoricalRow(directory);
        var fixture = new CharacterCaptureFixtures(); fixture.Join(); fixture.Cast(); Complete(fixture, []);
        await host.ApplyAsync(fixture.Snapshot(), isGatheringActive: false); host.Current.Rows.Should().BeEmpty();
        var first = (await Store(directory).LoadAsync()).State!;
        first.CompletedMutationCalls.Should().Be(1); first.Replay.LastFishingCompletionSequence.Should().Be(1);
        await host.ApplyAsync(fixture.Snapshot());
        var repeated = (await Store(directory).LoadAsync()).State!; repeated.Revision.Should().Be(first.Revision);
        var restarted = Host(Store(directory)); await restarted.LoadAsync(Start.UtcDateTime); await restarted.ApplyAsync(fixture.Snapshot());
        (await Store(directory).LoadAsync()).State!.CompletedMutationCalls.Should().Be(1);
    }

    [TestCase(51, 0)]
    [TestCase(52, 1)]
    [TestCase(53, 2)]
    public async Task MissingItem_AbortsRemainingBatchKeepsPreviousItemsAndSkipsTrailingPruneAndCall(int missing, int kept)
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope();
        var host = await WithHistoricalRow(directory, index => index == missing ? null : new($"ITEM_{index}", 7));
        var fixture = new CharacterCaptureFixtures(); fixture.Join(); fixture.Cast(); Complete(fixture, [51, 52, 53]);
        await host.ApplyAsync(fixture.Snapshot()); host.Current.Rows.Should().HaveCount(kept + 1);
        host.Current.Rows.First().Timestamp.Should().Be(Start.AddYears(-3).UtcTicks);
        host.Current.Rows.Skip(1).Select(x => x.UniqueItemName).Should().Equal(Enumerable.Range(51, kept).Select(x => $"ITEM_{x}"));
        host.Current.HasIncompleteContext.Should().BeTrue();
        (await Store(directory).LoadAsync()).State!.CompletedMutationCalls.Should().Be(0);
        await host.ApplyAsync(fixture.Snapshot()); host.Current.Rows.Should().HaveCount(kept + 1);
    }

    [Test]
    public async Task CompleteBatch_PrunesAfterAllItemsAndCountsOneCall()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var host = await WithHistoricalRow(directory);
        var fixture = new CharacterCaptureFixtures(); fixture.Join(); fixture.Cast(); Complete(fixture, [51, 52, 53]);
        await host.ApplyAsync(fixture.Snapshot()); host.Current.Rows.Should().HaveCount(3);
        host.Current.Rows.Should().OnlyContain(x => x.HasBeenFished && x.GainedStandardAmount == 2 && x.GainedFame == 11);
        (await Store(directory).LoadAsync()).State!.CompletedMutationCalls.Should().Be(1);
        host.Current.HasSequenceGap.Should().BeFalse(); host.Current.HasIncompleteContext.Should().BeFalse();
    }

    [Test]
    public async Task FailedFinish_EmitsNoCompletionAndDoesNotPrune()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var host = await WithHistoricalRow(directory);
        var fixture = new CharacterCaptureFixtures(); fixture.Join(); fixture.Cast(); Complete(fixture, [51], false);
        fixture.Snapshot().FishingCompletions.Should().BeEmpty(); fixture.Snapshot().GatheringEvents.Should().BeEmpty();
        await host.ApplyAsync(fixture.Snapshot()); host.Current.Rows.Should().ContainSingle();
        (await Store(directory).LoadAsync()).State!.CompletedMutationCalls.Should().Be(0);
    }

    [Test]
    public async Task LegacyFishWithoutCompletionProof_AppendsWithoutInferringTrailingBehavior()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var host = await WithHistoricalRow(directory);
        var fixture = new CharacterCaptureFixtures(); fixture.Join(); fixture.Cast(); Complete(fixture, [51]);
        var snapshot = fixture.Snapshot(); snapshot = snapshot with { FishingCompletions = [], LatestFishingCompletionSequence = null,
            GatheringEvents = snapshot.GatheringEvents.Select(x => x with { FishingCompletionSequence = null, FishingItemOrdinal = null }).ToArray() };
        await host.ApplyAsync(snapshot); host.Current.Rows.Should().HaveCount(2); host.Current.HasIncompleteContext.Should().BeTrue();
        (await Store(directory).LoadAsync()).State!.CompletedMutationCalls.Should().Be(0);
    }

    [Test]
    public async Task OrderedEmptyCompletionsAndHarvest_CountEachFinishAndProcessExactlyOnce()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var host = Host(Store(directory));
        await host.LoadAsync(Start.UtcDateTime); var fixture = new CharacterCaptureFixtures(); fixture.Join();
        for (var i = 0; i < 10; i++) { fixture.Cast(); Complete(fixture, []); }
        fixture.Harvest(); fixture.Harvest(); await host.ApplyAsync(fixture.Snapshot());
        host.Current.Rows.Should().ContainSingle().Which.MiningProcesses.Should().Be(2);
        var state = (await Store(directory).LoadAsync()).State!; state.CompletedMutationCalls.Should().Be(12);
        state.Replay.LastFishingCompletionSequence.Should().Be(10); host.Current.HasSequenceGap.Should().BeFalse();
    }

    [TestCase("row-gap")]
    [TestCase("header-gap")]
    [TestCase("owner")]
    [TestCase("ordinal")]
    [TestCase("location")]
    public async Task IncompleteBatch_DoesNotMaterializeOrPruneAndConsumesEvidence(string missing)
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var host = await WithHistoricalRow(directory);
        var fixture = new CharacterCaptureFixtures(); fixture.Join(); fixture.Cast(); Complete(fixture, [51, 52]);
        var snapshot = fixture.Snapshot();
        snapshot = missing switch
        {
            "row-gap" => snapshot with { GatheringEvents = [snapshot.GatheringEvents[0]] },
            "header-gap" => snapshot with { FishingCompletions = [] },
            "owner" => snapshot with { GatheringEvents = [snapshot.GatheringEvents[0] with { Player = new("Bob", AlbionServerLocation.Europe) }, snapshot.GatheringEvents[1]] },
            "location" => snapshot with { GatheringEvents = [snapshot.GatheringEvents[0] with
                { Location = snapshot.GatheringEvents[0].Location with { JoinedMapIndexes = ["OTHER"] } }, snapshot.GatheringEvents[1]] },
            _ => snapshot with { GatheringEvents = [snapshot.GatheringEvents[0] with { FishingItemOrdinal = 1 }, snapshot.GatheringEvents[1]] }
        };
        await host.ApplyAsync(snapshot); host.Current.Rows.Should().ContainSingle(); host.Current.HasSequenceGap.Should().BeTrue();
        await host.ApplyAsync(fixture.Snapshot()); host.Current.Rows.Should().ContainSingle();
        (await Store(directory).LoadAsync()).State!.CompletedMutationCalls.Should().Be(0);
    }

    [TestCase("reset")]
    [TestCase("switch")]
    [TestCase("logout")]
    public async Task EmptyCompletion_FromAnOldCastCannotRunTrailingBehavior(string boundary)
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var host = await WithHistoricalRow(directory);
        var fixture = new CharacterCaptureFixtures(); fixture.Join(); fixture.Cast(); await host.ApplyAsync(fixture.Snapshot());
        if (boundary == "reset") await host.ResetAsync(Start.UtcDateTime);
        else if (boundary == "switch") fixture.Join("Bob");
        else { var at = fixture.LogoutStart(); fixture.Accumulator.AdvanceCharacterLifecycle(at.AddSeconds(8)); }
        Complete(fixture, []); await host.ApplyAsync(fixture.Snapshot());
        host.Current.Rows.Should().ContainSingle(); (await Store(directory).LoadAsync()).State!.CompletedMutationCalls.Should().Be(0);
    }

    [Test]
    public async Task Recovery_NewEmptyCastResumesFromConsumedLoginAndOldSnapshotCannotRepeatIt()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var fixture = new CharacterCaptureFixtures(); fixture.Join();
        var host = Host(Store(directory)); await host.LoadAsync(Start.UtcDateTime); await host.ApplyAsync(fixture.Snapshot());
        var original = host.Current.ActiveSession!.Id; var restarted = Host(Store(directory)); await restarted.LoadAsync(Start.UtcDateTime);
        fixture.Cast(); Complete(fixture, []); await restarted.ApplyAsync(fixture.Snapshot());
        restarted.Current.ActiveSession!.Id.Should().NotBe(original);
        (await Store(directory).LoadAsync()).State!.CompletedMutationCalls.Should().Be(1);
    }

    [Test]
    public async Task Recovery_IncompleteBatchCannotStartASessionFromItsHeader()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var fixture = new CharacterCaptureFixtures(); fixture.Join();
        var host = Host(Store(directory)); await host.LoadAsync(Start.UtcDateTime); await host.ApplyAsync(fixture.Snapshot());
        var restarted = Host(Store(directory)); await restarted.LoadAsync(Start.UtcDateTime);
        fixture.Cast(); Complete(fixture, [51, 52]);
        await restarted.ApplyAsync(fixture.Snapshot() with { GatheringEvents = [fixture.Snapshot().GatheringEvents[0]] });
        restarted.Current.ActiveSession.Should().BeNull(); restarted.Current.Rows.Should().BeEmpty();
        restarted.Current.HasSequenceGap.Should().BeTrue();
    }

    [Test]
    public void IpcV2_RoundTripsAdditiveCompletionAndPriceOrderWithOldPayloadDefaults()
    {
        var fixture = new CharacterCaptureFixtures(); fixture.Join(); fixture.Cast(); fixture.CompleteFish();
        var update = new TrackingSessionUpdate(Start, TrackingSessionStatus.Capturing, fixture.Snapshot());
        var message = CaptureIpcProtocol.Deserialize(CaptureIpcProtocol.SerializeUpdate(1, update));
        message.Update!.Snapshot!.FishingCompletions.Should().BeEquivalentTo(fixture.Snapshot().FishingCompletions);
        message.Update.Snapshot.EstimatedMarketValueEvents[0].CaptureSequence.Should().BeGreaterThan(0);
        var old = System.Text.Json.Nodes.JsonNode.Parse(CaptureIpcProtocol.SerializeUpdate(1, update))!;
        var snapshot = old["Update"]!["Snapshot"]!.AsObject();
        snapshot.Remove("FishingCompletions"); snapshot.Remove("LatestFishingCompletionSequence");
        foreach (var row in snapshot["GatheringEvents"]!.AsArray())
        { row!.AsObject().Remove("FishingCompletionSequence"); row.AsObject().Remove("FishingItemOrdinal"); }
        foreach (var price in snapshot["EstimatedMarketValueEvents"]!.AsArray()) price!.AsObject().Remove("CaptureSequence");
        var legacy = CaptureIpcProtocol.Deserialize(old.ToJsonString()).Update!.Snapshot!;
        legacy.FishingCompletions.Should().BeEmpty(); legacy.LatestFishingCompletionSequence.Should().BeNull();
        legacy.GatheringEvents[0].FishingCompletionSequence.Should().BeNull();
        legacy.EstimatedMarketValueEvents[0].CaptureSequence.Should().BeNull();
    }

    [TestCase(0)]
    [TestCase(2)]
    public async Task IpcV2_DeserializedBatchMaterializesWithStructuralLocationProof(int count)
    {
        var fixture = new CharacterCaptureFixtures(); fixture.Join(); fixture.Cast(); Complete(fixture, Enumerable.Range(51, count).ToArray());
        var update = new TrackingSessionUpdate(Start, TrackingSessionStatus.Capturing, fixture.Snapshot());
        var snapshot = CaptureIpcProtocol.Deserialize(CaptureIpcProtocol.SerializeUpdate(1, update)).Update!.Snapshot!;
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var host = Host(Store(directory));
        await host.LoadAsync(Start.UtcDateTime); await host.ApplyAsync(snapshot); host.Current.Rows.Should().HaveCount(count);
        host.Current.HasSequenceGap.Should().BeFalse(); host.Current.HasIncompleteIdentity.Should().BeFalse();
        (await Store(directory).LoadAsync()).State!.CompletedMutationCalls.Should().Be(1);
    }

    [Test]
    public void Producer_EmptyCompletionRetentionIsBoundedAndLostHeadersRemainExplicit()
    {
        var fixture = new CharacterCaptureFixtures(); fixture.Join();
        for (var i = 0; i < 8193; i++)
        {
            fixture.Cast();
            fixture.Accumulator.Add(new RequestPacket((short) OperationCodes.FishingFinish, new() { [1] = true }), fixture.Next());
            fixture.Accumulator.Add(new RequestPacket((short) OperationCodes.FishingCancel, []), fixture.Next());
        }
        var snapshot = fixture.Snapshot(); snapshot.FishingCompletions.Should().HaveCount(8192);
        snapshot.FishingCompletions[0].Sequence.Should().Be(2); snapshot.LatestFishingCompletionSequence.Should().Be(8193);
        snapshot.GatheringEvents.Should().BeEmpty();
        var replay = new GatheringSessionReplayService(AlbionServerLocation.Europe);
        replay.Apply(snapshot).Should().HaveCount(8192); replay.HasSequenceGap.Should().BeTrue();
    }

    [Test]
    public async Task FailedCommit_KeepsCompletionPriceAndCallCursorsForRetry()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var store = new FailingStore(Store(directory));
        var host = Host(store); await host.LoadAsync(Start.UtcDateTime);
        var fixture = new CharacterCaptureFixtures(); fixture.Join(); fixture.Cast(); fixture.CompleteFish();
        var original = (await Store(directory).LoadAsync()).State!; store.Fail = true;
        await host.ApplyAsync(fixture.Snapshot()); host.Current.Rows.Should().BeEmpty();
        (await Store(directory).LoadAsync()).State!.Should().BeEquivalentTo(original);
        store.Fail = false; await host.ApplyAsync(fixture.Snapshot()); host.Current.Rows.Should().ContainSingle();
        var committed = (await Store(directory).LoadAsync()).State!;
        committed.CompletedMutationCalls.Should().Be(1); committed.Replay.LastFishingCompletionSequence.Should().Be(1);
        committed.Prices.LastSequence.Should().Be(1);
    }

    private sealed class FailingStore(IGatheringSessionRecordStore inner) : IGatheringSessionRecordStore
    {
        public bool Fail { get; set; }
        public AlbionServerLocation Server => inner.Server;
        public Task<GatheringStoreLoadResult> LoadAsync(CancellationToken cancellationToken = default) => inner.LoadAsync(cancellationToken);
        public Task<GatheringStoreWriteResult> CommitAsync(IReadOnlyList<GatheringSessionRow> rows,
            GatheringReplayStorageState state, Guid expectedRevision, CancellationToken cancellationToken = default)
            => Fail ? Task.FromResult(new GatheringStoreWriteResult(false, "fixture failure"))
                : inner.CommitAsync(rows, state, expectedRevision, cancellationToken);
    }
}

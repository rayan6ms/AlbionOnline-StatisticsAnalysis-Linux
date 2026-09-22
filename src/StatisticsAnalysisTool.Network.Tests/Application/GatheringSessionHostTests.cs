using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network;
using StatisticsAnalysisTool.Network.Tracking;
using static StatisticsAnalysisTool.Network.Tests.Application.CharacterCaptureFixtures;
using static StatisticsAnalysisTool.Network.Tests.Application.GatheringStorageFixtures;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class GatheringSessionHostTests
{
    private static void Harvest(CharacterCaptureFixtures fixture, int item = 50, long resource = 20, DateTimeOffset? receipt = null)
        => fixture.Accumulator.Add(new EventPacket((short) EventCodes.HarvestFinished,
            new() { [0] = 100L, [3] = resource, [4] = item, [5] = 3, [6] = 1, [7] = 2 }), Start, receipt ?? fixture.Next());
    private static void Price(CharacterCaptureFixtures fixture, int item, long value)
        => fixture.Accumulator.Add(new EventPacket((short) EventCodes.NewSimpleItem,
            new() { [0] = 800L, [1] = item, [4] = value }), fixture.Next());

    [Test]
    public async Task Host_GroupsByOpenObjectAndSessionKeepsFirstItemContextAndBackfillsOriginalPrice()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var fixture = new CharacterCaptureFixtures(); fixture.Join();
        var prices = new List<string>(); var host = Host(Store(directory), price: (name, _) => { prices.Add(name); return 251_234; },
            mapTrackingAllowed: _ => false); // source callback was denied; incoming Player is not policy proof
        await host.LoadAsync(Start.UtcDateTime); Harvest(fixture); await host.ApplyAsync(fixture.Snapshot(), mainTrackingCharacterName: "Bob");
        fixture.Join(map: "2002"); Harvest(fixture, item: 51); await host.ApplyAsync(fixture.Snapshot(), mainTrackingCharacterName: "Bob");
        var row = host.Current.Rows.Should().ContainSingle().Subject;
        row.UniqueItemName.Should().Be("ITEM_50"); row.GainedFame.Should().Be(7); row.ClusterIndex.Should().Be("1001");
        row.GainedStandardAmount.Should().Be(6); row.GainedBonusAmount.Should().Be(2); row.GainedPremiumBonusAmount.Should().Be(4);
        row.MiningProcesses.Should().Be(2); row.EstimatedMarketValueInternal.Should().Be(251_234); row.ObjectId.Should().Be(0);
        prices.Should().Equal("ITEM_50");
        Price(fixture, 51, 999_000); Harvest(fixture, item: 51); await host.ApplyAsync(fixture.Snapshot(), mainTrackingCharacterName: "Bob");
        host.Current.Rows.Single().EstimatedMarketValueInternal.Should().Be(251_234);
        host.Current.HasIncompleteContext.Should().BeFalse();
    }
    [Test]
    public async Task Host_JoinClosesRowsEvenWithoutAnotherHarvestAndObjectReuseCreatesANewRow()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var fixture = new CharacterCaptureFixtures(); fixture.Join(); Harvest(fixture);
        var host = Host(Store(directory)); await host.LoadAsync(Start.UtcDateTime); await host.ApplyAsync(fixture.Snapshot());
        fixture.Join(map: "2002"); await host.ApplyAsync(fixture.Snapshot());
        (await Store(directory).LoadAsync()).State!.RowProofs.Should().ContainSingle().Which.IsClosed.Should().BeTrue();
        Harvest(fixture, item: 51); await host.ApplyAsync(fixture.Snapshot());
        host.Current.Rows.Select(x => x.UniqueItemName).Should().Equal("ITEM_50", "ITEM_51");
        host.Current.Rows.Select(x => x.ClusterIndex).Should().Equal("1001", "2002");
        host.Current.Rows.Select(x => x.SessionId).Distinct().Should().ContainSingle();
    }
    [Test]
    public async Task Host_ReceiptTimestampIsSeparateFromPacketTimeAndCapturedInstanceFollowsChangeThenJoin()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var fixture = new CharacterCaptureFixtures();
        fixture.Accumulator.SetCurrentServer(AlbionServerLocation.Europe);
        fixture.Accumulator.Add(new ResponsePacket((short) OperationCodes.ChangeCluster,
            new() { [0] = "ISLAND@fixture", [2] = "Alice Island" }), Start);
        fixture.Accumulator.Add(new ResponsePacket((short) OperationCodes.Join,
            new() { [0] = 100L, [2] = "Alice", [8] = "1001" }), Start.AddHours(-1), Start);
        Harvest(fixture, receipt: Start.AddMinutes(2));
        fixture.Accumulator.Add(new ResponsePacket((short) OperationCodes.ChangeCluster,
            new() { [0] = "STATIC", [2] = "Later" }), Start);
        var host = Host(Store(directory)); await host.LoadAsync(Start.UtcDateTime); await host.ApplyAsync(fixture.Snapshot());
        var row = host.Current.Rows.Single(); row.Timestamp.Should().Be(Start.AddMinutes(2).UtcTicks);
        row.InstanceName.Should().Be("Alice Island"); row.ClusterIndex.Should().Be("1001"); row.MapType.Should().Be(GatheringMapType.Island);
        host.Current.ActiveSession!.StartedAtUtc.Should().Be(Start.UtcDateTime);
    }
    [Test]
    public async Task Host_FishKeepCastReceiptTimeUseCompletionZoneAndIgnoreTheHarvestToggle()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var fixture = new CharacterCaptureFixtures(); fixture.Join();
        var cast = fixture.Cast(); fixture.Join(map: "STATIC"); fixture.CompleteFish(); Harvest(fixture);
        var host = Host(Store(directory)); await host.LoadAsync(Start.UtcDateTime); await host.ApplyAsync(fixture.Snapshot(), isGatheringActive: false);
        var fish = host.Current.Rows.Should().ContainSingle().Subject;
        fish.Timestamp.Should().Be(cast.UtcTicks); fish.ClusterIndex.Should().Be("STATIC"); fish.MapType.Should().Be(GatheringMapType.StaticDungeon);
        fish.MiningProcesses.Should().Be(0); fish.GainedStandardAmount.Should().Be(2); fish.GainedBonusAmount.Should().Be(0);
        await host.ApplyAsync(fixture.Snapshot(), isGatheringActive: true); host.Current.Rows.Should().ContainSingle();
    }
    [Test]
    public async Task Host_DesktopRecoveryClosesOldObjectsResumesWithANewSessionAndDiscardsPreRecoveryCast()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var fixture = new CharacterCaptureFixtures(); fixture.Join(); Harvest(fixture); fixture.Cast();
        var host = Host(Store(directory)); await host.LoadAsync(Start.UtcDateTime); await host.ApplyAsync(fixture.Snapshot());
        var old = host.Current.ActiveSession!.Id;
        var restarted = Host(Store(directory)); await restarted.LoadAsync(Start.UtcDateTime);
        restarted.Current.ActiveSession.Should().BeNull(); fixture.CompleteFish(); await restarted.ApplyAsync(fixture.Snapshot());
        restarted.Current.Rows.Should().ContainSingle(); restarted.Current.ActiveSession.Should().BeNull();
        Harvest(fixture); await restarted.ApplyAsync(fixture.Snapshot());
        restarted.Current.Rows.Should().HaveCount(2); restarted.Current.ActiveSession!.Id.Should().NotBe(old);
        restarted.Current.Rows.Select(x => x.SessionId).Distinct().Should().HaveCount(2);
        restarted.Current.HasIncompleteIdentity.Should().BeFalse();
        await restarted.ApplyAsync(fixture.Snapshot()); restarted.Current.Rows.Should().HaveCount(2);
    }
    [Test]
    public async Task Host_ConfirmedLogoutAndRetainedSnapshotCannotResumeAnEndedLoginAfterRestart()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var fixture = new CharacterCaptureFixtures(); fixture.Join(); Harvest(fixture);
        var host = Host(Store(directory)); await host.LoadAsync(Start.UtcDateTime); await host.ApplyAsync(fixture.Snapshot());
        var logout = fixture.LogoutStart(); fixture.Accumulator.AdvanceCharacterLifecycle(logout.AddSeconds(8));
        await host.ApplyAsync(fixture.Snapshot()); host.Current.ActiveSession.Should().BeNull();
        var restarted = Host(Store(directory)); await restarted.LoadAsync(Start.UtcDateTime); await restarted.ApplyAsync(fixture.Snapshot());
        restarted.Current.ActiveSession.Should().BeNull(); restarted.Current.Rows.Should().ContainSingle();
        fixture.Join(); Harvest(fixture); await restarted.ApplyAsync(fixture.Snapshot());
        restarted.Current.Rows.Select(x => x.SessionId).Distinct().Should().HaveCount(2);
    }
    [Test]
    public async Task Host_FailedWritesPreserveRowsCommandsAndReplayUntilRetry()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var store = new ControlledStore(Store(directory)); var host = Host(store);
        await host.LoadAsync(Start.UtcDateTime); var fixture = new CharacterCaptureFixtures(); fixture.Join(); Harvest(fixture);
        store.Fail = true; await host.ApplyAsync(fixture.Snapshot()); host.Current.Rows.Should().BeEmpty(); host.Current.ActiveSession.Should().BeNull();
        store.Fail = false; await host.ApplyAsync(fixture.Snapshot()); var active = host.Current.ActiveSession!.Id;
        fixture.Cast(); await host.ApplyAsync(fixture.Snapshot()); store.Fail = true;
        (await host.ResetAsync(Start.UtcDateTime)).Should().BeFalse(); host.Current.ActiveSession!.Id.Should().Be(active); host.Current.Rows.Should().ContainSingle();
        store.Fail = false; (await host.ResetAsync(Start.UtcDateTime)).Should().BeTrue(); host.Current.Rows.Should().BeEmpty();
        fixture.CompleteFish(); Harvest(fixture); await host.ApplyAsync(fixture.Snapshot());
        host.Current.Rows.Should().ContainSingle().Which.HasBeenFished.Should().BeFalse();
        host.Current.ActiveSession!.Id.Should().NotBe(active);
    }
    [Test]
    public async Task Host_ResetWaitsForSaveAndPersistedCursorPreventsResurrection()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var store = new ControlledStore(Store(directory)); var host = Host(store);
        await host.LoadAsync(Start.UtcDateTime); var fixture = new CharacterCaptureFixtures(); fixture.Join(); Harvest(fixture); await host.ApplyAsync(fixture.Snapshot());
        store.Block = true; var save = host.SaveAsync(Start.UtcDateTime); await store.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var reset = host.ResetAsync(Start.UtcDateTime); var blocked = !reset.IsCompleted;
        store.Release.TrySetResult(); (await save).Should().BeTrue(); (await reset).Should().BeTrue(); blocked.Should().BeTrue();
        var restarted = Host(Store(directory)); await restarted.LoadAsync(Start.UtcDateTime); await restarted.ApplyAsync(fixture.Snapshot());
        restarted.Current.Rows.Should().BeEmpty();
    }
    [Test]
    public async Task Host_SelectionIsMemoryOnlyActiveDeletionIsRejectedAndLegacyEmptyGuidCanBeDeleted()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope();
        File.WriteAllText(Path.Combine(directory.Path, "Gathering.json"), GatheringSessionRecordCodec.Serialize([Row(session: Guid.Empty)]));
        var host = Host(Store(directory)); await host.LoadAsync(Start.UtcDateTime);
        (await host.SelectAsync(Guid.Empty)).Should().BeTrue(); (await host.DeleteAsync(Guid.Empty, Start.UtcDateTime)).Should().BeTrue();
        host.Current.SelectedSessionId.Should().BeNull(); host.Current.Rows.Should().BeEmpty();
        var fixture = new CharacterCaptureFixtures(); fixture.Join(); await host.ApplyAsync(fixture.Snapshot()); // imported baseline
        fixture.Join(); Harvest(fixture); await host.ApplyAsync(fixture.Snapshot());
        var active = host.Current.ActiveSession!.Id; (await host.DeleteAsync(active, Start.UtcDateTime)).Should().BeFalse();
        (await host.SelectAsync(active)).Should().BeTrue();
        var restarted = Host(Store(directory)); await restarted.LoadAsync(Start.UtcDateTime); restarted.Current.SelectedSessionId.Should().BeNull();
    }
    [TestCase("new")]
    [TestCase("save")]
    public async Task Host_StrictThreeYearRetentionDoesNotRunOnAnAdditionalProcess(string trigger)
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope();
        var historical = new[] { Row(Start.AddYears(-3).UtcTicks) };
        await Store(directory).CommitAsync(historical, State(historical) with { NeedsReplayBaseline = false }, Guid.Empty);
        var fixture = new CharacterCaptureFixtures(); fixture.Join(); Harvest(fixture, receipt: Start);
        var host = Host(Store(directory)); await host.LoadAsync(Start.UtcDateTime); await host.ApplyAsync(fixture.Snapshot());
        host.Current.Rows.Should().HaveCount(2); Harvest(fixture, receipt: Start.AddDays(1)); await host.ApplyAsync(fixture.Snapshot());
        host.Current.Rows.Should().HaveCount(2);
        if (trigger == "save") await host.SaveAsync(Start.AddDays(1).UtcDateTime);
        else { Harvest(fixture, resource: 21, receipt: Start.AddDays(1)); await host.ApplyAsync(fixture.Snapshot()); }
        host.Current.Rows.Should().NotContain(x => x.Timestamp == historical[0].Timestamp);
    }
    [Test]
    public async Task Host_ImportedBaselineSurvivesRestartAndSuppressesOldRetainedPackets()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope();
        File.WriteAllText(Path.Combine(directory.Path, "Gathering.json"), GatheringSessionRecordCodec.Serialize([Row()]));
        var host = Host(Store(directory)); await host.LoadAsync(Start.UtcDateTime);
        var restarted = Host(Store(directory)); await restarted.LoadAsync(Start.UtcDateTime);
        var fixture = new CharacterCaptureFixtures(); fixture.Join(); Harvest(fixture); await restarted.ApplyAsync(fixture.Snapshot());
        restarted.Current.Rows.Should().ContainSingle(); restarted.Current.HasSequenceGap.Should().BeTrue();
        fixture.Join(); Harvest(fixture); await restarted.ApplyAsync(fixture.Snapshot()); restarted.Current.Rows.Should().HaveCount(2);
    }
    [TestCase("item")]
    [TestCase("location")]
    [TestCase("clock")]
    public async Task Host_MissingMaterializationEvidenceIsExplicitAndDoesNotGuessFromLatestState(string missing)
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var fixture = new CharacterCaptureFixtures(); fixture.Join(); Harvest(fixture);
        var snapshot = fixture.Snapshot(); var evt = snapshot.GatheringEvents[0];
        if (missing == "location") evt = evt with { Location = null };
        if (missing == "clock") evt = evt with { RowTimestampUtc = null };
        var host = Host(Store(directory), missing == "item" ? _ => null : null); await host.LoadAsync(Start.UtcDateTime);
        await host.ApplyAsync(snapshot with { GatheringEvents = [evt] });
        host.Current.Rows.Should().BeEmpty(); host.Current.HasIncompleteContext.Should().BeTrue();
        (await Store(directory).LoadAsync()).State!.HasIncompleteContext.Should().BeTrue();
    }
    [Test]
    public async Task Host_ProviderExceptionLeavesWholeCandidateUnpublishedAndAllowsRetry()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var fail = true;
        var host = Host(Store(directory), index => fail ? throw new InvalidOperationException("fixture") : new($"ITEM_{index}", 7));
        await host.LoadAsync(Start.UtcDateTime); var fixture = new CharacterCaptureFixtures(); fixture.Join(); Harvest(fixture);
        await ((Func<Task>) (async () => await host.ApplyAsync(fixture.Snapshot()))).Should().ThrowAsync<InvalidOperationException>();
        host.Current.Rows.Should().BeEmpty(); fail = false; await host.ApplyAsync(fixture.Snapshot()); host.Current.Rows.Should().ContainSingle();
    }
    [Test]
    public async Task Host_IdenticalSnapshotsAndForeignScopesDoNotRewriteOrEnterRows()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var store = new ControlledStore(Store(directory)); var host = Host(store);
        await host.LoadAsync(Start.UtcDateTime); var fixture = new CharacterCaptureFixtures(); fixture.Join(); Harvest(fixture); await host.ApplyAsync(fixture.Snapshot());
        var writes = store.Writes; await host.ApplyAsync(fixture.Snapshot()); store.Writes.Should().Be(writes);
        fixture.Join(server: AlbionServerLocation.Asia); Harvest(fixture); await host.ApplyAsync(fixture.Snapshot());
        host.Current.Rows.Should().ContainSingle(); host.Current.ActiveSession.Should().BeNull();
    }

    [Test]
    public async Task Host_PublicFuturePropertiesCannotMutateOwnedOrPersistedRows()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope();
        File.WriteAllText(Path.Combine(directory.Path, "Gathering.json"), GatheringSessionRecordCodec.Serialize([Row() with
        { AdditionalProperties = new() { ["Future"] = System.Text.Json.JsonSerializer.SerializeToElement(new { Value = 2 }) } }]));
        var host = Host(Store(directory)); await host.LoadAsync(Start.UtcDateTime);
        host.Current.Rows[0].AdditionalProperties!.Clear();
        host.Current.Rows[0].AdditionalProperties.Should().ContainKey("Future");
        await host.SaveAsync(Start.UtcDateTime);
        (await Store(directory).LoadAsync()).Rows[0].AdditionalProperties.Should().ContainKey("Future");
    }
    private sealed class ControlledStore(IGatheringSessionRecordStore inner) : IGatheringSessionRecordStore
    {
        public bool Fail { get; set; }
        public bool Block { get; set; }
        public int Writes { get; private set; }
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public AlbionServerLocation Server => inner.Server;
        public Task<GatheringStoreLoadResult> LoadAsync(CancellationToken cancellationToken = default) => inner.LoadAsync(cancellationToken);
        public async Task<GatheringStoreWriteResult> CommitAsync(IReadOnlyList<GatheringSessionRow> rows, GatheringReplayStorageState state,
            Guid expectedRevision, CancellationToken cancellationToken = default)
        {
            Writes++;
            if (Fail) return new(false, "fixture failure");
            if (Block) { Block = false; Entered.TrySetResult(); await Release.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken); }
            return await inner.CommitAsync(rows, state, expectedRevision, cancellationToken);
        }
    }
}

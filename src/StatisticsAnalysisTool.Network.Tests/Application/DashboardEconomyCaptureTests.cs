using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Dashboard;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.LinuxIpc;
using StatisticsAnalysisTool.Network;
using StatisticsAnalysisTool.Network.Tracking;
using static StatisticsAnalysisTool.Network.Tests.Application.CharacterCaptureFixtures;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class DashboardEconomyCaptureTests
{
    private static void Request(CharacterCaptureFixtures f, OperationCodes code, Dictionary<byte, object> parameters)
        => f.Accumulator.Add(new RequestPacket((short)code, parameters), f.Next());
    private static void Event(CharacterCaptureFixtures f, EventCodes code, Dictionary<byte, object> parameters)
    { var time = f.Next(); f.Accumulator.Add(new EventPacket((short)code, parameters), time, time.AddMinutes(10)); }
    private static void QualityStart(CharacterCaptureFixtures f)
        => Request(f, OperationCodes.ActionOnBuildingStart, new() { [0] = 1L, [1] = 10L, [2] = 6, [4] = 120_000L,
            [5] = new long[] { 20 }, [6] = new int[] { 5 }, [13] = new byte[] { 1 } });
    private static void QualityFinish(CharacterCaptureFixtures f)
        => Event(f, EventCodes.ItemRerollQualityFinished, new() { [3] = new long[] { 21, 21 }, [4] = 20L });
    private static void Equipment(CharacterCaptureFixtures f, long id, int quantity, int quality, bool shifted = false)
        => Event(f, EventCodes.NewEquipmentItem, shifted
            ? new() { [0] = id, [1] = 100, [2] = quantity, [6] = "metadata", [7] = (short)quality }
            : new() { [0] = id, [1] = 100, [2] = quantity, [6] = (short)quality });
    private static DashboardEntryContextResolver Context() => new(value => value.Zone?.MapIndex == "1001" ? new(0, 4) : new(7, 0));
    private static DashboardSessionRecordStore Store(DashboardStorageFixtures.DirectoryScope directory) => new(directory.Path, AlbionServerLocation.Europe);

    [TestCase(false)] [TestCase(true)]
    public async Task CostBatches_KeepFrozenContextThroughIpcCharacterSwitchSaveAndRestart(bool shifted)
    {
        var f = new CharacterCaptureFixtures(); f.Join();
        Request(f, OperationCodes.RegisterToObject, new() { [0] = 10L });
        Request(f, OperationCodes.ActionOnBuildingStart, new() { [1] = 10L, [2] = 2, [4] = 300_000L });
        Event(f, EventCodes.ActionOnBuildingFinished, new() { [0] = 100L, [2] = 10L, [4] = 2 });
        QualityStart(f); Equipment(f, 21, 3, 2, shifted); QualityFinish(f);
        Request(f, OperationCodes.ActionOnBuildingStart, new() { [0] = 2L, [1] = 10L, [2] = 8, [4] = 9_990_000L, [17] = 500_000L });
        Event(f, EventCodes.RerollItemTraitValueFinished, new() { [0] = 500L, [2] = 10L, [6] = true });
        Event(f, EventCodes.ActionOnBuildingFinished, new() { [0] = 500L, [2] = 10L, [4] = 8 });
        f.Join("Bob", map: "2002");
        var raw = f.Snapshot(); var batches = raw.SessionEvents.Where(x => x.DashboardEconomy is not null).ToArray();
        batches.Should().HaveCount(3); batches.Should().OnlyContain(x => x.Player.CharacterName == "Alice" && x.Zone.MapIndex == "1001" && x.ValueKind == null);
        batches.Select(x => x.CaptureSequence).Distinct().Should().HaveCount(3);
        batches.SelectMany(x => x.DashboardEconomy.Entries).Select(x => x.ValueType).Should().Equal(7, 12, 13, 14, 15, 16, 17);
        batches[1].DashboardEconomy.Entries[1].ItemQuantity.Should().Be(3); batches[2].DashboardEconomy.Entries[0].Value.Should().Be(50);
        // Snapshot collections are retained evidence, not caller-mutable arrays.
        ((IList<TrackingDashboardEconomyEntry>)batches[1].DashboardEconomy.Entries).IsReadOnly.Should().BeTrue();
        var snapshot = CaptureIpcProtocol.Deserialize(CaptureIpcProtocol.SerializeUpdate(1,
            new TrackingSessionUpdate(Start, TrackingSessionStatus.Capturing, raw))).Update!.Snapshot!;
        using var directory = new DashboardStorageFixtures.DirectoryScope();
        var host = new DashboardSessionHost(Store(directory), Context().Resolve); await host.LoadAsync(Start.UtcDateTime);
        await host.ApplyAsync(snapshot, Start.AddMinutes(30).UtcDateTime); await host.ApplyAsync(snapshot, Start.AddMinutes(30).UtcDateTime);
        await host.SaveAsync(); var entries = host.Current.Files.SelectMany(x => x.Entries).ToArray();
        entries.Should().HaveCount(7); entries.Should().OnlyContain(x => x.MapType == 0 && x.ClusterMode == 4 && x.CityFaction == 0);
        entries[1].OccurredAtUtc.Should().Be(batches[1].ReceivedAtUtc!.Value.UtcDateTime);
        entries[2].OccurredAtUtc.Should().Be(entries[1].OccurredAtUtc); entries[3].OccurredAtUtc.Should().Be(entries[1].OccurredAtUtc);
        host.Current.HasIncompleteContext.Should().BeFalse(); host.Current.HasIncompleteIdentity.Should().BeFalse();
        var restarted = new DashboardSessionHost(Store(directory), Context().Resolve); await restarted.LoadAsync(Start.AddMinutes(30).UtcDateTime);
        await restarted.ApplyAsync(snapshot, Start.AddMinutes(30).UtcDateTime);
        restarted.Current.Files.SelectMany(x => x.Entries).Should().BeEquivalentTo(entries);
        // Legacy product counters still ignore the new null-ValueKind batch.
        new DashboardSessionService().Apply(snapshot).ReSpec.Total.Should().Be(0);
    }

    [Test]
    public void RepairProducer_PreservesRegistrationPendingCostsJoinAndRepeatedFinishRules()
    {
        var f = new CharacterCaptureFixtures(); f.Join();
        Request(f, OperationCodes.RegisterToObject, new() { [0] = 10L });
        Request(f, OperationCodes.ActionOnBuildingStart, new() { [1] = 11L, [4] = 1_000_000L });
        Event(f, EventCodes.ActionOnBuildingFinished, new() { [0] = 100L, [2] = 10L, [4] = 2 });
        Request(f, OperationCodes.ActionOnBuildingStart, new() { [1] = 10L, [2] = 99, [4] = 450_000L });
        Event(f, EventCodes.ActionOnBuildingFinished, new() { [0] = 101L, [2] = 10L, [4] = 2 });
        f.Join("Bob", objectId: 101); // current WPF does not clear pending repair on Join
        Event(f, EventCodes.ActionOnBuildingFinished, new() { [0] = 101L, [2] = 10L, [4] = 2 });
        Event(f, EventCodes.ActionOnBuildingFinished, new() { [0] = 101L, [2] = 10L, [4] = 2 });
        Request(f, OperationCodes.UnRegisterFromObject, new() { [0] = 11L });
        Event(f, EventCodes.ActionOnBuildingFinished, new() { [0] = 101L, [2] = 10L, [4] = 2 });
        Request(f, OperationCodes.UnRegisterFromObject, new() { [0] = 10L });
        Event(f, EventCodes.ActionOnBuildingFinished, new() { [0] = 101L, [2] = 10L, [4] = 2 });
        var batches = f.Snapshot().SessionEvents.Where(x => x.DashboardEconomy is not null).ToArray();
        batches.Should().HaveCount(3); batches.Should().OnlyContain(x => x.Player.CharacterName == "Bob" && x.DashboardEconomy.Entries[0].Value == 45);
        f.Snapshot().RepairCostEvents.Should().BeEmpty(); // old stream intentionally keeps its legacy Join reset
    }

    [TestCase(1, 1, 0)] [TestCase(1, 3, 2)] [TestCase(3, 2, 0)] [TestCase(2, 2, 0)]
    public void KnownEquipment_OnlyCountsQualityOrQuantityImprovement(int oldQuantity, int newQuantity, int expected)
    {
        var c = new DashboardEconomyCorrelator(); c.TrackEquipmentItem(new(1, oldQuantity, 1));
        c.SetUpcomingQualityReroll([1], [9], [0], 100_000); c.TrackEquipmentItem(new(1, newQuantity, 1));
        var result = c.QualityRerollFinished([1], []);
        result.Entries.Where(x => x.ValueType == 13).Sum(x => x.ItemQuantity).Should().Be(expected);
    }

    [Test]
    public void QualityCorrelation_DeduplicatesCapsEligibilityAndKeepsResultOrder()
    {
        var c = new DashboardEconomyCorrelator(); c.TrackEquipmentItem(new(10, 3, 0)); c.TrackEquipmentItem(new(11, 3, 1));
        c.SetUpcomingQualityReroll([10, 11], [2, 3], [0, 1], 120_000);
        c.TrackEquipmentItem(new(10, 8, 1)); c.TrackEquipmentItem(new(11, 8, 4));
        c.QualityRerollFinished([99], [99]).Should().BeNull(); // unrelated finish preserves pending action
        var result = c.QualityRerollFinished([10, 10, 11], [10]);
        result.Entries.Where(x => x.ValueType == 13).Should().Equal(new TrackingDashboardEconomyEntry(13, 0, 1, 2), new(13, 0, 4, 3));
        result.Entries.Where(x => x.ValueType == 14).Should().Equal(new TrackingDashboardEconomyEntry(14, 0, 0, 2), new(14, 0, 1, 3));
        c.QualityRerollFinished([10], [10]).Should().BeNull();
    }

    [TestCase(1, 4)] [TestCase(2, 0)]
    public void UnknownEquipment_OnlyOneObservationGetsTheFallback(int observations, int expected)
    {
        var c = new DashboardEconomyCorrelator(); c.SetUpcomingQualityReroll([10], [4], [], 10_000);
        for (var i = 0; i < observations; i++) c.TrackEquipmentItem(new(20, 4, 3));
        c.QualityRerollFinished([20], [10]).Entries.Where(x => x.ValueType == 13).Sum(x => x.ItemQuantity).Should().Be(expected);
    }

    [Test]
    public void QualityCorrelation_SaturatesQuantitiesUsesSingleSourceQualityAndRemovesPriorState()
    {
        var c = new DashboardEconomyCorrelator(); c.TrackEquipmentItem(new(20, 5, 4)); c.RemoveEquipmentItem(20);
        c.SetUpcomingQualityReroll([10, 11], [int.MaxValue, int.MaxValue], [0], 10_000);
        c.TrackEquipmentItem(new(20, int.MaxValue, 4)); c.TrackEquipmentItem(new(21, 5, 4));
        var result = c.QualityRerollFinished([20, 21], [10]);
        result.Entries.Where(x => x.ValueType == 13).Should().ContainSingle().Which.ItemQuantity.Should().Be(int.MaxValue);
        result.Entries.Single(x => x.ValueType == 14).ItemQuantity.Should().Be(int.MaxValue);
    }

    [TestCase(300, true)] [TestCase(301, false)]
    public void AwakenedCorrelation_DuplicateStartPreservesFlagsAndCompletionMatchesLatestTraitUser(long completionUser, bool upgraded)
    {
        var c = new DashboardEconomyCorrelator(); c.SetUpcomingAwakenedWeaponAction(10, 1, 100_000);
        c.RerollItemTraitValueFinished(200, 10, true); c.SetUpcomingAwakenedWeaponAction(10, 1, 999_000);
        c.RerollItemTraitValueFinished(300, 10, false); c.AwakenedWeaponActionFinished(300, 11).Should().BeNull();
        var result = c.AwakenedWeaponActionFinished(completionUser, 10);
        result.Entries[0].Value.Should().Be(10); result.Entries.Any(x => x.ValueType == 16).Should().Be(upgraded);
        result.Entries.Any(x => x.ValueType == 17).Should().Be(upgraded); c.AwakenedWeaponActionFinished(300, 10).Should().BeNull();
    }

    [Test]
    public void AwakenedCorrelation_NewTicksResetTraitsAndInvalidStartDoesNotReplacePending()
    {
        var c = new DashboardEconomyCorrelator(); c.SetUpcomingAwakenedWeaponAction(10, 1, 100_000);
        c.RerollItemTraitValueFinished(300, 10, true); c.SetUpcomingAwakenedWeaponAction(10, 2, 200_000);
        c.SetUpcomingAwakenedWeaponAction(10, 3, 0);
        c.AwakenedWeaponActionFinished(300, 10).Entries.Should().Equal(new TrackingDashboardEconomyEntry(15, 20));
    }

    [Test]
    public async Task ProviderFault_RetriesAnEntireBatchAndMainCharacterGateDiscardsIt()
    {
        var f = new CharacterCaptureFixtures(); f.Join(); QualityStart(f); Equipment(f, 21, 3, 2); QualityFinish(f);
        var snapshot = f.Snapshot(); using var directory = new DashboardStorageFixtures.DirectoryScope(); var fail = true;
        var host = new DashboardSessionHost(Store(directory), value => fail ? throw new InvalidOperationException("fixture") : Context().Resolve(value));
        await host.LoadAsync(Start.UtcDateTime);
        Func<Task> apply = async () => await host.ApplyAsync(snapshot, Start.AddMinutes(30).UtcDateTime);
        await apply.Should().ThrowAsync<InvalidOperationException>(); host.Current.Files.Should().BeEmpty();
        fail = false; await apply(); host.Current.Files.SelectMany(x => x.Entries).Should().HaveCount(3); await host.SaveAsync();
        using var other = new DashboardStorageFixtures.DirectoryScope(); var gated = new DashboardSessionHost(Store(other), Context().Resolve,
            trackingAllowed: _ => false);
        await gated.LoadAsync(Start.UtcDateTime); await gated.ApplyAsync(snapshot, Start.AddMinutes(30).UtcDateTime, mainTrackingCharacterName: "Bob");
        gated.Current.Files.SelectMany(x => x.Entries).Should().BeEmpty();
    }

    [TestCase(false)] [TestCase(true)]
    public async Task IncompleteOrUnknownBatch_IsAtomicAndExplicit(bool unknown)
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var host = new DashboardSessionHost(Store(directory), _ => new(0, 0, 4));
        await host.LoadAsync(Start.UtcDateTime);
        var value = DashboardStorageFixtures.Value(2) with { ValueKind = null, ReceivedAtUtc = Start.AddSeconds(2),
            DashboardEconomy = new([new(12, 10), new(unknown ? 99 : 13, 0, 1, 2)]) { HasIncompleteEvidence = !unknown } };
        await host.ApplyAsync(DashboardStorageFixtures.Snapshot(DashboardStorageFixtures.Join(1), value), Start.AddMinutes(1).UtcDateTime);
        host.Current.Files.Single().Entries.Should().BeEmpty(); host.Current.HasIncompleteContext.Should().BeTrue();
        await host.SaveAsync(); var restarted = new DashboardSessionHost(Store(directory), _ => new(0, 0, 4));
        await restarted.LoadAsync(Start.AddMinutes(1).UtcDateTime); restarted.Current.HasIncompleteContext.Should().BeTrue();
    }

    [Test]
    public void PacketArrays_MatchCurrentParserAndEquipmentBoundReportsMissingEvidence()
    {
        var f = new CharacterCaptureFixtures(); f.Join();
        Request(f, OperationCodes.ActionOnBuildingStart, new() { [2] = 6, [4] = 10_000L, [5] = new short[] { 1, 2 },
            [6] = new long[] { 1, (long)int.MaxValue + 1, 2 }, [13] = (byte)1 });
        Event(f, EventCodes.ItemRerollQualityFinished, new() { [4] = (short)1 });
        var result = f.Snapshot().SessionEvents.Last().DashboardEconomy;
        result.Entries.Single(x => x.ValueType == 14).ItemQuantity.Should().Be(3);
        Request(f, OperationCodes.ActionOnBuildingStart, new() { [2] = 6, [4] = 10_000L, [5] = new object[] { 1, 2 } });
        Event(f, EventCodes.ItemRerollQualityFinished, new() { [4] = (short)1 });
        f.Snapshot().SessionEvents.Count(x => x.DashboardEconomy is not null).Should().Be(1);
        Request(f, OperationCodes.ActionOnBuildingStart, new() { [2] = 6, [4] = 10_000L, [5] = new long[32769] });
        Event(f, EventCodes.ItemRerollQualityFinished, new());
        f.Snapshot().SessionEvents.Last().DashboardEconomy.HasIncompleteEvidence.Should().BeTrue();
    }

    private sealed record LegacyEvent(long Sequence, DateTimeOffset ObservedAt, TrackingSessionEventKind Kind,
        TrackingSessionValueKind? ValueKind, double Value);

    [Test]
    public async Task AdditiveBatch_LegacyReadersAndOmittedFieldsStayReadable()
    {
        var f = new CharacterCaptureFixtures(); f.Join(); QualityStart(f); Equipment(f, 21, 3, 2); QualityFinish(f);
        var json = System.Text.Json.Nodes.JsonNode.Parse(CaptureIpcProtocol.SerializeUpdate(1,
            new TrackingSessionUpdate(Start, TrackingSessionStatus.Capturing, f.Snapshot())))!;
        var rows = json["Update"]!["Snapshot"]!["SessionEvents"]!.AsArray();
        var options = new System.Text.Json.JsonSerializerOptions { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };
        var legacy = System.Text.Json.JsonSerializer.Deserialize<LegacyEvent>(rows.Last()!.ToJsonString(), options)!;
        legacy.Kind.Should().Be(TrackingSessionEventKind.ValueGained); legacy.ValueKind.Should().BeNull(); legacy.Value.Should().Be(0);
        foreach (var row in rows) row!.AsObject().Remove("DashboardEconomy");
        var snapshot = CaptureIpcProtocol.Deserialize(json.ToJsonString()).Update!.Snapshot!;
        snapshot.SessionEvents.Should().OnlyContain(x => x.DashboardEconomy == null);
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var host = new DashboardSessionHost(Store(directory), Context().Resolve);
        await host.LoadAsync(Start.UtcDateTime); await host.ApplyAsync(snapshot, Start.AddMinutes(30).UtcDateTime);
        host.Current.Files.Single().Entries.Should().BeEmpty(); host.Current.HasIncompleteContext.Should().BeTrue();
    }

    [Test]
    public async Task MapReset_DiscardsAnEarlierBatchAsOneUnit()
    {
        var f = new CharacterCaptureFixtures(); f.Join(); QualityStart(f); Equipment(f, 21, 3, 2); QualityFinish(f);
        f.Join(map: "2002");
        Request(f, OperationCodes.ActionOnBuildingStart, new() { [0] = 1L, [1] = 10L, [2] = 8, [17] = 300_000L });
        Event(f, EventCodes.ActionOnBuildingFinished, new() { [0] = 100L, [2] = 10L, [4] = 8 });
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var host = new DashboardSessionHost(Store(directory), Context().Resolve);
        await host.LoadAsync(Start.UtcDateTime); await host.ApplyAsync(f.Snapshot(), Start.AddMinutes(30).UtcDateTime, resetOnMapChange: true);
        host.Current.Files.Should().ContainSingle(); host.Current.Files.Single().Entries.Should().ContainSingle().Which.ValueType.Should().Be(15);
        host.Current.Files.Single().Entries[0].MapType.Should().Be(7);
    }

    [TestCase(false)] [TestCase(true)]
    public void ReSpec_RequiresCurrentTotalAndKeepsNegativeSpending(bool hasTotal)
    {
        var f = new CharacterCaptureFixtures(); f.Join(); var parameters = new Dictionary<byte, object> { [2] = -120_000L, [3] = 40_000L };
        if (hasTotal) parameters[0] = new long[] { 0, 100_000L };
        Event(f, EventCodes.UpdateReSpecPoints, parameters);
        var values = f.Snapshot().SessionEvents.Where(x => x.Kind == TrackingSessionEventKind.ValueGained).ToArray();
        values.Select(x => x.Value).Should().Equal(hasTotal ? new double[] { -12, 4 } : []);
    }

    [TestCase(-1)] [TestCase(0)] [TestCase(1)] [TestCase(2)] [TestCase(5)] [TestCase(99)]
    public void SourceQuality_FollowsTheActualWindowsTableDefaultRatherThanEquipmentMapping(int raw)
    {
        var expected = (int)StatisticsAnalysisTool.Common.FrequentlyValues.ItemQualities.FirstOrDefault(x => x.Value == raw).Key;
        var f = new CharacterCaptureFixtures(); f.Join();
        Request(f, OperationCodes.ActionOnBuildingStart, new() { [2] = 6, [4] = 10_000L, [5] = 10L, [6] = 2, [13] = raw });
        Event(f, EventCodes.ItemRerollQualityFinished, new() { [4] = 10L });
        var attempts = f.Snapshot().SessionEvents.Last().DashboardEconomy.Entries.Where(x => x.ValueType == 14).ToArray();
        if (expected is >= 0 and < 4) attempts.Should().Equal(new TrackingDashboardEconomyEntry(14, 0, expected, 2));
        else attempts.Should().BeEmpty();
    }

    [Test]
    public void ScalarPacketFields_PreserveUnsignedCostsRejectFloatsRequireCompletionUserAndBoolProc()
    {
        var f = new CharacterCaptureFixtures(); f.Join();
        Request(f, OperationCodes.ActionOnBuildingStart, new() { [0] = 1L, [1] = 10L, [2] = 8, [17] = 100_000d });
        Event(f, EventCodes.ActionOnBuildingFinished, new() { [0] = 100L, [2] = 10L, [4] = 8 });
        f.Snapshot().SessionEvents.Should().NotContain(x => x.DashboardEconomy != null);
        Request(f, OperationCodes.ActionOnBuildingStart, new() { [0] = (uint)1, [1] = (ushort)10, [2] = 8, [17] = (uint)4_000_000_000 });
        Event(f, EventCodes.RerollItemTraitValueFinished, new() { [0] = 100L, [2] = 10L, [6] = 1 });
        Event(f, EventCodes.ActionOnBuildingFinished, new() { [2] = 10L, [4] = 8 });
        f.Snapshot().SessionEvents.Should().NotContain(x => x.DashboardEconomy != null);
        Event(f, EventCodes.ActionOnBuildingFinished, new() { [0] = 100L, [2] = 10L, [4] = 8 });
        f.Snapshot().SessionEvents.Last().DashboardEconomy.Entries.Should().Equal(new TrackingDashboardEconomyEntry(15, 400_000), new(16, ItemQuantity: 1));
    }

    [Test]
    public async Task StrictWorldProvider_ResolvesBatchBetweenChangeClusterAndJoinFromItsFrozenFold()
    {
        var f = new CharacterCaptureFixtures();
        f.Accumulator.Add(new ResponsePacket((short)OperationCodes.ChangeCluster, new() { [0] = "1001" }), f.Next());
        f.Join(); Request(f, OperationCodes.RegisterToObject, new() { [0] = 10L });
        Request(f, OperationCodes.ActionOnBuildingStart, new() { [1] = 10L, [4] = 200_000L });
        f.Accumulator.Add(new ResponsePacket((short)OperationCodes.ChangeCluster, new() { [0] = "@ARENA@id" }), f.Next());
        Event(f, EventCodes.ActionOnBuildingFinished, new() { [0] = 100L, [2] = 10L, [4] = 2 });
        f.Join("Bob", map: "@DRAGONAREA@id");
        var provider = new DashboardLocationEvidenceProvider(new DashboardWorldCatalog([new("1001", "Forest", "OPENWORLD_BLACK")]),
            System.Globalization.CultureInfo.InvariantCulture, key => key);
        using var directory = new DashboardStorageFixtures.DirectoryScope();
        var host = new DashboardSessionHost(Store(directory), new DashboardEntryContextResolver(provider.Resolve).Resolve);
        await host.LoadAsync(Start.UtcDateTime); await host.ApplyAsync(f.Snapshot(), Start.AddMinutes(30).UtcDateTime);
        var entry = host.Current.Files.SelectMany(x => x.Entries).Should().ContainSingle().Subject;
        entry.MapType.Should().Be(7); entry.ClusterMode.Should().Be(4); entry.Value.Should().Be(20);
        host.Current.HasIncompleteContext.Should().BeFalse();
    }
}

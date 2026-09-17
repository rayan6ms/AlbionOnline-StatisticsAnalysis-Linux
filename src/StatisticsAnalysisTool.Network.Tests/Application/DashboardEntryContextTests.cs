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
public class DashboardEntryContextTests
{
    private static TrackingSessionEvent Value(TrackingSessionValueKind kind = TrackingSessionValueKind.Fame)
        => new(2, Start.AddSeconds(2), TrackingSessionEventKind.ValueGained, kind, 10)
        { ReceivedAtUtc = Start.AddMinutes(20), CityFaction = 0, Zone = new("1001", "1001") };
    private static DashboardEntryContextResolver Context() => new(value => value.Zone?.MapIndex switch
    {
        "1001" => new DashboardLocationEvidence(0, 4), "2002" => new DashboardLocationEvidence(7, 0), _ => null
    });
    private static DashboardSessionRecordStore Store(DashboardStorageFixtures.DirectoryScope directory)
        => new(directory.Path, AlbionServerLocation.Europe);

    [TestCase(1, 1, 2)] [TestCase(2, 2, 1)] [TestCase(3, 4, 3)] [TestCase(4, 3, 4)]
    [TestCase(5, 5, 5)] [TestCase(6, 6, 6)] [TestCase(0, 0, 0)] [TestCase(255, 0, 0)]
    public void FactionMapping_PreservesBothAuditedWindowsWireContracts(int raw, int standing, int currency)
    {
        TrackingFactionMapping.Standing(raw).Should().Be(standing); TrackingFactionMapping.Currency(raw).Should().Be(currency);
        var fixture = new CharacterCaptureFixtures(); fixture.Join();
        fixture.Accumulator.Add(new EventPacket((short) EventCodes.UpdateFactionStanding,
            new() { [0] = (byte)raw, [1] = 120_000L, [2] = 90_000L }), fixture.Next(), Start.AddMinutes(10));
        fixture.Accumulator.Add(new EventPacket((short) EventCodes.UpdateCurrency,
            new() { [2] = (byte)raw, [3] = 230_000L, [4] = 990_000L }), fixture.Next(), Start.AddMinutes(11));
        var values = fixture.Snapshot().SessionEvents.Where(x => x.Kind == TrackingSessionEventKind.ValueGained).ToArray();
        values.Select(x => x.CityFaction).Should().Equal(standing, currency);
        values.Select(x => x.Value).Should().Equal(12, 23); // no premium or rank-point substitution
    }

    [TestCase(0, 0, 0, DashboardContentType.Others)]
    [TestCase(0, 0, 4, DashboardContentType.OpenWorld)]
    [TestCase(0, 0, 5, DashboardContentType.AvalonianRoads)]
    [TestCase(1, 1, 4, DashboardContentType.SoloDungeon)]
    [TestCase(1, 2, 4, DashboardContentType.StandardDungeon)]
    [TestCase(1, 3, 4, DashboardContentType.AvalonDungeon)]
    [TestCase(1, 0, 4, DashboardContentType.Others)]
    [TestCase(2, 0, 0, DashboardContentType.HellGate)]
    [TestCase(3, 0, 0, DashboardContentType.CorruptedDungeon)]
    [TestCase(4, 0, 4, DashboardContentType.Others)]
    [TestCase(5, 0, 4, DashboardContentType.Others)]
    [TestCase(6, 0, 0, DashboardContentType.Expedition)]
    [TestCase(7, 0, 0, DashboardContentType.Arena)]
    [TestCase(8, 0, 0, DashboardContentType.Mists)]
    [TestCase(9, 0, 0, DashboardContentType.MistsDungeon)]
    [TestCase(10, 0, 0, DashboardContentType.AbyssalDepths)]
    [TestCase(11, 0, 0, DashboardContentType.AncientLands)]
    [TestCase(12, 0, 0, DashboardContentType.StaticDungeon)]
    [TestCase(99, 3, 4, DashboardContentType.Others)]
    public void ContentClassification_PreservesCurrentMapDungeonAndClusterPrecedence(int map, int dungeon, int cluster, DashboardContentType expected)
        => DashboardContentClassifier.Resolve(map, dungeon, cluster).Should().Be(expected);

    [TestCase(0, 0)] [TestCase(2, 4)] [TestCase(3, 5)] [TestCase(6, 6)] [TestCase(7, 0)]
    [TestCase(8, 7)] [TestCase(9, 8)] [TestCase(10, 9)] [TestCase(11, 10)] [TestCase(12, 0)]
    public void NonRandomDungeonMapping_DoesNotReadCurrentOrDetectedDungeonState(int map, int expected)
        => DashboardEntryContextResolver.ResolveDungeonMode(map, () => throw new Exception("active"), () => throw new Exception("detected"))
            .Should().Be(expected);

    [TestCase(1)] [TestCase(2)] [TestCase(3)]
    public void RandomDungeonMapping_UsesValidActiveModeWithoutInvokingFallback(int active)
        => DashboardEntryContextResolver.ResolveDungeonMode(1, () => active, () => throw new Exception("detected")).Should().Be(active);

    [TestCase(0, 2, 2)] [TestCase(4, 3, 3)] [TestCase(11, 4, 0)] [TestCase(0, 0, 0)]
    public void RandomDungeonMapping_UsesOnlyRecognizedFallbackModes(int active, int detected, int expected)
        => DashboardEntryContextResolver.ResolveDungeonMode(1, () => active, () => detected).Should().Be(expected);

    [Test]
    public void MissingEvidence_DoesNotBorrowContextFromCurrentPlayerOrAssumeRandomMode()
    {
        Context().Resolve(Value() with { ReceivedAtUtc = null }).Should().BeNull();
        Context().Resolve(Value() with { Zone = null }).Should().BeNull();
        Context().Resolve(Value(TrackingSessionValueKind.FactionFame) with { CityFaction = null }).Should().BeNull();
        Context().Resolve(Value(TrackingSessionValueKind.FactionPoints) with { CityFaction = 99 }).Should().BeNull();
        new DashboardEntryContextResolver(_ => new(1, 4)).Resolve(Value()).Should().BeNull();
        new DashboardEntryContextResolver(_ => new(1, 4, 0, 0)).Resolve(Value())!.DungeonMode.Should().Be(0);
        new DashboardEntryContextResolver(_ => new(12, 4)).Resolve(Value())!.DungeonMode.Should().Be(0);
    }

    [Test]
    public void PacketTimestampAlone_DoesNotCertifyServerReceiptTime()
    {
        var accumulator = new TrackingPacketAccumulator();
        accumulator.Add(new EventPacket((short) EventCodes.UpdateFame, new() { [2] = 100_000L }), Start);
        var value = accumulator.CreateSnapshot(Start).SessionEvents.Single();
        value.ReceivedAtUtc.Should().BeNull(); Context().Resolve(value).Should().BeNull();
        accumulator.Add(new EventPacket((short) EventCodes.UpdateFame, new() { [2] = 100_000L }));
        accumulator.CreateSnapshot(DateTimeOffset.UtcNow).SessionEvents.Last().ReceivedAtUtc.Should().NotBeNull();
    }

    [Test]
    public async Task ProducerAndHost_UseFrozenZoneFactionAndReceiptTimeAcrossALaterCharacterSwitchAndRestart()
    {
        var fixture = new CharacterCaptureFixtures(); fixture.Join();
        fixture.Accumulator.Add(new EventPacket((short) EventCodes.UpdateFactionStanding,
            new() { [0] = (byte)3, [1] = 120_000L }), Start.AddSeconds(2), Start.AddMinutes(20));
        fixture.Join("Bob", map: "2002", at: Start.AddMinutes(25));
        var raw = fixture.Snapshot(); var value = raw.SessionEvents.Single(x => x.ValueKind == TrackingSessionValueKind.FactionFame);
        value.Zone.MapIndex.Should().Be("1001"); value.Player.CharacterName.Should().Be("Alice"); value.CityFaction.Should().Be(4);
        value.ObservedAt.Should().Be(Start.AddSeconds(2)); value.ReceivedAtUtc.Should().Be(Start.AddMinutes(20));
        var snapshot = CaptureIpcProtocol.Deserialize(CaptureIpcProtocol.SerializeUpdate(1,
            new TrackingSessionUpdate(Start, TrackingSessionStatus.Capturing, raw))).Update!.Snapshot!;
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var host = new DashboardSessionHost(Store(directory), Context().Resolve);
        await host.LoadAsync(Start.UtcDateTime); await host.ApplyAsync(snapshot, Start.AddMinutes(30).UtcDateTime); await host.SaveAsync();
        var entry = host.Current.Files.SelectMany(x => x.Entries).Should().ContainSingle().Subject;
        entry.OccurredAtUtc.Should().Be(Start.AddMinutes(20).UtcDateTime); entry.CityFaction.Should().Be(4);
        entry.ClusterMode.Should().Be(4); entry.MapType.Should().Be(0); host.Current.HasIncompleteContext.Should().BeFalse();
        var restarted = new DashboardSessionHost(Store(directory), Context().Resolve); await restarted.LoadAsync(Start.AddMinutes(30).UtcDateTime);
        await restarted.ApplyAsync(snapshot, Start.AddMinutes(30).UtcDateTime);
        restarted.Current.Files.SelectMany(x => x.Entries).Should().ContainSingle().Which.Should().BeEquivalentTo(entry);
    }

    [Test]
    public async Task LegacyIpcDefaults_StayReadableButCannotCertifyStrictEntryContext()
    {
        var fixture = new CharacterCaptureFixtures(); fixture.Join(); fixture.Value();
        var json = System.Text.Json.Nodes.JsonNode.Parse(CaptureIpcProtocol.SerializeUpdate(1,
            new TrackingSessionUpdate(Start, TrackingSessionStatus.Capturing, fixture.Snapshot())))!;
        foreach (var row in json["Update"]!["Snapshot"]!["SessionEvents"]!.AsArray())
        { row!.AsObject().Remove("ReceivedAtUtc"); row.AsObject().Remove("CityFaction"); if (row["ValueKind"] is not null) row["Zone"] = null; }
        var snapshot = CaptureIpcProtocol.Deserialize(json.ToJsonString()).Update!.Snapshot!;
        var value = snapshot.SessionEvents.Single(x => x.Kind == TrackingSessionEventKind.ValueGained);
        value.ReceivedAtUtc.Should().BeNull(); value.CityFaction.Should().BeNull();
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var host = new DashboardSessionHost(Store(directory), Context().Resolve);
        await host.LoadAsync(Start.UtcDateTime); await host.ApplyAsync(snapshot, Start.AddMinutes(1).UtcDateTime);
        host.Current.Files.SelectMany(x => x.Entries).Should().BeEmpty(); host.Current.HasIncompleteContext.Should().BeTrue();
    }

    [Test]
    public async Task LegacyDiagnosticClockFallback_IsExplicitlyIncompleteAndReplayCannotDuplicateIt()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var host = new DashboardSessionHost(Store(directory), _ => new(0, 0, 4));
        await host.LoadAsync(Start.UtcDateTime);
        var snapshot = DashboardStorageFixtures.Snapshot(DashboardStorageFixtures.Join(1), DashboardStorageFixtures.Value(2));
        await host.ApplyAsync(snapshot, Start.AddMinutes(1).UtcDateTime); await host.SaveAsync();
        host.Current.Files.SelectMany(x => x.Entries).Should().ContainSingle().Which.OccurredAtUtc.Should().Be(Start.AddSeconds(2).UtcDateTime);
        host.Current.HasIncompleteContext.Should().BeTrue(); await host.ApplyAsync(snapshot, Start.AddMinutes(1).UtcDateTime);
        host.Current.Files.SelectMany(x => x.Entries).Should().ContainSingle();
    }

    [Test]
    public async Task ContextProviderFailure_KeepsCandidateSessionEntriesAndCursorRetryable()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var fail = true;
        var context = new DashboardEntryContextResolver(value => fail ? throw new InvalidOperationException("fixture") : new(0, 4));
        var host = new DashboardSessionHost(Store(directory), context.Resolve); await host.LoadAsync(Start.UtcDateTime);
        var fixture = new CharacterCaptureFixtures(); fixture.Join(); fixture.Value();
        await ((Func<Task>)(() => host.ApplyAsync(fixture.Snapshot(), Start.UtcDateTime))).Should().ThrowAsync<InvalidOperationException>();
        host.Current.Files.Should().BeEmpty(); fail = false; await host.ApplyAsync(fixture.Snapshot(), Start.UtcDateTime);
        host.Current.Files.SelectMany(x => x.Entries).Should().ContainSingle();
    }
}

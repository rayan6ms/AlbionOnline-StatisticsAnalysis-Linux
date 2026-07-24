using System.Text.Json;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Dungeons;
using StatisticsAnalysisTool.ApplicationCore.MapHistory;
using StatisticsAnalysisTool.ApplicationCore.Party;
using StatisticsAnalysisTool.Network;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public sealed class CurrentIpcCaptureAdaptersBatch2V10Tests
{
    private static readonly JsonSerializerOptions IpcJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    [Test]
    public void MapHistoryCapturePipeline_ReplaysTransitions_PreservesSnapshotLocation_AndHandlesLateAttach()
    {
        var t0 = new DateTimeOffset(2026, 11, 26, 15, 0, 0, TimeSpan.Zero);
        var accumulator = new TrackingPacketAccumulator();
        accumulator.SetCurrentServer(AlbionServerLocation.Europe);

        // Transition 1: Martlock (3005)
        accumulator.Add(
            new ResponsePacket((short)OperationCodes.ChangeCluster, new Dictionary<byte, object>
            {
                [0] = "3005",
                [1] = "PLAYERCITY",
                [2] = ""
            }),
            t0, t0);
        accumulator.Add(
            new ResponsePacket((short)OperationCodes.Join, new Dictionary<byte, object>
            {
                [2] = "Explorer",
                [8] = "3005"
            }),
            t0.AddSeconds(1), t0.AddSeconds(1));

        // Transition 2: Astolat (4001)
        accumulator.Add(
            new ResponsePacket((short)OperationCodes.ChangeCluster, new Dictionary<byte, object>
            {
                [0] = "4001",
                [1] = "OPENPVP_BLACK_4",
                [2] = ""
            }),
            t0.AddSeconds(10), t0.AddSeconds(10));
        accumulator.Add(
            new ResponsePacket((short)OperationCodes.Join, new Dictionary<byte, object>
            {
                [2] = "Explorer",
                [8] = "4001"
            }),
            t0.AddSeconds(11), t0.AddSeconds(11));

        var snapshot = RoundTripIpc(accumulator.CreateSnapshot(t0.AddSeconds(12)) with { CaptureStartedAt = t0 });

        var world = new Dictionary<string, CurrentWorldClusterMetadata>(StringComparer.Ordinal)
        {
            ["3005"] = new("Martlock", "Martlock", "PLAYERCITY", "3005_WRL_SW_T1_CITY"),
            ["4001"] = new("Astolat", "Astolat", "OPENPVP_BLACK_4", "4001_WRL_T8_BLACK")
        };

        var service = new CurrentMapHistoryService();
        var adapter = new CurrentMapHistoryCaptureAdapter(service, idx => world.GetValueOrDefault(idx));

        var first = adapter.Apply(snapshot);
        first.ProcessedMapTransitionCount.Should().Be(2);
        first.HasSequenceGap.Should().BeFalse();
        service.Entries.Should().HaveCount(2);
        service.Entries[0].UniqueName.Should().Be("Astolat");
        service.Entries[1].UniqueName.Should().Be("Martlock");
        service.SnapshotLocationBeforeClusterChange.Should().Be("Martlock");

        // Idempotent replay
        adapter.Apply(snapshot).ProcessedMapTransitionCount.Should().Be(0);

        // Late-attachment gap with LatestZoneTransition fallback
        var lateService = new CurrentMapHistoryService();
        var lateAdapter = new CurrentMapHistoryCaptureAdapter(lateService, idx => world.GetValueOrDefault(idx));
        var lateSnapshot = snapshot with { SessionEvents = [] };
        var late = lateAdapter.Apply(lateSnapshot);
        late.HasSequenceGap.Should().BeTrue();
        late.ProcessedMapTransitionCount.Should().Be(1);
        lateService.CurrentCluster.UniqueName.Should().Be("Astolat");
    }

    [Test]
    public void PartyCapturePipeline_TracksMembershipEquipmentInspectionsDeathAlerts_AndClusterReset()
    {
        var t0 = new DateTimeOffset(2026, 11, 26, 15, 0, 0, TimeSpan.Zero);
        var aliceGuid = Guid.NewGuid();
        var bobGuid = Guid.NewGuid();
        var accumulator = new TrackingPacketAccumulator();
        accumulator.SetCurrentServer(AlbionServerLocation.Europe);

        // Join as local player Alice
        accumulator.Add(
            new ResponsePacket((short)OperationCodes.Join, new Dictionary<byte, object>
            {
                [0] = 10L,
                [1] = aliceGuid.ToByteArray(),
                [2] = "Alice",
                [8] = "3005",
                [54] = aliceGuid.ToByteArray()
            }),
            t0, t0);

        // PartyJoined with Alice + Bob
        var partyGuidBytes = aliceGuid.ToByteArray().Concat(bobGuid.ToByteArray()).ToArray();
        accumulator.Add(
            new EventPacket((short)EventCodes.PartyJoined, new Dictionary<byte, object>
            {
                [8] = partyGuidBytes,
                [9] = new[] { "Alice", "Bob" }
            }),
            t0.AddSeconds(1), t0.AddSeconds(1));

        // NewCharacter for Bob with T8 2H weapon (slot 0 = itemIndex 100)
        accumulator.Add(
            new EventPacket((short)EventCodes.NewCharacter, new Dictionary<byte, object>
            {
                [0] = 20L,
                [1] = "Bob",
                [7] = bobGuid.ToByteArray(),
                [40] = new[] { 100, 0, 101, 102, 103, 0, 104, 0, 0, 0 }
            }),
            t0.AddSeconds(2), t0.AddSeconds(2));

        // Inspection response for Bob
        accumulator.Add(
            new ResponsePacket((short)OperationCodes.GetCharacterEquipment, new Dictionary<byte, object>
            {
                [0] = 20L,
                [1] = bobGuid.ToByteArray(),
                [2] = "Bob"
            }),
            t0.AddSeconds(3), t0.AddSeconds(3));

        var snapshot1 = RoundTripIpc(accumulator.CreateSnapshot(t0.AddSeconds(4)) with { CaptureStartedAt = t0 });

        var service = new CurrentPartyService();
        var adapter = new CurrentPartyCaptureAdapter(
            service,
            idx => idx switch
            {
                100 => new CurrentPartyItemSlot(100, "T8_2H_AXE", 8, 0, CurrentPartyArtefactType.None, IsWeapon: true, IsTwoHanded: true),
                101 => new CurrentPartyItemSlot(101, "T8_HEAD_PLATE_SET1", 8, 0),
                102 => new CurrentPartyItemSlot(102, "T8_ARMOR_PLATE_SET1", 8, 0),
                103 => new CurrentPartyItemSlot(103, "T8_SHOES_PLATE_SET1", 8, 0),
                104 => new CurrentPartyItemSlot(104, "T8_CAPE", 8, 0),
                _ => null
            });

        var res1 = adapter.Apply(snapshot1);
        res1.ProcessedEntityEventCount.Should().Be(4);
        res1.HasSequenceGap.Should().BeFalse();

        var partySnap = service.CreateSnapshot();
        partySnap.Members.Should().HaveCount(2);
        var bob = partySnap.Members.Single(m => m.Username == "Bob");
        bob.IsPlayerInspected.Should().BeTrue();
        bob.AverageBasicItemPower.Should().BeGreaterThan(0d);

        // Enable death alert for Bob, then feed Died event + ChangeCluster
        service.SetDeathAlertActive(bobGuid, true).Should().BeTrue();
        accumulator.Add(
            new EventPacket((short)EventCodes.Died, new Dictionary<byte, object>
            {
                [2] = "Bob",
                [3] = "EvilGanker"
            }),
            t0.AddSeconds(5), t0.AddSeconds(5));
        accumulator.Add(
            new ResponsePacket((short)OperationCodes.ChangeCluster, new Dictionary<byte, object>
            {
                [0] = "4001",
                [1] = "OPENPVP_BLACK_4"
            }),
            t0.AddSeconds(6), t0.AddSeconds(6));

        var snapshot2 = RoundTripIpc(accumulator.CreateSnapshot(t0.AddSeconds(7)) with { CaptureStartedAt = t0 });
        var res2 = adapter.Apply(snapshot2);
        res2.TriggeredDeathAlertPlayers.Should().Equal("Bob");

        var afterReset = service.CreateSnapshot();
        afterReset.Members.Single(m => m.Username == "Bob").IsPlayerInspected.Should().BeFalse();
        afterReset.Members.Single(m => m.Username == "Alice").IsPlayerInspected.Should().BeTrue();

        // Idempotent replay
        adapter.Apply(snapshot2).ProcessedEntityEventCount.Should().Be(0);
    }

    [Test]
    public void DungeonCapturePipeline_TracksExitLevel_EntersRun_RecordsChestAndFame_AndCompletesOnExit()
    {
        var t0 = new DateTimeOffset(2026, 11, 26, 15, 0, 0, TimeSpan.Zero);
        var dungeonGuid = Guid.NewGuid();
        var playerGuid = Guid.NewGuid();
        var accumulator = new TrackingPacketAccumulator();
        accumulator.SetCurrentServer(AlbionServerLocation.Europe);

        // Join open world first
        accumulator.Add(
            new ResponsePacket((short)OperationCodes.Join, new Dictionary<byte, object>
            {
                [0] = 10L,
                [1] = playerGuid.ToByteArray(),
                [2] = "Dungeoneer",
                [8] = "4001",
                [54] = playerGuid.ToByteArray()
            }),
            t0, t0);

        // Discover random dungeon exit with v10 field-9 level = 2
        accumulator.Add(
            new EventPacket((short)EventCodes.NewRandomDungeonExit, new Dictionary<byte, object>
            {
                [0] = 42,
                [1] = new float[] { 10f, 20f },
                [3] = "EXP_SOLO_MOR_01",
                [4] = "SOLO",
                [9] = 2,
                [10] = false
            }),
            t0.AddSeconds(1), t0.AddSeconds(1));

        // Select exit 42
        accumulator.Add(
            new RequestPacket((short)OperationCodes.ExitEnterStart, new Dictionary<byte, object>
            {
                [1] = 42
            }),
            t0.AddSeconds(2), t0.AddSeconds(2));

        // Enter random dungeon
        accumulator.Add(
            new ResponsePacket((short)OperationCodes.Join, new Dictionary<byte, object>
            {
                [0] = 10L,
                [1] = playerGuid.ToByteArray(),
                [2] = "Dungeoneer",
                [8] = $"RANDOMDUNGEON@{dungeonGuid}",
                [54] = playerGuid.ToByteArray(),
                [64] = new float[] { 10f, 20f },
                [65] = "4001"
            }),
            t0.AddSeconds(3), t0.AddSeconds(3));

        // Discover and open a dungeon chest + earn fame
        accumulator.Add(
            new EventPacket((short)EventCodes.NewLootChest, new Dictionary<byte, object>
            {
                [0] = 700,
                [3] = "CHEST_UNCOMMON_SOLO"
            }),
            t0.AddSeconds(4), t0.AddSeconds(4));
        accumulator.Add(
            new EventPacket((short)EventCodes.UpdateFame, new Dictionary<byte, object>
            {
                [2] = 150_000_000L // 15,000 fame
            }),
            t0.AddSeconds(5), t0.AddSeconds(5));

        var snapshot1 = RoundTripIpc(accumulator.CreateSnapshot(t0.AddSeconds(6)) with { CaptureStartedAt = t0 });

        var host = new CurrentDungeonSessionHost();
        var adapter = new CurrentDungeonCaptureAdapter(
            host,
            ev =>
            {
                var idx = ev.JoinMapIndex ?? string.Empty;
                if (idx.StartsWith("RANDOMDUNGEON@", StringComparison.Ordinal))
                {
                    return new CurrentDungeonCaptureZoneResolution(
                        CurrentDungeonMapType.RandomDungeon,
                        dungeonGuid,
                        "4001",
                        "4001",
                        idx,
                        "RANDOM_T7",
                        "Morgana Dungeon",
                        "Morgana Dungeon",
                        "RANDOM_DUNGEON",
                        CurrentDungeonMistsRarity.Unknown,
                        CurrentDungeonTier.T7,
                        CurrentDungeonTier.Unknown);
                }

                return new CurrentDungeonCaptureZoneResolution(
                    CurrentDungeonMapType.Unknown,
                    null,
                    idx,
                    idx,
                    idx,
                    string.Empty,
                    "Astolat",
                    "Astolat",
                    "OPENPVP_BLACK_4",
                    CurrentDungeonMistsRarity.Unknown,
                    CurrentDungeonTier.T8,
                    CurrentDungeonTier.Unknown);
            });

        var res1 = adapter.Apply(snapshot1);
        res1.ProcessedDashboardDungeonEventCount.Should().Be(5);
        res1.HasSequenceGap.Should().BeFalse();

        var activeRuns = host.GetRunsSnapshot(t0.AddSeconds(6).UtcDateTime);
        activeRuns.Should().HaveCount(1);
        activeRuns[0].Status.Should().Be(CurrentDungeonStatus.Active);
        activeRuns[0].Level.Should().Be(2);
        activeRuns[0].Fame.Should().BeGreaterThan(0d);
        activeRuns[0].Events.Should().ContainSingle(e => e.Id == 700);

        // Return to open world -> completes the active run
        accumulator.Add(
            new ResponsePacket((short)OperationCodes.Join, new Dictionary<byte, object>
            {
                [0] = 10L,
                [1] = playerGuid.ToByteArray(),
                [2] = "Dungeoneer",
                [8] = "4001",
                [54] = playerGuid.ToByteArray()
            }),
            t0.AddSeconds(30), t0.AddSeconds(30));

        var snapshot2 = RoundTripIpc(accumulator.CreateSnapshot(t0.AddSeconds(31)) with { CaptureStartedAt = t0 });
        adapter.Apply(snapshot2);

        var completedRuns = host.GetRunsSnapshot(t0.AddSeconds(31).UtcDateTime);
        completedRuns.Should().ContainSingle(r => r.Status == CurrentDungeonStatus.Done);

        // Idempotent replay
        adapter.Apply(snapshot2).ProcessedDashboardDungeonEventCount.Should().Be(0);
    }

    private static TrackingPacketSnapshot RoundTripIpc(TrackingPacketSnapshot snapshot)
    {
        var json = JsonSerializer.Serialize(snapshot, IpcJsonOptions);
        return JsonSerializer.Deserialize<TrackingPacketSnapshot>(json, IpcJsonOptions)!;
    }
}

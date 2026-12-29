using System.Text.Json;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Crafting;
using StatisticsAnalysisTool.ApplicationCore.Dungeons;
using StatisticsAnalysisTool.ApplicationCore.Guild;
using StatisticsAnalysisTool.ApplicationCore.StorageHistory;
using StatisticsAnalysisTool.Network;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public sealed class CurrentIpcCaptureAdaptersV10Tests
{
    private static readonly JsonSerializerOptions IpcJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    [Test]
    public void GuildCapturePipeline_Accumulates_RoundTripsIpcV2_ReplaysIdempotently_AndDetectsGaps()
    {
        var t0 = new DateTimeOffset(2026, 11, 26, 15, 0, 0, TimeSpan.Zero);
        var accumulator = new TrackingPacketAccumulator();
        accumulator.SetCurrentServer(AlbionServerLocation.Europe);

        // Request tab 2 (Siphoned Energy) + response with 2 entries
        accumulator.Add(
            new RequestPacket((short)OperationCodes.GetGuildAccountLogs, new Dictionary<byte, object> { [1] = 2 }),
            t0, t0);
        accumulator.Add(
            new ResponsePacket((short)OperationCodes.GetGuildAccountLogs, new Dictionary<byte, object>
            {
                [0] = new[] { "Bob", "Alice" },
                [3] = new long[] { -20_000L, 50_000L }, // reversed wire order -> +5 (Alice) and -2 (Bob)
                [4] = new long[] { t0.AddMinutes(-5).UtcDateTime.Ticks, t0.AddMinutes(-10).UtcDateTime.Ticks }
            }),
            t0.AddSeconds(1), t0.AddSeconds(1));

        // Request tab 1 (Silver) + response should be ignored by Siphoned Energy tab-2 gate
        accumulator.Add(
            new RequestPacket((short)OperationCodes.GetGuildAccountLogs, new Dictionary<byte, object> { [1] = 1 }),
            t0.AddSeconds(2), t0.AddSeconds(2));
        accumulator.Add(
            new ResponsePacket((short)OperationCodes.GetGuildAccountLogs, new Dictionary<byte, object>
            {
                [0] = new[] { "Charlie" },
                [3] = new long[] { 990_000L },
                [4] = new long[] { t0.AddMinutes(-1).UtcDateTime.Ticks }
            }),
            t0.AddSeconds(3), t0.AddSeconds(3));

        var snapshot = RoundTripIpc(accumulator.CreateSnapshot(t0.AddSeconds(4)) with { CaptureStartedAt = t0 });
        snapshot.GuildLogEvents.Should().HaveCount(4);
        snapshot.LatestGuildLogEventSequence.Should().Be(4);

        var service = new CurrentGuildService();
        var adapter = new CurrentGuildCaptureAdapter(service, () => "IronOrder");

        var first = adapter.Apply(snapshot);
        first.ProcessedEventCount.Should().Be(4);
        first.AddedEntryCount.Should().Be(2);
        first.HasSequenceGap.Should().BeFalse();
        first.LastProcessedSequence.Should().Be(4);
        service.CreateSnapshot().OverviewEntries.Should().HaveCount(2);

        // Idempotent replay of same snapshot
        var repeat = adapter.Apply(snapshot);
        repeat.ProcessedEventCount.Should().Be(0);
        repeat.AddedEntryCount.Should().Be(0);
        repeat.HasSequenceGap.Should().BeFalse();

        // Sequence gap when helper evicted events and watermark jumped
        var gapSnapshot = snapshot with { GuildLogEvents = [], LatestGuildLogEventSequence = 10 };
        var gap = adapter.Apply(gapSnapshot);
        gap.HasSequenceGap.Should().BeTrue();
        gap.LastProcessedSequence.Should().Be(10);
    }

    [Test]
    public void BlackMarketCapturePipeline_CombinesStatsAndBuyOrders_RoundTripsIpcV2_AndReplaysIdempotently()
    {
        var t0 = new DateTimeOffset(2026, 11, 26, 15, 0, 0, TimeSpan.Zero);
        var accumulator = new TrackingPacketAccumulator();
        accumulator.SetCurrentServer(AlbionServerLocation.Europe);

        // Join Black Market (cluster 3003)
        accumulator.Add(
            new ResponsePacket((short)OperationCodes.Join, new Dictionary<byte, object>
            {
                [2] = "Tester",
                [8] = "3003"
            }),
            t0, t0);

        // Buy orders response (AuctionGetRequests)
        accumulator.Add(
            new ResponsePacket((short)OperationCodes.AuctionGetRequests, new Dictionary<byte, object>
            {
                [0] = new[]
                {
                    """{"ItemTypeId":"T8_MAIN_AXE","QualityLevel":2,"UnitPriceSilver":3500000000}""",
                    """{"ItemTypeId":"T8_MAIN_AXE","QualityLevel":2,"UnitPriceSilver":4100000000}"""
                }
            }),
            t0.AddSeconds(1), t0.AddSeconds(1));

        // AuctionGetItemAverageStats request (TimeRange=1 -> 7 days) + response
        var dayMinus1 = t0.UtcDateTime.Date.AddDays(-1);
        accumulator.Add(
            new RequestPacket((short)OperationCodes.AuctionGetItemAverageStats, new Dictionary<byte, object>
            {
                [1] = 1234,
                [2] = (byte)2,
                [3] = (byte)1,
                [255] = 88
            }),
            t0.AddSeconds(2), t0.AddSeconds(2));
        accumulator.Add(
            new ResponsePacket((short)OperationCodes.AuctionGetItemAverageStats, new Dictionary<byte, object>
            {
                [255] = 88,
                [0] = new byte[] { 4 },
                [1] = new long[] { 1_600_000L * 10_000L },
                [2] = new long[] { dayMinus1.AddHours(3).Ticks }
            }),
            t0.AddSeconds(3), t0.AddSeconds(3));

        var snapshot = RoundTripIpc(accumulator.CreateSnapshot(t0.AddSeconds(4)) with { CaptureStartedAt = t0 });
        snapshot.BlackMarketStatsEvents.Should().HaveCount(2);
        snapshot.LatestBlackMarketStatsEventSequence.Should().Be(2);

        var service = new CurrentBlackMarketHistoryService();
        var adapter = new CurrentBlackMarketCaptureAdapter(
            service,
            resolveByIndex: idx => idx == 1234 ? ("T8_MAIN_AXE", 8, 0) : null,
            resolveByUniqueName: _ => (1234, 8, 0));

        var first = adapter.Apply(snapshot);
        first.ProcessedStatsEventCount.Should().Be(2);
        first.ProcessedMarketEventCount.Should().BeGreaterThanOrEqualTo(1);
        first.UpdatedEntryCount.Should().Be(2); // 1 from stats + 1 from buy orders
        first.HasSequenceGap.Should().BeFalse();

        var entry = service.GetEntry("T8_MAIN_AXE", 2, t0.UtcDateTime);
        entry.Should().NotBeNull();
        entry!.CurrentBuyPrice.Should().Be(410_000UL);
        entry.Points.Should().ContainSingle(p => p.Date == dayMinus1 && p.ItemCount == 4 && p.AveragePrice == 400_000L);

        // Idempotent replay
        var repeat = adapter.Apply(snapshot);
        repeat.ProcessedStatsEventCount.Should().Be(0);
        repeat.ProcessedMarketEventCount.Should().Be(0);
        repeat.UpdatedEntryCount.Should().Be(0);
    }

    [Test]
    public void StorageHistoryCapturePipeline_RebuildsVaultFromBankItemsAndContainer_AndHandlesZoneReset()
    {
        var t0 = new DateTimeOffset(2026, 11, 26, 15, 0, 0, TimeSpan.Zero);
        var containerGuid = Guid.NewGuid();
        var accumulator = new TrackingPacketAccumulator();
        accumulator.SetCurrentServer(AlbionServerLocation.Europe);

        accumulator.Add(
            new EventPacket((short)EventCodes.BankVaultInfo, new Dictionary<byte, object>
            {
                [0] = 99L,
                [1] = "abc@3005",
                [2] = containerGuid.ToByteArray(),
                [3] = new[] { "Main Tab" },
                [4] = new[] { "ICON_BANK" },
                [5] = new[] { 1 }
            }),
            t0, t0);
        accumulator.Add(
            new EventPacket((short)EventCodes.NewEquipmentItem, new Dictionary<byte, object>
            {
                [0] = 500L,
                [1] = 1001,
                [2] = 1,
                [7] = 500_000L // durability 50.0 vs max 100
            }),
            t0.AddSeconds(1), t0.AddSeconds(1));
        accumulator.Add(
            new EventPacket((short)EventCodes.AttachItemContainer, new Dictionary<byte, object>
            {
                [0] = 99L,
                [1] = containerGuid.ToByteArray(),
                [3] = new long[] { 0L, 500L, 0L }
            }),
            t0.AddSeconds(2), t0.AddSeconds(2));

        // Join response emits ZoneReset
        accumulator.Add(
            new ResponsePacket((short)OperationCodes.Join, new Dictionary<byte, object>
            {
                [2] = "Tester",
                [8] = "3008"
            }),
            t0.AddSeconds(3), t0.AddSeconds(3));

        var snapshot = RoundTripIpc(accumulator.CreateSnapshot(t0.AddSeconds(4)) with { CaptureStartedAt = t0 });
        snapshot.StorageVaultEvents.Should().HaveCount(4);
        snapshot.LatestStorageVaultEventSequence.Should().Be(4);

        var service = new CurrentStorageHistoryService();
        var adapter = new CurrentStorageHistoryCaptureAdapter(
            service,
            resolveZone: _ => new CurrentStorageZoneMetadata("Martlock", "3005", CurrentDungeonMapType.Unknown),
            resolveItemMetadata: idx => idx == 1001
                ? new CurrentVaultItemMetadata("Elder's Battleaxe", 8, 0, 1024d, 100d, 10d, 500_000d)
                : null,
            resolveMainLocation: _ => "Martlock");

        var first = adapter.Apply(snapshot);
        first.ProcessedEventCount.Should().Be(4);
        first.HasSequenceGap.Should().BeFalse();

        service.Vaults.Should().ContainSingle(v => v.Location == "Martlock");
        var containers = service.GetDisplayContainers("Martlock");
        containers.Should().ContainSingle(c => c.Guid == containerGuid && c.Name == "Main Tab");
        containers[0].Items.Should().Contain(i => i.ItemIndex == 1001 && i.Quantity == 1);

        // Idempotent replay
        adapter.Apply(snapshot).ProcessedEventCount.Should().Be(0);
    }

    private static TrackingPacketSnapshot RoundTripIpc(TrackingPacketSnapshot snapshot)
    {
        var json = JsonSerializer.Serialize(snapshot, IpcJsonOptions);
        return JsonSerializer.Deserialize<TrackingPacketSnapshot>(json, IpcJsonOptions)!;
    }
}

using System.Text.Json;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.DamageMeter;
using StatisticsAnalysisTool.ApplicationCore.Dashboard;
using StatisticsAnalysisTool.ApplicationCore.Trade;
using StatisticsAnalysisTool.Network;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public sealed class CurrentIpcCaptureAdaptersBatch3V10Tests
{
    private static readonly JsonSerializerOptions IpcJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    [Test]
    public void GoldMarketTradeCapturePipeline_Accumulates_RoundTripsIpcV2_RecordsTrades_AndDetectsGaps()
    {
        var t0 = new DateTimeOffset(2026, 11, 26, 15, 30, 0, TimeSpan.Zero);
        var accumulator = new TrackingPacketAccumulator();
        accumulator.SetCurrentServer(AlbionServerLocation.Europe);

        accumulator.Add(
            new ResponsePacket((short)OperationCodes.Join, new Dictionary<byte, object>
            {
                [2] = "GoldTrader",
                [8] = "3005"
            }),
            t0, t0);

        // Buy 500 gold for 2,500,000 silver (using key 2)
        accumulator.Add(
            new ResponsePacket((short)OperationCodes.GoldMarketBuyGold, new Dictionary<byte, object>
            {
                [0] = 500L * 10_000L,
                [2] = 2_500_000L * 10_000L
            }),
            t0.AddSeconds(1), t0.AddSeconds(1));

        // Sell 200 gold for 1,100,000 silver (fallback to key 1 when key 2 absent)
        accumulator.Add(
            new ResponsePacket((short)OperationCodes.GoldMarketSellGold, new Dictionary<byte, object>
            {
                [0] = 200L * 10_000L,
                [1] = 1_100_000L * 10_000L
            }),
            t0.AddSeconds(2), t0.AddSeconds(2));

        var snapshot = RoundTripIpc(accumulator.CreateSnapshot(t0.AddSeconds(3)) with { CaptureStartedAt = t0 });
        snapshot.GoldMarketTradeEvents.Should().HaveCount(2);
        snapshot.LatestGoldMarketTradeEventSequence.Should().Be(2);

        var tradeSession = new TradeSessionService();
        var marketService = new MarketTradeSessionService(tradeSession);
        var adapter = new CurrentGoldMarketTradeCaptureAdapter(
            marketService,
            () => new MarketTradeCorrelationContext(IsTradeMonitoringActive: true, MarketTaxRate: 4.0));

        var first = adapter.Apply(snapshot);
        first.ProcessedEventCount.Should().Be(2);
        first.AcceptedTradeCount.Should().Be(2);
        first.HasSequenceGap.Should().BeFalse();

        var records = tradeSession.Current.Records;
        records.Should().HaveCount(2);
        records.Should().Contain(r => r.Type == TradeRecordType.InstantBuy && r.AuctionEntry != null && r.AuctionEntry.ItemTypeId == "GOLD" && r.AuctionEntry.Amount == 500);
        records.Should().Contain(r => r.Type == TradeRecordType.InstantSell && r.AuctionEntry != null && r.AuctionEntry.ItemTypeId == "GOLD" && r.AuctionEntry.Amount == 200);

        // Idempotent replay
        adapter.Apply(snapshot).ProcessedEventCount.Should().Be(0);

        // Sequence gap
        var gap = adapter.Apply(snapshot with { GoldMarketTradeEvents = [], LatestGoldMarketTradeEventSequence = 9 });
        gap.HasSequenceGap.Should().BeTrue();
        gap.LastProcessedSequence.Should().Be(9);
    }

    [Test]
    public void DamageMeterCapturePipeline_TracksStatsDamageTypesSpellsAndMobDamage_AndReplaysIdempotently()
    {
        var t0 = new DateTimeOffset(2026, 11, 26, 15, 30, 0, TimeSpan.Zero);
        var aliceGuid = Guid.NewGuid();
        var accumulator = new TrackingPacketAccumulator();
        accumulator.SetCurrentServer(AlbionServerLocation.Europe);

        // Join as local player Alice
        accumulator.Add(
            new ResponsePacket((short)OperationCodes.Join, new Dictionary<byte, object>
            {
                [0] = 10L,
                [1] = aliceGuid.ToByteArray(),
                [2] = "Alice",
                [8] = "4001",
                [54] = aliceGuid.ToByteArray()
            }),
            t0, t0);

        // Equipment update giving Alice MainHand = 888
        accumulator.Add(
            new EventPacket((short)EventCodes.CharacterEquipmentChanged, new Dictionary<byte, object>
            {
                [0] = 10L,
                [2] = new[] { 888, 0, 0, 0, 0, 0, 0, 0, 0, 0 }
            }),
            t0.AddSeconds(1), t0.AddSeconds(1));

        // Discover Mob 500 (mobIndex 77, max HP 10000)
        accumulator.Add(
            new EventPacket((short)EventCodes.NewMob, new Dictionary<byte, object>
            {
                [0] = 500L,
                [1] = 77,
                [13] = 10_000f,
                [14] = 10_000f
            }),
            t0.AddSeconds(2), t0.AddSeconds(2));

        // Alice deals 1,250 physical damage killing Mob 500 with spell 42
        accumulator.Add(
            new EventPacket((short)EventCodes.HealthUpdate, new Dictionary<byte, object>
            {
                [0] = 500L,
                [2] = -1250f,
                [3] = 0f,
                [4] = (byte)1, // Physical
                [5] = (byte)1,
                [6] = 10L,
                [7] = (short)42
            }),
            t0.AddSeconds(3), t0.AddSeconds(3));

        // Alice heals herself for 400
        accumulator.Add(
            new EventPacket((short)EventCodes.HealthUpdate, new Dictionary<byte, object>
            {
                [0] = 10L,
                [2] = 400f,
                [3] = 2000f,
                [4] = (byte)2,
                [5] = (byte)1,
                [6] = 10L,
                [7] = (short)99
            }),
            t0.AddSeconds(4), t0.AddSeconds(4));

        var snapshot = RoundTripIpc(accumulator.CreateSnapshot(t0.AddSeconds(5)) with { CaptureStartedAt = t0 });

        var tracker = new CurrentDamageStatsTracker();
        var adapter = new CurrentDamageMeterCaptureAdapter(
            tracker,
            resolveZone: z => new CurrentDamageMeterZoneContext(z?.MapIndex ?? "4001", "Astolat", DashboardContentType.OpenWorld, 8),
            resolveMobMetadata: (mobIdx, maxHp, tier) => new CurrentCombatMobMetadata(mobIdx, "MOB_BOSS_TEST", "BOSS", maxHp, tier, IsProvisional: false));

        var first = adapter.Apply(snapshot);
        first.ProcessedHealthEventCount.Should().Be(2);
        first.ProcessedMobCacheEventCount.Should().BeGreaterThanOrEqualTo(2);
        first.HasSequenceGap.Should().BeFalse();

        var stats = tracker.CreateSnapshot();
        stats.TopTotalDamage.Should().ContainSingle(e => e.PlayerName == "Alice" && e.Value == 1250);
        stats.TopSingleHits.Should().ContainSingle(e => e.PlayerName == "Alice" && e.Value == 1250);
        stats.TopEffectiveHealing.Should().ContainSingle(e => e.PlayerName == "Alice" && e.Value == 400);
        stats.TopMobKillContribution.Should().ContainSingle(e => e.PlayerName == "Alice" && e.Value == 1);
        stats.DamageTypeTotals.Should().ContainSingle(d => d.DamageType == CurrentDamageType.Physical && d.Value == 1250);

        var mobs = adapter.SnapshotMobs();
        mobs.Should().ContainSingle(m => m.MobObjectId == 500 && m.UniqueName == "MOB_BOSS_TEST" && m.Damage == 1250);
        var mobPlayer = mobs[0].Players.Single(p => p.PlayerGuid == aliceGuid);
        mobPlayer.LastContributionWeaponItemIndex.Should().Be(888);
        mobPlayer.DamageBySpell.Should().ContainKey(42).WhoseValue.Should().Be(1250);

        // Idempotent replay
        var repeat = adapter.Apply(snapshot);
        repeat.ProcessedHealthEventCount.Should().Be(0);
        repeat.ProcessedLifecycleEventCount.Should().Be(0);
        repeat.ProcessedMobCacheEventCount.Should().Be(0);
    }

    private static TrackingPacketSnapshot RoundTripIpc(TrackingPacketSnapshot snapshot)
    {
        var json = JsonSerializer.Serialize(snapshot, IpcJsonOptions);
        return JsonSerializer.Deserialize<TrackingPacketSnapshot>(json, IpcJsonOptions)!;
    }
}

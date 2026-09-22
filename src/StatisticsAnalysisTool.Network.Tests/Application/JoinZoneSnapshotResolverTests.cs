using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.LinuxIpc;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public sealed class JoinZoneSnapshotResolverTests
{
    private static readonly DateTimeOffset Start =
        new(2026, 10, 2, 12, 0, 0, TimeSpan.Zero);

    [TestCase("primary", "secondary", false, "primary")]
    [TestCase("primary", "secondary", true, "secondary")]
    [TestCase(" ", "secondary", false, "secondary")]
    [TestCase("primary", " \t", true, "primary")]
    [TestCase(null, "secondary", false, "secondary")]
    [TestCase("primary", null, true, "primary")]
    [TestCase(null, null, false, "")]
    [TestCase(" primary ", " secondary ", true, " secondary ")]
    public void ResolveSourceClusterIndex_PinsWindowsPreferenceFallbackAndWhitespace(
        string? primary, string? secondary, bool isStatic, string expected)
    {
        JoinClusterResolver.ResolveSourceClusterIndex(primary!, secondary!, isStatic)
            .Should().Be(expected);
    }

    [TestCase("DUNGEON_SAFEAREA")]
    [TestCase("DUNGEON_YELLOW")]
    [TestCase("DUNGEON_RED")]
    [TestCase("DUNGEON_BLACK_1")]
    [TestCase("DUNGEON_BLACK_2")]
    [TestCase("DUNGEON_BLACK_3")]
    [TestCase("DUNGEON_BLACK_4")]
    [TestCase("DUNGEON_BLACK_5")]
    [TestCase("DUNGEON_BLACK_6")]
    public void StaticClassification_UsesCatalogTypesAndPreservesSpecialMapPrecedence(string type)
    {
        JoinClusterResolver.IsStaticDungeon("DNG-STATIC-1", type).Should().BeTrue();
        JoinClusterResolver.IsStaticDungeon("DNG-MISTS-1", type).Should().BeFalse();
        JoinClusterResolver.IsStaticDungeon("@RANDOMDUNGEON@fixture", type).Should().BeFalse();
        JoinClusterResolver.IsStaticDungeon("@DRAGONAREA@fixture", type).Should().BeFalse();
        JoinClusterResolver.IsStaticDungeon("DNG-STATIC-1", "dungeon_red").Should().BeFalse();
    }

    [Test]
    public void Resolve_UsesCatalogRatherThanGuessingFromMapNameAndRetainsHome()
    {
        var raw = JoinClusterResolver.ExtractZone(new Dictionary<byte, object>
        {
            [8] = "DNG-STATIC-1", [65] = " primary ", [66] = " secondary ", [67] = " home "
        });
        raw.SourceClusterIndex.Should().Be(" primary ");
        JoinZoneSnapshotResolver.ResolveZone(raw, WorldCatalog.Empty).Should().Be(raw);
        var resolved = JoinZoneSnapshotResolver.ResolveZone(raw, Catalog("DNG-STATIC-1", "DUNGEON_RED"))!;
        resolved.SourceClusterIndex.Should().Be(" secondary ");
        resolved.HomeClusterIndex.Should().Be(" home ");
        resolved.JoinParentClusters.Should().Be(raw.JoinParentClusters);
        JoinZoneSnapshotResolver.ResolveZone(resolved, WorldCatalog.Empty)
            .Should().Be(raw);
        JoinZoneSnapshotResolver.ResolveZone(raw, Catalog("DNG-MISTS-1", "DUNGEON_RED"))
            .Should().Be(raw);
        JoinZoneSnapshotResolver.ResolveZone(raw, Catalog("dng-static-1", "DUNGEON_RED"))
            .Should().Be(raw);
    }

    [Test]
    public void Resolve_RoundTripsRetainedZonesAcrossEveryAffectedStreamAndTransitionExpiry()
    {
        var packets = new TrackingPacketAccumulator();
        packets.Add(new ResponsePacket((short)OperationCodes.Join,
            new Dictionary<byte, object>
            {
                [0] = 100L, [1] = Guid.NewGuid().ToByteArray(), [2] = "Local",
                [8] = "DNG-STATIC-1", [65] = "primary", [66] = "secondary", [67] = "home"
            }), Start);
        packets.Add(new EventPacket((short)EventCodes.TakeSilver,
            new Dictionary<byte, object> { [0] = 100L, [2] = 900L, [3] = 10_000L }), Start.AddSeconds(1));
        packets.Add(new EventPacket((short)EventCodes.HarvestFinished,
            new Dictionary<byte, object>
            {
                [0] = 100L, [3] = 901L, [4] = 42, [5] = 1
            }), Start.AddSeconds(2));
        packets.Add(new EventPacket((short)EventCodes.NewMob,
            new Dictionary<byte, object> { [0] = 902L, [1] = 42 }), Start.AddSeconds(3));
        packets.Add(new RequestPacket((short)OperationCodes.AuctionBuyOffer,
            new Dictionary<byte, object> { [1] = 1, [2] = 500L }), Start.AddSeconds(4));
        var snapshot = packets.CreateSnapshot(Start.AddSeconds(5));
        var combat = new DamageMeterSessionService();
        var synchronizationId = Guid.NewGuid();
        combat.SetRecoverySynchronization(synchronizationId);
        combat.Apply(snapshot);
        snapshot = snapshot with
        {
            DamageMeterRecoveryCheckpoint = combat.ExportRecoveryCheckpoint(synchronizationId) with
            {
                AutomaticSnapshots = [new TrackingDamageMeterRecoveryAutomaticSnapshot(
                    Start, snapshot.CurrentZone, [])]
            }
        };
        var update = new TrackingSessionUpdate(snapshot.CreatedAt, TrackingSessionStatus.Capturing, snapshot);
        snapshot = CaptureIpcProtocol.Deserialize(CaptureIpcProtocol.SerializeUpdate(1, update)).Update!.Snapshot!;
        var result = JoinZoneSnapshotResolver.Resolve(snapshot, Catalog("DNG-STATIC-1", "DUNGEON_RED"));
        var zones = new[] { result.CurrentZone, result.LatestZoneTransition.Zone }
            .Concat(result.SessionEvents.Select(value => value.Zone))
            .Concat(result.GatheringEvents.Select(value => value.Zone))
            .Concat(result.CombatLifecycleEvents.Select(value => value.Zone))
            .Concat(result.DungeonEvents.Select(value => value.Zone))
            .Concat(result.LoggingEvents.Select(value => value.Zone))
            .Concat(result.MarketEvents.Select(value => value.Zone))
            .Concat(result.BuildingTradeEvents.Select(value => value.Zone))
            .Where(zone => zone is not null).ToArray();
        zones.Should().OnlyContain(zone => zone.SourceClusterIndex == "secondary"
            && zone.HomeClusterIndex == "home"
            && zone.JoinParentClusters == new TrackingJoinParentClusters("primary", "secondary"));
        result.GatheringEvents.Should().ContainSingle();
        result.DungeonEvents.Should().ContainSingle();
        result.MarketEvents.Should().ContainSingle().Which.ClusterIndex.Should().Be("secondary");
        result.BuildingTradeEvents.Should().ContainSingle().Which.ClusterIndex.Should().Be("secondary");
        result.DamageMeterRecoveryCheckpoint.CurrentZone.SourceClusterIndex.Should().Be("secondary");
        result.DamageMeterRecoveryCheckpoint.AutomaticSnapshots.Single().Location
            .SourceClusterIndex.Should().Be("secondary");
        snapshot.CurrentZone.SourceClusterIndex.Should().Be("primary");
        result.Session.SilverGained.Should().Be(1);
        JoinZoneSnapshotResolver.Resolve(result, Catalog("DNG-STATIC-1", "DUNGEON_RED"))
            .Should().BeEquivalentTo(result);
        JoinZoneSnapshotResolver.Resolve(result, Catalog("DNG-STATIC-1", "DUNGEON_RED"))
            .LoggingEvents.Should().BeSameAs(result.LoggingEvents);

        var expired = packets.CreateSnapshot(Start.AddHours(2));
        expired.SessionEvents.Should().BeEmpty();
        var recovered = JoinZoneSnapshotResolver.Resolve(expired, Catalog("DNG-STATIC-1", "DUNGEON_RED"));
        recovered.CurrentZone.SourceClusterIndex.Should().Be("secondary");
        recovered.LatestZoneTransition.Zone.Should().Be(recovered.CurrentZone);
        recovered.LatestZoneTransition.Sequence.Should().Be(snapshot.LatestZoneTransition.Sequence);
        recovered.LatestZoneTransition.Baseline.Should().Be(snapshot.LatestZoneTransition.Baseline);
    }

    [Test]
    public void Resolve_LegacyV2ZoneWithoutRawParentsPreservesItsKnownSource()
    {
        var legacy = new TrackingZoneIdentity("DNG-STATIC-1", "legacy-source");
        JoinZoneSnapshotResolver.ResolveZone(legacy, Catalog("DNG-STATIC-1", "DUNGEON_RED"))
            .Should().BeSameAs(legacy);
        legacy.JoinParentClusters.Should().BeNull();
        legacy.HomeClusterIndex.Should().BeEmpty();
    }

    private static WorldCatalog Catalog(string index, string type)
        => new([new WorldCatalogEntry(index, "Fixture", type,
            string.Empty, string.Empty, string.Empty, [])]);
}

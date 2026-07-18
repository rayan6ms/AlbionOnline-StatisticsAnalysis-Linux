using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.LinuxIpc;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.Tracking;

[TestFixture]
public sealed class SilverPacketContractTests
{
    private static readonly DateTimeOffset Start =
        new(2026, 10, 2, 12, 0, 0, TimeSpan.Zero);

    [Test]
    public void Extract_MapsAllThreeTaxesAndKeepsFullyTaxedYieldAtZero()
    {
        var observation = PacketObservationExtractor.Extract(
            Silver(100, 900, 1_000_000, 100_000, 200_000, 50_000)).Single();
        observation.Value.Should().Be(65);
        observation.Properties["cluster_tax"].Should().Be(10d);
        observation.Properties["guild_tax"].Should().Be(20d);
        observation.Properties["alliance_penalty"].Should().Be(5d);
        PacketObservationExtractor.Extract(
            Silver(100, 900, 1_000_000, 800_000, 200_000, 100_000))
            .Single().Value.Should().Be(0);
    }

    [Test]
    public void Accumulator_GatesAttributionAndUsesOneNetValueAcrossSessionAndLogging()
    {
        var packets = CreateAccumulator();
        packets.Add(Silver(100, 900, 1_000_000, 100_000, 200_000, 50_000), Start.AddSeconds(1));
        packets.Add(Silver(100, 100, 500_000, 0, 0, 0), Start.AddSeconds(2));
        packets.Add(Silver(200, 901, 2_000_000, 1, 1, 1), Start.AddSeconds(3));
        packets.Add(Silver(200, 200, 5_000_000, 0, 0, 0), Start.AddSeconds(4));
        packets.Add(Silver(300, 902, 5_000_000, 0, 0, 0), Start.AddSeconds(5));
        packets.Add(new EventPacket((short)EventCodes.PartySilverGained,
            new Dictionary<byte, object> { [2] = 2_000_000L }), Start.AddSeconds(6));
        packets.Add(Silver(100, 903, 1_000_000, 900_000, 200_000, 0), Start.AddSeconds(7));
        var snapshot = packets.CreateSnapshot(Start.AddSeconds(8));

        snapshot.Session.SilverGained.Should().Be(245);
        snapshot.SessionEvents.Where(value => value.ValueKind == TrackingSessionValueKind.Silver)
            .Select(value => value.Value).Should().Equal(65, 50, 130, 0);
        snapshot.LoggingEvents[0].MultiplierInternal.Should().Be(0);
        snapshot.LoggingEvents[2].AppliedSilverTaxes.Should()
            .Be(new SilverTaxAmounts(200_000, 400_000, 100_000));
        var logging = CreateLogging();
        logging.Apply(snapshot).Statistics.TotalSilver.Should().Be(245);
        logging.Current.Notifications.Single(value => value.SourceSequence == 1)
            .Silver!.ClusterBonus.Should().Be(0);
        logging.Apply(snapshot).Statistics.TotalSilver.Should().Be(245);
        var dashboard = new DashboardSessionService(Start);
        dashboard.Apply(snapshot).Silver.Total.Should().Be(245);
    }

    [Test]
    public void Reconnect_IpcFreezesPartyTaxesWithoutRetainingTheirLocalRateSource()
    {
        var packets = CreateAccumulator();
        packets.Add(Silver(100, 900, 1_000_000, 100_000, 200_000, 50_000), Start.AddSeconds(1));
        // Tax estimates belong to the capture lifetime and survive map transitions.
        packets.Add(new ResponsePacket((short)OperationCodes.Join,
            new Dictionary<byte, object> { [0] = 100L, [8] = "next-map" }), Start.AddSeconds(2));
        packets.Add(Silver(200, 901, 2_000_000, 1, 1, 1), Start.AddSeconds(3));
        var snapshot = packets.CreateSnapshot(Start.AddSeconds(4));
        snapshot = snapshot with { LoggingEvents = [snapshot.LoggingEvents[^1]] };
        var update = new TrackingSessionUpdate(snapshot.CreatedAt,
            TrackingSessionStatus.Capturing, snapshot);
        var decoded = CaptureIpcProtocol.Deserialize(CaptureIpcProtocol.SerializeUpdate(1, update));
        decoded.ProtocolVersion.Should().Be(2);
        var result = CreateLogging().Apply(decoded.Update!.Snapshot!);
        result.Statistics.TotalSilver.Should().Be(130);
        result.HasSequenceGap.Should().BeTrue();
        result.Notifications.Single().Silver!.ClusterTax.Should().Be(20);
    }

    [Test]
    public void Logging_TaxContextUpdatesBeforeFiltersAndSurvivesOrdinaryReset()
    {
        var packets = CreateAccumulator();
        packets.Add(Silver(100, 900, 1_000_000, 100_000, 200_000, 50_000), Start.AddSeconds(1));
        packets.Add(Silver(200, 901, 2_000_000, 0, 0, 0), Start.AddSeconds(2));
        var events = packets.CreateSnapshot(Start.AddSeconds(3)).LoggingEvents;
        var service = new LoggingSessionService(Start);
        service.Record(events[0] with { AppliedSilverTaxes = null });
        service.SetTrackingOptions(LoggingTrackingOptions.WindowsDefaults with { TrackSilver = true });
        service.Record(events[1] with { AppliedSilverTaxes = null }).Statistics.TotalSilver.Should().Be(130);
        service.Reset(Start.AddSeconds(4));
        service.Record(events[1] with { Sequence = 3, AppliedSilverTaxes = null })
            .Statistics.TotalSilver.Should().Be(130);
        var restarted = packets.CreateSnapshot(Start.AddSeconds(5)) with
        {
            CaptureStartedAt = Start.AddHours(1),
            LatestLoggingEventSequence = 1,
            LoggingEvents = [events[1] with { Sequence = 1, AppliedSilverTaxes = null }]
        };
        service.Apply(restarted).Statistics.TotalSilver.Should().Be(200);
    }

    [Test]
    public void Logging_OldOrUnknownSilverContractIsSkippedAndReportedAsMissingData()
    {
        var packets = CreateAccumulator();
        packets.Add(Silver(100, 900, 1_000_000, 100_000, 200_000, 50_000));
        var value = packets.CreateSnapshot().LoggingEvents.Single();
        foreach (var version in new int?[] { null, 999 })
        {
            var result = CreateLogging().Record(value with { SilverContractVersion = version });
            result.Statistics.TotalSilver.Should().Be(0);
            result.Notifications.Should().BeEmpty();
            result.HasSequenceGap.Should().BeTrue();
        }
    }

    private static LoggingSessionService CreateLogging()
    {
        var service = new LoggingSessionService(Start);
        service.SetTrackingOptions(LoggingTrackingOptions.WindowsDefaults with { TrackSilver = true });
        return service;
    }

    private static TrackingPacketAccumulator CreateAccumulator()
    {
        var packets = new TrackingPacketAccumulator();
        packets.Add(new ResponsePacket((short)OperationCodes.Join,
            new Dictionary<byte, object>
            {
                [0] = 100L, [1] = Guid.NewGuid().ToByteArray(), [2] = "Local", [8] = "map"
            }), Start);
        var partyGuid = Guid.NewGuid();
        packets.Add(new EventPacket((short)EventCodes.PartyPlayerJoined,
            new Dictionary<byte, object> { [1] = partyGuid.ToByteArray(), [2] = "Party" }), Start);
        packets.Add(new EventPacket((short)EventCodes.NewCharacter,
            new Dictionary<byte, object>
            {
                [0] = 200L, [1] = "Party", [7] = partyGuid.ToByteArray()
            }), Start);
        return packets;
    }

    private static EventPacket Silver(long actor, long target, long gross,
        long cluster, long guild, long alliance)
        => new((short)EventCodes.TakeSilver, new Dictionary<byte, object>
        {
            [0] = actor, [2] = target, [3] = gross,
            [4] = cluster, [5] = guild, [6] = alliance
        });
}

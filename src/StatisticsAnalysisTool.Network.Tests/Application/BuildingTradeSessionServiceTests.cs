using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.ApplicationCore.Trade;
using StatisticsAnalysisTool.LinuxIpc;
using StatisticsAnalysisTool.Network;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class BuildingTradeSessionServiceTests
{
    private const long RequestTicks = 638923248000000123L;
    private static readonly DateTimeOffset CaptureStartedAt =
        new(2026, 8, 2, 16, 0, 0, TimeSpan.Zero);

    [Test]
    public void ProcessDirect_CorrelatesCraftingWithExactPriceAndNoCadence()
    {
        var tradeSession = new TradeSessionService();
        var service = new BuildingTradeSessionService(tradeSession);
        Prepare(
            service,
            buildingObjectId: 42,
            buildingName: "player_forge_t8",
            internalTotalPrice: 10_005,
            quantity: 4,
            itemIndex: 2715,
            clusterIndex: "T8_MOUNTAIN");

        var result = service.ProcessDirect(Finished(0, 42, 900, 900));
        var repeated = service.ProcessDirect(Finished(0, 42, 900, 900));

        result.GeneratedRecords.Should().ContainSingle();
        result.AcceptedRecords.Should().Equal(result.GeneratedRecords);
        var record = result.AcceptedRecords.Single();
        record.Should().Match<TradeRecord>(candidate =>
            candidate.Type == TradeRecordType.Crafting
            && candidate.Id == RequestTicks
            && candidate.Ticks == RequestTicks
            && candidate.ItemIndex == 2715
            && candidate.ClusterIndex == "T8_MOUNTAIN");
        record.InstantBuySellContent.Should().Match<
            TradeInstantBuySellContent>(content =>
            content.InternalUnitPrice == 2_501
            && content.InternalDistanceFee == 0
            && content.Quantity == 4
            && content.TaxRate == 0);
        repeated.GeneratedRecords.Should().BeEmpty();
        tradeSession.Current.PendingPersistenceActivityCount.Should().Be(0);
        result.Snapshot.HasLastCompletedTrade.Should().BeTrue();
    }

    [Test]
    public void ProcessDirect_ClassifiesFarmingMerchantAfterStationNames()
    {
        var service = new BuildingTradeSessionService(
            new TradeSessionService());
        Prepare(
            service,
            buildingObjectId: 43,
            buildingName: "FORGE_FARMING_MERCHANT",
            internalTotalPrice: 30_000,
            quantity: 3,
            itemIndex: 88,
            clusterIndex: "T5_FOREST");

        var record = service.ProcessDirect(Finished(0, 43, 901, 901))
            .AcceptedRecords.Should().ContainSingle().Which;

        record.Type.Should().Be(TradeRecordType.InstantBuy);
        record.InstantBuySellContent!.InternalUnitPrice.Should().Be(10_000);
        record.ClusterIndex.Should().Be("T5_FOREST");
    }

    [Test]
    public void ProcessDirect_UsesObjectIdAndPreservesCompletionGates()
    {
        var service = new BuildingTradeSessionService(
            new TradeSessionService());
        service.ProcessDirect(Event(0,
            TrackingBuildingTradeEventKind.Registered) with
        {
            BuildingObjectId = 50
        });
        service.ProcessDirect(Event(0,
            TrackingBuildingTradeEventKind.BuildingInfo) with
        {
            ObjectId = 50,
            BuildingObjectId = 999,
            BuildingName = "MAGICITEMS"
        });
        service.ProcessDirect(Started(0, 50, 20_000, 2, 90));

        service.ProcessDirect(Finished(0, 50, 902, 903))
            .GeneratedRecords.Should().BeEmpty();
        service.ProcessDirect(Finished(0, 51, 902, 902))
            .GeneratedRecords.Should().BeEmpty();
        service.ProcessDirect(Finished(0, 50, 902, 902) with
            {
                ActionType = 2
            }).GeneratedRecords.Should().BeEmpty();

        service.ProcessDirect(Finished(0, 50, 902, 902))
            .AcceptedRecords.Should().ContainSingle();
    }

    [Test]
    public void ProcessDirect_PreservesUnregisterAndMapResetAsymmetry()
    {
        var service = new BuildingTradeSessionService(
            new TradeSessionService());
        Prepare(service, 60, "COOK", 40_000, 4, 91, "1001");

        service.ProcessDirect(Event(0,
            TrackingBuildingTradeEventKind.BuildingInfosReset));
        service.Current.BuildingInfoCount.Should().Be(0);
        service.Current.HasUpcomingTrade.Should().BeTrue();
        service.ProcessDirect(Finished(0, 60, 904, 904))
            .AcceptedRecords.Should().ContainSingle();

        service.ProcessDirect(Event(0,
            TrackingBuildingTradeEventKind.Unregistered) with
        {
            BuildingObjectId = 61
        });
        service.Current.RegisteredBuildingObjectId.Should().Be(60);
        service.ProcessDirect(Event(0,
            TrackingBuildingTradeEventKind.Unregistered) with
        {
            BuildingObjectId = 60
        });
        service.Current.RegisteredBuildingObjectId.Should().Be(-1);
        service.Current.HasUpcomingTrade.Should().BeFalse();
        service.Current.HasLastCompletedTrade.Should().BeTrue();
    }

    [Test]
    public void ProcessDirect_PreservesHashSetAndInvalidStartBehavior()
    {
        var service = new BuildingTradeSessionService(
            new TradeSessionService());
        var info = Event(0,
            TrackingBuildingTradeEventKind.BuildingInfo) with
        {
            ObjectId = 70,
            BuildingObjectId = 700,
            BuildingName = "HUNTERSLODGE"
        };
        service.ProcessDirect(info);
        service.ProcessDirect(info);
        service.Current.BuildingInfoCount.Should().Be(1);

        service.ProcessDirect(Event(0,
            TrackingBuildingTradeEventKind.Registered) with
        {
            BuildingObjectId = 70
        });
        service.ProcessDirect(Started(0, 70, 0, 2, 92));
        service.ProcessDirect(Started(0, 70, 20_000, 0, 92));
        service.Current.HasUpcomingTrade.Should().BeFalse();

        service.ProcessDirect(Started(0, 70, 20_000, 2, 92));
        service.Current.HasUpcomingTrade.Should().BeTrue();
        service.ProcessDirect(Event(0,
            TrackingBuildingTradeEventKind.BuildingInfo) with
        {
            ObjectId = 71,
            BuildingObjectId = 701,
            BuildingName = "UNKNOWN_BUILDING"
        });
        service.Current.BuildingInfoCount.Should().Be(2);
    }

    [Test]
    public void Apply_DeduplicatesReportsOverflowAndRebasesOnRestart()
    {
        var service = new BuildingTradeSessionService(
            new TradeSessionService());
        var first = Snapshot(
            CaptureStartedAt,
            latest: 3,
            Event(2, TrackingBuildingTradeEventKind.Registered) with
            {
                BuildingObjectId = 80
            },
            Event(3, TrackingBuildingTradeEventKind.BuildingInfo) with
            {
                ObjectId = 80,
                BuildingName = "TOOLMAKER"
            });

        var firstResult = service.Apply(first);
        var duplicate = service.Apply(first);

        firstResult.Snapshot.HasSequenceGap.Should().BeTrue();
        firstResult.Snapshot.BuildingInfoCount.Should().Be(1);
        duplicate.GeneratedRecords.Should().BeEmpty();

        var restarted = service.Apply(Snapshot(
            CaptureStartedAt.AddMinutes(1),
            latest: 1,
            Event(1, TrackingBuildingTradeEventKind.Registered) with
            {
                BuildingObjectId = 81
            }));

        restarted.Snapshot.HasSequenceGap.Should().BeFalse();
        restarted.Snapshot.RegisteredBuildingObjectId.Should().Be(81);
        restarted.Snapshot.BuildingInfoCount.Should().Be(0);
        restarted.Snapshot.LatestEventSequence.Should().Be(1);
    }

    [Test]
    public void Apply_HasEquivalentDirectAndIpcStateAndCompatibleRecord()
    {
        var snapshot = Snapshot(
            CaptureStartedAt,
            latest: 4,
            Event(1, TrackingBuildingTradeEventKind.Registered) with
            {
                BuildingObjectId = 90
            },
            Event(2, TrackingBuildingTradeEventKind.BuildingInfo) with
            {
                ObjectId = 90,
                BuildingObjectId = 999,
                BuildingName = "ALCHEMIST"
            },
            Started(3, 90, 55_005, 5, 93) with
            {
                ClusterIndex = "T6_SWAMP"
            },
            Finished(4, 90, 905, 905));
        var update = new TrackingSessionUpdate(
            CaptureStartedAt.AddSeconds(10),
            TrackingSessionStatus.Capturing,
            snapshot,
            "building");
        var ipcSnapshot = CaptureIpcProtocol.Deserialize(
                CaptureIpcProtocol.SerializeUpdate(1, update))
            .Update!.Snapshot!;
        var direct = new BuildingTradeSessionService(
            new TradeSessionService());
        var ipc = new BuildingTradeSessionService(
            new TradeSessionService());

        var directResult = direct.Apply(snapshot);
        var ipcResult = ipc.Apply(ipcSnapshot);

        TradeRecordCodec.Serialize(ipcResult.GeneratedRecords).Should().Be(
            TradeRecordCodec.Serialize(directResult.GeneratedRecords));
        ipcResult.Snapshot.Should().BeEquivalentTo(
            directResult.Snapshot,
            options => options.Excluding(state => state.TradeSession));
        var roundTrip = TradeRecordCodec.Deserialize(
            TradeRecordCodec.Serialize(ipcResult.AcceptedRecords));
        TradeRecordCodec.Serialize(roundTrip.Records).Should().Be(
            TradeRecordCodec.Serialize(ipcResult.AcceptedRecords));
        ipcResult.Snapshot.TradeSession.PendingPersistenceActivityCount
            .Should().Be(0);
    }

    [Test]
    public void CaptureAccumulator_PreservesRawFamiliesAndBoundsStream()
    {
        var accumulator = new TrackingPacketAccumulator(
            maximumRetainedBuildingTradeEvents: 5);
        accumulator.Add(new ResponsePacket(
            (short) OperationCodes.Join,
            new Dictionary<byte, object>
            {
                { 0, 906L },
                { 2, "PlayerOne" },
                { 8, "T7_STEPPE" },
                { 65, "T7_STEPPE_SOURCE" }
            }), CaptureStartedAt);
        accumulator.Add(new RequestPacket(
            (short) OperationCodes.RegisterToObject,
            new Dictionary<byte, object> { { 0, 100L } }),
            CaptureStartedAt.AddSeconds(1));
        accumulator.Add(new EventPacket(
            (short) EventCodes.CraftBuildingInfo,
            new Dictionary<byte, object>
            {
                { 0, 100L },
                { 2, 999L },
                { 3, "FORGE" }
            }), CaptureStartedAt.AddSeconds(2));
        accumulator.Add(new RequestPacket(
            (short) OperationCodes.ActionOnBuildingStart,
            new Dictionary<byte, object>
            {
                { 0, RequestTicks },
                { 1, 100L },
                { 2, 1 },
                { 4, 60_003L },
                { 7, 94 },
                { 9, 3 }
            }), CaptureStartedAt.AddSeconds(3));
        accumulator.Add(new EventPacket(
            (short) EventCodes.ActionOnBuildingFinished,
            new Dictionary<byte, object>
            {
                { 0, 906L },
                { 2, 100L },
                { 4, 1 }
            }), CaptureStartedAt.AddSeconds(4));
        accumulator.Add(new RequestPacket(
            (short) OperationCodes.UnRegisterFromObject,
            new Dictionary<byte, object> { { 0, 100L } }),
            CaptureStartedAt.AddSeconds(5));

        var snapshot = accumulator.CreateSnapshot();

        snapshot.BuildingTradeEvents.Should().HaveCount(5);
        snapshot.BuildingTradeEvents.Select(buildingEvent =>
                buildingEvent.Sequence)
            .Should().Equal(2, 3, 4, 5, 6);
        snapshot.BuildingTradeEvents.Select(buildingEvent =>
                buildingEvent.Kind)
            .Should().Equal(
                TrackingBuildingTradeEventKind.Registered,
                TrackingBuildingTradeEventKind.BuildingInfo,
                TrackingBuildingTradeEventKind.ActionStarted,
                TrackingBuildingTradeEventKind.ActionFinished,
                TrackingBuildingTradeEventKind.Unregistered);
        snapshot.BuildingTradeEvents[1].Should().Match<
            TrackingBuildingTradeEvent>(buildingEvent =>
            buildingEvent.ObjectId == 100
            && buildingEvent.BuildingObjectId == 999
            && buildingEvent.BuildingName == "FORGE");
        snapshot.BuildingTradeEvents[2].Should().Match<
            TrackingBuildingTradeEvent>(buildingEvent =>
            buildingEvent.RequestTicks == RequestTicks
            && buildingEvent.InternalTotalPrice == 60_003
            && buildingEvent.Quantity == 3
            && buildingEvent.ItemIndex == 94
            && buildingEvent.ClusterIndex == "T7_STEPPE_SOURCE");
        snapshot.BuildingTradeEvents[3].Should().Match<
            TrackingBuildingTradeEvent>(buildingEvent =>
            buildingEvent.UserObjectId == 906
            && buildingEvent.LocalUserObjectId == 906
            && buildingEvent.ActionType == 1);
        snapshot.LatestBuildingTradeEventSequence.Should().Be(6);
    }

    private static void Prepare(
        BuildingTradeSessionService service,
        long buildingObjectId,
        string buildingName,
        long internalTotalPrice,
        int quantity,
        int itemIndex,
        string clusterIndex)
    {
        service.ProcessDirect(Event(0,
            TrackingBuildingTradeEventKind.Registered) with
        {
            BuildingObjectId = buildingObjectId
        });
        service.ProcessDirect(Event(0,
            TrackingBuildingTradeEventKind.BuildingInfo) with
        {
            ObjectId = buildingObjectId,
            BuildingObjectId = buildingObjectId + 1_000,
            BuildingName = buildingName
        });
        service.ProcessDirect(Started(
            0,
            buildingObjectId,
            internalTotalPrice,
            quantity,
            itemIndex) with
        {
            ClusterIndex = clusterIndex
        });
    }

    private static TrackingBuildingTradeEvent Started(
        long sequence,
        long buildingObjectId,
        long internalTotalPrice,
        int quantity,
        int itemIndex)
    {
        return Event(sequence,
            TrackingBuildingTradeEventKind.ActionStarted) with
        {
            BuildingObjectId = buildingObjectId,
            RequestTicks = RequestTicks,
            InternalTotalPrice = internalTotalPrice,
            Quantity = quantity,
            ItemIndex = itemIndex
        };
    }

    private static TrackingBuildingTradeEvent Finished(
        long sequence,
        long buildingObjectId,
        long userObjectId,
        long localUserObjectId)
    {
        return Event(sequence,
            TrackingBuildingTradeEventKind.ActionFinished) with
        {
            BuildingObjectId = buildingObjectId,
            UserObjectId = userObjectId,
            LocalUserObjectId = localUserObjectId,
            ActionType = 1
        };
    }

    private static TrackingBuildingTradeEvent Event(
        long sequence,
        TrackingBuildingTradeEventKind kind)
    {
        return new TrackingBuildingTradeEvent(
            sequence,
            CaptureStartedAt.AddSeconds(sequence),
            kind);
    }

    private static TrackingPacketSnapshot Snapshot(
        DateTimeOffset captureStartedAt,
        long latest,
        params TrackingBuildingTradeEvent[] events)
    {
        return new TrackingPacketSnapshot(
            captureStartedAt.AddSeconds(30),
            0,
            0,
            0,
            [],
            [],
            [],
            [],
            [])
        {
            CaptureStartedAt = captureStartedAt,
            BuildingTradeEvents = events,
            LatestBuildingTradeEventSequence = latest
        };
    }
}

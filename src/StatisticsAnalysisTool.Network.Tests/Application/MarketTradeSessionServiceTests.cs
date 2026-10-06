using System.Text.Json;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.ApplicationCore.Trade;
using StatisticsAnalysisTool.LinuxIpc;
using StatisticsAnalysisTool.Network;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class MarketTradeSessionServiceTests
{
    private static readonly DateTimeOffset CaptureStartedAt =
        new(2026, 8, 2, 15, 0, 0, TimeSpan.Zero);

    [Test]
    public void ProcessDirect_CorrelatesSingleBuyWithDistanceAndThresholdTwenty()
    {
        var service = new MarketTradeSessionService(new TradeSessionService());
        service.ProcessDirect(
            Offers(0, Entry(101, 25_000, 1_500)),
            Context());

        var result = service.ProcessDirect(
            Event(0, TrackingMarketEventKind.Buy) with
            {
                AuctionId = 101,
                Amount = 3,
                ClusterIndex = "T5_FOREST"
            },
            Context());

        result.GeneratedRecords.Should().ContainSingle();
        result.AcceptedRecords.Should().Equal(result.GeneratedRecords);
        var record = result.AcceptedRecords.Single();
        record.Should().Match<TradeRecord>(candidate =>
            candidate.Type == TradeRecordType.InstantBuy
            && candidate.Id == 101
            && candidate.ClusterIndex == "T5_FOREST"
            && candidate.Ticks == CaptureStartedAt.UtcDateTime.Ticks
            && candidate.AuctionEntry!.ItemTypeId == "T4_BAG");
        record.InstantBuySellContent.Should().Match<
            TradeInstantBuySellContent>(content =>
            content.Quantity == 3
            && content.InternalUnitPrice == 25_000
            && content.InternalDistanceFee == 1_500
            && content.TaxRate == 6.5);
        result.PersistenceRequests.Should().ContainSingle()
            .Which.Threshold.Should().Be(20);
        result.Snapshot.TradeSession.PendingPersistenceActivityCount
            .Should().Be(1);
    }

    [Test]
    public void ProcessDirect_CorrelatesSellAndUsesThresholdTen()
    {
        var service = new MarketTradeSessionService(new TradeSessionService());
        service.ProcessDirect(
            BuyOrders(0, Entry(201, 50_000, 9_999)),
            Context());

        var result = service.ProcessDirect(
            Event(0, TrackingMarketEventKind.Sell) with
            {
                AuctionId = 201,
                Amount = 4,
                ClusterIndex = "T6_STEPPE"
            },
            Context());

        var record = result.AcceptedRecords.Should().ContainSingle().Which;
        record.Type.Should().Be(TradeRecordType.InstantSell);
        record.InstantBuySellContent.Should().Match<
            TradeInstantBuySellContent>(content =>
            content.Quantity == 4
            && content.InternalUnitPrice == 50_000
            && content.InternalDistanceFee == 0
            && content.TaxRate == 6.5);
        result.PersistenceRequests.Should().ContainSingle()
            .Which.Threshold.Should().Be(10);
    }

    [Test]
    public void ProcessDirect_LoadoutUsesPurchasePositionAndOneBatchActivity()
    {
        var tradeSession = new TradeSessionService();
        var service = new MarketTradeSessionService(tradeSession);
        service.ProcessDirect(
            Event(0, TrackingMarketEventKind.LoadoutOffersSnapshot) with
            {
                AuctionEntriesJson =
                [Json(Entry(301, 30_000)), Json(Entry(302, 40_000))],
                Quantities = [2, 5]
            },
            Context());
        var purchase = Event(0, TrackingMarketEventKind.BuyLoadout) with
        {
            AuctionIds = [302, 301],
            ClusterIndex = "T7_HIGHLAND"
        };

        var result = service.ProcessDirect(purchase, Context());
        var duplicate = service.ProcessDirect(purchase, Context());

        result.AcceptedRecords.Should().HaveCount(2);
        result.AcceptedRecords.Select(record => record.Id)
            .Should().Equal(302, 301);
        result.AcceptedRecords.Select(record =>
                record.InstantBuySellContent!.Quantity)
            .Should().Equal(2, 5);
        result.AcceptedRecords.Should().OnlyContain(record =>
            record.InstantBuySellContent!.InternalDistanceFee == 0);
        result.PersistenceRequests.Should().ContainSingle()
            .Which.Threshold.Should().Be(20);
        duplicate.GeneratedRecords.Should().HaveCount(2);
        duplicate.AcceptedRecords.Should().BeEmpty();
        duplicate.PersistenceRequests.Should().BeEmpty();
        tradeSession.Current.PendingPersistenceActivityCount.Should().Be(1);
    }

    [Test]
    public void ProcessDirect_PreservesMissingOfferNoticeRules()
    {
        var service = new MarketTradeSessionService(new TradeSessionService());
        var singleMissing = Event(0, TrackingMarketEventKind.Buy) with
        {
            AuctionId = 401,
            Amount = 1
        };

        service.ProcessDirect(singleMissing, Context())
            .ShouldShowEncryptedDataNotice.Should().BeTrue();
        service.ProcessDirect(singleMissing, Context())
            .ShouldShowEncryptedDataNotice.Should().BeFalse();
        service.ProcessDirect(
            Event(0, TrackingMarketEventKind.BuyLoadout) with
            {
                AuctionIds = [401]
            },
            Context()).ShouldShowEncryptedDataNotice.Should().BeFalse();
        service.Current.HasShownEncryptedDataNotice.Should().BeTrue();

        service.ProcessDirect(
            Offers(0, Entry(402, 10_000)),
            Context());
        var missingFromNonempty = service.ProcessDirect(
            singleMissing,
            Context());

        missingFromNonempty.ShouldShowEncryptedDataNotice.Should().BeFalse();
        missingFromNonempty.GeneratedRecords.Should().BeEmpty();
    }

    [Test]
    public void ProcessDirect_PreservesTrackingGatesAndIndependentResets()
    {
        var service = new MarketTradeSessionService(new TradeSessionService());
        service.ProcessDirect(Offers(0, Entry(501, 10_000)), Context());
        service.ProcessDirect(BuyOrders(0, Entry(502, 20_000)), Context());
        service.ProcessDirect(
            Event(0, TrackingMarketEventKind.LoadoutOffersSnapshot) with
            {
                AuctionEntriesJson = [Json(Entry(501, 10_000))],
                Quantities = [7]
            },
            Context());

        service.ProcessDirect(
            Event(0, TrackingMarketEventKind.ResetOffers),
            MarketTradeCorrelationContext.Disabled);
        service.Current.Should().Match<MarketTradeCorrelationSnapshot>(state =>
            state.OfferCount == 0
            && state.BuyOrderCount == 1
            && state.LoadoutQuantityCount == 1);
        service.ProcessDirect(
            Event(0, TrackingMarketEventKind.ResetLoadoutQuantities),
            Context());
        service.ProcessDirect(
            Event(0, TrackingMarketEventKind.ResetBuyOrders),
            Context());
        service.Current.Should().Match<MarketTradeCorrelationSnapshot>(state =>
            state.OfferCount == 0
            && state.BuyOrderCount == 0
            && state.LoadoutQuantityCount == 0);

        service.ProcessDirect(Offers(0, Entry(503, 30_000)),
            MarketTradeCorrelationContext.Disabled);
        service.Current.OfferCount.Should().Be(0);
    }

    [Test]
    public void Apply_DeduplicatesReportsOverflowAndRebasesOnCaptureRestart()
    {
        var service = new MarketTradeSessionService(new TradeSessionService());
        var first = Snapshot(
            CaptureStartedAt,
            latest: 3,
            Offers(2, Entry(601, 15_000)),
            Event(3, TrackingMarketEventKind.Buy) with
            {
                AuctionId = 601,
                Amount = 2
            });

        var firstResult = service.Apply(first, Context());
        var duplicate = service.Apply(first, Context());

        firstResult.Snapshot.HasSequenceGap.Should().BeTrue();
        firstResult.AcceptedRecords.Should().ContainSingle();
        duplicate.GeneratedRecords.Should().BeEmpty();

        var restarted = service.Apply(
            Snapshot(
                CaptureStartedAt.AddMinutes(1),
                latest: 1,
                BuyOrders(1, Entry(602, 16_000))),
            Context());

        restarted.Snapshot.HasSequenceGap.Should().BeFalse();
        restarted.Snapshot.OfferCount.Should().Be(0);
        restarted.Snapshot.BuyOrderCount.Should().Be(1);
        restarted.Snapshot.LatestEventSequence.Should().Be(1);
        restarted.Snapshot.CaptureStartedAt.Should()
            .Be(CaptureStartedAt.AddMinutes(1));
    }

    [Test]
    public void Apply_HasEquivalentStateForDirectAndIpcSnapshots()
    {
        var snapshot = Snapshot(
            CaptureStartedAt,
            latest: 4,
            Offers(1, Entry(701, 33_000, 500)),
            Event(2, TrackingMarketEventKind.Buy) with
            {
                AuctionId = 701,
                Amount = 2,
                ClusterIndex = "T5_SWAMP"
            },
            BuyOrders(3, Entry(702, 44_000)),
            Event(4, TrackingMarketEventKind.Sell) with
            {
                AuctionId = 702,
                Amount = 3,
                ClusterIndex = "T5_SWAMP"
            });
        var update = new TrackingSessionUpdate(
            CaptureStartedAt.AddSeconds(5),
            TrackingSessionStatus.Capturing,
            snapshot,
            "market");
        var ipcSnapshot = CaptureIpcProtocol.Deserialize(
                CaptureIpcProtocol.SerializeUpdate(1, update))
            .Update!.Snapshot!;
        var direct = new MarketTradeSessionService(new TradeSessionService());
        var ipc = new MarketTradeSessionService(new TradeSessionService());

        var directResult = direct.Apply(snapshot, Context());
        var ipcResult = ipc.Apply(ipcSnapshot, Context());

        TradeRecordCodec.Serialize(ipcResult.Snapshot.TradeSession.Records)
            .Should().Be(TradeRecordCodec.Serialize(
                directResult.Snapshot.TradeSession.Records));
        TradeRecordCodec.Serialize(ipcResult.GeneratedRecords)
            .Should().Be(TradeRecordCodec.Serialize(
                directResult.GeneratedRecords));
        ipcResult.Snapshot.Should().BeEquivalentTo(
            directResult.Snapshot,
            options => options.Excluding(state => state.TradeSession));
        ipcResult.PersistenceRequests.Select(request => new
            {
                request.ShouldSave,
                request.Threshold,
                request.ThroughActivitySequence
            })
            .Should().Equal(directResult.PersistenceRequests.Select(request =>
                new
                {
                    request.ShouldSave,
                    request.Threshold,
                    request.ThroughActivitySequence
                }));
    }

    [Test]
    public void CaptureAccumulator_PreservesEveryRawFamilyAndBoundsTheStream()
    {
        var accumulator = new TrackingPacketAccumulator(
            maximumRetainedMarketEvents: 5);
        accumulator.Add(new ResponsePacket(
            (short) OperationCodes.Join,
            new Dictionary<byte, object>
            {
                { 2, "PlayerOne" },
                { 8, "T6_MOUNTAIN" },
                { 65, "T6_MOUNTAIN_SOURCE" }
            }), CaptureStartedAt);
        accumulator.Add(new ResponsePacket(
            (short) OperationCodes.AuctionGetOffers,
            new Dictionary<byte, object>
            {
                { 0, new[] { Json(Entry(801, 10_000)) } }
            }), CaptureStartedAt.AddSeconds(1));
        accumulator.Add(new RequestPacket(
            (short) OperationCodes.AuctionBuyOffer,
            new Dictionary<byte, object>
            {
                { 1, 2 },
                { 2, 801L }
            }), CaptureStartedAt.AddSeconds(2));
        accumulator.Add(new ResponsePacket(
            (short) OperationCodes.AuctionGetLoadoutOffers,
            new Dictionary<byte, object>
            {
                { 1, new[] { new[] { Json(Entry(802, 20_000)) } } },
                { 2, new[] { new short[] { 4 } } }
            }), CaptureStartedAt.AddSeconds(3));
        accumulator.Add(new ResponsePacket(
            (short) OperationCodes.AuctionBuyLoadoutOffer,
            new Dictionary<byte, object> { { 3, new long[] { 802 } } }),
            CaptureStartedAt.AddSeconds(4));
        accumulator.Add(new ResponsePacket(
            (short) OperationCodes.AuctionGetRequests,
            new Dictionary<byte, object>
            {
                { 0, new[] { Json(Entry(803, 30_000)) } }
            }), CaptureStartedAt.AddSeconds(5));
        accumulator.Add(new RequestPacket(
            (short) OperationCodes.AuctionSellSpecificItemRequest,
            new Dictionary<byte, object>
            {
                { 1, 803L },
                { 4, 6 }
            }), CaptureStartedAt.AddSeconds(6));
        accumulator.Add(new RequestPacket(
            (short) OperationCodes.UnRegisterFromObject,
            new Dictionary<byte, object> { { 0, 99L } }),
            CaptureStartedAt.AddSeconds(7));

        var snapshot = accumulator.CreateSnapshot();

        snapshot.MarketEvents.Should().HaveCount(5);
        snapshot.MarketEvents.Select(marketEvent => marketEvent.Sequence)
            .Should().Equal(3, 4, 5, 6, 7);
        snapshot.MarketEvents[0].Should().Match<TrackingMarketEvent>(
            marketEvent =>
                marketEvent.Kind
                == TrackingMarketEventKind.LoadoutOffersSnapshot
                && marketEvent.AuctionEntriesJson.Count == 1
                && marketEvent.Quantities.SequenceEqual(new[] { 4 }));
        snapshot.MarketEvents[1].AuctionIds.Should().Equal(802);
        snapshot.MarketEvents[2].Kind.Should()
            .Be(TrackingMarketEventKind.BuyOrdersSnapshot);
        snapshot.MarketEvents[3].Should().Match<TrackingMarketEvent>(
            marketEvent =>
                marketEvent.Kind == TrackingMarketEventKind.Sell
                && marketEvent.AuctionId == 803
                && marketEvent.Amount == 6
                && marketEvent.ClusterIndex == "T6_MOUNTAIN_SOURCE");
        snapshot.MarketEvents[4].Kind.Should()
            .Be(TrackingMarketEventKind.ResetAll);
        snapshot.LatestMarketEventSequence.Should().Be(7);
    }

    [Test]
    public void AcceptedRecord_RoundTripsThroughTheCompatibleCodec()
    {
        var service = new MarketTradeSessionService(new TradeSessionService());
        service.ProcessDirect(
            Offers(0, Entry(901, 45_000, 2_000)),
            Context());
        var record = service.ProcessDirect(
                Event(0, TrackingMarketEventKind.Buy) with
                {
                    AuctionId = 901,
                    Amount = 8,
                    ClusterIndex = "T8_FOREST"
                },
                Context())
            .AcceptedRecords.Single();

        var roundTrip = TradeRecordCodec.Deserialize(
            TradeRecordCodec.Serialize([record]));

        TradeRecordCodec.Serialize(roundTrip.Records)
            .Should().Be(TradeRecordCodec.Serialize([record]));
    }

    private static MarketTradeCorrelationContext Context()
    {
        return new MarketTradeCorrelationContext(true, 6.5);
    }

    private static TrackingMarketEvent Offers(
        long sequence,
        params TradeAuctionEntry[] entries)
    {
        return Event(sequence, TrackingMarketEventKind.OffersSnapshot) with
        {
            AuctionEntriesJson = entries.Select(Json).ToArray()
        };
    }

    private static TrackingMarketEvent BuyOrders(
        long sequence,
        params TradeAuctionEntry[] entries)
    {
        return Event(sequence, TrackingMarketEventKind.BuyOrdersSnapshot) with
        {
            AuctionEntriesJson = entries.Select(Json).ToArray()
        };
    }

    private static TrackingMarketEvent Event(
        long sequence,
        TrackingMarketEventKind kind)
    {
        return new TrackingMarketEvent(
            sequence,
            CaptureStartedAt.AddSeconds(sequence),
            kind);
    }

    private static TradeAuctionEntry Entry(
        long id,
        long unitPrice,
        long distanceFee = 0)
    {
        return new TradeAuctionEntry
        {
            Id = id,
            UnitPriceSilver = unitPrice,
            TotalDistanceFee = distanceFee,
            TotalPriceSilver = unitPrice * 10,
            Amount = 10,
            Tier = 4,
            AuctionType = "offer",
            SellerCharacterId = "seller-id",
            SellerName = "Seller",
            BuyerCharacterId = "buyer-id",
            BuyerName = "Buyer",
            ItemTypeId = "T4_BAG",
            ItemGroupTypeId = "BAG",
            QualityLevel = 2,
            Expires = CaptureStartedAt.UtcDateTime.AddDays(30),
            ReferenceId = $"reference-{id}"
        };
    }

    private static string Json(TradeAuctionEntry entry)
    {
        return JsonSerializer.Serialize(entry);
    }

    private static TrackingPacketSnapshot Snapshot(
        DateTimeOffset captureStartedAt,
        long latest,
        params TrackingMarketEvent[] events)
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
            MarketEvents = events,
            LatestMarketEventSequence = latest
        };
    }
}

using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.ApplicationCore.Trade;
using StatisticsAnalysisTool.LinuxIpc;
using StatisticsAnalysisTool.Network;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class TradeMailSessionServiceTests
{
    private static readonly DateTimeOffset CaptureStartedAt =
        new(2026, 8, 2, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid MailGuid =
        Guid.Parse("ad3afee2-4cc3-47e7-96c3-4459defa5240");

    [TestCase(
        "MARKETPLACE_BUYORDER_FINISHED_SUMMARY",
        "2|T4_MAIN_SWORD|400000|220000|10000",
        2,
        2,
        "T4_MAIN_SWORD",
        400000L,
        220000L,
        10000L,
        0d,
        2.5d)]
    [TestCase(
        "MARKETPLACE_SELLORDER_FINISHED_SUMMARY",
        "3|T5_ARMOR_CLOTH_SET1|900000|310000",
        3,
        3,
        "T5_ARMOR_CLOTH_SET1",
        900000L,
        310000L,
        0L,
        6.5d,
        2.5d)]
    [TestCase(
        "MARKETPLACE_SELLORDER_EXPIRED_SUMMARY",
        "4|10|1200000|T6_BAG",
        4,
        10,
        "T6_BAG",
        1200000L,
        0L,
        0L,
        6.5d,
        2.5d)]
    [TestCase(
        "MARKETPLACE_BUYORDER_EXPIRED_SUMMARY",
        "2|5|300000|T7_HEAD_PLATE_SET1|5000",
        2,
        5,
        "T7_HEAD_PLATE_SET1",
        205000L,
        0L,
        5000L,
        0d,
        2.5d)]
    public void ProcessDirect_ConvertsEveryWindowsMailPayload(
        string mailTypeText,
        string rawContent,
        int expectedUsedQuantity,
        int expectedQuantity,
        string expectedItem,
        long expectedTotal,
        long expectedUnit,
        long expectedDistanceFee,
        double expectedTaxRate,
        double expectedTaxSetupRate)
    {
        var service = new TradeMailSessionService(new TradeSessionService());
        service.ProcessDirect(
            Metadata(0, 42, mailTypeText),
            Context());

        var result = service.ProcessDirect(
            Content(0, 42, rawContent),
            Context());

        result.GeneratedRecords.Should().ContainSingle();
        result.AcceptedRecords.Should().Equal(result.GeneratedRecords);
        var record = result.AcceptedRecords.Single();
        record.Should().Match<TradeRecord>(candidate =>
            candidate.Id == 42
            && candidate.Ticks == 638923248000000000L
            && candidate.Type == TradeRecordType.Mail
            && candidate.Guid == MailGuid
            && candidate.ClusterIndex == "Bridgewatch Market"
            && candidate.MailTypeText == mailTypeText);
        record.MailContent.Should().Match<TradeMailContent>(mail =>
            mail.UsedQuantity == expectedUsedQuantity
            && mail.Quantity == expectedQuantity
            && mail.UniqueItemName == expectedItem
            && mail.InternalTotalPriceWithoutTax == expectedTotal
            && mail.InternalUnitPricePaidWithOverpayment == expectedUnit
            && mail.InternalTotalDistanceFee == expectedDistanceFee
            && mail.TaxRate == expectedTaxRate
            && mail.TaxSetupRate == expectedTaxSetupRate);
        result.PersistenceRequest.Should().NotBeNull();
        result.PersistenceRequest!.Threshold.Should().Be(10);
        result.Snapshot.TradeSession.PendingPersistenceActivityCount
            .Should().Be(1);
    }

    [Test]
    public void ProcessDirect_PreservesGatesTerminalOrderingAndDuplicateRules()
    {
        var tradeSession = new TradeSessionService();
        var service = new TradeMailSessionService(tradeSession);
        var active = Context();
        var disabled = active with { IsTradeMonitoringActive = false };

        service.ProcessDirect(Content(0, 10, "1|T4_ITEM|10000|10000"), active)
            .GeneratedRecords.Should().BeEmpty();
        service.ProcessDirect(
            Metadata(0, 10, "MARKETPLACE_BUYORDER_FINISHED_SUMMARY"),
            active);
        tradeSession.Current.Records.Should().BeEmpty(
            "content received before metadata is not replayed later");
        service.ProcessDirect(Content(0, 10, "1|T4_ITEM|10000|10000"), disabled)
            .GeneratedRecords.Should().BeEmpty();

        var accepted = service.ProcessDirect(
            Content(0, 10, "1|T4_ITEM|10000|10000"),
            active);
        var duplicate = service.ProcessDirect(
            Content(0, 10, "1|T4_ITEM|10000|10000"),
            active);

        accepted.AcceptedRecords.Should().ContainSingle();
        duplicate.GeneratedRecords.Should().ContainSingle();
        duplicate.AcceptedRecords.Should().BeEmpty();
        duplicate.PersistenceRequest.Should().BeNull();
        tradeSession.Current.Records.Should().ContainSingle();
        tradeSession.Current.PendingPersistenceActivityCount.Should().Be(1);
    }

    [Test]
    public void ProcessDirect_RejectsInvalidUnknownAndConfiguredZeroMails()
    {
        var service = new TradeMailSessionService(new TradeSessionService());
        var ignoreZero = Context() with { IgnoreMailsWithZeroValues = true };

        service.ProcessDirect(
            Metadata(0, 0, "MARKETPLACE_BUYORDER_FINISHED_SUMMARY"),
            ignoreZero);
        service.ProcessDirect(Content(0, 0, "1|T4_ITEM|10000|10000"), ignoreZero)
            .GeneratedRecords.Should().BeEmpty();
        service.ProcessDirect(Metadata(0, 20, "UNRELATED_MAIL"), ignoreZero);
        service.ProcessDirect(Content(0, 20, "1|T4_ITEM|10000|10000"), ignoreZero)
            .GeneratedRecords.Should().BeEmpty();
        service.ProcessDirect(
            Metadata(0, 21, "MARKETPLACE_SELLORDER_FINISHED_SUMMARY"),
            ignoreZero);
        service.ProcessDirect(Content(0, 21, "malformed"), ignoreZero)
            .GeneratedRecords.Should().BeEmpty();

        var keepZero = service.ProcessDirect(
            Content(0, 21, "malformed"),
            ignoreZero with { IgnoreMailsWithZeroValues = false });

        keepZero.AcceptedRecords.Should().ContainSingle();
        keepZero.AcceptedRecords[0].MailContent.Should()
            .BeEquivalentTo(new TradeMailContent());
    }

    [Test]
    public void Apply_DeduplicatesReportsOverflowAndRebasesOnCaptureRestart()
    {
        var service = new TradeMailSessionService(new TradeSessionService());
        var first = Snapshot(
            CaptureStartedAt,
            latest: 3,
            Metadata(
                2,
                30,
                "MARKETPLACE_SELLORDER_FINISHED_SUMMARY"),
            Content(3, 30, "1|T5_ITEM|50000|50000"));

        var firstResult = service.Apply(first, Context());
        var duplicate = service.Apply(first, Context());

        firstResult.Snapshot.HasSequenceGap.Should().BeTrue();
        firstResult.AcceptedRecords.Should().ContainSingle();
        duplicate.GeneratedRecords.Should().BeEmpty();
        duplicate.Snapshot.LatestEventSequence.Should().Be(3);

        var restarted = service.Apply(
            Snapshot(
                CaptureStartedAt.AddMinutes(1),
                latest: 1,
                Metadata(
                    1,
                    40,
                    "MARKETPLACE_BUYORDER_EXPIRED_SUMMARY")),
            Context());

        restarted.Snapshot.HasSequenceGap.Should().BeFalse();
        restarted.Snapshot.MetadataCount.Should().Be(1);
        restarted.Snapshot.LatestEventSequence.Should().Be(1);
        restarted.Snapshot.CaptureStartedAt.Should()
            .Be(CaptureStartedAt.AddMinutes(1));
    }

    [Test]
    public void Apply_HasEquivalentStateForDirectAndIpcSnapshots()
    {
        var snapshot = Snapshot(
            CaptureStartedAt,
            latest: 2,
            Metadata(
                1,
                50,
                "BLACKMARKET_SELLORDER_EXPIRED_SUMMARY"),
            Content(2, 50, "2|8|700000|T8_MAIN_AXE"));
        var update = new TrackingSessionUpdate(
            CaptureStartedAt.AddSeconds(3),
            TrackingSessionStatus.Capturing,
            snapshot,
            "mail");
        var ipcSnapshot = CaptureIpcProtocol.Deserialize(
                CaptureIpcProtocol.SerializeUpdate(1, update))
            .Update!.Snapshot!;
        var direct = new TradeMailSessionService(new TradeSessionService());
        var ipc = new TradeMailSessionService(new TradeSessionService());

        var directResult = direct.Apply(snapshot, Context());
        var ipcResult = ipc.Apply(ipcSnapshot, Context());

        ipcResult.Should().BeEquivalentTo(directResult);
        TradeMailSessionService.ConvertToMailType(
                "BLACKMARKET_SELLORDER_EXPIRED_SUMMARY")
            .Should().Be(TradeMailType.MarketplaceSellOrderExpired);
    }

    [Test]
    public void CaptureAccumulator_PreservesRawArraysAndBoundsTheStream()
    {
        var accumulator = new TrackingPacketAccumulator(
            maximumRetainedTradeMailEvents: 3);
        accumulator.Add(new ResponsePacket(
            (short) OperationCodes.GetMailInfos,
            new Dictionary<byte, object>
            {
                { 0, MailGuid.ToByteArray() },
                { 3, new long[] { 60, 61 } },
                { 7, new[] { "Martlock", "Thetford" } },
                { 11, new[]
                    {
                        "MARKETPLACE_BUYORDER_FINISHED_SUMMARY",
                        "MARKETPLACE_SELLORDER_FINISHED_SUMMARY"
                    }
                },
                { 12, new long[] { 1000, 2000 } }
            }), CaptureStartedAt);
        accumulator.Add(new ResponsePacket(
            (short) OperationCodes.ReadMail,
            new Dictionary<byte, object>
            {
                { 0, 60L },
                { 1, "1|T4_ITEM|10000|10000" }
            }), CaptureStartedAt.AddSeconds(1));
        accumulator.Add(new ResponsePacket(
            (short) OperationCodes.ReadMail,
            new Dictionary<byte, object>
            {
                { 0, 61L },
                { 1, "2|T5_ITEM|20000|10000" }
            }), CaptureStartedAt.AddSeconds(2));

        var snapshot = accumulator.CreateSnapshot();

        snapshot.TradeMailEvents.Should().HaveCount(3);
        snapshot.TradeMailEvents.Select(mailEvent => mailEvent.Sequence)
            .Should().Equal(2, 3, 4);
        snapshot.TradeMailEvents[0].Should().Match<TrackingTradeMailEvent>(
            mailEvent =>
                mailEvent.Kind == TrackingTradeMailEventKind.Metadata
                && mailEvent.MailId == 61
                && mailEvent.Guid == MailGuid
                && mailEvent.Subject == "Thetford"
                && mailEvent.MailTicks == 2000);
        snapshot.TradeMailEvents[^1].Content.Should()
            .Be("2|T5_ITEM|20000|10000");
        snapshot.LatestTradeMailEventSequence.Should().Be(4);
    }

    [Test]
    public void AcceptedRecord_RoundTripsThroughTheCompatibleCodec()
    {
        var service = new TradeMailSessionService(new TradeSessionService());
        service.ProcessDirect(
            Metadata(
                0,
                70,
                "MARKETPLACE_SELLORDER_FINISHED_SUMMARY"),
            Context());
        var record = service.ProcessDirect(
                Content(0, 70, "3|T6_ITEM|900000|300000"),
                Context())
            .AcceptedRecords.Single();

        var json = TradeRecordCodec.Serialize([record]);
        var roundTrip = TradeRecordCodec.Deserialize(json);

        roundTrip.Records.Should().ContainSingle()
            .Which.Should().BeEquivalentTo(record);
    }

    private static TradeMailCorrelationContext Context()
    {
        return new TradeMailCorrelationContext(
            true,
            false,
            6.5,
            2.5);
    }

    private static TrackingTradeMailEvent Metadata(
        long sequence,
        long mailId,
        string mailTypeText)
    {
        return new TrackingTradeMailEvent(
            sequence,
            CaptureStartedAt.AddSeconds(sequence),
            TrackingTradeMailEventKind.Metadata,
            mailId)
        {
            Guid = MailGuid,
            Subject = "Bridgewatch Market",
            MailTypeText = mailTypeText,
            MailTicks = 638923248000000000L
        };
    }

    private static TrackingTradeMailEvent Content(
        long sequence,
        long mailId,
        string content)
    {
        return new TrackingTradeMailEvent(
            sequence,
            CaptureStartedAt.AddSeconds(sequence),
            TrackingTradeMailEventKind.Content,
            mailId)
        {
            Content = content
        };
    }

    private static TrackingPacketSnapshot Snapshot(
        DateTimeOffset captureStartedAt,
        long latest,
        params TrackingTradeMailEvent[] events)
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
            TradeMailEvents = events,
            LatestTradeMailEventSequence = latest
        };
    }
}

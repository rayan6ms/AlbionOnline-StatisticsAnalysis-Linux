using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Trade;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class ManualTradeCommandServiceTests
{
    private const long UtcTicks = 638923248000000123L;

    [Test]
    public void Execute_CreatesExactManualSellWithoutPersistenceActivity()
    {
        var tradeSession = new TradeSessionService();
        var service = new ManualTradeCommandService(
            tradeSession,
            () => UtcTicks);

        var result = service.Execute(new ManualTradeCommand(
            TradeRecordType.ManualSell,
            1_234,
            "Sold guild supplies\nwithout markup"));

        result.Status.Should().Be(ManualTradeCommandStatus.Accepted);
        result.WasAccepted.Should().BeTrue();
        result.Record.Should().Match<TradeRecord>(record =>
            record.Type == TradeRecordType.ManualSell
            && record.Id == UtcTicks
            && record.Ticks == UtcTicks
            && record.ClusterIndex == null
            && record.AuctionEntry == null
            && record.Description == "Sold guild supplies\nwithout markup");
        result.Record!.InstantBuySellContent.Should().Match<
            TradeInstantBuySellContent>(content =>
            content.InternalUnitPrice == 12_340_000
            && content.InternalDistanceFee == 0
            && content.Quantity == 1
            && content.TaxRate == 0);
        result.Snapshot.PendingPersistenceActivityCount.Should().Be(0);
        tradeSession.Current.Records.Should().Equal(result.Record);
    }

    [Test]
    public void Execute_CreatesManualBuyAndAcceptsNegativeValue()
    {
        var service = new ManualTradeCommandService(
            new TradeSessionService(),
            () => UtcTicks);

        var result = service.Execute(new ManualTradeCommand(
            TradeRecordType.ManualBuy,
            -5,
            null));

        result.Status.Should().Be(ManualTradeCommandStatus.Accepted);
        result.Record.Should().Match<TradeRecord>(record =>
            record.Type == TradeRecordType.ManualBuy
            && record.Description == null
            && record.InstantBuySellContent!.InternalUnitPrice == -50_000);
    }

    [Test]
    public void Execute_RejectsZeroBeforeTypeValidationAndTickCreation()
    {
        var tickCalls = 0;
        var service = new ManualTradeCommandService(
            new TradeSessionService(),
            () =>
            {
                tickCalls++;
                return UtcTicks;
            });

        var result = service.Execute(new ManualTradeCommand(
            TradeRecordType.Unknown,
            0,
            "ignored"));

        result.Status.Should().Be(
            ManualTradeCommandStatus.RejectedZeroValue);
        result.Record.Should().BeNull();
        result.Snapshot.Records.Should().BeEmpty();
        tickCalls.Should().Be(0);
    }

    [TestCase(TradeRecordType.Unknown)]
    [TestCase(TradeRecordType.InstantBuy)]
    [TestCase(TradeRecordType.Crafting)]
    public void Execute_RejectsEveryNonManualTypeWithoutCreatingTicks(
        TradeRecordType type)
    {
        var tickCalls = 0;
        var service = new ManualTradeCommandService(
            new TradeSessionService(),
            () =>
            {
                tickCalls++;
                return UtcTicks;
            });

        var result = service.Execute(new ManualTradeCommand(
            type,
            1,
            "ignored"));

        result.Status.Should().Be(
            ManualTradeCommandStatus.RejectedInvalidType);
        result.Record.Should().BeNull();
        tickCalls.Should().Be(0);
    }

    [Test]
    public void Execute_PreservesTheCurrentlyIneffectiveValueClamp()
    {
        const long valueAboveIntendedClamp = 9_000_000_000_001L;
        var service = new ManualTradeCommandService(
            new TradeSessionService(),
            () => UtcTicks);

        var result = service.Execute(new ManualTradeCommand(
            TradeRecordType.ManualSell,
            valueAboveIntendedClamp,
            "large"));

        result.Record!.InstantBuySellContent!.InternalUnitPrice.Should().Be(
            90_000_000_000_010_000L);
    }

    [Test]
    public void Execute_ReportsDuplicateAndStillDoesNotAdvanceCadence()
    {
        var tradeSession = new TradeSessionService();
        var service = new ManualTradeCommandService(
            tradeSession,
            () => UtcTicks);
        var command = new ManualTradeCommand(
            TradeRecordType.ManualBuy,
            75,
            "same tick");

        var accepted = service.Execute(command);
        var duplicate = service.Execute(command);

        accepted.Status.Should().Be(ManualTradeCommandStatus.Accepted);
        duplicate.Status.Should().Be(
            ManualTradeCommandStatus.PersistentDuplicate);
        duplicate.Record.Should().NotBeNull();
        duplicate.Snapshot.Records.Should().ContainSingle();
        duplicate.Snapshot.PendingPersistenceActivityCount.Should().Be(0);
    }

    [Test]
    public void AcceptedRecord_RoundTripsThroughTheCompatibleCodec()
    {
        var service = new ManualTradeCommandService(
            new TradeSessionService(),
            () => UtcTicks);
        var record = service.Execute(new ManualTradeCommand(
                TradeRecordType.ManualBuy,
                987_654,
                "verbatim | description"))
            .Record!;

        var roundTrip = TradeRecordCodec.Deserialize(
            TradeRecordCodec.Serialize([record]));

        TradeRecordCodec.Serialize(roundTrip.Records).Should().Be(
            TradeRecordCodec.Serialize([record]));
    }
}

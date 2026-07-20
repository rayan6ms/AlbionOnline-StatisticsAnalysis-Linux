using System.Globalization;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Trade;

namespace StatisticsAnalysisTool.Network.Tests.Trade;

[TestFixture]
public sealed class TradeCsvExportServiceTests
{
    private static readonly DateTime Timestamp =
        new(2026, 8, 2, 13, 14, 15, 678, DateTimeKind.Utc);

    [Test]
    public void EmptyExport_IsExactlyTheWindowsHeaderWithoutBom()
    {
        var result = new TradeCsvExportService().Build([]);

        result.RecordCount.Should().Be(0);
        result.Content.Should().Be(TradeCsvExportService.Header);
        result.Content[0].Should().Be('T');
        result.Content.Should().EndWith("PlayerTradeContent__Silver\n");
    }

    [Test]
    public void FullRow_PreservesColumnOrderCultureAndUnescapedText()
    {
        var record = new TradeRecord
        {
            Id = 1,
            Ticks = Timestamp.Ticks,
            Type = TradeRecordType.InstantSell,
            ClusterIndex = "Thetford",
            Description = "semi;line\nbreak",
            Amount = 7,
            AuctionEntry = new TradeAuctionEntry
            {
                UnitPriceSilver = 123_456,
                TotalDistanceFee = 20_000,
                TotalPriceSilver = 999_999,
                Amount = 3,
                Tier = 5,
                IsFinished = true,
                AuctionType = "offer",
                HasBuyerFetched = true,
                HasSellerFetched = false,
                SellerName = "Seller",
                ItemTypeId = "T5_MAIN_SWORD",
                EnchantmentLevel = 2,
                QualityLevel = 4,
                Expires = new DateTime(
                    2026, 8, 9, 10, 11, 12, 345,
                    DateTimeKind.Utc)
            },
            InstantBuySellContent = new TradeInstantBuySellContent
            {
                InternalUnitPrice = 123_456,
                InternalDistanceFee = 5_000,
                Quantity = 2,
                TaxRate = 4.5
            }
        };
        var source = new TradeQuerySource(
            record,
            new TradeQueryMetadata
            {
                ItemUniqueName = "T5_MAIN_SWORD",
                ItemName = "Schwert"
            });

        var result = new TradeCsvExportService().Build(
            [source],
            CultureInfo.GetCultureInfo("de-DE"));

        var row =
            "2026-08-02T13:14:15.678Z;Thetford;semi;line\nbreak;InstantSell;Schwert;" +
            ";0;0;;0;0;0;0;0;7;" +
            "12;2;99;3;5;True;offer;True;False;Seller;T5_MAIN_SWORD;2;4;2026-08-09T10:11:12.345Z;" +
            "12.3456;2;0.5;4,5;;;;;;";
        result.Content.Should().Be(TradeCsvExportService.Header + row);
        result.RecordCount.Should().Be(1);
    }

    [Test]
    public void Rows_UseWindowsCrLfAndLocalizedSilverInSourceOrder()
    {
        var first = Source(new TradeRecord
        {
            Id = 1,
            Ticks = Timestamp.Ticks,
            Type = TradeRecordType.PlayerTradeIncoming,
            PlayerTradeContent = new TradePlayerContent
            {
                PartnerName = "Partner;One",
                Direction = TradePlayerDirection.Incoming,
                IsSilver = true,
                Quantity = 1,
                InternalSilver = 1_234_567
            }
        });
        var second = Source(new TradeRecord
        {
            Id = 2,
            Ticks = Timestamp.AddSeconds(-1).Ticks,
            Type = TradeRecordType.ManualBuy,
            Description = "second",
            InstantBuySellContent = new TradeInstantBuySellContent
            {
                InternalUnitPrice = 50_000,
                Quantity = 1
            }
        });

        var result = new TradeCsvExportService().Build(
            [first, second],
            CultureInfo.InvariantCulture,
            key => key == "SILVER" ? "Prata" : key);

        var body = result.Content[TradeCsvExportService.Header.Length..];
        body.Should().Contain(";PlayerTradeIncoming;Prata;");
        body.Should().Contain("Partner;One;Incoming;True;1;123");
        body.Should().Contain("\r\n2026-08-02T13:14:14.678Z;");
        body.IndexOf("PlayerTradeIncoming", StringComparison.Ordinal)
            .Should().BeLessThan(body.IndexOf(
                "ManualBuy",
                StringComparison.Ordinal));
    }

    [Test]
    public void Cancellation_IsObservedBeforePublishingAnotherRow()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var action = () => new TradeCsvExportService().Build(
            [Source(new TradeRecord())],
            cancellationToken: cancellation.Token);

        action.Should().Throw<OperationCanceledException>();
    }

    private static TradeQuerySource Source(TradeRecord record)
    {
        return new TradeQuerySource(record, TradeQueryMetadata.Empty);
    }
}

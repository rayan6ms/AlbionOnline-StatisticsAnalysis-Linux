using System.Text.Json;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Trade;

namespace StatisticsAnalysisTool.Network.Tests.Trade;

public sealed class TradeRecordCodecTests
{
    [Test]
    public void PortableEnumValuesMatchTheWindowsPersistenceContract()
    {
        ((int)TradeRecordType.Unknown).Should().Be(0);
        ((int)TradeRecordType.Mail).Should().Be(1);
        ((int)TradeRecordType.InstantSell).Should().Be(2);
        ((int)TradeRecordType.InstantBuy).Should().Be(3);
        ((int)TradeRecordType.ManualSell).Should().Be(4);
        ((int)TradeRecordType.ManualBuy).Should().Be(5);
        ((int)TradeRecordType.Crafting).Should().Be(6);
        ((int)TradeRecordType.PlayerTradeIncoming).Should().Be(7);
        ((int)TradeRecordType.PlayerTradeOutgoing).Should().Be(8);
        ((int)TradePlayerDirection.Incoming).Should().Be(0);
        ((int)TradePlayerDirection.Outgoing).Should().Be(1);
    }

    [Test]
    public void EveryCurrentWindowsTradeTypeRoundTripsRawFields()
    {
        var records = CreateAllTradeTypes();

        var json = TradeRecordCodec.Serialize(records);
        var result = TradeRecordCodec.Deserialize(json);

        result.DuplicateCount.Should().Be(0);
        result.MigratedLegacyProperties.Should().BeFalse();
        result.Records.Should().BeEquivalentTo(
            records,
            options => options.WithStrictOrdering());
    }

    [Test]
    public void SerializationUsesStableNumericTypesAndRawPropertyNames()
    {
        var json = TradeRecordCodec.Serialize(CreateAllTradeTypes());
        using var document = JsonDocument.Parse(json);
        var mail = document.RootElement[0];
        var mailContent = mail.GetProperty("MailContent");

        mail.GetProperty("Type").GetInt32().Should().Be(1);
        mail.GetProperty("Guid").GetGuid().Should().NotBe(Guid.Empty);
        mailContent.GetProperty("InternalTotalPriceWithoutTax")
            .GetInt64().Should().Be(10_000);
        mailContent.GetProperty("InternalUnitPricePaidWithOverpayment")
            .GetInt64().Should().Be(5_200);
        mailContent.GetProperty("InternalTotalDistanceFee")
            .GetInt64().Should().Be(300);
        mail.TryGetProperty("CsvOutput", out _).Should().BeFalse();
        mailContent.TryGetProperty("TaxSetupPrice", out _).Should().BeFalse();
    }

    [Test]
    public void CurrentWindowsComputedExtrasAreAcceptedAndIgnored()
    {
        const string json = """
            [{
              "Id": 1,
              "Ticks": 2,
              "Type": 1,
              "MailContent": {
                "UsedQuantity": 1,
                "Quantity": 1,
                "UniqueItemName": "T4_BAG",
                "InternalTotalPriceWithoutTax": 5000,
                "InternalUnitPricePaidWithOverpayment": 5000,
                "InternalTotalDistanceFee": 0,
                "TaxRate": 4.0,
                "TaxSetupRate": 2.5,
                "TaxSetupPrice": { "InternalValue": 125 }
              },
              "CsvOutput": "computed;legacy;display"
            }]
            """;

        var result = TradeRecordCodec.Deserialize(json);

        var record = result.Records.Should().ContainSingle().Which;
        record.MailContent.Should().NotBeNull();
        record.MailContent!.InternalTotalPriceWithoutTax.Should().Be(5_000);
        TradeRecordCodec.Serialize(result.Records)
            .Should().NotContain("CsvOutput")
            .And.NotContain("TaxSetupPrice");
    }

    [Test]
    public void LegacyMailPropertiesMigrateExactly()
    {
        const string json = """
            [{
              "Id": 10,
              "Ticks": 20,
              "Type": 1,
              "MailContent": {
                "UsedQuantity": 2,
                "Quantity": 3,
                "UniqueItemName": "T5_CAPE",
                "InternalTotalPrice": 123456,
                "InternalUnitPrice": 65432,
                "InternalTotalDistanceFee": 77,
                "TaxRate": 4.0,
                "TaxSetupRate": 2.5
              }
            }]
            """;

        var result = TradeRecordCodec.Deserialize(json);

        result.MigratedLegacyProperties.Should().BeTrue();
        var record = result.Records.Should().ContainSingle().Which;
        record.MailContent.Should().NotBeNull();
        var mail = record.MailContent!;
        mail.InternalTotalPriceWithoutTax.Should().Be(123_456);
        mail.InternalUnitPricePaidWithOverpayment.Should().Be(65_432);
    }

    [Test]
    public void LoadDeduplicationUsesTheExactTypeSpecificWindowsKeys()
    {
        var records = new List<TradeRecord>
        {
            CreateRecord(TradeRecordType.Mail, 1, 10, 3),
            CreateRecord(TradeRecordType.Mail, 1, 99, 8),
            CreatePlayerRecord(2, 20, 5, TradePlayerDirection.Incoming, false),
            CreatePlayerRecord(2, 99, 5, TradePlayerDirection.Incoming, false),
            CreatePlayerRecord(2, 99, 5, TradePlayerDirection.Incoming, true),
            CreatePlayerRecord(2, 99, 5, TradePlayerDirection.Outgoing, false),
            CreateRecord(TradeRecordType.InstantBuy, 3, 30, 7),
            CreateRecord(TradeRecordType.InstantBuy, 3, 30, 7),
            CreateRecord(TradeRecordType.InstantBuy, 3, 31, 7)
        };

        var result = TradeRecordCodec.Deserialize(
            TradeRecordCodec.Serialize(records));

        result.DuplicateCount.Should().Be(3);
        result.Records.Should().HaveCount(6);
        result.Records.Select(record => record.Ticks)
            .Should().Equal(10, 20, 99, 99, 30, 31);
    }

    [Test]
    public void MissingPlayerPayloadDeduplicatesLikeItsWindowsDefault()
    {
        TradeRecord[] records =
        [
            new()
            {
                Type = TradeRecordType.PlayerTradeIncoming,
                Id = 1,
                ItemIndex = 2
            },
            new()
            {
                Type = TradeRecordType.PlayerTradeIncoming,
                Id = 1,
                ItemIndex = 2,
                PlayerTradeContent = new TradePlayerContent
                {
                    Direction = TradePlayerDirection.Incoming,
                    IsSilver = false
                }
            }
        ];

        var result = TradeRecordCodec.Deserialize(
            TradeRecordCodec.Serialize(records));

        result.DuplicateCount.Should().Be(1);
        result.Records.Should().ContainSingle();
    }

    [Test]
    public void UnknownAndOutOfRangeTypesAreDroppedWithoutReordering()
    {
        const string json = """
            [
              { "Id": 1, "Ticks": 1, "Type": 0 },
              { "Id": 2, "Ticks": 2, "Type": 4 },
              { "Id": 3, "Ticks": 3, "Type": 99 },
              { "Id": 4, "Ticks": 4, "Type": 5 }
            ]
            """;

        var result = TradeRecordCodec.Deserialize(json);

        result.Records.Select(record => record.Id).Should().Equal(2, 4);
    }

    [Test]
    public void EmptyInputAndLegacyNonArrayFollowWindowsBehavior()
    {
        TradeRecordCodec.Deserialize(null).Records.Should().BeEmpty();
        TradeRecordCodec.Deserialize(string.Empty).Records.Should().BeEmpty();
        TradeRecordCodec.Deserialize("   ").Records.Should().BeEmpty();

        var legacyObject = TradeRecordCodec.Deserialize(
            "{\"InternalTotalPrice\":123}");
        legacyObject.Records.Should().BeEmpty();
        legacyObject.MigratedLegacyProperties.Should().BeFalse();
    }

    [Test]
    public void MalformedJsonRemainsAnExplicitJsonException()
    {
        var action = () => TradeRecordCodec.Deserialize("[{\"Id\":1");

        action.Should().Throw<JsonException>();
    }

    [Test]
    public void NamedFloatingPointLiteralsRemainCompatibleWithFileController()
    {
        var record = CreateRecord(TradeRecordType.Mail, 1, 2, 0) with
        {
            MailContent = new TradeMailContent
            {
                TaxRate = double.NaN,
                TaxSetupRate = double.PositiveInfinity
            }
        };

        var result = TradeRecordCodec.Deserialize(
            TradeRecordCodec.Serialize([record]));
        var mail = result.Records.Single().MailContent!;

        double.IsNaN(mail.TaxRate).Should().BeTrue();
        double.IsPositiveInfinity(mail.TaxSetupRate).Should().BeTrue();
    }

    [Test]
    public void AuctionBuyerValuesPreserveArbitraryWindowsJsonScalars()
    {
        const string json = """
            [{
              "Id": 1,
              "Ticks": 2,
              "Type": 3,
              "AuctionEntry": {
                "BuyerCharacterId": 987654321,
                "BuyerName": "Buyer"
              }
            }]
            """;

        var decoded = TradeRecordCodec.Deserialize(json);
        var encoded = TradeRecordCodec.Serialize(decoded.Records);
        using var document = JsonDocument.Parse(encoded);
        var auction = document.RootElement[0].GetProperty("AuctionEntry");

        auction.GetProperty("BuyerCharacterId").GetInt64()
            .Should().Be(987_654_321);
        auction.GetProperty("BuyerName").GetString().Should().Be("Buyer");
    }

    private static IReadOnlyList<TradeRecord> CreateAllTradeTypes()
    {
        return
        [
            new TradeRecord
            {
                Type = TradeRecordType.Mail,
                Id = 1,
                Ticks = 100,
                ClusterIndex = "3005",
                Description = "mail",
                Guid = Guid.Parse("11111111-2222-3333-4444-555555555555"),
                MailTypeText = "MARKETPLACE_SELL_ORDER_FINISHED",
                MailContent = new TradeMailContent
                {
                    UsedQuantity = 2,
                    Quantity = 3,
                    UniqueItemName = "T4_BAG",
                    InternalTotalPriceWithoutTax = 10_000,
                    InternalUnitPricePaidWithOverpayment = 5_200,
                    InternalTotalDistanceFee = 300,
                    TaxRate = 4.0,
                    TaxSetupRate = 2.5
                }
            },
            CreateRecord(TradeRecordType.InstantSell, 2, 200, 0) with
            {
                ClusterIndex = "1002",
                InstantBuySellContent = CreateInstantContent(),
                AuctionEntry = CreateAuctionEntry()
            },
            CreateRecord(TradeRecordType.InstantBuy, 3, 300, 42) with
            {
                ClusterIndex = "1002",
                InstantBuySellContent = CreateInstantContent(),
                AuctionEntry = CreateAuctionEntry()
            },
            CreateRecord(TradeRecordType.ManualSell, 4, 400, 0) with
            {
                Description = "manual sell",
                InstantBuySellContent = CreateInstantContent()
            },
            CreateRecord(TradeRecordType.ManualBuy, 5, 500, 0) with
            {
                Description = "manual buy",
                InstantBuySellContent = CreateInstantContent()
            },
            CreateRecord(TradeRecordType.Crafting, 6, 600, 77) with
            {
                Description = "crafting",
                InstantBuySellContent = CreateInstantContent()
            },
            CreatePlayerRecord(
                7,
                700,
                88,
                TradePlayerDirection.Incoming,
                false),
            CreatePlayerRecord(
                8,
                800,
                0,
                TradePlayerDirection.Outgoing,
                true)
        ];
    }

    private static TradeRecord CreateRecord(
        TradeRecordType type,
        long id,
        long ticks,
        int itemIndex)
    {
        return new TradeRecord
        {
            Type = type,
            Id = id,
            Ticks = ticks,
            ItemIndex = itemIndex
        };
    }

    private static TradeRecord CreatePlayerRecord(
        long id,
        long ticks,
        int itemIndex,
        TradePlayerDirection direction,
        bool isSilver)
    {
        return new TradeRecord
        {
            Type = direction == TradePlayerDirection.Incoming
                ? TradeRecordType.PlayerTradeIncoming
                : TradeRecordType.PlayerTradeOutgoing,
            Id = id,
            Ticks = ticks,
            ItemIndex = itemIndex,
            ClusterIndex = "PLAYER_TRADE_ISLAND|My%20Island|3005",
            Description = "player trade",
            Guid = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee"),
            PlayerTradeContent = new TradePlayerContent
            {
                PartnerName = "Partner",
                Direction = direction,
                IsSilver = isSilver,
                Quantity = isSilver ? 0 : 4,
                InternalSilver = isSilver ? 12_345 : 0
            }
        };
    }

    private static TradeInstantBuySellContent CreateInstantContent()
    {
        return new TradeInstantBuySellContent
        {
            InternalUnitPrice = 1_000,
            InternalDistanceFee = 25,
            Quantity = 4,
            TaxRate = 4.0
        };
    }

    private static TradeAuctionEntry CreateAuctionEntry()
    {
        return new TradeAuctionEntry
        {
            Id = 90,
            UnitPriceSilver = 1_000,
            TotalDistanceFee = 100,
            TotalPriceSilver = 4_000,
            Amount = 4,
            Tier = 4,
            IsFinished = true,
            AuctionType = "offer",
            HasBuyerFetched = true,
            HasSellerFetched = false,
            SellerCharacterId = "seller-id",
            SellerName = "Seller",
            ItemTypeId = "T4_BAG",
            ItemGroupTypeId = "BAG",
            EnchantmentLevel = 1,
            QualityLevel = 2,
            Expires = new DateTime(2026, 8, 3, 12, 0, 0, DateTimeKind.Utc),
            ReferenceId = "reference"
        };
    }
}

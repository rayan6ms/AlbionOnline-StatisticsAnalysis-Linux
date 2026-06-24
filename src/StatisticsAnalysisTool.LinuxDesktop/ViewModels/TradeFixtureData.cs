using StatisticsAnalysisTool.ApplicationCore.Trade;

namespace StatisticsAnalysisTool.LinuxDesktop.ViewModels;

internal static class TradeFixtureData
{
    public static string NormalizeMode(string mode)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mode);
        return mode.Trim().ToLowerInvariant() switch
        {
            "empty" => "empty",
            "populated" or "overview" => "populated",
            "filtered" => "filtered",
            "selected" => "selected",
            _ => throw new ArgumentOutOfRangeException(
                nameof(mode),
                mode,
                "Trade fixture must be empty, populated, filtered, or selected.")
        };
    }

    public static IReadOnlyList<TradeRecord> CreateRecords(
        string mode,
        DateTimeOffset observedAt)
    {
        var normalized = NormalizeMode(mode);
        if (normalized == "empty")
        {
            return [];
        }

        return
        [
            Mail(1, "MARKETPLACE_BUYORDER_FINISHED_SUMMARY", observedAt),
            Mail(2, "MARKETPLACE_SELLORDER_FINISHED_SUMMARY", observedAt),
            Mail(3, "MARKETPLACE_SELLORDER_EXPIRED_SUMMARY", observedAt),
            Mail(4, "MARKETPLACE_BUYORDER_EXPIRED_SUMMARY", observedAt),
            Instant(5, TradeRecordType.InstantSell, observedAt),
            Instant(6, TradeRecordType.InstantBuy, observedAt),
            Instant(
                7,
                TradeRecordType.ManualSell,
                observedAt,
                "Fixture manual sale"),
            Instant(
                8,
                TradeRecordType.ManualBuy,
                observedAt,
                "Fixture manual buy"),
            Instant(
                9,
                TradeRecordType.Crafting,
                observedAt,
                "Fixture craft"),
            Player(
                10,
                TradeRecordType.PlayerTradeIncoming,
                observedAt,
                isSilver: false),
            Player(
                11,
                TradeRecordType.PlayerTradeOutgoing,
                observedAt,
                isSilver: true)
        ];
    }

    private static TradeRecord Mail(
        long id,
        string mailType,
        DateTimeOffset observedAt) => new()
    {
        Id = id,
        Ticks = observedAt.UtcDateTime.AddMinutes(-id).Ticks,
        Type = TradeRecordType.Mail,
        ItemIndex = 9_101,
        ClusterIndex = id == 2 ? "0007" : "3005",
        MailTypeText = mailType,
        MailContent = new TradeMailContent
        {
            UsedQuantity = 2,
            Quantity = 3,
            UniqueItemName = "T6_MAIN_SWORD_FIXTURE",
            InternalTotalPriceWithoutTax = id * 1_000_000,
            InternalUnitPricePaidWithOverpayment = id * 600_000,
            InternalTotalDistanceFee = id * 10_000,
            TaxRate = 4,
            TaxSetupRate = 2.5
        }
    };

    private static TradeRecord Instant(
        long id,
        TradeRecordType type,
        DateTimeOffset observedAt,
        string? description = null) => new()
    {
        Id = id,
        Ticks = observedAt.UtcDateTime.AddMinutes(-id).Ticks,
        Type = type,
        ItemIndex = 9_101,
        ClusterIndex = id == 7 ? "3003" : "0007",
        Description = description,
        InstantBuySellContent = new TradeInstantBuySellContent
        {
            InternalUnitPrice = id * 100_000,
            InternalDistanceFee = 10_000,
            Quantity = 2,
            TaxRate = 4
        }
    };

    private static TradeRecord Player(
        long id,
        TradeRecordType type,
        DateTimeOffset observedAt,
        bool isSilver) => new()
    {
        Id = id,
        Ticks = observedAt.UtcDateTime.AddMinutes(-id).Ticks,
        Type = type,
        ItemIndex = isSilver ? 0 : 9_202,
        ClusterIndex = "5003",
        PlayerTradeContent = new TradePlayerContent
        {
            PartnerName = "Fixture Partner",
            Direction = type == TradeRecordType.PlayerTradeIncoming
                ? TradePlayerDirection.Incoming
                : TradePlayerDirection.Outgoing,
            IsSilver = isSilver,
            Quantity = isSilver ? 0 : 4,
            InternalSilver = isSilver ? 5_000_000 : 0
        }
    };
}

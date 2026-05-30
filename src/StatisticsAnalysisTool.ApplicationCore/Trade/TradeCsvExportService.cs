using System.Globalization;
namespace StatisticsAnalysisTool.ApplicationCore.Trade;

public sealed record TradeCsvExport(
    string Content,
    int RecordCount);

public sealed class TradeCsvExportService
{
    public const string Header =
        "Ticks;ClusterIndex;Description;Type;ItemName;MailTypeText;" +
        "MailContent__UsedQuantity;MailContent__Quantity;MailContent__UniqueItemName;MailContent__TotalPrice;MailContent__UnitPrice;" +
        "MailContent__TotalDistanceFee;MailContent__TaxRate;MailContent__TaxSetupRate;Amount;" +
        "AuctionEntry__UnitPriceSilver;AuctionEntry__TotalDistanceFee;AuctionEntry__TotalPriceSilver;AuctionEntry__Amount;AuctionEntry__Tier;AuctionEntry__IsFinished;" +
        "AuctionEntry__AuctionType;AuctionEntry__HasBuyerFetched;AuctionEntry__HasSellerFetched;AuctionEntry__SellerName;" +
        "AuctionEntry__ItemTypeId;AuctionEntry__EnchantmentLevel;AuctionEntry__QualityLevel;AuctionEntry__Expires;" +
        "InstantBuySellContent__UnitPrice;InstantBuySellContent__Quantity;InstantBuySellContent__TotalDistanceFee;InstantBuySellContent__TaxRate;" +
        "PlayerTradeContent__PartnerName;PlayerTradeContent__Direction;PlayerTradeContent__IsSilver;PlayerTradeContent__Quantity;PlayerTradeContent__Silver\n";

    public TradeCsvExport Build(
        IEnumerable<TradeQuerySource>? sources,
        CultureInfo? culture = null,
        Func<string, string>? translate = null,
        CancellationToken cancellationToken = default)
    {
        culture ??= CultureInfo.CurrentCulture;
        translate ??= key => key;
        var rows = new List<string>();
        foreach (var source in sources ?? [])
        {
            cancellationToken.ThrowIfCancellationRequested();
            ArgumentNullException.ThrowIfNull(source.Record);
            rows.Add(BuildRow(
                source.Record,
                source.Metadata ?? TradeQueryMetadata.Empty,
                culture,
                translate));
        }

        // WPF hard-codes LF after the header and joins rows with the Windows
        // environment newline. Preserve those observable bytes on Linux.
        return new TradeCsvExport(
            Header + string.Join("\r\n", rows),
            rows.Count);
    }

    private static string BuildRow(
        TradeRecord record,
        TradeQueryMetadata metadata,
        CultureInfo culture,
        Func<string, string> translate)
    {
        var itemName = record.Type is TradeRecordType.PlayerTradeIncoming
                or TradeRecordType.PlayerTradeOutgoing
            && record.PlayerTradeContent?.IsSilver == true
                ? translate("SILVER")
                : record.Type is TradeRecordType.InstantBuy
                        or TradeRecordType.InstantSell
                    && record.ItemIndex <= 0
                    && string.Equals(
                        record.AuctionEntry?.ItemTypeId,
                        GoldMarketTradeRequest.ItemTypeId,
                        StringComparison.Ordinal)
                    ? translate("GOLD")
                    : FirstNonEmpty(
                        metadata.ItemName,
                        metadata.ItemUniqueName,
                        "UNKNOWN_ITEM");
        var timestamp = new DateTime(record.Ticks, DateTimeKind.Utc)
            .ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);

        return $"{timestamp};{record.ClusterIndex ?? string.Empty};{record.Description ?? string.Empty};{record.Type};{itemName}" +
               $";{record.MailTypeText ?? string.Empty};{BuildMail(record.MailContent, culture)};{record.Amount};{BuildAuction(record.AuctionEntry)};{BuildInstant(record.InstantBuySellContent, culture)};{BuildPlayer(record.PlayerTradeContent)}";
    }

    private static string BuildMail(
        TradeMailContent? mail,
        CultureInfo culture)
    {
        mail ??= new TradeMailContent();
        return $"{mail.UsedQuantity};{mail.Quantity};{mail.UniqueItemName ?? string.Empty};" +
               $"{ToFixedText(mail.InternalTotalPriceWithoutTax)};" +
               $"{ToFixedText(TradeRecordValueService.GetMailUnitInternal(mail))};" +
               $"{ToFixedText(mail.InternalTotalDistanceFee)};" +
               $"{mail.TaxRate.ToString(culture)};{mail.TaxSetupRate.ToString(culture)}";
    }

    private static string BuildAuction(TradeAuctionEntry? auction)
    {
        if (auction is null)
        {
            return string.Empty;
        }

        var expires = auction.Expires.ToString(
            "yyyy-MM-ddTHH:mm:ss.fffZ",
            CultureInfo.InvariantCulture);
        return $"{TradeRecordValueService.ToInteger(auction.UnitPriceSilver)};" +
               $"{TradeRecordValueService.ToInteger(auction.TotalDistanceFee)};" +
               $"{TradeRecordValueService.ToInteger(auction.TotalPriceSilver)};" +
               $"{auction.Amount};{auction.Tier};{auction.IsFinished};" +
               $"{auction.AuctionType ?? string.Empty};{auction.HasBuyerFetched};{auction.HasSellerFetched};" +
               $"{auction.SellerName};{auction.ItemTypeId ?? string.Empty};" +
               $"{auction.EnchantmentLevel};{auction.QualityLevel};{expires}";
    }

    private static string BuildInstant(
        TradeInstantBuySellContent? instant,
        CultureInfo culture)
    {
        if (instant is null)
        {
            return string.Empty;
        }

        return $"{ToFixedText(instant.InternalUnitPrice)};{instant.Quantity};" +
               $"{ToFixedText(instant.InternalDistanceFee)};" +
               $"{instant.TaxRate.ToString(culture)};";
    }

    private static string BuildPlayer(TradePlayerContent? player)
    {
        return player is null
            ? ";;;;"
            : $"{player.PartnerName};{player.Direction};{player.IsSilver};" +
              $"{player.Quantity};{TradeRecordValueService.ToInteger(player.InternalSilver)}";
    }

    private static string ToFixedText(long internalValue)
    {
        return ((double) internalValue / TradeRecordValueService.InternalFactor)
            .ToString(CultureInfo.InvariantCulture);
    }

    private static string FirstNonEmpty(params string[] values)
    {
        return values.First(value => !string.IsNullOrEmpty(value));
    }
}

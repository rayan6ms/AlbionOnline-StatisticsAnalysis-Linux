namespace StatisticsAnalysisTool.ApplicationCore.Trade;

public sealed record TradeRecordValues(
    long MailUnitPrice,
    long MailTotalPrice,
    long InstantUnitPrice,
    long InstantTotalPrice,
    long PlayerSilver,
    TradeProfitRecord Analytics);

public sealed class TradeRecordValueService
{
    public const long InternalFactor = 10_000L;

    public TradeRecordValues GetValues(TradeRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        var mail = record.MailContent;
        var instant = record.InstantBuySellContent;
        var player = record.PlayerTradeContent;
        var mailTotalPrice = ToInteger(mail?.InternalTotalPriceWithoutTax ?? 0);
        var mailUnitPrice = GetMailUnitPrice(mail);
        var instantUnitPrice = ToInteger(instant?.InternalUnitPrice ?? 0);
        var instantTotalInternal = GetInstantTotalInternal(instant);
        var instantTotalPrice = ToInteger(instantTotalInternal);
        var playerSilver = ToInteger(player?.InternalSilver ?? 0);

        return new TradeRecordValues(
            mailUnitPrice,
            mailTotalPrice,
            instantUnitPrice,
            instantTotalPrice,
            playerSilver,
            GetAnalytics(
                record,
                mailTotalPrice,
                instantTotalPrice,
                playerSilver));
    }

    public static long ToInteger(long internalValue)
    {
        return internalValue / InternalFactor;
    }

    public static string ToInvariantText(long internalValue)
    {
        return ((double) internalValue / InternalFactor).ToString(
            System.Globalization.CultureInfo.InvariantCulture);
    }

    public static long GetMailUnitInternal(TradeMailContent? mail)
    {
        if (mail is null)
        {
            return 0;
        }

        var total = (double) mail.InternalTotalPriceWithoutTax
                    / InternalFactor;
        return total <= 0 || mail.UsedQuantity <= 0
            ? 0
            : FromFloatingPoint(total / mail.UsedQuantity);
    }

    public static long GetInstantTotalInternal(
        TradeInstantBuySellContent? instant)
    {
        return instant is null
            ? 0
            : unchecked(
                (instant.InternalUnitPrice + instant.InternalDistanceFee)
                * instant.Quantity);
    }

    public static long GetMailTax(TradeMailContent? mail)
    {
        return mail is null
            ? 0
            : ToInteger(FromFloatingPoint(
                (double) mail.InternalTotalPriceWithoutTax
                / InternalFactor
                / 100
                * mail.TaxRate));
    }

    public static long GetMailSetupTax(TradeMailContent? mail)
    {
        return mail is null
            ? 0
            : ToInteger(FromFloatingPoint(
                (double) mail.InternalTotalPriceWithoutTax
                / InternalFactor
                / 100
                * mail.TaxSetupRate));
    }

    public static long GetInstantTax(TradeInstantBuySellContent? instant)
    {
        return instant is null
            ? 0
            : ToInteger(FromFloatingPoint(
                (double) GetInstantTotalInternal(instant)
                / InternalFactor
                / 100
                * instant.TaxRate));
    }

    private static long GetMailUnitPrice(TradeMailContent? mail)
    {
        return ToInteger(GetMailUnitInternal(mail));
    }

    private static long FromFloatingPoint(double value)
    {
        value = Math.Min(Math.Max(value, double.MinValue), double.MaxValue);
        return unchecked((long) Math.Round(value * InternalFactor));
    }

    private static TradeProfitRecord GetAnalytics(
        TradeRecord record,
        long mailTotalPrice,
        long instantTotalPrice,
        long playerSilver)
    {
        var timestamp = new DateTime(record.Ticks);
        var mailType = TradeMailSessionService.ConvertToMailType(
            record.MailTypeText);
        var mail = record.MailContent;
        var instant = record.InstantBuySellContent;
        var player = record.PlayerTradeContent;

        return record.Type switch
        {
            TradeRecordType.Mail when mailType is
                TradeMailType.MarketplaceSellOrderFinished
                or TradeMailType.MarketplaceSellOrderExpired => new(
                    timestamp,
                    mailTotalPrice,
                    0,
                    GetMailTax(mail) + GetMailSetupTax(mail),
                    GetMailQuantity(mail),
                    0),
            TradeRecordType.Mail when mailType is
                TradeMailType.MarketplaceBuyOrderFinished
                or TradeMailType.MarketplaceBuyOrderExpired => new(
                    timestamp,
                    0,
                    mailTotalPrice,
                    GetMailTax(mail) + GetMailSetupTax(mail),
                    0,
                    GetMailQuantity(mail)),
            TradeRecordType.InstantSell => new(
                timestamp,
                instantTotalPrice,
                0,
                GetInstantTax(instant),
                instant?.Quantity ?? 0,
                0),
            TradeRecordType.InstantBuy => new(
                timestamp,
                0,
                instantTotalPrice,
                0,
                0,
                instant?.Quantity ?? 0),
            TradeRecordType.ManualSell => new(
                timestamp,
                instantTotalPrice,
                0,
                0,
                instant?.Quantity ?? 0,
                0),
            TradeRecordType.ManualBuy or TradeRecordType.Crafting => new(
                timestamp,
                0,
                instantTotalPrice,
                0,
                0,
                instant?.Quantity ?? 0),
            TradeRecordType.PlayerTradeIncoming => new(
                timestamp,
                player?.IsSilver == true ? playerSilver : 0,
                0,
                0,
                player?.IsSilver == false ? player.Quantity : 0,
                0),
            TradeRecordType.PlayerTradeOutgoing => new(
                timestamp,
                0,
                player?.IsSilver == true ? playerSilver : 0,
                0,
                0,
                player?.IsSilver == false ? player.Quantity : 0),
            _ => new TradeProfitRecord(timestamp, 0, 0, 0)
        };
    }

    private static int GetMailQuantity(TradeMailContent? mail)
    {
        if (mail is null)
        {
            return 0;
        }

        return mail.UsedQuantity > 0
            ? mail.UsedQuantity
            : mail.Quantity;
    }
}

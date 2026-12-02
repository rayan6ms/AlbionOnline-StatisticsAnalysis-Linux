using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Trade;

public enum TradeMailType
{
    Unknown,
    MarketplaceBuyOrderFinished,
    MarketplaceSellOrderFinished,
    MarketplaceSellOrderExpired,
    MarketplaceBuyOrderExpired
}

public sealed record TradeMailCorrelationContext(
    bool IsTradeMonitoringActive,
    bool IgnoreMailsWithZeroValues,
    double MarketTaxRate,
    double MarketTaxSetupRate,
    int PersistenceThreshold = 10)
{
    public static TradeMailCorrelationContext Disabled { get; } = new(
        false,
        false,
        0,
        0);
}

public sealed record TradeMailCorrelationSnapshot(
    int MetadataCount,
    long? LatestEventSequence,
    bool HasSequenceGap,
    DateTimeOffset? CaptureStartedAt,
    TradeSessionSnapshot TradeSession);

public sealed record TradeMailCorrelationResult(
    TradeMailCorrelationSnapshot Snapshot,
    IReadOnlyList<TradeRecord> GeneratedRecords,
    IReadOnlyList<TradeRecord> AcceptedRecords,
    TradePersistenceRequest? PersistenceRequest);

public sealed class TradeMailSessionService
{
    private const long FixPointFactor = 10_000;
    private readonly object _sync = new();
    private readonly TradeSessionService _tradeSession;
    private readonly Dictionary<long, TrackingTradeMailEvent> _metadata = [];
    private DateTimeOffset? _captureStartedAt;
    private long? _latestEventSequence;
    private bool _hasSequenceGap;

    public TradeMailSessionService(TradeSessionService tradeSession)
    {
        ArgumentNullException.ThrowIfNull(tradeSession);
        _tradeSession = tradeSession;
        Current = CreateSnapshot();
    }

    public TradeMailCorrelationSnapshot Current { get; private set; }

    public TradeMailCorrelationSnapshot SetReplayBaseline(
        DateTimeOffset? captureStartedAt,
        long? latestEventSequence)
    {
        lock (_sync)
        {
            _metadata.Clear();
            _captureStartedAt = captureStartedAt;
            _latestEventSequence = latestEventSequence;
            _hasSequenceGap = false;
            return Current = CreateSnapshot();
        }
    }

    public TradeMailCorrelationResult Apply(
        TrackingPacketSnapshot snapshot,
        TradeMailCorrelationContext context)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(context);

        lock (_sync)
        {
            var captureChanged =
                _captureStartedAt is { } previousCapture
                && snapshot.CaptureStartedAt is { } nextCapture
                && previousCapture != nextCapture;
            var sequenceRestarted =
                _latestEventSequence is { } previousSequence
                && snapshot.LatestTradeMailEventSequence is { } restartLatest
                && restartLatest < previousSequence;
            if (captureChanged || sequenceRestarted)
            {
                _metadata.Clear();
                _latestEventSequence = null;
                _hasSequenceGap = false;
            }

            _captureStartedAt = snapshot.CaptureStartedAt
                                ?? _captureStartedAt;
            if (snapshot.LatestTradeMailEventSequence is not { } latest)
            {
                return Unchanged();
            }

            var ordered = snapshot.TradeMailEvents
                .OrderBy(mailEvent => mailEvent.Sequence)
                .ToArray();
            var newEvents = _latestEventSequence is { } previous
                ? ordered.Where(mailEvent =>
                    mailEvent.Sequence > previous).ToArray()
                : ordered;
            DetectGap(latest, newEvents);

            var generated = new List<TradeRecord>();
            var accepted = new List<TradeRecord>();
            TradePersistenceRequest? persistenceRequest = null;
            foreach (var mailEvent in newEvents)
            {
                ApplyEvent(
                    mailEvent,
                    context,
                    generated,
                    accepted,
                    ref persistenceRequest);
            }

            _latestEventSequence = latest;
            return Publish(generated, accepted, persistenceRequest);
        }
    }

    public TradeMailCorrelationResult Record(
        TrackingTradeMailEvent mailEvent,
        TradeMailCorrelationContext context)
    {
        ArgumentNullException.ThrowIfNull(mailEvent);
        ArgumentNullException.ThrowIfNull(context);

        lock (_sync)
        {
            if (_latestEventSequence is { } previous)
            {
                if (mailEvent.Sequence <= previous)
                {
                    return Unchanged();
                }

                if (mailEvent.Sequence > previous + 1)
                {
                    _hasSequenceGap = true;
                }
            }
            else if (mailEvent.Sequence > 1)
            {
                _hasSequenceGap = true;
            }

            var result = ApplyDirect(mailEvent, context);
            _latestEventSequence = mailEvent.Sequence;
            return Publish(
                result.GeneratedRecords,
                result.AcceptedRecords,
                result.PersistenceRequest);
        }
    }

    public TradeMailCorrelationResult ProcessDirect(
        TrackingTradeMailEvent mailEvent,
        TradeMailCorrelationContext context)
    {
        ArgumentNullException.ThrowIfNull(mailEvent);
        ArgumentNullException.ThrowIfNull(context);

        lock (_sync)
        {
            var result = ApplyDirect(mailEvent, context);
            return Publish(
                result.GeneratedRecords,
                result.AcceptedRecords,
                result.PersistenceRequest);
        }
    }

    public static TradeMailType ConvertToMailType(string? typeText)
    {
        return typeText switch
        {
            "MARKETPLACE_BUYORDER_FINISHED_SUMMARY" =>
                TradeMailType.MarketplaceBuyOrderFinished,
            "MARKETPLACE_SELLORDER_FINISHED_SUMMARY" =>
                TradeMailType.MarketplaceSellOrderFinished,
            "MARKETPLACE_SELLORDER_EXPIRED_SUMMARY"
                or "BLACKMARKET_SELLORDER_EXPIRED_SUMMARY" =>
                TradeMailType.MarketplaceSellOrderExpired,
            "MARKETPLACE_BUYORDER_EXPIRED_SUMMARY" =>
                TradeMailType.MarketplaceBuyOrderExpired,
            _ => TradeMailType.Unknown
        };
    }

    public static TradeMailContent ConvertContent(
        TradeMailType type,
        string? content,
        double taxRate,
        double taxSetupRate)
    {
        return type switch
        {
            TradeMailType.MarketplaceBuyOrderFinished =>
                ConvertBuyOrderFinished(content, taxSetupRate),
            TradeMailType.MarketplaceSellOrderFinished =>
                ConvertSellOrderFinished(
                    content,
                    taxRate,
                    taxSetupRate),
            TradeMailType.MarketplaceSellOrderExpired =>
                ConvertSellOrderExpired(
                    content,
                    taxRate,
                    taxSetupRate),
            TradeMailType.MarketplaceBuyOrderExpired =>
                ConvertBuyOrderExpired(content, taxSetupRate),
            _ => new TradeMailContent()
        };
    }

    private TradeMailCorrelationResult ApplyDirect(
        TrackingTradeMailEvent mailEvent,
        TradeMailCorrelationContext context)
    {
        var generated = new List<TradeRecord>();
        var accepted = new List<TradeRecord>();
        TradePersistenceRequest? persistenceRequest = null;
        ApplyEvent(
            mailEvent,
            context,
            generated,
            accepted,
            ref persistenceRequest);
        return new TradeMailCorrelationResult(
            Current,
            generated.AsReadOnly(),
            accepted.AsReadOnly(),
            persistenceRequest);
    }

    private void ApplyEvent(
        TrackingTradeMailEvent mailEvent,
        TradeMailCorrelationContext context,
        List<TradeRecord> generated,
        List<TradeRecord> accepted,
        ref TradePersistenceRequest? persistenceRequest)
    {
        if (mailEvent.MailId <= 0)
        {
            return;
        }

        if (mailEvent.Kind == TrackingTradeMailEventKind.Metadata)
        {
            if (_metadata.Count >= 2048 && !_metadata.ContainsKey(mailEvent.MailId))
            {
                _metadata.Clear();
            }

            _metadata[mailEvent.MailId] = mailEvent;
            return;
        }

        if (mailEvent.Kind != TrackingTradeMailEventKind.Content
            || !context.IsTradeMonitoringActive
            || !_metadata.TryGetValue(mailEvent.MailId, out var metadata))
        {
            return;
        }

        var mailType = ConvertToMailType(metadata.MailTypeText);
        if (mailType == TradeMailType.Unknown)
        {
            return;
        }

        var mailContent = ConvertContent(
            mailType,
            mailEvent.Content,
            context.MarketTaxRate,
            context.MarketTaxSetupRate);
        if (context.IgnoreMailsWithZeroValues
            && mailContent.InternalTotalPriceWithoutTax == 0
            && mailContent.UsedQuantity == 0)
        {
            return;
        }

        var record = new TradeRecord
        {
            Ticks = metadata.MailTicks,
            Type = TradeRecordType.Mail,
            Guid = metadata.Guid ?? Guid.Empty,
            Id = mailEvent.MailId,
            ClusterIndex = metadata.Subject,
            MailTypeText = metadata.MailTypeText,
            MailContent = mailContent
        };
        generated.Add(record);
        var addResult = _tradeSession.Add(record);
        if (!addResult.WasAccepted)
        {
            return;
        }

        accepted.Add(record);
        persistenceRequest = _tradeSession.RecordPersistenceActivity(
            context.PersistenceThreshold);
    }

    private void DetectGap(
        long latest,
        IReadOnlyList<TrackingTradeMailEvent> newEvents)
    {
        if (_latestEventSequence is { } previous)
        {
            if (latest > previous
                && (newEvents.Count == 0
                    || newEvents[0].Sequence > previous + 1))
            {
                _hasSequenceGap = true;
            }
        }
        else if ((newEvents.Count == 0 && latest > 0)
                 || (newEvents.Count > 0
                     && newEvents[0].Sequence > 1))
        {
            _hasSequenceGap = true;
        }
    }

    private TradeMailCorrelationResult Publish(
        IReadOnlyList<TradeRecord> generated,
        IReadOnlyList<TradeRecord> accepted,
        TradePersistenceRequest? persistenceRequest)
    {
        Current = CreateSnapshot();
        return new TradeMailCorrelationResult(
            Current,
            generated,
            accepted,
            persistenceRequest);
    }

    private TradeMailCorrelationResult Unchanged()
    {
        return new TradeMailCorrelationResult(
            Current,
            [],
            [],
            null);
    }

    private TradeMailCorrelationSnapshot CreateSnapshot()
    {
        return new TradeMailCorrelationSnapshot(
            _metadata.Count,
            _latestEventSequence,
            _hasSequenceGap,
            _captureStartedAt,
            _tradeSession.Current);
    }

    private static TradeMailContent ConvertBuyOrderFinished(
        string? content,
        double taxSetupRate)
    {
        var values = Split(content);
        if (values.Length < 4)
        {
            return new TradeMailContent();
        }

        _ = int.TryParse(values[0], out var quantity);
        _ = long.TryParse(values[2], out var totalPriceWithoutTax);
        _ = long.TryParse(values[3], out var unitPriceWithOverpayment);
        return new TradeMailContent
        {
            UsedQuantity = quantity,
            Quantity = quantity,
            UniqueItemName = values[1],
            InternalTotalPriceWithoutTax = totalPriceWithoutTax,
            InternalUnitPricePaidWithOverpayment = unitPriceWithOverpayment,
            InternalTotalDistanceFee = OptionalLong(values, 4),
            TaxSetupRate = taxSetupRate
        };
    }

    private static TradeMailContent ConvertSellOrderFinished(
        string? content,
        double taxRate,
        double taxSetupRate)
    {
        var values = Split(content);
        if (values.Length < 4)
        {
            return new TradeMailContent();
        }

        _ = int.TryParse(values[0], out var quantity);
        _ = long.TryParse(values[2], out var totalPriceWithoutTax);
        _ = long.TryParse(values[3], out var unitPriceWithOverpayment);
        return new TradeMailContent
        {
            UsedQuantity = quantity,
            Quantity = quantity,
            UniqueItemName = values[1],
            InternalTotalPriceWithoutTax = totalPriceWithoutTax,
            InternalUnitPricePaidWithOverpayment = unitPriceWithOverpayment,
            TaxRate = taxRate,
            TaxSetupRate = taxSetupRate
        };
    }

    private static TradeMailContent ConvertSellOrderExpired(
        string? content,
        double taxRate,
        double taxSetupRate)
    {
        var values = Split(content);
        if (values.Length < 4)
        {
            return new TradeMailContent();
        }

        _ = int.TryParse(values[0], out var usedQuantity);
        _ = int.TryParse(values[1], out var quantity);
        _ = long.TryParse(values[2], out var totalPriceWithoutTax);
        return new TradeMailContent
        {
            UsedQuantity = usedQuantity,
            Quantity = quantity,
            UniqueItemName = values[3],
            InternalTotalPriceWithoutTax = totalPriceWithoutTax,
            InternalUnitPricePaidWithOverpayment = 0,
            TaxRate = taxRate,
            TaxSetupRate = taxSetupRate
        };
    }

    private static TradeMailContent ConvertBuyOrderExpired(
        string? content,
        double taxSetupRate)
    {
        var values = Split(content);
        if (values.Length < 4)
        {
            return new TradeMailContent();
        }

        _ = int.TryParse(values[0], out var usedQuantity);
        _ = int.TryParse(values[1], out var quantity);
        _ = long.TryParse(values[2], out var recoveredSilverInternal);
        var notPurchased = quantity - usedQuantity;
        if (notPurchased <= 0)
        {
            return new TradeMailContent();
        }

        var recoveredSilver = (double) recoveredSilverInternal
                              / FixPointFactor;
        var unitPriceInternal = FromFloatingPointValue(
            recoveredSilver / notPurchased);
        var unitPrice = (double) unitPriceInternal / FixPointFactor;
        var totalPriceInternal = FromFloatingPointValue(
            unitPrice * usedQuantity);
        var totalPrice = (double) totalPriceInternal / FixPointFactor;
        return new TradeMailContent
        {
            UsedQuantity = usedQuantity,
            Quantity = quantity,
            UniqueItemName = values[3],
            InternalTotalPriceWithoutTax = FromFloatingPointValue(
                totalPrice / 100 * taxSetupRate + totalPrice),
            InternalUnitPricePaidWithOverpayment = 0,
            InternalTotalDistanceFee = OptionalLong(values, 4),
            TaxSetupRate = taxSetupRate
        };
    }

    private static long FromFloatingPointValue(double value)
    {
        value = Math.Min(Math.Max(value, double.MinValue), double.MaxValue);
        return (long) Math.Round(value * FixPointFactor);
    }

    private static long OptionalLong(
        IReadOnlyList<string> values,
        int index)
    {
        return values.Count > index
               && long.TryParse(values[index], out var value)
            ? value
            : 0;
    }

    private static string[] Split(string? content)
    {
        return string.IsNullOrEmpty(content)
            ? []
            : content.Split('|');
    }
}

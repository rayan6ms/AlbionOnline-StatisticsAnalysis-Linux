using System.Text.Json;
using System.Text.Json.Serialization;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Trade;

public sealed record GoldMarketTradeRequest(
    int Quantity,
    long InternalTotalPrice,
    string? ClusterIndex,
    DateTimeOffset ObservedAt)
{
    public const string ItemTypeId = "GOLD";

    public long InternalUnitPrice =>
        Quantity > 0 ? InternalTotalPrice / Quantity : 0;

    public bool IsValid => Quantity > 0 && InternalTotalPrice > 0;
}

public sealed record MarketTradeCorrelationContext(
    bool IsTradeMonitoringActive,
    double MarketTaxRate,
    int BuyPersistenceThreshold = 20,
    int SellPersistenceThreshold = 10)
{
    public static MarketTradeCorrelationContext Disabled { get; } = new(
        false,
        0);
}

public sealed record MarketTradeCorrelationSnapshot(
    int OfferCount,
    int BuyOrderCount,
    int LoadoutQuantityCount,
    bool HasShownEncryptedDataNotice,
    long? LatestEventSequence,
    bool HasSequenceGap,
    DateTimeOffset? CaptureStartedAt,
    TradeSessionSnapshot TradeSession);

public sealed record MarketTradeCorrelationResult(
    MarketTradeCorrelationSnapshot Snapshot,
    IReadOnlyList<TradeRecord> GeneratedRecords,
    IReadOnlyList<TradeRecord> AcceptedRecords,
    IReadOnlyList<TradePersistenceRequest> PersistenceRequests,
    bool ShouldShowEncryptedDataNotice);

public sealed class MarketTradeSessionService
{
    private static readonly JsonSerializerOptions AuctionJsonOptions = new()
    {
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
    };

    private readonly object _sync = new();
    private readonly TradeSessionService _tradeSession;
    private IReadOnlyList<TradeAuctionEntry> _offers = [];
    private IReadOnlyList<TradeAuctionEntry> _buyOrders = [];
    private IReadOnlyList<int> _loadoutQuantities = [];
    private DateTimeOffset? _captureStartedAt;
    private long? _latestEventSequence;
    private bool _hasSequenceGap;
    private bool _hasShownEncryptedDataNotice;

    public MarketTradeSessionService(TradeSessionService tradeSession)
    {
        ArgumentNullException.ThrowIfNull(tradeSession);
        _tradeSession = tradeSession;
        Current = CreateSnapshot();
    }

    public MarketTradeCorrelationSnapshot Current { get; private set; }

    public MarketTradeCorrelationSnapshot SetReplayBaseline(
        DateTimeOffset? captureStartedAt,
        long? latestEventSequence)
    {
        lock (_sync)
        {
            ResetCaptureState();
            _captureStartedAt = captureStartedAt;
            _latestEventSequence = latestEventSequence;
            return Current = CreateSnapshot();
        }
    }

    public MarketTradeCorrelationResult Apply(
        TrackingPacketSnapshot snapshot,
        MarketTradeCorrelationContext context)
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
                && snapshot.LatestMarketEventSequence is { } restartLatest
                && restartLatest < previousSequence;
            if (captureChanged || sequenceRestarted)
            {
                ResetCaptureState();
            }

            _captureStartedAt = snapshot.CaptureStartedAt
                                ?? _captureStartedAt;
            if (snapshot.LatestMarketEventSequence is not { } latest)
            {
                return Unchanged();
            }

            var ordered = snapshot.MarketEvents
                .OrderBy(marketEvent => marketEvent.Sequence)
                .ToArray();
            var newEvents = _latestEventSequence is { } previous
                ? ordered.Where(marketEvent =>
                    marketEvent.Sequence > previous).ToArray()
                : ordered;
            DetectGap(latest, newEvents);

            var generated = new List<TradeRecord>();
            var accepted = new List<TradeRecord>();
            var persistenceRequests = new List<TradePersistenceRequest>();
            var shouldShowNotice = false;
            foreach (var marketEvent in newEvents)
            {
                ApplyEvent(
                    marketEvent,
                    context,
                    generated,
                    accepted,
                    persistenceRequests,
                    ref shouldShowNotice);
            }

            _latestEventSequence = latest;
            return Publish(
                generated,
                accepted,
                persistenceRequests,
                shouldShowNotice);
        }
    }

    public MarketTradeCorrelationResult Record(
        TrackingMarketEvent marketEvent,
        MarketTradeCorrelationContext context)
    {
        ArgumentNullException.ThrowIfNull(marketEvent);
        ArgumentNullException.ThrowIfNull(context);

        lock (_sync)
        {
            if (_latestEventSequence is { } previous)
            {
                if (marketEvent.Sequence <= previous)
                {
                    return Unchanged();
                }

                if (marketEvent.Sequence > previous + 1)
                {
                    _hasSequenceGap = true;
                }
            }
            else if (marketEvent.Sequence > 1)
            {
                _hasSequenceGap = true;
            }

            var result = ApplyDirect(marketEvent, context);
            _latestEventSequence = marketEvent.Sequence;
            return Publish(
                result.GeneratedRecords,
                result.AcceptedRecords,
                result.PersistenceRequests,
                result.ShouldShowEncryptedDataNotice);
        }
    }

    public MarketTradeCorrelationResult ProcessDirect(
        TrackingMarketEvent marketEvent,
        MarketTradeCorrelationContext context)
    {
        ArgumentNullException.ThrowIfNull(marketEvent);
        ArgumentNullException.ThrowIfNull(context);

        lock (_sync)
        {
            var result = ApplyDirect(marketEvent, context);
            return Publish(
                result.GeneratedRecords,
                result.AcceptedRecords,
                result.PersistenceRequests,
                result.ShouldShowEncryptedDataNotice);
        }
    }

    public MarketTradeCorrelationResult RecordGoldBuy(
        GoldMarketTradeRequest request,
        MarketTradeCorrelationContext context)
    {
        return RecordGoldTrade(
            request,
            TradeRecordType.InstantBuy,
            context.BuyPersistenceThreshold,
            context);
    }

    public MarketTradeCorrelationResult RecordGoldSale(
        GoldMarketTradeRequest request,
        MarketTradeCorrelationContext context)
    {
        return RecordGoldTrade(
            request,
            TradeRecordType.InstantSell,
            context.SellPersistenceThreshold,
            context);
    }

    private MarketTradeCorrelationResult RecordGoldTrade(
        GoldMarketTradeRequest request,
        TradeRecordType tradeType,
        int persistenceThreshold,
        MarketTradeCorrelationContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);

        lock (_sync)
        {
            if (!context.IsTradeMonitoringActive || !request.IsValid)
            {
                return Unchanged();
            }

            var ticks = request.ObservedAt.UtcDateTime.Ticks;
            var unitPrice = request.InternalUnitPrice;
            var auctionEntry = new TradeAuctionEntry
            {
                Id = ticks,
                UnitPriceSilver = unitPrice,
                TotalPriceSilver = request.InternalTotalPrice,
                Amount = request.Quantity,
                ItemTypeId = GoldMarketTradeRequest.ItemTypeId
            };
            var record = new TradeRecord
            {
                Ticks = ticks,
                Type = tradeType,
                Id = ticks,
                ClusterIndex = request.ClusterIndex,
                AuctionEntry = auctionEntry,
                InstantBuySellContent = new TradeInstantBuySellContent
                {
                    Quantity = request.Quantity,
                    InternalUnitPrice = unitPrice,
                    TaxRate = 0
                }
            };

            var generated = new List<TradeRecord> { record };
            var accepted = new List<TradeRecord>();
            var persistenceRequests = new List<TradePersistenceRequest>();
            if (_tradeSession.Add(record).WasAccepted)
            {
                accepted.Add(record);
                persistenceRequests.Add(
                    _tradeSession.RecordPersistenceActivity(
                        persistenceThreshold));
            }

            return Publish(
                generated.AsReadOnly(),
                accepted.AsReadOnly(),
                persistenceRequests.AsReadOnly(),
                shouldShowNotice: false);
        }
    }

    private MarketTradeCorrelationResult ApplyDirect(
        TrackingMarketEvent marketEvent,
        MarketTradeCorrelationContext context)
    {
        var generated = new List<TradeRecord>();
        var accepted = new List<TradeRecord>();
        var persistenceRequests = new List<TradePersistenceRequest>();
        var shouldShowNotice = false;
        ApplyEvent(
            marketEvent,
            context,
            generated,
            accepted,
            persistenceRequests,
            ref shouldShowNotice);
        return new MarketTradeCorrelationResult(
            Current,
            generated.AsReadOnly(),
            accepted.AsReadOnly(),
            persistenceRequests.AsReadOnly(),
            shouldShowNotice);
    }

    private void ApplyEvent(
        TrackingMarketEvent marketEvent,
        MarketTradeCorrelationContext context,
        List<TradeRecord> generated,
        List<TradeRecord> accepted,
        List<TradePersistenceRequest> persistenceRequests,
        ref bool shouldShowNotice)
    {
        if (ApplyReset(marketEvent.Kind))
        {
            return;
        }

        if (!context.IsTradeMonitoringActive)
        {
            return;
        }

        switch (marketEvent.Kind)
        {
            case TrackingMarketEventKind.OffersSnapshot:
                _offers = ParseEntries(marketEvent.AuctionEntriesJson);
                break;
            case TrackingMarketEventKind.LoadoutOffersSnapshot:
                _offers = ParseEntries(marketEvent.AuctionEntriesJson);
                _loadoutQuantities = marketEvent.Quantities.ToArray();
                break;
            case TrackingMarketEventKind.BuyOrdersSnapshot:
                _buyOrders = ParseEntries(marketEvent.AuctionEntriesJson);
                break;
            case TrackingMarketEventKind.Buy:
                BuySingle(
                    marketEvent,
                    context,
                    generated,
                    accepted,
                    persistenceRequests,
                    ref shouldShowNotice);
                break;
            case TrackingMarketEventKind.BuyLoadout:
                BuyLoadout(
                    marketEvent,
                    context,
                    generated,
                    accepted,
                    persistenceRequests,
                    ref shouldShowNotice);
                break;
            case TrackingMarketEventKind.Sell:
                Sell(
                    marketEvent,
                    context,
                    generated,
                    accepted,
                    persistenceRequests);
                break;
        }
    }

    private bool ApplyReset(TrackingMarketEventKind kind)
    {
        switch (kind)
        {
            case TrackingMarketEventKind.ResetOffers:
                _offers = [];
                return true;
            case TrackingMarketEventKind.ResetBuyOrders:
                _buyOrders = [];
                return true;
            case TrackingMarketEventKind.ResetLoadoutQuantities:
                _loadoutQuantities = [];
                return true;
            case TrackingMarketEventKind.ResetAll:
                _offers = [];
                _buyOrders = [];
                _loadoutQuantities = [];
                return true;
            default:
                return false;
        }
    }

    private void BuySingle(
        TrackingMarketEvent marketEvent,
        MarketTradeCorrelationContext context,
        List<TradeRecord> generated,
        List<TradeRecord> accepted,
        List<TradePersistenceRequest> persistenceRequests,
        ref bool shouldShowNotice)
    {
        var offer = _offers.FirstOrDefault(candidate =>
            candidate.Id == marketEvent.AuctionId);
        if (offer is null)
        {
            shouldShowNotice |= MarkEncryptedDataNotice();
            return;
        }

        var record = CreateRecord(
            marketEvent,
            TradeRecordType.InstantBuy,
            offer,
            marketEvent.Amount,
            offer.TotalDistanceFee,
            context.MarketTaxRate);
        generated.Add(record);
        if (_tradeSession.Add(record).WasAccepted)
        {
            accepted.Add(record);
            persistenceRequests.Add(
                _tradeSession.RecordPersistenceActivity(
                    context.BuyPersistenceThreshold));
        }
    }

    private void BuyLoadout(
        TrackingMarketEvent marketEvent,
        MarketTradeCorrelationContext context,
        List<TradeRecord> generated,
        List<TradeRecord> accepted,
        List<TradePersistenceRequest> persistenceRequests,
        ref bool shouldShowNotice)
    {
        if (_offers.Count == 0)
        {
            shouldShowNotice |= MarkEncryptedDataNotice();
            return;
        }

        var acceptedAny = false;
        foreach (var auctionId in marketEvent.AuctionIds)
        {
            var offer = _offers.FirstOrDefault(candidate =>
                candidate.Id == auctionId);
            if (offer is null)
            {
                continue;
            }

            var quantity = GetLoadoutQuantity(
                marketEvent.AuctionIds,
                auctionId);
            if (quantity <= 0)
            {
                continue;
            }

            var record = CreateRecord(
                marketEvent,
                TradeRecordType.InstantBuy,
                offer,
                quantity,
                0,
                context.MarketTaxRate);
            generated.Add(record);
            if (_tradeSession.Add(record).WasAccepted)
            {
                accepted.Add(record);
                acceptedAny = true;
            }
        }

        if (acceptedAny)
        {
            persistenceRequests.Add(
                _tradeSession.RecordPersistenceActivity(
                    context.BuyPersistenceThreshold));
        }
    }

    private void Sell(
        TrackingMarketEvent marketEvent,
        MarketTradeCorrelationContext context,
        List<TradeRecord> generated,
        List<TradeRecord> accepted,
        List<TradePersistenceRequest> persistenceRequests)
    {
        var buyOrder = _buyOrders.FirstOrDefault(candidate =>
            candidate.Id == marketEvent.AuctionId);
        if (buyOrder is null)
        {
            return;
        }

        var record = CreateRecord(
            marketEvent,
            TradeRecordType.InstantSell,
            buyOrder,
            marketEvent.Amount,
            0,
            context.MarketTaxRate);
        generated.Add(record);
        if (_tradeSession.Add(record).WasAccepted)
        {
            accepted.Add(record);
            persistenceRequests.Add(
                _tradeSession.RecordPersistenceActivity(
                    context.SellPersistenceThreshold));
        }
    }

    private static TradeRecord CreateRecord(
        TrackingMarketEvent marketEvent,
        TradeRecordType type,
        TradeAuctionEntry auctionEntry,
        int quantity,
        long distanceFee,
        double taxRate)
    {
        return new TradeRecord
        {
            Ticks = marketEvent.ObservedAt.UtcDateTime.Ticks,
            Type = type,
            Id = auctionEntry.Id,
            ClusterIndex = marketEvent.ClusterIndex,
            AuctionEntry = auctionEntry,
            InstantBuySellContent = new TradeInstantBuySellContent
            {
                Quantity = quantity,
                InternalUnitPrice = auctionEntry.UnitPriceSilver,
                InternalDistanceFee = distanceFee,
                TaxRate = taxRate
            }
        };
    }

    private int GetLoadoutQuantity(
        IReadOnlyList<long> auctionIds,
        long currentAuctionId)
    {
        var index = IndexOf(auctionIds, currentAuctionId);
        return index >= 0 && index < _loadoutQuantities.Count
            ? _loadoutQuantities[index]
            : 0;
    }

    private static int IndexOf(
        IReadOnlyList<long> values,
        long value)
    {
        for (var index = 0; index < values.Count; index++)
        {
            if (values[index] == value)
            {
                return index;
            }
        }

        return -1;
    }

    private bool MarkEncryptedDataNotice()
    {
        if (_hasShownEncryptedDataNotice)
        {
            return false;
        }

        _hasShownEncryptedDataNotice = true;
        return true;
    }

    private static IReadOnlyList<TradeAuctionEntry> ParseEntries(
        IEnumerable<string> entries)
    {
        var parsed = new List<TradeAuctionEntry>();
        foreach (var json in entries)
        {
            try
            {
                var entry = JsonSerializer.Deserialize<TradeAuctionEntry>(
                    json ?? string.Empty,
                    AuctionJsonOptions);
                if (entry is not null)
                {
                    parsed.Add(entry);
                }
            }
            catch (JsonException)
            {
                break;
            }
        }

        return parsed.AsReadOnly();
    }

    private void DetectGap(
        long latest,
        IReadOnlyList<TrackingMarketEvent> newEvents)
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

    private void ResetCaptureState()
    {
        _offers = [];
        _buyOrders = [];
        _loadoutQuantities = [];
        _hasShownEncryptedDataNotice = false;
        _latestEventSequence = null;
        _hasSequenceGap = false;
    }

    private MarketTradeCorrelationResult Publish(
        IReadOnlyList<TradeRecord> generated,
        IReadOnlyList<TradeRecord> accepted,
        IReadOnlyList<TradePersistenceRequest> persistenceRequests,
        bool shouldShowNotice)
    {
        Current = CreateSnapshot();
        return new MarketTradeCorrelationResult(
            Current,
            generated,
            accepted,
            persistenceRequests,
            shouldShowNotice);
    }

    private MarketTradeCorrelationResult Unchanged()
    {
        return new MarketTradeCorrelationResult(
            Current,
            [],
            [],
            [],
            false);
    }

    private MarketTradeCorrelationSnapshot CreateSnapshot()
    {
        return new MarketTradeCorrelationSnapshot(
            _offers.Count,
            _buyOrders.Count,
            _loadoutQuantities.Count,
            _hasShownEncryptedDataNotice,
            _latestEventSequence,
            _hasSequenceGap,
            _captureStartedAt,
            _tradeSession.Current);
    }
}

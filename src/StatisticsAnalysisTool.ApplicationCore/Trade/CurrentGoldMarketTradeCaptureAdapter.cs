using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Trade;

public sealed record CurrentGoldMarketTradeCaptureReplayResult(
    int ProcessedEventCount,
    int AcceptedTradeCount,
    bool HasSequenceGap,
    long? LastProcessedSequence);

public sealed class CurrentGoldMarketTradeCaptureAdapter
{
    private readonly MarketTradeSessionService _marketTradeSessionService;
    private readonly Func<MarketTradeCorrelationContext> _getContext;
    private DateTimeOffset? _lastCaptureStartedAt;
    private long _lastProcessedSequence;
    private bool _hasSequenceGap;

    public CurrentGoldMarketTradeCaptureAdapter(
        MarketTradeSessionService marketTradeSessionService,
        Func<MarketTradeCorrelationContext> getContext)
    {
        _marketTradeSessionService = marketTradeSessionService ?? throw new ArgumentNullException(nameof(marketTradeSessionService));
        _getContext = getContext ?? throw new ArgumentNullException(nameof(getContext));
    }

    public long LastProcessedSequence => _lastProcessedSequence;
    public bool HasSequenceGap => _hasSequenceGap;

    public void Reset()
    {
        _lastCaptureStartedAt = null;
        _lastProcessedSequence = 0;
        _hasSequenceGap = false;
    }

    public CurrentGoldMarketTradeCaptureReplayResult Apply(TrackingPacketSnapshot? snapshot)
    {
        if (snapshot is null)
        {
            return new CurrentGoldMarketTradeCaptureReplayResult(
                0,
                0,
                _hasSequenceGap,
                _lastProcessedSequence == 0 ? null : _lastProcessedSequence);
        }

        if (_lastCaptureStartedAt != snapshot.CaptureStartedAt)
        {
            _lastCaptureStartedAt = snapshot.CaptureStartedAt;
            _lastProcessedSequence = 0;
            _hasSequenceGap = false;
        }

        var events = snapshot.GoldMarketTradeEvents ?? [];
        var latestSequence = snapshot.LatestGoldMarketTradeEventSequence ?? 0;

        if (events.Count == 0)
        {
            if (latestSequence > _lastProcessedSequence)
            {
                _hasSequenceGap = true;
                _lastProcessedSequence = latestSequence;
            }

            return new CurrentGoldMarketTradeCaptureReplayResult(
                0,
                0,
                _hasSequenceGap,
                _lastProcessedSequence == 0 ? null : _lastProcessedSequence);
        }

        if (events[0].Sequence > _lastProcessedSequence + 1)
        {
            _hasSequenceGap = true;
        }

        var processed = 0;
        var accepted = 0;
        var context = _getContext();

        foreach (var ev in events)
        {
            if (ev.Sequence <= _lastProcessedSequence)
            {
                continue;
            }

            var request = new GoldMarketTradeRequest(
                ev.Quantity,
                ev.InternalTotalPrice,
                ev.ClusterIndex,
                ev.ObservedAt);

            var result = ev.Kind == TrackingGoldMarketTradeEventKind.BuyGold
                ? _marketTradeSessionService.RecordGoldBuy(request, context)
                : _marketTradeSessionService.RecordGoldSale(request, context);

            accepted += result.AcceptedRecords.Count;
            _lastProcessedSequence = ev.Sequence;
            processed++;
        }

        if (latestSequence > _lastProcessedSequence)
        {
            _hasSequenceGap = true;
            _lastProcessedSequence = latestSequence;
        }

        return new CurrentGoldMarketTradeCaptureReplayResult(
            processed,
            accepted,
            _hasSequenceGap,
            _lastProcessedSequence == 0 ? null : _lastProcessedSequence);
    }
}

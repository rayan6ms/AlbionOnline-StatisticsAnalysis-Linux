namespace StatisticsAnalysisTool.Network.Tracking;

public enum TrackingGoldMarketTradeEventKind
{
    BuyGold,
    SellGold
}

public sealed record TrackingGoldMarketTradeEvent(
    long Sequence,
    long CaptureSequence,
    DateTimeOffset ObservedAt,
    DateTimeOffset ReceivedAtUtc,
    TrackingGoldMarketTradeEventKind Kind,
    int Quantity,
    long InternalTotalPrice)
{
    public string ClusterIndex { get; init; } = string.Empty;
    public AlbionServerLocation Server { get; init; }
    public TrackingZoneIdentity Zone { get; init; }
}

internal sealed class TrackingGoldMarketTradeEventAccumulator
{
    public const int DefaultMaximumRetainedEvents = 4_096;
    private const long InternalFactor = 10_000L;

    private readonly Queue<TrackingGoldMarketTradeEvent> _events = new();
    private readonly int _maximumRetainedEvents;
    private long _latestSequence;

    public TrackingGoldMarketTradeEventAccumulator(
        int maximumRetainedEvents = DefaultMaximumRetainedEvents)
    {
        if (maximumRetainedEvents <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumRetainedEvents));
        }

        _maximumRetainedEvents = maximumRetainedEvents;
    }

    public long? LatestSequence => _latestSequence == 0 ? null : _latestSequence;

    public IReadOnlyList<TrackingGoldMarketTradeEvent> Snapshot() => _events.ToArray();

    public void Add(
        ResponsePacket packet,
        long captureSequence,
        DateTimeOffset observedAt,
        DateTimeOffset receivedAtUtc,
        AlbionServerLocation server,
        TrackingZoneIdentity zone)
    {
        if (packet?.Parameters is null)
        {
            return;
        }

        var kind = (OperationCodes)packet.OperationCode switch
        {
            OperationCodes.GoldMarketBuyGold => TrackingGoldMarketTradeEventKind.BuyGold,
            OperationCodes.GoldMarketSellGold => TrackingGoldMarketTradeEventKind.SellGold,
            _ => (TrackingGoldMarketTradeEventKind?)null
        };
        if (kind is null)
        {
            return;
        }

        var p = packet.Parameters;
        var internalGoldAmount = p.TryGetValue(0, out var rawGold)
            ? TrackingPacketValueConverter.ToLong(rawGold)
            : 0L;
        var internalTotalPrice = p.TryGetValue(2, out var rawPrice2)
            ? TrackingPacketValueConverter.ToLong(rawPrice2)
            : 0L;
        if (internalTotalPrice <= 0 && p.TryGetValue(1, out var rawPrice1))
        {
            internalTotalPrice = TrackingPacketValueConverter.ToLong(rawPrice1);
        }

        var quantity = GetQuantity(internalGoldAmount);
        Enqueue(new TrackingGoldMarketTradeEvent(
            ++_latestSequence,
            captureSequence,
            observedAt,
            receivedAtUtc,
            kind.Value,
            quantity,
            internalTotalPrice)
        {
            ClusterIndex = zone?.MapIndex ?? string.Empty,
            Server = server,
            Zone = zone
        });
    }

    private static int GetQuantity(long internalGoldAmount)
    {
        if (internalGoldAmount <= 0 || internalGoldAmount % InternalFactor != 0)
        {
            return 0;
        }

        var quantity = internalGoldAmount / InternalFactor;
        return quantity <= int.MaxValue ? (int)quantity : 0;
    }

    private void Enqueue(TrackingGoldMarketTradeEvent item)
    {
        _events.Enqueue(item);
        while (_events.Count > _maximumRetainedEvents)
        {
            _events.Dequeue();
        }
    }
}

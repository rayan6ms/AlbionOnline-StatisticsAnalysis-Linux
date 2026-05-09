namespace StatisticsAnalysisTool.Network.Tracking;

public enum TrackingMarketEventKind
{
    OffersSnapshot,
    LoadoutOffersSnapshot,
    Buy,
    BuyLoadout,
    BuyOrdersSnapshot,
    Sell,
    ResetOffers,
    ResetBuyOrders,
    ResetLoadoutQuantities,
    ResetAll
}

public sealed record TrackingMarketEvent(
    long Sequence,
    DateTimeOffset ObservedAt,
    TrackingMarketEventKind Kind)
{
    public IReadOnlyList<string> AuctionEntriesJson { get; init; } = [];
    public IReadOnlyList<int> Quantities { get; init; } = [];
    public IReadOnlyList<long> AuctionIds { get; init; } = [];
    public long AuctionId { get; init; }
    public int Amount { get; init; }
    public string ClusterIndex { get; init; } = string.Empty;
    public TrackingZoneIdentity Zone { get; init; }
}

internal sealed class TrackingMarketEventAccumulator
{
    public const int DefaultMaximumRetainedEvents = 8_192;
    private readonly Queue<TrackingMarketEvent> _events = new();
    private readonly int _maximumRetainedEvents;
    private long _latestSequence;

    public TrackingMarketEventAccumulator(
        int maximumRetainedEvents = DefaultMaximumRetainedEvents)
    {
        if (maximumRetainedEvents <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maximumRetainedEvents));
        }

        _maximumRetainedEvents = maximumRetainedEvents;
    }

    public long? LatestSequence =>
        _latestSequence == 0 ? null : _latestSequence;

    public IReadOnlyList<TrackingMarketEvent> Snapshot()
    {
        return _events.ToArray();
    }

    public void Add(
        RequestPacket packet,
        DateTimeOffset observedAt,
        TrackingZoneIdentity zone)
    {
        var kind = (OperationCodes) packet.OperationCode;
        switch (kind)
        {
            case OperationCodes.AuctionBuyOffer:
                Enqueue(Create(
                    observedAt,
                    TrackingMarketEventKind.Buy,
                    zone) with
                {
                    Amount = Int(packet.Parameters, 1),
                    AuctionId = Long(packet.Parameters, 2)
                });
                break;
            case OperationCodes.AuctionSellSpecificItemRequest:
                Enqueue(Create(
                    observedAt,
                    TrackingMarketEventKind.Sell,
                    zone) with
                {
                    AuctionId = Long(packet.Parameters, 1),
                    Amount = Int(packet.Parameters, 4)
                });
                break;
            case OperationCodes.UnRegisterFromObject:
                Enqueue(Create(
                    observedAt,
                    TrackingMarketEventKind.ResetAll,
                    zone));
                break;
        }
    }

    public void Add(
        ResponsePacket packet,
        DateTimeOffset observedAt,
        TrackingZoneIdentity zone)
    {
        var kind = (OperationCodes) packet.OperationCode;
        switch (kind)
        {
            case OperationCodes.AuctionGetOffers:
                Enqueue(Create(
                    observedAt,
                    TrackingMarketEventKind.OffersSnapshot,
                    zone) with
                {
                    AuctionEntriesJson = TextValues(packet.Parameters, 0)
                });
                break;
            case OperationCodes.AuctionGetLoadoutOffers:
                Enqueue(Create(
                    observedAt,
                    TrackingMarketEventKind.LoadoutOffersSnapshot,
                    zone) with
                {
                    AuctionEntriesJson = NestedTextValues(
                        packet.Parameters,
                        1),
                    Quantities = NestedIntValues(packet.Parameters, 2)
                });
                break;
            case OperationCodes.AuctionBuyLoadoutOffer:
                Enqueue(Create(
                    observedAt,
                    TrackingMarketEventKind.BuyLoadout,
                    zone) with
                {
                    AuctionIds = LongValues(packet.Parameters, 3)
                });
                break;
            case OperationCodes.AuctionGetRequests:
                Enqueue(Create(
                    observedAt,
                    TrackingMarketEventKind.BuyOrdersSnapshot,
                    zone) with
                {
                    AuctionEntriesJson = TextValues(packet.Parameters, 0)
                });
                break;
        }
    }

    private TrackingMarketEvent Create(
        DateTimeOffset observedAt,
        TrackingMarketEventKind kind,
        TrackingZoneIdentity zone)
    {
        return new TrackingMarketEvent(
            checked(++_latestSequence),
            observedAt,
            kind)
        {
            Zone = zone,
            ClusterIndex = zone?.SourceClusterIndex
                           ?? zone?.MapIndex
                           ?? string.Empty
        };
    }

    private void Enqueue(TrackingMarketEvent marketEvent)
    {
        _events.Enqueue(marketEvent);
        while (_events.Count > _maximumRetainedEvents)
        {
            _events.Dequeue();
        }
    }

    private static IReadOnlyList<string> TextValues(
        IReadOnlyDictionary<byte, object> parameters,
        byte key)
    {
        if (!parameters.TryGetValue(key, out var value)
            || value is not IEnumerable<string> values)
        {
            return [];
        }

        return values.Select(text => text ?? string.Empty).ToArray();
    }

    private static IReadOnlyList<string> NestedTextValues(
        IReadOnlyDictionary<byte, object> parameters,
        byte key)
    {
        if (!parameters.TryGetValue(key, out var value)
            || value is not string[][] values)
        {
            return [];
        }

        return values.SelectMany(group => group ?? [])
            .Select(text => text ?? string.Empty)
            .ToArray();
    }

    private static IReadOnlyList<int> NestedIntValues(
        IReadOnlyDictionary<byte, object> parameters,
        byte key)
    {
        if (!parameters.TryGetValue(key, out var value))
        {
            return [];
        }

        return value switch
        {
            short[][] values => values.SelectMany(group => group ?? [])
                .Select(number => (int) number)
                .ToArray(),
            int[][] values => values.SelectMany(group => group ?? [])
                .ToArray(),
            _ => []
        };
    }

    private static IReadOnlyList<long> LongValues(
        IReadOnlyDictionary<byte, object> parameters,
        byte key)
    {
        if (!parameters.TryGetValue(key, out var value))
        {
            return [];
        }

        return value switch
        {
            long[] values => values,
            int[] values => values.Select(number => (long) number).ToArray(),
            _ => []
        };
    }

    private static long Long(
        IReadOnlyDictionary<byte, object> parameters,
        byte key)
    {
        return parameters.TryGetValue(key, out var value)
            ? TrackingPacketValueConverter.ToLong(value)
            : 0;
    }

    private static int Int(
        IReadOnlyDictionary<byte, object> parameters,
        byte key)
    {
        return parameters.TryGetValue(key, out var value)
            ? TrackingPacketValueConverter.ToInt(value)
            : 0;
    }
}

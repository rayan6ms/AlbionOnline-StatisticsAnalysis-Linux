namespace StatisticsAnalysisTool.Network.Tracking;

public enum TrackingItemQuality
{
    Unknown = -1,
    Normal = 0,
    Good = 1,
    Outstanding = 2,
    Excellent = 3,
    Masterpiece = 4
}

public sealed record TrackingEstimatedMarketValueEvent(
    long Sequence,
    DateTimeOffset ObservedAt,
    int ItemIndex,
    long MarketValueInternal,
    TrackingItemQuality Quality,
    AlbionServerLocation Server = AlbionServerLocation.Unknown)
{
    public long? CaptureSequence { get; init; }
}

internal sealed class TrackingEstimatedMarketValueAccumulator
{
    private const int MaximumRetainedEvents = 16_384;
    private const long FixPointFactor = 10_000;
    private readonly Queue<TrackingEstimatedMarketValueEvent> _events = new();
    private readonly Dictionary<
        (AlbionServerLocation Server, int ItemIndex),
        Dictionary<TrackingItemQuality, MarketValuePoint>> _values = [];
    private long _latestSequence;

    public long? LatestSequence => _latestSequence == 0 ? null : _latestSequence;

    public void Add(
        EventPacket packet,
        DateTimeOffset observedAt,
        AlbionServerLocation server, long captureSequence)
    {
        var eventCode = (EventCodes) packet.EventCode;
        if (eventCode is not (
                EventCodes.NewSimpleItem
                or EventCodes.NewEquipmentItem
                or EventCodes.NewFurnitureItem
                or EventCodes.NewJournalItem
                or EventCodes.NewKillTrophyItem
                or EventCodes.NewLaborerItem
                or EventCodes.NewSiegeBannerItem))
        {
            return;
        }

        var itemIndex = TrackingPacketValueConverter.ToInt(
            Get(packet.Parameters, 1));
        var marketValueInternal = TrackingPacketValueConverter.ToLong(
            Get(packet.Parameters, 4));
        if (itemIndex <= 0 || marketValueInternal <= 0)
        {
            return;
        }

        var quality = eventCode == EventCodes.NewEquipmentItem
            ? MapEquipmentQuality(packet.Parameters)
            : TrackingItemQuality.Unknown;
        var key = (server, itemIndex);
        if (!_values.TryGetValue(key, out var qualityValues))
        {
            qualityValues = [];
            _values[key] = qualityValues;
        }

        qualityValues[quality] = new MarketValuePoint(
            marketValueInternal,
            quality);
        _latestSequence++;
        _events.Enqueue(new TrackingEstimatedMarketValueEvent(
            _latestSequence,
            observedAt,
            itemIndex,
            marketValueInternal,
            quality,
            server) { CaptureSequence = captureSequence });
        while (_events.Count > MaximumRetainedEvents)
        {
            _events.Dequeue();
        }
    }

    public long GetNearestToAverageInternal(
        int itemIndex,
        AlbionServerLocation server)
    {
        return !_values.TryGetValue(
            (server, itemIndex),
            out var qualityValues)
            ? 0
            : SelectNearestToAverage(qualityValues.Values);
    }

    public IReadOnlyList<TrackingEstimatedMarketValueEvent> Snapshot()
    {
        return _events.ToArray();
    }

    private static long SelectNearestToAverage(
        IEnumerable<MarketValuePoint> source)
    {
        var sorted = source
            .OrderBy(x => x.MarketValueInternal / FixPointFactor)
            .ToList();
        if (sorted.Count == 0)
        {
            return 0;
        }

        if (sorted.Count < 3)
        {
            return sorted[0].MarketValueInternal;
        }

        sorted.RemoveAt(0);
        sorted.RemoveAt(sorted.Count - 1);
        var average = sorted.Average(
            x => x.MarketValueInternal / FixPointFactor);
        return sorted
            .OrderBy(x => Math.Abs(
                x.MarketValueInternal / FixPointFactor - average))
            .First()
            .MarketValueInternal;
    }

    private static TrackingItemQuality MapEquipmentQuality(
        Dictionary<byte, object> parameters)
    {
        var usesShiftedItemParameters =
            parameters.TryGetValue(6, out var parameterSix)
            && parameterSix is string;
        var qualityParameterKey = usesShiftedItemParameters ? (byte) 7 : (byte) 6;
        var quality = parameters.TryGetValue(qualityParameterKey, out var rawQuality)
            ? TrackingPacketValueConverter.ToInt(rawQuality)
            : 1;
        return quality switch
        {
            1 => TrackingItemQuality.Normal,
            2 => TrackingItemQuality.Good,
            3 => TrackingItemQuality.Outstanding,
            4 => TrackingItemQuality.Excellent,
            5 => TrackingItemQuality.Masterpiece,
            _ => TrackingItemQuality.Unknown
        };
    }

    private static object Get(
        Dictionary<byte, object> parameters,
        byte key)
    {
        return parameters.TryGetValue(key, out var value) ? value : null;
    }

    private sealed record MarketValuePoint(
        long MarketValueInternal,
        TrackingItemQuality Quality);
}

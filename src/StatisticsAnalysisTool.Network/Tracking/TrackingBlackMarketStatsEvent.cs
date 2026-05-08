using System.Collections;

namespace StatisticsAnalysisTool.Network.Tracking;

public enum TrackingBlackMarketStatsEventKind
{
    AverageStatsRequest,
    AverageStatsResponse
}

public sealed record TrackingBlackMarketStatsEvent(
    long Sequence,
    long CaptureSequence,
    DateTimeOffset ObservedAt,
    DateTimeOffset ReceivedAtUtc,
    TrackingBlackMarketStatsEventKind Kind)
{
    public int RequestId { get; init; }
    public int ItemIndex { get; init; }
    public int QualityLevel { get; init; }
    public int TimeRange { get; init; }
    public IReadOnlyList<int> Counts { get; init; } = [];
    public IReadOnlyList<long> SilverTotalsInternal { get; init; } = [];
    public IReadOnlyList<long> TimestampTicks { get; init; } = [];
    public AlbionServerLocation Server { get; init; }
    public TrackingZoneIdentity Zone { get; init; }
}

internal sealed class TrackingBlackMarketStatsEventAccumulator
{
    public const int DefaultMaximumRetainedEvents = 4_096;

    private readonly Queue<TrackingBlackMarketStatsEvent> _events = new();
    private readonly int _maximumRetainedEvents;
    private long _latestSequence;

    public TrackingBlackMarketStatsEventAccumulator(
        int maximumRetainedEvents = DefaultMaximumRetainedEvents)
    {
        if (maximumRetainedEvents <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumRetainedEvents));
        }

        _maximumRetainedEvents = maximumRetainedEvents;
    }

    public long? LatestSequence => _latestSequence == 0 ? null : _latestSequence;

    public IReadOnlyList<TrackingBlackMarketStatsEvent> Snapshot() => _events.ToArray();

    public void Add(
        RequestPacket packet,
        long captureSequence,
        DateTimeOffset observedAt,
        DateTimeOffset receivedAtUtc,
        AlbionServerLocation server,
        TrackingZoneIdentity zone)
    {
        if (packet is null || (OperationCodes)packet.OperationCode != OperationCodes.AuctionGetItemAverageStats)
        {
            return;
        }

        var p = packet.Parameters;
        Enqueue(new TrackingBlackMarketStatsEvent(
            ++_latestSequence,
            captureSequence,
            observedAt,
            receivedAtUtc,
            TrackingBlackMarketStatsEventKind.AverageStatsRequest)
        {
            ItemIndex = p is not null && p.TryGetValue(1, out var idx) ? ToInt(idx) : 0,
            QualityLevel = p is not null && p.TryGetValue(2, out var qual) ? ToInt(qual) : 0,
            TimeRange = p is not null && p.TryGetValue(3, out var range) ? ToInt(range) : 0,
            RequestId = p is not null && p.TryGetValue(255, out var reqId) ? ToInt(reqId) : 0,
            Server = server,
            Zone = zone
        });
    }

    public void Add(
        ResponsePacket packet,
        long captureSequence,
        DateTimeOffset observedAt,
        DateTimeOffset receivedAtUtc,
        AlbionServerLocation server,
        TrackingZoneIdentity zone)
    {
        if (packet is null || (OperationCodes)packet.OperationCode != OperationCodes.AuctionGetItemAverageStats)
        {
            return;
        }

        var p = packet.Parameters;
        Enqueue(new TrackingBlackMarketStatsEvent(
            ++_latestSequence,
            captureSequence,
            observedAt,
            receivedAtUtc,
            TrackingBlackMarketStatsEventKind.AverageStatsResponse)
        {
            RequestId = p is not null && p.TryGetValue(255, out var reqId) ? ToInt(reqId) : 0,
            Counts = p is not null && p.TryGetValue(0, out var counts) ? ToCounts(counts) : [],
            SilverTotalsInternal = p is not null && p.TryGetValue(1, out var totals) ? ToLongs(totals) : [],
            TimestampTicks = p is not null && p.TryGetValue(2, out var ticks) ? ToLongs(ticks) : [],
            Server = server,
            Zone = zone
        });
    }

    private void Enqueue(TrackingBlackMarketStatsEvent item)
    {
        _events.Enqueue(item);
        while (_events.Count > _maximumRetainedEvents)
        {
            _events.Dequeue();
        }
    }

    private static int ToInt(object value)
    {
        var raw = TrackingPacketValueConverter.ToLong(value);
        if (raw > int.MaxValue) return int.MaxValue;
        if (raw < int.MinValue) return int.MinValue;
        return (int)raw;
    }

    private static IReadOnlyList<int> ToCounts(object value)
    {
        if (value is byte[] bytes)
        {
            return bytes.Select(static b => (int)b).ToArray();
        }

        return ToLongs(value)
            .Select(static v => v > int.MaxValue ? int.MaxValue : (int)Math.Max(0L, v))
            .ToArray();
    }

    private static IReadOnlyList<long> ToLongs(object value)
    {
        if (value is null || value is string)
        {
            return [];
        }

        if (value is not IEnumerable enumerable)
        {
            return [TrackingPacketValueConverter.ToLong(value)];
        }

        var result = new List<long>();
        foreach (var item in enumerable)
        {
            result.Add(TrackingPacketValueConverter.ToLong(item));
        }

        return result;
    }
}

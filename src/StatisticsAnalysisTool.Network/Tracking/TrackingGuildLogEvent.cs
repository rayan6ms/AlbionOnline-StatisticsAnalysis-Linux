using System.Collections;

namespace StatisticsAnalysisTool.Network.Tracking;

public enum TrackingGuildLogEventKind
{
    AccountLogsRequest,
    AccountLogsResponse
}

public sealed record TrackingGuildLogEvent(
    long Sequence,
    long CaptureSequence,
    DateTimeOffset ObservedAt,
    DateTimeOffset ReceivedAtUtc,
    TrackingGuildLogEventKind Kind)
{
    public int TabId { get; init; }
    public IReadOnlyList<long> Timestamps { get; init; } = [];
    public IReadOnlyList<string> Usernames { get; init; } = [];
    public IReadOnlyList<long> QuantitiesInternal { get; init; } = [];
    public AlbionServerLocation Server { get; init; }
    public TrackingPlayerIdentity Player { get; init; }
}

internal sealed class TrackingGuildLogEventAccumulator
{
    public const int DefaultMaximumRetainedEvents = 4_096;

    private readonly Queue<TrackingGuildLogEvent> _events = new();
    private readonly int _maximumRetainedEvents;
    private long _latestSequence;

    public TrackingGuildLogEventAccumulator(
        int maximumRetainedEvents = DefaultMaximumRetainedEvents)
    {
        if (maximumRetainedEvents <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumRetainedEvents));
        }

        _maximumRetainedEvents = maximumRetainedEvents;
    }

    public long? LatestSequence => _latestSequence == 0 ? null : _latestSequence;

    public IReadOnlyList<TrackingGuildLogEvent> Snapshot() => _events.ToArray();

    public void Add(
        RequestPacket packet,
        long captureSequence,
        DateTimeOffset observedAt,
        DateTimeOffset receivedAtUtc,
        AlbionServerLocation server,
        TrackingPlayerIdentity player)
    {
        if (packet is null || (OperationCodes)packet.OperationCode != OperationCodes.GetGuildAccountLogs)
        {
            return;
        }

        var tabId = packet.Parameters is not null
                    && packet.Parameters.TryGetValue(1, out var rawTab)
            ? (int)TrackingPacketValueConverter.ToLong(rawTab)
            : 0;

        Enqueue(new TrackingGuildLogEvent(
            ++_latestSequence,
            captureSequence,
            observedAt,
            receivedAtUtc,
            TrackingGuildLogEventKind.AccountLogsRequest)
        {
            TabId = tabId,
            Server = server,
            Player = player
        });
    }

    public void Add(
        ResponsePacket packet,
        long captureSequence,
        DateTimeOffset observedAt,
        DateTimeOffset receivedAtUtc,
        AlbionServerLocation server,
        TrackingPlayerIdentity player)
    {
        if (packet is null || (OperationCodes)packet.OperationCode != OperationCodes.GetGuildAccountLogs)
        {
            return;
        }

        var p = packet.Parameters;
        var usernames = p is not null && p.TryGetValue(0, out var users) ? ToReversedStringList(users) : [];
        var quantities = p is not null && p.TryGetValue(3, out var qty) ? ToReversedLongList(qty) : [];
        var timestamps = p is not null && p.TryGetValue(4, out var ts) ? ToReversedLongList(ts) : [];

        Enqueue(new TrackingGuildLogEvent(
            ++_latestSequence,
            captureSequence,
            observedAt,
            receivedAtUtc,
            TrackingGuildLogEventKind.AccountLogsResponse)
        {
            Timestamps = timestamps,
            Usernames = usernames,
            QuantitiesInternal = quantities,
            Server = server,
            Player = player
        });
    }

    private void Enqueue(TrackingGuildLogEvent item)
    {
        _events.Enqueue(item);
        while (_events.Count > _maximumRetainedEvents)
        {
            _events.Dequeue();
        }
    }

    private static IReadOnlyList<long> ToReversedLongList(object value)
    {
        if (value is null || value is string || value is not IEnumerable enumerable)
        {
            return [];
        }

        var result = new List<long>();
        foreach (var item in enumerable)
        {
            result.Insert(0, TrackingPacketValueConverter.ToLong(item));
        }

        return result;
    }

    private static IReadOnlyList<string> ToReversedStringList(object value)
    {
        if (value is string[] strings)
        {
            var reversed = new string[strings.Length];
            for (var i = 0; i < strings.Length; i++)
            {
                reversed[i] = strings[strings.Length - 1 - i] ?? string.Empty;
            }

            return reversed;
        }

        if (value is null || value is string || value is not IEnumerable enumerable)
        {
            return [];
        }

        var result = new List<string>();
        foreach (var item in enumerable)
        {
            result.Insert(0, item?.ToString() ?? string.Empty);
        }

        return result;
    }
}

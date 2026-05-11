namespace StatisticsAnalysisTool.Network.Tracking;

public enum TrackingTradeMailEventKind
{
    Metadata,
    Content
}

public sealed record TrackingTradeMailEvent(
    long Sequence,
    DateTimeOffset ObservedAt,
    TrackingTradeMailEventKind Kind,
    long MailId)
{
    public Guid? Guid { get; init; }
    public string Subject { get; init; } = string.Empty;
    public string MailTypeText { get; init; } = string.Empty;
    public long MailTicks { get; init; }
    public string Content { get; init; } = string.Empty;
}

internal sealed class TrackingTradeMailEventAccumulator
{
    public const int DefaultMaximumRetainedEvents = 8_192;
    private readonly Queue<TrackingTradeMailEvent> _events = new();
    private readonly int _maximumRetainedEvents;
    private long _latestSequence;

    public TrackingTradeMailEventAccumulator(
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

    public IReadOnlyList<TrackingTradeMailEvent> Snapshot()
    {
        return _events.ToArray();
    }

    public void Add(ResponsePacket packet, DateTimeOffset observedAt)
    {
        switch ((OperationCodes) packet.OperationCode)
        {
            case OperationCodes.GetMailInfos:
                AddMetadata(packet.Parameters, observedAt);
                break;
            case OperationCodes.ReadMail:
                Enqueue(new TrackingTradeMailEvent(
                    checked(++_latestSequence),
                    observedAt,
                    TrackingTradeMailEventKind.Content,
                    Long(packet.Parameters, 0))
                {
                    Content = Text(packet.Parameters, 1)
                });
                break;
        }
    }

    private void AddMetadata(
        IReadOnlyDictionary<byte, object> parameters,
        DateTimeOffset observedAt)
    {
        var mailIds = LongValues(parameters, 3);
        var subjects = TextValues(parameters, 7);
        var mailTypes = TextValues(parameters, 11);
        var mailTicks = LongValues(parameters, 12);
        var count = new[]
        {
            mailIds.Count,
            subjects.Count,
            mailTypes.Count,
            mailTicks.Count
        }.Min();
        var guid = parameters.TryGetValue(0, out var rawGuid)
            ? TrackingPacketValueConverter.ToGuid(rawGuid)
            : null;

        for (var index = 0; index < count; index++)
        {
            Enqueue(new TrackingTradeMailEvent(
                checked(++_latestSequence),
                observedAt,
                TrackingTradeMailEventKind.Metadata,
                mailIds[index])
            {
                Guid = guid,
                Subject = subjects[index],
                MailTypeText = mailTypes[index],
                MailTicks = mailTicks[index]
            });
        }
    }

    private void Enqueue(TrackingTradeMailEvent tradeMailEvent)
    {
        _events.Enqueue(tradeMailEvent);
        while (_events.Count > _maximumRetainedEvents)
        {
            _events.Dequeue();
        }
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

    private static IReadOnlyList<string> TextValues(
        IReadOnlyDictionary<byte, object> parameters,
        byte key)
    {
        return parameters.TryGetValue(key, out var value)
            ? value as string[] ?? []
            : [];
    }

    private static long Long(
        IReadOnlyDictionary<byte, object> parameters,
        byte key)
    {
        return parameters.TryGetValue(key, out var value)
            ? TrackingPacketValueConverter.ToLong(value)
            : 0;
    }

    private static string Text(
        IReadOnlyDictionary<byte, object> parameters,
        byte key)
    {
        return parameters.TryGetValue(key, out var value)
            ? value?.ToString() ?? string.Empty
            : string.Empty;
    }
}

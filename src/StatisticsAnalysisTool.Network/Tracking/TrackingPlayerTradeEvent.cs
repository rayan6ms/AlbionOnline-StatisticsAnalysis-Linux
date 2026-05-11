using System.Collections;

namespace StatisticsAnalysisTool.Network.Tracking;

public enum TrackingPlayerTradeEventKind
{
    Invitation,
    Update,
    Cancelled,
    Finished
}

public sealed record TrackingPlayerTradeItem(int ItemIndex, int Quantity);

public sealed record TrackingPlayerTradeEvent(
    long Sequence,
    DateTimeOffset ObservedAt,
    TrackingPlayerTradeEventKind Kind,
    long TradeId)
{
    public long PartnerObjectId { get; init; }
    public string PartnerName { get; init; } = string.Empty;
    public string PartnerGuildName { get; init; } = string.Empty;
    public long Revision { get; init; }
    public long LocalSilverInternal { get; init; }
    public long PartnerSilverInternal { get; init; }
    public IReadOnlyList<TrackingPlayerTradeItem> LocalItems { get; init; } = [];
    public IReadOnlyList<TrackingPlayerTradeItem> PartnerItems { get; init; } = [];
}

internal sealed class TrackingPlayerTradeEventAccumulator
{
    public const int DefaultMaximumRetainedEvents = 8_192;
    private readonly Queue<TrackingPlayerTradeEvent> _events = new();
    private readonly int _maximumRetainedEvents;
    private long _latestSequence;

    public TrackingPlayerTradeEventAccumulator(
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

    public IReadOnlyList<TrackingPlayerTradeEvent> Snapshot()
    {
        return _events.ToArray();
    }

    public void Add(EventPacket packet, DateTimeOffset observedAt)
    {
        var kind = (EventCodes) packet.EventCode;
        var tradeEvent = kind switch
        {
            EventCodes.InvitationPlayerTrade => CreateInvitation(
                packet.Parameters,
                observedAt),
            EventCodes.PlayerTradeUpdate => CreateUpdate(
                packet.Parameters,
                observedAt),
            EventCodes.PlayerTradeCancel => CreateLifecycle(
                packet.Parameters,
                observedAt,
                TrackingPlayerTradeEventKind.Cancelled),
            EventCodes.PlayerTradeFinished => CreateLifecycle(
                packet.Parameters,
                observedAt,
                TrackingPlayerTradeEventKind.Finished),
            _ => null
        };

        Enqueue(tradeEvent);
    }

    public void Add(ResponsePacket packet, DateTimeOffset observedAt)
    {
        if ((OperationCodes) packet.OperationCode
            != OperationCodes.InviteToPlayerTrade)
        {
            return;
        }

        Enqueue(CreateInvitation(packet.Parameters, observedAt));
    }

    private TrackingPlayerTradeEvent CreateInvitation(
        IReadOnlyDictionary<byte, object> parameters,
        DateTimeOffset observedAt)
    {
        return Create(
            observedAt,
            TrackingPlayerTradeEventKind.Invitation,
            Long(parameters, 6)) with
        {
            PartnerObjectId = Long(parameters, 0),
            PartnerName = Text(parameters, 1),
            PartnerGuildName = Text(parameters, 2)
        };
    }

    private TrackingPlayerTradeEvent CreateUpdate(
        IReadOnlyDictionary<byte, object> parameters,
        DateTimeOffset observedAt)
    {
        return Create(
            observedAt,
            TrackingPlayerTradeEventKind.Update,
            Long(parameters, 0)) with
        {
            Revision = Long(parameters, 1),
            LocalSilverInternal = Long(parameters, 2),
            PartnerSilverInternal = Long(parameters, 4),
            LocalItems = BuildItems(parameters, 8, 15),
            PartnerItems = BuildItems(parameters, 18, 25)
        };
    }

    private TrackingPlayerTradeEvent CreateLifecycle(
        IReadOnlyDictionary<byte, object> parameters,
        DateTimeOffset observedAt,
        TrackingPlayerTradeEventKind kind)
    {
        return Create(observedAt, kind, Long(parameters, 0));
    }

    private TrackingPlayerTradeEvent Create(
        DateTimeOffset observedAt,
        TrackingPlayerTradeEventKind kind,
        long tradeId)
    {
        return new TrackingPlayerTradeEvent(
            checked(++_latestSequence),
            observedAt,
            kind,
            tradeId);
    }

    private void Enqueue(TrackingPlayerTradeEvent tradeEvent)
    {
        if (tradeEvent is null)
        {
            return;
        }

        _events.Enqueue(tradeEvent);
        while (_events.Count > _maximumRetainedEvents)
        {
            _events.Dequeue();
        }
    }

    private static IReadOnlyList<TrackingPlayerTradeItem> BuildItems(
        IReadOnlyDictionary<byte, object> parameters,
        byte itemIndexKey,
        byte quantityKey)
    {
        var itemIndexes = IntValues(parameters, itemIndexKey);
        var quantities = IntValues(parameters, quantityKey);
        var count = Math.Max(itemIndexes.Count, quantities.Count);
        var items = new List<TrackingPlayerTradeItem>(count);

        for (var index = 0; index < count; index++)
        {
            var itemIndex = ValueAt(itemIndexes, index);
            if (itemIndex <= 0)
            {
                continue;
            }

            var quantity = ValueAt(quantities, index);
            items.Add(new TrackingPlayerTradeItem(
                itemIndex,
                quantity > 0 ? quantity : 1));
        }

        return items.AsReadOnly();
    }

    private static IReadOnlyList<int> IntValues(
        IReadOnlyDictionary<byte, object> parameters,
        byte key)
    {
        if (!parameters.TryGetValue(key, out var value)
            || value is not IEnumerable values
            || value is string)
        {
            return [];
        }

        return values.Cast<object>()
            .Select(Int)
            .ToArray();
    }

    private static int ValueAt(IReadOnlyList<int> values, int index)
    {
        return index < values.Count ? values[index] : 0;
    }

    private static long Long(
        IReadOnlyDictionary<byte, object> parameters,
        byte key)
    {
        return parameters.TryGetValue(key, out var value)
            ? Long(value)
            : 0;
    }

    private static int Int(object value)
    {
        return value switch
        {
            byte number => number,
            short number => number,
            ushort number => number,
            int number => number,
            uint number when number <= int.MaxValue => (int) number,
            long number when number is >= int.MinValue and <= int.MaxValue =>
                (int) number,
            _ => 0
        };
    }

    private static long Long(object value)
    {
        return value switch
        {
            byte number => number,
            short number => number,
            ushort number => number,
            int number => number,
            uint number => number,
            long number => number,
            _ => 0
        };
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

namespace StatisticsAnalysisTool.Network.Tracking;

public enum TrackingBuildingTradeEventKind
{
    Registered,
    Unregistered,
    BuildingInfo,
    ActionStarted,
    ActionFinished,
    BuildingInfosReset
}

public sealed record TrackingBuildingTradeEvent(
    long Sequence,
    DateTimeOffset ObservedAt,
    TrackingBuildingTradeEventKind Kind)
{
    public long BuildingObjectId { get; init; }
    public long? ObjectId { get; init; }
    public string BuildingName { get; init; } = string.Empty;
    public long RequestTicks { get; init; }
    public long InternalTotalPrice { get; init; }
    public int Quantity { get; init; }
    public int ItemIndex { get; init; }
    public int ActionType { get; init; }
    public long? UserObjectId { get; init; }
    public long? LocalUserObjectId { get; init; }
    public string ClusterIndex { get; init; } = string.Empty;
    public TrackingZoneIdentity Zone { get; init; }
}

internal sealed class TrackingBuildingTradeEventAccumulator
{
    public const int DefaultMaximumRetainedEvents = 8_192;
    private readonly Queue<TrackingBuildingTradeEvent> _events = new();
    private readonly int _maximumRetainedEvents;
    private long _latestSequence;

    public TrackingBuildingTradeEventAccumulator(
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

    public IReadOnlyList<TrackingBuildingTradeEvent> Snapshot()
    {
        return _events.ToArray();
    }

    public void Add(
        RequestPacket packet,
        DateTimeOffset observedAt,
        TrackingZoneIdentity zone,
        long? localUserObjectId)
    {
        switch ((OperationCodes) packet.OperationCode)
        {
            case OperationCodes.RegisterToObject:
                Enqueue(Create(
                    observedAt,
                    TrackingBuildingTradeEventKind.Registered,
                    zone,
                    localUserObjectId) with
                {
                    BuildingObjectId = Long(packet.Parameters, 0)
                });
                break;
            case OperationCodes.UnRegisterFromObject:
                Enqueue(Create(
                    observedAt,
                    TrackingBuildingTradeEventKind.Unregistered,
                    zone,
                    localUserObjectId) with
                {
                    BuildingObjectId = Long(packet.Parameters, 0)
                });
                break;
            case OperationCodes.ActionOnBuildingStart:
                Enqueue(Create(
                    observedAt,
                    TrackingBuildingTradeEventKind.ActionStarted,
                    zone,
                    localUserObjectId) with
                {
                    RequestTicks = Long(packet.Parameters, 0),
                    BuildingObjectId = Long(packet.Parameters, 1),
                    ActionType = Int(packet.Parameters, 2),
                    InternalTotalPrice = Long(packet.Parameters, 4),
                    ItemIndex = Int(packet.Parameters, 7),
                    Quantity = Int(packet.Parameters, 9)
                });
                break;
        }
    }

    public void Add(
        EventPacket packet,
        DateTimeOffset observedAt,
        TrackingZoneIdentity zone,
        long? localUserObjectId)
    {
        switch ((EventCodes) packet.EventCode)
        {
            case EventCodes.CraftBuildingInfo:
                Enqueue(Create(
                    observedAt,
                    TrackingBuildingTradeEventKind.BuildingInfo,
                    zone,
                    localUserObjectId) with
                {
                    ObjectId = NullableLong(packet.Parameters, 0),
                    BuildingObjectId = Long(packet.Parameters, 2),
                    BuildingName = Text(packet.Parameters, 3)
                });
                break;
            case EventCodes.ActionOnBuildingFinished:
                Enqueue(Create(
                    observedAt,
                    TrackingBuildingTradeEventKind.ActionFinished,
                    zone,
                    localUserObjectId) with
                {
                    UserObjectId = NullableLong(packet.Parameters, 0),
                    BuildingObjectId = Long(packet.Parameters, 2),
                    ActionType = Int(packet.Parameters, 4)
                });
                break;
        }
    }

    public void Add(
        ResponsePacket packet,
        DateTimeOffset observedAt,
        TrackingZoneIdentity zone,
        long? localUserObjectId)
    {
        if ((OperationCodes) packet.OperationCode != OperationCodes.Join)
        {
            return;
        }

        Enqueue(Create(
            observedAt,
            TrackingBuildingTradeEventKind.BuildingInfosReset,
            zone,
            localUserObjectId));
    }

    private TrackingBuildingTradeEvent Create(
        DateTimeOffset observedAt,
        TrackingBuildingTradeEventKind kind,
        TrackingZoneIdentity zone,
        long? localUserObjectId)
    {
        return new TrackingBuildingTradeEvent(
            checked(++_latestSequence),
            observedAt,
            kind)
        {
            Zone = zone,
            LocalUserObjectId = localUserObjectId,
            ClusterIndex = zone?.SourceClusterIndex
                           ?? zone?.MapIndex
                           ?? string.Empty
        };
    }

    private void Enqueue(TrackingBuildingTradeEvent buildingEvent)
    {
        _events.Enqueue(buildingEvent);
        while (_events.Count > _maximumRetainedEvents)
        {
            _events.Dequeue();
        }
    }

    private static long? NullableLong(
        IReadOnlyDictionary<byte, object> parameters,
        byte key)
    {
        return parameters.TryGetValue(key, out var value)
            ? TrackingPacketValueConverter.ToLong(value)
            : null;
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

    private static string Text(
        IReadOnlyDictionary<byte, object> parameters,
        byte key)
    {
        return parameters.TryGetValue(key, out var value)
            ? value?.ToString() ?? string.Empty
            : string.Empty;
    }
}

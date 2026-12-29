namespace StatisticsAnalysisTool.Network.Tracking;

public sealed record TrackingChestOpenedEvent(
    long Sequence,
    DateTimeOffset OpenedAt,
    int ObjectId,
    string UniqueName,
    IReadOnlyList<Guid> OpenedBy)
{
    public AlbionServerLocation Server { get; init; }
}

internal sealed class TrackingChestEventAccumulator
{
    private const int MaximumRetainedEvents = 4096;
    private readonly Dictionary<int, string> _pending = [];
    private readonly HashSet<int> _scanned = [];
    private readonly Queue<TrackingChestOpenedEvent> _opened = new();
    private long _latestSequence;
    private AlbionServerLocation _server;

    public long? LatestSequence => _latestSequence == 0 ? null : _latestSequence;

    public void Add(EventPacket packet, DateTimeOffset observedAt)
    {
        switch ((EventCodes) packet.EventCode)
        {
            case EventCodes.NewLootChest:
                AddDiscovered(packet.Parameters);
                break;
            case EventCodes.UpdateLootChest:
                AddUpdated(packet.Parameters, observedAt);
                break;
        }
    }

    public void OnMapChanged()
    {
        _pending.Clear();
        _scanned.Clear();
    }

    public void SetCurrentServer(AlbionServerLocation server)
    {
        _server = server;
    }

    public IReadOnlyList<TrackingChestOpenedEvent> Snapshot()
    {
        return _opened.ToArray();
    }

    private void AddDiscovered(Dictionary<byte, object> parameters)
    {
        var objectId = TrackingPacketValueConverter.ToInt(Get(parameters, 0));
        var uniqueName = Get(parameters, 3)?.ToString()?.Trim();
        if (objectId == 0 || string.IsNullOrWhiteSpace(uniqueName)
                          || _pending.ContainsKey(objectId)
                          || _scanned.Contains(objectId))
        {
            return;
        }

        _pending[objectId] = uniqueName;
    }

    private void AddUpdated(
        Dictionary<byte, object> parameters,
        DateTimeOffset observedAt)
    {
        var objectId = TrackingPacketValueConverter.ToInt(Get(parameters, 0));
        var openedBy = TrackingPacketValueConverter.ToGuids(Get(parameters, 3));
        var isOpened = parameters.TryGetValue(1, out var rawState)
            ? TrackingPacketValueConverter.ToInt(rawState) == 7
            : openedBy.Count > 0;
        if (objectId == 0 || !isOpened || openedBy.Count == 0 || _scanned.Contains(objectId)
                          || !_pending.TryGetValue(objectId, out var uniqueName))
        {
            return;
        }

        _latestSequence++;
        _opened.Enqueue(new TrackingChestOpenedEvent(
            _latestSequence,
            observedAt,
            objectId,
            uniqueName,
            openedBy)
        {
            Server = _server
        });
        _scanned.Add(objectId);
        _pending.Remove(objectId);

        while (_opened.Count > MaximumRetainedEvents)
        {
            _opened.Dequeue();
        }
    }

    private static object Get(Dictionary<byte, object> parameters, byte key)
    {
        return parameters.TryGetValue(key, out var value) ? value : null;
    }
}

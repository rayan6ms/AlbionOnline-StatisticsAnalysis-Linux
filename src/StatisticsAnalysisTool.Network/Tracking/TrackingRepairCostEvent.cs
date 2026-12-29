namespace StatisticsAnalysisTool.Network.Tracking;

public sealed record TrackingRepairCostEvent(
    long Sequence,
    DateTimeOffset PaidAt,
    double Cost,
    Guid? CharacterGuid,
    AlbionServerLocation Server);

internal sealed class TrackingRepairCostEventAccumulator
{
    private const int MaximumRetainedEvents = 4096;
    private const long FixPointFactor = 10_000L;
    private readonly Queue<TrackingRepairCostEvent> _paid = new();
    private long _buildingObjectId = -1;
    private Guid? _characterGuid;
    private long _localUserObjectId = -1;
    private long _latestSequence;
    private AlbionServerLocation _server;
    private long _upcomingRepairCosts;

    public long? LatestSequence => _latestSequence == 0 ? null : _latestSequence;

    public void Add(EventPacket packet, DateTimeOffset observedAt)
    {
        if ((EventCodes) packet.EventCode != EventCodes.ActionOnBuildingFinished)
        {
            return;
        }

        var userObjectId = TrackingPacketValueConverter.ToLong(
            Get(packet.Parameters, 0));
        var buildingObjectId = TrackingPacketValueConverter.ToLong(
            Get(packet.Parameters, 2));
        var actionType = TrackingPacketValueConverter.ToLong(
            Get(packet.Parameters, 4));
        if (actionType != 2
            || userObjectId != _localUserObjectId
            || _upcomingRepairCosts <= 0
            || buildingObjectId != _buildingObjectId)
        {
            return;
        }

        _latestSequence++;
        var paidRepairCosts = (double) _upcomingRepairCosts / FixPointFactor;
        _upcomingRepairCosts = 0;
        _paid.Enqueue(new TrackingRepairCostEvent(
            _latestSequence,
            observedAt,
            paidRepairCosts,
            _characterGuid,
            _server));

        while (_paid.Count > MaximumRetainedEvents)
        {
            _paid.Dequeue();
        }
    }

    public void Add(RequestPacket packet)
    {
        switch ((OperationCodes) packet.OperationCode)
        {
            case OperationCodes.RegisterToObject:
                _buildingObjectId = packet.Parameters.TryGetValue(0, out var building)
                    ? TrackingPacketValueConverter.ToLong(building)
                    : -1;
                break;
            case OperationCodes.UnRegisterFromObject:
                UnregisterBuilding(TrackingPacketValueConverter.ToLong(
                    Get(packet.Parameters, 0)));
                break;
            case OperationCodes.ActionOnBuildingStart:
                SetUpcomingRepair(packet.Parameters);
                break;
        }
    }

    public void Add(ResponsePacket packet)
    {
        if ((OperationCodes) packet.OperationCode != OperationCodes.Join)
        {
            return;
        }

        _localUserObjectId = packet.Parameters.TryGetValue(0, out var userObjectId)
            ? TrackingPacketValueConverter.ToLong(userObjectId)
            : -1;
        _characterGuid = TrackingPacketValueConverter.ToGuid(
            Get(packet.Parameters, 1));
        _buildingObjectId = -1;
        _upcomingRepairCosts = 0;
    }

    public void SetCurrentServer(AlbionServerLocation server)
    {
        _server = server;
    }

    public IReadOnlyList<TrackingRepairCostEvent> Snapshot()
    {
        return _paid.ToArray();
    }

    private void SetUpcomingRepair(Dictionary<byte, object> parameters)
    {
        var buildingObjectId = TrackingPacketValueConverter.ToLong(
            Get(parameters, 1));
        if (_buildingObjectId != buildingObjectId)
        {
            return;
        }

        _upcomingRepairCosts = TrackingPacketValueConverter.ToLong(
            Get(parameters, 4));
    }

    private void UnregisterBuilding(long buildingObjectId)
    {
        if (buildingObjectId != _buildingObjectId)
        {
            return;
        }

        _buildingObjectId = -1;
        _upcomingRepairCosts = 0;
    }

    private static object Get(Dictionary<byte, object> parameters, byte key)
    {
        return parameters.TryGetValue(key, out var value) ? value : null;
    }
}

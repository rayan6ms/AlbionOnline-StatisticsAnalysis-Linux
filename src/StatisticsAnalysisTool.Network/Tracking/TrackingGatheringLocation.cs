namespace StatisticsAnalysisTool.Network.Tracking;

// Raw, capture-time evidence for WPF ClusterInfo's ChangeCluster -> Join fold.
// Classification stays in the unprivileged catalog consumer.
public sealed record TrackingGatheringLocation(string ClusterIndex, string InstanceName,
    string ChangeClusterMapIndex, IReadOnlyList<string> JoinedMapIndexes, bool LostEarlierJoinContext);

internal sealed class TrackingGatheringLocationAccumulator
{
    private const int MaximumJoins = 256;
    private string _index;
    private string _instance;
    private string _changeMap;
    private readonly List<string> _joins = [];
    private bool _lost;
    private TrackingGatheringLocation _cachedSnapshot;

    public void Add(ResponsePacket packet)
    {
        if ((OperationCodes) packet.OperationCode == OperationCodes.ChangeCluster)
        {
            var raw = packet.Parameters.GetValueOrDefault((byte) 0)?.ToString();
            var dynamic = raw?.Split('@', StringSplitOptions.RemoveEmptyEntries).Length > 1;
            _index = dynamic ? null : raw;
            _changeMap = dynamic ? raw : null;
            _instance = packet.Parameters.GetValueOrDefault((byte) 2)?.ToString();
            _joins.Clear();
            _lost = false;
            _cachedSnapshot = null;
        }
        else if ((OperationCodes) packet.OperationCode == OperationCodes.Join)
        {
            var raw = packet.Parameters.GetValueOrDefault((byte) 8)?.ToString();
            if (!string.IsNullOrWhiteSpace(raw))
            {
                _index = raw;
                _joins.Add(raw);
                if (_joins.Count > MaximumJoins) { _joins.RemoveAt(0); _lost = true; }
                _cachedSnapshot = null;
            }
        }
    }

    public TrackingGatheringLocation Snapshot() =>
        _cachedSnapshot ??= new(_index, _instance, _changeMap, _joins.ToArray(), _lost);
}

namespace StatisticsAnalysisTool.Network.Tracking;

// Raw inputs for the current ClusterInfo fold. Catalog decisions belong to the desktop.
public sealed record TrackingDashboardClusterSource(string Index, string JoinMapIndex, TrackingJoinParentClusters Parents);

public sealed record TrackingDashboardLocation(bool HasChangeCluster, string ChangeClusterMapIndex,
    string Index, string InstanceName, IReadOnlyList<string> JoinedMapIndexes, bool LostEarlierJoinContext,
    TrackingDashboardClusterSource ClusterModeSource, bool SourceFromJoin)
{
    public DateTimeOffset? EnteredAtUtc { get; init; }
}

internal sealed class TrackingDashboardLocationAccumulator
{
    private const int MaximumJoins = 256;
    private bool _hasChange;
    private string _changeMap;
    private string _index;
    private string _instance;
    private readonly List<string> _joins = [];
    private bool _lost;
    private TrackingDashboardClusterSource _clusterModeSource;
    private bool _sourceFromJoin;
    private TrackingDashboardLocation _snapshot;
    private DateTimeOffset? _entered;

    public void Add(ResponsePacket packet, DateTimeOffset? receivedAt = null)
    {
        switch ((OperationCodes) packet.OperationCode)
        {
            case OperationCodes.ChangeCluster:
                _entered = receivedAt;
                _hasChange = true;
                _changeMap = packet.Parameters.GetValueOrDefault((byte) 0)?.ToString();
                _index = IsDynamicChange(_changeMap) ? null : _changeMap;
                _instance = packet.Parameters.GetValueOrDefault((byte) 2)?.ToString();
                _joins.Clear(); _lost = false; _sourceFromJoin = false;
                // ClusterInfo.SetClusterInfo retains the preceding Join's ClusterMode.
                _snapshot = null;
                break;
            case OperationCodes.Join:
                _entered = receivedAt;
                var raw = packet.Parameters.GetValueOrDefault((byte) 8)?.ToString();
                if (!string.IsNullOrWhiteSpace(raw)) _index = raw;
                _joins.Add(_index);
                if (_joins.Count > MaximumJoins) { _joins.RemoveAt(0); _lost = true; }
                _clusterModeSource = new(_index, raw, new(
                    JoinClusterResolver.GetClusterIndex(packet.Parameters, 65),
                    JoinClusterResolver.GetClusterIndex(packet.Parameters, 66)));
                _sourceFromJoin = true;
                _snapshot = null;
                break;
        }
    }

    public TrackingDashboardLocation Snapshot() => _snapshot ??= new(_hasChange, _changeMap, _index,
        _instance, Array.AsReadOnly(_joins.ToArray()), _lost, _clusterModeSource, _sourceFromJoin) { EnteredAtUtc = _entered };

    public static bool IsDynamicChange(string value)
        => value?.Contains('@') == true && value.Split('@', StringSplitOptions.RemoveEmptyEntries).Length > 1;
}

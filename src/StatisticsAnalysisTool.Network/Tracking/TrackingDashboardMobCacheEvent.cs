namespace StatisticsAnalysisTool.Network.Tracking;

/// <summary>Current cache-affecting packet inputs; independent of the legacy Damage Meter.</summary>
public sealed record TrackingDashboardMobCacheEvent(long Sequence, long CaptureSequence)
{
    public int? EventCode { get; init; }
    public int? OperationCode { get; init; }
    public DateTimeOffset? ReceivedAtUtc { get; init; }
    public long? ObjectId { get; init; }
    public double DiscoveryHealth { get; init; }
    // Includes positive/zero health rows: their accepted contributions can expire cache lookups.
    public TrackingDashboardMobsBatch Batch { get; init; }
    public bool HasIncompleteEvidence { get; init; }
}

internal sealed class TrackingDashboardMobCacheAccumulator
{
    private const int MaximumEvents = 8192, MaximumObservations = 32768;
    private readonly Queue<TrackingDashboardMobCacheEvent> _events = new();
    private int _observations;
    public long LatestSequence { get; private set; }
    public IReadOnlyList<TrackingDashboardMobCacheEvent> Snapshot() => Array.AsReadOnly(_events.ToArray());

    public void Add(EventPacket packet, long capture, DateTimeOffset? receipt)
    {
        var code = (EventCodes)packet.EventCode;
        if (code is not (EventCodes.NewMob or EventCodes.Leave or EventCodes.HealthUpdate or EventCodes.HealthUpdates or EventCodes.InCombatStateUpdate)) return;
        var batch = TrackingDashboardMobs.Parse(packet, true);
        var health = code == EventCodes.NewMob ? Number(packet.Parameters.GetValueOrDefault((byte)13)) : 0;
        Enqueue(new(++LatestSequence, capture) { EventCode = packet.EventCode, ReceivedAtUtc = receipt,
            ObjectId = Long(packet.Parameters.GetValueOrDefault((byte)0)), DiscoveryHealth = double.IsFinite(health) ? health : 0, Batch = batch,
            HasIncompleteEvidence = batch?.HasIncompleteEvidence == true || !double.IsFinite(health) });
    }
    public void Add(ResponsePacket packet, long capture, DateTimeOffset? receipt)
    {
        if ((OperationCodes)packet.OperationCode is not (OperationCodes.Join or OperationCodes.ChangeCluster)) return;
        Enqueue(new(++LatestSequence, capture) { OperationCode = packet.OperationCode, ReceivedAtUtc = receipt });
    }
    private void Enqueue(TrackingDashboardMobCacheEvent input)
    {
        _events.Enqueue(input); _observations += input.Batch?.Observations.Count ?? 0;
        while (_events.Count > MaximumEvents || _observations > MaximumObservations)
            _observations -= _events.Dequeue().Batch?.Observations.Count ?? 0;
    }
    private static long? Long(object value) => value switch
    { byte x => x, short x => x, ushort x => x, int x => x, uint x => x, long x => x, _ => null };
    private static double Number(object value) => value switch
    { byte x => x, short x => x, ushort x => x, int x => x, uint x => x, long x => x, float x => x, double x => x, _ => 0 };
}

using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public sealed record TrackingSessionUpdate(
    DateTimeOffset ObservedAt,
    TrackingSessionStatus Status,
    TrackingPacketSnapshot? Snapshot = null,
    string? Message = null)
{
    public bool SupportsLifecycleCommands { get; init; }
    public bool SupportsDamageMeterRecoveryCommands { get; init; }
}

namespace StatisticsAnalysisTool.Network.Tracking;

public sealed record TrackingObservationSummary(
    TrackingObservationKind Kind,
    string Name,
    long Count,
    double Total);

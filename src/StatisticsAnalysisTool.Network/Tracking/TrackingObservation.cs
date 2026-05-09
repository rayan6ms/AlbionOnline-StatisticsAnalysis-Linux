namespace StatisticsAnalysisTool.Network.Tracking;

public sealed record TrackingObservation(
    TrackingObservationKind Kind,
    string Name,
    double? Value = null,
    IReadOnlyDictionary<string, object> Properties = null);

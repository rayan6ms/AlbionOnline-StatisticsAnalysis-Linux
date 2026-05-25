namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public enum TrackingSessionStatus
{
    Connecting,
    Ready,
    Capturing,
    Stopped,
    PermissionDenied,
    Faulted,
    Disconnected,
    Unauthorized,
    Incompatible
}

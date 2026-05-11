using StatisticsAnalysisTool.ApplicationCore.Tracking;

namespace StatisticsAnalysisTool.LinuxIpc;

public enum CaptureIpcMessageKind
{
    SessionUpdate,
    Command,
    CommandResult
}

public sealed record CaptureIpcMessage(
    int ProtocolVersion,
    CaptureIpcMessageKind Kind,
    long Sequence,
    DateTimeOffset SentAt,
    TrackingSessionUpdate? Update = null,
    CaptureSessionCommand? Command = null,
    CaptureSessionCommandResult? CommandResult = null);

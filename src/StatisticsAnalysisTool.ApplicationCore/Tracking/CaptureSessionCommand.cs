using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public enum CaptureSessionCommandKind
{
    StartCapture,
    StopCapture,
    ConfigureDamageMeterRecovery,
    ResetDamageMeter
}

public enum CaptureSessionCommandStatus
{
    Completed,
    Rejected,
    TimedOut,
    Disconnected
}

public sealed record CaptureSessionCommand(
    Guid CommandId,
    CaptureSessionCommandKind Kind)
{
    public DamageMeterRecoveryConfiguration? DamageMeterConfiguration
    {
        get;
        init;
    }
    public Guid? DamageMeterSynchronizationId { get; init; }
}

public sealed record DamageMeterRecoveryConfiguration(
    Guid SynchronizationId,
    TrackingDamageMeterPolicy Policy);

public sealed record CaptureSessionCommandResult(
    Guid CommandId,
    CaptureSessionCommandStatus Status,
    string Message)
{
    public bool Succeeded => Status == CaptureSessionCommandStatus.Completed;
}

public interface ICaptureSessionCommandClient
{
    Task<CaptureSessionCommandResult> SendAsync(
        CaptureSessionCommandKind kind,
        CancellationToken cancellationToken = default);

    Task<CaptureSessionCommandResult> SendAsync(
        CaptureSessionCommand command,
        CancellationToken cancellationToken = default);
}

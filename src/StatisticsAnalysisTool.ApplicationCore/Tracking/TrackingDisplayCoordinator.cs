namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public enum TrackingDisplaySource
{
    Ipc,
    Diagnostic
}

public sealed class TrackingDisplayCoordinator
{
    private TrackingSessionStatus? _ipcStatus;
    private bool _lifecycleService;
    private bool _terminalIpcStatus;

    public TrackingDisplaySource Source { get; private set; } = TrackingDisplaySource.Ipc;

    public bool IsIpcLive =>
        Source == TrackingDisplaySource.Ipc
        && _ipcStatus == TrackingSessionStatus.Capturing;

    public bool TryPresentIpc(TrackingSessionUpdate update)
    {
        if (update.Status is TrackingSessionStatus.Connecting or TrackingSessionStatus.Disconnected)
        {
            if ((_terminalIpcStatus && !_lifecycleService)
                || Source == TrackingDisplaySource.Diagnostic)
            {
                return false;
            }

            // Once disconnected, the next retry's transient Connecting state carries no
            // new information. Keeping Disconnected prevents a once-per-second flicker.
            if (_ipcStatus == TrackingSessionStatus.Disconnected
                && update.Status == TrackingSessionStatus.Connecting)
            {
                return false;
            }

            if (_ipcStatus == update.Status)
            {
                return false;
            }

            Source = TrackingDisplaySource.Ipc;
            _ipcStatus = update.Status;
            _terminalIpcStatus = false;
            return true;
        }

        Source = TrackingDisplaySource.Ipc;
        _ipcStatus = update.Status;
        _lifecycleService = update.SupportsLifecycleCommands;
        _terminalIpcStatus = update.Status != TrackingSessionStatus.Capturing;
        return true;
    }

    public bool TryPresentDiagnostic()
    {
        if (_terminalIpcStatus || IsIpcLive)
        {
            return false;
        }

        Source = TrackingDisplaySource.Diagnostic;
        _ipcStatus = null;
        return true;
    }
}

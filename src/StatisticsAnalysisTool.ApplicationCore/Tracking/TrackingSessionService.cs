namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public sealed class TrackingSessionService(ITrackingSessionSource source)
{
    public event EventHandler<TrackingSessionUpdate>? Updated;

    public TrackingSessionUpdate Current { get; private set; } = new(
        DateTimeOffset.UtcNow,
        TrackingSessionStatus.Disconnected,
        Message: "Tracking source has not started");

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var update in source.ReadAllAsync(cancellationToken)
                               .WithCancellation(cancellationToken)
                               .ConfigureAwait(false))
            {
                Current = update;
                Updated?.Invoke(this, update);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            Current = new TrackingSessionUpdate(
                DateTimeOffset.UtcNow,
                TrackingSessionStatus.Faulted,
                Current.Snapshot,
                ex.Message);
            Updated?.Invoke(this, Current);
        }
    }
}

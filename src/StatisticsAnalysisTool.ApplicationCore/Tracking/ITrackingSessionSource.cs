namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public interface ITrackingSessionSource
{
    IAsyncEnumerable<TrackingSessionUpdate> ReadAllAsync(CancellationToken cancellationToken);
}

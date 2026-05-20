using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public sealed record DashboardSessionValue(double Total, double PerHour);

public sealed record DashboardSessionSnapshot(
    DateTimeOffset StartedAt,
    TimeSpan Elapsed,
    DashboardSessionValue Fame,
    DashboardSessionValue Silver,
    DashboardSessionValue ReSpec,
    DashboardSessionValue Might,
    DashboardSessionValue Favor,
    DashboardSessionValue PaidSilverForReSpec)
{
    public TrackingZoneIdentity? CurrentZone { get; init; }

    public static DashboardSessionSnapshot Empty(DateTimeOffset startedAt)
    {
        var emptyValue = new DashboardSessionValue(0, 0);
        return new DashboardSessionSnapshot(
            startedAt,
            TimeSpan.Zero,
            emptyValue,
            emptyValue,
            emptyValue,
            emptyValue,
            emptyValue,
            emptyValue);
    }
}

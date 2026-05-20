using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public sealed record DashboardRepairCostSnapshot(
    long Today,
    long Last7Days,
    long Last30Days)
{
    public static DashboardRepairCostSnapshot Empty { get; } = new(0, 0, 0);
}

public sealed class DashboardRepairCostService
{
    private readonly DashboardStatisticsRepository _repository;
    private readonly TimeZoneInfo _timeZone;

    public DashboardRepairCostService(
        DashboardStatisticsStore store,
        TimeZoneInfo? timeZone = null)
        : this(new DashboardStatisticsRepository(store), timeZone)
    {
    }

    public DashboardRepairCostService(
        DashboardStatisticsRepository repository,
        TimeZoneInfo? timeZone = null)
    {
        _repository = repository
                      ?? throw new ArgumentNullException(nameof(repository));
        _timeZone = timeZone ?? TimeZoneInfo.Local;
    }

    public DashboardRepairCostSnapshot Apply(
        TrackingPacketSnapshot snapshot,
        DateTimeOffset? now = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var candidates = new List<DashboardStatisticRecord>();
        if (snapshot.CaptureStartedAt is { } captureStartedAt)
        {
            foreach (var repairEvent in snapshot.RepairCostEvents ?? [])
            {
                if (repairEvent.CharacterGuid is not { } characterGuid
                    || repairEvent.Server == AlbionServerLocation.Unknown)
                {
                    continue;
                }

                candidates.Add(new DashboardStatisticRecord(
                    captureStartedAt,
                    repairEvent.Sequence,
                    repairEvent.PaidAt,
                    characterGuid,
                    repairEvent.Server,
                    DashboardStatisticValueType.RepairCosts,
                    repairEvent.Cost));
            }
        }

        if (candidates.Count > 0)
        {
            _repository.Mutate(records =>
            {
                var eventIds = records
                    .Select(x => (
                        x.CaptureStartedAt,
                        x.ValueType,
                        x.Sequence))
                    .ToHashSet();
                var added = false;
                foreach (var candidate in candidates)
                {
                    if (!eventIds.Add((
                            candidate.CaptureStartedAt,
                            candidate.ValueType,
                            candidate.Sequence)))
                    {
                        continue;
                    }

                    records.Add(candidate);
                    added = true;
                }

                return added;
            });
        }

        return CreateSnapshot(snapshot.CurrentPlayer, now ?? DateTimeOffset.Now);
    }

    public DashboardRepairCostSnapshot CreateSnapshot(
        TrackingPlayerIdentity? player,
        DateTimeOffset now)
    {
        if (player?.CharacterGuid is not { } characterGuid)
        {
            return DashboardRepairCostSnapshot.Empty;
        }

        var currentLocal = TimeZoneInfo.ConvertTime(now, _timeZone).DateTime;
        var matching = _repository.Snapshot()
            .Where(x => x.CharacterGuid == characterGuid
                        && x.Server == player.Server
                        && x.ValueType == DashboardStatisticValueType.RepairCosts)
            .Select(x => new
            {
                Date = TimeZoneInfo.ConvertTime(x.ObservedAt, _timeZone).Date,
                x.Value
            })
            .ToArray();

        return new DashboardRepairCostSnapshot(
            ToWindowsIntegerValue(matching
                .Where(x => x.Date == currentLocal.Date)
                .Sum(x => x.Value)),
            ToWindowsIntegerValue(matching
                .Where(x => x.Date > currentLocal.AddDays(-7))
                .Sum(x => x.Value)),
            ToWindowsIntegerValue(matching
                .Where(x => x.Date > currentLocal.AddDays(-30))
                .Sum(x => x.Value)));
    }

    private static long ToWindowsIntegerValue(double value)
    {
        const long fixPointFactor = 10_000L;
        return checked((long) Math.Round(value * fixPointFactor))
               / fixPointFactor;
    }
}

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
        var today = currentLocal.Date;
        var cutoff7 = currentLocal.AddDays(-7);
        var cutoff30 = currentLocal.AddDays(-30);
        double sumToday = 0;
        double sum7 = 0;
        double sum30 = 0;

        var records = _repository.Snapshot();
        for (var i = 0; i < records.Count; i++)
        {
            var record = records[i];
            if (record.CharacterGuid != characterGuid
                || record.Server != player.Server
                || record.ValueType != DashboardStatisticValueType.RepairCosts)
            {
                continue;
            }

            var date = TimeZoneInfo.ConvertTime(record.ObservedAt, _timeZone).Date;
            if (date == today)
            {
                sumToday += record.Value;
            }

            if (date > cutoff7)
            {
                sum7 += record.Value;
            }

            if (date > cutoff30)
            {
                sum30 += record.Value;
            }
        }

        return new DashboardRepairCostSnapshot(
            ToWindowsIntegerValue(sumToday),
            ToWindowsIntegerValue(sum7),
            ToWindowsIntegerValue(sum30));
    }

    private static long ToWindowsIntegerValue(double value)
    {
        const long fixPointFactor = 10_000L;
        return checked((long) Math.Round(value * fixPointFactor))
               / fixPointFactor;
    }
}

using System.Globalization;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public enum DashboardHistoryRange
{
    Hours12,
    Hours24,
    Days3,
    Days7,
    Days30
}

public sealed record DashboardHistoryChartSeries(
    DashboardStatisticValueType ValueType,
    IReadOnlyList<double> Values);

public sealed record DashboardHistoryChartSnapshot(
    IReadOnlyList<string> Labels,
    IReadOnlyList<DashboardHistoryChartSeries> Series);

public sealed class DashboardHistoryService
{
    private const int RetentionDays = 90;
    private static readonly DashboardStatisticValueType[] ChartValueTypes =
    [
        DashboardStatisticValueType.Fame,
        DashboardStatisticValueType.Silver,
        DashboardStatisticValueType.ReSpec,
        DashboardStatisticValueType.FactionFame,
        DashboardStatisticValueType.FactionPoints,
        DashboardStatisticValueType.Might,
        DashboardStatisticValueType.Favor
    ];

    private readonly DashboardStatisticsRepository _repository;
    private readonly TimeZoneInfo _timeZone;

    public DashboardHistoryService(
        DashboardStatisticsStore store,
        TimeZoneInfo? timeZone = null)
        : this(new DashboardStatisticsRepository(store), timeZone)
    {
    }

    public DashboardHistoryService(
        DashboardStatisticsRepository repository,
        TimeZoneInfo? timeZone = null)
    {
        _repository = repository
                      ?? throw new ArgumentNullException(nameof(repository));
        _timeZone = timeZone ?? TimeZoneInfo.Local;
    }

    private DateTime? _lastPrunedCutoff;

    public void Apply(
        TrackingPacketSnapshot snapshot,
        DateTimeOffset? now = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var candidates = CreateCandidates(snapshot);
        var cutoff = (now ?? DateTimeOffset.UtcNow)
            .UtcDateTime
            .Date
            .AddDays(-RetentionDays);

        if (candidates.Count == 0 && _lastPrunedCutoff == cutoff)
        {
            return;
        }

        _repository.Mutate(records =>
        {
            var changed = false;
            var highWaterMarks = records
                .Where(x => IsChartValueType(x.ValueType))
                .GroupBy(x => (x.CaptureStartedAt, x.ValueType))
                .ToDictionary(x => x.Key, x => x.Max(value => value.Sequence));

            foreach (var candidate in candidates.OrderBy(x => x.Sequence))
            {
                if (TimeZoneInfo.ConvertTime(
                        candidate.ObservedAt,
                        _timeZone).DateTime < cutoff)
                {
                    continue;
                }

                var stream = (
                    candidate.CaptureStartedAt,
                    candidate.ValueType);
                if (candidate.Sequence <= highWaterMarks.GetValueOrDefault(stream))
                {
                    continue;
                }

                records.Add(candidate);
                highWaterMarks[stream] = candidate.Sequence;
                changed = true;
            }

            changed |= records.RemoveAll(x =>
                TimeZoneInfo.ConvertTime(x.ObservedAt, _timeZone).DateTime
                < cutoff) > 0;
            if (changed)
            {
                CompactHourlyHistory(records);
            }

            return changed;
        });
        _lastPrunedCutoff = cutoff;
    }

    public DashboardHistoryChartSnapshot CreateChart(
        TrackingPlayerIdentity? player,
        DashboardHistoryRange range,
        IReadOnlyCollection<DashboardStatisticValueType> selectedValueTypes,
        DateTimeOffset now,
        CultureInfo? culture = null)
    {
        ArgumentNullException.ThrowIfNull(selectedValueTypes);

        var selected = selectedValueTypes.ToHashSet();
        var buckets = CreateBuckets(range, now, culture ?? CultureInfo.CurrentCulture);
        var records = player?.CharacterGuid is { } characterGuid
            ? _repository.Snapshot()
                .Where(x => x.CharacterGuid == characterGuid
                            && x.Server == player.Server)
                .ToArray()
            : [];
        var series = new List<DashboardHistoryChartSeries>();

        foreach (var valueType in ChartValueTypes.Where(selected.Contains))
        {
            var values = records
                .Where(x => x.ValueType == valueType)
                .GroupBy(x => ToBucket(
                    TimeZoneInfo.ConvertTime(x.ObservedAt, _timeZone).DateTime,
                    IsHourly(range)))
                .ToDictionary(x => x.Key, x => x.Sum(value => value.Value));
            series.Add(new DashboardHistoryChartSeries(
                valueType,
                buckets.Select(x => values.GetValueOrDefault(x.Start)).ToArray()));
        }

        return new DashboardHistoryChartSnapshot(
            buckets.Select(x => x.Label).ToArray(),
            series);
    }

    private IReadOnlyList<DashboardStatisticRecord> CreateCandidates(
        TrackingPacketSnapshot snapshot)
    {
        if (snapshot.CaptureStartedAt is not { } captureStartedAt)
        {
            return [];
        }

        var candidates = new List<DashboardStatisticRecord>();
        foreach (var sessionEvent in snapshot.SessionEvents ?? [])
        {
            if (sessionEvent.Kind != TrackingSessionEventKind.ValueGained
                || !TryMap(sessionEvent.ValueKind, out var valueType))
            {
                continue;
            }

            var characterGuid = sessionEvent.CharacterGuid
                                ?? snapshot.CurrentPlayer?.CharacterGuid;
            var server = sessionEvent.Server != AlbionServerLocation.Unknown
                ? sessionEvent.Server
                : snapshot.CurrentPlayer?.Server
                  ?? AlbionServerLocation.Unknown;
            if (characterGuid is not { } exactCharacterGuid
                || server == AlbionServerLocation.Unknown)
            {
                continue;
            }

            candidates.Add(new DashboardStatisticRecord(
                captureStartedAt,
                sessionEvent.Sequence,
                sessionEvent.ObservedAt,
                exactCharacterGuid,
                server,
                valueType,
                sessionEvent.Value));
        }

        return candidates;
    }

    private static bool TryMap(
        TrackingSessionValueKind? valueKind,
        out DashboardStatisticValueType valueType)
    {
        valueType = valueKind switch
        {
            TrackingSessionValueKind.Fame => DashboardStatisticValueType.Fame,
            TrackingSessionValueKind.Silver => DashboardStatisticValueType.Silver,
            TrackingSessionValueKind.ReSpec => DashboardStatisticValueType.ReSpec,
            TrackingSessionValueKind.FactionFame => DashboardStatisticValueType.FactionFame,
            TrackingSessionValueKind.FactionPoints => DashboardStatisticValueType.FactionPoints,
            TrackingSessionValueKind.Might => DashboardStatisticValueType.Might,
            TrackingSessionValueKind.Favor => DashboardStatisticValueType.Favor,
            _ => default
        };
        return valueKind is TrackingSessionValueKind.Fame
            or TrackingSessionValueKind.Silver
            or TrackingSessionValueKind.ReSpec
            or TrackingSessionValueKind.FactionFame
            or TrackingSessionValueKind.FactionPoints
            or TrackingSessionValueKind.Might
            or TrackingSessionValueKind.Favor;
    }

    private void CompactHourlyHistory(
        List<DashboardStatisticRecord> records)
    {
        var compacted = records
            .Where(x => IsChartValueType(x.ValueType))
            .GroupBy(x => new
            {
                x.CaptureStartedAt,
                x.CharacterGuid,
                x.Server,
                x.ValueType,
                Bucket = ToBucket(
                    TimeZoneInfo.ConvertTime(
                        x.ObservedAt,
                        _timeZone).DateTime,
                    hourly: true)
            })
            .Select(group =>
            {
                var latest = group.MaxBy(x => x.Sequence)!;
                return latest with
                {
                    Value = group.Sum(x => x.Value)
                };
            })
            .ToArray();
        records.RemoveAll(x => IsChartValueType(x.ValueType));
        records.AddRange(compacted);
    }

    private static bool IsChartValueType(
        DashboardStatisticValueType valueType)
    {
        return valueType is DashboardStatisticValueType.Fame
            or DashboardStatisticValueType.Silver
            or DashboardStatisticValueType.ReSpec
            or DashboardStatisticValueType.FactionFame
            or DashboardStatisticValueType.FactionPoints
            or DashboardStatisticValueType.Might
            or DashboardStatisticValueType.Favor;
    }

    private IReadOnlyList<ChartBucket> CreateBuckets(
        DashboardHistoryRange range,
        DateTimeOffset now,
        CultureInfo culture)
    {
        var localNow = TimeZoneInfo.ConvertTime(now, _timeZone).DateTime;
        var hourly = IsHourly(range);
        var bucketCount = range switch
        {
            DashboardHistoryRange.Hours12 => 12,
            DashboardHistoryRange.Hours24 => 24,
            DashboardHistoryRange.Days3 => 3,
            DashboardHistoryRange.Days7 => 7,
            DashboardHistoryRange.Days30 => 30,
            _ => throw new ArgumentOutOfRangeException(nameof(range), range, null)
        };
        var current = ToBucket(localNow, hourly);
        var buckets = new List<ChartBucket>(bucketCount);

        for (var index = bucketCount - 1; index >= 0; index--)
        {
            var start = hourly
                ? current.AddHours(-index)
                : current.AddDays(-index);
            buckets.Add(new ChartBucket(
                start,
                hourly
                    ? start.ToString("dd.MM HH:mm", culture)
                    : start.ToString("d", culture)));
        }

        return buckets;
    }

    private static DateTime ToBucket(DateTime value, bool hourly)
    {
        return hourly
            ? new DateTime(
                value.Year,
                value.Month,
                value.Day,
                value.Hour,
                0,
                0)
            : value.Date;
    }

    private static bool IsHourly(DashboardHistoryRange range)
    {
        return range is DashboardHistoryRange.Hours12
            or DashboardHistoryRange.Hours24;
    }

    private sealed record ChartBucket(DateTime Start, string Label);
}

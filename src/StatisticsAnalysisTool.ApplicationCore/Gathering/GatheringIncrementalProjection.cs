using System.Globalization;
using StatisticsAnalysisTool.ApplicationCore.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Gathering;

public sealed record GatheringProjectionContext(TimeZoneInfo TimeZone, CultureInfo Culture,
    Func<string, string?> Category, Func<string, GatheringMapType, string, string> MapName,
    Func<string, GatheringClusterType> ClusterType, string AllSessions, string NoData, string OtherMaps);

/// <summary>Serialized bridge over committed private row IDs, with WPF removal/change/filter ordering.</summary>
public sealed class GatheringIncrementalProjection
{
    private sealed class Source(GatheringSessionRow row) { internal GatheringSessionRow Row = row; }
    private readonly GatheringProjectionContext _context;
    private readonly Dictionary<Guid, Source> _sources = [];
    private readonly GatheringStatisticsCache<Source> _cache;
    private Guid _revision;
    private bool _invalidated = true;
    public int RebuildCount { get; private set; }
    public long UpdatedRows { get; private set; }

    public GatheringIncrementalProjection(GatheringProjectionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context with { Culture = CultureInfo.ReadOnly((CultureInfo) context.Culture.Clone()) };
        _cache = new(Entry, Local, context.MapName, context.ClusterType, () => context.NoData);
    }
    public void Invalidate() => _invalidated = true;
    private DateTime Local(long ticks) => TimeZoneInfo.ConvertTimeFromUtc(new(ticks, DateTimeKind.Utc), _context.TimeZone);
    private GatheringStatisticsEntry<Source> Entry(Source source)
    {
        var row = source.Row; var amount = unchecked(row.GainedStandardAmount + row.GainedBonusAmount + row.GainedPremiumBonusAmount);
        var cluster = row.ClusterIndex ?? string.Empty; var instance = row.InstanceName ?? string.Empty;
        return new(source, row.SessionId, row.UniqueItemName ?? string.Empty,
            GatheringStatisticsMath.Classify(row.HasBeenFished ? null : _context.Category(row.UniqueItemName ?? string.Empty), row.HasBeenFished),
            row.Timestamp, Local(row.Timestamp), default, row.GainedStandardAmount, row.GainedBonusAmount,
            row.GainedPremiumBonusAmount, amount, row.GainedFame, row.MiningProcesses, row.HasBeenFished ? 1 : row.MiningProcesses,
            GatheringStatisticsMath.RowValue(amount, row.EstimatedMarketValueInternal), row.EstimatedMarketValueInternal,
            cluster, _context.MapName(cluster, row.MapType, instance), row.MapType, instance);
    }

    public GatheringSessionStatisticsSnapshot Update(GatheringSessionHost host, DateTime nowUtc,
        GatheringTimeRangeOption? timeRange = null, GatheringChartValueType chartValue = GatheringChartValueType.ResourceAmount,
        IReadOnlySet<GatheringResourceType>? selectedChartTypes = null)
    {
        try { return UpdateCore(host, nowUtc, timeRange, chartValue, selectedChartTypes); }
        catch { _invalidated = true; throw; }
    }
    private GatheringSessionStatisticsSnapshot UpdateCore(GatheringSessionHost host, DateTime nowUtc,
        GatheringTimeRangeOption? timeRange, GatheringChartValueType chartValue, IReadOnlySet<GatheringResourceType>? selectedChartTypes)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (nowUtc.Kind != DateTimeKind.Utc) throw new ArgumentException("Gathering projection needs UTC.", nameof(nowUtc));
        var commit = host.ProjectionCommit; var current = commit.Host;
        var range = GatheringTimeBuckets.GetRange(timeRange ?? GatheringTimeBuckets.Default, Local(nowUtc.Ticks));
        var changedGeneration = _revision != commit.Revision;
        var rebuild = _invalidated || !_cache.MatchesFilter(current.SelectedSessionId, range.BucketCount, range.Unit)
            || changedGeneration && (commit.RequiresRebuild || commit.PreviousRevision != _revision);
        var rows = commit.Rows.ToDictionary(x => x.Proof.RowId);
        foreach (var id in _sources.Keys.Where(id => !rows.ContainsKey(id)).ToArray())
        { if (!rebuild) _cache.Remove(_sources[id]); _sources.Remove(id); }
        foreach (var owned in commit.Rows)
        {
            if (!_sources.TryGetValue(owned.Proof.RowId, out var source))
                _sources.Add(owned.Proof.RowId, source = new(owned.Row));
            source.Row = owned.Row;
        }
        if (rebuild)
        {
            _cache.Rebuild(commit.Rows.Select(x => _sources[x.Proof.RowId]), current.SelectedSessionId,
                range.Start, range.End, range.BucketCount, range.Unit);
            RebuildCount++; _invalidated = false;
        }
        else
        {
            if (changedGeneration)
                foreach (var id in commit.ChangedRows)
                    if (_sources.TryGetValue(id, out var source)) { _cache.Update(source); UpdatedRows++; }
            _cache.AdvanceTimeRange(range.Start, range.End);
        }
        _revision = commit.Revision;
        var overview = GatheringOverview.Create(_cache, _context.OtherMaps);
        var publicOverview = new GatheringStatisticsOverview<GatheringSessionRow>(overview.UniqueResourceTypes,
            overview.AverageResourceValue, overview.BestSingleGatheringValue, overview.GatheringDurationSeconds,
            overview.BestResource, overview.MostGatheredResourceDetails, overview.BestGatheringMap,
            overview.ResourceTypeSummaries, overview.LocationSummaries, overview.TopGatheredResources,
            overview.RecentGatherings.Select(x => GatheringSessionRecordCodec.Clone(x.Row)).ToArray());
        var buckets = GatheringTimeBuckets.Create(range, _context.Culture);
        var series = GatheringOverview.ChartOrder.Where(type => selectedChartTypes is null || selectedChartTypes.Contains(type))
            .Where(_ => buckets.Count > 0).Select(type => new GatheringChartSeries(type,
                buckets.Select(bucket => _cache.GetChartValue(type, bucket.Start, chartValue)).ToArray())).ToArray();
        var labels = current.Choices.Select(choice => new GatheringSessionLabel(choice, choice.SessionId is null
            ? _context.AllSessions : GatheringTimeBuckets.SessionLabel(Local(choice.StartedAtUtc!.Value.Ticks),
                choice.CharacterName, choice.IsActive, _context.Culture))).ToArray();
        var incomplete = current.HasIncompleteContext || commit.Rows.Any(x => !x.Row.HasBeenFished
            && _context.Category(x.Row.UniqueItemName ?? string.Empty) is null);
        return new(_cache.TotalResources, _cache.TotalGatheringProcesses, _cache.TotalValue, _cache.TotalValuePerHour,
            _cache.CreateMostGatheredResource(), _cache.CreateMostGatheredCluster(), publicOverview,
            GatheringOverview.Palette.Select(type => new GatheringCategoryStatistics(type, _cache.CreateGroupedResources(type),
                _cache.GetResourceValue(type), _cache.GetResourceValuePerHour(type))).ToArray(), range, buckets, series,
            labels, current.SelectedSessionId, current.HasSequenceGap, current.HasIncompleteIdentity, incomplete, current.Error);
    }
}

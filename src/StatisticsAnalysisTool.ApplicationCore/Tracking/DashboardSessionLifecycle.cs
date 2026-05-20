using System.Globalization;
using System.Text.Json;
using StatisticsAnalysisTool.ApplicationCore.Dashboard;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public enum DashboardLifecycleStatus { NotStarted, Ready, Faulted, Stopping, Stopped }
public sealed record DashboardSessionViewOptions(DashboardChartRangeOption? Range, DashboardContentType? Content = null,
    int Faction = 6, IReadOnlySet<int>? SelectedSeries = null);
public sealed record DashboardProjectionContext(TimeZoneInfo Zone, CultureInfo Culture)
{
    public Func<int, DashboardLootCatalogItem?>? LootItem { get; init; }
    public Func<string, string>? Translate { get; init; }
    public Func<string, string?>? AreaName { get; init; }
    public Func<string, string, string>? TranslateValue { get; init; }
    public Func<string>? CurrentLocalPlayerName { get; init; }
    public string AllSessions { get; init; } = "All Sessions";
    public DashboardMobsPresentationContext? Mobs { get; init; }
}
public sealed record DashboardLifecycleSnapshot(DashboardLifecycleStatus Status, DashboardSessionHostSnapshot Host,
    DashboardSessionStatisticsSnapshot? Statistics, DashboardMobsPresentationSnapshot? Mobs,
    DashboardUpdateScope PendingScopes, DateTime? RefreshDueAtUtc, DashboardUpdateScope LastRefreshScopes, string? Error);

/// <summary>
/// Dormant explicit-clock lifecycle. Serialized refresh/commands, concurrent
/// versioned save I/O and quiesced shutdown; no timers or production subscriptions.
/// </summary>
public sealed class DashboardSessionLifecycle
{
    private readonly DashboardSessionHost _host;
    private readonly DashboardProjectionContext _context;
    private readonly DashboardMobsPresentation? _mobs;
    private readonly DashboardMapSaveGate _mapSaves;
    private readonly DashboardRefreshSchedule _refresh = new();
    private readonly SemaphoreSlim _gate = new(1, 1);
    private DashboardSessionViewOptions _view = new(DashboardTimeBuckets.Default);
    private bool _loaded, _stopping;
    private DashboardLifecycleStatus _status;
    private string? _error;
    private string? _projectionError;
    private DashboardSessionStatisticsSnapshot? _statistics;
    private DashboardUpdateScope _lastRefresh;
    private volatile DashboardLifecycleSnapshot _current;

    public DashboardSessionLifecycle(DashboardSessionHost host, DashboardProjectionContext context, DashboardMapSaveGate? mapSaveGate = null)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host)); _context = context ?? throw new ArgumentNullException(nameof(context));
        _mobs = context.Mobs is null ? null : new(context.Mobs); _mapSaves = mapSaveGate ?? new();
        _current = new(_status, host.Current, null, null, _refresh.Pending, null, DashboardUpdateScope.None, null);
    }
    // Rich data includes nested equipment/detail arrays. Return a fully owned
    // image; stable Mobs IDs preserve identity without sharing mutable UI objects.
    public DashboardLifecycleSnapshot Current
    {
        get
        {
            var current = _current;
            var copy = JsonSerializer.Deserialize<DashboardLifecycleSnapshot>(JsonSerializer.Serialize(current,
                DashboardSessionRecordCodec.JsonOptions), DashboardSessionRecordCodec.JsonOptions)!;
            if (current.Statistics?.Economy is { } economy)
                copy = copy with { Statistics = copy.Statistics! with { Economy = copy.Statistics!.Economy! with { Values = economy.Values.Clone() } } };
            return copy;
        }
    }
    private DashboardLifecycleSnapshot Publish()
    {
        _current = new(_status, _host.Current, _statistics, _mobs?.Current, _refresh.Pending, _refresh.DueAtUtc, _lastRefresh, _error);
        return Current;
    }
    private static void Utc(DateTime nowUtc)
    { if (nowUtc.Kind != DateTimeKind.Utc) throw new ArgumentException("Dashboard lifecycle needs UTC."); }
    private void Started() { if (!_loaded) throw new InvalidOperationException("Start Dashboard lifecycle before use."); }
    private void Status()
    {
        _error = _host.Current.Error ?? _projectionError;
        if (!_stopping) _status = _error is null ? DashboardLifecycleStatus.Ready : DashboardLifecycleStatus.Faulted;
    }
    public async Task<DashboardLifecycleSnapshot> StartAsync(DateTime nowUtc, int retentionDays = 365, CancellationToken cancellationToken = default)
    {
        Utc(nowUtc); await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_stopping) return Publish();
            if (!_loaded) _loaded = await _host.LoadAsync(nowUtc, retentionDays, cancellationToken).ConfigureAwait(false);
            Status(); if (!_loaded) { _status = DashboardLifecycleStatus.Faulted; return Publish(); }
            _refresh.Mark(DashboardUpdateScope.All); Refresh(nowUtc); return Publish();
        }
        finally { _gate.Release(); }
    }
    public async Task<DashboardLifecycleSnapshot> CompleteUserDataLoadAsync(DashboardUserDataLoadIdentity identity, DateTime nowUtc,
        Action restartLiveStats, CancellationToken cancellationToken = default)
    {
        Utc(nowUtc); ArgumentNullException.ThrowIfNull(restartLiveStats);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Started(); if (_stopping) return Publish();
            if (await _host.StartAfterUserDataLoadAsync(identity, nowUtc, cancellationToken).ConfigureAwait(false)) restartLiveStats();
            _refresh.Mark(DashboardUpdateScope.All); Refresh(nowUtc); Status(); return Publish();
        }
        catch { Status(); Publish(); throw; }
        finally { _gate.Release(); }
    }

    public async Task<DashboardLifecycleSnapshot> ApplyAsync(TrackingPacketSnapshot snapshot, DateTime nowUtc,
        bool resetOnMapChange = false, string? mainTrackingCharacterName = null, CancellationToken cancellationToken = default)
    {
        Utc(nowUtc); ArgumentNullException.ThrowIfNull(snapshot); await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Started(); if (_stopping) return Publish();
            var before = _host.Current;
            var after = await _host.ApplyAsync(snapshot, nowUtc, resetOnMapChange, mainTrackingCharacterName, cancellationToken).ConfigureAwait(false);
            Status();
            var scopes = Changes(before, after); _refresh.Mark(scopes);
            if (_statistics?.Economy is { } economy && after.Files.Any(file => file.Entries
                .Skip(before.Files.FirstOrDefault(x => x.Session.Id == file.Session.Id)?.Entries.Count ?? 0).Any(x => x.ValueType == 7)))
                _statistics = _statistics with { Economy = economy with { RepairCounters = DashboardEconomyProjection.RepairCounters(after, nowUtc, _context.Zone) } };
            var rebuild = before.Files.Any(x => !after.Files.Any(y => y.Session.Id == x.Session.Id));
            var ended = before.ActiveSession is not null && after.ActiveSession is null;
            if (rebuild || ended || before.FullRefreshVersion != after.FullRefreshVersion)
            { _refresh.Mark(DashboardUpdateScope.All); Refresh(nowUtc); }
            else
            {
                if (scopes != DashboardUpdateScope.None) _refresh.Schedule(nowUtc);
                RefreshSessionChoices();
            }
            return Publish();
        }
        finally { _gate.Release(); }
    }
    private static DashboardUpdateScope Changes(DashboardSessionHostSnapshot before, DashboardSessionHostSnapshot after)
    {
        var scopes = DashboardUpdateScope.None;
        var prior = before.Files.ToDictionary(x => x.Session.Id);
        foreach (var file in after.Files)
        {
            var old = prior.GetValueOrDefault(file.Session.Id)?.Entries ?? [];
            if (old.Count > file.Entries.Count) return DashboardUpdateScope.All;
            for (var i = 0; i < file.Entries.Count; i++)
            {
                var row = file.Entries[i];
                if (i >= old.Count) scopes |= DashboardRefreshPolicy.Scope(row.ValueType);
                else if (JsonSerializer.Serialize(old[i], DashboardSessionRecordCodec.JsonOptions)
                    != JsonSerializer.Serialize(row, DashboardSessionRecordCodec.JsonOptions))
                    scopes |= DashboardRefreshPolicy.Scope(old[i].ValueType) | DashboardRefreshPolicy.Scope(row.ValueType);
            }
        }
        return scopes;
    }
    private DashboardSessionStatisticsSnapshot Project(DateTime nowUtc, DashboardUpdateScope scopes) => DashboardSessionProjection.Create(
        _host.Current, nowUtc, _context.Zone, _context.Culture, _view.Range, _view.Content, _view.Faction, _view.SelectedSeries,
        _context.AllSessions, _context.LootItem, _context.Translate, _context.AreaName, _context.TranslateValue,
        scopes.HasFlag(DashboardUpdateScope.Combat) ? _context.CurrentLocalPlayerName?.Invoke() ?? "" : "", scopes: scopes);
    private void RefreshSessionChoices()
    {
        if (_statistics is null) return;
        _statistics = _statistics with { Sessions = _host.Current.Choices.Select(choice => new DashboardSessionLabel(choice,
            choice.Session is null ? _context.AllSessions : DashboardTimeBuckets.SessionLabel(
                TimeZoneInfo.ConvertTimeFromUtc(choice.Session.StartedAtUtc, _context.Zone), choice.Session.CharacterName,
                choice.Session.EndedAtUtc is null, choice.Session.Server.ToString(), _context.Culture))).ToArray() };
    }
    private void Refresh(DateTime nowUtc)
    {
        var scopes = _refresh.Take(_view.Range is not null); if (scopes == DashboardUpdateScope.None) return;
        _lastRefresh = scopes;
        try
        {
            var next = Project(nowUtc, scopes);
            if (_statistics is { } old) next = next with
            {
                Summaries = scopes.HasFlag(DashboardUpdateScope.Summary) ? next.Summaries : old.Summaries,
                SessionTime = scopes.HasFlag(DashboardUpdateScope.Summary) ? next.SessionTime : old.SessionTime,
                Buckets = scopes.HasFlag(DashboardUpdateScope.Chart) ? next.Buckets : old.Buckets,
                Series = scopes.HasFlag(DashboardUpdateScope.Chart) ? next.Series : old.Series,
                FameRanking = scopes.HasFlag(DashboardUpdateScope.ContentRankings) ? next.FameRanking : old.FameRanking,
                SilverRanking = scopes.HasFlag(DashboardUpdateScope.ContentRankings) ? next.SilverRanking : old.SilverRanking,
                TotalFameByContent = scopes.HasFlag(DashboardUpdateScope.ContentRankings) ? next.TotalFameByContent : old.TotalFameByContent,
                TotalSilverByContent = scopes.HasFlag(DashboardUpdateScope.ContentRankings) ? next.TotalSilverByContent : old.TotalSilverByContent,
                Economy = scopes.HasFlag(DashboardUpdateScope.Economy) ? next.Economy : old.Economy,
                Loot = scopes.HasFlag(DashboardUpdateScope.Loot) ? next.Loot : old.Loot,
                LootedChests = scopes.HasFlag(DashboardUpdateScope.LootedChests) ? next.LootedChests : old.LootedChests,
                Combat = scopes.HasFlag(DashboardUpdateScope.Combat) ? next.Combat : old.Combat, Mobs = old.Mobs
            };
            if (scopes.HasFlag(DashboardUpdateScope.Mobs) && _mobs is not null)
            {
                var host = _host.Current; var range = _view.Range!;
                DateTime Local(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), _context.Zone);
                var buckets = DashboardTimeBuckets.Create(range, Local(nowUtc), _context.Culture).Select(x => x.Start).ToArray();
                var previous = buckets.Select(x => DashboardTimeBuckets.Add(x, -range.BucketCount, range.Unit)).ToArray();
                var index = new DashboardMobsIndex(Local); foreach (var file in host.Files) foreach (var row in file.Entries) index.Add(row);
                _mobs.Update(index.Get(buckets, range.Unit, host.SelectedSessionId, _view.Content),
                    index.Get(previous, range.Unit, host.SelectedSessionId, _view.Content), DashboardTimeBuckets.RangeHours(range.BucketCount, range.Unit));
                next = next with { Mobs = _mobs.Current!.Statistics };
            }
            _statistics = next; _projectionError = null; _error = _host.Current.Error;
            if (!_stopping) _status = _error is null ? DashboardLifecycleStatus.Ready : DashboardLifecycleStatus.Faulted;
        }
        catch (Exception ex)
        {
            _statistics = null; _refresh.Mark(DashboardUpdateScope.All); _projectionError = _error = ex.Message;
            if (!_stopping) _status = DashboardLifecycleStatus.Faulted;
        }
    }
    public async Task<DashboardLifecycleSnapshot> RefreshAsync(DateTime nowUtc, bool force = false, bool chartOnly = false,
        CancellationToken cancellationToken = default)
    {
        Utc(nowUtc); await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Started(); if (_stopping) return Publish();
            if (force || chartOnly) { _refresh.Mark(chartOnly ? DashboardUpdateScope.Chart : DashboardUpdateScope.All); Refresh(nowUtc); }
            else if (_refresh.IsDue(nowUtc)) Refresh(nowUtc);
            return Publish();
        }
        finally { _gate.Release(); }
    }
    public async Task<DashboardLifecycleSnapshot> ScheduleRefreshAsync(DateTime nowUtc, CancellationToken cancellationToken = default)
    {
        Utc(nowUtc); await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try { Started(); if (!_stopping) _refresh.Schedule(nowUtc); return Publish(); }
        finally { _gate.Release(); }
    }
    public async Task<DashboardLifecycleSnapshot> ConfigureAsync(DashboardSessionViewOptions view, DateTime nowUtc,
        bool chartOnly = false, CancellationToken cancellationToken = default)
    {
        Utc(nowUtc); ArgumentNullException.ThrowIfNull(view); await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Started(); if (_stopping) return Publish();
            chartOnly &= _view.Range == view.Range && _view.Content == view.Content && _view.Faction == view.Faction;
            _view = view with { SelectedSeries = view.SelectedSeries?.ToHashSet() };
            _refresh.Mark(chartOnly ? DashboardUpdateScope.Chart : DashboardUpdateScope.All); Refresh(nowUtc); return Publish();
        }
        finally { _gate.Release(); }
    }
    public async Task<DashboardLifecycleSnapshot> HeartbeatAsync(DateTime nowUtc, CancellationToken cancellationToken = default)
    {
        Utc(nowUtc); await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Started(); if (!_stopping && _statistics is not null && _view.Range is not null)
                _statistics = _statistics with { SessionTime = DashboardSessionProjection.SessionTime(_host.Current, nowUtc, _context.Zone, _view.Range) };
            return Publish();
        }
        finally { _gate.Release(); }
    }
    public Task<bool> SaveAsync(CancellationToken cancellationToken = default) => Save(null, false, true, cancellationToken);
    // Caller invokes after the main-character-gated map callbacks. No packet
    // receipt invents this global product callback ordering.
    public Task<bool> MapChangedAsync(DateTime nowUtc, bool allowedByMainCharacter = true, CancellationToken cancellationToken = default)
    { Utc(nowUtc); return Save(nowUtc, false, allowedByMainCharacter, cancellationToken); }
    public Task<bool> StopAsync(CancellationToken cancellationToken = default) => Save(null, true, true, cancellationToken);
    public async Task QuiesceAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try { Started(); if (_status != DashboardLifecycleStatus.Stopped) BeginStopping(); }
        finally { _gate.Release(); }
    }
    private void BeginStopping()
    { _stopping = true; _status = DashboardLifecycleStatus.Stopping; _refresh.Cancel(); Publish(); }
    private async Task<bool> Save(DateTime? mapTimeUtc, bool stop, bool allowed, CancellationToken cancellationToken)
    {
        Task<bool> pending;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Started(); if (_status == DashboardLifecycleStatus.Stopped) return stop;
            if (_stopping && !stop || !allowed || mapTimeUtc.HasValue && !_mapSaves.Reserve(mapTimeUtc.Value)) return false;
            if (stop) BeginStopping();
            pending = _host.SaveAsync(cancellationToken);
        }
        finally { _gate.Release(); }
        bool saved;
        try { saved = await pending.ConfigureAwait(false); }
        catch (Exception ex)
        {
            await _gate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
            try { _error = ex.Message; if (!_stopping) _status = DashboardLifecycleStatus.Faulted; Publish(); }
            finally { _gate.Release(); }
            throw;
        }
        await _gate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try { Status(); if (stop) _status = saved ? DashboardLifecycleStatus.Stopped : DashboardLifecycleStatus.Stopping; Publish(); return saved; }
        finally { _gate.Release(); }
    }
    public Task<bool> SelectAsync(Guid? sessionId, DateTime nowUtc, CancellationToken cancellationToken = default)
        => Command(() => _host.SelectAsync(sessionId, cancellationToken), nowUtc, cancellationToken);
    public Task<bool> ResetAsync(DateTime nowUtc, CancellationToken cancellationToken = default)
        => Command(() => _host.ResetAsync(nowUtc, cancellationToken), nowUtc, cancellationToken);
    public Task<bool> DeleteAsync(Guid sessionId, DateTime nowUtc, CancellationToken cancellationToken = default)
        => Command(() => _host.DeleteAsync(sessionId, cancellationToken), nowUtc, cancellationToken);
    public Task<bool> EndAsync(DateTime nowUtc, CancellationToken cancellationToken = default)
        => Command(() => _host.EndAsync(nowUtc, cancellationToken), nowUtc, cancellationToken);
    private async Task<bool> Command(Func<Task<bool>> action, DateTime nowUtc, CancellationToken cancellationToken)
    {
        Utc(nowUtc); await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Started(); if (_stopping) return false;
            var result = await action().ConfigureAwait(false); Status();
            if (result) { _refresh.Mark(DashboardUpdateScope.All); Refresh(nowUtc); } Publish(); return result;
        }
        finally { _gate.Release(); }
    }
    public async Task<DashboardLifecycleSnapshot> MobsAsync(string? search, string? type, string? faction,
        bool refreshLocalization = false, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Started(); if (_stopping || _mobs is null) return Publish();
            _mobs.SetFilters(search, type, faction); if (refreshLocalization) _mobs.RefreshLocalization();
            if (_statistics is not null) _statistics = _statistics with { Mobs = _mobs.Current?.Statistics }; return Publish();
        }
        finally { _gate.Release(); }
    }
    public async Task<DashboardLifecycleSnapshot> MobRowAsync(Guid id, bool? expanded = null, bool select = false,
        DashboardMobDetailGroup? details = null, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Started(); if (_stopping || _mobs is null) return Publish();
            if (expanded.HasValue) _mobs.Expand(id, expanded.Value); if (select) _mobs.Select(id);
            if (details.HasValue) _mobs.Details(id, details.Value); return Publish();
        }
        finally { _gate.Release(); }
    }
}

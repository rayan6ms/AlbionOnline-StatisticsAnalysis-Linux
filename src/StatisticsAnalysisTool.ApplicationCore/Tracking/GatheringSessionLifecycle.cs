using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Gathering;
using StatisticsAnalysisTool.ApplicationCore.Items;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public enum GatheringLifecycleStatus { NotStarted, WaitingForCatalog, WaitingForPriceBaseline, Ready, Stopping, Stopped, Faulted }
public sealed record GatheringLifecycleSnapshot(GatheringLifecycleStatus Status, GatheringSessionHostSnapshot Host,
    GatheringSessionStatisticsSnapshot? Statistics, string? Error);

/// <summary>
/// Dormant isolated lifecycle: one gate owns ingestion, commands, projection and save/stop.
/// Callbacks are explicit; there is no autonomous timer, production subscription or path discovery.
/// </summary>
public sealed class GatheringSessionLifecycle
{
    private readonly Func<GatheringItemCatalog?> _catalogProvider;
    private GatheringItemCatalog? _catalog;
    private readonly GatheringSessionHost _host;
    private readonly GatheringIncrementalProjection _projection;
    private readonly GatheringMapSaveGate _mapSaves;
    private readonly CurrentGatheringPriceTimeline? _currentPriceTimeline;
    private readonly ICurrentGatheringPriceTimelineStore? _timelineStore;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _loaded;
    private bool _timelineLoaded;
    private bool _stopping;
    private GatheringLifecycleStatus _status;
    private string? _error;
    private string? _timelineError;
    private GatheringSessionStatisticsSnapshot? _statistics;
    private volatile GatheringLifecycleSnapshot _current;
    public GatheringSessionLifecycle(IGatheringSessionRecordStore store, Func<GatheringItemCatalog?> catalogProvider,
        Func<string, string?> worldType, GatheringProjectionContext projection, GatheringMapSaveGate? mapSaveGate = null,
        Func<TrackingCharacterLifecycleEvent, bool?>? mapTrackingAllowed = null,
        CurrentGatheringPriceTimeline? currentPriceTimeline = null,
        ICurrentGatheringPriceTimelineStore? timelineStore = null)
    {
        _catalogProvider = catalogProvider ?? throw new ArgumentNullException(nameof(catalogProvider));
        if (timelineStore is not null && currentPriceTimeline is null)
            throw new ArgumentException("A timeline store requires a bound current price timeline.", nameof(timelineStore));
        if (currentPriceTimeline is not null)
        {
            if (currentPriceTimeline.Server != (store ?? throw new ArgumentNullException(nameof(store))).Server)
                throw new ArgumentException("The current price timeline must belong to this server.", nameof(currentPriceTimeline));
            if (timelineStore is not null && timelineStore.Scope != currentPriceTimeline.Scope)
                throw new ArgumentException("The timeline store must share the timeline's isolated server scope.", nameof(timelineStore));
        }
        _currentPriceTimeline = currentPriceTimeline;
        _timelineStore = timelineStore;
        _host = new(store, index => _catalog?.Resolve(index), worldType,
            resolveOriginalItemName: name => _catalog?.Resolve(name)?.UniqueName, mapTrackingAllowed: mapTrackingAllowed,
            currentPriceProvider: currentPriceTimeline);
        _projection = new(projection with { Category = name => _catalog?.Category(name) });
        _mapSaves = mapSaveGate ?? new();
        _current = new(GatheringLifecycleStatus.NotStarted, _host.Current, null, null);
    }
    public GatheringLifecycleSnapshot Current
    {
        get
        {
            var current = _current;
            return current with { Host = current.Host with { Rows = current.Host.Rows.Select(GatheringSessionRecordCodec.Clone).ToArray(),
                Choices = current.Host.Choices.ToArray() }, Statistics = current.Statistics is { } stats ? Clone(stats) : null };
        }
    }
    private static GatheringSessionStatisticsSnapshot Clone(GatheringSessionStatisticsSnapshot stats) => stats with
    {
        Overview = stats.Overview with { RecentGatherings = stats.Overview.RecentGatherings.Select(GatheringSessionRecordCodec.Clone).ToArray(),
            ResourceTypeSummaries = stats.Overview.ResourceTypeSummaries.ToArray(), LocationSummaries = stats.Overview.LocationSummaries.ToArray(),
            TopGatheredResources = stats.Overview.TopGatheredResources.ToArray() },
        Categories = stats.Categories.Select(x => x with { Resources = x.Resources.ToArray() }).ToArray(), Buckets = stats.Buckets.ToArray(),
        Series = stats.Series.Select(x => x with { Values = x.Values.ToArray() }).ToArray(), Sessions = stats.Sessions.ToArray()
    };
    private GatheringLifecycleSnapshot Publish() { _current = new(_status, _host.Current, _statistics, _error); return Current; }
    private static void RequireUtc(DateTime nowUtc) { if (nowUtc.Kind != DateTimeKind.Utc) throw new ArgumentException("Gathering lifecycle needs UTC."); }
    internal GatheringIncrementalProjection Projection => _projection;
    private bool ReadyCatalog()
    {
        var next = _catalogProvider();
        if (next?.IsReady != true) { _catalog = null; _status = GatheringLifecycleStatus.WaitingForCatalog; return false; }
        if (!ReferenceEquals(next, _catalog)) { _catalog = next; _projection.Invalidate(); }
        return true;
    }
    public async Task<GatheringLifecycleSnapshot> StartAsync(DateTime nowUtc, GatheringPriceBaseline? baseline = null,
        CancellationToken cancellationToken = default)
    {
        RequireUtc(nowUtc);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_stopping) return Publish();
            if (!ReadyCatalog()) return Publish();
            if (_currentPriceTimeline is not null)
            {
                if (baseline is not null)
                    throw new InvalidOperationException("Legacy price baselines cannot seed a lifecycle bound to a current witnessed price timeline.");
                if (_timelineStore is not null && !_timelineLoaded)
                {
                    if (_currentPriceTimeline.IsFresh)
                    {
                        var loaded = await _timelineStore.LoadAsync(cancellationToken).ConfigureAwait(false);
                        if (loaded.Error is not null)
                        { _timelineError = loaded.Error; _error = loaded.Error; _status = GatheringLifecycleStatus.Faulted; return Publish(); }
                        if (loaded.Recovery is not null)
                        {
                            try { await _currentPriceTimeline.RestoreRecoveryAsync(loaded.Recovery, cancellationToken).ConfigureAwait(false); }
                            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
                            { _timelineError = ex.Message; _error = ex.Message; _status = GatheringLifecycleStatus.Faulted; return Publish(); }
                        }
                    }
                    _timelineLoaded = true;
                }
            }
            if (!_loaded)
            {
                _loaded = await _host.LoadAsync(nowUtc, cancellationToken).ConfigureAwait(false);
                if (!_loaded) { _status = GatheringLifecycleStatus.Faulted; _error = _host.Current.Error; return Publish(); }
            }
            if (baseline is not null && _host.ReplayState.Prices.BaselineCaptureStartedAt is null)
            {
                if (!await _host.SeedPricesAsync(baseline, cancellationToken).ConfigureAwait(false))
                { _status = GatheringLifecycleStatus.Faulted; _error = _host.Current.Error; return Publish(); }
            }
            _timelineError = null;
            UpdateStatus();
            Refresh(nowUtc); return Current;
        }
        finally { _gate.Release(); }
    }
    private bool HasPriceBaseline() => _currentPriceTimeline is not null
        ? !_currentPriceTimeline.Checkpoint.RequiresRecovery
        : _host.ReplayState.Prices.BaselineCaptureStartedAt is not null && !_host.ReplayState.Prices.IsIncomplete;
    public async Task<GatheringLifecycleSnapshot> ApplyAsync(TrackingPacketSnapshot snapshot, DateTime nowUtc,
        bool gatheringActive = true, string? mainTrackingCharacterName = null, CancellationToken cancellationToken = default)
    {
        RequireUtc(nowUtc);
        ArgumentNullException.ThrowIfNull(snapshot);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!_loaded && _status == GatheringLifecycleStatus.WaitingForCatalog) return Publish();
            RequireStarted(); if (_stopping) return Publish();
            if (!ReadyCatalog()) return Publish();
            if (_currentPriceTimeline is not null)
            {
                if (_currentPriceTimeline.Checkpoint.RequiresRecovery)
                {
                    _timelineError = "The current price timeline requires recovery.";
                    _status = GatheringLifecycleStatus.Faulted;
                    Refresh(nowUtc); return Current;
                }
                if (_currentPriceTimeline.Checkpoint.CaptureStartedAt is null
                    && _currentPriceTimeline.SeedCaptureStartedAt is { } seed
                    && snapshot.CaptureStartedAt is { } incoming && incoming < seed)
                { _status = GatheringLifecycleStatus.WaitingForPriceBaseline; return Publish(); }
                try { await _currentPriceTimeline.AcquireAsync(snapshot, cancellationToken).ConfigureAwait(false); }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    if (_timelineStore is not null)
                    {
                        try { await PersistTimelineAsync(CancellationToken.None).ConfigureAwait(false); }
                        catch { }
                    }
                    if (_currentPriceTimeline.Checkpoint.RequiresRecovery)
                    {
                        _timelineError = ex.Message;
                        _status = GatheringLifecycleStatus.Faulted;
                        Refresh(nowUtc);
                    }
                    throw;
                }
                if (_timelineStore is not null)
                {
                    var persisted = await PersistTimelineAsync(cancellationToken).ConfigureAwait(false);
                    if (!persisted.Succeeded)
                    {
                        _timelineError = persisted.Error;
                        _status = GatheringLifecycleStatus.Faulted;
                        Refresh(nowUtc); return Current;
                    }
                }
                _timelineError = null;
                await _host.ApplyAsync(snapshot, gatheringActive, mainTrackingCharacterName, cancellationToken).ConfigureAwait(false);
                UpdateStatus();
                Refresh(nowUtc); return Current;
            }
            if (!HasPriceBaseline() || _host.ReplayState.Prices.CaptureStartedAt is null
                && _host.ReplayState.Prices.BaselineCaptureStartedAt != snapshot.CaptureStartedAt)
            { _status = GatheringLifecycleStatus.WaitingForPriceBaseline; return Publish(); }
            await _host.ApplyAsync(snapshot, gatheringActive, mainTrackingCharacterName, cancellationToken).ConfigureAwait(false);
            UpdateStatus();
            Refresh(nowUtc); return Current;
        }
        finally { _gate.Release(); }
    }
    public Task<bool> SaveAsync(DateTime nowUtc, CancellationToken cancellationToken = default)
        => Save(nowUtc, GatheringSaveReason.Manual, true, cancellationToken);
    public Task<bool> MapChangedAsync(DateTime nowUtc, bool allowedByMainCharacter = true, CancellationToken cancellationToken = default)
        => Save(nowUtc, GatheringSaveReason.MapCallback, allowedByMainCharacter, cancellationToken);
    private async Task<bool> Save(DateTime nowUtc, GatheringSaveReason reason, bool allowed, CancellationToken cancellationToken)
    {
        RequireUtc(nowUtc);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            RequireStarted(); if (_stopping || !allowed) return false;
            if (reason == GatheringSaveReason.MapCallback && !_mapSaves.Reserve(nowUtc)) return false;
            if (_currentPriceTimeline is not null && _timelineStore is not null)
            {
                var persisted = await PersistTimelineAsync(cancellationToken).ConfigureAwait(false);
                if (!persisted.Succeeded)
                {
                    _timelineError = persisted.Error;
                    UpdateStatus(); Refresh(nowUtc); return false;
                }
                _timelineError = null;
            }
            var saved = await _host.SaveImageAsync(nowUtc, reason, cancellationToken).ConfigureAwait(false);
            UpdateStatus();
            Refresh(nowUtc); return saved;
        }
        finally { _gate.Release(); }
    }
    public async Task QuiesceAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            RequireStarted();
            if (_status != GatheringLifecycleStatus.Stopped) BeginStopping();
            if (_currentPriceTimeline is not null)
                await _currentPriceTimeline.QuiesceAsync(cancellationToken).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }
    private void BeginStopping()
    { _stopping = true; _status = GatheringLifecycleStatus.Stopping; Publish(); }
    public async Task<bool> StopAsync(DateTime nowUtc, CancellationToken cancellationToken = default)
    {
        RequireUtc(nowUtc);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            RequireStarted(); if (_status == GatheringLifecycleStatus.Stopped) return true;
            BeginStopping();
            if (_currentPriceTimeline is not null)
                await _currentPriceTimeline.QuiesceAsync(cancellationToken).ConfigureAwait(false);
            var timelineSaved = true;
            if (_currentPriceTimeline is not null && _timelineStore is not null)
            {
                var persisted = await PersistTimelineAsync(cancellationToken).ConfigureAwait(false);
                timelineSaved = persisted.Succeeded;
                _timelineError = persisted.Succeeded ? null : persisted.Error;
            }
            var hostSaved = await _host.SaveImageAsync(nowUtc, GatheringSaveReason.Shutdown, cancellationToken).ConfigureAwait(false);
            var saved = timelineSaved && hostSaved;
            _status = saved ? GatheringLifecycleStatus.Stopped : GatheringLifecycleStatus.Stopping;
            Refresh(nowUtc); return saved;
        }
        finally { _gate.Release(); }
    }
    private async Task<CurrentGatheringPriceTimelineStoreWriteResult> PersistTimelineAsync(CancellationToken cancellationToken)
    {
        var recovery = await _currentPriceTimeline!.CaptureRecoveryAsync(cancellationToken).ConfigureAwait(false);
        return await _timelineStore!.SaveAsync(recovery, cancellationToken).ConfigureAwait(false);
    }
    public async Task<bool> SelectAsync(Guid? sessionId, DateTime nowUtc, CancellationToken cancellationToken = default)
        => await Command(() => _host.SelectAsync(sessionId, cancellationToken), nowUtc, cancellationToken).ConfigureAwait(false);
    public async Task<bool> ResetAsync(DateTime nowUtc, CancellationToken cancellationToken = default)
        => await Command(() => _host.ResetAsync(nowUtc, cancellationToken), nowUtc, cancellationToken).ConfigureAwait(false);
    public async Task<bool> DeleteAsync(Guid sessionId, DateTime nowUtc, CancellationToken cancellationToken = default)
        => await Command(() => _host.DeleteAsync(sessionId, nowUtc, cancellationToken), nowUtc, cancellationToken).ConfigureAwait(false);
    private async Task<bool> Command(Func<Task<bool>> action, DateTime nowUtc, CancellationToken cancellationToken)
    {
        RequireUtc(nowUtc);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            RequireStarted(); if (_stopping) return false;
            var result = await action().ConfigureAwait(false); UpdateStatus(); Refresh(nowUtc); return result;
        }
        finally { _gate.Release(); }
    }
    public async Task<GatheringLifecycleSnapshot> RefreshAsync(DateTime nowUtc, CancellationToken cancellationToken = default)
    {
        RequireUtc(nowUtc);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try { RequireStarted(); if (!_stopping && ReadyCatalog()) { UpdateStatus(); Refresh(nowUtc); } return Publish(); }
        finally { _gate.Release(); }
    }
    private void Refresh(DateTime nowUtc)
    {
        _error = _timelineError ?? _host.Current.Error;
        try { _statistics = _projection.Update(_host, nowUtc); }
        catch (Exception ex)
        {
            // History may already be durable. Never pair that generation with stale statistics.
            _statistics = null; _error = ex.Message;
            if (!_stopping) _status = GatheringLifecycleStatus.Faulted;
        }
        Publish();
    }
    private void UpdateStatus() => _status = _timelineError is not null || _host.Current.Error is not null ? GatheringLifecycleStatus.Faulted
        : _catalog is null ? GatheringLifecycleStatus.WaitingForCatalog
        : HasPriceBaseline() ? GatheringLifecycleStatus.Ready : GatheringLifecycleStatus.WaitingForPriceBaseline;
    private void RequireStarted() { if (!_loaded) throw new InvalidOperationException("Start Gathering lifecycle before use."); }
}

using StatisticsAnalysisTool.ApplicationCore.GameData;

namespace StatisticsAnalysisTool.ApplicationCore.Dungeons;

/// <summary>
/// Dormant serialized lifecycle boundary over CurrentDungeonSessionHost and
/// CurrentDungeonStore. Mirrors WPF auto-save after each completed run,
/// 2-year retention save-back on startup load, prepared shutdown snapshots,
/// quiescence, and retryable stop semantics for GlobalSaveCoordinator and
/// ServerUserDataTransitionCoordinator.
/// </summary>
public sealed class CurrentDungeonSessionLifecycle
{
    public const string DefaultFileName = "DungeonRuns.json";

    private readonly CurrentDungeonSessionHost _host;
    private readonly CurrentDungeonStore _store;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _quiesced;
    private bool _stopped;

    public CurrentDungeonSessionLifecycle(
        CurrentDungeonStore store,
        CurrentDungeonSessionHost? host = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        _host = host ?? new CurrentDungeonSessionHost();
    }

    public CurrentDungeonStore Store => _store;
    public bool IsQuiesced => Volatile.Read(ref _quiesced);
    public bool IsStopped => Volatile.Read(ref _stopped);

    public async Task<CurrentDungeonLoadResult> StartupLoadAsync(
        DateTime retentionUtcNow,
        CancellationToken cancellationToken = default)
    {
        RequireUtc(retentionUtcNow);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfQuiesced();
            var result = _store.Load(retentionUtcNow);
            if (result.Status is CurrentDungeonLoadStatus.Loaded
                or CurrentDungeonLoadStatus.RecoveredTemporaryFile)
            {
                _host.LoadHistory(result.Runs);
                if (result.ExpiredCount > 0)
                {
                    _store.Save(_host.GetCompletedRunsForSave());
                }
            }
            else if (result.Status == CurrentDungeonLoadStatus.Missing)
            {
                _host.LoadHistory([]);
            }

            return result;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<CurrentDungeonClusterTransitionResult> EnterClusterAsync(
        CurrentDungeonClusterTransition transition,
        MistsCatalog? mistsCatalog = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(transition);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfQuiesced();
            var result = _host.EnterCluster(transition, mistsCatalog);
            if (result.CompletedRunCount > 0)
            {
                _store.Save(_host.GetCompletedRunsForSave());
            }

            return result;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<int> ApplyTrackingStateAsync(
        bool isTrackingActive,
        DateTime utcNow,
        CancellationToken cancellationToken = default)
    {
        RequireUtc(utcNow);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfQuiesced();
            var completed = _host.ApplyTrackingState(isTrackingActive, utcNow);
            if (completed > 0)
            {
                _store.Save(_host.GetCompletedRunsForSave());
            }

            return completed;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<T> MutateAsync<T>(
        Func<CurrentDungeonSessionHost, T> operation,
        bool saveAfter = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(operation);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfQuiesced();
            var result = operation(_host);
            if (saveAfter)
            {
                _store.Save(_host.GetCompletedRunsForSave());
            }

            return result;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<CurrentDungeonRunRecord>>
        GetRunsSnapshotAsync(
            DateTime? utcNow = null,
            CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return _host.GetRunsSnapshot(utcNow);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<bool> SaveAsync(
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var status = _store.Save(_host.GetCompletedRunsForSave());
            return status is CurrentDungeonSaveStatus.Saved
                or CurrentDungeonSaveStatus.Unchanged;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task QuiesceAsync(
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!_quiesced)
            {
                _host.PrepareShutdownSaveSnapshot();
                Volatile.Write(ref _quiesced, true);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<bool> StopAsync(
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!_quiesced)
            {
                _host.PrepareShutdownSaveSnapshot();
                Volatile.Write(ref _quiesced, true);
            }

            if (_stopped)
            {
                return true;
            }

            var status = _store.Save(_host.GetCompletedRunsForSave());
            var ok = status is CurrentDungeonSaveStatus.Saved
                or CurrentDungeonSaveStatus.Unchanged;
            if (ok)
            {
                Volatile.Write(ref _stopped, true);
            }

            return ok;
        }
        finally
        {
            _gate.Release();
        }
    }

    private void ThrowIfQuiesced()
    {
        if (_quiesced)
        {
            throw new InvalidOperationException(
                "CurrentDungeonSessionLifecycle has been quiesced.");
        }
    }

    private static void RequireUtc(DateTime utcNow)
    {
        if (utcNow.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException(
                "CurrentDungeonSessionLifecycle requires an explicit UTC clock.",
                nameof(utcNow));
        }
    }
}

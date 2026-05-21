using StatisticsAnalysisTool.ApplicationCore.Dungeons;

namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public enum GlobalSaveStatus { NotStarted, Running, Done, Stopping, Stopped }
public enum GlobalSaveOutcome { Completed, Suppressed, KeyNotFoundHandled, UserDataUnavailable }

public sealed record GlobalSaveParticipant(
    Func<DateTime, CancellationToken, Task> Save,
    Func<CancellationToken, Task> Quiesce,
    Func<DateTime, CancellationToken, Task> Stop);

public sealed record GlobalSaveServices(
    Func<CancellationToken, Task> SaveSettings,
    Func<bool> IsUserDataAvailable,
    Func<CancellationToken, Task> SaveFavorites,
    Action NotifySaved,
    Action<KeyNotFoundException> LogMissingService);

/// <summary>
/// Dormant coordinator with explicit participants and clocks. Ordinary critical
/// saves suppress overlap; direct user-data saves bypass that suppression as in
/// the server-switch source. Shutdown quiesces, drains, then retries final saves.
/// No production paths, subscriptions, timers or cross-feature transaction.
/// </summary>
public sealed class GlobalSaveCoordinator
{
    private readonly Dictionary<TrackingSaveFeature, GlobalSaveParticipant> _participants;
    private readonly GlobalSaveServices _services;
    private readonly GlobalMapSaveGate _mapSaves;
    private readonly object _sync = new();
    private readonly HashSet<Task> _pending = [];
    private readonly HashSet<Task> _writes = [];
    private Task<GlobalSaveOutcome>? _critical;
    private Task<GlobalSaveOutcome>? _stop;
    private bool _stopping;
    private GlobalSaveStatus _status;

    public GlobalSaveCoordinator(IReadOnlyDictionary<TrackingSaveFeature, GlobalSaveParticipant> participants, GlobalSaveServices services,
        GlobalMapSaveGate? mapSaves = null)
    {
        GlobalSaveFanOut.RequireComplete(participants);
        ArgumentNullException.ThrowIfNull(services);
        if (participants.Values.Any(x => x.Save is null || x.Quiesce is null || x.Stop is null)
            || services.SaveSettings is null || services.IsUserDataAvailable is null || services.SaveFavorites is null
            || services.NotifySaved is null || services.LogMissingService is null)
            throw new ArgumentException("All save and lifecycle callbacks must be explicit.");
        _participants = participants.ToDictionary(); _services = services; _mapSaves = mapSaves ?? new();
    }

    public GlobalSaveStatus Status { get { lock (_sync) return _status; } }

    public Task<GlobalSaveOutcome> SaveAsync(DateTime nowUtc, CancellationToken cancellationToken = default)
        => Begin(nowUtc, critical: true, cancellationToken);

    public Task<GlobalSaveOutcome> SaveUserDataAsync(DateTime nowUtc, CancellationToken cancellationToken = default)
        => Begin(nowUtc, critical: false, cancellationToken);

    // Invoke after the source main-character-gated cluster callbacks. Per-feature
    // MapChangedAsync methods are not invoked again or independently rate limited.
    public Task<GlobalSaveOutcome> MapChangedAsync(DateTime nowUtc, bool allowedByMainCharacter = true,
        CancellationToken cancellationToken = default)
    {
        RequireUtc(nowUtc);
        if (!allowedByMainCharacter || !_mapSaves.Reserve(nowUtc)) return Task.FromResult(GlobalSaveOutcome.Suppressed);
        return SaveAsync(nowUtc, cancellationToken);
    }

    private Task<GlobalSaveOutcome> Begin(DateTime nowUtc, bool critical, CancellationToken cancellationToken)
    {
        RequireUtc(nowUtc);
        TaskCompletionSource<GlobalSaveOutcome> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_sync)
        {
            // WPF's check/set is unprotected. The isolated coordinator makes
            // admission atomic and retains accepted tasks for shutdown draining.
            if (_stopping || critical && _critical is not null) return Task.FromResult(GlobalSaveOutcome.Suppressed);
            _pending.Add(completion.Task);
            if (critical) { _critical = completion.Task; _status = GlobalSaveStatus.Running; }
        }
        _ = CompleteAsync(completion, nowUtc, critical, cancellationToken);
        return completion.Task;
    }

    private async Task CompleteAsync(TaskCompletionSource<GlobalSaveOutcome> completion, DateTime nowUtc, bool critical, CancellationToken token)
    {
        GlobalSaveOutcome outcome = default;
        Exception? failure = null;
        try
        {
            if (critical) outcome = await CriticalAsync(nowUtc, stop: false, token).ConfigureAwait(false);
            else outcome = await UserDataAsync(nowUtc, stop: false, token).ConfigureAwait(false)
                ? GlobalSaveOutcome.Completed : GlobalSaveOutcome.UserDataUnavailable;
        }
        catch (Exception ex) { failure = ex; }
        lock (_sync)
        {
            _pending.Remove(completion.Task);
            if (critical) { _critical = null; if (!_stopping) _status = GlobalSaveStatus.Done; }
            Finish(completion, outcome, failure);
        }
    }

    private async Task<GlobalSaveOutcome> CriticalAsync(DateTime nowUtc, bool stop, CancellationToken token)
    {
        try
        {
            await GlobalSaveFanOut.RunAsync(() => Track(Task.Run(() => _services.SaveSettings(token))),
                () => UserDataAsync(nowUtc, stop, token)).ConfigureAwait(false);
            _services.NotifySaved(); // Source initiates a notification without awaiting its delivery.
            return GlobalSaveOutcome.Completed;
        }
        catch (KeyNotFoundException ex)
        {
            _services.LogMissingService(ex);
            return GlobalSaveOutcome.KeyNotFoundHandled;
        }
    }

    private async Task<bool> UserDataAsync(DateTime nowUtc, bool stop, CancellationToken token)
    {
        if (!_services.IsUserDataAvailable()) return false;
        await GlobalSaveFanOut.RunAsync(
            () => GlobalSaveFanOut.SaveTrackingAsync(_participants.ToDictionary(x => x.Key,
                x => (Func<Task>)(() => Track(stop ? x.Value.Stop(nowUtc, token) : x.Value.Save(nowUtc, token))))),
            () => Track(Task.Run(() => _services.SaveFavorites(token)))).ConfigureAwait(false);
        return true;
    }

    public Task<GlobalSaveOutcome> StopAsync(DateTime nowUtc, CancellationToken cancellationToken = default)
    {
        RequireUtc(nowUtc);
        cancellationToken.ThrowIfCancellationRequested();
        TaskCompletionSource<GlobalSaveOutcome> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task[] pending;
        lock (_sync)
        {
            if (_status == GlobalSaveStatus.Stopped) return Task.FromResult(GlobalSaveOutcome.Completed);
            if (_stop is not null) return _stop;
            _stopping = true; _status = GlobalSaveStatus.Stopping;
            pending = _pending.ToArray(); _stop = completion.Task;
        }
        _ = CompleteStopAsync(completion, pending, nowUtc, cancellationToken);
        return completion.Task;
    }

    private async Task CompleteStopAsync(TaskCompletionSource<GlobalSaveOutcome> completion, Task[] pending, DateTime nowUtc, CancellationToken token)
    {
        GlobalSaveOutcome outcome = default;
        Exception? failure = null;
        try
        {
            // Offer every participant quiescence even if one callback throws
            // synchronously. Save fan-out retains the distinct WPF rule above.
            await Task.WhenAll(GlobalSaveFanOut.TrackingOrder.Select(QuiesceAsync)).ConfigureAwait(false);
            await DrainAsync(pending, token).ConfigureAwait(false);
            // An earlier synchronous invocation failure can leave already
            // invoked writes outside WPF's WhenAll. Retain and drain them too.
            Task[] writes;
            lock (_sync) writes = _writes.ToArray();
            await DrainAsync(writes, token).ConfigureAwait(false);
            outcome = await CriticalAsync(nowUtc, stop: true, token).ConfigureAwait(false);
        }
        catch (Exception ex) { failure = ex; }
        lock (_sync)
        {
            _status = failure is null && outcome == GlobalSaveOutcome.Completed ? GlobalSaveStatus.Stopped : GlobalSaveStatus.Stopping;
            _stop = null; Finish(completion, outcome, failure);
        }

        async Task QuiesceAsync(TrackingSaveFeature feature)
            => await _participants[feature].Quiesce(CancellationToken.None).ConfigureAwait(false);
    }

    private Task Track(Task task)
    {
        if (task is null) return null!; // Preserve WhenAll's source rejection after invocation.
        lock (_sync) _writes.Add(task);
        _ = ObserveAsync(task);
        return task;
    }

    private async Task ObserveAsync(Task task)
    {
        try { await task.ConfigureAwait(false); }
        catch (Exception) { /* The original task is still returned to its caller. */ }
        finally { lock (_sync) _writes.Remove(task); }
    }

    private static async Task DrainAsync(Task[] tasks, CancellationToken token)
    {
        try { await Task.WhenAll(tasks).WaitAsync(token).ConfigureAwait(false); }
        catch (Exception) when (!token.IsCancellationRequested) { /* Final save retries prior failures; their callers retain the faults. */ }
    }

    private static void Finish(TaskCompletionSource<GlobalSaveOutcome> completion, GlobalSaveOutcome outcome, Exception? failure)
    {
        if (failure is OperationCanceledException cancelled) completion.TrySetCanceled(cancelled.CancellationToken);
        else if (failure is not null) completion.TrySetException(failure);
        else completion.TrySetResult(outcome);
    }

    private static void RequireUtc(DateTime nowUtc)
    { if (nowUtc.Kind != DateTimeKind.Utc) throw new ArgumentException("Global save needs an explicit UTC clock.", nameof(nowUtc)); }
}

/// <summary>Caller-shared RateLimitedAction reservation; failures and suppressed actions consume the window.</summary>
public sealed class GlobalMapSaveGate
{
    private readonly object _sync = new();
    private DateTime _nextUtc = DateTime.MinValue;
    public bool Reserve(DateTime nowUtc, TimeSpan? intervalOverride = null)
    {
        if (nowUtc.Kind != DateTimeKind.Utc) throw new ArgumentException("Map save needs UTC.", nameof(nowUtc));
        lock (_sync)
        {
            if (nowUtc < _nextUtc) return false;
            _nextUtc = nowUtc.Add(intervalOverride ?? TimeSpan.FromMinutes(15));
            return true;
        }
    }
}

public sealed class SessionSaveIncompleteException(string feature)
    : IOException($"The isolated {feature} save did not commit.");

/// <summary>Explicit adapters preserve each host's serialization and acknowledgement. False writes remain failures.</summary>
public static class SessionGlobalSaveParticipants
{
    public static GlobalSaveParticipant Dashboard(DashboardSessionLifecycle lifecycle) => new(
        async (_, token) => Require(await lifecycle.SaveAsync(token).ConfigureAwait(false), "Dashboard"),
        token => lifecycle.QuiesceAsync(token),
        async (_, token) => Require(await lifecycle.StopAsync(token).ConfigureAwait(false), "Dashboard"));

    public static GlobalSaveParticipant Gathering(GatheringSessionLifecycle lifecycle) => new(
        async (now, token) => Require(await lifecycle.SaveAsync(now, token).ConfigureAwait(false), "Gathering"),
        token => lifecycle.QuiesceAsync(token),
        async (now, token) => Require(await lifecycle.StopAsync(now, token).ConfigureAwait(false), "Gathering"));

    public static GlobalSaveParticipant Dungeons(CurrentDungeonSessionLifecycle lifecycle) => new(
        async (_, token) => Require(await lifecycle.SaveAsync(token).ConfigureAwait(false), "Dungeons"),
        token => lifecycle.QuiesceAsync(token),
        async (_, token) => Require(await lifecycle.StopAsync(token).ConfigureAwait(false), "Dungeons"));

    public static GlobalSaveParticipant Guild(Guild.CurrentGuildSessionHost host) => new(
        async (_, token) => Require(await host.SaveAsync(token).ConfigureAwait(false), "Guild"),
        token => host.QuiesceAsync(token),
        async (_, token) => Require(await host.StopAsync(token).ConfigureAwait(false), "Guild"));

    public static GlobalSaveParticipant StorageHistory(StorageHistory.CurrentStorageHistorySessionHost host) => new(
        async (_, token) => Require(await host.SaveAsync(token).ConfigureAwait(false), "StorageHistory"),
        token => host.QuiesceAsync(token),
        async (_, token) => Require(await host.StopAsync(token).ConfigureAwait(false), "StorageHistory"));

    public static GlobalSaveParticipant MapHistory(MapHistory.CurrentMapHistorySessionHost host) => new(
        async (_, token) => Require(await host.SaveAsync(token).ConfigureAwait(false), "MapHistory"),
        token => host.QuiesceAsync(token),
        async (_, token) => Require(await host.StopAsync(token).ConfigureAwait(false), "MapHistory"));

    public static GlobalSaveParticipant Crafting(Crafting.CurrentSavedCraftingSessionHost host) => new(
        async (_, token) => Require(await host.SaveAsync(token).ConfigureAwait(false), "Crafting"),
        token => host.QuiesceAsync(token),
        async (_, token) => Require(await host.StopAsync(token).ConfigureAwait(false), "Crafting"));

    public static GlobalSaveParticipant BlackMarket(Crafting.CurrentBlackMarketHistorySessionHost host) => new(
        async (now, token) => Require(await host.SaveAsync(now, token).ConfigureAwait(false), "BlackMarket"),
        token => host.QuiesceAsync(token),
        async (now, token) => Require(await host.StopAsync(now, token).ConfigureAwait(false), "BlackMarket"));

    private static void Require(bool saved, string feature)
    { if (!saved) throw new SessionSaveIncompleteException(feature); }
}

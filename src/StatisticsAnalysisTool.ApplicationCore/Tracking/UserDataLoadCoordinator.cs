using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public sealed record UserDataLoadRequest(Guid Id, ServerUserDataScope Scope, DateTime NowUtc);
public enum UserDataLoadStatus { Loading, Completed, Skipped, Failed }
public enum UserDataLoadPhase { Dispatch, Availability, ResetItems, Favorites, StopAlerts, Alerts, Tracking, Prices, Items, Logging, Loaded }
public sealed record UserDataLoadSnapshot(Guid Id, ServerUserDataScope? Scope, UserDataLoadStatus Status,
    UserDataLoadPhase Phase, bool? TrackingAvailable, IReadOnlyList<TrackingLoadFeature> CompletedTracking, string? Error);
public sealed record UserDataTrackingLoader(string Name, Func<UserDataLoadRequest, CancellationToken, Task> Load,
    Func<UserDataLoadRequest, bool> IsReady);
public sealed record UserDataLoadBindings(
    Func<Func<Task>, CancellationToken, Task<Task>> Dispatch,
    Func<UserDataLoadRequest, bool> IsAvailable, Action<UserDataLoadRequest> Unavailable, Action<UserDataLoadRequest> Loading,
    Action<UserDataLoadRequest> ResetItems, Func<UserDataLoadRequest, CancellationToken, Task> LoadFavorites,
    Action<UserDataLoadRequest> StopAlerts, Func<UserDataLoadRequest, CancellationToken, Task> LoadAlerts,
    Func<UserDataLoadRequest, bool> HasTracking, Func<UserDataLoadRequest, CancellationToken, Task> BackfillPrices,
    Action<UserDataLoadRequest> RefreshItems, Action<UserDataLoadRequest> RefreshLogging, Action<UserDataLoadRequest> Loaded);

/// <summary>
/// Dormant explicit-scope workflow. Independent requests may overlap as in WPF;
/// callbacks own their state. Older completion cannot overwrite the latest attempt's diagnostic.
/// Dispatcher delivery and its nested workflow must both complete. No subscriptions or migration.
/// </summary>
public sealed class UserDataLoadCoordinator
{
    private readonly IsolatedServerUserDataPaths _paths;
    private readonly UserDataLoadBindings _bindings;
    private readonly UserDataLoadLabels _labels;
    private readonly Dictionary<TrackingLoadFeature, UserDataTrackingLoader> _loaders;
    private readonly object _sync = new();
    private UserDataLoadSnapshot? _current;
    public UserDataLoadCoordinator(IsolatedServerUserDataPaths paths, UserDataLoadBindings bindings, UserDataLoadLabels labels,
        IReadOnlyDictionary<TrackingLoadFeature, UserDataTrackingLoader> loaders)
    {
        ArgumentNullException.ThrowIfNull(paths); ArgumentNullException.ThrowIfNull(bindings); ArgumentNullException.ThrowIfNull(labels);
        TrackingLoadFanOut.RequireComplete(loaders);
        if (bindings.Dispatch is null || bindings.IsAvailable is null || bindings.Unavailable is null || bindings.Loading is null
            || bindings.ResetItems is null || bindings.LoadFavorites is null || bindings.StopAlerts is null || bindings.LoadAlerts is null
            || bindings.HasTracking is null || bindings.BackfillPrices is null || bindings.RefreshItems is null
            || bindings.RefreshLogging is null || bindings.Loaded is null || loaders.Values.Any(x => x.Load is null || x.IsReady is null)
            || labels.Favorites is null || labels.Alerts is null || labels.EstimatedMarketValue is null)
            throw new ArgumentException("All loading, readiness and dispatcher callbacks must be explicit.");
        _paths = paths; _bindings = bindings; _labels = labels; _loaders = loaders.ToDictionary();
    }
    public UserDataLoadSnapshot? Current { get { lock (_sync) return Copy(_current); } }
    internal bool OwnsScope(ServerUserDataScope scope)
        => ServerUserDataSwitchSequence.IsKnown(scope.Server) && _paths.ForServer(scope.Server) == scope;
    private static UserDataLoadSnapshot? Copy(UserDataLoadSnapshot? snapshot)
        => snapshot is null ? null : snapshot with { CompletedTracking = snapshot.CompletedTracking.ToArray() };

    public async Task<UserDataLoadSnapshot> LoadAsync(AlbionServerLocation server, DateTime nowUtc,
        Action<double, string>? reportProgress = null, double progressStart = 0, double progressEnd = 100,
        CancellationToken cancellationToken = default)
    {
        if (nowUtc.Kind != DateTimeKind.Utc) throw new ArgumentException("User-data loading needs an explicit UTC clock.", nameof(nowUtc));
        cancellationToken.ThrowIfCancellationRequested();
        var id = Guid.NewGuid();
        if (!ServerUserDataSwitchSequence.IsKnown(server))
        {
            var skipped = new UserDataLoadSnapshot(id, null, UserDataLoadStatus.Skipped, UserDataLoadPhase.Availability, null, [], null);
            lock (_sync) _current = skipped;
            return Copy(skipped)!;
        }
        var request = new UserDataLoadRequest(id, _paths.ForServer(server), nowUtc);
        var state = new UserDataLoadSnapshot(id, request.Scope, UserDataLoadStatus.Loading, UserDataLoadPhase.Dispatch, null, [], null);
        lock (_sync) _current = state;
        void Update(Func<UserDataLoadSnapshot, UserDataLoadSnapshot> update)
        {
            lock (_sync) { state = update(state); if (_current?.Id == id) _current = state; }
        }
        void Phase(UserDataLoadPhase phase) => Update(x => x with { Phase = phase });
        var actions = new UserDataLoadActions(
            () => { Phase(UserDataLoadPhase.Availability); return _bindings.IsAvailable(request); },
            () => _bindings.Unavailable(request), () => _bindings.Loading(request),
            () => { Phase(UserDataLoadPhase.ResetItems); _bindings.ResetItems(request); },
            () => { Phase(UserDataLoadPhase.Favorites); return _bindings.LoadFavorites(request, cancellationToken); },
            () => { Phase(UserDataLoadPhase.StopAlerts); _bindings.StopAlerts(request); },
            () => { Phase(UserDataLoadPhase.Alerts); return _bindings.LoadAlerts(request, cancellationToken); },
            () => { var available = _bindings.HasTracking(request); Update(x => x with { TrackingAvailable = available }); return available; },
            (report, start, end) =>
            {
                Phase(UserDataLoadPhase.Tracking);
                return TrackingLoadFanOut.LoadAsync(_loaders.ToDictionary(x => x.Key, x => new TrackingLoadTask(x.Value.Name, async () =>
                {
                    await x.Value.Load(request, cancellationToken);
                    if (!x.Value.IsReady(request)) throw new IOException($"Isolated {x.Key} load is not ready.");
                    Update(s => s with { CompletedTracking = s.CompletedTracking.Append(x.Key).ToArray() });
                })), report, start, end);
            },
            () => { Phase(UserDataLoadPhase.Prices); return _bindings.BackfillPrices(request, cancellationToken); },
            () => { Phase(UserDataLoadPhase.Items); _bindings.RefreshItems(request); },
            () => { Phase(UserDataLoadPhase.Logging); _bindings.RefreshLogging(request); },
            () => { Phase(UserDataLoadPhase.Loaded); _bindings.Loaded(request); });
        try
        {
            bool loaded = false;
            var nested = await _bindings.Dispatch(async () => { loaded = await UserDataLoadSequence.LoadAsync(actions, _labels,
                reportProgress, progressStart, progressEnd); }, cancellationToken);
            await nested;
            Update(x => x with { Status = loaded ? UserDataLoadStatus.Completed : UserDataLoadStatus.Skipped });
            lock (_sync) return Copy(state)!;
        }
        catch (Exception ex)
        {
            Update(x => x with { Status = UserDataLoadStatus.Failed, Error = ex.Message });
            throw;
        }
    }
}

/// <summary>Captured only at the current Dashboard loader's post-load in-game/local-username phase.</summary>
public sealed record DashboardUserDataLoadIdentity(bool IsInGame, string? LocalUsername);

public static class ServerUserDataLoadAdapter
{
    public static async Task LoadAsync(UserDataLoadCoordinator coordinator, ServerUserDataScope scope, DateTime nowUtc,
        CancellationToken cancellationToken = default)
    {
        if (!coordinator.OwnsScope(scope)) throw new ArgumentException("Supply the coordinator's isolated server scope.", nameof(scope));
        var result = await coordinator.LoadAsync(scope.Server, nowUtc, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (result.Scope != scope || result.Status != UserDataLoadStatus.Completed || result.TrackingAvailable != true
            || result.CompletedTracking.Count != TrackingLoadFanOut.Order.Count)
            throw new IOException("Current-server user-data load is incomplete.");
    }
}

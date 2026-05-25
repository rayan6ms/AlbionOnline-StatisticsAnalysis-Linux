using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public sealed record ServerUserDataScope(AlbionServerLocation Server, string Directory)
{
    public string DashboardDirectory => Path.Combine(Directory, "Data");
}

/// <summary>Server switches use direct user-data saves. Suppressed or unavailable saves cannot attest a saved previous server.</summary>
public static class ServerUserDataGlobalSaveAdapter
{
    public static async Task SaveAsync(GlobalSaveCoordinator coordinator, DateTime nowUtc, CancellationToken cancellationToken = default)
    {
        var outcome = await coordinator.SaveUserDataAsync(nowUtc, cancellationToken).ConfigureAwait(false);
        if (outcome != GlobalSaveOutcome.Completed) throw new IOException("Previous-server user-data save was not admitted.");
    }
}

/// <summary>Explicit isolated runtime root with WPF-shaped server directories; no discovery, creation or migration.</summary>
public sealed class IsolatedServerUserDataPaths
{
    public IsolatedServerUserDataPaths(string runtimeRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runtimeRoot);
        if (!Path.IsPathFullyQualified(runtimeRoot)) throw new ArgumentException("Supply an absolute isolated runtime root.", nameof(runtimeRoot));
        Root = Path.GetFullPath(runtimeRoot);
    }
    public string Root { get; }
    public ServerUserDataScope ForServer(AlbionServerLocation server) => new(server, Path.Combine(Root, server switch
    {
        AlbionServerLocation.America => "UserData-AMERICA",
        AlbionServerLocation.Asia => "UserData-ASIA",
        AlbionServerLocation.Europe => "UserData-EUROPE",
        _ => throw new ArgumentOutOfRangeException(nameof(server))
    }));
}

public enum ServerUserDataTransitionStatus { Idle, Switching, Completed, Ignored, Failed }
public enum ServerUserDataTransitionPhase { None, SelectPrevious, SavePrevious, SelectCurrent, EnsureDirectory, Load, ResetParty, AddLocalParty }
public sealed record ServerUserDataTransitionSnapshot(ServerUserDataTransitionStatus Status, ServerUserDataScope? ActiveScope,
    ServerUserDataScope? LastCompletedLoad, bool IsActiveDataLoaded, ServerUserDataSwitchRequest? Request,
    ServerUserDataTransitionPhase Phase, string? Error);
public sealed record ServerUserDataTransitionFailure(ServerUserDataSwitchRequest Request, ServerUserDataTransitionPhase Phase, Exception Exception);
public sealed record ServerUserDataTransitionBindings(
    Action<ServerUserDataScope> EnsureDirectory,
    Func<ServerUserDataScope, DateTime, CancellationToken, Task> SaveUserData,
    Func<ServerUserDataScope, DateTime, CancellationToken, Task> LoadUserData,
    Func<ServerUserDataScope, CancellationToken, Task> ResetParty,
    Func<ServerUserDataScope, CancellationToken, Task> AddLocalParty,
    Action<ServerUserDataTransitionFailure> LogFailure);

/// <summary>
/// Dormant switch boundary. Requests freeze the source previous server before
/// waiting; immutable scopes bind every callback to its explicit server path.
/// Ingestion/global saves are not stopped or serialized by this switch gate.
/// </summary>
public sealed class ServerUserDataTransitionCoordinator
{
    private readonly IsolatedServerUserDataPaths _paths;
    private readonly ServerUserDataTransitionBindings _bindings;
    private readonly SemaphoreSlim _switches = new(1, 1);
    private ServerUserDataScope? _active, _loaded;
    private bool _isLoaded;
    private ServerUserDataSwitchRequest? _request;
    private ServerUserDataTransitionPhase _phase;
    private volatile ServerUserDataTransitionSnapshot _current;

    public ServerUserDataTransitionCoordinator(IsolatedServerUserDataPaths paths, AlbionServerLocation activeServer,
        ServerUserDataTransitionBindings bindings, bool initialDataLoaded = false)
    {
        ArgumentNullException.ThrowIfNull(paths); ArgumentNullException.ThrowIfNull(bindings);
        if (bindings.EnsureDirectory is null || bindings.SaveUserData is null || bindings.LoadUserData is null
            || bindings.ResetParty is null || bindings.AddLocalParty is null || bindings.LogFailure is null)
            throw new ArgumentException("All server transition callbacks must be explicit.", nameof(bindings));
        _paths = paths; _bindings = bindings;
        _active = ServerUserDataSwitchSequence.IsKnown(activeServer) ? paths.ForServer(activeServer) : null;
        if (initialDataLoaded && _active is null) throw new ArgumentException("Unknown server cannot attest loaded data.", nameof(initialDataLoaded));
        _isLoaded = initialDataLoaded; _loaded = initialDataLoaded ? _active : null;
        _current = new(ServerUserDataTransitionStatus.Idle, _active, _loaded, _isLoaded, null, _phase, null);
    }
    public ServerUserDataTransitionSnapshot Current => _current;

    public Task<ServerUserDataTransitionSnapshot> DetectedServerChangedAsync(AlbionServerLocation detected, DateTime nowUtc,
        CancellationToken cancellationToken = default)
    {
        RequireUtc(nowUtc);
        var previous = Current.ActiveScope?.Server ?? AlbionServerLocation.Unknown;
        return ApplyAsync(new(previous, detected, ResetParty: ServerUserDataSwitchSequence.IsSwitch(previous, detected)), nowUtc, cancellationToken);
    }

    public Task<ServerUserDataTransitionSnapshot> SyncCurrentServerAsync(Func<AlbionServerLocation> detectedProvider, DateTime nowUtc,
        CancellationToken cancellationToken = default)
    {
        RequireUtc(nowUtc); ArgumentNullException.ThrowIfNull(detectedProvider);
        // WPF checks detection, then reads active and detection again. Do not
        // turn this into a single guessed snapshot or force a party reset.
        if (!ServerUserDataSwitchSequence.IsKnown(detectedProvider())) return Task.FromResult(Current);
        var previous = Current.ActiveScope?.Server ?? AlbionServerLocation.Unknown;
        return ApplyAsync(new(previous, detectedProvider(), ForceLoad: true), nowUtc, cancellationToken);
    }

    public async Task<ServerUserDataTransitionSnapshot> ApplyAsync(ServerUserDataSwitchRequest request, DateTime nowUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request); RequireUtc(nowUtc);
        // Gate cancellation is outside the source catch. Callback cancellation
        // is logged as a failed switch, as WPF's catch(Exception) does.
        await _switches.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _request = request; _phase = ServerUserDataTransitionPhase.None; Publish(ServerUserDataTransitionStatus.Switching);
            var applied = await ServerUserDataSwitchSequence.ApplyAsync(request, new(
                server => Select(server, server == request.Current ? ServerUserDataTransitionPhase.SelectCurrent : ServerUserDataTransitionPhase.SelectPrevious),
                server => { Phase(ServerUserDataTransitionPhase.EnsureDirectory); _bindings.EnsureDirectory(_paths.ForServer(server)); },
                async server => { Phase(ServerUserDataTransitionPhase.SavePrevious); await _bindings.SaveUserData(_paths.ForServer(server), nowUtc, cancellationToken).ConfigureAwait(false); },
                async server =>
                {
                    _isLoaded = false; Phase(ServerUserDataTransitionPhase.Load);
                    var scope = _paths.ForServer(server);
                    await _bindings.LoadUserData(scope, nowUtc, cancellationToken).ConfigureAwait(false);
                    _loaded = scope; _isLoaded = true;
                },
                async server =>
                {
                    var scope = _paths.ForServer(server); Phase(ServerUserDataTransitionPhase.ResetParty);
                    await _bindings.ResetParty(scope, cancellationToken).ConfigureAwait(false);
                    Phase(ServerUserDataTransitionPhase.AddLocalParty);
                    await _bindings.AddLocalParty(scope, cancellationToken).ConfigureAwait(false);
                }, () => { }, _ => { })).ConfigureAwait(false);
            return Publish(applied ? ServerUserDataTransitionStatus.Completed : ServerUserDataTransitionStatus.Ignored);
        }
        catch (Exception ex)
        {
            var failed = Publish(ServerUserDataTransitionStatus.Failed, ex.Message);
            _bindings.LogFailure(new(request, _phase, ex));
            return failed;
        }
        finally { _switches.Release(); }
    }

    private void Select(AlbionServerLocation server, ServerUserDataTransitionPhase phase)
    {
        var scope = _paths.ForServer(server);
        if (_active != scope) _isLoaded = false;
        _active = scope; Phase(phase);
    }
    private void Phase(ServerUserDataTransitionPhase phase) { _phase = phase; Publish(ServerUserDataTransitionStatus.Switching); }
    private ServerUserDataTransitionSnapshot Publish(ServerUserDataTransitionStatus status, string? error = null)
        => _current = new(status, _active, _loaded, _isLoaded && _loaded == _active, _request, _phase, error);
    private static void RequireUtc(DateTime nowUtc)
    { if (nowUtc.Kind != DateTimeKind.Utc) throw new ArgumentException("Server transitions need an explicit UTC clock.", nameof(nowUtc)); }
}

using StatisticsAnalysisTool.ApplicationCore.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Items;

/// <summary>One explicit server/item owner. Source-like registry mutations must run in caller-owned serialized phases; file awaits may overlap.</summary>
public sealed class CurrentItemAlertHost
{
    private readonly Dictionary<string, CurrentAlertMonitor<CurrentItemUserDataItem>> _alerts = new(StringComparer.Ordinal);
    private readonly Func<CurrentItemUserDataItem, CurrentBlackMarketItemFacts?> _facts;
    private readonly Func<CurrentAlertMonitor<CurrentItemUserDataItem>, CancellationToken, Task> _monitor;
    private readonly Action<string> _changed;
    private readonly Action _refresh;
    public CurrentItemAlertHost(ServerUserDataScope scope, CurrentItemUserDataCatalog catalog,
        Func<CurrentItemUserDataItem, CurrentBlackMarketItemFacts?> facts,
        Func<CurrentAlertMonitor<CurrentItemUserDataItem>, CancellationToken, Task> monitor, Action<string> changed, Action refresh)
    {
        ArgumentNullException.ThrowIfNull(scope); ArgumentNullException.ThrowIfNull(catalog); ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(monitor); ArgumentNullException.ThrowIfNull(changed); ArgumentNullException.ThrowIfNull(refresh);
        Scope = scope; Catalog = catalog; _facts = facts; _monitor = monitor; _changed = changed; _refresh = refresh;
    }
    public ServerUserDataScope Scope { get; }
    public CurrentItemUserDataCatalog Catalog { get; }
    public IReadOnlyList<CurrentAlertMonitor<CurrentItemUserDataItem>> Alerts => _alerts.Values.ToArray();
    public void StopAll() => CurrentAlertUserDataSequence.StopAll<CurrentItemUserDataItem, CurrentAlertMonitor<CurrentItemUserDataItem>>(_alerts, x => x.Metadata.UniqueName, _changed);
    public Task LoadAsync(Func<Task<List<CurrentAlertSaveObject>?>> read) => CurrentAlertUserDataSequence.LoadAsync(read, _alerts,
        name => string.IsNullOrWhiteSpace(name) ? null : Catalog.Items.FirstOrDefault(x => string.Equals(x.Metadata.UniqueName, name, StringComparison.Ordinal)),
        item => CurrentBlackMarketEligibility.IsEligible(_facts(item) ?? throw new IOException("Current Black Market item metadata is unavailable.")),
        x => x.Metadata.UniqueName, item => new CurrentAlertMonitor<CurrentItemUserDataItem>(item, _monitor), _changed, _refresh);
}

// A server transition supplies its prior active owner explicitly; no ambient host discovery.
public sealed record CurrentItemAlertHostBinding(CurrentItemAlertHost Host, bool IsReady, CurrentItemAlertHost? Retire = null);
/// <summary>Dormant explicit stop/load participant. Pin the stopped host; caller finally must Abandon requests that never reach loading.</summary>
public sealed class CurrentAlertUserDataLoadParticipant
{
    private readonly IsolatedServerUserDataPaths _paths;
    private readonly Func<UserDataLoadRequest, CurrentItemAlertHostBinding?> _host;
    private readonly Func<UserDataLoadRequest, string> _filename;
    private readonly Func<string, Task<List<CurrentAlertSaveObject>?>> _read;
    private readonly object _sync = new();
    private readonly Dictionary<Guid, (UserDataLoadRequest Request, CurrentItemAlertHost Host)> _pending = [];
    public CurrentAlertUserDataLoadParticipant(IsolatedServerUserDataPaths paths,
        Func<UserDataLoadRequest, CurrentItemAlertHostBinding?> host, Func<UserDataLoadRequest, string> filename,
        Func<string, Task<List<CurrentAlertSaveObject>?>> read)
    {
        ArgumentNullException.ThrowIfNull(paths); ArgumentNullException.ThrowIfNull(host); ArgumentNullException.ThrowIfNull(filename); ArgumentNullException.ThrowIfNull(read);
        _paths = paths; _host = host; _filename = filename; _read = read;
    }
    public void StopAlerts(UserDataLoadRequest request)
    {
        RequireScope(request); var binding = _host(request);
        if (binding is not { IsReady: true, Host: not null } || binding.Host.Scope != request.Scope)
            throw new IOException("Current scoped alert/item owner is not ready.");
        if (binding.Retire is { } prior && (!ServerUserDataSwitchSequence.IsKnown(prior.Scope.Server)
            || _paths.ForServer(prior.Scope.Server) != prior.Scope))
            throw new IOException("Prior alert owner is outside the isolated server scopes.");
        lock (_sync)
        {
            if (_pending.ContainsKey(request.Id)) throw new InvalidOperationException("Alert stop is already pending for this request.");
            if (binding.Retire is { } retired && !ReferenceEquals(retired, binding.Host)) retired.StopAll();
            binding.Host.StopAll(); _pending.Add(request.Id, (request, binding.Host));
        }
    }
    public async Task LoadAlertsAsync(UserDataLoadRequest request, CancellationToken cancellationToken = default)
    {
        RequireScope(request); (UserDataLoadRequest Request, CurrentItemAlertHost Host) owned;
        lock (_sync)
        {
            if (!_pending.TryGetValue(request.Id, out owned) || owned.Request != request) throw new InvalidOperationException("Stop the owned alerts before loading this request.");
            _pending.Remove(request.Id);
        }
        cancellationToken.ThrowIfCancellationRequested();
        await owned.Host.LoadAsync(async () =>
        {
            var filename = _filename(request);
            if (string.IsNullOrWhiteSpace(filename) || filename is "." or ".." || Path.GetFileName(filename) != filename)
                throw new ArgumentException("Supply an alert filename inside the isolated server directory.");
            var values = await _read(Path.Combine(request.Scope.Directory, filename));
            cancellationToken.ThrowIfCancellationRequested(); return values;
        });
    }
    public void Abandon(UserDataLoadRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_sync) { if (_pending.TryGetValue(request.Id, out var owned) && owned.Request == request) _pending.Remove(request.Id); }
    }
    private void RequireScope(UserDataLoadRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Id == Guid.Empty || request.Scope is null || !ServerUserDataSwitchSequence.IsKnown(request.Scope.Server) || _paths.ForServer(request.Scope.Server) != request.Scope)
            throw new ArgumentException("Supply an owned request in the isolated server scope.", nameof(request));
    }
}

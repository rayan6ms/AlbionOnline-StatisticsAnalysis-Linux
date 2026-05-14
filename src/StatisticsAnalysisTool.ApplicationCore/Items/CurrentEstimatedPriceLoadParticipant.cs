using StatisticsAnalysisTool.ApplicationCore.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Items;

public sealed record CurrentEstimatedPriceBinding(CurrentEstimatedMarketValueHost Host, bool IsReady);

/// <summary>Pin a ready isolated price/catalog owner for the outer workflow, then load, check readiness and backfill. Caller finally releases abandoned attempts.</summary>
public sealed class CurrentEstimatedPriceLoadParticipant
{
    private sealed class Owned(UserDataLoadRequest request, CurrentEstimatedMarketValueHost host)
    {
        public UserDataLoadRequest Request { get; } = request;
        public CurrentEstimatedMarketValueHost Host { get; } = host;
        public bool Loaded { get; set; }
    }
    private readonly IsolatedServerUserDataPaths _paths;
    private readonly Func<UserDataLoadRequest, CurrentEstimatedPriceBinding?> _owner;
    private readonly Func<UserDataLoadRequest, string> _filename;
    private readonly Func<string, Task<List<CurrentEstimatedMarketValueDto>>> _read;
    private readonly Dictionary<Guid, Owned> _pending = [];
    private readonly object _sync = new();
    public CurrentEstimatedPriceLoadParticipant(IsolatedServerUserDataPaths paths,
        Func<UserDataLoadRequest, CurrentEstimatedPriceBinding?> owner, Func<UserDataLoadRequest, string> filename,
        Func<string, Task<List<CurrentEstimatedMarketValueDto>>> read)
    {
        ArgumentNullException.ThrowIfNull(paths); ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(filename); ArgumentNullException.ThrowIfNull(read);
        _paths = paths; _owner = owner; _filename = filename; _read = read;
    }
    public void Prepare(UserDataLoadRequest request)
    {
        RequireScope(request);
        var binding = _owner(request);
        if (binding is not { IsReady: true, Host: not null } || binding.Host.Catalog is null)
            throw new IOException("Current price/catalog owner is not ready.");
        if (binding.Host.Scope != request.Scope) throw new ArgumentException("Price owner belongs to another server scope.");
        lock (_sync)
        {
            if (_pending.ContainsKey(request.Id)) throw new InvalidOperationException("Price owner is already prepared for this request.");
            _pending.Add(request.Id, new(request, binding.Host));
        }
    }
    public async Task LoadAsync(UserDataLoadRequest request, CancellationToken cancellationToken = default)
    {
        var owned = Get(request);
        lock (_sync) owned.Loaded = false;
        cancellationToken.ThrowIfCancellationRequested();
        await owned.Host.LoadAsync(async () =>
        {
            var filename = _filename(request);
            if (string.IsNullOrWhiteSpace(filename) || filename is "." or ".." || Path.GetFileName(filename) != filename)
                throw new ArgumentException("Supply a price filename inside the isolated server directory.");
            var rows = await _read(Path.Combine(request.Scope.Directory, filename));
            cancellationToken.ThrowIfCancellationRequested(); return rows;
        });
        lock (_sync) owned.Loaded = true;
    }
    public bool IsReady(UserDataLoadRequest request)
    {
        RequireScope(request);
        lock (_sync) return _pending.TryGetValue(request.Id, out var owned) && owned.Request == request && owned.Loaded;
    }
    public async Task BackfillAsync(UserDataLoadRequest request, CancellationToken cancellationToken = default)
    {
        Owned owned;
        lock (_sync) { owned = Get(request); _pending.Remove(request.Id); }
        cancellationToken.ThrowIfCancellationRequested();
        // If tracking was skipped, the source still backfills its existing collection.
        await owned.Host.BackfillAsync();
    }
    public void Abandon(UserDataLoadRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_sync) { if (_pending.TryGetValue(request.Id, out var owned) && owned.Request == request) _pending.Remove(request.Id); }
    }
    private Owned Get(UserDataLoadRequest request)
    {
        RequireScope(request);
        lock (_sync) return _pending.TryGetValue(request.Id, out var owned) && owned.Request == request
            ? owned : throw new InvalidOperationException("Prepare the price owner for this request first.");
    }
    private void RequireScope(UserDataLoadRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Id == Guid.Empty || request.Scope is null || !ServerUserDataSwitchSequence.IsKnown(request.Scope.Server)
            || _paths.ForServer(request.Scope.Server) != request.Scope)
            throw new ArgumentException("Supply an owned request in the isolated server scope.", nameof(request));
    }
}

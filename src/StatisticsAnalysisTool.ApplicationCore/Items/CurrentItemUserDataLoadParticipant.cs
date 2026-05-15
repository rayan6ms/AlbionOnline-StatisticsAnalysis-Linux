using StatisticsAnalysisTool.ApplicationCore.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Items;

public sealed record CurrentItemCatalogBinding(CurrentItemUserDataCatalog Catalog, bool IsReady);

/// <summary>Dormant source reset/favorites participant. Every request retains the owner supplied at reset; no ambient catalog or file discovery.</summary>
public sealed class CurrentItemUserDataLoadParticipant
{
    private readonly IsolatedServerUserDataPaths _paths;
    private readonly Func<UserDataLoadRequest, CurrentItemCatalogBinding?> _catalog;
    private readonly Func<UserDataLoadRequest, string> _filename;
    private readonly Func<string, Task<List<string>?>> _read;
    private readonly object _sync = new();
    private readonly Dictionary<Guid, (UserDataLoadRequest Request, CurrentItemUserDataCatalog Catalog)> _pending = [];
    public CurrentItemUserDataLoadParticipant(IsolatedServerUserDataPaths paths,
        Func<UserDataLoadRequest, CurrentItemCatalogBinding?> catalog,
        Func<UserDataLoadRequest, string> filename, Func<string, Task<List<string>?>> read)
    {
        ArgumentNullException.ThrowIfNull(paths); ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(filename); ArgumentNullException.ThrowIfNull(read);
        _paths = paths; _catalog = catalog; _filename = filename; _read = read;
    }
    public void ResetItems(UserDataLoadRequest request)
    {
        RequireScope(request);
        var binding = _catalog(request);
        if (binding is not { IsReady: true, Catalog: not null }) throw new IOException("Current item catalog is not ready.");
        lock (_sync)
        {
            if (_pending.ContainsKey(request.Id)) throw new InvalidOperationException("Reset is already pending for this load request.");
            ItemUserDataRules.Reset(binding.Catalog.Items);
            _pending.Add(request.Id, (request, binding.Catalog));
        }
    }
    public async Task LoadFavoritesAsync(UserDataLoadRequest request, CancellationToken cancellationToken = default)
    {
        RequireScope(request);
        (UserDataLoadRequest Request, CurrentItemUserDataCatalog Catalog) owned;
        lock (_sync)
        {
            if (!_pending.TryGetValue(request.Id, out owned) || owned.Request != request)
                throw new InvalidOperationException("Reset the owned items before loading favorites for this request.");
            _pending.Remove(request.Id);
        }
        cancellationToken.ThrowIfCancellationRequested();
        await ItemFavoritesLoadSequence.LoadAsync(owned.Catalog.Items, async () =>
        {
            // The callback is deferred until after the source favorites-only reset.
            var filename = _filename(request);
            if (string.IsNullOrWhiteSpace(filename) || filename is "." or ".." || Path.GetFileName(filename) != filename)
                throw new ArgumentException("Supply a favorite filename inside the isolated server directory.");
            var values = await _read(Path.Combine(request.Scope.Directory, filename));
            cancellationToken.ThrowIfCancellationRequested(); return values;
        }, name => owned.Catalog.Resolve(name));
    }
    /// <summary>Call in the workflow owner's finally if it fails before reaching favorites. Releases the pending owner without rolling back reset state.</summary>
    public void Abandon(UserDataLoadRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_sync) { if (_pending.TryGetValue(request.Id, out var owned) && owned.Request == request) _pending.Remove(request.Id); }
    }
    private void RequireScope(UserDataLoadRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Id == Guid.Empty || request.Scope is null || !ServerUserDataSwitchSequence.IsKnown(request.Scope.Server)
            || _paths.ForServer(request.Scope.Server) != request.Scope)
            throw new ArgumentException("Supply an owned request in the isolated server scope.", nameof(request));
    }
}

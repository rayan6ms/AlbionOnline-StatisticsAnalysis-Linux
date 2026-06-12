using Avalonia.Controls;
using Avalonia.Input.Platform;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Items;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.LinuxDesktop.Services;

internal enum ItemWindowOpenStatus
{
    Opened,
    ActivatedExisting,
    Rejected,
    Failed
}

internal sealed record ItemWindowDesktopSession(
    Guid Id,
    ItemCatalogEntry Item,
    ItemWindowRuntimeService Runtime,
    DateTimeOffset OpenedAt);

internal sealed record ItemWindowFeatureSnapshot(
    AlbionServerLocation ActiveServer,
    ItemWindowLocalMarketSnapshot LocalMarket,
    IReadOnlyList<ItemWindowDesktopSession> Sessions,
    string? ErrorMessage,
    DateTimeOffset UpdatedAt);

internal sealed record ItemWindowOpenResult(
    ItemWindowOpenStatus Status,
    ItemWindowDesktopSession? Session,
    ItemWindowFeatureSnapshot Snapshot);

internal sealed record ItemWindowServerSwitchResult(
    bool WasSwitched,
    ItemWindowLocalMarketSaveStatus? SourceSaveStatus,
    ItemWindowLocalMarketLoadStatus? TargetLoadStatus,
    ItemWindowFeatureSnapshot Snapshot);

internal sealed record ItemWindowClipboardResult(
    bool Succeeded,
    ItemWindowClipboardIntent Intent,
    string? ErrorMessage = null);

internal interface IItemWindowPresentationHost
{
    Task ShowAsync(
        ItemWindowDesktopSession session,
        CancellationToken cancellationToken);

    Task ActivateAsync(
        ItemWindowDesktopSession session,
        CancellationToken cancellationToken);

    Task RefreshAsync(
        ItemWindowDesktopSession session,
        CancellationToken cancellationToken);
}

internal interface IItemWindowClipboardHost
{
    Task SetTextAsync(string text, CancellationToken cancellationToken);
}

internal sealed class ItemWindowFeatureAdapter : IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly HttpClient _httpClient;
    private readonly Func<
        AlbionServerLocation,
        ItemWindowLocalMarketStore> _storeFactory;
    private readonly Func<AlbionServerLocation, Uri> _baseUriResolver;
    private readonly Func<ItemWindowPreferences, bool> _savePreferences;
    private readonly SwitchableItemWindowRuntimeSource _runtimeSource;
    private readonly List<ItemWindowDesktopSession> _sessions = [];
    private ItemWindowLocalMarketService _localMarket;
    private IDisposable _activeApiSource;
    private ItemCatalog _catalog;
    private ItemWindowPreferences _preferences;
    private IItemWindowPresentationHost _presentationHost;
    private IItemWindowClipboardHost _clipboardHost;
    private AlbionServerLocation _activeServer;
    private TimeSpan _refreshInterval;
    private string _cultureName;
    private string? _errorMessage;
    private bool _disposed;

    private ItemWindowFeatureAdapter(
        AlbionServerLocation activeServer,
        ItemCatalog catalog,
        ItemWindowPreferences preferences,
        TimeSpan refreshInterval,
        string cultureName,
        HttpClient httpClient,
        Func<AlbionServerLocation, ItemWindowLocalMarketStore> storeFactory,
        Func<AlbionServerLocation, Uri> baseUriResolver,
        Func<ItemWindowPreferences, bool> savePreferences,
        IItemWindowPresentationHost presentationHost,
        IItemWindowClipboardHost clipboardHost,
        ItemWindowLocalMarketService localMarket,
        AlbionDataItemWindowSource apiSource,
        DateTimeOffset observedAt)
    {
        _activeServer = activeServer;
        _catalog = catalog;
        _preferences = preferences;
        _refreshInterval = refreshInterval;
        _cultureName = cultureName;
        _httpClient = httpClient;
        _storeFactory = storeFactory;
        _baseUriResolver = baseUriResolver;
        _savePreferences = savePreferences;
        _presentationHost = presentationHost;
        _clipboardHost = clipboardHost;
        _localMarket = localMarket;
        _activeApiSource = apiSource;
        _runtimeSource = new SwitchableItemWindowRuntimeSource(apiSource);
        _errorMessage = localMarket.Current.ErrorMessage;
        Current = CreateSnapshot(observedAt);
    }

    public ItemWindowFeatureSnapshot Current { get; private set; }

    public static async Task<ItemWindowFeatureAdapter> CreateAsync(
        AlbionServerLocation activeServer,
        ItemCatalog catalog,
        ItemWindowPreferences preferences,
        TimeSpan refreshInterval,
        string cultureName,
        HttpClient httpClient,
        Func<AlbionServerLocation, ItemWindowLocalMarketStore> storeFactory,
        Func<AlbionServerLocation, Uri> baseUriResolver,
        Func<ItemWindowPreferences, bool>? savePreferences = null,
        IItemWindowPresentationHost? presentationHost = null,
        IItemWindowClipboardHost? clipboardHost = null,
        DateTimeOffset? observedAt = null,
        CancellationToken cancellationToken = default)
    {
        ValidateServer(activeServer);
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(preferences);
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(storeFactory);
        ArgumentNullException.ThrowIfNull(baseUriResolver);
        if (refreshInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(refreshInterval));
        }

        var localMarket = await ItemWindowLocalMarketService.CreateAsync(
                storeFactory(activeServer),
                cancellationToken)
            .ConfigureAwait(false);
        var apiSource = CreateApiSource(
            activeServer,
            localMarket,
            httpClient,
            baseUriResolver);
        return new ItemWindowFeatureAdapter(
            activeServer,
            catalog,
            preferences,
            refreshInterval,
            cultureName,
            httpClient,
            storeFactory,
            baseUriResolver,
            savePreferences ?? (_ => true),
            presentationHost ?? DormantItemWindowPresentationHost.Instance,
            clipboardHost ?? DormantItemWindowClipboardHost.Instance,
            localMarket,
            apiSource,
            observedAt ?? DateTimeOffset.UtcNow);
    }

    public void AttachHosts(
        IItemWindowPresentationHost presentationHost,
        IItemWindowClipboardHost clipboardHost)
    {
        ArgumentNullException.ThrowIfNull(presentationHost);
        ArgumentNullException.ThrowIfNull(clipboardHost);
        _presentationHost = presentationHost;
        _clipboardHost = clipboardHost;
    }

    public void AttachClipboardHost(IItemWindowClipboardHost clipboardHost)
    {
        ArgumentNullException.ThrowIfNull(clipboardHost);
        _clipboardHost = clipboardHost;
    }

    public async Task<ItemWindowFeatureSnapshot> SetCatalogAsync(
        ItemCatalog catalog,
        string? cultureName = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            _catalog = catalog;
            if (!string.IsNullOrWhiteSpace(cultureName))
            {
                _cultureName = cultureName;
            }

            return Publish(DateTimeOffset.UtcNow);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<ItemWindowOpenResult> OpenAsync(
        ItemWindowOpenRequest request,
        DateTimeOffset? observedAt = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var now = observedAt ?? DateTimeOffset.UtcNow;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            if (request.OpenMode == ItemWindowOpenMode.ReuseExistingWindow
                && _sessions.Count > 0)
            {
                var existing = _sessions[0];
                try
                {
                    await _presentationHost.ActivateAsync(
                            existing,
                            cancellationToken)
                        .ConfigureAwait(false);
                    _errorMessage = null;
                    return new ItemWindowOpenResult(
                        ItemWindowOpenStatus.ActivatedExisting,
                        existing,
                        Publish(now));
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    _errorMessage = exception.Message;
                    return new ItemWindowOpenResult(
                        ItemWindowOpenStatus.Failed,
                        existing,
                        Publish(now));
                }
            }

            var item = ResolveItem(request.Item);
            if (item is null)
            {
                return new ItemWindowOpenResult(
                    ItemWindowOpenStatus.Rejected,
                    null,
                    Current);
            }

            var runtime = new ItemWindowRuntimeService(
                item.UniqueName,
                item,
                _preferences,
                _runtimeSource,
                _refreshInterval,
                _cultureName,
                now);
            var session = new ItemWindowDesktopSession(
                Guid.NewGuid(),
                item,
                runtime,
                now);
            _sessions.Add(session);
            try
            {
                await _presentationHost.ShowAsync(session, cancellationToken)
                    .ConfigureAwait(false);
                await runtime.InitializeAsync(now, cancellationToken)
                    .ConfigureAwait(false);
                await _presentationHost.RefreshAsync(
                        session,
                        cancellationToken)
                    .ConfigureAwait(false);
                _errorMessage = null;
                return new ItemWindowOpenResult(
                    ItemWindowOpenStatus.Opened,
                    session,
                    Publish(now));
            }
            catch (OperationCanceledException)
            {
                _sessions.Remove(session);
                Publish(now);
                throw;
            }
            catch (Exception exception)
            {
                _sessions.Remove(session);
                _errorMessage = exception.Message;
                return new ItemWindowOpenResult(
                    ItemWindowOpenStatus.Failed,
                    null,
                    Publish(now));
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<ItemWindowFeatureSnapshot> CloseAsync(
        Guid sessionId,
        DateTimeOffset? observedAt = null,
        CancellationToken cancellationToken = default)
    {
        var now = observedAt ?? DateTimeOffset.UtcNow;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            var session = _sessions.FirstOrDefault(candidate =>
                candidate.Id == sessionId);
            if (session is null)
            {
                return Current;
            }

            _sessions.Remove(session);
            _preferences = session.Runtime.CapturePreferences();
            if (!_savePreferences(_preferences))
            {
                _errorMessage =
                    "The Item Window preferences could not be saved.";
            }

            return Publish(now);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<ItemWindowClipboardResult> CopyAsync(
        object? commandParameter,
        CancellationToken cancellationToken = default)
    {
        var intent = ItemWindowRuntimeService.CreateClipboardIntent(
            commandParameter);
        try
        {
            await _clipboardHost.SetTextAsync(intent.Text, cancellationToken)
                .ConfigureAwait(false);
            return new ItemWindowClipboardResult(true, intent);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            return new ItemWindowClipboardResult(
                false,
                intent,
                exception.Message);
        }
    }

    public async Task<ItemWindowFeatureSnapshot> ApplySnapshotAsync(
        TrackingPacketSnapshot snapshot,
        AlbionServerLocation server,
        DateTimeOffset? observedAt = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var now = observedAt ?? snapshot.CreatedAt;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            if (server != _activeServer)
            {
                var switched = await SwitchServerCoreAsync(
                        server,
                        now,
                        cancellationToken)
                    .ConfigureAwait(false);
                if (!switched)
                {
                    return Current;
                }
            }

            await _localMarket.ApplyAsync(snapshot, cancellationToken)
                .ConfigureAwait(false);
            _errorMessage = _localMarket.Current.ErrorMessage;
            return Publish(now);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<ItemWindowServerSwitchResult> SwitchServerAsync(
        AlbionServerLocation server,
        DateTimeOffset? observedAt = null,
        CancellationToken cancellationToken = default)
    {
        ValidateServer(server);
        var now = observedAt ?? DateTimeOffset.UtcNow;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            if (server == _activeServer)
            {
                return new ItemWindowServerSwitchResult(
                    false,
                    null,
                    _localMarket.Current.LoadStatus,
                    Current);
            }

            var sourceSave = await _localMarket.SaveAsync(
                    now.UtcDateTime,
                    cancellationToken)
                .ConfigureAwait(false);
            if (sourceSave.Status != ItemWindowLocalMarketSaveStatus.Saved)
            {
                _errorMessage = sourceSave.ErrorMessage;
                return new ItemWindowServerSwitchResult(
                    false,
                    sourceSave.Status,
                    null,
                    Publish(now));
            }

            var switched = await SwitchServerCoreAsync(
                    server,
                    now,
                    cancellationToken,
                    sourceAlreadySaved: true)
                .ConfigureAwait(false);
            return new ItemWindowServerSwitchResult(
                switched,
                sourceSave.Status,
                switched ? _localMarket.Current.LoadStatus : null,
                Current);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<ItemWindowLocalMarketSaveResult> SaveAsync(
        DateTime? utcNow = null,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            var result = await _localMarket.SaveAsync(
                    utcNow,
                    cancellationToken)
                .ConfigureAwait(false);
            _errorMessage = result.ErrorMessage;
            Publish(DateTimeOffset.UtcNow);
            return result;
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _runtimeSource.Dispose();
        _activeApiSource.Dispose();
        _gate.Dispose();
    }

    private async Task<bool> SwitchServerCoreAsync(
        AlbionServerLocation server,
        DateTimeOffset now,
        CancellationToken cancellationToken,
        bool sourceAlreadySaved = false)
    {
        ValidateServer(server);
        if (!sourceAlreadySaved)
        {
            var save = await _localMarket.SaveAsync(
                    now.UtcDateTime,
                    cancellationToken)
                .ConfigureAwait(false);
            if (save.Status != ItemWindowLocalMarketSaveStatus.Saved)
            {
                _errorMessage = save.ErrorMessage;
                Publish(now);
                return false;
            }
        }

        var target = await ItemWindowLocalMarketService.CreateAsync(
                _storeFactory(server),
                cancellationToken)
            .ConfigureAwait(false);
        if (target.Current.LoadStatus == ItemWindowLocalMarketLoadStatus.Failed)
        {
            _errorMessage = target.Current.ErrorMessage;
            Publish(now);
            return false;
        }

        var apiSource = CreateApiSource(
            server,
            target,
            _httpClient,
            _baseUriResolver);
        var previousSource = _activeApiSource;
        await _runtimeSource.SwitchAsync(apiSource, cancellationToken)
            .ConfigureAwait(false);
        _activeApiSource = apiSource;
        _localMarket = target;
        _activeServer = server;
        _errorMessage = null;
        previousSource.Dispose();
        Publish(now);
        return true;
    }

    private ItemCatalogEntry? ResolveItem(ItemReference reference)
    {
        if (reference.ItemIndex > 0
            && _catalog.TryGet(reference.ItemIndex, out var indexed)
            && indexed is not null)
        {
            return indexed;
        }

        return !string.IsNullOrWhiteSpace(reference.UniqueName)
               && _catalog.TryGet(reference.UniqueName, out var named)
            ? named
            : null;
    }

    private ItemWindowFeatureSnapshot Publish(DateTimeOffset observedAt) =>
        Current = CreateSnapshot(observedAt);

    private ItemWindowFeatureSnapshot CreateSnapshot(
        DateTimeOffset observedAt) => new(
        _activeServer,
        _localMarket.Current,
        _sessions.ToArray(),
        _errorMessage,
        observedAt);

    private static AlbionDataItemWindowSource CreateApiSource(
        AlbionServerLocation server,
        ItemWindowLocalMarketService localMarket,
        HttpClient httpClient,
        Func<AlbionServerLocation, Uri> baseUriResolver) => new(
        baseUriResolver(server),
        localMarket.GetPricesAsync,
        httpClient);

    private static void ValidateServer(AlbionServerLocation server)
    {
        if (server is not (
            AlbionServerLocation.America
            or AlbionServerLocation.Asia
            or AlbionServerLocation.Europe))
        {
            throw new ArgumentOutOfRangeException(nameof(server));
        }
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }
}

internal sealed class SwitchableItemWindowRuntimeSource :
    IItemWindowRuntimeSource,
    IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IItemWindowRuntimeSource _current;
    private bool _disposed;

    public SwitchableItemWindowRuntimeSource(
        IItemWindowRuntimeSource current)
    {
        _current = current;
    }

    public Task<ItemWindowSourceResult<IReadOnlyList<ItemWindowMarketPrice>>>
        GetLocalPricesAsync(
            string itemUniqueName,
            CancellationToken cancellationToken) =>
        UseAsync(source => source.GetLocalPricesAsync(
            itemUniqueName,
            cancellationToken), cancellationToken);

    public Task<ItemWindowSourceResult<IReadOnlyList<ItemWindowMarketPrice>>>
        GetApiPricesAsync(
            string itemUniqueName,
            IReadOnlyList<string> locations,
            CancellationToken cancellationToken) =>
        UseAsync(source => source.GetApiPricesAsync(
            itemUniqueName,
            locations,
            cancellationToken), cancellationToken);

    public Task<ItemWindowSourceResult<
        IReadOnlyList<ItemWindowMarketHistory>>> GetHistoryAsync(
        ItemWindowHistoryRequest request,
        CancellationToken cancellationToken) =>
        UseAsync(source => source.GetHistoryAsync(request, cancellationToken),
            cancellationToken);

    public Task<ItemWindowSourceResult<int>> GetGoldPriceAsync(
        CancellationToken cancellationToken) =>
        UseAsync(source => source.GetGoldPriceAsync(cancellationToken),
            cancellationToken);

    public async Task SwitchAsync(
        IItemWindowRuntimeSource source,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _current = source;
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _gate.Dispose();
    }

    private async Task<T> UseAsync<T>(
        Func<IItemWindowRuntimeSource, Task<T>> operation,
        CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return await operation(_current).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }
}

internal sealed class DormantItemWindowPresentationHost :
    IItemWindowPresentationHost
{
    public static DormantItemWindowPresentationHost Instance { get; } = new();

    public Task ShowAsync(
        ItemWindowDesktopSession session,
        CancellationToken cancellationToken) =>
        Task.FromException(new InvalidOperationException(
            "The Item Window presentation host is not attached."));

    public Task ActivateAsync(
        ItemWindowDesktopSession session,
        CancellationToken cancellationToken) =>
        Task.FromException(new InvalidOperationException(
            "The Item Window presentation host is not attached."));

    public Task RefreshAsync(
        ItemWindowDesktopSession session,
        CancellationToken cancellationToken) =>
        Task.FromException(new InvalidOperationException(
            "The Item Window presentation host is not attached."));
}

internal sealed class DormantItemWindowClipboardHost : IItemWindowClipboardHost
{
    public static DormantItemWindowClipboardHost Instance { get; } = new();

    public Task SetTextAsync(
        string text,
        CancellationToken cancellationToken) =>
        Task.FromException(new InvalidOperationException(
            "The Item Window clipboard host is not attached."));
}

internal sealed class AvaloniaItemWindowClipboardHost :
    IItemWindowClipboardHost
{
    private readonly Window _owner;

    public AvaloniaItemWindowClipboardHost(Window owner)
    {
        _owner = owner;
    }

    public async Task SetTextAsync(
        string text,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var clipboard = _owner.Clipboard
                        ?? throw new InvalidOperationException(
                            "The desktop clipboard is unavailable.");
        await clipboard.SetTextAsync(text);
        cancellationToken.ThrowIfCancellationRequested();
    }
}

using System.Text.Json;
using StatisticsAnalysisTool.ApplicationCore.Dungeons;

namespace StatisticsAnalysisTool.ApplicationCore.StorageHistory;

public sealed class CurrentStorageHistoryStore
{
    public const string DefaultFileName = "Vaults.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public string FilePath { get; }

    public CurrentStorageHistoryStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        FilePath = Path.GetFullPath(filePath);
    }

    public async Task<List<CurrentVaultDto>> LoadAsync(
        CancellationToken cancellationToken = default)
    {
        if (!File.Exists(FilePath))
        {
            return [];
        }

        try
        {
            await using var stream = File.OpenRead(FilePath);
            var list = await JsonSerializer.DeserializeAsync<List<CurrentVaultDto>>(
                    stream,
                    JsonOptions,
                    cancellationToken)
                .ConfigureAwait(false);
            return list ?? [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return [];
        }
    }

    public async Task<bool> SaveAsync(
        IReadOnlyCollection<CurrentVaultDto> vaults,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(vaults);
        var tempPath = $"{FilePath}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
        try
        {
            var directory = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var bytes = JsonSerializer.SerializeToUtf8Bytes(vaults, JsonOptions);
            await using (var stream = new FileStream(
                             tempPath,
                             FileMode.CreateNew,
                             FileAccess.Write,
                             FileShare.None,
                             65_536,
                             FileOptions.Asynchronous))
            {
                await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
            }

            RestrictPermissions(tempPath);
            File.Move(tempPath, FilePath, overwrite: true);
            RestrictPermissions(FilePath);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        finally
        {
            try
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    private static void RestrictPermissions(string path)
    {
        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(
                path,
                UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }
}

public sealed class CurrentStorageHistorySessionHost
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CurrentStorageHistoryStore _store;
    private readonly CurrentStorageHistoryService _service = new();
    private bool _quiesced;
    private long _lastSavedRevision = -1;

    public CurrentStorageHistorySessionHost(CurrentStorageHistoryStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
    }

    public async Task<IReadOnlyList<CurrentVaultState>> LoadAsync(
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var dtos = await _store.LoadAsync(cancellationToken).ConfigureAwait(false);
            _service.LoadFromDtos(dtos);
            _lastSavedRevision = _service.PersistenceRevision;
            _quiesced = false;
            return _service.Vaults.ToArray();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SetCurrentVaultAsync(
        CurrentVaultInfoEvent? info,
        string? uniqueClusterName,
        string? mainLocationIndex,
        CurrentDungeonMapType mapType,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!_quiesced)
            {
                _service.SetOrAddCurrentVault(
                    info,
                    uniqueClusterName,
                    mainLocationIndex,
                    mapType);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task AddDiscoveredItemAsync(
        CurrentDiscoveredVaultItem item,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!_quiesced)
            {
                _service.AddDiscoveredItem(item);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<CurrentVaultState>> AddContainerAsync(
        CurrentItemContainerSnapshot container,
        Func<int, CurrentVaultItemMetadata?>? resolveItemMetadata = null,
        Func<string, string>? resolveMainLocation = null,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!_quiesced)
            {
                _service.AddContainer(
                    container,
                    resolveItemMetadata,
                    resolveMainLocation);
            }

            return _service.Vaults.ToArray();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<CurrentVaultSearchEntry>> SearchAsync(
        string? searchText,
        Func<int, CurrentVaultItemMetadata?>? resolveItemMetadata = null,
        Func<string, string>? resolveMainLocation = null,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return _service.Search(searchText, resolveItemMetadata, resolveMainLocation);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<bool> RemoveVaultAsync(
        string location,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return !_quiesced && _service.RemoveVault(location);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<bool> SaveAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await SaveIfDirtyLockedAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task QuiesceAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _quiesced = true;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<bool> StopAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _quiesced = true;
            return await SaveIfDirtyLockedAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<bool> SaveIfDirtyLockedAsync(CancellationToken cancellationToken)
    {
        var revision = _service.PersistenceRevision;
        if (_lastSavedRevision == revision)
        {
            return true;
        }

        var saved = await _store.SaveAsync(_service.ToDtos(), cancellationToken)
            .ConfigureAwait(false);
        if (saved)
        {
            _lastSavedRevision = revision;
        }

        return saved;
    }
}

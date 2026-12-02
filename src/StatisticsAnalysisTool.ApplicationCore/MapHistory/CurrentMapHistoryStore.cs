using System.Text.Json;
using StatisticsAnalysisTool.ApplicationCore.Dungeons;

namespace StatisticsAnalysisTool.ApplicationCore.MapHistory;

public sealed class CurrentMapHistoryStore
{
    public const string DefaultFileName = "Maphistory.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public string FilePath { get; }

    public CurrentMapHistoryStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        FilePath = Path.GetFullPath(filePath);
    }

    public async Task<List<CurrentClusterInfoDto>> LoadAsync(
        CancellationToken cancellationToken = default)
    {
        if (!File.Exists(FilePath))
        {
            return [];
        }

        try
        {
            await using var stream = File.OpenRead(FilePath);
            var list = await JsonSerializer.DeserializeAsync<List<CurrentClusterInfoDto>>(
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
        IReadOnlyCollection<CurrentClusterInfoDto> entries,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var tempPath = $"{FilePath}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
        try
        {
            var directory = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var bytes = JsonSerializer.SerializeToUtf8Bytes(entries, JsonOptions);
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

public sealed class CurrentMapHistorySessionHost
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CurrentMapHistoryStore _store;
    private readonly CurrentMapHistoryService _service = new();
    private bool _quiesced;
    private long _lastSavedRevision = -1;

    public CurrentMapHistorySessionHost(CurrentMapHistoryStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
    }

    public async Task<IReadOnlyList<CurrentClusterHistoryEntry>> LoadAsync(
        Func<string, CurrentWorldClusterMetadata?>? resolveWorld = null,
        CurrentMapHistoryLocalization? localization = null,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var dtos = await _store.LoadAsync(cancellationToken).ConfigureAwait(false);
            var wasTrimmed = _service.LoadFromDtos(dtos, resolveWorld, localization);
            _quiesced = false;
            if (wasTrimmed)
            {
                var trimmedSaved = await _store.SaveAsync(_service.ToDtos(), cancellationToken)
                    .ConfigureAwait(false);
                _lastSavedRevision = trimmedSaved ? _service.PersistenceRevision : -1;
            }
            else
            {
                _lastSavedRevision = _service.PersistenceRevision;
            }

            return _service.Entries;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task ChangeClusterInformationAsync(
        CurrentDungeonMapType mapType,
        Guid? mapGuid,
        string? clusterIndex,
        string? instanceName,
        string? worldMapDataType,
        byte[]? dungeonInformation,
        string? mainClusterIndex,
        Func<string, CurrentWorldClusterMetadata?>? resolveWorld = null,
        CurrentMapHistoryLocalization? localization = null,
        DateTime? observedUtc = null,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!_quiesced)
            {
                _service.ChangeClusterInformation(
                    mapType,
                    mapGuid,
                    clusterIndex,
                    instanceName,
                    worldMapDataType,
                    dungeonInformation,
                    mainClusterIndex,
                    resolveWorld,
                    localization,
                    observedUtc);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<CurrentClusterHistoryEntry?> SetJoinClusterInformationAsync(
        string? index,
        string? sourceClusterIndex,
        Guid? mapGuid,
        CurrentDungeonMapType mapType,
        bool isTrackingAllowed,
        Func<string, CurrentWorldClusterMetadata?>? resolveWorld = null,
        CurrentMapHistoryLocalization? localization = null,
        DateTime? observedUtc = null,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_quiesced)
            {
                return null;
            }

            return _service.SetJoinClusterInformation(
                index,
                sourceClusterIndex,
                mapGuid,
                mapType,
                isTrackingAllowed,
                resolveWorld,
                localization,
                observedUtc);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<bool> ClearAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_quiesced)
            {
                return false;
            }

            _service.Clear();
            var revision = _service.PersistenceRevision;
            var saved = await _store.SaveAsync(_service.ToDtos(), cancellationToken)
                .ConfigureAwait(false);
            if (saved)
            {
                _lastSavedRevision = revision;
            }

            return saved;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<CurrentClusterHistoryEntry>> GetEntriesAsync(
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return _service.Entries;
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

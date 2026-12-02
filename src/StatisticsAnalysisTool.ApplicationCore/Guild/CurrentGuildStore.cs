using System.Text.Json;

namespace StatisticsAnalysisTool.ApplicationCore.Guild;

public sealed class CurrentGuildStore
{
    public const string DefaultFileName = "Guild.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public string FilePath { get; }

    public CurrentGuildStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        FilePath = Path.GetFullPath(filePath);
    }

    public async Task<CurrentGuildDto> LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(FilePath))
        {
            return new CurrentGuildDto();
        }

        try
        {
            await using var stream = File.OpenRead(FilePath);
            var dto = await JsonSerializer.DeserializeAsync<CurrentGuildDto>(
                    stream,
                    JsonOptions,
                    cancellationToken)
                .ConfigureAwait(false);
            return dto ?? new CurrentGuildDto();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new CurrentGuildDto();
        }
    }

    public async Task<bool> SaveAsync(
        CurrentGuildDto dto,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);
        var tempPath = $"{FilePath}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
        try
        {
            var directory = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var bytes = JsonSerializer.SerializeToUtf8Bytes(dto, JsonOptions);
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

public sealed class CurrentGuildSessionHost
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CurrentGuildStore _store;
    private readonly CurrentGuildService _service = new();
    private bool _quiesced;
    private long _lastSavedRevision = -1;

    public CurrentGuildSessionHost(CurrentGuildStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
    }

    public async Task<CurrentGuildSnapshot> LoadAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var dto = await _store.LoadAsync(cancellationToken).ConfigureAwait(false);
            _service.LoadFromDto(dto);
            _lastSavedRevision = _service.PersistenceRevision;
            _quiesced = false;
            return _service.CreateSnapshot();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<CurrentGuildSnapshot> SetTabIdAsync(
        int tabId,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!_quiesced)
            {
                _service.SetTabId(tabId);
            }

            return _service.CreateSnapshot();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<(int AddedCount, CurrentGuildSnapshot Snapshot)> AddSiphonedEnergyEntriesAsync(
        string? guildName,
        IReadOnlyList<string> usernames,
        IReadOnlyList<long> quantitiesInternal,
        IReadOnlyList<long> timestamps,
        bool isTrackingActive,
        bool isManualEntry = false,
        DateTime? observedUtc = null,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var added = _quiesced
                ? 0
                : _service.AddSiphonedEnergyEntries(
                    guildName,
                    usernames,
                    quantitiesInternal,
                    timestamps,
                    isTrackingActive,
                    isManualEntry,
                    observedUtc);
            return (added, _service.CreateSnapshot());
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<(bool Added, CurrentGuildSnapshot Snapshot)> AddManualEntryAsync(
        string? guildName,
        string? characterName,
        long quantity,
        CurrentEnergyOperator energyOperator,
        DateTime? observedUtc = null,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var added = !_quiesced
                        && _service.AddManualEntry(
                            guildName,
                            characterName,
                            quantity,
                            energyOperator,
                            observedUtc);
            return (added, _service.CreateSnapshot());
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<CurrentGuildSnapshot> GetSnapshotAsync(
        string? overviewNameFilter = null,
        string? detailsNameFilter = null,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return _service.CreateSnapshot(overviewNameFilter, detailsNameFilter);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<string> ExportAsCsvAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return _service.ExportAsCsv();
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

        var saved = await _store.SaveAsync(_service.ToDto(), cancellationToken)
            .ConfigureAwait(false);
        if (saved)
        {
            _lastSavedRevision = revision;
        }

        return saved;
    }
}

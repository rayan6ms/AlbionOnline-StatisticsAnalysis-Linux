using System.Text.Json;
using System.Text.Json.Serialization;

namespace StatisticsAnalysisTool.ApplicationCore.DamageMeter;

public sealed record CurrentDamageMeterStoredSnapshot(
    Guid StorageId,
    CurrentDamageMeterSnapshotDto Snapshot,
    bool IsLoaded = true,
    bool IsPersisted = false);

public sealed class CurrentDamageMeterSnapshotStorage
{
    public const string DefaultDirectoryName = "DamageMeterSnapshots";
    public const string IndexFileName = "index.json";
    private const string SnapshotFilePrefix = "snapshot-";
    private const string JsonFileExtension = ".json";
    private const int BufferSize = 65_536;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
    };

    private bool _canDeleteOrphanFiles = true;

    public CurrentDamageMeterSnapshotStorage(string snapshotsDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(snapshotsDirectory);
        SnapshotsDirectory = Path.GetFullPath(snapshotsDirectory);
        IndexFilePath = Path.Combine(SnapshotsDirectory, IndexFileName);
    }

    public string SnapshotsDirectory { get; }
    public string IndexFilePath { get; }
    public bool CanDeleteOrphanFiles => _canDeleteOrphanFiles;

    public async Task<IReadOnlyList<CurrentDamageMeterSnapshotIndexEntryDto>>
        LoadIndexAsync(
            string? legacyFilePath = null,
            Func<int, string?>? resolveItemUniqueName = null,
            CancellationToken cancellationToken = default)
    {
        _canDeleteOrphanFiles = true;
        Directory.CreateDirectory(SnapshotsDirectory);

        var (indexLoaded, indexEntries) = await TryLoadIndexFileAsync(
                cancellationToken)
            .ConfigureAwait(false);
        var recovered = await RecoverSnapshotFilesAsync(
                indexEntries,
                indexLoaded,
                cancellationToken)
            .ConfigureAwait(false);
        var migrated = await MigrateLegacyFileAsync(
                legacyFilePath,
                recovered,
                resolveItemUniqueName,
                cancellationToken)
            .ConfigureAwait(false);

        if (!File.Exists(IndexFilePath)
            && !await SaveIndexFileAsync(migrated, cancellationToken)
                .ConfigureAwait(false))
        {
            _canDeleteOrphanFiles = false;
        }

        return migrated
            .OrderByDescending(x => x.Timestamp)
            .ToArray();
    }

    public async Task<CurrentDamageMeterSnapshotDto?> LoadSnapshotAsync(
        Guid storageId,
        Func<int, string?>? resolveItemUniqueName = null,
        CancellationToken cancellationToken = default)
    {
        if (storageId == Guid.Empty)
        {
            return null;
        }

        var path = GetSnapshotFilePath(storageId);
        if (!File.Exists(path))
        {
            return null;
        }

        var (loaded, dto) = await TryReadJsonAsync<CurrentDamageMeterSnapshotDto>(
                path,
                cancellationToken)
            .ConfigureAwait(false);
        if (!loaded || !IsValidSnapshot(dto))
        {
            return null;
        }

        CurrentDamageMeterSnapshotMigration.Migrate(dto, resolveItemUniqueName);
        return dto;
    }

    public async Task<IReadOnlyList<CurrentDamageMeterSnapshotIndexEntryDto>>
        SaveAsync(
            IEnumerable<CurrentDamageMeterStoredSnapshot> snapshots,
            CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshots);
        Directory.CreateDirectory(SnapshotsDirectory);

        var storedEntries = new List<CurrentDamageMeterSnapshotIndexEntryDto>();
        var usedIds = new HashSet<Guid>();

        foreach (var item in snapshots)
        {
            if (item?.Snapshot is null || !IsValidSnapshot(item.Snapshot))
            {
                continue;
            }

            var id = item.StorageId;
            var isPersisted = item.IsPersisted;
            if (id == Guid.Empty || !usedIds.Add(id))
            {
                id = Guid.NewGuid();
                usedIds.Add(id);
                isPersisted = false;
            }

            var path = GetSnapshotFilePath(id);
            if ((!isPersisted || !File.Exists(path)) && item.IsLoaded)
            {
                isPersisted = await WriteAtomicAsync(
                        path,
                        item.Snapshot,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            if (isPersisted && File.Exists(path))
            {
                storedEntries.Add(new CurrentDamageMeterSnapshotIndexEntryDto
                {
                    Id = id,
                    Timestamp = item.Snapshot.Timestamp,
                    Location = item.Snapshot.Location ?? string.Empty,
                    IsAutoSave = item.Snapshot.IsAutoSave
                });
            }
        }

        var ordered = storedEntries
            .OrderByDescending(x => x.Timestamp)
            .ToList();
        if (!await SaveIndexFileAsync(ordered, cancellationToken)
                .ConfigureAwait(false))
        {
            return ordered;
        }

        if (_canDeleteOrphanFiles)
        {
            DeleteOrphanSnapshotFiles(ordered.Select(x => x.Id));
        }

        return ordered;
    }

    public string GetSnapshotFilePath(Guid snapshotId)
    {
        return Path.Combine(
            SnapshotsDirectory,
            $"{SnapshotFilePrefix}{snapshotId:N}{JsonFileExtension}");
    }

    private async Task<(bool Loaded, List<CurrentDamageMeterSnapshotIndexEntryDto> Entries)>
        TryLoadIndexFileAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(IndexFilePath))
        {
            return (true, []);
        }

        var (loaded, entries) = await TryReadJsonAsync<
                List<CurrentDamageMeterSnapshotIndexEntryDto>>(
                IndexFilePath,
                cancellationToken)
            .ConfigureAwait(false);
        if (!loaded || !IsValidIndex(entries))
        {
            return (false, []);
        }

        return (true, entries!);
    }

    private async Task<List<CurrentDamageMeterSnapshotIndexEntryDto>>
        RecoverSnapshotFilesAsync(
            IReadOnlyCollection<CurrentDamageMeterSnapshotIndexEntryDto> indexEntries,
            bool indexLoaded,
            CancellationToken cancellationToken)
    {
        var entries = indexEntries
            .Where(x => File.Exists(GetSnapshotFilePath(x.Id)))
            .ToList();
        var knownIds = entries.Select(x => x.Id).ToHashSet();
        var indexChanged = !indexLoaded || entries.Count != indexEntries.Count;

        foreach (var path in Directory.EnumerateFiles(
                     SnapshotsDirectory,
                     $"{SnapshotFilePrefix}*{JsonFileExtension}"))
        {
            if (!TryGetSnapshotId(path, out var snapshotId)
                || knownIds.Contains(snapshotId))
            {
                continue;
            }

            var (loaded, dto) = await TryReadJsonAsync<
                    CurrentDamageMeterSnapshotDto>(
                    path,
                    cancellationToken)
                .ConfigureAwait(false);
            if (!loaded || !IsValidSnapshot(dto))
            {
                _canDeleteOrphanFiles = false;
                continue;
            }

            entries.Add(new CurrentDamageMeterSnapshotIndexEntryDto
            {
                Id = snapshotId,
                Timestamp = dto!.Timestamp,
                Location = dto.Location ?? string.Empty,
                IsAutoSave = dto.IsAutoSave
            });
            knownIds.Add(snapshotId);
            indexChanged = true;
        }

        if (indexChanged
            && !await SaveIndexFileAsync(entries, cancellationToken)
                .ConfigureAwait(false))
        {
            _canDeleteOrphanFiles = false;
        }

        return entries;
    }

    private async Task<List<CurrentDamageMeterSnapshotIndexEntryDto>>
        MigrateLegacyFileAsync(
            string? legacyFilePath,
            IReadOnlyCollection<CurrentDamageMeterSnapshotIndexEntryDto> indexEntries,
            Func<int, string?>? resolveItemUniqueName,
            CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(legacyFilePath)
            || !File.Exists(legacyFilePath))
        {
            return indexEntries.ToList();
        }

        var (loaded, legacySnapshots) = await TryReadJsonAsync<
                List<CurrentDamageMeterSnapshotDto>>(
                legacyFilePath,
                cancellationToken)
            .ConfigureAwait(false);
        if (!loaded
            || legacySnapshots is null
            || legacySnapshots.Any(x => !IsValidSnapshot(x)))
        {
            return indexEntries.ToList();
        }

        CurrentDamageMeterSnapshotMigration.Migrate(
            legacySnapshots,
            resolveItemUniqueName);
        var entries = indexEntries.ToList();

        for (var index = 0; index < legacySnapshots.Count; index++)
        {
            var legacySnapshot = legacySnapshots[index];
            var snapshotId = CurrentDamageMeterRules.CreateLegacySnapshotId(
                legacySnapshot.Timestamp,
                legacySnapshot.Location,
                legacySnapshot.IsAutoSave,
                index);
            if (entries.Any(x => x.Id == snapshotId))
            {
                continue;
            }

            var path = GetSnapshotFilePath(snapshotId);
            var saved = await WriteAtomicAsync(
                    path,
                    legacySnapshot,
                    cancellationToken)
                .ConfigureAwait(false);
            if (!saved)
            {
                _canDeleteOrphanFiles = false;
                return indexEntries.ToList();
            }

            entries.Add(new CurrentDamageMeterSnapshotIndexEntryDto
            {
                Id = snapshotId,
                Timestamp = legacySnapshot.Timestamp,
                Location = legacySnapshot.Location ?? string.Empty,
                IsAutoSave = legacySnapshot.IsAutoSave
            });
        }

        if (!await SaveIndexFileAsync(entries, cancellationToken)
                .ConfigureAwait(false))
        {
            _canDeleteOrphanFiles = false;
            return indexEntries.ToList();
        }

        TryDelete(legacyFilePath);
        TryDelete(legacyFilePath + ".tmp");
        TryDelete(legacyFilePath + ".ready");
        return entries;
    }

    private async Task<bool> SaveIndexFileAsync(
        IEnumerable<CurrentDamageMeterSnapshotIndexEntryDto> entries,
        CancellationToken cancellationToken)
    {
        var ordered = entries
            .OrderByDescending(x => x.Timestamp)
            .ToList();
        if (!IsValidIndex(ordered))
        {
            return false;
        }

        return await WriteAtomicAsync(IndexFilePath, ordered, cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<bool> WriteAtomicAsync<T>(
        string path,
        T value,
        CancellationToken cancellationToken)
    {
        var tempPath = $"{path}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
        try
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var bytes = JsonSerializer.SerializeToUtf8Bytes(value, JsonOptions);
            await using (var stream = new FileStream(
                             tempPath,
                             FileMode.CreateNew,
                             FileAccess.Write,
                             FileShare.None,
                             BufferSize,
                             FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                await stream.WriteAsync(bytes, cancellationToken)
                    .ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken)
                    .ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
            }

            RestrictPermissions(tempPath);
            File.Move(tempPath, path, overwrite: true);
            RestrictPermissions(path);
            return true;
        }
        catch (Exception ex) when (
            ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        finally
        {
            TryDelete(tempPath);
        }
    }

    private static async Task<(bool Loaded, T? Value)> TryReadJsonAsync<T>(
        string path,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                BufferSize,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            var value = await JsonSerializer.DeserializeAsync<T>(
                    stream,
                    JsonOptions,
                    cancellationToken)
                .ConfigureAwait(false);
            return (value is not null, value);
        }
        catch (Exception ex) when (
            ex is IOException
                or UnauthorizedAccessException
                or JsonException
                or NotSupportedException)
        {
            return (false, default);
        }
    }

    private void DeleteOrphanSnapshotFiles(IEnumerable<Guid> referencedIds)
    {
        var referenced = referencedIds.ToHashSet();
        foreach (var path in Directory.EnumerateFiles(
                     SnapshotsDirectory,
                     $"{SnapshotFilePrefix}*{JsonFileExtension}"))
        {
            if (TryGetSnapshotId(path, out var id) && !referenced.Contains(id))
            {
                TryDelete(path);
            }
        }
    }

    private static bool TryGetSnapshotId(string path, out Guid snapshotId)
    {
        snapshotId = Guid.Empty;
        var fileName = Path.GetFileNameWithoutExtension(path);
        return fileName.StartsWith(
                   SnapshotFilePrefix,
                   StringComparison.OrdinalIgnoreCase)
               && Guid.TryParseExact(
                   fileName[SnapshotFilePrefix.Length..],
                   "N",
                   out snapshotId);
    }

    private static bool IsValidIndex(
        List<CurrentDamageMeterSnapshotIndexEntryDto>? entries)
    {
        return entries is not null
               && entries.All(x =>
                   x is not null
                   && x.Id != Guid.Empty
                   && x.Timestamp != default)
               && entries.Select(x => x.Id).Distinct().Count() == entries.Count;
    }

    private static bool IsValidSnapshot(CurrentDamageMeterSnapshotDto? snapshot)
    {
        return snapshot is not null && snapshot.Timestamp != default;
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

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (
            ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}

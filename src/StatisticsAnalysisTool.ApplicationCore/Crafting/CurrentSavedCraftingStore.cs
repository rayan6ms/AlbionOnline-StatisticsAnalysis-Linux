using System.Text.Json;

namespace StatisticsAnalysisTool.ApplicationCore.Crafting;

public sealed class CurrentSavedCraftingStore
{
    public const string DefaultFileName = "Craftings.json";
    public const string LegacyNotesFileName = "CraftingNotes.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private sealed class LegacyCraftingNote
    {
        public string? UniqueItemName { get; set; }
        public string? Note { get; set; }
    }

    public string FilePath { get; }
    public string LegacyNotesFilePath { get; }

    public CurrentSavedCraftingStore(
        string filePath,
        string? legacyNotesFilePath = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        FilePath = Path.GetFullPath(filePath);
        LegacyNotesFilePath = string.IsNullOrWhiteSpace(legacyNotesFilePath)
            ? Path.Combine(
                Path.GetDirectoryName(FilePath) ?? string.Empty,
                LegacyNotesFileName)
            : Path.GetFullPath(legacyNotesFilePath);
    }

    public async Task<List<CurrentSavedCraftingDto>> LoadAsync(
        CancellationToken cancellationToken = default)
    {
        var craftings = new List<CurrentSavedCraftingDto>();
        if (File.Exists(FilePath))
        {
            try
            {
                await using var stream = File.OpenRead(FilePath);
                var loaded = await JsonSerializer.DeserializeAsync<List<CurrentSavedCraftingDto>>(
                        stream,
                        JsonOptions,
                        cancellationToken)
                    .ConfigureAwait(false);
                if (loaded is not null)
                {
                    craftings = loaded;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                craftings = [];
            }
        }

        await MigrateLegacyNotesAsync(craftings, cancellationToken).ConfigureAwait(false);
        return craftings;
    }

    public async Task<bool> SaveAsync(
        IEnumerable<CurrentSavedCraftingDto> craftings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(craftings);
        var ordered = craftings
            .Where(x => x is not null)
            .OrderByDescending(x => x.LastChangedUtc)
            .ToList();

        var tempPath = $"{FilePath}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
        try
        {
            var directory = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var bytes = JsonSerializer.SerializeToUtf8Bytes(ordered, JsonOptions);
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
            TryDelete(tempPath);
        }
    }

    private async Task MigrateLegacyNotesAsync(
        List<CurrentSavedCraftingDto> craftings,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(LegacyNotesFilePath))
        {
            return;
        }

        List<LegacyCraftingNote>? legacyNotes = null;
        try
        {
            await using var stream = File.OpenRead(LegacyNotesFilePath);
            legacyNotes = await JsonSerializer.DeserializeAsync<List<LegacyCraftingNote>>(
                    stream,
                    JsonOptions,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return;
        }

        var migrated = ApplyLegacyNotes(craftings, legacyNotes);
        var hasLegacyEntries = legacyNotes is { Count: > 0 };
        var canDelete = !hasLegacyEntries;
        if (migrated)
        {
            canDelete = await SaveAsync(craftings, cancellationToken).ConfigureAwait(false);
        }

        if (canDelete)
        {
            TryDelete(LegacyNotesFilePath);
            TryDelete(LegacyNotesFilePath + ".tmp");
        }
    }

    private static bool ApplyLegacyNotes(
        List<CurrentSavedCraftingDto> craftings,
        List<LegacyCraftingNote>? legacyNotes)
    {
        if (craftings.Count == 0 || legacyNotes is null || legacyNotes.Count == 0)
        {
            return false;
        }

        var notesByItem = legacyNotes
            .Where(x => !string.IsNullOrWhiteSpace(x.UniqueItemName)
                        && !string.IsNullOrWhiteSpace(x.Note))
            .GroupBy(x => x.UniqueItemName!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(x => x.Key, x => x.Last().Note!, StringComparer.OrdinalIgnoreCase);

        var migrated = false;
        foreach (var crafting in craftings.Where(x => x is not null && string.IsNullOrWhiteSpace(x.Notes)))
        {
            if (string.IsNullOrWhiteSpace(crafting.ItemUniqueName)
                || !notesByItem.TryGetValue(crafting.ItemUniqueName, out var note))
            {
                continue;
            }

            crafting.Notes = note;
            migrated = true;
        }

        return migrated;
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
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}

public sealed class CurrentSavedCraftingSessionHost
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CurrentSavedCraftingStore _store;
    private readonly List<CurrentSavedCraftingDto> _craftings = [];
    private bool _quiesced;

    public CurrentSavedCraftingSessionHost(CurrentSavedCraftingStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
    }

    public async Task<IReadOnlyList<CurrentSavedCraftingDto>> LoadAsync(
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var loaded = await _store.LoadAsync(cancellationToken).ConfigureAwait(false);
            _craftings.Clear();
            _craftings.AddRange(loaded.OrderByDescending(x => x.LastChangedUtc));
            _quiesced = false;
            return _craftings.ToArray();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<bool> UpsertAsync(
        CurrentSavedCraftingDto crafting,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(crafting);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_quiesced)
            {
                return false;
            }

            var existingIndex = _craftings.FindIndex(x => x.Id == crafting.Id);
            if (existingIndex >= 0)
            {
                _craftings[existingIndex] = crafting;
            }
            else
            {
                _craftings.Add(crafting);
            }

            _craftings.Sort((a, b) => b.LastChangedUtc.CompareTo(a.LastChangedUtc));
            return true;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<bool> DeleteAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return !_quiesced && _craftings.RemoveAll(x => x.Id == id) > 0;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<CurrentSavedCraftingDto>> GetAllAsync(
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return _craftings.ToArray();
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
            return await _store.SaveAsync(_craftings, cancellationToken)
                .ConfigureAwait(false);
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
            return await _store.SaveAsync(_craftings, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }
}

using System.Globalization;
using System.Text;
using System.Text.Json;

namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public sealed record LootComparatorStoredState(
    string Name,
    DateTimeOffset CreatedAt,
    string DirectoryPath,
    string ChestLogFilePath,
    string LootLogFilePath,
    int ChestLogEntryCount,
    int LootLogEntryCount);

public sealed record LootComparatorStoredStateSources(
    LootComparatorStoredState State,
    LootComparatorStateSources Sources);

public sealed class LootComparatorStateStore
{
    private const string ChestLogFileName = "chest-logs.csv";
    private const string LootLogFileName = "loot-logs.csv";
    private const string MetadataFileName = "meta.json";
    private const string ChestLogHeader =
        "Date,Player,Item,Enchantment,Quality,Amount";
    private const string LootLogHeader =
        "timestamp_utc;looted_by__alliance;looted_by__guild;"
        + "looted_by__name;item_id;item_name;quantity;"
        + "looted_from__alliance;looted_from__guild;looted_from__name;"
        + "died;died_player_guild;killed_by;killed_by_guild;"
        + "average_est_market_value;cluster";
    private static readonly Encoding Utf8WithoutBom =
        new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };
    private readonly string _rootDirectory;

    public LootComparatorStateStore(string rootDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootDirectory);
        _rootDirectory = Path.GetFullPath(rootDirectory);
    }

    public string RootDirectory => _rootDirectory;

    public LootComparatorStoredState Save(
        string name,
        LootComparatorSnapshot snapshot,
        DateTimeOffset? createdAt = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var trimmedName = name?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmedName))
        {
            throw new ArgumentException(
                "A loot comparator save name is required.",
                nameof(name));
        }

        var chestItems = snapshot.ChestLogEntries.ToArray();
        var lootItems = snapshot.Players
            .SelectMany(player => player.Items
                .Where(item => !item.IsFromChestLog)
                .Select(item => new StoredLootItem(player, item)))
            .ToArray();
        if (chestItems.Length == 0 && lootItems.Length == 0)
        {
            throw new InvalidOperationException(
                "At least one chest or loot log entry is required.");
        }

        var now = createdAt ?? DateTimeOffset.Now;
        Directory.CreateDirectory(_rootDirectory);
        RestrictDirectory(_rootDirectory);
        var stateDirectory = CreateStateDirectory(now);
        try
        {
            return WriteState(
                stateDirectory,
                trimmedName,
                now,
                chestItems,
                lootItems);
        }
        catch
        {
            TryDeleteIncompleteState(stateDirectory);
            throw;
        }
    }

    public IReadOnlyList<LootComparatorStoredState> GetAll()
    {
        if (!Directory.Exists(_rootDirectory))
        {
            return [];
        }

        var states = new List<LootComparatorStoredState>();
        foreach (var directory in Directory.EnumerateDirectories(
                     _rootDirectory))
        {
            try
            {
                var metadataPath = Path.Combine(directory, MetadataFileName);
                var chestPath = Path.Combine(directory, ChestLogFileName);
                var lootPath = Path.Combine(directory, LootLogFileName);
                if (!File.Exists(metadataPath)
                    || !File.Exists(chestPath)
                    || !File.Exists(lootPath))
                {
                    continue;
                }

                var metadata = JsonSerializer.Deserialize<StateMetadata>(
                    File.ReadAllText(metadataPath),
                    JsonOptions);
                if (!IsValid(metadata))
                {
                    continue;
                }

                states.Add(CreateState(directory, metadata!));
            }
            catch (Exception ex) when (
                ex is IOException
                    or UnauthorizedAccessException
                    or JsonException)
            {
            }
        }

        return states
            .OrderByDescending(state => state.CreatedAt)
            .ThenBy(
                state => state.Name,
                StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
    }

    public LootComparatorStoredStateSources Read(
        LootComparatorStoredState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var stateDirectory = ValidateStateDirectory(state.DirectoryPath);
        var chestPath = Path.Combine(stateDirectory, ChestLogFileName);
        var lootPath = Path.Combine(stateDirectory, LootLogFileName);
        var chestContent = state.ChestLogEntryCount > 0
            ? File.ReadAllText(chestPath)
            : string.Empty;
        var lootContent = state.LootLogEntryCount > 0
            ? File.ReadAllText(lootPath)
            : string.Empty;
        return new LootComparatorStoredStateSources(
            state,
            new LootComparatorStateSources(
                chestContent,
                state.ChestLogEntryCount,
                lootContent,
                state.LootLogEntryCount));
    }

    public bool Delete(LootComparatorStoredState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var stateDirectory = ValidateStateDirectory(state.DirectoryPath);
        if (!Directory.Exists(stateDirectory))
        {
            return false;
        }

        Directory.Delete(stateDirectory, recursive: true);
        return true;
    }

    private LootComparatorStoredState WriteState(
        string stateDirectory,
        string name,
        DateTimeOffset createdAt,
        IReadOnlyCollection<LootComparatorChestLogEntry> chestItems,
        IReadOnlyCollection<StoredLootItem> lootItems)
    {
        var chestPath = Path.Combine(stateDirectory, ChestLogFileName);
        var lootPath = Path.Combine(stateDirectory, LootLogFileName);
        var metadataPath = Path.Combine(stateDirectory, MetadataFileName);
        File.WriteAllText(
            chestPath,
            CreateChestFile(chestItems),
            Utf8WithoutBom);
        File.WriteAllText(
            lootPath,
            CreateLootFile(lootItems),
            Utf8WithoutBom);
        var metadata = new StateMetadata
        {
            Name = name,
            CreatedAt = createdAt,
            ChestLogEntryCount = chestItems.Count,
            LootLogEntryCount = lootItems.Count
        };
        File.WriteAllText(
            metadataPath,
            JsonSerializer.Serialize(metadata, JsonOptions),
            Utf8WithoutBom);
        RestrictFile(chestPath);
        RestrictFile(lootPath);
        RestrictFile(metadataPath);
        return CreateState(stateDirectory, metadata);
    }

    private string CreateStateDirectory(DateTimeOffset createdAt)
    {
        var baseName = createdAt.ToString(
            "yyyy-MM-dd_HH-mm-ss-fffffff",
            CultureInfo.InvariantCulture);
        var path = Path.Combine(_rootDirectory, baseName);
        var suffix = 1;
        while (Directory.Exists(path))
        {
            path = Path.Combine(_rootDirectory, $"{baseName}-{suffix++}");
        }

        Directory.CreateDirectory(path);
        RestrictDirectory(path);
        return path;
    }

    private string ValidateStateDirectory(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var fullPath = Path.GetFullPath(path);
        var parent = Directory.GetParent(fullPath)?.FullName;
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        if (!string.Equals(parent, _rootDirectory, comparison))
        {
            throw new InvalidOperationException(
                "The loot comparator save directory is outside the active "
                + "server save directory.");
        }

        return fullPath;
    }

    private static string CreateChestFile(
        IEnumerable<LootComparatorChestLogEntry> items)
    {
        var lines = new List<string> { ChestLogHeader };
        lines.AddRange(items.Select(item => string.Join(",",
            Escape(
                item.Timestamp.UtcDateTime.ToString(
                    "yyyy-MM-dd HH:mm:ss",
                    CultureInfo.InvariantCulture),
                ','),
            Escape(item.PlayerName, ','),
            Escape(item.LocalizedName, ','),
            item.Enchantment.ToString(CultureInfo.InvariantCulture),
            item.Quality.ToString(CultureInfo.InvariantCulture),
            item.Quantity.ToString(CultureInfo.InvariantCulture))));
        return string.Join(Environment.NewLine, lines);
    }

    private static string CreateLootFile(
        IEnumerable<StoredLootItem> items)
    {
        var lines = new List<string> { LootLogHeader };
        lines.AddRange(items.Select(entry =>
        {
            var item = entry.Item;
            var identifier = string.IsNullOrWhiteSpace(item.ItemIdentifier)
                ? string.IsNullOrWhiteSpace(item.UniqueName)
                    ? item.ItemIndex.ToString(CultureInfo.InvariantCulture)
                    : item.UniqueName
                : item.ItemIdentifier;
            return string.Join(";",
                Escape(item.PickupTime.UtcDateTime.ToString("O"), ';'),
                Escape(entry.Player.PlayerAlliance, ';'),
                Escape(entry.Player.PlayerGuild, ';'),
                Escape(item.LootedByName, ';'),
                Escape(identifier, ';'),
                Escape(item.DisplayName, ';'),
                item.Quantity.ToString(CultureInfo.InvariantCulture),
                string.Empty,
                Escape(item.LootedFromGuild, ';'),
                Escape(item.LootedFromName, ';'),
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty,
                Escape(item.ClusterName, ';'));
        }));
        return string.Join(Environment.NewLine, lines);
    }

    private static string Escape(string? value, char delimiter)
    {
        value ??= string.Empty;
        if (!value.Contains(delimiter)
            && !value.Contains('"')
            && !value.Contains('\r')
            && !value.Contains('\n'))
        {
            return value;
        }

        return $"\"{value.Replace("\"", "\"\"")}\"";
    }

    private static bool IsValid(StateMetadata? metadata) =>
        metadata is not null
        && !string.IsNullOrWhiteSpace(metadata.Name)
        && metadata.CreatedAt != default
        && metadata.ChestLogEntryCount >= 0
        && metadata.LootLogEntryCount >= 0
        && metadata.ChestLogEntryCount + metadata.LootLogEntryCount > 0;

    private static LootComparatorStoredState CreateState(
        string directory,
        StateMetadata metadata)
    {
        return new LootComparatorStoredState(
            metadata.Name,
            metadata.CreatedAt,
            Path.GetFullPath(directory),
            Path.Combine(directory, ChestLogFileName),
            Path.Combine(directory, LootLogFileName),
            metadata.ChestLogEntryCount,
            metadata.LootLogEntryCount);
    }

    private static void TryDeleteIncompleteState(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
        catch (Exception)
        {
        }
    }

    private static void RestrictDirectory(string path)
    {
        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(
                path,
                UnixFileMode.UserRead
                | UnixFileMode.UserWrite
                | UnixFileMode.UserExecute);
        }
    }

    private static void RestrictFile(string path)
    {
        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(
                path,
                UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    private sealed record StoredLootItem(
        LootComparatorPlayerSnapshot Player,
        LootComparatorItemSnapshot Item);

    private sealed class StateMetadata
    {
        public string Name { get; init; } = string.Empty;
        public DateTimeOffset CreatedAt { get; init; }
        public int ChestLogEntryCount { get; init; }
        public int LootLogEntryCount { get; init; }
    }
}

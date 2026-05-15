using System.Text.Json;
using System.Text.Json.Serialization;
using StatisticsAnalysisTool.ApplicationCore.GameData;

namespace StatisticsAnalysisTool.ApplicationCore.Items;

public sealed record ItemSearchActiveAlert(
    string UniqueName,
    int MinSellUndercutPrice);

public sealed record ItemSearchStoredUserState(
    IReadOnlySet<string> FavoriteUniqueNames,
    IReadOnlyDictionary<string, ItemSearchActiveAlert> ActiveAlerts)
{
    public static ItemSearchStoredUserState Empty { get; } = new(
        new HashSet<string>(StringComparer.Ordinal),
        new Dictionary<string, ItemSearchActiveAlert>(StringComparer.Ordinal));
}

public enum ItemSearchUserStateChangeStatus
{
    Applied,
    Unchanged,
    Rejected,
    SaveFailed
}

public sealed record ItemSearchUserStateChange(
    ItemSearchUserStateChangeStatus Status,
    ItemSearchStoredUserState State,
    string? ErrorMessage = null);

/// <summary>
/// Reads and writes the two server-scoped files used by the Windows Item
/// Search. The JSON shapes intentionally remain a string array and an array
/// of { UniqueName, MinSellUndercutPrice } objects.
/// </summary>
public sealed class ItemSearchUserStateStore
{
    private static readonly JsonSerializerOptions JsonOptions = new();

    public ItemSearchUserStateStore(
        string favoriteItemsPath,
        string activeAlertsPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(favoriteItemsPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(activeAlertsPath);
        FavoriteItemsPath = Path.GetFullPath(favoriteItemsPath);
        ActiveAlertsPath = Path.GetFullPath(activeAlertsPath);
    }

    public string FavoriteItemsPath { get; }
    public string ActiveAlertsPath { get; }

    public ItemSearchStoredUserState Load()
    {
        var favorites = LoadFavorites(FavoriteItemsPath);
        var alerts = LoadAlerts(ActiveAlertsPath);
        return new ItemSearchStoredUserState(favorites, alerts);
    }

    public bool SaveFavorites(IEnumerable<string> uniqueNames)
    {
        ArgumentNullException.ThrowIfNull(uniqueNames);
        var ordered = uniqueNames
            .Where(IsValidUniqueName)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        return SaveAtomic(FavoriteItemsPath, ordered);
    }

    public bool SaveAlerts(IEnumerable<ItemSearchActiveAlert> alerts)
    {
        ArgumentNullException.ThrowIfNull(alerts);
        var ordered = alerts
            .Where(alert => IsValidUniqueName(alert.UniqueName)
                            && alert.MinSellUndercutPrice > 0)
            .GroupBy(alert => alert.UniqueName, StringComparer.Ordinal)
            .Select(group => group.First())
            .Take(ItemSearchUserStateService.MaximumActiveAlerts)
            .Select(alert => new ActiveAlertDto
            {
                UniqueName = alert.UniqueName,
                MinSellUndercutPrice = alert.MinSellUndercutPrice
            })
            .ToArray();
        return SaveAtomic(ActiveAlertsPath, ordered);
    }

    private static IReadOnlySet<string> LoadFavorites(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return new HashSet<string>(StringComparer.Ordinal);
            }

            using var stream = File.OpenRead(path);
            return (JsonSerializer.Deserialize<List<string>>(stream, JsonOptions)
                    ?? [])
                .Where(IsValidUniqueName)
                .ToHashSet(StringComparer.Ordinal);
        }
        catch (Exception exception) when (IsLoadFailure(exception))
        {
            return new HashSet<string>(StringComparer.Ordinal);
        }
    }

    private static IReadOnlyDictionary<string, ItemSearchActiveAlert>
        LoadAlerts(string path)
    {
        var result = new Dictionary<string, ItemSearchActiveAlert>(
            StringComparer.Ordinal);
        try
        {
            if (!File.Exists(path))
            {
                return result;
            }

            using var stream = File.OpenRead(path);
            var values = JsonSerializer.Deserialize<List<ActiveAlertDto>>(
                             stream,
                             JsonOptions)
                         ?? [];
            foreach (var value in values)
            {
                if (result.Count >= ItemSearchUserStateService.MaximumActiveAlerts)
                {
                    break;
                }

                if (!IsValidUniqueName(value.UniqueName)
                    || value.MinSellUndercutPrice <= 0
                    || result.ContainsKey(value.UniqueName!))
                {
                    continue;
                }

                result[value.UniqueName!] = new ItemSearchActiveAlert(
                    value.UniqueName!,
                    value.MinSellUndercutPrice);
            }

            return result;
        }
        catch (Exception exception) when (IsLoadFailure(exception))
        {
            return new Dictionary<string, ItemSearchActiveAlert>(
                StringComparer.Ordinal);
        }
    }

    private static bool SaveAtomic<T>(string path, T value)
    {
        var directory = Path.GetDirectoryName(path);
        if (string.IsNullOrWhiteSpace(directory))
        {
            return false;
        }

        var tempPath = $"{path}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
        try
        {
            Directory.CreateDirectory(directory);
            using (var stream = new FileStream(
                       tempPath,
                       FileMode.CreateNew,
                       FileAccess.Write,
                       FileShare.None))
            {
                if (OperatingSystem.IsLinux())
                {
                    File.SetUnixFileMode(
                        tempPath,
                        UnixFileMode.UserRead | UnixFileMode.UserWrite);
                }

                JsonSerializer.Serialize(stream, value, JsonOptions);
                stream.Flush(flushToDisk: true);
            }

            File.Move(tempPath, path, overwrite: true);
            return true;
        }
        catch (Exception exception) when (exception is IOException
                                               or UnauthorizedAccessException)
        {
            return false;
        }
        finally
        {
            try
            {
                File.Delete(tempPath);
            }
            catch (Exception exception) when (exception is IOException
                                                   or UnauthorizedAccessException)
            {
            }
        }
    }

    private static bool IsValidUniqueName(string? value) =>
        !string.IsNullOrWhiteSpace(value);

    private static bool IsLoadFailure(Exception exception) =>
        exception is IOException
            or UnauthorizedAccessException
            or JsonException;

    private sealed record ActiveAlertDto
    {
        [JsonPropertyName("UniqueName")]
        public string? UniqueName { get; init; }

        [JsonPropertyName("MinSellUndercutPrice")]
        public int MinSellUndercutPrice { get; init; }
    }
}

/// <summary>
/// Transactional, UI-neutral Item Search state for one Albion server.
/// Estimated values stay owned by EstimatedMarketValueService and are merged
/// only while producing the immutable search projection.
/// </summary>
public sealed class ItemSearchUserStateService
{
    public const int MaximumActiveAlerts = 10;

    private readonly ItemSearchUserStateStore _store;
    private HashSet<string> _favorites;
    private Dictionary<string, ItemSearchActiveAlert> _alerts;

    public ItemSearchUserStateService(ItemSearchUserStateStore store)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        var loaded = _store.Load();
        _favorites = loaded.FavoriteUniqueNames.ToHashSet(StringComparer.Ordinal);
        _alerts = loaded.ActiveAlerts.ToDictionary(
            pair => pair.Key,
            pair => pair.Value,
            StringComparer.Ordinal);
    }

    public ItemSearchStoredUserState Current => CreateStoredState();

    public ItemSearchUserStateChange SetFavorite(
        string uniqueName,
        bool isFavorite)
    {
        if (string.IsNullOrWhiteSpace(uniqueName))
        {
            return Rejected("An item unique name is required.");
        }

        var next = new HashSet<string>(_favorites, StringComparer.Ordinal);
        var changed = isFavorite
            ? next.Add(uniqueName)
            : next.Remove(uniqueName);
        if (!changed)
        {
            return Unchanged();
        }

        if (!_store.SaveFavorites(next))
        {
            return SaveFailed("FavoriteItems.json could not be saved.");
        }

        _favorites = next;
        return Applied();
    }

    public ItemSearchUserStateChange SetAlert(
        string uniqueName,
        bool isActive,
        int minSellUndercutPrice)
    {
        if (string.IsNullOrWhiteSpace(uniqueName))
        {
            return Rejected("An item unique name is required.");
        }

        var next = new Dictionary<string, ItemSearchActiveAlert>(
            _alerts,
            StringComparer.Ordinal);
        if (!isActive)
        {
            if (!next.Remove(uniqueName))
            {
                return Unchanged();
            }
        }
        else
        {
            if (minSellUndercutPrice <= 0)
            {
                return Rejected("An active alert requires a positive price.");
            }

            if (!next.ContainsKey(uniqueName)
                && next.Count >= MaximumActiveAlerts)
            {
                return Rejected(
                    $"Only {MaximumActiveAlerts} alerts may be active at once.");
            }

            var alert = new ItemSearchActiveAlert(
                uniqueName,
                minSellUndercutPrice);
            if (next.TryGetValue(uniqueName, out var current)
                && current == alert)
            {
                return Unchanged();
            }

            next[uniqueName] = alert;
        }

        if (!_store.SaveAlerts(next.Values))
        {
            return SaveFailed("ActiveAlerts.json could not be saved.");
        }

        _alerts = next;
        return Applied();
    }

    public IReadOnlyDictionary<string, ItemSearchItemState> CreateItemStates(
        ItemCatalog catalog,
        EstimatedMarketValueService estimatedValues)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(estimatedValues);
        var states = new Dictionary<string, ItemSearchItemState>(
            StringComparer.Ordinal);
        foreach (var item in catalog.Entries)
        {
            _alerts.TryGetValue(item.UniqueName, out var alert);
            var isFavorite = _favorites.Contains(item.UniqueName);
            var estimatedValue = estimatedValues.GetNearestToAverage(
                item.UniqueName);
            if (alert is null && !isFavorite && estimatedValue is null)
            {
                continue;
            }

            states[item.UniqueName] = new ItemSearchItemState(
                alert is not null,
                alert?.MinSellUndercutPrice ?? 0,
                isFavorite,
                estimatedValue);
        }

        return states;
    }

    private ItemSearchUserStateChange Applied() => new(
        ItemSearchUserStateChangeStatus.Applied,
        CreateStoredState());

    private ItemSearchUserStateChange Unchanged() => new(
        ItemSearchUserStateChangeStatus.Unchanged,
        CreateStoredState());

    private ItemSearchUserStateChange Rejected(string message) => new(
        ItemSearchUserStateChangeStatus.Rejected,
        CreateStoredState(),
        message);

    private ItemSearchUserStateChange SaveFailed(string message) => new(
        ItemSearchUserStateChangeStatus.SaveFailed,
        CreateStoredState(),
        message);

    private ItemSearchStoredUserState CreateStoredState() => new(
        new HashSet<string>(_favorites, StringComparer.Ordinal),
        new Dictionary<string, ItemSearchActiveAlert>(
            _alerts,
            StringComparer.Ordinal));
}

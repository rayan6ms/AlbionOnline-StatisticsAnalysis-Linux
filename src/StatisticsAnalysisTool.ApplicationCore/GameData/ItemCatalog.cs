using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StatisticsAnalysisTool.ApplicationCore.GameData;

public enum GatheringResourceCategory
{
    Unknown,
    Wood,
    Fiber,
    Hide,
    Ore,
    Rock,
    Fishing
}

public enum ItemCatalogType
{
    Unknown,
    Weapon,
    Equipment,
    Simple,
    Consumable,
    ConsumableFromInventory,
    Farmable,
    Journal,
    LabourerContract,
    Furniture,
    Hideout,
    Mount,
    MountSkin,
    CrystalLeague,
    KillTrophy,
    TrackingItem,
    TransformationWeapon
}

public sealed record ItemWindowInformationMetadata(
    string? ShopCategory,
    string? ShopSubCategory1,
    string? Weight,
    double Durability,
    bool CanBeOvercharged,
    bool ShowInMarketplace);

public sealed record GatheringItemMetadata(string? ShopSubCategory2, string? FameValue);

public sealed record ItemCatalogEntry(
    int Index,
    string UniqueName,
    IReadOnlyDictionary<string, string> LocalizedNames,
    int Tier,
    int EnchantmentLevel,
    string UiSprite,
    string ShopSubCategory2,
    string ResourceType)
{
    public string ShopCategory { get; init; } = string.Empty;
    public string ShopSubCategory1 { get; init; } = string.Empty;
    public string ShopSubCategory3 { get; init; } = string.Empty;
    public string SlotType { get; init; } = string.Empty;
    public ItemCatalogType ItemType { get; init; }
    public ItemWindowInformationMetadata? ItemWindowInformation { get; init; }
    public GatheringItemMetadata? GatheringMetadata { get; init; }
    public GatheringResourceCategory GatheringCategory =>
        ClassifyGatheringResource(ShopSubCategory2);

    public string TierLevel =>
        Tier is >= 1 and <= 8
            ? $"T{Tier}.{Math.Max(0, EnchantmentLevel)}"
            : "T?.?";

    public Uri RenderUri => new(
        $"https://render.albiononline.com/v1/item/"
        + Uri.EscapeDataString(UniqueName));

    public string GetLocalizedName(string? cultureName)
    {
        if (!string.IsNullOrWhiteSpace(cultureName)
            && TryGetLocalizedName(cultureName, out var localized))
        {
            return localized;
        }

        return TryGetLocalizedName("en-US", out var english)
            ? english
            : UniqueName;
    }

    public static GatheringResourceCategory ClassifyGatheringResource(
        string? shopSubCategory2,
        bool hasBeenFished = false)
    {
        if (hasBeenFished)
        {
            return GatheringResourceCategory.Fishing;
        }

        return shopSubCategory2?.Trim().ToLowerInvariant() switch
        {
            "wood" => GatheringResourceCategory.Wood,
            "fiber" => GatheringResourceCategory.Fiber,
            "hide" => GatheringResourceCategory.Hide,
            "ore" => GatheringResourceCategory.Ore,
            "rock" => GatheringResourceCategory.Rock,
            _ => GatheringResourceCategory.Unknown
        };
    }

    public static ItemCatalogType ClassifyItemType(string? itemType)
    {
        return itemType?.Trim().ToLowerInvariant() switch
        {
            "weapon" => ItemCatalogType.Weapon,
            "equipmentitem" => ItemCatalogType.Equipment,
            "simpleitem" => ItemCatalogType.Simple,
            "consumableitem" => ItemCatalogType.Consumable,
            "consumablefrominventoryitem" =>
                ItemCatalogType.ConsumableFromInventory,
            "farmableitem" => ItemCatalogType.Farmable,
            "journalitem" => ItemCatalogType.Journal,
            "labourercontract" => ItemCatalogType.LabourerContract,
            "furnitureitem" => ItemCatalogType.Furniture,
            "hideoutitem" => ItemCatalogType.Hideout,
            "mount" => ItemCatalogType.Mount,
            "mountskin" => ItemCatalogType.MountSkin,
            "crystalleagueitem" => ItemCatalogType.CrystalLeague,
            "killtrophy" or "killtrophyitem" => ItemCatalogType.KillTrophy,
            "trackingitem" => ItemCatalogType.TrackingItem,
            "transformationweapon" => ItemCatalogType.TransformationWeapon,
            _ => ItemCatalogType.Unknown
        };
    }

    public bool TryGetLocalizedName(
        string cultureName,
        out string localizedName)
    {
        foreach (var pair in LocalizedNames)
        {
            if (string.Equals(
                    pair.Key,
                    cultureName,
                    StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(pair.Value))
            {
                localizedName = pair.Value;
                return true;
            }
        }

        localizedName = string.Empty;
        return false;
    }
}

public sealed class ItemCatalog
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling =
            JsonNumberHandling.AllowReadingFromString
            | JsonNumberHandling.WriteAsString
    };

    private readonly IReadOnlyDictionary<int, ItemCatalogEntry> _itemsByIndex;
    private readonly IReadOnlyDictionary<string, ItemCatalogEntry>
        _itemsByUniqueName;
    private readonly IReadOnlyList<ItemCatalogEntry> _items;

    public ItemCatalog(IEnumerable<ItemCatalogEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);

        var items = new Dictionary<int, ItemCatalogEntry>();
        var orderedItems = new List<ItemCatalogEntry>();
        var uniqueItems = new Dictionary<string, ItemCatalogEntry>(
            StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            if (entry.Index <= 0
                || string.IsNullOrWhiteSpace(entry.UniqueName))
            {
                continue;
            }

            if (items.TryAdd(entry.Index, entry))
            {
                orderedItems.Add(entry);
                uniqueItems.TryAdd(entry.UniqueName, entry);
            }
        }

        _itemsByIndex = items;
        _itemsByUniqueName = uniqueItems;
        _items = orderedItems.AsReadOnly();
    }

    public static ItemCatalog Empty { get; } = new([]);
    public int Count => _itemsByIndex.Count;
    public IReadOnlyList<ItemCatalogEntry> Entries => _items;
    public bool HasEquipmentMetadata => _itemsByIndex.Values.Any(x =>
        !string.IsNullOrWhiteSpace(x.SlotType)
        || !string.IsNullOrWhiteSpace(x.ShopSubCategory1)
        || !string.IsNullOrWhiteSpace(x.ShopCategory));
    public bool HasLoggingTypeMetadata => _itemsByIndex.Values.Any(x =>
        x.ItemType != ItemCatalogType.Unknown);
    public bool HasItemSearchMetadata => _itemsByIndex.Values.Any(x =>
        !string.IsNullOrWhiteSpace(x.ShopSubCategory3));
    public bool HasItemWindowInformationMetadata => _itemsByIndex.Values.Any(
        item => item.ItemWindowInformation is not null);
    public bool HasGatheringMetadata => Count > 0 && _items.All(item => item.GatheringMetadata is not null);

    public bool TryGet(int itemIndex, out ItemCatalogEntry? entry)
    {
        return _itemsByIndex.TryGetValue(itemIndex, out entry);
    }

    public bool TryGet(
        string uniqueName,
        out ItemCatalogEntry? entry)
    {
        if (!string.IsNullOrWhiteSpace(uniqueName))
        {
            return _itemsByUniqueName.TryGetValue(uniqueName, out entry);
        }

        entry = null;
        return false;
    }

    public bool TryGetByLocalizedName(
        string? localizedName,
        int enchantmentLevel,
        out ItemCatalogEntry? entry)
    {
        if (!string.IsNullOrWhiteSpace(localizedName))
        {
            entry = _items.FirstOrDefault(item =>
                item.EnchantmentLevel == enchantmentLevel
                && item.LocalizedNames.Values.Any(name =>
                    !string.IsNullOrWhiteSpace(name)
                    && string.Equals(
                        name,
                        localizedName,
                        StringComparison.OrdinalIgnoreCase)));
            return entry is not null;
        }

        entry = null;
        return false;
    }

    public static Task<ItemCatalog> LoadAsync(
        string path,
        CancellationToken cancellationToken = default) =>
        LoadAsync(path, preferredCulture: null, cancellationToken);

    public static async Task<ItemCatalog> LoadAsync(
        string path,
        string? preferredCulture,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            65_536,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        return await LoadAsync(stream, preferredCulture, cancellationToken).ConfigureAwait(false);
    }

    public static Task<ItemCatalog> LoadAsync(
        Stream stream,
        CancellationToken cancellationToken = default) =>
        LoadAsync(stream, preferredCulture: null, cancellationToken);

    public static async Task<ItemCatalog> LoadAsync(
        Stream stream,
        string? preferredCulture,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var stringPool = new Dictionary<string, string>(StringComparer.Ordinal);
        string Pool(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return string.Empty;
            }

            var trimmed = value.Trim();
            if (stringPool.TryGetValue(trimmed, out var existing))
            {
                return existing;
            }

            stringPool[trimmed] = trimmed;
            return trimmed;
        }

        string? PoolNullable(string? value)
        {
            if (value is null)
            {
                return null;
            }

            if (value.Length == 0)
            {
                return string.Empty;
            }

            if (stringPool.TryGetValue(value, out var existing))
            {
                return existing;
            }

            stringPool[value] = value;
            return value;
        }

        var normalizedPreferred = string.IsNullOrWhiteSpace(preferredCulture)
            ? null
            : preferredCulture.Trim();
        var entries = new List<ItemCatalogEntry>(12_500);
        await foreach (var item in JsonSerializer.DeserializeAsyncEnumerable<IndexedItemSource>(
                stream,
                JsonOptions,
                cancellationToken)
            .ConfigureAwait(false))
        {
            if (item is null || item.Index <= 0 || string.IsNullOrWhiteSpace(item.UniqueName))
            {
                continue;
            }

            var shopCategory = Pool(item.ShopCategory);
            var shopSubCategory1 = Pool(item.ShopSubCategory1);
            var shopSubCategory2 = Pool(item.ShopSubCategory2);
            var shopSubCategory3 = Pool(item.ShopSubCategory3);
            entries.Add(new ItemCatalogEntry(
                item.Index,
                item.UniqueName!,
                CompactLocalizedNameMap.Create(item.LocalizedNames, Pool, normalizedPreferred),
                ParseNumber(item.Tier),
                ParseNumber(item.EnchantmentLevel),
                Pool(item.UiSprite),
                shopSubCategory2,
                Pool(item.ResourceType))
            {
                ShopCategory = shopCategory,
                ShopSubCategory1 = shopSubCategory1,
                ShopSubCategory3 = shopSubCategory3,
                SlotType = Pool(item.SlotType),
                ItemType = ItemCatalogEntry.ClassifyItemType(item.ItemType),
                GatheringMetadata = item.GatheringSchemaVersion == 1
                    ? new GatheringItemMetadata(
                        PoolNullable(item.ShopSubCategory2),
                        PoolNullable(item.FameValue))
                    : null,
                ItemWindowInformation = item.InformationSchemaVersion >= 1
                    ? new ItemWindowInformationMetadata(
                        PoolNullable(item.ShopCategory),
                        PoolNullable(item.ShopSubCategory1),
                        PoolNullable(item.Weight),
                        ParseDouble(item.Durability),
                        item.CanBeOvercharged,
                        item.ShowInMarketplace)
                    : null
            });
        }

        if (entries.Count == 0)
        {
            throw new InvalidDataException(
                "The indexed item catalog contains no usable items.");
        }

        return new ItemCatalog(entries);
    }

    private sealed class CompactLocalizedNameMap : IReadOnlyDictionary<string, string>
    {
        public static readonly CompactLocalizedNameMap Empty = new([]);
        private readonly KeyValuePair<string, string>[] _entries;

        private CompactLocalizedNameMap(KeyValuePair<string, string>[] entries)
        {
            _entries = entries;
        }

        public static IReadOnlyDictionary<string, string> Create(
            Dictionary<string, string>? source,
            Func<string?, string> poolKey,
            string? preferredCulture)
        {
            if (source is null || source.Count == 0)
            {
                return Empty;
            }

            string? preferredPrefix = null;
            if (!string.IsNullOrEmpty(preferredCulture))
            {
                var dash = preferredCulture.IndexOf('-');
                preferredPrefix = dash > 0 ? preferredCulture[..dash] : preferredCulture;
            }

            var list = new List<KeyValuePair<string, string>>(
                preferredCulture is null ? source.Count : 2);
            KeyValuePair<string, string>? firstFallback = null;
            foreach (var pair in source)
            {
                var key = poolKey(pair.Key);
                if (string.IsNullOrEmpty(key))
                {
                    continue;
                }

                firstFallback ??= new KeyValuePair<string, string>(key, pair.Value);

                if (preferredCulture is not null && !MatchesRequestedOrEnglish(key, preferredCulture, preferredPrefix))
                {
                    continue;
                }

                var updated = false;
                for (var i = 0; i < list.Count; i++)
                {
                    if (string.Equals(list[i].Key, key, StringComparison.OrdinalIgnoreCase))
                    {
                        list[i] = new KeyValuePair<string, string>(key, pair.Value);
                        updated = true;
                        break;
                    }
                }

                if (!updated)
                {
                    list.Add(new KeyValuePair<string, string>(key, pair.Value));
                }
            }

            if (list.Count == 0 && firstFallback is { } fallback)
            {
                list.Add(fallback);
            }

            return list.Count == 0 ? Empty : new CompactLocalizedNameMap(list.ToArray());
        }

        private static bool MatchesRequestedOrEnglish(string key, string preferredCulture, string? preferredPrefix)
        {
            if (string.Equals(key, "EN-US", StringComparison.OrdinalIgnoreCase)
                || string.Equals(key, preferredCulture, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (!string.IsNullOrEmpty(preferredPrefix)
                && key.StartsWith(preferredPrefix, StringComparison.OrdinalIgnoreCase)
                && (key.Length == preferredPrefix.Length || key[preferredPrefix.Length] == '-'))
            {
                return true;
            }

            return false;
        }

        public int Count => _entries.Length;
        public IEnumerable<string> Keys => _entries.Select(x => x.Key);
        public IEnumerable<string> Values => _entries.Select(x => x.Value);

        public string this[string key] =>
            TryGetValue(key, out var value)
                ? value
                : throw new KeyNotFoundException($"The given key '{key}' was not present.");

        public bool ContainsKey(string key) => TryGetValue(key, out _);

        public bool TryGetValue(string key, out string value)
        {
            for (var i = 0; i < _entries.Length; i++)
            {
                if (string.Equals(_entries[i].Key, key, StringComparison.OrdinalIgnoreCase))
                {
                    value = _entries[i].Value;
                    return true;
                }
            }

            value = string.Empty;
            return false;
        }

        public IEnumerator<KeyValuePair<string, string>> GetEnumerator() =>
            ((IEnumerable<KeyValuePair<string, string>>)_entries).GetEnumerator();

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() =>
            _entries.GetEnumerator();
    }

    private static int ParseNumber(string? value)
    {
        return int.TryParse(
            value,
            NumberStyles.Integer,
            CultureInfo.InvariantCulture,
            out var parsed)
            ? parsed
            : 0;
    }

    private static double ParseDouble(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Number)
            return value.TryGetDouble(out var number) ? number : 0;
        if (value.ValueKind != JsonValueKind.String) return 0;
        return double.TryParse(
            value.GetString(),
            NumberStyles.Float,
            CultureInfo.InvariantCulture,
            out var parsed)
            ? parsed
            : 0;
    }

    private sealed record IndexedItemSource
    {
        public int Index { get; init; }
        public string? UniqueName { get; init; }
        public Dictionary<string, string>? LocalizedNames { get; init; }
        public string? Tier { get; init; }
        public string? EnchantmentLevel { get; init; }
        public string? UiSprite { get; init; }
        public string? ShopCategory { get; init; }
        public string? ShopSubCategory2 { get; init; }
        public string? ShopSubCategory1 { get; init; }
        public string? ShopSubCategory3 { get; init; }
        public string? SlotType { get; init; }
        public string? ResourceType { get; init; }
        public string? ItemType { get; init; }
        public int InformationSchemaVersion { get; init; }
        public int GatheringSchemaVersion { get; init; }
        public string? FameValue { get; init; }
        public string? Weight { get; init; }
        public JsonElement Durability { get; init; }
        public bool CanBeOvercharged { get; init; }
        public bool ShowInMarketplace { get; init; }
    }
}

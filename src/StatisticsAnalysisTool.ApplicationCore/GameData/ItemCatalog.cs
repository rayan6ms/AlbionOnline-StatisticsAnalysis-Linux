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
            "killtrophyitem" => ItemCatalogType.KillTrophy,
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

    public static async Task<ItemCatalog> LoadAsync(
        string path,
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
        return await LoadAsync(stream, cancellationToken).ConfigureAwait(false);
    }

    public static async Task<ItemCatalog> LoadAsync(
        Stream stream,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var sourceItems =
            await JsonSerializer.DeserializeAsync<List<IndexedItemSource>>(
                    stream,
                    JsonOptions,
                    cancellationToken)
                .ConfigureAwait(false)
            ?? throw new InvalidDataException(
                "The indexed item catalog is empty.");
        var entries = sourceItems
            .Where(item =>
                item.Index > 0
                && !string.IsNullOrWhiteSpace(item.UniqueName))
            .Select(item => new ItemCatalogEntry(
                item.Index,
                item.UniqueName!,
                new Dictionary<string, string>(
                    item.LocalizedNames
                    ?? new Dictionary<string, string>(),
                    StringComparer.OrdinalIgnoreCase),
                ParseNumber(item.Tier),
                ParseNumber(item.EnchantmentLevel),
                item.UiSprite?.Trim() ?? string.Empty,
                item.ShopSubCategory2?.Trim() ?? string.Empty,
                item.ResourceType?.Trim() ?? string.Empty)
            {
                ShopCategory = item.ShopCategory?.Trim() ?? string.Empty,
                ShopSubCategory1 =
                    item.ShopSubCategory1?.Trim() ?? string.Empty,
                ShopSubCategory3 =
                    item.ShopSubCategory3?.Trim() ?? string.Empty,
                SlotType = item.SlotType?.Trim() ?? string.Empty,
                ItemType = ItemCatalogEntry.ClassifyItemType(item.ItemType),
                GatheringMetadata = item.GatheringSchemaVersion == 1
                    ? new GatheringItemMetadata(item.ShopSubCategory2, item.FameValue) : null,
                ItemWindowInformation = item.InformationSchemaVersion >= 1
                    ? new ItemWindowInformationMetadata(
                        item.ShopCategory,
                        item.ShopSubCategory1,
                        item.Weight,
                        ParseDouble(item.Durability),
                        item.CanBeOvercharged,
                        item.ShowInMarketplace)
                    : null
            })
            .ToArray();
        if (entries.Length == 0)
        {
            throw new InvalidDataException(
                "The indexed item catalog contains no usable items.");
        }

        return new ItemCatalog(entries);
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

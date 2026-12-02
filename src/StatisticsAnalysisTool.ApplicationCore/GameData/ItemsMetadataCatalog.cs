using System.Globalization;
using System.Text.Json;
using StatisticsAnalysisTool.ApplicationCore.Crafting;
using StatisticsAnalysisTool.ApplicationCore.Items;

namespace StatisticsAnalysisTool.ApplicationCore.GameData;

public sealed class ItemsMetadataCatalog
{
    private const int CacheSchemaVersion = 1;

    private static readonly JsonSerializerOptions CacheJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private static readonly (string PropertyName, ItemCatalogType ItemType)[] RawItemSections =
    [
        ("weapon", ItemCatalogType.Weapon),
        ("equipmentitem", ItemCatalogType.Equipment),
        ("transformationweapon", ItemCatalogType.TransformationWeapon),
        ("mount", ItemCatalogType.Mount),
        ("consumableitem", ItemCatalogType.Consumable),
        ("consumablefrominventoryitem", ItemCatalogType.ConsumableFromInventory),
        ("trackingitem", ItemCatalogType.TrackingItem),
        ("simpleitem", ItemCatalogType.Simple),
        ("farmableitem", ItemCatalogType.Farmable),
        ("journalitem", ItemCatalogType.Journal),
        ("labourercontract", ItemCatalogType.LabourerContract),
        ("furnitureitem", ItemCatalogType.Furniture),
        ("hideoutitem", ItemCatalogType.Hideout),
        ("mountskin", ItemCatalogType.MountSkin),
        ("crystalleagueitem", ItemCatalogType.CrystalLeague),
        ("killtrophy", ItemCatalogType.KillTrophy)
    ];

    public ItemsMetadataCatalog(
        IReadOnlyDictionary<string, CurrentCraftingItemMetadata> craftingMetadata,
        IReadOnlyList<CurrentItemDetailsMetadata> itemDetailsMetadata)
    {
        ArgumentNullException.ThrowIfNull(craftingMetadata);
        ArgumentNullException.ThrowIfNull(itemDetailsMetadata);
        CraftingMetadata = craftingMetadata;
        ItemDetailsMetadata = itemDetailsMetadata;
    }

    public static ItemsMetadataCatalog Empty { get; } = new(
        new Dictionary<string, CurrentCraftingItemMetadata>(StringComparer.OrdinalIgnoreCase),
        []);

    public IReadOnlyDictionary<string, CurrentCraftingItemMetadata> CraftingMetadata { get; }
    public IReadOnlyList<CurrentItemDetailsMetadata> ItemDetailsMetadata { get; }
    public int Count => CraftingMetadata.Count;

    public static async Task<ItemsMetadataCatalog> LoadAsync(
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

    public static async Task<ItemsMetadataCatalog> LoadAsync(
        Stream stream,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (stream.CanSeek)
        {
            var startPos = stream.Position;
            var headerBytes = new byte[Math.Min(128, Math.Max(0, stream.Length - startPos))];
            var read = await stream.ReadAsync(headerBytes, cancellationToken).ConfigureAwait(false);
            stream.Position = startPos;
            if (read > 0
                && System.Text.Encoding.UTF8.GetString(headerBytes, 0, read)
                    .Contains("\"schemaVersion\"", StringComparison.Ordinal))
            {
                var cached = await JsonSerializer.DeserializeAsync<CachedCatalogDto>(
                        stream,
                        CacheJsonOptions,
                        cancellationToken)
                    .ConfigureAwait(false);
                if (cached is { SchemaVersion: CacheSchemaVersion, Crafting: not null, Details: not null })
                {
                    var craftingMap = BuildExpandedCraftingMap(cached.Crafting);
                    var detailsList = cached.Details.Where(d => !string.IsNullOrWhiteSpace(d.UniqueName)).ToArray();
                    return new ItemsMetadataCatalog(craftingMap, detailsList);
                }

                stream.Position = startPos;
            }
        }

        using var document = await JsonDocument.ParseAsync(
                stream,
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        return Parse(document.RootElement);
    }

    public static ItemsMetadataCatalog Parse(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        using var document = JsonDocument.Parse(json);
        return Parse(document.RootElement);
    }

    public static ItemsMetadataCatalog Parse(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("The items metadata JSON root must be an object.");
        }

        if (root.TryGetProperty("schemaVersion", out var versionProp)
            && versionProp.TryGetInt32(out var version)
            && version == CacheSchemaVersion
            && root.TryGetProperty("crafting", out _)
            && root.TryGetProperty("details", out _))
        {
            var cached = root.Deserialize<CachedCatalogDto>(CacheJsonOptions)
                         ?? throw new InvalidDataException("Cached items metadata JSON could not be deserialized.");
            var craftingMap = BuildExpandedCraftingMap(cached.Crafting ?? []);
            var detailsList = (cached.Details ?? []).Where(d => !string.IsNullOrWhiteSpace(d.UniqueName)).ToArray();
            return new ItemsMetadataCatalog(craftingMap, detailsList);
        }

        if (!root.TryGetProperty("items", out var itemsElement)
            || itemsElement.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("Raw items.json must contain an 'items' root object.");
        }

        var baseCrafting = new List<CurrentCraftingItemMetadata>();
        var details = new List<CurrentItemDetailsMetadata>();

        foreach (var (propertyName, itemType) in RawItemSections)
        {
            if (!itemsElement.TryGetProperty(propertyName, out var section))
            {
                continue;
            }

            foreach (var itemElement in EnumerateObjects(section))
            {
                var uniqueName = ReadString(itemElement, "@uniquename");
                if (string.IsNullOrWhiteSpace(uniqueName))
                {
                    continue;
                }

                var tier = ParseTier(ReadString(itemElement, "@tier"), uniqueName);
                var baseEnchantment = ParseInt(ReadString(itemElement, "@enchantmentlevel"), ParseEnchantmentFromName(uniqueName));
                var craftingCategory = ReadString(itemElement, "@craftingcategory");
                var resourceType = ReadString(itemElement, "@resourcetype");
                var weight = ParseDouble(ReadString(itemElement, "@weight"));
                var itemValue = ParseDouble(ReadString(itemElement, "@itemvalue"));

                var baseRequirements = ParseCraftingRequirements(itemElement);
                var (craftingEnchantments, detailsEnchantments) = ParseEnchantments(itemElement);

                baseCrafting.Add(new CurrentCraftingItemMetadata(
                    UniqueName: uniqueName,
                    Tier: tier,
                    EnchantmentLevel: baseEnchantment,
                    ItemType: itemType,
                    CraftingCategory: craftingCategory,
                    ResourceType: resourceType,
                    Weight: weight,
                    ItemValue: itemValue,
                    CraftingRequirements: baseRequirements,
                    Enchantments: craftingEnchantments));

                if (IsDetailsMetadataCandidate(itemType))
                {
                    var (spellRef, craftSpells) = ParseCraftingSpellList(itemElement);
                    var mountSpells = ParseMountSpellList(itemElement);
                    details.Add(new CurrentItemDetailsMetadata(
                        UniqueName: uniqueName,
                        ItemType: itemType,
                        ItemPower: ReadString(itemElement, "@itempower") ?? ReadString(itemElement, "@dummyitempower"),
                        CraftingSpellListReference: spellRef,
                        CraftSpells: craftSpells,
                        MountSpells: mountSpells,
                        ConsumeSpell: ReadString(itemElement, "@consumespell"),
                        FindTrackSpell: ReadString(itemElement, "@findtrackspell"),
                        Enchantments: detailsEnchantments,
                        AttackType: ReadString(itemElement, "@attacktype"),
                        AttackDamage: ReadString(itemElement, "@attackdamage"),
                        AttackSpeed: ReadString(itemElement, "@attackspeed"),
                        AttackRange: ReadString(itemElement, "@attackrange"),
                        PhysicalArmor: ReadString(itemElement, "@physicalarmor"),
                        MagicResistance: ReadString(itemElement, "@magicresistance"),
                        HitPointsMax: ReadString(itemElement, "@hitpointsmax"),
                        HitPointsRegenerationBonus: ReadString(itemElement, "@hitpointsregenerationbonus"),
                        EnergyRegenerationBonus: ReadString(itemElement, "@energyregenerationbonus"),
                        MagicCooldownReduction: ReadString(itemElement, "@magiccooldownreduction"),
                        MoveSpeedBonus: ReadString(itemElement, "@movespeedbonus"),
                        HealModifier: ReadString(itemElement, "@healmodifier"),
                        MountHitPointsMax: ReadString(itemElement, "@mounthitpointsmax"),
                        MountHitPointsRegeneration: ReadString(itemElement, "@mounthitpointsregeneration"),
                        TrackingTimeReduction: ReadString(itemElement, "@trackingtimereduction"),
                        TrackingFameBonus: ReadString(itemElement, "@trackingfamebonus")));
                }
            }
        }

        if (baseCrafting.Count == 0)
        {
            throw new InvalidDataException("The items.json file contains no usable item entries.");
        }

        return new ItemsMetadataCatalog(
            BuildExpandedCraftingMap(baseCrafting),
            details.AsReadOnly());
    }

    public async Task SaveCacheAsync(
        string filePath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        var directory = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        // Persist base entries (skip synthetic @1..@4 clones; rebuilt deterministically on load)
        var baseEntries = CraftingMetadata.Values
            .Where(x => !IsSyntheticEnchantedClone(x, CraftingMetadata))
            .ToArray();

        var dto = new CachedCatalogDto
        {
            SchemaVersion = CacheSchemaVersion,
            Crafting = baseEntries,
            Details = ItemDetailsMetadata.ToArray()
        };

        var tempPath = $"{filePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            await using (var stream = new FileStream(
                tempPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                32_768,
                FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                if (OperatingSystem.IsLinux())
                {
                    File.SetUnixFileMode(
                        tempPath,
                        UnixFileMode.UserRead | UnixFileMode.UserWrite);
                }

                await JsonSerializer.SerializeAsync(
                        stream,
                        dto,
                        CacheJsonOptions,
                        cancellationToken)
                    .ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
            }

            File.Move(tempPath, filePath, overwrite: true);
            if (OperatingSystem.IsLinux())
            {
                File.SetUnixFileMode(
                    filePath,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try { File.Delete(tempPath); } catch { /* best-effort cleanup */ }
            }
        }
    }

    private static IReadOnlyDictionary<string, CurrentCraftingItemMetadata> BuildExpandedCraftingMap(
        IEnumerable<CurrentCraftingItemMetadata> baseEntries)
    {
        var baseMap = new Dictionary<string, CurrentCraftingItemMetadata>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in baseEntries)
        {
            if (string.IsNullOrWhiteSpace(entry.UniqueName))
            {
                continue;
            }

            baseMap[entry.UniqueName] = entry;
        }

        // Preserve raw ground @itemvalue from Simple/Consumable items before deriving crafted values,
        // matching WPF ItemController.ItemValueFromGroundItem + GetItemValue.
        var groundValues = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, entry) in baseMap)
        {
            if (entry.ItemValue > 0d
                && entry.ItemType is ItemCatalogType.Simple or ItemCatalogType.Consumable)
            {
                groundValues[name] = entry.ItemValue;
            }
        }

        var map = new Dictionary<string, CurrentCraftingItemMetadata>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in baseMap.Values)
        {
            var resolvedBaseValue = entry.ItemValue > 0d
                ? entry.ItemValue
                : ComputeDerivedItemValue(entry, entry.EnchantmentLevel, baseMap, groundValues, []);
            var resolvedBase = resolvedBaseValue > 0d && Math.Abs(resolvedBaseValue - entry.ItemValue) > double.Epsilon
                ? entry with { ItemValue = resolvedBaseValue }
                : entry;

            map[resolvedBase.UniqueName] = resolvedBase;

            if (entry.Enchantments is { Count: > 0 }
                && !entry.UniqueName.Contains('@', StringComparison.Ordinal))
            {
                foreach (var enchantment in entry.Enchantments)
                {
                    if (enchantment.EnchantmentLevel is < 1 or > 4)
                    {
                        continue;
                    }

                    var enchantedUniqueName = $"{entry.UniqueName}@{enchantment.EnchantmentLevel}";
                    var enchantedValue = ComputeDerivedItemValue(
                        entry,
                        enchantment.EnchantmentLevel,
                        baseMap,
                        groundValues,
                        []);
                    map.TryAdd(
                        enchantedUniqueName,
                        resolvedBase with
                        {
                            UniqueName = enchantedUniqueName,
                            EnchantmentLevel = enchantment.EnchantmentLevel,
                            ItemValue = enchantedValue > 0d ? enchantedValue : resolvedBase.ItemValue
                        });
                }
            }
        }

        return map;
    }

    private static double ComputeDerivedItemValue(
        CurrentCraftingItemMetadata entry,
        int level,
        IReadOnlyDictionary<string, CurrentCraftingItemMetadata> baseMap,
        IReadOnlyDictionary<string, double> groundValues,
        HashSet<string> visited)
    {
        if (!visited.Add(entry.UniqueName))
        {
            return 0d;
        }

        try
        {
            switch (entry.ItemType)
            {
                case ItemCatalogType.Weapon:
                case ItemCatalogType.Equipment:
                case ItemCatalogType.Consumable:
                case ItemCatalogType.ConsumableFromInventory:
                {
                    var req = level > 0
                        ? entry.Enchantments?
                            .FirstOrDefault(x => x.EnchantmentLevel == level)?
                            .CraftingRequirements?
                            .FirstOrDefault()
                        : entry.CraftingRequirements?.FirstOrDefault();
                    return SumRequirementsValue(req, level, baseMap, groundValues, visited);
                }

                case ItemCatalogType.Hideout:
                case ItemCatalogType.Farmable:
                case ItemCatalogType.Simple:
                case ItemCatalogType.Mount:
                case ItemCatalogType.Furniture:
                case ItemCatalogType.Journal:
                case ItemCatalogType.TransformationWeapon:
                {
                    if (entry.CraftingRequirements is not { Count: > 0 })
                    {
                        return 0d;
                    }

                    var total = 0d;
                    foreach (var req in entry.CraftingRequirements)
                    {
                        total += SumRequirementsValue(req, level, baseMap, groundValues, visited);
                    }

                    return total;
                }

                default:
                    return 0d;
            }
        }
        finally
        {
            visited.Remove(entry.UniqueName);
        }
    }

    private static double SumRequirementsValue(
        CurrentCraftingRequirements? requirements,
        int level,
        IReadOnlyDictionary<string, CurrentCraftingItemMetadata> baseMap,
        IReadOnlyDictionary<string, double> groundValues,
        HashSet<string> visited)
    {
        if (requirements?.CraftResources is not { Count: > 0 })
        {
            return 0d;
        }

        var sum = 0d;
        foreach (var resource in requirements.CraftResources)
        {
            if (string.IsNullOrWhiteSpace(resource.UniqueName) || resource.Count <= 0)
            {
                continue;
            }

            if (groundValues.TryGetValue(resource.UniqueName, out var groundValue) && groundValue > 0d)
            {
                sum += groundValue * resource.Count;
                continue;
            }

            if (baseMap.TryGetValue(resource.UniqueName, out var resourceItem)
                && resourceItem.ItemType == ItemCatalogType.Simple
                && resourceItem.CraftingRequirements is { Count: > 0 })
            {
                var nestedValue = ComputeDerivedItemValue(resourceItem, level, baseMap, groundValues, visited);
                sum += nestedValue * resource.Count;
            }
        }

        return sum;
    }

    private static bool IsSyntheticEnchantedClone(
        CurrentCraftingItemMetadata entry,
        IReadOnlyDictionary<string, CurrentCraftingItemMetadata> all)
    {
        var atIndex = entry.UniqueName.IndexOf('@', StringComparison.Ordinal);
        if (atIndex <= 0)
        {
            return false;
        }

        var baseName = entry.UniqueName[..atIndex];
        return all.TryGetValue(baseName, out var parent)
               && ReferenceEquals(parent.Enchantments, entry.Enchantments);
    }

    private static bool IsDetailsMetadataCandidate(ItemCatalogType itemType) =>
        itemType is ItemCatalogType.Weapon
            or ItemCatalogType.Equipment
            or ItemCatalogType.TransformationWeapon
            or ItemCatalogType.Mount
            or ItemCatalogType.Consumable
            or ItemCatalogType.ConsumableFromInventory
            or ItemCatalogType.TrackingItem;

    private static IReadOnlyList<CurrentCraftingRequirements>? ParseCraftingRequirements(JsonElement parent)
    {
        if (!parent.TryGetProperty("craftingrequirements", out var reqElement))
        {
            return null;
        }

        var list = new List<CurrentCraftingRequirements>();
        foreach (var reqObj in EnumerateObjects(reqElement))
        {
            var amountCrafted = ReadString(reqObj, "@amountcrafted");
            var resources = new List<CurrentCraftResourceRequirement>();
            if (reqObj.TryGetProperty("craftresource", out var resElement))
            {
                foreach (var resObj in EnumerateObjects(resElement))
                {
                    var resName = ReadString(resObj, "@uniquename");
                    var count = ParseInt(ReadString(resObj, "@count"), 0);
                    if (string.IsNullOrWhiteSpace(resName) || count <= 0)
                    {
                        continue;
                    }

                    resources.Add(new CurrentCraftResourceRequirement(
                        UniqueName: resName,
                        Count: count,
                        EnchantmentLevel: ReadString(resObj, "@enchantmentlevel"),
                        MaxReturnAmount: ReadString(resObj, "@maxreturnamount")));
                }
            }

            if (resources.Count > 0 || !string.IsNullOrWhiteSpace(amountCrafted))
            {
                list.Add(new CurrentCraftingRequirements(amountCrafted, resources));
            }
        }

        return list.Count > 0 ? list : null;
    }

    private static (IReadOnlyList<CurrentCraftingEnchantmentRequirements>? Crafting, IReadOnlyList<CurrentItemEnchantmentDetails>? Details)
        ParseEnchantments(JsonElement itemElement)
    {
        if (!itemElement.TryGetProperty("enchantments", out var enchantmentsElement)
            || enchantmentsElement.ValueKind != JsonValueKind.Object
            || !enchantmentsElement.TryGetProperty("enchantment", out var enchantmentArray))
        {
            return (null, null);
        }

        var craftingList = new List<CurrentCraftingEnchantmentRequirements>();
        var detailsList = new List<CurrentItemEnchantmentDetails>();

        foreach (var enchObj in EnumerateObjects(enchantmentArray))
        {
            var level = ParseInt(ReadString(enchObj, "@enchantmentlevel"), 0);
            if (level <= 0)
            {
                continue;
            }

            var reqs = ParseCraftingRequirements(enchObj);
            if (reqs is { Count: > 0 })
            {
                craftingList.Add(new CurrentCraftingEnchantmentRequirements(level, reqs));
            }

            var itemPower = ReadString(enchObj, "@itempower") ?? ReadString(enchObj, "@dummyitempower");
            var consumeSpell = ReadString(enchObj, "@consumespell");
            if (!string.IsNullOrWhiteSpace(itemPower) || !string.IsNullOrWhiteSpace(consumeSpell))
            {
                detailsList.Add(new CurrentItemEnchantmentDetails(level, itemPower, consumeSpell));
            }
        }

        return (
            craftingList.Count > 0 ? craftingList : null,
            detailsList.Count > 0 ? detailsList : null);
    }

    private static (string? Reference, IReadOnlyList<CurrentItemCraftSpellRef>? Spells)
        ParseCraftingSpellList(JsonElement itemElement)
    {
        if (!itemElement.TryGetProperty("craftingspelllist", out var listElement)
            || listElement.ValueKind != JsonValueKind.Object)
        {
            return (null, null);
        }

        var reference = ReadString(listElement, "@reference");
        List<CurrentItemCraftSpellRef>? spells = null;
        if (listElement.TryGetProperty("craftspell", out var spellElement))
        {
            spells = [];
            foreach (var spellObj in EnumerateObjects(spellElement))
            {
                var uniqueName = ReadString(spellObj, "@uniquename");
                if (!string.IsNullOrWhiteSpace(uniqueName))
                {
                    spells.Add(new CurrentItemCraftSpellRef(uniqueName, ReadString(spellObj, "@slots")));
                }
            }
        }

        return (reference, spells is { Count: > 0 } ? spells : null);
    }

    private static IReadOnlyList<string>? ParseMountSpellList(JsonElement itemElement)
    {
        if (!itemElement.TryGetProperty("mountspelllist", out var listElement)
            || listElement.ValueKind != JsonValueKind.Object
            || !listElement.TryGetProperty("mountspell", out var spellElement))
        {
            return null;
        }

        var spells = new List<string>();
        foreach (var spellObj in EnumerateObjects(spellElement))
        {
            var uniqueName = ReadString(spellObj, "@uniquename");
            if (!string.IsNullOrWhiteSpace(uniqueName))
            {
                spells.Add(uniqueName);
            }
        }

        return spells.Count > 0 ? spells : null;
    }

    private static IEnumerable<JsonElement> EnumerateObjects(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            yield return element;
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in element.EnumerateArray())
            {
                if (child.ValueKind == JsonValueKind.Object)
                {
                    yield return child;
                }
            }
        }
    }

    private static string? ReadString(JsonElement obj, string propertyName)
    {
        if (!obj.TryGetProperty(propertyName, out var prop))
        {
            return null;
        }

        return prop.ValueKind switch
        {
            JsonValueKind.String => prop.GetString(),
            JsonValueKind.Number => prop.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => null
        };
    }

    private static int ParseTier(string? tierText, string uniqueName)
    {
        var parsed = ParseInt(tierText, 0);
        if (parsed is >= 1 and <= 8)
        {
            return parsed;
        }

        if (uniqueName.Length >= 2 && uniqueName[0] == 'T' && char.IsDigit(uniqueName[1]))
        {
            return uniqueName[1] - '0';
        }

        return 0;
    }

    private static int ParseEnchantmentFromName(string uniqueName)
    {
        var atIndex = uniqueName.IndexOf('@', StringComparison.Ordinal);
        return atIndex > 0 && atIndex + 1 < uniqueName.Length
            ? ParseInt(uniqueName[(atIndex + 1)..], 0)
            : 0;
    }

    private static int ParseInt(string? value, int fallback) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : fallback;

    private static double ParseDouble(string? value) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : 0d;

    private sealed class CachedCatalogDto
    {
        public int SchemaVersion { get; set; }
        public CurrentCraftingItemMetadata[]? Crafting { get; set; }
        public CurrentItemDetailsMetadata[]? Details { get; set; }
    }
}

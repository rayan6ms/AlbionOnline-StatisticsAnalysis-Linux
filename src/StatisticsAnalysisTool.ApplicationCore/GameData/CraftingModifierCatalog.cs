using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StatisticsAnalysisTool.ApplicationCore.GameData;

public sealed record CraftingModifierBonus(
    string Value,
    string IslandValue);

public sealed record CraftingModifier(
    string Name,
    string Value);

public sealed record CraftingModifierLocation(
    string ClusterId,
    string Continent,
    string Biome,
    string ClusterQuality,
    CraftingModifierBonus? CraftingBonus,
    CraftingModifierBonus? RefiningBonus,
    IReadOnlyList<CraftingModifier> Modifiers);

public sealed record CraftingLocationResult(
    string ClusterId,
    string DisplayName,
    string ClusterType,
    decimal BaseCraftingBonusPercent,
    decimal MatchingModifierPercent)
{
    public decimal TotalProductionBonusPercent =>
        BaseCraftingBonusPercent + MatchingModifierPercent;
}

public sealed class CraftingModifierCatalog
{
    public const decimal FocusProductionBonusPercent = 59m;
    private const int FileBufferSize = 65_536;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };
    private static readonly IReadOnlyDictionary<string, string> BiomeCodes =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["SWAMP"] = "SW",
            ["FOREST"] = "FR",
            ["STEPPE"] = "ST",
            ["HIGHLAND"] = "HL",
            ["MOUNTAIN"] = "MN"
        };

    private readonly IReadOnlyList<CraftingModifierLocation> _locations;

    public CraftingModifierCatalog(
        IEnumerable<CraftingModifierLocation> locations)
    {
        ArgumentNullException.ThrowIfNull(locations);
        _locations = locations.ToArray();
    }

    public static CraftingModifierCatalog Empty { get; } = new([]);
    public int Count => _locations.Count;
    public IReadOnlyList<CraftingModifierLocation> Locations => _locations;

    public IReadOnlyList<CraftingLocationResult> GetCraftingLocations(
        IEnumerable<string> modifierKeys,
        WorldCatalog worldCatalog)
    {
        ArgumentNullException.ThrowIfNull(modifierKeys);
        ArgumentNullException.ThrowIfNull(worldCatalog);
        var keys = modifierKeys
            .Where(key => !string.IsNullOrWhiteSpace(key))
            .Select(key => key.Trim())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var result = new Dictionary<string, CraftingLocationResult>(
            StringComparer.OrdinalIgnoreCase);
        var exactLocations = _locations
            .Where(location =>
                !string.IsNullOrWhiteSpace(location.ClusterId));
        var outlandsTemplates = _locations
            .Where(location => string.Equals(
                location.Continent,
                "OUTLANDS",
                StringComparison.OrdinalIgnoreCase))
            .ToArray();

        foreach (var location in exactLocations)
        {
            worldCatalog.TryGet(location.ClusterId, out var cluster);
            var option = CreateResult(location, cluster, keys);
            result[option.ClusterId] = option;
        }

        foreach (var cluster in worldCatalog.Entries
                     .Where(IsOutlandsCraftingCluster))
        {
            var template = outlandsTemplates.FirstOrDefault(location =>
                MatchesOutlandsTemplate(cluster, location));
            if (template is null)
            {
                continue;
            }

            var option = CreateResult(template, cluster, keys);
            result.TryAdd(option.ClusterId, option);
        }

        return result.Values
            .OrderBy(GetSortWeight)
            .ThenBy(option => option.DisplayName)
            .ThenBy(option => option.ClusterId)
            .ToArray();
    }

    public static decimal GetExpectedReturnRatePercent(
        decimal productionBonusPercent,
        bool usesFocus = false)
    {
        var effectivePercent = productionBonusPercent
                               + (usesFocus
                                   ? FocusProductionBonusPercent
                                   : 0m);
        var productionBonus = Math.Max(0m, effectivePercent) / 100m;
        return productionBonus <= 0m
            ? 0m
            : Math.Round(
                productionBonus / (1m + productionBonus) * 100m,
                2,
                MidpointRounding.AwayFromZero);
    }

    public static async Task<CraftingModifierCatalog> LoadAsync(
        string path,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            FileBufferSize,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        return await LoadAsync(stream, cancellationToken)
            .ConfigureAwait(false);
    }

    public static async Task<CraftingModifierCatalog> LoadAsync(
        Stream stream,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var document = await JsonDocument.ParseAsync(
                stream,
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        var locations = document.RootElement.ValueKind switch
        {
            JsonValueKind.Array => ReadLocations(document.RootElement),
            JsonValueKind.Object => ReadRawLocations(document.RootElement),
            _ => []
        };
        if (locations.Count == 0
            || locations.All(location =>
                string.IsNullOrWhiteSpace(location.ClusterId)
                && string.IsNullOrWhiteSpace(location.Continent)))
        {
            throw new InvalidDataException(
                "The crafting-modifier catalog contains no usable locations.");
        }

        return new CraftingModifierCatalog(locations);
    }

    public async Task SaveWindowsCacheAsync(
        string path,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var sources = _locations.Select(ToCacheSource).ToArray();
        await using var stream = new FileStream(
            path,
            FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            FileBufferSize,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(
                path,
                UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        await JsonSerializer.SerializeAsync(
                stream,
                sources,
                JsonOptions,
                cancellationToken)
            .ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        stream.Flush(flushToDisk: true);
    }

    private static List<CraftingModifierLocation> ReadRawLocations(
        JsonElement root)
    {
        return TryGetProperty(root, "craftingmodifiers", out var modifiers)
               && TryGetProperty(
                   modifiers,
                   "craftinglocation",
                   out var locations)
            ? ReadLocations(locations)
            : [];
    }

    private static List<CraftingModifierLocation> ReadLocations(
        JsonElement source)
    {
        var result = new List<CraftingModifierLocation>();
        foreach (var location in EnumerateObjectOrArray(source))
        {
            if (location.ValueKind != JsonValueKind.Object)
            {
                throw new FormatException(
                    "A crafting-modifier location is not a JSON object.");
            }

            result.Add(new CraftingModifierLocation(
                ReadString(location, "@clusterid"),
                ReadString(location, "@continent"),
                ReadString(location, "@biome"),
                ReadString(location, "@clusterquality"),
                ReadBonus(location, "craftingbonus"),
                ReadBonus(location, "refiningbonus"),
                ReadModifiers(location)));
        }

        return result;
    }

    private static CraftingModifierBonus? ReadBonus(
        JsonElement source,
        string propertyName)
    {
        if (!TryGetProperty(source, propertyName, out var bonus)
            || bonus.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        return new CraftingModifierBonus(
            ReadString(bonus, "@value"),
            ReadString(bonus, "@islandvalue"));
    }

    private static IReadOnlyList<CraftingModifier> ReadModifiers(
        JsonElement source)
    {
        if (!TryGetProperty(source, "craftingmodifier", out var modifiers))
        {
            return [];
        }

        return EnumerateObjectOrArray(modifiers)
            .Select(modifier =>
            {
                if (modifier.ValueKind != JsonValueKind.Object)
                {
                    throw new FormatException(
                        "A crafting modifier is not a JSON object.");
                }

                return new CraftingModifier(
                    ReadString(modifier, "@name"),
                    ReadString(modifier, "@value"));
            })
            .ToArray();
    }

    private static CraftingLocationResult CreateResult(
        CraftingModifierLocation location,
        WorldCatalogEntry? cluster,
        IReadOnlySet<string> keys)
    {
        var matchingModifier = location.Modifiers
            .Where(modifier => keys.Contains(modifier.Name))
            .Select(modifier => ParsePercent(modifier.Value))
            .DefaultIfEmpty(0m)
            .Max();
        return new CraftingLocationResult(
            cluster?.Index ?? location.ClusterId,
            cluster?.DisplayName ?? location.ClusterId,
            cluster?.Type ?? location.Continent,
            ParsePercent(location.CraftingBonus?.Value),
            matchingModifier);
    }

    private static bool IsOutlandsCraftingCluster(
        WorldCatalogEntry cluster)
    {
        return !string.IsNullOrWhiteSpace(cluster.File)
               && cluster.File.Contains(
                   "_OUT_Q",
                   StringComparison.OrdinalIgnoreCase)
               && cluster.Type.Contains(
                   "OPENPVP_BLACK",
                   StringComparison.OrdinalIgnoreCase);
    }

    private static bool MatchesOutlandsTemplate(
        WorldCatalogEntry cluster,
        CraftingModifierLocation template)
    {
        return BiomeCodes.TryGetValue(template.Biome, out var biomeCode)
               && cluster.File.Contains(
                   "_" + biomeCode + "_",
                   StringComparison.OrdinalIgnoreCase)
               && cluster.File.Contains(
                   "_OUT_" + template.ClusterQuality,
                   StringComparison.OrdinalIgnoreCase);
    }

    private static int GetSortWeight(CraftingLocationResult option)
    {
        if (option.ClusterType.Contains(
                "PLAYERCITY_SAFEAREA",
                StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        if (option.ClusterType.Contains(
                "PLAYERCITY_BLACK_REST",
                StringComparison.OrdinalIgnoreCase))
        {
            return 1;
        }

        return option.ClusterType.Contains(
            "TUNNEL",
            StringComparison.OrdinalIgnoreCase)
            ? 2
            : 3;
    }

    private static decimal ParsePercent(string? value)
    {
        return decimal.TryParse(
            value,
            NumberStyles.Number,
            CultureInfo.InvariantCulture,
            out var result)
            ? result * 100m
            : 0m;
    }

    private static IEnumerable<JsonElement> EnumerateObjectOrArray(
        JsonElement source)
    {
        return source.ValueKind switch
        {
            JsonValueKind.Array => source.EnumerateArray(),
            JsonValueKind.Object => [source],
            _ => []
        };
    }

    private static string ReadString(
        JsonElement source,
        string propertyName)
    {
        if (!TryGetProperty(source, propertyName, out var value))
        {
            return string.Empty;
        }

        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString() ?? string.Empty,
            JsonValueKind.Number or JsonValueKind.True
                or JsonValueKind.False => value.GetRawText(),
            _ => string.Empty
        };
    }

    private static bool TryGetProperty(
        JsonElement source,
        string propertyName,
        out JsonElement value)
    {
        if (source.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in source.EnumerateObject())
            {
                if (string.Equals(
                        property.Name,
                        propertyName,
                        StringComparison.OrdinalIgnoreCase))
                {
                    value = property.Value;
                    return true;
                }
            }
        }

        value = default;
        return false;
    }

    private static CraftingLocationCacheSource ToCacheSource(
        CraftingModifierLocation location)
    {
        return new CraftingLocationCacheSource
        {
            ClusterId = NullIfEmpty(location.ClusterId),
            Continent = NullIfEmpty(location.Continent),
            Biome = NullIfEmpty(location.Biome),
            ClusterQuality = NullIfEmpty(location.ClusterQuality),
            CraftingBonus = ToCacheSource(location.CraftingBonus),
            RefiningBonus = ToCacheSource(location.RefiningBonus),
            Modifiers = location.Modifiers
                .Select(modifier => new ModifierCacheSource
                {
                    Name = NullIfEmpty(modifier.Name),
                    Value = NullIfEmpty(modifier.Value)
                })
                .ToArray()
        };
    }

    private static BonusCacheSource? ToCacheSource(
        CraftingModifierBonus? bonus)
    {
        return bonus is null
            ? null
            : new BonusCacheSource
            {
                Value = NullIfEmpty(bonus.Value),
                IslandValue = NullIfEmpty(bonus.IslandValue)
            };
    }

    private static string? NullIfEmpty(string value)
    {
        return string.IsNullOrEmpty(value) ? null : value;
    }

    private sealed class CraftingLocationCacheSource
    {
        [JsonPropertyName("@clusterid")]
        public string? ClusterId { get; init; }

        [JsonPropertyName("@continent")]
        public string? Continent { get; init; }

        [JsonPropertyName("@biome")]
        public string? Biome { get; init; }

        [JsonPropertyName("@clusterquality")]
        public string? ClusterQuality { get; init; }

        [JsonPropertyName("craftingbonus")]
        public BonusCacheSource? CraftingBonus { get; init; }

        [JsonPropertyName("refiningbonus")]
        public BonusCacheSource? RefiningBonus { get; init; }

        [JsonPropertyName("craftingmodifier")]
        public IReadOnlyList<ModifierCacheSource> Modifiers { get; init; } = [];
    }

    private sealed class BonusCacheSource
    {
        [JsonPropertyName("@value")]
        public string? Value { get; init; }

        [JsonPropertyName("@islandvalue")]
        public string? IslandValue { get; init; }
    }

    private sealed class ModifierCacheSource
    {
        [JsonPropertyName("@name")]
        public string? Name { get; init; }

        [JsonPropertyName("@value")]
        public string? Value { get; init; }
    }
}

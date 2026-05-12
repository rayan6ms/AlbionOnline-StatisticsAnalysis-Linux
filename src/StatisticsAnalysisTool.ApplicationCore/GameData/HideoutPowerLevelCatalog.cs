using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StatisticsAnalysisTool.ApplicationCore.GameData;

public sealed record HideoutPowerLevel(
    string Level,
    string GeneralistCraftingBonus,
    string SpecialistCraftingBonus)
{
    public int ParsedLevel => HideoutPowerLevelCatalog.ParseLevel(Level);
    public decimal GeneralistBonusPercent =>
        HideoutPowerLevelCatalog.ParsePercent(GeneralistCraftingBonus);
    public decimal SpecialistBonusPercent =>
        HideoutPowerLevelCatalog.ParsePercent(SpecialistCraftingBonus);
}

public sealed class HideoutPowerLevelCatalog
{
    private const int FileBufferSize = 65_536;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };
    private readonly IReadOnlyList<HideoutPowerLevel> _powerLevels;

    public HideoutPowerLevelCatalog(
        IEnumerable<HideoutPowerLevel> powerLevels)
    {
        ArgumentNullException.ThrowIfNull(powerLevels);
        _powerLevels = powerLevels.ToArray();
    }

    public static HideoutPowerLevelCatalog Empty { get; } = new([]);
    public int Count => _powerLevels.Count;
    public IReadOnlyList<HideoutPowerLevel> PowerLevels => _powerLevels;
    public IReadOnlyList<HideoutPowerLevel> CraftingPowerLevels =>
        _powerLevels
            .Where(level => level.ParsedLevel is >= 1 and <= 9)
            .OrderBy(level => level.ParsedLevel)
            .ToArray();

    public static async Task<HideoutPowerLevelCatalog> LoadAsync(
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

    public static async Task<HideoutPowerLevelCatalog> LoadAsync(
        Stream stream,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var document = await JsonDocument.ParseAsync(
                stream,
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        var levels = document.RootElement.ValueKind switch
        {
            JsonValueKind.Array => ReadLevels(document.RootElement),
            JsonValueKind.Object => ReadRawLevels(document.RootElement),
            _ => []
        };
        if (levels.Count == 0
            || levels.All(level => string.IsNullOrWhiteSpace(level.Level)))
        {
            throw new InvalidDataException(
                "The hideout catalog contains no usable power levels.");
        }

        return new HideoutPowerLevelCatalog(levels);
    }

    public async Task SaveWindowsCacheAsync(
        string path,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var sources = _powerLevels
            .Select(level => new HideoutPowerLevelCacheSource
            {
                Level = NullIfEmpty(level.Level),
                GeneralistCraftingBonus =
                    NullIfEmpty(level.GeneralistCraftingBonus),
                SpecialistCraftingBonus =
                    NullIfEmpty(level.SpecialistCraftingBonus)
            })
            .ToArray();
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

    internal static int ParseLevel(string? value)
    {
        return int.TryParse(
            value,
            NumberStyles.Integer,
            CultureInfo.InvariantCulture,
            out var result)
            ? result
            : 0;
    }

    internal static decimal ParsePercent(string? value)
    {
        return decimal.TryParse(
            value,
            NumberStyles.Number,
            CultureInfo.InvariantCulture,
            out var result)
            ? result * 100m
            : 0m;
    }

    private static List<HideoutPowerLevel> ReadRawLevels(JsonElement root)
    {
        return TryGetProperty(root, "hideouts", out var hideouts)
               && TryGetProperty(hideouts, "hideout", out var hideout)
               && TryGetProperty(hideout, "powerlevels", out var powerLevels)
               && TryGetProperty(powerLevels, "powerlevel", out var levels)
            ? ReadLevels(levels)
            : [];
    }

    private static List<HideoutPowerLevel> ReadLevels(JsonElement source)
    {
        var result = new List<HideoutPowerLevel>();
        foreach (var level in EnumerateObjectOrArray(source))
        {
            if (level.ValueKind != JsonValueKind.Object)
            {
                throw new FormatException(
                    "A hideout power level is not a JSON object.");
            }

            result.Add(new HideoutPowerLevel(
                ReadString(level, "@level"),
                ReadString(level, "@generalistcraftingbonus"),
                ReadString(level, "@specialistcraftingbonus")));
        }

        return result;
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

    private static string? NullIfEmpty(string value)
    {
        return string.IsNullOrEmpty(value) ? null : value;
    }

    private sealed class HideoutPowerLevelCacheSource
    {
        [JsonPropertyName("@level")]
        public string? Level { get; init; }

        [JsonPropertyName("@generalistcraftingbonus")]
        public string? GeneralistCraftingBonus { get; init; }

        [JsonPropertyName("@specialistcraftingbonus")]
        public string? SpecialistCraftingBonus { get; init; }
    }
}

using System.Globalization;
using System.Text.Json;

namespace StatisticsAnalysisTool.ApplicationCore.GameData;

public sealed record MistsCatalogEntry(
    string Id,
    string TemplatePool,
    string ClusterTier,
    string SubBiome);

public sealed class MistsCatalog
{
    private const int FileBufferSize = 65_536;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly IReadOnlyList<MistsCatalogEntry> _entries;

    public MistsCatalog(IEnumerable<MistsCatalogEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        _entries = entries.ToArray();
    }

    public static MistsCatalog Empty { get; } = new([]);
    public int Count => _entries.Count;
    public IReadOnlyList<MistsCatalogEntry> Entries => _entries;

    public MistsCatalogEntry? GetByIdOrDefault(string? id)
    {
        return _entries.FirstOrDefault(entry => entry.Id == id);
    }

    public int GetTier(
        string? id,
        IFormatProvider? formatProvider = null)
    {
        var entry = GetByIdOrDefault(id);
        return int.TryParse(
            entry?.ClusterTier,
            NumberStyles.Any,
            formatProvider ?? CultureInfo.DefaultThreadCurrentCulture,
            out var tier)
            ? tier
            : 0;
    }

    public static async Task<MistsCatalog> LoadAsync(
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

    public static async Task<MistsCatalog> LoadAsync(
        Stream stream,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var document = await JsonDocument.ParseAsync(
                stream,
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        var entries = document.RootElement.ValueKind switch
        {
            JsonValueKind.Array =>
                ReadEntries(document.RootElement),
            JsonValueKind.Object =>
                ReadWindowsRawEntries(document.RootElement),
            _ => []
        };
        if (entries.Count == 0
            || entries.All(entry => string.IsNullOrWhiteSpace(entry.Id)))
        {
            throw new InvalidDataException(
                "The Mists catalog contains no usable maps.");
        }

        return new MistsCatalog(entries);
    }

    public async Task SaveWindowsCacheAsync(
        string path,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var sources = _entries
            .Select(entry => new MistsCacheSource
            {
                Id = entry.Id,
                TemplatePool = entry.TemplatePool,
                ClusterTier = entry.ClusterTier,
                SubBiome = entry.SubBiome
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

    private static List<MistsCatalogEntry> ReadWindowsRawEntries(
        JsonElement root)
    {
        if (!TryGetProperty(root, "mists", out var mists)
            || !TryGetProperty(mists, "mistsmaps", out var mistsMaps)
            || !TryGetProperty(mistsMaps, "mapset", out var mapSets))
        {
            return [];
        }

        var entries = new List<MistsCatalogEntry>();
        foreach (var mapSet in EnumerateObjectOrArray(mapSets))
        {
            if (mapSet.ValueKind != JsonValueKind.Object)
            {
                throw new FormatException(
                    "A Mists map set is not a JSON object.");
            }

            if (!TryGetProperty(mapSet, "map", out var maps))
            {
                continue;
            }

            entries.AddRange(ReadEntries(maps));
        }

        return entries;
    }

    private static List<MistsCatalogEntry> ReadEntries(
        JsonElement entries)
    {
        var result = new List<MistsCatalogEntry>();
        foreach (var entry in EnumerateObjectOrArray(entries))
        {
            if (entry.ValueKind != JsonValueKind.Object)
            {
                throw new FormatException(
                    "A Mists map is not a JSON object.");
            }

            result.Add(ReadEntry(entry));
        }

        return result;
    }

    private static IEnumerable<JsonElement> EnumerateObjectOrArray(
        JsonElement value)
    {
        return value.ValueKind switch
        {
            JsonValueKind.Array => value.EnumerateArray(),
            JsonValueKind.Object => [value],
            _ => []
        };
    }

    private static MistsCatalogEntry ReadEntry(JsonElement source)
    {
        return new MistsCatalogEntry(
            ReadString(source, "@id", "Id"),
            ReadString(source, "@templatepool", "TemplatePool"),
            ReadString(source, "@clustertier", "ClusterTier"),
            ReadString(source, "@subbiome", "SubBiome"));
    }

    private static string ReadString(
        JsonElement source,
        params string[] propertyNames)
    {
        foreach (var propertyName in propertyNames)
        {
            if (!TryGetProperty(source, propertyName, out var value))
            {
                continue;
            }

            return value.ValueKind switch
            {
                JsonValueKind.String => value.GetString() ?? string.Empty,
                JsonValueKind.Number or JsonValueKind.True
                    or JsonValueKind.False => value.GetRawText(),
                _ => string.Empty
            };
        }

        return string.Empty;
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

    private sealed class MistsCacheSource
    {
        public string Id { get; init; } = string.Empty;
        public string TemplatePool { get; init; } = string.Empty;
        public string ClusterTier { get; init; } = string.Empty;
        public string SubBiome { get; init; } = string.Empty;
    }
}

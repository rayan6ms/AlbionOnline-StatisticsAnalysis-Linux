using System.Text.Json;
using System.Text.Json.Serialization;

namespace StatisticsAnalysisTool.ApplicationCore.GameData;

public sealed record WorldCatalogEntry(
    string Index,
    string DisplayName,
    string Type,
    string File,
    string Enabled,
    string RareResourceDistribution,
    IReadOnlyList<string> MiniMapMarkerTypes);

public sealed class WorldCatalog
{
    private const int FileBufferSize = 65_536;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private readonly IReadOnlyDictionary<string, WorldCatalogEntry>
        _entriesByIndex;

    public WorldCatalog(IEnumerable<WorldCatalogEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);

        var indexed = new Dictionary<string, WorldCatalogEntry>(
            StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            if (string.IsNullOrWhiteSpace(entry.Index))
            {
                continue;
            }

            indexed.TryAdd(entry.Index, entry);
        }

        _entriesByIndex = indexed;
    }

    public static WorldCatalog Empty { get; } = new([]);
    public int Count => _entriesByIndex.Count;
    public IEnumerable<WorldCatalogEntry> Entries =>
        _entriesByIndex.Values;

    public bool TryGet(string? index, out WorldCatalogEntry? entry)
    {
        if (string.IsNullOrWhiteSpace(index))
        {
            entry = null;
            return false;
        }

        return _entriesByIndex.TryGetValue(index, out entry);
    }

    public string ResolveDisplayName(
        string? mapIndex,
        string? sourceClusterIndex = null,
        Func<string, string>? translate = null)
    {
        foreach (var index in new[] { mapIndex, sourceClusterIndex })
        {
            if (TryGet(index, out var entry)
                && !string.IsNullOrWhiteSpace(entry!.DisplayName))
            {
                return ResolveSpecialDisplayName(
                    entry.DisplayName,
                    translate);
            }
        }

        var fallback = !string.IsNullOrWhiteSpace(mapIndex)
            ? mapIndex
            : sourceClusterIndex ?? string.Empty;
        return ResolveSpecialDisplayName(fallback, translate);
    }

    public static string? GetSpecialDisplayNameKey(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var upper = value.ToUpperInvariant();
        if (upper.Contains("HELLCLUSTER"))
        {
            return "HELLGATE";
        }

        if (upper.Contains("RANDOMDUNGEON"))
        {
            return "DUNGEON";
        }

        if (upper.Contains("CORRUPTEDDUNGEON"))
        {
            return "CORRUPTED_LAIR";
        }

        if (upper.Contains("ISLAND"))
        {
            return "ISLAND";
        }

        if (upper.Contains("HIDEOUT"))
        {
            return "HIDEOUT";
        }

        if (upper.Contains("EXPEDITION"))
        {
            return "EXPEDITION";
        }

        if (upper.Contains("ARENA"))
        {
            return "ARENA";
        }

        if (upper.Contains("MISTSDUNGEON"))
        {
            return "MISTS_DUNGEON";
        }

        if (upper.Contains("MISTS"))
        {
            return "MISTS";
        }

        return upper.Contains("HELLDUNGEON")
            ? "ABYSSALDEPTHS"
            : null;
    }

    public static async Task<WorldCatalog> LoadAsync(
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

    public static async Task<WorldCatalog> LoadAsync(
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
        if (entries.Count == 0)
        {
            throw new InvalidDataException(
                "The world catalog contains no usable clusters.");
        }

        return new WorldCatalog(entries);
    }

    public async Task SaveWindowsCacheAsync(
        string path,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var sources = Entries
            .Select(entry => new WorldCacheSource
            {
                Index = entry.Index,
                DisplayName = entry.DisplayName,
                Type = entry.Type,
                File = entry.File,
                Enabled = entry.Enabled,
                RareResourceDistribution =
                    entry.RareResourceDistribution,
                MiniMapMarkers = entry.MiniMapMarkerTypes.Count == 0
                    ? null
                    : new MiniMapMarkersSource
                    {
                        Markers = entry.MiniMapMarkerTypes
                            .Select(type => new MarkerSource
                            {
                                Type = type
                            })
                            .ToArray()
                    }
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

    private static List<WorldCatalogEntry> ReadWindowsRawEntries(
        JsonElement root)
    {
        if (!TryGetProperty(root, "world", out var world)
            || !TryGetProperty(world, "clusters", out var clusters)
            || !TryGetProperty(clusters, "cluster", out var entries))
        {
            return [];
        }

        return ReadEntries(entries);
    }

    private static List<WorldCatalogEntry> ReadEntries(JsonElement entries)
    {
        return entries.ValueKind switch
        {
            JsonValueKind.Array => entries.EnumerateArray()
                .Select(ReadEntry)
                .Where(entry => entry is not null)
                .Cast<WorldCatalogEntry>()
                .ToList(),
            JsonValueKind.Object =>
                ReadEntry(entries) is { } entry ? [entry] : [],
            _ => []
        };
    }

    private static WorldCatalogEntry? ReadEntry(JsonElement source)
    {
        var index = ReadString(source, "@id");
        if (string.IsNullOrWhiteSpace(index))
        {
            return null;
        }

        return new WorldCatalogEntry(
            index,
            ReadString(source, "@displayname"),
            ReadString(source, "@type"),
            ReadString(source, "@file"),
            ReadString(source, "@enabled"),
            ReadString(source, "@rareresourcedistribution"),
            ReadMarkerTypes(source));
    }

    private static IReadOnlyList<string> ReadMarkerTypes(
        JsonElement source)
    {
        if (!TryGetProperty(source, "minimapmarkers", out var markers)
            || !TryGetProperty(markers, "marker", out var marker))
        {
            return [];
        }

        IEnumerable<JsonElement> markerElements = marker.ValueKind switch
        {
            JsonValueKind.Array => marker.EnumerateArray(),
            JsonValueKind.Object => [marker],
            _ => []
        };
        return markerElements
            .Select(value => ReadString(value, "@type"))
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .ToArray();
    }

    private static string ReadString(
        JsonElement source,
        string propertyName)
    {
        return TryGetProperty(source, propertyName, out var value)
            && value.ValueKind == JsonValueKind.String
                ? value.GetString()?.Trim() ?? string.Empty
                : string.Empty;
    }

    private static bool TryGetProperty(
        JsonElement source,
        string propertyName,
        out JsonElement value)
    {
        if (source.ValueKind == JsonValueKind.Object)
        {
            if (source.TryGetProperty(propertyName, out value))
            {
                return true;
            }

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

    private static string ResolveSpecialDisplayName(
        string value,
        Func<string, string>? translate)
    {
        var key = GetSpecialDisplayNameKey(value);
        return key is not null && translate is not null
            ? translate(key)
            : value;
    }

    private sealed record WorldCacheSource
    {
        [JsonPropertyName("@id")]
        public string Index { get; init; } = string.Empty;

        [JsonPropertyName("@displayname")]
        public string DisplayName { get; init; } = string.Empty;

        [JsonPropertyName("@type")]
        public string Type { get; init; } = string.Empty;

        [JsonPropertyName("@file")]
        public string File { get; init; } = string.Empty;

        [JsonPropertyName("@enabled")]
        public string Enabled { get; init; } = string.Empty;

        [JsonPropertyName("@rareresourcedistribution")]
        public string RareResourceDistribution { get; init; } =
            string.Empty;

        [JsonPropertyName("minimapmarkers")]
        public MiniMapMarkersSource? MiniMapMarkers { get; init; }
    }

    private sealed record MiniMapMarkersSource
    {
        [JsonPropertyName("marker")]
        public IReadOnlyList<MarkerSource> Markers { get; init; } = [];
    }

    private sealed record MarkerSource
    {
        [JsonPropertyName("@type")]
        public string Type { get; init; } = string.Empty;
    }
}

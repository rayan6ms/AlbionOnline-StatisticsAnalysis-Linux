using System.Globalization;
using System.Text.Json;
using StatisticsAnalysisTool.ApplicationCore.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Dashboard;

public sealed record DashboardWorldEntry(string? Index, string? UniqueName, string? Type);

/// <summary>Current WPF first ordinal match, preserving raw strings and null versus empty.</summary>
public sealed class DashboardWorldCatalog
{
    private readonly Dictionary<string, DashboardWorldEntry> _entries = new(StringComparer.Ordinal);
    private readonly DashboardWorldEntry? _nullIndex;

    public DashboardWorldCatalog(IEnumerable<DashboardWorldEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        foreach (var entry in entries)
        {
            ArgumentNullException.ThrowIfNull(entry);
            if (entry.Index is null) _nullIndex ??= entry;
            else _entries.TryAdd(entry.Index, entry);
        }
    }

    public DashboardWorldEntry? Find(string? index)
        => index is null ? _nullIndex : _entries.GetValueOrDefault(index);

    public GatheringMapType MapType(string? index, CultureInfo culture)
        => GatheringLocationClassifier.ClassifyMap(index, Find(index)?.Type, culture);

    public string? WorldType(string? index)
    {
        if (index is null) return null;
        var parts = index.Split('@', StringSplitOptions.RemoveEmptyEntries);
        return index.Contains('@') && parts.Length > 0 ? parts[0] : Find(index)?.Type;
    }

    public int ClusterType(string? index)
    {
        var type = Find(index)?.Type;
        if (type is null) return 0;
        return type.Contains("SAFEAREA") ? 4 : type.Contains("YELLOW") ? 5 : type.Contains("RED") ? 6
            : type.Contains("BLACK") || type.Contains("TUNNEL") ? 7 : type.Contains("EXPEDITION") ? 3
            : type.Contains("CORRUPTED") ? 8 : 0;
    }

    public string? UniqueNameOrDefault(string? index, CultureInfo culture, Func<string, string> translate)
    {
        var name = Find(index)?.UniqueName ?? index;
        if (name?.Contains('@') != true) return name;
        var type = MapType(name.Split('@')[1], culture);
        return translate(type switch
        {
            GatheringMapType.HellGate => "HELLGATE", GatheringMapType.RandomDungeon => "DUNGEON",
            GatheringMapType.CorruptedDungeon => "CORRUPTED_LAIR", GatheringMapType.Island => "ISLAND",
            GatheringMapType.Hideout => "HIDEOUT", GatheringMapType.Expedition => "EXPEDITION",
            GatheringMapType.Arena => "ARENA", GatheringMapType.MistsDungeon => "MISTS_DUNGEON",
            GatheringMapType.Mists => "MISTS", GatheringMapType.AbyssalDepths => "ABYSSALDEPTHS",
            GatheringMapType.DragonArea => "DRAGONAREA", GatheringMapType.StaticDungeon => "STATIC_DUNGEONS",
            _ => "UNKNOWN"
        });
    }

    // Load the actual flattened Windows world cache or the extractor's raw world document.
    // Do not adapt WorldCatalog.Entries: that legacy catalog trims and merges case variants.
    public static async Task<DashboardWorldCatalog> LoadAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        using var document = await JsonDocument.ParseAsync(stream,
            new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip }, cancellationToken).ConfigureAwait(false);
        var entries = document.RootElement;
        if (entries.ValueKind != JsonValueKind.Array)
        {
            if (entries.ValueKind != JsonValueKind.Object || !entries.TryGetProperty("world", out var world)
                || world.ValueKind != JsonValueKind.Object || !world.TryGetProperty("clusters", out var clusters)
                || clusters.ValueKind != JsonValueKind.Object || !clusters.TryGetProperty("cluster", out entries))
                throw new JsonException("Missing current world catalog entries.");
        }
        IEnumerable<JsonElement> rows = entries.ValueKind switch
        {
            JsonValueKind.Array => entries.EnumerateArray(), JsonValueKind.Object => [entries],
            _ => throw new JsonException("Invalid current world catalog entries.")
        };
        return new(rows.Select(row => new DashboardWorldEntry(Read(row, "@id"), Read(row, "@displayname"), Read(row, "@type"))));
    }

    private static string? Read(JsonElement row, string key)
    {
        if (row.ValueKind != JsonValueKind.Object) throw new JsonException("Invalid current world catalog row.");
        if (!row.TryGetProperty(key, out var value) || value.ValueKind == JsonValueKind.Null) return null;
        return value.ValueKind == JsonValueKind.String ? value.GetString() : throw new JsonException("Invalid current world catalog string.");
    }
}

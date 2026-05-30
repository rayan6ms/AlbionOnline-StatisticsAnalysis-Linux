using System.Text.Json;
using System.Text.Json.Serialization;

namespace StatisticsAnalysisTool.ApplicationCore.Dashboard;

/// <summary>Current full WPF mob schema; independent of the preserved six-field combat cache.</summary>
public sealed class DashboardMobCatalog
{
    private static readonly JsonSerializerOptions Options = new()
    { NumberHandling = JsonNumberHandling.AllowReadingFromString, ReadCommentHandling = JsonCommentHandling.Skip };
    private readonly DashboardMobDefinition[] _entries;
    private readonly IReadOnlyDictionary<(string Faction, string Avatar), string> _visualNames;

    public DashboardMobCatalog(IEnumerable<DashboardMobDefinition> entries, bool hasDashboardMetadata = true)
    {
        ArgumentNullException.ThrowIfNull(entries);
        _entries = entries.Select(x => x?.Clone() ?? throw new InvalidDataException("Null mob definition.")).ToArray();
        _visualNames = _entries.Where(x => !string.IsNullOrWhiteSpace(x.NameLocatag))
            .GroupBy(Visual).Where(x => x.Key.Faction.Length > 0 && x.Key.Avatar.Length > 0)
            .Select(x => (x.Key, Names: x.Select(m => m.NameLocatag!).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()))
            .Where(x => x.Names.Length == 1).ToDictionary(x => x.Key, x => x.Names[0]);
        foreach (var mob in _entries)
            if (string.IsNullOrWhiteSpace(mob.NameLocatag) && _visualNames.TryGetValue(Visual(mob), out var name)) mob.NameLocatag = name;
        HasDashboardMetadata = hasDashboardMetadata;
    }
    public bool HasDashboardMetadata { get; }
    public IReadOnlyList<DashboardMobDefinition> Entries => _entries.Select(x => x.Clone()).ToArray();
    // Current MobsData uses original source position with the in-game offset 16.
    // Never deduplicate/sort this lookup or substitute a HP-based guess. The caller
    // still attests catalog revision, positional order and event-time readiness.
    public string DiscoveryName(int packetIndex)
    {
        var index = (long)packetIndex - 16;
        var name = index >= 0 && index < _entries.Length ? _entries[(int)index].UniqueName : null;
        return string.IsNullOrWhiteSpace(name) ? "UNKNOWN_MOB" : name;
    }
    public string Name(DashboardMobDefinition mob, Func<string, string> gameTranslation)
    {
        var keys = new[] { mob.NameLocatag, string.IsNullOrWhiteSpace(mob.UniqueName) ? "" : $"@MOB_{mob.UniqueName}",
            _visualNames.GetValueOrDefault(Visual(mob)) };
        foreach (var key in keys)
        {
            if (string.IsNullOrWhiteSpace(key)) continue;
            var translated = gameTranslation(key);
            if (!string.Equals(translated, key, StringComparison.Ordinal)) return translated;
        }
        return mob.UniqueName ?? string.Empty;
    }
    public static async Task<DashboardMobCatalog> LoadAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        using var document = await JsonDocument.ParseAsync(stream, new() { CommentHandling = JsonCommentHandling.Skip }, cancellationToken);
        var root = document.RootElement;
        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("Mobs", out var mobs) && mobs.TryGetProperty("Mob", out var rows)) root = rows;
        var sources = root.ValueKind switch
        { JsonValueKind.Array => root.EnumerateArray().ToArray(), JsonValueKind.Object when root.TryGetProperty("@uniquename", out _) => [root],
            _ => throw new InvalidDataException("Invalid current mob catalog shape.") };
        var definitions = sources.Select(x => x.Deserialize<DashboardMobDefinition>(Options)
            ?? throw new InvalidDataException("Null mob definition.")).ToArray();
        if (definitions.Length == 0) throw new InvalidDataException("Empty current mob catalog.");
        return new(definitions, sources.Any(x => x.TryGetProperty("@mobtypecategory", out _)));
    }
    private static (string Faction, string Avatar) Visual(DashboardMobDefinition mob)
        => (Normalize(mob.Faction), Normalize(mob.Avatar));
    private static string Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? string.Empty : value.ToUpperInvariant();
}

using System.Text.RegularExpressions;

namespace StatisticsAnalysisTool.Network.Tracking;

// Numeric Windows entry types. These are candidates: catalog/dungeon proof is
// resolved at the desktop for this event, never from the latest snapshot.
public sealed record TrackingDashboardLootCandidate(int ValueType, long ObjectId, int ItemIndex = 0,
    int ItemQuantity = 0, long EstimatedMarketValueInternal = 0, int UpdatedRarity = 0,
    int RegisteredRarity = 0, string UniqueName = null)
{
    public string LootedFromName { get; init; }
}
public sealed record TrackingDashboardLootBatch(IReadOnlyList<TrackingDashboardLootCandidate> Candidates)
{
    public bool HasIncompleteEvidence { get; init; }
}

public static class DashboardLootRules
{
    public static bool IsMobBody(string name) => !string.IsNullOrEmpty(name) && name.Contains("@MOB", StringComparison.Ordinal);
    public static bool TryTotal(int itemIndex, int quantity, double unitValue, out double total)
    {
        total = Math.Max(0, unitValue) * quantity;
        return itemIndex > 0 && quantity > 0 && double.IsFinite(unitValue);
    }
    public static bool IsStandaloneArea(int dungeon) => dungeon is >= 4 and <= 10;
    public static string AreaIndex(int map, int dungeon, string index, string source)
        => IsStandaloneArea(dungeon) ? string.Empty : map == 1 && !string.IsNullOrWhiteSpace(source) ? source : index ?? string.Empty;
    public static int ValueClass(double value) => value < 10_000 ? 0 : value < 100_000 ? 1 : value <= 500_000 ? 2 : 3;
    public static double Share(double value, double total) => total > 0 ? value * 100d / total : 0;
    public static int Rarity(string name, int registered, int updated)
    {
        if (updated != 0) return updated;
        if (registered != 0) return registered;
        if (string.IsNullOrEmpty(name)) return 0;
        var patterns = new[]
        {
            @"\w*_STANDARD\b|\w*_STANDARD_[T][4-8]|\w*_STANDARD_STANDARD_[T][4-8]|STATIC_\w*_POI",
            @"\w*_UNCOMMON\b|\w*_UNCOMMON_[T][4-8]|\w*_STANDARD_UNCOMMON_[T][4-8]|STATIC_\w*_CHAMPION",
            @"\w*_RARE\b|\w*_RARE_[T][4-8]|\w*_STANDARD_RARE_[T][4-8]|STATIC_\w*_MINIBOSS",
            @"\w*_LEGENDARY\b|\w*_LEGENDARY_[T][4-8]|\w*_STANDARD_LEGENDARY_[T][4-8]|STATIC_\w*_BOSS"
        };
        for (var i = 0; i < patterns.Length; i++) if (Regex.IsMatch(name, patterns[i])) return i + 1;
        return 0;
    }
}

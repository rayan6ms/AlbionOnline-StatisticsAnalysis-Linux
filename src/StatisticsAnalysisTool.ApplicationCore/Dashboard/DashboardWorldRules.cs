using System.Globalization;

namespace StatisticsAnalysisTool.ApplicationCore.Dashboard;

public static class DashboardWorldRules
{
    // ClusterInfo.GetClusterType uses current-culture uppercasing and this exact precedence.
    public static int ClusterMode(string? type, CultureInfo culture)
    {
        if (string.IsNullOrEmpty(type)) return 0;
        var upper = type.ToUpper(culture);
        if (new[] { "TUNNEL_BLACK_LOW", "TUNNEL_BLACK_MEDIUM", "TUNNEL_BLACK_HIGH", "TUNNEL_LOW",
                "TUNNEL_MEDIUM", "TUNNEL_HIGH", "TUNNEL_DEEP", "TUNNEL_ROYAL", "TUNNEL_HIDEOUT" }.Any(upper.Contains)) return 5;
        if (upper.Contains("SAFEAREA") || upper == "HIDEOUT" || upper.Contains("PLAYERCITY")) return 1;
        if (upper.Contains("ISLAND")) return 6;
        if (upper.Contains("YELLOW")) return 2;
        if (upper.Contains("RED")) return 3;
        if (upper.Contains("BLACK")) return 4;
        return upper.Contains("MISTS") ? 7 : 0;
    }

    // DungeonData.GetDungeonMode is case-sensitive and stops on any recognized mode,
    // including non-random modes; filtering to Solo/Standard/Avalon happens afterwards.
    public static int DungeonMode(string? name)
    {
        if (string.IsNullOrEmpty(name)) return 0;
        if (name.Contains("HD_SHRINE_WRATH_BUFF")) return 9;
        if (name.Contains("CORRUPTED")) return 5;
        if (name.Contains("STATIC_")) return 11;
        if (name.Contains("HELL_") || name.Contains("HELLGATE")) return 4;
        if (name.Contains("_SOLO_") || name.Contains("GENERAL_SHRINE_COMBAT_BUFF")) return 1;
        if (name.Contains("_VETERAN_") || name.Contains("_HALLOWEEN")) return 2;
        return name.Contains("AVALON") ? 3 : 0;
    }

    public static int DungeonMode(params string?[]? names)
    {
        foreach (var name in names ?? [])
        {
            var mode = DungeonMode(name);
            if (mode != 0) return mode;
        }
        return 0;
    }

    public static int RandomDungeonExitTier(string? name)
        => !string.IsNullOrWhiteSpace(name) && name.Length >= 2 && name[0] == 'T'
            && int.TryParse(name.AsSpan(1, 1), out var tier) && tier is >= 1 and <= 8 ? tier : -1;

    public static int RandomDungeonExitMode(string? name)
        => string.IsNullOrWhiteSpace(name) ? 0 : name.Contains("AVALON") ? 3
            : name.Contains("_SOLO") ? 1 : RandomDungeonExitTier(name) != -1 ? 2 : 0;

    public static bool IsDragonAreaExit(string? name)
        => !string.IsNullOrWhiteSpace(name) && name.StartsWith("DRAGON_AREA_", StringComparison.Ordinal)
            && new[] { "_SMALL", "_CHEST_SOLO", "_MEDIUM", "_CHEST_VETERAN", "_LARGE", "_CHEST_ELITE" }
                .Any(x => name.Contains(x, StringComparison.Ordinal));
}

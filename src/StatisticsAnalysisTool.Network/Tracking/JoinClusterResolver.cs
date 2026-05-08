namespace StatisticsAnalysisTool.Network.Tracking;

public sealed record TrackingJoinParentClusters(string Primary, string Secondary);

public static class JoinClusterResolver
{
    public static string ResolveSourceClusterIndex(
        string primary, string secondary, bool isStaticDungeon)
    {
        var preferred = isStaticDungeon ? secondary : primary;
        var fallback = isStaticDungeon ? primary : secondary;
        return string.IsNullOrWhiteSpace(preferred) ? fallback ?? string.Empty : preferred;
    }

    public static string GetClusterIndex(
        IReadOnlyDictionary<byte, object> parameters, byte index)
        => parameters.TryGetValue(index, out var value)
            ? value?.ToString() ?? string.Empty : string.Empty;

    public static TrackingZoneIdentity ExtractZone(
        IReadOnlyDictionary<byte, object> parameters)
    {
        var mapIndex = GetClusterIndex(parameters, 8);
        var parents = new TrackingJoinParentClusters(
            GetClusterIndex(parameters, 65), GetClusterIndex(parameters, 66));
        var source = ResolveSourceClusterIndex(parents.Primary, parents.Secondary, false);
        return string.IsNullOrWhiteSpace(mapIndex) && string.IsNullOrWhiteSpace(source)
            ? null : new TrackingZoneIdentity(mapIndex, source)
            {
                JoinParentClusters = parents,
                HomeClusterIndex = GetClusterIndex(parameters, 67)
            };
    }

    public static bool IsStaticDungeon(string mapIndex, string catalogType)
    {
        // Windows applies these dynamic/special map rules before its catalog lookup.
        if (string.IsNullOrWhiteSpace(mapIndex)
            || new[] { "HELLCLUSTER", "RANDOMDUNGEON", "CORRUPTEDDUNGEON", "ISLAND",
                "HIDEOUT", "EXPEDITION", "ARENA", "MISTSDUNGEON", "MISTS",
                "HELLDUNGEON", "DRAGONAREA" }.Any(
                    token => mapIndex.Contains(token, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        return catalogType is "DUNGEON_SAFEAREA" or "DUNGEON_YELLOW" or "DUNGEON_RED"
            or "DUNGEON_BLACK_1" or "DUNGEON_BLACK_2" or "DUNGEON_BLACK_3"
            or "DUNGEON_BLACK_4" or "DUNGEON_BLACK_5" or "DUNGEON_BLACK_6";
    }
}

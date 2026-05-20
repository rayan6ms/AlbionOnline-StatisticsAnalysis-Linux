using System.Text.RegularExpressions;

namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public static class DashboardChestClassifier
{
    public static IReadOnlyList<DashboardChestRarity> DisplayRarities { get; } =
    [
        DashboardChestRarity.Common,
        DashboardChestRarity.Uncommon,
        DashboardChestRarity.Rare,
        DashboardChestRarity.Legendary
    ];

    public static IReadOnlyList<DashboardChestType> DisplayTypes { get; } =
    [
        DashboardChestType.RandomSoloDungeon,
        DashboardChestType.RandomGroupDungeon,
        DashboardChestType.Avalon,
        DashboardChestType.OpenWorld,
        DashboardChestType.HellGate,
        DashboardChestType.Corrupted
    ];

    public static DashboardChestRarity GetRarity(string? uniqueName)
    {
        if (string.IsNullOrWhiteSpace(uniqueName))
        {
            return DashboardChestRarity.Unknown;
        }

        if (Regex.IsMatch(
                uniqueName,
                @"\w*_STANDARD\b|\w*_STANDARD_[T][4-8]|\w*_STANDARD_STANDARD_[T][4-8]|STATIC_\w*_POI"))
        {
            return DashboardChestRarity.Common;
        }

        if (Regex.IsMatch(
                uniqueName,
                @"\w*_UNCOMMON\b|\w*_UNCOMMON_[T][4-8]|\w*_STANDARD_UNCOMMON_[T][4-8]|STATIC_\w*_CHAMPION"))
        {
            return DashboardChestRarity.Uncommon;
        }

        if (Regex.IsMatch(
                uniqueName,
                @"\w*_RARE\b|\w*_RARE_[T][4-8]|\w*_STANDARD_RARE_[T][4-8]|STATIC_\w*_MINIBOSS"))
        {
            return DashboardChestRarity.Rare;
        }

        return Regex.IsMatch(
            uniqueName,
            @"\w*_LEGENDARY\b|\w*_LEGENDARY_[T][4-8]|\w*_STANDARD_LEGENDARY_[T][4-8]|STATIC_\w*_BOSS")
            ? DashboardChestRarity.Legendary
            : DashboardChestRarity.Unknown;
    }

    public static DashboardChestType GetType(string? uniqueName)
    {
        if (string.IsNullOrWhiteSpace(uniqueName))
        {
            return DashboardChestType.Unknown;
        }

        var tokens = uniqueName.Split('_');
        if (tokens.Contains("MISTS"))
        {
            return DashboardChestType.Mist;
        }

        if (tokens.Contains("TREASURE"))
        {
            return DashboardChestType.OpenWorld;
        }

        if (tokens.Contains("STATIC"))
        {
            return DashboardChestType.StaticDungeon;
        }

        if (tokens.Contains("AVALON"))
        {
            return DashboardChestType.Avalon;
        }

        if (tokens.Contains("CORRUPTED"))
        {
            return DashboardChestType.Corrupted;
        }

        if (tokens.Contains("HELL"))
        {
            return DashboardChestType.HellGate;
        }

        if (Regex.IsMatch(
                uniqueName,
                @"_VETERAN_CHEST_|[^SOLO]_CHEST_BOSS_HALLOWEEN_"))
        {
            return DashboardChestType.RandomGroupDungeon;
        }

        return Regex.IsMatch(uniqueName, @"_SOLO_BOOKCHEST_|_SOLO_CHEST_")
            ? DashboardChestType.RandomSoloDungeon
            : DashboardChestType.Unknown;
    }
}

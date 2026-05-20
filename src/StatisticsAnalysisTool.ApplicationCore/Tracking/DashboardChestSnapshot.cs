namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public enum DashboardChestRarity
{
    Unknown = 0,
    Common = 1,
    Uncommon = 2,
    Rare = 3,
    Legendary = 4
}

public enum DashboardChestType
{
    Unknown = 0,
    OpenWorld = 1,
    RandomGroupDungeon = 2,
    RandomSoloDungeon = 3,
    HellGate = 4,
    Corrupted = 5,
    StaticDungeon = 6,
    Avalon = 7,
    Mist = 8
}

public sealed record DashboardChestPeriodCounts(
    int Last7Days,
    int Last30Days,
    int Last365Days)
{
    public static DashboardChestPeriodCounts Empty { get; } = new(0, 0, 0);
}

public sealed record DashboardChestRaritySnapshot(
    DashboardChestRarity Rarity,
    DashboardChestPeriodCounts Counts);

public sealed record DashboardChestCategorySnapshot(
    DashboardChestType Type,
    IReadOnlyList<DashboardChestRaritySnapshot> Rarities)
{
    public DashboardChestPeriodCounts Get(DashboardChestRarity rarity)
    {
        return Rarities.FirstOrDefault(x => x.Rarity == rarity)?.Counts
               ?? DashboardChestPeriodCounts.Empty;
    }
}

public sealed record DashboardChestSnapshot(
    IReadOnlyList<DashboardChestCategorySnapshot> Categories)
{
    public static DashboardChestSnapshot Empty { get; } = CreateEmpty();

    public DashboardChestCategorySnapshot Get(DashboardChestType type)
    {
        return Categories.FirstOrDefault(x => x.Type == type)
               ?? CreateCategory(type);
    }

    internal static DashboardChestCategorySnapshot CreateCategory(
        DashboardChestType type,
        Func<DashboardChestRarity, DashboardChestPeriodCounts>? counts = null)
    {
        return new DashboardChestCategorySnapshot(
            type,
            DashboardChestClassifier.DisplayRarities
                .Select(rarity => new DashboardChestRaritySnapshot(
                    rarity,
                    counts?.Invoke(rarity) ?? DashboardChestPeriodCounts.Empty))
                .ToArray());
    }

    private static DashboardChestSnapshot CreateEmpty()
    {
        return new DashboardChestSnapshot(
            DashboardChestClassifier.DisplayTypes
                .Select(type => CreateCategory(type))
                .ToArray());
    }
}

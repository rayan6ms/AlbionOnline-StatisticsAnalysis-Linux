namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public sealed record DamageMeterTopStatisticsEntry(
    int Rank,
    string PlayerName,
    long Value);

public sealed record DamageMeterTopStatisticsSnapshot(
    IReadOnlyList<DamageMeterTopStatisticsEntry> TopSingleHits,
    IReadOnlyList<DamageMeterTopStatisticsEntry> TopSingleHeals,
    IReadOnlyList<DamageMeterTopStatisticsEntry> TopLastHits,
    IReadOnlyList<DamageMeterTopStatisticsEntry> TopOverheals,
    IReadOnlyList<DamageMeterTopStatisticsEntry> TopTakenDamage,
    IReadOnlyList<DamageMeterTopStatisticsEntry> TopBurstDamageFiveSeconds,
    IReadOnlyList<DamageMeterTopStatisticsEntry> TopBurstDamageTenSeconds,
    IReadOnlyList<DamageMeterTopStatisticsEntry> TopAttackedTargets)
{
    public static DamageMeterTopStatisticsSnapshot Empty { get; } =
        new([], [], [], [], [], [], [], []);
}

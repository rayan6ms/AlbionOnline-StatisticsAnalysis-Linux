using System.Globalization;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.LinuxDesktop.ViewModels;

internal enum DashboardFixtureMode
{
    Empty,
    Loading,
    Error,
    Populated
}

internal sealed record DashboardFixtureData(
    DashboardFixtureMode Mode,
    DateTimeOffset Now,
    TrackingPlayerIdentity? Player,
    DashboardSessionSnapshot Session,
    DashboardKillDeathSnapshot KillDeath,
    bool IsKillDeathLoading,
    DashboardChestSnapshot Chests,
    DashboardRepairCostSnapshot RepairCosts)
{
    private static readonly DashboardStatisticValueType[] HistoryTypes =
    [
        DashboardStatisticValueType.Fame,
        DashboardStatisticValueType.Silver,
        DashboardStatisticValueType.ReSpec,
        DashboardStatisticValueType.FactionFame,
        DashboardStatisticValueType.FactionPoints,
        DashboardStatisticValueType.Might,
        DashboardStatisticValueType.Favor
    ];

    public static DashboardFixtureData? Create(
        string? modeName,
        DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(modeName))
        {
            return null;
        }

        if (!Enum.TryParse<DashboardFixtureMode>(
                modeName,
                ignoreCase: true,
                out var mode))
        {
            throw new ArgumentException(
                $"Unknown Dashboard fixture mode '{modeName}'.",
                nameof(modeName));
        }

        var player = mode == DashboardFixtureMode.Empty
            ? null
            : new TrackingPlayerIdentity(
                "Fixture Player",
                AlbionServerLocation.Europe)
            {
                CharacterGuid = Guid.Parse(
                    "5d4376cc-a77b-4a35-86ef-75d3b6286aa9")
            };
        var emptySession = DashboardSessionSnapshot.Empty(now);
        var session = mode == DashboardFixtureMode.Populated
            ? new DashboardSessionSnapshot(
                now.AddHours(-2).AddMinutes(-17),
                TimeSpan.FromHours(2.283),
                new DashboardSessionValue(1_284_430, 562_530),
                new DashboardSessionValue(846_220, 370_460),
                new DashboardSessionValue(42_680, 18_690),
                new DashboardSessionValue(31_450, 13_770),
                new DashboardSessionValue(18_920, 8_280),
                new DashboardSessionValue(76_340, 33_420))
            : emptySession;
        var killDeath = mode switch
        {
            DashboardFixtureMode.Populated => new DashboardKillDeathSnapshot(
                player,
                2, 9, 31,
                4, 18, 67,
                1, 6, 22,
                1_427, 1_368, 1_391,
                now.AddMinutes(-3),
                false,
                null),
            DashboardFixtureMode.Error => new DashboardKillDeathSnapshot(
                player,
                0, 0, 0,
                0, 0, 0,
                0, 0, 0,
                0, 0, 0,
                now.AddHours(-1),
                true,
                "Deterministic fixture service failure"),
            _ => DashboardKillDeathSnapshot.Waiting
        };

        return new DashboardFixtureData(
            mode,
            now,
            player,
            session,
            killDeath,
            mode == DashboardFixtureMode.Loading,
            mode == DashboardFixtureMode.Populated
                ? CreatePopulatedChests()
                : DashboardChestSnapshot.Empty,
            mode == DashboardFixtureMode.Populated
                ? new DashboardRepairCostSnapshot(18_450, 97_320, 428_760)
                : DashboardRepairCostSnapshot.Empty);
    }

    public DashboardHistoryChartSnapshot CreateHistoryChart(
        DashboardHistoryRange range,
        IReadOnlyCollection<DashboardStatisticValueType> selectedTypes,
        CultureInfo culture)
    {
        var (count, hourly) = range switch
        {
            DashboardHistoryRange.Hours12 => (12, true),
            DashboardHistoryRange.Hours24 => (24, true),
            DashboardHistoryRange.Days3 => (3, false),
            DashboardHistoryRange.Days7 => (7, false),
            DashboardHistoryRange.Days30 => (30, false),
            _ => throw new ArgumentOutOfRangeException(nameof(range), range, null)
        };
        var localNow = Now.ToLocalTime();
        var labels = Enumerable.Range(0, count)
            .Select(index =>
            {
                var bucket = hourly
                    ? new DateTimeOffset(
                        localNow.Year,
                        localNow.Month,
                        localNow.Day,
                        localNow.Hour,
                        0,
                        0,
                        localNow.Offset).AddHours(index - count + 1)
                    : new DateTimeOffset(
                        localNow.Year,
                        localNow.Month,
                        localNow.Day,
                        0,
                        0,
                        0,
                        localNow.Offset).AddDays(index - count + 1);
                return bucket.ToString(
                    hourly ? "dd.MM HH:mm" : "d",
                    culture);
            })
            .ToArray();
        var selected = selectedTypes.ToHashSet();
        var series = HistoryTypes
            .Where(selected.Contains)
            .Select((type, typeIndex) =>
                new DashboardHistoryChartSeries(
                    type,
                    Enumerable.Range(0, count)
                        .Select(index =>
                            Mode == DashboardFixtureMode.Populated
                                ? (typeIndex + 1) * 120d
                                  + index * (typeIndex + 2) * 17d
                                  + (index % 4) * 53d
                                : 0d)
                        .ToArray()))
            .ToArray();
        return new DashboardHistoryChartSnapshot(labels, series);
    }

    private static DashboardChestSnapshot CreatePopulatedChests()
    {
        return new DashboardChestSnapshot(
            DashboardChestClassifier.DisplayTypes
                .Select((type, typeIndex) =>
                    new DashboardChestCategorySnapshot(
                        type,
                        DashboardChestClassifier.DisplayRarities
                            .Select((rarity, rarityIndex) =>
                                new DashboardChestRaritySnapshot(
                                    rarity,
                                    new DashboardChestPeriodCounts(
                                        1 + typeIndex + rarityIndex,
                                        4 + typeIndex * 2 + rarityIndex,
                                        12 + typeIndex * 3 + rarityIndex * 2)))
                            .ToArray()))
                .ToArray());
    }
}

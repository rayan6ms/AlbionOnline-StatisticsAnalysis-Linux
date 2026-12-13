namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public enum DungeonStatisticsTimeRange
{
    Unknown,
    Today,
    Last7Days,
    Last30Days,
    Last365Days,
    Total
}

public enum DungeonRunDeleteScope
{
    Selected,
    CompletedWithZeroFame,
    All,
    Today
}

public readonly record struct DungeonRunIdentity(
    long EnteredAtUtcTicks,
    string MapGuids)
{
    public static DungeonRunIdentity From(
        DungeonSessionRunSnapshot run)
    {
        ArgumentNullException.ThrowIfNull(run);
        return new DungeonRunIdentity(
            run.EnteredAt.UtcTicks,
            string.Join(',', run.MapGuids));
    }
}

public sealed record DungeonFeatureFilter(
    DungeonStatisticsTimeRange TimeRange,
    DungeonSessionMode Mode,
    IReadOnlySet<int> Tiers,
    IReadOnlySet<int> Levels)
{
    public static DungeonFeatureFilter Default { get; } = new(
        DungeonStatisticsTimeRange.Total,
        DungeonSessionMode.Unknown,
        new HashSet<int>(Enumerable.Range(-1, 10)),
        new HashSet<int>(Enumerable.Range(-1, 6)));
}

public sealed record DungeonStatisticsSnapshot(
    int Entered,
    int RunTimeTotalInSeconds,
    DungeonSessionValues Values,
    double LootInSilver,
    DungeonSessionLootItem? MostValuableLoot,
    double FameAverage,
    double ReSpecAverage,
    double SilverAverage,
    double MightAverage,
    double FavorAverage,
    double LootInSilverAverage,
    double FamePerHour,
    double ReSpecPerHour,
    double SilverPerHour,
    double MightPerHour,
    double FavorPerHour,
    double LootInSilverPerHour,
    int EnteredCommon,
    int EnteredUncommon,
    int EnteredRare,
    int EnteredEpic,
    int EnteredLegendary,
    int OpenedStandardChests,
    int OpenedUncommonChests,
    int OpenedRareChests,
    int OpenedLegendaryChests,
    int OpenedStandardBookChests,
    int OpenedUncommonBookChests,
    int OpenedRareBookChests,
    int Fights,
    int Kills,
    int Deaths)
{
    public static DungeonStatisticsSnapshot Empty { get; } =
        Create([], DungeonSessionMode.Unknown);

    internal static DungeonStatisticsSnapshot Create(
        IReadOnlyList<DungeonSessionRunSnapshot> runs,
        DungeonSessionMode mode)
    {
        var runTime = runs.Sum(run => run.TotalRunTimeInSeconds);
        var entered = runs.Count;
        var fame = runs.Sum(run => run.Values.Fame);
        var reSpec = runs.Sum(run => run.Values.ReSpec);
        var silver = runs.Sum(run => run.Values.Silver);
        var might = runs.Sum(run => run.Values.Might);
        var favor = runs.Sum(run => run.Values.Favor);
        var loot = runs.SelectMany(run => run.Loot).ToArray();

        var enteredCommon = 0;
        var enteredUncommon = 0;
        var enteredRare = 0;
        var enteredEpic = 0;
        var enteredLegendary = 0;
        if (mode == DungeonSessionMode.Mists)
        {
            enteredCommon = runs.Count(run =>
                run.MistsRarity == DungeonSessionMistsRarity.Common);
            enteredUncommon = runs.Count(run =>
                run.MistsRarity == DungeonSessionMistsRarity.Uncommon);
            enteredRare = runs.Count(run =>
                run.MistsRarity == DungeonSessionMistsRarity.Rare);
            enteredEpic = runs.Count(run =>
                run.MistsRarity == DungeonSessionMistsRarity.Epic);
            enteredLegendary = runs.Count(run =>
                run.MistsRarity == DungeonSessionMistsRarity.Legendary);
        }
        else if (mode is DungeonSessionMode.Solo
                     or DungeonSessionMode.Standard
                     or DungeonSessionMode.Avalon)
        {
            enteredCommon = runs.Count(run => run.Level == 0);
            enteredUncommon = runs.Count(run => run.Level == 1);
            enteredRare = runs.Count(run => run.Level == 2);
            enteredEpic = runs.Count(run => run.Level == 3);
            enteredLegendary = runs.Count(run => run.Level == 4);
        }

        var hasChestStatistics = mode is
            DungeonSessionMode.Solo
            or DungeonSessionMode.Standard
            or DungeonSessionMode.Avalon
            or DungeonSessionMode.Corrupted
            or DungeonSessionMode.HellGate
            or DungeonSessionMode.AbyssalDepths;
        var hasBookChestStatistics = mode is
            DungeonSessionMode.Solo
            or DungeonSessionMode.Standard
            or DungeonSessionMode.Avalon
            or DungeonSessionMode.Corrupted
            or DungeonSessionMode.HellGate;
        var hasFightStatistics = mode is
            DungeonSessionMode.HellGate
            or DungeonSessionMode.AbyssalDepths;

        var lootInSilver = loot.Sum(item =>
            item.EstimatedMarketValue);
        return new DungeonStatisticsSnapshot(
            entered,
            runTime,
            new DungeonSessionValues(
                fame,
                reSpec,
                silver,
                might,
                favor),
            lootInSilver,
            loot.MaxBy(item => item.EstimatedMarketValueInternal),
            Average(fame, entered),
            Average(reSpec, entered),
            Average(silver, entered),
            Average(might, entered),
            Average(favor, entered),
            Average(lootInSilver, entered),
            PerHour(fame, runTime),
            PerHour(reSpec, runTime),
            PerHour(silver, runTime),
            PerHour(might, runTime),
            PerHour(favor, runTime),
            PerHour(lootInSilver, runTime),
            enteredCommon,
            enteredUncommon,
            enteredRare,
            enteredEpic,
            enteredLegendary,
            hasChestStatistics
                ? CountOpened(
                    runs,
                    DungeonSessionPointOfInterestType.Chest,
                    DungeonSessionTreasureRarity.Common)
                : 0,
            hasChestStatistics
                ? CountOpened(
                    runs,
                    DungeonSessionPointOfInterestType.Chest,
                    DungeonSessionTreasureRarity.Uncommon)
                : 0,
            hasChestStatistics
                ? CountOpened(
                    runs,
                    DungeonSessionPointOfInterestType.Chest,
                    DungeonSessionTreasureRarity.Rare)
                : 0,
            hasChestStatistics
                ? CountOpened(
                    runs,
                    DungeonSessionPointOfInterestType.Chest,
                    DungeonSessionTreasureRarity.Legendary)
                : 0,
            hasBookChestStatistics
                ? CountOpened(
                    runs,
                    DungeonSessionPointOfInterestType.BookChest,
                    DungeonSessionTreasureRarity.Common)
                : 0,
            hasBookChestStatistics
                ? CountOpened(
                    runs,
                    DungeonSessionPointOfInterestType.BookChest,
                    DungeonSessionTreasureRarity.Uncommon)
                : 0,
            hasBookChestStatistics
                ? CountOpened(
                    runs,
                    DungeonSessionPointOfInterestType.BookChest,
                    DungeonSessionTreasureRarity.Rare)
                : 0,
            hasFightStatistics
                ? runs.Count(run => run.KillStatus is
                    DungeonSessionKillStatus.LocalPlayerDead
                    or DungeonSessionKillStatus.OpponentDead)
                : 0,
            hasFightStatistics
                ? runs.Count(run =>
                    run.KillStatus
                    == DungeonSessionKillStatus.OpponentDead)
                : 0,
            hasFightStatistics
                ? runs.Count(run =>
                    run.KillStatus
                    == DungeonSessionKillStatus.LocalPlayerDead)
                : 0);
    }

    private static int CountOpened(
        IEnumerable<DungeonSessionRunSnapshot> runs,
        DungeonSessionPointOfInterestType type,
        DungeonSessionTreasureRarity rarity)
    {
        return runs.Sum(run => run.Events.Count(point =>
            point.Type == type
            && point.Rarity == rarity
            && point.Status
            == DungeonSessionPointOfInterestStatus.Open));
    }

    private static double Average(double value, int entered)
    {
        if (entered <= 0)
        {
            return 99_999_999.99;
        }

        var result = value / entered;
        return double.IsFinite(result)
            ? result
            : 99_999_999.99;
    }

    private static double PerHour(double value, int seconds)
    {
        return seconds <= 0
            ? double.MaxValue
            : value / (seconds / 3600d);
    }
}

public sealed record DungeonFeatureProjection(
    DungeonSessionSnapshot Session,
    DungeonFeatureFilter Filter,
    IReadOnlyList<DungeonSessionRunSnapshot> FilteredRuns,
    DungeonStatisticsSnapshot Statistics,
    IReadOnlySet<DungeonRunIdentity> SelectedRuns)
{
    public static DungeonFeatureProjection Create(
        DungeonSessionSnapshot session,
        DungeonFeatureFilter? filter,
        IEnumerable<DungeonRunIdentity>? selectedRuns,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(session);
        var effectiveFilter = Normalize(filter);
        var selected = selectedRuns?.ToHashSet()
                       ?? [];
        var filtered = session.Runs
            .Where(run => Matches(run, effectiveFilter, now))
            .OrderByDescending(run => run.EnteredAt)
            .ToArray();
        selected.IntersectWith(session.Runs.Select(
            DungeonRunIdentity.From));
        return new DungeonFeatureProjection(
            session,
            effectiveFilter,
            filtered,
            DungeonStatisticsSnapshot.Create(
                filtered,
                effectiveFilter.Mode),
            selected);
    }

    private static DungeonFeatureFilter Normalize(
        DungeonFeatureFilter? filter)
    {
        if (filter is null)
        {
            return DungeonFeatureFilter.Default;
        }

        var timeRange = Enum.IsDefined(filter.TimeRange)
            ? filter.TimeRange
            : DungeonStatisticsTimeRange.Total;
        var mode = Enum.IsDefined(filter.Mode)
            ? filter.Mode
            : DungeonSessionMode.Unknown;
        return filter with
        {
            TimeRange = timeRange,
            Mode = mode,
            Tiers = filter.Tiers?.ToHashSet() ?? [],
            Levels = filter.Levels?.ToHashSet() ?? []
        };
    }

    private static bool Matches(
        DungeonSessionRunSnapshot run,
        DungeonFeatureFilter filter,
        DateTimeOffset now)
    {
        return MatchesTime(run, filter.TimeRange, now)
               && MatchesMode(run, filter.Mode)
               && MatchesTier(run, filter.Tiers)
               && MatchesLevel(run, filter.Levels);
    }

    private static bool MatchesTime(
        DungeonSessionRunSnapshot run,
        DungeonStatisticsTimeRange range,
        DateTimeOffset now)
    {
        var utcNow = now.ToUniversalTime();
        return range switch
        {
            DungeonStatisticsTimeRange.Today =>
                run.EnteredAt >= utcNow.AddDays(-1)
                && run.EnteredAt <= utcNow,
            DungeonStatisticsTimeRange.Last7Days =>
                run.EnteredAt > utcNow.AddDays(-7),
            DungeonStatisticsTimeRange.Last30Days =>
                run.EnteredAt > utcNow.AddDays(-30),
            DungeonStatisticsTimeRange.Last365Days =>
                run.EnteredAt > utcNow.AddDays(-365),
            DungeonStatisticsTimeRange.Unknown
                or DungeonStatisticsTimeRange.Total => true,
            _ => true
        };
    }

    private static bool MatchesMode(
        DungeonSessionRunSnapshot run,
        DungeonSessionMode mode)
    {
        return mode switch
        {
            DungeonSessionMode.Unknown => true,
            DungeonSessionMode.Solo
                or DungeonSessionMode.Standard
                or DungeonSessionMode.Avalon =>
                run.Mode == mode
                && (run.MapType
                    == DungeonSessionMapType.RandomDungeon
                    || run.MapType == DungeonSessionMapType.Unknown),
            DungeonSessionMode.Corrupted =>
                run.Mode == mode
                && (run.MapType
                    == DungeonSessionMapType.CorruptedDungeon
                    || run.MapType == DungeonSessionMapType.Unknown),
            DungeonSessionMode.HellGate =>
                run.Mode == mode
                && (run.MapType == DungeonSessionMapType.HellGate
                    || run.MapType == DungeonSessionMapType.Unknown),
            DungeonSessionMode.Expedition =>
                run.Mode == mode
                && (run.MapType == DungeonSessionMapType.Expedition
                    || run.MapType == DungeonSessionMapType.Unknown),
            DungeonSessionMode.Mists =>
                run.Mode == mode
                && (run.MapType == DungeonSessionMapType.Mists
                    || run.MapType == DungeonSessionMapType.Unknown),
            DungeonSessionMode.MistsDungeon =>
                run.Mode == mode
                && (run.MapType == DungeonSessionMapType.MistsDungeon
                    || run.MapType == DungeonSessionMapType.Unknown),
            DungeonSessionMode.AbyssalDepths =>
                run.Mode == mode
                && (run.MapType == DungeonSessionMapType.AbyssalDepths
                    || run.MapType == DungeonSessionMapType.Unknown),
            _ => false
        };
    }

    private static bool MatchesTier(
        DungeonSessionRunSnapshot run,
        IReadOnlySet<int> tiers)
    {
        if (tiers.Count == 0)
        {
            return true;
        }

        return run.Tier <= 0
            ? tiers.Contains(-1)
            : tiers.Contains(run.Tier);
    }

    private static bool MatchesLevel(
        DungeonSessionRunSnapshot run,
        IReadOnlySet<int> levels)
    {
        if (run.MapType != DungeonSessionMapType.RandomDungeon
            || levels.Count == 0)
        {
            return true;
        }

        return run.Level < 0
            ? levels.Contains(-1)
            : levels.Contains(run.Level);
    }
}

namespace StatisticsAnalysisTool.ApplicationCore.Dungeons;

public sealed record CurrentDungeonFilteredPeriods(
    IReadOnlyList<CurrentDungeonRunRecord> Current,
    IReadOnlyList<CurrentDungeonRunRecord> Previous);

public sealed record CurrentDungeonPeriodMetric(
    double CurrentValue,
    double PreviousValue,
    double ValuePerHour)
{
    public double Delta => CurrentValue - PreviousValue;
}

public sealed record CurrentDungeonEfficiencyEntry(
    string TierEnchantment,
    double AverageLootPerRun,
    double AverageFamePerRun,
    double AverageDurationInSeconds,
    double LootScore,
    double FameScore);

public sealed record CurrentDungeonAnalyticsSnapshot(
    CurrentDungeonPeriodMetric TotalRuns,
    CurrentDungeonPeriodMetric TotalFame,
    CurrentDungeonPeriodMetric TotalReSpec,
    CurrentDungeonPeriodMetric TotalMight,
    CurrentDungeonPeriodMetric TotalFavor,
    CurrentDungeonPeriodMetric TotalSilver,
    CurrentDungeonPeriodMetric TotalLootValue,
    CurrentDungeonPeriodMetric Deaths,
    CurrentDungeonPeriodMetric AverageRunTime,
    string MostProfitableTierEnchantment,
    double MostProfitableLootPerHour,
    string MostPlayedTierEnchantment,
    int MostPlayedTierRunCount,
    CurrentDungeonLootRecord? MostValuableLoot,
    string BestDungeonMap,
    double BestDungeonMapAverageLoot,
    bool HasFastestRun,
    int FastestRunTimeInSeconds,
    string FastestRunTierEnchantment,
    int FastestRunPartySize,
    double AverageChestsPerRun,
    IReadOnlyList<CurrentDungeonEfficiencyEntry> EfficiencyEntries);

public sealed record CurrentDungeonLootGroupProjection(
    long SourceObjectId,
    CurrentDungeonTreasureRarity Rarity,
    CurrentDungeonEventType EventType,
    bool IsBossChest,
    IReadOnlyList<CurrentDungeonLootRecord> Items,
    bool IsExpanded,
    bool IsOpened,
    bool IsOtherLoot);

public sealed record CurrentDungeonLootPresentation(
    IReadOnlyList<CurrentDungeonLootGroupProjection> ChestGroups,
    CurrentDungeonLootGroupProjection OtherLootGroup);

public static class CurrentDungeonProjection
{
    public static CurrentDungeonFilteredPeriods FilterPeriods(
        IEnumerable<CurrentDungeonRunRecord> runs,
        CurrentDungeonMode selectedMode,
        IReadOnlySet<CurrentDungeonTier> selectedTiers,
        IReadOnlySet<int> selectedLevels,
        TimeSpan rangeDuration,
        DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(runs);
        ArgumentNullException.ThrowIfNull(selectedTiers);
        ArgumentNullException.ThrowIfNull(selectedLevels);

        var currentEnd = NormalizeUtc(utcNow);
        var currentStart = currentEnd.Subtract(rangeDuration);
        var previousStart = currentStart.Subtract(rangeDuration);
        var appliesTierFilter =
            CurrentDungeonRules.SupportsTierFilter(selectedMode);
        var appliesEnchantmentFilter =
            CurrentDungeonRules.SupportsEnchantmentFilter(selectedMode);

        var current = new List<CurrentDungeonRunRecord>();
        var previous = new List<CurrentDungeonRunRecord>();

        foreach (var run in runs)
        {
            if (!MatchesMetadata(
                    run,
                    selectedMode,
                    selectedTiers,
                    selectedLevels,
                    appliesTierFilter,
                    appliesEnchantmentFilter))
            {
                continue;
            }

            var enteredAt = NormalizeUtc(run.EnterDungeonFirstTimeUtc);
            if (enteredAt >= currentStart && enteredAt <= currentEnd)
            {
                current.Add(run);
            }
            else if (enteredAt >= previousStart && enteredAt < currentStart)
            {
                previous.Add(run);
            }
        }

        current.Sort((left, right) =>
            right.EnterDungeonFirstTimeUtc.CompareTo(
                left.EnterDungeonFirstTimeUtc));
        return new CurrentDungeonFilteredPeriods(current, previous);
    }

    public static CurrentDungeonAnalyticsSnapshot ComputeAnalytics(
        IReadOnlyList<CurrentDungeonRunRecord> currentRuns,
        IReadOnlyList<CurrentDungeonRunRecord> previousRuns,
        bool isPlayerLootVisible,
        Func<string, string>? resolveMainMapName = null,
        Func<string, string>? translate = null)
    {
        ArgumentNullException.ThrowIfNull(currentRuns);
        ArgumentNullException.ThrowIfNull(previousRuns);

        var resolveMap = resolveMainMapName ?? (index => index ?? string.Empty);
        var localize = translate ?? (key => key);

        var current = CalculateTotals(currentRuns, isPlayerLootVisible);
        var previous = CalculateTotals(previousRuns, isPlayerLootVisible);

        var tierGroups = currentRuns
            .Where(x => x.Tier != CurrentDungeonTier.Unknown)
            .GroupBy(x => GetTierEnchantment(x, localize))
            .Select(group => new TierStatistics(
                group.Key,
                group.Count(),
                group.Sum(x => x.GetVisibleLootValue(isPlayerLootVisible)),
                group.Sum(x => x.EffectiveRunTimeInSeconds)))
            .ToList();

        var mostProfitable = tierGroups
            .Where(x => x.DurationInSeconds > 0)
            .OrderByDescending(x =>
                GetValuePerHour(x.LootValue, x.DurationInSeconds))
            .FirstOrDefault();

        var mostPlayed = tierGroups
            .OrderByDescending(x => x.RunCount)
            .ThenByDescending(x => x.LootValue)
            .FirstOrDefault();

        var mostValuableLoot = currentRuns
            .SelectMany(x => x.GetVisibleLoot(isPlayerLootVisible))
            .OrderByDescending(x => x.EstimatedMarketValueInternal)
            .FirstOrDefault();

        var bestMap = currentRuns
            .Select(run => new
            {
                Run = run,
                MapName = resolveMap(run.MainMapIndex)
            })
            .Where(x => !string.IsNullOrWhiteSpace(x.MapName))
            .GroupBy(x => x.MapName)
            .Select(group => new
            {
                Name = group.Key,
                AverageLoot = group.Average(x =>
                    x.Run.GetVisibleLootValue(isPlayerLootVisible))
            })
            .OrderByDescending(x => x.AverageLoot)
            .FirstOrDefault();

        var fastestRun = currentRuns
            .Where(x => x.EffectiveRunTimeInSeconds > 0)
            .OrderBy(x => x.EffectiveRunTimeInSeconds)
            .FirstOrDefault();

        var openedChests = currentRuns.Sum(run =>
            run.Events.Count(point =>
                point.Status == CurrentDungeonChestStatus.Open
                && point.Type is CurrentDungeonEventType.Chest
                    or CurrentDungeonEventType.BookChest));
        var averageChestsPerRun = currentRuns.Count == 0
            ? 0d
            : (double)openedChests / currentRuns.Count;

        var efficiencyEntries = CreateEfficiencyEntries(
            currentRuns,
            isPlayerLootVisible,
            localize);

        return new CurrentDungeonAnalyticsSnapshot(
            TotalRuns: new CurrentDungeonPeriodMetric(
                current.RunCount,
                previous.RunCount,
                0d),
            TotalFame: new CurrentDungeonPeriodMetric(
                current.Fame,
                previous.Fame,
                GetValuePerHour(current.Fame, current.DurationInSeconds)),
            TotalReSpec: new CurrentDungeonPeriodMetric(
                current.ReSpec,
                previous.ReSpec,
                GetValuePerHour(current.ReSpec, current.DurationInSeconds)),
            TotalMight: new CurrentDungeonPeriodMetric(
                current.Might,
                previous.Might,
                GetValuePerHour(current.Might, current.DurationInSeconds)),
            TotalFavor: new CurrentDungeonPeriodMetric(
                current.Favor,
                previous.Favor,
                GetValuePerHour(current.Favor, current.DurationInSeconds)),
            TotalSilver: new CurrentDungeonPeriodMetric(
                current.Silver,
                previous.Silver,
                GetValuePerHour(current.Silver, current.DurationInSeconds)),
            TotalLootValue: new CurrentDungeonPeriodMetric(
                current.LootValue,
                previous.LootValue,
                GetValuePerHour(current.LootValue, current.DurationInSeconds)),
            Deaths: new CurrentDungeonPeriodMetric(
                current.Deaths,
                previous.Deaths,
                0d),
            AverageRunTime: new CurrentDungeonPeriodMetric(
                current.AverageRunTimeInSeconds,
                previous.AverageRunTimeInSeconds,
                0d),
            MostProfitableTierEnchantment: mostProfitable?.Name ?? "—",
            MostProfitableLootPerHour: mostProfitable is null
                ? 0d
                : GetValuePerHour(
                    mostProfitable.LootValue,
                    mostProfitable.DurationInSeconds),
            MostPlayedTierEnchantment: mostPlayed?.Name ?? "—",
            MostPlayedTierRunCount: mostPlayed?.RunCount ?? 0,
            MostValuableLoot: mostValuableLoot,
            BestDungeonMap: bestMap?.Name ?? "—",
            BestDungeonMapAverageLoot: bestMap?.AverageLoot ?? 0d,
            HasFastestRun: fastestRun is not null,
            FastestRunTimeInSeconds: fastestRun?.EffectiveRunTimeInSeconds ?? 0,
            FastestRunTierEnchantment: fastestRun is null
                ? "—"
                : GetTierEnchantment(fastestRun, localize),
            FastestRunPartySize: fastestRun?.EffectivePartySize ?? 0,
            AverageChestsPerRun: averageChestsPerRun,
            EfficiencyEntries: efficiencyEntries);
    }

    public static CurrentDungeonLootPresentation BuildLootPresentation(
        CurrentDungeonRunRecord run,
        bool isPlayerLootVisible,
        IReadOnlySet<long>? expandedChestIds = null,
        bool isOtherLootExpanded = false)
    {
        ArgumentNullException.ThrowIfNull(run);
        var expanded = expandedChestIds ?? new HashSet<long>();
        var hideClosedChests = run.Mode == CurrentDungeonMode.AbyssalDepths;
        var requireOpenedChests = run.Mode == CurrentDungeonMode.StaticDungeon;

        var visibleLoot = run.GetVisibleLoot(isPlayerLootVisible).ToList();
        var lootedChestIds = visibleLoot
            .Where(x => x.SourceType == CurrentDungeonLootSourceType.Chest)
            .Select(x => x.SourceObjectId)
            .ToHashSet();

        var chestEvents = run.Events
            .Where(x => x.Type is CurrentDungeonEventType.Chest
                or CurrentDungeonEventType.BookChest)
            .Where(x => IsChestVisible(
                x,
                lootedChestIds,
                hideClosedChests,
                requireOpenedChests))
            .ToList();

        var chestGroups = chestEvents
            .Select(chest => CreateChestGroup(
                chest,
                visibleLoot
                    .Where(item =>
                        item.SourceType == CurrentDungeonLootSourceType.Chest
                        && item.SourceObjectId == chest.Id)
                    .ToList(),
                expanded))
            .ToList();

        var knownChestIds = chestEvents.Select(x => (long)x.Id).ToHashSet();
        if (!requireOpenedChests)
        {
            chestGroups.AddRange(visibleLoot
                .Where(item =>
                    item.SourceType == CurrentDungeonLootSourceType.Chest
                    && !knownChestIds.Contains(item.SourceObjectId))
                .GroupBy(item => item.SourceObjectId)
                .Select(group => CreateChestGroup(
                    null,
                    group.ToList(),
                    expanded)));
        }

        var otherLoot = visibleLoot
            .Where(item => item.SourceType != CurrentDungeonLootSourceType.Chest)
            .ToList();
        var otherGroup = new CurrentDungeonLootGroupProjection(
            SourceObjectId: 0,
            Rarity: CurrentDungeonTreasureRarity.Unknown,
            EventType: CurrentDungeonEventType.Unknown,
            IsBossChest: false,
            Items: otherLoot,
            IsExpanded: isOtherLootExpanded,
            IsOpened: true,
            IsOtherLoot: true);

        return new CurrentDungeonLootPresentation(chestGroups, otherGroup);
    }

    public static string GetTierEnchantment(
        CurrentDungeonRunRecord run,
        Func<string, string> translate)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(translate);

        if (run.Tier == CurrentDungeonTier.Unknown)
        {
            return GetModeName(run.Mode, translate);
        }

        var tier = $"T{(int)run.Tier}";
        return run.IsRandomDungeon && run.Level >= 0
            ? $"{tier}.{run.Level}"
            : tier;
    }

    private static bool MatchesMetadata(
        CurrentDungeonRunRecord run,
        CurrentDungeonMode selectedMode,
        IReadOnlySet<CurrentDungeonTier> selectedTiers,
        IReadOnlySet<int> selectedLevels,
        bool appliesTierFilter,
        bool appliesEnchantmentFilter)
    {
        if (selectedMode != CurrentDungeonMode.Unknown
            && run.Mode != selectedMode)
        {
            return false;
        }

        if (appliesTierFilter && !selectedTiers.Contains(run.Tier))
        {
            return false;
        }

        if (appliesEnchantmentFilter
            && run.IsRandomDungeon
            && !(run.Level < 0
                ? selectedLevels.Contains(-1)
                : selectedLevels.Contains(run.Level)))
        {
            return false;
        }

        return true;
    }

    private static PeriodTotals CalculateTotals(
        IReadOnlyList<CurrentDungeonRunRecord> runs,
        bool isPlayerLootVisible)
    {
        var duration = runs.Sum(x => (double)x.EffectiveRunTimeInSeconds);
        var fame = runs.Sum(x => x.Fame);
        var reSpec = runs.Sum(x => x.ReSpec);
        var silver = runs.Sum(x => x.Silver);
        var might = runs.Sum(GetMight);
        var favor = runs.Sum(GetFavor);
        var lootValue = runs.Sum(x =>
            x.GetVisibleLootValue(isPlayerLootVisible));
        var deaths = runs.Sum(x =>
            x.CombatEvents.Count(combatEvent =>
                combatEvent.Status
                == CurrentDungeonKillStatus.LocalPlayerDead));
        var averageRunTime = runs.Count == 0
            ? 0d
            : runs.Average(x => (double)x.EffectiveRunTimeInSeconds);

        return new PeriodTotals(
            runs.Count,
            duration,
            fame,
            reSpec,
            silver,
            might,
            favor,
            lootValue,
            deaths,
            averageRunTime);
    }

    private static IReadOnlyList<CurrentDungeonEfficiencyEntry>
        CreateEfficiencyEntries(
            IReadOnlyList<CurrentDungeonRunRecord> runs,
            bool isPlayerLootVisible,
            Func<string, string> translate)
    {
        var entries = runs
            .GroupBy(run => GetEfficiencyGroupName(run, translate))
            .Select(group => new
            {
                Name = group.Key,
                AverageLootPerRun = group.Average(x =>
                    x.GetVisibleLootValue(isPlayerLootVisible)),
                AverageFamePerRun = group.Average(x => x.Fame),
                AverageDurationInSeconds = group.Average(x =>
                    (double)x.EffectiveRunTimeInSeconds)
            })
            .OrderByDescending(x => x.AverageLootPerRun)
            .ThenByDescending(x => x.AverageFamePerRun)
            .Take(5)
            .ToList();

        var maximumLoot = entries
            .Select(x => x.AverageLootPerRun)
            .DefaultIfEmpty(0d)
            .Max();
        var maximumFame = entries
            .Select(x => x.AverageFamePerRun)
            .DefaultIfEmpty(0d)
            .Max();

        return entries
            .Select(x => new CurrentDungeonEfficiencyEntry(
                x.Name,
                x.AverageLootPerRun,
                x.AverageFamePerRun,
                x.AverageDurationInSeconds,
                GetScore(x.AverageLootPerRun, maximumLoot),
                GetScore(x.AverageFamePerRun, maximumFame)))
            .ToList();
    }

    private static string GetEfficiencyGroupName(
        CurrentDungeonRunRecord run,
        Func<string, string> translate)
    {
        if (run.Tier != CurrentDungeonTier.Unknown)
        {
            return GetTierEnchantment(run, translate);
        }

        return run.Mode switch
        {
            CurrentDungeonMode.Solo
                or CurrentDungeonMode.Standard
                or CurrentDungeonMode.Avalon
                or CurrentDungeonMode.Mists
                or CurrentDungeonMode.MistsDungeon
                or CurrentDungeonMode.StaticDungeon => "T?",
            _ => GetModeName(run.Mode, translate)
        };
    }

    private static bool IsChestVisible(
        CurrentDungeonEventRecord chest,
        IReadOnlySet<long> lootedChestIds,
        bool hideClosedChests,
        bool requireOpenedChests)
    {
        if (requireOpenedChests)
        {
            return chest.Status == CurrentDungeonChestStatus.Open;
        }

        return !hideClosedChests
               || chest.Status == CurrentDungeonChestStatus.Open
               || lootedChestIds.Contains(chest.Id);
    }

    private static CurrentDungeonLootGroupProjection CreateChestGroup(
        CurrentDungeonEventRecord? pointOfInterest,
        IReadOnlyList<CurrentDungeonLootRecord> loot,
        IReadOnlySet<long> expandedChestIds)
    {
        var sourceObjectId = pointOfInterest?.Id
                             ?? loot.FirstOrDefault()?.SourceObjectId
                             ?? 0L;
        var isOpened = pointOfInterest is null
                       || pointOfInterest.Status
                       == CurrentDungeonChestStatus.Open
                       || loot.Count > 0;
        return new CurrentDungeonLootGroupProjection(
            SourceObjectId: sourceObjectId,
            Rarity: isOpened
                ? pointOfInterest?.Rarity
                  ?? CurrentDungeonTreasureRarity.Unknown
                : CurrentDungeonTreasureRarity.Unknown,
            EventType: pointOfInterest?.Type ?? CurrentDungeonEventType.Chest,
            IsBossChest: pointOfInterest?.IsBossChest ?? false,
            Items: loot,
            IsExpanded: expandedChestIds.Contains(sourceObjectId),
            IsOpened: isOpened,
            IsOtherLoot: false);
    }

    private static double GetMight(CurrentDungeonRunRecord run)
    {
        return run.Mode is CurrentDungeonMode.Expedition
            or CurrentDungeonMode.StaticDungeon
            or CurrentDungeonMode.Unknown
            ? 0d
            : run.Might;
    }

    private static double GetFavor(CurrentDungeonRunRecord run)
    {
        return run.Mode is CurrentDungeonMode.Expedition
            or CurrentDungeonMode.StaticDungeon
            or CurrentDungeonMode.Unknown
            ? 0d
            : run.Favor;
    }

    private static double GetValuePerHour(double value, double durationInSeconds)
    {
        return durationInSeconds <= 0d
            ? 0d
            : value / durationInSeconds * 3600d;
    }

    private static double GetScore(double value, double maximum)
    {
        return maximum <= 0d ? 0d : value / maximum * 100d;
    }

    private static string GetModeName(
        CurrentDungeonMode mode,
        Func<string, string> translate)
    {
        var translationKey = mode switch
        {
            CurrentDungeonMode.Solo => "SOLO_DUNGEON",
            CurrentDungeonMode.Standard => "STANDARD_DUNGEON",
            CurrentDungeonMode.Avalon => "AVALONIAN_DUNGEON",
            CurrentDungeonMode.HellGate => "HELLGATE",
            CurrentDungeonMode.Corrupted => "CORRUPTED",
            CurrentDungeonMode.Expedition => "HCE_EXPEDITION",
            CurrentDungeonMode.Mists => "MISTS",
            CurrentDungeonMode.MistsDungeon => "MISTS_DUNGEON",
            CurrentDungeonMode.AbyssalDepths => "ABYSSALDEPTHS",
            CurrentDungeonMode.DragonArea => "DRAGONAREA",
            CurrentDungeonMode.StaticDungeon => "STATIC_DUNGEONS",
            _ => "UNKNOWN"
        };

        return translate(translationKey);
    }

    private static DateTime NormalizeUtc(DateTime value)
    {
        return value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
        };
    }

    private sealed record PeriodTotals(
        int RunCount,
        double DurationInSeconds,
        double Fame,
        double ReSpec,
        double Silver,
        double Might,
        double Favor,
        double LootValue,
        int Deaths,
        double AverageRunTimeInSeconds);

    private sealed record TierStatistics(
        string Name,
        int RunCount,
        double LootValue,
        double DurationInSeconds);
}

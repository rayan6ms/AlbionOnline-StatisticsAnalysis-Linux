using System.Globalization;

namespace StatisticsAnalysisTool.ApplicationCore.DamageMeter;

public static class CurrentDamageMeterYourStatsFactory
{
    private const int TopCount = 3;

    public static CurrentDamageMeterYourStatsSnapshotDto Clone(
        CurrentDamageMeterYourStatsSnapshotDto? snapshot)
    {
        snapshot ??= new CurrentDamageMeterYourStatsSnapshotDto();

        return new CurrentDamageMeterYourStatsSnapshotDto
        {
            HasData = snapshot.HasData,
            TotalDamage = snapshot.TotalDamage,
            TotalDps = snapshot.TotalDps,
            PeakDpsThreeSeconds = snapshot.PeakDpsThreeSeconds,
            PeakDpsFiveSeconds = snapshot.PeakDpsFiveSeconds,
            PeakDpsTenSeconds = snapshot.PeakDpsTenSeconds,
            BiggestHit = snapshot.BiggestHit,
            PveDamage = snapshot.PveDamage,
            PvpDamage = snapshot.PvpDamage,
            TotalHealing = snapshot.TotalHealing,
            EffectiveHealing = snapshot.EffectiveHealing,
            OverhealPercent = snapshot.OverhealPercent,
            TopHealingTargets = (snapshot.TopHealingTargets ?? [])
                .Select(x => new CurrentDamageMeterYourStatsTopEntryDto
                {
                    Rank = x.Rank,
                    Name = x.Name,
                    Value = x.Value
                })
                .ToList(),
            DamageTaken = snapshot.DamageTaken,
            Dtps = snapshot.Dtps,
            TopDamageTakenBySpell = (snapshot.TopDamageTakenBySpell ?? [])
                .Select(x => new CurrentDamageMeterYourStatsTopEntryDto
                {
                    Rank = x.Rank,
                    Name = x.Name,
                    Value = x.Value
                })
                .ToList(),
            CombatTime = snapshot.CombatTime,
            FightCount = snapshot.FightCount,
            AverageFightDuration = snapshot.AverageFightDuration
        };
    }

    public static CurrentDamageMeterYourStatsSnapshotDto FromLiveData(
        CurrentDamageMeterLivePlayer? localPlayer,
        IEnumerable<CurrentCombatFightRecord>? combatFights,
        Func<long, string?>? objectNameResolver = null,
        Func<int, int>? resolvePresentationSpellIndex = null,
        Func<int, string?>? resolveSpellDisplayName = null,
        string autoAttackLabel = "Auto Attack",
        string unknownLabel = "Unknown",
        CultureInfo? culture = null)
    {
        if (localPlayer?.ObjectId is not { } localObjectId)
        {
            return new CurrentDamageMeterYourStatsSnapshotDto();
        }

        var fmt = culture ?? CultureInfo.CurrentCulture;
        var events = (combatFights ?? [])
            .Where(x => IsLocalFight(x, localObjectId))
            .ToList();

        var damageContributions = events
            .SelectMany(x => x.Contributions.Select(c => new ContributionWithFight(x, c)))
            .Where(x => x.Contribution.ValueType == CurrentCombatEventValueType.Damage
                        && x.Contribution.SourceObjectId == localObjectId)
            .ToList();

        var healContributions = events
            .SelectMany(x => x.Contributions)
            .Where(x => x.ValueType == CurrentCombatEventValueType.Heal
                        && x.SourceObjectId == localObjectId)
            .ToList();

        var takenDamageContributions = events
            .SelectMany(x => x.Contributions)
            .Where(x => x.ValueType == CurrentCombatEventValueType.TakenDamage
                        && x.TargetObjectId == localObjectId
                        && x.SourceObjectId != localObjectId)
            .ToList();

        var combatTime = localPlayer.CombatTime;
        var totalHealing = localPlayer.Heal + localPlayer.Overhealed;
        var fightDurations = events
            .Select(CurrentDamageStatsSnapshotFactory.GetFightDuration)
            .Where(x => x > TimeSpan.Zero)
            .ToList();

        return new CurrentDamageMeterYourStatsSnapshotDto
        {
            HasData = true,
            TotalDamage = FormatShortNumber(localPlayer.Damage, fmt),
            TotalDps = FormatShortNumber(localPlayer.Dps, fmt),
            PeakDpsThreeSeconds = FormatPerSecond(
                GetPeakDamage(
                    damageContributions.Select(x => x.Contribution),
                    TimeSpan.FromSeconds(3)),
                TimeSpan.FromSeconds(3),
                fmt),
            PeakDpsFiveSeconds = FormatPerSecond(
                GetPeakDamage(
                    damageContributions.Select(x => x.Contribution),
                    TimeSpan.FromSeconds(5)),
                TimeSpan.FromSeconds(5),
                fmt),
            PeakDpsTenSeconds = FormatPerSecond(
                GetPeakDamage(
                    damageContributions.Select(x => x.Contribution),
                    TimeSpan.FromSeconds(10)),
                TimeSpan.FromSeconds(10),
                fmt),
            BiggestHit = FormatShortNumber(
                damageContributions
                    .Select(x => x.Contribution.Value)
                    .DefaultIfEmpty(0)
                    .Max(),
                fmt),
            PveDamage = FormatShortNumber(
                damageContributions
                    .Where(x => !IsPvpDamage(x))
                    .Sum(x => x.Contribution.Value),
                fmt),
            PvpDamage = FormatShortNumber(
                damageContributions
                    .Where(IsPvpDamage)
                    .Sum(x => x.Contribution.Value),
                fmt),
            TotalHealing = FormatShortNumber(totalHealing, fmt),
            EffectiveHealing = FormatShortNumber(localPlayer.Heal, fmt),
            OverhealPercent = FormatPercent(localPlayer.Overhealed, totalHealing, fmt),
            TopHealingTargets = CreateTopEntries(
                healContributions
                    .GroupBy(x => x.TargetObjectId)
                    .Select(g => new NamedValue(
                        objectNameResolver?.Invoke(g.Key),
                        g.Sum(y => y.Value)))
                    .ToList(),
                unknownLabel),
            DamageTaken = FormatShortNumber(localPlayer.TakenDamage, fmt),
            Dtps = FormatPerSecond(localPlayer.TakenDamage, combatTime, fmt),
            TopDamageTakenBySpell = CreateTopEntries(
                takenDamageContributions
                    .GroupBy(x => resolvePresentationSpellIndex?.Invoke(x.CausingSpellIndex)
                                  ?? x.CausingSpellIndex)
                    .Select(g => new NamedValue(
                        ResolveSpellLabel(
                            g.Key,
                            resolveSpellDisplayName,
                            autoAttackLabel,
                            fmt),
                        g.Sum(y => y.Value)))
                    .ToList(),
                unknownLabel),
            CombatTime = FormatDuration(combatTime, fmt),
            FightCount = events.Count.ToString("N0", fmt),
            AverageFightDuration = FormatDuration(GetAverageDuration(fightDurations), fmt)
        };
    }

    public static CurrentDamageMeterYourStatsSnapshotDto FromSnapshotFragments(
        IEnumerable<CurrentDamageMeterSnapshotFragmentDto>? fragments,
        Guid? localPlayerGuid,
        string? localPlayerName,
        CultureInfo? culture = null)
    {
        var localPlayer = (fragments ?? [])
            .FirstOrDefault(x => IsLocalPlayer(
                x.CauserGuid,
                x.Name,
                localPlayerGuid,
                localPlayerName));

        if (localPlayer is null)
        {
            return new CurrentDamageMeterYourStatsSnapshotDto();
        }

        var fmt = culture ?? CultureInfo.CurrentCulture;
        var damageSpells = (localPlayer.Spells ?? [])
            .Where(x => x.HealthChangeType == CurrentDamageStatsSnapshotFactory.HealthChangeTypeDamage)
            .ToList();
        var totalSpellDamage = damageSpells.Sum(x => x.DamageHealValue);
        var biggestHit = damageSpells
            .Select(x => x.DamageHealValue)
            .DefaultIfEmpty(0)
            .Max();

        return new CurrentDamageMeterYourStatsSnapshotDto
        {
            HasData = true,
            TotalDamage = !string.IsNullOrWhiteSpace(localPlayer.DamageShortString)
                ? localPlayer.DamageShortString
                : FormatShortNumber(localPlayer.Damage, fmt),
            TotalDps = !string.IsNullOrWhiteSpace(localPlayer.DpsString)
                ? localPlayer.DpsString
                : FormatShortNumber(localPlayer.Dps, fmt),
            BiggestHit = FormatShortNumber(biggestHit, fmt),
            PveDamage = FormatShortNumber(totalSpellDamage, fmt),
            PvpDamage = FormatShortNumber(0L, fmt),
            TotalHealing = FormatShortNumber(localPlayer.Heal, fmt),
            EffectiveHealing = !string.IsNullOrWhiteSpace(localPlayer.HealShortString)
                ? localPlayer.HealShortString
                : FormatShortNumber(localPlayer.Heal, fmt),
            OverhealPercent = FormatPercentFromDouble(
                localPlayer.OverhealedPercentageOfTotalHealing,
                fmt),
            DamageTaken = FormatShortNumber(localPlayer.TakenDamage, fmt),
            Dtps = FormatPerSecond(localPlayer.TakenDamage, localPlayer.CombatTime, fmt),
            CombatTime = FormatDuration(localPlayer.CombatTime, fmt)
        };
    }

    public static long GetPeakDamage(
        IEnumerable<CurrentCombatEventContribution>? contributions,
        TimeSpan window)
    {
        var events = (contributions ?? [])
            .Where(x => x.Value > 0)
            .OrderBy(x => x.TimestampUtc)
            .ToList();

        long highest = 0;
        long current = 0;
        var startIndex = 0;

        for (var endIndex = 0; endIndex < events.Count; endIndex++)
        {
            current += events[endIndex].Value;
            while (events[endIndex].TimestampUtc - events[startIndex].TimestampUtc > window)
            {
                current -= events[startIndex].Value;
                startIndex++;
            }

            highest = Math.Max(highest, current);
        }

        return highest;
    }

    public static string FormatShortNumber(long value, CultureInfo? culture = null)
    {
        return FormatShortDecimal(value, culture ?? CultureInfo.CurrentCulture);
    }

    public static string FormatShortNumber(double value, CultureInfo? culture = null)
    {
        if (double.IsNaN(value))
        {
            return "0";
        }

        if (double.IsInfinity(value))
        {
            return double.MaxValue.ToString(CultureInfo.InvariantCulture);
        }

        return FormatShortDecimal((decimal)value, culture ?? CultureInfo.CurrentCulture);
    }

    public static string FormatShortDecimal(decimal num, CultureInfo culture)
    {
        if (num < -10_000_000m)
        {
            num /= 10_000m;
            return (num / 100m).ToString("#.##'M'", culture);
        }

        if (num < -1_000_000m)
        {
            num /= 100m;
            return (num / 10m).ToString("#.##'K'", culture);
        }

        if (num < -10_000m)
        {
            num /= 10m;
            return (num / 100m).ToString("#.##'K'", culture);
        }

        if (num < 1_000m)
        {
            return num.ToString("N0", culture);
        }

        if (num < 10_000m)
        {
            num /= 10m;
            return (num / 100m).ToString("#.##'K'", culture);
        }

        if (num < 1_000_000m)
        {
            num /= 100m;
            return (num / 10m).ToString("#.##'K'", culture);
        }

        if (num < 10_000_000m)
        {
            num /= 10_000m;
            return (num / 100m).ToString("#.##'M'", culture);
        }

        num /= 100_000m;
        return (num / 10m).ToString("#.##'M'", culture);
    }

    private static IReadOnlyList<CurrentDamageMeterYourStatsTopEntryDto> CreateTopEntries(
        IReadOnlyCollection<NamedValue> values,
        string unknownLabel)
    {
        var rank = 1;
        return values
            .Where(x => x.Value > 0)
            .OrderByDescending(x => x.Value)
            .ThenBy(x => x.Name, StringComparer.CurrentCulture)
            .Take(TopCount)
            .Select(x => new CurrentDamageMeterYourStatsTopEntryDto
            {
                Rank = rank++,
                Name = string.IsNullOrWhiteSpace(x.Name) ? unknownLabel : x.Name,
                Value = x.Value
            })
            .ToList();
    }

    private static bool IsLocalFight(CurrentCombatFightRecord fight, long localObjectId)
    {
        return fight.PlayerObjectIds.Contains(localObjectId)
               || fight.Contributions.Any(x =>
                   x.SourceObjectId == localObjectId
                   || x.TargetObjectId == localObjectId);
    }

    private static bool IsPvpDamage(ContributionWithFight item)
    {
        return item.Fight.PlayerObjectIds.Contains(item.Contribution.TargetObjectId)
               && item.Contribution.TargetObjectId != item.Contribution.SourceObjectId;
    }

    private static bool IsLocalPlayer(
        Guid causerGuid,
        string? playerName,
        Guid? localPlayerGuid,
        string? localPlayerName)
    {
        if (localPlayerGuid.HasValue && causerGuid == localPlayerGuid.Value)
        {
            return true;
        }

        return !string.IsNullOrWhiteSpace(localPlayerName)
               && string.Equals(playerName, localPlayerName, StringComparison.OrdinalIgnoreCase);
    }

    private static string ResolveSpellLabel(
        int spellIndex,
        Func<int, string?>? resolveSpellDisplayName,
        string autoAttackLabel,
        CultureInfo culture)
    {
        if (spellIndex <= 0)
        {
            return autoAttackLabel;
        }

        var localized = resolveSpellDisplayName?.Invoke(spellIndex);
        return !string.IsNullOrWhiteSpace(localized)
            ? localized
            : string.Format(culture, "Spell {0}", spellIndex);
    }

    private static string FormatPerSecond(long value, TimeSpan timeSpan, CultureInfo culture)
    {
        return timeSpan.TotalSeconds > 0
            ? FormatShortNumber(value / timeSpan.TotalSeconds, culture)
            : FormatShortNumber(0d, culture);
    }

    private static string FormatPercent(long value, long total, CultureInfo culture)
    {
        return total > 0
            ? FormatPercentFromDouble(value / (double)total * 100d, culture)
            : FormatPercentFromDouble(0d, culture);
    }

    private static string FormatPercentFromDouble(double value, CultureInfo culture)
    {
        return $"{value.ToString("N2", culture)}%";
    }

    private static string FormatDuration(TimeSpan duration, CultureInfo culture)
    {
        return duration.TotalHours >= 1
            ? duration.ToString(@"h\:mm\:ss", culture)
            : duration.ToString(@"m\:ss", culture);
    }

    private static TimeSpan GetAverageDuration(IReadOnlyCollection<TimeSpan> durations)
    {
        if (durations.Count <= 0)
        {
            return TimeSpan.Zero;
        }

        return TimeSpan.FromTicks((long)durations.Average(x => x.Ticks));
    }

    private readonly record struct ContributionWithFight(
        CurrentCombatFightRecord Fight,
        CurrentCombatEventContribution Contribution);

    private readonly record struct NamedValue(string? Name, long Value);
}

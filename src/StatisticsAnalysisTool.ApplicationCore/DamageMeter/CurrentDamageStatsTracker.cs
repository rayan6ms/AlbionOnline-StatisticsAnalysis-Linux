namespace StatisticsAnalysisTool.ApplicationCore.DamageMeter;

public readonly record struct CurrentDamageStatsEvent(
    DateTime TimestampUtc,
    long Value);

public sealed class CurrentRollingDamageWindow
{
    private readonly TimeSpan _duration;
    private readonly Queue<CurrentDamageStatsEvent> _events = [];
    private long _currentDamage;

    public CurrentRollingDamageWindow(TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(duration));
        }

        _duration = duration;
    }

    public long HighestDamage { get; private set; }

    public void AddDamage(CurrentDamageStatsEvent damageEvent)
    {
        _events.Enqueue(damageEvent);
        _currentDamage += damageEvent.Value;

        while (_events.TryPeek(out var oldest)
               && damageEvent.TimestampUtc - oldest.TimestampUtc > _duration)
        {
            _events.Dequeue();
            _currentDamage -= oldest.Value;
        }

        HighestDamage = Math.Max(HighestDamage, _currentDamage);
    }
}

public sealed record CurrentDamageMeterLiveSpell(
    int SpellIndex,
    int ItemIndex,
    string UniqueName,
    string Target,
    string Category,
    long DamageHealValue,
    int Ticks,
    int HealthChangeType);

public sealed record CurrentDamageMeterLivePlayer(
    Guid UserGuid,
    long? ObjectId,
    string Name,
    TimeSpan CombatTime,
    long Damage,
    double Dps,
    long Heal,
    double Hps,
    long Overhealed,
    long TakenDamage,
    int LastContributionWeaponItemIndex,
    IReadOnlyList<CurrentDamageMeterLiveSpell> Spells);

public enum CurrentCombatEventValueType
{
    Damage = 0,
    Heal = 1,
    TakenDamage = 2
}

public sealed record CurrentCombatEventContribution(
    DateTime TimestampUtc,
    CurrentCombatEventValueType ValueType,
    long SourceObjectId,
    long TargetObjectId,
    long Value,
    int CausingSpellIndex);

public sealed record CurrentCombatFightRecord(
    DateTime StartTimeUtc,
    DateTime? EndTimeUtc,
    DateTime LastEventTimeUtc,
    IReadOnlySet<long> PlayerObjectIds,
    IReadOnlyList<CurrentCombatEventContribution> Contributions);

public sealed class CurrentDamageStatsTracker
{
    private sealed class TrackedPlayer
    {
        public Guid PlayerGuid { get; init; }
        public string PlayerName { get; set; } = string.Empty;
        public long BiggestHit { get; set; }
        public long BiggestHeal { get; set; }
        public long TotalDamage { get; set; }
        public long EffectiveHealing { get; set; }
        public long Overheal { get; set; }
        public CurrentRollingDamageWindow BurstDamageFiveSeconds { get; } = new(TimeSpan.FromSeconds(5));
        public CurrentRollingDamageWindow BurstDamageTenSeconds { get; } = new(TimeSpan.FromSeconds(10));
        public Dictionary<CurrentDamageType, long> DamageByType { get; } = [];
        public Dictionary<int, long> DamageBySpellIndex { get; } = [];
        public HashSet<long> LastHitTargetObjectIds { get; } = [];
        public HashSet<long> MobLastHitTargetObjectIds { get; } = [];
        public HashSet<long> AttackedTargetObjectIds { get; } = [];
    }

    private readonly object _syncLock = new();
    private readonly Dictionary<Guid, TrackedPlayer> _players = [];

    public void RecordDamage(
        Guid playerGuid,
        string? playerName,
        long targetObjectId,
        long value,
        double newHealthValue,
        bool isMobTarget,
        int causingSpellIndex,
        CurrentDamageType damageType,
        DateTime? timestampUtc = null)
    {
        if (value <= 0)
        {
            return;
        }

        var eventTime = timestampUtc ?? DateTime.UtcNow;
        lock (_syncLock)
        {
            var player = GetOrAddPlayer(playerGuid, playerName);
            var damageEvent = new CurrentDamageStatsEvent(eventTime, value);
            player.BiggestHit = Math.Max(player.BiggestHit, value);
            player.TotalDamage += value;
            player.BurstDamageFiveSeconds.AddDamage(damageEvent);
            player.BurstDamageTenSeconds.AddDamage(damageEvent);
            if (damageType != CurrentDamageType.Unknown)
            {
                player.DamageByType[damageType] =
                    player.DamageByType.GetValueOrDefault(damageType) + value;
            }

            var spellIndex = Math.Max(0, causingSpellIndex);
            player.DamageBySpellIndex[spellIndex] =
                player.DamageBySpellIndex.GetValueOrDefault(spellIndex) + value;

            if (targetObjectId > 0)
            {
                player.AttackedTargetObjectIds.Add(targetObjectId);
            }

            if (targetObjectId > 0 && newHealthValue <= 0)
            {
                player.LastHitTargetObjectIds.Add(targetObjectId);
                if (isMobTarget)
                {
                    player.MobLastHitTargetObjectIds.Add(targetObjectId);
                }
            }
        }
    }

    public void RecordHeal(
        Guid playerGuid,
        string? playerName,
        long value)
    {
        if (value <= 0)
        {
            return;
        }

        lock (_syncLock)
        {
            var player = GetOrAddPlayer(playerGuid, playerName);
            player.BiggestHeal = Math.Max(player.BiggestHeal, value);
            player.EffectiveHealing += value;
        }
    }

    public void RecordOverheal(
        Guid playerGuid,
        string? playerName,
        long value)
    {
        if (value <= 0)
        {
            return;
        }

        lock (_syncLock)
        {
            var player = GetOrAddPlayer(playerGuid, playerName);
            player.Overheal += value;
        }
    }

    public CurrentDamageStatsSnapshotDto CreateSnapshot(
        IEnumerable<Guid>? activePlayerGuids = null,
        IEnumerable<Guid>? healingPlayerGuids = null,
        Func<int, int>? resolvePresentationSpellIndex = null,
        Func<int, string?>? resolveSpellUniqueName = null)
    {
        lock (_syncLock)
        {
            var trackedPlayers = _players.Values.ToList();
            if (trackedPlayers.Count == 0)
            {
                return new CurrentDamageStatsSnapshotDto();
            }

            var activePlayers = ResolveTrackedPlayerGuids(activePlayerGuids, trackedPlayers);
            var healingPlayers = ResolveHealingPlayerGuids(healingPlayerGuids, trackedPlayers);
            var players = trackedPlayers
                .Where(x => activePlayers.Contains(x.PlayerGuid))
                .ToList();

            return new CurrentDamageStatsSnapshotDto
            {
                TopSingleHits = CreateTopEntries(players, x => x.BiggestHit),
                TopSingleHeals = CreateTopEntries(
                    players.Where(x => healingPlayers.Contains(x.PlayerGuid)),
                    x => x.BiggestHeal),
                TopTotalDamage = CreateTopEntries(players, x => x.TotalDamage),
                TopEffectiveHealing = CreateTopEntries(players, x => x.EffectiveHealing),
                TopLastHits = CreateTopEntries(players, x => x.LastHitTargetObjectIds.Count),
                TopMobKillContribution = CreateTopEntries(
                    players,
                    x => x.MobLastHitTargetObjectIds.Count,
                    calculateSharePercentage: true),
                TopOverheals = CreateTopEntries(players, x => x.Overheal),
                TopBurstDamageFiveSeconds = CreateTopEntries(
                    players,
                    x => x.BurstDamageFiveSeconds.HighestDamage),
                TopBurstDamageTenSeconds = CreateTopEntries(
                    players,
                    x => x.BurstDamageTenSeconds.HighestDamage),
                TopAttackedTargets = CreateTopEntries(
                    players,
                    x => x.AttackedTargetObjectIds.Count),
                DamageTypeTotals = CurrentDamageStatsRanking.RankDamageTypes(
                    players
                        .SelectMany(p => p.DamageByType)
                        .GroupBy(kvp => kvp.Key)
                        .Select(group => new CurrentDamageTypeStatsEntryDto
                        {
                            DamageType = group.Key,
                            Value = group.Sum(x => x.Value)
                        })),
                TopDamageSpells = CurrentDamageStatsRanking.RankDamageSpells(
                    players
                        .SelectMany(p => p.DamageBySpellIndex)
                        .Select(kvp => new CurrentDamageSpellStatsEntryDto
                        {
                            SpellIndex = kvp.Key,
                            Value = kvp.Value
                        }),
                    resolvePresentationSpellIndex,
                    resolveSpellUniqueName)
            };
        }
    }

    public void Clear()
    {
        lock (_syncLock)
        {
            _players.Clear();
        }
    }

    private TrackedPlayer GetOrAddPlayer(Guid playerGuid, string? playerName)
    {
        var normalizedName = playerName ?? string.Empty;
        if (_players.TryGetValue(playerGuid, out var player))
        {
            player.PlayerName = normalizedName;
            return player;
        }

        player = new TrackedPlayer
        {
            PlayerGuid = playerGuid,
            PlayerName = normalizedName
        };
        _players.Add(playerGuid, player);
        return player;
    }

    private static IReadOnlySet<Guid> ResolveTrackedPlayerGuids(
        IEnumerable<Guid>? activePlayerGuids,
        IReadOnlyCollection<TrackedPlayer> trackedPlayers)
    {
        var trackedGuids = trackedPlayers.Select(p => p.PlayerGuid).ToHashSet();
        var matching = (activePlayerGuids ?? [])
            .Where(trackedGuids.Contains)
            .ToHashSet();
        return matching.Count > 0 ? matching : trackedGuids;
    }

    private static IReadOnlySet<Guid> ResolveHealingPlayerGuids(
        IEnumerable<Guid>? healingPlayerGuids,
        IReadOnlyCollection<TrackedPlayer> trackedPlayers)
    {
        var trackedHealing = trackedPlayers
            .Where(p => p.EffectiveHealing > 0 || p.BiggestHeal > 0)
            .Select(p => p.PlayerGuid)
            .ToHashSet();
        var matching = (healingPlayerGuids ?? [])
            .Where(trackedHealing.Contains)
            .ToHashSet();
        return matching.Count > 0 ? matching : trackedHealing;
    }

    private static IReadOnlyList<CurrentDamageStatsEntryDto> CreateTopEntries(
        IEnumerable<TrackedPlayer> players,
        Func<TrackedPlayer, long> valueSelector,
        bool calculateSharePercentage = false)
    {
        return CurrentDamageStatsRanking.RankEntries(
            players.Select(x => new CurrentDamageStatsEntryDto
            {
                PlayerName = x.PlayerName,
                Value = valueSelector(x)
            }),
            calculateSharePercentage);
    }
}

public static class CurrentDamageStatsRanking
{
    private const int TopEntryCount = 5;
    private const int TopSpellCount = 10;

    private static readonly CurrentDamageType[] TrackedDamageTypes =
    [
        CurrentDamageType.Physical,
        CurrentDamageType.Magic,
        CurrentDamageType.True
    ];

    public static IReadOnlyList<CurrentDamageStatsEntryDto> RankEntries(
        IEnumerable<CurrentDamageStatsEntryDto>? entries,
        bool calculateSharePercentage = false)
    {
        var ordered = (entries ?? [])
            .Where(x => x.Value > 0)
            .OrderByDescending(x => x.Value)
            .ThenBy(x => x.PlayerName, StringComparer.CurrentCulture)
            .ToList();

        if (ordered.Count == 0)
        {
            return [];
        }

        var maximum = ordered[0].Value;
        var total = ordered.Sum(x => (double)x.Value);

        return ordered
            .Take(TopEntryCount)
            .Select((entry, index) => new CurrentDamageStatsEntryDto
            {
                Rank = index + 1,
                PlayerName = entry.PlayerName,
                Value = entry.Value,
                BarPercentage = maximum > 0
                    ? Math.Min(100, (double)entry.Value / maximum * 100)
                    : 0,
                SharePercentage = calculateSharePercentage && total > 0
                    ? Math.Min(100, entry.Value / total * 100)
                    : 0,
                Detail = entry.Detail
            })
            .ToList();
    }

    public static IReadOnlyList<CurrentDamageTypeStatsEntryDto> RankDamageTypes(
        IEnumerable<CurrentDamageTypeStatsEntryDto>? entries)
    {
        var valuesByType = (entries ?? [])
            .Where(x => TrackedDamageTypes.Contains(x.DamageType))
            .GroupBy(x => x.DamageType)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Value));

        var ordered = TrackedDamageTypes
            .Select(damageType => new CurrentDamageTypeStatsEntryDto
            {
                DamageType = damageType,
                Value = valuesByType.GetValueOrDefault(damageType)
            })
            .OrderByDescending(x => x.Value)
            .ThenBy(x => x.DamageType)
            .ToList();

        var maximum = ordered[0].Value;
        var total = ordered.Sum(x => x.Value);

        return ordered
            .Select((entry, index) => new CurrentDamageTypeStatsEntryDto
            {
                Rank = index + 1,
                DamageType = entry.DamageType,
                Value = entry.Value,
                BarPercentage = maximum > 0
                    ? Math.Min(100, (double)entry.Value / maximum * 100)
                    : 0,
                SharePercentage = total > 0
                    ? Math.Min(100, (double)entry.Value / total * 100)
                    : 0
            })
            .ToList();
    }

    public static IReadOnlyList<CurrentDamageSpellStatsEntryDto> RankDamageSpells(
        IEnumerable<CurrentDamageSpellStatsEntryDto>? entries,
        Func<int, int>? resolvePresentationSpellIndex = null,
        Func<int, string?>? resolveSpellUniqueName = null)
    {
        var ordered = (entries ?? [])
            .Select(entry => new
            {
                Entry = entry,
                SpellIndex = resolvePresentationSpellIndex?.Invoke(entry.SpellIndex)
                             ?? entry.SpellIndex
            })
            .Where(x => x.Entry.Value > 0)
            .GroupBy(x => x.SpellIndex)
            .Select(group => new CurrentDamageSpellStatsEntryDto
            {
                SpellIndex = group.Key,
                UniqueName = ResolveSpellUniqueName(
                    group.Key,
                    group.Select(x => x.Entry),
                    resolveSpellUniqueName),
                Value = group.Sum(x => x.Entry.Value)
            })
            .OrderByDescending(x => x.Value)
            .ThenBy(x => x.SpellIndex)
            .ToList();

        if (ordered.Count == 0)
        {
            return [];
        }

        var maximum = ordered[0].Value;
        var total = ordered.Sum(x => x.Value);

        return ordered
            .Take(TopSpellCount)
            .Select((entry, index) => new CurrentDamageSpellStatsEntryDto
            {
                Rank = index + 1,
                SpellIndex = entry.SpellIndex,
                UniqueName = entry.UniqueName,
                Value = entry.Value,
                BarPercentage = Math.Min(100, (double)entry.Value / maximum * 100),
                SharePercentage = Math.Min(100, (double)entry.Value / total * 100)
            })
            .ToList();
    }

    private static string ResolveSpellUniqueName(
        int spellIndex,
        IEnumerable<CurrentDamageSpellStatsEntryDto> entries,
        Func<int, string?>? resolveSpellUniqueName)
    {
        var resolved = spellIndex <= 0
            ? "AUTO_ATTACK"
            : resolveSpellUniqueName?.Invoke(spellIndex);
        if (!string.IsNullOrWhiteSpace(resolved))
        {
            return resolved;
        }

        return entries
            .Select(x => x.UniqueName)
            .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))
            ?? string.Empty;
    }
}

public static class CurrentDamageStatsSnapshotFactory
{
    public const int HealthChangeTypeDamage = 0;
    public const int HealthChangeTypeHeal = 1;

    public static CurrentDamageStatsSnapshotDto Clone(
        CurrentDamageStatsSnapshotDto? snapshot,
        Func<int, int>? resolvePresentationSpellIndex = null,
        Func<int, string?>? resolveSpellUniqueName = null)
    {
        snapshot ??= new CurrentDamageStatsSnapshotDto();

        return new CurrentDamageStatsSnapshotDto
        {
            TopSingleHits = NormalizeEntries(snapshot.TopSingleHits),
            TopSingleHeals = NormalizeEntries(snapshot.TopSingleHeals),
            TopTotalDamage = NormalizeEntries(snapshot.TopTotalDamage),
            TopEffectiveHealing = NormalizeEntries(snapshot.TopEffectiveHealing),
            TopLastHits = NormalizeEntries(snapshot.TopLastHits),
            TopMobKillContribution = NormalizeEntries(
                snapshot.TopMobKillContribution,
                calculateSharePercentage: true),
            TopOverheals = NormalizeEntries(snapshot.TopOverheals),
            TopTakenDamage = NormalizeEntries(snapshot.TopTakenDamage),
            TopBurstDamageFiveSeconds = NormalizeEntries(snapshot.TopBurstDamageFiveSeconds),
            TopBurstDamageTenSeconds = NormalizeEntries(snapshot.TopBurstDamageTenSeconds),
            TopAttackedTargets = NormalizeEntries(snapshot.TopAttackedTargets),
            DamageTypeTotals = NormalizeDamageTypes(snapshot.DamageTypeTotals),
            TopDamageSpells = NormalizeDamageSpells(
                snapshot.TopDamageSpells,
                resolvePresentationSpellIndex,
                resolveSpellUniqueName),
            TrackedFightCount = snapshot.TrackedFightCount,
            TrackedFightDuration = snapshot.TrackedFightDuration
        };
    }

    public static CurrentDamageStatsSnapshotDto WithSnapshotFragmentFallback(
        CurrentDamageStatsSnapshotDto? snapshot,
        IEnumerable<CurrentDamageMeterSnapshotFragmentDto>? fragments,
        Func<int, CurrentDamageType>? resolveDamageTypeFromSpell = null,
        Func<int, int>? resolvePresentationSpellIndex = null,
        Func<int, string?>? resolveSpellUniqueName = null)
    {
        var fallback = FromSnapshotFragments(
            fragments,
            resolveDamageTypeFromSpell,
            resolvePresentationSpellIndex,
            resolveSpellUniqueName);
        snapshot ??= new CurrentDamageStatsSnapshotDto();

        return new CurrentDamageStatsSnapshotDto
        {
            TopSingleHits = SelectEntries(snapshot.TopSingleHits, fallback.TopSingleHits),
            TopSingleHeals = SelectEntries(snapshot.TopSingleHeals, fallback.TopSingleHeals),
            TopTotalDamage = SelectEntries(snapshot.TopTotalDamage, fallback.TopTotalDamage),
            TopEffectiveHealing = SelectEntries(
                snapshot.TopEffectiveHealing,
                fallback.TopEffectiveHealing),
            TopLastHits = NormalizeEntries(snapshot.TopLastHits),
            TopMobKillContribution = NormalizeEntries(
                snapshot.TopMobKillContribution,
                calculateSharePercentage: true),
            TopOverheals = NormalizeEntries(snapshot.TopOverheals),
            TopTakenDamage = SelectEntries(snapshot.TopTakenDamage, fallback.TopTakenDamage),
            TopBurstDamageFiveSeconds = NormalizeEntries(snapshot.TopBurstDamageFiveSeconds),
            TopBurstDamageTenSeconds = NormalizeEntries(snapshot.TopBurstDamageTenSeconds),
            TopAttackedTargets = NormalizeEntries(snapshot.TopAttackedTargets),
            DamageTypeTotals = SelectDamageTypes(
                snapshot.DamageTypeTotals,
                fallback.DamageTypeTotals),
            TopDamageSpells = SelectDamageSpells(
                snapshot.TopDamageSpells,
                fallback.TopDamageSpells,
                resolvePresentationSpellIndex,
                resolveSpellUniqueName),
            TrackedFightCount = snapshot.TrackedFightCount,
            TrackedFightDuration = snapshot.TrackedFightDuration
        };
    }

    public static CurrentDamageStatsSnapshotDto FromLiveData(
        CurrentDamageStatsSnapshotDto? trackerSnapshot,
        IEnumerable<CurrentDamageMeterLivePlayer>? players,
        IEnumerable<CurrentCombatFightRecord>? combatFights,
        Func<int, int>? resolvePresentationSpellIndex = null,
        Func<int, string?>? resolveSpellUniqueName = null)
    {
        trackerSnapshot ??= new CurrentDamageStatsSnapshotDto();
        var activePlayers = (players ?? []).Where(p => p is not null).ToList();
        var trackedFights = (combatFights ?? [])
            .Where(x => x.Contributions.Count > 0)
            .ToList();

        return new CurrentDamageStatsSnapshotDto
        {
            TopSingleHits = trackerSnapshot.TopSingleHits,
            TopSingleHeals = trackerSnapshot.TopSingleHeals,
            TopTotalDamage = trackerSnapshot.TopTotalDamage,
            TopEffectiveHealing = trackerSnapshot.TopEffectiveHealing,
            TopLastHits = trackerSnapshot.TopLastHits,
            TopMobKillContribution = trackerSnapshot.TopMobKillContribution,
            TopOverheals = trackerSnapshot.TopOverheals,
            TopTakenDamage = CurrentDamageStatsRanking.RankEntries(
                activePlayers.Select(x => new CurrentDamageStatsEntryDto
                {
                    PlayerName = x.Name,
                    Value = x.TakenDamage
                })),
            TopBurstDamageFiveSeconds = trackerSnapshot.TopBurstDamageFiveSeconds,
            TopBurstDamageTenSeconds = trackerSnapshot.TopBurstDamageTenSeconds,
            TopAttackedTargets = trackerSnapshot.TopAttackedTargets,
            DamageTypeTotals = trackerSnapshot.DamageTypeTotals,
            TopDamageSpells = SelectDamageSpells(
                trackerSnapshot.TopDamageSpells,
                CurrentDamageStatsRanking.RankDamageSpells(
                    activePlayers
                        .SelectMany(p => p.Spells)
                        .Where(s => s.HealthChangeType == HealthChangeTypeDamage)
                        .Select(s => new CurrentDamageSpellStatsEntryDto
                        {
                            SpellIndex = s.SpellIndex,
                            UniqueName = s.UniqueName,
                            Value = s.DamageHealValue
                        }),
                    resolvePresentationSpellIndex,
                    resolveSpellUniqueName),
                resolvePresentationSpellIndex,
                resolveSpellUniqueName),
            TrackedFightCount = trackedFights.Count,
            TrackedFightDuration = trackedFights
                .Select(GetFightDuration)
                .Aggregate(TimeSpan.Zero, (total, duration) => total + duration)
        };
    }

    public static CurrentDamageStatsSnapshotDto FromSnapshotFragments(
        IEnumerable<CurrentDamageMeterSnapshotFragmentDto>? fragments,
        Func<int, CurrentDamageType>? resolveDamageTypeFromSpell = null,
        Func<int, int>? resolvePresentationSpellIndex = null,
        Func<int, string?>? resolveSpellUniqueName = null)
    {
        var list = fragments?.ToList() ?? [];

        return new CurrentDamageStatsSnapshotDto
        {
            TopSingleHits = CreateTopSpellEntries(list, HealthChangeTypeDamage),
            TopSingleHeals = CreateTopSpellEntries(
                list.Where(x => x.Heal > 0),
                HealthChangeTypeHeal),
            TopTotalDamage = CurrentDamageStatsRanking.RankEntries(
                list.Select(x => new CurrentDamageStatsEntryDto
                {
                    PlayerName = x.Name,
                    Value = x.Damage
                })),
            TopEffectiveHealing = CurrentDamageStatsRanking.RankEntries(
                list.Select(x => new CurrentDamageStatsEntryDto
                {
                    PlayerName = x.Name,
                    Value = x.Heal
                })),
            TopTakenDamage = CurrentDamageStatsRanking.RankEntries(
                list.Select(x => new CurrentDamageStatsEntryDto
                {
                    PlayerName = x.Name,
                    Value = x.TakenDamage
                })),
            DamageTypeTotals = CurrentDamageStatsRanking.RankDamageTypes(
                list.SelectMany(f => f.Spells ?? [])
                    .Where(s => s.HealthChangeType == HealthChangeTypeDamage)
                    .Select(s => new CurrentDamageTypeStatsEntryDto
                    {
                        DamageType = resolveDamageTypeFromSpell?.Invoke(s.SpellIndex)
                                     ?? (s.SpellIndex == 0
                                         ? CurrentDamageType.Physical
                                         : CurrentDamageType.Unknown),
                        Value = s.DamageHealValue
                    })
                    .GroupBy(e => e.DamageType)
                    .Select(g => new CurrentDamageTypeStatsEntryDto
                    {
                        DamageType = g.Key,
                        Value = g.Sum(x => x.Value)
                    })),
            TopDamageSpells = CurrentDamageStatsRanking.RankDamageSpells(
                list.SelectMany(f => f.Spells ?? [])
                    .Where(s => s.HealthChangeType == HealthChangeTypeDamage)
                    .Select(s => new CurrentDamageSpellStatsEntryDto
                    {
                        SpellIndex = s.SpellIndex,
                        UniqueName = s.UniqueName ?? string.Empty,
                        Value = s.DamageHealValue
                    }),
                resolvePresentationSpellIndex,
                resolveSpellUniqueName)
        };
    }

    public static TimeSpan GetFightDuration(CurrentCombatFightRecord fight)
    {
        var endTime = fight.EndTimeUtc ?? fight.LastEventTimeUtc;
        return endTime > fight.StartTimeUtc
            ? endTime - fight.StartTimeUtc
            : TimeSpan.Zero;
    }

    private static IReadOnlyList<CurrentDamageStatsEntryDto> CreateTopSpellEntries(
        IEnumerable<CurrentDamageMeterSnapshotFragmentDto> fragments,
        int healthChangeType)
    {
        return CurrentDamageStatsRanking.RankEntries(
            fragments.Select(x => new CurrentDamageStatsEntryDto
            {
                PlayerName = x.Name,
                Value = (x.Spells ?? [])
                    .Where(s => s.HealthChangeType == healthChangeType)
                    .Select(s => s.DamageHealValue)
                    .DefaultIfEmpty(0)
                    .Max()
            }));
    }

    private static IReadOnlyList<CurrentDamageStatsEntryDto> SelectEntries(
        IReadOnlyList<CurrentDamageStatsEntryDto>? entries,
        IReadOnlyList<CurrentDamageStatsEntryDto> fallback)
    {
        return NormalizeEntries(entries is { Count: > 0 } ? entries : fallback);
    }

    private static IReadOnlyList<CurrentDamageTypeStatsEntryDto> SelectDamageTypes(
        IReadOnlyList<CurrentDamageTypeStatsEntryDto>? entries,
        IReadOnlyList<CurrentDamageTypeStatsEntryDto> fallback)
    {
        return NormalizeDamageTypes(entries is { Count: > 0 } ? entries : fallback);
    }

    private static IReadOnlyList<CurrentDamageSpellStatsEntryDto> SelectDamageSpells(
        IReadOnlyList<CurrentDamageSpellStatsEntryDto>? entries,
        IReadOnlyList<CurrentDamageSpellStatsEntryDto> fallback,
        Func<int, int>? resolvePresentationSpellIndex,
        Func<int, string?>? resolveSpellUniqueName)
    {
        var normalized = NormalizeDamageSpells(
            entries,
            resolvePresentationSpellIndex,
            resolveSpellUniqueName);
        var normalizedFallback = NormalizeDamageSpells(
            fallback,
            resolvePresentationSpellIndex,
            resolveSpellUniqueName);

        return normalizedFallback.Count > normalized.Count
            ? normalizedFallback
            : normalized;
    }

    private static IReadOnlyList<CurrentDamageStatsEntryDto> NormalizeEntries(
        IReadOnlyList<CurrentDamageStatsEntryDto>? entries,
        bool calculateSharePercentage = false)
    {
        if (entries is null || entries.Count == 0)
        {
            return [];
        }

        return entries.Any(x => x.BarPercentage > 0)
            ? entries.ToList()
            : CurrentDamageStatsRanking.RankEntries(entries, calculateSharePercentage);
    }

    private static IReadOnlyList<CurrentDamageTypeStatsEntryDto> NormalizeDamageTypes(
        IReadOnlyList<CurrentDamageTypeStatsEntryDto>? entries)
    {
        return entries is null || entries.Count == 0
            ? []
            : CurrentDamageStatsRanking.RankDamageTypes(entries);
    }

    private static IReadOnlyList<CurrentDamageSpellStatsEntryDto> NormalizeDamageSpells(
        IReadOnlyList<CurrentDamageSpellStatsEntryDto>? entries,
        Func<int, int>? resolvePresentationSpellIndex,
        Func<int, string?>? resolveSpellUniqueName)
    {
        return entries is null || entries.Count == 0
            ? []
            : CurrentDamageStatsRanking.RankDamageSpells(
                entries,
                resolvePresentationSpellIndex,
                resolveSpellUniqueName);
    }
}

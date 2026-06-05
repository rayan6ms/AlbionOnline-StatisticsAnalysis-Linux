using System.Collections.Concurrent;
using System.Globalization;
using StatisticsAnalysisTool.ApplicationCore.Dashboard;

namespace StatisticsAnalysisTool.ApplicationCore.DamageMeter;

public enum CurrentDamageMeterSortType
{
    Damage = 0,
    Dps = 1,
    Name = 2,
    Heal = 3,
    Hps = 4,
    TakenDamage = 5,
    Mob = 6
}

public sealed record CurrentDamageMeterContentInput(
    IReadOnlyList<CurrentDamageMeterLivePlayer> Players,
    IReadOnlyList<CurrentCombatFightRecord> CombatFights,
    CurrentDamageMeterLivePlayer? LocalPlayer = null,
    IReadOnlyCollection<Guid>? ActivePlayerGuids = null,
    IReadOnlyCollection<Guid>? HealingPlayerGuids = null);

public sealed class CurrentDamageMeterContentAggregator
{
    private readonly object _mobLock = new();
    private readonly CurrentDamageStatsTracker _allContentTracker = new();
    private readonly ConcurrentDictionary<DashboardContentType, CurrentDamageStatsTracker>
        _trackersByContent = new();
    private readonly Dictionary<(Guid MobInstanceId, DashboardContentType ContentType), CurrentCombatMobDamageStats>
        _mobsByKey = [];
    private long _mobVersion;

    public long MobVersion
    {
        get
        {
            lock (_mobLock)
            {
                return _mobVersion;
            }
        }
    }

    public void RecordDamage(
        DashboardContentType contentType,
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
        _allContentTracker.RecordDamage(
            playerGuid,
            playerName,
            targetObjectId,
            value,
            newHealthValue,
            isMobTarget,
            causingSpellIndex,
            damageType,
            timestampUtc);

        GetOrAddContentTracker(contentType).RecordDamage(
            playerGuid,
            playerName,
            targetObjectId,
            value,
            newHealthValue,
            isMobTarget,
            causingSpellIndex,
            damageType,
            timestampUtc);
    }

    public void RecordHeal(
        DashboardContentType contentType,
        Guid playerGuid,
        string? playerName,
        long value)
    {
        _allContentTracker.RecordHeal(playerGuid, playerName, value);
        GetOrAddContentTracker(contentType).RecordHeal(playerGuid, playerName, value);
    }

    public void RecordOverheal(
        DashboardContentType contentType,
        Guid playerGuid,
        string? playerName,
        long value)
    {
        _allContentTracker.RecordOverheal(playerGuid, playerName, value);
        GetOrAddContentTracker(contentType).RecordOverheal(playerGuid, playerName, value);
    }

    public CurrentCombatMobDamageStats UpsertMob(
        Guid mobInstanceId,
        long mobObjectId,
        DashboardContentType contentType,
        string clusterKey,
        string clusterName,
        DateTime firstSeenUtc,
        CurrentCombatMobMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        lock (_mobLock)
        {
            var key = (mobInstanceId, contentType);
            if (!_mobsByKey.TryGetValue(key, out var stats))
            {
                stats = new CurrentCombatMobDamageStats
                {
                    MobInstanceId = mobInstanceId,
                    MobObjectId = mobObjectId,
                    ClusterKey = clusterKey ?? string.Empty,
                    ClusterName = clusterName ?? string.Empty,
                    ContentType = contentType,
                    FirstSeenUtc = firstSeenUtc
                };
                _mobsByKey.Add(key, stats);
            }

            if (stats.UpdateMob(metadata))
            {
                stats.MarkUpdated(++_mobVersion);
            }

            return stats.Clone();
        }
    }

    public void RecordMobDamage(
        Guid mobInstanceId,
        long mobObjectId,
        DashboardContentType contentType,
        string clusterKey,
        string clusterName,
        Guid? playerGuid,
        string? playerName,
        int causingSpellIndex,
        int weaponItemIndex,
        long value,
        DateTime timestampUtc)
    {
        if (value <= 0)
        {
            return;
        }

        lock (_mobLock)
        {
            var key = (mobInstanceId, contentType);
            if (!_mobsByKey.TryGetValue(key, out var stats))
            {
                stats = new CurrentCombatMobDamageStats
                {
                    MobInstanceId = mobInstanceId,
                    MobObjectId = mobObjectId,
                    ClusterKey = clusterKey ?? string.Empty,
                    ClusterName = clusterName ?? string.Empty,
                    ContentType = contentType,
                    FirstSeenUtc = timestampUtc
                };
                _mobsByKey.Add(key, stats);
            }

            stats.RecordDamage(
                playerGuid,
                playerName,
                causingSpellIndex,
                weaponItemIndex,
                value,
                timestampUtc);
            stats.MarkUpdated(++_mobVersion);
        }
    }

    public IReadOnlyList<CurrentCombatMobDamageStats> GetMobSnapshots(
        DashboardContentType? contentType = null)
    {
        lock (_mobLock)
        {
            return _mobsByKey.Values
                .Where(x => !contentType.HasValue || x.ContentType == contentType.Value)
                .Where(x => x.Damage > 0)
                .OrderByDescending(x => x.FirstDamageTimeUtc)
                .ThenByDescending(x => x.Damage)
                .Select(x => x.Clone())
                .ToList();
        }
    }

    public CurrentDamageStatsSnapshotDto CreateStatsSnapshot(
        DashboardContentType? contentType = null,
        IEnumerable<Guid>? activePlayerGuids = null,
        IEnumerable<Guid>? healingPlayerGuids = null,
        Func<int, int>? resolvePresentationSpellIndex = null,
        Func<int, string?>? resolveSpellUniqueName = null)
    {
        var tracker = GetTracker(contentType);
        return tracker.CreateSnapshot(
            activePlayerGuids,
            healingPlayerGuids,
            resolvePresentationSpellIndex,
            resolveSpellUniqueName);
    }

    public CurrentDamageMeterSnapshotDto CreateFullSnapshot(
        DateTime timestampUtc,
        string? location,
        bool isAutoSave,
        CurrentDamageMeterContentInput allContentInput,
        IReadOnlyDictionary<DashboardContentType, CurrentDamageMeterContentInput>? contentInputs = null,
        Func<int, string?>? resolveItemUniqueName = null,
        Func<long, string?>? objectNameResolver = null,
        Func<int, int>? resolvePresentationSpellIndex = null,
        Func<int, string?>? resolveSpellUniqueName = null,
        Func<int, string?>? resolveSpellDisplayName = null,
        CultureInfo? culture = null)
    {
        ArgumentNullException.ThrowIfNull(allContentInput);

        var playerDirectory = new List<CurrentMobDamageMeterPlayerIdentityDto>();
        var allMobFragments = GetMobSnapshots()
            .Select(mob => mob.ToFragmentDto(playerDirectory, resolveItemUniqueName))
            .ToList();

        var allTrackerSnapshot = CreateStatsSnapshot(
            contentType: null,
            allContentInput.ActivePlayerGuids,
            allContentInput.HealingPlayerGuids,
            resolvePresentationSpellIndex,
            resolveSpellUniqueName);

        var allFragments = BuildPlayerFragments(
            allContentInput.Players,
            resolveItemUniqueName,
            culture);

        var allStats = CurrentDamageStatsSnapshotFactory.FromLiveData(
            allTrackerSnapshot,
            allContentInput.Players,
            allContentInput.CombatFights,
            resolvePresentationSpellIndex,
            resolveSpellUniqueName);

        var allYourStats = CurrentDamageMeterYourStatsFactory.FromLiveData(
            allContentInput.LocalPlayer,
            allContentInput.CombatFights,
            objectNameResolver,
            resolvePresentationSpellIndex,
            resolveSpellDisplayName,
            culture: culture);

        var contentSnapshots = new Dictionary<DashboardContentType, CurrentDamageMeterContentSnapshotDto>();
        var candidateTypes = new HashSet<DashboardContentType>();
        if (contentInputs is not null)
        {
            foreach (var key in contentInputs.Keys)
            {
                candidateTypes.Add(key);
            }
        }

        foreach (var mob in allMobFragments)
        {
            candidateTypes.Add(mob.ContentType);
        }

        foreach (var contentType in candidateTypes)
        {
            CurrentDamageMeterContentInput? input = null;
            var hasContentInput = contentInputs is not null
                                  && contentInputs.TryGetValue(contentType, out input);
            var hasMobDamage = allMobFragments.Any(m => m.ContentType == contentType);
            if (!hasContentInput && !hasMobDamage)
            {
                continue;
            }

            var effectiveInput = hasContentInput
                ? input!
                : new CurrentDamageMeterContentInput([], []);

            var contentTrackerSnapshot = CreateStatsSnapshot(
                contentType,
                effectiveInput.ActivePlayerGuids,
                effectiveInput.HealingPlayerGuids,
                resolvePresentationSpellIndex,
                resolveSpellUniqueName);

            var contentFragments = BuildPlayerFragments(
                effectiveInput.Players,
                resolveItemUniqueName,
                culture);

            var contentStats = CurrentDamageStatsSnapshotFactory.FromLiveData(
                contentTrackerSnapshot,
                effectiveInput.Players,
                effectiveInput.CombatFights,
                resolvePresentationSpellIndex,
                resolveSpellUniqueName);

            var contentYourStats = CurrentDamageMeterYourStatsFactory.FromLiveData(
                effectiveInput.LocalPlayer,
                effectiveInput.CombatFights,
                objectNameResolver,
                resolvePresentationSpellIndex,
                resolveSpellDisplayName,
                culture: culture);

            if (contentFragments.Count == 0
                && !hasMobDamage
                && contentStats.TrackedFightCount == 0
                && !contentYourStats.HasData)
            {
                continue;
            }

            contentSnapshots[contentType] = new CurrentDamageMeterContentSnapshotDto
            {
                DamageMeter = contentFragments,
                MobDamageMeter = null,
                DamageStats = contentStats,
                YourStats = contentYourStats
            };
        }

        return new CurrentDamageMeterSnapshotDto
        {
            Timestamp = timestampUtc,
            Location = location ?? string.Empty,
            IsAutoSave = isAutoSave,
            DamageMeter = allFragments,
            MobDamageMeter = allMobFragments,
            MobDamageMeterPlayers = playerDirectory,
            DamageStats = allStats,
            YourStats = allYourStats,
            ContentSnapshots = contentSnapshots
        };
    }

    public void Reset()
    {
        _allContentTracker.Clear();
        foreach (var tracker in _trackersByContent.Values)
        {
            tracker.Clear();
        }

        _trackersByContent.Clear();
        lock (_mobLock)
        {
            _mobsByKey.Clear();
            _mobVersion++;
        }
    }

    private CurrentDamageStatsTracker GetOrAddContentTracker(DashboardContentType contentType)
    {
        return _trackersByContent.GetOrAdd(contentType, _ => new CurrentDamageStatsTracker());
    }

    private CurrentDamageStatsTracker GetTracker(DashboardContentType? contentType)
    {
        if (!contentType.HasValue)
        {
            return _allContentTracker;
        }

        return _trackersByContent.TryGetValue(contentType.Value, out var tracker)
            ? tracker
            : new CurrentDamageStatsTracker();
    }

    private static List<CurrentDamageMeterSnapshotFragmentDto> BuildPlayerFragments(
        IReadOnlyList<CurrentDamageMeterLivePlayer> players,
        Func<int, string?>? resolveItemUniqueName,
        CultureInfo? culture)
    {
        if (players.Count == 0)
        {
            return [];
        }

        var fmt = culture ?? CultureInfo.CurrentCulture;
        var maxDamage = players.Max(x => x.Damage);
        var totalDamage = players.Sum(x => x.Damage);
        var maxHeal = players.Max(x => x.Heal);
        var totalHeal = players.Sum(x => x.Heal);
        var maxTaken = players.Max(x => x.TakenDamage);
        var totalTaken = players.Sum(x => x.TakenDamage);

        var result = new List<CurrentDamageMeterSnapshotFragmentDto>(players.Count);
        foreach (var player in players)
        {
            var mainHand = player.LastContributionWeaponItemIndex > 0
                ? resolveItemUniqueName?.Invoke(player.LastContributionWeaponItemIndex)
                  ?? string.Empty
                : string.Empty;

            result.Add(new CurrentDamageMeterSnapshotFragmentDto
            {
                CauserGuid = player.UserGuid,
                Name = player.Name,
                CombatTime = player.CombatTime,
                Damage = player.Damage,
                DamageShortString = CurrentDamageMeterYourStatsFactory.FormatShortNumber(player.Damage, fmt),
                Dps = player.Dps,
                DpsString = CurrentDamageMeterYourStatsFactory.FormatShortNumber(player.Dps, fmt),
                DamageInPercent = GetBarPercentage(player.Damage, maxDamage),
                DamagePercentage = GetTotalPercentage(player.Damage, totalDamage),
                Heal = player.Heal,
                HealShortString = CurrentDamageMeterYourStatsFactory.FormatShortNumber(player.Heal, fmt),
                Hps = player.Hps,
                HpsString = CurrentDamageMeterYourStatsFactory.FormatShortNumber(player.Hps, fmt),
                HealInPercent = GetBarPercentage(player.Heal, maxHeal),
                HealPercentage = GetTotalPercentage(player.Heal, totalHeal),
                OverhealedPercentageOfTotalHealing = GetTotalPercentage(
                    player.Overhealed,
                    player.Heal + player.Overhealed),
                TakenDamage = player.TakenDamage,
                TakenDamageShortString = CurrentDamageMeterYourStatsFactory.FormatShortNumber(player.TakenDamage, fmt),
                TakenDamageInPercent = GetBarPercentage(player.TakenDamage, maxTaken),
                TakenDamagePercentage = GetTotalPercentage(player.TakenDamage, totalTaken),
                CauserMainHandItemUniqueName = mainHand,
                Spells = BuildSpellFragments(player.Spells, fmt)
            });
        }

        return result;
    }

    private static List<CurrentSpellFragmentDto> BuildSpellFragments(
        IReadOnlyList<CurrentDamageMeterLiveSpell> spells,
        CultureInfo culture)
    {
        if (spells.Count == 0)
        {
            return [];
        }

        var result = new List<CurrentSpellFragmentDto>(spells.Count);
        foreach (var spell in spells)
        {
            var matching = spells
                .Where(x => x.HealthChangeType == spell.HealthChangeType)
                .ToList();
            var maximum = matching.Max(x => x.DamageHealValue);
            var total = matching.Sum(x => x.DamageHealValue);

            result.Add(new CurrentSpellFragmentDto
            {
                SpellIndex = spell.SpellIndex,
                ItemIndex = spell.ItemIndex,
                UniqueName = spell.UniqueName,
                Target = spell.Target,
                Category = spell.Category,
                DamageHealValue = spell.DamageHealValue,
                DamageHealShortString = CurrentDamageMeterYourStatsFactory.FormatShortNumber(
                    spell.DamageHealValue,
                    culture),
                Ticks = spell.Ticks,
                HealthChangeType = spell.HealthChangeType,
                DamageInPercent = GetBarPercentage(spell.DamageHealValue, maximum),
                DamagePercentage = GetTotalPercentage(spell.DamageHealValue, total)
            });
        }

        return result.OrderByDescending(x => x.DamageHealValue).ToList();
    }

    private static double GetBarPercentage(long value, long maximum)
    {
        return maximum > 0 ? Math.Min(100, (double)value / maximum * 100) : 0;
    }

    private static double GetTotalPercentage(long value, long total)
    {
        return total > 0 ? Math.Min(100, (double)value / total * 100) : 0;
    }
}

public sealed class CurrentDamageMeterSnapshotHost
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CurrentDamageMeterSnapshotStorage _storage;
    private readonly List<CurrentDamageMeterStoredSnapshot> _snapshots = [];
    private bool _isDirty;

    public CurrentDamageMeterSnapshotHost(CurrentDamageMeterSnapshotStorage storage)
    {
        ArgumentNullException.ThrowIfNull(storage);
        _storage = storage;
    }

    public async Task<IReadOnlyList<CurrentDamageMeterSnapshotIndexEntryDto>> LoadAsync(
        string? legacyFilePath = null,
        Func<int, string?>? resolveItemUniqueName = null,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var index = await _storage.LoadIndexAsync(
                    legacyFilePath,
                    resolveItemUniqueName,
                    cancellationToken)
                .ConfigureAwait(false);
            _snapshots.Clear();
            foreach (var entry in index)
            {
                _snapshots.Add(new CurrentDamageMeterStoredSnapshot(
                    entry.Id,
                    new CurrentDamageMeterSnapshotDto
                    {
                        Timestamp = entry.Timestamp,
                        Location = entry.Location,
                        IsAutoSave = entry.IsAutoSave
                    },
                    IsLoaded: false,
                    IsPersisted: true));
            }

            _isDirty = false;
            return index;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<Guid> AddSnapshotAsync(
        CurrentDamageMeterSnapshotDto snapshot,
        bool saveImmediately = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var id = Guid.NewGuid();
            _snapshots.Add(new CurrentDamageMeterStoredSnapshot(
                id,
                snapshot,
                IsLoaded: true,
                IsPersisted: false));
            _snapshots.Sort((a, b) => b.Snapshot.Timestamp.CompareTo(a.Snapshot.Timestamp));
            _isDirty = true;

            if (saveImmediately)
            {
                await SaveLockedAsync(cancellationToken).ConfigureAwait(false);
            }

            return id;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<CurrentDamageMeterSnapshotDto?> GetSnapshotAsync(
        Guid storageId,
        Func<int, string?>? resolveItemUniqueName = null,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var index = _snapshots.FindIndex(x => x.StorageId == storageId);
            if (index < 0)
            {
                return null;
            }

            var current = _snapshots[index];
            if (current.IsLoaded)
            {
                return current.Snapshot;
            }

            var loaded = await _storage.LoadSnapshotAsync(
                    storageId,
                    resolveItemUniqueName,
                    cancellationToken)
                .ConfigureAwait(false);
            if (loaded is null)
            {
                return null;
            }

            _snapshots[index] = current with { Snapshot = loaded, IsLoaded = true };
            return loaded;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<bool> DeleteSnapshotAsync(
        Guid storageId,
        bool saveImmediately = false,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var removed = _snapshots.RemoveAll(x => x.StorageId == storageId) > 0;
            if (!removed)
            {
                return false;
            }

            _isDirty = true;
            if (saveImmediately)
            {
                await SaveLockedAsync(cancellationToken).ConfigureAwait(false);
            }

            return true;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task DeleteAllAsync(
        bool saveImmediately = false,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_snapshots.Count == 0 && !_isDirty)
            {
                return;
            }

            _snapshots.Clear();
            _isDirty = true;
            if (saveImmediately)
            {
                await SaveLockedAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<CurrentDamageMeterSnapshotIndexEntryDto>> SaveAsync(
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await SaveLockedAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<CurrentDamageMeterSnapshotIndexEntryDto>> GetIndexAsync(
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return _snapshots
                .OrderByDescending(x => x.Snapshot.Timestamp)
                .Select(x => new CurrentDamageMeterSnapshotIndexEntryDto
                {
                    Id = x.StorageId,
                    Timestamp = x.Snapshot.Timestamp,
                    Location = x.Snapshot.Location,
                    IsAutoSave = x.Snapshot.IsAutoSave
                })
                .ToArray();
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<IReadOnlyList<CurrentDamageMeterSnapshotIndexEntryDto>> SaveLockedAsync(
        CancellationToken cancellationToken)
    {
        var saved = await _storage.SaveAsync(_snapshots, cancellationToken)
            .ConfigureAwait(false);
        var savedSet = saved.Select(x => x.Id).ToHashSet();
        for (var i = 0; i < _snapshots.Count; i++)
        {
            if (savedSet.Contains(_snapshots[i].StorageId))
            {
                _snapshots[i] = _snapshots[i] with { IsPersisted = true };
            }
        }

        _isDirty = false;
        return saved;
    }
}

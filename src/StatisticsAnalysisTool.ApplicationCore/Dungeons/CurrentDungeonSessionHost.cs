using StatisticsAnalysisTool.ApplicationCore.GameData;

namespace StatisticsAnalysisTool.ApplicationCore.Dungeons;

public readonly record struct CurrentDungeonWorldPosition(float X, float Y);

public sealed record CurrentDungeonExitInfo(
    int ObjectId,
    string SourceClusterIndex,
    CurrentDungeonWorldPosition? SourceExitPosition,
    string UniqueName,
    string DungeonType,
    int Level,
    bool IsAlreadyEntered)
{
    public bool HasVisibleLevel => !IsAlreadyEntered && Level is >= 0 and <= 4;

    public CurrentDungeonMistsType ResolvedMistsType =>
        CurrentDungeonRules.ResolveMistsType(UniqueName);

    public CurrentDungeonMistsRarity ResolvedMistsRarity =>
        CurrentDungeonRules.ResolveMistsRarity(Level);

    public CurrentDungeonDragonAreaPortalSize ResolvedDragonAreaPortalSize
    {
        get
        {
            var fromName =
                CurrentDungeonRules.ResolveDragonAreaPortalSize(UniqueName);
            return fromName != CurrentDungeonDragonAreaPortalSize.Unknown
                ? fromName
                : CurrentDungeonRules.ResolveDragonAreaPortalSize(DungeonType);
        }
    }
}

public sealed record CurrentDungeonClusterTransition(
    CurrentDungeonMapType MapType,
    Guid? MapGuid,
    string SourceClusterIndex,
    string ClusterSourceClusterIndex,
    CurrentDungeonWorldPosition? SourceExitPosition,
    string ClusterIndex,
    string ClusterFile,
    string ClusterUniqueName,
    string ClusterUniqueClusterName,
    string WorldMapDataType,
    CurrentDungeonMistsRarity ClusterMistsRarity,
    CurrentDungeonTier ClusterTier,
    CurrentDungeonTier MistsDungeonTier,
    int PartySize,
    bool IsTrackingAllowedByMainCharacter,
    DateTime UtcNow,
    Guid? StaticDungeonRunGuidOverride = null);

public sealed record CurrentDungeonDiscoveredItem(
    long ObjectId,
    int ItemIndex,
    int Quantity,
    long EstimatedMarketValueInternal,
    DateTime UtcDiscoveryTime);

public sealed record CurrentDungeonItemContainer(
    Guid ContainerGuid,
    long? ObjectId,
    IReadOnlyList<long> SlotItemIds);

public enum CurrentDungeonValueType
{
    Fame,
    ReSpec,
    Silver,
    Might,
    Favor,
    FactionCoins,
    FactionStanding,
    BrecilianStanding
}

public sealed record CurrentDungeonClusterTransitionResult(
    bool Mutated,
    int CompletedRunCount,
    CurrentDungeonRunRecord? ActiveRun);

public sealed record CurrentDungeonChestOpenResult(
    bool Opened,
    CurrentDungeonTreasureRarity TrackedRarity);

public sealed class CurrentDungeonSessionHost
{
    private const string AbyssalDepthsRewardChestName = "HD_DEMON_SOUL_REWARD";
    private const float MaxDungeonExitAssociationDistanceSquared = 25f;

    private readonly List<MutableDungeonRun> _runs = [];
    private readonly List<CurrentDungeonExitInfo> _discoveredExits = [];
    private readonly List<CurrentDungeonDiscoveredItem> _discoveredLoot = [];
    private readonly Dictionary<long, LootSourceEntry> _lootSources = [];
    private readonly Dictionary<int, PendingAbyssalChest> _pendingAbyssalChests =
        [];

    private Guid? _currentGuid;
    private Guid? _lastMapGuid;
    private int? _selectedExitObjectId;
    private CurrentDungeonItemContainer? _currentItemContainer;
    private IReadOnlyList<CurrentDungeonRunRecord>? _preparedShutdownSnapshot;

    public bool IsTrackingActive { get; private set; } = true;
    public Guid? CurrentGuid => _currentGuid;
    public Guid? LastMapGuid => _lastMapGuid;

    public void LoadHistory(IEnumerable<CurrentDungeonRunRecord> runs)
    {
        ArgumentNullException.ThrowIfNull(runs);
        _runs.Clear();
        _preparedShutdownSnapshot = null;
        foreach (var run in runs.OrderBy(x => x.EnterDungeonFirstTimeUtc))
        {
            if (run is null
                || !CurrentDungeonRules.IsValidPersistedMode(run.Mode))
            {
                continue;
            }

            _runs.Add(MutableDungeonRun.FromRecord(run));
        }
    }

    public int ApplyTrackingState(bool isTrackingActive, DateTime utcNow)
    {
        RequireUtc(utcNow);
        IsTrackingActive = isTrackingActive;
        var completed = 0;
        if (!isTrackingActive)
        {
            completed = CompleteActiveDungeons(utcNow);
        }

        ResetTrackingContext();
        return completed;
    }

    public void AddRandomDungeonExit(CurrentDungeonExitInfo exitInfo)
    {
        if (exitInfo is null
            || exitInfo.ObjectId <= 0
            || exitInfo.SourceClusterIndex is null)
        {
            return;
        }

        if (_discoveredExits.Any(x => x.ObjectId == exitInfo.ObjectId))
        {
            return;
        }

        _discoveredExits.Add(exitInfo);
    }

    public void SelectRandomDungeonExit(int objectId)
    {
        _selectedExitObjectId = _discoveredExits.Any(x => x.ObjectId == objectId)
            ? objectId
            : null;
    }

    public CurrentDungeonClusterTransitionResult EnterCluster(
        CurrentDungeonClusterTransition transition,
        MistsCatalog? mistsCatalog = null)
    {
        ArgumentNullException.ThrowIfNull(transition);
        RequireUtc(transition.UtcNow);

        if (!IsTrackingActive || !transition.IsTrackingAllowedByMainCharacter)
        {
            return new CurrentDungeonClusterTransitionResult(false, 0, null);
        }

        var dungeonGuid = GetDungeonTrackingGuid(
            transition.MapType,
            transition.MapGuid,
            transition.StaticDungeonRunGuidOverride);
        _currentGuid = dungeonGuid;
        var completedCount = 0;
        var mutated = false;

        if (IsDungeonCluster(transition.MapType, dungeonGuid))
        {
            if (TryAddClusterToExistingDungeon(
                    transition.MapType,
                    dungeonGuid,
                    _lastMapGuid,
                    out var extended))
            {
                extended!.AddTimer(transition.UtcNow);
                mutated = true;
            }
            else if (StartsNewDungeonRun(transition.MapType)
                     || !ExistDungeon(_currentGuid))
            {
                completedCount = CompleteActiveDungeons(transition.UtcNow);
                var mainMapIndex =
                    transition.MapType == CurrentDungeonMapType.StaticDungeon
                        ? transition.SourceClusterIndex
                        : transition.ClusterSourceClusterIndex;
                var created = CreateNewDungeon(
                    transition,
                    mainMapIndex,
                    dungeonGuid!.Value,
                    mistsCatalog);
                if (created is not null)
                {
                    created.PartySize = Math.Max(1, transition.PartySize);
                    UpdateCurrentDungeonFromEntrance(
                        created,
                        transition.SourceClusterIndex,
                        transition.SourceExitPosition);
                    ClearRandomDungeonExits();
                    _runs.Insert(0, created);
                    mutated = true;
                }
            }
            else if (GetDungeon(_currentGuid) is
                     { Status: not CurrentDungeonStatus.Active } existing)
            {
                existing.Status = CurrentDungeonStatus.Active;
                existing.AddTimer(transition.UtcNow);
                mutated = true;
            }
        }
        else if (ExistDungeon(_lastMapGuid))
        {
            ClearRandomDungeonExits();
            completedCount = CompleteActiveDungeons(transition.UtcNow);
            mutated = completedCount > 0;
        }

        _lastMapGuid = dungeonGuid;
        var activeRun = GetActiveDungeon(_currentGuid)?.ToRecord(
            transition.UtcNow);
        return new CurrentDungeonClusterTransitionResult(
            mutated,
            completedCount,
            activeRun);
    }

    public CurrentDungeonMode GetCurrentDungeonMode()
    {
        return GetActiveDungeon(_currentGuid)?.Mode
               ?? CurrentDungeonMode.Unknown;
    }

    public bool AddValue(
        double value,
        CurrentDungeonValueType valueType,
        DateTime utcNow,
        CurrentDungeonCityFaction cityFaction =
            CurrentDungeonCityFaction.Unknown)
    {
        RequireUtc(utcNow);
        if (!IsTrackingActive)
        {
            return false;
        }

        var run = GetActiveDungeon(_currentGuid);
        if (run is null)
        {
            return false;
        }

        return run.AddValue(value, valueType, cityFaction, utcNow);
    }

    public bool RegisterDungeonChest(
        int id,
        string? uniqueName,
        CurrentDungeonTreasureRarity networkRarity)
    {
        if (GetCurrentDungeonMode() == CurrentDungeonMode.AbyssalDepths)
        {
            if (id > 0 && !string.IsNullOrWhiteSpace(uniqueName))
            {
                if (_pendingAbyssalChests.TryGetValue(id, out var pending))
                {
                    _pendingAbyssalChests[id] = pending with
                    {
                        UniqueName = uniqueName
                    };
                }
                else
                {
                    _pendingAbyssalChests[id] = new PendingAbyssalChest(
                        uniqueName,
                        CurrentDungeonTreasureRarity.Unknown);
                }

                return true;
            }

            return false;
        }

        var rarity = networkRarity != CurrentDungeonTreasureRarity.Unknown
            ? networkRarity
            : CurrentDungeonRules.GetChestRarity(uniqueName);
        return RegisterDungeonEvent(id, uniqueName, rarity);
    }

    public bool RegisterDungeonEvent(
        int id,
        string? uniqueName,
        CurrentDungeonTreasureRarity rarity =
            CurrentDungeonTreasureRarity.Unknown)
    {
        if (_currentGuid is null || uniqueName is null)
        {
            return false;
        }

        var run = GetDungeon(_currentGuid);
        if (run is null || run.Events.Any(x => x.Id == id))
        {
            return false;
        }

        run.Events.Add(new MutableDungeonEvent(id, uniqueName, rarity));
        if (run.Mode == CurrentDungeonMode.DragonArea)
        {
            var portalSize =
                CurrentDungeonRules.ResolveDragonAreaPortalSize(uniqueName);
            if (portalSize != CurrentDungeonDragonAreaPortalSize.Unknown)
            {
                run.DragonAreaPortalSize = portalSize;
            }
        }

        if (run.Faction == CurrentDungeonFaction.Unknown)
        {
            run.Faction = CurrentDungeonRules.GetFaction(uniqueName);
        }

        if (run.Mode == CurrentDungeonMode.Unknown)
        {
            run.Mode = CurrentDungeonRules.GetDungeonMode(uniqueName);
        }

        return true;
    }

    public CurrentDungeonChestOpenResult UpdateDungeonChest(
        int id,
        bool isAnyEntityInParty,
        bool isOpened,
        CurrentDungeonTreasureRarity rarity,
        DateTime utcNow)
    {
        RequireUtc(utcNow);
        if (_currentGuid is not { } currentGuid)
        {
            return new CurrentDungeonChestOpenResult(
                false,
                CurrentDungeonTreasureRarity.Unknown);
        }

        var isAbyssalDepths =
            GetCurrentDungeonMode() == CurrentDungeonMode.AbyssalDepths;
        if (isAbyssalDepths && !isOpened)
        {
            CacheAbyssalDepthsChestRarity(id, rarity);
            return new CurrentDungeonChestOpenResult(
                false,
                CurrentDungeonTreasureRarity.Unknown);
        }

        if (!isOpened || !isAnyEntityInParty)
        {
            return new CurrentDungeonChestOpenResult(
                false,
                CurrentDungeonTreasureRarity.Unknown);
        }

        var run = GetDungeon(currentGuid);
        if (run is null)
        {
            return new CurrentDungeonChestOpenResult(
                false,
                CurrentDungeonTreasureRarity.Unknown);
        }

        var chest = run.Events.FirstOrDefault(x => x.Id == id);
        var openedChestName = string.Empty;
        if (chest is null && run.Mode == CurrentDungeonMode.AbyssalDepths)
        {
            var hasPending = _pendingAbyssalChests.Remove(id, out var pending);
            var uniqueName = hasPending
                ? pending.UniqueName
                : AbyssalDepthsRewardChestName;
            var openedRarity = rarity != CurrentDungeonTreasureRarity.Unknown
                ? rarity
                : hasPending
                  && pending.Rarity != CurrentDungeonTreasureRarity.Unknown
                    ? pending.Rarity
                    : CurrentDungeonTreasureRarity.Common;
            chest = new MutableDungeonEvent(id, uniqueName, openedRarity);
            run.Events.Add(chest);
            openedChestName = uniqueName;
        }

        if (chest is null)
        {
            return new CurrentDungeonChestOpenResult(
                false,
                CurrentDungeonTreasureRarity.Unknown);
        }

        var resolvedRarity = CurrentDungeonRules.ResolveOpenedChestRarity(
            run.Mode,
            chest.Rarity,
            rarity);
        if (resolvedRarity != CurrentDungeonTreasureRarity.Unknown)
        {
            chest.Rarity = resolvedRarity;
        }

        chest.Status = CurrentDungeonChestStatus.Open;
        chest.IsChestOpen = true;
        chest.OpenedUtc = utcNow;

        if (!string.IsNullOrWhiteSpace(openedChestName))
        {
            SetLootSource(
                id,
                openedChestName,
                CurrentDungeonLootSourceType.Chest);
        }

        return new CurrentDungeonChestOpenResult(true, chest.Rarity);
    }

    public bool ApplyMobObserved(
        int mobIndex,
        double hitPointsMax,
        Guid? currentClusterGuid,
        MobCatalog mobCatalog)
    {
        ArgumentNullException.ThrowIfNull(mobCatalog);
        if (!IsTrackingActive
            || _currentGuid is not { } currentGuid
            || currentClusterGuid != currentGuid)
        {
            return false;
        }

        var run = GetActiveDungeon(currentGuid);
        if (run is null)
        {
            return false;
        }

        var mutated = false;
        var mobTier = run.MapType == CurrentDungeonMapType.RandomDungeon
            ? CurrentDungeonRules.GetRandomDungeonMobTier(mobCatalog, mobIndex)
            : CurrentDungeonRules.GetMobTier(mobCatalog, mobIndex);

        if (mobTier != CurrentDungeonTier.Unknown)
        {
            mutated |= run.MapType == CurrentDungeonMapType.RandomDungeon
                ? run.TrySetTierFromMob(mobTier)
                : run.TrySetTierMonotonic(mobTier);
        }

        if (run.MapType == CurrentDungeonMapType.RandomDungeon
            && !run.IsLevelLockedFromEntrance)
        {
            var mobLevel = CurrentDungeonRules.GetRandomDungeonMobLevel(
                mobCatalog,
                mobIndex,
                hitPointsMax,
                run.MobHitPointsFactor);
            mutated |= run.TrySetLevelFromMob(mobLevel);
        }

        return mutated;
    }

    public bool ApplyLootChestFactor(int objectId, double combinedLootFactor)
    {
        if (!IsTrackingActive || _currentGuid is not { } currentGuid)
        {
            return false;
        }

        var run = GetActiveDungeon(currentGuid);
        if (run is null
            || run.MapType != CurrentDungeonMapType.RandomDungeon
            || run.IsLevelLockedFromEntrance)
        {
            return false;
        }

        var lootChest = run.Events.FirstOrDefault(x => x.Id == objectId);
        if (lootChest is null
            || !CurrentDungeonRules.IsRandomDungeonLootChest(
                lootChest.UniqueName,
                run.Mode))
        {
            return false;
        }

        var level = CurrentDungeonRules.GetDungeonLevelFromLootFactor(
            combinedLootFactor,
            run.ZoneLootFactor);
        return run.TrySetLevelFromLootFactor(level);
    }

    public void SetCurrentItemContainer(CurrentDungeonItemContainer? container)
    {
        _currentItemContainer = container;
    }

    public void SetLootSource(
        long objectId,
        string? name,
        CurrentDungeonLootSourceType type)
    {
        if (objectId <= 0)
        {
            return;
        }

        _lootSources[objectId] = new LootSourceEntry(
            objectId,
            name ?? string.Empty,
            type);
    }

    public void AddDiscoveredItem(CurrentDungeonDiscoveredItem discoveredItem)
    {
        ArgumentNullException.ThrowIfNull(discoveredItem);
        if (_currentGuid is null
            || _discoveredLoot.Any(x => x.ObjectId == discoveredItem.ObjectId))
        {
            return;
        }

        _discoveredLoot.Add(discoveredItem);
    }

    public bool AddLocalPlayerLootFromSlot(
        int containerSlot,
        Guid containerGuid,
        Guid userInteractGuid,
        Guid? localUserInteractGuid,
        Func<int, string> resolveUniqueItemName)
    {
        ArgumentNullException.ThrowIfNull(resolveUniqueItemName);
        if (!IsLocalPlayerCurrentContainerLoot(
                containerGuid,
                userInteractGuid,
                localUserInteractGuid))
        {
            return false;
        }

        if (_currentItemContainer is null
            || containerSlot < 0
            || containerSlot >= _currentItemContainer.SlotItemIds.Count)
        {
            return false;
        }

        var itemObjectId = _currentItemContainer.SlotItemIds[containerSlot];
        var lootedItem = _discoveredLoot.FirstOrDefault(x =>
            x.ObjectId == itemObjectId);
        if (lootedItem is null)
        {
            return false;
        }

        return AddLocalPlayerLootedItem(
            lootedItem,
            GetCurrentLootSource(),
            resolveUniqueItemName);
    }

    public int AddLocalPlayerLootFromObjectIds(
        IReadOnlyCollection<long> itemObjectIds,
        Guid containerGuid,
        Guid userInteractGuid,
        Guid? localUserInteractGuid,
        Func<int, string> resolveUniqueItemName)
    {
        ArgumentNullException.ThrowIfNull(resolveUniqueItemName);
        if (itemObjectIds is null
            || itemObjectIds.Count == 0
            || !IsLocalPlayerCurrentContainerLoot(
                containerGuid,
                userInteractGuid,
                localUserInteractGuid))
        {
            return 0;
        }

        var containerIds = _currentItemContainer?.SlotItemIds.ToHashSet()
                           ?? [];
        var source = GetCurrentLootSource();
        var added = 0;
        foreach (var itemObjectId in itemObjectIds.Distinct())
        {
            if (!containerIds.Contains(itemObjectId))
            {
                continue;
            }

            var lootedItem = _discoveredLoot.FirstOrDefault(x =>
                x.ObjectId == itemObjectId);
            if (lootedItem is null)
            {
                continue;
            }

            if (AddLocalPlayerLootedItem(
                    lootedItem,
                    source,
                    resolveUniqueItemName))
            {
                added++;
            }
        }

        return added;
    }

    public bool RecordDied(
        string? diedName,
        string? killedBy,
        string? localUsername)
    {
        if (!IsTrackingActive
            || _currentGuid is not { } currentGuid
            || string.IsNullOrEmpty(localUsername))
        {
            return false;
        }

        var run = _runs.FirstOrDefault(x => x.GuidList.Contains(currentGuid));
        if (run is null)
        {
            return false;
        }

        if (string.Equals(diedName, localUsername, StringComparison.Ordinal))
        {
            run.AddCombatEvent(
                CurrentDungeonKillStatus.LocalPlayerDead,
                diedName ?? string.Empty,
                killedBy ?? string.Empty);
            return true;
        }

        if (string.Equals(killedBy, localUsername, StringComparison.Ordinal))
        {
            run.AddCombatEvent(
                CurrentDungeonKillStatus.OpponentDead,
                diedName ?? string.Empty,
                killedBy ?? string.Empty);
            return true;
        }

        return false;
    }

    public bool UpdateCheckPoint(
        int checkPointId,
        CurrentDungeonCheckPointStatus status,
        CurrentDungeonMapType currentClusterMapType)
    {
        if (!IsTrackingActive
            || _currentGuid is not { } currentGuid
            || currentClusterMapType != CurrentDungeonMapType.Expedition)
        {
            return false;
        }

        var run = GetActiveDungeon(currentGuid);
        if (run is null || run.Mode != CurrentDungeonMode.Expedition)
        {
            return false;
        }

        var existing = run.CheckPoints.FirstOrDefault(x => x.Id == checkPointId);
        if (existing is null)
        {
            run.CheckPoints.Add(
                new MutableCheckPoint(checkPointId, status));
        }
        else
        {
            existing.Status = status;
        }

        return true;
    }

    public void ResetAll()
    {
        _runs.Clear();
    }

    public int ResetByDateAscending(DateTime cutoffUtc)
    {
        RequireUtc(cutoffUtc);
        return _runs.RemoveAll(x => x.EnterDungeonFirstTimeUtc >= cutoffUtc);
    }

    public int DeleteZeroFameCompleted()
    {
        return _runs.RemoveAll(x =>
            x.Fame <= 0d && x.Status != CurrentDungeonStatus.Active);
    }

    public int RemoveByHashes(IEnumerable<string> dungeonHashes)
    {
        ArgumentNullException.ThrowIfNull(dungeonHashes);
        var set = dungeonHashes.ToHashSet(StringComparer.Ordinal);
        return set.Count == 0
            ? 0
            : _runs.RemoveAll(x => set.Contains(x.DungeonHash));
    }

    public void ResetLocalPlayerDiscoveredLoot()
    {
        _discoveredLoot.Clear();
        _lootSources.Clear();
        _pendingAbyssalChests.Clear();
    }

    public void ClearRandomDungeonExits()
    {
        _discoveredExits.Clear();
        _selectedExitObjectId = null;
    }

    public IReadOnlyList<CurrentDungeonRunRecord> GetRunsSnapshot(
        DateTime? utcNow = null)
    {
        if (utcNow.HasValue)
        {
            RequireUtc(utcNow.Value);
        }

        return _runs.Select(x => x.ToRecord(utcNow)).ToArray();
    }

    public IReadOnlyList<CurrentDungeonRunRecord> GetCompletedRunsForSave()
    {
        if (_preparedShutdownSnapshot is not null)
        {
            return _preparedShutdownSnapshot;
        }

        return CreateCompletedSnapshot();
    }

    public void PrepareShutdownSaveSnapshot()
    {
        _preparedShutdownSnapshot = CreateCompletedSnapshot();
    }

    private IReadOnlyList<CurrentDungeonRunRecord> CreateCompletedSnapshot()
    {
        return _runs
            .Where(x => x.Status == CurrentDungeonStatus.Done)
            .Select(x => x.ToRecord(null))
            .ToArray();
    }

    private void ResetTrackingContext()
    {
        _currentGuid = null;
        _lastMapGuid = null;
        _currentItemContainer = null;
        ResetLocalPlayerDiscoveredLoot();
        ClearRandomDungeonExits();
    }

    private int CompleteActiveDungeons(DateTime utcNow)
    {
        var completed = 0;
        foreach (var run in _runs)
        {
            if (run.Status == CurrentDungeonStatus.Done)
            {
                continue;
            }

            run.EndTimer(utcNow);
            run.Status = CurrentDungeonStatus.Done;
            completed++;
        }

        return completed;
    }

    private bool TryAddClusterToExistingDungeon(
        CurrentDungeonMapType mapType,
        Guid? currentGuid,
        Guid? lastGuid,
        out MutableDungeonRun? dungeon)
    {
        dungeon = null;
        if (StartsNewDungeonRun(mapType))
        {
            return false;
        }

        var lastRun = GetDungeon(lastGuid);
        if (lastRun is null || lastRun.MapType != mapType)
        {
            return false;
        }

        if (currentGuid is null
            || lastGuid is null
            || _runs.Any(x => x.GuidList.Contains(currentGuid.Value)))
        {
            return false;
        }

        var target = _runs.FirstOrDefault(x =>
            x.GuidList.Contains(lastGuid.Value));
        if (target is null)
        {
            return false;
        }

        target.GuidList.Add(currentGuid.Value);
        dungeon = target;
        return true;
    }

    private static bool StartsNewDungeonRun(CurrentDungeonMapType mapType)
    {
        return mapType is CurrentDungeonMapType.CorruptedDungeon
            or CurrentDungeonMapType.HellGate
            or CurrentDungeonMapType.Mists
            or CurrentDungeonMapType.MistsDungeon
            or CurrentDungeonMapType.DragonArea
            or CurrentDungeonMapType.StaticDungeon;
    }

    private static Guid? GetDungeonTrackingGuid(
        CurrentDungeonMapType mapType,
        Guid? mapGuid,
        Guid? staticOverride)
    {
        return mapType == CurrentDungeonMapType.StaticDungeon
            ? staticOverride ?? Guid.NewGuid()
            : mapGuid;
    }

    private static bool IsDungeonCluster(
        CurrentDungeonMapType mapType,
        Guid? mapGuid)
    {
        return mapGuid is not null
               && mapType is CurrentDungeonMapType.RandomDungeon
                   or CurrentDungeonMapType.CorruptedDungeon
                   or CurrentDungeonMapType.HellGate
                   or CurrentDungeonMapType.Expedition
                   or CurrentDungeonMapType.Mists
                   or CurrentDungeonMapType.MistsDungeon
                   or CurrentDungeonMapType.AbyssalDepths
                   or CurrentDungeonMapType.DragonArea
                   or CurrentDungeonMapType.StaticDungeon;
    }

    private static MutableDungeonRun? CreateNewDungeon(
        CurrentDungeonClusterTransition transition,
        string mainMapIndex,
        Guid guid,
        MistsCatalog? mistsCatalog)
    {
        switch (transition.MapType)
        {
            case CurrentDungeonMapType.RandomDungeon:
                var mode = CurrentDungeonRules.GetDungeonMode(
                    mainMapIndex,
                    transition.ClusterSourceClusterIndex,
                    transition.ClusterIndex,
                    transition.ClusterUniqueName,
                    transition.ClusterUniqueClusterName);
                var fallbackZoneLootFactor =
                    CurrentDungeonRules.GetDungeonZoneLootFactor(
                        transition.WorldMapDataType);
                return new MutableDungeonRun(
                    guid,
                    transition.MapType,
                    mode,
                    mainMapIndex,
                    transition.UtcNow)
                {
                    MobHitPointsFactor = fallbackZoneLootFactor > 0d
                        ? CurrentDungeonRules.GetDungeonMobHitPointsFactor(
                            transition.WorldMapDataType)
                        : 1d,
                    ZoneLootFactor = fallbackZoneLootFactor
                };
            case CurrentDungeonMapType.CorruptedDungeon:
                return new MutableDungeonRun(
                    guid,
                    transition.MapType,
                    CurrentDungeonMode.Corrupted,
                    mainMapIndex,
                    transition.UtcNow)
                {
                    Faction = CurrentDungeonFaction.Corrupted
                };
            case CurrentDungeonMapType.HellGate:
                return new MutableDungeonRun(
                    guid,
                    transition.MapType,
                    CurrentDungeonMode.HellGate,
                    mainMapIndex,
                    transition.UtcNow)
                {
                    Faction = CurrentDungeonFaction.HellGate
                };
            case CurrentDungeonMapType.Expedition:
                return new MutableDungeonRun(
                    guid,
                    transition.MapType,
                    CurrentDungeonMode.Expedition,
                    mainMapIndex,
                    transition.UtcNow);
            case CurrentDungeonMapType.Mists:
                var rawMistsTier = mistsCatalog?.GetTier(
                    transition.WorldMapDataType) ?? 0;
                var mistsTier = rawMistsTier is >= 1 and <= 8
                    ? (CurrentDungeonTier)rawMistsTier
                    : CurrentDungeonTier.Unknown;
                return new MutableDungeonRun(
                    guid,
                    transition.MapType,
                    CurrentDungeonMode.Mists,
                    mainMapIndex,
                    transition.UtcNow)
                {
                    Faction = CurrentDungeonFaction.Mists,
                    MistsRarity = transition.ClusterMistsRarity,
                    Tier = mistsTier
                };
            case CurrentDungeonMapType.MistsDungeon:
                return new MutableDungeonRun(
                    guid,
                    transition.MapType,
                    CurrentDungeonMode.MistsDungeon,
                    mainMapIndex,
                    transition.UtcNow)
                {
                    Faction = CurrentDungeonFaction.MistsDungeon,
                    Tier = transition.MistsDungeonTier
                };
            case CurrentDungeonMapType.AbyssalDepths:
                return new MutableDungeonRun(
                    guid,
                    transition.MapType,
                    CurrentDungeonMode.AbyssalDepths,
                    mainMapIndex,
                    transition.UtcNow)
                {
                    Faction = CurrentDungeonFaction.AbyssalDepths
                };
            case CurrentDungeonMapType.DragonArea:
                return new MutableDungeonRun(
                    guid,
                    transition.MapType,
                    CurrentDungeonMode.DragonArea,
                    mainMapIndex,
                    transition.UtcNow)
                {
                    Faction = CurrentDungeonFaction.DragonArea
                };
            case CurrentDungeonMapType.StaticDungeon:
                var faction = CurrentDungeonRules.GetFaction(
                    transition.ClusterIndex,
                    transition.ClusterFile,
                    transition.ClusterUniqueName);
                return new MutableDungeonRun(
                    guid,
                    transition.MapType,
                    CurrentDungeonMode.StaticDungeon,
                    mainMapIndex,
                    transition.UtcNow)
                {
                    Faction = faction,
                    Tier = transition.ClusterTier
                };
            default:
                return null;
        }
    }

    private void UpdateCurrentDungeonFromEntrance(
        MutableDungeonRun run,
        string sourceClusterIndex,
        CurrentDungeonWorldPosition? sourceExitPosition)
    {
        if (run.MapType is not (CurrentDungeonMapType.RandomDungeon
            or CurrentDungeonMapType.Mists
            or CurrentDungeonMapType.DragonArea))
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(sourceClusterIndex))
        {
            return;
        }

        var exit = FindDiscoveredExit(
            sourceClusterIndex,
            sourceExitPosition,
            run.MapType);
        _selectedExitObjectId = null;
        if (exit is null)
        {
            return;
        }

        switch (run.MapType)
        {
            case CurrentDungeonMapType.RandomDungeon:
                var exitZoneLootFactor =
                    CurrentDungeonRules.GetDungeonZoneLootFactor(
                        exit.DungeonType);
                if (exitZoneLootFactor > 0d)
                {
                    run.MobHitPointsFactor =
                        CurrentDungeonRules.GetDungeonMobHitPointsFactor(
                            exit.DungeonType);
                    run.ZoneLootFactor = exitZoneLootFactor;
                }
                run.TrySetTierFromEntrance(
                    CurrentDungeonRules.GetDungeonTierFromExit(
                        exit.UniqueName));
                var mode = CurrentDungeonRules.GetRandomDungeonModeFromExit(
                    exit.UniqueName);
                if (mode != CurrentDungeonMode.Unknown)
                {
                    run.Mode = mode;
                }

                var faction = CurrentDungeonRules.GetFaction(exit.UniqueName);
                if (faction != CurrentDungeonFaction.Unknown)
                {
                    run.Faction = faction;
                }

                if (exit.HasVisibleLevel)
                {
                    run.TrySetLevelFromEntrance(exit.Level);
                }

                break;
            case CurrentDungeonMapType.Mists:
                if (exit.ResolvedMistsType != CurrentDungeonMistsType.Unknown)
                {
                    run.MistsType = exit.ResolvedMistsType;
                }

                if (exit.ResolvedMistsRarity
                    != CurrentDungeonMistsRarity.Unknown)
                {
                    run.MistsRarity = exit.ResolvedMistsRarity;
                }

                break;
            case CurrentDungeonMapType.DragonArea:
                if (exit.ResolvedDragonAreaPortalSize
                    != CurrentDungeonDragonAreaPortalSize.Unknown)
                {
                    run.DragonAreaPortalSize =
                        exit.ResolvedDragonAreaPortalSize;
                }

                break;
        }
    }

    private CurrentDungeonExitInfo? FindDiscoveredExit(
        string sourceClusterIndex,
        CurrentDungeonWorldPosition? worldPosition,
        CurrentDungeonMapType mapType)
    {
        if (_selectedExitObjectId is { } selectedId)
        {
            var selected = _discoveredExits.FirstOrDefault(x =>
                x.ObjectId == selectedId
                && x.SourceClusterIndex == sourceClusterIndex
                && IsCompatibleExit(x, mapType));
            if (selected is not null)
            {
                return selected;
            }
        }

        if (worldPosition is not { } sourcePosition)
        {
            return null;
        }

        CurrentDungeonExitInfo? closest = null;
        var closestDistanceSquared = MaxDungeonExitAssociationDistanceSquared;

        foreach (var exit in _discoveredExits)
        {
            if (exit.SourceClusterIndex != sourceClusterIndex
                || exit.SourceExitPosition is not { } exitPosition
                || !IsCompatibleExit(exit, mapType))
            {
                continue;
            }

            var dx = sourcePosition.X - exitPosition.X;
            var dy = sourcePosition.Y - exitPosition.Y;
            var distSq = dx * dx + dy * dy;
            if (distSq > closestDistanceSquared)
            {
                continue;
            }

            closest = exit;
            closestDistanceSquared = distSq;
        }

        return closest;
    }

    private static bool IsCompatibleExit(
        CurrentDungeonExitInfo exit,
        CurrentDungeonMapType mapType)
    {
        var isMistsExit = exit.UniqueName.StartsWith(
            "MISTS_",
            StringComparison.Ordinal);
        var isDragonAreaExit =
            exit.ResolvedDragonAreaPortalSize
            != CurrentDungeonDragonAreaPortalSize.Unknown;
        return mapType switch
        {
            CurrentDungeonMapType.Mists => isMistsExit,
            CurrentDungeonMapType.DragonArea => isDragonAreaExit,
            CurrentDungeonMapType.RandomDungeon =>
                !isMistsExit && !isDragonAreaExit,
            _ => false
        };
    }

    private void CacheAbyssalDepthsChestRarity(
        int id,
        CurrentDungeonTreasureRarity rarity)
    {
        if (id <= 0 || rarity == CurrentDungeonTreasureRarity.Unknown)
        {
            return;
        }

        if (_pendingAbyssalChests.TryGetValue(id, out var pending))
        {
            _pendingAbyssalChests[id] = pending with { Rarity = rarity };
        }
        else
        {
            _pendingAbyssalChests[id] = new PendingAbyssalChest(
                AbyssalDepthsRewardChestName,
                rarity);
        }
    }

    private bool IsLocalPlayerCurrentContainerLoot(
        Guid containerGuid,
        Guid userInteractGuid,
        Guid? localUserInteractGuid)
    {
        return localUserInteractGuid == userInteractGuid
               && _currentItemContainer?.ContainerGuid == containerGuid;
    }

    private LootSourceEntry GetCurrentLootSource()
    {
        if (_currentItemContainer?.ObjectId is { } objectId
            && _lootSources.TryGetValue(objectId, out var source))
        {
            return source;
        }

        return LootSourceEntry.Unknown;
    }

    private bool AddLocalPlayerLootedItem(
        CurrentDungeonDiscoveredItem discoveredItem,
        LootSourceEntry source,
        Func<int, string> resolveUniqueItemName)
    {
        var run = GetDungeon(_currentGuid);
        if (run is null)
        {
            return false;
        }

        var uniqueItemName = resolveUniqueItemName(discoveredItem.ItemIndex)
                             ?? string.Empty;
        if (uniqueItemName.Contains("SILVERBAG", StringComparison.Ordinal))
        {
            return false;
        }

        run.Loot.Add(new CurrentDungeonLootRecord(
            uniqueItemName,
            discoveredItem.UtcDiscoveryTime,
            discoveredItem.Quantity,
            discoveredItem.EstimatedMarketValueInternal,
            source.ObjectId,
            source.Name,
            source.Type));
        return true;
    }

    private bool ExistDungeon(Guid? mapGuid)
    {
        return mapGuid is not null
               && _runs.Any(x => x.GuidList.Contains(mapGuid.Value));
    }

    private MutableDungeonRun? GetDungeon(Guid? guid)
    {
        return !IsTrackingActive || guid is null
            ? null
            : _runs.FirstOrDefault(x => x.GuidList.Contains(guid.Value));
    }

    private MutableDungeonRun? GetActiveDungeon(Guid? guid)
    {
        return guid is null
            ? null
            : _runs.FirstOrDefault(x =>
                x.GuidList.Contains(guid.Value)
                && x.Status == CurrentDungeonStatus.Active);
    }

    private static void RequireUtc(DateTime utcNow)
    {
        if (utcNow.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException(
                "CurrentDungeonSessionHost requires an explicit UTC clock.",
                nameof(utcNow));
        }
    }

    private readonly record struct LootSourceEntry(
        long ObjectId,
        string Name,
        CurrentDungeonLootSourceType Type)
    {
        public static LootSourceEntry Unknown { get; } =
            new(0, string.Empty, CurrentDungeonLootSourceType.Unknown);
    }

    private readonly record struct PendingAbyssalChest(
        string UniqueName,
        CurrentDungeonTreasureRarity Rarity);

    private sealed class MutableInterval(DateTime startUtc)
    {
        public DateTime StartUtc { get; } = startUtc;
        public DateTime? EndUtc { get; set; }
    }

    private sealed class MutableDungeonEvent(
        int id,
        string uniqueName,
        CurrentDungeonTreasureRarity rarity)
    {
        public int Id { get; } = id;
        public DateTime OpenedUtc { get; set; }
        public bool IsBossChest { get; } =
            CurrentDungeonRules.IsBossChest(uniqueName);
        public bool IsChestOpen { get; set; }
        public CurrentDungeonTreasureRarity Rarity { get; set; } = rarity;
        public CurrentDungeonChestStatus Status { get; set; } =
            CurrentDungeonChestStatus.Close;
        public CurrentDungeonEventType Type { get; } =
            CurrentDungeonRules.GetDungeonEventType(uniqueName);
        public string UniqueName { get; } = uniqueName;
        public CurrentDungeonShrineType ShrineType { get; } =
            CurrentDungeonRules.GetShrineType(uniqueName);
        public CurrentDungeonShrineBuff ShrineBuff { get; } =
            CurrentDungeonRules.GetShrineBuff(uniqueName);

        public static MutableDungeonEvent FromRecord(
            CurrentDungeonEventRecord record)
        {
            return new MutableDungeonEvent(
                record.Id,
                record.UniqueName,
                record.Rarity)
            {
                OpenedUtc = record.OpenedUtc,
                IsChestOpen = record.IsChestOpen,
                Status = record.Status
            };
        }

        public CurrentDungeonEventRecord ToRecord()
        {
            return new CurrentDungeonEventRecord(
                Id,
                OpenedUtc,
                IsBossChest,
                IsChestOpen,
                Rarity,
                Status,
                Type,
                UniqueName,
                ShrineType,
                ShrineBuff);
        }
    }

    private sealed class MutableCheckPoint(
        int id,
        CurrentDungeonCheckPointStatus status)
    {
        public int Id { get; } = id;
        public CurrentDungeonCheckPointStatus Status { get; set; } = status;
    }

    private sealed class MutableDungeonRun
    {
        private readonly List<MutableInterval> _intervals = [];

        public MutableDungeonRun(
            Guid guid,
            CurrentDungeonMapType mapType,
            CurrentDungeonMode mode,
            string mainMapIndex,
            DateTime enteredUtc)
        {
            GuidList.Add(guid);
            MapType = mapType;
            Mode = mode;
            MainMapIndex = mainMapIndex ?? string.Empty;
            EnterDungeonFirstTimeUtc = enteredUtc;
            Status = CurrentDungeonStatus.Active;
            AddTimer(enteredUtc);
        }

        private MutableDungeonRun()
        {
        }

        public List<Guid> GuidList { get; } = [];
        public CurrentDungeonMapType MapType { get; private init; }
        public CurrentDungeonMode Mode { get; set; }
        public string MainMapIndex { get; private init; } = string.Empty;
        public CurrentDungeonTier Tier { get; set; } =
            CurrentDungeonTier.Unknown;
        public int Level { get; private set; } = -1;
        public bool IsLevelLockedFromEntrance { get; private set; }
        public bool IsLevelLockedFromLootFactor { get; private set; }
        public bool IsTierLockedFromEntrance { get; private set; }
        public double MobHitPointsFactor { get; set; } = 1d;
        public double ZoneLootFactor { get; set; }
        public CurrentDungeonFaction Faction { get; set; } =
            CurrentDungeonFaction.Unknown;
        public CurrentDungeonCityFaction CityFaction { get; set; } =
            CurrentDungeonCityFaction.Unknown;
        public DateTime EnterDungeonFirstTimeUtc { get; private init; }
        public int TotalRunTimeInSeconds { get; private set; }
        public int PartySize { get; set; } = 1;
        public List<MutableDungeonEvent> Events { get; } = [];
        public List<CurrentDungeonLootRecord> Loot { get; } = [];
        public List<CurrentDungeonCombatEventRecord> CombatEvents { get; } = [];
        public List<MutableCheckPoint> CheckPoints { get; } = [];
        public CurrentDungeonStatus Status { get; set; }
        public double Fame { get; private set; }
        public double ReSpec { get; private set; }
        public double Silver { get; private set; }
        public double Might { get; private set; }
        public double Favor { get; private set; }
        public double BrecilianStanding { get; private set; }
        public double FactionCoins { get; private set; }
        public double FactionStanding { get; private set; }
        public string DiedName { get; private set; } = string.Empty;
        public string KilledBy { get; private set; } = string.Empty;
        public CurrentDungeonKillStatus KillStatus { get; private set; }
        public CurrentDungeonMistsRarity MistsRarity { get; set; }
        public CurrentDungeonMistsType MistsType { get; set; }
        public CurrentDungeonDragonAreaPortalSize DragonAreaPortalSize
        {
            get;
            set;
        }

        public string DungeonHash =>
            $"{EnterDungeonFirstTimeUtc.Ticks}{string.Join(",", GuidList)}";

        public static MutableDungeonRun FromRecord(CurrentDungeonRunRecord run)
        {
            var mutable = new MutableDungeonRun
            {
                MapType = run.MapType,
                Mode = run.Mode,
                MainMapIndex = run.MainMapIndex,
                Tier = run.Tier,
                Level = run.Level,
                Faction = run.Faction,
                CityFaction = run.CityFaction,
                EnterDungeonFirstTimeUtc = run.EnterDungeonFirstTimeUtc,
                TotalRunTimeInSeconds = run.EffectiveRunTimeInSeconds,
                PartySize = run.EffectivePartySize,
                Status = run.Status,
                Fame = run.Fame,
                ReSpec = run.ReSpec,
                Silver = run.Silver,
                Might = run.Might,
                Favor = run.Favor,
                BrecilianStanding = run.BrecilianStanding,
                FactionCoins = run.FactionCoins,
                FactionStanding = run.FactionStanding,
                DiedName = run.DiedName,
                KilledBy = run.KilledBy,
                KillStatus = run.KillStatus,
                MistsRarity = run.MistsRarity,
                MistsType = run.MistsType,
                DragonAreaPortalSize = run.DragonAreaPortalSize
            };
            mutable.GuidList.AddRange(run.GuidList);
            mutable._intervals.Add(new MutableInterval(
                run.EnterDungeonFirstTimeUtc)
            {
                EndUtc = run.EnterDungeonFirstTimeUtc.AddSeconds(
                    run.EffectiveRunTimeInSeconds)
            });
            mutable.Events.AddRange(
                run.Events.Select(MutableDungeonEvent.FromRecord));
            mutable.Loot.AddRange(run.Loot);
            mutable.CombatEvents.AddRange(run.CombatEvents);
            mutable.CheckPoints.AddRange(run.CheckPoints.Select(x =>
                new MutableCheckPoint(x.Id, x.Status)));
            return mutable;
        }

        public void AddTimer(DateTime utcNow)
        {
            var open = _intervals.FirstOrDefault(x => x.EndUtc is null);
            if (open is not null)
            {
                open.EndUtc = utcNow;
                TotalRunTimeInSeconds = ComputeRunTimeInSeconds(utcNow);
                _intervals.Add(new MutableInterval(utcNow));
            }
            else
            {
                _intervals.Add(new MutableInterval(utcNow));
            }
        }

        public void EndTimer(DateTime utcNow)
        {
            var open = _intervals.FirstOrDefault(x => x.EndUtc is null);
            if (open is not null)
            {
                var closedAt = utcNow > open.StartUtc ? utcNow : open.StartUtc;
                open.EndUtc = closedAt;
                TotalRunTimeInSeconds = ComputeRunTimeInSeconds(closedAt);
            }
        }

        public bool AddValue(
            double value,
            CurrentDungeonValueType type,
            CurrentDungeonCityFaction cityFaction,
            DateTime utcNow)
        {
            switch (type)
            {
                case CurrentDungeonValueType.Fame:
                    Fame += value;
                    TotalRunTimeInSeconds = ComputeRunTimeInSeconds(utcNow);
                    return true;
                case CurrentDungeonValueType.ReSpec:
                    ReSpec += value;
                    TotalRunTimeInSeconds = ComputeRunTimeInSeconds(utcNow);
                    return true;
                case CurrentDungeonValueType.Silver:
                    Silver += value;
                    TotalRunTimeInSeconds = ComputeRunTimeInSeconds(utcNow);
                    return true;
                case CurrentDungeonValueType.Might
                    when Mode is not (CurrentDungeonMode.Expedition
                        or CurrentDungeonMode.StaticDungeon):
                    Might += value;
                    return true;
                case CurrentDungeonValueType.Favor
                    when Mode is not (CurrentDungeonMode.Expedition
                        or CurrentDungeonMode.StaticDungeon):
                    Favor += value;
                    return true;
                case CurrentDungeonValueType.BrecilianStanding
                    when Mode == CurrentDungeonMode.Mists:
                    BrecilianStanding += value;
                    return true;
                case CurrentDungeonValueType.FactionCoins
                    when MapType == CurrentDungeonMapType.RandomDungeon
                         && cityFaction != CurrentDungeonCityFaction.Unknown:
                    CityFaction = cityFaction;
                    FactionCoins += value;
                    return true;
                case CurrentDungeonValueType.FactionStanding
                    when MapType == CurrentDungeonMapType.RandomDungeon
                         && cityFaction != CurrentDungeonCityFaction.Unknown:
                    CityFaction = cityFaction;
                    FactionStanding += value;
                    return true;
                default:
                    return false;
            }
        }

        public bool TrySetTierFromEntrance(CurrentDungeonTier tier)
        {
            if (tier == CurrentDungeonTier.Unknown)
            {
                return false;
            }

            IsTierLockedFromEntrance = true;
            if (Tier == tier)
            {
                return false;
            }

            Tier = tier;
            return true;
        }

        public bool TrySetTierFromMob(CurrentDungeonTier tier)
        {
            if (IsTierLockedFromEntrance
                || tier == CurrentDungeonTier.Unknown
                || Tier == tier)
            {
                return false;
            }

            Tier = tier;
            return true;
        }

        public bool TrySetTierMonotonic(CurrentDungeonTier tier)
        {
            if ((int)tier <= (int)Tier)
            {
                return false;
            }

            Tier = tier;
            return true;
        }

        public bool TrySetLevelFromEntrance(int level)
        {
            if (level is < 0 or > 4)
            {
                return false;
            }

            if (level > 0)
            {
                IsLevelLockedFromEntrance = true;
            }

            if (Level == level)
            {
                return false;
            }

            Level = level;
            return true;
        }

        public bool TrySetLevelFromMob(int level)
        {
            if (IsLevelLockedFromEntrance
                || IsLevelLockedFromLootFactor
                || level is < 0 or > 4
                || level <= Level)
            {
                return false;
            }

            Level = level;
            return true;
        }

        public bool TrySetLevelFromLootFactor(int level)
        {
            if (IsLevelLockedFromEntrance
                || level is < 0 or > 4)
            {
                return false;
            }

            IsLevelLockedFromLootFactor = true;
            if (Level == level)
            {
                return false;
            }

            Level = level;
            return true;
        }

        public void AddCombatEvent(
            CurrentDungeonKillStatus status,
            string diedName,
            string killedBy)
        {
            KillStatus = status;
            DiedName = diedName;
            KilledBy = killedBy;
            CombatEvents.Add(new CurrentDungeonCombatEventRecord(
                status,
                diedName,
                killedBy));
        }

        public CurrentDungeonRunRecord ToRecord(DateTime? utcNow)
        {
            var effectiveSeconds = utcNow.HasValue
                ? Math.Max(TotalRunTimeInSeconds, ComputeRunTimeInSeconds(utcNow.Value))
                : TotalRunTimeInSeconds;
            return new CurrentDungeonRunRecord
            {
                Mode = Mode,
                MapType = MapType,
                MainMapIndex = MainMapIndex,
                GuidList = GuidList.ToArray(),
                Tier = Tier,
                Level = Level,
                Faction = Faction,
                CityFaction = CityFaction,
                EnterDungeonFirstTimeUtc = EnterDungeonFirstTimeUtc,
                TotalRunTimeInSeconds = effectiveSeconds,
                PartySize = Math.Max(1, PartySize),
                Events = Events.Select(x => x.ToRecord()).ToArray(),
                Loot = Loot.ToArray(),
                CombatEvents = CombatEvents.ToArray(),
                Status = Status,
                Fame = Fame,
                ReSpec = ReSpec,
                Silver = Silver,
                Might = Might,
                Favor = Favor,
                BrecilianStanding = BrecilianStanding,
                FactionCoins = FactionCoins,
                FactionStanding = FactionStanding,
                DiedName = DiedName,
                KilledBy = KilledBy,
                KillStatus = KillStatus,
                MistsRarity = MistsRarity,
                MistsType = MistsType,
                DragonAreaPortalSize = DragonAreaPortalSize,
                CheckPoints = CheckPoints.Select(x =>
                    new CurrentDungeonCheckPointRecord(x.Id, x.Status)).ToArray()
            };
        }

        private int ComputeRunTimeInSeconds(DateTime utcNow)
        {
            var total = 0;
            foreach (var interval in _intervals)
            {
                if (interval.EndUtc is { } ended)
                {
                    total += (int)(ended - interval.StartUtc).TotalSeconds;
                }
                else
                {
                    total += (int)(utcNow - interval.StartUtc).TotalSeconds;
                }
            }

            return Math.Max(0, total);
        }
    }
}

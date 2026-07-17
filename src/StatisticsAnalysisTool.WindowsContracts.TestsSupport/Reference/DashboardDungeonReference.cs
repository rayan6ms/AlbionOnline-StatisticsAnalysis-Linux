// Frozen upstream v10.0.3 DungeonController method bodies. Neutral models replace platform hosts.
using StatisticsAnalysisTool.Cluster;
using StatisticsAnalysisTool.Dungeon;
using StatisticsAnalysisTool.Enumerations;
using StatisticsAnalysisTool.Models.NetworkModel;
namespace StatisticsAnalysisTool.WindowsContracts.TestsSupport;

public sealed partial class DashboardDungeonReference
{
    public async Task AddDungeonAsync(MapType mapType, Guid? mapGuid, string sourceClusterIndex, WorldPosition? sourceExitPosition)
    {
        if (!IsTrackingActive || !trackingController.IsTrackingAllowedByMainCharacter())
        {
            return;
        }

        var dungeonGuid = GetDungeonTrackingGuid(mapType, mapGuid);
        _currentGuid = dungeonGuid;

        if (IsDungeonCluster(mapType, dungeonGuid))
        {
            if (TryAddClusterToExistingDungeon(mapType, dungeonGuid, _lastMapGuid, out var currentDungeon))
            {
                currentDungeon.AddTimer(DateTime.UtcNow);
            }
            else if (StartsNewDungeonRun(mapType) || !ExistDungeon(_currentGuid))
            {
                await AddNewDungeonAsync(mapType, dungeonGuid, sourceClusterIndex, sourceExitPosition);
            }
            else if (GetDungeon(_currentGuid) is { Status: not DungeonStatus.Active } existingDungeon)
            {
                existingDungeon.Status = DungeonStatus.Active;
                existingDungeon.AddTimer(DateTime.UtcNow);
            }
        }
        else if (ExistDungeon(_lastMapGuid))
        {
            ClearRandomDungeonExits();
            await CompleteActiveDungeonsAsync();
        }

        _lastMapGuid = dungeonGuid;
    }

    private bool TryAddClusterToExistingDungeon(MapType mapType, Guid? currentGuid, Guid? lastGuid, out DungeonBaseFragment dungeon)
    {
        dungeon = null;
        if (StartsNewDungeonRun(mapType))
        {
            return false;
        }

        var lastDungeon = GetDungeon(lastGuid);
        if (lastDungeon?.MapType != mapType)
        {
            return false;
        }

        return AddClusterToExistDungeon(currentGuid, lastGuid, out dungeon);
    }

    private static bool StartsNewDungeonRun(MapType mapType)
    {
        return mapType is MapType.CorruptedDungeon
            or MapType.HellGate
            or MapType.Mists
            or MapType.MistsDungeon
            or MapType.DragonArea
            or MapType.StaticDungeon;
    }

    private static Guid? GetDungeonTrackingGuid(MapType mapType, Guid? mapGuid)
    {
        return mapType == MapType.StaticDungeon ? Guid.NewGuid() : mapGuid;
    }

    private bool AddClusterToExistDungeon(Guid? currentGuid, Guid? lastGuid, out DungeonBaseFragment dungeon)
    {
        if (currentGuid != null && lastGuid != null && mainWindowViewModel.DungeonBindings.Dungeons?.Any(x => x.GuidList.Contains((Guid) currentGuid)) != true)
        {
            var dun = mainWindowViewModel.DungeonBindings.Dungeons?.FirstOrDefault(x => x.GuidList.Contains((Guid) lastGuid));
            dun?.GuidList.Add((Guid) currentGuid);

            dungeon = dun;

            return mainWindowViewModel.DungeonBindings.Dungeons?.Any(x => x.GuidList.Contains((Guid) currentGuid)) ?? false;
        }

        dungeon = null;
        return false;
    }

    public DungeonMode GetCurrentDungeonMode()
    {
        var dungeons = mainWindowViewModel.DungeonBindings.Dungeons;
        if (dungeons is null || _currentGuid is null)
        {
            return DungeonMode.Unknown;
        }

        lock (dungeons)
        {
            var currentDungeon = dungeons.FirstOrDefault(x =>
                x.GuidList.Contains(_currentGuid.Value)
                && x.Status == DungeonStatus.Active);
            return currentDungeon?.Mode ?? DungeonMode.Unknown;
        }
    }

    private DungeonBaseFragment GetDungeon(Guid? guid)
    {
        return !IsTrackingActive || guid == null ? null : mainWindowViewModel.DungeonBindings.Dungeons.FirstOrDefault(x => x.GuidList.Contains((Guid) guid));
    }

    private bool ExistDungeon(Guid? mapGuid)
    {
        return mapGuid != null && mainWindowViewModel.DungeonBindings.Dungeons.Any(x => x.GuidList.Contains((Guid) mapGuid));
    }

    private static bool IsDungeonCluster(MapType mapType, Guid? mapGuid)
    {
        return mapGuid != null && mapType is MapType.RandomDungeon or MapType.CorruptedDungeon or MapType.HellGate or MapType.Expedition or MapType.Mists or MapType.MistsDungeon or MapType.AbyssalDepths or MapType.DragonArea or MapType.StaticDungeon;
    }

    public void AddRandomDungeonExit(RandomDungeonExitInfo exitInfo)
    {
        if (exitInfo is null || exitInfo.ObjectId <= 0 || exitInfo.SourceClusterIndex == null)
        {
            return;
        }

        lock (_discoveredRandomDungeonExits)
        {
            if (_discoveredRandomDungeonExits.Any(x => x.ObjectId == exitInfo.ObjectId))
            {
                return;
            }

            _discoveredRandomDungeonExits.Add(exitInfo);
        }
    }

    public void SelectRandomDungeonExit(int objectId)
    {
        lock (_discoveredRandomDungeonExits)
        {
            _selectedRandomDungeonExitObjectId = _discoveredRandomDungeonExits.Any(x => x.ObjectId == objectId) ? objectId : null;
        }
    }

    private RandomDungeonExitInfo FindDiscoveredRandomDungeonExit(string sourceClusterIndex, WorldPosition? worldPosition, DungeonBaseFragment dungeon)
    {
        if (_selectedRandomDungeonExitObjectId is { } selectedObjectId)
        {
            var selectedExit = _discoveredRandomDungeonExits.FirstOrDefault(x => x.ObjectId == selectedObjectId && x.SourceClusterIndex == sourceClusterIndex && IsCompatibleExit(x, dungeon));
            if (selectedExit is not null)
            {
                return selectedExit;
            }
        }

        if (worldPosition is not { } sourceWorldPosition)
        {
            return null;
        }

        RandomDungeonExitInfo closestExit = null;
        var closestDistanceSquared = MaxDungeonExitAssociationDistanceSquared;

        foreach (var exit in _discoveredRandomDungeonExits)
        {
            if (exit.SourceClusterIndex != sourceClusterIndex
                || exit.SourceExitPosition is not { } sourceExitPosition
                || !IsCompatibleExit(exit, dungeon))
            {
                continue;
            }

            var distanceSquared = GetDistanceSquared(sourceWorldPosition, sourceExitPosition);
            if (distanceSquared > closestDistanceSquared)
            {
                continue;
            }

            closestExit = exit;
            closestDistanceSquared = distanceSquared;
        }

        return closestExit;
    }

    private static bool IsCompatibleExit(RandomDungeonExitInfo exit, DungeonBaseFragment dungeon)
    {
        var isMistsExit = exit.UniqueName.StartsWith("MISTS_", StringComparison.Ordinal);
        var isDragonAreaExit = exit.ResolvedDragonAreaPortalSize != DragonAreaPortalSize.Unknown;
        return dungeon switch
        {
            MistsFragment => isMistsExit,
            DragonAreaFragment => isDragonAreaExit,
            RandomDungeonFragment => !isMistsExit && !isDragonAreaExit,
            _ => false
        };
    }

    private static float GetDistanceSquared(WorldPosition first, WorldPosition second)
    {
        var deltaX = first.X - second.X;
        var deltaY = first.Y - second.Y;
        return deltaX * deltaX + deltaY * deltaY;
    }

    public void ClearRandomDungeonExits()
    {
        lock (_discoveredRandomDungeonExits)
        {
            _discoveredRandomDungeonExits.Clear();
            _selectedRandomDungeonExitObjectId = null;
        }
    }

    private static void UpdateRandomDungeonFromEntrance(RandomDungeonFragment dungeon, RandomDungeonExitInfo exit)
    {
        dungeon.MobHitPointsFactor = DungeonData.GetDungeonMobHitPointsFactor(exit.DungeonType);
        dungeon.ZoneLootFactor = DungeonData.GetDungeonZoneLootFactor(exit.DungeonType);
        dungeon.TrySetTierFromEntrance(DungeonData.GetDungeonTierFromExit(exit.UniqueName));

        var dungeonMode = DungeonData.GetRandomDungeonModeFromExit(exit.UniqueName);
        if (dungeonMode != DungeonMode.Unknown)
        {
            dungeon.Mode = dungeonMode;
        }

        var faction = DungeonData.GetFaction(exit.UniqueName);
        if (faction != Faction.Unknown)
        {
            dungeon.Faction = faction;
        }

        if (exit.HasVisibleLevel)
        {
            dungeon.TrySetLevelFromEntrance(exit.Level);
        }
    }
}

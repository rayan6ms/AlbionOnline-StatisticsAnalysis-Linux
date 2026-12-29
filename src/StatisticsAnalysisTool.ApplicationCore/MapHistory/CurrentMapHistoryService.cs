using StatisticsAnalysisTool.ApplicationCore.Dungeons;

namespace StatisticsAnalysisTool.ApplicationCore.MapHistory;

public static class CurrentClusterRules
{
    public static CurrentDungeonTier ResolveTierFromFile(string? file)
    {
        if (string.IsNullOrEmpty(file))
        {
            return CurrentDungeonTier.Unknown;
        }

        if (file.Contains("_T1_", StringComparison.Ordinal)) return CurrentDungeonTier.T1;
        if (file.Contains("_T2_", StringComparison.Ordinal)) return CurrentDungeonTier.T2;
        if (file.Contains("_T3_", StringComparison.Ordinal)) return CurrentDungeonTier.T3;
        if (file.Contains("_T4_", StringComparison.Ordinal)) return CurrentDungeonTier.T4;
        if (file.Contains("_T5_", StringComparison.Ordinal)) return CurrentDungeonTier.T5;
        if (file.Contains("_T6_", StringComparison.Ordinal)) return CurrentDungeonTier.T6;
        if (file.Contains("_T7_", StringComparison.Ordinal)) return CurrentDungeonTier.T7;
        if (file.Contains("_T8_", StringComparison.Ordinal)) return CurrentDungeonTier.T8;
        return CurrentDungeonTier.Unknown;
    }

    public static bool IsAvalonTunnelType(string? worldJsonType)
    {
        if (string.IsNullOrEmpty(worldJsonType))
        {
            return false;
        }

        var upper = worldJsonType.ToUpperInvariant();
        return upper.Contains("TUNNEL_BLACK_LOW", StringComparison.Ordinal)
               || upper.Contains("TUNNEL_BLACK_MEDIUM", StringComparison.Ordinal)
               || upper.Contains("TUNNEL_BLACK_HIGH", StringComparison.Ordinal)
               || upper.Contains("TUNNEL_LOW", StringComparison.Ordinal)
               || upper.Contains("TUNNEL_MEDIUM", StringComparison.Ordinal)
               || upper.Contains("TUNNEL_HIGH", StringComparison.Ordinal)
               || upper.Contains("TUNNEL_DEEP", StringComparison.Ordinal)
               || upper.Contains("TUNNEL_ROYAL", StringComparison.Ordinal)
               || upper.Contains("TUNNEL_HIDEOUT", StringComparison.Ordinal);
    }

    public static CurrentClusterMode ResolveClusterMode(string? worldJsonType)
    {
        if (string.IsNullOrEmpty(worldJsonType))
        {
            return CurrentClusterMode.Unknown;
        }

        if (IsAvalonTunnelType(worldJsonType))
        {
            return CurrentClusterMode.AvalonTunnel;
        }

        var upper = worldJsonType.ToUpperInvariant();
        if (upper.Contains("SAFEAREA", StringComparison.Ordinal)
            || upper.Equals("HIDEOUT", StringComparison.Ordinal)
            || upper.Contains("PLAYERCITY", StringComparison.Ordinal))
        {
            return CurrentClusterMode.SafeArea;
        }

        if (upper.Contains("ISLAND", StringComparison.Ordinal)) return CurrentClusterMode.Island;
        if (upper.Contains("YELLOW", StringComparison.Ordinal)) return CurrentClusterMode.Yellow;
        if (upper.Contains("RED", StringComparison.Ordinal)) return CurrentClusterMode.Red;
        if (upper.Contains("BLACK", StringComparison.Ordinal)) return CurrentClusterMode.Black;
        if (upper.Contains("MISTS", StringComparison.Ordinal)) return CurrentClusterMode.Mists;
        return CurrentClusterMode.Unknown;
    }

    public static CurrentAvalonTunnelType ResolveAvalonTunnelType(string? worldJsonType)
    {
        if (string.IsNullOrEmpty(worldJsonType))
        {
            return CurrentAvalonTunnelType.Unknown;
        }

        var upper = worldJsonType.ToUpperInvariant();
        if (upper.Contains("TUNNEL_BLACK_LOW", StringComparison.Ordinal)) return CurrentAvalonTunnelType.TunnelBlackLow;
        if (upper.Contains("TUNNEL_BLACK_MEDIUM", StringComparison.Ordinal)) return CurrentAvalonTunnelType.TunnelBlackMedium;
        if (upper.Contains("TUNNEL_BLACK_HIGH", StringComparison.Ordinal)) return CurrentAvalonTunnelType.TunnelBlackHigh;
        if (upper.Contains("TUNNEL_LOW", StringComparison.Ordinal)) return CurrentAvalonTunnelType.TunnelLow;
        if (upper.Contains("TUNNEL_MEDIUM", StringComparison.Ordinal)) return CurrentAvalonTunnelType.TunnelMedium;
        if (upper.Contains("TUNNEL_HIGH", StringComparison.Ordinal)) return CurrentAvalonTunnelType.TunnelHigh;
        if (upper.Contains("TUNNEL_DEEP", StringComparison.Ordinal)) return CurrentAvalonTunnelType.TunnelDeep;
        if (upper.Contains("TUNNEL_ROYAL", StringComparison.Ordinal)) return CurrentAvalonTunnelType.TunnelRoyal;
        if (upper.Contains("TUNNEL_HIDEOUT", StringComparison.Ordinal)) return CurrentAvalonTunnelType.TunnelHideout;
        return CurrentAvalonTunnelType.Unknown;
    }

    public static CurrentDungeonMistsRarity ResolveMistsRarity(byte[]? dungeonInformation)
    {
        if (dungeonInformation is not { Length: > 0 })
        {
            return CurrentDungeonMistsRarity.Unknown;
        }

        return CurrentDungeonRules.ResolveMistsRarity(dungeonInformation[^1]);
    }

    public static bool IsInstancedMapType(CurrentDungeonMapType mapType) =>
        mapType is CurrentDungeonMapType.RandomDungeon
            or CurrentDungeonMapType.CorruptedDungeon
            or CurrentDungeonMapType.Expedition
            or CurrentDungeonMapType.HellGate
            or CurrentDungeonMapType.Mists
            or CurrentDungeonMapType.MistsDungeon
            or CurrentDungeonMapType.AbyssalDepths
            or CurrentDungeonMapType.DragonArea;

    public static string DefaultClusterModeLabel(CurrentClusterMode mode) => mode switch
    {
        CurrentClusterMode.Island => "Island",
        CurrentClusterMode.AvalonTunnel => "Avalon Road",
        CurrentClusterMode.Black => "Black Zone",
        CurrentClusterMode.Red => "Red Zone",
        CurrentClusterMode.Yellow => "Yellow Zone",
        CurrentClusterMode.SafeArea => "Safe Area",
        CurrentClusterMode.Mists => "Mists",
        CurrentClusterMode.Unknown => "Unknown Zone",
        _ => string.Empty
    };

    public static string DefaultMapTypeLabel(CurrentDungeonMapType mapType) => mapType switch
    {
        CurrentDungeonMapType.RandomDungeon => "Dungeon",
        CurrentDungeonMapType.HellGate => "HellGate",
        CurrentDungeonMapType.CorruptedDungeon => "Corrupted Dungeon",
        CurrentDungeonMapType.Island => "Island",
        CurrentDungeonMapType.Hideout => "Hideout",
        CurrentDungeonMapType.Expedition => "Expedition",
        CurrentDungeonMapType.Arena => "Arena",
        CurrentDungeonMapType.MistsDungeon => "Mists Dungeon",
        CurrentDungeonMapType.Mists => "Mists",
        CurrentDungeonMapType.AbyssalDepths => "Abyssal Depths",
        CurrentDungeonMapType.DragonArea => "Ancient Lands",
        CurrentDungeonMapType.StaticDungeon => "Static Dungeon",
        _ => string.Empty
    };

    public static void PopulateHistoryStrings(
        CurrentClusterHistoryEntry entry,
        CurrentMapHistoryLocalization? localization = null)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var clusterModeLabel = localization?.ClusterModeLabel ?? DefaultClusterModeLabel;

        if (entry.MapType == CurrentDungeonMapType.StaticDungeon)
        {
            entry.ClusterHistoryString1 = entry.MapTypeString;
            entry.ClusterHistoryString2 = entry.UniqueName;
            entry.ClusterHistoryString3 = string.Empty;
            return;
        }

        if (entry.ClusterMode is CurrentClusterMode.Black
                or CurrentClusterMode.Red
                or CurrentClusterMode.Yellow
                or CurrentClusterMode.SafeArea
            && entry.MapType == CurrentDungeonMapType.Unknown)
        {
            entry.ClusterHistoryString1 = clusterModeLabel(entry.ClusterMode);
            entry.ClusterHistoryString2 = entry.UniqueName;
            entry.ClusterHistoryString3 = string.Empty;
            return;
        }

        if (IsInstancedMapType(entry.MapType))
        {
            entry.ClusterHistoryString1 = entry.MapTypeString;
            entry.ClusterHistoryString2 = entry.MainClusterName;
            entry.ClusterHistoryString3 = string.Empty;
            return;
        }

        if (entry.MapType == CurrentDungeonMapType.Arena)
        {
            entry.ClusterHistoryString1 = entry.MapTypeString;
            entry.ClusterHistoryString2 = string.Empty;
            entry.ClusterHistoryString3 = string.Empty;
            return;
        }

        if (entry.MapType is CurrentDungeonMapType.Island or CurrentDungeonMapType.Hideout)
        {
            entry.ClusterHistoryString1 = clusterModeLabel(entry.ClusterMode);
            entry.ClusterHistoryString2 = entry.InstanceName;
            entry.ClusterHistoryString3 = string.Empty;
            return;
        }

        if (entry.ClusterMode == CurrentClusterMode.AvalonTunnel)
        {
            entry.ClusterHistoryString1 = clusterModeLabel(entry.ClusterMode);
            entry.ClusterHistoryString2 = entry.UniqueName;
            entry.ClusterHistoryString3 = entry.AvalonTunnelType.ToString();
        }
    }
}

public sealed class CurrentMapHistoryService
{
    public const int MaxEnteredCluster = 1000;

    private readonly List<CurrentClusterHistoryEntry> _entries = [];
    private readonly CurrentClusterHistoryEntry _currentCluster = new();
    private string _snapshotLocationBeforeClusterChange = string.Empty;

    public CurrentClusterHistoryEntry CurrentCluster => _currentCluster.Clone();
    public string SnapshotLocationBeforeClusterChange => _snapshotLocationBeforeClusterChange;
    public long PersistenceRevision { get; private set; }
    public IReadOnlyList<CurrentClusterHistoryEntry> Entries =>
        _entries.Select(x => x.Clone()).ToArray();

    public void ChangeClusterInformation(
        CurrentDungeonMapType mapType,
        Guid? mapGuid,
        string? clusterIndex,
        string? instanceName,
        string? worldMapDataType,
        byte[]? dungeonInformation,
        string? mainClusterIndex,
        Func<string, CurrentWorldClusterMetadata?>? resolveWorld = null,
        CurrentMapHistoryLocalization? localization = null,
        DateTime? observedUtc = null)
    {
        var mapTypeLabel = localization?.MapTypeLabel ?? CurrentClusterRules.DefaultMapTypeLabel;
        var index = clusterIndex ?? string.Empty;
        var meta = resolveWorld?.Invoke(index);

        _currentCluster.ClusterInfoFullyAvailable = false;
        _currentCluster.Entered = observedUtc ?? DateTime.UtcNow;
        _currentCluster.Guid = mapGuid;
        _currentCluster.MapType = mapType;
        _currentCluster.Index = index;
        _currentCluster.InstanceName = instanceName ?? string.Empty;
        _currentCluster.WorldMapDataType = worldMapDataType ?? string.Empty;
        _currentCluster.DungeonInformation = dungeonInformation?.ToArray();
        _currentCluster.MistsRarity = CurrentClusterRules.ResolveMistsRarity(dungeonInformation);
        _currentCluster.RandomDungeonTier = CurrentDungeonTier.Unknown;
        _currentCluster.RandomDungeonLevel = -1;
        _currentCluster.SourceClusterIndex = mainClusterIndex ?? string.Empty;
        _currentCluster.WorldJsonType = string.Empty;
        _currentCluster.File = string.Empty;
        _currentCluster.UniqueName = meta?.UniqueName ?? string.Empty;
        _currentCluster.UniqueClusterName =
            meta?.UniqueNameOrDefault ?? instanceName ?? string.Empty;
        _currentCluster.MapTypeString = mapTypeLabel(mapType);
    }

    public CurrentClusterHistoryEntry SetJoinClusterInformation(
        string? index,
        string? sourceClusterIndex,
        Guid? mapGuid,
        CurrentDungeonMapType mapType,
        bool isTrackingAllowed,
        Func<string, CurrentWorldClusterMetadata?>? resolveWorld = null,
        CurrentMapHistoryLocalization? localization = null,
        DateTime? observedUtc = null)
    {
        _snapshotLocationBeforeClusterChange = _currentCluster.MapHistoryClipboardName;

        ApplyJoinToEntry(
            _currentCluster,
            index,
            sourceClusterIndex,
            mapGuid,
            mapType,
            resolveWorld,
            localization);

        _currentCluster.Entered = observedUtc ?? DateTime.UtcNow;
        _currentCluster.ClusterInfoFullyAvailable = true;

        var snapshot = _currentCluster.Clone();
        if (isTrackingAllowed)
        {
            _entries.Insert(0, snapshot.Clone());
            while (_entries.Count > MaxEnteredCluster)
            {
                _entries.RemoveAt(_entries.Count - 1);
            }

            PersistenceRevision++;
        }

        return snapshot;
    }

    public bool UpdateCurrentRandomDungeonInformation(
        CurrentDungeonTier randomDungeonTier,
        int randomDungeonLevel)
    {
        if (_currentCluster.MapType != CurrentDungeonMapType.RandomDungeon)
        {
            return false;
        }

        ApplyRandomDungeonTrackingInfo(_currentCluster, randomDungeonTier, randomDungeonLevel);

        var historyEntry = _entries.FirstOrDefault(x =>
            x.Guid == _currentCluster.Guid
            && x.MapType == CurrentDungeonMapType.RandomDungeon);
        if (historyEntry is not null)
        {
            ApplyRandomDungeonTrackingInfo(historyEntry, randomDungeonTier, randomDungeonLevel);
            PersistenceRevision++;
        }

        return true;
    }

    public bool SetNote(int entryIndex, string? note)
    {
        if (entryIndex < 0 || entryIndex >= _entries.Count)
        {
            return false;
        }

        _entries[entryIndex].MapHistoryNote = note ?? string.Empty;
        PersistenceRevision++;
        return true;
    }

    public bool ToggleSelection(int entryIndex)
    {
        if (entryIndex < 0 || entryIndex >= _entries.Count)
        {
            return false;
        }

        _entries[entryIndex].IsSelectedInMapHistory =
            !_entries[entryIndex].IsSelectedInMapHistory;
        return true;
    }

    public string FormatSelectedForClipboard()
    {
        var selected = _entries
            .Where(x => x.IsSelectedInMapHistory)
            .OrderBy(x => x.Entered)
            .Select(x => x.MapHistoryClipboardText)
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .ToList();

        return selected.Count > 0
            ? string.Join(" -> ", selected)
            : string.Empty;
    }

    public string GetClusterDisplayName(
        CurrentClusterHistoryEntry? entry,
        Func<string, CurrentWorldClusterMetadata?>? resolveWorld = null,
        CurrentMapHistoryLocalization? localization = null)
    {
        if (entry is null)
        {
            return string.Empty;
        }

        var mapTypeLabel = localization?.MapTypeLabel ?? CurrentClusterRules.DefaultMapTypeLabel;
        var currentMapName = resolveWorld?.Invoke(entry.Index)?.UniqueNameOrDefault;
        if (string.IsNullOrEmpty(currentMapName))
        {
            currentMapName = !string.IsNullOrEmpty(entry.UniqueClusterName)
                ? entry.UniqueClusterName
                : mapTypeLabel(entry.MapType);
        }

        var instancePart = !string.IsNullOrEmpty(entry.InstanceName)
            ? $"({entry.InstanceName})"
            : string.Empty;
        return $"{currentMapName} {instancePart}".Trim();
    }

    public bool LoadFromDtos(
        IEnumerable<CurrentClusterInfoDto>? dtos,
        Func<string, CurrentWorldClusterMetadata?>? resolveWorld = null,
        CurrentMapHistoryLocalization? localization = null)
    {
        var source = (dtos ?? []).Where(x => x is not null).ToList();
        var wasTrimmed = source.Count > MaxEnteredCluster;
        var trimmed = source.Take(MaxEnteredCluster);

        _entries.Clear();
        foreach (var dto in trimmed)
        {
            _entries.Add(FromDto(dto, resolveWorld, localization));
        }

        PersistenceRevision++;
        return wasTrimmed;
    }

    public List<CurrentClusterInfoDto> ToDtos()
    {
        return _entries
            .Take(MaxEnteredCluster)
            .Select(x => x.ToDto())
            .ToList();
    }

    public void Clear()
    {
        if (_entries.Count > 0)
        {
            _entries.Clear();
            PersistenceRevision++;
        }
    }

    public static CurrentClusterHistoryEntry FromDto(
        CurrentClusterInfoDto dto,
        Func<string, CurrentWorldClusterMetadata?>? resolveWorld = null,
        CurrentMapHistoryLocalization? localization = null)
    {
        ArgumentNullException.ThrowIfNull(dto);
        var mapTypeLabel = localization?.MapTypeLabel ?? CurrentClusterRules.DefaultMapTypeLabel;
        var entry = new CurrentClusterHistoryEntry
        {
            Entered = dto.Entered,
            MapType = dto.MapType,
            Guid = dto.Guid,
            Index = dto.Index ?? string.Empty,
            InstanceName = dto.InstanceName ?? string.Empty,
            WorldMapDataType = dto.WorldMapDataType ?? string.Empty,
            DungeonInformation = dto.DungeonInformation?.ToArray(),
            MistsRarity = CurrentClusterRules.ResolveMistsRarity(dto.DungeonInformation),
            MistsDungeonTier = dto.MistsDungeonTier,
            SourceClusterIndex = dto.MainClusterIndex ?? string.Empty,
            MapHistoryNote = dto.MapHistoryNote ?? string.Empty,
            MapTypeString = mapTypeLabel(dto.MapType)
        };

        ApplyJoinToEntry(
            entry,
            dto.Index,
            dto.MainClusterIndex,
            dto.Guid,
            dto.MapType,
            resolveWorld,
            localization);
        ApplyRandomDungeonTrackingInfo(entry, dto.RandomDungeonTier, dto.RandomDungeonLevel);
        entry.ClusterInfoFullyAvailable = true;
        return entry;
    }

    private static void ApplyJoinToEntry(
        CurrentClusterHistoryEntry entry,
        string? index,
        string? sourceClusterIndex,
        Guid? mapGuid,
        CurrentDungeonMapType mapType,
        Func<string, CurrentWorldClusterMetadata?>? resolveWorld,
        CurrentMapHistoryLocalization? localization)
    {
        var mapTypeLabel = localization?.MapTypeLabel ?? CurrentClusterRules.DefaultMapTypeLabel;

        if (!string.IsNullOrWhiteSpace(index))
        {
            entry.Index = index;
        }

        if (mapGuid.HasValue)
        {
            entry.Guid = mapGuid;
        }

        var indexMeta = resolveWorld?.Invoke(entry.Index);
        var resolvedMapType = mapType == CurrentDungeonMapType.Unknown
            ? (indexMeta?.MapTypeFromIndex ?? CurrentDungeonMapType.Unknown)
            : mapType;
        if (resolvedMapType != CurrentDungeonMapType.Unknown)
        {
            entry.MapType = resolvedMapType;
        }

        entry.SourceClusterIndex = string.IsNullOrWhiteSpace(sourceClusterIndex)
            ? entry.Index
            : sourceClusterIndex;

        var sourceMeta = resolveWorld?.Invoke(entry.SourceClusterIndex);
        entry.WorldJsonType = indexMeta?.WorldJsonType
                              ?? sourceMeta?.WorldJsonType
                              ?? string.Empty;
        entry.File = indexMeta?.File
                     ?? sourceMeta?.File
                     ?? string.Empty;
        entry.UniqueName = indexMeta?.UniqueName ?? string.Empty;
        entry.UniqueClusterName =
            indexMeta?.UniqueNameOrDefault ?? entry.InstanceName ?? string.Empty;
        entry.MainClusterName = string.IsNullOrWhiteSpace(entry.SourceClusterIndex)
            ? string.Empty
            : (sourceMeta?.UniqueNameOrDefault ?? entry.SourceClusterIndex);
        entry.MapTypeString = mapTypeLabel(entry.MapType);

        entry.Tier = CurrentClusterRules.ResolveTierFromFile(entry.File);
        entry.ClusterMode = CurrentClusterRules.ResolveClusterMode(entry.WorldJsonType);
        entry.AvalonTunnelType = CurrentClusterRules.ResolveAvalonTunnelType(entry.WorldJsonType);
        CurrentClusterRules.PopulateHistoryStrings(entry, localization);
    }

    private static void ApplyRandomDungeonTrackingInfo(
        CurrentClusterHistoryEntry entry,
        CurrentDungeonTier tier,
        int level)
    {
        if (entry.MapType != CurrentDungeonMapType.RandomDungeon)
        {
            return;
        }

        if (tier != CurrentDungeonTier.Unknown)
        {
            entry.RandomDungeonTier = tier;
        }

        if (level >= 0)
        {
            entry.RandomDungeonLevel = level;
        }
    }
}

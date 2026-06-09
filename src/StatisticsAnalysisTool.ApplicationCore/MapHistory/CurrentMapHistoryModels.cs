using StatisticsAnalysisTool.ApplicationCore.Dungeons;

namespace StatisticsAnalysisTool.ApplicationCore.MapHistory;

public enum CurrentClusterMode
{
    Unknown = 0,
    SafeArea = 1,
    Yellow = 2,
    Red = 3,
    Black = 4,
    AvalonTunnel = 5,
    Island = 6,
    Mists = 7
}

public enum CurrentAvalonTunnelType
{
    Unknown = 0,
    TunnelBlackLow = 1,
    TunnelBlackMedium = 2,
    TunnelBlackHigh = 3,
    TunnelLow = 4,
    TunnelMedium = 5,
    TunnelHigh = 6,
    TunnelDeep = 7,
    TunnelRoyal = 8,
    TunnelHideout = 9
}

public sealed class CurrentClusterInfoDto
{
    public DateTime Entered { get; set; }
    public CurrentDungeonMapType MapType { get; set; } = CurrentDungeonMapType.Unknown;
    public Guid? Guid { get; set; }
    public string? Index { get; set; }
    public string? InstanceName { get; set; }
    public string? WorldMapDataType { get; set; }
    public byte[]? DungeonInformation { get; set; }
    public CurrentDungeonTier MistsDungeonTier { get; set; }
    public CurrentDungeonTier RandomDungeonTier { get; set; } = CurrentDungeonTier.Unknown;
    public int RandomDungeonLevel { get; set; } = -1;
    public string? MainClusterIndex { get; set; }
    public string MapHistoryNote { get; set; } = string.Empty;
}

public sealed record CurrentWorldClusterMetadata(
    string? UniqueName,
    string? UniqueNameOrDefault,
    string? WorldJsonType,
    string? File,
    CurrentDungeonMapType MapTypeFromIndex = CurrentDungeonMapType.Unknown);

public sealed record CurrentMapHistoryLocalization(
    Func<CurrentClusterMode, string>? ClusterModeLabel = null,
    Func<CurrentDungeonMapType, string>? MapTypeLabel = null);

public sealed class CurrentClusterHistoryEntry
{
    public bool ClusterInfoFullyAvailable { get; set; }
    public DateTime Entered { get; set; }
    public CurrentDungeonMapType MapType { get; set; } = CurrentDungeonMapType.Unknown;
    public Guid? Guid { get; set; }
    public string Index { get; set; } = string.Empty;
    public string InstanceName { get; set; } = string.Empty;
    public string WorldMapDataType { get; set; } = string.Empty;
    public byte[]? DungeonInformation { get; set; }
    public CurrentDungeonTier MistsDungeonTier { get; set; }
    public string SourceClusterIndex { get; set; } = string.Empty;
    public string WorldJsonType { get; set; } = string.Empty;
    public string File { get; set; } = string.Empty;
    public string UniqueName { get; set; } = string.Empty;
    public string UniqueClusterName { get; set; } = string.Empty;
    public string MainClusterName { get; set; } = string.Empty;
    public CurrentClusterMode ClusterMode { get; set; } = CurrentClusterMode.Unknown;
    public CurrentAvalonTunnelType AvalonTunnelType { get; set; } = CurrentAvalonTunnelType.Unknown;
    public CurrentDungeonTier Tier { get; set; } = CurrentDungeonTier.Unknown;
    public string MapTypeString { get; set; } = string.Empty;
    public string ClusterHistoryString1 { get; set; } = string.Empty;
    public string ClusterHistoryString2 { get; set; } = string.Empty;
    public string ClusterHistoryString3 { get; set; } = string.Empty;
    public CurrentDungeonMistsRarity MistsRarity { get; set; } = CurrentDungeonMistsRarity.Unknown;
    public CurrentDungeonTier RandomDungeonTier { get; set; } = CurrentDungeonTier.Unknown;
    public int RandomDungeonLevel { get; set; } = -1;
    public bool IsSelectedInMapHistory { get; set; }
    public string MapHistoryNote { get; set; } = string.Empty;

    public bool HasRandomDungeonLevelIcon =>
        MapType == CurrentDungeonMapType.RandomDungeon
        && RandomDungeonLevel is >= 0 and <= 4;

    public string RandomDungeonTierLevelToolTip =>
        $"T{(RandomDungeonTier == CurrentDungeonTier.Unknown ? "?" : ((int)RandomDungeonTier).ToString())}."
        + $"{(RandomDungeonLevel is < 0 or > 4 ? "?" : RandomDungeonLevel.ToString())}";

    public string TierRomanString => Tier switch
    {
        CurrentDungeonTier.T1 => "I",
        CurrentDungeonTier.T2 => "II",
        CurrentDungeonTier.T3 => "III",
        CurrentDungeonTier.T4 => "IV",
        CurrentDungeonTier.T5 => "V",
        CurrentDungeonTier.T6 => "VI",
        CurrentDungeonTier.T7 => "VII",
        CurrentDungeonTier.T8 => "VIII",
        _ => "?"
    };

    public string TierString => Tier switch
    {
        CurrentDungeonTier.T1 => "T1",
        CurrentDungeonTier.T2 => "T2",
        CurrentDungeonTier.T3 => "T3",
        CurrentDungeonTier.T4 => "T4",
        CurrentDungeonTier.T5 => "T5",
        CurrentDungeonTier.T6 => "T6",
        CurrentDungeonTier.T7 => "T7",
        CurrentDungeonTier.T8 => "T8",
        _ => "T?"
    };

    public string MapHistoryClipboardName
    {
        get
        {
            var instanceName = GetInstanceMapHistoryClipboardName();
            if (!string.IsNullOrWhiteSpace(instanceName))
            {
                return instanceName;
            }

            if (!string.IsNullOrWhiteSpace(ClusterHistoryString2))
            {
                return ClusterHistoryString2;
            }

            if (!string.IsNullOrWhiteSpace(UniqueClusterName))
            {
                return UniqueClusterName;
            }

            if (!string.IsNullOrWhiteSpace(UniqueName))
            {
                return UniqueName;
            }

            if (!string.IsNullOrWhiteSpace(MapTypeString))
            {
                return MapTypeString;
            }

            if (!string.IsNullOrWhiteSpace(ClusterHistoryString1))
            {
                return ClusterHistoryString1;
            }

            return Index ?? string.Empty;
        }
    }

    public string MapHistoryClipboardText
    {
        get
        {
            var name = MapHistoryClipboardName;
            if (string.IsNullOrWhiteSpace(name))
            {
                return string.Empty;
            }

            return string.IsNullOrWhiteSpace(MapHistoryNote)
                ? name
                : $"{name} [{MapHistoryNote.Trim()}]";
        }
    }

    public CurrentClusterHistoryEntry Clone() => new()
    {
        ClusterInfoFullyAvailable = ClusterInfoFullyAvailable,
        Entered = Entered,
        MapType = MapType,
        Guid = Guid,
        Index = Index,
        InstanceName = InstanceName,
        WorldMapDataType = WorldMapDataType,
        DungeonInformation = DungeonInformation?.ToArray(),
        MistsDungeonTier = MistsDungeonTier,
        SourceClusterIndex = SourceClusterIndex,
        WorldJsonType = WorldJsonType,
        File = File,
        UniqueName = UniqueName,
        UniqueClusterName = UniqueClusterName,
        MainClusterName = MainClusterName,
        ClusterMode = ClusterMode,
        AvalonTunnelType = AvalonTunnelType,
        Tier = Tier,
        MapTypeString = MapTypeString,
        ClusterHistoryString1 = ClusterHistoryString1,
        ClusterHistoryString2 = ClusterHistoryString2,
        ClusterHistoryString3 = ClusterHistoryString3,
        MistsRarity = MistsRarity,
        RandomDungeonTier = RandomDungeonTier,
        RandomDungeonLevel = RandomDungeonLevel,
        IsSelectedInMapHistory = IsSelectedInMapHistory,
        MapHistoryNote = MapHistoryNote
    };

    public CurrentClusterInfoDto ToDto() => new()
    {
        Entered = Entered,
        MapType = MapType,
        Guid = Guid,
        Index = Index,
        InstanceName = InstanceName,
        WorldMapDataType = WorldMapDataType,
        DungeonInformation = DungeonInformation?.ToArray(),
        MistsDungeonTier = MistsDungeonTier,
        RandomDungeonTier = RandomDungeonTier,
        RandomDungeonLevel = RandomDungeonLevel,
        MainClusterIndex = SourceClusterIndex,
        MapHistoryNote = MapHistoryNote
    };

    private string GetInstanceMapHistoryClipboardName()
    {
        return MapType switch
        {
            CurrentDungeonMapType.RandomDungeon =>
                ComposeInstanceClipboardName($"{RandomDungeonTierLevelToolTip} Dungeon"),
            CurrentDungeonMapType.Mists => ComposeInstanceClipboardName("Mists"),
            CurrentDungeonMapType.Expedition => ComposeInstanceClipboardName("Expedition"),
            CurrentDungeonMapType.CorruptedDungeon =>
                ComposeInstanceClipboardName("Corrupted Dungeon"),
            CurrentDungeonMapType.HellGate => ComposeInstanceClipboardName("HellGate"),
            CurrentDungeonMapType.AbyssalDepths =>
                ComposeInstanceClipboardName("AbyssalDepths"),
            CurrentDungeonMapType.DragonArea =>
                ComposeInstanceClipboardName("Ancient Lands"),
            _ => string.Empty
        };
    }

    private string ComposeInstanceClipboardName(string instanceLabel)
    {
        if (string.IsNullOrWhiteSpace(MainClusterName)
            || MainClusterName.StartsWith('@'))
        {
            return $"({instanceLabel})";
        }

        return $"{MainClusterName} ({instanceLabel})";
    }
}

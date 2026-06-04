namespace StatisticsAnalysisTool.ApplicationCore.Dungeons;

public enum CurrentDungeonMode
{
    Unknown = 0,
    Solo = 1,
    Standard = 2,
    Avalon = 3,
    HellGate = 4,
    Corrupted = 5,
    Expedition = 6,
    Mists = 7,
    MistsDungeon = 8,
    AbyssalDepths = 9,
    DragonArea = 10,
    StaticDungeon = 11
}

public enum CurrentDungeonMapType
{
    Unknown = 0,
    RandomDungeon = 1,
    HellGate = 2,
    CorruptedDungeon = 3,
    Island = 4,
    Hideout = 5,
    Expedition = 6,
    Arena = 7,
    Mists = 8,
    MistsDungeon = 9,
    AbyssalDepths = 10,
    DragonArea = 11,
    StaticDungeon = 12
}

public enum CurrentDungeonFaction
{
    Unknown = 0,
    Keeper = 1,
    Undead = 2,
    Morgana = 3,
    Heretic = 4,
    Avalon = 5,
    HellGate = 6,
    Corrupted = 7,
    Mists = 8,
    MistsDungeon = 9,
    AbyssalDepths = 10,
    DragonArea = 11
}

public enum CurrentDungeonTier
{
    Unknown = -1,
    T1 = 1,
    T2 = 2,
    T3 = 3,
    T4 = 4,
    T5 = 5,
    T6 = 6,
    T7 = 7,
    T8 = 8
}

public enum CurrentDungeonCityFaction
{
    Unknown = 0,
    Martlock = 1,
    Lymhurst = 2,
    FortSterling = 3,
    Bridgewatch = 4,
    Thetford = 5,
    Caerleon = 6
}

public enum CurrentDungeonStatus
{
    Active = 0,
    Done = 1
}

public enum CurrentDungeonKillStatus
{
    Unknown = 0,
    LocalPlayerDead = 1,
    OpponentDead = 2
}

public enum CurrentDungeonEventType
{
    Unknown = 0,
    Chest = 1,
    BookChest = 2,
    CombatShrine = 3,
    SilverShrine = 4,
    FameShrine = 5,
    HellDungeonShrine = 6
}

public enum CurrentDungeonChestStatus
{
    Unknown = 0,
    Close = 1,
    Open = 2
}

public enum CurrentDungeonTreasureRarity
{
    Unknown = 0,
    Common = 1,
    Uncommon = 2,
    Rare = 3,
    Legendary = 4
}

public enum CurrentDungeonShrineType
{
    Unknown = 0,
    Combat = 1,
    Standard = 2
}

public enum CurrentDungeonShrineBuff
{
    Unknown = 0,
    Fame = 1,
    Silver = 2,
    Combat = 3
}

public enum CurrentDungeonMistsRarity
{
    Unknown = 0,
    Common = 1,
    Uncommon = 2,
    Rare = 3,
    Epic = 4,
    Legendary = 5
}

public enum CurrentDungeonMistsType
{
    Unknown = 0,
    Solo = 1,
    Duo = 2
}

public enum CurrentDungeonDragonAreaPortalSize
{
    Unknown = 0,
    Small = 1,
    Medium = 2,
    Large = 3
}

public enum CurrentDungeonLootSourceType
{
    Unknown = 0,
    Chest = 1,
    Mob = 2,
    Player = 3
}

public enum CurrentDungeonCheckPointStatus
{
    Unknown = 0,
    Active = 1,
    Done = 2
}

public sealed record CurrentDungeonEventRecord(
    int Id,
    DateTime OpenedUtc,
    bool IsBossChest,
    bool IsChestOpen,
    CurrentDungeonTreasureRarity Rarity,
    CurrentDungeonChestStatus Status,
    CurrentDungeonEventType Type,
    string UniqueName,
    CurrentDungeonShrineType ShrineType,
    CurrentDungeonShrineBuff ShrineBuff);

public sealed record CurrentDungeonLootRecord(
    string UniqueName,
    DateTime UtcDiscoveryTime,
    int Quantity,
    long EstimatedMarketValueInternal,
    long SourceObjectId,
    string SourceName,
    CurrentDungeonLootSourceType SourceType)
{
    public const double FixPointFactor = 10_000d;

    public double EstimatedMarketValue =>
        EstimatedMarketValueInternal / FixPointFactor;

    public double TotalEstimatedMarketValue =>
        Quantity * EstimatedMarketValue;
}

public sealed record CurrentDungeonCombatEventRecord(
    CurrentDungeonKillStatus Status,
    string DiedName,
    string KilledBy);

public sealed record CurrentDungeonCheckPointRecord(
    int Id,
    CurrentDungeonCheckPointStatus Status);

public sealed record CurrentDungeonRunRecord
{
    public CurrentDungeonMode Mode { get; init; }
    public CurrentDungeonMapType MapType { get; init; }
    public string MainMapIndex { get; init; } = string.Empty;
    public IReadOnlyList<Guid> GuidList { get; init; } = [];
    public CurrentDungeonTier Tier { get; init; } = CurrentDungeonTier.Unknown;
    public int Level { get; init; } = -1;
    public CurrentDungeonFaction Faction { get; init; } =
        CurrentDungeonFaction.Unknown;
    public CurrentDungeonCityFaction CityFaction { get; init; } =
        CurrentDungeonCityFaction.Unknown;
    public DateTime EnterDungeonFirstTimeUtc { get; init; }
    public int TotalRunTimeInSeconds { get; init; }
    public int PartySize { get; init; } = 1;
    public IReadOnlyList<CurrentDungeonEventRecord> Events { get; init; } = [];
    public IReadOnlyList<CurrentDungeonLootRecord> Loot { get; init; } = [];
    public IReadOnlyList<CurrentDungeonCombatEventRecord> CombatEvents
    {
        get;
        init;
    } = [];
    public CurrentDungeonStatus Status { get; init; } =
        CurrentDungeonStatus.Done;
    public double Fame { get; init; }
    public double ReSpec { get; init; }
    public double Silver { get; init; }
    public double Might { get; init; }
    public double Favor { get; init; }
    public double BrecilianStanding { get; init; }
    public double FactionCoins { get; init; }
    public double FactionStanding { get; init; }
    public string DiedName { get; init; } = string.Empty;
    public string KilledBy { get; init; } = string.Empty;
    public CurrentDungeonKillStatus KillStatus { get; init; }
    public CurrentDungeonMistsRarity MistsRarity { get; init; }
    public CurrentDungeonMistsType MistsType { get; init; }
    public CurrentDungeonDragonAreaPortalSize DragonAreaPortalSize { get; init; }
    public IReadOnlyList<CurrentDungeonCheckPointRecord> CheckPoints
    {
        get;
        init;
    } = [];

    public string DungeonHash =>
        $"{EnterDungeonFirstTimeUtc.Ticks}{string.Join(",", GuidList)}";

    public int EffectivePartySize => Math.Max(1, PartySize);

    public int EffectiveRunTimeInSeconds => Math.Max(0, TotalRunTimeInSeconds);

    public int FloorCount => Mode switch
    {
        CurrentDungeonMode.Solo
            or CurrentDungeonMode.Standard
            or CurrentDungeonMode.Avalon
            or CurrentDungeonMode.AbyssalDepths
            or CurrentDungeonMode.DragonArea => GuidList.Count,
        _ => 0
    };

    public bool IsRandomDungeon => Mode is CurrentDungeonMode.Solo
        or CurrentDungeonMode.Standard
        or CurrentDungeonMode.Avalon;

    public IEnumerable<CurrentDungeonLootRecord> GetVisibleLoot(
        bool isPlayerLootVisible)
    {
        return Loot.Where(item =>
            item.SourceType != CurrentDungeonLootSourceType.Player
            || isPlayerLootVisible);
    }

    public double GetVisibleLootValue(bool isPlayerLootVisible)
    {
        return GetVisibleLoot(isPlayerLootVisible)
            .Sum(item => item.TotalEstimatedMarketValue);
    }

    public double GetTotalValue(bool isPlayerLootVisible)
    {
        return Silver + GetVisibleLootValue(isPlayerLootVisible);
    }

    public CurrentDungeonLootRecord? GetMostValuableLoot(
        bool isPlayerLootVisible)
    {
        return GetVisibleLoot(isPlayerLootVisible)
            .MaxBy(item => item.EstimatedMarketValueInternal);
    }
}

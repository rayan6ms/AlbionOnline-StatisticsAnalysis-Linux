namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public enum DungeonSessionRunStatus
{
    Active,
    Done
}

public sealed record DungeonSessionInterval(
    DateTimeOffset StartedAt,
    DateTimeOffset? EndedAt);

public sealed record DungeonSessionValues(
    double Fame,
    double ReSpec,
    double Silver,
    double Might,
    double Favor);

public enum DungeonSessionPointOfInterestStatus
{
    Closed,
    Open
}

public enum DungeonSessionKillStatus
{
    Unknown,
    LocalPlayerDead,
    OpponentDead
}

public enum DungeonSessionCheckPointStatus
{
    Unknown,
    Active,
    Done
}

public sealed record DungeonSessionCheckPoint(
    long ObjectId,
    DungeonSessionCheckPointStatus Status);

public sealed record DungeonSessionPointOfInterest(
    long ObjectId,
    string UniqueName,
    DungeonSessionPointOfInterestType Type,
    DungeonSessionTreasureRarity Rarity,
    DungeonSessionShrineType ShrineType,
    DungeonSessionShrineBuff ShrineBuff,
    bool IsBossChest,
    DungeonSessionPointOfInterestStatus Status,
    DateTimeOffset? OpenedAt);

public enum DungeonSessionLootSourceType
{
    Unknown = 0,
    Chest = 1,
    Mob = 2,
    Player = 3
}

public sealed record DungeonSessionLootItem(
    long ObjectId,
    int ItemIndex,
    string UniqueName,
    int Quantity,
    DateTimeOffset DiscoveredAt,
    long EstimatedMarketValueInternal)
{
    public long SourceObjectId { get; init; }
    public string SourceName { get; init; } = string.Empty;
    public DungeonSessionLootSourceType SourceType { get; init; }

    public double EstimatedMarketValue =>
        EstimatedMarketValueInternal / 10_000d;

    public double TotalEstimatedMarketValue =>
        Quantity * EstimatedMarketValue;
}

public sealed record DungeonSessionRunSnapshot(
    IReadOnlyList<Guid> MapGuids,
    DungeonSessionMapType MapType,
    DungeonSessionMode Mode,
    string MainMapIndex,
    DateTimeOffset EnteredAt,
    DungeonSessionRunStatus Status,
    IReadOnlyList<DungeonSessionInterval> RunningIntervals,
    int TotalRunTimeInSeconds,
    DungeonSessionValues Values,
    int Tier,
    int Level,
    bool IsLevelLockedFromEntrance,
    DungeonSessionFaction Faction,
    IReadOnlyList<DungeonSessionPointOfInterest> Events)
{
    public int NumberOfFloors => MapGuids.Count;
    public IReadOnlyList<DungeonSessionLootItem> Loot { get; init; } = [];
    public double TotalLootValue { get; init; }
    public DungeonSessionLootItem? MostValuableLoot { get; init; }
    public string DiedName { get; init; } = string.Empty;
    public string KilledBy { get; init; } = string.Empty;
    public DungeonSessionKillStatus KillStatus { get; init; }
    public IReadOnlyList<DungeonSessionCheckPoint> CheckPoints
    {
        get;
        init;
    } = [];
    public double BrecilienStanding { get; init; }
    public DungeonSessionClusterType ClusterType { get; init; }
    public DungeonSessionMistsRarity MistsRarity { get; init; }
}

public sealed record DungeonSessionSnapshot(
    IReadOnlyList<DungeonSessionRunSnapshot> Runs,
    Guid? CurrentMapGuid,
    bool HasSequenceGap,
    long? LastSessionEventSequence,
    DateTimeOffset UpdatedAt)
{
    public bool HasDungeonEventSequenceGap { get; init; }
    public long? LastDungeonEventSequence { get; init; }

    public DungeonSessionRunSnapshot? ActiveRun =>
        Runs.FirstOrDefault(run =>
            run.Status == DungeonSessionRunStatus.Active);

    public static DungeonSessionSnapshot Empty(DateTimeOffset updatedAt)
    {
        return new DungeonSessionSnapshot(
            [],
            null,
            false,
            null,
            updatedAt);
    }
}

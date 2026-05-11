namespace StatisticsAnalysisTool.Network.Tracking;

public enum TrackingSessionEventKind
{
    ValueGained,
    MapChanged
}

public enum TrackingSessionValueKind
{
    Fame,
    Silver,
    ReSpec,
    Might,
    Favor,
    PaidSilverForReSpec,
    FactionFame,
    FactionPoints
}

public enum TrackingMistsRarity
{
    Unknown,
    Common,
    Uncommon,
    Rare,
    Epic,
    Legendary
}

public sealed record TrackingZoneIdentity(
    string MapIndex,
    string SourceClusterIndex)
{
    public TrackingJoinParentClusters JoinParentClusters { get; init; }
    public string HomeClusterIndex { get; init; } = string.Empty;
    public string InstanceName { get; init; } = string.Empty;
    public TrackingWorldPosition SourceExitPosition { get; init; }
    public string WorldMapDataType { get; init; } = string.Empty;
    public TrackingMistsRarity MistsRarity { get; init; }
}

public sealed record TrackingSessionEvent(
    long Sequence,
    DateTimeOffset ObservedAt,
    TrackingSessionEventKind Kind,
    TrackingSessionValueKind? ValueKind = null,
    double Value = 0)
{
    public DateTimeOffset? ReceivedAtUtc { get; init; }
    public int? CityFaction { get; init; }
    public TrackingDashboardEconomyBatch DashboardEconomy { get; init; }
    public TrackingDashboardLootBatch DashboardLoot { get; init; }
    public TrackingDashboardCombat DashboardCombat { get; init; }
    public TrackingDashboardMobsBatch DashboardMobs { get; init; }
    public TrackingDashboardLocation DashboardLocation { get; init; }
    public long? AfterDungeonEventSequence { get; init; }
    public long? CaptureSequence { get; init; }
    public TrackingPlayerIdentity Player { get; init; }
    public TrackingZoneIdentity Zone { get; init; }
    public Guid? CharacterGuid { get; init; }
    public AlbionServerLocation Server { get; init; }
}

public sealed record TrackingZoneTransition(
    long Sequence,
    DateTimeOffset ObservedAt,
    TrackingZoneIdentity Zone,
    TrackingSessionSummary Baseline)
{
    public TrackingPlayerIdentity Player { get; init; }
}

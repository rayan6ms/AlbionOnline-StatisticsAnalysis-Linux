namespace StatisticsAnalysisTool.Network.Tracking;

public sealed record TrackingPacketSnapshot(
    DateTimeOffset CreatedAt,
    long RequestCount,
    long ResponseCount,
    long EventCount,
    IReadOnlyList<TrackingPacketCodeCount> Requests,
    IReadOnlyList<TrackingPacketCodeCount> Responses,
    IReadOnlyList<TrackingPacketCodeCount> Events,
    IReadOnlyList<TrackingObservationSummary> Observations,
    IReadOnlyList<TrackingFeatureSignal> FeatureSignals)
{
    public TrackingCaptureSnapshot Capture { get; init; }
    public DateTimeOffset? CaptureStartedAt { get; init; }
    public long? LatestCaptureSequence { get; init; }
    public IReadOnlyList<TrackingCharacterLifecycleEvent> CharacterLifecycleEvents { get; init; } = [];
    public long? LatestCharacterLifecycleSequence { get; init; }
    public TrackingCharacterLifecycleEvent LatestCharacterLifecycleEvent { get; init; }
    public IReadOnlyList<TrackingSessionEvent> SessionEvents { get; init; } = [];
    public long? LatestSessionEventSequence { get; init; }
    public IReadOnlyList<TrackingChestOpenedEvent> ChestEvents { get; init; } = [];
    public long? LatestChestEventSequence { get; init; }
    public IReadOnlyList<TrackingRepairCostEvent> RepairCostEvents { get; init; } = [];
    public long? LatestRepairCostEventSequence { get; init; }
    public IReadOnlyList<TrackingGatheringEvent> GatheringEvents { get; init; } = [];
    public IReadOnlyList<TrackingFishingCompletion> FishingCompletions { get; init; } = [];
    public long? LatestFishingCompletionSequence { get; init; }
    public long? LatestGatheringEventSequence { get; init; }
    public IReadOnlyList<TrackingEstimatedMarketValueEvent>
        EstimatedMarketValueEvents
    { get; init; } = [];
    public long? LatestEstimatedMarketValueEventSequence { get; init; }
    public int? CurrentEstimatedPriceContractVersion { get; init; }
    public IReadOnlyList<TrackingCurrentEstimatedPriceEvent> CurrentEstimatedPriceEvents { get; init; } = [];
    public long? LatestCurrentEstimatedPriceSequence { get; init; }
    public IReadOnlyList<TrackingCombatHealthEvent> CombatHealthEvents
    {
        get;
        init;
    } = [];
    public long? LatestCombatHealthEventSequence { get; init; }
    public IReadOnlyList<TrackingCombatLifecycleEvent> CombatLifecycleEvents
    {
        get;
        init;
    } = [];
    public long? LatestCombatLifecycleEventSequence { get; init; }
    public IReadOnlyList<TrackingDashboardCombatEntityEvent> DashboardCombatEntityEvents { get; init; } = [];
    public long? LatestDashboardCombatEntityEventSequence { get; init; }
    public IReadOnlyList<TrackingDashboardMobCacheEvent> DashboardMobCacheEvents { get; init; } = [];
    public long? LatestDashboardMobCacheEventSequence { get; init; }
    public IReadOnlyList<TrackingDungeonEvent> DungeonEvents
    {
        get;
        init;
    } = [];
    public long? LatestDungeonEventSequence { get; init; }
    public IReadOnlyList<TrackingDashboardDungeonEvent> DashboardDungeonEvents { get; init; } = [];
    public long? LatestDashboardDungeonEventSequence { get; init; }
    public IReadOnlyList<TrackingLoggingEvent> LoggingEvents
    {
        get;
        init;
    } = [];
    public long? LatestLoggingEventSequence { get; init; }
    public IReadOnlyList<TrackingPlayerTradeEvent> PlayerTradeEvents
    {
        get;
        init;
    } = [];
    public long? LatestPlayerTradeEventSequence { get; init; }
    public IReadOnlyList<TrackingTradeMailEvent> TradeMailEvents
    {
        get;
        init;
    } = [];
    public long? LatestTradeMailEventSequence { get; init; }
    public IReadOnlyList<TrackingMarketEvent> MarketEvents
    {
        get;
        init;
    } = [];
    public long? LatestMarketEventSequence { get; init; }
    public IReadOnlyList<TrackingBuildingTradeEvent> BuildingTradeEvents
    {
        get;
        init;
    } = [];
    public long? LatestBuildingTradeEventSequence { get; init; }
    public IReadOnlyList<TrackingGuildLogEvent> GuildLogEvents { get; init; } = [];
    public long? LatestGuildLogEventSequence { get; init; }
    public IReadOnlyList<TrackingBlackMarketStatsEvent> BlackMarketStatsEvents { get; init; } = [];
    public long? LatestBlackMarketStatsEventSequence { get; init; }
    public IReadOnlyList<TrackingStorageVaultEvent> StorageVaultEvents { get; init; } = [];
    public long? LatestStorageVaultEventSequence { get; init; }
    public IReadOnlyList<TrackingGoldMarketTradeEvent> GoldMarketTradeEvents { get; init; } = [];
    public long? LatestGoldMarketTradeEventSequence { get; init; }
    public TrackingDamageMeterRecoveryCheckpoint DamageMeterRecoveryCheckpoint
    {
        get;
        init;
    }
    public AlbionServerLocation? DetectedServer { get; init; }
    public TrackingPlayerIdentity CurrentPlayer { get; init; }
    public TrackingZoneIdentity CurrentZone { get; init; }
    public TrackingZoneTransition LatestZoneTransition { get; init; }
    public TrackingSessionSummary Session { get; init; }
}

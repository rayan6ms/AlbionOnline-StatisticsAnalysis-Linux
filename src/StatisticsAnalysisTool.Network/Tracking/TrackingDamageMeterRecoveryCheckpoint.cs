namespace StatisticsAnalysisTool.Network.Tracking;

public enum TrackingDamageMeterContributionType
{
    Damage,
    Heal
}

public sealed record TrackingDamageMeterPolicy(
    bool IsTrackingActive,
    bool OnlyDamageToPlayersCounts,
    bool IsDamageMeterResetByMapChangeActive,
    bool IsDamageMeterResetBeforeCombatActive,
    bool IsSnapshotAfterMapChangeActive);

public sealed record TrackingDamageMeterRecoverySpell(
    int SpellIndex,
    TrackingDamageMeterContributionType Type,
    long Value,
    long Ticks)
{
    public int ItemIndex { get; init; }
}

public sealed record TrackingDamageMeterRecoveryCombatInterval(
    DateTimeOffset StartTime,
    DateTimeOffset? EndTime);

public sealed record TrackingDamageMeterRecoveryBurstEvent(
    DateTimeOffset Timestamp,
    long Value);

public sealed record TrackingDamageMeterRecoveryPlayer(
    Guid CharacterGuid,
    string Name,
    long Damage,
    long Heal,
    long Overheal,
    long TakenDamage,
    DateTimeOffset? CombatStart,
    TimeSpan CombatTime,
    IReadOnlyList<TrackingDamageMeterRecoveryCombatInterval> CombatIntervals,
    IReadOnlyList<TrackingDamageMeterRecoverySpell> Spells)
{
    public TrackingCombatEquipment Equipment { get; init; }
    public long BiggestHit { get; init; }
    public long BiggestHeal { get; init; }
    public IReadOnlyList<long> LastHitTargetObjectIds { get; init; } = [];
    public IReadOnlyList<long> AttackedTargetObjectIds { get; init; } = [];
    public long HighestBurstDamageFiveSeconds { get; init; }
    public long HighestBurstDamageTenSeconds { get; init; }
    public IReadOnlyList<TrackingDamageMeterRecoveryBurstEvent>
        RecentDamageEvents { get; init; } = [];
}

public sealed record TrackingDamageMeterRecoveryTopEntry(
    int Rank,
    string PlayerName,
    long Value);

public sealed record TrackingDamageMeterRecoveryTopStatistics(
    IReadOnlyList<TrackingDamageMeterRecoveryTopEntry> TopSingleHits,
    IReadOnlyList<TrackingDamageMeterRecoveryTopEntry> TopSingleHeals,
    IReadOnlyList<TrackingDamageMeterRecoveryTopEntry> TopLastHits,
    IReadOnlyList<TrackingDamageMeterRecoveryTopEntry> TopOverheals,
    IReadOnlyList<TrackingDamageMeterRecoveryTopEntry> TopTakenDamage,
    IReadOnlyList<TrackingDamageMeterRecoveryTopEntry>
        TopBurstDamageFiveSeconds,
    IReadOnlyList<TrackingDamageMeterRecoveryTopEntry>
        TopBurstDamageTenSeconds,
    IReadOnlyList<TrackingDamageMeterRecoveryTopEntry> TopAttackedTargets)
{
    public static TrackingDamageMeterRecoveryTopStatistics Empty { get; } =
        new([], [], [], [], [], [], [], []);
}

public sealed record TrackingDamageMeterRecoveryNamedTarget(
    TrackingCombatParticipant Participant,
    long Value);

public sealed record TrackingDamageMeterRecoverySpellValue(
    int SpellIndex,
    long Value);

public sealed record TrackingDamageMeterRecoveryYourStatsObject(
    long ObjectId,
    long BiggestHit,
    long PveDamage,
    long PvpDamage,
    long PeakDamageThreeSeconds,
    long PeakDamageFiveSeconds,
    long PeakDamageTenSeconds,
    IReadOnlyList<TrackingDamageMeterRecoveryBurstEvent> RecentDamageEvents,
    IReadOnlyList<TrackingDamageMeterRecoveryNamedTarget> HealingTargets,
    IReadOnlyList<TrackingDamageMeterRecoverySpellValue> TakenDamageBySpell);

public sealed record TrackingDamageMeterRecoveryFightSummary(
    long ObjectId,
    int FightCount,
    int PositiveDurationCount,
    long TotalPositiveDurationTicks);

public sealed record TrackingDamageMeterRecoveryActiveFight(
    DateTimeOffset StartTime,
    DateTimeOffset LastEventTime,
    bool IsImplicit,
    IReadOnlyList<long> PlayerObjectIds);

public sealed record TrackingDamageMeterRecoveryYourStatsTopEntry(
    int Rank,
    string Name,
    long Value,
    long ObjectId,
    int SpellIndex,
    TrackingCombatParticipantType ParticipantType,
    int MobIndex);

public sealed record TrackingDamageMeterRecoveryYourStats(
    bool HasData,
    long TotalDamage,
    double TotalDps,
    double PeakDpsThreeSeconds,
    double PeakDpsFiveSeconds,
    double PeakDpsTenSeconds,
    long BiggestHit,
    long PveDamage,
    long PvpDamage,
    long TotalHealing,
    long EffectiveHealing,
    double OverhealPercent,
    IReadOnlyList<TrackingDamageMeterRecoveryYourStatsTopEntry>
        TopHealingTargets,
    long DamageTaken,
    double Dtps,
    IReadOnlyList<TrackingDamageMeterRecoveryYourStatsTopEntry>
        TopDamageTakenBySpell,
    TimeSpan CombatTime,
    int FightCount,
    TimeSpan AverageFightDuration)
{
    public static TrackingDamageMeterRecoveryYourStats Empty { get; } =
        new(
            false,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            [],
            0,
            0,
            [],
            TimeSpan.Zero,
            0,
            TimeSpan.Zero);
}

public sealed record TrackingDamageMeterRecoveryAutomaticSnapshot(
    DateTimeOffset Timestamp,
    TrackingZoneIdentity Location,
    IReadOnlyList<TrackingDamageMeterRecoveryPlayer> Players)
{
    public TrackingDamageMeterRecoveryTopStatistics TopStatistics
    {
        get;
        init;
    } = TrackingDamageMeterRecoveryTopStatistics.Empty;

    public TrackingDamageMeterRecoveryYourStats YourStats
    {
        get;
        init;
    } = TrackingDamageMeterRecoveryYourStats.Empty;
}

public sealed record TrackingDamageMeterRecoveryHealth(
    Guid CharacterGuid,
    double Health);

public sealed record TrackingDamageMeterRecoveryCheckpoint(
    Guid SynchronizationId,
    long Revision,
    TrackingDamageMeterPolicy Policy,
    long? LatestHealthSequence,
    long? LatestLifecycleSequence,
    TrackingZoneIdentity CurrentZone,
    bool CombatModeWasCombatOver,
    IReadOnlyList<TrackingDamageMeterRecoveryPlayer> Players,
    IReadOnlyList<TrackingDamageMeterRecoveryHealth> LastPlayerHealth,
    IReadOnlyList<TrackingDamageMeterRecoveryAutomaticSnapshot>
        AutomaticSnapshots)
{
    public Guid? LocalPlayerGuid { get; init; }
    public long? LocalPlayerObjectId { get; init; }
    public string LocalPlayerName { get; init; } = string.Empty;
    public DateTimeOffset SnapshotTime { get; init; }
    public IReadOnlyList<TrackingDamageMeterRecoveryYourStatsObject>
        YourStatsObjects { get; init; } = [];
    public IReadOnlyList<TrackingDamageMeterRecoveryFightSummary>
        FightSummaries { get; init; } = [];
    public TrackingDamageMeterRecoveryActiveFight ActiveFight { get; init; }
    public IReadOnlyList<long> PartyPlayersInCombat { get; init; } = [];
}

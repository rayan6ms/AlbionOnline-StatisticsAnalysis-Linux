using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public enum LoggingNotificationKind
{
    Fame,
    Silver,
    FactionStanding,
    FactionPoints,
    Loot,
    Kill
}

public enum LoggingLootCategory
{
    Equipment,
    Consumable,
    Simple,
    Unknown
}

public sealed record LoggingTrackingOptions(
    bool TrackPartyLootOnly,
    bool TrackSilver,
    bool TrackFame,
    bool TrackMobLoot,
    bool TrackKills,
    string MainCharacterName)
{
    public static LoggingTrackingOptions WindowsDefaults { get; } = new(
        false,
        false,
        false,
        false,
        false,
        string.Empty);
}

public sealed record LoggingFilterOptions(
    bool ShowFame,
    bool ShowSilver,
    bool ShowFaction,
    bool ShowEquipmentLoot,
    bool ShowConsumableLoot,
    bool ShowSimpleLoot,
    bool ShowUnknownLoot,
    bool ShowLootFromMob,
    bool ShowKills)
{
    public static LoggingFilterOptions WindowsDefaults { get; } = new(
        false,
        false,
        false,
        true,
        true,
        true,
        true,
        false,
        false);
}

public sealed record LoggingFameDetails(
    double TotalPlayerFame,
    double TotalGainedFame,
    double ZoneFame,
    double PremiumFame,
    double SatchelFame,
    bool IsBonusFactorActive,
    double BonusFactorPercent);

public sealed record LoggingSilverDetails(
    double TotalGainedSilver,
    double ClusterBonus,
    double PremiumBonus,
    double ClusterTax,
    bool IsPremium);

public sealed record LoggingFactionDetails(
    int CityFaction,
    double GainedPoints,
    double PremiumPoints,
    double TotalPoints);

public sealed record LoggingLootDetails(
    int ItemIndex,
    string UniqueName,
    string DisplayName,
    int Tier,
    int EnchantmentLevel,
    LoggingLootCategory Category,
    int Quantity,
    long UnitEstimatedMarketValue,
    bool IsLootedFromMob,
    string LootedByName,
    string LootedByGuild,
    string LootedByAlliance,
    string LootedFromName,
    string LootedFromGuild,
    string LootedFromAlliance);

public sealed record LoggingKillDetails(
    string DiedName,
    string DiedGuild,
    string KilledBy,
    string KilledByGuild,
    string DiedAlliance = "",
    string KilledByAlliance = "");

public sealed record LoggingNotificationSnapshot(
    long SourceSequence,
    DateTimeOffset ObservedAt,
    LoggingNotificationKind Kind,
    string ClusterName)
{
    public TrackingZoneIdentity? Zone { get; init; }
    public Guid? CharacterGuid { get; init; }
    public string CharacterName { get; init; } = string.Empty;
    public AlbionServerLocation Server { get; init; }
    public LoggingFameDetails? Fame { get; init; }
    public LoggingSilverDetails? Silver { get; init; }
    public LoggingFactionDetails? Faction { get; init; }
    public LoggingLootDetails? Loot { get; init; }
    public LoggingKillDetails? Kill { get; init; }
}

public sealed record LoggingExportEntry(
    DateTimeOffset ObservedAt,
    string ClusterName)
{
    public LoggingLootDetails? Loot { get; init; }
    public LoggingKillDetails? Kill { get; init; }
    public bool IsKill => Kill is not null;
}

public sealed record LoggingTopLooter(
    string PlayerName,
    int Quantity,
    int LootActions);

public sealed record LoggingStatisticsEntry(
    int Rank,
    string Name,
    double Value)
{
    public string Detail { get; init; } = string.Empty;
    public int ItemIndex { get; init; }
    public string UniqueName { get; init; } = string.Empty;
    public DateTimeOffset? ObservedAt { get; init; }
}

public sealed record LoggingStatisticsSnapshot(
    bool HasData,
    TimeSpan SessionDuration,
    double TotalLootValue,
    double LootValuePerHour,
    double TotalFame,
    double FamePerHour,
    double TotalSilver,
    double SilverPerHour,
    double TotalFactionPoints,
    double FactionPointsPerHour,
    double BestSingleLootValue,
    string BestSingleLootName,
    string BestSingleLootDetail,
    IReadOnlyList<LoggingStatisticsEntry> BestSingleLoots,
    IReadOnlyList<LoggingStatisticsEntry> HighestKillValues,
    IReadOnlyList<LoggingStatisticsEntry> HighestLootedValues,
    IReadOnlyList<LoggingStatisticsEntry> MostLootedItems,
    IReadOnlyList<LoggingStatisticsEntry> MostKills,
    IReadOnlyList<LoggingStatisticsEntry> MostDeaths)
{
    public static LoggingStatisticsSnapshot Empty { get; } = new(
        false,
        TimeSpan.Zero,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        "-",
        "-",
        [],
        [],
        [],
        [],
        [],
        []);
}

public sealed record LoggingSessionSnapshot(
    IReadOnlyList<LoggingNotificationSnapshot> Notifications,
    IReadOnlyList<LoggingNotificationSnapshot> VisibleNotifications,
    IReadOnlyList<LoggingExportEntry> ExportEntries,
    IReadOnlyList<LoggingTopLooter> TopLooters,
    LoggingStatisticsSnapshot Statistics,
    LoggingTrackingOptions TrackingOptions,
    LoggingFilterOptions Filters,
    string SearchText,
    bool HasSequenceGap,
    long? LastLoggingEventSequence,
    DateTimeOffset UpdatedAt)
{
    public bool IsComplete => !HasSequenceGap;

    public static LoggingSessionSnapshot Empty(DateTimeOffset updatedAt)
    {
        return new LoggingSessionSnapshot(
            [],
            [],
            [],
            [],
            LoggingStatisticsSnapshot.Empty,
            LoggingTrackingOptions.WindowsDefaults,
            LoggingFilterOptions.WindowsDefaults,
            string.Empty,
            false,
            null,
            updatedAt);
    }
}

namespace StatisticsAnalysisTool.ApplicationCore.GameInfo;

public sealed record PlayerInformationSearchEntry(
    string Id,
    string Name,
    string GuildId,
    string GuildName,
    string AllianceId,
    string AllianceName,
    string Avatar,
    string AvatarRing,
    ulong? KillFame,
    ulong? DeathFame,
    double? FameRatio,
    ulong? TotalKills,
    ulong? GvgKills,
    ulong? GvgWon);

public sealed record PlayerInformationRegionStatistics(
    ulong Total,
    ulong Royal,
    ulong Outlands,
    ulong Hellgate = 0);

public sealed record PlayerInformationGatheringStatistics(
    PlayerInformationRegionStatistics Fiber,
    PlayerInformationRegionStatistics Hide,
    PlayerInformationRegionStatistics Ore,
    PlayerInformationRegionStatistics Rock,
    PlayerInformationRegionStatistics Wood,
    PlayerInformationRegionStatistics All);

public sealed record PlayerInformationLifetimeStatistics(
    PlayerInformationRegionStatistics Pve,
    PlayerInformationGatheringStatistics Gathering,
    PlayerInformationRegionStatistics Crafting,
    int CrystalLeague,
    DateTimeOffset? Timestamp);

public sealed record PlayerInformationDetails(
    string Id,
    string Name,
    string GuildId,
    string GuildName,
    string AllianceId,
    string AllianceName,
    string AllianceTag,
    string Avatar,
    string AvatarRing,
    long KillFame,
    long DeathFame,
    double FameRatio,
    PlayerInformationLifetimeStatistics LifetimeStatistics);

public sealed record PlayerInformationSnapshot(
    DateTimeOffset Timestamp,
    PlayerInformationSearchEntry SearchEntry,
    PlayerInformationDetails Details);

public sealed record PlayerInformationSearchState(
    IReadOnlyList<PlayerInformationSearchEntry> Results,
    string? Error = null)
{
    public bool HasError => !string.IsNullOrWhiteSpace(Error);
}

public sealed record PlayerInformationLoadState(
    PlayerInformationSnapshot? Snapshot,
    string? Error = null)
{
    public bool HasError => !string.IsNullOrWhiteSpace(Error);
}

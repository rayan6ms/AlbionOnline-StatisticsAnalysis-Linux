using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public enum PlayerKillDeathEventKind
{
    SoloKill,
    Kill,
    Death
}

public sealed record PlayerKillDeathParticipant(
    string? Name,
    double AverageItemPower);

public sealed record PlayerKillDeathEvent(
    PlayerKillDeathEventKind Kind,
    long EventId,
    DateTimeOffset TimeStamp,
    PlayerKillDeathParticipant? Killer,
    PlayerKillDeathParticipant? Victim);

public sealed record DashboardKillDeathSnapshot(
    TrackingPlayerIdentity? Player,
    int SoloKillsToday,
    int SoloKillsThisWeek,
    int SoloKillsThisMonth,
    int KillsToday,
    int KillsThisWeek,
    int KillsThisMonth,
    int DeathsToday,
    int DeathsThisWeek,
    int DeathsThisMonth,
    double AverageItemPowerWhenKilling,
    double AverageItemPowerOfKilledEnemies,
    double AverageItemPowerWhenDying,
    DateTimeOffset? LastUpdate,
    bool IsCached,
    string? Error)
{
    public static DashboardKillDeathSnapshot Waiting { get; } = new(
        null,
        0, 0, 0,
        0, 0, 0,
        0, 0, 0,
        0, 0, 0,
        null,
        false,
        null);
}

public static class DashboardKillDeathCalculator
{
    public static DashboardKillDeathSnapshot Calculate(
        TrackingPlayerIdentity player,
        IEnumerable<PlayerKillDeathEvent> events,
        DateTimeOffset now,
        DateTimeOffset? lastUpdate = null,
        bool isCached = false,
        string? error = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(events);

        var values = events.ToArray();
        var utcDate = now.UtcDateTime.Date;
        var weekCutoff = utcDate.AddDays(-7);
        var monthCutoff = utcDate.AddDays(-30);

        bool IsPlayerKill(PlayerKillDeathEvent value) =>
            value.Kind == PlayerKillDeathEventKind.Kill
            && string.Equals(value.Killer?.Name, player.CharacterName, StringComparison.Ordinal);
        bool IsPlayerSoloKill(PlayerKillDeathEvent value) =>
            value.Kind == PlayerKillDeathEventKind.SoloKill
            && string.Equals(value.Killer?.Name, player.CharacterName, StringComparison.Ordinal);
        bool IsPlayerDeath(PlayerKillDeathEvent value) =>
            value.Kind == PlayerKillDeathEventKind.Death
            && string.Equals(value.Victim?.Name, player.CharacterName, StringComparison.Ordinal);

        var playerKills = values.Where(IsPlayerKill).ToArray();
        var playerSoloKills = values.Where(IsPlayerSoloKill).ToArray();
        var playerDeaths = values.Where(IsPlayerDeath).ToArray();
        var allPlayerKillRows = values
            .Where(x => x.Kind != PlayerKillDeathEventKind.Death
                        && string.Equals(x.Killer?.Name, player.CharacterName, StringComparison.Ordinal))
            .ToArray();

        return new DashboardKillDeathSnapshot(
            player,
            CountOnDate(playerSoloKills, utcDate),
            CountAfter(playerSoloKills, weekCutoff),
            CountAfter(playerSoloKills, monthCutoff),
            CountOnDate(playerKills, utcDate),
            CountAfter(playerKills, weekCutoff),
            CountAfter(playerKills, monthCutoff),
            CountOnDate(playerDeaths, utcDate),
            CountAfter(playerDeaths, weekCutoff),
            CountAfter(playerDeaths, monthCutoff),
            Average(allPlayerKillRows.Select(x => x.Killer?.AverageItemPower)),
            Average(allPlayerKillRows.Select(x => x.Victim?.AverageItemPower)),
            Average(playerDeaths.Select(x => x.Victim?.AverageItemPower)),
            lastUpdate,
            isCached,
            error);
    }

    private static int CountOnDate(
        IEnumerable<PlayerKillDeathEvent> values,
        DateTime utcDate)
    {
        return values.Count(x => x.TimeStamp.UtcDateTime.Date == utcDate);
    }

    private static int CountAfter(
        IEnumerable<PlayerKillDeathEvent> values,
        DateTime cutoff)
    {
        return values.Count(x => x.TimeStamp.UtcDateTime.Date > cutoff);
    }

    private static double Average(IEnumerable<double?> values)
    {
        var samples = values
            .Where(x => x.HasValue)
            .Select(x => x!.Value)
            .ToArray();
        return samples.Length == 0 ? 0 : samples.Average();
    }
}

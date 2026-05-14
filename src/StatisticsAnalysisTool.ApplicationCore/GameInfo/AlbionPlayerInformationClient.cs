using System.Net.Http.Json;
using System.Text.Json.Serialization;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.GameInfo;

public interface IPlayerInformationSource
{
    Task<IReadOnlyList<PlayerInformationSearchEntry>> SearchAsync(
        AlbionServerLocation server,
        string query,
        CancellationToken cancellationToken = default);

    Task<PlayerInformationDetails> GetDetailsAsync(
        AlbionServerLocation server,
        string playerId,
        CancellationToken cancellationToken = default);
}

public sealed class AlbionPlayerInformationClient(HttpClient httpClient)
    : IPlayerInformationSource, ICurrentPlayerInformationAvatarSource
{
    private readonly HttpClient _httpClient = httpClient
        ?? throw new ArgumentNullException(nameof(httpClient));

    public async Task<IReadOnlyList<PlayerInformationSearchEntry>> SearchAsync(
        AlbionServerLocation server,
        string query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var uri = new Uri(
            AlbionGameInfoEndpoints.Resolve(server),
            "api/gameinfo/search?q=" + Uri.EscapeDataString(query));
        var response = await GetRequiredAsync<SearchResponse>(
                uri,
                cancellationToken)
            .ConfigureAwait(false);
        return response.Players?.Select(ToDomain).ToArray() ?? [];
    }

    public async Task<PlayerInformationDetails> GetDetailsAsync(
        AlbionServerLocation server,
        string playerId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(playerId);
        var uri = new Uri(
            AlbionGameInfoEndpoints.Resolve(server),
            "api/gameinfo/players/" + Uri.EscapeDataString(playerId));
        var response = await GetRequiredAsync<PlayerDetailsResponse>(
                uri,
                cancellationToken)
            .ConfigureAwait(false);
        return ToDomain(response);
    }

    public async Task<CurrentPlayerInformationAvatarFallback?> GetLatestDeathAvatarAsync(
        AlbionServerLocation server,
        string playerId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(playerId))
        {
            return null;
        }

        var uri = new Uri(
            AlbionGameInfoEndpoints.Resolve(server),
            "api/gameinfo/players/" + Uri.EscapeDataString(playerId) + "/deaths");
        var events = await TryGetOptionalAsync<List<PlayerCombatEventResponse>>(uri, cancellationToken)
            .ConfigureAwait(false);
        if (events is not { Count: > 0 })
        {
            return null;
        }

        foreach (var ev in events)
        {
            var victim = ev.Victim;
            if (victim is not null
                && (!string.IsNullOrWhiteSpace(victim.Avatar)
                    || !string.IsNullOrWhiteSpace(victim.AvatarRing)))
            {
                return new CurrentPlayerInformationAvatarFallback(victim.Avatar, victim.AvatarRing);
            }
        }

        return null;
    }

    public async Task<CurrentPlayerInformationAvatarFallback?> GetLatestKillAvatarAsync(
        AlbionServerLocation server,
        string playerId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(playerId))
        {
            return null;
        }

        var uri = new Uri(
            AlbionGameInfoEndpoints.Resolve(server),
            "api/gameinfo/players/" + Uri.EscapeDataString(playerId) + "/kills");
        var events = await TryGetOptionalAsync<List<PlayerCombatEventResponse>>(uri, cancellationToken)
            .ConfigureAwait(false);
        if (events is not { Count: > 0 })
        {
            return null;
        }

        foreach (var ev in events)
        {
            var killer = ev.Killer;
            if (killer is not null
                && (!string.IsNullOrWhiteSpace(killer.Avatar)
                    || !string.IsNullOrWhiteSpace(killer.AvatarRing)))
            {
                return new CurrentPlayerInformationAvatarFallback(killer.Avatar, killer.AvatarRing);
            }
        }

        return null;
    }

    private async Task<T?> TryGetOptionalAsync<T>(
        Uri uri,
        CancellationToken cancellationToken) where T : class
    {
        try
        {
            using var response = await _httpClient
                .GetAsync(uri, cancellationToken)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            return await response.Content
                .ReadFromJsonAsync<T>(cancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException or IOException)
        {
            return null;
        }
    }

    private async Task<T> GetRequiredAsync<T>(
        Uri uri,
        CancellationToken cancellationToken)
    {
        using var response = await _httpClient
            .GetAsync(uri, cancellationToken)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content
                   .ReadFromJsonAsync<T>(cancellationToken: cancellationToken)
                   .ConfigureAwait(false)
               ?? throw new InvalidDataException(
                   $"Albion returned an empty response for {uri}.");
    }

    private static PlayerInformationSearchEntry ToDomain(
        SearchPlayerResponse value) =>
        new(
            value.Id ?? string.Empty,
            value.Name ?? string.Empty,
            value.GuildId ?? string.Empty,
            value.GuildName ?? string.Empty,
            value.AllianceId ?? string.Empty,
            value.AllianceName ?? string.Empty,
            value.Avatar ?? string.Empty,
            value.AvatarRing ?? string.Empty,
            value.KillFame,
            value.DeathFame,
            value.FameRatio,
            value.TotalKills,
            value.GvgKills,
            value.GvgWon);

    private static PlayerInformationDetails ToDomain(
        PlayerDetailsResponse value)
    {
        var lifetime = value.LifetimeStatistics;
        return new PlayerInformationDetails(
            value.Id ?? string.Empty,
            value.Name ?? string.Empty,
            value.GuildId ?? string.Empty,
            value.GuildName ?? string.Empty,
            value.AllianceId ?? string.Empty,
            value.AllianceName ?? string.Empty,
            value.AllianceTag ?? string.Empty,
            value.Avatar ?? string.Empty,
            value.AvatarRing ?? string.Empty,
            value.KillFame,
            value.DeathFame,
            value.FameRatio,
            new PlayerInformationLifetimeStatistics(
                ToDomain(lifetime?.Pve, includeHellgate: true),
                new PlayerInformationGatheringStatistics(
                    ToDomain(lifetime?.Gathering?.Fiber),
                    ToDomain(lifetime?.Gathering?.Hide),
                    ToDomain(lifetime?.Gathering?.Ore),
                    ToDomain(lifetime?.Gathering?.Rock),
                    ToDomain(lifetime?.Gathering?.Wood),
                    ToDomain(lifetime?.Gathering?.All)),
                ToDomain(lifetime?.Crafting),
                lifetime?.CrystalLeague ?? 0,
                lifetime?.Timestamp));
    }

    private static PlayerInformationRegionStatistics ToDomain(
        RegionStatisticsResponse? value,
        bool includeHellgate = false) =>
        new(
            value?.Total ?? 0,
            value?.Royal ?? 0,
            value?.Outlands ?? 0,
            includeHellgate ? value?.Hellgate ?? 0 : 0);

    private sealed record SearchResponse(
        [property: JsonPropertyName("players")]
        IReadOnlyList<SearchPlayerResponse>? Players);

    private sealed class SearchPlayerResponse
    {
        public string? Id { get; init; }
        public string? Name { get; init; }
        public string? GuildId { get; init; }
        public string? GuildName { get; init; }
        public string? AllianceId { get; init; }
        public string? AllianceName { get; init; }
        public string? Avatar { get; init; }
        public string? AvatarRing { get; init; }
        public ulong? KillFame { get; init; }
        public ulong? DeathFame { get; init; }
        public double? FameRatio { get; init; }

        [JsonPropertyName("totalKills")]
        public ulong? TotalKills { get; init; }

        [JsonPropertyName("gvgKills")]
        public ulong? GvgKills { get; init; }

        [JsonPropertyName("gvgWon")]
        public ulong? GvgWon { get; init; }
    }

    private sealed class PlayerDetailsResponse
    {
        public string? Id { get; init; }
        public string? Name { get; init; }
        public string? GuildId { get; init; }
        public string? GuildName { get; init; }
        public string? AllianceId { get; init; }
        public string? AllianceName { get; init; }
        public string? AllianceTag { get; init; }
        public string? Avatar { get; init; }
        public string? AvatarRing { get; init; }
        public long KillFame { get; init; }
        public long DeathFame { get; init; }
        public double FameRatio { get; init; }
        public LifetimeStatisticsResponse? LifetimeStatistics { get; init; }
    }

    private sealed class LifetimeStatisticsResponse
    {
        [JsonPropertyName("PvE")]
        public RegionStatisticsResponse? Pve { get; init; }

        public GatheringStatisticsResponse? Gathering { get; init; }
        public RegionStatisticsResponse? Crafting { get; init; }
        public int CrystalLeague { get; init; }
        public DateTimeOffset? Timestamp { get; init; }
    }

    private sealed class GatheringStatisticsResponse
    {
        public RegionStatisticsResponse? Fiber { get; init; }
        public RegionStatisticsResponse? Hide { get; init; }
        public RegionStatisticsResponse? Ore { get; init; }
        public RegionStatisticsResponse? Rock { get; init; }
        public RegionStatisticsResponse? Wood { get; init; }
        public RegionStatisticsResponse? All { get; init; }
    }

    private sealed class RegionStatisticsResponse
    {
        public ulong Total { get; init; }
        public ulong Royal { get; init; }
        public ulong Outlands { get; init; }
        public ulong Hellgate { get; init; }
    }

    private sealed class PlayerCombatEventResponse
    {
        public PlayerCombatParticipantResponse? Killer { get; init; }
        public PlayerCombatParticipantResponse? Victim { get; init; }
    }

    private sealed class PlayerCombatParticipantResponse
    {
        public string? Avatar { get; init; }
        public string? AvatarRing { get; init; }
    }
}

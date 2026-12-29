using System.Net.Http.Json;
using System.Text.Json.Serialization;
using StatisticsAnalysisTool.ApplicationCore.GameInfo;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public sealed class AlbionKillDeathClient
{
    public static readonly TimeSpan RefreshInterval = TimeSpan.FromMinutes(5);

    private readonly PlayerKillDeathCacheStore _cacheStore;
    private readonly HttpClient _httpClient;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);

    public AlbionKillDeathClient(
        HttpClient httpClient,
        PlayerKillDeathCacheStore cacheStore)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _cacheStore = cacheStore ?? throw new ArgumentNullException(nameof(cacheStore));
    }

    public async Task<DashboardKillDeathSnapshot> GetAsync(
        TrackingPlayerIdentity player,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(player);

        await _refreshLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var cached = MatchingCache(player);
            if (cached is not null && now - cached.LastUpdate < RefreshInterval)
            {
                return DashboardKillDeathCalculator.Calculate(
                    player,
                    cached.Events,
                    now,
                    cached.LastUpdate,
                    isCached: true);
            }

            try
            {
                var fetched = await FetchAsync(player, cancellationToken).ConfigureAwait(false);
                var merged = Merge(cached?.Events ?? [], fetched);
                var updated = new PlayerKillDeathCache(player, now, merged);
                _cacheStore.Save(updated);
                return DashboardKillDeathCalculator.Calculate(
                    player,
                    merged,
                    now,
                    now);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is HttpRequestException
                                           or TaskCanceledException
                                           or InvalidDataException
                                           or System.Text.Json.JsonException)
            {
                return DashboardKillDeathCalculator.Calculate(
                    player,
                    cached?.Events ?? [],
                    now,
                    cached?.LastUpdate,
                    isCached: cached is not null,
                    error: ex.Message);
            }
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    private PlayerKillDeathCache? MatchingCache(TrackingPlayerIdentity player)
    {
        return _cacheStore.Load(player);
    }

    private async Task<IReadOnlyList<PlayerKillDeathEvent>> FetchAsync(
        TrackingPlayerIdentity player,
        CancellationToken cancellationToken)
    {
        var baseUrl = AlbionGameInfoEndpoints.Resolve(player.Server)
            .GetLeftPart(UriPartial.Authority);
        var searchUrl = $"{baseUrl}/api/gameinfo/search?q={Uri.EscapeDataString(player.CharacterName)}";
        var search = await GetRequiredAsync<SearchResponse>(searchUrl, cancellationToken)
            .ConfigureAwait(false);
        var playerId = search.Players?
            .FirstOrDefault(x => string.Equals(
                x.Name,
                player.CharacterName,
                StringComparison.Ordinal))
            ?.Id;
        if (string.IsNullOrWhiteSpace(playerId))
        {
            throw new InvalidDataException(
                $"Albion did not return an exact player match for {player.CharacterName} on {player.Server}.");
        }

        var escapedPlayerId = Uri.EscapeDataString(playerId);
        var deathsTask = GetRequiredAsync<List<ApiKillDeathEvent>>(
            $"{baseUrl}/api/gameinfo/players/{escapedPlayerId}/deaths",
            cancellationToken);
        var killsTask = GetRequiredAsync<List<ApiKillDeathEvent>>(
            $"{baseUrl}/api/gameinfo/players/{escapedPlayerId}/topkills?range=month&offset=0",
            cancellationToken);
        var soloKillsTask = GetRequiredAsync<List<ApiKillDeathEvent>>(
            $"{baseUrl}/api/gameinfo/players/{escapedPlayerId}/solokills?range=month&offset=0",
            cancellationToken);

        await Task.WhenAll(deathsTask, killsTask, soloKillsTask).ConfigureAwait(false);
        return deathsTask.Result.Select(x => x.ToDomain(PlayerKillDeathEventKind.Death))
            .Concat(killsTask.Result.Select(x => x.ToDomain(PlayerKillDeathEventKind.Kill)))
            .Concat(soloKillsTask.Result.Select(x => x.ToDomain(PlayerKillDeathEventKind.SoloKill)))
            .ToArray();
    }

    private async Task<T> GetRequiredAsync<T>(
        string url,
        CancellationToken cancellationToken)
    {
        using var response = await _httpClient
            .GetAsync(url, cancellationToken)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content
                   .ReadFromJsonAsync<T>(cancellationToken: cancellationToken)
                   .ConfigureAwait(false)
               ?? throw new InvalidDataException($"Albion returned an empty response for {url}.");
    }

    private static IReadOnlyList<PlayerKillDeathEvent> Merge(
        IEnumerable<PlayerKillDeathEvent> existing,
        IEnumerable<PlayerKillDeathEvent> fetched)
    {
        return existing
            .Concat(fetched)
            .GroupBy(x => new { x.Kind, x.EventId, x.TimeStamp })
            .Select(x => x.Last())
            .OrderByDescending(x => x.TimeStamp)
            .ToArray();
    }

    private sealed record SearchResponse(
        [property: JsonPropertyName("players")] IReadOnlyList<SearchPlayer>? Players);

    private sealed record SearchPlayer(
        [property: JsonPropertyName("Id")] string? Id,
        [property: JsonPropertyName("Name")] string? Name);

    private sealed record ApiKillDeathEvent(
        long EventId,
        DateTimeOffset TimeStamp,
        ApiParticipant? Killer,
        ApiParticipant? Victim)
    {
        public PlayerKillDeathEvent ToDomain(PlayerKillDeathEventKind kind)
        {
            return new PlayerKillDeathEvent(
                kind,
                EventId,
                TimeStamp,
                Killer?.ToDomain(),
                Victim?.ToDomain());
        }
    }

    private sealed record ApiParticipant(
        double AverageItemPower,
        string? Name)
    {
        public PlayerKillDeathParticipant ToDomain()
        {
            return new PlayerKillDeathParticipant(Name, AverageItemPower);
        }
    }
}

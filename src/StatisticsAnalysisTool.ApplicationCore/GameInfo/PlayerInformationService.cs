using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.GameInfo;

public sealed class PlayerInformationService(IPlayerInformationSource source)
{
    public const int MinimumSearchLength = 3;

    private readonly IPlayerInformationSource _source = source
        ?? throw new ArgumentNullException(nameof(source));

    public async Task<PlayerInformationSearchState> SearchAsync(
        AlbionServerLocation server,
        string? query,
        CancellationToken cancellationToken = default)
    {
        if (query is null || query.Length < MinimumSearchLength)
        {
            return new PlayerInformationSearchState([]);
        }

        try
        {
            return new PlayerInformationSearchState(
                await _source.SearchAsync(server, query, cancellationToken)
                    .ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (
            cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return new PlayerInformationSearchState([], exception.Message);
        }
    }

    public Task<PlayerInformationLoadState> LoadSearchedPlayerAsync(
        AlbionServerLocation server,
        string? playerName,
        DateTimeOffset timestamp,
        CancellationToken cancellationToken = default) =>
        LoadAsync(
            server,
            playerName,
            timestamp,
            static (players, _) => players.FirstOrDefault(),
            exactMatchLineNumber: 0,
            cancellationToken);

    public Task<PlayerInformationLoadState> LoadLocalPlayerAsync(
        AlbionServerLocation server,
        string? playerName,
        int exactMatchLineNumber,
        DateTimeOffset timestamp,
        CancellationToken cancellationToken = default) =>
        LoadAsync(
            server,
            playerName,
            timestamp,
            SelectLocalPlayer,
            exactMatchLineNumber,
            cancellationToken);

    private async Task<PlayerInformationLoadState> LoadAsync(
        AlbionServerLocation server,
        string? playerName,
        DateTimeOffset timestamp,
        Func<
            IReadOnlyList<PlayerInformationSearchEntry>,
            PlayerSelection,
            PlayerInformationSearchEntry?> selector,
        int exactMatchLineNumber,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(playerName))
        {
            return new PlayerInformationLoadState(null);
        }

        try
        {
            var players = await _source
                .SearchAsync(server, playerName, cancellationToken)
                .ConfigureAwait(false);
            var selected = selector(
                players,
                new PlayerSelection(playerName, exactMatchLineNumber));
            if (selected is null || string.IsNullOrWhiteSpace(selected.Id))
            {
                return new PlayerInformationLoadState(null);
            }

            var details = await _source
                .GetDetailsAsync(server, selected.Id, cancellationToken)
                .ConfigureAwait(false);
            return new PlayerInformationLoadState(
                new PlayerInformationSnapshot(timestamp, selected, details));
        }
        catch (OperationCanceledException) when (
            cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return new PlayerInformationLoadState(null, exception.Message);
        }
    }

    private static PlayerInformationSearchEntry? SelectLocalPlayer(
        IReadOnlyList<PlayerInformationSearchEntry> players,
        PlayerSelection selection)
    {
        var exactMatchCount = players.Count(player =>
            string.Equals(
                player.Name,
                selection.PlayerName,
                StringComparison.Ordinal));
        if (exactMatchCount > 1 && selection.ExactMatchLineNumber > 0)
        {
            return players.ElementAtOrDefault(selection.ExactMatchLineNumber);
        }

        return players.FirstOrDefault(player =>
            string.Equals(
                player.Name,
                selection.PlayerName,
                StringComparison.Ordinal));
    }

    private sealed record PlayerSelection(
        string PlayerName,
        int ExactMatchLineNumber);
}

using System.Text.Json;
using StatisticsAnalysisTool.ApplicationCore.LossExplorer;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.LinuxDesktop.Services;

internal sealed class AlbionLossExplorerHttpDataSource : ICurrentLossExplorerDataSource
{
    private readonly HttpClient _httpClient;
    private readonly Func<AlbionServerLocation> _serverProvider;
    private readonly Func<AlbionServerLocation, Uri>? _dataApiBaseUriResolver;

    public AlbionLossExplorerHttpDataSource(
        HttpClient httpClient,
        Func<AlbionServerLocation> serverProvider,
        Func<AlbionServerLocation, Uri>? dataApiBaseUriResolver = null)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _serverProvider = serverProvider ?? throw new ArgumentNullException(nameof(serverProvider));
        _dataApiBaseUriResolver = dataApiBaseUriResolver;
    }

    public static (string GameInfoBaseUrl, string DataApiBaseUrl) ResolveServerEndpoints(
        AlbionServerLocation server,
        Func<AlbionServerLocation, Uri>? dataApiBaseUriResolver = null)
    {
        var gameInfoBaseUrl = server switch
        {
            AlbionServerLocation.America => "https://gameinfo.albiononline.com/",
            AlbionServerLocation.Asia => "https://gameinfo-sgp.albiononline.com/",
            AlbionServerLocation.Europe => "https://gameinfo-ams.albiononline.com/",
            _ => string.Empty
        };

        var dataApiBaseUrl = dataApiBaseUriResolver is not null && server != AlbionServerLocation.Unknown
            ? dataApiBaseUriResolver(server).AbsoluteUri.TrimEnd('/')
            : server switch
            {
                AlbionServerLocation.America => "https://west.albion-online-data.com/api/v2",
                AlbionServerLocation.Asia => "https://east.albion-online-data.com/api/v2",
                AlbionServerLocation.Europe => "https://europe.albion-online-data.com/api/v2",
                _ => string.Empty
            };

        return (gameInfoBaseUrl, dataApiBaseUrl);
    }

    public async Task<IReadOnlyList<CurrentLossExplorerEvent>?> GetEventsPageAsync(
        int limit,
        int offset,
        CancellationToken cancellationToken)
    {
        var (gameInfoBaseUrl, _) = ResolveServerEndpoints(_serverProvider(), _dataApiBaseUriResolver);
        if (string.IsNullOrWhiteSpace(gameInfoBaseUrl))
        {
            return null;
        }

        var url = CurrentLossExplorerApiParser.BuildEventsPageUrl(gameInfoBaseUrl, limit, offset);
        using var response = await _httpClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        return await CurrentLossExplorerApiParser.ParseEventsJsonAsync(stream, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<CurrentLossExplorerMarketPrice>?> GetPricesAsync(
        IReadOnlyCollection<string> itemUniqueNames,
        CancellationToken cancellationToken)
    {
        if (itemUniqueNames.Count == 0)
        {
            return [];
        }

        var (_, dataApiBaseUrl) = ResolveServerEndpoints(_serverProvider(), _dataApiBaseUriResolver);
        if (string.IsNullOrWhiteSpace(dataApiBaseUrl))
        {
            return null;
        }

        var url = CurrentLossExplorerApiParser.BuildPricesUrl(dataApiBaseUrl, itemUniqueNames);
        using var response = await _httpClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        return await ParsePricesJsonAsync(stream, cancellationToken).ConfigureAwait(false);
    }

    internal static async Task<IReadOnlyList<CurrentLossExplorerMarketPrice>> ParsePricesJsonAsync(
        Stream stream,
        CancellationToken cancellationToken = default)
    {
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
        return ParsePricesDocument(document);
    }

    internal static IReadOnlyList<CurrentLossExplorerMarketPrice> ParsePricesJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        using var document = JsonDocument.Parse(json);
        return ParsePricesDocument(document);
    }

    private static IReadOnlyList<CurrentLossExplorerMarketPrice> ParsePricesDocument(JsonDocument document)
    {
        if (document.RootElement.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var results = new List<CurrentLossExplorerMarketPrice>();
        foreach (var element in document.RootElement.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var itemId = element.TryGetProperty("item_id", out var idProp) && idProp.ValueKind == JsonValueKind.String
                ? idProp.GetString()
                : null;
            if (string.IsNullOrWhiteSpace(itemId))
            {
                continue;
            }

            var quality = element.TryGetProperty("quality", out var qProp) && qProp.TryGetInt32(out var q)
                ? q
                : 1;
            ulong sellMin = element.TryGetProperty("sell_price_min", out var sProp) && sProp.TryGetUInt64(out var s)
                ? s
                : 0;
            ulong buyMax = element.TryGetProperty("buy_price_max", out var bProp) && bProp.TryGetUInt64(out var b)
                ? b
                : 0;

            results.Add(new CurrentLossExplorerMarketPrice(itemId, quality, sellMin, buyMax));
        }

        return results;
    }
}

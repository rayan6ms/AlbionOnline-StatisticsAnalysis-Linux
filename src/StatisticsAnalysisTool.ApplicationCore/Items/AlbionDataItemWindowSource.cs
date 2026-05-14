using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StatisticsAnalysisTool.ApplicationCore.Items;

public sealed class AlbionDataItemWindowSource :
    IItemWindowRuntimeSource,
    IItemAlertPriceSource,
    IDisposable
{
    private readonly Uri _baseUri;
    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly Func<
        string,
        CancellationToken,
        Task<IReadOnlyList<ItemWindowMarketPrice>>> _localPriceSource;

    public AlbionDataItemWindowSource(
        Uri baseUri,
        Func<
            string,
            CancellationToken,
            Task<IReadOnlyList<ItemWindowMarketPrice>>>? localPriceSource = null,
        HttpClient? httpClient = null)
    {
        ArgumentNullException.ThrowIfNull(baseUri);
        if (!baseUri.IsAbsoluteUri)
        {
            throw new ArgumentException(
                "The Albion Data base URI must be absolute.",
                nameof(baseUri));
        }

        _baseUri = new Uri(
            baseUri.AbsoluteUri.EndsWith("/", StringComparison.Ordinal)
                ? baseUri.AbsoluteUri
                : baseUri.AbsoluteUri + "/");
        _localPriceSource = localPriceSource
            ?? ((_, _) => Task.FromResult<
                IReadOnlyList<ItemWindowMarketPrice>>([]));
        _ownsHttpClient = httpClient is null;
        _httpClient = httpClient ?? CreateClient();
    }

    public async Task<ItemWindowSourceResult<
        IReadOnlyList<ItemWindowMarketPrice>>> GetLocalPricesAsync(
        string itemUniqueName,
        CancellationToken cancellationToken)
    {
        try
        {
            var prices = await _localPriceSource(
                    itemUniqueName,
                    cancellationToken)
                .ConfigureAwait(false);
            return ItemWindowSourceResult<
                IReadOnlyList<ItemWindowMarketPrice>>.Success(prices);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            return ItemWindowSourceResult<
                IReadOnlyList<ItemWindowMarketPrice>>.Failure(
                exception.Message);
        }
    }

    public async Task<ItemWindowSourceResult<
        IReadOnlyList<ItemWindowMarketPrice>>> GetApiPricesAsync(
        string itemUniqueName,
        IReadOnlyList<string> locations,
        CancellationToken cancellationToken)
    {
        var path = "stats/prices/"
                   + Uri.EscapeDataString(itemUniqueName)
                   + "?locations=" + JoinQueryValues(locations)
                   + "&qualities=1,2,3,4,5";
        try
        {
            using var response = await _httpClient.GetAsync(
                    new Uri(_baseUri, path),
                    HttpCompletionOption.ResponseHeadersRead,
                    cancellationToken)
                .ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                return ItemWindowSourceResult<
                    IReadOnlyList<ItemWindowMarketPrice>>.TooManyRequests();
            }

            response.EnsureSuccessStatusCode();
            var values = await DeserializeAsync<List<MarketPriceDto>>(
                    response,
                    cancellationToken)
                .ConfigureAwait(false) ?? [];
            return ItemWindowSourceResult<
                IReadOnlyList<ItemWindowMarketPrice>>.Success(
                values.Select(ToMarketPrice).ToArray());
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            return ItemWindowSourceResult<
                IReadOnlyList<ItemWindowMarketPrice>>.Failure(
                exception.Message);
        }
    }

    public async Task<ItemWindowSourceResult<
        IReadOnlyList<ItemWindowMarketPrice>>> GetAlertPricesAsync(
        string itemUniqueName,
        CancellationToken cancellationToken)
    {
        var path = "stats/prices/"
                   + Uri.EscapeDataString(itemUniqueName);
        try
        {
            using var response = await _httpClient.GetAsync(
                    new Uri(_baseUri, path),
                    HttpCompletionOption.ResponseHeadersRead,
                    cancellationToken)
                .ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                return ItemWindowSourceResult<
                    IReadOnlyList<ItemWindowMarketPrice>>.TooManyRequests();
            }

            response.EnsureSuccessStatusCode();
            var values = await DeserializeAsync<List<MarketPriceDto>>(
                    response,
                    cancellationToken)
                .ConfigureAwait(false) ?? [];
            return ItemWindowSourceResult<
                IReadOnlyList<ItemWindowMarketPrice>>.Success(
                values.Select(ToMarketPrice).ToArray());
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            return ItemWindowSourceResult<
                IReadOnlyList<ItemWindowMarketPrice>>.Failure(
                exception.Message);
        }
    }

    public async Task<ItemWindowSourceResult<
        IReadOnlyList<ItemWindowMarketHistory>>> GetHistoryAsync(
        ItemWindowHistoryRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var path = "stats/history/"
                   + Uri.EscapeDataString(request.ItemUniqueName)
                   + "?locations=" + JoinQueryValues(request.ApiLocations)
                   + "&date=" + request.StartDate.ToString(
                       "yyyy-M-d",
                       CultureInfo.InvariantCulture)
                   + "&qualities=" + (int) request.Quality
                   + "&time-scale=" + request.TimeScaleHours;
        try
        {
            using var response = await _httpClient.GetAsync(
                    new Uri(_baseUri, path),
                    HttpCompletionOption.ResponseHeadersRead,
                    cancellationToken)
                .ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            var values = await DeserializeAsync<List<MarketHistoryDto>>(
                    response,
                    cancellationToken)
                .ConfigureAwait(false) ?? [];
            return ItemWindowSourceResult<
                IReadOnlyList<ItemWindowMarketHistory>>.Success(
                values.Select(ToMarketHistory).ToArray());
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            return ItemWindowSourceResult<
                IReadOnlyList<ItemWindowMarketHistory>>.Failure(
                exception.Message);
        }
    }

    public async Task<ItemWindowSourceResult<int>> GetGoldPriceAsync(
        CancellationToken cancellationToken)
    {
        try
        {
            using var response = await _httpClient.GetAsync(
                    new Uri(_baseUri, "stats/gold?count=1"),
                    HttpCompletionOption.ResponseHeadersRead,
                    cancellationToken)
                .ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            var values = await DeserializeAsync<List<GoldPriceDto>>(
                    response,
                    cancellationToken)
                .ConfigureAwait(false) ?? [];
            return ItemWindowSourceResult<int>.Success(
                values.FirstOrDefault()?.Price ?? 0);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return ItemWindowSourceResult<int>.Success(0);
        }
    }

    public void Dispose()
    {
        if (_ownsHttpClient)
        {
            _httpClient.Dispose();
        }
    }

    private static HttpClient CreateClient()
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip
                                     | DecompressionMethods.Deflate
        };
        var client = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(300)
        };
        client.DefaultRequestHeaders.AcceptEncoding.Add(
            new StringWithQualityHeaderValue("gzip"));
        return client;
    }

    private static string JoinQueryValues(IEnumerable<string> values) =>
        string.Join(",", values.Select(Uri.EscapeDataString));

    private static async Task<T?> DeserializeAsync<T>(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        await using var stream = await response.Content
            .ReadAsStreamAsync(cancellationToken)
            .ConfigureAwait(false);
        if (!response.Content.Headers.ContentEncoding.Contains(
                "gzip",
                StringComparer.OrdinalIgnoreCase))
        {
            return await JsonSerializer.DeserializeAsync<T>(
                    stream,
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }

        await using var gzip = new GZipStream(
            stream,
            CompressionMode.Decompress);
        return await JsonSerializer.DeserializeAsync<T>(
                gzip,
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);
    }

    private static ItemWindowMarketPrice ToMarketPrice(MarketPriceDto value) =>
        new(
            value.ItemTypeId ?? string.Empty,
            value.City ?? string.Empty,
            value.QualityLevel,
            value.SellPriceMin,
            value.SellPriceMinDate,
            value.SellPriceMax,
            value.SellPriceMaxDate,
            value.BuyPriceMin,
            value.BuyPriceMinDate,
            value.BuyPriceMax,
            value.BuyPriceMaxDate);

    private static ItemWindowMarketHistory ToMarketHistory(
        MarketHistoryDto value) =>
        new(
            value.Location ?? string.Empty,
            value.ItemTypeId ?? string.Empty,
            value.QualityLevel,
            value.Data?.Select(point => new ItemWindowMarketHistoryPoint(
                    point.ItemCount,
                    point.AveragePrice,
                    point.Timestamp))
                .ToArray());

    private sealed class MarketPriceDto
    {
        [JsonPropertyName("item_id")]
        public string? ItemTypeId { get; init; }

        [JsonPropertyName("city")]
        public string? City { get; init; }

        [JsonPropertyName("quality")]
        public int QualityLevel { get; init; }

        [JsonPropertyName("sell_price_min")]
        public ulong SellPriceMin { get; init; }

        [JsonPropertyName("sell_price_min_date")]
        public DateTime SellPriceMinDate { get; init; }

        [JsonPropertyName("sell_price_max")]
        public ulong SellPriceMax { get; init; }

        [JsonPropertyName("sell_price_max_date")]
        public DateTime SellPriceMaxDate { get; init; }

        [JsonPropertyName("buy_price_min")]
        public ulong BuyPriceMin { get; init; }

        [JsonPropertyName("buy_price_min_date")]
        public DateTime BuyPriceMinDate { get; init; }

        [JsonPropertyName("buy_price_max")]
        public ulong BuyPriceMax { get; init; }

        [JsonPropertyName("buy_price_max_date")]
        public DateTime BuyPriceMaxDate { get; init; }
    }

    private sealed class MarketHistoryDto
    {
        [JsonPropertyName("location")]
        public string? Location { get; init; }

        [JsonPropertyName("item_id")]
        public string? ItemTypeId { get; init; }

        [JsonPropertyName("quality")]
        public int QualityLevel { get; init; }

        [JsonPropertyName("data")]
        public IReadOnlyList<MarketHistoryPointDto>? Data { get; init; }
    }

    private sealed class MarketHistoryPointDto
    {
        [JsonPropertyName("item_count")]
        public int ItemCount { get; init; }

        [JsonPropertyName("avg_price")]
        public int AveragePrice { get; init; }

        [JsonPropertyName("timestamp")]
        public DateTime Timestamp { get; init; }
    }

    private sealed class GoldPriceDto
    {
        [JsonPropertyName("price")]
        public int Price { get; init; }
    }
}

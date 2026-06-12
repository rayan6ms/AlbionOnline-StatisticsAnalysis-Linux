using System.Net;
using System.Text;
using System.Text.Json;

namespace StatisticsAnalysisTool.LinuxDesktop.Services;

internal sealed class ItemWindowFixtureHttpMessageHandler(
    DateTimeOffset observedAt) : HttpMessageHandler
{
    private int _priceRequestCount;

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var uri = request.RequestUri
                  ?? throw new InvalidOperationException(
                      "The fixture request URI is missing.");
        var json = uri.AbsolutePath switch
        {
            var path when path.EndsWith("/stats/gold", StringComparison.Ordinal)
                => "[{\"price\":3125}]",
            var path when path.Contains("/stats/history/", StringComparison.Ordinal)
                => CreateHistory(uri),
            var path when path.Contains("/stats/prices/", StringComparison.Ordinal)
                => CreatePrices(path, Interlocked.Increment(
                    ref _priceRequestCount)),
            _ => "[]"
        };
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        });
    }

    private string CreatePrices(string path, int requestNumber)
    {
        var item = Uri.UnescapeDataString(path[(path.LastIndexOf('/') + 1)..]);
        var cities = new[]
        {
            "Caerleon", "Thetford", "Fort Sterling", "Lymhurst",
            "Bridgewatch", "Martlock", "Brecilien", "Black Market",
            "Forest Cross", "Swamp Cross", "Steppe Cross",
            "Highland Cross", "Mountain Cross", "Smuggler's Den"
        };
        var rows = new List<object>();
        for (var cityIndex = 0; cityIndex < cities.Length; cityIndex++)
        {
            for (var quality = 1; quality <= 5; quality++)
            {
                var basePrice = 420_000UL
                                + (ulong)(cityIndex * 17_500)
                                + (ulong)(quality * 46_000)
                                + (ulong)((requestNumber - 1) * 1_000);
                rows.Add(new
                {
                    item_id = item,
                    city = cities[cityIndex],
                    quality,
                    sell_price_min = basePrice,
                    sell_price_min_date = observedAt.UtcDateTime.AddMinutes(
                        -(cityIndex + quality)),
                    sell_price_max = basePrice + 38_000,
                    sell_price_max_date = observedAt.UtcDateTime.AddMinutes(
                        -(cityIndex + quality + 2)),
                    buy_price_min = basePrice - 72_000,
                    buy_price_min_date = observedAt.UtcDateTime.AddMinutes(
                        -(cityIndex + quality + 4)),
                    buy_price_max = basePrice - 21_000,
                    buy_price_max_date = observedAt.UtcDateTime.AddMinutes(
                        -(cityIndex + quality + 1))
                });
            }
        }

        return JsonSerializer.Serialize(rows);
    }

    private string CreateHistory(Uri uri)
    {
        var item = Uri.UnescapeDataString(
            uri.AbsolutePath[(uri.AbsolutePath.LastIndexOf('/') + 1)..]);
        var quality = ParseQuality(uri.Query);
        var cities = new[] { "Caerleon", "Thetford", "Lymhurst", "Martlock" };
        return JsonSerializer.Serialize(cities.Select((city, cityIndex) => new
        {
            location = city,
            item_id = item,
            quality,
            data = Enumerable.Range(0, 8).Select(index => new
            {
                item_count = 5 + index,
                avg_price = 450_000 + cityIndex * 25_000 + index * 12_500,
                timestamp = observedAt.UtcDateTime.AddDays(index - 7)
            })
        }));
    }

    private static int ParseQuality(string query)
    {
        const string marker = "qualities=";
        var start = query.IndexOf(marker, StringComparison.Ordinal);
        if (start < 0)
        {
            return 1;
        }

        start += marker.Length;
        var end = query.IndexOf('&', start);
        var value = end < 0 ? query[start..] : query[start..end];
        return int.TryParse(value, out var quality) ? quality : 1;
    }
}

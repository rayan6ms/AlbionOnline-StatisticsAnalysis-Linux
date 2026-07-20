using System.Net;
using System.Text;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Items;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public sealed class AlbionDataItemWindowSourceTests
{
    [Test]
    public async Task Source_MapsLocalPricesAndAllServerScopedApiShapes()
    {
        var handler = new QueueHandler(
            Json("""
                 [{"item_id":"T4_MAIN_SWORD","city":"Caerleon",
                 "quality":1,"sell_price_min":100,
                 "sell_price_min_date":"2026-08-07T10:00:00Z",
                 "sell_price_max":200,
                 "sell_price_max_date":"2026-08-07T11:00:00Z",
                 "buy_price_min":50,
                 "buy_price_min_date":"2026-08-07T09:00:00Z",
                 "buy_price_max":75,
                 "buy_price_max_date":"2026-08-07T08:00:00Z"}]
                 """),
            Json("""
                 [{"location":"Caerleon","item_id":"T4_MAIN_SWORD",
                 "quality":1,"data":[{"item_count":2,"avg_price":123,
                 "timestamp":"2026-08-07T12:00:00Z"}]}]
                 """),
            Json("[{\"price\":4321}]"));
        using var client = new HttpClient(handler);
        var localCalls = 0;
        using var source = new AlbionDataItemWindowSource(
            new Uri("https://west.example/api/v2"),
            (item, _) =>
            {
                item.Should().Be("T4_MAIN_SWORD");
                localCalls++;
                return Task.FromResult<IReadOnlyList<ItemWindowMarketPrice>>(
                    []);
            },
            client);

        var local = await source.GetLocalPricesAsync(
            "T4_MAIN_SWORD",
            CancellationToken.None);
        var prices = await source.GetApiPricesAsync(
            "T4_MAIN_SWORD",
            ["Fort Sterling", "Caerleon"],
            CancellationToken.None);
        var history = await source.GetHistoryAsync(
            new ItemWindowHistoryRequest(
                "T4_MAIN_SWORD",
                [],
                ["Fort Sterling", "Caerleon"],
                new DateTime(2026, 7, 8),
                ItemWindowQuality.Normal,
                24),
            CancellationToken.None);
        var gold = await source.GetGoldPriceAsync(CancellationToken.None);

        local.Status.Should().Be(ItemWindowSourceStatus.Success);
        localCalls.Should().Be(1);
        prices.Value.Should().ContainSingle().Which.Should().Match<
            ItemWindowMarketPrice>(value =>
                value.ItemTypeId == "T4_MAIN_SWORD"
                && value.City == "Caerleon"
                && value.SellPriceMin == 100
                && value.BuyPriceMax == 75);
        history.Value.Should().ContainSingle().Which.Data.Should()
            .ContainSingle().Which.AveragePrice.Should().Be(123);
        gold.Value.Should().Be(4321);
        handler.Requests.Select(uri => uri.PathAndQuery).Should().Equal(
            "/api/v2/stats/prices/T4_MAIN_SWORD?locations="
            + "Fort%20Sterling,Caerleon&qualities=1,2,3,4,5",
            "/api/v2/stats/history/T4_MAIN_SWORD?locations="
            + "Fort%20Sterling,Caerleon&date=2026-7-8&qualities=1&time-scale=24",
            "/api/v2/stats/gold?count=1");
    }

    [Test]
    public async Task Price429_IsVisibleButHistory429AndGoldFailureAreInheritedNulls()
    {
        var handler = new QueueHandler(
            new HttpResponseMessage(HttpStatusCode.TooManyRequests),
            new HttpResponseMessage(HttpStatusCode.TooManyRequests),
            new HttpResponseMessage(HttpStatusCode.InternalServerError));
        using var source = new AlbionDataItemWindowSource(
            new Uri("https://europe.example/api/v2/"),
            httpClient: new HttpClient(handler));

        var price = await source.GetApiPricesAsync(
            "T4_MAIN_SWORD",
            [],
            CancellationToken.None);
        var history = await source.GetHistoryAsync(
            new ItemWindowHistoryRequest(
                "T4_MAIN_SWORD",
                [],
                [],
                new DateTime(2026, 7, 8),
                ItemWindowQuality.Normal,
                24),
            CancellationToken.None);
        var gold = await source.GetGoldPriceAsync(CancellationToken.None);

        price.Status.Should().Be(ItemWindowSourceStatus.TooManyRequests);
        history.Status.Should().Be(ItemWindowSourceStatus.Failure,
            "Windows swallows every History HTTP failure, including 429");
        gold.Status.Should().Be(ItemWindowSourceStatus.Success);
        gold.Value.Should().Be(0,
            "Windows converts a failed gold request into an empty response");
    }

    [Test]
    public async Task AlertPrices_UseTheExactUnfilteredWindowsEndpoint()
    {
        var handler = new QueueHandler(Json("[]"));
        using var source = new AlbionDataItemWindowSource(
            new Uri("https://europe.example/api/v2/"),
            httpClient: new HttpClient(handler));

        var result = await source.GetAlertPricesAsync(
            "T4_MAIN_SWORD@1",
            CancellationToken.None);

        result.Status.Should().Be(ItemWindowSourceStatus.Success);
        handler.Requests.Select(uri => uri.PathAndQuery).Should().Equal(
            "/api/v2/stats/prices/T4_MAIN_SWORD%401");
    }

    private static HttpResponseMessage Json(string value) => new(
        HttpStatusCode.OK)
    {
        Content = new StringContent(value, Encoding.UTF8, "application/json")
    };

    private sealed class QueueHandler(params HttpResponseMessage[] responses)
        : HttpMessageHandler
    {
        private readonly Queue<HttpResponseMessage> _responses = new(responses);

        public List<Uri> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!);
            return Task.FromResult(_responses.Dequeue());
        }
    }
}

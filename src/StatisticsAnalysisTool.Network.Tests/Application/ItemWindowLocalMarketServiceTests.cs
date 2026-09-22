using System.Text.Json;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Items;
using StatisticsAnalysisTool.ApplicationCore.Trade;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public sealed class ItemWindowLocalMarketServiceTests
{
    private static readonly DateTimeOffset CaptureStartedAt = new(
        2026,
        8,
        7,
        12,
        0,
        0,
        TimeSpan.Zero);

    [Test]
    public async Task Apply_ProjectsExactSellAndBuyRangesAndIgnoresReplay()
    {
        var directory = CreateDirectory();
        try
        {
            var service = await CreateService(directory);
            var expires = CaptureStartedAt.UtcDateTime.AddDays(30);
            var snapshot = Snapshot(
                new TrackingMarketEvent(
                    1,
                    CaptureStartedAt,
                    TrackingMarketEventKind.OffersSnapshot)
                {
                    ClusterIndex = "3005",
                    AuctionEntriesJson =
                    [
                        Auction("T4_MAIN_SWORD", 1, 100, expires),
                        Auction("T4_MAIN_SWORD", 1, 200, expires)
                    ]
                },
                new TrackingMarketEvent(
                    2,
                    CaptureStartedAt.AddSeconds(1),
                    TrackingMarketEventKind.BuyOrdersSnapshot)
                {
                    ClusterIndex = "3005",
                    AuctionEntriesJson =
                    [
                        Auction("T4_BAG", 2, 75, expires),
                        Auction("T4_BAG", 2, 25, expires)
                    ]
                });

            var first = await service.ApplyAsync(snapshot);
            var replay = await service.ApplyAsync(snapshot);

            first.Prices.Should().HaveCount(2);
            var sell = first.Prices.Single(price =>
                price.ItemTypeId == "T4_MAIN_SWORD");
            sell.City.Should().Be("3005");
            sell.SellPriceMin.Should().Be(100);
            sell.SellPriceMax.Should().Be(200);
            var buy = first.Prices.Single(price =>
                price.ItemTypeId == "T4_BAG");
            buy.City.Should().Be("CaerleonMarket",
                "Windows stores an isolated buy row using enum text");
            buy.BuyPriceMin.Should().Be(25);
            buy.BuyPriceMax.Should().Be(75);
            replay.Prices.Should().Equal(first.Prices);
            replay.LatestEventSequence.Should().Be(2);
            replay.HasSequenceGap.Should().BeFalse();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task Apply_PreservesNewerTimestampRangeOverwriteQuirkAndGap()
    {
        var directory = CreateDirectory();
        try
        {
            var service = await CreateService(directory);
            var earlier = CaptureStartedAt.UtcDateTime.AddDays(30);
            var later = earlier.AddHours(1);
            var state = await service.ApplyAsync(Snapshot(
                new TrackingMarketEvent(
                    2,
                    CaptureStartedAt,
                    TrackingMarketEventKind.OffersSnapshot)
                {
                    ClusterIndex = "1002",
                    AuctionEntriesJson =
                    [
                        Auction("T4_CAPE", 1, 100, earlier),
                        Auction("T4_CAPE", 1, 500, later)
                    ]
                }));

            state.HasSequenceGap.Should().BeTrue();
            state.Prices.Should().ContainSingle().Which.Should().Match<
                ItemWindowMarketPrice>(price =>
                price.SellPriceMin == 500
                && price.SellPriceMax == 500
                && price.SellPriceMinDate == later.AddDays(-30));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task Store_RoundTripsWindowsShapeAndExpiresOnlyOnSave()
    {
        var directory = CreateDirectory();
        try
        {
            var path = Path.Combine(directory, "Market.json");
            var store = new ItemWindowLocalMarketStore(path);
            var now = CaptureStartedAt.UtcDateTime;
            var current = Price("T4_MAIN_SWORD", "3005", now.AddDays(-29));
            var expired = Price("T4_BAG", "1002", now.AddDays(-31));

            var save = await store.SaveAsync([current, expired], now);
            var load = await store.LoadAsync();

            save.Status.Should().Be(ItemWindowLocalMarketSaveStatus.Saved);
            save.SavedCount.Should().Be(1);
            load.Status.Should().Be(ItemWindowLocalMarketLoadStatus.Loaded);
            load.Prices.Should().ContainSingle().Which.Should().Be(current);
            var json = await File.ReadAllTextAsync(path);
            json.Should().Contain("\"UniqueName\": \"T4_MAIN_SWORD\"");
            json.Should().Contain("\"QualityLevel\": 1");
            if (OperatingSystem.IsLinux())
            {
                File.GetUnixFileMode(path).Should().Be(
                    UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task Store_LoadMergesAliasesAndCountsEquivalentDuplicates()
    {
        var directory = CreateDirectory();
        try
        {
            var path = Path.Combine(directory, "Market.json");
            var date = CaptureStartedAt.UtcDateTime;
            await File.WriteAllTextAsync(path, JsonSerializer.Serialize(new[]
            {
                Dto("T4_MAIN_SWORD", "Caerleon", 100, date),
                Dto("T4_MAIN_SWORD", "3005", 100, date),
                Dto("T4_MAIN_SWORD", "3013-Auction2", 250,
                    date.AddHours(1))
            }));

            var load = await new ItemWindowLocalMarketStore(path).LoadAsync();

            load.IgnoredDuplicateCount.Should().Be(1);
            load.Prices.Should().ContainSingle().Which.SellPriceMin.Should()
                .Be(250,
                    "the newer timestamp overwrites both Windows range ends");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static async Task<ItemWindowLocalMarketService> CreateService(
        string directory) =>
        await ItemWindowLocalMarketService.CreateAsync(
            new ItemWindowLocalMarketStore(
                Path.Combine(directory, "Market.json")));

    private static TrackingPacketSnapshot Snapshot(
        params TrackingMarketEvent[] events) => new(
        CaptureStartedAt.AddMinutes(1),
        0,
        0,
        0,
        [],
        [],
        [],
        [],
        [])
    {
        CaptureStartedAt = CaptureStartedAt,
        MarketEvents = events,
        LatestMarketEventSequence = events.Length == 0
            ? null
            : events.Max(marketEvent => marketEvent.Sequence)
    };

    private static string Auction(
        string item,
        int quality,
        long silver,
        DateTime expires) =>
        JsonSerializer.Serialize(new TradeAuctionEntry
        {
            ItemTypeId = item,
            QualityLevel = quality,
            UnitPriceSilver = silver * 10_000,
            Expires = expires
        });

    private static ItemWindowMarketPrice Price(
        string item,
        string city,
        DateTime date) => new(
        item,
        city,
        1,
        100,
        date,
        100,
        date,
        0,
        DateTime.MinValue,
        0,
        DateTime.MinValue);

    private static object Dto(
        string item,
        string city,
        ulong price,
        DateTime date) => new
    {
        UniqueName = item,
        City = city,
        QualityLevel = 1,
        SellPriceMin = price,
        SellPriceMinDate = date,
        SellPriceMax = price,
        SellPriceMaxDate = date,
        BuyPriceMin = 0,
        BuyPriceMinDate = DateTime.MinValue,
        BuyPriceMax = 0,
        BuyPriceMaxDate = DateTime.MinValue
    };

    private static string CreateDirectory()
    {
        var path = Path.Combine(
            Path.GetTempPath(),
            "sat-item-local-tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }
}

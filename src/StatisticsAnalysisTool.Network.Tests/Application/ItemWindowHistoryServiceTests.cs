using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Items;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public sealed class ItemWindowHistoryServiceTests
{
    private static readonly DateTime Now = new(
        2026,
        8,
        7,
        12,
        30,
        0,
        DateTimeKind.Local);

    [Test]
    public void CreateRequest_UsesCheckedDisplayOrderAndExactWindow()
    {
        var saved = ItemWindowMarketService.CreateLocationFilters()
            .Select(filter => new ItemWindowLocationFilterState(
                filter.Location,
                false))
            .Concat(
            [
                new(ItemWindowMarketLocation.SmugglersDen, true),
                new(ItemWindowMarketLocation.CaerleonMarket, true)
            ]);

        var request = ItemWindowHistoryService.CreateRequest(
            "T4_MAIN_SWORD",
            saved,
            Now,
            ItemWindowQuality.Excellent);

        request.ItemUniqueName.Should().Be("T4_MAIN_SWORD");
        request.Locations.Should().Equal(
            ItemWindowMarketLocation.CaerleonMarket,
            ItemWindowMarketLocation.SmugglersDen);
        request.ApiLocations.Should().Equal("Caerleon", "SmugglersNetwork");
        request.StartDate.Should().Be(Now.AddDays(-30));
        request.StartDate.Kind.Should().Be(DateTimeKind.Local);
        request.Quality.Should().Be(ItemWindowQuality.Excellent);
        request.TimeScaleHours.Should().Be(24);
    }

    [Test]
    public void NormalizeApiHistory_SelectsNewestWholeCityOrPortalSeries()
    {
        var unrelated = History("Caerleon", 1, Point(1, 100));
        var city = History(
            "Fort Sterling",
            1,
            Point(5, 500),
            Point(1, 100));
        var portal = History(
            "Fort Sterling Portal",
            1,
            Point(6, 60));

        var normalized = ItemWindowHistoryService.NormalizeApiHistory(
            [unrelated, city, portal]);

        normalized.Should().HaveCount(2);
        normalized[0].Should().BeSameAs(unrelated);
        normalized[1].Location.Should().Be("Fort Sterling");
        normalized[1].Data.Should().ContainSingle()
            .Which.AveragePrice.Should().Be(60,
                "History keeps the whole series with the newest last point");
    }

    [Test]
    public void NormalizeApiHistory_KeepsFirstSeriesOnTimestampTie()
    {
        var city = History("Lymhurst", 2, Point(5, 100));
        var portal = History("Lymhurst Portal", 2, Point(5, 200));

        var normalized = ItemWindowHistoryService.NormalizeApiHistory(
            [city, portal]);

        normalized.Should().ContainSingle();
        normalized[0].Location.Should().Be("Lymhurst");
        normalized[0].Data.Should().ContainSingle()
            .Which.AveragePrice.Should().Be(100);
    }

    [Test]
    public void NormalizeApiHistory_NormalizesAndMergesSmugglersNetworks()
    {
        var first = History(
            "Willowshade Hills Smugglers Network",
            3,
            Point(2, 100));
        var second = History(
            "BLACKBANK-2310",
            3,
            Point(4, 200));

        var normalized = ItemWindowHistoryService.NormalizeApiHistory(
            [first, second]);

        normalized.Should().ContainSingle();
        normalized[0].Location.Should().Be("Smuggler's Den");
        normalized[0].Data.Should().ContainSingle()
            .Which.AveragePrice.Should().Be(200);
    }

    [Test]
    public void NormalizeApiHistory_PreservesNullOrEmptyFirstSeries()
    {
        var nullFirst = History(
            "Thetford",
            1,
            (IReadOnlyList<ItemWindowMarketHistoryPoint>?) null);
        var populated = History("Thetford Portal", 1, Point(5, 500));

        var normalized = ItemWindowHistoryService.NormalizeApiHistory(
            [nullFirst, populated]);

        normalized.Should().ContainSingle();
        normalized[0].Data.Should().BeNull(
            "the lifted WPF timestamp comparison cannot replace a null first series");

        var emptyFirst = ItemWindowHistoryService.NormalizeApiHistory(
            [History("Martlock", 1), History("Martlock Portal", 1, Point(6, 600))]);
        emptyFirst.Should().ContainSingle();
        emptyFirst[0].Data.Should().BeEmpty(
            "the lifted WPF timestamp comparison cannot replace an empty first series");
    }

    [Test]
    public void NormalizeApiHistory_LeavesEmptyItemIdentitiesInSourceOrder()
    {
        var city = History("Bridgewatch", 1, Point(1, 100)) with
        {
            ItemTypeId = string.Empty
        };
        var portal = History("Bridgewatch Portal", 1, Point(2, 200)) with
        {
            ItemTypeId = string.Empty
        };

        var normalized = ItemWindowHistoryService.NormalizeApiHistory(
            [city, portal]);

        normalized.Should().HaveCount(2);
        normalized.Select(history => history.Location).Should()
            .Equal("Bridgewatch", "Bridgewatch");
        normalized[0].Data.Should().ContainSingle()
            .Which.AveragePrice.Should().Be(100);
        normalized[1].Data.Should().ContainSingle()
            .Which.AveragePrice.Should().Be(200);
    }

    [Test]
    public void CreateProjection_PreservesSeriesOrderLabelsAndIndependentX()
    {
        var projection = ItemWindowHistoryService.CreateProjection(
            [
                History(
                    "Caerleon",
                    1,
                    Point(2, 200),
                    Point(1, 100)),
                History(
                    "Martlock",
                    1,
                    Point(1, 300),
                    Point(3, 400)),
                History(
                    "Brecilien",
                    1,
                    (IReadOnlyList<ItemWindowMarketHistoryPoint>?) null)
            ],
            "en-US",
            location => $"Resolved {location}");

        projection.Series.Select(series => series.Name).Should().Equal(
            "Resolved Caerleon",
            "Resolved Martlock",
            "Resolved Brecilien");
        projection.Series[0].Points.Select(point => point.X).Should()
            .Equal(0, 1);
        projection.Series[0].Points.Select(point => point.AveragePrice).Should()
            .Equal(100, 200);
        projection.Series[1].Points.Select(point => point.X).Should()
            .Equal(0, 1);
        projection.Series[2].Points.Should().BeEmpty();
        projection.Labels.Should().Equal(
            At(1).ToString("g", System.Globalization.CultureInfo.GetCultureInfo("en-US")),
            At(2).ToString("g", System.Globalization.CultureInfo.GetCultureInfo("en-US")),
            At(3).ToString("g", System.Globalization.CultureInfo.GetCultureInfo("en-US")));
        projection.LabelsRotation.Should().Be(15);
        projection.UnitWidthTicks.Should().Be(TimeSpan.FromDays(1).Ticks);
    }

    private static ItemWindowMarketHistory History(
        string location,
        int quality,
        params ItemWindowMarketHistoryPoint[] data)
    {
        return History(location, quality, (IReadOnlyList<
            ItemWindowMarketHistoryPoint>?) data);
    }

    private static ItemWindowMarketHistory History(
        string location,
        int quality,
        IReadOnlyList<ItemWindowMarketHistoryPoint>? data)
    {
        return new ItemWindowMarketHistory(
            location,
            "T4_MAIN_SWORD",
            quality,
            data);
    }

    private static ItemWindowMarketHistoryPoint Point(int hours, int price)
    {
        return new ItemWindowMarketHistoryPoint(1, price, At(hours));
    }

    private static DateTime At(int hours)
    {
        return new DateTime(
            2026,
            8,
            1,
            0,
            0,
            0,
            DateTimeKind.Utc).AddHours(hours);
    }
}

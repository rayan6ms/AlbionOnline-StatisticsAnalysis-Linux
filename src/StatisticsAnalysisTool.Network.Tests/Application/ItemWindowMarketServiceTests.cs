using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Items;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public sealed class ItemWindowMarketServiceTests
{
    private static readonly DateTime BaseTime = new(
        2026,
        8,
        7,
        12,
        0,
        0,
        DateTimeKind.Utc);

    [Test]
    public void CreateLocationFilters_PreservesWindowsInventoryAndSavedState()
    {
        var filters = ItemWindowMarketService.CreateLocationFilters(
            [
                new(ItemWindowMarketLocation.SmugglersDen, false),
                new(ItemWindowMarketLocation.CaerleonMarket, false),
                new(ItemWindowMarketLocation.CaerleonMarket, true)
            ],
            StringComparer.Ordinal);

        filters.Select(filter => filter.ParameterName).Should().Equal(
            "Black Market",
            "Brecilien",
            "Bridgewatch",
            "Caerleon",
            "Forest Cross",
            "Fort Sterling",
            "Highland Cross",
            "Lymhurst",
            "Martlock",
            "Mountain Cross",
            "Smugglers Den",
            "Steppe Cross",
            "Swamp Cross",
            "Thetford");
        filters.Should().HaveCount(14);
        filters.Single(filter =>
                filter.Location == ItemWindowMarketLocation.CaerleonMarket)
            .IsChecked.Should().BeTrue("the last persisted duplicate wins");
        filters.Single(filter =>
                filter.Location == ItemWindowMarketLocation.SmugglersDen)
            .Should().Match<ItemWindowLocationFilter>(filter =>
                !filter.IsChecked
                && filter.DisplayName == "Smuggler's Den");
    }

    [Test]
    public void LocationContract_PreservesWindowsAliasesAndApiParameters()
    {
        ItemWindowMarketService.ResolveLocation("4002").Should()
            .Be(ItemWindowMarketLocation.FortSterlingMarket);
        ItemWindowMarketService.ResolveLocation("Fort Sterling Portal").Should()
            .Be(ItemWindowMarketLocation.FortSterlingPortal);
        ItemWindowMarketService.ResolveLocation("3013-Auction2").Should()
            .Be(ItemWindowMarketLocation.CaerleonMarket);
        ItemWindowMarketService.ResolveLocation("@BLACK_MARKET").Should()
            .Be(ItemWindowMarketLocation.BlackMarket);
        ItemWindowMarketService.ResolveLocation(
                "HIDEOUT@Willowshade Hills Smugglers Network")
            .Should().Be(ItemWindowMarketLocation.SmugglersDen);
        ItemWindowMarketService.ResolveLocation("unknown").Should()
            .Be(ItemWindowMarketLocation.Unknown);

        ItemWindowMarketService.GetApiLocationParameters().Should().Equal(
            "Lymhurst", "Martlock", "FortSterling", "Thetford",
            "Bridgewatch", "Caerleon", "BlackMarket", "Brecilien",
            "SwampCross", "ForestCross", "SteppeCross", "HighlandCross",
            "MountainCross", "SmugglersNetwork");
    }

    [Test]
    public void NormalizeApiPrices_MergesCityAndPortalFieldsIndependently()
    {
        var city = Price(
            "Fort Sterling",
            sellMin: (100, 1),
            sellMax: (400, 4),
            buyMin: (200, 2),
            buyMax: (300, 1));
        var portal = Price(
            "Fort Sterling Portal",
            sellMin: (90, 3),
            sellMax: (500, 2),
            buyMin: (250, 4),
            buyMax: (350, 5));
        var caerleon = Price("Caerleon", quality: 2);

        var normalized = ItemWindowMarketService.NormalizeApiPrices(
            [city, portal, caerleon]);

        normalized.Should().HaveCount(2);
        normalized[0].Should().BeSameAs(caerleon);
        normalized[1].Should().Be(Price(
            "Fort Sterling",
            sellMin: (90, 3),
            sellMax: (400, 4),
            buyMin: (250, 4),
            buyMax: (350, 5)));
    }

    [Test]
    public void NormalizeApiPrices_UsesStrictDatesAndWindowsZeroDefaults()
    {
        var first = Price(
            "Lymhurst",
            sellMin: (777, 0),
            sellMax: (888, 0),
            buyMin: (999, 0),
            buyMax: (111, 0));

        var normalized = ItemWindowMarketService.NormalizeApiPrices([first]);

        normalized.Should().ContainSingle();
        normalized[0].SellPriceMin.Should().Be(0);
        normalized[0].SellPriceMax.Should().Be(0);
        normalized[0].BuyPriceMin.Should().Be(0);
        normalized[0].BuyPriceMax.Should().Be(0);
    }

    [Test]
    public void MergeSources_SelectsWholeNewestResponseAndKeepsLocalOnTie()
    {
        var local = Price(
            "Caerleon",
            sellMin: (100, 8),
            sellMax: (200, 5),
            buyMin: (300, 8),
            buyMax: (400, 4));
        var newerApi = Price(
            "Caerleon",
            sellMin: (10, 1),
            sellMax: (20, 2),
            buyMin: (30, 1),
            buyMax: (40, 6));

        ItemWindowMarketService.MergeSources([local], [newerApi])
            .Should().ContainSingle().Which.Should().BeSameAs(newerApi);

        var tiedApi = newerApi with
        {
            SellPriceMaxDate = At(5),
            BuyPriceMaxDate = At(4)
        };
        ItemWindowMarketService.MergeSources([local], [tiedApi])
            .Should().ContainSingle().Which.Should().BeSameAs(local);
    }

    [Test]
    public void CreateSnapshot_ConsolidatesAliasesAndProjectsExactVisibility()
    {
        var lymhurst = Price(
            "Lymhurst",
            sellMin: (100, 1),
            sellMax: (200, 1),
            buyMin: (300, 1),
            buyMax: (500, 3));
        var lymhurstAlias = Price(
            "1002",
            sellMin: (80, 4),
            sellMax: (250, 2),
            buyMin: (350, 2),
            buyMax: (600, 2));
        var laterLymhurstRowWithOlderValue = Price(
            "1000-HellDen",
            sellMin: (999, 1));
        var martlock = Price(
            "Martlock",
            sellMin: (70, 5),
            buyMax: (700, 5));
        var good = Price(
            "Lymhurst",
            quality: 2,
            sellMin: (150, 5),
            buyMax: (900, 5));

        var snapshot = ItemWindowMarketService.CreateSnapshot(
            [
                lymhurst,
                lymhurstAlias,
                laterLymhurstRowWithOlderValue,
                martlock,
                good
            ],
            [],
            [new(ItemWindowMarketLocation.MartlockMarket, false)],
            ItemWindowQuality.Normal);

        snapshot.MergedSourcePrices.Should().HaveCount(5);
        snapshot.MainPrices.Should().HaveCount(3);
        var visible = snapshot.MainPrices.Where(row => row.IsVisible).ToList();
        visible.Should().ContainSingle();
        visible[0].Location.Should().Be(ItemWindowMarketLocation.LymhurstMarket);
        visible[0].Price.SellPriceMin.Should().Be(80);
        visible[0].Price.SellPriceMax.Should().Be(250);
        visible[0].Price.BuyPriceMin.Should().Be(350);
        visible[0].Price.BuyPriceMax.Should().Be(500);
        visible[0].IsBestSellMinPrice.Should().BeTrue();
        visible[0].IsBestBuyMaxPrice.Should().BeTrue();

        var quality = snapshot.QualityPrices.Single(row =>
            row.Location == ItemWindowMarketLocation.LymhurstMarket);
        quality.IsVisible.Should().BeTrue();
        quality.Prices[ItemWindowQuality.Normal].SellPriceMin.Should().Be(999,
            "the WPF Quality tab overwrites repeated locations in source order");
        quality.Prices[ItemWindowQuality.Good].SellPriceMin.Should().Be(150);
        snapshot.QualityPrices.Single(row =>
                row.Location == ItemWindowMarketLocation.MartlockMarket)
            .IsVisible.Should().BeFalse();
    }

    [Test]
    public void CreateSnapshot_PreservesZeroBuyBestMarkerQuirk()
    {
        var snapshot = ItemWindowMarketService.CreateSnapshot(
            [Price("Caerleon"), Price("Martlock")],
            [],
            null,
            ItemWindowQuality.Normal);

        snapshot.MainPrices.Where(row => row.IsBestBuyMaxPrice)
            .Should().ContainSingle().Which.Location.Should()
            .Be(ItemWindowMarketLocation.CaerleonMarket);
        snapshot.MainPrices.Should().NotContain(row =>
            row.IsBestSellMinPrice);
    }

    private static ItemWindowMarketPrice Price(
        string city,
        int quality = 1,
        (ulong Value, int Hours) sellMin = default,
        (ulong Value, int Hours) sellMax = default,
        (ulong Value, int Hours) buyMin = default,
        (ulong Value, int Hours) buyMax = default)
    {
        return new ItemWindowMarketPrice(
            "T4_MAIN_SWORD",
            city,
            quality,
            sellMin.Value,
            At(sellMin.Hours),
            sellMax.Value,
            At(sellMax.Hours),
            buyMin.Value,
            At(buyMin.Hours),
            buyMax.Value,
            At(buyMax.Hours));
    }

    private static DateTime At(int hours)
    {
        return hours == 0 ? DateTime.MinValue : BaseTime.AddHours(hours);
    }
}

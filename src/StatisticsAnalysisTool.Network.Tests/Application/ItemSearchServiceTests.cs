using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Items;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public sealed class ItemSearchServiceTests
{
    private static readonly ItemCatalog Catalog = new(
    [
        Item(
            10,
            "T4_MAIN_SWORD",
            "Broadsword",
            "Espada Larga",
            4,
            0,
            "equipment",
            "weapon",
            "sword",
            "broadsword"),
        Item(
            11,
            "T4_MAIN_SWORD@1",
            "Broadsword",
            "Espada Larga",
            4,
            1,
            "equipment",
            "weapon",
            "sword",
            "broadsword"),
        Item(
            12,
            "T5_BAG",
            "Adept's Bag",
            "Bolsa do Adepto",
            5,
            0,
            "equipment",
            "accessories",
            "bag",
            "standard"),
        Item(
            13,
            "T3_WOOD",
            "Chestnut Logs",
            "Toras de Castanheiro",
            3,
            0,
            "resources",
            "resources",
            "wood",
            "logs")
    ]);

    [Test]
    public void Search_PreservesWpfBilingualNameAndCatalogOrder()
    {
        var result = new ItemSearchService().Search(
            Catalog,
            new ItemSearchQuery(SearchText: "broadsword"),
            "pt-BR");

        result.TotalCount.Should().Be(4);
        result.FilteredCount.Should().Be(2);
        result.Items.Select(x => x.Item.ItemIndex).Should().Equal(10, 11);
        result.Items[0].LocalizedName.Should().Be("Espada Larga");
        result.Items[0].EnglishName.Should().Be("Broadsword");
        result.Items[0].DisplayName.Should()
            .Be("Espada Larga\nBroadsword");
    }

    [Test]
    public void Search_EnglishDisplayDoesNotRepeatEnglishName()
    {
        var result = new ItemSearchService().Search(
            Catalog,
            new ItemSearchQuery(SearchText: "chestnut"),
            "en-US");

        result.Items.Should().ContainSingle();
        result.Items[0].DisplayName.Should().Be("Chestnut Logs");
    }

    [Test]
    public void Search_AppliesEveryExactCategoryTierAndLevelFilter()
    {
        var result = new ItemSearchService().Search(
            Catalog,
            new ItemSearchQuery(
                ShopCategory: "equipment",
                ShopSubCategory1: "weapon",
                ShopSubCategory2: "sword",
                ShopSubCategory3: "broadsword",
                Tier: 4,
                EnchantmentLevel: 1),
            "en-US");

        result.Items.Should().ContainSingle();
        result.Items[0].Item.UniqueName.Should().Be("T4_MAIN_SWORD@1");

        new ItemSearchService().Search(
                Catalog,
                new ItemSearchQuery(ShopCategory: "Equipment"),
                "en-US")
            .Items.Should().BeEmpty(
                "the WPF category comparison is case-sensitive");
    }

    [Test]
    public void Search_UsesAlertFilterBeforeFavoriteFilterAndProjectsState()
    {
        var observedAt = new DateTime(
            2026,
            8,
            7,
            12,
            0,
            0,
            DateTimeKind.Utc);
        var states = new Dictionary<string, ItemSearchItemState>(
            StringComparer.Ordinal)
        {
            ["T4_MAIN_SWORD"] = new(
                IsAlertActive: true,
                AlertMinSellPrice: 123_456,
                IsFavorite: false,
                EstimatedMarketValue: new EstimatedMarketValuePoint(
                    observedAt,
                    789_0000,
                    TrackingItemQuality.Excellent)),
            ["T5_BAG"] = new(IsFavorite: true)
        };

        var result = new ItemSearchService().Search(
            Catalog,
            new ItemSearchQuery(
                ShowOnlyItemsWithAlertOn: true,
                ShowOnlyFavorites: true),
            "en-US",
            states);

        result.Items.Should().ContainSingle();
        result.Items[0].Item.UniqueName.Should().Be("T4_MAIN_SWORD");
        result.Items[0].AlertMinSellPrice.Should().Be(123_456);
        result.Items[0].EstimatedMarketValue.Should().Be(789);
        result.Items[0].EstimatedMarketValueUpdatedAt.Should()
            .Be(new DateTimeOffset(observedAt));
    }

    [Test]
    public void TryCreateOpenRequest_UsesCanonicalIndexThenUniqueNameFallback()
    {
        ItemSearchService.TryCreateOpenRequest(
                Catalog,
                10,
                "T5_BAG",
                ItemWindowOpenMode.ReuseExistingWindow,
                out var indexed)
            .Should().BeTrue();
        indexed.Should().Be(new ItemWindowOpenRequest(
            new ItemReference(10, "T4_MAIN_SWORD"),
            ItemWindowOpenMode.ReuseExistingWindow));

        ItemSearchService.TryCreateOpenRequest(
                Catalog,
                0,
                "T5_BAG",
                ItemWindowOpenMode.OpenNewWindow,
                out var named)
            .Should().BeTrue();
        named!.Item.ItemIndex.Should().Be(12);

        ItemSearchService.TryCreateOpenRequest(
                Catalog,
                999,
                "MISSING",
                ItemWindowOpenMode.OpenNewWindow,
                out var missing)
            .Should().BeFalse();
        missing.Should().BeNull();
    }

    [Test]
    public void TryCreateOpenRequest_FromMetadataRejectsMissingItem()
    {
        ItemSearchService.TryCreateOpenRequest(
                Catalog.Entries[0],
                ItemWindowOpenMode.OpenNewWindow,
                out var request)
            .Should().BeTrue();
        request!.Item.Should().Be(new ItemReference(10, "T4_MAIN_SWORD"));

        ItemSearchService.TryCreateOpenRequest(
                null,
                ItemWindowOpenMode.OpenNewWindow,
                out var missing)
            .Should().BeFalse();
        missing.Should().BeNull();
    }

    private static ItemCatalogEntry Item(
        int index,
        string uniqueName,
        string english,
        string portuguese,
        int tier,
        int level,
        string category,
        string subCategory1,
        string subCategory2,
        string subCategory3)
    {
        return new ItemCatalogEntry(
            index,
            uniqueName,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["en-US"] = english,
                ["pt-BR"] = portuguese
            },
            tier,
            level,
            uniqueName,
            subCategory2,
            string.Empty)
        {
            ShopCategory = category,
            ShopSubCategory1 = subCategory1,
            ShopSubCategory3 = subCategory3
        };
    }
}

using System.Globalization;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Trade;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public sealed class CurrentTradeV10ReconciliationTests
{
    private static readonly DateTimeOffset BaseUtc =
        new(2026, 11, 26, 12, 0, 0, TimeSpan.Zero);

    [Test]
    public void MarketSession_RecordsGoldBuyAndSaleWithZeroTaxAndCorrectThresholds()
    {
        var session = new TradeSessionService();
        var market = new MarketTradeSessionService(session);
        var context = new MarketTradeCorrelationContext(
            IsTradeMonitoringActive: true,
            MarketTaxRate: 4.0);

        var buyResult = market.RecordGoldBuy(
            new GoldMarketTradeRequest(
                Quantity: 100,
                InternalTotalPrice: 5_000_000_000, // 500,000 silver total -> 5,000/gold
                ClusterIndex: "1002",
                ObservedAt: BaseUtc),
            context);

        buyResult.AcceptedRecords.Should().ContainSingle();
        buyResult.PersistenceRequests.Should().ContainSingle(x =>
            x.Threshold == 20);
        var buy = buyResult.AcceptedRecords[0];
        buy.Type.Should().Be(TradeRecordType.InstantBuy);
        buy.AuctionEntry!.ItemTypeId.Should().Be("GOLD");
        buy.InstantBuySellContent!.InternalUnitPrice.Should().Be(50_000_000);
        buy.InstantBuySellContent.TaxRate.Should().Be(0);

        var saleResult = market.RecordGoldSale(
            new GoldMarketTradeRequest(
                Quantity: 50,
                InternalTotalPrice: 2_750_000_000, // 275,000 silver total
                ClusterIndex: "1002",
                ObservedAt: BaseUtc.AddMinutes(5)),
            context);

        saleResult.AcceptedRecords.Should().ContainSingle();
        saleResult.PersistenceRequests.Should().ContainSingle(x =>
            x.Threshold == 10);
        var sale = saleResult.AcceptedRecords[0];
        sale.Type.Should().Be(TradeRecordType.InstantSell);
        sale.AuctionEntry!.ItemTypeId.Should().Be("GOLD");
        sale.InstantBuySellContent!.TaxRate.Should().Be(0);

        // Invalid or disabled gold requests produce no records.
        market.RecordGoldBuy(
                new GoldMarketTradeRequest(0, 100, "1002", BaseUtc),
                context)
            .AcceptedRecords
            .Should()
            .BeEmpty();
        market.RecordGoldSale(
                new GoldMarketTradeRequest(10, 100, "1002", BaseUtc),
                MarketTradeCorrelationContext.Disabled)
            .AcceptedRecords
            .Should()
            .BeEmpty();

        // Metadata resolver & CSV export localize GOLD instead of UNKNOWN_ITEM.
        var resolver = new TradeQueryMetadataResolver(
            ItemCatalog.Empty,
            WorldCatalog.Empty,
            "en-US",
            key => key == "GOLD" ? "Gold" : key);
        var buySource = resolver.Resolve(buy);
        buySource.Metadata.ItemUniqueName.Should().Be("GOLD");
        buySource.Metadata.ItemName.Should().Be("Gold");

        var csv = new TradeCsvExportService().Build(
            [buySource],
            CultureInfo.InvariantCulture,
            key => key == "GOLD" ? "Gold" : key);
        csv.Content.Should().Contain(";InstantBuy;Gold;");
    }

    [Test]
    public void BuildingTradeV10_HandlesMerchantClassifierConfirmCraftingAndToggle()
    {
        TradeBuildingRules.IsSilverOnlyPurchaseRequirement("500", "0", 0)
            .Should().BeTrue();
        TradeBuildingRules.IsSilverOnlyPurchaseRequirement("500", "2.5", 0)
            .Should().BeFalse();
        TradeBuildingRules.IsSilverOnlyPurchaseRequirement("500", "0", 1)
            .Should().BeFalse();
        TradeBuildingRules.IsSilverOnlyPurchaseRequirement("0", "0", 0)
            .Should().BeFalse();

        var session = new TradeSessionService();
        var buildings = new BuildingTradeSessionService(session);
        buildings.ProcessDirect(new TrackingBuildingTradeEvent(
            1,
            BaseUtc,
            TrackingBuildingTradeEventKind.Registered)
        {
            BuildingObjectId = 500
        });

        // 1. Non-crafting building + isMerchantPurchase=true -> starts InstantBuy;
        // ConfirmUpcomingCraftingTrade upgrades to Crafting when not confirmed as merchant.
        buildings.SetUpcomingTradeV10(
            buildingObjectId: 500,
            dateTimeTicks: BaseUtc.UtcDateTime.Ticks,
            internalTotalPrice: 20_000_000,
            quantity: 2,
            itemIndex: 42,
            clusterIndex: "1002",
            isMerchantPurchase: true,
            isMerchantPurchaseByItem: false,
            isTradeMonitoringActive: true,
            isCraftingCostsMonitoringActive: true);
        buildings.ConfirmUpcomingCraftingTrade(
            userObjectId: 7,
            localUserObjectId: 7,
            buildingObjectId: 500,
            isCraftingCostsMonitoringActive: true);
        var crafted = buildings.FinishUpcomingTradeV10(7, 7, 500);
        crafted.AcceptedRecords.Should().ContainSingle(x =>
            x.Type == TradeRecordType.Crafting
            && x.ItemIndex == 42
            && x.InstantBuySellContent!.InternalUnitPrice == 10_000_000);

        // 2. Confirmed merchant purchase (by item silver-only rule) stays InstantBuy even if ConfirmUpcomingCraftingTrade fires.
        buildings.SetUpcomingTradeV10(
            buildingObjectId: 500,
            dateTimeTicks: BaseUtc.AddSeconds(2).UtcDateTime.Ticks,
            internalTotalPrice: 30_000_000,
            quantity: 3,
            itemIndex: 43,
            clusterIndex: "1002",
            isMerchantPurchase: true,
            isMerchantPurchaseByItem: true,
            isTradeMonitoringActive: true,
            isCraftingCostsMonitoringActive: false);
        buildings.ConfirmUpcomingCraftingTrade(7, 7, 500, false);
        var merchant = buildings.FinishUpcomingTradeV10(7, 7, 500);
        merchant.AcceptedRecords.Should().ContainSingle(x =>
            x.Type == TradeRecordType.InstantBuy && x.ItemIndex == 43);

        // 3. Unconfirmed pending trade cleared if crafting costs monitoring is disabled on confirm.
        buildings.SetUpcomingTradeV10(
            buildingObjectId: 500,
            dateTimeTicks: BaseUtc.AddSeconds(4).UtcDateTime.Ticks,
            internalTotalPrice: 10_000_000,
            quantity: 1,
            itemIndex: 44,
            clusterIndex: "1002",
            isMerchantPurchase: true,
            isMerchantPurchaseByItem: false,
            isTradeMonitoringActive: true,
            isCraftingCostsMonitoringActive: false);
        buildings.ConfirmUpcomingCraftingTrade(7, 7, 500, false);
        buildings.FinishUpcomingTradeV10(7, 7, 500)
            .AcceptedRecords
            .Should()
            .BeEmpty();
    }

    [Test]
    public void LocationStatistics_ConsolidatesPortalsComputesMarginsAndLocalizesTopCategory()
    {
        TradeMarketLocationResolver.Resolve(TradeMarketLocation.LymhurstPortal)
            .Should().Be(TradeMarketLocation.LymhurstMarket);
        TradeMarketLocationResolver.Resolve(TradeMarketLocation.ThetfordPortal)
            .Should().Be(TradeMarketLocation.ThetfordMarket);
        TradeMarketLocationResolver.Resolve(TradeMarketLocation.BridgewatchPortal)
            .Should().Be(TradeMarketLocation.BridgewatchMarket);
        TradeMarketLocationResolver.Resolve(TradeMarketLocation.MartlockPortal)
            .Should().Be(TradeMarketLocation.MartlockMarket);
        TradeMarketLocationResolver.Resolve(TradeMarketLocation.FortSterlingPortal)
            .Should().Be(TradeMarketLocation.FortSterlingMarket);
        TradeMarketLocationResolver.Resolve(TradeMarketLocation.SmugglersDen)
            .Should().Be(TradeMarketLocation.SmugglersDen);

        TradeLocationStatisticsService.SupportedMarketLocations
            .Select(x => x.Key)
            .Should()
            .Equal(
                TradeMarketLocation.BlackMarket,
                TradeMarketLocation.MartlockMarket,
                TradeMarketLocation.ThetfordMarket,
                TradeMarketLocation.FortSterlingMarket,
                TradeMarketLocation.LymhurstMarket,
                TradeMarketLocation.BridgewatchMarket,
                TradeMarketLocation.CaerleonMarket,
                TradeMarketLocation.BrecilienMarket,
                TradeMarketLocation.ArthursRest,
                TradeMarketLocation.MerlynsRest,
                TradeMarketLocation.MorganasRest,
                TradeMarketLocation.SmugglersDen);

        var sources = new[]
        {
            // Lymhurst Portal -> consolidates into LymhurstMarket
            new TradeQuerySource(
                new TradeRecord
                {
                    Id = 1,
                    Ticks = BaseUtc.UtcDateTime.Ticks,
                    ClusterIndex = "1301", // Lymhurst Portal
                    Type = TradeRecordType.InstantSell,
                    InstantBuySellContent = new TradeInstantBuySellContent
                    {
                        Quantity = 1,
                        InternalUnitPrice = 1_000_000_000, // 100,000 silver
                        TaxRate = 4.0 // 4,000 tax
                    }
                },
                new TradeQueryMetadata { ShopCategory = "weapons" }),
            // Lymhurst Market buy
            new TradeQuerySource(
                new TradeRecord
                {
                    Id = 2,
                    Ticks = BaseUtc.AddMinutes(1).UtcDateTime.Ticks,
                    ClusterIndex = "1002", // Lymhurst Market
                    Type = TradeRecordType.InstantBuy,
                    InstantBuySellContent = new TradeInstantBuySellContent
                    {
                        Quantity = 1,
                        InternalUnitPrice = 500_000_000, // 50,000 silver
                        TaxRate = 0
                    }
                },
                new TradeQueryMetadata { ShopCategory = "weapons" }),
            // Arthur's Rest sell
            new TradeQuerySource(
                new TradeRecord
                {
                    Id = 3,
                    Ticks = BaseUtc.AddMinutes(2).UtcDateTime.Ticks,
                    ClusterIndex = "4300", // Arthurs Rest
                    Type = TradeRecordType.InstantSell,
                    InstantBuySellContent = new TradeInstantBuySellContent
                    {
                        Quantity = 1,
                        InternalUnitPrice = 200_000_000, // 20,000 silver
                        TaxRate = 0
                    }
                },
                new TradeQueryMetadata { ShopCategory = "armor" })
        };

        var stats = new TradeLocationStatisticsService().Build(
            sources,
            selectedLocations: new HashSet<TradeMarketLocation>
            {
                TradeMarketLocation.LymhurstMarket,
                TradeMarketLocation.ArthursRest
            },
            translate: key => key == "@MARKETPLACEGUI_ROLLOUT_SHOPCATEGORY_WEAPONS"
                ? "Weapons"
                : key);

        stats.Should().HaveCount(2);
        stats[0].Location.Should().Be(TradeMarketLocation.LymhurstMarket);
        stats[0].SalesCount.Should().Be(1);
        stats[0].PurchasesCount.Should().Be(1);
        stats[0].SalesValue.Should().Be(100_000);
        stats[0].PurchasesValue.Should().Be(50_000);
        stats[0].TaxPaid.Should().Be(4_000);
        stats[0].NetProfit.Should().Be(46_000);
        stats[0].Margin.Should().BeApproximately(46d, 0.001d);
        stats[0].MostTradedCategory.Should().Be("Weapons");

        stats[1].Location.Should().Be(TradeMarketLocation.ArthursRest);
        stats[1].MostTradedCategory.Should().Be("armor");
    }

    [Test]
    public void TradeQuery_SupportsMultiSelectFiltersTimePresetsAndPreviousPeriodComparison()
    {
        var today = BaseUtc.UtcDateTime.Date;
        var (from7, to7) = TradeQueryOptions.GetTimeRange(
            TradeTimeRangePreset.Last7Days,
            today);
        from7.Should().Be(today.AddDays(-7));
        to7.Should().Be(today);

        var currentSell = new TradeQuerySource(
            new TradeRecord
            {
                Id = 10,
                Ticks = today.AddHours(6).Ticks,
                ClusterIndex = "1301", // Lymhurst Portal -> resolves to LymhurstMarket
                Type = TradeRecordType.InstantSell,
                InstantBuySellContent = new TradeInstantBuySellContent
                {
                    Quantity = 1,
                    InternalUnitPrice = 800_000_000, // 80,000
                    TaxRate = 0
                }
            },
            new TradeQueryMetadata
            {
                ItemTier = 6,
                ItemEnchantmentLevel = 2,
                ShopCategory = "weapons"
            });

        var previousSell = new TradeQuerySource(
            new TradeRecord
            {
                Id = 11,
                Ticks = today.AddDays(-1).AddHours(6).Ticks,
                ClusterIndex = "1002", // LymhurstMarket
                Type = TradeRecordType.InstantSell,
                InstantBuySellContent = new TradeInstantBuySellContent
                {
                    Quantity = 1,
                    InternalUnitPrice = 300_000_000, // 30,000
                    TaxRate = 0
                }
            },
            new TradeQueryMetadata
            {
                ItemTier = 6,
                ItemEnchantmentLevel = 2,
                ShopCategory = "weapons"
            });

        var filteredOutTier = new TradeQuerySource(
            new TradeRecord
            {
                Id = 12,
                Ticks = today.AddHours(7).Ticks,
                ClusterIndex = "1002",
                Type = TradeRecordType.InstantSell,
                InstantBuySellContent = new TradeInstantBuySellContent
                {
                    Quantity = 1,
                    InternalUnitPrice = 999_000_000,
                    TaxRate = 0
                }
            },
            new TradeQueryMetadata
            {
                ItemTier = 4,
                ItemEnchantmentLevel = 0
            });

        var options = TradeQueryOptions.CreateWindowsReset(today) with
        {
            From = today,
            To = today,
            SelectedTiers = new HashSet<int> { 6, 7 },
            SelectedEnchantmentLevels = new HashSet<int> { 2, 3 },
            SelectedLocations = new HashSet<TradeMarketLocation>
            {
                TradeMarketLocation.LymhurstMarket
            }
        };

        var result = new TradeQueryService().Build(
            [currentSell, previousSell, filteredOutTier],
            options,
            BaseUtc.UtcDateTime,
            CultureInfo.InvariantCulture);

        result.Rows.Should().ContainSingle(x => x.Record.Id == 10);
        result.PeriodComparison.Current.Sold.Should().Be(80_000);
        result.PeriodComparison.Previous.Sold.Should().Be(30_000);
        result.PeriodComparison.CurrentVolume.Should().Be(80_000);
        result.PeriodComparison.PreviousVolume.Should().Be(30_000);
        result.LocationStatistics.Should().ContainSingle(x =>
            x.Location == TradeMarketLocation.LymhurstMarket
            && x.SalesValue == 80_000);
    }
}

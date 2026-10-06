using System.Globalization;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Trade;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public sealed class TradeQueryServiceTests
{
    private static readonly DateTime Now =
        new(2026, 8, 2, 12, 0, 0, DateTimeKind.Utc);

    [Test]
    public void WindowsReset_UsesTheExactFilterDefaults()
    {
        var options = TradeQueryOptions.CreateWindowsReset(Now);

        options.From.Should().Be(new DateTime(2017, 1, 1));
        options.To.Should().Be(Now.AddDays(1));
        options.SearchText.Should().BeEmpty();
        options.Tier.Should().Be(0);
        options.EnchantmentLevel.Should().Be(-1);
        options.Location.Should().Be(TradeMarketLocation.Unknown);
        options.SelectedRecordIds.Should().BeEmpty();
        options.ProfitTimeAggregation.Should().Be(
            TradeProfitTimeAggregation.Day);
        options.RankingLimit.Should().Be(10);
    }

    [Test]
    public void Build_AppliesExactDateBoundsAndStableNewestFirstOrdering()
    {
        var from = Now.Date.AddHours(9);
        var to = Now.Date;
        var tied = from.AddHours(1);
        var sources = new[]
        {
            Source(1, tied),
            Source(2, tied),
            Source(3, to.AddHours(23).AddMinutes(59)),
            Source(4, from.AddTicks(-1)),
            Source(5, to.AddDays(1))
        };

        var result = Build(sources, Options(from, to));

        result.Rows.Select(row => row.Record.Id)
            .Should().Equal(3, 1, 2);
        result.CurrentCount.Should().Be(3);
        result.TotalCount.Should().Be(5);
    }

    [Test]
    public void Build_UsesExactTierLevelAndMarketLocationFilters()
    {
        var sources = new[]
        {
            Source(1, Now, tier: 4, level: 2, cluster: "3008"),
            Source(2, Now, tier: 4, level: 1, cluster: "3008"),
            Source(3, Now, tier: 5, level: 2, cluster: "3008"),
            Source(4, Now, tier: 4, level: 2, cluster: "0007")
        };
        var options = Options(Now.AddDays(-1), Now) with
        {
            Tier = 4,
            EnchantmentLevel = 2,
            Location = TradeMarketLocation.MartlockMarket
        };

        var result = Build(sources, options);

        result.Rows.Should().ContainSingle()
            .Which.Record.Id.Should().Be(1);
    }

    [Test]
    public void Build_NumericSearchDoesNotFallBackToText()
    {
        var sources = new[]
        {
            Source(1, Now, record: MailRecord(
                1,
                Now,
                SellFinished,
                10_000_000)),
            Source(2, Now, description: "invoice 1,000")
        };
        var options = Options(Now.AddDays(-1), Now) with
        {
            SearchText = "1,000"
        };

        var result = Build(sources, options, new CultureInfo("en-US"));

        result.Rows.Should().ContainSingle()
            .Which.Record.Id.Should().Be(1);
    }

    [TestCase("martlock", 1)]
    [TestCase("T4.2", 1)]
    [TestCase("sold", 1)]
    [TestCase("elder axe", 1)]
    [TestCase("partner beta", 2)]
    [TestCase("special note", 2)]
    public void Build_TextSearchUsesTheWindowsVisibleFields(
        string search,
        long expectedId)
    {
        var mail = MailRecord(1, Now, SellFinished, 1_234_500) with
        {
            ClusterIndex = "3008"
        };
        var player = new TradeRecord
        {
            Id = 2,
            Ticks = Now.Ticks,
            Type = TradeRecordType.PlayerTradeIncoming,
            Description = "special note",
            PlayerTradeContent = new TradePlayerContent
            {
                PartnerName = "Partner Beta",
                IsSilver = true,
                InternalSilver = 990_000
            }
        };
        var sources = new[]
        {
            new TradeQuerySource(mail, new TradeQueryMetadata
            {
                ItemUniqueName = "T4_MAIN_AXE@2",
                ItemName = "Elder Axe",
                ItemTier = 4,
                ItemEnchantmentLevel = 2,
                TierLevelDisplay = "T4.2",
                LocationName = "Martlock",
                MailTypeDescription = "Sold"
            }),
            new TradeQuerySource(player, TradeQueryMetadata.Empty)
        };

        var result = Build(
            sources,
            Options(Now.AddDays(-1), Now) with { SearchText = search });

        result.Rows.Should().ContainSingle()
            .Which.Record.Id.Should().Be(expectedId);
    }

    [Test]
    public void Build_ProducesOneConsistentFilteredOverviewAndAnalyticsSnapshot()
    {
        var records = new[]
        {
            MailRecord(1, Now, SellFinished, 10_000_000, 1, 2),
            MailRecord(2, Now, SellExpired, 9_000_000, 1, 2),
            MailRecord(3, Now, BuyFinished, 8_000_000, 1, 2),
            MailRecord(4, Now, BuyExpired, 7_000_000, 1, 2),
            InstantRecord(5, Now, TradeRecordType.InstantSell, 100, 10, 2, 10),
            InstantRecord(6, Now, TradeRecordType.InstantBuy, 300, 0, 1),
            InstantRecord(7, Now, TradeRecordType.ManualSell, 400, 0, 1),
            InstantRecord(8, Now, TradeRecordType.ManualBuy, 500, 0, 1),
            InstantRecord(9, Now, TradeRecordType.Crafting, 600, 0, 1),
            PlayerSilverRecord(10, Now, TradeRecordType.PlayerTradeIncoming, 700),
            PlayerSilverRecord(11, Now, TradeRecordType.PlayerTradeOutgoing, 800),
            InstantRecord(12, Now.AddDays(-20), TradeRecordType.ManualSell, 99_999, 0, 1)
        };
        var sources = records.Select(record => Source(
            record.Id,
            new DateTime(record.Ticks),
            record: record,
            itemName: record.Id == 1 ? "Kept item" : "Other item"));
        var result = Build(
            sources,
            Options(Now.AddDays(-1), Now) with
            {
                SearchText = "item",
                SelectedRecordIds = Array.AsReadOnly(new long[] { 1, 999 })
            });

        result.CurrentCount.Should().Be(11);
        result.TotalCount.Should().Be(12);
        result.SelectedCount.Should().Be(1);
        result.Rows.Single(row => row.Record.Id == 1).IsSelected
            .Should().BeTrue();
        result.Overview[TradeOverviewPeriod.Total]
            .Should().Be(new TradeOverviewValue(3_220, 3_700, 124));
        result.Overview[TradeOverviewPeriod.Today]
            .Should().Be(result.Overview[TradeOverviewPeriod.Total]);
        result.Overview.MostExpensiveSale!.Record.Id.Should().Be(1);
        result.Overview.MostExpensivePurchase!.Record.Id.Should().Be(3);

        // Expired mail remains visible and contributes to the overview, but
        // the current Windows analytics adapter maps it to a zero record.
        result.Rows.Single(row => row.Record.Id == 2).Analytics
            .Should().Be(new TradeProfitRecord(Now, 0, 0, 0));
        result.ProfitOverTime.Points.Sum(point => point.TradeCount)
            .Should().Be(11);
        result.ProfitByTimeOfDay.HourlyPoints.Sum(point => point.TradeCount)
            .Should().Be(9);
        result.Rankings.TopItemsByProfit.Should().NotBeEmpty();
    }

    [Test]
    public void Build_PreservesCalendarYearPlusIsoWeekQuirkForOverview()
    {
        var current = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var previousCalendarYearSameIsoWeek =
            new DateTime(2025, 12, 31, 12, 0, 0, DateTimeKind.Utc);
        var result = Build(
            new[]
            {
                Source(1, current, record: InstantRecord(
                    1, current, TradeRecordType.ManualSell, 100, 0, 1)),
                Source(2, previousCalendarYearSameIsoWeek, record: InstantRecord(
                    2,
                    previousCalendarYearSameIsoWeek,
                    TradeRecordType.ManualSell,
                    200,
                    0,
                    1))
            },
            Options(previousCalendarYearSameIsoWeek, current),
            utcNow: current);

        result.Overview[TradeOverviewPeriod.ThisWeek].Sold.Should().Be(100);
        result.Overview[TradeOverviewPeriod.Total].Sold.Should().Be(300);
        result.Overview[TradeOverviewPeriod.Month].Sold.Should().Be(100);
        result.Overview[TradeOverviewPeriod.LastMonth].Sold.Should().Be(200);
        result.Overview[TradeOverviewPeriod.Year].Sold.Should().Be(100);
    }

    [Test]
    public void Build_HonorsPreCancelledQueries()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        var action = () => Build(
            [Source(1, Now)],
            Options(Now.AddDays(-1), Now),
            cancellationToken: cancellation.Token);

        action.Should().Throw<OperationCanceledException>();
    }

    [Test]
    public void MetadataResolver_PreservesItemResolutionAndLocationDisplayRules()
    {
        var indexed = Item(10, "INDEXED", "Indexed Axe", 4, 2);
        var mailed = Item(20, "MAILED", "Mailed Axe", 5, 1);
        var auctioned = Item(30, "AUCTIONED", "Auction Axe", 6, 3);
        var resolver = new TradeQueryMetadataResolver(
            new ItemCatalog([indexed, mailed, auctioned]),
            new WorldCatalog([
                new WorldCatalogEntry(
                    "T5_FOREST",
                    "Forest Cross",
                    string.Empty,
                    string.Empty,
                    string.Empty,
                    string.Empty,
                    [])
            ]),
            "en-US",
            key => $"<{key}>");
        var record = MailRecord(1, Now, SellFinished, 100_000) with
        {
            ItemIndex = 10,
            ClusterIndex =
                "PLAYER_TRADE_HIDEOUT|Guild%20Home|T5_FOREST",
            MailContent = new TradeMailContent
            {
                UniqueItemName = "MAILED",
                UsedQuantity = 1,
                InternalTotalPriceWithoutTax = 100_000
            },
            AuctionEntry = new TradeAuctionEntry { ItemTypeId = "AUCTIONED" }
        };

        var resolved = resolver.Resolve(record).Metadata;

        resolved.ItemUniqueName.Should().Be("INDEXED");
        resolved.ItemName.Should().Be("Indexed Axe");
        resolved.TierLevelDisplay.Should().Be("T4.2");
        resolved.LocationName.Should().Be(
            "<HIDEOUT> - Guild Home (Forest Cross)");
        resolved.MailTypeDescription.Should().Be("<SOLD>");

        resolver.Resolve(record with
            {
                ItemIndex = 999,
                ClusterIndex = "ISLAND_Private%20Island"
            }).Metadata.Should().Match<TradeQueryMetadata>(metadata =>
                metadata.ItemUniqueName == "MAILED"
                && metadata.LocationName
                    == "<ISLAND> - Private%20Island");
        resolver.Resolve(record with
            {
                ClusterIndex = "BLACKBANK-NOT-IN-FILTER-SET"
            }).Metadata.LocationName.Should().Be("Smuggler's Den");
        TradeQueryMetadataResolver.ResolveLocation(
                "Runnelvein Sink Smugglers Network")
            .Should().Be(TradeMarketLocation.SmugglersDen);
    }

    [TestCase("3008", TradeMarketLocation.MartlockMarket)]
    [TestCase("Martlock", TradeMarketLocation.MartlockMarket)]
    [TestCase("Guild@BLACKBANK-2310", TradeMarketLocation.SmugglersDen)]
    [TestCase("BLACKBANK-NOT-IN-WPF-SET", TradeMarketLocation.Unknown)]
    [TestCase("martlock", TradeMarketLocation.Unknown)]
    public void ResolveLocation_UsesTheExactCaseSensitiveWindowsMapping(
        string location,
        TradeMarketLocation expected)
    {
        TradeQueryMetadataResolver.ResolveLocation(location)
            .Should().Be(expected);
    }

    private static TradeQueryResult Build(
        IEnumerable<TradeQuerySource> sources,
        TradeQueryOptions options,
        CultureInfo? culture = null,
        DateTime? utcNow = null,
        CancellationToken cancellationToken = default)
    {
        return new TradeQueryService().Build(
            sources,
            options,
            utcNow ?? Now,
            culture ?? CultureInfo.InvariantCulture,
            cancellationToken);
    }

    private static TradeQueryOptions Options(DateTime from, DateTime to)
    {
        return TradeQueryOptions.CreateWindowsReset(Now) with
        {
            From = from,
            To = to
        };
    }

    private static TradeQuerySource Source(
        long id,
        DateTime timestamp,
        int? tier = null,
        int? level = null,
        string? cluster = null,
        string? description = null,
        TradeRecord? record = null,
        string itemName = "Item")
    {
        record ??= new TradeRecord
        {
            Id = id,
            Ticks = timestamp.Ticks,
            Type = TradeRecordType.Unknown,
            ClusterIndex = cluster,
            Description = description
        };
        return new TradeQuerySource(
            record,
            new TradeQueryMetadata
            {
                ItemUniqueName = $"ITEM_{id}",
                ItemName = itemName,
                ItemTier = tier,
                ItemEnchantmentLevel = level,
                TierLevelDisplay = tier is null ? string.Empty : $"T{tier}.{level}",
                LocationName = cluster ?? string.Empty,
                MailTypeDescription = record.Type == TradeRecordType.Mail
                    ? "Sold"
                    : string.Empty
            });
    }

    private static TradeRecord MailRecord(
        long id,
        DateTime timestamp,
        string mailType,
        long internalTotal,
        double taxRate = 0,
        double setupTaxRate = 0)
    {
        return new TradeRecord
        {
            Id = id,
            Ticks = timestamp.Ticks,
            Type = TradeRecordType.Mail,
            MailTypeText = mailType,
            MailContent = new TradeMailContent
            {
                UniqueItemName = $"ITEM_{id}",
                UsedQuantity = 1,
                Quantity = 1,
                InternalTotalPriceWithoutTax = internalTotal,
                TaxRate = taxRate,
                TaxSetupRate = setupTaxRate
            }
        };
    }

    private static TradeRecord InstantRecord(
        long id,
        DateTime timestamp,
        TradeRecordType type,
        long unitPrice,
        long distanceFee,
        int quantity,
        double taxRate = 0)
    {
        return new TradeRecord
        {
            Id = id,
            Ticks = timestamp.Ticks,
            Type = type,
            InstantBuySellContent = new TradeInstantBuySellContent
            {
                InternalUnitPrice = unitPrice * 10_000,
                InternalDistanceFee = distanceFee * 10_000,
                Quantity = quantity,
                TaxRate = taxRate
            }
        };
    }

    private static TradeRecord PlayerSilverRecord(
        long id,
        DateTime timestamp,
        TradeRecordType type,
        long silver)
    {
        return new TradeRecord
        {
            Id = id,
            Ticks = timestamp.Ticks,
            Type = type,
            PlayerTradeContent = new TradePlayerContent
            {
                IsSilver = true,
                InternalSilver = silver * 10_000,
                Direction = type == TradeRecordType.PlayerTradeIncoming
                    ? TradePlayerDirection.Incoming
                    : TradePlayerDirection.Outgoing
            }
        };
    }

    private static ItemCatalogEntry Item(
        int index,
        string uniqueName,
        string name,
        int tier,
        int level)
    {
        return new ItemCatalogEntry(
            index,
            uniqueName,
            new Dictionary<string, string> { ["en-US"] = name },
            tier,
            level,
            string.Empty,
            string.Empty,
            string.Empty);
    }

    private const string BuyFinished =
        "MARKETPLACE_BUYORDER_FINISHED_SUMMARY";
    private const string SellFinished =
        "MARKETPLACE_SELLORDER_FINISHED_SUMMARY";
    private const string SellExpired =
        "MARKETPLACE_SELLORDER_EXPIRED_SUMMARY";
    private const string BuyExpired =
        "MARKETPLACE_BUYORDER_EXPIRED_SUMMARY";
}

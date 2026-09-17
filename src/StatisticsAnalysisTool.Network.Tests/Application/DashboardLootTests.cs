using System.Globalization;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Dashboard;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Tracking;
using Wpf = StatisticsAnalysisTool.Models;
using WpfEnums = StatisticsAnalysisTool.Enumerations;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class DashboardLootTests
{
    private static readonly DateTime Now = new(2026, 10, 6, 12, 37, 15, DateTimeKind.Utc);
    private static DashboardStatisticEntry Loot(double value = 100, int quantity = 1, int item = 1) => new()
    {
        ValueType = 10, Value = value, ItemQuantity = quantity, ItemIndex = item, OccurredAtUtc = Now,
        MapType = 0, ClusterMode = 4, LootAreaIndex = "A", LootAreaClusterType = 7, LootAreaEnteredAtUtc = Now.AddMinutes(-10)
    };
    private static DashboardStatisticEntry Chest(int rarity = 1) => Loot() with { ValueType = 11, TreasureRarity = rarity };
    private static DashboardSessionRecordFile File(params DashboardStatisticEntry[] rows)
    {
        var id = Guid.NewGuid();
        return new() { Session = new() { Id = id, StartedAtUtc = Now.AddDays(-400), CharacterName = "Alice", ServerLocation = AlbionServerLocation.Europe },
            Entries = rows.Select(x => x with { SessionId = id }).ToArray() };
    }
    private static DashboardSessionHostSnapshot Host(params DashboardSessionRecordFile[] files) => new(files, [], null, null, [], false, false, false, null);
    private static DashboardLootSnapshot Project(DashboardSessionHostSnapshot host, DashboardChartRangeOption? range = null,
        Func<int, DashboardLootCatalogItem?>? item = null, TimeZoneInfo? zone = null, DateTime? now = null)
        => DashboardLootProjection.Create(host, now ?? Now, zone ?? TimeZoneInfo.Utc, CultureInfo.InvariantCulture,
            item ?? (i => new(i, $"Item {i}", i == 1 ? 4 : 8, i == 1 ? 0 : 4)), x => x, x => x == "A" ? "Forest" : " ", range);
    private static Wpf.StatisticEntry Windows(DashboardStatisticEntry x) => new()
    {
        SessionId = x.SessionId, OccurredAtUtc = x.OccurredAtUtc, ValueType = (WpfEnums.ValueType)x.ValueType, Value = x.Value,
        MapType = (StatisticsAnalysisTool.Cluster.MapType)x.MapType, DungeonMode = (StatisticsAnalysisTool.Dungeon.DungeonMode)x.DungeonMode,
        ClusterMode = (WpfEnums.ClusterMode)x.ClusterMode, CityFaction = (WpfEnums.CityFaction)x.CityFaction,
        ItemIndex = x.ItemIndex, ItemQuantity = x.ItemQuantity, TreasureRarity = (WpfEnums.TreasureRarity)x.TreasureRarity,
        LootAreaIndex = x.LootAreaIndex, LootAreaClusterType = (StatisticsAnalysisTool.Cluster.ClusterType)x.LootAreaClusterType,
        LootAreaEnteredAtUtc = x.LootAreaEnteredAtUtc
    };

    [TestCase(DashboardChartRangeUnit.Minute)] [TestCase(DashboardChartRangeUnit.Hour)] [TestCase(DashboardChartRangeUnit.Day)]
    public void RichRows_MatchUnmodifiedWindowsAggregatorIncludingOrderAndAllFilters(DashboardChartRangeUnit unit)
    {
        var ids = new[] { Guid.NewGuid(), Guid.NewGuid() }; var random = new Random(9701);
        var rows = Enumerable.Range(0, 1200).Select(i => Loot(i, i % 6 - 1, i % 7 - 1) with
        { ValueType = i % 4 == 0 ? 11 : 10, TreasureRarity = i % 7 - 1, SessionId = ids[i % 2],
            OccurredAtUtc = Now.AddMinutes(-random.Next(500)), MapType = i % 13, DungeonMode = i % 12, ClusterMode = i % 8 }).ToList();
        rows.Add(Loot() with { OccurredAtUtc = default });
        var index = new DashboardLootIndex(x => x.ToLocalTime()); foreach (var row in rows) index.Add(row);
        var expected = new Wpf.DashboardStatisticsAggregator(new Wpf.DashboardStatistics { Entries = rows.Select(Windows).ToList() });
        var buckets = DashboardTimeBuckets.Create(new(10, unit), Now.ToLocalTime(), CultureInfo.InvariantCulture).Select(x => x.Start).Reverse().ToArray();
        foreach (var session in new Guid?[] { null, ids[0], Guid.NewGuid() })
        foreach (var content in new DashboardContentType?[] { null }.Concat(Enum.GetValues<DashboardContentType>().Select(x => (DashboardContentType?)x)))
        foreach (var type in new[] { 10, 11 })
        {
            var oracle = type == 10 ? expected.GetLootEntries(buckets, (WpfEnums.DashboardChartRangeUnit)unit, session, (Wpf.DashboardContentType?)content)
                : expected.GetLootedChestEntries(buckets, (WpfEnums.DashboardChartRangeUnit)unit, session, (Wpf.DashboardContentType?)content);
            index.Get(type, buckets.Append(buckets[0]).ToArray(), unit, session, content).Select(x => (x.Value, x.ItemIndex, x.ItemQuantity, x.TreasureRarity))
                .Should().Equal(oracle.Select(x => (x.Value, x.ItemIndex, x.ItemQuantity, (int)x.TreasureRarity)));
        }
        index.Get(10, null, unit).Should().BeEmpty(); index.Get(11, [], unit).Should().BeEmpty();
    }

    [TestCase(-1, 0)] [TestCase(9999.99, 0)] [TestCase(10000, 1)] [TestCase(99999.99, 1)]
    [TestCase(100000, 2)] [TestCase(500000, 2)] [TestCase(500000.01, 3)] [TestCase(double.NaN, 3)]
    [TestCase(double.PositiveInfinity, 3)] [TestCase(double.NegativeInfinity, 0)]
    public void ValueClasses_ExecuteUnmodifiedWindowsCalculator(double unit, int expected)
    {
        DashboardLootRules.ValueClass(unit).Should().Be(expected);
        DashboardLootRules.ValueClass(unit).Should().Be(Wpf.DashboardLootStatisticsCalculator.GetValueClassIndex(unit));
    }

    [TestCase(100, 200)] [TestCase(300, 200)] [TestCase(-10, 20)] [TestCase(10, -20)]
    [TestCase(double.NaN, 20)] [TestCase(10, double.PositiveInfinity)]
    public void Shares_PreserveUnclampedHistoricalMath(double value, double total)
        => DashboardLootRules.Share(value, total).Should().Be(Wpf.DashboardLootStatisticsCalculator.CalculateSharePercentage(value, total));

    [Test]
    public void MissingItemsAndScalarOnlyRows_StillContributeToTotalsAverageClassesAndAreas()
    {
        var rows = new[] { Loot(5_000, 2), Loot(20_000, 2, 2), Loot(200_000, 2, 3), Loot(1_000_000, 1, 4),
            Loot(500, 0, 0), Loot(900, 1, 0), Loot(999) with { OccurredAtUtc = default },
            Loot(10) with { OccurredAtUtc = Now.AddMinutes(-10) } };
        var actual = Project(Host(File(rows)), item: i => i == 2 ? null : new(i, $"Item{i}", i == 3 ? 9 : 4, i == 4 ? 5 : 0));
        actual.TotalValueSummary.Value.Should().Be(1_226_400); actual.TotalValueSummary.Difference.Should().Be(1_226_390);
        actual.AverageValue.Should().Be(1_226_400 / 4d); actual.LootPerHour.Should().Be(1_226_400 * 6);
        actual.RecentItems.Should().HaveCount(3); actual.ValueDistribution.Select(x => x.ItemCount).Should().Equal(2, 2, 2, 1);
        var expected = Wpf.DashboardLootStatisticsCalculator.CreateValueDistribution([2, 2, 2, 1], [5_000, 20_000, 200_000, 1_000_000], 1_226_400);
        actual.ValueDistribution.Should().BeEquivalentTo(expected);
        actual.TierDistribution.Select(x => x.ItemCount).Should().Equal(3, 0, 0, 0, 0);
        actual.EnchantmentDistribution.Select(x => x.ItemCount).Should().Equal(4, 0, 0, 0, 0);
        actual.TopAreas.Single().TotalValue.Should().Be(1_225_000);
    }

    [Test]
    public void ItemLists_UseStableLocalTimeThenUnitValueOrderingAndTenRows()
    {
        var rows = Enumerable.Range(1, 15).Select(i => Loot(i * 100, i, i) with { OccurredAtUtc = Now.AddSeconds(-i / 2) }).ToArray();
        var actual = Project(Host(File(rows)));
        actual.RecentItems.Select(x => x.Item.Index).Should().Equal(Enumerable.Range(1, 10));
        actual.MostValuableItems.Select(x => x.Item.Index).Should().Equal(Enumerable.Range(1, 10));
        actual.RecentItems.Should().OnlyContain(x => x.ShowQuantity && x.DisplayValue == x.TotalValue);
        actual.MostValuableItems.Should().OnlyContain(x => !x.ShowQuantity && x.DisplayValue == 100);
        var repricedCatalog = Project(Host(File(rows)), item: i => new(i, "Renamed", 8, 4));
        repricedCatalog.TotalValueSummary.Should().Be(actual.TotalValueSummary);
        repricedCatalog.RecentItems.Should().OnlyContain(x => x.Item.Name == "Renamed");
    }

    [Test]
    public void TopAreas_UseOrdinalGroupsFirstClusterSessionAndVisitClockAndFiveRowLimit()
    {
        var first = File(Loot(100) with { LootAreaIndex = "b" }, Loot(60) with { LootAreaIndex = "A" },
            Loot(40) with { LootAreaIndex = "A", LootAreaClusterType = 5 }, Loot(100) with { LootAreaIndex = "a" },
            Loot(100) with { DungeonMode = 4, LootAreaIndex = "ignored" }, Loot(5) with { LootAreaIndex = "c" },
            Loot(4) with { LootAreaIndex = "d" }, Loot(500) with { LootAreaIndex = " " });
        var second = File(Loot(10) with { LootAreaIndex = "A", LootAreaEnteredAtUtc = default },
            Loot(10) with { LootAreaIndex = "A", LootAreaEnteredAtUtc = default });
        var rows = Project(Host(first, second)).TopAreas;
        rows.Select(x => x.AreaIndex).Should().Equal("A", "", "a", "b", "c");
        var a = rows[0]; a.Name.Should().Be("Forest"); a.VisitCount.Should().Be(2); a.LootPerMap.Should().Be(60);
        a.ClusterType.Should().Be(7); a.ItemCount.Should().Be(4); a.SharePercentage.Should().Be(120 * 100d / 929);
        rows[1].Name.Should().Be("HELLGATE"); rows[1].DungeonMode.Should().Be(4);
        foreach (var row in rows)
        {
            var oracle = new Wpf.DashboardLootAreaItem(row.Name, row.ItemCount, row.TotalValue, row.LootPerHour, row.LootPerMap,
                row.VisitCount, row.SharePercentage, (StatisticsAnalysisTool.Cluster.ClusterType)row.ClusterType,
                (StatisticsAnalysisTool.Dungeon.DungeonMode)row.DungeonMode);
            row.IconSource.Should().Be(oracle.IconSource);
        }
    }

    [Test]
    public void ChestRows_UseFixedWindowsOrderRarityCountsOrdinalMapsAndEntryCounts()
    {
        var rows = new[] { Chest(), Chest(2) with { LootAreaIndex = "a", Value = 99 },
            Chest(3) with { LootAreaIndex = "", DungeonMode = 4 }, Chest(4) with { LootAreaIndex = "", DungeonMode = 4 },
            Chest(99) with { LootAreaIndex = "", DungeonMode = 0 }, Chest(0),
            Chest() with { MapType = 8 }, Chest() with { OccurredAtUtc = Now.AddMinutes(-10) } };
        var host = Host(File(rows)); var actual = DashboardLootProjection.Chests(host, Now, TimeZoneInfo.Utc, CultureInfo.InvariantCulture);
        actual.Select(x => (int)x.ContentType).Should().Equal(new Wpf.LootedChests().ContentStatistics.Select(x => (int)x.ContentType));
        var world = actual.Single(x => x.ContentType == DashboardContentType.OpenWorld);
        world.TotalSummary.Value.Should().Be(5); world.TotalSummary.Difference.Should().Be(4);
        world.AveragePerMap.Should().Be(5 / 4d); (world.Common, world.Uncommon, world.Rare, world.Legendary).Should().Be((1, 1, 1, 1));
        foreach (var row in actual)
        {
            var oracle = new Wpf.DashboardLootedChestContentStatistics((Wpf.DashboardContentType)row.ContentType);
            oracle.Update((int)row.TotalSummary.Value, 0, row.Common, row.Uncommon, row.Rare, row.Legendary, row.AveragePerMap);
            row.ContentIconSource.Should().Be(oracle.ContentIconSource); row.ChestIconSource.Should().Be(oracle.ChestIconSource);
            row.ChestIconSize.Should().Be(oracle.ChestIconSize); row.TranslationKey.Should().Be(oracle.Name);
        }
        DashboardLootProjection.Chests(host, Now, TimeZoneInfo.Utc, CultureInfo.InvariantCulture, content: DashboardContentType.HellGate)
            .Should().OnlyContain(x => x.TotalSummary.Value == 0);
    }

    [TestCaseSource(nameof(Ranges))]
    public void EveryRange_RespectsSessionContentAndNominalHours(DashboardChartRangeOption range)
    {
        var first = File(Loot(100), Loot(50) with { MapType = 2, DungeonMode = 4 }, Chest()); var second = File(Loot(800), Chest(2));
        var host = Host(first, second) with { SelectedSessionId = first.Session.Id };
        var result = DashboardSessionProjection.Create(host, Now, TimeZoneInfo.Utc, CultureInfo.InvariantCulture, range,
            DashboardContentType.OpenWorld, faction: 1, lootItem: i => new(i, "Item", 4, 0), translate: x => x, areaName: x => x);
        result.Loot!.TotalValueSummary.Value.Should().Be(100);
        result.Loot.LootPerHour.Should().Be(100 / Wpf.DashboardLootStatisticsCalculator.GetRangeHours(new Wpf.DashboardChartRangeOption
            { BucketCount = range.BucketCount, Unit = (WpfEnums.DashboardChartRangeUnit)range.Unit }));
        result.LootedChests.Single(x => x.ContentType == DashboardContentType.OpenWorld).TotalSummary.Value.Should().Be(1);
    }
    private static IEnumerable<DashboardChartRangeOption> Ranges() => DashboardTimeBuckets.DashboardDefaults;

    [Test]
    public void RepeatedHour_SortsByWallTimeAndKeepsBothUtcOccurrences()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        var early = new DateTime(2026, 11, 1, 5, 50, 0, DateTimeKind.Utc); var later = early.AddMinutes(20);
        var host = Host(File(Loot(100, item: 1) with { OccurredAtUtc = early }, Loot(200, item: 2) with { OccurredAtUtc = later }));
        var actual = Project(host, new(1, DashboardChartRangeUnit.Hour), zone: zone, now: later);
        actual.TotalValueSummary.Value.Should().Be(300); actual.RecentItems.Select(x => x.Item.Index).Should().Equal(1, 2);
        actual.MostValuableItems.Select(x => x.Item.Index).Should().Equal(2, 1);
    }

    [Test]
    public void EmptyHistory_HasZeroMetricsAndAllFixedDistributions()
    {
        var actual = Project(Host()); actual.TotalValueSummary.Value.Should().Be(0); actual.AverageValue.Should().Be(0);
        actual.ValueDistribution.Should().HaveCount(4).And.OnlyContain(x => x.ItemCount == 0 && x.SharePercentage == 0);
        actual.TierDistribution.Should().HaveCount(5); actual.EnchantmentDistribution.Should().HaveCount(5);
        actual.TopAreas.Should().BeEmpty(); actual.RecentItems.Should().BeEmpty();
        DashboardSessionProjection.Create(Host(), Now, TimeZoneInfo.Utc, CultureInfo.InvariantCulture).Loot.Should().BeNull();
    }

    [TestCase(0, 1, 10, false)] [TestCase(1, 0, 10, false)] [TestCase(1, 1, double.NaN, false)]
    [TestCase(1, 1, double.PositiveInfinity, false)] [TestCase(1, 1, -10, true)] [TestCase(1, 2, double.MaxValue, true)]
    public void EntryRules_ValidateUnitValueBeforeMultiplicationAndPreserveOverflow(int item, int quantity, double unit, bool accepted)
    {
        DashboardLootRules.TryTotal(item, quantity, unit, out var total).Should().Be(accepted);
        if (accepted) total.Should().Be(Math.Max(0, unit) * quantity);
    }

    [TestCase("X_STANDARD_T4", 1)] [TestCase("STATIC_TEST_CHAMPION", 2)] [TestCase("X_RARE_T8", 3)]
    [TestCase("STATIC_TEST_BOSS", 4)] [TestCase("static_TEST_BOSS", 0)] [TestCase("STATIC_TEST_POI_RARE_T8", 1)]
    public void RarityNames_PreserveRegexOrderCaseAndUnanchoredMatching(string name, int rarity)
        => DashboardLootRules.Rarity(name, 0, 0).Should().Be(rarity);

    [Test]
    public void AreaEvidence_UsesCurrentOrdinalCatalogRandomDungeonSourceAndStandaloneModes()
    {
        var catalog = new DashboardWorldCatalog([new("P", "Parent", "OPENWORLD_BLACK"), new("p", "lower", "OPENWORLD_RED"),
            new("D", "Dungeon", "RANDOMDUNGEON"), new("MIX", "Mixed", "YELLOW_BLACK"), new("T", "Tunnel", "TUNNEL")]);
        catalog.ClusterType("P").Should().Be(7); catalog.ClusterType("p").Should().Be(6);
        catalog.ClusterType("MIX").Should().Be(5); catalog.ClusterType("T").Should().Be(7);
        var provider = new DashboardLocationEvidenceProvider(catalog, CultureInfo.InvariantCulture, x => x);
        var value = new TrackingSessionEvent(1, new DateTimeOffset(Now), TrackingSessionEventKind.ValueGained)
        { DashboardLocation = new(false, null!, "D", null!, ["D"], false, new("D", "D", new("P", "p")), true) { EnteredAtUtc = Now } };
        provider.ResolveLootArea(value, new(1, 1, 4)).Should().Be(new DashboardLootAreaEvidence("P", 7, Now));
        foreach (var mode in Enumerable.Range(4, 7))
        {
            var evidence = provider.ResolveLootArea(value, new(1, mode, 4)); evidence!.Index.Should().BeEmpty(); evidence.ClusterType.Should().Be(0);
            var area = new DashboardLootArea("name", "", 0, 0, 0, 0, 0, 0, 0, mode);
            area.IconSource.Should().Be(new Wpf.DashboardLootAreaItem("name", 0, 0, 0, 0, 0, 0,
                StatisticsAnalysisTool.Cluster.ClusterType.Unknown, (StatisticsAnalysisTool.Dungeon.DungeonMode)mode).IconSource);
        }
    }
}

using System.Globalization;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public sealed class GatheringChartServiceTests
{
    private static readonly DateTimeOffset Now = new(
        2026,
        7,
        29,
        12,
        34,
        0,
        TimeSpan.Zero);

    [TestCase(GatheringTimeRange.Hour, 61)]
    [TestCase(GatheringTimeRange.Today, 24)]
    [TestCase(GatheringTimeRange.ThisWeek, 7)]
    [TestCase(GatheringTimeRange.LastWeek, 7)]
    [TestCase(GatheringTimeRange.Last30Days, 30)]
    [TestCase(GatheringTimeRange.Last365Days, 365)]
    public void CreateChart_UsesExactWindowsBucketCounts(
        GatheringTimeRange range,
        int bucketCount)
    {
        var chart = new GatheringChartService().CreateChart(
            [],
            ItemCatalog.Empty,
            range,
            [],
            GatheringChartValueType.ResourceAmount,
            Now,
            CultureInfo.GetCultureInfo("en-US"));

        chart.Labels.Should().HaveCount(bucketCount);
        chart.Series.Should().BeEmpty();
    }

    [Test]
    public void CreateChart_BuildsAmountAndSilverSeriesInWindowsOrder()
    {
        var entries = new[]
        {
            Entry(
                Now.AddMinutes(-1),
                itemIndex: 10,
                standard: 3,
                bonus: 1,
                premium: 2,
                estimatedMarketValueInternal: 1_250_000),
            Entry(
                Now.AddMinutes(-1),
                itemIndex: 20,
                standard: 2,
                hasBeenFished: true,
                estimatedMarketValueInternal: 800_000),
            Entry(
                Now.AddMinutes(-1),
                itemIndex: 999,
                standard: 50,
                estimatedMarketValueInternal: 9_000_000)
        };
        var catalog = Catalog();
        var selected = new[]
        {
            GatheringResourceCategory.Fishing,
            GatheringResourceCategory.Wood
        };
        var service = new GatheringChartService();

        var amount = service.CreateChart(
            entries,
            catalog,
            GatheringTimeRange.Hour,
            selected,
            GatheringChartValueType.ResourceAmount,
            Now,
            CultureInfo.InvariantCulture);
        var silver = service.CreateChart(
            entries,
            catalog,
            GatheringTimeRange.Hour,
            selected,
            GatheringChartValueType.ResourceSilverValue,
            Now,
            CultureInfo.InvariantCulture);

        amount.Series.Select(x => x.ResourceCategory).Should().Equal(
            GatheringResourceCategory.Wood,
            GatheringResourceCategory.Fishing);
        amount.Series[0].Values[^2].Should().Be(6);
        amount.Series[1].Values[^2].Should().Be(2);
        silver.Series[0].Values[^2].Should().Be(750);
        silver.Series[1].Values[^2].Should().Be(160);
        amount.Series.SelectMany(x => x.Values).Sum().Should().Be(8);
    }

    [Test]
    public void CreateChart_PreservesStrictRangeBoundaries()
    {
        var today = Now.UtcDateTime.Date;
        var entries = new[]
        {
            Entry(new DateTimeOffset(today, TimeSpan.Zero), 10, standard: 1),
            Entry(
                new DateTimeOffset(today.AddTicks(-1), TimeSpan.Zero),
                10,
                standard: 2),
            Entry(
                new DateTimeOffset(today.AddDays(1), TimeSpan.Zero),
                10,
                standard: 4)
        };

        var chart = new GatheringChartService().CreateChart(
            entries,
            Catalog(),
            GatheringTimeRange.Today,
            [GatheringResourceCategory.Wood],
            GatheringChartValueType.ResourceAmount,
            Now,
            CultureInfo.InvariantCulture);

        chart.Series.Single().Values.Sum().Should().Be(1);
        chart.Series.Single().Values[0].Should().Be(1);
    }

    [TestCase(GatheringTimeRange.Hour, -60, 0)]
    [TestCase(GatheringTimeRange.Today, 0, 12)]
    [TestCase(GatheringTimeRange.ThisWeek, 0, 2)]
    [TestCase(GatheringTimeRange.LastWeek, -7, 2)]
    [TestCase(GatheringTimeRange.Last30Days, 0, 29)]
    [TestCase(GatheringTimeRange.Last365Days, 0, 364)]
    public void CreateChart_AlignsValuesToExactWindowsBuckets(
        GatheringTimeRange range,
        int offset,
        int expectedIndex)
    {
        var gatheredAt = range == GatheringTimeRange.Hour
            ? Now.AddMinutes(offset).AddSeconds(20)
            : Now.AddDays(offset);
        var chart = new GatheringChartService().CreateChart(
            [Entry(gatheredAt, 10, standard: 3)],
            Catalog(),
            range,
            [GatheringResourceCategory.Wood],
            GatheringChartValueType.ResourceAmount,
            Now,
            CultureInfo.InvariantCulture);

        chart.Series.Single().Values[expectedIndex].Should().Be(3);
        chart.Series.Single().Values.Sum().Should().Be(3);
    }

    [Test]
    public void CreateChart_UsesExactSparseLabels()
    {
        var service = new GatheringChartService();

        var hour = service.CreateChart(
            [],
            ItemCatalog.Empty,
            GatheringTimeRange.Hour,
            [],
            GatheringChartValueType.ResourceAmount,
            Now,
            CultureInfo.GetCultureInfo("en-US"));
        var month = service.CreateChart(
            [],
            ItemCatalog.Empty,
            GatheringTimeRange.Last30Days,
            [],
            GatheringChartValueType.ResourceAmount,
            Now,
            CultureInfo.GetCultureInfo("en-US"));

        hour.Labels[0].Should().Be("11:34");
        hour.Labels[1].Should().BeEmpty();
        hour.Labels[10].Should().Be("11:44");
        hour.Labels[^1].Should().Be("12:34");
        month.Labels[0].Should().Be("30.06");
        month.Labels[1].Should().BeEmpty();
        month.Labels[5].Should().Be("05.07");
        month.Labels[^1].Should().Be("29.07");
    }

    private static GatheringEntry Entry(
        DateTimeOffset gatheredAt,
        int itemIndex,
        int standard,
        int bonus = 0,
        int premium = 0,
        bool hasBeenFished = false,
        long estimatedMarketValueInternal = 0)
    {
        return new GatheringEntry(
            RecordIds: [],
            GatheredAt: gatheredAt,
            ObjectId: itemIndex,
            ItemIndex: itemIndex,
            StandardAmount: standard,
            CollectorBonusAmount: bonus,
            PremiumBonusAmount: premium,
            MiningProcesses: hasBeenFished ? 0 : 1,
            CurrentPossibleDegradationProcesses: 0,
            MapIndex: "T6_STEPPE_RED",
            SourceClusterIndex: "fixture-cluster",
            HasBeenFished: hasBeenFished,
            EstimatedMarketValueInternal: estimatedMarketValueInternal);
    }

    private static ItemCatalog Catalog()
    {
        return new ItemCatalog(
        [
            new ItemCatalogEntry(
                10,
                "T4_WOOD",
                new Dictionary<string, string>(),
                4,
                0,
                "T4_WOOD",
                "wood",
                "WOOD"),
            new ItemCatalogEntry(
                20,
                "T3_FISH",
                new Dictionary<string, string>(),
                3,
                0,
                "T3_FISH",
                "fish",
                "FISH")
        ]);
    }
}

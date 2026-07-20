using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Trade;

namespace StatisticsAnalysisTool.Network.Tests.Trade;

public sealed class TradeItemRankingServiceTests
{
    private readonly TradeItemRankingService _service = new();

    [Test]
    public void EmptyInputProducesFiveEmptyRankings()
    {
        var result = _service.BuildRankings(null, 10);

        result.TopItemsByProfit.Should().BeEmpty();
        result.TopItemsByLoss.Should().BeEmpty();
        result.TopItemsByRoi.Should().BeEmpty();
        result.TopSoldItemsByVolume.Should().BeEmpty();
        result.TopBoughtItemsByVolume.Should().BeEmpty();
    }

    [Test]
    public void ProfitAndLossRankIndividualTransfersWithExactTieBreaks()
    {
        TradeItemRankingRecord[] records =
        [
            Create("A", "Alpha", sold: 100, soldQuantity: 2),
            Create("B", "Beta", sold: 100, soldQuantity: 4),
            Create("C", "Charlie", bought: 80, boughtQuantity: 2),
            Create("D", "Delta", bought: 80, boughtQuantity: 5),
            Create("E", "Echo", sold: 40, tax: 40, soldQuantity: 20)
        ];

        var result = _service.BuildRankings(records, 10);

        result.TopItemsByProfit.Select(entry => entry.ItemUniqueName)
            .Should().Equal("B", "A");
        result.TopItemsByProfit.Select(entry => entry.Rank)
            .Should().Equal(1, 2);
        result.TopItemsByProfit.Select(entry => entry.HighlightValue)
            .Should().Equal(100d, 100d);
        result.TopItemsByLoss.Select(entry => entry.ItemUniqueName)
            .Should().Equal("D", "C");
        result.TopItemsByLoss.Select(entry => entry.HighlightValue)
            .Should().Equal(-80d, -80d);
    }

    [Test]
    public void SameItemUsesIndividualProfitLossButAggregatedRoi()
    {
        TradeItemRankingRecord[] records =
        [
            Create("T4_BAG", "Bag", bought: 100, boughtQuantity: 1),
            Create("t4_bag", "Bag", sold: 250, soldQuantity: 1)
        ];

        var result = _service.BuildRankings(records, 10);

        result.TopItemsByProfit.Should().ContainSingle()
            .Which.NetProfit.Should().Be(250);
        result.TopItemsByLoss.Should().ContainSingle()
            .Which.NetProfit.Should().Be(-100);
        var roi = result.TopItemsByRoi.Should().ContainSingle().Which;
        roi.ItemUniqueName.Should().Be("T4_BAG");
        roi.NetProfit.Should().Be(150);
        roi.InvestedCapital.Should().Be(100);
        roi.Roi.Should().Be(150);
        roi.TradeCount.Should().Be(2);
        roi.HighlightValue.Should().Be(150);
    }

    [Test]
    public void AggregationFillsBlankMetadataFromALaterMatchingRecord()
    {
        TradeItemRankingRecord[] records =
        [
            Create(
                "T5_ITEM",
                string.Empty,
                string.Empty,
                soldQuantity: 2),
            Create("t5_item", "Filled name", "T5.2", soldQuantity: 3)
        ];

        var entry = _service.BuildRankings(records, 10)
            .TopSoldItemsByVolume
            .Should().ContainSingle().Which;

        entry.ItemUniqueName.Should().Be("T5_ITEM");
        entry.ItemName.Should().Be("Filled name");
        entry.TierLevelDisplay.Should().Be("T5.2");
        entry.SoldQuantity.Should().Be(5);
        entry.TradeCount.Should().Be(2);
    }

    [Test]
    public void VolumeRankingsAggregateAndUseProfitThenNameTieBreaks()
    {
        TradeItemRankingRecord[] records =
        [
            Create("A", "Alpha", sold: 20, soldQuantity: 10),
            Create("B", "Beta", sold: 40, soldQuantity: 10),
            Create("C", "Charlie", bought: 50, boughtQuantity: 7),
            Create("D", "Delta", bought: 30, boughtQuantity: 7)
        ];

        var result = _service.BuildRankings(records, 10);

        result.TopSoldItemsByVolume.Select(entry => entry.ItemUniqueName)
            .Should().Equal("B", "A");
        result.TopSoldItemsByVolume.Select(entry => entry.HighlightValue)
            .Should().Equal(10d, 10d);
        result.TopBoughtItemsByVolume.Select(entry => entry.ItemUniqueName)
            .Should().Equal("D", "C");
    }

    [Test]
    public void RoiUsesProfitThenCurrentCultureNameTieBreaks()
    {
        TradeItemRankingRecord[] records =
        [
            Create("A", "Alpha", sold: 200, bought: 100, boughtQuantity: 1),
            Create("B", "Beta", sold: 300, bought: 150, boughtQuantity: 1),
            Create("C", "Charlie", sold: 200, bought: 100, boughtQuantity: 1)
        ];

        var result = _service.BuildRankings(records, 10);

        result.TopItemsByRoi.Select(entry => entry.ItemUniqueName)
            .Should().Equal("B", "A", "C");
        result.TopItemsByRoi.Should().OnlyContain(entry => entry.Roi == 100d);
    }

    [Test]
    public void CurrentCultureNameIsTheFinalTieBreakForEveryRankingFamily()
    {
        TradeItemRankingRecord[] records =
        [
            Create(
                "B",
                "Beta",
                sold: 200,
                bought: 100,
                soldQuantity: 5,
                boughtQuantity: 5),
            Create(
                "A",
                "Alpha",
                sold: 200,
                bought: 100,
                soldQuantity: 5,
                boughtQuantity: 5),
            Create("D", "Delta", bought: 80, boughtQuantity: 2),
            Create("C", "Charlie", bought: 80, boughtQuantity: 2)
        ];

        var result = _service.BuildRankings(records, 10);

        result.TopItemsByProfit.Select(entry => entry.ItemUniqueName)
            .Should().Equal("A", "B");
        result.TopItemsByLoss.Select(entry => entry.ItemUniqueName)
            .Should().Equal("C", "D");
        result.TopItemsByRoi.Select(entry => entry.ItemUniqueName)
            .Should().Equal("A", "B", "C", "D");
        result.TopSoldItemsByVolume.Select(entry => entry.ItemUniqueName)
            .Should().Equal("A", "B");
        result.TopBoughtItemsByVolume.Select(entry => entry.ItemUniqueName)
            .Should().Equal("A", "B", "C", "D");
    }

    [Test]
    public void RoiIncludesTaxInProfitAndInvestedCapital()
    {
        var result = _service.BuildRankings(
        [
            Create(
                "A",
                "Alpha",
                sold: 300,
                bought: 100,
                tax: 50,
                boughtQuantity: 1)
        ], 10);

        var entry = result.TopItemsByRoi.Should().ContainSingle().Which;
        entry.NetProfit.Should().Be(150);
        entry.InvestedCapital.Should().Be(150);
        entry.Roi.Should().Be(100);
    }

    [Test]
    public void MissingIdentityIsExcludedFromEveryRanking()
    {
        var result = _service.BuildRankings(
        [
            Create(string.Empty, "No key", sold: 1_000, soldQuantity: 20),
            Create("   ", "Whitespace key", bought: 1_000, boughtQuantity: 20)
        ], 10);

        result.TopItemsByProfit.Should().BeEmpty();
        result.TopItemsByLoss.Should().BeEmpty();
        result.TopItemsByRoi.Should().BeEmpty();
        result.TopSoldItemsByVolume.Should().BeEmpty();
        result.TopBoughtItemsByVolume.Should().BeEmpty();
    }

    [Test]
    public void QuantityOnlyTransfersAppearOnlyInVolumeRankings()
    {
        var result = _service.BuildRankings(
        [
            Create("S", "Sold", soldQuantity: 4),
            Create("B", "Bought", boughtQuantity: 6)
        ], 10);

        result.TopItemsByProfit.Should().BeEmpty();
        result.TopItemsByLoss.Should().BeEmpty();
        result.TopItemsByRoi.Should().BeEmpty();
        result.TopSoldItemsByVolume.Should().ContainSingle()
            .Which.ItemUniqueName.Should().Be("S");
        result.TopBoughtItemsByVolume.Should().ContainSingle()
            .Which.ItemUniqueName.Should().Be("B");
    }

    [TestCase(0)]
    [TestCase(-5)]
    public void NonPositiveLimitStillReturnsOneWindowsEntry(int maxEntries)
    {
        var result = _service.BuildRankings(
        [
            Create("A", "Alpha", sold: 300, soldQuantity: 3),
            Create("B", "Beta", sold: 200, soldQuantity: 2)
        ], maxEntries);

        result.TopItemsByProfit.Should().ContainSingle()
            .Which.ItemUniqueName.Should().Be("A");
        result.TopSoldItemsByVolume.Should().ContainSingle()
            .Which.ItemUniqueName.Should().Be("A");
    }

    [Test]
    public void PositiveLimitTruncatesEveryRankingAndRenumbersFromOne()
    {
        var records = Enumerable.Range(1, 5)
            .Select(index => Create(
                $"ITEM_{index}",
                $"Item {index}",
                sold: index * 10,
                bought: index,
                soldQuantity: index,
                boughtQuantity: index))
            .ToList();

        var result = _service.BuildRankings(records, 2);

        result.TopItemsByProfit.Should().HaveCount(2);
        result.TopItemsByRoi.Should().HaveCount(2);
        result.TopSoldItemsByVolume.Should().HaveCount(2);
        result.TopBoughtItemsByVolume.Should().HaveCount(2);
        result.TopItemsByProfit.Select(entry => entry.Rank)
            .Should().Equal(1, 2);
    }

    private static TradeItemRankingRecord Create(
        string itemUniqueName,
        string itemName,
        string tierLevelDisplay = "T4",
        double sold = 0,
        double bought = 0,
        double tax = 0,
        long soldQuantity = 0,
        long boughtQuantity = 0)
    {
        return new TradeItemRankingRecord(
            itemUniqueName,
            itemName,
            tierLevelDisplay,
            new TradeProfitRecord(
                new DateTime(2026, 8, 2),
                sold,
                bought,
                tax,
                soldQuantity,
                boughtQuantity));
    }
}

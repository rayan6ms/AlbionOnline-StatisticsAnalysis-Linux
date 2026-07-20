using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Trade;

namespace StatisticsAnalysisTool.Network.Tests.Trade;

public sealed class TradeProfitTimeSeriesServiceTests
{
    private readonly TradeProfitTimeSeriesService _service = new();

    [TestCase(TradeProfitTimeAggregation.Hour, 60)]
    [TestCase(TradeProfitTimeAggregation.Day, 24)]
    [TestCase(TradeProfitTimeAggregation.Week, 7)]
    [TestCase(TradeProfitTimeAggregation.Month, 31)]
    [TestCase(TradeProfitTimeAggregation.Year, 12)]
    public void FixedAggregationUsesTheExactWindowsBucketCount(
        TradeProfitTimeAggregation aggregation,
        int expectedCount)
    {
        var result = _service.BuildTimeSeries(
            [],
            new DateTime(2026, 4, 1),
            new DateTime(2026, 4, 3),
            aggregation);

        result.EffectiveAggregation.Should().Be(aggregation);
        result.Points.Should().HaveCount(expectedCount);
        result.Points.Should().OnlyContain(point =>
            point.NetProfit == 0d && point.TradeCount == 0);
    }

    [Test]
    public void DayAggregationAnchorsItsWindowAtTheInclusiveEndDay()
    {
        var result = _service.BuildTimeSeries(
            [],
            new DateTime(2026, 4, 1),
            new DateTime(2026, 4, 3),
            TradeProfitTimeAggregation.Day);

        result.Points[0].PeriodStart.Should().Be(
            new DateTime(2026, 4, 3));
        result.Points[^1].PeriodEnd.Should().Be(
            new DateTime(2026, 4, 3, 23, 59, 59, 999)
                .AddTicks(9999));
    }

    [Test]
    public void MixedRecordsPreserveSoldBoughtTaxAndCumulativeProfit()
    {
        TradeProfitRecord[] records =
        [
            new(new DateTime(2026, 4, 1, 9, 0, 0), 1_000, 0, 600),
            new(new DateTime(2026, 4, 1, 11, 0, 0), 0, 400, 80),
            new(new DateTime(2026, 4, 1, 14, 0, 0), 500, 0, 125),
            new(new DateTime(2026, 4, 2, 10, 0, 0), 0, 300, 0),
            new(new DateTime(2026, 4, 2, 18, 0, 0), 0, 150, 0)
        ];

        var result = _service.BuildTimeSeries(
            records,
            new DateTime(2026, 4, 1),
            new DateTime(2026, 4, 2),
            TradeProfitTimeAggregation.Week);
        var first = result.Points.Single(point =>
            point.PeriodStart == new DateTime(2026, 4, 1));
        var second = result.Points.Single(point =>
            point.PeriodStart == new DateTime(2026, 4, 2));

        first.Sold.Should().Be(1_500);
        first.Bought.Should().Be(400);
        first.Tax.Should().Be(805);
        first.NetProfit.Should().Be(295);
        first.TradeCount.Should().Be(3);
        first.AverageProfitPerTrade.Should().BeApproximately(
            98.3333333,
            0.0001);
        second.Bought.Should().Be(450);
        second.NetProfit.Should().Be(-450);
        second.TradeCount.Should().Be(2);
        second.CumulativeNetProfit.Should().Be(-155);
    }

    [Test]
    public void InclusiveDateRangeExcludesRecordsOutsideItsNormalizedDays()
    {
        TradeProfitRecord[] records =
        [
            new(new DateTime(2026, 3, 31, 23, 59, 59), 100, 0, 0),
            new(new DateTime(2026, 4, 1, 0, 0, 0), 200, 0, 0),
            new(new DateTime(2026, 4, 2, 23, 59, 59), 300, 0, 0),
            new(new DateTime(2026, 4, 3, 0, 0, 0), 400, 0, 0)
        ];

        var result = _service.BuildTimeSeries(
            records,
            new DateTime(2026, 4, 1, 21, 0, 0),
            new DateTime(2026, 4, 2, 4, 0, 0),
            TradeProfitTimeAggregation.Week);

        result.Points.Sum(point => point.Sold).Should().Be(500);
        result.Points.Sum(point => point.TradeCount).Should().Be(2);
    }

    [Test]
    public void ReversedDateRangeProducesTheSameSeries()
    {
        TradeProfitRecord[] records =
        [
            new(new DateTime(2026, 4, 2, 12, 0, 0), 700, 100, 20)
        ];
        var forward = _service.BuildTimeSeries(
            records,
            new DateTime(2026, 4, 1),
            new DateTime(2026, 4, 3),
            TradeProfitTimeAggregation.Auto);
        var reversed = _service.BuildTimeSeries(
            records,
            new DateTime(2026, 4, 3),
            new DateTime(2026, 4, 1),
            TradeProfitTimeAggregation.Auto);

        reversed.Should().BeEquivalentTo(forward);
    }

    [Test]
    public void AutoAggregationUsesHourlyBucketsForSevenDays()
    {
        var result = _service.BuildTimeSeries(
            null,
            new DateTime(2026, 4, 1),
            new DateTime(2026, 4, 7),
            TradeProfitTimeAggregation.Auto);

        result.EffectiveAggregation.Should().Be(
            TradeProfitTimeAggregation.Hour);
        result.Points.Should().HaveCount(168);
    }

    [Test]
    public void AutoAggregationNeverExceedsTheWindowsVisiblePointLimit()
    {
        var result = _service.BuildTimeSeries(
            [],
            new DateTime(2010, 1, 1),
            new DateTime(2026, 4, 24),
            TradeProfitTimeAggregation.Auto);

        result.Points.Should().HaveCountLessThanOrEqualTo(
            TradeProfitTimeSeriesService.MaxVisiblePoints);
        result.BucketStepSize.Should().BeGreaterThanOrEqualTo(1);
    }

    [Test]
    public void ZeroValueRecordStillCountsAsAWindowsTrade()
    {
        var result = _service.BuildTimeSeries(
            [new TradeProfitRecord(new DateTime(2026, 4, 1, 10, 0, 0), 0, 0, 0)],
            new DateTime(2026, 4, 1),
            new DateTime(2026, 4, 1),
            TradeProfitTimeAggregation.Day);

        result.Points.Sum(point => point.TradeCount).Should().Be(1);
        result.Points.Sum(point => point.NetProfit).Should().Be(0);
    }
}

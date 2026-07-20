using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Trade;

namespace StatisticsAnalysisTool.Network.Tests.Trade;

public sealed class TradeProfitTimeOfDayServiceTests
{
    private readonly TradeProfitTimeOfDayService _service = new();

    [Test]
    public void EmptyInputProducesEveryWindowsHeatmapAndHourlyBucket()
    {
        var result = _service.Build([]);

        result.HeatmapPoints.Should().HaveCount(7 * 24);
        result.HourlyPoints.Should().HaveCount(24);
        result.HeatmapPoints.Should().OnlyContain(point =>
            point.TradeCount == 0 && point.NetProfit == 0d);
        result.HourlyPoints.Should().OnlyContain(point =>
            point.TradeCount == 0 && point.NetProfit == 0d);
    }

    [Test]
    public void HeatmapIsOrderedMondayThroughSundayThenByHour()
    {
        var result = _service.Build(null);

        result.HeatmapPoints[0].Should().Match<TradeProfitTimeOfDayPoint>(
            point => point.DayOfWeek == DayOfWeek.Monday && point.Hour == 0);
        result.HeatmapPoints[23].Should().Match<TradeProfitTimeOfDayPoint>(
            point => point.DayOfWeek == DayOfWeek.Monday && point.Hour == 23);
        result.HeatmapPoints[24].Should().Match<TradeProfitTimeOfDayPoint>(
            point => point.DayOfWeek == DayOfWeek.Tuesday && point.Hour == 0);
        result.HeatmapPoints[^1].Should().Match<TradeProfitTimeOfDayPoint>(
            point => point.DayOfWeek == DayOfWeek.Sunday && point.Hour == 23);
        result.HourlyPoints.Select(point => point.Hour)
            .Should().Equal(Enumerable.Range(0, 24));
        result.HourlyPoints.Should().OnlyContain(point =>
            point.DayOfWeek == null);
    }

    [Test]
    public void SundayRecordUsesTheFinalDayAndMatchingHourBuckets()
    {
        var timestamp = new DateTime(2026, 8, 2, 23, 15, 0);
        timestamp.DayOfWeek.Should().Be(DayOfWeek.Sunday);

        var result = _service.Build(
        [
            new TradeProfitRecord(timestamp, 250, 0, 10)
        ]);

        var heatmapPoint = result.HeatmapPoints[^1];
        heatmapPoint.DayOfWeek.Should().Be(DayOfWeek.Sunday);
        heatmapPoint.Hour.Should().Be(23);
        heatmapPoint.NetProfit.Should().Be(240);
        result.HourlyPoints[23].NetProfit.Should().Be(240);
    }

    [Test]
    public void SameBucketAccumulatesValuesCountAndAverageExactly()
    {
        var timestamp = new DateTime(2026, 7, 27, 14, 0, 0);

        var result = _service.Build(
        [
            new TradeProfitRecord(timestamp, 1_000, 0, 100),
            new TradeProfitRecord(timestamp.AddMinutes(20), 0, 400, 25),
            new TradeProfitRecord(timestamp.AddMinutes(40), 300, 0, 75)
        ]);
        var point = result.HeatmapPoints.Single(candidate =>
            candidate.DayOfWeek == DayOfWeek.Monday
            && candidate.Hour == 14);

        point.Sold.Should().Be(1_300);
        point.Bought.Should().Be(400);
        point.Tax.Should().Be(200);
        point.NetProfit.Should().Be(700);
        point.TradeCount.Should().Be(3);
        point.AverageNetProfitPerTrade.Should().BeApproximately(
            233.3333333,
            0.0001);
        result.HourlyPoints[14].Should().BeEquivalentTo(
            point with { DayOfWeek = null });
    }

    [Test]
    public void HourlyBucketCombinesTheSameHourAcrossAllDays()
    {
        var result = _service.Build(
        [
            new TradeProfitRecord(
                new DateTime(2026, 7, 27, 9, 0, 0),
                100,
                0,
                0),
            new TradeProfitRecord(
                new DateTime(2026, 7, 28, 9, 0, 0),
                0,
                40,
                10)
        ]);

        result.HourlyPoints[9].NetProfit.Should().Be(50);
        result.HourlyPoints[9].TradeCount.Should().Be(2);
        result.HeatmapPoints.Count(point => point.TradeCount > 0)
            .Should().Be(2);
    }

    [TestCase(1L, 0L)]
    [TestCase(0L, 1L)]
    public void QuantityOnlyPlayerTradeStillCountsAsRelevant(
        long soldQuantity,
        long boughtQuantity)
    {
        var result = _service.Build(
        [
            new TradeProfitRecord(
                new DateTime(2026, 7, 27, 10, 0, 0),
                0,
                0,
                0,
                soldQuantity,
                boughtQuantity)
        ]);

        result.HourlyPoints[10].TradeCount.Should().Be(1);
        result.HourlyPoints[10].NetProfit.Should().Be(0);
    }

    [Test]
    public void CompletelyEmptyRecordIsIgnoredLikeWindowsExpiredMail()
    {
        var result = _service.Build(
        [
            new TradeProfitRecord(
                new DateTime(2026, 7, 27, 10, 0, 0),
                0,
                0,
                0)
        ]);

        result.HeatmapPoints.Sum(point => point.TradeCount).Should().Be(0);
        result.HourlyPoints.Sum(point => point.TradeCount).Should().Be(0);
    }
}

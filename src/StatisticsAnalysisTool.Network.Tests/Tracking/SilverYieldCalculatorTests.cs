using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.Tracking;

[TestFixture]
public sealed class SilverYieldCalculatorTests
{
    [TestCase(1_500_000L, 150_000L, 300_000L, 150_000L, true, 20_000L,
        900_000L, 500_000L, 300_000L, 300_000L)]
    [TestCase(1_000_000L, 90_000L, 100_000L, 0L, true, 15_000L,
        810_000L, 222_222L, 180_000L, 270_000L)]
    [TestCase(100L, 40L, 30L, 30L, true, 20_000L, 0L, 33L, 0L, 0L)]
    [TestCase(100L, 80L, 30L, 30L, false, 5_000L, 0L, 0L, 0L, 0L)]
    [TestCase(0L, 0L, 0L, 0L, true, 20_000L, 0L, 0L, 0L, 0L)]
    [TestCase(-100L, 0L, 0L, 0L, true, 20_000L, 0L, 0L, 0L, 0L)]
    public void Calculate_PinsWindowsFixedPointNetAndBonusValues(
        long gross, long cluster, long guild, long alliance, bool premium,
        long multiplier, long net, long clusterPreTax, long clusterNet, long premiumNet)
    {
        SilverYieldCalculator.Calculate(gross,
            new SilverTaxAmounts(cluster, guild, alliance), premium, multiplier)
            .Should().Be(new SilverYieldCalculation(net, clusterPreTax, clusterNet, premiumNet));
    }

    [Test]
    public void Context_UsesIndependentGrossBasesAndPreservesRatesAcrossSelfEvents()
    {
        var context = new SilverTaxContext();
        var local = new SilverTaxAmounts(100_000, 200_000, 50_000);
        context.Resolve(1_000_000, local, true, true, false).Should().Be(local);
        var self = new SilverTaxAmounts(0, 0, 0);
        context.Resolve(1_000_000, self, true, true, true).Should().Be(self);
        context.Resolve(2_000_000, self, false, true, false)
            .Should().Be(new SilverTaxAmounts(200_000, 400_000, 100_000));
        context.Resolve(2_000_000, self, false, true, true).Should().BeNull();
        context.Resolve(2_000_000, self, false, false, false).Should().BeNull();

        context.Resolve(0, local, true, false, false);
        context.Resolve(2_000_000, local, false, true, false).Should().Be(self);
        new SilverTaxContext().Resolve(2_000_000, local, false, true, false)
            .Should().Be(self);
    }

    [TestCase(5L, 50d, 2L)]
    [TestCase(15L, 50d, 8L)]
    public void CalculateTax_UsesWindowsRoundToEven(long gross, double rate, long expected)
    {
        SilverYieldCalculator.CalculateTax(gross, rate).Should().Be(expected);
    }
}

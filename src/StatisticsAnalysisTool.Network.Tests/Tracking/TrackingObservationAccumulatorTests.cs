using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.Tracking;

[TestFixture]
public class TrackingObservationAccumulatorTests
{
    [Test]
    public void Add_WithRepeatedObservations_AggregatesCountAndTotal()
    {
        var accumulator = new TrackingObservationAccumulator();

        accumulator.Add([
            new TrackingObservation(TrackingObservationKind.Silver, "silver_gained", 10),
            new TrackingObservation(TrackingObservationKind.Silver, "silver_gained", 15),
            new TrackingObservation(TrackingObservationKind.Silver, "silver_object_seen")
        ]);

        accumulator.Observations.Should().ContainEquivalentOf(new
        {
            Kind = TrackingObservationKind.Silver,
            Name = "silver_gained",
            Count = 2L,
            Total = 25d
        });
        accumulator.Observations.Should().ContainEquivalentOf(new
        {
            Kind = TrackingObservationKind.Silver,
            Name = "silver_object_seen",
            Count = 1L,
            Total = 0d
        });
    }

    [Test]
    public void FeatureSignals_WithPartyOnlyObservation_MarksPartyTradeAndParty()
    {
        var accumulator = new TrackingObservationAccumulator();

        accumulator.Add(new TrackingObservation(TrackingObservationKind.Party, "party_invite_request"));

        accumulator.FeatureSignals.Should().ContainEquivalentOf(new TrackingFeatureSignal("party/trade", true));
        accumulator.FeatureSignals.Should().ContainEquivalentOf(new TrackingFeatureSignal("party", true));
    }

    [Test]
    public void FeatureSignals_WithMobObservation_MarksMobsWithoutAnyEntityObservation()
    {
        var accumulator = new TrackingObservationAccumulator();

        accumulator.Add(new TrackingObservation(TrackingObservationKind.Entity, "access_status"));

        accumulator.FeatureSignals.Should().ContainEquivalentOf(new TrackingFeatureSignal("mobs", false));

        accumulator.Add(new TrackingObservation(TrackingObservationKind.Entity, "mob_seen"));

        accumulator.FeatureSignals.Should().ContainEquivalentOf(new TrackingFeatureSignal("mobs", true));
    }
}

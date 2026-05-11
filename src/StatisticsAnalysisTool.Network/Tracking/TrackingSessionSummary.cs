namespace StatisticsAnalysisTool.Network.Tracking;

public sealed record TrackingSessionSummary(
    double FameGained,
    double SilverGained,
    double SilverLooted,
    double ItemsLooted,
    double LootObjectsSeen,
    double HarvestedResources,
    double HarvestedStandardResources,
    double HarvestedBonusResources,
    double HarvestedPremiumResources,
    double HarvestFinishedActions,
    double HarvestStartedActions)
{
    public double ReSpecGained { get; init; }
    public double MightGained { get; init; }
    public double FavorGained { get; init; }
    public double PaidSilverForReSpec { get; init; }
    public double FactionFameGained { get; init; }
    public double FactionPointsGained { get; init; }

    public static TrackingSessionSummary FromObservations(IEnumerable<TrackingObservationSummary> observations)
    {
        var summaries = observations.ToArray();

        return new TrackingSessionSummary(
            Total(summaries, TrackingObservationKind.Fame, "fame_gained"),
            Total(summaries, TrackingObservationKind.Silver, "silver_gained"),
            Total(summaries, TrackingObservationKind.Loot, "silver_looted"),
            Total(summaries, TrackingObservationKind.Loot, "item_looted"),
            Count(summaries, TrackingObservationKind.Loot, "loot_seen"),
            Total(summaries, TrackingObservationKind.Harvesting, "harvest_finished"),
            Total(summaries, TrackingObservationKind.Harvesting, "harvest_standard_amount"),
            Total(summaries, TrackingObservationKind.Harvesting, "harvest_collector_bonus"),
            Total(summaries, TrackingObservationKind.Harvesting, "harvest_premium_bonus"),
            Count(summaries, TrackingObservationKind.Harvesting, "harvest_finished"),
            Count(summaries, TrackingObservationKind.Harvesting, "harvest_started")
            + Count(summaries, TrackingObservationKind.Harvesting, "harvest_start_request"))
        {
            ReSpecGained = Total(summaries, TrackingObservationKind.Progression, "respec_gained"),
            MightGained = Total(summaries, TrackingObservationKind.Progression, "might_gained"),
            FavorGained = Total(summaries, TrackingObservationKind.Progression, "favor_gained"),
            PaidSilverForReSpec = Total(summaries, TrackingObservationKind.Progression, "respec_silver_paid"),
            FactionFameGained = Total(summaries, TrackingObservationKind.Progression, "faction_fame_gained"),
            FactionPointsGained = Total(summaries, TrackingObservationKind.Progression, "faction_points_gained")
        };
    }

    private static double Total(
        IReadOnlyList<TrackingObservationSummary> observations,
        TrackingObservationKind kind,
        string name)
    {
        return observations
            .Where(x => x.Kind == kind && x.Name == name)
            .Sum(x => x.Total);
    }

    private static double Count(
        IReadOnlyList<TrackingObservationSummary> observations,
        TrackingObservationKind kind,
        string name)
    {
        return observations
            .Where(x => x.Kind == kind && x.Name == name)
            .Sum(x => x.Count);
    }
}

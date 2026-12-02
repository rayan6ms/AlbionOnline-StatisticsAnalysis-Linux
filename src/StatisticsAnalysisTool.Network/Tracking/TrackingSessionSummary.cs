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
        double fameGained = 0;
        double silverGained = 0;
        double silverLooted = 0;
        double itemsLooted = 0;
        double lootObjectsSeen = 0;
        double harvestedResources = 0;
        double harvestedStandard = 0;
        double harvestedBonus = 0;
        double harvestedPremium = 0;
        double harvestFinishedActions = 0;
        double harvestStartedActions = 0;
        double reSpecGained = 0;
        double mightGained = 0;
        double favorGained = 0;
        double paidSilverForReSpec = 0;
        double factionFameGained = 0;
        double factionPointsGained = 0;

        foreach (var item in observations)
        {
            switch (item.Kind)
            {
                case TrackingObservationKind.Fame:
                    if (item.Name == "fame_gained") fameGained += item.Total;
                    break;
                case TrackingObservationKind.Silver:
                    if (item.Name == "silver_gained") silverGained += item.Total;
                    break;
                case TrackingObservationKind.Loot:
                    if (item.Name == "silver_looted") silverLooted += item.Total;
                    else if (item.Name == "item_looted") itemsLooted += item.Total;
                    else if (item.Name == "loot_seen") lootObjectsSeen += item.Count;
                    break;
                case TrackingObservationKind.Harvesting:
                    if (item.Name == "harvest_finished")
                    {
                        harvestedResources += item.Total;
                        harvestFinishedActions += item.Count;
                    }
                    else if (item.Name == "harvest_standard_amount") harvestedStandard += item.Total;
                    else if (item.Name == "harvest_collector_bonus") harvestedBonus += item.Total;
                    else if (item.Name == "harvest_premium_bonus") harvestedPremium += item.Total;
                    else if (item.Name == "harvest_started" || item.Name == "harvest_start_request")
                    {
                        harvestStartedActions += item.Count;
                    }
                    break;
                case TrackingObservationKind.Progression:
                    if (item.Name == "respec_gained") reSpecGained += item.Total;
                    else if (item.Name == "might_gained") mightGained += item.Total;
                    else if (item.Name == "favor_gained") favorGained += item.Total;
                    else if (item.Name == "respec_silver_paid") paidSilverForReSpec += item.Total;
                    else if (item.Name == "faction_fame_gained") factionFameGained += item.Total;
                    else if (item.Name == "faction_points_gained") factionPointsGained += item.Total;
                    break;
            }
        }

        return new TrackingSessionSummary(
            fameGained,
            silverGained,
            silverLooted,
            itemsLooted,
            lootObjectsSeen,
            harvestedResources,
            harvestedStandard,
            harvestedBonus,
            harvestedPremium,
            harvestFinishedActions,
            harvestStartedActions)
        {
            ReSpecGained = reSpecGained,
            MightGained = mightGained,
            FavorGained = favorGained,
            PaidSilverForReSpec = paidSilverForReSpec,
            FactionFameGained = factionFameGained,
            FactionPointsGained = factionPointsGained
        };
    }
}
